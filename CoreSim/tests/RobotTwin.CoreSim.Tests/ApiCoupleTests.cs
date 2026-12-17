using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [api-bag] Gears, belts, screws and cams through the API: world.edit's couple and uncouple make and take away what the
    /// app's "Dişli, kayış, vidalı mil, kam" does, and world.describe lists the couplings with the ratio the engine takes
    /// (the driven joint's speed over the driving one's, each positive right-handed about its own joint's axis). A script
    /// could neither couple two shafts nor see which way a coupled one would turn.
    /// </summary>
    public class ApiCoupleTests
    {
        private readonly ITestOutputHelper _out;

        public ApiCoupleTests(ITestOutputHelper output) => _out = output;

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

        private static string Fail(ApiSession s, string op)
        {
            var r = Send(s, "world.edit", "{\"ops\":[" + op + "]}");
            Assert.NotNull(r["error"]);
            return r["error"]!.ToJsonString();
        }

        /// <summary>A plate, a shaft along x and a wheel about y on it (a propeller shaft and a wheel), each on a hinge.</summary>
        private static (ApiSession Session, string Shaft, string Wheel) Crossed()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var ids = (JsonArray)Ok(s, "world.edit", "{\"ops\":[" +
                "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.12,0.08,0.004],\"name\":\"plate\",\"fixed\":true,\"position\":[0,0,0.05]}," +
                "{\"op\":\"add_body\",\"shape\":\"cylinder\",\"size\":[0.004,0.004,0.06],\"name\":\"shaft\",\"mass_g\":4,\"position\":[0,0,0.08],\"rpy_deg\":[0,90,0]}," +
                "{\"op\":\"add_body\",\"shape\":\"cylinder\",\"size\":[0.03,0.03,0.012],\"name\":\"wheel\",\"mass_g\":6,\"position\":[0.05,0.03,0.08],\"rpy_deg\":[90,0,0]}]}")["ids"]!;
            string plate = (string)ids[0]!, shaft = (string)ids[1]!, wheel = (string)ids[2]!;
            var joints = (JsonArray)Ok(s, "world.edit", "{\"ops\":[" +
                "{\"op\":\"join\",\"a\":\"" + shaft + "\",\"b\":\"" + plate + "\",\"kind\":\"hinge\",\"axis\":[1,0,0],\"anchor\":[0,0,0.08],\"name\":\"shaft\"}," +
                "{\"op\":\"join\",\"a\":\"" + wheel + "\",\"b\":\"" + plate + "\",\"kind\":\"hinge\",\"axis\":[0,1,0],\"anchor\":[0.05,0.03,0.08],\"name\":\"wheel\"}]}")["ids"]!;
            return (s, (string)joints[0]!, (string)joints[1]!);
        }

        [Fact]
        public void AGearMadeThroughTheApiIsListedWithTheWayItTurns()
        {
            var (s, shaft, wheel) = Crossed();
            using (s)
            {
                string id = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"couple\",\"kind\":\"gear\",\"joint_a\":\"shaft\",\"joint_b\":\"wheel\",\"size_a\":12,\"size_b\":36}]}")["ids"]![0]!;
                var listed = ((JsonArray)Ok(s, "world.describe")["couplings"]!).Single()!;
                _out.WriteLine(listed.ToJsonString());
                Assert.Equal(id, (string)listed["id"]!);
                Assert.Equal((shaft, wheel), ((string)listed["joint_a"]!, (string)listed["joint_b"]!));   // named or by id: listed by id
                Assert.Equal(-1.0 / 3, (double)listed["ratio"]!, 12);    // a gear pair: the driven joint the negative way of its own axis
                Assert.False((bool)listed["reverse"]!);
                Assert.InRange((double)listed["efficiency"]!, 0.97, 0.995);   // the mesh's own (from its teeth), none given

                // the other way round: the same teeth, the positive way of the wheel's axis
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"uncouple\",\"coupling\":\"" + id + "\"},{\"op\":\"couple\",\"joint_a\":\"" + shaft + "\",\"joint_b\":\"" + wheel + "\",\"size_a\":12,\"size_b\":36,\"reverse\":true,\"backlash\":0.5}]}");
                listed = ((JsonArray)Ok(s, "world.describe")["couplings"]!).Single()!;
                Assert.Equal(1.0 / 3, (double)listed["ratio"]!, 12);
                Assert.True((bool)listed["reverse"]!);
                Assert.Equal(0.5, (double)listed["backlash"]!, 12);

                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"uncouple\",\"coupling\":\"" + (string)listed["id"]! + "\"}]}");
                Assert.Empty((JsonArray)Ok(s, "world.describe")["couplings"]!);
            }
        }

        [Fact]
        public void ACouplingThatDoesNotFitIsRefusedWithWhatWould()
        {
            var (s, shaft, wheel) = Crossed();
            using (s)
            {
                Assert.Contains("gear | belt | screw | cam", Fail(s, "{\"op\":\"couple\",\"kind\":\"chain\",\"joint_a\":\"shaft\",\"joint_b\":\"wheel\"}"));
                Assert.Contains("does not fit", Fail(s, "{\"op\":\"couple\",\"kind\":\"screw\",\"joint_a\":\"shaft\",\"joint_b\":\"wheel\"}"));   // a screw drives a slider
                Assert.Contains("itself", Fail(s, "{\"op\":\"couple\",\"joint_a\":\"shaft\",\"joint_b\":\"shaft\"}"));
                Assert.Contains("not found", Fail(s, "{\"op\":\"couple\",\"joint_a\":\"shaft\",\"joint_b\":\"axle\"}"));
                Assert.Contains("teeth", Fail(s, "{\"op\":\"couple\",\"joint_a\":\"shaft\",\"joint_b\":\"wheel\",\"teeth\":12}"));              // an unknown field is told, not left out
                Ok(s, "world.edit", "{\"ops\":[{\"op\":\"couple\",\"joint_a\":\"shaft\",\"joint_b\":\"wheel\"}]}");
                Assert.Contains("coupled already", Fail(s, "{\"op\":\"couple\",\"kind\":\"belt\",\"joint_a\":\"wheel\",\"joint_b\":\"shaft\"}"));
                Assert.Contains("not found", Fail(s, "{\"op\":\"uncouple\",\"coupling\":\"couple9\"}"));
                Assert.Single((JsonArray)Ok(s, "world.describe")["couplings"]!);   // a refused edit changed nothing
            }
        }

        [Fact]
        public void TheWheelTurnsTheWayTheListedRatioSays()
        {
            // the listed ratio is the run's: the shaft driven, the wheel's speed about its own axis over the shaft's about its own
            foreach (bool reverse in new[] { false, true })
            {
                var (s, shaft, wheel) = Crossed();
                using (s)
                {
                    Ok(s, "world.edit", "{\"ops\":[{\"op\":\"couple\",\"joint_a\":\"shaft\",\"joint_b\":\"wheel\",\"size_a\":20,\"size_b\":20,\"reverse\":" + (reverse ? "true" : "false") + "}]}");
                    double ratio = (double)((JsonArray)Ok(s, "world.describe")["couplings"]!).Single()!["ratio"]!;
                    var runner = (WorldRunner)s.Runner!;
                    var scene = runner.Physics!.Scene;
                    var drive = scene.Joints.Single(j => j.Id == shaft);
                    var driven = scene.Joints.Single(j => j.Id == wheel);
                    drive.Drive = RobotTwin.CoreSim.Mechanics.JointDrive.Velocity;
                    drive.TargetSpeed = 8;
                    drive.MaxTorque = 0.5;
                    for (int i = 0; i < 400; i++) runner.Step(1e-3);
                    _out.WriteLine($"reverse {reverse}: listed ratio {ratio:+0.###;-0.###}; shaft {drive.Speed:F3} rad/s about its axis, wheel {driven.Speed:F3} rad/s about its own");
                    Assert.Equal(reverse ? 1 : -1, ratio);
                    Assert.InRange(drive.Speed, 7.9, 8.1);
                    Assert.InRange(driven.Speed / drive.Speed, ratio - 0.01, ratio + 0.01);
                }
            }
        }
    }
}
