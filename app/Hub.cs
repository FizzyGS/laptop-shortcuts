// Hub: the one control window for the whole laptop, and the program that stays running in the tray.
//   - switch Max Battery / Quiet Gaming / Max Performance, and change the choices behind each
//   - live power: watts into the battery while charging, watts out of it on battery, time left, graphics chip, Screen off
//   - battery alerts (80%, 100% on the charger, 20% and 10% on battery) with a card and a sound
//   - auto switch: Max Battery when you unplug, Quiet Gaming when you plug in (auto-refresh.ps1 does it, the hub turns it on or off)
//   - the touchpad switch, and Sifu and Destiny 2 with their graphics per mode
// It starts hidden at sign-in (ChargeCard.exe /watch) so the alerts always run, and opens on a click on the tray icon,
// the desktop shortcut, or by itself when Max Battery goes on while charging.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// Everything the window shows, filled in by HubApp
class HubView
{
    public bool HasBattery, Gpu, CanClose, ScreenOffActive, AlertsOn = true, AutoSwitch, Touchpad, Sifu, Destiny;
    public string Summary = "", ModeHint = "", Unit = "", Status = "", GpuText = "–", Warning = "";
    public double Watts;
    public List<double> History = new List<double>();
}

class HubWindow : CardForm
{
    public event Action<int> ModePicked;
    public event Action<bool> AlertsToggled, AutoSwitchToggled;
    public event Action EditClicked, ScreenOffClicked, CloseAppClicked, TouchpadClicked, SifuClicked, DestinyClicked, TestClicked;
    public bool Quitting;   // otherwise closing only hides the window; the tray icon stays

    readonly Label title, summary, modeHint, watts, unit, status, gpuName, gpuValue, warning, alertsName, autoName, line1, line2;
    readonly Segmented modes, alertsPick, autoPick;
    readonly Button close, edit, screenOff, closeApp, touchpad, sifu, destiny, test;
    readonly Spark spark = new Spark();
    readonly ToolTip tip = new ToolTip();
    HubView v = new HubView();
    string layoutKey = "";
    bool placed, quiet;

    public HubWindow() : base("Laptop Hub")
    {
        title = NewLabel("Laptop Hub", Ink); title.Font = new Font("Segoe UI Semibold", 16 * Zoom, GraphicsUnit.Pixel);
        summary = NewLabel("", Quiet);
        modes = Pill(new Segmented(Settings.ModeNames, -1));
        modes.Changed += () => { if (!quiet && modes.Selected >= 0 && ModePicked != null) ModePicked(modes.Selected); };
        modeHint = NewLabel("", Faint);
        edit = NewButton("Edit", Track); edit.Click += (s, e) => { if (EditClicked != null) EditClicked(); };
        line1 = Line(); line2 = Line();
        watts = NewLabel("–", Ink); watts.Font = new Font("Segoe UI Semibold", 46 * Zoom, GraphicsUnit.Pixel); watts.TextAlign = ContentAlignment.BottomLeft;
        unit = NewLabel("W", Quiet);
        spark.Scaling = Zoom; Drag(spark); Controls.Add(spark);
        status = NewLabel("", Quiet);
        gpuName = NewLabel("Graphics chip", Quiet); gpuName.TextAlign = ContentAlignment.MiddleLeft;
        gpuValue = NewLabel("–", Ink); gpuValue.TextAlign = ContentAlignment.MiddleRight; gpuValue.AutoEllipsis = true;
        closeApp = NewButton("Close", Track); closeApp.Click += (s, e) => { if (CloseAppClicked != null) CloseAppClicked(); };
        screenOff = NewButton("Screen off", Track); screenOff.Click += (s, e) => { if (ScreenOffClicked != null) ScreenOffClicked(); };
        warning = NewLabel("", Low);
        alertsName = NewLabel("Battery alerts", Quiet); alertsName.TextAlign = ContentAlignment.MiddleLeft;
        alertsPick = Pill(new Segmented(new[] { "On", "Off" }, 0));
        alertsPick.Changed += () => { if (!quiet && AlertsToggled != null) AlertsToggled(alertsPick.Selected == 0); };
        autoName = NewLabel("Switch mode with the charger", Quiet); autoName.TextAlign = ContentAlignment.MiddleLeft;
        tip.SetToolTip(autoName, "Unplugged: Max Battery. Plugged in: Quiet Gaming.");
        autoPick = Pill(new Segmented(new[] { "On", "Off" }, 1));
        autoPick.Changed += () => { if (!quiet && AutoSwitchToggled != null) AutoSwitchToggled(autoPick.Selected == 0); };
        touchpad = NewButton("Touchpad", Track); touchpad.Click += (s, e) => { if (TouchpadClicked != null) TouchpadClicked(); };
        sifu = NewButton("Sifu", Track); sifu.Click += (s, e) => { if (SifuClicked != null) SifuClicked(); };
        destiny = NewButton("Destiny 2", Track); destiny.Click += (s, e) => { if (DestinyClicked != null) DestinyClicked(); };
        test = NewButton("Test alert", Track); test.Click += (s, e) => { if (TestClicked != null) TestClicked(); };
        close = NewIconButton("Hide to tray", DrawX); close.Click += (s, e) => Close();
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Arrange();
    }

