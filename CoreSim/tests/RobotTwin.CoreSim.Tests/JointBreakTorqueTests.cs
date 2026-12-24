using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[break] Unity's Break Torque: a bracket holding a cantilever lets go when the bending moment passes it.</summary>
    public class JointBreakTorqueTests
    {
        /// <summary>A 0.5 kg, 200 mm arm fixed to the ground at one end, 0.3 m up: about 0.49 N·m at the bracket. Its far end's height after a second.</summary>
        private static double Cantilever(double breakTorque)
        {
            var w = new WorldDocument();
            var arm = new WorldObject { Id = w.NextId("O"), Name = "Kol", Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.2, SizeY = 0.02, SizeZ = 0.02, MassKg = 0.5, Pose = new WorldPose { X = 0.1, Z = 0.3 } };
            w.Objects.Add(arm);
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = arm.Id, ObjectB = null, AnchorX = 0, AnchorY = 0, AnchorZ = 0.31, BreakTorque = breakTorque });
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            return p.PoseOf(arm.Id)!.Value.Position.Z;
        }

        [Fact]
        public void ABracketHoldsBelowItsTorqueAndLetsGoAbove()
        {
            Assert.InRange(Cantilever(5), 0.29, 0.31);   // 0.49 N·m < 5: it holds
            Assert.True(Cantilever(0.2) < 0.1, "0.49 N·m > 0.2 N·m: it breaks and the arm falls");
            Assert.InRange(Cantilever(0), 0.29, 0.31);   // 0: never by torque
        }

        /// <summary>
        /// [kopma-torku] An arm fixed to a post with no point given, as the app's own joints are: the torque is taken where the two meet,
        /// the middle of the 20 mm of it the post takes, not about the arm's own middle, where its weight bends nothing.
        /// </summary>
        [Theory]
        [InlineData(0.9, true)]
        [InlineData(1.1, false)]
        public void TheTorqueIsTakenWhereThePartsMeet(double share, bool parts)
        {
            var w = new WorldDocument();
            var post = new WorldObject { Id = w.NextId("O"), Name = "Post", Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.04, SizeY = 0.04, SizeZ = 0.04, IsStatic = true, Pose = new WorldPose { Z = 0.28 } };
            w.Objects.Add(post);
            var arm = new WorldObject { Id = w.NextId("O"), Name = "Arm", Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.2, SizeY = 0.02, SizeZ = 0.02, MassKg = 0.5, Pose = new WorldPose { X = 0.1, Z = 0.29 } };
            w.Objects.Add(arm);
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = arm.Id, ObjectB = post.Id, BreakTorque = share * 0.5 * 9.80665 * 0.09 });
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
            Assert.Equal(parts, p.PoseOf(arm.Id)!.Value.Position.Z < 0.28);
        }

        /// <summary>[yuk-eklem] A joint gone by any edit takes the loads given to it along; those on objects and on other joints stay.</summary>
        [Fact]
        public void AJointsLoadsGoWithIt()
        {
            var w = new WorldDocument();
            foreach (var id in new[] { "J1", "J2" }) w.Joints.Add(new WorldJoint { Id = id, Kind = WorldJointKind.Hinge, ObjectA = "O1" });
            w.Loads = new System.Collections.Generic.List<TimedLoad> { new TimedLoad { Target = "j1", Kind = TimedLoadKind.JointForce }, new TimedLoad { Target = "J2", Kind = TimedLoadKind.JointForce }, new TimedLoad { Target = "J1", Kind = TimedLoadKind.Force } };
            w.Joints.RemoveAt(0);
            w.PruneCouplings();
            Assert.Equal(2, w.Loads!.Count);
            Assert.DoesNotContain(w.Loads, l => l.OfJoint && l.Target == "j1");
            w.Loads.RemoveAt(1);
            w.Joints.Clear();
            w.PruneCouplings();
            Assert.Null(w.Loads);
        }
    }
}
