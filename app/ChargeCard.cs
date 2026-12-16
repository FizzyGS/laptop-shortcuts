// ChargeCard: the Fast Charge card, its tray icon and the Screen off mode. Also the entry point
// of the program, which doubles as the one-time setup window (ModeSetup.cs):
//   ChargeCard.exe /card              open the card (only when a battery is plugged in)
//   ChargeCard.exe /setup <Mode>      first-click setup for one mode; exit code 0 = saved, 1 = cancelled
//   ChargeCard.exe /settings          Mode Settings, pick any mode
//   ChargeCard.exe /save-defaults     write the default choices for every mode that has none
//   ChargeCard.exe /clear             remove a leftover CPU cap and exit
//   ChargeCard.exe /watch             battery alerts (80%, 100%, 20%), tray icon only; started at sign-in
// WinForms on purpose: it opens fast and the compiler ships with Windows.
// Window, drag, scaling and tray drawing follow earbuds-shortcut (BudsWindow.cs, BudsTray.cs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static int Main(string[] args)
    {
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string command = args.Length > 0 ? args[0].ToLowerInvariant() : "/card";
        try
        {
            switch (command)
            {
                case "/clear": CpuCap.Clear(); return 0;
                case "/watch": return BatteryWatch.Run();
                case "/save-defaults": Settings.SaveDefaults(); return 0;
                case "/setup":
                    if (args.Length < 2 || Settings.Modes.IndexOf(args[1]) < 0) return 2;
                    return SetupWindow.Run(args[1], false);
                case "/settings": return SetupWindow.Run(null, true);
                default: return ChargeApp.Run();
            }
        }
        catch (Exception e)
        {
            try { CpuCap.Clear(); } catch { }
            try { File.WriteAllText(Path.Combine(Settings.Folder, "chargecard-error.log"), DateTime.Now + "\r\n" + e); } catch { }
            return 1;
        }
    }
}

// Lowers the CPU's top speed to 20% for Screen off, and always puts it back. The values from before
// are written to disk first, so the next start (or any mode click) can undo it after a crash.
static class CpuCap
{
    static string SavedFile { get { return Path.Combine(Settings.Folder, "cpucap.txt"); } }

    static string Powercfg(string args)
    {
        var info = new ProcessStartInfo("powercfg.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true };
        using (var p = Process.Start(info)) { var text = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return text; }
    }

    static int[] Read()   // plugged in, battery
    {
        var hex = new List<int>();
        foreach (Match m in Regex.Matches(Powercfg("/qh SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX"), "0x[0-9a-fA-F]{8}"))
            hex.Add(Convert.ToInt32(m.Value.Substring(2), 16));
        return hex.Count >= 2 ? new[] { hex[hex.Count - 2], hex[hex.Count - 1] } : new[] { 100, 100 };
    }

    static void Write(int ac, int dc)
    {
        Powercfg("/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX " + ac);
        Powercfg("/setdcvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX " + dc);
        Powercfg("/setactive SCHEME_CURRENT");
    }

    public static bool Active { get { return File.Exists(SavedFile); } }

    public static void Apply()
    {
        if (!Active)
        {
            var old = Read();
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(SavedFile, old[0] + " " + old[1]);
        }
        Write(20, 20);
    }

    public static void Clear()
    {
        Dimmer.Restore();   // Screen off also lowers the brightness; both come back together
        if (!File.Exists(SavedFile)) return;
        var parts = File.ReadAllText(SavedFile).Trim().Split(' ');
        int ac, dc;
        if (parts.Length == 2 && int.TryParse(parts[0], out ac) && int.TryParse(parts[1], out dc)) Write(ac, dc); else Write(100, 100);
        File.Delete(SavedFile);
    }
}

// Screen off turns the brightness to the lowest and remembers the old level in a file, so a crash cannot leave the screen dark.
static class Dimmer
{
    static string SavedFile { get { return Path.Combine(Settings.Folder, "brightness-before.txt"); } }

