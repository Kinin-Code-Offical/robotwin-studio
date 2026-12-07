using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;

namespace RobotWin.Studio.Analysis
{
    /// <summary>One curve of a <see cref="LinePlot"/>.</summary>
    public sealed class PlotSeries
    {
        public string Name { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public double[] X { get; set; } = Array.Empty<double>();
        public double[] Y { get; set; } = Array.Empty<double>();
        public Color Color { get; set; } = Colors.SteelBlue;

        /// <summary>[r-yuvalar] Drawn dashed: the same channel of another result, over the shown one.</summary>
        public bool Dashed { get; set; }

        /// <summary>[r-simulasyon] A NaN ends the line there (the dense record's windows are not joined across their gaps).</summary>
        public bool BreakAtNaN { get; set; }

        /// <summary>Optional uncertainty band (same length as <see cref="X"/>), drawn as a translucent fill.</summary>
        public double[]? Lo { get; set; }

        public double[]? Hi { get; set; }
    }

    /// <summary>
    /// Light-weight x–y plot (time series, spectra): nice tick spacing, grid, legend, min/max-per-pixel
    /// decimation so a million-sample channel draws as fast as a short one. Flat colours, no effects.
    /// </summary>
    public sealed class LinePlot : FrameworkElement
    {
        public static readonly Color[] Palette =
        {
            Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0x10, 0xB9, 0x81),
            Color.FromRgb(0xEF, 0x44, 0x44), Color.FromRgb(0xA8, 0x55, 0xF7), Color.FromRgb(0x06, 0xB6, 0xD4)
        };

        public List<PlotSeries> Series { get; } = new List<PlotSeries>();

        public LinePlot()
        {
            // [d14-14] how to read it closer, where the pointer rests on it
            ToolTip = null;
            System.Windows.Controls.ToolTipService.SetInitialShowDelay(this, 1500);
        }

        public string XLabel { get; set; } = "t (s)";

        public string Title { get; set; } = string.Empty;

        public void Refresh() => InvalidateVisual();

        /// <summary>[ac] How an x tick is written (a Bode plot's x is log₁₀ f, its ticks read as 100 Hz, 1 kHz …); null: the number.</summary>
        public Func<double, string>? XTickLabel { get; set; }

        /// <summary>The x values are log₁₀ of the quantity: ticks fall on decades (1, 10, 100 …) with 2…9 as plain grid lines.</summary>
        public bool LogX { get; set; }

        /// <summary>Time cursor (vertical line), or null.</summary>
        public new double? Cursor { get; set; }   // the time line on the plot (not the mouse pointer)

        /// <summary>The user clicked / dragged on the plot at this x value (replay: jump to that second).</summary>
        public event Action<double>? Seek;

        /// <summary>
        /// [r-grafikler] Two measuring cursors, as an oscilloscope's: Shift+click puts A, the next Shift+click B (a third starts
        /// again from A); the box gives each series' value at both, Δx, Δy and 1/Δx. A right click takes them away.
        /// </summary>
        public double? MarkA { get; set; }

        public double? MarkB { get; set; }

        /// <summary>[r-grafikler] Moments drawn as ticks along the top (the render's events: failures, warnings, impacts).</summary>
        public List<(double X, Color Color)> Marks { get; } = new List<(double, Color)>();

        private double XAt(Point p) => _vx0 + (p.X - _varea.Left) / _varea.Width * (_vx1 - _vx0);

        /// <summary>
        /// [d14-14] The x range shown when zoomed in (null: all of it). Ctrl+wheel zooms about the pointer, Ctrl+drag zooms
        /// to the range dragged, the middle button pans, a double click shows all; the y axis fits what is shown. The plain
        /// wheel still scrolls the page the plot sits in.
        /// </summary>
        public (double From, double To)? View { get; set; }

        /// <summary>[d14-14] The x and (left) y ranges the last drawing showed.</summary>
        public (double From, double To) ShownX => (_vx0, _vx1);

        public (double From, double To) ShownY { get; private set; }

        private double _fullX0, _fullX1;
        private Point? _boxFrom, _panFrom;
        private double _boxTo;
        private (double, double) _panView;

        private void Show((double From, double To)? view)
        {
            View = view;
            InvalidateVisual();
        }

        protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0 || _varea.IsEmpty || _varea.Width <= 0) return;
            Show(PlotZoom.Wheel(XAt(e.GetPosition(this)), _vx0, _vx1, e.Delta > 0, _fullX0, _fullX1));
            e.Handled = true;
        }

        protected override void OnMouseDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.ChangedButton != System.Windows.Input.MouseButton.Middle || _varea.IsEmpty) return;
            _panFrom = e.GetPosition(this);
            _panView = (_vx0, _vx1);
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseUp(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.ChangedButton != System.Windows.Input.MouseButton.Middle || _panFrom == null) return;
            _panFrom = null;
            ReleaseMouseCapture();
        }

        protected override void OnMouseRightButtonUp(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            if (MarkA == null && MarkB == null) return;
            MarkA = MarkB = null;
            InvalidateVisual();
            e.Handled = true;
        }

        private double _vx0, _vx1;
        private Rect _varea = Rect.Empty;

        private void SeekAt(Point p)
        {
            if (_varea.IsEmpty || _varea.Width <= 0 || Seek == null) return;
            double x = _vx0 + (p.X - _varea.Left) / _varea.Width * (_vx1 - _vx0);
            Seek(Math.Max(_vx0, Math.Min(_vx1, x)));
        }

        protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (e.ClickCount == 2 && View != null)
            {
                View = null;
                InvalidateVisual();
                e.Handled = true;
                return;
            }

            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0 && !_varea.IsEmpty && _varea.Width > 0)
            {
                _boxFrom = e.GetPosition(this);
                _boxTo = _boxFrom.Value.X;
                CaptureMouse();
                e.Handled = true;
                return;
            }

            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0 && !_varea.IsEmpty && _varea.Width > 0)
            {
                double x = Math.Max(_vx0, Math.Min(_vx1, XAt(e.GetPosition(this))));
                if (MarkA == null || MarkB != null)
                {
                    MarkA = x;
                    MarkB = null;
                }
                else
                {
                    MarkB = x;
                }

                InvalidateVisual();
                return;
            }

            SeekAt(e.GetPosition(this));
            CaptureMouse();
        }

        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!IsMouseCaptured) return;
            var p = e.GetPosition(this);
            if (_panFrom is Point from && _varea.Width > 0)
            {
                Show(PlotZoom.Pan(_panView.Item1, _panView.Item2, -(p.X - from.X) / _varea.Width, _fullX0, _fullX1));
                return;
            }

            if (_boxFrom != null)
            {
                _boxTo = p.X;
                InvalidateVisual();
                return;
            }

            SeekAt(p);
        }

        protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_boxFrom is Point from)
            {
                _boxFrom = null;
                double a = XAt(from), b = XAt(e.GetPosition(this));
                if (Math.Abs(e.GetPosition(this).X - from.X) >= 4) Show(PlotZoom.Clamp(Math.Min(a, b), Math.Max(a, b), _fullX0, _fullX1));
                else InvalidateVisual();
            }

            ReleaseMouseCapture();
        }

        private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            var text = Res("B.TextSecondary", Brushes.Gray);
            var grid = new Pen(Res("B.Border", Brushes.DimGray), 1);
            dc.DrawRectangle(Res("B.Base", Brushes.Black), null, new Rect(0, 0, w, h));
            var face = new Typeface("Segoe UI");
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            FormattedText T(string s, Brush b, double size = 12) => new FormattedText(RobotWin.Studio.Shell.Lang.T(s), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, b, dpi);

            var live = Series.Where(s => s.X.Length > 0 && s.X.Length == s.Y.Length).ToList();
            if (Title.Length > 0) dc.DrawText(T(Title, Res("B.Text", Brushes.White), 12), new Point(8, 4));
            if (live.Count == 0)
            {
                dc.DrawText(T("Kanal seçilmedi", text), new Point(12, h / 2 - 8));
                return;
            }

            double x0 = live.Min(s => s.X[0]), x1 = live.Max(s => s.X[^1]);
            _fullX0 = x0;
            _fullX1 = x1;
            (x0, x1) = PlotZoom.Shown(View, x0, x1);
            // [r-grafikler] Two units (a current and a voltage, say): the second on its own axis at the right, each series
            // scaled on its unit's axis, so neither is flattened by the other's range.
            var units = live.Select(s => s.Unit).Distinct().ToList();
            bool twin = units.Count == 2;
            // the y axis over what is shown
            (double Lo, double Hi) RangeOf(IEnumerable<PlotSeries> series) =>
                PlotZoom.YRange(series.Select(s => (s.X, new[] { s.Y, s.Lo, s.Hi })), x0, x1);

            var (y0, y1) = RangeOf(twin ? live.Where(s => s.Unit == units[0]) : live);
            ShownY = (y0, y1);
            var (r0, r1) = twin ? RangeOf(live.Where(s => s.Unit == units[1])) : (y0, y1);
            if (!double.IsFinite(y0) || !double.IsFinite(r0)) return;
            if (x1 <= x0) x1 = x0 + 1;

            // the left margin as wide as the widest y label (a noise density's "−198 dBV/√Hz" was cut off at 64 px)
            string unit = units.Count >= 1 && (units.Count == 1 || twin) ? units[0] : string.Empty;
            double top = Title.Length > 0 ? 24 : 10, plotH = Math.Max(10, h - top - 46);
            var yTicks = Ticks(y0, y1, Math.Max(2, (int)(plotH / 40))).ToList();
            double left = Math.Max(64, yTicks.Select(v => T(SiValue.Format(v, unit), text, 11.5).Width).DefaultIfEmpty(0).Max() + 12);
            var area = new Rect(left, top, Math.Max(10, w - left - 12 - (twin ? 56 : 0)), plotH);
            double X(double v) => area.Left + (v - x0) / (x1 - x0) * area.Width;
            double Y(double v) => area.Bottom - (v - y0) / (y1 - y0) * area.Height;
            double YR(double v) => area.Bottom - (v - r0) / (r1 - r0) * area.Height;
            Func<double, double> YOf(PlotSeries s) => twin && s.Unit == units[1] ? YR : Y;

            foreach (double v in yTicks)
            {
                dc.DrawLine(grid, new Point(area.Left, Y(v)), new Point(area.Right, Y(v)));
                var ft = T(SiValue.Format(v, unit), text, 11.5);
                dc.DrawText(ft, new Point(area.Left - ft.Width - 6, Y(v) - ft.Height / 2));
            }

            if (twin)
            {
                foreach (double v in Ticks(r0, r1, Math.Max(2, (int)(area.Height / 40))))
                {
                    var ft = T(SiValue.Format(v, units[1]), text, 11.5);
                    dc.DrawText(ft, new Point(area.Right + 6, YR(v) - ft.Height / 2));
                }
            }

            var minorBrush = grid.Brush.Clone();
            minorBrush.Opacity = 0.45;
            var minor = new Pen(minorBrush, 1);
            int xCount = Math.Max(2, (int)(area.Width / 90));
            foreach (var (v, major) in LogX ? LogTicks(x0, x1, xCount) : Ticks(x0, x1, xCount).Select(t => (t, true)))
            {
                if (!major)
                {
                    dc.DrawLine(minor, new Point(X(v), area.Top), new Point(X(v), area.Bottom));
                    continue;
                }

                dc.DrawLine(grid, new Point(X(v), area.Top), new Point(X(v), area.Bottom));
                var ft = T(XTickLabel?.Invoke(v) ?? v.ToString("0.###", CultureInfo.InvariantCulture), text, 11.5);
                dc.DrawText(ft, new Point(X(v) - ft.Width / 2, area.Bottom + 4));
            }

            var xl = T(XLabel, text, 11.5);
            dc.DrawText(xl, new Point(area.Right - xl.Width, area.Bottom + 18));
            _vx0 = x0;
            _vx1 = x1;
            _varea = area;
            dc.PushClip(new RectangleGeometry(area));
            foreach (var s in live) DrawBand(dc, s, X, YOf(s));
            foreach (var s in live) DrawSeries(dc, s, area, X, YOf(s));
            if (Cursor is double cur && cur >= x0 && cur <= x1)
            {
                var pen = new Pen(Res("B.Text", Brushes.White), 1);
                dc.DrawLine(pen, new Point(X(cur), area.Top), new Point(X(cur), area.Bottom));
            }

            foreach (var (mx, mc) in Marks)
            {
                if (mx < x0 || mx > x1) continue;
                var tick = new Pen(new SolidColorBrush(mc), 2);
                dc.DrawLine(tick, new Point(X(mx), area.Top), new Point(X(mx), area.Top + 7));
            }

            var markPen = new Pen(Res("B.Accent", Brushes.DeepSkyBlue), 1) { DashStyle = new DashStyle(new[] { 3.0, 3.0 }, 0) };
            foreach (var (m, name) in new[] { (MarkA, "A"), (MarkB, "B") })
            {
                if (m is not double mv || mv < x0 || mv > x1) continue;
                dc.DrawLine(markPen, new Point(X(mv), area.Top), new Point(X(mv), area.Bottom));
                var label = T(name, Res("B.Accent", Brushes.DeepSkyBlue), 11.5);
                dc.DrawText(label, new Point(X(mv) + 3, area.Bottom - label.Height - 2));
            }

            if (_boxFrom is Point boxFrom)
            {
                double bx0 = Math.Max(area.Left, Math.Min(boxFrom.X, _boxTo)), bx1 = Math.Min(area.Right, Math.Max(boxFrom.X, _boxTo));
                var accent = Res("B.Accent", Brushes.DeepSkyBlue) as SolidColorBrush;
                var fill = new SolidColorBrush(Color.FromArgb(0x30, accent?.Color.R ?? 0, accent?.Color.G ?? 0xBF, accent?.Color.B ?? 0xFF));
                dc.DrawRectangle(fill, new Pen(accent ?? Brushes.DeepSkyBlue, 1), new Rect(bx0, area.Top, Math.Max(0, bx1 - bx0), area.Height));
            }

            dc.Pop();
            if (MarkA is double a)
            {
                // [r-grafikler] the cursors' readout, top right of the plot
                var lines = new List<string>();
                string F(double v, string u) => SiValue.Format(v, u);
                string XF(double v) => XTickLabel?.Invoke(v) ?? v.ToString("0.#####", CultureInfo.InvariantCulture);
                lines.Add(MarkB is double b0 ? $"A {XF(a)} · B {XF(b0)} · Δ {XF(b0 - a)}" + (Math.Abs(b0 - a) > 1e-12 && XLabel.StartsWith("t", StringComparison.Ordinal) ? $" · 1/Δ {SiValue.Format(1 / Math.Abs(b0 - a), "Hz")}" : string.Empty) : $"A {XF(a)}");
                foreach (var s in live.Where(x => !x.Dashed).Take(4))
                {
                    double ya = ValueAt(s, a);
                    lines.Add(MarkB is double b1 ? $"{s.Name}: {F(ya, s.Unit)} → {F(ValueAt(s, b1), s.Unit)} (Δ {F(ValueAt(s, b1) - ya, s.Unit)})" : $"{s.Name}: {F(ya, s.Unit)}");
                }

                var texts = lines.Select(l => T(l, Res("B.Text", Brushes.White), 11.5)).ToList();
                double bw = texts.Max(t => t.Width) + 14, bh = texts.Sum(t => t.Height) + 10;
                var box = new Rect(area.Right - bw - 6, area.Top + 6, bw, bh);
                dc.DrawRectangle(Res("B.Raised", Brushes.Black), new Pen(Res("B.Border", Brushes.DimGray), 1), box);
                double ty = box.Top + 5;
                foreach (var t in texts)
                {
                    dc.DrawText(t, new Point(box.Left + 7, ty));
                    ty += t.Height;
                }
            }

            double lx = area.Left + 8, ly = area.Bottom + 18;
            foreach (var s in live)
            {
                var b = new SolidColorBrush(s.Color);
                dc.DrawRectangle(b, null, new Rect(lx, ly + 4, 10, 3));
                var ft = T(s.Name, text, 11.5);
                dc.DrawText(ft, new Point(lx + 14, ly - 2));
                lx += ft.Width + 30;
            }
        }

        /// <summary>[r-grafikler] A series' value at x, linear between its samples.</summary>
        private static double ValueAt(PlotSeries s, double x)
        {
            var xs = s.X;
            if (xs.Length == 0) return double.NaN;
            if (x <= xs[0]) return s.Y[0];
            if (x >= xs[^1]) return s.Y[^1];
            int lo = 0, hi = xs.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (xs[mid] <= x) lo = mid;
                else hi = mid;
            }

            double f = (x - xs[lo]) / Math.Max(1e-300, xs[hi] - xs[lo]);
            return s.Y[lo] + (s.Y[hi] - s.Y[lo]) * f;
        }

        private static void DrawBand(DrawingContext dc, PlotSeries s, Func<double, double> X, Func<double, double> Y)
        {
            if (s.Lo == null || s.Hi == null || s.Lo.Length != s.X.Length || s.Hi.Length != s.X.Length || s.X.Length < 2) return;
            int step = Math.Max(1, s.X.Length / 1500);
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(X(s.X[0]), Y(s.Hi[0])), true, true);
                for (int i = step; i < s.X.Length; i += step) g.LineTo(new Point(X(s.X[i]), Y(s.Hi[i])), false, false);
                for (int i = s.X.Length - 1; i >= 0; i -= step) g.LineTo(new Point(X(s.X[i]), Y(s.Lo[i])), false, false);
            }

            geo.Freeze();
            var fill = new SolidColorBrush(Color.FromArgb(0x40, s.Color.R, s.Color.G, s.Color.B));
            fill.Freeze();
            dc.DrawGeometry(fill, null, geo);
        }

        private static void DrawSeries(DrawingContext dc, PlotSeries s, Rect area, Func<double, double> X, Func<double, double> Y)
        {
            // Round joins: the min/max column turns back on itself, and a mitred turn-back throws a spike up to ten times
            // the pen's half width past the curve (a comb of false peaks wherever two samples share a pixel column).
            var pen = new Pen(new SolidColorBrush(s.Color), 1.4) { LineJoin = PenLineJoin.Round };
            if (s.Dashed) pen.DashStyle = new DashStyle(new[] { 4.0, 3.0 }, 0);
            pen.Freeze();
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                bool started = false;
                int n = s.X.Length;
                // Min/max per pixel column keeps peaks visible at any zoom.
                int px = -1;
                double lo = 0, hi = 0, first = 0, last = 0;
                void Flush()
                {
                    if (px < 0) return;
                    double x = area.Left + px + 0.5;
                    var a = new Point(x, Y(first));
                    if (!started)
                    {
                        g.BeginFigure(a, false, false);
                        started = true;
                    }
                    else g.LineTo(a, true, false);
                    if (hi != lo)
                    {
                        g.LineTo(new Point(x, Y(lo)), true, false);
                        g.LineTo(new Point(x, Y(hi)), true, false);
                    }

                    g.LineTo(new Point(x, Y(last)), true, false);
                }

                for (int i = 0; i < n; i++)
                {
                    double v = s.Y[i];
                    if (!double.IsFinite(v))
                    {
                        if (s.BreakAtNaN)
                        {
                            Flush();
                            started = false;
                            px = -1;
                        }

                        continue;
                    }
                    int c = (int)(X(s.X[i]) - area.Left);
                    if (c != px)
                    {
                        Flush();
                        px = c;
                        lo = hi = first = last = v;
                    }
                    else
                    {
                        if (v < lo) lo = v;
                        if (v > hi) hi = v;
                        last = v;
                    }
                }

                Flush();
            }

            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }

        /// <summary>
        /// Ticks on a log₁₀ axis over [a, b]: decades labelled, 2…9 between them as unlabelled lines; under two decades 2 and 5
        /// are labelled too; over count decades only every n-th decade, without the lines between.
        /// </summary>
        public static IEnumerable<(double X, bool Major)> LogTicks(double a, double b, int count)
        {
            double span = b - a;
            int step = Math.Max(1, (int)Math.Ceiling(span / Math.Max(1, count)));
            bool fine = span < 2;
            for (int d = (int)Math.Floor(a); d <= (int)Math.Ceiling(b); d++)
            {
                for (int m = 1; m <= 9; m++)
                {
                    if (step > 1 && m > 1) break;
                    double x = d + Math.Log10(m);
                    if (x < a - 1e-9 || x > b + 1e-9) continue;
                    bool major = m == 1 ? ((d % step) + step) % step == 0 : fine && (m == 2 || m == 5);
                    yield return (x, major);
                }
            }
        }

        /// <summary>Round tick values (1, 2, 5 × 10ⁿ) covering [a, b].</summary>
        public static IEnumerable<double> Ticks(double a, double b, int count)
        {
            double raw = (b - a) / Math.Max(1, count);
            double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double step = raw / mag < 1.5 ? mag : raw / mag < 3.5 ? 2 * mag : raw / mag < 7.5 ? 5 * mag : 10 * mag;
            for (double v = Math.Ceiling(a / step) * step; v <= b + step * 1e-9; v += step) yield return Math.Abs(v) < step * 1e-9 ? 0 : v;
        }

        /// <summary>Blue → cyan → green → yellow → red scale for a value in [0, 1] (stress, temperature).</summary>
        public static Color Heat(double t)
        {
            t = Math.Clamp(double.IsFinite(t) ? t : 0, 0, 1);
            double r = Math.Clamp(1.5 - Math.Abs(4 * t - 3), 0, 1);
            double g = Math.Clamp(1.5 - Math.Abs(4 * t - 2), 0, 1);
            double b = Math.Clamp(1.5 - Math.Abs(4 * t - 1), 0, 1);
            return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        }

        /// <summary>Blue – white – red scale for a signed value in [−1, 1] (vorticity, pressure).</summary>
        public static Color Diverging(double t)
        {
            t = Math.Clamp(double.IsFinite(t) ? t : 0, -1, 1);
            byte k = (byte)(255 * (1 - Math.Abs(t)));
            return t >= 0 ? Color.FromRgb(255, k, k) : Color.FromRgb(k, k, 255);
        }
    }
}
