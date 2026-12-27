using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>Active buzzer: a resistive load that sounds once enough current flows.</summary>
    public sealed class Buzzer : Resistor
    {
        public Buzzer(string id, int plus, int minus, double ratedVoltage = 5.0, double ratedCurrent = 0.03)
            : base(id, plus, minus, ratedVoltage / ratedCurrent)
        {
            RatedCurrent = ratedCurrent;
        }

        public double RatedCurrent { get; }

        /// <summary>Loudness at this moment relative to the rated drive (0..1); a reversed buzzer stays silent.</summary>
        public double LoudNow => Current <= RatedCurrent * 0.3 ? 0.0 : Math.Min(1.0, Current / RatedCurrent);

        /// <summary>[darbe-ses] Loudness as it is heard: its pressure over the last milliseconds. On a pulse of 1 kHz it was silent or at its loudest, by the pulse's phase.</summary>
        public double Loudness => _heard < 1e-6 ? 0 : _heard;

        private double _heard;

        public override void Reset()
        {
            base.Reset();
            _heard = 0;
        }

        public override void Accept(AcceptContext ctx)
        {
            base.Accept(ctx);
            _heard = ctx.IsDc ? LoudNow : HeardNoise.Over(_heard, LoudNow, ctx.Dt);
        }

        public override void Report(ISignalSink sink)
        {
            base.Report(sink);
            sink.Write(Id, "SOUND", LoudNow);
        }
    }

    /// <summary>
    /// [tel-isinma] Incandescent lamp: its filament is a tungsten wire (Analog/Devices/HeatedWire.cs) in the bulb's vacuum,
    /// sized so that at its rated voltage it takes its rated power at <see cref="RatedFilamentC"/>: its radiation
    /// εσ·π·d·L·(T⁴ − T∞⁴) is the power less what its leads and supports conduct away (<see cref="LeadShare"/>), and
    /// ρ(T)·L/(π·d²/4) the resistance V²/P. Cold it has about a fourteenth of that
    /// resistance (the real inrush), it warms in some tens of milliseconds, glows by its temperature and melts through
    /// where its radiation can no longer carry the power (near twice its voltage): the filament breaks, with an arc across
    /// the break if the circuit can keep one.
    /// </summary>
    public sealed class Lamp : HeatedWire
    {
        /// <summary>The filament's temperature at the rated voltage (°C): a small vacuum lamp's.</summary>
        public const double RatedFilamentC = 2500;

        /// <summary>The share of its rated power its leads and supports conduct away (the rest it radiates).</summary>
        public const double LeadShare = 0.05;

        private static readonly double RatedExitance = Incandescence.VisibleExitance(RatedFilamentC);

        public Lamp(string id, int a, int b, double ratedVoltage, double ratedPower)
            : base(id, a, b, WireMaterial.Tungsten, Filament(ratedVoltage, ratedPower).Diameter, Filament(ratedVoltage, ratedPower).Length)
        {
            RatedVoltage = ratedVoltage;
            RatedPower = ratedPower;
            InVacuum = true;
            EndConductance = LeadShare * Math.Max(1e-4, ratedPower) / (RatedFilamentC - 25);
        }

        public double RatedVoltage { get; }
        public double RatedPower { get; }

        /// <summary>Its visible light relative to the rated voltage's (0 … about 3): the filament's black-body glow.</summary>
        public double Brightness => IsFailed ? 0 : Incandescence.VisibleExitance(TemperatureC) / RatedExitance;

        /// <summary>The filament's diameter and length for a rated voltage and power (m).</summary>
        public static (double Diameter, double Length) Filament(double ratedVoltage, double ratedPower)
        {
            double v = Math.Max(1e-3, ratedVoltage), p = Math.Max(1e-4, ratedPower);
            var w = WireMaterial.Tungsten;
            double t = RatedFilamentC + 273.15, ta = 298.15;
            double dl = (1 - LeadShare) * p / (w.Emissivity * Sigma * Math.PI * (t * t * t * t - ta * ta * ta * ta));   // d·L, from its radiation
            double ld2 = v * v / p * Math.PI / (4 * w.ResistivityAt(RatedFilamentC));                 // L/d², from its resistance
            double length = Math.Pow(dl * dl * ld2, 1.0 / 3);
            return (dl / length, length);
        }

        protected override (string Code, string Turkish, string English) PartedEvent(double amps) =>
            (EventCodes.LampFilamentBroken, $"flaman {Math.Abs(Voltage):F1} V'ta koptu", Invariant($"filament broke at {Math.Abs(Voltage):F1} V"));

        public override void Report(ISignalSink sink)
        {
            base.Report(sink);
            sink.Write(Id, "L", Brightness);
        }
    }

    /// <summary>
    /// Ammeter: a 0 V source that reports the current flowing in at + and out at -. The millionth of an ohm in it shows in no
    /// reading; it says what flows through two of them side by side, and through one whose leads touch: with none the equations
    /// had no answer and the whole circuit stopped.
    /// </summary>
    public sealed class Ammeter : VoltageSource
    {
        public Ammeter(string id, int plus, int minus) : base(id, plus, minus, new DcWaveform(0.0))
        {
            SeriesResistance = 1e-6;
        }

        public double Reading => -Current;

        public override void Report(ISignalSink sink) => sink.Write(Id, "I", Reading);
    }

    /// <summary>
    /// Sensor module output driven by the simulation host: either a fraction of
    /// the module supply (ratiometric sensors, digital outputs) or an absolute
    /// voltage (LM35-style temperature sensors), behind an output resistance.
    /// </summary>
    public sealed class ControlledSource : AnalogDevice
    {
        private double _level;

        public ControlledSource(string id, int output, int supply, int ground, bool ratiometric = true) : base(id)
        {
            Output = output;
            Supply = supply;
            Ground = ground;
            Ratiometric = ratiometric;
        }

        public int Output { get; }
        public int Supply { get; }
        public int Ground { get; }
        public bool Ratiometric { get; }
        public double OutputResistance { get; set; } = 100.0;
        public double SupplyCurrent { get; set; } = 5e-3;

        /// <summary>[pnp-cikis] The most it gives or takes (A). 0: as much as its resistance lets through.</summary>
        public double CurrentLimit { get; set; }

        /// <summary>What it gives (A).</summary>
        public double Current { get; private set; }

        /// <summary>Ratiometric: 0..1 of the supply. Absolute: volts.</summary>
        public double Level
        {
            get => _level;
            set
            {
                if (_level == value) return;
                _level = value;
                PendingDiscontinuity = true;
            }
        }

        /// <summary>
        /// [ambient] A tone riding on the level (amplitude in the level's units, frequency in Hz): a microphone module's audio,
        /// evaluated at every solved time point, so the firmware's ADC samples the wave itself.
        /// </summary>
        public double ToneAmplitude { get; set; }

        public double ToneFrequency { get; set; }

        /// <summary>
        /// [ses] A wave riding on the level (the level's units, a function of the simulation time): a microphone module's sound
        /// as the world makes it, every tone and ring together, evaluated at every solved time point.
        /// </summary>
        public Func<double, double>? Wave { get; set; }

        public override int BranchCount => 1;

        private const double WholeVolts = 0.5;
        private SupplyShare _fed;
        private (double Share, double Volts) _aimed;
        private double _solvedLevel, _lost;
        private int _limits, _turns;    // [pnp-cikis] which way it stands at its limit
        private bool _sinks;    // [devre-isi] its output takes current in, which goes to ground (it went up into the supply)

        public override void Reset()
        {
            _fed = default;
            _lost = Current = 0.0;
            _limits = 0;
        }

        /// <summary>[pnp-cikis] Which way it stands at its limit with this current and this far under what it aims at: free again once less would do.</summary>
        private int Limits(double amperes, double under)
        {
            if (CurrentLimit <= 0.0) return 0;
            if (_limits != 0) return _limits * under >= OutputResistance * CurrentLimit ? _limits : 0;
            return amperes > CurrentLimit ? 1 : amperes < -CurrentLimit ? -1 : 0;
        }

        private double Under(double supply, double output) => _aimed.Share * supply + _aimed.Volts - output;

        public override bool IsNonlinear => true;

        /// <summary>[zayif-besleme] A straight line while its supply is whole, its current keeps its way and its level is under the supply.</summary>
        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes)
        {
            double supply = ctx.V(Supply, Ground), i = ctx.Unknown(BranchBase);
            return _fed.Share >= 1.0 && supply >= WholeVolts && (Math.Abs(i) <= amperes || i < 0.0 == _sinks) && Aims(_solvedLevel, supply) == _aimed &&
                   Limits(i, Under(supply, ctx.V(Output, Ground))) == _limits;
        }

        public override void BeginStep(StepInfo step)
        {
            _fed.BeginStep();
            _turns = 0;
        }

        public override void Accept(AcceptContext ctx)
        {
            double i = Current = ctx.Unknown(BranchBase), supply = ctx.V(Supply, Ground);
            _lost = supply * supply * SupplyCurrent / 5.0 + ctx.V(i < 0.0 ? Ground : Supply, Output) * i;
            _fed.Look(supply, 0.0, WholeVolts);
        }

        protected internal override double HeatNow => _lost;

        /// <summary>
        /// [devre-isi] Its output as a share of the supply plus a fixed voltage. No output stands outside its supply: a level
        /// above it is the supply's own voltage, and an unpowered module gives none.
        /// </summary>
        private (double Share, double Volts) Aims(double level, double supply)
        {
            if (Ratiometric) return (Math.Max(0.0, Math.Min(1.0, level)), 0.0);
            if (!(supply > 0.0) || !(level > 0.0)) return (0.0, 0.0);
            // (under 2.5 V it comes up with its supply)
            if (supply <= 2.5) return (Math.Min(1.0, level / 2.5), 0.0);
            return level > supply ? (1.0, 0.0) : (0.0, level);
        }

        public override void Stamp(StampContext ctx)
        {
            ctx.AddConductance(Supply, Ground, SupplyCurrent / 5.0);
            int k = BranchBase;
            double level = ToneAmplitude != 0 && ToneFrequency > 0 ? _level + ToneAmplitude * Math.Sin(2 * Math.PI * ToneFrequency * ctx.Time) : _level;
            if (Wave != null) level += Wave(ctx.Time);

            double supply = ctx.V(Supply, Ground);
            _solvedLevel = level;
            _sinks = ctx.Unknown(k) < 0.0;
            _fed.Look(supply, 0.0, WholeVolts, ctx);
            ctx.AddBranchCurrent(_sinks ? Ground : Supply, Output, k);
            // [devre-isi] V = level − R·i, i going out: with the other sign its output rose with what it gave
            // [zayif-besleme] and R·i = (level − V) times what its dying supply still lets it pass
            var (share, volts) = _aimed = Aims(level, supply);
            double fed = _fed.Share;
            int limits = Limits(ctx.Unknown(k), Under(supply, ctx.V(Output, Ground)));
            if (limits != _limits && (limits == 0 || ctx.IsDc || _turns < 8))
            {
                _limits = limits;
                _turns++;
                ctx.LimitingApplied = true;
            }

            if (_limits != 0)
            {
                ctx.AddMatrix(k, k, 1.0);
                ctx.AddRhs(k, _limits * CurrentLimit * fed);
                return;
            }

            ctx.AddRowNode(k, Output, fed);
            ctx.AddRowNode(k, Ground, fed * (share - 1.0));
            ctx.AddRowNode(k, Supply, -fed * share);
            ctx.AddMatrix(k, k, fed < 1.0 ? Math.Max(OutputResistance, 1e-3) : OutputResistance);
            ctx.AddRhs(k, fed * volts);
            if (_fed.Slope == 0.0) return;
            double bend = _fed.Slope * (ctx.V(Output, Ground) - share * supply - volts);
            ctx.AddRowNode(k, Supply, bend);
            ctx.AddRowNode(k, Ground, -bend);
            ctx.AddRhs(k, bend * _fed.At);
        }

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "LEVEL", _level);
            if (CurrentLimit > 0.0) sink.Write(Id, "I", Current);
        }
    }
}
