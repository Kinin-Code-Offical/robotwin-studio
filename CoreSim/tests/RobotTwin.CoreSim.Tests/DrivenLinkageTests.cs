using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hizli-mekanizma] [mafsal-surucu] Steel linkages whose speed rises several times over within one step, and ones a strong motor
    /// turns: the first keep their energy, the second their joints closed.
    /// </summary>
    public class DrivenLinkageTests
    {
        private readonly ITestOutputHelper _out;

        public DrivenLinkageTests(ITestOutputHelper output) => _out = output;

        private static readonly Vec3 Up = -Vec3.UnitY;   // the axis they turn about, in the plane of x and z

        private static PhysicsScene Space(double gravity) => new PhysicsScene { GroundEnabled = false, AirDensity = 0, MultiRate = true, Gravity = new Vec3(0, 0, -gravity) };

        private static SceneBody Bar(PhysicsScene s, string id, Vec3 from, Vec3 to)
        {
            var d = to - from;
            var b = SceneBody.Box(id, new Vec3(0.01, 0.01, d.Length), 7850 * 1e-4 * d.Length, (from + to) / 2, "steel");
            b.Orientation = Quat.FromAxisAngle(Vec3.UnitY, Math.Atan2(d.X, d.Z));
            b.Collides = false;
            b.LinearDamping = b.AngularDamping = 0;
            return s.AddBody(b);
        }

        private static double Motion(PhysicsScene s) => s.Bodies.Where(b => !b.IsStatic).Sum(b => b.KineticEnergy);

        /// <summary>
        /// A crank of 50 mm and a rod a tenth of a millimetre longer: the block passes the crank's axle, and there the rod turns over within
        /// a few tens of microseconds. With the substep the step began with, 27 % of the energy went in one step at 100 rad/s, 37 % at 60.
        /// </summary>
        [Theory]
        [InlineData(100)]
        [InlineData(60)]
        [InlineData(10)]
        public void ARodAsLongAsItsCrankKeepsTheEnergyAsItTurnsOver(double speed)
        {
            const double r = 0.05, l = 0.0501;
            var s = Space(0);
            var a = new Vec3(r * Math.Cos(1), 0, r * Math.Sin(1));
            var e = new Vec3(a.X + Math.Sqrt(l * l - a.Z * a.Z), 0, 0);
            var crank = Bar(s, "crank", Vec3.Zero, a);
            var rod = Bar(s, "rod", a, e);
            var block = SceneBody.Box("block", new Vec3(0.03, 0.03, 0.03), 0.5, e, "steel");
            block.Collides = false;
            block.LinearDamping = block.AngularDamping = 0;
            s.AddBody(block);
            s.AddJoint(JointKind.Hinge, crank, null, Vec3.Zero, Up, "main");
            s.AddJoint(JointKind.Hinge, rod, crank, a, Vec3.UnitY, "pin");
            s.AddJoint(JointKind.Hinge, rod, block, e, Vec3.UnitY, "wrist");
            s.AddJoint(JointKind.Slider, block, null, e, Vec3.UnitX, "way");
            var va = (Up * speed).Cross(a);
            var turn = Up.Cross(e - a);
            double w = -va.Z / turn.Z;
            crank.AngularVelocity = Up * speed;
            crank.Velocity = (Up * speed).Cross(crank.Position);
            rod.AngularVelocity = Up * w;
            rod.Velocity = va + (Up * w).Cross(rod.Position - a);
            block.Velocity = va + turn * w;

            double given = Motion(s), worst = 0, jump = 0, last = given, fast = 0;
            for (int i = 0; i < 1500; i++)
            {
                s.Step(1e-3);
                double now = Motion(s);
                worst = Math.Max(worst, Math.Abs(now - given));
                jump = Math.Max(jump, Math.Abs(now - last));
                last = now;
                fast = Math.Max(fast, crank.AngularVelocity.Length);
            }

            _out.WriteLine($"{speed} rad/s: {100 * worst / given:F3} % off at most, {100 * jump / given:F3} % in a step; at most {fast:F0} rad/s");
            Assert.InRange(worst / given, 0, 0.015);
            Assert.InRange(jump / given, 0, 0.008);
        }

        /// <summary>
        /// A parallelogram of light steel bars turned by a motor: its torque, not the bars' weight, is what its joints carry. Held through the
        /// soft step's give, a motor of 50 N·m opened them by 8.5 mm.
        /// </summary>
        [Fact]
        public void ARotorOnALinkagesBarDoesNotSetTheLinkagesSubstep()
        {
            // [donen-kol] a parallelogram turned at 2 rad/s with a rotor at 2000 rad/s hinged on its coupler: the rotor lies on no loop
            var s = Space(0);
            Vec3 a = new Vec3(0.08 * Math.Cos(1), 0, 0.08 * Math.Sin(1)), far = new Vec3(0.2, 0, 0), b = far + a, mid = (a + b) / 2;
            var crank = Bar(s, "crank", Vec3.Zero, a);
            var coupler = Bar(s, "coupler", a, b);
            var rocker = Bar(s, "rocker", far, b);
            var motor = s.AddJoint(JointKind.Hinge, crank, null, Vec3.Zero, Up, "motor");
            s.AddJoint(JointKind.Hinge, coupler, crank, a, Vec3.UnitY, "a");
            s.AddJoint(JointKind.Hinge, coupler, rocker, b, Vec3.UnitY, "b");
            s.AddJoint(JointKind.Hinge, rocker, null, far, Vec3.UnitY, "far");
            var rotor = s.AddBody(SceneBody.Box("rotor", new Vec3(0.01, 0.01, 0.01), 0.005, mid, "steel"));
            rotor.Collides = false;
            rotor.LinearDamping = rotor.AngularDamping = 0;
            var spin = s.AddJoint(JointKind.Hinge, rotor, coupler, mid, Vec3.UnitY, "spin");
            motor.Drive = spin.Drive = JointDrive.Velocity;
            motor.TargetSpeed = 2;
            motor.MaxTorque = 5;
            spin.TargetSpeed = 2000;
            spin.MaxTorque = 0.05;
            double Each(int steps)
            {
                long before = s.PhaseTimes.Substeps;
                for (int i = 0; i < steps; i++) s.Step(1e-3);
                return (s.PhaseTimes.Substeps - before) / (double)steps;
            }

            Each(300);   // the rotor comes up to speed
            double slow = Each(300), open = s.Joints.Max(PhysicsScene.JointDrift);
            _out.WriteLine($"linkage at {motor.Speed:F2} rad/s, rotor at {spin.Speed:F0} rad/s: {slow:F1} substeps a step, the joints open {open * 1e6:F2} µm");
            Assert.InRange(Math.Abs(spin.Speed), 1900, 2100);
            Assert.True(slow <= 2.01, $"the rotor's speed sets no substep for the loop ({slow:F1} a step)");
            Assert.InRange(open, 0, 2e-5);

            // the loop itself fast: its own joints still set it
            motor.TargetSpeed = 150;
            motor.MaxTorque = 50;
            Each(300);
            double fast = Each(300);
            _out.WriteLine($"linkage at {motor.Speed:F1} rad/s: {fast:F1} substeps a step");
            Assert.True(fast > 4, $"a fast loop is still stepped finely ({fast:F1} a step)");
        }

        [Theory]
        [InlineData(60, 50)]
        [InlineData(60, 5)]
        [InlineData(30, 50)]
        public void AMotorTurnsAParallelogramWithItsJointsClosed(double speed, double torque)
        {
            var s = Space(9.81);
            Vec3 a = new Vec3(0.08 * Math.Cos(1), 0, 0.08 * Math.Sin(1)), far = new Vec3(0.2, 0, 0), b = far + a;
            var crank = Bar(s, "crank", Vec3.Zero, a);
            var coupler = Bar(s, "coupler", a, b);
            var rocker = Bar(s, "rocker", far, b);
            var motor = s.AddJoint(JointKind.Hinge, crank, null, Vec3.Zero, Up, "motor");
            s.AddJoint(JointKind.Hinge, coupler, crank, a, Vec3.UnitY, "a");
            s.AddJoint(JointKind.Hinge, coupler, rocker, b, Vec3.UnitY, "b");
            s.AddJoint(JointKind.Hinge, rocker, null, far, Vec3.UnitY, "far");
            motor.Drive = JointDrive.Velocity;
            motor.TargetSpeed = speed;
            motor.MaxTorque = torque;
            double open = 0;
            for (int i = 0; i < 3000; i++)
            {
                s.Step(1e-3);
                open = Math.Max(open, s.Joints.Max(PhysicsScene.JointDrift));
            }

            _out.WriteLine($"{speed} rad/s, {torque} N·m: the joints open {open * 1e6:F1} µm at most; the crank at {motor.Speed:F2} rad/s");
            Assert.InRange(open, 0, 2e-4);
            Assert.InRange(Math.Abs(motor.Speed), speed * 0.9, speed * 1.1);
        }
    }
}
