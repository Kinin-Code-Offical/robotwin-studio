using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// <summary>[fuzyon-modul] A robot maps a room with the LiDAR module it carries, as well as with an added one, and no floor becomes a wall.</summary>
    public class SlamModuleTests
    {
        private readonly ITestOutputHelper _out;

        public SlamModuleTests(ITestOutputHelper output) => _out = output;

        private const double RoomX = 3.2, RoomY = 2.4;

        private static JsonObject Ok(ApiSession s, string method, JsonObject? p = null) => (JsonObject)s.Call(method, p ?? new JsonObject())!;

        private static (Schematic Sch, SchematicPart Lidar) Rover(string preset, bool supplied = true)
        {
            var lib = PartLibrary.Default;
            var sch = VehicleTemplates.ObstacleAvoider(lib);
            foreach (var part in sch.Parts)
                foreach (var key in part.Parameters.Where(kv => kv.Value.StartsWith("builtin:", StringComparison.Ordinal)).Select(kv => kv.Key).ToList())
                    part.Parameters.Remove(key);   // it stands where it is put
            var lidar = sch.AddPart(lib, preset, new GridPoint(200, 200));
            var v = sch.AddPart(lib, "dc-source", new GridPoint(240, 200));
            v.Parameters["voltage"] = !supplied ? "0" : preset == "lidar-16ch" ? "12" : "5";
            foreach (var pin in new[] { "VCC", "MOTOCTL" }) VehicleTemplates.Tie(sch, lib, lidar, pin, "LIDAR_V");
            VehicleTemplates.Tie(sch, lib, v, "+", "LIDAR_V");
            VehicleTemplates.Tie(sch, lib, lidar, "GND", "GND");
            VehicleTemplates.Tie(sch, lib, v, "-", "GND");
            sch.Assembly = AssemblyDocument.AutoConfigure(sch, lib, new AssemblyDocument { Kind = VehicleKind.Rover, Arena = "custom" });
            sch.Assembly.World = new WorldSpec { Width = RoomX, Depth = RoomY, WallHeight = 0.3 };
            return (sch, lidar);
        }

        private static JsonObject Path(double speed) => new JsonObject
        {
            ["speed"] = speed,
            ["path"] = JsonNode.Parse("[[-0.9,-0.6],[0.9,-0.6],[0.9,0.6],[-0.9,0.6],[-0.9,-0.6]]")
        };

        private JsonObject Slam(ApiSession s, string lidar, JsonObject? more = null)
        {
            var p = new JsonObject { ["lidar"] = lidar, ["odom_noise"] = 0.05, ["drive"] = Path(0.3) };
            foreach (var (k, v) in more ?? new JsonObject()) p[k] = v?.DeepClone();
            var r = Ok(s, "fusion.slam", p);
            _out.WriteLine(lidar + ": " + r.ToJsonString());
            return r;
        }

        [Theory]
        [InlineData("lidar-ld06")]
        [InlineData("lidar-a1")]
        [InlineData("lidar-16ch")]
        public void AVehicleMapsItsRoomWithItsOwnLidar(string preset)
        {
            var (sch, lidar) = Rover(preset);
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["project_data"] = Convert.ToBase64String(new ProjectPackage { Schematic = sch }.ToBytes()) });
            var r = Slam(s, lidar.RefDes);
            Assert.True((int)r["scans"]! > 50);
            Assert.True((int)r["occupied_cells"]! > 100, "the walls are mapped");
            Assert.True((double)r["map_error_m"]! < 0.05, "map " + r["map_error_m"]);
            Assert.True((double)r["pose_rms_m"]! < 0.05, "pose " + r["pose_rms_m"]);
        }

        /// <summary>Turning quickly, the first and the last point of a turn are far apart: each is put back to where the robot was.</summary>
        [Theory]
        [InlineData("lidar-ld06", 0.15, 2.0)]
        [InlineData("lidar-a1", 0.15, 1.5)]
        public void ATurningVehicleDrawsStraightWalls(string preset, double v, double w)
        {
            var (sch, lidar) = Rover(preset);
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["project_data"] = Convert.ToBase64String(new ProjectPackage { Schematic = sch }.ToBytes()) });
            Ok(s, "drive.differential", new JsonObject { ["v"] = v, ["w"] = w });
            var r = Slam(s, lidar.RefDes, new JsonObject { ["drive"] = null, ["duration_s"] = 8 });
            Assert.True((int)r["scans"]! > 35);
            Assert.True((double)r["map_error_m"]! < 0.03, "map " + r["map_error_m"]);
            Assert.True((double)r["pose_rms_m"]! < 0.06, "pose " + r["pose_rms_m"]);
        }

        [Fact]
        public void ALidarWithoutASupplyMakesNoTurn()
        {
            var (sch, lidar) = Rover("lidar-ld06", supplied: false);
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["project_data"] = Convert.ToBase64String(new ProjectPackage { Schematic = sch }.ToBytes()) });
            var r = Slam(s, lidar.RefDes, new JsonObject { ["drive"] = null, ["duration_s"] = 1 });
            Assert.Equal(0, (int)r["scans"]!);
            Assert.Null(r["pose_rms_m"]);
            Assert.Null(r["final_pose_error_m"]);
        }

        /// <summary>The same robot taken into a world, its LiDAR on its post: the module carries the robot along the path.</summary>
        [Fact]
        public void InAWorldTheModuleMapsWithTheRobotUnderIt()
        {
            var (sch, _) = Rover("lidar-ld06");
            var world = ProjectAssembly.Build(new ProjectPackage { Schematic = sch }, PartLibrary.Default);
            string id = world.Objects.Single(o => o.PartId == SensingParts.LidarId).Id;
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["world_data"] = Convert.ToBase64String(world.ToBytes()) });
            static JsonObject Wall(string name, double x, double y, double sx, double sy) => new JsonObject
            {
                ["op"] = "add_body", ["shape"] = "box", ["fixed"] = true, ["name"] = name, ["size"] = new JsonArray(sx, sy, 0.5), ["position"] = new JsonArray(x, y, 0)
            };
            Ok(s, "world.edit", new JsonObject
            {
                ["ops"] = new JsonArray(Wall("N", 0, 1.25, 3.4, 0.1), Wall("S", 0, -1.25, 3.4, 0.1), Wall("E", 1.65, 0, 0.1, 2.6), Wall("W", -1.65, 0, 0.1, 2.6))
            });
            var r = Slam(s, id + ".lidar", new JsonObject { ["extent_m"] = 8 });
            Assert.True((int)r["scans"]! > 50);
            Assert.True((double)r["map_error_m"]! < 0.05, "map " + r["map_error_m"]);
            Assert.True((double)r["pose_rms_m"]! < 0.06, "pose " + r["pose_rms_m"]);
        }

        /// <summary>An added LiDAR of fifteen planes: those that look down meet the floor, and none of that is a wall, driving or standing.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheFloorIsNoWall(bool drives)
        {
            var (sch, _) = Rover("lidar-ld06");
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["project_data"] = Convert.ToBase64String(new ProjectPackage { Schematic = sch }.ToBytes()) });
            Ok(s, "sensor.add", new JsonObject
            {
                ["name"] = "planes", ["type"] = "lidar", ["object"] = "vehicle", ["offset"] = new JsonArray(0, 0, 0.12), ["samples"] = 180, ["layers"] = 15, ["vfov_deg"] = 28, ["range_max"] = 6
            });
            var r = Slam(s, "planes", drives ? null : new JsonObject { ["drive"] = null, ["duration_s"] = 3 });
            Assert.True((int)r["occupied_cells"]! > 60, "the walls are mapped");
            Assert.True((double)r["map_error_p95_m"]! < 0.03, "map " + r["map_error_p95_m"]);
            Assert.True((double)r["pose_rms_m"]! < 0.06, "pose " + r["pose_rms_m"]);
        }

        [Fact]
        public void ACircuitOnTheBenchHasNoRoomToMap()
        {
            var lib = PartLibrary.Default;
            var sch = new Schematic();
            sch.AddPart(lib, "lidar-ld06", new GridPoint(0, 0));
            using var s = new ApiSession();
            Ok(s, "world.load", new JsonObject { ["project_data"] = Convert.ToBase64String(new ProjectPackage { Schematic = sch }.ToBytes()) });
            var ex = Assert.Throws<ApiException>(() => s.Call("fusion.slam", new JsonObject { ["lidar"] = "U1" }));
            Assert.Equal("unsupported", ex.Reason);
        }
    }
}
