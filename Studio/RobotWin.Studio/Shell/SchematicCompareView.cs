using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotWin.Studio.Editor;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b56-arayuz-kucukler] Two versions of a schematic drawn side by side, the old one on the left. What only the old one has is
    /// marked red (−), what only the new one has green (+), a part that changed amber (~) on both. The two move together: the wheel zooms where
    /// the mouse is, a drag moves, a double click or Home fits; the arrows, + and − do the same from the keyboard.
    /// </summary>
    internal sealed class SchematicCompareView : DockPanel
    {
        private const double Unit = 20;   // pixels a grid step in the kept drawings
        private readonly Schematic _old, _new;
        private readonly SchematicMarks _marks;
        private readonly Pane _left, _right;
        private double _scale;
        private Vector _offset;

        public SchematicCompareView(Schematic old, Schematic now, string oldLabel, string newLabel)
        {
            _old = old;
            _new = now;
            _marks = ProjectDiff.Marks(old, now, Workspace.Current.Library);
            _left = new Pane(this, oldLabel);
            _right = new Pane(this, newLabel);

            var head = new Grid { Margin = new Thickness(0, 8, 0, 6) };
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 2; i++)
            {
                var t = new TextBlock { Text = i == 0 ? oldLabel : newLabel, FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(t, i);
                head.Children.Add(t);
            }

            var key = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(key, 1);
            foreach (var (sign, brush, text, n) in new[]
            {
                ("−", "B.Danger", "Çıkarılan", _marks.Removed.Count), ("+", "B.Success", "Eklenen", _marks.Added.Count), ("~", "B.Warning", "Değişen", _marks.Changed.Count),
            })
            {
                var s = new TextBlock { Text = sign, FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(14, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                s.SetResourceReference(TextBlock.ForegroundProperty, brush);
                key.Children.Add(s);
                key.Children.Add(new TextBlock { Text = Lang.T(text) + " " + n.ToString(Lang.Culture), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            }

            head.Children.Add(key);

            // the sheets of both, by their identity; one sheet needs no list
            var sheets = new List<(string? Uid, string Name)> { (null, "/") };
            foreach (var s in old.Sheets.Concat(now.Sheets))
                if (sheets.All(x => x.Uid != s.Uid)) sheets.Add((s.Uid, (now.FindSheet(s.Uid) != null ? now : old).SheetPath(s.Uid)));
            if (sheets.Count > 1)
            {
                var pick = new ComboBox { MinWidth = 140, Margin = new Thickness(18, 0, 0, 0), ItemsSource = sheets.Select(s => s.Name).ToList() };
                System.Windows.Automation.AutomationProperties.SetName(pick, Lang.T("Sayfa"));
                Lang.SetKeep(pick, true);
                bool Differs(string? uid) => _marks.Removed.Concat(_marks.Added).Concat(_marks.Changed.Select(c => (object)c.New)).Any(o => Schematic.SameSheet(Schematic.SheetOf(o), uid));
                pick.SelectionChanged += (_, _) => Show(sheets[Math.Max(0, pick.SelectedIndex)].Uid);
                pick.SelectedIndex = Math.Max(0, sheets.FindIndex(s => Differs(s.Uid)));   // the first that is not the same
                key.Children.Add(pick);
            }
            else Show(null);

            SetDock(head, Dock.Top);
            Children.Add(head);
            var panes = new Grid();
            panes.ColumnDefinitions.Add(new ColumnDefinition());
            panes.ColumnDefinitions.Add(new ColumnDefinition());
            _right.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(_right, 1);
            panes.Children.Add(_left);
            panes.Children.Add(_right);
            Children.Add(panes);
            panes.SizeChanged += (_, _) => Fit();
        }

        /// <summary>What is marked, for the self-test: how many of each the two panes show on the sheet in sight.</summary>
        internal (int Left, int Right) Marked => (_left.MarkCount, _right.MarkCount);

        private void Show(string? sheet)
        {
            _left.Draw(_old, sheet, _marks.Removed, _marks.Changed.Select(c => c.Old));
            _right.Draw(_new, sheet, _marks.Added, _marks.Changed.Select(c => c.New));
            Fit();
        }

        /// <summary>Both drawings whole in their panes, a grid point at the same place in each.</summary>
        private void Fit()
        {
            double w = _left.ActualWidth, h = _left.ActualHeight;
            var all = Rect.Union(_left.Ink, _right.Ink);
            if (w < 1 || h < 1 || all.IsEmpty || all.Width < 1e-6 || all.Height < 1e-6) return;
            _scale = Math.Min(60, Math.Min((w - 48) / all.Width, (h - 32) / all.Height));
            _offset = new Vector(w / 2 - _scale * (all.X + all.Width / 2), h / 2 - _scale * (all.Y + all.Height / 2));
            Redraw();
        }

        private void Zoom(double by, Point at)
        {
            double to = Math.Max(1, Math.Min(80, _scale * by));
            _offset = (Vector)at - ((Vector)at - _offset) * (to / _scale);
            _scale = to;
            Redraw();
        }

        private void Move(Vector by)
        {
            _offset += by;
            Redraw();
        }

        private void Redraw()
        {
            _left.InvalidateVisual();
            _right.InvalidateVisual();
        }

        private sealed class Pane : FrameworkElement
        {
            private readonly SchematicCompareView _view;
            private readonly List<(Rect Box, IReadOnlyList<Point>? Path, bool Changed)> _marks = new List<(Rect, IReadOnlyList<Point>?, bool)>();
            private DrawingGroup? _drawing;
            private Vector _origin;
            private Point? _grab;
            private bool _old;

            public Pane(SchematicCompareView view, string label)
            {
                _view = view;
                ClipToBounds = true;
                Focusable = true;
                Cursor = Cursors.Hand;
                System.Windows.Automation.AutomationProperties.SetName(this, label);
                WhileShown.Theme(this, () => Again?.Invoke());
            }

            private Action? Again { get; set; }

            public int MarkCount => _marks.Count;

            /// <summary>What is drawn, in grid steps.</summary>
            public Rect Ink { get; private set; } = Rect.Empty;

            public void Draw(Schematic doc, string? sheet, IEnumerable<object> apart, IEnumerable<SchematicPart> changed)
            {
                _old = ReferenceEquals(this, _view._left);
                var lib = Workspace.Current.Library;
                var canvas = new SchematicCanvas(live: false) { Document = doc };
                canvas.PictureOf(sheet);
                _drawing = canvas.RenderSheet(out _, Unit, clearBackground: true);
                _origin = canvas.SheetOrigin;
                var ink = _drawing.Bounds;
                Ink = ink.IsEmpty ? Rect.Empty : new Rect((ink.X - _origin.X) / Unit, (ink.Y - _origin.Y) / Unit, ink.Width / Unit, ink.Height / Unit);
                _marks.Clear();
                foreach (var (item, isChange) in apart.Select(o => (o, false)).Concat(changed.Select(p => ((object)p, true))).Where(x => Schematic.SameSheet(Schematic.SheetOf(x.Item1), sheet)))
                {
                    if (item is SchematicWire w)
                    {
                        _marks.Add((Rect.Empty, w.Points.Select(p => new Point(p.X, p.Y)).ToList(), isChange));
                        continue;
                    }

                    if (SchematicEditing.ItemBounds(item, lib) is not { } b) continue;
                    double grow = item is NetLabel ? 0.8 : 0.4;
                    _marks.Add((new Rect(b.MinX - grow, b.MinY - grow, b.Width + 2 * grow, b.Height + 2 * grow), null, isChange));
                }

                Again = () =>   // the ink follows the theme
                {
                    canvas.PictureOf(sheet);
                    _drawing = canvas.RenderSheet(out _, Unit, clearBackground: true);
                    InvalidateVisual();
                };
                InvalidateVisual();
            }

            protected override void OnRender(DrawingContext dc)
            {
                var box = new Rect(RenderSize);
                dc.DrawRectangle(new SolidColorBrush(CanvasColors.Paper), null, box);
                if (_drawing != null && _view._scale > 0)
                {
                    double k = _view._scale / Unit;
                    dc.PushTransform(new MatrixTransform(k, 0, 0, k, _view._offset.X - k * _origin.X, _view._offset.Y - k * _origin.Y));
                    dc.DrawDrawing(_drawing);
                    dc.Pop();
                    foreach (var (at, path, changed) in _marks)
                    {
                        var ink = ((SolidColorBrush)FindResource(changed ? "B.Warning" : _old ? "B.Danger" : "B.Success")).Color;
                        var over = new SolidColorBrush(Color.FromArgb(0x70, ink.R, ink.G, ink.B));
                        Point On(double x, double y) => new Point(x * _view._scale + _view._offset.X, y * _view._scale + _view._offset.Y);
                        if (path != null)
                        {
                            var pen = new Pen(over, 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                            for (int i = 1; i < path.Count; i++) dc.DrawLine(pen, On(path[i - 1].X, path[i - 1].Y), On(path[i].X, path[i].Y));
                            continue;
                        }

                        var r = new Rect(On(at.Left, at.Top), On(at.Right, at.Bottom));
                        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x24, ink.R, ink.G, ink.B)), new Pen(new SolidColorBrush(ink), 1.5), r, 3, 3);
                        var sign = new FormattedText(changed ? "~" : _old ? "−" : "+", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                            new Typeface((FontFamily)FindResource("F.Ui"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 14, new SolidColorBrush(ink), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                        dc.DrawText(sign, new Point(r.Right + 2, r.Top - 6));
                    }
                }

                dc.DrawRectangle(null, new Pen((Brush)FindResource(IsKeyboardFocused ? "B.Accent" : "B.Border"), 1), new Rect(0.5, 0.5, Math.Max(0, box.Width - 1), Math.Max(0, box.Height - 1)));
            }

            protected override void OnMouseWheel(MouseWheelEventArgs e)
            {
                _view.Zoom(Math.Pow(1.0015, e.Delta), e.GetPosition(this));
                e.Handled = true;
            }

            protected override void OnMouseDown(MouseButtonEventArgs e)
            {
                Focus();
                if (e.ClickCount == 2) _view.Fit();
                else if (e.ChangedButton != MouseButton.Right && CaptureMouse()) _grab = e.GetPosition(this);
                e.Handled = true;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (_grab is not { } from) return;
                var at = e.GetPosition(this);
                _view.Move(at - from);
                _grab = at;
            }

            protected override void OnMouseUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

            protected override void OnLostMouseCapture(MouseEventArgs e) => _grab = null;

            protected override void OnKeyDown(KeyEventArgs e)
            {
                var middle = new Point(ActualWidth / 2, ActualHeight / 2);
                switch (e.Key)
                {
                    case Key.Left: _view.Move(new Vector(40, 0)); break;
                    case Key.Right: _view.Move(new Vector(-40, 0)); break;
                    case Key.Up: _view.Move(new Vector(0, 40)); break;
                    case Key.Down: _view.Move(new Vector(0, -40)); break;
                    case Key.Add or Key.OemPlus: _view.Zoom(1.25, middle); break;
                    case Key.Subtract or Key.OemMinus: _view.Zoom(0.8, middle); break;
                    case Key.Home: _view.Fit(); break;
                    default: return;
                }

                e.Handled = true;
            }

            protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e) => InvalidateVisual();
        }
    }
}
