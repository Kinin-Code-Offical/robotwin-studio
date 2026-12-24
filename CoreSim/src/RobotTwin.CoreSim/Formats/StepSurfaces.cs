using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Formats
{
    internal enum StepSurfaceKind
    {
        Plane,
        Cylinder,
        Cone,
        Sphere,
        Torus,
        Extrusion,
        Screw
    }

    /// <summary>[api-cad] A true surface under a patch of a mesh's faces: how far a point is off it and which way that grows.</summary>
    internal sealed partial class StepSurface
    {
        public StepSurfaceKind Kind;

        /// <summary>A plane's outward normal; a cylinder's axis; a cone's, towards where it widens.</summary>
        public Vec3 Axis;

        /// <summary>A point of the plane or of the axis; a cone's apex; a sphere's or a torus's middle.</summary>
        public Vec3 At;

        /// <summary>A cylinder's, a sphere's or a torus's ring's.</summary>
        public double Radius;

        /// <summary>A torus's tube's radius.</summary>
        public double Tube;

        /// <summary>A cone's half angle (radians).</summary>
        public double Half;

        /// <summary>The material is on the inside (a boss), not the outside (a hole).</summary>
        public bool Outward = true;

        /// <summary>How far the flat facets stand in from the surface at most: what a vertex on one may have to move.</summary>
        public double Sagitta;

        public double Off(Vec3 x)
        {
            var d = x - At;
            switch (Kind)
            {
                case StepSurfaceKind.Extrusion:
                case StepSurfaceKind.Screw:
                    Swing(x, out double off, out _, out _, out _);
                    return off;
                case StepSurfaceKind.Plane: return d.Dot(Axis);
                case StepSurfaceKind.Sphere: return d.Length - Radius;
                default:
                    double t = d.Dot(Axis), r = (d - Axis * t).Length;
                    if (Kind == StepSurfaceKind.Torus) return Math.Sqrt((r - Radius) * (r - Radius) + t * t) - Tube;
                    return Kind == StepSurfaceKind.Cylinder ? r - Radius : r * Math.Cos(Half) - t * Math.Sin(Half);
            }
        }

        public Vec3 Gradient(Vec3 x)
        {
            var d = x - At;
            switch (Kind)
            {
                case StepSurfaceKind.Extrusion:
                case StepSurfaceKind.Screw:
                    Swing(x, out _, out var gradient, out _, out _);
                    return gradient;
                case StepSurfaceKind.Plane: return Axis;
                case StepSurfaceKind.Sphere: return d.Length < 1e-12 ? Vec3.UnitZ : d.Normalized();
                default:
                    var r = d - Axis * d.Dot(Axis);
                    var u = r.Length < 1e-12 ? Axis.AnyPerpendicular().Normalized() : r.Normalized();
                    if (Kind == StepSurfaceKind.Torus)
                    {
                        var g = u * (r.Length - Radius) + Axis * d.Dot(Axis);
                        return g.Length < 1e-12 ? u : g.Normalized();
                    }

                    return Kind == StepSurfaceKind.Cylinder ? u : u * Math.Cos(Half) - Axis * Math.Sin(Half);
            }
        }

        /// <summary>The point moved as little as it can onto every one of the surfaces; false when there is none near.</summary>
        public static bool Solve(IReadOnlyList<StepSurface> on, ref Vec3 x, double reach)
        {
            var from = x;
            var apart = on.Distinct().ToList();
            for (int pass = 0; pass < 30 && apart.Count <= 2; pass++)
            {
                // one surface or two: straight along their normals
                double f0 = apart[0].Off(x), f1 = apart.Count > 1 ? apart[1].Off(x) : 0;
                if (Math.Max(Math.Abs(f0), Math.Abs(f1)) < 1e-11) return true;
                var g0 = apart[0].Gradient(x);
                if (apart.Count == 1) x -= g0 * f0;
                else
                {
                    var g1 = apart[1].Gradient(x);
                    double c = g0.Dot(g1), det = 1 - c * c;
                    if (det < 1e-10) x -= (g0 * f0 + g1 * f1) * 0.5;
                    else x -= (g0 * (f0 - c * f1) + g1 * (f1 - c * f0)) * (1 / det);
                }

                if (!((x - from).Length <= reach)) return false;
            }

            // three or more with a screw among them: a thread runs out where its chamfer, its root and the end meet, almost along one another
            for (int pass = 0; pass < 40 && apart.Count > 2 && apart.Any(s => s.Slide > 0); pass++)
            {
                double worst = 0, xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
                var b = Vec3.Zero;
                foreach (var s in apart)
                {
                    double f = s.Off(x);
                    var g = s.Gradient(x);
                    worst = Math.Max(worst, Math.Abs(f));
                    (xx, xy, xz) = (xx + g.X * g.X, xy + g.X * g.Y, xz + g.X * g.Z);
                    (yy, yz, zz) = (yy + g.Y * g.Y, yz + g.Y * g.Z, zz + g.Z * g.Z);
                    b += g * f;
                }

                if (worst < 1e-10) return true;
                double keep = 1e-9 * (xx + yy + zz);
                (xx, yy, zz) = (xx + keep, yy + keep, zz + keep);
                double det = xx * (yy * zz - yz * yz) - xy * (xy * zz - yz * xz) + xz * (xy * yz - yy * xz);
                var step = new Vec3(
                    (b.X * (yy * zz - yz * yz) - xy * (b.Y * zz - yz * b.Z) + xz * (b.Y * yz - yy * b.Z)) / det,
                    (xx * (b.Y * zz - yz * b.Z) - b.X * (xy * zz - yz * xz) + xz * (xy * b.Z - b.Y * xz)) / det,
                    (xx * (yy * b.Z - b.Y * yz) - xy * (xy * b.Z - b.Y * xz) + b.X * (xy * yz - yy * xz)) / det);
                x -= step;
                if (!((x - from).Length <= reach)) return false;
                if (step.Length < 1e-13) break;
            }

            for (int pass = 0; pass < 30 && apart.Count > 2; pass++)
            {
                double worst = 0;
                double a00 = 1e-13, a01 = 0, a02 = 0, a11 = 1e-13, a12 = 0, a22 = 1e-13;
                var b = Vec3.Zero;
                foreach (var s in apart)
                {
                    double f = s.Off(x);
                    var g = s.Gradient(x);
                    worst = Math.Max(worst, Math.Abs(f));
                    a00 += g.X * g.X;
                    a01 += g.X * g.Y;
                    a02 += g.X * g.Z;
                    a11 += g.Y * g.Y;
                    a12 += g.Y * g.Z;
                    a22 += g.Z * g.Z;
                    b -= g * f;
                }

                if (worst < 1e-11) return true;
                // the normal equations (a hair of damping picks the shortest step where the surfaces leave the point free)
                double c00 = a11 * a22 - a12 * a12, c01 = a02 * a12 - a01 * a22, c02 = a01 * a12 - a02 * a11, det = a00 * c00 + a01 * c01 + a02 * c02;
                if (Math.Abs(det) < 1e-60) return worst < 1e-6;
                double c11 = a00 * a22 - a02 * a02, c12 = a01 * a02 - a00 * a12, c22 = a00 * a11 - a01 * a01;
                x += new Vec3(c00 * b.X + c01 * b.Y + c02 * b.Z, c01 * b.X + c11 * b.Y + c12 * b.Z, c02 * b.X + c12 * b.Y + c22 * b.Z) * (1 / det);
                if (!((x - from).Length <= reach)) return false;
            }

            var at = x;
            return on.All(s => Math.Abs(s.Off(at)) < 1e-6);
        }
    }

    /// <summary>
    /// [api-cad] The true surfaces a mesh stands for. Faces in one plane are one face again; a run of narrow flats whose planes
    /// stand equally far from one axis is the cylinder they were cut from, flats that all pass through one point round an axis a
    /// cone, facets whose corners lie on one ball a sphere, and bands about one axis whose edges lie on a circle beside it a torus
    /// (a rounded shoulder, a ball race). Threads, gears and curves drawn straight out are found in StepSweeps.cs. What fits none of
    /// them stays flat, as it is drawn.
    /// </summary>
    internal sealed partial class StepPatches
    {
        /// <summary>The widest turn between two flats of a round surface: a regular prism of fewer than sixteen sides is a prism.</summary>
        private const double WidestTurn = 22.6 * Math.PI / 180;

        private readonly PolyMesh _m;
        private readonly double _tol;

        /// <summary>Each mesh face's flat patch, and each flat patch's final one.</summary>
        private readonly int[] _flat;

        private readonly List<Vec3> _normal = new List<Vec3>();
        private readonly List<double> _d = new List<double>();
        private readonly List<List<int>> _faces = new List<List<int>>();
        private readonly List<Dictionary<int, List<(int A, int B)>>> _beside = new List<Dictionary<int, List<(int, int)>>>();

        /// <summary>The patch each face of the mesh ends up in.</summary>
        public int[] PatchOf { get; }

        public List<StepSurface> Surfaces { get; } = new List<StepSurface>();

        /// <summary>The flats each round patch was made of, so it can be given up for them.</summary>
        private readonly Dictionary<int, List<int>> _made = new Dictionary<int, List<int>>();

        private readonly int[] _final;

        public StepPatches(PolyMesh m, double tolerance)
        {
            _m = m;
            _tol = tolerance;
            _flat = Enumerable.Repeat(-1, m.Faces.Count).ToArray();
            PatchOf = new int[m.Faces.Count];
            FindPlanes();
            _final = Enumerable.Repeat(-1, _faces.Count).ToArray();
            FindScrews();
            FindRamps();
            FindTwists();
            FindBalls();
            FindRound();
            TakeSlivers();
            FindExtrusions();
            for (int i = 0; i < _faces.Count; i++)
                if (_final[i] < 0) _final[i] = Flat(i);
            Settle();
        }

        /// <summary>Each face's patch. (A round patch beside flats that stand for something round nobody named meets them where the
        /// true surface does: their planes cut it. Where that outline would cross itself the writer finds it.)</summary>
        private void Settle()
        {
            for (int f = 0; f < PatchOf.Length; f++) PatchOf[f] = _final[_flat[f]];
        }

        private int Flat(int i)
        {
            Surfaces.Add(new StepSurface { Kind = StepSurfaceKind.Plane, Axis = _normal[i], At = _m.Vertices[_m.Faces[_faces[i][0]][0]] is var v ? v + _normal[i] * (_d[i] - v.Dot(_normal[i])) : v });
            return Surfaces.Count - 1;
        }

        /// <summary>Gives a round patch up for the flats it was made of; false when it is one already.</summary>
        public bool GiveUp(int patch)
        {
            if (!_made.TryGetValue(patch, out var flats)) return false;
            foreach (int i in flats) _final[i] = Flat(i);
            _made.Remove(patch);
            Settle();
            return true;
        }

        /// <summary>Every round patch given up; false when there is none left.</summary>
        public bool GiveUpAll()
        {
            bool any = false;
            foreach (int p in _made.Keys.ToList()) any |= GiveUp(p);
            return any;
        }

        private void FindPlanes()
        {
            var edges = _m.EdgeFaces();
            var area = Enumerable.Range(0, _m.Faces.Count).Select(_m.FaceArea).ToArray();
            var near = new List<(int Face, int A, int B)>[_m.Faces.Count];
            for (int i = 0; i < near.Length; i++) near[i] = new List<(int, int, int)>();
            foreach (var kv in edges)
            {
                if (kv.Value.Count != 2) continue;
                var (a, b) = PolyMesh.EdgeOf(kv.Key);
                near[kv.Value[0]].Add((kv.Value[1], a, b));
                near[kv.Value[1]].Add((kv.Value[0], a, b));
            }

            double cos = Math.Cos(0.02 * Math.PI / 180);
            // narrower than the tolerance: its normal means nothing, it goes with whichever plane it lies in
            var thin = Enumerable.Range(0, _m.Faces.Count).Select(f => area[f] < 2 * _tol * _m.Faces[f].Select((v, i) => (_m.Vertices[v] - _m.Vertices[_m.Faces[f][(i + 1) % _m.Faces[f].Length]]).Length).Max()).ToArray();
            foreach (int seed in Enumerable.Range(0, _m.Faces.Count).OrderByDescending(i => area[i]))
            {
                if (_flat[seed] >= 0) continue;
                var n = _m.FaceNormal(seed);
                double d = _m.Faces[seed].Average(v => _m.Vertices[v].Dot(n));
                int id = _faces.Count;
                var mine = new List<int> { seed };
                _flat[seed] = id;
                for (int k = 0; k < mine.Count; k++)
                    foreach (var (g, _, _) in near[mine[k]])
                    {
                        if (_flat[g] >= 0) continue;
                        // its corners in the plane; a sliver's own normal says little
                        if (_m.Faces[g].Any(v => Math.Abs(_m.Vertices[v].Dot(n) - d) > _tol)) continue;
                        double turn = _m.FaceNormal(g).Dot(n);
                        if (!thin[g] && turn < cos && (turn < 0.5 || area[g] > 1e-3 * area[seed])) continue;
                        _flat[g] = id;
                        mine.Add(g);
                    }

                _faces.Add(mine);
                _normal.Add(n);
                _d.Add(d);
            }

            for (int i = 0; i < _faces.Count; i++) _beside.Add(new Dictionary<int, List<(int, int)>>());
            for (int f = 0; f < near.Length; f++)
                foreach (var (g, a, b) in near[f])
                {
                    int i = _flat[f], j = _flat[g];
                    if (i == j) continue;
                    if (!_beside[i].TryGetValue(j, out var shared)) _beside[i][j] = shared = new List<(int, int)>();
                    shared.Add((a, b));
                }
        }

        private double Turn(int i, int j) => Math.Acos(Math.Max(-1, Math.Min(1, _normal[i].Dot(_normal[j]))));

        private IEnumerable<int> Smooth(int i) => _beside[i].Keys.Where(j => _final[j] < 0 && Turn(i, j) is > 2e-4 and <= WidestTurn);

        /// <summary>A run of flats round an axis: a cylinder, a cone or one band of something rounder.</summary>
        private readonly List<(List<int> Members, StepSurface Surface)> _bands = new List<(List<int>, StepSurface)>();

        private void FindRound()
        {
            FindBands();
            foreach (var (members, surface) in _bands)
                foreach (int i in members) _final[i] = -1;   // free again: the bands that make a torus are taken as that
            Rough();
            var used = new bool[_bands.Count];
            for (int i = 0; i < _bands.Count; i++)
                if (!used[i]) Torus(i, used);
            for (int i = 0; i < _bands.Count; i++)
                if (!used[i]) Take(_bands[i].Members, _bands[i].Surface);
            Chords();
        }

        /// <summary>
        /// Bands whose few flats are too thin to show their axis well (a chamfer a thread leaves slivers of) given to the one that
        /// shows it, where they lie on that one.
        /// </summary>
        private void Rough()
        {
            for (int i = _bands.Count - 1; i >= 0; i--)
            {
                var s = _bands[i].Surface;
                if (s.Kind == StepSurfaceKind.Sphere) continue;
                int best = -1;
                var its = new List<int>();
                for (int j = 0; j < _bands.Count; j++)
                {
                    var t = _bands[j].Surface;
                    double along = Math.Abs(t.Axis.Dot(s.Axis));
                    if (j == i || t.Kind != s.Kind || t.Outward != s.Outward || _bands[j].Members.Count <= _bands[i].Members.Count || along < 0.99999 || along > 1 - 1e-12) continue;
                    var on = _bands[i].Members.Where(k => Fits(k, t, 20 * _tol, out _)).ToList();
                    if (on.Count > its.Count) (best, its) = (j, on);
                }

                if (2 * its.Count < _bands[i].Members.Count) continue;
                _bands[best].Members.AddRange(its);   // what is left of it is a sliver of something else
                _bands.RemoveAt(i);
            }
        }

        /// <summary>
        /// A cylinder cut into stretches of a chord or two (the lands between a pulley's teeth): too few to say what they are by
        /// themselves, but as deep in the same cylinder as the chords of those that did.
        /// </summary>
        private void Chords()
        {
            foreach (var s in _made.OrderBy(k => k.Key).Select(k => Surfaces[k.Key]).Where(s => s.Kind == StepSurfaceKind.Cylinder && s.Sagitta > 0).Distinct().ToList())
            {
                double deep = s.Radius - s.Sagitta, tol = 20 * _tol;
                var mine = new List<int>();
                for (int i = 0; i < _faces.Count; i++)
                {
                    if (_final[i] >= 0 || Math.Abs(_normal[i].Dot(s.Axis)) > 1e-6) continue;
                    double h = _d[i] - _normal[i].Dot(s.At);
                    if (h > 0 != s.Outward || Math.Abs(Math.Abs(h) - deep) > tol) continue;
                    if (_faces[i].SelectMany(f => _m.Faces[f]).All(v => s.Off(_m.Vertices[v]) is var off && off < tol && off > -s.Sagitta - tol)) mine.Add(i);
                }

                if (mine.Count > 0) Put(mine, s);
            }
        }

        /// <summary>The bands beside this one, about the same axis and turning smoothly into it, whose edges all lie on one circle beside the axis.</summary>
        private void Torus(int seed, bool[] used)
        {
            var s0 = _bands[seed].Surface;
            var axis = s0.Axis;
            var bandOf = new Dictionary<int, int>();
            for (int i = 0; i < _bands.Count; i++)
                if (!used[i] && Math.Abs(Math.Abs(_bands[i].Surface.Axis.Dot(axis)) - 1) < 1e-9 && Distance(_bands[i].Surface.At, s0.At, axis) < 20 * _tol)
                    foreach (int m in _bands[i].Members) bandOf[m] = i;
            // a band's two edges in the half plane through the axis: how far out, how far along
            var ends = new Dictionary<int, List<Vec2>>();
            List<Vec2> Edges(int band) => ends.TryGetValue(band, out var known) ? known : ends[band] = Whole(band) is { Count: 2 } w ? w : Shared(band);
            Vec2 At(int v)
            {
                var d = _m.Vertices[v] - s0.At;
                double t = d.Dot(axis);
                return new Vec2((d - axis * t).Length, t);
            }

            // [halka-kesik] a band something cut into has corners all over it: its edges are where the next bands of the ring join it,
            // as far out as the ring's own corners stand on them
            List<Vec2> Shared(int band)
            {
                var pts = new List<Vec2>();
                foreach (var side in _bands[band].Members.SelectMany(i => _beside[i].Where(kv => bandOf.TryGetValue(kv.Key, out int j) && j != band && Turn(i, kv.Key) <= WidestTurn)
                    .SelectMany(kv => kv.Value.Select(e => (Next: bandOf[kv.Key], A: At(e.A), B: At(e.B))))).GroupBy(x => x.Next).OrderBy(g => g.Key))
                {
                    var on = side.SelectMany(x => new[] { x.A, x.B }).ToList();
                    if (on.Any(p => Math.Abs(p.Y - on[0].Y) > 20 * _tol)) return new List<Vec2>();   // not joined along a circle about the axis
                    var far = on.OrderByDescending(p => p.X).First();
                    if (pts.All(q => (q - far).Length > 20 * _tol)) pts.Add(far);
                }

                return pts;
            }

            List<Vec2> Whole(int band)
            {
                var pts = new List<Vec2>();
                foreach (int v in _bands[band].Members.SelectMany(i => _faces[i]).SelectMany(f => _m.Faces[f]).Distinct())
                {
                    var p = At(v);
                    if (pts.All(q => (q - p).Length > 20 * _tol)) pts.Add(p);
                }

                return pts;
            }

            HashSet<int> Beside(int band) => new HashSet<int>(_bands[band].Members.SelectMany(i => _beside[i].Keys.Where(j => bandOf.ContainsKey(j) && bandOf[j] != band && Turn(i, j) <= WidestTurn)).Select(j => bandOf[j]));
            // every corner of the band as near the ring's tube as its flats are: chords round the axis stand inside it on the outer
            // half and outside it on the inner one
            bool Under(int band, Vec2 centre, double tube)
            {
                double deep = _bands[band].Surface.Sagitta + tube * (1 - Math.Cos(WidestTurn / 2)) + 20 * _tol;
                return _bands[band].Members.SelectMany(i => _faces[i]).SelectMany(f => _m.Faces[f]).Distinct().All(v => Math.Abs((At(v) - centre).Length - tube) < deep);
            }

            var first = Edges(seed);
            if (first.Count != 2) return;
            foreach (int next in Beside(seed))
            {
                var second = Edges(next);
                var far = second.Where(p => first.All(q => (q - p).Length > 20 * _tol)).ToList();
                if (second.Count != 2 || far.Count != 1) continue;
                // the circle through the three edges
                Vec2 a = first[0], b = first[1] - a, c = far[0] - a;
                double d = 2 * b.Cross(c);
                if (Math.Abs(d) < 1e-9 * (b.Length + c.Length)) continue;
                var centre = a + new Vec2(c.Y * b.Dot(b) - b.Y * c.Dot(c), b.X * c.Dot(c) - c.X * b.Dot(b)) * (1 / d);
                double tube = (a - centre).Length;
                if (tube > 1e5 || centre.X < tube * 1.0001) continue;   // the circle beside the axis, not across it
                var run = new List<int> { seed };
                var seen = new HashSet<int> { seed };
                for (int k = 0; k < run.Count; k++)
                    foreach (int j in Beside(run[k]))
                        if (!seen.Contains(j) && Edges(j) is { Count: 1 or 2 } e && e.All(p => Math.Abs((p - centre).Length - tube) < 20 * _tol) && (e.Count == 2 || Under(j, centre, tube)))
                        {
                            seen.Add(j);
                            run.Add(j);
                        }

                if (run.Count < 3) continue;
                var s = new StepSurface { Kind = StepSurfaceKind.Torus, Axis = axis, At = s0.At + axis * centre.Y, Radius = centre.X, Tube = tube };
                var flat = _bands[seed].Members[0];
                s.Outward = s.Gradient(_m.FaceCenter(_faces[flat][0])).Dot(_normal[flat]) > 0;
                s.Sagitta = run.Max(i => _bands[i].Surface.Sagitta) + tube * (1 - Math.Cos(WidestTurn / 2));
                var members = run.SelectMany(i => _bands[i].Members).ToList();
                foreach (int i in run) used[i] = true;
                // all the way round its tube: the inner half and the outer one
                var round = members.SelectMany(i => _faces[i]).Select(f => _m.FaceCenter(f) - s0.At).Select(d => Math.Atan2(d.Dot(axis) - centre.Y, (d - axis * d.Dot(axis)).Length - centre.X)).OrderBy(x => x).ToList();
                bool whole = round[0] + 2 * Math.PI - round[round.Count - 1] < 1.5 * WidestTurn && Enumerable.Range(1, round.Count - 1).All(i => round[i] - round[i - 1] < 1.5 * WidestTurn);
                if (!whole)
                {
                    Take(members, s);
                    return;
                }

                bool Outer(int band) => _bands[band].Members.SelectMany(i => _faces[i]).Average(f => (_m.FaceCenter(f) - s0.At) is var d ? (d - axis * d.Dot(axis)).Length : 0) > centre.X;
                Take(run.Where(Outer).SelectMany(i => _bands[i].Members).ToList(), s);
                Take(run.Where(i => !Outer(i)).SelectMany(i => _bands[i].Members).ToList(), s);
                return;
            }
        }

        private void FindBands()
        {
            for (int f1 = 0; f1 < _faces.Count; f1++)
            {
                if (_final[f1] >= 0) continue;
                var around = Smooth(f1).ToList();
                bool found = false;
                for (int i = 0; i < around.Count && !found; i++)
                    for (int j = i + 1; j < around.Count && !found; j++)
                    {
                        if (Round(around[i], f1, around[j]) is not { } s) continue;
                        var members = Grow(f1, s);
                        if (Ways(members) < 4) continue;
                        if (!Holds(members, s))
                        {
                            // on a thread's chamfer a corner may stand a hair outside: the flats at it are taken with the slivers
                            int all = members.Count;
                            if (!_helices.Any(x => Math.Abs(Math.Abs(x.Axis.Dot(s.Axis)) - 1) < 1e-9 && Distance(x.At, s.At, s.Axis) < 50 * _tol)) continue;
                            members.RemoveAll(m => !Holds(new List<int> { m }, s));
                            if (Ways(members) < 4 || members.Count < 0.75 * all || !members.Contains(f1)) continue;
                        }

                        foreach (int i1 in members) _final[i1] = 0;
                        _bands.Add((members, s));
                        found = true;
                    }
            }
        }

        /// <summary>
        /// How many ways the flats face, to four: any three lie on some cylinder (a narrow flat across a bar and the chord on each side
        /// of it), and one of them cut in two by a hole is still one.
        /// </summary>
        private int Ways(List<int> flats)
        {
            var ways = new List<Vec3>();
            foreach (int i in flats)
                if (ways.Count < 4 && ways.All(n => (n - _normal[i]).LengthSquared > 1e-8)) ways.Add(_normal[i]);
            return ways.Count;
        }

        /// <summary>The cylinder or cone three neighbouring flats were cut from, or null.</summary>
        private StepSurface? Round(int f0, int f1, int f2)
        {
            Vec3 n0 = _normal[f0], n1 = _normal[f1], n2 = _normal[f2];
            var a = (n1 - n0).Cross(n2 - n1);
            double la = a.Length, step = (n1 - n0).Length;
            if (la < 1e-3 * step * step || la < 1e-12) return null;   // the three turn about no one axis
            a *= 1 / la;
            double lean = n1.Dot(a);
            // a vertex of the ruling between two of the flats: on the surface itself
            var edge = _beside[f1][f0][0];
            Vec3 on = _m.Vertices[edge.A], other = _m.Vertices[edge.B];
            if (Math.Abs(lean) < 1e-6)
            {
                // the flats as far from the axis as each other: n·c + h = d
                var (u, v) = (n1, a.Cross(n1));
                double x0 = n0.Dot(u), y0 = n0.Dot(v), x2 = n2.Dot(u), y2 = n2.Dot(v);
                // n1: cu + h = d1
                double p0 = x0 - 1, q0 = y0, r0 = _d[f0] - _d[f1], p2 = x2 - 1, q2 = y2, r2 = _d[f2] - _d[f1], det = p0 * q2 - p2 * q0;
                if (Math.Abs(det) < 1e-14) return null;
                double cu = (r0 * q2 - r2 * q0) / det, cv = (p0 * r2 - p2 * r0) / det, h = _d[f1] - cu;
                var centre = u * cu + v * cv;
                double radius = Distance(on, centre, a);
                if (radius < 1e-4 || radius > 1e5 || Math.Abs(Distance(other, centre, a) - radius) > 10 * _tol) return null;   // the shared edge runs along the axis
                return new StepSurface { Kind = StepSurfaceKind.Cylinder, Axis = a, At = centre, Radius = radius, Outward = h > 0, Sagitta = Math.Max(0, radius - Math.Abs(h)) };
            }

            // a cone: every flat runs through its point. Each takes a small turn about the axis: four flats a quarter turn apart are
            // the corner of something else (any corner of a ball's net has a flat cone of its own)
            Vec3 Out(Vec3 n) => (n - a * n.Dot(a)).Normalized();
            if (Math.Min(Out(n0).Dot(Out(n1)), Out(n1).Dot(Out(n2))) < Math.Cos(WidestTurn)) return null;
            double dd = n0.Dot(n1.Cross(n2));
            if (Math.Abs(dd) < 1e-12) return null;
            var apex = (n1.Cross(n2) * _d[f0] + n2.Cross(n0) * _d[f1] + n0.Cross(n1) * _d[f2]) * (1 / dd);
            var far = (on - apex).Length > (other - apex).Length ? on : other;
            var along = far - apex;
            if (along.Length < 1e-4 || along.Length > 1e5) return null;
            if (along.Dot(a) < 0) a = -a;
            double half = Math.Acos(Math.Max(-1, Math.Min(1, along.Normalized().Dot(a))));
            if (half < 1e-3 || half > Math.PI / 2 - 1e-3) return null;
            double wide = along.Length * Math.Sin(half);
            return new StepSurface { Kind = StepSurfaceKind.Cone, Axis = a, At = apex, Half = half, Outward = n1.Dot(a) < 0, Sagitta = wide * (1 - Math.Cos(Math.Max(Turn(f0, f1), Turn(f1, f2)) / 2 / Math.Cos(half))) + _tol };
        }

        private static double Distance(Vec3 x, Vec3 at, Vec3 axis) => (x - at - axis * (x - at).Dot(axis)).Length;

        /// <summary>The flats joined to one another that the surface was cut into.</summary>
        private List<int> Grow(int seed, StepSurface s)
        {
            double lean = _normal[seed].Dot(s.Axis), h = _d[seed] - _normal[seed].Dot(s.At);
            double tol = 20 * _tol;
            var list = new List<int> { seed };
            var seen = new HashSet<int> { seed };
            for (int k = 0; k < list.Count; k++)
                foreach (int j in Smooth(list[k]))
                {
                    if (seen.Contains(j)) continue;
                    if (Math.Abs(_normal[j].Dot(s.Axis) - lean) > 2e-5 || Math.Abs(_d[j] - _normal[j].Dot(s.At) - h) > tol) continue;
                    // joined along a line of the surface
                    if (_beside[list[k]][j].Any(e => Math.Abs(s.Off(_m.Vertices[e.A])) > tol || Math.Abs(s.Off(_m.Vertices[e.B])) > tol)) continue;
                    seen.Add(j);
                    list.Add(j);
                }

            return list;
        }

        private bool Holds(List<int> members, StepSurface s)
        {
            double tol = 20 * _tol;
            // no corner outside the surface (inside, for a hole): the flats are chords of it
            foreach (int i in members)
                foreach (int f in _faces[i])
                    foreach (int v in _m.Faces[f])
                    {
                        double off = s.Off(_m.Vertices[v]);
                        if (off > tol || off < -s.Sagitta * 1.05 - tol) return false;
                    }

            return true;
        }

        private void Take(List<int> members, StepSurface s)
        {
            // round the whole turn: two halves, each a face with a plain outline
            var (u, v) = (s.Axis.AnyPerpendicular().Normalized(), Vec3.Zero);
            v = s.Axis.Cross(u);
            var turned = members.Select(i => (Flat: i, Angle: Math.Atan2(_normal[i].Dot(v), _normal[i].Dot(u)))).OrderBy(x => x.Angle).ToList();
            double widest = 0;
            int gap = 0;
            for (int i = 0; i < turned.Count; i++)
            {
                double next = i + 1 < turned.Count ? turned[i + 1].Angle : turned[0].Angle + 2 * Math.PI;
                if (next - turned[i].Angle <= widest) continue;
                widest = next - turned[i].Angle;
                gap = i;
            }

            if (widest > WidestTurn * 1.5)
            {
                if (_helices.Any(x => Math.Abs(Math.Abs(x.Axis.Dot(s.Axis)) - 1) < 1e-9 && Distance(x.At, s.At, s.Axis) < 50 * _tol)) s = Known(s);
                Put(members, s);
                return;
            }

            // wound with a thread: parted where the thread's flanks are
            if (_helices.FirstOrDefault(x => Math.Abs(Math.Abs(x.Axis.Dot(s.Axis)) - 1) < 1e-9 && Distance(x.At, s.At, s.Axis) < 50 * _tol) is { } h)
            {
                s = Known(s);
                var half = members.ToLookup(i => Half(h, AngleRound(h, i)));
                Put(half[true].ToList(), s);
                Put(half[false].ToList(), s);
                return;
            }

            // the same flat cut in pieces has one angle: the halves part between angles, not pieces
            var angles = new List<double>();
            foreach (var (_, angle) in turned)
                if (angles.Count == 0 || angle - angles[angles.Count - 1] > 1e-6) angles.Add(angle);
            _ = gap;
            double middle = angles[angles.Count / 2] - 1e-7;
            Put(turned.Where(x => x.Angle < middle).Select(x => x.Flat).ToList(), s);
            Put(turned.Where(x => x.Angle >= middle).Select(x => x.Flat).ToList(), s);
        }

        /// <summary>The surface itself when it was met before: a thread's crest is found in pieces, and they are one cylinder.</summary>
        private StepSurface Known(StepSurface s) => _made.Keys.OrderBy(k => k).Select(k => Surfaces[k]).FirstOrDefault(x => x.Kind == s.Kind && x.Outward == s.Outward
            && Math.Abs(Math.Abs(x.Axis.Dot(s.Axis)) - 1) < 1e-9 && Math.Abs(x.Radius - s.Radius) < 20 * _tol && Math.Abs(x.Half - s.Half) < 1e-5
            && (s.Kind == StepSurfaceKind.Cylinder ? Distance(x.At, s.At, s.Axis) : (x.At - s.At).Length) < 50 * _tol) ?? s;

        private void Put(List<int> members, StepSurface s)
        {
            // a face is one piece: a crest wound on a bar, or a bore a slot runs through, is as many as it hangs together in
            var left = new HashSet<int>(members);
            foreach (int first in members)
            {
                if (!left.Remove(first)) continue;
                var piece = new List<int> { first };
                for (int k = 0; k < piece.Count; k++)
                    foreach (int j in _beside[piece[k]].Keys)
                        if (left.Remove(j)) piece.Add(j);
                Surfaces.Add(s);
                int id = Surfaces.Count - 1;
                foreach (int i in piece) _final[i] = id;
                _made[id] = piece;
            }
        }

        private void FindBalls()
        {
            var flat = new HashSet<int>();   // [kure-step] of a ball nothing parts: not found again from each of its flats
            for (int seed = 0; seed < _faces.Count; seed++)
            {
                if (_final[seed] >= 0 || flat.Contains(seed)) continue;
                var ring = Smooth(seed).ToList();
                if (ring.Count < 3) continue;
                var corners = new HashSet<int>(new[] { seed }.Concat(ring).SelectMany(i => _faces[i]).SelectMany(f => _m.Faces[f]));
                // triangles have few corners: the next ones round them too
                if (corners.Count < 8)
                    foreach (int i in ring.SelectMany(Smooth).SelectMany(Smooth).Distinct().ToList()) corners.UnionWith(_faces[i].SelectMany(f => _m.Faces[f]));
                if (corners.Count < 8 || Ball(corners.Select(v => _m.Vertices[v]).ToList()) is not { } s) continue;
                s.Outward = _normal[seed].Dot(_m.FaceCenter(_faces[seed][0]) - s.At) > 0;
                double tol = 20 * _tol, widest = new[] { seed }.Concat(ring).Max(i => Width(i));
                s.Sagitta = s.Radius - Math.Sqrt(Math.Max(0, s.Radius * s.Radius - widest * widest / 4));
                var list = new List<int> { seed };
                var seen = new HashSet<int> { seed };
                for (int k = 0; k < list.Count; k++)
                    foreach (int j in Smooth(list[k]))
                    {
                        if (seen.Contains(j)) continue;
                        bool on = _faces[j].SelectMany(f => _m.Faces[f]).Distinct().All(v => s.Off(_m.Vertices[v]) is var off && off < tol && off > -s.Sagitta * 1.05 - tol);
                        // its normal along the ball's own, so a flat that only touches the ball is not of it
                        var out1 = (_m.FaceCenter(_faces[j][0]) - s.At).Normalized() * (s.Outward ? 1 : -1);
                        if (!on || out1.Dot(_normal[j]) < Math.Cos(WidestTurn)) continue;
                        seen.Add(j);
                        list.Add(j);
                    }

                if (list.Count < 12) continue;
                // the whole ball: two halves
                bool whole = list.All(i => _beside[i].Keys.All(seen.Contains));
                if (!whole)
                {
                    Put(list, s);
                    continue;
                }

                // parted along a circle its flats have their edges on, a great one or the nearest to it; without one it stays flat
                if (Halves(list, s.At) is not var (n, at))
                {
                    flat.UnionWith(list);
                    continue;
                }

                Put(list.Where(i => (_m.FaceCenter(_faces[i][0]) - s.At).Dot(n) >= at).ToList(), s);
                Put(list.Where(i => (_m.FaceCenter(_faces[i][0]) - s.At).Dot(n) < at).ToList(), s);
            }

            // [kure-artik] a few flats cut off from the rest of a ball say little by themselves, but lie on the one that was found
            foreach (var s in _made.OrderBy(k => k.Key).Select(k => Surfaces[k.Key]).Where(s => s.Kind == StepSurfaceKind.Sphere).ToList())
            {
                double tol = 20 * _tol;
                var mine = new List<int>();
                for (int i = 0; i < _faces.Count; i++)
                {
                    if (_final[i] >= 0) continue;
                    var out1 = (_m.FaceCenter(_faces[i][0]) - s.At).Normalized() * (s.Outward ? 1 : -1);
                    if (out1.Dot(_normal[i]) < Math.Cos(WidestTurn) || s.Radius - Math.Abs(_d[i] - _normal[i].Dot(s.At)) is var deep && (deep < -tol || deep > s.Sagitta * 1.05 + tol)) continue;
                    if (_faces[i].SelectMany(f => _m.Faces[f]).All(v => s.Off(_m.Vertices[v]) is var off && off < tol && off > -s.Sagitta * 1.05 - tol)) mine.Add(i);
                }

                if (mine.Count > 0) Put(mine, s);
            }
        }

        /// <summary>
        /// A plane that cuts none of a ball's flats, by its normal and how far from the middle it lies: through the middle when there
        /// is one, else the nearest to it that a ring of edges lies in (a ball of odd divisions both ways has no great circle of them).
        /// </summary>
        private (Vec3 Normal, double At)? Halves(List<int> flats, Vec3 middle)
        {
            var corners = flats.Select(k => _faces[k].SelectMany(f => _m.Faces[f]).Distinct().Select(v => _m.Vertices[v] - middle).ToArray()).ToList();
            bool Parts(Vec3 n, double at)
            {
                bool above = false, below = false;   // a flat's own plane cuts none either, all the others behind it
                foreach (var c in corners)
                {
                    double low = double.PositiveInfinity, high = double.NegativeInfinity;
                    foreach (var x in c)
                    {
                        double off = x.Dot(n) - at;
                        low = Math.Min(low, off);
                        high = Math.Max(high, off);
                    }

                    if (low <= -20 * _tol && high >= 20 * _tol) return false;
                    above |= high >= 20 * _tol;
                    below |= low <= -20 * _tol;
                }

                return above && below;
            }

            var edges = flats.Take(40).SelectMany(i => _beside[i].Values).Select(e => (A: _m.Vertices[e[0].A] - middle, B: _m.Vertices[e[0].B] - middle)).ToList();
            foreach (var (a, b) in edges)
            {
                var n = a.Cross(b);
                if (n.LengthSquared < 1e-18) continue;
                n = n.Normalized();
                if (Parts(n, 0)) return (n, 0);
            }

            // two edges that meet lie in one ring's plane; the rings beside it lie across the same way
            foreach (var (a, b) in edges)
                foreach (var (c, d) in edges)
                {
                    var on = (c - b).LengthSquared < 1e-18 ? d : (d - b).LengthSquared < 1e-18 ? c : a;
                    var n = (b - a).Cross(on - b);
                    if (n.LengthSquared < 1e-12 * (b - a).LengthSquared * (on - b).LengthSquared || n.LengthSquared < 1e-18) continue;
                    n = n.Normalized();
                    if (!Parts(n, b.Dot(n))) continue;
                    double last = double.NaN;
                    foreach (double at in corners.SelectMany(x => x).Select(x => x.Dot(n)).OrderBy(Math.Abs))
                    {
                        if (Math.Abs(at - last) < 20 * _tol) continue;   // the same ring's next corner
                        last = at;
                        if (Parts(n, at)) return (n, at);
                    }

                    return (n, b.Dot(n));
                }

            return null;
        }

        private double Width(int flat)
        {
            var pts = _faces[flat].SelectMany(f => _m.Faces[f]).Distinct().Select(v => _m.Vertices[v]).ToList();
            double w = 0;
            for (int i = 0; i < pts.Count; i++)
                for (int j = i + 1; j < pts.Count; j++) w = Math.Max(w, (pts[i] - pts[j]).Length);
            return w;
        }

        /// <summary>The ball through the points, when there is one within the tolerance.</summary>
        private StepSurface? Ball(List<Vec3> pts)
        {
            // |x − p|² = r²: linear in p and r² − p²
            var mid = pts.Aggregate(Vec3.Zero, (a, b) => a + b) * (1.0 / pts.Count);
            var ata = new double[4, 5];
            foreach (var x in pts)
            {
                var q = x - mid;
                var row = new[] { 2 * q.X, 2 * q.Y, 2 * q.Z, 1, q.LengthSquared };
                for (int i = 0; i < 4; i++)
                    for (int j = 0; j < 5; j++) ata[i, j] += row[i] * row[j];
            }

            for (int c = 0; c < 4; c++)
            {
                int best = c;
                for (int r = c + 1; r < 4; r++)
                    if (Math.Abs(ata[r, c]) > Math.Abs(ata[best, c])) best = r;
                if (Math.Abs(ata[best, c]) < 1e-12) return null;
                for (int j = 0; j < 5; j++) (ata[c, j], ata[best, j]) = (ata[best, j], ata[c, j]);
                for (int r = 0; r < 4; r++)
                {
                    if (r == c) continue;
                    double k = ata[r, c] / ata[c, c];
                    for (int j = c; j < 5; j++) ata[r, j] -= k * ata[c, j];
                }
            }

            var p = new Vec3(ata[0, 4] / ata[0, 0], ata[1, 4] / ata[1, 1], ata[2, 4] / ata[2, 2]);
            double r2 = ata[3, 4] / ata[3, 3] + p.LengthSquared;
            if (r2 <= 1e-8 || r2 > 1e8) return null;
            var s = new StepSurface { Kind = StepSurfaceKind.Sphere, Axis = Vec3.UnitZ, At = mid + p, Radius = Math.Sqrt(r2) };
            return pts.All(x => Math.Abs(s.Off(x)) < 10 * _tol) ? s : null;
        }
    }
}
