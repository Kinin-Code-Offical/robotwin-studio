using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[sonuc-sorgu] Channel questions against their formulas, findings found by themselves, fields read at points.</summary>
    public class ApiResultQueryTests
    {
        private readonly ITestOutputHelper _out;

        public ApiResultQueryTests(ITestOutputHelper output) => _out = output;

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

        private static (double[] T, double[] Y) Wave(Func<double, double> f, double seconds = 1, double rate = 1000)
        {
            int n = (int)Math.Round(seconds * rate) + 1;
            var t = Enumerable.Range(0, n).Select(i => i / rate).ToArray();
            return (t, t.Select(f).ToArray());
        }

        [Fact]
        public void ChannelQuestionsAreTheirFormulas()
        {
            double w = 2 * Math.PI * 5;
            var (t, y) = Wave(x => 2 * Math.Sin(w * x));
            Assert.InRange(ChannelQuery.Rms(t, y), Math.Sqrt(2) - 1e-3, Math.Sqrt(2) + 1e-3);   // A/√2
            Assert.InRange(ChannelQuery.Mean(t, y), -1e-4, 1e-4);
            var (max, at) = ChannelQuery.Max(t, y);
            Assert.Equal(2, max, 6);
            Assert.Equal(0.05, at, 6);   // a quarter period
            var (tw, yw) = ChannelQuery.Window(t, y, 0, 0.1);
            Assert.InRange(ChannelQuery.Integral(tw, yw), 4 / (10 * Math.PI) - 1e-4, 4 / (10 * Math.PI) + 1e-4);   // ∫ 2 sin ωt over half a period = 4/ω
            var (tc, yc) = ChannelQuery.Window(t, y, 0.01, 0.95);
            var up = ChannelQuery.Crossings(tc, yc, 0, "up");
            Assert.Equal(new[] { 0.2, 0.4, 0.6, 0.8 }, up.Select(x => Math.Round(x, 6)).ToArray());
            Assert.InRange(ChannelQuery.TimeAbove(t, y, 0), 0.5 - 1e-6, 0.5 + 1e-6);
            Assert.InRange(ChannelQuery.TimeAbove(t, y, 1), 1.0 / 3 - 1e-3, 1.0 / 3 + 1e-3);   // sin > ½ a third of the time
            Assert.InRange(ChannelQuery.Percentile(y, 50), -0.02, 0.02);
            Assert.InRange(ChannelQuery.Peaks(t, y)[0].Hz, 4.9, 5.1);

            var (_, c) = Wave(x => Math.Cos(w * x));
            Assert.InRange(ChannelQuery.Phase(t, y, t, c, 5), 89, 91);   // the cosine leads by a quarter turn
            Assert.InRange(ChannelQuery.Correlation(t, y, t, y.Select(v => -3 * v).ToArray()), -1 - 1e-9, -0.999999);

            // a second-order step response: overshoot e^(−ζπ/√(1−ζ²)), settling near 4/(ζωn)
            double z = 0.3, wn = 10, wd = wn * Math.Sqrt(1 - z * z);
            var (ts, ys) = Wave(x => 1 - Math.Exp(-z * wn * x) * (Math.Cos(wd * x) + z / Math.Sqrt(1 - z * z) * Math.Sin(wd * x)), 4);
            Assert.InRange(ChannelQuery.Overshoot(ys), 100 * Math.Exp(-z * Math.PI / Math.Sqrt(1 - z * z)) - 0.05, 100 * Math.Exp(-z * Math.PI / Math.Sqrt(1 - z * z)) + 0.05);
            double settle = ChannelQuery.Settling(ts, ys, 0.02);
            _out.WriteLine($"settling {settle:F3} s (envelope 4/(ζωn) = {4 / (z * wn):F3} s)");
            Assert.InRange(settle, 0.9, 4 / (z * wn) + 0.01);
        }

        [Fact]
        public void FindingsComeByThemselves()
        {
            var r = new AnalysisResult();
            var st = r.Channels;
            for (int i = 0; i <= 400; i++)
            {
                double t = i / 200.0;
                st.BeginSample(t);
                bool stalled = t >= 0.5 && t < 1.2;
                st.Set("dev/M1:I", "M1 · I", "A", "Devre/M1", stalled ? 1.2 : 0.3);
                st.Set("dev/M1:RPM", "M1 · RPM", "rpm", "Devre/M1", stalled ? 0 : 3000);
                st.Set("joint/J1/angle", "J1 · açı", "rad", "Eklemler/J1", 0.02 * Math.Exp(1.2 * t) * Math.Sin(2 * Math.PI * 4 * t));   // growing
                st.Set("joint/J2/angle", "J2 · açı", "rad", "Eklemler/J2", 0.05 * Math.Sin(2 * Math.PI * 4 * t));   // steady
                st.Set("body/B/pz", "B · konum z", "m", "Gövdeler/B", 1 - 4.905 * t * t);   // a fall
            }

            var part = new StressResult { ObjectId = "P", Name = "Plate", Material = "PLA", Yield = 50e6 };
            part.Frames.Add(new StressFrame { Time = 0.3, MaxVonMises = 20e6 });
            part.Frames.Add(new StressFrame { Time = 0.6, MaxVonMises = 65e6 });
            r.Stress.Add(part);
            r.Events.Add(new EventLine { Time = 1.5, Source = "C1", Kind = "failure", Code = EventCodes.CableBroken, English = "cable C1 broke" });

            var f = Findings.Of(r);
            foreach (var x in f) _out.WriteLine($"{x.Code} {x.Severity} {x.Time:F3}–{x.Until:F3} {string.Join(",", x.Objects)} {x.Value} {x.Unit}: {x.Message}");
            var stall = Assert.Single(f, x => x.Code == "stall");
            Assert.Equal(0.5, stall.Time, 6);
            Assert.InRange(stall.Until, 1.19, 1.2);
            Assert.Equal(1.2, stall.Value, 6);
            var osc = Assert.Single(f, x => x.Code == "oscillation");
            Assert.Equal("J1", Assert.Single(osc.Objects));
            Assert.InRange(osc.Value, 3.5, 4.5);
            var y = Assert.Single(f, x => x.Code == "yield");
            Assert.Equal((0.6, 65e6, 50e6, Findings.Critical), (y.Time, y.Value, y.Limit, y.Severity));
            Assert.Equal(Findings.Critical, Assert.Single(f, x => x.Code == "cable_break").Severity);
        }

        [Fact]
        public void TheApiAsksTheLastRun()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            string box = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}")["ids"]![0]!;
            Ok(s, "analysis.run", "{\"seconds\":0.25,\"accuracy\":\"fast\",\"rate\":200}");
            string pz = ((JsonArray)Ok(s, "analysis.channels", "{\"prefix\":\"body/\"}")).Select(c => (string)c!["name"]!).First(n => n.EndsWith("/pz", StringComparison.Ordinal));
            string vz = pz.Substring(0, pz.Length - 2) + "vz";

            var min = Ok(s, "analysis.query", "{\"channel\":\"" + pz + "\",\"op\":\"min\"}");
            Assert.Equal("m", (string)min["unit"]!);
            Assert.InRange((double)min["at"]!, 0.24, 0.26);   // still falling at the end
            var first = Ok(s, "analysis.query", "{\"channel\":\"" + pz + "\",\"op\":\"max\"}");
            var integral = Ok(s, "analysis.query", "{\"channel\":\"" + vz + "\",\"op\":\"integral\"}");
            Assert.Equal("m/s·s", (string)integral["unit"]!);
            Assert.InRange((double)integral["value"]!, (double)min["value"]! - (double)first["value"]! - 0.003, (double)min["value"]! - (double)first["value"]! + 0.003);   // ∫ v dt = Δz
            var both = (JsonArray)Ok(s, "analysis.query", "{\"channels\":[\"" + pz + "\",\"" + vz + "\"],\"op\":\"mean\"}");
            Assert.Equal(2, both.Count);

            var e = Send(s, "analysis.query", "{\"channel\":\"" + pz + "z\",\"op\":\"min\"}")["error"]!["data"]!;
            Assert.Equal("unknown_channel", (string)e["reason"]!);
            Assert.Equal(pz, (string)e["suggestions"]![0]!);
            Assert.Equal("invalid_param", (string)Send(s, "analysis.query", "{\"channel\":\"" + pz + "\",\"op\":\"percentile\"}")["error"]!["data"]!["reason"]!);
            Assert.Equal("invalid_param", (string)Send(s, "analysis.query", "{\"channel\":\"" + pz + "\",\"op\":\"medain\"}")["error"]!["data"]!["reason"]!);

            Assert.IsType<JsonArray>(Ok(s, "analysis.findings"));
            var heat = Ok(s, "analysis.field", "{\"kind\":\"temperature\",\"object\":\"Kutu\",\"at\":{\"from\":[0,0,0.025],\"to\":[0,0,0.5],\"n\":2}}");
            _out.WriteLine(heat.ToJsonString());
            Assert.InRange((double)heat["values"]![0]!, 10, 40);   // the box's inside, at the room's temperature
            Assert.Null(heat["values"]![1]);   // half a metre above its origin: not in it
            Assert.Equal("unknown_heat_field", (string)Send(s, "analysis.field", "{\"kind\":\"temperature\",\"object\":\"floor\",\"at\":[0,0,0]}")["error"]!["data"]!["reason"]!);
            Assert.Equal("unknown_flow_frame", (string)Send(s, "analysis.field", "{\"kind\":\"velocity\",\"at\":[0,0,0]}")["error"]!["data"]!["reason"]!);
        }

        [Fact]
        public void AStressFieldIsReadInsideThePartAndNullOutside()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\"}");
            string box = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.02,0.02],\"position\":[0,0,0.2],\"name\":\"Kiris\"}]}")["ids"]![0]!;
            Ok(s, "analysis.run", "{\"seconds\":0.25,\"accuracy\":\"fast\",\"rate\":100,\"stress\":[\"" + box + "\"],\"fem\":{\"instants\":2}}");
            var f = Ok(s, "analysis.field", "{\"kind\":\"stress\",\"object\":\"Kiris\",\"at\":{\"from\":[-0.04,0,0.01],\"to\":[0.2,0,0.01],\"n\":7}}");
            _out.WriteLine(f.ToJsonString());
            var values = ((JsonArray)f["values"]!).ToList();
            Assert.Equal("Pa", (string)f["unit"]!);
            Assert.NotNull(values[0]);   // −4 cm: inside the 10 cm bar (its centre 1 cm above its origin)
            Assert.Null(values[^1]);   // 20 cm: past its end
            var d = Ok(s, "analysis.field", "{\"kind\":\"displacement\",\"object\":\"Kiris\",\"at\":[0,0,0.01]}");
            Assert.NotNull(d["vectors"]![0]);
            Assert.Equal("m", (string)d["unit"]!);
        }
    }
}
