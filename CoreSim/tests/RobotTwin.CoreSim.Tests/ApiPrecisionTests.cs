using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dr-hassasiyet] The API's numbers keep full double precision: a small SI value (a 0.04 µL/s flow is 4e-11 m³/s) was
    /// rounded to 9 decimals and read 0.
    /// </summary>
    public class ApiPrecisionTests
    {
        [Theory]
        [InlineData(4e-11)]
        [InlineData(-2.5e-14)]
        [InlineData(0.30000000000000004)]
        [InlineData(123456.78901234567)]
        [InlineData(1e300)]
        public void ANumberReadsBackAsTheSameDouble(double v)
        {
            string text = J.N(v)!.ToJsonString();
            Assert.Equal(v, JsonNode.Parse(text)!.GetValue<double>());
            Assert.Null(J.N(double.NaN));
            Assert.Null(J.N(double.PositiveInfinity));
        }

        [Fact]
        public void ABodysSizeKeepsAllItsDigitsThroughTheApi()
        {
            using var s = new ApiSession();
            JsonObject Call(string method, string json) =>
                JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!.AsObject();

            Assert.Null(Call("world.load", "{\"example\":\"empty\"}")["error"]);
            var made = Call("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.001234567891,0.02000000000001,0.03],\"name\":\"Toz\"}]}");
            Assert.Null(made["error"]);
            var body = ((JsonArray)made["result"]!["world"]!["objects"]!).First(o => (string?)o!["name"] == "Toz")!;
            var size = (JsonArray)body["size"]!;
            Assert.Equal(0.001234567891, (double)size[0]!);    // 9 decimals made it 0.001234568
            Assert.Equal(0.02000000000001, (double)size[1]!);
            Assert.Equal(0.03, (double)size[2]!);
        }
    }
}
