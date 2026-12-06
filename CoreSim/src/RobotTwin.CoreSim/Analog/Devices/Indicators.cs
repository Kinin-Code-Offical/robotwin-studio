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

        /// <summary>Loudness relative to the rated drive (0..1); a reversed buzzer stays silent.</summary>
        public double Loudness => Current <= RatedCurrent * 0.3 ? 0.0 : Math.Min(1.0, Current / RatedCurrent);

        public override void Report(ISignalSink sink)
        {
            base.Report(sink);
            sink.Write(Id, "SOUND", Loudness);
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

    /// <summary>Ideal ammeter: a 0 V source that reports the current flowing in at + and out at -.</summary>
    public sealed class Ammeter : VoltageSource
    {
        public Ammeter(string id, int plus, int minus) : base(id, plus, minus, new DcWaveform(0.0))
        {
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

        public override void Stamp(StampContext ctx)
        {
            ctx.AddConductance(Supply, Ground, SupplyCurrent / 5.0);
            int k = BranchBase;
            double level = ToneAmplitude != 0 && ToneFrequency > 0 ? _level + ToneAmplitude * Math.Sin(2 * Math.PI * ToneFrequency * ctx.Time) : _level;
            if (Wave != null) level += Wave(ctx.Time);

            // The output only works while the module is powered.
            ctx.AddBranchCurrent(Supply, Output, k);
            ctx.AddRowNode(k, Output, 1.0);
            ctx.AddRowNode(k, Ground, -1.0);
            ctx.AddMatrix(k, k, -OutputResistance);
            if (Ratiometric)
            {
                ctx.AddRowNode(k, Supply, -level);
                ctx.AddRowNode(k, Ground, level);
            }
            else
            {
                double vs = ctx.V(Supply, Ground);
                double gate = vs > 2.5 ? 1.0 : Math.Max(0.0, vs / 2.5);
                ctx.AddRhs(k, level * gate);
            }
        }

        public override void Report(ISignalSink sink) => sink.Write(Id, "LEVEL", _level);
    }
}
