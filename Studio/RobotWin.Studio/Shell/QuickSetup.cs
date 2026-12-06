using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [quicksetup] The first start's few choices that change everything, then out of the way: the language, the theme,
    /// the interface size and the first-robot guide, each changeable later in Settings (as Blender's quick setup and KiCad's
    /// first-run wizard ask only these). The theme and the size apply as they are picked; a new language when the app
    /// opens again.
    /// </summary>
    public static class QuickSetup
    {
        /// <summary>The answer: whether to start the guide, and whether the language changed (the app must open again).</summary>
        public readonly record struct Result(bool StartGuide, bool Restart);

        public static Result Show(MainWindow owner)
        {
            var s = AppSettings.Current;
            string startLanguage = s.Language;
            bool guide = true, started = false;
            var window = new Window
            {
                Owner = owner,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };

            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 20), Width = 470 };

            // the whole card is built from its Turkish texts; choosing a language builds it again, in that language at once
            void Build()
            {
            panel.Children.Clear();
            panel.Children.Add(new TextBlock { Text = "RobotWin Studio'ya hoş geldiniz", Style = (Style)Application.Current.FindResource("Text.Title"), FontSize = TypeScale.Heading });
            panel.Children.Add(new Border { Height = 16 });

            void Row<T>(string label, (string Text, T Value)[] options, T current, Action<T> pick, string? note = null)
            {
                var head = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) };
                head.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
                panel.Children.Add(head);
                var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, note == null ? 14 : 4) };
                foreach (var (text, value) in options)
                {
                    var chip = new ToggleButton { Content = text, IsChecked = Equals(value, current), Margin = new Thickness(0, 0, 6, 0) };
                    chip.SetResourceReference(FrameworkElement.StyleProperty, "Chip");
                    chip.Click += (_, _) =>
                    {
                        foreach (var other in chips.Children.OfType<ToggleButton>()) other.IsChecked = ReferenceEquals(other, chip);
                        pick(value);
                    };
                    chips.Children.Add(chip);
                }

                panel.Children.Add(chips);
                if (note == null) return;
                var n = new TextBlock { Text = note, FontSize = 12, Margin = new Thickness(0, 0, 0, 14), TextWrapping = TextWrapping.Wrap };
                n.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
                panel.Children.Add(n);
            }

            Row("Dil", Lang.Available().Select(l => (l.Name, l.Id)).ToArray(), s.Language, v =>
            {
                if (v == s.Language) return;
                s.Language = v;
                Lang.Load(v);   // the pack for this card now; the rest of the app takes it as it restarts
                Lang.Install();
                window.Dispatcher.BeginInvoke(new Action(Build));
            });
            Row("Tema", new[] { ("Koyu tema", "koyu"), ("Açık tema", "acik") }, s.Theme == "acik" ? "acik" : "koyu", v =>
            {
                s.Theme = v;
                Themes.Apply();
            });
            Row("Arayüz boyutu", new[] { ("Otomatik", 0.0), ("%90", 0.9), ("%100", 1.0), ("%125", 1.25) }, s.UiScaleAuto ? 0.0 : s.UiScale, v =>
            {
                s.UiScaleAuto = v <= 0;
                if (v > 0) s.UiScale = v;
                owner.ApplyUiScale(s.UiScale);
            });

            var guideBox = new CheckBox { Content = "İlk proje rehberi", IsChecked = guide, Margin = new Thickness(0, 2, 0, 20) };
            guideBox.Click += (_, _) => guide = guideBox.IsChecked == true;
            panel.Children.Add(guideBox);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var start = new Button { Content = "Başla", MinWidth = 96, IsDefault = true, Style = (Style)Application.Current.FindResource("Btn.Primary") };
            var skip = new Button { Content = "Atla", MinWidth = 96, IsCancel = true, Margin = new Thickness(8, 0, 0, 0), Style = (Style)Application.Current.FindResource("Btn") };
            start.Click += (_, _) =>
            {
                started = true;
                window.Close();
            };
            skip.Click += (_, _) => window.Close();
            buttons.Children.Add(start);
            buttons.Children.Add(skip);
            panel.Children.Add(buttons);
            }

            Build();

            var card = CardWindow.Card(window, panel);   // [siniflar] the dialogs' one card
            var frame = new Grid { Background = Brushes.Transparent };   // the card with its margin: the whole of it in a picture
            frame.Children.Add(card);
            window.Content = frame;
            if (Unattended.Active)
            {
                window.Show();   // a snapshot: the window is the picture, nothing waits for an answer
                App.SnapshotTarget = frame;
                return new Result(false, false);
            }

            window.ShowDialog();
            s.Save();
            return new Result(started && guide, !string.Equals(s.Language, startLanguage, StringComparison.OrdinalIgnoreCase));
        }
    }
}
