// SifuCombo: front side mouse button = Left click + Right click together, only while Sifu is in front.
// Usage: SifuCombo.exe [x1|x2]   (x2 = front side button, default)
// Waits up to 3 min for Sifu to start, then quits on its own when Sifu closes.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class SifuCombo
{
    delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public MOUSEINPUT mi; }

    const int WH_MOUSE_LL = 14, WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;
    const uint LEFTDOWN = 0x2, LEFTUP = 0x4, RIGHTDOWN = 0x8, RIGHTUP = 0x10, INJECTED = 0x1;
    const string GameExe = "Sifu-Win64-Shipping";

    static HookProc proc = Hook;   // kept alive so the GC never collects it
    static int button = 2;         // XBUTTON1 = back, XBUTTON2 = front
    static bool held;

    static bool SifuInFront()
    {
        uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        try { return Process.GetProcessById((int)pid).ProcessName.Equals(GameExe, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    static void Send(uint a, uint b)
    {
        var inp = new INPUT[2];
        inp[0].mi.dwFlags = a; inp[1].mi.dwFlags = b;   // type 0 = mouse
        SendInput(2, inp, Marshal.SizeOf(typeof(INPUT)));
    }

    static IntPtr Hook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_XBUTTONDOWN || msg == WM_XBUTTONUP)
            {
                var d = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                if ((d.flags & INJECTED) == 0 && (d.mouseData >> 16) == button)
                {
                    if (msg == WM_XBUTTONDOWN && SifuInFront()) { held = true; Send(LEFTDOWN, RIGHTDOWN); return (IntPtr)1; }
                    if (msg == WM_XBUTTONUP && held) { held = false; Send(LEFTUP, RIGHTUP); return (IntPtr)1; }
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0].ToLower() == "x1") button = 1;
        bool fresh; var mtx = new Mutex(true, "SifuComboRemap", out fresh);
        if (!fresh) return;   // already running

        // wait for the game (max 3 minutes)
        for (int i = 0; i < 180 && Process.GetProcessesByName(GameExe).Length == 0; i++) Thread.Sleep(1000);
        if (Process.GetProcessesByName(GameExe).Length == 0) return;

        SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(null), 0);
        var t = new System.Windows.Forms.Timer { Interval = 5000 };
        t.Tick += (s, e) => { if (Process.GetProcessesByName(GameExe).Length == 0) Application.Exit(); };
        t.Start();
        Application.Run();
        GC.KeepAlive(mtx);
    }
}
