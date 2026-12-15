// ActiveScreen - make each monitor behave like its own screen on Windows.
//
//  * Win key opens Start on the monitor under the cursor.
//  * Alt+Tab only switches between windows on the monitor under the cursor.
//  * Optional, off by default: per-screen three-finger swipes (tray menu).
//
// Every feature switches itself off while only one monitor is connected, so a single
// screen behaves exactly like stock Windows.
//
// Builds with the C# compiler that ships with Windows (.NET Framework 4.x, C# 5). See build.cmd.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("ActiveScreen")]
[assembly: System.Reflection.AssemblyProduct("ActiveScreen")]
[assembly: System.Reflection.AssemblyVersion("1.14.0.0")]

namespace ActiveScreen
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "ActiveScreen.SingleInstance", out created))
            {
                if (!created) return;
                try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var app = new TrayApp())
                {
                    Application.Run();
                }
            }
        }
    }

    internal static class Settings
    {
        private const string Key = @"Software\ActiveScreen";

        public static bool Get(string name, bool fallback)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Key))
            {
                object v = k == null ? null : k.GetValue(name);
                return v is int ? (int)v != 0 : fallback;
            }
        }

        public static void Set(string name, bool value)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                k.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
            }
        }
    }

    // ------------------------------------------------------------------ tray app

    internal sealed class TrayApp : IDisposable
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "ActiveScreen";

        private readonly NotifyIcon _icon;
        private readonly InputHook _hook;
        private readonly StartLauncher _launcher;
        private readonly Switcher _switcher;
        private readonly Control _ui;

        public TrayApp()
        {
            _ui = new Control();
            _ui.CreateControl();
            IntPtr force = _ui.Handle; // make sure BeginInvoke has a window on this thread

            _launcher = new StartLauncher();
            _switcher = new Switcher();

            _hook = new InputHook();
            _hook.StartEnabled = Settings.Get("StartFollowsCursor", true);
            _hook.AltTabEnabled = Settings.Get("PerScreenAltTab", true);
            _hook.GestureEnabled = Settings.Get("SwipeShortcuts", false);
            _hook.ShouldOpenStartHere = ShouldOpenStartHere;
            _hook.WinTapped += delegate { _launcher.OpenStartOn(CursorMonitor()); };
            _hook.SwitchBegin += delegate(bool reverse) { _ui.BeginInvoke((Action)delegate { _switcher.Begin(reverse); }); };
            _hook.SwitchStep += delegate(int d) { _ui.BeginInvoke((Action)delegate { _switcher.Step(d); }); };
            _hook.SwitchCommit += delegate { _ui.BeginInvoke((Action)delegate { _switcher.Commit(); }); };
            _hook.SwitchCancel += delegate { _ui.BeginInvoke((Action)delegate { _switcher.Cancel(); }); };
            _hook.Gesture += delegate(int d) { _ui.BeginInvoke((Action)delegate { _switcher.GestureStep(d); }); };
            _switcher.EndedOutsideHook += delegate { _hook.ResetSwitching(); };

            var menu = new ContextMenuStrip();
            menu.Items.Add(Toggle("Win key opens Start on this screen", "StartFollowsCursor", _hook.StartEnabled,
                delegate(bool on) { _hook.StartEnabled = on; }));
            menu.Items.Add(Toggle("Alt+Tab shows only this screen's windows", "PerScreenAltTab", _hook.AltTabEnabled,
                delegate(bool on) { _hook.AltTabEnabled = on; }));
            menu.Items.Add(Toggle("Per-screen touchpad swipes (off = Windows' own swipes)", "SwipeShortcuts", _hook.GestureEnabled,
                delegate(bool on) { _hook.GestureEnabled = on; Swipes.Apply(on && Monitors.Multi()); }));
            menu.Items.Add(new ToolStripSeparator());
            var autostart = new ToolStripMenuItem("Start with Windows");
            autostart.Checked = IsAutostart();
            autostart.Click += delegate { SetAutostart(!IsAutostart()); autostart.Checked = IsAutostart(); };
            menu.Items.Add(autostart);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Touchpad settings...", null, delegate { OpenUri("ms-settings:devices-touchpad"); }));
            menu.Items.Add(new ToolStripMenuItem("Taskbar settings...", null, delegate { OpenUri("ms-settings:taskbar"); }));
            menu.Items.Add(new ToolStripMenuItem("Display settings...", null, delegate { OpenUri("ms-settings:display"); }));
            menu.Items.Add(new ToolStripMenuItem("Project page", null, delegate { OpenUri("https://github.com/suryanshranjan/active-screen"); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Exit", null, delegate { Application.Exit(); }));

            _icon = new NotifyIcon();
            _icon.Icon = MakeIcon();
            _icon.Text = "ActiveScreen";
            _icon.ContextMenuStrip = menu;
            _icon.Visible = true;

            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
            SystemEvents.SessionEnding += OnSessionEnding;
            Swipes.Apply(_hook.GestureEnabled && Monitors.Multi());
            _hook.Wanted = Monitors.Multi();
            _hook.Start();
            _icon.Visible = _hook.Wanted;
            Log.Write(_hook.Wanted ? "started: two or more screens, active" : "started: one screen, inactive");
            Windhawk.ApplyScreens(_hook.Wanted);
            PowerToys.ApplyScreens(_hook.Wanted);
        }

        // One screen: no hooks, no tray icon, nothing of ActiveScreen's left in the way.
        // A second screen: everything comes back.
        private void ApplyScreens()
        {
            bool multi = Monitors.Multi();
            _hook.SetWanted(multi);
            _switcher.SetActive(multi);
            _icon.Visible = multi;
            Swipes.Apply(_hook.GestureEnabled && multi);
            Log.Write(multi ? "two or more screens: active" : "one screen: inactive, Windows untouched");
            Windhawk.ApplyScreens(multi);
            PowerToys.ApplyScreens(multi);
        }

        private static ToolStripMenuItem Toggle(string text, string setting, bool initial, Action<bool> apply)
        {
            var item = new ToolStripMenuItem(text);
            item.Checked = initial;
            item.Click += delegate
            {
                item.Checked = !item.Checked;
                Settings.Set(setting, item.Checked);
                apply(item.Checked);
            };
            return item;
        }

        private System.Windows.Forms.Timer _displayTimer;

        // A monitor was plugged in or out. Windows sends several of these; act once things settle.
        private void OnDisplaysChanged(object sender, EventArgs e)
        {
            if (_displayTimer == null)
            {
                _displayTimer = new System.Windows.Forms.Timer();
                _displayTimer.Interval = 700;
                _displayTimer.Tick += delegate
                {
                    _displayTimer.Stop();
                    ApplyScreens();
                };
            }
            _displayTimer.Stop();
            _displayTimer.Start();
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            Swipes.Apply(false); // Windows' own swipes until ActiveScreen runs again
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect)
                _hook.Reinstall();
        }

        internal static IntPtr CursorMonitor()
        {
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            return Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST);
        }

        // Runs inside the keyboard hook, so it must be quick.
        private static bool ShouldOpenStartHere()
        {
            IntPtr monitor = CursorMonitor();
            IntPtr primary = Native.MonitorFromPoint(new Native.POINT(), Native.MONITOR_DEFAULTTOPRIMARY);
            if (monitor == primary) return false; // Windows already opens Start there
            if (StartOrSearchOpen()) return false; // let Windows' own Win press close it
            return StartLauncher.FindSecondaryTaskbar(monitor) != IntPtr.Zero;
        }

        // True while Start (or the search pane) is open and in front.
        private static bool StartOrSearchOpen()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            string path = Native.ProcessPath(pid) ?? "";
            string name = System.IO.Path.GetFileName(path).ToLowerInvariant();
            return name == "startmenuexperiencehost.exe" || name == "searchhost.exe" || name == "searchapp.exe"
                || name == "shellexperiencehost.exe";
        }

        private static bool IsAutostart()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                return key != null && key.GetValue(AppName) != null;
            }
        }

        private static void SetAutostart(bool on)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) key.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                else key.DeleteValue(AppName, false);
            }
        }

        private static void OpenUri(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
        }

        private static Icon MakeIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            using (var pen = new Pen(Color.White, 2.5f))
            using (var fill = new SolidBrush(Color.FromArgb(0, 120, 215)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                g.DrawRectangle(pen, 2, 6, 13, 10);
                g.FillRectangle(fill, 17, 6, 13, 10);
                g.DrawRectangle(pen, 17, 6, 13, 10);
                g.DrawLine(pen, 8, 20, 8, 24);
                g.DrawLine(pen, 23, 20, 23, 24);
                g.DrawLine(pen, 4, 25, 12, 25);
                g.DrawLine(pen, 19, 25, 27, 25);
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        public void Dispose()
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
            SystemEvents.SessionEnding -= OnSessionEnding;
            Swipes.Apply(false); // leave Windows' own swipes behind
            _hook.Dispose();
            _launcher.Dispose();
            _switcher.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
            _ui.Dispose();
        }
    }

    // ------------------------------------------------------------------ keyboard hook

    // Low-level keyboard hook on its own thread, so nothing the UI does can delay typing.
    // The callback only reads and updates state and posts events; it never does slow work.
    internal sealed class InputHook : IDisposable
    {
        internal static readonly IntPtr Marker = new IntPtr(0x41435453); // tags our own injected input
        private const int VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;
        private const int VK_ESCAPE = 0x1B, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28;
        private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;
        private const int VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4, VK_RMENU = 0xA5;
        private const ushort VK_MASK = 0xE8; // unassigned: makes the shell treat Win/Alt as "used in a combo"
        private const uint LLKHF_ALTDOWN = 0x20;
        private const int WM_APP_REINSTALL = 0x8001;

        public volatile bool StartEnabled = true;
        public volatile bool AltTabEnabled = true;
        public volatile bool GestureEnabled = true;
        public Func<bool> ShouldOpenStartHere;
        public event Action WinTapped;
        public event Action<bool> SwitchBegin;
        public event Action<int> SwitchStep;
        public event Action SwitchCommit;
        public event Action SwitchCancel;
        public event Action<int> Gesture;

        private readonly Native.LowLevelKeyboardProc _proc;
        private readonly HashSet<uint> _swallowed = new HashSet<uint>();
        private readonly Dictionary<uint, bool> _elevatedCache = new Dictionary<uint, bool>();
        private Thread _thread;
        private uint _threadId;
        private IntPtr _handle;
        private bool _winHeld, _winCombo, _maskWinUp, _maskAltUp;
        private volatile bool _switching;
        private int _cacheClearedAt;

        public InputHook() { _proc = HookProc; }

        public void Start()
        {
            var ready = new ManualResetEvent(false);
            _thread = new Thread(delegate()
            {
                _threadId = Native.GetCurrentThreadId();
                Install();
                Native.MSG peek;
                Native.PeekMessage(out peek, IntPtr.Zero, 0, 0, 0); // create the message queue
                Native.SetTimer(IntPtr.Zero, IntPtr.Zero, 10 * 60 * 1000, IntPtr.Zero);
                ready.Set();
                Native.MSG msg;
                while (Native.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    // Windows silently drops a hook that ever times out; re-arm it now and then.
                    if (msg.message == Native.WM_TIMER || msg.message == WM_APP_REINSTALL) { Install(); continue; }
                    Native.TranslateMessage(ref msg);
                    Native.DispatchMessage(ref msg);
                }
                if (_handle != IntPtr.Zero) Native.UnhookWindowsHookEx(_handle);
            });
            _thread.IsBackground = true;
            _thread.Name = "InputHook";
            _thread.Priority = ThreadPriority.AboveNormal;
            _thread.Start();
            ready.WaitOne();
        }

        public void Reinstall()
        {
            if (_threadId != 0) Native.PostThreadMessage(_threadId, WM_APP_REINSTALL, IntPtr.Zero, IntPtr.Zero);
        }

        // The switcher ended on its own (mouse click, or Alt released while we weren't told).
        public void ResetSwitching() { _switching = false; }

        // False with a single screen: then there is no keyboard hook at all and Windows works untouched.
        public volatile bool Wanted = true;

        public void SetWanted(bool on)
        {
            Wanted = on;
            if (!on) { _winHeld = false; _switching = false; }
            Reinstall();
        }

        private void Install()
        {
            IntPtr old = _handle;
            _handle = Wanted ? Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0) : IntPtr.Zero;
            if (old != IntPtr.Zero) Native.UnhookWindowsHookEx(old);
        }

        private IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code < 0) return Native.CallNextHookEx(_handle, code, wParam, lParam);
            var k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
            if (k.dwExtraInfo == Marker) return Native.CallNextHookEx(_handle, code, wParam, lParam);

            int msg = wParam.ToInt32();
            bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
            bool handled;
            try { handled = down ? OnDown(k) : OnUp(k); }
            catch { handled = false; }
            return handled ? new IntPtr(1) : Native.CallNextHookEx(_handle, code, wParam, lParam);
        }

        private bool OnDown(Native.KBDLLHOOKSTRUCT k)
        {
            uint vk = k.vkCode;
            if (vk == VK_LWIN || vk == VK_RWIN)
            {
                if (!_winHeld) { _winHeld = true; _winCombo = false; _maskWinUp = false; }
                return false;
            }
            if (IsModifier(vk)) return false;
            if (_winHeld) _winCombo = true;

            // The Alt flag is not set when Ctrl is also held, so check the key state too.
            bool alt = (k.flags & LLKHF_ALTDOWN) != 0 || KeyDown(VK_MENU);
            bool ctrl = KeyDown(VK_CONTROL);
            bool shift = KeyDown(VK_SHIFT);

            // Touchpad swipe shortcut: Win+Ctrl+Alt+Left/Right. Ours alone, so it also works on one screen.
            if ((vk == VK_LEFT || vk == VK_RIGHT) && _winHeld && ctrl && alt && GestureEnabled && !ForegroundElevated())
            {
                _maskWinUp = true; _maskAltUp = true;
                Fire(Gesture, vk == VK_RIGHT ? 1 : -1);
                return Swallow(vk);
            }

            if (_switching)
            {
                if (vk == VK_TAB) { Fire(SwitchStep, shift ? -1 : 1); return Swallow(vk); }
                if (vk == VK_ESCAPE) { _switching = false; FireAction(SwitchCancel); return Swallow(vk); }
                if (vk == VK_RETURN) { _switching = false; FireAction(SwitchCommit); return Swallow(vk); }
                if (vk == VK_LEFT || vk == VK_UP) { Fire(SwitchStep, -1); return Swallow(vk); }
                if (vk == VK_RIGHT || vk == VK_DOWN) { Fire(SwitchStep, 1); return Swallow(vk); }
                return Swallow(vk); // like Windows' Alt+Tab, other keys do nothing while it is open
            }

            if (vk == VK_TAB && alt && !ctrl && !_winHeld && AltTabEnabled && MultiMonitor() && !Windhawk.AltTabModOn() && !ForegroundElevated())
            {
                _switching = true;
                _maskAltUp = true;
                Fire(SwitchBegin, shift);
                return Swallow(vk);
            }
            return false;
        }

        private bool OnUp(Native.KBDLLHOOKSTRUCT k)
        {
            uint vk = k.vkCode;
            if (_swallowed.Remove(vk)) return true; // its key-down never reached anyone

            if (vk == VK_LWIN || vk == VK_RWIN)
            {
                if (!_winHeld) return false;
                _winHeld = false;
                if (_maskWinUp) { _maskWinUp = false; SendMaskedUp(vk); return true; }
                if (!_winCombo && StartEnabled && MultiMonitor() && !ForegroundElevated() && SafeShouldOpenStartHere())
                {
                    SendMaskedUp(vk); // stop Start opening on the primary screen
                    FireAction(WinTapped);
                    return true;
                }
                return false;
            }

            if (vk == VK_LMENU || vk == VK_RMENU || vk == VK_MENU)
            {
                if (KeyDown(VK_LMENU) && KeyDown(VK_RMENU)) return false; // other Alt still held
                bool wasSwitching = _switching;
                _switching = false;
                bool masked = _maskAltUp;
                _maskAltUp = false;
                if (masked) SendMaskedUp(vk); // no stray menu-bar activation; release Alt before switching
                if (wasSwitching) FireAction(SwitchCommit);
                if (masked) return true;
            }
            return false;
        }

        private bool Swallow(uint vk) { _swallowed.Add(vk); return true; }

        private static bool IsModifier(uint vk)
        {
            return vk == VK_SHIFT || vk == VK_CONTROL || vk == VK_MENU || vk == VK_LSHIFT || vk == VK_RSHIFT
                || vk == VK_LCONTROL || vk == VK_RCONTROL || vk == VK_LMENU || vk == VK_RMENU;
        }

        private static bool KeyDown(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }

        private static bool MultiMonitor() { return Monitors.Multi(); }

        private bool SafeShouldOpenStartHere()
        {
            try { return ShouldOpenStartHere != null && ShouldOpenStartHere(); } catch { return false; }
        }

        // Windows blocks injected input into apps running as administrator, so a masked key-up
        // could never arrive there and the key would look stuck. Step aside for those apps.
        private bool ForegroundElevated()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            if (pid == 0) return false;
            if (Environment.TickCount - _cacheClearedAt > 60000) { _elevatedCache.Clear(); _cacheClearedAt = Environment.TickCount; }
            bool elevated;
            if (_elevatedCache.TryGetValue(pid, out elevated)) return elevated;
            elevated = Native.IsProcessElevated(pid);
            _elevatedCache[pid] = elevated;
            return elevated;
        }

        private static void SendMaskedUp(uint vk)
        {
            var inputs = new Native.INPUT[3];
            inputs[0] = Native.Key(VK_MASK, 0, Marker);
            inputs[1] = Native.Key(VK_MASK, Native.KEYEVENTF_KEYUP, Marker);
            inputs[2] = Native.Key((ushort)vk, Native.KEYEVENTF_KEYUP, Marker);
            Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        private static void Fire<T>(Action<T> handler, T arg) { if (handler != null) handler(arg); }
        private static void FireAction(Action handler) { if (handler != null) handler(); }

        public void Dispose()
        {
            if (_threadId != 0) Native.PostThreadMessage(_threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
    }

    // ------------------------------------------------------------------ per-screen switcher

    // Three-finger swipe left/right: Windows' own "Switch apps" (with its animation) on a single
    // screen; Win+Ctrl+Alt+Left/Right (per-screen switching) while more than one screen is connected.
    // Uses the same values Windows Settings writes. A swipe that someone set to anything else is never touched.
    // The Windhawk mod "Alt+Tab per monitor" makes Windows' own switcher (Alt+Tab and the
    // three-finger swipe) open on the cursor's screen with only that screen's windows.
    // When it is installed and on, ActiveScreen leaves Alt+Tab to it.
    //
    // With one screen, ActiveScreen also switches its Windhawk mods off (alt-tab-per-monitor,
    // secondary-monitor-pin), and closes Windhawk itself if no other mod is on. Both come back
    // when a second screen is plugged in. Windhawk's mod list
    // is admin-only, so this goes through two scheduled tasks that windhawk-tasks.ps1 creates
    // (setup.ps1 runs it). Without those tasks the mods are simply left as they are.
    internal static class Windhawk
    {
        private const string ModsKey = @"SOFTWARE\Windhawk\Engine\Mods\";
        private const string ModKey = ModsKey + "alt-tab-per-monitor";
        private const string MarkKey = @"SOFTWARE\ActiveScreen\WindhawkOff";
        private static readonly string[] OurMods = { "alt-tab-per-monitor", "task-view-on-cursor-monitor", "local@task-view-on-cursor-monitor", "secondary-monitor-pin" };

        public static void ApplyScreens(bool multi)
        {
            try
            {
                bool windhawkRunning = Process.GetProcessesByName("windhawk").Length > 0;
                if (multi && (MarkedOff().Length > 0 || StoppedByUs() || (ManualByUs() && !windhawkRunning)))
                    RunTask("Windhawk mods on");
                else if (!multi && (OurMods.Any(ModOn) || windhawkRunning))
                    RunTask("Windhawk mods off");
            }
            catch (Exception e) { Log.Write("Windhawk: " + e.Message); }
            _checked = Environment.TickCount - 60000;
        }

        // The "off" task closed Windhawk itself (it does that only when no other mod is on).
        private static bool StoppedByUs()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\ActiveScreen"))
            {
                object v = k == null ? null : k.GetValue("WindhawkStopped");
                return v is int && (int)v != 0;
            }
        }

        // The "off" task set Windhawk's service to Manual so it doesn't start with Windows on one
        // screen. With two screens (also right after sign-in) the "on" task starts it.
        private static bool ManualByUs()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\ActiveScreen"))
            {
                object v = k == null ? null : k.GetValue("WindhawkManual");
                return v is int && (int)v != 0;
            }
        }

        private static string[] MarkedOff()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(MarkKey))
                return k == null ? new string[0] : k.GetValueNames();
        }

        private static bool ModOn(string id)
        {
            using (var k = Registry.LocalMachine.OpenSubKey(ModsKey + id))
            {
                object d = k == null ? null : k.GetValue("Disabled");
                return k != null && !(d is int && (int)d != 0);
            }
        }

        private static void RunTask(string name)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var psi = new ProcessStartInfo("schtasks.exe", "/run /tn \"\\ActiveScreen\\" + name + "\"");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    using (var p = Process.Start(psi))
                    {
                        p.StandardOutput.ReadToEnd();
                        p.StandardError.ReadToEnd();
                        p.WaitForExit(10000);
                        Log.Write(p.ExitCode == 0 ? "Windhawk: ran \"" + name + "\""
                            : "Windhawk: \"" + name + "\" task missing (run setup.ps1 to add it)");
                    }
                }
                catch (Exception e) { Log.Write("Windhawk: " + e.Message); }
            });
        }
        private static int _checked = Environment.TickCount - 60000;
        private static bool _on;

        public static bool AltTabModOn()
        {
            if (unchecked(Environment.TickCount - _checked) < 5000) return _on;
            _checked = Environment.TickCount;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(ModKey))
                {
                    object d = k == null ? null : k.GetValue("Disabled");
                    // Turned off by us for one screen counts as on: the "on" task is bringing it back.
                    _on = k != null && (!(d is int && (int)d != 0) || MarkedOff().Contains("alt-tab-per-monitor"));
                }
            }
            catch { _on = false; }
            return _on;
        }
    }

    // PowerToys FancyZones can open new windows on the monitor in use. That only matters with two
    // screens, so ActiveScreen starts PowerToys when a second screen is connected (if it isn't
    // already running) and closes it again with one screen, but only if ActiveScreen started it.
    // A PowerToys you started yourself, or one set to run at startup, is never closed.
    internal static class PowerToys
    {
        private const string StartedFlag = "PowerToysStartedByUs";
        private const int ID_CLOSE_MENU_COMMAND = 40001; // PowerToys runner tray menu "Exit"
        private const int WM_COMMAND = 0x0111;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private static string ExePath()
        {
            string[] candidates =
            {
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"PowerToys\PowerToys.exe"),
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerToys\PowerToys.exe"),
            };
            return candidates.FirstOrDefault(System.IO.File.Exists);
        }

        private static bool Running() { return Process.GetProcessesByName("PowerToys").Length > 0; }

        // Only worth it when FancyZones is on in PowerToys.
        private static bool FancyZonesOn()
        {
            try
            {
                string file = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\PowerToys\settings.json");
                if (!System.IO.File.Exists(file)) return false;
                string json = System.IO.File.ReadAllText(file);
                return System.Text.RegularExpressions.Regex.IsMatch(json, "\"FancyZones\"\\s*:\\s*true");
            }
            catch { return false; }
        }

        public static void ApplyScreens(bool multi)
        {
            try
            {
                if (multi)
                {
                    string exe = ExePath();
                    if (exe == null || Running() || !FancyZonesOn()) return;
                    var psi = new ProcessStartInfo(exe);
                    psi.UseShellExecute = true;
                    psi.WorkingDirectory = System.IO.Path.GetDirectoryName(exe);
                    Process.Start(psi);
                    Settings.Set(StartedFlag, true);
                    Log.Write("PowerToys: started (two screens)");
                }
                else if (Settings.Get(StartedFlag, false))
                {
                    Settings.Set(StartedFlag, false);
                    IntPtr tray = FindWindow("PToyTrayIconWindow", "PToyTrayIconWindow");
                    if (tray != IntPtr.Zero)
                    {
                        PostMessage(tray, WM_COMMAND, (IntPtr)ID_CLOSE_MENU_COMMAND, IntPtr.Zero);
                        Log.Write("PowerToys: closed (one screen)");
                    }
                }
            }
            catch (Exception e) { Log.Write("PowerToys: " + e.Message); }
        }
    }

    internal static class Swipes
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad";
        private const int SwitchApps = 1, CustomShortcut = 65535;
        private const int LeftKeys = (0x25 << 16) | 0x15, RightKeys = (0x27 << 16) | 0x15; // Ctrl+Win+Alt+arrow

        public static void Apply(bool perScreen)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Key, true))
                {
                    if (k == null) return; // no precision touchpad
                    bool changed = Set(k, "ThreeFingerLeft", "ThreeFingerLeftKeyParams", LeftKeys, perScreen);
                    changed |= Set(k, "ThreeFingerRight", "ThreeFingerRightKeyParams", RightKeys, perScreen);
                    if (changed && perScreen)
                    {
                        if (k.GetValue("ThreeFingerUp") == null) k.SetValue("ThreeFingerUp", 2, RegistryValueKind.DWord);
                        if (k.GetValue("ThreeFingerDown") == null) k.SetValue("ThreeFingerDown", 3, RegistryValueKind.DWord);
                        k.SetValue("ThreeFingerSlideEnabled", CustomShortcut, RegistryValueKind.DWord);
                    }
                    if (!perScreen) changed |= RestorePreset(k);
                    if (changed)
                    {
                        IntPtr r;
                        Native.SendMessageTimeoutString(new IntPtr(0xffff), 0x1A, IntPtr.Zero, "PrecisionTouchPad", 2, 500, out r);
                    }
                }
            }
            catch { }
        }

        private static bool Set(RegistryKey k, string action, string keysName, int keys, bool perScreen)
        {
            object a = k.GetValue(action);
            object p = k.GetValue(keysName);
            bool isNative = a == null || (a is int && (int)a == SwitchApps);
            bool isOurs = a is int && (int)a == CustomShortcut && p is int && (int)p == keys;
            if (!isNative && !isOurs) return false; // the user's own choice: leave it
            if (perScreen && isNative)
            {
                k.SetValue(keysName, keys, RegistryValueKind.DWord);
                k.SetValue(action, CustomShortcut, RegistryValueKind.DWord);
                return true;
            }
            if (!perScreen && isOurs)
            {
                k.SetValue(action, SwitchApps, RegistryValueKind.DWord);
                return true;
            }
            return false;
        }

        // Earlier versions left three-finger swipes on the "Custom" preset after switching back,
        // with values that equal Windows' "Switch apps and show desktop". Put the preset itself back.
        private static bool RestorePreset(RegistryKey k)
        {
            if (Int(k, "ThreeFingerSlideEnabled") != CustomShortcut) return false;
            if (Int(k, "ThreeFingerLeft") != SwitchApps || Int(k, "ThreeFingerRight") != SwitchApps) return false;
            if (Int(k, "ThreeFingerUp") != 2 || Int(k, "ThreeFingerDown") != 3) return false;
            if (Int(k, "ThreeFingerLeftKeyParams") != LeftKeys || Int(k, "ThreeFingerRightKeyParams") != RightKeys) return false; // not left by us
            k.SetValue("ThreeFingerSlideEnabled", 1, RegistryValueKind.DWord);
            k.DeleteValue("ThreeFingerLeftKeyParams", false);
            k.DeleteValue("ThreeFingerRightKeyParams", false);
            return true;
        }

        private static int Int(RegistryKey k, string name)
        {
            object v = k.GetValue(name);
            return v is int ? (int)v : -1;
        }
    }

    // A short log of what happened on each Win press, for diagnosing problems.
    // %LOCALAPPDATA%\ActiveScreen\activescreen.log, kept under 64 KB.
    internal static class Log
    {
        private static readonly object Gate = new object();
        public static void Write(string line)
        {
            try
            {
                lock (Gate)
                {
                    string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ActiveScreen");
                    System.IO.Directory.CreateDirectory(dir);
                    string file = System.IO.Path.Combine(dir, "activescreen.log");
                    var fi = new System.IO.FileInfo(file);
                    if (fi.Exists && fi.Length > 64 * 1024)
                    {
                        string[] all = System.IO.File.ReadAllLines(file);
                        System.IO.File.WriteAllLines(file, all.Skip(all.Length / 2).ToArray());
                    }
                    System.IO.File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + line + Environment.NewLine);
                }
            }
            catch { }
        }
    }

    internal static class Monitors
    {
        // Built with /define:TESTSINGLE, the app behaves as if one monitor were connected (for testing).
        public static bool Multi()
        {
#if TESTSINGLE
            return false;
#else
            return Native.GetSystemMetrics(Native.SM_CMONITORS) > 1;
#endif
        }
    }

    internal sealed class WindowItem
    {
        public IntPtr Handle;
        public string Title;
        public Bitmap Icon;
    }

    internal sealed class Switcher : IDisposable
    {
        private readonly SwitcherForm _form = new SwitcherForm();
        private readonly WindowTracker _tracker = new WindowTracker();
        private readonly IconCache _icons = new IconCache();
        private readonly System.Windows.Forms.Timer _showTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _altWatch = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _gestureHide = new System.Windows.Forms.Timer();

        private List<WindowItem> _items;
        private IntPtr _monitor;
        private int _selected;
        private bool _active;
        private bool _gestureMode;
        private int _gestureLast;

        public event Action EndedOutsideHook;

        public Switcher()
        {
            _showTimer.Interval = 110; // a quick Alt+Tab switches without flashing the panel
            _showTimer.Tick += delegate { _showTimer.Stop(); if (_active) Show(); };
            _altWatch.Interval = 60;
            _altWatch.Tick += delegate
            {
                // Safety net: if Alt is up but we never heard about it, finish anyway.
                if (_active && (Native.GetAsyncKeyState(0x12) & 0x8000) == 0) { Commit(); Ended(); }
            };
            _gestureHide.Interval = 800;
            _gestureHide.Tick += delegate { _gestureHide.Stop(); _gestureMode = false; _form.FadeOut(); };
            _form.ItemClicked += delegate(int i)
            {
                if (!_active && !_gestureMode) return;
                _selected = i;
                if (_active) { Commit(); Ended(); }
                else { SwitchTo(_items[i].Handle); _form.Hide(); }
            };
        }

        public void Begin(bool reverse)
        {
            _gestureMode = false;
            _gestureHide.Stop();
            _form.Hide();
            _monitor = TrayApp.CursorMonitor();
            _items = BuildList(_monitor, true);
            IntPtr fg = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
            bool fgFirst = _items.Count > 0 && _items[0].Handle == fg;
            if (_items.Count == 0) _selected = -1;
            else if (reverse) _selected = _items.Count - 1;
            else _selected = fgFirst && _items.Count > 1 ? 1 : 0;
            _active = true;
            _showTimer.Stop(); _showTimer.Start();
            _altWatch.Start();
        }

        public void Step(int d)
        {
            if (!_active || _items == null || _items.Count == 0) return;
            _selected = ((_selected + d) % _items.Count + _items.Count) % _items.Count;
            if (_form.Visible) _form.SetSelected(_selected);
        }

        public void Commit()
        {
            if (!_active) return;
            Stop();
            if (_selected >= 0 && _selected < _items.Count) SwitchTo(_items[_selected].Handle);
        }

        private void SwitchTo(IntPtr h)
        {
            Activate(h);
            _tracker.Touch(h);
        }

        public void Cancel()
        {
            if (!_active) return;
            Stop();
        }

        // One step per swipe: switch straight away, and show this screen's switcher with the
        // highlight sliding to the new window. It fades out once you stop swiping.
        // With a single monitor the swipe is handed to Windows' own app switching instead.
        public void GestureStep(int d)
        {
            if (_active) return;
            if (!Monitors.Multi()) { NativeSwitchWhenReleased(); return; }
            bool fresh = !_gestureMode || Environment.TickCount - _gestureLast > 1500;
            _gestureLast = Environment.TickCount;
            if (fresh)
            {
                _gestureMode = true;
                _monitor = TrayApp.CursorMonitor();
                _items = BuildList(_monitor, false);
                IntPtr fg = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
                _selected = _items.Count > 0 && _items[0].Handle == fg ? 0 : -1;
            }
            if (_items.Count == 0) return;
            if (_selected < 0) _selected = d > 0 ? 0 : _items.Count - 1;
            else _selected = ((_selected + d) % _items.Count + _items.Count) % _items.Count;
            SwitchTo(_items[_selected].Handle); // the window switches first; the panel follows
            if (fresh) foreach (var it in _items) if (it.Icon == null) it.Icon = _icons.Get(it.Handle);
            _form.ShowOn(_monitor, _items, _selected);
            RestartGestureHide();
        }

        // Windows' own quick Alt+Tab, sent once the swipe's Win/Ctrl/Alt keys are released
        // (sending it while Ctrl is still down would open the sticky Alt+Tab view instead).
        private void NativeSwitchWhenReleased()
        {
            var sw = Stopwatch.StartNew();
            var t = new System.Windows.Forms.Timer();
            t.Interval = 10;
            t.Tick += delegate
            {
                bool held = KeyHeld(0x5B) || KeyHeld(0x5C) || KeyHeld(0x11) || KeyHeld(0x12);
                if (held && sw.ElapsedMilliseconds < 1000) return;
                t.Stop();
                t.Dispose();
                if (held) return;
                var inputs = new Native.INPUT[4];
                inputs[0] = Native.Key(0xA4, 0, InputHook.Marker);
                inputs[1] = Native.Key(0x09, 0, InputHook.Marker);
                inputs[2] = Native.Key(0x09, Native.KEYEVENTF_KEYUP, InputHook.Marker);
                inputs[3] = Native.Key(0xA4, Native.KEYEVENTF_KEYUP, InputHook.Marker);
                Native.SendInput(4, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
            };
            t.Start();
        }

        private static bool KeyHeld(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }

        private void RestartGestureHide() { _gestureHide.Stop(); _gestureHide.Start(); }

        private void Show() { _form.ShowOn(_monitor, _items, _selected); }

        private void Stop()
        {
            _active = false;
            _showTimer.Stop();
            _altWatch.Stop();
            _form.Hide();
        }

        private void Ended() { if (EndedOutsideHook != null) EndedOutsideHook(); }

        private List<WindowItem> BuildList(IntPtr monitor, bool icons)
        {
            var result = new List<WindowItem>();
            foreach (IntPtr h in _tracker.OrderedWindows())
            {
                if (Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST) != monitor) continue;
                var item = new WindowItem();
                item.Handle = h;
                item.Title = Native.GetTitle(h);
                if (icons) item.Icon = _icons.Get(h);
                result.Add(item);
            }
            return result;
        }

        internal static void Activate(IntPtr h)
        {
            if (!Native.IsWindow(h)) return;
            // An input event from this process lets Windows hand it the right to switch windows.
            var inputs = new Native.INPUT[2];
            inputs[0] = Native.Key(0xE8, 0, InputHook.Marker);
            inputs[1] = Native.Key(0xE8, Native.KEYEVENTF_KEYUP, InputHook.Marker);
            Native.SendInput(2, inputs, Marshal.SizeOf(typeof(Native.INPUT)));

            if (Native.IsIconic(h)) Native.ShowWindow(h, Native.SW_RESTORE);
            Native.SetForegroundWindow(h);
            if (Native.GetForegroundWindow() == h) return;

            uint dummy;
            uint fgThread = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out dummy);
            uint me = Native.GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != me && Native.AttachThreadInput(me, fgThread, true);
            Native.BringWindowToTop(h);
            Native.SetForegroundWindow(h);
            if (attached) Native.AttachThreadInput(me, fgThread, false);
        }

        public void SetActive(bool on)
        {
            if (!on) { Cancel(); _gestureMode = false; _form.Hide(); }
            _tracker.SetActive(on);
        }

        public void Dispose()
        {
            _tracker.Dispose();
            _form.Dispose();
        }
    }

    // Keeps a most-recently-used order of top-level windows, like Windows' own Alt+Tab.
    internal sealed class WindowTracker : IDisposable
    {
        private readonly Dictionary<IntPtr, long> _lastActive = new Dictionary<IntPtr, long>();
        private readonly Native.WinEventProc _proc;
        private IntPtr _hook;
        private long _counter;

        public WindowTracker()
        {
            // Seed with the current z-order so the order is right from the first Alt+Tab.
            var z = EnumCandidates();
            for (int i = z.Count - 1; i >= 0; i--) _lastActive[z[i]] = ++_counter;
            _proc = OnForeground;
            SetActive(Monitors.Multi());
        }

        // Watches window activations only while more than one screen is connected.
        public void SetActive(bool on)
        {
            if (on && _hook == IntPtr.Zero)
            {
                _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero,
                    _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
            }
            else if (!on && _hook != IntPtr.Zero)
            {
                Native.UnhookWinEvent(_hook);
                _hook = IntPtr.Zero;
            }
        }

        public void Touch(IntPtr h)
        {
            if (h != IntPtr.Zero) _lastActive[h] = ++_counter;
        }

        private void OnForeground(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            if (h == IntPtr.Zero) return;
            IntPtr root = Native.GetAncestor(h, Native.GA_ROOT);
            _lastActive[root == IntPtr.Zero ? h : root] = ++_counter;
            if (_lastActive.Count > 2000) Prune();
        }

        private void Prune()
        {
            var dead = new List<IntPtr>();
            foreach (var kv in _lastActive) if (!Native.IsWindow(kv.Key)) dead.Add(kv.Key);
            foreach (var h in dead) _lastActive.Remove(h);
        }

        public List<IntPtr> OrderedWindows()
        {
            List<IntPtr> z = EnumCandidates();
            var zIndex = new Dictionary<IntPtr, int>();
            for (int i = 0; i < z.Count; i++) zIndex[z[i]] = i;
            // The window in front is always first, whatever our history says.
            IntPtr fg = Native.GetAncestor(Native.GetForegroundWindow(), Native.GA_ROOT);
            if (zIndex.ContainsKey(fg)) Touch(fg);
            z.Sort(delegate(IntPtr a, IntPtr b)
            {
                long ta, tb;
                bool ka = _lastActive.TryGetValue(a, out ta), kb = _lastActive.TryGetValue(b, out tb);
                if (ka && kb) return tb.CompareTo(ta);
                if (ka != kb) return ka ? -1 : 1;
                return zIndex[a].CompareTo(zIndex[b]);
            });
            return z;
        }

        // Windows that Alt+Tab would show: visible, not cloaked, titled, unowned app windows.
        internal static List<IntPtr> EnumCandidates()
        {
            var list = new List<IntPtr>();
            uint myPid = (uint)Process.GetCurrentProcess().Id;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h)) return true;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                bool appWindow = (ex & Native.WS_EX_APPWINDOW) != 0;
                if (!appWindow && (ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0) return true;
                if (!appWindow && Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return true;
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return true;
                if (Native.GetWindowTextLength(h) == 0) return true;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == myPid) return true;
                string cls = Native.GetClass(h);
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") return true;
                if (!Native.IsIconic(h))
                {
                    Native.RECT r;
                    Native.GetWindowRect(h, out r);
                    if (r.Right - r.Left <= 1 || r.Bottom - r.Top <= 1) return true;
                }
                list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public void Dispose() { SetActive(false); }
    }

    // Large, sharp app icons from the executable, falling back to the window's own icon.
    internal sealed class IconCache
    {
        private readonly Dictionary<string, Bitmap> _byPath = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        private static Bitmap _generic;

        public Bitmap Get(IntPtr h)
        {
            string path = ExePathFor(h);
            if (path != null)
            {
                Bitmap b;
                if (_byPath.TryGetValue(path, out b)) return b;
                b = FromShell(path) ?? FromWindow(h);
                if (b != null) { _byPath[path] = b; return b; }
            }
            return FromWindow(h) ?? Generic();
        }

        internal static string ExePathFor(IntPtr h)
        {
            // Store apps live in ApplicationFrameHost; the real app owns the inner CoreWindow.
            if (Native.GetClass(h) == "ApplicationFrameWindow")
            {
                IntPtr inner = Native.FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
                if (inner != IntPtr.Zero) h = inner;
            }
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            return Native.ProcessPath(pid);
        }

        private static Bitmap FromShell(string path)
        {
            var info = new Native.SHFILEINFO();
            if (Native.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), Native.SHGFI_SYSICONINDEX) == IntPtr.Zero)
                return null;
            Bitmap jumbo = FromImageList(Native.SHIL_JUMBO, info.iIcon);
            // Apps without a 256px icon come back as a small icon in a corner; use the 48px list then.
            if (jumbo != null && !OnlyTopLeftUsed(jumbo)) return Shrink(jumbo, 128);
            if (jumbo != null) jumbo.Dispose();
            return FromImageList(Native.SHIL_EXTRALARGE, info.iIcon);
        }

        private static Bitmap FromImageList(int list, int index)
        {
            try
            {
                Guid iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
                Native.IImageList il;
                if (Native.SHGetImageList(list, ref iid, out il) != 0 || il == null) return null;
                IntPtr hicon = IntPtr.Zero;
                il.GetIcon(index, 1, ref hicon);
                if (hicon == IntPtr.Zero) return null;
                Bitmap b = BitmapFromIcon(hicon);
                Native.DestroyIcon(hicon);
                return b;
            }
            catch { return null; }
        }

        private static Bitmap FromWindow(IntPtr h)
        {
            IntPtr hicon;
            Native.SendMessageTimeout(h, Native.WM_GETICON, new IntPtr(1), IntPtr.Zero, Native.SMTO_ABORTIFHUNG, 40, out hicon);
            if (hicon == IntPtr.Zero) Native.SendMessageTimeout(h, Native.WM_GETICON, new IntPtr(2), IntPtr.Zero, Native.SMTO_ABORTIFHUNG, 40, out hicon);
            if (hicon == IntPtr.Zero) hicon = Native.GetClassLongPtr(h, Native.GCLP_HICON);
            if (hicon == IntPtr.Zero) return null;
            try { return BitmapFromIcon(hicon); } catch { return null; }
        }

        private static Bitmap BitmapFromIcon(IntPtr hicon)
        {
            using (Icon i = Icon.FromHandle(hicon)) return i.ToBitmap();
        }

        private static bool OnlyTopLeftUsed(Bitmap b)
        {
            if (b.Width < 96) return false;
            for (int y = 0; y < b.Height; y += 4)
                for (int x = 0; x < b.Width; x += 4)
                    if ((x >= 56 || y >= 56) && b.GetPixel(x, y).A > 16) return false;
            return true;
        }

        private static Bitmap Shrink(Bitmap src, int size)
        {
            var dst = new Bitmap(size, size);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, 0, 0, size, size);
            }
            src.Dispose();
            return dst;
        }

        private static Bitmap Generic()
        {
            if (_generic == null) _generic = SystemIcons.Application.ToBitmap();
            return _generic;
        }
    }

    // The switcher, laid out like Windows 11's own Alt+Tab: live window previews (the same DWM
    // thumbnails Windows uses) with each app's icon and title, a highlight that slides to the
    // chosen window, and a short fade in and out.
    internal sealed class SwitcherForm : Form
    {
        private List<WindowItem> _items = new List<WindowItem>();
        private readonly List<Rectangle> _tiles = new List<Rectangle>();
        private readonly List<Rectangle> _previews = new List<Rectangle>();
        private readonly List<IntPtr> _thumbs = new List<IntPtr>();
        private IntPtr _monitor;
        private int _selected = -1, _hover = -1;
        private float _scale = 1f;
        private Font _font;

        private RectangleF _hl, _hlFrom, _hlTo;
        private readonly Stopwatch _hlClock = new Stopwatch();
        private readonly System.Windows.Forms.Timer _anim = new System.Windows.Forms.Timer();
        private readonly Stopwatch _fadeClock = new Stopwatch();
        private int _fade; // 1 = fading in, -1 = fading out, 0 = steady
        private const int SlideMs = 140, FadeInMs = 90, FadeOutMs = 160;

        public event Action<int> ItemClicked;

        public SwitcherForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.FromArgb(32, 32, 32);
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            _anim.Interval = 10;
            _anim.Tick += OnAnimate;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x02E0) { m.Result = IntPtr.Zero; return; } // WM_DPICHANGED: we size ourselves
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; } // WM_MOUSEACTIVATE: MA_NOACTIVATE
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2; // DWMWCP_ROUND
            Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
            int dark = 1;
            Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        }

        public bool Showing(IntPtr monitor, List<WindowItem> items)
        {
            return Visible && _fade >= 0 && monitor == _monitor && items == _items;
        }

        public void ShowOn(IntPtr monitor, List<WindowItem> items, int selected)
        {
            if (Showing(monitor, items)) { SetSelected(selected); return; }
            bool wasVisible = Visible;
            ReleaseThumbs();
            _items = items;
            _monitor = monitor;
            _selected = selected;
            _hover = -1;
            if (!IsHandleCreated) CreateHandle();

            uint dpiX, dpiY;
            _scale = Native.GetDpiForMonitor(monitor, 0, out dpiX, out dpiY) == 0 ? dpiX / 96f : 1f;
            if (_font != null) _font.Dispose();
            _font = new Font("Segoe UI", 12f * _scale, GraphicsUnit.Pixel);

            var mi = new Native.MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
            Native.GetMonitorInfo(monitor, ref mi);
            Rectangle work = Rectangle.FromLTRB(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom);

            int outer = S(14), gap = S(4), pad = S(8), header = S(28), thumbH = S(150);
            int minW = S(120), maxW = S(300);
            int maxRow = (int)(work.Width * 0.9) - 2 * outer;

            // Preview sizes keep each window's shape, at one height per row like Windows does.
            var widths = new List<int>();
            for (int i = 0; i < items.Count; i++)
            {
                IntPtr thumb = IntPtr.Zero;
                int w = (int)(thumbH * 1.6f);
                if (!Native.IsIconic(items[i].Handle) &&
                    Native.DwmRegisterThumbnail(Handle, items[i].Handle, out thumb) == 0 && thumb != IntPtr.Zero)
                {
                    Native.SIZE src;
                    if (Native.DwmQueryThumbnailSourceSize(thumb, out src) == 0 && src.cy > 0)
                        w = (int)(thumbH * (float)src.cx / src.cy);
                }
                else thumb = IntPtr.Zero;
                _thumbs.Add(thumb);
                widths.Add(Math.Max(minW, Math.Min(maxW, w)));
            }

            // Wrap into rows, each row centered.
            var rows = new List<List<int>>();
            var row = new List<int>();
            int rowW = 0;
            for (int i = 0; i < items.Count; i++)
            {
                int tw = widths[i] + 2 * pad;
                if (row.Count > 0 && rowW + gap + tw > maxRow) { rows.Add(row); row = new List<int>(); rowW = 0; }
                rowW += (row.Count > 0 ? gap : 0) + tw;
                row.Add(i);
            }
            if (row.Count > 0) rows.Add(row);

            int tileH = pad + header + thumbH + pad;
            int formW = S(320), formH;
            foreach (var r in rows)
            {
                int w = 0;
                foreach (int i in r) w += widths[i] + 2 * pad;
                w += gap * (r.Count - 1);
                formW = Math.Max(formW, w + 2 * outer);
            }
            formH = rows.Count == 0 ? S(80) : 2 * outer + rows.Count * tileH + (rows.Count - 1) * gap;

            _tiles.Clear();
            _previews.Clear();
            for (int ri = 0; ri < rows.Count; ri++)
            {
                int w = 0;
                foreach (int i in rows[ri]) w += widths[i] + 2 * pad;
                w += gap * (rows[ri].Count - 1);
                int x = (formW - w) / 2, y = outer + ri * (tileH + gap);
                foreach (int i in rows[ri])
                {
                    int tw = widths[i] + 2 * pad;
                    _tiles.Add(new Rectangle(x, y, tw, tileH));
                    _previews.Add(new Rectangle(x + pad, y + pad + header, widths[i], thumbH));
                    x += tw + gap;
                }
            }

            for (int i = 0; i < _thumbs.Count; i++)
            {
                if (_thumbs[i] == IntPtr.Zero) continue;
                var props = new Native.DWM_THUMBNAIL_PROPERTIES();
                props.dwFlags = 0x1 | 0x4 | 0x8 | 0x10; // destination, opacity, visible, whole window
                Rectangle p = FitPreview(i);
                props.rcDestination = new Native.RECT { Left = p.Left, Top = p.Top, Right = p.Right, Bottom = p.Bottom };
                props.opacity = 255;
                props.fVisible = 1;
                props.fSourceClientAreaOnly = 0;
                Native.DwmUpdateThumbnailProperties(_thumbs[i], ref props);
            }

            Rectangle b = new Rectangle(work.Left + (work.Width - formW) / 2, work.Top + (work.Height - formH) / 2, formW, formH);
            _hl = _hlTo = _hlFrom = HighlightFor(_selected);
            if (!wasVisible)
            {
                Opacity = 0;
                Bounds = b;
                Show();
            }
            Native.SetWindowPos(Handle, new IntPtr(-1), b.X, b.Y, b.Width, b.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            if (!wasVisible || _fade < 0) { _fade = 1; _fadeClock.Restart(); _anim.Start(); }
            Invalidate();
        }

        // The preview keeps the window's shape inside its slot.
        private Rectangle FitPreview(int i)
        {
            Rectangle slot = _previews[i];
            Native.SIZE src;
            if (_thumbs[i] == IntPtr.Zero || Native.DwmQueryThumbnailSourceSize(_thumbs[i], out src) != 0 || src.cx <= 0 || src.cy <= 0)
                return slot;
            float k = Math.Min((float)slot.Width / src.cx, (float)slot.Height / src.cy);
            int w = (int)(src.cx * k), h = (int)(src.cy * k);
            return new Rectangle(slot.X + (slot.Width - w) / 2, slot.Y + (slot.Height - h) / 2, w, h);
        }

        public void SetSelected(int i)
        {
            if (i == _selected) return;
            _selected = i;
            _hlFrom = _hl;
            _hlTo = HighlightFor(i);
            _hlClock.Restart();
            _anim.Start();
        }

        public void FadeOut()
        {
            if (!Visible || _fade < 0) return;
            _fade = -1;
            _fadeClock.Restart();
            _anim.Start();
        }

        public new void Hide()
        {
            _fade = 0;
            _anim.Stop();
            base.Hide();
            ReleaseThumbs();
        }

        private RectangleF HighlightFor(int i)
        {
            if (i < 0 || i >= _tiles.Count) return RectangleF.Empty;
            return _tiles[i];
        }

        private void OnAnimate(object sender, EventArgs e)
        {
            bool busy = false;
            if (_hlClock.IsRunning)
            {
                float t = Math.Min(1f, _hlClock.ElapsedMilliseconds / (float)SlideMs);
                float k = 1f - (1f - t) * (1f - t) * (1f - t); // ease out
                _hl = new RectangleF(
                    _hlFrom.X + (_hlTo.X - _hlFrom.X) * k, _hlFrom.Y + (_hlTo.Y - _hlFrom.Y) * k,
                    _hlFrom.Width + (_hlTo.Width - _hlFrom.Width) * k, _hlFrom.Height + (_hlTo.Height - _hlFrom.Height) * k);
                if (_hlFrom.IsEmpty) _hl = _hlTo;
                if (t >= 1f) _hlClock.Reset(); else busy = true;
                Invalidate();
            }
            if (_fade != 0)
            {
                int ms = _fade > 0 ? FadeInMs : FadeOutMs;
                double t = Math.Min(1.0, _fadeClock.ElapsedMilliseconds / (double)ms);
                Opacity = _fade > 0 ? t : 1.0 - t;
                if (t >= 1.0)
                {
                    if (_fade < 0) { Hide(); return; }
                    _fade = 0;
                }
                else busy = true;
            }
            if (!busy) _anim.Stop();
        }

        private void ReleaseThumbs()
        {
            foreach (IntPtr t in _thumbs) if (t != IntPtr.Zero) Native.DwmUnregisterThumbnail(t);
            _thumbs.Clear();
        }

        private int S(int v) { return (int)Math.Round(v * _scale); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (_items.Count == 0)
            {
                TextRenderer.DrawText(g, "No windows on this screen", _font, ClientRectangle, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            if (_hover >= 0 && _hover < _tiles.Count && _hover != _selected)
                using (var path = Rounded(_tiles[_hover], S(8)))
                using (var br = new SolidBrush(Color.FromArgb(46, 46, 46)))
                    g.FillPath(br, path);
            if (!_hl.IsEmpty)
            {
                Rectangle hl = Rectangle.Round(_hl);
                using (var path = Rounded(hl, S(8)))
                using (var br = new SolidBrush(Color.FromArgb(52, 52, 52)))
                using (var pen = new Pen(Color.FromArgb(235, 235, 235), Math.Max(2f, 2.5f * _scale)))
                {
                    g.FillPath(br, path);
                    g.DrawPath(pen, path);
                }
            }
            int pad = S(8), header = S(28), icon = S(16);
            for (int i = 0; i < _items.Count && i < _tiles.Count; i++)
            {
                Rectangle t = _tiles[i];
                if (_items[i].Icon != null)
                    g.DrawImage(_items[i].Icon, t.X + pad, t.Y + pad + (header - icon) / 2 - S(2), icon, icon);
                Rectangle tr = new Rectangle(t.X + pad + icon + S(8), t.Y + pad, t.Width - 2 * pad - icon - S(8), header - S(4));
                TextRenderer.DrawText(g, _items[i].Title, _font, tr, Color.White,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                if (_thumbs.Count > i && _thumbs[i] == IntPtr.Zero)
                {
                    // Minimized: Windows shows the app's icon in place of a preview.
                    Rectangle p = _previews[i];
                    using (var br = new SolidBrush(Color.FromArgb(44, 44, 44)))
                    using (var path = Rounded(p, S(4)))
                        g.FillPath(br, path);
                    int big = S(48);
                    if (_items[i].Icon != null)
                        g.DrawImage(_items[i].Icon, p.X + (p.Width - big) / 2, p.Y + (p.Height - big) / 2, big, big);
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != _hover) { _hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hover != -1) { _hover = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h >= 0 && ItemClicked != null) ItemClicked(h);
        }

        private int HitTest(Point p)
        {
            for (int i = 0; i < _tiles.Count; i++) if (_tiles[i].Contains(p)) return i;
            return -1;
        }

        protected override void Dispose(bool disposing)
        {
            ReleaseThumbs();
            base.Dispose(disposing);
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = Math.Max(1, radius * 2);
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // ------------------------------------------------------------------ Start on a monitor

    // Opens Start on a monitor by clicking that monitor's own taskbar Start button.
    // Runs on its own MTA thread: UI Automation must not run inside the keyboard hook.
    internal sealed class StartLauncher : IDisposable
    {
        private readonly Thread _thread;
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private volatile bool _stop;
        private IntPtr _pendingMonitor;
        private readonly object _lock = new object();
        private static readonly PropertyCondition StartButton =
            new PropertyCondition(AutomationElement.AutomationIdProperty, "StartButton");

        public StartLauncher()
        {
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "StartLauncher";
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        public void OpenStartOn(IntPtr monitor)
        {
            lock (_lock) { _pendingMonitor = monitor; }
            _signal.Set();
        }

        private void Loop()
        {
            // Warm up UI Automation and window enumeration so the first Win press is as quick as the rest.
            try
            {
                IntPtr h = IntPtr.Zero;
                while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                    AutomationElement.FromHandle(h).FindFirst(TreeScope.Descendants, StartButton);
                foreach (IntPtr w in WindowTracker.EnumCandidates()) IconCache.ExePathFor(w);
            }
            catch { }

            while (true)
            {
                _signal.WaitOne();
                if (_stop) return;
                IntPtr monitor;
                lock (_lock) { monitor = _pendingMonitor; _pendingMonitor = IntPtr.Zero; }
                if (monitor == IntPtr.Zero) continue;
                try { Open(monitor); }
                catch (Exception ex) { Debug.WriteLine("ActiveScreen: " + ex); }
            }
        }

        public static IntPtr FindSecondaryTaskbar(IntPtr monitor)
        {
            IntPtr h = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                if (Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST) == monitor) return h;
            }
            return IntPtr.Zero;
        }

        // Where the Start button sat last time, and what the taskbar held then.
        private sealed class KnownSpot { public int X; public string Layout; }
        private readonly Dictionary<IntPtr, KnownSpot> _known = new Dictionary<IntPtr, KnownSpot>();

        private void Open(IntPtr monitor)
        {
            var total = Stopwatch.StartNew();
            IntPtr tray = FindSecondaryTaskbar(monitor);
            if (tray == IntPtr.Zero) { Log.Write("no taskbar on that screen: normal Start"); SendPlainWinTap(); return; }

            var mi = new Native.MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
            Native.GetMonitorInfo(monitor, ref mi);
            Native.RECT t;
            Native.GetWindowRect(tray, out t);
            Native.POINT original;
            Native.GetCursorPos(out original);
            AutomationElement root = AutomationElement.FromHandle(tray);

            bool bottomDocked = t.Right - t.Left >= t.Bottom - t.Top && t.Top > (mi.rcMonitor.Top + mi.rcMonitor.Bottom) / 2;
            bool hidden = t.Bottom > mi.rcMonitor.Bottom;
            string layout = bottomDocked ? Layout(monitor, mi, t) : null;

            KnownSpot spot;
            string how;
            if (hidden && bottomDocked && _known.TryGetValue(monitor, out spot) && spot.Layout == layout)
            {
                // Fast path, about 0.1 s: click the remembered spot as soon as the taskbar starts sliding in,
                // instead of waiting about 0.3 s for it to finish.
                QuickOpen(tray, mi, spot.X, original);
                how = "fast";
            }
            else
            {
                int x = CarefulOpen(tray, root, monitor, original);
                if (x < 0) { Log.Write("Start button never appeared: normal Start (" + total.ElapsedMilliseconds + " ms)"); SendPlainWinTap(); return; }
                if (bottomDocked) Remember(monitor, x, layout);
                how = "careful";
            }

            // Did Start open? A mouse or touchpad moving at the wrong moment can stop the taskbar
            // sliding in, so check and try once more instead of making you press again.
            string result = Opened(tray, root, mi, monitor, layout);
            if (result == "open") { Log.Write("Start opened (" + how + ", " + total.ElapsedMilliseconds + " ms)"); return; }
            Log.Write("Start did not open (" + how + ": " + result + "), retrying");
            _known.Remove(monitor);
            Native.GetCursorPos(out original);
            int x2 = CarefulOpen(tray, root, monitor, original);
            if (x2 >= 0 && bottomDocked) Remember(monitor, x2, layout);
            Log.Write("retry " + (x2 >= 0 ? Opened(tray, root, mi, monitor, layout) : "failed") + " (" + total.ElapsedMilliseconds + " ms)");
        }

        // Reveal the taskbar (holding the cursor on the edge so a moving mouse cannot cancel it),
        // then click the real Start button. Returns the button's x, or -1.
        private static int CarefulOpen(IntPtr tray, AutomationElement root, IntPtr monitor, Native.POINT original)
        {
            AutomationElement button = root.FindFirst(TreeScope.Descendants, StartButton);
            if (button == null)
            {
                Native.POINT edge = RevealPoint(tray, monitor);
                var sw = Stopwatch.StartNew();
                while (button == null && sw.ElapsedMilliseconds < 700)
                {
                    Native.SetCursorPos(edge.X, edge.Y);
                    Thread.Sleep(10);
                    button = root.FindFirst(TreeScope.Descendants, StartButton);
                }
            }
            if (button == null) { Native.SetCursorPos(original.X, original.Y); return -1; }
            return ClickCenter(button, original);
        }

        private static void QuickOpen(IntPtr tray, Native.MONITORINFO mi, int x, Native.POINT original)
        {
            int bottom = mi.rcMonitor.Bottom;
            var sw = Stopwatch.StartNew();
            Native.RECT r;
            while (sw.ElapsedMilliseconds < 700)
            {
                Native.SetCursorPos(x, bottom - 1); // hold it on the edge
                Native.GetWindowRect(tray, out r);
                if (r.Top <= bottom - 8) break; // a sliver is visible: the button is under the cursor
                Thread.Sleep(0);
            }
            Native.SetCursorPos(x, bottom - 3);
            Click();
            Thread.Sleep(10);
            Native.SetCursorPos(original.X, original.Y);
        }

        // While Start is open the taskbar stays up and hides its Start button from UI Automation.
        // Taskbar back down, or the button visible and off, means Start did not open.
        private string Opened(IntPtr tray, AutomationElement root, Native.MONITORINFO mi, IntPtr monitor, string layout)
        {
            var sw = Stopwatch.StartNew();
            string last = "unknown";
            while (sw.ElapsedMilliseconds < 450)
            {
                Thread.Sleep(30);
                Native.RECT r;
                Native.GetWindowRect(tray, out r);
                if (r.Bottom > mi.rcMonitor.Bottom) { last = "taskbar slid back"; continue; }
                AutomationElement b = root.FindFirst(TreeScope.Descendants, StartButton);
                if (b == null) return "open";
                if (IsOn(b)) return "open";
                last = "button off";
            }
            return last;
        }

        private void Remember(IntPtr monitor, int x, string layout)
        {
            var spot = new KnownSpot();
            spot.X = x;
            spot.Layout = layout;
            _known[monitor] = spot;
        }

        private static bool IsOn(AutomationElement button)
        {
            try
            {
                var tp = (TogglePattern)button.GetCurrentPattern(TogglePattern.Pattern);
                return tp.Current.ToggleState == ToggleState.On;
            }
            catch { return false; }
        }

        // Everything that moves a centered Start button: screen, scale, taskbar size, and which
        // windows (so which taskbar buttons) are on that screen.
        private static string Layout(IntPtr monitor, Native.MONITORINFO mi, Native.RECT tray)
        {
            uint dpiX, dpiY;
            Native.GetDpiForMonitor(monitor, 0, out dpiX, out dpiY);
            var parts = new List<string>();
            bool labels = TaskbarShowsLabels();
            foreach (IntPtr h in WindowTracker.EnumCandidates())
            {
                if (Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST) != monitor) continue;
                string p = IconCache.ExePathFor(h) ?? "?";
                parts.Add(labels ? p + "|" + Native.GetTitle(h) : p);
            }
            parts.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            sb.Append(dpiX).Append(';').Append(mi.rcMonitor.Left).Append(',').Append(mi.rcMonitor.Right).Append(';')
              .Append(tray.Right - tray.Left).Append('x').Append(tray.Bottom - tray.Top).Append(';')
              .Append(Native.TaskbarSetting("TaskbarAl")).Append(';');
            foreach (string s in parts) sb.Append(s).Append('\n');
            return sb.ToString();
        }

        // When buttons show labels, window titles change their width.
        private static bool TaskbarShowsLabels()
        {
            return Native.TaskbarSetting("MMTaskbarGlomLevel") > 0;
        }

        private static int ClickCenter(AutomationElement button, Native.POINT restore)
        {
            System.Windows.Rect r = button.Current.BoundingRectangle;
            int x = (int)(r.X + r.Width / 2);
            Native.SetCursorPos(x, (int)(r.Y + r.Height / 2));
            Click();
            Thread.Sleep(10);
            Native.SetCursorPos(restore.X, restore.Y);
            return x;
        }

        private static void Click()
        {
            var inputs = new Native.INPUT[2];
            inputs[0].type = Native.INPUT_MOUSE;
            inputs[0].u.mi.dwFlags = Native.MOUSEEVENTF_LEFTDOWN;
            inputs[0].u.mi.dwExtraInfo = InputHook.Marker;
            inputs[1] = inputs[0];
            inputs[1].u.mi.dwFlags = Native.MOUSEEVENTF_LEFTUP;
            Native.SendInput(2, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        private static Native.POINT RevealPoint(IntPtr tray, IntPtr monitor)
        {
            var mi = new Native.MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
            Native.GetMonitorInfo(monitor, ref mi);
            Native.RECT m = mi.rcMonitor;
            Native.RECT t;
            Native.GetWindowRect(tray, out t);
            int cx = (m.Left + m.Right) / 2, cy = (m.Top + m.Bottom) / 2;
            int tcx = (t.Left + t.Right) / 2, tcy = (t.Top + t.Bottom) / 2;
            var p = new Native.POINT();
            if (t.Right - t.Left >= t.Bottom - t.Top) { p.X = cx; p.Y = tcy < cy ? m.Top : m.Bottom - 1; }
            else { p.X = tcx < cx ? m.Left : m.Right - 1; p.Y = cy; }
            return p;
        }

        private static void SendPlainWinTap()
        {
            var inputs = new Native.INPUT[2];
            inputs[0] = Native.Key(0x5B, 0, InputHook.Marker);
            inputs[1] = Native.Key(0x5B, Native.KEYEVENTF_KEYUP, InputHook.Marker);
            Native.SendInput(2, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        public void Dispose()
        {
            _stop = true;
            _signal.Set();
        }
    }

    // ------------------------------------------------------------------ Win32

    internal static class Native
    {
        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        public const int WM_TIMER = 0x113, WM_QUIT = 0x12, WM_GETICON = 0x7F;
        public const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_KEYUP = 0x2;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x2, MOUSEEVENTF_LEFTUP = 0x4;
        public const uint MONITOR_DEFAULTTOPRIMARY = 1, MONITOR_DEFAULTTONEAREST = 2;
        public const int SM_CMONITORS = 80;
        public const int GWL_EXSTYLE = -20, GCLP_HICON = -14;
        public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 0x8;
        public const uint GW_OWNER = 4, GA_ROOT = 2;
        public const int DWMWA_CLOAKED = 14;
        public const int SW_RESTORE = 9;
        public const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        public const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
        public const uint SMTO_ABORTIFHUNG = 2;
        public const uint SHGFI_SYSICONINDEX = 0x4000;
        public const int SHIL_EXTRALARGE = 2, SHIL_JUMBO = 4;

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        public delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MSG { public IntPtr hwnd; public int message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion u; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEINFO
        {
            public IntPtr hIcon; public int iIcon; public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IImageList
        {
            [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
            [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, ref int pi);
            [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
            [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
            [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
            [PreserveSig] int Draw(IntPtr pimldp);
            [PreserveSig] int Remove(int i);
            [PreserveSig] int GetIcon(int i, int flags, ref IntPtr picon);
        }

        public static INPUT Key(ushort vk, uint flags, IntPtr extra)
        {
            var i = new INPUT();
            i.type = INPUT_KEYBOARD;
            i.u.ki.wVk = vk;
            i.u.ki.dwFlags = flags;
            i.u.ki.dwExtraInfo = extra;
            return i;
        }

        public static string GetTitle(IntPtr h)
        {
            var sb = new StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string GetClass(IntPtr h)
        {
            var sb = new StringBuilder(256);
            GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string ProcessPath(uint pid)
        {
            IntPtr p = OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(p, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(p); }
        }

        // True when the process runs elevated (or we cannot tell, which means it is protected).
        public static bool IsProcessElevated(uint pid)
        {
            IntPtr p = OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return true;
            try
            {
                IntPtr token;
                if (!OpenProcessToken(p, 0x8, out token)) return true;
                try
                {
                    int elevation, len;
                    if (!GetTokenInformation(token, 20, out elevation, 4, out len)) return true;
                    return elevation != 0;
                }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(p); }
        }

        public static int TaskbarSetting(string name)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
            {
                object v = k == null ? null : k.GetValue(name);
                return v is int ? (int)v : 0;
            }
        }

        public static IntPtr GetClassLongPtr(IntPtr h, int index)
        {
            return IntPtr.Size == 8 ? GetClassLongPtr64(h, index) : new IntPtr(GetClassLong32(h, index));
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern int GetMessage(out MSG msg, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] public static extern bool PeekMessage(out MSG msg, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] public static extern bool TranslateMessage(ref MSG msg);
        [DllImport("user32.dll")] public static extern IntPtr DispatchMessage(ref MSG msg);
        [DllImport("user32.dll")] public static extern bool PostThreadMessage(uint thread, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr fn);
        [DllImport("user32.dll")] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc fn, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc fn, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeoutString(IntPtr h, int msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassLongPtr64(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "GetClassLongW")] private static extern uint GetClassLong32(IntPtr h, int index);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)]
        public struct DWM_THUMBNAIL_PROPERTIES
        {
            public uint dwFlags; public RECT rcDestination; public RECT rcSource;
            public byte opacity; public int fVisible; public int fSourceClientAreaOnly;
        }
        [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi.dll")] public static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
        [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder sb, ref int size);
        [DllImport("advapi32.dll")] public static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
        [DllImport("advapi32.dll")] public static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int retLen);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("shell32.dll", EntryPoint = "#727")]
        public static extern int SHGetImageList(int list, ref Guid iid, out IImageList ppv);
    }
}
