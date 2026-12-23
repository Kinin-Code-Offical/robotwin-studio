using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [e-toprak] What a run does to its ground, kept beside the map and never saved (docs/gelistirici/tasarim/toprak.md): each
    /// vertex's height change (a rut pressed, a pit dug, a heap poured), how deep its soil has been pressed from its first
    /// surface, and its moisture (volumetric water content θ). The map reads its heights through it while it is set, so the
    /// physics, rays and drawing all see the ground the run made; taken away, the ground is the editor's again.
    /// </summary>
    public sealed class TerrainRun
    {
        public TerrainRun(TerrainMap map)
        {
            Map = map;
            int n = map.VertexCount;
            Offset = new float[n];
            Pressed = new float[n];
            Moisture = new float[n];
            var w = new double[TerrainLayers.Count];
            for (int r = 0; r < map.Rows; r++)
            {
                for (int c = 0; c < map.Columns; c++)
                {
                    map.SampleLayers(map.VertexX(c), map.VertexY(r), w);
                    double theta = 0, sum = 0;
                    foreach (int l in map.ActiveLayers)
                    {
                        if (w[l] <= 1e-6) continue;
                        theta += w[l] * TerrainLayers.Get(l).Moisture;
                        sum += w[l];
                    }

                    Moisture[map.Index(c, r)] = (float)(sum > 0 ? theta / sum : 0);
                }
            }
        }

        public TerrainMap Map { get; }

        /// <summary>The height each vertex gained in the run (m; a rut or a pit is negative, a heap positive).</summary>
        public float[] Offset { get; }

        /// <summary>How deep each vertex's soil has been pressed from its first surface (m): a load sinks only past it.</summary>
        public float[] Pressed { get; }

        /// <summary>Each vertex's volumetric water content θ (0 … the layer's porosity).</summary>
        public float[] Moisture { get; }

        /// <summary>Soil dug out of the ground and poured onto it in the run (m³).</summary>
        public double Dug { get; internal set; }

        public double Poured { get; internal set; }

        /// <summary>Bilinear value of a vertex field at a point.</summary>
        public double At(float[] field, double x, double y)
        {
            var m = Map;
            double u = Math.Max(0, Math.Min(m.Columns - 1, (x - m.OriginX) / m.CellSize));
            double v = Math.Max(0, Math.Min(m.Rows - 1, (y - m.OriginY) / m.CellSize));
            int c = Math.Min(m.Columns - 2, (int)u), r = Math.Min(m.Rows - 2, (int)v);
            if (c < 0 || r < 0) return field.Length > 0 ? field[0] : 0;
            double fx = u - c, fy = v - r;
            int i = r * m.Columns + c;
            double a = field[i], b = field[i + 1], d = field[i + m.Columns], e = field[i + m.Columns + 1];
            return a + (b - a) * fx + (d - a) * fy + (a - b - d + e) * fx * fy;
        }

        public double MoistureAt(double x, double y) => At(Moisture, x, y);

        /// <summary>The ground's height at a vertex as it stands now (m).</summary>
        public double HeightOf(int i) => Map.Heights[i] + Offset[i];

        /// <summary>
        /// Lowers the ground under a rectangular footprint at (x, y) by <paramref name="depth"/>: its sides <paramref name="halfU"/>
        /// along the horizontal direction <paramref name="u"/> and <paramref name="halfV"/> across it (a round footprint: both its
        /// radius). Returns the soil taken (m³); only loose ground, or soil the run put down, gives way. [toprak-izgara] Every vertex gives by
        /// the share of its cell the footprint lies over, so what is taken is what the footprint takes, on any grid; how deep the pit is
        /// under a footprint narrower than the grid is not the grid's to say (the body's own soil knows, Mechanics/PhysicsScene.Soil.cs).
        /// </summary>
        public double Dig(double x, double y, Vec3 u, double halfU, double halfV, double depth, out (int C0, int R0, int C1, int R1) changed)
        {
            var m = Map;
            double ux = u.X, uy = u.Y, un = Math.Sqrt(ux * ux + uy * uy);
            if (un < 1e-9)
            {
                ux = 1;
                uy = 0;
            }
            else
            {
                ux /= un;
                uy /= un;
            }

            double half = 0.5 * m.CellSize * (Math.Abs(ux) + Math.Abs(uy));   // a cell's half side as the footprint's sides see it
            double hu = halfU + half, hv = halfV + half;
            double reach = Math.Sqrt(hu * hu + hv * hv), area = m.CellSize * m.CellSize, taken = 0;
            var (c0, r0, c1, r1) = m.VertexRange(x - reach, y - reach, x + reach, y + reach);
            double Share(int c, int r)
            {
                double dx = m.VertexX(c) - x, dy = m.VertexY(r) - y;
                double along = Math.Abs(dx * ux + dy * uy), across = Math.Abs(-dx * uy + dy * ux);
                double a = Math.Min(along + half, halfU) - Math.Max(along - half, -halfU), b = Math.Min(across + half, halfV) - Math.Max(across - half, -halfV);
                return a > 0 && b > 0 ? a * b / (4 * half * half) : 0;
            }

            double shares = 0;
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++) shares += Share(c, r);
            if (!(shares > 0)) return Nothing(out changed);
            depth *= 4 * halfU * halfV / (shares * area);
            int mc0 = int.MaxValue, mr0 = int.MaxValue, mc1 = -1, mr1 = -1;
            for (int r = r0; r <= r1; r++)
            {
                for (int c = c0; c <= c1; c++)
                {
                    double share = Share(c, r);
                    int i = m.Index(c, r);
                    if (share <= 0 || !Loose(i) && Offset[i] <= 0) continue;
                    double down = share * depth;
                    if (!Loose(i)) down = Math.Min(down, Offset[i]);   // soil put on rock goes, the rock stays
                    if (down <= 0) continue;
                    Offset[i] -= (float)down;
                    taken += down * area;
                    mc0 = Math.Min(mc0, c);
                    mr0 = Math.Min(mr0, r);
                    mc1 = Math.Max(mc1, c);
                    mr1 = Math.Max(mr1, r);
                }
            }

            Dug += taken;
            changed = taken > 0 ? (mc0, mr0, mc1, mr1) : (0, 0, -1, -1);
            return taken;

            static double Nothing(out (int, int, int, int) changed)
            {
                changed = (0, 0, -1, -1);
                return 0;
            }
        }

        /// <summary>Puts a volume of soil (m³) on the ground at a point, shared over the four vertices round it as their weights give.</summary>
        public (int C0, int R0, int C1, int R1) Deposit(double x, double y, double volume)
        {
            var m = Map;
            double u = Math.Max(0, Math.Min(m.Columns - 1, (x - m.OriginX) / m.CellSize));
            double v = Math.Max(0, Math.Min(m.Rows - 1, (y - m.OriginY) / m.CellSize));
            int c = Math.Min(m.Columns - 2, (int)u), r = Math.Min(m.Rows - 2, (int)v);
            double fx = u - c, fy = v - r, h = volume / (m.CellSize * m.CellSize);
            Offset[m.Index(c, r)] += (float)(h * (1 - fx) * (1 - fy));
            Offset[m.Index(c + 1, r)] += (float)(h * fx * (1 - fy));
            Offset[m.Index(c, r + 1)] += (float)(h * (1 - fx) * fy);
            Offset[m.Index(c + 1, r + 1)] += (float)(h * fx * fy);
            Poured += volume;
            return (c, r, c + 1, r + 1);
        }

        private bool[]? _loose;
        private float[]? _repose;
        private TerrainLayer?[]? _layer;

        /// <summary>The depth water soaking in wets (m): the top of the soil a probe's prongs and a wheel feel.</summary>
        public const double WetDepth = 0.05;

        /// <summary>A vertex's loose layer (the one with the most weight), or null on rock.</summary>
        public TerrainLayer? LayerOf(int i)
        {
            if (_layer == null) Classify();
            return _layer![i];
        }

        /// <summary>
        /// Water (m³) soaks into a vertex's soil: its moisture rises by the water over the wetted layer's volume, up to the soil's
        /// porosity. Returns the water it took (less when it filled up).
        /// </summary>
        public double Soak(int i, double water)
        {
            if (LayerOf(i) is not { } layer || water <= 0) return 0;
            double room = Math.Max(0, layer.Porosity - Moisture[i]) * Map.CellSize * Map.CellSize * WetDepth;
            double taken = Math.Min(room, water);
            if (taken <= 0) return 0;
            Moisture[i] += (float)(taken / (Map.CellSize * Map.CellSize * WetDepth));
            _repose![i] = (float)Math.Tan(layer.ReposeAt(Moisture[i]) * Math.PI / 180);
            return taken;
        }

        /// <summary>Sets the moisture of the loose ground within a radius of a point (θ, held to each soil's porosity).</summary>
        public (int C0, int R0, int C1, int R1) Wet(double x, double y, double radius, double moisture)
        {
            var m = Map;
            var (c0, r0, c1, r1) = m.VertexRange(x - radius, y - radius, x + radius, y + radius);
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    double dx = m.VertexX(c) - x, dy = m.VertexY(r) - y;
                    int i = m.Index(c, r);
                    if (dx * dx + dy * dy > radius * radius || LayerOf(i) is not { } layer) continue;
                    Moisture[i] = (float)Math.Max(0, Math.Min(layer.Porosity, moisture));
                    _repose![i] = (float)Math.Tan(layer.ReposeAt(Moisture[i]) * Math.PI / 180);
                }

            return (c0, r0, c1, r1);
        }

        /// <summary>Whether a vertex's ground is loose soil (sand, gravel, clay, mud, grass), as painted.</summary>
        public bool Loose(int i)
        {
            if (_loose == null) Classify();
            return _loose![i];
        }

        /// <summary>tan of the steepest slope a vertex's soil stands at, at its moisture now (soil put on rock: the soil's own).</summary>
        public double TanRepose(int i)
        {
            if (_repose == null) Classify();
            return _repose![i];
        }

        /// <summary>The soil a heap on a vertex is made of: its loosest painted layer, or the run's dug soil when it is rock.</summary>
        public TerrainLayer? SoilLayer { get; set; }

        private void Classify()
        {
            var m = Map;
            _loose = new bool[m.VertexCount];
            _repose = new float[m.VertexCount];
            _layer = new TerrainLayer?[m.VertexCount];
            var w = new double[TerrainLayers.Count];
            for (int r = 0; r < m.Rows; r++)
            {
                for (int c = 0; c < m.Columns; c++)
                {
                    m.SampleLayers(m.VertexX(c), m.VertexY(r), w);
                    int i = m.Index(c, r);
                    TerrainLayer? best = null;
                    double most = 0;
                    foreach (int l in m.ActiveLayers)
                    {
                        var layer = TerrainLayers.Get(l);
                        if (layer.IsLoose && w[l] > most)
                        {
                            most = w[l];
                            best = layer;
                        }
                    }

                    _loose[i] = best != null && most >= 0.5;
                    _layer[i] = best;
                    var soil = best ?? SoilLayer ?? TerrainLayers.Find("sand")!;
                    _repose[i] = (float)Math.Tan(soil.ReposeAt(Moisture[i]) * Math.PI / 180);
                }
            }
        }

        /// <summary>
        /// Lets the soil in a rectangle slide until no slope between neighbours is steeper than its repose: soil moves from the higher
        /// vertex to the lower, half the excess each sweep, so the volume stays. Soil cannot slide out of rock (only the soil the run
        /// put on it moves). Returns whether anything moved.
        /// </summary>
        public bool Relax(int c0, int r0, int c1, int r1, int sweeps)
        {
            var m = Map;
            c0 = Math.Max(0, c0);
            r0 = Math.Max(0, r0);
            c1 = Math.Min(m.Columns - 1, c1);
            r1 = Math.Min(m.Rows - 1, r1);
            bool any = false;
            for (int s = 0; s < sweeps; s++)
            {
                bool moved = false;
                for (int r = r0; r <= r1; r++)
                {
                    for (int c = c0; c <= c1; c++)
                    {
                        int i = m.Index(c, r);
                        if (c < c1) moved |= Slide(i, i + 1);
                        if (r < r1) moved |= Slide(i, i + m.Columns);
                    }
                }

                any |= moved;
                if (!moved) break;
            }

            return any;
        }

        private bool Slide(int a, int b)
        {
            double d = HeightOf(a) - HeightOf(b);
            int hi = d > 0 ? a : b, lo = d > 0 ? b : a;
            double limit = Math.Min(TanRepose(a), TanRepose(b)) * Map.CellSize;
            double excess = Math.Abs(d) - limit;
            if (excess <= 1e-5) return false;
            double move = 0.25 * excess;   // a quarter: the pair meets the slope in two sweeps without overshooting its other neighbours
            if (!Loose(hi)) move = Math.Min(move, Math.Max(0, Offset[hi]));
            if (move <= 1e-7) return false;
            Offset[hi] -= (float)move;
            Offset[lo] += (float)move;
            return true;
        }

        public double PressedAt(double x, double y) => At(Pressed, x, y);

        /// <summary>
        /// A load at (x, y) over a footprint of the given radius sinks to <paramref name="depth"/> from the first surface: every
        /// vertex under it pressed less deep goes down by a share <paramref name="rate"/> of the difference (the soil gives way
        /// over its settling time, not at once). Returns the change's vertex rectangle, empty when nothing moved.
        /// </summary>
        public (int C0, int R0, int C1, int R1) Press(double x, double y, double radius, double depth, double rate)
        {
            var m = Map;
            // a footprint smaller than the grid still presses the vertices round it: the rut is as fine as the ground's grid
            double reach = Math.Max(radius, 0.75 * m.CellSize);
            double half = 0.5 * m.CellSize, outer = reach + half;
            var (c0, r0, c1, r1) = m.VertexRange(x - outer, y - outer, x + outer, y + outer);
            int moved = 0, mc0 = int.MaxValue, mr0 = int.MaxValue, mc1 = -1, mr1 = -1;
            for (int r = r0; r <= r1; r++)
            {
                for (int c = c0; c <= c1; c++)
                {
                    double dx = m.VertexX(c) - x, dy = m.VertexY(r) - y;
                    double d2 = (dx * dx + dy * dy) / (reach * reach);
                    // a vertex stands for its cell, and the footprint's edge takes the share of the cell it covers: in or out as a
                    // whole, a wheel whose two edges stood on the last vertices pressed only one of them, by which way it had moved
                    // a nanometre, and leant over into it
                    double share = Math.Min(1, (outer - reach * Math.Sqrt(d2)) / m.CellSize);
                    if (share <= 0) continue;
                    double target = share * depth * (1 - 0.5 * Math.Min(1, d2));   // deepest under the middle, half at the edge
                    int i = m.Index(c, r);
                    if (Pressed[i] >= target - 1e-6) continue;
                    float step = (float)((target - Pressed[i]) * Math.Max(0, Math.Min(1, rate)));
                    Pressed[i] += step;
                    Offset[i] -= step;
                    moved++;
                    mc0 = Math.Min(mc0, c);
                    mr0 = Math.Min(mr0, r);
                    mc1 = Math.Max(mc1, c);
                    mr1 = Math.Max(mr1, r);
                }
            }

            return moved > 0 ? (mc0, mr0, mc1, mr1) : (0, 0, -1, -1);
        }
    }
}
