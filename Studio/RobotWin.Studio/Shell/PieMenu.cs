using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [men-pasta] A pie menu: held down on its key, its items stand round the pointer, the one in the pointer's direction
    /// lit; letting the key go (or a click) does that one, letting it go in the middle does nothing, Esc closes it. The
    /// direction is enough: no aiming at a small row, the hand learns where each item is. [parca-pasta] A tap of the key
    /// leaves it open for a click or a number key (as the keypad lies: 8 is the top, 6 the right). Each item has its icon
    /// and the key that does it without the menu. Drawn flat over the host panel, the first item at the top and the rest
    /// round clockwise; near the view's edge the whole of it moves in.
    /// </summary>
    public sealed class PieMenu
    {
        private const double Radius = 84, DeadZone = PieLayout.DeadZone, TapMs = 300;

        private sealed record Item(string Label, Action Do, Geometry? Icon, string? Keys);

        private readonly Panel _host;
        private readonly List<Item> _items = new List<Item>();
        private readonly Canvas _canvas = new Canvas { IsHitTestVisible = false };
        private readonly List<(Border Pill, Rect At)> _slices = new List<(Border, Rect)>();
        private readonly Border _needle = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4) };
        private Point _pressed, _centre;
        private long _opened;
        private int _hot = -1;

        public PieMenu(Panel host)
        {
            _host = host;
            _needle.SetResourceReference(Border.BackgroundProperty, "B.Accent");
        }

        public bool IsOpen { get; private set; }

        /// <summary>[tekerlek-beklemez] One of them is open: a press belongs to it.</summary>
        public static bool AnyOpen { get; private set; }

        /// <summary>Raised when it closes (whatever closed it).</summary>
        public event Action? Closed;

        /// <param name="label">What it does, in Turkish (the language packs' key).</param>
        /// <param name="action">Run when it is chosen.</param>
        /// <param name="icon">The resource of its icon, looked up in the host.</param>
        /// <param name="keys">The key that does the same without the menu.</param>
        public PieMenu Add(string label, Action action, string? icon = null, string? keys = null)
        {
            _items.Add(new Item(label, action, icon == null ? null : _host.TryFindResource(icon) as Geometry, keys));
            return this;
        }

        /// <summary>Opens round a point of the host (the pointer where the key went down).</summary>
        public void Open(Point centre)
        {
            if (IsOpen || _items.Count == 0) return;
            _pressed = _centre = centre;
            _opened = Environment.TickCount64;
            _hot = -1;
            _canvas.Children.Clear();
            _slices.Clear();
            var all = new Rect(centre.X - DeadZone, centre.Y - DeadZone, 2 * DeadZone, 2 * DeadZone);
            for (int i = 0; i < _items.Count; i++)
            {
                var pill = Pill(_items[i]);
                pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double w = pill.DesiredSize.Width, h = pill.DesiredSize.Height, a = AngleOf(i), side = Math.Cos(a);
                // one beside the middle begins where the circle is, whatever its name's length; one above or below stands over it
                double x = centre.X + Radius * side - (side > 0.2 ? 0 : side < -0.2 ? w : w / 2);
                var at = new Rect(x, centre.Y + Radius * Math.Sin(a) - h / 2, w, h);
                _slices.Add((pill, at));
                all.Union(at);
            }

            // whole in the view: what stands out of it on a side brings all of it in
            double Inward(double from, double to, double size) => to - from > size - 8 ? 0 : from < 4 ? 4 - from : to > size - 4 ? size - 4 - to : 0;
            var shift = new Vector(Inward(all.Left, all.Right, _host.ActualWidth), Inward(all.Top, all.Bottom, _host.ActualHeight));
            _centre += shift;
            var hub = new Border { Width = 2 * DeadZone, Height = 2 * DeadZone, CornerRadius = new CornerRadius(DeadZone), BorderThickness = new Thickness(1) };
            hub.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            hub.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            Put(hub, _centre.X - DeadZone, _centre.Y - DeadZone);
            _needle.Visibility = Visibility.Hidden;
            Put(_needle, _centre.X, _centre.Y);
            for (int i = 0; i < _slices.Count; i++)
            {
                var (pill, at) = _slices[i];
                at.Offset(shift);
                _slices[i] = (pill, at);
                Put(pill, at.X, at.Y);
            }

            _host.Children.Add(_canvas);
            Panel.SetZIndex(_canvas, 2000);
            _host.MouseMove += OnMove;
            _host.PreviewMouseDown += OnClick;
            IsOpen = AnyOpen = true;

            void Put(UIElement e, double x, double y)
            {
                Canvas.SetLeft(e, x);
                Canvas.SetTop(e, y);
                _canvas.Children.Add(e);
            }
        }

        private static Border Pill(Item item)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (item.Icon != null) row.Children.Add(new Theme.Icon { Data = item.Icon, Size = 15, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(Text(item.Label, "B.Text", 0));
            if (item.Keys != null) row.Children.Add(Text(item.Keys, "B.TextMuted", 12));
            row.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "B.Text");
            // the light of the one chosen is a layer of its own: the colour is thin, and over a pale part the name went with it
            var light = new Border { Child = row, CornerRadius = new CornerRadius(3), Padding = new Thickness(10, 4, 10, 4) };
            var pill = new Border { Child = light, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
            pill.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            pill.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            return pill;

            static TextBlock Text(string text, string brush, double left)
            {
                var t = new TextBlock { Text = Lang.T(text), FontSize = TypeScale.Body, Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                t.SetResourceReference(TextBlock.ForegroundProperty, brush);
                return t;
            }
        }

        /// <summary>Lights the item in a direction (the snapshot's pointer, which does not move).</summary>
        public void LightToward(Vector offset) => Light(PieLayout.ItemAt(offset.X, offset.Y, _items.Count), offset);

        /// <summary>Its key was let go: the lit item is done; after a tap with none lit it stays open.</summary>
        public void LetGo()
        {
            if (_hot < 0 && Environment.TickCount64 - _opened < TapMs) return;
            Close(true);
        }

        /// <summary>A key while it is open: a number does the item that lies there, Esc closes it; the rest is swallowed.</summary>
        public void Press(Key key)
        {
            if (key == Key.Escape)
            {
                Close(false);
                return;
            }

            int digit = key >= Key.D1 && key <= Key.D9 ? key - Key.D0 : key >= Key.NumPad1 && key <= Key.NumPad9 ? key - Key.NumPad0 : 0;
            int i = PieLayout.ItemOn(digit, _items.Count);
            if (i < 0) return;
            _hot = i;
            Close(true);
        }

        /// <summary>Closes it, doing the lit item when asked.</summary>
        public void Close(bool run)
        {
            if (!IsOpen) return;
            IsOpen = AnyOpen = false;
            _host.MouseMove -= OnMove;
            _host.PreviewMouseDown -= OnClick;
            _host.Children.Remove(_canvas);
            Closed?.Invoke();
            if (run && _hot >= 0) _items[_hot].Do();
        }

        private double AngleOf(int i) => -Math.PI / 2 + i * 2 * Math.PI / _items.Count;

        /// <summary>The item under the pointer, else the one in its direction from where the key went down.</summary>
        private void Follow(Point p)
        {
            int on = _slices.FindIndex(s => s.At.Contains(p));
            var offset = p - (on >= 0 ? _centre : _pressed);
            Light(on >= 0 ? on : PieLayout.ItemAt(offset.X, offset.Y, _items.Count), offset);
        }

        private void OnMove(object sender, MouseEventArgs e) => Follow(e.GetPosition(_host));

        private void OnClick(object sender, MouseButtonEventArgs e)
        {
            Follow(e.GetPosition(_host));
            Close(e.ChangedButton == MouseButton.Left);
            e.Handled = true;
        }

        private void Light(int hot, Vector toward)
        {
            _needle.Visibility = hot >= 0 ? Visibility.Visible : Visibility.Hidden;
            if (toward.Length > 0)
            {
                toward.Normalize();
                Canvas.SetLeft(_needle, _centre.X + toward.X * (DeadZone - 7) - 4);
                Canvas.SetTop(_needle, _centre.Y + toward.Y * (DeadZone - 7) - 4);
            }

            if (hot == _hot) return;
            _hot = hot;
            for (int i = 0; i < _slices.Count; i++)
            {
                var (pill, _) = _slices[i];
                var light = (Border)pill.Child;
                if (i == hot) light.SetResourceReference(Border.BackgroundProperty, "B.AccentSoft");
                else light.ClearValue(Border.BackgroundProperty);
                pill.SetResourceReference(Border.BorderBrushProperty, i == hot ? "B.Accent" : "B.BorderStrong");
            }
        }
    }
}
