using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [tutulu-eksen] A motor's rotor behind a shaft that cannot turn: all it gains in a step goes into the shaft, and it stands. Left to gain, the
    /// circuit took the motor for one running free, and it drew a fifth of its stall current.
    /// </summary>
    public class JammedShaftTests
    {
        private readonly ITestOutputHelper _out;

        public JammedShaftTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData("between two fixed parts")]
        [InlineData("held by a second hinge")]
        [InlineData("held by a second hinge, on the ground")]
        public void ARotorBehindAJammedShaftStands(string how)
        {
            const double inertia = 3e-4, torque = 0.35, dt = 1e-3;
            var s = new PhysicsScene { AirDensity = 0, Gravity = Vec3.Zero };
            var a = s.AddBody(SceneBody.Box("motor", new Vec3(0.04, 0.02, 0.02), 0.03, Vec3.Zero, "steel"));
            var b = s.AddBody(SceneBody.Box("wheel", new Vec3(0.02, 0.05, 0.05), 0.02, new Vec3(0.04, 0, 0), "steel"));
            bool fixedParts = how == "between two fixed parts";
            if (fixedParts)
            {
                // each on a part of its own that stands
                foreach (var (part, x) in new[] { (a, -0.05), (b, 0.09) })
                {
                    var stand = s.AddBody(SceneBody.StaticBox("stand" + x, new Vec3(0.02, 0.02, 0.02), new Vec3(x, 0, 0), Quat.Identity, "steel"));
                    s.AddJoint(JointKind.Fixed, stand, part, new Vec3(x, 0, 0), Vec3.UnitX, "on" + x);
                }
            }
            else if (how.EndsWith("ground", StringComparison.Ordinal)) a.IsStatic = true;
            s.NoCollide.Add((a, b));
            var shaft = s.AddJoint(JointKind.Hinge, a, b, new Vec3(0.03, 0, 0), Vec3.UnitX, "shaft");
            if (!fixedParts) s.AddJoint(JointKind.Hinge, a, b, new Vec3(0.03, 0.02, 0), Vec3.UnitY, "jam");
            shaft.Drive = JointDrive.Velocity;
            shaft.DriveInertia = inertia;
            double most = 0;
            for (int i = 0; i < 200; i++)
            {
                shaft.TargetSpeed = shaft.DriveRun + torque * dt / inertia;
                s.Step(dt);
                most = Math.Max(most, Math.Abs(shaft.DriveRun));
            }

            _out.WriteLine($"{how}: the rotor at most {most:e2} rad/s, {shaft.DriveTorque:0.0000} N·m into the shaft of {torque} N·m");
            Assert.InRange(most, 0, 0.02);   // (free it would run at 233 rad/s)
            Assert.InRange(shaft.DriveTorque, 0.99 * torque, 1.01 * torque);
        }
    }
}
