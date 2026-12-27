using System;
using System.Collections.Generic;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [stepper] A two-phase hybrid stepper motor (NEMA 17 and the like): two windings (R, L), a rotor of
    /// <see cref="RotorTeeth"/> teeth (50: 200 full steps a turn, 1.8°). Each winding's back-EMF and torque follow the rotor's
    /// electrical angle Nθ: e_A = −K·ω·sin Nθ, e_B = K·ω·cos Nθ, T = K·(−i_A·sin Nθ + i_B·cos Nθ), so the power that goes in
    /// as e·i comes out as T·ω. The magnets' detent torque pulls it to the nearest of 4N positions with no current. It loses
    /// steps when its load or the step rate asks more than the current can give, as a real one does.
    /// </summary>
    public sealed partial class StepperMotor : AnalogDevice
    {
        private double _ia, _ib, _w, _wDot, _va, _vb;
        private double _reqA, _veqA, _reqB, _veqB, _alpha, _wHist, _sin, _cos;

        // [stepper] The step's start: the angle and speed it leaves from, and dθ/dω of its end angle (h/2 trapezoidal, h
        // backward Euler, 0 in the operating point), so the torque, the back-EMF and the friction are taken at the angle and
        // speed the step ends on, inside the Newton solve.
        private double _theta0, _w0, _beta;
        private bool _trap;

        public override bool IsNonlinear => true;

        public StepperMotor(string id, int a1, int a2, int b1, int b2) : base(id)
        {
            A1 = a1;
            A2 = a2;
            B1 = b1;
            B2 = b2;
        }

        public int A1 { get; }
        public int A2 { get; }
        public int B1 { get; }
        public int B2 { get; }

        /// <summary>Winding resistance per phase (Ω, at 25 °C) and inductance (H).</summary>
        public double Resistance { get; set; } = 1.5;

        public double Inductance { get; set; } = 2.8e-3;

        /// <summary>Torque constant per phase (N·m/A) = back-EMF constant (V·s/rad).</summary>
        public double TorqueConstant { get; set; } = 0.166;

        /// <summary>Rotor teeth: 50 for 200 steps a turn.</summary>
        public int RotorTeeth { get; set; } = 50;

        /// <summary>Peak detent (cogging) torque with no current (N·m).</summary>
        public double DetentTorque { get; set; } = 0.02;

        /// <summary>Rotor inertia (kg·m²).</summary>
        public double Inertia { get; set; } = 5.4e-6;

        public double ViscousFriction { get; set; } = 2e-5;

        public double CoulombFriction { get; set; } = 0.005;

        /// <summary>Torque the mechanism puts on the shaft, opposing positive rotation when positive (N·m).</summary>
        public double LoadTorque { get; set; }

        /// <summary>Inertia the shaft drives (kg·m²).</summary>
        public double LoadInertia { get; set; }

        public double MaxWindingTempC { get; set; } = 130.0;

        /// <summary>[sinir-adim] The current a phase is wound for, with both on for as long as one likes (A). 0: not told.</summary>
        public double RatedCurrent { get; set; }

        /// <summary>[sinir-adim] What each phase would carry to warm the motor as the two do now (A).</summary>
        public double PhaseCurrent => Math.Sqrt(0.5 * (_ia * _ia + _ib * _ib));

        public ThermalState Thermal { get; } = new ThermalState(8.0, 120.0);

        public double CopperTempCo { get; set; } = 0.00393;

        public double HotResistance => Resistance * Math.Max(0.5, 1.0 + CopperTempCo * (Thermal.TemperatureC - 25.0));

        /// <summary>Shaft angle (rad) and speed (rad/s).</summary>
        public double Angle { get; private set; }

        public double AngularVelocity => _w;

        /// <summary>[devre-isi] Its windings' field and, turning by itself, its rotor's motion.</summary>
        internal override double Stored => 0.5 * Inductance * (_ia * _ia + _ib * _ib) + (MechanicallyDriven ? 0.0 : 0.5 * TotalInertia * _w * _w);

        public double Rpm => _w * 60.0 / (2.0 * Math.PI);

        public double CurrentA => _ia;

        public double CurrentB => _ib;

        /// <summary>The electromagnetic torque on the rotor right now (N·m).</summary>
        public double Torque { get; private set; }

        /// <summary>[adim-durma] What its bearings' dry and viscous friction turned to heat over the last step (W); none when the physics turns the shaft.</summary>
        public double FrictionLoss { get; private set; }

        /// <summary>Full steps the shaft has turned from where it started (1.8° each for 50 teeth).</summary>
        public double FullSteps => Angle * 2 * RotorTeeth / Math.PI;

        /// <summary>
        /// [adim-kaybi] How many full steps its shaft stands behind (+) or ahead (−) of where its windings' field asked it to be, in
        /// the fours of a tooth: thrown over the top of the magnets' pull it falls to the next tooth's place and stays wrong by it.
        /// </summary>
        public int LostSteps => 4 * _teeth;

        /// <summary>[adim-kaybi] All the steps it has slipped in this run, either way.</summary>
        public int SlippedSteps { get; private set; }

        private double _lag;              // how far the field is ahead of the rotor (electrical rad, its whole turns kept)
        private double _from;             // what is taken off the driver's angle for that: the whole turns between the two when it took hold
        private int _teeth;               // the whole turns of it the rotor has given up
        private bool _follows;            // its windings are driven: there is a field to follow
        private double _slippedAt = double.NegativeInfinity;

        private AnalogCircuit? _circuit;
        private bool _sought;             // looked for its driver since its current began
        private StepperDriver? _driver;   // the chip whose outputs its leads come from; none: transistors, a relay, a bench
        private double _home;             // the field's angle at the driver's own angle 0, and which way it turns with it
        private int _way;

        public override void Setup(AnalogCircuit circuit) => _circuit = circuit;

        /// <summary>
        /// [adim-kaybi] Counts the teeth its rotor lets go by: the angle its field was asked to be at less the rotor's. The angle is its
        /// driver's own count, or, where no such chip drives it, that of its windings' currents. (Not theirs where there is a driver: a shaft
        /// dragged faster than its supply can hold makes currents of its own, and they turn with it.)
        /// </summary>
        private void CountSlips(AcceptContext ctx)
        {
            if (_ia * _ia + _ib * _ib < 2.5e-5 && !(_driver?.Enabled ?? false))
            {
                _follows = _sought = false;   // (5 mA: switched off; what turns its shaft now is not a step lost)
                _driver = null;
                return;
            }

            if (!_sought)
            {
                _sought = true;
                _driver = StepperDriver.Of(_circuit, this, out _home, out _way);
            }

            double lag;
            if (_driver != null)
            {
                if (!_driver.Enabled || _driver.IsFailed)
                {
                    _follows = false;
                    return;
                }

                lag = _home + _way * _driver.FieldAt(ctx.Time) - RotorTeeth * Angle;
                if (!_follows) _from = 2 * Math.PI * (Math.Round(lag / (2 * Math.PI)) - _teeth);
                lag -= _from;
            }
            else
            {
                double from = _follows ? _lag : 2 * Math.PI * _teeth;
                lag = from + Math.IEEERemainder(Math.Atan2(_ib, _ia) - RotorTeeth * Angle - from, 2 * Math.PI);
            }

            _lag = lag;
            _follows = true;
            if (Math.Abs(lag - 2 * Math.PI * _teeth) < 1.1 * Math.PI) return;   // (over the top by a little it may still swing back)
            int teeth = (int)Math.Round(lag / (2 * Math.PI));
            SlippedSteps += 4 * Math.Abs(teeth - _teeth);
            _teeth = teeth;
            if (ctx.Time - _slippedAt > 0.5)   // told as it begins: a stalled motor slips hundreds of times a second
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.StepsLost, "adım kaçırdı: rotoru sargılarının alanını izleyemedi", "lost steps: its rotor could not follow its windings' field"));
            _slippedAt = ctx.Time;
        }

        /// <summary>
        /// [stepper] In a world the rotor is a physics body: its angle and speed come from there (<see cref="Drive"/>, or
        /// <see cref="Follow"/> where it <see cref="Swings"/>), the torque this model computes goes to it, and the shaft's inertia,
        /// friction and load are the physics' own.
        /// </summary>
        public bool MechanicallyDriven
        {
            get => _driven;
            set
            {
                if (_driven == value) return;
                _driven = value;
                StatesChanged();
            }
        }

        private bool _driven;

        /// <summary>[surulen-motor] Its leads are off the circuit: its shaft is turned from outside, by none of its windings' currents.</summary>
        public bool Unplugged
        {
            get => _unplugged;
            set
            {
                if (_unplugged != value) PendingDiscontinuity = true;
                _unplugged = value;
            }
        }

        private bool _unplugged;

        /// <summary>The physics rotor's angle (rad) and speed (rad/s): it turns on at that speed until it is told another.</summary>
        public void Drive(double angle, double speed)
        {
            Swings = false;
            To(angle, speed);
        }

        private void To(double angle, double speed)
        {
            double s = Math.Sin(RotorTeeth * angle), c = Math.Cos(RotorTeeth * angle);
            // [verilen-hiz] the windings' own voltages where the back-EMF is another from here on (the driver's stands): the trapezoidal rule
            // took the next step's half from the old one, and the driver's outputs swung about it at every hand-over
            double da = TorqueConstant * (s * speed - _sin * _w), db = TorqueConstant * (c * speed - _cos * _w);
            _va += da;
            _vb -= db;
            if (Math.Abs(da) > 0.02 || Math.Abs(db) > 0.02) PendingDiscontinuity = true;   // the currents' slopes break there
            _sin = s;
            _cos = c;
            Angle = angle;
            _w = speed;
            _wDot = 0;
        }

        /// <summary>The magnets' pull at an angle with no current (N·m): toward the nearest of 4N rest positions.</summary>
        public double DetentAt(double angle) => -DetentTorque * Math.Sin(4 * RotorTeeth * angle);

        public override int BranchCount => 3;
        public override bool IntegratesInBranches => true;   // [durum-hata] its windings' currents and its rotor's speed
        public override bool Integrates(int branch) => branch < 2 || !MechanicallyDriven;   // [verilen-hiz] a speed given every half millisecond had thousands of steps a second taken again

        /// <summary>Its speed is given for the whole of a step.</summary>
        private bool Given => MechanicallyDriven && !Swings;

        private double TotalInertia => Inertia + LoadInertia;

        /// <summary>[darbe-ses] Its phases' currents squared, together (A²), over the last milliseconds: its noise goes by them.</summary>
        internal double MeanSquareAmperes { get; private set; }

        public override void Reset()
        {
            _ia = _ib = _w = _wDot = _va = _vb = MeanSquareAmperes = 0;
            _unplugged = false;
            ForgetShaft();
            Angle = 0;
            _lag = _from = 0;
            _teeth = SlippedSteps = 0;
            _follows = _sought = false;
            _driver = null;
            _slippedAt = double.NegativeInfinity;
            Torque = 0;
            FrictionLoss = 0;
            Thermal.Reset(25.0);
        }

        public override void Repair()
        {
            base.Repair();
            Thermal.Reset(25.0);
        }

        public override void BeginStep(StepInfo step)
        {
            // The angle is implicit: a rotor held at 1.7 A rings near 300 Hz (ω·h ≈ 2 at a 1 ms step), and its angle fixed at
            // the step's predicted middle put energy in every cycle; it rang at ±300 rpm for ever while holding still, and
            // the windings' back-EMF pumped a bench supply (which cannot sink) off its regulation. The dry friction is
            // implicit too (Stamp): taken explicitly it flipped every step.
            _theta0 = Angle;
            _w0 = _w;
            _beta = step.IsDc ? 0 : step.Trapezoidal ? 0.5 * step.Dt : step.Dt;
            _trap = !step.IsDc && step.Trapezoidal;
            double e = RotorTeeth * Angle;
            _sin = Math.Sin(e);
            _cos = Math.Cos(e);
            if (step.IsDc)
            {
                _reqA = _reqB = _veqA = _veqB = _alpha = _wHist = 0;
            }
            else if (step.Trapezoidal)
            {
                _reqA = _reqB = 2.0 * Inductance / step.Dt;
                _veqA = -_reqA * _ia - _va;
                _veqB = -_reqB * _ib - _vb;
                _alpha = 2.0 / step.Dt;
                _wHist = TotalInertia * (_alpha * _w + _wDot);
            }
            else
            {
                _reqA = _reqB = Inductance / step.Dt;
                _veqA = -_reqA * _ia;
                _veqB = -_reqB * _ib;
                _alpha = 1.0 / step.Dt;
                _wHist = TotalInertia * _alpha * _w;
            }
        }

        /// <summary>The step's end angle for a speed ω at its end (trapezoidal: the mean speed; backward Euler: the end's).</summary>
        private double EndAngle(double w) => _theta0 + _beta * (w + (_trap ? _w0 : 0));

        public override void Stamp(StampContext ctx)
        {
            int ka = BranchBase, kb = BranchBase + 1, kw = BranchBase + 2;
            double k = TorqueConstant, r = HotResistance, n = RotorTeeth;
            // The Newton iterate: the angle, speed and currents the step is being solved at.
            double ws = Given ? (ctx.IsDc ? 0.0 : _w) : ctx.IsDc ? 0.0 : ctx.Unknown(kw);
            double e = n * EndAngle(ws), de = n * (Given ? 0 : _beta);
            double s = Math.Sin(e), c = Math.Cos(e);
            (_lineAt, _slides, _lineA, _slopeA, _lineB, _slopeB) = (ws, 0, 0, 0, 0, 0);
            ctx.AddBranchCurrent(A1, A2, ka);
            ctx.AddBranchCurrent(B1, B2, kb);
            if (Failure == FailureMode.Open || _unplugged)
            {
                ctx.AddMatrix(ka, ka, 1.0);
                ctx.AddMatrix(kb, kb, 1.0);
            }
            else
            {
                // V(A1) − V(A2) − (R + Req)·i_A + K·sin(Nθ(ω))·ω = Veq, linearised in ω about the iterate
                double ga = k * s * ws, dga = k * s + k * c * de * ws;
                ctx.AddRowNode(ka, A1, 1.0);
                ctx.AddRowNode(ka, A2, -1.0);
                ctx.AddMatrix(ka, ka, -(r + _settles + _reqA));
                ctx.AddMatrix(ka, kw, dga);
                ctx.AddRhs(ka, _veqA - ga + dga * ws);
                // e_B = K·cos(Nθ)·ω: the row carries −K·cos(Nθ(ω))·ω
                double gb = -k * c * ws, dgb = -k * c + k * s * de * ws;
                ctx.AddRowNode(kb, B1, 1.0);
                ctx.AddRowNode(kb, B2, -1.0);
                ctx.AddMatrix(kb, kb, -(r + _settles + _reqB));
                ctx.AddMatrix(kb, kw, dgb);
                ctx.AddRhs(kb, _veqB - gb + dgb * ws);
                (_lineA, _slopeA, _lineB, _slopeB) = (ga, dga, gb, dgb);
            }

            if (Given)
            {
                // The physics turns the shaft: ω is what it says.
                ctx.AddMatrix(kw, kw, 1.0);
                ctx.AddRhs(kw, ctx.IsDc ? 0.0 : _w);
                return;
            }

            if (ctx.IsDc)
            {
                // At rest in the operating point.
                ctx.AddMatrix(kw, kw, 1.0);
                return;
            }

            double ias = ctx.Unknown(ka), ibs = ctx.Unknown(kb);   // (not looked at where the bodies turn the shaft: one solve is exact there)
            // f = (J·α + b)·ω − K·(−sin·i_A + cos·i_B) + T_d·sin(4Nθ) = J·history − load − friction, each term at the step's
            // end angle and speed, linearised about the iterate
            double f = (TotalInertia * _alpha + Drags) * ws - k * (-ias * s + ibs * c) + DetentTorque * Math.Sin(4 * e);
            double dfw = TotalInertia * _alpha + Drags - k * (-ias * c - ibs * s) * de + 4 * DetentTorque * Math.Cos(4 * e) * de;
            // [adim-durma] Dry friction is whatever leaves the rotor standing at the step's end, up to T_c; past that it slides
            // against all of it. As a curve through zero (T_c·tanh(ω/0.05)) it held nothing: a motor without current crept under
            // a load its magnets and its bearings hold, over the magnets' top, and ran away.
            double stops = _wHist - LoadTorque - f + dfw * ws;
            if (Math.Abs(stops) <= CoulombFriction)
            {
                ctx.AddMatrix(kw, kw, 1.0);
                ctx.AddMatrix(kw, ka, 0.0);
                ctx.AddMatrix(kw, kb, 0.0);
                return;
            }

            _slides = Math.Sign(stops);
            double dfa = k * s, dfb = -k * c;
            ctx.AddMatrix(kw, kw, dfw);
            ctx.AddMatrix(kw, ka, dfa);
            ctx.AddMatrix(kw, kb, dfb);
            ctx.AddRhs(kw, stops - Math.Sign(stops) * CoulombFriction + dfa * ias + dfb * ibs);
        }

        private double _lineAt, _lineA, _slopeA, _lineB, _slopeB;   // [ilk-tur] the lines its windings' voltages were last stamped as: at that speed, their value and slope
        private int _slides;                                        // and the way its friction was against: 0 with the rotor standing

        internal override bool TellsIfHeld => true;

        /// <summary>
        /// [ilk-tur] Its equations bend with the angle alone, and an angle hardly changes by what a solve moves the speed: what the windings give and what
        /// turns the rotor at the solution itself, against the lines they were solved as. Judged by how far the currents went, a turning motor took every
        /// step twice, though its currents enter as straight as a resistor's.
        /// </summary>
        internal override bool Held(StampContext ctx, double relative, double volts, double amperes)
        {
            if (Given || ctx.IsDc) return true;
            double w = ctx.Unknown(BranchBase + 2), k = TorqueConstant, e = RotorTeeth * EndAngle(w), s = Math.Sin(e), c = Math.Cos(e);
            if (Failure != FailureMode.Open && !_unplugged)
            {
                double most = volts + relative * Math.Abs(k * w);
                if (!(Math.Abs(k * s * w - _lineA - _slopeA * (w - _lineAt)) <= most && Math.Abs(-k * c * w - _lineB - _slopeB * (w - _lineAt)) <= most)) return false;
            }

            double ia = ctx.Unknown(BranchBase), ib = ctx.Unknown(BranchBase + 1), swift = TotalInertia * _alpha + Drags;
            double turns = _wHist - LoadTorque - swift * w + k * (-ia * s + ib * c) - DetentTorque * Math.Sin(4 * e);   // what is left for the friction
            if (_slides == 0) return Math.Abs(turns) <= CoulombFriction;
            return Math.Abs(turns - _slides * CoulombFriction) <= swift * (amperes + relative * Math.Abs(w)) && w * _slides >= 0;
        }

        public override void Accept(AcceptContext ctx)
        {
            double ia = ctx.Unknown(BranchBase), ib = ctx.Unknown(BranchBase + 1), w = ctx.Unknown(BranchBase + 2);
            double k = TorqueConstant, r = HotResistance;
            if (ctx.IsDc) w = 0;
            // the end angle as the step solved it (a shaft the physics turns: its mean speed over the step)
            double was = _w, pulled = Torque;
            Angle = ctx.IsDc ? Angle : Given ? Angle + 0.5 * (w + _w) * ctx.Dt : EndAngle(w);
            double e = RotorTeeth * Angle;
            _sin = Math.Sin(e);
            _cos = Math.Cos(e);
            double torque = k * (-ia * _sin + ib * _cos);
            // the friction the step was solved with (all of it while it slides, what it took to stand at rest)
            double rubs = ctx.IsDc || Given ? 0 : _wHist - LoadTorque - (TotalInertia * _alpha + Drags) * w + torque - DetentTorque * Math.Sin(4 * e);
            rubs = Math.Max(-CoulombFriction, Math.Min(CoulombFriction, rubs));
            FrictionLoss = ctx.IsDc || MechanicallyDriven ? 0 : Math.Abs(rubs * 0.5 * (w + _w)) + ViscousFriction * w * w;
            if (ctx.IsDc)
            {
                _wDot = 0;
                _va = _vb = 0;
            }
            else
            {
                // (at rest the stop's own deceleration is over)
                _wDot = Given || w == 0 || !(TotalInertia > 0) ? 0 : (torque - Drags * w - rubs - LoadTorque - DetentTorque * Math.Sin(4 * e)) / TotalInertia;
                // The inductances' voltages, for the trapezoidal history.
                _va = ctx.V(A1, A2) - (r + _settles) * ia + k * _sin * w;
                _vb = ctx.V(B1, B2) - (r + _settles) * ib - k * _cos * w;
            }

            _taken = ctx.V(A1, A2) * ia + ctx.V(B1, B2) * ib;
            double wasA = _ia, wasB = _ib;
            _ia = ia;
            _ib = ib;
            _w = w;
            Torque = torque;
            MeanSquareAmperes = ctx.IsDc ? ia * ia + ib * ib : HeardNoise.Over(MeanSquareAmperes, ia * ia + ib * ib, ctx.Dt);
            if (ctx.IsDc) return;
            if (Swings) Swung(wasA, wasB, was, pulled, ctx.Dt);
            CountSlips(ctx);
            Thermal.Advance((ia * ia + ib * ib) * r + FrictionLoss, ctx.Dt, ctx.AmbientTempC);
            if (ctx.EnableDamage && !IsFailed && Thermal.TemperatureC > MaxWindingTempC)
                Fail(FailureMode.Open, EventCodes.StepperWindingBurnt, $"sargı {Thermal.TemperatureC:F0} °C'de yandı ({Math.Max(Math.Abs(ia), Math.Abs(ib)):F2} A)",
                    Invariant($"winding burnt out at {Thermal.TemperatureC:F0} °C ({Math.Max(Math.Abs(ia), Math.Abs(ib)):F2} A)"), ctx);
        }

        protected internal override double HeatNow => (_ia * _ia + _ib * _ib) * HotResistance + FrictionLoss;

        private double _taken;   // W

        internal override double TakenNow => _taken;   // [devre-enerjisi]

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "IA", _ia);
            sink.Write(Id, "IB", _ib);
            sink.Write(Id, "RPM", Rpm);
            sink.Write(Id, "ANGLE", Angle);
            sink.Write(Id, "STEPS", FullSteps);
            sink.Write(Id, "LOST", LostSteps);
            sink.Write(Id, "TORQUE", Torque);
            sink.Write(Id, "T", Thermal.TemperatureC);
            // [cf-enerji-defteri] its windings' copper and, turning itself, its bearings' friction: what heats it (the
            // world's physics takes the friction when it turns the shaft)
            sink.Write(Id, "PLOSS", (_ia * _ia + _ib * _ib) * HotResistance + FrictionLoss);
        }
    }

    /// <summary>[stepper] The stepper driver chips modelled: their microstep tables, logic levels and limits differ.</summary>
    public enum StepperChip
    {
        /// <summary>Allegro A4988: MS1–MS3 to 1/16, logic at 0.7·VDD, VMOT 8–35 V, shutdown at 165 °C.</summary>
        A4988,

        /// <summary>TI DRV8825: M0–M2 to 1/32, its own 3.3 V logic (2.2 V high), VMOT 8.2–45 V, shutdown at 150 °C.</summary>
        Drv8825,

        /// <summary>
        /// Trinamic TMC2209 standalone: MS1/MS2 pick 1/8, 1/16, 1/32 or 1/64, each interpolated to 1/256 between STEP edges
        /// (MicroPlyer); VM 4.75–29 V; shutdown at 150 °C. Its current is regulated as in spreadCycle.
        /// </summary>
        Tmc2209
    }

    /// <summary>[surucu-kilidi] What an output of a stepper driver is shorted to.</summary>
    public enum OutputShort
    {
        None,
        ToGround,
        ToSupply,

        /// <summary>To the other output of its phase, where a winding should be.</summary>
        AcrossPhase
    }

    /// <summary>
    /// [stepper] A stepper driver on its carrier (A4988, DRV8825, TMC2209): the translator counts rising edges on STEP (in
    /// the direction DIR gives) at the resolution its microstep pins set, and drives each phase's current to the sine and
    /// cosine of that position times the current limit, through an H-bridge fed from VMOT. The current regulation is the
    /// chopper's average: it holds the current while the supply can, and runs out of voltage when the winding's back-EMF and
    /// inductance ask more, so the torque falls with speed as it does on the bench. EN high, SLEEP or RESET low, VMOT under
    /// the chip's minimum or a hot chip turn the bridges off, [surucu-kilidi] and a shorted output until the chip is reset.
    /// </summary>
    public sealed class StepperDriver : AnalogDevice
    {
        /// <summary>Positions in 1/256 of a full step: every chip's resolution divides it.</summary>
        public const int Resolution = 256;

        private readonly int[] _out1, _out2;
        private readonly double[] _i = new double[2], _u = new double[2], _ff = new double[2], _target = new double[2];
        private double _loss;   // [cf-enerji-defteri] all it turns into heat (W)
        private readonly int[] _mode = new int[2];   // 0 regulating, ±1 bridge full on
        private readonly int[] _decay = new int[2];   // switched off with current flowing: ∓1 while the body diodes return it to VMOT
        // [sifira-inis] when each winding's current, carried down by the diodes, reaches zero (∞: not on its way there)
        private readonly double[] _zeroAt = { double.PositiveInfinity, double.PositiveInfinity }, _heldAt = { double.PositiveInfinity, double.PositiveInfinity };
        private bool _stepHigh, _hot;
        private double _vdd, _vmot, _edgeTime = double.NaN, _interval, _from;

        public StepperDriver(string id, StepperChip chip, int vmot, int gnd, int out1A, int out1B, int out2A, int out2B, int vdd, int step, int dir, int enable, int ms1, int ms2, int ms3, int sleep, int reset) : base(id)
        {
            Chip = chip;
            Vmot = vmot;
            Gnd = gnd;
            _out1 = new[] { out1A, out1B };
            _out2 = new[] { out2A, out2B };
            Vdd = vdd;
            Step = step;
            Dir = dir;
            Enable = enable;
            Ms1 = ms1;
            Ms2 = ms2;
            Ms3 = ms3;
            Sleep = sleep;
            ResetPin = reset;
            OnResistance = chip switch { StepperChip.Drv8825 => 0.4, StepperChip.Tmc2209 => 0.34, _ => 0.55 };
        }

        public StepperChip Chip { get; }
        public int Vmot { get; }
        public int Gnd { get; }

        /// <summary>The logic supply pin; −1 when the chip makes its own (DRV8825).</summary>
        public int Vdd { get; }

        public int Step { get; }
        public int Dir { get; }
        public int Enable { get; }
        public int Ms1 { get; }
        public int Ms2 { get; }
        public int Ms3 { get; }
        public int Sleep { get; }
        public int ResetPin { get; }

        /// <summary>
        /// [flt-cikisi] Its fault output, −1 when the chip has none: an open drain that goes low while it holds its bridges off for being too
        /// hot. The carrier has 1.5 kΩ in series with it and 10 kΩ from it to SLP, so it is high only while SLP is held high.
        /// </summary>
        public int Fault { get; set; } = -1;

        private double FaultSink => (_hot || Latched) && !IsFailed ? 1 / 1500.0 : 1e-9;

        /// <summary>The current limit (A, the peak of each phase's sine), as the carrier's Vref sets it.</summary>
        public double CurrentLimit { get; set; } = 1.0;

        /// <summary>The bridge's on-resistance, high side plus low side (Ω).</summary>
        public double OnResistance { get; set; }

        /// <summary>What a switched-off output pair shows a winding once the diodes stop (Ω).</summary>
        public double OffResistance { get; set; } = 1000.0;

        /// <summary>The averaged regulator's gain (V/A) and its integral time (s): about a chopper's settling.</summary>
        public double Gain { get; set; } = 100.0;

        public double IntegralTime { get; set; } = 2e-3;

        public double ThermalResistance { get; set; } = 40.0;

        public ThermalState Thermal { get; } = new ThermalState(40.0, 0.4);

        /// <summary>The translator's position in 1/256 of a full step (45° electrical at home).</summary>
        public int Position { get; private set; }

        public int Microsteps { get; private set; } = 1;

        public bool Enabled { get; private set; }

        public int Steps { get; private set; }

        public double Phase1Current => _i[0];

        public double Phase2Current => _i[1];

        public override int BranchCount => 2;
        public override bool IntegratesInBranches => true;   // [surucu-integral] its phases' currents (their regulator's integral goes with them)

        private readonly double[] _rose = new double[2], _roseIn = new double[2];   // [doyum-cikis] how fast a phase's current rose over the last step full on, and its length

        // the regulator over the step under way: its gain with the integral's share, what it stands on, and how far short of its target the last step ended
        private readonly double[] _gain = new double[2], _base = new double[2], _short = new double[2];

        // [surucu-kisa] this step's solve found the diodes of a let-go winding with nothing to carry: they do not conduct the other way
        private readonly bool[] _spent = new bool[2], _caught = new bool[2];   // ... and that a bridge taken for full on regulates
        private readonly double[] _about = new double[2];   // the current (A) the power a regulating phase takes is drawn about, at the step's first solve

        /// <summary>
        /// [surucu-kisa] What a phase was stamped as cannot be at this current: full on, its current went past its target, or the diodes carry one
        /// backwards. A winding's current cannot jump, so for one neither happens; a short or a heater between the outputs took 26 A or 6.5 A
        /// of a driver set to 1 A, thrown from full on one way to full on the other at every step.
        /// </summary>
        private bool Contradicted(int p, double amperes) =>
            Failure != FailureMode.Open && (Enabled ? _mode[p] != 0 && (amperes - _target[p]) * _mode[p] > 0.05 * CurrentLimit + 5e-3
                : _decay[p] != 0 && !_spent[p] && amperes * _decay[p] > 1e-3);

        public override bool IsNonlinear => true;

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes) =>
            !Contradicted(0, ctx.Unknown(BranchBase)) && !Contradicted(1, ctx.Unknown(BranchBase + 1));

        /// <summary>[surucu-uyku] It holds its own SLEEP and RESET low until something makes them high (a DRV8825; an A4988 has no such resistors).</summary>
        private bool PullsDown => Chip == StepperChip.Drv8825;

        /// <summary>[surucu-gerilim] The highest motor supply its data sheet runs it from (V); 15 % above that it burns out.</summary>
        public double MaxVmot => Chip switch { StepperChip.Drv8825 => 45, StepperChip.Tmc2209 => 29, _ => 35 };

        /// <summary>[sinir-adim] Too hot, it holds its outputs off until it has cooled.</summary>
        public bool InThermalShutdown => _hot;

        /// <summary>
        /// [surucu-kilidi] What one of its switches carries (A) when the chip takes the output for shorted: A4988 2.1 A (Allegro), DRV8825 3 A
        /// (TI SLVSA73F). A TMC2209's own figure was not found: a short of 3 A is told of, and it goes on.
        /// </summary>
        public double OverCurrentTrip => Chip == StepperChip.A4988 ? 2.1 : 3.0;

        private const double OverCurrentDeglitch = 3e-6;   // s (DRV8825)

        /// <summary>[surucu-kilidi] What an output is shorted to: as it is now, or as it was when the chip locked itself off.</summary>
        public OutputShort Short { get; private set; }

        /// <summary>[surucu-kilidi] The shorted output: 0 and 1 of the first phase, 2 and 3 of the second.</summary>
        public int ShortedOutput { get; private set; }

        /// <summary>
        /// [surucu-kilidi] Its bridges are off for a short until it is reset: an A4988 through SLEEP or VDD, for a short to ground (one to the supply
        /// or across the winding its current regulator chops); a DRV8825 through RESET or VMOT, for any.
        /// </summary>
        public bool Latched { get; private set; }

        private bool Latches(OutputShort to) => to != OutputShort.None && (Chip == StepperChip.Drv8825 || Chip == StepperChip.A4988 && to == OutputShort.ToGround);

        private double _shortSince = double.PositiveInfinity;
        private readonly double[] _jumpedAt = { double.PositiveInfinity, double.PositiveInfinity };   // when a phase's current jumped, as a winding's cannot
        private AnalogCircuit? _circuit;

        public override void Setup(AnalogCircuit circuit) => _circuit = circuit;

        /// <summary>[sinir-adim] Its motor supply is below what its chip starts from; or its logic has none.</summary>
        public bool SupplyMissing => _vmot <= MinimumVmot;

        public bool LogicMissing => _vdd <= 3.0;

        /// <summary>
        /// [surucu-uyanma] How long after its supply is back until its bridges open (s): an A4988's charge pump takes 1 ms, a DRV8825 is given
        /// about 1 ms to settle. No figure was found for a TMC2209: the same.
        /// </summary>
        private const double Settles = 1e-3;

        private double _readyAt = double.PositiveInfinity;   // when its bridges may open; ∞ while its supply is too low

        /// <summary>[surucu-uyanma] How many times its supply fell below what it runs from while it drove its windings.</summary>
        public int Lockouts { get; private set; }

        /// <summary>[surucu-gerilim] Its motor supply (V).</summary>
        public double SupplyVoltage => _vmot;

        public double MinimumVmot => Chip switch { StepperChip.Drv8825 => 8.2, StepperChip.Tmc2209 => 4.75, _ => 8.0 };

        public double ShutdownC => Chip == StepperChip.A4988 ? 165 : 150;

        /// <summary>The phase currents for an electrical position (1/256 steps): its cosine and sine times the limit.</summary>
        private (double I1, double I2) Currents(double position)
        {
            double angle = Math.PI / 4 + position * (Math.PI / 2) / Resolution;
            return (CurrentLimit * Math.Cos(angle), CurrentLimit * Math.Sin(angle));
        }

        /// <summary>Where the translator is at a moment: a TMC2209 moves there smoothly over the last step's interval.</summary>
        public double PositionAt(double time)
        {
            if (Chip != StepperChip.Tmc2209 || double.IsNaN(_edgeTime) || _interval <= 0) return Position;
            double f = Math.Max(0, Math.Min(1, (time - _edgeTime) / _interval));
            return _from + (Position - _from) * f;
        }

        /// <summary>[adim-kaybi] The electrical angle (rad) whose cosine and sine it drives its two phases at.</summary>
        internal double FieldAt(double time) => Math.PI / 4 + PositionAt(time) * (Math.PI / 2) / Resolution;

        /// <summary>
        /// [adim-kaybi] The driver whose outputs the motor's four leads come from, through their wires, or null. Its field's angle is then
        /// <paramref name="home"/> + <paramref name="way"/> × <see cref="FieldAt"/>, whichever winding is on which output and whichever way round.
        /// </summary>
        internal static StepperDriver? Of(AnalogCircuit? circuit, StepperMotor motor, out double home, out int way)
        {
            home = 0;
            way = 1;
            if (circuit == null) return null;
            var ends = new Dictionary<int, (StepperDriver Driver, int Phase, int Sign)>();
            foreach (var d in circuit.Devices)
            {
                if (d is not StepperDriver s) continue;
                (ends[s._out1[0]], ends[s._out1[1]], ends[s._out2[0]], ends[s._out2[1]]) = ((s, 0, 1), (s, 0, -1), (s, 1, 1), (s, 1, -1));
            }

            if (ends.Count == 0) return null;
            var at = new (StepperDriver Driver, int Phase, int Sign)[4];
            int[] leads = { motor.A1, motor.A2, motor.B1, motor.B2 };
            for (int k = 0; k < 4; k++)
                if (!DigitalPin.Nearest(circuit, leads[k], ends, 10, 12, out at[k]) || at[k].Driver != at[0].Driver) return null;
            var (a, b) = (at[0], at[2]);
            if (at[1].Phase != a.Phase || at[1].Sign == a.Sign || at[3].Phase != b.Phase || at[3].Sign == b.Sign || a.Phase == b.Phase) return null;
            // the winding on phase 1 carries the cosine, the one on phase 2 the sine; its field stands at atan2(i_B, i_A)
            way = a.Sign * b.Sign * (a.Phase == 0 ? 1 : -1);
            home = a.Phase == 0 ? (a.Sign > 0 ? 0 : Math.PI) : b.Sign > 0 ? Math.PI / 2 : -Math.PI / 2;
            return a.Driver;
        }

        public (double I1, double I2) Targets() => Enabled ? Currents(Position) : (0, 0);

        public override void Reset()
        {
            Array.Clear(_i, 0, 2);
            Array.Clear(_u, 0, 2);
            Array.Clear(_ff, 0, 2);
            Array.Clear(_mode, 0, 2);
            Array.Clear(_decay, 0, 2);
            _zeroAt[0] = _zeroAt[1] = _heldAt[0] = _heldAt[1] = double.PositiveInfinity;
            Array.Clear(_target, 0, 2);
            Array.Clear(_short, 0, 2);
            Position = 0;
            Steps = Lockouts = 0;
            _readyAt = double.PositiveInfinity;
            _stepHigh = _hot = false;
            _edgeTime = double.NaN;
            Unlatch();
            Thermal.Reset(25.0);
        }

        public override void Repair()
        {
            base.Repair();
            Unlatch();
            Thermal.Reset(25.0);
        }

        private void Unlatch()
        {
            Latched = false;
            Short = OutputShort.None;
            _shortSince = _jumpedAt[0] = _jumpedAt[1] = double.PositiveInfinity;
        }

        /// <summary>
        /// [surucu-kilidi] What an output is shorted to in the state just solved. The bridge is an average here, so the current of its switch is worked
        /// out: what leaves a pair for elsewhere is what holds it off the middle of its supply, it runs through whatever is at the output, and
        /// a switch turned on takes the whole supply over that and half the bridge.
        /// </summary>
        private OutputShort Shorted(AcceptContext ctx, out int output)
        {
            output = 0;
            for (int p = 0; p < 2; p++)
            {
                int a = p == 0 ? _out1[0] : _out2[0], b = p == 0 ? _out1[1] : _out2[1];
                double va = ctx.V(a, Gnd), vb = ctx.V(b, Gnd), away = CommonMode(p) * (_vmot - va - vb);   // A, out of the pair
                if (Math.Abs(away) > 0.01)
                {
                    bool down = away > 0;
                    double most = _vmot / OverCurrentTrip - 0.5 * OnResistance;   // Ω, what lets that much through
                    bool Low(double v)
                    {
                        double ohms = (down ? v : _vmot - v) / Math.Abs(away);
                        return ohms > -0.2 && ohms < most;
                    }

                    bool first = Low(va), second = Low(vb);
                    if (first || second)
                    {
                        // Which of the two it is the voltages alone do not always say: 100 Ω at the other one can put this one at nought too.
                        var rail = new Dictionary<int, bool> { [down ? Gnd : Vmot] = true };
                        bool Tied(int node, double ohms) => _circuit != null && DigitalPin.Nearest(_circuit, node, rail, ohms, 12, out _);
                        bool at = Tied(a, 12), other = Tied(b, 12);
                        if (first && second || first && at || second && other)
                        {
                            output = 2 * p + (at != other ? (at ? 0 : 1) : Math.Abs(down ? va : _vmot - va) <= Math.Abs(down ? vb : _vmot - vb) ? 0 : 1);
                            return down ? OutputShort.ToGround : OutputShort.ToSupply;
                        }
                    }
                }

                if (ctx.Time >= _jumpedAt[p])
                {
                    output = 2 * p;
                    return OutputShort.AcrossPhase;
                }
            }

            return OutputShort.None;
        }

        /// <summary>[surucu-kilidi] After a step: a short that lasts is told, and turns the chip off where its sheet says so.</summary>
        private void LookForShort(AcceptContext ctx)
        {
            int output = 0;
            var found = Enabled && !IsFailed ? Shorted(ctx, out output) : OutputShort.None;
            if (found == OutputShort.None)
            {
                (Short, _shortSince) = (OutputShort.None, double.PositiveInfinity);
                return;
            }

            if (double.IsPositiveInfinity(_shortSince)) _shortSince = ctx.Time - ctx.Dt;
            if (ctx.Time < _shortSince + OverCurrentDeglitch) return;
            (Short, ShortedOutput, Latched) = (found, output, Latches(found));
            if (!Latched) return;
            string by = Chip == StepperChip.A4988 ? "SLP" : "RST";
            ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, EventCodes.DriverShortShutdown,
                $"çıkışı kısa devre: {OverCurrentTrip:G3} A'de köprülerini kapattı, {by} ucuyla sıfırlanana kadar kapalı kalır",
                Invariant($"an output is shorted: the bridges turned off at {OverCurrentTrip:G3} A and stay off until {by} resets the chip")));
        }

        // [surucu-kilidi] of its eight switches, each output's to its supply and to its ground: with the bridges off nothing else is left of them
        private readonly BodyDiode[] _toSupply = { new BodyDiode(), new BodyDiode(), new BodyDiode(), new BodyDiode() }, _fromGround = { new BodyDiode(), new BodyDiode(), new BodyDiode(), new BodyDiode() };

        private bool Floats(int phase) => Failure != FailureMode.Open && !Enabled && (_decay[phase] == 0 || _spent[phase]);

        public override void BeginStep(StepInfo step)
        {
            for (int k = 0; k < 4; k++)
            {
                _toSupply[k].BeginStep();
                _fromGround[k].BeginStep();
            }

            var (t1, t2) = Enabled ? Currents(PositionAt(step.Time)) : (0, 0);
            // [surucu-kisa] a TMC2209 moves its targets all through a step and the currents go with them: drawn about where they began, its supply
            // gave 1 to 5 % too much
            bool glides = !step.IsDc && Enabled && Chip == StepperChip.Tmc2209 && _interval > 0;
            _about[0] = _i[0] + (glides ? t1 - _target[0] : 0);
            _about[1] = _i[1] + (glides ? t2 - _target[1] : 0);
            _target[0] = t1;
            _target[1] = t2;
            for (int p = 0; p < 2; p++)
            {
                _spent[p] = _caught[p] = false;
                if (!Enabled)
                {
                    _mode[p] = 0;
                    continue;
                }

                // Saturate when holding the current would take more than the supply; come back only well inside it, so
                // the bridge does not flip between the two every step at the edge.
                // In the operating point the chopper has settled: it needs what the winding takes at the target current
                // (the last pass's u/i), not the loop's first push from zero, which read as full on into a short (12 V
                // over 2 ohm) and dragged a bench supply into its current limit and below the driver's undervoltage lockout.
                double want = step.IsDc
                    ? (Math.Abs(_i[p]) > 1e-6 ? _u[p] / _i[p] : 0) * _target[p] + OnResistance * _target[p]
                    : Gain * (_target[p] - _i[p]) + _ff[p];
                double avail = Math.Max(0, _vmot - OnResistance * Math.Abs(_i[p]));
                int mode = step.IsDc ? (Math.Abs(want) > _vmot ? Math.Sign(want) : 0)
                    : _mode[p] == 0 || Math.Sign(want) != _mode[p] ? (Math.Abs(want) > avail ? Math.Sign(want) : 0)   // reversing: as from rest
                    : Math.Abs(want) < 0.9 * avail ? 0 : _mode[p];
                if (mode != _mode[p]) PendingDiscontinuity = true;
                _mode[p] = mode;
                // [surucu-integral] the regulator's integral over this step, in its equations: added after each step, it made the outputs a stair whose
                // treads were the steps, and the step control answered each change of its own pace
                _gain[p] = Gain;
                _base[p] = _ff[p];
                if (step.IsDc || mode != 0) continue;
                double part = Gain * step.Dt / IntegralTime * (step.Trapezoidal ? 0.5 : 1);
                _gain[p] += part;
                if (step.Trapezoidal) _base[p] += part * _short[p];
            }
        }

        public override void Stamp(StampContext ctx)
        {
            for (int p = 0; p < 2; p++)
            {
                int k = BranchBase + p, a = p == 0 ? _out1[0] : _out2[0], b = p == 0 ? _out1[1] : _out2[1];
                // The phase current leaves the bridge at xA, goes through the winding and comes back at xB.
                ctx.AddBranchCurrent(b, a, k);
                StampCommonMode(ctx, a, b, CommonMode(p));
                if (Failure == FailureMode.Open)
                {
                    ctx.AddMatrix(k, k, 1.0);   // a burnt bridge: no current
                    continue;
                }

                double about = _about[p];
                if (_caught[p]) about = ctx.Unknown(k);
                else if (!ctx.IsDc && (Enabled ? _mode[p] : _decay[p]) != 0 && Contradicted(p, ctx.Unknown(k)))
                {
                    if (Enabled) (_mode[p], _caught[p], about) = (0, true, _target[p]);   // regulating, from where its integral stands
                    else _spent[p] = true;
                    ctx.LimitingApplied = true;
                }

                if (!Enabled && (_decay[p] == 0 || _spent[p]))
                {
                    // Off, its current decayed: the outputs float. 1 kΩ takes the last milliamps the diodes leave (5 nJ in
                    // the winding) instead of stopping them in one step, which put tens of volts across it.
                    ctx.AddRowNode(k, a, 1.0);
                    ctx.AddRowNode(k, b, -1.0);
                    ctx.AddMatrix(k, k, OffResistance);
                    for (int side = 0; side < 2; side++)
                    {
                        _toSupply[2 * p + side].Stamp(ctx, side == 0 ? a : b, Vmot);
                        _fromGround[2 * p + side].Stamp(ctx, Gnd, side == 0 ? a : b);
                    }

                    continue;
                }

                if (ctx.IsDc && Enabled && _mode[p] == 0)
                {
                    // The operating point: the chopper holds the phase at its target (its loop has had for ever to settle).
                    ctx.AddMatrix(k, k, 1.0);
                    ctx.AddRhs(k, _target[p]);
                    if (_vmot > 1) ctx.AddCurrent(Vmot, Gnd, (_u[p] + OnResistance * _i[p]) * _i[p] / _vmot);
                    continue;
                }

                ctx.AddRowNode(k, a, 1.0);
                ctx.AddRowNode(k, b, -1.0);
                if (Enabled && _mode[p] == 0)
                {
                    // V(xA) − V(xB) = G·(i* − i) + u_ff − R_on·i; the supply delivers that power.
                    double gain = _gain[p];
                    ctx.AddMatrix(k, k, gain + OnResistance);
                    ctx.AddRhs(k, gain * _target[p] + _base[p]);
                    // [cf-enerji-defteri] what it gives the winding and what its switches lose: the ledger found the 12 V
                    // supply short by the switches' R_on·i² (0.55 W holding at 0.7 A), which came from nowhere
                    if (_vmot > 1 && !ctx.IsDc)
                    {
                        // [surucu-cekisi] (G·(i* − i) + u_ff)·i over VMOT, about the current the step begins with: taken from the step before,
                        // each change of the outputs reached the supply a step late, and stood there as a slope of thousands of volts a second
                        // [surucu-kisa] ... or about the one it is solved at, where that one jumped: drawn along the tangent at nought, a
                        // regulator catching 1 A asked its supply for 8 A in that step, and a weak one fell below what the chip runs from
                        double i0 = about, push = gain * (_target[p] - i0) + _base[p], slope = (push - gain * i0) / _vmot;
                        ctx.AddCurrent(Vmot, Gnd, push * i0 / _vmot - slope * i0);
                        int vm = ctx.Row(Vmot), gn = ctx.Row(Gnd);
                        if (vm >= 0) ctx.AddMatrix(vm, k, slope);
                        if (gn >= 0) ctx.AddMatrix(gn, k, -slope);
                    }
                }
                else
                {
                    // Full on: V(xA) − V(xB) = ±VMOT − R_on·i, the current drawn from VMOT. Switched off, the winding drives
                    // its current on through the opposite body diodes into VMOT (fast decay) until it reaches zero: the
                    // supply against it, and two diode drops.
                    double d = Enabled ? _mode[p] : _decay[p];
                    if (!Enabled) ctx.AddRhs(k, d * 1.4);
                    ctx.AddRowNode(k, Vmot, -d);
                    ctx.AddRowNode(k, Gnd, d);
                    ctx.AddMatrix(k, k, OnResistance);
                    if (Vmot > 0) ctx.AddMatrix(Vmot - 1, k, d);
                    if (Gnd > 0) ctx.AddMatrix(Gnd - 1, k, -d);
                }
            }

            // Logic: the pull-downs on the microstep pins and EN, the supply's draw. [surucu-uyku] An A4988's carrier pulls SLEEP up and leaves
            // RESET to its user (left open, nothing makes it high); a DRV8825 pulls both down inside, with STEP and DIR.
            // [topraktaki-uc] A pin the carrier has not is -1; one on the circuit's own ground is node 0, and the chip's ground need not be there.
            if (Vdd >= 0) ctx.AddConductance(Vdd, Gnd, 8e-3 / 5.0);
            foreach (int pin in new[] { Ms1, Ms2, Ms3, Enable })
                if (pin >= 0) ctx.AddConductance(pin, Gnd, 1e-5);
            if (Sleep >= 0) ctx.AddConductance(Sleep, PullsDown ? Gnd : Vdd, PullsDown ? 1e-6 : 1e-4);
            if (ResetPin >= 0) ctx.AddConductance(ResetPin, Gnd, PullsDown ? 1e-5 : 1e-7);
            if (PullsDown && Step >= 0) ctx.AddConductance(Step, Gnd, 1e-5);
            if (PullsDown && Dir >= 0) ctx.AddConductance(Dir, Gnd, 1e-5);
            if (Fault >= 0)
            {
                ctx.AddConductance(Fault, Gnd, FaultSink);
                if (Sleep >= 0) ctx.AddConductance(Fault, Sleep, 1e-4);
            }

            ctx.AddConductance(Vmot, Gnd, Vdd >= 0 ? 1e-4 : 5e-4);   // quiescent draw (the DRV8825 runs its logic from VMOT)
        }

        /// <summary>
        /// Where a phase's two outputs sit together. The equations above fix only their difference; a real bridge has each
        /// leg on VMOT or GND, so the pair averages half the supply. Left floating, the pair wandered by hundreds of volts on
        /// round-off and the step-size control chased it down to nothing. The same current goes into both outputs (none
        /// through the winding), [devre-isi] half of it back to GND and half to VMOT, as legs that spend half their time on
        /// each take it (all of it went to GND, and a load across one output was fed by nothing).
        /// </summary>
        private void StampCommonMode(StampContext ctx, int a, int b, double g)
        {
            void G(int row, int col, double v)
            {
                if (row > 0 && col > 0) ctx.AddMatrix(row - 1, col - 1, v);
            }

            foreach (int row in new[] { a, b })
            {
                G(row, a, 0.5 * g);
                G(row, b, 0.5 * g);
                G(row, Vmot, -0.5 * g);
                G(row, Gnd, -0.5 * g);
            }

            foreach (int rail in new[] { Gnd, Vmot })
            {
                G(rail, a, -0.5 * g);
                G(rail, b, -0.5 * g);
                G(rail, Vmot, 0.5 * g);
                G(rail, Gnd, 0.5 * g);
            }
        }

        // S, each output of a pair to the middle of the supply; nothing to speak of once burnt, [surucu-kilidi] or switched off with its windings
        // empty: a driver that was off gave a grounded output 1.2 A and warmed itself with 7 W
        private double CommonMode(int phase) => Failure == FailureMode.Open || !Enabled && (_decay[phase] == 0 || _spent[phase]) ? 1e-6 : 0.1;

        /// <summary>[sifira-inis] The next instant a winding's current, let go by the bridge, reaches zero.</summary>
        public override double NextBreakpoint(double time)
        {
            double next = double.PositiveInfinity;
            for (int p = 0; p < 2; p++)
            {
                if (_zeroAt[p] > time && _zeroAt[p] < next) next = _zeroAt[p];
                if (_readyAt > time && _readyAt < next) next = _readyAt;
                if (_heldAt[p] > time && _heldAt[p] < next) next = _heldAt[p];
            }

            return next;
        }

        public override void Accept(AcceptContext ctx)
        {
            double vdd = _vdd = Vdd >= 0 ? ctx.V(Vdd, Gnd) : 3.3;
            _vmot = ctx.V(Vmot, Gnd);
            bool High(int pin, bool was)
            {
                if (pin < 0) return false;
                double v = ctx.V(pin, Gnd);
                return Chip == StepperChip.Drv8825 ? v > (was ? 0.8 : 2.2) : v > (was ? 0.3 : 0.7) * Math.Max(vdd, 1e-3);
            }

            double lost = 0;   // [devre-isi] in the bridges as they were solved: their switches, the diodes a winding let go runs through, or what is left of it at the end
            for (int p = 0; p < 2; p++)
            {
                double was = _i[p];
                _i[p] = ctx.Unknown(BranchBase + p);
                lost += Failure == FailureMode.Open ? 0 : !Enabled && (_decay[p] == 0 || _spent[p]) ? OffResistance * _i[p] * _i[p]
                    : OnResistance * _i[p] * _i[p] + (Enabled ? 0 : 1.4 * Math.Abs(_i[p]));
                double middle = 0.5 * (ctx.V(p == 0 ? _out1[0] : _out2[0], Gnd) + ctx.V(p == 0 ? _out1[1] : _out2[1], Gnd) - _vmot);
                lost += 2 * CommonMode(p) * middle * middle;
                int a = p == 0 ? _out1[0] : _out2[0], b = p == 0 ? _out1[1] : _out2[1];
                _u[p] = ctx.V(a, b);
                for (int side = 0; side < 2 && Floats(p); side++)
                {
                    int at = side == 0 ? a : b;
                    double up = ctx.V(at, Vmot), down = ctx.V(Gnd, at);
                    lost += _toSupply[2 * p + side].Current(up) * up + _fromGround[2 * p + side].Current(down) * down;
                }

                // [surucu-kilidi] in a few microseconds no winding's current goes that far: what lies between the outputs is a resistance, a short
                // for as long as the voltage over it says so (a capacitor's rises at once), and as nothing else is at them
                if (Enabled && !ctx.IsDc && ctx.Dt <= OverCurrentDeglitch && Math.Abs(_i[p] - was) > 0.1) _jumpedAt[p] = ctx.Time;
                if (!Enabled || ctx.IsDc || Math.Abs(2 * CommonMode(p) * middle) > 0.01 ||
                    Math.Abs(_i[p]) > 0.02 && Math.Abs(_u[p]) > (_vmot / OverCurrentTrip - OnResistance) * Math.Abs(_i[p])) _jumpedAt[p] = double.PositiveInfinity;
                // The decaying current has reached zero: the diodes stop conducting.
                if (!Enabled && _decay[p] != 0 && (Math.Abs(_i[p]) < 1e-3 || Math.Sign(_i[p]) == _decay[p]))
                {
                    _decay[p] = 0;
                    ctx.RequestDiscontinuity();
                }

                // [sifira-inis] Against the supply the current falls at a steady rate, so the instant it reaches zero is known a
                // step ahead and the solver is told to stop there (NextBreakpoint). The diodes stop conducting only once a
                // step has ended at zero: a step that went past it kept them on with the current reversed, 70 mA the wrong
                // way and 65 V across the winding for the supply's 13.8 V.
                _zeroAt[p] = double.PositiveInfinity;
                if (!Enabled && _decay[p] != 0 && !ctx.IsDc && ctx.Dt > 0)
                {
                    double rate = (_i[p] - was) / ctx.Dt;
                    if (rate * _i[p] < 0) _zeroAt[p] = ctx.Time + Math.Abs(_i[p] / rate);
                }

                // [doyum-cikis] ... and full on it goes up at a steady rate to where the regulator takes it back: the bridge held on to the end of the
                // step went 0.1 A past a 1 A limit at every step of the motor
                _heldAt[p] = double.PositiveInfinity;
                if (Enabled && _mode[p] != 0 && !ctx.IsDc && ctx.Dt > 0 && Failure != FailureMode.Open)
                {
                    double rate = (_i[p] - was) / ctx.Dt, to = _target[p] + (_ff[p] - 0.899 * _mode[p] * Math.Max(0, _vmot - OnResistance * Math.Abs(_i[p]))) / Gain - _i[p];
                    // (its rate falls as the winding's resistance takes over: from the last two steps, where no break lies between them)
                    double bend = ctx.AfterBreak || _roseIn[p] <= 0 ? 0 : (rate - _rose[p]) / (0.5 * (ctx.Dt + _roseIn[p]));
                    double end = rate + 0.5 * bend * ctx.Dt, root = end * end + 2 * bend * to;
                    if (end * to > 0 && root > 0) _heldAt[p] = ctx.Time + 2 * to / (end + Math.Sign(end) * Math.Sqrt(root));
                    _rose[p] = rate;
                    _roseIn[p] = ctx.Dt;
                }
                else _roseIn[p] = 0;

                if (ctx.IsDc && _mode[p] == 0 && Enabled)
                    _ff[p] = Math.Max(-_vmot, Math.Min(_vmot, _u[p] + OnResistance * _i[p]));   // what holds it there
                else if (!ctx.IsDc && _mode[p] == 0 && Enabled)
                    _ff[p] = Math.Max(-_vmot, Math.Min(_vmot, _base[p] + (_gain[p] - Gain) * (_target[p] - _i[p])));
                _short[p] = _target[p] - _i[p];
                if (!Enabled) _ff[p] = 0;
            }

            bool powered = vdd > 3.0 && _vmot > MinimumVmot;
            // [surucu-uyanma] its supply back, its charge pump has to fill before its bridges open again. An undervoltage of what its logic runs
            // from (VDD for an A4988, VMOT for the others) takes its translator home.
            if (!powered)
            {
                if (Enabled && SupplyMissing && !ctx.IsDc) Lockouts++;
                _readyAt = double.PositiveInfinity;
            }
            else if (double.IsPositiveInfinity(_readyAt)) _readyAt = ctx.IsDc ? ctx.Time : ctx.Time + Settles;
            if (Chip == StepperChip.A4988 ? vdd <= 3.0 : _vmot <= MinimumVmot) Position = 0;
            bool awake = (Sleep < 0 || High(Sleep, true)) && (ResetPin < 0 || High(ResetPin, true));
            if (Latched && (Chip == StepperChip.A4988 ? vdd <= 3.0 || Sleep >= 0 && !High(Sleep, true) : _vmot <= MinimumVmot || ResetPin >= 0 && !High(ResetPin, true))) Unlatch();
            if (!Latched && !ctx.IsDc) LookForShort(ctx);
            bool on = powered && ctx.Time >= _readyAt - 1e-12 && !High(Enable, false) && awake && !_hot && !IsFailed && !Latched;
            if (powered && ResetPin >= 0 && !High(ResetPin, true)) Position = 0;   // RESET low: the translator goes home
            bool m1 = High(Ms1, false), m2 = High(Ms2, false), m3 = High(Ms3, false);
            Microsteps = Chip switch
            {
                StepperChip.Drv8825 => (m1, m2, m3) switch
                {
                    (false, false, false) => 1,
                    (true, false, false) => 2,
                    (false, true, false) => 4,
                    (true, true, false) => 8,
                    (false, false, true) => 16,
                    _ => 32
                },
                StepperChip.Tmc2209 => (m1, m2) switch { (false, false) => 8, (true, false) => 32, (false, true) => 64, _ => 16 },
                _ => (m1, m2, m3) switch { (false, false, false) => 1, (true, false, false) => 2, (false, true, false) => 4, (true, true, false) => 8, _ => 16 }
            };
            bool step = High(Step, _stepHigh);
            if (on && step && !_stepHigh && !ctx.IsDc)
            {
                int delta = Resolution / Microsteps;
                double previous = PositionAt(ctx.Time);
                // At coarser steps the translator first snaps onto that grid, as the chips' tables do.
                if (Position % delta != 0) Position -= ((Position % delta) + delta) % delta;
                Position += High(Dir, false) ? delta : -delta;
                Steps += High(Dir, false) ? 1 : -1;
                if (Chip == StepperChip.Tmc2209)
                {
                    // MicroPlyer: the next interval is taken to be the last one; until it is known, go straight there.
                    _interval = double.IsNaN(_edgeTime) || ctx.Time - _edgeTime > 0.25 ? 0 : ctx.Time - _edgeTime;
                    _from = previous;
                    _edgeTime = ctx.Time;
                }

                // The regulator's integral follows the new targets (a chopper starts each position afresh, no overshoot).
                var (n1, n2) = Currents(PositionAt(ctx.Time));
                double[] next = { n1, n2 };
                for (int p = 0; p < 2; p++) _ff[p] = Math.Abs(_target[p]) > 1e-6 ? _ff[p] * next[p] / _target[p] : 0;
                if (Chip != StepperChip.Tmc2209 || _interval <= 0) ctx.RequestDiscontinuity();   // [adim-kenari] its currents' targets are others at once
            }

            _stepHigh = step;
            if (on != Enabled) ctx.RequestDiscontinuity();
            for (int p = 0; p < 2; p++)
            {
                if (on) _decay[p] = 0;
                else if (Enabled && !ctx.IsDc && Failure != FailureMode.Open) _decay[p] = Math.Abs(_i[p]) > 1e-3 ? -Math.Sign(_i[p]) : 0;
            }

            Enabled = on;
            if (ctx.IsDc) return;
            // [cf-enerji-defteri] its switches' on-resistance and its logic's draw (8 mA at 5 V, a conductance), [devre-isi] and
            // what it draws from VMOT standing
            // ... and in its carrier's resistors on the logic pins
            double Down(int pin) => pin >= 0 ? 1e-5 * ctx.V(pin, Gnd) * ctx.V(pin, Gnd) : 0;
            double Across(int a, int b, double g) => a >= 0 ? g * ctx.V(a, b) * ctx.V(a, b) : 0;
            _loss = lost + Down(Ms1) + Down(Ms2) + Down(Ms3) + Down(Enable) + Across(Sleep, PullsDown ? Gnd : Vdd, PullsDown ? 1e-6 : 1e-4)
                + Across(ResetPin, Gnd, PullsDown ? 1e-5 : 1e-7) + (PullsDown ? Down(Step) + Down(Dir) : 0) + (Vdd >= 0 ? 8e-3 / 5.0 * ctx.V(Vdd, Gnd) * ctx.V(Vdd, Gnd) : 0) + _vmot * _vmot * (Vdd >= 0 ? 1e-4 : 5e-4);
            if (Fault >= 0) _loss += Across(Fault, Gnd, FaultSink) + (Sleep >= 0 ? Across(Fault, Sleep, 1e-4) : 0);
            Thermal.ThermalResistance = ThermalResistance;
            Thermal.Advance(_loss, ctx.Dt, ctx.AmbientTempC);
            // Thermal shutdown, back on 15 °C cooler.
            if (!_hot && Thermal.TemperatureC > ShutdownC) _hot = true;
            else if (_hot && Thermal.TemperatureC < ShutdownC - 15) _hot = false;
            // [yanan-acilir] its shutdown opens the bridges, not what comes in by an output tied to a supply or by a supply turned round
            if (ctx.EnableDamage && !IsFailed && Thermal.TemperatureC >= BurntC)
                Fail(FailureMode.Open, EventCodes.DriverOverheated, $"step sürücüsü {Thermal.TemperatureC:F0} °C'de yandı",
                    Invariant($"the stepper driver burnt out at {Thermal.TemperatureC:F0} °C"), ctx);
            if (ctx.EnableDamage && !IsFailed && _vmot > MaxVmot * 1.15)
                Fail(FailureMode.Open, EventCodes.DriverOvervoltage, $"motor beslemesi {_vmot:F1} V (en çok {MaxVmot:G3} V): step sürücüsü yandı",
                    Invariant($"motor supply {_vmot:F1} V (at most {MaxVmot:G3} V): the stepper driver burnt out"), ctx);
        }

        /// <summary>[yanan-acilir] Where the chip burns out (°C), well past its shutdown.</summary>
        public double BurntC { get; set; } = 250;

        protected internal override double HeatNow => _loss;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "I1", _i[0]);
            sink.Write(Id, "I2", _i[1]);
            sink.Write(Id, "POS", Position);
            sink.Write(Id, "STEPS", Steps);
            sink.Write(Id, "EN", Enabled ? 1 : 0);
            sink.Write(Id, "LATCHED", Latched ? 1 : 0);   // [surucu-kilidi]
            sink.Write(Id, "T", Thermal.TemperatureC);
            sink.Write(Id, "PLOSS", _loss);   // [cf-enerji-defteri]
        }
    }
}
