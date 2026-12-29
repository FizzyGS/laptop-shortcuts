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
      Get-Process SifuCombo, ChargeCard -ErrorAction SilentlyContinue | Where-Object Path -like "$Dir\*" | Stop-Process -Force
      Start-Sleep -Milliseconds 500
      Remove-Item $Dir -Recurse -Force
      exit 0
    }

    New-Item -ItemType Directory -Force $Dir | Out-Null
    Copy-Item "$PSScriptRoot\app\*", "$PSScriptRoot\install.ps1" $Dir -Force
    # Built from the source here, so nobody has to trust a ready-made .exe
    $csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    Get-Process SifuCombo, ConnectBuds, ChargeCard -ErrorAction SilentlyContinue | Where-Object Path -like "$Dir\*" | Stop-Process -Force
    $result = & $csc /nologo /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$Dir\SifuCombo.exe" "$Dir\SifuCombo.cs"
    if ($LASTEXITCODE) { throw "Could not build SifuCombo: $result" }
    # The Laptop Hub, its Fast Charge panel, the battery alerts and the mode setup window are one program
    $result = & $csc /nologo /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:System.Web.Extensions.dll "/win32icon:$Dir\icon.ico" "/resource:$Dir\tray.png,tray.png" "/resource:$Dir\tray-low.png,tray-low.png" "/out:$Dir\ChargeCard.exe" "$Dir\ChargeCard.cs" "$Dir\ChargeSensors.cs" "$Dir\ModeSetup.cs" "$Dir\GameSetup.cs" "$Dir\Hub.cs"
    if ($LASTEXITCODE) { throw "Could not build ChargeCard: $result" }
    # Headphones connect moved to github.com/FizzyGS/earbuds-shortcut
    # sifu-launcher.ps1 became game-launcher.ps1
    Remove-Item "$Dir\ConnectBuds.*", "$Dir\sifu-launcher.ps1" -Force -ErrorAction SilentlyContinue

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
# Destiny 2 from Steam, in any Steam library
function Test-Destiny {
  $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
  if (-not $steam) { return $false }
  $folders = @($steam)
  $list = "$steam\steamapps\libraryfolders.vdf"
  if (Test-Path $list) { $folders += [regex]::Matches((Get-Content $list -Raw), '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' } }
  [bool]($folders | Where-Object { [IO.File]::Exists("$_\steamapps\appmanifest_1085660.acf") })
}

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
  foreach ($g in 'Sifu', 'Destiny2') { try { & "$PSScriptRoot\game-launcher.ps1" -Game $g -Restore } catch { Write-Host "  (could not put back the $g settings: $_)" } }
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
  if (Test-Path "$Data\display.json") {
    $size = (Get-Content "$Data\display.json" -Raw | ConvertFrom-Json).Size
    if ($size -match '^(\d+)x(\d+)$') { [void][LaptopShortcuts.Native]::SetSize([int]$Matches[1], [int]$Matches[2]) }
  }
  Set-RefreshRate High
  Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'LaptopShortcutsBatteryAlerts' -ErrorAction SilentlyContinue
  Get-ChildItem $desktop -Filter *.lnk | Where-Object { Test-Ours $_.FullName } | Remove-Item
  if (Test-Path $menu) { Remove-Item $menu -Recurse -Force }
  if (Test-Path $Data) { Remove-Item $Data -Recurse -Force }
  Write-Host 'Done. Your old settings are back.' -ForegroundColor Green
  if (-not $env:CI) { Start-Sleep -Seconds 4 }
  return
}

Write-Host 'Installing Laptop Shortcuts (Windows will ask for permission once)...'
# Remember the screen resolution once, so uninstall can put it back after a lower-resolution mode
. "$PSScriptRoot\app\lib.ps1"
if (-not (Test-Path "$Data\display.json")) {
  New-Item -ItemType Directory -Force $Data | Out-Null
  @{ Size = [LaptopShortcuts.Native]::CurrentSize() } | ConvertTo-Json | Set-Content "$Data\display.json" -Encoding UTF8
}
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

# The hub starts hidden at sign-in (tray icon) so the battery alerts always run. It exits by itself on a PC with no battery.
New-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Force | Out-Null
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'LaptopShortcutsBatteryAlerts' -Value ('"{0}\ChargeCard.exe" /watch' -f $Dir)
if (-not $env:CI) { Start-Process "$Dir\ChargeCard.exe" -ArgumentList '/watch' }

Write-Host 'Shortcuts added to your desktop and Start menu:'
New-Item -ItemType Directory -Force $menu | Out-Null
$config = Get-Content "$Dir\config.json" -Raw | ConvertFrom-Json
$icon = "$Dir\icon.ico,0"
# One shortcut does everything: modes, their settings, charging, alerts, touchpad and Sifu all live in the hub.
# Older versions had a shortcut for each; ours go (shortcuts you made yourself are never touched).
foreach ($folder in $menu, $desktop) {
  foreach ($old in 'Max Battery', 'Quiet Gaming', 'Max Performance', 'Mode Settings', 'Touchpad On-Off', 'Sifu', 'Destiny 2') {
    $path = Join-Path $folder "$old.lnk"
    if ((Test-Path $path) -and (Test-Ours $path)) { Remove-Item $path }
  }
}
Add-Shortcut 'Laptop Hub' "$Dir\ChargeCard.exe" '' $icon
# The hotkeys live on Start menu shortcuts only, no desktop clutter
if ($config.TouchpadId) { Add-Shortcut 'Touchpad On-Off' $wscript "`"$Dir\run-task.vbs`" Touchpad" "$env:SystemRoot\System32\main.cpl,0" 'Ctrl+Alt+F9' -MenuOnly }
# Headphones connect is its own tool now, so shortcuts from older versions go
$oldConnect = @(foreach ($folder in $menu, $desktop) { Get-ChildItem $folder -Filter 'Connect *.lnk' | Where-Object { Test-Ours $_.FullName } })
$oldConnect | Remove-Item
if (Test-Path "$env:LOCALAPPDATA\Sifu\Saved\Config\WindowsClient\GameUserSettings.ini") {
  Add-Shortcut 'Sifu' "$Dir\ChargeCard.exe" '/game Sifu' "$env:SystemRoot\System32\joy.cpl,0" 'Ctrl+Alt+F' -MenuOnly
}
if (Test-Destiny) { Add-Shortcut 'Destiny 2' "$Dir\ChargeCard.exe" '/game Destiny2' "$env:SystemRoot\System32\joy.cpl,0" 'Ctrl+Alt+D' -MenuOnly }
Add-Shortcut 'Uninstall' "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" "-NoProfile -ExecutionPolicy Bypass -File `"$Dir\install.ps1`" -Uninstall" "$env:SystemRoot\System32\shell32.dll,31" -MenuOnly

Write-Host ''
if (Test-Omen) { Write-Host 'HP OMEN found: the modes also switch the fan profile.' }
else { Write-Host 'Not an HP OMEN: everything works except switching the fan profile.' }
if (-not (Test-Path $Smi)) { Write-Host 'No NVIDIA graphics found: the modes skip the graphics speed limit.' }
if ($oldConnect) { Write-Host 'The headphones shortcut is now its own tool: https://github.com/FizzyGS/earbuds-shortcut' }
Write-Host 'Done.' -ForegroundColor Green
