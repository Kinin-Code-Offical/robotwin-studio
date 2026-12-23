using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// Native window behaviour for the custom-drawn title bar:
    /// <list type="bullet">
    /// <item>Windows 11 snap layouts when hovering the maximise button (the button answers WM_NCHITTEST as HTMAXBUTTON),</item>
    /// <item>correct maximised size on every monitor (work area, taskbar left visible) and true full screen,</item>
    /// <item>Alt+Space and right-click system menu,</item>
    /// <item>window position, size and monitor remembered across sessions (and pulled back on screen if that monitor is gone).</item>
    /// </list>
    /// The window keeps its standard frame style underneath the chrome, so minimise/maximise/restore
    /// animations, Aero Snap and Win+arrow keys behave exactly like any other Windows app.
    /// </summary>
    public sealed class WindowBehavior
    {
        private const int WmNcHitTest = 0x0084;
        private const int WmNcMouseMove = 0x00A0;
        private const int WmNcLButtonDown = 0x00A1;
        private const int WmNcLButtonUp = 0x00A2;
        private const int WmNcMouseLeave = 0x02A2;
        private const int WmGetMinMaxInfo = 0x0024;
        private const int HtMaxButton = 9;

        private readonly Window _window;
        private readonly FrameworkElement _maxButton;
        private bool _maxHover;
        private bool _maxPressed;

        public WindowBehavior(Window window, FrameworkElement maxButton)
        {
            _window = window;
            _maxButton = maxButton;
            window.SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook(Hook);
            window.PreviewKeyDown += (_, e) =>
            {
                // Alt+Space: the system menu (move, size, minimise …) like every native window.
                if (e.Key == Key.System && e.SystemKey == Key.Space && Keyboard.Modifiers == ModifierKeys.Alt)
                {
                    ShowSystemMenu(new Point(8, 36));
                    e.Handled = true;
                }
            };
        }

        private bool _fullScreen;

        /// <summary>
        /// When true the window covers the whole monitor (taskbar included) while maximised. The taskbar is told so: a
        /// window the size of the monitor with a resize frame is not taken for a full-screen one, and the taskbar stayed
        /// over its bottom edge (its status bar half under it).
        /// </summary>
        public bool FullScreen
        {
            get => _fullScreen;
            set
            {
                _fullScreen = value;
                try
                {
                    var hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    var bar = (ITaskbarList2)new TaskbarList();
                    bar.HrInit();
                    bar.MarkFullscreenWindow(hwnd, value);
                    Marshal.ReleaseComObject(bar);
                }
                catch (COMException)
                {
                }
            }
        }

        [ComImport, Guid("602D4995-B13A-429b-A66E-1935E44F4317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITaskbarList2
        {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
            void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        }

        [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
        private class TaskbarList
        {
        }

        public void ShowSystemMenu(Point at)
        {
            var p = _window.PointToScreen(at);
            var dpi = VisualTreeHelper.GetDpi(_window);
            SystemCommands.ShowSystemMenu(_window, new Point(p.X / dpi.DpiScaleX, p.Y / dpi.DpiScaleY));
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case WmGetMinMaxInfo:
                    FitToMonitor(hwnd, lParam);
                    handled = true;
                    return IntPtr.Zero;

                case WmNcHitTest:
                    if (OverMaxButton(lParam))
                    {
                        SetHover(true);
                        handled = true;
                        return new IntPtr(HtMaxButton);
                    }

                    SetHover(false);
                    break;

                case WmNcMouseMove:
                    SetHover(wParam.ToInt32() == HtMaxButton);
                    break;

                case WmNcMouseLeave:
                    SetHover(false);
                    _maxPressed = false;
                    break;

                case WmNcLButtonDown when wParam.ToInt32() == HtMaxButton:
                    _maxPressed = true;
                    handled = true;
                    return IntPtr.Zero;

                case WmNcLButtonUp when wParam.ToInt32() == HtMaxButton:
                    if (_maxPressed)
                    {
                        _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    }

                    _maxPressed = false;
                    handled = true;
                    return IntPtr.Zero;
            }

            return IntPtr.Zero;
        }

        private bool OverMaxButton(IntPtr lParam)
        {
            if (!_maxButton.IsVisible) return false;
            int x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            int y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
            try
            {
                var local = _maxButton.PointFromScreen(new Point(x, y));
                return local.X >= 0 && local.Y >= 0 && local.X < _maxButton.ActualWidth && local.Y < _maxButton.ActualHeight;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        private void SetHover(bool on)
        {
            if (on == _maxHover) return;
            _maxHover = on;
            if (_maxButton is Control c) c.Background = on ? (Brush)Application.Current.FindResource("B.Hover") : Brushes.Transparent;
        }

        // ------------------------------------------------------------------ monitors

        [StructLayout(LayoutKind.Sequential)]
        private struct PointI
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MinMaxInfo
        {
            public PointI Reserved;
            public PointI MaxSize;
            public PointI MaxPosition;
            public PointI MinTrackSize;
            public PointI MaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RectI
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfo
        {
            public int Size;
            public RectI Monitor;
            public RectI Work;
            public int Flags;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out RectI rect);

        /// <summary>
        /// How far the maximised window reaches past what it may cover (the monitor's work area, or the whole monitor in full
        /// screen), each side in device-independent units: the content is kept inside by that much. Windows can place a
        /// maximised window past the work area whatever WM_GETMINMAXINFO asked (two monitors at different scales): its
        /// bottom stood under the taskbar and the status bar was cut in half.
        /// </summary>
        public Thickness Overhang()
        {
            var hwnd = new WindowInteropHelper(_window).Handle;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return new Thickness(0);
            var monitor = MonitorFromWindow(hwnd, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return new Thickness(0);
            var area = FullScreen ? info.Monitor : info.Work;
            var dpi = VisualTreeHelper.GetDpi(_window);
            double Side(int px, double scale) => Math.Max(0, px) / scale;
            return new Thickness(Side(area.Left - r.Left, dpi.DpiScaleX), Side(area.Top - r.Top, dpi.DpiScaleY),
                Side(r.Right - area.Right, dpi.DpiScaleX), Side(r.Bottom - area.Bottom, dpi.DpiScaleY));
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(PointI pt, int flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        private void FitToMonitor(IntPtr hwnd, IntPtr lParam)
        {
            var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            var monitor = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            {
                var area = FullScreen ? info.Monitor : info.Work;
                mmi.MaxPosition.X = area.Left - info.Monitor.Left;
                mmi.MaxPosition.Y = area.Top - info.Monitor.Top;
                mmi.MaxSize.X = area.Right - area.Left;
                mmi.MaxSize.Y = area.Bottom - area.Top;
                var dpi = VisualTreeHelper.GetDpi(_window);
                mmi.MinTrackSize.X = (int)(_window.MinWidth * dpi.DpiScaleX);
                mmi.MinTrackSize.Y = (int)(_window.MinHeight * dpi.DpiScaleY);
            }

            Marshal.StructureToPtr(mmi, lParam, true);
        }

        /// <summary>
        /// [pencere-boyutu] The work area's size on the screen <paramref name="near"/> is on, in that window's units (the first
        /// screen's when it has no handle yet).
        /// </summary>
        public static Size WorkAreaNear(Window? near)
        {
            if (AskedScreen is { } asked) return asked;
            var hwnd = near != null ? new WindowInteropHelper(near).Handle : IntPtr.Zero;
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (hwnd == IntPtr.Zero || !GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return SystemParameters.WorkArea.Size;
            var dpi = VisualTreeHelper.GetDpi(near!);
            return new Size((info.Work.Right - info.Work.Left) / dpi.DpiScaleX, (info.Work.Bottom - info.Work.Top) / dpi.DpiScaleY);
        }

        /// <summary>[pencere-boyutu] --screen 1280x680: the windows open as on a screen with that much room (layout_check: a full-HD
        /// screen at 150 % less its taskbar), whatever screen the check runs on.</summary>
        public static Size? AskedScreen { get; } = Environment.GetCommandLineArgs().SkipWhile(a => a != "--screen").Skip(1).FirstOrDefault()?.Split('x') is { Length: 2 } s
            && double.TryParse(s[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double w) && double.TryParse(s[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double h)
            ? new Size(w, h) : null;

        /// <summary>True when a point (device-independent screen units) lies on any monitor's work area.</summary>
        public static bool IsOnScreen(double left, double top, double width)
        {
            // The title bar's left third must be reachable to drag the window back.
            var probe = new PointI { X = (int)(left + Math.Min(width / 3, 200)), Y = (int)(top + 16) };
            var m = MonitorFromPoint(probe, 0); // MONITOR_DEFAULTTONULL
            return m != IntPtr.Zero;
        }
    }
}
