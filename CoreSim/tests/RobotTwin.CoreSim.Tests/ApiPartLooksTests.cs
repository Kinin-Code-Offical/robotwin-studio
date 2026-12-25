using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [parca-gorunus] [cubuk-yeri] What a part is made of, how it looks and what it hangs on, set and read through the API; and its
    /// history rolled back: what is added goes in where the bar stands, and nothing crosses it that was not moved over it.
    /// </summary>
    public class ApiPartLooksTests
    {
        private static JsonObject Send(ApiSession s, string method, JsonNode args) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, JsonNode.Parse(args)!);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Refused(ApiSession s, string method, string args)
        {
            string before = Ok(s, "model.get").ToJsonString();
            var r = Send(s, method, JsonNode.Parse(args)!);
            Assert.True(r["error"] != null, method + " " + args + " should be refused");
            Assert.Equal(before, Ok(s, "model.get").ToJsonString());
            return (string)r["error"]!["message"]!;
        }

        private static ApiSession Block()
        {
            var s = new ApiSession();
            Ok(s, "model.new");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"name\":\"Blok\",\"params\":{\"x\":60,\"y\":40,\"z\":10}}]}");
            return s;
        }

        private static JsonObject Part(ApiSession s, string name) => (JsonObject)((JsonArray)Ok(s, "model.get")["objects"]!).First(o => (string)o!["name"]! == name)!;

        [Fact]
        public void APartSaysWhatItIsMadeOfAndWeighs()
        {
            using var s = Block();
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Blok\",\"material\":\"steel\"},{\"op\":\"add_shape\",\"kind\":\"box\",\"name\":\"Kapak\",\"params\":{\"x\":20,\"y\":20,\"z\":5},\"at\":[0,0,10],\"material\":\"PETG\",\"infill\":1}]}");
            var block = Part(s, "Blok");
            Assert.Equal("ÇELİK", (string)block["material"]!);
            Assert.Null(block["infill"]);   // solid, whatever a print's would be
            Assert.Equal(ModelMaterials.Get("ÇELİK").Color, (string)block["color"]!);
            Assert.Equal(24000 * 1e-6 * MaterialDensity.Steel, (double)block["mass_g"]!, 6);
            var lid = Part(s, "Kapak");
            Assert.Equal(1, (double)lid["infill"]!);
            Assert.Equal(2000 * 1e-6 * MaterialDensity.Petg, (double)lid["mass_g"]!, 6);

            // a colour given by hand stays when the material changes; the same edit may give both
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Kapak\",\"color\":\"red\"},{\"op\":\"set\",\"id\":\"Kapak\",\"material\":\"ABS\",\"infill\":0.2}]}");
            lid = Part(s, "Kapak");
            Assert.Equal(("ABS", "#FF0000", 0.2), ((string)lid["material"]!, (string)lid["color"]!, (double)lid["infill"]!));

            // the file and the world keep it: the part weighs there what it was said to weigh here
            string dir = Path.Combine(Path.GetTempPath(), "rw-parca-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "blok.rwmodel");
                Ok(s, "model.save", new JsonObject { ["path"] = file }.ToJsonString());
                var kept = ModelDocument.Load(file).Objects.First(o => o.Name == "Kapak");
                Assert.Equal(("ABS", "#FF0000", 0.2), (kept.Material, kept.Color, kept.Infill));
                Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
                var made = Ok(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_model", ["path"] = file, ["objects"] = new JsonArray("Blok") }) }.ToJsonString());
                var world = ((WorldRunner)s.Runner!).World;
                var there = world.Find((string)made["ids"]![0]!)!;
                Assert.Equal("ÇELİK", there.Material);
                double Weighs(JsonNode of) => (double)Ok(s, "geometry.mass", new JsonObject { ["object"] = (string)of["ids"]![0]! }.ToJsonString())["mass_kg"]! * 1000;
                Assert.Equal((double)block["mass_g"]!, Weighs(made), 1);
                JsonNode Add(string more) => Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_model\",\"path\":" + JsonValue.Create(file)!.ToJsonString() + more + "}]}");
                Assert.InRange(Weighs(Add(",\"objects\":[\"Kapak\"],\"position\":[0.2,0,0]")) / (double)lid["mass_g"]!, 0.999, 1.001);
                Assert.InRange(Weighs(Add(",\"position\":[0.4,0,0]")) / ((double)block["mass_g"]! + (double)lid["mass_g"]!), 0.999, 1.001);   // of two kinds: what they weigh together
                Assert.InRange(Weighs(Add(",\"material\":\"ABS\",\"position\":[0.6,0,0]")) / (26000 * 1e-6 * MaterialDensity.Abs), 0.999, 1.001);   // given one, all of it is of that
            }
            finally
            {
                Directory.Delete(dir, true);
            }

            Assert.Contains("not printed", Refused(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Blok\",\"infill\":0.5}]}"));
            Assert.Contains("did you mean", Refused(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Blok\",\"material\":\"stel\"}]}"));
            Refused(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Blok\",\"color\":\"mavimsi\"}]}");
        }

        [Fact]
        public void WhatAPartHangsOnCarriesItAndLeavesItWhereItStood()
        {
            using var s = Block();
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"move\",\"id\":\"Blok\",\"position\":[10,20,30],\"rotation\":[0,0,90]},{\"op\":\"add_shape\",\"kind\":\"cylinder\",\"name\":\"Pim\",\"params\":{\"d\":4,\"h\":8},\"at\":[5,6,7]}]}");
            Vec3 At() => Draft(s).WorldMatrix(Draft(s).Objects.First(o => o.Name == "Pim")).Translation;
            var stood = At();
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Pim\",\"parent\":\"Blok\",\"visible\":false,\"smooth_deg\":40}]}");
            Assert.True((At() - stood).Length < 1e-9);
            var pin = Part(s, "Pim");
            Assert.Equal((string)Part(s, "Blok")["id"]!, (string)pin["parent"]!);
            Assert.False((bool)pin["visible"]!);
            Assert.Equal(40, (double)pin["smooth_deg"]!);
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"move\",\"id\":\"Blok\",\"position\":[11,20,30]}]}");
            Assert.True((At() - stood - new Vec3(1, 0, 0)).Length < 1e-9);
            Assert.Contains("itself", Refused(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Blok\",\"parent\":\"Pim\"}]}"));
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"set\",\"id\":\"Pim\",\"parent\":null,\"smooth_deg\":null}]}");
            Assert.True((At() - stood - new Vec3(1, 0, 0)).Length < 1e-9);
            Assert.Null(Part(s, "Pim")["parent"]);
            Assert.Null(Part(s, "Pim")["smooth_deg"]);
        }

        private static ModelDocument Draft(ApiSession s)
        {
            string file = Path.Combine(Path.GetTempPath(), "rw-parca-" + Guid.NewGuid().ToString("N") + ".rwmodel");
            try
            {
                Ok(s, "model.save", new JsonObject { ["path"] = file }.ToJsonString());
                return ModelDocument.Load(file);
            }
            finally
            {
                File.Delete(file);
            }
        }

        [Fact]
        public void ThePartSaysWhatItIsAndItsParametersWhatTheyAreFor()
        {
            using var s = Block();
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"about\",\"title\":\"Taban\",\"description\":\"Motorun altı\",\"grid_mm\":0.5}]}");
            Ok(s, "model.constrain", "{\"parameters\":{\"w\":60},\"comments\":{\"w\":\"dıştan dışa\"}}");
            var model = Ok(s, "model.get");
            Assert.Equal(("Taban", "Motorun altı", 0.5), ((string)model["title"]!, (string)model["description"]!, (double)model["grid_mm"]!));
            Assert.Equal("dıştan dışa", (string)model["parameters"]![0]!["comment"]!);
            Ok(s, "model.constrain", "{\"comments\":{\"w\":\"\"}}");
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"about\",\"description\":\"\"}]}");
            model = Ok(s, "model.get");
            Assert.True(model["parameters"]![0]!["comment"] == null && model["description"] == null);
            Refused(s, "model.edit", "{\"ops\":[{\"op\":\"about\",\"title\":\" \"}]}");
            Refused(s, "model.edit", "{\"ops\":[{\"op\":\"about\"}]}");
            Refused(s, "model.constrain", "{\"comments\":{\"h\":\"yok\"}}");
        }

        private static double Volume(ApiSession s) => (double)Part(s, "Blok")["volume_mm3"]!;

        private static JsonNode Hole(ApiSession s, string name, double x, double y) =>
            Ok(s, "model.feature", FormattableString.Invariant($"{{\"id\":\"Blok\",\"kind\":\"pocket\",\"at\":[{x},{y},10],\"width\":4,\"length\":4,\"depth\":2,\"name\":\"{name}\"}}"));

        [Fact]
        public void WhatIsAddedToAHistoryRolledBackIsThere()
        {
            using var s = Block();
            Hole(s, "A", -20, 0);
            Hole(s, "B", -10, 0);
            Hole(s, "C", 0, 0);
            Assert.Equal(24000 - 3 * 32, Volume(s), 6);
            var rolled = Ok(s, "model.feature", "{\"id\":\"Blok\",\"kind\":\"rollback\",\"to\":1}");
            Assert.Equal(1, (int)rolled["applied"]!);
            Assert.Equal(1, (int)Part(s, "Blok")["applied"]!);
            Assert.Equal(24000 - 32, Volume(s), 6);

            // it went behind the bar, and the part looked as if nothing had been cut
            var made = Hole(s, "D", 10, 0);
            Assert.Equal(new[] { "A", "D", "B", "C" }, ((JsonArray)made["features"]!).Select(f => (string)f!["name"]!));
            Assert.Equal(2, (int)made["applied"]!);
            Assert.Equal(24000 - 2 * 32, Volume(s), 6);

            // one taken away before the bar: what waited began to be applied in its place
            Ok(s, "model.feature", "{\"id\":\"Blok\",\"kind\":\"remove\",\"feature\":\"A\"}");
            Assert.Equal(24000 - 32, Volume(s), 6);

            // what repeats a feature that waits waits behind it
            var row = Ok(s, "model.feature", "{\"id\":\"Blok\",\"kind\":\"pattern\",\"of\":[\"B\"],\"count\":2,\"step\":[0,8,0],\"name\":\"Sıra\"}");
            Assert.Equal(new[] { "D", "B", "Sıra", "C" }, ((JsonArray)row["features"]!).Select(f => (string)f!["name"]!));
            Assert.Equal(24000 - 32, Volume(s), 6);
            var whole = Ok(s, "model.feature", "{\"id\":\"Blok\",\"kind\":\"rollback\",\"to\":null}");
            Assert.Null(whole["applied"]);
            Assert.Equal(24000 - 4 * 32, Volume(s), 6);
            Refused(s, "model.feature", "{\"id\":\"Blok\",\"kind\":\"rollback\",\"to\":5}");
            Refused(s, "model.feature", "{\"id\":\"Blok\",\"kind\":\"rollback\"}");
        }

        /// <summary>A part rolled back and made a mesh is that mesh: the bar kept, the second feature cut into it was not there.</summary>
        [Fact]
        public void AMeshMadeOfARolledBackPartHasNoBar()
        {
            var o = new ModelObject { Primitive = new PrimitiveSpec { Kind = PrimitiveKind.Box } };
            foreach (var p in PrimitiveSchema.For(PrimitiveKind.Box)) o.Primitive.Set(p.Key, p.Default);
            for (int i = 0; i < 3; i++) ModelFeatures.AddRib(o, Vec3.Zero, new Vec3(1 + i, 0, 0), Vec3.UnitZ, 1);
            ModelFeatures.RollTo(o, 1);
            o.SetMesh(o.LocalMesh());
            Assert.Null(o.RollbackAt);
            ModelFeatures.AddRib(o, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ, 1);
            ModelFeatures.AddRib(o, Vec3.Zero, Vec3.UnitY, Vec3.UnitZ, 1);
            Assert.Equal(2, o.AppliedFeatures.Count);
        }

        /// <summary>Whatever is added, moved, removed or rolled back, only the feature named crosses the bar.</summary>
        [Fact]
        public void OnlyWhatIsMovedOverTheBarCrossesIt()
        {
            int trials = 400 * (int.TryParse(Environment.GetEnvironmentVariable("HUNT"), out int hunt) ? hunt : 1);
            for (int seed = 0; seed < trials; seed++)
            {
                var r = new Random(seed);
                var o = new ModelObject { Primitive = new PrimitiveSpec { Kind = PrimitiveKind.Box } };
                var applied = new List<ModelFeature>();
                var waiting = new List<ModelFeature>();
                for (int step = 0; step < 25; step++)
                {
                    var all = applied.Concat(waiting).ToList();
                    int k = r.Next(all.Count + 1);
                    string what;
                    switch (r.Next(6))
                    {
                        case 0:
                        case 1:
                            what = "add";
                            applied.Add(ModelFeatures.AddRib(o, Vec3.Zero, Vec3.UnitX, Vec3.UnitZ, 1));
                            break;
                        case 2 when k < all.Count:
                            what = "remove " + k;
                            ModelFeatures.Remove(o, k);
                            applied.Remove(all[k]);
                            waiting.Remove(all[k]);
                            break;
                        case 3 when k < all.Count:
                        {
                            int to = r.Next(all.Count);
                            what = "move " + k + " to " + to;
                            Assert.True(ModelFeatures.MoveTo(o, k, to));
                            var f = all[k];
                            bool was = applied.Remove(f);
                            waiting.Remove(f);
                            if (to < applied.Count || (was && to == applied.Count)) applied.Insert(to, f);
                            else waiting.Insert(to - applied.Count, f);
                            break;
                        }

                        case 4 when k < all.Count:
                            what = "pattern of " + k;
                            var made = ModelFeatures.AddPattern(o, new[] { all[k] }, new FeaturePattern());
                            if (waiting.IndexOf(all[k]) is var at && at >= 0) waiting.Insert(at + 1, made);
                            else applied.Add(made);
                            break;
                        default:
                            what = "roll to " + k;
                            ModelFeatures.RollTo(o, k);
                            (applied, waiting) = (all.Take(k).ToList(), all.Skip(k).ToList());
                            break;
                    }

                    string where = "seed " + seed + ", step " + step + ", " + what;
                    Assert.True(applied.Concat(waiting).SequenceEqual(o.Features ?? new List<ModelFeature>()), where + ": the order");
                    Assert.True(applied.SequenceEqual(o.AppliedFeatures), where + ": " + o.AppliedFeatures.Count + " applied, not " + applied.Count);
                    Assert.Equal(waiting.Count > 0 ? applied.Count : (int?)null, o.RollbackAt);
                }
            }
        }
    }
}
