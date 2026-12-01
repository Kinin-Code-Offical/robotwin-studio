using System;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [set-velocity] A body set moving through the API: a steel ball thrown at 45° lands where the projectile's equation
    /// puts it (air takes under 2 % off a 2 cm steel ball), and a 1 cm ball shot at 300 m/s does not pass through a 2 mm plate.
    /// </summary>
    public class SetVelocityTests
    {
        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            string line = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}";
            var r = JsonNode.Parse(s.Handle(line)!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        [Fact]
        public void AThrownBallLandsWhereTheEquationSays()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            string id = (string)Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.02,0.02,0.02],\"position\":[0,0,1],\"material\":\"ÇELİK\"}]}")["ids"]![0]!;
            double c = 5 * Math.Cos(Math.PI / 4);
            var set = Ok(s, "object.set_pose", "{\"id\":\"" + id + "\",\"velocity\":[" + c.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ",0," + c.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "]}");
            Assert.Equal(c, (double)set["linear_velocity"]![0]!, 6);
            double lastX = 0, lastZ = 1, x = 0;
            for (int k = 1; k < 600; k++)
            {
                Ok(s, "sim.step", "{\"dt\":0.002,\"steps\":1}");
                var p = Ok(s, "object.get_pose", "{\"id\":\"" + id + "\"}")["position"]!;
                double px = (double)p[0]!, pz = (double)p[2]!;
                if (k > 50 && pz < 1)
                {
                    x = lastX + (px - lastX) * (lastZ - 1) / (lastZ - pz);
                    break;
                }

                lastX = px;
                lastZ = pz;
            }

            double vacuum = 25 / 9.80665;
            Assert.InRange(x, vacuum * 0.98, vacuum);
        }

        [Fact]
        public void AFastBallDoesNotPassThroughAThinPlate()
        {
            using var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            var ids = Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[1,1,0.002],\"position\":[0,0,0.5],\"fixed\":true,\"material\":\"ÇELİK\"},"
                + "{\"op\":\"add_body\",\"shape\":\"sphere\",\"size\":[0.01,0.01,0.01],\"position\":[0,0,1],\"material\":\"ÇELİK\"}]}")["ids"]!;
            string ball = (string)ids[1]!, plate = (string)ids[0]!;
            Ok(s, "object.set_pose", "{\"id\":\"" + ball + "\",\"velocity\":[0,0,-300]}");
            for (int k = 0; k < 20; k++)
            {
                Ok(s, "sim.step", "{\"dt\":0.002,\"steps\":1}");
                Assert.True((double)Ok(s, "object.get_pose", "{\"id\":\"" + ball + "\"}")["position"]![2]! > 0.49);
            }

            Assert.Equal("invalid_param", (string)JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"object.set_pose\",\"params\":{\"id\":\"" + plate + "\",\"velocity\":[1,0,0]}}")!)!["error"]!["data"]!["reason"]!);
        }
    }
}
