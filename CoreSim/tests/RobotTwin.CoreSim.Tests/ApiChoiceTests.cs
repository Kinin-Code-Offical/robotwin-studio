using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-secenek] A word a call does not know is refused where it is read. A driver's channel sent {mode: "voltage", value: 6} was
    /// held at full duty, drive.differential {mode: "duty"} drove by speed, and an event's misspelled code was answered with an
    /// empty list, as if nothing had happened in the run.
    /// </summary>
    public class ApiChoiceTests
    {
        private static JsonObject Send(ApiSession s, string method, string args = "{}") =>
            JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}")!)!.AsObject();

        private static JsonNode Ok(ApiSession s, string method, string args = "{}")
        {
            var r = Send(s, method, args);
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static JsonObject Refused(ApiSession s, string method, string args, string says)
        {
            var e = Send(s, method, args)["error"];
            Assert.True(e != null, method + " took " + args);
            Assert.Contains(says, (string)e!["message"]!);
            return e["data"]!.AsObject();
        }

        private static ApiSession Load(string example, bool world = true)
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"" + example + "\",\"world\":" + (world ? "true" : "false") + ",\"firmware\":false}");
            return s;
        }

        /// <summary>What a driver's channel is listed with (duty, release) is what it takes: 6 V was held at a duty of 1.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ADriversChannelTakesADutyOnly(bool world)
        {
            using var s = Load("line-follower", world);
            string Name() => (string)Ok(s, "actuator.list").AsArray().First(a => (string)a!["type"]! == "driver")!["name"]!;
            JsonNode Now() => Ok(s, "actuator.list").AsArray().First(a => (string)a!["type"]! == "driver")!;
            string id = Name();
            foreach (string mode in new[] { "voltage", "speed", "dutty" })
                Assert.Equal("mode", (string)Refused(s, "actuator.set", "{\"name\":\"" + id + "\",\"mode\":\"" + mode + "\",\"value\":6}", "duty | release")["param"]!);
            Refused(s, "sim.step", "{\"dt\":0.01,\"actions\":[{\"actuator\":\"" + id + "\",\"mode\":\"voltage\",\"value\":6}]}", "duty | release");
            Assert.False((bool)Now()["commanded"]!);
            Assert.Equal(0.4, (double)Ok(s, "actuator.set", "{\"name\":\"" + id + "\",\"mode\":\"duty\",\"value\":0.4}")["duty"]!, 6);
            Assert.Equal(0.3, (double)Ok(s, "actuator.set", "{\"name\":\"" + id + "\",\"duty\":0.3}")["duty"]!, 6);   // its own mode when none is given
            Assert.True((bool)Now()["commanded"]!);
            Assert.Equal(0.3, (double)Now()["duty"]!, 6);   // and it is listed with what it is held at
            Ok(s, "actuator.set", "{\"name\":\"" + id + "\",\"mode\":\"release\"}");
            Assert.False((bool)Now()["commanded"]!);
        }

        /// <summary>[eyleyici-duty] A world's motor takes its duty by the name the call's own help gives it, as a driver and a vehicle do; it asked for a 'value'.</summary>
        [Fact]
        public void AMotorTakesItsDutyByName()
        {
            using var s = Load("line-follower");
            string id = (string)Ok(s, "actuator.list").AsArray().First(a => (string)a!["type"]! == "motor")!["name"]!;
            double Volts(string args) => (double)Ok(s, "actuator.set", "{\"name\":\"" + id + "\",\"mode\":\"duty\"," + args + "}")["value"]!;
            Assert.Equal(3.7, Volts("\"duty\":0.5,\"supply\":7.4"), 9);
            Assert.Equal(-3.7, Volts("\"value\":-0.5,\"supply\":7.4"), 9);
            Assert.Equal(7.4, Volts("\"duty\":3,\"supply\":7.4"), 9);   // no more than all of it
            Assert.Equal("duty", (string)Refused(s, "actuator.set", "{\"name\":\"" + id + "\",\"mode\":\"duty\"}", "required")["param"]!);
            Ok(s, "sim.step", "{\"dt\":0.05,\"actions\":[{\"actuator\":\"" + id + "\",\"mode\":\"duty\",\"duty\":0.5}]}");
            Assert.True((bool)Ok(s, "actuator.list").AsArray().First(a => (string)a!["name"]! == id)!["commanded"]!);
        }

        [Fact]
        public void TheDriveTakesItsWordsAndItsWheels()
        {
            using var s = Load("line-follower");
            foreach (string mode in new[] { "duty", "volts" }) Refused(s, "drive.differential", "{\"v\":0.2,\"mode\":\"" + mode + "\"}", "speed | voltage");
            Refused(s, "sim.step", "{\"dt\":0.01,\"actions\":[{\"drive\":{\"v\":0.2,\"mode\":\"duty\"}}]}", "speed | voltage");
            // a part that turns no wheel was left out, and the car driven on the others alone
            Assert.Equal("right", (string)Refused(s, "drive.differential", "{\"v\":0.2,\"left\":[\"O2\"],\"right\":[\"O9\"]}", "turns no wheel")["param"]!);
            Refused(s, "drive.differential", "{\"v\":0.2,\"left\":[\"O2\",\"O3\"],\"right\":[\"O3\"]}", "both sides");
            Assert.DoesNotContain(Ok(s, "actuator.list").AsArray(), a => (bool)a!["commanded"]!);
            var driven = Ok(s, "drive.differential", "{\"v\":0.2,\"mode\":\"voltage\",\"left\":[\"O2\"],\"right\":[\"O3\"]}");
            Assert.Equal(2, driven["wheels"]!.AsArray().Count);
            // the body they carry, by its name as by its id
            string carrier = (string)driven["base"]!, called = (string)Ok(s, "world.describe")["objects"]!.AsArray().First(o => (string)o!["id"]! == carrier)!["name"]!;
            Assert.Equal(carrier, (string)Ok(s, "drive.differential", new JsonObject { ["v"] = 0.2, ["base"] = called }.ToJsonString())["base"]!);

            using var vehicle = Load("line-follower", world: false);
            Refused(vehicle, "drive.differential", "{\"v\":0.2,\"mode\":\"duty\"}", "speed | voltage");
            Ok(vehicle, "drive.differential", "{\"v\":0.2,\"mode\":\"speed\"}");
        }

        /// <summary>A recording asked for an event's code or kind: one nothing ever has is refused, one this run had none of is an empty list.</summary>
        [Fact]
        public void ARecordingsEventsAndChannelsAreAskedByNamesThereAre()
        {
            using var s = Load("empty");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"material\":\"steel\",\"position\":[0,0,1]}]}");
            Ok(s, "analysis.run", "{\"seconds\":0.7,\"accuracy\":\"fast\",\"rate\":200}");
            int all = Ok(s, "analysis.events").AsArray().Count, hits = Ok(s, "analysis.events", "{\"kind\":\"impact\"}").AsArray().Count;
            Assert.True(all >= hits && hits > 0, all + " events, " + hits + " impacts");
            Assert.Equal(hits, Ok(s, "analysis.events", "{\"kind\":\"Impact\"}").AsArray().Count);
            Assert.NotEmpty(Ok(s, "analysis.events", "{\"code\":\"impact\"}").AsArray());
            Assert.Empty(Ok(s, "analysis.events", "{\"code\":\"record_thinned\"}").AsArray());
            Assert.Equal("impact", (string)Refused(s, "analysis.events", "{\"kind\":\"inpact\"}", "not known")["suggestions"]![0]!);
            Assert.Equal("impact", (string)Refused(s, "analysis.events", "{\"code\":\"impct\"}", "not known")["suggestions"]![0]!);

            string body = (string)Ok(s, "analysis.channels").AsArray().Select(c => c!["name"]!).First(n => ((string)n!).StartsWith("body/", StringComparison.Ordinal))!;
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rw-secenek-" + Guid.NewGuid().ToString("N") + ".csv");
            string Ask(params string[] names) => new JsonObject { ["path"] = path, ["channels"] = new JsonArray(names.Select(n => (JsonNode)n).ToArray()) }.ToJsonString();
            try
            {
                // one of the two was written, and the other not missed
                Refused(s, "analysis.data", Ask(body, "body/nothing"), "'body/nothing' not found");
                Assert.False(System.IO.File.Exists(path));
                Ok(s, "analysis.data", Ask(body, "body/"));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Fact]
        public void TwoRunsAreComparedInAPaletteThereIs()
        {
            using var s = Load("empty");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.05,0.05],\"name\":\"Kutu\",\"position\":[0,0,0.5]}]}");
            string id = (string)Ok(s, "experiment.run", "{\"spec\":{\"name\":\"drop\",\"duration\":0.1,\"repeats\":1,\"firmware\":false,\"metrics\":[{\"name\":\"z\",\"source\":\"Kutu.z\",\"reduce\":\"final\"}]}}")["provenance"]!["run_id"]!;
            string Of(string more) => "{\"a\":\"" + id + "\",\"b\":\"" + id + "\",\"width\":32,\"height\":24," + more + "}";
            Assert.Equal("viridis", (string)Refused(s, "experiment.diff", Of("\"at\":{\"time\":0.05},\"palette\":\"virdis\""), "not known")["suggestions"]![0]!);
            Refused(s, "experiment.diff", Of("\"at\":{\"event\":\"impct\"}"), "did you mean 'impact'");
            Refused(s, "experiment.diff", Of("\"at\":{\"time\":0.05,\"by\":\"lap\"}"), "turn | scan");
            Assert.Equal("viridis", (string)Ok(s, "experiment.diff", Of("\"at\":{\"time\":0.05},\"palette\":\"viridis\""))["picture"]!["scale"]!["palette"]!);
        }
    }
}