    static int? Current()
    {
        try { foreach (System.Management.ManagementObject o in new System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness").Get()) return Convert.ToInt32(o["CurrentBrightness"]); }
        catch { }
        return null;
    }

    static void Set(int level)
    {
        try
        {
            foreach (System.Management.ManagementObject o in new System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods").Get())
                o.InvokeMethod("WmiSetBrightness", new object[] { (uint)0, (byte)level });
        }
        catch { }   // screens Windows cannot dim: nothing to do
    }

    public static void Dim()
    {
        if (!File.Exists(SavedFile)) { var now = Current(); if (now != null) { Directory.CreateDirectory(Settings.Folder); File.WriteAllText(SavedFile, "" + now); } }
        if (File.Exists(SavedFile)) Set(0);
    }

    public static void Restore()
    {
        if (!File.Exists(SavedFile)) return;
        int level;
        if (int.TryParse(File.ReadAllText(SavedFile).Trim(), out level))
        {
            level = Math.Max(1, Math.Min(100, level));
            // Windows sometimes ignores a change made right after start-up or right after the last one, so check and try again
            for (int tries = 0; tries < 8; tries++)
            {
                Set(level);
                System.Threading.Thread.Sleep(400);
                if (Current() == level) break;
            }
        }
        File.Delete(SavedFile);
    }
}

// Full black window over every screen. On an OLED screen black pixels are off. (Turning the monitor off with
// SC_MONITORPOWER puts this laptop into Modern Standby, so the screen is blacked out instead.)
class Blackout : Form
{
    public Blackout()
    {
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false; TopMost = true;
        BackColor = Color.Black; Bounds = SystemInformation.VirtualScreen;
    }
    protected override bool ShowWithoutActivation { get { return true; } }
}

// Shared look of every card: dark, no border, draggable, rounded on Windows 11.
class CardForm : Form
{
    public static readonly Color Card = Color.FromArgb(0x1F, 0x1E, 0x1C), Ink = Color.FromArgb(0xF3, 0xF1, 0xEC), Quiet = Color.FromArgb(0xA9, 0xA6, 0x9F),
        Faint = Color.FromArgb(0x6E, 0x6B, 0x66), Track = Color.FromArgb(0x3A, 0x38, 0x35), Hover = Color.FromArgb(0x4A, 0x48, 0x44), Low = Color.FromArgb(0xFF, 0x7A, 0x3D);

    public readonly float Zoom;
    Point grab;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public CardForm(string name)
    {
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) Zoom = g.DpiX / 96f;
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false;
        BackColor = Card; ForeColor = Ink; Text = name; KeyPreview = true; DoubleBuffered = true;
        Font = new Font("Segoe UI", 13 * Zoom, GraphicsUnit.Pixel);
        Drag(this);
    }

    public int S(double v) { return (int)Math.Round(v * Zoom); }

    public Label NewLabel(string text, Color color)
    {
        var l = new Label { Text = text, ForeColor = color, UseMnemonic = false };
        Drag(l); Controls.Add(l);
        return l;
    }

    public Button NewButton(string text, Color back)
    {
        var b = new Button { Text = text, BackColor = back, ForeColor = Ink, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = Hover; b.FlatAppearance.MouseDownBackColor = Track;
        Controls.Add(b);
        return b;
    }

    // Round icon button (close X, settings gear) that draws itself.
    public Button NewIconButton(string accessibleName, Action<Graphics, Button> draw)
    {
        var b = NewButton("", Card); b.AccessibleName = accessibleName;
        b.Paint += (s, e) => { e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; draw(e.Graphics, b); };
        return b;
    }

    public void DrawX(Graphics g, Button b)
    {
        float a = 4.5f * Zoom, x = b.Width / 2f, y = b.Height / 2f;
        using (var pen = new Pen(Quiet, 1.4f * Zoom)) { g.DrawLine(pen, x - a, y - a, x + a, y + a); g.DrawLine(pen, x + a, y - a, x - a, y + a); }
    }

    public void DrawGear(Graphics g, Button b)
    {
        float x = b.Width / 2f, y = b.Height / 2f, r = 5.2f * Zoom;
        using (var pen = new Pen(Quiet, 1.4f * Zoom))
        {
            g.DrawEllipse(pen, x - r * 0.5f, y - r * 0.5f, r, r);
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                g.DrawLine(pen, x + (float)Math.Cos(a) * r * 0.85f, y + (float)Math.Sin(a) * r * 0.85f, x + (float)Math.Cos(a) * r * 1.3f, y + (float)Math.Sin(a) * r * 1.3f);
            }
        }
    }

    public void Drag(Control c)
    {
        c.MouseDown += (s, e) => grab = e.Location;
        c.MouseMove += (s, e) => { if (e.Button == MouseButtons.Left) Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x88; return p; } }   // topmost, not in the taskbar

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2;   // Windows 11 rounded corners; older Windows ignores this
        DwmSetWindowAttribute(Handle, 33, ref round, 4);
    }
}

// The line of the last few minutes of charging speed.
class Spark : Control
{
    public List<double> Values = new List<double>();
    public float Scaling = 1;
    public Spark() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); AccessibleName = "Charging speed over the last minutes"; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(CardForm.Card);
        float pad = 2 * Scaling, w = Width - 2 * pad, h = Height - 2 * pad;
        using (var baseline = new Pen(CardForm.Track, 1)) g.DrawLine(baseline, pad, Height - pad, Width - pad, Height - pad);
        if (Values.Count < 2) return;
        double max = 5; foreach (var v in Values) max = Math.Max(max, v);
        max *= 1.3;
        var points = new PointF[Values.Count];
        for (int i = 0; i < points.Length; i++)
            points[i] = new PointF(pad + w * i / (points.Length - 1), (float)(pad + h - h * Values[i] / max));
        var area = new List<PointF>(points); area.Add(new PointF(points[points.Length - 1].X, Height - pad)); area.Add(new PointF(points[0].X, Height - pad));
        using (var fill = new SolidBrush(Color.FromArgb(28, CardForm.Ink))) g.FillPolygon(fill, area.ToArray());
        using (var pen = new Pen(CardForm.Ink, 1.8f * Scaling) { LineJoin = LineJoin.Round }) g.DrawLines(pen, points);
    }
}

