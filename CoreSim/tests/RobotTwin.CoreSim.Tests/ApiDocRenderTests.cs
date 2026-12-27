using System;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[belge-goruntu] The engineering documents as pictures without the app.</summary>
    public class ApiDocRenderTests
    {
        private readonly ITestOutputHelper _out;

        public ApiDocRenderTests(ITestOutputHelper output) => _out = output;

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

        private static ApiSession Led()
        {
            var s = new ApiSession();
            Ok(s, "circuit.new", "{\"title\":\"LED karti\"}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"1k\"}},"
                + "{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\",\"net\":\"VBAT\"},"
                + "{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\",\"net\":\"LED\"},{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}");
            return s;
        }

        private static string Text(JsonNode r) => Encoding.UTF8.GetString(Convert.FromBase64String((string)r["data"]!));

        [Fact]
        public void TheSchematicIsAnSvgWithEveryPart()
        {
            using var s = Led();
            var r = Ok(s, "doc.render", "{\"kind\":\"schematic\",\"net\":\"LED\",\"part\":\"R1\"}");
            string svg = Text(r);
            foreach (var refDes in new[] { "BT1", "R1", "D1" }) Assert.Contains("data-ref=\"" + refDes + "\"", svg);
            Assert.Contains(">1kΩ<", svg);
            Assert.Contains("class=\"pintip hot\" data-net=\"LED\"", svg);   // the LED net highlighted on R1.B and D1.A
            Assert.DoesNotContain("class=\"pintip hot\" data-net=\"GND\"", svg);
            Assert.Contains("class=\"part marked\" data-ref=\"R1\"", svg);
            Assert.Single((JsonArray)r["pages"]!);
            Assert.Equal("unknown_part", (string)Send(s, "doc.render", "{\"kind\":\"schematic\",\"part\":\"R9\"}")["error"]!["data"]!["reason"]!);
            Assert.Equal("unsupported", (string)Send(s, "doc.render", "{\"kind\":\"schematic\",\"format\":\"png\"}")["error"]!["data"]!["reason"]!);
        }

        [Fact]
        public void TheBoardsLayersAreDrawnTheSameEveryTime()
        {
            using var s = Led();
            Assert.Equal("no_board", (string)Send(s, "doc.render", "{\"kind\":\"pcb\"}")["error"]!["data"]!["reason"]!);
            Ok(s, "pcb.layout");
            var a = Ok(s, "doc.render", "{\"kind\":\"pcb\",\"layers\":[\"F.Cu\",\"Edge.Cuts\"]}");
            var b = Ok(s, "doc.render", "{\"kind\":\"pcb\",\"layers\":[\"F.Cu\",\"Edge.Cuts\"]}");
            Assert.Equal((string)a["digest"]!, (string)b["digest"]!);
            Assert.StartsWith("<", Text(a).TrimStart());
            var pdf = Ok(s, "doc.render", "{\"kind\":\"pcb\",\"format\":\"pdf\",\"side\":\"bottom\"}");
            Assert.StartsWith("%PDF", Encoding.ASCII.GetString(Convert.FromBase64String((string)pdf["data"]!), 0, 4));
            var e = Send(s, "doc.render", "{\"kind\":\"pcb\",\"layers\":[\"F.Cuu\"]}")["error"]!["data"]!;
            Assert.Equal("unknown_layer", (string)e["reason"]!);
            Assert.Equal("F.Cu", (string)e["suggestions"]![0]!);
        }

        [Fact]
        public void AModelIsAPngInAStandardView()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"world\":true}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"name\":\"Kutu\",\"position\":[0,0,0]}]}");
            var r = Ok(s, "doc.render", "{\"kind\":\"model\",\"object\":\"Kutu\",\"view\":\"front\",\"width\":64,\"height\":48}");
            var png = Convert.FromBase64String((string)r["data"]!);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png.Take(4).ToArray());
            Assert.Equal(64, (int)r["width"]!);

            var tiny = PngImage.Encode(new byte[] { 255, 0, 0, 0, 255, 0 }, 2, 1);
            _out.WriteLine(BitConverter.ToString(tiny));
            Assert.Equal(new byte[] { 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 }, tiny.Skip(tiny.Length - 8).ToArray());   // IEND and its fixed CRC
        }
    }
}
