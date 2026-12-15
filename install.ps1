# Laptop Shortcuts installer. Windows 10/11.
# Install:   irm https://raw.githubusercontent.com/FizzyGS/laptop-shortcuts/main/install.ps1 | iex
# Uninstall: Start menu > Laptop Shortcuts > Uninstall
param([switch]$Uninstall, [switch]$AdminStep, [string]$User)
$ErrorActionPreference = 'Stop'

# Started from the web: download the repo, then run the installer inside it
if (-not $PSScriptRoot) {
  $tmp = Join-Path $env:TEMP "laptop-shortcuts-$([guid]::NewGuid().ToString('N'))"
  New-Item -ItemType Directory $tmp | Out-Null
  [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
  Write-Host 'Downloading...'
  Invoke-WebRequest 'https://github.com/FizzyGS/laptop-shortcuts/archive/refs/heads/main.zip' -OutFile "$tmp\repo.zip" -UseBasicParsing
  Expand-Archive "$tmp\repo.zip" $tmp
  & powershell -NoProfile -ExecutionPolicy Bypass -File "$tmp\laptop-shortcuts-main\install.ps1"
  Remove-Item $tmp -Recurse -Force
  return
}

$Dir      = "$env:ProgramFiles\LaptopShortcuts"     # only admins can change files here, because some run as admin
$Data     = "$env:LOCALAPPDATA\LaptopShortcuts"     # per-user backups, used by uninstall
$TaskPath = '\LaptopShortcuts\'
$Smi      = "$env:SystemRoot\System32\nvidia-smi.exe"

function Test-Omen { $pc = Get-CimInstance Win32_ComputerSystem; $pc.Manufacturer -match '^(HP|Hewlett)' -and $pc.Model -match 'OMEN' }

# The touchpad device to switch. Internal touchpads have their own ACPI device; otherwise use only the touchpad part.
function Find-Touchpad {
  foreach ($d in Get-PnpDevice -PresentOnly -Class HIDClass -ErrorAction SilentlyContinue) {
    $hw = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_HardwareIds).Data
    if ($hw -notcontains 'HID_DEVICE_UP:000D_U:0005') { continue }
    $parent = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_Parent).Data
    if ($parent -like 'ACPI\*') { return $parent }
    return $d.InstanceId
  }
}

# Paired Bluetooth headphones and speakers (A2DP sinks)
function Find-BluetoothAudio {
  $seen = @{}
  foreach ($d in Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object InstanceId -like 'BTHENUM\{0000110B*') {
    $address = [regex]::Match($d.InstanceId, '&([0-9A-Fa-f]{12})_').Groups[1].Value
    if (-not $address -or $address -eq '000000000000' -or $seen[$address]) { continue }
    $seen[$address] = $true
    $name = @(Get-PnpDevice -InstanceId "BTHENUM\DEV_$address*" -ErrorAction SilentlyContinue)[0].FriendlyName
    if ($name) { [pscustomobject]@{ Name = ($name -replace '[\\/:*?"<>|]', '').Trim(); Address = $address } }
  }
}

# Which headphones get a shortcut. Asks only when there is more than one pair.
function Select-Headphones($Found) {
  $Found = @($Found | Where-Object { $_ })
  if ($Found.Count -lt 2 -or $env:CI) { return $Found }
  Write-Host ''
  Write-Host 'Which headphones or speakers do you want a one-click connect shortcut for?'
  for ($i = 0; $i -lt $Found.Count; $i++) { Write-Host "  $($i + 1). $($Found[$i].Name)" }
  while ($true) {
    $answer = "$(Read-Host 'Type a number (or several, like 1,3). Press Enter for all of them')".Trim()
    if (-not $answer) { return $Found }
    $numbers = @($answer -split '[,\s]+' | Where-Object { $_ })
    if (-not ($numbers | Where-Object { $_ -notmatch '^\d{1,3}$' -or [int]$_ -lt 1 -or [int]$_ -gt $Found.Count })) {
      return $numbers | Select-Object -Unique | ForEach-Object { $Found[[int]$_ - 1] }
    }
    Write-Host "Please use numbers from 1 to $($Found.Count)."
  }
}

