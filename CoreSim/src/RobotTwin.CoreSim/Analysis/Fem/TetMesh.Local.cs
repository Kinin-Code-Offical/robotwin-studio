using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [fem-ag-iyilestirme] Local refinement that does not run along the grid's lines: the part meshed at its own size, then
    /// each region's elements bisected along their longest edges until none there is longer than the region's size
    /// (Rivara's longest-edge propagation path: before an edge is split, every element at it has it as its longest edge,
    /// else that element's longest is split first, so the mesh stays conforming and its angles bounded). A boundary edge's
    /// new middle goes onto the part's surface where the elements at it stay well shaped. Away from the regions the mesh
    /// is the part's own; between, the bisection grades it.
    /// </summary>
    public sealed partial class TetMesh
    {
        /// <summary>The part meshed at <paramref name="h"/>, finer than each region's size inside it; quadratic when <paramref name="order"/> is 2.</summary>
        public static TetMesh FromSolidLocal(Solid solid, double h, IReadOnlyList<RefineRegion> regions, int order = 2, int maxCells = 400000, int maxElements = 600000)
        {
            var mesh = FromSolid(solid, h, 1, maxCells, null);
            if (regions.Count > 0) mesh.Bisect(solid, regions, maxElements);
            if (order == 2) mesh.MakeQuadratic(solid);
            mesh.FindSurface();
            return mesh;
        }

        /// <summary>The bisection itself, on a linear mesh.</summary>
        private void Bisect(Solid solid, IReadOnlyList<RefineRegion> regions, int maxElements)
        {
            var edges = new Dictionary<long, List<int>>();
            void Link(int e)
            {
                var el = Elements[e];
                for (int k = 0; k < 6; k++)
                {
                    long key = EdgeKey(el[Edges[k, 0]], el[Edges[k, 1]]);
                    if (!edges.TryGetValue(key, out var list)) edges[key] = list = new List<int>(6);
                    list.Add(e);
                }
            }

            void Unlink(int e)
            {
                var el = Elements[e];
                for (int k = 0; k < 6; k++) edges[EdgeKey(el[Edges[k, 0]], el[Edges[k, 1]])].Remove(e);
            }

            for (int e = 0; e < Elements.Count; e++) Link(e);
            var boundary = new HashSet<long>();
            foreach (var (e, f) in BoundaryFaces())
            {
                var fc = Faces[f];
                var el = Elements[e];
                boundary.Add(FaceKey(el[fc[0]], el[fc[1]], el[fc[2]]));
            }

            double Len(int a, int b) => (Nodes[a] - Nodes[b]).Length;
            (int A, int B, double L) Longest(int e)
            {
                var el = Elements[e];
                int ba = 0, bb = 0;
                double best = -1;
                for (int k = 0; k < 6; k++)
                {
                    int a = el[Edges[k, 0]], b = el[Edges[k, 1]];
                    double l = Len(a, b);
                    // ties broken by the nodes' numbers, so neighbours agree on which is longest
                    if (l > best * (1 + 1e-12) || Math.Abs(l - best) <= best * 1e-12 && (Math.Min(a, b), Math.Max(a, b)).CompareTo((Math.Min(ba, bb), Math.Max(ba, bb))) > 0)
                    {
                        best = l;
                        ba = a;
                        bb = b;
                    }
                }

                return (ba, bb, best);
            }

            double Target(int e)
            {
                var el = Elements[e];
                var c = (Nodes[el[0]] + Nodes[el[1]] + Nodes[el[2]] + Nodes[el[3]]) * 0.25;
                double t = double.PositiveInfinity;
                foreach (var r in regions)
                    if (c.X >= r.Min.X && c.X <= r.Max.X && c.Y >= r.Min.Y && c.Y <= r.Max.Y && c.Z >= r.Min.Z && c.Z <= r.Max.Z) t = Math.Min(t, r.Size);
                return t;
            }

            double h = ElementSize;
            void Split(int a, int b, int depth)
            {
                // the longest-edge path: every element at (a, b) first has it as its own longest edge
                for (int guard = 0; guard < 64; guard++)
                {
                    bool again = false;
                    foreach (int e in edges[EdgeKey(a, b)].ToArray())
                    {
                        var (la, lb, _) = Longest(e);
                        if (EdgeKey(la, lb) == EdgeKey(a, b)) continue;
                        if (depth < 200) Split(la, lb, depth + 1);
                        again = true;
                        break;
                    }

                    if (!again || !edges.ContainsKey(EdgeKey(a, b)) || edges[EdgeKey(a, b)].Count == 0) break;
                }

                if (!edges.TryGetValue(EdgeKey(a, b), out var at) || at.Count == 0) return;
                var around = at.ToArray();
                // the new node: the edge's middle, on the surface for a boundary edge when the elements stay sound there
                var mid = (Nodes[a] + Nodes[b]) * 0.5;
                bool onBoundary = false;
                foreach (int e in around)
                    foreach (int x in Elements[e])
                        if (x != a && x != b && boundary.Contains(FaceKey(a, b, x))) onBoundary = true;
                int m = Nodes.Count;
                Nodes.Add(mid);
                if (onBoundary)
                {
                    var t = solid.Project(mid, h);
                    if ((t - mid).Length < 0.2 * Len(a, b)) Nodes[m] = t;
                }

                for (int pass = 0; pass < 2; pass++)
                {
                    bool sound = true;
                    foreach (int e in around)
                    {
                        var el = Elements[e];
                        var e1 = (int[])el.Clone();
                        var e2 = (int[])el.Clone();
                        e1[Array.IndexOf(el, a)] = m;
                        e2[Array.IndexOf(el, b)] = m;
                        // each half keeps at least half the volume the straight middle gives it (half the whole's, its own
                        // turn): a surface point near another node would leave a sliver
                        double whole = TetVolume(Nodes[el[0]], Nodes[el[1]], Nodes[el[2]], Nodes[el[3]]);
                        if (TetVolume(Nodes[e1[0]], Nodes[e1[1]], Nodes[e1[2]], Nodes[e1[3]]) / whole < 0.25 || TetVolume(Nodes[e2[0]], Nodes[e2[1]], Nodes[e2[2]], Nodes[e2[3]]) / whole < 0.25) sound = false;
                    }

                    if (sound || pass == 1) break;
                    Nodes[m] = mid;   // the surface point would turn an element over: the straight middle
                }

                foreach (int e in around)
                {
                    var el = Elements[e];
                    Unlink(e);
                    var e1 = (int[])el.Clone();
                    var e2 = (int[])el.Clone();
                    e1[Array.IndexOf(el, a)] = m;
                    e2[Array.IndexOf(el, b)] = m;
                    Elements[e] = e1;
                    Link(e);
                    Elements.Add(e2);
                    Link(Elements.Count - 1);
                    // its boundary faces at the edge split too
                    foreach (int x in el)
                    {
                        if (x == a || x == b) continue;
                        long key = FaceKey(a, b, x);
                        if (!boundary.Remove(key)) continue;
                        boundary.Add(FaceKey(a, m, x));
                        boundary.Add(FaceKey(m, b, x));
                    }
                }

                edges.Remove(EdgeKey(a, b));
            }

            var queue = new Queue<int>();
            for (int e = 0; e < Elements.Count; e++)
                if (Longest(e).L > Target(e)) queue.Enqueue(e);
            while (queue.Count > 0 && Elements.Count < maxElements)
            {
                int e = queue.Dequeue();
                var (a, b, l) = Longest(e);
                if (!(l > Target(e))) continue;
                int before = Elements.Count;
                Split(a, b, 0);
                queue.Enqueue(e);
                for (int k = before; k < Elements.Count; k++) queue.Enqueue(k);
            }

            double finest = double.PositiveInfinity;
            foreach (var el in Elements)
                for (int k = 0; k < 6; k++) finest = Math.Min(finest, Len(el[Edges[k, 0]], el[Edges[k, 1]]));
            MinElementSize = finest;
        }
    }
}
