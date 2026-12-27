using System;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// Independent voltage source with optional series resistance. The branch
    /// current is the current flowing from the + node through the source to the
    /// - node, so a source that delivers power has a negative branch current.
    /// </summary>
    public class VoltageSource : AnalogDevice
    {
        public VoltageSource(string id, int plus, int minus, Waveform waveform) : base(id)
        {
            Plus = plus;
            Minus = minus;
            Waveform = waveform ?? throw new ArgumentNullException(nameof(waveform));
        }

        public int Plus { get; }
        public int Minus { get; }
        public Waveform Waveform { get; set; }
        public double SeriesResistance { get; set; }

        /// <summary>Terminal voltage after the last accepted step.</summary>
        public double Voltage { get; protected set; }

        /// <summary>Current delivered out of the + terminal.</summary>
        public double Current { get; protected set; }

        public override int BranchCount => 1;

        /// <summary>Open-circuit voltage used for the step ending at <paramref name="time"/>.</summary>
        protected virtual double SourceVoltage(double time) => Waveform.Value(time);

        public override double NextBreakpoint(double time) => Waveform.NextBreakpoint(time);

        public override void Stamp(StampContext ctx)
        {
            int k = BranchBase;
            ctx.AddBranchCurrent(Plus, Minus, k);

            // V(+) - V(-) - Rs * i = Vsource
            ctx.AddRowNode(k, Plus, 1.0);
            ctx.AddRowNode(k, Minus, -1.0);
            if (SeriesResistance > 0.0) ctx.AddMatrix(k, k, -SeriesResistance);
            ctx.AddRhs(k, SourceVoltage(ctx.Time) * ctx.SourceScale);
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(Plus, Minus);
            Current = -ctx.Unknown(BranchBase);
        }

        protected internal override double HeatNow => Voltage * Current;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "P", Voltage * Current);
        }
    }

    /// <summary>Independent current source pushing current out of its + terminal into the circuit.</summary>
    public sealed class CurrentSource : AnalogDevice
    {
        public CurrentSource(string id, int plus, int minus, Waveform waveform) : base(id)
        {
            Plus = plus;
            Minus = minus;
            Waveform = waveform ?? throw new ArgumentNullException(nameof(waveform));
        }

        public int Plus { get; }
        public int Minus { get; }
        public Waveform Waveform { get; set; }
        public double Voltage { get; private set; }
        public double Current { get; private set; }

        public override double NextBreakpoint(double time) => Waveform.NextBreakpoint(time);

        public override void Stamp(StampContext ctx)
        {
            // Inside the source the current flows from - to +.
            ctx.AddCurrent(Minus, Plus, Waveform.Value(ctx.Time) * ctx.SourceScale);
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(Plus, Minus);
            Current = Waveform.Value(ctx.Time);
        }

        protected internal override double HeatNow => Voltage * Current;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "P", Voltage * Current);
        }
    }

    public enum BatteryChemistry
    {
        Alkaline,
        NiMH,
        LithiumIon,
        LiFePO4,
        LeadAcid,
        LithiumCoin,
        ZincCarbon
    }

    /// <summary>
    /// Battery pack: open-circuit voltage follows the state of charge along a
    /// chemistry-specific curve, internal resistance rises as the cells empty,
    /// and the charge is integrated from the delivered current. [cold-cell] The
    /// cell's temperature (its own, which the world's heat network drives) slows
    /// its chemistry: its resistances follow Arrhenius and the charge it can
    /// deliver shrinks in the cold, coming back as it warms.
    /// </summary>
    public sealed class Battery : VoltageSource
    {
        private static readonly double[] CurveSoc = { 0.0, 0.05, 0.20, 0.50, 0.80, 1.0 };

        private double _ocv;
        private double _baseResistance;
        private double _available = 1.0;
        private bool _coldCut;
        private double _room = 25.0;

        public Battery(string id, int plus, int minus, BatteryChemistry chemistry, int cells, double capacityAh)
            : base(id, plus, minus, new DcWaveform(0.0))
        {
            if (cells < 1) throw new ArgumentOutOfRangeException(nameof(cells));
            Chemistry = chemistry;
            Cells = cells;
            CapacityAh = capacityAh;
            _baseResistance = DefaultCellResistance(chemistry) * cells;
            SeriesResistance = _baseResistance;
            StateOfCharge = 1.0;
            Ageing = new BatteryAgeing(chemistry);
        }

        /// <summary>
        /// [pil-yaslanma] Its age: the capacity it has lost and the resistance it has gained to calendar time and cycling.
        /// Set its past with <see cref="BatteryAgeing.Start"/>; a run ages it further, by the time and charge it lives through.
        /// </summary>
        public BatteryAgeing Ageing { get; }

        /// <summary>[pil-yaslanma] The charge it holds now (Ah): its rated capacity times its state of health.</summary>
        public double EffectiveCapacityAh => CapacityAh * Ageing.Health;

        /// <summary>The chemical energy left in it: its charge × its open-circuit voltage along its curve (J).</summary>
        public double EnergyLeft
        {
            get
            {
                double soc = Math.Max(0, Math.Min(1, StateOfCharge)), sum = 0;
                for (int i = 1; i < CurveSoc.Length && CurveSoc[i - 1] < soc; i++)   // [pil-sarji] straight between the curve's points: exactly its area
                {
                    double to = Math.Min(soc, CurveSoc[i]);
                    sum += 0.5 * (CellVoltage(Chemistry, CurveSoc[i - 1]) + CellVoltage(Chemistry, to)) * (to - CurveSoc[i - 1]);
                }

                return sum * Cells * EffectiveCapacityAh * 3600;   // [pil-yaslanma] what its age has left
            }
        }

        // [pil-yaslanma] the depth of the half-cycle under way: where its charge stood when the current last turned
        private double _turnSoc = 1, _lastSign;

        public BatteryChemistry Chemistry { get; }
        public int Cells { get; }
        public double CapacityAh { get; set; }

        /// <summary>[pil-c] The continuous discharge rate told on the pack (1/h: a 25C pack gives 25 times its capacity); 0: its chemistry's.</summary>
        public double DischargeRate { get; set; }

        /// <summary>Internal resistance of the fresh pack in ohms.</summary>
        public double InternalResistance
        {
            get => _baseResistance;
            set => _baseResistance = Math.Max(value, 1e-4);
        }

        /// <summary>Remaining charge, 0..1.</summary>
        public double StateOfCharge { get; set; }

        /// <summary>Charge at power-on; restored by <see cref="Reset"/>.</summary>
        public double InitialStateOfCharge { get; set; } = 1.0;

        public bool Rechargeable =>
            Chemistry == BatteryChemistry.NiMH || Chemistry == BatteryChemistry.LithiumIon ||
            Chemistry == BatteryChemistry.LiFePO4 || Chemistry == BatteryChemistry.LeadAcid;

        public double OpenCircuitVoltage => _ocv;

        public bool IsDepleted => StateOfCharge <= 0.0;

        /// <summary>[pil-sarji] The energy (J) its chemistry gave in the last step, below nought what it stored: at its charge's voltage, what the cold keeps back of that being its own loss.</summary>
        internal double ChemicalStep { get; private set; }

        /// <summary>
        /// [pil-sarji] The heat (J) it made in the last step: what its chemistry gave that neither its terminals got nor its
        /// polarisation holds. A cell takes no more charge than it holds, and a primary cell none: all of what is pushed into
        /// it then is heat (oxygen made at one electrode and taken up at the other in a nickel-metal hydride cell, gas in the others).
        /// </summary>
        internal double LostStep { get; private set; }

        private double _wasCurrent, _wasPower;   // at the last step's end
        private bool _ran;

        /// <summary>[pil-sarji] What its polarisation holds (J): a capacitance beside a resistance, which lets it go as heat over its time constant.</summary>
        internal override double Stored => _held;

        private double _held;

        /// <summary>[pil-sarji] The charge pushed into it that it could not hold, and all it has given, since the run began (A·s).</summary>
        public double RefusedCharge { get; private set; }

        public double GivenCharge { get; private set; }

        private double _burnt;   // J

        /// <summary>[pil-sarji] The chemical energy it still held as it burnt or leaked (J), told once.</summary>
        internal double TakeBurnt()
        {
            double left = _burnt;
            _burnt = 0.0;
            return left;
        }

        public static double NominalCellVoltage(BatteryChemistry chemistry)
        {
            switch (chemistry)
            {
                case BatteryChemistry.NiMH: return 1.2;
                case BatteryChemistry.LithiumIon: return 3.7;
                case BatteryChemistry.LiFePO4: return 3.2;
                case BatteryChemistry.LeadAcid: return 2.0;
                case BatteryChemistry.LithiumCoin: return 3.0;
                default: return 1.5;
            }
        }

        private static double DefaultCellResistance(BatteryChemistry chemistry)
        {
            switch (chemistry)
            {
                case BatteryChemistry.NiMH: return 0.03;
                case BatteryChemistry.LithiumIon: return 0.05;
                case BatteryChemistry.LiFePO4: return 0.03;
                case BatteryChemistry.LeadAcid: return 0.01;
                case BatteryChemistry.LithiumCoin: return 15.0;
                case BatteryChemistry.ZincCarbon: return 0.5;
                default: return 0.15;
            }
        }

        // Cell voltage at 0, 5, 20, 50, 80 and 100 % charge (shared, read-only: called every time step).
        private static readonly double[] NiMHCurve = { 1.00, 1.10, 1.20, 1.25, 1.30, 1.40 };
        private static readonly double[] LithiumIonCurve = { 3.00, 3.50, 3.70, 3.82, 4.05, 4.20 };
        private static readonly double[] LiFePO4Curve = { 2.50, 3.10, 3.25, 3.30, 3.33, 3.45 };
        private static readonly double[] LeadAcidCurve = { 1.75, 1.93, 1.97, 2.02, 2.07, 2.12 };
        private static readonly double[] LithiumCoinCurve = { 2.00, 2.70, 2.90, 2.95, 3.00, 3.20 };
        private static readonly double[] ZincCarbonCurve = { 0.80, 1.00, 1.15, 1.30, 1.45, 1.55 };
        private static readonly double[] DefaultCurve = { 0.90, 1.05, 1.20, 1.30, 1.45, 1.60 };

        private static double[] CellCurve(BatteryChemistry chemistry)
        {
            switch (chemistry)
            {
                case BatteryChemistry.NiMH: return NiMHCurve;
                case BatteryChemistry.LithiumIon: return LithiumIonCurve;
                case BatteryChemistry.LiFePO4: return LiFePO4Curve;
                case BatteryChemistry.LeadAcid: return LeadAcidCurve;
                case BatteryChemistry.LithiumCoin: return LithiumCoinCurve;
                case BatteryChemistry.ZincCarbon: return ZincCarbonCurve;
                default: return DefaultCurve;
            }
        }

        public static double CellVoltage(BatteryChemistry chemistry, double soc)
        {
            double[] curve = CellCurve(chemistry);
            soc = AnalogMath.Clamp(soc, 0.0, 1.0);
            for (int i = 1; i < CurveSoc.Length; i++)
            {
                if (soc <= CurveSoc[i])
                {
                    double t = (soc - CurveSoc[i - 1]) / (CurveSoc[i] - CurveSoc[i - 1]);
                    return curve[i - 1] + (curve[i] - curve[i - 1]) * t;
                }
            }

            return curve[curve.Length - 1];
        }

        public override void Reset()
        {
            StateOfCharge = AnalogMath.Clamp(InitialStateOfCharge, 0.0, 1.0);
            Thermal.Reset(25.0);
            _polarization = 0.0;
            _coldCut = false;
            ChemicalStep = LostStep = RefusedCharge = GivenCharge = _burnt = _fire = _gaveOff = _held = _wasCurrent = _wasPower = 0.0;
            _ran = false;
            UpdateModel();
        }

        public override void BeginStep(StepInfo step)
        {
            _room = step.AmbientTempC;
            UpdateModel();
        }

        // [cold-cell] Activation energy of the cell's resistance (J/mol): its charge transfer and its electrolyte's
        // conduction slow in the cold (a lithium-ion cell's DC resistance ×2.2 at 0 °C, ×3.3 at −10 °C, ×0.6 at 45 °C;
        // alkaline and zinc–carbon worse); a fifth of it, the contacts and current collectors, does not change.
        private static double ActivationEnergy(BatteryChemistry chemistry) => chemistry switch
        {
            BatteryChemistry.LiFePO4 => 30e3,
            BatteryChemistry.Alkaline => 30e3,
            BatteryChemistry.ZincCarbon => 32e3,
            BatteryChemistry.LeadAcid => 22e3,
            _ => 25e3
        };

        private const double FixedShare = 0.2;

        /// <summary>[cold-cell] How much the cell's resistances are multiplied by at <paramref name="tempC"/> (1 at 25 °C).</summary>
        public static double ResistanceFactor(BatteryChemistry chemistry, double tempC)
        {
            double t = Math.Max(-60.0, Math.Min(120.0, tempC)) + AnalogMath.ZeroCelsius;
            return FixedShare + (1 - FixedShare) * Math.Exp(ActivationEnergy(chemistry) / 8.314462618 * (1 / t - 1 / 298.15));
        }

        // [cold-cell] The share of its charge a cell delivers at −20, −10, 0 and 25 °C and above (manufacturers' curves at
        // moderate drain: a lithium-ion cell 82 % at −10 °C, an alkaline cell under half).
        private static readonly double[] ColdTemps = { -20.0, -10.0, 0.0, 25.0 };

        private static double[] ColdShares(BatteryChemistry chemistry) => chemistry switch
        {
            BatteryChemistry.LithiumIon => new[] { 0.70, 0.82, 0.92, 1.0 },
            BatteryChemistry.LiFePO4 => new[] { 0.55, 0.70, 0.85, 1.0 },
            BatteryChemistry.NiMH => new[] { 0.50, 0.70, 0.85, 1.0 },
            BatteryChemistry.LeadAcid => new[] { 0.60, 0.72, 0.85, 1.0 },
            BatteryChemistry.LithiumCoin => new[] { 0.70, 0.85, 0.95, 1.0 },
            BatteryChemistry.ZincCarbon => new[] { 0.10, 0.30, 0.60, 1.0 },
            _ => new[] { 0.20, 0.45, 0.70, 1.0 }   // alkaline
        };

        /// <summary>[cold-cell] The share of its charge the cell can deliver at <paramref name="tempC"/> (1 at 25 °C and above).</summary>
        public static double AvailableShare(BatteryChemistry chemistry, double tempC)
        {
            var share = ColdShares(chemistry);
            if (tempC >= ColdTemps[ColdTemps.Length - 1]) return 1.0;
            int i = 1;
            while (i < ColdTemps.Length - 1 && tempC > ColdTemps[i]) i++;
            double f = (tempC - ColdTemps[i - 1]) / (ColdTemps[i] - ColdTemps[i - 1]);
            return Math.Max(0.05, Math.Min(1.0, share[i - 1] + (share[i] - share[i - 1]) * f));
        }

        /// <summary>[cold-cell] The share of its charge the cell can deliver now, at its temperature.</summary>
        public double AvailableFraction => _available;

        /// <summary>
        /// [cold-cell] The charge the cell can deliver now, as a share of what it can at its temperature: the part the cold
        /// holds back is the last of it, so a cold cell reads emptier, cuts sooner and gives the rest back as it warms.
        /// </summary>
        public double DeliverableCharge => _available <= 0 ? 0 : AnalogMath.Clamp((StateOfCharge - (1.0 - _available)) / _available, 0.0, 1.0);

        /// <summary>A replaced pack: fresh charge, cool, no short.</summary>
        public override void Repair()
        {
            base.Repair();
            _short = 0.0;
            Thermal.Reset(_room);
            _coldCut = false;
            StateOfCharge = AnalogMath.Clamp(InitialStateOfCharge, 0.0, 1.0);
            UpdateModel();
        }

        private void UpdateModel()
        {
            // [cold-cell] the charge it can deliver at its temperature, and its chemistry's pace there
            double tempC = Thermal.TemperatureC;
            _available = AvailableShare(Chemistry, tempC);
            double soc = DeliverableCharge;
            // The last 0.2 % of the charge: the voltage falls off the knee to zero instead of dropping in one
            // step (a cliff the solver cannot follow); a lithium pack's protection board cuts on the way down.
            // [yanan-acilir] one that burnt out holds nothing and takes no charge either: a higher supply across it charged
            // it on at hundreds of amperes, at 3000 °C
            bool dead = soc <= 0.0 || Failure == FailureMode.Open;
            _ocv = dead ? 0.0 : Cells * CellVoltage(Chemistry, soc) * Math.Min(1.0, soc / EmptyKnee);

            // Resistance climbs steeply over the last part of the discharge.
            double depletion = 1.0 - soc;
            SeriesResistance = _baseResistance * Ageing.ResistanceGrowth * ResistanceFactor(Chemistry, tempC) * (1.0 + 3.0 * depletion * depletion * depletion * depletion) +
                               (dead ? 1e6 : 0.0);   // [pil-yaslanma] grown with its age
        }

        /// <summary>Charge fraction below which the open-circuit voltage falls linearly to zero.</summary>
        public const double EmptyKnee = 0.002;

        protected override double SourceVoltage(double time) => _ocv - _polarization;

        // [thermal] Polarization: besides the instant I·R drop, a cell's voltage keeps sagging for seconds
        // under load (diffusion in the electrolyte) and recovers slowly afterwards — an alkaline AA
        // feeding a stalled motor "collapses", a LiPo much less. First-order RC per chemistry.
        private double _polarization;

        /// <summary>Polarization resistance of the pack (Ω) and its time constant (s).</summary>
        public double PolarizationResistance { get; set; } = -1;

        public double PolarizationTime { get; set; } = -1;

        private (double R, double Tau) Polarization()
        {
            double r = PolarizationResistance >= 0 ? PolarizationResistance : Cells * Chemistry switch
            {
                BatteryChemistry.Alkaline => 0.25,
                BatteryChemistry.ZincCarbon => 0.6,
                BatteryChemistry.NiMH => 0.02,
                BatteryChemistry.LithiumIon => 0.02,
                BatteryChemistry.LiFePO4 => 0.015,
                BatteryChemistry.LeadAcid => 0.01,
                _ => 0.05
            } * ResistanceFactor(Chemistry, Thermal.TemperatureC);   // [cold-cell] charge transfer slows in the cold too
            double tau = PolarizationTime > 0 ? PolarizationTime : Chemistry == BatteryChemistry.Alkaline || Chemistry == BatteryChemistry.ZincCarbon ? 15.0 : 30.0;
            return (r, tau);
        }

        /// <summary>Present polarization drop (V).</summary>
        public double PolarizationVoltage => _polarization;

        /// <summary>Fault injection: a short of this resistance across the terminals (0 = none).</summary>
        public double ShortCircuitResistance
        {
            get => _short;
            set
            {
                if (_short == value) return;
                _short = Math.Max(0.0, value);
                PendingDiscontinuity = true;
            }
        }

        private double _short;

        public override void Stamp(StampContext ctx)
        {
            base.Stamp(ctx);
            if (_short > 0.0) ctx.AddConductance(Plus, Minus, 1.0 / _short);
        }

        /// <summary>Pack temperature (internal I²R heating against its thermal mass).</summary>
        public ThermalState Thermal { get; } = new ThermalState(25.0, 15.0);

        /// <summary>[hucre-yangini] The temperature a pack fails at: a lithium-ion cell's separator melts at 130 °C, lithium iron phosphate holds to 195 °C, the watery ones leak at 95 °C.</summary>
        public double RunawayTempC { get => _failsAt ?? (Chemistry == BatteryChemistry.LiFePO4 ? 195.0 : IsLithium ? 130.0 : 95.0); set => _failsAt = value; }

        private double? _failsAt;

        /// <summary>[hucre-yangini] Whether it catches fire as it fails: a lithium iron phosphate cell only gives off gas.</summary>
        internal bool Burns => IsLithium && Chemistry != BatteryChemistry.LiFePO4;

        /// <summary>
        /// [hucre-yangini] The heat its own body takes as it runs away, against the electrical energy it held, and how fast (s). An
        /// 18650 gives off 1.28–1.63 times that energy and keeps 20–30 % of it, the rest leaves with the gas and what is thrown out
        /// (NASA's fractional calorimeter); it is through in under two seconds. A lithium iron phosphate cell warms by some 60 K, slowly.
        /// </summary>
        private (double Share, double Time) RunawayHeat => Burns ? (1.45 * 0.25, 0.7) : Chemistry == BatteryChemistry.LiFePO4 ? (0.15, 600.0) : (0.0, 1.0);

        private double _fire, _gaveOff;

        /// <summary>[hucre-yangini] The heat (J) its reactions have put into its body since it was last asked.</summary>
        internal double TakeFire()
        {
            double gave = _gaveOff;
            _gaveOff = 0.0;
            return gave;
        }

        /// <summary>[hucre-yangini] The heat its body holds (J/K); by its chemistry's weight for its capacity while it is not given.</summary>
        public double HeatCapacity { get; set; }

        /// <summary>[hucre-yangini] J/K for one ampere-hour of one cell: an 18650's 47 g, an AA cell's 23 g and so on, at 1 J/(g·K).</summary>
        private double HeatCapacityPerAh => Chemistry switch
        {
            BatteryChemistry.LithiumIon => 15.7,
            BatteryChemistry.LithiumCoin => 13.6,
            BatteryChemistry.LiFePO4 => 25.0,
            BatteryChemistry.NiMH => 13.5,
            BatteryChemistry.LeadAcid => 57.0,
            BatteryChemistry.ZincCarbon => 17.0,
            _ => 9.2
        };

        public bool IsLithium =>
            Chemistry == BatteryChemistry.LithiumIon || Chemistry == BatteryChemistry.LiFePO4 || Chemistry == BatteryChemistry.LithiumCoin;

        public override void Accept(AcceptContext ctx)
        {
            base.Accept(ctx);
            if (ctx.IsDc) return;
            // [pil-sarji] over the step as the circuit's books count it: the mean of its ends, or its end where it was solved so
            double current = Current, power = Voltage * Current;
            bool mean = ctx.Trapezoidal && !ctx.AfterBreak && _ran;
            if (mean) (current, power) = (0.5 * (current + _wasCurrent), 0.5 * (power + _wasPower));
            (_wasCurrent, _wasPower, _ran) = (Current, Voltage * Current, true);
            double given = power * ctx.Dt;
            if (CapacityAh <= 0.0)
            {
                ChemicalStep = _ocv * current * ctx.Dt;
                LostStep = ChemicalStep - given;
                return;
            }

            var (rp, tp) = Polarization();
            _polarization += (current * rp - _polarization) * (1.0 - Math.Exp(-ctx.Dt / tp));   // exact first-order step

            // [pil-sarji] the charge it takes or gives, no more than it can hold or has left; [pil-yaslanma] of what its age has left of its rating
            double deltaAh = current * ctx.Dt / 3600.0, capacity = Math.Max(1e-9, EffectiveCapacityAh);
            if (deltaAh < 0.0 && (!Rechargeable || Failure == FailureMode.Open)) deltaAh = 0.0;
            deltaAh = Math.Max((StateOfCharge - 1.0) * capacity, Math.Min(StateOfCharge * capacity, deltaAh));
            if (current < 0.0) RefusedCharge += deltaAh * 3600.0 - current * ctx.Dt;
            else GivenCharge += deltaAh * 3600.0;
            double held = rp > 0.0 ? 0.5 * tp / rp * _polarization * _polarization : 0.0;
            ChemicalStep = Cells * CellVoltage(Chemistry, StateOfCharge) * deltaAh * 3600.0;
            LostStep = ChemicalStep - given - (held - _held);
            _held = held;

            // The heat of its resistance, its polarisation and what it cannot store; small packs heat fast, big packs slowly.
            Thermal.ThermalCapacitance = HeatCapacity > 0.0 ? HeatCapacity : Math.Max(1.5, HeatCapacityPerAh * CapacityAh * Cells);
            Thermal.ThermalResistance = Math.Max(4.0, 30.0 / Math.Sqrt(Math.Max(0.05, CapacityAh * Cells)));
            double fire = _fire > 0.0 ? _fire * (1.0 - Math.Exp(-ctx.Dt / RunawayHeat.Time)) : 0.0;
            _fire -= fire;
            _gaveOff += fire;
            Thermal.Advance(ctx.Dt > 0.0 ? Math.Max(0.0, (LostStep + fire) / ctx.Dt) : 0.0, ctx.Dt, ctx.AmbientTempC);
            if (ctx.EnableDamage && !IsFailed)
            {
                if (Thermal.TemperatureC >= RunawayTempC)
                {
                    Fail(FailureMode.Open, Burns ? EventCodes.BatteryRunaway : EventCodes.BatteryOverheated, Burns
                        ? $"termal kaçak: {Thermal.TemperatureC:F0} °C, hücre alev aldı ({Math.Abs(Current):F1} A)"
                        : $"aşırı ısındı ve sızdırdı ({Thermal.TemperatureC:F0} °C)", Burns
                        ? Invariant($"thermal runaway: {Thermal.TemperatureC:F0} °C, the cell caught fire ({Math.Abs(Current):F1} A)")
                        : Invariant($"overheated and leaked ({Thermal.TemperatureC:F0} °C)"), ctx);
                    _burnt = Math.Max(0.0, EnergyLeft - ChemicalStep);
                    _fire = _burnt * RunawayHeat.Share;
                    StateOfCharge = 0.0;
                }
            }

            bool wasAlive = StateOfCharge > 0.0, couldDeliver = DeliverableCharge > 0.0;
            StateOfCharge = AnalogMath.Clamp(StateOfCharge - deltaAh / capacity, 0.0, 1.0);
            // it ages by the time and the charge it lives through: an equivalent full cycle is twice its capacity through it
            double sign = Math.Sign(deltaAh);
            if (sign != 0 && sign != _lastSign)
            {
                _turnSoc = StateOfCharge;
                _lastSign = sign;
            }

            Ageing.Advance(ctx.Dt / 86400.0, Thermal.TemperatureC, StateOfCharge, Rechargeable ? Math.Abs(deltaAh) / (2 * CapacityAh) : 0,
                Math.Max(0.02, Math.Abs(StateOfCharge - _turnSoc)));
            if (wasAlive && StateOfCharge <= 0.0)
            {
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.BatteryEmpty, "pil bitti", "battery ran flat"));
                ctx.RequestDiscontinuity();
            }
            else if (couldDeliver && DeliverableCharge <= 0.0 && !_coldCut)
            {
                // [cold-cell] charge left that the cold holds back: it comes back as the cell warms
                _coldCut = true;
                ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.BatteryEmpty,
                    $"pil soğukta tükendi ({Thermal.TemperatureC:F0} °C): kalan %{StateOfCharge * 100:F0} yükü ısınınca verir",
                    Invariant($"the cell is spent for the cold ({Thermal.TemperatureC:F0} °C): it gives its remaining {StateOfCharge * 100:F0} % as it warms")));
                ctx.RequestDiscontinuity();
            }
            else if (DeliverableCharge > 0.0) _coldCut = false;
        }

        public override void Report(ISignalSink sink)
        {
            base.Report(sink);
            sink.Write(Id, "SOC", StateOfCharge);
            sink.Write(Id, "OCV", _ocv);
            sink.Write(Id, "RINT", SeriesResistance);
            sink.Write(Id, "T", Thermal.TemperatureC);
            sink.Write(Id, "AVAIL", _available);   // [cold-cell] the share of its charge it can deliver at its temperature
        }
    }
}
