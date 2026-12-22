using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[dayama-rotor] A joint's end stop does not give, whatever pushes against it and however light what turns is.</summary>
    public class JointStopTests
    {
        private readonly ITestOutputHelper _out;

        public JointStopTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneJoint Joint) Wheel(double inertia, JointKind kind = JointKind.Hinge)
        {
            var s = new PhysicsScene { Gravity = Vec3.Zero, GroundEnabled = false, AirDensity = 0 };
            var wheel = SceneBody.Cylinder("wheel", Math.Sqrt(2 * inertia / 0.1), 0.01, 0.1, new Vec3(0, 0, 0.5));
            wheel.LinearDrag = wheel.AngularDrag = 0;
            s.AddBody(wheel);
            var j = s.AddJoint(kind, wheel, null, wheel.Position, Vec3.UnitZ, "j");
            (j.Lower, j.Upper) = (-1, 1);
            return (s, j);
        }

        /// <summary>A steady torque on a wheel at its stop: as a spring on the wheel's own inertia, 2 N·m went 0.88 rad past it on 1e-6 kg·m².</summary>
        [Theory]
        [InlineData(1e-6, 2, 1)]
        [InlineData(1e-6, 2, -1)]
        [InlineData(1e-4, 2, 1)]
        [InlineData(1e-2, 2, 1)]
        [InlineData(1e-6, 0.01, 1)]
        public void AStopHoldsUnderASteadyTorque(double inertia, double torque, int way)
        {
            var (s, j) = Wheel(inertia);
            double most = 0;
            for (int i = 0; i < 400; i++)
            {
                j.MotorTorque = way * torque;
                s.Step(1e-3);
                most = Math.Max(most, way * j.Angle - 1);
            }

            _out.WriteLine($"{torque} N·m on {inertia:E0} kg·m²: at most {most:E1} rad past the stop, at {j.Angle:F6} rad and {j.Speed:E1} rad/s, the stop's {j.ReactionTorque.Z:F6} N·m");
            Assert.InRange(most, -1e-3, 1e-9);
            Assert.InRange(Math.Abs(j.Speed), 0, 1e-9);
            Assert.Equal(-way * torque, j.ReactionTorque.Z, 6);
        }

        /// <summary>A slider's stop under a force, likewise.</summary>
        [Fact]
        public void ASlidersStopHoldsUnderASteadyForce()
        {
            var (s, j) = Wheel(1e-5, JointKind.Slider);
            for (int i = 0; i < 400; i++)
            {
                j.MotorForce = 500;
                s.Step(1e-3);
            }

            _out.WriteLine($"at {j.Position:F6} m, {j.Speed:E1} m/s, the stop's {j.ReactionForce.Z:F3} N");
            Assert.InRange(j.Position - 1, -1e-3, 1e-9);
            Assert.InRange(Math.Abs(j.Speed), 0, 1e-9);
            Assert.Equal(-500, j.ReactionForce.Z, 3);
        }

        /// <summary>
        /// A gear motor's rotor, hundreds of times its wheel's inertia at the shaft, running into the stop: it stands there at once, with the
        /// wheel. Solved one after the other, the stop saw the wheel alone and the rotor went on knocking at it at 5 rad/s.
        /// </summary>
        [Theory]
        [InlineData(4.8e-7, 2.47e-4, 0.32)]
        [InlineData(1.1e-6, 3.32e-4, 0.51)]
        [InlineData(1e-3, 1e-4, 0.03)]
        public void AMotorsRotorStopsWithItsWheel(double wheel, double rotor, double torque)
        {
            const double dt = 1e-3;
            var (s, j) = Wheel(wheel);
            j.Drive = JointDrive.Velocity;
            j.DriveInertia = rotor;
            int met = -1;
            double most = 0, after = 0, ran = 0;
            for (int i = 0; i < 1500; i++)
            {
                j.TargetSpeed = j.DriveRun + torque / rotor * dt;   // what the winding gives its rotor over the step
                double was = j.Speed;
                s.Step(dt);
                most = Math.Max(most, j.Angle - 1);
                if (met < 0 && was > 0 && j.Speed < 0.5 * was) (met, ran) = (i, was);
                if (met >= 0 && i > met) after = Math.Max(after, Math.Max(Math.Abs(j.Speed), Math.Abs(j.DriveRun)));
            }

            _out.WriteLine($"rotor {rotor:E2} on {wheel:E1} kg·m²: met the stop at {ran:F1} rad/s; {most:E1} rad past it at most, {after:E1} rad/s after; the drive gives {j.DriveTorque:F5} N·m of {torque}");
            Assert.True(met >= 0, "it never met its stop");
            Assert.InRange(most, -1e-3, 1e-9);
            Assert.InRange(after, 0, 1e-6);
            Assert.Equal(torque, j.DriveTorque, 5);
        }
    }
}
