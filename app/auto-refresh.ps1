# Runs at sign-in and when the charger is plugged in or out. Follows the refresh rate saved for the current mode.
# Max Battery plugged in also opens the Fast Charge card (it closes itself when unplugged).
. "$PSScriptRoot\lib.ps1"
Start-Sleep -Seconds 2
$mode = $null
try { $mode = (Get-Content "$DataDir\current-mode.txt" -Raw -ErrorAction Stop).Trim() } catch {}
if ($mode -in 'MaxBattery', 'QuietGaming', 'MaxPerformance') { Set-RefreshChoice (Get-ModeChoice $mode).refresh }
elseif (Test-OnBattery) { Set-RefreshRate Low } else { Set-RefreshRate High }
$exe = "$PSScriptRoot\ChargeCard.exe"
if ($mode -eq 'MaxBattery' -and (Test-Path $exe) -and (Test-HasBattery) -and -not (Test-OnBattery)) { Start-Process $exe -ArgumentList '/card' }