class ChargeWindow : CardForm
{
    public event Action ScreenOffClicked, SettingsClicked, CloseAppClicked;
    public bool Quitting;   // otherwise closing only hides the card; the tray icon stays

    readonly Label title, watts, unit, status, gpuName, gpuValue, warning;
    readonly Button close, gear, screenOff, closeApp;
    readonly Spark spark = new Spark();
    readonly ToolTip tip = new ToolTip();
    bool placed, showClose, showWarning, showGpu;

    public ChargeWindow() : base("Fast Charge")
    {
        title = NewLabel("Fast Charge", Ink); title.Font = new Font("Segoe UI Semibold", 16 * Zoom, GraphicsUnit.Pixel);
        watts = NewLabel("–", Ink); watts.Font = new Font("Segoe UI Semibold", 46 * Zoom, GraphicsUnit.Pixel); watts.TextAlign = ContentAlignment.BottomLeft;
        unit = NewLabel("W into the battery", Quiet);
        spark.Scaling = Zoom; Drag(spark); Controls.Add(spark);
        status = NewLabel("", Quiet);
        gpuName = NewLabel("Graphics chip", Quiet); gpuName.TextAlign = ContentAlignment.MiddleLeft;
        gpuValue = NewLabel("–", Ink); gpuValue.TextAlign = ContentAlignment.MiddleRight; gpuValue.AutoEllipsis = true;
        closeApp = NewButton("Close", Track); closeApp.Click += (s, e) => { if (CloseAppClicked != null) CloseAppClicked(); };
        screenOff = NewButton("Screen off", Track); screenOff.Click += (s, e) => { if (ScreenOffClicked != null) ScreenOffClicked(); };
        warning = NewLabel("", Low);
        close = NewIconButton("Hide to tray", DrawX); close.Click += (s, e) => Close();
        gear = NewIconButton("Mode settings", DrawGear); gear.Click += (s, e) => { if (SettingsClicked != null) SettingsClicked(); };
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Arrange();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (Quitting || e.CloseReason == CloseReason.WindowsShutDown) return;
        e.Cancel = true;
        Hide();
    }

