using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// Every window's title bar in the theme's lightness: Windows draws a window's own title bar (the render, a study, the
    /// PID tuner, a page torn off) from the system's light or dark mode, so on a dark theme in light Windows the render
    /// window stood under a white bar. Set once for every window the app opens, and again when the theme changes.
    /// </summary>
    public static class WindowTitle
    {
        private const int ImmersiveDarkMode = 20;   // DWMWA_USE_IMMERSIVE_DARK_MODE

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>Hooks every window the app opens (called once at start).</summary>
        public static void Install()
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
            {
                if (s is Window w) Apply(w);
            }));
            Themes.Changed += () =>
            {
                if (Application.Current == null) return;
                foreach (Window w in Application.Current.Windows) Apply(w);
            };
        }

        /// <summary>The window's title bar dark on a dark theme, light on a light one.</summary>
        public static void Apply(Window w)
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = Themes.Current.Light ? 0 : 1;
            try
            {
                DwmSetWindowAttribute(hwnd, ImmersiveDarkMode, ref dark, sizeof(int));
            }
            catch (DllNotFoundException)
            {
            }
            catch (EntryPointNotFoundException)
            {
            }
        }
    }
}
