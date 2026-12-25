using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [telli-sema] Circuits drawn with wires, as the app draws them, edited through the API. What joins the pins is the judge: a part
    /// that is moved or turned stays on its nets, one that is taken out takes only its own pins along, a pin that is disconnected is
    /// alone, and two pins that are connected join their two nets and nothing else; or the edit is refused and the draft is as it was.
    /// </summary>
    public class ApiWiredCircuitTests
    {
        private readonly ITestOutputHelper _out;

        public ApiWiredCircuitTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, JsonObject? p = null) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p ?? new JsonObject() }.ToJsonString())!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, JsonObject? p = null)
        {
            var r = Send(s, method, p);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonObject Edit(ApiSession s, params JsonObject[] ops) => Send(s, "circuit.edit", new JsonObject { ["ops"] = new JsonArray(ops.Cast<JsonNode>().ToArray()) });

        private static readonly string[] Kinds = { "resistor", "resistor", "led5-red", "capacitor", "bat-9v", "npn", "opamp", "gnd", "rail-5v", "switch" };

        /// <summary>
        /// A circuit drawn at random: parts apart from each other, wires from pin to pin with corners, some with a label on a corner or on
        /// a pin, unused pins flagged; every third one has a sub-sheet, at the same places, joined to the root by a sheet pin and by names.
        /// </summary>
        internal static Schematic Drawn(Random r, PartLibrary lib)
        {
            var doc = new Schematic { Title = "drawn" };
            string? sub = r.Next(3) == 0 ? "sheet-" + r.Next(1000) : null;
            if (sub != null) doc.Sheets.Add(new SchematicSheet { Uid = sub, Name = "Sub", Position = new GridPoint(90, 0), Pins = { new SheetPin { Name = "IO", Position = new GridPoint(90, 3) } } });
            foreach (string? sheet in sub == null ? new string?[] { null } : new[] { null, sub })
            {
                int n = 4 + r.Next(sub == null ? 7 : 4);
                for (int i = 0; i < n; i++)
                {
                    var part = doc.AddPart(lib, Kinds[r.Next(Kinds.Length)], new GridPoint(i % 4 * 18 + r.Next(4), i / 4 * 18 + r.Next(4)), 90 * r.Next(4));
                    part.Sheet = sheet;
                }

                var pins = doc.PinPositions(lib).Where(x => x.Part.Sheet == sheet).Select(x => x.Position).ToList();
                if (sub != null && sheet == null) pins.Add(doc.Sheets[0].Pins[0].Position);
                for (int k = 3 + r.Next(8); k > 0; k--)
                {
                    GridPoint a = pins[r.Next(pins.Count)], b = pins[r.Next(pins.Count)];
                    if (a.Equals(b)) continue;
                    var w = new SchematicWire { Points = { a }, Sheet = sheet };
                    w.Points.AddRange(SchematicEditing.Route(a, b, WireMode.Orthogonal, r.Next(2) == 0));
                    doc.Wires.Add(w);
                    if (r.Next(3) == 0)
                        doc.Labels.Add(new NetLabel
                        {
                            Name = new[] { "5V", "SIG", "N1", "A", "IO" }[r.Next(5)], Position = w.Points[r.Next(w.Points.Count)], Sheet = sheet,
                            Global = sheet != null && r.Next(3) == 0, Hierarchical = false
                        });
                    if (sheet != null && r.Next(3) == 0) doc.Labels.Add(new NetLabel { Name = "IO", Position = a, Sheet = sheet, Hierarchical = true });
                }

                foreach (var p in pins)
                    if (r.Next(6) == 0 && SchematicEditing.WiresThrough(doc, p, sheet).Count == 0 && doc.Labels.All(l => l.Sheet != sheet || !l.Position.Equals(p)))
                        doc.NoConnects.Add(new NoConnectFlag { Position = p, Sheet = sheet });
            }

            return doc;
        }

        /// <summary>Which pins are joined, as the draft's netlist says: each group in order, the lone pins too.</summary>
        private static List<string> Joined(JsonNode draft, Func<string, bool>? keep = null)
        {
            var groups = ((JsonArray)draft["nets"]!).Select(n => ((JsonArray)n!["pins"]!).Select(x => (string)x!)).Concat(((JsonArray)draft["unconnected"]!).Select(x => new[] { (string)x! }.AsEnumerable()));
            return groups.Select(g => g.Where(p => keep == null || keep(p)).OrderBy(p => p, StringComparer.Ordinal).ToList()).Where(g => g.Count > 0)
                .Select(g => string.Join(" ", g)).OrderBy(g => g, StringComparer.Ordinal).ToList();
        }

        private static List<string> Pins(JsonNode draft) => Joined(draft).SelectMany(g => g.Split(' ')).ToList();

        /// <summary>
        /// Random edits of random drawings. (Before: of 300 moves 142 cut or joined nets without a word, of 300 turns 103, of 150 pins to
        /// be set free 102 stayed on their net, and a wired 5 V was joined to another named net.)
        /// </summary>
        [Fact]
        public void AnEditOfADrawnCircuitDoesWhatItSaysAndNothingElse()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rw-telli-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var lib = PartLibrary.Default;
            var tally = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var first = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var wrong = new List<string>();
            void Count(string what, string? example = null)
            {
                tally[what] = tally.TryGetValue(what, out int c) ? c + 1 : 1;
                if (example != null && !first.ContainsKey(what)) first[what] = example;
                if (what.Contains("WRONG") || what.Contains("SHORT")) wrong.Add(what + " " + example);
            }

            try
            {
                for (int seed = 1; seed <= 150 * Math.Max(1, Scale); seed++)
                {
                    var r = new Random(seed);
                    var doc = Drawn(r, lib);
                    string file = Path.Combine(dir, "d.rwproj");
                    new ProjectPackage().WithSchematic(doc).Save(file);
                    var symbols = new HashSet<string>(doc.Parts.Where(p => lib.Find(p.PartId)!.Symbol is SymbolKind.Ground or SymbolKind.PowerRail).Select(p => p.RefDes));
                    for (int t = 0; t < 8; t++)
                    {
                        using var s = new ApiSession();
                        var before = Ok(s, "circuit.open", new JsonObject { ["path"] = file });
                        var was = Joined(before);
                        var refs = ((JsonArray)before["parts"]!).Select(p => (string)p!["ref"]!).ToList();
                        var pins = Pins(before);
                        if (pins.Count == 0) break;   // nothing but symbols
                        string who = refs[r.Next(refs.Count)], pin = pins[r.Next(pins.Count)], other = pins[r.Next(pins.Count)];
                        var part = doc.FindPart(who)!;
                        if (t % 5 == 2 && symbols.Contains(who)) continue;   // what a ground or power symbol joined by its name goes with it
                        var named = ((JsonArray)before["nets"]!).ToDictionary(n => (string)n!["name"]!, n => ((JsonArray)n!["pins"]!).Select(x => (string)x!).ToList());
                        string? NetOf(string p) => named.FirstOrDefault(kv => kv.Value.Contains(p)).Key;
                        bool Own(string? net) => net != null && !System.Text.RegularExpressions.Regex.IsMatch(net, @"^(/.*/)?N\d+$") && !net.Contains('.');
                        JsonObject op;
                        List<string> want;
                        bool shorts = false;
                        string kind;
                        switch (t % 5)
                        {
                            case 0:
                                (kind, op, want) = ("move", new JsonObject { ["op"] = "set", ["ref"] = who, ["x"] = part.Position.X + r.Next(-4, 5), ["y"] = part.Position.Y + r.Next(-4, 5) }, was);
                                break;
                            case 1:
                                (kind, op, want) = ("turn", new JsonObject { ["op"] = "set", ["ref"] = who, ["rotation"] = (part.Rotation + 90 * r.Next(1, 4)) % 360 }, was);
                                break;
                            case 2:
                                (kind, op, want) = ("remove", new JsonObject { ["op"] = "remove", ["ref"] = who }, Joined(before, p => !p.StartsWith(who + ".", StringComparison.Ordinal)));
                                break;
                            case 3:
                                (kind, op, want) = ("disconnect", new JsonObject { ["op"] = "disconnect", ["pin"] = pin }, Joined(before, p => p != pin).Append(pin).OrderBy(g => g, StringComparer.Ordinal).ToList());
                                break;
                            default:
                            {
                                if (pin == other) continue;
                                string? na = NetOf(pin), nb = NetOf(other);
                                shorts = Own(na) && Own(nb) && !string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
                                List<string> Group(string p) => was.Select(g => g.Split(' ').ToList()).First(g => g.Contains(p));
                                var one = Group(pin).Union(Group(other)).OrderBy(p => p, StringComparer.Ordinal).ToList();
                                want = was.Where(g => !g.Split(' ').Any(one.Contains)).Append(string.Join(" ", one)).OrderBy(g => g, StringComparer.Ordinal).ToList();
                                (kind, op) = ("connect", new JsonObject { ["op"] = "connect", ["a"] = pin, ["b"] = other });
                                break;
                            }
                        }

                        string text = op.ToJsonString();
                        var a = Edit(s, op);
                        if (a["error"] != null)
                        {
                            Assert.Equal(before.ToJsonString(), Ok(s, "circuit.netlist").ToJsonString());
                            Assert.NotEqual("internal", (string?)a["error"]!["data"]?["reason"]);
                            Count(kind + ": refused" + (shorts ? " (a short)" : ""), "seed " + seed + " " + text + " " + a["error"]!["message"]);
                            continue;
                        }

                        var now = Joined(a["result"]!);
                        if (shorts) Count(kind + ": SHORTED two named nets", "seed " + seed + " " + text + " " + NetOf(pin) + " " + NetOf(other));
                        else if (now.SequenceEqual(want)) Count(kind + ": right");
                        else Count(kind + ": WRONG", "seed " + seed + " " + text + "\n    want " + string.Join(" | ", want.Except(now)) + "\n    now  " + string.Join(" | ", now.Except(want)));
                    }
                }
            }
            finally
            {
                Directory.Delete(dir, true);
            }

            foreach (var kv in tally) _out.WriteLine(kv.Key + " " + kv.Value.ToString(CultureInfo.InvariantCulture) + (first.TryGetValue(kv.Key, out var e) ? "   " + e : ""));
            Assert.True(wrong.Count == 0, wrong.Count + " wrong:\n" + string.Join("\n", wrong.Take(5)));
            // most are done, not refused
            Assert.True(tally["move: right"] > 5 * tally["move: refused"], "moves");
            Assert.True(tally["turn: right"] > 2 * tally["turn: refused"], "turns");
            Assert.True(tally["disconnect: right"] > 20 * tally.GetValueOrDefault("disconnect: refused"), "disconnects");
        }

        /// <summary>How many times over the hunt runs (one-off, longer searches).</summary>
        private static int Scale => int.TryParse(Environment.GetEnvironmentVariable("ROBOTWIN_HUNT"), out int n) ? n : 1;

        // ------------------------------------------------------------- one by one

        private static ApiSession Open(Schematic doc, out JsonNode draft)
        {
            string file = Path.Combine(Path.GetTempPath(), "rw-telli-" + Guid.NewGuid().ToString("N") + ".rwproj");
            new ProjectPackage().WithSchematic(doc).Save(file);
            try
            {
                var s = new ApiSession();
                draft = Ok(s, "circuit.open", new JsonObject { ["path"] = file });
                return s;
            }
            finally
            {
                File.Delete(file);
            }
        }

        private static Schematic SavedOf(ApiSession s)
        {
            string file = Path.Combine(Path.GetTempPath(), "rw-telli-" + Guid.NewGuid().ToString("N") + ".rwproj");
            Ok(s, "circuit.save", new JsonObject { ["path"] = file });
            try
            {
                return ProjectPackage.Load(file).Schematic;
            }
            finally
            {
                File.Delete(file);
            }
        }

        private static GridPoint At(Schematic doc, string pin) => doc.PinPositions(PartLibrary.Default).Single(x => x.Part.RefDes + "." + x.Pin.Name == pin).Position;

        /// <summary>R1 and R2 joined by a wire with a corner; R1's other pin named by a label of a wire's middle, R2's other pin flagged.</summary>
        private static Schematic Two()
        {
            var lib = PartLibrary.Default;
            var doc = new Schematic { Title = "two" };
            doc.AddPart(lib, "resistor", new GridPoint(0, 0));
            doc.AddPart(lib, "resistor", new GridPoint(20, 8));
            doc.AddPart(lib, "led5-red", new GridPoint(-20, 8));
            foreach (var (a, b) in new[] { ("R1.B", "R2.A"), ("R1.A", "D1.A") })
            {
                var w = new SchematicWire { Points = { At(doc, a) } };
                w.Points.AddRange(SchematicEditing.Route(At(doc, a), At(doc, b), WireMode.Orthogonal, false));
                doc.Wires.Add(w);
            }

            doc.Labels.Add(new NetLabel { Name = "5V", Position = doc.Wires[1].Points[1] });
            doc.NoConnects.Add(new NoConnectFlag { Position = At(doc, "R2.B") });
            return doc;
        }

        /// <summary>A moved part's wires, its pin's flag and its net's class label come along.</summary>
        [Fact]
        public void WhatStandsOnAPartsPinsGoesWithIt()
        {
            var doc = Two();
            doc.Labels.Add(new NetLabel { NetClass = "Power", Position = At(doc, "R2.A") });
            using var s = Open(doc, out var before);
            var r = Edit(s, new JsonObject { ["op"] = "set", ["ref"] = "R2", ["x"] = 26, ["y"] = -5 }, new JsonObject { ["op"] = "set", ["ref"] = "R2", ["rotation"] = 90 });
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            Assert.Equal(Joined(before), Joined(r["result"]!));
            var now = SavedOf(s);
            Assert.Equal(At(now, "R2.B"), Assert.Single(now.NoConnects).Position);
            Assert.Empty(SchematicEditing.DanglingEnds(now, PartLibrary.Default, null));
            var classes = now.NetClassDirectives(now.BuildNetlist(PartLibrary.Default));
            Assert.Equal("Power", classes[now.BuildNetlist(PartLibrary.Default).NetOf("R1", "B")!.Name]);
        }

        /// <summary>A pin on a wired net is set free; what met at it stays together, and the net's name and class stay with the rest.</summary>
        [Fact]
        public void APinIsSetFreeOfItsWires()
        {
            var lib = PartLibrary.Default;
            var doc = new Schematic { Title = "star" };
            for (int i = 0; i < 4; i++) doc.AddPart(lib, "resistor", new GridPoint(i * 12, 0));
            // three wires meet on R1.A alone, which also carries the net's name and its class
            var hub = At(doc, "R1.A");
            foreach (var (to, dy) in new[] { ("R2.A", 6.0), ("R3.A", 9.0), ("R4.A", 12.0) })
            {
                var end = At(doc, to);
                doc.Wires.Add(new SchematicWire { Points = { hub, new GridPoint(hub.X, dy), new GridPoint(end.X, dy), end } });
            }

            doc.Labels.Add(new NetLabel { Name = "BUS", Position = hub });
            doc.Labels.Add(new NetLabel { NetClass = "Fast", Position = hub });
            using var s = Open(doc, out var before);
            Assert.Contains("R1.A R2.A R3.A R4.A", Joined(before));
            var r = Edit(s, new JsonObject { ["op"] = "disconnect", ["pin"] = "R1.A" });
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            Assert.Contains("R1.A", ((JsonArray)r["result"]!["unconnected"]!).Select(x => (string)x!));
            var net = ((JsonArray)r["result"]!["nets"]!).Single(n => (string)n!["name"]! == "BUS")!;
            Assert.Equal(new[] { "R2.A", "R3.A", "R4.A" }, ((JsonArray)net["pins"]!).Select(x => (string)x!).OrderBy(x => x, StringComparer.Ordinal));
            var now = SavedOf(s);
            Assert.Equal("Fast", now.NetClassDirectives(now.BuildNetlist(lib))["BUS"]);
        }

        /// <summary>Another part's pin on the very same point cannot be parted from it: it is said, and nothing changes.</summary>
        [Fact]
        public void APinAnotherPartStandsOnIsNotSetFree()
        {
            var lib = PartLibrary.Default;
            var doc = new Schematic { Title = "touch" };
            doc.AddPart(lib, "resistor", new GridPoint(0, 0));
            var span = At(doc, "R1.B") - At(doc, "R1.A");
            doc.AddPart(lib, "resistor", span);
            Assert.Equal(At(doc, "R1.B"), At(doc, "R2.A"));
            using var s = Open(doc, out var before);
            var r = Edit(s, new JsonObject { ["op"] = "disconnect", ["pin"] = "R1.B" });
            Assert.Contains("another part's pin", (string)r["error"]!["message"]!);
            // moved apart they stay one net, by name
            var moved = Edit(s, new JsonObject { ["op"] = "set", ["ref"] = "R2", ["y"] = 10 });
            Assert.True(moved["error"] == null, moved["error"]?.ToJsonString());
            Assert.Equal(Joined(before), Joined(moved["result"]!));
        }

        /// <summary>A named net is known by any of its labels and symbols, not only by a label on the pin itself.</summary>
        [Fact]
        public void TwoNamedNetsAreNotShortedWhereverTheirNamesStand()
        {
            var lib = PartLibrary.Default;
            var doc = Two();   // R1.A and D1.A on 5V, the label on the wire's corner
            var gnd = doc.AddPart(lib, "gnd", new GridPoint(40, 20));
            var from = At(doc, gnd.RefDes + "." + lib.Find(gnd.PartId)!.Pins[0].Name);
            var cathode = At(doc, "D1.K");
            doc.Wires.Add(new SchematicWire { Points = { from, new GridPoint(from.X, 30), new GridPoint(cathode.X, 30), cathode } });
            using var s = Open(doc, out var before);
            Assert.Contains(((JsonArray)before["nets"]!), n => (string)n!["name"]! == "GND" && n["pins"]!.ToJsonString().Contains("D1.K"));
            foreach (var op in new[]
            {
                new JsonObject { ["op"] = "connect", ["a"] = "R1.A", ["b"] = "D1.K" },
                new JsonObject { ["op"] = "net", ["pin"] = "R1.A", ["name"] = "GND" },
                new JsonObject { ["op"] = "net", ["pin"] = "D1.K", ["name"] = "3V3" }
            })
                Assert.Equal("net_conflict", (string)Edit(s, op)["error"]!["data"]!["reason"]!);

            // and one that has no name joins either
            var r = Edit(s, new JsonObject { ["op"] = "connect", ["a"] = "R1.B", ["b"] = "D1.K" });
            Assert.Equal("GND", (string)((JsonArray)r["result"]!["results"]!)[0]!);
            Assert.Contains(((JsonArray)r["result"]!["nets"]!), n => (string)n!["name"]! == "GND" && ((JsonArray)n["pins"]!).Count == 3);
        }

        /// <summary>Taking a part out leaves the name of a net its wire still carries.</summary>
        [Fact]
        public void ANameAWireCarriesStaysWhenThePartItStoodOnGoes()
        {
            var doc = Two();
            doc.Labels[0].Position = At(doc, "R1.A");   // the name on R1's own pin, where the wire from D1 ends
            var other = doc.AddPart(PartLibrary.Default, "resistor", new GridPoint(0, 40));
            doc.Labels.Add(new NetLabel { Name = "5V", Position = At(doc, other.RefDes + ".A") });
            using var s = Open(doc, out var before);
            var r = Edit(s, new JsonObject { ["op"] = "remove", ["ref"] = "R1" });
            Assert.Contains("D1.A R3.A", Joined(r["result"]!));
        }

        /// <summary>Two wires that crossed on a pin were one net by it; they stay one when its part goes.</summary>
        [Fact]
        public void WiresThatCrossedOnAPinStayJoinedWhenItsPartGoes()
        {
            var doc = new Schematic { Title = "cross" };
            for (int i = 0; i < 5; i++) doc.AddPart(PartLibrary.Default, "resistor", new GridPoint(20 * i, 20 * i));
            var on = At(doc, "R1.A");
            void Wire(string to, GridPoint from) => doc.Wires.Add(new SchematicWire { Points = { from, new GridPoint(2 * on.X - from.X, 2 * on.Y - from.Y), new GridPoint(2 * on.X - from.X, At(doc, to).Y), At(doc, to) } });
            Wire("R2.A", on + new GridPoint(-5, 0));
            Wire("R3.A", on + new GridPoint(0, -5));
            using var s = Open(doc, out var before);
            Assert.Contains("R1.A R2.A R3.A", Joined(before));
            var r = Edit(s, new JsonObject { ["op"] = "remove", ["ref"] = "R1" });
            Assert.Contains("R2.A R3.A", Joined(r["result"]!));
        }

        /// <summary>What is left of a parted wire stays on its sheet, in its group, and a bus stays a bus.</summary>
        [Fact]
        public void WhatIsLeftOfAPartedWireStaysOnItsSheet()
        {
            foreach (bool bus in new[] { false, true })
            {
                var doc = new Schematic();
                doc.Sheets.Add(new SchematicSheet { Uid = "sub" });
                SchematicWire Wire() => new SchematicWire { Sheet = "sub", Group = "g", Bus = bus, Points = { new GridPoint(0, 0), new GridPoint(10, 0), new GridPoint(10, 10), new GridPoint(20, 10) } };
                var w = Wire();
                doc.Wires.Add(w);
                SchematicEditing.BreakWire(doc, w, new GridPoint(5, 0));
                Assert.Equal(2, doc.Wires.Count);
                Assert.All(doc.Wires, x => Assert.Equal(("sub", "g", bus), (x.Sheet, x.Group, x.Bus)));

                doc.Wires.Clear();
                doc.Wires.Add(w = Wire());
                Assert.True(SchematicEditing.DeleteSegment(doc, w, 1));
                Assert.Equal(2, doc.Wires.Count);
                Assert.All(doc.Wires, x => Assert.Equal(("sub", "g", bus), (x.Sheet, x.Group, x.Bus)));
            }
        }
    }
}