    void Arrange()
    {
        SuspendLayout();
        int pad = S(20), width = S(368), inner = width - 2 * pad, y = S(14);
        close.SetBounds(width - pad - S(24), S(12), S(32), S(32));
        gear.SetBounds(width - pad - S(58), S(12), S(32), S(32));
        title.SetBounds(pad - S(3), y, inner - S(70), S(24)); y += S(30);
        watts.AutoSize = true; watts.Location = new Point(pad - S(3), y);
        PlaceUnit(); y += S(66);
        spark.SetBounds(pad, y, inner, S(44)); y += S(54);
        int statusHeight = TextRenderer.MeasureText(status.Text + " ", Font, new Size(inner, 0), TextFormatFlags.WordBreak).Height;
        status.SetBounds(pad - S(3), y, inner + S(3), statusHeight + S(2)); y += statusHeight + S(14);
        gpuName.Visible = gpuValue.Visible = showGpu;
        if (showGpu)
        {
            gpuName.SetBounds(pad - S(3), y, S(110), S(30));
            int right = showClose ? S(70) : 0;
            gpuValue.SetBounds(pad + S(100), y, inner - S(100) - right, S(30));
            closeApp.SetBounds(pad + inner - S(62), y, S(62), S(30));
            y += S(40);
        }
        closeApp.Visible = showGpu && showClose;
        screenOff.SetBounds(pad, y, inner, S(36)); y += S(36);
        warning.Visible = showWarning;
        if (showWarning)
        {
            y += S(12);
            int h = TextRenderer.MeasureText(warning.Text + " ", Font, new Size(inner, 0), TextFormatFlags.WordBreak).Height;
            warning.SetBounds(pad - S(3), y, inner + S(3), h + S(2)); y += h;
        }
        int height = y + S(16);
        if (placed) SetBounds(Left, Bottom - height, width, height);   // grow upwards, also after being dragged
        else
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            SetBounds(area.Right - width - S(20), area.Bottom - height - S(20), width, height);
            placed = true;
        }
        ResumeLayout();
    }

    void PlaceUnit() { unit.SetBounds(watts.Right + S(2), watts.Top + S(38), S(200), S(22)); }

    public void Show(double watt, List<double> history, string statusText, bool gpuPresent, string gpuText, bool canClose, string warningText, bool screenOffActive)
    {
        watts.Text = watt < 0.05 ? "0" : watt.ToString("0.0"); PlaceUnit();
        spark.Values = history; spark.Invalidate();
        bool changed = false;
        if (status.Text != statusText) { status.Text = statusText; changed = true; }
        if (showGpu != gpuPresent) { showGpu = gpuPresent; changed = true; }
        if (gpuValue.Text != gpuText) { gpuValue.Text = gpuText; tip.SetToolTip(gpuValue, gpuText); }
        if (showClose != canClose) { showClose = canClose; changed = true; }
        bool warn = !string.IsNullOrEmpty(warningText);
        if (showWarning != warn || (warn && warning.Text != warningText)) { showWarning = warn; warning.Text = warningText; changed = true; }
        screenOff.Enabled = !screenOffActive;
        if (changed) Arrange();
    }

    public void Raise()
    {
        if (!Visible) Show();
        TopMost = true;
    }
}

class ChargeTray : IDisposable
{
    public event Action Clicked, SettingsClicked, QuitClicked;
    readonly NotifyIcon icon = new NotifyIcon();
    string drawn;

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

