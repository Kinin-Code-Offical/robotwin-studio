using System;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kirilma-mekanigi] A crack in a part, solved as the part study solves the part: an edge crack in a long strip pulled
    /// along its length gives Tada's K and no sliding, J agrees with K; the crack is found wherever the part is turned; and
    /// its growth under load cycles is Paris's law integrated over the K the part gives.
    /// </summary>
    public sealed class PartCrackTests
    {
        private readonly ITestOutputHelper _out;

        public PartCrackTests(ITestOutputHelper output) => _out = output;

        /// <summary>A strip t × W × H (mm, x × y × z), its bottom face held, its top pulled by <paramref name="force"/>.</summary>
        private static (PolyMesh Part, PartStudy Study) Strip(double t, double w, double hgt, double force, string material = "ALÜMİNYUM", double element = 0)
        {
            var spec = new PrimitiveSpec { Kind = PrimitiveKind.Box };
            spec.Set("x", t);
            spec.Set("y", w);
            spec.Set("z", hgt);
            var part = PrimitiveBuilder.Build(spec).Translate(new Vec3(t / 2, w / 2, hgt / 2));
            int bottom = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).Z < -0.99);
            int top = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).Z > 0.99);
            var study = new PartStudy { Material = material, ElementSize = element };
            study.Fixtures.Add(new StudyFixture { Faces = { bottom } });
            study.Loads.Add(new StudyLoad { Faces = { top }, Kind = StudyLoad.Force, Magnitude = force, X = 0, Y = 0, Z = 1 });
            return (part, study);
        }

        [Fact]
        public void AnEdgeCrackInAPulledStripHasTadasK()
        {
            const double t = 6, w = 40, hgt = 200, force = 24000;   // σ = 100 MPa
            double sigma = force / (t * w) * 1e6;
            foreach (double a in new[] { 8.0, 12.0 })
            {
                var (part, study) = Strip(t, w, hgt, force, element: 2.5);
                var r = PartCrack.Run(part, study, new CrackSpec { Point = new Vec3(t / 2, 0, hgt / 2), Normal = Vec3.UnitZ, Front = Vec3.UnitX, LengthMm = a });
                double tada = Fracture.StressIntensity(Fracture.EdgeCrackFactor(a / 1000, w / 1000), sigma, a / 1000);
                double fromJ = CrackIntegral.StressIntensity(r.J, 69e9, 0.33, true);
                _out.WriteLine($"a {a} mm: K_I {r.KI / 1e6:F3}, K_II {r.KII / 1e6:F4}, K_III {r.KIII / 1e6:F4} MPa√m; from J {fromJ / 1e6:F3}; Tada {tada / 1e6:F3} ({r.KI / tada - 1:P1}); front {r.FrontLengthMm:F2} mm, element {r.ElementSizeMm:F2} mm");
                Assert.InRange(r.KI / tada, 0.97, 1.04);
                Assert.True(Math.Abs(r.KII) < 0.01 * r.KI && Math.Abs(r.KIII) < 0.01 * r.KI, "pulled straight across the crack: no sliding, no tearing");
                Assert.InRange(fromJ / r.KI, 0.97, 1.05);
                Assert.Equal(t, r.FrontLengthMm, 6);
                Assert.Equal(29e6 / r.KEquivalent, r.Safety, 9);   // 6061-T6's K_IC
            }
        }

        /// <summary>
        /// [kirilma-mekanigi-2] A semi-elliptical surface crack (a 3 mm, 2c 12 mm) in a pulled plate 10 mm thick and 40 wide:
        /// K_I along its curved front is Newman and Raju's, deepest point and flanks.
        /// </summary>
        [Fact]
        public void ASurfaceCrackHasNewmanAndRajusKAlongItsFront()
        {
            const double width = 40, thick = 10, hgt = 60, force = 40000;   // σ = 100 MPa
            const double a = 3, c = 6;
            double sigma = force / (width * thick) * 1e6;
            var (part, study) = Strip(width, thick, hgt, force, element: 2.5);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var r = PartCrack.Run(part, study, new CrackSpec { Point = new Vec3(width / 2, 0, hgt / 2), Normal = Vec3.UnitZ, Front = Vec3.UnitX, LengthMm = a, SurfaceLengthMm = 2 * c });
            _out.WriteLine($"{r.Elements} elements, element at the front {r.ElementSizeMm:F2} mm, front {r.FrontLengthMm:F2} mm, {watch.Elapsed.TotalSeconds:F1} s");
            foreach (var (phi, k) in r.FrontK)
            {
                double nr = SurfaceCrack.NewmanRaju(sigma, a / 1000, c / 1000, thick / 1000, width / 2000, phi * Math.PI / 180);
                _out.WriteLine($"  φ {phi,3:0}°: K_I {k / 1e6:F3} MPa√m, Newman–Raju {nr / 1e6:F3} ({k / nr - 1:P1})");
            }

            double Rel(double deg)
            {
                var k = r.FrontK.Single(x => Math.Abs(x.PhiDeg - deg) < 1e-9).K;
                return k / SurfaceCrack.NewmanRaju(sigma, a / 1000, c / 1000, thick / 1000, width / 2000, deg * Math.PI / 180);
            }

            Assert.InRange(Rel(90), 0.95, 1.06);
            foreach (double deg in new[] { 30.0, 60, 120, 150 }) Assert.InRange(Rel(deg), 0.92, 1.08);
            Assert.InRange(Rel(30) / Rel(150), 0.97, 1.03);   // the two flanks alike
            Assert.Equal(r.FrontK.Max(x => x.K), r.KI, 9);
        }

        /// <summary>[kirilma-mekanigi-2] part.crack with a surface length: K_I round the front, its largest the answer's K.</summary>
        [Fact]
        public void PartCrackTakesASurfaceCrack()
        {
            using var s = new ApiSession();
            JsonObject Send(string method, string args) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Send("model.new", "{}");
            Send("model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":40,\"y\":10,\"z\":60}}]}");
            var r = Send("part.crack", "{\"fixed\":\"-z\",\"load\":\"+z\",\"force\":[0,0,40000],\"material\":\"ALÜMİNYUM\",\"element_size\":2.5," +
                "\"crack\":{\"point\":[0,-5,30],\"normal\":[0,0,1],\"front\":[1,0,0],\"length_mm\":3,\"surface_length_mm\":12}}");
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            var res = r["result"]!;
            var front = (JsonArray)res["front"]!;
            Assert.Equal(17, front.Count);
            double deepest = (double)front.Single(x => (double)x!["phi_deg"]! == 90)!["k"]!;
            double nr = SurfaceCrack.NewmanRaju(100e6, 0.003, 0.006, 0.010, 0.020, Math.PI / 2) / 1e6;
            _out.WriteLine($"part.crack surface crack: K_I at 90° {deepest:F3} MPa√m (Newman–Raju {nr:F3}), k_i {(double)res["k_i"]!:F3}, front {(double)res["front_mm"]!:F2} mm");
            Assert.InRange(deepest / nr, 0.95, 1.06);
            Assert.Equal(front.Max(x => (double)x!["k"]!), (double)res["k_i"]!, 9);
            Assert.Null(res["k_ii"]);

            var bad = Send("part.crack", "{\"fixed\":\"-z\",\"load\":\"+z\",\"force\":[0,0,40000],\"material\":\"ALÜMİNYUM\"," +
                "\"crack\":{\"point\":[0,-5,30],\"normal\":[0,0,1],\"front\":[1,0,0],\"length_mm\":3,\"surface_length_mm\":80}}");
            Assert.NotNull(bad["error"]);   // longer than the plate is wide
        }

        [Fact]
        public void PartCrackGivesThePartDraftsK()
        {
            using var s = new ApiSession();
            JsonObject Send(string method, string args) => JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Send("model.new", "{}");
            Send("model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"x\":6,\"y\":40,\"z\":160}}]}");
            const string setup = "\"fixed\":\"-z\",\"load\":\"+z\",\"force\":[0,0,24000],\"material\":\"ALÜMİNYUM\",\"element_size\":2.5,\"crack\":{\"point\":[0,-20,80],\"normal\":[0,0,1],\"front\":[1,0,0],\"length_mm\":8}";
            var r = Send("part.crack", "{" + setup + "}");
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            var res = r["result"]!;
            double tada = Fracture.StressIntensity(Fracture.EdgeCrackFactor(0.008, 0.04), 100e6, 0.008) / 1e6;
            _out.WriteLine($"part.crack: K_I {(double)res["k_i"]!:F3} MPa√m (Tada {tada:F3}), safety {(double)res["safety"]!:F3} against K_IC {(double)res["k_ic"]!}");
            Assert.InRange((double)res["k_i"]! / tada, 0.96, 1.05);
            Assert.Equal(29, (double)res["k_ic"]!, 9);
            Assert.Equal(29 / (double)res["k_eq"]!, (double)res["safety"]!, 9);
            // 6061-T6 has no Paris law in the library: the growth needs one given
            var e = Send("part.crack", "{" + setup + ",\"cycles\":{\"delta_force\":20000}}");
            Assert.Equal("invalid_param", (string)e["error"]!["data"]!["reason"]!);
        }

        [Fact]
        public void TheCrackIsTheSameWhereverThePartIsTurned()
        {
            // the same strip lying along x, the crack across it at its middle, its front through its thickness (z)
            const double t = 6, w = 40, len = 200, force = 24000;
            var spec = new PrimitiveSpec { Kind = PrimitiveKind.Box };
            spec.Set("x", len);
            spec.Set("y", w);
            spec.Set("z", t);
            var part = PrimitiveBuilder.Build(spec).Translate(new Vec3(len / 2, w / 2, t / 2));
            int left = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).X < -0.99);
            int right = Enumerable.Range(0, part.Faces.Count).Single(f => part.FaceNormal(f).X > 0.99);
            var study = new PartStudy { Material = "ALÜMİNYUM", ElementSize = 2.5 };
            study.Fixtures.Add(new StudyFixture { Faces = { left } });
            study.Loads.Add(new StudyLoad { Faces = { right }, Kind = StudyLoad.Force, Magnitude = force, X = 1, Y = 0, Z = 0 });
            var turned = PartCrack.Run(part, study, new CrackSpec { Point = new Vec3(len / 2, w, t / 2), Normal = Vec3.UnitX, Front = Vec3.UnitZ, LengthMm = 8 });
            var (p0, s0) = Strip(t, w, len, force, element: 2.5);
            var upright = PartCrack.Run(p0, s0, new CrackSpec { Point = new Vec3(t / 2, 0, len / 2), Normal = Vec3.UnitZ, Front = Vec3.UnitX, LengthMm = 8 });
            _out.WriteLine($"lying: K_I {turned.KI / 1e6:F4} MPa√m; upright {upright.KI / 1e6:F4} (the crack opening on y = W, growing toward −y)");
            Assert.InRange(turned.KI / upright.KI, 0.995, 1.005);
        }

        [Fact]
        public void ACracksGrowthIsParissLawOverTheKThePartGives()
        {
            // S235 (ferrite–pearlite steel: C 6.89e-12, m 3, ΔK_th 6 MPa√m), K_IC given as 60 MPa√m, σ 100 MPa swinging 0–100
            const double t = 6, w = 40, hgt = 200, force = 24000, a0 = 4;
            var (part, study) = Strip(t, w, hgt, force, "ÇELİK", 2.5);
            var steel = StructuralMaterial.For("ÇELİK");
            var cycles = new CrackCycles { DeltaForce = force, ParisC = steel.ParisC, ParisM = steel.ParisM, Threshold = steel.ThresholdDeltaK };
            var r = PartCrack.Run(part, study, new CrackSpec { Point = new Vec3(t / 2, 0, hgt / 2), Normal = Vec3.UnitZ, Front = Vec3.UnitX, LengthMm = a0 }, 60e6, cycles);

            // the same law over Tada's K, to Tada's critical length
            double sigma = force / (t * w) * 1e6, W = w / 1000;
            double K(double a) => Fracture.StressIntensity(Fracture.EdgeCrackFactor(a, W), sigma, a);
            double ac = a0 / 1000;
            while (K(ac) < 60e6) ac += 1e-6;
            double n = 0;
            const int steps = 4000;
            for (int i = 0; i < steps; i++)
            {
                double x0 = a0 / 1000 + (ac - a0 / 1000) * i / steps, x1 = a0 / 1000 + (ac - a0 / 1000) * (i + 1) / steps;
                double Rate(double a) => steel.ParisC * Math.Pow(K(a) / 1e6, steel.ParisM);
                n += 0.5 * (1 / Rate(x0) + 1 / Rate(x1)) * (x1 - x0);
            }

            _out.WriteLine($"cycles to failure {r.CyclesToFailure:F0} (Tada and Paris {n:F0}, {r.CyclesToFailure / n - 1:P1}); critical length {r.CriticalLengthMm:F2} mm (Tada {ac * 1000:F2}); K at the start {r.Curve[0].KPerNewton * force / 1e6:F2} MPa√m");
            Assert.InRange(r.CyclesToFailure / n, 0.88, 1.08);
            Assert.InRange(r.CriticalLengthMm / (ac * 1000), 0.97, 1.03);
            Assert.True(r.Growth.Zip(r.Growth.Skip(1), (x, y) => y.Cycles > x.Cycles && y.LengthMm > x.LengthMm).All(b => b), "the crack only grows");

            // below the threshold it does not grow
            var small = new CrackCycles { DeltaForce = force * 0.1, ParisC = steel.ParisC, ParisM = steel.ParisM, Threshold = steel.ThresholdDeltaK };
            var none = new PartCrackResult { Toughness = 60e6 };
            foreach (var c in r.Curve) none.Curve.Add(c);
            PartCrack.Grow(none, small, force);
            Assert.True(double.IsPositiveInfinity(none.CyclesToFailure));
        }
    }
}
