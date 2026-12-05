using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [eklem-boslugu] A servo's gear play: held still and commanded back the other way, its motor first runs the gear across
    /// the play (at its free speed) and only then turns the horn, so the horn moves later by the play over the gear's
    /// speed; inside the play the horn turns on its bearing alone. Its feedback being on the horn, the play adds no
    /// standing error.
    /// </summary>
    public class BacklashTests
    {
        private readonly ITestOutputHelper _out;

        public BacklashTests(ITestOutputHelper output) => _out = output;

        /// <summary>The time from commanding it back to its horn having turned 1° back (s), at the world's 1 ms step.</summary>
        private static double Reversal(double backlashDeg, out ServoMotor servo, out double held)
        {
            var s = new PhysicsScene { GroundEnabled = false, AirDensity = 0, Gravity = Vec3.Zero };
            var mount = s.AddBody(SceneBody.Box("base", new Vec3(0.05, 0.05, 0.05), 1.0, new Vec3(0, 0, 0.5)));
            mount.IsStatic = true;
            var horn = s.AddBody(SceneBody.Box("horn", new Vec3(0.03, 0.005, 0.003), 0.002, new Vec3(0.04, 0, 0.5)));
            var j = s.AddJoint(JointKind.Hinge, mount, horn, new Vec3(0.025, 0, 0.5), Vec3.UnitZ, "servo");
            servo = ServoMotor.ForModel("SG90");
            servo.SupplyVoltage = servo.RatedVoltage;
            servo.Backlash = backlashDeg * Math.PI / 180;
            servo.CommandAngle = 10 * Math.PI / 180;
            for (int i = 0; i < 400; i++)
            {
                servo.Drive(j);
                s.Step(1e-3);
                servo.UpdateCurrent(j);
            }

            held = j.Angle;
            // held still at its command (its gear against the flank it last pushed): commanded 10° back, the gear must
            // first cross the play
            servo.CommandAngle = j.Angle - 10 * Math.PI / 180;
            double from = j.Angle, start = s.Time;
            for (int i = 0; i < 200; i++)
            {
                servo.Drive(j);
                s.Step(1e-3);
                servo.UpdateCurrent(j);
                if (from - j.Angle > Math.PI / 180) return s.Time - start;
            }

            return double.NaN;
        }

        [Fact]
        public void AServosPlayDelaysItsHornsReversal()
        {
            double tight = Reversal(0, out var servo, out double heldTight), loose = Reversal(4, out _, out double heldLoose);
            // the horn held still: the gear crosses the 4° of play at its free speed before it turns the horn
            double gap = 4 * Math.PI / 180 / servo.MotorNoLoadSpeed;
            _out.WriteLine($"held at {heldTight * 180 / Math.PI:F3}° without play, {heldLoose * 180 / Math.PI:F3}° with 4°; commanded back, the horn turned 1° back after {tight * 1000:F1} ms without play, {loose * 1000:F1} ms with ({(loose - tight) * 1000:F1} ms later; the play at the gear's free speed {gap * 1000:F2} ms)");
            ValidationRecord.Row("mech.backlash", gap * 1000, (loose - tight) * 1000, "ms", 2, 1);
            Assert.InRange(loose - tight, gap - 1e-3, gap + 1e-3);   // within the world's 1 ms step
            Assert.InRange(heldLoose, heldTight - 1e-4, heldTight + 1e-4);   // the feedback is on the horn: no standing error
        }
    }
}
