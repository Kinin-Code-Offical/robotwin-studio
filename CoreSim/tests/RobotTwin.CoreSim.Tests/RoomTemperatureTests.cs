using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [oda-isisi] A thermometer that was given no temperature of its own is as warm as the room its run is in: on a bench, on a
    /// vehicle and on a board in a world. An LM35, a TMP36 and a thermistor said 25 °C in a room at 0 °C and at 40.
    /// </summary>
    public class RoomTemperatureTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public RoomTemperatureTests(ITestOutputHelper output) => _out = output;

        /// <summary>The three on 5 V, the thermistor over 10 kΩ, on <paramref name="sch"/>.</summary>
        private static (SchematicPart Lm35, SchematicPart Tmp36, SchematicPart Ntc) Laid(Schematic sch)
        {
            var (v, g) = (sch.AddPart(Lib, "dc-source", new GridPoint(200, 0)), sch.AddPart(Lib, "ground", new GridPoint(200, 20)));
            v.Parameters["voltage"] = "5";
            var (lm, tmp, ntc) = (sch.AddPart(Lib, "lm35", new GridPoint(220, 0)), sch.AddPart(Lib, "tmp36", new GridPoint(240, 0)), sch.AddPart(Lib, "ntc", new GridPoint(260, 0)));
            var r = sch.AddPart(Lib, "resistor", new GridPoint(280, 0));
            r.Parameters["resistance"] = "10k";
            foreach (var (part, pin) in new[] { (v, "+"), (lm, "VCC"), (tmp, "VCC"), (ntc, "A") }) VehicleTemplates.Tie(sch, Lib, part, pin, "T5V");
            foreach (var (part, pin) in new[] { (v, "-"), (g, "GND"), (lm, "GND"), (tmp, "GND"), (r, "B") }) VehicleTemplates.Tie(sch, Lib, part, pin, "GND");
            foreach (var (part, pin) in new[] { (ntc, "B"), (r, "A") }) VehicleTemplates.Tie(sch, Lib, part, pin, "MID");
            return (lm, tmp, ntc);
        }

        /// <summary>What the three tell of the temperature (°C), out of the voltages on their pins.</summary>
        private static (double Lm35, double Tmp36, double Ntc) Told(SimRunner r, string prefix, (SchematicPart Lm35, SchematicPart Tmp36, SchematicPart Ntc) on)
        {
            double V(SchematicPart part, string pin) => r.Simulator.NodeVoltage(r.Compiled.NodeByPin[prefix + part.RefDes + "." + pin]);
            double mid = V(on.Ntc, "B"), ohms = 10e3 * (V(on.Ntc, "A") - mid) / mid;
            return (V(on.Lm35, "OUT") * 100, (V(on.Tmp36, "OUT") - 0.5) * 100, 1 / (1 / 298.15 + Math.Log(ohms / 10e3) / 3950) - 273.15);
        }

        private void All(double expected, (double Lm35, double Tmp36, double Ntc) told, string where, double within = 0.05)
        {
            _out.WriteLine($"{where}, {expected:F1} °C: LM35 {told.Lm35:F2}, TMP36 {told.Tmp36:F2}, NTC {told.Ntc:F2}");
            Assert.InRange(told.Lm35, Math.Max(0, expected) - within, Math.Max(0, expected) + within);   // an LM35 cannot go below its ground
            Assert.InRange(told.Tmp36, expected - within, expected + within);
            Assert.InRange(told.Ntc, expected - within - 0.1, expected + within + 0.1);   // (the resistor under it has a temperature coefficient too)
        }

        [Theory]
        [InlineData(-15.0)]
        [InlineData(0.0)]
        [InlineData(25.0)]
        [InlineData(40.0)]
        public void OnABenchTheyAreAsWarmAsTheRoom(double room)
        {
            var sch = new Schematic();
            var on = Laid(sch);
            using var r = new CircuitRunner(sch, null, new RunnerOptions(), room);
            r.Step(0.02);
            All(room, Told(r, string.Empty, on), "bench");
        }

        [Theory]
        [InlineData(5.0)]
        [InlineData(35.0)]
        public void OnAVehicleTheyAreAsWarmAsItsRoom(double room)
        {
            var sch = VehicleTemplates.ObstacleAvoider(Lib);
            var on = Laid(sch);
            using var r = new VehicleRunner(sch, null, new RunnerOptions { AmbientC = room });
            r.Step(0.02);
            All(room, Told(r, string.Empty, on), "vehicle");
        }

        /// <summary>On a board of a world they are as warm as the board, which starts hot and cools in the air.</summary>
        [Theory]
        [InlineData(5.0, null)]
        [InlineData(20.0, "60")]
        public void OnABoardOfAWorldTheyAreAsWarmAsTheBoard(double air, string? board)
        {
            var sch = new Schematic();
            var on = Laid(sch);
            var w = new WorldDocument();
            w.Environment.AmbientC = air;
            w.Designs.Add(new WorldDesign { Id = "d1", Name = "Thermometers", Package = new ProjectPackage { Schematic = sch } });
            var o = new WorldObject { Id = "b1", Name = "Board", Kind = WorldObjectKind.Board, DesignId = "d1", IsStatic = true };
            if (board != null) o.Parameters["temperature"] = board;
            w.Objects.Add(o);
            using var r = new WorldRunner(w);
            for (int k = 0; k < 2; k++)
            {
                r.Step(k == 0 ? 0.02 : 5);
                double now = r.Physics!.TemperatureOf(o.Id);
                Assert.InRange(now, board == null ? air - 0.01 : 40, board == null ? air + 2 : 60.01);   // (a little by its own parts' heat)
                All(now, Told(r, "b1/", on), "board in a world", 0.1);
            }
        }

        /// <summary>A temperature that was given is kept, and one turned to by hand during the run too.</summary>
        [Fact]
        public void AGivenTemperatureIsKept()
        {
            var sch = new Schematic();
            var on = Laid(sch);
            on.Ntc.Parameters["temperature"] = "70";
            on.Lm35.Parameters["level"] = "0.9";   // its output, 90 °C
            using var r = new CircuitRunner(sch, null, new RunnerOptions(), 10);
            r.Step(0.02);
            var told = Told(r, string.Empty, on);
            _out.WriteLine($"given: LM35 {told.Lm35:F2}, TMP36 {told.Tmp36:F2}, NTC {told.Ntc:F2}");
            Assert.Equal((90.0, 10.0, 70.0), (Math.Round(told.Lm35, 1), Math.Round(told.Tmp36, 1), Math.Round(told.Ntc, 1)));

            using var s = new ApiSession();
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "robotwin-oda-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                var fresh = new Schematic();
                var parts = Laid(fresh);
                string path = System.IO.Path.Combine(dir, "oda.rwproj");
                new ProjectPackage { Schematic = fresh }.Save(path);
                s.Call("circuit.open", new JsonObject { ["path"] = path });
                s.Call("circuit.run", new JsonObject { ["ambient"] = 10 });
                s.Call("sim.step", new JsonObject { ["duration"] = 0.02 });
                All(10, Told(s.Runner!, string.Empty, parts), "API");
                s.Call("control.set", new JsonObject { ["id"] = parts.Tmp36.RefDes, ["value"] = 33.0 });
                s.Call("sim.step", new JsonObject { ["duration"] = 0.5 });
                Assert.Equal((10.0, 33.0), (Math.Round(Told(s.Runner!, string.Empty, parts).Lm35, 1), Math.Round(Told(s.Runner!, string.Empty, parts).Tmp36, 1)));
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        /// <summary>The analyses of a draft have a room of their own, and a thermometer's temperature is still swept.</summary>
        [Fact]
        public void AnAnalysisHasItsOwnRoom()
        {
            var sch = new Schematic();
            var on = Laid(sch);
            var source = sch.Parts.First(p => p.PartId == "dc-source").RefDes;
            using var s = new ApiSession();
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "robotwin-oda-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string path = System.IO.Path.Combine(dir, "oda.rwproj");
                new ProjectPackage { Schematic = sch }.Save(path);
                s.Call("circuit.open", new JsonObject { ["path"] = path });
                double Mid(double degrees) => 5 / (1 + Math.Exp(3950 * (1 / (degrees + 273.15) - 1 / 298.15)));
                foreach (double room in new[] { 0.0, 50.0 })
                {
                    var dc = s.Call("circuit.dc_sweep", new JsonObject { ["source"] = source, ["from"] = 4.0, ["to"] = 5.0, ["points"] = 2, ["nets"] = new JsonArray("MID"), ["ambient"] = room })!;
                    double got = (double)dc["nets"]!["MID"]![1]!;
                    var swept = s.Call("circuit.param_sweep", new JsonObject
                    {
                        ["ref"] = on.Ntc.RefDes, ["param"] = "temperature", ["from"] = 0.0, ["to"] = 100.0, ["points"] = 3, ["nets"] = new JsonArray("MID"), ["ambient"] = room
                    })!["nets"]!["MID"]!.AsArray().Select(x => (double)x!).ToArray();
                    _out.WriteLine($"room {room} °C: divider {got:F3} V (expected {Mid(room):F3}); its temperature swept 0, 50, 100 °C: {string.Join(", ", swept.Select(v => v.ToString("F3")))} V");
                    Assert.Equal(Mid(room), got, 0.01);
                    Assert.Equal(new[] { Mid(0), Mid(50), Mid(100) }, swept, (a, b) => Math.Abs(a - b) < 0.01);
                    var compiled = CircuitCompiler.Compile(sch, Lib, new CompileOptions { AmbientC = room });
                    Assert.Equal(room, compiled.DevicesOf(on.Ntc.RefDes).OfType<Thermistor>().Single().SensedTempC, 6);
                    Assert.Equal(WorldSensing.TemperatureVolts(true, room), compiled.DevicesOf(on.Tmp36.RefDes).OfType<ControlledSource>().Single().Level, 6);
                }
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }
    }
}
