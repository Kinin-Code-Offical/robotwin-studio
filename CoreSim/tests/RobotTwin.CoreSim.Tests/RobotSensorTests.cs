using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Xml.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Ros;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [robot-algilayici] The sensors a robot description declares are the run's own: read by their names through the API and
    /// published on ROS, each judged by what the scene's sizes and weights say it must read.
    /// </summary>
    public class RobotSensorTests
    {
        private const double G = 9.80665;
        private readonly ITestOutputHelper _out;

        public RobotSensorTests(ITestOutputHelper output) => _out = output;

        private static string Link(string name, string size, double mass) =>
            $"<link name=\"{name}\"><inertial><mass value=\"{F(mass)}\"/><inertia ixx=\"0.01\" iyy=\"0.01\" izz=\"0.01\" ixy=\"0\" ixz=\"0\" iyz=\"0\"/></inertial>" +
            $"<visual><geometry><box size=\"{size}\"/></geometry></visual><collision><geometry><box size=\"{size}\"/></geometry></collision></link>";

        private static string Fixed(string name, string parent, string child, string xyz) =>
            $"<joint name=\"{name}\" type=\"fixed\"><parent link=\"{parent}\"/><child link=\"{child}\"/><origin xyz=\"{xyz}\"/></joint>";

        private static string F(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>A box of a robot (3 kg, 0.4 × 0.3 × 0.1 m) on the floor with a camera in a housing 30 cm up, and what Gazebo is told of its sensors.</summary>
        private static string Robot() => "<robot name=\"bot\"><link name=\"base_footprint\"/>" + Link("base_link", "0.4 0.3 0.1", 3) + Fixed("b", "base_footprint", "base_link", "0 0 0.05") +
            Link("camera_link", "0.02 0.06 0.03", 0.05) + Fixed("c", "base_link", "camera_link", "0.21 0 0.25") +
            "<link name=\"sonar_link\"/>" + Fixed("s", "base_link", "sonar_link", "0.2 0 0.05") + "<link name=\"lidar_link\"/>" + Fixed("l", "base_link", "lidar_link", "0 0 0.35") + """
            <gazebo reference="camera_link">
              <sensor type="depth" name="eye"><update_rate>5</update_rate>
                <camera><horizontal_fov>1.0471975512</horizontal_fov><image><width>320</width><height>240</height></image><clip><near>0.1</near><far>8</far></clip></camera>
                <plugin name="p" filename="libgazebo_ros_openni_kinect.so"><cameraName>eye</cameraName><imageTopicName>rgb/image_raw</imageTopicName><cameraInfoTopicName>rgb/camera_info</cameraInfoTopicName>
                  <depthImageTopicName>depth/image_raw</depthImageTopicName><pointCloudTopicName>depth/points</pointCloudTopicName><frameName>eye_optical_frame</frameName></plugin></sensor>
            </gazebo>
            <gazebo reference="base_link">
              <sensor type="contact" name="bumper"><update_rate>50</update_rate><plugin name="p" filename="libgazebo_ros_bumper.so"><bumperTopicName>bumper</bumperTopicName><frameName>world</frameName></plugin></sensor>
              <sensor type="imu" name="imu"/>
            </gazebo>
            <gazebo reference="sonar_link">
              <sensor type="ray" name="sonar"><update_rate>10</update_rate><ray><scan><horizontal><samples>5</samples><min_angle>-0.24</min_angle><max_angle>0.24</max_angle></horizontal>
                  <vertical><samples>5</samples><min_angle>-0.05</min_angle><max_angle>0.05</max_angle></vertical></scan><range><min>0.02</min><max>4</max></range></ray>
                <plugin name="p" filename="libgazebo_ros_range.so"><topicName>sonar</topicName><frameName>sonar_link</frameName><fov>0.5</fov><radiation>ultrasound</radiation></plugin></sensor>
            </gazebo>
            <gazebo reference="lidar_link">
              <sensor type="ray" name="top"><update_rate>10</update_rate><ray><scan><horizontal><samples>5</samples><min_angle>-1</min_angle><max_angle>1</max_angle></horizontal>
                  <vertical><samples>3</samples><min_angle>-0.2</min_angle><max_angle>0.2</max_angle></vertical></scan><range><min>0.1</min><max>10</max></range></ray>
                <plugin name="p" filename="libgazebo_ros_laser.so"><topicName>scan</topicName></plugin></sensor>
            </gazebo></robot>
            """;

        /// <summary>The robot, free to move, with a red pillar whose face is a metre before the camera and a rod nearer the sonar.</summary>
        private static WorldDocument Scene(out UrdfImportResult imported)
        {
            var world = new WorldDocument();
            world.Environment.Walls = false;
            string dir = Directory.CreateTempSubdirectory("rwsensor").FullName;
            try
            {
                string file = Path.Combine(dir, "bot.urdf");
                File.WriteAllText(file, Robot());
                imported = UrdfImport.Import(file, world, new UrdfImportOptions { FixedBase = false });
            }
            finally
            {
                Directory.Delete(dir, true);
            }

            Still(world, "pillar", 0.2, 0.2, 0.6, 1.31, 0.3, "#D02020");
            Still(world, "rod", 0.04, 0.04, 0.2, 0.92, 0.0844, "#20A020");
            return world;
        }

        private static WorldObject Still(WorldDocument world, string name, double x, double y, double z, double atX, double atY, string color, double atZ = 0)
        {
            var o = world.AddBody("box", x, y, z, new WorldPose { X = atX, Y = atY, Z = atZ }, "PLA");
            (o.Name, o.Color, o.IsStatic) = (name, color, true);
            return o;
        }

        private static WorldRunner Run(WorldDocument world, double seconds)
        {
            var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            while (runner.Time < seconds - 1e-9) runner.Step(0.01);
            return runner;
        }

        private static JsonObject Read(SimRunner runner, string name) => runner.Sensors.All.Single(s => s.Name == name).Read();

        private static float[] Floats(JsonObject frame)
        {
            var bytes = Convert.FromBase64String((string)frame["data"]!);
            var f = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, f, 0, bytes.Length);
            return f;
        }

        [Fact]
        public void EverySensorOfTheDescriptionIsOneOfTheRun()
        {
            var world = Scene(out var imported);
            Assert.Empty(imported.Notes);
            Assert.Equal(6, imported.Sensors);
            using var runner = Run(world, 0);
            var list = runner.Sensors.List().OfType<JsonObject>().ToDictionary(d => (string)d["name"]!, d => d);
            Assert.Equal(new[] { "bumper contact /bumper", "eye camera eye/rgb/image_raw", "eye_depth depth eye/depth/image_raw", "imu imu imu", "sonar range sonar", "top lidar scan" },
                list.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => $"{d.Key} {d.Value["type"]} {d.Value["topic"]}").Select(s => s.Replace("contact bumper", "contact /bumper")));
            Assert.Equal(("eye/depth/points", "eye_optical_frame", 320), ((string?)list["eye_depth"]["points_topic"], (string?)list["eye_depth"]["ros_frame"], (int)list["eye_depth"]["width"]!));
        }

        /// <summary>The pillar's face is 1 m from the pinhole, 0.2 … 0.4 m to its left: the pixels and the depth follow from the field of view.</summary>
        [Fact]
        public void ACameraSeesThePillarWhereThePinholePutsIt()
        {
            using var runner = Run(Scene(out _), 0.3);
            var depth = Read(runner, "eye_depth");
            double fx = (double)depth["fx"]!, cx = (double)depth["cx"]!;
            Assert.Equal(160 / Math.Tan(Math.PI / 6), fx, 3);
            var z = Floats(depth);
            var row = Enumerable.Range(0, 320).Where(u => Math.Abs(z[120 * 320 + u] - 1.0) < 0.002).ToArray();
            _out.WriteLine($"yüz {row.First()} … {row.Last()} sütunlarında ({row.Length}), derinlik {z[120 * 320 + 76]:F4} m");
            Assert.InRange(row.First(), cx - 0.4 * fx - 1.5, cx - 0.4 * fx + 1.5);
            Assert.InRange(row.Last(), cx - 0.2 * fx - 1.5, cx - 0.2 * fx + 1.5);
            Assert.Equal(row.Last() - row.First() + 1, row.Length);

            var picture = Convert.FromBase64String((string)Read(runner, "eye")["data"]!);
            (int R, int G, int B) At(int u, int v) => (picture[(v * 320 + u) * 3], picture[(v * 320 + u) * 3 + 1], picture[(v * 320 + u) * 3 + 2]);
            var red = At(76, 120);
            Assert.True(red.R > 2 * red.G && red.R > 2 * red.B, red.ToString());
        }

        /// <summary>A camera sits in its own housing and does not see it; what is nearer than its nearest is not in the picture.</summary>
        [Fact]
        public void ACameraSeesPastItsHousingAndItsNearestDistance()
        {
            var world = Scene(out _);
            Still(world, "plate", 0.01, 0.2, 0.2, 0.265, 0, "#FFFFFF", 0.2);   // its face 5 cm before the camera, whose nearest is 10 cm
            using var runner = Run(world, 0.1);
            double Middle(string name) => Floats(Read(runner, name))[120 * 320 + 76];
            Assert.Equal(1.0, Middle("eye_depth"), 3);

            runner.Sensors.Add(new SensorSpec { Name = "bare", Type = "depth", Object = world.Objects.Single(o => o.Link == "camera_link").Id, Offset = new Vec3(0, 0, 0.015), Params = new JsonObject { ["width"] = 320, ["height"] = 240, ["fov_deg"] = 60 } });
            Assert.Equal(0.05, Middle("bare"), 3);
        }

        [Fact]
        public void ABumperFeelsTheRobotsWeightAndSaysWhatItStandsOn()
        {
            var world = Scene(out _);
            var held = Still(world, "held", 0.1, 0.1, 0.1, -1, 0, "#FFFFFF", 0.5);
            using var runner = Run(world, 1.0);
            runner.Sensors.Add(new SensorSpec { Name = "nothing", Type = "contact", Object = held.Id });
            var r = Read(runner, "bumper");
            double weight = world.Objects.Where(o => o.Link != null).Sum(o => runner.Physics!.Scene.FindBody(o.Id)!.Mass) * G;
            _out.WriteLine($"ağırlık {weight:F3} N, okunan {(double)r["force"]![2]!:F3} N, {((JsonArray)r["contacts"]!).Count} değme");
            Assert.InRange(weight, 29.8, 30.1);   // 3.05 kg
            Assert.InRange((double)r["force"]![2]!, weight * 0.99, weight * 1.01);
            Assert.True((bool)r["touching"]!);
            Assert.All((JsonArray)r["contacts"]!, c =>
            {
                Assert.Equal("floor", (string?)c!["object"]);
                Assert.True((double)c["normal"]![2]! > 0.99);
                Assert.InRange((double)c["position"]![2]!, -0.002, 0.002);
            });
            var none = Read(runner, "nothing");
            Assert.False((bool)none["touching"]!);
            Assert.Empty((JsonArray)none["contacts"]!);
        }

        /// <summary>A sonar reads the nearest thing in its beam: the rod beside its axis, that a single ray goes past.</summary>
        [Fact]
        public void ASonarReadsTheNearestThingInItsBeam()
        {
            using var runner = Run(Scene(out _), 0.1);
            var r = Read(runner, "sonar");
            Assert.InRange((double)r["range"]!, 0.7 / Math.Cos(0.12) - 0.001, 0.7 / Math.Cos(0.12) + 0.001);   // the ray 0.12 rad to the left
            Assert.Equal("rod", runner.World.Find((string)r["hit_object"]!)!.Name);
        }

        /// <summary>A scanner of three planes: the lowest meets the floor where its height and its angle say.</summary>
        [Fact]
        public void AScannersPlanesAreAtTheAnglesItsDescriptionGives()
        {
            using var runner = Run(Scene(out _), 0.1);
            var r = Read(runner, "top");
            var ranges = ((JsonArray)r["ranges"]!).Select(x => x == null ? double.PositiveInfinity : (double)x).ToArray();
            Assert.Equal((3, 15), ((int)r["layers"]!, ranges.Length));
            Assert.Equal(0.4 / Math.Sin(0.2), ranges[0], 3);   // 40 cm up, 0.2 rad down, 1 rad to the right: the floor
            Assert.True(double.IsPositiveInfinity(ranges[5]) && double.IsPositiveInfinity(ranges[10]));   // level and up: nothing
        }

        /// <summary>Written for Gazebo and read back, the sensors are the same.</summary>
        [Fact]
        public void TheSensorsSurviveBeingWrittenAndReadBack()
        {
            var world = Scene(out _);
            var written = UrdfExport.Export(world, new ApproximateGeometry(world, PartLibrary.Default).GeometryOf);
            var sensors = new List<UrdfSensor>();
            var notes = new List<string>();
            foreach (var g in XDocument.Parse(written.Xml).Root!.Elements("gazebo")) sensors.AddRange(UrdfSensorReader.Read(g, "base_link", notes));
            Assert.Empty(notes);
            static string Say(string kind, string name, string topic, string info, string points, string frame, double rate, int n, int layers, double a0, double a1, double e0, double e1, double near, double far, int w, int h, double fov, bool sound) =>
                FormattableString.Invariant($"{kind} {name} {topic} {info} {points} {frame} {rate:0.###} {n}x{layers} {a0:0.###}..{a1:0.###} {e0:0.###}..{e1:0.###} {near:0.###}..{far:0.###} {w}x{h} {fov:0.####} {sound}");
            var before = world.Objects.Where(o => o.RobotSensors != null).SelectMany(o => o.RobotSensors!).Select(s => Say(s.Kind, s.Name, s.Topic, s.InfoTopic, s.Kind == "depth" ? "" : s.PointsTopic, s.Frame, s.Rate, s.Samples, s.Layers, s.MinAngle, s.MaxAngle, s.MinElevation, s.MaxElevation, s.MinRange, s.MaxRange, s.Width, s.Height, s.HorizontalFov, s.Sound));
            var after = sensors.Select(s => Say(s.Kind, s.Name, s.Topic, s.InfoTopic, s.Kind == "depth" ? "" : s.PointsTopic, s.Frame, s.Rate, s.Samples, s.Layers, s.MinAngle, s.MaxAngle, s.MinElevation, s.MaxElevation, s.MinRange, s.MaxRange, s.Width, s.Height, s.HorizontalFov, s.Sound));
            Assert.Equal(before.OrderBy(x => x, StringComparer.Ordinal), after.OrderBy(x => x, StringComparer.Ordinal));
        }

        /// <summary>Where a camera, a scanner and a bumper publish, as each way of writing it says.</summary>
        [Theory]
        [InlineData("<sensor type='camera' name='c'><topic>front</topic></sensor>", "camera front info camera_info points ")]
        [InlineData("<sensor type='camera' name='c'><topic>/head/front/image</topic></sensor>", "camera /head/front/image info /head/front/camera_info points ")]
        [InlineData("<sensor type='rgbd_camera' name='c'><topic>rs</topic></sensor>", "camera rs/image info rs/camera_info points |depth rs/depth_image info  points rs/points")]
        [InlineData("<sensor type='camera' name='c'><plugin name='p' filename='libgazebo_ros_camera.so'><robotNamespace>/bot</robotNamespace><cameraName>eye</cameraName><imageTopicName>img</imageTopicName></plugin></sensor>", "camera /bot/eye/img info /bot/eye/camera_info points ")]
        [InlineData("<sensor type='depth' name='c'><plugin name='p' filename='libgazebo_ros_camera.so'><ros><namespace>/bot</namespace><remapping>~/image_raw:=/pic</remapping></ros><camera_name>eye</camera_name></plugin></sensor>", "camera /pic info /bot/eye/camera_info points |depth /bot/eye/depth/image_raw info /bot/eye/depth/camera_info points /bot/eye/points")]
        [InlineData("<sensor type='contact' name='c'><plugin name='p' filename='libgazebo_ros_bumper.so'/></sensor>", "contact bumper_states info  points ")]
        [InlineData("<sensor type='contact' name='c'><plugin name='p' filename='libgazebo_ros_bumper.so'><robotNamespace>bot</robotNamespace><bumperTopicName>tip</bumperTopicName></plugin></sensor>", "contact /bot/tip info  points ")]
        [InlineData("<sensor type='ray' name='c'><plugin name='p' filename='libgazebo_ros_ray_sensor.so'><ros><remapping>~/out:=ir</remapping></ros><output_type>sensor_msgs/Range</output_type><radiation_type>infrared</radiation_type></plugin></sensor>", "range ir info  points ")]
        [InlineData("<sensor type='ray' name='c'><plugin name='p' filename='libgazebo_ros_velodyne_laser.so'><topicName>/velodyne_points</topicName></plugin></sensor>", "lidar  info  points /velodyne_points")]
        [InlineData("<sensor type='gpu_lidar' name='c'><topic>scan</topic><lidar><scan><vertical><samples>16</samples></vertical></scan></lidar></sensor>", "lidar scan info  points scan/points")]
        public void TopicsAreTheOnesTheDescriptionNames(string sensor, string expected)
        {
            var notes = new List<string>();
            var read = UrdfSensorReader.Read(XElement.Parse("<gazebo reference='l'>" + sensor.Replace('\'', '"') + "</gazebo>"), "l", notes);
            Assert.Equal(expected, string.Join("|", read.Select(s => $"{s.Kind} {s.Topic} info {s.InfoTopic} points {s.PointsTopic}")));
            Assert.Empty(notes);
        }

        /// <summary>A lens the model can't bend to is said, and a sensor there is none of yet too.</summary>
        [Fact]
        public void WhatIsLeftOutIsSaid()
        {
            var notes = new List<string>();
            var read = UrdfSensorReader.Read(XElement.Parse("""
                <gazebo reference="l"><sensor type="camera" name="a"><camera><distortion><k1>-0.2</k1><k2>0.03</k2><k3>0.01</k3></distortion></camera></sensor>
                <sensor type="camera" name="b"><camera><distortion><k1>-9</k1></distortion></camera></sensor><sensor type="force_torque" name="ft"/></gazebo>
                """), "l", notes).ToList();
            Assert.Equal(new[] { -0.2, 0.03, 0, 0 }, read[0].Lens);
            Assert.Null(read[1].Lens);
            Assert.Equal(new[] { "'a' kamerasının mercek bozulmasındaki k3 terimi alınmadı.", "'b' kamerasının mercek bozulması modelin sınırlarının dışında; düz mercek kullanıldı.", "'ft' (force_torque) algılayıcısı henüz yok; alınmadı." }, notes);
        }

        /// <summary>[api] The robot brought in through world.edit: sensor.list has its sensors, sensor.read leaves the pictures out unless asked.</summary>
        [Fact]
        public void TheApiListsAndReadsThem()
        {
            static JsonObject Send(ApiSession s, string method, JsonObject args) => JsonNode.Parse(s.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString())!)!.AsObject();
            string dir = Directory.CreateTempSubdirectory("rwsensor").FullName;
            try
            {
                string file = Path.Combine(dir, "bot.urdf");
                File.WriteAllText(file, Robot());
                using var s = new ApiSession();
                Assert.Null(Send(s, "world.load", new JsonObject { ["example"] = "empty", ["firmware"] = false })["error"]);
                var edited = Send(s, "world.edit", new JsonObject { ["ops"] = new JsonArray(new JsonObject { ["op"] = "add_urdf", ["path"] = file }, new JsonObject { ["op"] = "add_urdf", ["path"] = file, ["position"] = new JsonArray(0, 1, 0) }) });
                Assert.True(edited["error"] == null, edited.ToJsonString());
                var names = ((JsonArray)Send(s, "sensor.list", new JsonObject())["result"]!).Select(x => (string)x!["name"]!).ToArray();
                foreach (string name in new[] { "bumper", "eye", "eye_depth", "imu", "sonar", "top", "bumper_2", "eye_2", "eye_depth_2", "imu_2", "sonar_2", "top_2" }) Assert.Contains(name, names);   // the second robot's take a number
                var all = Send(s, "sensor.read", new JsonObject())["result"]!.AsObject().Select(x => x.Key).ToArray();
                Assert.Contains("bumper", all);
                Assert.DoesNotContain("eye", all);
                Assert.DoesNotContain("eye_depth", all);
                Assert.Equal(320 * 240 * 3, Convert.FromBase64String((string)Send(s, "sensor.read", new JsonObject { ["name"] = "eye" })["result"]!["data"]!).Length);
                Assert.Equal("invalid_param", (string?)Send(s, "sensor.add", new JsonObject { ["type"] = "contact" })["error"]!["data"]!["reason"]);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// [urdf-govde] A robot whose root is an empty frame, its chassis fixed to it and its wheels jointed to it: the wheels
        /// turn on the chassis, not on the ground, and a second part fixed to the root is fastened to the first.
        /// </summary>
        [Fact]
        public void AnEmptyRootsWheelsTurnOnTheChassis()
        {
            static WorldDocument Import(string body, out UrdfImportResult r)
            {
                var world = new WorldDocument();
                r = UrdfImport.AddToWorld(UrdfRobot.Parse(XDocument.Parse("<robot name=\"r\">" + body + "</robot>")), ".", world, new UrdfImportOptions());
                return world;
            }

            string wheel = Link("left_wheel", "0.1 0.02 0.1", 0.2) + "<joint name=\"w\" type=\"continuous\"><parent link=\"base_link\"/><child link=\"left_wheel\"/><origin xyz=\"0 0.13 0.05\"/><axis xyz=\"0 1 0\"/></joint>";
            var world = Import("<link name=\"base_link\"/>" + Link("chassis", "0.3 0.2 0.05", 2) + Fixed("c", "base_link", "chassis", "0 0 0.08") + Link("battery", "0.1 0.05 0.03", 0.5) + Fixed("b", "base_link", "battery", "0 0 0.12") + wheel, out _);
            string Name(string? id) => id == null ? "ground" : world.Find(id)!.Name;
            Assert.Equal(new[] { "battery on chassis", "left_wheel on chassis" }, world.Joints.Select(j => $"{Name(j.ObjectA)} on {Name(j.ObjectB)}").OrderBy(x => x));

            // a base whose mesh file is not there still carries the robot and its weight
            world = Import("<link name=\"base_footprint\"/><link name=\"base_link\"><inertial><mass value=\"4\"/><inertia ixx=\"0.1\" iyy=\"0.1\" izz=\"0.1\" ixy=\"0\" ixz=\"0\" iyz=\"0\"/></inertial><visual><geometry><mesh filename=\"package://none/base.stl\"/></geometry></visual></link>" +
                Fixed("f", "base_footprint", "base_link", "0 0 0.1") + wheel, out var r);
            Assert.Equal("left_wheel on base_link", world.Joints.Select(j => $"{Name(j.ObjectA)} on {Name(j.ObjectB)}").Single());
            Assert.Equal(4.0, world.Objects.Single(o => o.Name == "base_link").MassKg ?? 0, 6);
            Assert.Contains(r.Notes, n => n.Contains("base.stl"));
        }

        /// <summary>The same readings as ROS messages, on the topics the description names.</summary>
        [Fact]
        public async Task RosHasThePicturesTheDistancesAndTheTouches()
        {
            using var server = new RosBridgeTests.FakeRosbridge();
            var world = Scene(out _);
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            using var ros = new RosBridgeClient(new Uri($"ws://localhost:{server.Port}/"));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            var link = new RosWorldLink(ros, world, runner.Physics!) { CameraShare = 1 };
            link.AttachRunner(runner);
            while (runner.Time < 1.0 - 1e-6)
            {
                runner.Step(0.01);
                link.Step(runner.Time);
            }

            var waited = System.Diagnostics.Stopwatch.StartNew();
            int Came(string topic) => server.Got.Count(x => (string?)x["op"] == "publish" && (string?)x["topic"] == topic);
            while (link.SensorTopics.Any(t => Came(t.Topic) < t.Sent) && waited.Elapsed.TotalSeconds < 60) await Task.Delay(20);
            // (failed once in a full run, after the whole minute, with three pictures of five: what became of the others was not told)
            Assert.True(link.SensorTopics.All(t => Came(t.Topic) >= t.Sent), $"connected {ros.Connected}, {ros.Failure?.English ?? "no failure"}, left out {ros.Dropped}, broken {server.Broken ?? "none"}: " +
                string.Join(", ", link.SensorTopics.Select(t => $"{t.Topic} {Came(t.Topic)} of {t.Sent}")));
            var ops = server.Got.ToList();
            string Type(string topic) => (string?)ops.FirstOrDefault(x => (string?)x["op"] == "advertise" && (string?)x["topic"] == topic)?["type"] ?? "none";
            List<JsonNode> Of(string topic) => ops.Where(x => (string?)x["op"] == "publish" && (string?)x["topic"] == topic).Select(x => x["msg"]!).ToList();

            var picture = Of("/eye/rgb/image_raw");
            Assert.InRange(picture.Count, 5, 6);   // 5 Hz for a second
            Assert.Equal(("sensor_msgs/msg/Image", "rgb8", 320 * 3, "eye_optical_frame"), (Type("/eye/rgb/image_raw"), (string?)picture[^1]["encoding"], (int)picture[^1]["step"]!, (string?)picture[^1]["header"]!["frame_id"]));
            Assert.Equal(320 * 240 * 3, Convert.FromBase64String((string)picture[^1]["data"]!).Length);
            var info = Of("/eye/rgb/camera_info")[^1];
            double fx = (double)info["k"]![0]!, cx = (double)info["k"]![2]!;
            Assert.Equal(160 / Math.Tan(Math.PI / 6), fx, 3);
            Assert.Equal((9, 12, 5), (((JsonArray)info["k"]!).Count, ((JsonArray)info["p"]!).Count, ((JsonArray)info["d"]!).Count));

            Assert.Equal("32FC1", (string?)Of("/eye/depth/image_raw")[^1]["encoding"]);
            var cloud = Of("/eye/depth/points")[^1];
            var points = new float[320 * 240 * 3];
            Buffer.BlockCopy(Convert.FromBase64String((string)cloud["data"]!), 0, points, 0, points.Length * 4);
            int at = (120 * 320 + 76) * 3;   // on the pillar's face: a metre ahead, to the left (x right, y down, z forward)
            Assert.Equal(("sensor_msgs/msg/PointCloud2", 320, 240, 12), (Type("/eye/depth/points"), (int)cloud["width"]!, (int)cloud["height"]!, (int)cloud["point_step"]!));
            Assert.Equal(1.0, points[at + 2], 3);
            Assert.Equal((76 - cx) / fx, points[at], 3);

            var sonar = Of("/sonar")[^1];
            Assert.Equal(("sensor_msgs/msg/Range", 0, 0.5), (Type("/sonar"), (int)sonar["radiation_type"]!, (double)sonar["field_of_view"]!));
            Assert.InRange((double)sonar["range"]!, 0.704, 0.707);

            var touched = Of("/bumper");
            Assert.InRange(touched.Count, 49, 51);
            Assert.Equal(("gazebo_msgs/msg/ContactsState", "world"), (Type("/bumper"), (string?)touched[^1]["header"]!["frame_id"]));
            var states = (JsonArray)touched[^1]["states"]!;
            Assert.InRange(states.Sum(s => (double)s!["total_wrench"]!["force"]!["z"]!), 3.05 * G * 0.99, 3.05 * G * 1.01);
            Assert.All(states, s => Assert.Equal(("base_link", "floor"), ((string?)s!["collision1_name"], (string?)s["collision2_name"])));

            var layers = Of("/scan/points")[^1];
            Assert.Equal((5, 3), ((int)layers["width"]!, (int)layers["height"]!));
            var seen = new float[45];
            Buffer.BlockCopy(Convert.FromBase64String((string)layers["data"]!), 0, seen, 0, 180);
            Assert.Equal(-0.4, seen[2], 2);   // the lowest plane's first ray ends on the floor, 40 cm under the scanner
            Assert.True(((JsonArray)Of("/scan")[^1]["ranges"]!).All(x => (double)x! > 10));   // the level plane passes over everything
        }

        /// <summary>A scanner on ROS sees the walls round a floor, and none where the floor has no end.</summary>
        [Theory]
        [InlineData(false, 2.0)]
        [InlineData(true, 11.0)]
        public async Task AnEndlessFloorHasNoWallsToScan(bool endless, double ahead)
        {
            using var server = new RosBridgeTests.FakeRosbridge();
            var world = Scene(out _);
            (world.Environment.Walls, world.Environment.Endless, world.Environment.Width, world.Environment.Depth, world.Environment.WallHeight) = (true, endless, 4, 4, 1);
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            using var ros = new RosBridgeClient(new Uri($"ws://localhost:{server.Port}/"));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            var link = new RosWorldLink(ros, world, runner.Physics!);
            for (int i = 0; i < 20; i++)
            {
                runner.Step(0.01);
                link.Step(runner.Time);
            }

            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (!server.Got.Any(x => (string?)x["op"] == "publish" && (string?)x["topic"] == "/scan") && waited.Elapsed.TotalSeconds < 30) await Task.Delay(20);
            var scan = server.Got.Last(x => (string?)x["op"] == "publish" && (string?)x["topic"] == "/scan")["msg"]!;
            Assert.Equal(ahead, (double)scan["ranges"]![2]!, 2);   // the middle ray of five, straight ahead
        }

        /// <summary>Drawing takes at most its share of the clock: a picture due before its turn is left out, and the simulation goes on.</summary>
        [Fact]
        public async Task CamerasTakeOnlyTheirShareOfTheClock()
        {
            using var server = new RosBridgeTests.FakeRosbridge();
            var world = Scene(out _);
            using var runner = new WorldRunner(world, new RunnerOptions { Firmware = false });
            using var ros = new RosBridgeClient(new Uri($"ws://localhost:{server.Port}/"));
            await ros.ConnectAsync(TimeSpan.FromSeconds(60));
            var link = new RosWorldLink(ros, world, runner.Physics!) { CameraShare = 0.25 };
            link.AttachRunner(runner);
            long Sent() => link.SensorTopics.Where(t => t.Kind is "camera" or "depth").Sum(t => t.Sent);
            // a clock on which a step takes 0.01 s and a picture 0.1 s
            double steps = 0;
            link.Clock = () => steps + 0.1 * Sent();
            for (int i = 0; i < 400; i++)
            {
                runner.Step(0.01);
                steps += 0.01;
                link.Step(runner.Time);
            }

            _out.WriteLine($"{Sent()} görüntü, saat {link.Clock():F1} s");
            Assert.InRange(Sent() * 0.1 / link.Clock(), 0.2, 0.26);   // two cameras at 5 Hz would take half of it
            Assert.InRange(link.SensorTopics.Where(t => t.Kind is "camera" or "depth").Select(t => t.Sent).Max() - link.SensorTopics.Where(t => t.Kind is "camera" or "depth").Select(t => t.Sent).Min(), 0, 1);   // in turns
        }
    }
}
