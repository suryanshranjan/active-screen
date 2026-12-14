# ActiveScreen

**Make the Windows key open Start on the monitor your cursor is on.**

With an extended display, Windows always opens the Start menu on the main screen, even when
you're working on the other one. ActiveScreen is a tiny tray app that fixes that, plus a
setup script that makes each monitor behave more like its own screen, closer to how a Mac
handles multiple displays.

| Without ActiveScreen | With ActiveScreen |
| --- | --- |
| Press <kbd>Win</kbd> on screen 2, Start opens on screen 1 | Press <kbd>Win</kbd> on screen 2, Start opens on screen 2 |

## Install

1. Download `ActiveScreen.zip` from the [latest release](https://github.com/suryanshranjan/active-screen/releases/latest) and unzip it.
2. Right-click `setup.ps1` → **Run with PowerShell**, or run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup.ps1
   ```

The script:

- shows a taskbar on every monitor, and each taskbar lists only the windows on its own monitor
- installs ActiveScreen to `%LOCALAPPDATA%\ActiveScreen` and starts it with Windows
- checks your PowerToys FancyZones settings (see below)

Explorer restarts once while the script runs, so the taskbar disappears for a second.

If you only want the app, run `ActiveScreen.exe` directly and tick **Start with Windows** in its tray menu.
The Start-on-other-screen feature needs a taskbar on that screen
(Settings → Personalization → Taskbar → Taskbar behaviors → *Show my taskbar on all displays*).

> The exe isn't code-signed, so Windows SmartScreen may warn you the first time.
> Choose **More info → Run anyway**, or build it yourself from source (below).

## The full "each screen is its own screen" setup

ActiveScreen covers the Start menu. These settings cover the rest:

| What you want | How |
| --- | --- |
| Start menu opens on the screen you're on | **ActiveScreen** |
| Each screen's taskbar shows only that screen's apps | `setup.ps1` does this for you |
| New apps open on the screen your cursor is on | [PowerToys](https://aka.ms/installpowertoys) → FancyZones → *Move newly created windows to the current active monitor* **on**, and *Move newly created windows to their last known zone* **off** |
| Windows go back to their screen when you re-plug a monitor | Settings → System → Display → Multiple displays → *Remember window locations based on monitor connection* |
| Move a window to the other screen | <kbd>Win</kbd> + <kbd>Shift</kbd> + <kbd>←</kbd>/<kbd>→</kbd> |
| New window of an app on this screen | <kbd>Shift</kbd> + click (or middle-click) its icon on this screen's taskbar |

What Windows can't do: virtual desktops (<kbd>Win</kbd>+<kbd>Tab</kbd>) always switch on all
screens together. Unlike macOS "Displays have separate Spaces", Windows has no per-monitor desktops.

## How it works

1. A low-level keyboard hook watches for a lone tap of <kbd>Win</kbd>. Combinations like
   <kbd>Win</kbd>+<kbd>E</kbd> or <kbd>Win</kbd>+<kbd>Shift</kbd>+<kbd>→</kbd> are never touched.
2. If the cursor is on the main screen, nothing changes.
3. If the cursor is on another screen, it sends an unused "mask" key before the <kbd>Win</kbd>
   release, which stops Windows opening Start on the main screen.
4. It then finds that screen's taskbar Start button with UI Automation and clicks it. If the
   taskbar is auto-hidden, it touches the screen edge first so the taskbar slides in. The cursor
   goes back to where it was.

Start opens about 0.3 seconds after the key press. That's the time it takes the taskbar to
respond to the click.

Tray menu: turn the feature on or off, toggle **Start with Windows**, open taskbar or display settings, and exit.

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
- Apps running as administrator don't pass key presses to a normal app, so while an elevated
  window has focus, <kbd>Win</kbd> behaves normally.

## License

MIT
