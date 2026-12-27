using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [belge-goruntu-kalan] Technical drawings: an orthographic view's lines, the hidden ones apart, measured against what a
    /// draughtsman draws (a plate with a taller block behind it: the block's sides hidden behind the plate for the plate's
    /// height; a cylinder from the side and from above); a part's sheet in three views with its sizes; an assembly's
    /// exploded view with its parts list.
    /// </summary>
    public sealed class HiddenLinesTests
    {
        private readonly ITestOutputHelper _out;

        public HiddenLinesTests(ITestOutputHelper output) => _out = output;

        private static MeshModel Join(params MeshModel[] parts)
        {
            var all = new MeshModel();
            foreach (var m in parts)
            {
                int b = all.Vertices.Count;
                all.Vertices.AddRange(m.Vertices);
                all.Indices.AddRange(m.Indices.Select(i => i + b));
            }

            return all;
        }

        private static (double Visible, double Hidden) Lengths(MeshModel m, Vec3 view, Vec3 up) =>
            (HiddenLines.Project(m, view, up).Where(s => s.Visible).Sum(s => s.Length) * 1000, HiddenLines.Project(m, view, up).Where(s => !s.Visible).Sum(s => s.Length) * 1000);

        [Fact]
        public void APlateHidesTheFootOfTheBlockBehindIt()
        {
            // the box alone: its outline, nothing hidden (its back edges lie under its front ones)
            var box = WorldDrawing.Box(new Vec3(0, 0, 0), new Vec3(0.040, 0.020, 0.010));
            var (bv, bh) = Lengths(box, WorldDrawing.Front, Vec3.UnitZ);
            _out.WriteLine($"box: visible {bv:F2} mm, hidden {bh:F2} mm");
            Assert.InRange(bv, 99.5, 100.5);
            Assert.InRange(bh, 0, 0.5);

            // a 40 × 10 plate in front of a 20 × 30 block: the block's sides go behind the plate for its 10 mm
            var plate = WorldDrawing.Box(new Vec3(0, 0, 0), new Vec3(0.040, 0.005, 0.010));
            var block = WorldDrawing.Box(new Vec3(0.010, 0.010, 0), new Vec3(0.030, 0.030, 0.030));
            var (v, h) = Lengths(Join(plate, block), WorldDrawing.Front, Vec3.UnitZ);
            _out.WriteLine($"plate and block: visible {v:F2} mm (100 + 60), hidden {h:F2} mm (2 × 10)");
            Assert.InRange(v, 159, 161.5);
            Assert.InRange(h, 18.5, 20.5);
            var hidden = HiddenLines.Project(Join(plate, block), WorldDrawing.Front, Vec3.UnitZ).Where(s => !s.Visible).ToList();
            Assert.All(hidden, s => Assert.True(Math.Abs(s.U1 - 0.010) < 1e-4 || Math.Abs(s.U1 - 0.030) < 1e-4, "a hidden line off the block's sides"));

            // seen from above nothing hides the block: its top is in full view, the plate's back edge goes under nothing
            var (tv, th) = Lengths(Join(plate, block), WorldDrawing.Top, Vec3.UnitY);
            _out.WriteLine($"from above: visible {tv:F2} mm, hidden {th:F2} mm");
            Assert.InRange(th, 0, 0.5);
        }

        [Fact]
        public void ACylinderIsItsOutlineFromTheSideAndACircleFromAbove()
        {
            var c = WorldDrawing.Cylinder(new Vec3(-0.010, -0.010, 0), new Vec3(0.010, 0.010, 0.030), 2);
            var (sv, sh) = Lengths(c, WorldDrawing.Front, Vec3.UnitZ);
            var (tv, th) = Lengths(c, WorldDrawing.Top, Vec3.UnitY);
            double circle = 2 * 72 * 10 * Math.Sin(Math.PI / 72);
            _out.WriteLine($"side: visible {sv:F2} mm (2 × 30 + 2 × 20), hidden {sh:F2}; above: visible {tv:F2} mm (its rim {circle:F2}), hidden {th:F2}");
            Assert.InRange(sv, 99, 101);
            Assert.InRange(sh, 0, 0.5);
            Assert.InRange(tv, circle - 0.2, circle + 0.2);
            Assert.InRange(th, 0, 0.5);

            var y = WorldDrawing.Cylinder(new Vec3(-0.010, 0, -0.010), new Vec3(0.010, 0.030, 0.010), 1);
            var (fv, _) = Lengths(y, WorldDrawing.Front, Vec3.UnitZ);   // along the eye: its rim
            Assert.InRange(fv, circle - 0.2, circle + 0.2);
        }

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void APartAndAnAssemblyAreDrawnOnASheet()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[" +
                "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.12,0.08,0.01],\"position\":[0,0,0],\"name\":\"Taban\",\"material\":\"aluminium\",\"fixed\":true}," +
                "{\"op\":\"add_body\",\"shape\":\"cylinder\",\"size\":[0.02,0.02,0.05],\"position\":[-0.03,0,0.01],\"name\":\"Direk 1\",\"material\":\"steel\"}," +
                "{\"op\":\"add_body\",\"shape\":\"cylinder\",\"size\":[0.02,0.02,0.05],\"position\":[0.03,0,0.01],\"name\":\"Direk 2\",\"material\":\"steel\"}]}");

            var d = Ok(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Taban\"}");
            Assert.Equal(120, (double)d["sizes_mm"]!["x"]!, 6);
            Assert.Equal(80, (double)d["sizes_mm"]!["y"]!, 6);
            Assert.Equal(10, (double)d["sizes_mm"]!["z"]!, 6);
            Assert.Equal("1:1", (string)d["scale"]!);   // 120 + 80 mm across and 10 + 80 mm down fit an A4 sheet at full size
            var svg = XDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String((string)d["data"]!)));
            var values = svg.Descendants().Where(e => (string?)e.Attribute("class") == "dim-value").Select(e => e.Value).ToList();
            Assert.Equal(new[] { "120", "10", "80" }, values);
            foreach (var view in new[] { "front", "top", "left", "iso" })
                Assert.Contains(svg.Descendants(), e => ((string?)e.Attribute("class") ?? "") == "visible " + view);
            Assert.Contains(svg.Descendants(), e => (string?)e.Attribute("class") == "title-value" && e.Value == "ALUMINIUM");   // the library's material by its English name, however it was asked for
            var pdf = Encoding.ASCII.GetString(Convert.FromBase64String((string)Ok(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Direk 1\",\"format\":\"pdf\"}")["data"]!));
            Assert.StartsWith("%PDF-1.4", pdf);
            Assert.Contains("/MediaBox [0 0 841.89 595.28]", pdf);

            // [teknik-resim] the post from above at full size: one circle, 20 mm across, a corner of its box at 0,0
            var cut = Ok(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Direk 1\",\"format\":\"dxf\"}");
            Assert.Equal((1, 0, 0), ((int)cut["circles"]!, (int)cut["arcs"]!, (int)cut["lines"]!));
            Assert.Contains("CIRCLE\r\n  8\r\nVISIBLE\r\n 10\r\n10\r\n 20\r\n10\r\n 30\r\n0\r\n 40\r\n10\r\n", Encoding.ASCII.GetString(Convert.FromBase64String((string)cut["data"]!)));
            Assert.Equal((0, 0, 4), ((int)(cut = Ok(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Direk 1\",\"format\":\"dxf\",\"view\":\"front\"}"))["circles"]!, (int)cut["arcs"]!, (int)cut["lines"]!));
            Assert.Empty((JsonArray)d["holes"]!);
            Assert.NotNull(Request(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Direk 1\",\"format\":\"dxf\",\"view\":\"iso\"}")["error"]);

            var a = Ok(s, "doc.render", "{\"kind\":\"assembly\",\"title\":\"Direkli taban\"}");
            var items = (JsonArray)a["items"]!;
            Assert.Equal(2, items.Count);   // the two posts are one item
            Assert.Equal(new[] { 1, 2 }, items.Select(x => (int)x!["quantity"]!).OrderBy(x => x).ToArray());
            var asvg = XDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String((string)a["data"]!)));
            Assert.Equal(2, asvg.Descendants().Count(e => (string?)e.Attribute("class") == "balloon"));
            Assert.Contains(asvg.Descendants(), e => (string?)e.Attribute("class") == "bom-cell" && e.Value == "STEEL");
            Assert.True((int)a["lines"]! > 20);
            Assert.NotNull(Request(s, "doc.render", "{\"kind\":\"drawing\",\"object\":\"Yok\"}")["error"]);
        }
    }
}
