// ChargeSensors: what the Fast Charge card reads. Battery numbers come from Windows' own
// battery WMI classes. The graphics chip is read from Windows' GPU counters and the device's
// power state. Nothing here ever calls nvidia-smi: asking the driver can wake a sleeping chip.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

class BatteryReading
{
    public bool Present, PowerOnline, Charging;
    public double Watts;                 // power going into the battery
    public double DrawWatts;             // power taken out of the battery while unplugged
    public double Percent;               // 0..100, from the battery's own capacity numbers
    public double Shown;                 // the percent Windows shows in the taskbar (what the alerts follow)
    public long RemainingMwh, FullMwh;
}

class GpuApp
{
    public int Pid;
    public string Name, Path;
    public bool Closable;
}

class GpuReading
{
    public bool Present;                 // a separate graphics chip exists
    public bool? Asleep;                 // null = could not tell
    public List<GpuApp> Apps = new List<GpuApp>();
}

static class Sensors
{
    static ManagementObjectSearcher statusQuery, fullQuery;

    public static BatteryReading ReadBattery()
    {
        var b = new BatteryReading();
        try
        {
            if (statusQuery == null)
            {
                statusQuery = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryStatus");
                fullQuery = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryFullChargedCapacity");
            }
            foreach (ManagementObject o in statusQuery.Get())
            {
                b.Present = true;
                b.PowerOnline = Convert.ToBoolean(o["PowerOnline"]);
                b.Charging = Convert.ToBoolean(o["Charging"]);
                b.Watts = Convert.ToDouble(o["ChargeRate"]) / 1000.0;
                b.DrawWatts = Convert.ToDouble(o["DischargeRate"]) / 1000.0;
                b.RemainingMwh = Convert.ToInt64(o["RemainingCapacity"]);
                break;
            }
            foreach (ManagementObject o in fullQuery.Get()) { b.FullMwh = Convert.ToInt64(o["FullChargedCapacity"]); break; }
            if (b.FullMwh > 0) b.Percent = Math.Min(100.0, 100.0 * b.RemainingMwh / b.FullMwh);
            if (b.FullMwh <= 0) b.Present = false;
            float windows = System.Windows.Forms.SystemInformation.PowerStatus.BatteryLifePercent;
            b.Shown = windows >= 0 && windows <= 1 ? Math.Round(windows * 100) : Math.Round(b.Percent);
        }
        catch { b.Present = false; }
        return b;
    }

    // ---- graphics chip ----

    static string gpuLuid, gpuDeviceId;
    static bool gpuSearched;

    static void FindGpu()
    {
        gpuSearched = true;
        try
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX"))
            {
                if (key == null) return;
                foreach (var name in key.GetSubKeyNames())
                using (var sub = key.OpenSubKey(name))
                {
                    var description = sub.GetValue("Description") as string;
                    if (description == null || !Regex.IsMatch(description, "NVIDIA|Radeon RX|Radeon Pro", RegexOptions.IgnoreCase)) continue;
                    var luid = sub.GetValue("AdapterLuid");
                    if (luid is long) gpuLuid = string.Format("luid_0x{0:x8}_0x{1:x8}", (int)((long)luid >> 32), (uint)((long)luid & 0xFFFFFFFF));
                    foreach (ManagementObject o in new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController").Get())
                        if (Regex.IsMatch("" + o["Name"], "NVIDIA|Radeon RX|Radeon Pro", RegexOptions.IgnoreCase)) gpuDeviceId = "" + o["PNPDeviceID"];
                    return;
                }
            }
        }
        catch { }
    }

