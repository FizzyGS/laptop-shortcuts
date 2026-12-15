# Runs at sign-in and when the charger is plugged in or out: low refresh rate on battery, high on charger.
. "$PSScriptRoot\lib.ps1"
Start-Sleep -Seconds 2
if (Test-OnBattery) { Set-RefreshRate Low } else { Set-RefreshRate High }
