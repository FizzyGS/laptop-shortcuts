# Switches the whole laptop to one mode. -SkipSifu leaves Sifu's graphics settings alone.
param(
  [Parameter(Mandatory)][ValidateSet('MaxBattery','QuietGaming','MaxPerformance')][string]$Mode,
  [switch]$SkipSifu
)
. "$PSScriptRoot\lib.ps1"
switch ($Mode) {
  'MaxBattery'     { Set-PowerMode Efficiency;  Set-Turbo $false $false; Set-RefreshRate Low; Set-Brightness 35; $text = 'Max Battery on.' }
  'QuietGaming'    { Set-PowerMode Balanced;    Set-Turbo $false $false; Set-RefreshRate High; $text = 'Quiet Gaming on.' }
  'MaxPerformance' { Set-PowerMode Performance; Set-Turbo $true $true;   Set-RefreshRate High; $text = 'Max Performance on. Best plugged in.' }
}
# OMEN fan profile and NVIDIA clock limit need admin, so a scheduled task does them
if ((Get-Config).HardwareTask) { schtasks /run /tn "\LaptopShortcuts\Mode-$Mode" | Out-Null }
if (-not $SkipSifu -and (Test-Path "$env:LOCALAPPDATA\Sifu\Saved\Config\WindowsClient\GameUserSettings.ini") -and
    -not (Get-Process Sifu-Win64-Shipping -ErrorAction SilentlyContinue)) {
  & "$PSScriptRoot\sifu-launcher.ps1" -Mode $Mode -NoLaunch
}
Show-Toast $text
exit 0
