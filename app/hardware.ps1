# Runs as admin from a scheduled task. Sets the HP OMEN thermal profile (OMEN only, when OMEN Gaming Hub is not running) and the NVIDIA clock limit (NVIDIA only).
param([Parameter(Mandatory)][ValidateSet('MaxBattery','QuietGaming','MaxPerformance','Reset')][string]$Mode)
$out = @("$(Get-Date)  $Mode")

function Invoke-HpBios([uint32]$Type, [byte[]]$Data, [string]$Method) {
  $in = New-CimInstance -CimClass (Get-CimClass -Namespace root\wmi -ClassName hpqBDataIn) -ClientOnly -Property @{
    Sign = [byte[]](0x53,0x45,0x43,0x55); Command = [uint32]0x20008; CommandType = $Type
    Size = [uint32]$Data.Length; hpqBData = $Data }
  $bios = Get-CimInstance -Namespace root\wmi -ClassName hpqBIntM
  (Invoke-CimMethod -InputObject $bios -MethodName $Method -Arguments @{ InData = [CimInstance]$in }).OutData
}

$pc = Get-CimInstance Win32_ComputerSystem
# OMEN Gaming Hub sets the profile itself when set-mode.ps1 asks it to. Writing it here as well would fight with that.
if ($Mode -ne 'Reset' -and (Get-Process OmenCommandCenterBackground -ErrorAction SilentlyContinue)) {
  $out += 'OMEN profile: left to OMEN Gaming Hub'
} elseif ($pc.Manufacturer -match '^(HP|Hewlett)' -and $pc.Model -match 'OMEN') {
  try {
    $design = Invoke-HpBios 0x28 ([byte[]](0,0,0,0)) 'hpqBIOSInt128'
    if ($design.rwReturnCode -ne 0) { throw "design data query returned $($design.rwReturnCode)" }
    $version = [int]$design.Data[3]
    $map = switch ($version) {
      0 { @{ MaxBattery = 0x02; QuietGaming = 0x00; MaxPerformance = 0x01; Reset = 0x00 } }
      1 { @{ MaxBattery = 0x50; QuietGaming = 0x30; MaxPerformance = 0x31; Reset = 0x30 } }
      default { throw "unknown thermal policy version $version, nothing changed" }
    }
    $r = Invoke-HpBios 0x1A ([byte[]](0xFF, $map[$Mode], 0, 0)) 'hpqBIOSInt0'
    $out += "OMEN profile: policy v$version, byte $($map[$Mode]), return $($r.rwReturnCode)"
  } catch { $out += "OMEN profile FAILED: $_" }
} else { $out += 'OMEN profile: skipped, not an OMEN' }

$smi = "$env:SystemRoot\System32\nvidia-smi.exe"
# nvidia-smi wakes a sleeping chip, so Max Battery on battery leaves it asleep
$asleep = $false
$nv = Get-PnpDevice -Class Display -PresentOnly -ErrorAction SilentlyContinue | Where-Object FriendlyName -match 'NVIDIA' | Select-Object -First 1
if ($nv) {
  $pd = (Get-PnpDeviceProperty -InstanceId $nv.InstanceId -KeyName 'DEVPKEY_Device_PowerData' -ErrorAction SilentlyContinue).Data
  if ($pd) { $asleep = [BitConverter]::ToInt32($pd, 4) -ge 2 }
}
$bat = @(Get-CimInstance -Namespace root\wmi -ClassName BatteryStatus -ErrorAction SilentlyContinue)
$onBattery = $bat.Count -gt 0 -and -not ($bat.PowerOnline -contains $true)
if ($Mode -eq 'MaxBattery' -and $onBattery -and $asleep) {
  $out += 'NVIDIA: left asleep, clock limit not changed'
} elseif (Test-Path $smi) {
  # Limits are a share of the card's own top clock, so they fit any NVIDIA GPU
  $share = @{ MaxBattery = 0.24; QuietGaming = 0.58 }[$Mode]
  $max = 0
  [void][int]::TryParse("$(@(& $smi --query-gpu=clocks.max.graphics --format=csv,noheader,nounits)[0])".Trim(), [ref]$max)
  if (-not $share) { $res = & $smi -rgc }
  elseif ($max -gt 0) { $res = & $smi -lgc "210,$([int]($max * $share))" }
  else { $res = 'could not read the top clock, nothing changed' }
  $out += "NVIDIA: $res"
} else { $out += 'NVIDIA: skipped, no NVIDIA driver' }
$out | Set-Content "$PSScriptRoot\hardware.log"
exit 0
