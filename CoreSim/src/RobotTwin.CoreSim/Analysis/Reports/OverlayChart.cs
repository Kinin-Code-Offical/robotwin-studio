using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>
    /// [deney-csv-karsilastirma] A result with what it is compared with: the simulation (with the band its runs spread over),
    /// a measurement and an analytic curve on one time axis, as SVG or as a PNG drawn here (flat colours, no smoothing).
    /// </summary>
    public sealed class OverlayChart
    {
        public sealed class Series
        {
            public string Name = string.Empty;
            public double[] Time = Array.Empty<double>();
            public double[] Values = Array.Empty<double>();
            public uint Colour;   // 0xRRGGBB
            public bool Dots;
        }

        public string Title { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;

        /// <summary>[belge-goruntu-kalan] The horizontal axis's unit ("s" for time; "%" for a strain).</summary>
        public string XUnit { get; set; } = "s";
        public List<Series> Lines { get; } = new List<Series>();

        /// <summary>The simulation's spread: lower and upper values on <see cref="BandTime"/>.</summary>
        public double[] BandTime { get; set; } = Array.Empty<double>();

        public double[] BandLow { get; set; } = Array.Empty<double>();
        public double[] BandHigh { get; set; } = Array.Empty<double>();

        public const uint Simulated = 0xBC4C00, Measured = 0x0969DA, Formula = 0x1A7F37, BandColour = 0xF6D7C3, Axis = 0xD0D7DE, Text = 0x57606A;

        private (double T0, double T1, double Lo, double Hi) Bounds()
        {
            var ts = Lines.SelectMany(s => s.Time).Concat(BandTime).Where(double.IsFinite).ToList();
            var vs = Lines.SelectMany(s => s.Values).Concat(BandLow).Concat(BandHigh).Where(double.IsFinite).ToList();
            if (ts.Count == 0 || vs.Count == 0) return (0, 1, 0, 1);
            double lo = vs.Min(), hi = vs.Max();
            if (hi - lo < 1e-12)
            {
                lo -= 0.5;
                hi += 0.5;
            }

            double pad = (hi - lo) * 0.05;
            return (ts.Min(), Math.Max(ts.Max(), ts.Min() + 1e-9), lo - pad, hi + pad);
        }

        public string Svg(int width = 760, int height = 300)
        {
            var inv = CultureInfo.InvariantCulture;
            var (t0, t1, lo, hi) = Bounds();
            const int left = 56, right = 12, top = 28, bottom = 30;
            double X(double t) => left + (t - t0) / (t1 - t0) * (width - left - right);
            double Y(double v) => height - bottom - (v - lo) / (hi - lo) * (height - top - bottom);
            string C(uint c) => "#" + c.ToString("X6", inv);
            string F(double v) => v.ToString("0.#", inv);
            var s = new StringBuilder();
            s.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"").Append(width).Append("\" height=\"").Append(height).Append("\" viewBox=\"0 0 ").Append(width).Append(' ').Append(height).Append("\">");
            s.Append("<rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>");
            if (BandTime.Length > 1)
            {
                s.Append("<polygon fill=\"").Append(C(BandColour)).Append("\" stroke=\"none\" points=\"");
                for (int i = 0; i < BandTime.Length; i++) s.Append(F(X(BandTime[i]))).Append(',').Append(F(Y(BandHigh[i]))).Append(' ');
                for (int i = BandTime.Length - 1; i >= 0; i--) s.Append(F(X(BandTime[i]))).Append(',').Append(F(Y(BandLow[i]))).Append(' ');
                s.Append("\"/>");
            }

            s.Append("<rect x=\"").Append(left).Append("\" y=\"").Append(top).Append("\" width=\"").Append(width - left - right).Append("\" height=\"").Append(height - top - bottom)
             .Append("\" fill=\"none\" stroke=\"").Append(C(Axis)).Append("\"/>");
            foreach (var line in Lines)
            {
                if (line.Dots)
                {
                    for (int i = 0; i < line.Time.Length; i++)
                        if (double.IsFinite(line.Values[i]))
                            s.Append("<circle cx=\"").Append(F(X(line.Time[i]))).Append("\" cy=\"").Append(F(Y(line.Values[i]))).Append("\" r=\"2\" fill=\"").Append(C(line.Colour)).Append("\"/>");
                    continue;
                }

                s.Append("<polyline fill=\"none\" stroke-width=\"1.5\" stroke=\"").Append(C(line.Colour)).Append("\" points=\"");
                for (int i = 0; i < line.Time.Length; i++)
                    if (double.IsFinite(line.Values[i])) s.Append(F(X(line.Time[i]))).Append(',').Append(F(Y(line.Values[i]))).Append(' ');
                s.Append("\"/>");
            }

            void Label(double x, double y, string text, string anchor) =>
                s.Append("<text x=\"").Append(F(x)).Append("\" y=\"").Append(F(y)).Append("\" font-family=\"sans-serif\" font-size=\"11\" fill=\"").Append(C(Text))
                 .Append("\" text-anchor=\"").Append(anchor).Append("\">").Append(System.Security.SecurityElement.Escape(text)).Append("</text>");
            Label(left, height - 10, t0.ToString("G4", inv) + " " + XUnit, "start");
            Label(width - right, height - 10, t1.ToString("G4", inv) + " " + XUnit, "end");
            Label(left - 4, top + 10, hi.ToString("G4", inv), "end");
            Label(left - 4, height - bottom, lo.ToString("G4", inv), "end");
            double kx = left;
            foreach (var line in Lines)
            {
                s.Append("<rect x=\"").Append(F(kx)).Append("\" y=\"10\" width=\"10\" height=\"10\" fill=\"").Append(C(line.Colour)).Append("\"/>");
                Label(kx + 14, 19, line.Name, "start");
                kx += 24 + 7 * line.Name.Length;
            }

            if (Unit.Length > 0) Label(width - right, 19, Unit, "end");
            return s.Append("</svg>\n").ToString();
        }

        /// <summary>The same chart as RGB pixels (for PNG): lines one pixel wide, the band filled, the frame drawn; no text.</summary>
        public byte[] Pixels(int width, int height)
        {
            var (t0, t1, lo, hi) = Bounds();
            const int left = 8, right = 8, top = 8, bottom = 8;
            double X(double t) => left + (t - t0) / (t1 - t0) * (width - left - right - 1);
            double Y(double v) => height - bottom - 1 - (v - lo) / (hi - lo) * (height - top - bottom - 1);
            var px = new byte[width * height * 3];
            for (int i = 0; i < px.Length; i++) px[i] = 255;
            void Put(int x, int y, uint c)
            {
                if (x < 0 || y < 0 || x >= width || y >= height) return;
                int k = (y * width + x) * 3;
                px[k] = (byte)(c >> 16);
                px[k + 1] = (byte)(c >> 8);
                px[k + 2] = (byte)c;
            }

            void Line(double x0, double y0, double x1, double y1, uint c)
            {
                int n = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0))) + 1;
                for (int i = 0; i <= n; i++)
                {
                    double f = n == 0 ? 0 : i / (double)n;
                    Put((int)Math.Round(x0 + (x1 - x0) * f), (int)Math.Round(y0 + (y1 - y0) * f), c);
                }
            }

            for (int i = 0; i + 1 < BandTime.Length; i++)
            {
                int xa = (int)Math.Round(X(BandTime[i])), xb = (int)Math.Round(X(BandTime[i + 1]));
                for (int x = xa; x <= Math.Max(xa, xb); x++)
                {
                    double f = xb == xa ? 0 : (x - xa) / (double)(xb - xa);
                    double yl = Y(BandLow[i] + (BandLow[i + 1] - BandLow[i]) * f), yh = Y(BandHigh[i] + (BandHigh[i + 1] - BandHigh[i]) * f);
                    for (int y = (int)Math.Round(Math.Min(yl, yh)); y <= (int)Math.Round(Math.Max(yl, yh)); y++) Put(x, y, BandColour);
                }
            }

            Line(left, top, width - right - 1, top, Axis);
            Line(left, height - bottom - 1, width - right - 1, height - bottom - 1, Axis);
            Line(left, top, left, height - bottom - 1, Axis);
            Line(width - right - 1, top, width - right - 1, height - bottom - 1, Axis);
            foreach (var s in Lines)
            {
                if (s.Dots)
                {
                    for (int i = 0; i < s.Time.Length; i++)
                        if (double.IsFinite(s.Values[i]))
                        {
                            int cx = (int)Math.Round(X(s.Time[i])), cy = (int)Math.Round(Y(s.Values[i]));
                            for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++) Put(cx + dx, cy + dy, s.Colour);
                        }

                    continue;
                }

                double? px0 = null, py0 = null;
                for (int i = 0; i < s.Time.Length; i++)
                {
                    if (!double.IsFinite(s.Values[i]))
                    {
                        px0 = null;
                        continue;
                    }

                    double x = X(s.Time[i]), y = Y(s.Values[i]);
                    if (px0 is double a && py0 is double b) Line(a, b, x, y, s.Colour);
                    px0 = x;
                    py0 = y;
                }
            }

            return px;
        }
    }
}
