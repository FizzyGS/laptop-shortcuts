# Switches the whole laptop to one mode. -SkipSifu leaves Sifu's graphics settings alone.
# The first click on a mode opens its setup window (ChargeCard.exe /setup); after that the saved choices are applied.
param(
  [Parameter(Mandatory)][ValidateSet('MaxBattery','QuietGaming','MaxPerformance')][string]$Mode,
  [switch]$SkipSifu
)
. "$PSScriptRoot\lib.ps1"
$exe = "$PSScriptRoot\ChargeCard.exe"
New-Item -ItemType Directory -Force $DataDir | Out-Null

if (-not (Get-SavedChoice $Mode) -and (Test-Path $exe)) {
  $setup = Start-Process $exe -ArgumentList '/setup', $Mode -Wait -PassThru
  if ($setup.ExitCode -ne 0) { exit 0 }   # cancelled: nothing changes
}
$choice = Get-ModeChoice $Mode

# Any mode click closes the Fast Charge card and takes off a CPU cap that Screen off may have left
Get-Process ChargeCard -ErrorAction SilentlyContinue | Where-Object Path -eq $exe | Stop-Process -Force
Clear-CpuCap

switch ($Mode) {
  'MaxBattery'     { Set-PowerMode Efficiency;  $text = 'Max Battery on.' }
  'QuietGaming'    { Set-PowerMode Balanced;    $text = 'Quiet Gaming on.' }
  'MaxPerformance' { Set-PowerMode Performance; $text = 'Max Performance on. Best plugged in.' }
}
Set-Turbo $choice.turbo $choice.turbo
Set-Resolution $choice.resolution
Set-RefreshChoice $choice.refresh
if ($null -ne $choice.brightness) { Set-Brightness $choice.brightness }
Set-Content "$DataDir\current-mode.txt" $Mode

# OMEN fan profile and NVIDIA clock limit need admin, so a scheduled task does them
if ((Get-Config).HardwareTask) { schtasks /run /tn "\LaptopShortcuts\Mode-$Mode" | Out-Null }
if (-not $SkipSifu -and (Test-Path "$env:LOCALAPPDATA\Sifu\Saved\Config\WindowsClient\GameUserSettings.ini") -and
    -not (Get-Process Sifu-Win64-Shipping -ErrorAction SilentlyContinue)) {
  & "$PSScriptRoot\sifu-launcher.ps1" -Mode $Mode -NoLaunch
}
# Max Battery on the charger: same power saving, plus the Fast Charge card
if ($Mode -eq 'MaxBattery' -and (Test-Path $exe) -and (Test-HasBattery) -and -not (Test-OnBattery)) { Start-Process $exe -ArgumentList '/card' }
Show-Toast $text
exit 0