# ---------- admin half ----------
if ($AdminStep) {
  try {
    if ($Uninstall) {
      $config = Get-Content "$Dir\config.json" -Raw | ConvertFrom-Json
      if ($config.TouchpadId) { & powershell -NoProfile -ExecutionPolicy Bypass -File "$Dir\touchpad.ps1" -On }
      if ($config.HardwareTask) { & powershell -NoProfile -ExecutionPolicy Bypass -File "$Dir\hardware.ps1" -Mode Reset }
      Get-ScheduledTask -TaskPath $TaskPath -ErrorAction SilentlyContinue | Unregister-ScheduledTask -Confirm:$false
      $service = New-Object -ComObject Schedule.Service; $service.Connect()
      try { $service.GetFolder('\').DeleteFolder('LaptopShortcuts', 0) } catch {}
      Get-Process SifuCombo -ErrorAction SilentlyContinue | Where-Object Path -eq "$Dir\SifuCombo.exe" | Stop-Process -Force
      Start-Sleep -Milliseconds 500
      Remove-Item $Dir -Recurse -Force
      exit 0
    }

    New-Item -ItemType Directory -Force $Dir | Out-Null
    Copy-Item "$PSScriptRoot\app\*", "$PSScriptRoot\install.ps1" $Dir -Force
    # Built from the source here, so nobody has to trust a ready-made .exe
    $csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    foreach ($exe in 'ConnectBuds', 'SifuCombo') {
      Get-Process $exe -ErrorAction SilentlyContinue | Where-Object Path -eq "$Dir\$exe.exe" | Stop-Process -Force
      $result = & $csc /nologo /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$Dir\$exe.exe" "$Dir\$exe.cs"
      if ($LASTEXITCODE) { throw "Could not build ${exe}: $result" }
    }

    # A touchpad that is off right now cannot be found, so a reinstall keeps the old answer
    $touchpad = [string](Find-Touchpad)
    if (-not $touchpad -and (Test-Path "$Dir\config.json")) { $touchpad = [string](Get-Content "$Dir\config.json" -Raw | ConvertFrom-Json).TouchpadId }
    $hardware = (Test-Omen) -or (Test-Path $Smi)
    @{ TouchpadId = $touchpad; HardwareTask = $hardware } | ConvertTo-Json | Set-Content "$Dir\config.json" -Encoding UTF8

    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 1)
    $admin = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Highest
    $normal = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Limited
    function Add-Task([string]$Name, [string]$Script, $Principal, $Triggers) {
      $a = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\wscript.exe" -Argument "`"$Dir\run-hidden.vbs`" $Script"
      $t = @{}; if ($Triggers) { $t.Trigger = $Triggers }
      Register-ScheduledTask -TaskPath $TaskPath -TaskName $Name -Action $a -Principal $Principal -Settings $settings -Force @t | Out-Null
    }
    if ($hardware) { foreach ($m in 'MaxBattery', 'QuietGaming', 'MaxPerformance') { Add-Task "Mode-$m" "`"$Dir\hardware.ps1`" -Mode $m" $admin } }
    if ($touchpad) { Add-Task 'Touchpad' "`"$Dir\touchpad.ps1`"" $admin }
    if (Get-CimInstance Win32_Battery) {
      # Kernel-Power event 105 = charger plugged in or out
      $power = New-CimInstance -ClientOnly -CimClass (Get-CimClass MSFT_TaskEventTrigger root/Microsoft/Windows/TaskScheduler)
      $power.Enabled = $true
      $power.Subscription = "<QueryList><Query Id='0' Path='System'><Select Path='System'>*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=105]]</Select></Query></QueryList>"
      Add-Task 'Auto Refresh Rate' "`"$Dir\auto-refresh.ps1`"" $normal @((New-ScheduledTaskTrigger -AtLogOn -User $User), $power)
    }
    exit 0
  } catch {
    Write-Host "FAILED: $_" -ForegroundColor Red
    if (-not $env:CI) { Start-Sleep -Seconds 15 }
    exit 1
  }
}

# ---------- normal-user half ----------
function Invoke-AdminStep([string[]]$Extra) {
  $list = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-AdminStep', '-User', "`"$env:USERDOMAIN\$env:USERNAME`"")
  if ($Extra) { $list += $Extra }
  $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
  $how = if ($isAdmin) { @{ NoNewWindow = $true } } else { @{ Verb = 'RunAs' } }
  $p = Start-Process powershell -ArgumentList $list -Wait -PassThru @how
  if ($p.ExitCode) { throw 'The admin step failed.' }
}

$shell   = New-Object -ComObject WScript.Shell
$menu    = Join-Path ([Environment]::GetFolderPath('Programs')) 'Laptop Shortcuts'
$desktop = [Environment]::GetFolderPath('Desktop')
$wscript = "$env:SystemRoot\System32\wscript.exe"

function Test-Ours([string]$Path) { $s = $shell.CreateShortcut($Path); "$($s.TargetPath) $($s.Arguments)".Contains("$Dir\") }
function Add-Shortcut([string]$Name, [string]$Target, [string]$Arguments, [string]$Icon, [string]$Hotkey, [switch]$MenuOnly) {
  foreach ($folder in $menu, $desktop) {
    if ($MenuOnly -and $folder -eq $desktop) { continue }
    $path = Join-Path $folder "$Name.lnk"
    if ((Test-Path $path) -and -not (Test-Ours $path)) { Write-Host "  (kept your own desktop shortcut called $Name)"; continue }
    $s = $shell.CreateShortcut($path)
    $s.TargetPath = $Target; $s.Arguments = $Arguments; $s.IconLocation = $Icon
    if ($Hotkey -and $folder -eq $menu) { $s.Hotkey = $Hotkey }
    $s.Save()
  }
  Write-Host "  $Name$(if ($Hotkey) { "  ($Hotkey)" })"
}

if ($Uninstall) {
  Write-Host 'Removing Laptop Shortcuts...'
  . "$PSScriptRoot\lib.ps1"
  Invoke-AdminStep '-Uninstall'
  if (Test-Path "$Data\power.json") {
    $b = Get-Content "$Data\power.json" -Raw | ConvertFrom-Json
    foreach ($v in $b.Values) {
      powercfg /setacvalueindex $b.Scheme SUB_PROCESSOR $v.Setting $v.AC
      powercfg /setdcvalueindex $b.Scheme SUB_PROCESSOR $v.Setting $v.DC
    }
    powercfg /setactive SCHEME_CURRENT
    $g = [Guid]$b.Overlay; [void][LaptopShortcuts.Native]::PowerSetActiveOverlayScheme([ref]$g)
  }
  Set-RefreshRate High
  $sifu = "$env:LOCALAPPDATA\Sifu\Saved\Config\WindowsClient"
  if ((Test-Path "$Data\sifu-backup") -and (Test-Path $sifu)) { Copy-Item "$Data\sifu-backup\*" $sifu -Force }
  Get-ChildItem $desktop -Filter *.lnk | Where-Object { Test-Ours $_.FullName } | Remove-Item
  if (Test-Path $menu) { Remove-Item $menu -Recurse -Force }
  if (Test-Path $Data) { Remove-Item $Data -Recurse -Force }
  Write-Host 'Done. Your old settings are back.' -ForegroundColor Green
  if (-not $env:CI) { Start-Sleep -Seconds 4 }
  return
}

Write-Host 'Installing Laptop Shortcuts (Windows will ask for permission once)...'
# Remember the current power settings before the first mode changes them
if (-not (Test-Path "$Data\power.json")) {
  . "$PSScriptRoot\app\lib.ps1"
  $overlay = [Guid]::Empty; [void][LaptopShortcuts.Native]::PowerGetActualOverlayScheme([ref]$overlay)
  $values = foreach ($name in 'PERFBOOSTMODE', 'PROCTHROTTLEMAX') {
    # The last two hex numbers are the plugged-in and battery values, whatever the Windows language
    $hex = @(powercfg /qh SCHEME_CURRENT SUB_PROCESSOR $name | Select-String '0x[0-9a-f]{8}' | ForEach-Object { $_.Matches[0].Value })
    if ($hex.Count -ge 2) { @{ Setting = $name; AC = [Convert]::ToInt32($hex[-2], 16); DC = [Convert]::ToInt32($hex[-1], 16) } }
  }
  $scheme = [regex]::Match("$(powercfg /getactivescheme)", '[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}').Value
  New-Item -ItemType Directory -Force $Data | Out-Null
  @{ Scheme = $scheme; Overlay = "$overlay"; Values = @($values) } | ConvertTo-Json -Depth 4 | Set-Content "$Data\power.json" -Encoding UTF8
}
Invoke-AdminStep
$headphones = Select-Headphones (Find-BluetoothAudio)

Write-Host 'Shortcuts added to your desktop and Start menu:'
New-Item -ItemType Directory -Force $menu | Out-Null
$config = Get-Content "$Dir\config.json" -Raw | ConvertFrom-Json
$hidden = "`"$Dir\run-hidden.vbs`""
$icon = "$env:SystemRoot\System32\powercpl.dll,0"
Add-Shortcut 'Max Battery'     $wscript "$hidden `"$Dir\set-mode.ps1`" -Mode MaxBattery" $icon
Add-Shortcut 'Quiet Gaming'    $wscript "$hidden `"$Dir\set-mode.ps1`" -Mode QuietGaming" $icon
Add-Shortcut 'Max Performance' $wscript "$hidden `"$Dir\set-mode.ps1`" -Mode MaxPerformance" $icon
if ($config.TouchpadId) { Add-Shortcut 'Touchpad On-Off' $wscript "`"$Dir\run-task.vbs`" Touchpad" "$env:SystemRoot\System32\main.cpl,0" 'Ctrl+Alt+F9' }
# Running the installer again replaces the earlier choice
foreach ($folder in $menu, $desktop) { Get-ChildItem $folder -Filter 'Connect *.lnk' | Where-Object { Test-Ours $_.FullName } | Remove-Item }
foreach ($d in $headphones) { Add-Shortcut "Connect $($d.Name)" "$Dir\ConnectBuds.exe" "$($d.Address) `"$($d.Name)`"" "$env:SystemRoot\System32\bthprops.cpl,0" }
if (Test-Path "$env:LOCALAPPDATA\Sifu\Saved\Config\WindowsClient\GameUserSettings.ini") {
  Add-Shortcut 'Sifu' $wscript "$hidden `"$Dir\sifu-launcher.ps1`"" "$env:SystemRoot\System32\joy.cpl,0" 'Ctrl+Alt+F'
}
Add-Shortcut 'Uninstall' "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" "-NoProfile -ExecutionPolicy Bypass -File `"$Dir\install.ps1`" -Uninstall" "$env:SystemRoot\System32\shell32.dll,31" -MenuOnly

Write-Host ''
if (Test-Omen) { Write-Host 'HP OMEN found: the modes also switch the fan profile.' }
else { Write-Host 'Not an HP OMEN: everything works except switching the fan profile.' }
if (-not (Test-Path $Smi)) { Write-Host 'No NVIDIA graphics found: the modes skip the graphics speed limit.' }
Write-Host 'Done.' -ForegroundColor Green
