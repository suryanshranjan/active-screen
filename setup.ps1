<#
.SYNOPSIS
  Sets up Windows so each monitor behaves like its own screen, and installs ActiveScreen.

.DESCRIPTION
  - Shows a taskbar on every monitor, and each taskbar only lists the windows on that monitor.
  - Installs ActiveScreen.exe to %LOCALAPPDATA%\ActiveScreen and starts it with Windows:
    Start and Alt+Tab then work on the monitor your cursor is on.
    With a single monitor ActiveScreen stays out of the way.
  - Checks Microsoft PowerToys FancyZones and tells you which setting makes new windows
    open on the monitor your cursor is on.

  Run again with -Uninstall to remove ActiveScreen. Taskbar settings are left as they are
  (change them in Settings > Personalization > Taskbar).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\setup.ps1
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\setup.ps1 -Uninstall
#>
param(
  [switch]$Uninstall,
  [switch]$SkipTaskbar,
  [switch]$SkipSwipes,
  [switch]$SkipWindhawk
)

$ErrorActionPreference = 'Stop'
$installDir = Join-Path $env:LOCALAPPDATA 'ActiveScreen'
$installExe = Join-Path $installDir 'ActiveScreen.exe'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

# Windhawk's mod list is admin-only: windhawk-tasks.ps1 (run elevated, one UAC prompt) adds two
# scheduled tasks so ActiveScreen can switch its Windhawk mods off with one screen and back on.
$windhawkTasks = Join-Path $PSScriptRoot 'windhawk-tasks.ps1'
function Test-WindhawkTasksPresent {
  & cmd.exe /c 'schtasks.exe /query /tn "\ActiveScreen\Windhawk mods on" >nul 2>&1'
  return $LASTEXITCODE -eq 0
}
function Test-WindhawkTasks {
  # Present and current: version 4 (closes Windhawk itself, knows the Task view mod, also as a local mod).
  $xml = & cmd.exe /c 'schtasks.exe /query /tn "\ActiveScreen\Windhawk mods on" /xml 2>nul'
  return ($LASTEXITCODE -eq 0) -and (($xml -join '') -match 'tasks v4')
}
function Invoke-WindhawkTasks([string]$arguments) {
  $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList (
    "-NoProfile -ExecutionPolicy Bypass -File `"$windhawkTasks`" $arguments")
  return $p.ExitCode -eq 0
}

function Stop-ActiveScreen {
  Get-Process ActiveScreen -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Milliseconds 500
}

# Three-finger swipe left/right as "Custom shortcut" Win+Ctrl+Alt+Left/Right.
# These are the exact values Windows Settings writes for that choice:
# action 65535 = custom shortcut; key params = (virtual key << 16) | modifiers (0x15 = Ctrl + Win + Alt).
$touchpad = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad'
$swipeLeftKeys = (0x25 -shl 16) -bor 0x15
$swipeRightKeys = (0x27 -shl 16) -bor 0x15

function Test-OurSwipes {
  $t = Get-ItemProperty $touchpad -ErrorAction SilentlyContinue
  return $t -and $t.ThreeFingerLeft -eq 65535 -and $t.ThreeFingerLeftKeyParams -eq $swipeLeftKeys `
    -and $t.ThreeFingerRight -eq 65535 -and $t.ThreeFingerRightKeyParams -eq $swipeRightKeys
}

if ($Uninstall) {
  Stop-ActiveScreen
  if ((Test-WindhawkTasksPresent) -and (Test-Path $windhawkTasks)) {
    Write-Host 'Removing the Windhawk tasks (Windows asks for permission)...'
    try {
      if (Invoke-WindhawkTasks '-Remove') { Write-Host 'Windhawk tasks removed; your mods are left on.' }
      else { Write-Host 'Windhawk tasks not removed. Run windhawk-tasks.ps1 -Remove as administrator.' -ForegroundColor Yellow }
    } catch { Write-Host 'Windhawk tasks not removed (permission declined).' -ForegroundColor Yellow }
  }
  Remove-ItemProperty -Path $runKey -Name ActiveScreen -ErrorAction SilentlyContinue
  if (Test-Path $installDir) { Remove-Item $installDir -Recurse -Force }
  Remove-Item 'HKCU:\Software\ActiveScreen' -Recurse -ErrorAction SilentlyContinue
  if (Test-OurSwipes) {
    # Back to Windows' default: three-finger swipe left/right = Switch apps.
    Set-ItemProperty $touchpad ThreeFingerLeft 1 -Type DWord
    Set-ItemProperty $touchpad ThreeFingerRight 1 -Type DWord
    Remove-ItemProperty $touchpad ThreeFingerLeftKeyParams, ThreeFingerRightKeyParams -ErrorAction SilentlyContinue
    Write-Host 'Touchpad: three-finger swipe left/right set back to "Switch apps".'
  }
  $tp = Get-ItemProperty $touchpad -ErrorAction SilentlyContinue
  if ($tp -and $tp.ThreeFingerSlideEnabled -eq 65535 -and $tp.ThreeFingerLeft -eq 1 -and $tp.ThreeFingerRight -eq 1 -and
      $tp.ThreeFingerUp -eq 2 -and $tp.ThreeFingerDown -eq 3) {
    # Same values as Windows' preset: show it as "Switch apps and show desktop" again, not "Custom".
    Set-ItemProperty $touchpad ThreeFingerSlideEnabled 1 -Type DWord
  }
  Write-Host 'ActiveScreen removed.' -ForegroundColor Green
  return
}

# 1. Find or build the exe.
$candidates = @(
  (Join-Path $PSScriptRoot 'ActiveScreen.exe'),
  (Join-Path $PSScriptRoot 'dist\ActiveScreen.exe')
)
$source = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $source) {
  Write-Host 'Building ActiveScreen.exe...'
  & cmd /c "`"$PSScriptRoot\build.cmd`""
  if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
  $source = Join-Path $PSScriptRoot 'dist\ActiveScreen.exe'
}

# 2. Taskbar on every monitor, each one showing only its own windows.
if (-not $SkipTaskbar) {
  $adv = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
  Set-ItemProperty $adv MMTaskbarEnabled 1 -Type DWord
  Set-ItemProperty $adv MMTaskbarMode 2 -Type DWord   # 2 = taskbar where the window is open
  Write-Host 'Taskbar: shown on all displays, apps listed on the taskbar of their own display.'
  Stop-Process -Name explorer -Force
  Start-Sleep -Seconds 3
  if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer }
}

# 3. Touchpad: three-finger swipes are left as Windows' own. Per-screen swipes can be turned on
#    from the ActiveScreen tray menu.

# 4. Windhawk (before ActiveScreen starts, so it finds the tasks): let ActiveScreen switch its mods off with one screen and back on with two.
if (-not $SkipWindhawk -and (Test-Path 'HKLM:\SOFTWARE\Windhawk') -and (Test-Path $windhawkTasks)) {
  if (Test-WindhawkTasks) {
    Write-Host 'Windhawk: tasks already set up; Windhawk closes with one screen.' -ForegroundColor Green
  } else {
    Write-Host 'Windhawk found. Adding two tasks so its mods switch off with one screen (Windows asks for permission)...'
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    try {
      if (Invoke-WindhawkTasks "-UserSid $sid") { Write-Host 'Windhawk: done.' -ForegroundColor Green }
      else { Write-Host 'Windhawk: tasks not added; mods stay on with one screen.' -ForegroundColor Yellow }
    } catch { Write-Host 'Windhawk: permission declined; mods stay on with one screen.' -ForegroundColor Yellow }
  }
}

# 5. Install and autostart ActiveScreen.
Stop-ActiveScreen
New-Item -ItemType Directory -Force $installDir | Out-Null
Copy-Item $source $installExe -Force
Set-ItemProperty -Path $runKey -Name ActiveScreen -Value "`"$installExe`""
Start-Process $installExe
Write-Host "ActiveScreen installed to $installExe and set to start with Windows." -ForegroundColor Green

# 6. PowerToys FancyZones check (new windows open on the monitor under the cursor).
$fz = Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\FancyZones\settings.json'
if (Test-Path $fz) {
  $p = (Get-Content $fz -Raw | ConvertFrom-Json).properties
  $active = $p.fancyzones_openWindowOnActiveMonitor.value
  $lastZone = $p.fancyzones_appLastZone_moveWindows.value
  $general = Get-Content (Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\settings.json') -Raw -ErrorAction SilentlyContinue |
    ConvertFrom-Json -ErrorAction SilentlyContinue
  if ($active -and -not $lastZone) {
    Write-Host 'PowerToys FancyZones: new windows open on the active monitor.' -ForegroundColor Green
    if ($general -and -not $general.startup) {
      Write-Host '  But PowerToys does not start with Windows, so after a restart this stops working.' -ForegroundColor Yellow
      Write-Host '  Open PowerToys > General and turn ON "Run at startup".' -ForegroundColor Yellow
    }
    if (-not (Get-Process PowerToys -ErrorAction SilentlyContinue)) {
      Write-Host '  PowerToys is not running right now: start it from the Start menu.' -ForegroundColor Yellow
    }
  } else {
    Write-Host 'PowerToys FancyZones: open PowerToys > FancyZones > Window behavior and turn ON' -ForegroundColor Yellow
    Write-Host '  "Move newly created windows to the current active monitor", and turn OFF' -ForegroundColor Yellow
    Write-Host '  "Move newly created windows to their last known zone".' -ForegroundColor Yellow
  }
} else {
  Write-Host 'Tip: install Microsoft PowerToys and turn on FancyZones >' -ForegroundColor Yellow
  Write-Host '  "Move newly created windows to the current active monitor" so new apps open where your cursor is.' -ForegroundColor Yellow
}

Write-Host ''
Write-Host 'One manual step left (Windows does not allow scripts to set it):' -ForegroundColor Cyan
Write-Host '  Settings > System > Display > Multiple displays: turn ON' -ForegroundColor Cyan
Write-Host '  "Remember window locations based on monitor connection".' -ForegroundColor Cyan
