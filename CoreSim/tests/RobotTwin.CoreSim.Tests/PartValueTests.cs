using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[gercek-deger] A project set to realistic part values has them in every run, and the API reaches that setting and the Monte Carlo analysis.</summary>
    public class PartValueTests
    {
        private readonly ITestOutputHelper _out;

        public PartValueTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Error(ApiSession s, string method, string paramsJson)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] != null, method + " should be refused");
            return (string)r["error"]!["message"]!;
        }

        /// <summary>5 V over two 1 kΩ resistors of ±5 %, their middle called OUT.</summary>
        private static void Divider(ApiSession s)
        {
            Ok(s, "circuit.new");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"dc-source\",\"params\":{\"voltage\":\"5\",\"rs\":\"0\"}},"
                + "{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\",\"tolerance\":\"5\"}},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\",\"tolerance\":\"5\"}},"
                + "{\"op\":\"connect\",\"a\":\"V1.+\",\"b\":\"R1.A\",\"net\":\"IN\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"R2.A\",\"net\":\"OUT\"},"
                + "{\"op\":\"net\",\"pins\":[\"R2.B\",\"V1.-\"],\"name\":\"GND\"}]}");
        }

        private static double Actual(JsonNode tolerances, string part) =>
            (double)((JsonArray)tolerances["values"]!).Single(v => (string)v!["ref"]! == part && (string)v["key"]! == "resistance")!["actual"]!;

        [Fact]
        public void ARunUsesTheValuesTheProjectSays()
        {
            using var s = new ApiSession();
            Divider(s);
            Assert.Empty((JsonArray)Ok(s, "circuit.tolerances")["values"]!);
            Ok(s, "circuit.run");
            Ok(s, "sim.step", "{\"dt\":0.01}");
            Assert.Equal(2.5, (double)Ok(s, "circuit.voltage", "{\"node\":\"OUT\"}"), 4);

            var set = Ok(s, "circuit.tolerances", "{\"mode\":\"realistic\",\"seed\":7}");
            double r1 = Actual(set, "R1"), r2 = Actual(set, "R2");
            Assert.InRange(r1, 950, 1050);
            Assert.InRange(r2, 950, 1050);
            Assert.NotEqual(r1, r2);
            Ok(s, "circuit.run");
            Ok(s, "sim.step", "{\"dt\":0.01}");
            double v = (double)Ok(s, "circuit.voltage", "{\"node\":\"OUT\"}");
            _out.WriteLine($"{r1:F1} Ω over {r2:F1} Ω: {v:F5} V, {5 * r2 / (r1 + r2):F5} V by Ohm's law");
            Assert.True(Math.Abs(v - 2.5) > 1e-3, "the resistors were at their labels");
            Assert.Equal(5 * r2 / (r1 + r2), v, 4);
            Assert.Contains("part_values_drawn", Ok(s, "events.poll").ToJsonString());

            // asked again without a change: the same board; put back: the labels
            Assert.Equal(r1, Actual(Ok(s, "circuit.tolerances"), "R1"));
            Assert.Empty((JsonArray)Ok(s, "circuit.tolerances", "{\"mode\":\"nominal\"}")["values"]!);
            Assert.Contains("realistic", Error(s, "circuit.tolerances", "{\"mode\":\"real\"}"));
        }

        /// <summary>The same circuit as a board in a world, and as a world with an experiment's own draw.</summary>
        [Fact]
        public void ACircuitInAWorldHasItsProjectsValues()
        {
            using var s = new ApiSession();
            Divider(s);
            Ok(s, "circuit.tolerances", "{\"mode\":\"realistic\",\"seed\":7}");
            string dir = Path.Combine(Path.GetTempPath(), "rw-deger-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using var open = new ApiSession(new ApiHostOptions { Workspace = dir });
                Divider(open);
                Ok(open, "circuit.tolerances", "{\"mode\":\"realistic\",\"seed\":7}");
                Ok(open, "circuit.save", "{\"path\":\"bolucu.rwproj\"}");
                var package = ProjectPackage.Load(Path.Combine(dir, "bolucu.rwproj"));
                Assert.Equal(7, package.Schematic.Tolerances!.Seed);
                var world = new WorldDocument();
                world.Designs.Add(new WorldDesign { Id = "d1", Name = "Bölücü", Package = package });
                world.Objects.Add(new WorldObject { Name = "Kart", Kind = WorldObjectKind.Board, DesignId = "d1", Pose = new WorldPose { Z = 0.01 } });
                double Middle(ToleranceSettings? asked)
                {
                    using var r = new WorldRunner(world.Clone(), new RunnerOptions { Tolerances = asked });
                    r.Step(0.01);
                    var draws = r.Circuit!.Draws;
                    double Of(string part) => draws.FirstOrDefault(d => d.Key.EndsWith(part, StringComparison.Ordinal)).Value?.Single(d => d.Key == "resistance").Actual ?? 1000;
                    int node = r.Circuit.Compiled.NodeByPin.Single(n => n.Key.EndsWith("R2.A", StringComparison.Ordinal)).Value;
                    double v = r.Simulator!.NodeVoltage(node), r1 = Of("R1"), r2 = Of("R2");
                    Assert.Equal(5 * r2 / (r1 + r2), v, 4);
                    return v;
                }

                double own = Middle(null);
                _out.WriteLine($"in a world: {own:F5} V");
                Assert.True(Math.Abs(own - 2.5) > 1e-4, "the board's resistors were at their labels");
                Assert.Equal(2.5, Middle(new ToleranceSettings()), 4);   // a run asked for the labels has them
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void AVehicleIsBuiltWithItsProjectsValues()
        {
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            using (var label = new VehicleRunner(sch, null, new RunnerOptions { Firmware = false })) Assert.Empty(label.Compiled!.ToleranceDraws);
            sch.Tolerances = new ToleranceSettings { Mode = ToleranceMode.Realistic, Seed = 3 };
            using var r = new VehicleRunner(sch, null, new RunnerOptions { Firmware = false });
            var motors = sch.Parts.Where(p => p.PartId == "dc-motor").Select(p => p.RefDes).ToList();
            Assert.NotEmpty(motors);
            foreach (string m in motors)
            {
                var rpm = r.Compiled!.ToleranceDraws[m].Single(d => d.Key == "rpm");
                Assert.InRange(rpm.Actual / rpm.Nominal, 0.9, 1.1);
                Assert.NotEqual(rpm.Nominal, rpm.Actual);
            }
        }

        /// <summary>A clone servo's stall current is off its sheet in a circuit's own run as in a world.</summary>
        [Fact]
        public void ACloneDiffersFromItsSheetInACircuitToo()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            var servo = sch.AddPart(lib, "servo", new GridPoint(0, 0));
            Assert.Empty(CircuitCompiler.Compile(sch, lib).ToleranceDraws);
            servo.Parameters["variant"] = "klon";
            var draw = CircuitCompiler.Compile(sch, lib).ToleranceDraws[servo.RefDes].Single(d => d.Key == "istall");
            Assert.InRange(draw.Actual / draw.Nominal, 0.65, 1.35);
            Assert.NotEqual(draw.Nominal, draw.Actual);
            Assert.Equal(draw.Actual, ToleranceModel.Preview(sch, lib, servo, null).Single(d => d.Key == "istall").Actual);
        }

        /// <summary>
        /// The middle of two equal ±5 % resistors on 5 V spreads by V/4·√2·σ, σ the band's own: a normal of half the band,
        /// held at its ends (0.4797 of the band).
        /// </summary>
        [Fact]
        public void AMonteCarloSpreadsAsTheResistorsDo()
        {
            using var s = new ApiSession();
            Divider(s);
            var r = Ok(s, "circuit.monte_carlo", "{\"net\":\"OUT\",\"runs\":1500,\"seed\":3,\"duration\":0.0002}");
            double sigma = (double)r["sigma"]!, expected = 5.0 / 4 * Math.Sqrt(2) * 0.05 * 0.4797;
            _out.WriteLine($"nominal {(double)r["nominal"]!:F5} V, mean {(double)r["mean"]!:F5} V, σ {sigma * 1e3:F2} mV, {expected * 1e3:F2} mV expected");
            Assert.Equal(2.5, (double)r["nominal"]!, 5);
            Assert.InRange((double)r["mean"]!, 2.5 - 4 * expected / Math.Sqrt(1500), 2.5 + 4 * expected / Math.Sqrt(1500));
            Assert.InRange(sigma, expected * 0.93, expected * 1.07);
            Assert.Equal(1500, ((JsonArray)r["values"]!).Count);
            Assert.Equal(1500, ((JsonArray)r["histogram"]!["counts"]!).Sum(c => (int)c!));
            Assert.Empty((JsonArray)r["failed"]!);
            Assert.Contains("OUT", Error(s, "circuit.monte_carlo", "{\"net\":\"OUTT\"}"));
            Assert.Contains("rms", Error(s, "circuit.monte_carlo", "{\"net\":\"OUT\",\"metric\":\"median\"}"));
            Assert.Contains("from", Error(s, "circuit.monte_carlo", "{\"net\":\"OUT\",\"duration\":0.01,\"from\":0.02}"));
        }
    }
}
