using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [lab-mekanizma] Billiards of random balls, floating with no weight so that only the balls meet: one ball struck into another
    /// off its centre, and a struck ball breaking a rack. Judged by what a collision is: the momentum and the angular momentum of the
    /// balls are what they were; no collision gives energy; and a glancing blow ends as Newton's restitution and Coulomb's friction say
    /// for two equal solid balls: along the line of the centres the target takes m/2·(1 + e)·v_n, across it the friction gives what
    /// sliding gives, μ·J_n, unless that would stop the slip at the touch, which it does with m·v_t/7.
    /// </summary>
    public class RandomLabBilliardsTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabBilliardsTests(ITestOutputHelper output) => _out = output;

        private static readonly string[] Kinds = { "steel", "ptfe", "glass", "aluminium", "ptfe", "wood", "PLA", "ptfe" };   // (PTFE's friction lets a glancing touch slide)

        private static PhysicsScene Table() => new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };

        private static SceneBody Ball(PhysicsScene s, string id, double radius, Vec3 at, string material)
        {
            var b = SceneBody.Sphere(id, radius, 0.17, at, material);
            b.LinearDrag = b.AngularDrag = 0;
            s.AddBody(b);
            return b;
        }

        [Fact]
        public void AGlancingBlowEndsAsRestitutionAndFrictionSay()
        {
            double worst = 0, worstBook = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var rng = new Random((int)(((uint)seed + 1) * 2654435761u >> 1));
                double In(double a, double b) => a + (b - a) * rng.NextDouble();
                string kind = Kinds[seed % Kinds.Length];
                double radius = In(0.02, 0.04), speed = In(0.6, 3), angle = In(0, 55) * Math.PI / 180;
                var s = Table();
                var cue = Ball(s, "cue", radius, new Vec3(-0.15, 0, 0.5), kind);
                var target = Ball(s, "target", radius, new Vec3(0, 2 * radius * Math.Sin(angle), 0.5), kind);
                cue.Velocity = new Vec3(speed, 0, 0);
                var p0 = cue.LinearMomentum + target.LinearMomentum;
                double l0 = Spin(cue) + Spin(target);
                double e0 = cue.KineticEnergy + target.KineticEnergy;
                for (int k = 0; k < 400; k++) s.Step(5e-4);
                var props = Materials.Pair(kind, kind);
                double e = props.Restitution, mu = props.KineticFriction, m = cue.Mass;
                // the line of the centres at the touch, and across it in the table's plane
                var n = new Vec3(Math.Cos(angle), Math.Sin(angle), 0);
                var t = new Vec3(-Math.Sin(angle), Math.Cos(angle), 0);
                double vn = speed * Math.Cos(angle), vt = -speed * Math.Sin(angle);   // the cue's along n and t: its slip at the touch is vt
                double jn = m / 2 * (1 + e) * vn;
                double stick = m * Math.Abs(vt) / 7, jt = Math.Min(mu * jn, stick) * Math.Sign(vt);   // what the friction gives the target along t
                var targetV = n * (jn / m) + t * (jt / m);
                var cueV = new Vec3(speed, 0, 0) - targetV;
                double off = Math.Max((target.Velocity - targetV).Length, (cue.Velocity - cueV).Length) / speed;
                var p1 = cue.LinearMomentum + target.LinearMomentum;
                double l1 = Spin(cue) + Spin(target), e1 = cue.KineticEnergy + target.KineticEnergy;
                double book = Math.Max((p1 - p0).Length / (m * speed), Math.Abs(l1 - l0) / (m * speed * radius));
                _out.WriteLine($"seed {seed}: {kind} r {radius * 1000:F0} mm, {speed:F2} m/s, {angle * 180 / Math.PI:F1}° off (e {e:F2}, μ {mu:F2}, {(Math.Abs(jt) < stick ? "slides" : "sticks")}); off the closed form by {off:P2} of the speed; momentum and spin booked to {book:E1}; energy {e1 / e0:P2} of before");
                Assert.True(e1 <= e0 * (1 + 1e-6), $"seed {seed}: energy grew {e1 / e0:P3}");
                worst = Math.Max(worst, off);
                worstBook = Math.Max(worstBook, book);
            }

            _out.WriteLine($"at most {worst:P2} of the speed off the closed form; books {worstBook:E1}");
            Assert.True(worst < 0.03, $"{worst:P2}");   // (1 % but where the friction stops the slip just as the blow ends: 2.5 %)
            Assert.True(worstBook < 1e-9, $"{worstBook:E1}");
        }

        /// <summary>The angular momentum about the table's upright through the origin: x × m·v + I·ω.</summary>
        private static double Spin(SceneBody b) => b.Position.Cross(b.LinearMomentum).Z + b.SpinMomentum.Z;

        /// <summary>A rack of balls broken by a struck one: momentum and spin booked to the bit's last places, energy only lost.</summary>
        [Fact]
        public void ABreakKeepsItsMomentumAndLosesOnlyEnergy()
        {
            double worstBook = 0;
            for (int seed = 0; seed < 8; seed++)
            {
                var rng = new Random((int)(((uint)seed + 101) * 2654435761u >> 1));
                double In(double a, double b) => a + (b - a) * rng.NextDouble();
                string kind = Kinds[rng.Next(Kinds.Length)];
                double radius = In(0.02, 0.035), speed = In(1, 4);
                var s = Table();
                var balls = new List<SceneBody>();
                int rows = rng.Next(2, 6);
                for (int row = 0; row < rows; row++)
                for (int i = 0; i <= row; i++)
                    balls.Add(Ball(s, $"b{row}{i}", radius, new Vec3(row * radius * Math.Sqrt(3) * 1.0005, (i - row / 2.0) * 2 * radius * 1.0005, 0.5), kind));
                var cue = Ball(s, "cue", radius, new Vec3(-0.2, In(-0.3, 0.3) * radius, 0.5), kind);
                cue.Velocity = new Vec3(speed, 0, 0);
                balls.Add(cue);
                Vec3 P() => balls.Aggregate(Vec3.Zero, (a, b) => a + b.LinearMomentum);
                double L() => balls.Sum(Spin);
                double E() => balls.Sum(b => b.KineticEnergy);
                var p0 = P();
                double l0 = L(), e0 = E(), previous = e0, grew = 0;
                for (int k = 0; k < 1000; k++)
                {
                    s.Step(5e-4);
                    double now = E();
                    grew = Math.Max(grew, (now - previous) / e0);
                    previous = now;
                }

                double m = cue.Mass, book = Math.Max((P() - p0).Length / (m * speed), Math.Abs(L() - l0) / (m * speed * radius));
                _out.WriteLine($"seed {seed}: {kind}, {balls.Count - 1} balls in {rows} rows, struck at {speed:F2} m/s: momentum and spin booked to {book:E1}; energy {E() / e0:P1} of the stroke's, grew at most {grew:E1} of it in a step");
                Assert.True(grew < 1e-6, $"seed {seed}: energy grew {grew:E1}");
                worstBook = Math.Max(worstBook, book);
            }

            Assert.True(worstBook < 1e-9, $"{worstBook:E1}");
        }
    }
}
