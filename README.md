# ActiveScreen

**Make each monitor on Windows behave like its own screen, the way a Mac does.**

With an extended display, Windows treats your monitors as one big desk. The Start menu
always opens on the main screen, and Alt+Tab and touchpad swipes cycle through every window
on every screen. ActiveScreen is a tiny tray app that changes that:

| | Without ActiveScreen | With ActiveScreen |
| --- | --- | --- |
| <kbd>Win</kbd> | Start opens on the main screen | Start opens on the screen your cursor is on |
| <kbd>Alt</kbd>+<kbd>Tab</kbd> | Windows from all screens | Only windows on the screen your cursor is on |
| Touchpad gestures | Windows' own | Windows' own, unchanged (per-screen swipes are an opt-in, see below) |

**With only one monitor connected, Windows behaves exactly as normal**: Start, Alt+Tab and
swipes all use Windows' own behavior and screens. Unplug your second screen and nothing changes; plug it back in and
ActiveScreen picks up again.

## Install

1. Download `ActiveScreen.zip` from the [latest release](https://github.com/suryanshranjan/active-screen/releases/latest) and unzip it.
2. Right-click `setup.ps1` â†’ **Run with PowerShell**, or run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup.ps1
   ```

The script:

- shows a taskbar on every monitor, and each taskbar lists only the windows on its own monitor
- installs ActiveScreen to `%LOCALAPPDATA%\ActiveScreen` and starts it with Windows
- checks your PowerToys FancyZones settings (see below)

Explorer restarts once while the script runs, so the taskbar disappears for a second.

> The exe isn't code-signed, so Windows SmartScreen may warn you the first time.
> Choose **More info â†’ Run anyway**, or build it yourself from source (below).

## Touchpad swipes (optional, off by default)

By default ActiveScreen never touches your touchpad: three-finger swipes stay Windows' own,
with its animation, on one screen and on several.

If you want swipe left/right to cycle only through the current screen's windows while more than one
screen is connected, turn on **Per-screen touchpad swipes** in the tray menu. ActiveScreen then sets
three-finger swipe left/right to the custom shortcut <kbd>Win</kbd>+<kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>←</kbd>/<kbd>→</kbd>
while several screens are connected, and back to Windows' *Switch apps* with one screen, when you turn
it off, when ActiveScreen exits, and when you sign out.

You can also press <kbd>Win</kbd>+<kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>â†</kbd>/<kbd>â†’</kbd> yourself.
This shortcut is ActiveScreen's own, so it also works with a single screen.

## Alt+Tab per screen

- <kbd>Alt</kbd>+<kbd>Tab</kbd>: windows on the screen your cursor is on, most recent first, shown with
  live previews, icons and titles laid out like Windows 11's own Alt+Tab.
  A quick tap jumps to the previous window on that screen without showing the panel.
- Hold <kbd>Alt</kbd> and press <kbd>Tab</kbd> or <kbd>Shift</kbd>+<kbd>Tab</kbd>, or use the
  arrow keys, to move through the list. Release <kbd>Alt</kbd> or press <kbd>Enter</kbd> to switch,
  or press <kbd>Esc</kbd> to cancel. You can also click an icon.
- Need every window from every screen? <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>Tab</kbd> and
  <kbd>Win</kbd>+<kbd>Tab</kbd> still open Windows' own views.

## The rest of the "each screen is its own screen" setup

| What you want | How |
| --- | --- |
| Each screen's taskbar shows only that screen's apps | `setup.ps1` does this for you |
| Taskbar only appears on the screen you're using, like the Mac Dock | Turn on *Automatically hide the taskbar* (Settings â†’ Personalization â†’ Taskbar â†’ Taskbar behaviors). Each screen's taskbar then slides up only when you push the cursor to the bottom of that screen |
| New apps open on the screen your cursor is on | [PowerToys](https://aka.ms/installpowertoys) â†’ FancyZones â†’ *Move newly created windows to the current active monitor* **on**, and *Move newly created windows to their last known zone* **off** |
| Windows go back to their screen when you re-plug a monitor | Settings â†’ System â†’ Display â†’ Multiple displays â†’ *Remember window locations based on monitor connection* |
| Move a window to the other screen | <kbd>Win</kbd> + <kbd>Shift</kbd> + <kbd>â†</kbd>/<kbd>â†’</kbd> |

What Windows can't do: virtual desktops (<kbd>Win</kbd>+<kbd>Tab</kbd>) always switch on all
screens together. Unlike macOS "Displays have separate Spaces", Windows has no per-monitor desktops.

## How it works

- A low-level keyboard hook runs on its own high-priority thread and only flips a few flags,
  so typing is never slowed down. Everything else happens off that thread.
- **Start:** when <kbd>Win</kbd> is tapped on its own with the cursor on a non-main screen,
  an unused "mask" key is sent before the <kbd>Win</kbd> release, so Windows doesn't open Start
  on the main screen. ActiveScreen then clicks the Start button on that screen's own taskbar,
  found with UI Automation. If the taskbar is auto-hidden, it touches the screen edge first so
  it slides in, then puts the cursor back. Key combinations like <kbd>Win</kbd>+<kbd>E</kbd>
  are never touched.
- **Alt+Tab:** the <kbd>Tab</kbd> press is kept from Windows and a lightweight panel lists the
  windows on that screen. The order comes from window-activation tracking, the same way Windows
  orders its own list. The panel only appears if you hold <kbd>Alt</kbd> for more than 0.1
  seconds, so a quick switch never flashes it.
- **Steps aside automatically:** with one monitor; when the window in front belongs to an app
  running as administrator (Windows blocks other apps' input to those, so a key could get stuck);
  and for any shortcut it doesn't own.
- It re-arms its keyboard hook every 10 minutes and after unlocking the PC, because Windows
  silently drops hooks after some system stalls.

## Speed

- Alt+Tab and swipes: instant.
- Start on the second screen with an auto-hidden taskbar: about 0.12 s (measured).
  ActiveScreen remembers where that screen's Start button is and clicks it as soon as the
  taskbar starts to slide in, instead of waiting for the slide to finish. About 0.09 s of that is
  Windows' own pause before the taskbar starts to move. Right after windows open or close on that
  screen, the button may have moved, so the next press takes the careful path once (about 0.3 s).
  It then checks the button really opened and corrects itself if not.

## Windows' own switcher on every screen (optional)

Windows always shows its own Alt+Tab and three-finger *Switch apps* view on the main screen. The
[Windhawk](https://windhawk.net) mod [Alt+Tab per monitor](https://windhawk.net/mods/alt-tab-per-monitor)
moves that same switcher, with its look and animation, to the screen your cursor is on and shows only
that screen's windows. When that mod is installed and on, ActiveScreen notices and leaves Alt+Tab to it;
Start on the current screen keeps working.

## One screen: ActiveScreen switches itself off

When only one screen is connected, ActiveScreen removes its keyboard and window hooks and hides its tray
icon, so Windows works exactly as it does without it. Plug a second screen in and everything comes back
within a second.

## If something doesn't work

Each Win press on a non-main screen writes one line to `%LOCALAPPDATA%\ActiveScreen\activescreen.log`
(kept under 64 KB): which path it took, how long it took, and whether Start opened. If a press ever needs
repeating, that file shows why.

## Tray menu

Each feature can be turned on or off from the tray icon. You'll also find **Start with
Windows** and shortcuts to the touchpad, taskbar and display settings there.

## Uninstall

```powershell
powershell -ExecutionPolicy Bypass -File .\setup.ps1 -Uninstall
```

## Build from source

No SDK needed. Windows includes the C# compiler from .NET Framework 4.x:

```cmd
build.cmd
```

This produces `dist\ActiveScreen.exe`. The whole app is one file: [`src/ActiveScreen.cs`](src/ActiveScreen.cs).

## Requirements and limitations

- Windows 11 (tested on 26H2). Windows 10 may work but hasn't been tested.
- Only the plain <kbd>Win</kbd> key is redirected. <kbd>Ctrl</kbd>+<kbd>Esc</kbd>, <kbd>Win</kbd>+<kbd>S</kbd> and
  the Copilot key still open on the main screen.
- While an app running as administrator is in front, Windows' own Start and Alt+Tab are used.
- Store apps whose window has no icon of its own show a plain app icon in the panel.

## License

MIT
