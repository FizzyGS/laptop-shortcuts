// GameSetup: the window for one game (Sifu or Destiny 2): pick a mode, change its graphics, press Play.
// The choices are saved in games.json; game-launcher.ps1 writes them into the game's own settings file.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

class GameChoice { public string Resolution = "full"; public int Quality = 2, Fps = 90; }   // Fps 0 = no limit

static class Games
{
    public static readonly List<string> Keys = new List<string> { "Sifu", "Destiny2" };
    public static string Title(string game) { return game == "Destiny2" ? "Destiny 2" : game; }
    static string FilePath { get { return Path.Combine(Settings.Folder, "games.json"); } }

    public static bool Running(string game) { return Process.GetProcessesByName(game == "Sifu" ? "Sifu-Win64-Shipping" : "destiny2").Length > 0; }

    // The game's own settings file. Destiny 2 only makes it the first time it runs.
    public static bool HasSettings(string game)
    {
        return File.Exists(game == "Sifu"
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Sifu\Saved\Config\WindowsClient\GameUserSettings.ini")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Bungie\DestinyPC\prefs\cvars.xml"));
    }

    public static bool Installed(string game)
    {
        if (game == "Sifu") return HasSettings(game);
        try
        {
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (steam == null) return false;
            var folders = new List<string> { steam };
            foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(steam, @"steamapps\libraryfolders.vdf")), "\"path\"\\s+\"([^\"]+)\"")) folders.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            return folders.Exists(f => File.Exists(Path.Combine(f, @"steamapps\appmanifest_1085660.acf")));
        }
        catch { return false; }
    }

    public static GameChoice Default(string mode, List<Display.Mode> sizes)
    {
        if (mode == "MaxPerformance") return new GameChoice { Quality = 3, Fps = 0 };
        if (mode != "MaxBattery") return new GameChoice();
        var small = sizes.Find(s => s.W == 1920);
        return new GameChoice { Resolution = small == null || small == sizes[0] ? "full" : small.W + "x" + small.H, Quality = 1, Fps = 60 };
    }

    static Dictionary<string, object> ReadAll()
    {
        try { return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(FilePath)) ?? new Dictionary<string, object>(); }
        catch { return new Dictionary<string, object>(); }
    }

    static Dictionary<string, object> Part(Dictionary<string, object> from, string key)
    {
        object o; return from.TryGetValue(key, out o) ? o as Dictionary<string, object> : null;
    }

    public static Dictionary<string, GameChoice> Load(string game, List<Display.Mode> sizes, out bool combo)
    {
        var saved = Part(ReadAll(), game) ?? new Dictionary<string, object>();
        object c; combo = !(saved.TryGetValue("combo", out c) && c is bool && !(bool)c);
        var result = new Dictionary<string, GameChoice>();
        foreach (var mode in Settings.Modes)
        {
            result[mode] = Default(mode, sizes);
            try
            {
                var d = Part(saved, mode); if (d == null) continue;
                var g = new GameChoice { Resolution = "" + d["resolution"], Quality = Convert.ToInt32(d["quality"]), Fps = Convert.ToInt32(d["fps"]) };
                if (g.Quality >= 0 && g.Quality <= 3 && g.Fps >= 0 && g.Fps <= 360 && Regex.IsMatch(g.Resolution, @"^(full|\d{3,5}x\d{3,5})$")) result[mode] = g;
            }
            catch { }
        }
        return result;
    }

    public static void Save(string game, Dictionary<string, GameChoice> choices, bool combo)
    {
        var all = ReadAll(); var part = new Dictionary<string, object> { { "combo", combo } };
        foreach (var c in choices) part[c.Key] = new Dictionary<string, object> { { "resolution", c.Value.Resolution }, { "quality", c.Value.Quality }, { "fps", c.Value.Fps } };
        all[game] = part;
        Directory.CreateDirectory(Settings.Folder);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, new JavaScriptSerializer().Serialize(all));
        if (File.Exists(FilePath)) File.Delete(FilePath);
        File.Move(temp, FilePath);
    }

    public static void SaveDefaults()
    {
        foreach (var g in Keys) { bool combo; var c = Load(g, Display.Sizes(), out combo); Save(g, c, combo); }
    }
}

class GameWindow : CardForm
{
    static readonly int[] Limits = { 60, 90, 120, 0 };

    // test: build the window and exit (CI)
    public static int Run(string game, bool test)
    {
        bool created;
        using (var mutex = new System.Threading.Mutex(true, "LaptopShortcuts.Game." + game, out created))
        {
            if (!created) return 1;
            var window = new GameWindow(game);
            if (test) { var h = window.Handle; return 0; }
            Application.Run(window);
            return 0;
        }
    }

    readonly string game;
    readonly List<Display.Mode> sizes = Display.Sizes();
    readonly Dictionary<string, GameChoice> choices;
    readonly Segmented modePick, resolution, quality, limit, combo;
    readonly Label title, note, resolutionName, qualityName, limitName, comboName;
    readonly Button close, save, play;
    readonly string modeOn;   // the laptop mode that is on, null when none
    string mode; bool loading;

