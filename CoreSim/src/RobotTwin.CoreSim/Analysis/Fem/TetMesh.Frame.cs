using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [ag-cerceve] The grid laid to the part: its lines on the part's flat faces (a step, a bracket's inner side, a pocket's
    /// floor), so they are meshed where they are instead of cells cut by them being pulled onto them; and the grid turned to
    /// the part's own flats where those lie askew, so a part answers alike however it is turned. A bracket whose steps fell between the
    /// lines moved 9 % more or less as it was shifted; a box turned 35° gave twice the straight one's work on an elastic pad.
    /// </summary>
    public sealed partial class TetMesh
    {
        /// <summary>[ag-cerceve] Flat faces nearer to each other than this share of a cell share a line (the larger one's); what is thinner is the thin walls' (TetMesh.Thin.cs).</summary>
        private const double NearestLines = 0.3;

        /// <summary>The size a distance counts as on the surface by: a cell's middle there belongs to neither side by rounding.</summary>
        private static bool Inside(Solid solid, Vec3 p, double h) => solid.Distance(p) < -1e-7 * h;

        /// <summary>An axis' lines: from <paramref name="lo"/> to <paramref name="hi"/> with one on each flat, the cells between them as near <paramref name="h"/> as goes.</summary>
        private static double[] LinesOn(double lo, double hi, double h, List<(double At, double Area)> flats)
        {
            var on = new List<double> { lo, hi };
            flats.Sort((a, b) => a.Area != b.Area ? b.Area.CompareTo(a.Area) : a.At.CompareTo(b.At));
            foreach (var (at, _) in flats)
            {
                if (on.Count > 48) break;
                if (on.Exists(x => Math.Abs(x - at) < NearestLines * h) || at < lo || at > hi) continue;
                on.Add(at);
            }

            if (on.Count == 2)
            {
                int n = Math.Max(1, (int)Math.Round((hi - lo) / h));
                return Lines(lo, (hi - lo) / n, n);
            }

            on.Sort();
            var l = new List<double> { lo };
            for (int s = 0; s + 1 < on.Count; s++)
            {
                int n = Math.Max(1, (int)Math.Round((on[s + 1] - on[s]) / h));
                for (int i = 1; i < n; i++) l.Add(on[s] + (on[s + 1] - on[s]) * i / n);
                l.Add(on[s + 1]);
            }

            return l.ToArray();
        }

        private static List<(double At, double Area)> FlatsAlong(Solid solid, int axis, double h)
        {
            var list = new List<(double, double)>();
            foreach (var f in solid.Flats)
                if (f.Axis == axis && f.Area > 0.5 * h * h) list.Add((f.At, f.Area));
            return list;
        }

        /// <summary>
        /// [ag-kenar] The boundary nodes where a flat face of the part on a grid line (or two of them, at a corner) ends at a side
        /// wall: the faces' outward normals and the way the wall lies. Such a node inside a round face's rim is on the surface already (the face's), so moved
        /// to the nearest place of the surface it stayed, and the rim was left notched: a tube's end lost a tenth of its area.
        /// </summary>
        private Dictionary<int, (List<Vec3> Out, Vec3 Side)> Rims(Solid solid)
        {
            var rims = new Dictionary<int, (List<Vec3> Out, Vec3 Side)>();
            if (solid.Flats.Count == 0) return rims;
            var b = solid.Bounds;
            double near = 1e-6 * b.Size.Length;
            var looks = Looks();
            foreach (var kv in looks)
            {
                if (kv.Value.Count < 2) continue;
                var p = Nodes[kv.Key];
                var all = Vec3.Zero;
                foreach (var v in kv.Value) all += v;
                var outward = new List<Vec3>();
                foreach (var (axis, at, _) in solid.Flats)
                {
                    if (Math.Abs((axis == 0 ? p.X : axis == 1 ? p.Y : p.Z) - at) > near) continue;
                    var along = axis == 0 ? Vec3.UnitX : axis == 1 ? Vec3.UnitY : Vec3.UnitZ;
                    var caps = kv.Value.FindAll(v => Math.Abs(v.Dot(along)) > 0.9);
                    if (caps.Count != 1) continue;   // both ways: an inside corner's, or a wall one cell thin
                    var cap = along * Math.Sign(caps[0].Dot(along));
                    if (outward.Exists(v => v.Dot(cap) > 0.9)) continue;
                    // the face is there, not only its plane carried on (a round wall's facets have planes too)
                    var back = all - along * all.Dot(along);
                    if (back.Length < 0.5 || Math.Abs(solid.Distance(p - back.Normalized() * (0.3 * ElementSize))) > 1e-3 * ElementSize) continue;
                    outward.Add(cap);
                }

                if (outward.Count == 0 || outward.Count == 3) continue;
                var side = Vec3.Zero;
                foreach (var v in kv.Value)
                {
                    if (outward.Exists(o => o.Dot(v) > 0.9)) continue;
                    var w = v;
                    foreach (var o in outward) w -= o * w.Dot(o);
                    if (w.Length > 0.5) side += w.Normalized();
                }

                if (side.Length > 0.5) rims[kv.Key] = (outward, side.Normalized());
            }

            return rims;
        }

        /// <summary>The way each boundary node's faces look, together.</summary>
        private Dictionary<int, Vec3> Sides()
        {
            var sides = new Dictionary<int, Vec3>();
            foreach (var kv in Looks())
            {
                var sum = Vec3.Zero;
                foreach (var v in kv.Value) sum += v;
                if (sum.Length > 0.3) sides[kv.Key] = sum.Normalized();
            }

            return sides;
        }

        /// <summary>
        /// The place of the surface a wall's node belongs on: the nearest one, unless that lies across the way the node's faces look.
        /// A step of a round wall just under its flat end is nearer to the end than to the wall: it was pulled to the end, could
        /// not go, and left a dent.
        /// </summary>
        private Vec3 Onto(Solid solid, int n, Dictionary<int, Vec3> sides, double h)
        {
            var p = Nodes[n];
            var target = solid.Project(p, h);
            var move = target - p;
            if (move.Length < 1e-6 * h || !sides.TryGetValue(n, out var side) || Math.Abs(move.Dot(side)) > 0.5 * move.Length) return target;
            return RimAt(solid, p, new List<Vec3>(), side, h) ?? target;
        }

        /// <summary>The place of the flat faces' edge nearest to a node on their planes: the wall found just under the faces, along them; null when there is none within a cell and a half.</summary>
        private static Vec3? RimAt(Solid solid, Vec3 p, List<Vec3> outward, Vec3 side, double h)
        {
            double deep = 1e-5 * h, reach = 1.5 * h;   // hardly under them: a round wall met lower down lies elsewhere than at the face
            var under = p;
            foreach (var o in outward) under -= o * deep;
            Vec3 On(Vec3 q)
            {
                // back on the faces' planes exactly
                foreach (var o in outward) q += o * (p - q).Dot(o);
                return q;
            }

            var way = side;
            var found = under;
            for (int pass = 0; pass < 3; pass++)
            {
                // where the wall is along the way, out of the part or back into it
                bool inside = solid.Distance(under) < 0;
                double from = 0, to = double.NaN, step = reach / 12;
                for (int i = 1; i <= 12; i++)
                {
                    double t = (inside ? i : -i) * step;
                    if (solid.Distance(under + way * t) < 0 == inside)
                    {
                        from = t;
                        continue;
                    }

                    to = t;
                    break;
                }

                if (double.IsNaN(to)) return pass == 0 ? (Vec3?)null : On(found);
                for (int i = 0; i < 40; i++)
                {
                    double mid = (from + to) / 2;
                    if (solid.Distance(under + way * mid) < 0 == inside) from = mid;
                    else to = mid;
                }

                found = under + way * ((from + to) / 2);
                // the wall's own way there, seen from outside it, where the face is farther than the wall
                var n = solid.Gradient(found + way * (0.01 * h), 0.002 * h);
                foreach (var o in outward) n -= o * n.Dot(o);
                if (n.Length < 0.3) break;
                n = n.Normalized();
                if (n.Dot(way) > 1 - 1e-9 || n.Dot(way) < 0.3) break;
                way = n;
            }

            return On(found);
        }

        /// <summary>
        /// [ag-kenar] The boundary nodes the snapping left off the surface, all moved onto it together, and the elements that lie flat
        /// against it then taken off: where three of an element's corners are on a round wall already the fourth can only
        /// join them by flattening it (a corner of the cells' staircase standing out, or the step beside one). Only an element
        /// on the surface with all its corners and its middle goes, so a wall one element thick stays whole; a node another
        /// element would not survive goes back. False when no node got there.
        /// </summary>
        private bool Peel(Solid solid)
        {
            double h = ElementSize;
            var boundary = new HashSet<int>();
            foreach (var (e, f) in BoundaryFaces())
                foreach (int c in Faces[f]) boundary.Add(Elements[e][c]);
            var incident = new Dictionary<int, List<int>>();
            for (int e = 0; e < Elements.Count; e++)
                foreach (int n in Elements[e])
                    if (boundary.Contains(n))
                    {
                        if (!incident.TryGetValue(n, out var list)) incident[n] = list = new List<int>();
                        list.Add(e);
                    }

            var rims = Rims(solid);
            var sides = Sides();
            var was = new Dictionary<int, Vec3>();
            var belong = Belong(solid, _unsnapped, rims, sides, h);
            for (int i = 0; i < belong.Length; i++)
            {
                int n = _unsnapped[i];
                var p = Nodes[n];
                if ((belong[i] - p).Length > 1.5 * h || Math.Abs(solid.Distance(belong[i])) > 1e-3 * h) continue;
                was[n] = p;
                Nodes[n] = belong[i];
            }

            var off = new HashSet<int>();
            while (was.Count > 0)
            {
                off.Clear();
                var back = new HashSet<int>();
                var held = new List<int>();
                var seen = new HashSet<int>();
                var poor = new List<int>();
                foreach (int n in was.Keys)
                    foreach (int e in incident[n])
                        if (seen.Add(e) && !(Vol(e) > 0 && ScaledJacobian(e) >= _sound)) poor.Add(e);
                var flat = new bool[poor.Count];
                Each(flat.Length, i =>
                {
                    var el = Elements[poor[i]];
                    foreach (int c in el)
                        if (!boundary.Contains(c)) return;
                    double size = double.MaxValue;   // the cells are finer round a hole: its own size, not the mesh's
                    for (int k = 0; k < 6; k++) size = Math.Min(size, Math.Max((Nodes[el[Edges[k, 0]]] - Nodes[el[Edges[k, 1]]]).Length, 1e-3 * h));
                    if (!(solid.Distance((Nodes[el[0]] + Nodes[el[1]] + Nodes[el[2]] + Nodes[el[3]]) * 0.25) > -0.08 * size)) return;
                    foreach (int c in el)
                        if (!(Math.Abs(solid.Distance(Nodes[c])) < 0.05 * size)) return;
                    flat[i] = true;
                });
                for (int i = 0; i < flat.Length; i++)
                    if (flat[i]) off.Add(poor[i]);
                    else held.Add(poor[i]);

                if (held.Count == 0) break;

                // of an element's nodes only the one most of them stand against goes back
                var against = new Dictionary<int, int>();
                foreach (int e in held)
                    foreach (int c in Elements[e])
                        if (was.ContainsKey(c)) against[c] = against.TryGetValue(c, out int k) ? k + 1 : 1;
                foreach (int e in held)
                {
                    int most = -1;
                    foreach (int c in Elements[e])
                        if (against.TryGetValue(c, out int k) && (most < 0 || k > against[most] || k == against[most] && c < most)) most = c;
                    if (most >= 0) back.Add(most);
                }

                foreach (int n in back)
                {
                    Nodes[n] = was[n];
                    was.Remove(n);
                }
            }

            if (was.Count == 0 || off.Count >= Elements.Count) return false;
            if (off.Count == 0) return true;
            if (!Whole(off))
            {
                foreach (var kv in was) Nodes[kv.Key] = kv.Value;
                return false;
            }

            Drop(off);
            return true;
        }

        /// <summary>
        /// [ag-kenar] The boundary nodes still off the surface, each made one with a neighbour on it: the two corners of a step
        /// in the cells' staircase come to the same place of a round wall, and no element fits between them. The neighbour lies on
        /// the same wall (and on the same flat faces, if the node is on their edge), and every element that takes it in the
        /// node's stead must stay sound. False when none was joined.
        /// </summary>
        private bool Join(Solid solid)
        {
            double h = ElementSize;
            var looks = Looks();
            var rims = Rims(solid);
            var sides = Sides();
            var incident = new Dictionary<int, HashSet<int>>();
            for (int e = 0; e < Elements.Count; e++)
                foreach (int n in Elements[e])
                {
                    if (!incident.TryGetValue(n, out var list)) incident[n] = list = new HashSet<int>();
                    list.Add(e);
                }

            var before = Elements.ConvertAll(el => (int[])el.Clone()).ToArray();
            var gone = new HashSet<int>();
            var stuck = new HashSet<int>(_unsnapped);
            var belong = Belong(solid, _unsnapped, rims, sides, h);
            var ways = new Vec3[belong.Length];
            Each(ways.Length, i => ways[i] = solid.Gradient(belong[i], 1e-3 * h));
            for (int i = 0; i < belong.Length; i++)
            {
                int n = _unsnapped[i];
                var p = Nodes[n];
                bool rim = rims.TryGetValue(n, out var edge);
                Vec3 target = belong[i], way = ways[i];
                var near = new SortedSet<int>();
                foreach (int e in incident[n])
                    foreach (int m in Elements[e])
                        if (m != n && looks.ContainsKey(m) && !stuck.Contains(m)) near.Add(m);
                var order = new List<int>(near);
                order.Sort((a, b) =>
                {
                    int c = (Nodes[a] - target).LengthSquared.CompareTo((Nodes[b] - target).LengthSquared);
                    return c != 0 ? c : a.CompareTo(b);
                });
                foreach (int m in order)
                {
                    if (Math.Abs(solid.Distance(Nodes[m])) > 0.02 * h || (Nodes[m] - target).Length > 0.8 * h) continue;
                    if (rim)
                    {
                        // along the same edge: on every flat face the node is on
                        bool same = rims.TryGetValue(m, out var other);
                        if (same)
                            foreach (var o in edge.Out) same &= Math.Abs((Nodes[m] - p).Dot(o)) < 1e-6 * h && other.Out.Exists(v => v.Dot(o) > 0.9);
                        if (!same || other.Side.Dot(edge.Side) < 0.3) continue;
                    }
                    else if (way.Dot(rims.TryGetValue(m, out var there) ? there.Side : solid.Gradient(Nodes[m], 1e-3 * h)) < 0.3) continue;   // a thin wall's other side

                    var take = new List<int>();
                    bool sound = true;
                    foreach (int e in incident[n])
                    {
                        var el = Elements[e];
                        if (Array.IndexOf(el, m) >= 0) continue;
                        int k = Array.IndexOf(el, n);
                        el[k] = m;
                        double v = Vol(e), j = ScaledJacobian(e);
                        el[k] = n;
                        if (!(v > 0) || j < _sound)
                        {
                            sound = false;
                            break;
                        }

                        take.Add(e);
                    }

                    if (!sound || Bares(solid, n, m, incident) || !Closes(n, m, take, incident)) continue;
                    foreach (int e in new List<int>(incident[n]))
                    {
                        if (take.Contains(e))
                        {
                            Elements[e][Array.IndexOf(Elements[e], n)] = m;
                            incident[m].Add(e);
                        }
                        else
                        {
                            gone.Add(e);
                            foreach (int c in Elements[e])
                                if (c != n) incident[c].Remove(e);
                        }
                    }

                    incident[n].Clear();
                    break;
                }
            }

            if (gone.Count == 0) return false;
            if (!Whole(gone))
            {
                for (int e = 0; e < before.Length; e++) Elements[e] = before[e];
                return false;
            }

            Drop(gone);
            return true;
        }

        /// <summary>One node put in another's stead would leave the wall with a face that cuts into the part: a thin wall's inner nodes lie on its flat ends, so they count as on the surface.</summary>
        private bool Bares(Solid solid, int n, int m, Dictionary<int, HashSet<int>> incident)
        {
            bool Outer(int e, int a, int b, int c)
            {
                foreach (int o in incident[a])
                    if (o != e && Array.IndexOf(Elements[o], b) >= 0 && Array.IndexOf(Elements[o], c) >= 0) return false;
                return true;
            }

            foreach (int e in incident[n])
            {
                var el = Elements[e];
                if (Array.IndexOf(el, m) < 0) continue;
                int x = -1, y = -1;
                foreach (int c in el)
                    if (c != n && c != m) (x, y) = (c, x);
                if (Outer(e, n, x, y) == Outer(e, m, x, y)) continue;
                var middle = (Nodes[m] + Nodes[x] + Nodes[y]) / 3;
                double size = Math.Max((Nodes[m] - Nodes[x]).Length, Math.Max((Nodes[m] - Nodes[y]).Length, (Nodes[x] - Nodes[y]).Length));
                if (solid.Distance(middle) < -0.08 * size) return true;
            }

            return false;
        }

        /// <summary>With one node put in another's stead no face is shared by more than two elements, and no element comes twice.</summary>
        private bool Closes(int n, int m, List<int> take, Dictionary<int, HashSet<int>> incident)
        {
            var count = new Dictionary<long, int>();
            bool Put(int[] el, int from, int to)
            {
                foreach (var f in Faces)
                {
                    int a = el[f[0]] == from ? to : el[f[0]], b = el[f[1]] == from ? to : el[f[1]], c = el[f[2]] == from ? to : el[f[2]];
                    if (a != m && b != m && c != m) continue;
                    long key = FaceKey(a, b, c);
                    count[key] = count.TryGetValue(key, out int k) ? k + 1 : 1;
                    if (count[key] > 2) return false;
                }

                return true;
            }

            foreach (int e in take)
                if (!Put(Elements[e], n, m)) return false;
            foreach (int e in incident[m])
                if (Array.IndexOf(Elements[e], n) < 0 && !Put(Elements[e], -1, -1)) return false;
            return true;
        }

        /// <summary>[ag-kenar] The scaled Jacobian under which an element's nodes are moved to better it once the surface is made.</summary>
        private const double SmoothUnder = 0.3;

        /// <summary>
        /// [ag-kenar] The elements the snapping squashed given room: their nodes moved towards their neighbours' middle where that
        /// betters the worst element at them, the inner ones freely, those on the surface along it (a face's edge along the
        /// edge, a corner not at all).
        /// </summary>
        private void Smooth(Solid solid)
        {
            double h = ElementSize;
            var looks = Looks();
            var incident = new List<int>[Nodes.Count];
            for (int e = 0; e < Elements.Count; e++)
                foreach (int n in Elements[e]) (incident[n] ??= new List<int>()).Add(e);
            var rims = Rims(solid);
            double Worst(int n)
            {
                double w = double.MaxValue;
                foreach (int e in incident[n]) w = Math.Min(w, Vol(e) <= 0 ? -1 : ScaledJacobian(e));
                return w;
            }

            double under = Math.Min(SmoothUnder, 1.6 * _sound);   // slender cells that nothing squashed stay as they are
            if (_sound >= SnapQuality) under = SmoothUnder;
            for (int pass = 0; pass < 8; pass++)
            {
                bool moved = false;
                for (int n = 0; n < Nodes.Count; n++)
                {
                    if (incident[n] == null) continue;
                    double before = Worst(n);
                    if (before >= under) continue;
                    bool outer = looks.TryGetValue(n, out var faces), rim = rims.TryGetValue(n, out var edge);
                    if (outer && !rim && Sharp(faces!) || rim && edge.Out.Count > 1) continue;
                    var p = Nodes[n];
                    var sum = Vec3.Zero;
                    int count = 0;
                    foreach (int e in incident[n])
                        foreach (int o in Elements[e])
                            if (o != n && (!outer || looks.ContainsKey(o)) && (!rim || rims.ContainsKey(o)))
                            {
                                sum += Nodes[o];
                                count++;
                            }

                    if (count == 0) continue;
                    foreach (double f in new[] { 0.5, 0.25, 0.1 })
                    {
                        var q = p + (sum / count - p) * f;
                        if (rim)
                        {
                            foreach (var o in edge.Out) q += o * (p - q).Dot(o);
                            if (!(RimAt(solid, q, edge.Out, edge.Side, h) is { } on)) continue;
                            q = on;
                        }
                        else if (outer)
                        {
                            foreach (var o in faces!) q += o * (p - q).Dot(o);
                            q = solid.Project(q, h);
                            if (Math.Abs(solid.Distance(q)) > Math.Max(1e-6 * h, Math.Abs(solid.Distance(p)))) continue;
                        }

                        Nodes[n] = q;
                        if (Worst(n) > before * 1.01 + 1e-6)
                        {
                            moved = true;
                            break;
                        }

                        Nodes[n] = p;
                    }
                }

                if (!moved) break;
            }
        }

        /// <summary>A node's faces turn by more than a round wall's do from one element to the next: it is on an edge of the part.</summary>
        private static bool Sharp(List<Vec3> faces)
        {
            foreach (var a in faces)
                foreach (var b in faces)
                    if (a.Dot(b) < 0.75) return true;
            return false;
        }

        /// <summary>The outward normals of the boundary faces at each boundary node, those nearly alike once.</summary>
        private Dictionary<int, List<Vec3>> Looks()
        {
            var looks = new Dictionary<int, List<Vec3>>();
            foreach (var (e, f) in BoundaryFaces())
            {
                var el = Elements[e];
                var fc = Faces[f];
                var n = (Nodes[el[fc[1]]] - Nodes[el[fc[0]]]).Cross(Nodes[el[fc[2]]] - Nodes[el[fc[0]]]).Normalized();
                if (n.Dot(Nodes[el[f]] - Nodes[el[fc[0]]]) > 0) n = -n;
                foreach (int c in fc)
                {
                    if (!looks.TryGetValue(el[c], out var list)) looks[el[c]] = list = new List<Vec3>();
                    if (!list.Exists(v => v.Dot(n) > 0.9)) list.Add(n);
                }
            }

            return looks;
        }

        /// <summary>The mesh without some of its elements is still one piece, joined face to face.</summary>
        private bool Whole(HashSet<int> without)
        {
            var at = new Dictionary<long, int>();
            var group = new int[Elements.Count];
            for (int e = 0; e < group.Length; e++) group[e] = e;
            int Root(int e)
            {
                while (group[e] != e) e = group[e] = group[group[e]];
                return e;
            }

            int pieces = 0;
            for (int e = 0; e < Elements.Count; e++)
            {
                if (without.Contains(e)) continue;
                pieces++;
                foreach (var f in Faces)
                {
                    long key = FaceKey(Elements[e][f[0]], Elements[e][f[1]], Elements[e][f[2]]);
                    if (!at.TryGetValue(key, out int other)) at[key] = e;
                    else if (Root(other) != Root(e))
                    {
                        group[Root(e)] = Root(other);
                        pieces--;
                    }
                }
            }

            return pieces == 1;
        }

        /// <summary>Takes elements out, with the nodes only they had.</summary>
        private void Drop(HashSet<int> elements)
        {
            var left = new List<int[]>(Elements.Count);
            for (int e = 0; e < Elements.Count; e++)
                if (!elements.Contains(e)) left.Add(Elements[e]);
            var place = new int[Nodes.Count];
            foreach (var el in left)
                foreach (int n in el) place[n] = 1;
            int count = 0;
            var nodes = new List<Vec3>(Nodes.Count);
            for (int i = 0; i < place.Length; i++)
            {
                if (place[i] == 0) continue;
                place[i] = count++;
                nodes.Add(Nodes[i]);
            }

            Elements.Clear();
            foreach (var el in left) Elements.Add(Array.ConvertAll(el, n => place[n]));
            Nodes.Clear();
            Nodes.AddRange(nodes);
        }

        /// <summary>The regions' boxes as the grid's turned axes see them.</summary>
        private static List<RefineRegion>? Turned(IReadOnlyList<RefineRegion>? regions, Mat3 turn)
        {
            if (regions == null) return null;
            var list = new List<RefineRegion>();
            foreach (var r in regions)
            {
                var box = Aabb.Empty;
                for (int i = 0; i < 8; i++)
                    box = box.Include(turn * new Vec3((i & 1) == 0 ? r.Min.X : r.Max.X, (i & 2) == 0 ? r.Min.Y : r.Max.Y, (i & 4) == 0 ? r.Min.Z : r.Max.Z));
                list.Add(new RefineRegion(box.Min, box.Max, r.Size));
            }

            return list;
        }
    }
}
