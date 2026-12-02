using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[baglantilar] The heat paths an object has through its joints, as the inspector reads them.</summary>
    public class HeatLinksTests
    {
        [Fact]
        public void TwoFastenedBodiesShareOneHeatPathAndALoneOneHasNone()
        {
            var w = new WorldDocument();
            var a = w.AddBody("box", 0.05, 0.05, 0.01, new WorldPose { Z = 0.005 });
            var b = w.AddBody("box", 0.05, 0.05, 0.01, new WorldPose { Z = 0.015 });
            var lone = w.AddBody("box", 0.05, 0.05, 0.01, new WorldPose { X = 0.3, Z = 0.005 });
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = b.Id, ObjectB = a.Id, AnchorZ = 0.01 });
            var physics = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            physics.Advance(0.01, null);

            var fromA = physics.HeatLinksOf(a.Id);
            var fromB = physics.HeatLinksOf(b.Id);
            var link = Assert.Single(fromA);
            Assert.Equal(b.Id, link.OtherId);
            Assert.True(link.ConductanceWK > 0);
            Assert.Equal(link.ConductanceWK, Assert.Single(fromB).ConductanceWK, 12);
            Assert.Equal(-link.FlowW, fromB.Single().FlowW, 9);   // one path seen from its two ends
            Assert.Empty(physics.HeatLinksOf(lone.Id));
        }
    }
}
