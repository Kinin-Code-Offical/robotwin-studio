using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d20-15] A wheel turning fast. A spinning wheel on an axle held at one end does not fall: it turns round the pivot at
    /// Ω = m·g·r / (I·ω), the gyroscope's precession (its spin stepped as a gyrostat's, Mechanics/PhysicsScene.Rotors.cs).
    /// A wheel spun on the spot against the floor (a burnout) turns the motor's work into the tread's slip heat.
    /// </summary>
    public class FastWheelTests
    {
        private readonly ITestOutputHelper _out;

        public FastWheelTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(5e-4)]
        [InlineData(1e-4)]
        public void ASpinningWheelOnAPivotedAxlePrecessesInsteadOfFalling(double substep)
        {
            const double R = 0.05, Thick = 0.01, M = 0.5, Arm = 0.2, Spin = 2000;   // fast enough that it dips by 2·τ·I/L² ≈ 1.5° (at 400 rad/s 37°: the slow precession formula no longer holds)
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, MaxSubstep = substep };
            var at = new Vec3(0, 0, 1);
            var axle = s.AddBody(SceneBody.Box("axle", new Vec3(Arm, 0.006, 0.006), 0.02, at + new Vec3(Arm / 2, 0, 0)));
            var wheel = s.AddBody(SceneBody.Cylinder("wheel", R, Thick, M, at + new Vec3(Arm, 0, 0)));
            wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.PI / 2);   // its axis along the axle (x)
            axle.DragArea = Vec3.Zero;
            wheel.DragArea = Vec3.Zero;
            s.AddJoint(JointKind.Ball, axle, null, at, Vec3.UnitZ, "pivot");
            s.AddJoint(JointKind.Hinge, axle, wheel, at + new Vec3(Arm, 0, 0), Vec3.UnitX, "hub");
            wheel.AngularVelocity = new Vec3(Spin, 0, 0);

            double ia = 0.5 * M * R * R, torque = (M * Arm + 0.02 * Arm / 2) * 9.81, rate = torque / (ia * Spin);
            double turned = 0, lowest = 0;
            var last = new Vec3(1, 0, 0);
            for (int i = 0; i < 1000; i++)
            {
                s.Step(1e-3);
                var dir = wheel.Position - at;
                var flat = new Vec3(dir.X, dir.Y, 0).Normalized();
                turned += Math.Atan2(last.Cross(flat).Z, last.Dot(flat));
                last = flat;
                lowest = Math.Min(lowest, dir.Z);
            }

            _out.WriteLine($"{substep * 1e3} ms: turned {turned:F3} rad round the pivot in 1 s (m·g·r/(I·ω) {rate:F3} rad/s); dipped {-lowest * 1000:F1} mm");
            ValidationRecord.Gather("mech.wheel-precession", substep, 2, (Turned: Math.Abs(turned), Rate: rate, Dip: -lowest), r =>   // [d21-1b] 0.1, then 0.5 ms (by substep)
                ValidationRecord.Cells("mech.wheel-precession",
                    ValidationRecord.Text("{0} rad/s; ~5 mm (2·τ·I/L²)", "{0} rad/s; ~5 mm (2·τ·I/L²)", ValidationRecord.Num(rate, "0.000")),
                    ValidationRecord.Text("{0} / {1} rad/s; {2} / {3} mm", "{0} / {1} rad/s; {2} / {3} mm", ValidationRecord.Num(r[0].Turned, "0.000"), ValidationRecord.Num(r[1].Turned, "0.000"),
                        ValidationRecord.Num(r[0].Dip * 1000, "0.0"), ValidationRecord.Num(r[1].Dip * 1000, "0.0")),
                    ValidationRecord.Text("{0} / {1} rad/s", "{0} / {1} rad/s", ValidationRecord.Num(r[0].Turned - rate, "+0.000"), ValidationRecord.Num(r[1].Turned - rate, "+0.000")),
                    ValidationRecord.Text("{0} / {1}", "{0} / {1}", ValidationRecord.Pct((r[0].Turned / rate - 1) * 100, "+0.0"), ValidationRecord.Pct((r[1].Turned / rate - 1) * 100, "+0.0"))));
            Assert.InRange(Math.Abs(turned), 0.95 * rate, 1.05 * rate);
            Assert.True(lowest > -0.01, "it does not fall: it dips a little and turns");
        }

        [Fact]
        public void AWheelSpunAgainstTheFloorTurnsTheMotorsWorkIntoSlipHeat()
        {
            const double R = 0.04, W = 0.03, Torque = 1.5;
            var s = new PhysicsScene { AirDensity = 0, ContactHeatShare = (_, _) => 1 };
            // its hub on a 2 kg carriage that only slides up and down: the tread bears on the floor by their weight
            var carriage = s.AddBody(SceneBody.Box("carriage", new Vec3(0.02, 0.01, 0.02), 2, new Vec3(0, -0.03, R)));
            carriage.DragArea = Vec3.Zero;
            s.AddJoint(JointKind.Slider, carriage, null, new Vec3(0, -0.03, R), Vec3.UnitZ, "rail");
            var wheel = s.AddBody(SceneBody.Cylinder("tyre", R, W, 0.2, new Vec3(0, 0, R), "rubber"));
            wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);   // its axis along y, its tread on the floor
            wheel.DragArea = Vec3.Zero;
            var hub = s.AddJoint(JointKind.Hinge, carriage, wheel, new Vec3(0, 0, R), Vec3.UnitY, "hub");
            for (int i = 0; i < 200; i++) s.Step(1e-3);   // settled on the floor
            hub.MotorTorque = Torque;
            double heat0 = s.ContactHeatTotal, work = 0, ke0 = Kinetic(wheel) + Kinetic(carriage), pe0 = (wheel.Mass * wheel.Position.Z + carriage.Mass * carriage.Position.Z) * 9.81;
            for (int i = 0; i < 200; i++)
            {
                double w0 = wheel.AngularVelocity.Y - carriage.AngularVelocity.Y;
                s.Step(1e-3);
                work += Torque * 0.5 * (w0 + wheel.AngularVelocity.Y - carriage.AngularVelocity.Y) * 1e-3;
            }

            double gained = Kinetic(wheel) + Kinetic(carriage) - ke0 + (wheel.Mass * wheel.Position.Z + carriage.Mass * carriage.Position.Z) * 9.81 - pe0;
            double heat = s.ContactHeatTotal - heat0;
            _out.WriteLine($"burnout 0.2 s: the motor gave {work:F3} J, the wheel spins at {wheel.AngularVelocity.Length:F0} rad/s holding {gained:F3} J more; the tread's slip heat {heat:F3} J");
            Assert.True(wheel.AngularVelocity.Length * R > 1, "it spins on the spot, its tread sliding");
            ValidationRecord.Cells("mech.wheel-burnout", new ValidationRecord.Cell(work - gained, "0.000", "J"), new ValidationRecord.Cell(heat, "0.000", "J"),   // [d21-1b]
                new ValidationRecord.Cell(heat - (work - gained), "+0.000", "J"), new ValidationRecord.Cell((heat / (work - gained) - 1) * 100, "+0", "", percentFirst: true));
            Assert.InRange(heat, 0.97 * (work - gained), 1.03 * (work - gained));
        }

        private static double Kinetic(RigidBody b)
        {
            var wl = (b.Orientation * b.PrincipalAxes).InverseRotate(b.AngularVelocity);
            return 0.5 * b.Mass * b.Velocity.LengthSquared + 0.5 * (b.Inertia.X * wl.X * wl.X + b.Inertia.Y * wl.Y * wl.Y + b.Inertia.Z * wl.Z * wl.Z);
        }
    }
}
