using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dayama-rotor] [doner-top] End stops and fast rotors in machines made at random, judged by statics and by what must be kept: a cylinder
    /// at the end of its stroke in a loop of pins, two free parts whose joint runs into its stop, four unbalanced rotors on a free craft.
    /// </summary>
    public class RandomStopTests
    {
        private readonly ITestOutputHelper _out;

        public RandomStopTests(ITestOutputHelper output) => _out = output;

        private static Vec3 Way(Random r)
        {
            while (true)
            {
                var v = new Vec3(r.NextDouble() * 2 - 1, r.NextDouble() * 2 - 1, r.NextDouble() * 2 - 1);
                if (v.Length > 0.2 && v.Length < 1) return v.Normalized();
            }
        }

        private static PhysicsScene Space(bool gravity = false)
        {
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            if (!gravity) s.Gravity = Vec3.Zero;
            return s;
        }

        private static void Bare(PhysicsScene s)
        {
            foreach (var b in s.Bodies) (b.Collides, b.LinearDrag, b.AngularDrag, b.LinearDamping, b.AngularDamping) = (false, 0, 0, 0, 0);
        }

        /// <summary>
        /// A cylinder lifts a boom and stands at the end of its stroke with its pressure on: barrel on a pin, rod in the barrel, the rod's eye on the
        /// boom, the boom on its own pin. The stop bears the push less what the boom's weight takes, and nothing leaves its place: 59 kN on a
        /// 60 kg boom had pressed the rod 5.3 mm past its stroke.
        /// </summary>
        [Theory]
        [InlineData(0.05, 0.02, 0.05, 0.1)]
        [InlineData(0.15, 0.05, 0.2, 0.2)]
        [InlineData(12, 8, 60, 1)]
        public void ACylinderStandsAtTheEndOfItsStroke(double barrel, double rod, double boom, double size)
        {
            foreach (double times in new[] { 10.0, 100, 1000 })   // its push over the boom's weight
            {
                var s = Space(true);
                double g = s.Gravity.Length, push = times * boom * g;
                Vec3 pin = new Vec3(0, 0, 1), foot = pin + new Vec3(0.2, 0, -0.5) * size, eye = pin + new Vec3(0.5, 0, 0) * size, along = (eye - foot).Normalized();
                double length = (eye - foot).Length;
                var b = s.AddBody(SceneBody.Box("boom", new Vec3(size, 0.08 * size, 0.08 * size), boom, pin + new Vec3(size / 2, 0, 0)));
                var c = s.AddBody(SceneBody.Sphere("barrel", 0.12 * size, barrel, foot + along * (0.3 * length)));
                var d = s.AddBody(SceneBody.Sphere("rod", 0.08 * size, rod, foot + along * (0.75 * length)));
                Bare(s);
                s.AddJoint(JointKind.Hinge, b, null, pin, Vec3.UnitY, "pin");
                s.AddJoint(JointKind.Hinge, c, null, foot, Vec3.UnitY, "foot");
                var stroke = s.AddJoint(JointKind.Slider, c, d, foot + along * (0.5 * length), along, "stroke");
                s.AddJoint(JointKind.Hinge, d, b, eye, Vec3.UnitY, "eye");
                (stroke.Lower, stroke.Upper) = (-0.3 * size, 0);
                double most = 0, moved = 0, bears = 0;
                var home = b.Position;
                for (int k = 0; k < 1000; k++)
                {
                    stroke.MotorForce = Math.Max(5 * boom * g, push * Math.Min(1, k / 500.0));
                    s.Step(1e-3);
                    most = Math.Max(most, Math.Abs(stroke.Position));
                    moved = Math.Max(moved, (b.Position - home).Length);
                    if (k >= 800) bears -= stroke.ReactionForce.Dot(along) / 200;
                }

                // the moments about the two pins: the boom's weight and the rod's own over the eye, and the barrel's and the rod's over the foot
                Vec3 arm = eye - pin;
                double lift = arm.X * along.Z - arm.Z * along.X;   // the eye's lever for a push along the cylinder
                double across = along.X * g * (barrel * 0.3 + rod * 0.75);   // what the cylinder's own weight presses the eye with, across itself
                double leverAcross = arm.X * along.X + arm.Z * along.Z;
                double takes = (boom * g * size / 2 + across * leverAcross) / lift + rod * g * along.Z;
                _out.WriteLine($"{push:F0} N: the rod {most * 1e6:F1} µm past its stroke, the boom moved {moved * 1e6:F1} µm; the stop bears {bears:F2} N of {push - takes:F2}");
                Assert.InRange(most, 0, 5e-5 * size);
                Assert.InRange(moved, 0, 2e-4 * size);
                Assert.InRange(bears / (push - takes), 0.998, 1.002);
            }
        }

        /// <summary>
        /// Two parts free in space, at random, whose hinge or slide runs into its stop: they hold their momentum, gain no energy and stay on their
        /// pin; one hinge in two had gone a thousandth of a radian past its stop or more, one 0.14 rad.
        /// </summary>
        [Fact]
        public void FreePairsMeetTheirStops()
        {
            double momentum = 0, angular = 0, won = 0, past = 0, open = 0;
            for (int seed = 0; seed < 60; seed++)
            {
                var r = new Random(seed * 991 + 1);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                double L(double a, double b) => Math.Exp(U(Math.Log(a), Math.Log(b)));
                var s = Space();
                var a = s.AddBody(SceneBody.Box("a", new Vec3(U(0.02, 0.1), U(0.02, 0.1), U(0.02, 0.1)), L(0.01, 2), new Vec3(0, 0, 1)));
                var b = s.AddBody(SceneBody.Box("b", new Vec3(U(0.02, 0.1), U(0.02, 0.1), U(0.02, 0.1)), L(0.01, 2), new Vec3(0, 0, 1) + Way(r) * U(0.02, 0.1)));
                Bare(s);
                bool slide = seed % 3 == 0, own = !slide && seed % 2 == 0;
                var axis = Way(r);
                var j = s.AddJoint(slide ? JointKind.Slider : JointKind.Hinge, a, b, (a.Position + b.Position) * 0.5, axis, "j");
                double stop = slide ? 0.01 : 0.3, go = slide ? U(0.1, 3) : U(1, 60);
                (j.Lower, j.Upper) = (-stop, stop);
                if (own) (j.Drive, j.DriveInertia, j.DriveRun) = (JointDrive.Velocity, L(1e-6, 1e-3), go);   // a motor's rotor behind it, left alone
                b.AngularVelocity = slide ? Vec3.Zero : axis * go;
                b.Velocity = slide ? axis * go : b.AngularVelocity.Cross(b.Position - j.WorldAnchor);
                var (p0, l0) = s.BodiesMomentum();
                double Energy() => s.KineticEnergy() + 0.5 * j.DriveInertia * j.DriveRun * j.DriveRun;
                double e0 = Energy(), size = a.Mass * b.Mass / (a.Mass + b.Mass) * go * (slide ? 1 : 0.05);
                for (int i = 0; i < 1500; i++)
                {
                    if (own) j.TargetSpeed = j.DriveRun;
                    s.Step(1e-3);
                    past = Math.Max(past, (Math.Abs(j.Angle) - stop) / (slide ? 0.05 : 1));
                    won = Math.Max(won, Energy() / e0 - 1);
                    if (!slide) open = Math.Max(open, (a.ToWorld(j.LocalAnchorA) - b.ToWorld(j.LocalAnchorB)).Length);
                }

                var (p1, l1) = s.BodiesMomentum();
                momentum = Math.Max(momentum, (p1 - p0).Length / size);
                angular = Math.Max(angular, (l1 - l0).Length / (size * 0.05 + l0.Length));
            }

            _out.WriteLine($"60 pairs: momentum {momentum:E1}, angular momentum {angular:E1}, energy won {won:E1}, at most {past:E1} rad past the stop (a slide's metres over 0.05), the pin open by {open * 1e6:F0} µm");
            Assert.InRange(momentum, 0, 1e-10);
            Assert.InRange(angular, 0, 1e-6);
            Assert.InRange(won, -1, 1e-3);
            Assert.InRange(past, -1, 5e-3);
            Assert.InRange(open, 0, 2e-4);
        }

        /// <summary>Four rotors, each up to 0.3 mm off its shaft, at up to 2500 rad/s on a craft free in space that is given a turn.</summary>
        [Fact]
        public void UnbalancedRotorsStayInTheirBearingsOnAFreeCraft()
        {
            double open = 0, most = 0, least = 0, angular = 0;
            for (int seed = 0; seed < 12; seed++)
            {
                var r = new Random(seed * 37 + 9);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                double spin = U(300, 2500), off = seed % 3 == 0 ? 0 : U(1e-5, 3e-4), turn = U(0, 6);
                var s = Space();
                var c = new Vec3(0, 0, 1);
                var frame = s.AddBody(SceneBody.Box("frame", new Vec3(0.2, 0.2, 0.02), U(0.05, 0.6), c));
                var hinges = new List<SceneJoint>();
                for (int k = 0; k < 4; k++)
                {
                    var hub = c + new Vec3(k < 2 ? 0.1 : -0.1, k % 2 == 0 ? 0.1 : -0.1, 0.02);
                    double at = U(0, 6.28);
                    var rotor = s.AddBody(SceneBody.Cylinder("r" + k, 0.03, 0.004, 0.004, hub + new Vec3(Math.Cos(at), Math.Sin(at), 0) * off));
                    hinges.Add(s.AddJoint(JointKind.Hinge, frame, rotor, hub, Vec3.UnitZ, "h" + k));
                    rotor.AngularVelocity = Vec3.UnitZ * ((k is 0 or 3 ? 1 : -1) * spin * U(0.95, 1.05));
                    rotor.Velocity = rotor.AngularVelocity.Cross(rotor.Position - hub);
                }

                Bare(s);
                var way = Way(r) * turn;
                foreach (var b in s.Bodies) (b.AngularVelocity, b.Velocity) = (b.AngularVelocity + way, b.Velocity + way.Cross(b.Position - c));
                var l0 = s.BodiesMomentum().Angular;
                double e0 = s.KineticEnergy(), size = s.Bodies.Sum(b => b.Inertia.Z * b.AngularVelocity.Length);
                for (int i = 0; i < 500; i++)
                {
                    s.Step(1e-3);
                    foreach (var h in hinges) open = Math.Max(open, (h.A.ToWorld(h.LocalAnchorA) - h.B!.ToWorld(h.LocalAnchorB)).Length);
                    double e = s.KineticEnergy() / e0 - 1;
                    (least, most) = (Math.Min(least, e), Math.Max(most, e));
                    angular = Math.Max(angular, (s.BodiesMomentum().Angular - l0).Length / size);
                }
            }

            _out.WriteLine($"12 crafts: bearings open by {open * 1e6:F2} µm at most, energy {least:E1} to {most:E1}, angular momentum {angular:E1}");
            Assert.InRange(open, 0, 2e-6);
            Assert.InRange(most, 0, 1e-4);
            Assert.InRange(least, -1e-4, 0);
            Assert.InRange(angular, 0, 1e-3);
        }
    }
}
