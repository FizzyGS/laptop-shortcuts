// ModeSetup: the choices behind each mode (refresh rate, resolution, brightness, CPU turbo), the
// settings.json that stores them, and the small window where you pick them.
// Fan profile and graphics speed limit are not here on purpose: they run as admin, so they stay
// fixed per mode and never read a file a normal program could edit.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class ModeChoice
{
    public string Refresh = "Auto";       // "Auto" or a number such as "60"
    public string Resolution = "full";    // "full" or "WIDTHxHEIGHT"
    public int? Brightness;               // null = leave alone
    public bool Turbo;
}

static class Settings
{
    public static readonly List<string> Modes = new List<string> { "MaxBattery", "QuietGaming", "MaxPerformance" };
    public static readonly string[] ModeNames = { "Max Battery", "Quiet Gaming", "Max Performance" };

    public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LaptopShortcuts"); } }
    static string FilePath { get { return Path.Combine(Folder, "settings.json"); } }

    // The same choices the modes made before there was a setup, so clicking straight through changes nothing
    public static ModeChoice Default(string mode)
    {
        switch (mode)
        {
            case "MaxBattery": return new ModeChoice { Refresh = "60", Brightness = 35, Turbo = false };
            case "MaxPerformance": return new ModeChoice { Turbo = true };
            default: return new ModeChoice();
        }
    }

    static Dictionary<string, object> ReadAll()
    {
        try { return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(FilePath)) ?? new Dictionary<string, object>(); }
        catch { return new Dictionary<string, object>(); }   // missing or broken file: no saved choices
    }

    // Null when this mode has no valid saved choices
    public static ModeChoice Load(string mode)
    {
        try
        {
            object raw;
            if (!ReadAll().TryGetValue(mode, out raw)) return null;
            var d = (Dictionary<string, object>)raw;
            var c = new ModeChoice { Refresh = "" + d["refresh"], Resolution = "" + d["resolution"], Turbo = Convert.ToBoolean(d["turbo"]) };
            c.Brightness = d["brightness"] == null ? (int?)null : Math.Max(1, Math.Min(100, Convert.ToInt32(d["brightness"])));
            if (c.Refresh != "Auto") { int hz; if (!int.TryParse(c.Refresh, out hz) || hz < 20 || hz > 1000) return null; }
            if (c.Resolution != "full" && !System.Text.RegularExpressions.Regex.IsMatch(c.Resolution, @"^\d{3,5}x\d{3,5}$")) return null;
            return c;
        }
        catch { return null; }
    }

    public static void Save(string mode, ModeChoice c)
    {
        var all = ReadAll();
        all[mode] = new Dictionary<string, object> { { "refresh", c.Refresh }, { "resolution", c.Resolution }, { "brightness", c.Brightness }, { "turbo", c.Turbo } };
        Directory.CreateDirectory(Folder);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, new JavaScriptSerializer().Serialize(all));
        if (File.Exists(FilePath)) File.Delete(FilePath);
        File.Move(temp, FilePath);
    }

    public static void SaveDefaults() { foreach (var m in Modes) if (Load(m) == null) Save(m, Default(m)); }
}

// What the main screen really supports (asked from Windows, never assumed).
static class Display
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);

    static DEVMODE New() { var d = new DEVMODE(); d.dmSize = (short)Marshal.SizeOf(d); return d; }

    public class Mode { public int W, H; }

    // Largest size = Full. Others keep the same shape and are at least 1024 wide.
    public static List<Mode> Sizes()
    {
        var all = new List<Mode>(); var d = New();
        for (int i = 0; EnumDisplaySettings(null, i, ref d); i++)
            if (d.dmBitsPerPel >= 24 && !all.Exists(m => m.W == d.dmPelsWidth && m.H == d.dmPelsHeight)) all.Add(new Mode { W = d.dmPelsWidth, H = d.dmPelsHeight });
        all.Sort((a, b) => (b.W * b.H).CompareTo(a.W * a.H));
        var list = new List<Mode>();
        if (all.Count == 0) return list;
        var full = all[0]; list.Add(full);
        foreach (var m in all)
            if (m != full && m.W >= 1024 && Math.Abs((double)m.W * full.H - (double)m.H * full.W) <= 0.01 * m.W * full.H) list.Add(m);
        return list.GetRange(0, Math.Min(list.Count, 6));
    }

    public static List<int> Rates(Mode size)
    {
        var set = new SortedDictionary<int, bool>(); var d = New();
        for (int i = 0; EnumDisplaySettings(null, i, ref d); i++)
            if (d.dmPelsWidth == size.W && d.dmPelsHeight == size.H && d.dmDisplayFrequency > 1) set[d.dmDisplayFrequency] = true;
        return new List<int>(set.Keys);
    }
}

// A row of choices that look like pills. One is always selected.
class Segmented : Control
{
    public event Action Changed;
    public float Scaling = 1;
    readonly string[] items; int selected, hot = -1, perRow = 1;

    public Segmented(string[] items, int selected)
    {
        this.items = items; this.selected = selected;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true; Cursor = Cursors.Hand; Font = new Font("Segoe UI", 13 * Scaling, GraphicsUnit.Pixel);
    }