    public ChargeTray()
    {
        var show = new MenuItem("Show", (s, e) => Raise(Clicked)) { DefaultItem = true };
        var settings = new MenuItem("Mode Settings", (s, e) => Raise(SettingsClicked));
        var quit = new MenuItem("Quit", (s, e) => Raise(QuitClicked));
        icon.ContextMenu = new ContextMenu(new[] { show, settings, new MenuItem("-"), quit });
        icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Raise(Clicked); };
        Update(0, 0, false);
        icon.Visible = true;
    }

    static void Raise(Action a) { if (a != null) a(); }

    static bool LightTaskbar()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            return key != null && (key.GetValue("SystemUsesLightTheme") as int?) == 1;
    }

    public void Balloon(string text) { Balloon("Fast Charge", text); }
    public void Balloon(string title, string text) { icon.ShowBalloonTip(8000, title, text, ToolTipIcon.Info); }

    // The ring is the battery level, orange while charging is slower than it should be.
    public void Update(double watts, double percent, bool warn)
    {
        bool light = LightTaskbar();
        string state = (int)percent + "/" + warn + "/" + light;
        icon.Text = "Fast Charge\n" + watts.ToString("0.0") + " W, " + (int)percent + "%";
        if (state == drawn) return;
        drawn = state;
        var old = icon.Icon;
        icon.Icon = Draw(percent, warn, light);
        if (old != null) { DestroyIcon(old.Handle); old.Dispose(); }
    }

    static Icon Draw(double percent, bool warn, bool light)
    {
        int size = SystemInformation.SmallIconSize.Width;
        Color ink = light ? Color.FromArgb(0x1F, 0x1E, 0x1C) : Color.FromArgb(0xF3, 0xF1, 0xEC);
        if (warn) ink = light ? Color.FromArgb(0xC8, 0x47, 0x0E) : Color.FromArgb(0xFF, 0x7A, 0x3D);
        using (var bitmap = new Bitmap(size, size))
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float stroke = size / 7f, dot = size * 0.36f;
            var ring = new RectangleF(stroke / 2, stroke / 2, size - stroke - 0.5f, size - stroke - 0.5f);
            using (var faint = new Pen(Color.FromArgb(light ? 90 : 150, ink), stroke)) g.DrawEllipse(faint, ring);
            using (var full = new Pen(ink, stroke)) g.DrawArc(full, ring, -90, (float)(3.6 * percent));
            using (var fill = new SolidBrush(ink)) g.FillEllipse(fill, (size - dot) / 2, (size - dot) / 2, dot, dot);
            return Icon.FromHandle(bitmap.GetHicon());
        }
    }

    public void Dispose() { icon.Visible = false; icon.Dispose(); }
}

// Runs the card: reads the sensors every 5 seconds, draws, warns, and closes itself on unplug.
class ChargeApp : ApplicationContext
{
    const int Seconds = 5, History = 60;   // 60 samples = the last 5 minutes

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
    struct LastInput { public uint Size, Time; }

