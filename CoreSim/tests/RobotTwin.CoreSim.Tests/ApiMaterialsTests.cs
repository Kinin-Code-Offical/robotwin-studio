using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[malzeme-api] The materials a program can find, and a world's own ones made, changed, renamed and taken out through the API.</summary>
    public class ApiMaterialsTests
    {
        private readonly ITestOutputHelper _out;

        public ApiMaterialsTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Call(ApiSession s, string method, JsonObject p) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString())!)!;

        private static JsonNode Ok(ApiSession s, string method, JsonObject? p = null)
        {
            var r = Call(s, method, p ?? new JsonObject());
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Refused(ApiSession s, string method, JsonObject p)
        {
            var r = Call(s, method, p);
            Assert.True(r["error"] != null, method + " was not refused");
            return (string)r["error"]!["message"]!;
        }

        private static JsonObject Edit(params JsonObject[] ops) => new JsonObject { ["ops"] = new JsonArray(ops.Select(o => (JsonNode)o).ToArray()) };

        private static JsonObject Material(string name, params (string Key, JsonNode Value)[] rest)
        {
            var o = new JsonObject { ["op"] = "material", ["name"] = name };
            foreach (var (k, v) in rest) o[k] = v;
            return o;
        }

        private static JsonObject Box(string material) => new JsonObject
        {
            ["op"] = "add_body", ["shape"] = "box", ["size"] = new JsonArray(0.1, 0.1, 0.1), ["material"] = material, ["position"] = new JsonArray(0, 0, 0.05), ["name"] = "Box",
        };

        private static double Mass(ApiSession s, string id) => (double)Ok(s, "geometry.mass", new JsonObject { ["object"] = id })["mass_kg"]!;

        private static ApiSession Empty()
        {
            var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = "empty", ["world"] = true });
            return s;
        }

        /// <summary>Every material of the list is taken by its name and by its English one, and weighs what the list says.</summary>
        [Fact]
        public void EveryListedMaterialIsTakenAndWeighsWhatItSays()
        {
            using var s = Empty();
            var all = Ok(s, "materials.list").AsArray();
            _out.WriteLine(string.Join(", ", all.Select(m => $"{m!["name"]}/{m["name_en"]}{(m["E_pa"] == null ? "*" : "")}")));
            Assert.True(all.Count > 25);
            Assert.Equal(all.Count, all.Select(m => (string)m!["name"]!).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            var steel = Ok(s, "materials.list", new JsonObject { ["query"] = "steel" }).AsArray().First(m => (string)m!["name"]! == "ÇELİK")!;
            Assert.Equal("STEEL", (string)steel["name_en"]!);
            Assert.InRange((double)steel["E_pa"]!, 1.9e11, 2.15e11);
            Assert.InRange((double)steel["melting_c"]!, 1300, 1550);
            foreach (var m in all)
            {
                double density = (double)m!["density"]!;
                foreach (string name in new[] { (string)m["name"]!, (string)m["name_en"]! })
                {
                    string id = (string)Ok(s, "world.edit", Edit(Box(name)))["ids"]![0]!;
                    Assert.True(Math.Abs(Mass(s, id) - density * 0.001) < 1e-6 * density * 0.001 + 1e-12, $"{name}: {Mass(s, id)} kg, {density} kg/m³ said");
                    Ok(s, "world.undo");
                }
            }
        }

        /// <summary>A material of the world's own is made from a library one, a body is of it, and the body follows its change, its new name and its going.</summary>
        [Fact]
        public void ABodyFollowsItsWorldsOwnMaterial()
        {
            using var s = Empty();
            string id = (string)Ok(s, "world.edit", Edit(Material("My alloy", ("base", "steel"), ("density", 5000)), Box("my alloy")))["ids"]![1]!;
            Assert.Equal(5.0, Mass(s, id), 9);
            var own = Ok(s, "materials.list", new JsonObject { ["own"] = true }).AsArray().Single()!;
            var steel = Ok(s, "materials.list", new JsonObject { ["own"] = false, ["query"] = "ÇELİK" }).AsArray().Single()!;
            Assert.Equal("ÇELİK", (string)own["base"]!);
            foreach (string same in new[] { "E_pa", "poisson", "yield_pa", "ultimate_pa", "elongation", "specific_heat", "expansion_per_k", "friction_static", "restitution" })
                Assert.Equal((double)steel[same]!, (double)own[same]!, 9);

            Ok(s, "world.edit", Edit(Material("My alloy", ("density", 6000))));
            Assert.Equal(6.0, Mass(s, id), 9);
            Ok(s, "world.edit", Edit(Material("My alloy", ("rename", "Alloy 2"))));
            var body = Ok(s, "world.describe")["objects"]!.AsArray().Single(o => (string)o!["id"]! == id)!;
            Assert.Equal("Alloy 2", (string)body["material"]!);
            Assert.Equal(6.0, Mass(s, id), 9);
            Ok(s, "world.undo");
            Ok(s, "world.undo");
            Assert.Equal(5.0, Mass(s, id), 9);
            Ok(s, "world.edit", Edit(Material("My alloy", ("remove", true))));
            body = Ok(s, "world.describe")["objects"]!.AsArray().Single(o => (string)o!["id"]! == id)!;
            Assert.Equal("ÇELİK", (string)body["material"]!);
            Assert.Equal("STEEL", (string)body["material_en"]!);
            Assert.Equal((double)steel["density"]! * 0.001, Mass(s, id), 9);
            Assert.Empty(Ok(s, "materials.list", new JsonObject { ["own"] = true }).AsArray());
        }

        /// <summary>A try-out and a refused edit change nothing, in the world or in the solvers' table; a world is not given another world's material.</summary>
        [Fact]
        public void ATryOutLeavesTheMaterialsAsTheyWere()
        {
            using var s = Empty();
            string name = "Alloy " + Guid.NewGuid().ToString("N").Substring(0, 8);
            Ok(s, "world.edit", Edit(Material(name, ("base", "aluminium"), ("density", 2000))));
            var dry = Edit(Material(name, ("density", 100)));
            dry["dry_run"] = true;
            Ok(s, "world.edit", dry);
            Assert.Equal(2000, UserMaterials.Find(name)!.Density);
            Refused(s, "world.edit", Edit(Material(name, ("density", 100)), Box("no such material")));
            Assert.Equal(2000, UserMaterials.Find(name)!.Density);
            using var other = Empty();
            Assert.Contains("not known", Refused(other, "world.edit", Edit(Box(name))));
            Assert.Contains("base", Refused(s, "world.edit", Edit(Material("New one", ("density", 100)))));
            Assert.Contains("library", Refused(s, "world.edit", Edit(Material("steel", ("density", 100)))));
            Assert.Contains("yield", Refused(s, "world.edit", Edit(Material(name, ("yield_pa", 3e8), ("ultimate_pa", 2e8)))));
            Assert.Contains("stress_strain", Refused(s, "world.edit", Edit(Material(name, ("stress_strain", new JsonArray(new JsonArray(0, 0)))))));
        }

        /// <summary>The solvers take it: half the stiffness bends twice as far, and the world keeps it in its file.</summary>
        [Fact]
        public void HalfTheStiffnessBendsTwiceAsFar()
        {
            using var s = Empty();
            Ok(s, "world.edit", Edit(Material("Stiff", ("base", "steel"), ("E_pa", 2e11)), Material("Soft", ("base", "steel"), ("E_pa", 1e11))));
            Ok(s, "model.new");
            Ok(s, "model.edit", Edit(new JsonObject { ["op"] = "add_shape", ["kind"] = "box", ["params"] = new JsonObject { ["x"] = 100, ["y"] = 10, ["z"] = 5 } }));
            double Bend(string material) => (double)Ok(s, "part.stress", new JsonObject
            {
                ["material"] = material, ["element_size"] = 5, ["fixed"] = "-x",
                ["loads"] = new JsonArray(new JsonObject { ["kind"] = "force", ["faces"] = "+x", ["force"] = new JsonArray(0, 0, -5) }),
            })["max_displacement"]!;
            double stiff = Bend("Stiff"), soft = Bend("Soft");
            _out.WriteLine($"{stiff:0.######} mm, {soft:0.######} mm");
            Assert.Equal(2, soft / stiff, 4);

            string path = Path.Combine(Path.GetTempPath(), "rw-malzeme-" + Guid.NewGuid().ToString("N") + ".rwworld");
            try
            {
                Ok(s, "world.save", new JsonObject { ["path"] = path });
                using var read = new ApiSession();
                Ok(read, "world.load", new JsonObject { ["path"] = path });
                Assert.Equal(new[] { "Stiff", "Soft" }, Ok(read, "materials.list", new JsonObject { ["own"] = true }).AsArray().Select(m => (string)m!["name"]!));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A tension test's curve makes the material: its fitted values as they come, and one given beside it stands.</summary>
        [Fact]
        public void ATensionTestMakesAMaterial()
        {
            using var s = Empty();
            var curve = new JsonArray(Enumerable.Range(0, 21).Select(i => i * 0.0002).Select(e => (JsonNode)new JsonArray(e, 70e9 * e))
                .Concat(Enumerable.Range(1, 10).Select(i => (JsonNode)new JsonArray(0.004 + i * 0.01, 280e6 + i * 4e6))).ToArray());
            Ok(s, "world.edit", Edit(Material("Tested", ("base", "aluminium"), ("stress_strain", curve), ("elongation", 0.2))));
            var m = Ok(s, "materials.list", new JsonObject { ["own"] = true }).AsArray().Single()!;
            _out.WriteLine(m.ToJsonString());
            Assert.InRange((double)m["E_pa"]!, 69.9e9, 70.1e9);
            Assert.InRange((double)m["yield_pa"]!, 270e6, 290e6);
            Assert.Equal(320e6, (double)m["ultimate_pa"]!, 0);
            Assert.Equal(0.2, (double)m["elongation"]!, 9);
            Assert.Equal(31, m["stress_strain"]!.AsArray().Count);
        }

        /// <summary>[kaucuk-agirlik] A rubber box is rubber by any of its names (it weighed as ABS); a rubber wheel is a tyre on a plastic rim.</summary>
        [Theory]
        [InlineData("KAUÇUK")]
        [InlineData("rubber")]
        [InlineData("kaucuk")]
        public void RubberWeighsAsRubber(string name)
        {
            using var s = Empty();
            string box = (string)Ok(s, "world.edit", Edit(Box(name)))["ids"]![0]!;
            Assert.Equal(1.1, Mass(s, box), 9);
            var wheel = Box(name);
            wheel["shape"] = "wheel";
            wheel["name"] = "Wheel";
            wheel["size"] = new JsonArray(0.065, 0.026, 0.026);
            string id = (string)Ok(s, "world.edit", Edit(wheel))["ids"]![0]!;
            Assert.Equal(1040 * 0.55 * Math.PI / 4 * 0.065 * 0.065 * 0.026, Mass(s, id), 9);
        }

        /// <summary>A pair of materials is one, by either language's names: taken out by one name, it is gone.</summary>
        [Fact]
        public void AFrictionPairIsOneByEitherName()
        {
            using var s = Empty();
            JsonObject Pair(string a, string b, params (string, JsonNode)[] rest)
            {
                var o = new JsonObject { ["op"] = "friction_pair", ["a"] = a, ["b"] = b };
                foreach (var (k, v) in rest) o[k] = v;
                return o;
            }

            Ok(s, "world.edit", Edit(Pair("steel", "wood", ("static", 0.9), ("kinetic", 0.8)), Pair("AHŞAP", "ÇELİK", ("static", 0.2), ("kinetic", 0.1))));
            Assert.Single(((WorldRunner)s.Runner!).World.FrictionPairs!);
            Ok(s, "world.edit", Edit(Pair("wood", "steel", ("remove", true))));
            Assert.Null(((WorldRunner)s.Runner!).World.FrictionPairs);
        }

        /// <summary>[malzeme-oturum] Two sessions give one name two materials: each is answered with its own, however the calls are mixed.</summary>
        [Fact]
        public void TwoSessionsDoNotShareAName()
        {
            string name = "Shared " + Guid.NewGuid().ToString("N").Substring(0, 8);
            ApiSession With(double e, double density)
            {
                var s = Empty();
                Ok(s, "world.edit", Edit(Material(name, ("base", "PLA"), ("E_pa", e), ("density", density))));
                Ok(s, "model.new");
                Ok(s, "model.edit", Edit(new JsonObject { ["op"] = "add_shape", ["kind"] = "box", ["params"] = new JsonObject { ["x"] = 200, ["y"] = 20, ["z"] = 10 } }));
                return s;
            }

            double First(ApiSession s) => (double)Ok(s, "part.random_vibration", new JsonObject
            {
                ["fixed"] = "-x", ["psd"] = new JsonArray(new JsonArray(5, 0.001), new JsonArray(2000, 0.001)), ["axis"] = "z", ["modes"] = 2, ["element_size"] = 8, ["material"] = name,
            })["frequencies"]![0]!;

            using var a = With(3.5e9, 1240);
            double alone = First(a);
            using var b = With(70e9, 1240);
            double other = First(b);
            _out.WriteLine($"{alone:0.0} Hz, {other:0.0} Hz");
            Assert.Equal(Math.Sqrt(20), other / alone, 4);
            Assert.Equal(alone, First(a));
            Assert.Equal(alone / Math.Sqrt(2), With2(a), 2);
            Assert.Equal(other, First(b));

            // the same at once, on two threads
            double[] mixed = new double[6];
            System.Threading.Tasks.Parallel.Invoke(
                () => { for (int k = 0; k < 6; k += 2) mixed[k] = First(a); },
                () => { for (int k = 1; k < 6; k += 2) mixed[k] = First(b); });
            Assert.All(new[] { 0, 2, 4 }, k => Assert.Equal(alone / Math.Sqrt(2), mixed[k], 2));
            Assert.All(new[] { 1, 3, 5 }, k => Assert.Equal(other, mixed[k], 6));

            double With2(ApiSession s)
            {
                Ok(s, "world.edit", Edit(Material(name, ("density", 2480))));
                return First(s);
            }
        }

        /// <summary>[malzeme-oturum] Worlds run side by side, each on its own copy, are analysed with their own material.</summary>
        [Fact]
        public void WorldsRunSideBySideKeepTheirMaterials()
        {
            string name = "Side " + Guid.NewGuid().ToString("N").Substring(0, 8);
            double[] density = { 1000, 2000, 4000, 8000 }, found = new double[8], weight = new double[8];
            System.Threading.Tasks.Parallel.For(0, found.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
            {
                var world = new RobotTwin.CoreSim.Sandbox.WorldDocument { Title = "side" };
                var m = ProjectMaterial.From("PLA", name);
                m.Density = density[i % 4];
                world.Materials = new List<ProjectMaterial> { m };
                var bar = world.AddBody("box", 0.2, 0.02, 0.01, new RobotTwin.CoreSim.Sandbox.WorldPose { Z = 0.1 }, name);
                using (var run = new WorldRunner(world, new RunnerOptions { Firmware = false }))
                {
                    run.Step(0.01);
                    weight[i] = run.Physics!.Scene.Bodies.First(x => x.Id == bar.Id).Mass;
                }

                var settings = new RobotTwin.CoreSim.Analysis.AnalysisSettings { Duration = 0.02, Stress = true, StressModal = true, StressElementSize = 0.008, Firmware = false };
                settings.StressObjects.Add(bar.Id);
                bar.IsStatic = true;
                found[i] = RobotTwin.CoreSim.Analysis.AnalysisRun.Run(world, settings).Stress.Single().Modal!.Frequencies[0];
            });
            _out.WriteLine(string.Join(" ", found.Select(f => f.ToString("0.0")))+ " Hz");
            for (int i = 0; i < found.Length; i++)
            {
                Assert.True(Math.Abs(weight[i] / (density[i % 4] * 0.2 * 0.02 * 0.01) - 1) < 1e-9, $"{i}: {weight[i]} kg");
                Assert.True(Math.Abs(found[i] * Math.Sqrt(density[i % 4] / 1000) / found[0] - 1) < 1e-4, $"{i}: {found[i]} Hz beside {found[0]} at 1000 kg/m³");
            }
        }
    }
}
