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
            var (c0, r0, c1, r1) = m.VertexRange(x - reach, y - reach, x + reach, y + reach);
            int moved = 0, mc0 = int.MaxValue, mr0 = int.MaxValue, mc1 = -1, mr1 = -1;
            for (int r = r0; r <= r1; r++)
            {
                for (int c = c0; c <= c1; c++)
                {
                    double dx = m.VertexX(c) - x, dy = m.VertexY(r) - y;
                    double d2 = (dx * dx + dy * dy) / (reach * reach);
                    if (d2 > 1) continue;
                    double target = depth * (1 - 0.5 * d2);   // deepest under the middle, half at the edge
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
