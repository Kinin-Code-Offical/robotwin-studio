using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>Datasheet description of a scanning LiDAR.</summary>
    public sealed class LidarSpec
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;

        /// <summary>Range measurements per second per channel.</summary>
        public double SampleRate { get; set; } = 8000;

        /// <summary>Default, slowest and fastest head rotation (Hz).</summary>
        public double ScanRate { get; set; } = 5.5;

        public double MinScanRate { get; set; } = 1;
        public double MaxScanRate { get; set; } = 10;

        public double MinRange { get; set; } = 0.15;

        /// <summary>Range on a white (≈80 % reflective) target (m); dark targets return from shorter.</summary>
        public double MaxRange { get; set; } = 12;

        /// <summary>Range noise: fraction of the distance (1σ) and a constant part (m).</summary>
        public double RangeNoiseFraction { get; set; } = 0.01;

        public double RangeNoiseFloor { get; set; } = 0.0005;

        /// <summary>Range resolution (m).</summary>
        public double Resolution { get; set; } = 0.0005;

        /// <summary>Elevation of each laser channel (degrees); one entry = a 2D scanner.</summary>
        public double[] ChannelElevationsDeg { get; set; } = { 0 };

        /// <summary>Angles grow clockwise seen from above (RPLIDAR convention).</summary>
        public bool Clockwise { get; set; } = true;

        public double SupplyVoltage { get; set; } = 5;
        public double SupplyCurrent { get; set; } = 0.3;

        /// <summary>
        /// [triangulation] A triangulation scanner's laser sits off the turn axis: its lateral offset (m) and how far its
        /// beam points behind the turret's angle (°). A point then lies at a bearing that depends on its distance, as a
        /// real A1's does (Slamtec's driver undoes it: 8° less about 24 mm / distance). 0 for a coaxial time-of-flight one.
        /// </summary>
        public double EmitterOffset { get; set; }

        public double BeamAngleDeg { get; set; }

        public double AngularResolutionDeg(double scanRate) => 360.0 * scanRate / Math.Max(1, SampleRate);

        /// <summary>RPLIDAR A1-class triangulation scanner: 360°, 8000 samples/s, 5.5 Hz (1–10), 0.15–12 m, ≈1 % range error.</summary>
        public static LidarSpec A1 => new LidarSpec { Id = "A1", Name = "360° 2D LiDAR (A1 sınıfı)", EmitterOffset = 0.024, BeamAngleDeg = 8 };

        /// <summary>LD06-class time-of-flight scanner: 4500 samples/s, 10 Hz (5–13), 0.02–12 m, ±45 mm.</summary>
        public static LidarSpec Ld06 => new LidarSpec
        {
            Id = "LD06", Name = "360° ToF LiDAR (LD06 sınıfı)", SampleRate = 4500, ScanRate = 10, MinScanRate = 5, MaxScanRate = 13, MinRange = 0.02,
            MaxRange = 12, RangeNoiseFraction = 0.0, RangeNoiseFloor = 0.015, Resolution = 0.001, Clockwise = true, SupplyCurrent = 0.18
        };

        /// <summary>
        /// 16-channel spinning LiDAR (VLP-16 class): ±15° in 2° steps, 10 Hz (5–20), 100 m, ±3 cm. The real
        /// sensor has 0.1–0.4° azimuth steps (≈300 000 points/s); the default here is 1° (57 600 points/s) to keep
        /// the ray casting real-time — set <c>azimuth</c> smaller if the computer keeps up.
        /// </summary>
        public static LidarSpec Vlp16 => new LidarSpec
        {
            Id = "VLP16", Name = "16 kanallı 3D LiDAR (VLP-16 sınıfı)", SampleRate = 3600, ScanRate = 10, MinScanRate = 5, MaxScanRate = 20,
            MinRange = 0.4, MaxRange = 100, RangeNoiseFraction = 0, RangeNoiseFloor = 0.015, Resolution = 0.002,
            ChannelElevationsDeg = Enumerable.Range(0, 16).Select(i => -15.0 + 2 * i).ToArray(), Clockwise = true, SupplyVoltage = 12, SupplyCurrent = 0.67
        };

        public static LidarSpec For(string? model)
        {
            string m = (model ?? string.Empty).ToUpperInvariant();
            if (m.Contains("16") || m.Contains("3D")) return Vlp16;
            if (m.Contains("LD06") || m.Contains("TOF")) return Ld06;
            return A1;
        }
    }

    /// <summary>[lidar-uart] One measurement as a streaming scanner takes it (see <see cref="LidarScanner.Measured"/>).</summary>
    public delegate void LidarMeasured(float bearingDeg, float rangeM, byte intensity, double time, float turretDeg);

    /// <summary>One completed revolution.</summary>
    public sealed class LidarScan
    {
        public double Time { get; set; }
        public double ScanRate { get; set; }

        /// <summary>Angle of each sample in the sensor's convention (degrees, clockwise from the front for 2D scanners).</summary>
        public float[] AnglesDeg { get; set; } = Array.Empty<float>();

        /// <summary>Elevation of each sample's channel (degrees).</summary>
        public float[] ElevationsDeg { get; set; } = Array.Empty<float>();

        /// <summary>Measured ranges (m); NaN = no return.</summary>
        public float[] Ranges { get; set; } = Array.Empty<float>();

        /// <summary>Return strength 0–255 (target reflectance and distance).</summary>
        public byte[] Intensities { get; set; } = Array.Empty<byte>();

        /// <summary>Hit points in world coordinates (NaN when no return) — for drawing.</summary>
        public Vec3[] Points { get; set; } = Array.Empty<Vec3>();

        /// <summary>Sensor origin when the scan finished.</summary>
        public Vec3 Origin { get; set; }

        public int Valid => Ranges.Count(r => !float.IsNaN(r));

        /// <summary>
        /// [arac-lidar] The turn as a laser scan is told: evenly spaced ranges (m), counter-clockwise from behind (−π) and one
        /// increment (2π / count) apart, of one channel (<paramref name="elevationDeg"/>; null: the one nearest the horizon).
        /// NaN: no return; the nearest of two that fall on the same bearing.
        /// </summary>
        public double[] Evenly(float? elevationDeg = null)
        {
            var take = Enumerable.Range(0, Ranges.Length);
            if (ElevationsDeg.Length == Ranges.Length && Ranges.Length > 0)
            {
                float channel = elevationDeg ?? ElevationsDeg.OrderBy(Math.Abs).First();
                take = take.Where(i => ElevationsDeg[i] == channel);
            }

            var mine = take.ToList();
            int n = Math.Max(1, mine.Count);
            var bins = Enumerable.Repeat(double.NaN, n).ToArray();
            foreach (int i in mine)
            {
                double r = Ranges[i];
                if (double.IsNaN(r)) continue;
                double a = Math.IEEERemainder(-AnglesDeg[i] * Math.PI / 180, 2 * Math.PI);   // counter-clockwise, −π … π
                int k = (int)Math.Round((a + Math.PI) / (2 * Math.PI / n)) % n;
                if (double.IsNaN(bins[k]) || r < bins[k]) bins[k] = r;
            }

            return bins;
        }
    }

    /// <summary>
    /// A spinning range finder: every sample is a ray cast at the head's current angle and the
    /// body's current pose (so a moving robot sees the motion smeared through one scan, like
    /// the real sensor), with distance-dependent noise, reflectance-dependent maximum range and
    /// range quantisation. Completed revolutions are published as <see cref="LidarScan"/>.
    /// </summary>
    public sealed class LidarScanner
    {
        private readonly Random _rng;
        private double _pending;
        private int _index;
        private float[] _angles = Array.Empty<float>();
        private float[] _elev = Array.Empty<float>();
        private float[] _ranges = Array.Empty<float>();
        private byte[] _intensity = Array.Empty<byte>();
        private Vec3[] _points = Array.Empty<Vec3>();
        private double _scanRate;

        public LidarScanner(LidarSpec spec, double scanRate, double azimuthStepDeg = 0, int seed = 1)
        {
            Spec = spec;
            _rng = new Random(seed);
            ScanRate = scanRate;
            AzimuthStepDeg = azimuthStepDeg;
            Reallocate();
        }

        public LidarSpec Spec { get; }

        /// <summary>Head rotation (Hz), clamped to the sensor's range.</summary>
        public double ScanRate
        {
            get => _scanRate;
            set => _scanRate = Math.Max(Spec.MinScanRate, Math.Min(Spec.MaxScanRate, value <= 0 ? Spec.ScanRate : value));
        }

        /// <summary>For multi-channel sensors: azimuth step (degrees); 0 = from the sample rate.</summary>
        public double AzimuthStepDeg { get; set; }

        /// <summary>Samples per revolution per channel.</summary>
        public int SamplesPerRevolution { get; private set; }

        public LidarScan? Latest { get; private set; }

        /// <summary>Raised when a revolution completes.</summary>
        public event Action<LidarScan>? ScanCompleted;

        /// <summary>
        /// [lidar-uart] Each measurement of the first channel as it is taken: its bearing (°) and range (m, NaN no return)
        /// from the turn axis, intensity, its time (s) within the step, and the turret's angle when it was taken (° — the
        /// bearing too for a coaxial scanner): what a scanner that streams its points sends.
        /// </summary>
        public LidarMeasured? Measured;

        /// <summary>Spinning (powered and motor on).</summary>
        public bool Running { get; set; } = true;

        /// <summary>[lidar-uart] Measures at another rate (an A1's standard SCAN: 2000 a second); the turn starts again.</summary>
        public void SetSampleRate(double samplesPerSecond)
        {
            if (samplesPerSecond <= 0 || Math.Abs(Spec.SampleRate - samplesPerSecond) < 1e-9) return;
            Spec.SampleRate = samplesPerSecond;
            Reallocate();
        }

        private void Reallocate()
        {
            double step = AzimuthStepDeg > 0 ? AzimuthStepDeg : Spec.AngularResolutionDeg(ScanRate);
            SamplesPerRevolution = Math.Max(8, (int)Math.Round(360.0 / step));
            int n = SamplesPerRevolution * Spec.ChannelElevationsDeg.Length;
            _angles = new float[n];
            _elev = new float[n];
            _ranges = new float[n];
            _intensity = new byte[n];
            _points = new Vec3[n];
            _index = 0;
        }

        /// <summary>[per-gpu] The fewest rays a step takes on <see cref="Advance"/>'s batch caster: fewer cost less one by one.</summary>
        public const int BatchRays = 64;

        /// <summary>The beam of column <paramref name="index"/>, channel <paramref name="ch"/>: its bearing, its emitter (off the axis) and its ray.</summary>
        private (double Az, bool OffAxis, double Sign, Vec3 Emitter, Vec3 Local, Vec3 From, Vec3 Dir) Beam(int index, int ch, Vec3 origin, Quat orientation)
        {
            int channels = Spec.ChannelElevationsDeg.Length;
            double az = index * 360.0 / SamplesPerRevolution;
            // [triangulation] the beam: off the axis and behind the turret on a triangulation scanner
            bool offAxis = Spec.EmitterOffset > 0 && channels == 1;
            double beamAz = offAxis ? az - Spec.BeamAngleDeg : az;
            double sign = Spec.Clockwise ? -1 : 1;
            double math = sign * beamAz * Math.PI / 180;
            var emitter = offAxis
                ? new Vec3(Math.Cos(math + sign * Math.PI / 2), Math.Sin(math + sign * Math.PI / 2), 0) * Spec.EmitterOffset
                : Vec3.Zero;
            double el = Spec.ChannelElevationsDeg[ch] * Math.PI / 180;
            var local = new Vec3(Math.Cos(el) * Math.Cos(math), Math.Cos(el) * Math.Sin(math), Math.Sin(el));
            var dir = orientation.Rotate(local);
            var from = offAxis ? origin + orientation.Rotate(emitter) : origin;
            return (az, offAxis, sign, emitter, local, from, dir);
        }

        /// <summary>
        /// Takes the samples due over <paramref name="dt"/>.
        /// <paramref name="cast"/>: world ray (origin, unit direction, max distance) → (distance or +∞, target reflectance 0–1).
        /// [per-gpu] <paramref name="castMany"/>: the same for all the step's rays at once (a GPU's), when there are
        /// <see cref="BatchRays"/> or more; the samples are the same, taken in the same order.
        /// </summary>
        public void Advance(double time, double dt, Vec3 origin, Quat orientation, Func<Vec3, Vec3, double, (double Distance, double Reflectance)> cast,
            Func<IReadOnlyList<SceneRay>, (double Distance, double Reflectance)[]>? castMany = null)
        {
            if (!Running || dt <= 0) return;
            int channels = Spec.ChannelElevationsDeg.Length;
            if (_ranges.Length != SamplesPerRevolution * channels) Reallocate();
            double columnsPerSecond = SamplesPerRevolution * ScanRate;
            _pending += dt * columnsPerSecond;
            int columns = (int)_pending;
            _pending -= columns;
            columns = Math.Min(columns, SamplesPerRevolution);
            (double Distance, double Reflectance)[]? cast0 = null;
            if (castMany != null && columns * channels >= BatchRays)
            {
                var rays = new SceneRay[columns * channels];
                for (int c = 0; c < columns; c++)
                    for (int ch = 0; ch < channels; ch++)
                    {
                        var beam = Beam((_index + c) % SamplesPerRevolution, ch, origin, orientation);
                        rays[c * channels + ch] = new SceneRay(beam.From, beam.Dir, Spec.MaxRange * 1.05);
                    }

                cast0 = castMany(rays);
            }

            for (int c = 0; c < columns; c++)
            {
                double az = _index * 360.0 / SamplesPerRevolution;
                for (int ch = 0; ch < channels; ch++)
                {
                    var (_, offAxis, sign, emitter, local, from, dir) = Beam(_index, ch, origin, orientation);
                    var (d, refl) = cast0 != null ? cast0[c * channels + ch] : cast(from, dir, Spec.MaxRange * 1.05);
                    double reach = Spec.MaxRange * Math.Max(0.3, Math.Min(1.0, Math.Sqrt(Math.Max(0.01, refl) / 0.8)));
                    int k = _index * channels + ch;
                    _angles[k] = (float)az;
                    _elev[k] = (float)Spec.ChannelElevationsDeg[ch];
                    if (double.IsInfinity(d) || d > reach || d < Spec.MinRange)
                    {
                        _ranges[k] = float.NaN;
                        _intensity[k] = 0;
                        _points[k] = new Vec3(double.NaN, double.NaN, double.NaN);
                        continue;
                    }

                    double sigma = Spec.RangeNoiseFloor + Spec.RangeNoiseFraction * d;
                    double m = d + sigma * Gauss();
                    if (offAxis)
                    {
                        // [triangulation] the point as seen from the axis: its bearing and its range from there
                        var hit = emitter + local * m;
                        double range = Math.Sqrt(hit.X * hit.X + hit.Y * hit.Y + hit.Z * hit.Z);
                        double bearing = sign * Math.Atan2(hit.Y, hit.X) * 180 / Math.PI;
                        bearing %= 360;
                        if (bearing < 0) bearing += 360;
                        _angles[k] = (float)bearing;
                        if (Spec.Resolution > 0) range = Math.Round(range / Spec.Resolution) * Spec.Resolution;
                        _ranges[k] = (float)Math.Max(Spec.MinRange, range);
                        _points[k] = origin + orientation.Rotate(hit);
                    }
                    else
                    {
                        if (Spec.Resolution > 0) m = Math.Round(m / Spec.Resolution) * Spec.Resolution;
                        _ranges[k] = (float)Math.Max(Spec.MinRange, m);
                        _points[k] = origin + dir * m;
                    }

                    _intensity[k] = (byte)Math.Max(1, Math.Min(255, 255 * refl * Math.Min(1, 2.0 / Math.Max(0.5, d))));
                }

                if (Measured != null)
                {
                    int k0 = _index * channels;
                    Measured(_angles[k0], _ranges[k0], _intensity[k0], time - dt + (c + 1) * dt / columns, (float)az);
                }

                _index++;
                if (_index >= SamplesPerRevolution)
                {
                    Latest = new LidarScan
                    {
                        Time = time, ScanRate = ScanRate, AnglesDeg = (float[])_angles.Clone(), ElevationsDeg = (float[])_elev.Clone(), Ranges = (float[])_ranges.Clone(),
                        Intensities = (byte[])_intensity.Clone(), Points = (Vec3[])_points.Clone(), Origin = origin
                    };
                    _index = 0;
                    ScanCompleted?.Invoke(Latest);
                }
            }
        }

        private double Gauss()
        {
            double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }
    }
}
