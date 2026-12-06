using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-proje-uretim] A project built through the API (a circuit, a part model, a world) passes project.validate clean;
    /// a world whose joint and cable point at no object, a circuit with a part the library does not know and a file that does
    /// not read are each named, with the document and what is wrong.
    /// </summary>
    public sealed class ProjectValidateTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rw-validate-" + Guid.NewGuid().ToString("N"));

        public ProjectValidateTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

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

        private static string Q(string path) => JsonValue.Create(path)!.ToJsonString();

        [Fact]
        public void AnApiBuiltProjectIsCleanAndBrokenOnesAreNamed()
        {
            using var s = new ApiSession();
            string good = Path.Combine(_dir, "good");
            Directory.CreateDirectory(good);
            Ok(s, "circuit.new", "{\"title\":\"LED\"}");
            Ok(s, "circuit.edit", "{\"ops\":[{\"op\":\"add_part\",\"part\":\"bat-9v\"},{\"op\":\"add_part\",\"part\":\"resistor\",\"params\":{\"resistance\":\"470\"}},"
                + "{\"op\":\"add_part\",\"part\":\"led5-red\"},{\"op\":\"connect\",\"a\":\"BT1.+\",\"b\":\"R1.A\"},{\"op\":\"connect\",\"a\":\"R1.B\",\"b\":\"D1.A\"},"
                + "{\"op\":\"net\",\"pins\":[\"D1.K\",\"BT1.-\"],\"name\":\"GND\"}]}");
            Ok(s, "circuit.save", "{\"path\":" + Q(Path.Combine(good, "led.rwproj")) + "}");
            Ok(s, "model.new", "{\"title\":\"Blok\"}");
            Ok(s, "model.save", "{\"path\":" + Q(Path.Combine(good, "blok.rwmodel")) + "}");
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.1,0.1,0.1],\"position\":[0,0,0.05],\"name\":\"Kutu\"}]}");
            Ok(s, "sensor.add", "{\"name\":\"imu\",\"type\":\"imu\",\"object\":\"Kutu\"}");
            Ok(s, "world.save", "{\"path\":" + Q(Path.Combine(good, "dunya.rwworld")) + "}");
            var clean = Ok(s, "project.validate", "{\"path\":" + Q(good) + "}");
            _out.WriteLine(clean.ToJsonString());
            Assert.True((bool)clean["clean"]!, clean.ToJsonString());
            Assert.True((int)clean["documents"]! >= 2);

            // a world whose joint and cable point at an object that is gone
            string bad = Path.Combine(_dir, "bad");
            Directory.CreateDirectory(bad);
            var world = WorldDocument.Load(Path.Combine(good, "dunya.rwworld"));
            var box = world.Objects.First(o => o.Name == "Kutu");
            world.Joints.Add(new WorldJoint { Id = "J9", ObjectA = box.Id, ObjectB = "O404", Kind = WorldJointKind.Hinge });
            world.Cables.Add(new WorldCable { Id = "C9", A = new CableEnd { ObjectId = "O405", Pin = "1" }, B = new CableEnd { ObjectId = box.Id, Pin = "2" } });
            world.Save(Path.Combine(bad, "kopuk.rwworld"));
            // a circuit with a part no library knows
            var project = ProjectPackage.Load(Path.Combine(good, "led.rwproj"));
            project.Schematic.Parts.First(p => p.RefDes == "R1").PartId = "no-such-part";
            project.Save(Path.Combine(bad, "bilinmeyen.rwproj"));
            File.WriteAllText(Path.Combine(bad, "bozuk.rwworld"), "not a world");

            var found = Ok(s, "project.validate", "{\"path\":" + Q(bad) + "}");
            _out.WriteLine(found.ToJsonString());
            Assert.False((bool)found["clean"]!);
            var issues = ((JsonArray)found["issues"]!).Select(i => ((string)i!["code"]!, Path.GetFileName((string)i["document"]!), (string)i["subject"]!)).ToList();
            Assert.Contains(("broken_link", "kopuk.rwworld", "J9"), issues);
            Assert.Contains(issues, i => i.Item1 == "broken_link" && i.Item2 == "kopuk.rwworld" && i.Item3 == "C9");
            Assert.Contains(("unknown_part", "bilinmeyen.rwproj", "R1"), issues);
            Assert.Contains(issues, i => i.Item1 == "unreadable" && i.Item2 == "bozuk.rwworld");
            Assert.Equal("unknown_path", (string)Request(s, "project.validate", "{\"path\":" + Q(Path.Combine(_dir, "nowhere")) + "}")["error"]!["data"]!["reason"]!);
        }
    }
}
