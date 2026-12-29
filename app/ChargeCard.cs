// ChargeCard.exe is the Laptop Hub program: this file is its entry point, the shared card look, the tray
// icon and the Screen off helpers. The hub itself is Hub.cs, the mode choices ModeSetup.cs, the games GameSetup.cs.
//   ChargeCard.exe                    open the hub (same as /hub)
//   ChargeCard.exe /hub               open the hub; if it already runs, bring it up
//   ChargeCard.exe /card              same, but only on a PC with a battery (used by Max Battery on the charger)
//   ChargeCard.exe /watch             start the hub hidden (tray icon + battery alerts); started at sign-in
//   ChargeCard.exe /setup <Mode>      first-click setup for one mode; exit code 0 = saved, 1 = cancelled
//   ChargeCard.exe /settings [Mode]   Mode Settings, pick any mode
//   ChargeCard.exe /game <Game>       the window for Sifu or Destiny2: graphics per mode, and Play
//   ChargeCard.exe /save-defaults     write the default choices for every mode and game that has none
//   ChargeCard.exe /clear             remove a leftover CPU cap and exit
//   ChargeCard.exe /selftest          build the hub and game windows, read the sensors once, exit (used by CI)
// WinForms on purpose: it opens fast and the compiler ships with Windows.
// Window, drag, scaling and tray drawing follow earbuds-shortcut (BudsWindow.cs, BudsTray.cs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// One small log file for things that went wrong or that you may want to check (alerts, errors)
static class Log
{
    public static void Write(string kind, string text)
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            string file = Path.Combine(Settings.Folder, "hub.log");
            if (File.Exists(file) && new FileInfo(file).Length > 200000) File.Delete(file);
            File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + kind + "  " + text + "\r\n");
        }
        catch { }
    }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static int Main(string[] args)
    {
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // A mistake inside the hub must never kill it: it is what watches the battery. Log it and carry on.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => Log.Write("error", e.Exception.ToString());
        string command = args.Length > 0 ? args[0].ToLowerInvariant() : "/hub";
        try
        {
            switch (command)
            {
                case "/clear": CpuCap.Clear(); return 0;
                case "/watch": return HubApp.Run(false, true, false);
                case "/card": return HubApp.Run(true, true, false);
                case "/selftest":
                    foreach (var g in Games.Keys) if (GameWindow.Run(g, true) != 0) return 3;
                    return HubApp.Run(false, false, true);
                case "/save-defaults": Settings.SaveDefaults(); Games.SaveDefaults(); return 0;
                case "/game":
                    if (args.Length < 2 || Games.Keys.IndexOf(args[1]) < 0) return 2;
                    return GameWindow.Run(args[1], false);
                case "/setup":
                    if (args.Length < 2 || Settings.Modes.IndexOf(args[1]) < 0) return 2;
                    return SetupWindow.Run(args[1], false);
                case "/settings": return SetupWindow.Run(args.Length > 1 && Settings.Modes.IndexOf(args[1]) >= 0 ? args[1] : null, true);
                default: return HubApp.Run(true, false, false);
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
        var quit = new MenuItem("Quit (battery alerts stop until sign-in)", (s, e) => Raise(QuitClicked));
        icon.ContextMenu = new ContextMenu(new[] { show, settings, new MenuItem("-"), quit });
        icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Raise(Clicked); };
        Update("Laptop Hub", 0, false);
        icon.Visible = true;
    }

    static void Raise(Action a) { if (a != null) a(); }

    public void Balloon(string text) { icon.ShowBalloonTip(8000, "Laptop Hub", text, ToolTipIcon.Info); }

    // The base of the laptop is the battery level. Red at 20% or less, or while charging is slower than it should be.
    public void Update(string tip, double percent, bool warn)
    {
        bool red = warn || (percent > 0 && percent <= 20);
        string state = (int)percent + "/" + red;
        icon.Text = tip.Length > 60 ? tip.Substring(0, 60) : tip;
        if (state == drawn) return;
        drawn = state;
        var old = icon.Icon;
        icon.Icon = Draw(percent, red);
        if (old != null) { DestroyIcon(old.Handle); old.Dispose(); }
    }

    // The logo is a picture inside the program (see the build line); only the live part is drawn on top.
    static Bitmap Logo(string name, int size, bool faded)
    {
        var bitmap = new Bitmap(size, size);
        using (var stream = typeof(ChargeTray).Assembly.GetManifestResourceStream(name))
        using (var logo = new Bitmap(stream))
        using (var g = Graphics.FromImage(bitmap))
        using (var look = new ImageAttributes())
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            look.SetWrapMode(WrapMode.TileFlipXY);   // no pale edge from the scaling
            if (faded) look.SetColorMatrix(new ColorMatrix(new[] {   // grey and half see-through
                new[] { 0.3f, 0.3f, 0.3f, 0, 0 }, new[] { 0.59f, 0.59f, 0.59f, 0, 0 }, new[] { 0.11f, 0.11f, 0.11f, 0, 0 },
                new[] { 0, 0, 0, 0.7f, 0 }, new[] { 0.22f, 0.22f, 0.22f, 0, 1f } }));
            g.DrawImage(logo, new Rectangle(0, 0, size, size), 0, 0, logo.Width, logo.Height, GraphicsUnit.Pixel, look);
        }
        return bitmap;
    }

    // Battery level as a bar, snapped to whole pixels so it stays sharp at 16 to 32 pixels
    static void Bar(Graphics g, int size, double left, double top, double right, double percent)
    {
        int x = (int)Math.Round(size * left), y = (int)Math.Round(size * top), w = (int)Math.Round(size * right) - x, h = Math.Max(2, (int)Math.Round(size * 0.1));
        using (var track = new SolidBrush(Color.FromArgb(95, Color.White))) g.FillRectangle(track, x, y, w, h);
        int full = percent <= 0 ? 0 : Math.Max(1, (int)Math.Round(w * Math.Min(100, percent) / 100));
        g.FillRectangle(Brushes.White, x, y, full, h);
    }

    static Icon Draw(double percent, bool red)
    {
        int size = SystemInformation.SmallIconSize.Width;
        using (var bitmap = Logo(red ? "tray-low.png" : "tray.png", size, false))
        using (var g = Graphics.FromImage(bitmap))
        {
            Bar(g, size, 0.12, 0.7, 0.88, percent);   // the base of the laptop is the battery level
            return Icon.FromHandle(bitmap.GetHicon());
        }
    }

    public void Dispose() { icon.Visible = false; icon.Dispose(); }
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
