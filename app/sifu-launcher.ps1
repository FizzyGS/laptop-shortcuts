# Sifu launcher (Epic Games version): pick a mode, it writes Sifu's graphics settings, switches the laptop mode,
# starts the side-button combo and launches the game. -Mode skips the window. -NoLaunch only writes the settings.
param([ValidateSet('','MaxBattery','QuietGaming','MaxPerformance')][string]$Mode, [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib.ps1"
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$Config  = "$env:LOCALAPPDATA\Sifu\Saved\Config\WindowsClient"
$Backup  = "$env:LOCALAPPDATA\LaptopShortcuts\sifu-backup"
$EpicUri = 'com.epicgames.launcher://apps/d36336f190094951873ed6138ac208d8?action=launch&silent=true'

# Native = the biggest resolution the screen supports. Battery = 1920 wide in the same shape, if the screen has it.
$sizes = [LaptopShortcuts.Native]::Sizes() | ForEach-Object { $w, $h = $_ -split 'x'; [pscustomobject]@{ W = [int]$w; H = [int]$h } }
$native = $sizes | Sort-Object { $_.W * $_.H } | Select-Object -Last 1
$small = $sizes | Where-Object { $_.W -eq 1920 -and [math]::Abs($_.W / $_.H - $native.W / $native.H) -lt 0.02 } | Select-Object -First 1
if (-not $small) { $small = $native }

# Quality: 0 Low, 1 Medium, 2 High, 3 Epic
$Presets = [ordered]@{
  MaxBattery     = @{ Title = 'Max Battery';     Size = $small;  Fps = 60; Quality = 1; Textures = 2; Note = 'Medium, 60 FPS. Quiet, long battery.' }
  QuietGaming    = @{ Title = 'Quiet Gaming';    Size = $native; Fps = 90; Quality = 2; Textures = 3; Note = 'High, 90 FPS cap. Smooth, quieter.' }
  MaxPerformance = @{ Title = 'Max Performance'; Size = $native; Fps = 0;  Quality = 3; Textures = 3; Note = 'Epic, no FPS cap. Plug in. Loud.' }
}

function Set-IniValue([string]$Text, [string]$Section, [string]$Key, [string]$Value) {
  $pattern = "(?m)^$([regex]::Escape($Key))=[^\r\n]*"
  if ($Text -match $pattern) { return [regex]::Replace($Text, $pattern, "$Key=$Value") }
  $header = "(?m)^\[$([regex]::Escape($Section))\][ \t]*"
  if ($Text -match $header) { return ([regex]$header).Replace($Text, "[$Section]`r`n$Key=$Value", 1) }
  return $Text + "`r`n[$Section]`r`n$Key=$Value`r`n"
}

# Edits one ini file. The first time, it keeps a copy of the original for uninstall.
function Edit-Ini([string]$Name, $Section, $Values) {
  $file = "$Config\$Name"
  if (-not (Test-Path $file)) { return }
  if (-not (Test-Path "$Backup\$Name")) { New-Item -ItemType Directory -Force $Backup | Out-Null; Copy-Item $file "$Backup\$Name" }
  $text = [IO.File]::ReadAllText($file)
  foreach ($k in $Values.Keys) { $text = Set-IniValue $text $Section $k $Values[$k] }
  [IO.File]::WriteAllText($file, $text)
}

function Set-SifuGraphics($p) {
  $quality = [ordered]@{ 'sg.ResolutionQuality' = '100.000000'; 'sg.TextureQuality' = $p.Textures }
  foreach ($k in 'ViewDistance','AntiAliasing','Shadow','PostProcess','Effects','Foliage','Shading') { $quality["sg.${k}Quality"] = $p.Quality }
  Edit-Ini 'GameUserSettings.ini' 'ScalabilityGroups' $quality

  $display = [ordered]@{
    ResolutionSizeX = $p.Size.W; LastUserConfirmedResolutionSizeX = $p.Size.W
    ResolutionSizeY = $p.Size.H; LastUserConfirmedResolutionSizeY = $p.Size.H
    FrameRateLimit = "$($p.Fps).000000"; bUseVSync = 'False'
  }
  if (Test-Path "$env:SystemRoot\System32\nvidia-smi.exe") { $display.DLSSQuality = 'Auto' }
  Edit-Ini 'GameUserSettings.ini' '/Script/Sifu.WGGameUserSettings' $display

  # Stops camera flicks at doors and new areas: no mouse smoothing, smaller loading hitches
  Edit-Ini 'Input.ini' '/Script/Engine.InputSettings' ([ordered]@{ bEnableMouseSmoothing = 'False'; bViewAccelerationEnabled = 'False' })
  Edit-Ini 'Engine.ini' '/Script/Engine.StreamingSettings' ([ordered]@{
    's.AsyncLoadingThreadEnabled' = 'True'; 's.AsyncLoadingTimeLimit' = '2'
    's.LevelStreamingComponentsRegistrationGranularity' = '10'; 's.LevelStreamingComponentsUnregistrationGranularity' = '5'
    's.UnregisterComponentsTimeLimit' = '1' })
  Edit-Ini 'Engine.ini' 'SystemSettings' ([ordered]@{
    't.MaxFPS' = $p.Fps; 'r.Streaming.LimitPoolSizeToVRAM' = '1'; 'r.Streaming.FramesForFullUpdate' = '5' })
}

$running = [bool](Get-Process Sifu-Win64-Shipping -ErrorAction SilentlyContinue)
$choice = $Mode
if (-not $choice) {
  $f = New-Object Windows.Forms.Form
  $f.Text = 'Sifu - pick a mode'; $f.StartPosition = 'CenterScreen'; $f.FormBorderStyle = 'FixedDialog'
  $f.MaximizeBox = $false; $f.MinimizeBox = $false; $f.TopMost = $true; $f.AutoScaleMode = 'Dpi'
  $f.ClientSize = New-Object Drawing.Size(420, 320); $f.BackColor = [Drawing.Color]::FromArgb(24,24,28)
  $font = New-Object Drawing.Font('Segoe UI', 10)
  $l = New-Object Windows.Forms.Label
  $l.Text = if ($running) { 'Sifu is running: power changes now, graphics next start.' } elseif (Test-OnBattery) { 'On battery right now.' } else { 'Plugged in.' }
  $l.ForeColor = [Drawing.Color]::Gainsboro; $l.Font = $font; $l.SetBounds(20, 12, 380, 24); $f.Controls.Add($l)
  $script:picked = $null; $y = 44
  foreach ($key in $Presets.Keys) {
    $p = $Presets[$key]; $b = New-Object Windows.Forms.Button
    $b.Text = "$($p.Title)`n$($p.Size.W)x$($p.Size.H), $($p.Note)"; $b.Tag = $key
    $b.SetBounds(20, $y, 380, 80); $b.FlatStyle = 'Flat'; $b.ForeColor = [Drawing.Color]::White
    $b.BackColor = [Drawing.Color]::FromArgb(45,45,52); $b.Font = $font
    $b.Add_Click({ $script:picked = $this.Tag; $f.Close() })
    $f.Controls.Add($b); $y += 90
  }
  # The script starts hidden, so the window has to be shown explicitly
  Add-Type 'using System;using System.Runtime.InteropServices;public static class SifuWin{[DllImport("user32.dll")]public static extern bool ShowWindow(IntPtr h,int c);[DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);}'
  $f.Show(); [void][SifuWin]::ShowWindow($f.Handle, 5); [void][SifuWin]::SetForegroundWindow($f.Handle)
  [Windows.Forms.Application]::Run($f)
  $choice = $script:picked
  if (-not $choice) { return }
}

# Sifu only reads its graphics settings at startup
if (-not $running) {
  try { Set-SifuGraphics $Presets[$choice] }
  catch { if ($NoLaunch) { return }; [void][Windows.Forms.MessageBox]::Show("Could not write Sifu's settings:`n$_", 'Sifu'); return }
}
if ($NoLaunch) { return }
if (-not $running) {
  Start-Process "$PSScriptRoot\SifuCombo.exe" -ArgumentList 'x2'
  Start-Process $EpicUri
}
& "$PSScriptRoot\set-mode.ps1" -Mode $choice -SkipSifu
