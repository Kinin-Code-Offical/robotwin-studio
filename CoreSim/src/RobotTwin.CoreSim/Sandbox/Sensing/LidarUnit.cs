using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [arac-lidar] A LiDAR module on a circuit: its scanner, the supply and the motor pin it turns on, and its UART — an LD06
    /// streams its points, an RPLIDAR A1 answers requests. A world, a vehicle and a bare circuit all run this one; each gives
    /// it its place and what its beams meet.
    /// </summary>
    public sealed class LidarUnit
    {
        private readonly Ld06Encoder? _ld06;
        private readonly RplidarA1? _a1;
        private readonly Industrial.UartLine? _line;
        private double _onSince;

        /// <param name="id">Whose it is: an object's id in a world, the part's designator on a vehicle or a bare circuit.</param>
        /// <param name="refDes">Its designator in <paramref name="circuit"/>.</param>
        /// <param name="p">Its resolved parameters.</param>
        /// <param name="seed">Of its range noise.</param>
        internal LidarUnit(string id, string refDes, IReadOnlyDictionary<string, string> p, int seed, CompiledCircuit circuit)
        {
            Id = id;
            RefDes = refDes;
            string model = p.TryGetValue("model", out var m) ? m : "A1";
            var spec = LidarSpec.For(model);
            double rate = SiValue.TryParse(p.TryGetValue("scanrate", out var sr) ? sr : "0", out double r) ? r : 0;
            double az = SiValue.TryParse(p.TryGetValue("azimuth", out var a) ? a : "0", out double av) ? av : 0;
            Scanner = new LidarScanner(spec, rate, spec.ChannelElevationsDeg.Length > 1 ? Math.Max(0.1, az) : 0, seed);
            Centre = SensingParts.LidarCentre(model);
            if (circuit.Device<DigitalPin>(refDes + ".TXD") is not { } tx) return;
            if (spec.Id == "LD06")
            {
                // [lidar-uart] an LD06 streams its points out of its TX pin, 230 400 baud 8N1
                var line = new Industrial.UartLine(null, tx, Ld06Encoder.Baud, new Industrial.SerialFormat(8, 0, 1));
                var encoder = new Ld06Encoder();
                Scanner.Measured = (angle, range, strength, at, _) =>
                {
                    var packet = encoder.Add(angle, range, strength, Scanner.ScanRate * 360, at - _onSince);
                    if (packet != null) line.Send(packet, Math.Max(at, double.IsNaN(tx.Time) ? at : tx.Time));
                };
                _ld06 = encoder;
            }
            else if (spec.Id == "A1")
            {
                // [lidar-uart] an A1 answers RPLIDAR requests on its RX pin and, scanning, sends a node per measurement
                var line = new Industrial.UartLine(circuit.Device<DigitalPin>(refDes + ".RXD"), tx, RplidarA1.Baud, new Industrial.SerialFormat(8, 0, 1));
                uint serial = 2166136261;   // its serial number from whose it is (FNV-1a: the same in every run)
                foreach (char ch in id) serial = (serial ^ ch) * 16777619;
                var a1 = new RplidarA1(serial);
                double idleRate = spec.SampleRate;
                a1.ScanModeChanged += hz => Scanner.SetSampleRate(hz > 0 ? hz : idleRate);
                Scanner.Measured = (angle, range, strength, at, turret) =>
                {
                    if (a1.Measure(angle, range, strength, turret) is { } bytes) line.Send(bytes, Math.Max(at, double.IsNaN(tx.Time) ? at : tx.Time));
                };
                _a1 = a1;
                _line = line;
            }
        }

        public string Id { get; }
        public string RefDes { get; }
        public LidarScanner Scanner { get; }

        /// <summary>Where its beams turn about, from the middle of its foot (m).</summary>
        public Vec3 Centre { get; }

        /// <summary>
        /// The time since the last step: its supply, the requests on its RX pin, and the beams due. Returns what it has new to
        /// tell — a whole turn, or that it stopped — or null.
        /// </summary>
        /// <param name="supply">Across its supply pins (V).</param>
        /// <param name="motor">On its motor pin (V); NaN: it is not in a running circuit.</param>
        /// <param name="foot">The middle of its foot in the world, and how it stands.</param>
        /// <param name="cast">What a beam meets (origin, direction, farthest → distance, reflectance).</param>
        /// <param name="castMany">The same for a step's beams at once, or null.</param>
        /// <param name="stalled">Its head is stuck.</param>
        internal LidarReading? Advance(double time, double dt, double supply, double motor, (Vec3 Position, Quat Orientation) foot,
            Func<Vec3, Vec3, double, (double Distance, double Reflectance)> cast,
            Func<IReadOnlyList<SceneRay>, (double Distance, double Reflectance)[]>? castMany = null, bool stalled = false)
        {
            LidarReading? news = null;
            bool on = supply >= Scanner.Spec.SupplyVoltage * 0.85 && (double.IsNaN(motor) || motor > 1.5) && !stalled;
            if (Scanner.Running != on)
            {
                Scanner.Running = on;
                _onSince = time;   // [lidar-uart] its timestamps count from power-up
                _ld06?.Reset();
                if (!on)
                {
                    _a1?.Reset();
                    news = new LidarReading { Time = time, Powered = false, Model = Scanner.Spec.Name };
                }
            }

            if (_a1 != null && _line != null)
            {
                // [lidar-uart] the requests the host's UART put on the RX pin, up to the circuit's time, and their answers
                double circuit = _line.Rx is { } rx && !double.IsNaN(rx.Time) ? Math.Min(time, rx.Time) : time;
                foreach (var (value, at, _, _) in _line.Receive(circuit))
                {
                    if (on && _a1.Receive(value) is { } answer)
                        _line.Send(answer, Math.Max(at, _line.Tx is { } tx && !double.IsNaN(tx.Time) ? tx.Time : at));
                }
            }

            if (!on) return news;
            var before = Scanner.Latest;
            Scanner.Advance(time, dt, foot.Position + foot.Orientation.Rotate(Centre), foot.Orientation, cast, castMany);
            return Scanner.Latest == null || ReferenceEquals(before, Scanner.Latest)
                ? null
                : new LidarReading { Time = time, Model = Scanner.Spec.Name, Scan = Scanner.Latest, Channels = Scanner.Spec.ChannelElevationsDeg.Length };
        }
    }
}
