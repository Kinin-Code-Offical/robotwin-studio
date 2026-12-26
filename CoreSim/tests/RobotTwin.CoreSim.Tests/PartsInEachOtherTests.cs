using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ic-ice] Machines put together at random with their parts in one another, as a model does whose parts were not laid out yet: two to six parts on hinges, slides, balls
    /// and fixed joints, with springs, stops, drives, gears and ropes. Their joints hold them that way, so what touches cannot part them, and nothing there gives a part
    /// more than a few metres a second. Those listed here flew apart, at anything up to no number at all; of 4000 it was one in 170 with their middles 30 mm
    /// apart, and one in 80 at 15 mm.
    /// </summary>
    public class PartsInEachOtherTests
    {
        private readonly ITestOutputHelper _out;

        public PartsInEachOtherTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0.03)]
        [InlineData(0.015)]
        public void AMachineWithItsPartsInOneAnotherStaysTogether(double apart)
        {
            int[] seeds = apart > 0.02
                ? new[] { 147, 225, 245, 307, 597, 784, 988, 1060, 1070, 1274, 1612, 1834, 1840, 1846, 1969, 2028, 2109, 2224, 2562, 2563, 2716, 2982, 3064 }
                : new[] { 232, 303, 549, 978, 1070, 1274, 1612, 1789, 1912, 2306, 2562, 2635, 2689, 2802, 3289, 3695 };
            var fastest = seeds.Select(seed => (Seed: seed, Speed: Fastest(seed, apart))).ToList();
            var flown = fastest.Where(q => !(q.Speed < 40)).ToList();
            _out.WriteLine($"{seeds.Length} machines, the fastest part of the others {fastest.Except(flown).Max(q => q.Speed):F1} m/s; flown apart: {string.Join(", ", flown.Select(q => $"{q.Seed} at {q.Speed:G3} m/s"))}");
            Assert.True(flown.Count == 0, $"{flown.Count} of {seeds.Length} flew apart");   // [ic-ice-kopus] (1612 went to no number at all: what held it was pushed against its own rounding)
        }

        /// <summary>The fastest any of its parts goes in 0.4 s (m/s).</summary>
        private static double Fastest(int seed, double apart)
        {
            var rng = new Random(seed);
            double U(double a, double b) => a + (b - a) * rng.NextDouble();
            bool Chance(double p) => rng.NextDouble() < p;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = Chance(0.5) };
            int n = rng.Next(2, 7);
            var parts = new List<SceneBody>();
            var axes = new List<SceneJoint>();
            for (int i = 0; i < n; i++)
            {
                var at = i == 0 ? new Vec3(0, 0, 0.6) : parts[rng.Next(parts.Count)].Position;
                var on = i == 0 ? null : parts.First(p => p.Position.Equals(at));
                var to = i == 0 ? at : at + new Vec3(rng.Next(3) == 0 ? U(0.07, 0.1) : 0, rng.Next(3) == 0 ? U(0.07, 0.1) : 0, 0) + new Vec3(0, 0, i * apart);
                var size = new Vec3(U(0.02, 0.05), U(0.02, 0.05), U(0.02, 0.05));
                double mass = Math.Exp(U(Math.Log(0.05), Math.Log(2)));
                var p = Chance(0.7) ? SceneBody.Box("p" + i, size, mass, to, "steel") : Chance(0.5) ? SceneBody.Sphere("p" + i, size.X / 2, mass, to, "steel") : SceneBody.Cylinder("p" + i, size.X / 2, size.Z, mass, to, "steel");
                s.AddBody(p);
                parts.Add(p);
                if (i == 0 && Chance(0.4)) continue;
                var kind = (JointKind)rng.Next(4);
                var axis = rng.Next(3) == 0 ? Vec3.UnitX : rng.Next(2) == 0 ? Vec3.UnitY : Vec3.UnitZ;
                var j = s.AddJoint(kind, p, on, (at + to) * 0.5, axis, "j" + i);
                if (on != null) s.NoCollide.Add((p, on));
                if (kind == JointKind.Fixed && Chance(0.6)) j.Weld = true;
                if (kind != JointKind.Hinge && kind != JointKind.Slider) continue;
                axes.Add(j);
                bool turns = kind == JointKind.Hinge;
                if (Chance(0.3)) (j.Lower, j.Upper) = turns ? (-0.5, 0.5) : (-0.02, 0.02);
                if (Chance(0.3)) j.Damping = turns ? 0.01 : 5;
                if (Chance(0.3)) (j.SpringStiffness, j.SpringRest) = turns ? (0.5, 0.2) : (500, 0.01);
                if (Chance(0.3)) (j.Drive, j.TargetSpeed, j.MaxTorque) = (JointDrive.Velocity, turns ? 3 : 0.1, turns ? 0.3 : 10);
                else if (Chance(0.3)) j.MotorTorque = turns ? 0.05 : 3;
                if (Chance(0.3)) j.Friction = turns ? 0.02 : 1;
            }

            if (axes.Count > 1 && Chance(0.5)) s.Couplings.Add(new SceneCoupling("c", axes[0], axes[1], U(0.5, 3)) { Efficiency = Chance(0.5) ? 1 : 0.8 });
            if (Chance(0.4))
            {
                var a = parts[rng.Next(parts.Count)];
                var far = a.Position + new Vec3(U(-0.3, 0.3), U(-0.3, 0.3), 0.4);
                s.Tethers.Add(new SceneTether(a, new Vec3(0.01, 0, 0), null, far) { Stiffness = 2e4, Damping = 20, Length = (far - a.Position).Length * 0.99 });
            }

            if (Chance(0.2)) s.Holds.Add(new SceneHold(parts[rng.Next(parts.Count)], Vec3.UnitZ, Chance(0.5)) { SpeedTo = 0.1, Limit = 40 });
            if (Chance(0.25))
            {
                var pulley = SceneBody.Cylinder("pulley", 0.05, 0.02, 1, new Vec3(2, 0, 1), "steel");
                pulley.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                s.AddBody(pulley);
                s.AddJoint(JointKind.Hinge, pulley, null, pulley.Position, Vec3.UnitY, "bearing");
                var load = s.AddBody(SceneBody.Box("load", new Vec3(0.04, 0.04, 0.04), 1, new Vec3(2.05, 0, 0.5), "steel"));
                var rope = new SceneTether(null, new Vec3(1.95, 0, 0.5), load, new Vec3(0, 0, 0.02)) { Stiffness = 2e5, Damping = 200 };
                rope.Wraps.Add(new TetherWrap(pulley, Vec3.Zero, pulley.Orientation.InverseRotate(Vec3.UnitY), 0.05, 1, 0.2));
                rope.Length = s.MeasureWrapped(rope);
                s.Tethers.Add(rope);
            }

            for (int k = rng.Next(3); k > 0; k--)
            {
                var a = parts[rng.Next(parts.Count)];
                var way = new Vec3(U(-1, 1), U(-1, 1), U(-0.3, 1)).Normalized();
                var ball = s.AddBody(SceneBody.Sphere("ball" + k, 0.015, U(0.05, 0.5), a.Position + way * 0.12, "steel"));
                ball.Velocity = way * -U(1, 4);
            }

            foreach (var b in s.Bodies) (b.LinearDrag, b.AngularDrag, b.DragArea) = (0, 0, Vec3.Zero);
            double dt = Chance(0.5) ? 1e-3 : 2.5e-4, most = 0;
            for (int i = 0; i < (int)(0.4 / dt + 0.5) && most < 40; i++)
            {
                s.Step(dt);
                most = Math.Max(most, s.Bodies.Max(b => double.IsNaN(b.Velocity.Length) ? double.PositiveInfinity : b.Velocity.Length));
            }

            return most;
        }
    }
}
