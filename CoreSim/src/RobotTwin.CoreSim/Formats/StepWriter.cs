using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [api-cad] Parts written as a STEP file (ISO 10303-21, AP214), in millimetres, on any system. Not their triangles: faces in one
    /// plane are one face, and cylinders, cones and spheres are written as what they are (StepSurfaces.cs), their edges as
    /// lines, circles, ellipses and, where two round surfaces meet, curves worked out on both. A hole in a plate is a hole in the program
    /// that opens it, with its diameter. Threads, gears and curves drawn straight out are splines (StepWriter.Sweeps.cs). What is no such
    /// surface is written flat by flat.
    /// </summary>
    public sealed partial class StepWriter
    {
        private readonly string _title;
        private readonly StringBuilder _data = new StringBuilder();
        private int _next;
        private readonly List<(int Item, string Color)> _items = new List<(int, string)>();
        private readonly List<int> _openShells = new List<int>();

        public StepWriter(string title) => _title = title;

        /// <summary>The solids written so far, their faces, and how many of those are round.</summary>
        public int Solids { get; private set; }

        public int Faces { get; private set; }
        public int Curved { get; private set; }

        /// <summary>The objects that are not closed: written as surfaces, not solids.</summary>
        public List<string> Open { get; } = new List<string>();

        /// <summary>Round patches written flat after all, and what did not fit.</summary>
        internal List<string> GivenUp { get; } = new List<string>();

        private int Entity(string text)
        {
            _next++;
            _data.Append('#').Append(_next).Append('=').Append(text).Append(";\n");
            return _next;
        }

        private static string N(double v)
        {
            if (Math.Abs(v) < 1e-13) return "0.";
            string s = v.ToString("0.0###############E+0", CultureInfo.InvariantCulture);
            double back = double.Parse(s, CultureInfo.InvariantCulture);
            string plain = v.ToString("0.0###############", CultureInfo.InvariantCulture);
            return Math.Abs(v) >= 1e-4 && Math.Abs(v) < 1e9 && Math.Abs(double.Parse(plain, CultureInfo.InvariantCulture) - v) <= Math.Abs(back - v) + 1e-15 * Math.Abs(v) ? plain : s;
        }

        /// <summary>A text as Part 21 spells it: quotes doubled, what is not plain ASCII in \X2\ … \X0\.</summary>
        internal static string Text(string s)
        {
            var b = new StringBuilder("'");
            bool wide = false;
            foreach (char c in s)
            {
                bool plain = c >= ' ' && c < 127;
                if (plain == wide)
                {
                    b.Append(plain ? "\\X0\\" : "\\X2\\");
                    wide = !plain;
                }

                if (!plain) b.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                else if (c == '\'') b.Append("''");
                else if (c == '\\') b.Append("\\\\");
                else b.Append(c);
            }

            if (wide) b.Append("\\X0\\");
            return b.Append('\'').ToString();
        }

        private static string Refs(IEnumerable<int> ids) => "(" + string.Join(",", ids.Select(i => "#" + i.ToString(CultureInfo.InvariantCulture))) + ")";

        private int Point(Vec3 p) => Entity($"CARTESIAN_POINT('',({N(p.X)},{N(p.Y)},{N(p.Z)}))");

        private int Direction(Vec3 d) => Entity($"DIRECTION('',({N(d.X)},{N(d.Y)},{N(d.Z)}))");

        private int Placement(Vec3 at, Vec3 axis, Vec3 across)
        {
            int p = Point(at), a = Direction(axis), r = Direction(across);
            return Entity($"AXIS2_PLACEMENT_3D('',#{p},#{a},#{r})");
        }

        private static Vec3 Across(Vec3 axis) => axis.AnyPerpendicular().Normalized();

        /// <summary>Adds an object's mesh (mm): a solid for each closed body in it, the hollows inside as voids.</summary>
        public void Add(PolyMesh mesh, string name, string color)
        {
            var m = Clean(mesh, out double tol);
            if (m.IsEmpty) return;
            var bodies = Bodies(m);
            var solids = new List<(PolyMesh Mesh, List<PolyMesh> Hollows)>();
            var hollow = new List<PolyMesh>();
            foreach (var b in bodies)
            {
                if (!b.IsClosed)
                {
                    if (!Open.Contains(name)) Open.Add(name);
                    _openShells.Add(Entity($"SHELL_BASED_SURFACE_MODEL({Text(name)},(#{Shell(b, tol, closed: false)}))"));
                }
                else if (b.Volume() < 0) hollow.Add(b);
                else solids.Add((b, new List<PolyMesh>()));
            }

            foreach (var h in hollow)
            {
                // the smallest body round it
                var at = h.Vertices[0];
                var home = solids.Where(s => s.Mesh.Bounds.Expanded(tol).Intersects(h.Bounds) && Inside(s.Mesh, at)).OrderBy(s => s.Mesh.Volume()).FirstOrDefault();
                if (home.Mesh != null) home.Hollows.Add(h);
            }

            foreach (var (body, hollows) in solids)
            {
                int outer = Shell(body, tol, closed: true);
                int item;
                if (hollows.Count == 0) item = Entity($"MANIFOLD_SOLID_BREP({Text(name)},#{outer})");
                else
                {
                    var voids = hollows.Select(h => Entity($"ORIENTED_CLOSED_SHELL('',*,#{Shell(h, tol, closed: true)},.T.)")).ToList();
                    item = Entity($"BREP_WITH_VOIDS({Text(name)},#{outer},{Refs(voids)})");
                }

                _items.Add((item, color));
                Solids++;
            }
        }

        private static PolyMesh Clean(PolyMesh mesh, out double tol)
        {
            var m = mesh.Clone();
            var size = m.Bounds.Size;
            double big = Math.Max(size.X, Math.Max(size.Y, size.Z));
            tol = Math.Max(2e-6, big * 1e-7);
            m.Weld(Math.Max(1e-7, big * 1e-9));
            for (int f = m.Faces.Count - 1; f >= 0; f--)
            {
                // what the weld closed up: corners that became one; a face with nothing left goes, a thin one stays (it keeps the body closed)
                var v = m.Faces[f].Where((x, i) => x != m.Faces[f][(i + 1) % m.Faces[f].Length]).ToArray();
                if (v.Distinct().Count() < 3) m.Faces.RemoveAt(f);
                else m.Faces[f] = v;
            }

            // faces that are not flat (a helix's quads) as triangles, and those that pass a corner twice
            for (int f = m.Faces.Count - 1; f >= 0; f--)
            {
                var face = m.Faces[f];
                if (face.Length == 3) continue;
                var n = m.FaceNormal(f);
                double d = face.Average(v => m.Vertices[v].Dot(n));
                double t = tol;
                if (face.Distinct().Count() == face.Length && face.All(v => Math.Abs(m.Vertices[v].Dot(n) - d) <= t)) continue;
                var tri = Triangulator.TriangulatePolygon(face.Select(v => m.Vertices[v]).ToList(), n);
                if (tri.Count < 3) continue;
                m.Faces.RemoveAt(f);
                for (int i = 0; i + 2 < tri.Count; i += 3)
                    if (face[tri[i]] != face[tri[i + 1]] && face[tri[i + 1]] != face[tri[i + 2]] && face[tri[i]] != face[tri[i + 2]]) m.Faces.Add(new[] { face[tri[i]], face[tri[i + 1]], face[tri[i + 2]] });
            }

            return m;
        }

        private static List<PolyMesh> Bodies(PolyMesh m)
        {
            var group = Enumerable.Range(0, m.Vertices.Count).ToArray();
            int Root(int v)
            {
                while (group[v] != v) v = group[v] = group[group[v]];
                return v;
            }

            foreach (var f in m.Faces)
                for (int i = 1; i < f.Length; i++) group[Root(f[i])] = Root(f[0]);
            var bodies = new List<PolyMesh>();
            foreach (var g in m.Faces.GroupBy(f => Root(f[0])))
            {
                var b = new PolyMesh();
                var map = new Dictionary<int, int>();
                int M(int v) => map.TryGetValue(v, out int k) ? k : map[v] = b.AddVertex(m.Vertices[v]);
                foreach (var f in g) b.Faces.Add(f.Select(M).ToArray());
                bodies.Add(b);
            }

            return bodies;
        }

        private static bool Inside(PolyMesh m, Vec3 p)
        {
            // the solid angle the surface takes up round the point
            double sum = 0;
            foreach (var f in m.Faces)
                for (int k = 1; k + 1 < f.Length; k++)
                {
                    Vec3 a = m.Vertices[f[0]] - p, b = m.Vertices[f[k]] - p, c = m.Vertices[f[k + 1]] - p;
                    double la = a.Length, lb = b.Length, lc = c.Length;
                    sum += 2 * Math.Atan2(a.Dot(b.Cross(c)), la * lb * lc + a.Dot(b) * lc + b.Dot(c) * la + c.Dot(a) * lb);
                }

            return Math.Abs(sum) > 2 * Math.PI;
        }

        // ------------------------------------------------------------------ a shell

        /// <summary>A stretch of the border between two patches: its ends and the vertices between them, in its first patch's direction.</summary>
        private sealed class Seam
        {
            public int Left, Right;
            public List<int> Along = new List<int>();
            public int Curve;
            public bool Gone;
            public Vec3[] Points = Array.Empty<Vec3>();

            /// <summary>The curve itself as short straight pieces, close enough to tell whether two of them cross.</summary>
            public Vec3[] Fine = Array.Empty<Vec3>();
        }

        private sealed class Unfit : Exception
        {
            public Unfit(IEnumerable<int> patches, string why) : base(why) => Patches = patches.ToList();
            public List<int> Patches { get; }

            /// <summary>The one patch shrinks to nothing on the true surfaces.</summary>
            public bool Gone { get; init; }

            /// <summary>Two edges on one line with nothing between them: a face all the same if no neighbour takes it.</summary>
            public bool Narrow { get; init; }
        }

        private int Shell(PolyMesh m, double tol, bool closed)
        {
            var patches = new StepPatches(m, tol);
            var kept = new HashSet<int>();   // narrow, and nobody's
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    return Write(m, patches, kept, tol, closed);
                }
                catch (Unfit ex) when (attempt < 10000)
                {
                    if (ex.Gone && patches.Absorb(ex.Patches[0])) continue;
                    if (ex.Narrow)
                    {
                        kept.Add(ex.Patches[0]);
                        continue;
                    }

                    GivenUp.Add(ex.Message + ": " + string.Join(", ", ex.Patches.Distinct().Where(p => p >= 0).Select(p => patches.Surfaces[p].Kind)));
                    // a border no curve fits on both sides: its round patches written flat by flat
                    bool any = false;
                    foreach (int p in ex.Patches.Distinct()) any |= patches.GiveUp(p);
                    if (!any && !patches.GiveUpAll()) throw new InvalidDataException("the part's outline could not be followed");
                }
            }
        }

        private int Write(PolyMesh m, StepPatches patches, HashSet<int> kept, double tol, bool closed)
        {
            var of = patches.PatchOf;
            // the half edges with another patch (or nothing) on their right
            var face = new Dictionary<(int, int), int>();
            for (int f = 0; f < m.Faces.Count; f++)
            {
                var v = m.Faces[f];
                for (int i = 0; i < v.Length; i++) face[(v[i], v[(i + 1) % v.Length])] = f;
            }

            int Across(int a, int b) => face.TryGetValue((b, a), out int g) ? of[g] : -1;
            var border = new Dictionary<(int, int), (int Left, int Right)>();
            foreach (var kv in face)
            {
                int left = of[kv.Value], right = Across(kv.Key.Item1, kv.Key.Item2);
                if (left != right) border[kv.Key] = (left, right);
            }

            // a corner: where the border is not one line between the same two patches
            var at = new Dictionary<int, List<(int A, int B)>>();
            foreach (var e in border.Keys)
            {
                if (!at.TryGetValue(e.Item1, out var l)) at[e.Item1] = l = new List<(int, int)>();
                l.Add(e);
                if (!border.ContainsKey((e.Item2, e.Item1)))   // an open border's far end
                {
                    if (!at.TryGetValue(e.Item2, out var k)) at[e.Item2] = k = new List<(int, int)>();
                    k.Add((e.Item2, e.Item1));
                }
            }

            bool Corner(int v)
            {
                var out1 = at[v];
                if (out1.Count != 2) return true;
                (int, int) P((int A, int B) e)
                {
                    var (l, r) = border.TryGetValue(e, out var b) ? b : (border[(e.B, e.A)].Right, border[(e.B, e.A)].Left);
                    return l < r ? (l, r) : (r, l);
                }

                if (P(out1[0]) != P(out1[1])) return true;
                // a thread's or a gear's flank meets what cuts it in a smooth curve, whatever steps the mesh's columns make there
                var (p, q) = P(out1[0]);
                if (p >= 0 && q >= 0 && (patches.Surfaces[p].Slide > 0 || patches.Surfaces[q].Slide > 0)) return false;
                // the same two patches either side of a turn
                Vec3 d0 = (m.Vertices[out1[0].B] - m.Vertices[v]).Normalized(), d1 = (m.Vertices[out1[1].B] - m.Vertices[v]).Normalized();
                return d0.Dot(d1) > -Math.Cos(35 * Math.PI / 180);
            }

            // the border walked patch by patch into loops, each turning with its own patch's faces at every vertex
            var loops = new Dictionary<int, List<List<(int A, int B)>>>();
            var used = new HashSet<(int, int)>();
            foreach (var start in border.Keys.OrderBy(e => e.Item1).ThenBy(e => e.Item2).ToList())
            {
                if (!used.Add(start)) continue;
                int patch = border[start].Left;
                var loop = new List<(int, int)> { start };
                var e = start;
                while (true)
                {
                    e = NextBorder(m, face, border, e);
                    if (e == start) break;
                    if (!used.Add(e)) throw new InvalidDataException("the part's surface touches itself along an edge");
                    loop.Add(e);
                }

                if (!loops.TryGetValue(patch, out var list)) loops[patch] = list = new List<List<(int, int)>>();
                list.Add(loop);
            }

            // each loop cut at its corners into seams; the patch on the other side shares them
            var corner = new HashSet<int>(at.Keys.Where(Corner));
            foreach (var loop in loops.OrderBy(k => k.Key).SelectMany(k => k.Value)) SplitRounds(m, loop, corner);
            var seams = new Dictionary<(int, int), (Seam Seam, bool Forward)>();   // by its first half edge
            var all = new List<Seam>();
            var made = new List<(int Patch, List<List<(Seam, bool)>> Loops)>();
            foreach (var kv in loops.OrderBy(k => k.Key))
            {
                var mine = new List<List<(Seam, bool)>>();
                foreach (var loop in kv.Value)
                {
                    int first = loop.FindIndex(e => corner.Contains(e.A));
                    var ring = new List<(Seam, bool)>();
                    var run = new List<int>();
                    for (int i = 0; i < loop.Count; i++)
                    {
                        var e = loop[(first + i) % loop.Count];
                        if (run.Count == 0) run.Add(e.A);
                        run.Add(e.B);
                        if (!corner.Contains(e.B)) continue;
                        if (seams.TryGetValue((run[0], run[1]), out var known)) ring.Add((known.Seam, known.Forward));
                        else
                        {
                            var s = new Seam { Left = kv.Key, Right = border[(run[0], run[1])].Right, Along = new List<int>(run) };
                            all.Add(s);
                            seams[(run[0], run[1])] = (s, true);
                            seams[(run[run.Count - 1], run[run.Count - 2])] = (s, false);
                            ring.Add((s, true));
                        }

                        run.Clear();
                    }

                    mine.Add(ring);
                }

                made.Add((kv.Key, mine));
            }

            // the corners put on every surface that meets there
            var surfaces = patches.Surfaces;
            var place = new Dictionary<int, Vec3>();
            var meets = new Dictionary<int, HashSet<int>>();
            for (int f = 0; f < m.Faces.Count; f++)
                foreach (int v in m.Faces[f])
                    if (corner.Contains(v))
                    {
                        if (!meets.TryGetValue(v, out var set)) meets[v] = set = new HashSet<int>();
                        set.Add(of[f]);
                    }

            foreach (var kv in meets)
            {
                var x = m.Vertices[kv.Key];
                var on = kv.Value.Select(p => surfaces[p]).ToList();
                if (on.Any(s => s.Kind != StepSurfaceKind.Plane))
                {
                    if (!StepSurface.Solve(on, ref x, Reach(on, tol) + on.Max(s => s.Slide))) throw new Unfit(kv.Value, "a corner");
                }

                place[kv.Key] = x;
            }

            // an edge whose two ends meet in one point of the true surfaces (a flank that runs out where the chamfer starts): one corner, no edge
            var one = place.Keys.ToDictionary(v => v);
            int Root(int v)
            {
                while (one[v] != v) v = one[v] = one[one[v]];
                return v;
            }

            foreach (var s in all)
            {
                int a = s.Along[0], b = s.Along[s.Along.Count - 1];
                if ((place[a] - place[b]).Length >= tol) continue;
                var on = (s.Right < 0 ? new[] { s.Left } : new[] { s.Left, s.Right }).Select(p => surfaces[p]).ToList();
                bool none = s.Along.Skip(1).Take(s.Along.Count - 2).All(v =>
                {
                    var x = m.Vertices[v];
                    return StepSurface.Solve(on, ref x, Reach(on, tol) + on.Max(q => q.Slide)) && (x - place[a]).Length < tol;
                });
                if (!none) continue;
                s.Gone = true;
                if (Root(a) != Root(b)) one[Root(b)] = Root(a);
            }

            foreach (int v in place.Keys.ToList()) place[v] = place[Root(v)];
            foreach (var (patch, rings) in made)
            {
                // the patch first; if no neighbour can take it, the round ones that left it nothing
                var beside = rings.SelectMany(r => r).SelectMany(x => new[] { x.Item1.Left, x.Item1.Right }).Where(p => p >= 0 && p != patch && surfaces[p].Kind != StepSurfaceKind.Plane).Distinct().ToList();
                foreach (var ring in rings) ring.RemoveAll(x => x.Item1.Gone);
                if (rings.Any(r => r.Count < 2)) throw new Unfit(beside.Prepend(patch), "a patch with no face left") { Gone = true };
            }

            all.RemoveAll(s => s.Gone);

            // every seam's curve, worked out before anything is written: one that does not fit gives its patches up
            int mark = _next, length = _data.Length;
            try
            {
                var vertex = new Dictionary<int, int>();
                int Vertex(int v) => vertex.TryGetValue(Root(v), out int id) ? id : vertex[Root(v)] = Entity($"VERTEX_POINT('',#{Point(place[v])})");
                foreach (var s in all)
                {
                    int a = s.Along[0], b = s.Along[s.Along.Count - 1];
                    int curve = Curve(m, s, surfaces, place, tol);
                    s.Curve = Entity($"EDGE_CURVE('',#{Vertex(a)},#{Vertex(b)},#{curve},.T.)");
                }

                foreach (var (patch, rings) in made)
                    if (rings.Count == 1 && rings[0].Count == 2 && !kept.Contains(patch) && Apart(rings[0][0].Item1.Points, rings[0][1].Item1.Points) < 5 * tol)
                        throw new Unfit(new[] { patch }, "a patch with no width") { Gone = true, Narrow = true };
                foreach (var (patch, rings) in made)
                {
                    // [step-kesisim] an outline that crosses itself is no face: a reader leaves it out and the solid open
                    var near = rings.SelectMany(r => r).SelectMany(x => new[] { x.Item1.Left, x.Item1.Right }).Where(p => p >= 0 && surfaces[p].Kind != StepSurfaceKind.Plane).Distinct().ToList();
                    if (near.Count == 0 || Crossing(surfaces[patch], rings, tol) is not var (s1, s2)) continue;
                    var theirs = new[] { s1.Left, s1.Right, s2.Left, s2.Right }.Where(near.Contains).ToList();
                    throw new Unfit(theirs.Count > 0 ? theirs : near, "an outline that crosses itself");
                }

                var faces = new List<int>();
                int round = 0;
                foreach (var (patch, rings) in made)
                {
                    var surface = surfaces[patch];
                    var areas = rings.Select(r => Math.Abs(Area(surface, r))).ToList();
                    int outer = areas.IndexOf(areas.Max());
                    var bounds = new List<int>();
                    for (int i = 0; i < rings.Count; i++)
                    {
                        var oriented = rings[i].Select(x => Entity($"ORIENTED_EDGE('',*,*,#{x.Item1.Curve},{(x.Item2 ? ".T." : ".F.")})")).ToList();
                        int loop = Entity($"EDGE_LOOP('',{Refs(oriented)})");
                        bounds.Add(Entity($"{(i == outer ? "FACE_OUTER_BOUND" : "FACE_BOUND")}('',#{loop},.T.)"));
                    }

                    bool same = surface.Kind == StepSurfaceKind.Plane || surface.Outward == surface.Natural;
                    int under = surface.Swept ? Sweep(surface, rings.SelectMany(r => r).SelectMany(x => x.Item1.Points)) : Surface(surface);
                    faces.Add(Entity($"ADVANCED_FACE('',{Refs(bounds)},#{under},{(same ? ".T." : ".F.")})"));
                    if (surface.Kind != StepSurfaceKind.Plane) round++;
                }

                int shell = Entity($"{(closed ? "CLOSED_SHELL" : "OPEN_SHELL")}('',{Refs(faces)})");
                Faces += faces.Count;
                Curved += round;
                return shell;
            }
            catch (Unfit)
            {
                _next = mark;
                _data.Length = length;
                throw;
            }
        }

        /// <summary>How far a corner may be from where the true surfaces meet: the flats' own depth, more where they meet at a slant.</summary>
        private static double Reach(IEnumerable<StepSurface> on, double tol) => 50 * tol + 8 * on.Sum(s => s.Sagitta);

        private static (int A, int B) NextBorder(PolyMesh m, Dictionary<(int, int), int> face, Dictionary<(int, int), (int Left, int Right)> border, (int A, int B) e)
        {
            // round the end vertex through the patch's faces, to the next half edge of its border
            int f = face[e];
            int v = e.B;
            for (int guard = 0; guard < 100000; guard++)
            {
                var loop = m.Faces[f];
                int i = Array.IndexOf(loop, v);
                var next = (v, loop[(i + 1) % loop.Length]);
                if (border.ContainsKey(next)) return next;
                f = face[(next.Item2, v)];
            }

            throw new InvalidDataException("the part's surface does not close round a corner");
        }

        /// <summary>An edge has two ends: a loop with no corner is given one, and a stretch that comes back to the corner it left is given one halfway.</summary>
        private static void SplitRounds(PolyMesh m, List<(int A, int B)> loop, HashSet<int> corner)
        {
            if (loop.All(e => !corner.Contains(e.A)))
                corner.Add(loop.OrderBy(e => m.Vertices[e.A].X).ThenBy(e => m.Vertices[e.A].Y).ThenBy(e => m.Vertices[e.A].Z).First().A);
            int first = loop.FindIndex(e => corner.Contains(e.A)), from = first;
            for (int i = first + 1; i <= first + loop.Count; i++)
            {
                int v = loop[i % loop.Count].A;
                if (!corner.Contains(v)) continue;
                if (v == loop[from % loop.Count].A && i - from >= 2) corner.Add(loop[(from + (i - from) / 2) % loop.Count].A);
                from = i;
            }
        }

        /// <summary>The loop's area on its surface, unrolled: the largest is the face's outline.</summary>
        /// <summary>How far the points of one curve stand from the other, at most.</summary>
        private static double Apart(Vec3[] a, Vec3[] b)
        {
            double most = 0;
            foreach (var (from, to) in new[] { (a, b), (b, a) })
                foreach (var p in from)
                {
                    double near = double.PositiveInfinity;
                    for (int i = 0; i + 1 < to.Length; i++)
                    {
                        var d = to[i + 1] - to[i];
                        double t = d.LengthSquared > 0 ? Math.Max(0, Math.Min(1, (p - to[i]).Dot(d) / d.LengthSquared)) : 0;
                        near = Math.Min(near, (p - to[i] - d * t).Length);
                    }

                    most = Math.Max(most, near);
                }

            return most;
        }

        private static double Area(StepSurface s, List<(Seam, bool)> ring)
        {
            var pts = Unrolled(s, ring.Select(x => x.Item2 ? x.Item1.Points : Enumerable.Reverse(x.Item1.Points).ToArray()));
            return pts.Count < 3 ? 0 : Triangulator.SignedArea(pts);
        }

        /// <summary>The points of a loop's edges laid out flat, one after another: each edge's first point is the last one's end.</summary>
        private static List<Vec2> Unrolled(StepSurface s, IEnumerable<Vec3[]> edges)
        {
            var pts = new List<Vec2>();
            if (s.Swept)
            {
                foreach (var edge in edges) pts.AddRange(edge.Skip(1).Select(s.Place));
                return pts;
            }

            var u = Across(s.Axis);
            var v = s.Axis.Cross(u);
            double turn = 0;
            bool any = false;
            foreach (var along in edges)
                for (int i = 0; i + 1 < along.Length; i++)
                {
                    var d = along[i] - s.At;
                    if (s.Kind == StepSurfaceKind.Plane) pts.Add(new Vec2(d.Dot(u), d.Dot(v)));
                    else
                    {
                        double a = Math.Atan2(d.Dot(v), d.Dot(u));
                        if (any) a = turn + Math.IEEERemainder(a - turn, 2 * Math.PI);   // on from the last, not back round
                        turn = a;
                        any = true;
                        double across = d.Dot(s.Axis);
                        if (s.Kind == StepSurfaceKind.Torus)
                        {
                            across = Math.Atan2(across, (d - s.Axis * across).Length - s.Radius);
                            if (pts.Count > 0) across = pts[pts.Count - 1].Y + Math.IEEERemainder(across - pts[pts.Count - 1].Y, 2 * Math.PI);
                        }

                        pts.Add(new Vec2(a, across));
                    }
                }

            return pts;
        }

        /// <summary>Two edges of a face that cross one another on its surface, or null.</summary>
        private static (Seam, Seam)? Crossing(StepSurface s, List<List<(Seam Seam, bool Forward)>> rings, double tol)
        {
            var pieces = new List<(Vec2 A, Vec2 B, Seam Of, int Ring, int At)>();
            var lengths = new List<int>();
            var pole = s.Kind == StepSurfaceKind.Sphere ? Clear(s, rings) : Vec3.Zero;
            foreach (var ring in rings)
            {
                var edges = ring.Select(x => x.Forward ? x.Seam.Fine : Enumerable.Reverse(x.Seam.Fine).ToArray()).ToList();
                var of = ring.SelectMany((x, i) => Enumerable.Repeat(x.Seam, edges[i].Length - 1)).ToList();
                List<Vec2> pts;
                if (s.Kind == StepSurfaceKind.Sphere)
                {
                    // seen from a point of the ball that is far from the outline: one to one, and round all the way
                    Vec3 u = Across(pole), v = pole.Cross(u);
                    pts = edges.SelectMany(e => e.Take(e.Length - 1)).Select(p => (p - s.At).Normalized()).Select(d => new Vec2(d.Dot(u), d.Dot(v)) * (2 * s.Radius / Math.Max(1e-9, 1 - d.Dot(pole)))).ToList();
                }
                else pts = Unrolled(s, edges);
                double wide = s.Swept || s.Kind is StepSurfaceKind.Plane or StepSurfaceKind.Sphere ? 1 : s.Kind == StepSurfaceKind.Cone ? 1 : s.Radius;
                int n = pts.Count;
                var end = pts[0];
                if (s.Kind is StepSurfaceKind.Cylinder or StepSurfaceKind.Cone or StepSurfaceKind.Torus && n > 1)
                {
                    // a loop right round the axis ends a turn on from where it began
                    double turns = Math.Round((pts[n - 1].X - pts[0].X) / (2 * Math.PI));
                    end = new Vec2(pts[0].X + 2 * Math.PI * turns, pts[0].Y);
                }

                for (int i = 0; i < n; i++)
                {
                    Vec2 a = pts[i], b = i + 1 < n ? pts[i + 1] : end;
                    pieces.Add((new Vec2(a.X * wide, a.Y), new Vec2(b.X * wide, b.Y), of[i], lengths.Count, i));
                }

                lengths.Add(n);
            }

            pieces.Sort((p, q) => Math.Min(p.A.X, p.B.X).CompareTo(Math.Min(q.A.X, q.B.X)));
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                double right = Math.Max(p.A.X, p.B.X), low = Math.Min(p.A.Y, p.B.Y), high = Math.Max(p.A.Y, p.B.Y);
                for (int j = i + 1; j < pieces.Count && Math.Min(pieces[j].A.X, pieces[j].B.X) <= right; j++)
                {
                    var q = pieces[j];
                    if (Math.Min(q.A.Y, q.B.Y) > high || Math.Max(q.A.Y, q.B.Y) < low || p.Of == q.Of) continue;
                    if (p.Ring == q.Ring && (Math.Abs(p.At - q.At) <= 1 || Math.Abs(p.At - q.At) == lengths[p.Ring] - 1)) continue;   // they follow one another
                    Vec2 dp = p.B - p.A, dq = q.B - q.A;
                    double lp = dp.Length, lq = dq.Length;
                    if (lp < tol || lq < tol) continue;
                    double a = dp.Cross(q.A - p.A) / lp, b = dp.Cross(q.B - p.A) / lp, c = dq.Cross(p.A - q.A) / lq, d = dq.Cross(p.B - q.A) / lq;
                    if (a * b < 0 && c * d < 0 && Math.Min(Math.Min(Math.Abs(a), Math.Abs(b)), Math.Min(Math.Abs(c), Math.Abs(d))) > tol) return (p.Of, q.Of);
                }
            }

            return null;
        }

        /// <summary>The way from a ball's middle that is farthest from the face's outline.</summary>
        private static Vec3 Clear(StepSurface ball, List<List<(Seam Seam, bool Forward)>> rings)
        {
            var outline = rings.SelectMany(r => r).SelectMany(x => x.Seam.Fine).Select(p => (p - ball.At).Normalized()).ToList();
            const int spread = 200;
            return Enumerable.Range(0, spread).Select(i =>
            {
                double z = 1 - (2 * i + 1.0) / spread, a = i * Math.PI * (3 - Math.Sqrt(5)), w = Math.Sqrt(1 - z * z);
                return new Vec3(w * Math.Cos(a), w * Math.Sin(a), z);
            }).OrderBy(way => outline.Max(p => p.Dot(way))).First();
        }

        private int Surface(StepSurface s)
        {
            switch (s.Kind)
            {
                case StepSurfaceKind.Plane: return Entity($"PLANE('',#{Placement(s.At, s.Axis, Across(s.Axis))})");
                case StepSurfaceKind.Cylinder: return Entity($"CYLINDRICAL_SURFACE('',#{Placement(s.At, s.Axis, Across(s.Axis))},{N(s.Radius)})");
                case StepSurfaceKind.Torus: return Entity($"TOROIDAL_SURFACE('',#{Placement(s.At, s.Axis, Across(s.Axis))},{N(s.Radius)},{N(s.Tube)})");
                case StepSurfaceKind.Sphere: return Entity($"SPHERICAL_SURFACE('',#{Placement(s.At, s.Axis, Across(s.Axis))},{N(s.Radius)})");
                default:
                    // from a circle of 1 mm round the axis, wherever the cone is that wide
                    return Entity($"CONICAL_SURFACE('',#{Placement(s.At + s.Axis * (1 / Math.Tan(s.Half)), s.Axis, Across(s.Axis))},1.,{N(s.Half)})");
            }
        }

        // ------------------------------------------------------------------ the curves

        private int Line(Vec3 a, Vec3 b)
        {
            int p = Point(a), d = Direction((b - a).Normalized());
            int v = Entity($"VECTOR('',#{d},1.)");
            return Entity($"LINE('',#{p},#{v})");
        }

        private int Curve(PolyMesh m, Seam seam, List<StepSurface> surfaces, Dictionary<int, Vec3> place, double tol)
        {
            var left = surfaces[seam.Left];
            var right = seam.Right >= 0 ? surfaces[seam.Right] : null;
            int n = seam.Along.Count;
            Vec3 a = place[seam.Along[0]], b = place[seam.Along[n - 1]];
            var on = right == null ? new[] { left } : new[] { left, right };
            if (on.All(s => s.Kind == StepSurfaceKind.Plane))
            {
                // an open border may bend on one plane alone
                if (right == null && n > 2) throw new InvalidDataException("the part is open along a curve");
                seam.Fine = seam.Points = new[] { a, b };
                return Line(a, b);
            }

            var pts = new Vec3[n];
            pts[0] = a;
            pts[n - 1] = b;
            double reach = Reach(on, tol);
            var both = new[] { seam.Left, seam.Right };
            for (int i = 1; i + 1 < n; i++)
            {
                pts[i] = m.Vertices[seam.Along[i]];
                if (!StepSurface.Solve(on, ref pts[i], reach)) throw new Unfit(both, "a point of an edge");
            }

            pts = on.Any(s => s.Slide > 0) ? InOrder(pts, seam, m, on) : BetweenEnds(pts, seam, m, tol);
            seam.Fine = seam.Points = pts;
            if ((a - b).Length < tol) throw new Unfit(both, "an edge of no length");

            // straight: along a cylinder, up a cone
            var dir = (b - a).Normalized();
            if (pts.All(p => (p - a - dir * (p - a).Dot(dir)).Length < tol) && Enumerable.Range(1, 3).All(i => on.All(s => Math.Abs(s.Off(a + (b - a) * (i / 4.0))) < tol))) return Line(a, b);

            // a circle or an ellipse: where a plane cuts the round surface
            var plane = on.FirstOrDefault(s => s.Kind == StepSurfaceKind.Plane);
            var round = on.First(s => s.Kind != StepSurfaceKind.Plane);
            if (plane != null && Cut(plane, round, a, pts[1], out string kind, out var centre, out var axis, out var major, out double r1, out double r2))
            {
                if (pts.Any(p => Math.Abs((p - centre).Dot(axis)) > 10 * tol)) throw new Unfit(both, "an edge off its plane");
                int at = Placement(centre, axis, major);
                seam.Fine = Arc(centre, axis, major, r1, kind == "CIRCLE" ? r1 : r2, a, b);
                return kind == "CIRCLE" ? Entity($"CIRCLE('',#{at},{N(r1)})") : Entity($"ELLIPSE('',#{at},{N(r1)},{N(r2)})");
            }

            // two round surfaces: a circle where they share an axis (a bore and its countersink), else a smooth curve through points on both
            if (Circle(pts, on, tol, out centre, out axis, out double radius))
            {
                seam.Fine = Arc(centre, axis, Across(axis), radius, radius, a, b);
                return Entity($"CIRCLE('',#{Placement(centre, axis, Across(axis))},{N(radius)})");
            }

            if (Wound(pts, on, tol, out int helix)) return helix;
            return Smooth(seam, on, reach, both);
        }

        /// <summary>A circle's or an ellipse's stretch from a to b, counter-clockwise about its axis, in steps of three degrees.</summary>
        private static Vec3[] Arc(Vec3 centre, Vec3 axis, Vec3 major, double r1, double r2, Vec3 a, Vec3 b)
        {
            var minor = axis.Cross(major);
            double Angle(Vec3 p) => Math.Atan2((p - centre).Dot(minor) / r2, (p - centre).Dot(major) / r1);
            double from = Angle(a), sweep = Angle(b) - from;
            if (sweep <= 0) sweep += 2 * Math.PI;
            int n = Math.Max(2, (int)Math.Ceiling(sweep / (3 * Math.PI / 180)));
            var pts = new Vec3[n + 1];
            for (int i = 1; i < n; i++)
            {
                double at = from + sweep * i / n;
                pts[i] = centre + major * (r1 * Math.Cos(at)) + minor * (r2 * Math.Sin(at));
            }

            (pts[0], pts[n]) = (a, b);
            return pts;
        }

        /// <summary>
        /// [step-uc] An edge's points without those its ends went past. A corner put on the true surfaces moves along the edge by
        /// more than the first stretch at times; the point left behind it turned the edge round, and an arc went the long way.
        /// </summary>
        private static Vec3[] BetweenEnds(Vec3[] pts, Seam seam, PolyMesh m, double tol)
        {
            int n = pts.Length, first = 1, last = n - 2;
            Vec3 Step(int i) => (m.Vertices[seam.Along[i + 1]] - m.Vertices[seam.Along[i]]).Normalized();
            while (first <= last && (pts[first] - pts[0]).Dot(Step(first - 1)) <= tol) first++;
            while (last >= first && (pts[n - 1] - pts[last]).Dot(Step(last)) <= tol) last--;
            if (first == 1 && last == n - 2) return pts;
            var kept = new List<Vec3> { pts[0] };
            for (int i = first; i <= last; i++) kept.Add(pts[i]);
            kept.Add(pts[n - 1]);
            return kept.ToArray();
        }

        /// <summary>
        /// An edge's points as they follow one another along the true curve: the mesh's columns step up and down where a flank is cut,
        /// and what stood ahead there may stand behind here.
        /// </summary>
        private static Vec3[] InOrder(Vec3[] pts, Seam seam, PolyMesh m, IReadOnlyList<StepSurface> on)
        {
            int n = pts.Length;
            if (n < 3 || on.Count < 2) return pts;
            var along = pts.Select(p => on[0].Gradient(p).Cross(on[1].Gradient(p))).ToList();
            double way = 0, whole = 0;
            for (int i = 0; i + 1 < n; i++)
            {
                way += (along[i] + along[i + 1]).Dot(m.Vertices[seam.Along[i + 1]] - m.Vertices[seam.Along[i]]);
                whole += (pts[i + 1] - pts[i]).Length;
            }

            double least = 0.2 * whole / (n - 1);
            double Ahead(int i, int j) => (pts[j] - pts[i]).Dot((along[i] + along[j]).Normalized()) * Math.Sign(way);
            var kept = new List<int> { 0 };
            for (int i = 1; i + 1 < n; i++)
                if (Ahead(kept[kept.Count - 1], i) > least) kept.Add(i);
            while (kept.Count > 1 && Ahead(kept[kept.Count - 1], n - 1) < least) kept.RemoveAt(kept.Count - 1);
            kept.Add(n - 1);
            return kept.Select(i => pts[i]).ToArray();
        }

        /// <summary>A plane's cut of a round surface as a circle or an ellipse about an axis it runs counter-clockwise round from a to b's side.</summary>
        private static bool Cut(StepSurface plane, StepSurface round, Vec3 a, Vec3 next, out string kind, out Vec3 centre, out Vec3 axis, out Vec3 major, out double r1, out double r2)
        {
            kind = "CIRCLE";
            axis = plane.Axis;
            centre = Vec3.Zero;
            major = Vec3.UnitX;
            r1 = r2 = 0;
            if (round.Kind == StepSurfaceKind.Torus || round.Swept) return false;   // a circle about its axis or round its tube, or neither: found by the points
            double lean = round.Axis.Dot(plane.Axis);
            if (round.Kind == StepSurfaceKind.Sphere)
            {
                double off = plane.Off(round.At);
                centre = round.At - plane.Axis * off;
                r1 = Math.Sqrt(Math.Max(0, round.Radius * round.Radius - off * off));
            }
            else
            {
                if (Math.Abs(lean) < 1e-6) return false;
                double t = -plane.Off(round.At) / lean;   // the axis meets the plane
                if (Math.Abs(Math.Abs(lean) - 1) < 1e-11)
                {
                    centre = round.At + round.Axis * t;
                    r1 = round.Kind == StepSurfaceKind.Cylinder ? round.Radius : t * Math.Tan(round.Half);
                }
                else if (round.Kind == StepSurfaceKind.Cylinder)
                {
                    kind = "ELLIPSE";
                    centre = round.At + round.Axis * t;
                    major = (round.Axis - plane.Axis * lean).Normalized();
                    r1 = round.Radius / Math.Abs(lean);
                    r2 = round.Radius;
                }
                else return false;
            }

            if (r1 < 1e-6) return false;
            if (kind == "CIRCLE") major = (a - centre - axis * (a - centre).Dot(axis)).Normalized();
            if ((a - centre).Cross(next - centre).Dot(axis) < 0) axis = -axis;
            return true;
        }

        private static bool Circle(Vec3[] pts, StepSurface[] on, double tol, out Vec3 centre, out Vec3 axis, out double radius)
        {
            centre = axis = Vec3.Zero;
            radius = 0;
            Vec3 a = pts[0];
            foreach (var line in on.Where(s => s.Kind is StepSurfaceKind.Cylinder or StepSurfaceKind.Cone or StepSurfaceKind.Torus))
            {
                var middle = line.At + line.Axis * (a - line.At).Dot(line.Axis);
                if (Round(pts, on, tol, middle, line.Axis, out axis))
                {
                    centre = middle;
                    radius = (a - middle).Length;
                    return true;
                }
            }

            if (pts.Length < 3) return false;
            // three points of it
            Vec3 p = pts[pts.Length / 2], q = pts[pts.Length - 1], u = p - a, v = q - a, n = u.Cross(v);
            if (n.LengthSquared < 1e-18) return false;
            centre = a + (n.Cross(u) * v.LengthSquared + v.Cross(n) * u.LengthSquared) * (1 / (2 * n.LengthSquared));
            radius = (a - centre).Length;
            return radius < 1e6 && Round(pts, on, tol, centre, n.Normalized(), out axis);
        }

        /// <summary>Whether the points run round a circle about this axis that lies on the surfaces between them too; the axis turned so they run counter-clockwise.</summary>
        private static bool Round(Vec3[] pts, StepSurface[] on, double tol, Vec3 centre, Vec3 about, out Vec3 axis)
        {
            axis = about;
            Vec3 a = pts[0], next = pts[1];
            double radius = (a - centre).Length;
            if (radius < 1e-6) return false;
            var (c, w, r) = (centre, axis, radius);
            if (pts.Any(p => Math.Abs((p - c).Dot(w)) > tol || Math.Abs((p - c).Length - r) > tol)) return false;
            // and between them: a circle on both surfaces all the way
            var mid = (a + next) * 0.5 - c;
            mid -= w * mid.Dot(w);
            if (mid.Length < 1e-9) return false;
            var between = c + mid.Normalized() * r;
            if (on.Any(s => Math.Abs(s.Off(between)) > 2 * tol)) return false;
            if ((a - c).Cross(next - c).Dot(w) < 0) axis = -axis;
            return true;
        }

        /// <summary>
        /// A cubic through points of both surfaces, close enough together that it lies on them between the points too. At each point it
        /// runs along both: square to the two surfaces' normals.
        /// </summary>
        private int Smooth(Seam seam, StepSurface[] on, double reach, int[] patches)
        {
            var pts = seam.Points.ToList();
            var dir = pts.Select((_, i) => Tangent(pts, i, on)).ToList();
            for (int pass = 0; pass < 8 && pts.Count < 400; pass++)
            {
                bool more = false;
                for (int i = pts.Count - 2; i >= 0; i--)
                {
                    int span = i;
                    if (pts.Count > 2 && Quarters.All(t => on.All(s => Math.Abs(s.Off(Between(pts, dir, span, t))) < SweepError))) continue;
                    var x = Between(pts, dir, i, 0.5);
                    if (!StepSurface.Solve(on, ref x, reach)) throw new Unfit(patches, "a point between two of an edge");
                    if ((x - pts[i]).Length < 1e-7 || (x - pts[i + 1]).Length < 1e-7) continue;
                    pts.Insert(i + 1, x);
                    dir.Insert(i + 1, Vec3.Zero);
                    dir[i + 1] = Tangent(pts, i + 1, on);
                    more = true;
                }

                if (!more) break;
            }

            seam.Points = pts.ToArray();
            int n = pts.Count;
            seam.Fine = Enumerable.Range(0, n - 1).SelectMany(i => new[] { pts[i], Between(pts, dir, i, 0.25), Between(pts, dir, i, 0.5), Between(pts, dir, i, 0.75) }).Append(pts[n - 1]).ToArray();
            var poles = new List<Vec3> { pts[0] };
            var knots = new double[n];
            for (int i = 1; i < n; i++) knots[i] = knots[i - 1] + (pts[i] - pts[i - 1]).Length;
            for (int i = 0; i + 1 < n; i++)
            {
                double h = (knots[i + 1] - knots[i]) / 3;
                poles.Add(pts[i] + dir[i] * h);
                poles.Add(pts[i + 1] - dir[i + 1] * h);
            }

            poles.Add(pts[n - 1]);
            var ids = poles.Select(Point).ToList();
            string many = "(" + string.Join(",", Enumerable.Range(0, n).Select(i => i == 0 || i == n - 1 ? "4" : "2")) + ")";
            return Entity($"B_SPLINE_CURVE_WITH_KNOTS('',3,{Refs(ids)},.UNSPECIFIED.,.F.,.F.,{many},({string.Join(",", knots.Select(N))}),.UNSPECIFIED.)");
        }

        private static readonly double[] Quarters = { 0.25, 0.5, 0.75 };

        /// <summary>The curve's direction at one of its points: along both surfaces, or, where they touch or are one, by the parabola through it and its neighbours.</summary>
        private static Vec3 Tangent(List<Vec3> p, int i, StepSurface[] on)
        {
            int n = p.Count;
            var chord = (p[Math.Min(n - 1, i + 1)] - p[Math.Max(0, i - 1)]).Normalized();
            if (on.Length == 2)
            {
                var t = on[0].Gradient(p[i]).Cross(on[1].Gradient(p[i]));
                if (t.Length > 1e-3)
                {
                    t = t.Normalized();
                    return t.Dot(chord) < 0 ? -t : t;
                }
            }

            if (n == 2) return chord;
            int j = Math.Max(1, Math.Min(n - 2, i));
            double h0 = (p[j] - p[j - 1]).Length, h1 = (p[j + 1] - p[j]).Length;
            Vec3 d0 = (p[j] - p[j - 1]) * (1 / h0), d1 = (p[j + 1] - p[j]) * (1 / h1);
            var mid = (d0 * h1 + d1 * h0) * (1 / (h0 + h1));
            return (i < j ? d0 * 2 - mid : i > j ? d1 * 2 - mid : mid).Normalized();
        }

        private static Vec3 Between(List<Vec3> p, List<Vec3> dir, int i, double t)
        {
            double h = (p[i + 1] - p[i]).Length;
            Vec3 m0 = dir[i] * h, m1 = dir[i + 1] * h;
            double t2 = t * t, t3 = t2 * t;
            return p[i] * (2 * t3 - 3 * t2 + 1) + m0 * (t3 - 2 * t2 + t) + p[i + 1] * (3 * t2 - 2 * t3) + m1 * (t3 - t2);
        }

        // ------------------------------------------------------------------ the file

        public void Save(string path)
        {
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
            Save(stream, Path.GetFileName(path));
        }

        public void Save(Stream stream, string name)
        {
            int keep = _next, length = _data.Length;
            int app = Entity("APPLICATION_CONTEXT('core data for automotive mechanical design processes')");
            Entity($"APPLICATION_PROTOCOL_DEFINITION('international standard','automotive_design',2000,#{app})");
            int productContext = Entity($"PRODUCT_CONTEXT('',#{app},'mechanical')");
            int product = Entity($"PRODUCT({Text(_title)},{Text(_title)},'',(#{productContext}))");
            Entity($"PRODUCT_RELATED_PRODUCT_CATEGORY('part',$,(#{product}))");
            int formation = Entity($"PRODUCT_DEFINITION_FORMATION('','',#{product})");
            int definitionContext = Entity($"PRODUCT_DEFINITION_CONTEXT('part definition',#{app},'design')");
            int definition = Entity($"PRODUCT_DEFINITION('design','',#{formation},#{definitionContext})");
            int shape = Entity($"PRODUCT_DEFINITION_SHAPE('','',#{definition})");
            int mm = Entity("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))");
            int rad = Entity("(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))");
            int sr = Entity("(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())");
            int close = Entity($"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.E-05),#{mm},'distance_accuracy_value','')");
            int context = Entity($"(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#{close}))GLOBAL_UNIT_ASSIGNED_CONTEXT((#{mm},#{rad},#{sr}))REPRESENTATION_CONTEXT('',''))");
            int origin = Placement(Vec3.Zero, Vec3.UnitZ, Vec3.UnitX);
            var representations = new List<int>();
            if (_items.Count > 0) representations.Add(Entity($"ADVANCED_BREP_SHAPE_REPRESENTATION('',{Refs(new[] { origin }.Concat(_items.Select(i => i.Item)))},#{context})"));
            if (_openShells.Count > 0) representations.Add(Entity($"MANIFOLD_SURFACE_SHAPE_REPRESENTATION('',{Refs(new[] { origin }.Concat(_openShells))},#{context})"));
            foreach (int r in representations) Entity($"SHAPE_DEFINITION_REPRESENTATION(#{shape},#{r})");
            var styled = new List<int>();
            foreach (var group in _items.GroupBy(i => i.Color))
            {
                if (!TryColor(group.Key, out double red, out double green, out double blue)) continue;
                int colour = Entity($"COLOUR_RGB('',{N(red)},{N(green)},{N(blue)})");
                int fill = Entity($"FILL_AREA_STYLE_COLOUR('',#{colour})");
                int area = Entity($"FILL_AREA_STYLE('',(#{fill}))");
                int surface = Entity($"SURFACE_STYLE_FILL_AREA(#{area})");
                int side = Entity($"SURFACE_SIDE_STYLE('',(#{surface}))");
                int usage = Entity($"SURFACE_STYLE_USAGE(.BOTH.,#{side})");
                int style = Entity($"PRESENTATION_STYLE_ASSIGNMENT((#{usage}))");
                styled.AddRange(group.Select(i => Entity($"STYLED_ITEM('colour',(#{style}),#{i.Item})")));
            }

            if (styled.Count > 0) Entity($"MECHANICAL_DESIGN_GEOMETRIC_PRESENTATION_REPRESENTATION('',{Refs(styled)},#{context})");

            using (var w = new StreamWriter(stream, new UTF8Encoding(false), 1 << 16, leaveOpen: true) { NewLine = "\n" })
            {
                w.WriteLine("ISO-10303-21;");
                w.WriteLine("HEADER;");
                w.WriteLine("FILE_DESCRIPTION(('RobotWin Studio model'),'2;1');");
                w.WriteLine($"FILE_NAME({Text(name)},'{DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)}',(''),(''),'RobotWin Studio','RobotWin Studio','');");
                w.WriteLine("FILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));");
                w.WriteLine("ENDSEC;");
                w.WriteLine("DATA;");
                w.Write(_data.ToString());
                w.WriteLine("ENDSEC;");
                w.WriteLine("END-ISO-10303-21;");
            }

            _next = keep;   // the writer can take more and be saved again
            _data.Length = length;
        }

        private static bool TryColor(string? hex, out double r, out double g, out double b)
        {
            r = g = b = 0;
            string h = (hex ?? "").TrimStart('#');
            if (h.Length == 8) h = h.Substring(2);
            if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
            r = (v >> 16 & 255) / 255.0;
            g = (v >> 8 & 255) / 255.0;
            b = (v & 255) / 255.0;
            return true;
        }
    }
}
