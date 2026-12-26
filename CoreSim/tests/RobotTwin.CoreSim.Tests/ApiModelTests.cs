using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d12-6] A part built through the API as on the Part page: a 60 × 40 × 20 mm block with a Ø10 hole cut through it, a
    /// robot part beside it, saved as the .rwmodel the app opens and exported as an STL whose volume is the block's less the hole.
    /// </summary>
    public class ApiModelTests
    {
        private readonly ITestOutputHelper _out;

        public ApiModelTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Error(ApiSession s, string method, string paramsJson)
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] != null, method + " should be refused");
            return (string)r["error"]!["message"]!;
        }

        [Fact]
        public void ABlockWithAHoleIsBuiltSavedAndExported()
        {
            using var s = new ApiSession();
            Ok(s, "model.new", "{\"title\":\"Delikli blok\"}");
            var made = Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"name\":\"Blok\",\"params\":{\"x\":60,\"y\":40,\"z\":20}},"
                + "{\"op\":\"add_shape\",\"kind\":\"cylinder\",\"name\":\"Delik\",\"params\":{\"d\":10,\"h\":30},\"at\":[0,0,-5]},"
                + "{\"op\":\"boolean\",\"target\":\"Blok\",\"tools\":[\"Delik\"],\"mode\":\"cut\"},"
                + "{\"op\":\"add_part\",\"template\":\"l-bracket\",\"at\":[60,0,0]}]}");
            var objects = (JsonArray)made["objects"]!;
            _out.WriteLine(made.ToJsonString());
            Assert.Equal(2, objects.Count);   // the hole's cylinder went into the cut
            var block = objects.First(o => (string)o!["name"]! == "Blok")!;
            var size = (JsonArray)block["size"]!;
            Assert.Equal(60, (double)size[0]!, 3);
            Assert.Equal(20, (double)size[2]!, 3);
            Assert.Equal("part", (string)objects.First(o => (string)o!["name"]! != "Blok")!["kind"]!);

            // a mistyped parameter refuses the lot, with the likely one
            Assert.Contains("did you mean", Error(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\",\"params\":{\"fillt\":5}}]}"));
            Assert.Equal(2, ((JsonArray)Ok(s, "model.get")["objects"]!).Count);

            string dir = Path.Combine(Path.GetTempPath(), "rw-apimodel-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string model = Path.Combine(dir, "blok.rwmodel"), stl = Path.Combine(dir, "blok.stl");
                Ok(s, "model.save", "{\"path\":" + JsonValue.Create(model).ToJsonString() + "}");
                Assert.Equal(2, ModelDocument.Load(model).Objects.Count);
                var blockId = (string)block["id"]!;
                var exported = Ok(s, "model.export", "{\"path\":" + JsonValue.Create(stl).ToJsonString() + ",\"objects\":[\"" + blockId + "\"]}");
                Assert.True((int)exported["triangles"]! > 12);
                var mesh = MeshModel.Load(stl, new MeshLoadOptions { Units = MeshUnits.Millimeter });
                double volume = System.Math.Abs(CoreSim.Sandbox.CollisionFit.EnclosedVolume(mesh.Vertices, mesh.Indices)) * 1e9;   // mm³
                double expected = 60 * 40 * 20 - System.Math.PI * 25 * 20;   // the Ø10 hole, its 48-sided polygon a little less
                _out.WriteLine($"STL: {volume:0} mm³ (expected about {expected:0})");
                Assert.InRange(volume, expected - 30, expected + 30);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void AProjectsAssemblyIsBuiltAsAWorldAndKeptInTheProject()
        {
            // [d12-6] the draft's Montaj: opened as the session's world, built with world.edit, put back and saved with the project
            using var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"Gezgin\"}");
            var opened = Ok(s, "assembly.open");
            Assert.Contains("Assembly", (string)opened["title"]!);
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"plate\",\"size\":[0.15,0.1,0.003],\"name\":\"Şasi\"},"
                + "{\"op\":\"add_part\",\"part\":\"dc-motor\",\"name\":\"Sol motor\",\"position\":[0,0.06,0.01]},"
                + "{\"op\":\"join\",\"a\":\"Sol motor\",\"b\":\"Şasi\",\"fastening\":\"vida-somun\"}]}");
            var saved = Ok(s, "assembly.save");
            Assert.Equal(2, (int)saved["objects"]!);
            Assert.Equal(1, (int)saved["joints"]!);
            string path = Path.Combine(Path.GetTempPath(), "rw-apiasm-" + System.Guid.NewGuid().ToString("N") + ".rwproj");
            try
            {
                Ok(s, "circuit.save", "{\"path\":" + JsonValue.Create(path).ToJsonString() + "}");
                var montaj = CoreSim.Sandbox.WorldDocument.FromBytes(CoreSim.Formats.ProjectPackage.Load(path).Montaj!);
                Assert.Contains(montaj.Objects, o => o.Name == "Sol motor");
                Assert.Single(montaj.Joints);
                // and opened again from the draft as it was left
                Assert.Equal(2, ((JsonArray)Ok(s, "assembly.open")["objects"]!).Count);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
