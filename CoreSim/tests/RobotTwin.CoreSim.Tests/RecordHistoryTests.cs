using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [render-olay-kalan] The replay's histories at their own rates and within a memory limit: a glass of water recorded at
    /// 10 frames a second keeps a sixth of the frames 60 would; a memory limit it passes drops every second frame and says so.
    /// A hot block cooling on the floor is coloured point by point from its temperature field, not in one colour.
    /// </summary>
    public sealed class RecordHistoryTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            return JsonNode.Parse(s.Handle(line)!)!.AsObject();
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = Request(s, method, paramsJson);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static int LiquidFrames(ApiSession s) => s.LastAnalysis!.Liquids.Sum(l => l.Times.Count);

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void TheHistoriesKeepTheirRateAndTheirLimit()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"su-bardagi\",\"world\":true,\"firmware\":false}");
            Ok(s, "analysis.run", "{\"seconds\":0.5,\"accuracy\":\"fast\",\"rate\":120}");
            int full = LiquidFrames(s);
            Ok(s, "analysis.run", "{\"seconds\":0.5,\"accuracy\":\"fast\",\"rate\":120,\"record\":{\"liquid_hz\":10}}");
            int slow = LiquidFrames(s);
            Assert.True(full > 0);
            Assert.InRange(slow * 6.0, full * 0.6, full * 1.4);

            var r = Ok(s, "analysis.run", "{\"seconds\":0.5,\"accuracy\":\"fast\",\"rate\":120,\"record\":{\"memory_mb\":0.02}}");
            Assert.True(LiquidFrames(s) < full, LiquidFrames(s) + " of " + full);
            Assert.Contains(s.LastAnalysis!.Events, e => e.Code == EventCodes.RecordThinned);
        }

        [Fact]
        public void APartWithATemperatureFieldIsColouredPointByPoint()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.12,0.12,0.12],\"position\":[0,0,0.06],\"name\":\"Sıcak\",\"material\":\"PLA\",\"params\":{\"temperature\":\"90\"}}]}");
            Ok(s, "analysis.run", "{\"seconds\":2.0,\"accuracy\":\"fast\",\"rate\":50,\"thermal\":true}");
            var field = Ok(s, "analysis.field", "{\"kind\":\"temperature\",\"object\":\"Sıcak\",\"at\":{\"from\":[0,0,0.005],\"to\":[0,0,0.115],\"n\":2}}");
            double bottom = (double)field["values"]![0]!, top = (double)field["values"]![1]!;
            Assert.True(Math.Abs(top - bottom) > 1e-3, "the floor cools its underside: " + field.ToJsonString());
            var cells = s.LastAnalysis!.HeatFields.Single().Frames.Last();
            double lo = cells.Min(), hi = cells.Max();   // the field's own range at the end
            var frame = Ok(s, "analysis.frame", "{\"time\":2.0,\"width\":96,\"height\":72,\"object\":\"Sıcak\",\"overlay\":\"temperature\",\"shadows\":false,\"scale\":{\"min\":" + lo.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ",\"max\":" + hi.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "}}");
            var px = Convert.FromBase64String((string)frame["data"]!);
            var colours = new HashSet<int>();
            for (int i = 0; i + 2 < px.Length; i += 3)
                if (Math.Abs(px[i] - px[i + 2]) > 30) colours.Add(px[i] << 16 | px[i + 1] << 8 | px[i + 2]);   // the heat palette's hues, not the grey floor
            Assert.True(colours.Count > 4, "several temperatures on one part: " + colours.Count + " fields " + s.LastAnalysis!.HeatFields.Count + " frames " + s.LastAnalysis.HeatFields.Sum(f => f.Frames.Count) + " " + frame["scale"]?.ToJsonString());
        }
    }
}
