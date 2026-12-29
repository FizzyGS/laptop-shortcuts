# Sifu (Epic Games) and Destiny 2 (Steam): writes the game's graphics settings for a mode, switches the laptop mode and starts the game.
# Without -Mode it opens the game window of the hub. -NoLaunch only writes the settings. -Restore puts the first settings back (uninstall).
param(
  [Parameter(Mandatory)][ValidateSet('Sifu','Destiny2')][string]$Game,
  [ValidateSet('','MaxBattery','QuietGaming','MaxPerformance')][string]$Mode,
  [switch]$NoLaunch, [switch]$Restore
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\lib.ps1"
$SifuConfig  = "$env:LOCALAPPDATA\Sifu\Saved\Config\WindowsClient"
$SifuBackup  = "$DataDir\sifu-backup"
$SifuUri     = 'com.epicgames.launcher://apps/d36336f190094951873ed6138ac208d8?action=launch&silent=true'
$Cvars       = "$env:APPDATA\Bungie\DestinyPC\prefs\cvars.xml"
$CvarsBackup = "$DataDir\destiny2-backup\cvars.xml"
$DestinyUri  = 'steam://rungameid/1085660'
$DestinyKeys = 'fullscreen_resolution_width','fullscreen_resolution_height','framerate_cap_enabled','framerate_cap',
  'texture_quality','shadow_quality','environment_detail','character_detail','foliage_detail'

if (-not $Mode -and -not $Restore) { Start-Process "$PSScriptRoot\ChargeCard.exe" -ArgumentList '/game', $Game; return }

# ---- the choices for this game and mode (games.json, written by the game window) ----
# Quality: 0 Low, 1 Medium, 2 High, 3 the highest. Fps 0 = no limit. Same defaults as GameSetup.cs.
function Get-GameChoice {
  $native = [LaptopShortcuts.Native]::FullSize()
  $c = switch ($Mode) {
    'MaxBattery'     { @{ Size = 'small'; Quality = 1; Fps = 60 } }
    'MaxPerformance' { @{ Size = 'full';  Quality = 3; Fps = 0 } }
    default          { @{ Size = 'full';  Quality = 2; Fps = 90 } }
  }
  $c.Combo = $true
  try {
    $all = (Get-Content "$DataDir\games.json" -Raw -ErrorAction Stop | ConvertFrom-Json).$Game
    if ($all.combo -is [bool]) { $c.Combo = $all.combo }
    $s = $all.$Mode
    if ("$($s.resolution)" -match '^(full|\d{3,5}x\d{3,5})$' -and $s.quality -in 0..3 -and ($s.fps -eq 0 -or $s.fps -in 30..360)) {
      $c.Size = "$($s.resolution)"; $c.Quality = [int]$s.quality; $c.Fps = [int]$s.fps
    }
  } catch {}
  $nw, $nh = $native -split 'x' | ForEach-Object { [int]$_ }
  # small = 1920 wide in the same shape as the screen, if the screen has it
  if ($c.Size -eq 'small') { $c.Size = [LaptopShortcuts.Native]::Sizes() | Where-Object { $w, $h = $_ -split 'x'; [int]$w -eq 1920 -and [math]::Abs([int]$w / [int]$h - $nw / $nh) -lt 0.02 } | Select-Object -First 1 }
  if (-not $c.Size -or $c.Size -eq 'full') { $c.Size = $native }
  $c.W, $c.H = $c.Size -split 'x' | ForEach-Object { [int]$_ }
  $c
}

# ---- Sifu ----
function Set-IniValue([string]$Text, [string]$Section, [string]$Key, [string]$Value) {
  $pattern = "(?m)^$([regex]::Escape($Key))=[^\r\n]*"
  if ($Text -match $pattern) { return [regex]::Replace($Text, $pattern, "$Key=$Value") }
  $header = "(?m)^\[$([regex]::Escape($Section))\][ \t]*"
  if ($Text -match $header) { return ([regex]$header).Replace($Text, "[$Section]`r`n$Key=$Value", 1) }
  return $Text + "`r`n[$Section]`r`n$Key=$Value`r`n"
}

# Edits one ini file. The first time, it keeps a copy of the original for uninstall.
function Edit-Ini([string]$Name, $Section, $Values) {
  $file = "$SifuConfig\$Name"
  if (-not (Test-Path $file)) { return }
  if (-not (Test-Path "$SifuBackup\$Name")) { New-Item -ItemType Directory -Force $SifuBackup | Out-Null; Copy-Item $file "$SifuBackup\$Name" }
  $text = [IO.File]::ReadAllText($file)
  foreach ($k in $Values.Keys) { $text = Set-IniValue $text $Section $k $Values[$k] }
  [IO.File]::WriteAllText($file, $text)
}

function Set-SifuGraphics($c) {
  $quality = [ordered]@{ 'sg.ResolutionQuality' = '100.000000'; 'sg.TextureQuality' = [math]::Min(3, $c.Quality + 1) }
  foreach ($k in 'ViewDistance','AntiAliasing','Shadow','PostProcess','Effects','Foliage','Shading') { $quality["sg.${k}Quality"] = $c.Quality }
  Edit-Ini 'GameUserSettings.ini' 'ScalabilityGroups' $quality

  $display = [ordered]@{
    ResolutionSizeX = $c.W; LastUserConfirmedResolutionSizeX = $c.W
    ResolutionSizeY = $c.H; LastUserConfirmedResolutionSizeY = $c.H
    FrameRateLimit = "$($c.Fps).000000"; bUseVSync = 'False'
  }
  if (Test-Path "$env:SystemRoot\System32\nvidia-smi.exe") { $display.DLSSQuality = 'Auto' }
  Edit-Ini 'GameUserSettings.ini' '/Script/Sifu.WGGameUserSettings' $display

  # Stops camera flicks at doors and new areas: no mouse smoothing, smaller loading hitches
  Edit-Ini 'Input.ini' '/Script/Engine.InputSettings' ([ordered]@{ bEnableMouseSmoothing = 'False'; bViewAccelerationEnabled = 'False' })
  Edit-Ini 'Engine.ini' '/Script/Engine.StreamingSettings' ([ordered]@{
    's.AsyncLoadingThreadEnabled' = 'True'; 's.AsyncLoadingTimeLimit' = '2'
    's.LevelStreamingComponentsRegistrationGranularity' = '10'; 's.LevelStreamingComponentsUnregistrationGranularity' = '5'
    's.UnregisterComponentsTimeLimit' = '1' })
  Edit-Ini 'Engine.ini' 'SystemSettings' ([ordered]@{
    't.MaxFPS' = $c.Fps; 'r.Streaming.LimitPoolSizeToVRAM' = '1'; 'r.Streaming.FramesForFullUpdate' = '5' })
}

# ---- Destiny 2 ----
# Only changes values that Destiny 2 itself already wrote. Never adds a line, never touches key bindings, the game's files or its memory.
# The file does not exist until the game has run once.
function Set-Cvars($Values) {
  $bytes = [IO.File]::ReadAllBytes($Cvars)
  $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
  $old = [IO.File]::ReadAllText($Cvars); $text = $old
  foreach ($k in $Values.Keys) {
    $pattern = [regex]"(<cvar\s+name=`"$k`"\s+value=`")[^`"]*(`")"
    if ($pattern.Matches($text).Count -eq 1) { $text = $pattern.Replace($text, "`${1}$($Values[$k])`${2}") }
  }
  [void][xml]$text   # never write a file the game could not read
  if ($text -ne $old) { [IO.File]::WriteAllText($Cvars, $text, (New-Object Text.UTF8Encoding($bom))) }
}

function Set-DestinyGraphics($c) {
  if (-not (Test-Path $Cvars)) { return }
  if (-not (Test-Path $CvarsBackup)) { New-Item -ItemType Directory -Force (Split-Path $CvarsBackup) | Out-Null; Copy-Item $Cvars $CvarsBackup }
  $detail = [math]::Min(2, $c.Quality)   # these have three steps, textures and shadows have five
  Set-Cvars ([ordered]@{
    fullscreen_resolution_width = $c.W; fullscreen_resolution_height = $c.H
    framerate_cap_enabled = [int]($c.Fps -gt 0); framerate_cap = $(if ($c.Fps -gt 0) { $c.Fps } else { 240 })
    texture_quality = $c.Quality + 1; shadow_quality = $c.Quality + 1
    environment_detail = $detail; character_detail = $detail; foliage_detail = $detail })
}

# ---- run ----
$process = @{ Sifu = 'Sifu-Win64-Shipping'; Destiny2 = 'destiny2' }[$Game]
$running = [bool](Get-Process $process -ErrorAction SilentlyContinue)

if ($Restore) {
  if ($running) { return }
  if ($Game -eq 'Sifu') { if ((Test-Path $SifuBackup) -and (Test-Path $SifuConfig)) { Copy-Item "$SifuBackup\*" $SifuConfig -Force } }
  elseif ((Test-Path $CvarsBackup) -and (Test-Path $Cvars)) {
    # Only the values the modes change: key bindings you set since then stay
    $first = [IO.File]::ReadAllText($CvarsBackup); $values = [ordered]@{}
    foreach ($k in $DestinyKeys) { $m = [regex]::Match($first, "<cvar\s+name=`"$k`"\s+value=`"([^`"]*)`""); if ($m.Success) { $values[$k] = $m.Groups[1].Value } }
    Set-Cvars $values
  }
  return
}

# Both games read their graphics settings only at startup (and Destiny 2 writes them again when it closes)
$choice = Get-GameChoice
if (-not $running) {
  try { if ($Game -eq 'Sifu') { Set-SifuGraphics $choice } else { Set-DestinyGraphics $choice } }
  catch { if ($NoLaunch) { return }; Show-Toast "Could not write the game's settings, it starts with its own: $_" }
}
if ($NoLaunch) { return }
if (-not $running) {
  if ($Game -eq 'Sifu') {
    if ($choice.Combo) { Start-Process "$PSScriptRoot\SifuCombo.exe" -ArgumentList 'x2' }
    Start-Process $SifuUri
  } else {
    # Bungie bans input macros: the Sifu mouse combo must not even be waiting in the background here
    Get-Process SifuCombo -ErrorAction SilentlyContinue | Where-Object Path -like "$PSScriptRoot\*" | Stop-Process -Force
    Start-Process $DestinyUri
  }
}
& "$PSScriptRoot\set-mode.ps1" -Mode $Mode -SkipGames