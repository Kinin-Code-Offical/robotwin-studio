using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// Samples the world for every sensor while a world simulates: line sensors look at the
    /// floor optics under their spots and drive their phototransistors, LiDARs cast rays into
    /// the physics scene, IMUs (MPU-6050) get the body's real motion, GPS receivers and
    /// compasses get position and field from the environment, encoder motors are reported.
    /// Cameras are rendered by the host (it owns the 3D scene) and processed through
    /// <see cref="CameraUnit.Submit"/>. All outputs go to <see cref="Sensors"/>. The sensors of the surroundings
    /// (temperature, light, motion, sound, moisture) are in WorldSensing.Ambient.cs.
    /// </summary>
    public sealed partial class WorldSensing
    {
        private readonly WorldDocument _world;
        private readonly WorldCircuit _circuit;
        private readonly WorldPhysics? _physics;
        private readonly Dictionary<string, int> _assembly = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SceneBody?> _bodies = new Dictionary<string, SceneBody?>(StringComparer.OrdinalIgnoreCase);
        private readonly List<LineUnit> _lines = new List<LineUnit>();
        private readonly List<LidarUnit> _lidars = new List<LidarUnit>();
        private readonly List<GpsUnit> _gps = new List<GpsUnit>();
        private readonly List<EncoderUnit> _encoders = new List<EncoderUnit>();
        private readonly List<ImuUnit> _imus = new List<ImuUnit>();
        private readonly List<CompassUnit> _compasses = new List<CompassUnit>();
        private readonly List<CameraUnit> _cameras = new List<CameraUnit>();
        private AnalogSimulator? _sim;
        private double _lineClock, _encClock;

        /// <summary>Line sensors are sampled at this rate (Hz): faster than any firmware loop reads them.</summary>
        public const double LineRate = 2000;

        private WorldSensing(WorldDocument world, WorldCircuit circuit, WorldPhysics? physics)
        {
            _world = world;
            _circuit = circuit;
            _physics = physics;
            Floor = new FloorOptics(world.Environment);
            physics?.AddInteractions(LightInteractions);   // [hf-cizge] the lights on the light sensors, in the world's interaction graph
        }

        public WorldSensors Sensors { get; } = new WorldSensors();
        public FloorOptics Floor { get; }
        public SensingEnvironment Environment => Floor.Environment;
        public IReadOnlyList<CameraUnit> Cameras => _cameras;

        /// <summary>NMEA text a GPS module sends out of its TX pin (object id, text).</summary>
        public event Action<string, string>? GpsSerial;

        /// <summary>
        /// [esp-kamera] The camera an ESP32's sketch reads: the one whose "host" is that board, else the first free one with a
        /// parallel port, else the first free one (it is that board's from then on); null when there is none.
        /// </summary>
        public CameraUnit? CameraFor(string board)
        {
            var mine = _cameras.FirstOrDefault(c => string.Equals(c.Host, board, StringComparison.OrdinalIgnoreCase));
            if (mine != null) return mine;
            var free = _cameras.FirstOrDefault(c => c.Host == null && c.Spec.Interface == "DVP") ?? _cameras.FirstOrDefault(c => c.Host == null);
            if (free != null) free.Host = board;
            return free;
        }

        public static WorldSensing Build(WorldDocument world, WorldCircuit circuit, WorldPhysics? physics)
        {
            var s = new WorldSensing(world, circuit, physics);
            s.IndexAssemblies();
            int seed = 1;
            foreach (var o in world.Objects.Where(o => o.Kind == WorldObjectKind.Component && o.PartId != null))
            {
                var r = circuit.ComponentRef(o.Id);
                if (r == null) continue;
                var p = Parameters(o);
                var devices = circuit.Compiled.DevicesOf(r);
                switch (o.PartId)
                {
                    case SensingParts.Tcrt5000Id:
                    case SensingParts.Line5Id:
                    case SensingParts.Qtr8aId:
                    case SensingParts.Qtr8rcId:
                        s._lines.Add(new LineUnit(o, r, p, devices, seed++));
                        break;
                    case SensingParts.LidarId:
                    {
                        var unit = new LidarUnit(o, r, p, seed++);
                        // [lidar-uart] an LD06 streams its points out of its TX pin, 230 400 baud 8N1
                        if (unit.Scanner.Spec.Id == "LD06" && circuit.Compiled.Device<DigitalPin>(r + ".TXD") is { } tx)
                        {
                            var line = new Industrial.UartLine(null, tx, Ld06Encoder.Baud, new Industrial.SerialFormat(8, 0, 1));
                            var encoder = new Ld06Encoder();
                            unit.Scanner.Measured = (angle, range, strength, at, _) =>
                            {
                                var packet = encoder.Add(angle, range, strength, unit.Scanner.ScanRate * 360, at - unit.OnSince);
                                if (packet != null) line.Send(packet, Math.Max(at, double.IsNaN(tx.Time) ? at : tx.Time));
                            };
                            unit.Encoder = encoder;
                        }
                        else if (unit.Scanner.Spec.Id == "A1" && circuit.Compiled.Device<DigitalPin>(r + ".TXD") is { } a1tx)
                        {
                            // [lidar-uart] an A1 answers RPLIDAR requests on its RX pin and, scanning, sends a node per measurement
                            var a1rx = circuit.Compiled.Device<DigitalPin>(r + ".RXD");
                            var line = new Industrial.UartLine(a1rx, a1tx, RplidarA1.Baud, new Industrial.SerialFormat(8, 0, 1));
                            uint serial = 2166136261;   // its serial number from the object (FNV-1a: the same in every run)
                            foreach (char ch in o.Id) serial = (serial ^ ch) * 16777619;
                            var a1 = new RplidarA1(serial);
                            double idleRate = unit.Scanner.Spec.SampleRate;
                            a1.ScanModeChanged += rate => unit.Scanner.SetSampleRate(rate > 0 ? rate : idleRate);
                            unit.Scanner.Measured = (angle, range, strength, at, turret) =>
                            {
                                if (a1.Measure(angle, range, strength, turret) is { } bytes) line.Send(bytes, Math.Max(at, double.IsNaN(a1tx.Time) ? at : a1tx.Time));
                            };
                            unit.A1 = a1;
                            unit.Line = line;
                        }

                        s._lidars.Add(unit);
                        break;
                    }
                    case SensingParts.GpsId:
                    {
                        var unit = new GpsUnit(o, r, p, s.Environment, seed++);
                        // [uart-pins] its NMEA goes out on its TX pin, bit by bit at its baud rate
                        if (circuit.Compiled.Device<DigitalPin>(r + ".TXD") is { } tx)
                        {
                            double baud = SiValue.TryParse(p.TryGetValue("baud", out var b) ? b : "9600", out double bv) && bv > 0 ? bv : 9600;
                            unit.Line = new Industrial.UartLine(null, tx, baud, new Industrial.SerialFormat(8, 0, 1));
                        }

                        s._gps.Add(unit);
                        break;
                    }
                    case SensingParts.CameraId:
                        s._cameras.Add(new CameraUnit(o, r, p));
                        break;
                    case SensingParts.EncoderMotorId:
                        if (devices.OfType<QuadratureEncoder>().FirstOrDefault() is { } enc && devices.OfType<DcMotor>().FirstOrDefault() is { } m)
                        {
                            s._encoders.Add(new EncoderUnit(o, enc, m));
                        }

                        break;
                }

                s.BindAmbient(o, r, p, devices);   // [ambient]
            }

            s.BindBoardLights(circuit);   // [bas-isik] WorldSensing.Ambient.cs
            s.BindSceneLights();   // [isik] WorldSensing.Ambient.cs
            s.BindWorldSound();   // [ses] WorldSensing.Sound.cs
            return s;
        }

        /// <summary>[r-kamera] A camera sensor as a replay draws it: no circuit or physics needed.</summary>
        public sealed class CameraInfo
        {
            internal CameraInfo(WorldObject o, Vec3 lens, double fov, int width, int height)
            {
                Object = o;
                Lens = lens;
                HorizontalFovDeg = fov;
                Width = width;
                Height = height;
            }

            public WorldObject Object { get; }

            /// <summary>The lens in the object's frame (it looks along +X, +Z up).</summary>
            public Vec3 Lens { get; }

            public double HorizontalFovDeg { get; }

            public int Width { get; }

            public int Height { get; }
        }

        /// <summary>[r-kamera] The world's camera sensors, read from their parts and parameters as <see cref="Build"/> reads them.</summary>
        public static IReadOnlyList<CameraInfo> CamerasIn(WorldDocument world)
        {
            var list = new List<CameraInfo>();
            foreach (var o in world.Objects.Where(o => o.Kind == WorldObjectKind.Component && o.PartId == SensingParts.CameraId))
            {
                var unit = new CameraUnit(o, o.Name, Parameters(o));
                list.Add(new CameraInfo(o, unit.Lens, unit.HorizontalFovDeg, unit.Width, unit.Height));
            }

            return list;
        }

        private static Dictionary<string, string> Parameters(WorldObject o)
        {
            var lib = PartLibrary.Default;
            var def = o.PartId != null ? lib.Find(o.PartId) : null;
            if (def == null) return new Dictionary<string, string>(o.Parameters, StringComparer.OrdinalIgnoreCase);
            var preset = o.PresetId != null ? lib.FindPreset(o.PresetId) : null;
            return new Dictionary<string, string>(lib.ResolveParameters(def, preset, o.Parameters), StringComparer.OrdinalIgnoreCase);
        }

        // ================================================================ binding of I²C devices created by the host

        /// <summary>An MPU-6050 on an object (free-standing module or on a board) gets that object's motion.</summary>
        public void BindMpu6050(string objectId, Mpu6050 device)
        {
            var o = _world.Find(objectId);
            if (o == null) return;
            var model = new ImuModel(ImuSpec.Mpu6050, 6050 + _imus.Count);
            device.AccelNoise = model.AccelSigma;
            device.GyroNoise = model.GyroSigma;
            _imus.Add(new ImuUnit { Object = o, Device = device, Model = model });
        }

        /// <summary>
        /// The world's IMUs and compasses get the motion and the field of the object they are on: those a board reads over I²C
        /// (<paramref name="onBus"/>, by designator: "O4/U2"), then the modules no board reads, whose values a panel or a
        /// program still asks for. One place for the app and a headless run: the compass was on the bus in the app only.
        /// </summary>
        public void BindModules(IEnumerable<KeyValuePair<string, II2cDevice>> onBus)
        {
            var bound = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in onBus)
            {
                string objectId = kv.Key.Split('/')[0];
                if (kv.Value is Mpu6050 imu && bound.Add(objectId + ":imu")) BindMpu6050(objectId, imu);
                if (kv.Value is Hmc5883l compass && bound.Add(objectId + ":mag")) BindCompass(objectId, compass, compass.HardIron);
            }

            foreach (var o in _world.Objects)
            {
                if (o.Kind != WorldObjectKind.Component) continue;
                if (o.PartId == "mpu6050" && bound.Add(o.Id + ":imu")) BindMpu6050(o.Id, new Mpu6050());
                if (o.PartId == Design.SensingParts.CompassId && bound.Add(o.Id + ":mag")) BindCompass(o.Id, new Hmc5883l(), o.Parameters.TryGetValue(Design.SensingParts.HardIronKey, out var iron) ? iron : null);
            }
        }

        public void BindCompass(string objectId, Hmc5883l device, string? hardIron)
        {
            var o = _world.Find(objectId);
            if (o == null) return;
            var hi = Vec3.Zero;
            var parts = (hardIron ?? string.Empty).Split(',');
            if (parts.Length == 3 && parts.All(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
            {
                hi = new Vec3(double.Parse(parts[0], CultureInfo.InvariantCulture), double.Parse(parts[1], CultureInfo.InvariantCulture),
                    double.Parse(parts[2], CultureInfo.InvariantCulture)) * 1e-3;
            }

            _compasses.Add(new CompassUnit { Object = o, Device = device, HardIron = hi });
        }

        // ================================================================ stepping

        /// <summary>Samples what is due at simulated <paramref name="time"/> after a step of <paramref name="dt"/>.</summary>
        /// <summary>[yan-yana] Some sensor here reads where the bodies are or how they move: its readings want a whole step.</summary>
        public bool ReadsBodies => _lines.Count + _lidars.Count + _gps.Count + _imus.Count + _compasses.Count + _encoders.Count > 0;

        public void Advance(double time, double dt, AnalogSimulator? sim)
        {
            _sim = sim;
            Sensors.Time = time;
            if (_lines.Count > 0)
            {
                _lineClock += dt;
                if (_lineClock >= 1.0 / LineRate)
                {
                    double step = _lineClock;
                    _lineClock = 0;
                    foreach (var u in _lines) SampleLine(u, time, step);
                }
            }

            foreach (var l in _lidars) SampleLidar(l, time, dt);
            foreach (var g in _gps) SampleGps(g, time);
            foreach (var i in _imus) SampleImu(i, time, dt);
            foreach (var c in _compasses) SampleCompass(c, time);
            foreach (var cam in _cameras) cam.UpdatePower(Supply(cam.RefDes, "VCC", "GND"));
            _encClock += dt;
            if (_encClock >= 0.02)
            {
                double step = _encClock;
                _encClock = 0;
                foreach (var e in _encoders) PublishEncoder(e, time);
            }

            AdvanceAmbient(time, dt);   // [ambient]
        }

        /// <summary>[sensorfault] The fault an object's sensor has at this time (its id and size), or null.</summary>
        private static (string Id, double Value)? FaultOf(WorldObject o, double time) =>
            MachineFaults.Of(o) is { } f && time >= f.At ? (f.Fault.Id, f.Value) : ((string, double)?)null;

        private double Supply(string refDes, string plus, string minus)
        {
            if (_sim == null) return 5.0;
            double v = _circuit.Compiled.PinVoltage(_sim, refDes, plus) - _circuit.Compiled.PinVoltage(_sim, refDes, minus);
            return double.IsNaN(v) ? 0 : v;
        }

        private double Pin(string refDes, string pin) => _sim == null ? double.NaN : _circuit.Compiled.PinVoltage(_sim, refDes, pin);

        // ================================================================ poses

        /// <summary>[temp] An object's temperature (°C): its own thermal node when the physics has one, else the air.</summary>
        private double TemperatureOf(WorldObject o) => _physics?.TemperatureOf(o.Id) ?? _world.Environment.AmbientC;

        /// <summary>Current pose of an object (physics when it runs, otherwise as placed).</summary>
        public (Vec3 Position, Quat Orientation) PoseOf(WorldObject o)
        {
            if (_physics?.PoseOf(o.Id) is { } p) return p;
            return (o.Pose.Position, o.Pose.Orientation);
        }

        private SceneBody? BodyOf(WorldObject o)
        {
            if (_physics == null) return null;
            if (_bodies.TryGetValue(o.Id, out var b)) return b;
            b = _physics.Scene.Bodies.FirstOrDefault(x => ReferenceEquals(x.Tag, o));
            _bodies[o.Id] = b;
            return b;
        }

        private (Vec3 Velocity, Vec3 AngularVelocity) MotionOf(WorldObject o)
        {
            var b = BodyOf(o);
            return b == null || b.IsStatic ? (Vec3.Zero, Vec3.Zero) : (b.Velocity, b.AngularVelocity);
        }

        /// <summary>World velocity and angular velocity of an object (zero when static or without physics).</summary>
        public (Vec3 Velocity, Vec3 AngularVelocity) Motion(WorldObject o) => MotionOf(o);

        private void IndexAssemblies()
        {
            var ids = _world.Objects.Select(o => o.Id).ToList();
            var parent = ids.ToDictionary(i => i, i => i, StringComparer.OrdinalIgnoreCase);
            string Find(string x)
            {
                while (!string.Equals(parent[x], x, StringComparison.OrdinalIgnoreCase)) x = parent[x] = parent[parent[x]];
                return x;
            }

            foreach (var j in _world.Joints)
            {
                if (j.ObjectB == null || !parent.ContainsKey(j.ObjectA) || !parent.ContainsKey(j.ObjectB)) continue;
                parent[Find(j.ObjectA)] = Find(j.ObjectB);
            }

            var groups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in ids)
            {
                string root = Find(id);
                if (!groups.TryGetValue(root, out int g)) groups[root] = g = groups.Count;
                _assembly[id] = g;
            }
        }

        private static string ObjectIdOf(SceneBody b)
        {
            if (b.Tag is WorldObject wo) return wo.Id;
            int c = b.Id.IndexOf(':');
            return c > 0 ? b.Id.Substring(0, c) : b.Id;
        }

        private bool SameAssembly(string a, SceneBody b) =>
            _assembly.TryGetValue(a, out int ga) && _assembly.TryGetValue(ObjectIdOf(b), out int gb) && ga == gb;

        /// <summary>
        /// Ray into the world for an object's own sensor: physics bodies (not its own assembly), the
        /// perimeter walls and the floor. Returns the distance and the target's IR reflectance.
        /// </summary>
        public (double Distance, double Reflectance) Cast(string ownerId, Vec3 origin, Vec3 dir, double max)
        {
            double best = double.PositiveInfinity, refl = 0;
            if (_physics != null && _physics.Settled().Scene.RaycastOptical(origin, dir, max, out var hit, out double through, b => !SameAssembly(ownerId, b), false, Optics.ReturnAngle))
            {
                best = hit.Distance;
                refl = LightBack(hit, through);
            }

            if (_physics != null) Curtain(origin, dir, max, ref best, ref refl);
            return RoomAndFloor(origin, dir, max, best, refl);
        }

        /// <summary>
        /// [per-gpu] <see cref="Cast"/> for many rays at once: the bodies on the GPU (<paramref name="rays"/> as light, as RaycastOptical
        /// takes them), the room's walls and the floor after, each ray as Cast answers it.
        /// </summary>
        public (double Distance, double Reflectance)[] CastMany(SceneRaysGpu gpu, string ownerId, IReadOnlyList<SceneRay> rays)
        {
            var result = new (double Distance, double Reflectance)[rays.Count];
            if (_physics == null)
            {
                for (int i = 0; i < rays.Count; i++) result[i] = Cast(ownerId, rays[i].Origin, rays[i].Direction, rays[i].MaxDistance);
                return result;
            }

            using var batch = gpu.CastOptical(_physics.Scene, rays, b => !SameAssembly(ownerId, b), Optics.ReturnAngle);
            for (int i = 0; i < rays.Count; i++)
            {
                var r = rays[i];
                double best = double.PositiveInfinity, refl = 0;
                if (batch.HitOptical(i, r.Origin, r.Direction, r.MaxDistance, out var hit, out double through))
                {
                    best = hit.Distance;
                    refl = LightBack(hit, through);
                }

                Curtain(r.Origin, r.Direction, r.MaxDistance, ref best, ref refl);
                result[i] = RoomAndFloor(r.Origin, r.Direction, r.MaxDistance, best, refl);
            }

            return result;
        }

        /// <summary>[isin-kumas] A ray's nearer answer from a cloth than <paramref name="best"/>, with the cloth's reflectance.</summary>
        private void Curtain(Vec3 origin, Vec3 dir, double max, ref double best, ref double refl)
        {
            if (_physics!.Settled().ClothAlong(origin, dir, Math.Min(best, max), out var cloth, out _))
                (best, refl) = (cloth.Distance, MechatronicSystem.Reflectance(cloth.Material ?? string.Empty));
        }

        /// <summary>A ray's nearer answer from the room's walls and the floor than <paramref name="best"/> (a body's), with its reflectance.</summary>
        private (double Distance, double Reflectance) RoomAndFloor(Vec3 origin, Vec3 dir, double max, double best, double refl)
        {
            var env = _world.Environment;
            if (env.HasWalls)
            {
                foreach (var (min, mx) in RoomWalls(env))
                {
                    double t = RayBox(origin, dir, min, mx);
                    if (t >= 0 && t < best && t <= max)
                    {
                        best = t;
                        refl = 0.35;
                    }
                }
            }

            if (dir.Z < -1e-6)
            {
                double t = -origin.Z / dir.Z;
                if (t >= 0 && t < best && t <= max)
                {
                    var p = origin + dir * t;
                    best = t;
                    refl = Floor.At(p.X, p.Y).Diffuse;
                }
            }

            return (best, refl);
        }

        /// <summary>
        /// The room's walls (when it has them): four boxes 2 cm thick round its floor, as high as
        /// <see cref="WorldSpec.WallHeight"/> — the walls the robot collides with (World3D), so a beam over them goes on.
        /// </summary>
        internal static (Vec3 Min, Vec3 Max)[] RoomWalls(WorldSpec env)
        {
            double w = env.Width / 2, d = env.Depth / 2, h = Math.Max(0.01, env.WallHeight);
            return new[]
            {
                (new Vec3(-w - 0.02, -d - 0.02, 0), new Vec3(w + 0.02, -d, h)), (new Vec3(-w - 0.02, d, 0), new Vec3(w + 0.02, d + 0.02, h)),
                (new Vec3(-w - 0.02, -d, 0), new Vec3(-w, d, h)), (new Vec3(w, -d, 0), new Vec3(w + 0.02, d, h))
            };
        }

        /// <summary>Where a ray enters a box (its distance), or −1 when it misses.</summary>
        internal static double RayBox(Vec3 o, Vec3 d, Vec3 min, Vec3 max)
        {
            double t0 = 0, t1 = double.PositiveInfinity;
            for (int a = 0; a < 3; a++)
            {
                double oa = a == 0 ? o.X : a == 1 ? o.Y : o.Z, da = a == 0 ? d.X : a == 1 ? d.Y : d.Z;
                double lo = a == 0 ? min.X : a == 1 ? min.Y : min.Z, hi = a == 0 ? max.X : a == 1 ? max.Y : max.Z;
                if (Math.Abs(da) < 1e-12)
                {
                    if (oa < lo || oa > hi) return -1;
                    continue;
                }

                double ta = (lo - oa) / da, tb = (hi - oa) / da;
                if (ta > tb) (ta, tb) = (tb, ta);
                t0 = Math.Max(t0, ta);
                t1 = Math.Min(t1, tb);
                if (t0 > t1) return -1;
            }

            return t0;
        }

        // ================================================================ line sensors

        private sealed class LineUnit
        {
            public LineUnit(WorldObject o, string refDes, Dictionary<string, string> p, IReadOnlyList<AnalogDevice> devices, int seed)
            {
                Object = o;
                RefDes = refDes;
                Spec = SensingParts.LineSpec(o.PartId);
                Channels = SensingParts.LineChannels(o.PartId);
                Photo = devices.OfType<Phototransistor>().ToList();
                Comparators = devices.OfType<OpenCollectorComparator>().ToList();
                Rled = SiValue.TryParse(p.TryGetValue("rled", out var rl) ? rl : "150", out double r) ? r : 150;
                IsQtr = o.PartId == SensingParts.Qtr8aId || o.PartId == SensingParts.Qtr8rcId;
                Outputs = Enumerable.Range(1, Channels.Count).Select(i => o.PartId == SensingParts.Tcrt5000Id ? "AO" : "OUT" + i.ToString(CultureInfo.InvariantCulture)).ToArray();
                Rng = new Random(seed * 7919);
                Drift = new double[Channels.Count];
                Gain = Enumerable.Range(0, Channels.Count).Select(_ => 1 + (Rng.NextDouble() - 0.5) * 0.1).ToArray();   // ±5 % part spread
            }

            public WorldObject Object;
            public string RefDes;
            public ReflectiveSensorSpec Spec;
            public IReadOnlyList<SensingParts.LineChannel> Channels;
            public List<Phototransistor> Photo;
            public List<OpenCollectorComparator> Comparators;
            public double Rled;
            public bool IsQtr;
            public string[] Outputs;
            public Random Rng;
            public double[] Drift;
            public double[] Gain;
        }

        private void SampleLine(LineUnit u, double time, double dt)
        {
            var (pos, q) = PoseOf(u.Object);
            var axis = q.Rotate(-Vec3.UnitZ);
            double vcc = Supply(u.RefDes, "VCC", "GND");
            double drive;
            if (u.IsQtr)
            {
                double ledon = Pin(u.RefDes, "LEDON") - Pin(u.RefDes, "GND");
                drive = double.IsNaN(ledon) || ledon > 1.5 ? Math.Max(0, Math.Min(1.2, (vcc - 1.4) / 3.6)) : 0;
            }
            else
            {
                drive = Math.Max(0, vcc - 1.2) / Math.Max(10, u.Rled) / u.Spec.NominalIf;
            }

            // Something other than the floor right under the module (a sheet, a box)?
            (double, double)? obstacle = null;
            if (_physics != null)
            {
                var c0 = pos + q.Rotate(u.Channels.Count > 0 ? u.Channels[u.Channels.Count / 2].Centre : Vec3.Zero);
                var (d, refl) = CastObjects(u.Object.Id, c0, axis, u.Spec.MaxRange * 2);
                if (!double.IsInfinity(d)) obstacle = (d, refl);
            }

            double temp = TemperatureOf(u.Object);   // [temp] the module's own, heated by what is near it
            var fault = FaultOf(u.Object, time);
            if (fault?.Id == "line_led_dead") drive = 0;
            double clean = fault?.Id == "line_dirty" ? Math.Max(0, Math.Min(100, fault.Value.Value)) / 100 : 1;
            var readings = new LineChannelReading[u.Channels.Count];
            double sq = Math.Sqrt(dt);
            for (int i = 0; i < u.Channels.Count; i++)
            {
                var ch = u.Channels[i];
                var centre = pos + q.Rotate(ch.Centre);
                var baseline = q.Rotate(ch.Baseline);
                var r = ReflectiveOptics.Evaluate(u.Spec, Floor, centre, axis, baseline, obstacle);

                // Slow drift (mean-reverting random walk, ≈1 % over tens of seconds) and white noise.
                u.Drift[i] += -u.Drift[i] * dt / 30.0 + 0.002 * sq * Gauss(u.Rng);
                double noise = u.Spec.Noise * Gauss(u.Rng);
                double tempFactor = 1 + u.Spec.TempCoefficient * (temp - 25);
                double iph = vcc < 2.0 ? 0 : u.Spec.PeakCurrent * drive * r.Signal * clean * u.Gain[i] * tempFactor * (1 + u.Drift[i] + noise) + u.Spec.DarkCurrent;
                if (i < u.Photo.Count) u.Photo[i].Photocurrent = Math.Max(0, iph);

                readings[i] = new LineChannelReading
                {
                    Reflectance = r.Reflectance, Signal = r.Signal, Diffuse = r.Diffuse, Specular = r.Specular, Ambient = r.Ambient,
                    Photocurrent = Math.Max(0, iph), Voltage = Pin(u.RefDes, u.Outputs[i]) - Pin(u.RefDes, "GND"),
                    DigitalLow = i < u.Comparators.Count ? u.Comparators[i].OutputLow : null,
                    Distance = r.Distance, Spot = r.Spot, SpotRadius = r.SpotRadius, Tape = r.Tape
                };
            }

            Sensors.Publish(new LineSensorReading
            {
                ObjectId = u.Object.Id, Name = u.Object.Name, Time = time, Powered = vcc >= 2.0, Model = u.Spec.Name, Channels = readings
            });
        }

        private (double Distance, double Reflectance) CastObjects(string ownerId, Vec3 origin, Vec3 dir, double max)
        {
            double best = double.PositiveInfinity, refl = 0;
            if (_physics == null) return (best, refl);
            if (_physics.Settled().Scene.RaycastOptical(origin, dir, max, out var hit, out double through, b => !SameAssembly(ownerId, b), false, Optics.ReturnAngle))
                (best, refl) = (hit.Distance, LightBack(hit, through));
            Curtain(origin, dir, max, ref best, ref refl);
            return (best, refl);
        }

        /// <summary>
        /// [d20-9] What of a light beam comes back from where it stopped: a clear pane square on sends it straight back, as a
        /// mirror (0.9); anything else its reflectance, dimmed by the glass the beam went through, there and back.
        /// </summary>
        private static SceneRay[] Reach(IReadOnlyList<SceneRay> rays, double reach)
        {
            var scaled = new SceneRay[rays.Count];
            for (int i = 0; i < scaled.Length; i++) scaled[i] = new SceneRay(rays[i].Origin, rays[i].Direction, rays[i].MaxDistance * reach);
            return scaled;
        }

        private static double LightBack(SceneRayHit hit, double through) =>
            hit.Body != null && Optics.Of(hit.Body) > 0 ? 0.9 : MechatronicSystem.Reflectance(hit.Material ?? string.Empty) * through * through;

        // ================================================================ LiDAR

        private sealed class LidarUnit
        {
            public LidarUnit(WorldObject o, string refDes, Dictionary<string, string> p, int seed)
            {
                Object = o;
                RefDes = refDes;
                Model = p.TryGetValue("model", out var m) ? m : "A1";
                var spec = LidarSpec.For(Model);
                double rate = SiValue.TryParse(p.TryGetValue("scanrate", out var sr) ? sr : "0", out double r) ? r : 0;
                double az = SiValue.TryParse(p.TryGetValue("azimuth", out var a) ? a : "0", out double av) ? av : 0;
                Scanner = new LidarScanner(spec, rate, spec.ChannelElevationsDeg.Length > 1 ? Math.Max(0.1, az) : 0, seed * 104729);
                Centre = SensingParts.LidarCentre(Model);
            }

            public WorldObject Object;
            public string RefDes;
            public string Model;
            public LidarScanner Scanner;

            /// <summary>[lidar-uart] The LD06's packet encoder (null for a scanner that does not stream), and when it last started.</summary>
            public Ld06Encoder? Encoder;

            /// <summary>[lidar-uart] An A1's protocol and its UART (null for the others).</summary>
            public RplidarA1? A1;

            public Industrial.UartLine? Line;

            public double OnSince;
            public Vec3 Centre;
        }

        private void SampleLidar(LidarUnit u, double time, double dt)
        {
            double vcc = Supply(u.RefDes, "VCC", "GND");
            double motor = Pin(u.RefDes, "MOTOCTL") - Pin(u.RefDes, "GND");
            var fault = FaultOf(u.Object, time);
            bool on = vcc >= u.Scanner.Spec.SupplyVoltage * 0.85 && (double.IsNaN(motor) || motor > 1.5 || _sim == null) && fault?.Id != "lidar_stalled";
            double reach = fault?.Id == "lidar_dirty" ? Math.Max(0.01, Math.Min(1, fault.Value.Value / 100)) : 1;
            if (u.Scanner.Running != on)
            {
                u.Scanner.Running = on;
                u.OnSince = time;   // [lidar-uart] its timestamps count from power-up
                u.Encoder?.Reset();
                if (!on) u.A1?.Reset();
                if (!on) Sensors.Publish(new LidarReading { ObjectId = u.Object.Id, Name = u.Object.Name, Time = time, Powered = false, Model = u.Scanner.Spec.Name });
            }

            if (u.A1 != null && u.Line != null)
            {
                // [lidar-uart] the requests the host's UART put on the RX pin, up to the circuit's time, and their answers
                double circuit = u.Line.Rx is { } rx && !double.IsNaN(rx.Time) ? Math.Min(time, rx.Time) : time;
                foreach (var (value, at, _, _) in u.Line.Receive(circuit))
                {
                    if (on && u.A1.Receive(value) is { } answer)
                        u.Line.Send(answer, Math.Max(at, u.Line.Tx is { } tx && !double.IsNaN(tx.Time) ? tx.Time : at));
                }
            }

            if (!on) return;
            var (pos, q) = PoseOf(u.Object);
            var origin = pos + q.Rotate(u.Centre);
            var before = u.Scanner.Latest;
            string id = u.Object.Id;
            // [per-gpu] an analysis's run (not the live world) casts a step's rays on the GPU when it has one and they are many
            var gpu = _physics?.Rays;
            u.Scanner.Advance(time, dt, origin, q, (o, d, max) => Cast(id, o, d, max * reach),
                gpu == null ? null : rays => CastMany(gpu, id, Reach(rays, reach)));
            if (u.Scanner.Latest != null && !ReferenceEquals(before, u.Scanner.Latest))
            {
                Sensors.Publish(new LidarReading
                {
                    ObjectId = u.Object.Id, Name = u.Object.Name, Time = time, Model = u.Scanner.Spec.Name, Scan = u.Scanner.Latest,
                    Channels = u.Scanner.Spec.ChannelElevationsDeg.Length
                });
            }
        }

        // ================================================================ GPS

        private sealed class GpsUnit
        {
            public GpsUnit(WorldObject o, string refDes, Dictionary<string, string> p, SensingEnvironment env, int seed)
            {
                Object = o;
                RefDes = refDes;
                Receiver = new GpsReceiver(GpsSpec.For(p.TryGetValue("model", out var m) ? m : null), env, seed * 31337,
                    p.TryGetValue("start", out var st) ? st : "sıcak")
                {
                    RateHz = SiValue.TryParse(p.TryGetValue("rate", out var rt) ? rt : "1", out double r) ? r : 1
                };
            }

            public WorldObject Object;
            public string RefDes;
            public GpsReceiver Receiver;

            /// <summary>[uart-pins] Its UART on the TX pin, and when what it has handed the line ends.</summary>
            public Industrial.UartLine? Line;

            public double BusyUntil;
        }

        /// <summary>
        /// [uart-pins] The receiver's UART TX buffer (bytes): an epoch's messages that would overflow it are dropped, as a
        /// u-blox receiver drops new messages once a port's buffer is full (its baud rate too slow for what it is set to send).
        /// </summary>
        public const int GpsTxBuffer = 4096;

        private void SampleGps(GpsUnit g, double time)
        {
            bool powered = Supply(g.RefDes, "VCC", "GND") >= 2.7;
            var (pos, _) = PoseOf(g.Object);
            var vel = _physics?.MotionOf(g.Object.Id)?.Velocity ?? Vec3.Zero;   // of the point its place is told for, the turning included
            var fault = FaultOf(g.Object, time);
            g.Receiver.Blocked = fault?.Id == "gps_no_fix";
            if (fault?.Id == "gps_multipath") pos = new Vec3(pos.X + fault.Value.Value, pos.Y, pos.Z);
            var fix = g.Receiver.Update(time, pos, vel, powered);
            if (fix == null) return;
            Sensors.Publish(new GpsReading { ObjectId = g.Object.Id, Name = g.Object.Name, Time = time, Fix = fix });
            GpsSerial?.Invoke(g.Object.Id, fix.Nmea);
            if (g.Line?.Tx is { } tx && powered)
            {
                var bytes = System.Text.Encoding.ASCII.GetBytes(fix.Nmea);
                double start = Math.Max(time, double.IsNaN(tx.Time) ? time : tx.Time);
                double waiting = Math.Max(0, g.BusyUntil - start) / g.Line.CharTime;
                if (waiting + bytes.Length <= GpsTxBuffer) g.BusyUntil = g.Line.Send(bytes, start);
            }
        }

        // ================================================================ IMU

        private sealed class ImuUnit
        {
            public WorldObject Object = null!;
            public Mpu6050 Device = null!;
            public ImuModel Model = null!;
            public double Clock, LastPublish = -1;
            public Random Rng = new Random(6050);
        }

        private void SampleImu(ImuUnit u, double time, double dt)
        {
            u.Clock += dt;
            if (u.Clock < 1e-3) return;
            double step = u.Clock;
            u.Clock = 0;
            var (_, q) = PoseOf(u.Object);
            var (v, w) = MotionOf(u.Object);
            u.Model.Update(step, q, v, w, _physics?.Scene.Gravity ?? new Vec3(0, 0, -_world.Environment.RunGravity), addNoise: false, mountC: TemperatureOf(u.Object));
            var a = u.Model.Accel;
            var g = u.Model.Gyro;
            var fault = FaultOf(u.Object, time);
            u.Device.Offline = fault?.Id == "imu_offline";
            if (fault?.Id == "imu_frozen") return;   // the registers keep their last values
            if (fault?.Id == "imu_gyro_drift") g = new Vec3(g.X, g.Y, g.Z + fault.Value.Value * Math.PI / 180);
            if (fault?.Id == "imu_vibration")
            {
                double s = fault.Value.Value;
                a = new Vec3(a.X + s * Gauss(u.Rng), a.Y + s * Gauss(u.Rng), a.Z + s * Gauss(u.Rng));
            }
            u.Device.AccelX = a.X;
            u.Device.AccelY = a.Y;
            u.Device.AccelZ = a.Z;
            u.Device.GyroX = g.X;
            u.Device.GyroY = g.Y;
            u.Device.GyroZ = g.Z;
            u.Device.TemperatureC = u.Model.TemperatureC;   // [temp] TEMP_OUT reads the chip as it warms
            if (time - u.LastPublish >= 0.01)
            {
                u.LastPublish = time;
                Sensors.Publish(new ImuReading
                {
                    ObjectId = u.Object.Id, Name = u.Object.Name, Time = time, Accel = a, Gyro = g, TrueAccel = u.Model.TrueAccel, TrueGyro = u.Model.TrueGyro, Orientation = q,
                    TemperatureC = u.Model.TemperatureC
                });
            }
        }

        // ================================================================ compass

        private sealed class CompassUnit
        {
            public WorldObject Object = null!;
            public Hmc5883l Device = null!;
            public Vec3 HardIron;
            public double Next;
            public Random Rng = new Random(5883);
        }

        private static readonly double[] HmcRates = { 0.75, 1.5, 3, 7.5, 15, 30, 75, 75 };

        private void SampleCompass(CompassUnit c, double time)
        {
            if (time < c.Next) return;
            double rate = HmcRates[(c.Device.ConfigA >> 2) & 7];
            c.Next = time + 1.0 / rate;
            var (at, q) = PoseOf(c.Object);
            var (fx, fy, fz) = _world.Environment.Sensing?.MagneticField() ?? new SensingEnvironment().MagneticField();
            // [em-alan] and the world's own sources where it sits: cables' currents, coils, magnets (T → G)
            var near = _physics != null && _physics.HasFieldSources ? _physics.MagneticSourcesAt(at) * 1e4 : Vec3.Zero;
            // µT → Gauss; [temp] the HMC5883L's uncompensated sensitivity falls 0.3 % per °C (its sheet's tempco)
            double gain = 1 - 0.003 * (TemperatureOf(c.Object) - 25);
            var body = (q.InverseRotate(new Vec3(fx, fy, fz) * 0.01 + near) + c.HardIron) * gain;
            // [sensorspec] the HMC5883L's noise floor: 2 mG per axis
            body = new Vec3(body.X + 0.002 * Gauss(c.Rng), body.Y + 0.002 * Gauss(c.Rng), body.Z + 0.002 * Gauss(c.Rng));
            var fault = FaultOf(c.Object, time);
            if (fault?.Id == "compass_magnet") body = new Vec3(body.X + fault.Value.Value * 0.01, body.Y, body.Z);
            if (fault?.Id == "compass_offline") c.Device.Powered = false;
            c.Device.FieldX = body.X;
            c.Device.FieldY = body.Y;
            c.Device.FieldZ = body.Z;
            c.Device.Measure();
            double heading = (Math.Atan2(body.Y, body.X) * 180 / Math.PI + 360) % 360;   // facing east it has the north on its left, its +Y
            Sensors.Publish(new CompassReading { ObjectId = c.Object.Id, Name = c.Object.Name, Time = time, Field = body, HeadingDeg = heading });
        }

        // ================================================================ encoders

        private sealed class EncoderUnit
        {
            public EncoderUnit(WorldObject o, QuadratureEncoder enc, DcMotor motor)
            {
                Object = o;
                Encoder = enc;
                Motor = motor;
            }

            public WorldObject Object;
            public QuadratureEncoder Encoder;
            public DcMotor Motor;
        }

        private void PublishEncoder(EncoderUnit e, double time)
        {
            Sensors.Publish(new EncoderReading
            {
                ObjectId = e.Object.Id, Name = e.Object.Name, Time = time, Count = e.Encoder.Count,
                CountsPerRevolution = e.Encoder.PulsesPerRevolution * 4 * e.Motor.GearRatio, OutputAngleRad = e.Motor.OutputAngle,
                OutputRpm = e.Motor.OutputRpm, A = e.Encoder.LevelA, B = e.Encoder.LevelB
            });
        }

        private static double Gauss(Random r)
        {
            double u1 = 1.0 - r.NextDouble(), u2 = r.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        /// <summary>World frame of a camera's lens: position, forward (+X of the lens), up.</summary>
        public (Vec3 Position, Vec3 Forward, Vec3 Up, Quat Orientation) CameraFrame(CameraUnit cam)
        {
            var (pos, q) = PoseOf(cam.Object);
            return (pos + q.Rotate(cam.Lens), q.Rotate(Vec3.UnitX), q.Rotate(Vec3.UnitZ), q);
        }

        /// <summary>How a camera turns now, about its own axes (rad/s).</summary>
        public CameraMotion TurnOf(CameraUnit cam)
        {
            var turn = PoseOf(cam.Object).Orientation.InverseRotate(MotionOf(cam.Object).AngularVelocity);
            return new CameraMotion { Yaw = turn.Z, Pitch = turn.Y, Roll = turn.X };
        }

        /// <summary>Gives a camera a drawn picture: in the room's light, with what it sees at its distance, among the world's readings.</summary>
        public CameraReading Submit(CameraUnit cam, byte[] bgra, int width, int height, double time, CameraMotion motion) =>
            cam.Submit(bgra, width, height, time, motion, RoomLux, Sensors, CameraDepth(cam, width, height));

        /// <summary>
        /// [d15-9] What a camera's frame sees and how far along its optical axis (m), at a coarse grid of rays through the
        /// pinhole (the same rays the sensors cast: bodies, walls, the floor): its lens's depth of field is drawn from it.
        /// </summary>
        public DepthGrid CameraDepth(CameraUnit cam, int width, int height, int gridWidth = 32, int gridHeight = 24)
        {
            var (pos, fwd, up, _) = CameraFrame(cam);
            var right = fwd.Cross(up);
            double f = CameraModels.FocalPixels(width, cam.HorizontalFovDeg);
            var metres = new float[gridWidth * gridHeight];
            for (int j = 0; j < gridHeight; j++)
                for (int i = 0; i < gridWidth; i++)
                {
                    double x = (i + 0.5) / gridWidth * width - width / 2.0, y = height / 2.0 - (j + 0.5) / gridHeight * height;
                    var dir = (fwd * f + right * x + up * y).Normalized();
                    double t = Cast(cam.Object.Id, pos, dir, 50).Distance;
                    metres[j * gridWidth + i] = double.IsFinite(t) ? (float)(t * dir.Dot(fwd)) : float.PositiveInfinity;
                }

            return new DepthGrid(gridWidth, gridHeight, metres);
        }
    }
}
