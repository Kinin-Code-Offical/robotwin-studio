using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Firmware.Devices;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [havacilik-i2c] The pressure modules (BMP280, MS5611, MS5837) and high-g accelerometers (ADXL375) on the boards' buses, and what
    /// they feel where they are: the pressure round them, their temperature, how what carries them speeds up. One for a world, a
    /// vehicle and a bare circuit. Their register models stood in the library with no bus to answer on.
    /// </summary>
    public sealed class FeltModules
    {
        /// <summary>
        /// ADXL375 (sheet, Rev. B): ±400 mg of zero offset, ±10 mg/°C of it with the temperature. The chip's own noise is its
        /// register model's (<see cref="Adxl375"/>); half its output rate is its bandwidth.
        /// </summary>
        private static ImuSpec HighGSpec => new ImuSpec
        {
            AccelBiasMg = 400, AccelBiasTempco = 10, AccelBiasWalk = 0, GyroBiasDps = 0, GyroBiasWalk = 0, GyroBiasTempco = 0, GyroScaleTempco = 0, SelfHeating = 0
        };

        private sealed class HighG
        {
            public string RefDes = string.Empty;
            public Adxl375 Chip = null!;
            public ImuModel Model = null!;
            public double At;
        }

        private sealed class Gauge
        {
            public string RefDes = string.Empty;
            public IPressureChip Chip = null!;
            public double At = double.NegativeInfinity;
        }

        private readonly List<Gauge> _pressures = new List<Gauge>();
        private readonly List<HighG> _highG = new List<HighG>();
        private double _at = double.NegativeInfinity;

        /// <summary>Follows <paramref name="device"/> when it is one of them.</summary>
        /// <param name="seed">Of its zero offsets: two parts are not off alike.</param>
        internal void Add(string refDes, object device, int seed)
        {
            if (device is IPressureChip pressure) _pressures.Add(new Gauge { RefDes = refDes, Chip = pressure });
            if (device is Adxl375 chip) _highG.Add(new HighG { RefDes = refDes, Chip = chip, Model = new ImuModel(HighGSpec, seed) });
        }

        /// <summary>[basinc-oku] The sensor it is among a run's ("pressure", "accelerometer"); null: a part that is none of them.</summary>
        internal static string? TypeOf(string? partId) => partId switch
        {
            Design.AvionicsParts.Bmp280Id or Design.AvionicsParts.Ms5611Id or Design.AvionicsParts.Ms5837Id => "pressure",
            Design.AvionicsParts.Adxl375Id => "accelerometer",
            _ => null
        };

        /// <summary>[basinc-oku] What the module measured last, as its chip gives it to a program; null: nothing yet, or no board can ask it.</summary>
        internal SensorReading? Latest(string refDes, string objectId, string name)
        {
            foreach (var g in _pressures)
            {
                if (g.RefDes != refDes) continue;
                if (!g.Chip.Supplied) return new PressureReading { ObjectId = objectId, Name = name, Time = double.NaN, Powered = false };
                return g.Chip.Last is { } told ? new PressureReading { ObjectId = objectId, Name = name, Time = told.Time, Pressure = told.Pascal, TemperatureC = told.Celsius, TruePressure = told.Around } : null;
            }

            foreach (var u in _highG)
            {
                if (u.RefDes != refDes) continue;
                if (!u.Chip.Supplied) return new AccelerometerReading { ObjectId = objectId, Name = name, Time = double.NaN, Powered = false };
                return u.Chip.SampledAt is { } at ? new AccelerometerReading { ObjectId = objectId, Name = name, Time = at, Accel = u.Chip.Sampled, TrueAccel = u.Model.TrueAccel } : null;
            }

            return null;
        }

        /// <summary>[basinc-oku] The modules that a board can ask.</summary>
        internal IEnumerable<string> Asked => _pressures.Select(g => g.RefDes).Concat(_highG.Select(u => u.RefDes));

        internal void Clear()
        {
            _pressures.Clear();
            _highG.Clear();
            _at = double.NegativeInfinity;
        }

        /// <summary>What they feel at <paramref name="moved"/>, when what carries them last moved (s).</summary>
        /// <param name="gravity">As bodies fall there (m/s²).</param>
        /// <param name="motion">How the module with a designator moves.</param>
        /// <param name="pressure">The pressure round it (Pa).</param>
        /// <param name="celsius">Its temperature.</param>
        internal void Advance(double moved, Vec3 gravity, Func<string, CarriedSensors.Motion> motion, Func<string, double> pressure, Func<string, double> celsius)
        {
            if (moved - _at < 1e-3 * 0.999) return;   // [d1-4] between the mechanics' steps nothing is felt anew
            _at = moved;
            foreach (var g in _pressures)
            {
                // it takes its sample as a conversion ends: what is round it is looked up then, and now and then for one that begins
                if (g.Chip.ConversionEnds is { } ends ? ends > moved + 1.5e-3 : moved - g.At < 0.01) continue;
                g.At = moved;
                g.Chip.Pressure = pressure(g.RefDes);
                g.Chip.TemperatureC = celsius(g.RefDes);
                g.Chip.Settle();
            }

            foreach (var u in _highG)
            {
                double step = moved - u.At;
                u.At = moved;
                var m = motion(u.RefDes);
                u.Model.Spec.Bandwidth = u.Chip.OutputRate / 2;
                u.Model.Update(step, m.Orientation, m.Velocity, m.AngularVelocity, gravity, addNoise: false, mountC: celsius(u.RefDes));
                (u.Chip.AccelX, u.Chip.AccelY, u.Chip.AccelZ) = (u.Model.Accel.X, u.Model.Accel.Y, u.Model.Accel.Z);
                u.Chip.Update();
            }
        }
    }
}
