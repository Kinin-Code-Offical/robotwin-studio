using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RobotTwin.CoreSim.Models3D.Shapes;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Models3D
{
    /// <summary>
    /// [bas-isik] Paints a part's printed face without a window: each shape by the share of every pixel it covers, text in
    /// the strokes a board's legend is printed with (<see cref="StrokeFont"/>), as wide as the text was laid out.
    /// </summary>
    public static class PicturePainter
    {
        private static readonly ConditionalWeakTable<ModelPicture, PaintedPicture> Painted = new ConditionalWeakTable<ModelPicture, PaintedPicture>();

        /// <summary>The painted face, painted once.</summary>
        public static PaintedPicture Of(ModelPicture picture) => Painted.GetValue(picture, Paint);

        public static PaintedPicture Paint(ModelPicture picture)
        {
            var on = new Canvas(picture.Width, picture.Height);
            var places = new Stack<MatrixTransform>();
            var at = new MatrixTransform(1, 0, 0, 1, 0, 0);
            foreach (var mark in picture.Marks)
                switch (mark.Shape)
                {
                    case PictureShape.Push:
                        places.Push(at);
                        at = Then(mark.Placement!, at);
                        break;
                    case PictureShape.Pop:
                        if (places.Count > 0) at = places.Pop();
                        break;
                    case PictureShape.Rectangle:
                    {
                        var r = mark.Rect;
                        if (mark.Fill is { } fill) on.Fill(new[] { Moved(Rounded(r.X, r.Y, r.Width, r.Height, mark.RadiusX, mark.RadiusY), at) }, fill.Color);
                        if (mark.Pen is not { Thickness: > 0 } pen) break;
                        double h = pen.Thickness / 2;
                        var outer = Rounded(r.X - h, r.Y - h, r.Width + 2 * h, r.Height + 2 * h, mark.RadiusX > 0 ? mark.RadiusX + h : 0, mark.RadiusY > 0 ? mark.RadiusY + h : 0);
                        var rings = new List<Point[]> { Moved(outer, at) };
                        if (r.Width > 2 * h && r.Height > 2 * h) rings.Add(Moved(Rounded(r.X + h, r.Y + h, r.Width - 2 * h, r.Height - 2 * h, Math.Max(0, mark.RadiusX - h), Math.Max(0, mark.RadiusY - h)), at));
                        on.Fill(rings, pen.Brush.Color, evenOdd: true);
                        break;
                    }

                    case PictureShape.Ellipse:
                    {
                        if (mark.Fill is { } fill) on.Fill(new[] { Moved(Oval(mark.From, mark.RadiusX, mark.RadiusY), at) }, fill.Color);
                        if (mark.Pen is not { Thickness: > 0 } pen) break;
                        double h = pen.Thickness / 2;
                        var rings = new List<Point[]> { Moved(Oval(mark.From, mark.RadiusX + h, mark.RadiusY + h), at) };
                        if (mark.RadiusX > h && mark.RadiusY > h) rings.Add(Moved(Oval(mark.From, mark.RadiusX - h, mark.RadiusY - h), at));
                        on.Fill(rings, pen.Brush.Color, evenOdd: true);
                        break;
                    }

                    case PictureShape.Line:
                        if (mark.Pen is { } line) Stroke(on, new[] { mark.From, mark.To }, false, line, at);
                        break;
                    case PictureShape.Path when mark.Path is { Points.Count: > 1 } path:
                        if (mark.Fill is { } area) on.Fill(new[] { Moved(path.Points.ToArray(), at) }, area.Color);
                        if (mark.Pen is { } edge) Stroke(on, path.Points, path.Closed, edge, at);
                        break;
                    case PictureShape.Text:
                        Write(on, mark.Text!, mark.From, at);
                        break;
                }

            return on.Done();
        }

        /// <summary>A placement inside another.</summary>
        private static MatrixTransform Then(MatrixTransform a, MatrixTransform b) => new MatrixTransform(
            a.M11 * b.M11 + a.M12 * b.M21, a.M11 * b.M12 + a.M12 * b.M22, a.M21 * b.M11 + a.M22 * b.M21, a.M21 * b.M12 + a.M22 * b.M22,
            a.X * b.M11 + a.Y * b.M21 + b.X, a.X * b.M12 + a.Y * b.M22 + b.Y);

        private static Point Moved(Point p, MatrixTransform m) => new Point(p.X * m.M11 + p.Y * m.M21 + m.X, p.X * m.M12 + p.Y * m.M22 + m.Y);

        private static Point[] Moved(Point[] points, MatrixTransform m)
        {
            var to = new Point[points.Length];
            for (int i = 0; i < to.Length; i++) to[i] = Moved(points[i], m);
            return to;
        }

        // (no side of it further than a fiftieth of a pixel inside the round)
        private static int Around(double r) => Math.Max(12, Math.Min(256, (int)Math.Ceiling(Math.PI / Math.Acos(1 - 0.02 / Math.Max(1, r)))));

        private static Point[] Oval(Point centre, double rx, double ry)
        {
            int n = Around(Math.Max(rx, ry));
            var p = new Point[n];
            for (int i = 0; i < n; i++) p[i] = new Point(centre.X + rx * Math.Cos(2 * Math.PI * i / n), centre.Y + ry * Math.Sin(2 * Math.PI * i / n));
            return p;
        }

        private static Point[] Rounded(double x, double y, double w, double h, double rx, double ry)
        {
            rx = Math.Min(rx, w / 2);
            ry = Math.Min(ry, h / 2);
            if (!(rx > 0 && ry > 0)) return new[] { new Point(x, y), new Point(x + w, y), new Point(x + w, y + h), new Point(x, y + h) };
            int n = Math.Max(3, Around(Math.Max(rx, ry)) / 4);
            var p = new Point[4 * (n + 1)];
            for (int c = 0; c < 4; c++)
                for (int i = 0; i <= n; i++)
                {
                    double a = Math.PI / 2 * (c + 2 + i / (double)n), cx = c is 1 or 2 ? x + w - rx : x + rx, cy = c >= 2 ? y + h - ry : y + ry;
                    p[c * (n + 1) + i] = new Point(cx + rx * Math.Cos(a), cy + ry * Math.Sin(a));
                }

            return p;
        }

        /// <summary>A line of straight pieces: each piece its own band, rounded where the pen is and where two of them meet.</summary>
        private static void Stroke(Canvas on, IReadOnlyList<Point> points, bool closed, Pen pen, MatrixTransform at)
        {
            double r = pen.Thickness / 2;
            if (!(r > 0)) return;
            var bands = new List<Point[]>();
            int n = points.Count, pieces = closed ? n : n - 1;
            for (int i = 0; i < pieces; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % n];
                double dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy);
                if (l > 1e-9)
                {
                    double nx = -dy / l * r, ny = dx / l * r;
                    bands.Add(Moved(new[] { new Point(a.X + nx, a.Y + ny), new Point(b.X + nx, b.Y + ny), new Point(b.X - nx, b.Y - ny), new Point(a.X - nx, a.Y - ny) }, at));
                }

                bool first = i == 0 && !closed, last = i == pieces - 1 && !closed;
                if (first ? pen.StartLineCap == PenLineCap.Round : true) bands.Add(Moved(Oval(a, r, r), at));
                if (last && pen.EndLineCap == PenLineCap.Round) bands.Add(Moved(Oval(b, r, r), at));
            }

            on.Fill(bands, pen.Brush.Color);
        }

        /// <summary>
        /// A line of text whose layout starts at a place: capitals 0.7 of its size high standing on its baseline, drawn as wide as it
        /// was laid out.
        /// </summary>
        private static void Write(Canvas on, FormattedText t, Point from, MatrixTransform at)
        {
            string text = t.Text.TrimEnd();
            if (text.Length == 0) return;
            double pen = (t.Bold ? 0.13 : 0.1) * t.Size, tall = 0.7 * t.Size - pen, natural = StrokeFont.Measure(text, tall);
            if (!(natural > 0)) return;
            double wide = Math.Max(0.2, (t.Width - pen) / natural), left = from.X + pen / 2, foot = from.Y + t.Height * 0.81 - pen / 2;
            var strokes = new List<Point[]>();
            StrokeFont.Draw((x1, y1, x2, y2, _) =>
            {
                Point a = new Point(left + x1 * wide, y1), b = new Point(left + x2 * wide, y2);
                double dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy), r = pen / 2;
                if (l > 1e-9)
                {
                    double nx = -dy / l * r, ny = dx / l * r;
                    strokes.Add(Moved(new[] { new Point(a.X + nx, a.Y + ny), new Point(b.X + nx, b.Y + ny), new Point(b.X - nx, b.Y - ny), new Point(a.X - nx, a.Y - ny) }, at));
                }

                strokes.Add(Moved(Oval(a, r, r), at));
                strokes.Add(Moved(Oval(b, r, r), at));
            }, text, 0, foot, tall, pen);
            on.Fill(strokes, t.Brush.Color);
        }

        /// <summary>
        /// Pixels things are painted on one over the other: a shape's edge covers the share of a pixel that lies in it (exact along
        /// the row, four lines to a pixel down it). Colours mix as they are written (sRGB), as the app's painter mixes them.
        /// </summary>
        internal sealed class Canvas
        {
            private const int Lines = 4;
            private readonly int _w, _h;
            private readonly float[] _p;   // red, green, blue times alpha, alpha
            private readonly float[]? _metal;
            private readonly float[] _cover;
            private readonly List<(double X, int Way)> _cuts = new List<(double, int)>();

            public Canvas(int w, int h, bool metal = false)
            {
                (_w, _h) = (w, h);
                _p = new float[w * h * 4];
                _metal = metal ? new float[w * h] : null;
                _cover = new float[w];
            }

            private readonly struct Edge
            {
                public Edge(Point a, Point b)
                {
                    Way = a.Y < b.Y ? 1 : -1;
                    var (lo, hi) = a.Y < b.Y ? (a, b) : (b, a);
                    (Y0, Y1, X0, Slope) = (lo.Y, hi.Y, lo.X, (hi.X - lo.X) / (hi.Y - lo.Y));
                }

                public readonly double Y0, Y1, X0, Slope;
                public readonly int Way;
            }

            /// <summary>Fills closed outlines as one shape: what any of them covers, or with <paramref name="evenOdd"/> what an odd number of them does (a ring).</summary>
            public void Fill(IReadOnlyList<Point[]> outlines, Color colour, bool evenOdd = false, double metal = 0)
            {
                if (colour.A == 0) return;
                var edges = new List<Edge>();
                double top = double.PositiveInfinity, low = double.NegativeInfinity;
                foreach (var o in outlines)
                {
                    if (o.Length < 3) continue;
                    double area = 0;
                    if (!evenOdd)
                        for (int i = 0; i < o.Length; i++) area += o[i].X * o[(i + 1) % o.Length].Y - o[(i + 1) % o.Length].X * o[i].Y;
                    for (int i = 0; i < o.Length; i++)
                    {
                        Point a = o[i], b = o[(i + 1) % o.Length];
                        if (a.Y == b.Y) continue;
                        edges.Add(area < 0 ? new Edge(b, a) : new Edge(a, b));   // every outline the same way round, so they add up to one shape
                        top = Math.Min(top, Math.Min(a.Y, b.Y));
                        low = Math.Max(low, Math.Max(a.Y, b.Y));
                    }
                }

                if (edges.Count == 0) return;
                edges.Sort((x, y) => x.Y0.CompareTo(y.Y0));
                var live = new List<Edge>();
                int next = 0;
                for (int row = Math.Max(0, (int)Math.Floor(top)); row < _h && row < low; row++)
                {
                    int x0 = _w, x1 = 0;
                    while (next < edges.Count && edges[next].Y0 < row + 1) live.Add(edges[next++]);
                    live.RemoveAll(e => e.Y1 <= row);
                    if (live.Count == 0) continue;
                    for (int line = 0; line < Lines; line++)
                    {
                        double y = row + (line + 0.5) / Lines;
                        _cuts.Clear();
                        foreach (var e in live)
                            if (e.Y0 <= y && y < e.Y1) _cuts.Add((e.X0 + (y - e.Y0) * e.Slope, e.Way));
                        _cuts.Sort((p, q) => p.X.CompareTo(q.X));
                        int wound = 0;
                        for (int i = 0; i + 1 < _cuts.Count; i++)
                        {
                            wound += evenOdd ? 1 : _cuts[i].Way;
                            if (evenOdd ? (wound & 1) == 0 : wound == 0) continue;
                            double a = Math.Max(0, _cuts[i].X), b = Math.Min(_w, _cuts[i + 1].X);
                            if (b <= a) continue;
                            int ia = (int)a, ib = Math.Min(_w - 1, (int)b);
                            (x0, x1) = (Math.Min(x0, ia), Math.Max(x1, ib + 1));
                            if (ia == ib) _cover[ia] += (float)((b - a) / Lines);
                            else
                            {
                                _cover[ia] += (float)((ia + 1 - a) / Lines);
                                for (int x = ia + 1; x < ib; x++) _cover[x] += 1f / Lines;
                                _cover[ib] += (float)((b - ib) / Lines);
                            }
                        }
                    }

                    for (int x = x0; x < x1; x++)
                    {
                        float hides = Math.Min(1, _cover[x]) * colour.A / 255f, keeps = 1 - hides;
                        _cover[x] = 0;
                        if (!(hides > 0)) continue;
                        int k = 4 * (row * _w + x);
                        _p[k] = _p[k] * keeps + colour.R * hides;
                        _p[k + 1] = _p[k + 1] * keeps + colour.G * hides;
                        _p[k + 2] = _p[k + 2] * keeps + colour.B * hides;
                        _p[k + 3] = _p[k + 3] * keeps + hides;
                        if (_metal != null) _metal[k / 4] = (float)(_metal[k / 4] * keeps + metal * hides);
                    }
                }
            }

            /// <summary>A round-ended band from one place to another.</summary>
            public void Band(double x1, double y1, double x2, double y2, double width, Color colour, double metal = 0)
            {
                double dx = x2 - x1, dy = y2 - y1, l = Math.Sqrt(dx * dx + dy * dy), r = width / 2;
                var shapes = new List<Point[]> { Oval(new Point(x1, y1), r, r), Oval(new Point(x2, y2), r, r) };
                if (l > 1e-9)
                {
                    double nx = -dy / l * r, ny = dx / l * r;
                    shapes.Add(new[] { new Point(x1 + nx, y1 + ny), new Point(x2 + nx, y2 + ny), new Point(x2 - nx, y2 - ny), new Point(x1 - nx, y1 - ny) });
                }

                Fill(shapes, colour, false, metal);
            }

            public void Disc(double x, double y, double r, Color colour, double metal = 0) => Fill(new[] { Oval(new Point(x, y), r, r) }, colour, false, metal);

            public PaintedPicture Done()
            {
                var rgba = new byte[_p.Length];
                for (int i = 0; i < _p.Length; i += 4)
                {
                    float a = _p[i + 3];
                    if (!(a > 0)) continue;
                    for (int c = 0; c < 3; c++) rgba[i + c] = (byte)Math.Max(0, Math.Min(255, Math.Round(_p[i + c] / a)));
                    rgba[i + 3] = (byte)Math.Round(255 * Math.Min(1, a));
                }

                byte[]? metal = null;
                if (_metal != null)
                {
                    metal = new byte[_metal.Length];
                    for (int i = 0; i < metal.Length; i++) metal[i] = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, _metal[i])));
                }

                return new PaintedPicture(_w, _h, rgba, metal);
            }
        }
    }
}