    GameWindow(string game) : base(Games.Title(game))
    {
        this.game = game;
        bool comboOn; choices = Games.Load(game, sizes, out comboOn);
        mode = Settings.Modes[0];
        try { string m = File.ReadAllText(Path.Combine(Settings.Folder, "current-mode.txt")).Trim(); if (Settings.Modes.IndexOf(m) >= 0) mode = modeOn = m; } catch { }

        title = NewLabel(Games.Title(game), Ink); title.Font = new Font("Segoe UI Semibold", 16 * Zoom, GraphicsUnit.Pixel);
        note = NewLabel(Games.Running(game) ? "The game is running: Play switches the laptop now, the graphics change at the next start."
            : !Games.HasSettings(game) ? "First time: Play starts the game with its own graphics. From the next start on, the choices below apply."
            : "Play sets these graphics, switches the laptop to the mode and starts the game.", Quiet);
        modePick = Add(new Segmented(Settings.ModeNames, Settings.Modes.IndexOf(mode)));
        resolutionName = NewLabel("Resolution", Quiet);
        var items = new List<string>();
        for (int i = 0; i < sizes.Count; i++) items.Add(i == 0 ? "Full" : sizes[i].W + "x" + sizes[i].H);
        if (items.Count == 0) items.Add("Full");
        resolution = Add(new Segmented(items.ToArray(), 0));
        qualityName = NewLabel("Graphics quality", Quiet);
        quality = Add(new Segmented(new[] { "Low", "Medium", "High", game == "Sifu" ? "Epic" : "Highest" }, 0));
        limitName = NewLabel("Frame rate limit", Quiet);
        limit = Add(new Segmented(new[] { "60", "90", "120", "None" }, 0));
        comboName = NewLabel("Front side mouse button = left + right click", Quiet);
        combo = Add(new Segmented(new[] { "On", "Off" }, comboOn ? 0 : 1));
        comboName.Visible = combo.Visible = game == "Sifu";   // Bungie bans input macros, so Destiny 2 never gets this
        close = NewIconButton("Close", DrawX); close.Click += (s, e) => Close();
        save = NewButton("Save", Track); save.Click += (s, e) => { Save(); if (modeOn != null) Launch(modeOn, true); Close(); };
        play = NewButton("Play", Ink); play.ForeColor = Card; play.Click += (s, e) => { Save(); Launch(mode, false); Close(); };
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        modePick.Changed += () => { mode = Settings.Modes[modePick.Selected]; LoadChoice(); };
        resolution.Changed += Keep; quality.Changed += Keep; limit.Changed += Keep;
        LoadChoice();
        Arrange();
    }

    T Add<T>(T c) where T : Segmented { c.Scaling = Zoom; c.Font = new Font("Segoe UI", 13 * Zoom, GraphicsUnit.Pixel); Controls.Add(c); return c; }

    void LoadChoice()
    {
        loading = true;
        var c = choices[mode];
        resolution.Selected = Math.Max(0, sizes.FindIndex(s => s.W + "x" + s.H == c.Resolution));
        quality.Selected = c.Quality;
        int at = Array.IndexOf(Limits, c.Fps); limit.Selected = at < 0 ? 0 : at;
        loading = false;
    }

    // Remembers the choices of this mode, so looking at another mode first does not lose them
    void Keep()
    {
        if (loading) return;
        var c = choices[mode];
        c.Resolution = resolution.Selected == 0 ? "full" : sizes[resolution.Selected].W + "x" + sizes[resolution.Selected].H;
        c.Quality = quality.Selected; c.Fps = Limits[limit.Selected];
    }

    void Save() { Games.Save(game, choices, combo.Selected == 0); Log.Write("game", game + " choices saved"); }

    void Launch(string which, bool onlySettings)
    {
        string dir = Path.GetDirectoryName(Application.ExecutablePath);
        Log.Write("game", (onlySettings ? "settings for " : "starting ") + game + ", " + which);
        Process.Start(new ProcessStartInfo("wscript.exe", "\"" + Path.Combine(dir, "run-hidden.vbs") + "\" \"" + Path.Combine(dir, "game-launcher.ps1") + "\" -Game " + game + " -Mode " + which + (onlySettings ? " -NoLaunch" : "")) { UseShellExecute = false });
    }

    void Arrange()
    {
        int pad = S(20), width = S(440), inner = width - 2 * pad, y = S(14);
        close.SetBounds(width - pad - S(24), S(12), S(32), S(32));
        title.SetBounds(pad - S(3), y, inner - S(50), S(24)); y += S(28);
        int h = TextRenderer.MeasureText(note.Text + " ", Font, new Size(inner, 0), TextFormatFlags.WordBreak).Height;
        note.SetBounds(pad - S(3), y, inner + S(3), h + S(2)); y += h + S(14);
        modePick.SetBounds(pad, y, inner, modePick.HeightFor(inner)); y += modePick.Height + S(16);
        y = Row(resolutionName, resolution, pad, inner, y);
        y = Row(qualityName, quality, pad, inner, y);
        y = Row(limitName, limit, pad, inner, y);
        if (game == "Sifu") y = Row(comboName, combo, pad, inner, y);
        y += S(2);
        int half = (inner - S(8)) / 2;
        save.SetBounds(pad, y, half, S(36)); play.SetBounds(pad + half + S(8), y, inner - half - S(8), S(36)); y += S(36);
        int height = y + S(16);
        var area = Screen.PrimaryScreen.WorkingArea;
        SetBounds(area.Right - width - S(20), area.Bottom - height - S(20), width, height);
    }

    int Row(Label name, Segmented control, int pad, int inner, int y)
    {
        name.SetBounds(pad - S(3), y, inner, S(20)); y += S(22);
        control.SetBounds(pad, y, inner, control.HeightFor(inner));
        return y + control.Height + S(16);
    }
}