    public static GpuReading ReadGpu()
    {
        var r = new GpuReading();
        if (!gpuSearched) FindGpu();
        if (gpuLuid == null || gpuDeviceId == null) return r;
        r.Present = true;
        r.Asleep = DeviceSleeping(gpuDeviceId);
        try
        {
            var seen = new HashSet<int>();
            var category = new PerformanceCounterCategory("GPU Process Memory");
            foreach (var instance in category.GetInstanceNames())
            {
                if (instance.IndexOf(gpuLuid, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var m = Regex.Match(instance, @"^pid_(\d+)_");
                if (!m.Success) continue;
                int pid = int.Parse(m.Groups[1].Value);
                if (pid <= 4 || pid == Process.GetCurrentProcess().Id || !seen.Add(pid)) continue;
                using (var counter = new PerformanceCounter("GPU Process Memory", "Dedicated Usage", instance, true))
                    if (counter.NextSample().RawValue <= 0) continue;
                var app = Describe(pid);
                if (app != null) r.Apps.Add(app);
            }
        }
        catch { }
        return r;
    }

    // ---- device power state (CM_POWER_DATA: size, then the most recent D-state; 1 = D0 = awake) ----

    [StructLayout(LayoutKind.Sequential)]
    struct DevPropKey { public Guid Id; public uint Pid; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint dev, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint dev, ref DevPropKey key, out uint type, byte[] buffer, ref uint size, int flags);

    static bool? DeviceSleeping(string id)
    {
        try
        {
            uint dev;
            if (CM_Locate_DevNodeW(out dev, id, 0) != 0) return null;
            var key = new DevPropKey { Id = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 32 };   // DEVPKEY_Device_PowerData
            var buffer = new byte[256]; uint type, size = (uint)buffer.Length;
            if (CM_Get_DevNode_PropertyW(dev, ref key, out type, buffer, ref size, 0) != 0 || size < 8) return null;
            return BitConverter.ToInt32(buffer, 4) >= 2;
        }
        catch { return null; }
    }

    // ---- apps ----

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder name, ref int size);

    static string PathOf(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);   // query limited information
        if (h == IntPtr.Zero) return null;
        try { var sb = new StringBuilder(1024); int size = sb.Capacity; return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null; }
        finally { CloseHandle(h); }
    }

    static readonly string[] Generic = { "python", "pythonw", "node", "java", "javaw", "electron", "dotnet" };
    static readonly string[] Windows = { "explorer", "dwm", "csrss", "winlogon", "svchost", "searchhost", "searchapp", "startmenuexperiencehost",
        "shellexperiencehost", "textinputhost", "applicationframehost", "sihost", "fontdrvhost", "lsass", "services", "system", "taskmgr", "runtimebroker", "widgets" };

    // Never offers Close for Windows' own processes or anything it cannot identify.
    static GpuApp Describe(int pid)
    {
        Process p;
        try { p = Process.GetProcessById(pid); } catch { return null; }
        // A closed program can still be found while something else holds a handle to it, and its GPU counter
        // lingers until the driver lets go. Only a running program counts.
        try { if (p.HasExited) return null; } catch { }
        string path = PathOf(pid), exe = p.ProcessName;
        var app = new GpuApp { Pid = pid, Path = path, Name = exe };
        string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        bool system = path == null || path.StartsWith(windir, StringComparison.OrdinalIgnoreCase) || Array.IndexOf(Windows, exe.ToLowerInvariant()) >= 0
            || path.IndexOf(@"\WindowsApps\Microsoft.Windows", StringComparison.OrdinalIgnoreCase) >= 0 || p.SessionId == 0;
        if (system) { app.Name = path == null ? exe : "Windows"; app.Closable = false; return app; }
        app.Closable = true;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\";
        string description = null;
        try { var v = FileVersionInfo.GetVersionInfo(path); description = !string.IsNullOrEmpty(v.FileDescription) ? v.FileDescription : v.ProductName; } catch { }
        bool generic = Array.IndexOf(Generic, exe.ToLowerInvariant()) >= 0;
        if (generic || string.IsNullOrEmpty(description))
        {
            // python.exe inside ...\AppData\Local\HaramMute\python\ is HaramMute
            if (path.StartsWith(local, StringComparison.OrdinalIgnoreCase))
            {
                var parts = path.Substring(local.Length).Split('\\');
                int at = parts.Length > 2 && (parts[0] == "Programs" || parts[0] == "Packages") ? 1 : 0;
                if (parts.Length > at + 1) { app.Name = parts[at]; return app; }
            }
            if (!string.IsNullOrEmpty(p.MainWindowTitle) && generic) { app.Name = p.MainWindowTitle; return app; }
        }
        if (!string.IsNullOrEmpty(description) && !generic) app.Name = description.Trim();
        return app;
    }
}
