using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[geometri-sorgu] Geometry questions against their formulas: gaps between boxes and between balls, a box's mass and inertia, a ray, the graph.</summary>
    public class ApiGeometryTests
    {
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

        private static ApiSession World()
        {
            var w = new WorldDocument();
            void Fixed(WorldObject o, string name)
            {
                o.Name = name;
                o.IsStatic = true;
            }

            Fixed(w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 0, Z = 0.2 }, "ÇELİK"), "A");
            Fixed(w.AddBody("box", 0.1, 0.1, 0.1, new WorldPose { X = 0.3, Z = 0.2 }, "ÇELİK"), "B");
            Fixed(w.AddBody("sphere", 0.1, 0.1, 0.1, new WorldPose { Y = 1, Z = 0.2 }, "ÇELİK"), "C");
            Fixed(w.AddBody("sphere", 0.1, 0.1, 0.1, new WorldPose { Y = 1.5, Z = 0.2 }, "ÇELİK"), "D");
            var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() }.ToJsonString());
            return s;
        }

        [Fact]
        public void GapsMassAndRaysAreTheirFormulas()
        {
            using var s = World();
            var ab = Ok(s, "geometry.distance", "{\"a\":\"A\",\"b\":\"B\"}");
            Assert.InRange((double)ab["distance_m"]!, 0.2 - 1e-6, 0.2 + 1e-6);   // 0.3 apart, 0.1 wide each
            Assert.InRange((double)ab["point_a"]![0]!, 0.05 - 1e-6, 0.05 + 1e-6);
            var cd = Ok(s, "geometry.distance", "{\"a\":\"C\",\"b\":\"D\"}");
            Assert.InRange((double)cd["distance_m"]!, 0.4 - 1e-6, 0.4 + 1e-6);   // 0.5 apart, 0.05 in radius each

            var m = Ok(s, "geometry.mass", "{\"object\":\"A\"}");
            double mass = (double)m["mass_kg"]!;
            Assert.InRange(mass, 7.7, 8.0);   // steel, 1 litre
            double ixx = (double)m["inertia_kg_m2"]![0]![0]!;
            Assert.InRange(ixx, mass * 0.02 / 12 * 0.999, mass * 0.02 / 12 * 1.001);   // m (a² + b²) / 12
            Assert.InRange((double)m["volume_m3"]!, 0.999e-3, 1.001e-3);

            var b = Ok(s, "geometry.bounds", "{\"object\":\"B\"}");
            Assert.InRange((double)b["size"]![0]!, 0.0999, 0.1001);

            var ray = Ok(s, "geometry.raycast", "{\"from\":[0.3,0,1],\"direction\":[0,0,-1]}");
            Assert.Equal("B", (string)ray["name"]!);
            var miss = Ok(s, "geometry.raycast", "{\"from\":[5,5,1],\"direction\":[0,0,-1]}");
            Assert.Equal("floor", (string)miss["object"]!);

            Assert.Empty((JsonArray)Ok(s, "geometry.overlap"));
            Assert.Equal("Bx", (string)Send(s, "geometry.distance", "{\"a\":\"Bx\",\"b\":\"A\"}")["error"]!["data"]!["received"]!);
        }

        [Fact]
        public void TheGraphSaysWhatIsJoinedToWhat()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            var g = Ok(s, "world.graph");
            var edges = ((JsonArray)g["edges"]!).Select(x => x!.AsObject()).ToList();
            Assert.Contains(edges, e => (string)e["kind"]! == "joint");
            Assert.Equal(((JsonArray)Ok(s, "object.list")).Count, ((JsonArray)g["nodes"]!).Count);
        }
    }
}
