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
        /// <para>
        /// [toprak-izgara] The ground's grid takes the volume, and the pit under the body is as deep as it was dug: what a grid coarser than the
        /// footprint cannot show of it is the body's own (<see cref="SoilState.Level"/>). As it goes along, it cuts on at the level it has
        /// come to, and what it cuts through comes out too.
        /// </para>
        /// </summary>
        private void DigUnder(SceneBody body, SoilState st, TerrainSurface ground, TerrainRun run, Vec3 at, double bottom, double load, double area, double width,
            Vec3 along, double halfU, double halfV, double dt)
        {
            if (_clumps.Count >= MostClumps || area <= 0) return;
            var layer = ground.Map.LayerAt(at.X, at.Y);
            if (!layer.IsLoose || layer.SoilAt(run.MoistureAt(at.X, at.Y)) is not { } soil) return;
            // deeper in, the soil round the footprint holds it down: its depth below the ground the run started with
            double buried = Math.Max(0, Math.Max(st.Level, -run.At(run.Offset, at.X, at.Y)));
            double bears = soil.Bearing(width, layer.BulkDensity * Math.Max(0.1, Gravity.Length), buried);
            double pressure = load / area;
            var v = body.PointVelocity(at);
            // cut on at its level: what it has come over since, over its own width of ground
            double ploughed = 0;
            if (OwnFloor(st, at.X, at.Y) is var under && under > 0)
            {
                double lies = Math.Sqrt(along.X * along.X + along.Y * along.Y), ux = lies > 1e-9 ? along.X / lies : 1, uy = lies > 1e-9 ? along.Y / lies : 0;
                double left = Math.Max(0, 1 - Math.Abs(v.X * ux + v.Y * uy) * dt / (2 * halfU)) * Math.Max(0, 1 - Math.Abs(v.Y * ux - v.X * uy) * dt / (2 * halfV));
                ploughed = Math.Min(st.Dug, under) * (1 - left);
                Raise(st, Math.Max(0, under - st.Dug) * (1 - left));   // (what it only pressed stays behind)
                st.Rut *= left;
            }

            // it goes no deeper in a step than the body comes down with nothing under it: pressed out faster, the soil would leave it hanging, to fall
            double falls = Math.Max(0, st.Bottom - bottom) + load / Math.Max(1e-9, body.Mass) * dt * dt;
            if (!(falls >= 0)) falls = 0;   // (the first step of it)
            double deeper = pressure <= bears ? 0 : Math.Min(Math.Min(0.5 * width, falls), (pressure / bears - 1) * width * dt / Math.Max(1e-4, SoilSettleTime));
            if (ploughed + deeper <= 0) return;
            double taken = run.Dig(at.X, at.Y, along, halfU, halfV, ploughed + deeper, out var changed);
            if (taken <= 0)
            {
                (st.Level, st.Dug) = (double.NegativeInfinity, 0);   // (rock)
                return;
            }

            ground.Map.NotifyChanged(changed.C0, changed.R0, changed.C1, changed.R1, true, false);
            if (deeper > 0) Lower(st, ground, run, at, bottom, deeper);
            st.Dug += deeper;
            Grow(changed);   // the pit's walls slide to the soil's repose
            run.SoilLayer ??= layer;
            double kept = (_dug.TryGetValue(body, out double d) ? d : 0) + taken;
            // the soil comes out beside the footprint, ahead of the body as it moves (a blade's heap, a bucket's load)
            var ahead = new Vec3(v.X, v.Y, 0);
            double mass = layer.BulkDensity * ClumpVolume;
            for (int place = 0; kept >= ClumpVolume && _clumps.Count < MostClumps; place++)
            {
                if (!Beside(ground, at, along, halfU, halfV, ahead.Length > 0.02 ? ahead : Vec3.Zero, ref place, out var p)) break;   // (no room left: the next step's)
                kept -= ClumpVolume;
                var b = SceneBody.Sphere("soil#" + _clumpCount++, ClumpRadius, mass, p, "sand");
                b.Velocity = v;
                b.Tag = "soil";
                AddBody(b);
                _clumps.Add(new Clump { Body = b, Volume = ClumpVolume });
            }

            _dug[body] = kept;
        }

        /// <summary>
        /// [toprak-izgara] The next free place for a clump beside a footprint from <paramref name="place"/> on: side by side in rows along its sides (the ones
        /// it moves towards; both long ones when it only presses down), row behind row, and layer on layer. All of a step's at one point, they burst apart.
        /// </summary>
        private bool Beside(TerrainSurface ground, Vec3 at, Vec3 along, double halfU, double halfV, Vec3 ahead, ref int place, out Vec3 p)
        {
            const double Pitch = 2.05 * ClumpRadius;
            const int Rows = 4, Layers = 4;
            var u = new Vec3(along.X, along.Y, 0);
            u = u.Length > 1e-9 ? u.Normalized() : Vec3.UnitX;
            var w = new Vec3(-u.Y, u.X, 0);
            if (halfU < halfV) (u, w, halfU, halfV) = (w, u, halfV, halfU);   // (u: along the longer side)
            double au = ahead.Dot(u), aw = ahead.Dot(w);
            bool ends = Math.Abs(au) > Math.Abs(aw), one = ahead.LengthSquared > 0;
            if (ends) (u, w, halfU, halfV, au, aw) = (w, u, halfV, halfU, aw, au);
            int across = Math.Max(1, (int)(2 * halfU / Pitch) + 1), sides = one ? 1 : 2, most = across * sides * Rows * Layers;
            for (; place < most; place++)
            {
                int q = place, side = one ? aw < 0 ? -1 : 1 : (q & 1) == 0 ? 1 : -1;
                q /= sides;
                int k = q % across, row = q / across % Rows, layer = q / across / Rows;
                double x = ((k & 1) == 0 ? k / 2 : -(k + 1) / 2) * Pitch;   // from the middle out
                p = at + u * x + w * (side * (halfV + ClumpRadius + 1e-4 + row * Pitch));
                p = new Vec3(p.X, p.Y, Math.Max(at.Z, ground.Height(p.X, p.Y)) + ClumpRadius + 1e-3 + layer * Pitch);
                bool free = true;
                foreach (var c in _clumps)
                    if ((c.Body.Position - p).LengthSquared < 4 * ClumpRadius * ClumpRadius)
                    {
                        free = false;
                        break;
                    }

                if (free) return true;
            }

            p = at;
            return false;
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
