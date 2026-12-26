using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [e-render-fizik] A regular grid of cells over a part's solid in its body's frame: which cells hold material, where they
    /// are, and the temperature anywhere in it from the cells' (trilinear between the cells' centres, the nearest cell's beyond
    /// the outer centres or beside an empty cell). Shared by the physics and a recording of it.
    /// </summary>
    public sealed class HeatGrid
    {
        public HeatGrid(int nx, int ny, int nz, Vec3 min, Vec3 max, int[] grid)
        {
            Nx = nx;
            Ny = ny;
            Nz = nz;
            Min = min;
            Max = max;
            Grid = grid;
            var where = new List<int>();
            for (int g = 0; g < grid.Length; g++)
                if (grid[g] >= 0) where.Add(g);
            Where = where.OrderBy(g => grid[g]).ToArray();
        }

        public int Nx { get; }
        public int Ny { get; }
        public int Nz { get; }

        /// <summary>The grid's box in its body's frame (m).</summary>
        public Vec3 Min { get; }

        public Vec3 Max { get; }

        /// <summary>Each grid place's cell ((i·Ny + j)·Nz + k → cell number), −1 where there is no material.</summary>
        public int[] Grid { get; }

        /// <summary>Each cell's grid place.</summary>
        public int[] Where { get; }

        public int Count => Where.Length;
        public Vec3 CellSize => new Vec3((Max.X - Min.X) / Nx, (Max.Y - Min.Y) / Ny, (Max.Z - Min.Z) / Nz);

        public int Place(int i, int j, int k) => (i * Ny + j) * Nz + k;

        /// <summary>A cell's centre in its body's frame (m).</summary>
        public Vec3 Centre(int cell)
        {
            int g = Where[cell], k = g % Nz, j = g / Nz % Ny, i = g / (Ny * Nz);
            var d = CellSize;
            return new Vec3(Min.X + (i + 0.5) * d.X, Min.Y + (j + 0.5) * d.Y, Min.Z + (k + 0.5) * d.Z);
        }

        /// <summary>The cell a point (body frame) is in, or the nearest one when its place holds no material.</summary>
        public int CellAt(Vec3 p)
        {
            var d = CellSize;
            int i = Math.Max(0, Math.Min(Nx - 1, (int)Math.Floor((p.X - Min.X) / d.X)));
            int j = Math.Max(0, Math.Min(Ny - 1, (int)Math.Floor((p.Y - Min.Y) / d.Y)));
            int k = Math.Max(0, Math.Min(Nz - 1, (int)Math.Floor((p.Z - Min.Z) / d.Z)));
            int c = Grid[Place(i, j, k)];
            if (c >= 0) return c;
            int best = 0;
            double near = double.MaxValue;
            for (int n = 0; n < Count; n++)
            {
                double s = (Centre(n) - p).LengthSquared;
                if (s >= near) continue;
                near = s;
                best = n;
            }

            return best;
        }

        /// <summary>A cell value at a point (body frame): trilinear between the cells' centres, over the cells that hold material.</summary>
        public double Interpolate(Func<int, double> valueOf, Vec3 p)
        {
            var d = CellSize;
            double u = (p.X - Min.X) / d.X - 0.5, v = (p.Y - Min.Y) / d.Y - 0.5, w = (p.Z - Min.Z) / d.Z - 0.5;
            u = Math.Max(0, Math.Min(Nx - 1, u));
            v = Math.Max(0, Math.Min(Ny - 1, v));
            w = Math.Max(0, Math.Min(Nz - 1, w));
            int i0 = Math.Min(Nx - 1, (int)Math.Floor(u)), j0 = Math.Min(Ny - 1, (int)Math.Floor(v)), k0 = Math.Min(Nz - 1, (int)Math.Floor(w));
            double fu = u - i0, fv = v - j0, fw = w - k0, sum = 0, weight = 0;
            for (int a = 0; a < 2; a++)
                for (int b = 0; b < 2; b++)
                    for (int c = 0; c < 2; c++)
                    {
                        int i = Math.Min(Nx - 1, i0 + a), j = Math.Min(Ny - 1, j0 + b), k = Math.Min(Nz - 1, k0 + c);
                        int cell = Grid[Place(i, j, k)];
                        if (cell < 0) continue;
                        double wt = (a == 0 ? 1 - fu : fu) * (b == 0 ? 1 - fv : fv) * (c == 0 ? 1 - fw : fw);
                        if (!(wt > 0)) continue;
                        sum += wt * valueOf(cell);
                        weight += wt;
                    }

            return weight > 0 ? sum / weight : valueOf(CellAt(p));
        }
    }

    public sealed partial class WorldPhysics
    {
        /// <summary>Convection the grid is sized for (W/m²K): still air with its radiation, or a light draught.</summary>
        public const double HeatFieldH = 25;

        /// <summary>
        /// The largest m·Δx a cell spans along an axis, m = √(h·P/(k·A)) the decay of a fin along it: the finite volumes then
        /// give the continuous fin within about (m·Δx)²/12, half a per cent.
        /// </summary>
        public const double HeatFieldStep = 0.25;

        /// <summary>The most cells along an axis and in all.</summary>
        public const int HeatFieldAxisCells = 24, HeatFieldMaxCells = 128;

        /// <summary>
        /// [e-render-fizik] A part's temperature field: a <see cref="HeatGrid"/> over its solid, each cell holding its share of
        /// the part's heat capacity (by the material in it) and its piece of the part's surface, joined to its neighbours by
        /// conduction k·A/Δx. A joint conducts through the cell at its anchor, a bearing heats the cell it turns in, a liquid
        /// the cells it wets, a jet the cell it hits; heat spread through the part (a circuit's loss, the gas in a vessel)
        /// goes to every cell by its capacity.
        /// </summary>
        public sealed class HeatField
        {
            internal HeatField(HeatGrid grid)
            {
                Grid = grid;
                int n = grid.Count;
                T = new double[n];
                T0 = new double[n];
                C = new double[n];
                Area = new double[n];
                Share = new double[n];
                Local = new double[n];
                Air = new double[n];
                Fill = new double[n];
            }

            public HeatGrid Grid { get; }
            public int Count => Grid.Count;

            /// <summary>Each cell's temperature now (°C).</summary>
            public double[] T { get; }

            /// <summary>Each cell's share of its place's volume that is material (0–1).</summary>
            public double[] Fill { get; }

            /// <summary>Each cell's heat capacity (J/K) and surface to the room (m²).</summary>
            public double[] C { get; }

            public double[] Area { get; }

            internal readonly double[] T0, Share, Local, Air;
            internal int[] NStart = Array.Empty<int>(), NCell = Array.Empty<int>();
            internal double[] NG = Array.Empty<double>();
            internal int Sweeps = 1;

            /// <summary>The liquids' wet area on each cell this step (m²), one array per liquid of its node's wet list.</summary>
            internal readonly List<double[]> WetShares = new List<double[]>();

            public double Hottest => T.Max();
            public double Coldest => T.Min();

            /// <summary>Its capacity-weighted mean (°C): the part's one temperature, its heat over its capacity.</summary>
            public double Mean()
            {
                double sum = 0, c = 0;
                for (int i = 0; i < T.Length; i++)
                {
                    sum += C[i] * T[i];
                    c += C[i];
                }

                return c > 0 ? sum / c : T.Average();
            }
        }

        /// <summary>
        /// [e-render-fizik] A part's field from its solid and material: along each axis as many cells as its fin decay asks for
        /// (<see cref="HeatFieldStep"/>; a steel cube or a short metal rod stays one temperature, a plastic part or a long thin
        /// metal one does not), each cell's material share sampled at 4×4×4 points; null when one cell does.
        /// </summary>
        internal static HeatField? BuildHeatField(SceneBody body, StructuralMaterial mat, double capacity, double area)
        {
            var solid = Analysis.Geometry.Solid.FromShape(body.EffectiveShape);
            double k = mat.Conductivity;
            if (solid == null || !(k > 0) || !(capacity > 0)) return null;
            var box = solid.Bounds;
            var s = box.Size;
            if (!(s.X > 0 && s.Y > 0 && s.Z > 0)) return null;
            // each axis's fin decay over its length, m·L
            double Decay(double len, double w1, double w2) => Math.Sqrt(HeatFieldH * 2 * (w1 + w2) / (k * w1 * w2)) * len;
            var decay = new[] { Decay(s.X, s.Y, s.Z), Decay(s.Y, s.Z, s.X), Decay(s.Z, s.X, s.Y) };
            var counts = decay.Select(m => (int)Math.Max(1, Math.Min(HeatFieldAxisCells, Math.Ceiling(m / HeatFieldStep - 1e-9)))).ToArray();
            // too many: the axis whose cells would stay finest gives one up (a long plastic bar keeps its cells along its
            // length, where it warms from one end, and gives up those across its width first)
            while (counts[0] * counts[1] * counts[2] > HeatFieldMaxCells)
            {
                int give = -1;
                for (int a = 0; a < 3; a++)
                    if (counts[a] > 1 && (give < 0 || decay[a] / (counts[a] - 1) < decay[give] / (counts[give] - 1))) give = a;
                counts[give]--;
            }

            int nx = counts[0], ny = counts[1], nz = counts[2];
            if (nx * ny * nz < 2) return null;
            var d = new Vec3(s.X / nx, s.Y / ny, s.Z / nz);
            var fill = new double[nx * ny * nz];
            var places = new int[fill.Length];
            int cells = 0;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int kk = 0; kk < nz; kk++)
                    {
                        int g = (i * ny + j) * nz + kk, inside = 0;
                        for (int a = 0; a < 4; a++)
                            for (int b = 0; b < 4; b++)
                                for (int c = 0; c < 4; c++)
                                {
                                    var p = new Vec3(box.Min.X + (i + (a + 0.5) / 4) * d.X, box.Min.Y + (j + (b + 0.5) / 4) * d.Y, box.Min.Z + (kk + (c + 0.5) / 4) * d.Z);
                                    if (solid.Contains(p)) inside++;
                                }

                        fill[g] = inside / 64.0;
                        places[g] = fill[g] > 0 ? cells++ : -1;
                    }

            if (cells < 2) return null;
            var f = new HeatField(new HeatGrid(nx, ny, nz, box.Min, box.Max, places));
            double total = 0;
            for (int g = 0; g < fill.Length; g++)
                if (places[g] >= 0)
                {
                    f.Fill[places[g]] = fill[g];
                    total += fill[g];
                }

            // capacity by the material in each cell; the surface by each cell's faces to no material, scaled to the part's
            var faces = new[] { d.Y * d.Z, d.Z * d.X, d.X * d.Y };
            var spans = new[] { d.X, d.Y, d.Z };
            var neighbours = new List<(int Cell, double G)>[cells];
            for (int c = 0; c < cells; c++) neighbours[c] = new List<(int, double)>();
            double exposed = 0;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int kk = 0; kk < nz; kk++)
                    {
                        int g = (i * ny + j) * nz + kk, c = places[g];
                        if (c < 0) continue;
                        f.C[c] = capacity * fill[g] / total;
                        f.Share[c] = fill[g] / total;
                        for (int axis = 0; axis < 3; axis++)
                            for (int dir = -1; dir <= 1; dir += 2)
                            {
                                int ii = i + (axis == 0 ? dir : 0), jj = j + (axis == 1 ? dir : 0), kn = kk + (axis == 2 ? dir : 0);
                                int other = ii < 0 || jj < 0 || kn < 0 || ii >= nx || jj >= ny || kn >= nz ? -1 : places[(ii * ny + jj) * nz + kn];
                                if (other < 0)
                                {
                                    f.Area[c] += faces[axis] * fill[g];
                                    exposed += faces[axis] * fill[g];
                                }
                                else if (dir > 0)
                                {
                                    double share = Math.Min(fill[g], fill[(ii * ny + jj) * nz + kn]);
                                    double conductance = k * faces[axis] * share / spans[axis];
                                    neighbours[c].Add((other, conductance));
                                    neighbours[other].Add((c, conductance));
                                }
                            }
                    }

            for (int c = 0; c < cells; c++) f.Area[c] = exposed > 0 ? f.Area[c] * area / exposed : area * f.Share[c];
            f.NStart = new int[cells + 1];
            for (int c = 0; c < cells; c++) f.NStart[c + 1] = f.NStart[c] + neighbours[c].Count;
            f.NCell = new int[f.NStart[cells]];
            f.NG = new double[f.NStart[cells]];
            double ratio = 0;
            for (int c = 0; c < cells; c++)
            {
                double sum = 0;
                for (int n = 0; n < neighbours[c].Count; n++)
                {
                    f.NCell[f.NStart[c] + n] = neighbours[c][n].Cell;
                    f.NG[f.NStart[c] + n] = neighbours[c][n].G;
                    sum += neighbours[c][n].G;
                }

                ratio = Math.Max(ratio, sum / Math.Max(1e-12, f.C[c] / ThermalStep));
            }

            // Gauss–Seidel within the part: enough sweeps that its conduction converges within the step (a copper bar's cells
            // trade their heat many times over in 50 ms, a plastic one's hardly at all)
            f.Sweeps = (int)Math.Max(1, Math.Min(20, Math.Ceiling(2 * ratio) + 1));
            return f;
        }

        /// <summary>
        /// [e-render-fizik] A flexible beam's field: a cell per piece, in order from its −axis end, each with its share of the
        /// capacity and of the surface by its length, neighbours conducting k·A/d through their common section (A its
        /// volume over its length, d between their middles); null when its fin decays over less than a cell (a short or
        /// well-conducting beam stays one temperature). Its grid lies along the beam's axis in its first piece's frame, unbent.
        /// </summary>
        private static HeatField? BuildFlexHeatField(Item it, StructuralMaterial mat, double capacity, double area)
        {
            var pieces = it.Flex!;
            var lengths = it.FlexLengths!;
            int n = pieces.Count, axis = Math.Max(0, Math.Min(2, it.FlexAxis));
            double k = mat.Conductivity, total = lengths.Sum();
            if (!(k > 0) || !(capacity > 0) || !(total > 0)) return null;
            // its section from its own mass (a strip thinner than the millimetre a body is kept to conducts as thin as it is),
            // else from its pieces' solids
            double volume = 0;
            foreach (var b in pieces) volume += Math.Max(0, b.Shape.Volume);
            double mass = mat.SpecificHeat > 0 ? capacity / mat.SpecificHeat : 0;
            double section = mass > 0 && mat.Density > 0 ? mass / mat.Density / total : volume > 0 ? volume / total : 0;
            if (!(section > 0)) return null;
            double perimeter = area > 0 ? area / total : 4 * Math.Sqrt(section);
            double decay = Math.Sqrt(HeatFieldH * perimeter / (k * section)) * total;
            if (decay < HeatFieldStep) return null;   // the whole beam is one temperature within a cell's worth of decay

            var root = pieces[0];
            var places = new int[n];
            for (int c = 0; c < n; c++) places[c] = c;
            var half = root.Shape.Kind == ShapeKind.Box ? root.Shape.HalfExtents : new Vec3(root.Shape.BoundingRadius, root.Shape.BoundingRadius, root.Shape.BoundingRadius);
            double Along(Vec3 v) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
            Vec3 OnAxis(double a, Vec3 other) => axis == 0 ? new Vec3(a, other.Y, other.Z) : axis == 1 ? new Vec3(other.X, a, other.Z) : new Vec3(other.X, other.Y, a);
            var min = OnAxis(-lengths[0] / 2, -half);
            var max = OnAxis(total - lengths[0] / 2, half);
            var grid = new HeatGrid(axis == 0 ? n : 1, axis == 1 ? n : 1, axis == 2 ? n : 1, min, max, places);
            var f = new HeatField(grid);
            for (int c = 0; c < n; c++)
            {
                double share = lengths[c] / total;
                f.Fill[c] = 1;
                f.Share[c] = share;
                f.C[c] = capacity * share;
                f.Area[c] = area * share;
            }

            f.NStart = new int[n + 1];
            var cells = new List<int>();
            var gs = new List<double>();
            double ratio = 0;
            for (int c = 0; c < n; c++)
            {
                double sum = 0;
                foreach (int o in new[] { c - 1, c + 1 })
                {
                    if (o < 0 || o >= n) continue;
                    double g = k * section / Math.Max(1e-6, (lengths[c] + lengths[o]) / 2);
                    cells.Add(o);
                    gs.Add(g);
                    sum += g;
                }

                f.NStart[c + 1] = cells.Count;
                ratio = Math.Max(ratio, sum / Math.Max(1e-12, f.C[c] / ThermalStep));
            }

            f.NCell = cells.ToArray();
            f.NG = gs.ToArray();
            f.Sweeps = (int)Math.Max(1, Math.Min(20, Math.Ceiling(2 * ratio) + 1));
            return f;
        }

        /// <summary>[e-render-fizik] A flexible beam's piece nearest a world point (its cell), or −1 for any other part.</summary>
        private static int FlexCellAt(ThermalNode n, Vec3 world, Dictionary<SceneBody, (Vec3 P, Quat Q)>? poses = null)
        {
            if (n.Field == null || n.Item.Flex is not { } pieces || pieces.Count != n.Field.Count) return -1;
            int best = 0;
            double bestD = double.MaxValue;
            for (int c = 0; c < pieces.Count; c++)
            {
                // [gorus-yayili] (where the piece stood when the poses were taken, when they are given)
                var at = poses != null && poses.TryGetValue(pieces[c], out var stood) ? stood.P : pieces[c].Position;
                double d = (at - world).LengthSquared;
                if (d < bestD)
                {
                    bestD = d;
                    best = c;
                }
            }

            return best;
        }

        /// <summary>The cell of a field node nearest a world point on one of its solids; −1 for a node of one temperature.</summary>
        private static int CellOf(ThermalNode n, SceneBody body, Vec3 world)
        {
            if (FlexCellAt(n, world) is var flex && flex >= 0) return flex;   // [e-render-fizik] a flexible beam's piece
            if (n.Field == null || !ReferenceEquals(body, n.Item.Body)) return n.Field != null ? n.Field.Grid.CellAt(Vec3.Zero) : -1;
            return n.Field.Grid.CellAt(body.Orientation.InverseRotate(world - body.Position));
        }

        /// <summary>[gorus-yayili] <see cref="CellOf(ThermalNode, SceneBody, Vec3)"/> with the bodies where <paramref name="poses"/> have them.</summary>
        private static int CellOf(ThermalNode n, SceneBody body, Vec3 world, Dictionary<SceneBody, (Vec3 P, Quat Q)> poses)
        {
            if (FlexCellAt(n, world, poses) is var flex && flex >= 0) return flex;
            if (n.Field == null || !ReferenceEquals(body, n.Item.Body)) return n.Field != null ? n.Field.Grid.CellAt(Vec3.Zero) : -1;
            var (p, q) = poses.TryGetValue(body, out var stood) ? stood : (body.Position, body.Orientation);
            return n.Field.Grid.CellAt(q.InverseRotate(world - p));
        }

        /// <summary>A node's temperature at one of its cells (its one temperature for −1 or a node without a field).</summary>
        private static double TempOf(ThermalNode n, int cell) => n.Field != null && cell >= 0 ? n.Field.T[cell] : n.T;

        /// <summary>[e-render-fizik] Heat (W) that enters a part where it is made: the cell at a world point, or the whole part.</summary>
        private static void HeatAt(ThermalNode n, SceneBody body, Vec3 world, double watts)
        {
            if (n.Field == null) n.Power += watts;
            else n.Field.Local[CellOf(n, body, world)] += watts;
        }

        /// <summary>[temas-isisi-yeri] A body with a temperature field keeps its contacts' heat by the cells they touched.</summary>
        private static void KeepContactHeatByCells(ThermalNode n, SceneBody body)
        {
            if (n.Field == null) body.ContactHeatCells = null;
            else if (body.ContactHeatCells?.Length != n.Field.Count) body.ContactHeatCells = new double[n.Field.Count];
        }

        private int ContactHeatCellOf(SceneBody body, Vec3 world) => _thermalByBody.TryGetValue(body, out var n) ? CellOf(n, body, world) : -1;

        /// <summary>
        /// [temas-isisi-yeri] A body's contact heat of the step (J) into its cells, each as much as its own contacts made. What a soft contact
        /// gave back as it sprang is taken off them all, by their shares: it often springs from another cell than it was pressed in.
        /// </summary>
        private static void TakeContactHeat(ThermalNode n, SceneBody body, double h)
        {
            double made = 0;
            var cells = body.ContactHeatCells;
            if (n.Field == null || cells == null || cells.Length != n.Field.Count) cells = null;
            else foreach (double q in cells) made += Math.Max(0, q);
            if (cells == null || !(made > 0))
            {
                n.Power += body.ContactHeat / h;
                return;
            }

            double share = body.ContactHeat / (made * h);
            for (int c = 0; c < cells.Length; c++)
                if (cells[c] > 0) n.Field!.Local[c] += cells[c] * share;
        }

        /// <summary>
        /// [e-render-fizik] Heat (J) given to a part at once (a puff of vapour against it, its latent heat): into the cell at a
        /// world point, or the whole part.
        /// </summary>
        private static void DepositHeat(ThermalNode n, SceneBody body, Vec3 world, double joules)
        {
            // [malzeme-sicaklik] at its capacity where it is now (its material's c_p there)
            var cp = n.Material.SpecificHeatCurve;
            if (n.Field == null)
            {
                n.T = cp != null && n.Capacity > 1e-9 ? cp.After(n.T, joules / n.Capacity, 0) : n.T + joules / Math.Max(1e-9, n.Capacity);
                return;
            }

            int c = CellOf(n, body, world);
            n.Field.T[c] = cp != null && n.Field.C[c] > 1e-9 ? cp.After(n.Field.T[c], joules / n.Field.C[c], 0) : n.Field.T[c] + joules / Math.Max(1e-9, n.Field.C[c]);
            n.T = n.Field.Mean();   // its mean: the cells' capacities add up to the part's
        }

        /// <summary>A node's temperature where a world point on one of its solids is (its one temperature without a field).</summary>
        private static double TempAt(ThermalNode n, SceneBody body, Vec3 world) => TempOf(n, CellOf(n, body, world));

        /// <summary>The temperature of what holds a joint on a node's side: its material at its faces there, or its cell at the joint's anchor.</summary>
        private static double TempAtJoint(ThermalNode n, SceneJoint sj)
        {
            if (n.Field == null) return n.T;
            // the cells its heat goes through, each by what goes through it: an anchor on the face between two cells falls in either as the last digit has it
            double sum = 0, all = 0;
            foreach (var (link, atA) in n.Links)
                if (link.Joint != null && link.Joint == sj.Id)
                {
                    sum += link.G * HeldTemp(link, atA);
                    all += link.G;
                }

            if (all > 0) return sum / all;
            if (ReferenceEquals(sj.A, n.Item.Body)) return TempAt(n, sj.A, sj.A.Position + sj.A.Orientation.Rotate(sj.LocalAnchorA));
            if (sj.B != null && ReferenceEquals(sj.B, n.Item.Body)) return TempAt(n, sj.B, sj.B.Position + sj.B.Orientation.Rotate(sj.LocalAnchorB));
            return n.T;
        }

        /// <summary>[bag-isisi] The hottest of a node's places at a joint (°C).</summary>
        private static double HottestAtJoint(ThermalNode n, SceneJoint sj)
        {
            double hot = double.NegativeInfinity;
            if (n.Field != null)
                foreach (var (link, atA) in n.Links)
                    if (link.Joint != null && link.Joint == sj.Id) hot = Math.Max(hot, HeldTemp(link, atA));
            return double.IsNegativeInfinity(hot) ? TempAtJoint(n, sj) : hot;
        }

        /// <summary>
        /// [vida-isi] How warm the material that holds a joint is (°C): the warmer of its face and of the cell under it, a joint being as strong
        /// as its weakest layer. A hot part softens the face it sits on; cold steel screwed to a molten bracket chills the face alone,
        /// and its screws are in what is still molten behind it.
        /// </summary>
        private static double HeldTemp(ThermalLink link, bool left) => Math.Max(FaceTemp(link, left), TempOf(left ? link.A : link.B, left ? link.CellA : link.CellB));

        /// <summary>
        /// [e-render-fizik] One Gauss–Seidel pass over a field's cells for backward Euler from T(n): each cell's capacity, its
        /// share of the heat spread through the part and its own, its surface to the room and to the liquids that wet it, its
        /// neighbours and the joints at it; then the part's one temperature, its heat over its capacity.
        /// </summary>
        private void SweepField(ThermalNode n, double h)
        {
            var f = n.Field!;
            // [malzeme-sicaklik] a cell's capacity at its temperature, a pair's conductance at their mean (the material's curves)
            var cp = n.Material.SpecificHeatCurve;
            var kc = n.Material.ConductivityCurve;
            for (int s = 0; s < f.Sweeps; s++)
                for (int i = 0; i < f.Count; i++)
                {
                    double ci = cp != null ? 0 : f.C[i];   // [isi-kosesi] with a curve: its own heat below, ∫c_p dT
                    double num = ci / h * f.T0[i] + n.Power * f.Share[i] + f.Local[i] + (n.RadiatedCells?[i] ?? 0) + f.Air[i] * _ambient, den = ci / h + f.Air[i];
                    for (int w = 0; w < n.Wet.Count && w < f.WetShares.Count; w++)
                    {
                        double g = n.Wet[w].G * f.WetShares[w][i];
                        num += g * n.Wet[w].Liquid.T;
                        den += g;
                    }

                    for (int e = f.NStart[i]; e < f.NStart[i + 1]; e++)
                    {
                        double g = kc != null ? f.NG[e] * kc.At(0.5 * (f.T[i] + f.T[f.NCell[e]])) : f.NG[e];
                        num += g * f.T[f.NCell[e]];
                        den += g;
                    }

                    if (n.CellLinks?[i] is { } links)
                        foreach (var (link, atA) in links)
                        {
                            num += link.G * (atA ? TempOf(link.B, link.CellB) - link.Through : TempOf(link.A, link.CellA) + link.Through);
                            den += link.G;
                        }

                    f.T[i] = cp != null && f.C[i] > 0 ? cp.After(f.T0[i], num * h / f.C[i], den * h / f.C[i]) : num / den;
                }

            n.T = f.Mean();
        }

        /// <summary>
        /// [e-render-fizik] A part's temperature field now (its grid in its body's frame, each cell's temperature, capacity and
        /// surface); null for a part of one temperature (a small or well-conducting one, a circuit part, a flexible body).
        /// </summary>
        public HeatField? HeatFieldOf(string objectId) => _thermal.TryGetValue(objectId, out var n) ? n.Field : null;

        /// <summary>
        /// [e-render-fizik] Where a part's field is in its object's frame: its grid's body frame as an offset and a turn (a point
        /// p of the grid is at Offset + Turn·p in the object's frame); null for a part of one temperature.
        /// </summary>
        public (HeatGrid Grid, Vec3 Offset, Quat Turn)? HeatFieldFrame(string objectId)
        {
            if (!_thermal.TryGetValue(objectId, out var n) || n.Field == null || PoseOf(objectId) is not { } pose) return null;
            var body = n.Item.Body;
            return (n.Field.Grid, pose.Orientation.InverseRotate(body.Position - pose.Position), pose.Orientation.Conjugate * body.Orientation);
        }

        /// <summary>
        /// [e-render-fizik] An object's temperature at a joint it has (a fastening's glue warms with the cells it sits on): its
        /// field's cell at the joint's anchor, or its temperature.
        /// </summary>
        private double JointSideTemperature(string objectId, SceneJoint joint) =>
            _thermal.TryGetValue(objectId, out var n) && n.Field != null ? TempAtJoint(n, joint) : TemperatureOf(objectId);

        /// <summary>
        /// [e-render-fizik] A part's temperature at a point of it in its object's frame (°C), what the thermal camera paints on
        /// its model: its field's there, or its temperature.
        /// </summary>
        public double TemperatureAtLocal(string objectId, Vec3 objectLocal)
        {
            if (!_thermal.TryGetValue(objectId, out var n) || n.Field == null && n.Item.Parts == null || PoseOf(objectId) is not { } pose) return TemperatureOf(objectId);
            return TemperatureAt(objectId, pose.Position + pose.Orientation.Rotate(objectLocal));
        }

        /// <summary>[e-render-fizik] A part's temperature at a world point in it (°C): its field's there, or its one temperature.</summary>
        public double TemperatureAt(string objectId, Vec3 world)
        {
            if (!_thermal.TryGetValue(objectId, out var n)) return TemperatureOf(objectId);
            if (n.Item.Parts != null)   // [kirilma-sonuclari] the piece the point is on
            {
                n = NodesOf(n).OrderBy(p => Apart(p.Item.Body, p.Item.Body.Orientation.InverseRotate(world - p.Item.Body.Position))).First();
                if (n.Field == null) return n.T;
            }

            if (n.Field == null) return TemperatureOf(objectId);
            if (FlexCellAt(n, world) is var flex && flex >= 0) return n.Field.T[flex];   // [e-render-fizik] a flexible beam's piece
            var body = n.Item.Body;
            var f = n.Field;
            return f.Grid.Interpolate(c => f.T[c], body.Orientation.InverseRotate(world - body.Position));
        }
    }
}
