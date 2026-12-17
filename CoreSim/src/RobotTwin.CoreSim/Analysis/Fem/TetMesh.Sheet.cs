using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [tabaka-ag] A part brought in as triangles that is one sheet made thick (a printed box with rounded edges, a bowl, a cover): its one side
    /// made again of triangles about a cell long (<see cref="SurfaceRemesh"/>), and from each corner a line straight through the wall to the
    /// other side, two layers of prisms between. On the grid its rounded edges were climbed in steps of a third of the wall along every axis,
    /// and the lines ran through the whole part: a 100 × 60 × 30 mm box of 1.5 mm walls took 44 thousand elements, a minute and a half and
    /// 4.5 gigabytes, its sharp-edged twin 6600 elements and three seconds.
    /// </summary>
    public sealed partial class TetMesh
    {
        /// <summary>[tabaka-ag] A face is part of a wall when the line in from it meets the other side within this share of the part's least size.</summary>
        private const double SheetWall = 0.25;

        /// <summary>[tabaka-ag] The share of a sheet's faces that must be its two sides (the rest its rims), and of each side that must face the other.</summary>
        private const double SheetSides = 0.9, SheetFacing = 0.95;

        /// <summary>[tabaka-ag] A side does not go over a fold sharper than this: the face that ends a wall at its rim meets both sides so.</summary>
        private const double Fold = 60 * Math.PI / 180;

        /// <summary>[tabaka-ag] The two sides of a part that is one sheet made thick: its corners welded, its faces, which are the side it is meshed from, and the other.</summary>
        private sealed class WallSides
        {
            public List<Vec3> Points = null!;
            public List<int[]> Triangles = null!;
            public MeshBvh Surface = null!;
            public int[] Side = null!;   // 0 neither (a rim), 1 the side meshed from, 2 the other
            public double Thinnest, Thickest, Area, Volume;
        }

        private static readonly ConditionalWeakTable<Solid, WallSides?[]> SheetsSeen = new ConditionalWeakTable<Solid, WallSides?[]>();

        /// <summary>
        /// [tabaka-ag] The sides of a part that is one sheet made thick, or null. Each face looks in along its normal: where it meets a face
        /// looking back within <see cref="SheetWall"/> of the part's least size it is part of a wall. The wall faces that touch make up pieces;
        /// a sheet is two pieces that face each other, with all but a tenth of it in them. A part with a boss or a rib on its wall has more.
        /// </summary>
        internal static bool IsSheet(MeshSolid solid) => SidesOf(solid) != null;

        private static WallSides? SidesOf(MeshSolid solid)
        {
            if (SheetsSeen.TryGetValue(solid, out var known)) return known[0];
            var found = FindSides(solid);
            SheetsSeen.AddOrUpdate(solid, new[] { found });
            return found;
        }

        private static WallSides? FindSides(MeshSolid solid)
        {
            var model = solid.Model;
            var b = solid.Bounds;
            double least = Math.Min(b.Size.X, Math.Min(b.Size.Y, b.Size.Z)), weld = 1e-7 * b.Size.Length;
            if (!(least > 0) || model.TriangleCount < 4) return null;

            // welded corners: a model brought in often gives each triangle its own
            var points = new List<Vec3>();
            var at = new Dictionary<(long, long, long), int>();
            int Weld(Vec3 p)
            {
                var key = ((long)Math.Round(p.X / weld), (long)Math.Round(p.Y / weld), (long)Math.Round(p.Z / weld));
                if (at.TryGetValue(key, out int i)) return i;
                at[key] = points.Count;
                points.Add(p);
                return points.Count - 1;
            }

            var triangles = new List<int[]>();
            for (int t = 0; t < model.TriangleCount; t++)
            {
                var (pa, pb, pc) = model.Triangle(t);
                int a = Weld(pa - solid.Offset), c1 = Weld(pb - solid.Offset), c2 = Weld(pc - solid.Offset);
                if (a != c1 && c1 != c2 && a != c2) triangles.Add(new[] { a, c1, c2 });
            }

            var welded = new MeshModel();
            welded.Vertices.AddRange(points);
            foreach (var t in triangles) welded.AddTriangle(t[0], t[1], t[2]);
            var bvh = new MeshBvh(welded);
            int n = triangles.Count;
            var normal = new Vec3[n];
            var area = new double[n];
            double volume = 0;
            for (int t = 0; t < n; t++)
            {
                var x = triangles[t];
                var c = (points[x[1]] - points[x[0]]).Cross(points[x[2]] - points[x[0]]);
                area[t] = c.Length / 2;
                normal[t] = area[t] > 0 ? c / (2 * area[t]) : Vec3.Zero;
                volume += points[x[0]].Dot(points[x[1]].Cross(points[x[2]])) / 6;
            }

            // each face's line in to the face looking back at it
            var facing = new int[n];
            var thick = new double[n];
            double reach = SheetWall * least, total = 0, walls = 0;
            for (int t = 0; t < n; t++)
            {
                facing[t] = -1;
                total += area[t];
                if (area[t] <= 0) continue;
                var x = triangles[t];
                var mid = (points[x[0]] + points[x[1]] + points[x[2]]) / 3;
                if (!bvh.Raycast(mid - normal[t] * (1e-6 * least), -normal[t], reach, out var hit) || hit.Triangle == t) continue;
                if (normal[hit.Triangle].Dot(normal[t]) > -0.5) continue;
                facing[t] = hit.Triangle;
                thick[t] = hit.Distance;
            }

            // a rim's line runs along the wall it ends, often within reach as well (the curl of a rounded rim): a wall is the faces about as
            // thick as most of the part's, within twice the thickness half its faces have
            var order = new List<int>();
            for (int t = 0; t < n; t++)
                if (facing[t] >= 0) order.Add(t);
            order.Sort((x, y) => thick[x].CompareTo(thick[y]));
            double half = 0, typical = 0, seen = 0;
            foreach (int t in order) half += area[t];
            foreach (int t in order)
            {
                seen += area[t];
                typical = thick[t];
                if (seen >= half / 2) break;
            }

            for (int t = 0; t < n; t++)
                if (facing[t] >= 0 && thick[t] > 2 * typical) facing[t] = -1;
                else if (facing[t] >= 0) walls += area[t];
            if (walls < SheetSides * total) return null;

            // the wall faces in pieces that touch along edges
            var piece = new int[n];
            for (int t = 0; t < n; t++) piece[t] = -1;
            var edges = new Dictionary<long, List<int>>(Mechanics.PairKeys.Packed);   // [cift-ozet]
            for (int t = 0; t < n; t++)
                for (int k = 0; k < 3; k++)
                {
                    int a = triangles[t][k], c = triangles[t][(k + 1) % 3];
                    long key = a < c ? (long)a << 32 | (uint)c : (long)c << 32 | (uint)a;
                    if (!edges.TryGetValue(key, out var l)) edges[key] = l = new List<int>();
                    l.Add(t);
                }

            var pieces = new List<double>();
            var stack = new Stack<int>();
            for (int s = 0; s < n; s++)
            {
                if (facing[s] < 0 || piece[s] >= 0) continue;
                int id = pieces.Count;
                double size = 0;
                piece[s] = id;
                stack.Push(s);
                while (stack.Count > 0)
                {
                    int t = stack.Pop();
                    size += area[t];
                    for (int k = 0; k < 3; k++)
                    {
                        int a = triangles[t][k], c = triangles[t][(k + 1) % 3];
                        foreach (int u in edges[a < c ? (long)a << 32 | (uint)c : (long)c << 32 | (uint)a])
                            if (facing[u] >= 0 && piece[u] < 0 && normal[u].Dot(normal[t]) > Math.Cos(Fold))   // not over a sharp fold: a rim's face ends a side there
                            {
                                piece[u] = id;
                                stack.Push(u);
                            }
                    }
                }

                pieces.Add(size);
            }

            if (pieces.Count < 2) return null;
            int first = 0, second = -1;
            for (int i = 1; i < pieces.Count; i++)
                if (pieces[i] > pieces[first]) (first, second) = (i, first);
                else if (second < 0 || pieces[i] > pieces[second]) second = i;
            if (pieces[first] + pieces[second] < SheetFacing * walls) return null;

            // the two face each other
            double firstOn = 0, secondOn = 0;
            for (int t = 0; t < n; t++)
            {
                if (facing[t] < 0) continue;
                if (piece[t] == first && piece[facing[t]] == second) firstOn += area[t];
                if (piece[t] == second && piece[facing[t]] == first) secondOn += area[t];
            }

            if (firstOn < SheetFacing * pieces[first] || secondOn < SheetFacing * pieces[second]) return null;
            var side = new int[n];
            for (int t = 0; t < n; t++) side[t] = piece[t] == first ? 1 : piece[t] == second ? 2 : 0;

            // what is neither side must be rims, each joining the two: a post on the floor or a rib meets one side only
            var visited = new bool[n];
            for (int s = 0; s < n; s++)
            {
                if (side[s] != 0 || visited[s]) continue;
                bool one = false, two = false;
                double size = 0;
                visited[s] = true;
                stack.Push(s);
                while (stack.Count > 0)
                {
                    int t = stack.Pop();
                    size += area[t];
                    for (int k = 0; k < 3; k++)
                    {
                        int a = triangles[t][k], c = triangles[t][(k + 1) % 3];
                        foreach (int u in edges[a < c ? (long)a << 32 | (uint)c : (long)c << 32 | (uint)a])
                        {
                            if (side[u] == 1) one = true;
                            else if (side[u] == 2) two = true;
                            else if (!visited[u])
                            {
                                visited[u] = true;
                                stack.Push(u);
                            }
                        }
                    }
                }

                if (size > 1e-4 * total && !(one && two)) return null;
            }

            double thinnest = double.MaxValue, thickest = 0;
            for (int t = 0; t < n; t++)
            {
                if (side[t] != 1) continue;
                thinnest = Math.Min(thinnest, thick[t]);
                thickest = Math.Max(thickest, thick[t]);
            }

            return new WallSides { Points = points, Triangles = triangles, Surface = bvh, Side = side, Thinnest = thinnest, Thickest = thickest, Area = pieces[first], Volume = Math.Abs(volume) };
        }

        /// <summary>[tabaka-ag] How many times the ways through the wall are smoothed with their neighbours'.</summary>
        private const int SmoothWays = 2;

        /// <summary>
        /// [tabaka-ag] The sheet meshed: its larger side made again of triangles about <paramref name="h"/> long, shorter where it turns, each of its
        /// corners joined through the wall to the other side, two layers of prisms between, three elements each cut by their corners' order. Made
        /// again with longer edges across a fillet (<see cref="SheetTurns"/>) where a corner finds no other side across, a prism would be turned
        /// inside out or flat, the mesh holds more or less than the part by 8 %, or an element is a sliver (<see cref="SheetWorst"/>); null where
        /// that too fails.
        /// </summary>
        private static TetMesh? Sheet(WallSides sides, double h)
        {
            foreach (double turn in SheetTurns)
            {
                var mesh = Sheet(sides, h, turn);
                if (mesh != null && mesh.Quality().WorstAspect <= SheetWorst) return mesh;
            }

            return null;
        }

        /// <summary>
        /// [tabaka-ag] How far the surface may turn along an edge of the side made again: 12° first (a fillet's first frequency within half a per
        /// cent of the converged), and where that turns a prism inside out (a fillet hardly rounder than twice the wall) 25°, its edges across longer.
        /// </summary>
        private static readonly double[] SheetTurns = { SurfaceRemesh.MostTurn, 25 * Math.PI / 180 };

        /// <summary>[tabaka-ag] A sheet's mesh whose worst element's aspect passes this (a sliver some sixty times longer than high) is not kept: the part goes to the grid.</summary>
        private const double SheetWorst = 50;

        private static TetMesh? Sheet(WallSides sides, double h, double turn)
        {
            var mine = new List<int[]>();
            for (int t = 0; t < sides.Triangles.Count; t++)
                if (sides.Side[t] == 1) mine.Add(sides.Triangles[t]);
            var remesh = new SurfaceRemesh(sides.Points, mine, h, Math.Min(h, sides.Thickest), turn, sides.Thickest);
            remesh.Run();
            var (points, triangles) = remesh.Result();
            if (triangles.Count == 0) return null;

            // the other side alone, to find its places near each corner
            var other = new MeshModel();
            other.Vertices.AddRange(sides.Points);
            for (int t = 0; t < sides.Triangles.Count; t++)
                if (sides.Side[t] == 2) other.AddTriangle(sides.Triangles[t][0], sides.Triangles[t][1], sides.Triangles[t][2]);
            var otherSide = new MeshBvh(other);
            var across = new Vec3[points.Count];
            double lo = 0.3 * sides.Thinnest, hi = 3 * sides.Thickest;
            // each corner's normal by the angles of its triangles there (a sharp edge's bisects it)
            var normals = new Vec3[points.Count];
            foreach (var t in triangles)
            {
                var c = (points[t[1]] - points[t[0]]).Cross(points[t[2]] - points[t[0]]);
                if (c.Length < 1e-30) continue;
                c = c.Normalized();
                for (int k = 0; k < 3; k++)
                {
                    var e1 = (points[t[(k + 1) % 3]] - points[t[k]]).Normalized();
                    var e2 = (points[t[(k + 2) % 3]] - points[t[k]]).Normalized();
                    normals[t[k]] += c * Math.Acos(Math.Max(-1, Math.Min(1, e1.Dot(e2))));
                }
            }

            // a corner on the open edge goes to the nearest place of the other side (its edge, across the rim's face: along a normal it ran
            // along that face); one inside along its normal as far as the other side is near, the ways smoothed with the neighbours' (where they
            // part, the prisms between twist inside out) and put back on the other side
            var rim = new bool[points.Count];
            var edgeCount = new Dictionary<long, int>(Mechanics.PairKeys.Packed);   // [cift-ozet]
            foreach (var t in triangles)
                for (int k = 0; k < 3; k++)
                {
                    int a = t[k], c = t[(k + 1) % 3];
                    long key = a < c ? (long)a << 32 | (uint)c : (long)c << 32 | (uint)a;
                    edgeCount[key] = edgeCount.TryGetValue(key, out int m) ? m + 1 : 1;
                }

            foreach (var kv in edgeCount)
                if (kv.Value == 1)
                {
                    rim[(int)(kv.Key >> 32)] = true;
                    rim[(int)(kv.Key & 0xffffffff)] = true;
                }

            var near = new List<int>[points.Count];
            foreach (var t in triangles)
                for (int k = 0; k < 3; k++)
                {
                    (near[t[k]] ??= new List<int>()).Add(t[(k + 1) % 3]);
                    near[t[k]].Add(t[(k + 2) % 3]);
                }

            var way = new Vec3[points.Count];
            for (int v = 0; v < points.Count; v++)
            {
                if (normals[v].Length < 1e-30 || !otherSide.ClosestPoint(points[v], hi, out var q, out _, out double d) || d < lo) return null;
                way[v] = rim[v] ? q - points[v] : normals[v].Normalized() * -d;
            }

            for (int pass = 0; pass < SmoothWays; pass++)
            {
                var next = (Vec3[])way.Clone();
                for (int v = 0; v < points.Count; v++)
                {
                    if (rim[v]) continue;
                    var sum = way[v];
                    foreach (int u in near[v]) sum += way[u];
                    next[v] = sum / (1 + near[v].Count);
                }

                way = next;
            }

            for (int v = 0; v < points.Count; v++)
            {
                var straight = points[v] + way[v];
                across[v] = rim[v] ? straight : otherSide.ClosestPoint(straight, hi, out var q, out _, out _) ? q : straight;
            }

            const int layers = CellsPerWall;
            var mesh = new TetMesh();
            for (int k = 0; k <= layers; k++)
                for (int v = 0; v < points.Count; v++)
                    mesh.Nodes.Add(points[v] + (across[v] - points[v]) * ((double)k / layers));
            int Node(int v, int k) => k * points.Count + v;

            double thinnest = double.MaxValue;
            foreach (var t in triangles)
            {
                var c = new[] { t[0], t[1], t[2] };
                Array.Sort(c);
                for (int k = 0; k < layers; k++)
                {
                    int a0 = Node(c[0], k), b0 = Node(c[1], k), c0 = Node(c[2], k), a1 = Node(c[0], k + 1), b1 = Node(c[1], k + 1), c1 = Node(c[2], k + 1);
                    var cut = new[] { new[] { a0, b0, c0, c1 }, new[] { a0, b0, b1, c1 }, new[] { a0, a1, b1, c1 } };
                    // a sound prism's three turn as a straight one's do (+, −, + the way round its foot looks up it), and none is flat
                    var up = mesh.Nodes[a1] - mesh.Nodes[a0] + mesh.Nodes[b1] - mesh.Nodes[b0] + mesh.Nodes[c1] - mesh.Nodes[c0];
                    double facing = Math.Sign((mesh.Nodes[b0] - mesh.Nodes[a0]).Cross(mesh.Nodes[c0] - mesh.Nodes[a0]).Dot(up)), sum = 0;
                    for (int i = 0; i < 3; i++)
                    {
                        var e = cut[i];
                        double v = TetVolume(mesh.Nodes[e[0]], mesh.Nodes[e[1]], mesh.Nodes[e[2]], mesh.Nodes[e[3]]);
                        if (v * facing * (i == 1 ? -1 : 1) <= 0) return null;
                        sum += Math.Abs(v);
                    }

                    foreach (var e in cut)
                    {
                        double v = TetVolume(mesh.Nodes[e[0]], mesh.Nodes[e[1]], mesh.Nodes[e[2]], mesh.Nodes[e[3]]);
                        if (Math.Abs(v) < 1e-3 * sum) return null;
                        mesh.Elements.Add(v > 0 ? e : new[] { e[0], e[2], e[1], e[3] });
                    }
                }
            }

            for (int v = 0; v < points.Count; v++) thinnest = Math.Min(thinnest, (across[v] - points[v]).Length / layers);
            // its flat faces cut a round wall's faces by their chords (some 4 % on the turn allowed one edge; the curved elements take it back):
            // what is off by more is a wall missed or met twice
            if (Math.Abs(mesh.Volume() / sides.Volume - 1) > 0.08) return null;
            mesh.ElementSize = h;
            mesh.MinElementSize = thinnest;
            return mesh;
        }
    }
}
