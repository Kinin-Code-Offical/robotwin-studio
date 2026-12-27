using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// A sensor the API can read by name. Built-in sensors are discovered from the loaded world
    /// (ultrasonic parts, motor encoders, vehicle line/obstacle/IMU mounts); virtual sensors
    /// (IMU, GPS, odometry, LiDAR, camera …) are attached to an object with sensor.add; other
    /// modules plug their own in with <see cref="SensorRegistry.RegisterProvider"/> /
    /// <see cref="SensorRegistry.RegisterType"/>.
    /// </summary>
    public interface ISimSensor
    {
        string Name { get; }

        /// <summary>"ultrasonic", "imu", "gps", "odometry", "lidar", "camera", "depth", "range", "line", "encoder" …</summary>
        string Type { get; }

        /// <summary>Object the sensor is mounted on (null = none).</summary>
        string? Object { get; }

        /// <summary>Static description (rates, resolution, limits) for clients.</summary>
        JsonObject Describe();

        /// <summary>Current reading.</summary>
        JsonObject Read();
    }

    /// <summary>A sensor that integrates over time (called after every whole step of the bodies, <see cref="SimRunner.Stepped"/>).</summary>
    public interface ITickingSensor
    {
        void Tick(double dt);
    }

    /// <summary>What sensor.add asked for: type, mount and parameters (kept across resets).</summary>
    public sealed class SensorSpec
    {
        public string Name { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string? Object { get; set; }
        public Vec3 Offset { get; set; }
        public Quat Rotation { get; set; } = Quat.Identity;
        public JsonObject Params { get; set; } = new JsonObject();

        /// <summary>The request it was added with (sensor.add's parameters), so a world built again adds it again as it was.</summary>
        public JsonObject? Asked { get; set; }

        /// <summary>[robot-algilayici] The sensor of a robot's description this is, or null for one added to the run.</summary>
        public RobotSensor? Declared { get; set; }

        public double Num(string name, double fallback) => J.Num(Params, name, fallback);
    }

    public sealed class SensorRegistry
    {
        private static readonly List<Func<SimRunner, IEnumerable<ISimSensor>>> ProvidersList = new List<Func<SimRunner, IEnumerable<ISimSensor>>>();
        private static readonly Dictionary<string, Func<SimRunner, SensorSpec, ISimSensor>> TypesMap =
            new Dictionary<string, Func<SimRunner, SensorSpec, ISimSensor>>(StringComparer.OrdinalIgnoreCase)
            {
                ["imu"] = (r, s) => new ImuSensor(r, s),
                ["gps"] = (r, s) => new GpsSensor(r, s),
                ["odometry"] = (r, s) => new OdometrySensor(r, s),
                ["pose"] = (r, s) => new OdometrySensor(r, s),
                ["lidar"] = (r, s) => new LidarSensor(r, s),
                ["range"] = (r, s) => new RangeSensor(r, s),
                ["camera"] = (r, s) => new RayCamera(r, s, false),
                ["depth"] = (r, s) => new RayCamera(r, s, true),
                ["segmentation"] = (r, s) => new RayCamera(r, s, CameraOutput.Segmentation),   // [d11-9]
                ["instance"] = (r, s) => new RayCamera(r, s, CameraOutput.Instance),
                ["pointcloud"] = (r, s) => new RayCamera(r, s, CameraOutput.Points),   // [d11-3]
                ["line"] = (r, s) => new LineSensor(r, s),
                ["contact"] = (r, s) => new ContactSensor(r, s),   // [robot-algilayici]
                ["thermal_camera"] = (r, s) => new ThermalCamera(r, s),   // [termal-kamera]
                ["detector"] = (r, s) => new ObjectDetector(r, s),   // [d11-12]
            };

        private static readonly object Gate = new object();

        /// <summary>The settings of any sensor: how often it is read and how late its message comes (sensor.record).</summary>
        private static readonly string[] Delivery = { "rate_hz", "latency_s", "baud", "message_bytes" };

        private static readonly string[] Pixels = { "width", "height", "fov_deg", "range_min", "range_max", "ignore_own", "k1", "k2", "p1", "p2" };
        private static readonly string[] NoisyPixels = Pixels.Append("noise").ToArray();

        /// <summary>[sensor-ad] What each built-in type reads of its settings; a type added by a module is not here, its settings its own.</summary>
        private static readonly Dictionary<string, string[]> Settings = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["imu"] = new[] { "accel_noise", "gyro_noise", "filter_tau" },
            ["gps"] = new[] { "origin_lat", "origin_lon", "origin_alt", "noise", "noise_vertical" },
            ["odometry"] = new[] { "source", "noise", "cpr", "velocity_tau" },
            ["pose"] = new[] { "source", "noise", "cpr", "velocity_tau" },
            ["lidar"] = new[] { "samples", "layers", "angle_min", "angle_max", "vfov_deg", "elevation_min", "elevation_max", "range_min", "range_max", "noise", "ignore_own" },
            ["range"] = new[] { "range_min", "range_max", "noise", "sound", "ignore_own", "samples", "layers", "angle_min", "angle_max", "elevation_min", "elevation_max" },
            ["line"] = new[] { "threshold", "noise" },
            ["contact"] = new[] { "noise" },
            ["camera"] = NoisyPixels.Append("exposure_ms").ToArray(),
            ["depth"] = NoisyPixels,
            ["segmentation"] = Pixels,
            ["instance"] = Pixels,
            ["pointcloud"] = Pixels,
            ["thermal_camera"] = new[] { "width", "height", "fov_deg", "range_max", "ignore_own", "netd_k", "palette", "scale_min", "scale_max", "sky_c" },
            ["detector"] = new[] { "width", "height", "fov_deg", "range_max", "ignore_own", "miss", "min_px", "box_noise_px", "confusion" },
        };

        /// <summary>The settings a sensor type takes besides its mount's, or null when a module added it.</summary>
        internal static IReadOnlyList<string>? SettingsOf(string type) => Settings.TryGetValue(type, out var own) ? own.Concat(Delivery).ToList() : null;

        /// <summary>Whether a sensor of some type takes a setting of this name.</summary>
        internal static bool IsSetting(string name) => Array.IndexOf(Delivery, name) >= 0 || Settings.Values.Any(x => Array.IndexOf(x, name) >= 0);

        /// <summary>Every type with its settings, as sensor.add's signature tells them.</summary>
        internal static string SettingsText() => "of its type — " + string.Join("; ", Settings.Select(t => t.Key + ": " + string.Join(", ", t.Value))) + "; any: " + string.Join(", ", Delivery);

        /// <summary>Adds sensors of parts a module simulates (e.g. a LiDAR or camera part) to every run.</summary>
        public static void RegisterProvider(Func<SimRunner, IEnumerable<ISimSensor>> provider)
        {
            lock (Gate) ProvidersList.Add(provider);
        }

        /// <summary>Makes a new virtual sensor type available to sensor.add.</summary>
        public static void RegisterType(string type, Func<SimRunner, SensorSpec, ISimSensor> factory)
        {
            lock (Gate) TypesMap[type] = factory;
        }

        public static IReadOnlyCollection<string> Types
        {
            get
            {
                lock (Gate) return TypesMap.Keys.ToList();
            }
        }

        private readonly SimRunner _runner;
        private readonly List<SensorSpec> _specs = new List<SensorSpec>();
        private readonly Dictionary<string, ISimSensor> _sensors = new Dictionary<string, ISimSensor>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ITickingSensor> _ticking = new List<ITickingSensor>();

        public SensorRegistry(SimRunner runner)
        {
            _runner = runner;
            runner.Stepped += (_, dt) =>
            {
                for (int i = 0; i < _ticking.Count; i++) _ticking[i].Tick(dt);
            };
        }

        public IEnumerable<ISimSensor> All => _sensors.Values;

        /// <summary>[ai-rl-paralel] The sensors added through the API, as they were asked for (they outlive a reset).</summary>
        public IReadOnlyList<SensorSpec> Specs => _specs;

        /// <summary>Re-creates every sensor for the freshly built run.</summary>
        public void Rebuild()
        {
            _sensors.Clear();
            _ticking.Clear();
            foreach (var s in BuiltIn()) Put(s);
            List<Func<SimRunner, IEnumerable<ISimSensor>>> providers;
            lock (Gate) providers = ProvidersList.ToList();
            foreach (var p in providers)
            {
                try
                {
                    foreach (var s in p(_runner)) Put(s);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is NullReferenceException)
                {
                    _runner.AddEvent(new RunnerEvent(0, "sensör", RunnerEventKind.Warning, "Sensör sağlayıcısı hata verdi: " + Told.Of(ex).Turkish) { Code = EventCodes.SensorProviderFailed, English = "A sensor provider failed: " + Told.Of(ex).English });
                }
            }

            foreach (var spec in _specs) Put(Create(spec));
        }

        private void Put(ISimSensor s)
        {
            _sensors[s.Name] = s;
            if (s is ITickingSensor t) _ticking.Add(t);
        }

        private ISimSensor Create(SensorSpec spec)
        {
            Func<SimRunner, SensorSpec, ISimSensor>? factory;
            lock (Gate) TypesMap.TryGetValue(spec.Type, out factory);
            if (factory == null) throw ApiException.BadParam("type", "unknown sensor type '" + spec.Type + "' (" + string.Join(", ", Types) + ")");
            return factory(_runner, spec);
        }

        /// <summary>
        /// [sensor-check] A sensor's settings as asked, refused with the reason when they cannot describe a real one: a range
        /// whose least is not below its most, a negative distance, noise or rate, a count or a resolution outside what the
        /// sensor can have, a field of view of nothing or beyond a half turn, a threshold outside 0 … 1. Before, such a sensor
        /// was taken (its counts silently clipped) and read a distance below its own least as valid.
        /// </summary>
        public static void Check(SensorSpec spec)
        {
            var p = spec.Params;
            double? Opt(string name, double min, double max) => J.Num(p, name, min, max);
            void Whole(string name, int min, int max)
            {
                if (J.Num(p, name) is { } v && (v < min || v > max || Math.Abs(v - Math.Round(v)) > 1e-9))
                    throw ApiException.BadParam(name, "must be a whole number within " + min + " … " + max);
            }

            foreach (var name in new[] { "noise", "noise_vertical", "accel_noise", "gyro_noise", "filter_tau", "velocity_tau" }) Opt(name, 0, 1e6);
            Whole("cpr", 0, 10_000_000);
            if (J.Str(p, "source") is { } source && !string.Equals(source, "truth", StringComparison.OrdinalIgnoreCase) && !string.Equals(source, "wheels", StringComparison.OrdinalIgnoreCase))
                throw ApiException.BadParam("source", "one of truth | wheels");
            Opt("threshold", 0, 1);
            Opt("rate_hz", 1e-3, 1e5);
            Opt("latency_s", 0, 10);   // [sensor-zaman-esit] from sampling to delivery
            Opt("baud", 1, 1e8);   // a serial sensor: its message's transfer adds to the delivery
            Whole("message_bytes", 1, 65536);
            Whole("samples", 1, 4096);
            Whole("layers", 1, 64);
            Whole("width", 1, 640);
            Whole("height", 1, 480);
            if (J.Num(p, "fov_deg") is { } fov && (fov <= 0 || fov >= 180)) throw ApiException.BadParam("fov_deg", "must be above 0 and below 180 (°)");
            Opt("k1", -1, 1);   // [d11-8] a lens's distortion
            Opt("k2", -1, 1);
            Opt("p1", -0.1, 0.1);
            Opt("p2", -0.1, 0.1);
            Opt("exposure_ms", 0, 1000);
            Opt("vfov_deg", 0, 180);
            Opt("origin_lat", -90, 90);
            Opt("origin_lon", -180, 180);
            Opt("netd_k", 0, 10);   // [termal-kamera]
            Opt("miss", 0, 1);   // [d11-12] a detector's
            Opt("confusion", 0, 1);
            Opt("box_noise_px", 0, 1000);
            Opt("min_px", 0, 1e7);
            Opt("sky_c", -273, 1000);
            Opt("scale_min", -273, 5000);
            Opt("scale_max", -273, 5000);
            if (J.Str(p, "palette") is { } pal && pal != "iron" && pal != "rainbow" && pal != "gray" && pal != "grey")
                throw ApiException.BadParam("palette", "one of iron | rainbow | gray");
            if (string.Equals(spec.Type, "contact", StringComparison.OrdinalIgnoreCase) && spec.Object == null)
                throw ApiException.BadParam("object", "a contact sensor is on an object");
            Opt("elevation_min", -Math.PI / 2, Math.PI / 2);
            Opt("elevation_max", -Math.PI / 2, Math.PI / 2);
            bool lidar = string.Equals(spec.Type, "lidar", StringComparison.OrdinalIgnoreCase);
            bool ranged = lidar || string.Equals(spec.Type, "range", StringComparison.OrdinalIgnoreCase);
            if (ranged || p.ContainsKey("range_min") || p.ContainsKey("range_max"))
            {
                double rmin = Opt("range_min", 0, 1e5) ?? (lidar ? 0.05 : 0.02);
                double rmax = J.Num(p, "range_max") is { } m ? m : lidar ? 8.0 : string.Equals(spec.Type, "range", StringComparison.OrdinalIgnoreCase) ? 4.0 : 20.0;
                if (rmax <= 0 || rmax > 1e5) throw ApiException.BadParam("range_max", "must be above 0 and at most 100 km (m)");
                if (rmin >= rmax)
                    throw ApiException.BadParam(p.ContainsKey("range_min") ? "range_min" : "range_max",
                        "range_min (" + rmin.ToString(System.Globalization.CultureInfo.InvariantCulture) + " m) must be below range_max (" + rmax.ToString(System.Globalization.CultureInfo.InvariantCulture) + " m)");
            }

            if (lidar || p.ContainsKey("angle_min") || p.ContainsKey("angle_max"))
            {
                double a0 = J.Num(p, "angle_min") ?? -Math.PI, a1 = J.Num(p, "angle_max") ?? Math.PI;
                if (a0 >= a1) throw ApiException.BadParam("angle_min", "angle_min must be below angle_max (rad)");
                if (a1 - a0 > 2 * Math.PI + 1e-9) throw ApiException.BadParam("angle_max", "the scan spans at most a full turn (2π rad)");
                if (J.Num(p, "elevation_min") is { } e0 && J.Num(p, "elevation_max") is { } e1 && e0 > e1) throw ApiException.BadParam("elevation_min", "elevation_min must not be above elevation_max (rad)");
            }
        }

        public ISimSensor Add(SensorSpec spec)
        {
            Check(spec);
            if (string.IsNullOrWhiteSpace(spec.Name)) spec.Name = spec.Type + (_specs.Count(s => s.Type == spec.Type) + 1);
            if (spec.Object != null && !_runner.TryGetBody(spec.Object, out _)) throw ApiException.Missing("object", spec.Object);
            var sensor = Create(spec);
            _specs.RemoveAll(s => string.Equals(s.Name, spec.Name, StringComparison.OrdinalIgnoreCase));
            _specs.Add(spec);
            if (_sensors.TryGetValue(spec.Name, out var old) && old is ITickingSensor ot) _ticking.Remove(ot);
            Put(sensor);
            return sensor;
        }

        public bool Remove(string name)
        {
            bool had = _specs.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;
            if (_sensors.TryGetValue(name, out var s))
            {
                if (s is ITickingSensor t) _ticking.Remove(t);
                _sensors.Remove(name);
                had = true;
            }

            return had;
        }

        public ISimSensor Get(string name) => _sensors.TryGetValue(name, out var s) ? s : throw ApiException.Missing("sensor", name, _sensors.Keys);

        public bool TryGet(string name, out ISimSensor sensor) => _sensors.TryGetValue(name, out sensor!);

        public JsonArray List()
        {
            var a = new JsonArray();
            foreach (var s in _sensors.Values.OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                var d = s.Describe();
                d["name"] = s.Name;
                d["type"] = s.Type;
                d["object"] = s.Object;
                if (s is MountedSensor { Spec: { Declared: { } own } })
                {
                    // [robot-algilayici] as the description has it on ROS
                    d["topic"] = own.Topic;
                    d["ros_frame"] = own.Frame;
                    if (own.InfoTopic.Length > 0) d["info_topic"] = own.InfoTopic;
                    if (own.PointsTopic.Length > 0) d["points_topic"] = own.PointsTopic;
                }

                a.Add(d);
            }

            return a;
        }

        public JsonObject Read(string name)
        {
            var s = Get(name);
            var r = s.Read();
            r["time"] = J.N(_runner.Time);
            return r;
        }

        /// <summary>
        /// [sensor-zaman-esit] The sensor's reading now without its noise (the ground truth); a sensor with no noise model gives its
        /// reading, a module (<see cref="ModuleSensor"/>) null: its chip's noise is in what it measured.
        /// </summary>
        public JsonObject? ReadTruth(string name)
        {
            var s = Get(name);
            if (s is ModuleSensor) return null;
            var r = s is MountedSensor m ? m.ReadTruth() : s.Read();
            r["time"] = J.N(_runner.Time);
            return r;
        }

        // ================================================================ built-in sensors

        private IEnumerable<ISimSensor> BuiltIn()
        {
            if (_runner is WorldRunner w)
            {
                foreach (var o in w.World.Objects)
                {
                    if (o.Kind != WorldObjectKind.Component || w.Circuit?.ComponentRef(o.Id) is not { } r) continue;
                    foreach (var d in w.Compiled!.DevicesOf(r))
                    {
                        if (d is UltrasonicSensor us) yield return new UltrasonicPartSensor(w, o, us);
                        if (d is DcMotor || d is Servo) yield return new EncoderSensor(w, o, w.Compiled.DevicesOf(r).OfType<QuadratureEncoder>().FirstOrDefault(), d as DcMotor);
                    }
                }

                foreach (var s in ModuleSensor.Of(w)) yield return s;   // [arac-lidar]
                foreach (var o in w.World.Objects.Where(o => o.Kind == WorldObjectKind.Board))   // [kart-algilayici] a board's own: "O1/U3.range", "O1/M1.encoder"
                    foreach (var s in EncoderSensor.Of(w, o.Id, WorldCircuit.Prefix(o.Id))) yield return s;
                if (w.Sensing != null)
                    foreach (var (part, board) in w.Sensing.OnBoards)
                        foreach (var us in w.Compiled!.DevicesOf(part.Id).OfType<UltrasonicSensor>()) yield return new UltrasonicPartSensor(w, part, us, board.Id);
                foreach (var s in RobotSensors.Of(w)) yield return s;   // [robot-algilayici]
            }
            else if (_runner is VehicleRunner v && v.Mechanics != null)
            {
                foreach (var link in v.Mechanics.Sensors)
                    if (link.Mount.Kind != SensorKind.Lidar && link.Mount.Kind != SensorKind.Camera) yield return new VehicleMountSensor(v, link);
                var mounted = new HashSet<string>(v.Mechanics.Sensors.Select(l => l.Mount.RefDes), StringComparer.OrdinalIgnoreCase);
                foreach (var s in ModuleSensor.Of(v.Carried, v.Pictures, VehicleRunner.VehicleId, v.Mechanics.FootOf))
                    if (s.Type != "imu" || !mounted.Contains(s.Name)) yield return s;   // [arac-lidar] an IMU at its mount is there already
                foreach (var s in ModuleSensor.Felt(v, VehicleRunner.VehicleId, v.Mechanics.FootOf)) yield return s;   // [basinc-oku]
                foreach (var s in EncoderSensor.Of(v, VehicleRunner.VehicleId)) yield return s;   // [arac-okuma]
                yield return new ImuSensor(v, new SensorSpec { Name = "imu", Type = "imu", Object = VehicleRunner.VehicleId });
                yield return new GpsSensor(v, new SensorSpec { Name = "gps", Type = "gps", Object = VehicleRunner.VehicleId });
                yield return new OdometrySensor(v, new SensorSpec { Name = "odom", Type = "odometry", Object = VehicleRunner.VehicleId });
            }
            else if (_runner is CircuitRunner c)
            {
                foreach (var s in ModuleSensor.Of(c.Carried, c.Pictures, null)) yield return s;   // [arac-lidar]
                foreach (var s in ModuleSensor.Felt(c, null)) yield return s;   // [basinc-oku]
                foreach (var s in EncoderSensor.Of(c, null)) yield return s;   // [arac-okuma]
            }
        }
    }

    // ==================================================================== base for mounted virtual sensors

    public abstract class MountedSensor : ISimSensor
    {
        protected MountedSensor(SimRunner runner, SensorSpec spec)
        {
            Runner = runner;
            Spec = spec;
            Noise = new NoiseSource(J.StableHash(spec.Name) ^ (runner.Seed * 1000003));
        }

        protected SimRunner Runner { get; }
        protected internal SensorSpec Spec { get; }   // [fuzyon-ekf] the session reads a sensor's noise
        protected NoiseSource Noise { get; }
        public string Name => Spec.Name;
        public string Type => Spec.Type;
        public string? Object => Spec.Object;

        /// <summary>World pose of the sensor (the mount object's frame + offset), or the offset itself without an object.</summary>
        protected bool TryPose(out Vec3 position, out Quat orientation, out BodyState body)
        {
            body = default;
            if (Spec.Object == null)
            {
                position = Spec.Offset;
                orientation = Spec.Rotation;
                return true;
            }

            if (!Runner.TryGetBody(Spec.Object, out body))
            {
                position = default;
                orientation = Quat.Identity;
                return false;
            }

            position = body.Position + body.Orientation.Rotate(Spec.Offset);
            orientation = (body.Orientation * Spec.Rotation).Normalized();
            return true;
        }

        public virtual JsonObject Describe() => new JsonObject
        {
            ["offset"] = J.V(Spec.Offset),
            ["rotation"] = J.Q(Spec.Rotation),
            ["params"] = Spec.Params.DeepClone()
        };

        public abstract JsonObject Read();

        /// <summary>
        /// [sensor-zaman-esit] The same reading at the same instant without the sensor's noise: the ground truth. It draws no
        /// noise, so the measured readings keep their sequence. An IMU's few-millisecond filter stays: the unfiltered
        /// one-millisecond difference of the body's velocity carries the contact solver's step-to-step jitter (an error of
        /// about 1.4 m/s² on a car at rest), not a physical acceleration.
        /// </summary>
        public JsonObject ReadTruth()
        {
            Noise.Muted = true;
            try
            {
                return Read();
            }
            finally
            {
                Noise.Muted = false;
            }
        }
    }

    /// <summary>Accelerometer (specific force) and gyroscope in the sensor frame, with optional Gaussian noise and bias.</summary>
    public sealed class ImuSensor : MountedSensor, ITickingSensor
    {
        private Vec3 _lastVelocity, _accel;
        private double _sinceSample;
        private bool _primed;

        public ImuSensor(SimRunner runner, SensorSpec spec) : base(runner, spec)
        {
        }

        public void Tick(double dt)
        {
            _sinceSample += dt;
            if (_sinceSample < 1e-3 * 0.999) return;
            if (!TryPose(out var p, out _, out var b)) return;
            var v = b.Velocity + b.AngularVelocity.Cross(p - b.Position);
            if (_primed)
            {
                var a = (v - _lastVelocity) / _sinceSample;
                double tau = Spec.Num("filter_tau", 0.004);
                double k = tau <= 0 ? 1 : Math.Min(1, _sinceSample / tau);
                _accel = _accel + (a - _accel) * k;
            }

            _lastVelocity = v;
            _primed = true;
            _sinceSample = 0;
        }

        public override JsonObject Read()
        {
            if (!TryPose(out _, out var q, out var b)) return new JsonObject { ["valid"] = false };
            var specific = q.InverseRotate(_accel - Runner.Gravity);
            var gyro = q.InverseRotate(b.AngularVelocity);
            double na = Spec.Num("accel_noise", 0), ng = Spec.Num("gyro_noise", 0);
            specific = new Vec3(specific.X + Noise.Gaussian(na), specific.Y + Noise.Gaussian(na), specific.Z + Noise.Gaussian(na));
            gyro = new Vec3(gyro.X + Noise.Gaussian(ng), gyro.Y + Noise.Gaussian(ng), gyro.Z + Noise.Gaussian(ng));
            var (roll, pitch, yaw) = q.ToEuler();
            return new JsonObject
            {
                ["valid"] = true,
                ["frame"] = Name,
                ["orientation"] = J.Q(q),
                ["rpy"] = J.Arr(new[] { roll, pitch, yaw }),
                ["angular_velocity"] = J.V(gyro),
                ["linear_acceleration"] = J.V(specific)
            };
        }
    }

    /// <summary>
    /// GNSS fix from the local ENU position (x = east, y = north) on the WGS-84 ellipsoid, around the world's own origin
    /// (<see cref="SensingEnvironment.OriginLatitude"/>…) or the one given: the place a receiver part beside it reports.
    /// </summary>
    public sealed class GpsSensor : MountedSensor
    {
        public GpsSensor(SimRunner runner, SensorSpec spec) : base(runner, spec)
        {
        }

        public override JsonObject Read()
        {
            if (!TryPose(out var p, out _, out var b)) return new JsonObject { ["valid"] = false };
            var world = (Runner as WorldRunner)?.World.Environment.Sensing ?? new SensingEnvironment();
            var origin = new SensingEnvironment
            {
                OriginLatitude = Spec.Num("origin_lat", world.OriginLatitude),
                OriginLongitude = Spec.Num("origin_lon", world.OriginLongitude),
                OriginAltitude = Spec.Num("origin_alt", world.OriginAltitude),
            };
            double sigma = Spec.Num("noise", 0), vsigma = Spec.Num("noise_vertical", sigma * 1.5);
            double e = p.X + Noise.Gaussian(sigma), n = p.Y + Noise.Gaussian(sigma), u = p.Z + Noise.Gaussian(vsigma);
            var (lat, lon, alt) = GpsReceiver.ToGeodetic(origin, e, n, u);
            return new JsonObject
            {
                ["valid"] = true,
                ["frame"] = Name,
                ["latitude"] = J.N(lat),
                ["longitude"] = J.N(lon),
                ["altitude"] = J.N(alt),
                ["position_enu"] = J.V(new Vec3(e, n, u)),
                ["velocity_enu"] = J.V(b.Velocity + b.AngularVelocity.Cross(p - b.Position)),   // the antenna's, the body turning under it
                ["covariance_diagonal"] = J.Arr(new[] { sigma * sigma, sigma * sigma, vsigma * vsigma })
            };
        }
    }

    /// <summary>
    /// Pose and twist (ROS odometry convention: twist in the body frame). By default the ground truth (with optional
    /// <c>noise</c>); with <c>source: "wheels"</c> [odom-wheels] dead reckoning from the drive wheels' encoders as a real
    /// robot's odometry is: it starts at the true pose, integrates the sides' rolled distances every millisecond with the
    /// mid-step heading, optionally counts <c>cpr</c> ticks per wheel turn, and does not see what the wheels do not turn
    /// with (a wheel spinning on ice, a robot pushed or lifted), so it drifts from the truth as a real one does.
    /// </summary>
    public sealed class OdometrySensor : MountedSensor, ITickingSensor
    {
        private bool _primed;
        private double _lastLeft, _lastRight, _since, _x, _y, _z, _heading, _distance, _v, _w;

        public OdometrySensor(SimRunner runner, SensorSpec spec) : base(runner, spec)
        {
        }

        private bool FromWheels => string.Equals(J.Str(Spec.Params, "source"), "wheels", StringComparison.OrdinalIgnoreCase);

        public void Tick(double dt)
        {
            if (!FromWheels || Spec.Object == null) return;
            _since += dt;
            if (_primed && _since < 1e-3 * 0.999) return;
            var travel = Runner.DriveWheelTravel(Spec.Object);
            if (travel == null) return;
            double cpr = Spec.Num("cpr", 0), tick = cpr >= 1 ? 2 * Math.PI / cpr : 0;
            double left = tick > 0 ? Math.Floor(travel.Left / tick) * tick : travel.Left;
            double right = tick > 0 ? Math.Floor(travel.Right / tick) * tick : travel.Right;
            if (!_primed)
            {
                if (!TryPose(out var p, out var q, out _)) return;
                _x = p.X;
                _y = p.Y;
                _z = p.Z;
                _heading = q.ToEuler().Yaw;
                _lastLeft = left;
                _lastRight = right;
                _primed = true;
                _since = 0;
                return;
            }

            double dl = (left - _lastLeft) * travel.Radius, dr = (right - _lastRight) * travel.Radius;
            _lastLeft = left;
            _lastRight = right;
            double ds = (dl + dr) / 2, dh = travel.Track > 1e-6 ? (dr - dl) / travel.Track : 0;
            double mid = _heading + dh / 2;
            _x += ds * Math.Cos(mid);
            _y += ds * Math.Sin(mid);
            _heading += dh;
            _distance += Math.Abs(ds);
            // speeds as a driver computes them from counts: smoothed over velocity_tau (50 ms), so a coarse encoder
            // that counts nothing in most milliseconds still reads the speed it runs at
            double tau = Spec.Num("velocity_tau", 0.05), k = tau <= 0 ? 1 : Math.Min(1, _since / tau);
            _v += (ds / _since - _v) * k;
            _w += (dh / _since - _w) * k;
            _since = 0;
        }

        public override JsonObject Describe()
        {
            var d = base.Describe();
            d["source"] = FromWheels ? "wheels" : "truth";
            return d;
        }

        public override JsonObject Read()
        {
            if (FromWheels)
            {
                if (!_primed) return new JsonObject { ["valid"] = false, ["source"] = "wheels" };
                double heading = Math.IEEERemainder(_heading, 2 * Math.PI);
                var yawQ = Quat.FromAxisAngle(Vec3.UnitZ, heading);
                return new JsonObject
                {
                    ["valid"] = true,
                    ["frame"] = Name,
                    ["source"] = "wheels",
                    ["position"] = J.V(new Vec3(_x, _y, _z)),
                    ["orientation"] = J.Q(yawQ),
                    ["rpy"] = J.Arr(new[] { 0.0, 0.0, heading }),
                    ["linear_velocity"] = J.V(new Vec3(_v, 0, 0)),
                    ["angular_velocity"] = J.V(new Vec3(0, 0, _w)),
                    ["linear_velocity_world"] = J.V(new Vec3(_v * Math.Cos(heading), _v * Math.Sin(heading), 0)),
                    ["distance"] = J.N(_distance)
                };
            }

            if (!TryPose(out var p, out var q, out var b)) return new JsonObject { ["valid"] = false };
            var v = b.Velocity + b.AngularVelocity.Cross(p - b.Position);
            double ns = Spec.Num("noise", 0);
            p = new Vec3(p.X + Noise.Gaussian(ns), p.Y + Noise.Gaussian(ns), p.Z + Noise.Gaussian(ns));
            var (roll, pitch, yaw) = q.ToEuler();
            return new JsonObject
            {
                ["valid"] = true,
                ["frame"] = Name,
                ["position"] = J.V(p),
                ["orientation"] = J.Q(q),
                ["rpy"] = J.Arr(new[] { roll, pitch, yaw }),
                ["linear_velocity"] = J.V(q.InverseRotate(v)),
                ["angular_velocity"] = J.V(q.InverseRotate(b.AngularVelocity)),
                ["linear_velocity_world"] = J.V(v)
            };
        }
    }

    /// <summary>
    /// Scanning range finder: <c>samples</c> beams from angle_min to angle_max in the sensor's x–y plane
    /// (and <c>layers</c> planes over ±vfov/2 for a 3D LiDAR). Ranges beyond range_max are null.
    /// </summary>
    public sealed class LidarSensor : MountedSensor
    {
        public LidarSensor(SimRunner runner, SensorSpec spec) : base(runner, spec)
        {
        }

        private int Samples => (int)Spec.Num("samples", 360);   // [sensor-check] 1 … 4096, refused outside (SensorRegistry.Check)
        private int Layers => (int)Spec.Num("layers", 1);   // 1 … 64
        private double AngleMin => Spec.Num("angle_min", -Math.PI);
        private double AngleMax => Spec.Num("angle_max", Math.PI);
        private double Increment => Samples > 1 ? (AngleMax - AngleMin) / (Spec.Declared == null && Math.Abs(AngleMax - AngleMin - 2 * Math.PI) < 1e-6 ? Samples : Samples - 1) : 0;   // a description's scan has a ray at both its ends

        public override JsonObject Describe()
        {
            var d = base.Describe();
            d["samples"] = Samples;
            d["layers"] = Layers;
            d["angle_min"] = J.N(AngleMin);
            d["angle_max"] = J.N(AngleMax);
            d["angle_increment"] = J.N(Increment);
            d["range_min"] = J.N(Spec.Num("range_min", 0.05));
            d["range_max"] = J.N(Spec.Num("range_max", 8.0));
            return d;
        }

        public override JsonObject Read()
        {
            if (!TryPose(out var p, out var q, out _)) return new JsonObject { ["valid"] = false };
            double rmin = Spec.Num("range_min", 0.05), rmax = Spec.Num("range_max", 8.0), sigma = Spec.Num("noise", 0);
            double vfov = Spec.Num("vfov_deg", Layers > 1 ? 30 : 0) * Math.PI / 180;
            double low = Spec.Num("elevation_min", -vfov / 2), high = Spec.Num("elevation_max", vfov / 2);   // [robot-algilayici] planes not even about the horizon
            if (Layers > 1) vfov = high - low;
            bool ignoreOwn = J.Bool(Spec.Params, "ignore_own", true);
            var ranges = new JsonArray();
            int hits = 0;
            for (int layer = 0; layer < Layers; layer++)
            {
                double el = Layers > 1 ? low + vfov * layer / (Layers - 1) : 0;
                for (int i = 0; i < Samples; i++)
                {
                    double a = AngleMin + i * Increment;
                    var local = new Vec3(Math.Cos(el) * Math.Cos(a), Math.Cos(el) * Math.Sin(a), Math.Sin(el));
                    double r = double.PositiveInfinity;
                    // [d20-9] light: through glass to what is behind it, a pane square on sends the beam back
                    var beam = q.Rotate(local);
                    bool met = Runner.RaycastOptical(p, beam, rmax, ignoreOwn ? Spec.Object : null, Optics.ReturnAngle, out var hit, out _);
                    if (Runner.RaycastCloth(p, beam, met ? hit.Distance : rmax, out var cloth, out _)) (met, hit) = (true, cloth);
                    if (met)
                    {
                        r = hit.Distance + Noise.Gaussian(sigma);
                        if (r < rmin) r = double.NegativeInfinity;
                        else hits++;
                    }

                    ranges.Add(J.N(r));
                }
            }

            return new JsonObject
            {
                ["valid"] = true,
                ["frame"] = Name,
                ["angle_min"] = J.N(AngleMin),
                ["angle_max"] = J.N(AngleMin + (Samples - 1) * Increment),
                ["angle_increment"] = J.N(Increment),
                ["range_min"] = J.N(rmin),
                ["range_max"] = J.N(rmax),
                ["layers"] = Layers,
                ["vfov"] = J.N(vfov),
                ["elevation_min"] = J.N(Layers > 1 ? low : 0),
                ["hits"] = hits,
                ["ranges"] = ranges
            };
        }
    }

    /// <summary>Single-beam range finder along the sensor's +x (IR / ToF / sonar without the part).</summary>
    public sealed class RangeSensor : MountedSensor
    {
        public RangeSensor(SimRunner runner, SensorSpec spec) : base(runner, spec)
        {
        }

        public override JsonObject Read()
        {
            if (!TryPose(out var p, out var q, out _)) return new JsonObject { ["valid"] = false };
            double rmax = Spec.Num("range_max", 4.0), rmin = Spec.Num("range_min", 0.02);
            // [d20-9] an IR or ToF beam is light: through glass (a pane square on returns it); "sound": true, the first echo of a sonar's beam
            string? own = J.Bool(Spec.Params, "ignore_own", true) ? Spec.Object : null;
            var axis = q.Rotate(Vec3.UnitX);
            bool hit;
            double far;
            string? met;
            int samples = (int)Spec.Num("samples", 1), layers = (int)Spec.Num("layers", 1);
            if (samples * layers > 1) hit = Nearest(out far, out met);   // [robot-algilayici] a beam as wide as its description says
            else if (J.Bool(Spec.Params, "sound", false)) hit = Runner.Echo(p, axis, rmax, own, out far, out met);
            else
            {
                hit = Runner.RaycastOptical(p, axis, rmax, own, Optics.ReturnAngle, out var h, out _);
                (far, met) = (h.Distance, h.Body != null ? Runner.LabelOf(h.Body).Id : null);
                if (Runner.RaycastCloth(p, axis, hit ? far : rmax, out var cloth, out string sheet)) (hit, far, met) = (true, cloth.Distance, sheet);
            }

            double r = hit ? far + Noise.Gaussian(Spec.Num("noise", 0)) : double.NaN;
            // [sensor-check] closer than its least the sensor gives no distance (a real one reads nothing or garbage there):
            // not valid, said why; nothing within its most: valid, no distance (sensor_msgs/Range's convention)
            string status = !hit || r > rmax ? "no_return" : r < rmin ? "below_min" : "ok";
            return new JsonObject
            {
                ["valid"] = status != "below_min",
                ["status"] = status,
                ["frame"] = Name,
                ["range"] = status == "ok" ? J.N(r) : null,
                ["range_min"] = J.N(rmin),
                ["range_max"] = J.N(rmax),
                ["hit_object"] = status == "ok" ? met : null
            };

            // The nearest thing among the beam's rays: light goes through glass, sound comes back from it.
            bool Nearest(out double nearest, out string? what)
            {
                (nearest, what) = (double.PositiveInfinity, null);
                bool sound = J.Bool(Spec.Params, "sound", false);
                double a0 = Spec.Num("angle_min", 0), a1 = Spec.Num("angle_max", 0), e0 = Spec.Num("elevation_min", 0), e1 = Spec.Num("elevation_max", 0);
                for (int k = 0; k < layers; k++)
                {
                    double el = layers > 1 ? e0 + (e1 - e0) * k / (layers - 1) : (e0 + e1) / 2;
                    for (int i = 0; i < samples; i++)
                    {
                        double a = samples > 1 ? a0 + (a1 - a0) * i / (samples - 1) : (a0 + a1) / 2;
                        var ray = q.Rotate(new Vec3(Math.Cos(el) * Math.Cos(a), Math.Cos(el) * Math.Sin(a), Math.Sin(el)));
                        double least = Math.Min(rmax, nearest);
                        if (sound ? Runner.Raycast(p, ray, least, own, out var h) : Runner.RaycastOptical(p, ray, least, own, Optics.ReturnAngle, out h, out _))
                            if (h.Distance < nearest) (nearest, what) = (h.Distance, h.Body != null ? Runner.LabelOf(h.Body).Id : null);
                        if (Runner.RaycastCloth(p, ray, Math.Min(rmax, nearest), out var cloth, out string sheet) && cloth.Distance < nearest) (nearest, what) = (cloth.Distance, sheet);
                    }
                }

                return !double.IsPositiveInfinity(nearest);
            }
        }
    }

    /// <summary>
    /// IR reflectance (line track) of what lies under the sensor, along its own −z: 0 = black, ~0.85 = white floor. A sheet of paper
    /// or a ramp under it is what it reads, and with nothing within a metre no light comes back: 0, as from a black line.
    /// </summary>
    public sealed class LineSensor : MountedSensor
    {
        public LineSensor(SimRunner runner, SensorSpec spec) : base(runner, spec)
        {
        }

        public override JsonObject Read()
        {
            if (!TryPose(out var p, out var q, out _)) return new JsonObject { ["valid"] = false };
            var down = q.Rotate(-Vec3.UnitZ);
            double r = 0;
            bool met = Runner.RaycastOptical(p, down, 1, Spec.Object, 0, out var hit, out double through);
            if (!met) met = Runner.RaycastOptical(p - down * 0.02, down, 0.04, Spec.Object, 0, out hit, out through);   // the sensor's point in the floor itself
            if (Runner.RaycastCloth(p, down, met ? hit.Distance : 1, out var cloth, out _)) r = MechatronicSystem.Reflectance(cloth.Material ?? string.Empty);
            else if (met) r = through * (hit.Body != null ? MechatronicSystem.Reflectance(hit.Material ?? string.Empty) : Runner.Floor?.Reflectance(hit.Point.X, hit.Point.Y) ?? 0.85);
            r = Math.Max(0, Math.Min(1, r + Noise.Gaussian(Spec.Num("noise", 0))));
            return new JsonObject { ["valid"] = true, ["frame"] = Name, ["value"] = J.N(r), ["on_line"] = r < Spec.Num("threshold", 0.4) };
        }
    }

    /// <summary>[d11-9] What a ray-cast camera gives: colour, depth, the class or the object of each pixel, or the points it saw.</summary>
    public enum CameraOutput
    {
        Rgb,
        Depth,
        Segmentation,
        Instance,
        Points,

        /// <summary>[ai-goruntu-kanallari] The surface normal in the world frame, float32 x y z.</summary>
        Normal,

        /// <summary>[ai-goruntu-kanallari] The material's id (mono16), its names in the reading's "materials".</summary>
        Material,

        /// <summary>[ai-goruntu-kanallari] How fast the seen point moves across the picture, float32 du/dt dv/dt (pixels a second).</summary>
        Motion
    }

    /// <summary>
    /// Pinhole camera rendered by ray casting (flat colours, one light): RGB8, depth (float32 metres along the optical
    /// axis, as a depth camera's picture and ROS's: a pixel's point is ((u − cx) / fx, (v − cy) / fy, 1) · depth), [d11-9] semantic
    /// segmentation and instance masks (mono16 ids with their legend) or [d11-3] a point cloud (float32 x, y, z in the
    /// world frame), row-major from the top-left, base64 in "data". The camera looks along the sensor's +x, +z up.
    /// Meant for learning pipelines (low resolution), not for photorealism.
    /// </summary>
    public sealed class RayCamera : MountedSensor
    {
        private readonly CameraOutput _output;

        public RayCamera(SimRunner runner, SensorSpec spec, bool depth) : this(runner, spec, depth ? CameraOutput.Depth : CameraOutput.Rgb)
        {
        }

        public RayCamera(SimRunner runner, SensorSpec spec, CameraOutput output) : base(runner, spec)
        {
            _output = output;
        }

        private int Width => (int)Spec.Num("width", 64);   // [sensor-check] 1 … 640, refused outside (SensorRegistry.Check)
        private int Height => (int)Spec.Num("height", 48);   // 1 … 480

        public override JsonObject Describe()
        {
            var d = base.Describe();
            d["width"] = Width;
            d["height"] = Height;
            d["fov_deg"] = J.N(Spec.Num("fov_deg", 60));
            d["encoding"] = Encoding(_output);
            if (!Lens.IsNone) d["distortion"] = LensOf(Lens);
            if (Spec.Num("exposure_ms", 0) > 0) d["exposure_ms"] = J.N(Spec.Num("exposure_ms", 0));
            return d;
        }

        public override JsonObject Read()
        {
            if (!TryPose(out var p, out var q, out var body)) return new JsonObject { ["valid"] = false };
            string? ignore = Spec.Declared == null && J.Bool(Spec.Params, "ignore_own", true) ? Spec.Object : null;
            double fov = Spec.Num("fov_deg", 60), range = Spec.Num("range_max", 20), nearest = Spec.Num("range_min", 0);
            var frame = Grain(Look(p, q));
            // [d11-8] motion blur: the shutter stays open exposure_ms while the camera moves; five looks back over it, averaged
            double exposure = Spec.Num("exposure_ms", 0) / 1000;
            if (exposure <= 0 || _output != CameraOutput.Rgb || Spec.Object == null) return frame;
            var v = body.Velocity + body.AngularVelocity.Cross(p - body.Position);
            var w = body.AngularVelocity;
            if (v.Length * exposure < 1e-5 && w.Length * exposure < 1e-5) return frame;
            const int looks = 5;
            var sum = new int[Width * Height * 3];
            int taken = 0;
            for (int k = 0; k < looks; k++)
            {
                double back = -exposure * k / (looks - 1);
                var turned = w.Length > 1e-12 ? (Quat.FromAxisAngle(w.Normalized(), w.Length * back) * q).Normalized() : q;
                var look = k == 0 ? frame : Look(p + v * back, turned);
                if (look["data"] is not JsonValue data || data.GetValue<string>() is not { } b64) continue;
                var px = Convert.FromBase64String(b64);
                if (px.Length != sum.Length) continue;
                for (int i = 0; i < px.Length; i++) sum[i] += px[i];
                taken++;
            }

            if (taken == 0) return frame;
            var blurred = new byte[sum.Length];
            for (int i = 0; i < sum.Length; i++) blurred[i] = (byte)Math.Round(sum[i] / (double)taken);
            frame["data"] = Convert.ToBase64String(blurred);
            frame["exposure_ms"] = J.N(exposure * 1000);
            return frame;

            // [robot-algilayici] what is nearer than range_min is not in the picture, nor, for a robot's own camera, what it sits in
            JsonObject Look(Vec3 from, Quat turned)
            {
                var ahead = turned.Rotate(Vec3.UnitX);
                return Render(Runner, from, turned, Width, Height, fov, range, _output, ignore, Name, lens: Lens,
                    hidden: Spec.Declared != null ? RobotSensors.Around(Runner, from, from + ahead * nearest) : null,
                    section: nearest > 0 ? (from + ahead * nearest, ahead * -1.0) : ((Vec3, Vec3)?)null);
            }
        }

        /// <summary>[robot-algilayici] The picture with the sensor's noise in it: σ of 1 on each colour, σ metres on each depth.</summary>
        private JsonObject Grain(JsonObject frame)
        {
            double sigma = Spec.Num("noise", 0);
            if (sigma <= 0 || Noise.Muted || _output != CameraOutput.Rgb && _output != CameraOutput.Depth || !(frame["data"] is JsonValue data)) return frame;
            var bytes = Convert.FromBase64String(data.GetValue<string>());
            if (_output == CameraOutput.Rgb)
                for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)Math.Max(0, Math.Min(255, Math.Round(bytes[i] + 255 * Noise.Gaussian(sigma))));
            else
            {
                for (int i = 0; i + 4 <= bytes.Length; i += 4)
                {
                    float z = BitConverter.ToSingle(bytes, i);
                    if (!float.IsInfinity(z) && !float.IsNaN(z)) PutFloats(bytes, i, Math.Max(0, z + Noise.Gaussian(sigma)));
                }
            }

            frame["data"] = Convert.ToBase64String(bytes);
            return frame;
        }

        private static JsonObject LensOf(LensDistortion l) => new JsonObject { ["k1"] = J.N(l.K1), ["k2"] = J.N(l.K2), ["p1"] = J.N(l.P1), ["p2"] = J.N(l.P2) };

        /// <summary>[d11-8] The lens's distortion from the sensor's k1, k2, p1, p2 (none when not given).</summary>
        private LensDistortion Lens => new LensDistortion(Spec.Num("k1", 0), Spec.Num("k2", 0), Spec.Num("p1", 0), Spec.Num("p2", 0));

        /// <summary>
        /// [api-render] Which bodies can be on a picture's rays, by 16 × 16 pixel tile: each body's bounding sphere, boxed by a
        /// cube, projected to the picture (a convex shape in front of the camera projects inside its corners' hull; a body
        /// reaching behind it goes in every tile). A shadow's ray tests every body only when it passes through the sphere round
        /// all of them, else the ground alone (a hill's shadow). The hits are the ones a ray against every body finds.
        /// </summary>
        private sealed class RayTiles
        {
            private const int Size = 16;
            private readonly List<SceneBody>[] _tiles;
            private readonly int _across;
            private readonly List<SceneBody> _all = new List<SceneBody>();
            private static readonly List<SceneBody> None = new List<SceneBody>();
            private readonly Vec3 _centre;
            private readonly double _radius = -1;
            private readonly List<SceneBody> _seen = new List<SceneBody>();
            private readonly Quat _q;
            private readonly double _f;
            private readonly int _w, _h;

            public PhysicsScene Scene { get; }

            /// <summary><paramref name="without"/>: bodies the picture leaves out; they still stand in the light.</summary>
            public RayTiles(PhysicsScene scene, Vec3 eye, Quat q, int w, int h, double f, HashSet<SceneBody>? without)
            {
                Scene = scene;
                (_q, _f, _w, _h) = (q, f, w, h);
                _across = (w + Size - 1) / Size;
                int down = (h + Size - 1) / Size;
                _tiles = new List<SceneBody>[_across * down];
                for (int i = 0; i < _tiles.Length; i++) _tiles[i] = new List<SceneBody>();
                double lx = double.PositiveInfinity, ly = double.PositiveInfinity, lz = double.PositiveInfinity;
                double hx = double.NegativeInfinity, hy = double.NegativeInfinity, hz = double.NegativeInfinity;
                foreach (var b in scene.Bodies)
                {
                    var shape = b.EffectiveShape;
                    if (shape == null) continue;
                    double r = shape.BoundingRadius;
                    var c = b.Position;
                    if (!(r >= 0) || double.IsInfinity(r) || !double.IsFinite(c.X) || !double.IsFinite(c.Y) || !double.IsFinite(c.Z))
                    {
                        // a body without a usable bound: on every ray
                        _all.Add(b);
                        lx = ly = lz = double.NegativeInfinity;
                        hx = hy = hz = double.PositiveInfinity;
                        if (without != null && without.Contains(b)) continue;
                        foreach (var t in _tiles) t.Add(b);
                        _seen.Add(b);
                        continue;
                    }

                    _all.Add(b);
                    lx = Math.Min(lx, c.X - r); ly = Math.Min(ly, c.Y - r); lz = Math.Min(lz, c.Z - r);
                    hx = Math.Max(hx, c.X + r); hy = Math.Max(hy, c.Y + r); hz = Math.Max(hz, c.Z + r);
                    if (without != null && without.Contains(b)) continue;
                    _seen.Add(b);
                    double u0 = double.PositiveInfinity, u1 = double.NegativeInfinity, v0 = double.PositiveInfinity, v1 = double.NegativeInfinity;
                    bool behind = false;
                    for (int k = 0; k < 8 && !behind; k++)
                    {
                        var corner = new Vec3(c.X + ((k & 1) != 0 ? r : -r), c.Y + ((k & 2) != 0 ? r : -r), c.Z + ((k & 4) != 0 ? r : -r));
                        var local = q.InverseRotate(corner - eye);   // +x ahead, +y left, +z up
                        if (local.X <= 1e-6)
                        {
                            behind = true;
                            break;
                        }

                        double pu = w / 2.0 - f * local.Y / local.X - 0.5, pv = h / 2.0 - f * local.Z / local.X - 0.5;
                        u0 = Math.Min(u0, pu); u1 = Math.Max(u1, pu);
                        v0 = Math.Min(v0, pv); v1 = Math.Max(v1, pv);
                    }

                    int tx0 = 0, tx1 = _across - 1, ty0 = 0, ty1 = down - 1;
                    if (!behind)
                    {
                        if (u1 < -1 || v1 < -1 || u0 > w + 1 || v0 > h + 1) continue;   // off the picture: on no pixel's ray
                        tx0 = Math.Max(0, (int)Math.Floor((u0 - 1) / Size)); tx1 = Math.Min(_across - 1, (int)Math.Floor((u1 + 1) / Size));
                        ty0 = Math.Max(0, (int)Math.Floor((v0 - 1) / Size)); ty1 = Math.Min(down - 1, (int)Math.Floor((v1 + 1) / Size));
                    }

                    for (int ty = ty0; ty <= ty1; ty++)
                        for (int tx = tx0; tx <= tx1; tx++) _tiles[ty * _across + tx].Add(b);
                }

                if (_all.Count > 0 && hx >= lx && double.IsFinite(hx - lx) && double.IsFinite(hy - ly) && double.IsFinite(hz - lz))
                {
                    _centre = new Vec3((lx + hx) / 2, (ly + hy) / 2, (lz + hz) / 2);
                    _radius = new Vec3(hx - lx, hy - ly, hz - lz).Length / 2;
                }
                else if (_all.Count > 0) _radius = double.PositiveInfinity;
            }

            public IReadOnlyList<SceneBody> At(int u, int v) => _tiles[(v / Size) * _across + u / Size];

            /// <summary>The bodies that can be on a ray from the eye (a bent lens's, not its pixel's own); past the picture's edges all of them.</summary>
            public IReadOnlyList<SceneBody> Along(Vec3 ray)
            {
                var local = _q.InverseRotate(ray);
                if (local.X <= 1e-6) return _seen;
                double u = _w / 2.0 - _f * local.Y / local.X - 0.5, v = _h / 2.0 - _f * local.Z / local.X - 0.5;
                return u >= 0 && v >= 0 && u <= _w - 1 && v <= _h - 1 ? At((int)u, (int)v) : _seen;
            }

            /// <summary>Whether anything stands between <paramref name="from"/> and the light (within 50 m).</summary>
            public bool Shadowed(Vec3 from, Vec3 light)
            {
                bool near = false;
                if (_radius > 0)
                {
                    if (double.IsPositiveInfinity(_radius)) near = true;
                    else
                    {
                        var oc = _centre - from;
                        double tc = oc.Dot(light);
                        near = tc >= -_radius && tc - _radius <= 50 && (oc - light * tc).LengthSquared <= _radius * _radius;
                    }
                }

                return Scene.RaycastAmong(from, light, 50, out _, near ? _all : None);
            }
        }

        /// <summary>The reading's encoding for an output: rgb8, 32FC1 (metres), mono16 (ids) or xyz32 (points).</summary>
        public static string Encoding(CameraOutput output) => output switch
        {
            CameraOutput.Depth => "32FC1",
            CameraOutput.Segmentation or CameraOutput.Instance or CameraOutput.Material => "mono16",
            CameraOutput.Normal => "32FC3",
            CameraOutput.Motion => "32FC2",
            CameraOutput.Points => "xyz32",
            _ => "rgb8",
        };

        /// <summary>[d11-9] The classes a segmentation gives, by id: nothing (the sky), the floor, then each kind of object.</summary>
        public static IReadOnlyList<string> Classes { get; } =
            new[] { "none", "floor" }.Concat(Enum.GetNames(typeof(WorldObjectKind)).Select(n => n.ToLowerInvariant())).Concat(new[] { "object" }).ToArray();

        public static JsonObject Render(SimRunner runner, Vec3 p, Quat q, int w, int h, double fovDeg, double max, bool depth, string? ignore, string frame,
            Func<SceneBody?, (double R, double G, double B)?>? tint = null) =>
            Render(runner, p, q, w, h, fovDeg, max, depth ? CameraOutput.Depth : CameraOutput.Rgb, ignore, frame, tint);

        /// <summary>
        /// [api-render] One frame from <paramref name="p"/> looking along <paramref name="q"/>'s +x (+z up), as a camera
        /// reading: the sensor's own, and the API's free view (render.frame). <paramref name="tint"/> gives a body another
        /// colour than its own (an overlay: temperature, stress); null keeps its own. <paramref name="shadows"/> darkens what
        /// a body stands between the light and (a ray to the light from every lit point): the replay's pictures and videos,
        /// where a falling sheet's shadow on the floor shows how high it is.
        /// </summary>
        /// <summary>[render-kamera-kalan] Draws on one core (the picture is the same either way; a test compares the two).</summary>
        public static bool SingleCore { get; set; }

        /// <summary>
        /// [kaynak-yonetimi] The threads a picture drawn on this thread takes for its rows, this one included, apart from the
        /// shared pool (the render queue's: while a heavy run holds the pool, its pictures would wait for the run's end). 0: the pool's.
        /// </summary>
        [ThreadStatic] internal static int OwnCores;

        /// <summary>A picture's rows on the shared pool, or on as many threads of their own as <see cref="OwnCores"/>.</summary>
        internal static void Rows(int count, Action<int> row)
        {
            if (OwnCores <= 0)
            {
                System.Threading.Tasks.Parallel.For(0, count, row);
                return;
            }

            int next = -1;
            Exception? error = null;
            void Take()
            {
                try
                {
                    for (int k; System.Threading.Volatile.Read(ref error) == null && (k = System.Threading.Interlocked.Increment(ref next)) < count;) row(k);
                }
                catch (Exception ex)
                {
                    System.Threading.Interlocked.CompareExchange(ref error, ex, null);
                }
            }

            var others = new System.Threading.Thread[Math.Max(0, Math.Min(OwnCores, count) - 1)];
            for (int i = 0; i < others.Length; i++)
            {
                others[i] = new System.Threading.Thread(Take) { IsBackground = true, Name = "render.queue" };
                others[i].Start();
            }

            Take();
            foreach (var t in others) t.Join();
            if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        public static JsonObject Render(SimRunner runner, Vec3 p, Quat q, int w, int h, double fovDeg, double max, CameraOutput output, string? ignore, string frame,
            Func<SceneBody?, (double R, double G, double B)?>? tint = null, bool shadows = false, Vec3? lightTo = null, double exposure = 1, LensDistortion lens = default,
            double orthoHeight = 0, ISet<string>? hidden = null, (Vec3 Point, Vec3 Normal)? section = null,
            Func<SceneBody?, Vec3, (double R, double G, double B)?>? tintAt = null, bool gpu = false, int? real = null, Compute.ComputeDevice? device = null)
        {
            bool lifelike = real != null;   // [arac-resmi] the shapes a realistic picture shows, for its masks and its depth as well
            gpu &= !lifelike;
            double fov = fovDeg * Math.PI / 180;
            // [render-kamera] an orthographic camera: parallel rays from a plane orthoHeight high, the pixels that many metres apart
            bool ortho = orthoHeight > 0;
            double metresPerPixel = ortho ? orthoHeight / h : 0;
            // [robot-algilayici] What the picture leaves out, the hidden objects and the camera's own assembly, found once for all
            // its rays (each pixel's ray gathered the assembly anew: 14 times the time), and left out of what is drawn as a mesh
            // too: a camera on a CAD part saw the inside of that part's own mesh.
            HashSet<SceneBody>? without = null;
            if ((hidden != null || ignore != null) && runner is WorldRunner { Physics: { } leaving } mine)
            {
                without = ignore != null ? mine.AssemblyOf(ignore) : new HashSet<SceneBody>();
                foreach (var b in leaving.Settled().Scene.Bodies)
                    if (mine.LabelOf(b).Id is var id && (hidden != null && hidden.Contains(id) || string.Equals(id, ignore, StringComparison.OrdinalIgnoreCase))) without.Add(b);
                var ids = new HashSet<string>(hidden ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
                foreach (var b in without) ids.Add(mine.LabelOf(b).Id);
                (hidden, ignore) = (ids, null);
            }

            bool shown(SceneBody b) => without != null ? !without.Contains(b) : hidden == null || !hidden.Contains(runner.LabelOf(b).Id);
            double f = w / 2.0 / Math.Tan(fov / 2);
            var floor = runner.Floor;
            // [d11-11] the direction to the light and the exposure: varied per picture, a dataset's light is not one light
            var light = lightTo is { } to && to.Length > 1e-9 ? to.Normalized() : new Vec3(-0.35, 0.45, 1).Normalized();
            int bpp = output switch { CameraOutput.Depth => 4, CameraOutput.Segmentation or CameraOutput.Instance or CameraOutput.Material => 2, CameraOutput.Points => 0, CameraOutput.Normal => 12, CameraOutput.Motion => 8, _ => 3 };
            var materialNames = new System.Collections.Concurrent.ConcurrentDictionary<int, string>();
            byte[] data = new byte[w * h * bpp];
            var points = output == CameraOutput.Points ? new List<float>() : null;
            // [d11-9] the objects by a number that stays from frame to frame: the world's own order, then as they are seen
            var instances = new Dictionary<string, (int Id, string Name)>(StringComparer.OrdinalIgnoreCase);
            if (output == CameraOutput.Instance && runner is WorldRunner wr)
                foreach (var o in wr.World.Objects) instances[o.Id] = (instances.Count + 1, o.Name);
            var seen = new SortedSet<int>();
            // [basliksiz-render-kumas] cloths, liquids and open water as the app draws them this moment
            var surfaces = runner.VisualSurfaces(lifelike).Where(s => (hidden == null || !hidden.Contains(s.Key)) && !(lifelike && string.Equals(s.Key, ignore, StringComparison.OrdinalIgnoreCase))).ToList();
            var drawnAsMesh = new HashSet<string>(surfaces.Where(s => s.ReplacesBody).Select(s => s.Key), StringComparer.OrdinalIgnoreCase);
            Func<SceneBody, bool> notDrawnAsMesh = b => !drawnAsMesh.Contains(runner.LabelOf(b).Id) && shown(b);
            // [api-render] a world's picture tests on each pixel only the bodies that can be on its tile's rays (the same hits);
            // through a bent lens those of the tile its ray goes through, and past the pinhole's edges every body
            RayTiles? tiles = null;
            if (!ortho && runner is WorldRunner { Physics: { Scene: { } scene } })
            {
                // a hull drawn as its mesh is no hit of its own: left out from the start, not met and then cast past
                var skipped = without;
                if (drawnAsMesh.Count > 0)
                {
                    skipped = new HashSet<SceneBody>(without ?? Enumerable.Empty<SceneBody>());
                    foreach (var b in scene.Bodies)
                        if (drawnAsMesh.Contains(runner.LabelOf(b).Id)) skipped.Add(b);
                }

                tiles = new RayTiles(scene, p, q, w, h, f, skipped);
            }

            // [render-kamera-kalan] rows on every core: each pixel depends on nothing but the scene, so the picture is the one
            // a single core draws, bit for bit; the classes seen and the points come back row by row, in order
            var rowSeen = new List<int>[h];
            var rowPoints = points != null ? new List<float>[h] : null;
            var axis = q.Rotate(Vec3.UnitX);
            // The pixel's ray: its start, direction and reach, and where a section makes it start (its distance from the camera).
            // No reach at all (−∞): a pixel past what the lens can bend in, no light falls on it.
            (Vec3 From, Vec3 Ray, double RayMax, double StartT) PixelRay(int u, int v)
            {
                // [d11-8] through the lens: the pixel's pinhole direction is where the lens takes its light from
                double nx = (u + 0.5 - w / 2.0) / f, ny = (v + 0.5 - h / 2.0) / f;
                bool lit = lens.TryUndistort(nx, ny, out nx, out ny);
                var ray = q.Rotate(new Vec3(1, -nx, -ny).Normalized());
                var from = p;
                if (ortho)
                {
                    from = p + q.Rotate(new Vec3(0, -(u + 0.5 - w / 2.0) * metresPerPixel, -(v + 0.5 - h / 2.0) * metresPerPixel));
                    ray = q.Rotate(new Vec3(1, 0, 0));
                }

                // [render-kamera] a section: what is on the normal's side of the plane is cut away, the ray starts where it
                // enters the kept side and ends where it would leave it (its distance still from the camera)
                double startT = 0, rayMax = max;
                if (section is { } cut)
                {
                    double s0 = cut.Normal.Dot(from - cut.Point), dn = cut.Normal.Dot(ray);
                    if (s0 > 0)
                    {
                        if (dn >= -1e-12) startT = double.PositiveInfinity;   // it never comes back to the kept side
                        else startT = s0 / -dn;
                    }
                    else if (dn > 1e-12) rayMax = Math.Min(rayMax, -s0 / dn);
                    if (startT > 0 && double.IsFinite(startT)) from += ray * startT;
                    rayMax -= double.IsFinite(startT) ? startT : rayMax;
                }

                return (from, ray, lit ? rayMax : double.NegativeInfinity, startT);
            }

            // [per-gpu] a render's first rays, every pixel's at once, on the GPU (the app's: Settings → Hesap aygıtı); the rest of
            // each pixel (glass, meshes drawn in place of hulls, cloths and liquids, shading) as below
            using var first = gpu && runner is WorldRunner gw && gw.Physics?.Scene is { } gscene && SceneRaysGpu.Shared(device) is { } rays
                ? !ortho && lens.IsNone && section == null
                    ? rays.CastCamera(gscene, p, q, w, h, f, max, without != null ? shown : null)   // the rays made on the GPU
                    : rays.Cast(gscene, PixelRays(), without != null ? shown : null)
                : null;

            SceneRay[] PixelRays()
            {
                var batch = new SceneRay[w * h];
                Rows(h, v =>
                {
                    for (int u = 0; u < w; u++)
                    {
                        var (from, ray, rayMax, _) = PixelRay(u, v);
                        batch[v * w + u] = new SceneRay(from, ray, Math.Max(0, rayMax));
                    }
                });
                return batch;
            }

            // [resim-yarisi] What the world has not numbered (an arena's wall, a vehicle's part) is numbered as it is first seen, row by row
            // from the top. The rows are drawn side by side: each counts its own down from the largest number and they are given theirs after
            // (they went into one table at once: it could break, or give two things one number).
            var rowNew = new List<(string Key, string Name)>?[output == CameraOutput.Instance ? h : 0];
            int InstanceId(int v, string key, string name)
            {
                if (instances.TryGetValue(key, out var known)) return known.Id;
                var own = rowNew[v] ??= new List<(string, string)>();
                int at = own.FindIndex(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
                if (at < 0)
                {
                    at = own.Count;
                    own.Add((key, name));
                }

                return ushort.MaxValue - at;
            }

            void NumberNew()
            {
                for (int v = 0; v < rowNew.Length; v++)
                {
                    if (!(rowNew[v] is { } own)) continue;
                    var ids = new int[own.Count];
                    for (int i = 0; i < ids.Length; i++)
                    {
                        if (!instances.TryGetValue(own[i].Key, out var inst)) instances[own[i].Key] = inst = (instances.Count + 1, own[i].Name);
                        ids[i] = inst.Id;
                    }

                    int Given(int id) => ushort.MaxValue - id is var i && i < ids.Length ? ids[i] : id;
                    var seenRow = rowSeen[v];
                    for (int i = 0; i < seenRow.Count; i++) seenRow[i] = Given(seenRow[i]);
                    for (int k = v * w * 2; k < (v + 1) * w * 2; k += 2)
                    {
                        int id = Given(data[k] | data[k + 1] << 8);
                        data[k] = (byte)(id & 0xFF);
                        data[k + 1] = (byte)(id >> 8);
                    }
                }
            }

            void Row(int v)
            {
                var seenRow = rowSeen[v] = new List<int>();
                var pointsRow = rowPoints != null ? rowPoints[v] = new List<float>() : null;
                for (int u = 0; u < w; u++)
                {
                    var (from, ray, rayMax, startT) = PixelRay(u, v);
                    if (double.IsNegativeInfinity(rayMax))
                    {
                        if (output == CameraOutput.Depth) PutFloats(data, (v * w + u) * bpp, double.PositiveInfinity);
                        else if (output == CameraOutput.Normal) PutFloats(data, (v * w + u) * bpp, double.NaN, double.NaN, double.NaN);
                        continue;   // black, nothing there
                    }

                    SceneRayHit hh = default;
                    bool hit = rayMax > 0 && (first != null ? first.Hit(v * w + u, from, ray, rayMax, out hh)
                        : tiles != null ? tiles.Scene.RaycastAmong(from, ray, rayMax, out hh, lens.IsNone ? tiles.At(u, v) : tiles.Along(ray))
                        : hidden != null ? runner.RaycastWhere(from, ray, rayMax, shown, out hh) : runner.Raycast(from, ray, rayMax, ignore, out hh));
                    // [basliksiz-render-kumas] a CAD part's hull: past it, to its own mesh (a surface) and what is behind
                    if (hit && hh.Body != null && drawnAsMesh.Count > 0 && !notDrawnAsMesh(hh.Body))
                        hit = runner.RaycastWhere(from, ray, rayMax, notDrawnAsMesh, out hh);
                    int k = (v * w + u) * bpp;
                    // [d20-9] a clear body in the way: what is behind it, and how much of its light gets through
                    double clear = hit && hh.Body != null ? Optics.Of(hh.Body) : 0;
                    SceneRayHit behind = default;
                    bool behindHit = false;
                    double through = 0;
                    if (clear > 0 && output != CameraOutput.Segmentation && output != CameraOutput.Instance)
                    {
                        behindHit = without != null && tiles != null ? tiles.Scene.RaycastOptical(from, ray, rayMax, out behind, out through, shown, true, 0)
                            : runner.RaycastOptical(from, ray, rayMax, ignore, 0, out behind, out through);
                        if (output == CameraOutput.Depth || output == CameraOutput.Points)
                        {
                            hit = behindHit;   // a depth camera's light goes through glass too
                            hh = behind;
                        }
                    }

                    // [basliksiz-render-kumas] a cloth, a liquid or open water nearer than the body: what the pixel sees
                    VisualSurface? seenSurface = null;
                    RayHit surfaceHit = default;
                    // through a clear body (water in a glass) to what is behind it; a picture of classes sees the glass
                    bool throughGlass = clear > 0 && output != CameraOutput.Segmentation && output != CameraOutput.Instance;
                    double reach = !hit ? rayMax : throughGlass ? (behindHit ? behind.Distance : rayMax) : hh.Distance;
                    foreach (var s in surfaces)
                    {
                        if (!s.Raycast(from, ray, reach, out var sh) || sh.Distance >= reach) continue;
                        reach = sh.Distance;
                        seenSurface = s;
                        surfaceHit = sh;
                    }

                    if (seenSurface != null)
                    {
                        var n = surfaceHit.Normal.Dot(ray) > 0 ? -surfaceHit.Normal : surfaceHit.Normal;   // the side the camera sees
                        int sk = (v * w + u) * bpp;
                        switch (output)
                        {
                            case CameraOutput.Depth:
                            {
                                var bytes = BitConverter.GetBytes((float)((surfaceHit.Distance + startT) * ray.Dot(axis)));
                                if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
                                Buffer.BlockCopy(bytes, 0, data, sk, 4);
                                continue;
                            }

                            case CameraOutput.Points:
                                pointsRow!.Add((float)surfaceHit.Point.X);
                                pointsRow!.Add((float)surfaceHit.Point.Y);
                                pointsRow!.Add((float)surfaceHit.Point.Z);
                                continue;

                            case CameraOutput.Normal:
                                PutFloats(data, sk, n.X, n.Y, n.Z);
                                continue;

                            case CameraOutput.Motion:
                                PutFloats(data, sk, 0, 0);
                                continue;

                            case CameraOutput.Material:
                            {
                                int mid = MaterialId(seenSurface.Class, materialNames);
                                data[sk] = (byte)(mid & 0xFF);
                                data[sk + 1] = (byte)(mid >> 8);
                                continue;
                            }

                            case CameraOutput.Segmentation:
                            case CameraOutput.Instance:
                            {
                                int id;
                                if (output == CameraOutput.Segmentation)
                                {
                                    int c = Array.IndexOf((string[])Classes, seenSurface.Class);
                                    id = c >= 0 ? c : Classes.Count - 1;
                                }
                                else
                                {
                                    id = InstanceId(v, seenSurface.Key, seenSurface.Name);
                                }

                                seenRow.Add(id);
                                data[sk] = (byte)(id & 0xFF);
                                data[sk + 1] = (byte)(id >> 8);
                                continue;
                            }
                        }

                        var at = new SceneRayHit { Distance = surfaceHit.Distance, Point = surfaceHit.Point, Normal = n };
                        var (sr, sg, sb) = Lit(seenSurface.ColourAt(surfaceHit), at, ray);
                        bool inGlass = throughGlass && hit && surfaceHit.Distance > hh.Distance;
                        if (seenSurface.Opacity < 1)
                        {
                            // a clear liquid: its colour where it is opaque, what is behind it where the light gets through
                            var back = inGlass ? Shade(behindHit, behind) : Shade(hit, hh);
                            double a = seenSurface.Opacity;
                            (sr, sg, sb) = (a * sr + (1 - a) * back.R, a * sg + (1 - a) * back.G, a * sb + (1 - a) * back.B);
                        }

                        if (inGlass)
                        {
                            // [d20-9] seen through the glass: its own colour where it reflects
                            var glass = Shade(true, hh);
                            (sr, sg, sb) = (through * sr + (1 - through) * glass.R, through * sg + (1 - through) * glass.G, through * sb + (1 - through) * glass.B);
                        }

                        data[sk] = ToByte(sr * exposure);
                        data[sk + 1] = ToByte(sg * exposure);
                        data[sk + 2] = ToByte(sb * exposure);
                        continue;
                    }

                    switch (output)
                    {
                        case CameraOutput.Normal:
                        {
                            var nn = hit ? (hh.Normal.Dot(ray) > 0 ? -hh.Normal : hh.Normal) : new Vec3(double.NaN, double.NaN, double.NaN);
                            PutFloats(data, k, nn.X, nn.Y, nn.Z);
                            continue;
                        }

                        case CameraOutput.Material:
                        {
                            int mid = hit ? MaterialId(string.IsNullOrEmpty(hh.Material) ? (hh.Body == null ? "ground" : "default") : hh.Material, materialNames) : 0;
                            data[k] = (byte)(mid & 0xFF);
                            data[k + 1] = (byte)(mid >> 8);
                            continue;
                        }

                        case CameraOutput.Motion:
                        {
                            double du = 0, dv = 0;
                            if (hit && hh.Body != null)
                            {
                                // the point's velocity (the body's, turning) seen by a still camera: the pinhole's projection, differentiated
                                var vel = hh.Body.Velocity + hh.Body.AngularVelocity.Cross(hh.Point - hh.Body.Position);
                                var c = q.InverseRotate(hh.Point - p);
                                var vc = q.InverseRotate(vel);
                                if (ortho) (du, dv) = (-vc.Y / metresPerPixel, -vc.Z / metresPerPixel);
                                else if (c.X > 1e-9)
                                {
                                    du = -f * (vc.Y * c.X - c.Y * vc.X) / (c.X * c.X);
                                    dv = -f * (vc.Z * c.X - c.Z * vc.X) / (c.X * c.X);
                                }
                            }

                            PutFloats(data, k, du, dv);
                            continue;
                        }

                        case CameraOutput.Depth:
                        {
                            // from the camera, a section's start included, along its axis: what fx, fy, cx and cy make a point of
                            float dist = hit ? (float)((hh.Distance + startT) * ray.Dot(axis)) : float.PositiveInfinity;
                            var bytes = BitConverter.GetBytes(dist);
                            if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
                            Buffer.BlockCopy(bytes, 0, data, k, 4);
                            continue;
                        }

                        case CameraOutput.Points:
                            if (hit)
                            {
                                pointsRow!.Add((float)hh.Point.X);
                                pointsRow!.Add((float)hh.Point.Y);
                                pointsRow!.Add((float)hh.Point.Z);
                            }

                            continue;

                        case CameraOutput.Segmentation:
                        case CameraOutput.Instance:
                        {
                            int id = 0;
                            if (hit && hh.Body == null) id = output == CameraOutput.Segmentation ? 1 : 0;   // the floor: a class of its own, no instance
                            else if (hit)
                            {
                                var (cls, key, name) = runner.LabelOf(hh.Body!);
                                if (output == CameraOutput.Segmentation)
                                {
                                    int c = Array.IndexOf((string[])Classes, cls);
                                    id = c >= 0 ? c : Classes.Count - 1;
                                }
                                else
                                {
                                    id = InstanceId(v, key, name);
                                }
                            }

                            seenRow.Add(id);
                            data[k] = (byte)(id & 0xFF);
                            data[k + 1] = (byte)(id >> 8);
                            continue;
                        }
                    }

                    (double R, double G, double B) Shade(bool any, SceneRayHit at)
                    {
                        double r, g, b;
                        if (!any)
                        {
                            double t = Math.Max(0, Math.Min(1, ray.Z * 2 + 0.3));
                            return (0.62 + 0.2 * t, 0.72 + 0.15 * t, 0.86 + 0.1 * t);
                        }

                        if (at.Body == null && at.Normal.Z > 0.8)
                        {
                            // Floor: track lines from the arena, otherwise a light checker of 25 cm tiles.
                            double refl = floor != null ? floor.Reflectance(at.Point.X, at.Point.Y) : (((int)Math.Floor(at.Point.X / 0.25) + (int)Math.Floor(at.Point.Y / 0.25)) & 1) == 0 ? 0.62 : 0.55;
                            (r, g, b) = (refl, refl, refl * 0.98);
                        }
                        else
                        {
                            // [render-olay-kalan] a colour at the very point (a part's temperature field), else the body's
                            (r, g, b) = tintAt?.Invoke(at.Body, at.Point) ?? tint?.Invoke(at.Body) ?? runner.ColorOf(at.Body);
                        }

                        return Lit((r, g, b), at, ray);
                    }

                    (double R, double G, double B) Lit((double R, double G, double B) colour, SceneRayHit at, Vec3 dir)
                    {
                        var (r, g, b) = colour;
                        double lit = Math.Max(0, at.Normal.Dot(light));
                        if (shadows && lit > 0 && (tiles != null ? tiles.Shadowed(at.Point + at.Normal * 1e-4, light) : runner.Raycast(at.Point + at.Normal * 1e-4, light, 50, null, out _))) lit = 0;
                        double shade = 0.45 + 0.55 * lit;
                        double fog = Math.Min(1, at.Distance / max);
                        return (r * shade * (1 - fog * 0.5) + 0.75 * fog * 0.5, g * shade * (1 - fog * 0.5) + 0.8 * fog * 0.5, b * shade * (1 - fog * 0.5) + 0.88 * fog * 0.5);
                    }

                    var (r, g, b) = Shade(hit, hh);
                    if (clear > 0)
                    {
                        // [d20-9] the glass's own colour where it reflects, what is behind it where it lets the light through
                        var back = Shade(behindHit, behind);
                        (r, g, b) = (through * back.R + (1 - through) * r, through * back.G + (1 - through) * g, through * back.B + (1 - through) * b);
                    }

                    data[k] = ToByte(r * exposure);
                    data[k + 1] = ToByte(g * exposure);
                    data[k + 2] = ToByte(b * exposure);
                }
            }

            string? drawnOn = null;
            if (lifelike && output == CameraOutput.Rgb)   // [bas-isik] real surfaces and light (RealLook), by this seed
            {
                Func<SceneBody?, Vec3, (double R, double G, double B)?>? paint = tintAt == null && tint == null ? null : (b, at) => tintAt?.Invoke(b, at) ?? tint?.Invoke(b);
                var look = new RealLook(runner, surfaces, b => notDrawnAsMesh(b) && (ignore == null || !string.Equals(b.Id, ignore, StringComparison.Ordinal)), paint, light, max, 1 / f, real!.Value)
                    { Card = SkyRaysGpu.Shared(device), Always = device == Compute.ComputeDevice.Gpu };
                data = look.Picture(w, h, PixelRay, exposure, SingleCore);
                drawnOn = look.DrawnOn;
                for (int v = 0; v < h; v++) rowSeen[v] = new List<int>();
            }
            else if (!SingleCore && w * h >= 4096 && Environment.ProcessorCount > 1)
                Rows(h, Row);
            else
                for (int v = 0; v < h; v++) Row(v);
            NumberNew();
            for (int v = 0; v < h; v++)
            {
                foreach (int id in rowSeen[v]) seen.Add(id);
                if (rowPoints != null) points!.AddRange(rowPoints[v]);
            }

            var reading = new JsonObject
            {
                ["valid"] = true,
                ["frame"] = frame,
                ["width"] = w,
                ["height"] = h,
                ["encoding"] = Encoding(output),
                ["step"] = w * bpp,
                ["fx"] = J.N(f),
                ["fy"] = J.N(f),
                ["cx"] = J.N(w / 2.0 - 0.5),   // a pixel's centre is at its whole number (OpenCV, ROS)
                ["cy"] = J.N(h / 2.0 - 0.5),
            };
            if (drawnOn != null) reading["device"] = drawnOn;   // [bas-gpu]
            if (!lens.IsNone) reading["distortion"] = LensOf(lens);
            if (ortho)
            {
                reading["projection"] = "orthographic";
                reading["metres_per_pixel"] = J.N(metresPerPixel);
            }
            if (points != null)
            {
                var raw = new byte[points.Count * 4];
                for (int i = 0; i < points.Count; i++)
                {
                    var bytes = BitConverter.GetBytes(points[i]);
                    if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
                    Buffer.BlockCopy(bytes, 0, raw, i * 4, 4);
                }

                reading["count"] = points.Count / 3;
                reading["data"] = Convert.ToBase64String(raw);
                return reading;
            }

            reading["data"] = Convert.ToBase64String(data);
            if (output == CameraOutput.Segmentation)
                reading["classes"] = new JsonArray(seen.Select(id => (JsonNode)new JsonObject { ["id"] = id, ["name"] = Classes[id] }).ToArray());
            if (output == CameraOutput.Material)
                reading["materials"] = new JsonArray(materialNames.OrderBy(kv => kv.Key).Select(kv => (JsonNode)new JsonObject { ["id"] = kv.Key, ["name"] = kv.Value }).ToArray());
            if (output == CameraOutput.Instance)
                reading["instances"] = new JsonArray(instances.Where(kv => seen.Contains(kv.Value.Id)).OrderBy(kv => kv.Value.Id)
                    .Select(kv => (JsonNode)new JsonObject { ["id"] = kv.Value.Id, ["object"] = kv.Key, ["name"] = kv.Value.Name }).ToArray());
            return reading;
        }

        private static byte ToByte(double x) => (byte)Math.Max(0, Math.Min(255, Math.Round(x * 255)));

        /// <summary>[ai-goruntu-kanallari] Floats written little-endian at a pixel.</summary>
        private static void PutFloats(byte[] data, int at, params double[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                var b = BitConverter.GetBytes((float)values[i]);
                if (!BitConverter.IsLittleEndian) Array.Reverse(b);
                Buffer.BlockCopy(b, 0, data, at + 4 * i, 4);
            }
        }

        /// <summary>[ai-goruntu-kanallari] A material's id from its name: the same name the same id in every picture (FNV-1a, 1 … 65535).</summary>
        private static int MaterialId(string name, System.Collections.Concurrent.ConcurrentDictionary<int, string> seen)
        {
            uint h = 2166136261;
            foreach (char ch in name)
            {
                h ^= ch;
                h *= 16777619;
            }

            int id = (int)(h % 65535) + 1;
            seen.TryAdd(id, name);
            return id;
        }
    }

    // ==================================================================== part sensors

    /// <summary>HC-SR04 part in a world: the distance its beam measures (what the firmware gets as echo time).</summary>
    public sealed class UltrasonicPartSensor : ISimSensor
    {
        private readonly WorldRunner _runner;
        private readonly WorldObject _object;
        private readonly UltrasonicSensor _device;

        /// <param name="on">The board it is on; null: it is an object of its own.</param>
        public UltrasonicPartSensor(WorldRunner runner, WorldObject o, UltrasonicSensor device, string? on = null)
        {
            Object = on ?? o.Id;
            _runner = runner;
            _object = o;
            _device = device;
        }

        public string Name => _object.Id + ".range";
        public string Type => "ultrasonic";
        public string? Object { get; }

        public JsonObject Describe() => new JsonObject
        {
            ["label"] = _object.Name,
            ["range_min"] = J.N(_device.MinRange),
            ["range_max"] = J.N(_device.MaxRange),
            ["field_of_view"] = J.N(0.68)   // where an echo comes back at half its strength
        };

        public JsonObject Read()
        {
            var beam = _runner.Physics?.SonarBeam(_object.Id);
            double d = beam?.Range ?? _device.Distance;
            var o = new JsonObject
            {
                ["frame"] = Name,
                ["range"] = J.N(d),
                ["in_range"] = d >= _device.MinRange && d <= _device.MaxRange,
                ["range_min"] = J.N(_device.MinRange),
                ["range_max"] = J.N(_device.MaxRange),
                ["echo_pulse"] = J.N(_device.LastPulseWidth)
            };
            if (beam != null)
            {
                o["from"] = J.V(beam.Value.From);
                o["to"] = J.V(beam.Value.To);
            }

            return o;
        }
    }

    /// <summary>Angle/speed of a motor shaft or servo horn (quadrature encoder with <c>cpr</c> counts per revolution).</summary>
    public sealed class EncoderSensor : ISimSensor
    {
        private readonly Func<(double Angle, double Speed)?> _shaft;
        private readonly string _label;
        private readonly QuadratureEncoder? _own;
        private readonly double _cpr;

        /// <summary>With <paramref name="own"/>, the motor's own encoder: its counts, not a 1440 a turn that the part does not have.</summary>
        public EncoderSensor(WorldRunner runner, WorldObject o, QuadratureEncoder? own = null, DcMotor? motor = null)
        {
            _shaft = () => runner.PortState(o.Id);
            _label = o.Name;
            Name = o.Id + ".encoder";
            Object = o.Id;
            _own = motor != null ? own : null;
            _cpr = Counts(_own, motor);
        }

        private EncoderSensor(string refDes, string? on, Func<(double Angle, double Speed)?> shaft, QuadratureEncoder? own, DcMotor? motor)
        {
            _shaft = shaft;
            _label = refDes;
            Name = refDes + ".encoder";
            Object = on;
            _own = own;
            _cpr = Counts(own, motor);
        }

        private static double Counts(QuadratureEncoder? own, DcMotor? motor) => own != null && motor != null ? own.PulsesPerRevolution * 4 * motor.GearRatio : 1440;

        /// <summary>[arac-okuma] The motors and servos of a vehicle or of a bare circuit, by designator: `M1.encoder`.</summary>
        /// <param name="within">Only those of a world's board: what its parts' designators begin with ("O1/").</param>
        internal static IEnumerable<ISimSensor> Of(SimRunner runner, string? on, string within = "")
        {
            if (runner.Compiled is not { } circuit) yield break;
            foreach (string part in runner.Designators)
            {
                if (!part.StartsWith(within, StringComparison.Ordinal)) continue;
                var devices = circuit.DevicesOf(part);
                if (devices.OfType<DcMotor>().FirstOrDefault() is { } m)
                    yield return new EncoderSensor(part, on, () => (m.OutputAngle, m.OutputRpm * 2 * Math.PI / 60), devices.OfType<QuadratureEncoder>().FirstOrDefault(), m);
                else if (devices.OfType<Servo>().FirstOrDefault() is { } s)
                    yield return new EncoderSensor(part, on, () => ((s.AngleDeg - 90) * Math.PI / 180, Horn(runner, s)), null, null);
            }
        }

        private static double Horn(SimRunner runner, Servo s) =>
            (runner as VehicleRunner)?.Mechanics?.Links.FirstOrDefault(l => l.Servo == s && !l.Broken) is { } link ? link.HornSpeed : s.TurningDegPerSec * Math.PI / 180;

        public string Name { get; }
        public string Type => "encoder";
        public string? Object { get; }

        public JsonObject Describe() => new JsonObject { ["label"] = _label, ["cpr"] = J.N(_cpr) };

        public JsonObject Read()
        {
            var s = _shaft();
            if (s == null) return new JsonObject { ["frame"] = Name, ["valid"] = false };
            return new JsonObject
            {
                ["frame"] = Name,
                ["valid"] = true,
                ["angle"] = J.N(s.Value.Angle),
                ["velocity"] = J.N(s.Value.Speed),
                ["ticks"] = _own?.Count ?? (long)Math.Floor(s.Value.Angle / (2 * Math.PI) * _cpr)
            };
        }
    }

    /// <summary>A sensor mounted on a Montaj-page vehicle (line, obstacle, ultrasonic, IMU).</summary>
    public sealed class VehicleMountSensor : ISimSensor
    {
        private readonly SensorLink _link;

        public VehicleMountSensor(VehicleRunner runner, SensorLink link)
        {
            _link = link;
            if (link.Mount.Kind == SensorKind.Imu)
                Module = ModuleSensor.Of(runner.Carried, runner.Pictures, VehicleRunner.VehicleId, runner.Mechanics!.FootOf).OfType<ModuleSensor>()
                    .FirstOrDefault(m => m.Type == "imu" && string.Equals(m.Name, link.Mount.RefDes, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>[arac-okuma] The module of an IMU's mount, for what works with a chip; null for another sensor.</summary>
        internal ModuleSensor? Module { get; }

        public string Name => _link.Mount.RefDes;

        public string Type => _link.Mount.Kind switch
        {
            SensorKind.Line => "line",
            SensorKind.Obstacle => "obstacle",
            SensorKind.Ultrasonic => "ultrasonic",
            _ => "imu"
        };

        public string? Object => VehicleRunner.VehicleId;

        public JsonObject Describe() => new JsonObject
        {
            ["x"] = J.N(_link.Mount.X),
            ["y"] = J.N(_link.Mount.Y),
            ["z"] = J.N(_link.Mount.Z),
            ["yaw_deg"] = J.N(_link.Mount.Yaw),
            ["pitch_deg"] = J.N(_link.Mount.Pitch),
            ["range"] = J.N(_link.Mount.Range)
        };

        public JsonObject Read()
        {
            var o = Module?.Read() ?? new JsonObject { ["frame"] = Name };   // [arac-mpu] an IMU as a world's tells it
            o["value"] = J.N(_link.Value);
            o["triggered"] = _link.Triggered;
            if (_link.Mount.Kind == SensorKind.Ultrasonic || _link.Mount.Kind == SensorKind.Obstacle) o["range"] = J.N(_link.Value);
            if (_link.Line?.Last is { } line) o["channels"] = ModuleSensor.Eyes(line);   // [cizgi-arac] eye by eye
            return o;
        }
    }
}
