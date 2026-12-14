using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [pencere-kilit] When a 3D picture can be drawn off the screen. WPF draws it with Direct3D 9 on the interface's thread, beside
    /// its own drawing thread. Once, with the window minimised and brought back while the palette drew its pictures, both were
    /// found waiting for a lock inside Direct3D, and the window never answered again; it could not be made to happen at will. So
    /// pictures wait until the window has stood still for a while and what asked for them shows, and come one at a time.
    /// </summary>
    internal static class QuietWindow
    {
        /// <summary>How long the window has to have stood still (ms).</summary>
        private const int Still = 600;

        private static readonly Stopwatch Since = Stopwatch.StartNew();
        private static readonly List<(UIElement On, Action Act)> Waiting = new List<(UIElement, Action)>();
        private static Window? _window;
        private static DispatcherTimer? _timer;

        public static void Watch(Window window)
        {
            _window = window;
            void Stirred() => Since.Restart();
            window.SizeChanged += (_, _) => Stirred();
            window.LocationChanged += (_, _) => Stirred();
            window.StateChanged += (_, _) => Stirred();
            window.Activated += (_, _) => Stirred();
            window.Deactivated += (_, _) => Stirred();
            window.IsVisibleChanged += (_, _) => Stirred();
            window.DpiChanged += (_, _) => Stirred();
        }

        private static bool Now => _window is not { } w || w.IsVisible && w.WindowState != WindowState.Minimized && Since.ElapsedMilliseconds > Still && Mouse.LeftButton != MouseButtonState.Pressed;

        /// <summary>Does it once the window is still and <paramref name="on"/> shows; one that never shows is never asked for.</summary>
        public static void When(UIElement on, Action act)
        {
            if (!on.IsVisible)
            {
                void Shown(object sender, DependencyPropertyChangedEventArgs e)
                {
                    if (!on.IsVisible) return;
                    on.IsVisibleChanged -= Shown;
                    When(on, act);
                }

                on.IsVisibleChanged += Shown;
                return;
            }

            Waiting.Add((on, act));
            if (_timer == null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(30) };
                _timer.Tick += (_, _) => Next();
            }

            _timer.Start();
        }

        private static void Next()
        {
            if (Waiting.Count == 0)
            {
                _timer!.Stop();
                return;
            }

            if (!Now) return;
            var (on, act) = Waiting[0];
            Waiting.RemoveAt(0);
            if (on.IsVisible) act();
            else When(on, act);   // hidden again before its turn
        }
    }
}
