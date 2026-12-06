using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [e-toprak] Digging and pouring loose soil (docs/gelistirici/tasarim/toprak.md). A body pressing on loose ground harder than it
    /// bears (Terzaghi–Vesić, <see cref="SoilModel.Bearing"/>) makes the soil under it give way: the ground goes down and the soil
    /// taken comes out beside it as clumps, small round bodies of the soil's own bulk density that collide with everything, so a
    /// bucket scoops them, a blade pushes them and a tilted bucket pours them. A clump at rest on loose ground joins the ground again
    /// where it lies, and a heap slides until no slope is steeper than the soil's repose.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>A clump's radius (m).</summary>
        public const double ClumpRadius = 0.008;

        /// <summary>The share of a heap's volume its grains fill (random close packing): a clump stands for its sphere over this.</summary>
        public const double ClumpPacking = 0.6;

        /// <summary>The most clumps at once: past them, the ground stops giving way.</summary>
        public const int MostClumps = 400;

        private sealed class Clump
        {
            public SceneBody Body = null!;
            public double Volume, Still;
        }

        private readonly List<Clump> _clumps = new List<Clump>();
        private readonly Dictionary<SceneBody, double> _dug = new Dictionary<SceneBody, double>();
        private (int C0, int R0, int C1, int R1)? _slide;
        private int _clumpCount;

        /// <summary>The soil clumps in the scene now (dug and not yet lying on the ground).</summary>
        public IEnumerable<SceneBody> SoilClumps
        {
            get
            {
                foreach (var c in _clumps) yield return c.Body;
            }
        }

        /// <summary>The soil one clump stands for (m³).</summary>
        public static double ClumpVolume => 4.0 / 3 * Math.PI * ClumpRadius * ClumpRadius * ClumpRadius / ClumpPacking;

        /// <summary>
        /// A body's footprint presses <paramref name="load"/> (N) on loose ground at <paramref name="at"/> over <paramref name="area"/>
        /// (m², the smaller side <paramref name="width"/>): past what the soil bears, it gives way under it, by the excess's share of
        /// the width over the settling time.
        /// </summary>
        private void DigUnder(SceneBody body, TerrainSurface ground, TerrainRun run, Vec3 at, double load, double area, double width,
            Vec3 along, double halfU, double halfV, double dt)
        {
            if (_clumps.Count >= MostClumps || area <= 0) return;
            var layer = ground.Map.LayerAt(at.X, at.Y);
            if (!layer.IsLoose || layer.SoilAt(run.MoistureAt(at.X, at.Y)) is not { } soil) return;
            // deeper in, the soil round the footprint holds it down: its depth below the ground the run started with
            double buried = Math.Max(0, -run.At(run.Offset, at.X, at.Y));
            double bears = soil.Bearing(width, layer.BulkDensity * Math.Max(0.1, Gravity.Length), buried);
            double pressure = load / area;
            if (pressure <= bears) return;
            double depth = Math.Min(0.5 * ground.Map.CellSize, (pressure / bears - 1) * width * dt / Math.Max(1e-4, SoilSettleTime));
            double taken = run.Dig(at.X, at.Y, along, halfU, halfV, depth, out var changed);
            if (taken <= 0) return;
            ground.Map.NotifyChanged(changed.C0, changed.R0, changed.C1, changed.R1, true, false);
            Grow(changed);   // the pit's walls slide to the soil's repose
            run.SoilLayer ??= layer;
            double kept = (_dug.TryGetValue(body, out double d) ? d : 0) + taken;
            // the soil comes out beside the footprint, ahead of the body as it moves (a blade's heap, a bucket's load)
            var v = body.PointVelocity(at);
            var ahead = new Vec3(v.X, v.Y, 0);
            double reach = Math.Max(halfU, halfV) + ClumpRadius;
            double mass = layer.BulkDensity * ClumpVolume;
            while (kept >= ClumpVolume && _clumps.Count < MostClumps)
            {
                kept -= ClumpVolume;
                // ahead of the body, or round its footprint when it only presses down; turned a golden angle each time (deterministic)
                double turn = _clumpCount * 2.399963;
                var side = ahead.Length > 0.02 ? ahead.Normalized() : new Vec3(Math.Cos(turn), Math.Sin(turn), 0);
                var p = at + side * reach;
                p = new Vec3(p.X, p.Y, Math.Max(at.Z, ground.Height(p.X, p.Y)) + ClumpRadius + 1e-3);
                var b = SceneBody.Sphere("soil#" + _clumpCount++, ClumpRadius, mass, p, "sand");
                b.Velocity = v;
                b.Tag = "soil";
                AddBody(b);
                _clumps.Add(new Clump { Body = b, Volume = ClumpVolume });
            }

            _dug[body] = kept;
        }

        /// <summary>
        /// Clumps at rest on loose ground for a third of a second join it where they lie; soil the run moved slides to its repose.
        /// </summary>
        private void SettleSoil(TerrainSurface ground, TerrainRun run, double dt)
        {
            for (int k = _clumps.Count - 1; k >= 0; k--)
            {
                var c = _clumps[k];
                var b = c.Body;
                if (!Bodies.Contains(b))
                {
                    _clumps.RemoveAt(k);
                    continue;
                }

                double floor = ground.Height(b.Position.X, b.Position.Y);
                bool resting = b.Velocity.Length < 0.03 && b.Position.Z - ClumpRadius - floor < 2e-3;
                c.Still = resting ? c.Still + dt : 0;
                if (c.Still < 0.3) continue;
                var changed = run.Deposit(b.Position.X, b.Position.Y, c.Volume);
                ground.Map.NotifyChanged(changed.C0, changed.R0, changed.C1, changed.R1, true, false);
                Grow(changed);
                RemoveBody(b);
                _clumps.RemoveAt(k);
            }

            if (_slide is { } s)
            {
                if (run.Relax(s.C0 - 1, s.R0 - 1, s.C1 + 1, s.R1 + 1, 4))
                {
                    ground.Map.NotifyChanged(s.C0 - 1, s.R0 - 1, s.C1 + 1, s.R1 + 1, true, false);
                    _slide = (s.C0 - 1, s.R0 - 1, s.C1 + 1, s.R1 + 1);   // a sliding heap spreads
                }
                else
                {
                    _slide = null;
                }
            }
        }

        private void Grow((int C0, int R0, int C1, int R1) r) =>
            _slide = _slide is { } s ? (Math.Min(s.C0, r.C0), Math.Min(s.R0, r.R0), Math.Max(s.C1, r.C1), Math.Max(s.R1, r.R1)) : r;

        /// <summary>[e-toprak] Lets a run's ground slide to its repose in a vertex rectangle from the next step on (after a pour, an edit).</summary>
        public void SlideSoil(int c0, int r0, int c1, int r1) => Grow((c0, r0, c1, r1));
    }
}
