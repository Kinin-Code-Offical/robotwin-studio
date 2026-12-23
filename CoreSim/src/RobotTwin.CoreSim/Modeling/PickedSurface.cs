using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>
    /// [analiz-yuzey] Where picked faces are on a part. A face's number says only its place in the mesh's list, and a hole, a
    /// chamfer or a cut gives the faces new numbers: an analysis kept its loads by number and pushed on another surface. Beside
    /// the numbers the pick keeps the faces themselves; when the part is built again its surfaces are looked for where they were,
    /// every piece of them, and one that is not there is said to be lost instead of standing for another.
    /// </summary>
    public sealed class PickedSurface
    {
        /// <summary>The part's shape the numbers are of (a fingerprint of its vertices and faces).</summary>
        public string Shape { get; set; } = string.Empty;

        /// <summary>How that mesh's faces were put together, wherever their corners were: the same after a change of measures alone.</summary>
        public string Order { get; set; } = string.Empty;

        /// <summary>The steps that part was built with, without their measures.</summary>
        public string Steps { get; set; } = string.Empty;

        /// <summary>The numbers this was taken for: others in the list mean the faces were picked again.</summary>
        public string Of { get; set; } = string.Empty;

        /// <summary>The picked faces, in the part's own frame (mm).</summary>
        public MeshData Faces { get; set; } = new MeshData();

        /// <summary>How many of the picked surfaces are not on the part as it is now.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Lost { get; set; }

        /// <summary>Whether each flat surface was picked to its borders: what grows back on it (a slot taken out again) is part of it then.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Whole { get; set; }

        public PickedSurface Clone() => (PickedSurface)MemberwiseClone();   // the packed faces are never changed in place

        /// <summary>
        /// Brings picked face numbers up to date with the part as it is (<paramref name="faces"/> is rewritten in place) and gives
        /// what to keep beside them; null for a list that points nowhere on it.
        /// </summary>
        internal static PickedSurface? Follow(List<int> faces, PickedSurface? was, PolyMesh mesh, MeshMark mark)
        {
            string of = Numbers(faces);
            bool here = faces.Count > 0 && faces.All(f => f >= 0 && f < mesh.Faces.Count);
            if (was == null || was.Of != of) return here ? Take(faces, mesh, mark, of) : null;   // picked now, or a file from before this was kept
            if (was.Shape == mark.Shape)
            {
                if (was.Steps == mark.Steps && was.Order == mark.Order) return was;
                var same = was.Clone();
                same.Steps = mark.Steps;
                same.Order = mark.Order;
                return same;
            }

            var old = was.Faces.ToPolyMesh();
            bool measures = was.Steps == mark.Steps;   // the same steps with other measures
            if (was.Lost == 0 && here && was.Order == mark.Order && (mark.Steps == MeshMark.Baked || (measures && Alike(old, mesh, faces))))
                return Take(faces, mesh, mark, of);

            var found = new Search(old, mesh, measures, was.Whole);
            faces.Clear();
            faces.AddRange(found.Faces);
            of = Numbers(faces);
            if (found.Lost == 0 && (found.Moved || found.Area >= 0.999 * found.WasArea)) return Take(faces, mesh, mark, of);
            // smaller than it was, or gone: what was picked is kept, so it is whole again when the cut is taken back
            return new PickedSurface { Shape = mark.Shape, Order = mark.Order, Steps = mark.Steps, Of = of, Faces = was.Faces, Lost = found.Lost, Whole = was.Whole };
        }

        /// <summary>The surface as a mirror or a turn leaves it, its numbers to be looked for again.</summary>
        internal static PickedSurface Moved(PickedSurface was, Affine by)
        {
            var c = was.Clone();
            c.Faces = MeshData.From(was.Faces.ToPolyMesh().Transform(by));   // Transform turns the loops about when it mirrors
            c.Shape = c.Order = string.Empty;
            return c;
        }

        private static PickedSurface Take(IReadOnlyList<int> faces, PolyMesh mesh, MeshMark mark, string of) =>
            new PickedSurface { Shape = mark.Shape, Order = mark.Order, Steps = mark.Steps, Of = of, Faces = MeshData.From(Extract(mesh, faces)), Whole = ToBorders(mesh, faces) };

        private static double PlaneTolerance(double size) => Math.Max(1e-4, 1e-5 * size);

        /// <summary>The planes of some faces, each once; more than a few mean a curved surface, which has no borders to look for.</summary>
        private static List<(Vec3 Normal, double At)> Planes(PolyMesh mesh, IEnumerable<int> faces, double tol)
        {
            var planes = new List<(Vec3 Normal, double At)>();
            foreach (int f in faces)
            {
                var n = mesh.FaceNormal(f);
                double at = mesh.Vertices[mesh.Faces[f][0]].Dot(n);
                if (planes.Any(p => p.Normal.Dot(n) > 0.9999 && Math.Abs(p.At - at) < tol)) continue;
                planes.Add((n, at));
                if (planes.Count > 12) break;
            }

            return planes;
        }

        private static bool ToBorders(PolyMesh mesh, IReadOnlyList<int> faces)
        {
            double tol = PlaneTolerance(mesh.Bounds.Size.Length);
            var planes = Planes(mesh, faces, tol);
            if (planes.Count > 12) return false;
            var picked = new HashSet<int>(faces);
            return planes.All(p => Flood(mesh, p.Normal, p.At, picked, tol).All(picked.Contains));
        }

        /// <summary>The faces of one plane that hang together with those given, across their edges.</summary>
        private static List<int> Flood(PolyMesh mesh, Vec3 normal, double at, HashSet<int> from, double tol)
        {
            double weld = 0.1 * tol;
            var plane = new List<int>();
            for (int f = 0; f < mesh.Faces.Count; f++)
            {
                var loop = mesh.Faces[f];
                if (Math.Abs(mesh.Vertices[loop[0]].Dot(normal) - at) > tol) continue;
                var n = mesh.FaceNormalRaw(f);
                double round = 0;
                for (int i = 0; i < loop.Length; i++) round += (mesh.Vertices[loop[i]] - mesh.Vertices[loop[(i + 1) % loop.Length]]).Length;
                if (n.Length > 4 * weld * round && n.Dot(normal) > 0.9999 * n.Length) plane.Add(f);   // one with no width joins nothing
            }

            var part = Extract(mesh, plane);
            part.Weld(weld);
            if (part.Faces.Count != plane.Count) return plane.Where(from.Contains).ToList();
            part.FixTJunctions(weld);
            var beside = new List<int>[plane.Count];
            foreach (var kv in part.EdgeFaces())
            {
                for (int i = 1; i < kv.Value.Count; i++)
                {
                    (beside[kv.Value[0]] ??= new List<int>()).Add(kv.Value[i]);
                    (beside[kv.Value[i]] ??= new List<int>()).Add(kv.Value[0]);
                }
            }

            var seen = new bool[plane.Count];
            var next = new Stack<int>(Enumerable.Range(0, plane.Count).Where(i => from.Contains(plane[i])));
            foreach (int i in next) seen[i] = true;
            while (next.Count > 0)
            {
                foreach (int j in beside[next.Pop()] ?? Enumerable.Empty<int>())
                {
                    if (seen[j]) continue;
                    seen[j] = true;
                    next.Push(j);
                }
            }

            return Enumerable.Range(0, plane.Count).Where(i => seen[i]).Select(i => plane[i]).ToList();
        }

        private static string Numbers(IReadOnlyList<int> faces)
        {
            ulong h = MeshMark.Seed;
            foreach (int f in faces) h = MeshMark.Mix(h, (ulong)(uint)f);
            return faces.Count.ToString(CultureInfo.InvariantCulture) + ":" + h.ToString("x16", CultureInfo.InvariantCulture);
        }

        /// <summary>Whether each face still looks about the way it did: the same steps can put the faces in another order.</summary>
        private static bool Alike(PolyMesh old, PolyMesh mesh, IReadOnlyList<int> faces)
        {
            if (old.Faces.Count != faces.Count) return false;
            for (int i = 0; i < faces.Count; i++)
            {
                Vec3 a = old.FaceNormalRaw(i), b = mesh.FaceNormalRaw(faces[i]);
                double l = a.Length * b.Length;
                if (l > 1e-12 && a.Dot(b) < 0.7 * l) return false;
            }

            return true;
        }

        /// <summary>The faces alone, in their order, with only the corners they use.</summary>
        internal static PolyMesh Extract(PolyMesh mesh, IReadOnlyList<int> faces)
        {
            var part = new PolyMesh();
            var at = new Dictionary<int, int>();
            foreach (int f in faces)
            {
                var from = mesh.Faces[f];
                var loop = new int[from.Length];
                for (int i = 0; i < from.Length; i++)
                    if (!at.TryGetValue(from[i], out loop[i])) at[from[i]] = loop[i] = part.AddVertex(mesh.Vertices[from[i]]);
                part.Faces.Add(loop);
            }

            return part;
        }

        /// <summary>The picked surfaces looked for on the part as it is.</summary>
        private sealed class Search
        {
            private const double SmoothAngle = 30 * Math.PI / 180;   // faces meeting at less are one surface (as a bevel's sharp edges)

            private readonly List<Patch> _old = new List<Patch>();
            private readonly double[] _groupArea, _groupFound, _groupMerged;
            private readonly Func<Vec3, (double U, double V)> _flat;
            private readonly NearGrid _near;

            public List<int> Faces { get; } = new List<int>();
            public int Lost { get; }

            /// <summary>Whether one was found further along, where a change of measures took it: where it was says nothing any more.</summary>
            public bool Moved { get; private set; }

            public double Area { get; private set; }
            public double WasArea { get; }

            public Search(PolyMesh was, PolyMesh mesh, bool measures, bool whole)
            {
                double size = Math.Max(was.Bounds.Size.Length, mesh.IsEmpty ? 0 : mesh.Bounds.Size.Length);
                double tol = PlaneTolerance(size);
                was.Weld(Math.Max(1e-6, 1e-6 * size));   // a cut before leaves corners apart: neighbours are to be seen as such
                was.FixTJunctions(Math.Max(1e-6, 1e-6 * size));
                for (int f = 0; f < was.Faces.Count; f++) _old.Add(new Patch(was.FacePoints(f), tol));
                int groups = Group(was);
                _groupArea = new double[groups];
                _groupFound = new double[groups];
                _groupMerged = new double[groups];
                foreach (var p in _old) _groupArea[p.Group] += p.Area;
                WasArea = _groupArea.Sum();

                var box = was.Bounds;
                var s = box.Size;
                // the old faces by their place on the two axes they spread the most along
                _flat = s.X <= s.Y && s.X <= s.Z ? p => (p.Y, p.Z) : s.Y <= s.Z ? p => (p.X, p.Z) : (Func<Vec3, (double, double)>)(p => (p.X, p.Y));
                _near = new NearGrid(_old.Count, i =>
                {
                    var (u0, v0) = _flat(_old[i].Min);
                    var (u1, v1) = _flat(_old[i].Max);
                    double r = _old[i].Reach;
                    return (u0 - r, v0 - r, u1 + r, v1 + r);
                });

                double reach = _old.Count == 0 ? 0 : _old.Max(p => p.Reach);
                InPlace(mesh, box, reach);
                var lost = Enumerable.Range(0, groups).Where(g => _groupArea[g] > 0 && (_groupFound[g] < 0.02 * _groupArea[g] || _groupMerged[g] > 0.1 * _groupArea[g])).ToList();
                if (measures && lost.Count > 0) lost.RemoveAll(g => MovedAlong(mesh, g, tol));
                Lost = lost.Count;
                if (whole && Faces.Count > 0) Grow(mesh, tol);
                var once = Faces.Distinct().OrderBy(f => f).ToList();
                Faces.Clear();
                Faces.AddRange(once);
            }

            /// <summary>Faces where the picked ones were: more than half of each on them.</summary>
            private void InPlace(PolyMesh mesh, Aabb box, double reach)
            {
                var room = new Vec3(reach, reach, reach);
                Vec3 lo = box.Min - room, hi = box.Max + room;
                var near = new List<int>();
                for (int f = 0; f < mesh.Faces.Count; f++)
                {
                    Vec3 a = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), b = -a;
                    foreach (int i in mesh.Faces[f])
                    {
                        a = Vec3.Min(a, mesh.Vertices[i]);
                        b = Vec3.Max(b, mesh.Vertices[i]);
                    }

                    if (a.X <= hi.X && b.X >= lo.X && a.Y <= hi.Y && b.Y >= lo.Y && a.Z <= hi.Z && b.Z >= lo.Z) near.Add(f);
                }

                var hits = new double[_groupArea.Length];
                foreach (var (face, normal, points) in Samples(mesh, near))
                {
                    Array.Clear(hits, 0, hits.Length);
                    double area = 0, on = 0;
                    foreach (var (p, w) in points)
                    {
                        area += w;
                        int hit = On(p, normal);
                        if (hit < 0) continue;
                        on += w;
                        hits[_old[hit].Group] += w;
                    }

                    if (!(on > 0)) continue;
                    bool taken = on > 0.5 * area;
                    if (taken)
                    {
                        Faces.Add(face);
                        Area += area;
                    }

                    var into = taken ? _groupFound : _groupMerged;
                    for (int g = 0; g < hits.Length; g++) into[g] += hits[g];
                }
            }

            /// <summary>What a flat surface picked to its borders has got back beside what was found of it, unless that is more than it was.</summary>
            private void Grow(PolyMesh mesh, double tol)
            {
                foreach (var (normal, at) in Planes(mesh, Faces, tol))
                {
                    var mine = new HashSet<int>(Faces);
                    var all = Flood(mesh, normal, at, mine, tol);
                    var added = all.Where(f => !mine.Contains(f)).ToList();
                    double had = _old.Where(p => p.Normal.Dot(normal) > 0.9999 && Math.Abs(p.Point.Dot(normal) - at) < 2 * tol).Sum(p => p.Area), more = added.Sum(mesh.FaceArea);
                    if (added.Count == 0 || more > had) continue;
                    Faces.AddRange(added);
                    Area += more;
                }
            }

            private int On(Vec3 p, Vec3 normal)
            {
                var (u, v) = _flat(p);
                foreach (int i in _near.Near(u, v, u, v))
                    if (_old[i].Holds(p, normal)) return i;
                return -1;
            }

            /// <summary>
            /// A flat surface that a change of measures moved along its own normal (a longer part's end): the one plane facing the same
            /// way whose faces lie over the old ones and cover them.
            /// </summary>
            private bool MovedAlong(PolyMesh mesh, int group, double tol)
            {
                var mine = _old.Where(p => p.Group == group).ToList();
                var n = mine.OrderByDescending(p => p.Area).First().Normal;
                if (mine.Any(p => p.Normal.Dot(n) < 0.9999)) return false;
                double was = mine[0].Point.Dot(n);
                var facing = Enumerable.Range(0, mesh.Faces.Count).Where(f => mesh.FaceNormal(f).Dot(n) > 0.9999).ToList();
                var planes = new List<(double At, double On, double All, List<int> Faces)>();
                foreach (var (face, _, points) in Samples(mesh, facing))
                {
                    double at = mesh.Vertices[mesh.Faces[face][0]].Dot(n), area = 0, on = 0;
                    foreach (var (p, w) in points)
                    {
                        area += w;
                        var q = p + n * (was - p.Dot(n));
                        if (mine.Any(m => m.Holds(q, n))) on += w;
                    }

                    if (!(on > 0.5 * area)) continue;
                    int k = planes.FindIndex(x => Math.Abs(x.At - at) < tol);
                    if (k < 0) planes.Add((at, on, area, new List<int> { face }));
                    else
                    {
                        planes[k].Faces.Add(face);
                        planes[k] = (planes[k].At, planes[k].On + on, planes[k].All + area, planes[k].Faces);
                    }
                }

                var fit = planes.Where(x => x.On > 0.8 * _groupArea[group]).ToList();
                if (fit.Count != 1) return false;
                Faces.AddRange(fit[0].Faces);
                Area += fit[0].All;
                Moved = true;
                return true;
            }

            /// <summary>Each face's direction and points spread over it with the area each stands for.</summary>
            private static IEnumerable<(int Face, Vec3 Normal, List<(Vec3 P, double W)> Points)> Samples(PolyMesh mesh, List<int> faces)
            {
                var part = Extract(mesh, faces);
                var tri = part.Triangulate(out var of);
                for (int t = 0; t < of.Length;)
                {
                    int face = of[t], end = t;
                    while (end < of.Length && of[end] == face) end++;
                    int k = Math.Max(2, Math.Min(8, (int)Math.Ceiling(Math.Sqrt(64.0 / (end - t)))));
                    var points = new List<(Vec3, double)>((end - t) * k * k);
                    for (; t < end; t++)
                    {
                        var (a, b, c) = tri.Triangle(t);
                        double w = (b - a).Cross(c - a).Length / 2 / (k * k);
                        if (!(w > 0)) continue;
                        Vec3 du = (b - a) / k, dv = (c - a) / k;
                        for (int i = 0; i < k; i++)
                        {
                            for (int j = 0; i + j < k; j++)
                            {
                                points.Add((a + du * (i + 1 / 3.0) + dv * (j + 1 / 3.0), w));
                                if (i + j < k - 1) points.Add((a + du * (i + 2 / 3.0) + dv * (j + 2 / 3.0), w));
                            }
                        }
                    }

                    if (points.Count > 0) yield return (faces[face], part.FaceNormal(face), points);
                }
            }

            /// <summary>The picked faces that are one surface (flat, or turning smoothly), and how far a curved one's facets leave its true wall.</summary>
            private int Group(PolyMesh was)
            {
                var root = Enumerable.Range(0, _old.Count).ToArray();
                int Root(int i)
                {
                    while (root[i] != i) i = root[i] = root[root[i]];
                    return i;
                }

                foreach (var kv in was.EdgeFaces())
                {
                    var (ea, eb) = PolyMesh.EdgeOf(kv.Key);
                    Vec3 p = was.Vertices[ea], along = (was.Vertices[eb] - p).Normalized();
                    for (int i = 1; i < kv.Value.Count; i++)
                    {
                        Patch a = _old[kv.Value[0]], b = _old[kv.Value[i]];
                        double turn = Math.Acos(Math.Max(-1, Math.Min(1, a.Normal.Dot(b.Normal))));
                        if (turn > SmoothAngle) continue;
                        root[Root(kv.Value[i])] = Root(kv.Value[0]);
                        if (turn < 1e-3) continue;
                        // a chord w wide that turns by θ leaves its arc by w/2·tan(θ/4); facets twice as coarse leave it four times that
                        double sag = 2 * Math.Min(a.Width(p, along), b.Width(p, along)) * Math.Tan(turn / 4);
                        a.Curve(sag, 2 * turn);
                        b.Curve(sag, 2 * turn);
                    }
                }

                var number = new Dictionary<int, int>();
                for (int i = 0; i < _old.Count; i++)
                {
                    int r = Root(i);
                    if (!number.TryGetValue(r, out int g)) number[r] = g = number.Count;
                    _old[i].Group = g;
                }

                return number.Count;
            }
        }

        /// <summary>One picked face where it was.</summary>
        private sealed class Patch
        {
            private readonly Vec3[] _loop;
            private readonly double[] _u, _v;
            private readonly int _drop;
            private double _near, _cos = Math.Cos(Math.PI / 180);

            public Patch(Vec3[] loop, double tol)
            {
                _loop = loop;
                _near = tol;
                var raw = PolyMesh.NewellNormal(loop);
                Area = raw.Length / 2;
                Normal = Area > 0 ? raw.Normalized() : Vec3.UnitZ;
                var box = Aabb.FromPoints(loop);
                Min = box.Min;
                Max = box.Max;
                double x = Math.Abs(Normal.X), y = Math.Abs(Normal.Y), z = Math.Abs(Normal.Z);
                _drop = x >= y && x >= z ? 0 : y >= z ? 1 : 2;
                _u = loop.Select(U).ToArray();
                _v = loop.Select(V).ToArray();
            }

            public Vec3 Normal { get; }
            public Vec3 Point => _loop[0];
            public Vec3 Min { get; }
            public Vec3 Max { get; }
            public double Area { get; }
            public int Group { get; set; }

            /// <summary>How far from the face a point may lie and still be on it.</summary>
            public double Reach => _near;

            private double U(Vec3 p) => _drop == 0 ? p.Y : p.X;
            private double V(Vec3 p) => _drop == 2 ? p.Y : p.Z;

            public void Curve(double sag, double turn)
            {
                _near = Math.Max(_near, sag);
                _cos = Math.Min(_cos, Math.Cos(Math.Min(turn, Math.PI / 4)));
            }

            /// <summary>How far the face goes from an edge of its own.</summary>
            public double Width(Vec3 p, Vec3 along) => _loop.Max(q => ((q - p) - along * (q - p).Dot(along)).Length);

            public bool Holds(Vec3 p, Vec3 normal)
            {
                if (normal.Dot(Normal) < _cos || Math.Abs((p - _loop[0]).Dot(Normal)) > _near) return false;
                double u = U(p), v = V(p);
                bool inside = false;
                for (int i = 0, j = _u.Length - 1; i < _u.Length; j = i++)
                    if (_v[i] > v != _v[j] > v && u < (_u[j] - _u[i]) * (v - _v[i]) / (_v[j] - _v[i]) + _u[i]) inside = !inside;
                if (inside) return true;
                for (int i = 0, j = _u.Length - 1; i < _u.Length; j = i++)
                {
                    double du = _u[j] - _u[i], dv = _v[j] - _v[i], l = du * du + dv * dv;
                    double t = l > 0 ? Math.Max(0, Math.Min(1, ((u - _u[i]) * du + (v - _v[i]) * dv) / l)) : 0;
                    double eu = _u[i] + t * du - u, ev = _v[i] + t * dv - v;
                    if (eu * eu + ev * ev <= _near * _near) return true;
                }

                return false;
            }
        }
    }

    /// <summary>[analiz-yuzey] A built part's fingerprints: its shape, how its faces are put together, and the steps it was built with.</summary>
    internal readonly struct MeshMark
    {
        public const ulong Seed = 14695981039346656037UL;

        /// <summary>A part that is one mesh with no steps on it: nothing puts its faces in another order by itself.</summary>
        public const string Baked = "mesh";

        public readonly string Shape, Order, Steps;

        public MeshMark(ModelObject o, PolyMesh mesh)
        {
            ulong at = Mix(Seed, (ulong)mesh.Vertices.Count), order = Mix(Seed, (ulong)mesh.Faces.Count);
            foreach (var v in mesh.Vertices)
                at = Mix(Mix(Mix(at, Bits(v.X)), Bits(v.Y)), Bits(v.Z));
            foreach (var f in mesh.Faces)
            {
                // a mirror runs each face the other way round: the order of its corners is left out of how the faces are put together
                ulong sum = 0, square = 0;
                foreach (int i in f)
                {
                    at = Mix(at, (ulong)i);
                    sum += (ulong)i;
                    square += (ulong)i * (ulong)i;
                }

                at = Mix(at, ulong.MaxValue);
                order = Mix(Mix(Mix(order, (ulong)f.Length), sum), square);
            }

            Shape = at.ToString("x16", CultureInfo.InvariantCulture);
            Order = order.ToString("x16", CultureInfo.InvariantCulture);
            Steps = StepsOf(o);
        }

        private static ulong Bits(double d) => d == 0 ? 0 : (ulong)BitConverter.DoubleToInt64Bits(d);   // -0 is 0

        public static ulong Mix(ulong h, ulong x)
        {
            h = (h ^ x) * 1099511628211UL;
            return h ^ (h >> 29);
        }

        private static string StepsOf(ModelObject o)
        {
            var features = o.AppliedFeatures;
            if (o.Primitive == null && features.Count == 0) return Baked;
            var text = new System.Text.StringBuilder();
            text.Append(o.Primitive is { } p ? p.Kind + "/" + p.Template : Baked);
            foreach (var f in features)
            {
                if (f.Suppressed) continue;
                text.Append(';').Append(f.Kind).Append('#').Append(f.Id).Append(f.OnFace ? 'f' : ' ').Append(f.Through ? 't' : ' ');
                if (f.Primitive is { } tool) text.Append(tool.Kind).Append('/').Append(tool.Template);
                if (f.Kind == FeatureKind.Bevel) text.Append(f.Segments).Append(f.EdgeRule);
                // which edges: a chamfer moved to another one is not the same step with another measure
                if (f.Edges != null)
                    foreach (double v in f.Edges) text.Append(',').Append(v.ToString("0.###", CultureInfo.InvariantCulture));
            }

            ulong h = Seed;
            foreach (char c in text.ToString()) h = Mix(h, c);
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }
    }
}
