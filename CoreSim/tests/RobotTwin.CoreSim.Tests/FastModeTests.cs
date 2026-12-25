using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [h13] Fast mode (RunnerOptions.Fast, sim.mode): the firmware runs in slices ten times as long, so the circuit and the
    /// mechanics are stepped a tenth as often while it runs. The obstacle avoider, its Arduino running its sketch, keeps to
    /// the accurate run's path and runs faster.
    /// </summary>
    public sealed class FastModeTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public FastModeTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static string? FirmwareDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware");
                if (Directory.Exists(candidate)) return candidate;
                dir = dir.Parent;
            }

            return null;
        }

        private static (List<Vec3> Path, double Wall, double Simulated) Drive(bool fast, double seconds, double aside = 0)
        {
            var options = new RunnerOptions { Firmware = true, Fast = fast };
            if (FirmwareDir() is { } d) options.FirmwareSearchPath.Add(d);
            using var runner = new VehicleRunner(VehicleRunner.Template("obstacle-avoider", Lib)!, null, options);
            var path = new List<Vec3>();
            var watch = Stopwatch.StartNew();
            double simulated = 0;
            for (int i = 0; i < (int)Math.Round(seconds / 0.1); i++)
            {
                simulated += runner.Step(0.1);
                if (i == 0 && aside != 0) runner.Mechanics!.Body.Position += new Vec3(aside, 0, 0);
                path.Add(runner.Mechanics!.Body.Position);
            }

            return (path, watch.Elapsed.TotalSeconds, simulated);
        }

        /// <summary>
        /// Whether the robot sees a wall in one reading or in the next turns it 20 mm earlier or later, and a start moved by a tenth of a millimetre settles that as well as a mode does (of ten such
        /// starts the two modes ended 5 to 50 mm apart, two accurate drives up to 27): the middle one of three starts tells.
        /// </summary>
        [Fact]
        public void TheObstacleAvoiderKeepsItsPathInFastModeAndRunsFaster()
        {
            Assert.NotNull(FirmwareDir());
            Drive(true, 0.3);   // the code reaches its optimised tier before anything is timed
            Drive(false, 0.3);
            var accurate = Drive(false, 6);
            var fast = Drive(true, 6);

            double length = 0;
            for (int i = 1; i < accurate.Path.Count; i++) length += (accurate.Path[i] - accurate.Path[i - 1]).Length;
            double Apart(List<Vec3> a, List<Vec3> f) => a.Zip(f, (p, q) => (p - q).Length).Max();
            var all = new[] { Apart(accurate.Path, fast.Path) }.Concat(new[] { 1e-3, -1e-3 }.AsParallel().Select(aside => Apart(Drive(false, 6, aside).Path, Drive(true, 6, aside).Path))).OrderBy(x => x).ToArray();
            double apart = all[1];
            double rtfAccurate = accurate.Simulated / accurate.Wall, rtfFast = fast.Simulated / fast.Wall;
            // other tests run beside this one: a drive that shared its cores tells nothing of its mode, so both drive again and each keeps its best
            for (int again = 0; again < 3 && rtfFast <= 1.25 * rtfAccurate; again++)
            {
                var (f, a) = (Drive(true, 3), Drive(false, 3));
                rtfFast = Math.Max(rtfFast, f.Simulated / f.Wall);
                rtfAccurate = Math.Max(rtfAccurate, a.Simulated / a.Wall);
            }

            _out.WriteLine($"path {length:F2} m, farthest apart {string.Join(", ", all.Select(x => $"{x * 1000:F0}"))} mm ({apart / length:P1} in the middle); real-time ratio accurate {rtfAccurate:F2}, fast {rtfFast:F2} ({rtfFast / rtfAccurate:F1}x)");
            _out.WriteLine($"end accurate {accurate.Path[^1]}, fast {fast.Path[^1]}");

            Assert.True(length > 0.6, $"the robot drove {length:F2} m");
            Assert.True(apart < 0.02 * length, $"fast mode's path left the accurate one by {apart * 1000:F0} mm on {length:F2} m");
            Assert.True(rtfFast > 1.25 * rtfAccurate, $"fast {rtfFast:F2}x real time, accurate {rtfAccurate:F2}x");
        }

        [Fact]
        public void SimModeSwitchesTheRunAndSaysItsSlice()
        {
            var host = new ApiHostOptions();
            if (FirmwareDir() is { } d) host.FirmwareSearchPath.Add(d);
            using var session = new ApiSession(host);
            session.Call("world.load", new System.Text.Json.Nodes.JsonObject { ["example"] = "obstacle-avoider" });
            var now = session.Call("sim.mode", null)!;
            Assert.Equal("accurate", (string?)now["mode"]);
            Assert.Equal(SimRunner.FirmwareSlice, (double)now["firmware_slice_s"]!, 12);
            var fast = session.Call("sim.mode", new System.Text.Json.Nodes.JsonObject { ["mode"] = "fast" })!;
            Assert.Equal("fast", (string?)fast["mode"]);
            Assert.Equal(SimRunner.FastFirmwareSlice, (double)fast["firmware_slice_s"]!, 12);
            session.Call("sim.step", new System.Text.Json.Nodes.JsonObject { ["duration"] = 0.05 });
            var ex = Assert.Throws<ApiException>(() => session.Call("sim.mode", new System.Text.Json.Nodes.JsonObject { ["mode"] = "quick" }));
            Assert.Contains("fast", ex.Message + ex.Reason);
        }

        /// <summary>
        /// [sakin-adim] The fast mode's bodies take longer substeps while nothing changes, and go down a steel ramp of 35° as in the accurate mode: a block of PTFE sliding
        /// (½·g·(sin − μ·cos)·t²) and a ball of 100 mm rolling (5/7 of g·sin, less its rolling resistance).
        /// </summary>
        [Fact]
        public void TheFastModesLongerStepsKeepToTheClosedForms()
        {
            var host = new ApiHostOptions();
            using var session = new ApiSession(host);
            System.Text.Json.Nodes.JsonObject P(params (string Key, System.Text.Json.Nodes.JsonNode? Value)[] all)
            {
                var o = new System.Text.Json.Nodes.JsonObject();
                foreach (var (k, v) in all) o[k] = v;
                return o;
            }

            session.Call("world.load", P(("example", "obstacle-avoider")));
            Assert.False((bool)session.Call("sim.mode", null)!["longer_steps"]!);
            Assert.True((bool)session.Call("sim.mode", P(("longer_steps", true)))!["longer_steps"]!);
            Assert.Equal("accurate", (string?)session.Call("sim.mode", P(("longer_steps", false)))!["mode"]);
            Assert.True((bool)session.Call("sim.mode", P(("mode", "fast")))!["longer_steps"]!);
            Assert.False((bool)session.Call("sim.mode", P(("mode", "accurate")))!["longer_steps"]!);

            double muThen = 0, rollThen = 0;
            foreach (bool fast in new[] { false, true })
            {
                double tilt = 35 * Math.PI / 180;
                var w = new RobotTwin.CoreSim.Sandbox.WorldDocument();
                var ramp = w.AddBody("box", 3, 0.6, 0.1, new RobotTwin.CoreSim.Sandbox.WorldPose { Z = 1, Pitch = 35 }, "steel");
                ramp.IsStatic = true;
                Vec3 down = new Vec3(Math.Cos(tilt), 0, -Math.Sin(tilt)), up = new Vec3(Math.Sin(tilt), 0, Math.Cos(tilt));
                var blockAt = new Vec3(0, 0, 1) - down * 1.2 + up * (0.05 + 0.025);
                var ballAt = blockAt - up * 0.025 + up * 0.05;
                var block = w.AddBody("box", 0.05, 0.05, 0.05, new RobotTwin.CoreSim.Sandbox.WorldPose { X = blockAt.X, Y = -0.15, Z = blockAt.Z, Pitch = 35 }, "ptfe");
                var ball = w.AddBody("sphere", 0.1, 0.1, 0.1, new RobotTwin.CoreSim.Sandbox.WorldPose { X = ballAt.X, Y = 0.15, Z = ballAt.Z }, "steel");
                var p = RobotTwin.CoreSim.Sandbox.WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
                p.Scene.AirDensity = 0;
                p.Fast = fast;
                double g = 9.80665, seconds = 0.6;
                for (int i = 0; i < 100; i++) p.Advance(p.Step, null);
                Vec3 b0 = p.PoseOf(block.Id)!.Value.Position, s0 = p.PoseOf(ball.Id)!.Value.Position;
                Vec3 vb = p.VelocityOf(block.Id), vs = p.VelocityOf(ball.Id);
                for (int i = 0; i < (int)Math.Round(seconds / p.Step); i++) p.Advance(p.Step, null);
                double slid = (p.PoseOf(block.Id)!.Value.Position - b0 - vb * seconds).Dot(down), rolled = (p.PoseOf(ball.Id)!.Value.Position - s0 - vs * seconds).Dot(down);
                double mu = (Math.Sin(tilt) - 2 * slid / (g * seconds * seconds)) / Math.Cos(tilt), roll = rolled / (0.5 * g * Math.Sin(tilt) * 5 / 7 * seconds * seconds);
                _out.WriteLine($"{(fast ? "fast" : "accurate")}: the block slid {slid * 1000:F2} mm (μ {mu:F4}), the ball rolled {rolled * 1000:F2} mm ({roll:F5} of 5/7·g·sin); {p.Scene.QuietStepsTaken} longer steps");
                Assert.Equal(fast, p.Scene.QuietStepsTaken > 100);
                Assert.InRange(roll, 0.97, 1.001);
                Assert.InRange(slid, 0.2, 1);
                if (fast)
                {
                    Assert.InRange(mu, muThen - 0.002, muThen + 0.002);
                    Assert.InRange(roll, rollThen - 0.002, rollThen + 0.002);
                }

                (muThen, rollThen) = (mu, roll);
            }
        }

        /// <summary>
        /// [hf-operator] The fast mode halves the solver's iterations and gives them back; it does not set the substep, the
        /// flexible bodies' choice. It kept the substep of the moment it was turned on and put it back when turned off, so a
        /// flexible body whose substep had grown since took that old, finer one as its ceiling for the rest of the run.
        /// </summary>
        [Fact]
        public void TurningTheFastModeOffLeavesTheFlexibleBodiesSubstepTheirs()
        {
            var w = new RobotTwin.CoreSim.Sandbox.WorldDocument();
            var ruler = w.AddBody("box", 0.30, 0.025, 0.001, new RobotTwin.CoreSim.Sandbox.WorldPose { Z = 0.5 }, "steel");
            ruler.MassKg = 7850 * 0.30 * 0.025 * 0.001;
            ruler.IsStatic = true;
            ruler.Parameters[RobotTwin.CoreSim.Sandbox.WorldPhysics.FlexKey] = "true";
            var p = RobotTwin.CoreSim.Sandbox.WorldPhysics.Build(w, new ApproximateGeometry(w, Lib).GeometryOf, null);
            p.Scene.MultiRate = false;   // one substep for the whole world: the flexible bodies' own
            void Run(int n) { for (int i = 0; i < n; i++) p.Advance(p.Step, null); }
            Run(20);
            double own = p.Scene.MaxSubstep;
            p.SubstepScale = 0.5;   // an analysis's finer check
            Run(5);
            double fine = p.Scene.MaxSubstep;
            p.Fast = true;
            Run(5);
            p.SubstepScale = 1;
            Run(5);
            p.Fast = false;
            Run(20);
            _out.WriteLine($"substep: its own {own * 1e6:F2} µs, halved {fine * 1e6:F2} µs, after the fast mode {p.Scene.MaxSubstep * 1e6:F2} µs");
            Assert.True(fine < 0.75 * own, "the check halved it");
            Assert.Equal(own, p.Scene.MaxSubstep, 12);
        }
    }
}
