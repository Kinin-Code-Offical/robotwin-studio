using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [arac-pusula] The compasses, GPS receivers, LiDARs and cameras on a vehicle or on a bare circuit: the Earth's field in the
    /// axes of what carries them, its place and what stands around it, at each module's own rate. In a world <see cref="WorldSensing"/>
    /// does this for each part.
    /// </summary>
    public sealed class CarriedSensors
    {
        private sealed class Gps
        {
            public string RefDes = string.Empty;
            public GpsReceiver Receiver = null!;
            public GpsPort? Port;
        }

        private readonly CompiledCircuit _circuit;
        private readonly Hmc5883l[] _compasses;
        private readonly double[] _next;
        private readonly Gps[] _gps;
        private readonly LidarUnit[] _lidars;
        private readonly LidarReading?[] _scans;
        private readonly CameraUnit[] _cameras;
        private readonly double _lux;
        private readonly Vec3 _earth;

        /// <param name="circuit">The run's circuit.</param>
        /// <param name="parts">Its parts with their resolved parameters.</param>
        /// <param name="onBus">What is on its I²C buses.</param>
        /// <param name="seed">The run's.</param>
        /// <param name="place">Where on Earth it is; null: where a new world is.</param>
        public CarriedSensors(CompiledCircuit circuit, IEnumerable<(string RefDes, PartDefinition Def, IReadOnlyDictionary<string, string> Parameters)> parts,
            IEnumerable<II2cDevice> onBus, int seed, SensingEnvironment? place = null)
        {
            place ??= new SensingEnvironment();
            _circuit = circuit;
            _compasses = onBus.OfType<Hmc5883l>().ToArray();
            _next = new double[_compasses.Length];
            var (x, y, z) = place.MagneticField();
            _earth = new Vec3(x, y, z) * 0.01;   // µT → Gauss
            var all = parts.ToList();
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

        /// <summary>What they measure at <paramref name="sim"/>'s time on a carrier there, turned and moving so, at <paramref name="celsius"/>.</summary>
        public void Advance(AnalogSimulator sim, Vec3 position, Quat carrier, Vec3 velocity, double celsius)
        {
            double time = sim.Time;
            for (int i = 0; i < _compasses.Length; i++)
            {
                var chip = _compasses[i];
                var field = (carrier.InverseRotate(_earth) + chip.HardIronField) * Hmc5883l.Sensitivity(celsius);
                chip.FieldX = field.X;   // a single measurement takes the field as it asks
                chip.FieldY = field.Y;
                chip.FieldZ = field.Z;
                if (time < _next[i] - 1e-12) continue;
                _next[i] = time + 1.0 / chip.OutputRate;
                if (chip.Continuous) chip.Measure();
            }

            foreach (var c in _cameras)
            {
                double volts = _circuit.PinVoltage(sim, c.RefDes, "VCC") - _circuit.PinVoltage(sim, c.RefDes, "GND");
                c.UpdatePower(double.IsNaN(volts) ? 0 : volts);
            }

            foreach (var g in _gps)
            {
                bool powered = _circuit.PinVoltage(sim, g.RefDes, "VCC") - _circuit.PinVoltage(sim, g.RefDes, "GND") >= GpsReceiver.MinSupply;
                if (g.Receiver.Update(time, position, velocity, powered) is { } fix && powered) g.Port?.Send(fix.Nmea, time);
            }
        }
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
