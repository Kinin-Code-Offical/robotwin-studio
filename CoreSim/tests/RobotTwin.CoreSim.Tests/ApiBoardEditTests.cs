using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Pcb;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kart-api] A board's rules, classes, shape, copper and drawings through the API: what pcb.items and pcb.settings tell of random
    /// boards is enough for pcb.edit to build them again, and what is measured is what geometry says.
    /// </summary>
    public class ApiBoardEditTests
    {
        private readonly ITestOutputHelper _out;

        public ApiBoardEditTests(ITestOutputHelper output) => _out = output;

        private static readonly FieldInfo Draft = typeof(ApiSession).GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!;

        /// <summary>A session whose draft is this board, with nothing in its circuit.</summary>
        private static ApiSession With(BoardDocument board)
        {
            var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"kart\"}");
            ((ProjectPackage)Draft.GetValue(s)!).Schematic.Board = board;
            return s;
        }

        private static BoardDocument Of(ApiSession s) => ((ProjectPackage)Draft.GetValue(s)!).Schematic.Board!;

        private static JsonNode Send(ApiSession s, string method, JsonNode args) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!;

        private static JsonNode Ok(ApiSession s, string method, string args = "{}") => Ok(s, method, JsonNode.Parse(args)!);

        private static JsonNode Ok(ApiSession s, string method, JsonNode args)
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonNode Edit(ApiSession s, params string[] ops) => Ok(s, "pcb.edit", "{\"ops\":[" + string.Join(",", ops) + "]}")["results"]!;

        private static string Refused(ApiSession s, string op, string method = "pcb.edit")
        {
            var before = JsonSerializer.Serialize(Of(s));
            var r = Send(s, method, JsonNode.Parse(method == "pcb.edit" ? "{\"ops\":[" + op + "]}" : op)!);
            Assert.True(r["error"] != null, op + " should be refused");
            Assert.Equal(before, JsonSerializer.Serialize(Of(s)));
            string said = (string)r["error"]!["message"]!;
            Assert.DoesNotContain(said, c => "çğışöüÇĞİŞÖÜ".Contains(c));
            return said;
        }

        /// <summary>Two parts with four nets, 60 × 40 mm: R1's pads at the left, R2's at the right.</summary>
        private static BoardDocument Plain()
        {
            var b = new BoardDocument { Width = 60, Height = 40, CornerRadius = 0 };
            foreach (var (name, x, y, a, k) in new[] { ("R1", 10.0, 10.0, "A", "B"), ("R2", 50.0, 10.0, "A", "B"), ("R3", 10.0, 30.0, "C", "GND"), ("R4", 50.0, 30.0, "C", "GND") })
            {
                var c = new BoardComponent { RefDes = name, Value = "10k", FootprintId = "R0805", X = x, Y = y };
                c.PadNets["1"] = a;
                c.PadNets["2"] = k;
                b.Components.Add(c);
            }

            return b;
        }

        private static double D(JsonNode? n) => (double)n!;

        // ------------------------------------------------------------- everything on a board, told and built again

        [Fact]
        public void WhatIsToldOfARandomBoardBuildsItAgain()
        {
            for (int seed = 0; seed < 120; seed++)
            {
                var board = Rich(seed);
                using var from = With(board.Clone());
                var items = (JsonObject)Ok(from, "pcb.items");
                var set = (JsonObject)Ok(from, "pcb.settings");

                var bare = new BoardDocument();
                foreach (var c in board.Clone().Components) bare.Components.Add(c);
                foreach (var c in bare.Components) c.Group = null;
                using var to = With(bare.Clone());
                var ops = Ops(items, set, (JsonArray)Ok(from, "pcb.get")["components"]!);
                for (int i = 0; i < ops.Count; i += 500) Ok(to, "pcb.edit", new JsonObject { ["ops"] = new JsonArray(ops.Skip(i).Take(500).ToArray()) });

                // told alike, and alike in the program itself and in the files a fab gets
                string said = "board " + seed;
                Assert.Equal(items.ToJsonString(), Ok(to, "pcb.items").ToJsonString());
                Assert.Equal(set.ToJsonString(), Ok(to, "pcb.settings").ToJsonString());
                Assert.Equal(Ok(from, "pcb.report").ToJsonString(), Ok(to, "pcb.report").ToJsonString());
                string a = Text(Of(from)), b = Text(Of(to));
                int at = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(i => a[i] != b[i], -1);
                Assert.True(a == b, said + ": …" + a.Substring(Math.Max(0, at - 80), Math.Min(160, a.Length - Math.Max(0, at - 80))) + " ≠ …" + b.Substring(Math.Max(0, at - 80), Math.Min(160, b.Length - Math.Max(0, at - 80))));
                Assert.Equal(GerberExporter.Generate(Of(from), "x").OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + "\n" + f.Value),
                    GerberExporter.Generate(Of(to), "x").OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + "\n" + f.Value));
            }

            static string Text(BoardDocument b) => JsonSerializer.Serialize(b);
        }

        /// <summary>A random board with random rules, classes, pairs, groups, teardrops and colours too, on nets its parts have.</summary>
        private static BoardDocument Rich(int seed)
        {
            var b = new RandomBoards(seed).Board();
            var r = new Random(seed * 7919 + 3);
            double Between(double lo, double hi) => Math.Round(lo + r.NextDouble() * (hi - lo), 3);
            var nets = b.NetNames().ToList();
            string Net() => nets[r.Next(nets.Count)];
            foreach (var t in b.Tracks) t.Net = Net();
            foreach (var v in b.Vias) v.Net = Net();
            foreach (var z in b.Zones) z.Net = Net();
            foreach (var h in b.MountingHoles.Where(h => h.Net.Length > 0)) h.Net = Net();
            if (b.Outline.Count > 0) b.FitSizeToOutline();
            b.Stackup.AllowBlindBuriedVias = b.Vias.Any(v => !v.IsThrough(b.LayerCount)) || b.LayerCount >= 4 && r.Next(2) == 0;
            foreach (var z in b.Zones.Where(z => z.Outline.Count == 0)) z.Outline = new List<PcbPoint>();
            foreach (var a in b.RuleAreas) if (!(a.NoTracks || a.NoVias || a.NoPour || a.NoParts)) a.NoVias = true;

            var rules = b.Rules;
            (rules.MinTrackWidth, rules.MinDrill, rules.MinAnnularRing, rules.MinHoleToHole, rules.EdgeClearance) = (Between(0.05, 0.4), Between(0.1, 0.5), Between(0, 0.3), Between(0, 0.6), Between(0, 1));
            (rules.RoutingGrid, rules.HoleClearance, rules.AllowedTempRiseC) = (Between(0.05, 2), Between(0, 1), Between(5, 40));
            if (r.Next(2) == 0) (rules.MinViaAnnularRing, rules.MinViaHoleToHole) = (Between(0, 0.3), Between(0, 0.6));
            b.DefaultClass.TrackWidth = Between(0.1, 0.5);
            for (int i = 0, n = r.Next(3); i < n; i++)
            {
                b.NetClasses.Add(new NetClass { Name = "Sınıf " + i, Clearance = Between(0.1, 0.5), TrackWidth = Between(0.1, 3), ViaDiameter = Between(0.6, 1.2), ViaDrill = Between(0.2, 0.5), Impedance = r.Next(2) == 0 ? 0 : 50 });
                b.AssignClass(Net(), "Sınıf " + i);
            }

            if (nets.Count >= 2 && r.Next(2) == 0) b.DiffPairs.Add(new DiffPair { Positive = nets[0], Negative = nets[1], Gap = Between(0.1, 1), MaxSkew = Between(0.1, 3), Impedance = r.Next(2) * 90 });
            if (nets.Count >= 3 && r.Next(2) == 0) b.LengthGroups.Add(new LengthGroup { Name = "veri", Nets = nets.Skip(1).ToList(), Tolerance = Between(0.1, 5) });
            if (r.Next(2) == 0) b.Teardrops = new TeardropSettings { Enabled = r.Next(2) == 0, LengthRatio = Between(0.2, 1), MaxLength = Between(0.5, 2), WidthRatio = Between(0.5, 1), MaxWidth = Between(1, 3), Curved = r.Next(2) == 0, OnVias = r.Next(2) == 0, OnPads = r.Next(2) == 0 };
            if (r.Next(3) == 0) b.NetColors[Net()] = "#12AB3F";
            if (r.Next(3) == 0) b.Fab = FabRules.Fabs[r.Next(FabRules.Fabs.Count)].Id;
            if (r.Next(3) == 0)
            {
                b.Enclosure = BoardEnclosure.Around(b);
                b.Enclosure.Openings.Add(new EnclosureOpening { Wall = EnclosureWall.Right, Position = 12.5, Width = 9, Bottom = 3, Height = 4, Name = "USB" });
            }

            foreach (var rule in DrcRuleCatalog.Rules) if (r.Next(6) == 0) DrcPolicy.SetSeverity(b, rule.Rule, (DrcRuleSeverity)(1 + r.Next(3)));
            ZoneFiller.FillAll(b);
            return b;
        }

        /// <summary>The edits that build a board as pcb.items and pcb.settings tell of it.</summary>
        private static List<JsonNode?> Ops(JsonObject items, JsonObject set, JsonArray parts)
        {
            var ops = new List<JsonNode?>();
            void Add(string op, JsonNode? of, params string[] without)
            {
                var o = new JsonObject { ["op"] = op };
                foreach (var kv in (JsonObject)of!)
                    if (kv.Value != null && !without.Contains(kv.Key)) o[kv.Key] = JsonNode.Parse(kv.Value.ToJsonString());
                ops.Add(o);
            }

            var board = (JsonObject)JsonNode.Parse(set["board"]!.ToJsonString())!;
            if (((JsonArray)board["outline"]!).Count == 0) board.Remove("outline");
            else
            {
                board.Remove("width");
                board.Remove("height");
            }

            Add("board", board);
            Add("rules", set["rules"]);
            foreach (var c in (JsonArray)set["net_classes"]!) Add("net_class", c, (string)c!["name"]! is "Default" or "Power" ? "nets" : "");   // the rest fall in these by themselves
            foreach (var p in (JsonArray)set["pairs"]!) Add("pair", p, "positive_mm", "negative_mm", "skew_mm", "coupled", "mean_gap");
            foreach (var g in (JsonArray)set["length_groups"]!) Add("length_group", g, "spread_mm");
            Add("teardrops", set["teardrops"]);
            if (set["enclosure"] != null) Add("enclosure", set["enclosure"]);
            foreach (var kv in (JsonObject)set["net_colors"]!) ops.Add(new JsonObject { ["op"] = "net_color", ["net"] = kv.Key, ["color"] = (string)kv.Value! });
            foreach (var c in (JsonArray)set["checks"]!)
                if ((string)c!["severity"]! != "default") Add("severity", c, "about", "default");

            foreach (var t in (JsonArray)items["tracks"]!)
                ops.Add(new JsonObject { ["op"] = "track", ["net"] = (string)t!["net"]!, ["layer"] = (string)t["layer"]!, ["width"] = D(t["width"]), ["points"] = new JsonArray(JsonNode.Parse(t["from"]!.ToJsonString()), JsonNode.Parse(t["to"]!.ToJsonString())) });
            foreach (var (list, op) in new[] { ("vias", "via"), ("pours", "pour"), ("holes", "hole"), ("texts", "text"), ("drawings", "draw"), ("dimensions", "dimension"), ("keepouts", "keepout") })
                foreach (var x in (JsonArray)items[list]!)
                    Add(op, x, "index", "group", "filled_islands", "copper_mm2", "up_to_date", "measures_mm");
            foreach (var name in items.SelectMany(kv => (JsonArray)kv.Value!).Concat(parts).Select(x => (string?)x!["group"]).Where(g => g != null).Distinct())
            {
                var o = new JsonObject { ["op"] = "group", ["name"] = name };
                if (parts.Where(x => (string?)x!["group"] == name).Select(x => (JsonNode)(string)x!["ref"]!).ToArray() is { Length: > 0 } of) o["parts"] = new JsonArray(of);
                foreach (var kv in items.Where(kv => kv.Key != "keepouts"))
                    if (((JsonArray)kv.Value!).Where(x => (string?)x!["group"] == name).Select(x => (JsonNode)(int)x!["index"]!).ToArray() is { Length: > 0 } which) o[kv.Key] = new JsonArray(which);
                ops.Add(o);
            }

            return ops;
        }

        // ------------------------------------------------------------- the board's shape and stack

        [Fact]
        public void FewerLayersTakeWhatLiesOnThemAlong()
        {
            using var s = With(Plain());
            Edit(s, "{\"op\":\"board\",\"layers\":8,\"blind_vias\":true}",
                "{\"op\":\"track\",\"net\":\"A\",\"points\":[[10,20],[50,20]],\"layer\":\"in5\"}", "{\"op\":\"track\",\"net\":\"A\",\"points\":[[10,22],[50,22]],\"layer\":\"in1\"}",
                "{\"op\":\"pour\",\"net\":\"GND\",\"layer\":\"in4\"}", "{\"op\":\"via\",\"net\":\"A\",\"x\":10,\"y\":20,\"from_layer\":\"top\",\"to_layer\":\"in5\"}",
                "{\"op\":\"keepout\",\"outline\":[[20,5],[30,5],[30,8]],\"layers\":[\"in6\"]}", "{\"op\":\"keepout\",\"outline\":[[20,5],[30,5],[30,8]],\"layers\":[\"in1\",\"in6\"]}");
            Assert.Equal("in5", (string)Ok(s, "pcb.items")["vias"]![0]!["to_layer"]!);
            var lost = Edit(s, "{\"op\":\"board\",\"layers\":4}")[0]!;
            Assert.Equal((1, 1), ((int)lost["tracks_removed"]!, (int)lost["pours_removed"]!));
            var left = Ok(s, "pcb.items");
            Assert.Equal("in1", (string)Assert.Single((JsonArray)left["tracks"]!)!["layer"]!);
            Assert.Empty((JsonArray)left["pours"]!);
            Assert.Equal("bottom", (string)left["vias"]![0]!["to_layer"]!);
            Assert.Equal("[\"in1\"]", Assert.Single((JsonArray)left["keepouts"]!)!["layers"]!.ToJsonString());
            Assert.DoesNotContain((JsonArray)Ok(s, "pcb.drc")["violations"]!, v => (string)v!["rule"]! is "Missing layer" or "Via layers");
            Assert.Contains("even", Refused(s, "{\"op\":\"board\",\"layers\":5}"));
            Assert.Contains("2 to 32", Refused(s, "{\"op\":\"board\",\"layers\":34}"));
            // and up to all of them
            Edit(s, "{\"op\":\"board\",\"layers\":32,\"thickness\":6}", "{\"op\":\"pour\",\"net\":\"GND\",\"layer\":\"in30\"}");
            Assert.Equal((32, "in30"), ((int)Ok(s, "pcb.get")["layers"]!, (string)Ok(s, "pcb.items")["pours"]![0]!["layer"]!));
        }

        [Fact]
        public void ABoardOfItsOwnOutline()
        {
            using var s = With(Plain());
            // an L: 60 × 40 with 30 × 20 taken out of its corner
            Edit(s, "{\"op\":\"board\",\"outline\":[[0,0],[60,0],[60,20],[30,20],[30,40],[0,40]]}");
            var board = Ok(s, "pcb.settings")["board"]!;
            Assert.Equal((60, 40), (D(board["width"]), D(board["height"])));
            Assert.Equal(60 * 40 - 30 * 20, D(Ok(s, "pcb.report")["area_mm2"]), 6);
            Edit(s, "{\"op\":\"board\",\"corner_radius\":4}");   // each of the six corners is rounded: five take (1 − π/4)r² off, the in one gives it back
            Assert.Equal(1800 - 4 * (1 - Math.PI / 4) * 16, D(Ok(s, "pcb.report")["area_mm2"]), 0.4);
            Assert.Contains("outline", Refused(s, "{\"op\":\"board\",\"width\":80}"));
            Assert.Contains("outline", Refused(s, "{\"width\":80}", "pcb.layout"));
            Assert.Contains("cross", Refused(s, "{\"op\":\"board\",\"outline\":[[0,0],[60,40],[60,0],[0,40]]}"));
            Assert.Contains("0 to 2000", Refused(s, "{\"op\":\"board\",\"outline\":[[-5,0],[60,0],[60,40]]}"));
            Assert.Contains("three corners", Refused(s, "{\"op\":\"board\",\"outline\":[[0,0],[30,0],[60,0]]}"));
            Edit(s, "{\"op\":\"board\",\"outline\":[],\"corner_radius\":0,\"width\":80}");
            Assert.Equal(80 * 40, D(Ok(s, "pcb.report")["area_mm2"]), 6);
        }

        // ------------------------------------------------------------- copper

        [Fact]
        public void APourGoesRoundWhatIsDrawnAfterIt()
        {
            using var s = With(Plain());
            Edit(s, "{\"op\":\"net_class\",\"name\":\"Default\",\"clearance\":0.3,\"via_diameter\":0.8,\"via_drill\":0.4}");
            Edit(s, "{\"op\":\"via\",\"net\":\"GND\",\"x\":8,\"y\":20}", "{\"op\":\"pour\",\"net\":\"GND\",\"layer\":\"bottom\",\"outline\":[[5,15],[55,15],[55,25],[5,25]],\"clearance\":0.3}");
            JsonNode Pour() => Ok(s, "pcb.items", "{\"kinds\":[\"pours\"]}")["pours"]![0]!;
            double whole = D(Pour()["copper_mm2"]);
            Assert.Equal(50 * 10, whole, 1.0);
            // a track of another net through it, in the same request as another pour: 20 mm long, 1 mm wide, 0.3 mm kept free round it
            Edit(s, "{\"op\":\"track\",\"net\":\"A\",\"points\":[[20,20],[40,20]],\"layer\":\"bottom\",\"width\":1}");
            Assert.True((bool)Pour()["up_to_date"]!);
            double gone = 20 * 1.6 + Math.PI * 0.8 * 0.8;
            _out.WriteLine($"{whole:0.00} → {D(Pour()["copper_mm2"]):0.00} mm², {gone:0.00} expected gone");
            Assert.Equal(whole - gone, D(Pour()["copper_mm2"]), 0.5);
            // the clearance changed alone: the rest stays as it was
            Edit(s, "{\"op\":\"pour\",\"index\":0,\"clearance\":1}");
            Assert.Equal(whole - (20 * 3 + Math.PI * 1.5 * 1.5), D(Pour()["copper_mm2"]), 0.8);
            Assert.Equal(4, ((JsonArray)Pour()["outline"]!).Count);
            Assert.Contains("cross", Refused(s, "{\"op\":\"pour\",\"net\":\"GND\",\"outline\":[[0,0],[60,40],[60,0],[0,40]]}"));
            Assert.Contains("0 to 0", Refused(s, "{\"op\":\"pour\",\"index\":1,\"clearance\":1}"));
        }

        [Fact]
        public void AViaIsItsNetClassesAndGoesWhereItIsTold()
        {
            using var s = With(Plain());
            Edit(s, "{\"op\":\"net_class\",\"name\":\"Hızlı\",\"via_diameter\":0.5,\"via_drill\":0.25,\"nets\":[\"A\"]}", "{\"op\":\"via\",\"net\":\"A\",\"x\":30,\"y\":10}", "{\"op\":\"via\",\"net\":\"B\",\"x\":32,\"y\":10}");
            var vias = (JsonArray)Ok(s, "pcb.items")["vias"]!;
            Assert.Equal((0.5, 0.25), (D(vias[0]!["diameter"]), D(vias[0]!["drill"])));
            Assert.Equal((Of(s).DefaultClass.ViaDiameter, Of(s).DefaultClass.ViaDrill), (D(vias[1]!["diameter"]), D(vias[1]!["drill"])));
            Assert.Contains("another layer", Refused(s, "{\"op\":\"via\",\"net\":\"A\",\"x\":30,\"y\":20,\"from_layer\":\"top\",\"to_layer\":\"top\"}"));
            Edit(s, "{\"op\":\"board\",\"layers\":4}");
            Assert.Contains("blind_vias", Refused(s, "{\"op\":\"via\",\"net\":\"A\",\"x\":30,\"y\":20,\"to_layer\":\"in1\"}"));
            Edit(s, "{\"op\":\"board\",\"blind_vias\":true}", "{\"op\":\"via\",\"net\":\"A\",\"x\":30,\"y\":20,\"to_layer\":\"in1\"}");
            Assert.Equal(1, (int)Ok(s, "pcb.report")["vias"]!["blind_or_buried"]!);
            Edit(s, "{\"op\":\"board\",\"blind_vias\":false}");
            Assert.Equal(0, (int)Ok(s, "pcb.report")["vias"]!["blind_or_buried"]!);
            Edit(s, "{\"op\":\"remove\",\"vias\":[0,2]}");
            Assert.Equal("B", (string)Assert.Single((JsonArray)Ok(s, "pcb.items")["vias"]!)!["net"]!);
            Edit(s, "{\"op\":\"net_class\",\"name\":\"Hızlı\",\"remove\":true}");
            Assert.Equal("Default", Of(s).ClassNameFor("A"));
            Assert.Contains("stays", Refused(s, "{\"op\":\"net_class\",\"name\":\"Default\",\"remove\":true}"));
            Assert.Contains("smaller", Refused(s, "{\"op\":\"net_class\",\"name\":\"Default\",\"via_drill\":2}"));
        }

        [Fact]
        public void TheRouterTakesItsAttemptsAndTime()
        {
            using var s = With(Plain());
            Edit(s, "{\"op\":\"route\",\"attempts\":2,\"seconds\":5}");
            Assert.Empty((JsonArray)Ok(s, "pcb.get")["unrouted"]!);
        }

        [Fact]
        public void LengthsAreTunedAndPairsAreDrawnTogether()
        {
            using var s = With(Plain());
            Edit(s, "{\"op\":\"track\",\"net\":\"A\",\"points\":[[10,20],[50,20]]}");
            var tuned = Edit(s, "{\"op\":\"tune\",\"net\":\"A\",\"length\":55}")[0]!;
            double drawn = ((JsonArray)Ok(s, "pcb.items")["tracks"]!).Sum(t => Math.Sqrt(Math.Pow(D(t!["to"]![0]) - D(t["from"]![0]), 2) + Math.Pow(D(t["to"]![1]) - D(t["from"]![1]), 2)));
            _out.WriteLine(tuned.ToJsonString() + " drawn " + drawn.ToString("0.0000", CultureInfo.InvariantCulture));
            Assert.Equal(40, D(tuned["before_mm"]), 6);
            Assert.Equal(55, drawn, 0.2);
            Assert.Equal(drawn, D(((JsonArray)Ok(s, "pcb.report")["nets"]!).Single(n => (string)n!["net"]! == "A")!["length_mm"]), 6);
            Assert.Contains("no track", Refused(s, "{\"op\":\"tune\",\"net\":\"C\",\"length\":55}"));

            // a pair from R1's pads to R2's: both halves as long as each other within the skew asked, and the check finds nothing against them
            var turned = Plain();
            foreach (var c in turned.Components) c.Rotation = 90;   // the two pads one above the other, as a pair leaves them
            using var p = With(turned);
            Assert.Contains("not half of a pair", Refused(p, "{\"op\":\"route_pair\",\"net\":\"A\",\"from\":[10,10],\"to\":[50,10]}"));
            var pair = Edit(p, "{\"op\":\"pair\",\"positive\":\"A\",\"negative\":\"B\",\"gap\":0.3,\"max_skew\":2}", "{\"op\":\"route_pair\",\"net\":\"A\",\"from\":[10,10],\"to\":[50,10],\"width\":0.25}")[1]!;
            _out.WriteLine(pair.ToJsonString());
            Assert.True(D(pair["positive_mm"]) > 35 && D(pair["negative_mm"]) > 35);
            Assert.Equal(("R1", "R2"), ((string)pair["from"]!, (string)pair["to"]!));
            Assert.DoesNotContain((JsonArray)Ok(p, "pcb.drc")["violations"]!, v => (string)v!["severity"]! == "error" && (string)v["net"]! is "A" or "B" && ((string)v["rule"]!).Contains("clearance"));
            var told = Assert.Single((JsonArray)Ok(p, "pcb.report")["pairs"]!)!;
            Assert.Equal(0.3, D(told["mean_gap"]), 0.05);
        }

        [Fact]
        public void ATracksImpedanceIsTheTextbooks()
        {
            using var s = With(Plain());
            Edit(s, "{\"op\":\"board\",\"thickness\":1.6,\"dielectric_constant\":4.5,\"outer_copper_um\":35}");
            // Wheeler's and Hammerstad's formula for a wide enough strip: w/h ≈ 1.9 gives 50 ohm on FR4
            var z = Ok(s, "pcb.impedance", "{\"target_ohm\":50}");
            _out.WriteLine(z.ToJsonString());
            double w = D(z["width"]), h = 1.6 - 2 * 0.035;   // the board is 1.6 mm with the copper on both sides
            Assert.InRange(w / h, 1.7, 2.05);
            double u = (w + 0.035 / Math.PI * (1 + Math.Log(2 * h / 0.035))) / h, eff = (4.5 + 1) / 2 + (4.5 - 1) / 2 / Math.Sqrt(1 + 12 / u), z0 = 120 * Math.PI / (Math.Sqrt(eff) * (u + 1.393 + 0.667 * Math.Log(u + 1.444)));
            Assert.Equal(z0, D(z["ohm"]), 0.03 * z0);
            Assert.Equal(1e12 * Math.Sqrt(D(z["effective_permittivity"])) / 299792458e3, D(z["delay_ps_per_mm"]), 0.01);
            var pair = Ok(s, "pcb.impedance", "{\"target_ohm\":90,\"gap\":0.3}");
            Assert.Equal(90, D(pair["differential_ohm"]), 0.5);
            var gap = Ok(s, "pcb.impedance", "{\"target_ohm\":90,\"width\":" + D(pair["width"]).ToString("R", CultureInfo.InvariantCulture) + "}");
            Assert.Equal(0.3, D(gap["gap"]), 0.01);
            Assert.Contains("no width", Refused(s, "{\"target_ohm\":400}", "pcb.impedance"));
            Assert.Contains("target_ohm", Refused(s, "{}", "pcb.impedance"));
        }

        // ------------------------------------------------------------- rules

        [Fact]
        public void TheCheckHoldsToTheBoardsOwnRules()
        {
            using var s = With(Plain());
            // two tracks 0.1 mm apart, and a pour
            Edit(s, "{\"op\":\"track\",\"net\":\"A\",\"points\":[[20,20],[40,20]],\"width\":0.4}", "{\"op\":\"track\",\"net\":\"C\",\"points\":[[20,20.5],[40,20.5]],\"width\":0.4}");
            JsonNode Marker(JsonNode drc, string list) => ((JsonArray)drc[list]!).First(v => (string)v!["rule"]! == "Track-to-track clearance")!;
            var first = Ok(s, "pcb.drc");
            var close = Marker(first, "violations");
            _out.WriteLine(close.ToJsonString());
            Assert.Equal("error", (string)close["severity"]!);
            Assert.True(((string)close["net"]!).Length > 0);
            Assert.False((bool)Ok(s, "pcb.readiness")["ready"]!);

            // a warning, still on its net
            Edit(s, "{\"op\":\"severity\",\"rule\":\"Track-to-track clearance\",\"severity\":\"warning\"}");
            var soft = Marker(Ok(s, "pcb.drc"), "violations");
            Assert.Equal(("warning", (string)close["net"]!), ((string)soft["severity"]!, (string)soft["net"]!));
            // not checked: told by name, with how many
            Edit(s, "{\"op\":\"severity\",\"rule\":\"Yol-yol aralığı\",\"severity\":\"ignore\"}");
            var off = Ok(s, "pcb.drc");
            Assert.DoesNotContain((JsonArray)off["violations"]!, v => (string)v!["rule"]! == "Track-to-track clearance");
            Assert.True((int)off["ignored"]!["Track-to-track clearance"]! >= 1);
            Assert.Equal("ignore", (string)((JsonArray)Ok(s, "pcb.settings")["checks"]!).Single(c => (string)c!["rule"]! == "Track-to-track clearance")!["severity"]!);
            Edit(s, "{\"op\":\"severity\",\"rule\":\"Track-to-track clearance\",\"severity\":\"default\"}");

            // accepted where it is: out of the counts, told with why, and the readiness says it
            string at = "\"x\":" + close["x"]!.ToJsonString() + ",\"y\":" + close["y"]!.ToJsonString();
            Assert.Contains("no such marker", Refused(s, "{\"op\":\"accept\",\"rule\":\"Track-to-track clearance\",\"x\":5,\"y\":5}"));
            Assert.Contains("did you mean", Refused(s, "{\"op\":\"accept\",\"rule\":\"Track-to-track clearence\"," + at + "}"));
            Edit(s, "{\"op\":\"accept\",\"rule\":\"Track-to-track clearance\"," + at + ",\"comment\":\"one supply\"}");
            var after = Ok(s, "pcb.drc");
            Assert.Equal((int)first["errors"]! - 1, (int)after["errors"]!);
            Assert.Equal("one supply", (string)Marker(after, "accepted")["comment"]!);
            Assert.Equal("one supply", (string)Assert.Single((JsonArray)Ok(s, "pcb.settings")["accepted"]!)!["comment"]!);
            var rules = ((JsonArray)Ok(s, "pcb.readiness")["checks"]!).Single(c => (string)c!["name"]! == "Design rules (DRC)")!;
            _out.WriteLine(rules.ToJsonString());
            Assert.Equal("warning", (string)rules["state"]!);
            Assert.Contains("1 markers accepted", (string)rules["detail"]!);
            // its tracks closer still, elsewhere: another marker, not the one accepted
            Edit(s, "{\"op\":\"accept\",\"rule\":\"Track-to-track clearance\"," + at + ",\"remove\":true}");
            Assert.Equal((int)first["errors"]!, (int)Ok(s, "pcb.drc")["errors"]!);

            // the fab's own limits, written as the board's
            Assert.Contains("no fab", Refused(s, "{\"op\":\"rules\",\"from_fab\":true}"));
            var set = Edit(s, "{\"op\":\"board\",\"fab\":\"jlcpcb\"}", "{\"op\":\"rules\",\"from_fab\":true,\"edge_clearance\":0.7}")[1]!;
            var fab = FabRules.For("jlcpcb", Of(s))!;
            Assert.Equal((fab.MinTrackWidth, fab.MinDrill, 0.7), (D(set["min_track"]), D(set["min_drill"]), D(set["edge_clearance"])));
        }

        [Fact]
        public void KeepoutsTextsAndDimensionsAreWhatTheyAreCalled()
        {
            using var s = With(Plain());
            var r = Edit(s, "{\"op\":\"track\",\"net\":\"A\",\"points\":[[20,20],[40,20]]}", "{\"op\":\"keepout\",\"outline\":[[25,15],[35,15],[35,25],[25,25]],\"no_tracks\":true,\"name\":\"antenna\"}",
                "{\"op\":\"dimension\",\"kind\":\"aligned\",\"from\":[10,5],\"to\":[13,9]}", "{\"op\":\"dimension\",\"kind\":\"vertical\",\"from\":[10,5],\"to\":[13,9]}", "{\"op\":\"dimension\",\"kind\":\"horizontal\",\"from\":[10,5],\"to\":[13,9]}",
                "{\"op\":\"text\",\"text\":\"5 V\",\"x\":30,\"y\":35,\"size\":2}", "{\"op\":\"draw\",\"shape\":\"table\",\"points\":[[5,5]],\"cells\":[[\"net\",\"V\"],[\"A\",5]],\"layer\":\"drawings\"}");
            Assert.Equal((5, 4, 3), (D(r[2]!["measures_mm"]), D(r[3]!["measures_mm"]), D(r[4]!["measures_mm"])));
            Assert.Contains((JsonArray)Ok(s, "pcb.drc")["violations"]!, v => (string)v!["rule"]! == "Rule area" || ((string)v["message"]!).Contains("antenna"));
            Edit(s, "{\"op\":\"keepout\",\"index\":0,\"no_tracks\":false,\"no_pours\":true}", "{\"op\":\"text\",\"index\":0,\"rotation\":-90}", "{\"op\":\"draw\",\"index\":0,\"cells\":[[\"a\",\"b\",\"c\"]]}");
            Assert.DoesNotContain((JsonArray)Ok(s, "pcb.drc")["violations"]!, v => ((string)v!["message"]!).Contains("antenna"));
            var items = Ok(s, "pcb.items");
            Assert.Equal((270, "5 V", 2.0), ((int)items["texts"]![0]!["rotation"]!, (string)items["texts"]![0]!["text"]!, D(items["texts"]![0]!["size"])));
            Assert.Equal("[[\"a\",\"b\",\"c\"]]", items["drawings"]![0]!["cells"]!.ToJsonString());
            Assert.Contains("keeps nothing out", Refused(s, "{\"op\":\"keepout\",\"index\":0,\"no_pours\":false,\"no_vias\":false,\"no_tracks\":false,\"no_parts\":false}"));
            Assert.Contains("takes 3", Refused(s, "{\"op\":\"draw\",\"shape\":\"arc\",\"points\":[[1,1],[2,2],[3,1],[4,4]]}"));
            Assert.Contains("only a table", Refused(s, "{\"op\":\"draw\",\"shape\":\"line\",\"points\":[[1,1],[2,2]],\"cells\":[[\"a\"]]}"));
            Assert.Contains("0 to 0", Refused(s, "{\"op\":\"remove\",\"texts\":[1]}"));
            Assert.Contains("did you mean", Refused(s, "{\"op\":\"dimention\"}"));

            // taken back in one step
            Edit(s, "{\"op\":\"remove\",\"texts\":[0],\"drawings\":[0],\"dimensions\":[0,1,2],\"keepouts\":[0]}");
            Assert.Empty(((JsonObject)Ok(s, "pcb.items")).Where(kv => kv.Key != "tracks").SelectMany(kv => (JsonArray)kv.Value!));
            Ok(s, "edit.undo");
            Assert.Equal(3, ((JsonArray)Ok(s, "pcb.items")["dimensions"]!).Count);
        }

        [Fact]
        public void ABoxAndTeardropsAndGroups()
        {
            using var s = With(Plain());
            var r = Edit(s, "{\"op\":\"enclosure\",\"margin\":3}", "{\"op\":\"track\",\"net\":\"A\",\"points\":[[20,20],[40,20]]}", "{\"op\":\"via\",\"net\":\"A\",\"x\":40,\"y\":20}", "{\"op\":\"teardrops\"}",
                "{\"op\":\"group\",\"parts\":[\"R1\",\"R2\"],\"tracks\":[0],\"name\":\"input\"}");
            Assert.True(D(r[0]!["length"]) >= 60 && D(r[0]!["width"]) >= 40);
            Assert.True((int)r[3]! >= 1);
            Assert.Equal("input", (string)r[4]!);
            Assert.Equal("input", Of(s).Find("R2")!.Group);
            Assert.Contains("another group", Refused(s, "{\"op\":\"group\",\"parts\":[\"R3\",\"R4\"],\"name\":\"input\"}"));
            Assert.Equal(3, (int)Edit(s, "{\"op\":\"ungroup\",\"parts\":[\"R1\"]}")[0]!);
            // a box lower than its parts: the check says so
            Edit(s, "{\"op\":\"enclosure\",\"height\":2}");
            Assert.Contains((JsonArray)Ok(s, "pcb.drc")["violations"]!, v => (string)v!["rule"]! == CatalogueEnglish.Say("Kutu"));
            Edit(s, "{\"op\":\"enclosure\",\"remove\":true}", "{\"op\":\"teardrops\",\"enabled\":false}");
            Assert.Null(Ok(s, "pcb.settings")["enclosure"]);
        }

        [Fact]
        public void PartsAreArrangedOnABoardTooSmallForWhereTheyWere()
        {
            var b = Plain();
            foreach (var c in b.Components) (c.X, c.Y) = (30, 20);   // all in one place
            using var s = With(b);
            Assert.Contains((JsonArray)Ok(s, "pcb.drc")["violations"]!, v => (string)v!["severity"]! == "error");
            var r = Edit(s, "{\"op\":\"arrange\"}")[0]!;
            Assert.Equal(4, (int)r["placed"]!);
            Assert.DoesNotContain((JsonArray)Ok(s, "pcb.drc")["violations"]!, v => ((string)v!["rule"]!).Contains("clearance") || (string)v["rule"]! is "Short circuit" or "Body overlap");
        }

        /// <summary>[parca-tablosu] Several parts placed alike, only what is given changes; the tracks on their pads go along where that is asked for.</summary>
        [Fact]
        public void SeveralPartsArePlacedAlikeAndKeepTheirTracks()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"Row\"}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\"},{\"op\":\"add_part\",\"part\":\"resistor\"},"
                + "{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\",\"net\":\"VBAT\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"R2.A\"},{\"op\":\"connect\",\"a\":\"R2.B\",\"b\":\"BT1.-\",\"net\":\"GND\"}]}");
            Ok(s, "pcb.layout");
            JsonNode Part(string name) => ((JsonArray)Ok(s, "pcb.get")["components"]!).Single(c => (string)c!["ref"]! == name)!;
            var (x1, x2) = (D(Part("R1")["x"]), D(Part("R2")["x"]));
            Edit(s, "{\"op\":\"route\"}");
            Assert.Equal(new[] { "R1", "R2" }, ((JsonArray)Edit(s, "{\"op\":\"place\",\"refs\":[\"R1\",\"R2\"],\"y\":17.5,\"tracks\":true}")[0]!).Select(n => (string)n!));
            Assert.Equal((x1, 17.5, x2, 17.5), (D(Part("R1")["x"]), D(Part("R1")["y"]), D(Part("R2")["x"]), D(Part("R2")["y"])));
            Assert.All((JsonArray)Ok(s, "pcb.get")["nets"]!, n => Assert.True((bool)n!["routed"]!, n["name"] + " came off"));

            Edit(s, "{\"op\":\"place\",\"refs\":[\"R1\",\"R2\"],\"locked\":true}");
            Assert.True((bool)Part("R1")["locked"]! && (bool)Part("R2")["locked"]!);
            Assert.Equal(17.5, D(Part("R2")["y"]));
            Assert.Contains("at least one", Refused(s, "{\"op\":\"place\",\"ref\":\"R1\"}"));
            Assert.Contains("refs", Refused(s, "{\"op\":\"place\",\"ref\":\"R1\",\"refs\":[\"R2\"],\"x\":3}"));
            Assert.Contains("R9", Refused(s, "{\"op\":\"place\",\"refs\":[\"R1\",\"R9\"],\"x\":3}"));
        }

        /// <summary>The layout: refused, it leaves the board alone; made, it is one step to take back; and what was locked stays so.</summary>
        [Fact]
        public void ALayoutIsRefusedWholeAndTakenBackWhole()
        {
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"LED\"}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\",\"net\":\"VBAT\"},{\"op\":\"connect\",\"a\":\"BT1.-\",\"b\":\"R1.B\",\"net\":\"GND\"}]}");
            Ok(s, "pcb.layout");
            Edit(s, "{\"op\":\"place\",\"ref\":\"R1\",\"x\":20,\"y\":12,\"locked\":true}", "{\"op\":\"route\"}");
            string before = JsonSerializer.Serialize(Of(s));
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"remove\",\"ref\":\"BT1\"},{\"op\":\"add_part\",\"part\":\"led5-red\"}]}");
            Assert.Equal(before, JsonSerializer.Serialize(Of(s)));
            Refused(s, "{\"layers\":5}", "pcb.layout");
            Refused(s, "{\"width\":1}", "pcb.layout");

            var laid = Ok(s, "pcb.layout");
            Assert.Equal(new[] { "D1", "R1" }, ((JsonArray)laid["components"]!).Select(c => (string)c!["ref"]!).OrderBy(x => x));
            var r1 = ((JsonArray)laid["components"]!).Single(c => (string)c!["ref"]! == "R1")!;
            Assert.Equal((20.0, 12.0, true), (D(r1["x"]), D(r1["y"]), (bool?)r1["locked"] ?? false));
            Ok(s, "edit.undo");
            Assert.Equal(before, JsonSerializer.Serialize(Of(s)));
        }

        /// <summary>Whatever is sent, in whatever kind and size: taken or refused, never an error of the program's own; a refusal leaves the board as it was.</summary>
        [Fact]
        public void NothingSentBreaksTheBoard()
        {
            var r = new Random(20261225);
            var fields = BoardEditing.Fields.ToDictionary(f => f.Key, f => f.Value);
            (fields["board"], fields["pour"], fields["via"]) = (BoardEditing.BoardFields, BoardEditing.PourFields, BoardEditing.ViaFields);
            fields["track"] = new[] { "op", "index", "net", "points", "layer", "width" };
            fields["hole"] = new[] { "op", "index", "x", "y", "drill", "diameter", "net" };
            var words = new[] { "GND", "A", "B", "C", "top", "bottom", "in1", "silk_top", "drawings", "Default", "x", "", "#AABBCC", "line", "arc", "table", "polygon", "curve", "circle", "rectangle", "leader", "aligned", "radius", "center",
                "error", "ignore", "warning", "Track-to-track clearance", "Unconnected", "thermal", "solid", "keep", "jlcpcb", "ENIG", "R1", "R2", "chamfered", "square", "left" };
            JsonNode? Any(int depth)
            {
                switch (r.Next(depth > 2 ? 7 : 11))
                {
                    case 0: return r.Next(-2, 6);
                    case 1: return Math.Round(r.NextDouble() * 60, 2);
                    case 2: return Math.Round(r.NextDouble(), 3);
                    case 3: return r.Next(2) == 0;
                    case 4: return new[] { -1e9, 1e300, 0.0, 1e-9, 2147483648.0 }[r.Next(5)];
                    case 5:
                    case 6: return words[r.Next(words.Length)];
                    case 7: return null;
                    case 8: return new JsonArray(Enumerable.Range(0, r.Next(5)).Select(_ => Any(depth + 1)).ToArray());
                    case 9: return Points();
                    default: return new JsonObject { ["wall"] = "left", ["position"] = r.Next(40) };
                }
            }

            JsonArray Points(int n = 3) => new JsonArray(Enumerable.Range(0, n).Select(_ => (JsonNode)new JsonArray(Math.Round(r.NextDouble() * 60, 1), Math.Round(r.NextDouble() * 40, 1))).ToArray());

            // a value that suits its name most of the time, anything otherwise
            JsonNode? Value(string field) => r.Next(30) == 0 ? Any(0) : field switch
            {
                "net" or "positive" or "negative" => new[] { "A", "B", "C", "GND" }[r.Next(4)],
                "nets" => new JsonArray("A", "B"),
                "parts" => new JsonArray("R1", "R3"),
                "points" or "outline" => Points(),
                "from" or "to" or "file_origin" or "grid_origin" => new JsonArray(r.Next(60), r.Next(40)),
                "index" => r.Next(4),
                "layers" => 2 * r.Next(1, 6),
                "layer" or "from_layer" or "to_layer" => new[] { "top", "bottom", "in1", "silk_top", "drawings" }[r.Next(5)],
                "severity" => new[] { "error", "warning", "ignore", "default" }[r.Next(4)],
                "fab" => new[] { "jlcpcb", "pcbway", "oshpark" }[r.Next(3)],
                "shape" => new[] { "line", "arc", "table", "polygon", "curve", "circle", "rectangle" }[r.Next(7)],
                "kind" => new[] { "aligned", "vertical", "radius", "leader", "center" }[r.Next(5)],
                "tracks" or "vias" or "pours" or "holes" or "texts" or "drawings" or "dimensions" or "keepouts" => new JsonArray(r.Next(3)),
                "cells" => new JsonArray(new JsonArray("a", 2), new JsonArray("b")),
                "rule" => new[] { "Track-to-track clearance", "Unconnected" }[r.Next(2)],
                "remove" or "from_fab" or "filled" or "border" or "enabled" => r.Next(3) == 0,
                "name" or "text" or "comment" or "new_name" => words[r.Next(words.Length)],
                "rotation" => 90 * r.Next(-4, 5),
                _ => Math.Round(r.NextDouble() * (r.Next(2) == 0 ? 1 : 20), 3)
            };

            int taken = 0, refused = 0;
            var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int round = 0; round < 20; round++)
            {
                var start = Plain();
                foreach (var c in start.Components) c.Rotation = 90 * (round % 4);
                using var s = With(start);
                for (int i = 0; i < 60; i++)
                {
                    string kind = fields.Keys.ElementAt(r.Next(fields.Count));
                    if (kind == "arrange" && r.Next(6) != 0) continue;
                    var op = new JsonObject { ["op"] = kind };
                    // what the op cannot do without, nearly always, and a field or two besides
                    var needs = fields[kind].Where(f => f is "net" or "from" or "to" or "x" or "y" or "name" or "shape" or "text" or "rule" or "severity" or "positive" or "negative" || f == "points" && kind != "route_pair" || f == "nets" && kind == "length_group"
                        || f == "outline" && kind == "keepout" || f == "cells" && kind == "draw" || f == "comment" || f == "parts").ToArray();
                    foreach (var f in needs) if (r.Next(25) != 0) op[f] = Value(f);
                    var rest = fields[kind].Except(needs).Where(f => f != "op").ToArray();
                    for (int k = rest.Length == 0 ? 0 : r.Next(kind is "remove" or "board" or "rules" ? 1 : 0, 3); k > 0; k--) op[rest[r.Next(rest.Length)] is var f ? f : ""] = Value(f);
                    if (op["shape"] is JsonValue told && told.TryGetValue(out string? shape) && op["points"] is JsonArray && r.Next(20) != 0)
                    {
                        op["points"] = Points(shape switch { "arc" => 3, "curve" => 4, "table" => 1, "polygon" => 3, _ => 2 });
                        if (shape != "table") op.Remove("cells");
                    }

                    if (kind == "accept" && ((JsonArray)Ok(s, "pcb.drc")["violations"]!).FirstOrDefault() is { } marker)
                        foreach (var f in new[] { "rule", "x", "y" }) op[f] = marker[f]!.DeepClone();
                    string before = JsonSerializer.Serialize(Of(s));
                    var answer = Send(s, "pcb.edit", new JsonObject { ["ops"] = new JsonArray(op) });
                    if (answer["error"] is { } e)
                    {
                        refused++;
                        Assert.True((int)e["code"]! != ApiException.InternalError, op.ToJsonString() + " → " + e.ToJsonString());
                        Assert.True(before == JsonSerializer.Serialize(Of(s)), "changed by what was refused: " + op.ToJsonString());
                    }
                    else
                    {
                        taken++;
                        kinds[kind] = (kinds.TryGetValue(kind, out int n) ? n : 0) + 1;
                    }
                }

                // what came of it is still a board: read, checked, measured, drawn and written
                foreach (var method in new[] { "pcb.items", "pcb.settings", "pcb.report", "pcb.drc", "pcb.readiness", "pcb.get" }) Ok(s, method);
                GerberExporter.Generate(Of(s), "x");
            }

            _out.WriteLine(taken + " taken, " + refused + " refused: " + string.Join(", ", kinds.Select(kv => kv.Key + " " + kv.Value)));
            Assert.True(taken > 400 && kinds.Count >= fields.Count - 1, "too few took: " + taken + " of " + kinds.Count + " kinds");
        }
    }
}
