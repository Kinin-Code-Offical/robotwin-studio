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
            public double LastGiven, LastLoss, LastCopper, LastFriction, LastGear;   // J between the last two closes
            private double _power;
            private readonly bool _loses;   // neither a cell, a motor nor a source: all it takes, it turns into heat

            public Entry(AnalogDevice device)
            {
                Device = device;
                _loses = !(device is Battery || device is DcMotor || device is VoltageSource || device is CurrentSource || device is BenchSupply);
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

            public void Took(double dt)
            {
                if (_loses)
                {
                    Loss += Heat() * dt;
                    return;
                }

                switch (Device)
                {
                    case Battery b:
                        Given += b.OpenCircuitVoltage * b.Current * dt;
                        // what its terminals did not get: its resistance's and its polarisation's, as the step was solved with
                        Loss += Math.Max(0, (b.OpenCircuitVoltage - b.Voltage) * b.Current) * dt;
                        break;
                    case DcMotor m:
                        Copper += m.CopperLoss * dt;
                        Friction += (m.FrictionLoss + m.IronLoss) * dt;   // [sargi-kayip] both are the housing's heat
                        Gear += m.GearLoss * dt;
                        break;
                    case VoltageSource v:
                        Given += v.Voltage * v.Current * dt;
                        break;
                    case CurrentSource i:
                        Given += i.Voltage * i.Current * dt;
                        break;
                    case BenchSupply bench:
                        Given += bench.Power * dt;
                        break;
                }
            }

            public void Close()
            {
                (LastGiven, LastLoss, LastCopper, LastFriction, LastGear) = (Given, Loss, Copper, Friction, Gear);
                Given = Loss = Copper = Friction = Gear = 0;
            }
        }

        private readonly ConcurrentDictionary<AnalogDevice, Entry> _entries = new ConcurrentDictionary<AnalogDevice, Entry>();

        private readonly List<Entry> _all = new List<Entry>();   // the same, to go through at every close

        /// <summary>By the solver's own list of a part's devices (parts may be solved side by side: each touches its own entries).</summary>
        private readonly ConcurrentDictionary<AnalogDevice[], Entry[]> _parts = new ConcurrentDictionary<AnalogDevice[], Entry[]>();

        private AnalogSimulator? _sim;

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
            if (_sim != null) _sim.StepTaken -= Took;
            _sim = sim;
            _entries.Clear();
            _all.Clear();
            _parts.Clear();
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

        private void Took(AnalogDevice[] devices, double dt)
        {
            if (_parts.Count > 256) _parts.Clear();   // the solver's parts changed over and over
            var list = _parts.GetOrAdd(devices, ds => ds.Where(d => d.ReportsHeat).Select(d => EntryOf(d)).ToArray());
            foreach (var e in list) e.Took(dt);
        }

        /// <summary>The energy (J) a source gave the circuit between the last two closes.</summary>
        public double GivenBy(AnalogDevice d) => _entries.TryGetValue(d, out var e) ? e.LastGiven : 0;

        /// <summary>The energy (J) a device turned into heat between the last two closes (a cell's resistance and polarisation).</summary>
        public double LostIn(AnalogDevice d) => _entries.TryGetValue(d, out var e) ? e.LastLoss : 0;

        /// <summary>[devre-isi] The heat a device makes now (W), while nothing is counted yet.</summary>
        public static double HeatNow(AnalogDevice d) => d.ReportsHeat ? new Entry(d).Heat() : 0;

        /// <summary>A motor's copper, friction and gear losses (J) between the last two closes.</summary>
        public (double Copper, double Friction, double Gear) MotorLoss(AnalogDevice d) =>
            _entries.TryGetValue(d, out var e) ? (e.LastCopper, e.LastFriction, e.LastGear) : default;
    }
}
