using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Libraries;
using RobotTwin.CoreSim.Pcb;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    // [fritzing-ped] The pads of a Fritzing part's board picture, however its drawing program wrote them.
    [Trait("Category", "Libraries")]
    public class FritzingPadTests : IDisposable
    {
        private readonly string _tmp = Path.Combine(Path.GetTempPath(), "rw-fz-" + Guid.NewGuid().ToString("N"));

        public FritzingPadTests() => Directory.CreateDirectory(_tmp);

        public void Dispose()
        {
            if (Directory.Exists(_tmp)) Directory.Delete(_tmp, true);
        }

        private static string N(double v) => v.ToString("0.########", CultureInfo.InvariantCulture);

        private FritzingPart Read(string svg, string connectors, string name = "p")
        {
            Directory.CreateDirectory(Path.Combine(_tmp, "pcb"));
            File.WriteAllText(Path.Combine(_tmp, "pcb", name + ".svg"), svg);
            string fzp = Path.Combine(_tmp, name + ".fzp");
            File.WriteAllText(fzp, "<module moduleId=\"m\"><title>T</title><connectors>" + connectors + "</connectors><views><pcbView><layers image=\"pcb/" + name + ".svg\"/></pcbView></views></module>");
            return FritzingImporter.Read(fzp);
        }

        private static string Connector(int i, string svgId, bool hole, bool bottom = false) =>
            $"<connector id=\"connector{i}\" name=\"P{i}\" type=\"male\"><views><pcbView>" +
            (hole || bottom ? $"<p layer=\"copper0\" svgId=\"{svgId}\"/>" : string.Empty) + (bottom ? string.Empty : $"<p layer=\"copper1\" svgId=\"{svgId}\"/>") + "</pcbView></views></connector>";

        /// <summary>One pad as drawn: where it is (mm), how large, its hole; without a connector a hole of the part's body.</summary>
        private sealed record Drawn(double X, double Y, double W, double H, double Drill, PadShape Shape, bool Bottom = false, bool Connector = true);

        /// <summary>A part whose pads are known, written in one of the many ways drawing programs do.</summary>
        private static (string Svg, string Connectors, List<Drawn> Pads) RandomPart(int seed)
        {
            var r = new Random(seed);
            // the picture's size and its units to the millimetre
            double unit = new[] { 1000 / 25.4, 90 / 25.4, 72 / 25.4, 1, 10 }[r.Next(5)], w = 10 + 20 * r.NextDouble(), h = 10 + 20 * r.NextDouble();
            double ox = r.Next(2) == 0 ? 0 : 50 * r.NextDouble() - 25, oy = ox == 0 ? 0 : 30 * r.NextDouble();
            bool adobe = r.Next(5) == 0;
            string Size(double mm) => r.Next(4) switch { 0 => N(mm) + "mm", 1 => N(mm / 25.4) + "in", 2 => N(mm / 25.4 * (adobe ? 72 : 90)) + "px", _ => N(mm / 25.4 * 90) };
            var svg = new StringBuilder("<?xml version=\"1.0\"?>\n");
            if (adobe) svg.Append("<!-- Generator: Adobe Illustrator 15 -->\n<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\" [ <!ENTITY ns_svg \"http://www.w3.org/2000/svg\"> ]>\n");
            svg.Append($"<svg xmlns=\"{(adobe ? "&ns_svg;" : "http://www.w3.org/2000/svg")}\" width=\"{Size(w)}\" height=\"{Size(h)}\" viewBox=\"{N(ox)} {N(oy)} {N(w * unit)} {N(h * unit)}\">\n");
            var css = new StringBuilder();
            var body = new StringBuilder();
            var connectors = new List<string>();
            var pads = new List<Drawn>();
            int n = 2 + r.Next(7);
            for (int i = 0; i < n; i++)
            {
                double x = 1 + 8 * r.NextDouble(), y = 1 + 8 * r.NextDouble(), size = 1 + r.NextDouble();
                bool hole = r.Next(3) > 0;
                string id = r.Next(3) == 0 ? "c-" + i : $"connector{i}{(r.Next(2) == 0 ? "pin" : "pad")}";
                bool bottom = !hole && r.Next(4) == 0;
                connectors.Add(Connector(i, id, hole, bottom));
                double u = unit, k = 1;
                // its own coordinates: moved, scaled or turned about its middle
                string transform = string.Empty, outer = string.Empty;
                double cx = x * u + ox, cy = y * u + oy;
                int turn = 0;
                switch (r.Next(5))
                {
                    case 0:
                        turn = r.Next(4);
                        transform = $" transform=\"rotate({N(90 * turn)} {N(cx)},{N(cy)})\"";
                        break;
                    case 1:
                        k = 2;
                        transform = $" transform=\"matrix({N(1 / k)} 0 0 {N(1 / k)} {N(cx - 3)}{(cy - 7 < 0 ? "" : ",")}{N(cy - 7)})\"";
                        (cx, cy) = (3 * k, 7 * k);
                        break;
                    case 2:
                        outer = $" transform=\"translate({N(cx)} {N(cy)}) scale(1,-1)\"";
                        (cx, cy) = (0, 0);
                        break;
                    case 3:
                        turn = 1;
                        transform = $" transform=\"translate({N(cx)},{N(cy)}) matrix(0,1,-1,0,0,0)\"";
                        (cx, cy) = (0, 0);
                        break;
                }

                double s = u * k;
                string shape;
                if (hole)
                {
                    double drill = Math.Round(0.4 * size + 0.2, 3), ring = (size - drill) / 2, mid = (size + drill) / 4;   // the pen runs along the middle of the ring
                    double q = mid * s;
                    string round = r.Next(4) switch
                    {
                        0 => $"<path d=\"M{N(cx - q)},{N(cy)}a{N(q)},{N(q)} 0 1,0 {N(2 * q)},0 {N(q)},{N(q)} 0 1 0{N(-2 * q)} 0z\"",
                        1 => $"<path d=\"M{N(cx + q)} {N(cy)}c0 {N(0.5522848 * q)}{N(-0.4477152 * q)} {N(q)}{N(-q)} {N(q)}S{N(cx - q)} {N(cy + 0.5522848 * q)} {N(cx - q)} {N(cy)}s{N(0.4477152 * q)}{N(-q)} {N(q)}{N(-q)}S{N(cx + q)} {N(cy - 0.5522848 * q)} {N(cx + q)} {N(cy)}z\"",
                        2 => $"<ellipse cx=\"{N(cx)}\" cy=\"{N(cy)}\" rx=\"{N(q)}\" ry=\"{N(q)}\"",
                        _ => $"<circle cx=\"{N(cx)}\" cy=\"{N(cy)}\" r=\"{N(q)}\""
                    };
                    shape = round + Pen(r, i, css, ring * s, ref outer);
                    // some have a square drawn round the first hole
                    bool square = r.Next(4) == 0;
                    if (square)
                    {
                        shape = $"<g id=\"{id}\"{transform}>" + shape + "/>" + $"<rect x=\"{N(cx - q)}\" y=\"{N(cy - q)}\" width=\"{N(2 * q)}\" height=\"{N(2 * q)}\" fill=\"none\" stroke=\"gold\" stroke-width=\"{N(ring * s)}\"/></g>";
                    }
                    else shape = shape + $" id=\"{id}\"{transform}/>";
                    pads.Add(new Drawn(x, y, size, size, drill, square ? PadShape.Rect : PadShape.Circle));
                }
                else
                {
                    double pw = size, ph = 0.4 * size, a = pw * s, b = ph * s;
                    bool rounded = r.Next(3) == 0;
                    shape = (rounded, r.Next(3)) switch
                    {
                        (true, _) => $"<rect x=\"{N(cx - a / 2)}\" y=\"{N(cy - b / 2)}\" width=\"{N(a)}\" height=\"{N(b)}\" rx=\"{N(b / 2)}\"",
                        (_, 0) => $"<polygon points=\"{N(cx - a / 2)},{N(cy - b / 2)} {N(cx + a / 2)},{N(cy - b / 2)} {N(cx + a / 2)},{N(cy + b / 2)} {N(cx - a / 2)},{N(cy + b / 2)}\"",
                        (_, 1) => $"<path d=\"M{N(cx - a / 2)} {N(cy - b / 2)}h{N(a)}v{N(b)}H{N(cx - a / 2)}z\"",
                        _ => $"<rect x=\"{N(cx - a / 2)}\" y=\"{N(cy - b / 2)}\" width=\"{N(a)}\" height=\"{N(b)}\""
                    } + $" fill=\"gold\" stroke=\"none\" id=\"{id}\"{transform}/>";
                    if (turn % 2 == 1) (pw, ph) = (ph, pw);
                    pads.Add(new Drawn(x, y, pw, ph, 0, rounded ? PadShape.Oval : PadShape.Rect, bottom));
                }

                body.Append($"<g{outer}>{shape}</g>\n");
            }

            // holes for the body's screws and pegs, some with a ring round them, some without a name
            for (int k = r.Next(3); k > 0; k--)
            {
                double x = 1 + 8 * r.NextDouble(), y = 1 + 8 * r.NextDouble(), drill = 1 + 2 * r.NextDouble(), ring = r.Next(2) * 0.4;
                body.Append($"<circle{(r.Next(2) == 0 ? $" id=\"nonconn{k}\"" : string.Empty)} cx=\"{N(x * unit + ox)}\" cy=\"{N(y * unit + oy)}\" r=\"{N((drill + ring) / 2 * unit)}\" stroke-width=\"{N(ring * unit)}\"/>\n");
                pads.Add(new Drawn(x, y, drill + 2 * ring, drill + 2 * ring, drill, PadShape.Circle, Connector: false));
            }

            if (css.Length > 0) svg.Append("<style type=\"text/css\">\n" + css + "</style>\n");
            svg.Append("<g id=\"copper1\"><g id=\"copper0\">\n").Append(body).Append("</g></g></svg>");
            return (svg.ToString(), string.Concat(connectors.OrderBy(_ => r.Next())), pads);
        }

        /// <summary>The pen of a ring said as an attribute, a style, a class or by the group round it.</summary>
        private static string Pen(Random r, int i, StringBuilder css, double width, ref string outer)
        {
            switch (r.Next(4))
            {
                case 0: return $" style=\"fill:none;stroke:#f7bd13;stroke-width:{N(width)}\"";
                case 1:
                    css.Append($"  .st{i}{{fill:none;stroke:#F7BD13;stroke-width:{N(width)};}}\n");
                    return $" class=\"st{i}\"";
                case 2:
                    outer += $" fill=\"none\" stroke=\"#F7BD13\" stroke-width=\"{N(width)}\"";
                    return string.Empty;
                default: return $" fill=\"none\" stroke=\"#F7BD13\" stroke-width=\"{N(width)}\"";
            }
        }

        [Fact]
        public void PadsAreReadHoweverTheyWereDrawn()
        {
            var wrong = new List<string>();
            for (int seed = 0; seed < 300; seed++)
            {
                var (svg, connectors, drawn) = RandomPart(seed);
                var part = Read(svg, connectors);
                if (part.Footprint is not { } fp || fp.Pads.Count != drawn.Count)
                {
                    wrong.Add($"{seed}: {part.Footprint?.Pads.Count ?? 0}/{drawn.Count} pads\n{part.Log}");
                    continue;
                }

                double mx = (drawn.Min(p => p.X) + drawn.Max(p => p.X)) / 2, my = (drawn.Min(p => p.Y) + drawn.Max(p => p.Y)) / 2;
                for (int i = 0; i < drawn.Count; i++)
                {
                    var want = drawn[i];
                    var got = want.Connector ? fp.Pads.Single(p => p.Name == (i + 1).ToString(CultureInfo.InvariantCulture)) : fp.Pads.Where(p => p.Name.Length == 0).OrderBy(p => Math.Abs(p.X + mx - want.X) + Math.Abs(p.Y + my - want.Y)).First();
                    double off = new[] { got.X - want.X + mx, got.Y - want.Y + my, got.Width - want.W, got.Height - want.H, got.Drill - want.Drill }.Max(Math.Abs);
                    if (off > 0.004 || got.Shape != want.Shape || (got.Layer == CopperLayer.Bottom) != want.Bottom || got.NonPlated != (!want.Connector && want.W - want.Drill < 0.001)) wrong.Add($"{seed} pad {i + 1}: {got.X + mx:0.###};{got.Y + my:0.###} {got.Width:0.###}x{got.Height:0.###} d{got.Drill:0.###} {got.Shape}, drawn {want}");
                }
            }

            Assert.True(wrong.Count == 0, wrong.Count + " wrong\n" + string.Join("\n", wrong.Take(12)));
        }

        [Fact]
        public void AConnectorWithoutAPadIsNamedAndTheOthersKeepTheirs()
        {
            var part = Read("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1in\" height=\"1in\" viewBox=\"0 0 1000 1000\"><circle id=\"connector0pin\" cx=\"100\" cy=\"100\" r=\"30\" stroke-width=\"20\"/>" +
                            "<rect id=\"connector2pin\" x=\"260\" y=\"80\" width=\"80\" height=\"40\"/></svg>", Connector(0, "connector0pin", true) + Connector(1, "connector1pin", true) + Connector(2, "connector2pin", false));
            Assert.Equal(new[] { "1", "3" }, part.Footprint!.Pads.Select(p => p.Name));
            Assert.Equal(5.08, part.Footprint.Pads[1].X - part.Footprint.Pads[0].X, 6);
            Assert.Equal((2 * 30 - 20) * 0.0254, part.Footprint.Pads[0].Drill, 6);
            Assert.Contains(part.Log.Issues, i => i.Severity == IssueSeverity.Warning && i.Message.EndsWith(": P1", StringComparison.Ordinal));

            var spec = FritzingImporter.ToCustomPart(part, new ImportLog())!.Definition!;
            Assert.Equal(new[] { "1", "", "3" }, spec.Pins.Select(p => p.Pad));
            Assert.False(spec.Validate(part.Footprint, new Design.PartLibrary()).HasErrors);
        }

        [Fact]
        public void TheLegendIsThePicturesOwn()
        {
            const string head = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20mm\" height=\"10mm\" viewBox=\"0 0 20 10\">";
            const string pads = "<circle id=\"a\" cx=\"2\" cy=\"8\" r=\"0.7\" stroke-width=\"0.5\"/><circle id=\"b\" cx=\"6\" cy=\"8\" r=\"0.7\" stroke-width=\"0.5\"/>";
            string two = Connector(0, "a", true) + Connector(1, "b", true);

            // pads in a corner of the picture: the legend stays where it was drawn, and the courtyard holds it
            var drawn = Read(head + "<g id=\"silkscreen\"><rect x=\"1\" y=\"1\" width=\"18\" height=\"8\" fill=\"none\" stroke=\"#fff\" stroke-width=\"0.2\"/></g>" + pads + "</svg>", two).Footprint!;
            Assert.Equal(4, drawn.Silkscreen.Count);
            Assert.Equal((-3, 15, -7, 1), (drawn.Silkscreen.Min(s => Math.Min(s.X1, s.X2)), drawn.Silkscreen.Max(s => Math.Max(s.X1, s.X2)), drawn.Silkscreen.Min(s => Math.Min(s.Y1, s.Y2)), drawn.Silkscreen.Max(s => Math.Max(s.Y1, s.Y2))));
            Assert.True(drawn.CourtyardMinX < -3 && drawn.CourtyardMaxX > 15 && drawn.CourtyardMinY < -7 && drawn.CourtyardMaxY > 1);

            // what is written there is written, turned as it was, its foot where it stood
            var words = Read(head + "<g id=\"silkscreen\"><text transform=\"matrix(0 -1 1 0 10 9)\" font-size=\"2\">LT</text></g>" + pads + "</svg>", two, "w").Footprint!;
            Assert.Equal(4, words.Silkscreen.Count);   // an L is two strokes, a T two
            Assert.Equal((6 - 1.4, 6.0), (words.Silkscreen.Min(s => Math.Min(s.X1, s.X2)), words.Silkscreen.Max(s => Math.Max(s.X1, s.X2))));   // 1.4 mm tall letters standing on x = 10
            Assert.Equal(1, words.Silkscreen.Max(s => Math.Max(s.Y1, s.Y2)));

            // without one the picture's frame stands in, round the pads where they are
            var frame = Read(head + pads + "</svg>", two, "q").Footprint!;
            Assert.Equal((-4, 16, -8, 2), (frame.Silkscreen.Min(s => s.X1), frame.Silkscreen.Max(s => s.X1), frame.Silkscreen.Min(s => s.Y1), frame.Silkscreen.Max(s => s.Y1)));
        }

        [Fact]
        public void AConnectorsOwnViewIsNotTakenForThePicture()
        {
            // the connectors stand before the part's views, and each has a pcbView of its own
            var part = Read("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1in\" height=\"1in\" viewBox=\"0 0 100 100\"><circle id=\"x7\" cx=\"10\" cy=\"10\" r=\"3\" stroke-width=\"2\"/></svg>", Connector(0, "x7", true));
            Assert.Equal(1.016, part.Footprint!.Pads.Single().Drill, 4);
        }

        [Fact]
        public void LegsJoinedInsideThePartAreJoinedInTheCircuit()
        {
            // four gates in one body name the part's connectors again, each its own; the part has four legs, two and two joined
            const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1in\" height=\"1in\" viewBox=\"0 0 100 100\"><circle id=\"connector0pin\" cx=\"10\" cy=\"10\" r=\"3\" stroke-width=\"2\"/><circle id=\"connector1pin\" cx=\"20\" cy=\"10\" r=\"3\" stroke-width=\"2\"/>" +
                               "<circle id=\"connector2pin\" cx=\"30\" cy=\"10\" r=\"3\" stroke-width=\"2\"/><circle id=\"connector3pin\" cx=\"40\" cy=\"10\" r=\"3\" stroke-width=\"2\"/></svg>";
            string legs = string.Concat(Enumerable.Range(0, 4).Select(i => Connector(i, $"connector{i}pin", true)));
            var part = Read(svg, legs + "</connectors><schematic-subparts><subpart id=\"a\"><connectors><connector id=\"connector0\"/><connector id=\"connector1\"/></connectors></subpart></schematic-subparts>" +
                                 "<buses><bus id=\"b0\"><nodeMember connectorId=\"connector0\"/><nodeMember connectorId=\"connector3\"/></bus><bus id=\"b1\"><nodeMember connectorId=\"connector1\"/><nodeMember connectorId=\"connector2\"/></bus></buses><connectors>");
            Assert.Equal(4, part.Connectors.Count);
            var spec = FritzingImporter.ToCustomPart(part, new ImportLog())!.Definition!;
            var library = new Design.PartLibrary();
            Assert.False(spec.Validate(part.Footprint, library).HasErrors, spec.Validate(part.Footprint, library).ToString());

            var circuit = new Analog.AnalogCircuit();
            var def = spec.ToDefinition("fz", "fz", "", "", part.Footprint!.Id, library);
            def.Build!(new Design.PartBuildContext("X1", circuit, pin => circuit.Node(pin), library.ResolveParameters(def, null, null), new List<Analog.AnalogDevice>()));
            circuit.Add(new Analog.Devices.VoltageSource("V1", circuit.Node("P0"), circuit.Node("0"), 5));
            circuit.Add(new Analog.Devices.Resistor("R1", circuit.Node("P3"), circuit.Node("P1"), 100));
            circuit.Add(new Analog.Devices.Resistor("R2", circuit.Node("P2"), circuit.Node("0"), 100));
            var sim = new Analog.AnalogSimulator(circuit);
            sim.Initialize();
            Assert.True(sim.SolveOperatingPoint());
            Assert.Equal(5, sim.NodeVoltage("P3"), 3);     // through the part, and back through it
            Assert.Equal(2.5, sim.NodeVoltage("P2"), 3);
        }

        [Fact]
        public void APartOfHundredsOfConnectorsIsTakenWithoutABoardPicture()
        {
            var part = new FritzingPart { Title = "Breadboard" };
            for (int i = 0; i < 830; i++) part.Connectors.Add(($"connector{i}", $"P{i}", "female", string.Empty));
            var made = FritzingImporter.ToCustomPart(part, new ImportLog())!;
            Assert.Equal(830, made.Footprint!.Pads.Select(p => (p.X, p.Y)).Distinct().Count());
            Assert.False(made.Definition!.Validate(made.Footprint.ToFootprint(), new Design.PartLibrary()).HasErrors);
        }

        [Fact]
        public void ShapesHaveTheirAreaAndPlace()
        {
            static double Area(string shape, double unit = 1)
            {
                var svg = SvgShapes.Read($"<svg width=\"100mm\" height=\"100mm\" viewBox=\"0 0 {N(100 * unit)} {N(100 * unit)}\"><g transform=\"translate(3,-4)rotate(30)\">{shape}</g></svg>");
                var ring = svg.Outline(svg.ShapesOf(svg.Root).Single()).Single();
                Assert.True(ring.Closed);
                double a = 0;
                for (int i = 0, j = ring.Points.Count - 1; i < ring.Points.Count; j = i++) a += (ring.Points[j].X * ring.Points[i].Y - ring.Points[i].X * ring.Points[j].Y) / 2;
                return Math.Abs(a);
            }

            Assert.Equal(24, Area("<rect x=\"1\" y=\"2\" width=\"6\" height=\"4\"/>"), 9);
            Assert.Equal(24 - (4 - Math.PI), Area("<rect x=\"1\" y=\"2\" width=\"6\" height=\"4\" rx=\"1\"/>"), 0.02);
            Assert.Equal(Math.PI * 6, Area("<ellipse cx=\"5\" cy=\"5\" rx=\"3\" ry=\"2\"/>"), 0.05);
            Assert.Equal(6, Area("<polygon points=\"0,0 4,0 0,3\"/>"), 9);
            Assert.Equal(6, Area("<path d=\"m1 1 4 0-4 3z\"/>"), 9);                                        // pairs after a move are lines; "0-4" is two numbers
            Assert.Equal(6, Area("<path d=\"M1,1L5,1L1,4L1,1\" />".Replace("L1,1\"", "L1,1Z\"")), 9);
            Assert.Equal(Math.PI * 25 / 2, Area("<path d=\"M0 0A5 5 0 0110 0z\"/>"), 0.1);                     // the flags run into the numbers after them
            Assert.Equal(Math.PI * 25 / 2, Area("<path d=\"M0 0A1 1 0 0 1 10 0z\"/>"), 0.1);                   // radii too small grow until they reach
            Assert.Equal(2.0 / 3 * 10 * 2.5, Area("<path d=\"M0 0Q5 5 10 0z\"/>"), 0.1);
            Assert.Equal(24, Area("<rect x=\"10\" y=\"20\" width=\"60\" height=\"40\"/>", 10), 9);
        }
    }
}
