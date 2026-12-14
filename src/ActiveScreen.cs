// ActiveScreen - make the Windows key open Start on the monitor your cursor is on.
// Builds with the C# compiler that ships with Windows (.NET Framework 4.x, C# 5). See build.cmd.

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("ActiveScreen")]
[assembly: System.Reflection.AssemblyProduct("ActiveScreen")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace ActiveScreen
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool created;
            using (var mutex = new Mutex(true, "ActiveScreen.SingleInstance", out created))
            {
                if (!created) return;

                // Per-monitor DPI awareness so every coordinate we read is a real pixel.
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

    internal sealed class TrayApp : IDisposable
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "ActiveScreen";

        private readonly NotifyIcon _icon;
        private readonly KeyboardHook _hook;
        private readonly StartLauncher _launcher;
        private readonly ToolStripMenuItem _enabledItem;
        private readonly ToolStripMenuItem _autostartItem;

        public TrayApp()
        {
            _launcher = new StartLauncher();
            _hook = new KeyboardHook();
            _hook.WinTapped += OnWinTapped;
            _hook.ShouldIntercept = ShouldIntercept;

            _enabledItem = new ToolStripMenuItem("Open Start on the screen under the cursor", null, delegate
            {
                _hook.Enabled = !_hook.Enabled;
                _enabledItem.Checked = _hook.Enabled;
            });
            _enabledItem.Checked = true;

            _autostartItem = new ToolStripMenuItem("Start with Windows", null, delegate
            {
                SetAutostart(!IsAutostart());
                _autostartItem.Checked = IsAutostart();
            });
            _autostartItem.Checked = IsAutostart();

            var menu = new ContextMenuStrip();
            menu.Items.Add(_enabledItem);
            menu.Items.Add(_autostartItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Taskbar settings...", null, delegate { OpenUri("ms-settings:taskbar"); }));
            menu.Items.Add(new ToolStripMenuItem("Display settings...", null, delegate { OpenUri("ms-settings:display"); }));
            menu.Items.Add(new ToolStripMenuItem("Project page", null, delegate { OpenUri("https://github.com/suryanshranjan/active-screen"); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Exit", null, delegate { Application.Exit(); }));

            _icon = new NotifyIcon
            {
                Icon = MakeIcon(),
                Text = "ActiveScreen - Start follows your cursor",
                ContextMenuStrip = menu,
                Visible = true
            };

            _hook.Install();
        }

        // Called inside the hook: decide quickly whether this Win tap should be redirected.
        private bool ShouldIntercept()
        {
            Native.POINT pt;
            if (!Native.GetCursorPos(out pt)) return false;
            IntPtr monitor = Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST);
            IntPtr primary = Native.MonitorFromPoint(new Native.POINT(), Native.MONITOR_DEFAULTTOPRIMARY);
            if (monitor == primary) return false; // Windows already does the right thing here.
            return StartLauncher.FindSecondaryTaskbar(monitor) != IntPtr.Zero;
        }

        private void OnWinTapped()
        {
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            _launcher.OpenStartOn(Native.MonitorFromPoint(pt, Native.MONITOR_DEFAULTTONEAREST));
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

        // Two monitor outlines, drawn at runtime so the project needs no binary assets.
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
            _hook.Dispose();
            _launcher.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
        }
    }

    // Low-level keyboard hook that recognises a lone tap of the Windows key.
    internal sealed class KeyboardHook : IDisposable
    {
        private static readonly IntPtr Marker = new IntPtr(0x41435453); // tags our own injected input
        private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;
        private const ushort VK_MASK = 0xE8; // unassigned key: tells the shell "Win was used in a combo"

        private readonly Native.LowLevelKeyboardProc _proc;
        private IntPtr _handle;
        private bool _winDown;
        private bool _comboUsed;

        public event Action WinTapped;
        public Func<bool> ShouldIntercept;
        public bool Enabled = true;

        public KeyboardHook() { _proc = HookProc; }

        public void Install()
        {
            _handle = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
            if (_handle == IntPtr.Zero) throw new InvalidOperationException("Could not install keyboard hook.");
        }

        private IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                var k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                if (k.dwExtraInfo != Marker)
                {
                    int msg = wParam.ToInt32();
                    bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
                    bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
                    bool isWin = k.vkCode == VK_LWIN || k.vkCode == VK_RWIN;

                    if (isWin && down)
                    {
                        if (!_winDown) { _winDown = true; _comboUsed = false; }
                    }
                    else if (!isWin && down && _winDown)
                    {
                        _comboUsed = true; // Win+E, Win+Shift+Arrow, etc. are left alone
                    }
                    else if (isWin && up && _winDown)
                    {
                        _winDown = false;
                        if (Enabled && !_comboUsed && SafeShouldIntercept())
                        {
                            // Swallow this Win-up, then replay it after a mask key so Windows
                            // sees a "combo" and does not open Start on the primary screen.
                            SendMaskedWinUp((ushort)k.vkCode);
                            var handler = WinTapped;
                            if (handler != null) handler();
                            return new IntPtr(1);
                        }
                    }
                }
            }
            return Native.CallNextHookEx(_handle, code, wParam, lParam);
        }

        private bool SafeShouldIntercept()
        {
            try { return ShouldIntercept != null && ShouldIntercept(); } catch { return false; }
        }

        private static void SendMaskedWinUp(ushort winVk)
        {
            var inputs = new Native.INPUT[3];
            inputs[0] = Key(VK_MASK, 0);
            inputs[1] = Key(VK_MASK, Native.KEYEVENTF_KEYUP);
            inputs[2] = Key(winVk, Native.KEYEVENTF_KEYUP);
            Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        private static Native.INPUT Key(ushort vk, uint flags)
        {
            var i = new Native.INPUT { type = Native.INPUT_KEYBOARD };
            i.u.ki.wVk = vk;
            i.u.ki.dwFlags = flags;
            i.u.ki.dwExtraInfo = Marker;
            return i;
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero) { Native.UnhookWindowsHookEx(_handle); _handle = IntPtr.Zero; }
        }
    }

    // Opens Start on a given monitor by clicking that monitor's own taskbar Start button.
    // Runs on a dedicated MTA thread: UI Automation must not run inside the keyboard hook.
    internal sealed class StartLauncher : IDisposable
    {
        private readonly Thread _thread;
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private volatile bool _stop;
        private IntPtr _pendingMonitor;
        private readonly object _lock = new object();

        public StartLauncher()
        {
            _thread = new Thread(Loop) { IsBackground = true, Name = "StartLauncher" };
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

        private static void Open(IntPtr monitor)
        {
            IntPtr tray = FindSecondaryTaskbar(monitor);
            if (tray == IntPtr.Zero) { SendPlainWinTap(); return; }

            Native.POINT original;
            Native.GetCursorPos(out original);

            AutomationElement root = AutomationElement.FromHandle(tray);
            var cond = new PropertyCondition(AutomationElement.AutomationIdProperty, "StartButton");
            AutomationElement button = root.FindFirst(TreeScope.Descendants, cond);

            if (button == null)
            {
                // The taskbar is auto-hidden: nudge the cursor onto its screen edge to reveal it.
                Native.POINT edge = RevealPoint(tray, monitor);
                Native.SetCursorPos(edge.X, edge.Y);
                var sw = Stopwatch.StartNew();
                while (button == null && sw.ElapsedMilliseconds < 1500)
                {
                    Thread.Sleep(30);
                    button = root.FindFirst(TreeScope.Descendants, cond);
                }
            }

            if (button == null)
            {
                Native.SetCursorPos(original.X, original.Y);
                SendPlainWinTap(); // fall back to the normal Start menu rather than doing nothing
                return;
            }

            System.Windows.Rect r = button.Current.BoundingRectangle;
            Native.SetCursorPos((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
            Click();
            Thread.Sleep(30);
            Native.SetCursorPos(original.X, original.Y);
        }

        // A point on the monitor edge the auto-hidden taskbar is docked to.
        private static Native.POINT RevealPoint(IntPtr tray, IntPtr monitor)
        {
            var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
            Native.GetMonitorInfo(monitor, ref mi);
            Native.RECT m = mi.rcMonitor;
            Native.RECT t;
            Native.GetWindowRect(tray, out t);
            int cx = (m.Left + m.Right) / 2, cy = (m.Top + m.Bottom) / 2;
            int tcx = (t.Left + t.Right) / 2, tcy = (t.Top + t.Bottom) / 2;
            if (t.Right - t.Left >= t.Bottom - t.Top)
                return new Native.POINT { X = cx, Y = tcy < cy ? m.Top : m.Bottom - 1 };
            return new Native.POINT { X = tcx < cx ? m.Left : m.Right - 1, Y = cy };
        }

        private static void Click()
        {
            var inputs = new Native.INPUT[2];
            inputs[0].type = Native.INPUT_MOUSE;
            inputs[0].u.mi.dwFlags = Native.MOUSEEVENTF_LEFTDOWN;
            inputs[1].type = Native.INPUT_MOUSE;
            inputs[1].u.mi.dwFlags = Native.MOUSEEVENTF_LEFTUP;
            Native.SendInput(2, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        private static void SendPlainWinTap()
        {
            var inputs = new Native.INPUT[2];
            inputs[0].type = Native.INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = 0x5B;
            inputs[0].u.ki.dwExtraInfo = new IntPtr(0x41435453);
            inputs[1] = inputs[0];
            inputs[1].u.ki.dwFlags = Native.KEYEVENTF_KEYUP;
            Native.SendInput(2, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        public void Dispose()
        {
            _stop = true;
            _signal.Set();
        }
    }

    internal static class Native
    {
        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        public const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_KEYUP = 0x2;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x2, MOUSEEVENTF_LEFTUP = 0x4;
        public const uint MONITOR_DEFAULTTOPRIMARY = 1, MONITOR_DEFAULTTONEAREST = 2;

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion u; }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] public static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);
    }
}
