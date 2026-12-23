using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RobotTwin.CoreSim.Analysis;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-yukleme] While a render is computed the view is a loading screen, as the app's start is: the photo full-bleed, what
    /// is being rendered, the stage, its bar and the time left; "Günlük" opens what happened so far, stage by stage, with the
    /// time each started. Before a render that opens by itself (after a recorded run) a card asks what to render first.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly Grid _loading = new Grid { Visibility = Visibility.Collapsed };
        private readonly TextBlock _loadingTitle = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        private readonly TextBlock _loadingWhat = new TextBlock { FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xD9, 0xDE)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        private readonly WrapPanel _loadingChips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        private readonly TextBlock _loadingPhase = new TextBlock { FontSize = 14, Foreground = Brushes.White, Margin = new Thickness(0, 14, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly ProgressBar _loadingBar = new ProgressBar { Height = 6, Maximum = 1, Width = 460, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Brushes.White, Background = Frozen(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)) };
        private readonly TextBlock _loadingLeft = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xD9, 0xDE)), Margin = new Thickness(0, 6, 0, 0) };
        private readonly Button _loadingLogButton = new Button { Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 4, 12, 6) };
        private readonly Button _loadingCancel = new Button { Padding = new Thickness(12, 4, 12, 6) };
        private readonly TextBox _loadingLog = new TextBox
        {
            IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(0),
            Background = Brushes.Transparent, Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xE7, 0xEA)),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        private readonly Border _loadingLogCard = new Border { Visibility = Visibility.Collapsed };
        private readonly StackPanel _loadingBody = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(32, 0, 32, 28), MaxWidth = 620 };
        private readonly Border _choice = new Border { Visibility = Visibility.Collapsed };
        private readonly StringBuilder _logText = new StringBuilder();
        private readonly System.Diagnostics.Stopwatch _loadingClock = new System.Diagnostics.Stopwatch();
        private string _loggedPhase = string.Empty;
        private int _loggedStep = -1;
        private readonly List<(string Key, string Name, string Tip)> _presetInfo = new List<(string, string, string)>();

        private static readonly SolidColorBrush Scrim = Frozen(Color.FromArgb(0xA6, 0x0B, 0x0C, 0x10));
        private static readonly SolidColorBrush Card = Frozen(Color.FromArgb(0xEE, 0x17, 0x18, 0x1D));
        private static readonly SolidColorBrush Edge = Frozen(Color.FromRgb(0x3A, 0x3C, 0x45));

        private static SolidColorBrush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        /// <summary>The loading screen and the first render's choice, laid over the view.</summary>
        private void AttachLoading(Grid view)
        {
            if (StartupSplash.LoadPhoto() is { } photo)
                _loading.Children.Add(new Image { Source = photo, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            _loading.Children.Add(new Border { Background = Scrim });
            _loadingBody.Children.Add(_loadingTitle);
            _loadingBody.Children.Add(_loadingWhat);
            _loadingBody.Children.Add(_loadingChips);
            _loadingBody.Children.Add(_loadingPhase);
            _loadingBody.Children.Add(_loadingBar);
            _loadingBody.Children.Add(_loadingLeft);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            _loadingLogButton.Content = Lang.T("Günlük");
            _loadingLogButton.ToolTip = null;
            _loadingLogButton.Click += (_, _) => _loadingLogCard.Visibility = _loadingLogCard.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            _loadingCancel.Content = Lang.T("İptal et");
            _loadingCancel.Click += (_, _) => _cancel?.Cancel();
            buttons.Children.Add(_loadingLogButton);
            buttons.Children.Add(_loadingCancel);
            _loadingBody.Children.Add(buttons);
            _loading.Children.Add(_loadingBody);

            _loadingLogCard.Background = Card;
            _loadingLogCard.BorderBrush = Edge;
            _loadingLogCard.BorderThickness = new Thickness(1);
            _loadingLogCard.Padding = new Thickness(12, 10, 12, 10);
            _loadingLogCard.Margin = new Thickness(0, 24, 24, 28);
            _loadingLogCard.Width = 460;
            _loadingLogCard.HorizontalAlignment = HorizontalAlignment.Right;
            var logHead = new TextBlock { Text = Lang.T("Günlük"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(logHead, Dock.Top);
            var logPanel = new DockPanel();
            logPanel.Children.Add(logHead);
            logPanel.Children.Add(_loadingLog);
            _loadingLogCard.Child = logPanel;
            _loading.Children.Add(_loadingLogCard);
            view.Children.Add(_loading);

            _choice.Background = Scrim;
            view.Children.Add(_choice);
        }

        // ================================================================ the loading screen

        private void BeginLoading(AnalysisSettings s)
        {
            _choice.Visibility = Visibility.Collapsed;
            _loadingTitle.Text = Lang.T("Render alınıyor");
            _loadingWhat.Text = string.Format(CultureInfo.CurrentCulture, "{0} · {1} s · {2}", _world.Title, s.Duration.ToString("0.###", CultureInfo.CurrentCulture),
                Lang.T(_accuracy.SelectedItem is ComboBoxItem { Content: string a } ? a : s.Accuracy.ToString()));
            _loadingChips.Children.Clear();
            foreach (var name in Asked(s)) _loadingChips.Children.Add(Chip(name));
            _loadingPhase.Text = Lang.T("Render başlıyor…");
            _loadingBar.Value = 0;
            _loadingLeft.Text = string.Empty;
            _logText.Clear();
            _loggedPhase = string.Empty;
            _loggedStep = -1;
            _loadingLog.Text = string.Empty;
            _loadingClock.Restart();
            Log(Lang.T("Render başlıyor…") + " " + string.Join(", ", Asked(s)));
            _loadingCancel.IsEnabled = true;
            _loading.Visibility = Visibility.Visible;
        }

        /// <summary>A stage's progress: the screen shows it, the log keeps each stage's start and every tenth of it.</summary>
        private void LoadingProgress(string phase, double value, string left)
        {
            _loadingPhase.Text = phase;
            _loadingBar.Value = value;
            _loadingLeft.Text = string.Format(CultureInfo.CurrentCulture, "%{0:0}", value * 100) + left;
            int step = (int)Math.Floor(value * 10);
            if (phase != _loggedPhase)
            {
                _loggedPhase = phase;
                _loggedStep = step;
                Log(Lang.T(phase));
            }
            else if (step > _loggedStep)
            {
                _loggedStep = step;
                Log("  " + Lang.T(string.Format(CultureInfo.CurrentCulture, "%{0}", step * 10)));
            }
        }

        /// <summary>The render ended: the screen goes, unless it failed (then it stays with the reason and its log).</summary>
        private void EndLoading(string? failure, AnalysisResult? result = null)
        {
            if (result != null)
                Log(string.Format(CultureInfo.CurrentCulture, Lang.T("Bitti: {0} kare × {1} kanal, {2} s"), result.Channels.Count, result.Channels.Channels.Count, result.WallSeconds.ToString("0.#", CultureInfo.CurrentCulture)));
            if (failure == null)
            {
                _loading.Visibility = Visibility.Collapsed;
                return;
            }

            Log(failure);
            _loadingTitle.Text = failure;
            _loadingPhase.Text = string.Empty;
            _loadingCancel.IsEnabled = false;
            OpenLoadingLog();
            // a click anywhere but the log lets the view back, and so does Esc or Enter
            _loading.MouseLeftButtonDown += Dismiss;
            PreviewKeyDown += DismissKey;
            void DismissKey(object? sender, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key is not (System.Windows.Input.Key.Escape or System.Windows.Input.Key.Enter)) return;
                Dismiss(sender, null);
                e.Handled = true;
            }

            void Dismiss(object? sender, System.Windows.Input.MouseButtonEventArgs? e)
            {
                _loading.MouseLeftButtonDown -= Dismiss;
                PreviewKeyDown -= DismissKey;
                _loading.Visibility = Visibility.Collapsed;
            }
        }

        private void Log(string line)
        {
            var t = _loadingClock.Elapsed;
            _logText.Append(string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2}  ", (int)t.TotalMinutes, t.Seconds, t.Milliseconds / 100)).AppendLine(line);
            _loadingLog.Text = _logText.ToString();
            _loadingLog.ScrollToEnd();
        }

        /// <summary>What this render computes, by the catalogue's names.</summary>
        private IEnumerable<string> Asked(AnalysisSettings s)
        {
            if (s.Stress) yield return Lang.T("Gerilme");
            if (s.StressModal) yield return Lang.T("Doğal frekanslar");
            if (s.Thermal) yield return Lang.T("Isınma");
            if (s.Aero) yield return Lang.T("Hava akışı");
            foreach (var k in ReportKinds.Where(k => s.Reports.Contains(k.Kind.ToString()))) yield return Lang.T(k.Title);
        }

        private static Border Chip(string text) => new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x8A, 0x8D, 0x98)), BorderThickness = new Thickness(1), Padding = new Thickness(8, 2, 8, 3),
            Margin = new Thickness(0, 0, 6, 6), Child = new TextBlock { Text = text, FontSize = 12, Foreground = Brushes.White },
        };

        /// <summary>The loading screen's log open from the start (snapshots).</summary>
        public void OpenLoadingLog() => _loadingLogCard.Visibility = Visibility.Visible;

        // ================================================================ the first render's choice

        /// <summary>
        /// [r-yukleme] Before a render that opens by itself: what to render, as the catalogue's ready-made choices, each starting
        /// the render; "Seçtiklerimle" renders what the catalogue on the left has ticked. The recorded run plays behind it.
        /// </summary>
        public void ShowChoice()
        {
            var card = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            card.Children.Add(new TextBlock { Text = Lang.T("Ne render edilsin?"), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            var grid = new UniformGrid { Columns = 2 };
            foreach (var (key, name, tip) in _presetInfo)
                grid.Children.Add(ChoiceButton(Lang.T(name), Lang.T(tip), () =>
                {
                    if (_presetActions.TryGetValue(key, out var apply)) apply();
                    _ = Render();
                }));
            grid.Children.Add(ChoiceButton(Lang.T("Seçtiklerimle"), string.Empty, () => _ = Render()));
            card.Children.Add(grid);
            var later = new Button { Content = Lang.T("Şimdi değil"), HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(12, 4, 12, 6), Margin = new Thickness(0, 10, 0, 0) };
            later.Click += (_, _) => _choice.Visibility = Visibility.Collapsed;
            card.Children.Add(later);
            _choice.Child = new Border
            {
                Background = Card, BorderBrush = Edge, BorderThickness = new Thickness(1), Child = card, MaxWidth = 640,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24),
            };
            _choice.Visibility = Visibility.Visible;
        }

        private static Button ChoiceButton(string name, string tip, Action click)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold });
            if (tip.Length > 0) text.Children.Add(new TextBlock { Text = tip, FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, Margin = new Thickness(0, 2, 0, 0) });
            var b = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 0, 8, 8) };
            b.Click += (_, _) => click();
            return b;
        }
    }
}
