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

        /// <summary>The time from commanding it back to its horn having turned 1° back (s), at a step of <paramref name="dt"/>.</summary>
        private static double Reversal(double backlashDeg, double dt, out ServoMotor servo, out double held)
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
            for (int i = 0; i < (int)Math.Round(0.4 / dt); i++)
            {
                servo.Drive(j, dt);
                s.Step(dt);
                servo.UpdateCurrent(j);
            }

            held = j.Angle;
            // held still at its command (its gear against the flank it last pushed): commanded 10° back, the gear must
            // first cross the play
            servo.CommandAngle = j.Angle - 10 * Math.PI / 180;
            double from = j.Angle, start = s.Time;
            for (int i = 0; i < (int)Math.Round(0.2 / dt); i++)
            {
                servo.Drive(j, dt);
                s.Step(dt);
                servo.UpdateCurrent(j);
                if (from - j.Angle > Math.PI / 180) return s.Time - start;
            }

            return double.NaN;
        }

        /// <summary>
        /// At 0.1 ms the delay is the play over the gear's free speed within 0.2 ms; at the world's 1 ms within two steps (the
        /// gear leaves the flank and meets the other a step after the play says: 6 ms for 4.14). [mentese-surtunme-adim]
        /// Before the hinge's friction was fixed the horn without play drifted back on its own at short steps (1° in 0.5 ms at
        /// 0.1 ms, 3 ms at 1 ms) and the delay was 5.0, 4.5 and 6.3 ms at 1, 0.5 and 0.1 ms.
        /// </summary>
        [Fact]
        public void AServosPlayDelaysItsHornsReversal()
        {
            foreach (var dt in new[] { 1e-4, 1e-3 })
            {
                double tight = Reversal(0, dt, out var servo, out double heldTight), loose = Reversal(4, dt, out _, out double heldLoose);
                // the horn held still: the gear crosses the 4° of play at its free speed before it turns the horn
                double gap = 4 * Math.PI / 180 / servo.MotorNoLoadSpeed;
                _out.WriteLine($"{dt * 1000} ms: held at {heldTight * 180 / Math.PI:F3}° without play, {heldLoose * 180 / Math.PI:F3}° with 4°; commanded back, the horn turned 1° back after {tight * 1000:F1} ms without play, {loose * 1000:F1} ms with ({(loose - tight) * 1000:F1} ms later; the play at the gear's free speed {gap * 1000:F2} ms)");
                if (dt < 5e-4)
                {
                    ValidationRecord.Row("mech.backlash", gap * 1000, (loose - tight) * 1000, "ms", 2, 1);
                    Assert.InRange(loose - tight, gap - 2e-4, gap + 2e-4);
                }
                else Assert.InRange(loose - tight, gap - 2 * dt, gap + 2 * dt);
                Assert.InRange(tight, 1.5e-3, 2.5e-3);   // without play: 1° at its free speed (1.66 ms) and the speed's rise, at any step
                // the feedback is on the horn: no standing error. [servo-surtunme] Both now end just inside the dead band's edge,
                // as far in as the step that crossed it carried them (0.009° apart at 1 ms, 0.001° at 0.1 ms)
                double carried = 1e-4 + 2e-4 * dt / 1e-3;
                Assert.InRange(heldLoose, heldTight - carried, heldTight + carried);
            }
        }
    }
}
