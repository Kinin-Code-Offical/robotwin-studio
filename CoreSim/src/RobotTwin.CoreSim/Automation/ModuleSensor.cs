using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [arac-lidar] What a sensor module measured last, as its own chip has it (its noise, its rate, silent without a supply):
    /// a world's LiDAR, camera, line, GPS, compass, IMU, pressure and high-g modules, and those of a vehicle or of a bare circuit.
    /// </summary>
    public sealed class ModuleSensor : ISimSensor
    {
        private readonly Func<SensorReading?> _latest;
        private readonly LidarSpec? _lidar;
        private readonly CameraUnit? _camera;
        private readonly string? _label;
        private readonly Func<(Vec3 Position, Quat Orientation)?>? _place;
        private readonly Func<double>? _sigma;
        private readonly string _part;

        private ModuleSensor(string name, string type, string part, string? on, Func<SensorReading?> latest, LidarSpec? lidar = null, string? label = null,
            Func<(Vec3 Position, Quat Orientation)?>? place = null, Func<double>? sigma = null, CameraUnit? camera = null)
        {
            _camera = camera;
            _place = place;
            _sigma = sigma;
            _part = part;
            Name = name;
            Type = type;
            Object = on;
            _latest = latest;
            _lidar = lidar;
            _label = label;
        }

        public string Name { get; }
        public string Type { get; }
        public string? Object { get; }

        /// <summary>[fuzyon-modul] Where it measures from, and how it is turned; null: it is on nothing that has a place.</summary>
        internal (Vec3 Position, Quat Orientation)? Place => _place?.Invoke();

        /// <summary>[fuzyon-modul] A LiDAR's last whole turn; null while it stands still or has not turned once.</summary>
        internal LidarScan? Turn => _latest() is LidarReading { Powered: true } l ? l.Scan : null;

        /// <summary>[fuzyon-modul] A GPS module's accuracy: the deviation of its fixes, east and north alike (m); 0 for another module.</summary>
        internal double Sigma => _sigma?.Invoke() ?? 0;

        /// <summary>[fuzyon-modul] As far as a LiDAR sees (m).</summary>
        internal double Farthest => _lidar?.MaxRange ?? 0;

        /// <summary>The sensor modules among a world's parts: `object.lidar`, `.camera`, `.line`, `.gps`, `.compass`, `.imu`, `.pressure` and `.accelerometer`.</summary>
        internal static IEnumerable<ISimSensor> Of(WorldRunner w)
        {
            foreach (var o in w.World.Objects)
            {
                if (o.Kind != WorldObjectKind.Component || w.Circuit?.ComponentRef(o.Id) is not { } r) continue;
                string? type = o.PartId switch
                {
                    SensingParts.LidarId => "lidar",
                    SensingParts.CameraId => "camera",
                    SensingParts.GpsId => "gps",
                    SensingParts.CompassId => "compass",
                    "mpu6050" => "imu",
                    _ => SensingParts.IsLineSensor(o.PartId) ? "line" : FeltModules.TypeOf(o.PartId)
                };
                if (type == null) continue;
                string id = o.Id;
                if (type == "camera")
                {
                    if (w.Sensing?.Cameras.FirstOrDefault(c => c.Id == id) is { } cam)
                        yield return new ModuleSensor(id + ".camera", type, o.PartId!, id, () => w.Pictures.Picture(cam), label: o.Name, camera: cam);
                    continue;
                }

                yield return new ModuleSensor(id + "." + type, type, o.PartId!, id, () => w.Sensing?.Sensors[id], type == "lidar" ? w.Sensing?.Lidar(id)?.Scanner.Spec : null, o.Name,
                    () => w.Sensing?.PoseOf(o) is { } foot ? At(foot, type == "lidar" ? w.Sensing.Lidar(id)?.Centre : null) : ((Vec3, Quat)?)null, type == "gps" ? () => (w.Sensing?.Gps(id)?.EffectiveCep ?? 0) / 1.1774 : null);
            }

            // [kart-algilayici] and those on the design boards: "O1/U3.imu"
            if (w.Sensing == null) yield break;
            foreach (var (part, board) in w.Sensing.OnBoards)
            {
                string? type = part.PartId switch { SensingParts.GpsId => "gps", SensingParts.CompassId => "compass", "mpu6050" => "imu", _ => FeltModules.TypeOf(part.PartId) };
                if (type == null) continue;
                yield return new ModuleSensor(part.Id + "." + type, type, part.PartId!, board.Id, () => w.Sensing.Sensors.Own(part.Id), null, part.Name,
                    () => w.Sensing.PoseOf(part), type == "gps" ? () => (w.Sensing.Gps(part.Id)?.EffectiveCep ?? 0) / 1.1774 : null);
            }
        }

        /// <summary>The LiDARs, cameras, GPS receivers, compasses and IMUs a vehicle (<paramref name="on"/>) or a bare circuit carries, by designator.</summary>
        /// <param name="pictures">What draws the cameras' pictures.</param>
        /// <param name="foot">Where a module stands on the vehicle; null: a bare circuit has no places.</param>
        internal static IEnumerable<ISimSensor> Of(CarriedSensors? carried, RunnerCameras pictures, string? on, Func<string, (Vec3 Position, Quat Orientation)>? foot = null)
        {
            if (carried == null) yield break;
            foreach (var c in carried.Cameras) yield return new ModuleSensor(c.RefDes, "camera", SensingParts.CameraId, on, () => pictures.Picture(c), camera: c);   // [arac-kamera]
            Func<(Vec3 Position, Quat Orientation)?>? At0(string r) => foot == null ? null : () => foot(r);
            foreach (string r in carried.Receivers)   // [arac-okuma]
                yield return new ModuleSensor(r, "gps", SensingParts.GpsId, on, () => carried.Latest(r), place: At0(r), sigma: () => (carried.Receiver(r)?.EffectiveCep ?? 0) / 1.1774);
            foreach (string r in carried.Compasses) yield return new ModuleSensor(r, "compass", SensingParts.CompassId, on, () => carried.Latest(r), place: At0(r));
            foreach (string r in carried.Imus) yield return new ModuleSensor(r, "imu", "mpu6050", on, () => carried.Latest(r), place: At0(r));
            foreach (var l in carried.Lidars)
                yield return new ModuleSensor(l.RefDes, "lidar", SensingParts.LidarId, on, () => carried.Scan(l.RefDes), l.Scanner.Spec, place: foot == null ? null : () => At(foot(l.RefDes), l.Centre));
        }

        /// <summary>[basinc-oku] The pressure and high-g modules of a vehicle or of a bare circuit, by designator.</summary>
        internal static IEnumerable<ISimSensor> Felt(SimRunner runner, string? on, Func<string, (Vec3 Position, Quat Orientation)>? foot = null)
        {
            foreach (var (r, part, type) in runner.FeltParts())
                yield return new ModuleSensor(r, type, part, on, () => runner.Felt(r), place: foot == null ? null : () => foot(r));
        }

        private static (Vec3 Position, Quat Orientation) At((Vec3 Position, Quat Orientation) foot, Vec3? centre) =>
            (foot.Position + foot.Orientation.Rotate(centre ?? Vec3.Zero), foot.Orientation);

        public JsonObject Describe()
        {
            var d = new JsonObject { ["module"] = _part };
            if (_label != null) d["label"] = _label;
            if (_camera != null)
            {
                d["model"] = _camera.Spec.Name;
                d["width"] = _camera.Width;
                d["height"] = _camera.Height;
                d["fov_deg"] = J.N(_camera.HorizontalFovDeg);
                d["fps"] = J.N(_camera.TargetFps);
                d["format"] = _camera.Format.ToString().ToLowerInvariant();
                d["encoding"] = RayCamera.Encoding(CameraOutput.Rgb);
            }

            if (_lidar == null) return d;
            d["model"] = _lidar.Id;
            d["layers"] = _lidar.ChannelElevationsDeg.Length;
            d["range_min"] = J.N(_lidar.MinRange);
            d["range_max"] = J.N(_lidar.MaxRange);
            return d;
        }

        public JsonObject Read()
        {
            var r = _latest();
            var o = new JsonObject { ["valid"] = r is { Powered: true }, ["frame"] = Name };
            if (r == null) return o;   // it has not measured yet
            o["powered"] = r.Powered;
            o["measured_at"] = J.N(r.Time);
            if (!r.Powered) return o;
            switch (r)
            {
                case LidarReading l: Scan(o, l.Scan); break;
                case CameraReading c:
                    double focal = CameraModels.FocalPixels(c.Width, c.HorizontalFovDeg);
                    o["width"] = c.Width;
                    o["height"] = c.Height;
                    o["encoding"] = RayCamera.Encoding(CameraOutput.Rgb);
                    o["step"] = c.Width * 3;
                    o["fx"] = J.N(focal);
                    o["fy"] = J.N(focal);
                    o["cx"] = J.N(c.Width / 2.0 - 0.5);
                    o["cy"] = J.N(c.Height / 2.0 - 0.5);
                    o["format"] = c.Format.ToString().ToLowerInvariant();   // as the board gets it
                    o["bytes"] = c.FrameBytes;
                    o["frame_number"] = c.FrameIndex;
                    o["fps"] = J.N(c.AchievedFps > 0 ? c.AchievedFps : double.NaN);   // null: one frame is no rate yet
                    o["exposure_ms"] = J.N(c.ExposureMs);
                    o["gain"] = J.N(c.Gain);
                    var rgb = new byte[c.Width * c.Height * 3];
                    for (int i = 0, k = 0; i < rgb.Length; i += 3, k += 4) (rgb[i], rgb[i + 1], rgb[i + 2]) = (c.Bgra[k + 2], c.Bgra[k + 1], c.Bgra[k]);
                    o["data"] = Convert.ToBase64String(rgb);
                    break;
                case LineSensorReading line:
                    o["channels"] = Eyes(line);
                    break;
                case GpsReading { Fix: { } fix }:
                    o["valid"] = fix.Valid;
                    o["satellites"] = fix.Satellites;
                    if (!fix.Valid) break;
                    o["latitude"] = J.N(fix.Latitude);
                    o["longitude"] = J.N(fix.Longitude);
                    o["altitude"] = J.N(fix.Altitude);
                    o["speed"] = J.N(fix.SpeedMps);
                    o["course_deg"] = J.N(fix.CourseDeg);
                    o["hdop"] = J.N(fix.Hdop);
                    break;
                case CompassReading c:
                    o["field_gauss"] = J.V(c.Field);
                    o["heading_deg"] = J.N(c.HeadingDeg);
                    break;
                case ImuReading i:
                    o["linear_acceleration"] = J.V(i.Accel);
                    o["angular_velocity"] = J.V(i.Gyro);
                    o["temperature_c"] = J.N(i.TemperatureC);
                    break;
                case PressureReading p:
                    o["pressure_pa"] = J.N(p.Pressure);
                    o["temperature_c"] = J.N(p.TemperatureC);
                    break;
                case AccelerometerReading a:
                    o["linear_acceleration"] = J.V(a.Accel);
                    break;
            }

            return o;
        }

        /// <summary>What each eye of a line module saw.</summary>
        internal static JsonArray Eyes(LineSensorReading line) => new JsonArray(line.Channels.Select(c => (JsonNode)new JsonObject
        {
            ["reflectance"] = J.N(c.Reflectance), ["distance"] = J.N(c.Distance), ["voltage"] = J.N(c.Voltage), ["low"] = c.DigitalLow
        }).ToArray());

        /// <summary>The last whole turn under the names of an added LiDAR's reading: counter-clockwise from behind, layer by layer from the lowest.</summary>
        private void Scan(JsonObject o, LidarScan scan)
        {
            var layers = (_lidar?.ChannelElevationsDeg ?? new[] { 0.0 }).OrderBy(e => e).ToArray();
            var ranges = new JsonArray();
            int hits = 0, samples = 0;
            foreach (double e in layers)
            {
                var row = scan.Evenly((float)e);
                samples = row.Length;
                foreach (double r in row)
                {
                    if (!double.IsNaN(r)) hits++;
                    ranges.Add(J.N(double.IsNaN(r) ? double.PositiveInfinity : Math.Round(r, 4)));
                }
            }

            double step = 2 * Math.PI / Math.Max(1, samples);
            o["scan_rate"] = J.N(scan.ScanRate);
            o["angle_min"] = J.N(-Math.PI);
            o["angle_max"] = J.N(-Math.PI + (samples - 1) * step);
            o["angle_increment"] = J.N(step);
            o["range_min"] = J.N(_lidar?.MinRange ?? 0);
            o["range_max"] = J.N(_lidar?.MaxRange ?? 0);
            o["layers"] = layers.Length;
            o["vfov"] = J.N((layers[^1] - layers[0]) * Math.PI / 180);
            o["elevation_min"] = J.N(layers[0] * Math.PI / 180);
            o["hits"] = hits;
            o["ranges"] = ranges;
        }
    }
}
