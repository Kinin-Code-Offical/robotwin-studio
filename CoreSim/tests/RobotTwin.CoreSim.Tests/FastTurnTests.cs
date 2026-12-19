using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cok-tur] A joint that turns more than half a turn between two readings of its angle keeps count of its turns: the
    /// gears tied to it stay on their ratio.
    /// </summary>
    public class FastTurnTests
    {
        private readonly ITestOutputHelper _out;

        public FastTurnTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(58_000, 5e-4)]    // 0.97 of half a turn a substep: it always held
        [InlineData(62_000, 5e-4)]    // 1.03: it lost a turn at each reading
        [InlineData(120_000, 5e-4)]   // two thirds of a whole turn a substep
        [InlineData(31_000, 1e-3)]
        public void AGearedShaftKeepsItsRatioPastHalfATurnASubstep(double rpm, double substep)
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0, MaxSubstep = substep };
            var block = s.AddBody(SceneBody.Box("block", new Vec3(0.05, 0.05, 0.05), 1, new Vec3(0, 0, 0)));
            block.IsStatic = true;
            SceneBody Wheel(string id, double y)
            {
                var b = s.AddBody(SceneBody.Sphere(id, 0.004, 0.002, new Vec3(0.05, y, 0)));
                b.Collides = false;
                b.LinearDamping = b.AngularDamping = 0;
                return b;
            }

            var rotor = Wheel("rotor", -0.02);
            var gear = Wheel("gear", 0.02);
            var drive = s.AddJoint(JointKind.Hinge, block, rotor, rotor.Position, Vec3.UnitX, "drive");
            var driven = s.AddJoint(JointKind.Hinge, block, gear, gear.Position, Vec3.UnitX, "driven");
            s.AddCoupling(drive, driven, -1.0 / 3);
            drive.Drive = JointDrive.Velocity;
            drive.MaxTorque = 0.05;
            double w = rpm * 2 * Math.PI / 60, worst = 0, turned = 0;
            for (int i = 0; i < 600; i++)
            {
                drive.TargetSpeed = w * Math.Min(1, (i + 1) / 200.0);   // up to speed in 0.2 s
                double before = drive.Angle;
                s.Step(1e-3);
                turned += drive.TargetSpeed * 1e-3;
                if (i < 250) continue;
                worst = Math.Max(worst, Math.Abs(driven.Speed + drive.Speed / 3) / (w / 3));
                Assert.InRange((drive.Angle - before) / (w * 1e-3), 0.99, 1.01);
            }

            _out.WriteLine($"{rpm} rpm at {substep * 1e3} ms ({w * substep / Math.PI:F2} of half a turn a substep): drive {drive.Speed * 60 / (2 * Math.PI):F0} rpm, " +
                $"driven {driven.Speed * 60 / (2 * Math.PI):F0}, off the ratio {worst:E1}; angle {drive.Angle:F1} rad of {turned:F1}");
            Assert.InRange(drive.Speed / w, 0.999, 1.001);
            Assert.True(worst < 1e-6, $"the gear keeps its ratio ({worst:E1})");
            Assert.InRange(drive.Angle / turned, 0.99, 1.01);
        }

        /// <summary>
        /// [tur-saati] The angle as it is read after a step has the last substep's turns too, and a train beside a body that needs a
        /// finer substep (its own island at the coarse rate) keeps count as alone: the gears' angles stay on their ratio at the
        /// end of every step, not only their speeds.
        /// </summary>
        [Theory]
        [InlineData(62_000, 5e-4, false)]   // more than half a turn a substep: the reading after the step lacked a turn
        [InlineData(6_000, 5e-4, true)]     // a tenth of half a turn: beside a finer island the tie slipped a whole turn
        [InlineData(30_000, 5e-4, true)]
        [InlineData(100_000, 5e-4, true)]   // 1.7 of half a turn a substep, several rates
        public void TheGearsAnglesStayOnTheirRatioAfterEveryStep(double rpm, double substep, bool besideAFinerBody)
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0, MaxSubstep = substep, MultiRate = besideAFinerBody };
            if (besideAFinerBody)
            {
                var fine = SceneBody.Sphere("fine", 0.01, 0.01, new Vec3(5, 5, 5));
                fine.SubstepLimit = substep / 16;
                fine.Velocity = new Vec3(0.1, 0, 0);
                s.AddBody(fine);
            }

            SceneBody Wheel(string id, double radius, double mass, double x)
            {
                var b = s.AddBody(SceneBody.Cylinder(id, radius, 0.02, mass, new Vec3(x, 0, 0.5)));
                b.LinearDrag = b.AngularDrag = 0;
                return b;
            }

            var rotor = Wheel("rotor", 0.006, 0.01, -0.3);
            var shaft = Wheel("shaft", 0.01, 0.05, -0.1);
            var axle = Wheel("axle", 0.03, 0.3, 0.1);
            var drive = s.AddJoint(JointKind.Hinge, rotor, null, rotor.Position, Vec3.UnitZ, "drive");
            var mid = s.AddJoint(JointKind.Hinge, shaft, null, shaft.Position, Vec3.UnitZ, "mid");
            var end = s.AddJoint(JointKind.Hinge, axle, null, axle.Position, Vec3.UnitZ, "end");
            var first = s.AddCoupling(drive, mid, -1.0 / 6);
            var second = s.AddCoupling(mid, end, -1.0 / 2.5);
            drive.Drive = JointDrive.Velocity;
            drive.MaxTorque = 5;
            double w = rpm * 2 * Math.PI / 60, off = 0;
            const double dt = 0.01;
            for (int i = 0; i < 60; i++)
            {
                drive.TargetSpeed = w * Math.Min(1, (i + 1) * dt / 0.3);   // up to speed in 0.3 s
                s.Step(dt);
                foreach (var c in new[] { first, second }) off = Math.Max(off, Math.Abs(c.Ratio * c.A.Angle - c.B.Angle - c.Offset));
            }

            _out.WriteLine($"{rpm} rpm at {substep * 1e3} ms ({w * substep / Math.PI:F2} of half a turn a substep){(besideAFinerBody ? $", beside a body stepped {s.MultiRateFactor}× finer" : string.Empty)}: " +
                $"rotor {drive.Speed * 60 / (2 * Math.PI):F0} rpm, the ties off by {off:E1} rad at the worst step's end");
            if (besideAFinerBody) Assert.True(s.MultiRateFactor > 1, "the islands step at several rates");
            Assert.InRange(drive.Speed / w, 0.999, 1.001);
            Assert.True(off < 1e-6, $"the gears' angles stay on their ratio ({off:E1} rad)");
        }
    }
}
