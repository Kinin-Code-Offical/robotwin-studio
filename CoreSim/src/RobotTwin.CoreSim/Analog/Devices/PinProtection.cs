using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [pin-koruma] What a chip's pin does with a voltage outside its supply, and how much of it the data sheet allows. Under the ground every
    /// pin conducts through a diode. Above the supply it is one of two kinds: a diode to the supply (the current flows into the rail, and feeds
    /// a board that is switched off), or none (a five-volt or fault tolerant pad), which lets nothing through until it gives way.
    /// </summary>
    public sealed class PinProtection
    {
        private PinProtection(bool toSupply, double maxAbove, double maxInput, double rating, double givesWayAt)
        {
            ToSupply = toSupply;
            MaxAbove = maxAbove;
            MaxInput = maxInput;
            Rating = rating;
            GivesWayAt = givesWayAt;
        }

        /// <summary>A diode leads from the pin to its supply.</summary>
        public bool ToSupply { get; }

        /// <summary>How far above its supply the pin may be held (V); not used where <see cref="MaxInput"/> is told.</summary>
        public double MaxAbove { get; }

        /// <summary>The highest voltage it may be held at whatever its supply (V); 0: told by <see cref="MaxAbove"/>.</summary>
        public double MaxInput { get; }

        /// <summary>The current its diodes may carry (A).</summary>
        public double Rating { get; }

        /// <summary>Without a diode to the supply: where it breaks down to the ground (V).</summary>
        public double GivesWayAt { get; }

        /// <summary>A protection diode's forward voltage (V) and resistance (Ω): of the usual size, no data sheet of these chips tells them.</summary>
        public const double Forward = 0.6, Resistance = 20.0;

        /// <summary>The highest voltage it may be held at (V) on <paramref name="supply"/>.</summary>
        public double Highest(double supply) => MaxInput > 0 ? MaxInput : Math.Max(0.0, supply) + MaxAbove;

        /// <summary>ATmega328P/2560: diodes to VCC and to the ground; −0.5 V to VCC + 0.5 V. Newer AVRs' sheets allow 1 mA of injected current at 5 V.</summary>
        public static PinProtection Avr { get; } = new PinProtection(true, 0.5, 0, 1e-3, double.PositiveInfinity);

        /// <summary>RP2040, GP26–29 (the ADC's): a diode to IOVDD; IOVDD + 0.5 V.</summary>
        public static PinProtection Rp2040Analog { get; } = new PinProtection(true, 0.5, 0, 1e-3, double.PositiveInfinity);

        /// <summary>RP2040, the others: fault tolerant pads, no current into a chip that is off; IOVDD + 0.5 V.</summary>
        public static PinProtection Rp2040Digital { get; } = new PinProtection(false, 0.5, 0, 1e-3, 6.0);

        /// <summary>ESP32: VDD + 0.3 V. No diode to VDD is told of; its pads break down at about 6 V.</summary>
        public static PinProtection Esp32 { get; } = new PinProtection(false, 0.3, 0, 1e-3, 6.0);

        /// <summary>[modul-giris] BC417 (an HC-05's Bluetooth chip): VDD + 0.4 V. No diode to VDD is told of; where its pads break down is taken as the ESP32's.</summary>
        public static PinProtection Bc417 { get; } = new PinProtection(false, 0.4, 0, 1e-3, 6.0);

        /// <summary>STM32, an ordinary pin: diodes to both, 5 mA; VDD + 0.3 V.</summary>
        public static PinProtection Stm32 { get; } = new PinProtection(true, 0.3, 0, 5e-3, double.PositiveInfinity);

        /// <summary>STM32, a five-volt tolerant pin (FT): held at up to 5.5 V; its absolute maximum is VDD + 4 V.</summary>
        public static PinProtection Stm32FiveVolt { get; } = new PinProtection(false, 0, 5.5, 5e-3, 7.3);

        /// <summary>[giris-siniri] Diodes to its supply and its ground: how far above the supply it may be held (V), and what they may carry (A, 1 mA where the sheet tells none).</summary>
        internal static PinProtection Clamped(double above, double amperes = 1e-3) => new PinProtection(true, above, 0, amperes, double.PositiveInfinity);

        /// <summary>[giris-siniri] Held at up to <paramref name="most"/> volts whatever its supply; it is taken to give way to the ground a volt above that.</summary>
        internal static PinProtection UpTo(double most) => new PinProtection(false, 0, most, 1e-3, most + 1);
    }

    /// <summary>
    /// [pin-koruma] A pin's protection at work: whether it conducts, what it carries, and how long the pin has been outside what its data sheet allows.
    /// Where a diode takes the voltage it is the current that counts: a high voltage behind a megohm (a zero-crossing detector) does it no harm.
    /// </summary>
    public sealed class PinGuard
    {
        /// <summary>
        /// The heat a pin's protection burns at (W, over the silicon's thermal time): about 100 mA into the supply. A driver's own heat is judged by its
        /// rating and resistance, which say nothing of the diodes beside it.
        /// </summary>
        internal const double Bears = 0.25;

        private int _side;   // +1: conducting above its supply, −1: under its ground
        private double _overVolts, _overSupply, _overAmps;   // each times its seconds

        public PinGuard(PinProtection of) => Of = of ?? throw new ArgumentNullException(nameof(of));

        public PinProtection Of { get; }

        /// <summary>What flows into the chip through it now (A): above its supply, or under 0 out of its ground.</summary>
        public double Current { get; private set; }

        /// <summary>How long the pin has been given more than it may take (s), and the voltage, its supply and the current over that time.</summary>
        public double OverTime { get; private set; }

        public double OverVoltage => OverTime > 0 ? _overVolts / OverTime : 0;
        public double OverSupply => OverTime > 0 ? _overSupply / OverTime : 0;
        public double OverCurrent => OverTime > 0 ? _overAmps / OverTime : 0;

        /// <summary>The same under its ground.</summary>
        public double UnderTime { get; private set; }

        public double UnderVoltage { get; private set; }
        public double UnderCurrent { get; private set; }

        /// <summary>A diode's forward voltage behind its resistance; a pad without one to the supply gives way to the ground.</summary>
        internal void Stamp(StampContext ctx, int pin, int supply, int ground)
        {
            if (_side == 0) return;
            int to = _side > 0 && Of.ToSupply ? supply : ground;
            double at = _side < 0 ? -PinProtection.Forward : Of.ToSupply ? PinProtection.Forward : Of.GivesWayAt;
            ctx.AddConductance(pin, to, 1.0 / PinProtection.Resistance);
            ctx.AddCurrent(to, pin, at / PinProtection.Resistance);
        }

        /// <summary>
        /// What it carried in the step that ended with the pin at <paramref name="v"/> and its supply at <paramref name="vcc"/>, and turned to heat (W, the
        /// answer); <paramref name="turned"/>: it conducts in the next one and did not in this, or the other way.
        /// </summary>
        internal double Accept(AcceptContext ctx, double v, double vcc, out bool turned)
        {
            double top = Of.ToSupply ? vcc + PinProtection.Forward : Of.GivesWayAt, bottom = -PinProtection.Forward;
            double i = _side > 0 ? (v - top) / PinProtection.Resistance : _side < 0 ? (v - bottom) / PinProtection.Resistance : 0.0;
            Current = i;
            int before = _side;
            if (_side > 0 && i < 0.0 || _side < 0 && i > 0.0) _side = 0;
            if (_side == 0) _side = v > top + 0.02 ? 1 : v < bottom - 0.02 ? -1 : 0;
            turned = _side != before;
            if (!ctx.IsDc)
            {
                if (Of.ToSupply ? i > Of.Rating : v > Of.Highest(vcc) + 0.05)
                {
                    OverTime += ctx.Dt;
                    (_overVolts, _overSupply, _overAmps) = (_overVolts + v * ctx.Dt, _overSupply + vcc * ctx.Dt, _overAmps + i * ctx.Dt);
                }
                else if (-i > Of.Rating)
                {
                    UnderTime += ctx.Dt;
                    if (v < UnderVoltage) (UnderVoltage, UnderCurrent) = (v, i);
                }
            }

            return Math.Max(0.0, i * (i > 0.0 && Of.ToSupply ? v - vcc : v));
        }

        /// <summary>Its pin is burnt: nothing flows.</summary>
        internal void Rest() => Current = 0.0;

        internal void Reset()
        {
            _side = 0;
            _overVolts = _overSupply = _overAmps = 0.0;
            Current = OverTime = UnderTime = UnderVoltage = UnderCurrent = 0.0;
        }
    }

    /// <summary>
    /// [giris-siniri] A pin of a module or a logic chip that is no microcontroller's: its protection alone, beside what the part's model makes of the
    /// pin. Within its supply it does nothing.
    /// </summary>
    public sealed class InputPad : AnalogDevice
    {
        private const double ThermalTime = 10e-3;   // as a board's pin

        private AnalogDevice[] _chip = Array.Empty<AnalogDevice>();
        private double _heat, _lost;

        public InputPad(string id, string name, int pin, int supply, int ground, PinProtection of) : base(id)
        {
            (Name, Pin, Supply, Ground) = (name, pin, supply, ground);
            Guard = new PinGuard(of);
        }

        /// <summary>The part's pin.</summary>
        public string Name { get; }

        public int Pin { get; }
        public int Supply { get; }
        public int Ground { get; }
        public PinGuard Guard { get; }
        public double Voltage { get; private set; }

        internal void Takes(AnalogDevice[] chip) => _chip = chip;

        public override void Stamp(StampContext ctx)
        {
            if (!IsFailed) Guard.Stamp(ctx, Pin, Supply, Ground);
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(Pin, Ground);
            _lost = 0.0;
            if (IsFailed)
            {
                Guard.Rest();
                return;
            }

            _lost = Guard.Accept(ctx, Voltage, ctx.V(Supply, Ground), out bool turned);
            if (turned) PendingDiscontinuity = true;
            if (ctx.IsDc || !ctx.EnableDamage) return;
            _heat += (_lost - _heat) * (1 - Math.Exp(-Math.Max(0, ctx.Dt) / ThermalTime));
            if (_heat <= PinGuard.Bears) return;
            double through = Math.Abs(Guard.Current) * 1000.0;
            Fail(FailureMode.Open, EventCodes.PinDriverBurnt, $"{Name} bacağı, koruma diyodundan geçen {through:F0} mA ile yandı (bacakta {Voltage:F1} V)",
                Invariant($"its {Name} pin burnt out by {through:F0} mA through its protection diode ({Voltage:F1} V on the pin)"), ctx);
            foreach (var d in _chip) d.DieWith(this, FailureMode.Open);
        }

        public override void Reset()
        {
            Guard.Reset();
            _heat = _lost = Voltage = 0.0;
        }

        /// <summary>A new part.</summary>
        public override void Repair()
        {
            base.Repair();
            Reset();
        }

        protected internal override double HeatNow => _lost;

        public override void Report(ISignalSink sink)
        {
            if (Guard.OverTime + Guard.UnderTime <= 0) return;   // a pin within its supply has nothing to say
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Guard.Current);
        }
    }
}
