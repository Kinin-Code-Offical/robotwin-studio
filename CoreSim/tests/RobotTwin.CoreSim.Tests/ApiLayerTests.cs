using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[analiz-katmanlari] The analysis drawn on the replay: node colours, arrows, legends, notes.</summary>
    public class ApiLayerTests
    {
        private readonly ITestOutputHelper _out;

        public ApiLayerTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, string args = "{}")
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = JsonNode.Parse(args) }.ToJsonString();
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void ASurfaceIsColouredBetweenItsVertices()
        {
            var m = new MeshModel();
            m.Vertices.Add(new Vec3(0, 0, 0));
            m.Vertices.Add(new Vec3(1, 0, 0));
            m.Vertices.Add(new Vec3(0, 1, 0));
            m.Indices.AddRange(new[] { 0, 1, 2 });
            var s = new VisualSurface("P", "P", "body", (0.5, 0.5, 0.5), 1, m, vertexColours: new[] { (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0) });
            Assert.True(s.Raycast(new Vec3(0.25, 0.25, 1), new Vec3(0, 0, -1), 5, out var hit));
            var c = s.ColourAt(hit);
            Assert.Equal(0.5, c.R, 6);   // a quarter of the way to each of the others: half the first's colour
            Assert.Equal(0.25, c.G, 6);
            Assert.Equal(0.25, c.B, 6);
        }

        [Fact]
        public void ASolvedPartIsColouredNodeByNodeAndTheOthersAreNamed()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            string bar = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.02,0.02],\"position\":[0,0,0.2],\"name\":\"Kiris\"},{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.03,0.03,0.03],\"position\":[0.3,0,0.2],\"name\":\"Top\"}]}")["ids"]![0]!;
            Ok(s, "analysis.run", "{\"seconds\":0.3,\"accuracy\":\"fast\",\"rate\":100,\"stress\":[\"" + bar + "\"],\"fem\":{\"instants\":2}}");
            string view = "\"time\":0.29,\"width\":64,\"height\":48,\"object\":\"Kiris\"";
            var stress = Ok(s, "analysis.frame", "{" + view + ",\"overlay\":\"stress\"}");
            _out.WriteLine(stress["legend"]!.ToJsonString() + " " + stress["notes"]?.ToJsonString());
            Assert.True((bool)stress["legend"]![0]!["per_node"]!);
            Assert.Contains("Top", (string)stress["notes"]![0]!);
            var sf = Ok(s, "analysis.frame", "{" + view + ",\"overlay\":\"safety_factor\"}");
            Assert.True((bool)sf["legend"]![0]!["reversed"]!);
            Assert.Equal("×", (string)sf["legend"]![0]!["unit"]!);
            var d = Ok(s, "analysis.frame", "{" + view + ",\"overlays\":[{\"kind\":\"displacement\"},{\"kind\":\"strain\"}]}");
            Assert.Equal("m", (string)d["legend"]![0]!["unit"]!);
            _out.WriteLine(d["legend"]!.ToJsonString());
            // one colouring a picture: the strain asked beside the displacement is named
            Assert.Contains(((JsonArray)d["notes"]!).Select(n => (string)n!), n => n.StartsWith("strain", StringComparison.Ordinal));
            // [analiz-katmanlari-kalan] asked alone, the strain is drawn node by node from the solved part
            var e = Ok(s, "analysis.frame", "{" + view + ",\"overlay\":\"strain\"}");
            _out.WriteLine(e["legend"]!.ToJsonString());
            Assert.True((bool)e["legend"]![0]!["per_node"]!);   // (the bar only lies on the floor: its strain is some 1e-12)
            Assert.Null(e["notes"]?.AsArray().FirstOrDefault(n => ((string)n!).StartsWith("strain", StringComparison.Ordinal)));
        }

        [Fact]
        public void TheContactForcesAreArrowsOverThePicture()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.05],\"name\":\"Kutu\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.5,\"accuracy\":\"fast\",\"rate\":100}");
            string view = "\"time\":0.45,\"width\":64,\"height\":48,\"object\":\"Kutu\"";
            var plain = Ok(s, "analysis.frame", "{" + view + "}");
            var arrows = Ok(s, "analysis.frame", "{" + view + ",\"overlay\":\"contact_forces\"}");
            _out.WriteLine(arrows["legend"]!.ToJsonString());
            Assert.True((int)arrows["legend"]![0]!["lines"]! >= 3, "an arrow (a shaft and its head) for the box resting on the floor");
            Assert.Equal("N", (string)arrows["legend"]![0]!["unit"]!);
            Assert.NotEqual((string)plain["data"]!, (string)arrows["data"]!);

            var e = Send(s, "analysis.frame", "{\"time\":0.1,\"overlay\":\"stres\"}")["error"]!["data"]!;
            Assert.Equal("unknown_overlay", (string)e["reason"]!);
            Assert.Equal("stress", (string)e["suggestions"]![0]!);
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Assert.Equal("unsupported", (string)Send(s, "render.frame", "{\"overlay\":\"safety_factor\"}")["error"]!["data"]!["reason"]!);
        }
    }
}
