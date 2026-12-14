<#
.SYNOPSIS
  Sets up Windows so each monitor behaves like its own screen, and installs ActiveScreen.

.DESCRIPTION
  - Shows a taskbar on every monitor, and each taskbar only lists the windows on that monitor.
  - Installs ActiveScreen.exe to %LOCALAPPDATA%\ActiveScreen and starts it with Windows:
    Start, Alt+Tab and touchpad swipes then work on the monitor your cursor is on.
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
  [switch]$SkipSwipes
)

$ErrorActionPreference = 'Stop'
$installDir = Join-Path $env:LOCALAPPDATA 'ActiveScreen'
$installExe = Join-Path $installDir 'ActiveScreen.exe'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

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

# 3. Touchpad: three-finger swipes switch windows on the current screen only.
$hasTouchpad = (Get-ItemProperty "$touchpad\Status" -ErrorAction SilentlyContinue).Enabled -eq 1
if ($SkipSwipes) {
  Write-Host 'Touchpad: left as it is (-SkipSwipes).'
} elseif (-not $hasTouchpad) {
  Write-Host 'Touchpad: no precision touchpad found, skipped.'
} elseif (Test-OurSwipes) {
  Write-Host 'Touchpad: three-finger swipes already set up.' -ForegroundColor Green
} else {
  $t = Get-ItemProperty $touchpad
  $leftFree = $null -eq $t.ThreeFingerLeft -or $t.ThreeFingerLeft -eq 1
  $rightFree = $null -eq $t.ThreeFingerRight -or $t.ThreeFingerRight -eq 1
  $slide = $t.ThreeFingerSlideEnabled
  if ($leftFree -and $rightFree -and ($null -eq $slide -or $slide -eq 1 -or $slide -eq 65535)) {
    # Keep Windows' defaults for up (Task view) and down (Show desktop) unless already customised.
    if ($null -eq $t.ThreeFingerUp) { Set-ItemProperty $touchpad ThreeFingerUp 2 -Type DWord }
    if ($null -eq $t.ThreeFingerDown) { Set-ItemProperty $touchpad ThreeFingerDown 3 -Type DWord }
    Set-ItemProperty $touchpad ThreeFingerSlideEnabled 65535 -Type DWord
    Set-ItemProperty $touchpad ThreeFingerLeft 65535 -Type DWord
    Set-ItemProperty $touchpad ThreeFingerLeftKeyParams $swipeLeftKeys -Type DWord
    Set-ItemProperty $touchpad ThreeFingerRight 65535 -Type DWord
    Set-ItemProperty $touchpad ThreeFingerRightKeyParams $swipeRightKeys -Type DWord
    Write-Host 'Touchpad: three-finger swipe left/right now switch windows on the current screen.' -ForegroundColor Green
    Write-Host '  If swipes still behave the old way, sign out and back in once.'
  } else {
    Write-Host 'Touchpad: you already customised three-finger swipes, so they were left alone.' -ForegroundColor Yellow
    Write-Host '  To use ActiveScreen with them, see "Touchpad swipes" in the README.' -ForegroundColor Yellow
  }
}

# 4. Install and autostart ActiveScreen.
Stop-ActiveScreen
New-Item -ItemType Directory -Force $installDir | Out-Null
Copy-Item $source $installExe -Force
Set-ItemProperty -Path $runKey -Name ActiveScreen -Value "`"$installExe`""
Start-Process $installExe
Write-Host "ActiveScreen installed to $installExe and set to start with Windows." -ForegroundColor Green

# 5. PowerToys FancyZones check (new windows open on the monitor under the cursor).
$fz = Join-Path $env:LOCALAPPDATA 'Microsoft\PowerToys\FancyZones\settings.json'
if (Test-Path $fz) {
  $p = (Get-Content $fz -Raw | ConvertFrom-Json).properties
  $active = $p.fancyzones_openWindowOnActiveMonitor.value
  $lastZone = $p.fancyzones_appLastZone_moveWindows.value
  if ($active -and -not $lastZone) {
    Write-Host 'PowerToys FancyZones: new windows already open on the active monitor.' -ForegroundColor Green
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
