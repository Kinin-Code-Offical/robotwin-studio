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

        private MeshSkin? _skin;

        /// <summary>[hf-render] The finished mesh's surface as loads are put on it (made once, then shared).</summary>
        /// <summary>[render-bellek] Room for a load put on its surface, for the next one: a render puts tens of thousands, on every core.</summary>
        internal System.Collections.Concurrent.ConcurrentBag<ElasticModel.SurfacePatch> Rooms { get; } = new System.Collections.Concurrent.ConcurrentBag<ElasticModel.SurfacePatch>();

        internal MeshSkin Skin => System.Threading.LazyInitializer.EnsureInitialized(ref _skin, () => new MeshSkin(this))!;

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
        /// [kose-butce] The most the cuts round concave surfaces may make of the part's cells: this many times as many. A cut runs
        /// along a whole line of cells, so a part with concave corners all over (a printed clip: 161 of them, sharp) came out
        /// cut 21 times over, 1309 cells to 27 489 and 99 thousand elements. The cuts go first where the surface has a radius
        /// of its own (a hole, a fillet: the stress there is what the cut finds), last at sharp inner corners, where it never
        /// settles however fine the cells; what passes the budget is left uncut (where its step is deeper than a quarter of a
        /// cell, the whole part is laid again on finer cells, as for any hollow). A small grid is cut as far as
        /// <see cref="GradeFloor"/> cells whatever its own count: a tube on cells as large as its wall is thick lost 14 % of
        /// its volume on four times its 45 cells.
        /// </summary>
        public const double GradeBudget = 4;

        /// <summary>[kose-butce] How many of the part's cells the cuts may make whatever its own count.</summary>
        public const int GradeFloor = 4000;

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
            // [ince-gorus] a part made of walls these cells do not see is looked through finely enough for them
            double sight = Sight;
            bool turned = false;
            if (!(solid is BoxShellSolid) && !(solid is TubeSolid))
            {
                bool free = regions == null && atX == null && atY == null && atZ == null;
                TetMesh? sheet = null;
                if (ThinWalls(solid, h) is { } thin) sight = Math.Max(Sight, 8 * h / thin.Thick);
                else if (RoundWalls(solid, h) is { } round)
                {
                    // [kabuk-boy] a turned part that is one sheet made thick (a bowl, a dome, an open pipe): through its walls, as any sheet
                    // (TetMesh.Sheet.cs); on rings the cells climbed a bowl's curved section, and a 1.5 mm hemisphere took 59 thousand elements
                    // and five minutes where its walls take 16 thousand and seconds. One that is not a single sheet is turned on rings
                    if (free && solid is MeshSolid turnedSheet && SidesOf(turnedSheet) is { } sides) sheet = Sheet(sides, h);
                    if (sheet == null) (sight, turned) = (Math.Max(Sight, 8 * h / round.Thick), true);   // [donel-ag] turned on rings
                }
                else if (free && SheetWalls(solid, h) != null) sheet = Sheet(SidesOf((MeshSolid)solid)!, h);   // [tabaka-ag] one sheet made thick

                if (sheet != null)
                {
                    // through its walls (TetMesh.Sheet.cs)
                    if (order == 2) sheet.MakeQuadratic(solid);
                    sheet.FindSurface();
                    return sheet;
                }
            }

            var mesh = Lay(solid, h, order, maxCells, regions, atX, atY, atZ, sight, turned);
            if (regions != null || atX != null || atY != null || atZ != null) return mesh;

            // [ag-kenar] a round wall on cells as large as it is thick can leave a hollow no node reaches (a tube a wall and a half of a cell
            // thick came out cut half through at 45°): the cells a fifth finer, until none is deeper than a few tenths of a cell
            double cell = h;
            int idle = 0;
            for (int t = 0; t < 3 && mesh.Deepest > DeepestHollow * mesh.ElementSize && mesh.Elements.Count < 60000; t++)
            {
                var finer = Lay(solid, cell *= 0.8, order, maxCells, null, null, null, null, sight, turned);
                // [koni-ag] deeper than a whole cell and no better on finer ones: not a hollow between the cells but a model whose shells
                // run through each other; finer ones yet cost and change nothing
                bool hopeless = mesh.Deepest > mesh.ElementSize && finer.Deepest > 0.95 * mesh.Deepest;
                // [kama-ucu] and worth its cost only where it is smoother for its cells as well: corners that the cells climb in steps stay a third
                // of a cell deep on any, and a circuit board's mesh went from 3700 elements to 25 000 for nothing
                double rough = finer.Deepest / finer.ElementSize;
                if (rough <= DeepestHollow || rough < 0.8 * mesh.Deepest / mesh.ElementSize) (mesh, idle) = (finer, 0);
                else idle++;
                if (hopeless || idle == 2) break;
            }

            return mesh;
        }

        /// <summary>[ag-kenar] How deep a hollow, or how tall a step, the mesh's surface may be left with, in cells.</summary>
        private const double DeepestHollow = 0.25;

        /// <summary>[ag-kenar] The farthest the boundary, a corner left off it or the middle of a face, lies from the part's surface (m).</summary>
        internal double Deepest { get; private set; }

        private static TetMesh Lay(Solid solid, double h, int order, int maxCells, IReadOnlyList<RefineRegion>? regions,
            IReadOnlyList<double>? atX, IReadOnlyList<double>? atY, IReadOnlyList<double>? atZ, double sight = Sight, bool turned = false)
        {
            if (atX == null && atY == null && atZ == null && solid.Aligned() is { } own)
            {
                // [ag-cerceve] a part lying askew: meshed in its own axes (TetMesh.Frame.cs) and turned back
                var straight = Lay(own.Solid, h, order, maxCells, Turned(regions, own.Turn), null, null, null, sight, turned);
                var back = own.Turn.Transpose();
                for (int n = 0; n < straight.Nodes.Count; n++) straight.Nodes[n] = back * straight.Nodes[n];
                return straight;
            }

            if (solid is TubeSolid tube && atX == null && atY == null && atZ == null)   // [boru-gerilme] TetMesh.Tube.cs
            {
                var round = Tube(tube, h);
                if (regions != null && regions.Count > 0) round.Bisect(solid, regions, 2 * maxCells);
                if (order == 2) round.MakeQuadratic(solid);
                round.FindSurface();
                return round;
            }

            if (solid is BoxShellSolid shell && atX == null && atY == null && atZ == null)   // [kabuk-gerilme] TetMesh.BoxShell.cs
            {
                var box = BoxShell(shell, h, maxCells, regions);
                if (order == 2) box.MakeQuadratic(solid);
                box.FindSurface();
                return box;
            }

            // [donel-ag] a rod a few cells across, or a part of round walls thinner than its cells, turned about an axis: turned on rings (TetMesh.Revolved.cs)
            if (atX == null && atY == null && atZ == null && (turned || solid is CylinderSolid rod && 2 * rod.Radius < RodCells * h))
            {
                if (TurnedAbout(solid) is { } turn && Revolved(turn, h, sight, maxCells) is { } spun)
                {
                    if (regions != null && regions.Count > 0) spun.Bisect(solid, regions, 2 * maxCells);
                    if (order == 2) spun.MakeQuadratic(solid);
                    spun.FindSurface();
                    spun.Deepest = Math.Max(spun.Deepest, spun.FarthestFace(solid));
                    return spun;
                }

                // not turned after all: the grid looks through it as it did, not as finely as its round walls asked (it climbed them on
                // eighty thousand elements, in minutes and gigabytes)
                sight = Sight;
            }

            var b = solid.Bounds;
            var size = b.Size;
            double[] xs, ys, zs;
            int nx, ny, nz;
            for (double cell = h; ; cell *= 1.1)
            {
                // [ag-cerceve] the lines lie on the part's flat faces
                xs = LinesOn(b.Min.X, b.Max.X, cell, FlatsAlong(solid, 0, cell));
                ys = LinesOn(b.Min.Y, b.Max.Y, cell, FlatsAlong(solid, 1, cell));
                zs = LinesOn(b.Min.Z, b.Max.Z, cell, FlatsAlong(solid, 2, cell));
                (nx, ny, nz) = (xs.Length - 1, ys.Length - 1, zs.Length - 1);
                if ((long)nx * ny * nz <= maxCells) break;
                h = cell * 1.1;
            }

            double hx = size.X / Math.Max(1, Math.Round(size.X / h)), hy = size.Y / Math.Max(1, Math.Round(size.Y / h)), hz = size.Z / Math.Max(1, Math.Round(size.Z / h));
            var keep = KeepInside(solid, xs, ys, zs);

            // Cells joined only at an edge or a corner, or not at all (a servo's case, flange and horn as separate pieces),
            // would be mechanisms or floating islands: the stiffness matrix is singular and the stresses meaningless. Only the
            // largest face-connected piece is meshed; loads on what is left out go to the nearest surface of the rest.
            int dropped = KeepLargestPiece(keep, nx, ny, nz);
            if (Grade(solid, keep, nx, ny, nz, ref xs, ref ys, ref zs, maxCells))
            {
                nx = xs.Length - 1;
                ny = ys.Length - 1;
                nz = zs.Length - 1;
                keep = KeepInside(solid, xs, ys, zs);
                dropped = KeepLargestPiece(keep, nx, ny, nz);
            }

            // [ince-cidar] the walls these cells would miss, cut finer (TetMesh.Thin.cs); then the floating pieces are told apart
            if (CutThinWalls(solid, dropped > 0 ? KeepInside(solid, xs, ys, zs) : keep, ref xs, ref ys, ref zs, maxCells, sight, out double filled) is { } thin)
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
                keep = KeepInside(solid, xs, ys, zs);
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
                keep = KeepInside(solid, xs, ys, zs);
                dropped = KeepLargestPiece(keep, nx, ny, nz);
            }

            var mesh = BuildFromCells(xs, ys, zs, keep);
            mesh.DroppedCells = dropped;
            mesh.Filled = filled;
            mesh.ElementSize = Math.Min(hx, Math.Min(hy, hz));
            mesh.MinElementSize = Math.Min(Finest(xs), Math.Min(Finest(ys), Finest(zs)));
            bool planes = atX != null || atY != null || atZ != null;
            mesh._sound = mesh.Sound();
            mesh.Snap(solid, planes);
            for (int t = 0; t < 4 && !planes && mesh._unsnapped.Count > 0; t++)
            {
                for (int u = 0; u < 3 && mesh._unsnapped.Count > 0 && mesh.Peel(solid); u++) mesh.Snap(solid, planes);
                if (mesh._unsnapped.Count == 0 || !mesh.Join(solid)) break;
                mesh.Snap(solid, planes);
            }

            if (!planes) mesh.Smooth(solid);
            if (order == 2) mesh.MakeQuadratic(solid);
            mesh.FindSurface();
            mesh.Deepest = Math.Max(mesh.Deepest, Math.Max(Farthest(solid, mesh._unsnapped.Count, i => mesh.Nodes[mesh._unsnapped[i]]), mesh.FarthestFace(solid)));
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
        /// [kose-butce] Within <see cref="GradeBudget"/> times the part's cells (or <see cref="GradeFloor"/>): the places with the
        /// largest radius first, a sharp inner corner (its radius a fraction of a cell) last; those past it are left uncut.
        /// Returns false when nothing is cut.
        /// </summary>
        private static bool Grade(Solid solid, bool[] keep, int nx, int ny, int nz, ref double[] xs, ref double[] ys, ref double[] zs, int maxCells)
        {
            double[] x0 = xs, y0 = ys, z0 = zs;
            bool Kept(int i, int j, int k) => i >= 0 && j >= 0 && k >= 0 && i < nx && j < ny && k < nz && keep[(k * ny + j) * nx + i];
            var seeds = new List<(int I, int J, int K, int Class, int Cut, bool X, bool Y, bool Z)>();
            for (int k = 0; k < nz; k++)
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                if (keep[(k * ny + j) * nx + i]) continue;
                if (!Kept(i - 1, j, k) && !Kept(i + 1, j, k) && !Kept(i, j - 1, k) && !Kept(i, j + 1, k) && !Kept(i, j, k - 1) && !Kept(i, j, k + 1)) continue;
                double hx = x0[i + 1] - x0[i], hy = y0[j + 1] - y0[j], hz = z0[k + 1] - z0[k];
                var c = new Vec3((x0[i] + x0[i + 1]) / 2, (y0[j] + y0[j + 1]) / 2, (z0[k] + z0[k + 1]) / 2);
                double d = solid.Distance(c);
                if (d <= 0) continue;
                double D(Vec3 e, double step) => (solid.Distance(c + e * step) + solid.Distance(c - e * step) - 2 * d) / (step * step);
                double dxx = D(Vec3.UnitX, hx / 2), dyy = D(Vec3.UnitY, hy / 2), dzz = D(Vec3.UnitZ, hz / 2);
                double lap = dxx + dyy + dzz;
                if (lap >= 0) continue;
                double radius = -1 / lap, h = Math.Max(hx, Math.Max(hy, hz));
                int cut = Math.Min(MaxRefine, (int)Math.Ceiling(CellsPerRadius * h / radius - 1e-5));
                if (cut < 2) continue;
                // along the axes the surface curves along (a hole through a plate curves across it, not through it)
                // its radius against the cell in quarter octaves: a part moved, turned onto other axes or scaled keeps its classes
                seeds.Add((i, j, k, (int)Math.Floor(4 * Math.Log(radius / h, 2)), cut, dxx < 0.2501 * lap, dyy < 0.2501 * lap, dzz < 0.2501 * lap));
            }

            if (seeds.Count == 0) return false;
            // [kose-butce] the largest radius first (a stable sort: of one class, the grid's order)
            var order = new List<int>(seeds.Count);
            for (int n = 0; n < seeds.Count; n++) order.Add(n);
            order.Sort((a, b) => seeds[a].Class != seeds[b].Class ? seeds[b].Class.CompareTo(seeds[a].Class) : a.CompareTo(b));

            // the cuts the first `count` of them ask for
            (int[] X, int[] Y, int[] Z) Cuts(int count)
            {
                var fx = new int[nx];
                var fy = new int[ny];
                var fz = new int[nz];
                static void Mark(int[] f, int at, int cut)
                {
                    for (int t = Math.Max(0, at - 1); t <= Math.Min(f.Length - 1, at + 1); t++) f[t] = Math.Max(f[t], cut);
                }

                for (int n = 0; n < count; n++)
                {
                    var sd = seeds[order[n]];
                    if (sd.X) Mark(fx, sd.I, sd.Cut);
                    if (sd.Y) Mark(fy, sd.J, sd.Cut);
                    if (sd.Z) Mark(fz, sd.K, sd.Cut);
                }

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

                return (fx, fy, fz);
            }

            static int Count(int[] f)
            {
                int c = 0;
                foreach (int x in f) c += Math.Max(1, x);
                return c;
            }

            // [kose-butce] the part's own cells, what its elements come of: a hollow cone stands in a box of air, and counted with
            // that air it was not cut at all, its volume 4 % over (the grid as a whole stays within maxCells)
            int kept = 0;
            foreach (bool k in keep)
                if (k)
                    kept++;
            double limit = Math.Max(GradeFloor, GradeBudget * kept);
            bool Fits(int count)
            {
                var (fx, fy, fz) = Cuts(count);
                if ((double)Count(fx) * Count(fy) * Count(fz) > maxCells) return false;
                double cells = 0;
                for (int k = 0; k < nz; k++)
                for (int j = 0; j < ny; j++)
                {
                    double row = Math.Max(1, fz[k]) * Math.Max(1, fy[j]);
                    for (int i = 0; i < nx; i++)
                        if (keep[(k * ny + j) * nx + i])
                            cells += row * Math.Max(1, fx[i]);
                }

                return cells <= limit;
            }

            int taken = seeds.Count;
            if (!Fits(taken))
            {
                // a whole class at a time, as long as the budget holds them: where to stop then depends on no seed's place among its
                // like ones (a tube moved by a few millimetres, its walls' radii a last bit apart, was cut to 11 010 nodes and to 4106)
                taken = 0;
                for (int n = 0; n < seeds.Count;)
                {
                    int end = n;
                    while (end < seeds.Count && seeds[order[end]].Class == seeds[order[n]].Class) end++;
                    if (!Fits(end)) break;
                    taken = n = end;
                }
            }

            if (taken == 0) return false;
            var (cx, cy, cz) = Cuts(taken);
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

            xs = Cut(xs, cx);
            ys = Cut(ys, cy);
            zs = Cut(zs, cz);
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

        private static long EdgeKey(int a, int b) => PairKeys.Edge(a, b);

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
        private void Snap(Solid solid, bool planes)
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
            var rims = Rims(solid);
            var sides = Sides();
            var left = new List<int>(boundary);
            double Worst(int n)
            {
                double w = double.MaxValue;
                foreach (int e in incident[n]) w = Math.Min(w, Vol(e) < 0.08 * original[e] ? -1 : ScaledJacobian(e));
                return w;
            }

            // [ag-kenar] a node an element keeps off the surface is tried again once the ones round it have moved and the nodes inside have given way
            for (int pass = 0; pass < SnapPasses && left.Count > 0; pass++)
            {
                var kept = new List<int>();
                // where each goes: a node moves in its own turn only, so all are asked before the first does
                var goes = new Vec3?[left.Count];
                Each(goes.Length, i =>
                {
                    int n = left[i];
                    var p = Nodes[n];
                    if (rims.TryGetValue(n, out var rim) && RimAt(solid, p, rim.Out, rim.Side, h) is { } edge)
                    {
                        if (!((edge - p).Length < 1e-9 * h)) goes[i] = edge;   // on a flat face's edge: along the face, onto the edge
                        return;
                    }

                    double d = solid.Distance(p);
                    if (Math.Abs(d) < 1e-9 * h || Math.Abs(d) > 1.2 * h) return;
                    var on = Onto(solid, n, sides, h);
                    if (!((on - p).Length > 1.5 * h)) goes[i] = on;
                });
                for (int i = 0; i < goes.Length; i++)
                {
                    if (!(goes[i] is { } target)) continue;
                    int n = left[i];
                    var p = Nodes[n];
                    bool ok = false;
                    foreach (double f in SnapSteps)
                    {
                        Nodes[n] = p + (target - p) * f;
                        ok = Worst(n) >= _sound;
                        if (ok && f == 1) break;
                        if (!ok) continue;
                        kept.Add(n);
                        break;
                    }

                    if (ok) continue;
                    Nodes[n] = p;
                    kept.Add(n);
                }

                left = kept;
                if (planes || left.Count == 0 || pass == SnapPasses - 1) continue;

                // the inner nodes beside them to the middle of their neighbours, where that betters their worst element
                var inner = new SortedSet<int>();
                foreach (int n in left)
                    foreach (int e in incident[n])
                        foreach (int m in Elements[e])
                            if (!boundary.Contains(m)) inner.Add(m);
                foreach (int m in inner)
                {
                    var p = Nodes[m];
                    var sum = Vec3.Zero;
                    int count = 0;
                    foreach (int e in incident[m])
                        foreach (int o in Elements[e])
                            if (o != m)
                            {
                                sum += Nodes[o];
                                count++;
                            }

                    double before = Worst(m);
                    foreach (double f in new[] { 0.6, 0.3 })
                    {
                        Nodes[m] = p + (sum / count - p) * f;
                        if (Worst(m) > before) break;
                        Nodes[m] = p;
                    }
                }
            }

            _unsnapped = left;
            var far = new bool[left.Count];
            Each(far.Length, i => far[i] = Math.Abs(solid.Distance(Nodes[left[i]])) > 0.02 * h);
            UnsnappedNodes = Array.FindAll(far, f => f).Length;
        }

        private List<int> _unsnapped = new List<int>();
        private double _sound = SnapQuality;

        /// <summary>[ag-kenar] What an element must keep: <see cref="SnapQuality"/>, or where the cells themselves are hardly better (a thin wall one cell deep) half of what their own elements have.</summary>
        private double Sound()
        {
            double least = double.MaxValue;
            for (int e = 0; e < Elements.Count; e++) least = Math.Min(least, ScaledJacobian(e));
            return least > 1.2 * SnapQuality ? SnapQuality : 0.5 * least;
        }

        /// <summary>[ag-kenar] How many times the boundary is gone over.</summary>
        private const int SnapPasses = 6;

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

            var rims = solid != null ? Rims(solid) : null;
            var mids = new Dictionary<long, int>();
            var curved = new List<(int Mid, int A, int B)>();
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
                        m = Nodes.Count;
                        Nodes.Add((Nodes[a] + Nodes[b]) * 0.5);
                        mids[key] = m;
                        if (solid != null && boundaryEdges.Contains(key)) curved.Add((m, a, b));
                    }

                    q[4 + k] = m;
                }

                Elements[e] = q;
            }

            var onto = new Vec3[curved.Count];
            Each(onto.Length, i =>
            {
                var (m, a, b) = curved[i];
                var mid = Nodes[m];
                double len = (Nodes[a] - Nodes[b]).Length;
                // [ag-kenar] along a round face's edge the middle is on the face already: it goes out to the edge with its ends
                var t = rims!.TryGetValue(a, out var ra) && rims.TryGetValue(b, out var rb) && ra.Side.Dot(rb.Side) > 0.5 && ra.Out[0].Dot(rb.Out[0]) > 0.9 && Math.Abs((Nodes[a] - Nodes[b]).Dot(ra.Out[0])) < 1e-9 * len
                                    && RimAt(solid, mid, new List<Vec3> { ra.Out[0] }, (ra.Side + rb.Side).Normalized(), ElementSize) is { } edge && (edge - mid).Length < 0.15 * len
                    ? edge
                    : solid!.Project(mid, ElementSize);
                onto[i] = (t - mid).Length < 0.2 * len ? t : mid;
            });
            for (int i = 0; i < onto.Length; i++) Nodes[curved[i].Mid] = onto[i];

            Order = 2;
            if (solid != null) StraightenBadElements();
        }

        /// <summary>Mid-edge nodes put back on the straight edge because the curved element would have been distorted.</summary>
        public int StraightenedNodes { get; private set; }

        /// <summary>
        /// A curved (T10) element is only valid while its Jacobian stays positive and well away from zero everywhere inside
        /// it; moving mid-edge nodes onto the true surface next to an already snapped, thin corner element can nearly fold
        /// it, and the stresses there blow up (a 0.02 mm displacement read as 10¹³ MPa). Each element is checked at its
        /// corners, mid-edges and centre; where the Jacobian drops below a fifth of the straight element's, or near the tenth of its own highest that counts as poor, its mid-edge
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
                    double worst = double.MaxValue, most = 0;
                    foreach (var l in Probes)
                    {
                        double d = DetJ(q, l) * Math.Sign(vol);
                        (worst, most) = (Math.Min(worst, d), Math.Max(most, d));
                    }

                    if (worst >= 0.2 * reference && worst >= 1.2 * MeshQuality.PoorJacobianRatio * most) continue;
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
            Span<double> j = stackalloc double[9], dl = stackalloc double[4];
            static void Add(Span<double> j, Vec3 x, double d1, double d2, double d3, double d4)
            {
                double a = d2 - d1, b = d3 - d1, c = d4 - d1;
                j[0] += x.X * a; j[1] += x.X * b; j[2] += x.X * c;
                j[3] += x.Y * a; j[4] += x.Y * b; j[5] += x.Y * c;
                j[6] += x.Z * a; j[7] += x.Z * b; j[8] += x.Z * c;
            }

            for (int i = 0; i < 4; i++)
            {
                double d = 4 * l[i] - 1;
                Add(j, Nodes[q[i]], i == 0 ? d : 0, i == 1 ? d : 0, i == 2 ? d : 0, i == 3 ? d : 0);
            }

            for (int k = 0; k < 6; k++)
            {
                int a = Edges[k, 0], b = Edges[k, 1];
                dl.Clear();
                dl[a] = 4 * l[b];
                dl[b] = 4 * l[a];
                Add(j, Nodes[q[4 + k]], dl[0], dl[1], dl[2], dl[3]);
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
