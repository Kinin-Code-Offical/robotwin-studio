using System;
using System.Collections.Generic;
using System.Numerics;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [tel-ucuz] A convex solid's faces and corners laid side by side, to be asked several at a time: a wheel has two hundred
    /// faces, and a wire that lies against one asks after all of them for every piece and every bit, eight times a step. The
    /// answers are those of the faces asked one after another, to the last bit.
    /// </summary>
    internal sealed class HullFaces
    {
        private readonly double[] _x, _y, _z, _lo, _hi;   // each face's direction (of length one) and how far the corners reach along it
        private readonly double[] _px, _py, _pz, _po;     // the faces as they are given: direction and offset
        private readonly double[] _vx, _vy, _vz;          // the corners
        private readonly double[] _pc;                    // how far the solid's middle is past each face (below nought: it is inside)
        private readonly Vec3 _middle;
        private readonly int _faces, _corners;

        /// <summary>The faces this was made of: another array, another solid.</summary>
        internal readonly HullPlane[] Of;

        internal HullFaces(HullPlane[] planes, (double Lo, double Hi)[] spans, IReadOnlyList<Vec3> corners, Vec3 middle)
        {
            Of = planes;
            int w = Vector<double>.Count;
            _faces = planes.Length;
            _corners = corners.Count;
            int n = (_faces + w - 1) / w * w, m = (_corners + w - 1) / w * w;
            _x = new double[n];
            _y = new double[n];
            _z = new double[n];
            _lo = new double[n];
            _hi = new double[n];
            _px = new double[n];
            _py = new double[n];
            _pz = new double[n];
            _po = new double[n];
            _pc = new double[n];
            _middle = middle;
            for (int k = 0; k < n; k++)
            {
                // (what fills the last row up bounds nothing)
                (_lo[k], _hi[k], _po[k], _pc[k]) = (double.NegativeInfinity, double.PositiveInfinity, double.PositiveInfinity, -1);
                if (k >= _faces) continue;
                var d = planes[k].Normal;
                (_px[k], _py[k], _pz[k], _po[k]) = (d.X, d.Y, d.Z, planes[k].Offset);
                _pc[k] = planes[k].Distance(middle);
                double nl = d.Length;
                if (nl < 1e-9) continue;
                d /= nl;
                (_x[k], _y[k], _z[k]) = (d.X, d.Y, d.Z);
                (_lo[k], _hi[k]) = spans[k];
            }

            _vx = new double[m];
            _vy = new double[m];
            _vz = new double[m];
            for (int k = 0; k < m && _corners > 0; k++)
            {
                var v = corners[Math.Min(k, _corners - 1)];
                (_vx[k], _vy[k], _vz[k]) = (v.X, v.Y, v.Z);
            }
        }

        /// <summary>
        /// The faces that can matter to a piece of wire while neither of its ends has gone farther than <see cref="Slack"/> from
        /// where it was asked about.
        /// </summary>
        internal sealed class FewFaces
        {
            public HullFaces? Of;
            public Vec3 A, B;
            public double R, Sure;
            public int[] Faces = new int[16];
            public int Count;
        }

        /// <summary>How far (m) a piece may go before its faces are looked for again.</summary>
        internal const double Slack = 0.001;

        /// <summary>
        /// Finds the faces that can matter to a piece near here. How deep the piece is along a face changes by no more than its
        /// ends move, so one that is deeper than the least by twice the slack is never the least one, nor the one that parts
        /// them; and none that both ends are well within cuts the stretch in the solid.
        /// </summary>
        internal void Near(Vec3 a, Vec3 b, double r, FewFaces few)
        {
            (few.Of, few.A, few.B, few.R, few.Count) = (this, a, b, r, 0);
            int w = Vector<double>.Count, n = _x.Length;
            Vector<double> ax = new Vector<double>(a.X), ay = new Vector<double>(a.Y), az = new Vector<double>(a.Z);
            Vector<double> bx = new Vector<double>(b.X), by = new Vector<double>(b.Y), bz = new Vector<double>(b.Z);
            var vr = new Vector<double>(r);
            var all = new Vector<double>(double.MaxValue);
            for (int k = 0; k < n; k += w) all = Least(all, Depth(k, ax, ay, az, bx, by, bz, vr, out _));
            double least = double.MaxValue;
            for (int q = 0; q < w; q++) least = Math.Min(least, all[q]);
            all = new Vector<double>(Math.Max(least, 0) + 2.001 * Slack);
            var edge = new Vector<double>(-1.001 * Slack);
            for (int k = 0; k < n; k += w)
            {
                var depth = Depth(k, ax, ay, az, bx, by, bz, vr, out var past);
                if (Vector.GreaterThanAll(depth, all) && Vector.LessThanAll(past, edge)) continue;
                for (int q = 0; q < w && k + q < _faces; q++)
                {
                    if (depth[q] > all[q] && past[q] < edge[q]) continue;
                    if (few.Count == few.Faces.Length) Array.Resize(ref few.Faces, 2 * few.Count);
                    few.Faces[few.Count++] = k + q;
                }
            }

            few.Sure = SureWithin((a + b) * 0.5) + 1.001 * Slack;
        }

        // how deep the piece is along the faces from k on, and how far its farther end is past them
        private Vector<double> Depth(int k, Vector<double> ax, Vector<double> ay, Vector<double> az, Vector<double> bx, Vector<double> by, Vector<double> bz, Vector<double> r, out Vector<double> past)
        {
            Vector<double> x = new Vector<double>(_x, k), y = new Vector<double>(_y, k), z = new Vector<double>(_z, k), hi = new Vector<double>(_hi, k);
            var pa = ax * x + ay * y + az * z;
            var pb = bx * x + by * y + bz * z;
            var far = Most(pa, pb);
            past = far - hi - r;
            return Least(hi - (Least(pa, pb) - r), far + r - new Vector<double>(_lo, k));
        }

        /// <summary>A distance the place is surely within of the solid: to where the way to its middle comes into it; endless where the middle is not inside.</summary>
        private double SureWithin(Vec3 p)
        {
            Vector<double> x = new Vector<double>(p.X), y = new Vector<double>(p.Y), z = new Vector<double>(p.Z), share = Vector<double>.Zero, inside = new Vector<double>(-1e-9);
            int w = Vector<double>.Count;
            for (int k = 0; k < _px.Length; k += w)
            {
                var c = new Vector<double>(_pc, k);
                if (!Vector.LessThanAll(c, inside)) return double.PositiveInfinity;
                var d = new Vector<double>(_px, k) * x + new Vector<double>(_py, k) * y + new Vector<double>(_pz, k) * z - new Vector<double>(_po, k);
                share = Most(share, Vector.ConditionalSelect(Vector.GreaterThan(d, Vector<double>.Zero), d / (d - c), Vector<double>.Zero));
            }

            double s = 0;
            for (int q = 0; q < w; q++) s = Math.Max(s, share[q]);
            return s * (p - _middle).Length;
        }

        /// <summary><see cref="Overlaps(Vec3,Vec3,double,out double,out Vec3,out double,out double)"/>, of the faces that can matter there.</summary>
        internal bool Overlaps(FewFaces few, Vec3 a, Vec3 b, double r, out double best, out Vec3 way, out double from, out double to)
        {
            best = double.MaxValue;
            way = Vec3.Zero;
            (from, to) = (0, 1);
            int by = -1;
            for (int n = 0; n < few.Count; n++)
            {
                int k = few.Faces[n];
                double pa = a.X * _x[k] + a.Y * _y[k] + a.Z * _z[k], pb = b.X * _x[k] + b.Y * _y[k] + b.Z * _z[k];
                double up = _hi[k] - (Math.Min(pa, pb) - r), down = Math.Max(pa, pb) + r - _lo[k];
                if (up <= 0 || down <= 0) return false;
                if (up < best) (best, by) = (up, 2 * k);
                if (down < best) (best, by) = (down, 2 * k + 1);
                double oa = pa - _hi[k] - r, ob = pb - _hi[k] - r;
                if (oa > 0 && ob < oa) from = Math.Max(from, oa / (oa - ob));
                if (ob > 0 && oa < ob) to = Math.Min(to, oa / (oa - ob));
            }

            if (by < 0) return true;
            way = new Vec3(_x[by >> 1], _y[by >> 1], _z[by >> 1]);
            if ((by & 1) != 0) way = -way;
            return true;
        }

        /// <summary>
        /// Whether a piece of wire from <paramref name="a"/> to <paramref name="b"/>, <paramref name="r"/> thick, overlaps the
        /// solid along every face's direction; if so, the least way out (its length and direction) and the stretch of the piece
        /// (0 to 1) that is within <paramref name="r"/> of the solid by its faces.
        /// </summary>
        internal bool Overlaps(Vec3 a, Vec3 b, double r, out double best, out Vec3 way, out double from, out double to)
        {
            best = double.MaxValue;
            way = Vec3.Zero;
            (from, to) = (0, 1);
            int w = Vector<double>.Count, n = _x.Length;
            Vector<double> ax = new Vector<double>(a.X), ay = new Vector<double>(a.Y), az = new Vector<double>(a.Z);
            Vector<double> bx = new Vector<double>(b.X), by = new Vector<double>(b.Y), bz = new Vector<double>(b.Z);
            var vr = new Vector<double>(r);
            var least = new Vector<double>(double.MaxValue);
            for (int k = 0; k < n; k += w)
            {
                Vector<double> x = new Vector<double>(_x, k), y = new Vector<double>(_y, k), z = new Vector<double>(_z, k);
                var pa = ax * x + ay * y + az * z;
                var pb = bx * x + by * y + bz * z;
                var up = new Vector<double>(_hi, k) - (Least(pa, pb) - vr);
                var down = Most(pa, pb) + vr - new Vector<double>(_lo, k);
                var both = Least(up, down);
                if (Vector.LessThanOrEqualAny(both, Vector<double>.Zero)) return false;
                least = Least(least, both);
            }

            for (int q = 0; q < w; q++) best = Math.Min(best, least[q]);
            var vb = new Vector<double>(best);
            bool found = false;
            for (int k = 0; k < n; k += w)
            {
                Vector<double> x = new Vector<double>(_x, k), y = new Vector<double>(_y, k), z = new Vector<double>(_z, k), hi = new Vector<double>(_hi, k);
                var pa = ax * x + ay * y + az * z;
                var pb = bx * x + by * y + bz * z;
                if (!found)
                {
                    // (the first that gives it, as they come)
                    var up = hi - (Least(pa, pb) - vr);
                    var down = Most(pa, pb) + vr - new Vector<double>(_lo, k);
                    if (Vector.EqualsAny(up, vb) || Vector.EqualsAny(down, vb))
                        for (int q = 0; q < w && !found; q++)
                        {
                            if (up[q] == best) (found, way) = (true, new Vec3(_x[k + q], _y[k + q], _z[k + q]));
                            else if (down[q] == best) (found, way) = (true, -new Vec3(_x[k + q], _y[k + q], _z[k + q]));
                        }
                }

                Vector<double> oa = pa - hi - vr, ob = pb - hi - vr;
                if (!Vector.GreaterThanAny(Most(oa, ob), Vector<double>.Zero)) continue;
                for (int q = 0; q < w; q++)
                {
                    double past = oa[q], then = ob[q];
                    if (past > 0 && then < past) from = Math.Max(from, past / (past - then));
                    if (then > 0 && past < then) to = Math.Min(to, past / (past - then));
                }
            }

            return true;
        }

        // (as Vector.Min and Max, without their care for what is no number)
        private static Vector<double> Least(Vector<double> a, Vector<double> b) => Vector.ConditionalSelect(Vector.LessThan(a, b), a, b);

        private static Vector<double> Most(Vector<double> a, Vector<double> b) => Vector.ConditionalSelect(Vector.GreaterThan(a, b), a, b);

        /// <summary>How far the corners reach along a direction, lowest and highest.</summary>
        internal void Reach(Vec3 n, out double lo, out double hi)
        {
            Vector<double> x = new Vector<double>(n.X), y = new Vector<double>(n.Y), z = new Vector<double>(n.Z);
            Vector<double> least = new Vector<double>(double.MaxValue), most = new Vector<double>(double.MinValue);
            int w = Vector<double>.Count;
            for (int k = 0; k < _vx.Length; k += w)
            {
                var q = new Vector<double>(_vx, k) * x + new Vector<double>(_vy, k) * y + new Vector<double>(_vz, k) * z;
                least = Least(least, q);
                most = Most(most, q);
            }

            (lo, hi) = (double.MaxValue, double.MinValue);
            for (int q = 0; q < w; q++) (lo, hi) = (Math.Min(lo, least[q]), Math.Max(hi, most[q]));
        }

        /// <summary>
        /// Whether a place is within a distance of the solid, where its faces settle it: no (false) past one of them by that much,
        /// yes (true) where the way to the solid's middle comes into it sooner, null where neither says.
        /// </summary>
        internal bool? Within(Vec3 p, double distance)
        {
            Vector<double> x = new Vector<double>(p.X), y = new Vector<double>(p.Y), z = new Vector<double>(p.Z), far = new Vector<double>(distance);
            var share = Vector<double>.Zero;
            var inside = new Vector<double>(-1e-9);
            int w = Vector<double>.Count;
            bool holds = true;
            for (int k = 0; k < _px.Length; k += w)
            {
                var d = new Vector<double>(_px, k) * x + new Vector<double>(_py, k) * y + new Vector<double>(_pz, k) * z - new Vector<double>(_po, k);
                if (Vector.GreaterThanOrEqualAny(d, far)) return false;
                var c = new Vector<double>(_pc, k);
                holds &= Vector.LessThanAll(c, inside);
                share = Most(share, d / (d - c));   // (a face it is inside of: below nought, or over one where the middle is the nearer, and then d is below nought)
            }

            double s = 0;
            for (int q = 0; q < w; q++) s = Math.Max(s, share[q]);
            return holds && s < 1 && s * (p - _middle).Length < distance ? true : (bool?)null;
        }
    }
}
