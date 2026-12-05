using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[enerji-momentum] The bodies' momentum books: what they hold, what each source gave them, what was not booked.</summary>
    public sealed class MomentumBalance
    {
        /// <summary>What the moving bodies held at the start and hold now: Σ m·v (N·s) and their angular momentum about the world's origin (N·m·s).</summary>
        public Vec3 StartLinear { get; set; }
        public Vec3 NowLinear { get; set; }
        public Vec3 StartAngular { get; set; }
        public Vec3 NowAngular { get; set; }

        /// <summary>Each source's linear and angular impulse to the bodies since the start.</summary>
        public List<(MomentumSource Source, Vec3 Linear, Vec3 Angular)> Sources { get; } = new List<(MomentumSource, Vec3, Vec3)>();

        /// <summary>The change no source booked: Δ(what they hold) − Σ sources. Near zero when every coupling books what it gives.</summary>
        public Vec3 UnaccountedLinear { get; set; }
        public Vec3 UnaccountedAngular { get; set; }

        /// <summary>
        /// The Outside source by its sites (the liquid's push, the cables' pull, the gas, the fields, the magnets…): each
        /// site's linear and angular impulse. What Outside holds beyond their sum came from no named site (a script's force).
        /// </summary>
        public List<(string Site, Vec3 Linear, Vec3 Angular)> OutsideSites { get; } = new List<(string, Vec3, Vec3)>();

        /// <summary>The scale an unbooked change is read against: Σ |each source's impulse| (N·s).</summary>
        public double TotalLinear { get; set; }
        public double TotalAngular { get; set; }
    }

    public sealed partial class WorldPhysics
    {
        private (Vec3 Linear, Vec3 Angular)? _momentumStart;
        private readonly Dictionary<string, (Vec3 Linear, Vec3 Angular)> _momentumSites = new Dictionary<string, (Vec3, Vec3)>(StringComparer.Ordinal);

        /// <summary>A site's push on a body over the step it acted in (its force and torque held through the step).</summary>
        private void BookMomentum(string site, SceneBody b, Vec3 force, Vec3 torque)
        {
            if (!b.IsStatic && !Scene.IsAsleep(b))
            {
                var l = force * Step;
                _momentumSites.TryGetValue(site, out var s);
                _momentumSites[site] = (s.Linear + l, s.Angular + b.Position.Cross(l) + torque * Step);
            }
        }

        /// <summary>
        /// [enerji-momentum] The bodies' momentum books since the world's first step: the gravity, the ground (floor, fixed
        /// parts, joints to the world), the air, the wheels, the propellers, forces from outside the scene (liquids, cables,
        /// gas, fields, scripts) and damping, each with its linear and angular impulse; what the bodies hold; and what no
        /// source booked (a velocity set from outside the solver, a coupling that is not equal and opposite).
        /// </summary>
        public MomentumBalance MomentumBalance()
        {
            var now = Scene.BodiesMomentum();
            var start = _momentumStart ?? now;
            var r = new MomentumBalance { StartLinear = start.Linear, StartAngular = start.Angular, NowLinear = now.Linear, NowAngular = now.Angular };
            Vec3 sumL = Vec3.Zero, sumA = Vec3.Zero;
            foreach (MomentumSource s in Enum.GetValues(typeof(MomentumSource)))
            {
                var l = Scene.MomentumFrom(s);
                var a = Scene.AngularMomentumFrom(s);
                r.Sources.Add((s, l, a));
                sumL += l;
                sumA += a;
                r.TotalLinear += l.Length;
                r.TotalAngular += a.Length;
            }

            foreach (var (site, (l, a)) in _momentumSites) r.OutsideSites.Add((site, l, a));
            r.UnaccountedLinear = now.Linear - start.Linear - sumL;
            r.UnaccountedAngular = now.Angular - start.Angular - sumA;
            return r;
        }

        /// <summary>Opens the momentum books on what the bodies hold before the first step.</summary>
        private void StartMomentum()
        {
            if (_momentumStart != null) return;
            _momentumStart = Scene.BodiesMomentum();
            Scene.ResetMomentum();
            _momentumSites.Clear();
        }
    }
}
