# Tells OMEN Gaming Hub to switch its own performance mode, the same way its own window does.
# Uses HP's library from the installed app. Undocumented by HP, so an app update may break it: then this exits 1 and changes nothing.
# Exit codes: 0 = sent, 1 = failed, 2 = OMEN Gaming Hub is not running (hardware.ps1 sets the profile itself then).
param([Parameter(Mandatory)][ValidateSet('eco','balanced','performance')][string]$Mode)
$ErrorActionPreference = 'Stop'
try {
  $bg = Get-Process OmenCommandCenterBackground -ErrorAction SilentlyContinue | Where-Object SessionId -eq (Get-Process -Id $PID).SessionId | Select-Object -First 1
  if (-not $bg) { Write-Output 'OMEN Gaming Hub is not running'; exit 2 }
  $app = Get-AppxPackage AD2F1837.OMENCommandCenter | Select-Object -First 1
  $dir = Join-Path $app.InstallLocation 'OmenCommandCenterApp'
  $core = [Reflection.Assembly]::LoadFrom("$dir\HP.Omen.Core.Common.dll")
  $data = [Reflection.Assembly]::LoadFrom("$dir\HP.Omen.Core.Model.DataStructure.dll")
  $msg = $data.CreateInstance('HP.Omen.Core.Model.DataStructure.Structs.PerformanceControlMsg')
  $msg.Command = [int][Enum]::Parse($core.GetType('HP.Omen.Core.Common.Enums.PerformanceControlCmd'), 'SetPowerMode')
  $msg.Data = $Mode
  $envelope = $core.CreateInstance('HP.Omen.Core.Common.PipeUtility.PerseusRevMsg')
  $envelope.SendParameter = $msg
  $client = [Activator]::CreateInstance($core.GetType('HP.Omen.Core.Common.PipeUtility.PipeClientV2'), [object[]]@("PowerOptionUiToPerformanceControlBg$($bg.SessionId)", $null, $false))
  if (-not $client.SendMsg($envelope, 3000)) { Write-Output 'OMEN Gaming Hub did not accept the message'; exit 1 }
  Write-Output "OMEN Gaming Hub: asked for $Mode"
  exit 0
} catch { Write-Output "OMEN Gaming Hub FAILED: $_"; exit 1 }

