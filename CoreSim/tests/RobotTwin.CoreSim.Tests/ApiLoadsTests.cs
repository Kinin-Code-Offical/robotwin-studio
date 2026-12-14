using System;
using System.IO;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[yuk-cizelgesi] The timed loads through the API: put on a running world, read, changed, taken away, saved and brought back.</summary>
    public sealed class ApiLoadsTests
    {
        private static JsonObject Send(ApiSession s, string method, JsonNode args) =>
            JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, JsonNode.Parse(args)!);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static double Speed(ApiSession s, string id) => (double)Ok(s, "object.get_pose", "{\"id\":\"" + id + "\"}")["linear_velocity"]![0]!;

        [Fact]
        public void ALoadActsFromNowAndIsChangedSavedAndBroughtBack()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"gravity\":0,\"air_density\":0}}");
            string id = (string)((JsonArray)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"mass_g\":2000,\"name\":\"Kutu\",\"position\":[0,0,1]}]}")["ids"]!)[0]!;
            Ok(s, "sim.step", "{\"duration\":0.2}");
            Ok(s, "sim.snapshot", "{\"name\":\"before\"}");
            var l = Ok(s, "load.add", "{\"target\":\"Kutu\",\"kind\":\"force\",\"vector\":[10,0,0],\"duration\":0.5}");
            Assert.Equal(0.2, (double)l["start"]!, 6);
            Assert.Equal("N", (string)l["unit"]!);
            Ok(s, "sim.step", "{\"duration\":0.1}");
            var now = Ok(s, "load.list")[0]!["now"]!;
            Assert.Equal(10, (double)now["force"]![0]!, 6);
            Assert.Equal(0.5, Speed(s, id), 3);

            // half the push from here on
            Ok(s, "load.set", "{\"id\":\"" + (string)l["id"]! + "\",\"vector\":[5,0,0]}");
            Ok(s, "sim.step", "{\"duration\":0.5}");
            Assert.Equal(0.5 + 0.4 * 5 / 2, Speed(s, id), 3);
            Assert.Null(Ok(s, "load.list")[0]!["now"]);

            // saved with the world, and gone with a restore to before it
            string path = Path.Combine(Path.GetTempPath(), "rw-loads-" + Guid.NewGuid().ToString("N") + ".rwworld");
            try
            {
                Ok(s, "world.save", "{\"path\":" + JsonValue.Create(path)!.ToJsonString() + "}");
                Ok(s, "sim.restore", "{\"id\":\"before\"}");
                Assert.Empty((JsonArray)Ok(s, "load.list"));
                Assert.Equal(0, Speed(s, id), 6);
                Ok(s, "world.load", "{\"path\":" + JsonValue.Create(path)!.ToJsonString() + ",\"firmware\":false}");
                Assert.Equal(5, (double)Ok(s, "load.list")[0]!["vector"]![0]!);
                Ok(s, "sim.step", "{\"duration\":1}");
                Assert.InRange(Speed(s, id), 1.24, 1.26);
            }
            finally
            {
                File.Delete(path);
            }

            Assert.Equal(1, (int)Ok(s, "load.remove", "{\"all\":true}")["removed"]!);
        }

        [Fact]
        public void WhatCannotBeRunIsRefusedWithItsReason()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"name\":\"Kutu\"}]}");
            foreach (var (p, word) in new[]
                     {
                         ("{\"target\":\"Kutu\",\"kind\":\"force\",\"vector\":[1,0,0]}", "duration"),
                         ("{\"target\":\"Kutu\",\"kind\":\"push\",\"vector\":[1,0,0]}", "angular_impulse"),
                         ("{\"target\":\"Kutuu\",\"kind\":\"impulse\",\"vector\":[1,0,0]}", "Kutuu"),
                         ("{\"target\":\"Kutu\",\"kind\":\"impulse\",\"vector\":[1,0,0],\"shape\":\"sine\",\"duration\":1,\"frequency_hz\":2}", "wave"),
                         ("{\"target\":\"Kutu\",\"kind\":\"force\",\"vector\":[1,0,0],\"duration\":1,\"repeat\":3,\"every\":0.5}", "again"),
                         ("{\"target\":\"Kutu\",\"kind\":\"force\",\"vector\":[1,0,0],\"duraton\":1}", "duraton")
                     })
            {
                var e = Send(s, "load.add", JsonNode.Parse(p)!)["error"];
                Assert.True(e != null && e.ToJsonString().Contains(word), p + " → " + e?.ToJsonString());
            }

            Assert.Empty((JsonArray)Ok(s, "load.list"));
        }
    }
}
