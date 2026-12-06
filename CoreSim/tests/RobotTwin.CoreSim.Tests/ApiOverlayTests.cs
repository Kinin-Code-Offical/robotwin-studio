using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [deney-csv-karsilastirma] A falling box's height with the free-fall formula and a measurement 2 mm high on one chart:
    /// the simulation meets the formula, the measurement's bias comes back, a formula that does not read is named, and the
    /// chart is written as SVG and PNG.
    /// </summary>
    public sealed class ApiOverlayTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-overlay-" + Guid.NewGuid().ToString("N"));

        public ApiOverlayTests() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, true);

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

        private static string Q(string s) => JsonValue.Create(s)!.ToJsonString();

        [Fact]
        public void AFallMeetsItsFormulaAndAMeasurementOnOneChart()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.8],\"name\":\"Kutu\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.3,\"accuracy\":\"fine\",\"rate\":500}");
            string z = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"body/\"}")).Select(c => (string)c!["name"]!).First(n => n.EndsWith("/pz", StringComparison.Ordinal));

            double h0 = (double)Ok(s, "analysis.channel", "{\"name\":\"" + z + "\",\"max\":10}")["channels"]![0]!["values"]![0]!;   // where the body's centre starts

            // the measurement: the same fall, read 2 mm high at 100 Hz
            var csv = new StringBuilder("time,z\n");
            for (double t = 0.0; t <= 0.29; t += 0.01)
                csv.Append(t.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append((h0 - 0.5 * 9.80665 * t * t + 0.002).ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            string file = Path.Combine(_dir, "fall.csv");
            File.WriteAllText(file, csv.ToString());

            string svg = Path.Combine(_dir, "fall.svg");
            var r = Ok(s, "analysis.overlay", "{\"channel\":\"" + z + "\",\"formula\":\"h0 - 0.5*g0*t^2\",\"vars\":{\"h0\":" + h0.ToString("R", CultureInfo.InvariantCulture) + "},\"measured\":{\"path\":" + Q(file) + ",\"column\":\"z\"},\"path\":" + Q(svg) + "}");
            Assert.True((double)r["vs_formula"]!["rms"]! < 5e-4, r.ToJsonString());   // the simulated fall is free fall
            Assert.Equal(-0.002, (double)r["vs_measured"]!["bias"]!, 3);   // simulation − measurement: the measurement reads 2 mm high
            Assert.True((int)r["vs_measured"]!["samples"]! >= 29);
            string chart = File.ReadAllText(svg);
            Assert.Contains("<polyline", chart);
            Assert.Contains("<circle", chart);   // the measurement's points
            Assert.Contains("#1A7F37", chart);   // the formula's line

            string png = Path.Combine(_dir, "fall.png");
            Ok(s, "analysis.overlay", "{\"channel\":\"" + z + "\",\"formula\":\"0.8 - 0.5*g0*t^2\",\"path\":" + Q(png) + "}");
            var bytes = File.ReadAllBytes(png);
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, bytes.Take(4));

            var band = Ok(s, "analysis.overlay", "{\"channel\":\"" + z + "\",\"runs\":3}")["band"]!;
            Assert.Equal(3, (int)band["runs"]!);   // the run and two more with other seeds
            Assert.True((double)band["mean_width"]! >= 0);

            var bad = Request(s, "analysis.overlay", "{\"channel\":\"" + z + "\",\"formula\":\"0.8 - * t\"}");
            Assert.Equal("invalid_formula", (string)bad["error"]!["data"]!["reason"]!);
            Assert.Equal("unknown_channel", (string)Request(s, "analysis.overlay", "{\"channel\":\"nope\"}")["error"]!["data"]!["reason"]!);
        }
    }
}
