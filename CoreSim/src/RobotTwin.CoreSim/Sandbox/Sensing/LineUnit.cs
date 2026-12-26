using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [cizgi-arac] A line module on a circuit (TCRT5000, 5 channels, QTR-8A, QTR-8RC): each of its eyes lights the floor and
    /// reads what comes back with its own phototransistor. A world and a vehicle both run this one; each gives it its place,
    /// its floor and what lies on it.
    /// </summary>
    public sealed class LineUnit
    {
        private readonly IReadOnlyList<SensingParts.LineChannel> _channels;
        private readonly List<Phototransistor> _photo;
        private readonly List<OpenCollectorComparator> _comparators;
        private readonly double _rled;
        private readonly bool _isQtr;
        private readonly string[] _outputs;
        private readonly Random _rng;
        private readonly double[] _drift, _gain;

        /// <param name="id">Whose it is: an object's id in a world, the part's designator on a vehicle.</param>
        /// <param name="refDes">Its designator in the circuit.</param>
        /// <param name="p">Its resolved parameters.</param>
        /// <param name="devices">What it is made of in the circuit.</param>
        /// <param name="seed">Of its noise, its drift and its eyes' spread.</param>
        internal LineUnit(string id, string name, string refDes, string partId, IReadOnlyDictionary<string, string> p, IReadOnlyList<AnalogDevice> devices, int seed)
        {
            Id = id;
            Name = name;
            RefDes = refDes;
            Spec = SensingParts.LineSpec(partId);
            _channels = SensingParts.LineChannels(partId);
            _photo = devices.OfType<Phototransistor>().ToList();
            _comparators = devices.OfType<OpenCollectorComparator>().ToList();
            _rled = SiValue.TryParse(p.TryGetValue("rled", out var rl) ? rl : "150", out double r) ? r : 150;
            _isQtr = partId == SensingParts.Qtr8aId || partId == SensingParts.Qtr8rcId;
            _outputs = Enumerable.Range(1, _channels.Count).Select(i => partId == SensingParts.Tcrt5000Id ? "AO" : "OUT" + i.ToString(CultureInfo.InvariantCulture)).ToArray();
            _rng = new Random(seed);
            _drift = new double[_channels.Count];
            // ±5 % part spread; [qtr-tohum] with another tolerance seed it is another part
            var made = p.TryGetValue("seed", out var own) && own.Trim() != SensingParts.OwnSeed(partId) ? new Random(seed ^ Automation.J.StableHash(own.Trim())) : _rng;
            _gain = Enumerable.Range(0, _channels.Count).Select(_ => 1 + (made.NextDouble() - 0.5) * 0.1).ToArray();
        }

        public string Id { get; }
        public string Name { get; }
        public string RefDes { get; }
        public ReflectiveSensorSpec Spec { get; }

        /// <summary>What its eyes saw last; null: they have not looked yet.</summary>
        public LineSensorReading? Last { get; private set; }

        /// <summary>Where the light an eye in the middle sends down starts, on a module standing there.</summary>
        internal Vec3 Middle((Vec3 Position, Quat Orientation) foot) =>
            foot.Position + foot.Orientation.Rotate(_channels.Count > 0 ? _channels[_channels.Count / 2].Centre : Vec3.Zero);

        /// <summary>Its eyes' photocurrents at <paramref name="time"/>, <paramref name="dt"/> after the last look.</summary>
        /// <param name="supply">Its supply (V).</param>
        /// <param name="pin">A pin's voltage; NaN when the circuit does not run.</param>
        /// <param name="foot">Where it stands and how it is turned.</param>
        /// <param name="ground">Hilly ground; null: the floor is level at 0.</param>
        /// <param name="lying">What lies on the floor under it: its distance and its reflectance.</param>
        /// <param name="celsius">Its own temperature.</param>
        /// <param name="lit">Its LEDs are whole.</param>
        /// <param name="clean">How clean its lenses are (0 … 1).</param>
        internal LineSensorReading Look(double time, double dt, double supply, Func<string, double> pin, (Vec3 Position, Quat Orientation) foot, FloorOptics floor,
            Terrain? ground, (double Distance, double Reflectance)? lying, double celsius, bool lit = true, double clean = 1)
        {
            var (pos, q) = foot;
            var axis = q.Rotate(-Vec3.UnitZ);
            double drive;
            if (_isQtr)
            {
                double ledon = pin("LEDON") - pin("GND");
                drive = double.IsNaN(ledon) || ledon > 1.5 ? Math.Max(0, Math.Min(1.2, (supply - 1.4) / 3.6)) : 0;
            }
            else
            {
                drive = Math.Max(0, supply - 1.2) / Math.Max(10, _rled) / Spec.NominalIf;
            }

            if (!lit) drive = 0;
            var readings = new LineChannelReading[_channels.Count];
            double sq = Math.Sqrt(dt);
            for (int i = 0; i < _channels.Count; i++)
            {
                var ch = _channels[i];
                var r = Eye(floor, ground, pos + q.Rotate(ch.Centre), axis, q.Rotate(ch.Baseline), lying);

                // Slow drift (mean-reverting random walk, ≈1 % over tens of seconds) and white noise.
                _drift[i] += -_drift[i] * dt / 30.0 + 0.002 * sq * Gauss(_rng);
                double noise = Spec.Noise * Gauss(_rng);
                double tempFactor = 1 + Spec.TempCoefficient * (celsius - 25);
                double iph = supply < 2.0 ? 0 : Spec.PeakCurrent * drive * r.Signal * clean * _gain[i] * tempFactor * (1 + _drift[i] + noise) + Spec.DarkCurrent;
                if (i < _photo.Count) _photo[i].Photocurrent = Math.Max(0, iph);

                readings[i] = new LineChannelReading
                {
                    Reflectance = r.Reflectance, Signal = r.Signal, Diffuse = r.Diffuse, Specular = r.Specular, Ambient = r.Ambient,
                    Photocurrent = Math.Max(0, iph), Voltage = pin(_outputs[i]) - pin("GND"),
                    DigitalLow = i < _comparators.Count ? _comparators[i].OutputLow : null,
                    Distance = r.Distance, Spot = r.Spot, SpotRadius = r.SpotRadius, Tape = r.Tape
                };
            }

            return Last = new LineSensorReading { ObjectId = Id, Name = Name, Time = time, Powered = supply >= 2.0, Model = Spec.Name, Channels = readings };
        }

        /// <summary>What one eye sees: on hilly ground the floor is the plane the ground is under it.</summary>
        private ReflectiveReading Eye(FloorOptics floor, Terrain? ground, Vec3 centre, Vec3 axis, Vec3 baseline, (double, double)? lying)
        {
            if (ground == null) return ReflectiveOptics.Evaluate(Spec, floor, centre, axis, baseline, lying);
            var n = ground.Normal(centre.X, centre.Y);
            var foot = new Vec3(centre.X, centre.Y, ground.Height(centre.X, centre.Y));
            var side = n.Cross(Vec3.UnitZ);
            var level = side.Length < 1e-12 ? Quat.Identity : Quat.FromAxisAngle(side.Normalized(), Math.Atan2(side.Length, n.Z));
            var over = new Vec3(foot.X, foot.Y, 0);
            var r = ReflectiveOptics.Evaluate(Spec, floor, over + level.Rotate(centre - foot), level.Rotate(axis), level.Rotate(baseline), lying);
            r.Spot = foot + level.InverseRotate(r.Spot - over);
            return r;
        }

        private static double Gauss(Random r)
        {
            double u1 = 1.0 - r.NextDouble(), u2 = r.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }
    }
}
