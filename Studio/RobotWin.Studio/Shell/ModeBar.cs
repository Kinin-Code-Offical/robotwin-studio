using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Shell
{
    /// <summary>Live state of a stage shown on its button: a status line, a badge and whether it is running.</summary>
    public readonly struct RailStatus
    {
        public RailStatus(string text, RailSeverity severity = RailSeverity.None, bool live = false)
        {
            Text = text;
            Severity = severity;
            Live = live;
        }

        public string Text { get; }
        public RailSeverity Severity { get; }
        public bool Live { get; }
    }

    public enum RailSeverity
    {
        None,
        Ok,
        Warning,
        Error
    }

    /// <summary>
    /// [l11] The editors in the title bar: Devre, PCB, Kod, Parça, Montaj, Dünya as icons (the left rail that drew them as
    /// the steps of one pipeline is gone; the documents are in the project explorer), then the library and the help. The
    /// open editor stands in its own colour (Shell/StageColors.cs); a dot on an icon says its state (an error, a warning,
    /// pulsing while it runs) and its tooltip says it in words. Ctrl+1…7 as before.
    /// </summary>
    public sealed class ModeBar : StackPanel
    {
        private sealed class Mode
        {
            public string Key = string.Empty;
            public string Title = string.Empty;
            public string Hint = string.Empty;
            public Color Accent;
            public ActivatableGrid Host = null!;
            public Border Face = null!;
            public Icon Glyph = null!;
            public Ellipse Badge = null!;
            public RailStatus Current;
            public bool Editor;
        }

        private readonly List<Mode> _modes = new List<Mode>();
        private string _active = "home";

        public ModeBar()
        {
            Orientation = Orientation.Horizontal;
            VerticalAlignment = VerticalAlignment.Center;
            Add("schematic", "Devre", "I.Schematic", StageColors.Schematic, "Devre şeması (Ctrl+1)", true);
            Add("pcb", "PCB", "I.Pcb", StageColors.Pcb, "Baskı devre kartı (Ctrl+2)", true);
            Add("code", "Kod", "I.Chip", StageColors.Code, "Kartların yazılımı (Ctrl+3)", true);
            Add("model", "Parça", "I.Part", StageColors.Model, "Parça tasarımı (Ctrl+4)", true);
            Add("assembly", "Montaj", "I.Assembly", StageColors.Assembly, "Montaj: kartlar, parçalar ve bağlantılar bir arada (Ctrl+5)", true);
            Add("world", "Dünya", "I.World", StageColors.World, "Dünya: robotu bir ortamda deneyin (Ctrl+6)", true);
            var line = new Border { Width = 1, Height = 16, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            line.SetResourceReference(Border.BackgroundProperty, "B.Border");
            Children.Add(line);
            Add("library", "Kütüphane", "I.Library", Colors.Transparent, "Parçalar, modeller, ayak izleri (Ctrl+7)", false);
            Add("help", "Yardım", "I.Help", Colors.Transparent, "Kullanım kılavuzu, haberler ve güncellemeler (F1)", false);
            Themes.Changed += () =>
            {
                foreach (var m in _modes) Paint(m, false);
            };
        }

        /// <summary>Raised with the page key when an editor, the library or the help is clicked.</summary>
        public event Action<string>? Navigate;

        /// <summary>Supplies the live status of an editor (polled about twice a second).</summary>
        public Func<string, RailStatus>? StatusProvider { get; set; }

        /// <summary>[guide] The button of an editor (the first-robot guide outlines it).</summary>
        public FrameworkElement? StageElement(string key) => _modes.FirstOrDefault(m => m.Key == key)?.Face;

        /// <summary>The page shown: its button stands in its colour.</summary>
        public string Active
        {
            get => _active;
            set
            {
                _active = value;
                foreach (var m in _modes) Paint(m, false);
            }
        }

        private void Add(string key, string title, string icon, Color accent, string hint, bool editor)
        {
            var m = new Mode { Key = key, Title = title, Hint = Lang.T(hint), Accent = accent, Editor = editor };
            m.Host = new ActivatableGrid { Width = 32, Height = 32, Margin = new Thickness(1, 0, 1, 0), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = Lang.T(title) + " · " + m.Hint, Activate = () => Navigate?.Invoke(key) };
            m.Host.Describe(title, hint);
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(m.Host, true);
            m.Face = new Border { CornerRadius = new CornerRadius(6), Margin = new Thickness(2) };
            m.Glyph = new Icon { Size = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            m.Glyph.SetResourceReference(Icon.DataProperty, icon);
            m.Face.Child = m.Glyph;
            m.Host.Children.Add(m.Face);
            m.Badge = new Ellipse { Width = 7, Height = 7, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 3, 0), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            m.Badge.SetResourceReference(Shape.StrokeProperty, "B.Canvas");
            m.Badge.StrokeThickness = 1.5;
            m.Host.Children.Add(m.Badge);
            m.Host.MouseEnter += (_, _) => Paint(m, true);
            m.Host.MouseLeave += (_, _) => Paint(m, false);
            _modes.Add(m);
            Children.Add(m.Host);
            Paint(m, false);
        }

        private void Paint(Mode m, bool hover)
        {
            bool on = m.Key == _active;
            if (on && m.Editor)
            {
                m.Face.Background = new SolidColorBrush(Color.FromArgb(0x38, m.Accent.R, m.Accent.G, m.Accent.B));   // [palette] the open editor's own colour, tinted
                m.Glyph.Foreground = new SolidColorBrush(m.Accent);
            }
            else if (on)
            {
                m.Face.SetResourceReference(Border.BackgroundProperty, "B.Raised");
                m.Glyph.SetResourceReference(Icon.ForegroundProperty, "B.Text");
            }
            else
            {
                m.Face.SetResourceReference(Border.BackgroundProperty, hover ? "B.Hover" : "B.Transparent");
                m.Glyph.SetResourceReference(Icon.ForegroundProperty, hover ? "B.Text" : "B.TextMuted");
            }
        }

        /// <summary>Re-reads every editor's status from <see cref="StatusProvider"/>.</summary>
        public void Refresh()
        {
            if (StatusProvider == null) return;
            foreach (var m in _modes.Where(x => x.Editor))
            {
                RailStatus st;
                try
                {
                    st = StatusProvider(m.Key);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is NullReferenceException)
                {
                    continue;
                }

                if (st.Text == m.Current.Text && st.Severity == m.Current.Severity && st.Live == m.Current.Live) continue;
                m.Current = st;
                m.Host.ToolTip = Lang.T(m.Title) + " · " + m.Hint + (string.IsNullOrEmpty(st.Text) ? string.Empty : "\n" + Lang.T(st.Text));
                ShowBadge(m);
            }
        }

        private void ShowBadge(Mode m)
        {
            var st = m.Current;
            m.Badge.BeginAnimation(OpacityProperty, null);
            m.Badge.Opacity = 1;
            if (st.Live)
            {
                m.Badge.Fill = new SolidColorBrush(m.Accent);
                m.Badge.Visibility = Visibility.Visible;
                m.Badge.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
                return;
            }

            switch (st.Severity)
            {
                case RailSeverity.Error:
                    m.Badge.SetResourceReference(Shape.FillProperty, "B.Danger");
                    m.Badge.Visibility = Visibility.Visible;
                    break;
                case RailSeverity.Warning:
                    m.Badge.SetResourceReference(Shape.FillProperty, "B.Warning");
                    m.Badge.Visibility = Visibility.Visible;
                    break;
                default:
                    m.Badge.Visibility = Visibility.Collapsed;
                    break;
            }
        }

        /// <summary>A dot on the library or the help (the help: an update or unread news).</summary>
        public void SetToolBadge(string key, bool on)
        {
            var m = _modes.FirstOrDefault(x => x.Key == key);
            if (m == null) return;
            m.Badge.SetResourceReference(Shape.FillProperty, "B.Accent");
            m.Badge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
