// ConnectBuds: connects paired Bluetooth headphones or speakers instantly.
// Uses the Bluetooth audio driver's own "one-shot reconnect" request (the same
// thing Windows Settings > Connect does), so no drivers get reloaded.
// After the speaker comes up, it taps volume up + down so sound starts.
//
// Usage: ConnectBuds.exe ADDRESS NAME               connect
//        ConnectBuds.exe ADDRESS NAME /disconnect   disconnect

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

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
    const int eRender = 0, eAll = 2;

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr h, string text, string caption, int type);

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
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            IMMDeviceCollection all;
            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(eAll, DEVICE_STATEMASK_ALL, out all));

            uint count; all.GetCount(out count);
            var filtersDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var speakers = new List<string>();
            Guid iidTopology = typeof(IDeviceTopology).GUID;
            Guid iidKs = typeof(IKsControl).GUID;

            for (uint i = 0; i < count; i++)
            {
                try
                {
                    IMMDevice ep; if (all.Item(i, out ep) != 0) continue;
                    object o; if (ep.Activate(ref iidTopology, CLSCTX_ALL, IntPtr.Zero, out o) != 0) continue;
                    var topo = (IDeviceTopology)o;
                    IConnector conn; if (topo.GetConnector(0, out conn) != 0) continue;
                    string filterId; if (conn.GetDeviceIdConnectedTo(out filterId) != 0 || filterId == null) continue;
                    if (filterId.ToUpperInvariant().IndexOf(address) < 0) continue;

                    int flow; conn.GetDataFlow(out flow);
                    // Endpoint's connector flow is opposite to the endpoint: render endpoints have an "In" (1) connector
                    string epId; ep.GetId(out epId);
                    if (epId != null && epId.StartsWith("{0.0.0.")) speakers.Add(epId); // {0.0.0.*} = render endpoints

                    if (!filtersDone.Add(filterId)) continue;
                    IMMDevice filterDev; if (enumerator.GetDevice(filterId, out filterDev) != 0) continue;
                    object ks; if (filterDev.Activate(ref iidKs, CLSCTX_ALL, IntPtr.Zero, out ks) != 0) continue;
                    var prop = new KSPROPERTY
                    {
                        Set = KSPROPSETID_BtAudio,
                        Id = disconnect ? KSPROPERTY_ONESHOT_DISCONNECT : KSPROPERTY_ONESHOT_RECONNECT,
                        Flags = KSPROPERTY_TYPE_GET
                    };
                    int ret;
                    ((IKsControl)ks).KsProperty(ref prop, Marshal.SizeOf(typeof(KSPROPERTY)), IntPtr.Zero, 0, out ret);
                }
                catch { }
            }

            if (filtersDone.Count == 0)
            {
                MessageBoxW(IntPtr.Zero, "Couldn't find " + name + ". Is it still paired with this PC?", "Connect Bluetooth audio", 0x30);
                return 1;
            }
            if (disconnect) return 0;

            // Wait (up to 10 s) for the speaker to come up, then wake the audio
            // with volume up + down, which is what made sound start before.
            for (int t = 0; t < 100; t++)
            {
                foreach (var id in speakers)
                {
                    IMMDevice d; int state;
                    if (enumerator.GetDevice(id, out d) == 0 && d.GetState(out state) == 0 && state == DEVICE_STATE_ACTIVE)
                    {
                        Thread.Sleep(300); // let Windows switch the default output
                        TapKey(0xAF);      // VK_VOLUME_UP
                        TapKey(0xAE);      // VK_VOLUME_DOWN
                        return 0;
                    }
                }
                Thread.Sleep(100);
            }
            MessageBoxW(IntPtr.Zero, "Couldn't connect to " + name + ". Check it is switched on (or out of its case) and not busy with your phone.", "Connect Bluetooth audio", 0x30);
            return 1;
        }
        catch (Exception ex)
        {
            MessageBoxW(IntPtr.Zero, ex.Message, "Connect Bluetooth audio", 0x10);
            return 1;
        }
    }

    static void TapKey(byte vk)
    {
        keybd_event(vk, 0, 0, IntPtr.Zero);
        keybd_event(vk, 0, 2, IntPtr.Zero); // KEYEVENTF_KEYUP
    }
}