    public static int Run()
    {
        bool created;
        using (var mutex = new Mutex(true, "LaptopShortcuts.ChargeCard", out created))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "LaptopShortcuts.ChargeCard.Show"))
        {
            if (!created) { show.Set(); return 0; }   // already running: just bring the card up
            CpuCap.Clear();                            // a cap left behind by a crash
            var first = Sensors.ReadBattery();
            if (!first.Present || !first.PowerOnline) return 0;   // no battery, or not plugged in: no card
            var app = new ChargeApp(first);
            var watcher = new Thread(() => { while (show.WaitOne()) app.window.BeginInvoke((Action)app.window.Raise); }) { IsBackground = true };
            watcher.Start();
            Application.Run(app);
            return 0;
        }
    }

    readonly ChargeWindow window = new ChargeWindow();
    readonly ChargeTray tray = new ChargeTray();
    readonly System.Windows.Forms.Timer wake = new System.Windows.Forms.Timer { Interval = 150 };
    readonly List<double> history = new List<double>(), recent = new List<double>();
    readonly Thread reader;
    GpuReading gpu = new GpuReading();
    BatteryReading battery;
    double best, shown;
    DateTime? slowSince;
    Blackout black;
    bool warned, screenOffActive, gone;
    uint inputAtOff; DateTime offAt;
    string warningText = "";

    ChargeApp(BatteryReading first)
    {
        battery = first;
        window.ScreenOffClicked += ScreenOff;
        window.SettingsClicked += OpenSettings;
        window.CloseAppClicked += CloseApp;
        tray.Clicked += window.Raise;
        tray.SettingsClicked += OpenSettings;
        tray.QuitClicked += Quit;
        wake.Tick += (s, e) => CheckInput();
        Microsoft.Win32.SystemEvents.PowerModeChanged += (s, e) => { if (!gone && window.IsHandleCreated) window.BeginInvoke((Action)Poll); };
        Microsoft.Win32.SystemEvents.SessionEnding += (s, e) => { CpuCap.Clear(); };
        Application.ApplicationExit += (s, e) => { try { CpuCap.Clear(); } catch { } tray.Dispose(); };
        window.Show();
        Apply();
        gpu = Sensors.ReadGpu();
        reader = new Thread(Loop) { IsBackground = true };
        reader.Start();
    }

    void Loop()
    {
        while (!gone)
        {
            Thread.Sleep(Seconds * 1000);
            try { if (!gone) window.BeginInvoke((Action)Poll); } catch { return; }
        }
    }

    void Poll()
    {
        if (gone) return;
        battery = Sensors.ReadBattery();
        if (!battery.Present || !battery.PowerOnline) { Quit(); return; }   // unplugged: the card closes
        if (window.Visible) gpu = Sensors.ReadGpu();
        Apply();
    }

    static string Duration(double minutes)
    {
        if (minutes < 1) return "less than a minute";
        if (minutes < 90) return "about " + (int)Math.Round(minutes) + " min";
        return "about " + (minutes / 60).ToString("0.0") + " h";
    }

    void Apply()
    {
        double watt = battery.Charging ? battery.Watts : 0;
        history.Add(watt); while (history.Count > History) history.RemoveAt(0);
        recent.Add(watt); while (recent.Count > 3) recent.RemoveAt(0);
        double smooth = 0; foreach (var v in recent) smooth += v; smooth /= recent.Count;
        best = Math.Max(best, smooth); shown = smooth;

        // Charging slows near full, so the estimate is for 80% and says so above it
        string status;
        double percent = battery.Percent;
        if (!battery.Charging) status = Math.Round(percent) + "% · Plugged in, not charging.";
        else if (smooth <= 1) status = Math.Round(percent) + "% · Working out the time left";
        else
        {
            // Past 80% the charger tapers off, so the time to 100% is an estimate: power falls in a straight line
            // from today's speed at 80% down to about a tenth of it at 100%.
            double at80 = percent >= 80 ? smooth / (1 - 0.9 * (percent - 80) / 20) : smooth;
            double power = percent >= 80 ? (smooth + 0.1 * at80) / 2 : 0;
            double toFull = percent >= 80 ? (100 - percent) / 100 * battery.FullMwh / (power * 1000) * 60
                : (0.8 * battery.FullMwh - battery.RemainingMwh) / (smooth * 1000) * 60 + 0.2 * battery.FullMwh / (0.55 * smooth * 1000) * 60;
            if (percent >= 80) status = Math.Round(percent) + "% · " + Duration(toFull) + " to 100%. Charging is slowing down, which is normal.";
            else
            {
                double to80 = (0.8 * battery.FullMwh - battery.RemainingMwh) / (smooth * 1000) * 60;
                status = Math.Round(percent) + "% · " + Duration(to80) + " to 80%, " + Duration(toFull) + " to 100% (an estimate: charging slows near full)";
            }
        }

        // Warn when it slows to half its best for a minute under 70%, or does not charge at all
        bool slow = battery.Charging && percent < 70 && best >= 10 && smooth < best / 2;
        bool stuck = !battery.Charging && percent < 70;
        if (slow || stuck) { if (slowSince == null) slowSince = DateTime.Now; } else { slowSince = null; warned = false; }
        bool warn = slowSince != null && (DateTime.Now - slowSince.Value).TotalSeconds >= 60;
        warningText = !warn ? "" : stuck ? "Plugged in, but the battery is not charging. Check the charger and the cable."
            : "Charging dropped to " + smooth.ToString("0") + " W. Best this session was " + best.ToString("0") + " W.";
        if (warn && !warned) { warned = true; tray.Balloon(warningText); }

        string gpuText = "–"; bool canClose = false;
        if (gpu.Present)
        {
            if (gpu.Asleep == true) gpuText = "Asleep";
            else
            {
                var names = new List<string>();
                foreach (var a in gpu.Apps) if (!names.Contains(a.Name)) names.Add(a.Name);
                canClose = ClosableApp() != null;
                gpuText = gpu.Asleep == null && names.Count == 0 ? "Not sure" : "Awake" + (names.Count > 0 ? ": " + string.Join(", ", names.ToArray()) : "");
            }
        }
        window.Show(watt, history, status, gpu.Present, gpuText, canClose, warningText, screenOffActive);
        tray.Update(smooth, percent, warn);
    }

    GpuApp ClosableApp() { foreach (var a in gpu.Apps) if (a.Closable) return a; return null; }

    // Asks first. Never closes anything by itself.
    void CloseApp()
    {
        var app = ClosableApp();
        if (app == null) return;
        var answer = MessageBox.Show(window, "Close " + app.Name + "? Anything you have not saved in it is lost.", "Close " + app.Name,
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        try
        {
            var p = Process.GetProcessById(app.Pid);
            if (p.MainWindowHandle != IntPtr.Zero) { p.CloseMainWindow(); if (p.WaitForExit(4000)) return; }
            p.Kill();
        }
        catch { }
    }

    // ---- Screen off: screen off and the CPU held to 20% until the mouse or keyboard moves ----

    void ScreenOff()
    {
        if (screenOffActive) return;
        screenOffActive = true;
        CpuCap.Apply();
        offAt = DateTime.Now;
        var info = new LastInput { Size = 8 }; GetLastInputInfo(ref info); inputAtOff = info.Time;
        window.Hide();
        Dimmer.Dim();
        black = new Blackout(); black.Show(); Cursor.Hide();
        wake.Start();
    }

    void CheckInput()
    {
        if ((DateTime.Now - offAt).TotalMilliseconds < 1500) { var i = new LastInput { Size = 8 }; GetLastInputInfo(ref i); inputAtOff = i.Time; return; }   // the off message itself can look like input
        var info = new LastInput { Size = 8 }; GetLastInputInfo(ref info);
        if (info.Time == inputAtOff) return;
        EndScreenOff();
    }

    void EndScreenOff()
    {
        wake.Stop();
        if (black != null) { Cursor.Show(); black.Close(); black.Dispose(); black = null; }
        CpuCap.Clear();
        screenOffActive = false;
        window.Raise();
        Apply();
    }

    void OpenSettings()
    {
        var exe = Application.ExecutablePath;
        Process.Start(new ProcessStartInfo(exe, "/settings") { UseShellExecute = false });
    }

    void Quit()
    {
        if (gone) return;
        gone = true;
        wake.Stop();
        if (black != null) { Cursor.Show(); black.Close(); black = null; }
        try { CpuCap.Clear(); } catch { }
        window.Quitting = true;
        tray.Dispose();
        ExitThread();
    }
}

