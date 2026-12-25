using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    internal sealed partial class PartSolid
    {
        /// <summary>Two parts no deeper than this in each other only touch (m).</summary>
        public const double Touch = 1e-6;

        /// <summary>Lines a side, at most: to find an overlap, to follow it to its ends, and to measure it (first and at the most).</summary>
        private const int FindLines = 512, GrowLines = 32, MeasureLines = 48, MostLines = 768;

        /// <summary>What two parts share: how much, where, and how deep across its thinnest way.</summary>
        public readonly struct Overlap
        {
            public Overlap(double volume, Vec3 centre, Vec3 min, Vec3 max, double depth) => (Volume, Centre, Min, Max, Depth) = (volume, centre, min, max, depth);

            public double Volume { get; }

            public Vec3 Centre { get; }

            public Vec3 Min { get; }

            public Vec3 Max { get; }

            public double Depth { get; }
        }

        /// <summary>
        /// The space two parts share; null when they share none or only touch. Lines are cast through both along the three axes,
        /// <paramref name="step"/> apart (m): where a line is inside both, that length times the line's cell is shared. When all of
        /// it falls between the lines it is found where an edge of one goes in through a face of the other. The overlap is then
        /// measured along its thinnest way, on lines close enough for its own size.
        /// </summary>
        public static Overlap? Between(PartSolid a, PartSolid b, double step)
        {
            Vec3 lo = Greater(a.Min, b.Min), hi = Lesser(a.Max, b.Max);
            if (hi.X - lo.X <= Touch || hi.Y - lo.Y <= Touch || hi.Z - lo.Z <= Touch) return null;
            Vec3 from = hi, to = lo;
            for (int axis = 0; axis < 3; axis++)
                if (Cast(a, b, axis, lo, hi, step, FindLines) is { } seen) (from, to) = (Lesser(from, seen.Min), Greater(to, seen.Max));
            Vec3 first = default, last = default;
            bool goesIn = to.X < from.X && GoesIn(a, b, out first, out last);
            if (goesIn) (from, to) = (Lesser(from, Greater(first, lo)), Greater(to, Lesser(last, hi)));
            if (to.X < from.X || to.Y < from.Y || to.Z < from.Z) return null;

            // what was seen is a part of it (a pin's tip lies past the face it went in through): follow it until it grows no more
            for (int look = 0; look < 12; look++)
            {
                double all = Largest(to - from), rim = Math.Max(all / GrowLines, 10 * Touch);
                Vec3 low = Greater(lo, from - All(rim)), high = Lesser(hi, to + All(rim)), nextFrom = from, nextTo = to;
                for (int axis = 0; axis < 3; axis++)
                    if (Cast(a, b, axis, Put(axis, Of(lo, axis), Of(low, (axis + 1) % 3), Of(low, (axis + 2) % 3)), Put(axis, Of(hi, axis), Of(high, (axis + 1) % 3), Of(high, (axis + 2) % 3)), 1e-9, GrowLines) is { } more)
                        (nextFrom, nextTo) = (Lesser(nextFrom, more.Min), Greater(nextTo, more.Max));
                bool grown = Largest(from - nextFrom) > rim / 2 || Largest(nextTo - to) > rim / 2;
                (from, to) = (nextFrom, nextTo);
                if (!grown) break;
            }

            // measured on more and more lines until two measures agree: thin walls need more of them than blocks do.
            // Each leans its rows another way: a wall that happens to lie along the rows of one does not lie along those of the next
            Overlap? best = null;
            double lean = Golden;
            for (int lines = MeasureLines; lines <= MostLines; lines *= 2, lean = lean > 0 ? 1 - Math.Sqrt(2) : Golden)
            {
                var rim = All(Math.Max(2 * Largest(to - from) / MeasureLines, Touch));
                Vec3 low = Greater(lo, from - rim), high = Lesser(hi, to + rim), size = high - low;
                int thin = size.X <= size.Y && size.X <= size.Z ? 0 : size.Y <= size.Z ? 1 : 2;
                if (Cast(a, b, thin, low, high, 1e-9, lines, lean) is not { } found) break;
                bool agree = best is { } before && Math.Abs(before.Volume - found.Volume) <= 0.002 * found.Volume;
                best = found;
                if (agree) break;
                // a small corner of what was looked at: look there closer (but not at each measure: a thin piece apart from the rest would be left out)
                if (Largest(found.Max - found.Min) < 0.25 * Largest(to - from)) (from, to) = (found.Min, found.Max);
            }

            return best ?? (goesIn ? new Overlap(0, (first + last) / 2, first, last, 0) : null);
        }

        private static Vec3 All(double x) => new Vec3(x, x, x);

        private static double Largest(Vec3 p) => Math.Max(p.X, Math.Max(p.Y, p.Z));

        private static Vec3 Lesser(Vec3 a, Vec3 b) => new Vec3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));

        private static Vec3 Greater(Vec3 a, Vec3 b) => new Vec3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));

        /// <summary>The lines along one axis through a box: where they go into and out of a part, sorted by line.</summary>
        private sealed class Lines
        {
            public int[] First = Array.Empty<int>();   // of each line's crossings; one more than the lines
            public double[] Height = Array.Empty<double>();
            public sbyte[] Way = Array.Empty<sbyte>();
        }

        private static Overlap? Cast(PartSolid a, PartSolid b, int axis, Vec3 lo, Vec3 hi, double step, int most, double lean = Golden)
        {
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            double su = Of(hi, u) - Of(lo, u), sv = Of(hi, v) - Of(lo, v), low = Of(lo, axis), high = Of(hi, axis);
            int nu = (int)Math.Max(1, Math.Min(most, Math.Ceiling(su / step - 1e-9))), nv = (int)Math.Max(1, Math.Min(most, Math.Ceiling(sv / step - 1e-9)));
            double du = su / nu, dv = sv / nv;
            // The lines stand on a slanted grid: every row moved along itself and every column along its own way by another share of a
            // cell. On a straight one a wall along the axes is met by all of its rows or by none, and is as thick as whole cells are.
            double slant = lean * dv / du, reach = sv + Math.Abs(slant) * su;
            int rows = (int)Math.Ceiling(reach / dv);
            // off the middle by a little that is no round share of the cell, so that a line does not run along a mesh's edges
            double u0 = Of(lo, u) + (0.5 + 1.234e-4) * du, v0 = Of(lo, v) - slant * Of(slant > 0 ? hi : lo, u) + (0.5 + 2.71e-4) * dv;
            var ra = a.Through(axis, slant, u0, v0, du, dv, nu, rows);
            if (ra.Height.Length == 0) return null;
            var rb = b.Through(axis, slant, u0, v0, du, dv, nu, rows);
            if (rb.Height.Length == 0) return null;
            double volume = 0, mu = 0, mv = 0, mw = 0, depth = 0, umin = double.MaxValue, umax = double.MinValue, vmin = double.MaxValue, vmax = double.MinValue, wmin = double.MaxValue, wmax = double.MinValue;
            var ina = new List<(double From, double To)>();
            var inb = new List<(double From, double To)>();
            int cast = 0;
            for (int line = 0; line < nu * rows; line++)
            {
                double pu = u0 + (line % nu + Shift(line / nu)) * du, pv = v0 + line / nu * dv + slant * pu;
                if (pv < Of(lo, v) || pv > Of(hi, v)) continue;
                cast++;
                if (ra.First[line] == ra.First[line + 1] || rb.First[line] == rb.First[line + 1]) continue;
                Inside(ra, line, ina);
                Inside(rb, line, inb);
                for (int i = 0, k = 0; i < ina.Count && k < inb.Count;)
                {
                    double z0 = Math.Max(Math.Max(ina[i].From, inb[k].From), low), z1 = Math.Min(Math.Min(ina[i].To, inb[k].To), high), length = z1 - z0;
                    if (length > Touch)
                    {
                        volume += length;
                        mu += length * pu;
                        mv += length * pv;
                        mw += length * (z0 + z1) / 2;
                        depth = Math.Max(depth, length);
                        umin = Math.Min(umin, pu - du / 2);
                        umax = Math.Max(umax, pu + du / 2);
                        vmin = Math.Min(vmin, pv - dv / 2);
                        vmax = Math.Max(vmax, pv + dv / 2);
                        wmin = Math.Min(wmin, z0);
                        wmax = Math.Max(wmax, z1);
                    }

                    if (ina[i].To < inb[k].To) i++;
                    else k++;
                }
            }

            if (!(volume > 0)) return null;
            Vec3 first = Put(axis, wmin, Math.Max(umin, Of(lo, u)), Math.Max(vmin, Of(lo, v))), last = Put(axis, wmax, Math.Min(umax, Of(hi, u)), Math.Min(vmax, Of(hi, v)));
            return new Overlap(volume * su * sv / cast, Put(axis, mw / volume, mu / volume, mv / volume), first, last, depth);
        }

        private const double Golden = 0.6180339887498949;

        /// <summary>How far a row of lines is moved along itself, in cells: every row by another share.</summary>
        private static double Shift(int row) => row * Golden - Math.Floor(row * Golden) - 0.5;

        /// <summary>Where a line is inside the part: the stretches its surface winds around.</summary>
        private static void Inside(Lines r, int line, List<(double From, double To)> into)
        {
            into.Clear();
            int first = r.First[line], end = r.First[line + 1], turns = 0;
            double from = 0;
            for (int i = first; i < end; i++)
            {
                int before = turns;
                turns += r.Way[i];
                if (before == 0) from = r.Height[i];
                else if (turns == 0) into.Add((from, r.Height[i]));
            }

            if (turns == 0) return;
            into.Clear();   // the surface is open or turned over somewhere on this line: in and out by turns
            if ((end - first) % 2 == 0)
                for (int i = first; i < end; i += 2) into.Add((r.Height[i], r.Height[i + 1]));
        }

        /// <summary>The part's crossings with lines along an axis, the first at (u0, v0), du and dv apart, on rows that rise by <paramref name="slant"/>.</summary>
        private Lines Through(int axis, double slant, double u0, double v0, double du, double dv, int nu, int nv)
        {
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            var cells = new List<int>();
            var heights = new List<double>();
            var ways = new List<sbyte>();
            for (int f = 0; f + 2 < Faces.Length; f += 3)
            {
                Vec3 a = At[Faces[f]], b = At[Faces[f + 1]], c = At[Faces[f + 2]];
                double au = Of(a, u), bu = Of(b, u), cu = Of(c, u);
                double left = Math.Min(au, Math.Min(bu, cu)), right = Math.Max(au, Math.Max(bu, cu));
                if (right < u0 - du || left > u0 + nu * du) continue;
                double av = Of(a, v) - slant * au, bv = Of(b, v) - slant * bu, cv = Of(c, v) - slant * cu;
                double under = Math.Min(av, Math.Min(bv, cv)), over = Math.Max(av, Math.Max(bv, cv));
                if (over < v0 || under > v0 + (nv - 1) * dv) continue;
                int i0 = (int)Math.Max(0, Math.Floor((left - u0) / du - 1)), i1 = (int)Math.Min(nu - 1, Math.Ceiling((right - u0) / du + 1));
                int j0 = (int)Math.Max(0, Math.Floor((under - v0) / dv)), j1 = (int)Math.Min(nv - 1, Math.Ceiling((over - v0) / dv));
                double aw = Of(a, axis), bw = Of(b, axis), cw = Of(c, axis), turn = (bu - au) * (cv - av) - (cu - au) * (bv - av);
                double least = Math.Min(aw, Math.Min(bw, cw)), most = Math.Max(aw, Math.Max(bw, cw));
                int facing = turn > 0 ? 1 : -1;
                for (int j = j0; j <= j1; j++)
                {
                    // the row's stretch of the triangle; at its two ends the sides decide
                    double y = v0 + j * dv, start = u0 + Shift(j) * du, x0 = double.MaxValue, x1 = double.MinValue;
                    Meet(au, av, bu, bv);
                    Meet(bu, bv, cu, cv);
                    Meet(cu, cv, au, av);
                    if (x1 < x0) continue;
                    int from = (int)Math.Max(i0, Math.Floor((x0 - start) / du) - 1), to = (int)Math.Min(i1, Math.Ceiling((x1 - start) / du) + 1);
                    int sureFrom = (int)Math.Min(int.MaxValue, Math.Ceiling((x0 - start) / du) + 1), sureTo = (int)Math.Max(int.MinValue, Math.Floor((x1 - start) / du) - 1);
                    for (int i = from; i <= to; i++)
                    {
                        double x = start + i * du;
                        int side = facing;
                        if (i < sureFrom || i > sureTo)
                        {
                            side = Side(au, av, bu, bv, x, y);
                            if (Side(bu, bv, cu, cv, x, y) != side || Side(cu, cv, au, av, x, y) != side) continue;
                        }

                        double w = (least + most) / 2;
                        if (turn != 0)
                        {
                            double sb = ((x - au) * (cv - av) - (cu - au) * (y - av)) / turn, sc = ((bu - au) * (y - av) - (x - au) * (bv - av)) / turn;
                            w = Math.Max(least, Math.Min(most, aw + sb * (bw - aw) + sc * (cw - aw)));
                        }

                        cells.Add(j * nu + i);
                        heights.Add(w);
                        ways.Add((sbyte)side);
                    }

                    void Meet(double pu, double pv, double qu, double qv)
                    {
                        if (pv <= y == qv <= y) return;
                        double x = pu + (y - pv) * (qu - pu) / (qv - pv);
                        x0 = Math.Min(x0, x);
                        x1 = Math.Max(x1, x);
                    }
                }
            }

            var r = new Lines { First = new int[nu * nv + 1], Height = new double[cells.Count], Way = new sbyte[cells.Count] };
            foreach (int cell in cells) r.First[cell + 1]++;
            for (int i = 0; i < nu * nv; i++) r.First[i + 1] += r.First[i];
            var next = new int[nu * nv];
            Array.Copy(r.First, next, next.Length);
            for (int k = 0; k < cells.Count; k++)
            {
                int cell = cells[k], at = next[cell]++;
                for (; at > r.First[cell] && r.Height[at - 1] > heights[k]; at--) (r.Height[at], r.Way[at]) = (r.Height[at - 1], r.Way[at - 1]);
                (r.Height[at], r.Way[at]) = (heights[k], ways[k]);
            }

            return r;
        }

        /// <summary>The side of an edge a line passes on: reckoned the same way round for both triangles on the edge, so it goes through one of them.</summary>
        private static int Side(double ax, double ay, double bx, double by, double x, double y)
        {
            bool turned = ax > bx || (ax == bx && ay > by);
            if (turned) (ax, ay, bx, by) = (bx, by, ax, ay);
            int side = (bx - ax) * (y - ay) - (by - ay) * (x - ax) >= 0 ? 1 : -1;
            return turned ? -side : side;
        }

        /// <summary>Whether an edge of one part goes in through a face of the other, deeper than a touch on both of the face's sides; the box of the places.</summary>
        private static bool GoesIn(PartSolid a, PartSolid b, out Vec3 first, out Vec3 last)
        {
            Vec3 lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            bool any = false;
            void Edges(PartSolid of, int f, PartSolid through, int g)
            {
                Vec3 t0 = through.At[through.Faces[g]], t1 = through.At[through.Faces[g + 1]], t2 = through.At[through.Faces[g + 2]];
                var n = (t1 - t0).Cross(t2 - t0);
                double size = n.Length;
                if (!(size > 0)) return;
                n /= size;
                for (int e = 0; e < 3; e++)
                {
                    Vec3 p = of.At[of.Faces[f + e]], q = of.At[of.Faces[f + (e + 1) % 3]];
                    double dp = n.Dot(p - t0), dq = n.Dot(q - t0);
                    if (Math.Abs(dp) <= Touch || Math.Abs(dq) <= Touch || dp > 0 == dq > 0) continue;
                    var at = p + (q - p) * (dp / (dp - dq));
                    if (!Within(t0, t1) || !Within(t1, t2) || !Within(t2, t0)) continue;
                    any = true;
                    (lo, hi) = (Lesser(lo, at), Greater(hi, at));

                    bool Within(Vec3 from, Vec3 to) => (to - from).Cross(at - from).Dot(n) > Touch * (to - from).Length;
                }
            }

            a.Tree.Meeting(b.Tree, (f, g) =>
            {
                Edges(a, 3 * f, b, 3 * g);
                Edges(b, 3 * g, a, 3 * f);
            });
            (first, last) = (lo, hi);
            return any;
        }
    }
}
