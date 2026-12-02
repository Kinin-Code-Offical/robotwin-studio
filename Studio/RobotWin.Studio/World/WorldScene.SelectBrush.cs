using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [fir-secim] The selection brush: C puts a circle under the pointer; dragging it with the left button adds every
    /// object whose middle it passes over to the selection (with Ctrl, takes them out of it), so scattered parts are
    /// picked without a rectangle catching what lies between them. [ ] and Shift+wheel size the circle as they size the
    /// other brushes; Esc or a right-click puts it away.
    /// </summary>
    public sealed partial class WorldScene
    {
        private bool _selectBrush;
        private bool _selectBrushDown;
        private bool _selectBrushRemove;
        private Ellipse? _selectCircle;

        /// <summary>The selection brush's radius on screen (px).</summary>
        public double SelectBrushRadius { get; set; } = 40;

        public bool SelectBrushOn
        {
            get => _selectBrush;
            set
            {
                if (value) OtherBrushesOff(select: true);   // one brush at a time
                _selectBrush = value;
                _selectBrushDown = false;
                if (_selectCircle == null)
                {
                    _selectCircle = new Ellipse
                    {
                        StrokeThickness = 1, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                        Stroke = new SolidColorBrush(Color.FromRgb(0x6E, 0x9B, 0xFF)), Fill = new SolidColorBrush(Color.FromArgb(0x18, 0x6E, 0x9B, 0xFF)),
                    };
                    Children.Add(_selectCircle);
                }

                _selectCircle.Visibility = value && IsMouseOver ? Visibility.Visible : Visibility.Collapsed;
                if (value) PlaceSelectCircle(Mouse.GetPosition(this));
                Cursor = value ? Cursors.Cross : null;
                UpdateHint();
            }
        }

        private void PlaceSelectCircle(Point p)
        {
            if (_selectCircle == null) return;
            double r = SelectBrushRadius;
            _selectCircle.Width = _selectCircle.Height = 2 * r;
            _selectCircle.Margin = new Thickness(p.X - r, p.Y - r, 0, 0);
            if (_selectBrush) _selectCircle.Visibility = Visibility.Visible;
        }

        /// <summary>A left press with the brush on starts painting the selection (Ctrl: taking out); true when it did.</summary>
        private bool SelectBrushDown(MouseButtonEventArgs e, Point p)
        {
            if (!_selectBrush) return false;
            if (e.ChangedButton == MouseButton.Right)
            {
                SelectBrushOn = false;   // a right-click puts it away
                return true;
            }

            if (e.ChangedButton != MouseButton.Left) return false;
            _selectBrushDown = true;
            _selectBrushRemove = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            CaptureMouse();
            PaintSelection(p);
            return true;
        }

        private bool SelectBrushMove(Point p)
        {
            if (!_selectBrush) return false;
            PlaceSelectCircle(p);
            if (_selectBrushDown) PaintSelection(p);
            return _selectBrushDown;
        }

        private bool SelectBrushUp()
        {
            if (!_selectBrushDown) return false;
            _selectBrushDown = false;
            ReleaseMouseCapture();
            return true;
        }

        /// <summary>A stroke of the brush across the view in fractions of it (0–1), as if dragged (the snapshot's --fault select-brush).</summary>
        public void BrushStrokeFraction(double x0, double y0, double x1, double y1)
        {
            SelectBrushOn = true;
            _selectBrushRemove = false;
            for (int i = 0; i <= 20; i++)
            {
                var p = new Point((x0 + (x1 - x0) * i / 20) * ActualWidth, (y0 + (y1 - y0) * i / 20) * ActualHeight);
                PaintSelection(p);
                PlaceSelectCircle(p);
            }
        }

        /// <summary>[fir-isi] The objects a brush's circle would pass over along a line across the view (fractions of it), for the snapshot.</summary>
        public List<string> ObjectsAcross(double x0, double y0, double x1, double y1)
        {
            var all = new List<string>();
            for (int i = 0; i <= 20; i++)
            {
                var p = new Point((x0 + (x1 - x0) * i / 20) * ActualWidth, (y0 + (y1 - y0) * i / 20) * ActualHeight);
                foreach (var id in ObjectsWithin(p, HeatBrushRadius))
                    if (!all.Contains(id, StringComparer.OrdinalIgnoreCase)) all.Add(id);
            }

            return all;
        }

        /// <summary>The objects under the circle join the selection (or leave it); the selection's order is kept.</summary>
        private void PaintSelection(Point p)
        {
            var under = ObjectsWithin(p, SelectBrushRadius);
            if (under.Count == 0) return;
            var now = SelectedAll.ToList();
            var next = _selectBrushRemove
                ? now.Where(id => !under.Contains(id, StringComparer.OrdinalIgnoreCase)).ToList()
                : now.Concat(under).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (next.SequenceEqual(now, StringComparer.OrdinalIgnoreCase)) return;
            SelectMany(next);
        }

        /// <summary>The objects shown in the view whose middle projects within a circle on screen, nearest first.</summary>
        private List<string> ObjectsWithin(Point centre, double radius)
        {
            var found = new List<(string Id, double Depth)>();
            if (World == null) return new List<string>();
            foreach (var it in _items.Values)
            {
                if (EditorHidden(it.Object) || it.Visual.Content == null) continue;
                var b = it.Visual.Content.Bounds;
                if (b.IsEmpty) continue;
                var mid = it.Visual.Transform.Transform(new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2));
                var (screen, depth, visible) = Project(mid);
                if (visible && (screen - centre).Length <= radius) found.Add((it.Object.Id, depth));
            }

            return found.OrderBy(f => f.Depth).Select(f => f.Id).ToList();
        }
    }
}
