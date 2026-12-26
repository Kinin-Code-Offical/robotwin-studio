using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [f-acik-su] Open water (Sandbox/WorldPhysics.Water.cs): the hull the particle tank floats (FloatingHullTests, d20-3)
    /// floats in a lake as deep as Archimedes says and rights or capsizes the same way; a box barge rolls at
    /// 2π·√(I/(m·g·GM)), GM = KB + B²/(12·d) − KG; a small buoy rides Airy waves, heaving at their frequency by A/(1 − (m + mₐ)·ω²/(ρ·g·A_wp)).
    /// </summary>
    public class OpenWaterTests
    {
        private readonly ITestOutputHelper _out;

        public OpenWaterTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) => o.Shape == "sphere"
            ? new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeX / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeX / 2, o.SizeX), MassKg = o.MassKg ?? 0.05, Shape = "sphere" }
            : new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.05, Shape = "box" };

        private const double L = 0.10, B = 0.06, H = 0.04, Wall = 0.002, Load = 0.1, Surface = 1.0;

        /// <summary>Airy waves' angular frequency at the lake's depth: ω² = g·k·tanh(k·d).</summary>
        private static double Omega(double lambda)
        {
            double k = 2 * Math.PI / lambda;
            return Math.Sqrt(9.81 * k * Math.Tanh(k * Surface));
        }

        private static WorldDocument Lake(double wave = 0, double wavelength = 2)
        {
            var w = new WorldDocument();
            var lake = w.AddBody("box", 4, 4, Surface, new WorldPose(), "PLA");
            lake.Parameters[WorldPhysics.WaterKey] = "water";
            if (wave > 0)
            {
                lake.Parameters["water.wave"] = wave.ToString(System.Globalization.CultureInfo.InvariantCulture);
                lake.Parameters["water.wavelength"] = wavelength.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return w;
        }

        private (double Draft, double Tilt, double Mass, double Swing) Hull(double loadHeight, double tilt, double seconds)
        {
            var w = Lake();
            // set down near its floating depth: dropped from higher it would overshoot past its rim and swamp (the water
            // takes none of its heave away in waves)
            double hullMass = 1240 * (L * B * H - (L - 2 * Wall) * (B - 2 * Wall) * (H - Wall));
            var hull = w.AddBody("box", L, B, H, new WorldPose { Z = Surface - (hullMass + Load) / (998.2 * L * B), Roll = tilt }, "PLA");
            hull.Parameters["shell"] = "true";
            hull.Parameters["wall"] = Wall.ToString(System.Globalization.CultureInfo.InvariantCulture);
            hull.MassKg = hullMass;
            var off = hull.Pose.Orientation.Rotate(new Vec3(0, 0, Wall + loadHeight));
            var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = off.X, Y = off.Y, Z = hull.Pose.Z + off.Z, Roll = tilt }, "steel");
            block.MassKg = Load;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = block.Id, ObjectB = hull.Id });
            var p = WorldPhysics.Build(w, Geometry, null);
            double swing = 0;
            int n = (int)(seconds / 1e-3);
            for (int i = 0; i < n; i++)
            {
                p.Advance(1e-3, null);
                if (i >= n - 1000) swing = Math.Max(swing, Math.Acos(Math.Min(1, p.PoseOf(hull.Id)!.Value.Orientation.Rotate(Vec3.UnitZ).Z)) * 180 / Math.PI);
            }

            var pose = p.PoseOf(hull.Id)!.Value;
            var up = pose.Orientation.Rotate(Vec3.UnitZ);
            double angle = Math.Acos(Math.Min(1, up.Z)) * 180 / Math.PI;
            return (Surface - pose.Position.Z, angle, hullMass + Load, swing);
        }

        [Fact]
        public void TheTanksHullFloatsInALakeAsDeepAsArchimedesSays()
        {
            var (draft, angle, mass, _) = Hull(0, 0, 3);
            double theory = mass / (998.2 * L * B);
            _out.WriteLine($"draft {draft * 1000:F2} mm (Archimedes {theory * 1000:F2} mm for {mass * 1000:F0} g), tilted {angle:F2}°");
            ValidationRecord.Row("water.hull-draft", theory * 1000, draft * 1000, "mm", 2, 1);
            Assert.InRange(draft, 0.98 * theory, 1.02 * theory);
            Assert.True(angle < 1, "it floats level");
        }

        [Fact]
        public void TippedInALakeWithItsLoadLowItRightsItselfAndWithItHighItCapsizes()
        {
            var (_, _, _, low) = Hull(0, 10, 2);
            var (_, high, _, _) = Hull(0.06, 10, 2);
            _out.WriteLine($"tipped 10°: with the block on the floor it rocks within {low:F1}° of upright, with it on a 60 mm post it lies at {high:F1}°");
            Assert.True(low < 10.5, "with its load low it rocks about upright, never past where it started");
            Assert.True(high > 45, "with its load high it capsizes");
        }

        [Fact]
        public void ABoxBargeRollsAtItsHydrostaticPeriod()
        {
            const double Lx = 0.4, By = 0.3, Hz = 0.1, Ratio = 0.5;
            var w = Lake();
            var barge = w.AddBody("box", Lx, By, Hz, new WorldPose { Z = Surface - Ratio * Hz, Roll = 5 }, "wood");
            double m = Ratio * 998.2 * Lx * By * Hz, d = Ratio * Hz;
            barge.MassKg = m;
            var p = WorldPhysics.Build(w, Geometry, null);
            var roll = new List<(double T, double A)>();
            for (int i = 0; i < 3000; i++)
            {
                p.Advance(1e-3, null);
                var up = p.PoseOf(barge.Id)!.Value.Orientation.Rotate(Vec3.UnitZ);
                roll.Add((i * 1e-3, Math.Atan2(-up.Y, up.Z)));
            }

            var ups = new List<double>();
            for (int i = 1; i < roll.Count; i++)
                if (roll[i - 1].A < 0 && roll[i].A >= 0) ups.Add(roll[i - 1].T + (roll[i].T - roll[i - 1].T) * (-roll[i - 1].A) / (roll[i].A - roll[i - 1].A));
            double period = (ups[^1] - ups[0]) / (ups.Count - 1);
            double gm = d / 2 + By * By / (12 * d) - Hz / 2, inertia = m * (By * By + Hz * Hz) / 12;
            double theory = 2 * Math.PI * Math.Sqrt(inertia / (m * 9.81 * gm));
            _out.WriteLine($"rolled through {ups.Count} periods of {period:F4} s (2π√(I/(m·g·GM)) {theory:F4} s, GM {gm * 1000:F1} mm); its swing {roll.Take(600).Max(r => Math.Abs(r.A)) * 180 / Math.PI:F2}° → {roll.Skip(2400).Max(r => Math.Abs(r.A)) * 180 / Math.PI:F2}°");
            ValidationRecord.Row("water.barge-roll", theory, period, "s", 4, 1);
            Assert.InRange(period, 0.95 * theory, 1.05 * theory);
        }

        [Fact]
        public void ASmallBuoyRidesTheWavesAtTheirHeightAndPeriod()
        {
            const double A = 0.04, Lambda = 3, R = 0.05;
            var w = Lake(A, Lambda);
            var buoy = w.AddBody("sphere", 2 * R, 2 * R, 2 * R, new WorldPose { Z = Surface + A - R }, "PLA");   // riding the crest at x = 0 when the waves start
            buoy.MassKg = 0.5 * 998.2 * 4.0 / 3 * Math.PI * R * R * R;
            var p = WorldPhysics.Build(w, Geometry, null);
            p.Scene.FindBody(buoy.Id)!.Velocity = new Vec3(A * Omega(Lambda), 0, 0);   // moving with the water at the crest
            // its heave at the waves' frequency, over a whole number of their periods (its own free heave, undamped by
            // radiated waves, is left out)
            double omega = Omega(Lambda), period = 2 * Math.PI / omega, c = 0, sn = 0, start = 2;
            int steps = (int)Math.Round(3 * period / 1e-3);
            for (int i = 0; i < (int)(start / 1e-3) + steps; i++)
            {
                p.Advance(1e-3, null);
                if (i < (int)(start / 1e-3)) continue;
                double t = (i + 1) * 1e-3, zz = p.Scene.FindBody(buoy.Id)!.Position.Z;   // its centre (its pose's origin, its bottom, turns as it rolls)
                c += zz * Math.Cos(omega * t);
                sn += zz * Math.Sin(omega * t);
            }

            double heave = 2 * Math.Sqrt(c * c + sn * sn) / steps;
            // [dalga-ivmesi] the water in its place would ride with the surface, and so does it, but for the water it is in, 3R/8 down,
            // swinging e^(−3kR/8) as much as the surface does: (K − (m + mₐ)·ω²·e^(−3kR/8))/(K − (m + mₐ)·ω²) of the waves
            double m = buoy.MassKg!.Value, ma = 0.5 * 998.2 * 2.0 / 3 * Math.PI * R * R * R, stiffness = 998.2 * 9.81 * Math.PI * R * R;
            double swing = (m + ma) * omega * omega, rao = (stiffness - swing * Math.Exp(-2 * Math.PI / Lambda * 3 * R / 8)) / (stiffness - swing);
            _out.WriteLine($"heave at the waves' {period:F3} s: {heave * 1000:F2} mm (the waves' {A * 1000:F0} mm × {rao:F4}, {A * rao * 1000:F2} mm)");
            ValidationRecord.Row("water.buoy-heave", A * rao * 1000, heave * 1000, "mm", 2, 1);
            Assert.InRange(heave, 0.99 * A * rao, 1.01 * A * rao);
        }

        /// <summary>
        /// [ortak-kose] Two worlds in the water at the same time leave each other alone. A ready part's shape is one for every world
        /// that has it, and its corners in the world were kept with the shape: of 400 runs of the underwater robot, sixteen at a
        /// time, 393 came out each its own way.
        /// </summary>
        [Fact]
        public void WorldsRunAtTheSameTimeDoNotFloatOnOneAnothersCorners()
        {
            string Run()
            {
                var w = WorldCatalog.Build("su-alti-robotu", RobotTwin.CoreSim.Design.PartLibrary.Default)!;
                using var r = new RobotTwin.CoreSim.Automation.WorldRunner(w, new RobotTwin.CoreSim.Automation.RunnerOptions { Firmware = false });
                for (int k = 0; k < 40; k++) r.Step(0.001);
                return string.Join(" ", r.Physics!.Scene.Bodies.Select(b => $"{b.Id}:{b.Position.X:R},{b.Position.Y:R},{b.Position.Z:R},{b.Velocity.Z:R},{b.AngularVelocity.X:R}"));
            }

            string alone = Run();
            const int Threads = 4, Each = 12;
            var others = new string[Threads * Each];
            var team = Enumerable.Range(0, Threads).Select(t => new System.Threading.Thread(() =>
            {
                for (int i = 0; i < Each; i++) others[t * Each + i] = Run();
            })).ToArray();
            foreach (var t in team) t.Start();
            foreach (var t in team) t.Join();
            int apart = others.Count(o => o != alone);
            _out.WriteLine($"{others.Length} runs, {Threads} at a time: {apart} other than the one run alone");
            Assert.Equal(0, apart);
        }
    }
}
