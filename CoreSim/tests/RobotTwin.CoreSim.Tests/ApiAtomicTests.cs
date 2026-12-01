using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-atomic] H4, H6, H8, H9 and H17 of the 0.8.0 review, as they were found: a request that answers with an error
    /// has changed nothing, numbers are numbers, a world is read strictly, and every error carries a stable reason.
    /// </summary>
    public class ApiAtomicTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-api-atomic-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        public ApiAtomicTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
            }
        }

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

        private static JsonObject Fails(ApiSession s, string method, string paramsJson, int code, string reason)
        {
            var r = Request(s, method, paramsJson);
            var e = r["error"]?.AsObject();
            Assert.True(e != null, method + " " + paramsJson + " should fail");
            Assert.Equal(code, (int)e!["code"]!);
            Assert.Equal(reason, (string)e["data"]!["reason"]!);
            return e;
        }

        private static double Time(ApiSession s) => (double)Ok(s, "sim.status")["time"]!;

        private static (double X, double Y) Where(ApiSession s)
        {
            var p = (JsonArray)Ok(s, "object.get_pose", "{\"id\":\"O1\"}")["position"]!;
            return (J.Item(p, 0), J.Item(p, 1));
        }

        [Fact]
        public void AStepThatFailsChangesNeitherTheTimeNorTheActuators()
        {
            // Two sessions of the same world: one is sent requests that fail, the other is not. The car's own code drives
            // it, so "nothing changed" means both are in the same place, to the last digit, afterwards.
            using var s = new ApiSession();
            using var twin = new ApiSession();
            foreach (var x in new[] { s, twin })
            {
                Ok(x, "world.load", "{\"example\":\"car\",\"seed\":4}");
                Ok(x, "sim.step", "{\"dt\":0.01,\"steps\":20}");
            }

            double t0 = Time(s);

            // An unknown observation name: the request's mistake, answered before the time moves.
            var e = Fails(s, "sim.step", "{\"dt\":0.01,\"observe\":[\"pose:INVALID\"]}", ApiException.InvalidParams, "unknown_object");
            Assert.Equal("observe", (string)e["data"]!["param"]!);
            Fails(s, "sim.step", "{\"dt\":0.01,\"observe\":[\"nosuch\"]}", ApiException.InvalidParams, "unknown_observation");
            Assert.Equal(t0, Time(s));

            // A valid drive and a motor told to do what it cannot, in one request: the drive is not applied either.
            e = Fails(s, "sim.step", "{\"dt\":0.01,\"actions\":[{\"drive\":{\"v\":0.3,\"w\":0}},{\"actuator\":\"O2\",\"mode\":\"warp\",\"value\":1}]}",
                ApiException.InvalidParams, "invalid_param");
            Assert.Equal("actions[1].mode", (string)e["data"]!["param"]!);
            Fails(s, "sim.step", "{\"dt\":0.01,\"actions\":[{\"drive\":{\"v\":0.3,\"w\":0}},{\"actuator\":\"NOPE\",\"mode\":\"voltage\",\"value\":1}]}",
                ApiException.NotFound, "unknown_object");

            // A method an action may not call, and one action that is not an object.
            Fails(s, "sim.step", "{\"actions\":[{\"drive\":{\"v\":0.3}},{\"method\":\"world.reset\"}]}", ApiException.InvalidParams, "invalid_param");
            Fails(s, "sim.step", "{\"actions\":[{\"drive\":{\"v\":0.3}},5]}", ApiException.InvalidParams, "invalid_param");
            Assert.Equal(t0, Time(s));

            foreach (var x in new[] { s, twin }) Ok(x, "sim.step", "{\"dt\":0.01,\"steps\":100}");
            Assert.Equal(Where(twin), Where(s));

            // The same drive alone is applied: the two part ways.
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":100,\"actions\":[{\"drive\":{\"v\":0.3,\"w\":0}}]}");
            Ok(twin, "sim.step", "{\"dt\":0.01,\"steps\":100}");
            var (a, b) = (Where(s), Where(twin));
            Assert.True(Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)) > 0.01, "the drive did not change the car's path");
        }

        [Fact]
        public void AResetThatFailsDoesNotReset()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            double t0 = Time(s);
            Fails(s, "world.reset", "{\"observe\":[\"pose:INVALID\"]}", ApiException.InvalidParams, "unknown_object");
            Fails(s, "world.reset", "{\"seed\":1.5}", ApiException.InvalidParams, "invalid_param");
            Assert.Equal(t0, Time(s));
            Assert.Equal(0.0, (double)Ok(s, "world.reset", "{\"seed\":2}")["time"]!);
        }

        [Fact]
        public void ALoadThatFailsKeepsTheOldWorld()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\"}");
            Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":10}");
            double t0 = Time(s);
            Fails(s, "world.load", "{\"example\":\"car\",\"sensors\":[{\"type\":\"imu\",\"object\":\"NOPE\"}]}", ApiException.NotFound, "unknown_object");
            Fails(s, "world.load", "{\"example\":\"car\",\"sensors\":[{\"type\":\"no-such-type\"}]}", ApiException.InvalidParams, "invalid_param");
            Assert.Equal(t0, Time(s));   // the old world, still running
        }

        [Fact]
        public void StepsAreWholeNumbersAndNumbersAreFiniteNumbers()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"car\"}");
            foreach (var steps in new[] { "2.5", "true", "false", "\"3\"", "0.001", "-1" })
                Fails(s, "sim.step", "{\"dt\":0.01,\"steps\":" + steps + "}", ApiException.InvalidParams, "invalid_param");
            Fails(s, "sim.step", "{\"dt\":1e-12}", ApiException.InvalidParams, "invalid_param");
            Fails(s, "sim.step", "{\"dt\":\"0.01\"}", ApiException.InvalidParams, "invalid_param");
            Assert.Equal(0.0, Time(s));
            Assert.Equal(3, (int)Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":3}")["steps"]!);
            Assert.Equal(0, (int)Ok(s, "sim.step", "{\"dt\":0.01,\"steps\":0}")["steps"]!);

            var e = Fails(s, "object.set_pose", "{\"id\":\"O1\",\"position\":[1e308,0,0]}", ApiException.InvalidParams, "invalid_param");
            Assert.Equal("position", (string)e["data"]!["param"]!);
            Fails(s, "object.set_pose", "{\"id\":\"O1\",\"position\":[\"Infinity\",0,0]}", ApiException.InvalidParams, "invalid_param");
            Fails(s, "object.set_pose", "{\"id\":\"O1\",\"position\":[0,0]}", ApiException.InvalidParams, "invalid_param");
            Fails(s, "object.set_pose", "{\"id\":\"O1\",\"orientation\":[0,0,0,0]}", ApiException.InvalidParams, "invalid_param");
            Fails(s, "events.poll", "{\"max\":-1}", ApiException.InvalidParams, "invalid_param");
            Fails(s, "actuator.set", "{\"name\":\"O2\",\"mode\":\"voltage\",\"value\":1e300}", ApiException.InvalidParams, "invalid_param");
            Fails(s, "object.set_pose", "{\"id\":\"O1\",\"keep_velocity\":\"yes\"}", ApiException.InvalidParams, "invalid_param");
        }

        [Fact]
        public void AWorldIsReadStrictly()
        {
            using var s = new ApiSession();
            var e = Fails(s, "world.load", "{\"world_json\":\"{\\\"Objects\\\": 5}\"}", ApiException.InvalidParams, "invalid_world");
            Assert.Contains("Objects", (string)e["message"]!);
            Fails(s, "world.load", "{\"world_json\":\"{\\\"objects\\\": 5}\"}", ApiException.InvalidParams, "invalid_world");

            // A world as the app saves it loads as before.
            Ok(s, "world.load", "{\"example\":\"car\"}");
            string path = Path.Combine(_dir, "car.rwworld");
            Ok(s, "world.save", "{\"path\":" + JsonValue.Create(path).ToJsonString() + "}");
            string json;
            using (var zip = ZipFile.OpenRead(path))
            using (var r = new StreamReader(zip.GetEntry("world.json")!.Open()))
                json = r.ReadToEnd();
            var d = Ok(s, "world.load", new JsonObject { ["world_json"] = json }.ToJsonString());
            Assert.True(((JsonArray)d["objects"]!).Count > 3);
        }

        [Fact]
        public void ErrorsCarryAStableReasonInEnglish()
        {
            using var s = new ApiSession();
            var nothing = Fails(s, "sim.step", "{}", ApiException.NotLoaded, "not_loaded");
            Assert.Contains("world.load", (string)nothing["message"]!);
            Ok(s, "world.load", "{\"example\":\"car\"}");
            var missing = Fails(s, "sensor.read", "{\"name\":\"nosuch\"}", ApiException.NotFound, "unknown_sensor");
            Assert.StartsWith("Sensor 'nosuch' not found", (string)missing["message"]!);   // [api-hint] then what there is
            Fails(s, "object.get_pose", "{\"id\":\"NOPE\"}", ApiException.NotFound, "unknown_object");
            Fails(s, "nope", "{}", ApiException.MethodNotFound, "unknown_method");
            var prm = Fails(s, "sim.status", "5", ApiException.InvalidParams, "invalid_param");
            Assert.Equal("params", (string)prm["data"]!["param"]!);
            Fails(s, "sim.status", "[1]", ApiException.InvalidParams, "invalid_param");

            var empty = JsonNode.Parse(s.Handle("[]")!)!;
            Assert.Equal(ApiException.InvalidRequest, (int)empty["error"]!["code"]!);
            Assert.Equal("invalid_request", (string)empty["error"]!["data"]!["reason"]!);
        }
    }
}
