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
    /// direction is enough: no aiming at a small row, the hand learns where each item is. Drawn flat over the host panel,
    /// the first item at the top and the rest round clockwise.
    /// </summary>
    public sealed class PieMenu
    {
        private const double Radius = 96, DeadZone = 22;
        private readonly Panel _host;
        private readonly List<(string Label, Action Do)> _items = new List<(string, Action)>();
        private readonly Canvas _canvas = new Canvas { IsHitTestVisible = false };
        private readonly List<Border> _slices = new List<Border>();
        private Point _centre;
        private int _hot = -1;

        public PieMenu(Panel host) => _host = host;

        public bool IsOpen { get; private set; }

        /// <summary>Raised when it closes (whatever closed it).</summary>
        public event Action? Closed;

        public PieMenu Add(string label, Action action)
        {
            _items.Add((label, action));
            return this;
        }

        /// <summary>Opens round a point of the host (the pointer where the key went down).</summary>
        public void Open(Point centre)
        {
            if (IsOpen || _items.Count == 0) return;
            _centre = centre;
            _hot = -1;
            _canvas.Children.Clear();
            _slices.Clear();
            var hub = new Border { Width = 2 * DeadZone, Height = 2 * DeadZone, CornerRadius = new CornerRadius(DeadZone), BorderThickness = new Thickness(1) };
            hub.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            hub.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            Canvas.SetLeft(hub, centre.X - DeadZone);
            Canvas.SetTop(hub, centre.Y - DeadZone);
            _canvas.Children.Add(hub);
            for (int i = 0; i < _items.Count; i++)
            {
                var label = new TextBlock { Text = Lang.T(_items[i].Label), FontSize = TypeScale.Body };
                label.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                var slice = new Border { Child = label, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(10, 4, 10, 4) };
                slice.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
                slice.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
                slice.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double a = AngleOf(i);
                Canvas.SetLeft(slice, centre.X + Radius * Math.Cos(a) - slice.DesiredSize.Width / 2);
                Canvas.SetTop(slice, centre.Y + Radius * Math.Sin(a) - slice.DesiredSize.Height / 2);
                _slices.Add(slice);
                _canvas.Children.Add(slice);
            }

            _host.Children.Add(_canvas);
            Panel.SetZIndex(_canvas, 2000);
            _host.MouseMove += OnMove;
            _host.PreviewMouseDown += OnClick;
            IsOpen = true;
        }

        /// <summary>Lights the item in a direction (the snapshot's pointer, which does not move).</summary>
        public void LightToward(Vector offset) => Light(ItemAt(offset, _items.Count));

        /// <summary>Closes it, doing the lit item when asked.</summary>
        public void Close(bool run)
        {
            if (!IsOpen) return;
            IsOpen = false;
            _host.MouseMove -= OnMove;
            _host.PreviewMouseDown -= OnClick;
            _host.Children.Remove(_canvas);
            Closed?.Invoke();
            if (run && _hot >= 0) _items[_hot].Do();
        }

        /// <summary>The item in a direction from the centre (screen y down), or -1 inside the dead zone.</summary>
        public static int ItemAt(Vector offset, int count)
        {
            if (count == 0 || offset.Length < DeadZone) return -1;
            double step = 2 * Math.PI / count;
            double a = Math.Atan2(offset.Y, offset.X) + Math.PI / 2;   // 0 at the top, clockwise
            a = (a % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);
            return (int)Math.Round(a / step) % count;
        }

        private double AngleOf(int i) => -Math.PI / 2 + i * 2 * Math.PI / _items.Count;

        private void OnMove(object sender, MouseEventArgs e) => Light(ItemAt(e.GetPosition(_host) - _centre, _items.Count));

        private void OnClick(object sender, MouseButtonEventArgs e)
        {
            Light(ItemAt(e.GetPosition(_host) - _centre, _items.Count));
            Close(e.ChangedButton == MouseButton.Left);
            e.Handled = true;
        }

        private void Light(int hot)
        {
            if (hot == _hot) return;
            _hot = hot;
            for (int i = 0; i < _slices.Count; i++)
                _slices[i].SetResourceReference(Border.BackgroundProperty, i == hot ? "B.AccentSoft" : "B.Overlay");
        }
    }
}
