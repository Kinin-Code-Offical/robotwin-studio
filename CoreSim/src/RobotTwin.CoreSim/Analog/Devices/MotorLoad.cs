using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [cf-akiskan-guc] A machine's electric motor as its supply sees it: a load between L and N drawing the power its
    /// machine asks for at the rated voltage (G = P / V²), several times that for a moment as it starts (locked-rotor
    /// current), nothing while it stands. The machine (a compressor, a hydraulic unit) sets <see cref="Watts"/> from its
    /// shaft each step and reads back <see cref="SupplyRms"/>: a supply too weak to start it holds it still. Resistive, so
    /// its draw follows an AC supply's wave as a motor's in-phase current does.
    /// </summary>
    public sealed class MotorLoad : AnalogDevice
    {
        private double _watts, _conductance;
        private double _sum, _span, _rms;

        public MotorLoad(string id, int line, int neutral, double ratedVolts) : base(id)
        {
            Line = line;
            Neutral = neutral;
            RatedVolts = Math.Max(1, ratedVolts);
        }

        public int Line { get; }
        public int Neutral { get; }

        /// <summary>The motor's nameplate voltage (V RMS for AC, V for DC).</summary>
        public double RatedVolts { get; }

        /// <summary>The electric power the motor draws at its rated voltage now (W): its shaft power over its efficiency, or the start's surge.</summary>
        public double Watts
        {
            get => _watts;
            set
            {
                double w = double.IsFinite(value) ? Math.Max(0, value) : 0;
                double g = w / (RatedVolts * RatedVolts);
                if (Math.Abs(g - _conductance) <= 1e-6 * Math.Max(g, _conductance)) return;
                _watts = w;
                _conductance = g;
                PendingDiscontinuity = true;
            }
        }

        public double Voltage { get; private set; }
        public double Current { get; private set; }
        public double Power { get; private set; }

        /// <summary>The supply's RMS voltage at the motor over its last whole 40 ms window (two periods of 50 Hz) (V); 0 before the first.</summary>
        public double SupplyRms => _rms;

        public override void Reset()
        {
            Voltage = Current = Power = 0;
            _sum = _span = _rms = 0;
        }

        // a tiny standing conductance keeps the terminals defined while the motor is off
        public override void Stamp(StampContext ctx) => ctx.AddConductance(Line, Neutral, _conductance + 1e-9);

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(Line, Neutral);
            Current = Voltage * _conductance;
            Power = Voltage * Current;
            // RMS as ∫V²dt over whole 40 ms windows (two periods of 50 Hz, near enough for 60): a running average of V²
            // swings with the wave's phase; a DC supply reads its own voltage
            if (ctx.IsDc)
            {
                _rms = Math.Abs(Voltage);
                return;
            }

            _sum += Voltage * Voltage * ctx.Dt;
            _span += ctx.Dt;
            if (_span >= 0.04)
            {
                _rms = Math.Sqrt(_sum / _span);
                _sum = _span = 0;
            }
        }

        protected internal override bool ReportsHeat => false;

        internal override double TakenNow => Power;   // [devre-enerjisi]

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "PIN", Power);   // drawn, not lost: most of it leaves as compressed air or oil pressure, not heat
            sink.Write(Id, "VRMS", SupplyRms);
        }
    }
}
