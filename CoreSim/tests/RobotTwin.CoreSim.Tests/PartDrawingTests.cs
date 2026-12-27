using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[teknik-resim] A part's holes read from its surface, on its sheet and in its DXF.</summary>
    public sealed class PartDrawingTests
    {
        private readonly ITestOutputHelper _out;

        public PartDrawingTests(ITestOutputHelper o) => _out = o;

        private static PolyMesh At(PolyMesh m, double x, double y, double z)
        {
            m.Transform(Affine.Translate(new Vec3(x, y, z)));
            return m;
        }

        private static PolyMesh Along(PolyMesh m, Vec3 axis, double x, double y, double z)
        {
            // the primitive stands along z: y and z, or x and z, change places
            var turned = new PolyMesh();
            foreach (var v in m.Vertices) turned.Vertices.Add(axis.X > 0.5 ? new Vec3(v.Z, v.X, v.Y) : new Vec3(v.Y, v.Z, v.X));
            foreach (var f in m.Faces) turned.Faces.Add(f);
            return At(turned, x, y, z);
        }

        private static PolyMesh Plate(int segments) => Csg.Difference(Csg.Difference(Csg.Difference(PrimitiveBuilder.Box(80, 50, 10),
            At(PrimitiveBuilder.Cylinder(3, 30, segments), -25, 10, 0)),            // through
            At(PrimitiveBuilder.Cylinder(4, 12, segments), 20, -12, 5)),            // 6 deep from the top: 12 long, half of it over the face, 1 more
            Csg.Union(At(PrimitiveBuilder.Cylinder(2, 30, segments), 5, 15, 0), At(PrimitiveBuilder.Cylinder(5, 8, segments), 5, 15, 5)));   // a hole and its seat, 4 deep

        [Theory]
        [InlineData(24)]
        [InlineData(64)]
        public void ThroughBlindAndSeatedHolesAreFound(int segments)
        {
            var holes = PartHoles.Of(Plate(segments).ToMeshModel()).OrderBy(h => h.Diameter).ToList();
            foreach (var h in holes) _out.WriteLine($"Ø{h.Diameter * 1000:F4} depth {h.Depth * 1000:F4} {(h.Through ? "through" : "blind")} at {h.At.X * 1000:F4} {h.At.Y * 1000:F4} {h.At.Z * 1000:F4}, axis {h.Axis.Z:F3}");
            Assert.Equal(4, holes.Count);
            void Is(PartHole h, double diameter, double depth, bool through, double x, double y)
            {
                Assert.InRange(h.Diameter * 1000, diameter - 1e-3, diameter + 1e-3);
                Assert.InRange(h.Depth * 1000, depth - 1e-3, depth + 1e-3);
                Assert.Equal(through, h.Through);
                Assert.InRange(h.At.X * 1000, x - 1e-3, x + 1e-3);
                Assert.InRange(h.At.Y * 1000, y - 1e-3, y + 1e-3);
                if (!through) Assert.True(h.Axis.Z > 0.999999, "a blind hole's axis goes out through its mouth");
            }

            Is(holes[0], 4, 6, true, 5, 15);
            Is(holes[1], 6, 10, true, -25, 10);
            Is(holes[2], 8, 6, false, 20, -12);
            Is(holes[3], 10, 4, false, 5, 15);
        }

        [Fact]
        public void HolesFromTheSidesAndFromBelowAreFound()
        {
            var block = Csg.Difference(Csg.Difference(Csg.Difference(PrimitiveBuilder.Box(40, 30, 20),
                Along(PrimitiveBuilder.Cylinder(2.5, 60, 32), Vec3.UnitX, 0, 5, 2)),
                Along(PrimitiveBuilder.Cylinder(1.5, 20, 32), Vec3.UnitY, 10, -15, -5)),   // 10 deep from the front
                At(PrimitiveBuilder.Cylinder(3, 10, 32), -12, -8, -10));                    // 5 deep from below
            var drawn = WorldDrawing.HolesOf(block.ToMeshModel(), out int tilted);
            foreach (var h in drawn) _out.WriteLine($"{h.Name} {h.View} Ø{h.DiameterMm:F3} {h.DepthMm:F3} through {h.Through} far {h.FarSide} x {h.XMm:F3} y {h.YMm:F3}");
            Assert.Equal(0, tilted);
            Assert.Equal(3, drawn.Count);
            var front = Assert.Single(drawn, h => h.View == "front");
            Assert.Equal((3.0, 10.0, false, false), (Math.Round(front.DiameterMm, 3), Math.Round(front.DepthMm, 3), front.Through, front.FarSide));
            Assert.Equal((30.0, 5.0), (Math.Round(front.XMm, 3), Math.Round(front.YMm, 3)));
            var left = Assert.Single(drawn, h => h.View == "left");   // seen from the left, y runs to the left
            Assert.Equal((5.0, 40.0, true, 10.0, 12.0), (Math.Round(left.DiameterMm, 3), Math.Round(left.DepthMm, 3), left.Through, Math.Round(left.XMm, 3), Math.Round(left.YMm, 3)));
            var top = Assert.Single(drawn, h => h.View == "top");
            Assert.Equal((6.0, 5.0, false, true, 8.0, 7.0), (Math.Round(top.DiameterMm, 3), Math.Round(top.DepthMm, 3), top.Through, top.FarSide, Math.Round(top.XMm, 3), Math.Round(top.YMm, 3)));
        }

        /// <summary>[delik-kaba] A mesh made lighter: a hole's corners off their circle, its two ends turned against each other.</summary>
        [Fact]
        public void HolesOfARoughMeshAreFoundToo()
        {
            var random = new Random(77);
            int missed = 0;
            double worst = 0, off = 0;
            for (int k = 0; k < 300; k++)
            {
                double r = 0.8 + 6 * random.NextDouble(), x = -10 + 20 * random.NextDouble(), y = -6 + 12 * random.NextDouble(), high = 3 + 15 * random.NextDouble();
                int n = random.Next(11, 40);
                var part = Csg.Difference(PrimitiveBuilder.Box(60, 40, high), At(PrimitiveBuilder.Cylinder(r, 40, n), x, y, 0)).ToMeshModel();
                for (int i = 0; i < part.Vertices.Count; i++)
                {
                    var p = part.Vertices[i] * 1000;
                    double dx = p.X - x, dy = p.Y - y, far = Math.Sqrt(dx * dx + dy * dy);
                    if (Math.Abs(far - r) > 0.01) continue;
                    double turn = Math.Atan2(dy, dx) + (p.Z > 0 ? 0.35 * 2 * Math.PI / n : 0), at = r * (1 + 0.02 * (2 * Hash(p, 1) - 1));   // the same corner moves alike in every triangle
                    part.Vertices[i] = new Vec3(x + at * Math.Cos(turn), y + at * Math.Sin(turn), p.Z) / 1000;
                }

                var holes = PartHoles.Of(part);
                if (holes.Count != 1 || !holes[0].Through)
                {
                    missed++;
                    _out.WriteLine($"{k}: r {r:F3}, {n} sides, {high:F2} high: {holes.Count} holes");
                    continue;
                }

                worst = Math.Max(worst, Math.Abs(holes[0].Diameter * 500 / r - 1));
                off = Math.Max(off, Math.Sqrt(Math.Pow(holes[0].At.X * 1000 - x, 2) + Math.Pow(holes[0].At.Y * 1000 - y, 2)) / r);
            }

            _out.WriteLine($"missed {missed} of 300, the radius to {worst:P2}, the place to {off:P2} of it");
            Assert.Equal(0, missed);
            Assert.InRange(worst, 0, 0.012);
            Assert.InRange(off, 0, 0.015);

            static double Hash(Vec3 p, int seed) => new Random((int)((Math.Round(p.X * 1e4) * 7919 + Math.Round(p.Y * 1e4) * 104729 + Math.Round(p.Z * 1e4) * 1299709 + seed) % 2000000011)).NextDouble();
        }

        [Fact]
        public void AnOctagonAndATaperAreNoRoundHoles()
        {
            Assert.Empty(PartHoles.Of(Csg.Difference(PrimitiveBuilder.Box(60, 40, 10), PrimitiveBuilder.Cylinder(5, 30, 8)).ToMeshModel()));
            Assert.Empty(PartHoles.Of(Csg.Difference(PrimitiveBuilder.Box(60, 40, 10), PrimitiveBuilder.Cone(5, 8, 30, 32)).ToMeshModel()));
        }

        [Fact]
        public void ASlotABossAndABubbleAreNoHoles()
        {
            var slot = Csg.Union(Csg.Union(PrimitiveBuilder.Box(20, 6, 30), At(PrimitiveBuilder.Cylinder(3, 30, 48), 10, 0, 0)), At(PrimitiveBuilder.Cylinder(3, 30, 48), -10, 0, 0));
            var solid = Csg.Union(Csg.Difference(PrimitiveBuilder.Box(60, 40, 10), slot), At(PrimitiveBuilder.Cylinder(5, 12, 48), 20, 12, 10));
            solid = Csg.Difference(solid, At(PrimitiveBuilder.Cylinder(2, 4, 48), -20, 12, 0));
            Assert.Empty(PartHoles.Of(solid.ToMeshModel()));
        }

        /// <summary>A DXF read back: its entities with their codes.</summary>
        private static List<(string Kind, Dictionary<int, double> V)> Entities(string dxf)
        {
            var lines = dxf.Split("\r\n");
            var list = new List<(string, Dictionary<int, double>)>();
            bool inside = false;
            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i], CultureInfo.InvariantCulture);
                if (code == 2 && lines[i + 1] == "ENTITIES") inside = true;
                else if (inside && code == 0 && lines[i + 1] == "ENDSEC") inside = false;
                else if (inside && code == 0) list.Add((lines[i + 1], new Dictionary<int, double>()));
                else if (inside && list.Count > 0 && code >= 10) list[^1].Item2[code] = double.Parse(lines[i + 1], CultureInfo.InvariantCulture);
            }

            return list;
        }

        [Fact]
        public void TheDxfOfAPlateIsItsFourSidesAndItsCircles()
        {
            var e = Entities(WorldDrawing.Dxf(Plate(64).ToMeshModel(), "top").Text());
            foreach (var (kind, v) in e) _out.WriteLine(kind + " " + string.Join(" ", v.Select(x => x.Key + "=" + x.Value.ToString("0.######", CultureInfo.InvariantCulture))));
            var lines = e.Where(x => x.Kind == "LINE").ToList();
            Assert.Equal(4, lines.Count);
            Assert.Equal(260, lines.Sum(l => Math.Sqrt(Math.Pow(l.V[11] - l.V[10], 2) + Math.Pow(l.V[21] - l.V[20], 2))), 3);
            Assert.Equal((0.0, 80.0, 0.0, 50.0), (lines.Min(l => Math.Min(l.V[10], l.V[11])), lines.Max(l => Math.Max(l.V[10], l.V[11])), lines.Min(l => Math.Min(l.V[20], l.V[21])), lines.Max(l => Math.Max(l.V[20], l.V[21]))));
            var circles = e.Where(x => x.Kind == "CIRCLE").Select(c => (Math.Round(c.V[40], 3), Math.Round(c.V[10], 3), Math.Round(c.V[20], 3))).OrderBy(c => c).ToList();
            Assert.Equal(new[] { (2.0, 45.0, 40.0), (3.0, 15.0, 35.0), (4.0, 60.0, 13.0), (5.0, 45.0, 40.0) }, circles);
            Assert.Equal(8, e.Count);
        }

        [Fact]
        public void ASlotsEndsAreArcsThatMeetItsSides()
        {
            var slot = Csg.Union(Csg.Union(PrimitiveBuilder.Box(20, 6, 30), At(PrimitiveBuilder.Cylinder(3, 30, 48), 10, 0, 0)), At(PrimitiveBuilder.Cylinder(3, 30, 48), -10, 0, 0));
            var e = Entities(WorldDrawing.Dxf(Csg.Difference(PrimitiveBuilder.Box(60, 40, 10), slot).ToMeshModel(), "top").Text());
            foreach (var (kind, v) in e) _out.WriteLine(kind + " " + string.Join(" ", v.Select(x => x.Key + "=" + x.Value.ToString("0.######", CultureInfo.InvariantCulture))));
            var arcs = e.Where(x => x.Kind == "ARC").OrderBy(a => a.V[10]).ToList();
            Assert.Equal(2, arcs.Count);
            Assert.All(arcs, a => Assert.Equal(3, a.V[40], 3));
            Assert.Equal((20.0, 90.0, 270.0), (Math.Round(arcs[0].V[10], 3), Math.Round(arcs[0].V[50], 2), Math.Round(arcs[0].V[51], 2)));
            Assert.Equal((40.0, 270.0, 90.0), (Math.Round(arcs[1].V[10], 3), Math.Round(arcs[1].V[50], 2), Math.Round(arcs[1].V[51], 2)));
            Assert.Equal(6, e.Count(x => x.Kind == "LINE"));
        }

        [Fact]
        public void TheSheetNamesTheHolesAndListsThem()
        {
            var d = WorldDrawing.Part("Plate", Plate(64).ToMeshModel(), "PLA", 0.04);
            var svg = XDocument.Parse(d.Plot.Svg());
            List<string> Of(string cls) => svg.Descendants().Where(e => (string?)e.Attribute("class") == cls).Select(e => e.Value).ToList();
            _out.WriteLine(string.Join(" | ", Of("hole-cell")));
            Assert.Equal(new[] { "B1", "C1", "D1/A1" }.OrderBy(x => x), Of("hole-name").Select(n => n == "A1/D1" ? "D1/A1" : n).OrderBy(x => x));
            Assert.Equal(new[] { "A1", "top", "4", "through", "45", "40", "B1", "top", "6", "through", "15", "35", "C1", "top", "8", "6", "60", "13", "D1", "top", "10", "4", "45", "40" }, Of("hole-cell"));
            Assert.Equal(WorldDrawing.SheetW, d.Plot.Width);

            // sixty holes ask for a wider sheet
            var many = PrimitiveBuilder.Box(130, 90, 5);
            for (int i = 0; i < 60; i++) many = Csg.Difference(many, At(PrimitiveBuilder.Cylinder(1.5, 20, 16), -55 + 12 * (i % 10), -30 + 12 * (i / 10), 0));
            var w = WorldDrawing.Part("Sieve", many.ToMeshModel(), "PLA", 0.04);
            Assert.Equal(60, w.Holes.Count);
            Assert.True(w.Plot.Width > WorldDrawing.SheetW);
            Assert.Equal(60 * 6, XDocument.Parse(w.Plot.Svg()).Descendants().Count(e => (string?)e.Attribute("class") == "hole-cell"));
        }
    }
}
