using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-join] world.edit joins two objects as the app does (screwed, glued, soldered) and takes them apart again: a
    /// script could not fix a Peltier module between two blocks, so its faces could not be tried from outside the app.
    /// Glued with epoxy, a TEC1-12706 on 12 V between two 43 g aluminium blocks cools the one and heats the other.
    /// </summary>
    public class ApiJoinTests
    {
        private static JsonObject Request(ApiSession s, string method, string paramsJson = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();

        [Fact]
        public void APeltierGluedBetweenTwoBlocksCoolsOneAndHeatsTheOther()
        {
            using var s = new ApiSession();
            Assert.Null(Request(s, "world.load", "{\"example\":\"empty\",\"firmware\":false,\"environment\":{\"ambient_c\":25}}")["error"]);
            var r = Request(s, "world.edit", "{\"ops\":["
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.04,0.04,0.01],\"material\":\"aluminium\",\"name\":\"Alt\",\"position\":[0,0,0.05],\"fixed\":true},"
                + "{\"op\":\"add_part\",\"part\":\"tec1-12706\",\"name\":\"TEC\",\"position\":[0,0,0.06],\"fixed\":true},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.04,0.04,0.01],\"material\":\"aluminium\",\"name\":\"Ust\",\"position\":[0,0,0.0639],\"fixed\":true},"
                + "{\"op\":\"add_part\",\"part\":\"psu-12v\",\"name\":\"P\",\"position\":[0.2,0,0]},"
                + "{\"op\":\"join\",\"a\":\"TEC\",\"b\":\"Alt\",\"fastening\":\"epoksi\"},{\"op\":\"join\",\"a\":\"TEC\",\"b\":\"Ust\",\"fastening\":\"epoksi\"},"
                + "{\"op\":\"connect\",\"a\":\"P:+\",\"b\":\"TEC:+\",\"awg\":18},{\"op\":\"connect\",\"a\":\"P:-\",\"b\":\"TEC:-\",\"awg\":18}]}");
            Assert.Null(r["error"]);
            var ids = (JsonArray)r["result"]!["ids"]!;
            Assert.Equal("J1", (string)ids[4]!);
            Assert.Null(Request(s, "sim.step", "{\"dt\":0.05,\"steps\":600}")["error"]);
            var th = (JsonArray)Request(s, "thermal.list")["result"]!;
            double T(string id) => (double)th.First(o => (string)o!["id"]! == id)!["temperature_c"]!;
            Assert.True(T((string)ids[0]!) < 22, "the cold side's block: " + T((string)ids[0]!));
            Assert.True(T((string)ids[2]!) > 50, "the hot side's block: " + T((string)ids[2]!));
        }

        [Fact]
        public void AnUnknownFasteningOrJointIsRefusedAndAJointComesApart()
        {
            using var s = new ApiSession();
            Assert.Null(Request(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}")["error"]);
            Assert.Null(Request(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"name\":\"A\"},{\"op\":\"add_body\",\"shape\":\"box\",\"name\":\"B\",\"position\":[0.1,0,0]}]}")["error"]);
            string Fail(string op) => (string)Request(s, "world.edit", "{\"ops\":[" + op + "]}")["error"]!["message"]!;
            Assert.Contains("did you mean 'epoksi'?", Fail("{\"op\":\"join\",\"a\":\"A\",\"b\":\"B\",\"fastening\":\"epoxi\"}"));
            Assert.Contains("itself", Fail("{\"op\":\"join\",\"a\":\"A\",\"b\":\"A\"}"));
            Assert.Contains("did you mean 'fastening'?", Fail("{\"op\":\"join\",\"a\":\"A\",\"b\":\"B\",\"fastenning\":\"epoksi\"}"));
            var joined = Request(s, "world.edit", "{\"ops\":[{\"op\":\"join\",\"a\":\"A\",\"b\":\"B\",\"name\":\"glue\"}]}");
            Assert.Null(joined["error"]);
            Assert.Null(Request(s, "world.edit", "{\"ops\":[{\"op\":\"unjoin\",\"joint\":\"glue\"}]}")["error"]);
            Assert.Contains("not found", Fail("{\"op\":\"unjoin\",\"joint\":\"glue\"}"));
        }
    }
}
