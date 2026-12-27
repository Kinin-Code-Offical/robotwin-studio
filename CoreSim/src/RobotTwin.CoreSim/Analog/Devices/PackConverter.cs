using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [usb-sarj] The converter chip inside a battery pack, averaged over its switching: the charger that brings USB's 5 V up to several
    /// cells in series, the one of a single cell, and the step-down that gives a lithium AA its steady 1.5 V. A voltage up to a current,
    /// like a regulator; but what its input draws is the power its output gives and what the chip loses, not the output's current.
    /// </summary>
    public sealed class PackConverter : AnalogDevice
    {
        private readonly OutputStage _stage = new OutputStage();
        private bool _trickles, _full;
        private double _lowSince = double.NaN;
        private (double Vin, double Vout, double Current, double Drawn, double PerVin, double PerVout, double PerCurrent) _draw;   // its input's current as last stamped
        private (double Vin, double Target, double PerVin) _line;   // its set point as last stamped, over its ground

        public PackConverter(string id, int input, int ground, int output, double outputVoltage) : base(id)
        {
            (Input, Ground, Output, OutputVoltage) = (input, ground, output, outputVoltage);
        }

        public int Input { get; }
        public int Ground { get; }
        public int Output { get; }
        public double OutputVoltage { get; set; }
        public double CurrentLimit { get; set; } = 1.0;
        public double OutputResistance { get; set; } = 0.05;

        /// <summary>
        /// Its cells are charged each by itself, by a linear charger: so many times the output's current is drawn, and what the voltage
        /// between is, is heat. 0: it switches, and draws the power it needs.
        /// </summary>
        public int Apart { get; set; }

        /// <summary>The highest output it can reach, as a multiple of its input less <see cref="Dropout"/>.</summary>
        public double Reach { get; set; } = 1.0;

        public double Dropout { get; set; }

        /// <summary>What a switching one loses by its input's current, and by its output's (Ω).</summary>
        public double InputLoss { get; set; }

        public double OutputLoss { get; set; }

        /// <summary>What the chip itself takes (A) at <see cref="RatedInput"/>.</summary>
        public double QuiescentCurrent { get; set; }

        public double RatedInput { get; set; } = 5.0;

        /// <summary>It stands still under this input (V) and gives all it can a tenth of a volt above, so a weak supply is not pulled down.</summary>
        public double LeastInput { get; set; } = 0.5;

        /// <summary>A charger's: an empty pack gets <see cref="TrickleCurrent"/> (A) until it is over this voltage. 0: none.</summary>
        public double TrickleBelow { get; set; }

        public double TrickleCurrent { get; set; }

        /// <summary>How far under <see cref="TrickleBelow"/> a pack falls before it counts as empty again (V).</summary>
        public double TrickleHysteresis { get; set; }

        /// <summary>A charger's: the pack is full once its current has stayed under this (A) for <see cref="EndDelay"/>. 0: a supply, which never ends.</summary>
        public double EndCurrent { get; set; }

        public double EndDelay { get; set; }

        /// <summary>It begins again once the full pack is under this voltage.</summary>
        public double RestartBelow { get; set; }

        public double Vin { get; private set; }
        public double Vout { get; private set; }

        /// <summary>What its output gives (A).</summary>
        public double Current { get; private set; }

        /// <summary>What it draws from its input for that (A), without its own consumption.</summary>
        public double InputCurrent { get; private set; }

        public double Power { get; private set; }

        /// <summary>The pack is charged: it waits.</summary>
        public bool IsFull => _full;

        /// <summary>The pack is all but empty: it gets the small current first.</summary>
        public bool Trickles => _trickles;

        public override bool IsNonlinear => true;

        public override int BranchCount => 1;

        private double Most => _trickles ? TrickleCurrent : CurrentLimit;

        private double Whole => LeastInput + 0.1;

        public override void BeginStep(StepInfo step) => _stage.BeginStep();

        public override double NextBreakpoint(double time)
        {
            double at = _lowSince + EndDelay;
            return at > time ? at : double.PositiveInfinity;
        }

        public override void Reset()
        {
            _trickles = _full = false;
            _lowSince = double.NaN;
            _stage.Mode = StageMode.Regulating;
            _stage.LastCurrent = 0.0;
        }

        public override void Repair()
        {
            base.Repair();
            Reset();
        }

        /// <summary>Its set point over its ground for an input over its ground: what it is set to, or the most it reaches; never under nought.</summary>
        private double Target(double vin, out double perVin)
        {
            double t = OutputVoltage - Smooth.Softplus(OutputVoltage - Reach * (vin - Dropout), 0.03, out double ds);
            double up = Smooth.Softplus(t, 0.03, out double df);
            perVin = ds * Reach * df;
            return up;
        }

        /// <summary>What it draws for an output current (A), and how that goes with its input's and output's voltage and that current: (Vin − R·I)·I = P.</summary>
        internal double Draws(double vin, double vout, double current, out double perVin, out double perVout, out double perCurrent)
        {
            perVin = perVout = 0.0;
            if (Apart > 0)
            {
                perCurrent = Apart;
                return Apart * current;
            }

            double at = Math.Max(0.5, vin), over = Math.Max(0.0, vout);
            double power = (over + OutputLoss * current) * current;
            double root = Math.Sqrt(Math.Max(0.04 * at * at, at * at - 4.0 * InputLoss * power));   // under a fifth: more than such an input can give
            double drawn = 2.0 * power / (at + root);
            if (at == vin) perVin = -drawn / root;
            if (over == vout) perVout = current / root;
            perCurrent = (over + 2.0 * OutputLoss * current) / root;
            return drawn;
        }

        public override void Stamp(StampContext ctx)
        {
            int k = BranchBase;
            ctx.AddConductance(Output, Ground, ctx.Gmin);
            if (!IsFailed) ctx.AddConductance(Input, Ground, QuiescentCurrent / RatedInput);
            if (IsFailed || _full)
            {
                ctx.AddBranchCurrent(Ground, Output, k);
                ctx.AddMatrix(k, k, 1.0);
                _draw = default;
                return;
            }

            double vg = ctx.V(Ground), vin = ctx.V(Input) - vg, vout = ctx.V(Output) - vg;
            double target = Target(vin, out double perVin);
            _line = (vin, target, perVin);
            _stage.OutputResistance = OutputResistance;
            _stage.SourceLimit = Most;
            _stage.SinkLimit = 0.0;
            _stage.Fed(vin, Input, Ground, ctx, LeastInput, Whole);
            _stage.SetControl(0, Input, perVin);
            _stage.SetControl(1, Ground, 1.0 - perVin);
            _stage.Reconcile(ctx, k, Output, target + vg);
            _stage.Stamp(ctx, k, Ground, Output, target + vg, 2);

            double current = _stage.Mode == StageMode.Off ? 0.0 : Math.Max(0.0, Math.Min(Most, ctx.Unknown(k)));
            double drawn = Draws(vin, vout, current, out double byVin, out double byVout, out double byCurrent);
            _draw = (vin, vout, current, drawn, byVin, byVout, byCurrent);
            ctx.AddCurrent(Input, Ground, drawn - byVin * vin - byVout * vout - byCurrent * current);
            ctx.AddTransconductance(Input, Ground, Input, Ground, byVin);
            ctx.AddTransconductance(Input, Ground, Output, Ground, byVout);
            int from = ctx.Row(Input), to = ctx.Row(Ground);
            if (from >= 0) ctx.AddMatrix(from, k, byCurrent);
            if (to >= 0) ctx.AddMatrix(to, k, -byCurrent);
        }

        private double AsStamped(double vin, double vout, double current) =>
            _draw.Drawn + _draw.PerVin * (vin - _draw.Vin) + _draw.PerVout * (vout - _draw.Vout) + _draw.PerCurrent * (current - _draw.Current);

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes)
        {
            if (IsFailed || _full) return true;
            double vg = ctx.V(Ground), vin = ctx.V(Input) - vg, vout = ctx.V(Output) - vg, current = ctx.Unknown(BranchBase);
            if (vin < Whole) return false;
            double target = Target(vin, out _), line = _line.Target + _line.PerVin * (vin - _line.Vin);
            double drawn = Draws(vin, vout, Math.Max(0.0, current), out _, out _, out _);
            return Math.Abs(target - line) <= relative * Math.Abs(target) + volts &&
                   Math.Abs(drawn - AsStamped(vin, vout, current)) <= relative * Math.Abs(drawn) + amperes &&
                   _stage.Next(_stage.Mode == StageMode.Off ? 0.0 : current, vout, target) == _stage.Mode;
        }

        public override void Accept(AcceptContext ctx)
        {
            Vin = ctx.V(Input, Ground);
            Vout = ctx.V(Output, Ground);
            Current = ctx.Unknown(BranchBase);
            InputCurrent = AsStamped(Vin, Vout, Current);
            Power = IsFailed ? 0.0 : Vin * (InputCurrent + Vin * QuiescentCurrent / RatedInput) - Vout * Current;
            if (IsFailed) return;
            if (!_full)
            {
                double target = Target(Vin, out _);
                _stage.Fed(Vin, Input, Ground, null, LeastInput, Whole);
                if (_stage.Update(_stage.Whole(Current, Vout, target), Vout, target)) ctx.RequestDiscontinuity();
            }

            if (EndCurrent > 0.0) Charge(ctx);
        }

        /// <summary>Where the charge stands: the small current for an empty pack, the whole one, and none for a full one.</summary>
        private void Charge(AcceptContext ctx)
        {
            bool on = Vin > LeastInput, empty = on && Vout < TrickleBelow - (_trickles || ctx.IsDc ? 0.0 : TrickleHysteresis);
            if (empty != _trickles)
            {
                _trickles = empty;
                ctx.RequestDiscontinuity();
            }

            if (ctx.IsDc) return;
            if (_full)
            {
                if (on && Vout >= RestartBelow) return;
                _full = false;
                ctx.RequestDiscontinuity();
                return;
            }

            if (!on || empty || Current >= EndCurrent || Vout < RestartBelow)
            {
                _lowSince = double.NaN;
                return;
            }

            if (double.IsNaN(_lowSince)) _lowSince = ctx.Time - ctx.Dt;
            if (ctx.Time < _lowSince + EndDelay - 1e-12) return;
            _full = true;
            _lowSince = double.NaN;
            ctx.RequestDiscontinuity();
        }

        protected internal override double HeatNow => Power;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "VIN", Vin);
            sink.Write(Id, "VOUT", Vout);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "IIN", InputCurrent);
            sink.Write(Id, "P", Power);
        }
    }
}
