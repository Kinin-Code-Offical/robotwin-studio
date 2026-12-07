using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sentetik-veri] The labels beyond the boxes, each against what it must be: a box's eight corners put through its 6D
    /// pose and the camera's K fall on its instance mask's bounds; a parallel gripper's grasps are the box's own sizes that fit
    /// the jaws; physics lets a box in the air fall ½gt² and leaves one on the floor where it is. The same dataset as HDF5,
    /// Parquet and a ROS 2 bag (with ROBOTWIN_DATA_OUT set, h5py, pyarrow and rosbags read them).
    /// </summary>
    public sealed class DatasetLabelsTests : IDisposable
    {
        private readonly ITestOutputHelper _out;
        private readonly string _dir = Environment.GetEnvironmentVariable("ROBOTWIN_DATA_OUT") is { Length: > 0 } keep ? keep : Path.Combine(Path.GetTempPath(), "rw-labels-" + Guid.NewGuid().ToString("N"));

        public DatasetLabelsTests(ITestOutputHelper output)
        {
            _out = output;
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            if (Environment.GetEnvironmentVariable("ROBOTWIN_DATA_OUT") is not { Length: > 0 }) Directory.Delete(_dir, true);
        }

        private static JsonNode Ok(ApiSession s, string method, string paramsJson = "{}")
        {
            var r = JsonNode.Parse(s.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + paramsJson + "}")!)!.AsObject();
            Assert.True(r["error"] == null, method + ": " + r["error"]?.ToJsonString());
            return r["result"]!;
        }

        private static string Q(string s) => JsonValue.Create(s)!.ToJsonString();

        private static double[] D(JsonNode n) => ((JsonArray)n).Select(v => (double)v!).ToArray();

        /// <summary>A world with a box resting on the floor and a smaller one turned in the air above it.</summary>
        private static ApiSession World()
        {
            var s = new ApiSession();
            Ok(s, "world.load", "{\"example\":\"empty\",\"firmware\":false}");
            Ok(s, "world.edit", "{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.06,0.05,0.03],\"position\":[0,0,0],\"name\":\"Duran\"},"
                + "{\"op\":\"add_body\",\"shape\":\"box\",\"size\":[0.05,0.04,0.03],\"position\":[0.15,0.05,0.3],\"rpy_deg\":[0,0,35],\"name\":\"Düşen\"}]}");
            Ok(s, "sim.step", "{\"dt\":0.001,\"steps\":1}");
            return s;
        }

        private const string Camera = "\"eye\":[-0.45,-0.35,0.55],\"target\":[0.07,0.02,0.2],\"width\":240,\"height\":180,\"fov_deg\":60";

        [Fact]
        public void AnObjectsPoseThroughTheCameraLandsOnItsMask()
        {
            using var s = World();
            var r = Ok(s, "dataset.generate", "{\"path\":" + Q(Path.Combine(_dir, "pose")) + ",\"frames\":2," + Camera + ",\"outputs\":[\"instance\",\"pose6d\"],\"randomize\":{\"camera_m\":0.03}}");
            var images = (JsonArray)r["images"]!;
            var labels = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "pose", "annotations.json")))!;
            var names = ((JsonArray)labels["objects"]!).ToDictionary(o => (string)o!["object"]!, o => (string)o!["name"]!);
            var shapes = ((JsonArray)labels["objects"]!).ToDictionary(o => (string)o!["object"]!, o => o!["shape"]!);
            Assert.Equal(new[] { 0.03, 0.025, 0.015 }, D(shapes.First(x => names[x.Key] == "Duran").Value["half_extents"]!).Select(x => Math.Round(x, 9)).ToArray());
            int checkedBoxes = 0;
            foreach (var a in (JsonArray)labels["annotations"]!)
            {
                var k = D(images[(int)a!["image_id"]! - 1]!["K"]!);
                var pose = a["pose"]!;
                var t = D(pose["t"]!);
                var rot = D(pose["R"]!);
                // the box's corners in the object's frame: its solid's centre and turn there, its half extents
                var shape = shapes[(string)a["object"]!];
                var half = D(shape["half_extents"]!);
                var centre = D(shape["center"]!);
                var q = D(shape["quaternion_wxyz"]!);
                var turn = new RobotTwin.CoreSim.Mechanics.Quat(q[0], q[1], q[2], q[3]);
                double u0 = double.MaxValue, v0 = double.MaxValue, u1 = double.MinValue, v1 = double.MinValue;
                for (int c = 0; c < 8; c++)
                {
                    var corner = turn.Rotate(new RobotTwin.CoreSim.Mechanics.Vec3(((c & 1) == 0 ? -1 : 1) * half[0], ((c & 2) == 0 ? -1 : 1) * half[1], ((c & 4) == 0 ? -1 : 1) * half[2]));
                    double[] local = { centre[0] + corner.X, centre[1] + corner.Y, centre[2] + corner.Z };
                    var p = Enumerable.Range(0, 3).Select(i => t[i] + rot[3 * i] * local[0] + rot[3 * i + 1] * local[1] + rot[3 * i + 2] * local[2]).ToArray();
                    double u = k[0] * p[0] / p[2] + k[2], v = k[4] * p[1] / p[2] + k[5];
                    (u0, v0, u1, v1) = (Math.Min(u0, u), Math.Min(v0, v), Math.Max(u1, u), Math.Max(v1, v));
                }

                var box = D(a["bbox"]!);
                _out.WriteLine($"{names[(string)a["object"]!]} frame {a["image_id"]}: mask {box[0]}…{box[0] + box[2] - 1} × {box[1]}…{box[1] + box[3] - 1}; corners projected {u0:F1}…{u1:F1} × {v0:F1}…{v1:F1}");
                Assert.InRange(u0 - box[0], -2, 2);
                Assert.InRange(u1 - (box[0] + box[2] - 1), -2, 2);
                Assert.InRange(v0 - box[1], -2, 2);
                Assert.InRange(v1 - (box[1] + box[3] - 1), -2, 2);
                checkedBoxes++;
            }

            Assert.Equal(4, checkedBoxes);
        }

        [Fact]
        public void TheGraspsAreTheBoxsOwnSizesThatFitTheJaws()
        {
            using var s = World();
            var r = Ok(s, "dataset.generate", "{\"path\":" + Q(Path.Combine(_dir, "grasp")) + ",\"frames\":1," + Camera + ",\"outputs\":[\"instance\",\"grasp\"],\"grasp_max_m\":0.055}");
            var objects = ((JsonArray)r["objects"]!).ToDictionary(o => (string)o!["name"]!, o => o!);
            var lying = ((JsonArray)objects["Duran"]["grasps"]!).Select(g => (double)g!["width_m"]!).OrderBy(x => x).ToArray();
            var turned = ((JsonArray)objects["Düşen"]["grasps"]!).Select(g => (double)g!["width_m"]!).OrderBy(x => x).ToArray();
            _out.WriteLine($"Duran {string.Join(", ", lying)}; Düşen {string.Join(", ", turned)}");
            Assert.Equal(new[] { 0.03, 0.05 }, lying.Select(x => Math.Round(x, 9)).ToArray());   // 6 cm is wider than the jaws
            Assert.Equal(new[] { 0.03, 0.04, 0.05 }, turned.Select(x => Math.Round(x, 9)).ToArray());
            foreach (var g in (JsonArray)objects["Duran"]["grasps"]!)
            {
                var closing = D(g!["closing_axis"]!);
                var approach = D(g["approach"]!);
                Assert.InRange(Math.Abs(closing[0] * approach[0] + closing[1] * approach[1] + closing[2] * approach[2]), 0, 1e-9);   // the hand comes in across the jaws
                if ((double)g["width_m"]! > 0.04) Assert.InRange(approach[2], -1.0000001, -0.9999999);   // across its width: from above
            }
        }

        [Fact]
        public void PhysicsLetsTheBoxInTheAirFallAndTheOneOnTheFloorStay()
        {
            using var s = World();
            const double after = 0.2;
            var r = Ok(s, "dataset.generate", "{\"path\":" + Q(Path.Combine(_dir, "physics")) + ",\"frames\":1," + Camera + ",\"outputs\":[\"instance\",\"physics\"],\"predict_s\":" + after.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}");
            var objects = ((JsonArray)r["objects"]!).ToDictionary(o => (string)o!["name"]!, o => o!);
            var air = objects["Düşen"];
            double z0 = D(air["position"]!)[2], z1 = D(air["physics"]!["position"]!)[2], g = 9.81;
            _out.WriteLine($"Düşen {z0:F4} → {z1:F4} m in {after} s (½gt² {0.5 * g * after * after:F4}); Duran moved {(double)objects["Duran"]["physics"]!["displacement_m"]! * 1000:F3} mm");
            Assert.InRange((z0 - z1) / (0.5 * g * after * after), 0.98, 1.02);
            Assert.True((bool)air["physics"]!["moves"]!);
            Assert.False((bool)objects["Duran"]["physics"]!["moves"]!);
            Assert.InRange((double)objects["Duran"]["physics"]!["displacement_m"]!, 0, 0.001);
            Assert.Equal(z0, D(Ok(s, "world.describe")["objects"]!.AsArray().First(o => (string)o!["name"]! == "Düşen")!["position"]!)[2], 9);   // the world itself did not move
        }

        [Fact]
        public void TheDatasetGoesOutAsHdf5ParquetAndARosBag()
        {
            using var s = World();
            string Run(string format) => Ok(s, "dataset.generate", "{\"path\":" + Q(Path.Combine(_dir, format)) + ",\"frames\":3," + Camera + ",\"outputs\":[\"rgb\",\"depth\",\"instance\",\"pose6d\"],\"format\":\"" + format + "\"}").ToJsonString();

            Run("hdf5");
            var h5 = File.ReadAllBytes(Path.Combine(_dir, "hdf5", "dataset.h5"));
            Assert.Equal((byte)'H', h5[1]);
            Assert.True(h5.Length > 3 * 240 * 180 * (3 + 4 + 2), h5.Length.ToString());   // the pictures are in it

            Run("parquet");
            var pq = File.ReadAllBytes(Path.Combine(_dir, "parquet", "labels.parquet"));
            Assert.Equal("PAR1", Encoding.ASCII.GetString(pq, 0, 4));
            Assert.True(File.Exists(Path.Combine(_dir, "parquet", "images", "frame_00000.png")));

            Run("rosbag");
            var mcap = File.ReadAllBytes(Path.Combine(_dir, "rosbag", "bag", "bag_0.mcap"));
            Assert.Equal(0x89, mcap[0]);
            Assert.Equal("MCAP0\r\n", Encoding.ASCII.GetString(mcap, 1, 7));
            Assert.Equal("MCAP0\r\n", Encoding.ASCII.GetString(mcap, mcap.Length - 7, 7));
            string meta = File.ReadAllText(Path.Combine(_dir, "rosbag", "bag", "metadata.yaml"));
            Assert.Contains("message_count: 12", meta);   // 3 frames × colour, depth, instances and the calibration
            Assert.Contains("type: sensor_msgs/msg/Image", meta);
        }
    }
}
