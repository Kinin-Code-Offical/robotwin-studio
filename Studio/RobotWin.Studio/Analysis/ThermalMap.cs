using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RobotTwin.CoreSim.Analysis;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-isi] A heated part seen from above as a thermal map: the field smooth between its cells in one of three palettes
    /// (rainbow, the thermal camera's iron, grey), a °C scale beside it, the hottest and coldest points marked and labelled,
    /// every heat source (a board's components) with its temperature, the temperature and position under the pointer, and a
    /// line dragged across the map whose temperature profile <see cref="Profile"/> gives (a chart draws it), and [r-isi-2] a
    /// box dragged with Shift held whose lowest, highest and mean temperature it labels (a thermal camera's region box).
    /// </summary>
    public sealed class ThermalMap : FrameworkElement
    {
        public enum MapPalette { Rainbow, Iron, Grey }

        private ThermalResult? _result;
        private int _frame;
        private double _lo, _hi;   // the result's range over every frame: colours stay put while replaying
        private double[] _top = Array.Empty<double>();
        private BitmapSource? _image;
        private Rect _map;
        private Point? _hover;
        private (Point A, Point B)? _line;   // in the part's metres (x right, y up from the grid's corner)
        private Point? _dragFrom;
        private (Point A, Point B)? _region;   // [r-isi-2] the region box, in the part's metres
        private bool _boxDrag;
        private MapPalette _palette = MapPalette.Rainbow;

        public ThermalMap()
        {
            ClipToBounds = true;
            Cursor = Cursors.Cross;
            ToolTip = Shell.Lang.T("Sürükleyerek bir çizgi çizin: boyundaki sıcaklık sağda çizilir. Shift ile sürükleyin: kutunun içindeki en düşük, en yüksek ve ortalama sıcaklık");
        }

        /// <summary>The line's profile changed (a new part, frame or line).</summary>
        public event Action? ProfileChanged;

        public MapPalette Palette
        {
            get => _palette;
            set
            {
                _palette = value;
                _image = null;
                InvalidateVisual();
            }
        }

        public void Show(ThermalResult? result, int frame)
        {
            if (!ReferenceEquals(result, _result))
            {
                _result = result;
                _line = null;
                _region = null;
                (_lo, _hi) = Range(result);
            }

            _frame = result == null ? 0 : Math.Clamp(frame, 0, Math.Max(0, result.Frames.Count - 1));
            _top = Top(result, _frame);
            _image = null;
            if (_line == null && result != null && Hottest() is { } hot) _line = (new Point(0, hot.Y), new Point(result.Nx * result.Dx, hot.Y));
            InvalidateVisual();
            ProfileChanged?.Invoke();
        }

        /// <summary>The temperature along the line: distance from its start (mm) and °C, 200 points.</summary>
        public (double[] Mm, double[] C) Profile()
        {
            if (_result == null || _line is not { } l || _top.Length == 0) return (Array.Empty<double>(), Array.Empty<double>());
            const int n = 200;
            double len = (l.B - l.A).Length;
            var mm = new double[n];
            var c = new double[n];
            for (int k = 0; k < n; k++)
            {
                double f = k / (double)(n - 1);
                var p = l.A + (l.B - l.A) * f;
                mm[k] = f * len * 1000;
                c[k] = At(p.X, p.Y);
            }

            return (mm, c);
        }

        /// <summary>[r-isi-2] The region box from fractions of the part's width and depth (snapshots, scripts).</summary>
        public void SetRegion(double fx0, double fy0, double fx1, double fy1)
        {
            if (_result is not { } r) return;
            double w = r.Nx * r.Dx, d = r.Ny * r.Dy;
            _region = (new Point(fx0 * w, fy0 * d), new Point(fx1 * w, fy1 * d));
            InvalidateVisual();
        }

        /// <summary>[r-isi-2] The lowest, highest and mean temperature of the cells whose centres lie in the box (NaN when none).</summary>
        public (double Min, double Max, double Mean, int Cells) RegionStats()
        {
            if (_result is not { } r || _region is not { } box || _top.Length != r.Nx * r.Ny) return (double.NaN, double.NaN, double.NaN, 0);
            double x0 = Math.Min(box.A.X, box.B.X), x1 = Math.Max(box.A.X, box.B.X), y0 = Math.Min(box.A.Y, box.B.Y), y1 = Math.Max(box.A.Y, box.B.Y);
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity, sum = 0;
            int n = 0;
            for (int j = 0; j < r.Ny; j++)
            {
                double y = (j + 0.5) * r.Dy;
                if (y < y0 || y > y1) continue;
                for (int i = 0; i < r.Nx; i++)
                {
                    double x = (i + 0.5) * r.Dx, v = _top[j * r.Nx + i];
                    if (x < x0 || x > x1 || !double.IsFinite(v)) continue;
                    lo = Math.Min(lo, v);
                    hi = Math.Max(hi, v);
                    sum += v;
                    n++;
                }
            }

            if (n == 0)
            {
                // a box narrower than a cell: the temperature at its middle
                double c = At((x0 + x1) / 2, (y0 + y1) / 2);
                return (c, c, c, double.IsFinite(c) ? 1 : 0);
            }

            return (lo, hi, sum / n, n);
        }

        // ================================================================ the field

        private static (double Lo, double Hi) Range(ThermalResult? r)
        {
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            if (r != null)
                foreach (var f in r.Frames)
                    foreach (var v in f)
                        if (double.IsFinite(v))
                        {
                            lo = Math.Min(lo, v);
                            hi = Math.Max(hi, v);
                        }

            if (!(hi >= lo)) return (20, 21);
            if (hi - lo < 0.5) hi = lo + 0.5;
            return (lo, hi);
        }

        /// <summary>Each column's hottest layer (the top view a thermal camera would see of the hottest side).</summary>
        private static double[] Top(ThermalResult? r, int frame)
        {
            if (r == null || frame >= r.Frames.Count) return Array.Empty<double>();
            var f = r.Frames[frame];
            int nx = r.Nx, ny = r.Ny, nz = r.Nz;
            if (f.Length < nx * ny * nz) return Array.Empty<double>();
            var top = new double[nx * ny];
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    double m = double.NaN;
                    for (int k = 0; k < nz; k++)
                    {
                        double v = f[(k * ny + j) * nx + i];
                        if (double.IsFinite(v) && !(v <= m)) m = v;
                    }

                    top[j * nx + i] = m;
                }

            return top;
        }

        /// <summary>The temperature at a point of the part (metres), bilinear between cell centres.</summary>
        private double At(double x, double y)
        {
            if (_result is not { } r || _top.Length == 0) return double.NaN;
            double fx = Math.Clamp(x / r.Dx - 0.5, 0, r.Nx - 1), fy = Math.Clamp(y / r.Dy - 0.5, 0, r.Ny - 1);
            int i = Math.Min((int)fx, r.Nx - 2), j = Math.Min((int)fy, r.Ny - 2);
            if (r.Nx < 2 || r.Ny < 2) return _top[0];
            double u = fx - i, v = fy - j;
            double a = _top[j * r.Nx + i], b = _top[j * r.Nx + i + 1], c = _top[(j + 1) * r.Nx + i], d = _top[(j + 1) * r.Nx + i + 1];
            return (a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + d * u) * v;
        }

        private (double X, double Y, double C)? Hottest() => Extreme(true);

        private (double X, double Y, double C)? Extreme(bool hottest)
        {
            if (_result is not { } r || _top.Length == 0) return null;
            int best = -1;
            for (int k = 0; k < _top.Length; k++)
                if (double.IsFinite(_top[k]) && (best < 0 || (hottest ? _top[k] > _top[best] : _top[k] < _top[best]))) best = k;
            if (best < 0) return null;
            return (((best % r.Nx) + 0.5) * r.Dx, ((best / r.Nx) + 0.5) * r.Dy, _top[best]);
        }

        public Color ColourOf(double t) => _palette switch
        {
            MapPalette.Iron => Iron(t),
            MapPalette.Grey => Grey(t),
            _ => LinePlot.Heat(t),
        };

        /// <summary>A thermal camera's iron palette: black, deep blue, purple, red, orange, yellow, near white.</summary>
        public static Color Iron(double t)
        {
            var stops = new (double T, byte R, byte G, byte B)[]
            {
                (0.00, 0x00, 0x00, 0x00), (0.15, 0x1E, 0x0C, 0x5A), (0.35, 0x78, 0x10, 0x8C), (0.55, 0xD2, 0x2B, 0x3C),
                (0.75, 0xF5, 0x7F, 0x0F), (0.90, 0xFC, 0xD3, 0x3A), (1.00, 0xFF, 0xFB, 0xE6),
            };
            t = double.IsFinite(t) ? Math.Clamp(t, 0, 1) : 0;
            for (int k = 1; k < stops.Length; k++)
            {
                if (t > stops[k].T) continue;
                var (t0, r0, g0, b0) = stops[k - 1];
                var (t1, r1, g1, b1) = stops[k];
                double f = (t - t0) / (t1 - t0);
                return Color.FromRgb((byte)(r0 + (r1 - r0) * f), (byte)(g0 + (g1 - g0) * f), (byte)(b0 + (b1 - b0) * f));
            }

            return Color.FromRgb(0xFF, 0xFB, 0xE6);
        }

        private static Color Grey(double t)
        {
            byte g = (byte)(255 * (double.IsFinite(t) ? Math.Clamp(t, 0, 1) : 0));
            return Color.FromRgb(g, g, g);
        }

        private BitmapSource? Image()
        {
            if (_image != null || _result is not { } r || _top.Length != r.Nx * r.Ny) return _image;
            int nx = r.Nx, ny = r.Ny;
            var px = new byte[nx * ny * 4];
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    double v = _top[j * nx + i];
                    var c = double.IsFinite(v) ? ColourOf((v - _lo) / (_hi - _lo)) : Color.FromRgb(40, 40, 46);
                    int o = ((ny - 1 - j) * nx + i) * 4;
                    px[o] = c.B;
                    px[o + 1] = c.G;
                    px[o + 2] = c.R;
                    px[o + 3] = 255;
                }

            var bmp = BitmapSource.Create(nx, ny, 96, 96, PixelFormats.Bgra32, null, px, nx * 4);
            bmp.Freeze();
            return _image = bmp;
        }

        // ================================================================ drawing

        private Point ToScreen(double x, double y) =>
            _result is { } r ? new Point(_map.Left + x / (r.Nx * r.Dx) * _map.Width, _map.Bottom - y / (r.Ny * r.Dy) * _map.Height) : default;

        private Point ToPart(Point s) =>
            _result is { } r
                ? new Point(Math.Clamp((s.X - _map.Left) / _map.Width, 0, 1) * r.Nx * r.Dx, Math.Clamp((_map.Bottom - s.Y) / _map.Height, 0, 1) * r.Ny * r.Dy)
                : default;

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(TryFindResource("B.Base") as Brush ?? Brushes.Black, null, new Rect(0, 0, w, h));
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var face = new Typeface("Segoe UI");
            var muted = TryFindResource("B.TextMuted") as Brush ?? Brushes.Gray;
            FormattedText T(string s, Brush brush, double size = 11) => new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dpi);
            if (_result is not { } r || Image() is not { } img)
            {
                var none = T(Shell.Lang.T("Isınması hesaplanan parça yok"), muted, 12);
                dc.DrawText(none, new Point((w - none.Width) / 2, (h - none.Height) / 2));
                return;
            }

            // the map keeps the part's proportions, the scale on its right
            const double bar = 64, pad = 10;
            double aspect = r.Nx * r.Dx / (r.Ny * r.Dy);
            double aw = Math.Max(10, w - bar - 2 * pad), ah = Math.Max(10, h - 2 * pad - 18);
            double mw = Math.Min(aw, ah * aspect), mh = mw / aspect;
            _map = new Rect(pad + (aw - mw) / 2, pad + 18 + (ah - mh) / 2, mw, mh);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);   // smooth between cells
            dc.DrawImage(img, _map);
            dc.DrawRectangle(null, new Pen(muted, 1), _map);

            // the scale
            var scale = new Rect(w - bar + 4, _map.Top, 12, _map.Height);
            for (int k = 0; k < 64; k++)
            {
                double y0 = scale.Bottom - (k + 1) * scale.Height / 64;
                dc.DrawRectangle(new SolidColorBrush(ColourOf((k + 0.5) / 64)), null, new Rect(scale.Left, y0, scale.Width, scale.Height / 64 + 0.5));
            }

            for (int k = 0; k <= 5; k++)
            {
                double v = _lo + (_hi - _lo) * k / 5;
                var t = T(v.ToString("0.#", CultureInfo.InvariantCulture) + " °C", muted, 10);
                dc.DrawText(t, new Point(scale.Right + 4, scale.Bottom - k * scale.Height / 5 - t.Height / 2));
            }

            var white = Brushes.White;
            var box = new SolidColorBrush(Color.FromRgb(0x1C, 0x1D, 0x22));
            var placed = new List<Rect>();
            void Label(Point at, string text, Point towards)
            {
                var t = T(text, white, 11);
                // the label beside the point, pushed inside the map, joined to it by a leader line
                double lx = at.X + (towards.X >= 0 ? 14 : -14 - t.Width - 8), ly = at.Y + (towards.Y >= 0 ? 10 : -10 - t.Height - 4);
                lx = Math.Clamp(lx, _map.Left + 2, _map.Right - t.Width - 10);
                ly = Math.Clamp(ly, _map.Top + 2, _map.Bottom - t.Height - 6);
                var rect = new Rect(lx, ly, t.Width + 8, t.Height + 4);
                // a label already there: step down (then up) until this one is clear of it
                for (int tries = 1; tries <= 8 && placed.Any(x => x.IntersectsWith(rect)); tries++)
                {
                    double step = (rect.Height + 3) * ((tries + 1) / 2) * (tries % 2 == 1 ? 1 : -1);
                    rect.Y = Math.Clamp(ly + step, _map.Top + 2, Math.Max(_map.Top + 2, _map.Bottom - rect.Height - 2));
                }

                placed.Add(rect);
                dc.DrawLine(new Pen(white, 1), at, new Point(Math.Clamp(at.X, rect.Left, rect.Right), Math.Clamp(at.Y, rect.Top, rect.Bottom)));
                dc.DrawRectangle(box, new Pen(white, 1), rect);
                dc.DrawText(t, new Point(rect.Left + 4, rect.Top + 2));
            }

            var centre = new Point(_map.Left + _map.Width / 2, _map.Top + _map.Height / 2);
            Vector Away(Point p) => p - centre;
            foreach (var (name, x, y) in r.Sources)
            {
                var p = ToScreen(x, y);
                dc.DrawEllipse(null, new Pen(white, 1.2), p, 4, 4);
                Label(p, name + "  " + At(x, y).ToString("0.0", CultureInfo.InvariantCulture) + " °C", new Point(Away(p).X, Away(p).Y));
            }

            if (Extreme(true) is { } hot)
            {
                var p = ToScreen(hot.X, hot.Y);
                Cross(dc, p, white);
                Label(p, "max " + hot.C.ToString("0.0", CultureInfo.InvariantCulture) + " °C", new Point(-Away(p).X, -Away(p).Y));
            }

            if (Extreme(false) is { } cold && cold.C < (Extreme(true)?.C ?? cold.C) - 0.05)
            {
                var p = ToScreen(cold.X, cold.Y);
                Cross(dc, p, white);
                Label(p, "min " + cold.C.ToString("0.0", CultureInfo.InvariantCulture) + " °C", new Point(-Away(p).X, -Away(p).Y));
            }

            if (_line is { } l)
            {
                Point a = ToScreen(l.A.X, l.A.Y), b = ToScreen(l.B.X, l.B.Y);
                dc.DrawLine(new Pen(Brushes.Black, 3), a, b);
                dc.DrawLine(new Pen(white, 1.5) { DashStyle = DashStyles.Dash }, a, b);
                foreach (var (p, name) in new[] { (a, "A"), (b, "B") })
                {
                    dc.DrawEllipse(box, new Pen(white, 1), p, 7, 7);
                    var t = T(name, white, 10);
                    dc.DrawText(t, new Point(p.X - t.Width / 2, p.Y - t.Height / 2));
                }
            }

            if (_region is { } reg)
            {
                // [r-isi-2] the region box and its numbers
                Point a = ToScreen(Math.Min(reg.A.X, reg.B.X), Math.Max(reg.A.Y, reg.B.Y)), b = ToScreen(Math.Max(reg.A.X, reg.B.X), Math.Min(reg.A.Y, reg.B.Y));
                var rect = new Rect(a, b);
                dc.DrawRectangle(null, new Pen(Brushes.Black, 3), rect);
                dc.DrawRectangle(null, new Pen(white, 1.5) { DashStyle = DashStyles.Dot }, rect);
                var (lo, hi, mean, cells) = RegionStats();
                if (cells > 0)
                {
                    var inv = CultureInfo.InvariantCulture;
                    var t = T(string.Format(inv, "{0} {1:0.0} · {2} {3:0.0} · {4} {5:0.0} °C", Shell.Lang.T("en düşük"), lo, Shell.Lang.T("en yüksek"), hi, Shell.Lang.T("ortalama"), mean), white, 11);
                    double ly = rect.Top - t.Height - 8 >= _map.Top ? rect.Top - t.Height - 8 : rect.Bottom + 4;
                    double lx = Math.Clamp(rect.Left, _map.Left + 2, Math.Max(_map.Left + 2, _map.Right - t.Width - 10));
                    var back = new Rect(lx, ly, t.Width + 8, t.Height + 4);
                    dc.DrawRectangle(box, new Pen(white, 1), back);
                    dc.DrawText(t, new Point(back.Left + 4, back.Top + 2));
                }
            }

            // the reading under the pointer, or the part and its size
            string head = _hover is { } hv && _map.Contains(hv) && ToPart(hv) is var q
                ? string.Format(CultureInfo.InvariantCulture, "x {0:0.0} mm, y {1:0.0} mm:  {2:0.0} °C", q.X * 1000, q.Y * 1000, At(q.X, q.Y))
                : string.Format(CultureInfo.InvariantCulture, "{0} · {1:0} × {2:0} mm", r.Name, r.Nx * r.Dx * 1000, r.Ny * r.Dy * 1000);
            dc.DrawText(T(head, TryFindResource("B.Text") as Brush ?? Brushes.White, 12), new Point(pad, 4));
        }

        private static void Cross(DrawingContext dc, Point p, Brush brush)
        {
            var pen = new Pen(brush, 1.5);
            dc.DrawLine(pen, new Point(p.X - 7, p.Y), new Point(p.X + 7, p.Y));
            dc.DrawLine(pen, new Point(p.X, p.Y - 7), new Point(p.X, p.Y + 7));
            dc.DrawEllipse(null, pen, p, 4, 4);
        }

        // ================================================================ the line

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            var p = e.GetPosition(this);
            if (_result == null || !_map.Contains(p)) return;
            _dragFrom = p;
            _boxDrag = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;   // [r-isi-2] Shift: a region box, not a line
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _hover = e.GetPosition(this);
            if (_dragFrom is { } from && (_hover.Value - from).Length > 4)
            {
                if (_boxDrag) _region = (ToPart(from), ToPart(_hover.Value));
                else _line = (ToPart(from), ToPart(_hover.Value));
            }
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_dragFrom == null) return;
            _dragFrom = null;
            ReleaseMouseCapture();
            ProfileChanged?.Invoke();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = null;
            InvalidateVisual();
        }
    }
}
