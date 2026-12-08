using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dr-ip-makara] A rope over pulleys, no pulley relation written for it: Atwood's machine with the pulley's inertia, a
    /// fixed pulley without friction, the capstan holding and slipping, a block and tackle. An outside tester found Atwood's
    /// machine built without the ready-made relation did not give its acceleration.
    /// </summary>
    public class RopePulleyTests
    {
        private readonly ITestOutputHelper _out;

        public RopePulleyTests(ITestOutputHelper output) => _out = output;

        private const double G = 9.81, R = 0.05, Box = 0.04;

        /// <summary>Two boxes hanging from a rope over a pulley of radius R at 1 m: the right one heavier.</summary>
        private static (PhysicsScene Scene, SceneBody Left, SceneBody Right, SceneBody Pulley, SceneTether Rope, TetherWrap Wrap) Atwood(
            double m1, double m2, double pulleyMass, bool bearing, double friction)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var pulley = SceneBody.Cylinder("pulley", R, 0.02, Math.Max(1e-3, pulleyMass), new Vec3(0, 0, 1), "steel");
            pulley.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);   // its axis along y
            pulley.IsStatic = !bearing;
            s.AddBody(pulley);
            if (bearing) s.AddJoint(JointKind.Hinge, pulley, null, new Vec3(0, 0, 1), Vec3.UnitY, "bearing");
            var left = s.AddBody(SceneBody.Box("left", new Vec3(Box, Box, Box), m1, new Vec3(-R, 0, 0.5), "steel"));
            var right = s.AddBody(SceneBody.Box("right", new Vec3(Box, Box, Box), m2, new Vec3(R, 0, 0.5), "steel"));
            var rope = new SceneTether(left, new Vec3(0, 0, Box / 2), right, new Vec3(0, 0, Box / 2)) { Stiffness = 2e6, Damping = 2e3 };
            // over the top, from the left side to the right: counter-clockwise about the pulley's +y axis
            var wrap = new TetherWrap(pulley, Vec3.Zero, pulley.Orientation.InverseRotate(Vec3.UnitY), R, 1, friction);
            rope.Wraps.Add(wrap);
            rope.Length = 2 * (1 - 0.5 - Box / 2) + Math.PI * R;   // just taut
            s.Tethers.Add(rope);
            return (s, left, right, pulley, rope, wrap);
        }

        /// <summary>The right box's acceleration down (m/s²) from its fall over <paramref name="seconds"/>, from rest.</summary>
        private static double Fall(PhysicsScene s, SceneBody right, double seconds)
        {
            double z0 = right.Position.Z;
            int n = (int)Math.Round(seconds / 1e-3);
            for (int i = 0; i < n; i++) s.Step(1e-3);
            return 2 * (z0 - right.Position.Z) / (seconds * seconds);
        }

        [Fact]
        public void AtwoodsMachineOnABearingFeelsThePulleysInertia()
        {
            double m1 = 1, m2 = 1.5, mp = 1;
            var (s, _, right, pulley, rope, wrap) = Atwood(m1, m2, mp, true, double.PositiveInfinity);
            double a = Fall(s, right, 0.3);
            double inertia = 0.5 * mp * R * R, expected = (m2 - m1) * G / (m1 + m2 + inertia / (R * R));
            double spin = pulley.AngularVelocity.Dot(Vec3.UnitY), rim = spin * R, drop = -right.Velocity.Z;
            _out.WriteLine($"a {a:F4} m/s² (Atwood with the pulley's I/r²: {expected:F4}); the rim at {rim:F4} m/s, the box at {drop:F4} m/s; " +
                           $"pull {wrap.TensionA:F3} N on the light side, {wrap.TensionB:F3} N on the heavy; wrapped {wrap.Angle * 180 / Math.PI:F1}°");
            Assert.InRange(a / expected, 0.98, 1.02);
            Assert.InRange(rim / drop, 0.98, 1.02);   // no slip: the rim moves with the rope
            Assert.InRange(wrap.Angle, Math.PI - 0.05, Math.PI + 0.05);
            // the light side pulls m1·(g + a), the heavy m2·(g − a); the difference turns the pulley
            Assert.InRange(wrap.TensionA / (m1 * (G + expected)), 0.97, 1.03);
            Assert.InRange(wrap.TensionB / (m2 * (G - expected)), 0.97, 1.03);
        }

        [Fact]
        public void OverAFixedFrictionlessPulleyItSlidesAsTheTextbookMachine()
        {
            double m1 = 1, m2 = 1.5;
            var (s, _, right, pulley, _, _) = Atwood(m1, m2, 1, false, 0);
            double a = Fall(s, right, 0.3), expected = (m2 - m1) * G / (m1 + m2);
            _out.WriteLine($"a {a:F4} m/s² (frictionless: {expected:F4}); the pulley turns at {pulley.AngularVelocity.Length:E2} rad/s");
            Assert.InRange(a / expected, 0.98, 1.02);
        }

        [Theory]
        [InlineData(2.0, false)]   // 2 : 1 is under e^(0.3·π) = 2.566: friction holds it
        [InlineData(3.0, true)]    // 3 : 1 is over: it slips
        public void TheCapstanHoldsUpToEToTheMuTheta(double m2, bool slips)
        {
            const double mu = 0.3, m1 = 1;
            var (s, left, right, _, _, wrap) = Atwood(m1, m2, 1, false, mu);
            double a = Fall(s, right, 0.3), e = Math.Exp(mu * Math.PI);
            double expected = slips ? G * (m2 - e * m1) / (m2 + e * m1) : 0;
            _out.WriteLine($"{m2} : {m1} on μ {mu} over π (e^μθ {e:F3}): a {a:F4} m/s² (capstan: {expected:F4}); pulls {wrap.TensionA:F3} / {wrap.TensionB:F3} N");
            if (slips) Assert.InRange(a / expected, 0.97, 1.03);
            else Assert.InRange(Math.Abs(a), 0, 0.01);
        }

        [Theory]
        [InlineData(1.0)]   // half the moving pulley's weight: it hangs still
        [InlineData(1.5)]
        public void ABlockAndTackleHalvesThePull(double mb)
        {
            // end A fixed to the ceiling; down under a moving pulley (2 kg, the load), up over a fixed one, down to a weight
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            const double r = 0.1, mp = 2;
            var moving = SceneBody.Cylinder("moving", r, 0.02, mp, new Vec3(0, 0, 1), "steel");
            moving.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            s.AddBody(moving);
            var fixedPulley = SceneBody.Cylinder("fixed", r, 0.02, 1, new Vec3(2 * r, 0, 2), "steel");
            fixedPulley.Orientation = moving.Orientation;
            fixedPulley.IsStatic = true;
            s.AddBody(fixedPulley);
            var weight = s.AddBody(SceneBody.Box("weight", new Vec3(Box, Box, Box), mb, new Vec3(3 * r, 0, 1.5), "steel"));
            var rope = new SceneTether(null, new Vec3(-r, 0, 2), weight, new Vec3(0, 0, Box / 2)) { Stiffness = 2e6, Damping = 2e3 };
            var axis = moving.Orientation.InverseRotate(Vec3.UnitY);
            rope.Wraps.Add(new TetherWrap(moving, Vec3.Zero, axis, r, -1, 0));       // under it, clockwise about +y
            rope.Wraps.Add(new TetherWrap(fixedPulley, Vec3.Zero, axis, r, 1, 0));   // over it
            rope.Length = (2 - 1) + Math.PI * r + (2 - 1) + Math.PI * r + (2 - 1.5 - Box / 2);
            s.Tethers.Add(rope);
            double zb = weight.Position.Z, zl = moving.Position.Z;
            for (int i = 0; i < 300; i++) s.Step(1e-3);
            double down = zb - weight.Position.Z, up = moving.Position.Z - zl, a = 2 * down / (0.3 * 0.3);
            // the weight falls twice as far as the load rises: a = g·(m_b − m_p/2) / (m_b + m_p/4)
            double expected = G * (mb - mp / 2) / (mb + mp / 4);
            _out.WriteLine($"weight {mb} kg: it fell {down * 1000:F2} mm, the load rose {up * 1000:F2} mm; a {a:F4} m/s² (block and tackle: {expected:F4})");
            if (expected == 0)
            {
                Assert.InRange(Math.Abs(down), 0, 0.5e-3);
                Assert.InRange(Math.Abs(up), 0, 0.5e-3);
            }
            else
            {
                Assert.InRange(a / expected, 0.97, 1.03);
                Assert.InRange(up / down, 0.48, 0.52);
            }
        }
    }
}
