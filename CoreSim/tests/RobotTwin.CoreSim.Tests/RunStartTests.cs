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
    /// [kablo-baslangic] What a run looks like the moment Run is pressed: a part placed into the floor (an Arduino at its
    /// board's underside, its solder pins in the floor) starts on the floor instead of being thrown up by it, a group of
    /// parts joined to each other is lifted whole, a part held by a static one stays; and the cables start settled, so
    /// the jumpers lying still go to sleep at once instead of swinging for seconds.
    /// </summary>
    public class RunStartTests
    {
        private readonly ITestOutputHelper _out;

        public RunStartTests(ITestOutputHelper output) => _out = output;

        private static double Lowest(SceneBody b) => b.EffectiveShape!.Vertices.Min(v => (b.Position + b.Orientation.Rotate(v)).Z);

        [Fact]
        public void APartPlacedIntoTheFloorStartsOnIt()
        {
            var w = new WorldDocument();
            var sunk = w.AddBody("box", 0.05, 0.05, 0.02, new WorldPose { X = 0, Z = -0.003 }, "PLA");
            var lower = w.AddBody("box", 0.05, 0.05, 0.02, new WorldPose { X = 0.3, Z = -0.004 }, "PLA");
            var upper = w.AddBody("box", 0.05, 0.05, 0.02, new WorldPose { X = 0.3, Z = 0.02 }, "PLA");
            w.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Hinge, ObjectA = lower.Id, ObjectB = upper.Id, AnchorX = 0.325, AnchorY = 0.025, AnchorZ = 0.018, AxisX = 1, AxisZ = 0 });
            var stand = w.AddBody("box", 0.05, 0.05, 0.2, new WorldPose { X = 0.6 }, "AHŞAP");
            stand.IsStatic = true;
            var held = w.AddBody("box", 0.05, 0.05, 0.02, new WorldPose { X = 0.66, Z = -0.002 }, "PLA");
            w.Joints.Add(new WorldJoint { Id = "J2", Kind = WorldJointKind.Hinge, ObjectA = stand.Id, ObjectB = held.Id, AnchorX = 0.655, AnchorY = 0.025, AnchorZ = 0.1, AxisX = 1, AxisZ = 0 });
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            SceneBody Of(WorldObject o) => r.Physics!.Scene.Bodies.First(b => ReferenceEquals(b.Tag, o));
            double gap = Lowest(Of(upper)) - Lowest(Of(lower));
            _out.WriteLine($"at the start: the sunk part's underside at {Lowest(Of(sunk)) * 1000:F3} mm, the hinged pair's {Lowest(Of(lower)) * 1000:F3} mm (its upper part {gap * 1000:F3} mm above), the held part's {Lowest(Of(held)) * 1000:F3} mm");
            Assert.InRange(Lowest(Of(sunk)), -1e-9, 1e-9);
            Assert.InRange(Lowest(Of(lower)), -1e-9, 1e-9);
            Assert.InRange(gap, 0.024 - 1e-9, 0.024 + 1e-9);   // lifted whole: the joint keeps its shape
            Assert.InRange(Lowest(Of(held)), -0.002 - 1e-9, -0.002 + 1e-9);   // held by the stand, it is the stand's to say
        }

        [Fact]
        public void TheServoArmsCablesStartSettled()
        {
            var w = WorldCatalog.Build("servo-arm", PartLibrary.Default)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false, CableRopes = true }, new ApproximateGeometry(w, PartLibrary.Default));
            var ropes = r.Physics!.Ropes.ToList();
            Assert.Equal(6, ropes.Count);
            // the jumpers lying along the base, off the arm (the servos unpowered, it settles down on them): asleep as soon
            // as a rope can be, after 0.2 s still (0.24 to 0.29 s here)
            r.Step(0.3);
            int asleep = ropes.Count(x => x.Asleep);
            double cost = r.Physics.CableSeconds;
            r.Step(0.25);
            _out.WriteLine($"{asleep} of {ropes.Count} jumpers asleep 0.3 s after Run (before: none until 1.7 s); the next 0.25 s of them took {(r.Physics.CableSeconds - cost) * 1000:F1} ms");
            Assert.True(asleep >= 3, "the jumpers off the arm start at rest");
        }
    }
}
