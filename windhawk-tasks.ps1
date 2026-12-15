<#
.SYNOPSIS
  Lets ActiveScreen switch its Windhawk mods off when you unplug down to one screen,
  and back on when a second screen is plugged in.

.DESCRIPTION
  Windhawk keeps its mod list in HKLM, which only an administrator can change. This script
  (run once, as administrator; setup.ps1 does that for you) creates two scheduled tasks:

    \ActiveScreen\Windhawk mods off  - turns off the mods below that are on, and notes which.
                                      If no other Windhawk mod is on, it then closes Windhawk
                                      completely (service and tray icon) and sets its service to
                                      Manual, so it doesn't start with Windows on one screen.
    \ActiveScreen\Windhawk mods on   - turns back on only the mods the "off" task turned off,
                                      and starts Windhawk again if the "off" task closed it
                                      (ActiveScreen also runs it at sign-in with two screens).

  Mods handled: alt-tab-per-monitor, task-view-on-cursor-monitor (also as local@ when pasted in), secondary-monitor-pin. Your other Windhawk mods are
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
$root = 'HKLM:\SOFTWARE\ActiveScreen'
$mark = "$root\WindhawkOff"
$ours = 'alt-tab-per-monitor', 'task-view-on-cursor-monitor', 'local@task-view-on-cursor-monitor', 'secondary-monitor-pin'
$exe = $null
$svcKey = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\Windhawk' -ErrorAction SilentlyContinue
if ($svcKey -and $svcKey.ImagePath -match '^"?([^"]+?\.exe)') { $exe = $Matches[1] }
'@
$offScript = $common + @'

foreach ($n in $ours) {
  $k = "$mods\$n"
  if ((Test-Path $k) -and ((Get-ItemProperty $k).Disabled -ne 1)) {
    if (-not (Test-Path $mark)) { New-Item $mark -Force | Out-Null }
    New-ItemProperty $mark $n -Value 1 -PropertyType DWord -Force | Out-Null
    Set-ItemProperty $k Disabled 1 -Type DWord
  }
}
# Close Windhawk itself too, but only if nothing else of the user's runs in it.
$others = @(Get-ChildItem $mods -ErrorAction SilentlyContinue | Where-Object {
  $ours -notcontains $_.PSChildName -and (Get-ItemProperty $_.PSPath).Disabled -ne 1 })
$svc = Get-Service Windhawk -ErrorAction SilentlyContinue
if ($exe -and $others.Count -eq 0 -and $svc -and $svc.Status -eq 'Running') {
  if (-not (Test-Path $root)) { New-Item $root -Force | Out-Null }
  New-ItemProperty $root WindhawkStopped -Value 1 -PropertyType DWord -Force | Out-Null
  & $exe -exit -wait -timeout 15000
}
# While ActiveScreen keeps it closed, don't let it start with Windows either.
$svc = Get-Service Windhawk -ErrorAction SilentlyContinue
if ($svc -and (Get-ItemProperty $root -ErrorAction SilentlyContinue).WindhawkStopped -and $svc.StartType -eq 'Automatic') {
  New-ItemProperty $root WindhawkManual -Value 1 -PropertyType DWord -Force | Out-Null
  Set-Service Windhawk -StartupType Manual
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
$state = Get-ItemProperty $root -ErrorAction SilentlyContinue
if ($state.WindhawkStopped -or $state.WindhawkManual) {
  if ($state.WindhawkStopped) { Remove-ItemProperty $root WindhawkStopped }
  $svc = Get-Service Windhawk -ErrorAction SilentlyContinue
  # Start-Service keeps the start type (Manual), so Windhawk still won't start with Windows.
  if ($svc -and $svc.Status -ne 'Running') { Start-Service Windhawk }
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
  if ((Get-ItemProperty 'HKLM:\SOFTWARE\ActiveScreen' -ErrorAction SilentlyContinue).WindhawkManual) {
    Set-Service Windhawk -StartupType Automatic  # as Windhawk set itself up
  }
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
  $def.RegistrationInfo.Description = 'ActiveScreen: ' + $pair[0] + ' (see windhawk-tasks.ps1) [tasks v5]'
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
