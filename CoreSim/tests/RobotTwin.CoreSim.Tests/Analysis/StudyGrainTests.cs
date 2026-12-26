using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests.Analysis
{
    /// <summary>
    /// [katman-calisma] A designed part's own study with its infill and the way of its layers or its grain, against what a hand works out: a bar pulled
    /// evenly parts at its layers' own share of the strength, stretches by what is solid of it, wears as the whole would under what its layers feel; its
    /// largest load is one at which it just parts, checked by solving again; the API's study and the World's body take the way the part was given, turned with it.
    /// </summary>
    public class StudyGrainTests
    {
        private const double Side = 10, Long = 60;   // mm

        private readonly ITestOutputHelper _out;

        public StudyGrainTests(ITestOutputHelper output) => _out = output;

        private static int Face(PolyMesh part, Vec3 n) => Enumerable.Range(0, part.Faces.Count).OrderByDescending(f => part.FaceNormal(f).Dot(n)).First();

        private static ModelObject Bar(string material, string? grain, double infill)
        {
            var o = new ModelObject { Name = "bar", Material = material, Grain = grain, Infill = infill };
            o.SetMesh(PrimitiveBuilder.Box(Long, Side, Side));
            return o;
        }

        /// <summary>The bar pulled along x by <paramref name="newton"/>, free to grow thin: the same stress everywhere.</summary>
        private static (PolyMesh Mesh, PartStudy Study) Pulled(ModelObject bar, double newton)
        {
            var mesh = bar.LocalMesh();
            var study = new PartStudy { Material = bar.Material, ElementSize = 5 };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(mesh, -Vec3.UnitX) }, Y = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(mesh, -Vec3.UnitY) }, X = false, Z = false });
            study.Fixtures.Add(new StudyFixture { Faces = { Face(mesh, -Vec3.UnitZ) }, X = false, Y = false });
            study.Loads.Add(new StudyLoad { Faces = { Face(mesh, Vec3.UnitX) }, Magnitude = newton, X = 1, Z = 0 });
            study.Of(bar);
            return (mesh, study);
        }

        [Theory]
        [InlineData("PLA", 1)]
        [InlineData("PLA", 0.3)]
        [InlineData("AHŞAP", 1)]
        public void APulledBarPartsAtItsWeakPlanesShareAndStretchesByWhatIsSolid(string material, double infill)
        {
            var m = StructuralMaterial.For(material);
            double solid = m.Grain == MaterialGrain.Layers ? MaterialDensity.Printed(1, infill) : 1, area = Side * Side * 1e-6, sigma = 500 / area;
            foreach (string axis in new[] { "x", "z" })
            {
                bool across = axis == "x" == (m.Grain == MaterialGrain.Layers);   // it is pulled straight off its layers, or across its fibres
                var (mesh, study) = Pulled(Bar(material, axis, infill), 500);
                var r = PartStudyRunner.Run(mesh, study);
                double yields = m.Yield * solid / sigma, parts = m.OpensShare * m.Ultimate * solid / sigma, expected = across ? Math.Min(yields, parts) : yields;
                double stretch = sigma / (m.E * solid * (across ? m.AcrossShare : 1)) * Long * 1e-3;   // [lif-esnekligi] wood is as much softer across its fibres
                _out.WriteLine($"{material} {infill:P0} along {axis}: safety {r.MinSafetyFactor:F4} (by hand {expected:F4}), split {r.Split:F4}, stretch {r.MaxDisplacement * 1e6:F2} µm (≥ {stretch * 1e6:F2})");
                Assert.InRange(r.MinSafetyFactor / expected, 0.9999, 1.0001);
                Assert.Equal(across, r.SplitsFirst);
                if (across) Assert.InRange(r.Split * parts, 0.9999, 1.0001);
                Assert.InRange(r.DisplacementAt(Enumerable.Range(0, r.Nodes.Length).OrderByDescending(i => r.Nodes[i].X - Math.Abs(r.Nodes[i].Y) - Math.Abs(r.Nodes[i].Z)).First()) / stretch, 0.999, 1.01);
                Assert.Equal(r.MinSafetyFactor, 1 / r.Used.Max(), 6);
            }
        }

        /// <summary>
        /// Pulled off its layers a bar wears as a whole one under 1/<see cref="StructuralMaterial.OpensShare"/> of the stress, and pressed on them as if it had none:
        /// so a load that turns round wears them by its pulling half alone, as one that comes and goes.
        /// </summary>
        [Fact]
        public void ItWearsBetweenItsLayersAsTheWholeWouldUnderMore()
        {
            var m = StructuralMaterial.For("PLA");
            double sigma = 0.35 * m.Ultimate * m.OpensShare, area = Side * Side * 1e-6;
            (double Goes, double Turns) Life(string axis, double newton)
            {
                var (mesh, study) = Pulled(Bar("PLA", axis, 1), newton);
                var r = PartStudyRunner.Run(mesh, study);
                return (r.LifePulsating.Min(), r.LifeReversed.Min());
            }

            var whole = Life("z", sigma * area / m.OpensShare);
            var lies = Life("z", sigma * area);
            var upright = Life("x", sigma * area);
            var pressed = Life("x", -sigma * area);
            var pressedWhole = Life("z", -sigma * area);
            _out.WriteLine($"cycles: upright {upright}, whole under {1 / m.OpensShare:F2} times it {whole}, one that lies {lies}; pressed upright {pressed}, lying {pressedWhole}");
            Assert.InRange(upright.Goes / whole.Goes, 0.99, 1.01);
            Assert.InRange(upright.Turns / upright.Goes, 0.99, 1.01);
            Assert.True(upright.Goes < lies.Goes && upright.Turns < lies.Turns);
            Assert.InRange(pressed.Goes / pressedWhole.Goes, 0.999, 1.001);
            Assert.InRange(pressed.Turns / upright.Turns, 0.99, 1.01);
        }

        /// <summary>Bent and twisted at once, its layers askew: at the largest of its loads it just parts, and the shown factor is the one all loads grow by.</summary>
        [Theory]
        [InlineData("PLA", 0.3, 1)]
        [InlineData("AHŞAP", 1, 0.3)]
        public void SolvingAgainAtTheLargestLoadItJustParts(string material, double infill, double share)
        {
            var bar = Bar(material, "x", infill);
            var mesh = bar.LocalMesh();
            var study = new PartStudy { Material = material, ElementSize = 5, LoadLimits = true };
            study.Fixtures.Add(new StudyFixture { Faces = { Face(mesh, -Vec3.UnitX) } });
            study.Loads.Add(new StudyLoad { Faces = { Face(mesh, Vec3.UnitX) }, Magnitude = 12 * share, Z = -1 });
            study.Loads.Add(new StudyLoad { Faces = { Face(mesh, Vec3.UnitX) }, Kind = StudyLoad.Torque, Magnitude = 0.4 * share, X = 1, Z = 0 });
            study.Loads.Add(new StudyLoad { Faces = { Face(mesh, Vec3.UnitX) }, Magnitude = 60 * share, X = -1, Z = 0 });
            var turn = Quat.FromAxisAngle(new Vec3(1, 2, 2).Normalized(), 0.6);
            study.Of(bar, axis => turn.Rotate(axis));
            var r = PartStudyRunner.Run(mesh, study);
            Assert.True(r.SplitsFirst, $"split {r.Split}, safety {r.MinSafetyFactor}");
            Assert.Equal(r.MinSafetyFactor, r.LimitFactor, 6);
            Assert.True(r.Limits.Count > 0);
            foreach (var limit in r.Limits)
            {
                var again = study.Clone();
                again.LoadLimits = false;
                again.Loads[limit.Load].Magnitude = limit.Magnitude;
                var at = PartStudyRunner.Run(mesh, again);
                _out.WriteLine($"{material}: {study.Loads[limit.Load].Magnitude} → {limit.Magnitude:F3} (×{limit.Factor:F4}), safety there {at.MinSafetyFactor:F8}, {(at.SplitsFirst ? "parts" : "yields")}");
                Assert.InRange(at.MinSafetyFactor, 1 - 1e-5, 1 + 1e-5);
            }
        }

        /// <summary>The other ways of solving it judge its layers too: large displacement and past its yield, under a load small enough that they agree with the first.</summary>
        [Fact]
        public void EveryWayOfSolvingItJudgesItsLayers()
        {
            var (mesh, study) = Pulled(Bar("PLA", "x", 0.3), 100);
            double linear = PartStudyRunner.Run(mesh, study).MinSafetyFactor;
            study.LargeDisplacement = true;
            var large = PartStudyRunner.Run(mesh, study);
            study.LargeDisplacement = false;
            study.Kind = PartStudy.Plastic;
            var plastic = PartStudyRunner.Run(mesh, study);
            study.Kind = PartStudy.Creep;
            study.CreepLaw = new StudyCreep { A = 1e-30, N = 2, M = 0, Hours = 1, Frames = 2 };
            var creep = PartStudyRunner.Run(mesh, study);
            _out.WriteLine($"safety: linear {linear:F4}, large {large.MinSafetyFactor:F4}, past yield {plastic.MinSafetyFactor:F4}, creep {creep.MinSafetyFactor:F4}");
            foreach (var r in new[] { large, plastic, creep })
            {
                Assert.InRange(r.MinSafetyFactor / linear, 0.99, 1.01);
                Assert.True(r.SplitsFirst);
            }
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>Through the API: the way given with the part, by its own axes, turns with it; its study says what gives first; the World's body made of it takes it along.</summary>
        [Fact]
        public void TheApiGivesThePartItsWayAndTheWorldTakesItAlong()
        {
            string file = Path.Combine(Path.GetTempPath(), "rw-katman-" + Guid.NewGuid().ToString("N") + ".rwmodel");
            try
            {
                using var s = new ApiSession();
                Ok(s, "model.new");
                Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"name\":\"bar\",\"params\":{\"x\":60,\"y\":10,\"z\":10},\"material\":\"PLA\",\"infill\":0.3,\"grain\":\"x\"}]}");
                string pull = "{\"fixtures\":[{\"faces\":\"-x\",\"axes\":\"x\"},{\"faces\":\"-y\",\"axes\":\"y\"},{\"faces\":\"-z\",\"axes\":\"z\"}],\"element_size\":5,\"loads\":[{\"faces\":\"+x\",\"force\":[500,0,0]}]}";
                var m = StructuralMaterial.For("PLA");
                double solid = MaterialDensity.Printed(1, 0.3), parts = m.OpensShare * m.Ultimate * solid / 5e6, yields = m.Yield * solid / 5e6;
                var upright = Ok(s, "part.stress", pull);
                Assert.Equal(parts, (double)upright["safety_factor"]!, 3);
                Assert.Equal("layers", (string?)upright["along"]);
                Ok(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"bar\",\"grain\":\"z\"}]}");
                var lies = Ok(s, "part.stress", pull);
                Assert.Equal(yields, (double)lies["safety_factor"]!, 3);
                Assert.Null(lies["along"]);

                // its way by its sides, then given again; turned a quarter about y its x stands up
                Ok(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"bar\",\"grain\":\"auto\"}]}");
                var by = Ok(s, "model.get")["objects"]![0]!;
                Assert.Equal("auto", (string)by["grain"]!);
                Ok(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"bar\",\"grain\":\"x\"},{\"op\":\"move\",\"id\":\"bar\",\"rotation\":[0,90,0]}]}");
                Assert.Equal("x", (string)Ok(s, "model.get")["objects"]![0]!["grain"]!);
                Ok(s, "model.save", "{\"path\":" + JsonValue.Create(file)!.ToJsonString() + "}");
                Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
                var made = Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_model\",\"path\":" + JsonValue.Create(file)!.ToJsonString() + "}]}");
                var there = ((WorldRunner)s.Runner!).World.Find((string)((JsonArray)made["ids"]!)[0]!)!;
                Assert.Equal("z", there.Parameters[WorldPhysics.GrainKey]);
                Assert.Equal(0.3, there.Infill);
            }
            finally
            {
                File.Delete(file);
            }
        }

        /// <summary>A part askew in its model hands its way on by its three shares, and they read back as the same axis.</summary>
        [Fact]
        public void APartAskewHandsItsWayOn()
        {
            var doc = new ModelDocument();
            var bar = Bar("PLA", "x", 0.3);
            doc.Add(bar);
            Assert.Equal("x", PartGrain.InTheModel(doc, bar));
            bar.Transform.RY = 30;
            var axis = PartGrain.Turned(doc, bar, Vec3.UnitX);
            string way = PartGrain.InTheModel(doc, bar)!;
            _out.WriteLine(way);
            Assert.InRange(Math.Abs(WorldPhysics.GrainNamed(way)!.Value.Dot(axis)), 1 - 1e-7, 1 + 1e-7);
            bar.Grain = null;
            Assert.Null(PartGrain.InTheModel(doc, bar));   // by its sides: the World sees them itself
            bar.Material = "ÇELİK";
            bar.Grain = "x";
            Assert.Null(PartGrain.InTheModel(doc, bar));
            foreach (string wrong in new[] { "", "w", "1,2", "0,0,0", "1,NaN,0", "1,2,3,4" }) Assert.Null(WorldPhysics.GrainNamed(wrong));
        }
    }
}
