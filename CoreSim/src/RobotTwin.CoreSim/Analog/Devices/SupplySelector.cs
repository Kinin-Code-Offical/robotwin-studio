using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [usb-yolu] What lets an Uno's USB feed its 5 V line or not: a P-channel MOSFET (T1, an FDN340P) between them, whose gate an
    /// amplifier (U5A) drives by comparing half of VIN with the 3.3 V line. Above 6.6 V on VIN it takes the USB away and the
    /// regulator feeds the board alone; its body's own diode still lets the USB in where the line falls well below it.
    /// </summary>
    public sealed class SupplySelector : Resistor
    {
        /// <summary>
        /// The difference the amplifier takes its gate from one end to the other over (V, half of VIN), and how long it needs (s).
        /// Neither is a measured one: they keep a supply that sags to the threshold under the load it has just been given sharing
        /// it, as the board does, and are far below what a board's supplies differ by.
        /// </summary>
        private const double Band = 0.05, Settles = 1e-3;

        private double _open;         // how much of its channel conducts, 0 … 1
        private readonly BodyDiode _body = new BodyDiode();
        private bool _started;

        /// <param name="usb">The USB's side.</param>
        /// <param name="rail">The 5 V line.</param>
        /// <param name="vin">The supply that takes over from the USB.</param>
        /// <param name="reference">The 3.3 V line half of it is held against.</param>
        /// <param name="ground">The board's ground.</param>
        public SupplySelector(string id, int usb, int rail, int vin, int reference, int ground) : base(id, usb, rail, 0.07)
        {
            Vin = vin;
            Reference = reference;
            Ground = ground;
        }

        /// <summary>The supply that takes over from the USB, and the 3.3 V line half of it is held against.</summary>
        public int Vin { get; }
        public int Reference { get; }
        public int Ground { get; }

        /// <summary>The USB feeds the line through the channel.</summary>
        public bool UsbFeeds => _open > 0.5;

        protected override double NominalResistance() => 1 / Math.Max(_open / Resistance, 1e-9);

        public override bool IsNonlinear => true;

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes) => _body.Holds(ctx.V(A) - ctx.V(B));

        public override void BeginStep(StepInfo step)
        {
            base.BeginStep(step);
            _body.BeginStep();
        }

        public override void Reset()
        {
            base.Reset();
            _open = 0;
            _started = false;
            _body.Reset();
        }

        public override void Stamp(StampContext ctx)
        {
            base.Stamp(ctx);
            _body.Stamp(ctx, A, B);
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(A, B);
            Current = Voltage / EffectiveResistance + _body.Current(Voltage);
            Power = Voltage * Current;

            double asked = Math.Max(0, Math.Min(1, 0.5 - (ctx.V(Vin, Ground) / 2 - ctx.V(Reference, Ground)) / Band));
            _open = ctx.IsDc || !_started ? asked : asked + (_open - asked) * Math.Exp(-ctx.Dt / Settles);
            if (Math.Abs(_open - asked) < 1e-6) _open = asked;
            if (!ctx.IsDc) _started = true;
        }
    }
}
