using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Sandbox.Sensing;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [r-sensor] What every sensor measured, as its firmware got it: a line sensor's reflectance, output and spot on the floor
    /// per channel, an IMU's acceleration and turn rate, a pressure module's pressure, a compass's heading, a GPS fix, an encoder's count and speed, a camera's
    /// exposure and frame rate, and a LiDAR's scan points (<see cref="AnalysisResult.Lidars"/>, at most twenty scans a second).
    /// The render replays them and the API reads them as channels ("sense/…").
    /// </summary>
    public sealed partial class WorldProbe
    {
        private readonly Dictionary<string, Channel> _sense = new Dictionary<string, Channel>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _lastScan = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Scans a second a LiDAR's track keeps (a scan is hundreds of points).</summary>
        private const double ScansPerSecond = 20;

        private void SampleSensors(double t)
        {
            var sensing = _runner.Sensing;
            if (sensing == null) return;
            foreach (var r in sensing.Sensors.All)
            {
                string id = r.ObjectId;
                string name = _runner.World.Find(id)?.Name ?? r.Name;
                void S(string key, string label, string unit, double v)
                {
                    string full = "sense/" + id + "/" + key;
                    if (!_sense.TryGetValue(full, out var ch))
                    {
                        ch = _store.Get(full, name + " · " + label, unit, "Sensörler/" + name);
                        while (ch.Count < _store.Count) ch.Append(double.NaN);
                        _sense[full] = ch;
                    }

                    _store.Set(ch, r.Powered ? v : double.NaN);
                }

                switch (r)
                {
                    case LineSensorReading line:
                        for (int k = 0; k < line.Channels.Length; k++)
                        {
                            var c = line.Channels[k];
                            string n = line.Channels.Length > 1 ? (k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ". " : string.Empty;
                            S("line" + k, n + "yansıma", string.Empty, c.Reflectance);
                            if (double.IsFinite(c.Voltage)) S("line" + k + "_v", n + "çıkış", "V", c.Voltage);
                            S("line" + k + "_x", n + "leke x", "m", c.Spot.X);
                            S("line" + k + "_y", n + "leke y", "m", c.Spot.Y);
                            S("line" + k + "_z", n + "leke z", "m", c.Spot.Z);
                        }

                        break;
                    case ImuReading imu:
                        S("ax", "ivme x", "m/s²", imu.Accel.X);
                        S("ay", "ivme y", "m/s²", imu.Accel.Y);
                        S("az", "ivme z", "m/s²", imu.Accel.Z);
                        S("gx", "dönüş hızı x", "rad/s", imu.Gyro.X);
                        S("gy", "dönüş hızı y", "rad/s", imu.Gyro.Y);
                        S("gz", "dönüş hızı z", "rad/s", imu.Gyro.Z);
                        if (double.IsFinite(imu.TemperatureC)) S("temp", "çip sıcaklığı", "°C", imu.TemperatureC);
                        break;
                    case PressureReading air:
                        S("pressure", "basınç", "Pa", air.Pressure);
                        S("temp", "çip sıcaklığı", "°C", air.TemperatureC);
                        break;
                    case AccelerometerReading g:
                        S("ax", "ivme x", "m/s²", g.Accel.X);
                        S("ay", "ivme y", "m/s²", g.Accel.Y);
                        S("az", "ivme z", "m/s²", g.Accel.Z);
                        break;
                    case CompassReading compass:
                        S("heading", "yön", "°", compass.HeadingDeg);
                        break;
                    case GpsReading gps:
                        S("fix", "konum geçerli", string.Empty, gps.Fix.Valid ? 1 : 0);
                        S("lat", "enlem", "°", gps.Fix.Latitude);
                        S("lon", "boylam", "°", gps.Fix.Longitude);
                        S("alt", "yükseklik", "m", gps.Fix.Altitude);
                        S("speed", "hız", "m/s", gps.Fix.SpeedMps);
                        S("sats", "uydu", string.Empty, gps.Fix.Satellites);
                        break;
                    case EncoderReading enc:
                        S("count", "sayım", string.Empty, enc.Count);
                        S("rpm", "devir", "rpm", enc.OutputRpm);
                        break;
                    case CameraReading cam:
                        S("level", "ortalama parlaklık", string.Empty, cam.MeanLevel);
                        S("fps", "kare hızı", "fps", cam.AchievedFps);
                        S("exposure", "pozlama", "ms", cam.ExposureMs);
                        break;
                    case LidarReading lidar:
                    {
                        var scan = lidar.Scan;
                        S("points", "geçerli nokta", string.Empty, scan.Valid);
                        double nearest = scan.Ranges.Where(x => !float.IsNaN(x)).Select(x => (double)x).DefaultIfEmpty(double.NaN).Min();
                        S("nearest", "en yakın", "m", nearest);
                        if (_lastScan.TryGetValue(id, out double last) && t - last < 1 / ScansPerSecond - 1e-9) break;
                        _lastScan[id] = t;
                        var track = _result.Lidars.FirstOrDefault(x => x.ObjectId == id);
                        if (track == null) _result.Lidars.Add(track = new LidarTrack { ObjectId = id, Name = name });
                        track.Add(t, scan.Origin, scan.Points);
                        break;
                    }
                }
            }
        }
    }
}
