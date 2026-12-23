using System;
using System.Diagnostics;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cok-temasli-cekis] A car on four driven wheels tows a train of blocks that slide on the floor, each hinged to the one before: all of it
    /// one chain of joints, with four contacts more for each block. Whatever their number it goes by Newton's second law,
    /// (M + 4·I/r² + n·m)·a = 4·T/r − μ·n·m·g − the wheels' rolling resistance.
    /// </summary>
    public class TowingTests
    {
        private readonly ITestOutputHelper _out;

        public TowingTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(4)]
        [InlineData(6)]
        [InlineData(8)]
        [InlineData(12)]
        [InlineData(16)]
        [InlineData(24)]
        public void ACarTowsAsManySlidingBlocksAsItsWheelsCanPull(int blocks)
        {
            const double r = 0.03, mBlock = 0.033, mu = 0.2, crr = 0.01, drive = 2.5, side = 0.03, gap = 0.006, g = 9.80665, wheelMass = 0.03, body = 0.9;
            var s = new PhysicsScene { AirDensity = 0, GroundEnabled = false };
            var floor = s.AddBody(SceneBody.Box("floor", new Vec3(8, 1, 0.1), 10, new Vec3(-1, 0, -0.05), "wood"));
            floor.IsStatic = true;
            s.SetPair("steel", "wood", new ContactProperties(mu, mu, 0, 0, 1e7));
            s.SetPair("rubber", "wood", new ContactProperties(1, 1, 0, crr, 1e7));
            var chassis = s.AddBody(SceneBody.Box("chassis", new Vec3(0.2, 0.08, 0.02), body, new Vec3(0, 0, r)));
            var hubs = new SceneJoint[4];
            for (int i = 0; i < 4; i++)
            {
                var at = new Vec3((i & 1) == 0 ? 0.07 : -0.07, (i & 2) == 0 ? 0.055 : -0.055, r);
                var wheel = SceneBody.Cylinder("wheel " + i, r, 0.02, wheelMass, at, "rubber");
                wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);   // its axle along y
                s.AddBody(wheel);
                s.NoCollide.Add((wheel, chassis));
                hubs[i] = s.AddJoint(JointKind.Hinge, chassis, wheel, at, Vec3.UnitY, "hub " + i);
            }

            // a drawbar with a ball at either end pulls along itself alone: neither carries any of the other's weight
            const double bar = 0.04, hitch = 0.005, ball = 0.002;
            double x = -0.1 - bar;
            var ahead = s.AddBody(SceneBody.Box("drawbar", new Vec3(bar - 0.004, 0.003, 0.003), 0.001, new Vec3(-0.1 - bar / 2, 0, hitch), "abs"));
            s.AddJoint(JointKind.Ball, chassis, ahead, new Vec3(-0.1, 0, hitch), Vec3.UnitZ, "tow ball");
            for (int i = 0; i < blocks; i++)
            {
                double middle = i == 0 ? x - side / 2 : x - gap - side / 2;
                var block = s.AddBody(SceneBody.Box("block " + i, new Vec3(side, side, 0.01), mBlock, new Vec3(middle, 0, hitch), "steel"));
                s.NoCollide.Add((ahead, block));
                if (i == 0) s.AddJoint(JointKind.Ball, ahead, block, new Vec3(x - ball, 0, hitch), Vec3.UnitZ, "hitch");
                else s.AddJoint(JointKind.Hinge, ahead, block, new Vec3(x - gap / 2, 0, hitch), Vec3.UnitZ, "hinge " + i);
                (ahead, x) = (block, middle - side / 2);
            }

            for (int i = 0; i < 100; i++) s.Step(1e-3);   // settled
            foreach (var hub in hubs) hub.MotorTorque = drive / 4 * r;
            double from = chassis.Position.X, v0 = chassis.Velocity.X;
            var clock = Stopwatch.StartNew();
            const int steps = 300;
            for (int i = 0; i < steps; i++) s.Step(1e-3);
            double took = clock.Elapsed.TotalMilliseconds / steps, t = steps * 1e-3;
            double car = body + 4 * wheelMass, inertia = 0.5 * wheelMass * r * r;
            double due = (drive - mu * blocks * mBlock * g - crr * car * g) / (car + 4 * inertia / (r * r) + blocks * mBlock);
            double went = chassis.Position.X - from, slip = hubs[0].Speed * r / Math.Max(1e-9, chassis.Velocity.X) - 1;
            _out.WriteLine($"{blocks} blocks ({4 * blocks + 16} contacts at most): {went * 1000:F1} mm in {t} s, due {due * t * t / 2 * 1000:F1}; {chassis.Velocity.X:F3} m/s, due {due * t:F3}; wheels slip {slip * 100:F2} %; {took:F2} ms a step");
            Assert.InRange(chassis.Velocity.X / (due * t), 0.95, 1.05);
            Assert.InRange(went / (due * t * t / 2), 0.95, 1.05);
        }
    }
}
