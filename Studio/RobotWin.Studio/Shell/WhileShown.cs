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
        private static int _themes, _settings, _tips;

        static WhileShown()
        {
            Themes.Changed += () => _themes++;
            AppSettings.Changed += (_, _) => _settings++;
            Tips.Changed += () => _tips++;
        }

        /// <summary>
        /// Runs <paramref name="run"/> at the event while <paramref name="element"/> is loaded, and once when it is loaded and the event came
        /// while it was not: since it was last shown, or [kod-tema] between its making and its first showing (a page built at the start and
        /// opened after the theme was changed stayed dark). <paramref name="count"/> is how many times the event has come.
        /// </summary>
        public static void Follow(FrameworkElement element, Action<Action> add, Action<Action> remove, Func<int> count, Action run)
        {
            bool on = false;
            int seen = count();
            void Told()
            {
                seen = count();
                run();
            }

            void Start()
            {
                if (on) return;
                on = true;
                add(Told);
                if (count() != seen) Told();
            }

            element.Loaded += (_, _) => Start();
            element.Unloaded += (_, _) =>
            {
                if (!on) return;
                on = false;
                remove(Told);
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

        public static void Theme(FrameworkElement element, Action run) => Follow(element, a => Themes.Changed += a, a => Themes.Changed -= a, () => _themes, run);

        /// <summary>Explanations came or went.</summary>
        public static void Explanations(FrameworkElement element, Action run) => Follow(element, a => Tips.Changed += a, a => Tips.Changed -= a, () => _tips, run);

        public static void Settings(FrameworkElement element, Action run)
        {
            EventHandler? handler = null;
            Follow(element, a => AppSettings.Changed += handler = (_, _) => a(), _ => AppSettings.Changed -= handler, () => _settings, run);
        }

        /// <summary>[kod-tema] --selftest: an element hears what came while it was not shown, once, and nothing twice; what is wrong, or empty.</summary>
        internal static string Check()
        {
            Action? happened = null;
            int count = 0, ran = 0;
            happened += () => count++;
            var element = new FrameworkElement();
            Follow(element, a => happened += a, a => happened -= a, () => count, () => ran++);
            void Raise(RoutedEvent e) => element.RaiseEvent(new RoutedEventArgs(e));
            string Say(string when, int wanted)
            {
                int got = ran;
                ran = 0;
                return got == wanted ? string.Empty : $"{when} {got}, not {wanted}; ";
            }

            happened();   // before it was ever shown
            Raise(FrameworkElement.LoadedEvent);
            string wrong = Say("first shown", 1);
            happened();
            wrong += Say("while shown", 1);
            Raise(FrameworkElement.UnloadedEvent);
            Raise(FrameworkElement.LoadedEvent);
            wrong += Say("shown again", 0);
            Raise(FrameworkElement.UnloadedEvent);
            happened();
            happened();
            wrong += Say("hidden", 0);
            Raise(FrameworkElement.LoadedEvent);
            return wrong + Say("shown after two", 1);
        }
    }
}
