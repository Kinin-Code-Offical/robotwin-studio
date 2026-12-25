using System;
using System.Collections.Generic;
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
    /// [arac-pusula] The compasses, IMUs, GPS receivers, LiDARs and cameras on a vehicle or on a bare circuit: the Earth's field
    /// in each one's own axes, its place and what stands around it, at each module's own rate. In a world <see cref="WorldSensing"/>
    /// does this for each part. [arac-okuma] Each keeps what it measured last, for who reads it from outside.
    /// </summary>
    public sealed class CarriedSensors
    {
        private sealed class Gps
        {
            public string RefDes = string.Empty;
            public GpsReceiver Receiver = null!;
            public GpsPort? Port;
            public GpsReading? Last;
        }

        private sealed class Compass
        {
            public string RefDes = string.Empty;
            public Hmc5883l Chip = null!;
            public Random Rng = null!;
            public double Next;
            public CompassReading? Last;
        }

        private sealed class Imu
        {
            public string RefDes = string.Empty;
            public Mpu6050 Chip = null!;
            public ImuModel Model = null!;
            public double At;
            public ImuReading? Last;
        }

        /// <summary>How a module moves: where its foot is, how it is turned, its velocity and its turning (world axes).</summary>
        public readonly struct Motion
        {
            public Motion(Vec3 position, Quat orientation, Vec3 velocity, Vec3 angularVelocity)
            {
                Position = position;
                Orientation = orientation;
                Velocity = velocity;
                AngularVelocity = angularVelocity;
            }

            public Vec3 Position { get; }
            public Quat Orientation { get; }
            public Vec3 Velocity { get; }
            public Vec3 AngularVelocity { get; }

            /// <summary>Lying on the bench, its X to the east.</summary>
            public static Motion None => new Motion(Vec3.Zero, Quat.Identity, Vec3.Zero, Vec3.Zero);
        }

        /// <summary>The least supply (V) a chip on the I²C bus works at.</summary>
        internal const double ChipSupply = 2.7;

        private readonly CompiledCircuit _circuit;
        private readonly Compass[] _compasses;
        private readonly Imu[] _imus;
        private readonly Gps[] _gps;
        private readonly LidarUnit[] _lidars;
        private readonly LidarReading?[] _scans;
        private readonly CameraUnit[] _cameras;
        private readonly double _lux;
        private readonly Vec3 _earth;

        /// <param name="circuit">The run's circuit.</param>
        /// <param name="parts">Its parts with their resolved parameters.</param>
        /// <param name="onBus">What is on its I²C buses, by designator.</param>
        /// <param name="seed">The run's.</param>
        /// <param name="place">Where on Earth it is; null: where a new world is.</param>
        public CarriedSensors(CompiledCircuit circuit, IEnumerable<(string RefDes, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> parts,
            IEnumerable<KeyValuePair<string, II2cDevice>> onBus, int seed, SensingEnvironment? place = null)
        {
            place ??= new SensingEnvironment();
            Place = place;
            _circuit = circuit;
            var (x, y, z) = place.MagneticField();
            _earth = new Vec3(x, y, z) * 0.01;   // µT → Gauss
            var all = parts.ToList();
            var bus = onBus.ToList();
            T? Chip<T>(string refDes) where T : class, II2cDevice => bus.FirstOrDefault(d => string.Equals(d.Key, refDes, StringComparison.OrdinalIgnoreCase)).Value as T;
            // [arac-okuma] a module no board reads measures too, for who reads it from outside
            _compasses = all.Where(p => p.Def.Id == SensingParts.CompassId).Select(p => new Compass
            {
                RefDes = p.RefDes,
                Chip = Chip<Hmc5883l>(p.RefDes) ?? new Hmc5883l { HardIron = p.Parameters.TryGetValue(SensingParts.HardIronKey, out var iron) ? iron : null },
                Rng = new Random(Automation.J.StableHash(p.RefDes) ^ (seed * 5883))
            }).ToArray();
            // [arac-mpu] its zero is off, drifts and warms as a world's does: a sketch that did not calibrate it flew here
            _imus = all.Where(p => p.Def.Id == "mpu6050").Select(p =>
            {
                var chip = Chip<Mpu6050>(p.RefDes) ?? new Mpu6050();
                var model = new ImuModel(ImuSpec.Mpu6050, Automation.J.StableHash(p.RefDes) ^ (seed * 6050));
                chip.AccelNoise = model.AccelSigma;
                chip.GyroNoise = model.GyroSigma;
                return new Imu { RefDes = p.RefDes, Chip = chip, Model = model };
            }).ToArray();
            _lidars = all.Where(p => p.Def.Id == SensingParts.LidarId)
                .Select(p => new LidarUnit(p.RefDes, p.RefDes, p.Parameters, Automation.J.StableHash(p.RefDes) ^ (seed * 104729), circuit)).ToArray();
            _scans = new LidarReading?[_lidars.Length];
            _cameras = all.Where(p => p.Def.Id == SensingParts.CameraId).Select(p => new CameraUnit(p.RefDes, p.RefDes, p.RefDes, p.Parameters)).ToArray();
            _lux = place.AmbientLux;
            _gps = all.Where(p => p.Def.Id == SensingParts.GpsId).Select(p => new Gps
            {
                RefDes = p.RefDes,
                Receiver = GpsReceiver.Of(p.Parameters, place, Automation.J.StableHash(p.RefDes) ^ (seed * 7919)),
                Port = circuit.Device<DigitalPin>(p.RefDes + ".TXD") is { } tx ? new GpsPort(tx, p.Parameters) : null
            }).ToArray();
        }

        /// <summary>The receiver of the GPS module with this designator; null when there is none.</summary>
        public GpsReceiver? Receiver(string refDes) => _gps.FirstOrDefault(g => string.Equals(g.RefDes, refDes, StringComparison.OrdinalIgnoreCase))?.Receiver;

        /// <summary>Where on Earth it is, and its light.</summary>
        internal SensingEnvironment Place { get; }

        /// <summary>[arac-okuma] The designators of its GPS receivers, compasses and IMUs.</summary>
        internal IEnumerable<string> Receivers => _gps.Select(g => g.RefDes);

        internal IEnumerable<string> Compasses => _compasses.Select(c => c.RefDes);
        internal IEnumerable<string> Imus => _imus.Select(i => i.RefDes);

        /// <summary>[arac-okuma] What the GPS receiver, compass or IMU with this designator measured last; null: nothing yet.</summary>
        public SensorReading? Latest(string refDes)
        {
            bool Is(string other) => string.Equals(other, refDes, StringComparison.OrdinalIgnoreCase);
            foreach (var g in _gps) if (Is(g.RefDes)) return g.Last;
            foreach (var c in _compasses) if (Is(c.RefDes)) return c.Last;
            foreach (var i in _imus) if (Is(i.RefDes)) return i.Last;
            return null;
        }

        /// <summary>[arac-kamera] Its cameras.</summary>
        public IReadOnlyList<CameraUnit> Cameras => _cameras;

        /// <summary>[arac-kamera] Gives a camera its picture, drawn from <paramref name="eye"/>, in the room's light.</summary>
        /// <param name="turning">How what carries it turns (rad/s, world).</param>
        /// <param name="cast">How far a ray gets (origin, direction, farthest); null: nothing is around.</param>
        internal void Take(CameraUnit camera, byte[] bgra, double time, Vec3 eye, Quat turned, Vec3 turning, Func<Vec3, Vec3, double, double>? cast)
        {
            var own = turned.InverseRotate(turning);
            camera.Submit(bgra, camera.Width, camera.Height, time, new CameraMotion { Yaw = own.Z, Pitch = own.Y, Roll = own.X }, _lux, null,
                cast == null ? null : camera.Depth(eye, turned, camera.Width, camera.Height, cast));
        }

        /// <summary>[arac-lidar] Its LiDARs.</summary>
        public IReadOnlyList<LidarUnit> Lidars => _lidars;

        /// <summary>[arac-lidar] The last whole turn of the LiDAR with this designator, or that it stopped; null: it has not turned once.</summary>
        public LidarReading? Scan(string refDes)
        {
            int i = Array.FindIndex(_lidars, l => string.Equals(l.RefDes, refDes, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? null : _scans[i];
        }

        /// <summary>[arac-lidar] The LiDARs' beams over the last <paramref name="dt"/>.</summary>
        /// <param name="foot">Where each stands and how it is turned.</param>
        /// <param name="cast">What a beam meets (origin, direction, farthest → distance, reflectance); null: nothing is around.</param>
        public void Scan(AnalogSimulator sim, double dt, Func<LidarUnit, (Vec3 Position, Quat Orientation)>? foot = null,
            Func<Vec3, Vec3, double, (double Distance, double Reflectance)>? cast = null)
        {
            for (int i = 0; i < _lidars.Length; i++)
            {
                var l = _lidars[i];
                double gnd = _circuit.PinVoltage(sim, l.RefDes, "GND"), vcc = _circuit.PinVoltage(sim, l.RefDes, "VCC") - gnd;
                var news = l.Advance(sim.Time, dt, double.IsNaN(vcc) ? 0 : vcc, _circuit.PinVoltage(sim, l.RefDes, "MOTOCTL") - gnd,
                    foot?.Invoke(l) ?? (Vec3.Zero, Quat.Identity), cast ?? ((_, _, _) => (double.PositiveInfinity, 0)));
                if (news == null) continue;
                news.ObjectId = news.Name = l.RefDes;
                _scans[i] = news;
            }
        }

        /// <summary>What they measure at <paramref name="sim"/>'s time.</summary>
        /// <param name="moved">When what carries them last moved (s): the mechanics go in steps of their own.</param>
        /// <param name="gravity">As bodies fall there (m/s²).</param>
        /// <param name="celsius">How warm it is.</param>
        /// <param name="motion">How the module with a designator moves; null: they lie on the bench.</param>
        public void Advance(AnalogSimulator sim, double moved, Vec3 gravity, double celsius, Func<string, Motion>? motion = null)
        {
            double time = sim.Time;
            foreach (var c in _compasses)
            {
                var chip = c.Chip;
                var turned = motion?.Invoke(c.RefDes).Orientation ?? Quat.Identity;
                var field = (turned.InverseRotate(_earth) + chip.HardIronField) * Hmc5883l.Sensitivity(celsius);
                chip.FieldX = field.X;   // a single measurement takes the field as it asks
                chip.FieldY = field.Y;
                chip.FieldZ = field.Z;
                if (time < c.Next - 1e-12) continue;
                c.Next = time + 1.0 / chip.OutputRate;
                if (chip.Continuous) chip.Measure();
                var said = field + new Vec3(Gauss(c.Rng), Gauss(c.Rng), Gauss(c.Rng)) * chip.Noise;
                c.Last = new CompassReading
                {
                    ObjectId = c.RefDes, Name = c.RefDes, Time = time, Powered = Supply(sim, c.RefDes) > ChipSupply,
                    Field = said, HeadingDeg = (Math.Atan2(said.Y, said.X) * 180 / Math.PI + 360) % 360
                };
            }

            foreach (var i in _imus)
            {
                double step = moved - i.At;
                if (step < 1e-3 * 0.999) continue;   // [d1-4] between the mechanics' steps nothing is felt anew
                i.At = moved;
                var m = motion?.Invoke(i.RefDes) ?? Motion.None;
                i.Model.Update(step, m.Orientation, m.Velocity, m.AngularVelocity, gravity, addNoise: false, mountC: celsius);
                var (a, g) = (i.Model.Accel, i.Model.Gyro);
                (i.Chip.AccelX, i.Chip.AccelY, i.Chip.AccelZ) = (a.X, a.Y, a.Z);
                (i.Chip.GyroX, i.Chip.GyroY, i.Chip.GyroZ) = (g.X, g.Y, g.Z);
                i.Chip.TemperatureC = i.Model.TemperatureC;
                i.Last = new ImuReading
                {
                    ObjectId = i.RefDes, Name = i.RefDes, Time = time, Powered = Supply(sim, i.RefDes) > ChipSupply,
                    Accel = a, Gyro = g, TrueAccel = i.Model.TrueAccel, TrueGyro = i.Model.TrueGyro, Orientation = m.Orientation, TemperatureC = i.Model.TemperatureC
                };
            }

            foreach (var c in _cameras)
            {
                c.UpdatePower(Supply(sim, c.RefDes));
            }

            foreach (var g in _gps)
            {
                bool powered = Supply(sim, g.RefDes) >= GpsReceiver.MinSupply;
                var m = motion?.Invoke(g.RefDes) ?? Motion.None;
                if (g.Receiver.Update(time, m.Position, m.Velocity, powered) is { } fix && powered)
                {
                    g.Last = new GpsReading { ObjectId = g.RefDes, Name = g.RefDes, Time = time, Fix = fix };
                    g.Port?.Send(fix.Nmea, time);
                }
                else if (!powered && g.Last is not { Powered: false }) g.Last = new GpsReading { ObjectId = g.RefDes, Name = g.RefDes, Time = time, Powered = false };
            }
        }

        private double Supply(AnalogSimulator sim, string refDes)
        {
            double volts = _circuit.PinVoltage(sim, refDes, "VCC") - _circuit.PinVoltage(sim, refDes, "GND");
            return double.IsNaN(volts) ? 0 : volts;
        }

        private static double Gauss(Random rng) => Math.Sqrt(-2 * Math.Log(1.0 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
    }

    /// <summary>[uart-pins] A GPS receiver's UART on its TX pin, bit by bit at its baud rate.</summary>
    internal sealed class GpsPort
    {
        private readonly Industrial.UartLine _line;
        private double _busyUntil;

        public GpsPort(DigitalPin tx, IReadOnlyDictionary<string, string> parameters)
        {
            double baud = SiValue.TryParse(parameters.TryGetValue("baud", out var b) ? b : "9600", out double v) && v > 0 ? v : 9600;
            _line = new Industrial.UartLine(null, tx, baud, new Industrial.SerialFormat(8, 0, 1));
        }

        /// <summary>An epoch's messages; those that would overflow its buffer are dropped.</summary>
        public void Send(string nmea, double time)
        {
            var tx = _line.Tx!;
            var bytes = System.Text.Encoding.ASCII.GetBytes(nmea);
            double start = Math.Max(time, double.IsNaN(tx.Time) ? time : tx.Time);
            double waiting = Math.Max(0, _busyUntil - start) / _line.CharTime;
            if (waiting + bytes.Length <= WorldSensing.GpsTxBuffer) _busyUntil = _line.Send(bytes, start);
        }
    }
}
