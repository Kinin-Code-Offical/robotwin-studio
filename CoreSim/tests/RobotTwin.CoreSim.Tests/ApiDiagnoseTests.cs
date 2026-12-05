using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [deney-teshis] experiment.diagnose: the failed runs, the factor that tells failing from passing, the first moment a
    /// failed run went apart from a passing one and the failed run's own happenings ranked as suspects.
    /// </summary>
    public class ApiDiagnoseTests
    {
        private readonly ITestOutputHelper _out;

        public ApiDiagnoseTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Send(ApiSession s, string method, string args)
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
        public void TheFactorThatMakesARunFailComesFirst()
        {
            using var s = new ApiSession();
            Assert.Equal("unknown_experiment", (string)Send(s, "experiment.diagnose", "{}")["error"]!["data"]!["reason"]!);
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.3]}]}");
            // a box let go 30 cm up must reach the floor in 0.35 s: on the Moon it does not
            var ex = Ok(s, "experiment.run", "{\"spec\":{\"name\":\"drop\",\"duration\":0.35,\"repeats\":2,\"firmware\":false,"
                + "\"factors\":[{\"target\":\"environment.Gravity\",\"values\":[9.81,1.62]},{\"target\":\"Kutu.yaw\",\"values\":[0,45]}],"
                + "\"metrics\":[{\"name\":\"low\",\"source\":\"Kutu.z\",\"reduce\":\"min\",\"accept\":\"< 0.06\"}]}}");
            Assert.Equal(4, (int)ex["runs_accepted"]!);   // of eight

            var d = Ok(s, "experiment.diagnose", "{}");
            _out.WriteLine(d.ToJsonString());
            Assert.Equal(4, ((JsonArray)d["failed"]!).Count);
            Assert.All((JsonArray)d["failed"]!, f => Assert.Equal("1.62", (string)f!["levels"]!["environment.Gravity"]!));
            var first = d["factors"]![0]!;
            Assert.Equal("environment.Gravity", (string)first["factor"]!);
            Assert.Equal(-1, (double)first["rank_correlation"]!, 6);   // failing as gravity falls
            Assert.Equal(1, (double)first["failure_rate"]!["1.62"]!);
            Assert.Equal(0, (double)d["factors"]![1]!["strength"]!, 6);   // the yaw does not matter
            var dev = d["first_deviation"]!;
            Assert.StartsWith("body/", (string)dev["channel"]!);   // the box: its fall (acceleration first, a sample in)
            Assert.False((bool)dev["from_start"]!);   // the energy, apart from the start, comes second to what happened
            Assert.InRange((double)dev["time"]!, 0, 0.2);
            Assert.True(Math.Abs((double)dev["failed"]!) < Math.Abs((double)dev["reference"]!));   // the failed box falls slower
            Assert.Equal((int)d["failed_run"]!["seed"]!, (int)d["reference_run"]!["seed"]!);
            Assert.Empty((JsonArray)d["suspects"]!);   // a fall has no happenings: the factor says it

            Ok(s, "experiment.run", "{\"spec\":{\"duration\":0.2,\"repeats\":1,\"firmware\":false,\"metrics\":[{\"name\":\"z\",\"source\":\"Kutu.z\",\"reduce\":\"final\",\"accept\":\"≥ 0\"}]}}");
            Assert.Empty((JsonArray)Ok(s, "experiment.diagnose", "{}")["failed"]!);   // nothing failed: not an error
            Assert.Equal("unknown_experiment", (string)Send(s, "experiment.diagnose", "{\"run_id\":\"nope\"}")["error"]!["data"]!["reason"]!);
        }

        private static AnalysisResult Recorded(bool stall, double? cableAt, bool overcurrentLate)
        {
            var r = new AnalysisResult();
            var st = r.Channels;
            for (int i = 0; i <= 300; i++)
            {
                double t = i / 200.0;
                st.BeginSample(t);
                bool stalled = stall && t >= 0.5;
                st.Set("dev/M1:I", "M1 · I", "A", "Devre/M1", stalled ? 1.4 : 0.3);
                st.Set("dev/M1:RPM", "M1 · RPM", "rpm", "Devre/M1", stalled ? 0 : 3000);
                st.Set("joint/J1/angle", "J1 · açı", "rad", "Eklemler/J1", stalled ? 0.4 : Math.Min(1.2, 1.2 * t));   // the arm stops where the motor stalls
            }

            if (cableAt is { } at) r.Events.Add(new EventLine { Time = at, Source = "C1", Kind = "failure", Code = EventCodes.CableBroken, English = "cable C1 broke" });
            if (overcurrentLate) r.Events.Add(new EventLine { Time = 1.4, Source = "U1", Kind = "warning", Code = EventCodes.DriverOvercurrent, English = "driver U1 over its current" });
            return r;
        }

        [Fact]
        public void AStallBeforeTheDeviationLeadsTheSuspects()
        {
            var bad = Recorded(stall: true, cableAt: 1.2, overcurrentLate: true);
            var good = Recorded(stall: false, cableAt: 1.2, overcurrentLate: false);
            var dev = Diagnosis.FirstDeviation(bad.Channels, good.Channels);
            Assert.NotNull(dev);
            Assert.Equal("dev/M1:I", dev!.Channel);   // the current goes apart first (at 0.5 s), the arm's angle a sample later
            Assert.Equal(0.5, dev.Time, 6);

            var suspects = Diagnosis.Suspects(bad, good, dev);
            foreach (var x in suspects) _out.WriteLine($"{x.Cause} {x.Confidence} {x.Time:F3} {string.Join(",", x.Objects)}: {string.Join(" | ", x.Evidence)}");
            Assert.Equal("stall", suspects[0].Cause);
            Assert.Equal("M1", Assert.Single(suspects[0].Objects));
            Assert.Equal("medium", suspects[0].Confidence);   // a warning at the deviation
            Assert.DoesNotContain(suspects, x => x.Cause == "cable_break");   // the passing run broke its cable too
            Assert.Equal("low", suspects.Single(x => x.Cause == "overcurrent").Confidence);   // a warning long after

            // a cable that broke only in the failed run, before anything went apart: high
            var broke = Recorded(stall: false, cableAt: 0.2, overcurrentLate: false);
            var clean = Recorded(stall: false, cableAt: null, overcurrentLate: false);
            var only = Diagnosis.Suspects(broke, clean, new Deviation { Channel = "joint/J1/angle", Time = 0.25 });
            Assert.Equal(("cable_break", "high"), (only[0].Cause, only[0].Confidence));
        }

        [Fact]
        public void RankCorrelationOfLevelsWithFailing()
        {
            Assert.Equal(1, Diagnosis.RankCorrelation(new double[] { 1, 1, 2, 2 }, new double[] { 0, 0, 1, 1 }), 6);
            Assert.Equal(0.894427, Diagnosis.RankCorrelation(new double[] { 1, 2, 3, 4 }, new double[] { 0, 0, 1, 1 }), 5);   // ties ranked by their mean
            Assert.Equal(-1, Diagnosis.RankCorrelation(new double[] { 1, 1, 2, 2 }, new double[] { 1, 1, 0, 0 }), 6);
            Assert.True(double.IsNaN(Diagnosis.RankCorrelation(new double[] { 1, 2, 3 }, new double[] { 1, 1, 1 })));
        }
    }
}
