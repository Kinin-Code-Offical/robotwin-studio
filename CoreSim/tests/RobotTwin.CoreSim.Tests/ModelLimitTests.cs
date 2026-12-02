using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [gecerlilik] Where the models stop being right, measured: a light body carrying a heavier one (the rigid contacts'
    /// mass-ratio limit, and the run saying so when it is passed), and the headless camera's geometry against the plane it
    /// looks at. The numbers are the validation page's "model limits" table.
    /// </summary>
    public class ModelLimitTests
    {
        private readonly ITestOutputHelper _out;

        public ModelLimitTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!;
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Box(double z, double grams) => string.Format(CultureInfo.InvariantCulture,
            "{{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,{0}],\"mass_g\":{1}}}", z, grams);

        /// <summary>A 5 cm box of 1 kg resting on one of 1 kg / ratio, 1 s: how far a contact goes in, the energy books, the warning.</summary>
        private (double Penetration, double Share, bool Warned) Carry(double ratio)
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "world.edit", "{\"ops\":[" + Box(0.025, 1000 / ratio) + "," + Box(0.075, 1000) + "]}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":100}");
            var a = Ok(s, "sim.accuracy");
            var status = Ok(s, "sim.status");
            var events = (JsonArray)Ok(s, "events.poll");
            bool warned = events.Any(e => (string?)e!["code"] == EventCodes.ModelLimit) && status["model_limits"] is JsonArray { Count: > 0 };
            return ((double)a["rigid_bodies"]!["deepest_penetration_m"]!, (double)a["energy"]!["unaccounted_share"]!, warned);
        }

        [Fact]
        public void ALightBodyCarriesAHeavierOneUpToAHundredTimesItsMass()
        {
            var rows = new[] { 1.0, 10, 100, 1000, 10000 }.Select(r => (Ratio: r, Result: Carry(r))).ToList();
            foreach (var (ratio, (pen, _, warned)) in rows)   // [d21-1b] the validation page's mass-ratio table
                ValidationRecord.Cells("limit.mass-ratio-" + ratio.ToString("0", System.Globalization.CultureInfo.InvariantCulture),
                    new ValidationRecord.Cell(pen * 1000, pen < 1e-3 ? (pen < 1e-4 ? "0.000" : "0.00") : pen < 0.01 ? "0.0" : "0", "mm"),
                    warned ? ValidationRecord.Cell.Of("var", "yes") : ValidationRecord.Cell.Of("yok", "no"));
            foreach (var (ratio, (pen, share, warned)) in rows)
                _out.WriteLine($"1 : {ratio,6:0}  in {pen * 1000,7:0.000} mm  energy unbooked {share * 100,6:0.00} %  {(warned ? "warned" : "")}");

            // within the checked range: under a millimetre (0.66 mm at 1 : 100), no warning
            foreach (var (ratio, (pen, share, warned)) in rows.Where(r => r.Ratio <= 100))
            {
                Assert.InRange(pen, 0, 1e-3);
                Assert.False(warned, "1 : " + ratio + " is inside the checked range");
            }

            // past it: millimetres into the floor, the books open, and the run says so once
            foreach (var (ratio, (pen, _, warned)) in rows.Where(r => r.Ratio >= 1000))
            {
                Assert.True(pen > 1e-3, "1 : " + ratio + " sinks millimetres");
                Assert.True(warned, "1 : " + ratio + " is said to be past the limit");
            }

            Assert.True(rows[4].Result.Penetration >= rows[3].Result.Penetration * 0.9, "no better for a larger ratio");
        }

        [Fact]
        public void TheHeadlessCamerasPointsLieOnThePlaneItSees()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            Ok(s, "render.frame", "{\"eye\":[0,0,1],\"target\":[0.3,0,0],\"width\":32,\"height\":24,\"output\":\"points\"}");   // warm
            var clock = Stopwatch.StartNew();
            var cloud = Ok(s, "render.frame", "{\"eye\":[0,0,1],\"target\":[0.3,0,0],\"width\":320,\"height\":240,\"output\":\"points\"}");
            double ms = clock.Elapsed.TotalMilliseconds;
            var raw = Convert.FromBase64String((string)cloud["data"]!);
            int n = (int)cloud["count"]!;
            double worst = 0, far = 0;
            for (int i = 0; i < n; i++)
            {
                double x = BitConverter.ToSingle(raw, i * 12), y = BitConverter.ToSingle(raw, i * 12 + 4), z = BitConverter.ToSingle(raw, i * 12 + 8);
                worst = Math.Max(worst, Math.Abs(z));   // the floor is z = 0
                far = Math.Max(far, Math.Sqrt(x * x + y * y + (z - 1) * (z - 1)));
            }

            _out.WriteLine($"320 × 240 point cloud of the floor from 1 m, looking down at 73°: {n} points, worst off the plane {worst * 1000:0.000} mm, farthest {far:0.00} m, {ms:0} ms");
            Assert.True(n > 320 * 240 / 2, "the floor fills most of the frame");
            Assert.InRange(worst, 0, 1e-4);   // float32 points: a tenth of a millimetre at a few metres
        }
    }
}
