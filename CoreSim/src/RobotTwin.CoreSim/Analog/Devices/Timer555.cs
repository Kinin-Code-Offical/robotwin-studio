using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [zamanlayici-555] A 555 timer as its simplified schematic has it: three equal resistors from the supply to the ground, a comparator at two thirds and
    /// one at one third of it, a latch that RESET overrides, an output that gives and takes current, and an open discharge transistor. Everything
    /// it does (its period, its duty, a pulse stretched by the CONT pin) comes of these and of what is wired to it. Typical values at 25 °C of
    /// Texas Instruments' sheets: the bipolar NE555 (SLFS022K) and the CMOS TLC555 (SLFS043K).
    /// </summary>
    public sealed class Timer555 : AnalogDevice
    {
        private bool _high, _pending;
        private double _pendingAt = double.PositiveInfinity, _crosses = double.PositiveInfinity;
        private readonly double[] _stood = { double.NaN, double.NaN, double.NaN };   // how far each of its three inputs stood past its level

        // where the lines of its transistors were last laid: the output's two, the two bases' (in widths of their step from its middle), the supply they all go by, and its diodes'
        private readonly double[] _laid = new double[8];
        private const int Low = 0, High = 1, AtThreshold = 2, AtTrigger = 3, Fed = 4, UnderOutput = 5, UnderDischarge = 6, OverSupply = 7;
        private double _lost;

        public Timer555(string id, int supply, int ground, int trigger, int output, int reset, int control, int threshold, int discharge, bool cmos = false) : base(id)
        {
            (Supply, Ground, Trigger, Output, ResetPin, Control, Threshold, Discharge) = (supply, ground, trigger, output, reset, control, threshold, discharge);
            Cmos = cmos;
            Thermal = new ThermalState(cmos ? 93.1 : 98.5, 0.4);   // the 8-pin DIP to the air; half a gram of plastic and lead frame
        }

        public int Supply { get; }
        public int Ground { get; }
        public int Trigger { get; }
        public int Output { get; }
        public int Control { get; }
        public int Threshold { get; }
        public int Discharge { get; }

        /// <summary>The node of its RESET pin.</summary>
        public int ResetPin { get; }

        /// <summary>A TLC555; off, an NE555.</summary>
        public bool Cmos { get; }

        /// <summary>
        /// Each of the three resistors (Ω). The NE555's give it its name; the TLC555's sheet draws the impedance at CONT, 48 kΩ at 25 °C, which is
        /// one of them beside the two others: 72 kΩ.
        /// </summary>
        public double DividerResistance => Cmos ? 72e3 : 5e3;

        /// <summary>From an input at its level to the output's turn (s): figure 5-8 of the NE555's sheet, 5-2 of the TLC555's.</summary>
        public double Delay => Cmos ? 185e-9 : 230e-9;

        /// <summary>RESET holds the output low under this (V over ground).</summary>
        public double ResetLevel => Cmos ? 1.1 : 0.7;

        /// <summary>What its output may give or take for as long as one likes (A): 200 mA for the NE555; the TLC555 takes 150 mA and gives 15 mA.</summary>
        public double MaxSinkCurrent => Cmos ? 150e-3 : 200e-3;
        public double MaxSourceCurrent => Cmos ? 15e-3 : 200e-3;

        /// <summary>Where the chip burns out (°C): it has no shutdown of its own, and its sheet's highest is 150 °C.</summary>
        public double BurntC { get; set; } = 250;

        public ThermalState Thermal { get; }

        public bool OutputState => _high;

        /// <summary>Out of its output pin, below zero into it (A).</summary>
        public double OutputCurrent { get; private set; }

        /// <summary>Into its DISCH pin (A).</summary>
        public double DischargeCurrent { get; private set; }

        /// <summary>Its output's current as a part of the most its sheet allows it that way.</summary>
        public double OutputLoad => OutputCurrent >= 0 ? OutputCurrent / MaxSourceCurrent : -OutputCurrent / MaxSinkCurrent;

        public override bool IsNonlinear => true;

        // ------------------------------------------------------------------ its transistors, each a current through two terminals

        /// <summary>Between its values at 2, 5 and 15 V of supply; below 2 V it fades to nothing at <see cref="On"/>, round the corner as a transistor's current does.</summary>
        private static double At(double vcc, double at2, double at5, double at15) =>
            vcc >= 5 ? at5 + (at15 - at5) * (Math.Min(vcc, 18) - 5) / 10 : vcc >= 2 ? at2 + (at5 - at2) * (vcc - 2) / 3 : at2 * Smooth.Softplus(vcc - On, 0.03, out _) / (2 - On);

        /// <summary>The supply its transistors begin to carry at (V).</summary>
        private const double On = 0.7;

        /// <summary>A MOS transistor turned on by the whole supply less its threshold of about a volt.</summary>
        private static double Mos(double v, double g, double vcc, out double slope)
        {
            double over = Math.Max(0.2, vcc - 1);
            if (v <= 0)
            {
                slope = g;
                return g * v;
            }

            if (v < over)
            {
                slope = g * Math.Max(0.02, 1 - v / over);
                return g * (v - v * v / (2 * over));
            }

            slope = g * 0.02;
            return g * (over / 2 + 0.02 * (v - over));
        }

        /// <summary>A saturated bipolar transistor: a resistance up to what its base current holds, nearly flat beyond.</summary>
        private static double Saturated(double v, double g, double most, out double slope)
        {
            const double flat = 0.05;
            double past = Smooth.Softplus(g * v - most, 0.05 * most, out double by);
            slope = g * (1 - (1 - flat) * by);
            return g * v - (1 - flat) * past;
        }

        private const double SinkKnee = 1.87, SourceKnee = 1.385;

        /// <summary>
        /// Into its output while that is low, <paramref name="v"/> over the ground. NE555: 0.15 V at 8 mA on 5 V; 0.1, 0.4, 2.0 and 2.5 V at 10, 50, 100 and
        /// 200 mA on 15 V (past what the saturated transistor holds, a second path takes the rest). TLC555: 0.21 V at 8 mA on 5 V, 0.12, 0.63 and 1.28 V at 10, 50 and 100 mA on 15 V.
        /// </summary>
        internal double Sink(double v, double vcc, out double slope)
        {
            if (Cmos) return Mos(v, At(vcc, 0.0143, 0.0391, 0.0818), vcc, out slope);
            double low = Saturated(v, At(vcc, 0.0213, 0.0533, 0.115), 55e-3 * Math.Min(1, Math.Max(1e-3, vcc / 5)), out slope);
            double y = Smooth.Softplus(v - SinkKnee, 0.03, out double by), under = 1 + 0.69 * y;
            slope += 0.3037 * by / (under * under);
            return low + 0.3037 * y / under;
        }

        /// <summary>
        /// Out of its output while that is high, <paramref name="v"/> under the supply. NE555: 1.3, 1.4, 1.5 and 1.7 V at 1, 10, 45 and 100 mA, 2.5 V at 200 mA; it does not
        /// take current back. TLC555: 0.2 V at 1 mA on 5 V, 0.1, 0.4 and 0.8 V at 1, 5 and 10 mA on 15 V.
        /// </summary>
        internal double Source(double v, double vcc, out double slope)
        {
            if (Cmos) return Mos(v, At(vcc, 0.003, 0.00513, 0.0127), vcc, out slope);
            double y = Smooth.Softplus(v - SourceKnee, 0.03, out double by), under = 1 + 1.339 * y;
            slope = 0.4464 * by / (under * under);
            return 0.4464 * y / under;
        }

        /// <summary>
        /// Into its DISCH pin while that is on. NE555: 0.15 V at 8 mA on 5 V (its limit is in no sheet: its output's highest current is taken).
        /// TLC555: 0.06 V at 10 mA on 5 V, 0.77 V at 100 mA on 15 V.
        /// </summary>
        internal double Drain(double v, double vcc, out double slope) =>
            Cmos ? Mos(v, At(vcc, 0.0333, 0.168, 0.1336), vcc, out slope) : Saturated(v, At(vcc, 0.0213, 0.0533, 0.115), 200e-3 * Math.Min(1, Math.Max(1e-3, vcc / 5)), out slope);

        /// <summary>
        /// What it draws itself beside its resistors. NE555: with them 3 mA on 5 V and 10 mA on 15 V while its output is low, a milliampere less while it is high; the 0.1 mA into RESET, tied to the supply, are among them.
        /// TLC555: with them 180 and 235 µA.
        /// </summary>
        internal double Draws(double vcc, out double slope)
        {
            if (!Cmos)
            {
                double i = 0.6333e-3 * Smooth.Softplus(vcc - (_high ? 2.526 : 0.947), 0.1, out slope);
                slope *= 0.6333e-3;
                return i;
            }

            double on = Smooth.Clamp((vcc - 0.7) / 0.9, 0, 1, 0.05, out double by, out _, out _);
            slope = 0.87e-6 * on + (152.5e-6 + 0.87e-6 * vcc) * by / 0.9;
            return (152.5e-6 + 0.87e-6 * vcc) * on;
        }

        /// <summary>
        /// Into its THRES pin and out of its TRIG pin: the base currents of the NE555's comparators, 30 nA and 0.5 µA, each while its own transistor carries, and
        /// only as far as the chip is fed. The TLC555's gates leak 10 pA.
        /// </summary>
        private void Base(StampContext ctx, int node, double level, double current, bool into, double vcc, ref double laid)
        {
            ctx.AddConductance(node, Ground, 1e-12);
            if (Cmos) return;
            const double width = 0.1, aside = 1e-4;
            double at = (ctx.V(node) - level) / width;
            // flat on both sides: from one of them an open pin was sent a hundred kilovolts to the other and back again, and never came upon the step between
            if (laid < -2 && at > 2 || laid > 2 && at < -2) (at, ctx.LimitingApplied) = (0, true);
            laid = at;
            double t = Smooth.Tanh(at, out double dt), share = 0.5 * current * (into ? 1 + t : 1 - t), awake = At(vcc, 1, 1, 1);
            double i = share * awake, g = 0.5 * current * dt / width * awake, by = share * (At(vcc + aside, 1, 1, 1) - At(vcc - aside, 1, 1, 1)) / (2 * aside);
            var (from, to) = into ? (node, Ground) : (Supply, node);
            if (!into) g = -g;
            ctx.AddTransconductance(from, to, node, AnalogCircuit.Ground, g);
            ctx.AddTransconductance(from, to, Supply, Ground, by);
            ctx.AddCurrent(from, to, i - g * (level + at * width) - by * vcc);
        }

        // ------------------------------------------------------------------ the solver's side

        internal override void KeepGuess(bool atRest)
        {
            if (atRest) Array.Clear(_laid, 0, _laid.Length);
        }

        /// <summary>
        /// Where the line of a transistor that starts to carry at <paramref name="knee"/> is laid: not far past it at once, nor from far past it to where nothing
        /// flows. (On either side of its knee the curve is a different line, and the solver went to and fro between them.)
        /// </summary>
        private static double Lay(ref double laid, double wanted, double knee, bool deadBelow, StampContext ctx)
        {
            double top = knee + 0.3, at = wanted;
            if (wanted > laid) at = Math.Min(wanted, laid < knee ? top : knee + 2 * (laid - knee) + 0.3);
            else if (laid > top) at = Math.Max(wanted, top);
            else if (deadBelow && laid > knee) at = Math.Max(wanted, knee - 0.1);
            if (at != wanted) ctx.LimitingApplied = true;
            return laid = at;
        }

        private delegate double Curve(double v, double vcc, out double slope);

        /// <summary>
        /// One of its transistors from a node to another, as a plane through where it was looked at: its current goes by the supply that turns it on as
        /// well as by its own voltage. (Told of the second only, the solver found no way on a weak supply it was itself pulling down.)
        /// </summary>
        private void Carry(StampContext ctx, int from, int to, double v, double vcc, Curve curve)
        {
            const double aside = 1e-4;
            double i = curve(v, vcc, out double slope), by = (curve(v, vcc + aside, out _) - curve(v, vcc - aside, out _)) / (2 * aside);
            ctx.AddConductance(from, to, slope);
            ctx.AddTransconductance(from, to, Supply, Ground, by);
            ctx.AddCurrent(from, to, i - slope * v - by * vcc);
        }

        public override void Stamp(StampContext ctx)
        {
            if (IsFailed)
            {
                foreach (int pin in new[] { Supply, Trigger, Output, ResetPin, Control, Threshold, Discharge }) ctx.AddConductance(pin, Ground, 1e-9);
                return;
            }

            double vcc = ctx.V(Supply, Ground), r = DividerResistance;
            ctx.AddConductance(Supply, Control, 1 / r);
            ctx.AddConductance(Control, Ground, 0.5 / r);
            double fedBy = Lay(ref _laid[Fed], vcc, On, true, ctx), own = Draws(fedBy, out double more);
            ctx.AddConductance(Supply, Ground, more);
            ctx.AddCurrent(Supply, Ground, own - more * fedBy);
            double level = ctx.V(Control);
            Base(ctx, Threshold, level, 30e-9, true, fedBy, ref _laid[AtThreshold]);
            Base(ctx, Trigger, 0.5 * (level + ctx.V(Ground)), 0.5e-6, false, fedBy, ref _laid[AtTrigger]);
            if (Cmos)
            {
                ctx.AddConductance(ResetPin, Ground, 1e-12);
            }
            else
            {
                // 0.4 mA out of a RESET at the ground, 0.1 mA into one at the supply: left open it stands at four fifths of the supply
                double fed = Math.Max(1, vcc);
                ctx.AddConductance(Supply, ResetPin, 0.4e-3 / fed);
                ctx.AddConductance(ResetPin, Ground, 0.1e-3 / fed);
            }

            Diode(ctx, Ground, Output, ref _laid[UnderOutput]);
            Diode(ctx, Ground, Discharge, ref _laid[UnderDischarge]);
            if (Cmos) Diode(ctx, Output, Supply, ref _laid[OverSupply]);
            if (_high)
            {
                double v = ctx.V(Supply, Output);
                if (!Cmos) v = Lay(ref _laid[High], v, SourceKnee, true, ctx);
                Carry(ctx, Supply, Output, v, fedBy, Source);
                ctx.AddConductance(Output, Ground, 1e-7);
                ctx.AddConductance(Discharge, Ground, Cmos ? 6e-11 : 1.3e-9);   // 0.3 and 20 nA of leakage
            }
            else
            {
                double v = ctx.V(Output, Ground);
                if (!Cmos) v = Lay(ref _laid[Low], v, SinkKnee, false, ctx);
                Carry(ctx, Output, Ground, v, fedBy, Sink);
                Carry(ctx, Discharge, Ground, ctx.V(Discharge, Ground), fedBy, Drain);
            }
        }

        /// <summary>
        /// The diodes its transistors are made with: from the chip's body into an output or a DISCH pin pulled under the ground, and from the CMOS output into its supply
        /// when that is lower. About 0.7 V and a few ohms, as a small junction's.
        /// </summary>
        internal static double Body(double v, out double slope)
        {
            const double ohms = 5;
            double i = Smooth.Softplus(v - 0.7, 0.03, out slope) / ohms;
            slope /= ohms;
            return i;
        }

        private static void Diode(StampContext ctx, int from, int to, ref double laid)
        {
            double v = Lay(ref laid, ctx.V(from, to), 0.7, true, ctx), i = Body(v, out double slope);
            ctx.AddConductance(from, to, slope);
            ctx.AddCurrent(from, to, i - slope * v);
        }

        /// <summary>RESET overrides TRIG, and TRIG overrides THRES; between their levels the latch stays as it was.</summary>
        private bool Next(double threshold, double trigger, double reset) => reset <= 0 && (trigger > 0 || threshold <= 0 && _high);

        public override void Accept(AcceptContext ctx)
        {
            if (IsFailed)
            {
                _lost = OutputCurrent = DischargeCurrent = 0;
                Forget();
                return;
            }

            double vcc = ctx.V(Supply, Ground), control = ctx.V(Control, Ground), v = _high ? ctx.V(Supply, Output) : ctx.V(Output, Ground), d = ctx.V(Discharge, Ground);
            OutputCurrent = _high ? Source(v, vcc, out _) : -Sink(v, vcc, out _);
            DischargeCurrent = _high ? 0 : Drain(d, vcc, out _);
            double under = Body(ctx.V(Ground, Output), out _), beside = Body(-d, out _), back = Cmos ? Body(ctx.V(Output, Supply), out _) : 0;
            double reset = ctx.V(ResetPin, Ground), fed = Math.Max(1, vcc);
            _lost = v * (_high ? OutputCurrent : -OutputCurrent) + d * DischargeCurrent + under * ctx.V(Ground, Output) - beside * d + back * ctx.V(Output, Supply) + vcc * Draws(vcc, out _)
                + (vcc - control) * (vcc - control) / DividerResistance + control * control / (2 * DividerResistance)
                + (Cmos ? 0 : (vcc - reset) * (vcc - reset) * 0.4e-3 / fed + reset * reset * 0.1e-3 / fed);

            OutputCurrent += under - back;
            DischargeCurrent -= beside;
            double threshold = ctx.V(Threshold, Ground) - control, trigger = 0.5 * control - ctx.V(Trigger, Ground), held = ResetLevel - reset;
            bool next = Next(threshold, trigger, held);
            if (ctx.IsDc)
            {
                if (_high != next) ctx.RequestDiscontinuity();
                _high = next;
                return;
            }

            // when it was at its level: between the step's ends, on the straight line between them
            double since = 0;
            _crosses = double.PositiveInfinity;
            See(0, threshold);
            See(1, trigger);
            See(2, held);
            if (next == _high)
            {
                _pending = false;
                _pendingAt = double.PositiveInfinity;
            }
            else
            {
                if (!_pending) _pendingAt = ctx.Time - since + Delay;
                _pending = true;
                if (ctx.Time >= _pendingAt - 1e-15)
                {
                    _high = next;
                    _pending = false;
                    _pendingAt = double.PositiveInfinity;
                    ctx.RequestDiscontinuity();
                }
            }

            Thermal.Advance(_lost, ctx.Dt, ctx.AmbientTempC);
            if (ctx.EnableDamage && Thermal.TemperatureC >= BurntC)
                Fail(FailureMode.Open, EventCodes.TimerBurnt, $"{Thermal.TemperatureC:F0} °C'de yandı ({_lost:F1} W ısı veriyordu)",
                    Invariant($"burnt out at {Thermal.TemperatureC:F0} °C (it gave off {_lost:F1} W)"), ctx);

            void See(int input, double now)
            {
                double before = _stood[input], slope = ctx.Dt > 0 ? (now - before) / ctx.Dt : double.NaN;
                _stood[input] = now;
                if (now > 0 != before > 0 && !double.IsNaN(before)) since = Math.Max(since, now / slope);
                double left = -now / slope;
                if (left > 0) _crosses = Math.Min(_crosses, ctx.Time + Math.Max(left, Delay));
            }
        }

        public override double NextBreakpoint(double time) => Math.Min(_pending && _pendingAt > time ? _pendingAt : double.PositiveInfinity, _crosses > time ? _crosses : double.PositiveInfinity);

        private void Forget()
        {
            _pending = false;
            _pendingAt = _crosses = double.PositiveInfinity;
            for (int i = 0; i < _stood.Length; i++) _stood[i] = double.NaN;
        }

        public override void Reset()
        {
            _high = false;
            Array.Clear(_laid, 0, _laid.Length);
            _lost = OutputCurrent = DischargeCurrent = 0;
            Forget();
            Thermal.Reset(25);
        }

        /// <summary>A new chip.</summary>
        public override void Repair()
        {
            base.Repair();
            Reset();
        }

        protected internal override double HeatNow => _lost;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "OUT", _high ? 1 : 0);
            sink.Write(Id, "I", OutputCurrent);
            sink.Write(Id, "IDIS", DischargeCurrent);
            sink.Write(Id, "P", _lost);
            sink.Write(Id, "T", Thermal.TemperatureC);
        }
    }
}
