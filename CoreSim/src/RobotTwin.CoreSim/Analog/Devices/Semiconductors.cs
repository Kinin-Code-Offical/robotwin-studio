using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// PN junction diode (Shockley equation) with series resistance, reverse
    /// breakdown for Zener parts, temperature-dependent saturation current and a
    /// junction thermal model. LEDs use the same physics with a wider band gap.
    /// </summary>
    public class Diode : AnalogDevice
    {
        private const double NominalTempC = 27.0;

        private int _junction;
        private bool _setupDone;
        private double _vIter;
        private double _vAccepted;
        private double _vt;
        private double _isEff;
        private double _vCrit;
        private double _vtBreak;
        private double _vCritBreak;

        public Diode(string id, int anode, int cathode) : base(id)
        {
            Anode = anode;
            Cathode = cathode;
        }

        public int Anode { get; }
        public int Cathode { get; }

        /// <summary>Saturation current at 27 C.</summary>
        public double SaturationCurrent { get; set; } = 2.5e-9;

        /// <summary>Emission coefficient (ideality factor).</summary>
        public double Ideality { get; set; } = 1.75;

        public double SeriesResistance { get; set; }

        /// <summary>Reverse breakdown voltage (positive number); 0 means no breakdown modelled.</summary>
        public double BreakdownVoltage { get; set; }

        /// <summary>Reverse current at the breakdown voltage (the Zener test current).</summary>
        public double BreakdownCurrent { get; set; } = 5e-3;

        public double BreakdownIdeality { get; set; } = 1.0;

        /// <summary>Band gap in eV; sets how fast the forward drop falls with temperature.</summary>
        public double BandGap { get; set; } = 1.11;

        /// <summary>Zero-bias junction capacitance in farads (0 = ideal).</summary>
        public double JunctionCapacitance { get; set; }

        /// <summary>Maximum continuous forward current; 0 disables the check.</summary>
        public double MaxCurrent { get; set; }

        /// <summary>
        /// Non-repetitive peak surge current (datasheet I<sub>FSM</sub>, 8.3 ms half sine);
        /// 0 = 30 × <see cref="MaxCurrent"/>, typical of rectifier and Schottky diodes.
        /// Short inrush pulses below the matching I²t do not damage the junction.
        /// </summary>
        public double SurgeCurrent { get; set; }

        private double EffectiveSurge => SurgeCurrent > 0.0 ? SurgeCurrent : 30.0 * MaxCurrent;

        // Fusing integral of the over-current: ∫I²dt above the rating, leaking away with the junction's thermal time.
        private double _overloadI2t;

        /// <summary>The fusing integral's leak time (the junction's).</summary>
        private const double OverloadTau = 0.05;

        /// <summary>[quiet] When the last step was taken, for the moment the fusing integral reaches its limit.</summary>
        private double _acceptedAt = double.NaN;

        /// <summary>Junction-to-ambient thermal resistance in K/W; 0 disables self-heating.</summary>
        public double ThermalResistance { get; set; }

        public double ThermalCapacitance { get; set; } = 1e-3;

        public double MaxJunctionTempC { get; set; } = 150.0;

        public ThermalState? Thermal { get; private set; }

        public double Voltage { get; private set; }
        public double Current { get; private set; }
        public double Power { get; private set; }

        /// <summary>[yanan-acilir] The chip whose die it lies in (a MOSFET's body diode); null for a diode of its own.</summary>
        internal AnalogDevice? Die { get; set; }

        /// <summary>[yanan-acilir] Burnt open, by itself or with the chip it lies in: the same wires feed both.</summary>
        private bool Cut => Failure == FailureMode.Open || Die is { Failure: FailureMode.Open };

        /// <summary>Chooses the saturation current so the diode drops <paramref name="forwardVoltage"/> at <paramref name="forwardCurrent"/>.</summary>
        public void SetForwardPoint(double forwardVoltage, double forwardCurrent)
        {
            double vt = Ideality * AnalogMath.ThermalVoltage(NominalTempC);
            double vj = forwardVoltage - forwardCurrent * SeriesResistance;
            if (vj <= 0.0) throw new ArgumentException("Seri direnç üzerindeki düşüm ileri gerilimden büyük.");
            SaturationCurrent = forwardCurrent / (Math.Exp(vj / vt) - 1.0);
        }

        public override bool IsNonlinear => true;

        public override void Setup(AnalogCircuit circuit)
        {
            if (_setupDone) return;
            _setupDone = true;
            _junction = SeriesResistance > 0.0 ? circuit.InternalNode(Id, "j") : Anode;
            if (ThermalResistance > 0.0)
            {
                Thermal = new ThermalState(ThermalResistance, ThermalCapacitance);
            }

            if (JunctionCapacitance > 0.0)
            {
                circuit.Add(new Capacitor(Id + "#cj", _junction, Cathode, JunctionCapacitance));
            }
        }

        public override void Reset()
        {
            _vIter = 0.0;
            _vAccepted = 0.0;
            _overloadI2t = 0.0;
            _acceptedAt = double.NaN;
            Thermal?.Reset(25.0);
            Voltage = Current = Power = 0.0;
            UpdateTemperature(25.0);
        }

        /// <summary>A replacement part: cold, undamaged.</summary>
        public override void Repair()
        {
            base.Repair();
            _overloadI2t = 0.0;
            Thermal?.Reset(25.0);
        }

        // [diyot-sicaklik] what the junction's temperature laws were last worked out for
        private (double TempC, double Is, double N, double Eg, double Vz, double Iz, double Nz) _lawsFor = (double.NaN, 0, 0, 0, 0, 0, 0);

        private void UpdateTemperature(double tempC)
        {
            // a power, two exponentials and two logarithms, and most junctions stand at the ambient from step to step
            var now = (tempC, SaturationCurrent, Ideality, BandGap, BreakdownVoltage, BreakdownCurrent, BreakdownIdeality);
            if (now == _lawsFor) return;
            _lawsFor = now;
            double t = tempC + AnalogMath.ZeroCelsius;
            double tNom = NominalTempC + AnalogMath.ZeroCelsius;
            double vtPhysical = AnalogMath.ThermalVoltage(tempC);
            _vt = Ideality * vtPhysical;
            double ratio = t / tNom;
            _isEff = SaturationCurrent * Math.Pow(ratio, 3.0 / Ideality) *
                     Math.Exp((ratio - 1.0) * BandGap / _vt);
            if (!(_isEff > 1e-300)) _isEff = 1e-300;
            _vCrit = AnalogMath.CriticalVoltage(_vt, _isEff);
            _vtBreak = BreakdownIdeality * vtPhysical;
            _vCritBreak = BreakdownVoltage > 0.0
                ? AnalogMath.CriticalVoltage(_vtBreak, Math.Max(BreakdownCurrent, 1e-12))
                : 0.0;
        }

        internal override void KeepGuess(bool atRest) => _vAccepted = atRest ? 0.0 : _vIter;

        public override void BeginStep(StepInfo step)
        {
            _vIter = _vAccepted;
            UpdateTemperature(Thermal != null ? Thermal.TemperatureC : step.AmbientTempC);   // [semitemp] the circuit's ambient, not 25 °C
        }

        public override void Stamp(StampContext ctx)
        {
            if (SeriesResistance > 0.0) ctx.AddConductance(Anode, _junction, 1.0 / SeriesResistance);

            if (Cut)
            {
                ctx.AddConductance(_junction, Cathode, ctx.Gmin);
                return;
            }

            if (Failure == FailureMode.Short)
            {
                ctx.AddConductance(_junction, Cathode, 10.0);
                return;
            }

            double vd = ctx.V(_junction, Cathode);
            bool limited = false;
            if (BreakdownVoltage > 0.0 && vd < -0.5 * BreakdownVoltage)
            {
                // Limit along the mirrored breakdown exponential.
                double vr = -(vd + BreakdownVoltage);
                double vrOld = -(_vIter + BreakdownVoltage);
                vr = AnalogMath.LimitJunction(vr, vrOld, _vtBreak, _vCritBreak, ref limited);
                vd = -(vr + BreakdownVoltage);
            }
            else
            {
                vd = AnalogMath.LimitJunction(vd, _vIter, _vt, _vCrit, ref limited);
            }

            if (limited) ctx.LimitingApplied = true;
            _vIter = vd;

            Evaluate(vd, ctx.Gmin, out double id, out double gd);
            (_iLine, _gLine) = (id, gd);
            ctx.AddConductance(_junction, Cathode, gd);
            ctx.AddCurrent(_junction, Cathode, id - gd * vd);
        }

        private double _iLine, _gLine;   // the line it was last stamped as: its current at _vIter, and its slope

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes)
        {
            if (Failure != FailureMode.None || Cut) return true;   // a resistance, the same wherever it is
            double vd = ctx.V(_junction, Cathode), off = vd - _vIter;
            if (off == 0) return true;
            Evaluate(vd, ctx.Gmin, out double id, out _);
            return Math.Abs(id - (_iLine + _gLine * off)) <= relative * Math.Abs(id) + amperes;
        }

        private void Evaluate(double vd, double gmin, out double id, out double gd)
        {
            double e = AnalogMath.SafeExp(vd / _vt, out double de);
            id = _isEff * (e - 1.0) + gmin * vd;
            gd = _isEff * de / _vt + gmin;
            if (BreakdownVoltage > 0.0)
            {
                double er = AnalogMath.SafeExp(-(vd + BreakdownVoltage) / _vtBreak, out double der);
                id -= BreakdownCurrent * er;
                gd += BreakdownCurrent * der / _vtBreak;
            }
        }

        public override void Accept(AcceptContext ctx)
        {
            double vj = ctx.V(_junction, Cathode);
            _vAccepted = vj;
            Voltage = ctx.V(Anode, Cathode);

            if (Cut)
            {
                Current = 0.0;
            }
            else if (Failure == FailureMode.Short)
            {
                Current = vj * 10.0;
            }
            else
            {
                // [diyot-akimi] The current the circuit was solved with, on the line it was last stamped as. Worked out afresh from the voltage it
                // was twice that at 116 V: the voltages are held to a thousandth, and a twentieth of a volt is a factor of seven to a breakdown.
                Current = _iLine + _gLine * (vj - _vIter);
            }

            Power = Voltage * Current;
            if (ctx.IsDc) return;

            if (BreakdownVoltage > 0 && Die is Mosfet m) m.Avalanche(vj < -0.5 * BreakdownVoltage ? Power : 0.0, ctx);   // [mosfet-cig]
            Thermal?.Advance(Math.Abs(Power), ctx.Dt, ctx.AmbientTempC);
            if (!ctx.EnableDamage || IsFailed) return;

            if (Thermal != null && Thermal.TemperatureC >= MaxJunctionTempC)
            {
                Fail(FailureMode.Open, EventCodes.DiodeOverheated, $"jonksiyon aşırı ısındı ({Thermal.TemperatureC:F0} °C, {Current * 1000.0:F0} mA)",
                    Invariant($"junction overheated ({Thermal.TemperatureC:F0} °C, {Current * 1000.0:F0} mA)"), ctx);
            }
            else if (MaxCurrent > 0.0)
            {
                // I²t of the surge rating (half sine, 8.3 ms): I_FSM²·t/2.
                double surge = EffectiveSurge;
                double limit = surge * surge * 0.0083 * 0.5;
                double i = Math.Abs(Current);
                // x' = I²·[I > rating] − x/τ, solved over the step (a long step at rest gives what many short ones do)
                double decay = Math.Exp(-ctx.Dt / OverloadTau);
                _overloadI2t = _overloadI2t * decay + (i > MaxCurrent ? i * i * OverloadTau * (1.0 - decay) : 0.0);
                _acceptedAt = ctx.Time;
                if (i > 3.0 * surge || _overloadI2t >= limit * (1.0 - 1e-9))
                {
                    Fail(FailureMode.Open, EventCodes.DiodeOvercurrent, $"{Current * 1000.0:F0} mA ile yandı (anma {MaxCurrent * 1000.0:F0} mA, darbe sınırı {surge:F1} A)",
                    Invariant($"burnt out at {Current * 1000.0:F0} mA (rated {MaxCurrent * 1000.0:F0} mA, surge limit {surge:F1} A)"), ctx);
                }
            }
        }

        /// <summary>
        /// [quiet] At a steady over-current, the moment the fusing integral reaches the surge limit: a step ends there, so the
        /// junction fails when it would and not at the end of a long step taken while the circuit was at rest.
        /// </summary>
        public override double NextBreakpoint(double time)
        {
            if (IsFailed || MaxCurrent <= 0.0 || double.IsNaN(_acceptedAt)) return double.PositiveInfinity;
            double i = Math.Abs(Current);
            if (i <= MaxCurrent) return double.PositiveInfinity;
            double surge = EffectiveSurge;
            double limit = surge * surge * 0.0083 * 0.5, target = i * i * OverloadTau;
            if (target <= limit || _overloadI2t >= limit) return double.PositiveInfinity;
            double t = _acceptedAt + OverloadTau * Math.Log((target - _overloadI2t) / (target - limit));
            return t > time ? t : double.PositiveInfinity;
        }

        protected internal override double HeatNow => Power;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "P", Power);
            if (Thermal != null) sink.Write(Id, "T", Thermal.TemperatureC);
        }

        /// <summary>[gurultu-analizi] SPICE's flicker coefficient K_F (A^(2−A_F)) and exponent A_F: K_F·I^A_F/f; 0 for none.</summary>
        public double FlickerCoefficient { get; set; }

        public double FlickerExponent { get; set; } = 1.0;

        /// <summary>
        /// [gurultu-analizi] Shot noise 2qI of the junction's current and its flicker noise, across the junction's small-signal
        /// resistance r_d = nV_T/I; with a series resistance (inside the junction's own equation, no node between) both reach
        /// the terminals scaled by r_d/(r_d + R_s), and the resistance adds 4kT·R_s/(r_d + R_s)².
        /// </summary>
        public override void Noise(NoiseContext ctx)
        {
            double i = Math.Abs(Current), scale = 1.0;
            if (SeriesResistance > 0 && i > 0)
            {
                double rd = Ideality * AnalogMath.ThermalVoltage(ctx.KelvinOf(this) - AnalogMath.ZeroCelsius) / i, total = rd + SeriesResistance;
                scale = rd / total;
                ctx.Current(Anode, Cathode, 4.0 * AnalogMath.Boltzmann * ctx.KelvinOf(this) * SeriesResistance / (total * total), "thermal");
            }

            ctx.Current(Anode, Cathode, NoiseContext.Shot(i) * scale * scale, "shot");
            if (FlickerCoefficient > 0 && ctx.Frequency > 0)
                ctx.Current(Anode, Cathode, FlickerCoefficient * Math.Pow(i, FlickerExponent) / ctx.Frequency * scale * scale, "flicker");
        }
    }

    /// <summary>Light-emitting diode: a diode that also reports relative brightness.</summary>
    public sealed class Led : Diode
    {
        public Led(string id, int anode, int cathode, double forwardVoltage, double ratedCurrent = 0.02)
            : base(id, anode, cathode)
        {
            RatedCurrent = ratedCurrent;
            Ideality = 2.0;
            SeriesResistance = forwardVoltage > 2.6 ? 8.0 : 4.0;
            BandGap = Math.Max(1.4, forwardVoltage * 0.95);
            MaxCurrent = ratedCurrent * 1.5;
            ThermalResistance = 350.0;
            ThermalCapacitance = 1e-3;
            MaxJunctionTempC = 125.0;
            SetForwardPoint(forwardVoltage, ratedCurrent);
            // [isi-etken] its forward voltage drifts as its datasheet's (AlInGaP −1.8, InGaN −2.0 mV/K): the band gap in its
            // saturation current's temperature law that gives dV/dT = (Vj − Eg)/T − 3k/q at its rated current
            double vj = forwardVoltage - ratedCurrent * SeriesResistance;
            BandGap = vj - 300.15 * (TemperatureEffects.LedVfTempco(forwardVoltage) + 3 * AnalogMath.ThermalVoltage(27.0) / 300.15);
            LightTemperature = TemperatureEffects.LedT0(null, forwardVoltage);
        }

        /// <summary>Current at which the LED reaches its nominal brightness.</summary>
        public double RatedCurrent { get; }

        /// <summary>[isi-etken] Its material's characteristic temperature (K): its light falls as e^(−(Tj − 25)/T0); infinite for none.</summary>
        public double LightTemperature { get; set; }

        /// <summary>Light output at this moment, relative to the rated current at 25 °C (0 = dark, 1 = nominal), its junction's temperature included.</summary>
        public double LightNow =>
            IsFailed || Current <= 0.0 ? 0.0 : Math.Min(Current / RatedCurrent, 3.0) * TemperatureEffects.LedLight(Thermal?.TemperatureC ?? 25, LightTemperature);

        /// <summary>
        /// [darbe-isik] Light output as an eye or a camera sees it: over the last hundredth of a second. Dimmed by a pulse of 1 kHz its light at the end of
        /// a step was all or none of it, by the pulse's phase.
        /// </summary>
        public double Brightness => IsFailed ? 0.0 : _seen;

        /// <summary>[darbe-isik] All the light it has given (s at its rated output): what a sensor takes in between two looks.</summary>
        public double LightDose { get; private set; }

        private const double SeenOver = 0.01;
        private double _seen, _shone;

        public override void Reset()
        {
            base.Reset();
            LightDose = _seen = _shone = 0;
        }

        public override void Accept(AcceptContext ctx)
        {
            base.Accept(ctx);
            double now = LightNow, mean = 0.5 * (_shone + now);
            _shone = now;
            if (ctx.IsDc)
            {
                _seen = now;
                return;
            }

            LightDose += mean * ctx.Dt;
            if (_seen != mean) _seen += (mean - _seen) * (1 - Math.Exp(-ctx.Dt / SeenOver));
        }

        public override void Report(ISignalSink sink)
        {
            base.Report(sink);
            sink.Write(Id, "L", LightNow);
        }
    }

    public enum Polarity
    {
        /// <summary>NPN transistor or N-channel MOSFET.</summary>
        N = 1,

        /// <summary>PNP transistor or P-channel MOSFET.</summary>
        P = -1
    }

    /// <summary>Bipolar transistor, Ebers-Moll transport model with Early effect.</summary>
    public sealed class Bjt : AnalogDevice
    {
        private const double NominalTempC = 27.0;   // [semitemp] SPICE's TNOM: where IS is given
        private double _vbeIter, _vbcIter, _vbeAcc, _vbcAcc;
        private double _vt;
        private double _vCrit;
        private double _is = 1e-14, _ise;   // IS and ISE at the junction's temperature
        private bool _setupDone;

        public Bjt(string id, int collector, int @base, int emitter, Polarity polarity = Polarity.N) : base(id)
        {
            Collector = collector;
            Base = @base;
            Emitter = emitter;
            Polarity = polarity;
        }

        public int Collector { get; }
        public int Base { get; }
        public int Emitter { get; }
        public Polarity Polarity { get; }

        public double SaturationCurrent { get; set; } = 1e-14;
        public double ForwardBeta { get; set; } = 200.0;
        public double ReverseBeta { get; set; } = 2.0;

        /// <summary>Early voltage; 0 means infinite (no base-width modulation).</summary>
        public double EarlyVoltage { get; set; }

        /// <summary>
        /// [bjt] Gummel–Poon's forward knee current IKF (A; 0: none): above it high injection rolls the current gain off, as
        /// every power transistor's datasheet curve shows.
        /// </summary>
        public double KneeCurrent { get; set; }

        /// <summary>[bjt] Base–emitter recombination current ISE (A; 0: none) and its emission coefficient NE: the gain falls at low currents.</summary>
        public double RecombinationCurrent { get; set; }

        public double RecombinationEmission { get; set; } = 1.5;

        /// <summary>
        /// [semitemp] SPICE's temperature law for IS, given at TNOM = 27 °C: IS(T) = IS·(T/Tnom)^XTI·e^((T/Tnom − 1)·EG/Vt), with the
        /// band gap EG (eV) and XTI. A warmer junction conducts more at the same voltage: Vbe falls ≈2 mV/K at a fixed current.
        /// </summary>
        public double BandGap { get; set; } = 1.11;

        public double SaturationTempExponent { get; set; } = 3.0;

        public double BaseEmitterCapacitance { get; set; }
        public double BaseCollectorCapacitance { get; set; }

        public double MaxCollectorCurrent { get; set; }
        public double MaxCollectorEmitterVoltage { get; set; }
        public double ThermalResistance { get; set; }
        public double ThermalCapacitance { get; set; } = 5e-3;
        public double MaxJunctionTempC { get; set; } = 150.0;
        public ThermalState? Thermal { get; private set; }

        public double CollectorCurrent { get; private set; }
        public double BaseCurrent { get; private set; }
        public double Vbe { get; private set; }
        public double Vce { get; private set; }
        public double Power { get; private set; }

        public override bool IsNonlinear => true;

        public override void Setup(AnalogCircuit circuit)
        {
            if (_setupDone) return;
            _setupDone = true;
            if (ThermalResistance > 0.0) Thermal = new ThermalState(ThermalResistance, ThermalCapacitance);
            if (BaseEmitterCapacitance > 0.0)
            {
                circuit.Add(new Capacitor(Id + "#cbe", Base, Emitter, BaseEmitterCapacitance));
            }

            if (BaseCollectorCapacitance > 0.0)
            {
                circuit.Add(new Capacitor(Id + "#cbc", Base, Collector, BaseCollectorCapacitance));
            }
        }

        public override void Reset()
        {
            _vbeIter = _vbcIter = _vbeAcc = _vbcAcc = 0.0;
            Thermal?.Reset(25.0);
            CollectorCurrent = BaseCurrent = Vbe = Vce = Power = 0.0;
            ResetJunction();
        }

        /// <summary>A replacement part: cold, undamaged.</summary>
        public override void Repair()
        {
            base.Repair();
            Thermal?.Reset(25.0);
        }

        private void ResetJunction() => UpdateTemperature(25.0);

        internal override void KeepGuess(bool atRest) => (_vbeAcc, _vbcAcc) = atRest ? (0.0, 0.0) : (_vbeIter, _vbcIter);

        public override void BeginStep(StepInfo step)
        {
            _vbeIter = _vbeAcc;
            _vbcIter = _vbcAcc;
            UpdateTemperature(Thermal != null ? Thermal.TemperatureC : step.AmbientTempC);
        }

        /// <summary>
        /// [semitemp] Vt, IS and ISE at the junction's temperature. Only Vt used to follow it, with IS fixed: Vbe then rose with
        /// the temperature (≈+2.3 mV/K) where silicon's falls (≈−2 mV/K), so a warming transistor drew less current, not more.
        /// </summary>
        private void UpdateTemperature(double tempC)
        {
            _vt = AnalogMath.ThermalVoltage(tempC);
            double ratio = (tempC + AnalogMath.ZeroCelsius) / (NominalTempC + AnalogMath.ZeroCelsius);
            double scale = Math.Pow(ratio, SaturationTempExponent) * Math.Exp((ratio - 1.0) * BandGap / _vt);
            _is = SaturationCurrent * scale;
            if (!(_is > 1e-300)) _is = 1e-300;
            _ise = RecombinationCurrent * Math.Pow(scale, 1.0 / Math.Max(1.0, RecombinationEmission));
            _vCrit = AnalogMath.CriticalVoltage(_vt, _is);
        }

        private void Evaluate(double vbe, double vbc, double gmin,
            out double ibe, out double gbe, out double ibc, out double gbc,
            out double ict, out double gmf, out double gmr)
        {
            double ef = AnalogMath.SafeExp(vbe / _vt, out double def);
            double er = AnalogMath.SafeExp(vbc / _vt, out double der);
            double isf = _is / ForwardBeta;
            double isr = _is / ReverseBeta;

            ibe = isf * (ef - 1.0) + gmin * vbe;
            gbe = isf * def / _vt + gmin;
            if (_ise > 0.0)
            {
                // [bjt] recombination in the base-emitter space charge: ISE (e^(vbe / NE·Vt) − 1)
                double ne = Math.Max(1.0, RecombinationEmission) * _vt;
                double el = AnalogMath.SafeExp(vbe / ne, out double del);
                ibe += _ise * (el - 1.0);
                gbe += _ise * del / ne;
            }
            ibc = isr * (er - 1.0) + gmin * vbc;
            gbc = isr * der / _vt + gmin;

            double early = 1.0, dEarly = 0.0;
            if (EarlyVoltage > 0.0)
            {
                early = 1.0 - vbc / EarlyVoltage;
                dEarly = -1.0 / EarlyVoltage;
                if (early < 0.1)
                {
                    early = 0.1;
                    dEarly = 0.0;
                }
            }

            double transport = _is * (ef - er);
            // [bjt] high injection: the transport current over qh = (1 + √(1 + 4 q2)) / 2, q2 = IS (e^(vbe/Vt) − 1) / IKF
            double qh = 1.0, dqhVbe = 0.0;
            if (KneeCurrent > 0.0)
            {
                double q2 = _is * (ef - 1.0) / KneeCurrent;
                if (q2 > 0.0)
                {
                    double root = Math.Sqrt(1.0 + 4.0 * q2);
                    qh = 0.5 * (1.0 + root);
                    dqhVbe = _is * def / _vt / KneeCurrent / root;
                }
            }

            ict = transport * early / qh;
            gmf = (_is * def / _vt - transport / qh * dqhVbe) * early / qh;
            gmr = (-_is * der / _vt * early + transport * dEarly) / qh;
        }

        public override void Stamp(StampContext ctx)
        {
            int c = Collector, b = Base, e = Emitter;
            if (Failure == FailureMode.Short)
            {
                ctx.AddConductance(c, e, 5.0);
                ctx.AddConductance(b, e, ctx.Gmin);
                return;
            }

            if (Failure == FailureMode.Open)
            {
                ctx.AddConductance(c, e, ctx.Gmin);
                ctx.AddConductance(b, e, ctx.Gmin);
                return;
            }

            double p = (double)(int)Polarity;
            double vbe = p * ctx.V(b, e);
            double vbc = p * ctx.V(b, c);
            bool limited = false;
            vbe = AnalogMath.LimitJunction(vbe, _vbeIter, _vt, _vCrit, ref limited);
            vbc = AnalogMath.LimitJunction(vbc, _vbcIter, _vt, _vCrit, ref limited);
            if (limited) ctx.LimitingApplied = true;
            _vbeIter = vbe;
            _vbcIter = vbc;

            Evaluate(vbe, vbc, ctx.Gmin, out double ibe, out double gbe, out double ibc, out double gbc,
                out double ict, out double gmf, out double gmr);
            _lines = (ibe, gbe, ibc, gbc, ict, gmf, gmr);

            // Base-emitter and base-collector junctions.
            ctx.AddConductance(b, e, gbe);
            ctx.AddCurrent(b, e, p * (ibe - gbe * vbe));
            ctx.AddConductance(b, c, gbc);
            ctx.AddCurrent(b, c, p * (ibc - gbc * vbc));

            // Transport current from collector to emitter.
            ctx.AddTransconductance(c, e, b, e, gmf);
            ctx.AddTransconductance(c, e, b, c, gmr);
            ctx.AddCurrent(c, e, p * (ict - gmf * vbe - gmr * vbc));
        }

        // [ilk-tur] the lines it was last stamped as: its three currents at _vbeIter and _vbcIter, and their slopes
        private (double Ibe, double Gbe, double Ibc, double Gbc, double Ict, double Gmf, double Gmr) _lines;

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes)
        {
            if (Failure != FailureMode.None) return true;
            double p = (double)(int)Polarity;
            double vbe = p * ctx.V(Base, Emitter), vbc = p * ctx.V(Base, Collector), offE = vbe - _vbeIter, offC = vbc - _vbcIter;
            if (offE == 0 && offC == 0) return true;
            Evaluate(vbe, vbc, ctx.Gmin, out double ibe, out _, out double ibc, out _, out double ict, out _, out _);
            return Math.Abs(ibe - (_lines.Ibe + _lines.Gbe * offE)) <= relative * Math.Abs(ibe) + amperes &&
                   Math.Abs(ibc - (_lines.Ibc + _lines.Gbc * offC)) <= relative * Math.Abs(ibc) + amperes &&
                   Math.Abs(ict - (_lines.Ict + _lines.Gmf * offE + _lines.Gmr * offC)) <= relative * Math.Abs(ict) + amperes;
        }

        public override void Accept(AcceptContext ctx)
        {
            double p = (double)(int)Polarity;
            double vbe = p * ctx.V(Base, Emitter);
            double vbc = p * ctx.V(Base, Collector);
            _vbeAcc = vbe;
            _vbcAcc = vbc;
            Vbe = ctx.V(Base, Emitter);
            Vce = ctx.V(Collector, Emitter);

            if (Failure == FailureMode.Short)
            {
                CollectorCurrent = Vce * 5.0;
                BaseCurrent = 0.0;
            }
            else if (Failure == FailureMode.Open)
            {
                CollectorCurrent = BaseCurrent = 0.0;
            }
            else
            {
                // [diyot-akimi] as the diode's: on the lines the circuit was solved with, not afresh from voltages held to a thousandth
                double offE = vbe - _vbeIter, offC = vbc - _vbcIter;
                double ibe = _lines.Ibe + _lines.Gbe * offE, ibc = _lines.Ibc + _lines.Gbc * offC, ict = _lines.Ict + _lines.Gmf * offE + _lines.Gmr * offC;
                CollectorCurrent = p * (ict - ibc);
                BaseCurrent = p * (ibe + ibc);
            }

            Power = Vce * CollectorCurrent + Vbe * BaseCurrent;   // [devre-isi] each with its sign: turned round, its base gives back part of what its collector takes
            if (ctx.IsDc) return;
            Thermal?.Advance(Power, ctx.Dt, ctx.AmbientTempC);
            if (!ctx.EnableDamage || IsFailed) return;

            if (Thermal != null && Thermal.TemperatureC >= MaxJunctionTempC)
            {
                Fail(FailureMode.Short, EventCodes.TransistorOverheated, $"jonksiyon aşırı ısındı ({Thermal.TemperatureC:F0} °C, {Power:F2} W)",
                    Invariant($"junction overheated ({Thermal.TemperatureC:F0} °C, {Power:F2} W)"), ctx);
            }
            else if (MaxCollectorCurrent > 0.0 && Math.Abs(CollectorCurrent) > MaxCollectorCurrent * 5.0)
            {
                Fail(FailureMode.Open, EventCodes.TransistorOvercurrent, $"kollektör akımı {CollectorCurrent:F2} A, {MaxCollectorCurrent:G3} A sınırının çok üstünde: transistör yandı",
                    Invariant($"collector current {CollectorCurrent:F2} A, far past its {MaxCollectorCurrent:G3} A limit: the transistor burnt out"), ctx);
            }
            else if (MaxCollectorEmitterVoltage > 0.0 && p * Vce > MaxCollectorEmitterVoltage * 1.2)
            {
                Fail(FailureMode.Short, EventCodes.TransistorBreakdown, $"kollektör-emetör {Vce:F0} V'ta delindi",
                    Invariant($"collector-emitter broke down at {Vce:F0} V"), ctx);
            }
        }

        protected internal override double HeatNow => Power;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "IC", CollectorCurrent);
            sink.Write(Id, "IB", BaseCurrent);
            sink.Write(Id, "VBE", Vbe);
            sink.Write(Id, "VCE", Vce);
            sink.Write(Id, "P", Power);
            if (Thermal != null) sink.Write(Id, "T", Thermal.TemperatureC);
        }

        /// <summary>[gurultu-analizi] SPICE's flicker coefficient K_F and exponent A_F of the base current: K_F·I_B^A_F/f; 0 for none.</summary>
        public double FlickerCoefficient { get; set; }

        public double FlickerExponent { get; set; } = 1.0;

        /// <summary>[gurultu-analizi] Shot noise of the collector (2qI_C, collector to emitter) and of the base (2qI_B, base to emitter), the base's flicker noise.</summary>
        public override void Noise(NoiseContext ctx)
        {
            ctx.Current(Collector, Emitter, NoiseContext.Shot(CollectorCurrent), "shot");
            ctx.Current(Base, Emitter, NoiseContext.Shot(BaseCurrent), "shot");
            if (FlickerCoefficient > 0 && ctx.Frequency > 0)
                ctx.Current(Base, Emitter, FlickerCoefficient * Math.Pow(Math.Abs(BaseCurrent), FlickerExponent) / ctx.Frequency, "flicker");
        }
    }

    /// <summary>
    /// Enhancement MOSFET (Shichman-Hodges level 1) with body diode, gate
    /// capacitances and thermal/over-voltage failure.
    /// </summary>
    public sealed class Mosfet : AnalogDevice
    {
        private double _vgsIter, _vdsIter, _vgsAcc, _vdsAcc;
        private bool _setupDone;

        public Mosfet(string id, int drain, int gate, int source, Polarity polarity = Polarity.N) : base(id)
        {
            Drain = drain;
            Gate = gate;
            Source = source;
            Polarity = polarity;
        }

        public int Drain { get; }
        public int Gate { get; }
        public int Source { get; }
        public Polarity Polarity { get; }

        /// <summary>Threshold voltage magnitude.</summary>
        public double Threshold { get; set; } = 2.0;

        /// <summary>Transconductance parameter K = k' * W / L, in A/V^2.</summary>
        public double Transconductance { get; set; } = 0.5;

        public double ChannelModulation { get; set; } = 0.01;

        public bool BodyDiode { get; set; } = true;
        public double GateSourceCapacitance { get; set; }
        public double GateDrainCapacitance { get; set; }

        /// <summary>[anahtarlama-kaybi] Drain to source (C_oss − C_rss, F): charged to the supply while off, emptied through the channel at turn-on.</summary>
        public double DrainSourceCapacitance { get; set; }

        public double MaxDrainCurrent { get; set; }
        public double MaxDrainSourceVoltage { get; set; }
        public double MaxGateSourceVoltage { get; set; } = 20.0;

        /// <summary>
        /// [mosfet-cig] Single-pulse avalanche energy E_AS (J): what takes its die from 25 °C to 175 °C in one pulse. Its drain is then held at
        /// its breakdown voltage and its die takes the energy. 0: not rated, its maker allows no avalanche.
        /// </summary>
        public double AvalancheEnergy { get; set; }

        /// <summary>[mosfet-cig] Its breakdown over its rated voltage, cold; with <see cref="BreakdownPerKelvin"/> it comes to 1.3 at 175 °C (Vishay AN-1005).</summary>
        private const double BreakdownOverRating = 1.15;

        /// <summary>[mosfet-cig] 0.058 V/K of 55 V (IRFZ44N), 0.11 V/K of 100 V (IRF9540N).</summary>
        private const double BreakdownPerKelvin = 1.1e-3;

        /// <summary>[mosfet-cig] What E_AS warms the die by (K), and how many times that destroys it (typical: 530 mJ of 150 in an IRFZ44N, 700 of 185 in an IRF540N).</summary>
        private const double RatedRise = 150.0, Destroys = 3.5;

        /// <summary>[mosfet-cig] The die's time constant to its tab (s): 1.1–1.8 K/W on E_AS/150 K.</summary>
        private const double DieSeconds = 2e-3;

        private double _flash;            // the die over the tab (K), from avalanches alone
        private double _avalanchePower;

        /// <summary>[mosfet-cig] The avalanche energy its die holds just now (J), held against <see cref="AvalancheEnergy"/>.</summary>
        public double AvalancheLoad => _flash * AvalancheEnergy / RatedRise;

        /// <summary>[mosfet-cig] Told by its body diode at each step's end: the power it broke down with.</summary>
        internal void Avalanche(double power, AcceptContext ctx)
        {
            double mean = 0.5 * (_avalanchePower + power), kept = Math.Exp(-ctx.Dt / DieSeconds);
            _avalanchePower = power;
            if (mean <= 0 && _flash <= 0) return;
            _flash = _flash * kept + mean * RatedRise / AvalancheEnergy * DieSeconds * (1 - kept);
            if (_flash < 1e-6) _flash = 0;
            if (!ctx.EnableDamage || IsFailed || (Thermal?.TemperatureC ?? ctx.AmbientTempC) + _flash < 25 + Destroys * RatedRise) return;
            Fail(FailureMode.Short, EventCodes.MosfetAvalanche, $"{AvalancheLoad * 1000:F0} mJ çığ enerjisiyle yandı (anma {AvalancheEnergy * 1000:F0} mJ)",
                Invariant($"burnt by {AvalancheLoad * 1000:F0} mJ of avalanche energy (rated {AvalancheEnergy * 1000:F0} mJ)"), ctx);
        }

        public double ThermalResistance { get; set; }
        public double ThermalCapacitance { get; set; } = 2e-2;
        public double MaxJunctionTempC { get; set; } = 150.0;
        public ThermalState? Thermal { get; private set; }

        public double DrainCurrent { get; private set; }
        public double Vgs { get; private set; }
        public double Vds { get; private set; }

        /// <summary>What its channel and, [devre-isi] in the same die, its body diode turn into heat (W).</summary>
        public double Power => _channel + (_body?.Power ?? 0.0);

        private double _channel;
        private Diode? _body;

        /// <summary>
        /// [anahtarlama-kaybi] The energy (J) lost in its last switching transition: between off and fully on the channel is
        /// in saturation (V_ds above the overdrive), carrying current with the drain high: the current rising under the clamp,
        /// then the drain falling on the Miller plateau (and mirrored at turn-off). Measured from the solution, as a
        /// double-pulse test measures it; 0 until a transition has ended.
        /// </summary>
        public double LastSwitchingEnergy { get; private set; }

        /// <summary>[anahtarlama-kaybi] Transitions ended so far and the energy all of them lost (J).</summary>
        public int Transitions { get; private set; }

        public double SwitchingEnergy { get; private set; }

        /// <summary>[spice-aygit] The diode between its body and its drain, conducting when the drain-source voltage is reversed.</summary>
        internal Diode NewBodyDiode()
        {
            bool n = Polarity == Polarity.N;
            return new Diode(Id + "#body", n ? Source : Drain, n ? Drain : Source)
            {
                SaturationCurrent = 1e-11,
                Ideality = 1.2,
                SeriesResistance = 0.02,
                BreakdownVoltage = AvalancheEnergy > 0 ? BreakdownOverRating * MaxDrainSourceVoltage : 0,
                BreakdownCurrent = 250e-6,
                Die = this
            };
        }

        private double _transitionEnergy;
        private bool _inTransition;

        /// <summary>
        /// Derives K from the datasheet on-resistance measured at a given gate drive and, when given, drain current: at
        /// that current the drain sits at V_ds = R·I, and the triode equation I = K·(V_ov·V_ds − V_ds²/2)·(1 + λ·V_ds) gives
        /// K (a datasheet's R_ds(on) is at its test current: tens of amperes for a power part, where V_ds is no longer
        /// small). Without a current (or past the triode region) the small-signal value K = 1 / (R·V_ov).
        /// </summary>
        public void SetOnResistance(double rdsOn, double atGateVoltage, double atCurrent = 0.0)
        {
            double overdrive = Math.Abs(atGateVoltage) - Threshold;
            if (overdrive <= 0.0) throw new ArgumentException("Kapı gerilimi eşik geriliminden büyük olmalı.");
            double i = Math.Abs(atCurrent), vds = rdsOn * i;
            if (i > 0.0 && vds < 0.5 * overdrive)
                Transconductance = i / ((overdrive * vds - 0.5 * vds * vds) * (1.0 + ChannelModulation * vds));
            else
                Transconductance = 1.0 / (rdsOn * overdrive);
        }

        public override bool IsNonlinear => true;

        public override void Setup(AnalogCircuit circuit)
        {
            if (_setupDone) return;
            _setupDone = true;
            if (ThermalResistance > 0.0) Thermal = new ThermalState(ThermalResistance, ThermalCapacitance);
            if (BodyDiode)
            {
                _body = circuit.Add(NewBodyDiode());
            }

            if (GateSourceCapacitance > 0.0)
            {
                circuit.Add(new Capacitor(Id + "#cgs", Gate, Source, GateSourceCapacitance));
            }

            if (GateDrainCapacitance > 0.0)
            {
                circuit.Add(new Capacitor(Id + "#cgd", Gate, Drain, GateDrainCapacitance));
            }

            if (DrainSourceCapacitance > 0.0)
            {
                circuit.Add(new Capacitor(Id + "#cds", Drain, Source, DrainSourceCapacitance));
            }
        }

        public override void Reset()
        {
            _vgsIter = _vdsIter = _vgsAcc = _vdsAcc = 0.0;
            Thermal?.Reset(25.0);
            DrainCurrent = Vgs = Vds = _channel = 0.0;
            LastSwitchingEnergy = SwitchingEnergy = _transitionEnergy = _flash = _avalanchePower = 0.0;
            Transitions = 0;
            _inTransition = false;
        }

        /// <summary>A replacement part: cold, undamaged.</summary>
        public override void Repair()
        {
            base.Repair();
            _flash = _avalanchePower = 0;
            Thermal?.Reset(25.0);
        }

        internal override void KeepGuess(bool atRest) => (_vgsAcc, _vdsAcc) = atRest ? (0.0, 0.0) : (_vgsIter, _vdsIter);

        public override void BeginStep(StepInfo step)
        {
            if (AvalancheEnergy > 0 && _body != null)
            {
                double breaks = BreakdownOverRating * MaxDrainSourceVoltage * (1 + BreakdownPerKelvin * ((Thermal?.TemperatureC ?? step.AmbientTempC) + _flash - 25));
                if (Math.Abs(breaks - _body.BreakdownVoltage) > 0.01) _body.BreakdownVoltage = breaks;   // (the diode's laws are worked out anew only then)
            }

            _vgsIter = _vgsAcc;
            _vdsIter = _vdsAcc;
        }

        private void Evaluate(double vgs, double vds, out double id, out double gm, out double gds)
        {
            bool reverse = vds < 0.0;
            double vg = reverse ? vgs - vds : vgs;
            double vd = reverse ? -vds : vds;
            double vov = vg - Threshold;
            double k = Transconductance;

            // Positive temperature coefficient of the channel resistance.
            if (Thermal != null)
            {
                double t = Thermal.TemperatureC + AnalogMath.ZeroCelsius;
                k *= Math.Pow(t / (25.0 + AnalogMath.ZeroCelsius), -1.5);
            }

            double i, m, d;
            if (vov <= 0.0)
            {
                i = m = d = 0.0;
            }
            else if (vd < vov)
            {
                double lam = 1.0 + ChannelModulation * vd;
                double core = vov * vd - 0.5 * vd * vd;
                i = k * core * lam;
                m = k * vd * lam;
                d = k * (vov - vd) * lam + k * core * ChannelModulation;
            }
            else
            {
                double lam = 1.0 + ChannelModulation * vd;
                i = 0.5 * k * vov * vov * lam;
                m = k * vov * lam;
                d = 0.5 * k * vov * vov * ChannelModulation;
            }

            if (reverse)
            {
                id = -i;
                gm = -m;
                gds = m + d;
            }
            else
            {
                id = i;
                gm = m;
                gds = d;
            }
        }

        public override void Stamp(StampContext ctx)
        {
            // The gate is insulated; a leakage path keeps a floating gate solvable.
            ctx.AddConductance(Gate, Source, ctx.Gmin);

            if (Failure == FailureMode.Short)
            {
                ctx.AddConductance(Drain, Source, 20.0);
                ctx.AddConductance(Gate, Source, 0.01);
                return;
            }

            if (Failure == FailureMode.Open)
            {
                ctx.AddConductance(Drain, Source, ctx.Gmin);
                return;
            }

            double p = (double)(int)Polarity;
            double vgs = p * ctx.V(Gate, Source);
            double vds = p * ctx.V(Drain, Source);

            // [mosfet-ters] Its gate is held to the end that is the source just now, and the three voltages stay those of three
            // points: cut each by itself, a transistor lying backwards with its gate on its drain (0 V between them) was taken
            // for one 2.5 V above that end, 6 A flowed in one that was off, and the iteration ran off to a million volts.
            bool backwards = _vdsIter < 0, limited = false;
            double gate = backwards ? vgs - vds : vgs, gateWas = backwards ? _vgsIter - _vdsIter : _vgsIter;
            if (Math.Abs(gate - gateWas) > 1.5)
            {
                double held = gateWas + Math.Sign(gate - gateWas) * 1.5;
                vds += backwards ? gate - held : held - gate;   // the other end stays where it is
                if (!backwards) vgs = held;
                limited = true;
            }

            double dvds = vds - _vdsIter;
            double maxDvds = Math.Max(4.0, Math.Abs(_vdsIter));
            if (Math.Abs(dvds) > maxDvds)
            {
                double held = _vdsIter + Math.Sign(dvds) * maxDvds;
                if (backwards) vgs += held - vds;
                vds = held;
                limited = true;
            }

            if (limited) ctx.LimitingApplied = true;
            _vgsIter = vgs;
            _vdsIter = vds;

            Evaluate(vgs, vds, out double id, out double gm, out double gds);
            _line = (id, gm, gds);
            ctx.AddTransconductance(Drain, Source, Gate, Source, gm);
            ctx.AddConductance(Drain, Source, gds + ctx.Gmin);
            ctx.AddCurrent(Drain, Source, p * (id - gm * vgs - gds * vds));
        }

        private (double Id, double Gm, double Gds) _line;   // [ilk-tur] the line it was last stamped as, at _vgsIter and _vdsIter

        internal override bool TellsIfHeld => true;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes)
        {
            if (Failure != FailureMode.None) return true;
            double p = (double)(int)Polarity;
            double vgs = p * ctx.V(Gate, Source), vds = p * ctx.V(Drain, Source), offG = vgs - _vgsIter, offD = vds - _vdsIter;
            if (offG == 0 && offD == 0) return true;
            Evaluate(vgs, vds, out double id, out _, out _);
            return Math.Abs(id - (_line.Id + _line.Gm * offG + _line.Gds * offD)) <= relative * Math.Abs(id) + amperes;
        }

        public override void Accept(AcceptContext ctx)
        {
            double p = (double)(int)Polarity;
            Vgs = ctx.V(Gate, Source);
            Vds = ctx.V(Drain, Source);
            _vgsAcc = p * Vgs;
            _vdsAcc = p * Vds;

            if (Failure == FailureMode.Short)
            {
                DrainCurrent = Vds * 20.0;
            }
            else if (Failure == FailureMode.Open)
            {
                DrainCurrent = 0.0;
            }
            else
            {
                DrainCurrent = p * (_line.Id + _line.Gm * (_vgsAcc - _vgsIter) + _line.Gds * (_vdsAcc - _vdsIter));   // [diyot-akimi] on the line the circuit was solved with
            }

            _channel = Math.Abs(Vds * DrainCurrent) + (Failure == FailureMode.Short ? 0.01 * Vgs * Vgs : 0);   // [devre-isi] and through its pierced gate
            if (ctx.IsDc) return;
            CountTransition(ctx.Dt);
            Thermal?.Advance(Power, ctx.Dt, ctx.AmbientTempC, AvalancheEnergy > 0 ? Math.Max(0, Power - _avalanchePower) : Power);   // [paket-isi]
            CheckRatings(p, ctx);   // [gecerlilik-uyari]
            if (!ctx.EnableDamage || IsFailed) return;

            if (Thermal != null && Thermal.TemperatureC >= MaxJunctionTempC)
            {
                Fail(FailureMode.Short, EventCodes.MosfetOverheated, $"jonksiyon aşırı ısındı ({Thermal.TemperatureC:F0} °C, {Power:F1} W)",
                    Invariant($"junction overheated ({Thermal.TemperatureC:F0} °C, {Power:F1} W)"), ctx);
            }
            else if (MaxGateSourceVoltage > 0.0 && Math.Abs(Vgs) > MaxGateSourceVoltage * 1.25)
            {
                Fail(FailureMode.Short, EventCodes.MosfetGateBreakdown, $"gate oksidi delindi (Vgs = {Vgs:F0} V)",
                    Invariant($"gate oxide broke down (Vgs = {Vgs:F0} V)"), ctx);
            }
            else if (MaxDrainSourceVoltage > 0.0 && !(AvalancheEnergy > 0) && p * Vds > MaxDrainSourceVoltage * 1.2)
            {
                Fail(FailureMode.Short, EventCodes.MosfetAvalanche, $"drain-source çığ kırılması {Vds:F0} V'ta",
                    Invariant($"drain-source avalanche breakdown at {Vds:F0} V"), ctx);
            }
        }

        /// <summary>[anahtarlama-kaybi] Adds the step's loss to a transition while the channel is in saturation and conducting.</summary>
        private void CountTransition(double dt)
        {
            bool reverse = _vdsAcc < 0.0;
            double vov = (reverse ? _vgsAcc - _vdsAcc : _vgsAcc) - Threshold, vd = Math.Abs(_vdsAcc);
            bool switching = !IsFailed && vov > 0.0 && vd >= vov && Math.Abs(DrainCurrent) > 1e-6;
            if (switching)
            {
                _transitionEnergy += _channel * dt;
                _inTransition = true;
            }
            else if (_inTransition)
            {
                LastSwitchingEnergy = _transitionEnergy;
                SwitchingEnergy += _transitionEnergy;
                Transitions++;
                _transitionEnergy = 0.0;
                _inTransition = false;
            }
        }

        private bool _pastRating;
        private double _carried;          // [akac-akimi] how long it has carried more than its rated current without a pause (s)

        /// <summary>
        /// [gecerlilik-uyari] Past its rated drain-source voltage or drain current its model is past where it was fitted (the
        /// data sheet's safe area): said once going past, once coming back under 95 % of them. [akac-akimi] The current is its
        /// lasting one: a sheet lets a pulse of ten milliseconds or less be several times as strong.
        /// </summary>
        private void CheckRatings(double p, AcceptContext ctx)
        {
            if (IsFailed) return;
            double v = MaxDrainSourceVoltage > 0 && !(AvalancheEnergy > 0) ? p * Vds / MaxDrainSourceVoltage : 0;   // [mosfet-cig] (its breakdown is modelled)
            double i = MaxDrainCurrent > 0 ? Math.Abs(DrainCurrent) / MaxDrainCurrent : 0;
            _carried = i > 1 && !ctx.IsDc ? _carried + ctx.Dt : 0;
            if (!_pastRating && _carried < 10e-3) i = Math.Min(i, 1);
            double worst = Math.Max(v, i);
            bool past = _pastRating ? worst > 0.95 : worst > 1;
            if (past == _pastRating) return;
            _pastRating = past;
            if (past)
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Warning, EventCodes.ModelLimit,
                    v >= i ? $"Vds {p * Vds:F1} V, anma değerinin ({MaxDrainSourceVoltage:F0} V) üstünde: model güvenli çalışma alanının dışında"
                           : $"{Math.Abs(DrainCurrent):F2} A, anma akımının ({MaxDrainCurrent:F1} A) üstünde: model güvenli çalışma alanının dışında",
                    v >= i ? Invariant($"Vds {p * Vds:F1} V, over its rating ({MaxDrainSourceVoltage:F0} V): past the model's safe operating area")
                           : Invariant($"{Math.Abs(DrainCurrent):F2} A, over its rating ({MaxDrainCurrent:F1} A): past the model's safe operating area")));
            else
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.ModelLimitBack,
                    "yeniden anma değerlerinin içinde", "back within its ratings"));
        }

        protected internal override double HeatNow => Power;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "ID", DrainCurrent);
            sink.Write(Id, "VGS", Vgs);
            sink.Write(Id, "VDS", Vds);
            sink.Write(Id, "P", Power);
            sink.Write(Id, "ESW", LastSwitchingEnergy);
            if (Thermal != null) sink.Write(Id, "T", Thermal.TemperatureC);
        }

        /// <summary>[gurultu-analizi] SPICE's flicker coefficient K_F and exponent A_F of the drain current: K_F·I_D^A_F/f; 0 for none.</summary>
        public double FlickerCoefficient { get; set; }

        public double FlickerExponent { get; set; } = 1.0;

        /// <summary>
        /// [gurultu-analizi] The channel's thermal noise, the long-channel ⁸⁄₃kT·K·V_ov·(1 + η + η²)/(1 + η), η = 1 − V_ds/V_ov in
        /// the triode region and 0 in saturation: ⁸⁄₃kT·g_m saturated, 4kT·g_ds0 at V_ds = 0 (a resistor's). Its flicker noise.
        /// </summary>
        public override void Noise(NoiseContext ctx)
        {
            if (IsFailed) return;
            bool reverse = _vdsAcc < 0.0;
            double vov = (reverse ? _vgsAcc - _vdsAcc : _vgsAcc) - Threshold, vd = Math.Abs(_vdsAcc);
            if (vov <= 0.0) return;
            double k = Transconductance;
            if (Thermal != null) k *= Math.Pow((Thermal.TemperatureC + AnalogMath.ZeroCelsius) / (25.0 + AnalogMath.ZeroCelsius), -1.5);
            double eta = vd < vov ? 1.0 - vd / vov : 0.0;
            double g = k * vov * (1.0 + eta + eta * eta) / (1.0 + eta);
            ctx.Current(Drain, Source, 8.0 / 3.0 * AnalogMath.Boltzmann * ctx.KelvinOf(this) * g, "thermal");
            if (FlickerCoefficient > 0 && ctx.Frequency > 0)
                ctx.Current(Drain, Source, FlickerCoefficient * Math.Pow(Math.Abs(DrainCurrent), FlickerExponent) / ctx.Frequency, "flicker");
        }
    }
}
