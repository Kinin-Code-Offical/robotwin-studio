using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [e-toprak] Liquid lying on loose ground soaks into it (docs/gelistirici/tasarim/toprak.md): over each vertex the soil takes
    /// water at its saturated hydraulic conductivity (Darcy with a unit gradient, K_s·A·dt), and each particle's worth taken leaves
    /// the liquid (its nearest particle, booked as soaked) and wets the soil's top <see cref="TerrainRun.WetDepth"/>, until the soil is saturated.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>How often the soaking is reckoned (s): water soaks in over seconds.</summary>
        public const double SoakInterval = 0.01;

        private double _soakClock, _wetShown;
        private readonly Dictionary<int, double> _soaking = new Dictionary<int, double>();
        private (int C0, int R0, int C1, int R1)? _wetted;   // the vertices wetted since the drawing was last told

        private void SoakLiquids(double dt)
        {
            if (_terrainRun is not { } run || _liquids.Count == 0) return;
            _soakClock += dt;
            if (_soakClock < SoakInterval) return;
            double step = _soakClock;
            _soakClock = 0;
            var m = run.Map;
            double area = m.CellSize * m.CellSize, g = Math.Max(0.1, Scene.Gravity.Length);
            var lying = new Dictionary<int, int>();
            foreach (var l in _liquids)
            {
                var body = l.Body;
                if (body.Count == 0) continue;
                double volume = body.Mass / Math.Max(1, body.Kind.Density);   // one particle's water (m³)
                lying.Clear();
                for (int i = 0; i < body.Count; i++)
                {
                    var p = body.Position(i);
                    if (!m.Contains(p.X, p.Y) || p.Z - Scene.GroundHeight(p.X, p.Y) > 1.5 * body.Radius) continue;
                    int c = (int)Math.Round((p.X - m.OriginX) / m.CellSize), r = (int)Math.Round((p.Y - m.OriginY) / m.CellSize);
                    int v = m.Index(Math.Max(0, Math.Min(m.Columns - 1, c)), Math.Max(0, Math.Min(m.Rows - 1, r)));
                    if (!run.Loose(v) || run.LayerOf(v) is not { } layer || run.Moisture[v] >= layer.Porosity - 1e-6) continue;
                    lying[v] = lying.TryGetValue(v, out int n) ? n + 1 : 1;
                }

                foreach (var kv in lying)
                {
                    int v = kv.Key;
                    var layer = run.LayerOf(v)!;
                    // what the soil under it takes in this interval, no more than the water lying there
                    double waiting = (_soaking.TryGetValue(v, out double w) ? w : 0) + Math.Min(layer.Conductivity * area * step, kv.Value * volume);
                    var at = new Vec3(m.VertexX(v % m.Columns), m.VertexY(v / m.Columns), m.VertexHeight(v % m.Columns, v / m.Columns));
                    while (waiting >= volume)
                    {
                        if (body.Soak(at, Math.Max(m.CellSize, 2 * body.Spacing), 1, g, out _) == 0) break;   // booked as soaked, apart from a pump's draw
                        waiting -= volume;
                        run.Soak(v, volume);
                        int vc = v % m.Columns, vr = v / m.Columns;
                        _wetted = _wetted is { } w0 ? (Math.Min(w0.C0, vc), Math.Min(w0.R0, vr), Math.Max(w0.C1, vc), Math.Max(w0.R1, vr)) : (vc, vr, vc, vr);
                    }

                    _soaking[v] = waiting;
                }
            }

            // the wet ground is redrawn a few times a second, not at every particle
            _wetShown += step;
            if (_wetted is { } wet && _wetShown >= 0.25)
            {
                _wetShown = 0;
                _wetted = null;
                m.NotifyChanged(wet.C0, wet.R0, wet.C1, wet.R1, false, true);
            }
        }
    }
}
