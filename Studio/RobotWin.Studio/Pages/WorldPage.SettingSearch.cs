using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [ui-yogunluk] The settings the inspector already has (a part's physics, its material, its joints' limits) found by
    /// the Add Component search too: a match names its card and its label, and picking it opens the card, scrolls the
    /// setting into view, marks it a moment and puts the keyboard in it.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>Every setting the inspector shows now, by its card's title and its label.</summary>
        private List<(string Card, string Label)> InspectorSettings()
        {
            var found = new List<(string, string)>();
            foreach (var card in Inspector.Children.OfType<Border>())
            {
                if (card.Tag is not string title) continue;
                foreach (var (label, _) in SettingsIn(card))
                    if (!found.Contains((title, label)))
                        found.Add((title, label));
            }

            return found;
        }

        /// <summary>A card's settings: a label beside an input in one row, or a switch's own words.</summary>
        private static IEnumerable<(string Label, FrameworkElement Row)> SettingsIn(UIElement card)
        {
            foreach (var e in Descendants(card))
            {
                if (e is CheckBox { Content: string words } box && words.Trim().Length > 0) yield return (words.Trim(), box);
                if (e is not Panel row) continue;
                var label = row.Children.OfType<TextBlock>().FirstOrDefault(t => t.Text.Trim().Length > 0);
                if (label == null) continue;
                bool input = row.Children.OfType<UIElement>().Any(c => c is TextBox || c is ComboBox || c is Slider || c is ToggleButton
                                                                        || c is Panel p && p.Children.OfType<UIElement>().Any(x => x is TextBox || x is ComboBox));
                if (input) yield return (label.Text.Trim(), row);
            }
        }

        /// <summary>A setting of a card picked from the search: the card opened, the setting in view, marked and focused.</summary>
        private void RevealSetting(string card, string label)
        {
            if (IsCardFolded(card))
            {
                FoldCard(card, false);
                BuildInspector();
            }

            var target = Inspector.Children.OfType<Border>().Where(b => b.Tag as string == card)
                .SelectMany(b => SettingsIn(b)).FirstOrDefault(s => s.Label == label).Row;
            if (target == null) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                target.BringIntoView();
                var field = target is Panel p ? Descendants(p).OfType<Control>().FirstOrDefault(c => c is TextBox || c is ComboBox || c is ToggleButton) : target as Control;
                field?.Focus();
                if (target is not Panel row) return;
                var was = row.Background;
                row.Background = (Brush)FindResource("B.AccentSoft");
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    row.Background = was;
                };
                timer.Start();
            }), DispatcherPriority.Loaded);
        }

        /// <summary>The settings whose card or label hold every word of a search.</summary>
        private List<(string Card, string Label)> MatchSettings(string query)
        {
            var words = Shell.Lang.Fold(query).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return new List<(string, string)>();
            return InspectorSettings().Where(s =>
            {
                string hay = Shell.Lang.Searchable(s.Card, s.Label);
                return words.All(w => hay.Contains(w));
            }).Take(20).ToList();
        }

        /// <summary>[ui-yogunluk] --fault setting-search: the servo arm's shoulder servo picked; "kütle" and "sabit" searched.</summary>
        internal string SettingSearchSnapshot()
        {
            var world = World;
            if (world == null) return "no world";
            var servo = world.Objects.FirstOrDefault(o => o.Name.Contains("Omuz")) ?? world.Objects[0];
            Scene.Select(servo.Id);
            BuildInspector();
            var lines = new List<string> { "settings: " + InspectorSettings().Count };
            foreach (var q in new[] { "kütle", "sabit" })
                lines.Add(q + ": " + string.Join(", ", MatchSettings(q).Select(s => s.Card + " › " + s.Label)));
            return string.Join("\n", lines);
        }
    }
}
