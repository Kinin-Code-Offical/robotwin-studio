using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[holes] The hole wizard: holes made to the screw's standard figures, drilled along the surface's normal.</summary>
    public class HoleWizardTests
    {
        private static double Ngon(double r, int n = 40) => n / 2.0 * r * r * Math.Sin(2 * Math.PI / n);

        private static (ModelDocument Doc, ModelObject Block) Block()
        {
            var doc = new ModelDocument();
            var b = ModelOps.AddMesh(doc, PrimitiveBuilder.Box(20, 20, 20), "blok");
            return (doc, b);
        }

        [Fact]
        public void ThroughHolesTakeTheirClassesDiameter()
        {
            var (doc, b) = Block();
            HoleWizard.Drill(doc, b, new Vec3(0, 0, 10), Vec3.UnitZ, new DrillSpec { Size = "M3" });
            var m = b.LocalMesh();
            Assert.True(m.IsClosed);
            Assert.Equal(8000 - Ngon(1.7) * 20, m.Volume(), 0);   // Ø3.4 normal fit, all the way through
            Assert.Single(doc.Objects);   // the tools are gone

            // on a side face the hole runs along its normal
            HoleWizard.Drill(doc, b, new Vec3(10, 5, 5), Vec3.UnitX, new DrillSpec { Size = "M3", Fit = HoleFit.Close });
            Assert.Equal(8000 - Ngon(1.7) * 20 - Ngon(1.6) * 20, b.LocalMesh().Volume(), 0);
        }

        [Fact]
        public void CounterboreCountersinkAndInsertHolesAddTheirShapes()
        {
            var (doc, b) = Block();
            HoleWizard.Drill(doc, b, new Vec3(0, 0, 10), Vec3.UnitZ, new DrillSpec { Size = "M3", Type = HoleType.Counterbore });
            double bore = Ngon(1.7) * 20;
            double counterbore = (Ngon(3.0) - Ngon(1.7)) * 3.4;   // DIN 974-1: Ø6 × 3.4 for an M3 cap screw
            Assert.Equal(8000 - bore - counterbore, b.LocalMesh().Volume(), 0);

            (doc, b) = Block();
            HoleWizard.Drill(doc, b, new Vec3(0, 0, 10), Vec3.UnitZ, new DrillSpec { Size = "M3", Type = HoleType.Countersink });
            // 90°: from Ø6.9 at the surface down to the bore, 1.75 mm deep (a frustum less the bore inside it)
            double h = 1.75, R = 3.45, r = 1.7;
            double frustum = h / 3 * (Ngon(R) + Ngon(r) + Math.Sqrt(Ngon(R) * Ngon(r)));
            Assert.Equal(8000 - bore - (frustum - Ngon(r) * h), b.LocalMesh().Volume(), 0);

            (doc, b) = Block();
            HoleWizard.Drill(doc, b, new Vec3(0, 0, 10), Vec3.UnitZ, new DrillSpec { Size = "M3", Type = HoleType.Insert });
            Assert.Equal(8000 - Ngon(2.0) * 6.2, b.LocalMesh().Volume(), 0);   // Ø4 × 5.7 + 0.5 for the melt
            Assert.Contains("gömme somun", HoleWizard.Describe(new DrillSpec { Type = HoleType.Insert }));
        }

        [Fact]
        public void EverySizesHoleTakesItsScrewsHeadAndThread()
        {
            Assert.Equal(ScrewThread.Sizes.Select(s => s.Name), HoleWizard.Sizes.Select(s => s.Name));   // a hole for every screw there is
            foreach (var s in HoleWizard.Sizes)
            {
                var screw = ScrewThread.Find(s.Name)!;
                Assert.True(screw.D < s.Close && s.Close < s.Normal && s.Normal < s.Loose, s.Name);
                Assert.Equal(screw.CapHead, s.HeadDia, 3);
                Assert.InRange(s.Counterbore - screw.CapHead, 0.4, 3.0);   // the head goes in…
                Assert.InRange(s.CounterboreDepth - screw.D, 0.3, 0.7);    // …and no higher than the surface (a cap head is as high as its screw is thick)
                if (screw.FlatHead > 0) Assert.InRange(s.Countersink / screw.FlatHead, 1.0, 1.03);   // a flat head lies flush
                Assert.InRange(s.TapDrill - (screw.D - screw.Pitch), -0.051, 0.051);   // the coarse pitch's drill
                if (s.InsertDia > 0) Assert.True(s.InsertDia > screw.D && s.InsertDepth >= screw.D, s.Name);
            }
        }

        [Theory]
        [InlineData("M10", HoleType.Counterbore)]
        [InlineData("M12", HoleType.Countersink)]
        [InlineData("M16", HoleType.Tapped)]
        [InlineData("M20", HoleType.Threaded)]
        [InlineData("M10", HoleType.Insert)]
        public void ALargeScrewsHoleIsCutInAPlate(string size, HoleType type)
        {
            var doc = new ModelDocument();
            var plate = ModelOps.AddMesh(doc, PrimitiveBuilder.Box(60, 60, 30), "levha");
            HoleWizard.Drill(doc, plate, new Vec3(0, 0, 15), Vec3.UnitZ, new DrillSpec { Size = size, Type = type });
            var m = plate.LocalMesh();
            Assert.True(m.IsClosed);
            var s = HoleWizard.Find(size);
            double d = ScrewThread.Find(size)!.D, gone = 60 * 60 * 30 - m.Volume();
            double bore = Ngon(HoleWizard.BoreDiameter(new DrillSpec { Size = size, Type = type }) / 2);
            double sink = s.Countersink / 2 - s.Normal / 2;
            double expected = type switch
            {
                HoleType.Counterbore => bore * 30 + (Ngon(s.Counterbore / 2) - bore) * s.CounterboreDepth,
                HoleType.Countersink => bore * 30 + sink / 3 * (Ngon(s.Countersink / 2) + bore + Math.Sqrt(Ngon(s.Countersink / 2) * bore)) - bore * sink,
                HoleType.Insert => bore * (s.InsertDepth + 0.5),
                _ => bore * 30
            };
            if (type == HoleType.Threaded) Assert.InRange(gone, 0.98 * expected, Math.PI * d * d / 4 * 30);
            else Assert.InRange(gone / expected, 0.999, 1.001);
        }

        [Fact]
        public void AnInsertIsRefusedInASizeItIsNotMadeIn()
        {
            Assert.Equal("M10", HoleWizard.SizesOf(HoleType.Insert).Last().Name);
            Assert.True(HoleWizard.Has(HoleType.Tapped, "m16"));
            Assert.False(HoleWizard.Has(HoleType.Insert, "M12"));

            using var s = new ApiSession();
            JsonObject Ask(string method, string p) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + p + "}")!)!.AsObject();
            Assert.Null(Ask("model.new", "{\"title\":\"Levha\"}")["error"]);
            Assert.Null(Ask("model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"name\":\"Levha\",\"at\":[0,0,0]}]}")["error"]);
            var plate = Ask("model.constrain", "{\"parameters\":{\"a\":60},\"bind\":[{\"id\":\"Levha\",\"param\":\"x\",\"formula\":\"a\"},{\"id\":\"Levha\",\"param\":\"y\",\"formula\":\"a\"}]}")["result"]!["objects"]![0]!;
            string top = ((double)plate["position"]![2]! + (double)plate["size"]![2]! / 2).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Null(Ask("model.feature", "{\"id\":\"Levha\",\"kind\":\"hole\",\"at\":[0,0," + top + "],\"size\":\"M12\",\"type\":\"counterbore\"}")["error"]);
            string no = Ask("model.feature", "{\"id\":\"Levha\",\"kind\":\"hole\",\"at\":[20,20," + top + "],\"size\":\"M12\",\"type\":\"insert\"}")["error"]!.ToJsonString();
            Assert.Contains("M10", no);
        }

        /// <summary>[delik-onizleme] The circles shown under the pointer are those the hole then leaves on the face.</summary>
        [Theory]
        [InlineData("M3", HoleType.Clearance)]
        [InlineData("M4", HoleType.Tapped)]
        [InlineData("M4", HoleType.Counterbore)]
        [InlineData("M5", HoleType.Countersink)]
        [InlineData("M3", HoleType.Insert)]
        public void ThePreviewsCirclesAreTheHolesMouth(string size, HoleType type)
        {
            foreach (var fit in new[] { HoleFit.Close, HoleFit.Normal, HoleFit.Loose })
            {
                var doc = new ModelDocument();
                var plate = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                foreach (string side in new[] { "x", "y" }) plate.Primitive!.Set(side, 40);
                plate.Transform.Position = new Vec3(0, 0, 10);
                var spec = new DrillSpec { Size = size, Type = type, Fit = fit };
                ModelFeatures.AddHole(doc, plate, new Vec3(0, 0, 20), Vec3.UnitZ, spec);
                var radii = doc.WorldMesh(plate).Vertices.Where(p => Math.Abs(p.Z - 20) < 1e-6).Select(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)).Where(r => r < 15).ToList();
                var mouths = HoleWizard.Mouths(spec);
                Assert.Equal(mouths.Max() / 2, radii.Max(), 3);
                Assert.Equal(HoleWizard.BoreDiameter(spec), mouths[0]);
                Assert.True(mouths.Length == 1 || mouths[1] > mouths[0]);
            }
        }

        [Fact]
        public void AThreadedHoleTakesItsScrew()
        {
            // [api-cad] an M4 threaded hole through a 10 mm plate, and the bolt of that size seated in it
            var doc = new ModelDocument();
            var plate = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
            plate.Primitive!.Set("z", 10);
            plate.Transform.Position = new Vec3(0, 0, 5);
            ModelFeatures.AddHole(doc, plate, new Vec3(0, 0, 10), Vec3.UnitZ, new DrillSpec { Size = "M4", Type = HoleType.Threaded });
            var mesh = doc.WorldMesh(plate);
            Assert.True(mesh.IsClosed);
            double minor = ScrewThread.MinorDiameter(4, 0.7), gone = 20 * 20 * 10 - mesh.Volume();
            Assert.InRange(gone, Math.PI * minor * minor / 4 * 10, Math.PI * 4 * 10);
            Assert.Contains("dişli delik", HoleWizard.Describe(new DrillSpec { Type = HoleType.Threaded, Size = "M4" }));
        }
    }
}
