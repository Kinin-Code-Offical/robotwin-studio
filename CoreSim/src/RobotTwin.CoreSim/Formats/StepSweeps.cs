using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [step-dis] The curve a swept surface is drawn from: a line, or a smooth curve of cubic stretches through its points, each
    /// running along the point's own direction. Measured along by its chords.
    /// </summary>
    internal sealed class StepSection
    {
        public StepSection(IReadOnlyList<Vec2> points, IReadOnlyList<Vec2>? along = null)
        {
            P = points.ToArray();
            K = new double[P.Length];
            for (int i = 1; i < P.Length; i++) K[i] = K[i - 1] + (P[i] - P[i - 1]).Length;
            T = along?.ToArray() ?? P.Select(_ => (P[P.Length - 1] - P[0]) * (1 / (P[P.Length - 1] - P[0]).Length)).ToArray();
        }

        public Vec2[] P { get; }

        /// <summary>The unit direction at each point.</summary>
        public Vec2[] T { get; }

        /// <summary>How far along each point is.</summary>
        public double[] K { get; }

        public double Length => K[K.Length - 1];

        private int Span(double t)
        {
            int lo = 0, hi = K.Length - 2;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (K[mid] <= t) lo = mid;
                else hi = mid - 1;
            }

            return lo;
        }

        public Vec2 At(double t, out Vec2 slope, out Vec2 bend)
        {
            int n = P.Length;
            if (t <= 0 || t >= Length)
            {
                // straight on past its ends
                int e = t <= 0 ? 0 : n - 1;
                slope = T[e];
                bend = new Vec2(0, 0);
                return P[e] + T[e] * (t - K[e]);
            }

            int i = Span(t);
            double h = K[i + 1] - K[i], x = (t - K[i]) / h, x2 = x * x, x3 = x2 * x;
            Vec2 a = P[i], b = P[i + 1], p = T[i] * h, q = T[i + 1] * h;
            slope = (a * (6 * x2 - 6 * x) + p * (3 * x2 - 4 * x + 1) + b * (6 * x - 6 * x2) + q * (3 * x2 - 2 * x)) * (1 / h);
            bend = (a * (12 * x - 6) + p * (6 * x - 4) + b * (6 - 12 * x) + q * (6 * x - 2)) * (1 / (h * h));
            return a * (2 * x3 - 3 * x2 + 1) + p * (x3 - 2 * x2 + x) + b * (3 * x2 - 2 * x3) + q * (x3 - x2);
        }

        /// <summary>The nearest point of the curve: how far the point is to its left, how far along it is and which way it runs there.</summary>
        public double Nearest(Vec2 q, out double t, out Vec2 along)
        {
            t = 0;
            double best = double.PositiveInfinity;
            for (int i = 0; i + 1 < P.Length; i++)
            {
                double h = K[i + 1] - K[i];
                var c = (P[i + 1] - P[i]) * (1 / h);
                double x = (q - P[i]).Dot(c);
                if (i > 0) x = Math.Max(0, x);
                if (i + 2 < P.Length) x = Math.Min(h, x);
                double d = (P[i] + c * x - q).Length;
                if (d >= best) continue;
                best = d;
                t = K[i] + x;
            }

            for (int pass = 0; pass < 20; pass++)
            {
                var x = At(t, out var s, out var b) - q;
                double f = x.Dot(s), df = s.Dot(s) + x.Dot(b);
                if (df < 0.2 * s.Dot(s)) df = s.Dot(s);
                double step = f / df;
                t -= step;
                if (Math.Abs(step) < 1e-13 * (1 + Length)) break;
            }

            var at = At(t, out var slope, out _);
            along = slope * (1 / slope.Length);
            return along.Cross(q - at);
        }
    }

    internal sealed partial class StepSurface
    {
        /// <summary>A swept surface's curve: across an extrusion, or a screw's in the plane through its axis or in the one across it.</summary>
        public StepSection? Section;

        /// <summary>Square to the axis: where the curve's plane has its first direction.</summary>
        public Vec3 U;

        /// <summary>A screw's rise along its axis for every radian (left-handed below zero); none for an extrusion.</summary>
        public double Lead;

        /// <summary>The screw's curve is given by how far from the axis it is and how far along; otherwise across the axis.</summary>
        public bool Axial;

        /// <summary>How far along the surface a corner may lie from the mesh's: the sliver a chamfer leaves at a thread's crest ends between two of its columns.</summary>
        public double Slide;

        /// <summary>How far off the surface such a sliver may reach.</summary>
        public double Slack;

        public bool Swept => Kind is StepSurfaceKind.Extrusion or StepSurfaceKind.Screw;

        /// <summary>The surface as it is written has its own normal along the gradient.</summary>
        public bool Natural => Kind != StepSurfaceKind.Screw || Axial || Lead > 0;

        private Vec3 V => Axis.Cross(U);

        /// <summary>Where a point is on the sweep: along the curve and along the sweep (radians round a screw, mm along an extrusion).</summary>
        public Vec2 Place(Vec3 x)
        {
            Swing(x, out _, out _, out double along, out double sweep);
            return new Vec2(along, sweep);
        }

        /// <summary>The point at a place of the sweep.</summary>
        public Vec3 Point(double along, double sweep) => Turned(Section!.At(along, out _, out _), sweep);

        /// <summary>A point of the curve's plane carried along the sweep.</summary>
        public Vec3 Turned(Vec2 q, double sweep)
        {
            if (Kind == StepSurfaceKind.Extrusion) return At + U * q.X + V * q.Y + Axis * sweep;
            double c = Math.Cos(sweep), s = Math.Sin(sweep);
            return Axial ? At + (U * c + V * s) * q.X + Axis * (q.Y + Lead * sweep) : At + U * (q.X * c - q.Y * s) + V * (q.X * s + q.Y * c) + Axis * (Lead * sweep);
        }

        private void Swing(Vec3 x, out double off, out Vec3 gradient, out double along, out double sweep)
        {
            var d = x - At;
            double z = d.Dot(Axis), a = d.Dot(U), b = d.Dot(V);
            var section = Section!;
            if (Kind == StepSurfaceKind.Extrusion)
            {
                off = -section.Nearest(new Vec2(a, b), out along, out var t);
                gradient = U * t.Y - V * t.X;
                sweep = z;
                return;
            }

            if (Axial)
            {
                double r = Math.Max(1e-9, Math.Sqrt(a * a + b * b)), angle = Math.Atan2(b, a), turn = 2 * Math.PI * Lead, w = z - Lead * angle;
                // the turn of the thread it is by: the curve's height at that radius
                Vec2 p = section.P[0], q = section.P[section.P.Length - 1];
                double at = Math.Abs(q.X - p.X) < 1e-12 ? (p.Y + q.Y) / 2 : p.Y + (q.Y - p.Y) * Math.Max(0, Math.Min(1, (r - p.X) / (q.X - p.X)));
                w += turn * Math.Round((at - w) / turn);
                off = section.Nearest(new Vec2(r, w), out along, out var t);
                sweep = (z - w) / Lead;
                Vec3 radial = (U * a + V * b) * (1 / r), round = (V * a - U * b) * (1 / r);
                double lean = t.X * Lead / r, k = 1 / Math.Sqrt(1 + lean * lean);
                off *= k;
                gradient = (radial * -t.Y + Axis * t.X - round * lean) * k;
                return;
            }

            {
                sweep = z / Lead;
                double c = Math.Cos(sweep), s = Math.Sin(sweep);
                var q = new Vec2(a * c + b * s, b * c - a * s);
                off = -section.Nearest(q, out along, out var t);
                double lean = t.Dot(q) / Lead, k = 1 / Math.Sqrt(1 + lean * lean), nx = t.Y, ny = -t.X;
                off *= k;
                gradient = (U * (nx * c - ny * s) + V * (nx * s + ny * c) + Axis * lean) * k;
            }
        }
    }

    internal sealed partial class StepPatches
    {
        /// <summary>A thread or a helical gear: what its surface is swept by.</summary>
        private sealed class Helix
        {
            public Vec3 Axis, At, U;
            public double Lead;

            /// <summary>Two of its columns half a turn apart, where what winds round it is parted.</summary>
            public double First, Second = Math.PI;

            /// <summary>The angles a thread's columns stand at.</summary>
            public List<double> Columns = new List<double>();

            /// <summary>A helical gear's columns: how far along the axis its vertices stand.</summary>
            public List<double> Levels = new List<double>();

            /// <summary>One step of the mesh crosses it from end to end.</summary>
            public bool Once;
        }

        private readonly List<Helix> _helices = new List<Helix>();

        // ------------------------------------------------------------------ the sweeps' motion

        /// <summary>
        /// Threads and helical gears: neighbouring triangles of such a surface are one another moved a step of a screw, which gives
        /// its axis and its lead. What the vertices trace once they are turned back along it is the profile.
        /// </summary>
        private void FindScrews()
        {
            var corners = new int[]?[_faces.Count];
            for (int i = 0; i < _faces.Count; i++) corners[i] = Outline(i);
            if (corners.Count(c => c != null) < 24) return;
            var lookup = new PointSet(_m.Vertices, 20 * _tol);
            var tried = new List<Helix>();
            for (int f = 0; f < _faces.Count && tried.Count < 400; f++)
            {
                if (_final[f] >= 0 || corners[f] is not { } mine) continue;
                var near = Smooth(f).ToList();
                var next = new HashSet<int>(near);
                foreach (int g in near) next.UnionWith(Smooth(g));
                next.Remove(f);
                foreach (int g in next)
                {
                    if (corners[g] is not { } its || its.Length != mine.Length) continue;
                    if (Motion(mine, its, lookup) is not { } h || tried.Any(k => Same(k, h))) continue;
                    tried.Add(h);
                    if (Wind(h) && _final[f] >= 0) break;
                }
            }
        }

        /// <summary>
        /// Threads whose flats something else has cut into unlike pieces (a die run over a bar of flats): the flats' planes still
        /// step round the axis evenly, each as far along it as it has turned.
        /// </summary>
        private void FindRamps()
        {
            int tried = 0;
            for (int f = 0; f < _faces.Count && tried < 200; f++)
            {
                if (_final[f] >= 0) continue;
                var next = Further(f);
                bool done = false;
                for (int i = 0; i < next.Count && !done; i++)
                    for (int j = i + 1; j < next.Count && !done; j++)
                    {
                        if (Math.Abs(Turn(f, next[i]) - Turn(f, next[j])) > 1e-5 || Ramp(next[i], f, next[j]) is not { } h) continue;
                        tried++;
                        done = Wind(h) && _final[f] >= 0;
                        _further = null;   // what it took is nobody's neighbour now
                    }
            }

            _further = null;
        }

        /// <summary>
        /// A helical gear so thin that one step of the mesh crosses it: nothing on its flank repeats, but one end's outline is the
        /// other's turned about the ends' own normal, and the flank's triangles say which corner goes to which.
        /// </summary>
        private void FindTwists()
        {
            var ends = Enumerable.Range(0, _faces.Count).Where(i => _final[i] < 0 && _faces[i].Count >= 12).ToList();
            if (ends.Count == 0) return;
            var all = new PointSet(_m.Vertices, 20 * _tol);
            int tried = 0;
            foreach (int end in ends)
            {
                var axis = _normal[end];
                foreach (int f in _beside[end].Keys.OrderBy(i => i))
                {
                    if (tried >= 60) return;
                    if (_final[f] >= 0 || _faces[f].Count != 1 || _m.Faces[_faces[f][0]] is not { Length: 3 } mine) continue;
                    int first = Array.FindIndex(mine, v => _beside[end][f].Any(e => (v == e.A || v == e.B) && (mine[(Array.IndexOf(mine, v) + 1) % 3] == e.A || mine[(Array.IndexOf(mine, v) + 1) % 3] == e.B)));
                    if (first < 0) continue;
                    int p = mine[first], q = mine[(first + 1) % 3], r = mine[(first + 2) % 3];
                    foreach (int g in _beside[f].Keys.OrderBy(i => i))
                    {
                        if (g == end || _final[g] >= 0 || _faces[g].Count != 1 || _m.Faces[_faces[g][0]] is not { Length: 3 } its || !its.Contains(r)) continue;
                        int s = its.First(v => v != p && v != q && v != r);
                        // p and q's places on the other end
                        var (onP, onQ) = its.Contains(q) ? (r, s) : (s, r);
                        if (Twist(axis, _m.Vertices[p], _m.Vertices[q], _m.Vertices[onP], _m.Vertices[onQ], all) is not { } h) continue;
                        tried++;
                        if (Wind(h) && _final[f] >= 0) break;
                    }
                }
            }
        }

        /// <summary>The screw about this axis that takes one edge to the other, when most of what is about goes along.</summary>
        private Helix? Twist(Vec3 axis, Vec3 p, Vec3 q, Vec3 onP, Vec3 onQ, PointSet all)
        {
            double rise = (onP - p).Dot(axis);
            if (Math.Abs(rise) < 50 * _tol || Math.Abs((onQ - q).Dot(axis) - rise) > 20 * _tol || Math.Abs((q - p).Length - (onQ - onP).Length) > 20 * _tol) return null;
            double angle = Math.Atan2((q - p).Cross(onQ - onP).Dot(axis), (q - p).Dot(onQ - onP));
            if (Math.Abs(angle) is < 0.005 or > WidestTurn * 1.2) return null;
            if (angle < 0) (axis, angle, rise) = (-axis, -angle, -rise);
            Vec3 Turned(Vec3 x)
            {
                var along = axis * x.Dot(axis);
                return along + (x - along) * Math.Cos(angle) + axis.Cross(x) * Math.Sin(angle);
            }

            var across = onP - Turned(p);
            across -= axis * across.Dot(axis);
            var at = (across + axis.Cross(across) * (1 / Math.Tan(angle / 2))) * 0.5;
            double round = Distance(p, at, axis);
            if (round > 1e4) return null;
            int seen = 0, met = 0;
            for (int k = 0; k < _m.Vertices.Count && seen < 300; k++)
            {
                var x = _m.Vertices[(int)((long)k * 7919 % _m.Vertices.Count)];
                double off = Distance(x, at, axis);
                if (off < 0.6 * round || off > 1.4 * round) continue;
                seen++;
                if (all.Near(Turned(x) + across + axis * rise) >= 0) met++;
                if (seen == 40 && met < 4) return null;
            }

            return seen >= 24 && met >= 0.4 * seen ? new Helix { Axis = axis, At = at, U = Vec3.Zero, Lead = rise / angle, Once = true } : null;
        }

        /// <summary>[kure-step] The free flats one or two steps from each, kept while none is taken: a ball asked for the same ones thousands of times.</summary>
        private List<int>?[]? _further;

        private List<int> Further(int f)
        {
            _further ??= new List<int>?[_faces.Count];
            if (_further[f] is { } known) return known;
            var near = Smooth(f).ToList();
            var next = new HashSet<int>(near);
            foreach (int g in near) next.UnionWith(Smooth(g));
            next.Remove(f);
            return _further[f] = next.OrderBy(i => i).ToList();
        }

        /// <summary>The screw three flats and those that lead on from them step along, or null.</summary>
        private Helix? Ramp(int f0, int f1, int f2)
        {
            Vec3 n0 = _normal[f0], n1 = _normal[f1], n2 = _normal[f2];
            var a = (n1 - n0).Cross(n2 - n1);
            double step = (n1 - n0).Length;
            if (step < 5e-3 || a.Length < 1e-2 * step * step) return null;
            a = a.Normalized();
            double lean = n1.Dot(a);
            if (Math.Abs(lean) is < 0.02 or > 0.999) return null;
            var (u, v) = (a.AnyPerpendicular().Normalized(), Vec3.Zero);
            v = a.Cross(u);
            double Angle(int i) => Math.Atan2(_normal[i].Dot(v), _normal[i].Dot(u));
            double by = Math.IEEERemainder(Angle(f1) - Angle(f0), 2 * Math.PI);
            if (by < 0) return Ramp(f2, f1, f0);
            var run = new List<int> { f0, f1, f2 };
            for (int end = 0; end < 2; end++)
                while (run.Count < 64)
                {
                    // [kure-step] seven say what sixty would: off any screw (more than the least squares of all could mend), or cleanly without a rise (a ball)
                    if (run.Count == 7 && Wound(run) is { } so && (so.Worst > Math.Sqrt(7) * 20 * _tol || (so.Worst < _tol && Math.Abs(so.X[2]) * by < 10 * _tol))) return null;
                    int last = end == 0 ? run[run.Count - 1] : run[0];
                    double to = end == 0 ? by : -by;
                    int on = Further(last).Where(g => !run.Contains(g) && Math.Abs(_normal[g].Dot(a) - lean) < 1e-6 && Math.Abs(Math.IEEERemainder(Angle(g) - Angle(last) - to, 2 * Math.PI)) < 1e-5).DefaultIfEmpty(-1).First();
                    if (on < 0) break;
                    if (end == 0) run.Add(on);
                    else run.Insert(0, on);
                }

            if (run.Count < 7) return null;
            if (Wound(run) is not { } fit || fit.Worst > 20 * _tol) return null;
            return Math.Abs(fit.X[2]) * by < 50 * _tol ? null : new Helix { Axis = a, At = u * fit.X[0] + v * fit.X[1], U = Vec3.Zero, Lead = fit.X[2] };

            // the screw through these flats, in order, by least squares, and how far the worst of them lies from it
            (double[] X, double Worst)? Wound(List<int> run)
            {
                // n·x = d for a plane carried round the axis at c, L along it for each radian: d = n·c + lean·L·angle + a constant
                var m = new double[4, 5];
                for (int i = 0; i < run.Count; i++)
                {
                    var row = new[] { _normal[run[i]].Dot(u), _normal[run[i]].Dot(v), lean * (i - run.Count / 2) * by, 1, _d[run[i]] };
                    for (int p = 0; p < 4; p++)
                        for (int q = 0; q < 5; q++) m[p, q] += row[p] * row[q];
                }

                var x = new double[4];
                if (!Solved(m, x)) return null;
                double worst = 0;
                for (int i = 0; i < run.Count; i++)
                    worst = Math.Max(worst, Math.Abs(_normal[run[i]].Dot(u) * x[0] + _normal[run[i]].Dot(v) * x[1] + lean * (i - run.Count / 2) * by * x[2] + x[3] - _d[run[i]]));
                return (x, worst);
            }
        }

        private static bool Solved(double[,] m, double[] x)
        {
            int n = x.Length;
            for (int c = 0; c < n; c++)
            {
                int best = c;
                for (int r = c + 1; r < n; r++)
                    if (Math.Abs(m[r, c]) > Math.Abs(m[best, c])) best = r;
                if (Math.Abs(m[best, c]) < 1e-13) return false;
                for (int q = 0; q <= n; q++) (m[c, q], m[best, q]) = (m[best, q], m[c, q]);
                for (int r = 0; r < n; r++)
                {
                    if (r == c) continue;
                    double k = m[r, c] / m[c, c];
                    for (int q = c; q <= n; q++) m[r, q] -= k * m[c, q];
                }
            }

            for (int c = 0; c < n; c++) x[c] = m[c, n] / m[c, c];
            return true;
        }

        /// <summary>A flat's three or four corners in order, or null when it has others.</summary>
        private int[]? Outline(int flat)
        {
            var faces = _faces[flat];
            if (faces.Count == 1) return _m.Faces[faces[0]].Length is 3 or 4 ? _m.Faces[faces[0]] : null;
            if (faces.Count > 6) return null;
            var next = new Dictionary<int, int>();
            var inner = new HashSet<(int, int)>(faces.SelectMany(f => _m.Faces[f].Select((v, i) => (_m.Faces[f][(i + 1) % _m.Faces[f].Length], v))));
            foreach (int f in faces)
            {
                var c = _m.Faces[f];
                for (int i = 0; i < c.Length; i++)
                {
                    int a = c[i], b = c[(i + 1) % c.Length];
                    if (inner.Contains((a, b))) continue;
                    if (next.ContainsKey(a)) return null;
                    next[a] = b;
                }
            }

            if (next.Count is < 3 or > 8) return null;
            var ring = new List<int> { next.Keys.Min() };
            while (next.TryGetValue(ring[ring.Count - 1], out int on) && on != ring[0] && ring.Count <= next.Count) ring.Add(on);
            if (ring.Count != next.Count) return null;
            // without those that only stand on an edge
            var turns = ring.Where((v, i) =>
            {
                Vec3 a = _m.Vertices[ring[(i + ring.Count - 1) % ring.Count]], b = _m.Vertices[ring[(i + 1) % ring.Count]], x = _m.Vertices[v];
                return (x - a).Cross(b - x).Length > 20 * _tol * (b - a).Length;
            }).ToArray();
            return turns.Length is 3 or 4 ? turns : null;
        }

        private bool Same(Helix a, Helix b) =>
            Math.Abs(a.Lead - b.Lead) < 1e-6 * Math.Abs(a.Lead) + _tol && Math.Abs(a.Axis.Dot(b.Axis) - 1) < 1e-10 && Distance(b.At, a.At, a.Axis) < 50 * _tol;

        /// <summary>The screw that carries one flat onto another of the same shape, its axis the way it turns; null when there is none or it does not lead on.</summary>
        private Helix? Motion(int[] a, int[] b, PointSet all)
        {
            int n = a.Length;
            Vec3 A(int i) => _m.Vertices[a[i % n]];
            Vec3 B(int i) => _m.Vertices[b[i % n]];
            double tol = 20 * _tol;
            for (int turn = 0; turn < n; turn++)
            {
                bool same = Math.Abs((A(2) - A(0)).Length - (B(turn + 2) - B(turn)).Length) < tol;
                for (int i = 0; i < n && same; i++) same = Math.Abs((A(i + 1) - A(i)).Length - (B(i + turn + 1) - B(i + turn)).Length) < tol;
                if (!same) continue;
                (Vec3 X, Vec3 Y, Vec3 Z) Frame(Vec3 p, Vec3 q, Vec3 r)
                {
                    var x = (q - p).Normalized();
                    var z = x.Cross(r - p).Normalized();
                    return (x, z.Cross(x), z);
                }

                var (ax, ay, az) = Frame(A(0), A(1), A(2));
                var (bx, by, bz) = Frame(B(turn), B(turn + 1), B(turn + 2));
                Vec3 Turned(Vec3 v) => bx * v.Dot(ax) + by * v.Dot(ay) + bz * v.Dot(az);
                Vec3 ex = Turned(Vec3.UnitX), ey = Turned(Vec3.UnitY), ez = Turned(Vec3.UnitZ);
                var twice = new Vec3(ey.Z - ez.Y, ez.X - ex.Z, ex.Y - ey.X);   // 2·sin(angle) along the axis
                double angle = Math.Atan2(twice.Length, ex.X + ey.Y + ez.Z - 1);
                if (angle < 0.005 || angle > WidestTurn * 1.2) continue;
                var axis = twice.Normalized();
                var shift = B(turn) - Turned(A(0));
                double rise = shift.Dot(axis);
                if (Math.Abs(rise) < 50 * _tol) continue;   // round and round: a cylinder or a cone
                var across = shift - axis * rise;
                var at = (across + axis.Cross(across) * (1 / Math.Tan(angle / 2))) * 0.5;
                if (Distance(A(0), at, axis) > 1e4) continue;
                Vec3 On(Vec3 x) => Turned(x) + shift;
                Vec3 Back(Vec3 x)
                {
                    var y = x - shift;
                    return new Vec3(y.Dot(ex), y.Dot(ey), y.Dot(ez));
                }

                // and once more, on or back: what repeats twice is a thread, what repeats once is a chance unless most of what is about goes with it
                bool again = Enumerable.Range(0, n).All(i => all.Near(On(B(i))) >= 0) || Enumerable.Range(0, n).All(i => all.Near(Back(A(i))) >= 0);
                // small flats say it roughly: the corners it leads to must stand on the very screw, or another pair will say it better
                var from = A(0);
                double wound = 0, risen = 0, round = Distance(from, at, axis);
                bool holds = true;
                for (int k = 0; k < 12 && holds; k++)
                {
                    int v = all.Near(On(from));
                    if (v < 0) break;
                    var to = _m.Vertices[v];
                    Vec3 p = from - at, q = to - at;
                    p -= axis * p.Dot(axis);
                    q -= axis * q.Dot(axis);
                    wound += Math.Atan2(p.Cross(q).Dot(axis), p.Dot(q));
                    risen += (to - from).Dot(axis);
                    holds = Math.Abs(q.Length - round) < 2 * _tol;
                    from = to;
                }

                if (!holds || Math.Abs(risen - rise / angle * wound) > 2 * _tol) continue;
                // and most of what stands as near the axis goes with it
                int seen = 0, met = 0;
                for (int k = 0; k < _m.Vertices.Count && seen < 300; k++)
                {
                    int v = (int)((long)k * 7919 % _m.Vertices.Count);
                    double off = Distance(_m.Vertices[v], at, axis);
                    if (off < 0.6 * round || off > 1.4 * round) continue;
                    seen++;
                    if (all.Near(On(_m.Vertices[v])) >= 0) met++;
                    if (seen == 40 && met < 4) break;
                }

                if (met < (again ? 0.15 : 0.4) * seen) continue;
                return new Helix { Axis = axis, At = at, U = Vec3.Zero, Lead = rise / angle };
            }

            return null;
        }

        /// <summary>The surfaces wound along this screw found among the flats nobody has yet; false when there are none.</summary>
        private bool Wind(Helix h)
        {
            h.U = h.Axis.AnyPerpendicular().Normalized();
            var free = Enumerable.Range(0, _faces.Count).Where(i => _final[i] < 0).ToList();
            double wide = 0;
            var v = h.Axis.Cross(h.U);
            var place = new Dictionary<int, (double R, double Angle, double Z)>();
            foreach (int x in free.SelectMany(i => _faces[i]).SelectMany(f => _m.Faces[f]))
            {
                if (place.ContainsKey(x)) continue;
                var d = _m.Vertices[x] - h.At;
                double a = d.Dot(h.U), b = d.Dot(v), r = Math.Sqrt(a * a + b * b);
                place[x] = (r, Math.Atan2(b, a), d.Dot(h.Axis));
                wide = Math.Max(wide, r);
            }

            var found = Threads(h, free, place);
            if (found.Count == 0) found = Teeth(h, free, place);
            if (found.Count == 0) return false;
            // what each covers: the flats all on it first, then their neighbours another cut left only a piece of
            var owner = new Dictionary<int, StepSurface>();
            var queue = new Queue<int>();
            foreach (int i in free)
            {
                StepSurface? best = null;
                double least = double.PositiveInfinity;
                foreach (var s in found)
                {
                    // three of its corners right on it say what it was cut from; the others may be where something cut the flat itself
                    if (!Fits(i, s, s.Sagitta + 20 * _tol, out double worst) || worst >= least) continue;
                    if (worst > 20 * _tol && !Three(i, s)) continue;
                    least = worst;
                    best = s;
                }

                if (best == null) continue;
                owner[i] = best;
                queue.Enqueue(i);
            }

            var spread = new HashSet<int>(owner.Keys);
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                foreach (int j in _beside[i].Keys)
                {
                    if (_final[j] >= 0 || spread.Contains(j) || !Fits(j, owner[i], owner[i].Sagitta + 20 * _tol, out _)) continue;
                    spread.Add(j);
                    owner[j] = owner[i];
                    queue.Enqueue(j);
                }
            }

            if (h.Columns.Count > 0) Halve(h, owner, place);
            bool any = false;
            foreach (var s in found)
            {
                var mine = owner.Where(o => o.Value == s).Select(o => o.Key).OrderBy(i => i).ToList();
                if (mine.Count < 6) continue;
                int outward = mine.Sum(i => Math.Sign(s.Gradient(Middle(i)).Dot(_normal[i])));
                s.Outward = outward > 0;
                any = true;
                Part(h, s, mine);
            }

            if (!any) return false;
            _helices.Add(h);
            // the crest and the root: cylinders about the same axis where the flanks end, however little of them is left
            foreach (double radius in found.Where(s => s.Axial).SelectMany(s => new[] { s.Section!.P[0].X, s.Section.P[1].X }).OrderBy(r => r).ToList())
            {
                double step = found.Where(s => s.Axial).Max(s => s.Slide / s.Section!.P[1].X);
                var s1 = new StepSurface { Kind = StepSurfaceKind.Cylinder, Axis = h.Axis, At = h.At, Radius = radius, Sagitta = 1.05 * radius * (1 - Math.Cos(step / 2)) };
                var mine = free.Where(i => _final[i] < 0 && Fits(i, s1, 20 * _tol, out _) && Math.Abs(s1.Off(Middle(i))) < s1.Sagitta + 20 * _tol).ToList();
                if (mine.Count < 4) continue;
                s1.Outward = mine.Sum(i => Math.Sign(s1.Gradient(Middle(i)).Dot(_normal[i]))) > 0;
                Take(mine, s1);
            }

            return true;
        }

        /// <summary>
        /// The two columns a thread is parted at: half a turn from each other, as far as they can be from where something cuts a
        /// flank off, since there a corner of the true surfaces may stand on the other side of a column than the mesh's.
        /// </summary>
        private void Halve(Helix h, Dictionary<int, StepSurface> owner, Dictionary<int, (double R, double Angle, double Z)> place)
        {
            var ends = new Dictionary<int, int>();
            foreach (var o in owner)
                foreach (var beside in _beside[o.Key])
                {
                    if (owner.TryGetValue(beside.Key, out var its) && its == o.Value) continue;
                    foreach (var (a, b) in beside.Value)
                    {
                        // along the crest or the root: its own neighbour, no cut
                        if (Math.Abs(o.Value.Place(_m.Vertices[a]).X - o.Value.Place(_m.Vertices[b]).X) < 20 * _tol) continue;
                        foreach (int v in new[] { a, b }) ends[v] = ends.TryGetValue(v, out int k) ? k + 1 : 1;
                    }
                }

            var busy = ends.Where(e => e.Value % 2 == 1).Select(e => place[e.Key].Angle).ToList();
            double Clear(double angle) => busy.Count == 0 ? 0 : busy.Min(b => Math.Abs(Math.IEEERemainder(b - angle, 2 * Math.PI)));
            double best = -1;
            foreach (double first in h.Columns)
            {
                double second = h.Columns.Select(c => c > first ? c : c + 2 * Math.PI).OrderBy(c => Math.Abs(c - first - Math.PI)).First();
                double clear = Math.Min(Clear(first), Clear(second));
                if (clear <= best + 1e-6) continue;
                best = clear;
                h.First = first;
                h.Second = second;
            }
        }

        /// <summary>How wide a flat is across its longest side.</summary>
        private double Thickness(int flat)
        {
            double area = 0, longest = 0;
            foreach (int f in _faces[flat])
            {
                var v = _m.Faces[f];
                var twice = Vec3.Zero;
                for (int i = 0; i < v.Length; i++)
                {
                    twice += (_m.Vertices[v[i]] - _m.Vertices[v[0]]).Cross(_m.Vertices[v[(i + 1) % v.Length]] - _m.Vertices[v[0]]);
                    longest = Math.Max(longest, (_m.Vertices[v[i]] - _m.Vertices[v[(i + 1) % v.Length]]).Length);
                }

                area += twice.Length;
            }

            return longest > 0 ? area / longest : 0;
        }

        private Vec3 Middle(int flat)
        {
            var sum = Vec3.Zero;
            int n = 0;
            foreach (int f in _faces[flat])
                foreach (int v in _m.Faces[f])
                {
                    sum += _m.Vertices[v];
                    n++;
                }

            return sum * (1.0 / n);
        }

        private bool Three(int flat, StepSurface s)
        {
            var on = _faces[flat].SelectMany(f => _m.Faces[f]).Distinct().Select(v => _m.Vertices[v]).Where(p => Math.Abs(s.Off(p)) < 20 * _tol).ToList();
            return on.Count >= 3 && on.Skip(2).Any(p => (on[1] - on[0]).Cross(p - on[0]).Length > 1e3 * _tol * (on[1] - on[0]).Length);
        }

        /// <summary>Whether a flat is one the surface was cut into: its corners no further off than <paramref name="reach"/>, within the curve's ends, facing as it does.</summary>
        private bool Fits(int flat, StepSurface s, double reach, out double worst)
        {
            worst = 0;
            double end = 20 * _tol;
            foreach (int f in _faces[flat])
                foreach (int v in _m.Faces[f])
                {
                    double off = Math.Abs(s.Off(_m.Vertices[v]));
                    if (off > reach) return false;
                    worst = Math.Max(worst, off);
                    if (!s.Swept) continue;
                    double along = s.Place(_m.Vertices[v]).X;
                    if (along < -end - reach || along > s.Section!.Length + end + reach) return false;
                }

            return Math.Abs(s.Gradient(Middle(flat)).Dot(_normal[flat])) > Math.Cos(WidestTurn);
        }

        /// <summary>
        /// A surface's flats made its faces: one for each piece that hangs together, and what winds round more than half a turn
        /// parted every half turn, so each face lies within one turn.
        /// </summary>
        private void Part(Helix h, StepSurface s, List<int> flats)
        {
            var (low, high) = Spread(flats, s);
            if (high - low <= Math.PI * 1.02)
            {
                Put(flats, s);
                return;
            }

            if (h.Levels.Count == 0)
            {
                var half = flats.ToLookup(i => Half(h, AngleRound(h, i)));
                Put(half[true].ToList(), s);
                Put(half[false].ToList(), s);
                return;
            }

            // a gear's columns stand at heights of their own
            int parts = (int)Math.Ceiling((high - low) / Math.PI / 1.02);
            var cuts = Enumerable.Range(1, parts - 1).Select(k => h.Levels.OrderBy(z => Math.Abs(z - (low + (high - low) * k / parts) * h.Lead)).First()).OrderBy(z => z).ToList();
            foreach (var g in flats.GroupBy(i => cuts.Count(z => (Middle(i) - h.At).Dot(h.Axis) > z)).OrderBy(g => g.Key)) Put(g.ToList(), s);
        }

        private double AngleRound(Helix h, int flat)
        {
            var d = Middle(flat) - h.At;
            return Math.Atan2(d.Dot(h.Axis.Cross(h.U)), d.Dot(h.U));
        }

        private static bool Half(Helix h, double angle)
        {
            double a = angle - h.First;
            a -= 2 * Math.PI * Math.Floor(a / (2 * Math.PI));
            return a < h.Second - h.First;
        }

        /// <summary>From where to where round its axis what a surface covers winds (radians).</summary>
        private (double Low, double High) Spread(List<int> flats, StepSurface s)
        {
            double least = double.PositiveInfinity, most = double.NegativeInfinity;
            foreach (int i in flats)
                foreach (int f in _faces[i])
                    foreach (int x in _m.Faces[f])
                    {
                        double a = s.Swept ? s.Place(_m.Vertices[x]).Y : (_m.Vertices[x] - s.At).Dot(s.Axis) / s.Lead;
                        least = Math.Min(least, a);
                        most = Math.Max(most, a);
                    }

            return (least, most);
        }

        // ------------------------------------------------------------------ a thread's profile

        /// <summary>
        /// A thread's flanks: the edges of the mesh that lie in a plane through the axis, turned back along the screw, fall on the
        /// profile's own lines. What stands at one radius (the crest, the root) is a cylinder and found as one.
        /// </summary>
        private List<StepSurface> Threads(Helix h, List<int> free, Dictionary<int, (double R, double Angle, double Z)> place)
        {
            var found = new List<StepSurface>();
            double turn = 2 * Math.PI * Math.Abs(h.Lead);
            var edges = new List<(double R0, double W0, double R1, double W1, double Angle)>();
            var seen = new HashSet<(int, int)>();
            foreach (int i in free)
                foreach (int f in _faces[i])
                {
                    var c = _m.Faces[f];
                    for (int k = 0; k < c.Length; k++)
                    {
                        int a = c[k], b = c[(k + 1) % c.Length];
                        if (!seen.Add(a < b ? (a, b) : (b, a))) continue;
                        var (ra, ta, za) = place[a];
                        var (rb, tb, zb) = place[b];
                        if (Math.Abs(rb - ra) < 1e3 * _tol || Math.Abs(h.Lead) > 0.5 * Math.Max(ra, rb)) continue;
                        if (Math.Abs(Math.IEEERemainder(tb - ta, 2 * Math.PI)) * Math.Max(ra, rb) > 5 * _tol) continue;
                        if (ra > rb) (ra, za, rb, zb) = (rb, zb, ra, za);
                        edges.Add((ra, za - h.Lead * ta, rb, zb - h.Lead * ta, ta));
                    }
                }

            if (edges.Count < 8) return found;
            edges = edges.OrderByDescending(e => e.R1 - e.R0).ToList();
            var used = new bool[edges.Count];
            for (int i = 0; i < edges.Count && found.Count < 64; i++)
            {
                if (used[i]) continue;
                var e = edges[i];
                double slope = (e.W1 - e.W0) / (e.R1 - e.R0), low = e.R0, high = e.R1;
                var at = new List<double>();
                double Off(double r, double w) => Math.Abs(Math.IEEERemainder(w - e.W0 - slope * (r - e.R0), turn));
                var mine = new List<int>();
                for (int j = i; j < edges.Count; j++)
                {
                    var g = edges[j];
                    if (used[j] || Off(g.R0, g.W0) > 20 * _tol || Off(g.R1, g.W1) > 20 * _tol) continue;
                    mine.Add(j);
                    if (at.All(a => Math.Abs(Math.IEEERemainder(a - g.Angle, 2 * Math.PI)) > 1e-6)) at.Add(g.Angle);
                    low = Math.Min(low, g.R0);
                    high = Math.Max(high, g.R1);
                }

                if (at.Count < 4) continue;
                foreach (int j in mine) used[j] = true;
                at = at.Select(a => a < 0 ? a + 2 * Math.PI : a).OrderBy(a => a).ToList();
                if (h.Columns.Count == 0) h.Columns = at;
                // the usual step between its columns
                var steps = at.Select((a, k) => k > 0 ? a - at[k - 1] : a + 2 * Math.PI - at[at.Count - 1]).OrderBy(x => x).ToList();
                double step = steps[steps.Count / 2];
                if (step > WidestTurn + 1e-6) continue;   // no flat reaches from one to the next: other holes' edges that happen to point at this axis
                var s = new StepSurface
                {
                    Kind = StepSurfaceKind.Screw, Axis = h.Axis, At = h.At, U = h.U, Lead = h.Lead, Axial = true,
                    Section = new StepSection(new[] { new Vec2(low, e.W0 + slope * (low - e.R0)), new Vec2(high, e.W0 + slope * (high - e.R0)) }),
                    Slide = high * step * 1.1
                };
                // how deep its flats stand: the middle of what joins two columns
                double Deep(double r0, double r1) => Math.Abs(s.Off((s.Turned(new Vec2(r0, e.W0 + slope * (r0 - e.R0)), 0) + s.Turned(new Vec2(r1, e.W0 + slope * (r1 - e.R0)), step)) * 0.5));
                s.Sagitta = 1.1 * Math.Max(Math.Max(Deep(high, high), Deep(low, low)), Math.Max(Deep(low, high), Deep(high, low)));
                s.Slack = 2 * s.Sagitta + 1.2 * Math.Abs(h.Lead) * step;
                found.Add(s);
            }

            return found;
        }

        // ------------------------------------------------------------------ a gear's profile

        /// <summary>
        /// What turns slowly as it rises (a helical gear): turned back along the screw its vertices gather at the points of the
        /// profile across the axis, its triangles span two of them each.
        /// </summary>
        private List<StepSurface> Teeth(Helix h, List<int> free, Dictionary<int, (double R, double Angle, double Z)> place)
        {
            var found = new List<StepSurface>();
            var at = new List<Vec2>();
            var heights = new List<HashSet<long>>();
            var node = new Dictionary<int, int>();
            var grid = new Dictionary<(long, long), List<int>>();
            double cell = 100 * _tol, tol = 20 * _tol;
            foreach (var kv in place)
            {
                var (r, angle, z) = kv.Value;
                double a = angle - z / h.Lead;
                var q = new Vec2(r * Math.Cos(a), r * Math.Sin(a));
                long x = (long)Math.Floor(q.X / cell), y = (long)Math.Floor(q.Y / cell);
                int id = -1;
                for (long i = x - 1; i <= x + 1 && id < 0; i++)
                    for (long j = y - 1; j <= y + 1 && id < 0; j++)
                        if (grid.TryGetValue((i, j), out var l))
                            foreach (int k in l)
                                if ((at[k] - q).Length < tol)
                                {
                                    id = k;
                                    break;
                                }

                if (id < 0)
                {
                    id = at.Count;
                    at.Add(q);
                    heights.Add(new HashSet<long>());
                    if (!grid.TryGetValue((x, y), out var l)) grid[(x, y)] = l = new List<int>();
                    l.Add(id);
                }

                heights[id].Add((long)Math.Round(z / cell));
                node[kv.Key] = id;
            }

            var spans = new Dictionary<(int, int), int>();
            foreach (int i in free)
            {
                var ends = new HashSet<int>(_faces[i].SelectMany(f => _m.Faces[f]).Select(x => node[x]));
                if (ends.Count != 2 || ends.Any(e => heights[e].Count < (h.Once ? 2 : 3))) continue;
                var pair = (ends.Min(), ends.Max());
                spans[pair] = spans.TryGetValue(pair, out int n) ? n + 1 : 1;
            }

            var links = spans.Where(s => s.Value >= (h.Once ? 2 : 4)).Select(s => s.Key).OrderBy(k => k).ToList();
            if (links.Count == 0) return found;
            if (Math.Abs(h.Lead) < 0.5 * links.Max(k => Math.Max(at[k.Item1].Length, at[k.Item2].Length))) return found;   // a coil: its profile lies along the axis
            // the columns: the heights its vertices stand at
            var level = links.SelectMany(k => new[] { k.Item1, k.Item2 }).Distinct().SelectMany(k => heights[k]).GroupBy(z => z).OrderByDescending(g => g.Count()).Select(g => g.Key * cell).Take(2000).OrderBy(z => z).ToList();
            double step = level.Count < 2 ? 0.05 : Enumerable.Range(1, level.Count - 1).Select(i => (level[i] - level[i - 1]) / Math.Abs(h.Lead)).OrderBy(x => x).ElementAt((level.Count - 1) / 2);
            step = Math.Min(step, WidestTurn);
            h.Levels = level;
            // at one radius: the tip's and the root's lands are cylinders
            var round = new List<StepSurface>();
            var rest = new List<(int A, int B)>();
            foreach (var (a, b) in links)
            {
                double ra = at[a].Length, rb = at[b].Length, chord = (at[a] - at[b]).Length;
                if (Math.Abs(ra - rb) < tol && chord < 2 * ra * Math.Sin(WidestTurn / 2))
                {
                    if (round.Any(s => Math.Abs(s.Radius - ra) < 2 * tol)) continue;
                    round.Add(new StepSurface { Kind = StepSurfaceKind.Cylinder, Axis = h.Axis, At = h.At, U = h.U, Lead = h.Lead, Radius = (ra + rb) / 2 });
                }
                else rest.Add((a, b));
            }

            foreach (var s in round)
            {
                double widest = links.Where(l => Math.Abs(at[l.Item1].Length - s.Radius) < tol && Math.Abs(at[l.Item2].Length - s.Radius) < tol).Max(l => (at[l.Item1] - at[l.Item2]).Length);
                double half = Math.Min(1, (widest + s.Radius * step) / (2 * s.Radius));
                s.Sagitta = 1.1 * s.Radius * (1 - Math.Sqrt(1 - half * half));
                found.Add(s);
            }

            foreach (var section in Smoothed(Chains(rest), at, 1))
            {
                var s = new StepSurface { Kind = StepSurfaceKind.Screw, Axis = h.Axis, At = h.At, U = h.U, Lead = h.Lead, Section = section, Slide = section.P.Max(p => p.Length) * step * 1.1 };
                double deep = 0;
                for (int i = 0; i + 1 < section.P.Length; i++)
                {
                    deep = Math.Max(deep, Math.Abs(s.Off((s.Turned(section.P[i], 0) + s.Turned(section.P[i + 1], step)) * 0.5)));
                    deep = Math.Max(deep, Math.Abs(s.Off((s.Turned(section.P[i + 1], 0) + s.Turned(section.P[i], step)) * 0.5)));
                    deep = Math.Max(deep, Math.Abs(s.Off((s.Turned(section.P[i], 0) + s.Turned(section.P[i], step)) * 0.5)));
                }

                s.Sagitta = 1.1 * deep;
                found.Add(s);
            }

            return found;
        }

        // ------------------------------------------------------------------ profiles drawn straight

        /// <summary>
        /// Smooth curves drawn straight out (a spur gear's flanks, a cam, an ellipse): flats whose normals all stand square to one
        /// direction, joined along it, whose outline across it turns as a curve's chords do.
        /// </summary>
        private void FindExtrusions()
        {
            var tried = new List<Vec3>();
            for (int f = 0; f < _faces.Count && tried.Count < 60; f++)
            {
                if (_final[f] >= 0) continue;
                foreach (int g in Smooth(f).ToList())
                {
                    var (a, b) = _beside[f][g].OrderByDescending(e => (_m.Vertices[e.A] - _m.Vertices[e.B]).Length).First();
                    var along = _normal[f].Cross(_normal[g]).Normalized();
                    var edge = _m.Vertices[b] - _m.Vertices[a];
                    if (edge.Length < 1e3 * _tol || Math.Abs(Math.Abs(edge.Normalized().Dot(along)) - 1) > 1e-8) continue;
                    along = edge.Normalized();
                    if (tried.Any(t => Math.Abs(Math.Abs(t.Dot(along)) - 1) < 1e-10)) continue;
                    tried.Add(along);
                    Draw(along);
                    if (_final[f] >= 0) break;
                }
            }
        }

        private void Draw(Vec3 axis)
        {
            var u = axis.AnyPerpendicular().Normalized();
            var v = axis.Cross(u);
            var flats = Enumerable.Range(0, _faces.Count).Where(i => _final[i] < 0 && Math.Abs(_normal[i].Dot(axis)) < 1e-6).ToList();
            var at = new List<Vec2>();
            var grid = new Dictionary<(long, long), List<int>>();
            double cell = 100 * _tol, tol = 20 * _tol;
            int Node(Vec3 p)
            {
                var q = new Vec2(p.Dot(u), p.Dot(v));
                long x = (long)Math.Floor(q.X / cell), y = (long)Math.Floor(q.Y / cell);
                for (long i = x - 1; i <= x + 1; i++)
                    for (long j = y - 1; j <= y + 1; j++)
                        if (grid.TryGetValue((i, j), out var near))
                            foreach (int k in near)
                                if ((at[k] - q).Length < tol) return k;
                at.Add(q);
                if (!grid.TryGetValue((x, y), out var l)) grid[(x, y)] = l = new List<int>();
                l.Add(at.Count - 1);
                return at.Count - 1;
            }

            // each flat is a stretch of the outline, from the farthest of its edges along the axis to the other
            var mine = new Dictionary<(int, int), List<int>>();
            foreach (int i in flats)
            {
                var across = axis.Cross(_normal[i]);
                double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                Vec3 a = Vec3.Zero, b = Vec3.Zero;
                foreach (int x in _faces[i].SelectMany(f => _m.Faces[f]))
                {
                    double t = _m.Vertices[x].Dot(across);
                    if (t < lo) (lo, a) = (t, _m.Vertices[x]);
                    if (t > hi) (hi, b) = (t, _m.Vertices[x]);
                }

                int na = Node(a), nb = Node(b);
                if (na == nb) continue;
                var key = na < nb ? (na, nb) : (nb, na);
                if (!mine.TryGetValue(key, out var l)) mine[key] = l = new List<int>();
                l.Add(i);
            }

            var named = new Dictionary<(double, double), int>();
            for (int i = 0; i < at.Count; i++) named[(at[i].X, at[i].Y)] = i;
            var centres = _made.Keys.Select(k => Surfaces[k]).Where(s => s.Kind == StepSurfaceKind.Cylinder && Math.Abs(Math.Abs(s.Axis.Dot(axis)) - 1) < 1e-9).Select(s => new Vec2(s.At.Dot(u), s.At.Dot(v))).Distinct().ToList();
            foreach (var section in Smoothed(Chains(mine.Keys.OrderBy(k => k).ToList()), at, 4, piece => centres.Any(c => piece.All(p => Math.Abs((p - c).Length - (piece[0] - c).Length) < tol))))
            {
                var on = new List<int>();
                double deep = 0;
                var nodes = section.P.Select(p => named[(p.X, p.Y)]).ToList();
                for (int i = 0; i + 1 < nodes.Count; i++)
                {
                    if (mine.TryGetValue(nodes[i] < nodes[i + 1] ? (nodes[i], nodes[i + 1]) : (nodes[i + 1], nodes[i]), out var l)) on.AddRange(l);
                    deep = Math.Max(deep, Math.Abs(section.Nearest((section.P[i] + section.P[i + 1]) * 0.5, out _, out _)));
                }

                StepSurface s;
                if (OnCircle(section.P, tol, out var centre, out double radius))
                    s = new StepSurface { Kind = StepSurfaceKind.Cylinder, Axis = axis, At = u * centre.X + v * centre.Y, Radius = radius };
                else s = new StepSurface { Kind = StepSurfaceKind.Extrusion, Axis = axis, At = Vec3.Zero, U = u, Section = section };
                s.Sagitta = 1.2 * deep;
                s.Outward = on.Sum(i => Math.Sign(s.Gradient(Middle(i)).Dot(_normal[i]))) > 0;
                Put(on, s);
            }
        }

        // ------------------------------------------------------------------ outlines

        /// <summary>Stretches joined end to end into runs of points; one that comes back to its start repeats it at its end.</summary>
        private static List<List<int>> Chains(List<(int A, int B)> links)
        {
            var next = new Dictionary<int, List<int>>();
            void Link(int a, int b)
            {
                if (!next.TryGetValue(a, out var l)) next[a] = l = new List<int>();
                l.Add(b);
            }

            foreach (var (a, b) in links)
            {
                Link(a, b);
                Link(b, a);
            }

            var used = new HashSet<(int, int)>();
            var runs = new List<List<int>>();
            void Walk(int from, int to)
            {
                if (!used.Add((from, to))) return;
                used.Add((to, from));
                var run = new List<int> { from, to };
                while (next[to].Count == 2 && to != run[0])
                {
                    int on = next[to][0] == from ? next[to][1] : next[to][0];
                    if (!used.Add((to, on))) break;
                    used.Add((on, to));
                    (from, to) = (to, on);
                    run.Add(to);
                }

                runs.Add(run);
            }

            foreach (int start in next.Keys.Where(k => next[k].Count != 2).OrderBy(k => k).ToList())
                foreach (int to in next[start].ToList()) Walk(start, to);
            foreach (int start in next.Keys.OrderBy(k => k).ToList())
                foreach (int to in next[start].ToList()) Walk(start, to);
            return runs;
        }

        /// <summary>
        /// The runs parted at their corners and made curves. A chain of fewer stretches than <paramref name="least"/> says too little to
        /// be one, unless it is three even chords of a circle or a <paramref name="land"/> about an axis already known; with least at one, a stretch by itself is a line.
        /// </summary>
        private static List<StepSection> Smoothed(List<List<int>> runs, List<Vec2> at, int least, Func<List<Vec2>, bool>? land = null)
        {
            var sections = new List<StepSection>();
            foreach (var run in runs)
            {
                var p = run.Select(i => at[i]).ToList();
                bool closed = run.Count > 3 && run[0] == run[run.Count - 1];
                if (closed)
                {
                    p.RemoveAt(p.Count - 1);
                    // begun at a corner when it has one
                    int n = p.Count, corner = -1;
                    var breaks = Breaks(Enumerable.Range(0, n + 6).Select(i => p[i % n]).ToList());
                    for (int i = 3; i < n + 3 && corner < 0; i++)
                        if (breaks[i]) corner = i % n;
                    if (corner < 0)
                    {
                        // smooth all the way round: two halves with their directions in common
                        var ring = Enumerable.Range(-6, n + 13).Select(i => p[(i % n + n) % n]).ToList();
                        var dir = Directions(ring, out _);
                        int half = n / 2;
                        sections.Add(new StepSection(ring.GetRange(6, half + 1), dir.GetRange(6, half + 1)));
                        sections.Add(new StepSection(ring.GetRange(6 + half, n - half + 1), dir.GetRange(6 + half, n - half + 1)));
                        continue;
                    }

                    p = Enumerable.Range(corner, n + 1).Select(i => p[i % n]).ToList();
                }

                var parted = Breaks(p);
                int from = 0;
                for (int i = 1; i < p.Count; i++)
                {
                    if (i + 1 < p.Count && !parted[i]) continue;
                    var piece = p.GetRange(from, i - from + 1);
                    from = i;
                    int chords = piece.Count - 1;
                    if (chords == 1)
                    {
                        if (least <= 1) sections.Add(new StepSection(piece));
                        continue;
                    }

                    if (chords < least && !(chords == 3 && Even(piece)) && land?.Invoke(piece) != true)
                    {
                        if (least <= 1)
                            for (int k = 0; k < chords; k++) sections.Add(new StepSection(piece.GetRange(k, 2)));
                        continue;
                    }

                    // a curve of its own on either side of a jump in its bending: the root's land, its fillet, the involute
                    var dir = Directions(piece, out var jumps);
                    for (int k = 0; k + 1 < jumps.Count; k++) sections.Add(new StepSection(piece.GetRange(jumps[k], jumps[k + 1] - jumps[k] + 1), dir.GetRange(jumps[k], jumps[k + 1] - jumps[k] + 1)));
                }
            }

            return sections;
        }

        private static double Bend(IReadOnlyList<Vec2> p, int i)
        {
            Vec2 a = p[i] - p[i - 1], b = p[i + 1] - p[i];
            return Math.Atan2(a.Cross(b), a.Dot(b));
        }

        private static double Chord(IReadOnlyList<Vec2> p, int i) => (p[i + 1] - p[i]).Length;

        /// <summary>
        /// The points of an outline where it is no curve: a turn too wide, one its neighbours' bending does not account for (a
        /// corner), and the ends of a straight wall the curve runs into.
        /// </summary>
        private static bool[] Breaks(List<Vec2> p)
        {
            int n = p.Count;
            var at = new bool[n];
            var bend = new double[n];   // per mm
            for (int i = 1; i + 1 < n; i++)
            {
                double turn = Bend(p, i);
                bend[i] = 2 * turn / (Chord(p, i - 1) + Chord(p, i));
                at[i] = Math.Abs(turn) > WidestTurn;
            }

            // one wide turn between narrower ones the same way: the sharpest of a small fillet drawn with few chords
            var beside = Enumerable.Range(0, n).Select(i => Enumerable.Range(i - 1, 3).Where(j => j != i && j > 0 && j + 1 < n).ToList()).ToList();
            var fine = Enumerable.Range(1, Math.Max(0, n - 2)).Where(i => at[i] && Math.Abs(Bend(p, i)) < 1.6 * WidestTurn && beside[i].Count > 0 && beside[i].All(j => !at[j] && Bend(p, j) / Bend(p, i) > 0.4)).ToList();
            foreach (int i in fine) at[i] = false;

            for (int i = 1; i + 1 < n; i++)
            {
                if (at[i]) continue;
                double turn = Math.Abs(Bend(p, i));
                double before = i >= 2 && !at[i - 1] ? Math.Abs(bend[i - 1]) : double.NaN, after = i + 2 < n && !at[i + 1] ? Math.Abs(bend[i + 1]) : double.NaN;
                if (double.IsNaN(before) && double.IsNaN(after)) continue;
                if (double.IsNaN(before)) before = after;
                if (double.IsNaN(after)) after = before;
                double said = (before * Chord(p, i - 1) + after * Chord(p, i)) / 2;
                if (turn > 1.6 * said + 2.5 * Math.PI / 180) at[i] = true;
            }

            // a wall: the bend at its end is only the half the curve's own chord makes
            bool Straight(int chord, int end, int beyond)
            {
                // chord between end and its other point; the curve goes on over `end` to `beyond`
                if (end <= 0 || end >= n - 1 || at[end]) return false;
                int next = beyond > end ? end + 1 : end - 1;
                if (next <= 0 || next >= n - 1 || at[next]) return false;
                double own = Chord(p, chord), its = (p[next] - p[end]).Length, k = Math.Abs(bend[next]);
                return own > 2.5 * its && Math.Abs(Bend(p, end)) < k * (own / 2 + its) / 2;
            }

            var wall = new bool[n];
            for (int c = 0; c + 1 < n; c++)
            {
                bool left = c > 0 && !at[c], right = c + 1 < n - 1 && !at[c + 1];
                if (!left && !right) continue;
                wall[c] = (!left || Straight(c, c, c - 1)) && (!right || Straight(c, c + 1, c + 2));
            }

            for (int c = 0; c + 1 < n; c++)
            {
                if (!wall[c]) continue;
                // two in a row bend between themselves: a flatter stretch of the curve
                if (c > 0 && wall[c - 1] && !at[c] || c + 2 < n && wall[c + 1] && !at[c + 1]) continue;
                at[c] = at[c + 1] = true;
            }

            return at;
        }

        /// <summary>Three chords as long as one another, turning as little as they do evenly.</summary>
        private static bool Even(List<Vec2> p)
        {
            double a = Chord(p, 0), t = Bend(p, 1);
            return Math.Abs(t) < 5 * Math.PI / 180 && Enumerable.Range(1, p.Count - 2).All(i => Math.Abs(Chord(p, i) / a - 1) < 0.01 && Math.Abs(Bend(p, i) / t - 1) < 0.01);
        }

        private static bool OnCircle(Vec2[] p, double tol, out Vec2 centre, out double radius)
        {
            Vec2 a = p[0], b = p[p.Length / 2] - a, c = p[p.Length - 1] - a;
            double d = 2 * b.Cross(c);
            centre = a;
            radius = 0;
            if (p.Length < 3 || Math.Abs(d) < 1e-9 * (b.Length + c.Length)) return false;
            centre = a + new Vec2(c.Y * b.Dot(b) - b.Y * c.Dot(c), b.X * c.Dot(c) - c.X * b.Dot(b)) * (1 / d);
            var (o, r) = (centre, (a - centre).Length);
            radius = r;
            return r < 1e5 && p.All(x => Math.Abs((x - o).Length - r) < tol);
        }

        /// <summary>
        /// The direction of a smooth curve at each of its points, from the points about it (up to five): on one side only where its
        /// bending jumps there (a gear's root fillet into the involute), the mean of what the two sides say at the jump itself.
        /// </summary>
        private static List<Vec2> Directions(List<Vec2> p, out List<int> jump)
        {
            int n = p.Count;
            var bend = new double[n];
            for (int i = 1; i + 1 < n; i++) bend[i] = 2 * Bend(p, i) / (Chord(p, i - 1) + Chord(p, i));
            // at a jump the point's own bending is the mean of the two sides', by their chords: the likeliest first, two apart
            var likely = new List<(double Miss, int At)>();
            for (int i = 2; i + 2 < n; i++)
            {
                double a = bend[i - 1], b = bend[i + 1], wide = Math.Abs(b - a), l = Chord(p, i - 1), r = Chord(p, i);
                double miss = Math.Abs(bend[i] - (a * l + b * r) / (l + r)) / Math.Max(1e-12, wide);
                if (wide > 0.55 * Math.Max(Math.Abs(a), Math.Abs(b)) && miss < 0.45) likely.Add((miss, i));
            }

            jump = new List<int> { 0, n - 1 };
            foreach (var (_, i) in likely.OrderBy(x => x.Miss).ThenBy(x => x.At))
                if (jump.All(j => Math.Abs(j - i) >= 2)) jump.Add(i);
            jump.Sort();
            var k = new double[n];
            for (int i = 1; i < n; i++) k[i] = k[i - 1] + Chord(p, i - 1);
            Vec2 Slope(int i, int lo, int hi)
            {
                // the polynomial through up to five of the points between lo and hi, its slope at i
                int many = Math.Min(5, hi - lo + 1), first = Math.Max(lo, Math.Min(hi - many + 1, i - many / 2));
                var sum = new Vec2(0, 0);
                for (int j = first; j < first + many; j++)
                {
                    double w = 0;
                    if (j == i)
                    {
                        for (int m = first; m < first + many; m++)
                            if (m != i) w += 1 / (k[i] - k[m]);
                    }
                    else
                    {
                        w = 1 / (k[j] - k[i]);
                        for (int m = first; m < first + many; m++)
                            if (m != i && m != j) w *= (k[i] - k[m]) / (k[j] - k[m]);
                    }

                    sum += p[j] * w;
                }

                return sum * (1 / sum.Length);
            }

            var dir = new Vec2[n];
            for (int part = 0; part + 1 < jump.Count; part++)
                for (int i = jump[part]; i <= jump[part + 1]; i++)
                {
                    var s = Slope(i, jump[part], jump[part + 1]);
                    if (i == jump[part] && part > 0) s = (s + dir[i]) * (1 / (s + dir[i]).Length);
                    dir[i] = s;
                }

            return dir.ToList();
        }

        // ------------------------------------------------------------------ slivers

        /// <summary>
        /// What a chamfer leaves where it runs a thread's crest out: slivers between two columns whose corners lie on the flank, the
        /// crest and the cone but on no one of them. They go to the flank beside them; the corner goes where the three meet.
        /// </summary>
        private void TakeSlivers()
        {
            if (_helices.Count == 0) return;
            // what may take one: the flanks, and the cones and cylinders about the same axis that cut them off
            var reach = _reach;
            foreach (var s in _made.Keys.Select(k => Surfaces[k]).Distinct())
            {
                if (s.Slack > 0) reach[s] = (s.Slack, s.Slide);
                if (s.Kind is not (StepSurfaceKind.Cylinder or StepSurfaceKind.Cone)) continue;
                foreach (var h in _helices.Where(x => Math.Abs(Math.Abs(x.Axis.Dot(s.Axis)) - 1) < 1e-9 && Distance(x.At, s.At, s.Axis) < 50 * _tol))
                {
                    var wound = _made.Keys.Select(k => Surfaces[k]).Where(x => x.Slack > 0 && x.At.Equals(h.At) && x.Axis.Equals(h.Axis)).ToList();
                    if (wound.Count > 0) reach[s] = (wound.Max(x => x.Slack), wound.Max(x => x.Slide));
                }
            }

            // a chamfer the thread leaves only a flat or two of: on the cone all the same
            foreach (var s in reach.Keys.Where(s => !s.Swept).ToList())
                Put(Enumerable.Range(0, _faces.Count).Where(i => _final[i] < 0 && Fits(i, s, 20 * _tol, out _) && s.Gradient(Middle(i)).Dot(_normal[i]) > 0 == s.Outward && Math.Abs(s.Off(Middle(i))) < s.Sagitta + 20 * _tol).ToList(), s);
            bool last = false;   // a hair's facing says nothing at all: asked once nobody else takes any more
            for (bool again = true; again || !last;)
            {
                last = !again;
                again = false;
                for (int i = 0; i < _faces.Count; i++)
                {
                    if (_final[i] >= 0) continue;
                    int best = -1;
                    double least = double.PositiveInfinity;
                    foreach (int j in _beside[i].Keys)
                    {
                        if (_final[j] < 0 || !_made.ContainsKey(_final[j])) continue;
                        var s = Surfaces[_final[j]];
                        // facing much as it does (a bar's end stands on its chamfer's edge too), or too thin for its facing to say anything
                        if (!reach.TryGetValue(s, out var its) || s.Gradient(Middle(i)).Dot(_normal[i]) * (s.Outward ? 1 : -1) < (Thickness(i) is var thin && last && thin < 0.1 * its.Slack ? -1.1 : thin < its.Slack ? 0.1 : 0.77)) continue;
                        double worst = Math.Abs(s.Off(Middle(i)));
                        foreach (int x in _faces[i].SelectMany(f => _m.Faces[f]))
                        {
                            var p = _m.Vertices[x];
                            worst = Math.Max(worst, Math.Abs(s.Off(p)));
                            if (!s.Swept) continue;
                            double along = s.Place(p).X;
                            worst = Math.Max(worst, Math.Max(-along, along - s.Section!.Length));
                        }

                        if (worst > its.Slack || worst >= least) continue;
                        least = worst;
                        best = _final[j];
                    }

                    if (best < 0) continue;
                    _final[i] = best;
                    _made[best].Add(i);
                    Surfaces[best].Slide = Math.Max(Surfaces[best].Slide, reach[Surfaces[best]].Slide);
                    again = true;
                }
            }
        }

        /// <summary>How far off its flats may stand, and how far along it, for each surface that may take a sliver.</summary>
        private readonly Dictionary<StepSurface, (double Slack, double Slide)> _reach = new Dictionary<StepSurface, (double, double)>();

        /// <summary>A patch the true surfaces leave no room for (a chamfer that ends where the thread's root does) given to the neighbour nearest to it.</summary>
        public bool Absorb(int patch)
        {
            if (!_made.TryGetValue(patch, out var flats)) flats = Enumerable.Range(0, _faces.Count).Where(i => _final[i] == patch).ToList();   // a flat of its own
            int best = -1;
            double least = double.PositiveInfinity;
            foreach (int j in flats.SelectMany(i => _beside[i].Keys).Select(i => _final[i]).Distinct().Where(j => j != patch && _made.ContainsKey(j)).OrderBy(j => j))
            {
                var s = Surfaces[j];
                if (!_reach.TryGetValue(s, out var its)) continue;
                double worst = flats.SelectMany(i => _faces[i]).SelectMany(f => _m.Faces[f]).Max(v => Math.Abs(s.Off(_m.Vertices[v])));
                if (worst > its.Slack || worst >= least) continue;
                (least, best) = (worst, j);
            }

            if (best < 0) return false;
            foreach (int i in flats) _final[i] = best;
            _made[best].AddRange(flats);
            _made.Remove(patch);
            Surfaces[best].Slide = Math.Max(Surfaces[best].Slide, _reach[Surfaces[best]].Slide);
            Settle();
            return true;
        }

        /// <summary>Points found by where they are.</summary>
        private sealed class PointSet
        {
            private readonly IReadOnlyList<Vec3> _points;
            private readonly double _tol, _cell;
            private readonly Dictionary<(long, long, long), List<int>> _grid = new Dictionary<(long, long, long), List<int>>();

            public PointSet(IReadOnlyList<Vec3> points, double tol)
            {
                _points = points;
                _tol = tol;
                _cell = 10 * tol;
                for (int i = 0; i < points.Count; i++)
                {
                    var k = Key(points[i]);
                    if (!_grid.TryGetValue(k, out var l)) _grid[k] = l = new List<int>();
                    l.Add(i);
                }
            }

            private (long, long, long) Key(Vec3 p) => ((long)Math.Floor(p.X / _cell), (long)Math.Floor(p.Y / _cell), (long)Math.Floor(p.Z / _cell));

            /// <summary>The point there, or −1.</summary>
            public int Near(Vec3 p)
            {
                var (x, y, z) = Key(p);
                for (long i = x - 1; i <= x + 1; i++)
                    for (long j = y - 1; j <= y + 1; j++)
                        for (long k = z - 1; k <= z + 1; k++)
                            if (_grid.TryGetValue((i, j, k), out var l))
                                foreach (int v in l)
                                    if ((_points[v] - p).Length < _tol) return v;
                return -1;
            }
        }
    }
}
