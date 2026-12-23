using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>[uncertainty] The time-step check repeats the start of a run at half the step and says how much changed.</summary>
    public class StepCheckTests
    {
        private readonly ITestOutputHelper _out;

        public StepCheckTests(ITestOutputHelper output) => _out = output;

        /// <summary>The car at the two steps, in the headless runner: where its heaviest body and its ball are, and what its driven joints do.</summary>
        private void Trace(params double[] steps)
        {
            foreach (double step in steps)
            {
                using var r = new RobotTwin.CoreSim.Automation.WorldRunner(WorldExamples.CarDetailed(PartLibrary.Default), new RobotTwin.CoreSim.Automation.RunnerOptions { Firmware = false });
                r.Physics!.Step = step;
                var scene = r.Physics.Scene;
                var heavy = scene.Bodies.Where(b => !b.IsStatic).OrderByDescending(b => b.Mass).First();
                var ball = scene.Bodies.Where(b => !b.IsStatic).OrderBy(b => b.Mass).First();
                double next = 0.02;
                while (r.Time < 1.0 - 1e-9)
                {
                    r.Step(0.01);
                    if (r.Time < next - 1e-9) continue;
                    next = r.Time < 0.09 ? next + 0.03 : r.Time < 0.19 ? 0.2 : r.Time < 0.49 ? 0.5 : 1.0;
                    var x = heavy.Orientation.Rotate(RobotTwin.CoreSim.Mechanics.Vec3.UnitX);
                    string drives = string.Join(" ", scene.Joints.Where(j => j.DriveInertia > 0).Select(j => $"[{j.Speed:F3} run {j.DriveRun:F3} {j.DriveTorque * 1000:F2} mN·m{(j.Held ? " held" : "")}]"));
                    _out.WriteLine($"  step {step * 1000} ms t={r.Time:F2}: {heavy.Id} ({heavy.Position.X * 1000:F3}, {heavy.Position.Y * 1000:F3}) mm yaw {Math.Atan2(x.Y, x.X) * 180 / Math.PI:F4}°, lightest {ball.Id} ({ball.Position.X * 1000:F3}, {ball.Position.Y * 1000:F3}, {ball.Position.Z * 1000:F3}); held {scene.Joints.Count(j => j.Held)} of {scene.Joints.Count}; drives {drives}");
                }
            }
        }

        [Fact]
        public void TheCarsPathBarelyDependsOnTheStep()
        {
            var world = WorldExamples.CarDetailed(PartLibrary.Default);
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom,
                Duration = 1.0,
                OutputRate = 100,
                Accuracy = AccuracyPreset.Fast,
                Firmware = false,
                TimeStepCheck = true
            };
            var r = AnalysisRun.Run(world, s);
            var c = r.StepCheck;
            Assert.NotNull(c);
            _out.WriteLine($"{c!.Seconds} s at {c.Step * 1000} / {c.HalfStep * 1000} ms: position {c.PositionM * 1000:F3} mm ({c.PositionObject}), worst {c.WorstRelative * 100:F2} % ({c.WorstChannel})");
            Assert.InRange(c.Seconds, 0.99, 1.01);
            Assert.Equal(c.Step / 2, c.HalfStep, 12);
            // The car itself is where it was to 0.2 mm at either step, on Windows and on Linux alike (Trace: 678.6 mm on, its heading
            // to a ten-thousandth of a degree). What the check reads is its ball caster: full supply from rest lifts the nose, the ball
            // rises 9 mm and comes down within 0.2 s, and where it is on that way at a sampled instant differs by when it left the
            // floor: 6.1 mm here, 14.4 mm on Linux. Twice its rise bounds it.
            if (c.PositionM >= 0.018) Trace(c.Step, c.HalfStep);
            Assert.True(c.PositionM < 0.02, $"{c.PositionM * 1000:F1} mm");
            Assert.NotNull(c.PositionObject);

            // It travels with the saved result.
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-stepcheck-" + System.Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path).StepCheck;
                Assert.NotNull(back);
                Assert.Equal(c.PositionM, back!.PositionM, 12);
                Assert.Equal(c.WorstChannel, back.WorstChannel);
            }
            finally
            {
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            }
        }

        /// <summary>
        /// [order] The same car with the mechanics stepped before the circuit in every slice: the motors feel their voltage
        /// one slice later, which moves the car by far less than it travels.
        /// </summary>
        [Fact]
        public void TheCarsPathBarelyDependsOnTheSolversOrder()
        {
            var world = WorldExamples.CarDetailed(PartLibrary.Default);
            // On the floor's own 0.9 its wheels start at the very edge of their grip (0.89 of their load), and whether one breaks loose
            // turns on the last digits: 1.3 mm at this step, 2.7 mm at half of it, 0.006 mm at a fifth. That is not what is asked here.
            world.Environment.Friction = 1.2;
            var s = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom,
                Duration = 0.15,   // before its front comes down again and bounces: there the moment it lands decides (7 mm either way)
                OutputRate = 100,
                Accuracy = AccuracyPreset.Fast,
                Firmware = false,
                TimeStepCheck = true,
                OrderCheck = true
            };
            var r = AnalysisRun.Run(world, s);
            var c = r.OrderCheck;
            Assert.NotNull(c);
            var step = r.StepCheck!;
            _out.WriteLine($"order: {c!.Seconds} s: position {c.PositionM * 1000:F3} mm ({c.PositionObject}), worst {c.WorstRelative * 100:F2} % ({c.WorstChannel})");
            _out.WriteLine($"step:  position {step.PositionM * 1000:F3} mm ({step.PositionObject}), worst {step.WorstRelative * 100:F2} % ({step.WorstChannel})");
            Assert.InRange(c.Seconds, 0.14, 0.16);
            Assert.True(c.PositionM < 0.01, $"{c.PositionM * 1000:F1} mm");
            // Which solver goes first moves the car less than halving the step does (0.02 against 0.16 mm when measured):
            // the order's one-slice lag is a small part of the step error. A joint's reaction force differs run to run in
            // both checks alike, so the worst channel is reported, not bounded.
            Assert.True(c.PositionM < step.PositionM, $"order {c.PositionM * 1000:F3} mm, step {step.PositionM * 1000:F3} mm");
            Assert.NotNull(c.WorstChannel);

            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-ordercheck-" + System.Guid.NewGuid().ToString("N") + ".rwanalysis");
            try
            {
                r.Save(path);
                var back = AnalysisResult.Load(path);
                Assert.NotNull(back.OrderCheck);
                Assert.Equal(c.PositionM, back.OrderCheck!.PositionM, 12);
                Assert.True(back.Settings.OrderCheck);
            }
            finally
            {
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            }
        }
    }
}