// The alert you cannot miss: a card on top of everything, bottom right, with a sound. It stays until you click
// "Got it" or the situation ends (you unplug, or plug in). A Windows notification was too easy to miss.
class AlertCard : CardForm
{
    public AlertCard(string heading, string message, bool urgent) : base("Battery alert")
    {
        var title = NewLabel(heading, urgent ? Low : Ink); title.Font = new Font("Segoe UI Semibold", 20 * Zoom, GraphicsUnit.Pixel);
        var text = NewLabel(message, Ink); text.Font = new Font("Segoe UI", 15 * Zoom, GraphicsUnit.Pixel);
        var ok = NewButton("Got it", Ink); ok.ForeColor = Card; ok.Click += (s, e) => Close();
        int pad = S(24), width = S(380), inner = width - 2 * pad, y = S(20);
        title.SetBounds(pad - S(3), y, inner, S(30)); y += S(38);
        int h = TextRenderer.MeasureText(text.Text + " ", text.Font, new Size(inner, 0), TextFormatFlags.WordBreak).Height;
        text.SetBounds(pad - S(3), y, inner + S(3), h + S(2)); y += h + S(20);
        ok.SetBounds(pad, y, inner, S(40)); y += S(40);
        int height = y + S(20);
        var area = Screen.PrimaryScreen.WorkingArea;
        SetBounds(area.Right - width - S(20), area.Bottom - height - S(20), width, height);
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter) Close(); };
    }
}

