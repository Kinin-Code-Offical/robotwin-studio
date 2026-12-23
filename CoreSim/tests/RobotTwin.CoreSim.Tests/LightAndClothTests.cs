using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [isin-kumas] A curtain hung before a wall: whatever ranges with light reads the curtain, where it read the wall behind it;
    /// and what a line sensor sees under it is what lies there.
    /// </summary>
    public sealed class LightAndClothTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson) =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static ApiSession World(string bodies, string environment = "{}")
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":" + environment + "}");
            Ok(s, "world.edit", "{\"ops\":[" + bodies + "]}");
            return s;
        }

        private const string Wall = "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,2,2],\"position\":[2,0,0],\"name\":\"Duvar\",\"fixed\":true}";
        private const string Curtain = ",{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.6,0.6,0.001],\"position\":[1,0,1],\"rpy_deg\":[0,90,0],\"name\":\"Perde\",\"params\":{\"cloth\":\"true\"}}";

        [Theory]
        [InlineData(false, 1.95)]
        [InlineData(true, 1.0)]
        public void WhatRangesWithLightReadsTheCurtain(bool hung, double want)
        {
            using var s = World(Wall + (hung ? Curtain : string.Empty));
            Ok(s, "sensor.add", "{\"name\":\"r\",\"type\":\"range\",\"offset\":[0,0,1],\"range_max\":5}");
            Ok(s, "sensor.add", "{\"name\":\"l\",\"type\":\"lidar\",\"offset\":[0,0,1],\"samples\":3,\"angle_min\":-0.01,\"angle_max\":0.01,\"range_max\":5}");
            Ok(s, "sim.step", "{\"dt\":0.005}");
            var range = Ok(s, "sensor.read", "{\"name\":\"r\"}");
            Assert.InRange((double)range["range"]!, want - 0.01, want + 0.01);
            var objects = ((WorldRunner)s.Runner!).World.Objects;
            string met = objects.Single(o => o.Name == (hung ? "Perde" : "Duvar")).Id;
            Assert.Equal(met, (string)range["hit_object"]!);
            foreach (var d in Ok(s, "sensor.read", "{\"name\":\"l\"}")["ranges"]!.AsArray()) Assert.InRange((double)d!, want - 0.01, want + 0.01);
            var ray = Ok(s, "geometry.raycast", "{\"from\":[0,0,1],\"direction\":[1,0,0]}");
            Assert.InRange((double)ray["distance_m"]!, want - 0.01, want + 0.01);
            Assert.Equal(met, (string)ray["object"]!);
        }

        /// <summary>
        /// [yanki-konisi] The API's range with "sound" hears as the module does: water and a pole beside its axis, not a wall that leans
        /// the sound away.
        /// </summary>
        [Fact]
        public void ASoundRangeHearsAnEcho()
        {
            const string bodies = "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[1,1,0.2],\"position\":[0,0,0],\"params\":{\"water\":\"true\"}},"
                + "{\"op\":\"add_body\",\"shape\":\"cylinder\",\"size\":[0.05,0.05,1],\"position\":[4,0.1,1],\"fixed\":true,\"name\":\"Direk\"},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.01,1,1],\"position\":[-4,0,1],\"rpy_deg\":[0,0,50],\"fixed\":true}";
            using var s = World(bodies);
            Ok(s, "sensor.add", "{\"name\":\"su\",\"type\":\"range\",\"sound\":true,\"offset\":[0,0,0.6],\"rpy_deg\":[0,90,0]}");
            Ok(s, "sensor.add", "{\"name\":\"direk\",\"type\":\"range\",\"sound\":true,\"offset\":[3.3,0,1.5]}");
            Ok(s, "sensor.add", "{\"name\":\"egik\",\"type\":\"range\",\"sound\":true,\"offset\":[-4.8,0,1.5],\"range_max\":1}");
            Ok(s, "sim.step", "{\"dt\":0.005}");
            Assert.InRange((double)Ok(s, "sensor.read", "{\"name\":\"su\"}")["range"]!, 0.39, 0.41);
            var pole = Ok(s, "sensor.read", "{\"name\":\"direk\"}");
            double want = Math.Sqrt(0.7 * 0.7 + 0.1 * 0.1) - 0.025;
            Assert.InRange((double)pole["range"]!, want - 0.003, want + 0.003);
            Assert.Equal(((WorldRunner)s.Runner!).World.Objects.Single(o => o.Name == "Direk").Id, (string)pole["hit_object"]!);
            Assert.Equal("no_return", (string)Ok(s, "sensor.read", "{\"name\":\"egik\"}")["status"]!);
        }

        /// <summary>The line sensor under test at (x, y, height) over a floor with a black tape along x = 0.</summary>
        private static double Line(ApiSession s, double x, double z, string rpy = "[0,0,0]")
        {
            string name = "c" + Guid.NewGuid().ToString("N").Substring(0, 6);
            Ok(s, "sensor.add", FormattableString.Invariant($"{{\"name\":\"{name}\",\"type\":\"line\",\"offset\":[{x},0,{z}],\"rpy_deg\":{rpy}}}"));
            return (double)Ok(s, "sensor.read", "{\"name\":\"" + name + "\"}")["value"]!;
        }

        [Fact]
        public void ALineSensorReadsWhatLiesUnderIt()
        {
            const string bodies = "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.002],\"position\":[1,0,0],\"material\":\"rubber\",\"fixed\":true},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.002],\"position\":[2,0,0],\"material\":\"paper\",\"fixed\":true},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.2,0.2,0.004],\"position\":[3,0,0.05],\"material\":\"glass\",\"fixed\":true}";
            using var s = World(bodies);
            Ok(s, "sim.step", "{\"dt\":0.005}");
            double floor = Line(s, 0, 0.02);
            Assert.InRange(floor, 0.8, 0.9);
            Assert.InRange(Line(s, 0, 0), 0.8, 0.9);          // the sensor's point on the floor itself
            Assert.InRange(Line(s, 1, 0.02), 0.07, 0.09);     // a rubber mat
            Assert.InRange(Line(s, 2, 0.02), 0.84, 0.86);     // a sheet of paper
            Assert.InRange(Line(s, 3, 0.08), 0.6 * floor, floor);   // through a sheet of glass, less of it
            Assert.Equal(0, Line(s, 0, 1.5));                 // nothing near enough to give light back
            Assert.Equal(0, Line(s, 0, 0.02, "[180,0,0]"));   // looking up
        }
    }
}
