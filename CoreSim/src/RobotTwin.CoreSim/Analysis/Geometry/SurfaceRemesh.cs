using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Geometry
{
    /// <summary>
    /// [tabaka-ag] A surface of triangles made again of triangles of about one size, shorter across a fillet than along it, on the surface it
    /// was: long edges split, short ones collapsed, edges flipped towards six at a corner, corners moved to the middle of their neighbours
    /// along the surface and back onto it (Botsch and Kobbelt's way). Its edges and its sharp folds are lines its corners stay on: an open rim
    /// keeps its curve, a box its edges.
    /// A model brought in has the triangles its program left, long slivers along a fillet and two for a face; a mesh grown from them has their shapes.
    /// </summary>
    internal sealed class SurfaceRemesh
    {
        /// <summary>A fold sharper than this (the angle between the faces' normals) is kept as a line.</summary>
        private const double SharpFold = 35 * Math.PI / 180;

        private readonly List<Vec3> _p = new List<Vec3>();
        private readonly List<int> _kind = new List<int>();   // 0 free, 1 on a line, 2 a corner that stays
        private readonly List<int[]?> _t = new List<int[]?>();
        private readonly List<List<int>> _vt = new List<List<int>>();
        private readonly HashSet<long> _lines = new HashSet<long>(Mechanics.PairKeys.Packed);   // [cift-ozet]
        private readonly List<(Vec3 A, Vec3 B)> _lineSegments = new List<(Vec3, Vec3)>();
        private readonly MeshBvh _surface;
        private readonly double _length, _shortest, _turn;

        /// <summary>
        /// [kabuk-boy] A curved wall of thickness t and radius R bends over some √(R t) (its bending's own length: a cylinder's edge load dies
        /// away within it, a dome's first modes are a few of it long); an edge there is no longer than this share of it. A 1.5 mm hemisphere of
        /// 60 mm radius on 9 mm triangles rang 8 % high; on 4.5 mm, within half a per cent of what finer ones give.
        /// </summary>
        public const double ShellShare = 0.5;

        /// <summary>[tabaka-ag] How far the surface may turn along one edge unless asked otherwise: on a round face the edges are shorter, as many as keep each to this.</summary>
        public const double MostTurn = 12 * Math.PI / 180;

        // the length each corner of the surface as it was asks for (by how fast it turns there), on a grid of cells of the longest length
        private readonly Dictionary<(int, int, int), List<(Vec3 At, double Length)>> _sizes = new Dictionary<(int, int, int), List<(Vec3, double)>>();

        /// <summary>
        /// The surface given by <paramref name="points"/> and <paramref name="triangles"/> (welded, all one way round), to triangles of edges about
        /// <paramref name="length"/>, shorter where it turns (<paramref name="turn"/> an edge, <see cref="MostTurn"/> if not given), never
        /// under <paramref name="shortest"/>.
        /// </summary>
        public SurfaceRemesh(IReadOnlyList<Vec3> points, IReadOnlyList<int[]> triangles, double length, double shortest, double turn = MostTurn, double wall = 0)
        {
            _length = length;
            _shortest = shortest;
            _turn = turn;
            var model = new MeshModel();
            model.Vertices.AddRange(points);
            foreach (var t in triangles) model.AddTriangle(t[0], t[1], t[2]);
            _surface = new MeshBvh(model);
            for (int i = 0; i < points.Count; i++)
            {
                _p.Add(points[i]);
                _kind.Add(0);
                _vt.Add(new List<int>());
            }

            foreach (var t in triangles) AddTriangle(t[0], t[1], t[2]);

            // lines: the open edges and the sharp folds; corners: where three or more lines meet, or one ends, or turns sharply
            var faces = new Dictionary<long, List<int>>(Mechanics.PairKeys.Packed);
            for (int i = 0; i < _t.Count; i++)
                for (int k = 0; k < 3; k++)
                {
                    long key = Key(_t[i]![k], _t[i]![(k + 1) % 3]);
                    if (!faces.TryGetValue(key, out var l)) faces[key] = l = new List<int>();
                    l.Add(i);
                }

            foreach (var kv in faces)
            {
                // a face of no size looks no way: its edges are no fold (a rounded box's corners have such)
                double tiny = 1e-6 * length * length;
                bool line = kv.Value.Count != 2 || Area(kv.Value[0]) > tiny && Area(kv.Value[1]) > tiny && Normal(kv.Value[0]).Dot(Normal(kv.Value[1])) < Math.Cos(SharpFold);
                if (!line) continue;
                _lines.Add(kv.Key);
                int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xffffffff);
                _lineSegments.Add((_p[a], _p[b]));
            }

            var along = new List<int>[_p.Count];
            foreach (long key in _lines)
            {
                int a = (int)(key >> 32), b = (int)(key & 0xffffffff);
                (along[a] ??= new List<int>()).Add(b);
                (along[b] ??= new List<int>()).Add(a);
            }

            // how fast the surface turns at each corner: over each edge, the angle between its two faces over the way between their middles
            // across it (a fillet's long slivers have their middles far apart along it); a face of no size has no way it looks (a rounded box's
            // corners have some), and a sharp fold is a line, not a turn
            var radius = new double[_p.Count];
            for (int v = 0; v < radius.Length; v++) radius[v] = double.MaxValue;
            foreach (var kv in faces)
            {
                if (kv.Value.Count != 2 || _lines.Contains(kv.Key)) continue;
                int f = kv.Value[0], g = kv.Value[1];
                double fa = Area(f), ga = Area(g);
                if (!(fa > 1e-6 * length * length) || !(ga > 1e-6 * length * length)) continue;
                double angle = Math.Acos(Math.Max(-1, Math.Min(1, Normal(f).Dot(Normal(g)))));
                if (angle < 1e-4) continue;
                int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xffffffff);
                var edge = _p[b] - _p[a];
                double span = edge.Length;
                if (!(span > 0)) continue;
                edge /= span;
                var apart = Middle(f) - Middle(g);
                double r = (apart - edge * apart.Dot(edge)).Length / angle;
                radius[a] = Math.Min(radius[a], r);
                radius[b] = Math.Min(radius[b], r);
            }

            for (int v = 0; v < _p.Count; v++)
                AddSize(_p[v], radius[v] < double.MaxValue ? Math.Max(shortest, Math.Min(length, Math.Min(_turn * radius[v], wall > 0 ? ShellShare * Math.Sqrt(radius[v] * wall) : double.MaxValue))) : length);

            for (int v = 0; v < _p.Count; v++)
            {
                if (along[v] == null) continue;
                _kind[v] = 1;
                if (along[v].Count != 2) _kind[v] = 2;
                else
                {
                    var u = (_p[along[v][0]] - _p[v]).Normalized();
                    var w = (_p[along[v][1]] - _p[v]).Normalized();
                    if (u.Dot(w) > Math.Cos(150 * Math.PI / 180)) _kind[v] = 2;   // the line turns by more than 30°
                }
            }
        }

        public IReadOnlyList<Vec3> Points => _p;

        private (int, int, int) Cell(Vec3 p) => ((int)Math.Floor(p.X / _length), (int)Math.Floor(p.Y / _length), (int)Math.Floor(p.Z / _length));

        private void AddSize(Vec3 at, double wanted)
        {
            if (!(wanted < _length)) return;   // the length asked everywhere already
            var cell = Cell(at);
            if (!_sizes.TryGetValue(cell, out var l)) _sizes[cell] = l = new List<(Vec3, double)>();
            l.Add((at, wanted));
        }

        /// <summary>The length wanted at <paramref name="p"/>: the least any corner near it asks for, growing by half the way from it.</summary>
        private double SizeAt(Vec3 p)
        {
            var (i, j, k) = Cell(p);
            double best = _length;
            for (int a = i - 1; a <= i + 1; a++)
                for (int b = j - 1; b <= j + 1; b++)
                    for (int c = k - 1; c <= k + 1; c++)
                    {
                        if (!_sizes.TryGetValue((a, b, c), out var l)) continue;
                        foreach (var (at, wanted) in l) best = Math.Min(best, wanted + 0.5 * (at - p).Length);
                    }

            return best;
        }

        /// <summary>
        /// The length wanted along an edge: at its ends and its middle (an edge from flat to flat across a round face asks the round face's).
        /// One along a fold has a face either side, and either may be the one found under it: how far the surface turns there says nothing.
        /// </summary>
        private double SizeOf(int a, int b) => LengthFor(_p[a], _p[b], _lines.Contains(Key(a, b)) && Shared(a, b).Count == 2);

        /// <summary>
        /// The length wanted for an edge from <paramref name="p"/> to <paramref name="q"/>: the length asked near its ends and middle, and no
        /// longer than turns the surface as far as allowed along it. A fillet's edges along it may be long, across it short: a long fillet
        /// is not made of small triangles all over, and an edge across one is never let span it.
        /// </summary>
        private double LengthFor(Vec3 p, Vec3 q, bool fold = false)
        {
            var mid = (p + q) * 0.5;
            double wanted = Math.Min(SizeAt(mid), Math.Min(SizeAt(p), SizeAt(q)));
            if (fold) return Math.Max(wanted, _shortest);
            double turn = Turn(p, q), span = (q - p).Length;
            if (turn > 1e-9) wanted = Math.Min(wanted, span * _turn / turn);
            return Math.Max(wanted, _shortest);
        }

        /// <summary>How far the surface turns from near <paramref name="p"/> to near <paramref name="q"/>, by its faces' normals there and halfway.</summary>
        private double Turn(Vec3 p, Vec3 q)
        {
            var d = q - p;
            if (!_surface.ClosestPoint(p + d * 0.1, 4 * _length, out _, out var np, out _)
                || !_surface.ClosestPoint(p + d * 0.5, 4 * _length, out _, out var nm, out _)
                || !_surface.ClosestPoint(p + d * 0.9, 4 * _length, out _, out var nq, out _)) return 0;
            return Math.Acos(Math.Max(-1, Math.Min(1, np.Dot(nm)))) + Math.Acos(Math.Max(-1, Math.Min(1, nm.Dot(nq))));
        }

        /// <summary>The live triangles, and the points they use renumbered from zero.</summary>
        public (List<Vec3> Points, List<int[]> Triangles) Result()
        {
            var at = new int[_p.Count];
            for (int i = 0; i < at.Length; i++) at[i] = -1;
            var points = new List<Vec3>();
            var triangles = new List<int[]>();
            foreach (var t in _t)
            {
                if (t == null) continue;
                var n = new int[3];
                for (int k = 0; k < 3; k++)
                {
                    if (at[t[k]] < 0)
                    {
                        at[t[k]] = points.Count;
                        points.Add(_p[t[k]]);
                    }

                    n[k] = at[t[k]];
                }

                triangles.Add(n);
            }

            return (points, triangles);
        }

        /// <summary>Remakes the surface: <paramref name="passes"/> rounds of splitting, collapsing, flipping and relaxing.</summary>
        public void Run(int passes = 10)
        {
            for (int pass = 0; pass < passes; pass++)
            {
                SplitLong();
                CollapseShort();
                Flip();
                Relax();
            }

            // what is left of slivers: a cap's long edge split, a needle's short one collapsed, and flipped again
            for (int pass = 0; pass < 3 && Slivers(); pass++)
            {
                Flip();
                Relax();
            }

            // every free corner on the surface at the end, those a fold kept from moving too, where none of its triangles folds back for it
            for (int v = 0; v < _p.Count; v++)
                if (_kind[v] == 0 && _vt[v].Count > 0 && _surface.ClosestPoint(_p[v], 4 * _length, out var c, out _, out _)) MoveIfSound(v, c);
        }

        /// <summary>The corners of the triangles with an angle under 10°: a cap (an angle over 150°) has its long edge split, a needle its short edge collapsed; whether any was.</summary>
        private bool Slivers()
        {
            // the triangles there were at the start only: a split's halves and a collapse's leftovers wait for the next round, or the two
            // undo each other's work for ever
            bool any = false;
            for (int t = 0, count = _t.Count; t < count; t++)
            {
                if (_t[t] == null) continue;
                var x = _t[t]!;
                double least = double.MaxValue, most = 0;
                int shortK = 0, longK = 0;
                for (int k = 0; k < 3; k++)
                {
                    double angle = Angle(x[k], x[(k + 1) % 3], x[(k + 2) % 3]);
                    if (angle < least) (least, shortK) = (angle, k);   // the edge across from the least angle is the shortest
                    if (angle > most) (most, longK) = (angle, k);
                }

                if (least * 180 / Math.PI >= 10) continue;
                if (most * 180 / Math.PI > 150)
                {
                    int a = x[(longK + 1) % 3], b = x[(longK + 2) % 3];
                    if (_lines.Contains(Key(a, b))) continue;
                    var at = Shared(a, b);
                    var mid = (_p[a] + _p[b]) * 0.5;
                    if (_surface.ClosestPoint(mid, 4 * _length, out var on, out _, out _)) mid = on;
                    SplitAt(a, b, at, mid);
                    any = true;
                }
                else
                {
                    int a = x[(shortK + 1) % 3], b = x[(shortK + 2) % 3];
                    if (Collapse(a, b, 4.0 / 3 * _length) || Collapse(b, a, 4.0 / 3 * _length)) any = true;
                }
            }

            return any;
        }

        private void MoveIfSound(int v, Vec3 to)
        {
            var old = _p[v];
            _p[v] = to;
            foreach (int t in _vt[v])
            {
                var x = _t[t]!;
                if (!Sound(_p[x[0]], _p[x[1]], _p[x[2]]))
                {
                    _p[v] = old;
                    return;
                }
            }
        }

        /// <summary>The most a triangle may look away from the surface under it (cosine of the angle between their normals).</summary>
        private const double MostAskew = 0.5;

        /// <summary>
        /// Whether a triangle with these corners looks the way the surface under its middle does: each step is judged against the surface,
        /// not against the triangle before it (small turns, each allowed, add up to a triangle turned inside out).
        /// </summary>
        private bool Sound(Vec3 a, Vec3 b, Vec3 c)
        {
            var n = (b - a).Cross(c - a);
            double l = n.Length;
            if (!(l > 1e-12 * _length * _length)) return false;
            if (!_surface.ClosestPoint((a + b + c) / 3, 4 * _length, out _, out var under, out _)) return true;
            return n.Dot(under) > MostAskew * l;
        }

        private static long Key(int a, int b) => a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a;

        private int AddTriangle(int a, int b, int c)
        {
            int i = _t.Count;
            _t.Add(new[] { a, b, c });
            _vt[a].Add(i);
            _vt[b].Add(i);
            _vt[c].Add(i);
            return i;
        }

        private int AddPoint(Vec3 p, int kind)
        {
            _p.Add(p);
            _kind.Add(kind);
            _vt.Add(new List<int>());
            return _p.Count - 1;
        }

        private double Area(int t)
        {
            var x = _t[t]!;
            return (_p[x[1]] - _p[x[0]]).Cross(_p[x[2]] - _p[x[0]]).Length / 2;
        }

        private Vec3 Middle(int t)
        {
            var x = _t[t]!;
            return (_p[x[0]] + _p[x[1]] + _p[x[2]]) / 3;
        }

        private Vec3 Normal(int t)
        {
            var x = _t[t]!;
            var n = (_p[x[1]] - _p[x[0]]).Cross(_p[x[2]] - _p[x[0]]);
            double l = n.Length;
            return l > 0 ? n / l : Vec3.Zero;
        }

        private List<int> Shared(int a, int b)
        {
            var s = new List<int>(2);
            foreach (int t in _vt[a])
            {
                var x = _t[t]!;
                if (x[0] == b || x[1] == b || x[2] == b) s.Add(t);
            }

            return s;
        }

        /// <summary>The corner of <paramref name="t"/> that is neither <paramref name="a"/> nor <paramref name="b"/>.</summary>
        private int Third(int t, int a, int b)
        {
            var x = _t[t]!;
            for (int k = 0; k < 3; k++)
                if (x[k] != a && x[k] != b) return x[k];
            return -1;
        }

        private HashSet<int> Neighbours(int v)
        {
            var n = new HashSet<int>();
            foreach (int t in _vt[v])
                foreach (int u in _t[t]!)
                    if (u != v) n.Add(u);
            return n;
        }

        private void SplitLong()
        {
            var queue = new List<long>();
            for (int t = 0; t < _t.Count; t++)
            {
                if (_t[t] == null) continue;
                for (int k = 0; k < 3; k++)
                {
                    int a = _t[t]![k], b = _t[t]![(k + 1) % 3];
                    if (a < b && (_p[a] - _p[b]).Length > 4.0 / 3 * SizeOf(a, b)) queue.Add(Key(a, b));
                    else if (a > b && Shared(a, b).Count == 1 && (_p[a] - _p[b]).Length > 4.0 / 3 * SizeOf(a, b)) queue.Add(Key(a, b));   // an open edge has one triangle
                }
            }

            foreach (long key in queue)
            {
                int a = (int)(key >> 32), b = (int)(key & 0xffffffff);
                var at = Shared(a, b);
                if (at.Count == 0 || (_p[a] - _p[b]).Length <= 4.0 / 3 * SizeOf(a, b)) continue;
                // the middle of a chord is inside a round face: a free one onto the surface, one on a line onto the line
                var mid = (_p[a] + _p[b]) * 0.5;
                if (_lines.Contains(key)) mid = OntoLines(mid);
                else if (_surface.ClosestPoint(mid, 4 * _length, out var on, out _, out _)) mid = on;
                SplitAt(a, b, at, mid);
            }
        }

        /// <summary>Splits the edge <paramref name="a"/>–<paramref name="b"/> of the triangles <paramref name="at"/> at <paramref name="m"/>.</summary>
        private void SplitAt(int a, int b, List<int> at, Vec3 mid)
        {
            // a middle put onto a round face may lie past a triangle's third corner and turn its half inside out; the chord's own middle
            // never does, and the relaxing puts it on the surface later where that is sound
            foreach (int t in at)
            {
                var x = _t[t]!;
                int i = Array.IndexOf(x, a), j = Array.IndexOf(x, b);
                (int u, int v) = (i + 1) % 3 == j ? (a, b) : (b, a);
                int w = Third(t, a, b);
                if (!Sound(_p[u], mid, _p[w]) || !Sound(mid, _p[v], _p[w]))
                {
                    mid = (_p[a] + _p[b]) * 0.5;
                    break;
                }
            }

            bool line = _lines.Remove(Key(a, b));
            int m = AddPoint(mid, line ? 1 : 0);
            if (line)
            {
                _lines.Add(Key(a, m));
                _lines.Add(Key(m, b));
            }

            foreach (int t in at)
            {
                var x = _t[t]!;
                int i = Array.IndexOf(x, a), j = Array.IndexOf(x, b);
                // u → v the way round the triangle goes
                (int u, int v) = (i + 1) % 3 == j ? (a, b) : (b, a);
                int w = Third(t, a, b);
                _t[t] = new[] { u, m, w };
                _vt[v].Remove(t);
                _vt[m].Add(t);
                AddTriangle(m, v, w);
            }
        }

        private void CollapseShort()
        {
            for (int t = 0; t < _t.Count; t++)
            {
                if (_t[t] == null) continue;
                for (int k = 0; k < 3 && _t[t] != null; k++)
                {
                    int a = _t[t]![k], b = _t[t]![(k + 1) % 3];
                    double size = SizeOf(a, b);
                    if ((_p[a] - _p[b]).Length >= 0.8 * size) continue;
                    if (!Collapse(a, b, 4.0 / 3 * size)) Collapse(b, a, 4.0 / 3 * size);
                }
            }
        }

        /// <summary>Takes <paramref name="gone"/> into <paramref name="kept"/> where that leaves the surface sound; whether it did.</summary>
        private bool Collapse(int gone, int kept, double longest)
        {
            bool line = _lines.Contains(Key(gone, kept));
            // a corner goes only into another along a line shorter than the least length (a notch finer than the wall is not meshed)
            if (_kind[gone] == 2 && !(line && _kind[kept] >= 1 && (_p[gone] - _p[kept]).Length < 0.5 * _shortest)) return false;
            if (_kind[gone] == 1 && !line) return false;   // a point on a line goes only along it, to another on it
            var to = _kind[gone] == 0 && _kind[kept] == 0 ? (_p[gone] + _p[kept]) * 0.5 : _p[kept];
            if (_kind[gone] == 0 && _kind[kept] == 0 && _surface.ClosestPoint(to, 4 * _length, out var onto, out _, out _)) to = onto;   // the middle of a chord is inside a round face

            var shared = Shared(gone, kept);
            var common = Neighbours(gone);
            common.IntersectWith(Neighbours(kept));
            if (common.Count != shared.Count) return false;   // the two would be joined twice over: no longer a surface
            // the triangles of both: where the two meet halfway, the kept one moves too
            var moving = new List<int>(_vt[gone]);
            if (!to.Equals(_p[kept])) moving.AddRange(_vt[kept]);
            foreach (int t in moving)
            {
                if (shared.Contains(t)) continue;
                var x = _t[t]!;
                var q = new Vec3[3];
                for (int k = 0; k < 3; k++) q[k] = x[k] == gone ? to : x[k] == kept ? to : _p[x[k]];
                if (!Sound(q[0], q[1], q[2])) return false;
                foreach (int u in x)
                    if (u != gone && u != kept && (_p[u] - to).Length > Math.Min(longest, 4.0 / 3 * LengthFor(_p[u], to))) return false;
            }

            foreach (int t in shared)
            {
                foreach (int u in _t[t]!) _vt[u].Remove(t);
                _t[t] = null;
            }

            foreach (int t in _vt[gone])
            {
                var x = _t[t]!;
                for (int k = 0; k < 3; k++)
                    if (x[k] == gone) x[k] = kept;
                _vt[kept].Add(t);
            }

            foreach (int u in new List<int>(Neighbours(kept)))
            {
                long was = Key(gone, u);
                if (_lines.Remove(was)) _lines.Add(Key(kept, u));
            }

            _lines.Remove(Key(gone, kept));
            _vt[gone].Clear();
            _p[kept] = to;
            return true;
        }

        private int Valence(int v) => Neighbours(v).Count;

        /// <summary>The angle at <paramref name="v"/> between its edges to <paramref name="a"/> and <paramref name="b"/>.</summary>
        private double Angle(int v, int a, int b)
        {
            var e1 = (_p[a] - _p[v]).Normalized();
            var e2 = (_p[b] - _p[v]).Normalized();
            return Math.Acos(Math.Max(-1, Math.Min(1, e1.Dot(e2))));
        }

        private int Wanted(int v) => _kind[v] == 0 ? 6 : 4;

        private void Flip()
        {
            for (int t = 0; t < _t.Count; t++)
            {
                if (_t[t] == null) continue;
                for (int k = 0; k < 3 && _t[t] != null; k++)
                {
                    int a = _t[t]![k], b = _t[t]![(k + 1) % 3];
                    if (_lines.Contains(Key(a, b))) continue;
                    var at = Shared(a, b);
                    if (at.Count != 2) continue;
                    int t1 = Array.IndexOf(_t[at[0]]!, a) is int i && _t[at[0]]![(i + 1) % 3] == b ? at[0] : at[1], t2 = t1 == at[0] ? at[1] : at[0];
                    int c = Third(t1, a, b), d = Third(t2, a, b);
                    if (c == d || Shared(c, d).Count > 0) continue;
                    int before = Math.Abs(Valence(a) - Wanted(a)) + Math.Abs(Valence(b) - Wanted(b)) + Math.Abs(Valence(c) - Wanted(c)) + Math.Abs(Valence(d) - Wanted(d));
                    int after = Math.Abs(Valence(a) - 1 - Wanted(a)) + Math.Abs(Valence(b) - 1 - Wanted(b)) + Math.Abs(Valence(c) + 1 - Wanted(c)) + Math.Abs(Valence(d) + 1 - Wanted(d));
                    // towards six round each corner, or away from a sliver: the two angles across the edge more than a half turn together (Delaunay's)
                    double across = Angle(c, a, b) + Angle(d, a, b);
                    if (after >= before && across <= Math.PI + 0.1) continue;
                    var n1 = Normal(t1);
                    var n2 = Normal(t2);
                    if (n1.Dot(n2) < Math.Cos(20 * Math.PI / 180)) continue;   // a fold: flipping would change the shape
                    if (!Sound(_p[c], _p[a], _p[d]) || !Sound(_p[d], _p[b], _p[c])) continue;
                    _t[t1] = new[] { c, a, d };
                    _t[t2] = new[] { d, b, c };
                    _vt[a].Remove(t2);
                    _vt[b].Remove(t1);
                    _vt[c].Add(t2);
                    _vt[d].Add(t1);
                }
            }
        }

        private void Relax()
        {
            var moved = new Vec3[_p.Count];
            for (int v = 0; v < _p.Count; v++)
            {
                moved[v] = _p[v];
                if (_vt[v].Count == 0 || _kind[v] == 2) continue;
                if (_kind[v] == 1)
                {
                    // along its line, to the middle of the two points on it either side, then onto the line as it was
                    var on = new List<int>();
                    foreach (int u in Neighbours(v))
                        if (_lines.Contains(Key(v, u))) on.Add(u);
                    if (on.Count == 2) moved[v] = OntoLines((_p[v] + (_p[on[0]] + _p[on[1]]) * 0.5) * 0.5);
                    continue;
                }

                // to the area-weighted middle of its triangles, within the surface's plane there, then onto the surface
                Vec3 sum = Vec3.Zero, normal = Vec3.Zero;
                double area = 0;
                foreach (int t in _vt[v])
                {
                    var x = _t[t]!;
                    var n = (_p[x[1]] - _p[x[0]]).Cross(_p[x[2]] - _p[x[0]]);
                    double a = n.Length / 2;
                    sum += (_p[x[0]] + _p[x[1]] + _p[x[2]]) / 3 * a;
                    area += a;
                    normal += n;
                }

                if (!(area > 0) || normal.Length < 1e-30) continue;
                normal = normal.Normalized();
                var d = sum / area - _p[v];
                var p = _p[v] + (d - normal * d.Dot(normal)) * 0.5;
                if (_surface.ClosestPoint(p, 4 * _length, out var c, out _, out _)) p = c;
                moved[v] = p;
            }

            for (int v = 0; v < _p.Count; v++)
            {
                if (moved[v].Equals(_p[v])) continue;
                var old = _p[v];
                _p[v] = moved[v];
                // a move that would turn one of its triangles away from the surface is not made
                foreach (int t in _vt[v])
                {
                    var x = _t[t]!;
                    if (!Sound(_p[x[0]], _p[x[1]], _p[x[2]]))
                    {
                        _p[v] = old;
                        break;
                    }
                }
            }
        }

        private Vec3 OntoLines(Vec3 p)
        {
            Vec3 best = p;
            double near = double.MaxValue;
            foreach (var (a, b) in _lineSegments)
            {
                var ab = b - a;
                double l = ab.LengthSquared, s = l > 0 ? Math.Max(0, Math.Min(1, (p - a).Dot(ab) / l)) : 0;
                var q = a + ab * s;
                double d = (q - p).LengthSquared;
                if (d < near)
                {
                    near = d;
                    best = q;
                }
            }

            return best;
        }
    }
}
