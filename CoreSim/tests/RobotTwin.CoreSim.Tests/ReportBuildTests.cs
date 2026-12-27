using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [otomatik-rapor] The engineering report of a falling box in four forms: every section in the JSON, the picture and the
    /// plots inline in the HTML and beside the Markdown, a PDF that opens (its pages and its pictures), the experiment's theory
    /// value set beside its mean.
    /// </summary>
    public sealed class ReportBuildTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-report-" + Guid.NewGuid().ToString("N"));

        public ReportBuildTests() => Directory.CreateDirectory(_dir);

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
        public void TheReportIsWrittenInFourForms()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.3]}]}");
            Ok(s, "experiment.run", "{\"spec\":{\"name\":\"drop\",\"duration\":0.2,\"repeats\":2,\"firmware\":false,\"metrics\":[{\"name\":\"z\",\"source\":\"Kutu.z\",\"reduce\":\"final\",\"theory\":0.104}]}}");
            Ok(s, "analysis.run", "{\"seconds\":0.3,\"accuracy\":\"fast\",\"rate\":200}");

            var json = Ok(s, "report.build", "{\"path\":" + Q(Path.Combine(_dir, "r.json")) + ",\"purpose\":\"How fast a box falls.\"}");
            Assert.Equal(10, ((JsonArray)json["sections"]!).Count);
            var model = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "r.json")))!;
            var theory = ((JsonArray)model["sections"]!).First(x => (string)x!["key"]! == "theory")!;
            Assert.Equal("z", (string)theory["table"]![1]![0]!);   // the metric beside its theory value
            Assert.Equal("How fast a box falls.", (string)((JsonArray)model["sections"]!)[0]!["paragraphs"]![0]!);

            Ok(s, "report.build", "{\"path\":" + Q(Path.Combine(_dir, "r.html")) + "}");
            string html = File.ReadAllText(Path.Combine(_dir, "r.html"));
            Assert.Contains("data:image/png;base64,", html);   // the picture of the end
            Assert.Contains("<svg", html);   // a plot
            Assert.Contains("Boundary conditions", html);

            double kutu = (double)Ok(s, "geometry.mass", "{\"object\":\"Kutu\"}")["mass_kg"]!;
            Assert.Contains("<td>" + kutu.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + "</td>", html);   // a part no one gave a mass has the run's
            Assert.Contains("<td>none</td>", html);   // no fixed parts, no joints

            var md = Ok(s, "report.build", "{\"path\":" + Q(Path.Combine(_dir, "r.md")) + "}");
            Assert.True(((JsonArray)md["files"]!).Count >= 2, "the pictures beside it");
            Assert.Contains("](r_files/picture1.png)", File.ReadAllText(Path.Combine(_dir, "r.md")));

            Ok(s, "report.build", "{\"path\":" + Q(Path.Combine(_dir, "r.pdf")) + "}");
            var pdf = File.ReadAllBytes(Path.Combine(_dir, "r.pdf"));
            string text = Encoding.Latin1.GetString(pdf);
            Assert.StartsWith("%PDF-1.4", text);
            Assert.EndsWith("%%EOF\n", text);
            Assert.Contains("/Subtype /Image", text);
            Assert.True(text.Split("/Type /Page ").Length - 1 >= 2, "more than one page");

            Assert.Equal("invalid_param", (string)Request(s, "report.build", "{\"path\":" + Q(Path.Combine(_dir, "x.html")) + ",\"sections\":[\"poetry\"]}")["error"]!["data"]!["reason"]!);
        }
    }
}
