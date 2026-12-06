using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [rulman-asinma] A rolling bearing's life as the world uses it: ISO 281's basic rating life L10 = (C/P)³ million
    /// revolutions at a constant equivalent load P, and under a load that varies the Palmgren–Miner sum of each
    /// revolution's share (P/C)³/10⁶ (one at L10: one bearing in ten has failed by fatigue). P is the deep groove ball
    /// bearing's equivalent load from the joint's reaction, radial F_r and axial F_a to its axis: F_r while F_a/F_r ≤ e,
    /// 0.56·F_r + Y·F_a past it, e and Y from F_a/C0 (ISO 281's table). The static load P0 = max(F_r, 0.6·F_r + 0.5·F_a)
    /// against the static rating C0 (ISO 76): under one, the raceways dent.
    /// </summary>
    public sealed class BearingLife
    {
        internal BearingLife(string joint, string part, string name, double c, double c0, SceneJoint scene)
        {
            Joint = joint;
            Part = part;
            Name = name;
            DynamicRating = c;
            StaticRating = c0;
            Scene = scene;
        }

        internal SceneJoint Scene { get; }

        /// <summary>The world joint it turns in and the bearing part (its object id) and its name.</summary>
        public string Joint { get; }

        public string Part { get; }

        public string Name { get; }

        /// <summary>The catalogue's basic dynamic and static load ratings C and C0 (N).</summary>
        public double DynamicRating { get; }

        public double StaticRating { get; }

        /// <summary>Revolutions turned and the time it was watched (s).</summary>
        public double Revolutions { get; private set; }

        public double Seconds { get; private set; }

        /// <summary>The Palmgren–Miner sum Σ (P/C)³·Δn/10⁶: the share of L10 used.</summary>
        public double Damage { get; private set; }

        /// <summary>The equivalent load now (N) and the largest static load seen (N).</summary>
        public double Load { get; private set; }

        public double PeakStaticLoad { get; private set; }

        /// <summary>The equivalent load of the whole run (N): the cube-mean ISO 281 takes for a varying load, (Σ P³·Δn / Σ Δn)^⅓.</summary>
        public double MeanLoad => Revolutions > 0 ? DynamicRating * Math.Cbrt(Damage * 1e6 / Revolutions) : 0;

        /// <summary>L10 at the run's mean load (revolutions); ∞ while it carries nothing.</summary>
        public double LifeRevolutions => MeanLoad > 0 ? Math.Pow(DynamicRating / MeanLoad, 3) * 1e6 : double.PositiveInfinity;

        /// <summary>L10 in hours of running as the run ran (its mean speed); ∞ while it stands or carries nothing.</summary>
        public double LifeHours => Revolutions > 0 && Seconds > 0 && Damage > 0 ? Seconds / Damage / 3600 : double.PositiveInfinity;

        /// <summary>C0 over the largest static load: under one the raceways took a dent.</summary>
        public double StaticSafety => PeakStaticLoad > 0 ? StaticRating / PeakStaticLoad : double.PositiveInfinity;

        internal bool Told, ToldStatic;

        // ISO 281 (and its deep groove ball bearing table, as Shigley's Table 11-1 gives it): F_a/C0 → e, Y
        private static readonly double[] RatioA = { 0.014, 0.021, 0.028, 0.042, 0.056, 0.070, 0.084, 0.110, 0.17, 0.28, 0.42, 0.56 };
        private static readonly double[] RatioE = { 0.19, 0.21, 0.22, 0.24, 0.26, 0.27, 0.28, 0.30, 0.34, 0.38, 0.42, 0.44 };
        private static readonly double[] RatioY = { 2.30, 2.15, 1.99, 1.85, 1.71, 1.63, 1.55, 1.45, 1.31, 1.15, 1.04, 1.00 };

        /// <summary>The deep groove ball bearing's equivalent dynamic load (N) of a radial and an axial load against C0 (ISO 281).</summary>
        public static double EquivalentLoad(double radial, double axial, double c0)
        {
            radial = Math.Abs(radial);
            axial = Math.Abs(axial);
            if (axial <= 0 || c0 <= 0) return radial;
            double r = axial / c0;
            int k = 0;
            while (k < RatioA.Length - 2 && r > RatioA[k + 1]) k++;
            double t = Math.Max(0, Math.Min(1, (r - RatioA[k]) / (RatioA[k + 1] - RatioA[k])));
            double e = RatioE[k] + t * (RatioE[k + 1] - RatioE[k]), y = RatioY[k] + t * (RatioY[k + 1] - RatioY[k]);
            if (r < RatioA[0]) (e, y) = (RatioE[0], RatioY[0]);
            return radial > 0 && axial / radial <= e ? radial : 0.56 * radial + y * axial;
        }

        /// <summary>The static equivalent load (ISO 76, deep groove ball bearing).</summary>
        public static double StaticLoad(double radial, double axial) => Math.Max(Math.Abs(radial), 0.6 * Math.Abs(radial) + 0.5 * Math.Abs(axial));

        /// <summary>One step: <paramref name="turned"/> radians at the loads (N) the step carried.</summary>
        internal void Add(double radial, double axial, double turned, double dt)
        {
            Load = EquivalentLoad(radial, axial, StaticRating);
            PeakStaticLoad = Math.Max(PeakStaticLoad, StaticLoad(radial, axial));
            double revolutions = Math.Abs(turned) / (2 * Math.PI);
            Revolutions += revolutions;
            Seconds += dt;
            if (Load > 0 && DynamicRating > 0) Damage += Math.Pow(Load / DynamicRating, 3) * revolutions / 1e6;
        }
    }

    public sealed partial class WorldPhysics
    {
        private readonly List<BearingLife> _bearingLives = new List<BearingLife>();

        /// <summary>[rulman-asinma] The rolling bearings with catalogue ratings that the world's shafts turn in, and how much of their life they used.</summary>
        public IReadOnlyList<BearingLife> BearingLives => _bearingLives;

        /// <summary>[rulman-asinma] A hinge that turns in a catalogue bearing part (a 608, a 6000…) keeps its life.</summary>
        private void KeepBearingLife(WorldDocument world, WorldJoint j, SceneJoint joint)
        {
            if (j.Kind != WorldJointKind.Hinge) return;
            foreach (var id in new[] { j.ObjectA, j.ObjectB })
            {
                var o = id != null ? world.Find(id) : null;
                if (DriveParts.Of(o) is { DynamicLoadRating: > 0 } spec)
                {
                    _bearingLives.Add(new BearingLife(j.Id, o!.Id, o.Name, spec.DynamicLoadRating, spec.StaticLoadRating, joint));
                    return;
                }
            }
        }

        /// <summary>[rulman-asinma] After the bodies: each bearing's step at its joint's reaction and turn.</summary>
        private void StepLife(double dt)
        {
            foreach (var b in _bearingLives)
            {
                var j = b.Scene;
                if (j.Broken) continue;
                var axis = j.WorldAxis.Normalized();
                var f = j.ReactionForce;
                double axial = f.Dot(axis);
                double radial = (f - axis * axial).Length;
                b.Add(radial, axial, j.Speed * dt, dt);
                if (!b.ToldStatic && b.StaticSafety < 1)
                {
                    b.ToldStatic = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, b.Part, PhysicsEventKind.Information, EventCodes.BearingOverloaded,
                        $"{b.Name}: statik yük {b.PeakStaticLoad:0} N, rulmanın statik yük sayısının ({b.StaticRating:0} N) üstünde: yuvarlanma yolları ezilir",
                        Invariant($"{b.Name}: a static load of {b.PeakStaticLoad:0} N, over the bearing's static rating ({b.StaticRating:0} N): its raceways dent"),
                        b.PeakStaticLoad, false));
                }

                if (!b.Told && b.Damage >= 1)
                {
                    b.Told = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, b.Part, PhysicsEventKind.Information, EventCodes.BearingLifeReached,
                        $"{b.Name}: L10 ömrü doldu ({b.Revolutions / 1e6:0.##} milyon devir, ortalama eşdeğer yük {b.MeanLoad:0} N): on rulmandan biri yorulmuştur",
                        Invariant($"{b.Name}: its L10 life is used up ({b.Revolutions / 1e6:0.##} million revolutions at a mean equivalent load of {b.MeanLoad:0} N): one bearing in ten has failed by fatigue"),
                        b.Revolutions, false));
                }
            }
        }
    }
}
