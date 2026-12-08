using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [men-mini] A small toolbar under the selection's label in the view: what is done most to a picked part, where the
    /// eye already is (frame it, duplicate it, fix it to what it stands on, switch it off, join it to another, delete it).
    /// Each button only names its action; the page does it (<see cref="MiniBarAction"/>) as its keys do. It goes while the
    /// world runs, while dragging and with the label (the view's overlay menu).
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly Border _miniBar = new Border
        {
            Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(4), Padding = new Thickness(2),
            BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };

        private readonly TranslateTransform _miniBarAt = new TranslateTransform();

        private bool _chromeHidden;

        /// <summary>[men-pasta] The selection's label and toolbar out of the way (a pie menu is open over them).</summary>
        public bool SelectionChromeHidden
        {
            get => _chromeHidden;
            set
            {
                if (_chromeHidden == value) return;
                _chromeHidden = value;
                PlaceTechLabel();
            }
        }

        /// <summary>A mini toolbar button was pressed: "frame", "duplicate", "fix", "active", "joint" or "delete".</summary>
        public event Action<string>? MiniBarAction;

        private void InitMiniBar()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            void Add(string action, string icon, string tip)
            {
                var glyph = new Theme.Icon { Size = 13 };
                glyph.SetResourceReference(Theme.Icon.DataProperty, icon);
                var b = new Button { Width = 26, Height = 26, Content = glyph, ToolTip = Lang.T(tip) };   // reachable by Tab, as every control
                b.SetResourceReference(FrameworkElement.StyleProperty, "Btn.Icon");
                System.Windows.Automation.AutomationProperties.SetName(b, Lang.T(tip));
                b.Click += (_, _) => MiniBarAction?.Invoke(action);
                row.Children.Add(b);
            }

            Add("frame", "I.FitSelection", "Sığdır (F)");
            Add("duplicate", "I.Layers", "Çoğalt (Ctrl+D)");
            Add("fix", "I.Pin", "Sabitle / serbest bırak");
            Add("active", "I.Eye", "Etkinleştir / devre dışı bırak (Alt+Shift+A)");
            Add("joint", "I.Joint", "Başka bir nesneye bağla (B)");
            Add("delete", "I.Delete", "Sil (Del)");
            _miniBar.Child = row;
            _miniBar.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            _miniBar.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            _miniBar.RenderTransform = _miniBarAt;
            Children.Add(_miniBar);
            Panel.SetZIndex(_miniBar, 1001);
        }

        /// <summary>Under the label (at its left edge), or hidden when the label is, the world runs or a part is dragged.</summary>
        private void PlaceMiniBar(double x, double y, double labelHeight, bool shown)
        {
            if (!shown || ReadOnly || Selected == null || _drag != null || Session is { State: not Simulation.SimState.Stopped })
            {
                _miniBar.Visibility = Visibility.Collapsed;
                return;
            }

            _miniBar.Visibility = Visibility.Visible;
            _miniBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var d = _miniBar.DesiredSize;
            double top = y + labelHeight + 4;
            if (top + d.Height > ActualHeight - 4) top = y - d.Height - 4;   // no room under the label: above it
            double bx = Math.Max(4, Math.Min(ActualWidth - d.Width - 4, x)), by = Math.Max(4, top);
            (bx, by) = BesideOverlays(bx, by, d);   // [dunya-duzenleme] not under a tool strip
            _miniBarAt.X = Math.Round(bx);
            _miniBarAt.Y = Math.Round(by);
        }
    }
}
