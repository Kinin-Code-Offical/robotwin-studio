using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using RobotTwin.CoreSim.Pcb;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[kart-donus] Random boards taken to KiCad and back: everything on them returns as it was, and what changed there is told and taken.</summary>
    public class KiCadBoardRoundTripTests
    {
        private readonly ITestOutputHelper _out;

        public KiCadBoardRoundTripTests(ITestOutputHelper output) => _out = output;

        private static string Say(IEnumerable<BoardChange> changes) => string.Join("; ", changes.Select(c => c.What + ": " + c.Text));

        [Fact]
        public void ARandomBoardComesBackAsItWas()
        {
            for (int seed = 0; seed < 300; seed++)
            {
                var board = new RandomBoards(seed).Board();
                var layout = KiCadBoardImport.Read(KiCadExporter.ExportPcb(board, "x"));
                var changes = BoardDiff.Compare(board, layout);
                Assert.True(changes.Count == 0, $"board {seed}: {Say(changes)}");
                Assert.True(layout.Warnings.Count == 0, $"board {seed}: {string.Join("; ", layout.Warnings)}");
            }
        }

        [Fact]
        public void WhatChangedThereIsToldAndTaken()
        {
            var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
            for (int seed = 0; seed < 300; seed++)
            {
                var board = new RandomBoards(seed).Board();
                var there = board.Clone();
                var hand = new RandomBoards(seed + 1000000);
                var did = new List<string>();
                while (did.Count < 1 + seed % 6) if (hand.Change(there) is { } what) did.Add(what);
                string said = $"board {seed} ({string.Join(", ", did)})";

                var layout = KiCadBoardImport.Read(KiCadExporter.ExportPcb(there, "x"));
                var changes = BoardDiff.Compare(board, layout);
                Assert.True(changes.Any(c => c.Applies), said + ": nothing told");
                foreach (var c in changes) kinds[c.What] = (kinds.TryGetValue(c.What, out int n) ? n : 0) + 1;
                Assert.Equal(changes.Count(c => c.Applies), BoardDiff.Apply(board, layout));
                var left = BoardDiff.Compare(board, layout);
                Assert.True(left.Count == 0, said + ": still " + Say(left));

                // item by item, without the comparison's help (a board that had another corner is moved to its own)
                double[] a = Shape(there), b = Shape(board);
                if (Math.Abs(a[0] - b[0]) + Math.Abs(a[1] - b[1]) > 0.01) continue;
                Assert.True(a.Zip(b, (p, q) => Math.Abs(p - q)).Max() < 0.05, said + ": another shape");
                string[] want = Items(there), got = Items(board);
                Assert.True(want.Length == got.Length, said + ": another number of items");
                Assert.True(want.Zip(got, Alike).All(s => s), said + ":\n" + string.Join("\n", want.Zip(got, (p, q) => (p, q)).Where(p => !Alike(p.p, p.q)).Take(2).Select(p => p.p + "\n" + p.q)));
            }

            _out.WriteLine(string.Join(" ", kinds.Select(k => k.Key + ":" + k.Value)));
            foreach (var kind in new[] { "moved", "turned", "flipped", "locked", "groups", "routed", "zones", "areas", "holes", "texts", "graphics", "dimensions", "size", "stackup", "layers", "origin" }) Assert.Contains(kind, kinds.Keys);
        }

        /// <summary>The outline's corner, far corner and mean width.</summary>
        private static double[] Shape(BoardDocument b)
        {
            var ring = b.OutlinePolygon();
            double area = 0;
            for (int i = 0; i < ring.Count; i++) area += ring[i].X * ring[(i + 1) % ring.Count].Y - ring[(i + 1) % ring.Count].X * ring[i].Y;
            double w = ring.Max(p => p.X), h = ring.Max(p => p.Y);
            return new[] { ring.Min(p => p.X), ring.Min(p => p.Y), w, h, area / 2 / (w + h) };
        }

        /// <summary>Everything the board holds as text, each kind in order of where it lies; what has no meaning on an item (a line's fill) blanked.</summary>
        private static string[] Items(BoardDocument board)
        {
            var b = board.Clone();
            if (b.LayerCount == 2) b.Stackup.PrepregThickness = b.Stackup.InnerCopperUm = 0;
            foreach (var z in b.Zones)
            {
                if (z.IslandRemoval != IslandRemoval.BelowArea) z.MinIslandArea = 0;
                if (z.Clearance <= 0) z.Clearance = b.ClassFor(z.Net).Clearance;
            }

            foreach (var a in b.RuleAreas) if (a.Layers.Count == b.LayerCount) a.Layers.Clear();
            foreach (var h in b.MountingHoles) if (!h.Plated) (h.Net, h.PadDiameter) = (string.Empty, 0);
            foreach (var g in b.Graphics)
            {
                if (g.Shape == GraphicShape.Table) g.Group = null;
                if (g.Shape is GraphicShape.Line or GraphicShape.Bezier) g.Filled = false;
                if (g.Shape == GraphicShape.Arc)   // where it begins, its middle and its end, not a centre far away
                {
                    var (from, sweep) = g.ArcAngles();
                    var c = g.Points[0];
                    double r = g.Radius;
                    g.Points = Enumerable.Range(0, 3).Select(i => new PcbPoint(c.X + r * Math.Cos(from + sweep * i / 2), c.Y + r * Math.Sin(from + sweep * i / 2))).ToList();
                }

                if (g.Shape == GraphicShape.Circle) g.Points[1] = new PcbPoint(g.Points[0].X + g.Radius, g.Points[0].Y);
            }

            foreach (var d in b.Dimensions)
            {
                if (d.Kind == DimensionKind.Radial) d.Offset = Math.Max(1, Math.Abs(d.Offset));
                if (d.Kind is DimensionKind.Leader or DimensionKind.Center) d.Offset = 0;
                if (d.Kind == DimensionKind.Center) (d.Text, d.TextSize) = (null, 0);
            }

            foreach (var t in b.Texts.Where(t => t.IsBox))
            {
                double w = Silk.TextBoxSize(t).Width;
                t.Text = string.Join("\n", Silk.TextBoxLines(t));
                t.BoxWidth = w;
            }

            var list = new List<string> { "copper " + b.Rules.CopperThicknessUm.ToString(CultureInfo.InvariantCulture) };
            foreach (var (key, value) in JsonSerializer.SerializeToNode(b, RobotTwin.CoreSim.Formats.RobotWinFormats.Json)!.AsObject())
            {
                if (key.ToLowerInvariant() is "outline" or "width" or "height" or "cornerradius" or "netclasses" or "netclassassignments" or "rules" or "removed") continue;
                if (value is JsonArray items) list.AddRange(items.Select(i => key + " " + Flat(i)));
                else list.Add(key + " " + Flat(value));
            }

            return list.OrderBy(i => i, StringComparer.Ordinal).ToArray();
        }

        private static string Flat(JsonNode? n) => n switch
        {
            JsonObject o => "{" + string.Join(" ", o.Where(p => p.Key.ToLowerInvariant() is not ("fill" or "fillhash" or "partuid" or "radius" or "iscomplete" or "cellmargin")).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + ": " + Flat(p.Value))) + " }",
            JsonArray a => "[ " + string.Join(" ", a.Select(Flat)) + " ]",
            JsonValue v when v.TryGetValue(out double d) => (Math.Round(d, 2) + 0.0).ToString("F2", CultureInfo.InvariantCulture),
            null => "null",
            _ => n.ToJsonString().Replace(' ', '_')
        };

        /// <summary>The same words, and numbers a rounding apart.</summary>
        private static bool Alike(string a, string b)
        {
            if (a == b) return true;
            string[] p = a.Split(' '), q = b.Split(' ');
            return p.Length == q.Length && p.Zip(q, (x, y) => x == y || double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out double u) && double.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && Math.Abs(u - v) < 0.0151).All(s => s);
        }

        /// <summary>
        /// KiCad itself as the judge: boards it opened and saved come back as they were, and the copper, mask, paste, edge and
        /// holes it plots from our file lie over the board's own. One net everywhere: KiCad gives a track the net of what it touches.
        /// </summary>
        [KiCadFact]
        public void KiCadSavesAndPlotsTheBoardAsItIs()
        {
            string dir = Directory.CreateTempSubdirectory("robotwin-kicad-board-").FullName;
            try
            {
                Parallel.For(0, 6, new ParallelOptions { MaxDegreeOfParallelism = 3 }, seed =>
                {
                    var board = new RandomBoards(seed).Board();
                    board.AuxOrigin = new PcbPoint(10, board.Height - 5);
                    foreach (var c in board.Components) foreach (var pad in c.PadNets.Keys.ToList()) c.PadNets[pad] = "GND";
                    foreach (var t in board.Tracks) t.Net = "GND";
                    foreach (var v in board.Vias) v.Net = "GND";
                    foreach (var z in board.Zones) z.Net = "GND";
                    foreach (var h in board.MountingHoles.Where(h => h.Plated)) h.Net = "GND";
                    string file = Path.Combine(dir, seed + ".kicad_pcb"), plots = Path.Combine(dir, seed.ToString(CultureInfo.InvariantCulture));
                    File.WriteAllText(file, KiCadExporter.ExportPcb(board, "x"));
                    KiCad($"pcb export gerbers --use-drill-file-origin --no-protel-ext --disable-aperture-macros -o \"{plots}/\" \"{file}\"");
                    KiCad($"pcb export drill --drill-origin plot --excellon-separate-th -u mm -o \"{plots}/\" \"{file}\"");
                    KiCad($"pcb upgrade --force \"{file}\"");
                    var changes = BoardDiff.Compare(board, KiCadBoardImport.Read(File.ReadAllText(file)));
                    Assert.True(changes.Count == 0, $"board {seed}: {Say(changes)}");

                    var report = GerberCheck.Check(board, Directory.GetFiles(plots).Where(f => !f.EndsWith("gbrjob", StringComparison.Ordinal)).ToDictionary(f => Path.GetFileName(f), File.ReadAllText), 0.03);
                    var layers = report.Layers.Where(l => l.Function.Split(',')[0] is "Copper" or "Soldermask" or "Paste" or "Profile").ToList();
                    Assert.Equal(board.LayerCount + 5, layers.Count);
                    Assert.All(layers, l => Assert.True(l.Differences.Count + l.Warnings.Count == 0, $"board {seed} {l.File}: {l.ExpectedArea:F2} / {l.FileArea:F2} mm² {string.Join("; ", l.Warnings)}"));
                    Assert.NotEmpty(report.Drills);
                    Assert.All(report.Drills, d => Assert.True(d.Ok, $"board {seed} {d.File}: {string.Join("; ", d.Problems)}"));
                });
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        private static void KiCad(string arguments)
        {
            using var p = Process.Start(new ProcessStartInfo(KiCadSchematicImportTests.KiCadCli!, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var error = p.StandardError.ReadToEndAsync();
            string said = p.StandardOutput.ReadToEnd();
            Assert.True(p.WaitForExit(120000) && p.ExitCode == 0, arguments + ": " + said + error.Result);
        }

        private static KiCadLayout Drawn(string body) => KiCadBoardImport.Read("(kicad_pcb (version 20240108) (general (thickness 1.6)) (layers (0 \"F.Cu\" signal) (31 \"B.Cu\" signal))\n" + body + "\n)");

        private static string Edge(string head, string rest) => $"({head} {rest} (stroke (width 0.05) (type default)) (layer \"Edge.Cuts\"))\n";

        private static double Area(BoardDocument b)
        {
            var ring = b.OutlinePolygon();
            double area = 0;
            for (int i = 0; i < ring.Count; i++) area += ring[i].X * ring[(i + 1) % ring.Count].Y - ring[(i + 1) % ring.Count].X * ring[i].Y;
            return Math.Abs(area / 2);
        }

        [Theory]
        [InlineData("a round board", 1256.637, 20.0)]
        [InlineData("a slot", 1114.159, 10.0)]
        [InlineData("a bite out of a side", 1960.730, null)]
        [InlineData("a rounded rectangle", 1997.854, 1.5811)]
        [InlineData("a curved side", 1650, null)]
        public void ABoardOfAnyShapeIsTakenAsItIsDrawn(string shape, double area, double? radius)
        {
            string edges = shape switch
            {
                "a round board" => Edge("gr_circle", "(center 100 80) (end 120 80)"),
                "a slot" => Edge("gr_line", "(start 110 50) (end 150 50)") + Edge("gr_arc", "(start 150 50) (mid 160 60) (end 150 70)") + Edge("gr_line", "(start 110 70) (end 150 70)") + Edge("gr_arc", "(start 110 50) (mid 100 60) (end 110 70)"),
                "a bite out of a side" => Edge("gr_line", "(start 0 0) (end 20 0)") + Edge("gr_arc", "(start 20 0) (mid 25 5) (end 30 0)") + Edge("gr_line", "(start 50 0) (end 30 0)") + Edge("gr_line", "(start 50 0) (end 50 40)") + Edge("gr_line", "(start 50 40) (end 0 40)") + Edge("gr_line", "(start 0 40) (end 0 0)"),
                "a rounded rectangle" => Edge("gr_rect", "(start 10 10) (end 60 50) (radius 1.58114)"),
                _ => Edge("gr_line", "(start 0 0) (end 60 0)") + Edge("gr_line", "(start 60 0) (end 60 30)") + Edge("gr_line", "(start 60 30) (end 0 30)") + Edge("gr_curve", "(pts (xy 0 30) (xy 10 20) (xy 10 10) (xy 0 0))")   // x = 30 t (1 − t), y = 30 − 30 t: 150 mm² off the side
            };
            var board = new BoardDocument();
            var layout = Drawn(edges);
            Assert.Empty(layout.Warnings);
            BoardDiff.Apply(board, layout);
            _out.WriteLine(FormattableString.Invariant($"{shape}: {board.Width} × {board.Height} mm, {board.Outline.Count} corners, {Area(board):F3} mm² ({area:F3})"));
            Assert.InRange(Area(board), area * 0.999, area * 1.001);
            Assert.Equal(radius == null, board.Outline.Count > 0);
            if (radius is double r) Assert.Equal(r, board.CornerRadius, 4);   // a plain board with round corners, a disc and a slot too
            Assert.Empty(BoardDiff.Compare(board, layout));
        }

        [Fact]
        public void WhatThisBoardCannotHoldIsTold()
        {
            var layout = Drawn(Edge("gr_rect", "(start 0 0) (end 50 40)") + Edge("gr_circle", "(center 20 20) (end 25 20)")
                + "(gr_text \"copper\" (at 5 5) (layer \"F.Cu\") (effects (font (size 1 1) (thickness 0.15))))\n(gr_line (start 1 1) (end 9 1) (stroke (width 0.1) (type solid)) (layer \"F.Mask\"))\n(gr_line (start 1 2) (end 9 2) (stroke (width 0.1) (type solid)) (layer \"F.Mask\"))");
            foreach (var w in layout.Warnings) _out.WriteLine(w);
            Assert.Equal(3, layout.Warnings.Count);
            Assert.Contains(layout.Warnings, w => w.Contains("1 kesik"));
            Assert.Contains(layout.Warnings, w => w.StartsWith("F.Mask katmanındaki 2", StringComparison.Ordinal));
            Assert.Empty(layout.Texts.Concat<object>(layout.Graphics));
            Assert.Contains(Drawn(Edge("gr_line", "(start 0 0) (end 50 0)") + Edge("gr_line", "(start 50 0) (end 50 40)")).Warnings, w => w.Contains("kapanmıyor"));
        }

        [Fact]
        public void ATextHeldByItsSideStandsWhereKiCadPutsIt()
        {
            string Text(string at, string justify) => $"(gr_text \"ABCD\" (at {at}) (layer \"F.SilkS\") (effects (font (size 2 2) (thickness 0.2)){justify}))\n";
            var t = Drawn(Edge("gr_rect", "(start 0 0) (end 50 40)") + Text("10 10", "") + Text("10 10", " (justify left)") + Text("10 10 90", " (justify right)") + Text("10 10", " (justify left top)")).Texts;
            double half = (4 * 5.5 - 1.5) * 2 / 6 / 2;
            Assert.Equal((10.0, 10.0, 0), (t[0].X, t[0].Y, t[0].Rotation));
            Assert.Equal((Math.Round(10 + half, 6), 10.0), (Math.Round(t[1].X, 6), Math.Round(t[1].Y, 6)));
            Assert.Equal((10.0, Math.Round(10 + half, 6), 270), (Math.Round(t[2].X, 6), Math.Round(t[2].Y, 6), t[2].Rotation));   // read upwards, held by its end: it lies below
            Assert.Equal((Math.Round(10 + half, 6), 11.0), (Math.Round(t[3].X, 6), Math.Round(t[3].Y, 6)));
        }

        [Fact]
        public void KiCadsNamesForTheNetsAreThisBoardsOwn()
        {
            var board = new BoardDocument { Width = 50, Height = 40, CornerRadius = 0 };
            board.Components.Add(new BoardComponent { RefDes = "R1", FootprintId = "R0805", X = 10, Y = 10, PadNets = { ["1"] = "PWM", ["2"] = "GATE" } });
            board.Components.Add(new BoardComponent { RefDes = "R2", FootprintId = "R0805", X = 20, Y = 10, PadNets = { ["1"] = "GATE", ["2"] = "GND" } });
            string Part(string name, int x, string a, string b) => $"(footprint \"R0805\" (layer \"F.Cu\") (at {x} 10) (property \"Reference\" \"{name}\") (pad \"1\" smd rect (at -1 0) (size 1 1) (layers \"F.Cu\") (net \"{a}\")) (pad \"2\" smd rect (at 1 0) (size 1 1) (layers \"F.Cu\") (net \"{b}\")))\n";
            string Track(string net) => $"(segment (start 11 10) (end 19 10) (width 0.3) (layer \"F.Cu\") (net \"{net}\"))\n";
            var layout = Drawn(Edge("gr_rect", "(start 0 0) (end 50 40)") + Part("R1", 10, "/PWM", "Net-(R1-Pad2)") + Part("R2", 20, "Net-(R1-Pad2)", "GND") + Track("Net-(R1-Pad2)") + Track("/PWM"));
            var changes = BoardDiff.Compare(board, layout);
            foreach (var c in changes) _out.WriteLine(c.What + ": " + c.Text);
            Assert.All(changes, c => Assert.Equal("routed", c.What));
            BoardDiff.Apply(board, layout);
            Assert.Equal(new[] { "GATE", "PWM" }, board.Tracks.Select(t => t.Net).OrderBy(n => n, StringComparer.Ordinal));

            // a pad joined to another net there is told, not taken
            layout = Drawn(Edge("gr_rect", "(start 0 0) (end 50 40)") + Part("R1", 10, "PWM", "GATE") + Part("R2", 20, "GND", "GND"));
            var told = BoardDiff.Compare(board, layout).Single(c => c.What == "nets");
            Assert.False(told.Applies);
            Assert.StartsWith("R2 parçasının 1 pedi KiCad'de GND hattında (bu projede GATE", told.Text, StringComparison.Ordinal);
        }

        /// <summary>A board as KiCad 10 writes it: nets by name, a pour on two layers, a rule area, teardrops, a dimension and a group.</summary>
        [Fact]
        public void ABoardKiCadWroteIsRead()
        {
            const string pcb = """
                (kicad_pcb
                	(version 20260206)
                	(generator "pcbnew")
                	(generator_version "10.0")
                	(general (thickness 1.2) (legacy_teardrops no))
                	(layers (0 "F.Cu" signal) (4 "In1.Cu" signal) (6 "In2.Cu" signal) (2 "B.Cu" signal) (25 "Edge.Cuts" user))
                	(setup
                		(stackup
                			(layer "F.Mask" (type "Top Solder Mask") (color "Black") (thickness 0.01))
                			(layer "F.Cu" (type "copper") (thickness 0.07))
                			(layer "dielectric 1" (type "prepreg") (thickness 0.1) (material "FR4") (epsilon_r 4.2) (loss_tangent 0.015))
                			(layer "In1.Cu" (type "copper") (thickness 0.035))
                			(layer "dielectric 2" (type "core") (thickness 0.77) (material "FR4") (epsilon_r 4.6) (loss_tangent 0.02))
                			(layer "In2.Cu" (type "copper") (thickness 0.035))
                			(layer "dielectric 3" (type "prepreg") (thickness 0.1) (material "FR4") (epsilon_r 4.2) (loss_tangent 0.015))
                			(layer "B.Cu" (type "copper") (thickness 0.07))
                			(copper_finish "ENIG")
                		)
                		(aux_axis_origin 100 90)
                	)
                	(footprint "RobotWin:R0805" (locked yes) (layer "B.Cu") (uuid "11111111-0000-0000-0000-000000000001") (at 110 60 -90) (property "Reference" "R1") (property "Value" "4k7")
                		(pad "1" smd rect (at -1 0 270) (size 1 1.3) (layers "B.Cu" "B.Mask" "B.Paste") (net "GND"))
                		(pad "2" smd rect (at 1 0 270) (size 1 1.3) (layers "B.Cu" "B.Mask" "B.Paste") (net "unconnected-(R1-Pad2)")))
                	(gr_rect (start 100 50) (end 150 90) (stroke (width 0.05) (type default)) (fill no) (layer "Edge.Cuts") (uuid "11111111-0000-0000-0000-000000000002"))
                	(dimension (type orthogonal) (layer "Dwgs.User") (uuid "11111111-0000-0000-0000-000000000003") (pts (xy 100 50) (xy 150 60)) (height -5) (orientation 0)
                		(format (prefix "") (suffix "") (units 3) (units_format 0) (precision 4) (suppress_zeroes yes))
                		(style (thickness 0.1) (arrow_length 1.27) (text_position_mode 0) (arrow_direction outward) (extension_height 0.58642) (extension_offset 0.5) (keep_text_aligned yes))
                		(gr_text "50" (at 125 43.85 0) (layer "Dwgs.User") (uuid "11111111-0000-0000-0000-000000000003") (effects (font (size 1.2 1.2) (thickness 0.15)))))
                	(via blind (at 120 70) (size 0.6) (drill 0.3) (layers "F.Cu" "In1.Cu") (net "GND") (uuid "11111111-0000-0000-0000-000000000004"))
                	(zone (net "GND") (layers "F&B.Cu") (uuid "11111111-0000-0000-0000-000000000005") (name "ground") (hatch edge 0.5) (priority 3) (connect_pads yes (clearance 0.4)) (min_thickness 0.2)
                		(fill yes (thermal_gap 0.3) (thermal_bridge_width 0.6) (island_removal_mode 2) (island_area_min 4))
                		(polygon (pts (xy 105 55) (arc (start 145 55) (mid 148.535534 56.464466) (end 150 60)) (xy 150 85) (xy 105 85))))
                	(zone (net "GND") (layer "F.Cu") (uuid "11111111-0000-0000-0000-000000000006") (name "$teardrop_padvia$") (hatch full 0.1) (attr (teardrop (type padvia))) (connect_pads yes (clearance 0)) (min_thickness 0.0254)
                		(fill yes) (polygon (pts (xy 119 70) (xy 120 70.3) (xy 120 69.7))))
                	(zone (layers "In1.Cu" "In2.Cu") (uuid "11111111-0000-0000-0000-000000000007") (name "antenna") (hatch full 0.5) (connect_pads (clearance 0)) (min_thickness 0.25)
                		(keepout (tracks not_allowed) (vias allowed) (pads allowed) (copperpour not_allowed) (footprints not_allowed)) (placement (enabled no) (sheetname ""))
                		(fill (thermal_gap 0.5) (thermal_bridge_width 0.5)) (polygon (pts (xy 130 60) (xy 140 60) (xy 140 70))))
                	(group "input" (uuid "11111111-0000-0000-0000-000000000008") (members "11111111-0000-0000-0000-000000000001" "11111111-0000-0000-0000-000000000004"))
                	(embedded_fonts no)
                )
                """;
            var layout = KiCadBoardImport.Read(pcb);
            Assert.Empty(layout.Warnings);
            var board = new BoardDocument { Width = 50, Height = 40, CornerRadius = 0 };
            board.Components.Add(new BoardComponent { RefDes = "R1", FootprintId = "R0805", Value = "10k", PadNets = { ["1"] = "GND" } });
            var changes = BoardDiff.Compare(board, layout);
            foreach (var c in changes) _out.WriteLine(c.What + ": " + c.Text);
            Assert.Equal(new[] { "R1 KiCad'de 4k7 değerinde (bu projede 10k; değer şemadan gelir, değişmez)" }, changes.Where(c => !c.Applies).Select(c => c.Text));
            BoardDiff.Apply(board, layout);

            var r1 = board.Components[0];
            Assert.Equal((10.0, 10.0, 90, CopperLayer.Bottom, true, "input"), (r1.X, r1.Y, r1.Rotation, r1.Side, r1.Locked, r1.Group));
            Assert.Equal((4, 1.2, 0.1, 4.2, 0.015, "ENIG", "Black"), (board.LayerCount, board.Stackup.Thickness, board.Stackup.PrepregThickness, board.Stackup.DielectricConstant, board.Stackup.LossTangent, board.Stackup.Finish, board.Stackup.MaskColor));
            Assert.Equal((70.0, 35.0), (board.Rules.CopperThicknessUm, board.Stackup.InnerCopperUm));
            Assert.Equal(new PcbPoint(0, 40), board.AuxOrigin);
            var via = Assert.Single(board.Vias);
            Assert.Equal((CopperLayer.Top, "input"), (via.StartLayer, via.Group));
            Assert.False(via.IsThrough(4));
            Assert.Equal(new[] { CopperLayer.Top, CopperLayer.Bottom }, board.Zones.Select(z => z.Layer));
            Assert.All(board.Zones, z => Assert.Equal(("GND", "ground", 3, 0.4, 0.2, 0.3, 0.6, ZonePadConnection.Solid, IslandRemoval.BelowArea, 4.0), (z.Net, z.Name, z.Priority, z.Clearance, z.MinWidth, z.ThermalGap, z.ThermalSpokeWidth, z.PadConnection, z.IslandRemoval, z.MinIslandArea)));
            Assert.All(board.Zones, z => Assert.Contains(z.Outline, p => Math.Abs(p.X - 48.5355) < 0.05 && Math.Abs(p.Y - 6.4645) < 0.05));   // its rounded corner followed
            var area = Assert.Single(board.RuleAreas);
            Assert.Equal((true, false, true, true, "antenna", 2), (area.NoTracks, area.NoVias, area.NoPour, area.NoParts, area.Name, area.Layers.Count));
            var d = Assert.Single(board.Dimensions);
            Assert.Equal((DimensionKind.Orthogonal, false, -5.0, 1.2, "50.00 mm"), (d.Kind, d.Vertical, d.Offset, d.TextSize, d.Label()));
            Assert.Single(BoardDiff.Compare(board, layout));   // only the value it keeps
        }
    }
}
