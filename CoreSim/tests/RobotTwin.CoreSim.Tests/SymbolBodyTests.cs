using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[sembol-govde] A box with pins: each stands outside the box, straight across from its side.</summary>
    public class SymbolBodyTests
    {
        private static readonly PartLibrary Lib = PartLibrary.Default;
        private readonly ITestOutputHelper _out;

        public SymbolBodyTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void EveryPinOfABoxStandsAcrossFromItsSide()
        {
            var wrong = new List<string>();
            int seen = 0;
            foreach (var def in Lib.Parts.Where(d => d.Symbol is SymbolKind.Module or SymbolKind.Board or SymbolKind.Connector or SymbolKind.Servo && d.Pins.Count > 0))
            {
                seen++;
                foreach (var p in def.Pins)
                {
                    double x = Math.Abs(p.X) - def.HalfWidth, y = Math.Abs(p.Y) - def.HalfHeight;
                    if (x < -1e-9 && y < -1e-9) wrong.Add($"{def.Id}.{p.Name} ({p.X}, {p.Y}) lies inside ±{def.HalfWidth} × ±{def.HalfHeight}");
                    else if (x > 1e-9 && y > 1e-9) wrong.Add($"{def.Id}.{p.Name} ({p.X}, {p.Y}) hangs off the corner of ±{def.HalfWidth} × ±{def.HalfHeight}");
                }
            }

            foreach (string w in wrong) _out.WriteLine(w);
            Assert.True(seen > 20);
            Assert.Empty(wrong);
        }

        private static readonly (string Part, string Pin, double X, double Y)[] Moved =
        {
            ("compressor", "L", -2, -5), ("compressor", "N", 2, -5), ("hydraulic-unit", "L", -2, -5), ("hydraulic-unit", "N", 2, -5),
            ("plc", "GND", 0, 8), ("modbus-io", "GND", 0, 8), ("modbus-io", "RX", -2, 8), ("modbus-io", "TX", 2, 8)
        };

        private static string? NetOf(Schematic doc, string part, string pin) => doc.BuildNetlist(Lib).NetOf(part, pin)?.Name;

        /// <summary>A circuit saved when the pins stood elsewhere keeps its connections: wires, labels and supply signs at the old place, however the part is turned.</summary>
        [Theory]
        [InlineData(0, false)]
        [InlineData(90, false)]
        [InlineData(180, true)]
        [InlineData(270, true)]
        public void ACircuitDrawnBeforeKeepsItsConnections(int turn, bool mirrored)
        {
            foreach (var (id, pin, x, y) in Moved)
                foreach (string how in new[] { "wire", "wire from outside", "two wires", "label", "supply sign", "resistor" })
                {
                    var doc = new Schematic();
                    var part = new SchematicPart { Uid = "u1", RefDes = "X1", PartId = id, Position = new GridPoint(40, 40), Rotation = turn, Mirror = mirrored };
                    doc.Parts.Add(part);
                    var was = part.Transform(x, y);
                    var def = Lib.Find(id)!.Pins.First(p => p.Name == pin);
                    var now = part.Transform(def.X, def.Y);
                    Assert.NotEqual(was, now);
                    var far = part.Transform(x + 30, y);
                    var beyond = part.Transform(x, y > 0 ? y + 30 : y - 30);
                    string? want = "SIGNAL";
                    switch (how)
                    {
                        case "wire":
                            doc.Wires.Add(new SchematicWire { Points = { far, was } });
                            doc.Labels.Add(new NetLabel { Name = "SIGNAL", Position = far });
                            break;
                        case "wire from outside":
                            doc.Wires.Add(new SchematicWire { Points = { was, beyond } });
                            doc.Labels.Add(new NetLabel { Name = "SIGNAL", Position = beyond });
                            break;
                        case "two wires":
                            doc.Wires.Add(new SchematicWire { Points = { was, far } });
                            doc.Wires.Add(new SchematicWire { Points = { part.Transform(x - 30, y), was } });
                            doc.Labels.Add(new NetLabel { Name = "SIGNAL", Position = part.Transform(x - 30, y) });
                            break;
                        case "label":
                            doc.Labels.Add(new NetLabel { Name = "SIGNAL", Position = was });
                            break;
                        case "supply sign":
                            var sign = Lib.Parts.First(d => d.NetName == "GND" && d.Pins.Count == 1);
                            var at = new SchematicPart { Uid = "u2", RefDes = "GND1", PartId = sign.Id, Position = new GridPoint(0, 0) };
                            var tip = at.Transform(sign.Pins[0].X, sign.Pins[0].Y);
                            at.Position = new GridPoint(was.X - tip.X, was.Y - tip.Y);
                            doc.Parts.Add(at);
                            want = "GND";
                            break;
                        default:
                            var r = Lib.Find("resistor")!;
                            var body = new SchematicPart { Uid = "u3", RefDes = "R1", PartId = r.Id, Position = new GridPoint(0, 0) };
                            var foot = body.Transform(r.Pins[0].X, r.Pins[0].Y);
                            body.Position = new GridPoint(was.X - foot.X, was.Y - foot.Y);
                            doc.Parts.Add(body);
                            doc.Labels.Add(new NetLabel { Name = "SIGNAL", Position = was });
                            break;
                    }

                    var read = Schematic.FromJson(doc.ToJson());
                    Assert.True(NetOf(read, "X1", pin) == want, $"{id}.{pin}, {how}, {turn}°: {NetOf(read, "X1", pin)}");
                    if (how == "resistor") Assert.Equal(want, NetOf(read, "R1", Lib.Find("resistor")!.Pins[0].Name));
                    string once = read.ToJson();
                    Assert.Equal(once, Schematic.FromJson(once).ToJson());   // read again: nothing more to do
                }
        }
    }
}
