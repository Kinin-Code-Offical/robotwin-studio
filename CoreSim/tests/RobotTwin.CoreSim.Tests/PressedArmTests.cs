using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// Arms whose joints rub, pressed on what they touch. What holds an arm may be its joint's friction, and that is as stiff as can be until it
    /// slips: a contact that took its spring, or its push, from what it feels of the arm at that moment threw it off.
    /// </summary>
    public class PressedArmTests
    {
        private readonly ITestOutputHelper _out;

        public PressedArmTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// [dayali-kol] [egik-yuz] An arm pressed on a wall it stands in already by up to 0.2 mm, by a push that hardly changes: the wall bears the same from one
        /// step to the next, and between what the push is less the joint's friction and what it is with it.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1e-6)]
        [InlineData(2e-5)]
        [InlineData(2e-4)]
        public void AnArmPressedOnAWallStaysThere(double deep)
        {
            int jumps = 0, outside = 0;
            double most = 0;
            string worst = "";
            for (int seed = 0; seed < 100; seed++)
            {
                var r = new Random(seed * 13 + 5);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                double l = U(0.03, 0.2), m = U(0.02, 0.5), t = U(0.005, 0.02), push = U(0.02, 1), dry = push * U(0.05, 0.8);
                bool ball = r.Next(2) == 0;
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero, SleepEnabled = false };
                var arm = s.AddBody(SceneBody.Box("arm", new Vec3(l, t, t), m, new Vec3(l / 2, 0, 1)));
                double top = 1 + t / 2 - deep;
                var wall = ball ? s.AddBody(SceneBody.Sphere("wall", 0.02, 1, new Vec3(l * 0.8, 0, top + 0.02))) : s.AddBody(SceneBody.Box("wall", new Vec3(0.02, 0.02, 0.02), 1, new Vec3(l * 0.8, 0, top + 0.01)));
                wall.IsStatic = true;
                var pin = s.AddJoint(new SceneJoint("pin", JointKind.Hinge, arm, null, new Vec3(0, 0, 1), Vec3.UnitY));
                pin.Friction = dry;
                double was = double.NaN;
                for (int k = 0; k < 1500; k++)
                {
                    pin.MotorTorque = -push * Math.Min(1, (k + 1) / 200.0) * (k < 600 ? 1 : 1 - 1e-5 * (k - 600));
                    s.Step(1e-3);
                    double bears = Bears(s, arm, new Vec3(0, 0, 1));
                    if (k > 700)
                    {
                        double jump = Math.Abs(bears - was) / push;
                        if (jump > 1e-3) jumps++;
                        if (Math.Abs(Math.Abs(bears) + pin.MotorTorque) > dry * 1.001 + 0.003 * push) outside++;   // (and the rolling resistance on the ball)
                        if (jump > most) (most, worst) = (jump, $"seed {seed}, step {k}: {was:F4}, then {bears:F4} N·m of {push:F3} ± {dry:F3}, {pin.Speed:E1} rad/s");
                    }

                    was = bears;
                }
            }

            _out.WriteLine($"in by {deep * 1e6:F0} um: {jumps} jumps, {outside} beyond the friction's reach; the most {most:E1} of the push, {worst}");
            Assert.True(jumps == 0, $"{jumps} jumps; {worst}");
            Assert.True(outside == 0, $"{outside} steps beyond the friction's reach");
        }

        /// <summary>
        /// [iki-kol] Two arms hinged at their far ends, one to thirty times as heavy as the other, laid face on face, drawn into each other a little or some way
        /// apart, and pressed together: they never go faster than what pushes them has worked, and come to rest.
        /// </summary>
        [Theory]
        [InlineData(-1e-2)]
        [InlineData(-1e-3)]
        [InlineData(0)]
        [InlineData(1e-6)]
        [InlineData(2e-5)]
        [InlineData(2e-4)]
        public void TwoArmsPressedOnEachOtherComeToRest(double deep)
        {
            double most = double.NegativeInfinity, fastest = 0;
            string worst = "", last = "";
            for (int seed = 0; seed < 100; seed++)
            {
                var r = new Random(seed * 13 + 5);
                double U(double a, double b) => a + (b - a) * r.NextDouble();
                double l = U(0.03, 0.2), m = U(0.02, 0.5), t = U(0.005, 0.02), push = U(0.02, 1), other = m * Math.Pow(10, U(-1.5, 1.5)), against = push * U(0.5, 1.5);
                var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false, Gravity = Vec3.Zero, SleepEnabled = false };
                double up = 1 + t - deep;
                var a = s.AddBody(SceneBody.Box("a", new Vec3(l, t, t), m, new Vec3(l / 2, 0, 1)));
                var b = s.AddBody(SceneBody.Box("b", new Vec3(l, t, t), other, new Vec3(l / 2, 0, up)));
                var pinA = s.AddJoint(new SceneJoint("a", JointKind.Hinge, a, null, new Vec3(0, 0, 1), Vec3.UnitY));
                var pinB = s.AddJoint(new SceneJoint("b", JointKind.Hinge, b, null, new Vec3(l, 0, up), Vec3.UnitY));
                (pinA.Friction, pinB.Friction) = (push * U(0.05, 0.8), against * U(0.05, 0.8));
                double turnsA = m * (l * l / 3 + t * t / 12), turnsB = other * (l * l / 3 + t * t / 12), work = 0;
                // (what they are drawn into each other by is given back as the soft step does it, no faster than MaxPushout)
                double given = deep > 0 ? 0.5 * (turnsA + turnsB) * Math.Pow(2e2 * deep / l, 2) : 0;
                for (int k = 0; k < 1500; k++)
                {
                    double rise = Math.Min(1, (k + 1) / 200.0), atA = pinA.Angle, atB = pinB.Angle;
                    (pinA.MotorTorque, pinB.MotorTorque) = (-push * rise, -against * rise);
                    s.Step(1e-3);
                    work += pinA.MotorTorque * (pinA.Angle - atA) + pinB.MotorTorque * (pinB.Angle - atB);
                    double goes = 0.5 * turnsA * pinA.Speed * pinA.Speed + 0.5 * turnsB * pinB.Speed * pinB.Speed, over = double.IsFinite(goes) ? (goes - Math.Max(work, 0) - given) / (push * l) : double.PositiveInfinity;
                    if (over > most) (most, worst) = (over, $"seed {seed}, step {k}: {pinA.Speed:E1} and {pinB.Speed:E1} rad/s, {goes:E2} J of {work:E2} worked");
                    double fast = Math.Max(Math.Abs(pinA.Speed), Math.Abs(pinB.Speed));
                    if (k >= 1300 && fast > fastest) (fastest, last) = (fast, $"seed {seed}, step {k}");
                }
            }

            _out.WriteLine($"in by {deep * 1e6:F0} um: at most {most:E1} (of push times length) more than worked, {worst}; at the end at most {fastest:E1} rad/s, {last}");
            Assert.True(most < 1e-4, worst);
            Assert.True(fastest < 0.02, $"{fastest:E1} rad/s, {last}");
        }

        /// <summary>The moment about <paramref name="about"/> of what a body's contacts push it with, along y.</summary>
        private static double Bears(PhysicsScene s, SceneBody body, Vec3 about)
        {
            var met = new List<ContactSample>();
            s.CopyContacts(met);
            return met.Sum(c => (c.A == body ? 1 : -1) * (c.Point - about).Cross(c.ForceOnA).Y);
        }
    }
}
