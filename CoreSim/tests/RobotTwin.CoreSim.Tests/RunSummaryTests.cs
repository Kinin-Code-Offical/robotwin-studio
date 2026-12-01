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
    /// [ai-ozet] A run told by rules: its failures in order with what came just before each, the warnings grouped, a part's
    /// stress against its yield, the numbers worth knowing; in English and in Turkish; through the API and atop the HTML report.
    /// </summary>
    public class RunSummaryTests
    {
        private readonly ITestOutputHelper _out;

        public RunSummaryTests(ITestOutputHelper output) => _out = output;

        private static AnalysisResult Recorded()
        {
            var r = new AnalysisResult { SimulatedSeconds = 2, WorldTitle = "Test" };
            r.Events.Add(new EventLine { Time = 0.10, Source = "U1", Kind = "warning", Code = EventCodes.PinOvercurrent, Message = "D9 aşırı akım", English = "D9 overcurrent" });
            r.Events.Add(new EventLine { Time = 0.40, Source = "Kutu", Kind = "impact", Code = EventCodes.Impact, Message = "Kutu çarptı", English = "Kutu was struck", Value = 120 });
            r.Events.Add(new EventLine { Time = 0.41, Source = "Kutu", Kind = "failure", Code = EventCodes.BodyBroken, Message = "Kutu kırıldı", English = "Kutu broke" });
            r.Events.Add(new EventLine { Time = 0.50, Source = "U2", Kind = "warning", Code = EventCodes.PinOvercurrent, Message = "D3 aşırı akım", English = "D3 overcurrent" });
            r.Events.Add(new EventLine { Time = 0.60, Source = "U1", Kind = "warning", Code = EventCodes.PinOvercurrent, Message = "D9 aşırı akım", English = "D9 overcurrent" });
            r.Events.Add(new EventLine { Time = 0.70, Source = "Kutu", Kind = "impact", Code = EventCodes.Impact, Message = "Kutu çarptı", English = "Kutu was struck", Value = 40 });

            var tight = new StressResult { ObjectId = "O5", Name = "Bracket", Material = "PLA", Yield = 50e6 };
            tight.Frames.Add(new StressFrame { Time = 0.3, MaxVonMises = 40e6, MinSafetyFactor = 1.25 });
            var broken = new StressResult { ObjectId = "O6", Name = "Arm", Material = "PLA", Yield = 50e6 };
            broken.Frames.Add(new StressFrame { Time = 0.9, MaxVonMises = 60e6, MinSafetyFactor = 50.0 / 60 });
            var easy = new StressResult { ObjectId = "O7", Name = "Base", Material = "Steel", Yield = 250e6 };
            easy.Frames.Add(new StressFrame { Time = 0.2, MaxVonMises = 25e6, MinSafetyFactor = 10 });
            r.Stress.Add(tight);
            r.Stress.Add(broken);
            r.Stress.Add(easy);
            return r;
        }

        [Fact]
        public void FailuresComeFirstWithWhatCameJustBefore()
        {
            var s = RunSummary.Of(Recorded());
            _out.WriteLine(s.Text());
            Assert.Equal(2, s.Failures);
            Assert.Equal(2, s.Warnings);

            // the body broke at 0.41 s, just after it was struck at 0.40 s; then the arm passed its yield at 0.9 s
            var broke = s.Findings[0];
            Assert.Equal((SummarySeverity.Failure, EventCodes.BodyBroken, "Kutu", 0.41), (broke.Severity, broke.Code, broke.Source, broke.Time));
            Assert.Equal("Kutu broke", broke.Text);
            Assert.Equal("just before (0.4 s): Kutu was struck", broke.Cause);
            var arm = s.Findings[1];
            Assert.Equal(("stress_yield", "Arm"), (arm.Code, arm.Source));
            Assert.Contains("60 MPa against 50 MPa", arm.Text);
            Assert.StartsWith("2 failures in 2 s; the first at 0.41 s: Kutu: Kutu broke", s.Headline);

            // the warnings: the pins' overcurrent once, three times, from both boards; the bracket's thin margin
            var pins = s.Findings.Single(f => f.Code == EventCodes.PinOvercurrent);
            Assert.Equal((SummarySeverity.Warning, 3, "U1, U2", 0.10), (pins.Severity, pins.Count, pins.Source, pins.Time));
            var margin = s.Findings.Single(f => f.Code == "stress_margin");
            Assert.Contains("safety factor of only 1.25", margin.Text);

            // the notes: the part with the least margin of those that hold, the hardest of the two impacts
            Assert.Contains(s.Findings, f => f.Code == "stress_ok" && f.Source == "Base" && f.Severity == SummarySeverity.Note);
            var impact = s.Findings.Single(f => f.Code == EventCodes.Impact);
            Assert.Equal((120.0, 2, 0.40), (impact.Value, impact.Count, impact.Time));
        }

        [Fact]
        public void ItIsWrittenInTurkishToo()
        {
            var s = RunSummary.Of(Recorded(), turkish: true);
            _out.WriteLine(s.Text(true));
            Assert.StartsWith("2 s içinde 2 arıza; ilki 0,41 s'de: Kutu: Kutu kırıldı", s.Headline);
            Assert.Equal("hemen öncesinde (0,4 s): Kutu çarptı", s.Findings[0].Cause);
            Assert.Contains("- [uyarı]", s.Text(true));
        }

        [Fact]
        public void AQuietRunSaysSo()
        {
            var s = RunSummary.Of(new AnalysisResult { SimulatedSeconds = 1.5 });
            Assert.Equal("1.5 s ran without failures or warnings.", s.Headline);
            Assert.Empty(s.Findings);
        }

        [Fact]
        public void TheSummaryComesThroughTheApiAndTopsTheReport()
        {
            using var s = new ApiSession();
            Request(s, "world.load", "{\"example\":\"empty\"}");
            Request(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Assert.Equal("no_analysis", (string)Request(s, "analysis.summary", "{}")["error"]!["data"]!["reason"]!);
            Request(s, "analysis.run", "{\"seconds\":0.5,\"accuracy\":\"fast\",\"rate\":200}");

            var sum = Request(s, "analysis.summary", "{}")["result"]!;
            _out.WriteLine(sum.ToJsonString());
            Assert.Equal(0, (int)sum["failures"]!);
            var motion = ((JsonArray)sum["findings"]!).Select(f => f!.AsObject()).First(f => (string)f["code"]! == "motion");
            Assert.Equal("Kutu", (string)motion["source"]!);
            Assert.InRange((double)motion["value"]!, 0.45, 1.0);   // it fell about 0.47 m onto the floor and bounced
            Assert.StartsWith((string)sum["headline"]!, (string)sum["text"]!);
            var tr = Request(s, "analysis.summary", "{\"language\":\"tr\"}")["result"]!;
            Assert.Contains("en uzun yolu aldı", (string)tr["text"]!);
            Assert.Equal("invalid_param", (string)Request(s, "analysis.summary", "{\"language\":\"de\"}")["error"]!["data"]!["reason"]!);

            string html = AnalysisReport.Html(Recorded());
            Assert.True(html.IndexOf("class=\"headline fail\"", StringComparison.Ordinal) < html.IndexOf("<table", StringComparison.Ordinal), "the findings above the summary table");
            Assert.Contains("just before (0.4 s): Kutu was struck", html);
        }

        private static JsonObject Request(ApiSession s, string method, string paramsJson)
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            return r;
        }
    }
}
