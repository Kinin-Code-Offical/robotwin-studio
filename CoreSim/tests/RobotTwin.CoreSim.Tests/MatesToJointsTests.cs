using System;
using System.Collections.Generic;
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
    /// [montaj-ortami] An assembly's mates as the world's joints: a plate on a pin a hinge about it, a wheel on a motor's
    /// shaft fixed to the shaft (the motor turns it), two gears on their pins coupled by their teeth.
    /// </summary>
    public class MatesToJointsTests
    {
        private readonly ITestOutputHelper _out;

        public MatesToJointsTests(ITestOutputHelper output) => _out = output;

        private static MateFeature Face(WorldObject o, double x, double y, double z, double nx, double ny, double nz) =>
            new MateFeature { Object = o.Id, Kind = MateFeatureKind.Plane, X = x, Y = y, Z = z, DX = nx, DY = ny, DZ = nz };

        private static MateFeature Axis(WorldObject o, Vec3 at, Vec3 d) =>
            new MateFeature { Object = o.Id, Kind = MateFeatureKind.Axis, X = at.X, Y = at.Y, Z = at.Z, DX = d.X, DY = d.Y, DZ = d.Z };

        /// <summary>A plate pinned to a fixed post at (x, 0): its hole's axis on the pin's, its face on the post's top.</summary>
        private static WorldObject Pinned(WorldDocument w, WorldObject post, double x, string name)
        {
            var plate = w.AddBody("box", 0.04, 0.04, 0.005, new WorldPose { X = x, Z = 0.3125 });
            plate.Name = name;
            w.Mates!.Add(new WorldMate { Id = "C" + name, Kind = MateKind.Concentric, A = Axis(post, new Vec3(x, 0, 0), Vec3.UnitZ), B = Axis(plate, Vec3.Zero, Vec3.UnitZ) });
            w.Mates.Add(new WorldMate { Id = "M" + name, Kind = MateKind.Mate, A = Face(post, x, 0, 0.01, 0, 0, 1), B = Face(plate, 0, 0, -0.0025, 0, 0, -1) });
            return plate;
        }

        [Fact]
        public void APlateOnAPinTurnsOnAHingeAboutIt()
        {
            var w = new WorldDocument { IsAssembly = true, Mates = new() };
            var post = w.AddBody("box", 0.2, 0.02, 0.02, new WorldPose { Z = 0.3 });
            post.IsStatic = true;
            Pinned(w, post, 0.05, "kol");
            MateSolver.Solve(w);
            var joint = Assert.Single(MatesToJoints.Convert(w));
            _out.WriteLine($"{joint.Kind} about ({joint.AxisX:F3}, {joint.AxisY:F3}, {joint.AxisZ:F3}) through ({joint.AnchorX:F4}, {joint.AnchorY:F4}, {joint.AnchorZ:F4})");
            Assert.Equal(WorldJointKind.Hinge, joint.Kind);
            Assert.InRange(Math.Abs(joint.AxisZ), 0.9999, 1.0001);
            Assert.Equal(0.05, joint.AnchorX, 6);
            Assert.Equal(0.0, joint.AnchorY, 6);
        }

        [Fact]
        public void AWheelOnAMotorsShaftIsFixedToTheShaft()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument { IsAssembly = true, Mates = new() };
            var motor = w.AddComponent(lib, "motor-tt", new WorldPose());
            motor.IsStatic = true;
            var g = new ApproximateGeometry(w, lib).GeometryOf(motor);
            Assert.NotNull(g.PortName);
            var wheel = w.AddBody("cylinder", 0.065, 0.065, 0.026, new WorldPose { X = 0.1, Y = 0.1, Z = 0.1 });
            // the wheel's hub axis on the motor's shaft
            w.Mates.Add(new WorldMate { Id = "C1", Kind = MateKind.Concentric, A = Axis(motor, g.PortPivot, g.PortAxis), B = Axis(wheel, Vec3.Zero, Vec3.UnitZ) });
            w.Mates.Add(new WorldMate { Id = "M1", Kind = MateKind.Mate, A = Face(motor, g.PortPivot.X, g.PortPivot.Y, g.PortPivot.Z, g.PortAxis.X, g.PortAxis.Y, g.PortAxis.Z), B = Face(wheel, 0, 0, -0.013, 0, 0, -1) });
            Assert.True(MateSolver.Solve(w).Solved);
            var joint = Assert.Single(MatesToJoints.Convert(w));
            _out.WriteLine($"{joint.Kind} {joint.ObjectA} → {joint.ObjectB}:{joint.PortB}");
            Assert.Equal(WorldJointKind.Fixed, joint.Kind);
            Assert.Equal(g.PortName, joint.PortB);
            Assert.Equal(motor.Id, joint.ObjectB);
        }

        [Fact]
        public void TwoGearsOnTheirPinsAreCoupledByTheirTeeth()
        {
            var w = new WorldDocument { IsAssembly = true, Mates = new() };
            var post = w.AddBody("box", 0.2, 0.02, 0.02, new WorldPose { Z = 0.3 });
            post.IsStatic = true;
            var a = Pinned(w, post, -0.03, "küçük");
            var b = Pinned(w, post, 0.03, "büyük");
            w.Mates.Add(new WorldMate { Id = "G1", Kind = MateKind.Gear, A = Axis(a, Vec3.Zero, Vec3.UnitZ), B = Axis(b, Vec3.Zero, Vec3.UnitZ), Value = 12, Value2 = 36 });
            Assert.True(MateSolver.Solve(w).Solved);
            var couplings = new List<WorldCoupling>();
            var notes = new List<string>();
            var joints = MatesToJoints.Convert(w, notes, couplings);
            _out.WriteLine($"{joints.Count} joints ({string.Join(", ", joints.Select(j => $"{j.Id} {j.Kind}"))}); couplings {string.Join(", ", couplings.Select(c => $"{c.JointA}–{c.JointB} {c.SizeA}:{c.SizeB}"))}; {string.Join("; ", notes)}");
            Assert.Equal(2, joints.Count);
            Assert.All(joints, j => Assert.Equal(WorldJointKind.Hinge, j.Kind));
            Assert.Equal(2, joints.Select(j => j.Id).Distinct().Count());
            var c = Assert.Single(couplings);
            Assert.Equal(new[] { c.JointA, c.JointB }.OrderBy(x => x), joints.Select(j => j.Id).OrderBy(x => x));
            Assert.Equal(12, c.SizeA);
            Assert.Equal(36, c.SizeB);
        }
    }
}
