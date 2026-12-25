using System;
using System.Linq;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[sakin-adim] While nothing begins or ends in a scene its substeps are twice as long: what stands stands, what is met is met in the usual ones, and what goes is off by no more than a step twice as long is off by.</summary>
    public class LongerWhileQuietTests
    {
        private readonly ITestOutputHelper _out;

        public LongerWhileQuietTests(ITestOutputHelper output) => _out = output;

        /// <summary>A box on another: what is higher keeps the usual ones (LongerSubstepTests).</summary>
        [Fact]
        public void AStackDoesNotStirAsItsSubstepsChange()
        {
            var s = new PhysicsScene { AirDensity = 0, LongerWhileQuiet = true };
            var boxes = Enumerable.Range(0, 2).Select(i => s.AddBody(SceneBody.Box("b" + i, new Vec3(0.04, 0.03, 0.02), 0.05 * (i + 1), new Vec3(0, 0, 0.0105 + 0.0202 * i)))).ToArray();
            for (int i = 0; i < 1000; i++) s.Step(1e-3);
            Assert.InRange(s.QuietStepsTaken, 1, 999);
            double most = 0;
            for (int turn = 0; turn < 40; turn++)
            {
                s.LongerWhileQuiet = turn % 2 == 0;   // (from the usual ones to the longer and back)
                var at = boxes.Select(b => b.Position).ToArray();
                for (int i = 0; i < 25; i++) s.Step(1e-3);
                most = Math.Max(most, boxes.Zip(at, (b, p) => (b.Position - p).Length).Max());
            }

            _out.WriteLine($"{s.QuietStepsTaken} of 2000 steps in longer substeps; moved {most * 1e9:F3} nm at the most as they changed");
            Assert.InRange(most, 0, 1e-8);
        }

        /// <summary>What falls and lands does so in the usual substeps, to the bit; the longer ones come once it lies.</summary>
        [Theory]
        [InlineData("ball")]
        [InlineData("box")]
        [InlineData("cylinder")]
        public void WhatFallsLandsInTheUsualSubsteps(string what)
        {
            (Vec3 At, Quat Turned, long Longer)[] Fall(bool quiet)
            {
                var s = new PhysicsScene { AirDensity = 0, LongerWhileQuiet = quiet };
                var at = new Vec3(0, 0, 0.3);
                var body = s.AddBody(what == "ball" ? SceneBody.Sphere("b", 0.02, 0.1, at) : what == "box" ? SceneBody.Box("b", new Vec3(0.05, 0.03, 0.02), 0.1, at) : SceneBody.Cylinder("b", 0.02, 0.03, 0.1, at));
                body.Orientation = Quat.FromAxisAngle(new Vec3(1, 2, 0.5), 0.7);
                body.Velocity = new Vec3(0.4, 0, 0);
                return Enumerable.Range(0, 1500).Select(_ =>
                {
                    s.Step(1e-3);
                    return (body.Position, body.Orientation, s.QuietStepsTaken);
                }).ToArray();
            }

            var usual = Fall(false);
            var longer = Fall(true);
            int first = Array.FindIndex(longer, q => q.Longer > 0);
            if (first < 0) first = longer.Length;
            double off = (usual[^1].At - longer[^1].At).Length;
            _out.WriteLine($"{what}: the first longer substep at {first} ms, {longer[^1].Longer} of them; at rest {off * 1e3:F4} mm apart");
            Assert.InRange(first, 250, longer.Length);   // (it is 247 ms on its way down)
            for (int i = 0; i < first; i++) Assert.Equal((usual[i].At, usual[i].Turned), (longer[i].At, longer[i].Turned));
            Assert.InRange(off, 0, 3e-3);   // (slid and rolled 0.1 m and more in the longer ones)
        }

        /// <summary>A block sliding to a stop: v²/2μg, and off it by no more than twice what the usual substeps are.</summary>
        [Fact]
        public void ASlidingBlockStopsWhereItsFrictionSays()
        {
            (double Way, long Longer) Slide(double substep, bool quiet)
            {
                var s = new PhysicsScene { AirDensity = 0, LongerWhileQuiet = quiet, MaxSubstep = substep };
                var body = s.AddBody(SceneBody.Box("b", new Vec3(0.08, 0.08, 0.01), 0.1, new Vec3(0, 0, 0.005), "steel"));
                for (int i = 0; i < 100; i++) s.Step(1e-3);
                body.Velocity = new Vec3(1.5, 0, 0);
                double from = body.Position.X;
                for (int i = 0; i < 2000; i++) s.Step(1e-3);
                return (body.Position.X - from, s.QuietStepsTaken);
            }

            double fine = Slide(3.125e-5, false).Way, usual = Slide(5e-4, false).Way, twice = Slide(1e-3, false).Way;
            var (longer, steps) = Slide(5e-4, true);
            _out.WriteLine($"{fine * 1e3:F3} mm; off by {(usual - fine) * 1e3:F3} in the usual substeps, {(twice - fine) * 1e3:F3} in ones twice as long, {(longer - fine) * 1e3:F3} in longer ones while it is quiet ({steps})");
            Assert.True(steps > 100, $"{steps} steps in longer substeps");
            Assert.InRange(Math.Abs(longer - fine), 0, Math.Abs(twice - fine) * 1.05 + 1e-6);
        }

        /// <summary>A small car (a shaft geared to four wheels, two of them steered by a servo's belts) driven about at random: straight on, round a bend, let roll and stand.</summary>
        [Fact]
        public void ACarGoesAsOneInSubstepsTwiceAsLong()
        {
            const int cars = 6;
            var off = new (double Usual, double Longer, double Share)[cars];
            Parallel.For(0, cars, new ParallelOptions { MaxDegreeOfParallelism = 3 }, k =>
            {
                var (fine, _) = Drive(k, 6.25e-5, false);
                var (usual, _) = Drive(k, 5e-4, false);
                var (longer, share) = Drive(k, 5e-4, true);
                off[k] = ((usual - fine).Length, (longer - fine).Length, share);
            });
            foreach (var (usual, longer, share) in off) _out.WriteLine($"off by {usual * 1e3:F2} mm in the usual substeps, {longer * 1e3:F2} with longer ones for {share:P0} of its steps");
            double a = off.Average(q => q.Usual), b = off.Average(q => q.Longer);
            _out.WriteLine($"{b / a:F2} times as far off");
            Assert.True(off.Average(q => q.Share) > 0.6, "most of a drive is quiet");
            Assert.InRange(b / a, 0, 2.5);   // (a step twice as long: 2.14 beside this fine one)
        }

        private static (Vec3 At, double Share) Drive(int seed, double substep, bool quiet)
        {
            var rng = new Random(seed);
            var car = SteeredCarTests.Build("rubber");
            var s = car.Scene;
            (s.MaxSubstep, s.LongerWhileQuiet, car.Shaft.Friction) = (substep, quiet, 0.002);
            double speed = 120 + 160 * rng.NextDouble(), steer = -0.35 + 0.7 * rng.NextDouble();
            int steps = 0;
            foreach (var (spin, turn, ms) in new[] { (speed, 0.0, 600), (speed, steer, 600), (0.0, steer, 600) })
            {
                (car.Shaft.Drive, car.Shaft.TargetSpeed, car.Horn.TargetAngle) = (spin == 0 ? JointDrive.None : JointDrive.Velocity, spin, turn);
                for (int i = 0; i < ms; i++, steps++) s.Step(1e-3);
            }

            return (car.Chassis.Position, (double)s.QuietStepsTaken / steps);
        }

        /// <summary>The count is part of the state: a run repeats to the bit, and so does one gone on with from a copy.</summary>
        [Fact]
        public void ARunRepeatsAndGoesOnFromACopy()
        {
            var one = Run(null);
            var two = Run(null);
            var copied = Run(700);
            Assert.True(one.Longer > 200, $"{one.Longer} steps in longer substeps");
            Assert.Equal(one, two);
            Assert.Equal(one, copied);

            static (Vec3 At, Quat Turned, Vec3 V, long Longer) Run(int? copyAt)
            {
                var car = SteeredCarTests.Build("rubber");
                (car.Scene.LongerWhileQuiet, car.Shaft.TargetSpeed) = (true, 150);
                var scene = car.Scene;
                for (int i = 0; i < 1500; i++)
                {
                    if (i == copyAt) scene = StateCopy.Copy(scene, Array.Empty<object>(), out _);
                    if (i == 900) scene.Joints.First(j => j.Id == car.Horn.Id).TargetAngle = 0.2;
                    scene.Step(1e-3);
                }

                var body = scene.Bodies.First(b => b.Id == "chassis");
                return (body.Position, body.Orientation, body.Velocity, scene.QuietStepsTaken);
            }
        }
    }
}
