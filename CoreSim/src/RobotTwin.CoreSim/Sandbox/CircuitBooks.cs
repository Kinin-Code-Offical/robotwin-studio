using System;
using System.Collections.Concurrent;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [devre-defteri] What each device gave or lost, over every step the circuit took rather than at the physics step's end:
    /// the solver cuts a physics step where a fuse melts or a driver switches, and the power of the last piece is not the
    /// step's. A fuse that opened inside a step left its current at zero there, and what the cell had given until then was in
    /// no book (with a near short and a 20 ms step, half of all that flowed); a load on PWM faster than the step heated at
    /// whichever of its two powers the step happened to end on.
    /// </summary>
    internal sealed class CircuitBooks
    {
        private sealed class Entry : ISignalSink
        {
            public readonly AnalogDevice Device;
            public double Given, Loss, Copper, Friction, Gear;   // J since the last close
            public double AllGiven, AllHeat, AllTaken;   // [devre-enerjisi] J since the run began, up to the last close; what it took in, since then to now
            public double LastGiven, LastLoss, LastCopper, LastFriction, LastGear;   // J between the last two closes
            public double Charge, LastCharge;   // [peltier-darbe] A·s a Peltier module, a winding or a wire carried, likewise
            public double Squared, LastSquared, Time, LastTime, LastFrom, LastTo;   // [darbe-cekme] A²·s, s, and the currents at the last two closes (A)
            private readonly bool _carries;
            public double Taken, LastTaken;   // [is-isi] J it took in at its pins, likewise
            private double _wasCurrent;
            private double _power;
            private readonly bool _takes;   // [devre-enerjisi] gives part of what it takes on as something else than heat
            private readonly bool _loses;   // neither a cell, a motor nor a source: all it takes, it turns into heat

            public Entry(AnalogDevice device)
            {
                Device = device;
                _takes = !double.IsNaN(device.TakenNow);
                _carries = device is Peltier || device is Coil || device is HeatedWire;
                _loses = device.ReportsHeat && !(device is Battery || device is DcMotor || device is VoltageSource || device is CurrentSource || device is BenchSupply);
            }

            public void Write(string device, string key, double value)
            {
                if ((key == "P" || key == "PLOSS") && double.IsFinite(value)) _power += Math.Abs(value);
            }

            /// <summary>The heat it makes now (W).</summary>
            public double Heat()
            {
                double heat = Device.HeatNow;
                if (double.IsNaN(heat))   // only its report says it
                {
                    _power = 0;
                    Device.Report(this);
                    heat = _power;
                }

                return double.IsFinite(heat) ? Math.Abs(heat) : 0;
            }

            /// <summary>[devre-enerjisi] The heat it has made since the last close (J).</summary>
            private double Heated => Loss + Copper + Friction + Gear;

            /// <summary>[devre-enerjisi] What it gave the circuit, turned into heat and took in at its pins since the run began (J; what it took NaN where all of that is heat or held).</summary>
            public (double Given, double Heat, double Taken) All => (AllGiven + Given, AllHeat + Heated, _takes ? AllTaken + Taken : double.NaN);

            private (double Given, double Loss, double Copper, double Friction, double Gear, double Taken) _was;   // W at the last step's end
            private bool _begun;

            private (double Given, double Loss, double Copper, double Friction, double Gear, double Taken) Now()
            {
                double taken = _takes ? Device.TakenNow : 0;
                switch (Device)
                {
                    case DcMotor m:
                        return (m.Bench != null ? taken : 0, 0, m.CopperLoss, m.FrictionLoss + m.IronLoss, m.GearLoss, taken);   // [sargi-kayip] friction and iron are the housing's heat
                    case VoltageSource v:
                        return (v.Voltage * v.Current, 0, 0, 0, 0, taken);
                    case CurrentSource i:
                        return (i.Voltage * i.Current, 0, 0, 0, 0, taken);
                    case BenchSupply bench:
                        return (bench.Power, 0, 0, 0, 0, taken);
                    default:
                        return (0, _loses ? Heat() : 0, 0, 0, 0, taken);
                }
            }

            /// <summary>
            /// [darbe-isi] A step's energy is the mean of its two ends' powers over it: by its end alone a resistor filling a capacitor
            /// from a square wave made a tenth less heat than the wave gave. After a break its start is not the last step's end.
            /// [sonen-enerji] A backward Euler step moves its charge at the current it ends with: a supply behind a large
            /// capacitor gave a fifth more than the mean of the two ends said. What such a step damps away is told by
            /// AnalogSimulator.HeatAdded.
            /// </summary>
            public void Took(double dt, bool afterBreak, bool trapezoidal)
            {
                double half = 0.5 * dt;
                afterBreak |= !trapezoidal;
                if (_carries)
                {
                    double i = Device is Peltier tec ? tec.Current : ((Resistor)Device).Current, from = afterBreak || !_begun ? i : _wasCurrent;
                    Charge += (from + i) * half;
                    Squared += (from * from + i * i) * half;
                    Time += dt;
                    _wasCurrent = i;
                }

                if (_loses && !_takes)   // most of a circuit's parts
                {
                    double heat = Heat();
                    Loss += (heat + (afterBreak || !_begun ? heat : _was.Loss)) * half;
                    (_was.Loss, _begun) = (heat, true);
                    return;
                }

                if (Device is Battery cell)   // [pil-sarji] it counts its own steps, as its charge goes
                {
                    Given += cell.ChemicalStep;
                    Loss += cell.LostStep;
                    return;
                }

                var now = Now();
                var was = afterBreak || !_begun ? now : _was;
                (_was, _begun) = (now, true);
                Given += (was.Given + now.Given) * half;
                Loss += (was.Loss + now.Loss) * half;
                Copper += (was.Copper + now.Copper) * half;
                Friction += (was.Friction + now.Friction) * half;
                Gear += (was.Gear + now.Gear) * half;
                Taken += (was.Taken + now.Taken) * half;
            }

            /// <summary>[devre-enerjisi] Counts from now on; what it gave and lost since the last close stays the physics step's.</summary>
            public void Restart() => (AllGiven, AllHeat, AllTaken) = (-Given, -Heated, -Taken);

            public void Close()
            {
                AllGiven += Given;
                AllHeat += Heated;
                AllTaken += Taken;
                (LastGiven, LastLoss, LastCopper, LastFriction, LastGear) = (Given, Loss, Copper, Friction, Gear);
                Given = Loss = Copper = Friction = Gear = 0;
                (LastCharge, Charge) = (Charge, 0);
                (LastSquared, Squared, LastTime, Time, LastFrom, LastTo) = (Squared, 0, Time, 0, LastTo, _wasCurrent);
                (LastTaken, Taken) = (Taken, 0);
            }
        }

        private readonly ConcurrentDictionary<AnalogDevice, Entry> _entries = new ConcurrentDictionary<AnalogDevice, Entry>();

        private readonly List<Entry> _all = new List<Entry>();   // the same, to go through at every close

        /// <summary>By the solver's own list of a part's devices (parts may be solved side by side: each touches its own entries).</summary>
        private readonly ConcurrentDictionary<AnalogDevice[], Entry[]> _parts = new ConcurrentDictionary<AnalogDevice[], Entry[]>();

        private AnalogSimulator? _sim;

        private (double Held, double GivenOn)[] _started = Array.Empty<(double, double)>();   // [devre-enerjisi] what each of the circuit's devices held and had given on as the count began (J)

        /// <summary>[devre-enerjisi] When the count of <see cref="All"/> began (s).</summary>
        public double Since { get; private set; }

        /// <summary>[devre-enerjisi] A device was set to hold this much more (J) by no step of the circuit: a world's motor begins with its shaft at rest.</summary>
        public void Restate(AnalogDevice device, double joules)
        {
            var devices = _sim?.Circuit.Devices;
            for (int i = 0; devices != null && i < devices.Count && i < _started.Length; i++)
                if (ReferenceEquals(devices[i], device)) _started[i].Held += joules;
        }

        /// <summary>[devre-enerjisi] The count of <see cref="All"/> begins anew.</summary>
        public void Restart()
        {
            if (_sim == null) return;
            Since = _sim.Time;
            _started = _sim.Circuit.Devices.Select(d => (d.Stored, d.GivenOn)).ToArray();
            foreach (var e in _all) e.Restart();
        }

        /// <summary>
        /// At the start of a physics step: takes what the circuit's steps gave since the last one. False when it was not
        /// following this simulator yet (the first step): the caller reads the devices as they are.
        /// </summary>
        public bool Close(AnalogSimulator sim)
        {
            if (!ReferenceEquals(_sim, sim))
            {
                Follow(sim);
                return false;
            }

            foreach (var e in _all) e.Close();
            return true;
        }

        public void Follow(AnalogSimulator sim)
        {
            if (ReferenceEquals(_sim, sim)) return;
            if (_sim != null) (_sim.StepTaken, _sim.HeatAdded) = (_sim.StepTaken - Took, _sim.HeatAdded - Heated);
            _sim = sim;
            Since = sim.Time;
            _started = sim.Circuit.Devices.Select(d => (d.Stored, d.GivenOn)).ToArray();
            _entries.Clear();
            _all.Clear();
            _parts.Clear();
            sim.HeatAdded += Heated;
            sim.StepTaken += Took;   // [ariza-api] the run's loads are followed beside it
        }

        private Entry EntryOf(AnalogDevice d)
        {
            if (_entries.TryGetValue(d, out var e)) return e;
            e = new Entry(d);
            if (!_entries.TryAdd(d, e)) return _entries[d];
            lock (_all) _all.Add(e);
            return e;
        }

        /// <summary>[sonen-enerji] Heat no power at a step's end tells: its device's, and its teller's.</summary>
        private void Heated(AnalogDevice device, double joules)
        {
            EntryOf(device).Loss += joules;
            if (device.ToldBy != null) EntryOf(device.ToldBy).Loss += joules;
        }

        private void Took(AnalogDevice[] devices, double dt, bool afterBreak, bool trapezoidal)
        {
            if (!_parts.TryGetValue(devices, out var list))
            {
                if (_parts.Count > 256) _parts.Clear();   // the solver's parts changed over and over
                _parts[devices] = list = devices.Where(d => d.ReportsHeat || !double.IsNaN(d.TakenNow)).Select(d => EntryOf(d)).ToArray();
            }

            foreach (var e in list) e.Took(dt, afterBreak, trapezoidal);
        }

        /// <summary>[devre-enerjisi] Every device of the circuit it follows: what it gave, turned into heat, gave on as work, and holds more than as the count began (J).</summary>
        public IEnumerable<(AnalogDevice Device, double Given, double Heat, double Work, double Held)> All()
        {
            var devices = _sim?.Circuit.Devices;
            for (int i = 0; devices != null && i < devices.Count; i++)
            {
                var d = devices[i];
                var from = i < _started.Length ? _started[i] : default;
                double held = d.Stored - from.Held;
                var (given, heat, taken) = _entries.TryGetValue(d, out var e) ? e.All : (0, 0, double.NaN);
                double on = d.GivenOn - from.GivenOn, work = double.IsNaN(taken) ? 0 : double.IsNaN(on) ? taken - heat - held : on;
                yield return (d, given, double.IsNaN(taken) ? heat : taken - work - held, work, held);
            }
        }

        /// <summary>The energy (J) a source gave the circuit between the last two closes.</summary>
        public double GivenBy(AnalogDevice d) => _entries.TryGetValue(d, out var e) ? e.LastGiven : 0;

        /// <summary>The energy (J) a device turned into heat between the last two closes (a cell's resistance and polarisation).</summary>
        public double LostIn(AnalogDevice d) => _entries.TryGetValue(d, out var e) ? e.LastLoss : 0;

        /// <summary>[is-isi] The energy (J) a device took in at its pins between the last two closes; 0 for one that does not tell it.</summary>
        public double TakenIn(AnalogDevice d) => _entries.TryGetValue(d, out var e) ? e.LastTaken : 0;

        /// <summary>[peltier-darbe] The charge (A·s) that went through a Peltier module between the last two closes.</summary>
        public double ChargeThrough(Peltier d) => _entries.TryGetValue(d, out var e) ? e.LastCharge : 0;

        /// <summary>
        /// [darbe-cekme] What a winding or a wire carried between the last two closes (A): its mean, by which its field goes, and its root mean square with
        /// the mean's sign, by which iron or its own loop is pulled. Where it went evenly from one close to the other that is the current it has now. On a
        /// 1 kHz supply the end of every 1 ms step fell on one place of the pulse: an electromagnet pulled with nothing, or with 2.4 times what it should.
        /// </summary>
        public (double Mean, double Effective) Carried(AnalogDevice d, double now)
        {
            if (!_entries.TryGetValue(d, out var e) || !(e.LastTime > 0)) return (now, now);
            double a = e.LastFrom, b = e.LastTo, most = Math.Max(Math.Abs(a), Math.Abs(b));
            double mean = e.LastCharge / e.LastTime, square = e.LastSquared / e.LastTime;
            if (Math.Abs(mean - 0.5 * (a + b)) <= 0.02 * most && Math.Abs(square - (a * a + a * b + b * b) / 3) <= 0.02 * most * most) return (now, now);
            return (mean, mean < 0 ? -Math.Sqrt(square) : Math.Sqrt(square));
        }

        /// <summary>[devre-isi] The heat a device makes now (W), while nothing is counted yet.</summary>
        public static double HeatNow(AnalogDevice d) => d.ReportsHeat ? new Entry(d).Heat() : 0;

        /// <summary>A motor's copper, friction and gear losses (J) between the last two closes.</summary>
        public (double Copper, double Friction, double Gear) MotorLoss(AnalogDevice d) =>
            _entries.TryGetValue(d, out var e) ? (e.LastCopper, e.LastFriction, e.LastGear) : default;
    }
}
