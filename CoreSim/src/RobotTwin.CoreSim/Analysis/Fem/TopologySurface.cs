using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [topoloji] The part an optimised density field leaves: the elements themselves, the densest first until they fill
    /// the volume the densities fill (the solid ones among them), so the part is the design that was analysed. Its surface
    /// is the elements' faces between a kept element and an empty one or the outside, each facing out of the kept one,
    /// then smoothed (Taubin: shrinking and growing passes, so it keeps its volume) with the points on the part's own
    /// surface held where they are, so its outer faces stay flat. A surface through the densities averaged at the nodes
    /// is smoother but erodes what is one element thick: a cantilever's end plate hung on a neck and bent 46 times as far
    /// as its densities said.
    /// </summary>
    public static class TopologySurface
    {
        // a tetrahedron's faces by their corners, and the corner each leaves out
        private static readonly int[,] Sides = { { 1, 2, 3 }, { 0, 3, 2 }, { 0, 1, 3 }, { 0, 2, 1 } };

        /// <summary>The elements kept: the densest first until they fill <paramref name="fraction"/> of the mesh's volume.</summary>
        public static bool[] Kept(TetMesh mesh, double[] elementDensity, double fraction)
        {
            int ne = mesh.Elements.Count;
            var keep = new bool[ne];
            double volume = 0, sum = 0;
            foreach (var el in mesh.Elements) volume += Math.Abs(TetMesh.TetVolume(mesh.Nodes[el[0]], mesh.Nodes[el[1]], mesh.Nodes[el[2]], mesh.Nodes[el[3]]));
            volume *= fraction;
            foreach (int e in Enumerable.Range(0, ne).OrderByDescending(e => elementDensity[e]).ThenBy(e => e))
            {
                if (sum >= volume) break;
                var el = mesh.Elements[e];
                sum += Math.Abs(TetMesh.TetVolume(mesh.Nodes[el[0]], mesh.Nodes[el[1]], mesh.Nodes[el[2]], mesh.Nodes[el[3]]));
                keep[e] = true;
            }

            return keep;
        }

        /// <summary>The kept elements' part in millimetres (the mesh is in metres).</summary>
        public static PolyMesh Extract(TetMesh mesh, bool[] kept, int smoothing = 10)
        {
            // each face: the first element that has it (its corners facing out of it) and the second, if any
            var sides = new Dictionary<(int, int, int), (int First, int A, int B, int C, int Second)>();
            for (int e = 0; e < mesh.Elements.Count; e++)
            {
                var el = mesh.Elements[e];
                for (int k = 0; k < 4; k++)
                {
                    int a = el[Sides[k, 0]], b = el[Sides[k, 1]], c = el[Sides[k, 2]];
                    var n = (mesh.Nodes[b] - mesh.Nodes[a]).Cross(mesh.Nodes[c] - mesh.Nodes[a]);
                    if (n.Dot(mesh.Nodes[el[k]] - mesh.Nodes[a]) > 0) (b, c) = (c, b);   // away from the corner it leaves out
                    var key = Key(a, b, c);
                    if (sides.TryGetValue(key, out var had)) sides[key] = (had.First, had.A, had.B, had.C, e);
                    else sides[key] = (e, a, b, c, -1);
                }
            }

            var poly = new PolyMesh();
            var vertex = new Dictionary<int, int>();
            var free = new List<bool>();
            int V(int node)
            {
                if (vertex.TryGetValue(node, out int i)) return i;
                i = poly.AddVertex(mesh.Nodes[node] * 1000);
                free.Add(!mesh.SurfaceNodes.Contains(node));
                vertex[node] = i;
                return i;
            }

            foreach (var s in sides.Values)
            {
                bool first = kept[s.First], second = s.Second >= 0 && kept[s.Second];
                if (first == second) continue;
                if (first) poly.AddFace(V(s.A), V(s.B), V(s.C));
                else poly.AddFace(V(s.A), V(s.C), V(s.B));   // facing out of the second
            }

            Smooth(poly, free, smoothing);
            return poly;
        }

        private static (int, int, int) Key(int a, int b, int c)
        {
            if (a > b) (a, b) = (b, a);
            if (b > c) (b, c) = (c, b);
            if (a > b) (a, b) = (b, a);
            return (a, b, c);
        }

        /// <summary>Taubin smoothing of the free points over their neighbours along the faces' edges.</summary>
        private static void Smooth(PolyMesh poly, List<bool> free, int passes)
        {
            if (passes <= 0) return;
            int nv = poly.Vertices.Count;
            var nb = new HashSet<int>[nv];
            for (int i = 0; i < nv; i++) nb[i] = new HashSet<int>();
            foreach (var f in poly.Faces)
                for (int k = 0; k < f.Length; k++)
                {
                    int a = f[k], b = f[(k + 1) % f.Length];
                    nb[a].Add(b);
                    nb[b].Add(a);
                }

            var next = new Vec3[nv];
            for (int pass = 0; pass < 2 * passes; pass++)
            {
                double factor = pass % 2 == 0 ? 0.5 : -0.53;
                for (int i = 0; i < nv; i++)
                {
                    var p = poly.Vertices[i];
                    next[i] = p;
                    if (!free[i] || nb[i].Count == 0) continue;
                    var mean = Vec3.Zero;
                    foreach (int j in nb[i]) mean += poly.Vertices[j];
                    mean /= nb[i].Count;
                    next[i] = p + (mean - p) * factor;
                }

                for (int i = 0; i < nv; i++) poly.Vertices[i] = next[i];
            }
        }
    }
}
