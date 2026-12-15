# Shared helpers: screen, brightness, Windows power mode, CPU turbo, notifications.
if (-not ('LaptopShortcuts.Native' -as [type])) {
Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices;
namespace LaptopShortcuts { public static class Native {
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  public struct DEVMODE {
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string dmDeviceName;
    public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
    public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
    public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string dmFormName;
    public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
    public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
  }
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr lp);
  [DllImport("powrprof.dll")] public static extern uint PowerSetActiveOverlayScheme(ref Guid g);
  [DllImport("powrprof.dll")] public static extern uint PowerGetActualOverlayScheme(out Guid g);
  static DEVMODE New() { var d = new DEVMODE(); d.dmSize = (short)Marshal.SizeOf(d); return d; }
  static DEVMODE Current() { var d = New(); EnumDisplaySettings(null, -1, ref d); return d; }
  // Refresh rates the main display supports at its current resolution
  public static int[] Rates() {
    var c = Current(); var set = new SortedSet<int>(); var d = New();
    for (int i = 0; EnumDisplaySettings(null, i, ref d); i++)
      if (d.dmPelsWidth == c.dmPelsWidth && d.dmPelsHeight == c.dmPelsHeight && d.dmDisplayFrequency > 1) set.Add(d.dmDisplayFrequency);
    var a = new int[set.Count]; set.CopyTo(a); return a;
  }
  // Every "WIDTHxHEIGHT" the main display supports
  public static string[] Sizes() {
    var set = new HashSet<string>(); var d = New();
    for (int i = 0; EnumDisplaySettings(null, i, ref d); i++) set.Add(d.dmPelsWidth + "x" + d.dmPelsHeight);
    var a = new string[set.Count]; set.CopyTo(a); return a;
  }
  public static int SetHz(int hz) {
    var d = Current(); if (d.dmDisplayFrequency == hz) return 0;
    d.dmDisplayFrequency = hz; d.dmFields = 0x400000; return ChangeDisplaySettingsEx(null, ref d, IntPtr.Zero, 1, IntPtr.Zero);
  }
} }
'@
}

function Test-OnBattery {
  Add-Type -AssemblyName System.Windows.Forms
  [Windows.Forms.SystemInformation]::PowerStatus.PowerLineStatus -eq 'Offline'
}

# High = the fastest rate the screen supports. Low = 60 Hz, or the closest rate above it.
function Set-RefreshRate([ValidateSet('Low','High')][string]$Level) {
  $rates = @([LaptopShortcuts.Native]::Rates())
  if ($rates.Count -lt 2) { return }
  $hz = $rates[-1]
  if ($Level -eq 'Low') { $hz = if ($rates -contains 60) { 60 } else { @($rates | Where-Object { $_ -ge 59 })[0] } }
  if ($hz) { [void][LaptopShortcuts.Native]::SetHz($hz) }
}

# Does nothing on screens Windows cannot dim (desktops, most external monitors)
function Set-Brightness([int]$Percent) {
  try {
    Get-CimInstance -Namespace root/WMI WmiMonitorBrightnessMethods -ErrorAction Stop |
      Invoke-CimMethod -MethodName WmiSetBrightness -Arguments @{ Timeout = 0; Brightness = [byte]$Percent } -ErrorAction Stop | Out-Null
  } catch {}
}

# Same as Settings > System > Power > Power mode
$PowerModes = @{
  Efficiency  = '961cc777-2547-4f9d-8174-7d86181b8a7a'
  Balanced    = '00000000-0000-0000-0000-000000000000'
  Performance = 'ded574b5-45a0-4f42-8737-46345c09c238'
}
function Set-PowerMode([string]$Name) { $g = [Guid]$PowerModes[$Name]; [void][LaptopShortcuts.Native]::PowerSetActiveOverlayScheme([ref]$g) }

# Turbo off = boost mode 0 and a 99% CPU cap. Works on Intel and AMD.
function Set-Turbo([bool]$PluggedIn, [bool]$OnBattery) {
  $values = @{ $true = @(2, 100); $false = @(0, 99) }
  $ac = $values[$PluggedIn]; $dc = $values[$OnBattery]
  powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PERFBOOSTMODE $ac[0]
  powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX $ac[1]
  powercfg /setdcvalueindex SCHEME_CURRENT SUB_PROCESSOR PERFBOOSTMODE $dc[0]
  powercfg /setdcvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX $dc[1]
  powercfg /setactive SCHEME_CURRENT
}

function Show-Toast([string]$Message) {
  try {
    $x = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
    $xml = $x::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText01)
    $xml.GetElementsByTagName('text')[0].AppendChild($xml.CreateTextNode($Message)) | Out-Null
    $x::CreateToastNotifier('{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe').Show([Windows.UI.Notifications.ToastNotification]::new($xml))
  } catch {}
}

function Get-Config { Get-Content "$PSScriptRoot\config.json" -Raw | ConvertFrom-Json }
