using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [ros] A sensor a robot description declares for the simulator (<c>&lt;gazebo reference="link"&gt;&lt;sensor …&gt;</c>, as
    /// Gazebo classic and Gazebo Sim read them): a laser scanner (<c>ray</c>, <c>gpu_ray</c>, <c>lidar</c>, <c>gpu_lidar</c>),
    /// an IMU, a camera (<c>camera</c>, <c>wideanglecamera</c>), a depth camera (<c>depth</c>, <c>depth_camera</c>; with its
    /// colour picture <c>rgbd</c>, <c>rgbd_camera</c>, or a ROS plugin that publishes both), a contact sensor (<c>contact</c>,
    /// <c>bumper</c>) or a distance sensor (a <c>ray</c> whose ROS plugin publishes a <c>sensor_msgs/Range</c>), with its rate,
    /// its pose on the link, its scan or picture, its range, its noise and the ROS topics it publishes on.
    /// </summary>
    public sealed class UrdfSensor
    {
        /// <summary>"lidar", "imu", "camera", "depth", "range" or "contact".</summary>
        public string Kind { get; set; } = "lidar";

        public string Name { get; set; } = string.Empty;

        /// <summary>The link it rides on (the gazebo element's reference).</summary>
        public string Link { get; set; } = string.Empty;

        /// <summary>Where it sits on the link (the sensor's <c>&lt;pose&gt;</c>: x y z roll pitch yaw).</summary>
        public UrdfPose Pose { get; set; } = UrdfPose.Identity;

        public double Rate { get; set; } = 10;

        /// <summary>The topic (relative, e.g. "scan") and the frame the messages carry (the link unless the plugin names one).</summary>
        public string Topic { get; set; } = string.Empty;

        public string Frame { get; set; } = string.Empty;

        // Laser scanner: horizontal rays from MinAngle to MaxAngle (rad, counter-clockwise), returns MinRange…MaxRange (m).
        public int Samples { get; set; } = 360;

        public double MinAngle { get; set; } = -Math.PI;

        public double MaxAngle { get; set; } = Math.PI;

        public double MinRange { get; set; } = 0.1;

        public double MaxRange { get; set; } = 10;

        /// <summary>Gaussian noise (σ): range (m) for a scanner, angular rate (rad/s) for an IMU.</summary>
        public double Noise { get; set; }

        /// <summary>An IMU's linear acceleration noise (σ, m/s²).</summary>
        public double AccelNoise { get; set; }

        /// <summary>[robot-algilayici] A scanner's planes, from MinElevation to MaxElevation (rad, up from its x–y plane); 1: the plane alone.</summary>
        public int Layers { get; set; } = 1;

        public double MinElevation { get; set; }

        public double MaxElevation { get; set; }

        /// <summary>
        /// [robot-algilayici] A camera's or a depth camera's picture in pixels, its horizontal field of view (rad) and its lens's
        /// k1, k2, p1, p2 (null: none); MinRange and MaxRange are the nearest and the farthest it sees. Its <see cref="Noise"/>
        /// is a colour's, of 1, or a depth's, in metres.
        /// </summary>
        public int Width { get; set; } = 640;

        public int Height { get; set; } = 480;

        public double HorizontalFov { get; set; } = 1.047;

        public double[]? Lens { get; set; }

        /// <summary>[robot-algilayici] The topics a camera's calibration and a depth camera's or a scanner's points go to; empty: not published.</summary>
        public string InfoTopic { get; set; } = string.Empty;

        public string PointsTopic { get; set; } = string.Empty;

        /// <summary>[robot-algilayici] A distance sensor that hears an echo (ROS's ULTRASOUND); false: it sees light come back (INFRARED).</summary>
        public bool Sound { get; set; }
    }

    public static class UrdfSensorReader
    {
        private static readonly string[] Scanners = { "ray", "gpu_ray", "lidar", "gpu_lidar" };
        private static readonly string[] Cameras = { "camera", "wideanglecamera", "wide_angle_camera", "depth", "depth_camera", "rgbd", "rgbd_camera" };

        /// <summary>The sensors in one <c>&lt;gazebo&gt;</c> element; <paramref name="rootLink"/> for one with no reference.</summary>
        public static IEnumerable<UrdfSensor> Read(XElement gazebo, string rootLink, List<string> notes)
        {
            string link = (string?)gazebo.Attribute("reference") ?? rootLink;
            foreach (var s in gazebo.Elements().Where(e => e.Name.LocalName == "sensor"))
            {
                string type = ((string?)s.Attribute("type") ?? string.Empty).Trim().ToLowerInvariant();
                string name = (string?)s.Attribute("name") ?? type;
                if (Cameras.Contains(type) || type is "contact" or "bumper")
                {
                    foreach (var seen in type is "contact" or "bumper" ? new[] { Contact(s, name, link) } : Camera(s, name, link, type, notes)) yield return seen;
                    continue;
                }

                bool scanner = Scanners.Contains(type);
                if (!scanner && type != "imu")
                {
                    notes.Add($"'{name}' ({type}) algılayıcısı henüz yok; alınmadı.");
                    continue;
                }

                var sensor = new UrdfSensor
                {
                    Kind = scanner ? "lidar" : "imu",
                    Name = name,
                    Link = link,
                    Pose = SdfPose(Text(s, "pose")),
                    Rate = Positive(Number(Text(s, "update_rate")), scanner ? 10 : 100),
                    Frame = link
                };

                if (scanner)
                {
                    var ray = Child(s, "ray") ?? Child(s, "lidar");
                    var horizontal = Child(Child(ray, "scan"), "horizontal");
                    sensor.Samples = (int)Math.Max(1, Math.Min(100000, Positive(Number(Text(horizontal, "samples")), 360)));
                    sensor.MinAngle = Finite(Number(Text(horizontal, "min_angle")), -Math.PI);
                    sensor.MaxAngle = Finite(Number(Text(horizontal, "max_angle")), Math.PI);
                    var range = Child(ray, "range");
                    sensor.MinRange = Positive(Number(Text(range, "min")), 0.1);
                    sensor.MaxRange = Positive(Number(Text(range, "max")), 10);
                    sensor.Noise = Math.Max(0, Finite(Number(Text(Child(ray, "noise"), "stddev")), 0));
                    if (Child(Child(ray, "scan"), "vertical") is { } vertical && Number(Text(vertical, "samples")) > 1)
                    {
                        // [robot-algilayici] its planes: the one nearest the horizon as the scan, all of them as points
                        sensor.Layers = (int)Math.Min(1024, Number(Text(vertical, "samples")));
                        sensor.MinElevation = Finite(Number(Text(vertical, "min_angle")), 0);
                        sensor.MaxElevation = Finite(Number(Text(vertical, "max_angle")), 0);
                    }
                }
                else
                {
                    var imu = Child(s, "imu");
                    sensor.Noise = AxisNoise(Child(imu, "angular_velocity"));
                    sensor.AccelNoise = AxisNoise(Child(imu, "linear_acceleration"));
                }

                // The topic: Gazebo Sim's <topic>, a ROS 2 plugin's "~/out:=scan" remapping, or a ROS 1 plugin's <topicName>.
                string? topic = Text(s, "topic");
                string? frame = Text(s, "gz_frame_id");
                foreach (var plugin in s.Elements().Where(e => e.Name.LocalName == "plugin"))
                {
                    foreach (var remap in plugin.Descendants().Where(e => e.Name.LocalName == "remapping"))
                    {
                        var parts = remap.Value.Split(new[] { ":=" }, StringSplitOptions.None);
                        if (parts.Length == 2 && parts[0].Trim() == "~/out") topic = Under(plugin, parts[1].Trim());
                    }

                    if (Text(plugin, "topicName") is { } named) topic = Under(plugin, named);
                    frame = Text(plugin, "frame_name") ?? Text(plugin, "frameName") ?? frame;
                }

                sensor.Topic = string.IsNullOrWhiteSpace(topic) ? (scanner ? "scan" : "imu") : topic!.Trim();
                if (scanner) Published(s, sensor, given: !string.IsNullOrWhiteSpace(topic));
                if (!string.IsNullOrWhiteSpace(frame)) sensor.Frame = frame!.Trim();
                yield return sensor;
            }
        }

        // ---------------------------------------------------------------- [robot-algilayici] cameras, contacts

        /// <summary>
        /// What a scanner's ROS plugin publishes: its scan; its points alone (a 3D lidar's plugin, or a ROS 2 one told so); or the
        /// nearest distance in its beam (a sonar, an infrared sensor: <c>sensor_msgs/Range</c>).
        /// </summary>
        private static void Published(XElement s, UrdfSensor sensor, bool given)
        {
            foreach (var plugin in s.Elements().Where(e => e.Name.LocalName == "plugin"))
            {
                string file = ((string?)plugin.Attribute("filename") ?? string.Empty).ToLowerInvariant(), says = Text(plugin, "output_type") ?? string.Empty;
                if (says.EndsWith("/Range", StringComparison.Ordinal) || file.Contains("ros_range") || file.Contains("ros_sonar") || file.Contains("ros_ir"))
                {
                    sensor.Kind = "range";
                    if (!given) sensor.Topic = "range";
                    sensor.Sound = !((Text(plugin, "radiation") ?? Text(plugin, "radiation_type") ?? "ultrasound").Trim().StartsWith("infra", StringComparison.OrdinalIgnoreCase));
                    sensor.HorizontalFov = Positive(Number(Text(plugin, "fov")), Math.Max(0, sensor.MaxAngle - sensor.MinAngle));
                    if (sensor.Noise == 0) sensor.Noise = Math.Max(0, Finite(Number(Text(plugin, "gaussianNoise")), 0));
                    if (Text(s, "update_rate") == null) sensor.Rate = Positive(Number(Text(plugin, "updateRate")), sensor.Rate);
                    return;
                }

                if (says.IndexOf("PointCloud", StringComparison.Ordinal) >= 0 || file.Contains("velodyne") || file.Contains("block_laser"))
                {
                    (sensor.PointsTopic, sensor.Topic) = (given ? sensor.Topic : "points", string.Empty);
                    return;
                }
            }

            if (sensor.Layers > 1) sensor.PointsTopic = sensor.Topic + "/points";
        }

        /// <summary>A camera's or a depth camera's picture, or both of an RGB-D one: size, field of view, clip, lens, noise, topics.</summary>
        private static IEnumerable<UrdfSensor> Camera(XElement s, string name, string link, string type, List<string> notes)
        {
            var camera = Child(s, "camera");
            var plugin = s.Elements().Where(e => e.Name.LocalName == "plugin").FirstOrDefault(p => Topics.Any(t => Text(p, t) != null) || p.Descendants().Any(e => e.Name.LocalName == "remapping"))
                ?? s.Elements().FirstOrDefault(e => e.Name.LocalName == "plugin");
            var image = Child(camera, "image");
            var clip = Child(camera, "clip");
            var depthClip = Child(Child(camera, "depth_camera"), "clip");
            string file = ((string?)plugin?.Attribute("filename") ?? string.Empty).ToLowerInvariant();
            bool depth = type is "rgbd" or "rgbd_camera" or "depth" or "depth_camera";
            // Gazebo classic's depth camera plugins publish its colour picture beside the depth
            bool both = depth && (type is "rgbd" or "rgbd_camera" || file.Contains("kinect") || file.Contains("ros_depth_camera") || file.Contains("ros_camera"));

            var lens = new double[4];
            double k3 = 0;
            void Bend(XElement? of, params string[] names)
            {
                if (of == null) return;
                for (int i = 0; i < 4; i++) lens[i] = Finite(Number(Text(of, names[i])), lens[i]);
                k3 = Finite(Number(Text(of, names[4])), k3);
            }

            Bend(Child(camera, "distortion"), "k1", "k2", "p1", "p2", "k3");
            if (lens.All(x => x == 0)) Bend(plugin, "distortionK1", "distortionK2", "distortionT1", "distortionT2", "distortionK3");
            if (Math.Abs(lens[0]) > 1 || Math.Abs(lens[1]) > 1 || Math.Abs(lens[2]) > 0.1 || Math.Abs(lens[3]) > 0.1)
            {
                notes.Add($"'{name}' kamerasının mercek bozulması modelin sınırlarının dışında; düz mercek kullanıldı.");
                lens = new double[4];
                k3 = 0;
            }

            if (k3 != 0) notes.Add($"'{name}' kamerasının mercek bozulmasındaki k3 terimi alınmadı.");

            UrdfSensor Picture(string kind, string called)
            {
                bool far = kind == "depth" && depthClip != null;
                double near = Positive(Number(Text(far ? depthClip : clip, "near")), 0.1);
                return new UrdfSensor
                {
                    Kind = kind,
                    Name = called,
                    Link = link,
                    Pose = Then(SdfPose(Text(s, "pose")), SdfPose(Text(camera, "pose"))),
                    Rate = Positive(Number(Text(s, "update_rate")), Positive(Number(Text(plugin, "updateRate")), 30)),
                    Width = Pixels(Text(image, "width"), 640),
                    Height = Pixels(Text(image, "height"), 480),
                    HorizontalFov = Math.Max(0.01, Math.Min(3.1, Positive(Number(Text(camera, "horizontal_fov")), 1.047))),
                    MinRange = near,
                    MaxRange = Math.Max(near * 1.001, Positive(Number(Text(far ? depthClip : clip, "far")), 100)),
                    Lens = lens.Any(x => x != 0) ? lens : null,
                    Noise = kind == "camera" ? Math.Max(0, Finite(Number(Text(Child(camera, "noise"), "stddev")), 0)) : 0,
                    Frame = Text(plugin, "frameName") ?? Text(plugin, "frame_name") ?? Text(camera, "optical_frame_id") ?? Text(s, "gz_frame_id") ?? link
                };
            }

            // Where it publishes: Gazebo Sim's <topic>; a ROS 1 plugin's <cameraName> and <imageTopicName>; a ROS 2 plugin's
            // <camera_name> and remappings.
            string? own = Text(s, "topic") ?? Text(camera, "topic");
            string of = Text(plugin, "cameraName") ?? Text(plugin, "camera_name") ?? Slug(name);
            string root = SpaceOf(plugin);
            var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var remap in plugin?.Descendants().Where(e => e.Name.LocalName == "remapping") ?? Enumerable.Empty<XElement>())
            {
                var parts = remap.Value.Split(new[] { ":=" }, StringSplitOptions.None);
                if (parts.Length != 2) continue;
                string from = parts[0].Trim();
                if (from.StartsWith("~/", StringComparison.Ordinal)) from = from.Substring(2);
                if (from.StartsWith(of + "/", StringComparison.Ordinal)) from = from.Substring(of.Length + 1);
                renamed[from] = parts[1].Trim();
            }

            string At(string? given, string fallback)
            {
                string t = given ?? fallback;
                if (given == null && renamed.TryGetValue(fallback, out var other)) return other;
                return t.StartsWith("/", StringComparison.Ordinal) ? t : root + of.Trim('/') + "/" + t;
            }

            bool sim = !string.IsNullOrWhiteSpace(own);   // Gazebo Sim's
            string parent = sim && own!.Trim().LastIndexOf('/') is var cut && cut > 0 ? own.Trim().Substring(0, cut) + "/" : string.Empty;
            if (!depth || both)
            {
                var c = Picture("camera", name);
                c.Topic = sim ? own!.Trim() + (both ? "/image" : string.Empty) : At(Text(plugin, "imageTopicName"), "image_raw");
                c.InfoTopic = sim ? both ? own!.Trim() + "/camera_info" : Text(camera, "camera_info_topic") ?? parent + "camera_info" : At(Text(plugin, "cameraInfoTopicName"), "camera_info");
                yield return c;
            }

            if (depth)
            {
                var d = Picture("depth", both ? name + "_depth" : name);
                d.Topic = sim ? own!.Trim() + (both ? "/depth_image" : string.Empty) : At(Text(plugin, "depthImageTopicName"), "depth/image_raw");
                d.InfoTopic = both && sim ? string.Empty : sim ? Text(camera, "camera_info_topic") ?? parent + "camera_info"
                    : At(Text(plugin, "depthImageCameraInfoTopicName") ?? (Text(plugin, "cameraInfoTopicName") is { } info && info.IndexOf("depth", StringComparison.Ordinal) >= 0 ? info : null), "depth/camera_info");
                d.PointsTopic = sim ? own!.Trim() + "/points" : At(Text(plugin, "pointCloudTopicName"), "points");
                yield return d;
            }
        }

        /// <summary>The namespace a ROS plugin publishes in ("/robot/"), or nothing.</summary>
        private static string SpaceOf(XElement? plugin)
        {
            string space = (Text(plugin, "robotNamespace") ?? Text(Child(plugin, "ros"), "namespace") ?? string.Empty).Trim().Trim('/');
            return space.Length == 0 ? string.Empty : "/" + space + "/";
        }

        private static string Under(XElement plugin, string topic) =>
            topic.Trim() is var t && t.StartsWith("/", StringComparison.Ordinal) ? t : SpaceOf(plugin) + t;

        private static readonly string[] Topics = { "imageTopicName", "depthImageTopicName", "cameraName", "camera_name" };

        /// <summary>A contact sensor: the part's own touches, on its bumper topic.</summary>
        private static UrdfSensor Contact(XElement s, string name, string link)
        {
            string? topic = Text(s, "topic") ?? Text(Child(s, "contact"), "topic"), frame = Text(s, "gz_frame_id");
            double rate = Number(Text(s, "update_rate"));
            foreach (var plugin in s.Elements().Where(e => e.Name.LocalName == "plugin"))
            {
                if (Text(plugin, "bumperTopicName") is { } named && named != "__default_topic__") topic = Under(plugin, named);
                frame = Text(plugin, "frameName") ?? Text(plugin, "frame_name") ?? frame;
                if (!(rate > 0)) rate = Number(Text(plugin, "updateRate"));
                foreach (var remap in plugin.Descendants().Where(e => e.Name.LocalName == "remapping"))
                {
                    var parts = remap.Value.Split(new[] { ":=" }, StringSplitOptions.None);
                    if (parts.Length == 2 && parts[0].Trim() is "~/out" or "bumper_states" or "~/bumper_states") topic = Under(plugin, parts[1].Trim());
                }
            }

            return new UrdfSensor
            {
                Kind = "contact", Name = name, Link = link, Pose = SdfPose(Text(s, "pose")), Rate = Positive(rate, 100),
                Topic = string.IsNullOrWhiteSpace(topic) ? "bumper_states" : topic!.Trim(), Frame = string.IsNullOrWhiteSpace(frame) ? link : frame!.Trim()
            };
        }

        private static int Pixels(string? text, int fallback) => (int)Math.Max(1, Math.Min(8192, Positive(Number(text), fallback)));

        private static string Slug(string name) => Ros.RosWorldLink.RosSlug(name);

        private static UrdfPose Then(UrdfPose a, UrdfPose b)
        {
            var t = a.ToTransform() * b.ToTransform();
            var (roll, pitch, yaw) = t.Q.ToEuler();
            return new UrdfPose(t.P, new Vec3(roll, pitch, yaw));
        }

        /// <summary>The largest per-axis σ of an IMU's <c>&lt;x&gt;&lt;noise&gt;&lt;stddev&gt;</c> (Gazebo gives one per axis).</summary>
        private static double AxisNoise(XElement? quantity)
        {
            if (quantity == null) return 0;
            double sigma = 0;
            foreach (var axis in quantity.Elements())
                sigma = Math.Max(sigma, Finite(Number(Text(Child(axis, "noise"), "stddev")), 0));
            return sigma;
        }

        private static XElement? Child(XElement? e, string name) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == name);

        private static string? Text(XElement? e, string name) => Child(e, name)?.Value.Trim();

        private static double Number(string? text) =>
            text != null && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : double.NaN;

        private static double Positive(double v, double fallback) => v > 0 && !double.IsInfinity(v) ? v : fallback;

        private static double Finite(double v, double fallback) => double.IsNaN(v) || double.IsInfinity(v) ? fallback : v;

        /// <summary>SDF's "x y z roll pitch yaw".</summary>
        private static UrdfPose SdfPose(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return UrdfPose.Identity;
            var n = text!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Number).ToArray();
            if (n.Length < 6 || n.Any(double.IsNaN)) return UrdfPose.Identity;
            return new UrdfPose(new Vec3(n[0], n[1], n[2]), new Vec3(n[3], n[4], n[5]));
        }
    }
}
