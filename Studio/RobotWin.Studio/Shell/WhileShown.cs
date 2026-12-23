using System;
using System.Windows;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b56-arayuz-kucukler] An event that lives as long as the app (the theme, the settings, the explanations) holds whoever listens to
    /// it: a window that listened and closed stayed in memory with its 3D scene. Here an element listens while it is shown.
    /// </summary>
    internal static class WhileShown
    {
        /// <summary>Runs <paramref name="run"/> at the event while <paramref name="element"/> is loaded, and once when it is loaded again (it may have missed one).</summary>
        public static void Follow(FrameworkElement element, Action<Action> add, Action<Action> remove, Action run)
        {
            bool on = false, before = false;
            void Start()
            {
                if (on) return;
                on = true;
                add(run);
                if (before) run();
                before = true;
            }

            element.Loaded += (_, _) => Start();
            element.Unloaded += (_, _) =>
            {
                if (!on) return;
                on = false;
                remove(run);
            };
            if (element.IsLoaded) Start();
        }

        /// <summary>
        /// <paramref name="save"/> runs when the app closes while <paramref name="element"/> is shown, and when it goes away before that: the app's
        /// dispatcher lives longest of all, and what waited for its end was never let go.
        /// </summary>
        public static void AtTheEnd(FrameworkElement element, Action save)
        {
            EventHandler handler = (_, _) => save();
            bool on = false;
            void Start()
            {
                if (on) return;
                on = true;
                element.Dispatcher.ShutdownStarted += handler;
            }

            element.Loaded += (_, _) => Start();
            element.Unloaded += (_, _) =>
            {
                if (!on) return;
                on = false;
                element.Dispatcher.ShutdownStarted -= handler;
                save();
            };
            if (element.IsLoaded) Start();
        }

        public static void Theme(FrameworkElement element, Action run) => Follow(element, a => Themes.Changed += a, a => Themes.Changed -= a, run);

        public static void Settings(FrameworkElement element, Action run)
        {
            EventHandler handler = (_, _) => run();
            Follow(element, _ => AppSettings.Changed += handler, _ => AppSettings.Changed -= handler, run);
        }
    }
}
