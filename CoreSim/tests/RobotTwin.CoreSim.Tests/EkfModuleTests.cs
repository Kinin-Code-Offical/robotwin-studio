using System;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[fuzyon-modul] The position filter fed by the modules a robot's own board reads: a NEO-6M, an MPU-6050 and an HMC5883L.</summary>
    public class EkfModuleTests
    {
        private readonly ITestOutputHelper _out;

        public EkfModuleTests(ITestOutputHelper output) => _out = output;

        private static JsonObject Ok(ApiSession s, string method, JsonObject? p = null) => (JsonObject)s.Call(method, p ?? new JsonObject())!;

        /// <summary>A rover carrying the three modules on the supply of its board, taken into a world.</summary>
        private static (WorldDocument World, string Gps, string Imu, string Compass) Robot()
        {
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            foreach (var part in sch.Parts)
                foreach (var key in part.Parameters.Where(kv => kv.Value.StartsWith("builtin:", StringComparison.Ordinal)).Select(kv => kv.Key).ToList())
                    part.Parameters.Remove(key);
            var v = sch.AddPart(lib, "dc-source", new GridPoint(240, 200));
            v.Parameters["voltage"] = "5";
            VehicleTemplates.Tie(sch, lib, v, "+", "NAV_V");
            VehicleTemplates.Tie(sch, lib, v, "-", "GND");
            int x = 200;
            foreach (string id in new[] { "gps-neo6m", "gy-521", "gy-271" })
            {
                var part = sch.AddPart(lib, id, new GridPoint(x, 240));
                x += 40;
                VehicleTemplates.Tie(sch, lib, part, "VCC", "NAV_V");
                VehicleTemplates.Tie(sch, lib, part, "GND", "GND");
            }

            sch.Assembly = AssemblyDocument.AutoConfigure(sch, lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "bos" });
            var w = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, lib);
            string Of(string part) => w.Objects.Single(o => o.PartId == part).Id;
            return (w, Of(SensingParts.GpsId) + ".gps", Of("mpu6050") + ".imu", Of(SensingParts.CompassId) + ".compass");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheRobotsOwnModulesTellWhereItIs(bool needle)
        {
            var (world, gps, imu, compass) = Robot();
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_data"] = Convert.ToBase64String(world.ToBytes()) });
            var ask = new JsonObject { ["imu"] = imu, ["gps"] = gps, ["compass"] = compass, ["duration_s"] = 20 };
            var none = Assert.Throws<ApiException>(() => s.Call("fusion.ekf", (JsonObject)ask.DeepClone()));
            Assert.Equal("no_fix", none.Reason);
            for (int i = 0; i < 60 && !(bool)Ok(s, "sensor.read", new JsonObject { ["name"] = gps })["valid"]!; i++) Ok(s, "sim.step", new JsonObject { ["dt"] = 1 });
            Ok(s, "drive.differential", new JsonObject { ["v"] = 0.4, ["w"] = 0.25 });
            if (!needle) ask.Remove("compass");
            var r = Ok(s, "fusion.ekf", ask);
            var track = (JsonObject)r["track"]!;
            double Truth(int i, int k) => (double)track["truth"]![i]![k]!;
            int n = track["t"]!.AsArray().Count;
            _out.WriteLine($"heading {r["heading_rms_deg"]} rms {r["rms_m"]} max {r["max_m"]} sigma {r["final_sigma_m"]} gps {r["gps_sigma_m"]} biases {r["biases"]!.ToJsonString()} went {Truth(0, 0):0.00},{Truth(0, 1):0.00} … {Truth(n / 2, 0):0.00},{Truth(n / 2, 1):0.00} … {Truth(n - 1, 0):0.00},{Truth(n - 1, 1):0.00}");
            Assert.True(Math.Abs(Truth(n - 1, 0) - Truth(0, 0)) + Math.Abs(Truth(n - 1, 1) - Truth(0, 1)) > 1, "it drove");
            Assert.InRange((double)r["gps_sigma_m"]!, 1.5, 2.5);
            // its fixes wander by 2 m as a whole: no filter takes that out, and none may make it worse
            Assert.True((double)r["rms_m"]! < 4, "rms " + r["rms_m"]);
            // north is found by the needle; without one the chip's own zero, degrees a second off, turns the estimate away
            if (needle) Assert.True((double)r["heading_rms_deg"]! < 1.5, "heading " + r["heading_rms_deg"]);
        }
    }
}
