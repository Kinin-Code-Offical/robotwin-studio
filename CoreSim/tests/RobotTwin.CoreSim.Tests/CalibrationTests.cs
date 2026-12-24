using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ikiz-kalibrasyon] A fall recorded under a gravity of 9.0 m/s² is set beside a world with 9.81: the calibration finds
    /// the recording's gravity within 2 %, with a standard error. [model-kalibrasyon] Laboratory curves made from known
    /// numbers (a tensile test on the structural solver's law, a cooling curve, a damped oscillation, each with noise) give
    /// those numbers back.
    /// </summary>
    public sealed class CalibrationTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-calib-" + Guid.NewGuid().ToString("N"));

        public CalibrationTests() => Directory.CreateDirectory(_dir);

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

        private static (string Channel, double[] T, double[] V) Fall(ApiSession s, double? gravity)
        {
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false" + (gravity is double g ? ",\"environment\":{\"gravity\":" + g.ToString("R", CultureInfo.InvariantCulture) + "}" : "") + "}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.8],\"name\":\"Kutu\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.3,\"accuracy\":\"fast\",\"rate\":200}");
            string z = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"body/\"}")).Select(c => (string)c!["name"]!).First(n => n.EndsWith("/pz", StringComparison.Ordinal));
            var series = Ok(s, "analysis.channel", "{\"name\":\"" + z + "\",\"max\":5000}");
            return (z, ((JsonArray)series["time"]!).Select(v => (double)v!).ToArray(), ((JsonArray)series["channels"]![0]!["values"]!).Select(v => (double)v!).ToArray());
        }

        [Fact]
        public void ARecordedFallGivesBackItsGravity()
        {
            string csv = Path.Combine(_dir, "fall.csv");
            using (var real = new ApiSession())
            {
                var (_, t, v) = Fall(real, 9.0);
                var sb = new StringBuilder("time,z\n");
                for (int i = 0; i < t.Length; i += 2) sb.Append(t[i].ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(v[i].ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                File.WriteAllText(csv, sb.ToString());
            }

            using var s = new ApiSession();
            var (z, _, _) = Fall(s, null);
            string md = Path.Combine(_dir, "calibration.md");
            var r = Ok(s, "analysis.calibrate", "{\"recording\":{\"path\":" + Q(csv) + "},\"channels\":{\"z\":\"" + z + "\"},\"params\":[{\"target\":\"environment.gravity\",\"min\":5,\"max\":15,\"start\":12}],\"budget\":30,\"out\":" + Q(md) + "}");
            var g = r["params"]![0]!;
            Assert.Equal(9.0, (double)g["value"]!, 1);
            Assert.True(Math.Abs((double)g["value"]! - 9.0) < 0.18, r.ToJsonString());
            // [dr-hassasiyet] the recording at full precision: the same world fits it exactly, its uncertainty nought
            Assert.True((double)g["sigma"]! >= 0 && (double)g["sigma"]! < 0.5, r.ToJsonString());
            Assert.True((double)r["rms"]![0]!["rms"]! < 0.002);
            Assert.Contains("environment.gravity", File.ReadAllText(md));

            Assert.Equal("invalid_param", (string)Request(s, "analysis.calibrate", "{\"recording\":{\"path\":" + Q(csv) + "},\"channels\":{\"z\":\"" + z + "\"},\"params\":[{\"target\":\"nothing\",\"min\":0,\"max\":1}]}")["error"]!["data"]!["reason"]!);
        }

        private string Csv(string name, string header, double[] x, double[] y)
        {
            var sb = new StringBuilder(header + "\n");
            for (int i = 0; i < x.Length; i++) sb.Append(x[i].ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(y[i].ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            string p = Path.Combine(_dir, name);
            File.WriteAllText(p, sb.ToString());
            return p;
        }

        [Fact]
        public void LaboratoryCurvesGiveBackTheirNumbers()
        {
            var rng = new Random(3);
            double Noise(double scale) => (rng.NextDouble() - 0.5) * 2 * scale;
            using var s = new ApiSession();

            // tensile: E 3.5 GPa, yield 50 MPa, ultimate 60 MPa at 6 % (stress in MPa, 0.2 MPa noise)
            const double E = 3.5e9, Y = 50e6, U = 60e6, elong = 0.06;
            var eps = Enumerable.Range(0, 120).Select(i => i * elong / 119).ToArray();
            var sig = eps.Select(e => (e <= Y / E ? E * e : Y + (U - Y) / (elong - Y / E) * (e - Y / E)) / 1e6 + Noise(0.2)).ToArray();
            var t = Ok(s, "material.calibrate", "{\"test\":\"tensile\",\"data\":{\"path\":" + Q(Csv("tensile.csv", "strain,stress", eps, sig)) + ",\"x\":\"strain\",\"y\":\"stress\"}}");
            Assert.True(Math.Abs((double)t["params"]!["E_pa"]! / E - 1) < 0.03, t.ToJsonString());
            Assert.True(Math.Abs((double)t["params"]!["yield_pa"]! / Y - 1) < 0.03, t.ToJsonString());
            Assert.True(Math.Abs((double)t["params"]!["ultimate_pa"]! / U - 1) < 0.02, t.ToJsonString());

            // [api-parca-degeri] the same curve in another unit is the same material; any unit but Pa was read as MPa
            string file = Q(Csv("tensile-psi.csv", "strain,stress", eps, sig.Select(v => v * 1e6 / 6894.757293168).ToArray()));
            var psi = Ok(s, "material.calibrate", "{\"test\":\"tensile\",\"stress_unit\":\"psi\",\"data\":{\"path\":" + file + ",\"x\":\"strain\",\"y\":\"stress\"}}");
            Assert.Equal((double)t["params"]!["E_pa"]! / 1e9, (double)psi["params"]!["E_pa"]! / 1e9, 2);
            var bar = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"material.calibrate\",\"params\":{\"test\":\"tensile\",\"stress_unit\":\"stone\",\"data\":{\"path\":" + file + ",\"x\":\"strain\",\"y\":\"stress\"}}}")!)!;
            Assert.NotNull(bar["error"]);

            // [bozuk-kayit] a file that is no recording is the caller's mistake, not a fault in the program
            string none = Path.Combine(Path.GetDirectoryName(Csv("tensile.csv", "strain,stress", eps, sig))!, "none.mcap");
            File.WriteAllBytes(none, new byte[400]);
            var refused = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"material.calibrate\",\"params\":{\"test\":\"tensile\",\"data\":{\"path\":" + Q(none) + ",\"x\":\"strain\",\"y\":\"stress\"}}}")!)!;
            Assert.Equal("invalid_param", (string)refused["error"]!["data"]!["reason"]!);

            // heating: from 80 °C to a 22 °C room with τ = 120 s
            var time = Enumerable.Range(0, 200).Select(i => i * 3.0).ToArray();
            var temp = time.Select(x => 22 + 58 * Math.Exp(-x / 120) + Noise(0.1)).ToArray();
            var h = Ok(s, "material.calibrate", "{\"test\":\"heating\",\"data\":{\"path\":" + Q(Csv("cool.csv", "time,temperature", time, temp)) + ",\"x\":\"time\",\"y\":\"temperature\"},\"mass_kg\":0.1,\"area_m2\":0.01,\"specific_heat\":900}");
            Assert.Equal(120, (double)h["params"]!["tau_s"]!, 0);
            Assert.True(Math.Abs((double)h["params"]!["tau_s"]! - 120) < 3, h.ToJsonString());
            Assert.True(Math.Abs((double)h["h_w_m2k"]! - 0.1 * 900 / (0.01 * 120)) < 2.5, h.ToJsonString());

            // damping: ζ = 0.05 at 2 Hz
            var tt = Enumerable.Range(0, 600).Select(i => i * 0.005).ToArray();
            double w = 2 * Math.PI * 2, zeta = 0.05;
            var xx = tt.Select(x => 0.01 * Math.Exp(-zeta * w * x) * Math.Cos(w * Math.Sqrt(1 - zeta * zeta) * x) + Noise(1e-5)).ToArray();
            var d = Ok(s, "material.calibrate", "{\"test\":\"damping\",\"data\":{\"path\":" + Q(Csv("ring.csv", "time,x", tt, xx)) + ",\"x\":\"time\",\"y\":\"x\"}}");
            Assert.True(Math.Abs((double)d["params"]!["zeta"]! - zeta) < 0.003, d.ToJsonString());
            Assert.True(Math.Abs((double)d["frequency_hz"]! - 2) < 0.01, d.ToJsonString());
        }
    }
}
