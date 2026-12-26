using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [malzeme-editor] The material editor's curve: the stress–strain model (straight to yield, linear hardening to the
    /// tensile strength at the elongation) with its yield and tensile points dragged, the S-N line (a measured curve's
    /// Basquin fit, or the line from 0.9·UTS at 10³ cycles to the fatigue strength at 10⁷, whose end is dragged) on log
    /// axes, or E and the yield against temperature; measured points over each. Flat lines, the theme's colours.
    /// </summary>
    internal sealed class MaterialChart : FrameworkElement
    {
        private const double Left = 58, Right = 18, Top = 22, Bottom = 34, Grip = 7;

        public MaterialChart()
        {
            Focusable = false;
            ClipToBounds = true;
            MinHeight = 220;
        }

        /// <summary>"ss" stress–strain, "sn" S-N, "t" temperature.</summary>
        public string Mode { get; set; } = "ss";

        public ProjectMaterial? Material { get; set; }

        /// <summary>A point was let go: the material changed.</summary>
        public event Action? Changed;

        private string? _drag;
        private (double X, double Y) _scale;   // kept while dragging, so the axes do not run from the pointer

        private Rect Plot => new Rect(Left, Top, Math.Max(10, ActualWidth - Left - Right), Math.Max(10, ActualHeight - Top - Bottom));

        private Brush B(string key) => TryFindResource(key) as Brush ?? (Brush)Application.Current.FindResource("B.Text");

        private static string Num(double v, string f) => v.ToString(f, Shell.Lang.Culture);

        // ------------------------------------------------------------------ scales

        private (double X, double Y) SsScale()
        {
            var m = Material!;
            double x = Math.Max(m.Elongation, 1e-4), y = Math.Max(m.Ultimate, m.Yield);
            if (m.StressStrain is { Count: > 0 } c)
            {
                x = Math.Max(x, c.Max(p => p[0]));
                y = Math.Max(y, c.Max(p => p[1]));
            }

            return (x * 1.08, y * 1.18);
        }

        private Point Ss(double strain, double stress, (double X, double Y) s)
        {
            var p = Plot;
            return new Point(p.Left + strain / s.X * p.Width, p.Bottom - stress / s.Y * p.Height);
        }

        private (double Lo, double Hi) SnRange()
        {
            var m = Material!;
            double lo = Math.Max(1, m.FatigueStrength * 0.4), hi = m.Ultimate * 1.25;
            if (m.SN is { Count: > 0 } c)
            {
                lo = Math.Min(lo, c.Min(p => p[1]) * 0.7);
                hi = Math.Max(hi, c.Max(p => p[1]) * 1.2);
            }

            return (Math.Log10(lo), Math.Log10(hi));
        }

        private Point Sn(double cycles, double amplitude, (double Lo, double Hi) y)
        {
            var p = Plot;
            double fx = (Math.Log10(Math.Max(1, cycles)) - 2) / 6;   // 10² … 10⁸ cycles
            double fy = (Math.Log10(Math.Max(1e-9, amplitude)) - y.Lo) / (y.Hi - y.Lo);
            return new Point(p.Left + fx * p.Width, p.Bottom - fy * p.Height);
        }

        /// <summary>The S-N amplitude at a number of cycles, as the fatigue check reads it.</summary>
        public static double SnAt(StructuralMaterial s, double cycles)
        {
            double a;
            if (s.BasquinCoefficient > 0 && s.BasquinExponent < 0) a = MaterialFit.BasquinAt(s.BasquinCoefficient, s.BasquinExponent, cycles);
            else
            {
                double sUlt = 0.9 * s.Ultimate, sE = s.FatigueStrength;
                a = sUlt * Math.Pow(sE / sUlt, (Math.Log10(Math.Max(1, cycles)) - 3) / 4);
            }

            if (s.EnduranceLimit) a = Math.Max(a, s.FatigueStrength);
            return Math.Min(s.Ultimate, a);
        }

        private (double Lo, double Hi) TRange()
        {
            var m = Material!;
            var s = m.ToStructural();
            double hi = 600;
            if (m.Temperature is { Count: > 0 } t) hi = t.Max(r => r[0]);
            else if (s.ECurve != null) hi = s.ECurve.High;
            else if (!double.IsNaN(s.MeltingPoint)) hi = Math.Min(1200, s.MeltingPoint * 1.05);
            double lo = Math.Min(20, m.Temperature is { Count: > 0 } tt ? tt.Min(r => r[0]) : 20);
            return (lo, Math.Max(lo + 50, hi));
        }

        private Point Tp(double t, double factor, (double Lo, double Hi) x)
        {
            var p = Plot;
            return new Point(p.Left + (t - x.Lo) / (x.Hi - x.Lo) * p.Width, p.Bottom - factor / 1.15 * p.Height);
        }

        /// <summary>Round steps for an axis: 1, 2 or 5 times a power of ten, about four of them.</summary>
        private static IEnumerable<double> Ticks(double max)
        {
            if (!(max > 0)) yield break;
            double raw = max / 4, mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double step = raw / mag < 1.5 ? mag : raw / mag < 3.5 ? 2 * mag : raw / mag < 7.5 ? 5 * mag : 10 * mag;
            for (double v = 0; v <= max * 1.0001; v += step) yield return v;
        }

        // ------------------------------------------------------------------ drawing

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));   // the whole area takes the pointer
            if (Material == null || ActualWidth < 80 || ActualHeight < 80) return;
            var p = Plot;
            var axis = new Pen(B("B.BorderStrong"), 1);
            var grid = new Pen(B("B.Border"), 1);
            axis.Freeze();
            grid.Freeze();
            dc.DrawLine(axis, p.BottomLeft, p.TopLeft);
            dc.DrawLine(axis, p.BottomLeft, p.BottomRight);
            switch (Mode)
            {
                case "sn":
                    DrawSn(dc, p, grid);
                    break;
                case "t":
                    DrawT(dc, p, grid);
                    break;
                default:
                    DrawSs(dc, p, grid);
                    break;
            }
        }

        private void Label(DrawingContext dc, string text, Point at, Brush brush, bool right = false, bool centre = false)
        {
            var ft = new FormattedText(Shell.Lang.T(text), Shell.Lang.Culture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double x = right ? at.X - ft.Width : centre ? at.X - ft.Width / 2 : at.X;
            dc.DrawText(ft, new Point(x, at.Y - ft.Height / 2));
        }

        private void Handle(DrawingContext dc, Point at, string label, bool labelLeft = false, bool below = false)
        {
            dc.DrawEllipse(B("B.Surface"), new Pen(B("B.Accent"), 2), at, Grip - 1, Grip - 1);
            Label(dc, label, new Point(at.X + (labelLeft ? -10 : 10), at.Y + (below ? 12 : -14)), B("B.Text"), right: labelLeft);
        }

        private void Dots(DrawingContext dc, IEnumerable<Point> points)
        {
            var fill = B("B.TextSecondary");
            foreach (var pt in points) dc.DrawEllipse(fill, null, pt, 2.6, 2.6);
        }

        private void Line(DrawingContext dc, IReadOnlyList<Point> pts, Brush brush, double width = 2)
        {
            if (pts.Count < 2) return;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(pts[0], false, false);
                c.PolyLineTo(pts.Skip(1).ToList(), true, true);
            }

            g.Freeze();
            dc.DrawGeometry(null, new Pen(brush, width) { LineJoin = PenLineJoin.Round }, g);
        }

        private void DrawSs(DrawingContext dc, Rect p, Pen grid)
        {
            var m = Material!;
            var s = _drag != null ? _scale : SsScale();
            foreach (var v in Ticks(s.Y / 1e6))
            {
                var y = Ss(0, v * 1e6, s).Y;
                if (v > 0) dc.DrawLine(grid, new Point(p.Left, y), new Point(p.Right, y));
                Label(dc, Num(v, "0"), new Point(p.Left - 6, y), B("B.TextMuted"), right: true);
            }

            foreach (var v in Ticks(s.X * 100))
            {
                var x = Ss(v / 100, 0, s).X;
                Label(dc, Shell.Lang.Percent(v, "0.##", Shell.Lang.Culture), new Point(x, p.Bottom + 12), B("B.TextMuted"), centre: true);
            }

            Label(dc, "MPa", new Point(p.Left - 6, p.Top - 12), B("B.TextMuted"), right: true);
            if (m.StressStrain is { Count: > 0 } c) Dots(dc, c.Where(q => q.Length >= 2).Select(q => Ss(q[0], q[1], s)));

            double ey = m.Yield / m.E;
            var knee = Ss(ey, m.Yield, s);
            var top = Ss(Math.Max(m.Elongation, ey), m.Ultimate, s);
            Line(dc, new[] { Ss(0, 0, s), knee, top }, B("B.Accent"));
            dc.DrawLine(new Pen(B("B.Accent"), 1) { DashStyle = DashStyles.Dash }, top, new Point(top.X, p.Bottom));   // the break
            Handle(dc, knee, "akma " + Num(m.Yield / 1e6, "0"), below: true);   // (the curve goes on up from it)
            Handle(dc, top, "çekme " + Num(m.Ultimate / 1e6, "0") + " · %" + Num(m.Elongation * 100, "0.#"), labelLeft: true);
        }

        private void DrawSn(DrawingContext dc, Rect p, Pen grid)
        {
            var m = Material!;
            var s = m.ToStructural();
            (double Lo, double Hi) y = _drag != null ? (_scale.X, _scale.Y) : SnRange();
            for (int e = 2; e <= 8; e++)
            {
                var x = Sn(Math.Pow(10, e), 1, y).X;
                if (e > 2) dc.DrawLine(grid, new Point(x, p.Top), new Point(x, p.Bottom));
                Label(dc, "10" + Sup(e), new Point(x, p.Bottom + 12), B("B.TextMuted"), centre: true);
            }

            for (int e = (int)Math.Ceiling(y.Lo); e <= (int)Math.Floor(y.Hi); e++)
                foreach (double k in new[] { 1.0, 2, 5 })
                {
                    double v = k * Math.Pow(10, e);
                    if (Math.Log10(v) > y.Hi) continue;
                    var yy = Sn(100, v, y).Y;
                    dc.DrawLine(grid, new Point(p.Left, yy), new Point(p.Right, yy));
                    Label(dc, Num(v / 1e6, v >= 1e6 ? "0" : "0.###"), new Point(p.Left - 6, yy), B("B.TextMuted"), right: true);
                }

            Label(dc, "MPa", new Point(p.Left - 6, p.Top - 12), B("B.TextMuted"), right: true);
            Label(dc, "N", new Point(p.Right - 4, p.Bottom - 10), B("B.TextMuted"), right: true);
            if (m.SN is { Count: > 0 } c) Dots(dc, c.Where(q => q.Length >= 2).Select(q => Sn(q[0], q[1], y)));
            var pts = Enumerable.Range(0, 121).Select(i => Math.Pow(10, 2 + 6.0 * i / 120)).Select(n => Sn(n, SnAt(s, n), y)).ToList();
            Line(dc, pts, B("B.Accent"));
            if (m.SN is not { Count: > 1 }) Handle(dc, Sn(1e7, m.FatigueStrength, y), "10⁷: " + Num(m.FatigueStrength / 1e6, "0") + " MPa", labelLeft: true);
        }

        private static string Sup(int e) => string.Concat(e.ToString(CultureInfo.InvariantCulture).Select(ch => "⁰¹²³⁴⁵⁶⁷⁸⁹"[ch - '0']));

        private void DrawT(DrawingContext dc, Rect p, Pen grid)
        {
            var m = Material!;
            var s = m.ToStructural();
            var x = TRange();
            foreach (var v in new[] { 0.25, 0.5, 0.75, 1.0 })
            {
                var yy = Tp(x.Lo, v, x).Y;
                dc.DrawLine(grid, new Point(p.Left, yy), new Point(p.Right, yy));
                Label(dc, Shell.Lang.Percent(v * 100, "0", Shell.Lang.Culture), new Point(p.Left - 6, yy), B("B.TextMuted"), right: true);
            }

            foreach (var v in Ticks(x.Hi - x.Lo))
                Label(dc, Num(x.Lo + v, "0"), new Point(Tp(x.Lo + v, 0, x).X, p.Bottom + 12), B("B.TextMuted"), centre: true);
            Label(dc, "°C", new Point(p.Right - 4, p.Bottom - 10), B("B.TextMuted"), right: true);
            var temps = Enumerable.Range(0, 161).Select(i => x.Lo + (x.Hi - x.Lo) * i / 160).ToList();
            Line(dc, temps.Select(t => Tp(t, s.ModulusFactor(t), x)).ToList(), B("B.Accent"));
            Line(dc, temps.Select(t => Tp(t, s.YieldFactor(t), x)).ToList(), B("B.Warning"));
            if (m.Temperature is { Count: > 0 } rows)
            {
                Dots(dc, rows.Where(r => r.Length >= 3).Select(r => Tp(r[0], r[1], x)));
                Dots(dc, rows.Where(r => r.Length >= 3).Select(r => Tp(r[0], r[2], x)));
            }

            // the key: a short line of each colour and its name
            double kx = p.Right - 150, ky = p.Top + 8;
            dc.DrawLine(new Pen(B("B.Accent"), 2), new Point(kx, ky), new Point(kx + 18, ky));
            Label(dc, "E", new Point(kx + 24, ky), B("B.Text"));
            dc.DrawLine(new Pen(B("B.Warning"), 2), new Point(kx + 60, ky), new Point(kx + 78, ky));
            Label(dc, "Akma", new Point(kx + 84, ky), B("B.Text"));
        }

        // ------------------------------------------------------------------ dragging

        private string? HitHandle(Point at)
        {
            var m = Material;
            if (m == null) return null;
            bool Near(Point h) => (h - at).Length <= Grip + 3;
            if (Mode == "ss")
            {
                var s = SsScale();
                if (Near(Ss(Math.Max(m.Elongation, m.Yield / m.E), m.Ultimate, s))) return "top";
                if (Near(Ss(m.Yield / m.E, m.Yield, s))) return "yield";
            }
            else if (Mode == "sn" && m.SN is not { Count: > 1 } && Near(Sn(1e7, m.FatigueStrength, SnRange()))) return "fatigue";

            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var at = e.GetPosition(this);
            if (_drag == null)
            {
                Cursor = HitHandle(at) != null ? Cursors.SizeAll : null;
                return;
            }

            var m = Material!;
            var p = Plot;
            if (_drag is "yield" or "top")
            {
                double strain = Math.Max(0, (at.X - p.Left) / p.Width * _scale.X);
                double stress = Math.Max(1e5, (p.Bottom - at.Y) / p.Height * _scale.Y);
                if (_drag == "yield") m.Yield = Math.Min(stress, m.Ultimate);
                else
                {
                    m.Ultimate = Math.Max(stress, m.Yield);
                    m.Elongation = Math.Max(strain, 1.05 * m.Yield / m.E);
                }
            }
            else if (_drag == "fatigue")
            {
                double fy = (p.Bottom - at.Y) / p.Height;
                double v = Math.Pow(10, _scale.X + fy * (_scale.Y - _scale.X));
                m.FatigueStrength = Math.Clamp(v, 1e5, 0.89 * m.Ultimate);
            }

            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            _drag = HitHandle(e.GetPosition(this));
            if (_drag == null) return;
            _scale = Mode == "sn" ? SnRange() : SsScale();
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_drag == null) return;
            _drag = null;
            ReleaseMouseCapture();
            InvalidateVisual();
            Changed?.Invoke();
        }

        /// <summary>For the check: drags a point as the pointer would ("yield", "top" or "fatigue") to a stress (and strain).</summary>
        internal void DragForCheck(string handle, double stress, double strain = double.NaN)
        {
            var m = Material!;
            if (handle == "yield") m.Yield = Math.Min(stress, m.Ultimate);
            else if (handle == "top")
            {
                m.Ultimate = Math.Max(stress, m.Yield);
                if (!double.IsNaN(strain)) m.Elongation = Math.Max(strain, 1.05 * m.Yield / m.E);
            }
            else if (handle == "fatigue") m.FatigueStrength = Math.Clamp(stress, 1e5, 0.89 * m.Ultimate);
            InvalidateVisual();
            Changed?.Invoke();
        }
    }
}
