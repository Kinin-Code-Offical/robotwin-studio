using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotWin.Studio.Modeling
{
    /// <summary>
    /// [yuk-oklari] A strength study's loads on the part: an arrow, a ring for a torque or a spin, a spread of arrows for a
    /// pressure, each with its value. Dragging the arrow along itself makes the load larger or smaller, dragging its dot turns
    /// it (it settles on the axes and the face's normal; Shift: it does not), a click on the value types it. Escape while
    /// dragging puts it back. Sizes are the screen's, so a load looks the same near and far.
    /// </summary>
    internal sealed class LoadOverlay : Canvas
    {
        private const double Longest = 96, Head = 11, RingRadius = 30, SmallArrow = 26;

        private static readonly Color Ink = Color.FromRgb(0xF2, 0x8C, 0x5A);
        private static readonly Color InkHot = Color.FromRgb(0xFF, 0xC2, 0xA0);
        private static readonly Brush Chip = Frozen(Color.FromRgb(0x1C, 0x1C, 0x1F));
        private static readonly Brush ChipText = Frozen(Color.FromRgb(0xED, 0xED, 0xEF));
        private static readonly Typeface Ui = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        private enum Part
        {
            None,
            Size,
            Turn,
            Value
        }

        private readonly ModelViewport _vp;
        private List<StudyLoadMark> _marks = new List<StudyLoadMark>();
        private Affine _world = Affine.Identity;
        private readonly Dictionary<int, double> _sizes = new Dictionary<int, double>();
        private readonly Dictionary<int, Rect> _chips = new Dictionary<int, Rect>();
        private readonly Dictionary<int, (Point Dot, Point From, Point To)> _arrows = new Dictionary<int, (Point, Point, Point)>();
        private (int Load, Part Part) _hot = (-1, Part.None), _drag = (-1, Part.None);
        private Point _start;
        private Vec3 _wasWay;
        private double _wasSize;
        private TextBox? _box;

        public LoadOverlay(ModelViewport vp)
        {
            _vp = vp;
            vp.ViewChanged += InvalidateVisual;
            vp.SizeChanged += (_, _) => InvalidateVisual();
            MouseMove += OnMove;
            MouseLeftButtonDown += OnDown;
            MouseLeftButtonUp += (_, e) =>
            {
                if (_drag.Part == Part.None) return;
                Drop(true);
                e.Handled = true;
            };
            MouseLeave += (_, _) =>
            {
                if (_drag.Part == Part.None) Heat((-1, Part.None));
            };
            LostMouseCapture += (_, _) =>
            {
                if (_drag.Part != Part.None) Drop(false);
            };
        }

        /// <summary>A load's value as it is written beside it.</summary>
        public Func<string, double, string> Written { get; set; } = (_, v) => v.ToString("0.##", CultureInfo.CurrentCulture);

        /// <summary>The box its value is typed in (the load's place, its size so far).</summary>
        public Func<int, double, TextBox>? Typed { get; set; }

        /// <summary>A load dragged to a size, or to a direction.</summary>
        public event Action<int, double>? Resized;

        public event Action<int, Vec3>? Steered;

        /// <summary>The marks to draw, the loads' sizes in their order and the part's frame (mm) in the world.</summary>
        public void Show(List<StudyLoadMark> marks, IReadOnlyList<double> sizes, Affine world)
        {
            if (_drag.Part != Part.None) Drop(false);
            CloseBox();
            _marks = marks;
            _world = world;
            _sizes.Clear();
            foreach (var m in marks) _sizes[m.Load] = sizes[m.Load];
            _hot = (-1, Part.None);
            Visibility = marks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            InvalidateVisual();
        }

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        // ================================================================ drawing

        private Vec3 World(Vec3 p) => _world.Apply(p);

        private Vec3 Way(Vec3 v) => _world.ApplyVector(v).Normalized();

        /// <summary>The screen's point of a place <paramref name="pixels"/> along a direction from a point of the world.</summary>
        private Point Along(Vec3 p, Vec3 way, double pixels) => _vp.Cam.ProjectPoint(p + way * (_vp.Cam.PixelSize(p) * pixels));

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            _chips.Clear();
            _arrows.Clear();
            if (ActualWidth < 10) return;
            foreach (var m in _marks)
            {
                bool hot = _hot.Load == m.Load || _drag.Load == m.Load;
                var brush = Frozen(hot ? InkHot : Ink);
                var at = World(m.At);
                if (!_vp.Cam.Project(at).Visible) continue;
                var way = Way(m.Direction);
                double size = _sizes[m.Load], length = Longest * m.Share;
                if (_drag.Load == m.Load && _drag.Part == Part.Size && _wasSize > 0) length = Math.Max(24, Math.Min(1.6 * Longest, length * Math.Pow(size / _wasSize, 1.0 / 3)));
                Point end;
                if (m.Spread.Count > 0)
                {
                    foreach (var (p, w) in m.Spread)
                    {
                        // into the face, or out of it for a suction
                        Vec3 q = World(p), v = Way(w) * (size < 0 ? -1 : 1);
                        Arrow(dc, brush, 1.6, 6, size < 0 ? _vp.Cam.ProjectPoint(q) : Along(q, v, -SmallArrow), size < 0 ? Along(q, v, SmallArrow) : _vp.Cam.ProjectPoint(q));
                    }

                    end = Along(at, way, -SmallArrow);
                    _arrows[m.Load] = (end, end, _vp.Cam.ProjectPoint(at));
                }
                else if (m.Turns)
                {
                    end = Ring(dc, brush, hot, at, way, m, size);
                }
                else
                {
                    if (m.Other is { } other && m.Kind == StudyLoad.Remote)
                        dc.DrawLine(new Pen(brush, 1.2) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) }, _vp.Cam.ProjectPoint(at), _vp.Cam.ProjectPoint(World(other)));
                    Point from = m.Pushes ? Along(at, way, -length) : _vp.Cam.ProjectPoint(at), to = m.Pushes ? _vp.Cam.ProjectPoint(at) : Along(at, way, length);
                    Arrow(dc, brush, hot ? 3.4 : 2.6, Head, from, to);
                    if (m.Other is { } back && m.Kind == StudyLoad.Bolt) Arrow(dc, brush, hot ? 3.4 : 2.6, Head, Along(World(back), way, length), _vp.Cam.ProjectPoint(World(back)));
                    end = m.Pushes ? from : to;
                    _arrows[m.Load] = (end, from, to);
                    if (m.Steers) dc.DrawEllipse(_hot == (m.Load, Part.Turn) || _drag == (m.Load, Part.Turn) ? ChipText : Chip, new Pen(brush, 2), end, 5.5, 5.5);
                }

                // its value beside the free end, out of the arrow's way
                var text = new FormattedText(Written(m.Kind, size), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Ui, 12, ChipText, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                var centre = _vp.Cam.ProjectPoint(at);
                double left = end.X >= centre.X ? end.X + 12 : end.X - 12 - text.Width - 12, top = end.Y - text.Height / 2 - 3;
                var chip = new Rect(Math.Max(2, Math.Min(ActualWidth - text.Width - 14, left)), Math.Max(2, Math.Min(ActualHeight - text.Height - 8, top)), text.Width + 12, text.Height + 6);
                foreach (var taken in _chips.Values)
                    if (chip.IntersectsWith(taken)) chip.Y = taken.Bottom + 3;
                _chips[m.Load] = chip;
                dc.DrawRoundedRectangle(Chip, new Pen(brush, _hot == (m.Load, Part.Value) ? 1.6 : 1), chip, 4, 4);
                dc.DrawText(text, new Point(chip.X + 6, chip.Y + 3));
            }
        }

        private static void Arrow(DrawingContext dc, Brush brush, double width, double head, Point from, Point to)
        {
            var d = to - from;
            if (double.IsNaN(d.X) || d.Length < 1)
            {
                if (!double.IsNaN(to.X)) dc.DrawEllipse(brush, null, to, width + 1, width + 1);   // it looks straight at the eye
                return;
            }

            d.Normalize();
            double length = Math.Min(head, (to - from).Length);
            var side = new Vector(-d.Y, d.X) * (length * 0.42);
            var neck = to - d * length;
            dc.DrawLine(new Pen(Brushes.Transparent, 12), from, to);   // something to take hold of
            dc.DrawLine(new Pen(brush, width), from, neck);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(to, true, true);
                c.LineTo(neck + side, true, false);
                c.LineTo(neck - side, true, false);
            }

            g.Freeze();
            dc.DrawGeometry(brush, null, g);
        }

        /// <summary>A torque's or a spin's ring, three quarters round with a head the way it turns, and its axis with the dot that steers it.</summary>
        private Point Ring(DrawingContext dc, Brush brush, bool hot, Vec3 at, Vec3 axis, StudyLoadMark m, double size)
        {
            var u = (Math.Abs(axis.Z) < 0.9 ? axis.Cross(Vec3.UnitZ) : axis.Cross(Vec3.UnitX)).Normalized();
            var v = axis.Cross(u);
            double px = _vp.Cam.PixelSize(at), r = RingRadius * (0.8 + 0.4 * m.Share), sense = size < 0 ? -1 : 1;
            Point On(double t) => _vp.Cam.ProjectPoint(at + (u * Math.Cos(t) + v * (sense * Math.Sin(t))) * (px * r));
            var g = new StreamGeometry();
            const double turn = 1.5 * Math.PI;
            using (var c = g.Open())
            {
                c.BeginFigure(On(0), false, false);
                for (int i = 1; i <= 44; i++) c.LineTo(On(turn * 0.95 * i / 44), true, true);
            }

            g.Freeze();
            dc.DrawGeometry(null, new Pen(Brushes.Transparent, 12), g);
            dc.DrawGeometry(null, new Pen(brush, hot ? 3.4 : 2.6), g);
            Point tip = On(turn), before = On(turn - 0.3);
            var back = tip - before;
            if (back.Length > 0.5)
            {
                back.Normalize();
                Arrow(dc, brush, 2.6, Head, tip - back * Head, tip);
            }

            Point foot = Along(at, axis, -0.5 * r), end = Along(at, axis, 1.6 * r);
            dc.DrawLine(new Pen(brush, 1.4), foot, end);
            _arrows[m.Load] = (end, foot, end);
            dc.DrawEllipse(_hot == (m.Load, Part.Turn) || _drag == (m.Load, Part.Turn) ? ChipText : Chip, new Pen(brush, 2), end, 5.5, 5.5);
            return end;
        }

        // ================================================================ the mouse

        private (int Load, Part Part) At(Point p)
        {
            foreach (var kv in _chips)
                if (kv.Value.Contains(p)) return (kv.Key, Part.Value);
            foreach (var m in _marks)
                if (m.Steers && _arrows.TryGetValue(m.Load, out var a) && (a.Dot - p).Length <= 9) return (m.Load, Part.Turn);
            // the nearest of what is drawn: an arrow's line, a ring, one of a pressure's arrows
            double best = 9;
            int load = -1;
            foreach (var m in _marks)
            {
                if (!_arrows.TryGetValue(m.Load, out var a)) continue;
                double d = m.Turns ? RingDistance(m, p) : m.Spread.Count > 0 ? m.Spread.Min(s => Distance(p, Along(World(s.At), Way(s.Way), -SmallArrow), _vp.Cam.ProjectPoint(World(s.At)))) : Distance(p, a.From, a.To);
                if (m.Other is { } back && m.Kind == StudyLoad.Bolt) d = Math.Min(d, Distance(p, Along(World(back), Way(m.Direction), Longest * m.Share), _vp.Cam.ProjectPoint(World(back))));
                if (d >= best) continue;
                best = d;
                load = m.Load;
            }

            return load < 0 ? (-1, Part.None) : (load, Part.Size);
        }

        private double RingDistance(StudyLoadMark m, Point p)
        {
            Vec3 at = World(m.At), axis = Way(m.Direction);
            var u = (Math.Abs(axis.Z) < 0.9 ? axis.Cross(Vec3.UnitZ) : axis.Cross(Vec3.UnitX)).Normalized();
            var v = axis.Cross(u);
            double r = _vp.Cam.PixelSize(at) * RingRadius * (0.8 + 0.4 * m.Share), best = double.MaxValue;
            for (int i = 0; i < 48; i++)
            {
                double t = 2 * Math.PI * i / 48;
                best = Math.Min(best, (_vp.Cam.ProjectPoint(at + (u * Math.Cos(t) + v * Math.Sin(t)) * r) - p).Length);
            }

            return best;
        }

        private static double Distance(Point p, Point a, Point b)
        {
            Vector ab = b - a, ap = p - a;
            double l = ab.LengthSquared, t = l > 0 ? Math.Max(0, Math.Min(1, (ap * ab) / l)) : 0;
            return (p - (a + ab * t)).Length;
        }

        private void Heat((int, Part) hot)
        {
            if (_hot == hot) return;
            _hot = hot;
            Cursor = _hot.Part switch { Part.Value => Cursors.IBeam, Part.Turn => Cursors.SizeAll, Part.Size => Cursors.Hand, _ => null };
            InvalidateVisual();
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_drag.Part == Part.None)
            {
                if (e.LeftButton != MouseButtonState.Pressed && e.MiddleButton != MouseButtonState.Pressed && e.RightButton != MouseButtonState.Pressed) Heat(At(p));
                return;
            }

            Pull(p, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            e.Handled = true;
        }

        /// <summary>Where a load's dot and its arrow's two ends are on the screen.</summary>
        internal (Point Dot, Point From, Point To) ArrowOf(int load) => _arrows[load];

        /// <summary>What is held follows the pointer: the size along the arrow, or the dot round the place it acts at (<paramref name="free"/>: it settles on nothing).</summary>
        internal void Pull(Point p, bool free)
        {
            var m = _marks.First(x => x.Load == _drag.Load);
            if (_drag.Part == Part.Size)
            {
                // along the arrow, away from where it acts; a ring's and a straight-on arrow's, up or to the right
                var a = _arrows[m.Load];
                var along = m.Pushes ? a.From - a.To : a.To - a.From;
                var moved = p - _start;
                double pixels = m.Turns || along.Length < 8 ? Math.Abs(moved.X) > Math.Abs(moved.Y) ? moved.X : -moved.Y : moved * along / along.Length;
                _sizes[m.Load] = Math.Abs(pixels) < 3 ? _wasSize : StudyLoadMarks.Sized(Math.Abs(_wasSize), pixels) * (_wasSize < 0 ? -1 : 1);
            }
            else
            {
                // the dot follows the pointer on a ball about the place the load acts
                var at = World(m.At);
                var cam = _vp.Cam;
                double px = cam.PixelSize(at), r = (m.Turns ? 1.6 * RingRadius * (0.8 + 0.4 * m.Share) : Longest * m.Share) * px;
                // where the line of sight through the pointer meets the ball: twice, or beside it the nearest place
                var (eye, sight) = cam.Ray(p);
                double middle = (at - eye).Dot(sight);
                var foot = eye + sight * middle - at;
                double deep = Math.Sqrt(Math.Max(0, r * r - foot.Dot(foot)));
                // two ways look the same from here, towards the eye and away: the one that settles, else the one nearer to where it points
                var back = _world.Inverse();
                Vec3? best = null;
                double score = double.MinValue;
                foreach (int facing in new[] { 1, -1 })
                {
                    var way = foot - sight * (deep * facing);
                    if (way.Length < 1e-12) continue;
                    var own = back.ApplyVector(way.Normalized() * (m.Pushes ? -1.0 : 1.0)).Normalized();
                    var settled = free ? own : StudyLoadMarks.Steered(own, m.Ways);
                    double mark = settled.Dot(m.Direction) + (!free && new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }.Concat(m.Ways).Any(w => Math.Abs(w.Dot(settled)) > 0.99999) ? 3 : 0);
                    if (mark <= score) continue;
                    (best, score) = (settled, mark);
                }

                if (best is { } found) m.Direction = found;
            }

            InvalidateVisual();
        }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) return;   // Alt and the left button turn the view
            var p = e.GetPosition(this);
            if (!Grab(p)) return;
            e.Handled = true;
            if (_drag.Part == Part.None) return;   // its value: typed
            Focusable = true;
            Focus();
            CaptureMouse();
        }

        /// <summary>Takes hold of what is under the pointer, or opens the box of a value there; false when there is nothing.</summary>
        internal bool Grab(Point p)
        {
            var hit = At(p);
            if (hit.Part == Part.None) return false;
            _hot = hit;
            if (hit.Part == Part.Value)
            {
                Type(hit.Load);
                return true;
            }

            _drag = hit;
            _start = p;
            _wasSize = _sizes[hit.Load];
            _wasWay = _marks.First(m => m.Load == hit.Load).Direction;
            InvalidateVisual();
            return true;
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape && _drag.Part != Part.None)
            {
                Drop(false);
                e.Handled = true;
                return;
            }

            base.OnPreviewKeyDown(e);
        }

        /// <summary>Lets go of what is dragged: kept, or put back.</summary>
        internal void Drop(bool keep)
        {
            var (load, part) = _drag;
            _drag = (-1, Part.None);
            ReleaseMouseCapture();
            var m = _marks.FirstOrDefault(x => x.Load == load);
            if (m == null) return;
            double size = _sizes[load];
            var way = m.Direction;
            _sizes[load] = _wasSize;
            m.Direction = _wasWay;
            InvalidateVisual();
            if (!keep) return;
            if (part == Part.Size && size != _wasSize) Resized?.Invoke(load, size);
            if (part == Part.Turn && (way - _wasWay).Length > 1e-9) Steered?.Invoke(load, way);
        }

        // ================================================================ the value typed

        private void Type(int load)
        {
            CloseBox();
            if (Typed == null || !_chips.TryGetValue(load, out var chip)) return;
            var box = _box = Typed(load, _sizes[load]);
            box.Width = Math.Max(84, chip.Width + 16);
            SetLeft(box, Math.Min(chip.X, Math.Max(0, ActualWidth - box.Width - 2)));
            SetTop(box, chip.Y - 3);
            Children.Add(box);
            box.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ReferenceEquals(_box, box)) CloseBox();
            }), DispatcherPriority.Background);
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Escape or Key.Enter)) return;
                if (e.Key == Key.Escape)
                {
                    CloseBox();
                    e.Handled = true;
                }
                else Dispatcher.BeginInvoke(new Action(() => _vp.Focus()), DispatcherPriority.Input);   // taken by the box's own Enter first
            };
            Dispatcher.BeginInvoke(new Action(() =>
            {
                box.Focus();
                box.SelectAll();
            }), DispatcherPriority.Input);
        }

        private void CloseBox()
        {
            if (_box is not { } box) return;
            _box = null;
            Children.Remove(box);
        }
    }
}
