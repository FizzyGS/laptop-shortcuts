# Runs as admin from a scheduled task. Flips the touchpad; -On always turns it on.
param([switch]$On)
. "$PSScriptRoot\lib.ps1"
$id = (Get-Config).TouchpadId
$isOn = (Get-PnpDevice -InstanceId $id -ErrorAction Stop).Status -eq 'OK'
if (-not $isOn) { Enable-PnpDevice -InstanceId $id -Confirm:$false }
elseif (-not $On) { Disable-PnpDevice -InstanceId $id -Confirm:$false }
if ((Get-PnpDevice -InstanceId $id).Status -eq 'OK') { Show-Toast 'Touchpad ON' } else { Show-Toast 'Touchpad OFF' }
exit 0
