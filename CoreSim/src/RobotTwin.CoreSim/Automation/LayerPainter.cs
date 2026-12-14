using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-katman] Smooth lines, arrows, rings and short texts drawn over a picture through its camera (a pinhole or parallel
    /// rays, as <see cref="RayCamera"/> sends them). What lies behind a body is drawn fainter, not left out: a centre of mass is
    /// inside its part.
    /// </summary>
    internal sealed class LayerPainter
    {
        private readonly byte[] _data;
        private readonly int _channels, _w, _h;
        private readonly Vec3 _eye;
        private readonly Quat _look;
        private readonly double _f, _perPixel;
        private readonly float[]? _depth;
        private readonly double _slack;
        private readonly List<(int X0, int Y0, int X1, int Y1)> _texts = new List<(int, int, int, int)>();

        /// <param name="data">The picture's bytes, three or four a pixel, drawn over in place.</param>
        /// <param name="depth">Each pixel's distance along its ray (m); null: nothing hides anything.</param>
        public LayerPainter(byte[] data, int channels, int w, int h, Vec3 eye, Quat look, double fovDeg, double orthoHeight, float[]? depth, double distance)
        {
            (_data, _channels, _w, _h, _eye, _look, _depth) = (data, channels, w, h, eye, look, depth);
            _f = w / 2.0 / Math.Tan(fovDeg * Math.PI / 360);
            _perPixel = orthoHeight > 0 ? orthoHeight / h : 0;
            _slack = Math.Max(2e-4, 2e-3 * distance);
            Unit = Math.Max(1, Math.Min(w, h) / 360.0);
        }

        /// <summary>How many pixels a line one thick is at this picture's size.</summary>
        public double Unit { get; }

        /// <summary>Metres a pixel covers at a distance from the camera.</summary>
        public double MetresPerPixel(double distance) => _perPixel > 0 ? _perPixel : distance / _f;

        private Vec3 ToCamera(Vec3 p) => _look.InverseRotate(p - _eye);

        private (double U, double V) Flat(Vec3 c) => _perPixel > 0
            ? (_w / 2.0 - 0.5 - c.Y / _perPixel, _h / 2.0 - 0.5 - c.Z / _perPixel)
            : (_w / 2.0 - 0.5 - _f * c.Y / c.X, _h / 2.0 - 0.5 - _f * c.Z / c.X);

        /// <summary>The pixel a point falls on and whether nothing is in front of it; null behind the camera.</summary>
        public (double U, double V, bool Seen)? PixelOf(Vec3 p)
        {
            var c = ToCamera(p);
            if (c.X < 1e-3) return null;
            var (u, v) = Flat(c);
            int x = (int)Math.Round(u), y = (int)Math.Round(v);
            bool inside = x >= 0 && y >= 0 && x < _w && y < _h;
            return (u, v, inside && !Hidden(x, y, _perPixel > 0 ? c.X : c.Length));
        }

        private bool Hidden(int x, int y, double along)
        {
            if (_depth == null) return false;
            float seen = _depth[y * _w + x];
            return float.IsFinite(seen) && seen > 0 && along > seen + _slack;
        }

        private void Blend(int x, int y, (double R, double G, double B) c, double a)
        {
            if (x < 0 || y < 0 || x >= _w || y >= _h || !(a > 0)) return;
            a = Math.Min(1, a);
            int k = (y * _w + x) * _channels;
            _data[k] = (byte)Math.Round(_data[k] + (255 * c.R - _data[k]) * a);
            _data[k + 1] = (byte)Math.Round(_data[k + 1] + (255 * c.G - _data[k + 1]) * a);
            _data[k + 2] = (byte)Math.Round(_data[k + 2] + (255 * c.B - _data[k + 2]) * a);
            if (_channels == 4) _data[k + 3] = (byte)Math.Max(_data[k + 3], Math.Round(255 * a));
        }

        private static readonly (double, double, double) Dark = (0.06, 0.07, 0.09);

        /// <summary>A line between two points, <paramref name="width"/> pixels thick, with a dark rim when <paramref name="rim"/>; what is behind a body at <paramref name="hidden"/>.</summary>
        public void Line(Vec3 a, Vec3 b, (double, double, double) colour, double width, double hidden = 0.35, bool rim = false)
        {
            var ca = ToCamera(a);
            var cb = ToCamera(b);
            const double near = 1e-3;
            if (ca.X < near && cb.X < near) return;
            if (ca.X < near) ca += (cb - ca) * ((near - ca.X) / (cb.X - ca.X));
            else if (cb.X < near) cb += (ca - cb) * ((near - cb.X) / (ca.X - cb.X));
            var (ua, va) = Flat(ca);
            var (ub, vb) = Flat(cb);

            // the part of it over the picture
            double lo = 0, hi = 1, du = ub - ua, dv = vb - va;
            bool Clip(double p, double q)
            {
                if (Math.Abs(p) < 1e-12) return q >= 0;
                double r = q / p;
                if (p < 0) lo = Math.Max(lo, r);
                else hi = Math.Min(hi, r);
                return lo <= hi;
            }

            double pad = width + 3;
            if (!Clip(-du, ua + pad) || !Clip(du, _w + pad - ua) || !Clip(-dv, va + pad) || !Clip(dv, _h + pad - va)) return;

            // how far along its ray the line is at the share t of its way over the picture
            double Along(double t, double u, double v)
            {
                if (_perPixel > 0) return ca.X + (cb.X - ca.X) * t;
                double x = 1 / ((1 - t) / ca.X + t / cb.X), nx = (u + 0.5 - _w / 2.0) / _f, ny = (v + 0.5 - _h / 2.0) / _f;
                return x * Math.Sqrt(1 + nx * nx + ny * ny);
            }

            bool flat = Math.Abs(du) >= Math.Abs(dv);
            double length = Math.Sqrt(du * du + dv * dv), across = length < 1e-9 ? 1 : (flat ? Math.Abs(du) : Math.Abs(dv)) / length;
            double from = flat ? ua + du * lo : va + dv * lo, to = flat ? ua + du * hi : va + dv * hi;
            if (from > to) (from, to) = (to, from);
            for (int pass = rim ? 0 : 1; pass < 2; pass++)
            {
                double radius = width / 2 + (pass == 0 ? 1 : 0), reach = (radius + 1) / across;
                var ink = pass == 0 ? Dark : colour;
                for (int m = (int)Math.Round(from); m <= (int)Math.Round(to); m++)
                {
                    double t = (flat ? du : dv) is var d && Math.Abs(d) < 1e-9 ? 0 : Math.Max(lo, Math.Min(hi, (m - (flat ? ua : va)) / d));
                    double middle = flat ? va + dv * t : ua + du * t, along = Along(t, flat ? m : middle, flat ? middle : m);
                    for (int n = (int)Math.Floor(middle - reach); n <= (int)Math.Ceiling(middle + reach); n++)
                    {
                        double cover = Math.Min(1, radius + 0.5 - Math.Abs(n - middle) * across);
                        if (cover <= 0) continue;
                        int x = flat ? m : n, y = flat ? n : m;
                        if (x < 0 || y < 0 || x >= _w || y >= _h) continue;
                        if (Hidden(x, y, along)) cover *= hidden;
                        Blend(x, y, ink, pass == 0 ? 0.55 * cover : cover);
                    }
                }
            }
        }

        /// <summary>An arrow in space: a shaft and a filled head of a steady size, shrunk for a short arrow.</summary>
        public void Arrow(Vec3 from, Vec3 to, (double, double, double) colour, double width)
        {
            var a = PixelOf(from);
            var b = PixelOf(to);
            if (a is not { } pa || b is not { } pb)
            {
                Line(from, to, colour, width, 0.5, true);
                return;
            }

            double du = pb.U - pa.U, dv = pb.V - pa.V, length = Math.Sqrt(du * du + dv * dv);
            Dot(from, 1.1 * width, colour);
            if (length < 1.5) return;
            double head = Math.Min(5.2 * width, 0.6 * length), share = 1 - 0.8 * head / length;
            Line(from, from + (to - from) * share, colour, width, 0.5, true);
            Head(pb.U, pb.V, du / length, dv / length, head, colour);
        }

        /// <summary>A filled arrow head with its tip at a pixel, pointing along (du, dv).</summary>
        private void Head(double u, double v, double du, double dv, double head, (double, double, double) colour)
        {
            double half = 0.42 * head;
            for (int pass = 0; pass < 2; pass++)
            {
                double grow = pass == 0 ? 1 : 0, slope = Math.Sqrt(head * head + half * half);
                for (int y = (int)Math.Floor(v - head - 2); y <= v + head + 2; y++)
                    for (int x = (int)Math.Floor(u - head - 2); x <= u + head + 2; x++)
                    {
                        double back = (u - x) * du + (v - y) * dv, side = Math.Abs((x - u) * dv - (y - v) * du);
                        double inside = Math.Min(head - back, (back * half - side * head) / slope) + grow + 0.5;
                        Blend(x, y, pass == 0 ? Dark : colour, (pass == 0 ? 0.55 : 1) * Math.Min(1, inside));
                    }
            }
        }

        /// <summary>A filled dot of a radius in pixels with a dark rim.</summary>
        public void Dot(Vec3 at, double radius, (double, double, double) colour)
        {
            if (PixelOf(at) is not { } p) return;
            for (int y = (int)Math.Floor(p.V - radius - 2); y <= p.V + radius + 2; y++)
                for (int x = (int)Math.Floor(p.U - radius - 2); x <= p.U + radius + 2; x++)
                {
                    double d = Math.Sqrt((x - p.U) * (x - p.U) + (y - p.V) * (y - p.V));
                    Blend(x, y, Dark, 0.6 * Math.Min(1, radius + 1.5 - d));
                    Blend(x, y, colour, Math.Min(1, radius + 0.5 - d));
                }
        }

        /// <summary>The sign of a centre of mass: a disc of two dark and two light quarters.</summary>
        public void Quartered(Vec3 at, double radius, (double, double, double) colour)
        {
            if (PixelOf(at) is not { } p) return;
            for (int y = (int)Math.Floor(p.V - radius - 2); y <= p.V + radius + 2; y++)
                for (int x = (int)Math.Floor(p.U - radius - 2); x <= p.U + radius + 2; x++)
                {
                    double dx = x - p.U, dy = y - p.V, d = Math.Sqrt(dx * dx + dy * dy);
                    Blend(x, y, Dark, Math.Min(1, radius + 1.5 - d));
                    Blend(x, y, dx * dy > 0 ? colour : (0.97, 0.97, 0.97), Math.Min(1, radius + 0.5 - d));
                }
        }

        /// <summary>A turning arrow: three quarters of a ring round an axis by the right hand, its head at its end.</summary>
        public void Turn(Vec3 centre, Vec3 axis, double radius, (double, double, double) colour, double width)
        {
            var n = axis.Normalized();
            var e1 = n.AnyPerpendicular().Normalized();
            var e2 = n.Cross(e1);
            const int parts = 36;
            Vec3 At(double s) => centre + (e1 * Math.Cos(1.5 * Math.PI * s) + e2 * Math.Sin(1.5 * Math.PI * s)) * radius;
            for (int i = 0; i < parts - 1; i++) Line(At(i / (double)parts), At((i + 1) / (double)parts), colour, width, 0.5, true);
            if (PixelOf(At(1 - 1.5 / parts)) is { } a && PixelOf(At(1)) is { } b)
            {
                double du = b.U - a.U, dv = b.V - a.V, l = Math.Sqrt(du * du + dv * dv), head = Math.Min(4.5 * width, 1.2 * radius / MetresPerPixel((centre - _eye).Length));
                if (l > 1e-6) Head(b.U + du / l * head * 0.4, b.V + dv / l * head * 0.4, du / l, dv / l, head, colour);
            }
        }

        /// <summary>A short text beside a point on a dark plate; left out where it would lie over an earlier one.</summary>
        public bool Text(Vec3 at, string text)
        {
            if (PixelOf(at) is not { } p || p.U < 0 || p.V < 0 || p.U >= _w || p.V >= _h) return false;
            int s = Math.Max(1, (int)Math.Round(Unit * 1.3)), pad = s + 1, width = pad * 2 - s, height = 6 * s + 2 * pad, gap = (int)Math.Round(5 * Unit);
            foreach (char c in text) width += (Glyph(c)[0].Length + 1) * s;
            foreach (var (x0, y0) in new[] { ((int)p.U + gap, (int)p.V - height / 2), ((int)p.U - gap - width, (int)p.V - height / 2), ((int)p.U - width / 2, (int)p.V - gap - height), ((int)p.U - width / 2, (int)p.V + gap) })
            {
                var box = (X0: x0, Y0: y0, X1: x0 + width, Y1: y0 + height);
                if (box.X0 < 0 || box.Y0 < 0 || box.X1 > _w || box.Y1 > _h) continue;
                if (_texts.Exists(t => box.X0 < t.X1 && t.X0 < box.X1 && box.Y0 < t.Y1 && t.Y0 < box.Y1)) continue;
                _texts.Add(box);
                for (int y = box.Y0; y < box.Y1; y++)
                    for (int x = box.X0; x < box.X1; x++) Blend(x, y, Dark, 0.72);
                int pen = x0 + pad;
                foreach (char c in text)
                {
                    var rows = Glyph(c);
                    for (int gy = 0; gy < rows.Length; gy++)
                        for (int gx = 0; gx < rows[gy].Length; gx++)
                            if (rows[gy][gx] == '1')
                                for (int dy = 0; dy < s; dy++)
                                    for (int dx = 0; dx < s; dx++) Blend(pen + gx * s + dx, y0 + pad + gy * s + dy, (0.97, 0.97, 0.97), 1);
                    pen += (rows[0].Length + 1) * s;
                }

                return true;
            }

            return false;
        }

        /// <summary>Three figures and the unit with its prefix: 12.3 N, 450 mN, 1.25 kN.</summary>
        public static string Short(double value, string unit)
        {
            double a = Math.Abs(value);
            var (scale, prefix) = a >= 1e6 ? (1e-6, "M") : a >= 1e3 ? (1e-3, "k") : a >= 1 || a < 1e-9 ? (1.0, "") : a >= 1e-3 ? (1e3, "m") : (1e6, "u");
            double v = value * scale;
            int digits = Math.Abs(v) >= 100 ? 0 : Math.Abs(v) >= 10 ? 1 : 2;
            return v.ToString(digits == 0 ? "0" : digits == 1 ? "0.#" : "0.##", CultureInfo.InvariantCulture) + " " + prefix + unit;
        }

        private static string[] Glyph(char c) => Letters.TryGetValue(c, out var l) ? l : ApiSession.Glyphs.TryGetValue(c, out var g) ? g : ApiSession.Glyphs[' '];

        private static readonly Dictionary<char, string[]> Letters = new Dictionary<char, string[]>
        {
            ['N'] = new[] { "1001", "1101", "1011", "1001", "1001" }, ['m'] = new[] { "00000", "11010", "10101", "10101", "10101" },
            ['M'] = new[] { "10001", "11011", "10101", "10001", "10001" }, ['k'] = new[] { "100", "101", "110", "110", "101" },
            ['g'] = new[] { "0000", "0111", "1001", "1001", "0111", "0001", "0110" }, ['u'] = new[] { "0000", "1010", "1010", "1110", "1001" },
            ['°'] = new[] { "111", "101", "111", "000", "000" }, ['·'] = new[] { "0", "0", "1", "0", "0" },
            ['.'] = new[] { "0", "0", "0", "0", "1" }, [' '] = new[] { "0", "0", "0", "0", "0" }
        };
    }
}
