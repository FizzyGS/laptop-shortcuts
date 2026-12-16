# Shared helpers: screen, resolution, brightness, Windows power mode, CPU turbo, saved mode choices, notifications.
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
  // The largest size the main display supports ("Full") and the one it uses now
  public static string FullSize() {
    int best = 0; string s = ""; var d = New();
    for (int i = 0; EnumDisplaySettings(null, i, ref d); i++)
      if (d.dmBitsPerPel >= 24 && d.dmPelsWidth * d.dmPelsHeight > best) { best = d.dmPelsWidth * d.dmPelsHeight; s = d.dmPelsWidth + "x" + d.dmPelsHeight; }
    return s;
  }
  public static string CurrentSize() { var c = Current(); return c.dmPelsWidth + "x" + c.dmPelsHeight; }
  // Changes the resolution. Windows is asked to test the size first (CDS_TEST), so an unsupported size changes nothing.
  // Keeps the refresh rate when the new size has it, otherwise takes the highest. Returns 0 when done.
  public static int SetSize(int w, int h) {
    var c = Current(); if (c.dmPelsWidth == w && c.dmPelsHeight == h) return 0;
    int best = 0; bool keep = false; var d = New();
    for (int i = 0; EnumDisplaySettings(null, i, ref d); i++)
      if (d.dmPelsWidth == w && d.dmPelsHeight == h && d.dmBitsPerPel == c.dmBitsPerPel) {
        if (d.dmDisplayFrequency == c.dmDisplayFrequency) keep = true;
        if (d.dmDisplayFrequency > best) best = d.dmDisplayFrequency;
      }
    if (best == 0) return -100;
    c.dmPelsWidth = w; c.dmPelsHeight = h; c.dmDisplayFrequency = keep ? c.dmDisplayFrequency : best;
    c.dmFields = 0x80000 | 0x100000 | 0x400000;
    int test = ChangeDisplaySettingsEx(null, ref c, IntPtr.Zero, 2, IntPtr.Zero);
    if (test != 0) return test;
    return ChangeDisplaySettingsEx(null, ref c, IntPtr.Zero, 1, IntPtr.Zero);
  }  public static int SetHz(int hz) {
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

function Test-HasBattery { [bool](Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue) }

$DataDir = "$env:LOCALAPPDATA\LaptopShortcuts"

# ---- the choices saved for each mode (written by the setup window, settings.json) ----
function Get-DefaultChoice([string]$Mode) {
  # What each mode did before there was a setup, so clicking straight through changes nothing
  switch ($Mode) {
    'MaxBattery'     { [pscustomobject]@{ refresh = '60';   resolution = 'full'; brightness = 35;    turbo = $false } }
    'MaxPerformance' { [pscustomobject]@{ refresh = 'Auto'; resolution = 'full'; brightness = $null; turbo = $true } }
    default          { [pscustomobject]@{ refresh = 'Auto'; resolution = 'full'; brightness = $null; turbo = $false } }
  }
}

# $null when there is no valid saved choice for this mode (no file, broken file, odd values)
function Get-SavedChoice([string]$Mode) {
  try {
    $c = (Get-Content "$DataDir\settings.json" -Raw -ErrorAction Stop | ConvertFrom-Json).$Mode
    if (-not $c) { return $null }
    $refresh = "$($c.refresh)"; $hz = 0
    if ($refresh -ne 'Auto' -and -not ([int]::TryParse($refresh, [ref]$hz) -and $hz -ge 20 -and $hz -le 1000)) { return $null }
    if ("$($c.resolution)" -notmatch '^(full|\d{3,5}x\d{3,5})$') { return $null }
    if ($c.turbo -isnot [bool]) { return $null }
    $b = $null
    if ($null -ne $c.brightness) { $b = [Math]::Max(1, [Math]::Min(100, [int]$c.brightness)) }
    [pscustomobject]@{ refresh = $refresh; resolution = "$($c.resolution)"; brightness = $b; turbo = [bool]$c.turbo }
  } catch { $null }
}

function Get-ModeChoice([string]$Mode) { $c = Get-SavedChoice $Mode; if ($c) { $c } else { Get-DefaultChoice $Mode } }

# 'full' = the largest size the screen supports. A size the screen does not support is skipped.
function Set-Resolution([string]$Choice) {
  $size = if ($Choice -eq 'full') { [LaptopShortcuts.Native]::FullSize() } else { $Choice }
  if ($size -notmatch '^(\d+)x(\d+)$') { return }
  [void][LaptopShortcuts.Native]::SetSize([int]$Matches[1], [int]$Matches[2])
}

# 'Auto' = 60 Hz on battery, the highest rate plugged in. A number picks the closest rate the screen has.
function Set-RefreshChoice([string]$Choice) {
  if ($Choice -eq 'Auto') { if (Test-OnBattery) { Set-RefreshRate Low } else { Set-RefreshRate High }; return }
  $rates = @([LaptopShortcuts.Native]::Rates())
  if ($rates.Count -lt 2) { return }
  $hz = [int]$Choice
  $pick = $rates | Sort-Object { [Math]::Abs($_ - $hz) } | Select-Object -First 1
  [void][LaptopShortcuts.Native]::SetHz($pick)
}

# Screen off holds the CPU to 20%. This undoes it, also after a crash left it behind (cpucap.txt keeps the old values).
function Clear-CpuCap {
  # Screen off also lowers the brightness and keeps the old level in brightness-before.txt
  $bf = "$DataDir\brightness-before.txt"
  if (Test-Path $bf) { $level = 0; if ([int]::TryParse((Get-Content $bf -Raw).Trim(), [ref]$level) -and $level -ge 1) { for ($i = 0; $i -lt 8; $i++) { Set-Brightness ([Math]::Min(100, $level)); Start-Sleep -Milliseconds 400; if ((Get-CimInstance -Namespace root/wmi WmiMonitorBrightness -ErrorAction SilentlyContinue).CurrentBrightness -eq $level) { break } } }; Remove-Item $bf -Force -ErrorAction SilentlyContinue }
  $f = "$DataDir\cpucap.txt"
  if (-not (Test-Path $f)) { return }
  $v = @((Get-Content $f -Raw).Trim() -split '\s+')
  $ac = 100; $dc = 100
  if ($v.Count -eq 2 -and [int]::TryParse($v[0], [ref]$ac) -and [int]::TryParse($v[1], [ref]$dc)) { } else { $ac = 100; $dc = 100 }
  powercfg /setacvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX $ac
  powercfg /setdcvalueindex SCHEME_CURRENT SUB_PROCESSOR PROCTHROTTLEMAX $dc
  powercfg /setactive SCHEME_CURRENT
  Remove-Item $f -Force -ErrorAction SilentlyContinue
}
function Get-Config { Get-Content "$PSScriptRoot\config.json" -Raw | ConvertFrom-Json }
