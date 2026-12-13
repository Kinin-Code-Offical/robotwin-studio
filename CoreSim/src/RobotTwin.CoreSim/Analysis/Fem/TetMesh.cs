using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [analysis] Tetrahedral mesh, linear (4-node) or quadratic (10-node, VTK node order:
    /// corners 0–3, then mid-edge nodes of edges 01, 12, 20, 03, 13, 23).
    /// </summary>
    public sealed partial class TetMesh
    {
        public static readonly int[,] Edges = { { 0, 1 }, { 1, 2 }, { 2, 0 }, { 0, 3 }, { 1, 3 }, { 2, 3 } };

        public List<Vec3> Nodes { get; } = new List<Vec3>();
        public List<int[]> Elements { get; } = new List<int[]>();

        /// <summary>1 = linear tetrahedra, 2 = quadratic (T10).</summary>
        public int Order { get; private set; } = 1;

        public int NodesPerElement => Order == 2 ? 10 : 4;

        /// <summary>Boundary faces as 6-node triangles (a, b, c, ab, bc, ca; mid nodes = −1 for linear), outward ordered.</summary>
        public List<int[]> Surface { get; } = new List<int[]>();

        /// <summary>Nodes on the boundary.</summary>
        public HashSet<int> SurfaceNodes { get; } = new HashSet<int>();

        /// <summary>Nominal element (grid cell) size (m).</summary>
        public double ElementSize { get; set; }

        /// <summary>[d5-1] The finest cell's size (m): around holes, notches and inside corners the grid is cut finer than the nominal size.</summary>
        public double MinElementSize { get; private set; }

        /// <summary>Corner nodes that could not be moved onto the curved surface (would invert an element).</summary>
        public int UnsnappedNodes { get; private set; }

        /// <summary>Cells left out because they were not face-connected to the largest piece of the part.</summary>
        public int DroppedCells { get; private set; }

        public double Volume()
        {
            double v = 0;
            foreach (var e in Elements) v += TetVolume(Nodes[e[0]], Nodes[e[1]], Nodes[e[2]], Nodes[e[3]]);
            return v;
        }

        public Aabb Bounds() => Aabb.FromPoints(Nodes);

        public static double TetVolume(Vec3 a, Vec3 b, Vec3 c, Vec3 d) => (b - a).Dot((c - a).Cross(d - a)) / 6.0;

        /// <summary>
        /// [d5-1] How many cells a concave surface's radius spans at least: a hole, a notch or an inside corner, where the
        /// stress gathers, is meshed this fine (up to <see cref="MaxRefine"/> times the nominal cell). On a uniform grid of
        /// 0.7–1.2 mm the stress at the edge of a Ø10 mm hole in a 50 mm wide plate read from 13 % low to 2 % low as the grid
        /// happened to fall on the hole (Kt 2.715–3.072 against Peterson's 3.133): the cells at the edge, cut by the circle,
        /// were squashed onto it by up to most of a cell.
        /// </summary>
        public const double CellsPerRadius = 12;

        /// <summary>[d5-1] The most a cell is cut along an axis around a concave surface.</summary>
        public const int MaxRefine = 3;

        /// <summary>
        /// Meshes a solid: a regular grid of size ≈ <paramref name="h"/> over its bounds, cells whose centre is
        /// inside kept, each split into 6 tetrahedra (Kuhn subdivision, conforming), boundary nodes moved onto
        /// the true surface where that keeps every element valid, then mid-edge nodes added for quadratic order.
        /// [d5-1] Around concave surfaces the axes are cut finer where the surface curves along them (a graded grid: the cells
        /// stay boxes, so the tetrahedra stay conforming), so a hole's edge is <see cref="CellsPerRadius"/> cells to its radius.
        /// </summary>
        public static TetMesh FromSolid(Solid solid, double h, int order = 2, int maxCells = 400000) => FromSolid(solid, h, order, maxCells, null);

        /// <summary>
        /// [fem-ag-iyilestirme] The same, cut finer in <paramref name="regions"/>: every grid line crossing a region's span is
        /// split until its cells there are no longer than the region's size (the grid stays boxes, the tetrahedra conforming;
        /// the cut runs through the part along those lines). The regions are what the user chose (a box round a fillet) or
        /// what the error estimate asked for (<see cref="AdaptiveFem"/>).
        /// </summary>
        public static TetMesh FromSolid(Solid solid, double h, int order, int maxCells, IReadOnlyList<RefineRegion>? regions) =>
            FromSolid(solid, h, order, maxCells, regions, null, null, null);

        /// <summary>
        /// [kirilma-mekanigi] The same with grid lines at given coordinates along each axis (a line near one moved onto it, else
        /// one put in): the tetrahedra's faces lie on those planes, so a crack on one can be cut along its faces
        /// (<see cref="SplitAlong"/>) and its front can run along a line of nodes.
        /// </summary>
        public static TetMesh FromSolid(Solid solid, double h, int order, int maxCells, IReadOnlyList<RefineRegion>? regions,
            IReadOnlyList<double>? atX, IReadOnlyList<double>? atY, IReadOnlyList<double>? atZ)
        {
            var b = solid.Bounds;
            var size = b.Size;
            int nx = Math.Max(1, (int)Math.Round(size.X / h)), ny = Math.Max(1, (int)Math.Round(size.Y / h)), nz = Math.Max(1, (int)Math.Round(size.Z / h));
            while ((long)nx * ny * nz > maxCells)
            {
                nx = Math.Max(1, nx * 4 / 5);
                ny = Math.Max(1, ny * 4 / 5);
                nz = Math.Max(1, nz * 4 / 5);
            }

            double hx = size.X / nx, hy = size.Y / ny, hz = size.Z / nz;
            var o = b.Min;
            var keep = new bool[nx * ny * nz];
            for (int k = 0; k < nz; k++)
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                var c = o + new Vec3((i + 0.5) * hx, (j + 0.5) * hy, (k + 0.5) * hz);
                keep[(k * ny + j) * nx + i] = solid.Distance(c) < 0;
            }

            // Cells joined only at an edge or a corner, or not at all (a servo's case, flange and horn as separate pieces),
            // would be mechanisms or floating islands: the stiffness matrix is singular and the stresses meaningless. Only the
            // largest face-connected piece is meshed; loads on what is left out go to the nearest surface of the rest.
            int dropped = KeepLargestPiece(keep, nx, ny, nz);
            var xs = Lines(o.X, hx, nx);
            var ys = Lines(o.Y, hy, ny);
            var zs = Lines(o.Z, hz, nz);
            if (Grade(solid, keep, nx, ny, nz, ref xs, ref ys, ref zs, maxCells))
            {
                nx = xs.Length - 1;
                ny = ys.Length - 1;
                nz = zs.Length - 1;
                keep = new bool[nx * ny * nz];
                for (int k = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    var c = new Vec3((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2, (zs[k] + zs[k + 1]) / 2);
                    keep[(k * ny + j) * nx + i] = solid.Distance(c) < 0;
                }

                dropped = KeepLargestPiece(keep, nx, ny, nz);
            }

            // [ince-cidar] the walls these cells would miss, cut finer (TetMesh.Thin.cs); then the floating pieces are told apart
            if (CutThinWalls(solid, dropped > 0 ? KeepInside(solid, xs, ys, zs) : keep, ref xs, ref ys, ref zs, maxCells, out double filled) is { } thin)
            {
                nx = xs.Length - 1;
                ny = ys.Length - 1;
                nz = zs.Length - 1;
                keep = thin;
                dropped = KeepLargestPiece(keep, nx, ny, nz);
            }

            if (regions != null && regions.Count > 0 && RefineLines(regions, ref xs, ref ys, ref zs, maxCells))
            {
                nx = xs.Length - 1;
                ny = ys.Length - 1;
                nz = zs.Length - 1;
                keep = new bool[nx * ny * nz];
                for (int k = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    var c = new Vec3((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2, (zs[k] + zs[k + 1]) / 2);
                    keep[(k * ny + j) * nx + i] = solid.Distance(c) < 0;
                }

                dropped = KeepLargestPiece(keep, nx, ny, nz);
            }

            if (atX != null || atY != null || atZ != null)
            {
                xs = Through(xs, atX);
                ys = Through(ys, atY);
                zs = Through(zs, atZ);
                nx = xs.Length - 1;
                ny = ys.Length - 1;
                nz = zs.Length - 1;
                keep = new bool[nx * ny * nz];
                for (int k = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    var c = new Vec3((xs[i] + xs[i + 1]) / 2, (ys[j] + ys[j + 1]) / 2, (zs[k] + zs[k + 1]) / 2);
                    keep[(k * ny + j) * nx + i] = solid.Distance(c) < 0;
                }

                dropped = KeepLargestPiece(keep, nx, ny, nz);
            }

            var mesh = BuildFromCells(xs, ys, zs, keep);
            mesh.DroppedCells = dropped;
            mesh.Filled = filled;
            mesh.ElementSize = Math.Min(hx, Math.Min(hy, hz));
            mesh.MinElementSize = Math.Min(Finest(xs), Math.Min(Finest(ys), Finest(zs)));
            mesh.Snap(solid);
            if (order == 2) mesh.MakeQuadratic(solid);
            mesh.FindSurface();
            return mesh;
        }

        /// <summary>Keeps only the largest face-connected group of kept cells; returns how many cells were dropped.</summary>
        private static int KeepLargestPiece(bool[] keep, int nx, int ny, int nz)
        {
            var label = new int[keep.Length];
            var sizes = new List<int> { 0 };
            var stack = new Stack<int>();
            for (int s = 0; s < keep.Length; s++)
            {
                if (!keep[s] || label[s] != 0) continue;
                int id = sizes.Count, count = 0;
                label[s] = id;
                stack.Push(s);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    count++;
                    int i = c % nx, j = c / nx % ny, k = c / (nx * ny);
                    void Visit(int ii, int jj, int kk)
                    {
                        if (ii < 0 || jj < 0 || kk < 0 || ii >= nx || jj >= ny || kk >= nz) return;
                        int n = (kk * ny + jj) * nx + ii;
                        if (!keep[n] || label[n] != 0) return;
                        label[n] = id;
                        stack.Push(n);
                    }

                    Visit(i - 1, j, k);
                    Visit(i + 1, j, k);
                    Visit(i, j - 1, k);
                    Visit(i, j + 1, k);
                    Visit(i, j, k - 1);
                    Visit(i, j, k + 1);
                }

                sizes.Add(count);
            }

            if (sizes.Count <= 2) return 0;
            int best = 1;
            for (int id = 2; id < sizes.Count; id++)
                if (sizes[id] > sizes[best]) best = id;
            int dropped = 0;
            for (int c = 0; c < keep.Length; c++)
            {
                if (!keep[c] || label[c] == best) continue;
                keep[c] = false;
                dropped++;
            }

            return dropped;
        }

        /// <summary>Structured mesh of a box [min, max] with nx·ny·nz cells.</summary>
        public static TetMesh Box(Vec3 min, Vec3 max, int nx, int ny, int nz, int order = 2)
        {
            var size = max - min;
            var keep = new bool[nx * ny * nz];
            for (int i = 0; i < keep.Length; i++) keep[i] = true;
            var mesh = BuildFromCells(Lines(min.X, size.X / nx, nx), Lines(min.Y, size.Y / ny, ny), Lines(min.Z, size.Z / nz, nz), keep);
            mesh.ElementSize = Math.Min(size.X / nx, Math.Min(size.Y / ny, size.Z / nz));
            mesh.MinElementSize = mesh.ElementSize;
            if (order == 2) mesh.MakeQuadratic(null);
            mesh.FindSurface();
            return mesh;
        }

        /// <summary>[kirilma-mekanigi] An axis's lines through the given coordinates: the nearest line moved onto each when it is within a third of its cell, else one put in.</summary>
        private static double[] Through(double[] lines, IReadOnlyList<double>? at)
        {
            if (at == null || at.Count == 0) return lines;
            var l = new List<double>(lines);
            foreach (double c in at)
            {
                if (!(c > l[0]) || !(c < l[l.Count - 1])) continue;
                int i = l.FindIndex(x => x > c);   // l[i - 1] <= c < l[i]
                double cell = l[i] - l[i - 1];
                if (c - l[i - 1] < cell / 3 && i - 1 > 0) l[i - 1] = c;
                else if (l[i] - c < cell / 3 && i < l.Count - 1) l[i] = c;
                else if (c - l[i - 1] > 1e-12 && l[i] - c > 1e-12) l.Insert(i, c);
            }

            return l.ToArray();
        }

        /// <summary>
        /// [kirilma-mekanigi] Cuts the mesh open along a surface of its element faces: every node <paramref name="onCut"/> says
        /// lies on it gets a copy, and the elements <paramref name="belowCut"/> says lie on its far side (by their corners) take
        /// the copies, so the two sides are joined only where the cut ends (its front). The surface is found again. Returns
        /// how many nodes were doubled.
        /// </summary>
        public int SplitAlong(Func<Vec3, bool> onCut, Func<Vec3, bool> belowCut)
        {
            var copy = new int[Nodes.Count];
            int doubled = 0;
            for (int i = 0; i < copy.Length; i++)
            {
                copy[i] = -1;
                if (!onCut(Nodes[i])) continue;
                copy[i] = Nodes.Count;
                Nodes.Add(Nodes[i]);
                doubled++;
            }

            if (doubled == 0) return 0;
            foreach (var el in Elements)
            {
                var c = Vec3.Zero;
                for (int k = 0; k < 4; k++) c += Nodes[el[k]];
                if (!belowCut(c * 0.25)) continue;
                for (int k = 0; k < el.Length; k++)
                    if (el[k] < copy.Length && copy[el[k]] >= 0) el[k] = copy[el[k]];
            }

            FindSurface();
            return doubled;
        }

        /// <summary>A uniform axis: n cells of size h from o, as its n + 1 lines.</summary>
        private static double[] Lines(double o, double h, int n)
        {
            var l = new double[n + 1];
            for (int i = 0; i <= n; i++) l[i] = o + i * h;
            return l;
        }

        /// <summary>[fem-ag-iyilestirme] Splits the lines crossing the regions' spans to their sizes; false when the grid would pass <paramref name="maxCells"/>.</summary>
        private static bool RefineLines(IReadOnlyList<RefineRegion> regions, ref double[] xs, ref double[] ys, ref double[] zs, int maxCells)
        {
            static double[] Split(double[] lines, IReadOnlyList<RefineRegion> regions, Func<Vec3, double> axis)
            {
                var l = new List<double> { lines[0] };
                for (int i = 0; i + 1 < lines.Length; i++)
                {
                    double a = lines[i], b = lines[i + 1], s = double.PositiveInfinity;
                    foreach (var r in regions)
                        if (r.Size > 0 && a < axis(r.Max) && b > axis(r.Min)) s = Math.Min(s, r.Size);
                    int n = double.IsInfinity(s) ? 1 : Math.Max(1, (int)Math.Ceiling((b - a) / s - 1e-9));
                    for (int p = 1; p < n; p++) l.Add(a + (b - a) * p / n);
                    l.Add(b);
                }

                return l.ToArray();
            }

            var nx = Split(xs, regions, v => v.X);
            var ny = Split(ys, regions, v => v.Y);
            var nz = Split(zs, regions, v => v.Z);
            if (nx.Length == xs.Length && ny.Length == ys.Length && nz.Length == zs.Length) return false;
            if ((long)(nx.Length - 1) * (ny.Length - 1) * (nz.Length - 1) > maxCells) return false;
            xs = nx;
            ys = ny;
            zs = nz;
            return true;
        }

        private static double Finest(double[] lines)
        {
            double f = double.MaxValue;
            for (int i = 1; i < lines.Length; i++) f = Math.Min(f, lines[i] - lines[i - 1]);
            return f;
        }

        /// <summary>
        /// [d5-1] Cuts the axes finer around concave surfaces: at the centre of every empty cell beside a kept one, the
        /// distance field's second differences along x, y and z (half a cell apart) give how the surface curves there. Seen
        /// from the material a hole, a notch or an inside corner is concave and the field's Laplacian is negative there
        /// (−1/r just inside a hole of radius r); an outer edge or a boss is convex (positive) and gathers no stress, and is
        /// left alone. Where the concave radius R is under <see cref="CellsPerRadius"/> cells, the cells around it are cut
        /// along each axis the surface curves along into ⌈CellsPerRadius·h/R⌉ pieces (at most <see cref="MaxRefine"/>).
        /// Returns false when nothing is cut or the cut grid would pass <paramref name="maxCells"/> (the uniform grid stays).
        /// </summary>
        private static bool Grade(Solid solid, bool[] keep, int nx, int ny, int nz, ref double[] xs, ref double[] ys, ref double[] zs, int maxCells)
        {
            var fx = new int[nx];
            var fy = new int[ny];
            var fz = new int[nz];
            double hx = xs[1] - xs[0], hy = ys[1] - ys[0], hz = zs[1] - zs[0];
            bool Kept(int i, int j, int k) => i >= 0 && j >= 0 && k >= 0 && i < nx && j < ny && k < nz && keep[(k * ny + j) * nx + i];
            bool any = false;
            void Mark(int[] f, int at, int n, int cut)
            {
                for (int t = Math.Max(0, at - 1); t <= Math.Min(n - 1, at + 1); t++) f[t] = Math.Max(f[t], cut);
            }

            for (int k = 0; k < nz; k++)
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                if (keep[(k * ny + j) * nx + i]) continue;
                if (!Kept(i - 1, j, k) && !Kept(i + 1, j, k) && !Kept(i, j - 1, k) && !Kept(i, j + 1, k) && !Kept(i, j, k - 1) && !Kept(i, j, k + 1)) continue;
                var c = new Vec3(xs[i] + hx / 2, ys[j] + hy / 2, zs[k] + hz / 2);
                double d = solid.Distance(c);
                if (d <= 0) continue;
                double D(Vec3 e, double step) => (solid.Distance(c + e * step) + solid.Distance(c - e * step) - 2 * d) / (step * step);
                double dxx = D(Vec3.UnitX, hx / 2), dyy = D(Vec3.UnitY, hy / 2), dzz = D(Vec3.UnitZ, hz / 2);
                double lap = dxx + dyy + dzz;
                if (lap >= 0) continue;
                double radius = -1 / lap, h = Math.Max(hx, Math.Max(hy, hz));
                int cut = Math.Min(MaxRefine, (int)Math.Ceiling(CellsPerRadius * h / radius - 1e-9));
                if (cut < 2) continue;
                // along the axes the surface curves along (a hole through a plate curves across it, not through it)
                if (dxx < 0.25 * lap) Mark(fx, i, nx, cut);
                if (dyy < 0.25 * lap) Mark(fy, j, ny, cut);
                if (dzz < 0.25 * lap) Mark(fz, k, nz, cut);
                any = true;
            }

            if (!any) return false;
            {
                // An axis no concave surface curves along is cut too, to half as fine: cells cut three times along x and y
                // but left whole through a 1 mm plate were too slender for the hole's edge nodes to be moved onto the
                // circle (a few dozen stayed off it, the stress there read 5.6 % low).
                int most = 1;
                foreach (var f in new[] { fx, fy, fz })
                    foreach (int x in f) most = Math.Max(most, x);
                int least = (most + 1) / 2;
                foreach (var f in new[] { fx, fy, fz })
                {
                    bool touched = false;
                    foreach (int x in f) touched |= x > 1;
                    if (touched) continue;
                    for (int t = 0; t < f.Length; t++) f[t] = Math.Max(f[t], least);
                }
            }

            static int Count(int[] f)
            {
                int c = 0;
                foreach (int x in f) c += Math.Max(1, x);
                return c;
            }

            if ((long)Count(fx) * Count(fy) * Count(fz) > maxCells) return false;
            static double[] Cut(double[] lines, int[] f)
            {
                var l = new List<double> { lines[0] };
                for (int i = 0; i < f.Length; i++)
                {
                    int n = Math.Max(1, f[i]);
                    for (int p = 1; p < n; p++) l.Add(lines[i] + (lines[i + 1] - lines[i]) * p / n);
                    l.Add(lines[i + 1]);
                }

                return l.ToArray();
            }

            xs = Cut(xs, fx);
            ys = Cut(ys, fy);
            zs = Cut(zs, fz);
            return true;
        }

        private static TetMesh BuildFromCells(double[] xs, double[] ys, double[] zs, bool[] keep)
        {
            int nx = xs.Length - 1, ny = ys.Length - 1, nz = zs.Length - 1;
            var mesh = new TetMesh();
            var index = new Dictionary<long, int>();
            int Node(int i, int j, int k)
            {
                long key = ((long)k * (ny + 1) + j) * (nx + 1) + i;
                if (index.TryGetValue(key, out int n)) return n;
                n = mesh.Nodes.Count;
                mesh.Nodes.Add(new Vec3(xs[i], ys[j], zs[k]));
                index[key] = n;
                return n;
            }

            // Kuhn subdivision: 6 tetrahedra along the 000→111 diagonal, one per axis permutation.
            int[][] perms = { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };
            var corner = new int[8];
            for (int k = 0; k < nz; k++)
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                if (!keep[(k * ny + j) * nx + i]) continue;
                for (int c = 0; c < 8; c++) corner[c] = Node(i + (c & 1), j + ((c >> 1) & 1), k + ((c >> 2) & 1));
                foreach (var p in perms)
                {
                    int v0 = 0, v1 = 1 << p[0], v2 = v1 | (1 << p[1]), v3 = 7;
                    var e = new[] { corner[v0], corner[v1], corner[v2], corner[v3] };
                    if (TetVolume(mesh.Nodes[e[0]], mesh.Nodes[e[1]], mesh.Nodes[e[2]], mesh.Nodes[e[3]]) < 0) (e[1], e[2]) = (e[2], e[1]);
                    mesh.Elements.Add(e);
                }
            }

            return mesh;
        }

        private static long FaceKey(int a, int b, int c)
        {
            if (a > b) (a, b) = (b, a);
            if (b > c) (b, c) = (c, b);
            if (a > b) (a, b) = (b, a);
            return ((long)a << 42) | ((long)b << 21) | (uint)c;
        }

        private static long EdgeKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

        private static readonly int[][] Faces = { new[] { 1, 2, 3 }, new[] { 0, 3, 2 }, new[] { 0, 1, 3 }, new[] { 0, 2, 1 } };

        /// <summary>Boundary faces of the corner mesh (faces used by exactly one element), outward oriented.</summary>
        private List<(int Element, int Face)> BoundaryFaces()
        {
            var count = new Dictionary<long, (int Element, int Face, int Count)>();
            for (int e = 0; e < Elements.Count; e++)
            {
                var el = Elements[e];
                for (int f = 0; f < 4; f++)
                {
                    var fc = Faces[f];
                    long key = FaceKey(el[fc[0]], el[fc[1]], el[fc[2]]);
                    count[key] = count.TryGetValue(key, out var x) ? (x.Element, x.Face, x.Count + 1) : (e, f, 1);
                }
            }

            var list = new List<(int, int)>();
            foreach (var kv in count)
            {
                if (kv.Value.Count == 1) list.Add((kv.Value.Element, kv.Value.Face));
            }

            list.Sort((a, b) => a.Item1 != b.Item1 ? a.Item1.CompareTo(b.Item1) : a.Item2.CompareTo(b.Item2));
            return list;
        }

        /// <summary>Moves boundary corner nodes onto the solid's surface where no element degenerates.</summary>
        private void Snap(Solid solid)
        {
            var boundary = new SortedSet<int>();
            foreach (var (e, f) in BoundaryFaces())
            foreach (int c in Faces[f])
                boundary.Add(Elements[e][c]);
            var incident = new List<int>[Nodes.Count];
            for (int e = 0; e < Elements.Count; e++)
            foreach (int n in Elements[e])
                (incident[n] ??= new List<int>()).Add(e);
            var original = new double[Elements.Count];
            for (int e = 0; e < Elements.Count; e++) original[e] = Vol(e);
            double h = ElementSize;
            int failed = 0;
            foreach (int n in boundary)
            {
                var p = Nodes[n];
                double d = solid.Distance(p);
                if (Math.Abs(d) < 1e-9 * h || Math.Abs(d) > 1.2 * h) continue;
                var target = solid.Project(p, h);
                if ((target - p).Length > 1.5 * h) continue;
                bool ok = false;
                foreach (double f in SnapSteps)
                {
                    Nodes[n] = p + (target - p) * f;
                    ok = true;
                    foreach (int e in incident[n])
                    {
                        if (Vol(e) < 0.08 * original[e] || ScaledJacobian(e) < SnapQuality)
                        {
                            ok = false;
                            break;
                        }
                    }

                    if (ok) break;
                }

                if (!ok)
                {
                    Nodes[n] = p;
                    failed++;
                }
            }

            UnsnappedNodes = failed;
        }

        /// <summary>
        /// [fem] The scaled Jacobian a boundary node's move onto the surface must leave every element at it (d5-2): slivers it
        /// made before (a sphere's mesh had 2.4 % of its elements under 0.1, the worst 0.05, all on the surface where the
        /// peak stress is read) now keep the node a little off the surface instead.
        /// </summary>
        internal static double SnapQuality = 0.1;

        /// <summary>How far along its way onto the surface a boundary node is tried, all the way first.</summary>
        private static readonly double[] SnapSteps = { 1.0, 0.9, 0.8, 0.7, 0.55, 0.4 };

        /// <summary>An element's scaled Jacobian at its worst corner, its corners only (1 regular, 0 flat; see <see cref="MeshQuality"/>).</summary>
        private double ScaledJacobian(int e)
        {
            var el = Elements[e];
            double six = Math.Abs(6 * TetVolume(Nodes[el[0]], Nodes[el[1]], Nodes[el[2]], Nodes[el[3]])), worst = double.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                double lengths = 1;
                for (int j = 0; j < 4; j++)
                    if (j != i) lengths *= (Nodes[el[j]] - Nodes[el[i]]).Length;
                worst = Math.Min(worst, lengths > 0 ? Math.Sqrt(2) * six / lengths : 0);
            }

            return worst;
        }

        private double Vol(int e)
        {
            var el = Elements[e];
            return TetVolume(Nodes[el[0]], Nodes[el[1]], Nodes[el[2]], Nodes[el[3]]);
        }

        /// <summary>Adds the six mid-edge nodes per element; boundary mid nodes follow a curved surface.</summary>
        private void MakeQuadratic(Solid? solid)
        {
            var boundaryEdges = new HashSet<long>();
            if (solid != null)
            {
                foreach (var (e, f) in BoundaryFaces())
                {
                    var fc = Faces[f];
                    var el = Elements[e];
                    boundaryEdges.Add(EdgeKey(el[fc[0]], el[fc[1]]));
                    boundaryEdges.Add(EdgeKey(el[fc[1]], el[fc[2]]));
                    boundaryEdges.Add(EdgeKey(el[fc[2]], el[fc[0]]));
                }
            }

            var mids = new Dictionary<long, int>();
            for (int e = 0; e < Elements.Count; e++)
            {
                var el = Elements[e];
                var q = new int[10];
                Array.Copy(el, q, 4);
                for (int k = 0; k < 6; k++)
                {
                    int a = el[Edges[k, 0]], b = el[Edges[k, 1]];
                    long key = EdgeKey(a, b);
                    if (!mids.TryGetValue(key, out int m))
                    {
                        var mid = (Nodes[a] + Nodes[b]) * 0.5;
                        if (solid != null && boundaryEdges.Contains(key))
                        {
                            double len = (Nodes[a] - Nodes[b]).Length;
                            var t = solid.Project(mid, ElementSize);
                            if ((t - mid).Length < 0.2 * len) mid = t;
                        }

                        m = Nodes.Count;
                        Nodes.Add(mid);
                        mids[key] = m;
                    }

                    q[4 + k] = m;
                }

                Elements[e] = q;
            }

            Order = 2;
            if (solid != null) StraightenBadElements();
        }

        /// <summary>Mid-edge nodes put back on the straight edge because the curved element would have been distorted.</summary>
        public int StraightenedNodes { get; private set; }

        /// <summary>
        /// A curved (T10) element is only valid while its Jacobian stays positive and well away from zero everywhere inside
        /// it; moving mid-edge nodes onto the true surface next to an already snapped, thin corner element can nearly fold
        /// it, and the stresses there blow up (a 0.02 mm displacement read as 10¹³ MPa). Each element is checked at its
        /// corners, mid-edges and centre; where the Jacobian drops below a fifth of the straight element's, its mid-edge
        /// nodes go back to the straight midpoints (always valid when the corners are).
        /// </summary>
        private void StraightenBadElements()
        {
            var straight = new HashSet<int>();
            for (int pass = 0; pass < 4; pass++)
            {
                bool changed = false;
                foreach (var q in Elements)
                {
                    double vol = TetVolume(Nodes[q[0]], Nodes[q[1]], Nodes[q[2]], Nodes[q[3]]);
                    double reference = 6 * Math.Abs(vol);
                    if (reference <= 0) continue;
                    double worst = double.MaxValue;
                    foreach (var l in Probes) worst = Math.Min(worst, DetJ(q, l) * Math.Sign(vol));
                    if (worst >= 0.2 * reference) continue;
                    for (int k = 0; k < 6; k++)
                    {
                        int m = q[4 + k];
                        var mid = (Nodes[q[Edges[k, 0]]] + Nodes[q[Edges[k, 1]]]) * 0.5;
                        if ((Nodes[m] - mid).LengthSquared < 1e-24) continue;
                        Nodes[m] = mid;
                        straight.Add(m);
                        changed = true;
                    }
                }

                if (!changed) break;
            }

            StraightenedNodes = straight.Count;
        }

        /// <summary>det(∂x/∂ξ) of a T10 element at volume coordinates l (ξ = L2, L3, L4).</summary>
        private double DetJ(int[] q, double[] l)
        {
            // dN/dL_i for every node, then dx/dξ_a = Σ x (dN/dL_{a+1} − dN/dL_1).
            var j = new double[9];
            void Add(Vec3 x, double d1, double d2, double d3, double d4)
            {
                double a = d2 - d1, b = d3 - d1, c = d4 - d1;
                j[0] += x.X * a; j[1] += x.X * b; j[2] += x.X * c;
                j[3] += x.Y * a; j[4] += x.Y * b; j[5] += x.Y * c;
                j[6] += x.Z * a; j[7] += x.Z * b; j[8] += x.Z * c;
            }

            for (int i = 0; i < 4; i++)
            {
                double d = 4 * l[i] - 1;
                Add(Nodes[q[i]], i == 0 ? d : 0, i == 1 ? d : 0, i == 2 ? d : 0, i == 3 ? d : 0);
            }

            for (int k = 0; k < 6; k++)
            {
                int a = Edges[k, 0], b = Edges[k, 1];
                var dl = new double[4];
                dl[a] = 4 * l[b];
                dl[b] = 4 * l[a];
                Add(Nodes[q[4 + k]], dl[0], dl[1], dl[2], dl[3]);
            }

            return j[0] * (j[4] * j[8] - j[5] * j[7]) - j[1] * (j[3] * j[8] - j[5] * j[6]) + j[2] * (j[3] * j[7] - j[4] * j[6]);
        }

        private void FindSurface()
        {
            Surface.Clear();
            SurfaceNodes.Clear();
            var edgeMid = new Dictionary<long, int>();
            if (Order == 2)
            {
                foreach (var el in Elements)
                    for (int k = 0; k < 6; k++)
                        edgeMid[EdgeKey(el[Edges[k, 0]], el[Edges[k, 1]])] = el[4 + k];
            }

            foreach (var (e, f) in BoundaryFaces())
            {
                var el = Elements[e];
                var fc = Faces[f];
                int a = el[fc[0]], b = el[fc[1]], c = el[fc[2]];
                // Outward: the normal must point away from the fourth vertex.
                int opp = el[f];
                var n = (Nodes[b] - Nodes[a]).Cross(Nodes[c] - Nodes[a]);
                if (n.Dot(Nodes[opp] - Nodes[a]) > 0) (b, c) = (c, b);
                int ab = -1, bc = -1, ca = -1;
                if (Order == 2)
                {
                    ab = edgeMid[EdgeKey(a, b)];
                    bc = edgeMid[EdgeKey(b, c)];
                    ca = edgeMid[EdgeKey(c, a)];
                }

                Surface.Add(new[] { a, b, c, ab, bc, ca });
                SurfaceNodes.Add(a);
                SurfaceNodes.Add(b);
                SurfaceNodes.Add(c);
                if (ab >= 0)
                {
                    SurfaceNodes.Add(ab);
                    SurfaceNodes.Add(bc);
                    SurfaceNodes.Add(ca);
                }
            }
        }
    }
}