    public int Selected { get { return selected; } set { if (selected != value) { selected = value; Invalidate(); if (Changed != null) Changed(); } } }

    // Height needed for the width it is given, wrapping onto more rows when the labels are long
    public int HeightFor(int width)
    {
        int widest = 0;
        foreach (var t in items) widest = Math.Max(widest, TextRenderer.MeasureText(t, Font).Width);
        perRow = Math.Max(1, Math.Min(items.Length, width / (widest + (int)(22 * Scaling))));
        int rows = (items.Length + perRow - 1) / perRow;
        return rows * (int)(34 * Scaling) - (int)(4 * Scaling);
    }

    Rectangle Cell(int i)
    {
        int row = i / perRow, col = i % perRow, gap = (int)(4 * Scaling), w = (Width - gap * (perRow - 1)) / perRow, h = (int)(30 * Scaling);
        return new Rectangle(col * (w + gap), row * (h + gap), w, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(CardForm.Card);
        HeightFor(Width);
        for (int i = 0; i < items.Length; i++)
        {
            var r = Cell(i);
            Color back = i == selected ? CardForm.Ink : i == hot ? CardForm.Hover : CardForm.Track;
            using (var path = Round(r, (int)(8 * Scaling))) using (var brush = new SolidBrush(back)) g.FillPath(brush, path);
            if (Focused && i == selected) using (var pen = new Pen(CardForm.Quiet, 1.5f)) using (var path = Round(r, (int)(8 * Scaling))) g.DrawPath(pen, path);
            TextRenderer.DrawText(g, items[i], Font, r, i == selected ? CardForm.Card : CardForm.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath(); int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    int At(Point p) { for (int i = 0; i < items.Length; i++) if (Cell(i).Contains(p)) return i; return -1; }
    protected override void OnMouseMove(MouseEventArgs e) { int h = At(e.Location); if (h != hot) { hot = h; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { int i = At(e.Location); if (i >= 0) { Focus(); Selected = i; } base.OnMouseDown(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override bool IsInputKey(Keys key) { return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || base.IsInputKey(key); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up) Selected = Math.Max(0, selected - 1);
        else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down) Selected = Math.Min(items.Length - 1, selected + 1);
        base.OnKeyDown(e);
    }
}

class SetupWindow : CardForm
{
    // mode == null: Mode Settings, with a row to pick which mode. Otherwise the first-click setup for that mode.
    public static int Run(string mode, bool chooser)
    {
        bool created;
        using (var mutex = new System.Threading.Mutex(true, "LaptopShortcuts.ModeSetup", out created))
        {
            if (!created) return 1;
            var window = new SetupWindow(mode, chooser);
            Application.Run(window);
            return window.saved ? 0 : 1;
        }
    }

    static readonly int[] Levels = { 25, 35, 50, 75, 100 };

    readonly bool chooser;
    readonly Display.Mode full;
    readonly List<Display.Mode> sizes;
    readonly List<int> rates;
    readonly Segmented modePick, refresh, resolution, brightness, turbo;
    readonly Label title, note, refreshName, resolutionName, brightnessName, turboName, refreshHint, resolutionHint;
    readonly Button cancel, save;
    string mode;
    bool saved;

    SetupWindow(string startMode, bool chooser) : base("Mode setup")
    {
        this.chooser = chooser;
        mode = startMode ?? Settings.Modes[0];
        sizes = Display.Sizes();
        full = sizes.Count > 0 ? sizes[0] : new Display.Mode { W = 0, H = 0 };
        rates = Display.Rates(full);

        title = NewLabel("", Ink); title.Font = new Font("Segoe UI Semibold", 16 * Zoom, GraphicsUnit.Pixel);
        note = NewLabel(chooser ? "Pick a mode and change what it does." : "Pick once. Later clicks only switch the mode. Change it any time with Edit in the Laptop Hub.", Quiet);
        modePick = Add(new Segmented(Settings.ModeNames, Settings.Modes.IndexOf(mode)));
        refreshName = NewLabel("Refresh rate", Quiet);
        var rateItems = new List<string>(); foreach (var r in rates) rateItems.Add(r + " Hz"); rateItems.Add("Auto");
        refresh = Add(new Segmented(rateItems.ToArray(), 0));
        refreshHint = NewLabel("Auto: " + AutoText(), Faint);
        resolutionName = NewLabel("Resolution", Quiet);
        var sizeItems = new List<string>();
        for (int i = 0; i < sizes.Count; i++) sizeItems.Add(i == 0 ? "Full" : sizes[i].W + "x" + sizes[i].H);
        if (sizeItems.Count == 0) sizeItems.Add("Full");
        resolution = Add(new Segmented(sizeItems.ToArray(), 0));
        resolutionHint = NewLabel("Full is " + full.W + "x" + full.H + ". Lower sizes cut graphics work but may save little battery on the desktop, and Windows may move open windows.", Faint);
        brightnessName = NewLabel("Brightness", Quiet);
        var levelItems = new List<string> { "Leave alone" }; foreach (var l in Levels) levelItems.Add(l + "%");
        brightness = Add(new Segmented(levelItems.ToArray(), 0));
        turboName = NewLabel("CPU turbo", Quiet);
        turbo = Add(new Segmented(new[] { "Off", "On" }, 0));
        cancel = NewButton("Cancel", Track); cancel.Click += (s, e) => Close();
        save = NewButton(chooser ? "Save" : "Save and turn on", Ink); save.ForeColor = Card; save.Click += (s, e) => Save();
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        modePick.Changed += () => { mode = Settings.Modes[modePick.Selected]; LoadChoice(); };
        LoadChoice();
    }

    T Add<T>(T c) where T : Segmented { c.Scaling = Zoom; c.Font = new Font("Segoe UI", 13 * Zoom, GraphicsUnit.Pixel); Controls.Add(c); return c; }

    string AutoText()
    {
        if (rates.Count == 0) return "keeps the current rate";
        int low = rates.Contains(60) ? 60 : rates.Find(r => r >= 59);
        return (low == 0 ? rates[0] : low) + " Hz on battery, " + rates[rates.Count - 1] + " Hz plugged in";
    }

    void LoadChoice()
    {
        var c = Settings.Load(mode) ?? Settings.Default(mode);
        int at = c.Refresh == "Auto" ? rates.Count : rates.IndexOf(int.Parse(c.Refresh));
        refresh.Selected = at < 0 ? rates.Count : at;
        int size = sizes.FindIndex(m => m.W + "x" + m.H == c.Resolution);
        resolution.Selected = size < 0 ? 0 : size;
        int level = c.Brightness == null ? -1 : Array.IndexOf(Levels, c.Brightness.Value);
        brightness.Selected = level + 1;
        turbo.Selected = c.Turbo ? 1 : 0;
        title.Text = Settings.ModeNames[Settings.Modes.IndexOf(mode)] + (chooser ? " settings" : " setup");
        Arrange();
    }

    void Arrange()
    {
        SuspendLayout();
        int pad = S(20), width = S(368), inner = width - 2 * pad, y = S(14);
        title.SetBounds(pad - S(3), y, inner, S(24)); y += S(28);
        int h = TextRenderer.MeasureText(note.Text + " ", Font, new Size(inner, 0), TextFormatFlags.WordBreak).Height;
        note.SetBounds(pad - S(3), y, inner + S(3), h + S(2)); y += h + S(14);
        modePick.Visible = chooser;
        if (chooser) { modePick.SetBounds(pad, y, inner, modePick.HeightFor(inner)); y += modePick.Height + S(16); }
        y = Row(refreshName, refresh, refreshHint, pad, inner, y);
        y = Row(resolutionName, resolution, resolutionHint, pad, inner, y);
        y = Row(brightnessName, brightness, null, pad, inner, y);
        y = Row(turboName, turbo, null, pad, inner, y);
        y += S(2);
        int half = (inner - S(8)) / 2;
        cancel.SetBounds(pad, y, half, S(36)); save.SetBounds(pad + half + S(8), y, inner - half - S(8), S(36)); y += S(36);
        int height = y + S(16);
        var area = Screen.PrimaryScreen.WorkingArea;
        SetBounds(area.Right - width - S(20), area.Bottom - height - S(20), width, height);
        ResumeLayout();
    }

    int Row(Label name, Segmented control, Label hint, int pad, int inner, int y)
    {
        name.SetBounds(pad - S(3), y, inner, S(20)); y += S(22);
        control.SetBounds(pad, y, inner, control.HeightFor(inner)); y += control.Height + S(4);
        if (hint != null)
        {
            int h = TextRenderer.MeasureText(hint.Text + " ", Font, new Size(inner, 0), TextFormatFlags.WordBreak).Height;
            hint.SetBounds(pad - S(3), y, inner + S(3), h + S(2)); y += h + S(2);
        }
        return y + S(12);
    }

    void Save()
    {
        var c = new ModeChoice();
        c.Refresh = refresh.Selected >= rates.Count ? "Auto" : "" + rates[refresh.Selected];
        c.Resolution = resolution.Selected == 0 || resolution.Selected >= sizes.Count ? "full" : sizes[resolution.Selected].W + "x" + sizes[resolution.Selected].H;
        c.Brightness = brightness.Selected == 0 ? (int?)null : Levels[brightness.Selected - 1];
        c.Turbo = turbo.Selected == 1;
        Settings.Save(mode, c);
        saved = true;
        if (chooser) ApplyIfCurrent();
        Close();
    }

    // Mode Settings changes the mode that is on right now, so the new choices show at once
    void ApplyIfCurrent()
    {
        try
        {
            string current = File.ReadAllText(Path.Combine(Settings.Folder, "current-mode.txt")).Trim();
            if (current != mode) return;
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            Process.Start(new ProcessStartInfo("wscript.exe", "\"" + Path.Combine(dir, "run-hidden.vbs") + "\" \"" + Path.Combine(dir, "set-mode.ps1") + "\" -Mode " + mode) { UseShellExecute = false });
        }
        catch { }
    }
}
