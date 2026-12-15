# ActiveScreen

**Make each monitor on Windows 11 behave like its own screen, the way a Mac does.**

With an extended display, Windows treats your monitors as one big desk: the Start menu always opens
on the main screen, and Alt+Tab and the three-finger touchpad swipe always show up on the main screen
with windows from every screen. This project fixes that with a few small pieces:

- **ActiveScreen**: a tiny tray app (this repo) that makes <kbd>Win</kbd> open Start on the screen
  your cursor is on.
- **The free Windhawk mod "Alt+Tab per monitor"**: it moves Windows' *own* Alt+Tab and three-finger
  swipe switcher, with the same look and animation, to the screen your cursor is on, showing only that
  screen's windows.
- **The "Task view on cursor monitor" mod** (in this repo, for Windhawk): Windows' own Task view
  (three-finger swipe up, <kbd>Win</kbd>+<kbd>Tab</kbd>) opens on the screen your cursor is on.
- **PowerToys FancyZones** (optional): new apps open on the screen your cursor is on.

When you unplug down to one screen, ActiveScreen switches all of this off (it closes Windhawk and
PowerToys too, if it started them) and Windows works exactly as it did before.

| | Windows on its own | With this setup |
| --- | --- | --- |
| <kbd>Win</kbd> | Start opens on the main screen | Start opens on the screen your cursor is on |
| <kbd>Alt</kbd>+<kbd>Tab</kbd> | On the main screen, every window | On the screen your cursor is on, only its windows |
| Three-finger swipe left/right | On the main screen, every window | On the screen your cursor is on, only its windows |
| Three-finger swipe up / <kbd>Win</kbd>+<kbd>Tab</kbd> | Task view on a screen Windows picks | Task view on the screen your cursor is on |
| Opening a new app | On the main screen or where it last was | On the screen your cursor is on (PowerToys) |
| Taskbar | Every app on every taskbar | Each screen's taskbar shows only its own apps |
| **Only one screen connected** | Normal Windows | **Normal Windows, exactly as before.** ActiveScreen, the mods, Windhawk and PowerToys switch off |

Nothing is redrawn or replaced: Start, the taskbar, Alt+Tab, Task view and the swipe animations are all Windows' own.

---

## Contents

