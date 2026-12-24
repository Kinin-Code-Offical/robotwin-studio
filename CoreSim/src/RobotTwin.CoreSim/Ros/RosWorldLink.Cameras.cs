using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Ros
{
    /// <summary>
    /// [robot-algilayici] The cameras, depth cameras and contact sensors a robot description declares, on ROS: the run's own
    /// sensors of those names, published on the topics the description gives them: <c>sensor_msgs/Image</c> with its
    /// <c>sensor_msgs/CameraInfo</c>, a depth camera's <c>sensor_msgs/PointCloud2</c> where the description asks for one, and
    /// <c>gazebo_msgs/ContactsState</c>.
    /// </summary>
    public sealed partial class RosWorldLink
    {
        private sealed class ReadRun
        {
            public ISimSensor Sensor = null!;
            public RobotSensor Spec = null!;
            public string Topic = string.Empty, Info = string.Empty, Points = string.Empty, Frame = string.Empty;
            public double Last = double.NegativeInfinity;
            public long Sent;

            public bool Draws => Spec.Kind is "camera" or "depth";

            public bool Due(double time) => time - Last >= 1 / Math.Max(0.1, Spec.Rate) - 1e-9;
        }

        private readonly List<ReadRun> _read = new List<ReadRun>();
        private static readonly Stopwatch Wall = Stopwatch.StartNew();
        private double _drawAgain;
        private SimRunner? _runner;

        /// <summary>
        /// The most of the clock the robot's cameras take together: drawing a picture is this computer's work, and after one
        /// that took c seconds the next waits until c is this share of the time gone by. A picture whose time came meanwhile is
        /// left out; the simulation does not slow down for it. 1: every picture at its rate.
        /// </summary>
        public double CameraShare { get; set; } = 0.25;

        /// <summary>The wall clock, in seconds (a test puts its own).</summary>
        internal Func<double> Clock { get; set; } = () => Wall.Elapsed.TotalSeconds;

        /// <summary>The run whose sensors these are: without one the cameras and contact sensors are not published.</summary>
        public void AttachRunner(SimRunner? runner)
        {
            _runner = runner;
            _read.Clear();
            if (runner == null) return;
            foreach (var part in _world.Objects.Where(o => o.RobotSensors is { Count: > 0 }))
            {
                string ns = NamespaceOf(part);
                foreach (var s in part.RobotSensors!.Where(s => s.Kind is "camera" or "depth" or "range" or "contact"))
                {
                    if (runner.Sensors.All.FirstOrDefault(x => x is MountedSensor m && ReferenceEquals(m.Spec.Declared, s)) is not { } sensor) continue;
                    var run = new ReadRun { Sensor = sensor, Spec = s, Topic = Full(ns, s.Topic), Info = Full(ns, s.InfoTopic), Points = Full(ns, s.PointsTopic), Frame = FrameOf(ns, part, s) };
                    _ros.Advertise(run.Topic, s.Kind switch { "contact" => "gazebo_msgs/msg/ContactsState", "range" => "sensor_msgs/msg/Range", _ => "sensor_msgs/msg/Image" });
                    if (run.Info.Length > 0) _ros.Advertise(run.Info, "sensor_msgs/msg/CameraInfo");
                    if (run.Points.Length > 0) _ros.Advertise(run.Points, "sensor_msgs/msg/PointCloud2");
                    _read.Add(run);
                }
            }
        }

        private void StepReadSensors(double time)
        {
            if (_read.Count == 0 || !_ros.Connected) return;
            foreach (var run in _read)
            {
                if (run.Draws || !run.Due(time)) continue;
                run.Last = time;
                _ros.Publish(run.Topic, run.Spec.Kind == "range" ? Range(run, time) : ContactsState(run, time));
                run.Sent++;
            }

            while (Clock() >= _drawAgain && _read.Where(r => r.Draws && r.Due(time)).OrderBy(r => r.Last).FirstOrDefault() is { } next)
            {
                double began = Clock();
                next.Last = time;
                PublishPicture(next, time);
                double now = Clock();
                _drawAgain = now + (now - began) * (1 / Math.Max(0.01, Math.Min(1, CameraShare)) - 1);
            }
        }

        private void PublishPicture(ReadRun run, double time)
        {
            var r = run.Sensor.Read();
            if (!J.Bool(r, "valid", true) || !(r["data"] is JsonValue data)) return;
            JsonObject Header() => new JsonObject { ["stamp"] = Stamp(time), ["frame_id"] = run.Frame };
            int w = (int)r["width"]!, h = (int)r["height"]!;
            string bytes = data.GetValue<string>(), encoding = (string)r["encoding"]!;
            _ros.Publish(run.Topic, new JsonObject
            {
                ["header"] = Header(), ["height"] = h, ["width"] = w, ["encoding"] = encoding, ["is_bigendian"] = 0, ["step"] = (int)r["step"]!, ["data"] = bytes
            });
            run.Sent++;
            double fx = (double)r["fx"]!, fy = (double)r["fy"]!, cx = (double)r["cx"]!, cy = (double)r["cy"]!;
            var lens = run.Spec.Lens is { Length: 4 } l ? l : new double[4];
            if (run.Info.Length > 0)
            {
                _ros.Publish(run.Info, new JsonObject
                {
                    ["header"] = Header(), ["height"] = h, ["width"] = w, ["distortion_model"] = "plumb_bob",
                    ["d"] = new JsonArray(lens[0], lens[1], lens[2], lens[3], 0.0),
                    ["k"] = new JsonArray(fx, 0.0, cx, 0.0, fy, cy, 0.0, 0.0, 1.0),
                    ["r"] = new JsonArray(1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0),
                    ["p"] = new JsonArray(fx, 0.0, cx, 0.0, 0.0, fy, cy, 0.0, 0.0, 0.0, 1.0, 0.0),
                    ["binning_x"] = 0, ["binning_y"] = 0,
                    ["roi"] = new JsonObject { ["x_offset"] = 0, ["y_offset"] = 0, ["height"] = 0, ["width"] = 0, ["do_rectify"] = false }
                });
            }

            if (run.Points.Length > 0 && run.Spec.Kind == "depth")
                _ros.Publish(run.Points, PointCloud(DepthPoints(Convert.FromBase64String(bytes), w, h, fx, fy, cx, cy, new LensDistortion(lens[0], lens[1], lens[2], lens[3])), w, h, Header()));
        }

        /// <summary>A depth picture's points in the camera's optical frame (x right, y down, z forward), a pixel with nothing NaN.</summary>
        private static byte[] DepthPoints(byte[] depth, int w, int h, double fx, double fy, double cx, double cy, LensDistortion lens)
        {
            var points = new float[w * h * 3];
            for (int v = 0; v < h; v++)
            {
                for (int u = 0; u < w; u++)
                {
                    int k = v * w + u;
                    double z = BitConverter.ToSingle(depth, k * 4), nx = (u - cx) / fx, ny = (v - cy) / fy;
                    bool seen = !double.IsInfinity(z) && !double.IsNaN(z) && lens.TryUndistort(nx, ny, out nx, out ny);
                    points[k * 3] = seen ? (float)(nx * z) : float.NaN;
                    points[k * 3 + 1] = seen ? (float)(ny * z) : float.NaN;
                    points[k * 3 + 2] = seen ? (float)z : float.NaN;
                }
            }

            var bytes = new byte[points.Length * 4];
            Buffer.BlockCopy(points, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        /// <summary>Points as ROS keeps them: x, y, z in 32-bit floats, a picture's in its rows, a scan's in its layers.</summary>
        private static JsonObject PointCloud(byte[] xyz, int width, int height, JsonObject header)
        {
            JsonObject Field(string name, int offset) => new JsonObject { ["name"] = name, ["offset"] = offset, ["datatype"] = 7, ["count"] = 1 };   // FLOAT32
            return new JsonObject
            {
                ["header"] = header, ["height"] = height, ["width"] = width, ["fields"] = new JsonArray(Field("x", 0), Field("y", 4), Field("z", 8)),
                ["is_bigendian"] = false, ["point_step"] = 12, ["row_step"] = 12 * width, ["data"] = Convert.ToBase64String(xyz), ["is_dense"] = false
            };
        }

        /// <summary>
        /// The nearest thing in a distance sensor's beam. Nothing within its reach is past max_range and something closer than its
        /// least 0: ROS throws away what is outside the two (JSON has no infinity).
        /// </summary>
        private static JsonObject Range(ReadRun run, double time)
        {
            var (r, s) = (run.Sensor.Read(), run.Spec);
            return new JsonObject
            {
                ["header"] = new JsonObject { ["stamp"] = Stamp(time), ["frame_id"] = run.Frame },
                ["radiation_type"] = s.Sound ? 0 : 1, ["field_of_view"] = s.HorizontalFov, ["min_range"] = s.MinRange, ["max_range"] = s.MaxRange,
                ["range"] = r["range"] is JsonValue d ? d.GetValue<double>() : (string?)r["status"] == "below_min" ? 0.0 : s.MaxRange + 1
            };
        }

        /// <summary>What touches the part, in the world's axes, or in the sensor's own when its frame is not the world.</summary>
        private JsonObject ContactsState(ReadRun run, double time)
        {
            var r = run.Sensor.Read();
            bool world = run.Spec.Frame is "world" or "/world" or "map";
            var at = Transform3.Identity;
            if (!world && _physics.MotionOf(run.Sensor.Object!) is { } m)
            {
                var p = run.Spec.Pose;
                at = new Transform3(m.Position, m.Orientation) * Transform3.FromRpy(p[0], p[1], p[2], p[3], p[4], p[5]);
            }

            static Vec3 Of(JsonNode? n) => n is JsonArray { Count: 3 } a ? new Vec3((double)a[0]!, (double)a[1]!, (double)a[2]!) : Vec3.Zero;
            JsonObject Force(Vec3 f) => new JsonObject { ["force"] = Xyz(at.Q.InverseRotate(f)), ["torque"] = Xyz(Vec3.Zero) };
            string part = _world.Find(run.Sensor.Object!)?.Name ?? run.Sensor.Object!;
            var states = new JsonArray();
            foreach (var c in (r["contacts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var f = Of(c["force"]);
                states.Add(new JsonObject
                {
                    ["info"] = string.Empty,
                    ["collision1_name"] = part,
                    ["collision2_name"] = (string)c["name"]!,
                    ["wrenches"] = new JsonArray(Force(f)),
                    ["total_wrench"] = Force(f),
                    ["contact_positions"] = new JsonArray(Xyz(at.Q.InverseRotate(Of(c["position"]) - at.P))),
                    ["contact_normals"] = new JsonArray(Xyz(at.Q.InverseRotate(Of(c["normal"])))),
                    ["depths"] = new JsonArray((double)c["depth"]!)
                });
            }

            return new JsonObject { ["header"] = new JsonObject { ["stamp"] = Stamp(time), ["frame_id"] = world ? "world" : run.Frame }, ["states"] = states };
        }
    }
}
