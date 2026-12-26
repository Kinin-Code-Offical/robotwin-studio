using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ornek-arizasiz] The ready-made worlds run without a failure of their own. Two of them ended every run in a fault for
    /// weeks (the SCARA cell on the block in its own gripper, the production line on a safety relay not yet reset) and
    /// nothing said so.
    /// </summary>
    public class ExamplesRunCleanTests
    {
        private readonly ITestOutputHelper _out;

        public ExamplesRunCleanTests(ITestOutputHelper output) => _out = output;

        private static List<RunnerEvent> Run(string name, double seconds, bool firmware)
        {
            var w = WorldCatalog.Build(name, PartLibrary.Default)!;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = firmware });
            var events = new List<RunnerEvent>();
            for (double t = 0; t < seconds; t += 0.5)
            {
                r.Step(0.5);
                events.AddRange(r.DrainEvents());
            }

            return events;
        }

        /// <summary>Every world of the catalogue for five seconds, four at a time: no failure but the ones it is built to show, and those do come.</summary>
        [Fact]
        [Trait("Speed", "Slow")]
        public void EveryReadyMadeWorldRunsWithoutAFailureOfItsOwn()
        {
            var wrong = new ConcurrentBag<string>();
            Parallel.ForEach(Partitioner.Create(WorldCatalog.Names.ToList(), EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = 4 }, name =>
            {
                var expected = WorldCatalog.ExpectedFaults(name);
                var failures = Run(name, 5, true).Where(e => e.Kind == RunnerEventKind.Failure).ToList();
                foreach (var f in failures.Where(f => !expected.Contains(f.Code))) wrong.Add($"{name}: {f.Time:0.00} s {f.Source} {f.Code} {f.English}");
                foreach (string code in expected.Where(code => failures.All(f => f.Code != code))) wrong.Add($"{name}: {code} did not come");
            });
            foreach (string line in wrong.OrderBy(x => x, StringComparer.Ordinal)) _out.WriteLine(line);
            Assert.Empty(wrong);
        }

        /// <summary>
        /// [surekli-yuk] No ready world with a motor or a servo is told that its pack, its driver or its board's fuse is overloaded: they ran
        /// up in a tenth of a second and settled well within their ratings.
        /// </summary>
        [Theory]
        [InlineData("car", 2)]
        [InlineData("mecanum", 2)]
        [InlineData("prop-stand", 2)]
        [InlineData("su-alti-robotu", 2)]
        [InlineData("servo-arm", 3)]
        [InlineData("sensor-rover", 2)]   // [usb-yolu] its scanner needs 4.9 V
        public void AReadyWorldIsWithinItsRatings(string name, double seconds)
        {
            var host = new ApiHostOptions();
            host.FirmwareSearchPath.Add(AvrHeadlessBuildTests.FirmwareFolder());
            using var s = new ApiSession(host);
            JsonNode Ok(string method, string p) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p.Replace('\'', '"') + "}"))!["result"]!;
            Ok("world.load", "{'example':'" + name + "','world':true}");
            Ok("sim.step", FormattableString.Invariant($"{{'dt':0.01,'steps':{seconds * 100}}}"));
            var moved = Ok("actuator.list", "{}").AsArray().Select(a => $"{(string)a!["label"]!}: {(double)a["angle_rad"]!:0.0} rad").ToList();
            _out.WriteLine(name + ": " + string.Join(", ", moved));
            Assert.Contains(moved, m => !m.EndsWith(" 0.0 rad", StringComparison.Ordinal) && !m.EndsWith(" 0,0 rad", StringComparison.Ordinal));   // they ran at all
            var over = Ok("circuit.diagnose", "{'severity':'error'}")["findings"]!.AsArray().Select(f => f!.ToJsonString()).ToList();
            foreach (string f in over) _out.WriteLine(name + ": " + f);
            Assert.Empty(over);
        }

        /// <summary>A block between the fingers is the arm's own load: its next move is not stopped by the place it took the block from.</summary>
        [Fact]
        public void TheScaraCellCarriesItsBlocksWithoutAWarning()
        {
            var events = Run("scara-cell", 8, false);
            foreach (var e in events) _out.WriteLine($"{e.Time:0.00} {e.Kind} {e.Code} {e.English}");
            Assert.DoesNotContain(events, e => e.Kind is RunnerEventKind.Failure or RunnerEventKind.Warning);
        }

        [Fact]
        public void APartHeldByFrictionIsKnownToTheArmAndCheckedAlongItsPath()
        {
            using var r = new WorldRunner(WorldCatalog.Build("scara-cell", PartLibrary.Default)!, new RunnerOptions { Firmware = false });
            var arm = r.Physics!.Arms.Single();
            var tool = arm.Tool!;
            Assert.Null(tool.HeldBody);
            for (int i = 0; i < 4000 && tool.HeldBody == null; i++) r.Step(0.001);
            var held = tool.HeldBody;
            Assert.NotNull(held);
            Assert.Equal("Blok 1", (held!.Tag as WorldObject)?.Name);
            r.Step(0.01);
            Assert.Equal(held.Mass, arm.Controller.PayloadKg, 6);   // in the torques its moves are planned for

            // A turn that takes the block, not the gripper, through a low sill: the carried part is what hits.
            var at = arm.Measured;
            var end = (double[])at.Clone();
            end[0] += Math.PI / 3;
            var turn = new JointMotion(arm.Model, at, end, 0.5, ProfileShape.SCurve);
            Assert.True(r.Physics.CheckArmPath(arm, turn) is null or { Other: not "Blok 1" });
            var b = arm.BasePose.P;
            var out3 = held.Position - b;
            var on = Quat.FromAxisAngle(Vec3.UnitZ, Math.PI / 6).Rotate(new Vec3(out3.X, out3.Y, 0));
            var sill = SceneBody.Box("sill", new Vec3(0.03, 0.03, 0.03), 0, new Vec3(b.X + on.X, b.Y + on.Y, held.Position.Z - 0.035));   // its top 5 mm above the block's foot, under the finger tips
            sill.IsStatic = true;
            r.Physics.Scene.AddBody(sill);
            var hit = r.Physics.CheckArmPath(arm, turn);
            _out.WriteLine(hit?.English() ?? "clear");
            Assert.NotNull(hit);
            Assert.Equal("sill", hit!.Other);
            Assert.Equal("Blok 1", hit.Moving);
        }

        [Fact]
        public void ThePathCheckWarnsAndOnlyItsStopModeFails()
        {
            foreach (var (mode, kind) in new[] { ("uyar", RunnerEventKind.Warning), ("durdur", RunnerEventKind.Failure) })
            {
                var w = WorldCatalog.Build("scara-cell", PartLibrary.Default)!;
                w.Objects.First(o => o.Name == "SCARA").Parameters["pathcheck"] = mode;
                var wall = w.AddBody("box", 0.05, 0.05, 0.4, new WorldPose { X = 0.10, Y = 0.02, Z = 0.75 }, "ÇELİK");   // between the two rows
                wall.IsStatic = true;
                using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
                r.Step(3);
                var said = r.DrainEvents().Where(e => e.Code == EventCodes.PathCollision).ToList();
                foreach (var e in said) _out.WriteLine($"{mode}: {e.Time:0.00} {e.Kind} {e.English}");
                Assert.NotEmpty(said);
                Assert.All(said, e => Assert.Equal(kind, e.Kind));
                Assert.All(said, e => Assert.Contains("into the move", e.English));
                Assert.Equal(kind == RunnerEventKind.Failure, r.Failed.Count > 0);
            }
        }

        /// <summary>The line's safety relay closes at its reset, half a second in: until then the arm waits, and nothing has failed.</summary>
        [Fact]
        public void TheProductionLinesArmWaitsForTheSafetyRelayAndStartsWithIt()
        {
            using var r = new WorldRunner(FactoryCell.Line(), new RunnerOptions { Firmware = false });
            var arm = r.Physics!.Arms.Single();
            r.Step(0.3);
            Assert.Equal(ArmState.SafetyStop, arm.Controller.State);
            r.Step(1.2);
            Assert.Equal(ArmState.Running, arm.Controller.State);
            var events = r.DrainEvents();
            foreach (var e in events) _out.WriteLine($"{e.Time:0.00} {e.Kind} {e.Code} {e.English}");
            Assert.Contains(events, e => e.Code == EventCodes.ArmSafetyOpen && e.Kind == RunnerEventKind.Info);
            Assert.DoesNotContain(events, e => e.Kind == RunnerEventKind.Failure);
            Assert.Empty(r.Failed);
        }

        [Fact]
        public void AnExampleSaysWhichFailureItIsBuiltToShow()
        {
            using var api = new ApiSession();
            var wire = api.Call("world.load", new JsonObject { ["example"] = "kizaran-tel", ["firmware"] = false })!;
            Assert.Equal(new[] { EventCodes.WireMelted }, wire["expected_faults"]!.AsArray().Select(x => (string)x!));
            Assert.Null(api.Call("world.load", new JsonObject { ["example"] = "scara-cell", ["firmware"] = false })!["expected_faults"]);
        }
    }
}
