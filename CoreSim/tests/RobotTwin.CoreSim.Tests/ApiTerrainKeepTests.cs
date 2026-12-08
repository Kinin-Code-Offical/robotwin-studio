using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [terrain] What a world's JSON leaves out (its terrain, its embedded designs) goes through every API edit: 0.14.1's
    /// world.edit built the edited world again from its JSON, so a part added to the soil field took its ground away, the
    /// world was saved without terrain.bin and edit.undo did not bring it back (an outside tester's report, 12-08).
    /// </summary>
    public sealed class ApiTerrainKeepTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-terrain-keep-" + Guid.NewGuid().ToString("N"));

        public ApiTerrainKeepTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        private static JsonNode Ok(ApiSession s, string method, JsonObject p)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = p }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        /// <summary>The loaded world saved: its terrain.bin and its embedded designs' names (null, none) in the file.</summary>
        private (byte[]? Terrain, string[] Designs) Saved(ApiSession s, string name)
        {
            string path = Path.Combine(_dir, name + ".rwworld");
            Ok(s, "world.save", new JsonObject { ["path"] = path });
            using var zip = ZipFile.OpenRead(path);
            byte[]? terrain = null;
            if (zip.GetEntry("terrain.bin") is { } e)
            {
                using var ms = new MemoryStream();
                using (var st = e.Open()) st.CopyTo(ms);
                terrain = ms.ToArray();
            }

            return (terrain, zip.Entries.Select(x => x.FullName).Where(n => n.StartsWith("designs/", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }

        private static readonly JsonObject AddBox = new JsonObject
        {
            ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_body", ["shape"] = "box", ["size"] = new JsonArray(0.1, 0.1, 0.1), ["position"] = new JsonArray(0.5, 0.5, 0.3), ["name"] = "Kutu" })
        };

        [Fact]
        public void AnEditKeepsTheGroundAndTheDesignsThroughSaveAndUndo()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = "toprak-alani", ["world"] = true, ["firmware"] = false });
            var (ground, designs) = Saved(s, "before");
            Assert.NotNull(ground);   // the soil field is sculpted ground

            Ok(s, "world.edit", new JsonObject { ["ops"] = AddBox["ops"]!.DeepClone(), ["dry_run"] = true });
            Ok(s, "world.edit", (JsonObject)AddBox.DeepClone());
            var edited = Saved(s, "edited");
            Assert.Equal(ground, edited.Terrain);
            Assert.Equal(designs, edited.Designs);

            Ok(s, "edit.undo", new JsonObject());
            var undone = Saved(s, "undone");
            Assert.Equal(ground, undone.Terrain);
            Assert.Equal(designs, undone.Designs);
            Ok(s, "edit.redo", new JsonObject());
            Assert.Equal(ground, Saved(s, "redone").Terrain);
        }

        [Fact]
        public void ASnapshotTakenAfterAnEditComesBackWithItsGround()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["example"] = "toprak-alani", ["world"] = true, ["firmware"] = false });
            var ground = Saved(s, "before").Terrain;
            Ok(s, "world.edit", (JsonObject)AddBox.DeepClone());
            string id = (string)Ok(s, "sim.snapshot", new JsonObject())["id"]!;
            Ok(s, "sim.step", new JsonObject { ["dt"] = 0.01, ["steps"] = 2 });
            Ok(s, "sim.restore", new JsonObject { ["id"] = id });
            Assert.Equal(ground, Saved(s, "restored").Terrain);
        }

        [Fact]
        public void AWorldsCopyHasItsGround()
        {
            var lib = RobotTwin.CoreSim.Design.PartLibrary.Default;
            var world = WorldCatalog.Build("toprak-alani", lib)!;
            Assert.NotNull(world.Terrain);
            var copy = world.Clone();
            Assert.Equal(world.Terrain!.ToBytes(), copy.Terrain!.ToBytes());
            Assert.NotSame(world.Terrain, copy.Terrain);
            var again = world.Rehydrate(world.ToJson());   // an experiment's run: read back from the JSON
            Assert.Equal(world.Terrain.ToBytes(), again.Terrain!.ToBytes());
            Assert.Equal(world.Designs.Select(d => d.Id), again.Designs.Select(d => d.Id));
        }
    }
}
