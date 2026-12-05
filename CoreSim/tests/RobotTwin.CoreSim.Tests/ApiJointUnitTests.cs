using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [eklem-birim] An outside tester's 0.12 report: a slider's travel was reported in degrees and its drive in N·m. A slider
    /// now reads in mm, m/s and N, a hinge in °, rad/s and N·m.
    /// </summary>
    public class ApiJointUnitTests
    {
        private readonly ITestOutputHelper _out;

        public ApiJointUnitTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, JsonObject? args = null)
        {
            string line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args ?? new JsonObject() }.ToJsonString();
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void ASliderReadsInMillimetresAndNewtonsAHingeInDegrees()
        {
            // a carriage falling 20 mm down a vertical slider onto its stop, and a pendulum on a hinge
            var w = new WorldDocument { Title = "Joints" };
            var post = w.AddBody("box", 0.04, 0.04, 0.3, new WorldPose { Z = 0.15 }, "ALÜMİNYUM");
            post.IsStatic = true;
            var carriage = w.AddBody("box", 0.05, 0.05, 0.02, new WorldPose { X = 0.05, Z = 0.2 }, "ALÜMİNYUM");
            carriage.Name = "Taşıyıcı";
            w.Joints.Add(new WorldJoint { Id = "kizak", Kind = WorldJointKind.Slider, ObjectA = carriage.Id, ObjectB = post.Id, AnchorX = 0.05, AnchorZ = 0.2, AxisZ = 1, Lower = -0.02, Upper = 0.02 });
            var arm = w.AddBody("box", 0.02, 0.01, 0.1, new WorldPose { X = 0.4, Z = 0.25 }, "ALÜMİNYUM");
            var pivot = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = 0.4, Z = 0.31 }, "ALÜMİNYUM");
            pivot.IsStatic = true;
            w.Joints.Add(new WorldJoint { Id = "mentese", Kind = WorldJointKind.Hinge, ObjectA = arm.Id, ObjectB = pivot.Id, AnchorX = 0.4, AnchorZ = 0.3, AxisY = 1, AxisZ = 0 });
            arm.Pose.Pitch = 30;

            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_json"] = w.ToJson() });
            Ok(s, "analysis.run", new JsonObject { ["seconds"] = 0.5, ["accuracy"] = "fast", ["rate"] = 200 });
            var rows = ((JsonArray)Ok(s, "analysis.report", new JsonObject { ["kinds"] = new JsonArray("joints") })["joints"]!).Select(x => x!.AsObject()).ToList();
            foreach (var r in rows) _out.WriteLine(r.ToJsonString());
            var slider = rows.Single(r => (string)r["joint"]! == "kizak");
            Assert.Equal("linear", (string)slider["kind"]!);
            Assert.Null(slider["min_angle_deg"]);
            Assert.InRange((double)slider["min_mm"]!, -21, 1);   // its travel within its 20 mm stops, in mm
            Assert.Equal("m/s", (string)slider["speed_unit"]!);
            Assert.Equal("N", (string)slider["drive_unit"]!);
            Assert.Null(slider["peak_drive_nm"]);
            var hinge = rows.Single(r => (string)r["joint"]! == "mentese");
            Assert.Equal("rotary", (string)hinge["kind"]!);
            Assert.Null(hinge["min_mm"]);
            Assert.Equal("rad/s", (string)hinge["speed_unit"]!);
            Assert.Equal("N·m", (string)hinge["drive_unit"]!);
        }
    }
}
