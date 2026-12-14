<#
.SYNOPSIS
  Lets ActiveScreen switch its Windhawk mods off when you unplug down to one screen,
  and back on when a second screen is plugged in.

.DESCRIPTION
  Windhawk keeps its mod list in HKLM, which only an administrator can change. This script
  (run once, as administrator; setup.ps1 does that for you) creates two scheduled tasks:

    \ActiveScreen\Windhawk mods off  - turns off the mods below that are on, and notes which
    \ActiveScreen\Windhawk mods on   - turns back on only the mods the "off" task turned off

  Mods handled: alt-tab-per-monitor, secondary-monitor-pin. Your other Windhawk mods are
  never touched. The tasks run fixed commands as SYSTEM, take no input, and the only thing
  your account may do with them is start them. Windhawk loads and unloads mods live when
  this setting changes, so nothing restarts.

  -Remove turns any mods the tasks turned off back on, then deletes the tasks.
#>
param(
  [string]$UserSid,
  [switch]$Remove
)

$ErrorActionPreference = 'Stop'
$folderName = 'ActiveScreen'
$offName = 'Windhawk mods off'
$onName = 'Windhawk mods on'

$common = @'
$mods = 'HKLM:\SOFTWARE\Windhawk\Engine\Mods'
$mark = 'HKLM:\SOFTWARE\ActiveScreen\WindhawkOff'
'@
$offScript = $common + @'

foreach ($n in 'alt-tab-per-monitor', 'secondary-monitor-pin') {
  $k = "$mods\$n"
  if ((Test-Path $k) -and ((Get-ItemProperty $k).Disabled -ne 1)) {
    if (-not (Test-Path $mark)) { New-Item $mark -Force | Out-Null }
    New-ItemProperty $mark $n -Value 1 -PropertyType DWord -Force | Out-Null
    Set-ItemProperty $k Disabled 1 -Type DWord
  }
}
'@
$onScript = $common + @'

if (Test-Path $mark) {
  foreach ($n in (Get-Item $mark).Property) {
    $k = "$mods\$n"
    if (Test-Path $k) { Set-ItemProperty $k Disabled 0 -Type DWord }
    Remove-ItemProperty $mark $n
  }
}
'@

function Invoke-Inline([string]$script) {
  & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand `
    ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script)))
}

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
  [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) { throw 'Run this as administrator (setup.ps1 asks for it).' }

$service = New-Object -ComObject Schedule.Service
$service.Connect()
$root = $service.GetFolder('\')

if ($Remove) {
  Invoke-Inline $onScript
  try {
    $folder = $root.GetFolder($folderName)
    foreach ($t in $offName, $onName) { try { $folder.DeleteTask($t, 0) } catch {} }
    $root.DeleteFolder($folderName, 0)
  } catch {}
  Remove-Item 'HKLM:\SOFTWARE\ActiveScreen' -Recurse -ErrorAction SilentlyContinue
  Write-Host 'Windhawk tasks removed; mods left on as before.'
  return
}

if (-not $UserSid) { throw 'Pass -UserSid (the account that runs ActiveScreen).' }
[void](New-Object Security.Principal.SecurityIdentifier $UserSid)  # must be a valid SID

# SYSTEM and Administrators: full control. The user: read and run, nothing else.
$sddl = "D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;$UserSid)"
try { $folder = $root.GetFolder($folderName) } catch { $folder = $root.CreateFolder($folderName, $sddl) }

foreach ($pair in @(@($offName, $offScript), @($onName, $onScript))) {
  $def = $service.NewTask(0)
  $def.RegistrationInfo.Description = 'ActiveScreen: ' + $pair[0] + ' (see windhawk-tasks.ps1)'
  $def.Settings.DisallowStartIfOnBatteries = $false
  $def.Settings.StopIfGoingOnBatteries = $false
  $def.Settings.ExecutionTimeLimit = 'PT1M'
  $def.Settings.AllowHardTerminate = $true
  $def.Settings.StartWhenAvailable = $false
  $def.Settings.Hidden = $true
  $action = $def.Actions.Create(0)
  $action.Path = 'powershell.exe'
  $action.Arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand ' +
    [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($pair[1]))
  # 6 = create or update; 5 = run as a service account (SYSTEM), no password stored.
  [void]$folder.RegisterTaskDefinition($pair[0], $def, 6, 'SYSTEM', $null, 5, $sddl)
}
Write-Host 'Windhawk tasks created: ActiveScreen can now switch its mods off with one screen.' -ForegroundColor Green
