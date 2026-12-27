using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Shell
{
    /// <summary>What a press on the sheet does.</summary>
    internal enum SheetTool
    {
        Select,
        Upright,
        Level,
        Detail
    }

    /// <summary>
    /// [kesit-gorunus] A part's sheet on the screen: the paper zoomed and moved as the other pages' views are, a section laid through
    /// one of its views where it is clicked, a detail's circle drawn on it, and both picked up and moved. Places come to
    /// the holes' axes and the part's middle, else to a round number the zoom can show.
    /// </summary>
    internal sealed class SheetCanvas : FrameworkElement
    {
        private const double Near = 7, PtPerMm = 72 / 25.4;

        private readonly DrawingVisual _paper = new DrawingVisual(), _over = new DrawingVisual();
        private readonly SheetDrawer _drawer;
        private readonly List<(Pen Pen, double Width, StreamGeometry Lines)> _strokes = new List<(Pen, double, StreamGeometry)>();
        private WorldDrawing.PartDrawing? _drawing;
        private SheetSetup _setup = new SheetSetup();
        private SheetTool _tool;
        private int _selected = -1;
        private double _zoom = 1;
        private Vector _pan;
        private bool _fitted = true;
        private Point? _panFrom;
        private Point _mouse = new Point(-1, -1);

        // what is being laid or moved
        private SheetSection? _section;
        private SheetDetail? _detail;
        private int _moved = -1;
        private bool _resizing;
        private Vector _grip;

        public SheetCanvas(SheetDrawer drawer)
        {
            _drawer = drawer;
            ClipToBounds = true;
            Focusable = false;
            AddVisualChild(_paper);
            AddVisualChild(_over);
            SizeChanged += (_, _) =>
            {
                if (_fitted) Fit();
                else Paint();
            };
        }

        /// <summary>A section or a detail laid by the mouse.</summary>
        public event Action<SheetSection>? Cut;

        public event Action<SheetDetail>? Circled;

        /// <summary>One of them moved: its number (the sections first) and how it stands now.</summary>
        public event Action<int, SheetSection>? CutMoved;

        public event Action<int, SheetDetail>? CircleMoved;

        /// <summary>One picked, or −1.</summary>
        public event Action<int>? Picked;

        public SheetTool Tool
        {
            get => _tool;
            set
            {
                _tool = value;
                (_section, _detail, _moved) = (null, null, -1);
                Hover();
            }
        }

        public int Selected
        {
            get => _selected;
            set
            {
                _selected = value;
                Over();
            }
        }

        /// <summary>The sheet as it is drawn now, and what it was drawn from.</summary>
        public void Show(WorldDrawing.PartDrawing drawing, SheetSetup setup)
        {
            bool other = _drawing == null || Math.Abs(_drawing.Plot.Width - drawing.Plot.Width) > 1;
            (_drawing, _setup) = (drawing, setup);
            _strokes.Clear();
            foreach (var group in drawing.Plot.Items.Where(i => i.Kind != "text").GroupBy(i => (i.Colour, i.Width, i.Dashed)))
            {
                var lines = new StreamGeometry();
                using (var c = lines.Open())
                    foreach (var i in group)
                        switch (i.Kind)
                        {
                            case "line":
                                c.BeginFigure(new Point(i.V[0], i.V[1]), false, false);
                                c.LineTo(new Point(i.V[2], i.V[3]), true, false);
                                break;
                            case "rect":
                                c.BeginFigure(new Point(i.V[0], i.V[1]), false, true);
                                c.PolyLineTo(new[] { new Point(i.V[0] + i.V[2], i.V[1]), new Point(i.V[0] + i.V[2], i.V[1] + i.V[3]), new Point(i.V[0], i.V[1] + i.V[3]) }, true, false);
                                break;
                            default:
                                double r = i.V[2];
                                c.BeginFigure(new Point(i.V[0] - r, i.V[1]), false, true);
                                c.ArcTo(new Point(i.V[0] + r, i.V[1]), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                                c.ArcTo(new Point(i.V[0] - r, i.V[1]), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                                break;
                        }

                lines.Freeze();
                var pen = new Pen(CanvasColors.Print(group.Key.Colour), group.Key.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                if (group.Key.Dashed) (pen.DashStyle, pen.StartLineCap, pen.EndLineCap, pen.DashCap) = (new DashStyle(new double[] { 4, 3 }, 0), PenLineCap.Flat, PenLineCap.Flat, PenLineCap.Flat);
                _strokes.Add((pen, group.Key.Width, lines));
            }

            if (other && _fitted) Fit();
            else Paint();
        }

        /// <summary>The whole sheet in the room there is.</summary>
        public void Fit()
        {
            _fitted = true;
            if (_drawing is { } d && ActualWidth > 40 && ActualHeight > 40)
            {
                _zoom = Whole;
                _pan = new Vector((ActualWidth - d.Plot.Width * _zoom) / 2, (ActualHeight - d.Plot.Height * _zoom) / 2);
            }

            Paint();
        }

        private double Whole => _drawing is { } d ? Math.Max(0.01, Math.Min((ActualWidth - 24) / d.Plot.Width, (ActualHeight - 24) / d.Plot.Height)) : 1;

        /// <summary>A place of a view on this element, for the checks.</summary>
        internal Point Screen(string view, double xMm, double yMm)
        {
            var v = _drawing!.Views.First(x => x.Name == view);
            return ToScreen(new Point(v.X + (xMm - v.FromX) * v.PerMm, v.Y + v.Height - (yMm - v.FromY) * v.PerMm));
        }

        private Point ToScreen(Point p) => new Point(p.X * _zoom + _pan.X, p.Y * _zoom + _pan.Y);

        private Point ToSheet(Point p) => new Point((p.X - _pan.X) / _zoom, (p.Y - _pan.Y) / _zoom);

        // ------------------------------------------------------------------ the mouse

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (_drawing == null) return;
            var at = e.GetPosition(this);
            var held = ToSheet(at);
            _zoom = Math.Max(Whole * 0.5, Math.Min(Whole * 60, _zoom * Math.Pow(1.15, e.Delta / 120.0)));
            _pan = new Vector(at.X - held.X * _zoom, at.Y - held.Y * _zoom);
            _fitted = false;
            Paint();
            e.Handled = true;
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            var at = e.GetPosition(this);
            if (e.ChangedButton is MouseButton.Middle or MouseButton.Right)
            {
                if (e.ChangedButton == MouseButton.Middle && e.ClickCount == 2)
                {
                    Fit();
                    return;
                }

                _panFrom = at;
                CaptureMouse();
                Cursor = Cursors.ScrollAll;
                e.Handled = true;
            }
            else if (e.ChangedButton == MouseButton.Left)
            {
                Press(at);
                if (_moved >= 0 || _detail != null) CaptureMouse();
                e.Handled = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var at = e.GetPosition(this);
            if (_panFrom is { } from)
            {
                _pan += at - from;
                _panFrom = at;
                _fitted = false;
                Paint();
                return;
            }

            Drag(at);
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            if (_panFrom != null && e.ChangedButton is MouseButton.Middle or MouseButton.Right)
            {
                _panFrom = null;
                ReleaseMouseCapture();
                Hover();
            }
            else if (e.ChangedButton == MouseButton.Left)
            {
                if (IsMouseCaptured) ReleaseMouseCapture();
                Release(e.GetPosition(this));
            }

            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            _panFrom = null;
            base.OnLostMouseCapture(e);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            _mouse = new Point(-1, -1);
            if (_moved < 0 && _tool is SheetTool.Upright or SheetTool.Level) _section = null;
            Over();
        }

        /// <summary>The left button down at a place of this element.</summary>
        internal void Press(Point at)
        {
            _mouse = at;
            if (_drawing == null) return;
            if (_tool is SheetTool.Upright or SheetTool.Level)
            {
                Hover();
                if (_section is { } laid) Cut?.Invoke(laid);
                _section = null;
                return;
            }

            if (_tool == SheetTool.Detail)
            {
                if (ViewAt(at, true) is { } on)
                {
                    var (x, y) = Middle(on, at);
                    _detail = new SheetDetail { View = on.Name, XMm = x, YMm = y, RadiusMm = Round(on, 6 * PtPerMm / on.PerMm) };
                    _resizing = false;
                    Over();
                }

                return;
            }

            var (hit, rim) = Hit(at);
            Picked?.Invoke(hit);
            if (hit < 0) return;
            if (hit < _setup.Sections.Count)
            {
                if (LineOf(hit) is not { } line || !OnLine(line, at)) return;   // picked by its own view: that stays where it is
                _section = _setup.Sections[hit].Clone();
            }
            else
            {
                var own = _setup.Details[hit - _setup.Sections.Count];
                if (CircleOf(own) is not { } c || (at - c.Middle).Length > c.R + Near) return;
                _detail = own.Clone();
                _resizing = rim;
                _grip = at - c.Middle;
            }

            _moved = hit;
        }

        internal void Drag(Point at)
        {
            _mouse = at;
            if (_drawing == null) return;
            if (_moved >= 0 && _section is { } s && LineOf(_moved) is { } line)
            {
                var p = ToSheet(at);
                var (x, y) = line.On.At(p.X, p.Y);
                Settle(s, s.Axis == "x" ? x : y, line.On);
                Over();
            }
            else if (_detail is { } d && _drawing.Views.FirstOrDefault(v => v.Name == d.View) is { } on)
            {
                if (_moved < 0 || _resizing)
                {
                    var middle = Screen(d.View, d.XMm, d.YMm);
                    double r = (at - middle).Length / (_zoom * on.PerMm);
                    if (_moved >= 0 || (at - middle).Length > 4) d.RadiusMm = Math.Max(Round(on, r), Step(on));
                }
                else
                {
                    var (x, y) = Middle(on, at - _grip);
                    (d.XMm, d.YMm) = (x, y);
                }

                Over();
            }
            else Hover();
        }

        internal void Release(Point at)
        {
            var (section, detail, moved) = (_section, _detail, _moved);
            (_section, _detail, _moved) = (null, null, -1);
            if (moved >= 0 && section != null)
            {
                if (section.AtMm != _setup.Sections[moved].AtMm) CutMoved?.Invoke(moved, section);
            }
            else if (moved >= 0 && detail != null)
            {
                var was = _setup.Details[moved - _setup.Sections.Count];
                if (was.XMm != detail.XMm || was.YMm != detail.YMm || was.RadiusMm != detail.RadiusMm) CircleMoved?.Invoke(moved, detail);
            }
            else if (detail != null) Circled?.Invoke(detail);

            _mouse = at;
            Hover();
        }

        /// <summary>What the tool would lay where the mouse is, and the pointer that says what a press does.</summary>
        private void Hover()
        {
            if (_moved < 0 && _detail == null)
            {
                Cursor = null;
                _section = null;
                if (_tool is SheetTool.Upright or SheetTool.Level)
                {
                    if (ViewAt(_mouse, false) is { } on)
                    {
                        var p = ToSheet(_mouse);
                        var (x, y) = on.At(p.X, p.Y);
                        var s = _drawer.Through(on.Name, _tool == SheetTool.Upright, _tool == SheetTool.Upright ? x : y);
                        if (Settle(s, s.AtMm, on)) _section = s;
                    }

                    Cursor = _section == null ? null : _tool == SheetTool.Upright ? Cursors.SizeWE : Cursors.SizeNS;
                }
                else if (_tool == SheetTool.Detail) Cursor = ViewAt(_mouse, true) != null ? Cursors.Cross : null;
                else if (_mouse.X >= 0)
                {
                    var (hit, rim) = Hit(_mouse);
                    if (hit >= 0 && hit < _setup.Sections.Count && LineOf(hit) is { } line && OnLine(line, _mouse)) Cursor = line.Upright ? Cursors.SizeWE : Cursors.SizeNS;
                    else if (hit >= _setup.Sections.Count) Cursor = rim ? Cursors.SizeNWSE : CircleOf(_setup.Details[hit - _setup.Sections.Count]) is { } c && (_mouse - c.Middle).Length < c.R ? Cursors.SizeAll : Cursors.Hand;
                    else if (hit >= 0) Cursor = Cursors.Hand;
                }
            }

            Over();
        }

        // ------------------------------------------------------------------ places

        /// <summary>Takes a section to a place along its axis: a hole's axis or the middle when it is near, else a round number. False outside the part.</summary>
        private bool Settle(SheetSection s, double mm, SheetView on)
        {
            double size = _drawer.Along(s.Axis), reach = Near / (_zoom * on.PerMm);
            var near = SheetDrawer.Places(_drawing!, s.Axis).OrderBy(p => Math.Abs(p - mm)).Cast<double?>().FirstOrDefault();
            double at = near is { } n && Math.Abs(n - mm) <= reach ? n : Round(on, mm);
            if (_moved >= 0) at = Math.Max(Step(on), Math.Min(size - Step(on), at));
            if (!(at > 0 && at < size)) return false;
            s.AtMm = at;
            return true;
        }

        /// <summary>The smallest round step the zoom can show in a view.</summary>
        private double Step(SheetView on)
        {
            double pixel = 1 / (_zoom * on.PerMm), step = 0.01;
            foreach (double f in new[] { 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 20, 50, 100 })
            {
                step = f;
                if (f >= pixel) break;
            }

            return step;
        }

        private double Round(SheetView on, double mm) => Math.Round(Math.Round(mm / Step(on)) * Step(on), 4);

        /// <summary>A circle's middle for a place on this element: the hole's it is near, else round numbers.</summary>
        private (double X, double Y) Middle(SheetView on, Point at)
        {
            var p = ToSheet(at);
            var (x, y) = on.At(p.X, p.Y);
            double reach = (Near + 2) / (_zoom * on.PerMm);
            foreach (var h in _drawing!.Holes.Where(h => h.View == on.Name))
                if (Math.Sqrt((h.XMm - x) * (h.XMm - x) + (h.YMm - y) * (h.YMm - y)) <= reach)
                    return (h.XMm, h.YMm);
            return (Round(on, x), Round(on, y));
        }

        private SheetView? ViewAt(Point at, bool sections)
        {
            var p = ToSheet(at);
            return _drawing?.Views.FirstOrDefault(v => (v.Kind == "view" && v.Name != "iso" || sections && v.Kind == "section")
                && p.X >= v.X - 4 && p.Y >= v.Y - 4 && p.X <= v.X + v.Width + 4 && p.Y <= v.Y + v.Height + 4);
        }

        /// <summary>A section's line on the view its plane is drawn on: how far along the view it stands and from where to where it goes (points).</summary>
        private (bool Upright, double At, double From, double To, SheetView On)? LineOf(int k) =>
            k < _setup.Sections.Count && _drawing?.Views.FirstOrDefault(v => v.Name == (_setup.Sections[k].Axis == "z" ? "left" : "top")) is { } on ? LineOf(_setup.Sections[k], on) : null;

        private static (bool Upright, double At, double From, double To, SheetView On) LineOf(SheetSection s, SheetView on) => s.Axis == "x"
            ? (true, on.X + s.AtMm * on.PerMm, on.Y - 20, on.Y + on.Height + 20, on)
            : (false, on.Y + on.Height - s.AtMm * on.PerMm, on.X - 20, on.X + on.Width + 20, on);

        private bool OnLine((bool Upright, double At, double From, double To, SheetView On) l, Point at)
        {
            var p = ToSheet(at);
            var (across, along) = l.Upright ? (p.X, p.Y) : (p.Y, p.X);
            return Math.Abs(across - l.At) * _zoom <= Near && along >= l.From - 4 && along <= l.To + 4;
        }

        private (Point Middle, double R)? CircleOf(SheetDetail d) =>
            _drawing?.Views.FirstOrDefault(v => v.Name == d.View) is { } on ? (Screen(d.View, d.XMm, d.YMm), d.RadiusMm * on.PerMm * _zoom) : ((Point, double)?)null;

        /// <summary>What is under a place: the number of a section or a detail (−1: nothing), and whether it is a circle's rim.</summary>
        private (int Which, bool Rim) Hit(Point at)
        {
            if (_drawing == null) return (-1, false);
            int n = _setup.Sections.Count;
            var circles = _setup.Details.Select((d, i) => (Which: n + i, Circle: CircleOf(d))).Where(c => c.Circle != null).Select(c => (c.Which, c.Circle!.Value.R, Off: (at - c.Circle.Value.Middle).Length)).ToList();
            foreach (var c in circles.OrderBy(c => c.Which != _selected))
                if (Math.Abs(c.Off - c.R) <= Near - 2)
                    return (c.Which, true);
            for (int k = 0; k < n; k++)
                if (LineOf(k) is { } line && OnLine(line, at))
                    return (k, false);
            foreach (var c in circles.OrderBy(c => c.R))
                if (c.Off < c.R)
                    return (c.Which, false);
            var p = ToSheet(at);
            for (int k = 0; k < n + _setup.Details.Count; k++)
                if (_drawing.Views.FirstOrDefault(v => v.Name == SheetSetup.Letter(k)) is { } own && p.X >= own.X && p.X <= own.X + own.Width && p.Y >= own.Y - 18 && p.Y <= own.Y + own.Height)
                    return (k, false);
            return (-1, false);
        }

        // ------------------------------------------------------------------ drawing

        protected override int VisualChildrenCount => 2;

        protected override Visual GetVisualChild(int index) => index == 0 ? _paper : _over;

        protected override Size MeasureOverride(Size room) => new Size(double.IsInfinity(room.Width) ? 400 : room.Width, double.IsInfinity(room.Height) ? 300 : room.Height);

        protected override void OnRender(DrawingContext dc) => dc.DrawRectangle((Brush)FindResource("B.Canvas"), null, new Rect(RenderSize));   // the whole of it takes the mouse

        private static readonly Brush Sheet = CanvasColors.Print(0xFFFFFF);

        private void Paint()
        {
            using (var dc = _paper.RenderOpen())
                if (_drawing is { } d)
                {
                    dc.PushTransform(new MatrixTransform(_zoom, 0, 0, _zoom, _pan.X, _pan.Y));
                    dc.DrawRectangle(Sheet, null, new Rect(0, 0, d.Plot.Width, d.Plot.Height));
                    foreach (var (pen, width, lines) in _strokes)
                    {
                        pen.Thickness = Math.Max(width, 0.9 / _zoom);   // a line stays seen from afar
                        dc.DrawGeometry(null, pen, lines);
                    }

                    var face = new Typeface("Arial");
                    double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                    foreach (var i in d.Plot.Items.Where(i => i.Kind == "text" && i.Text.Length > 0))
                    {
                        var t = new FormattedText(i.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, i.V[2], CanvasColors.Print(i.Colour), dpi);
                        dc.DrawText(t, new Point(i.V[0] - (i.V[3] == 1 ? t.Width / 2 : i.V[3] == 2 ? t.Width : 0), i.V[1] - t.Baseline));
                    }

                    dc.Pop();
                }

            Over();
        }

        private void Over()
        {
            using var dc = _over.RenderOpen();
            if (_drawing == null) return;
            var accent = (Brush)FindResource("B.Accent");
            var strong = new Pen(accent, 2);
            if (_selected >= 0 && _moved < 0)
            {
                if (LineOf(_selected) is { } line) Line(line);
                else if (_selected >= _setup.Sections.Count && _selected - _setup.Sections.Count < _setup.Details.Count && CircleOf(_setup.Details[_selected - _setup.Sections.Count]) is { } c) dc.DrawEllipse(null, strong, c.Middle, c.R, c.R);
                if (_drawing.Views.FirstOrDefault(v => v.Name == SheetSetup.Letter(_selected)) is { } own)
                {
                    var box = new Rect(ToScreen(new Point(own.X - 6, own.Y - 6)), ToScreen(new Point(own.X + own.Width + 6, own.Y + own.Height + 6)));
                    dc.DrawRoundedRectangle(null, new Pen(accent, 1), box, 4, 4);
                }
            }

            if (_section is { } s && (_moved >= 0 ? _drawing.Views.FirstOrDefault(v => v.Name == (s.Axis == "z" ? "left" : "top")) : ViewAt(_mouse, false)) is { } on)
            {
                // on the view the mouse is on: the front view has an x and a z plane too, the left one a y plane
                bool upright = _moved >= 0 ? s.Axis == "x" : _tool == SheetTool.Upright;
                double at = on.Name == "left" && upright ? _drawing.DepthMm - s.AtMm : s.AtMm;
                Line(upright ? (true, on.X + at * on.PerMm, on.Y - 20, on.Y + on.Height + 20, on) : (false, on.Y + on.Height - at * on.PerMm, on.X - 20, on.X + on.Width + 20, on));
                Label(s.Axis.ToUpperInvariant() + " " + Mm(s.AtMm));
            }

            if (_detail is { } d && CircleOf(d) is { } circle)
            {
                dc.DrawEllipse(null, strong, circle.Middle, circle.R, circle.R);
                dc.DrawEllipse(accent, null, circle.Middle, 2.5, 2.5);
                Label(_moved < 0 || _resizing ? "R " + Mm(d.RadiusMm) : Mm(d.XMm) + " · " + Mm(d.YMm));
            }

            void Line((bool Upright, double At, double From, double To, SheetView On) l) =>
                dc.DrawLine(strong, ToScreen(l.Upright ? new Point(l.At, l.From) : new Point(l.From, l.At)), ToScreen(l.Upright ? new Point(l.At, l.To) : new Point(l.To, l.At)));

            void Label(string text)
            {
                var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface((FontFamily)FindResource("F.Ui"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    TypeScale.Caption, (Brush)FindResource("B.Text"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                double x = Math.Max(0, Math.Min(ActualWidth - t.Width - 12, _mouse.X + 14)), y = Math.Max(0, Math.Min(ActualHeight - t.Height - 8, _mouse.Y + 16));
                dc.DrawRoundedRectangle((Brush)FindResource("B.Overlay"), new Pen((Brush)FindResource("B.BorderStrong"), 1), new Rect(x, y, t.Width + 12, t.Height + 6), 4, 4);
                dc.DrawText(t, new Point(x + 6, y + 3));
            }
        }

        private static string Mm(double v) => v.ToString("0.###", CultureInfo.CurrentCulture) + " mm";
    }
}
