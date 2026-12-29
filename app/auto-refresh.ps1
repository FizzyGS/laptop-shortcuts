# Runs at sign-in and when the charger is plugged in or out.
# With auto switch on (a switch in the hub): unplugged = Max Battery, plugged in = Quiet Gaming, only when the charger really changed.
# Otherwise it follows the refresh rate saved for the current mode. Max Battery plugged in also opens the hub to show the charging speed.
. "$PSScriptRoot\lib.ps1"
Start-Sleep -Seconds 2
New-Item -ItemType Directory -Force $DataDir | Out-Null
$stateFile = "$DataDir\power-state.txt"
$exe = "$PSScriptRoot\ChargeCard.exe"
for ($i = 0; $i -lt 3; $i++) {
  $now = if (Test-OnBattery) { 'battery' } else { 'charger' }
  $before = $null; $mode = $null; $switched = $false
  try { $before = (Get-Content $stateFile -Raw -ErrorAction Stop).Trim() } catch {}
  try { $mode = (Get-Content "$DataDir\current-mode.txt" -Raw -ErrorAction Stop).Trim() } catch {}
  Set-Content $stateFile $now
  if ($before -and $before -ne $now -and (Test-Path "$DataDir\auto-switch.txt") -and (Test-HasBattery)) {
    $want = if ($now -eq 'battery') { 'MaxBattery' } else { 'QuietGaming' }
    # A mode that was never set up would open its setup window, so that one waits for a click
    if ($mode -ne $want -and (Get-SavedChoice $want)) { & "$PSScriptRoot\set-mode.ps1" -Mode $want; $mode = $want; $switched = $true }
  }
  if (-not $switched) {
    if ($mode -in 'MaxBattery', 'QuietGaming', 'MaxPerformance') { Set-RefreshChoice (Get-ModeChoice $mode).refresh }
    elseif (Test-OnBattery) { Set-RefreshRate Low } else { Set-RefreshRate High }
  }
  # The charger may have changed again while a switch was running
  if ((Test-OnBattery) -eq ($now -eq 'battery')) { break }
}
if ($mode -eq 'MaxBattery' -and (Test-Path $exe) -and (Test-HasBattery) -and -not (Test-OnBattery)) { Start-Process $exe -ArgumentList '/card' }
exit 0