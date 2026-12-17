using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d2-6] Closed-loop mechanisms over a long run: what a step leaves of a joint's error must not pile up. A crank-rocker
    /// four-bar turned sixty times by a motor and a gear train turned for a minute keep their hinges closed and their
    /// ratio, the error of the last ten seconds no larger than of the first.
    /// </summary>
    public class ClosedLoopDriftTests
    {
        private readonly ITestOutputHelper _out;

        public ClosedLoopDriftTests(ITestOutputHelper output) => _out = output;

        private static double Opening(IEnumerable<SceneJoint> joints)
        {
            double now = 0;
            foreach (var j in joints)
            {
                var pa = j.A.ToWorld(j.LocalAnchorA);
                var pb = j.B != null ? j.B.ToWorld(j.LocalAnchorB) : j.LocalAnchorB;
                now = Math.Max(now, (pa - pb).Length);
            }

            return now;
        }

        /// <summary>
        /// A Grashof crank-rocker in a vertical plane: ground 200 mm, crank 50, coupler 200, rocker 150 (s + l = 250 ≤ p + q =
        /// 350, the shortest beside the ground: the crank turns all the way, the rocker swings). Steel bars, the crank turned
        /// at one revolution a second by a velocity drive for a minute.
        /// </summary>
        [Fact]
        public void AFourBarTurnedSixtyTimesKeepsItsHingesClosed()
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            const double ground = 0.2, crank = 0.05, coupler = 0.2, rocker = 0.15;
            var o2 = new Vec3(0, 0, 1);
            var o4 = new Vec3(ground, 0, 1);
            // the crank up from O2; B on the rocker found where the coupler from A meets the rocker's circle about O4
            var a = o2 + new Vec3(0, 0, crank);
            double d = (o4 - a).Length, x = (coupler * coupler - rocker * rocker + d * d) / (2 * d), y = Math.Sqrt(coupler * coupler - x * x);
            var ex = (o4 - a) / d;
            var ey = new Vec3(-ex.Z, 0, ex.X);
            var b = a + ex * x + ey * y;
            SceneBody Bar(string id, Vec3 p, Vec3 q)
            {
                var dir = q - p;
                double len = dir.Length;
                var body = s.AddBody(SceneBody.Box(id, new Vec3(0.01, 0.01, len), 7850 * 1e-4 * len, (p + q) / 2, "steel"));
                // the box's length along the bar: turn Z onto the bar's direction in the XZ plane
                body.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.Atan2(dir.X, dir.Z));
                return body;
            }

            var c = Bar("crank", o2, a);
            var k = Bar("coupler", a, b);
            var r = Bar("rocker", o4, b);
            var joints = new[]
            {
                s.AddJoint(JointKind.Hinge, c, null, o2, Vec3.UnitY, "o2"),
                s.AddJoint(JointKind.Hinge, k, c, a, Vec3.UnitY, "a"),
                s.AddJoint(JointKind.Hinge, k, r, b, Vec3.UnitY, "b"),
                s.AddJoint(JointKind.Hinge, r, null, o4, Vec3.UnitY, "o4")
            };
            var motor = joints[0];
            motor.Drive = JointDrive.Velocity;
            motor.TargetSpeed = 2 * Math.PI;
            motor.MaxTorque = 20;
            double early = 0, late = 0, turned0 = motor.Angle, minRocker = double.MaxValue, maxRocker = double.MinValue;
            for (int i = 0; i < 60000; i++)
            {
                s.Step(1e-3);
                double open = Opening(joints);
                if (i < 10000) early = Math.Max(early, open);
                if (i >= 50000) late = Math.Max(late, open);
                var up = r.Orientation.Rotate(Vec3.UnitZ);   // the rocker's own length, from O4 towards B
                double angle = Math.Atan2(up.X, up.Z);
                minRocker = Math.Min(minRocker, angle);
                maxRocker = Math.Max(maxRocker, angle);
            }

            double end = Opening(joints);

            double turns = (motor.Angle - turned0) / (2 * Math.PI);
            // the rocker's swing for this crank-rocker, from the geometry at the crank's two dead-centre positions
            double Rocker(double l)
            {
                double cos = (ground * ground + rocker * rocker - l * l) / (2 * ground * rocker);
                return Math.Acos(cos);
            }

            double swingTheory = Rocker(coupler + crank) - Rocker(coupler - crank);
            _out.WriteLine($"{s.JointChains} chain; {turns:F2} turns in 60 s: the hinges open at most {early * 1e6:F2} µm in the first 10 s, {late * 1e6:F2} µm in the last, {end * 1e6:F2} µm at the end; " +
                           $"the rocker swings {(maxRocker - minRocker) * 180 / Math.PI:F3}° (the geometry: {swingTheory * 180 / Math.PI:F3}°)");
            ValidationRecord.Cells("rest.fourbar-swing", new ValidationRecord.Cell(swingTheory * 180 / Math.PI, "0.000", "°"),   // [d21-1b]
                new ValidationRecord.Cell((maxRocker - minRocker) * 180 / Math.PI, "0.000", "°"), ValidationRecord.Cell.Of("—"));
            ValidationRecord.Cells("rest.fourbar-hinges", ValidationRecord.Cell.Of("0"),
                ValidationRecord.Text("{0} / {1} / {2} mm", "{0} / {1} / {2} mm", ValidationRecord.Num(early * 1000, "0.00"), ValidationRecord.Num(late * 1000, "0.00"), ValidationRecord.Num(end * 1000, "0.000")),
                ValidationRecord.Cell.Of("—"));
            Assert.InRange(turns, 59.5, 60.5);
            Assert.True(late <= early, "the error does not pile up: the last ten seconds open no more than the first");
            Assert.True(late < 0.2e-3, "a passing spike within each turn stays under 0.2 mm");
            Assert.True(end < 20e-6, "between them the hinges hold to micrometres");
            Assert.InRange((maxRocker - minRocker) * 180 / Math.PI, swingTheory * 180 / Math.PI - 0.02, swingTheory * 180 / Math.PI + 0.02);
        }

        /// <summary>
        /// Ten steel gears, 20 and 40 teeth alternately (Mechanics' coupling rows), the first driven at 20 rad/s for a minute
        /// against a viscous load on the last: the last turns at the train's ratio, its angle off the ratio's by what the
        /// meshes give under the load and no more after a minute than after the start.
        /// </summary>
        [Fact]
        public void AGearTrainTurnedForAMinuteKeepsItsRatio()
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            var shafts = new List<SceneJoint>();
            double product = 1;
            for (int i = 0; i < 10; i++)
            {
                double radius = i % 2 == 0 ? 0.01 : 0.02;
                var p = new Vec3(0.032 * i, 0, 0.5);
                var gear = scene.AddBody(SceneBody.Cylinder($"g{i}", radius, 0.004, 7850 * Math.PI * radius * radius * 0.008, p, "steel"));
                var shaft = scene.AddJoint(JointKind.Hinge, gear, null, p, Vec3.UnitZ, $"s{i}");
                shafts.Add(shaft);
                if (i > 0)
                {
                    double ratio = -(i % 2 == 1 ? 0.5 : 2.0);
                    scene.AddCoupling(shafts[i - 1], shaft, ratio, $"m{i}").Efficiency = 0.98;
                    product *= ratio;
                }
            }

            var motor = shafts[0];
            motor.Drive = JointDrive.Velocity;
            motor.TargetSpeed = 20;
            motor.MaxTorque = 50;
            var last = shafts[^1];
            double theta0 = motor.Angle, thetaN = last.Angle, early = 0, late = 0;
            for (int i = 0; i < 60000; i++)
            {
                last.MotorTorque = -0.05 * last.Speed / 10;
                scene.Step(1e-3);
                double slip = Math.Abs(product * (motor.Angle - theta0) - (last.Angle - thetaN));
                if (i < 10000) early = Math.Max(early, slip);
                if (i >= 50000) late = Math.Max(late, slip);
            }

            double turned = Math.Abs(last.Angle - thetaN);
            _out.WriteLine($"the last gear turned {turned / (2 * Math.PI):F1} revolutions in 60 s; its angle off the ratio's at most {early * 1e3:F4} mrad in the first 10 s, {late * 1e3:F4} mrad in the last");
            ValidationRecord.Cells("rest.gears-minute", ValidationRecord.Cell.Of("0"),   // [d21-1b]
                ValidationRecord.Text("{0} / {1} mrad", "{0} / {1} mrad", ValidationRecord.Num(early * 1e3, "0.0"), ValidationRecord.Num(late * 1e3, "0.0")), ValidationRecord.Cell.Of("—"));
            Assert.True(turned > 100, "it turned");
            Assert.True(late <= early + 1e-9, "the slip does not pile up: the start's jolt is the most it is off");
            Assert.True(late < 1e-5, "within ten microradians over the last ten seconds: a rigid mesh gives nothing under the load");
        }
    }
}
