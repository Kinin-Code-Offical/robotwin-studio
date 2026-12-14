using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hizli-mekanizma] Linkages of light bars with no flywheel, spun up and let go: their speed rises and falls many times over in a
    /// turn, and with nothing to lose energy to they keep what they were given.
    /// </summary>
    public class FreeMechanismTests
    {
        private readonly ITestOutputHelper _out;

        public FreeMechanismTests(ITestOutputHelper output) => _out = output;

        private static WorldObject Bar(WorldDocument w, string name, Vec3 a, Vec3 b, double z)
        {
            var mid = (a + b) / 2;
            double l = (b - a).Length, yaw = Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / Math.PI;
            var o = w.AddBody("box", l, 0.01, 0.005, new WorldPose { X = mid.X, Y = mid.Y, Z = z, Yaw = yaw }, "ALÜMİNYUM");
            o.Name = name;
            return o;
        }

        private static void Pin(WorldDocument w, WorldObject a, WorldObject? b, Vec3 at) =>
            w.Joints.Add(new WorldJoint { Id = "P" + w.Joints.Count, Kind = WorldJointKind.Hinge, ObjectA = a.Id, ObjectB = b?.Id, AnchorX = at.X, AnchorY = at.Y, AnchorZ = 1, AxisZ = 1 });

        /// <summary>A slider crank (rocker 0) or a four bar, its crank along +y and its rocker on the same side of the ground, or crossed, on the other.</summary>
        private static (WorldPhysics P, SceneBody Crank) Make(double ground, double crank, double coupler, double rocker, bool crossed = false)
        {
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Sdk.Aero.Drag = false;
            Vec3 o = new Vec3(0, 0, 1), a = new Vec3(0, crank, 1), b, c = new Vec3(ground, 0, 1);
            if (rocker == 0) b = new Vec3(Math.Sqrt(coupler * coupler - crank * crank), 0, 1);
            else
            {
                double d = (c - a).Length, x = (d * d + coupler * coupler - rocker * rocker) / (2 * d), y = Math.Sqrt(coupler * coupler - x * x);
                var u = (c - a) / d;
                b = a + u * x + new Vec3(-u.Y, u.X, 0) * (crossed ? -y : y);
            }

            var k = Bar(w, "crank", o, a, 1);
            var r = Bar(w, "coupler", a, b, 1);
            Pin(w, k, null, o);
            Pin(w, r, k, a);
            if (rocker == 0)
            {
                var s = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = b.X, Z = 1 }, "ALÜMİNYUM");
                Pin(w, s, r, b);
                w.Joints.Add(new WorldJoint { Id = "S", Kind = WorldJointKind.Slider, ObjectA = s.Id, AnchorX = b.X, AnchorZ = 1, AxisX = 1, AxisZ = 0 });
            }
            else
            {
                var q = Bar(w, "rocker", c, b, 1);
                Pin(w, q, r, b);
                Pin(w, q, null, c);
            }

            foreach (var j in w.Joints) j.Friction = 0;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.Scene.AirDensity = 0;
            foreach (var x in p.Scene.Bodies)
            {
                x.LinearDrag = x.AngularDrag = 0;
                x.CollisionLayer = 0;
                x.Collides = false;
            }

            return (p, p.Scene.Bodies.First(x => x.Tag == k));
        }

        private static double Motion(WorldPhysics p) => p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.KineticEnergy);

        /// <summary>
        /// A four bar, a parallelogram, also crossed (its links turning against each other, each faster than the other by turns), one that is
        /// nearly one (half a millimetre off its change point on either side) and slider cranks with a rod as short as their crank, at the
        /// world's own step. <paramref name="lost"/> is the share of the energy it may lose on the way; it may gain as much, or a thousandth.
        /// </summary>
        [Theory]
        [InlineData(0.2, 0.05, 0.18, 0.09, 100, 0.001)]
        [InlineData(0.2, 0.05, 0.18, 0.07, 100, 0.001)]
        [InlineData(0.2, 0.05, 0.18, 0.07, 30, 0.001)]
        [InlineData(0.2, 0.05, 0.18, 0.0705, 100, 0.001)]
        [InlineData(0.2, 0.05, 0.18, 0.0695, 100, 0.005)]
        [InlineData(0.2, 0.05, 0.2, 0.05, 50, 0.001)]
        [InlineData(0.2, 0.05, 0.2, 0.05, 100, 0.001)]
        [InlineData(0.2, 0.05, 0.2, 0.05, 400, 0.002)]
        [InlineData(0.2, 0.05, 0.2, 0.05, 30, 0.001, true)]
        [InlineData(0.2, 0.05, 0.2, 0.05, 100, 0.001, true)]
        [InlineData(0.2, 0.05, 0.2, 0.05, 400, 0.002, true)]
        [InlineData(0.12, 0.05, 0.12, 0.05, 200, 0.001, true)]
        [InlineData(0.3, 0.04, 0.3, 0.04, 550, 0.005, true)]
        [InlineData(0.3, 0.04, 0.3, 0.04, 550, 0.005)]
        [InlineData(0, 0.05, 0.06, 0, 100, 0.001)]
        [InlineData(0, 0.05, 0.0501, 0, 100, 0.002)]
        [InlineData(0, 0.05, 0.15, 0, 300, 0.001)]
        public void ItKeepsItsEnergyOnceLetGo(double ground, double crank, double coupler, double rocker, double speed, double lost, bool crossed = false)
        {
            var (p, body) = Make(ground, crank, coupler, rocker, crossed);
            double inertia = p.Scene.Bodies.Where(b => !b.IsStatic).Sum(b => b.Mass) * crank * crank;
            for (int i = 0; i < 3000 && Math.Abs(body.AngularVelocity.Z) < speed; i++)
            {
                body.AddTorque(new Vec3(0, 0, inertia * speed / 0.1));
                p.Advance(p.Step, null);
            }

            double given = Motion(p), most = given, least = given, fast = 0;
            for (int i = 0; i < 1500; i++)
            {
                p.Advance(p.Step, null);
                double e = Motion(p);
                Assert.True(double.IsFinite(e) && e < 10 * given, $"{i} ms: {e / given:E1} of the energy it was given");
                most = Math.Max(most, e);
                least = Math.Min(least, e);
                fast = Math.Max(fast, Math.Abs(body.AngularVelocity.Z));
            }

            _out.WriteLine($"{ground * 1000}/{crank * 1000}/{coupler * 1000}/{rocker * 1000} mm{(crossed ? " crossed" : "")} at {speed} rad/s: {100 * (most / given - 1):F3} % / {100 * (least / given - 1):F3} %, ends {100 * (Motion(p) / given - 1):F3} %, fastest {fast:F0} rad/s");
            Assert.InRange(most / given - 1, 0, Math.Max(1e-3, lost));
            Assert.InRange(1 - least / given, 0, lost);
        }

        /// <summary>Only a closed linkage steps finer: a shaft turning in two bearings on a frame of two blocks screwed together, just as fast, does not.</summary>
        [Fact]
        public void AShaftInItsBearingsStepsAsBefore()
        {
            var (four, crank) = Make(0.2, 0.05, 0.18, 0.09);
            crank.AngularVelocity = new Vec3(0, 0, 100);
            four.Advance(four.Step, null);
            Assert.InRange(crank.TurnLimit, 1e-4, 2.5e-4);

            var w = new WorldDocument();
            var a = w.AddBody("box", 0.02, 0.05, 0.05, new WorldPose { X = -0.05, Z = 0 }, "ÇELİK");
            var b = w.AddBody("box", 0.02, 0.05, 0.05, new WorldPose { X = 0.05, Z = 0 }, "ÇELİK");
            var plate = w.AddBody("box", 0.12, 0.05, 0.01, new WorldPose { Z = 0.05 }, "ÇELİK");
            var shaft = w.AddBody("box", 0.08, 0.01, 0.01, new WorldPose { Z = 0.02 }, "ÇELİK");
            foreach (var block in new[] { a, b }) w.Joints.Add(new WorldJoint { Id = "W" + w.Joints.Count, Kind = WorldJointKind.Fixed, ObjectA = plate.Id, ObjectB = block.Id, AnchorX = block.Pose.X, AnchorZ = 0.05 });
            foreach (var block in new[] { a, b }) w.Joints.Add(new WorldJoint { Id = "B" + w.Joints.Count, Kind = WorldJointKind.Hinge, ObjectA = shaft.Id, ObjectB = block.Id, AnchorX = block.Pose.X * 0.8, AnchorZ = 0.025, AxisX = 1, AxisZ = 0 });
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var turning = p.Scene.Bodies.First(x => x.Tag == shaft);
            turning.AngularVelocity = new Vec3(300, 0, 0);
            for (int i = 0; i < 5; i++) p.Advance(p.Step, null);
            _out.WriteLine($"the shaft at {turning.AngularVelocity.X:F0} rad/s, welds {p.Scene.Joints.Count(j => j.Weld)}, limit {turning.TurnLimit}");
            Assert.True(double.IsPositiveInfinity(turning.TurnLimit));
        }

        /// <summary>A linkage held still close to its change point carries its load there: what is let go in passing is not let go at rest.</summary>
        [Fact]
        public void ALinkageStandingNearItsLineHolds()
        {
            // a parallelogram two degrees past its line, its crank held by a brake, pushed along its links
            var (p, body) = Make(0.2, 0.05, 0.2, 0.05);
            while (Math.Atan2(2 * body.Orientation.W * body.Orientation.Z, 1 - 2 * body.Orientation.Z * body.Orientation.Z) > 2 * Math.PI / 180)
            {
                body.AddTorque(new Vec3(0, 0, -2e-4));
                p.Advance(p.Step, null);
            }

            foreach (var b in p.Scene.Bodies) (b.Velocity, b.AngularVelocity) = (Vec3.Zero, Vec3.Zero);
            var coupler = p.Scene.Bodies.First(b => (b.Tag as WorldObject)?.Name == "coupler");
            var pin = p.Scene.Joints[0];
            (pin.Lower, pin.Upper, pin.HardLimit) = (pin.Angle, pin.Angle, true);
            var at = coupler.Position;
            for (int i = 0; i < 1000; i++)
            {
                coupler.AddForce(new Vec3(5, 0, 0));
                p.Advance(p.Step, null);
            }

            _out.WriteLine($"moved {(coupler.Position - at).Length * 1e6:F1} µm");
            Assert.InRange((coupler.Position - at).Length, 0, 5e-4);   // 140 N along the crank, taken by its stop
        }
    }
}
