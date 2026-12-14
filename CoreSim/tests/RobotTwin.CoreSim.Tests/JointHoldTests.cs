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
    /// [eklem-birlikte] One joint under a load beside it, many times what the part weighs: it carries the force and the moment, and the part
    /// stays where the joint holds it.
    /// </summary>
    public class JointHoldTests
    {
        private readonly ITestOutputHelper _out;

        public JointHoldTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(WorldJointKind.Fixed)]
        [InlineData(WorldJointKind.Hinge)]
        [InlineData(WorldJointKind.Slider)]
        public void ALoadOnTheTipDoesNotBendTheJoint(WorldJointKind kind)
        {
            // a 60 g bar held at one end, 50 N across it at the other end (beside a hinge's and a slide's free way)
            const double l = 0.2, f = 50;
            var w = new WorldDocument();
            w.Environment.Gravity = 0;
            w.Sdk.Aero.Drag = false;
            var bar = w.AddBody("box", l, 0.01, 0.012, new WorldPose { X = l / 2, Z = 1 }, "CAM");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = kind, ObjectA = bar.Id, AnchorX = 0, AnchorZ = 1.006, AxisX = kind == WorldJointKind.Slider ? 1 : 0, AxisY = 0, AxisZ = kind == WorldJointKind.Slider ? 0 : 1 });
            w.Loads = new List<TimedLoad> { new TimedLoad { Id = "L1", Target = bar.Id, Kind = TimedLoadKind.Force, Z = -f, Start = 0, Duration = 10, Rise = 0.5, At = new[] { l / 2, 0, 0 } } };
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            var body = p.Scene.Bodies.First(b => b.Tag == bar);
            var at = body.Position;
            for (int i = 0; i < 1000; i++) p.Advance(p.Step, null);
            var j = p.Scene.Joints[0];
            double tilt = Math.Asin(2 * Math.Abs(body.Orientation.Y));
            _out.WriteLine($"{kind}: {(body.Position - at).Length * 1e6:F2} µm, tilted {tilt * 1e6:F2} µrad; the joint gives {j.ReactionForce} N, {j.ReactionTorque} N·m");
            Assert.InRange(tilt, 0, 1e-5);
            Assert.InRange(Math.Abs(body.Position.Z - at.Z), 0, 2e-6);
            Assert.InRange(j.ReactionForce.Z, f * 0.9999, f * 1.0001);
            Assert.InRange(Math.Abs(j.ReactionTorque.Y), f * l * 0.999, f * l * 1.001);
        }
    }
}
