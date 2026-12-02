using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d2-7] The same physics from a millimetre to thirty metres, at the app's step (1 ms, 0.5 ms substeps): a pendulum of
    /// length L, a box of side L sliding to a stop, the box held on a 20° slope and a steel ball dropped L, each against its
    /// theory. What the step leaves grows as the motion gets quicker for its size: a pendulum's period by (ω·h)², a bounce by
    /// what gravity adds in a substep against the impact's speed, g·h / v (7 % at a millimetre at 1 ms, under 1 % at 0.1 ms).
    /// The solver's few absolute thresholds (a contact sticks below 5 mm/s, bounces above 0.1 m/s) are the limits: a ball
    /// dropped less than half a millimetre lands without bouncing.
    /// </summary>
    public class ScaleTests
    {
        private readonly ITestOutputHelper _out;

        public ScaleTests(ITestOutputHelper output) => _out = output;

        private const double Dt = 1e-3;

        private static void Run(PhysicsScene s, double seconds, double dt)
        {
            int n = (int)Math.Round(seconds / dt);
            for (int i = 0; i < n; i++) s.Step(dt);
        }

        [Theory]
        [InlineData(0.001, 1e-3)]
        [InlineData(0.001, 1e-4)]
        [InlineData(0.01, 1e-3)]
        [InlineData(0.1, 1e-3)]
        [InlineData(1.0, 1e-3)]
        [InlineData(10.0, 1e-3)]
        [InlineData(30.0, 1e-3)]
        public void ThePhysicsHoldsFromAMillimetreToThirtyMetres(double L, double dt)
        {
            // a pendulum of length L let go 10°: its period, 2π√(L/g)·(1 + θ²/16)
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            double th = 10 * Math.PI / 180;
            var pivot = new Vec3(0, 0, 2 * L);
            var bob = s.AddBody(SceneBody.Sphere("bob", 0.02 * L, 1.0, pivot + new Vec3(L * Math.Sin(th), 0, -L * Math.Cos(th)), "steel"));
            bob.DragArea = Vec3.Zero;
            s.AddJoint(JointKind.Ball, bob, null, pivot, Vec3.UnitY, "p");
            double theory = 2 * Math.PI * Math.Sqrt(L / 9.81) * (1 + th * th / 16), t = 0, last = bob.Position.X - pivot.X;
            var crossings = new List<double>();
            while (t < 3.2 * theory && crossings.Count < 3)
            {
                s.Step(dt);
                t += dt;
                double x = bob.Position.X - pivot.X;
                if (Math.Sign(x) != Math.Sign(last)) crossings.Add(t - dt * x / (x - last));   // the crossing within the step
                last = x;
            }

            double period = crossings[2] - crossings[0];

            // a box of side L sliding at √(gL) on wood (μk 0.30): it stops in v² / (2·μk·g)
            s = new PhysicsScene { GroundMaterial = "wood", AirDensity = 0 };
            var box = s.AddBody(SceneBody.Box("b", new Vec3(L, L, L / 2), 1.0, new Vec3(0, 0, L / 4), "wood"));
            box.DragArea = Vec3.Zero;
            Run(s, 0.3, dt);
            double v = Math.Sqrt(9.81 * L), x0 = box.Position.X;
            box.Velocity = new Vec3(v, 0, 0);
            Run(s, 4 * Math.Sqrt(L / 9.81) + 0.5, dt);
            double slid = box.Position.X - x0, stop = v * v / (2 * 0.30 * 9.81);

            // the box on a 20° slope, which μs 0.5 holds: how far it creeps in 3 s
            double angle = 20 * Math.PI / 180;
            s = new PhysicsScene { Terrain = PlaneTerrain.Incline(angle), GroundMaterial = "wood", AirDensity = 0 };
            var q = Quat.FromAxisAngle(Vec3.UnitY, -angle);
            var held = s.AddBody(SceneBody.Box("b", new Vec3(L, L, L / 2), 1.0, q.Rotate(new Vec3(0, 0, L / 4 - 1e-4 * L)), "wood"));
            held.Orientation = q;
            held.DragArea = Vec3.Zero;
            Run(s, 0.3, dt);
            var p0 = held.Position;
            Run(s, 3, dt);
            double crept = (held.Position - p0).Length;

            // a steel ball of radius L/10 dropped L onto steel: its first bounce over its drop, e² (hardened steel's 0.92)
            s = new PhysicsScene { GroundMaterial = "steel", AirDensity = 0 };
            double r = L / 10;
            var ball = s.AddBody(SceneBody.Sphere("ball", r, 1.0, new Vec3(0, 0, r + L), "steel"));
            ball.DragArea = Vec3.Zero;
            double top = 0, tb = 0, e2 = Materials.Pair("steel", "steel").Restitution;
            e2 *= e2;
            bool up = false;
            while (tb < 3 * Math.Sqrt(2 * L / 9.81) + 0.05)
            {
                double vz = ball.Velocity.Z;
                s.Step(dt);
                tb += dt;
                if (!up && vz < 0 && ball.Velocity.Z > 0) up = true;
                if (up) top = Math.Max(top, ball.Position.Z - r);
                if (up && ball.Velocity.Z < 0) break;
            }

            double h = Math.Min(dt, s.MaxSubstep), wh = Math.Sqrt(9.81 / L) * h, gh = 9.81 * h / Math.Sqrt(2 * 9.81 * L);
            _out.WriteLine($"L {L} m at {dt * 1000} ms: pendulum {period:F5} s / {theory:F5} s ({(period / theory - 1) * 100:+0.000;-0.000} %); slid {slid / stop * 100:F2} % of v²/2μg; " +
                           $"crept {crept / L * 100:F4} % of its size; bounced to {top / L:F3} of its drop (e² {e2:F3})");
            // [d21-1b] the validation page's row for this size
            string id = "scale." + (L < 0.01 ? "1mm" : L < 0.1 ? "1cm" : L < 1 ? "10cm" : L < 10 ? "1m" : L < 30 ? "10m" : "30m") + (dt < 1e-3 ? "-fine" : "");
            ValidationRecord.Cells(id, new ValidationRecord.Cell((period / theory - 1) * 100, "+0.000", percentFirst: true),
                new ValidationRecord.Cell(slid / stop * 100, "0.00", percentFirst: true),
                crept < 5e-7 * L ? ValidationRecord.Cell.Of("0") : new ValidationRecord.Cell(crept / L * 100, "0.0000", percentFirst: true),
                new ValidationRecord.Cell(top / L, "0.000"));
            Assert.InRange(period / theory, 0.9995 - wh * wh, 1.001);   // the step's (ω·h)²
            Assert.InRange(slid / stop, 0.975, 1.005);
            Assert.True(crept < 1e-4 * L, "the slope holds it");
            Assert.InRange(top / L, e2 - 0.01 - 2 * gh, e2 + 0.005);   // what gravity adds in a substep against the impact's speed
        }

        /// <summary>The limit: an impact under 0.1 m/s is a landing, not a bounce. A ball dropped 0.4 mm (0.089 m/s) stays down.</summary>
        [Fact]
        public void ABallDroppedUnderHalfAMillimetreLandsWithoutBouncing()
        {
            var s = new PhysicsScene { GroundMaterial = "steel", AirDensity = 0 };
            const double L = 0.0004, r = 0.00004;
            var ball = s.AddBody(SceneBody.Sphere("ball", r, 1.0, new Vec3(0, 0, r + L), "steel"));
            ball.DragArea = Vec3.Zero;
            double top = 0;
            bool landed = false;
            for (int i = 0; i < 100; i++)
            {
                s.Step(Dt);
                if (ball.Position.Z - r < 1e-6) landed = true;
                if (landed) top = Math.Max(top, ball.Position.Z - r);
            }

            _out.WriteLine($"dropped 0.4 mm ({Math.Sqrt(2 * 9.81 * L):F3} m/s at the floor): rose {top * 1e6:F2} µm after landing");
            Assert.True(landed);
            Assert.True(top < 0.01 * L, "below the bounce threshold it lands dead");
        }
    }
}
