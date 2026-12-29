# Switches the whole laptop to one mode. -SkipGames leaves the graphics settings of Sifu and Destiny 2 alone.
# The first click on a mode opens its setup window (ChargeCard.exe /setup); after that the saved choices are applied.
param(
  [Parameter(Mandatory)][ValidateSet('MaxBattery','QuietGaming','MaxPerformance')][string]$Mode,
  [switch]$SkipGames
)
. "$PSScriptRoot\lib.ps1"
$exe = "$PSScriptRoot\ChargeCard.exe"
New-Item -ItemType Directory -Force $DataDir | Out-Null

if (-not (Get-SavedChoice $Mode) -and (Test-Path $exe)) {
  $setup = Start-Process $exe -ArgumentList '/setup', $Mode -Wait -PassThru
  if ($setup.ExitCode -ne 0) { exit 0 }   # cancelled: nothing changes
}
$choice = Get-ModeChoice $Mode

# Any mode click takes off a CPU cap that Screen off may have left. The hub keeps running.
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

# NVIDIA clock limit (and the OMEN profile when OMEN Gaming Hub is not running) needs admin, so a scheduled task does it
if ((Get-Config).HardwareTask) { schtasks /run /tn "\LaptopShortcuts\Mode-$Mode" | Out-Null }
# OMEN Gaming Hub keeps its own performance mode and puts it back after sleep, so that mode has to change too
if (Get-Process OmenCommandCenterBackground -ErrorAction SilentlyContinue) {
  $omen = & "$PSScriptRoot\omen-mode.ps1" -Mode @{ MaxBattery = 'eco'; QuietGaming = 'balanced'; MaxPerformance = 'performance' }[$Mode]
  $omenCode = $LASTEXITCODE
  Set-Content "$DataDir\omen-mode.log" "$(Get-Date)  $Mode  $omen"
  if ($omenCode -ne 0) { $text += ' The OMEN performance mode did not change.' }
}
# Games that are not installed or are running right now are skipped by the launcher itself
if (-not $SkipGames) { foreach ($g in 'Sifu', 'Destiny2') { & "$PSScriptRoot\game-launcher.ps1" -Game $g -Mode $Mode -NoLaunch } }
# Max Battery on the charger: same power saving, and the hub opens to show the charging speed
if ($Mode -eq 'MaxBattery' -and (Test-Path $exe) -and (Test-HasBattery) -and -not (Test-OnBattery)) { Start-Process $exe -ArgumentList '/card' }
Show-Toast $text
exit 0