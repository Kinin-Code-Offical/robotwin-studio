using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [h11] H11 of the 0.8.0 review: headless, a world's cables silently ran without physics (no plug positions without the
    /// app's models), and a baked geometry file from another state of the world was applied without a word.
    /// </summary>
    public class CablePhysicsStatusTests
    {
        [Fact]
        public void CablesWithoutPlugPositionsAreSaidToRunWithoutPhysics()
        {
            var world = WorldExamples.CarDetailed(PartLibrary.Default);
            Assert.NotEmpty(world.Cables);
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false }, new ApproximateGeometry(world, PartLibrary.Default));
            var s = r.Status();
            Assert.Equal("off", (string)s["cable_physics"]!);
            Assert.Equal(world.Cables.Count, (int)s["cables_without_physics"]!);
            Assert.Equal("approximate", (string)s["geometry"]!);
            var warning = r.DrainEvents().Single(e => e.Source == "cables");
            Assert.Equal(RunnerEventKind.Warning, warning.Kind);
            Assert.Contains("--bake-geometry", warning.Message);
        }

        [Fact]
        public void ABakedGeometryWithPlugsMakesRopesAndSaysWhenTheWorldHasChanged()
        {
            var world = WorldExamples.CarDetailed(PartLibrary.Default);
            var approx = new ApproximateGeometry(world, PartLibrary.Default);
            var root = JsonNode.Parse(BakedGeometry.Export(world, approx))!.AsObject();
            Assert.Equal(BakedGeometry.KeyOf(world), (string)root["world"]!);
            // Plug positions as the app's models would give them (here: a centimetre above each object's origin).
            var pins = new JsonObject();
            foreach (var c in world.Cables) pins[c.Id] = new JsonObject { ["a"] = new JsonArray(0, 0, 0.01), ["b"] = new JsonArray(0, 0, 0.01) };
            root["pins"] = pins;
            string json = root.ToJsonString();

            using (var r = new WorldRunner(world, new RunnerOptions { Firmware = false }, BakedGeometry.Parse(json, approx)))
            {
                var s = r.Status();
                Assert.Equal("on", (string)s["cable_physics"]!);
                Assert.Null(s["cables_without_physics"]);
                Assert.Equal("baked", (string)s["geometry"]!);
                Assert.DoesNotContain(r.DrainEvents(), e => e.Source == "cables" || e.Source == "geometry");
            }

            // The world changed after the file was made (a part made bigger): the file is still used, and says it is old.
            world.Objects.First(o => !o.IsStatic).SizeX += 0.01;
            using (var r = new WorldRunner(world, new RunnerOptions { Firmware = false }, BakedGeometry.Parse(json, new ApproximateGeometry(world, PartLibrary.Default))))
            {
                Assert.Equal("stale", (string)r.Status()["geometry"]!);
                Assert.Contains(r.DrainEvents(), e => e.Source == "geometry" && e.Kind == RunnerEventKind.Warning);
            }
        }
    

        /// <summary>[d19-9] A value no part can have is replaced by the physics and said by the runner: in its status and as a warning.</summary>
        [Fact]
        public void ReplacedInputsAreInTheStatusAndTheEvents()
        {
            var w = new WorldDocument();
            var bad = w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.1 }, "PLA");
            bad.Name = "Kutu";
            bad.SizeX = double.NaN;
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var issues = r.Status()["input_issues"] as JsonArray;
            Assert.NotNull(issues);
            Assert.Contains("Kutu", (string)issues![0]!);
            Assert.Contains(r.DrainEvents(), e => e.Source == "inputs" && e.Kind == RunnerEventKind.Warning);

            var fine = new WorldDocument();
            fine.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.1 }, "PLA");
            using var ok = new WorldRunner(fine, new RunnerOptions { Firmware = false });
            Assert.Null(ok.Status()["input_issues"]);
        }
    }
}
