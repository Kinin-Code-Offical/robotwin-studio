using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [belge-goruntu-kalan] A surface's lines as an orthographic view draws them, the hidden ones apart: its creases (the
    /// faces either side meeting at more than the crease angle), its open borders and its outline (a front face beside a
    /// back one, as seen); each line cut where it goes behind the surface, found by a ray from its points toward the eye.
    /// Hidden lines that lie on a visible one are left out, as a drawing leaves them. The view's plane: u to the right,
    /// v up, both in metres.
    /// </summary>
    public static class HiddenLines
    {
        public enum LineKind
        {
            Crease,
            Border,
            Outline
        }

        public readonly struct Segment
        {
            public Segment(double u1, double v1, double u2, double v2, bool visible, LineKind kind)
            {
                U1 = u1;
                V1 = v1;
                U2 = u2;
                V2 = v2;
                Visible = visible;
                Kind = kind;
            }

            public double U1 { get; }
            public double V1 { get; }
            public double U2 { get; }
            public double V2 { get; }
            public bool Visible { get; }
            public LineKind Kind { get; }
            public double Length => Math.Sqrt((U2 - U1) * (U2 - U1) + (V2 - V1) * (V2 - V1));
        }

        /// <summary>The view's axes on the screen: right and up, for an eye looking along <paramref name="view"/>.</summary>
        public static (Vec3 Right, Vec3 Up) Axes(Vec3 view, Vec3 up)
        {
            var f = view.Normalized();
            var r = f.Cross(up);
            if (r.Length < 1e-9) r = f.Cross(Math.Abs(f.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitY);
            r = r.Normalized();
            return (r, r.Cross(f).Normalized());
        }

        /// <summary>
        /// The lines of <paramref name="mesh"/> seen along <paramref name="view"/> (an eye far away, <paramref name="up"/> up
        /// on the screen); <paramref name="hidden"/> false leaves the hidden parts out. With <paramref name="every"/> also the lines
        /// that lie on others, whole.
        /// </summary>
        public static List<Segment> Project(MeshModel mesh, Vec3 view, Vec3 up, double creaseDegrees = 30, bool hidden = true, bool every = false)
        {
            var result = new List<Segment>();
            if (mesh.TriangleCount == 0) return result;
            var bounds = mesh.Bounds;
            double size = (bounds.Max - bounds.Min).Length;
            if (!(size > 0)) return result;

            // one vertex for each place: meshes split their corners for their normals
            double weld = size * 1e-7;
            var index = new Dictionary<(long, long, long), int>();
            var verts = new List<Vec3>();
            var map = new int[mesh.Vertices.Count];
            for (int i = 0; i < mesh.Vertices.Count; i++)
            {
                var v = mesh.Vertices[i];
                var key = ((long)Math.Round(v.X / weld), (long)Math.Round(v.Y / weld), (long)Math.Round(v.Z / weld));
                if (!index.TryGetValue(key, out int k))
                {
                    index[key] = k = verts.Count;
                    verts.Add(v);
                }

                map[i] = k;
            }

            var welded = new MeshModel();
            foreach (var v in verts) welded.Vertices.Add(v);
            var normals = new List<Vec3>();
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                int a = map[mesh.Indices[3 * t]], b = map[mesh.Indices[3 * t + 1]], c = map[mesh.Indices[3 * t + 2]];
                if (a == b || b == c || a == c) continue;
                var n = (verts[b] - verts[a]).Cross(verts[c] - verts[a]);
                if (n.Length < size * size * 1e-14) continue;
                welded.Indices.Add(a);
                welded.Indices.Add(b);
                welded.Indices.Add(c);
                normals.Add(n.Normalized());
            }

            if (normals.Count == 0) return result;
            var edges = new Dictionary<long, (int A, int B, int Count)>();
            long n2 = verts.Count;
            for (int t = 0; t < normals.Count; t++)
            {
                for (int e = 0; e < 3; e++)
                {
                    int p = welded.Indices[3 * t + e], q = welded.Indices[3 * t + (e + 1) % 3];
                    long key = Math.Min(p, q) * n2 + Math.Max(p, q);
                    edges[key] = edges.TryGetValue(key, out var x) ? (x.A, x.Count == 1 ? t : x.B, x.Count + 1) : (t, -1, 1);
                }
            }

            var (right, upAxis) = Axes(view, up);
            var toEye = -view.Normalized();
            double cosCrease = Math.Cos(creaseDegrees * Math.PI / 180);
            bool Front(int t) => normals[t].Dot(toEye) > 1e-9;
            var bvh = new MeshBvh(welded);
            double eps = size * 1e-6, step = size / 400;
            var lines = new List<Segment>();
            foreach (var kv in edges)
            {
                var (ta, tb, count) = kv.Value;
                LineKind kind;
                if (count == 1) kind = LineKind.Border;
                else if (count > 2) kind = LineKind.Crease;
                else if (normals[ta].Dot(normals[tb]) < cosCrease) kind = LineKind.Crease;
                else if (Front(ta) != Front(tb)) kind = LineKind.Outline;
                else continue;

                var P = verts[(int)(kv.Key / n2)];
                var Q = verts[(int)(kv.Key % n2)];
                double pu = P.Dot(right), pv = P.Dot(upAxis), qu = Q.Dot(right), qv = Q.Dot(upAxis);
                double len = Math.Sqrt((qu - pu) * (qu - pu) + (qv - pv) * (qv - pv));
                if (len < size * 1e-6) continue;   // along the eye: a point
                int samples = Math.Max(1, Math.Min(256, (int)Math.Ceiling(len / step)));
                bool Seen(double part) => !(bvh.Raycast(P + (Q - P) * part + toEye * eps, toEye, 4 * size, out var hit) && hit.Distance > eps);
                double start = 0;
                bool runVisible = true;
                for (int i = 0; i < samples; i++)
                {
                    double here = (i + 0.5) / samples;
                    bool visible = Seen(here);
                    if (i == 0) runVisible = visible;
                    else if (visible != runVisible)
                    {
                        // [teknik-resim] where it goes behind: between the two samples, found by halving
                        double before = here - 1.0 / samples, after = here;
                        for (int k = 0; k < 14; k++)
                        {
                            double middle = (before + after) / 2;
                            if (Seen(middle) == runVisible) before = middle;
                            else after = middle;
                        }

                        double cut = (before + after) / 2;
                        Add(lines, pu, pv, qu, qv, start, cut, runVisible, kind);
                        start = cut;
                        runVisible = visible;
                    }
                }

                Add(lines, pu, pv, qu, qv, start, 1, runVisible, kind);
            }

            if (every) return lines.Where(l => l.Visible || hidden).ToList();

            // a line on one already drawn is not drawn again: the visible ones first, the longest first (an edge behind
            // another seen edge-on lies on it), then the hidden ones, only where no line is
            var cover = new Coverage(size / 100, size * 3e-4);
            foreach (var group in new[] { lines.Where(l => l.Visible), hidden ? lines.Where(l => !l.Visible) : Enumerable.Empty<Segment>() })
            {
                var kept = new List<Segment>();
                foreach (var l in group.OrderByDescending(l => l.Length))
                {
                    int k = Math.Max(1, (int)Math.Ceiling(l.Length / step));
                    int start = -1;
                    for (int j = 0; j <= k; j++)
                    {
                        bool keep = j < k && !cover.Covers(l, l.U1 + (l.U2 - l.U1) * (j + 0.5) / k, l.V1 + (l.V2 - l.V1) * (j + 0.5) / k);
                        if (keep && start < 0) start = j;
                        if (!keep && start >= 0)
                        {
                            var piece = new Segment(l.U1 + (l.U2 - l.U1) * start / k, l.V1 + (l.V2 - l.V1) * start / k, l.U1 + (l.U2 - l.U1) * j / k, l.V1 + (l.V2 - l.V1) * j / k, l.Visible, l.Kind);
                            kept.Add(piece);
                            cover.Add(piece);
                            start = -1;
                        }
                    }
                }

                result.AddRange(kept);
            }

            return result;
        }

        private static void Add(List<Segment> lines, double pu, double pv, double qu, double qv, double from, double to, bool visible, LineKind kind) =>
            lines.Add(new Segment(pu + (qu - pu) * from, pv + (qv - pv) * from, pu + (qu - pu) * to, pv + (qv - pv) * to, visible, kind));

        /// <summary>The lines drawn so far, in cells, to find whether a point of a line lies along one of them.</summary>
        private sealed class Coverage
        {
            private readonly Dictionary<(int, int), List<Segment>> _grid = new Dictionary<(int, int), List<Segment>>();
            private readonly double _cell, _near;

            public Coverage(double cell, double near)
            {
                _cell = cell;
                _near = near;
            }

            public void Add(Segment s)
            {
                int k = Math.Max(1, (int)Math.Ceiling(s.Length / (_cell / 2)));
                (int, int) last = (int.MinValue, int.MinValue);
                for (int j = 0; j <= k; j++)
                {
                    var key = ((int)Math.Floor((s.U1 + (s.U2 - s.U1) * j / k) / _cell), (int)Math.Floor((s.V1 + (s.V2 - s.V1) * j / k) / _cell));
                    if (key == last) continue;
                    last = key;
                    if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<Segment>();
                    list.Add(s);
                }
            }

            /// <summary>Whether (u, v) of <paramref name="line"/> lies on a line drawn along it (a crossing one does not count).</summary>
            public bool Covers(Segment line, double u, double v)
            {
                double lu = line.U2 - line.U1, lv = line.V2 - line.V1, ll = Math.Sqrt(lu * lu + lv * lv);
                int cu = (int)Math.Floor(u / _cell), cv = (int)Math.Floor(v / _cell);
                for (int du = -1; du <= 1; du++)
                for (int dv = -1; dv <= 1; dv++)
                {
                    if (!_grid.TryGetValue((cu + du, cv + dv), out var list)) continue;
                    foreach (var s in list)
                    {
                        if (Distance(s, u, v) >= _near) continue;
                        double su = s.U2 - s.U1, sv = s.V2 - s.V1, sl = Math.Sqrt(su * su + sv * sv);
                        if (sl <= 0 || ll <= 0 || Math.Abs(lu * sv - lv * su) / (ll * sl) < 0.05) return true;
                    }
                }

                return false;
            }
        }

        private static double Distance(Segment s, double u, double v)
        {
            double du = s.U2 - s.U1, dv = s.V2 - s.V1, l2 = du * du + dv * dv;
            double t = l2 > 0 ? Math.Max(0, Math.Min(1, ((u - s.U1) * du + (v - s.V1) * dv) / l2)) : 0;
            double x = s.U1 + du * t - u, y = s.V1 + dv * t - v;
            return Math.Sqrt(x * x + y * y);
        }
    }
}
