using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-atomik] Every method that changes the run checks all it was given before it changes anything: a refused call
    /// leaves the world, the run and the settings as they were (world_modified: false), and a design edit can be undone.
    /// </summary>
    public class ApiAtomicityTests
    {
        private readonly ITestOutputHelper _out;

        public ApiAtomicityTests(ITestOutputHelper output) => _out = output;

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

        /// <summary>What a refused call must leave as it was: the design, the run's time and every body's motion, the actuators, the sensors.</summary>
        private static string Fingerprint(ApiSession s) =>
            Ok(s, "world.describe").ToJsonString() + Ok(s, "sim.status")["time"]!.ToJsonString() + Ok(s, "object.list").ToJsonString()
            + Ok(s, "actuator.list").ToJsonString() + Ok(s, "sensor.list").ToJsonString();

        /// <summary>Each a call that starts right and goes wrong further in.</summary>
        private static readonly (string Method, string Args)[] Refused =
        {
            ("world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1]},{\"op\":\"add_body\",\"shape\":\"cube\"}]}"),
            ("world.reset", "{\"seed\":3,\"randomize\":{\"mass\":5}}"),
            ("sim.step", "{\"duration\":0.05,\"actions\":[{\"type\":\"actuator\",\"name\":\"no-such\",\"value\":1}]}"),
            ("object.set_pose", "{\"id\":\"Sarkaç kolu (alüminyum lama)\",\"position\":[0,0,\"x\"]}"),
            ("actuator.set", "{\"name\":\"no-such\",\"mode\":\"angle\",\"value\":10}"),
            ("sensor.add", "{\"type\":\"distance\",\"name\":\"s1\",\"mount\":\"no-such\"}"),
            ("sensor.add", "{\"type\":\"no-such-type\",\"name\":\"s2\"}"),
            ("energy.balance", "{\"mute\":[\"contact\",\"no-such-site\"]}"),
            ("sim.accuracy", "{\"reset\":\"yes\"}"),
        };

        [Fact]
        public void ARefusedCallChangesNothing()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            Ok(s, "sim.step", "{\"duration\":0.1}");
            var failures = new List<string>();
            foreach (var (method, args) in Refused)
            {
                string before = Fingerprint(s);
                var r = Send(s, method, args);
                if (r["error"] == null)
                {
                    failures.Add(method + " " + args + ": not refused");
                    continue;
                }

                if ((bool?)r["error"]!["data"]!["world_modified"] != false) failures.Add(method + ": world_modified not false");
                if (Fingerprint(s) != before) failures.Add(method + " " + args + ": changed the world although refused");
            }

            foreach (var f in failures) _out.WriteLine(f);
            Assert.Empty(failures);
        }

        [Fact]
        public void AnEditIsUndoneAndRedone()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            string start = Ok(s, "world.describe").ToJsonString();
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"name\":\"Ek\",\"position\":[0.5,0,0.2]}]}");
            string edited = Ok(s, "world.describe").ToJsonString();
            Assert.NotEqual(start, edited);

            var undone = Ok(s, "world.undo");
            Assert.Equal("world.edit", (string)undone["undone"]!);
            Assert.Equal(start, Ok(s, "world.describe").ToJsonString());
            Ok(s, "world.redo");
            Assert.Equal(edited, Ok(s, "world.describe").ToJsonString());
            Ok(s, "world.undo");
            Assert.Equal("nothing_to_undo", (string)Send(s, "world.undo", "{}")["error"]!["data"]!["reason"]!);
        }

        [Fact]
        public void APartModelsAndACircuitsEditsAreUndoneToo()
        {
            using var s = new ApiSession();
            Ok(s, "model.new");
            int Objects() => ((JsonArray)Ok(s, "model.get")["objects"]!).Count;
            int start = Objects();
            Ok(s, "model.edit", "{\"ops\":[{\"op\":\"add_shape\",\"kind\":\"box\"}]}");
            Assert.Equal(start + 1, Objects());
            Assert.Equal("model.edit", (string)Ok(s, "edit.undo")["undone"]!);
            Assert.Equal(start, Objects());

            Ok(s, "circuit.new");
            int Parts() => ((JsonArray)Ok(s, "circuit.netlist")["parts"]!).Count;
            int parts = Parts();
            var dry = Ok(s, "circuit.edit", "{\"dry_run\":true,\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R9\"}]}");
            Assert.True((bool)dry["dry_run"]!);
            Assert.Equal(parts, Parts());   // checked, not applied
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"resistor\",\"ref\":\"R9\"}]}");
            Assert.Equal(parts + 1, Parts());
            Assert.Equal("circuit.edit", (string)Ok(s, "edit.undo")["undone"]!);
            Assert.Equal(parts, Parts());
        }

        [Fact]
        public void ADryRunSaysWhatWouldChangeAndChangesNothing()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"sarkac\",\"world\":true}");
            string start = Ok(s, "world.describe").ToJsonString();
            var r = Ok(s, "world.edit", "{\"dry_run\":true,\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"name\":\"Ek\"},{\"op\":\"set\",\"id\":\"Taban\",\"mass_g\":900}]}");
            Assert.Equal(start, Ok(s, "world.describe").ToJsonString());
            var would = r["would"]!;
            Assert.Single((JsonArray)would["added"]!);
            Assert.Contains("Taban", ((JsonArray)would["changed"]!).Select(x => (string)x!["name"]!));
            Assert.Empty((JsonArray)would["removed"]!);
        }
    }
}
