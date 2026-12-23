using System;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[gizmo] Turning an assembly about any axis: places, orientations, and the joints' anchors and axes with them; moving one.</summary>
    public class RotateAssemblyTests
    {
        private static WorldObject Box(WorldDocument w, string name, double x, double y, double z)
        {
            var o = new WorldObject { Id = w.NextId("O"), Name = name, Kind = WorldObjectKind.Body, Shape = "box", SizeX = 0.02, SizeY = 0.02, SizeZ = 0.02, Pose = new WorldPose { X = x, Y = y, Z = z } };
            w.Objects.Add(o);
            return o;
        }

        [Fact]
        public void AQuarterTurnAboutXCarriesThePartsAndTheirHinge()
        {
            var w = new WorldDocument();
            var arm = Box(w, "Kol", 0, 0, 0.1);
            var tip = Box(w, "Uç", 0, 0.05, 0.1);
            w.Joints.Add(new WorldJoint { ObjectA = tip.Id, ObjectB = arm.Id, Kind = WorldJointKind.Hinge, AnchorX = 0, AnchorY = 0.04, AnchorZ = 0.1, AxisX = 0, AxisY = 0, AxisZ = 1 });
            w.RotateAssembly(arm, Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2), arm.Pose.Position);

            Assert.Equal(0, tip.Pose.Y, 9);       // (0, 0.05) above the pivot turns to straight up
            Assert.Equal(0.15, tip.Pose.Z, 9);
            Assert.Equal(90, tip.Pose.Roll, 6);
            Assert.Equal(90, arm.Pose.Roll, 6);
            var j = w.Joints.Single();
            Assert.Equal(0.14, j.AnchorZ, 9);     // the hinge went with the part
            Assert.Equal(-1, j.AxisY, 9);         // its axis z turned to −y
            Assert.Equal(0, j.AxisZ, 9);
        }

        [Fact]
        public void TheYawOverloadStillTurnsAboutTheVerticalAndTurnsTheAxesToo()
        {
            var w = new WorldDocument();
            var a = Box(w, "A", 0.1, 0, 0);
            var b = Box(w, "B", 0.2, 0, 0);
            w.Joints.Add(new WorldJoint { ObjectA = b.Id, ObjectB = a.Id, Kind = WorldJointKind.Hinge, AnchorX = 0.15, AxisX = 1, AxisY = 0, AxisZ = 0 });
            w.RotateAssembly(a, 90);
            Assert.Equal(0.1, b.Pose.X, 9);
            Assert.Equal(0.1, b.Pose.Y, 9);
            Assert.Equal(90, b.Pose.Yaw, 6);
            var j = w.Joints.Single();
            Assert.Equal(0.05, j.AnchorY, 9);
            Assert.Equal(1, j.AxisY, 9);
        }

        [Fact]
        public void MovingAnAssemblyLeavesAJointWithoutAnAnchorOfItsOwnWithoutOne()
        {
            // (0, 0, 0) means the joint sits at its child's place: moved by the offset it became an anchor left behind there,
            // and a car's ball caster turned about a point 60 mm behind it, the chassis sank onto the caster's post
            var w = new WorldDocument();
            var a = Box(w, "A", 0.1, 0, 0);
            var b = Box(w, "B", 0.2, 0, 0);
            var c = Box(w, "C", 0.3, 0, 0);
            w.Joints.Add(new WorldJoint { ObjectA = b.Id, ObjectB = a.Id });
            w.Joints.Add(new WorldJoint { ObjectA = c.Id, ObjectB = a.Id, Kind = WorldJointKind.Hinge, AnchorX = 0.25, AxisZ = 1 });
            w.MoveAssembly(a, -2, 0.5, 0.01);
            Assert.Equal(-1.8, b.Pose.X, 9);
            Assert.Equal(0, w.Joints[0].AnchorX);
            Assert.Equal(0, w.Joints[0].AnchorY);
            Assert.Equal(0, w.Joints[0].AnchorZ);
            Assert.Equal(-1.75, w.Joints[1].AnchorX, 9);   // an anchor of its own goes with the parts
            Assert.Equal(0.5, w.Joints[1].AnchorY, 9);
        }

        private static double Apart(Quat a, Quat b)
        {
            var d = a.Conjugate * b;
            return 2 * Math.Atan2(Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z), Math.Abs(d.W)) * 180 / Math.PI;
        }

        private static WorldPose PoseOf(Quat q)
        {
            const double deg = 180 / Math.PI;
            var (roll, pitch, yaw) = q.ToEuler();
            return new WorldPose { Roll = roll * deg, Pitch = pitch * deg, Yaw = yaw * deg };
        }

        /// <summary>
        /// [b42-dik-aci] With the pitch at ±90° the roll and the yaw turn about the same axis: only what they come to together
        /// is there to read. Read apart, from the round-off of two zeros, every direction of the 20 000 was wrong, by up to 180°.
        /// </summary>
        [Fact]
        public void AnUprightPartsAnglesGiveItsDirectionBack()
        {
            var rng = new Random(42);
            double worst = 0;
            for (int i = 0; i < 40000; i++)
            {
                double pitch = (i & 1) == 0 ? 90 : -90;
                if (i >= 20000) pitch *= 1 - Math.Pow(10, -4 - 13 * rng.NextDouble());   // nearer and nearer to it
                var q = (Quat.FromAxisAngle(Vec3.UnitZ, 2 * Math.PI * rng.NextDouble())
                         * new WorldPose { Roll = 360 * rng.NextDouble() - 180, Pitch = pitch, Yaw = 360 * rng.NextDouble() - 180 }.Orientation).Normalized();
                worst = Math.Max(worst, Apart(q, PoseOf(q).Orientation));
            }

            Assert.InRange(worst, 0, 2e-5);
        }

        [Fact]
        public void EveryDirectionComesBackFromItsAngles()
        {
            var rng = new Random(7);
            for (int i = 0; i < 50000; i++)
            {
                var q = new Quat(rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5, rng.NextDouble() - 0.5).Normalized();
                Assert.InRange(Apart(q, PoseOf(q).Orientation), 0, 1e-5);
            }
        }

        public static TheoryData<string> Examples()
        {
            var all = new TheoryData<string>();
            foreach (var m in typeof(WorldExamples).GetMethods().Where(m => m.IsStatic && m.ReturnType == typeof(WorldDocument) && m.GetParameters() is { Length: > 0 } p && p[0].ParameterType == typeof(PartLibrary) && p.Skip(1).All(q => q.HasDefaultValue)))
                all.Add(m.Name);
            return all;
        }

        /// <summary>[b42-dik-aci] Whatever stands in the ready worlds, turned on the spot fifteen degrees at a time, stays put together: a rocket's fins and an aircraft's tail boom turned away on their own.</summary>
        [Theory]
        [MemberData(nameof(Examples))]
        public void ATurnedMachineStaysPutTogether(string example)
        {
            var make = typeof(WorldExamples).GetMethod(example)!;
            WorldDocument Make() => (WorldDocument)make.Invoke(null, make.GetParameters().Select((p, i) => i == 0 ? PartLibrary.Default : p.DefaultValue).ToArray())!;
            var before = Make();
            foreach (var root in before.Objects.Where(o => before.MountedOn(o.Id).Any() && !before.Joints.Any(j => j.ObjectA == o.Id)))
            {
                var after = Make();
                var turned = after.Find(root.Id)!;
                for (int step = 1; step <= 24; step++)
                {
                    after.RotateAssembly(turned, 15);
                    foreach (var part in before.MountedOn(root.Id))
                    {
                        var now = after.Find(part.Id)!;
                        double off = Apart(root.Pose.Orientation.Conjugate * part.Pose.Orientation, turned.Pose.Orientation.Conjugate * now.Pose.Orientation);
                        Assert.True(off < 1e-3, $"{part.Name} is {off:0.###}° off {root.Name} after {15 * step}°");
                        double moved = (root.Pose.Orientation.Conjugate.Rotate(part.Pose.Position - root.Pose.Position) - turned.Pose.Orientation.Conjugate.Rotate(now.Pose.Position - turned.Pose.Position)).Length;
                        Assert.True(moved < 1e-7, $"{part.Name} is {moved * 1000:0.###} mm off {root.Name} after {15 * step}°");
                    }
                }
            }
        }
    }
}
