using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [servo-surtunme] A hobby servo's own friction is partly there at rest and partly grows with speed, and its amplifier
    /// never drives so weakly outside its dead band that its gears stand: unloaded it ends inside the dead band, the motor off.
    /// </summary>
    public class ServoRestTests
    {
        private readonly ITestOutputHelper _out;

        public ServoRestTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneJoint Joint, ServoMotor Servo) Rig(string model)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero };
            var mount = s.AddBody(SceneBody.Box("base", new Vec3(0.05, 0.05, 0.05), 1.0, new Vec3(0, 0, 0.5)));
            mount.IsStatic = true;
            var horn = s.AddBody(SceneBody.Box("horn", new Vec3(0.03, 0.005, 0.003), 0.002, new Vec3(0.04, 0, 0.5)));
            var j = s.AddJoint(JointKind.Hinge, mount, horn, new Vec3(0.025, 0, 0.5), Vec3.UnitZ, "servo");
            var servo = ServoMotor.ForModel(model);
            servo.SupplyVoltage = servo.RatedVoltage;
            return (s, j, servo);
        }

        private static void Run(PhysicsScene s, SceneJoint j, ServoMotor servo, double seconds)
        {
            for (int i = 0; i < (int)Math.Round(seconds / 1e-3); i++)
            {
                servo.Drive(j);
                s.Step(1e-3);
                servo.UpdateCurrent(j);
            }
        }

        [Theory]
        [InlineData("SG90")]
        [InlineData("MG90S")]
        [InlineData("MG996R")]
        public void AnUnloadedServoEndsInsideItsDeadBandWithItsMotorOff(string model)
        {
            var (s, j, servo) = Rig(model);
            double worst = 0, most = 0;
            foreach (double to in new[] { 35.0, 0.0, -20.0, -17.0, 0.0 })   // out and back to the middle, and a step of only three degrees
            {
                servo.CommandAngle = to * Math.PI / 180;
                Run(s, j, servo, 0.8);
                double off = Math.Abs(j.Angle - servo.CommandAngle);
                worst = Math.Max(worst, off);
                most = Math.Max(most, servo.SupplyCurrent);
                _out.WriteLine($"{model} to {to,5:F0}°: stands {off * 180 / Math.PI:F2}° off, {servo.SupplyCurrent * 1000:F0} mA, joint {j.Speed:E1} rad/s");
            }

            Assert.True(worst <= servo.DeadBand + 1e-4, $"it ends inside its dead band ({worst * 180 / Math.PI:F2}° of {servo.DeadBand * 180 / Math.PI:F1}°)");
            Assert.True(most <= servo.IdleCurrent * 1.001, $"at rest it draws its idle current ({most * 1000:F0} mA)");
        }

        [Theory]
        [InlineData("SG90")]
        [InlineData("MG90S")]
        public void ItsSpeedIsStillTheDatasheets(string model)
        {
            var (s, j, servo) = Rig(model);
            servo.CommandAngle = 120 * Math.PI / 180;
            double t10 = -1, t70 = -1;
            for (int i = 0; i < 500; i++)
            {
                servo.Drive(j);
                s.Step(1e-3);
                servo.UpdateCurrent(j);
                if (t10 < 0 && j.Angle >= 10 * Math.PI / 180) t10 = s.Time;
                if (t70 < 0 && j.Angle >= 70 * Math.PI / 180) t70 = s.Time;
            }

            double sixty = Math.PI / 3 / servo.NoLoadSpeed;
            _out.WriteLine($"{model}: 10° to 70° in {t70 - t10:F4} s (datasheet {sixty:F3} s for 60°); friction at rest {servo.FrictionTorque * 1000:F1} mN·m, with speed {servo.ViscousFriction * 1000:F2} mN·m·s/rad, least drive {servo.LeastDuty:P0}");
            Assert.InRange(t70 - t10, 0.97 * sixty, 1.03 * sixty);
        }
    }
}
