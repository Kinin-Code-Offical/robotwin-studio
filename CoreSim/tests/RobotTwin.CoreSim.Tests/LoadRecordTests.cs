using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[yuk-kayit] A recording keeps each timed load's value over time, and the force or the torque a held one takes.</summary>
    public class LoadRecordTests
    {
        private readonly ITestOutputHelper _out;

        public LoadRecordTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void EachLoadsCurveIsInTheRecordingAndOnePutOnLaterComesIn()
        {
            var w = new WorldDocument { Loads = new List<TimedLoad>() };
            w.Environment.Gravity = 0;
            w.Sdk.Aero.Drag = false;
            var box = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { Z = 5 }, "ÇELİK");
            box.MassKg = 2;
            var other = w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 2, Z = 5 }, "ÇELİK");
            other.MassKg = 3;
            w.Loads.Add(new TimedLoad { Id = "L1", Target = box.Id, Kind = TimedLoadKind.Force, X = -4, Size = "6*sin(2*pi*t)", Duration = 1 });
            w.Loads.Add(new TimedLoad { Id = "L2", Name = "sürükle", Target = other.Id, Kind = TimedLoadKind.Velocity, XOf = "2*t", Duration = 1 });
            w.Loads.Add(new TimedLoad { Id = "L3", Target = TimedLoad.World, Kind = TimedLoadKind.Wind, Y = 3, Start = 0.2, Duration = 0.4 });
            using var runner = new WorldRunner(w, new RunnerOptions());
            var recorder = new LiveRecorder(runner, outputRate: 200);
            for (int i = 0; i < 25; i++) runner.Step(0.02);
            w.Loads.Add(new TimedLoad { Id = "L4", Target = box.Id, Kind = TimedLoadKind.Torque, Z = 0.5, Start = 0.6, Duration = 0.2 });
            runner.Physics!.SetTimedLoads(w.Loads);
            for (int i = 0; i < 25; i++) runner.Step(0.02);
            var r = recorder.Finish();

            double At(string name, double t)
            {
                var c = r.Channels.Find(name)!;
                var times = r.Channels.TimeArray();
                return c.ToArray()[Array.FindIndex(times, x => x >= t - 1e-9)];
            }

            foreach (var c in r.Channels.Channels.Where(c => c.Name.StartsWith("load/", StringComparison.Ordinal))) _out.WriteLine($"{c.Name}: {c.Group} · {c.Label} [{c.Unit}]");
            Assert.InRange(At("load/L1/value", 0.25), 5.9, 6);
            Assert.InRange(At("load/L1/value", 0.75), -6, -5.9);   // its size's function has turned it round
            Assert.Null(r.Channels.Find("load/L1/force"));   // it is its value
            Assert.InRange(At("load/L2/value", 0.5), 0.98, 1.02);
            Assert.InRange(At("load/L2/force", 0.5), 5.9, 6.1);   // 3 kg at 2 m/s²
            Assert.Equal("Kutu · kuvvet · L1 · değer", r.Channels.Find("load/L1/value")!.Label);
            Assert.Contains("sürükle", r.Channels.Find("load/L2/value")!.Label);
            Assert.Equal(0, At("load/L3/value", 0.1));
            Assert.Equal(3, At("load/L3/value", 0.4), 6);
            Assert.Equal("m/s", r.Channels.Find("load/L3/value")!.Unit);
            Assert.Equal(0.5, At("load/L4/value", 0.7), 6);
            Assert.True(double.IsNaN(At("load/L4/value", 0.1)));   // it was not there yet
        }
    }
}
