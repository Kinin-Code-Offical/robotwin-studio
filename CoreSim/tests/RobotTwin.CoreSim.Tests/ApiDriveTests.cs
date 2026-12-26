using System;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[guc-aktarim-api] The World page's gears, pulleys, bearings, shafts and screws through the API: listed, placed, joined by where they stand.</summary>
    public class ApiDriveTests
    {
        private readonly ITestOutputHelper _out;

        public ApiDriveTests(ITestOutputHelper output) => _out = output;

        private static JsonNode Ok(ApiSession s, string method, string json = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + json + "}")!)!;
            Assert.True(r["error"] == null, r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string At(string part, double x, double z, bool frame = false, string? name = null) =>
            "{\"op\":\"add_part\",\"part\":\"" + part + "\",\"position\":[" + x.ToString(CultureInfo.InvariantCulture) + ",0," + z.ToString(CultureInfo.InvariantCulture) + "]"
            + (frame ? ",\"fixed\":true" : string.Empty) + (name != null ? ",\"name\":\"" + name + "\"" : string.Empty) + "}";

        private static string Shaft(double x, string wheel, string name) =>
            string.Join(",", At("shaft-8-100", x, 0.02, name: name), At("bearing-608zz", x, 0.025, true), At("bearing-608zz", x, 0.105, true), At(wheel, x, 0.06, name: name + " wheel"));

        [Fact]
        public void EveryDrivePartIsListedAndCanBePlaced()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var rows = (JsonArray)Ok(s, "parts.list", "{\"category\":\"Power transmission\"}");
            Assert.Equal(DriveParts.All.Select(x => x.Id), rows.Select(x => (string)x!["id"]!));
            var made = Ok(s, "world.edit", "{\"ops\":[" + string.Join(",", rows.Select((x, i) => At((string)x!["id"]!, i * 0.4, 0.5, true))) + "]}");
            Assert.Equal(rows.Count, ((JsonArray)made["ids"]!).Count);
            var objects = (JsonArray)made["world"]!["objects"]!;
            Assert.All(objects, o => Assert.DoesNotContain((string)o!["name"]!, c => "çğışöüÇĞİŞÖÜ".Contains(c)));
            Assert.Contains(objects, o => (string)o!["name"]! == "Gear z20");
            Assert.Empty((JsonArray)made["mechanism"]!["joined"]!);
        }

        /// <summary>A z20 on a turning shaft drives a z40: half the speed, the other way. A third pair's gears stand 5 mm apart and nothing turns there.</summary>
        [Fact]
        public void GearsPlacedWhereTheyMeshTurnEachOther()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var made = Ok(s, "world.edit", "{\"ops\":[" + Shaft(0, "gear-m1-z20-b8", "In") + "," + Shaft(0.03, "gear-m1-z40-b8", "Out") + "," + Shaft(-0.035, "gear-m1-z40-b8", "Apart") + "]}");
            _out.WriteLine(made["mechanism"]!.ToJsonString());
            Assert.Empty((JsonArray)made["mechanism"]!["problems"]!);
            Assert.Contains(((JsonArray)made["mechanism"]!["joined"]!).Select(x => (string)x!), x => x == "In wheel and Out wheel mesh: 20:40, 30 mm between their axes.");
            var runner = (WorldRunner)s.Runner!;
            string Id(string name) => runner.World.Objects.Single(o => o.Name == name).Id;
            string hinge = runner.World.Joints.First(j => j.ObjectA == Id("In") && j.Kind == WorldJointKind.Hinge).Id;
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"joint\",\"joint\":\"" + hinge + "\",\"motor\":{\"mode\":\"speed\",\"target\":60,\"max_force\":5}}]}");
            runner = (WorldRunner)s.Runner!;
            Assert.Single(runner.World.Couplings!);
            Ok(s, "sim.step", "{\"duration\":0.5}");
            double Speed(string name) => runner.Physics!.Scene.FindBody(Id(name))!.AngularVelocity.Z;
            _out.WriteLine($"in {Speed("In"):F3}, out {Speed("Out"):F3}, apart {Speed("Apart"):F5} rad/s");
            Assert.True(Math.Abs(Speed("In")) > 1);
            Assert.InRange(Speed("Out") / Speed("In"), -0.5005, -0.4995);
            Assert.InRange(Speed("Apart"), -1e-6, 1e-6);
        }

        /// <summary>What <c>assemble</c> joined can be named by the edits after it: the driving shaft's hinge gets its motor in the list that placed it.</summary>
        [Fact]
        public void TheJointsOfAnAssembledMachineCanBeUsedInTheSameEdit()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var made = Ok(s, "world.edit", "{\"ops\":[" + Shaft(0, "gear-m1-z20-b8", "In") + "," + Shaft(0.03, "gear-m1-z40-b8", "Out")
                + ",{\"op\":\"assemble\"},{\"op\":\"joint\",\"joint\":\"J1\",\"motor\":{\"mode\":\"speed\",\"target\":60,\"max_force\":5}}]}");
            var world = ((WorldRunner)s.Runner!).World;
            Assert.Equal(world.Joints.Select(j => j.Id), ((JsonArray)((JsonArray)made["ids"]!)[^2]!).Select(x => (string)x!));
            Assert.Equal(WorldJoint.DriveSpeedMode, world.Joints.Single(j => j.Id == "J1").Drive);
            int joints = world.Joints.Count;
            Assert.Contains(((JsonArray)made["mechanism"]!["joined"]!).Select(x => (string)x!), x => x.StartsWith("In wheel and Out wheel mesh", StringComparison.Ordinal));
            Assert.Empty((JsonArray)((JsonArray)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"assemble\"}]}")["ids"]!).Single()!);
            Assert.Equal(joints, ((WorldRunner)s.Runner!).World.Joints.Count);
        }

        [Fact]
        public void ABeltGoesRoundTwoPulleysAndNothingElse()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            string pulley = DriveParts.All.First(x => x.Kind == DrivePartKind.Pulley && Math.Abs(x.Bore - 0.008) < 1e-6).Id;
            var made = Ok(s, "world.edit", "{\"ops\":[" + Shaft(0, pulley, "One") + "," + Shaft(0.1, pulley, "Two") + ",{\"op\":\"fit_belt\",\"a\":\"One wheel\",\"b\":\"Two wheel\"}]}");
            string said = string.Join(" / ", ((JsonArray)made["mechanism"]!["joined"]!).Select(x => (string)x!));
            _out.WriteLine(said);
            Assert.Contains("GT2 belt", said);
            var belt = ((WorldRunner)s.Runner!).World.Couplings!.Single();
            Assert.Equal(WorldCoupling.Belt, belt.Kind);
            var wrong = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"world.edit\",\"params\":{\"ops\":[{\"op\":\"fit_belt\",\"a\":\"One wheel\",\"b\":\"Two\"}]}}")!)!["error"]!;
            _out.WriteLine((string)wrong["message"]!);
            Assert.Contains("no timing pulley", (string)wrong["message"]!);
        }

        [Fact]
        public void AMachineThatCannotWorkIsSaidSo()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var made = Ok(s, "world.edit", "{\"dry_run\":true,\"ops\":[" + At("shaft-8-100", 0, 0.02, name: "Loose") + "]}");
            Assert.Equal("Loose passes through no bearing: nothing holds it, so it falls.", (string)((JsonArray)made["mechanism"]!["problems"]!).Single()!);
        }
    }
}
