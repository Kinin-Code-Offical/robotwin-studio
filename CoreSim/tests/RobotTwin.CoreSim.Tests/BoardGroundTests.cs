using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Esp32;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kart-topragi] A board knows only its own ground. Its program goes the same way whatever the circuit's ground is held at against it,
    /// and with its ground wire forgotten it has no supply.
    /// </summary>
    public class BoardGroundTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public BoardGroundTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args.Replace('\'', '"') + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>A button and a lamp at an Uno fed at its 5V pin; the supply's minus is <paramref name="shift"/> volts above the circuit's ground.</summary>
        private static ApiSession Uno(double shift, bool grounded = true)
        {
            var s = new ApiSession();
            Ok(s, "circuit.new");
            string at = FormattableString.Invariant($"{shift}");
            Ok(s, "circuit.edit", "{'ops':[{'op':'add_part','part':'arduino-uno','ref':'U1','params':{'usb':false}},{'op':'add_part','part':'button','ref':'S1','params':{'bounce':0}},"
                + "{'op':'add_part','part':'dc-source','ref':'V1','params':{'voltage':5}},{'op':'add_part','part':'dc-source','ref':'V2','params':{'voltage':" + at + "}},{'op':'add_part','part':'ground','ref':'G1'},"
                + "{'op':'add_part','part':'resistor','ref':'R1','params':{'resistance':10000}},"
                + "{'op':'connect','a':'V2.-','b':'G1.GND'},{'op':'connect','a':'V2.+','b':'V1.-'},{'op':'connect','a':'V1.+','b':'U1.5V'},"
                + (grounded ? "{'op':'connect','a':'U1.GND','b':'V1.-'}," : "")
                + "{'op':'connect','a':'U1.D5','b':'R1.A'},{'op':'connect','a':'R1.B','b':'V1.-'},"
                + "{'op':'connect','a':'S1.A','b':'U1.D2'},{'op':'connect','a':'S1.B','b':'V1.-'}]}");
            string hex = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "button-count.hex"));
            Ok(s, "circuit.edit", "{'ops':[{'op':'firmware','board':'U1','file_name':'button-count.hex','hex':" + JsonSerializer.Serialize(hex) + "}]}");
            Ok(s, "circuit.run");
            Ok(s, "sim.step", "{'dt':0.01,'steps':5}");
            for (int i = 0; i < 3; i++)
                foreach (string down in new[] { "true", "false" })
                    Ok(s, "sim.step", "{'dt':0.01,'steps':5,'actions':[{'method':'control.set','params':{'id':'S1','value':" + down + "}}]}");
            return s;
        }

        [Fact]
        public void ItsProgramDoesNotKnowWhereTheCircuitsGroundStands()
        {
            var told = new List<string>();
            foreach (double shift in new[] { 0.0, 7.3, -11.0, -2.5 })
            {
                using var s = Uno(shift);
                var mcu = s.Runner!.Boards.Single().Avr!;
                told.Add((string?)Ok(s, "serial.read")["U1"] + "|" + (string?)Ok(s, "sim.status")["boards"]![0]!["power"] + "|" + mcu.InBrownOut);
                _out.WriteLine(FormattableString.Invariant($"{shift} V: ") + told[^1].Replace("\n", " "));
            }

            Assert.Contains("|on|False", told[0], StringComparison.Ordinal);
            Assert.All(told, t => Assert.Equal(told[0], t));
        }

        /// <summary>5 V at its line and no wire at its ground: it is off, and says so.</summary>
        [Fact]
        public void ABoardWithoutAGroundWireIsOff()
        {
            using var s = Uno(0, grounded: false);
            var found = Ok(s, "circuit.diagnose")["findings"]!.AsArray();
            foreach (var f in found) _out.WriteLine(f!["severity"] + " " + f["code"] + ": " + f["title"] + " | " + f["detail"] + " | " + f["suggestion"]);
            Assert.Equal("U1: ground wire missing", (string?)Assert.Single(found, f => (string)f!["code"]! == "GROUND_OPEN")!["title"]);
            Assert.DoesNotContain(found, f => (string)f!["code"]! == "PIN_BELOW_GROUND");
            Assert.Equal("off", (string?)Ok(s, "sim.status")["boards"]![0]!["power"]);
            Assert.True(s.Runner!.Boards.Single().Avr!.Mcu.HoldReset);
        }

        /// <summary>Every part with a chip, fed and grounded, and fed only: the wire that is missing is told from the drawing.</summary>
        [Fact]
        public void EveryPartWithoutItsGroundIsTold()
        {
            int parts = 0;
            var wrong = new List<string>();
            foreach (var preset in Lib.Presets)
            {
                var pins = Lib.Get(preset.PartId).Pins.Select(p => p.Name).ToList();
                var bare = new Schematic();
                bare.AddPart(Lib, preset.Id, new GridPoint(0, 0));
                if (CircuitCompiler.Compile(bare, Lib).DevicesOf(bare.Parts[0].RefDes).OfType<SubstrateDiode>().FirstOrDefault() is not { } chip) continue;
                parts++;
                foreach (bool grounded in new[] { true, false })
                {
                    var sch = new Schematic();
                    var part = sch.AddPart(Lib, preset.Id, new GridPoint(0, 0));
                    if (pins.Contains("5V") && pins.Contains("VIN") || Lib.Get(preset.PartId).Parameters.Any(p => p.Key == "usb")) part.Parameters["usb"] = "false";
                    var source = sch.AddPart(Lib, "dc-source", new GridPoint(40, 0));
                    var ground = sch.AddPart(Lib, "ground", new GridPoint(40, 20));
                    ToleranceAndSourceTests.Tie(sch, source, "+", "FEED");
                    ToleranceAndSourceTests.Tie(sch, part, chip.SupplyPin, "FEED");
                    ToleranceAndSourceTests.Tie(sch, source, "-", "GND");
                    ToleranceAndSourceTests.Tie(sch, ground, "GND", "GND");
                    if (grounded) ToleranceAndSourceTests.Tie(sch, part, chip.GroundPin, "GND");
                    bool told = CircuitDiagnostics.Analyze(sch, Lib).Any(d => d.Code == "GROUND_OPEN" && d.Parts.Contains(part.RefDes));
                    if (told == grounded) wrong.Add(preset.Id + (grounded ? " is grounded" : " is not told"));
                }
            }

            _out.WriteLine(parts + " parts");
            Assert.True(parts > 80, parts + " parts");
            Assert.True(wrong.Count == 0, string.Join(", ", wrong));
        }

        public static IEnumerable<object[]> Names() => CircuitExamples.Names.Select(n => new object[] { n });

        /// <summary>A ready circuit whose ground symbols and labels are a net of their own, held <paramref name="volts"/> above the circuit's ground.</summary>
        private static CircuitRunner Shifted(string name, double volts)
        {
            const string low = "LOW";
            var sch = CircuitExamples.Build(name, Lib)!;
            foreach (var g in sch.Parts.Where(p => p.PartId == "ground").ToList())
            {
                (g.PartId, g.PresetId, g.Rotation) = ("power-rail", "rail-5v", (g.Rotation + 180) % 360);   // its pin is at the symbol's other end
                g.Parameters["net"] = low;
            }

            foreach (var label in sch.Labels.Where(l => l.Name == "GND")) label.Name = low;
            var source = sch.AddPart(Lib, "dc-source", new GridPoint(900, 900));
            source.Parameters["voltage"] = FormattableString.Invariant($"{volts}");
            source.Parameters["rs"] = "0.000001";
            var ground = sch.AddPart(Lib, "ground", new GridPoint(900, 940));
            ToleranceAndSourceTests.Tie(sch, source, "+", low);
            ToleranceAndSourceTests.Tie(sch, source, "-", "GND");
            ToleranceAndSourceTests.Tie(sch, ground, "GND", "GND");
            var options = new RunnerOptions { Esp32Builder = Esp32SketchCache.Builder(), Rp2040Builder = Esp32SketchCache.Builder(target: "rp2040") };
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "Studio", "RobotWin.Studio", "Firmware");
                if (!Directory.Exists(candidate)) continue;
                options.FirmwareSearchPath.Add(candidate);
                break;
            }

            return new CircuitRunner(sch, null, options);
        }

        /// <summary>Every ready circuit with its program: the same voltages, the same words and the same events eleven volts under the circuit's ground.</summary>
        [Theory]
        [MemberData(nameof(Names))]
        public void AReadyCircuitRunsTheSameWhereverItsGroundStands(string name)
        {
            var (at, under) = (Shifted(name, 0), Shifted(name, -11));
            var wrong = new List<string>();
            for (int k = 0; k < 10; k++)
            {
                for (int i = 0; i < 5; i++)
                {
                    at.Step(0.01);
                    under.Step(0.01);
                }

                var (a, b) = (Volts(at), Volts(under));
                Assert.True(a.Count > 1);
                wrong.AddRange(a.Where(p => Math.Abs(p.Value - b[p.Key]) > 0.02).Select(p => FormattableString.Invariant($"{p.Key} {p.Value:F3} V and {b[p.Key]:F3} V at {(k + 1) * 50} ms")));
            }

            Assert.True(wrong.Count == 0, name + ": " + string.Join(", ", wrong.Take(8)));
            Assert.Equal(at.ReadSerial(null, false), under.ReadSerial(null, false));
            Assert.Equal(at.DrainEvents().Select(e => e.Code), under.DrainEvents().Select(e => e.Code));

            // of the pins something is wired to, against the net that was the ground
            static Dictionary<string, double> Volts(CircuitRunner r)
            {
                var c = r.Compiled!;
                double low = r.Simulator!.NodeVoltage(c.NodeByNet["LOW"]);
                return c.Netlist.Nets.Where(n => n.Connections.Count > 1 && !n.IsGround).SelectMany(n => n.Connections)
                    .ToDictionary(x => x.RefDes + "." + x.Pin, x => c.PinVoltage(r.Simulator, x.RefDes, x.Pin) - low);
            }
        }
    }
}
