using System;
using System.Collections.Generic;
using System.Linq;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [ters-besleme] The diode a chip's substrate makes from its ground to its supply. It carries nothing until the supply is wired the wrong way
    /// round; then it carries whatever the source gives, heats, and takes the chip with it. [yonga-siniri] Too high a supply breaks through the same
    /// junctions the other way.
    /// </summary>
    public sealed class SubstrateDiode : AnalogDevice
    {
        /// <summary>
        /// Its bond wires and its junction (Ω), what is left of it once burnt (Ω), and how hot it gets before it is (°C). No sheet gives any
        /// of them: a sheet only says that a supply may not go under its ground by more than some tenths of a volt.
        /// </summary>
        internal const double Resistance = 1, Remains = 10, BurntC = 250;

        /// <summary>How far under its ground the supply has to be to count as the wrong way round (V).</summary>
        internal const double Reversed = -0.5;

        private readonly BodyDiode _diode = new BodyDiode(Resistance);
        private readonly ThermalState _die = new ThermalState(120, 10e-3);   // a small package on its board; the die and its frame
        private AnalogDevice[] _chip = Array.Empty<AnalogDevice>();
        private double _voltSeconds, _worst, _over;

        public SubstrateDiode(string id, int supply, int ground, string supplyPin, string groundPin) : base(id)
        {
            Supply = supply;
            Ground = ground;
            SupplyPin = supplyPin;
            GroundPin = groundPin;
        }

        public int Supply { get; }
        public int Ground { get; }

        /// <summary>The part's pins it lies between.</summary>
        public string SupplyPin { get; }
        public string GroundPin { get; }

        /// <summary>The input has a protection against it: nothing flows, and nothing is harmed.</summary>
        public bool Guarded { get; set; }

        /// <summary>[yonga-siniri] The highest supply the chip's sheet lets it have (V, the absolute maximum); 0: not known, not judged.</summary>
        public double MaxSupply { get; internal set; }

        /// <summary>[yonga-siniri] The part's supply range is watched by itself: too high a supply is told of there.</summary>
        internal bool Watched { get; set; }

        /// <summary>What burns out with it.</summary>
        public IReadOnlyList<AnalogDevice> Chip => _chip;

        internal void Takes(IEnumerable<AnalogDevice> chip) => _chip = chip.ToArray();

        /// <summary>How long the supply has been the wrong way round (s), and its mean over that time (V).</summary>
        public double ReversedTime { get; private set; }
        public double ReversedVoltage => ReversedTime > 0 ? _voltSeconds / ReversedTime : 0;

        /// <summary>The most it has carried (A).</summary>
        public double WorstCurrent => _worst;

        /// <summary>From the supply to the ground: below zero while the supply is the wrong way round.</summary>
        public double Current { get; private set; }
        public double Voltage { get; private set; }
        public double TemperatureC => _die.TemperatureC;

        /// <summary>What is left of it lies across the supply; a board's microcontroller has remains of its own.</summary>
        private bool Lies => IsFailed && !_chip.Any(d => d is ChipLoad);

        public override bool IsNonlinear => !Guarded;

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes) =>
            Guarded || IsFailed || _diode.Holds(ctx.V(Ground) - ctx.V(Supply));

        public override void BeginStep(StepInfo step) => _diode.BeginStep();

        public override void Reset()
        {
            _diode.Reset();
            _die.Reset(25.0);
            ReversedTime = _voltSeconds = _worst = _over = Current = 0;
        }

        /// <summary>A new part.</summary>
        public override void Repair()
        {
            base.Repair();
            Reset();
        }

        public override void Stamp(StampContext ctx)
        {
            if (Guarded) return;
            if (!IsFailed) _diode.Stamp(ctx, Ground, Supply);
            else if (Lies) ctx.AddConductance(Supply, Ground, 1 / Remains);
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(Supply, Ground);
            Current = Guarded ? 0 : IsFailed ? (Lies ? Voltage / Remains : 0) : -_diode.Current(-Voltage);
            if (ctx.IsDc) return;
            if (Voltage < Reversed)
            {
                ReversedTime += ctx.Dt;
                _voltSeconds += Voltage * ctx.Dt;
                if (!IsFailed) _worst = Math.Max(_worst, -Current);
            }

            if (Guarded || IsFailed) return;
            if (MaxSupply > 0)
            {
                _over = Voltage > ChipLoad.GivesIn * MaxSupply ? _over + ctx.Dt : 0;
                if (ctx.EnableDamage && _over >= ChipLoad.Bears)
                {
                    Fail(FailureMode.Short, EventCodes.ChipOvervoltage, $"{SupplyPin} beslemesinde {Voltage:F1} V (en çok {MaxSupply:G3} V): çipi yandı",
                        Invariant($"{Voltage:F1} V on its {SupplyPin} supply (at most {MaxSupply:G3} V): its chip burnt out"), ctx);
                    foreach (var d in _chip) d.DieWith(this, FailureMode.Open);
                    return;
                }
            }

            _die.Advance(Voltage * Current, ctx.Dt, ctx.AmbientTempC);
            if (!ctx.EnableDamage || _die.TemperatureC < BurntC) return;
            Fail(FailureMode.Short, EventCodes.SupplyReversed, $"beslemesi ters bağlı: {SupplyPin}, {GroundPin} ucundan {-Voltage:F1} V aşağıda. Alt katmanından {_worst:F1} A geçti, çipi yandı",
                Invariant($"its supply is the wrong way round: {SupplyPin} is {-Voltage:F1} V below {GroundPin}. {_worst:F1} A flowed through its substrate and its chip burnt out"), ctx);
            foreach (var d in _chip) d.DieWith(this, d is ChipLoad ? FailureMode.Short : FailureMode.Open);
        }

        protected internal override double HeatNow => double.IsFinite(Voltage) ? Voltage * Current : 0;

        public override void Report(ISignalSink sink)
        {
            if (ReversedTime <= 0) return;   // a part fed the right way has nothing to say here
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "T", TemperatureC);
        }
    }
}
