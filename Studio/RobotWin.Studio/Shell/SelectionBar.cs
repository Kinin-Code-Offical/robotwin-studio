using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RobotWin.Studio.Shell
{
    /// <summary>[secim-cubugu] One button of a selection bar: its icon, its name with its keys, what it does.</summary>
    public sealed record SelectionAction(string Icon, string Tip, Action Run);

    /// <summary>
    /// [secim-cubugu] A small toolbar beside what is picked, the same in every editor (the sheet, the board, the world): what
    /// is done most to a selection, where the eye already is. It is there only while something is picked; the page says what
    /// its buttons are and where the selection stands.
    /// </summary>
    public sealed class SelectionBar : Border
    {
        private readonly StackPanel _row = new StackPanel { Orientation = Orientation.Horizontal };
        private readonly TranslateTransform _at = new TranslateTransform();
        private Rect? _wanted;
        private bool _queued;
        private string _shape = string.Empty;

        public SelectionBar()
        {
            Visibility = Visibility.Collapsed;
            CornerRadius = new CornerRadius(4);
            Padding = new Thickness(2);
            BorderThickness = new Thickness(1);
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            SetResourceReference(BackgroundProperty, "B.Overlay");
            SetResourceReference(BorderBrushProperty, "B.BorderStrong");
            RenderTransform = _at;
            Child = _row;
        }

        /// <summary>The view it lies over, and what in it must stay uncovered (the tool strips), in the view's coordinates.</summary>
        public FrameworkElement? View { get; set; }

        public Func<IEnumerable<Rect>> Obstacles { get; set; } = () => Array.Empty<Rect>();

        /// <summary>The buttons for the selection now (asked for when the selection's kind changes).</summary>
        public Func<IReadOnlyList<SelectionAction>>? Actions { get; set; }

        public int Buttons => _row.Children.Count;

        public void SetActions(IReadOnlyList<SelectionAction> actions)
        {
            string shape = string.Join("|", actions.Select(a => a.Icon + a.Tip));
            if (shape == _shape && _row.Children.Count == actions.Count)
            {
                for (int i = 0; i < actions.Count; i++) _row.Children[i].SetValue(TagProperty, actions[i].Run);   // the same buttons, for what is picked now
                return;
            }

            _shape = shape;
            _row.Children.Clear();
            foreach (var a in actions)
            {
                var glyph = new Theme.Icon { Size = 13 };
                glyph.SetResourceReference(Theme.Icon.DataProperty, a.Icon);
                var b = new Button { Width = 26, Height = 26, Content = glyph, ToolTip = Lang.T(a.Tip), Tag = a.Run };   // reachable by Tab, as every control
                b.SetResourceReference(StyleProperty, "Btn.Icon");
                System.Windows.Automation.AutomationProperties.SetName(b, Lang.T(a.Tip));
                b.Click += (_, _) => (b.Tag as Action)?.Invoke();
                _row.Children.Add(b);
            }
        }

        /// <summary>
        /// The selection stands here in the view (null: nothing picked, or the bar would be in the way). Called from the view's
        /// drawing: while the bar is up it follows at once, and it comes and goes after the drawing.
        /// </summary>
        public void Follow(Rect? selection)
        {
            _wanted = selection;
            if (selection is { } r && Visibility == Visibility.Visible && !_queued) Place(r);
            else if (selection == null != (Visibility != Visibility.Visible)) Queue();
        }

        /// <summary>What is picked changed: its buttons may be others.</summary>
        public void Refresh() => Queue();

        private void Queue()
        {
            if (_queued) return;
            _queued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _queued = false;
                if (_wanted is not { } r)
                {
                    Visibility = Visibility.Collapsed;
                    return;
                }

                if (Actions != null) SetActions(Actions());
                if (_row.Children.Count == 0)
                {
                    Visibility = Visibility.Collapsed;
                    return;
                }

                Visibility = Visibility.Visible;
                Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Place(r);
            }), DispatcherPriority.Loaded);
        }

        private void Place(Rect r)
        {
            if (View is not { } view) return;
            const double gap = 10;
            var d = DesiredSize;
            // (a selection scrolled out of the view takes its bar along)
            bool seen = r.Right > 0 && r.Bottom > 0 && r.Left < view.ActualWidth && r.Top < view.ActualHeight;
            Opacity = seen ? 1 : 0;
            IsHitTestVisible = seen;
            double y = r.Top - d.Height - gap;
            if (y < 4) y = r.Bottom + gap;                                    // no room over it: under it
            if (y + d.Height > view.ActualHeight - 4) y = Math.Max(4, r.Top + gap);   // nor there (it fills the view): inside its top edge
            var at = Beside(new Rect(Clamp(r.Left + r.Width / 2 - d.Width / 2, 4, view.ActualWidth - d.Width - 4), y, d.Width, d.Height), Obstacles(), new Size(view.ActualWidth, view.ActualHeight));
            _at.X = Math.Round(at.X);
            _at.Y = Math.Round(at.Y);
        }

        private static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(Math.Max(lo, hi), v));

        /// <summary>A box moved off the strips it would stand on: to the right of a strip, else to its left, else below it.</summary>
        public static Point Beside(Rect box, IEnumerable<Rect> obstacles, Size view)
        {
            var strips = obstacles.ToList();
            for (int pass = 0; pass < 3; pass++)
            {
                bool moved = false;
                foreach (var r in strips)
                {
                    if (!box.IntersectsWith(r)) continue;
                    if (r.Right + 6 + box.Width <= view.Width - 4) box.X = r.Right + 6;
                    else if (r.Left - box.Width - 6 >= 4) box.X = r.Left - box.Width - 6;
                    else box.Y = Math.Min(view.Height - box.Height - 4, r.Bottom + 6);
                    moved = true;
                }

                if (!moved) break;
            }

            return box.TopLeft;
        }

        /// <summary>The page's shown overlays (its tool strips) as rectangles in a view's own coordinates.</summary>
        public static IEnumerable<Rect> StripsOver(OverlayHost? host, FrameworkElement view)
        {
            if (host == null) yield break;
            foreach (var o in host.Overlays)
            {
                if (!o.IsVisible || o.ActualWidth <= 0 || o.FindCommonVisualAncestor(view) == null) continue;   // (a torn-off one is in a window of its own)
                yield return new Rect(o.TranslatePoint(new Point(0, 0), view), new Size(o.ActualWidth, o.ActualHeight));
            }
        }
    }
}
