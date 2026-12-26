using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// Averaged model of a PWM switching stage (half bridge / low-side MOSFET with
    /// freewheeling): the output is duty × V(in) behind the switch resistance and the
    /// input draws duty × I(out), so power is conserved exactly. Used for motor
    /// drivers and the MOSFETs on a flight controller, where switching at tens of kHz
    /// would make every solver step tiny without changing what the motor sees.
    /// </summary>
    public sealed class AveragedPwmDriver : AnalogDevice
    {
        private double _duty;

        public AveragedPwmDriver(string id, int input, int output, int ground) : base(id)
        {
            Input = input;
            Output = output;
            Ground = ground;
        }

        public int Input { get; }
        public int Output { get; }
        public int Ground { get; }

        /// <summary>On-resistance of the switch plus wiring.</summary>
        public double Resistance { get; set; } = 0.05;

        /// <summary>Continuous current rating; far above it the switch fails short.</summary>
        public double CurrentRating { get; set; } = 5.0;

        /// <summary>[surucu-gerilim] The highest supply its data sheet runs it from (V); 15 % above that its transistors give in and it fails short. 0: not told.</summary>
        public double MaxSupply { get; set; }

        /// <summary>[surucu-gerilim] What it is fed (V).</summary>
        public double SupplyVoltage { get; private set; }

        /// <summary>[surucu-gerilim] Of the outputs of one chip, the one that speaks for what they share.</summary>
        internal bool SpeaksForItsChip => Chip.Length == 0 || ReferenceEquals(Chip[0], this);

        public double ThermalResistance { get; set; } = 80.0;
        public ThermalState Thermal { get; } = new ThermalState(80.0, 0.05);

        /// <summary>[tek-yonga] How much the switch's resistance grows with its temperature (1/K from 25 °C). DRV8833: 0.0019 (its sheet's figure 4).</summary>
        public double ResistanceTempCo { get; set; }

        /// <summary>[tek-yonga] The switch's resistance at its temperature now (Ω).</summary>
        public double HotResistance => Resistance * _rise;

        private double _rise = 1.0;   // taken over in steps of a thousandth: the circuit's system stays as it is while the chip warms by a kelvin or two

        public double Duty
        {
            get => _duty;
            set
            {
                double v = AnalogMath.Clamp(value, 0.0, 1.0);
                if (Math.Abs(v - _duty) > 1e-9) PendingDiscontinuity = Math.Abs(v - _duty) > 0.2;
                _duty = v;
            }
        }

        public double OutputCurrent { get; private set; }
        public double OutputVoltage { get; private set; }
        public double Power { get; private set; }

        /// <summary>Optional logic input: the duty then follows its filtered level (0 V → 0, LogicHigh → 1).</summary>
        public int ControlNode { get; set; } = -1;

        /// <summary>
        /// [surucu-mantik] The level from which its inputs read high (V): a chip's V(IH), not its board's supply. At 5 V for a chip that reads
        /// 2.3 V as high, a 3.3 V board's full PWM turned the motor on for two thirds of the time.
        /// </summary>
        public double LogicHigh { get; set; } = 5.0;
        public double ControlTimeConstant { get; set; } = 2e-3;

        /// <summary>
        /// [bridge] The other input of an H-bridge channel with an IN/IN interface (DRV8833: xIN1, xIN2), this output following
        /// <see cref="ControlNode"/>. As the datasheet's table has it: one input high drives (its output high, the other low),
        /// both low coast (both outputs off), both high brake (both low). With a = this input's share of the time high and
        /// b = the other's (their PWM edges together, as one timer makes them), this output is high max(0, a − b) of the
        /// time, low b of it and off the rest: PWM on one input with the other low is fast decay (coast between the pulses),
        /// with the other high it is slow decay (brake between them).
        /// </summary>
        public int PartnerNode { get; set; } = -1;

        /// <summary>
        /// [cift-kopru] The input that turns its bridge on (an L298N's ENA, a TB6612FNG's STBY; −1: always on). While it is low both the
        /// bridge's outputs are off and the motor coasts: PWM on it is fast decay.
        /// </summary>
        public int EnableNode { get; set; } = -1;

        /// <summary>[cift-kopru] A TB6612FNG's PWM input (−1: none): while it is low a bridge told to drive brakes, both its outputs low.</summary>
        public int PwmNode { get; set; } = -1;

        /// <summary>[cift-kopru] The chip's logic supply (−1: not looked at): under <see cref="LogicOff"/> all its outputs are off, until it is over <see cref="LogicOn"/>.</summary>
        public int LogicNode { get; set; } = -1;

        public double LogicOff { get; set; } = 1.9;
        public double LogicOn { get; set; } = 2.2;

        /// <summary>
        /// [zayif-surucu] How long (s) a chip whose logic supply gave way stays off at the least. Its sheet gives no figure; a real one's is
        /// not shorter. Awake again at once, it went on and off for good at steps of nanoseconds on a supply its own current pulls down.
        /// </summary>
        private const double WakeTime = 20e-6;

        private double _wakesAt = double.NegativeInfinity;

        /// <summary>[cift-kopru] The logic supply's voltage at the last step (V).</summary>
        public double LogicSupply { get; private set; }

        /// <summary>[cift-kopru] Off for want of a logic supply.</summary>
        public bool LogicMissing => LogicNode >= 0 && !_awake;

        /// <summary>[cift-kopru] Its output may stand open for a part of the time.</summary>
        internal bool Coasts => PartnerNode >= 0 || EnableNode >= 0;

        /// <summary>
        /// [bridge] Share of the time the output conducts at all (high or low; 1 = a plain half bridge). While it is off the
        /// motor's current is taken to have fallen to zero (through the freewheel diodes) within each pause, as it does at
        /// the hundreds of hertz of analogWrite for a small motor: averaged, the output is its high/low mix behind R / share.
        /// </summary>
        public double Conduction { get; set; } = 1.0;

        /// <summary>
        /// [koprunun-payi] The share of all its time that the output stands at its supply: <see cref="Duty"/> is the share of the time it
        /// conducts. Held by hand it conducts all along.
        /// </summary>
        public double HighShare => ControlNode < 0 && PulseNode < 0 ? _duty : _duty * Conduction;

        /// <summary>
        /// [bipolar] What the switches drop whatever the current (V): a bipolar bridge's saturation (L298N: 1.4 V across its
        /// two transistors, then 1.15 Ω, the datasheet's typical 2.55 V at 1 A and 3.7 V at 2 A). A MOSFET bridge has none.
        /// </summary>
        public double SaturationVoltage { get; set; }

        /// <summary>
        /// [cift-kopru] <see cref="SaturationVoltage"/> is that of one transistor, dropped by the low one as by the high one (or by the diode
        /// beside it): the outputs of a full bridge. Without it the drop is a one-way channel's, the high side's share of the time.
        /// </summary>
        public bool DropsBothWays { get; set; }

        private double _partner, _own, _enable, _pwm;
        private double _enableHigh = double.NaN, _enableLow = double.NaN, _pwmHigh = double.NaN, _pwmLow = double.NaN;
        private bool _awake;   // asleep until its logic supply has come up

        /// <summary>What the bridge's input lets through of the time: nothing without a logic supply.</summary>
        private double Enabled(double alpha, AcceptContext ctx)
        {
            if (LogicNode >= 0)
            {
                LogicSupply = ctx.V(LogicNode, Ground);
                if (_awake && LogicSupply < LogicOff) _wakesAt = ctx.Time + WakeTime;
                _awake = LogicSupply >= (_awake ? LogicOff : LogicOn) && ctx.Time >= _wakesAt - 1e-12;
                if (!_awake) return _enable = 0.0;
            }

            if (EnableNode < 0) return 1.0;
            return _enable += (ShareHigh(_enablePin, EnableNode, ref _enableHigh, ref _enableLow, ctx) - _enable) * alpha;
        }

        /// <summary>
        /// [darbe-payi] What the input reads while the pin that drives it is high, and while it is low (0 … 1, NaN until seen). The share of
        /// the time an input is high is the pin's own duty, not what a filter makes of its edges: filtered over 2 ms, a 1 kHz PWM's share
        /// swung by a tenth of the supply up and down with every pulse, and the motor's current with it, a ripple that is neither the
        /// average's (it has none) nor the real one's.
        /// </summary>
        private double _ownHigh = double.NaN, _ownLow = double.NaN, _partnerHigh = double.NaN, _partnerLow = double.NaN;

        private double ShareHigh(DigitalPin? pin, int node, ref double high, ref double low, AcceptContext ctx)
        {
            double at = ctx.V(node, Ground), level = AnalogMath.Clamp(at / LogicHigh, 0.0, 1.0);
            if (pin?.Drives is not { } up || pin.DrivingAverage)
            {
                // [surucu-mantik] the fast mode's mean of the pulses: they are that much higher, and no higher than high. Half of a 5 V pin's
                // time read as 2.5 of 3.3 V, three quarters of it.
                if (pin != null && pin.DrivingAverage) level = pin.PwmDuty * AnalogMath.Clamp(at / pin.PwmDuty / LogicHigh, 0.0, 1.0);
                high = low = double.NaN;
                return level;
            }

            if (up) high = level;
            else low = level;
            double duty = pin.PwmDuty;
            if (!pin.PwmActive || duty <= 0.0 || duty >= 1.0 || double.IsNaN(high) || double.IsNaN(low)) return level;
            return duty * high + (1.0 - duty) * low;
        }

        /// <summary>
        /// [devre-isi] Which way its current goes through the bipolar switches: out (1), in (−1), or neither (0: the output between
        /// the two, where no transistor or diode conducts). The drop is against the current; taken as for one going out, a
        /// braking motor's got 1.4 V in its favour, and the bridge made power.
        /// </summary>
        private int _side = 1;

        /// <summary>What its bipolar switches drop at the share they are switched at (V), against the current.</summary>
        private double SaturationDrop => DropsBothWays ? SaturationVoltage : _duty * SaturationVoltage;

        private int Side(StampContext ctx)
        {
            double drop = SaturationDrop;
            if (drop <= 0.0 || Failure != FailureMode.None || _gate != Gate.Driven || Conduction <= 1e-9) return 1;
            double i = ctx.Unknown(BranchBase), over = ctx.V(Output) - _duty * ctx.V(Input) - (1.0 - _duty) * ctx.V(Ground);
            return _side switch
            {
                1 => i < 0.0 ? 0 : 1,
                -1 => i > 0.0 ? 0 : -1,
                _ => over < -drop - 1e-9 ? 1 : over > drop + 1e-9 ? -1 : 0
            };
        }

        private double _solvedShare, _solvedDraw;   // [devre-isi] the share of the current from the supply, and the switching draw, it was solved with

        // ---------------------------------------------------------------- [anahtarlama-kaybi] switching loss

        /// <summary>
        /// [anahtarlama-kaybi] The output's rise plus fall time (s), from the data sheet (DRV8833: 180 + 160 ns; TB6612FNG:
        /// 24 + 41 ns; L298: the source current's 0.7 µs rise and 0.2 µs fall). Each PWM period the switch crosses the full
        /// supply while carrying the load current twice, losing ½·V·I·(tr + tf) of energy (hard switching into an inductive
        /// load, its freewheel diode clamping the output); 0 for none.
        /// </summary>
        public double TransitionTime { get; set; }

        /// <summary>
        /// [anahtarlama-kaybi] The PWM frequency (Hz) when no pin drives the input: an ESC's own (BLHeli_S 24 kHz), a flight
        /// controller's (Betaflight's brushed motors 16 kHz), or one commanded through the API. A driver whose input a
        /// microcontroller's PWM pin drives takes that pin's frequency; one fed edges by anything else measures them.
        /// </summary>
        public double SwitchingFrequency { get; set; }

        /// <summary>[anahtarlama-kaybi] The switching loss now (W): ½·V·I·(tr + tf)·f, drawn from the supply and heating the switch.</summary>
        public double SwitchingLoss { get; private set; }

        /// <summary>[anahtarlama-kaybi] The PWM frequency it switches at now (Hz); 0 while it is fully on or off.</summary>
        public double SwitchingFrequencyNow { get; private set; }

        /// <summary>[anahtarlama-kaybi] The power it takes from its supply (W) and the share of it the load gets.</summary>
        public double InputPower { get; private set; }

        public double Efficiency => InputPower > 1e-9 ? Math.Max(0.0, Math.Min(1.0, OutputVoltage * OutputCurrent / InputPower)) : 0.0;

        // ---------------------------------------------------------------- [surucu-koruma] the chip's own protection

        /// <summary>
        /// [surucu-koruma] The current at which the chip limits its switch and then turns the bridge off (A); 0 for a chip that does
        /// not look at its current. DRV8833: 3.3 A (2 at the least), each H-bridge on its own.
        /// </summary>
        public double OverCurrentTrip { get; set; }

        /// <summary>[surucu-koruma] How long a bridge stays off after too much current before it tries again (s). DRV8833: 1.35 ms.</summary>
        public double OverCurrentRetry { get; set; } = 1.35e-3;

        /// <summary>[surucu-koruma] How long the current has to stand at the limit before the bridge is turned off (s). DRV8833: 4 µs.</summary>
        public double OverCurrentDeglitch { get; set; } = 4e-6;

        /// <summary>[surucu-koruma] The junction temperature at which the chip turns all its outputs off (°C); infinite for bare MOSFETs, which burn.</summary>
        public double ShutdownTempC { get; set; } = double.PositiveInfinity;

        /// <summary>[surucu-koruma] How far it cools before it goes on (K). TB6612FNG: 20; DRV8833: 45.</summary>
        public double ShutdownHysteresis { get; set; } = 20.0;

        /// <summary>[surucu-koruma] What the switch's body diode drops while the load's current dies away through it (V).</summary>
        public double BodyDiodeVoltage { get; set; } = 0.7;

        /// <summary>[surucu-koruma] The outputs turned off with this one on too much current: its H-bridge's, itself among them.</summary>
        public AveragedPwmDriver[] Bridge { get; set; } = Array.Empty<AveragedPwmDriver>();

        /// <summary>[surucu-koruma] The outputs of its chip, itself among them: one die, so one that is too hot stops them all.</summary>
        public AveragedPwmDriver[] Chip { get; private set; } = Array.Empty<AveragedPwmDriver>();

        /// <summary>
        /// [tek-yonga] Makes the outputs one chip, given in the order they stand in the circuit: what all of them lose warms the one die, whose
        /// temperature each of them has. The last keeps it, as the others' losses in a step are known once it has its turn.
        /// </summary>
        public static void OnOneDie(AveragedPwmDriver[] outputs, double thermalResistance, double heatCapacity)
        {
            var die = outputs[outputs.Length - 1];
            foreach (var d in outputs)
            {
                d.Chip = outputs;
                d.ThermalResistance = thermalResistance;
                (d.Thermal.ThermalResistance, d.Thermal.ThermalCapacitance) = (thermalResistance, d == die ? heatCapacity : 0.0);
                if (d == die) continue;
                d.Thermal.Driven = true;
                d.Thermal.Follow(() => die.Thermal.TemperatureC);
            }
        }

        /// <summary>[tek-yonga] What warms its die (W): its own loss, or all its chip's.</summary>
        private double DiePower
        {
            get
            {
                if (Chip.Length == 0) return Power;
                double p = 0.0;
                foreach (var d in Chip) p += d.Power;
                return p;
            }
        }

        private enum Gate
        {
            /// <summary>Switched as its input asks.</summary>
            Driven,

            /// <summary>The chip holds the switch at its current limit, for the few microseconds until it turns the bridge off.</summary>
            Limited,

            /// <summary>Off, the load's current still running through a body diode.</summary>
            Freewheeling,

            /// <summary>Off, without current.</summary>
            Open
        }

        private Gate _gate;
        private double _way;   // the current's sign as the switch was limited or turned off
        private double _offUntil = -1, _onAgain = -1, _limitedSince = -1, _lastTrip = double.NegativeInfinity;
        private bool _hot;
        private int _turns;

        /// <summary>[surucu-koruma] The chip has turned this output off: too much current, or too hot.</summary>
        public bool ShutDown => _gate == Gate.Freewheeling || _gate == Gate.Open;

        /// <summary>[surucu-koruma] The chip is off because it is too hot.</summary>
        public bool InThermalShutdown { get; private set; }

        /// <summary>[surucu-koruma] Bridges turned off on too much current since the start.</summary>
        public int CurrentTrips { get; private set; }

        /// <summary>[surucu-koruma] Its bridge has been turned off on too much current within the last tries.</summary>
        public bool InCurrentShutdown { get; private set; }

        /// <summary>
        /// [surucu-koruma] A brushed motor hangs on it, whose current is averaged over the share of the time the bridge conducts
        /// (<see cref="Conduction"/>): the switch then carries that much more while it is on.
        /// </summary>
        internal bool FeedsMotor { get; set; }

        /// <summary>The averaged current at which the switch, while it is on, is at its limit (A).</summary>
        private double Most => FeedsMotor ? OverCurrentTrip * Conduction : OverCurrentTrip;

        /// <summary>[surucu-koruma] The share of the time a load's current has a way through this output: all of it while it dies away in the diodes.</summary>
        internal double CarryingShare => ShutDown ? 1.0 : Conduction;

        private bool Protected => OverCurrentTrip > 0.0 || !double.IsPositiveInfinity(ShutdownTempC);

        public override bool IsNonlinear => Protected || SaturationVoltage > 0.0;

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes) =>
            Fits(ctx).Gate == _gate && Side(ctx) == _side && (_switchDraw <= 0.0 || DrawsWhole(ctx) == _drawsWhole);

        /// <summary>
        /// [zayif-surucu] The supply (V) under which what it takes for switching goes down with its voltage. Taken whole from a supply too
        /// weak for it, it pulled that under nought; there it takes nothing, and so on by turns: no step was short enough.
        /// </summary>
        private const double SwitchesFrom = 1.0;

        private bool _drawsWhole = true;

        private bool DrawsWhole(StampContext ctx) => ctx.V(Input) - ctx.V(Ground) >= SwitchesFrom;

        public override void BeginStep(StepInfo step) => _turns = 0;

        /// <summary>The state the solution at hand asks for, and the current's way in it: a switch within its limit, a diode that conducts one way.</summary>
        private (Gate Gate, double Way) Fits(StampContext ctx)
        {
            if (!Protected || Failure != FailureMode.None) return (_gate, _way);
            double i = ctx.Unknown(BranchBase), v = ctx.V(Output);
            switch (_gate)
            {
                case Gate.Freewheeling:
                    return i * _way < 0.0 ? (Gate.Open, 0.0) : (_gate, _way);
                case Gate.Open:
                    if (v < ctx.V(Ground) - BodyDiodeVoltage - 1e-9) return (Gate.Freewheeling, 1.0);
                    return v > ctx.V(Input) + BodyDiodeVoltage + 1e-9 ? (Gate.Freewheeling, -1.0) : (_gate, _way);
                case Gate.Driven:
                    return OverCurrentTrip > 0.0 && Conduction > 1e-9 && Math.Abs(i) > Most * (1 + 1e-9) ? (Gate.Limited, Math.Sign(i)) : (_gate, _way);
                default:
                    // a limited switch drops more than one fully on would; once it does not, the load no longer asks for that much
                    double on = _duty * ctx.V(Input) - SaturationDrop + (1.0 - _duty) * ctx.V(Ground) - HotResistance / Math.Max(1e-9, Conduction) * i;
                    return (v - on) * _way > 0.0 ? (Gate.Driven, _way) : (_gate, _way);
            }
        }

        /// <summary>Turns the output off: what current it carried goes on through the body diode to the other rail.</summary>
        private void TurnOff(double current)
        {
            if (ShutDown) return;
            _way = Math.Sign(current);
            _gate = Math.Abs(current) > 1e-6 ? Gate.Freewheeling : Gate.Open;
        }

        /// <summary>After a step: too much current turns the bridge off for a while, too much heat the chip until it has cooled.</summary>
        private void Protect(AcceptContext ctx)
        {
            if (Failure != FailureMode.None) return;
            if (_gate != Gate.Limited) _limitedSince = -1;
            else if (_limitedSince < 0) _limitedSince = ctx.Time - ctx.Dt;
            if (_gate == Gate.Limited && ctx.Time >= _limitedSince + OverCurrentDeglitch - 1e-12)
            {
                _limitedSince = -1;
                foreach (var half in Bridge.Length > 0 ? Bridge : new[] { this })
                {
                    half.TurnOff(ctx.Unknown(half.BranchBase));
                    half._offUntil = ctx.Time + OverCurrentRetry;
                }

                CurrentTrips++;
                if (ctx.Time - _lastTrip > 1.0)   // a stalled motor trips it hundreds of times a second: told once
                    ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, EventCodes.DriverCurrentShutdown,
                        $"aşırı akım koruması: {OverCurrentTrip:G3} A'de köprü kapandı, {OverCurrentRetry * 1e3:G3} ms arayla yeniden deniyor",
                        Invariant($"over-current protection: the bridge turned off at {OverCurrentTrip:G3} A and tries again every {OverCurrentRetry * 1e3:G3} ms")));
                _lastTrip = ctx.Time;
                ctx.RequestDiscontinuity();
            }

            InCurrentShutdown = ctx.Time - _lastTrip < 10 * OverCurrentRetry;
            bool hot = _hot ? Thermal.TemperatureC > ShutdownTempC - ShutdownHysteresis : Thermal.TemperatureC >= ShutdownTempC;
            if (hot && !_hot && !Thermal.Driven)   // told by the output that keeps the die's temperature
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, EventCodes.DriverThermalShutdown,
                    $"ısıl kapanma: {Thermal.TemperatureC:F0} °C ({DiePower:F1} W)", Invariant($"thermal shutdown: {Thermal.TemperatureC:F0} °C ({DiePower:F1} W)")));
            _hot = hot;
            InThermalShutdown = hot;
            foreach (var other in Chip) InThermalShutdown |= other._hot;
            if (InThermalShutdown && !ShutDown)
            {
                TurnOff(OutputCurrent);
                ctx.RequestDiscontinuity();
            }
            else if (ShutDown && !InThermalShutdown && ctx.Time >= _offUntil - 1e-12)
            {
                _gate = Gate.Driven;
                _onAgain = ctx.Time;
                ctx.RequestDiscontinuity();
            }
        }

        private AnalogCircuit? _circuit;
        private int _seenDevices = -1;
        private DigitalPin? _pin, _partnerPin, _enablePin, _pwmPin;
        private double _switchDraw;   // the supply current the switching loss takes (A), from the last step
        private bool _edgeHigh;
        private double _lastRise = -1, _edgePeriod;

        public override void Setup(AnalogCircuit circuit) => _circuit = circuit;

        /// <summary>The pins that drive its two inputs, looked for again when the circuit has got other devices.</summary>
        private void FindPins()
        {
            if (_circuit == null || _seenDevices == _circuit.Devices.Count) return;
            _seenDevices = _circuit.Devices.Count;
            _pin = DigitalPin.Driving(_circuit, ControlNode);
            _partnerPin = DigitalPin.Driving(_circuit, PartnerNode);
            _enablePin = DigitalPin.Driving(_circuit, EnableNode);
            _pwmPin = DigitalPin.Driving(_circuit, PwmNode);
        }

        /// <summary>The frequency the switch runs at: its input pin's PWM, else edges seen on the input, else its own.</summary>
        private double SwitchingFrequencyAt(AcceptContext ctx)
        {
            if (Failure != FailureMode.None) return 0.0;
            if (ControlNode >= 0)
            {
                FindPins();
                double f = Math.Max(Math.Max(Pwm(_pin), Pwm(_partnerPin)), Math.Max(Pwm(_enablePin), Pwm(_pwmPin)));
                if (f > 0.0) return f;
                // edges from anything else (a signal generator): their period, forgotten after two periods without one
                double level = ctx.V(ControlNode, Ground) / LogicHigh;
                bool high = _edgeHigh ? level > 0.3 : level > 0.6;
                if (high && !_edgeHigh)
                {
                    if (_lastRise >= 0) _edgePeriod = ctx.Time - _lastRise;
                    _lastRise = ctx.Time;
                }

                _edgeHigh = high;
                return _edgePeriod > 0 && ctx.Time - _lastRise <= 2.0 * _edgePeriod ? 1.0 / _edgePeriod : 0.0;
            }

            return _duty > 1e-6 && _duty < 1.0 - 1e-6 ? SwitchingFrequency : 0.0;
        }

        private static double Pwm(DigitalPin? p) => p != null && p.PwmActive && p.PwmDuty > 0.0 && p.PwmDuty < 1.0 ? p.PwmFrequency : 0.0;

        // ---------------------------------------------------------------- [esc] servo-pulse throttle

        /// <summary>
        /// ESC mode: the duty follows a servo pulse on this node (1000 µs = stop, 2000 µs = full, as
        /// BLHeli / SimonK ESCs read it). The ESC arms only after it has seen low-throttle pulses for
        /// <see cref="ArmTime"/>, and stops the motor when pulses are lost for <see cref="SignalTimeout"/>.
        /// </summary>
        public int PulseNode { get; set; } = -1;

        public double PulseMin { get; set; } = 1.05e-3;
        public double PulseMax { get; set; } = 1.95e-3;
        public double ArmTime { get; set; } = 0.3;
        public double SignalTimeout { get; set; } = 0.25;

        /// <summary>
        /// Current limit (A): above it the ESC pulls its duty back, as BLHeli's start-up power limit
        /// does — a stopped motor is nearly a short (0.1 Ω) and would otherwise draw tens of amps.
        /// 0 = 1.5 × <see cref="CurrentRating"/>.
        /// </summary>
        public double CurrentLimit { get; set; }

        /// <summary>Throttle slew (full scale per second): an ESC ramps, it does not step.</summary>
        public double ThrottleSlew { get; set; } = 25;

        public bool Armed { get; private set; }

        /// <summary>Throttle decoded from the last valid pulse (0..1).</summary>
        public double Throttle { get; private set; }

        public double LastPulseWidth { get; private set; }

        private bool _pulseHigh;
        private double _pulseRise = -1, _lastPulse = -1, _lowSince = -1;

        private DigitalPin? _pulsePin;
        private int _pulseDevices = -1;

        private void DecodePulse(AcceptContext ctx)
        {
            if (_circuit != null && _pulseDevices != _circuit.Devices.Count)
            {
                _pulseDevices = _circuit.Devices.Count;
                _pulsePin = DigitalPin.Driving(_circuit, PulseNode);
            }

            if (_pulsePin?.AveragedPulse is double averaged && averaged > 0.7e-3 && averaged < 2.3e-3)
            {
                PulseAt(ctx, averaged);   // [h13-darbe] the fast mode: its width from the pin that sends it, as if a pulse a step
                FollowThrottle(ctx);
                return;
            }

            double v = ctx.V(PulseNode, Ground);
            bool high = _pulseHigh ? v > 0.8 : v > 1.6;   // 3.3 V and 5 V logic both read
            if (high && !_pulseHigh) _pulseRise = ctx.Time;
            if (!high && _pulseHigh && _pulseRise >= 0)
            {
                double w = ctx.Time - _pulseRise;
                if (w > 0.7e-3 && w < 2.3e-3) PulseAt(ctx, w);
            }

            _pulseHigh = high;
            FollowThrottle(ctx);
        }

        /// <summary>A pulse of <paramref name="w"/> seconds ended now: the throttle it asks for, once armed.</summary>
        private void PulseAt(AcceptContext ctx, double w)
        {
            LastPulseWidth = w;
            _lastPulse = ctx.Time;
            double thr = AnalogMath.Clamp((w - PulseMin) / (PulseMax - PulseMin), 0.0, 1.0);
            if (!Armed)
            {
                // Arming: a run of stop-throttle pulses (no motor start on power-up at half stick).
                if (thr <= 0.0)
                {
                    if (_lowSince < 0) _lowSince = ctx.Time;
                    if (ctx.Time - _lowSince >= ArmTime) Armed = true;
                }
                else _lowSince = -1;
            }

            Throttle = Armed ? thr : 0.0;
        }

        /// <summary>The duty follows the throttle at the ESC's slew, held under its current limit; nothing heard for a while: stop.</summary>
        private void FollowThrottle(AcceptContext ctx)
        {
            if (_lastPulse >= 0 && ctx.Time - _lastPulse >= SignalTimeout - 1e-12) Throttle = 0.0;   // signal lost: failsafe stop
            double step = ThrottleSlew * ctx.Dt;
            double next = _duty + AnalogMath.Clamp(Throttle - _duty, -step, step);
            double limit = CurrentLimit > 0 ? CurrentLimit : 1.5 * CurrentRating;
            double i = Math.Abs(OutputCurrent);
            if (i > limit) next = Math.Min(next, _duty * limit / i);   // current limit: back off in proportion
            Duty = next;
        }

        public override int BranchCount => 1;

        /// <summary>[quiet] The failsafe stop when the pulses stop, and the bridge's next try: a step ends there even while the circuit is at rest.</summary>
        public override double NextBreakpoint(double time)
        {
            if (ShutDown && _offUntil > time) return _offUntil;
            if (LogicNode >= 0 && _wakesAt > time) return _wakesAt;
            if (_limitedSince >= 0 && _limitedSince + OverCurrentDeglitch > time) return _limitedSince + OverCurrentDeglitch;
            if (_onAgain >= 0 && _onAgain + OverCurrentDeglitch > time) return _onAgain + OverCurrentDeglitch;   // a short is there again at once: the first step is no longer than the chip waits
            if (PulseNode < 0 || _lastPulse < 0 || Throttle <= 0.0) return double.PositiveInfinity;
            double t = _lastPulse + SignalTimeout;
            return t > time ? t : double.PositiveInfinity;
        }

        public override void Reset()
        {
            Thermal.Reset(25.0);
            OutputCurrent = OutputVoltage = Power = 0.0;
            SwitchingLoss = SwitchingFrequencyNow = InputPower = _switchDraw = SupplyVoltage = 0.0;
            _edgeHigh = false;
            _lastRise = -1;
            _edgePeriod = 0.0;
            _own = _partner = _enable = _pwm = 0.0;
            _awake = false;
            _wakesAt = double.NegativeInfinity;
            if (Coasts) Conduction = 0.0;   // [bridge] its inputs low at the start: coasting
            Armed = false;
            Throttle = LastPulseWidth = 0.0;
            _pulseHigh = false;
            _pulseRise = _lastPulse = _lowSince = -1;
            if (PulseNode >= 0 || ControlNode >= 0) _duty = 0.0;   // [yeniden-basla] its input's; without one it is what it was told
            _ownHigh = _ownLow = _partnerHigh = _partnerLow = _enableHigh = _enableLow = _pwmHigh = _pwmLow = double.NaN;
            LogicSupply = _way = _solvedShare = _solvedDraw = 0.0;
            Restart();
            CurrentTrips = 0;
        }

        /// <summary>A replacement part: cold, undamaged.</summary>
        public override void Repair()
        {
            base.Repair();
            Thermal.Reset(25.0);
            Restart();
        }

        private void Restart()
        {
            _gate = Gate.Driven;
            _side = 1;
            _drawsWhole = true;
            _rise = 1.0;
            _offUntil = _onAgain = _limitedSince = -1;
            _lastTrip = double.NegativeInfinity;
            _hot = InThermalShutdown = InCurrentShutdown = false;
        }

        /// <summary>The share of the output's current that comes from the supply; the rest comes from ground.</summary>
        private double FromSupply => Failure == FailureMode.Short ? 1.0 : Failure == FailureMode.Open || _gate == Gate.Open ? 0.0
            : _gate == Gate.Freewheeling ? _way > 0.0 ? 0.0 : 1.0 : _duty;   // [surucu-koruma] sent out: up from ground through the low diode; taken in: back to the supply

        public override void Stamp(StampContext ctx)
        {
            int k = BranchBase;
            if (Protected && _turns < 8 && Fits(ctx) is var fits && fits.Gate != _gate)
            {
                _turns++;
                (_gate, _way) = fits;
                ctx.LimitingApplied = true;
            }

            if (_turns < 8 && Side(ctx) is var side && side != _side)
            {
                _turns++;
                _side = side;
                ctx.LimitingApplied = true;
            }

            double d = FromSupply;
            (_solvedShare, _solvedDraw) = (d, 0.0);
            double share = Failure == FailureMode.Short ? 1.0 : CarryingShare;
            if (Failure == FailureMode.Open || Failure != FailureMode.Short && _gate == Gate.Open || share <= 1e-9)   // [bridge] a coasting output conducts nothing
            {
                ctx.AddRowNode(k, Output, 0.0);
                ctx.AddMatrix(k, k, 1.0); // no current
                return;
            }

            // KCL: duty·i leaves IN, (1−duty)·i leaves GND, i enters OUT.
            if (ctx.Row(Input) is var input && input >= 0) ctx.AddMatrix(input, k, d);
            if (ctx.Row(Ground) is var ground && ground >= 0) ctx.AddMatrix(ground, k, 1.0 - d);
            if (ctx.Row(Output) is var output && output >= 0) ctx.AddMatrix(output, k, -1.0);
            if (_gate == Gate.Limited && Failure == FailureMode.None)
            {
                ctx.AddMatrix(k, k, 1.0);
                ctx.AddRhs(k, _way * Most);
                return;
            }

            if (_switchDraw > 0.0)   // [anahtarlama-kaybi] the supply pays for the switching loss
            {
                if (_turns < 8 && DrawsWhole(ctx) != _drawsWhole)
                {
                    _turns++;
                    _drawsWhole = !_drawsWhole;
                    ctx.LimitingApplied = true;
                }

                if (_drawsWhole) ctx.AddCurrent(Input, Ground, _switchDraw);
                else ctx.AddConductance(Input, Ground, _switchDraw / SwitchesFrom);
                _solvedDraw = _switchDraw;
            }

            if (_side == 0)
            {
                ctx.AddMatrix(k, k, 1.0);   // [devre-isi] between its two drops nothing conducts
                return;
            }

            // V(out) = d·(V(in) − Vsat) + (1−d)·V(gnd) − (R / share)·i, i the current it sends out of OUT. [bridge] The switch's
            // resistance stood here with the other sign: the output rose with the current it gave (a 10 Ω load on a 12 V
            // bridge got 15 V through 2 Ω, a TT motor ran 1 % over its no-load speed), and the driver made energy.
            ctx.AddRowNode(k, Output, 1.0);
            ctx.AddRowNode(k, Input, -d);
            ctx.AddRowNode(k, Ground, -(1.0 - d));
            ctx.AddMatrix(k, k, HotResistance / share);
            if (_gate == Gate.Freewheeling && Failure == FailureMode.None) ctx.AddRhs(k, -_way * BodyDiodeVoltage);
            else if (SaturationVoltage > 0 && Failure != FailureMode.Short) ctx.AddRhs(k, -_side * (DropsBothWays ? SaturationVoltage : d * SaturationVoltage));
        }

        public override void Accept(AcceptContext ctx)
        {
            OutputCurrent = ctx.Unknown(BranchBase);
            OutputVoltage = ctx.V(Output, Ground);
            // [devre-isi] what it took from its supply less what its output gave, at the solution: its switch's resistance and
            // saturation (or all that a limited switch or a diode drops) and the switching loss the supply paid for
            double given = ctx.V(Input, Ground), draw = _drawsWhole ? _solvedDraw : _solvedDraw * given / SwitchesFrom;
            Power = (_solvedShare * given - OutputVoltage) * OutputCurrent + given * draw;
            if (PulseNode >= 0 && !ctx.IsDc) DecodePulse(ctx);   // [esc]
            else if (ControlNode >= 0 && PartnerNode >= 0 && !ctx.IsDc)
            {
                // [bridge] this input's and the other's shares high, filtered alike, give this output's high/low/off mix
                double alpha = 1.0 - Math.Exp(-ctx.Dt / ControlTimeConstant);
                FindPins();
                double own = ShareHigh(_pin, ControlNode, ref _ownHigh, ref _ownLow, ctx);
                double other = ShareHigh(_partnerPin, PartnerNode, ref _partnerHigh, ref _partnerLow, ctx);
                _own += (own - _own) * alpha;
                _partner += (other - _partner) * alpha;
                double high = Math.Max(0.0, _own - _partner), share = Math.Max(_own, _partner);
                if (PwmNode >= 0)
                {
                    _pwm += (ShareHigh(_pwmPin, PwmNode, ref _pwmHigh, ref _pwmLow, ctx) - _pwm) * alpha;
                    high *= _pwm;
                }

                Conduction = share * Enabled(alpha, ctx);
                Duty = share > 1e-9 ? high / share : 0.0;
            }
            else if (ControlNode >= 0 && !ctx.IsDc)
            {
                FindPins();
                double target = ShareHigh(_pin, ControlNode, ref _ownHigh, ref _ownLow, ctx);
                double a = 1.0 - Math.Exp(-ctx.Dt / ControlTimeConstant);
                Duty = _duty + (target - _duty) * a;
                Conduction = Enabled(a, ctx);
            }
            else if (ControlNode < 0) Conduction = 1.0;   // commanded through the API: a plain half bridge

            // Conduction loss in the switch (the current flows only while it conducts), a bipolar bridge's saturation, and
            // [anahtarlama-kaybi] the switching loss: twice a period the switch crosses the supply carrying the current it
            // conducts, ½·V·I·(tr + tf) each period, taken from the supply.
            double conducting = Math.Max(1e-9, Conduction);
            double vSupply = SupplyVoltage = Math.Max(0.0, ctx.V(Input, Ground));
            double iSwitched = Math.Abs(OutputCurrent) / conducting;
            SwitchingFrequencyNow = ctx.IsDc || ShutDown ? 0.0 : SwitchingFrequencyAt(ctx);
            // [zayif-surucu] a switch on for less than it takes to turn on and off crosses its supply for no longer than that. A bridge just
            // awake, on for a billionth of the time, was taken to switch the whole of its pulses' current: that pulled a weak supply down,
            // the chip fell asleep, the supply was back, and so on in steps however short.
            _switchDraw = vSupply <= 0.0 ? 0.0 : TransitionTime * SwitchingFrequencyNow > conducting ? 0.5 * Math.Abs(OutputCurrent)
                : 0.5 * iSwitched * TransitionTime * SwitchingFrequencyNow;
            SwitchingLoss = vSupply * Math.Min(1.0, vSupply / SwitchesFrom) * _switchDraw;
            InputPower = vSupply * (_solvedShare * OutputCurrent + draw);   // duty·i leaves the supply, and the switching draw
            if (ctx.IsDc) return;
            Thermal.ThermalResistance = ThermalResistance;
            Thermal.Advance(DiePower, ctx.Dt, ctx.AmbientTempC);
            double rise = Math.Max(0.5, 1.0 + ResistanceTempCo * (Thermal.TemperatureC - 25.0));
            if (Math.Abs(rise - _rise) > 1e-3) _rise = rise;
            if (Protected) Protect(ctx);
            if (!ctx.EnableDamage || IsFailed) return;
            if (Thermal.TemperatureC > (double.IsPositiveInfinity(ShutdownTempC) ? 160.0 : ShutdownTempC + 25.0))
            {
                Fail(FailureMode.Short, EventCodes.DriverOverheated, $"MOSFET aşırı ısındı ({Thermal.TemperatureC:F0} °C) ve kısa devre oldu",
                    Invariant($"MOSFET overheated ({Thermal.TemperatureC:F0} °C) and failed short"), ctx);
            }
            else if (Math.Abs(OutputCurrent) > CurrentRating * 4.0)
            {
                Fail(FailureMode.Short, EventCodes.DriverOvercurrent, $"{Math.Abs(OutputCurrent):F1} A ile sürücü yandı (sınır {CurrentRating:G3} A)",
                    Invariant($"driver burnt out at {Math.Abs(OutputCurrent):F1} A (limit {CurrentRating:G3} A)"), ctx);
            }
            else if (MaxSupply > 0 && vSupply > MaxSupply * 1.15)
            {
                Fail(FailureMode.Short, EventCodes.DriverOvervoltage, $"motor beslemesi {vSupply:F1} V (en çok {MaxSupply:G3} V): köprü kısa devre oldu",
                    Invariant($"motor supply {vSupply:F1} V (at most {MaxSupply:G3} V): the bridge failed short"), ctx);
            }
        }

        protected internal override double HeatNow => Power;   // [devre-isi]

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "DUTY", _duty);
            sink.Write(Id, "I", OutputCurrent);
            sink.Write(Id, "V", OutputVoltage);
            sink.Write(Id, "T", Thermal.TemperatureC);
            sink.Write(Id, "PSW", SwitchingLoss);
            sink.Write(Id, "PLOSS", Power);
            sink.Write(Id, "EFF", Efficiency);
            if (Protected) sink.Write(Id, "SHUTDOWN", ShutDown ? 1 : 0);
            if (PulseNode >= 0)
            {
                sink.Write(Id, "ARMED", Armed ? 1 : 0);
                sink.Write(Id, "PULSE", LastPulseWidth);
            }
        }
    }

    /// <summary>
    /// HC-SR04 ultrasonic ranger: a ≥10 µs pulse on TRIG starts a measurement;
    /// about 450 µs later ECHO goes high for 2·d / c (38 ms when nothing echoes), c the speed of sound in the air at
    /// <see cref="AirTemperatureC"/>: 331 m/s at 0 °C, 343 at 20 °C, 355 at 40 °C, so a sketch that divides by 58 µs/cm
    /// reads 3 % short on a cold morning and long on a hot day, as the real sensor does.
    /// The distance and the air's temperature come from the world simulation.
    /// </summary>
    public sealed class UltrasonicSensor : AnalogDevice
    {
        private bool _trigHigh;
        private double _trigRise = -1;
        private double _echoStart = -1, _echoEnd = -1;
        private bool _echoHigh;
        private double _lastAccept;
        private double _vcc, _vEcho, _vTrig;   // [cf-enerji-defteri] its pins' voltages, for what it dissipates

        public UltrasonicSensor(string id, int vcc, int trig, int echo, int ground) : base(id)
        {
            Vcc = vcc;
            Trig = trig;
            Echo = echo;
            Ground = ground;
        }

        public int Vcc { get; }
        public int Trig { get; }
        public int Echo { get; }
        public int Ground { get; }

        /// <summary>[air] Temperature of the air the pulse crosses (°C, set by the world); NaN: the circuit's room.</summary>
        public double AirTemperatureC { get; set; } = double.NaN;

        /// <summary>
        /// [sensorspec] Spread (1σ, m) of the distance the echo times: its receiver's threshold catches the returning burst a
        /// cycle early or late and the target's surface is not one plane — the "3 mm" an HC-SR04 sheet quotes.
        /// </summary>
        public double RangeNoise { get; set; } = 0.0015;

        private Random? _jitter;
        private int _noiseSeed;

        /// <summary>[tohum] The run's seed: another seed, other readings; 0 keeps the part's own.</summary>
        public int NoiseSeed
        {
            get => _noiseSeed;
            set
            {
                _noiseSeed = value;
                _jitter = null;
            }
        }

        /// <summary>Distance to the nearest reflector in metres (set by the world).</summary>
        public double Distance { get; set; } = 4.5;

        public double MaxRange { get; set; } = 4.0;
        public double MinRange { get; set; } = 0.02;
        public bool EchoHigh => _echoHigh;
        public double LastPulseWidth { get; private set; }

        public override void Reset()
        {
            _trigHigh = _echoHigh = false;
            _trigRise = _echoStart = _echoEnd = -1;
            _lastAccept = 0;
        }

        public override void Stamp(StampContext ctx)
        {
            ctx.AddConductance(Vcc, Ground, 0.015 / 5.0);
            ctx.AddConductance(Trig, Ground, 1e-5);
            if (_echoHigh) ctx.AddConductance(Vcc, Echo, 1.0 / 50.0);
            else ctx.AddConductance(Echo, Ground, 1.0 / 50.0);
        }

        public override void Accept(AcceptContext ctx)
        {
            double t = ctx.Time;
            _vcc = ctx.V(Vcc, Ground);
            _vEcho = ctx.V(Echo, Ground);
            _vTrig = ctx.V(Trig, Ground);
            bool powered = _vcc > 4.0;
            bool trig = powered && ctx.V(Trig, Ground) > 2.0;
            // The pulse rose somewhere since the last accepted point: its width runs from there, so a 10 µs TRIG counts
            // whatever steps the solver took through it (from the first high point, a short first low step lost the edge).
            if (trig && !_trigHigh) _trigRise = _lastAccept;
            if (!trig && _trigHigh && _trigRise >= 0 && t - _trigRise >= 9e-6 && _echoStart < 0 && !_echoHigh)
            {
                double d = Distance;
                if (RangeNoise > 0 && d >= MinRange && d <= MaxRange)
                {
                    _jitter ??= new Random(unchecked(StableSeed(Id) ^ (_noiseSeed * 1000003)));
                    double u1 = 1.0 - _jitter.NextDouble(), u2 = _jitter.NextDouble();
                    d += RangeNoise * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
                }

                double width = d >= MinRange && d <= MaxRange ? 2.0 * d / RobotTwin.CoreSim.Sdk.Atmosphere.SpeedOfSound(double.IsNaN(AirTemperatureC) ? ctx.AmbientTempC : AirTemperatureC) : 0.038;
                _echoStart = t + 450e-6;
                _echoEnd = _echoStart + width;
                LastPulseWidth = width;
            }

            _trigHigh = trig;
            _lastAccept = t;
            if (!_echoHigh && _echoStart >= 0 && t >= _echoStart - 1e-12)
            {
                _echoHigh = true;
                PendingDiscontinuity = true;
            }
            else if (_echoHigh && t >= _echoEnd - 1e-12)
            {
                _echoHigh = false;
                _echoStart = _echoEnd = -1;
                PendingDiscontinuity = true;
            }
        }

        /// <summary>A seed from the part's name, the same every run (a run repeats exactly).</summary>
        private static int StableSeed(string id)
        {
            unchecked
            {
                int h = 17;
                foreach (char c in id) h = h * 31 + c;
                return h;
            }
        }

        public override double NextBreakpoint(double time)
        {
            if (!_echoHigh && _echoStart > time) return _echoStart;
            if (_echoHigh && _echoEnd > time) return _echoEnd;
            return double.PositiveInfinity;
        }

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "DIST", Distance);
            sink.Write(Id, "ECHO", _echoHigh ? 1 : 0);
            // [cf-enerji-defteri] what it draws becomes its heat (the ultrasound's few milliwatts with it): its 15 mA, its
            // ECHO output's 50 ohm and its TRIG input; the ledger found its 75 mW going nowhere
            double echo = _echoHigh ? (_vcc - _vEcho) * (_vcc - _vEcho) : _vEcho * _vEcho;
            sink.Write(Id, "P", 0.015 / 5.0 * _vcc * _vcc + echo / 50.0 + 1e-5 * _vTrig * _vTrig);
        }
    }
}
