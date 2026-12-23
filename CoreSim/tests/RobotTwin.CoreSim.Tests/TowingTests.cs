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
            var (went, speed, due, _, t) = Tow(blocks, bar: true, rear: false);
            Assert.InRange(speed / (due * t), 0.99, 1.01);
            Assert.InRange(went / (due * t * t / 2), 0.99, 1.01);
        }

        /// <summary>
        /// [sifir-aralik] The blocks hinged straight to the car, a stiff beam behind it: what each support bears is for the floor's give to say. It was for chance:
        /// the edge that had never sunk bore half of the car, the driven wheels a tenth, and a car on rear wheels stood and spun them.
        /// </summary>
        [Theory]
        [InlineData(1, false)]
        [InlineData(4, false)]
        [InlineData(8, false)]
        [InlineData(1, true)]
        [InlineData(4, true)]
        [InlineData(8, true)]
        [InlineData(12, true)]
        [InlineData(16, true)]
        [InlineData(24, true)]
        public void ACarPullsWhatIsHingedStiffToItAsWell(int blocks, bool rear)
        {
            var (went, speed, due, least, t) = Tow(blocks, bar: false, rear);
            Assert.InRange(speed, least * t, 1.01 * due * t);
            Assert.InRange(went, least * t * t / 2, 1.01 * due * t * t / 2);
        }

        /// <summary>How far and how fast it is after a time, the acceleration due, and the least of it: with a fifth of the car on the blocks, rubbing as they do.</summary>
        private (double Went, double Speed, double Due, double Least, double Time) Tow(int blocks, bool bar, bool rear)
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
            const double length = 0.04, hitch = 0.005, ball = 0.002;
            double x = -0.1;
            var ahead = chassis;
            if (bar)
            {
                x -= length;
                ahead = s.AddBody(SceneBody.Box("drawbar", new Vec3(length - 0.004, 0.003, 0.003), 0.001, new Vec3(-0.1 - length / 2, 0, hitch), "abs"));
                s.AddJoint(JointKind.Ball, chassis, ahead, new Vec3(-0.1, 0, hitch), Vec3.UnitZ, "tow ball");
            }
            for (int i = 0; i < blocks; i++)
            {
                double middle = bar && i == 0 ? x - side / 2 : x - gap - side / 2;
                var block = s.AddBody(SceneBody.Box("block " + i, new Vec3(side, side, 0.01), mBlock, new Vec3(middle, 0, hitch), "steel"));
                s.NoCollide.Add((ahead, block));
                if (bar && i == 0) s.AddJoint(JointKind.Ball, ahead, block, new Vec3(x - ball, 0, hitch), Vec3.UnitZ, "hitch");
                else s.AddJoint(JointKind.Hinge, ahead, block, new Vec3(x - gap / 2, 0, hitch), Vec3.UnitZ, "hinge " + i);
                (ahead, x) = (block, middle - side / 2);
            }

            for (int i = 0; i < 100; i++) s.Step(1e-3);   // settled
            for (int i = 0; i < 4; i++) hubs[i].MotorTorque = !rear ? drive / 4 * r : (i & 1) == 1 ? drive / 2 * r : 0;
            double from = chassis.Position.X, v0 = chassis.Velocity.X;
            var clock = Stopwatch.StartNew();
            const int steps = 300;
            for (int i = 0; i < steps; i++) s.Step(1e-3);
            double took = clock.Elapsed.TotalMilliseconds / steps, t = steps * 1e-3;
            double car = body + 4 * wheelMass, inertia = 0.5 * wheelMass * r * r;
            double due = (drive - mu * blocks * mBlock * g - crr * car * g) / (car + 4 * inertia / (r * r) + blocks * mBlock);
            double least = due - mu * 0.2 * car * g / (car + 4 * inertia / (r * r) + blocks * mBlock);
            double went = chassis.Position.X - from, slip = hubs[1].Speed * r / Math.Max(1e-9, chassis.Velocity.X) - 1;
            _out.WriteLine($"{blocks} blocks{(bar ? "" : " hinged stiff")}{(rear ? ", rear wheels driven" : "")} ({4 * blocks + 16} contacts at most): {went * 1000:F1} mm in {t} s, due {due * t * t / 2 * 1000:F1}; {chassis.Velocity.X:F3} m/s, due {due * t:F3}; wheels slip {slip * 100:F2} %; {took:F2} ms a step");
            return (went, chassis.Velocity.X, due, least, t);
        }
    }
}
