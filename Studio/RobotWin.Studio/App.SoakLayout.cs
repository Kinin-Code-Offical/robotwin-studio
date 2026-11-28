using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace RobotWin.Studio
{
    public partial class App
    {
        private const BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly Dictionary<string, int> SoakSizeChanges = new();
        private static readonly List<(WeakReference Slot, EventHandler Original, string Name, int[] Counts)> SoakWrapped = new();
        private static bool _soakCountSizes, _soakSizeHooked;

        /// <summary>
        /// [soak] A layout that keeps dirtying itself (a SizeChanged or LayoutUpdated handler that changes something each
        /// time it runs) makes WPF loop 153 rounds and post the rest at Background priority, each frame; on a window that
        /// draws every frame those posts pile up (found this way: a status dot's alignment undid itself every pass, 300 000
        /// layout rounds a second). For one second while a world runs this counts each element's size changes and each
        /// LayoutUpdated handler's runs, and how often a handler left the layout dirty.
        /// </summary>
        private static void StartLayoutCount()
        {
            if (!_soakSizeHooked)
            {
                EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) =>
                {
                    if (!_soakCountSizes || s is not FrameworkElement fe) return;
                    string key = Describe(fe);
                    SoakSizeChanges[key] = SoakSizeChanges.TryGetValue(key, out int n) ? n + 1 : 1;
                }), true);
                _soakSizeHooked = true;
            }

            SoakSizeChanges.Clear();
            _soakCountSizes = true;
            if (LayoutManager() is not { } lm) return;
            foreach (var item in lm.Handlers)
            {
                if (item is not WeakReference slot || slot.Target is not EventHandler h) continue;
                var counts = new int[2];
                EventHandler wrapper = (s, e) =>
                {
                    counts[0]++;
                    h(s, e);
                    if (lm.Dirty()) counts[1]++;
                };
                SoakWrapped.Add((slot, h, $"{h.Method.DeclaringType?.FullName}.{h.Method.Name}", counts));
                slot.Target = wrapper;   // held strongly in SoakWrapped until the report puts the original back
            }
        }

        private static (object[] Handlers, Func<bool> Dirty)? LayoutManager()
        {
            var type = typeof(UIElement).Assembly.GetType("System.Windows.ContextLayoutManager");
            var clm = type?.GetMethod("From", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, new object[] { Current.Dispatcher });
            var events = type?.GetProperty("LayoutEvents", NonPublicInstance)?.GetValue(clm);
            var dirty = type?.GetProperty("hasDirtiness", NonPublicInstance);
            if (clm == null || events == null || dirty == null) return null;
            var copy = (Array?)events.GetType().GetMethod("CopyToArray", NonPublicInstance)?.Invoke(events, null);
            return (copy?.Cast<object>().ToArray() ?? Array.Empty<object>(), () => (bool)dirty.GetValue(clm)!);
        }

        private static string Describe(FrameworkElement fe)
        {
            var path = new List<string>();
            DependencyObject? d = fe;
            for (int i = 0; d != null && i < 4; i++)
            {
                path.Add(d is FrameworkElement f && !string.IsNullOrEmpty(f.Name) ? $"{d.GetType().Name}#{f.Name}" : d.GetType().Name);
                d = VisualTreeHelper.GetParent(d);
            }

            return string.Join(" < ", path);
        }

        private static void ReportLayoutLoops(Window window, StringBuilder log)
        {
            _soakCountSizes = false;
            log.AppendLine();
            log.AppendLine("## Yerleşim döngüsü (bir saniye)");
            log.AppendLine();
            log.AppendLine("Boyutu en sık değişen öğeler:");
            foreach (var kv in SoakSizeChanges.OrderByDescending(k => k.Value).Take(6))
                log.AppendLine($"- {kv.Value} × {kv.Key}");
            log.AppendLine();
            log.AppendLine("LayoutUpdated işleyicileri (çalıştı / yerleşimi kirletti):");
            foreach (var w in SoakWrapped.OrderByDescending(w => w.Counts[0]))
            {
                log.AppendLine($"- {w.Counts[0]} / {w.Counts[1]} · {w.Name}");
                w.Slot.Target = w.Original;
            }

            SoakWrapped.Clear();
            var queue = typeof(Dispatcher).GetField("_queue", NonPublicInstance)?.GetValue(window.Dispatcher);
            var count = queue?.GetType().GetProperty("Count", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)?.GetValue(queue)
                        ?? queue?.GetType().GetField("_count", NonPublicInstance)?.GetValue(queue);
            log.AppendLine();
            log.AppendLine($"Dağıtıcı kuyruğunda bekleyen işlem: {count ?? "?"}.");
        }
    }
}