1. [Quick setup (about 5 minutes)](#quick-setup-about-5-minutes)
2. [What each step changes](#what-each-step-changes)
3. [Using it day to day](#using-it-day-to-day)
4. [Unplugging and plugging in a monitor](#unplugging-and-plugging-in-a-monitor)
5. [Optional extras](#optional-extras)
6. [Troubleshooting](#troubleshooting)
7. [Uninstall](#uninstall)
8. [How it works](#how-it-works)
9. [Build from source](#build-from-source)
10. [Requirements and limitations](#requirements-and-limitations)

---

## Quick setup (about 5 minutes)

### Step 1: Install ActiveScreen

1. Download `ActiveScreen.zip` from the [latest release](https://github.com/suryanshranjan/active-screen/releases/latest)
   and unzip it anywhere (for example your Downloads folder).
2. In the unzipped folder, right-click `setup.ps1` and choose **Run with PowerShell**, or open PowerShell
   in that folder and run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup.ps1
   ```

3. The taskbar disappears for a second while Explorer restarts. That's expected.

When it finishes, a small ActiveScreen icon appears in the tray (only while two or more screens are connected).

> The exe isn't code-signed, so Windows SmartScreen may warn you the first time.
> Choose **More info → Run anyway**, or [build it yourself](#build-from-source).

### Step 2: Install Windhawk and the "Alt+Tab per monitor" mod

This is what puts Windows' own Alt+Tab and three-finger swipe on the screen you're using.

1. Install [Windhawk](https://windhawk.net) (free, open source). Either download it from the website, or run:

   ```powershell
   winget install --id RamenSoftware.Windhawk -e
   ```

2. Open Windhawk and click **Explore** (top right).
3. Search for **Alt+Tab per monitor** and click **Details** on the mod with that name (by L3r0y).
4. Click **Install**, then **Accept Risk and Install**. It compiles for a few seconds.
5. Leave the mod's settings at their defaults:

   | Setting | Value |
   | --- | --- |
   | Alt+Tab: Display location | Monitor where the cursor is |
   | Alt+Tab: Windows to show | Cursor's monitor only |

6. Recommended: the **Task view on cursor monitor** mod, so a three-finger swipe up (or
   <kbd>Win</kbd>+<kbd>Tab</kbd>) opens Windows' own Task view on the screen your cursor is on. It's in this
   repo, not in Windhawk's catalog: open [`windhawk/task-view-on-cursor-monitor.wh.cpp`](windhawk/task-view-on-cursor-monitor.wh.cpp),
   copy all of it, then in Windhawk click **Create a New Mod**, select all the sample code (<kbd>Ctrl</kbd>+<kbd>A</kbd>),
   paste, click **Compile Mod**, then **Exit Editing Mode**. It only changes which screen Task view opens on;
   with one screen it does nothing.

7. Run `setup.ps1` once more (add `-SkipTaskbar` so the taskbar doesn't restart):

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup.ps1 -SkipTaskbar
   ```

   It sees Windhawk and asks Windows for permission **once** (click **Yes**). This lets ActiveScreen
   close Windhawk when you unplug down to one screen and start it again when you plug in
   ([details](#unplugging-and-plugging-in-a-monitor)). Click *No* and everything else still works;
   Windhawk just stays running with one screen. (If you set this up with an earlier version, run it once
   more: the tasks are updated when ActiveScreen learns about new mods.)

Windhawk starts with Windows by itself. ActiveScreen notices the mod within a few seconds and leaves
Alt+Tab to it.

### Step 3: Check your touchpad gestures are Windows' default

Settings → Bluetooth & devices → Touchpad → **Three-finger gestures** → **Swipes** should be
**Switch apps and show desktop**. If it says *Custom*, pick *Switch apps and show desktop*.

### Step 4 (recommended): Make the taskbar feel like the Mac Dock

Settings → Personalization → Taskbar → Taskbar behaviors → turn on **Automatically hide the taskbar**.
Each screen's taskbar then slides up only when you push the cursor to the bottom of *that* screen.

### Step 5 (recommended): Keep windows on their screen when you re-plug

Settings → System → Display → Multiple displays → turn on
**Remember window locations based on monitor connection**.

That's it. Try it: move the cursor to your second screen and press <kbd>Win</kbd>, <kbd>Alt</kbd>+<kbd>Tab</kbd>,
or swipe left/right with three fingers.

---

## What each step changes

**`setup.ps1`** (all per user, nothing system-wide):

| Change | Where |
| --- | --- |
| Show a taskbar on every display | `HKCU\...\Explorer\Advanced` `MMTaskbarEnabled = 1` |
| Each taskbar shows only the apps on its own screen | `HKCU\...\Explorer\Advanced` `MMTaskbarMode = 2` |
| Copy ActiveScreen to `%LOCALAPPDATA%\ActiveScreen` and start it | files + `HKCU\...\Run\ActiveScreen` |
| Check PowerToys FancyZones settings, if installed | read only |

It does **not** change touchpad gestures or display settings.

Only if Windhawk is installed, and only after you click **Yes** on the permission prompt, setup runs
[`windhawk-tasks.ps1`](windhawk-tasks.ps1) as administrator. It adds two scheduled tasks,
`\ActiveScreen\Windhawk mods off` and `\ActiveScreen\Windhawk mods on`. They run fixed commands that turn
ActiveScreen's Windhawk mods (*Alt+Tab per monitor*, *Task view on cursor monitor*, *Secondary Monitor Pin*) off or back on, and
note which ones they turned off in `HKLM\SOFTWARE\ActiveScreen`. If no other Windhawk mod of yours is on,
the "off" task also closes Windhawk completely (`windhawk.exe -exit`) and sets its service to *Manual*, so it
doesn't start with Windows while only one screen is connected. The "on" task starts it again (on plug-in, and
at sign-in when two screens are connected). Uninstall sets the service back to *Automatic*. If you use other Windhawk mods, Windhawk keeps running for them and
they are never touched. Your account may only start these tasks, not change them.

Options: `-SkipTaskbar` leaves the taskbar settings alone, `-SkipWindhawk` skips the Windhawk tasks,
`-Uninstall` removes everything (see [Uninstall](#uninstall)).

**ActiveScreen** stores its own settings in `HKCU\Software\ActiveScreen` and writes a short log to
`%LOCALAPPDATA%\ActiveScreen\activescreen.log` (kept under 64 KB).

**Windhawk** installs to `C:\Program Files\Windhawk` and loads this mod into `explorer.exe` only.

---

## Using it day to day

### Start menu

Press <kbd>Win</kbd> with the cursor on any screen: Start opens on that screen. Press <kbd>Win</kbd> again
(or <kbd>Esc</kbd>) to close it. Shortcuts such as <kbd>Win</kbd>+<kbd>E</kbd>, <kbd>Win</kbd>+<kbd>R</kbd>
and <kbd>Win</kbd>+<kbd>D</kbd> work as usual.

### Alt+Tab and three-finger swipe

With the Windhawk mod installed, both open Windows' own switcher on the screen your cursor is on,
listing only that screen's windows, with Windows' own animation.

Need every window from every screen? <kbd>Win</kbd>+<kbd>Tab</kbd> (Task view) still shows all of them,
and <kbd>Win</kbd>+<kbd>Alt</kbd>+<kbd>Tab</kbd> shows Windows' full switcher on the main screen
(configurable in the mod's settings).

**Without the Windhawk mod**, ActiveScreen handles <kbd>Alt</kbd>+<kbd>Tab</kbd> itself with its own
switcher in the same style (live previews, icons, titles), limited to the cursor's screen:
hold <kbd>Alt</kbd>, press <kbd>Tab</kbd> / <kbd>Shift</kbd>+<kbd>Tab</kbd> or the arrow keys,
release <kbd>Alt</kbd> or press <kbd>Enter</kbd> to switch, <kbd>Esc</kbd> to cancel. The swipe then
stays Windows' own, on the main screen.

### Moving windows between screens

<kbd>Win</kbd>+<kbd>Shift</kbd>+<kbd>←</kbd>/<kbd>→</kbd> moves the active window to the other screen.

### Tray menu

Right-click the ActiveScreen tray icon to turn each feature on or off, toggle **Start with Windows**,
open the touchpad, taskbar and display settings, or exit.

---

## Unplugging and plugging in a monitor

- **Unplug your second screen**: ActiveScreen switches itself off within a second. It removes its
  keyboard and window hooks and hides its tray icon, so Windows works exactly as if it weren't installed.
  It closes PowerToys if it started it, turns its Windhawk mods off and closes Windhawk itself, tray icon included, so Windows' own
  Alt+Tab, swipes and desktops run without it (needs the one-time permission from
  [step 2](#step-2-install-windhawk-and-the-alttab-per-monitor-mod)). If you use other Windhawk mods,
  Windhawk stays open for them. A mod you had turned off yourself stays off.
- **Plug it back in**: everything comes back on its own within a few seconds, including Windhawk,
  the mods ActiveScreen turned off, and PowerToys (if FancyZones is on and PowerToys isn't already running). Nothing to restart.

With one screen ActiveScreen stays in the background using no hooks, only waiting for a second screen.

---

## Optional extras

| What you want | How |
| --- | --- |
| New apps open on the screen your cursor is on | [PowerToys](https://aka.ms/installpowertoys) → FancyZones → *Move newly created windows to the current active monitor* **on**, and *Move newly created windows to their last known zone* **off**. You don't need *Run at startup*: ActiveScreen starts PowerToys when a second screen is connected and closes it again with one screen (only if ActiveScreen was the one that started it). Windows that are already open stay on their own screen |
| Per-screen swipes without Windhawk | Tray menu → **Per-screen touchpad swipes**. ActiveScreen then sets three-finger swipe left/right to its own shortcut (<kbd>Win</kbd>+<kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>←</kbd>/<kbd>→</kbd>) while two or more screens are connected, and puts Windows' *Switch apps* back with one screen, on exit and at sign-out. Off by default; the Windhawk mod is the better choice because it keeps Windows' own animation |
| Smoother laptop screen | Settings → System → Display → Advanced display → choose a higher refresh rate if your screen supports it |

### Switching desktops (four-finger swipe)

Windows has no separate desktops per screen: switching desktops (four-finger swipe left/right, or
<kbd>Win</kbd>+<kbd>Ctrl</kbd>+<kbd>←</kbd>/<kbd>→</kbd>) always switches every screen together, and
Microsoft offers no setting for it. The closest you can get without replacing Windows' desktops:

- Windhawk → Explore → **Secondary Monitor Pin** (by tafadias) → Install. Windows on your second screen
  are then shown on every desktop, so a desktop switch changes only the main screen and the second
  screen stays as it is. Move a window back to the main screen and it belongs to one desktop again.
  It uses Windows' own *Show this window on all desktops*, keeps Windows' own swipe animation, and
  unpins its windows when it is turned off. ActiveScreen turns it off with one screen like the other mod.
- Fully separate desktops on each screen need a tool that replaces Windows' desktops, such as
  [Actual Virtual Desktops](https://actualtools.com/virtualdesktops) (paid). ActiveScreen doesn't do that.

---

## Troubleshooting

| Problem | Fix |
| --- | --- |
| Three-finger swipe does nothing | Settings → Touchpad → Three-finger gestures → **Swipes** must be *Switch apps and show desktop*, not *Custom* or *Nothing* |
| New apps open on the other screen | PowerToys must be running (tray icon) with FancyZones on. ActiveScreen starts it with two screens; check the log for "PowerToys: started" |
| Swipe up / <kbd>Win</kbd>+<kbd>Tab</kbd> opens Task view on the main screen | Install the **Task view on cursor monitor** mod ([step 2.6](#step-2-install-windhawk-and-the-alttab-per-monitor-mod)) |
| Swipe or Alt+Tab still appears on the main screen | Open Windhawk and check that **Alt+Tab per monitor** is installed and not disabled. If you just installed it, wait a few seconds |
| <kbd>Win</kbd> opens Start on the main screen | Check the tray icon is there (it only shows with two or more screens) and **Win key opens Start on this screen** is ticked. Also make sure **Show my taskbar on all displays** is on (Settings → Personalization → Taskbar → Taskbar behaviors) |
| Start on the second screen sometimes needs a second press | Look at `%LOCALAPPDATA%\ActiveScreen\activescreen.log`: each press records what happened. Please open an issue with those lines |
| An admin app is in front and Win / Alt+Tab behave like normal Windows | Expected: Windows blocks other apps from sending keys to administrator windows, so ActiveScreen steps aside to avoid stuck keys |
| Second monitor goes black or into standby after the laptop wakes up | That's the monitor or cable link, not ActiveScreen. Unplug and re-plug the cable (or dock), or power-cycle the monitor. If it mirrors instead of extending, press <kbd>Win</kbd>+<kbd>P</kbd> → **Extend** |
| SmartScreen blocks the exe | **More info → Run anyway**, or build it from source |
| Check whether ActiveScreen is running | Task Manager → Details → `ActiveScreen.exe` (with one screen it has no tray icon) |

---

## Uninstall

1. **ActiveScreen**: removes the app, its autostart entry and its settings, and puts touchpad swipes
   back to Windows' *Switch apps and show desktop* if ActiveScreen had changed them:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup.ps1 -Uninstall
   ```

   The taskbar settings from setup are kept. To undo them: Settings → Personalization → Taskbar →
   Taskbar behaviors → *Show my taskbar apps on* → **All taskbars**.

   If the Windhawk tasks were added, Windows asks for permission once more to remove them; any mod they
   had turned off is turned back on first.

2. **The Windhawk mods**: Windhawk → the mod → **Remove** (or **Disable** to keep it installed but off).
   To remove Windhawk itself: Settings → Apps → Installed apps → Windhawk → Uninstall.

---

## How it works

- **One file, no dependencies.** The whole app is [`src/ActiveScreen.cs`](src/ActiveScreen.cs), compiled
  with the C# compiler that ships with Windows.
- **Only with two or more screens.** ActiveScreen counts monitors at start-up and on every display change.
  With one screen it installs no hooks at all.
- **Keyboard hook.** A low-level keyboard hook runs on its own high-priority thread and only flips a few
  flags, so typing is never slowed. It's re-armed every 10 minutes and after unlocking, because Windows
  silently drops hooks after some system stalls.
- **Start on the current screen.** When <kbd>Win</kbd> is tapped on its own with the cursor on a non-main
  screen, an unused "mask" key is sent before the <kbd>Win</kbd> release so Windows doesn't open Start on
  the main screen. ActiveScreen then clicks the Start button on that screen's own taskbar, found with UI
  Automation. If the taskbar is auto-hidden it holds the cursor on the screen edge so the taskbar slides
  in, then puts the cursor back. It checks that Start really opened and retries once if not. If Start is
  already open, the <kbd>Win</kbd> press is left to Windows so it closes.
- **Speed.** It remembers where each screen's Start button is and clicks as soon as the auto-hidden
  taskbar starts sliding in: about 0.1–0.15 s. After windows open or close on that screen the button may
  have moved, so the next press takes the careful path once (about 0.3 s).
- **Alt+Tab.** If the Windhawk mod is enabled (`HKLM\SOFTWARE\Windhawk\Engine\Mods\alt-tab-per-monitor`),
  ActiveScreen leaves Alt+Tab completely to Windows. Otherwise it keeps the <kbd>Tab</kbd> press from
  Windows and shows its own switcher with DWM live previews, ordered by recent use.
- **Steps aside** when the window in front belongs to an app running as administrator, and for any
  shortcut it doesn't own.
- **Task view mod.** [`windhawk/task-view-on-cursor-monitor.wh.cpp`](windhawk/task-view-on-cursor-monitor.wh.cpp)
  hooks `TaskViewHost::Show` in `twinui.pcshell.dll` (inside `explorer.exe`) and hands it the cursor's
  monitor instead of the one Windows picked. Task view itself is untouched. With one monitor it passes
  the call straight through.
- **PowerToys.** With two screens, if FancyZones is on and PowerToys isn't running, ActiveScreen starts
  it and remembers that it did. With one screen it closes it again through PowerToys' own tray *Exit*
  command, but only if it started it.
- **Windhawk mods with one screen.** Windhawk keeps its mod list under `HKLM`, which ActiveScreen can't
  write. On a change to one screen it starts the `Windhawk mods off` task (`schtasks /run`), which sets
  `Disabled = 1` on the mods that are on and notes them, then closes Windhawk if no other mod is on.
  With two screens it starts `Windhawk mods on`, which turns back on only those and starts Windhawk again
  if it was the one that closed it. Windhawk watches that key and loads or unloads mods live.

---

## Build from source

No SDK needed. From the repo folder:

```cmd
build.cmd
```

This produces `dist\ActiveScreen.exe`. `setup.ps1` uses it automatically, and builds it if it's missing.
Releases are built by GitHub Actions (`.github/workflows/release.yml`) when a `v*` tag is pushed.

---

## Requirements and limitations

- Windows 11 with an extended display (tested on 26H2, two monitors, auto-hidden taskbar).
  Windows 10 may work but isn't tested.
- Only the plain <kbd>Win</kbd> key is redirected. <kbd>Ctrl</kbd>+<kbd>Esc</kbd>, <kbd>Win</kbd>+<kbd>S</kbd>
  and the Copilot key still open on the main screen.
- While an app running as administrator is in front, Windows' own Start and Alt+Tab are used.
- The Windhawk mod is a third-party project. It hooks Windows internals, so a big Windows update can
  break it until its author updates it. If that happens, disable the mod and ActiveScreen's own
  per-screen Alt+Tab takes over automatically.

## Credits

- [Windhawk](https://windhawk.net) by Ramen Software, the
  [Alt+Tab per monitor](https://windhawk.net/mods/alt-tab-per-monitor) mod by L3r0y, and the
  [Secondary Monitor Pin](https://windhawk.net/mods/secondary-monitor-pin) mod by tafadias.
- [Microsoft PowerToys](https://github.com/microsoft/PowerToys) FancyZones.

## License

MIT
