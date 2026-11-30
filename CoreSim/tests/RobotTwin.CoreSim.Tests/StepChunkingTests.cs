using System;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d1-4] The API's time and the mechanics' steps: the same total time cut into calls of any size gives the same poses,
    /// and the poses are the mechanics' last whole 1 ms step (mechanics_time): at the time itself when it is a whole number of
    /// steps, however the calls summed it (fifty 0.01 s calls used to leave the mechanics a step behind, at 0.499 s).
    /// </summary>
    public class StepChunkingTests
    {
        private static (double Z, double Time, double Mechanics) Run(params (double Dt, int Steps)[] calls)
        {
            var w = new WorldDocument { Title = "Düşen küp" };
            var cube = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 20 }, "ÇELİK");
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            foreach (var (dt, steps) in calls)
                for (int i = 0; i < steps; i++) r.Step(dt);
            Assert.True(r.TryGetBody(cube.Id, out var s));
            var status = r.Status();
            return (s.Position.Z, (double)status["time"]!, (double)status["mechanics_time"]!);
        }

        [Fact]
        public void TheSameTimeCutIntoCallsOfAnySizeGivesTheSamePose()
        {
            var a = Run((0.01, 50));
            var b = Run((0.5, 1));
            var c = Run((0.07, 7), (0.01, 1));
            var d = Run((0.0003, 1000), (0.2, 1));
            foreach (var x in new[] { b, c, d })
            {
                Assert.Equal(a.Z, x.Z, 9);
                Assert.Equal(0.5, x.Time, 9);
            }

            foreach (var x in new[] { a, b, c, d }) Assert.Equal(0.5, x.Mechanics, 9);   // a whole number of steps: all of them done

            // Under 1 ms a call moves the time but not the mechanics; the rest waits for the next call.
            var e = Run((0.0003, 1));
            Assert.Equal(0.0003, e.Time, 9);
            Assert.Equal(0.0, e.Mechanics, 9);
            Assert.Equal(20.0, e.Z, 9);
            Assert.True(a.Z < 20 - 0.5 * 9.81 * 0.25 * 0.95);   // it fell, as a body falls (air drag aside)
        }
    }
}
