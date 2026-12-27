using System;
using System.Collections.Generic;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    internal static class Smooth
    {
        /// <summary>s * ln(1 + e^(x/s)) without overflow, and its derivative.</summary>
        public static double Softplus(double x, double s, out double d)
        {
            double z = x / s;
            if (z > 30.0)
            {
                d = 1.0;
                return x;
            }

            if (z < -30.0)
            {
                double e0 = Math.Exp(z);
                d = e0;
                return s * e0;
            }

            double e = Math.Exp(z);
            d = e / (1.0 + e);
            return s * Math.Log(1.0 + e);
        }

        /// <summary>Clamp of x into [lo, hi] with rounded corners of width s.</summary>
        public static double Clamp(double x, double lo, double hi, double s,
            out double dx, out double dlo, out double dhi)
        {
            double a = Softplus(x - lo, s, out double da);
            double b = Softplus(x - hi, s, out double db);
            dx = da - db;
            dlo = 1.0 - da;
            dhi = db;
            return lo + a - b;
        }

        public static double Tanh(double x, out double d)
        {
            double t = Math.Tanh(x);
            d = 1.0 - t * t;
            return t;
        }
    }

    internal enum StageMode
    {
        Regulating,
        CurrentLimit,
        Off
    }

    /// <summary>
    /// Output stage shared by amplifiers and regulators. In normal operation it is
    /// a voltage source (target behind an output resistance) solved through a
    /// branch current; when the load demands more than the current limit, or would
    /// need the stage to sink current it cannot sink, it switches mode with
    /// hysteresis. Each mode is smooth, which keeps Newton iteration well behaved.
    /// </summary>
    internal sealed class OutputStage
    {
        private readonly int[] _nodes = new int[3];
        private readonly double[] _gains = new double[3];

        public StageMode Mode { get; set; } = StageMode.Regulating;
        public double OutputResistance { get; set; } = 0.05;

        /// <summary>
        /// [regulator] The reactive part of the output impedance for this step, as a resistance (Ω) in series with
        /// <see cref="OutputResistance"/>, and the source term it brings (V): Z·i − <see cref="ReactiveVoltage"/>.
        /// </summary>
        public double ReactiveImpedance { get; set; }

        public double ReactiveVoltage { get; set; }
        public double SourceLimit { get; set; } = 1.0;

        /// <summary>Maximum current the stage can sink; 0 for a source-only stage such as a regulator.</summary>
        public double SinkLimit { get; set; }

        public double LastCurrent { get; set; }

        /// <summary>
        /// [ters-besleme] The supply (V, <paramref name="high"/> to <paramref name="low"/>) a stage gives its current from: under
        /// half a volt it passes a share of it, at nought or turned round none (<see cref="SupplyShare"/>). [usb-sarj] Or none at
        /// <paramref name="dead"/> and all of it from <paramref name="whole"/> on.
        /// </summary>
        public void Fed(double supply, int high, int low, StampContext? solving = null, double dead = 0.0, double whole = 0.5)
        {
            _fed.Look(supply, dead, whole, solving);
            (_share, _high, _low) = (_fed.Share, high, low);
        }

        private SupplyShare _fed;
        private double _share = 1.0;
        private int _high, _low;

        /// <summary>The current it would pass with its supply whole; one held at its limit holds it until the voltage says otherwise.</summary>
        public double Whole(double current, double outputVoltage, double target) => _share >= 1.0 ? current
            : Mode == StageMode.CurrentLimit ? (LastCurrent >= 0.0 ? SourceLimit : -SinkLimit) : (target - outputVoltage) / OutputResistance;

        private int _switchesThisStep;

        public void BeginStep()
        {
            _switchesThisStep = 0;
            _fed.BeginStep();
        }

        /// <summary>
        /// Re-checks the mode against the current Newton iterate so that the solve
        /// lands on a physically consistent mode (no sinking regulator, no current
        /// beyond the limit). A bounded number of switches per step prevents chatter.
        /// </summary>
        public void Reconcile(StampContext ctx, int branch, int output, double target)
        {
            double current = Mode == StageMode.Off ? 0.0 : Whole(ctx.Unknown(branch), ctx.V(output), target);
            if (_switchesThisStep >= 8)
            {
                // [cikis-kipi] over time the next step puts it right; an operating point has none, and an amplifier held at its
                // 30 mA the wrong way round stood at 30 V on a 12 V supply for one
                if (ctx.IsDc && Next(current, ctx.V(output), target) != Mode) ctx.LimitingApplied = true;
                return;
            }

            double saved = LastCurrent;
            if (Update(current, ctx.V(output), target))
            {
                _switchesThisStep++;
                ctx.LimitingApplied = true;
            }
            else
            {
                LastCurrent = saved;
            }
        }

        /// <summary>
        /// Stamps the branch for a target voltage T(controls) at the output.
        /// <paramref name="supply"/> is where the delivered current comes from.
        /// </summary>
        public void Stamp(StampContext ctx, int branch, int supply, int output, double target, int controlCount)
        {
            ctx.AddBranchCurrent(supply, output, branch);
            switch (Mode)
            {
                case StageMode.CurrentLimit:
                    double limit = LastCurrent >= 0.0 ? SourceLimit : -SinkLimit;
                    ctx.AddMatrix(branch, branch, 1.0);
                    ctx.AddRhs(branch, limit * (_share - _fed.Slope * _fed.At));
                    if (_fed.Slope != 0.0) Slope(ctx, branch, -limit * _fed.Slope);
                    break;
                case StageMode.Off:
                    ctx.AddMatrix(branch, branch, 1.0);
                    break;
                default:
                    // V(out) - sum(d_k * V_k) + (Rout + Z) * i = T0 - sum(d_k * V_k0) + Z * i_L: the current the stage
                    // sources (i > 0, from the supply into the output) drops the output below the target, as on a datasheet's
                    // load regulation; Z * (i − i_L) is the loop's reactive part (the regulator's L ∥ R_ol)
                    double rhs = target;
                    ctx.AddRowNode(branch, output, _share);
                    for (int i = 0; i < controlCount; i++)
                    {
                        ctx.AddRowNode(branch, _nodes[i], -_share * _gains[i]);
                        rhs -= _gains[i] * ctx.V(_nodes[i]);
                    }

                    ctx.AddMatrix(branch, branch, OutputResistance + ReactiveImpedance);
                    double over = _fed.Slope * (target - ctx.V(output));
                    ctx.AddRhs(branch, _share * (rhs + ReactiveVoltage) - over * _fed.At);
                    if (over != 0.0) Slope(ctx, branch, -over);
                    break;
            }
        }

        private void Slope(StampContext ctx, int branch, double gain)
        {
            ctx.AddRowNode(branch, _high, gain);
            ctx.AddRowNode(branch, _low, -gain);
        }

        public void SetControl(int index, int node, double gain)
        {
            _nodes[index] = node;
            _gains[index] = gain;
        }

        /// <summary>Updates the mode after an accepted step. Returns true when it changed.</summary>
        public bool Update(double current, double outputVoltage, double target)
        {
            LastCurrent = current;
            StageMode next = Next(current, outputVoltage, target);
            if (next == Mode) return false;
            Mode = next;
            return true;
        }

        /// <summary>The mode it would be in with this current, output voltage and target.</summary>
        public StageMode Next(double current, double outputVoltage, double target)
        {
            StageMode next = Mode;
            switch (Mode)
            {
                case StageMode.Regulating:
                    if (current > SourceLimit * 1.001) next = StageMode.CurrentLimit;
                    else if (current < -SinkLimit * 1.001 - 1e-6) next = SinkLimit > 0.0 ? StageMode.CurrentLimit : StageMode.Off;
                    break;
                case StageMode.CurrentLimit:
                    // [akim-siniri] back where the stage would give less than its limit: V > T − R·I (at V > T, an op-amp's 50 Ω
                    // kept it at its 30 mA for loads that take 27)
                    double drop = OutputResistance + ReactiveImpedance, limit = current >= 0.0 ? SourceLimit : -SinkLimit;
                    double edge = target + ReactiveVoltage - drop * limit * 0.999;
                    if (current >= 0.0 ? outputVoltage > edge : outputVoltage < edge) next = StageMode.Regulating;
                    // [zayif-surucu] over its target even so, it would have to take current, which it cannot: off. By way of regulating it came
                    // back to its limit where its current pulls its own supply down, and so on without end
                    if (SinkLimit <= 0.0 && outputVoltage > target + ReactiveVoltage + 1e-3) next = StageMode.Off;
                    break;
                case StageMode.Off:
                    if (outputVoltage < target - 1e-3) next = StageMode.Regulating;
                    break;
            }

            return next;
        }
    }

    /// <summary>
    /// Operational amplifier macro-model: transconductance input stage with slew
    /// limiting, dominant pole, rail-limited output with output resistance and
    /// short-circuit current limit. Supply current is drawn from the rail pins.
    /// </summary>
    public sealed class OpAmp : AnalogDevice
    {
        private readonly OutputStage _stage = new OutputStage();
        private int _pole;
        private bool _setupDone;
        private double _gm, _iMax, _r1, _c1;

        public OpAmp(string id, int nonInverting, int inverting, int output, int positiveRail, int negativeRail) : base(id)
        {
            NonInverting = nonInverting;
            Inverting = inverting;
            Output = output;
            PositiveRail = positiveRail;
            NegativeRail = negativeRail;
        }

        public int NonInverting { get; }
        public int Inverting { get; }
        public int Output { get; }
        public int PositiveRail { get; }
        public int NegativeRail { get; }

        public double OpenLoopGain { get; set; } = 1e5;
        public double GainBandwidth { get; set; } = 1e6;

        /// <summary>Slew rate in V/s.</summary>
        public double SlewRate { get; set; } = 0.5e6;

        public double OutputResistance { get; set; } = 50.0;
        public double OutputCurrentLimit { get; set; } = 0.03;

        /// <summary>How close the output gets to the negative / positive rail.</summary>
        public double SwingLow { get; set; } = 0.05;
        public double SwingHigh { get; set; } = 1.5;

        public double QuiescentCurrent { get; set; } = 0.5e-3;
        public double InputResistance { get; set; } = 1e12;
        public double OffsetVoltage { get; set; }

        public double OutputVoltage { get; private set; }
        public double OutputCurrent { get; private set; }
        private double _lost;   // [devre-isi] what its rails gave less what its output passed on (W)

        public override bool IsNonlinear => true;

        public override int BranchCount => 1;

        public override void Setup(AnalogCircuit circuit)
        {
            if (_setupDone) return;
            _setupDone = true;
            _pole = circuit.InternalNode(Id, "pole");
            _r1 = 1e5;
            _gm = OpenLoopGain / _r1;
            double fp = GainBandwidth / OpenLoopGain;
            _c1 = 1.0 / (2.0 * Math.PI * _r1 * fp);
            _iMax = SlewRate * _c1;
            circuit.Add(new Capacitor(Id + "#c1", _pole, AnalogCircuit.Ground, _c1));
        }

        public override void BeginStep(StepInfo step) => _stage.BeginStep();

        public override void Reset()
        {
            _stage.Mode = StageMode.Regulating;
            _stage.LastCurrent = 0.0;
            OutputVoltage = OutputCurrent = 0.0;
        }

        private double Target(double p, double vp, double vn, out double dp, out double dvp, out double dvn)
        {
            double lo = vn + SwingLow, hi = vp - SwingHigh;
            if (hi < lo)
            {
                // Too little supply to work with: somewhere between its rails, [devre-isi] never outside them (at 1 V it stood
                // 0.2 V under its negative one, and turned round it gave power from nowhere).
                double mid = 0.5 * (lo + hi);
                dp = 0.0;
                if (mid < Math.Min(vn, vp) || mid > Math.Max(vn, vp))
                {
                    bool low = Math.Abs(mid - vn) <= Math.Abs(mid - vp);
                    dvn = low ? 1.0 : 0.0;
                    dvp = low ? 0.0 : 1.0;
                    return low ? vn : vp;
                }

                dvp = 0.5;
                dvn = 0.5;
                return mid;
            }

            double t = Smooth.Clamp(p, lo, hi, 0.02, out dp, out double dlo, out double dhi);
            dvn = dlo;
            dvp = dhi;
            return t;
        }

        public override void Stamp(StampContext ctx)
        {
            ctx.AddConductance(NonInverting, Inverting, 1.0 / InputResistance);
            if (IsFailed)
            {
                ctx.AddConductance(_pole, AnalogCircuit.Ground, 1.0 / _r1);
                ctx.AddConductance(Output, NegativeRail, 1e-9);
                ctx.AddMatrix(BranchBase, BranchBase, 1.0);
                return;
            }

            ctx.AddConductance(PositiveRail, NegativeRail, QuiescentCurrent / 5.0);

            // Input stage: slew-limited transconductance into the pole node.
            double vd = ctx.V(NonInverting, Inverting) + OffsetVoltage;
            double t = Smooth.Tanh(_gm * vd / _iMax, out double dt);
            double i0 = _iMax * t;
            double g = _gm * dt;
            ctx.AddTransconductance(AnalogCircuit.Ground, _pole, NonInverting, Inverting, g);
            ctx.AddCurrent(AnalogCircuit.Ground, _pole, i0 - g * (vd - OffsetVoltage));
            ctx.AddConductance(_pole, AnalogCircuit.Ground, 1.0 / _r1);

            // The internal node saturates a little beyond the rails (no unbounded wind-up).
            double pv = ctx.V(_pole), vp = ctx.V(PositiveRail), vn = ctx.V(NegativeRail);
            {
                const double gc = 1.0;
                double up = Smooth.Softplus(pv - (vp + 1.0), 0.05, out double dup);
                double dn = Smooth.Softplus((vn - 1.0) - pv, 0.05, out double ddn);
                double ic = gc * (up - dn);
                double dPole = gc * (dup + ddn), dRp = -gc * dup, dRn = -gc * ddn;
                ctx.AddTransconductance(_pole, AnalogCircuit.Ground, _pole, AnalogCircuit.Ground, dPole);
                ctx.AddTransconductance(_pole, AnalogCircuit.Ground, PositiveRail, AnalogCircuit.Ground, dRp);
                ctx.AddTransconductance(_pole, AnalogCircuit.Ground, NegativeRail, AnalogCircuit.Ground, dRn);
                ctx.AddCurrent(_pole, AnalogCircuit.Ground, ic - dPole * pv - dRp * vp - dRn * vn);
            }

            // Output stage: rail-clamped copy of the pole voltage.
            double target = Target(pv, vp, vn, out double dP, out double dVp, out double dVn);
            _stage.OutputResistance = OutputResistance;
            _stage.SourceLimit = OutputCurrentLimit;
            _stage.SinkLimit = OutputCurrentLimit;
            _stage.SetControl(0, _pole, dP);
            _stage.SetControl(1, PositiveRail, dVp);
            _stage.SetControl(2, NegativeRail, dVn);
            _stage.Fed(vp - vn, PositiveRail, NegativeRail, ctx);
            _stage.Reconcile(ctx, BranchBase, Output, target);
            // [opamp-besleme] by the current being solved for: the last step's drew a sinking output's current from the wrong rail
            int supply = ctx.Unknown(BranchBase) >= 0.0 ? PositiveRail : NegativeRail;
            _stage.Stamp(ctx, BranchBase, supply, Output, target, 3);
        }

        public override void Accept(AcceptContext ctx)
        {
            OutputVoltage = ctx.V(Output);
            OutputCurrent = ctx.Unknown(BranchBase);
            if (IsFailed)
            {
                _lost = 0;
                return;
            }

            double target = Target(ctx.V(_pole), ctx.V(PositiveRail), ctx.V(NegativeRail), out _, out _, out _);
            double rails = ctx.V(PositiveRail, NegativeRail);
            _stage.Fed(rails, PositiveRail, NegativeRail);
            if (_stage.Update(_stage.Whole(OutputCurrent, OutputVoltage, target), OutputVoltage, target)) ctx.RequestDiscontinuity();
            _lost = rails * rails * QuiescentCurrent / 5.0 + (ctx.V(OutputCurrent >= 0.0 ? PositiveRail : NegativeRail) - OutputVoltage) * OutputCurrent;
        }

        protected internal override double HeatNow => _lost;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "VOUT", OutputVoltage);
            sink.Write(Id, "IOUT", OutputCurrent);
        }

        /// <summary>[gurultu-analizi] Input voltage noise density (V/√Hz) in its white region, from the data sheet.</summary>
        public double VoltageNoise { get; set; }

        /// <summary>[gurultu-analizi] Its 1/f corner (Hz): the density squared is e_n²·(1 + f_c/f).</summary>
        public double VoltageNoiseCorner { get; set; }

        /// <summary>[gurultu-analizi] Input current noise density (A/√Hz), the same at each input, and its 1/f corner (Hz).</summary>
        public double CurrentNoise { get; set; }

        public double CurrentNoiseCorner { get; set; }

        /// <summary>
        /// [gurultu-analizi] The input voltage noise as the input stage's current into its pole (g_m·e_n, g_m at the operating
        /// point: a saturated stage passes none), the input current noise into each input.
        /// </summary>
        public override void Noise(NoiseContext ctx)
        {
            double f = Math.Max(1e-12, ctx.Frequency);
            if (VoltageNoise > 0)
            {
                Smooth.Tanh(_gm * (ctx.V(NonInverting, Inverting) + OffsetVoltage) / _iMax, out double dt);
                double g = _gm * dt;
                ctx.Current(AnalogCircuit.Ground, _pole, g * g * VoltageNoise * VoltageNoise * (1 + VoltageNoiseCorner / f), "voltage");
            }

            if (CurrentNoise > 0)
            {
                double i2 = CurrentNoise * CurrentNoise * (1 + CurrentNoiseCorner / f);
                ctx.Current(NonInverting, AnalogCircuit.Ground, i2, "current");
                ctx.Current(Inverting, AnalogCircuit.Ground, i2, "current");
            }
        }
    }

    /// <summary>
    /// Linear voltage regulator (78xx, LM1117, AMS1117...): dropout, line/load
    /// regulation, current limit, quiescent current and thermal shutdown.
    /// </summary>
    public sealed class LinearRegulator : AnalogDevice
    {
        private readonly OutputStage _stage = new OutputStage();
        private bool _shutdown;
        private bool _setupDone;

        public LinearRegulator(string id, int input, int ground, int output, double outputVoltage) : base(id)
        {
            Input = input;
            Ground = ground;
            Output = output;
            OutputVoltage = outputVoltage;
        }

        public int Input { get; }
        public int Ground { get; }
        public int Output { get; }
        public double OutputVoltage { get; set; }
        public double Dropout { get; set; } = 2.0;
        public double CurrentLimit { get; set; } = 1.5;
        public double OutputResistance { get; set; } = 0.02;

        /// <summary>
        /// [regulator] The control loop's finite speed seen from the output (H): above the loop's crossover the output
        /// impedance rises as an inductor's would (a datasheet's "output impedance vs frequency"), so a fast load step dips
        /// the output and a small output capacitor rings with it. 0: an instant loop.
        /// </summary>
        public double OutputInductance { get; set; }

        /// <summary>
        /// [regulator] Where that rise stops (Ω): far above the crossover the loop no longer acts and the output is the
        /// pass device's own resistance, in parallel with <see cref="OutputInductance"/>; it damps a small output
        /// capacitor's ringing. 0: no limit (a pure inductance).
        /// </summary>
        public double OpenLoopResistance { get; set; }

        public double QuiescentCurrent { get; set; } = 5e-3;
        public double MaxInputVoltage { get; set; } = 35.0;
        public double ThermalResistance { get; set; } = 50.0;
        public double ThermalCapacitance { get; set; } = 0.5;
        /// <summary>The junction temperature its thermal shutdown acts at (°C); it runs again 20 K below. An LM340's is 150 °C, an NCP1117's 175 °C.</summary>
        public double ShutdownTempC { get; set; } = 150.0;

        /// <summary>[regulator-siniri] The output current its sheet promises (A); a chip gives more before it limits (<see cref="CurrentLimit"/>). 0: its limit is all that is known.</summary>
        public double RatedCurrent { get; set; }
        public ThermalState? Thermal { get; private set; }

        /// <summary>
        /// [regulator-geri] It lets current back from its output to an input that is lower, through its pass transistor's body: an
        /// LDO's and a 1117's sheet says so, a 78xx has no such way. An Arduino on USB has 4.3 V on its VIN pin by it.
        /// </summary>
        public bool PassesBack { get; set; }

        private readonly BodyDiode _back = new BodyDiode();

        /// <summary>[regulator-geri] Where the chip burns out (°C), well past its shutdown.</summary>
        public double BurntC { get; set; } = 250;

        public double Vin { get; private set; }
        public double Vout { get; private set; }
        public double Current { get; private set; }

        /// <summary>[regulator-geri] What goes back from its output to its input (A).</summary>
        public double BackCurrent { get; private set; }

        public double Power { get; private set; }
        public bool InThermalShutdown => _shutdown;

        public override bool IsNonlinear => true;

        public override int BranchCount => 1;

        public override void Setup(AnalogCircuit circuit)
        {
            if (_setupDone) return;
            _setupDone = true;
            if (ThermalResistance > 0.0) Thermal = new ThermalState(ThermalResistance, ThermalCapacitance);
        }

        public override void BeginStep(StepInfo step)
        {
            _stage.BeginStep();
            _back.BeginStep();
            _looks = 0;
        }

        private int _looks;
        private double _over, _stride;

        /// <summary>
        /// [zayif-surucu] The input over ground the output's line is laid at (V). On a weak input the solution lies on the short slope where the output
        /// follows the input, and the lines on either side of it threw each other from 4 V to −600: a step not solved by its eighth look
        /// comes nearer by strides, halved each time it turns back.
        /// </summary>
        private double LaidAt(double volts, StampContext ctx)
        {
            if (ctx.IsDc || ++_looks <= 8) return _over = volts;
            double top = OutputVoltage + Dropout + 1.0;
            volts = Math.Max(-1.0, Math.Min(top, volts));   // past either end the line is the same
            if (_looks == 9)
            {
                _over = Math.Max(-1.0, Math.Min(top, _over));
                _stride = 0.0;
                _stage.BeginStep();
            }

            double by = volts - _over;
            if (by * _stride < 0.0) _stride *= -0.5;
            else if (_stride == 0.0) _stride = Math.Sign(by) * 0.5 * (top + 1.0);
            if (Math.Abs(by) <= Math.Abs(_stride)) return _over = volts;
            ctx.LimitingApplied = true;
            return _over += _stride;
        }

        /// <summary>
        /// [regulator] The (L ∥ R_ol) part of the output impedance over a step of <paramref name="dt"/>, backward Euler:
        /// v = Z·(i − i_L,prev) with Z = (L/dt) ∥ R_ol; 0 at DC (the inductance is a short) or without one.
        /// </summary>
        private double Reactive(double dt, bool dc)
        {
            if (dc || OutputInductance <= 0.0 || !(dt > 0.0)) return 0.0;
            double g = dt / OutputInductance + (OpenLoopResistance > 0.0 ? 1.0 / OpenLoopResistance : 0.0);
            return 1.0 / g;
        }

        private double _iL;

        public override void Reset()
        {
            _shutdown = false;
            _iL = 0.0;
            _back.Reset();
            _stage.Mode = StageMode.Regulating;
            _stage.LastCurrent = 0.0;
            Thermal?.Reset(25.0);
        }

        /// <summary>A replacement part: cold, undamaged.</summary>
        public override void Repair()
        {
            base.Repair();
            _shutdown = false;
            _stage.Mode = StageMode.Regulating;
            Thermal?.Reset(25.0);
        }

        /// <summary>
        /// Smooth minimum of the set point and (Vin - dropout), never below ground; [devre-isi] nor above the input where that is
        /// below ground: a pass transistor only lets current down (fed backwards it held its output at 0 V and gave a load
        /// 0.2 A up from −5.7 V, 1.1 W out of nothing).
        /// </summary>
        private double Target(double vin, double vg, out double dVin, out double dVg)
        {
            double a = vg + OutputVoltage;
            double b = vin - Dropout;
            double sp = Smooth.Softplus(a - b, 0.03, out double ds);
            double t = a - sp;
            dVin = ds;
            dVg = 1.0 - ds;
            double least = vg - Smooth.Softplus(vg - vin, 0.03, out double byVin);
            double above = Smooth.Softplus(t - least, 0.03, out double df);
            dVin = dVin * df + (1.0 - df) * byVin;
            dVg = dVg * df + (1.0 - df) * (1.0 - byVin);
            return least + above;
        }

        public override void Stamp(StampContext ctx)
        {
            ctx.AddConductance(Output, Ground, ctx.Gmin);
            int k = BranchBase;
            if (Failure == FailureMode.Short)
            {
                ctx.AddBranchCurrent(Input, Output, k);
                ctx.AddRowNode(k, Input, 1.0);
                ctx.AddRowNode(k, Output, -1.0);
                ctx.AddMatrix(k, k, -0.5);
                return;
            }

            ctx.AddConductance(Input, Ground, QuiescentCurrent / 12.0);
            if (PassesBack && !IsFailed) _back.Stamp(ctx, Output, Input);
            if (Failure == FailureMode.Open || _shutdown)
            {
                ctx.AddBranchCurrent(Input, Output, k);
                ctx.AddMatrix(k, k, 1.0);
                return;
            }

            double vin = ctx.V(Input), vg = ctx.V(Ground), over = LaidAt(vin - vg, ctx), at = _looks <= 8 ? vin : vg + over;
            double target = Target(at, vg, out double dVin, out double dVg);
            _line = (at, vg, target, dVin, dVg);
            _stage.OutputResistance = OutputResistance;
            double z = Reactive(ctx.Dt, ctx.IsDc);
            _stage.ReactiveImpedance = z;
            _stage.ReactiveVoltage = z * _iL;
            _stage.SourceLimit = CurrentLimit;
            _stage.SinkLimit = 0.0;
            _stage.SetControl(0, Input, dVin);
            _stage.SetControl(1, Ground, dVg);
            if (at != vin) target += dVin * (vin - at);   // its line there, read at the input as it is
            _stage.Reconcile(ctx, k, Output, target);
            _stage.Stamp(ctx, k, Input, Output, target, 2);
        }

        private (double Vin, double Vg, double Target, double PerVin, double PerVg) _line;   // its set point as last stamped

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes)
        {
            if (PassesBack && !IsFailed && !_back.Holds(ctx.V(Output) - ctx.V(Input))) return false;
            if (Failure != FailureMode.None || _shutdown) return true;
            double vin = ctx.V(Input), vg = ctx.V(Ground);
            double target = Target(vin, vg, out _, out _);
            double line = _line.Target + _line.PerVin * (vin - _line.Vin) + _line.PerVg * (vg - _line.Vg);
            return Math.Abs(target - line) <= relative * Math.Abs(target) + volts &&
                   _stage.Next(_stage.Mode == StageMode.Off ? 0.0 : ctx.Unknown(BranchBase), ctx.V(Output), target) == _stage.Mode;
        }

        public override void Accept(AcceptContext ctx)
        {
            Vin = ctx.V(Input, Ground);
            Vout = ctx.V(Output, Ground);
            Current = ctx.Unknown(BranchBase);
            // [regulator] the inductance's current after this step: at DC all of it, else i_L + (dt/L)·v with v = Z·(i − i_L)
            double zl = Reactive(ctx.Dt, ctx.IsDc);
            if (zl <= 0.0 || _stage.Mode != StageMode.Regulating) _iL = Current;
            else _iL += ctx.Dt / OutputInductance * zl * (Current - _iL);
            if (!_shutdown && !IsFailed)
            {
                double target = Target(ctx.V(Input), ctx.V(Ground), out _, out _);
                if (_stage.Update(Current, ctx.V(Output), target)) ctx.RequestDiscontinuity();
            }

            // [cf-enerji-defteri] what its quiescent conductance (Iq at 12 V) draws, not Vin·Iq: the ledger found a 5 V
            // regulator reporting 15 mW more than the circuit gave it
            BackCurrent = PassesBack && !IsFailed ? _back.Current(Vout - Vin) : 0.0;
            Power = (Vin - Vout) * (Current - BackCurrent) + (Failure == FailureMode.Short ? 0.0 : Vin * Vin * QuiescentCurrent / 12.0);
            if (ctx.IsDc) return;
            Thermal?.Advance(Power, ctx.Dt, ctx.AmbientTempC);

            if (Thermal != null)
            {
                bool hot = Thermal.TemperatureC >= ShutdownTempC;
                bool cool = Thermal.TemperatureC <= ShutdownTempC - 20.0;
                if (!_shutdown && hot)
                {
                    _shutdown = true;
                    ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, EventCodes.RegulatorThermalShutdown,
                        $"ısıl kapanma: {Thermal.TemperatureC:F0} °C ({Power:F1} W)",
                        Invariant($"thermal shutdown: {Thermal.TemperatureC:F0} °C ({Power:F1} W)")));
                    ctx.RequestDiscontinuity();
                }
                else if (_shutdown && cool)
                {
                    _shutdown = false;
                    _stage.Mode = StageMode.Regulating;
                    ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.RegulatorThermalRecovered,
                        "ısıl kapanmadan çıktı (soğudu, yeniden çalışıyor)", "out of thermal shutdown (cooled, running again)"));
                    ctx.RequestDiscontinuity();
                }
            }

            // its shutdown opens its pass transistor, not what comes back through its body
            if (ctx.EnableDamage && !IsFailed && Thermal != null && Thermal.TemperatureC >= BurntC)
                Fail(FailureMode.Open, EventCodes.RegulatorBurnt, $"{Thermal.TemperatureC:F0} °C'de yandı (çıkışından girişine {BackCurrent:F1} A geçiyordu)",
                    Invariant($"burnt out at {Thermal.TemperatureC:F0} °C ({BackCurrent:F1} A went from its output back to its input)"), ctx);

            if (ctx.EnableDamage && !IsFailed && MaxInputVoltage > 0.0 && Vin > MaxInputVoltage * 1.15)
            {
                Fail(FailureMode.Short, EventCodes.RegulatorOvervoltage, $"giriş aşırı gerilimi {Vin:F1} V (en çok {MaxInputVoltage:G3} V), regülatör kısa devre oldu",
                    Invariant($"input overvoltage {Vin:F1} V (at most {MaxInputVoltage:G3} V), the regulator failed short"), ctx);
            }
        }

        protected internal override double HeatNow => Power;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "VIN", Vin);
            sink.Write(Id, "VOUT", Vout);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "P", Power);
            sink.Write(Id, "SHUTDOWN", _shutdown ? 1.0 : 0.0);
            if (Thermal != null) sink.Write(Id, "T", Thermal.TemperatureC);
        }
    }

    /// <summary>
    /// Brushed DC motor with winding resistance and inductance, back-EMF,
    /// rotor inertia, viscous and Coulomb friction, gearbox and external load
    /// torque. Electrical and mechanical equations are solved together.
    /// </summary>
    public sealed class DcMotor : AnalogDevice
    {
        private double _iPrev, _vPrev, _wPrev, _wDotPrev;
        private double _req, _veq, _alpha, _wHist;
        private double _friction;
        private double _ironPrev, _ironVoltsPrev, _ironReq, _ironVeq, _ironOhms, _eddyPrev;   // [sargi-kayip] the field in the iron

        public DcMotor(string id, int a, int b) : base(id)
        {
            A = a;
            B = b;
        }

        public int A { get; }
        public int B { get; }

        public double Resistance { get; set; } = 2.0;
        public double Inductance { get; set; } = 1e-3;

        /// <summary>
        /// [sargi-kayip] The frequency (Hz) at which the eddy currents in the motor's iron keep half of its field out: the
        /// winding's inductance is the catalogue's (measured at 1 kHz) well below it and falls to a fifth of that above, what
        /// lags being a resistance. 84 % is left at 20 kHz, half at 50 kHz, a third at 100 kHz. 0 for a winding without iron.
        /// </summary>
        public double EddyFrequency { get; set; } = 40e3;

        /// <summary>[sargi-kayip] The part of the inductance whose field goes through the iron; the rest closes in the air about the winding.</summary>
        private const double IronShare = 0.8;

        private bool Ironed => EddyFrequency > 0 && Inductance > 0;
        private double IronInductance => Ironed ? IronShare * Inductance : 0;
        private double AirInductance => Inductance - IronInductance;

        /// <summary>[sargi-kayip] What a PWM's ripple loses in the iron right now (W): eddy currents. It heats the housing's node, where the iron is.</summary>
        public double IronLoss { get; private set; }

        /// <summary>Back-EMF constant (V*s/rad) = torque constant (N*m/A).</summary>
        public double MotorConstant { get; set; } = 0.01;

        /// <summary>Rotor inertia in kg*m^2 (motor side).</summary>
        public double Inertia { get; set; } = 1e-6;
        public double ViscousFriction { get; set; } = 1e-6;
        public double CoulombFriction { get; set; }

        /// <summary>Gear reduction (motor turns per output turn).</summary>
        public double GearRatio { get; set; } = 1.0;
        public double GearEfficiency { get; set; } = 1.0;

        /// <summary>[thermal] Copper's temperature coefficient (1/K): the winding resistance rises ~0.39 %/°C.</summary>
        public double CopperTempCo { get; set; } = 0.00393;

        /// <summary>Winding resistance at its present temperature (<see cref="Resistance"/> is the 25 °C value).</summary>
        public double HotResistance => Resistance * Math.Max(0.5, 1.0 + CopperTempCo * (Thermal.TemperatureC - 25.0));

        /// <summary>Copper loss in the winding right now (W), at the hot resistance.</summary>
        /// <remarks>[devre-isi] Fed by a bridge that conducts a share of the time, the winding carries its current in that share: I²·R / s.</remarks>
        public double CopperLoss => Current * Current * HotResistance / _share;

        private double _share = 1.0;   // the share it was solved with last

        /// <summary>[devre-isi] Its turning rotor's energy and its winding's field.</summary>
        internal override double Stored => 0.5 * TotalInertia * AngularVelocity * AngularVelocity + 0.5 * AirInductance * Current * Current
            + 0.5 * IronInductance * _ironPrev * _ironPrev;

        internal override double TakenNow => Voltage * Current;   // [devre-enerjisi] (on a supply of its own, of that one)

        /// <summary>Friction loss right now (W): brushes and bearings, and a gear train's running friction (Coulomb and viscous).</summary>
        public double FrictionLoss { get; private set; }

        /// <summary>
        /// [phys] A loaded gear train's loss right now (W): what the rotor gives or gets less what the load gets or gives,
        /// (1/η − 1)·τ·ω at the output where the motor drives, (1 − η)·|τ·ω| where the load does. Heat in the gearbox.
        /// </summary>
        public double GearLoss { get; private set; }

        /// <summary>Torque applied by the mechanism at the output shaft, opposing rotation when positive (in a world what of it comes through the gears, <see cref="GearsInShaft"/>).</summary>
        public double LoadTorque { get; set; }

        /// <summary>Extra inertia of the driven mechanism at the output shaft.</summary>
        public double LoadInertia { get; set; }

        public double MaxWindingTempC { get; set; } = 130.0;

        /// <summary>
        /// [motor-thermal] The housing with its magnets and bearings: the second node of the motor's thermal model. The
        /// winding (<see cref="Thermal"/>, light: it heats in seconds at a stall) gives its copper loss to the housing through
        /// <see cref="WindingResistanceShare"/> of the motor's thermal resistance; the housing (heavy: minutes) takes the
        /// brushes', bearings' and gear train's friction too and gives it all to the air through the rest. In steady state
        /// the winding sits as hot as the one-node model put it.
        /// </summary>
        public double CaseTemperatureC { get; private set; } = 25.0;

        /// <summary>[motor-thermal] The winding-to-housing part of <see cref="ThermalState.ThermalResistance"/> (the rest: housing to air).</summary>
        public double WindingResistanceShare { get; set; } = 0.25;

        /// <summary>[motor-thermal] The winding's part of <see cref="ThermalState.ThermalCapacitance"/> (the rest: the housing).</summary>
        public double WindingCapacitanceShare { get; set; } = 0.1;

        /// <summary>[motor-isi] The plastic box its gears are in: what it holds (J/K), what goes to it from the can and from it to the air (W/K). Nothing of a motor whose gears are in its can.</summary>
        internal (double Capacity, double FromCan, double ToAir) Gearbox { get; set; }

        /// <summary>[motor-isi] The share of its friction that is in its gears.</summary>
        internal double GearFriction { get; set; }

        /// <summary>[motor-isi] What the air an outrunner's bell stirs takes of the housing at 1000 rad/s (W/K), more or less as its speed to the 0.6: a small body's in a stream.</summary>
        internal double BellCooling { get; set; }

        private double _gearboxC = 25.0;

        /// <summary>
        /// [motor-thermal] The magnets' temperature coefficient (1/K): a hot motor's flux, so its back-EMF and torque
        /// constant, drops (ferrite −0.2 %/K, the small DC motors' default; NdFeB −0.12 %/K). It spins faster unloaded and
        /// gives less torque per amp.
        /// </summary>
        public double MagnetTempCo { get; set; } = -0.002;

        /// <summary>[motor-thermal] The torque / back-EMF constant at the magnets' present temperature (V·s/rad = N·m/A).</summary>
        public double HotConstant => MotorConstant * Math.Max(0.5, 1.0 + MagnetTempCo * (CaseTemperatureC - 25.0));

        private double _k = double.NaN;   // the constant this step solves with

        /// <summary>Shaft locked by the mechanism (jam, blocked wheel): the motor stalls.</summary>
        public bool Jammed
        {
            get => _jammed;
            set
            {
                if (_jammed == value) return;
                _jammed = value;
                PendingDiscontinuity = true;
            }
        }

        private bool _jammed;
        public ThermalState Thermal { get; } = new ThermalState(15.0, 20.0);

        public double Current { get; private set; }
        public double Voltage { get; private set; }

        /// <summary>[darbe-ses] The power it takes (W) over the last milliseconds: its noise goes by it.</summary>
        internal double MeanPower { get; private set; }

        /// <summary>Motor shaft speed in rad/s.</summary>
        public double AngularVelocity => _wPrev;

        /// <summary>Output (after gearbox) speed in revolutions per minute.</summary>
        public double OutputRpm => _wPrev / GearRatio * 60.0 / (2.0 * Math.PI);

        /// <summary>Output shaft angle in radians.</summary>
        public double OutputAngle { get; private set; }

        /// <summary>What the winding's torque comes to at the output, behind the gears (N·m).</summary>
        public double OutputTorque => HotConstant * Current * GearRatio / GearShare(LoadTorque, _teeth);

        /// <summary>
        /// [disli-verim] What the rotor feels of a load at the output, over the plain ratio's share of it: 1/η where the motor drives
        /// the load, η where the load drives the motor (a weight coming down, a car running on), the teeth's friction being against
        /// the motion either way. It was 1/η for both, and a weight that drove a motor gave it more than the weight had.
        /// </summary>
        /// <param name="load">The load at the output (N·m), against a positive turn when positive.</param>
        /// <param name="teeth">Which way the teeth slide or last slid, −1 to 1 (<see cref="Slide"/>).</param>
        internal double GearShare(double load, double teeth)
        {
            double eta = Math.Max(GearEfficiency, 0.05);
            if (eta >= 1) return 1;
            double along = load < 0 ? -teeth : teeth;
            return along > 0 ? 1 + (1 / eta - 1) * along : 1 + (1 - eta) * along;
        }

        /// <summary>
        /// [disli-verim] The teeth's friction comes to be against their motion over a fifth of a radian of the rotor (a quarter of a
        /// degree behind 48:1, well inside the backlash) and stays where it was when they stop (Dahl 1968): a small weight hangs on
        /// the gears of a motor without current.
        /// </summary>
        internal static double Slide(double teeth, double turned)
        {
            double way = turned < 0 ? -1 : 1;
            return way + (teeth - way) * Math.Exp(-Math.Abs(turned) / 0.2);
        }

        private double _teeth, _shareUsed = 1;   // [disli-verim] the way the teeth slide; the load's share in the step under way

        /// <summary>[disli-verim] The gears' loss and the rotor's dry friction are the shaft's in the bodies' solve (a world's motor, Mechanics/PhysicsScene.GearLoss.cs): here there is neither.</summary>
        internal bool GearsInShaft { get; set; }

        // [motor-durma] The rotor's dry friction over the step (N·m): what brings the rotor to rest by the step's end, at most what the
        // brushes and bearings make. A curve through zero speed let a parked car creep down a slope and rattled a light rotor.
        private double _dry;
        private bool _stands;

        /// <summary>[disli-verim] The share the circuit solves its rotor with.</summary>
        private double LoadShare(double load, double teeth) => GearsInShaft ? 1 : GearShare(load, teeth);

        public override int BranchCount => 3;
        public override bool IntegratesInBranches => true;   // [durum-hata] its current, its speed and the current its iron's field stands for

        /// <summary>Fills the model from typical datasheet numbers.</summary>
        public void SetFromDatasheet(double ratedVoltage, double noLoadRpm, double noLoadCurrent, double stallCurrent,
            double gearRatio = 1.0, double inductance = 1e-3)
        {
            GearRatio = gearRatio;
            Resistance = ratedVoltage / stallCurrent;
            double w0 = noLoadRpm * gearRatio * 2.0 * Math.PI / 60.0;
            MotorConstant = (ratedVoltage - noLoadCurrent * Resistance) / w0;
            ViscousFriction = MotorConstant * noLoadCurrent / w0 * 0.5;
            CoulombFriction = MotorConstant * noLoadCurrent * 0.5;
            Inductance = inductance;
            // a mechanical time constant of 20 ms where the rotor's inertia is not given. [kucuk-rotor] No floor of 1e-7 kg·m²
            // under it any more (it was there for the old hand-over with the bodies, which a light rotor upset): a micro
            // gear motor's rotor is a hundredth of that, and behind 100:1 the floor made it take 0.58 s to come up to speed.
            Inertia = Math.Max(1e-9, MotorConstant * MotorConstant * 0.02 / Resistance);
        }

        private double TotalInertia => Inertia + LoadInertia / (GearRatio * GearRatio);

        /// <summary>
        /// [rotor-satir] The rotor (and any <see cref="LoadInertia"/>) as the output shaft feels it (kg·m²): through the gear
        /// ratio squared and the gear's loss, as the model itself takes its load.
        /// </summary>
        public double OutputInertia => TotalInertia * GearRatio * GearRatio / LoadShare(LoadTorque, _teeth);

        /// <summary>[rotor-tepki] The rotor's own angular momentum for each rad/s of the output shaft (kg·m²): it turns <see cref="GearRatio"/> times as fast.</summary>
        public double OutputSpin => Inertia * GearRatio;

        private double _freeGain;   // [rotor-satir] see TakeFreeGain
        private double _loadUsed;   // the load torque the step under way was begun with (N·m at the output)

        /// <summary>
        /// [rotor-satir] How much speed the output shaft would have gained since this was last asked had it carried no load
        /// (rad/s): what the model's rotor gained, and what the load it was given took from it. The mechanism lets the rotor
        /// go that far on its own and takes its share (the joint's DriveInertia); asking sets it back to nothing.
        /// </summary>
        public double TakeFreeGain()
        {
            double gain = _freeGain;
            _freeGain = 0;
            return gain;
        }

        /// <summary>
        /// [surulen-motor] Its leads are off the circuit: on a supply of its own of this voltage (V), or, NaN, on none, its shaft turned
        /// from outside. Null: it is in the circuit. Driven so from the API it had gone on taking from the circuit beside it, burnt
        /// its winding there against a shaft that turned the other way, and emptied the battery.
        /// </summary>
        public double? Bench
        {
            get => _bench;
            set
            {
                if (_bench.HasValue != value.HasValue) PendingDiscontinuity = true;
                _bench = value;
                if (value == null) _benchAmperes = 0;
            }
        }

        private double? _bench;
        private double _benchAmperes;

        /// <summary>[surulen-motor] The mechanism turned its shaft at this speed (rad/s at the output): what its own supply gives it at that.</summary>
        public void OnBench(double speed)
        {
            LoadTorque = 0;
            _wPrev = Jammed ? 0 : speed * GearRatio;
            _wDotPrev = 0;
            _benchAmperes = _bench is double volts && !double.IsNaN(volts) && Failure != FailureMode.Open ? (volts - HotConstant * _wPrev) / Math.Max(1e-9, HotResistance) : 0;
        }

        private double _shaftImpulse, _shaftSeconds;   // [rotor-satir] what the shaft took over the bodies' steps since the circuit's last
        private bool _shaftOpen;                        // those steps are still being gathered: no circuit step has begun since

        /// <summary>
        /// [rotor-satir] The mechanism has solved a step with the rotor's inertia in it: its shaft ended
        /// <paramref name="ahead"/> (rad/s at the output) from where the model stood then, and took
        /// <paramref name="loadTorque"/> (N·m) from the motor over <paramref name="seconds"/>. The model moves by as much
        /// and goes on under that load (it may have run on meanwhile, the bodies stepping beside the circuit: what it gained
        /// since stays). Where the bodies take several steps in one of the circuit's, the load is their mean: the last of
        /// them alone took nothing, the rotor's gain having gone to the first.
        /// </summary>
        public void Shaft(double ahead, double loadTorque, double seconds = 0)
        {
            if (seconds > 0)
            {
                if (!_shaftOpen)
                {
                    _shaftImpulse = _shaftSeconds = 0;
                    _shaftOpen = true;
                }

                _shaftImpulse += loadTorque * seconds;
                _shaftSeconds += seconds;
                loadTorque = _shaftImpulse / _shaftSeconds;
            }

            LoadTorque = loadTorque;
            if (Jammed) return;
            double w = _wPrev + ahead * GearRatio, k = double.IsNaN(_k) ? HotConstant : _k;
            double load = LoadTorque * LoadShare(LoadTorque, _teeth) / GearRatio;
            _wPrev = w;
            _wDotPrev = TotalInertia > 0.0 ? (k * _iPrev - ViscousFriction * w - load) / TotalInertia : 0.0;
        }

        /// <summary>
        /// [bridge] The H-bridge outputs that feed this motor, straight or through a cable or a shunt. While a bridge coasts
        /// part of each PWM period (fast decay), the motor's current flows only while it conducts and falls to zero in the
        /// pauses (as at analogWrite's hundreds of hertz on a small motor): averaged, the whole loop, the winding as much as
        /// the switches, carries current only that share of the time, so the winding's resistance (and its inductance's
        /// companion) is taken over that share as the bridge takes its own.
        /// </summary>
        private readonly System.Collections.Generic.List<AveragedPwmDriver> _bridges = new System.Collections.Generic.List<AveragedPwmDriver>();

        public override void Setup(AnalogCircuit circuit)
        {
            _bridges.Clear();
            var ends = new System.Collections.Generic.HashSet<int> { A, B };
            foreach (var dev in circuit.Devices)
                if (dev is Resistor r && r.Resistance < 1.0 && (r.A == A || r.A == B || r.B == A || r.B == B)) { ends.Add(r.A); ends.Add(r.B); }
            foreach (var dev in circuit.Devices)
                if (dev is AveragedPwmDriver d && d.Coasts && d.Output > 0 && ends.Contains(d.Output))
                {
                    _bridges.Add(d);
                    d.FeedsMotor = true;
                }
        }

        /// <summary>[bridge] The share of the time the bridges feeding it conduct (1 without a bridge).</summary>
        private double Conducting()
        {
            if (_bridges.Count == 0) return 1.0;
            double share = 0;
            foreach (var d in _bridges) share = Math.Max(share, d.CarryingShare);
            return Math.Max(1e-3, Math.Min(1.0, share));
        }

        public override void Reset()
        {
            _iPrev = _vPrev = _wPrev = _wDotPrev = _ironPrev = _ironVoltsPrev = _eddyPrev = _benchAmperes = MeanPower = 0.0;
            _bench = null;
            _teeth = 0;
            OutputAngle = 0.0;
            Thermal.Reset(25.0);
            CaseTemperatureC = 25.0;
            _caseReady = false;
        }

        /// <summary>A replacement part: cold, undamaged.</summary>
        public override void Repair()
        {
            base.Repair();
            Thermal.Reset(25.0);
            CaseTemperatureC = 25.0;
            _caseReady = false;
        }

        private bool _caseReady, _caseDriven;

        /// <summary>[motor-thermal] The housing's temperature from a world's thermal network (its can node): the magnets follow it.</summary>
        public void DriveCaseTemperature(double temperatureC)
        {
            CaseTemperatureC = temperatureC;
            _caseDriven = true;
        }

        /// <summary>
        /// [motor-thermal] One step of the two-node network, implicit (stable at any step): the winding takes the copper
        /// loss, the housing the friction losses; winding → housing → air.
        /// </summary>
        private void AdvanceThermal(double copper, double friction, double gears, double dt, double ambientC)
        {
            if (Thermal.Driven)
            {
                if (!_caseDriven) CaseTemperatureC = Thermal.TemperatureC;   // a world's thermal network holds the motor
                return;
            }

            if (!_caseReady || !Thermal.Initialized)
            {
                if (!Thermal.Initialized) Thermal.Reset(ambientC);
                CaseTemperatureC = _gearboxC = Thermal.TemperatureC;
                _caseReady = true;
            }

            double r = Thermal.ThermalResistance, c = Thermal.ThermalCapacitance;
            if (dt <= 0.0 || r <= 0.0) return;
            double rwc = Math.Max(1e-6, WindingResistanceShare * r), rca = Math.Max(1e-6, r - rwc);
            double cw = Math.Max(1e-9, WindingCapacitanceShare * c), cc = Math.Max(1e-9, c - cw);
            double tw = Thermal.TemperatureC, tc = CaseTemperatureC;
            double shed = 1 / rca;
            if (BellCooling > 0) shed += BellCooling * Math.Pow(Math.Abs(AngularVelocity) / 1000, 0.6);   // [motor-isi]
            var (held, clip, open) = Gearbox;
            double box = 0, warmed = 0, heat = friction + gears;
            if (held > 0)
            {
                // [motor-isi] the gearbox, solved with the other two: its own row put into the can's
                double inGears = GearFriction * friction + gears;
                shed -= 1 / (1 / clip + 1 / open);
                heat -= inGears;
                box = held / dt + clip + open;
                warmed = held / dt * _gearboxC + inGears + open * ambientC;
            }

            double a11 = cw / dt + 1 / rwc, a12 = -1 / rwc, b1 = cw / dt * tw + copper;
            double a21 = -1 / rwc, a22 = cc / dt + 1 / rwc + shed, b2 = cc / dt * tc + heat + ambientC * shed;
            if (held > 0)
            {
                a22 += clip - clip * clip / box;
                b2 += clip * warmed / box;
            }

            double det = a11 * a22 - a12 * a21;
            Thermal.Set((b1 * a22 - a12 * b2) / det);
            CaseTemperatureC = (a11 * b2 - a21 * b1) / det;
            if (held > 0) _gearboxC = (warmed + clip * CaseTemperatureC) / box;
        }

        public override void BeginStep(StepInfo step)
        {
            _k = HotConstant;   // [motor-thermal] the magnets as warm as the housing is now
            _loadUsed = LoadTorque;
            if (!step.IsDc) _shaftOpen = false;   // [rotor-satir] the bodies' next steps begin a new mean
            _shareUsed = LoadShare(LoadTorque, _teeth);
            _ironOhms = 2 * Math.PI * EddyFrequency * IronInductance;
            if (step.IsDc)
            {
                _req = _ironReq = 0.0;
                _veq = _ironVeq = 0.0;
                _alpha = 0.0;
                _wHist = 0.0;
            }
            else if (step.Trapezoidal)
            {
                _req = 2.0 * AirInductance / step.Dt;
                _veq = -_req * _iPrev - _vPrev;
                _ironReq = 2.0 * IronInductance / step.Dt;
                _ironVeq = -_ironReq * _ironPrev - _ironVoltsPrev;
                _alpha = 2.0 / step.Dt;
                _wHist = TotalInertia * (_alpha * _wPrev + _wDotPrev);
            }
            else
            {
                _req = AirInductance / step.Dt;
                _veq = -_req * _iPrev;
                _ironReq = IronInductance / step.Dt;
                _ironVeq = -_ironReq * _ironPrev;
                _alpha = 1.0 / step.Dt;
                _wHist = TotalInertia * _alpha * _wPrev;
            }

            double turns = _wHist + K * _iPrev, load = LoadTorque / GearRatio, most = step.IsDc || GearsInShaft || Jammed ? 0 : CoulombFriction;
            if (most > 0 && load != 0)
            {
                // a rotor that comes to rest in this step: its gears hold with any share from η to 1/η, the one nearest to the last that does
                double eta = Math.Max(0.05, Math.Min(1, GearEfficiency)), from = (turns - most) / load, to = (turns + most) / load;
                double holds = Math.Max(Math.Min(from, to), Math.Min(Math.Max(from, to), _shareUsed));
                if (holds >= eta && holds <= 1 / eta) _shareUsed = holds;
            }

            load *= _shareUsed;
            _stands = most > 0 && Math.Abs(turns - load) <= most * (1 + 1e-9);
            _dry = Math.Max(-most, Math.Min(most, turns - load));
            _friction = _dry + load;
        }

        public override void Stamp(StampContext ctx)
        {
            int ki = BranchBase, kw = BranchBase + 1, kf = BranchBase + 2;
            bool open = Failure == FailureMode.Open || _bench != null;

            // [sargi-kayip] the iron's field changes by what the eddy currents, in parallel with it, leave to it: Re (i - f) = Lf df/dt
            ctx.AddMatrix(kf, kf, _ironOhms > 0 ? -(_ironOhms + _ironReq) : -1.0);
            ctx.AddMatrix(kf, ki, _ironOhms > 0 ? _ironOhms : 1.0);
            ctx.AddRhs(kf, _ironVeq);

            ctx.AddBranchCurrent(A, B, ki);
            if (open)
            {
                ctx.AddMatrix(ki, ki, 1.0);
                _share = 1;
            }
            else
            {
                // V(A) - V(B) - ((R + Req) i + Re (i - f)) / s - Ke w = Veq / s, s the share of the time a feeding bridge conducts
                double s = Conducting();
                _share = s;
                ctx.AddRowNode(ki, A, 1.0);
                ctx.AddRowNode(ki, B, -1.0);
                ctx.AddMatrix(ki, ki, -(HotResistance + _req + _ironOhms) / s);
                ctx.AddMatrix(ki, kf, _ironOhms / s);
                ctx.AddMatrix(ki, kw, -K);
                ctx.AddRhs(ki, _veq / s);
            }

            if (Jammed)
            {
                // Shaft mechanically locked: w = 0, the winding sees stall current.
                ctx.AddMatrix(kw, kw, 1.0);
                return;
            }

            if (_bench != null)
            {
                ctx.AddMatrix(kw, kw, 1.0);   // the bodies turn it
                ctx.AddRhs(kw, _wPrev);
                return;
            }

            // (J alpha + b) w - Kt i = J history - friction
            ctx.AddMatrix(kw, kw, TotalInertia * _alpha + ViscousFriction + (ctx.IsDc ? 1e-9 : 0.0));
            ctx.AddMatrix(kw, ki, -K);
            ctx.AddRhs(kw, _wHist - _friction);
        }

        public override void Accept(AcceptContext ctx)
        {
            double i = ctx.Unknown(BranchBase);
            double w = ctx.Unknown(BranchBase + 1);
            double v = ctx.V(A, B);
            double share = _share;
            double vL = share < 1.0 ? share * (v - K * w) - HotResistance * i : v - HotResistance * i - K * w;   // [bridge] the winding's own drop
            double wDot = TotalInertia > 0.0
                ? (K * i - ViscousFriction * w - _friction) / TotalInertia
                : 0.0;

            if (!ctx.IsDc) OutputAngle += 0.5 * (w + _wPrev) * ctx.Dt / GearRatio;
            // [rotor-satir] what the shaft would have gained unloaded: the rotor's own gain and what the load took from it
            if (!ctx.IsDc && !Jammed && TotalInertia > 0) _freeGain += (w - _wPrev) / GearRatio + _loadUsed * _shareUsed * ctx.Dt / (TotalInertia * GearRatio * GearRatio);
            _iPrev = i;
            _ironPrev = _ironOhms > 0 ? ctx.Unknown(BranchBase + 2) : i;
            double eddy = ctx.IsDc ? 0.0 : i - _ironPrev;
            IronLoss = _ironOhms * (_eddyPrev * _eddyPrev + _eddyPrev * eddy + eddy * eddy) / 3 / share;   // over the step: it dies away in microseconds
            _eddyPrev = eddy;
            _ironVoltsPrev = _ironOhms * eddy;
            _vPrev = ctx.IsDc ? 0.0 : vL - _ironVoltsPrev;
            double turned = 0.5 * (w + _wPrev);
            _wPrev = w;
            _wDotPrev = ctx.IsDc || _stands ? 0.0 : wDot;   // [motor-durma] at rest: the stop's own deceleration is over
            Current = i;
            Voltage = v;
            if (_bench is double bench)
            {
                _vPrev = _wDotPrev = 0.0;
                i = Current = _benchAmperes;
                Voltage = double.IsNaN(bench) ? K * w : bench;   // open, its leads show what it makes as it is turned
            }

            MeanPower = ctx.IsDc ? Voltage * Current : HeardNoise.Over(MeanPower, Voltage * Current, ctx.Dt);
            if (ctx.IsDc) return;
            // Only the motor's own friction is heat here; the load torque is shaft power delivered to the load.
            FrictionLoss = Math.Abs(_dry * turned) + ViscousFriction * w * w;
            GearLoss = _loadUsed * w / GearRatio * (_shareUsed - 1);
            if (_bench is double.NaN) FrictionLoss = GearLoss = 0;   // what turns it from outside
            _teeth = Slide(_teeth, w * ctx.Dt);
            AdvanceThermal(CopperLoss, FrictionLoss + IronLoss, GearLoss, ctx.Dt, ctx.AmbientTempC);   // [motor-thermal]
            if (ctx.EnableDamage && !IsFailed && Thermal.TemperatureC > MaxWindingTempC)
            {
                Fail(FailureMode.Open, EventCodes.MotorWindingBurnt, $"sargı {Thermal.TemperatureC:F0} °C'de yandı ({Math.Abs(i):F2} A, motor zorlanıyor/kilitli olabilir)",
                    Invariant($"winding burnt out at {Thermal.TemperatureC:F0} °C ({Math.Abs(i):F2} A; the motor may be overloaded or stalled)"), ctx);
            }
        }

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "RPM", OutputRpm);
            sink.Write(Id, "ANGLE", OutputAngle);
            sink.Write(Id, "TORQUE", OutputTorque);
            sink.Write(Id, "T", Thermal.TemperatureC);
            sink.Write(Id, "TCASE", CaseTemperatureC);   // [motor-thermal]
        }

        /// <summary>The constant this step solves with (the magnets' temperature at its start).</summary>
        private double K => double.IsNaN(_k) ? HotConstant : _k;
    }

    /// <summary>Electromechanical relay: inductive coil, pull-in/drop-out hysteresis, operate delay, COM/NO/NC contacts.</summary>
    public sealed class Relay : AnalogDevice
    {
        private Inductor? _coil;
        private Resistor? _coilR;
        private Switch? _no;
        private Switch? _nc;
        private bool _energized;
        private double _pendingSince = -1.0;
        private bool _setupDone;

        // [role-gecis] its moving contact on its way: whether it has left the one it rested on, how long it has flown (s), whether the coil still sends it over
        private bool _away, _over;
        private double _flown;

        public Relay(string id, int coilA, int coilB, int common, int normallyOpen, int normallyClosed) : base(id)
        {
            CoilA = coilA;
            CoilB = coilB;
            Common = common;
            NormallyOpen = normallyOpen;
            NormallyClosed = normallyClosed;
        }

        public int CoilA { get; }
        public int CoilB { get; }
        public int Common { get; }
        public int NormallyOpen { get; }
        public int NormallyClosed { get; }

        public double CoilResistance { get; set; } = 70.0;
        public double CoilInductance { get; set; } = 0.1;

        /// <summary>[role-bobini] The voltage its coil is wound for (V); 0: not told.</summary>
        public double CoilVoltage { get; set; }

        /// <summary>[role-bobini] What its coil may have on it all day (V): 130 % of its rated voltage (Songle SRD, Panasonic JS); 0: not told.</summary>
        public double MaxCoilVoltage => 1.3 * CoilVoltage;

        /// <summary>
        /// [role-bobini] How much a watt in its coil warms it (K/W): between what Panasonic measured inside a relay of this size at its
        /// rated voltage (84) and at half as much again (68).
        /// </summary>
        public double CoilThermalResistance { get; set; } = 75;

        /// <summary>[role-bobini] The temperature its coil's wire gives way at: polyurethane enamel as relays are wound with (Elektrisola P155, 0.05 mm: 225 °C).</summary>
        public double MaxCoilTempC { get; set; } = 225;

        /// <summary>[role-bobini] Its coil's temperature.</summary>
        public ThermalState? Thermal => _coilR?.Thermal;

        /// <summary>[role-bobini] The voltage its coil's copper takes now (V).</summary>
        public double CoilVoltageNow => _coilR?.Voltage ?? 0;
        public double PullInCurrent { get; set; } = 0.05;
        public double DropOutCurrent { get; set; } = 0.015;
        public double OperateTime { get; set; } = 5e-3;
        public double ContactResistance { get; set; } = 0.05;

        /// <summary>[ark-gerilimi] How far apart its open contacts stand (m): what the arc of the load such a relay is sold for, 10 A at 30 V DC, needs to go out.</summary>
        public double ContactGap { get; set; } = 0.7e-3;

        /// <summary>
        /// [role-gecis] How long its common contact touches neither of the others on its way over (s): the gap at the speed its
        /// contacts part with. The operate time ends as it arrives (makers count to the closing contact's first touch), so the other
        /// one opens this much earlier.
        /// </summary>
        public double TransferTime => Math.Min(OperateTime, ContactGap / Math.Max(1e-6, _no?.OpeningSpeed ?? 0.5));

        /// <summary>[kontak-sicramasi] How long the contact the coil closes bounces (s, on average); the one its spring closes 2.6 times as long (measured: 0.4–1.1 ms against 2.3–2.9).</summary>
        public double BounceTime { get; set; }

        /// <summary>[kontak-siniri] The current its contacts are sold to carry (A, 0: not told).</summary>
        public double RatedCurrent { get; set; }

        /// <summary>[kontak-siniri] What its contacts carry now: the larger of the two (A).</summary>
        public double ContactCurrent => _no == null ? 0 : Math.Max(Math.Abs(_no.Current), Math.Abs(_nc!.Current));

        public bool Energized => _energized;
        public double CoilCurrent => _coil?.Current ?? 0.0;

        public override void Setup(AnalogCircuit circuit)
        {
            if (_setupDone) return;
            _setupDone = true;
            int mid = circuit.InternalNode(Id, "coil");
            _coilR = circuit.Add(new CoilWire(this, CoilA, mid));
            _coil = circuit.Add(new Inductor(Id + "#lcoil", mid, CoilB, CoilInductance) { SeriesResistance = 0.0 });
            _no = circuit.Add(new Switch(Id + "#no", Common, NormallyOpen, false) { OnResistance = ContactResistance, Travel = ContactGap, BounceTime = BounceTime });
            _nc = circuit.Add(new Switch(Id + "#nc", Common, NormallyClosed, true) { OnResistance = ContactResistance, Travel = ContactGap, BounceTime = 2.6 * BounceTime });
            _coilR.ToldBy = _no.ToldBy = _nc.ToldBy = this;
        }

        /// <summary>[role-bobini] Its coil's copper: it warms, its resistance rises, and at the end its enamel lets go.</summary>
        private sealed class CoilWire : Resistor
        {
            private readonly Relay _of;

            public CoilWire(Relay of, int a, int b) : base(of.Id + "#rcoil", a, b, of.CoilResistance)
            {
                _of = of;
                (TempCoefficient, MaxTempC) = (3.93e-3, of.MaxCoilTempC);
            }

            public override void Setup(AnalogCircuit circuit)
            {
                if (_of.CoilThermalResistance > 0) Thermal ??= new ThermalState(_of.CoilThermalResistance, 180 / _of.CoilThermalResistance);   // about three minutes
            }

            protected override void Burn(AcceptContext ctx) =>
                Fail(FailureMode.Open, EventCodes.RelayCoilBurnt, $"bobini {Thermal!.TemperatureC:F0} °C'de yandı ({Math.Abs(Voltage):F1} V{(_of.CoilVoltage > 0 ? $", anma {_of.CoilVoltage:G3} V" : string.Empty)})",
                    Invariant($"its coil burnt out at {Thermal.TemperatureC:F0} °C ({Math.Abs(Voltage):F1} V") + (_of.CoilVoltage > 0 ? Invariant($", rated {_of.CoilVoltage:G3} V)") : ")"), ctx);
        }

        public override void Reset()
        {
            _energized = _away = _over = false;
            _pendingSince = -1.0;
            _flown = 0;
            if (_no != null) _no.Closed = false;
            if (_nc != null) _nc.Closed = true;
        }

        /// <summary>[ariza-api] The contacts that are gone; null: both are there.</summary>
        internal Switch? Burnt => _no is { IsFailed: true } ? _no : _nc is { IsFailed: true } ? _nc : null;

        /// <summary>[kontak-yeni] A replacement relay: its coil and its contacts are new too.</summary>
        public override void Repair()
        {
            base.Repair();
            _no?.Repair();
            _nc?.Repair();
            _coilR?.Repair();
            _coil?.Repair();
        }

        public override void Stamp(StampContext ctx) { }

        public override void Accept(AcceptContext ctx)
        {
            // [parca-degistir] its coil and its contacts are its own: a relay whose contacts had burnt away said it was whole
            if (!IsFailed && (_no!.IsFailed || _nc!.IsFailed || _coilR!.IsFailed)) FailsWith(_no.IsFailed ? _no : _nc!.IsFailed ? _nc : _coilR!);
            double i = Math.Abs(ctx.Unknown(_coil!.BranchBase));   // [role-calisma] the coil itself takes this current after its relay
            // [role-gecis] the nearer its armature comes to the coil the less current holds it, from pull-in to drop-out along its way
            double way = _away ? Math.Min(1, _flown / Math.Max(1e-9, TransferTime)) : 0;
            bool want = _energized ? i > DropOutCurrent + (PullInCurrent - DropOutCurrent) * way : i >= PullInCurrent - (PullInCurrent - DropOutCurrent) * way;
            bool over = _over;
            _over = want != _energized;
            if (ctx.IsDc)
            {
                if (_over) SetContacts(want, ctx);
                return;
            }

            if (_away)
            {
                // [role-gecis] between the two: on to the other one, or back to where it came from when the coil thought better of it
                _flown += over ? ctx.Dt : -ctx.Dt;
                if (over && _flown >= TransferTime - 1e-12) SetContacts(!_energized, ctx);
                else if (!over && _flown <= 1e-12)
                {
                    (_energized ? _no : _nc)!.Closed = true;
                    _away = false;
                    ctx.RequestDiscontinuity();
                }

                return;
            }

            if (!_over)
            {
                _pendingSince = -1.0;
                return;
            }

            if (_pendingSince < 0.0) _pendingSince = ctx.Time;
            if (ctx.Time - _pendingSince < OperateTime - TransferTime - 1e-12) return;
            (_energized ? _no : _nc)!.Closed = false;
            _away = true;
            _flown = 0;
            ctx.RequestDiscontinuity();
        }

        public override double NextBreakpoint(double time) =>
            _away ? time + Math.Max(1e-9, _over ? TransferTime - _flown : _flown)
            : _pendingSince >= 0.0 && _pendingSince + OperateTime - TransferTime > time ? _pendingSince + OperateTime - TransferTime : double.PositiveInfinity;

        private void SetContacts(bool energized, AcceptContext ctx)
        {
            _energized = energized;
            _away = _over = false;
            _flown = 0;
            _pendingSince = -1.0;
            _no!.Closed = energized;
            _nc!.Closed = !energized;
            ctx.RequestDiscontinuity();
            ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, energized ? EventCodes.RelayPulledIn : EventCodes.RelayReleased,
                energized ? "çekti" : "bıraktı", energized ? "pulled in" : "released"));
        }

        /// <summary>[devre-isi] Its coil's and its contacts': they are devices of their own in the circuit, but no part's.</summary>
        protected internal override double HeatNow => _coilR == null ? 0.0 : _coilR.HeatNow + _no!.HeatNow + _nc!.HeatNow;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "ICOIL", CoilCurrent);
            sink.Write(Id, "ON", _energized ? 1.0 : 0.0);
        }
    }

    public enum PinMode
    {
        Input,
        InputPullup,
        OutputLow,
        OutputHigh
    }

    /// <summary>
    /// Microcontroller GPIO pin: push-pull driver with output resistance from the
    /// supply rail, high-impedance input, optional pull-up, Schmitt-trigger read
    /// with hysteresis and absolute-maximum current damage.
    /// </summary>
    public sealed class DigitalPin : AnalogDevice
    {
        private PinMode _mode = PinMode.Input;
        private bool _level;

        public DigitalPin(string id, int pin, int supply, int ground) : base(id)
        {
            Pin = pin;
            Supply = supply;
            Ground = ground;
        }

        public int Pin { get; }
        public int Supply { get; }
        public int Ground { get; }

        public double DriveResistance { get; set; } = 25.0;
        public double PullupResistance { get; set; } = 35e3;
        public double InputLeakage { get; set; } = 1e-8;
        public double AbsoluteMaxCurrent { get; set; } = 0.04;

        /// <summary>[pnp-cikis] Set for a protected output that only gives ("PNP"), as a PLC's: high joins it to the supply, low leaves it free. Null: it drives both ways.</summary>
        public HighSide? HighSide { get; set; }

        public ThermalState? Thermal => HighSide?.Thermal;

        public override bool IsNonlinear => HighSide != null;

        internal override bool TellsIfHeld => HighSide != null;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes) =>
            HighSide == null || Failure != FailureMode.None || HighSide.Holds(ctx.V(Supply) - ctx.V(Pin), EffectiveMode == PinMode.OutputHigh, DriveResistance);

        /// <summary>[pin-koruma] What it does with a voltage outside its supply. Null: not told, it takes any.</summary>
        public PinProtection? Protection
        {
            get => Guard?.Of;
            set => Guard = value == null ? null : new PinGuard(value);
        }

        /// <summary>[pin-koruma] Its protection at work.</summary>
        public PinGuard? Guard { get; private set; }

        /// <summary>[pin-koruma] What flows into the chip through the pin's protection now (A): above its supply, or under 0 out of its ground.</summary>
        public double ProtectionCurrent => Guard?.Current ?? 0.0;

        /// <summary>[pin-koruma] How long it has been given more than it may take, and less than its ground (s).</summary>
        public double OverTime => Guard?.OverTime ?? 0.0;

        public double UnderTime => Guard?.UnderTime ?? 0.0;

        public PinMode Mode
        {
            get => _mode;
            set
            {
                if (_mode == value) return;
                bool unseen = Unseen(_mode, value);
                _mode = value;
                if (!unseen) PendingDiscontinuity = true;
            }
        }

        /// <summary>[bos-uc] The compiler put it on no net: a pin of a board that nothing is wired to.</summary>
        internal bool OnNoNet { get; set; }

        private bool _alone, _reachedSupply;

        /// <summary>
        /// [bos-uc] It is on no net and the solver has found no other device on its node: what it drives reaches nothing but its
        /// own leakage. Such a pin's levels change nothing the circuit has to be solved for, so no step ends at their edges and
        /// none restarts for them; the edges themselves are still told with their times (<see cref="TakeEdges"/>). A sketch's
        /// serial line on a free TX pin had two hundred and seventy restarts of a car's whole circuit in four milliseconds.
        /// </summary>
        internal bool Alone
        {
            get => _alone;
            set
            {
                _alone = value;
                if (!value) _reachedSupply = false;
            }
        }

        /// <summary>
        /// [bos-uc] Whether going from one mode to the other is seen by nothing in the circuit: both drive the pin and it is
        /// alone. The first rise is not: a circuit solved in parts joins the pin to its supply's part then.
        /// </summary>
        private bool Unseen(PinMode from, PinMode to) =>
            _alone && _reachedSupply && Failure == FailureMode.None && _pwmFrequency <= 0.0 &&
            from is PinMode.OutputHigh or PinMode.OutputLow && to is PinMode.OutputHigh or PinMode.OutputLow;

        public double Voltage { get; private set; }

        /// <summary>Current flowing out of the pin into the external circuit.</summary>
        public double Current { get; private set; }

        /// <summary>Logic level as the input buffer reads it (Schmitt trigger, 0.3/0.6 Vcc).</summary>
        public bool DigitalValue => _level;

        /// <summary>
        /// [uart-rx] When on, every change of <see cref="DigitalValue"/> is kept with the time the voltage crossed the
        /// threshold (interpolated inside the step), for a receiver that must know the line between its looks.
        /// </summary>
        public bool RecordEdges { get; set; }

        private readonly List<(double Time, bool Level)> _edges = new List<(double, bool)>();

        /// <summary>[cip-onde] Whether <see cref="TakeEdges"/> has any to give.</summary>
        internal bool HasEdges => _edges.Count > 0;

        /// <summary>[uart-rx] The level changes since the last call, oldest first.</summary>
        public List<(double Time, bool Level)> TakeEdges()
        {
            var taken = new List<(double, bool)>(_edges);
            _edges.Clear();
            return taken;
        }

        private double _pwmFrequency;
        private double _pwmDuty;
        private double _pwmStart;
        private bool _pwmHigh;

        public double PwmFrequency => _pwmFrequency;
        public double PwmDuty => _pwmDuty;
        public bool PwmActive => _pwmFrequency > 0.0;

        // [h13] driving its PWM by its average now (the fast mode)
        private bool _averaged;

        /// <summary>[h13] Whether it drives its PWM's average now: on, between full off and full on.</summary>
        public bool DrivingAverage => _averaged && _pwmFrequency > 0.0 && _pwmDuty > 0.0 && _pwmDuty < 1.0;

        /// <summary>
        /// [h13-darbe] The high time of each pulse it sends by its average (s), or NaN: in the fast mode a servo's or an ESC's
        /// pulses reach it as their mean voltage, with no edges to time, and a car's steering servo stood still while its sketch
        /// steered. What reads pulses takes their width from the pin that drives them.
        /// </summary>
        public double AveragedPulse => DrivingAverage ? _pwmDuty / _pwmFrequency : double.NaN;

        /// <summary>
        /// [h13-darbe] The pin of <paramref name="circuit"/> that drives <paramref name="node"/>, or null: on the node itself or
        /// nearest through wires, traces and series resistors (up to 1 kΩ each, six of them), not through the ground.
        /// </summary>
        public static DigitalPin? Driving(AnalogCircuit? circuit, int node)
        {
            if (circuit == null || node < 0) return null;
            var pins = new Dictionary<int, DigitalPin>();
            foreach (var d in circuit.Devices)
                if (d is DigitalPin p && p.Pin >= 0 && !pins.ContainsKey(p.Pin)) pins[p.Pin] = p;
            return Nearest(circuit, node, pins, 1000, 6, out var found) ? found : null;
        }

        /// <summary>
        /// [adim-kaybi] What of <paramref name="ends"/> (by its node) is nearest to <paramref name="node"/>: on it, or through wires, traces and
        /// series resistors of up to <paramref name="ohms"/> each, <paramref name="most"/> of them; not through the ground.
        /// </summary>
        internal static bool Nearest<T>(AnalogCircuit circuit, int node, IReadOnlyDictionary<int, T> ends, double ohms, int most, out T found)
        {
            found = default!;
            if (node < 0) return false;
            var links = new Dictionary<int, List<int>>();
            void Link(int a, int b)
            {
                if (!links.TryGetValue(a, out var l)) links[a] = l = new List<int>();
                l.Add(b);
            }

            foreach (var d in circuit.Devices)
            {
                if (d is not Resistor r || r.A < 0 || r.B < 0 || r.Resistance > ohms) continue;
                Link(r.A, r.B);
                Link(r.B, r.A);
            }

            var seen = new HashSet<int> { node };
            var ring = new List<int> { node };
            for (int depth = 0; depth <= most && ring.Count > 0; depth++)
            {
                foreach (int n in ring)
                    if (ends.TryGetValue(n, out var at))
                    {
                        found = at;
                        return true;
                    }

                var next = new List<int>();
                foreach (int n in ring)
                    if (links.TryGetValue(n, out var l))
                        foreach (int m in l)
                            if (seen.Add(m)) next.Add(m);
                ring = next;
            }

            return false;
        }

        /// <summary>
        /// Hardware PWM like Arduino analogWrite: the pin drives high for
        /// duty × period, then low, starting at <paramref name="startTime"/>.
        /// </summary>
        public void SetPwm(double frequency, double duty, double startTime)
        {
            _pwmFrequency = Math.Max(0.0, frequency);
            _pwmDuty = AnalogMath.Clamp(duty, 0.0, 1.0);
            _pwmStart = startTime;
            PendingDiscontinuity = true;
        }

        public void StopPwm()
        {
            if (_pwmFrequency <= 0.0) return;
            _pwmFrequency = 0.0;
            PendingDiscontinuity = true;
        }

        private PinMode EffectiveMode
        {
            get
            {
                if (_pwmFrequency <= 0.0) return _mode;
                if (_pwmDuty <= 0.0) return PinMode.OutputLow;
                if (_pwmDuty >= 1.0) return PinMode.OutputHigh;
                return _pwmHigh ? PinMode.OutputHigh : PinMode.OutputLow;
            }
        }

        /// <summary>[darbe-payi] What it drives its node to now: high, low, or neither (an input, a burnt driver).</summary>
        internal bool? Drives => Failure != FailureMode.None ? (bool?)null : EffectiveMode switch
        {
            PinMode.OutputHigh => true,
            PinMode.OutputLow when HighSide == null => false,
            _ => null
        };

        private readonly Queue<(double Time, PinMode Mode)> _scheduled = new Queue<(double, PinMode)>();

        /// <summary>
        /// Queues a mode change at an exact time inside the coming step(s), so pulses
        /// shorter than the co-simulation slice (a 10 µs trigger) reach the circuit.
        /// </summary>
        public void Schedule(double time, PinMode mode) => _scheduled.Enqueue((time, mode));

        public bool HasScheduled => _scheduled.Count > 0;

        /// <summary>Drops the levels queued for the coming steps (a UART's frames when its chip resets).</summary>
        public void ClearSchedule() => _scheduled.Clear();

        public override void BeginStep(StepInfo step)
        {
            HighSide?.BeginStep();
            double stepStart = step.Time - step.Dt;
            while (_scheduled.Count > 0 && _scheduled.Peek().Time <= stepStart + 1e-12)
            {
                var (_, mode) = _scheduled.Dequeue();
                if (_mode != mode)
                {
                    bool unseen = Unseen(_mode, mode);
                    _mode = mode;
                    if (!unseen) PendingDiscontinuity = true;
                }
            }

            if (step.AveragePwm != _averaged)
            {
                _averaged = step.AveragePwm;
                if (_pwmFrequency > 0.0) PendingDiscontinuity = true;
            }

            if (_pwmFrequency <= 0.0) return;
            double t = step.Time - step.Dt * 0.5;
            double phase = (t - _pwmStart) * _pwmFrequency;
            phase -= Math.Floor(phase);
            _pwmHigh = phase < _pwmDuty;
        }

        public override double NextBreakpoint(double time) => HighSide == null ? NextEdge(time) : Math.Min(NextEdge(time), HighSide.NextBreakpoint(time));

        private double NextEdge(double time)
        {
            var last = _mode;
            foreach (var (t, mode) in _scheduled)
            {
                bool unseen = Unseen(last, mode);
                last = mode;
                if (t > time + 1e-12 && !unseen) return Math.Min(t, PwmBreakpoint(time));
            }

            return PwmBreakpoint(time);
        }

        private double PwmBreakpoint(double time)
        {
            if (_pwmFrequency <= 0.0 || _pwmDuty <= 0.0 || _pwmDuty >= 1.0 || _averaged) return double.PositiveInfinity;   // [h13] averaged: no edges
            double period = 1.0 / _pwmFrequency;
            double eps = Math.Max(1e-15, Math.Abs(time) * 1e-13);
            double k = Math.Floor((time - _pwmStart) / period);
            for (int i = 0; i < 3; i++)
            {
                double cycle = _pwmStart + (k + i) * period;
                if (cycle > time + eps) return cycle;
                double fall = cycle + _pwmDuty * period;
                if (fall > time + eps) return fall;
            }

            return double.PositiveInfinity;
        }

        public override void Stamp(StampContext ctx)
        {
            ctx.AddConductance(Pin, Ground, InputLeakage / 5.0);
            if (Failure == FailureMode.Short)
            {
                ctx.AddConductance(Pin, Ground, 1.0 / 50.0);
                return;
            }

            if (Failure == FailureMode.Open) return;
            if (HighSide != null)
            {
                HighSide.Stamp(ctx, Supply, Pin, Ground, EffectiveMode == PinMode.OutputHigh, DriveResistance);
                return;
            }

            Guard?.Stamp(ctx, Pin, Supply, Ground);

            if (DrivingAverage)
            {
                // [h13] high for duty of the time, low for the rest: on average i = (d·Vs + (1 − d)·Vg − V) / R out of the pin,
                // d·i of it from the supply and (1 − d)·i from ground. [devre-isi] As two halves in parallel they let d·(1 − d)·Vs/R
                // straight through from the supply to ground: an unloaded pin at half duty drew 50 mA from its 5 V.
                double g = 1.0 / DriveResistance, d = _pwmDuty, l = 1.0 - d;
                ctx.AddConductance(Supply, Pin, d * d * g);
                ctx.AddConductance(Pin, Ground, l * l * g);
                ctx.AddTransconductance(Supply, Pin, Ground, Pin, d * l * g);
                ctx.AddTransconductance(Ground, Pin, Supply, Pin, d * l * g);
                return;
            }

            switch (EffectiveMode)
            {
                case PinMode.OutputHigh:
                    ctx.AddConductance(Supply, Pin, 1.0 / DriveResistance);
                    break;
                case PinMode.OutputLow:
                    ctx.AddConductance(Pin, Ground, 1.0 / DriveResistance);
                    break;
                case PinMode.InputPullup:
                    ctx.AddConductance(Supply, Pin, 1.0 / PullupResistance);
                    break;
            }
        }

        /// <summary>[spp] The circuit time of the last accepted step: what the pin's level and edges are known up to (NaN before any).</summary>
        public double Time { get; private set; } = double.NaN;

        /// <summary>[yeniden-basla] What it read, carried and warmed in the run before; what it is told to do stays.</summary>
        public override void Reset()
        {
            _level = false;
            Voltage = Current = _lost = 0.0;
            Time = double.NaN;
            _edges.Clear();
            _reachedSupply = false;
            Cool();
        }

        /// <summary>A replacement part: cold, undamaged.</summary>
        public override void Repair()
        {
            base.Repair();
            Cool();
        }

        private void Cool()
        {
            _heat = 0.0;
            Guard?.Reset();
            HighSide?.Reset();
            _overRated = false;
        }

        public override void Accept(AcceptContext ctx)
        {
            double v = ctx.V(Pin, Ground);
            double vcc = ctx.V(Supply, Ground);
            double before = Voltage;
            bool was = _level;
            Voltage = v;
            Time = ctx.Time;
            // [devre-isi] what is left of a burnt driver, not what a whole one would give: it told its last 12 A for ever
            Current = Failure == FailureMode.Short ? -(v / 50.0) : Failure == FailureMode.Open ? 0.0
                : DrivingAverage ? ((ctx.V(Supply) - ctx.V(Pin)) * _pwmDuty - v * (1.0 - _pwmDuty)) / DriveResistance : EffectiveMode switch
            {
                PinMode.OutputHigh => (ctx.V(Supply) - ctx.V(Pin)) / DriveResistance,
                PinMode.OutputLow => -(v / DriveResistance),
                PinMode.InputPullup => (ctx.V(Supply) - ctx.V(Pin)) / PullupResistance,
                _ => 0.0
            };
            double r = Failure == FailureMode.Short ? 50.0 : EffectiveMode == PinMode.InputPullup && !DrivingAverage ? PullupResistance : DriveResistance;
            double driven = Current * Current * r, guarded = 0.0;
            if (HighSide is { } side && Failure == FailureMode.None)
            {
                double across = ctx.V(Supply) - ctx.V(Pin), given = side.Current(across, DriveResistance);
                Current = given - v * HighSide.Leak;
                driven = given * across + v * v * HighSide.Leak;
            }

            if (Guard is { } guard)
            {
                if (Failure == FailureMode.None)
                {
                    guarded = guard.Accept(ctx, v, vcc, out bool turned);
                    Current -= guard.Current;
                    if (turned) PendingDiscontinuity = true;
                }
                else guard.Rest();
            }

            _lost = driven + guarded + v * v * InputLeakage / 5.0;

            if (Drives == true) _reachedSupply = true;
            if (!ctx.IsDc && vcc > 1e-3 && Unseen(_mode, _mode))
            {
                // [bos-uc] the level it was driven to since the last step, and every one its queue has inside this step
                Drive(_mode, ctx.Time - ctx.Dt);
                while (_scheduled.Count > 0 && _scheduled.Peek().Time <= ctx.Time + 1e-12 && Unseen(_mode, _scheduled.Peek().Mode))
                {
                    var (at, mode) = _scheduled.Dequeue();
                    _mode = mode;
                    Drive(mode, Math.Max(at, ctx.Time - ctx.Dt));
                }

                return;   // no current, no heat, nothing to break
            }

            if (_level && v < 0.3 * vcc) _level = false;
            else if (!_level && v > 0.6 * vcc) _level = true;
            if (RecordEdges && _level != was && !ctx.IsDc)
            {
                // where inside the step the voltage crossed the threshold that flipped it: along the step for a change that
                // took it (a capacitance charging), at its start for one a switch made there (a resistive path moves at once:
                // interpolating along a step that ran to the next edge put a 230 400-baud UART's edges bits late)
                double threshold = _level ? 0.6 * vcc : 0.3 * vcc, t = ctx.Time;
                if (ctx.AfterBreak && ctx.Dt > 0) t = ctx.Time - ctx.Dt;
                else if (ctx.Dt > 0 && Math.Abs(v - before) > 1e-12) t = ctx.Time - ctx.Dt * Math.Max(0, Math.Min(1, (v - threshold) / (v - before)));
                Edge(t);
            }

            if (HighSide is { } protecting)
            {
                if (!ctx.IsDc && Failure == FailureMode.None && protecting.Accept(ctx, Id, driven, EffectiveMode == PinMode.OutputHigh))
                    Fail(FailureMode.Open, EventCodes.PinDriverBurnt, Invariant($"çıkış {protecting.Thermal.TemperatureC:F0} °C'de yandı ({Current:F1} A)"),
                        Invariant($"the output burnt out at {protecting.Thermal.TemperatureC:F0} °C ({Current:F1} A)"), ctx);
                return;
            }

            if (ctx.IsDc || !ctx.EnableDamage || IsFailed) return;

            // [damage] The driver dies of heat, not of a moment's current: the power it dissipates, smoothed over the
            // silicon's thermal time, against what its rating allows. A dead short or an LED without a resistor burns it in
            // milliseconds; a microsecond spike (interference, a fault injector's glitch) leaves it whole.
            double power = driven + guarded, rated = AbsoluteMaxCurrent * AbsoluteMaxCurrent * DriveResistance;
            _heat += (power - _heat) * (1 - Math.Exp(-Math.Max(0, ctx.Dt) / ThermalTime));
            if (guarded > driven && _heat > PinGuard.Bears)   // [pin-koruma]
            {
                double through = Math.Abs(ProtectionCurrent) * 1000.0;
                Fail(FailureMode.Open, EventCodes.PinDriverBurnt, $"pin, koruma diyodundan geçen {through:F0} mA ile yandı (pinde {v:F1} V)",
                    Invariant($"pin burnt out by {through:F0} mA through its protection diode ({v:F1} V on the pin)"), ctx);
            }
            else if (_heat > rated * 6.25)   // as hot as 2.5 × the rated current held
            {
                Fail(FailureMode.Open, EventCodes.PinDriverBurnt, $"pin sürücüsü {Current * 1000.0:F0} mA ile yandı (mutlak sınır {AbsoluteMaxCurrent * 1000.0:F0} mA)",
                    Invariant($"pin driver burnt out at {Current * 1000.0:F0} mA (absolute limit {AbsoluteMaxCurrent * 1000.0:F0} mA)"), ctx);
            }
            else if (_heat > rated && !_overRated)
            {
                _overRated = true;
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, EventCodes.PinOvercurrent,
                    $"pin akımı {Math.Sqrt(_heat / r) * 1000.0:F0} mA, sınırı ({AbsoluteMaxCurrent * 1000.0:F0} mA) aşıyor",
                    Invariant($"pin current {Math.Sqrt(_heat / r) * 1000.0:F0} mA, past its limit ({AbsoluteMaxCurrent * 1000.0:F0} mA)")));
            }
            else if (_heat < rated * 0.8)
            {
                _overRated = false;
            }
        }

        private void Edge(double t)
        {
            _edges.Add((t, _level));
            if (_edges.Count > 8192) _edges.RemoveRange(0, _edges.Count - 8192);
        }

        /// <summary>[bos-uc] A pin alone on its node is at what it drives, from the moment it does.</summary>
        private void Drive(PinMode mode, double t)
        {
            bool high = mode == PinMode.OutputHigh;
            if (_level == high) return;
            _level = high;
            if (RecordEdges) Edge(t);
        }

        private double _lost;        // [devre-isi] what its driver and its leakage turn into heat now, W
        private double _heat;        // the driver's dissipation smoothed over ThermalTime, W
        private bool _overRated;     // warned for this stretch above the rating

        /// <summary>[damage] Thermal time of the pin driver's silicon: how long an overload has to last to heat it.</summary>
        public double ThermalTime { get; set; } = 10e-3;

        protected internal override double HeatNow => _lost;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "D", _level ? 1.0 : 0.0);
            sink.Write(Id, "PWM", _pwmFrequency > 0.0 ? _pwmDuty : -1.0);
            if (HighSide == null) return;
            sink.Write(Id, "SHUTDOWN", HighSide.IsOff ? 1.0 : 0.0);
            sink.Write(Id, "T", HighSide.Thermal.TemperatureC);
        }
    }

    /// <summary>
    /// Hobby servo: measures the control pulse width on its signal pin, moves
    /// the horn toward the commanded angle at a limited speed and draws supply
    /// current according to how hard it is working.
    /// </summary>
    public sealed class Servo : AnalogDevice
    {
        private double _riseTime = -1.0;
        private bool _high;
        private double _conductance;
        private SupplyShare _fed;
        private const double DeadVolts = 2.5, WholeVolts = 3.0;

        private double _voltage;       // its supply in the last step (V)
        private double _owed;          // J
        private double _drivenAt;      // the voltage its motor was given in the mechanism's last step

        /// <summary>
        /// [zayif-besleme] The voltage its motor has for a mechanism's next step (V); <see cref="DrivenCurrent"/> then tells what it
        /// took. That is told a step after it was taken: where the supply cannot give it, the work is owed, and the motor gets
        /// nothing until it is paid. It twitches on what the supply has.
        /// </summary>
        public double DriveMotor() => _drivenAt = _owed > 0.0 ? 0.0 : _fed.Share * _voltage;

        public Servo(string id, int supply, int ground, int signal) : base(id)
        {
            Supply = supply;
            Ground = ground;
            Signal = signal;
        }

        public int Supply { get; }
        public int Ground { get; }
        public int Signal { get; }

        public double MinPulse { get; set; } = 544e-6;
        public double MaxPulse { get; set; } = 2400e-6;
        public double MaxAngleDeg { get; set; } = 180.0;

        /// <summary>No-load speed in degrees per second (0.1 s / 60 deg = 600).</summary>
        public double SpeedDegPerSec { get; set; } = 600.0;
        public double IdleCurrent { get; set; } = 0.006;
        public double MovingCurrent { get; set; } = 0.25;
        public double StallCurrent { get; set; } = 0.65;

        /// <summary>Set by the physics side when the horn is blocked.</summary>
        public bool Blocked { get; set; }

        /// <summary>
        /// The horn drives a simulated mechanism: <see cref="AngleDeg"/> follows
        /// <see cref="DrivenAngleDeg"/> and the supply current follows <see cref="DrivenCurrent"/>
        /// (motor torque against the real load, up to stall).
        /// </summary>
        public bool MechanicallyDriven { get; set; }

        public double DrivenAngleDeg { get; set; } = 90.0;
        public double DrivenCurrent { get; set; }

        /// <summary>[devre-enerjisi] The work its horn has done on the mechanism it drives since the run began (J), set by the physics; the rest of what it drew heats it.</summary>
        public double HornWork { get; set; }

        internal override double GivenOn => HornWork;

        public double TargetAngleDeg { get; private set; } = double.NaN;
        public double AngleDeg { get; private set; } = 90.0;

        /// <summary>[arac-okuma] How fast its horn turns by itself, to where its pulse sends it (°/s); a horn a mechanism holds goes as that does.</summary>
        public double TurningDegPerSec { get; private set; }

        public double PulseWidth { get; private set; }

        private AnalogCircuit? _circuit;
        private int _seenDevices = -1;
        private DigitalPin? _pin;
        private double _lastSig;

        public override void Setup(AnalogCircuit circuit) => _circuit = circuit;

        /// <summary>[h13-darbe] The pin that sends the pulses, found again when the circuit's parts change.</summary>
        private DigitalPin? SignalPin()
        {
            if (_circuit != null && _seenDevices != _circuit.Devices.Count)
            {
                _seenDevices = _circuit.Devices.Count;
                _pin = DigitalPin.Driving(_circuit, Signal);
            }

            return _pin;
        }
        public double SupplyCurrent { get; private set; }

        public override void Reset()
        {
            _riseTime = -1.0;
            _high = false;
            TargetAngleDeg = double.NaN;
            AngleDeg = 90.0;
            TurningDegPerSec = 0.0;
            _conductance = _owed = DrivenCurrent = HornWork = _drivenAt = _voltage = 0.0;
            _fed = default;
        }

        public override bool IsNonlinear => true;

        /// <summary>Its load is a straight line while the supply is whole; under that it is solved where it is.</summary>
        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes) => _fed.Share >= 1.0 && ctx.V(Supply, Ground) >= WholeVolts;

        /// <summary>
        /// [servo-akim] How long (s) its load takes to follow its supply. Inside one step it is a resistance; its motor comes
        /// to the current its work asks for as its rotor comes to its new speed. Set anew at every step from the voltage
        /// before, it was a load that grew by a factor per step however short the step: behind a coil or a motor's winding
        /// its supply was thrown to 40 V and the solver stopped.
        /// </summary>
        private const double Follows = 1e-3;

        private void Follow(double conductance, double seconds) => _conductance += (conductance - _conductance) * (1 - Math.Exp(-seconds / Follows));

        public override void BeginStep(StepInfo step)
        {
            _fed.BeginStep();
            if (!MechanicallyDriven || _owed > 0.0 && _drivenAt == 0.0) return;   // owing, it goes on drawing what it owes for
            // a motor's current goes with its voltage: on a weak supply the two meet where the winding's resistance puts them
            if (DrivenCurrent > IdleCurrent && _drivenAt > 1.0) _conductance = DrivenCurrent / _drivenAt;
            else Follow(Math.Max(IdleCurrent, DrivenCurrent) / Math.Max(_voltage, WholeVolts), step.IsDc ? 0 : step.Dt);
        }

        /// <summary>
        /// [zayif-besleme] Its electronics give up as the supply falls from 3 V to 2.5 V: what it takes, and how fast it turns, goes
        /// with the share. It had stopped at 3 V and started again above it, and one that pulled its own supply under that (5 V
        /// through 10 Ω) did so at the shortest steps there are until the circuit was given up.
        /// </summary>
        public override void Stamp(StampContext ctx)
        {
            ctx.AddConductance(Signal, Ground, 1.0 / 1e6);
            if (IsFailed) return;
            _fed.Look(ctx.V(Supply, Ground), DeadVolts, WholeVolts, ctx);
            if (_fed.Share >= 1.0)
            {
                ctx.AddConductance(Supply, Ground, Math.Max(_conductance, 1e-9));
                return;
            }

            double slope = _fed.Share + _fed.At * _fed.Slope;   // of the current, conductance · volts · share
            ctx.AddConductance(Supply, Ground, Math.Max(_conductance * slope, 1e-9));
            ctx.AddCurrent(Supply, Ground, _conductance * _fed.At * (_fed.Share - slope));
        }

        public override void Accept(AcceptContext ctx)
        {
            double vs = IsFailed ? 0 : ctx.V(Supply, Ground);   // [ters-besleme] burnt: it neither draws nor turns
            double sig = ctx.V(Signal, Ground);
            if (SignalPin() is { } pin && pin.AveragedPulse is var averaged && averaged > 300e-6 && averaged < 3000e-6)
            {
                // [h13-darbe] the fast mode: the pulse's width from the pin that sends it
                PulseWidth = averaged;
                TargetAngleDeg = AnalogMath.Clamp((averaged - MinPulse) / (MaxPulse - MinPulse), 0.0, 1.0) * MaxAngleDeg;
            }

            bool high = _high ? sig > 1.0 : sig > 2.0;
            // [h13-darbe] when inside the step the signal crossed: at its start for a step a switch began (a pin's edge), else
            // along it; taken at its end, a 2.0 ms pulse read 1.94 ms (6° short) wherever the steps after its two edges differed
            double crossed = ctx.Time;
            if (high != _high && !ctx.IsDc && ctx.Dt > 0)
            {
                double threshold = high ? 2.0 : 1.0;
                if (ctx.AfterBreak) crossed = ctx.Time - ctx.Dt;
                else if (Math.Abs(sig - _lastSig) > 1e-12) crossed = ctx.Time - ctx.Dt * Math.Max(0, Math.Min(1, (sig - threshold) / (sig - _lastSig)));
            }

            _lastSig = sig;
            if (high && !_high) _riseTime = crossed;
            if (!high && _high && _riseTime >= 0.0)
            {
                double width = crossed - _riseTime;
                if (width > 300e-6 && width < 3000e-6)
                {
                    PulseWidth = width;
                    double f = AnalogMath.Clamp((width - MinPulse) / (MaxPulse - MinPulse), 0.0, 1.0);
                    TargetAngleDeg = f * MaxAngleDeg;
                }
            }

            _high = high;
            _fed.Look(vs, DeadVolts, WholeVolts);
            _voltage = vs;
            if (ctx.IsDc) return;

            TurningDegPerSec = 0.0;
            double current = IdleCurrent, share = _fed.Share;
            SupplyCurrent = _conductance * Math.Max(0.0, vs) * share;   // what it took in the step just solved, not what it asks for next
            if (MechanicallyDriven)
            {
                AngleDeg = DrivenAngleDeg;
                _owed = share >= 1.0 ? 0.0 : Math.Max(0.0, _owed + (_drivenAt * DrivenCurrent - vs * SupplyCurrent) * ctx.Dt);
                return;
            }

            if (share > 0.0 && !double.IsNaN(TargetAngleDeg))
            {
                double error = TargetAngleDeg - AngleDeg;
                if (Blocked && Math.Abs(error) > 1.0)
                {
                    current = StallCurrent;
                }
                else if (Math.Abs(error) > 0.05)
                {
                    double speed = share * SpeedDegPerSec * AnalogMath.Clamp(vs / 5.0, 0.0, 1.4);
                    double move = Math.Min(Math.Abs(error), speed * ctx.Dt);
                    AngleDeg += Math.Sign(error) * move;
                    if (ctx.Dt > 0) TurningDegPerSec = Math.Sign(error) * move / ctx.Dt;
                    current = MovingCurrent * AnalogMath.Clamp(Math.Abs(error) / 10.0, 0.2, 1.0);
                }
            }

            // The load changes gradually; no discontinuity is flagged so the step size can stay large.
            Follow(current / Math.Max(vs, WholeVolts), ctx.Dt);
        }

        protected internal override bool ReportsHeat => false;

        internal override double TakenNow => _voltage * SupplyCurrent;   // [devre-enerjisi]

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "ANGLE", AngleDeg);
            sink.Write(Id, "TARGET", double.IsNaN(TargetAngleDeg) ? -1.0 : TargetAngleDeg);
            sink.Write(Id, "PULSE", PulseWidth);
            sink.Write(Id, "I", SupplyCurrent);
        }
    }

    public enum LogicFunction
    {
        Buffer,
        Not,
        And,
        Nand,
        Or,
        Nor,
        Xor,
        Xnor
    }

    /// <summary>CMOS logic gate (74HC style): threshold inputs, push-pull output from the supply pin, propagation delay.</summary>
    public sealed class LogicGate : AnalogDevice
    {
        private readonly int[] _inputs;
        private bool _output;
        private bool _pending;
        private double _pendingAt = double.PositiveInfinity;
        private readonly bool[] _high;       // [schmitt] what each input reads as, how far it stood over its ground, and when it will be at its threshold
        private readonly double[] _stood;
        private double _crosses = double.PositiveInfinity;

        public LogicGate(string id, LogicFunction function, int output, int supply, int ground, params int[] inputs) : base(id)
        {
            Function = function;
            Output = output;
            Supply = supply;
            Ground = ground;
            _inputs = inputs ?? Array.Empty<int>();
            _high = new bool[_inputs.Length];
            _stood = new double[_inputs.Length];
            StandNowhere();
        }

        public LogicFunction Function { get; }

        /// <summary>[schmitt] Its inputs turn at two thresholds (74HC14); at one, half the supply, without it.</summary>
        public bool Schmitt { get; set; }

        /// <summary>[kapi-akimi] What its output may give or take for as long as one likes (A): 74HC, 25 mA, its sheet's absolute maximum.</summary>
        public double MaxOutputCurrent { get; set; } = 25e-3;

        /// <summary>[kapi-akimi] Through its output, either way (A).</summary>
        public double OutputCurrent { get; private set; }

        /// <summary>
        /// [schmitt] The SN74HC14's typical thresholds at 2, 4.5 and 6 V: rising 1.2, 2.5 and 3.3 V, falling 0.6, 1.6 and 2.0 V. A straight line
        /// between them; below and above, the same part of the supply as at the end.
        /// </summary>
        internal static double Threshold(double vcc, bool rising)
        {
            double low = rising ? 1.2 : 0.6, mid = rising ? 2.5 : 1.6, high = rising ? 3.3 : 2.0;
            return vcc <= 2 ? low / 2 * Math.Max(0, vcc) : vcc <= 4.5 ? low + (mid - low) * (vcc - 2) / 2.5 : vcc <= 6 ? mid + (high - mid) * (vcc - 4.5) / 1.5 : high / 6 * vcc;
        }

        private void StandNowhere()
        {
            for (int i = 0; i < _stood.Length; i++) _stood[i] = double.NaN;
            _crosses = double.PositiveInfinity;
        }

        /// <summary>
        /// [schmitt] When its next input reaches its threshold, going on as it did through this step: a step ends there. Without it an oscillator of
        /// a resistor and a capacitor turned round at the ends of the solver's steps, and had their length for its period.
        /// </summary>
        private void LookAhead(AcceptContext ctx)
        {
            _crosses = double.PositiveInfinity;
            double vcc = ctx.V(Supply, Ground);
            for (int i = 0; i < _inputs.Length; i++)
            {
                double now = ctx.V(_inputs[i], Ground), slope = ctx.Dt > 0 ? (now - _stood[i]) / ctx.Dt : double.NaN;
                _stood[i] = now;
                double left = (Threshold(vcc, !_high[i]) - now) / slope;
                if (left > 0) _crosses = Math.Min(_crosses, ctx.Time + Math.Max(left, PropagationDelay));
            }
        }

        /// <summary>The input nodes (the circuit view marks their logic levels).</summary>
        public System.Collections.Generic.IReadOnlyList<int> Inputs => _inputs;

        public int Output { get; }
        public int Supply { get; }
        public int Ground { get; }
        public double PropagationDelay { get; set; } = 10e-9;
        public double OutputResistance { get; set; } = 50.0;

        public bool OutputState => _output;

        private bool Evaluate(AcceptContext ctx)
        {
            double vcc = ctx.V(Supply, Ground);
            bool acc = Function == LogicFunction.And || Function == LogicFunction.Nand;
            int ones = 0;
            for (int i = 0; i < _inputs.Length; i++)
            {
                bool bit = ctx.V(_inputs[i], Ground) > (Schmitt ? Threshold(vcc, !_high[i]) : 0.5 * vcc);
                _high[i] = bit;
                if (bit) ones++;
                if (Function == LogicFunction.And || Function == LogicFunction.Nand) acc &= bit;
                else acc |= bit;
            }

            switch (Function)
            {
                case LogicFunction.Buffer: return ones > 0;
                case LogicFunction.Not: return ones == 0;
                case LogicFunction.And: return acc;
                case LogicFunction.Nand: return !acc;
                case LogicFunction.Or: return acc;
                case LogicFunction.Nor: return !acc;
                case LogicFunction.Xor: return (ones & 1) == 1;
                default: return (ones & 1) == 0;
            }
        }

        public override void Reset()
        {
            _output = false;
            _pending = false;
            _pendingAt = double.PositiveInfinity;
            Array.Clear(_high, 0, _high.Length);
            StandNowhere();
        }

        public override void Stamp(StampContext ctx)
        {
            foreach (int input in _inputs) ctx.AddConductance(input, Ground, 1e-9);
            if (IsFailed)
            {
                ctx.AddConductance(Output, Ground, 1e-9);
                return;
            }

            ctx.AddConductance(Supply, Ground, 1e-6);
            ctx.AddConductance(_output ? Supply : Ground, Output, 1.0 / OutputResistance);
        }

        private double _lost;   // [devre-isi]

        public override void Accept(AcceptContext ctx)
        {
            if (IsFailed)
            {
                _lost = OutputCurrent = 0;
                _pending = false;
                _pendingAt = double.PositiveInfinity;
                StandNowhere();
                return;
            }

            double drop = ctx.V(_output ? Supply : Ground, Output), rails = ctx.V(Supply, Ground);
            OutputCurrent = Math.Abs(drop) / OutputResistance;
            _lost = drop * drop / OutputResistance + rails * rails * 1e-6;
            bool next = Evaluate(ctx);
            if (ctx.IsDc)
            {
                if (_output != next) ctx.RequestDiscontinuity();
                _output = next;
                return;
            }

            if (Schmitt) LookAhead(ctx);
            if (_pending && ctx.Time >= _pendingAt - 1e-15)
            {
                _pending = false;
                _pendingAt = double.PositiveInfinity;
                if (_output != next)
                {
                    _output = next;
                    ctx.RequestDiscontinuity();
                    return;
                }
            }

            if (next != _output && !_pending)
            {
                _pending = true;
                _pendingAt = ctx.Time + PropagationDelay;
            }
            else if (next == _output && _pending)
            {
                _pending = false;
                _pendingAt = double.PositiveInfinity;
            }
        }

        public override double NextBreakpoint(double time) => Math.Min(_pending && _pendingAt > time ? _pendingAt : double.PositiveInfinity, _crosses > time ? _crosses : double.PositiveInfinity);

        protected internal override double HeatNow => _lost;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "OUT", _output ? 1.0 : 0.0);
            sink.Write(Id, "I", OutputCurrent);
        }
    }
}