    T Pill<T>(T c) where T : Segmented { c.Scaling = Zoom; c.Font = new Font("Segoe UI", 13 * Zoom, GraphicsUnit.Pixel); Controls.Add(c); return c; }

    Label Line() { var l = new Label { BackColor = Track }; Controls.Add(l); return l; }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (Quitting || e.CloseReason == CloseReason.WindowsShutDown) return;
        e.Cancel = true;
        Hide();
    }

    // The mode that is really on (set from the file, never from a click)
    public void SetMode(int index)
    {
        if (modes.Selected == index) return;
        quiet = true; modes.Selected = index; quiet = false;
    }

    int Measure(string text, int width) { return TextRenderer.MeasureText(text + " ", Font, new Size(width, 0), TextFormatFlags.WordBreak).Height; }

    void Arrange()
    {
        SuspendLayout();
        int pad = S(20), width = S(440), inner = width - 2 * pad, y = S(14), thin = Math.Max(1, S(1));
        close.SetBounds(width - pad - S(24), S(12), S(32), S(32));
        title.SetBounds(pad - S(3), y, inner - S(50), S(24)); y += S(26);
        summary.SetBounds(pad - S(3), y, inner - S(50), S(20)); y += S(34);

        modes.SetBounds(pad, y, inner, modes.HeightFor(inner)); y += modes.Height + S(8);
        int editWidth = S(56), hintHeight = Math.Max(S(20), Measure(modeHint.Text, inner - editWidth - S(8)));
        modeHint.SetBounds(pad - S(3), y + S(3), inner - editWidth - S(4), hintHeight);
        edit.SetBounds(pad + inner - editWidth, y, editWidth, S(28));
        y += Math.Max(hintHeight + S(3), S(28)) + S(14);

        bool power = v.HasBattery;
        line1.Visible = line2.Visible = power;
        watts.Visible = unit.Visible = spark.Visible = status.Visible = screenOff.Visible = alertsName.Visible = alertsPick.Visible = autoName.Visible = autoPick.Visible = test.Visible = power;
        gpuName.Visible = gpuValue.Visible = power && v.Gpu;
        closeApp.Visible = power && v.Gpu && v.CanClose;
        warning.Visible = power && v.Warning.Length > 0;
        if (power)
        {
            line1.SetBounds(pad, y, inner, thin); y += S(14);
            watts.AutoSize = true; watts.Location = new Point(pad - S(3), y);
            PlaceUnit(); y += S(66);
            spark.SetBounds(pad, y, inner, S(44)); y += S(54);
            int statusHeight = Measure(status.Text, inner);
            status.SetBounds(pad - S(3), y, inner + S(3), statusHeight + S(2)); y += statusHeight + S(14);
            if (v.Gpu)
            {
                gpuName.SetBounds(pad - S(3), y, S(110), S(30));
                int right = v.CanClose ? S(70) : 0;
                gpuValue.SetBounds(pad + S(100), y, inner - S(100) - right, S(30));
                closeApp.SetBounds(pad + inner - S(62), y, S(62), S(30));
                y += S(40);
            }
            screenOff.SetBounds(pad, y, inner, S(36)); y += S(36);
            if (warning.Visible)
            {
                y += S(12);
                int h = Measure(warning.Text, inner);
                warning.SetBounds(pad - S(3), y, inner + S(3), h + S(2)); y += h;
            }
            y += S(16);
            line2.SetBounds(pad, y, inner, thin); y += S(14);
            int pickWidth = S(110);
            alertsName.SetBounds(pad - S(3), y, inner - pickWidth - S(8), S(30));
            alertsPick.SetBounds(pad + inner - pickWidth, y, pickWidth, alertsPick.HeightFor(pickWidth)); y += S(36);
            autoName.SetBounds(pad - S(3), y, inner - pickWidth - S(8), S(30));
            autoPick.SetBounds(pad + inner - pickWidth, y, pickWidth, autoPick.HeightFor(pickWidth)); y += S(40);
        }
        var tools = new List<Button>();
        touchpad.Visible = v.Touchpad; sifu.Visible = v.Sifu; destiny.Visible = v.Destiny;
        if (v.Touchpad) tools.Add(touchpad);
        if (v.Sifu) tools.Add(sifu);
        if (v.Destiny) tools.Add(destiny);
        if (power) tools.Add(test);
        if (tools.Count > 0)
        {
            int gap = S(8), each = (inner - gap * (tools.Count - 1)) / tools.Count;
            for (int i = 0; i < tools.Count; i++) tools[i].SetBounds(pad + i * (each + gap), y, each, S(32));
            y += S(32);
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

    void PlaceUnit() { unit.SetBounds(watts.Right + S(2), watts.Top + S(38), S(220), S(22)); }

    public void Apply(HubView n)
    {
        v = n;
        summary.Text = n.Summary; modeHint.Text = n.ModeHint;
        watts.Text = n.Watts < 0.05 ? "0" : n.Watts.ToString("0.0"); unit.Text = n.Unit;
        spark.Values = n.History; spark.Invalidate();
        status.Text = n.Status; warning.Text = n.Warning;
        if (gpuValue.Text != n.GpuText) { gpuValue.Text = n.GpuText; tip.SetToolTip(gpuValue, n.GpuText); }
        screenOff.Enabled = !n.ScreenOffActive;
        quiet = true; alertsPick.Selected = n.AlertsOn ? 0 : 1; autoPick.Selected = n.AutoSwitch ? 0 : 1; quiet = false;
        string key = n.HasBattery + "|" + n.Gpu + "|" + n.CanClose + "|" + n.Touchpad + "|" + n.Sifu + "|" + n.Destiny + "|" + n.Status + "|" + n.Warning + "|" + n.ModeHint;
        if (key != layoutKey) { layoutKey = key; Arrange(); } else PlaceUnit();
    }

    public void Raise()
    {
        if (!Visible) Show();
        TopMost = true;
        BringToFront();
    }
}

class HubApp : ApplicationContext
{
    const int Seconds = 5, History = 60;   // 60 samples = the last 5 minutes

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
    struct LastInput { public uint Size, Time; }

    // show: open the window. needBattery: exit at once on a PC with no battery (the sign-in start and /card).
    // test: build everything, read once and exit (CI).
    public static int Run(bool show, bool needBattery, bool test)
    {
        bool created;
        using (var mutex = new Mutex(true, test ? "LaptopShortcuts.Hub.Test" : "LaptopShortcuts.Hub", out created))
        using (var raise = new EventWaitHandle(false, EventResetMode.AutoReset, "LaptopShortcuts.Hub.Show"))
        {
            if (!created) { if (show) raise.Set(); return 0; }   // already running: just bring it up
            CpuCap.Clear();                                       // a cap left behind by a crash
            var first = Sensors.ReadBattery();
            if (needBattery && !first.Present) return 0;
            var app = new HubApp(first, show);
            if (test) { app.Poll(); app.Shutdown(); return 0; }
            var listener = new Thread(() => { while (raise.WaitOne()) { try { app.window.BeginInvoke((Action)app.window.Raise); Log.Write("raise", "asked to show the window"); } catch (Exception e) { Log.Write("error", "raise: " + e.Message); } } }) { IsBackground = true };
            listener.Start();
            Log.Write("start", "hub running" + (show ? ", window open" : ", hidden") + ", battery " + first.Shown + "%, " + (first.PowerOnline ? "plugged in" : "on battery"));
            Application.Run(app);
            return 0;
        }
    }

    static string Dir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
    static string AlertsOffFile { get { return Path.Combine(Settings.Folder, "alerts-off.txt"); } }
    static string AutoSwitchFile { get { return Path.Combine(Settings.Folder, "auto-switch.txt"); } }

    readonly HubWindow window = new HubWindow();
    readonly ChargeTray tray = new ChargeTray();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = Seconds * 1000 };
    readonly System.Windows.Forms.Timer wake = new System.Windows.Forms.Timer { Interval = 150 };
    readonly System.Windows.Forms.Timer modeWatch = new System.Windows.Forms.Timer { Interval = 700 };
    readonly List<double> history = new List<double>(), recent = new List<double>();
    readonly bool hasTouchpad, hasSifu, hasDestiny;
    GpuReading gpu = new GpuReading();
    BatteryReading battery;
    double best, smooth;
    DateTime? slowSince;
    Blackout black;
    bool warned, screenOffActive, gone, lastOnline, alertsOn, polling;
    uint inputAtOff; DateTime offAt, beat = DateTime.MinValue;
    string warningText = "", pending; DateTime pendingSince;
    int hiddenTicks;
    // alerts
    AlertCard alert; string alertKind, lastKind; DateTime shownAt = DateTime.MinValue;

    HubApp(BatteryReading first, bool show)
    {
        battery = first; lastOnline = first.PowerOnline;
        alertsOn = !File.Exists(AlertsOffFile);
        hasTouchpad = HasTouchpad();
        hasSifu = Games.Installed("Sifu"); hasDestiny = Games.Installed("Destiny2");
        var handle = window.Handle;   // the window exists while hidden, so other threads and Windows events can reach it
        window.ModePicked += PickMode;
        window.EditClicked += Edit;
        window.ScreenOffClicked += ScreenOff;
        window.CloseAppClicked += CloseApp;
        window.AlertsToggled += SetAlerts;
        window.AutoSwitchToggled += SetAutoSwitch;
        window.TestClicked += () => ShowAlert("test", "Test alert", "This is how an alert looks and sounds. Nothing is wrong.", false);
        window.TouchpadClicked += () => Start("wscript.exe", "\"" + Path.Combine(Dir, "run-task.vbs") + "\" Touchpad");
        window.SifuClicked += () => Start(Application.ExecutablePath, "/game Sifu");
        window.DestinyClicked += () => Start(Application.ExecutablePath, "/game Destiny2");
        window.VisibleChanged += (s, e) => { if (window.Visible && !gone) Poll(); };
        tray.Clicked += window.Raise;
        tray.SettingsClicked += Edit;
        tray.QuitClicked += Quit;
        timer.Tick += (s, e) => { if (window.Visible || (++hiddenTicks % 2) == 0) Poll(); };   // every 5 s open, every 10 s hidden
        wake.Tick += (s, e) => CheckInput();
        modeWatch.Tick += (s, e) => WatchMode();
        // Waking from sleep and plugging in or out are the moments a threshold is crossed unseen: look at once
        Microsoft.Win32.SystemEvents.PowerModeChanged += (s, e) => { if (!gone) { try { window.BeginInvoke((Action)Poll); } catch { } } };
        Microsoft.Win32.SystemEvents.SessionEnding += (s, e) => { CpuCap.Clear(); };
        Application.ApplicationExit += (s, e) => { try { CpuCap.Clear(); } catch { } tray.Dispose(); };
        if (show) window.Show();
        Poll();
        timer.Start();
    }

    // ---- reading and drawing ----

    public void Poll()
    {
        if (gone || polling) return;
        polling = true;
        try
        {
            battery = Sensors.ReadBattery();
            if (window.Visible) gpu = Sensors.ReadGpu();
            Sample();
            CheckAlerts();
            Render();
            Heartbeat();
        }
        catch (Exception e) { Log.Write("error", "poll: " + e); }
        finally { polling = false; }
    }

    // Keeps a minute-by-minute note of what the hub saw, so a missed alert can be explained afterwards
    void Heartbeat()
    {
        if ((DateTime.Now - beat).TotalSeconds < 60) return;
        beat = DateTime.Now;
        try { File.WriteAllText(Path.Combine(Settings.Folder, "hub-status.txt"), DateTime.Now.ToString("s") + "  battery " + battery.Shown + "%  " + (battery.PowerOnline ? "plugged in" : "on battery") + "  alerts " + (alertsOn ? "on" : "off") + "  last alert " + (alertKind ?? lastKind ?? "none") + "\r\n"); } catch { }
    }

    void Sample()
    {
        if (!battery.Present) return;
        if (battery.PowerOnline != lastOnline) { lastOnline = battery.PowerOnline; history.Clear(); recent.Clear(); best = 0; slowSince = null; warned = false; }
        double watt = battery.Charging ? battery.Watts : (!battery.PowerOnline ? battery.DrawWatts : 0);
        history.Add(watt); while (history.Count > History) history.RemoveAt(0);
        recent.Add(watt); while (recent.Count > 3) recent.RemoveAt(0);
        smooth = 0; foreach (var w in recent) smooth += w; smooth /= recent.Count;
        if (battery.Charging) best = Math.Max(best, smooth);

        // Warn when charging falls to half its best for a minute under 70%, or the laptop does not charge at all
        double percent = battery.Percent;
        bool slow = battery.Charging && percent < 70 && best >= 10 && smooth < best / 2;
        bool stuck = battery.PowerOnline && !battery.Charging && percent < 70;
        if (slow || stuck) { if (slowSince == null) slowSince = DateTime.Now; } else { slowSince = null; warned = false; }
        bool warn = slowSince != null && (DateTime.Now - slowSince.Value).TotalSeconds >= 60;
        warningText = !warn ? "" : stuck ? "Plugged in, but the battery is not charging. Check the charger and the cable."
            : "Charging dropped to " + smooth.ToString("0") + " W. Best this session was " + best.ToString("0") + " W.";
        if (warn && !warned) { warned = true; tray.Balloon(warningText); }
    }

    static string Duration(double minutes)
    {
        if (minutes < 1) return "less than a minute";
        if (minutes < 90) return "about " + (int)Math.Round(minutes) + " min";
        return "about " + (minutes / 60).ToString("0.0") + " h";
    }

    string StatusText()
    {
        double percent = battery.Percent; string pct = Math.Round(percent) + "%";
        if (!battery.PowerOnline)
            return smooth > 1 && battery.RemainingMwh > 0 ? pct + " · " + Duration(battery.RemainingMwh / (smooth * 1000) * 60) + " left at " + smooth.ToString("0.0") + " W" : pct + " · On battery";
        if (!battery.Charging) return pct + (percent >= 97 ? " · Full. Unplug the charger." : " · Plugged in, not charging.");
        if (smooth <= 1) return pct + " · Working out the time left";
        // Past 80% the charger tapers off, so the time to 100% is an estimate: power falls in a straight line
        // from today's speed at 80% down to about a tenth of it at 100%.
        double at80 = percent >= 80 ? smooth / (1 - 0.9 * (percent - 80) / 20) : smooth;
        double power = percent >= 80 ? (smooth + 0.1 * at80) / 2 : 0;
        double toFull = percent >= 80 ? (100 - percent) / 100 * battery.FullMwh / (power * 1000) * 60
            : (0.8 * battery.FullMwh - battery.RemainingMwh) / (smooth * 1000) * 60 + 0.2 * battery.FullMwh / (0.55 * smooth * 1000) * 60;
        if (percent >= 80) return pct + " · " + Duration(toFull) + " to 100%. Charging is slowing down, which is normal.";
        double to80 = (0.8 * battery.FullMwh - battery.RemainingMwh) / (smooth * 1000) * 60;
        return pct + " · " + Duration(to80) + " to 80%, " + Duration(toFull) + " to 100% (an estimate: charging slows near full)";
    }

    static string CurrentMode()
    {
        try { string m = File.ReadAllText(Path.Combine(Settings.Folder, "current-mode.txt")).Trim(); return Settings.Modes.IndexOf(m) >= 0 ? m : null; }
        catch { return null; }
    }

    static string Describe(ModeChoice c)
    {
        return (c.Refresh == "Auto" ? "Refresh rate auto" : c.Refresh + " Hz") + " · " + (c.Resolution == "full" ? "full resolution" : c.Resolution) + " · "
            + (c.Brightness == null ? "brightness unchanged" : "brightness " + c.Brightness + "%") + " · turbo " + (c.Turbo ? "on" : "off");
    }

    string ModeHintText(string current)
    {
        if (pending != null) return "Switching to " + Settings.ModeNames[Settings.Modes.IndexOf(pending)] + "…";
        if (current == null) return "No mode is on yet. Pick one above.";
        var c = Settings.Load(current);
        return c == null ? "Not set up yet. Picking it opens its setup." : Describe(c);
    }

    void Render()
    {
        string current = CurrentMode();
        var v = new HubView { HasBattery = battery.Present, Touchpad = hasTouchpad, Sifu = hasSifu, Destiny = hasDestiny, AlertsOn = alertsOn, AutoSwitch = File.Exists(AutoSwitchFile), ScreenOffActive = screenOffActive };
        v.ModeHint = ModeHintText(current);
        window.SetMode(current == null ? -1 : Settings.Modes.IndexOf(current));
        if (battery.Present)
        {
            double percent = battery.Percent;
            v.Summary = Math.Round(percent) + "% · " + (battery.Charging ? "Charging" : battery.PowerOnline ? "Plugged in" : "On battery");
            v.Watts = smooth; v.History = history; v.Status = StatusText(); v.Warning = warningText;
            v.Unit = battery.Charging ? "W into the battery" : battery.PowerOnline ? "W" : "W from the battery";
            if (gpu.Present)
            {
                v.Gpu = true;
                if (gpu.Asleep == true) v.GpuText = "Asleep";
                else
                {
                    var names = new List<string>();
                    foreach (var a in gpu.Apps) if (!names.Contains(a.Name)) names.Add(a.Name);
                    v.CanClose = ClosableApp() != null;
                    v.GpuText = gpu.Asleep == null && names.Count == 0 ? "Not sure" : "Awake" + (names.Count > 0 ? ": " + string.Join(", ", names.ToArray()) : "");
                }
            }
            tray.Update("Laptop Hub\n" + Math.Round(percent) + "%" + (smooth >= 0.05 ? ", " + smooth.ToString("0.0") + " W" : ""), percent, warningText.Length > 0);
        }
        else v.Summary = "No battery found";
        window.Apply(v);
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

    // ---- alerts ----
    // 80% and 100% on the charger: unplug. 20% and 10% on battery: plug in. Each comes once when you cross the line (also when the
    // hub starts already past it), with a sound, and again every few minutes while it is ignored. Windows cannot stop charging
    // by itself, so this only tells you. The percent is the one Windows shows in the taskbar.

    void SetAlerts(bool on)
    {
        alertsOn = on;
        try { if (on) File.Delete(AlertsOffFile); else { Directory.CreateDirectory(Settings.Folder); File.WriteAllText(AlertsOffFile, "off"); } } catch { }
        if (!on) { DismissAlert(); lastKind = null; }
        Log.Write("alerts", on ? "turned on" : "turned off");
        Poll();
    }

    void SetAutoSwitch(bool on)
    {
        try { if (on) { Directory.CreateDirectory(Settings.Folder); File.WriteAllText(AutoSwitchFile, "on"); } else File.Delete(AutoSwitchFile); } catch { }
        Log.Write("autoswitch", on ? "turned on" : "turned off");
        Render();
    }

    void DismissAlert() { if (alert != null) { try { alert.Close(); alert.Dispose(); } catch { } alert = null; alertKind = null; } }

    void ShowAlert(string kind, string heading, string message, bool urgent)
    {
        DismissAlert();
        alertKind = kind; shownAt = DateTime.Now;
        Log.Write("alert", kind + "  " + heading);
        try
        {
            alert = new AlertCard(heading, message, urgent);
            alert.FormClosed += (s, e) => { alert = null; };
            alert.Show();
            System.Media.SystemSounds.Exclamation.Play();
        }
        catch (Exception e) { Log.Write("error", "alert card: " + e); }
    }

    void CheckAlerts()
    {
        if (!alertsOn || !battery.Present) { DismissAlert(); lastKind = null; return; }
        double p = battery.Shown; bool on = battery.PowerOnline;
        string kind = null;
        if (on && p >= 99) kind = "100";
        else if (on && p >= 80) kind = "80";
        else if (!on && p <= 10) kind = "10";
        else if (!on && p <= 20) kind = "20";
        // Stay in an alert until clearly out of it, so 79/80 does not make it flap
        if (lastKind == "100" && on && p >= 90) kind = "100";
        else if (lastKind == "80" && kind == null && on && p >= 78) kind = "80";
        else if (lastKind == "10" && !on && p <= 12) kind = "10";
        else if (lastKind == "20" && kind == null && !on && p <= 22) kind = "20";

        bool entered = kind != lastKind;
        lastKind = kind;
        if (kind == null) { DismissAlert(); return; }
        double minutes = kind == "10" ? 1 : kind == "20" ? 3 : 5;
        if (!entered && (DateTime.Now - shownAt).TotalMinutes < minutes) return;

        string heading = "Battery at " + p + "%", message = "Unplug the charger now to keep the battery healthy."; bool urgent = false;
        if (kind == "100") { heading = "Battery full"; message = "The battery is full. Unplug the charger."; }
        else if (kind == "20") { message = "Plug in the charger."; urgent = true; }
        else if (kind == "10") { heading = "Battery at " + p + "%, nearly empty"; message = "Plug in the charger now. The laptop will shut down soon."; urgent = true; }
        ShowAlert(kind, heading, message, urgent);
    }

    // ---- modes ----

    static void Start(string file, string arguments)
    {
        try { Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false }); }
        catch (Exception e) { Log.Write("error", "start " + file + ": " + e.Message); }
    }

    static void RunHidden(string script, string arguments)
    {
        Start("wscript.exe", "\"" + Path.Combine(Dir, "run-hidden.vbs") + "\" \"" + Path.Combine(Dir, script) + "\"" + (arguments == null ? "" : " " + arguments));
    }

    static bool HasTouchpad()
    {
        try
        {
            var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(Dir, "config.json")));
            object id; return d.TryGetValue("TouchpadId", out id) && id != null && ("" + id).Length > 0;
        }
        catch { return false; }
    }

    void PickMode(int index)
    {
        pending = Settings.Modes[index]; pendingSince = DateTime.Now;
        Log.Write("mode", "switching to " + pending);
        RunHidden("set-mode.ps1", "-Mode " + pending);
        modeWatch.Start();
        Render();   // the highlight stays on what is really on until the switch is done
    }

    // Ends "Switching…" when the mode file shows the new mode, or when nothing is happening any more
    // (a setup window that was cancelled leaves everything as it was)
    void WatchMode()
    {
        bool setupOpen = Process.GetProcessesByName("ChargeCard").Length > 1;
        if (pending != null && (CurrentMode() == pending || (!setupOpen && (DateTime.Now - pendingSince).TotalSeconds > 40) || (DateTime.Now - pendingSince).TotalMinutes > 10))
        { pending = null; modeWatch.Stop(); }
        Render();
    }

    void Edit()
    {
        string mode = pending ?? CurrentMode();
        Start(Application.ExecutablePath, "/settings" + (mode != null ? " " + mode : ""));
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
        Poll();
    }

    void Quit()
    {
        if (gone) return;
        Log.Write("quit", "hub closed from the tray");
        Shutdown();
        ExitThread();
    }

    void Shutdown()
    {
        gone = true;
        timer.Stop(); wake.Stop(); modeWatch.Stop();
        if (black != null) { Cursor.Show(); black.Close(); black = null; }
        try { CpuCap.Clear(); } catch { }
        DismissAlert();
        window.Quitting = true;
        tray.Dispose();
    }
}
