using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [belge-goruntu-kalan] doc.render's charts: a material's stress–strain curve as the physics takes it (its yield and
    /// ultimate on the curve), and the last analysis's channels as a scope shows them, as SVG and PNG.
    /// </summary>
    public sealed class DocRenderChartsTests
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

        [Fact]
        public void AMaterialsCurveAndAScopeAreDrawn()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var steel = Ok(s, "doc.render", "{\"kind\":\"material_curve\",\"material\":\"steel\"}");
            string svg = Encoding.UTF8.GetString(Convert.FromBase64String((string)steel["data"]!));
            Assert.StartsWith("<svg", svg.TrimStart());
            Assert.Contains("MPa", svg);
            Assert.Contains(" %", svg);
            Assert.True((double)steel["yield_mpa"]! > 100 && (double)steel["ultimate_mpa"]! >= (double)steel["yield_mpa"]!);
            var png = Ok(s, "doc.render", "{\"kind\":\"material_curve\",\"material\":\"PLA\",\"format\":\"png\",\"width\":480,\"height\":240}");
            var bytes = Convert.FromBase64String((string)png["data"]!);
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, bytes.Take(4).ToArray());
            Assert.Equal("unknown_material", (string)Request(s, "doc.render", "{\"kind\":\"material_curve\",\"material\":\"unobtainium\"}")["error"]!["data"]!["reason"]!);
            Assert.NotNull(Request(s, "doc.render", "{\"kind\":\"scope\"}")["error"]);   // no analysis yet

            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"position\":[0,0,0.5],\"name\":\"Kutu\"}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.3,\"accuracy\":\"fast\"}");
            var names = ((JsonArray)Ok(s, "analysis.channels")).Select(c => (string)c!["name"]!).ToList();
            var scope = Ok(s, "doc.render", "{\"kind\":\"scope\",\"channels\":[\"" + names[0] + "\",\"" + names[1] + "\"]}");
            Assert.Equal(2, ((JsonArray)scope["channels"]!).Count);
            Assert.True((int)scope["samples"]! > 10);
            Assert.Contains("polyline", Encoding.UTF8.GetString(Convert.FromBase64String((string)scope["data"]!)));
            Assert.Equal("unsupported", (string)Request(s, "doc.render", "{\"kind\":\"scope\",\"format\":\"pdf\"}")["error"]!["data"]!["reason"]!);
        }
    }
}
