using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-baglanti] The learned connection model's runtime: a net whose weights are all zero but its last layers' biases
    /// answers those biases exactly (GELU(0) = 0), so its file's check example is known by hand: the model loads with it
    /// and is refused when the check is off; on two blocks resting on a wooden floor its advice comes with the engine's own
    /// contacts beside it (each block on the floor touching, the two apart not), and the floor's pair feature for a 2 N/kg
    /// push reads (F/m)/(μ·g) with μ = √(μ_floor·μ_part).
    /// </summary>
    public class LinkModelTests
    {
        private readonly ITestOutputHelper _out;

        public LinkModelTests(ITestOutputHelper output) => _out = output;

        private static JsonArray Zero(int rows, int cols) => new JsonArray(Enumerable.Range(0, rows).Select(_ => (JsonNode)new JsonArray(Enumerable.Range(0, cols).Select(_ => (JsonNode)0.0).ToArray())).ToArray());

        private static JsonArray Mlp(int a, int b, double[]? lastBias = null, int h = 4) => new JsonArray(
            new JsonObject { ["w"] = Zero(h, a), ["b"] = new JsonArray(Enumerable.Range(0, h).Select(_ => (JsonNode)0.0).ToArray()) },
            new JsonObject { ["w"] = Zero(h, h), ["b"] = new JsonArray(Enumerable.Range(0, h).Select(_ => (JsonNode)0.0).ToArray()) },
            new JsonObject { ["w"] = Zero(b, h), ["b"] = new JsonArray((lastBias ?? new double[b]).Select(v => (JsonNode)v).ToArray()) });

        private static string Write(double checkEdge)
        {
            const int nf = 23, ef = 11, h = 4;
            double[] edgeBias = { 2.0, 1.0, -3.0, -1.0 };
            var doc = new JsonObject
            {
                ["bicim"] = "robotwin-linknet-1",
                ["kenar"] = new JsonArray("temas", "surtunme", "surtunme_isisi", "iletim"),
                ["norm"] = new JsonObject
                {
                    ["nm"] = new JsonArray(Enumerable.Range(0, nf).Select(_ => (JsonNode)0.0).ToArray()), ["ns"] = new JsonArray(Enumerable.Range(0, nf).Select(_ => (JsonNode)1.0).ToArray()),
                    ["em"] = new JsonArray(Enumerable.Range(0, ef).Select(_ => (JsonNode)0.0).ToArray()), ["es"] = new JsonArray(Enumerable.Range(0, ef).Select(_ => (JsonNode)1.0).ToArray())
                },
                ["enc_n"] = Mlp(nf, h), ["enc_e"] = Mlp(ef, h),
                ["upd_e"] = new JsonArray(Mlp(3 * h, h)), ["upd_n"] = new JsonArray(Mlp(2 * h, h)),
                ["dec_e"] = Mlp(3 * h, 4, edgeBias), ["dec_n"] = Mlp(h, 1, new[] { -2.0 }), ["dec_g"] = Mlp(h, 1, new[] { 0.5 }),
                ["denetim"] = new JsonObject
                {
                    ["x"] = new JsonArray(new JsonArray(Enumerable.Range(0, nf).Select(_ => (JsonNode)0.3).ToArray()), new JsonArray(Enumerable.Range(0, nf).Select(_ => (JsonNode)(-0.2)).ToArray())),
                    ["ea"] = new JsonArray(new JsonArray(Enumerable.Range(0, ef).Select(_ => (JsonNode)0.1).ToArray()), new JsonArray(Enumerable.Range(0, ef).Select(_ => (JsonNode)0.1).ToArray())),
                    ["src"] = new JsonArray(0, 1), ["dst"] = new JsonArray(1, 0),
                    ["kenar"] = new JsonArray(new JsonArray(checkEdge, 1.0, -3.0, -1.0), new JsonArray(2.0, 1.0, -3.0, -1.0)),
                    ["dugum"] = new JsonArray(-2.0, -2.0), ["duzenek"] = 0.5
                },
                ["kart"] = new JsonObject { ["not"] = "test" }
            };
            string path = Path.Combine(Path.GetTempPath(), "rw-linkmodel-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, doc.ToJsonString());
            return path;
        }

        [Fact]
        public void TheModelLoadsOnlyWhenItsCheckMatchesAndAdvisesBesideTheEngine()
        {
            string good = Write(2.0), bad = Write(2.5);
            try
            {
                var model = LinkModel.Load(good, out var why);
                Assert.True(model != null, why);
                Assert.Equal(0, model!.CheckError, 12);
                Assert.Null(LinkModel.Load(bad, out var refused));
                _out.WriteLine("refused: " + refused);

                var w = new WorldDocument();
                w.Environment.FloorMaterial = "wood";
                // 15 mm apart: neighbours, one window of two (its scope here is 2–5 parts a window), not touching
                var a = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose(), "PLA");
                var b = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.055 }, "ÇELİK");
                a.MassKg = b.MassKg = 0.1;
                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
                for (int i = 0; i < 200; i++) p.Advance(1e-3, null);
                var advice = p.AdviseLinks(model)!.Value;
                foreach (var x in advice.Pairs) _out.WriteLine($"{x.A}-{x.B}: {string.Join(", ", x.Probabilities.Select(v => v.ToString("F3")))} contact now {x.ContactNow}");
                Assert.Equal(3, advice.Pairs.Count);   // each block with the floor, the two blocks
                Assert.All(advice.Pairs, x => Assert.Equal(1 / (1 + Math.Exp(-2.0)), x.Probabilities[0], 9));
                Assert.All(advice.Pairs.Where(x => x.A == InteractionGraph.World), x => Assert.True(x.ContactNow));
                Assert.False(advice.Pairs.Single(x => x.A != InteractionGraph.World).ContactNow);
                Assert.Equal(1 / (1 + Math.Exp(2.0)), advice.TemperatureFriction[a.Id], 9);
                Assert.Equal(1 / (1 + Math.Exp(-0.5)), advice.Strong, 9);

                // the step's links operator: every half second the advice against the engine's own contacts (p 0.88 for all:
                // the two floor pairs agree, the two blocks apart are a false contact)
                p.LinkModel = model;
                p.LinkCheckSteps = 500;   // every half second, as when the world keeps changing
                for (int i = 0; i < 1000; i++) p.Advance(1e-3, null);
                var agree = p.LinkAgreement;
                _out.WriteLine($"links operator: {agree.Checks} checks, {agree.TruePositive} agreed contacts, {agree.FalsePositive} false");
                Assert.Equal(6, agree.Checks);
                Assert.Equal(4, agree.TruePositive);
                Assert.Equal(2, agree.FalsePositive);

                var part = new LinkModel.Part { Material = "plastik", Mass = 0.1, PushPerKg = 2.0, Position = new Mechanics.Vec3(0, 0, 0.02) };
                double drive = LinkModel.FloorPairFeatures(part, "ahsap")[4];
                Assert.Equal(2.0 / (Math.Sqrt(0.45 * 0.35) * 9.81), drive, 9);
            }
            finally
            {
                File.Delete(good);
                File.Delete(bad);
            }
        }

        /// <summary>
        /// [hf-baglanti] What an installation answers: with the model shipped in the app's models folder, the step's links
        /// operator checks it against the engine and world.couplings reports the agreement (a pendulum run for a second: some
        /// checks, some agreed contacts); without it (none shipped, or refused), world.couplings answers with the classical twin
        /// alone, the engine's own contacts.
        /// </summary>
        [Fact]
        public void TheShippedModelOrTheClassicalTwinAnswers()
        {
            using var s = new Automation.ApiSession();
            var w = new WorldDocument();
            w.Environment.FloorMaterial = "wood";
            w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.02 }, "PLA").MassKg = 0.1;
            w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.2, Z = 0.02 }, "ÇELİK").MassKg = 0.1;
            Call(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() }.ToJsonString());
            Call(s, "sim.step", "{\"dt\":0.01,\"steps\":100}");
            var r = Call(s, "world.couplings");
            _out.WriteLine((LinkModel.Default == null ? "no model shipped: " : "shipped model: ") + r.ToJsonString().Substring(0, Math.Min(400, r.ToJsonString().Length)));
            if (LinkModel.Default == null)
            {
                Assert.Null(r["model"]);
                Assert.NotNull(r["classical"]);
                return;
            }

            Assert.True(LinkModel.Default.CheckError < 1e-4);
            Assert.True((long)r["agreement"]!["checks"]! > 0, "the links operator checked the model");
            Assert.True(((JsonArray)r["pairs"]!).Count > 0);
        }

        /// <summary>
        /// [hf-baglanti] Format 2 reads a fixed body as its own node and a part beside it from the box's nearest point, as the
        /// pipeline does (its values for the same box and parts, to 1e-9): a plastic block resting on a steel plate turned 30°
        /// (0.4 of its reach over the top face, pressed at 1 g, slide ratio 0.37, 0.5 mm over it by its own reach) and a rubber
        /// block beside the plate's end pushed into it at 2 N/kg (its normal level: slide ratio past any grip, pressed at
        /// 0.18 g); a tilted aluminium can 1.2 mm over a wooden floor by its reach, and the block and the can, their reaches
        /// overlapping 26 % along their centres' line.
        /// </summary>
        [Fact]
        public void FormatTwoReadsAFixedBodyAsThePipelineDoes()
        {
            double y = Math.PI / 6;
            var plate = new LinkModel.Fixed
            {
                Half = new[] { 0.1, 0.08, 0.02 }, Material = "celik", Position = new Mechanics.Vec3(0.01, -0.02, 0.02),
                Orientation = Mechanics.Quat.FromAxisAngle(new Mechanics.Vec3(0, 0, 1), y)
            };
            var top = new LinkModel.Part
            {
                Half = new[] { 0.02, 0.015, 0.01 }, Material = "plastik", Position = new Mechanics.Vec3(0.03, 0.01, 0.0505),
                Velocity = new Mechanics.Vec3(0.1, -0.05, 0), Push = new Mechanics.Vec3(1.5, -0.5, 0), PushPerKg = Math.Sqrt(1.5 * 1.5 + 0.5 * 0.5), TemperatureC = 85,
                Orientation = Mechanics.Quat.FromAxisAngle(new Mechanics.Vec3(0, 0, 1), 0.4)
            };
            var can = new LinkModel.Part
            {
                Shape = "cylinder", Half = new[] { 0.015, 0.03 }, Material = "aluminyum", Position = new Mechanics.Vec3(0.05, 0.04, 0.03),
                Velocity = new Mechanics.Vec3(0, 0.2, 0), TemperatureC = 150, Orientation = Mechanics.Quat.FromAxisAngle(new Mechanics.Vec3(1, 0, 0), 1.0)
            };
            var side = new LinkModel.Part
            {
                Half = new[] { 0.02, 0.015, 0.01 }, Material = "kaucuk", Position = new Mechanics.Vec3(0.01 + Math.Cos(y) * 0.13, -0.02 + Math.Sin(y) * 0.13, 0.01),
                Push = new Mechanics.Vec3(-2, 0, 0), PushPerKg = 2, TemperatureC = 20
            };
            void Same(double[] want, double[] got)
            {
                Assert.Equal(want.Length, got.Length);
                for (int i = 0; i < want.Length; i++) Assert.True(Math.Abs(want[i] - got[i]) < 1e-9 * Math.Max(1, Math.Abs(want[i])), $"[{i}] {got[i]:R} for {want[i]:R}");
            }

            Same(new[] { 1.0, 0, 0, 0, 0, -1, -1.0969100130080565, -1.6989700043360187, 3.8948696567452528, 0.55, -0.4, 2.690196080028514, 1.6532125137753437,
                11.301029995663981, 1.0020796263931209, -0.8873453591370686, -1.0324520237811379, 0, 0, 0, 0, 0, 1, 1 }, LinkModel.FixedFeatures(plate));
            Same(new[] { 1.0, 0.389960210171809, 0, 0.1118033988749895, 0.3673547248503808, -0.4349131877467667, 0.4387482193696061, 0.65, 0.65,
                -0.3998659297080761, -1.5698309967145032, 1, 1, 0.018569533817705267, 0.17609125905568188 }, LinkModel.FixedPairFeatures(plate, top));
            Same(new[] { 1.0, 1.1141720290623112, 0, 0, 11810.0, 4.0722498976502886, 0.7035623639735145, 0, 0, -0.4963914411576805, -1.5698309967145032,
                1, 0.17655971534850942, 0.19236150089405643, 0.7909527690145696 }, LinkModel.FixedPairFeatures(plate, side));
            Same(new[] { 1.0, 0.6666666666666666, 0, 0.2, 0, -6, 0.5196152422706632, 1.3, 1.3, -0.5231964055275148, -1.3467874862246563, 0, 1,
                0.0259748011519413, 0.33623273101639406 }, LinkModel.FloorPairFeatures2(can, "ahsap"));
            Same(new[] { 0.0, 0.5766481951490815, -0.13260713930027337, 0.26925824035672524, -0.23908906293186488, -12.788838831565172, 0.458257569495584,
                0.65, 0.65, -0.3983635040560619, -1.3822042167407849, 0, 0, -0.2596193447389865, -1.2938779939904204 }, LinkModel.PairFeatures2(top, can));
            Assert.Equal(LinkModel.NodeLength(2), LinkModel.FixedFeatures(plate).Length);
            Assert.Equal(LinkModel.EdgeLength(2), LinkModel.FixedPairFeatures(plate, top).Length);
        }

        /// <summary>
        /// [hf-baglanti] Format 3 reads the true distance between a pair's shapes, as the pipeline does (its own numbers, from
        /// another engine's distance routine): blocks, a tilted can, a ball and a turned steel plate, touching, 0.5 mm, 4.5 mm,
        /// 16 mm, 21 mm, 26 mm apart and past the 50 mm that is "far"; the line between the centres says −2.3 mm for the first
        /// pair, which is 4.5 mm apart. Last, how hard the two pushes press the pair together, in g.
        /// </summary>
        [Fact]
        public void FormatThreeReadsTheTrueGapAsThePipelineDoes()
        {
            var z = new Mechanics.Vec3(0, 0, 1);
            LinkModel.Part Of(string shape, double[] half, string material, Mechanics.Vec3 at, Mechanics.Quat turn, double px = 0, double py = 0) => new LinkModel.Part
            {
                Shape = shape, Half = half, Material = material, Position = at, Orientation = turn, Push = new Mechanics.Vec3(px, py, 0), PushPerKg = Math.Sqrt(px * px + py * py)
            };
            var parts = new[]
            {
                Of("box", new[] { 0.02, 0.015, 0.01 }, "plastik", new Mechanics.Vec3(0.03, 0.01, 0.0505), Mechanics.Quat.FromAxisAngle(z, 0.4), 1.5, -0.5),
                Of("cylinder", new[] { 0.015, 0.03 }, "aluminyum", new Mechanics.Vec3(0.07, 0.04, 0.03), Mechanics.Quat.FromAxisAngle(new Mechanics.Vec3(1, 0, 0), 1.0)),
                Of("box", new[] { 0.03, 0.01, 0.02 }, "celik", new Mechanics.Vec3(0.03, 0.06, 0.02), Mechanics.Quat.FromAxisAngle(z, 0.4), 0, -2),
                Of("sphere", new[] { 0.02 }, "kaucuk", new Mechanics.Vec3(-0.03, 0.02, 0.06), Mechanics.Quat.Identity)
            };
            var plate = new LinkModel.Fixed
            {
                Half = new[] { 0.1, 0.08, 0.02 }, Material = "celik", Position = new Mechanics.Vec3(0.01, -0.02, 0.02), Orientation = Mechanics.Quat.FromAxisAngle(z, Math.PI / 6)
            };
            void Same(double[] got, double share, double log, double press)
            {
                Assert.Equal(LinkModel.EdgeLength(3), got.Length);
                var want = new[] { share, log, press };
                for (int i = 0; i < 3; i++) Assert.True(Math.Abs(want[i] - got[15 + i]) < 2e-5, $"[{15 + i}] {got[15 + i]:R} for {want[i]:R}");
            }

            Same(LinkModel.PairFeatures3(parts[0], parts[1]), 0.062879410985, 0.742147791822, 0.084885495891);
            Same(LinkModel.PairFeatures3(parts[0], parts[2]), 0.327295639032, 1.34358554976, 0.130535720164);
            Same(LinkModel.PairFeatures3(parts[0], parts[3]), 0.340060280561, 1.22936461441, -0.157297083286);
            Same(LinkModel.PairFeatures3(parts[1], parts[2]), 0, 0, 0.088977733022);
            Same(LinkModel.PairFeatures3(parts[1], parts[3]), 0.769230769231, 1.707570176098, 0);
            Same(LinkModel.PairFeatures3(parts[2], parts[3]), 0.445992158061, 1.425001486802, 0.098893221218);
            Same(LinkModel.FixedPairFeatures3(plate, parts[0]), 0.018569533818, 0.176091259056, 1);
            Same(LinkModel.FixedPairFeatures3(plate, parts[1]), 0, 0, 1);
            Same(LinkModel.FixedPairFeatures3(plate, parts[2]), 0, 0, 1);
            Same(LinkModel.FixedPairFeatures3(plate, parts[3]), 0, 0, 1);
            Same(LinkModel.FloorPairFeatures3(parts[1], "ahsap"), 0.0259748011519413, 0.33623273101639406, 0);
            Assert.InRange(LinkModel.GapBetween(parts[0], parts[1]), -0.0024, -0.0023);   // they overlap, by the line between the centres

            // format 4: the same gap in hundredths of a millimetre
            void Near(double[] three, double want)
            {
                var four = LinkModel.WithNearGap(three);
                Assert.Equal(LinkModel.EdgeLength(4), four.Length);
                Assert.Equal(three, four.Take(18));
                Assert.True(Math.Abs(want - four[18]) < 2e-4, $"{four[18]:R} for {want:R}");
            }

            Near(LinkModel.PairFeatures3(parts[0], parts[1]), 2.6563525);
            Near(LinkModel.PairFeatures3(parts[1], parts[2]), 0);
            Near(LinkModel.PairFeatures3(parts[1], parts[3]), 3.6990569);
            Near(LinkModel.FixedPairFeatures3(plate, parts[0]), 1.7075702);
            Near(LinkModel.FloorPairFeatures3(parts[1], "ahsap"), 2.0714645);
        }

        /// <summary>
        /// [zemin-tutusu] The world's floor grip scales every pair on the floor, so a model trained with it reads the floor's
        /// friction scaled (the pipeline's own numbers for a rubber block pushed on wood at 1.2 of the table); one whose card
        /// does not name it reads the materials' table, and a grip outside the card's range is outside its training.
        /// </summary>
        [Fact]
        public void TheFloorsGripReachesAModelTrainedWithIt()
        {
            var block = new LinkModel.Part
            {
                Half = new[] { 0.02, 0.015, 0.01 }, Material = "kaucuk", Position = new Mechanics.Vec3(0.03, 0.01, 0.01),
                Push = new Mechanics.Vec3(-2, 0, 0), PushPerKg = 2, TemperatureC = 20
            };
            void Same(double[] want, double[] got)
            {
                Assert.Equal(want.Length, got.Length);
                for (int i = 0; i < want.Length; i++) Assert.True(Math.Abs(want[i] - got[i]) < 1e-9 * Math.Max(1, Math.Abs(want[i])), $"[{i}] {got[i]:R} for {want[i]:R}");
            }

            Same(new[] { 1.0, 0.3713906763541037, 0, 0, 0.26696371094746385, -0.5735461425817762, 0.7636753236814713, 0, 0, -0.8101204564586855,
                -1.5698309967145032, 0, 1, 0, 0 }, LinkModel.FloorPairFeatures2(block, "ahsap", 0, 1.2));
            Same(new[] { 0.0, 0, 0, 0, 1, 0, 0, 0, 2.7781512503836434, 0.648, -1, 3.230448921378274, -0.8239087409443188, 10.041392685158225,
                0, 0, 0, 0, 0, 0, 0, 0, 1 }, LinkModel.FloorFeatures("ahsap", 0, 1.2));

            string path = Write(2.0);
            try
            {
                var model = LinkModel.Load(path, out _)!;
                IReadOnlyList<string> Why(double grip)
                {
                    var w = new WorldDocument();
                    w.Environment.FloorMaterial = "wood";
                    w.Environment.Friction = grip;
                    w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose(), "PLA");
                    w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.055 }, "PLA");
                    return WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null).OutsideLinkScope(model);
                }

                Assert.False(model.Scope.ReadsGrip);
                Assert.Empty(Why(1.6));
                (model.Scope.MinGrip, model.Scope.MaxGrip) = (0.3, 1.5);
                Assert.Empty(Why(0.9));   // the default: 1.2 of the table on wood
                Assert.Empty(Why(-1));   // none: the table itself
                Assert.Contains("floor grip: 2.13", Why(1.6));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// [hf-baglanti] A world outside what the model was trained on (two blocks on a floor, apart) is answered by the classical
        /// twin alone, as a whole, with why: an aluminium block on a steel one (the model, asked, gave 3.6 % contact with the
        /// block it stood on and 99.3 % with the floor it did not touch), a block on a fixed platform, a hinged pendulum. The
        /// classical answer is the engine's own: the stacked blocks touch each other and the lower one the floor.
        /// </summary>
        [Fact]
        public void AWorldOutsideTheModelsTrainingIsAnsweredByTheClassicalTwin()
        {
            string path = Write(2.0);
            try
            {
                var model = LinkModel.Load(path, out _)!;
                (IReadOnlyList<string> Why, JsonNode Answer) Run(WorldDocument w)
                {
                    var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
                    for (int i = 0; i < 300; i++) p.Advance(1e-3, null);
                    var why = p.OutsideLinkScope(model);
                    Assert.Equal(why.Count == 0, p.AdviseLinks(model) != null);
                    using var s = new Automation.ApiSession();
                    Call(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() }.ToJsonString());
                    Call(s, "sim.step", "{\"dt\":0.01,\"steps\":30}");
                    var r = Call(s, "world.couplings", new JsonObject { ["model"] = path }.ToJsonString());
                    _out.WriteLine(string.Join("; ", why) + " → " + r.ToJsonString().Substring(0, Math.Min(300, r.ToJsonString().Length)));
                    return (why, r);
                }

                var stack = new WorldDocument();
                stack.Environment.FloorMaterial = "wood";
                var low = stack.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.02 }, "ÇELİK");
                var top = stack.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.06 }, "ALÜMİNYUM");
                var (why, r) = Run(stack);
                Assert.Contains("not on the floor: " + top.Id, why);
                Assert.DoesNotContain("not on the floor: " + low.Id, why);
                Assert.Null(r["model"]);
                Assert.Contains("not on the floor: " + top.Id, ((JsonArray)r["out_of_scope"]!).Select(x => (string)x!));
                var classical = ((JsonArray)r["classical"]!).Select(x => ((string)x!["a"]!, (string)x["b"]!)).ToList();
                Assert.Contains(classical, c => (c.Item1 == low.Id || c.Item2 == low.Id) && (c.Item1 == top.Id || c.Item2 == top.Id));
                Assert.Contains(classical, c => (c.Item1 == low.Id || c.Item2 == low.Id) && (c.Item1 == InteractionGraph.World || c.Item2 == InteractionGraph.World));
                Assert.DoesNotContain(classical, c => (c.Item1 == top.Id || c.Item2 == top.Id) && (c.Item1 == InteractionGraph.World || c.Item2 == InteractionGraph.World));

                var platform = new WorldDocument();
                platform.Environment.FloorMaterial = "wood";
                var deck = platform.AddBody("box", 0.1, 0.1, 0.04, new WorldPose { Z = 0.02 }, "ÇELİK");
                deck.IsStatic = true;
                var on = platform.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.06 }, "PLA");
                platform.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.2, Z = 0.02 }, "PLA");
                (why, r) = Run(platform);
                Assert.Contains("fixed body: " + deck.Id, why);
                Assert.Contains("not on the floor: " + on.Id, why);
                Assert.Null(r["model"]);

                // [hf-denetim] the step's links operator counts who answered: two blocks on a hinge (no model has seen a joint)
                // the classical twin once (their contacts made at the start; nothing after), never the model; sim.plan shows it
                var row = new WorldDocument();
                row.Environment.FloorMaterial = "wood";
                var left = row.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.02 }, "PLA");
                var right = row.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.05, Z = 0.02 }, "PLA");
                row.Joints.Add(new WorldJoint { Id = row.NextId("J"), Kind = WorldJointKind.Hinge, ObjectA = right.Id, ObjectB = left.Id, AnchorX = 0.025, AnchorZ = 0.02, AxisY = 1 });
                using (var s = new Automation.ApiSession())
                {
                    Call(s, "world.load", new JsonObject { ["world_json"] = row.ToJson() }.ToJsonString());
                    Call(s, "sim.step", "{\"dt\":0.01,\"steps\":150}");
                    var learned = Call(s, "sim.plan")["learned"];
                    _out.WriteLine("sim.plan learned: " + learned?.ToJsonString());
                    if (LinkModel.Default != null)
                    {
                        Assert.Equal(0, (long)learned![0]!["answered"]!);
                        Assert.Equal(1, (long)learned[0]!["classical"]!["joint"]!);
                    }
                }

                var apart = new WorldDocument();
                apart.Environment.FloorMaterial = "wood";
                apart.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.02 }, "ÇELİK");
                apart.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.055, Z = 0.02 }, "ALÜMİNYUM");   // neighbours: one window
                (why, r) = Run(apart);
                Assert.Empty(why);
                Assert.NotNull(r["model"]);
                Assert.Equal(3, ((JsonArray)r["pairs"]!).Count);
                var inScope = WorldPhysics.Build(apart, new Automation.ApproximateGeometry(apart, Design.PartLibrary.Default).GeometryOf, null);
                inScope.LinkModel = model;
                inScope.LinkCheckSteps = 500;
                for (int i = 0; i < 1500; i++) inScope.Advance(1e-3, null);
                Assert.Equal(3, inScope.LinkAnswered);
                Assert.Empty(inScope.LinkFallbacks);
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// [hf-denetim] A model that keeps disagreeing with the engine is set aside: the all-zero net says contact (p 0.88) for
        /// every pair, so beside two blocks apart its precision is exactly 2/3 (each check: two floor contacts right, the blocks'
        /// pair wrong), under the 0.7 floor once 40 pairs are in (the 14th check), and the classical answer stands from then on,
        /// with an event; one block alone is outside its training (2–5 parts): never asked, never checked, never set aside.
        /// </summary>
        [Fact]
        public void AModelThatKeepsDisagreeingIsSetAside()
        {
            string path = Write(2.0);
            try
            {
                var model = LinkModel.Load(path, out _)!;
                WorldPhysics World(int blocks)
                {
                    var w = new WorldDocument();
                    w.Environment.FloorMaterial = "wood";
                    for (int i = 0; i < blocks; i++) w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = 0.055 * i }, "PLA").MassKg = 0.1;   // neighbours 15 mm apart
                    var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Design.PartLibrary.Default).GeometryOf, null);
                    p.LinkModel = model;
                    p.LinkCheckSteps = 500;
                    return p;
                }

                var two = World(2);
                for (int i = 0; i < 7500; i++) two.Advance(1e-3, null);
                var a = two.LinkAgreement;
                _out.WriteLine($"two blocks: {a.Checks} pairs checked, set aside: {two.LinkSetAside}");
                Assert.NotNull(two.LinkSetAside);
                Assert.Equal(42, a.Checks);   // the 14th check (42 pairs) put it under the floor; none after
                Assert.Contains(two.Scene.PendingEvents, e => e.Code == EventCodes.LearnedModelSetAside);

                var one = World(1);
                for (int i = 0; i < 21000; i++) one.Advance(1e-3, null);
                _out.WriteLine($"one block: {one.LinkAgreement.Checks} pairs checked, set aside: {one.LinkSetAside ?? "no"}");
                Assert.Null(one.LinkSetAside);
                Assert.Equal(0, one.LinkAgreement.Checks);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static JsonNode Call(Automation.ApiSession s, string method, string args = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }
    }
}