// Battery alerts: runs from sign-in, tray icon only. Alerts at 80% and 100% on the charger (unplug) and at 20% on battery (plug in).
// Windows cannot stop charging by itself, so this only tells you. Each alert comes once per crossing, with a sound, and
// comes back every 5 minutes if you ignore it and nothing changed.
class BatteryWatch : ApplicationContext
{
    public static int Run()
    {
        bool created;
        using (var mutex = new Mutex(true, "LaptopShortcuts.BatteryWatch", out created))
        {
            if (!created) return 0;
            var first = Sensors.ReadBattery();
            if (!first.Present) return 0;   // no battery, nothing to watch
            Application.Run(new BatteryWatch(first));
            return 0;
        }
    }

    readonly ChargeTray tray = new ChargeTray();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 20000 };
    bool sent80, sent100, sent20;
    AlertCard alert; string alertKind; DateTime shownAt = DateTime.MinValue;

    BatteryWatch(BatteryReading first)
    {
        // Already past a line when it starts (sign-in at 85%): no alert for that one
        sent80 = first.PowerOnline && first.Shown >= 80;
        sent100 = first.PowerOnline && first.Shown >= 99;
        sent20 = !first.PowerOnline && first.Shown <= 20;
        tray.Clicked += () => { try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/card") { UseShellExecute = false }); } catch { } };
        tray.SettingsClicked += () => { try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/settings") { UseShellExecute = false }); } catch { } };
        tray.QuitClicked += () => { Dismiss(); tray.Dispose(); ExitThread(); };
        timer.Tick += (s, e) => Check(Sensors.ReadBattery());
        timer.Start();
        Check(first);
    }

    void Dismiss() { if (alert != null) { try { alert.Close(); alert.Dispose(); } catch { } alert = null; alertKind = null; } }

    void Show(string kind, string heading, string message, bool urgent)
    {
        Dismiss();
        alertKind = kind; shownAt = DateTime.Now;
        try { File.AppendAllText(Path.Combine(Settings.Folder, "alerts.log"), DateTime.Now + "  " + kind + "  " + heading + "\r\n"); } catch { }
        alert = new AlertCard(heading, message, urgent);
        alert.FormClosed += (s, e) => { alert = null; };
        alert.Show();
        System.Media.SystemSounds.Exclamation.Play();
    }

    void Check(BatteryReading b)
    {
        if (!b.Present) return;
        tray.Update(b.Charging ? b.Watts : 0, b.Percent, false);
        if (!b.PowerOnline) { sent80 = sent100 = false; } else { sent20 = false; }
        if (b.PowerOnline && b.Shown < 75) sent80 = false;
        if (b.PowerOnline && b.Shown < 95) sent100 = false;
        if (!b.PowerOnline && b.Shown > 25) sent20 = false;

        string kind = null, heading = null, message = null; bool urgent = false;
        if (b.PowerOnline && b.Shown >= 99) { kind = "100"; heading = "Battery full"; message = "The battery is full. Unplug the charger."; }
        else if (b.PowerOnline && b.Shown >= 80) { kind = "80"; heading = "Battery at " + b.Shown + "%"; message = "Unplug the charger now to keep the battery healthy."; }
        else if (!b.PowerOnline && b.Shown <= 20) { kind = "20"; heading = "Battery at " + b.Shown + "%"; message = "Plug in the charger."; urgent = true; }

        // An alert whose reason is gone closes by itself
        if (alert != null && alertKind != kind) Dismiss();
        if (kind == null) return;

        bool first = kind == "100" ? !sent100 : kind == "80" ? !sent80 : !sent20;
        if (first) { if (kind == "100") sent100 = sent80 = true; else if (kind == "80") sent80 = true; else sent20 = true; Show(kind, heading, message, urgent); }
        else if (alert == null && (DateTime.Now - shownAt).TotalMinutes >= 5) Show(kind, heading, message, urgent);   // ignored: remind again
    }
}