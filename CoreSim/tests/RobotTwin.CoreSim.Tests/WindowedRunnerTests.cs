using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Instruments;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[devre-kosucu] What a host with a window puts on a circuit's or a vehicle's run, and that the run without it stays the same.</summary>
    public class WindowedRunnerTests
    {
        private static Schematic Divider(PartLibrary lib)
        {
            var sch = new Schematic();
            void Part(string preset, int x, string a, string na, string b, string nb)
            {
                var p = sch.AddPart(lib, preset, new GridPoint(x, 0));
                VehicleTemplates.Tie(sch, lib, p, a, na);
                VehicleTemplates.Tie(sch, lib, p, b, nb);
            }

            Part("bat-9v", 0, "+", "VCC", "-", "GND");
            Part("res-470", 20, "A", "VCC", "B", "MID");
            Part("res-470", 40, "A", "MID", "B", "GND");
            return sch;
        }

        [Fact]
        public void TheHostsInstrumentsAreInTheCircuitBeforeItIsSolvedAndHearEveryStep()
        {
            var lib = PartLibrary.Default;
            Multimeter? meter = null;
            var times = new List<double>();
            using var plain = new CircuitRunner(Divider(lib), null, new RunnerOptions());
            using var run = new CircuitRunner(Divider(lib), null, new RunnerOptions
            {
                Instruments = c => (meter = c.Circuit.Add(new Multimeter("~DMM", -1, -1) { Mode = MultimeterMode.DcVoltage })).Connect(c.NodeByNet["MID"], c.NodeByNet["GND"], MultimeterJack.VoltOhm)
            });
            run.Substepped += times.Add;
            for (int i = 0; i < 20 && !meter!.Reading.Valid; i++) run.Step(0.25);   // the meter counts for a while before it shows a number
            plain.Step(run.Time);
            Assert.Contains(meter!, run.Compiled!.Circuit.Devices);
            double mid = run.Simulator!.NodeVoltage(run.Compiled.NodeByNet["MID"]);
            Assert.InRange(meter!.Reading.Value, mid * 0.99, mid * 1.01);
            Assert.InRange(mid, 4, 5);
            // a meter's 10 MΩ across one of two 470 Ω: a forty-thousandth less
            Assert.InRange(1 - mid / plain.Simulator!.NodeVoltage(plain.Compiled!.NodeByNet["MID"]), 1e-5, 1e-4);
            Assert.True(times.Count > 0 && times.SequenceEqual(times.OrderBy(t => t)), "the steps are heard in order");
            Assert.Equal(run.Time, times[^1], 9);
        }

        [Fact]
        public void AVehicleOnAReadyArenaIsAsWarmAsItsRoom()
        {
            var lib = PartLibrary.Default;
            using var warm = new VehicleRunner(VehicleTemplates.LineFollower(lib), null, new RunnerOptions { AmbientC = 40 });
            using var usual = new VehicleRunner(VehicleTemplates.LineFollower(lib), null, new RunnerOptions());
            Assert.Equal(40, warm.Simulator!.Options.AmbientTempC);
            Assert.Equal(25, usual.Simulator!.Options.AmbientTempC);
        }

        /// <summary>A board's sketch of several files reaches its builder whole, as a world's does.</summary>
        [Fact]
        public void ASketchOfSeveralFilesIsBuiltWhole()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            var board = sch.AddPart(lib, "esp32-devkit-v1", new GridPoint(0, 0));
            board.Parameters["firmware"] = "project";
            var package = new ProjectPackage { Schematic = sch };
            var code = new FirmwareSource { BoardRefDes = board.RefDes, Target = "esp32-hal", Source = "#include \"extra.h\"\nvoid setup() {}\nvoid loop() {}\n" };
            code.Files.Add(new FirmwareFile { Path = "extra.h", Content = "int kept = 1;\n" });
            package.Firmware.Add(code);
            string? asked = null;
            using var run = new CircuitRunner(sch, package, new RunnerOptions { Esp32Builder = s => { asked = s; return null; } });
            Assert.Contains("int kept = 1;", asked);
        }

        [Fact]
        public void AVehiclesRoomIsSetThroughTheApi()
        {
            var package = new ProjectPackage { Schematic = VehicleTemplates.LineFollower(PartLibrary.Default) };
            using var session = new ApiSession(new ApiHostOptions());
            var loaded = (JsonObject)session.Call("world.load", new JsonObject { ["project_data"] = Convert.ToBase64String(package.ToBytes()), ["ambient"] = 40 })!;
            Assert.DoesNotContain("ambient", loaded.ToJsonString());
            Assert.Equal(40, session.Runner!.Simulator!.Options.AmbientTempC);
        }
    }
}
