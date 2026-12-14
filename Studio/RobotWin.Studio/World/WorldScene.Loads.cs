using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [yuk-cizelgesi] What the timeline puts on the parts, over the scene: while it acts, an arrow at its place along the push
    /// or the speed (an arc about the axis for a twist or a turning) with its value now; the picked clip's always, dim while it
    /// waits. The place is a dot; the arrow stands outside the part, its head on the dot where it presses on a face, its tail
    /// there where it pulls at one, and where its line leaves the part when the place is inside. And the object a clip is held
    /// over, outlined.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly LoadMarks _loadMarks = new LoadMarks();

        /// <summary>The clip picked on the timeline, or null.</summary>
        public string? PickedLoad { get; set; }

        /// <summary>The object a clip is held over, or null.</summary>
        public string? LoadHeldOver { get; set; }

        private void InitLoadMarks()
        {
            Children.Add(_loadMarks);
            Panel.SetZIndex(_loadMarks, 901);
            LostMouseCapture += (_, _) => EndPull();   // [elle-cekme] another window took the mouse
        }

        /// <summary>The object under a point of the screen, or null.</summary>
        public string? ObjectAtScreen(Point screen)
        {
            if (PresentationSource.FromVisual(this) == null) return null;
            var p = PointFromScreen(screen);
            return p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y < ActualHeight ? Pick(p).ObjectId : null;
        }

        /// <summary>Where an object's middle is on the screen now, or null when it is out of view.</summary>
        public Point? ScreenPointOf(string id)
        {
            if (!_items.TryGetValue(id, out var it) || it.Model.Bounds.IsEmpty || PresentationSource.FromVisual(this) == null) return null;
            var b = it.Model.Bounds;
            var (p, _, visible) = Project(it.Current.Transform(new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2)));
            return visible && p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y < ActualHeight ? PointToScreen(p) : (Point?)null;
        }

        private void PlaceLoadMarks()
        {
            bool had = _loadMarks.Marks.Count > 0 || _loadMarks.Box != null || _loadMarks.Pull != null;
            PlacePull();   // [elle-cekme] World/WorldScene.Pull.cs
            _loadMarks.Marks.Clear();
            _loadMarks.Box = LoadHeldOver != null ? ScreenBox(LoadHeldOver) : null;
            var physics = Session != null && Session.State != Simulation.SimState.Stopped ? Session.Physics : null;
            if (World?.Loads is { Count: > 0 } loads && Playback == null)
            {
                foreach (var l in loads)
                {
                    bool picked = l.Id == PickedLoad;
                    var now = physics?.TimedLoadNow(l.Id);
                    if (l.Off || (now == null && !picked) || !_items.TryGetValue(l.Target, out var it)) continue;
                    var b = it.Model.Bounds;
                    var local = l.Point is { } at ? new Point3D(at.X, at.Y, at.Z) : b.IsEmpty ? new Point3D() : new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
                    var from = now is { } n && n.Point.Length > 0 ? new Point3D(n.Point.X, n.Point.Y, n.Point.Z) : it.Current.Transform(local);
                    var way = new Vector3D(l.X, l.Y, l.Z);
                    double level = now?.Level ?? 1, value = l.Vector.Length;
                    if (l.HasFunctions)
                    {
                        // [yuk-formul] the way and the size its functions give now; while it waits, where they are largest
                        var v = now != null ? physics!.TimedLoadValue(l.Id) ?? Vec3.Zero : l.LargestVector();
                        way = new Vector3D(v.X, v.Y, v.Z);
                        if (l.Local && now == null) way = it.Current.Transform(way);
                        value = level > 1e-9 && now != null ? way.Length / level : way.Length;
                    }
                    else if (l.Local) way = it.Current.Transform(way);
                    if (level < 0) way = -way;
                    var (start, _, visible) = Project(from);
                    if (way.Length < 1e-12 || !visible) continue;
                    way.Normalize();
                    // as long on the screen whatever the distance, shorter as it points at the eye, and as its level
                    var (near, _, seen) = Project(from + way * 0.01);
                    if (!seen) continue;
                    double scale = PixelsPerMetre(from);
                    var along = (near - start) / 0.01 / Math.Max(1e-9, scale);
                    bool presses = false;
                    var leaves = start;
                    if (!l.Turns && !b.IsEmpty && it.Current is var placed && placed.HasInverse)
                    {
                        // where the push's line goes from its place, in the part's own frame
                        placed.Invert();
                        var (on, dir) = (placed.Transform(from), placed.Transform(way));
                        double ahead = WayOut(b, on, dir), behind = WayOut(b, on, -dir), thin = 0.02 * Math.Min(b.SizeX, Math.Min(b.SizeY, b.SizeZ));
                        presses = behind <= thin && ahead > thin;
                        if (!presses && ahead > thin && Project(from + way * ahead) is var (exit, _, inView) && inView) leaves = exit;
                    }

                    double size = Math.Abs(level) * value;
                    string text = size.ToString(size >= 100 ? "0" : size >= 10 ? "0.#" : "0.##", CultureInfo.CurrentCulture) + " " + TimedLoad.UnitOf(l.Kind);
                    _loadMarks.Marks.Add((start, leaves, presses, along * (30 + 40 * Math.Min(1, Math.Abs(level))), l.Turns, LoadClipKind.Of(l).Brush, text, now != null, picked));
                }
            }

            if (had || _loadMarks.Marks.Count > 0 || _loadMarks.Box != null || _loadMarks.Pull != null) _loadMarks.InvalidateVisual();
        }

        /// <summary>How far a line from a point goes before it is out of a box; 0 from outside it.</summary>
        private static double WayOut(Rect3D b, Point3D from, Vector3D way)
        {
            double far = double.PositiveInfinity;
            const double near = 1e-6;
            void Side(double at, double go, double lo, double size)
            {
                if (at < lo - near || at > lo + size + near) far = 0;
                else if (Math.Abs(go) > 1e-9) far = Math.Min(far, Math.Max(0, ((go > 0 ? lo + size : lo) - at) / go));
            }

            Side(from.X, way.X, b.X, b.SizeX);
            Side(from.Y, way.Y, b.Y, b.SizeY);
            Side(from.Z, way.Z, b.Z, b.SizeZ);
            return double.IsFinite(far) ? far : 0;
        }

        /// <summary>How many pixels a metre across the view takes at a point.</summary>
        private double PixelsPerMetre(Point3D p)
        {
            var look = _camera.LookDirection;
            var side = Vector3D.CrossProduct(look, _camera.UpDirection);
            if (side.Length < 1e-9) return 1000;
            side.Normalize();
            return (Project(p + side * 0.01).Screen - Project(p).Screen).Length / 0.01;
        }

        private Rect? ScreenBox(string id)
        {
            if (!_items.TryGetValue(id, out var it) || it.Model.Bounds.IsEmpty) return null;
            var b = it.Model.Bounds;
            var r = Rect.Empty;
            foreach (double x in new[] { b.X, b.X + b.SizeX })
                foreach (double y in new[] { b.Y, b.Y + b.SizeY })
                    foreach (double z in new[] { b.Z, b.Z + b.SizeZ })
                        if (Project(it.Current.Transform(new Point3D(x, y, z))) is var (s, _, visible) && visible) r.Union(s);
            if (r.IsEmpty) return null;
            r.Inflate(4, 4);
            return r;
        }
    }

    /// <summary>[yuk-cizelgesi] The loads' arrows and arcs, drawn over the view.</summary>
    internal sealed class LoadMarks : FrameworkElement
    {
        public List<(Point From, Point Leaves, bool Presses, Vector Along, bool Turns, string Brush, string Text, bool Acts, bool Picked)> Marks { get; } =
            new List<(Point, Point, bool, Vector, bool, string, string, bool, bool)>();

        public Rect? Box { get; set; }

        /// <summary>[elle-cekme] The part pulled with the mouse: its held point, the cursor, the force.</summary>
        public (Point From, Point To, string Text)? Pull { get; set; }

        public LoadMarks() => IsHitTestVisible = false;

        // drawn every frame while a load acts: the pens and the values' texts are kept (a text takes a tenth of a millisecond to lay out)
        private readonly Dictionary<(Brush, double), Pen> _pens = new Dictionary<(Brush, double), Pen>();
        private readonly Dictionary<string, FormattedText> _texts = new Dictionary<string, FormattedText>(StringComparer.Ordinal);
        private Brush? _textBrush;
        private double _textDpi;

        private Pen PenOf(Brush brush, double wide)
        {
            if (_pens.TryGetValue((brush, wide), out var pen)) return pen;
            if (_pens.Count > 40) _pens.Clear();   // another theme's
            pen = new Pen(brush, wide) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Flat };
            if (pen.CanFreeze) pen.Freeze();
            return _pens[(brush, wide)] = pen;
        }

        protected override void OnRender(DrawingContext dc)
        {
            using var _ = Shell.Perf.Measure("yük okları");
            Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (Box is { } box) dc.DrawRoundedRectangle(null, new Pen(Res("B.Primary"), 2), box, 4, 4);
            if (Pull is { } pull)
            {
                var hand = Res("B.Primary");
                dc.DrawLine(new Pen(hand, 2), pull.From, pull.To);
                dc.DrawEllipse(hand, new Pen(Res("B.Raised"), 1), pull.From, 4.5, 4.5);
                Value(dc, pull.Text, pull.To + new Vector(10, -14), dpi);
            }

            foreach (var m in Marks)
            {
                var brush = Res(m.Brush);
                if (!m.Acts) dc.PushOpacity(0.55);
                var pen = PenOf(brush, m.Picked ? 4 : 3);
                var tip = m.From + m.Along;
                if (m.Turns)
                {
                    // three quarters of a turn about the axis, seen as it lies: across the axis full, along it as the axis leans
                    var axis = m.Along;
                    double lean = Math.Min(1, axis.Length / 70), radius = 26;
                    var u = axis.Length > 1e-6 ? axis / axis.Length : new Vector(0, -1);
                    var v = new Vector(-u.Y, u.X);
                    double flat = Math.Sqrt(Math.Max(0.04, 1 - lean * lean));
                    Point At(double a) => m.From + v * (radius * Math.Cos(a)) + u * (radius * flat * Math.Sin(a));
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(At(-0.2), false, false);
                        for (int i = 1; i <= 30; i++) c.LineTo(At(-0.2 + i * 0.15), true, true);
                    }

                    dc.DrawGeometry(null, pen, g);
                    Head(dc, brush, At(4.35), At(4.6) - At(4.3));
                    tip = At(-0.2);
                }
                else
                {
                    var way = m.Along;
                    if (way.Length > 1e-6) way.Normalize();
                    const double head = 12;   // from its barbs to its point
                    if (m.Presses)
                    {
                        tip = m.From - m.Along - way * head;   // the value stands at the tail, off the part
                        if (m.Along.Length > 4)
                        {
                            dc.DrawLine(pen, tip, m.From - way * head);
                            Head(dc, brush, m.From - way * 9, m.Along);
                        }
                    }
                    else
                    {
                        tip = m.Leaves + m.Along;
                        if (m.Leaves != m.From) dc.DrawLine(new Pen(brush, 1.5) { DashStyle = new DashStyle(new[] { 2.0, 2.0 }, 0) }, m.From, m.Leaves);
                        if (m.Along.Length > 4)
                        {
                            dc.DrawLine(pen, m.Leaves, tip);
                            Head(dc, brush, tip, m.Along);
                        }
                    }

                    if (!m.Presses || m.Along.Length <= 4) dc.DrawEllipse(brush, PenOf(Res("B.Raised"), 1), m.From, 4, 4);
                }

                if (!m.Acts) dc.Pop();   // (the arrow pales while it waits, its value stays readable)
                Value(dc, m.Text, tip + new Vector(8, 0), dpi);
            }
        }

        /// <summary>A value in its box, its left side's middle at a point.</summary>
        private void Value(DrawingContext dc, string value, Point at, double dpi)
        {
            Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
            var ink = Res("B.Text");
            if (!ReferenceEquals(ink, _textBrush) || dpi != _textDpi || _texts.Count > 2000)
            {
                _texts.Clear();
                (_textBrush, _textDpi) = (ink, dpi);
            }

            if (!_texts.TryGetValue(value, out var text))
                _texts[value] = text = new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, ink, dpi);
            var box = new Rect(at.X, at.Y - text.Height / 2 - 2, text.Width + 10, text.Height + 4);
            dc.DrawRoundedRectangle(Res("B.Raised"), null, box, 3, 3);
            dc.DrawText(text, new Point(box.X + 5, box.Y + 2));
        }

        private static void Head(DrawingContext dc, Brush brush, Point tip, Vector along)
        {
            if (along.Length < 1e-6) return;
            along.Normalize();
            var side = new Vector(-along.Y, along.X);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(tip + along * 9, true, true);
                c.LineTo(tip - along * 3 + side * 6.5, true, false);
                c.LineTo(tip - along * 3 - side * 6.5, true, false);
            }

            dc.DrawGeometry(brush, null, g);
        }
    }
}
