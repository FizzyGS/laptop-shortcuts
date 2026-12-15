// ConnectBuds: connects paired Bluetooth headphones or speakers with one click.
// Uses the Bluetooth audio driver's own "one-shot reconnect" request (the same
// thing Windows Settings > Connect does), so no drivers get reloaded.
//
// Windows answers that request at once, but the sound can take 10 to 15 seconds to
// come up when the headphones were fully disconnected. So this shows a small
// "Connecting" window until the headphones are linked (usually 1 to 5 seconds), then
// waits for the sound in the background, up to 35 seconds. Extra clicks are ignored.
// After the speaker comes up, it taps volume up + down so sound starts.
//
// Usage: ConnectBuds.exe ADDRESS NAME               connect
//        ConnectBuds.exe ADDRESS NAME /disconnect   disconnect

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class ConnectBuds
{

    // ---- Core Audio COM interfaces ----
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCo { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceTopology
    {
        [PreserveSig] int GetConnectorCount(out uint count);
        [PreserveSig] int GetConnector(uint index, out IConnector connector);
    }

    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IConnector
    {
        [PreserveSig] int GetConnectorType(out int type);
        [PreserveSig] int GetDataFlow(out int flow);
        [PreserveSig] int ConnectTo(IntPtr other);
        [PreserveSig] int Disconnect();
        [PreserveSig] int IsConnected(out bool connected);
        [PreserveSig] int GetConnectedTo(out IntPtr other);
        [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KSPROPERTY { public Guid Set; public int Id; public int Flags; }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IKsControl
    {
        [PreserveSig] int KsProperty(ref KSPROPERTY prop, int propLen, IntPtr data, int dataLen, out int returned);
    }

    static readonly Guid KSPROPSETID_BtAudio = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
    const int KSPROPERTY_ONESHOT_RECONNECT = 0;
    const int KSPROPERTY_ONESHOT_DISCONNECT = 1;
    const int KSPROPERTY_TYPE_GET = 1;
    const int CLSCTX_ALL = 23;
    const int DEVICE_STATE_ACTIVE = 1;
    const int DEVICE_STATEMASK_ALL = 0xF;
    const int eAll = 2;

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr h, string text, string caption, int type);

    // Is the radio link up? (It comes up several seconds before the sound does.)
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct BLUETOOTH_DEVICE_INFO
    {
        public int dwSize; public ulong Address; public uint ClassOfDevice;
        public int fConnected, fRemembered, fAuthenticated;
        public long LastSeen1, LastSeen2, LastUsed1, LastUsed2;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string szName;
    }
    [DllImport("bthprops.cpl")] static extern int BluetoothGetDeviceInfo(IntPtr radio, ref BLUETOOTH_DEVICE_INFO info);

    static bool LinkUp(string address)
    {
        var info = new BLUETOOTH_DEVICE_INFO { dwSize = Marshal.SizeOf(typeof(BLUETOOTH_DEVICE_INFO)), Address = Convert.ToUInt64(address, 16) };
        return BluetoothGetDeviceInfo(IntPtr.Zero, ref info) == 0 && info.fConnected != 0;
    }

    const int WaitSeconds = 35;
    const int AskAgainSeconds = 12;   // only while the link is still down; asking more often gets in the way

    // Small status window that does not take focus from what you are doing
    class StatusWindow : Form
    {
        readonly Label label = new Label();
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000088; return p; } } // no activate, tool window, topmost
        public StatusWindow(string text)
        {
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false;
            BackColor = Color.FromArgb(32, 32, 36);
            label.ForeColor = Color.White; label.Font = new Font("Segoe UI", 11); label.AutoSize = true;
            label.Padding = new Padding(18, 14, 18, 14); label.Text = text;
            Controls.Add(label); AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - 20, area.Bottom - Height - 20);
        }
        public void SayAndClose(string text)
        {
            label.Text = text;
            var timer = new System.Windows.Forms.Timer { Interval = 800 };
            timer.Tick += (s, e) => { timer.Stop(); Close(); };
            timer.Start();
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length < 2 || args[0].Length != 12)
        {
            MessageBoxW(IntPtr.Zero, "Usage: ConnectBuds.exe ADDRESS NAME [/disconnect]", "Connect Bluetooth audio", 0x30);
            return 2;
        }
        string address = args[0].ToUpperInvariant(), name = args[1];
        bool disconnect = args.Length > 2 && args[2].ToLowerInvariant() == "/disconnect";

        bool first;
        using (new Mutex(true, "ConnectBuds-" + address, out first))
        {
            if (!first) return 0;   // already connecting
            string error = null;
            if (disconnect) error = Run(address, name, true, null);
            else
            {
                Application.EnableVisualStyles();
                var window = new StatusWindow("Connecting " + name + "...");
                var worker = new Thread(() =>
                {
                    bool linked = false;
                    error = Run(address, name, false, () =>
                    {
                        linked = true;
                        window.BeginInvoke((Action)(() => window.SayAndClose(name + " connected")));
                    });
                    if (!linked) window.BeginInvoke((Action)window.Close);
                });
                worker.IsBackground = true;
                window.Shown += (s, e) => worker.Start();
                Application.Run(window);
                worker.Join();   // the window is gone, the sound may still be coming up
            }
            if (error == null) return 0;
            MessageBoxW(IntPtr.Zero, error, "Connect Bluetooth audio", 0x30);
            return 1;
        }
    }

    // Returns null when it worked, otherwise the message to show.
    // Calls onLinked once, as soon as the headphones are linked.
    static string Run(string address, string name, bool disconnect, Action onLinked)
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            var speakers = new List<string>();
            var filters = new List<string>();
            FindAudio(enumerator, address, speakers, filters);
            if (filters.Count == 0) return "Couldn't find " + name + ". Is it still paired with this PC?";
            if (disconnect) { Ask(enumerator, filters, KSPROPERTY_ONESHOT_DISCONNECT); return null; }
            if (AnyActive(enumerator, speakers)) { onLinked(); return null; }   // already connected

            var clock = System.Diagnostics.Stopwatch.StartNew();
            Ask(enumerator, filters, KSPROPERTY_ONESHOT_RECONNECT);
            double lastAsk = 0;
            bool linked = false;
            while (clock.Elapsed.TotalSeconds < WaitSeconds)
            {
                bool active = AnyActive(enumerator, speakers);
                if (!linked && (active || LinkUp(address))) { linked = true; onLinked(); }
                if (active)
                {
                    Thread.Sleep(300); // let Windows switch the default output
                    TapKey(0xAF);      // VK_VOLUME_UP
                    TapKey(0xAE);      // VK_VOLUME_DOWN
                    return null;
                }
                double now = clock.Elapsed.TotalSeconds;
                if (now - lastAsk >= AskAgainSeconds && !LinkUp(address))
                {
                    Ask(enumerator, filters, KSPROPERTY_ONESHOT_RECONNECT);
                    lastAsk = now;
                }
                Thread.Sleep(100);
            }
            return "Couldn't connect to " + name + ". Check it is switched on (or out of its case) and not busy with your phone.";
        }
        catch (Exception ex) { return ex.Message; }
    }

    // Collects the speakers that belong to this Bluetooth address and the driver objects that control them
    static void FindAudio(IMMDeviceEnumerator enumerator, string address, List<string> speakers, List<string> filters)
    {
        IMMDeviceCollection all;
        Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(eAll, DEVICE_STATEMASK_ALL, out all));
        uint count; all.GetCount(out count);
        Guid iidTopology = typeof(IDeviceTopology).GUID;
        for (uint i = 0; i < count; i++)
        {
            try
            {
                IMMDevice ep; if (all.Item(i, out ep) != 0) continue;
                object o; if (ep.Activate(ref iidTopology, CLSCTX_ALL, IntPtr.Zero, out o) != 0) continue;
                IConnector conn; if (((IDeviceTopology)o).GetConnector(0, out conn) != 0) continue;
                string filterId; if (conn.GetDeviceIdConnectedTo(out filterId) != 0 || filterId == null) continue;
                if (filterId.ToUpperInvariant().IndexOf(address) < 0) continue;
                string id; ep.GetId(out id);
                if (id != null && id.StartsWith("{0.0.0.")) speakers.Add(id); // {0.0.0.*} = render endpoints
                if (!filters.Contains(filterId)) filters.Add(filterId);
            }
            catch { }
        }
    }

    static void Ask(IMMDeviceEnumerator enumerator, List<string> filters, int request)
    {
        Guid iidKs = typeof(IKsControl).GUID;
        foreach (var id in filters)
        {
            try
            {
                IMMDevice filter; if (enumerator.GetDevice(id, out filter) != 0) continue;
                object ks; if (filter.Activate(ref iidKs, CLSCTX_ALL, IntPtr.Zero, out ks) != 0) continue;
                var prop = new KSPROPERTY { Set = KSPROPSETID_BtAudio, Id = request, Flags = KSPROPERTY_TYPE_GET };
                int returned;
                ((IKsControl)ks).KsProperty(ref prop, Marshal.SizeOf(typeof(KSPROPERTY)), IntPtr.Zero, 0, out returned);
            }
            catch { }
        }
    }

    static bool AnyActive(IMMDeviceEnumerator enumerator, List<string> speakers)
    {
        foreach (var id in speakers)
        {
            IMMDevice d; int state;
            if (enumerator.GetDevice(id, out d) == 0 && d.GetState(out state) == 0 && state == DEVICE_STATE_ACTIVE) return true;
        }
        return false;
    }

    static void TapKey(byte vk)
    {
        keybd_event(vk, 0, 0, IntPtr.Zero);
        keybd_event(vk, 0, 2, IntPtr.Zero); // KEYEVENTF_KEYUP
    }
}
