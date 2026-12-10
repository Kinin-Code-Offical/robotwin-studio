using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [collide] Parts within two joints of each other pass through each other unless their joint is set to collide them:
    /// a flap hinged at the edge of its frame, swung round, goes through the frame by default and stops at it when set.
    /// </summary>
    public class CollideConnectedTests
    {
        private readonly ITestOutputHelper _out;

        public CollideConnectedTests(ITestOutputHelper output) => _out = output;

        /// <summary>How far round (°, unwrapped) a 15 cm flap hinged 5 mm off a 20 cm frame's edge turns, swung at 10 rad/s.</summary>
        private double Swing(bool collide)
        {
            var w = new WorldDocument();
            var frame = w.AddBody("box", 0.2, 0.02, 0.2, new WorldPose { Z = 0.0 }, "steel");
            frame.IsStatic = true;
            var flap = w.AddBody("box", 0.15, 0.005, 0.1, new WorldPose { X = 0.105 + 0.075, Z = 0.05 }, "aluminium");
            flap.MassKg = 0.2;
            w.Joints.Add(new WorldJoint
            {
                Id = w.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = flap.Id, ObjectB = frame.Id,
                AnchorX = 0.105, AnchorY = 0, AnchorZ = 0.1, AxisX = 0, AxisY = 0, AxisZ = 1, CollideConnected = collide
            });
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.First(b => !b.IsStatic);
            body.AngularVelocity = new Vec3(0, 0, 10);
            body.Velocity = new Vec3(0, 10 * 0.075, 0);
            double turned = 0, most = 0, last = 0;
            for (int i = 0; i < 1000; i++)
            {
                p.Advance(1e-3, null);
                var tip = body.Position - new Vec3(0.105, 0, body.Position.Z);
                double a = Math.Atan2(tip.Y, tip.X), d = a - last;
                if (d > Math.PI) d -= 2 * Math.PI;
                if (d < -Math.PI) d += 2 * Math.PI;
                turned += d;
                last = a;
                most = Math.Max(most, turned);
            }

            return most * 180 / Math.PI;
        }

        [Fact]
        public void AFlapSwungIntoItsFrameStopsThereOnlyWhenItsHingeCollidesItsParts()
        {
            double through = Swing(false), stopped = Swing(true);
            _out.WriteLine($"by default it turned {through:F0}°; set to collide, {stopped:F0}° (the frame at 180°)");
            Assert.True(through > 200, "by default the hinged parts pass through each other");
            // [kutu-kirpma] the frame's corner stops it: the hinge is 5 mm off the frame's face and the frame 20 mm thick, so its
            // corner stands 11.2 mm from the hinge's axis at atan2(10, −5) = 116.6°, and the flap (2.5 mm half thick) meets it
            // at 116.6° − asin(2.5 / 11.2) = 103.7°. It swung on to 150–180° while the corner, crossing the flap's face with
            // no corner of either inside the other, made no contact.
            Assert.InRange(stopped, 100, 112);
        }
    }
}
