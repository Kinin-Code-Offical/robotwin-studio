using System;
using System.Collections.Generic;
using System.Linq;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// Resistor with temperature coefficient, self-heating and burn-out when the
    /// dissipation stays above the power rating.
    /// </summary>
    public class Resistor : AnalogDevice
    {
        private const double OpenResistance = 1e12;
        private double _effective;

        public Resistor(string id, int a, int b, double resistance) : base(id)
        {
            A = a;
            B = b;
            Resistance = resistance;
            _effective = Math.Max(resistance, MinResistance);
        }

        public const double MinResistance = 1e-6;

        public int A { get; }
        public int B { get; }

        /// <summary>Nominal resistance at 25 C, in ohms.</summary>
        public double Resistance { get; set; }

        /// <summary>Fractional change per kelvin (100 ppm/K = 1e-4).</summary>
        public double TempCoefficient { get; set; }

        /// <summary>Rated continuous power in watts; 0 disables self-heating and burn-out.</summary>
        public double PowerRating { get; set; }

        /// <summary>Body temperature at which the part burns open.</summary>
        public double MaxTempC { get; set; } = 250.0;

        public ThermalState? Thermal { get; protected set; }

        /// <summary>Its body's heat capacity (J/K); NaN: a few seconds' time constant at its rating (a component's).</summary>
        public double HeatCapacity { get; set; } = double.NaN;

        public double Voltage { get; protected set; }
        public double Current { get; protected set; }
        public double Power { get; protected set; }
        /// <summary>The resistance the circuit sees now, in ohms.</summary>
        public virtual double EffectiveResistance => _effective;

        public override void Setup(AnalogCircuit circuit)
        {
            if (PowerRating > 0.0 && Thermal == null)
            {
                // A part at rated power sits roughly 85 K above ambient; time constant of a few seconds.
                double rth = 85.0 / PowerRating;
                Thermal = new ThermalState(rth, double.IsNaN(HeatCapacity) ? 4.0 / rth : HeatCapacity);
            }
        }

        public override void Reset()
        {
            Thermal?.Reset(25.0);
            Voltage = Current = Power = 0.0;
        }

        /// <summary>A replacement part: cold, undamaged.</summary>
        public override void Repair()
        {
            base.Repair();
            Thermal?.Reset(25.0);
        }

        public override void BeginStep(StepInfo step)
        {
            if (Failure == FailureMode.Open)
            {
                _effective = OpenResistance;
                return;
            }

            double r = NominalResistance();
            if (Thermal != null && TempCoefficient != 0.0)
            {
                r *= 1.0 + TempCoefficient * (Thermal.TemperatureC - 25.0);
            }

            _effective = Math.Max(r, MinResistance);
        }

        /// <summary>Resistance before temperature effects; overridden by sensor-type resistors.</summary>
        protected virtual double NominalResistance() => Resistance;

        public override void Stamp(StampContext ctx) => ctx.AddConductance(A, B, 1.0 / _effective);

        public override void Accept(AcceptContext ctx)
        {
            double v = ctx.V(A, B);
            double i = v / _effective;
            Heat(v, i, v * i, ctx);
        }

        /// <summary>[em-induksiyon] Its copper at a voltage and current: <paramref name="power"/> W heats it (a winding's I²R).</summary>
        protected void AcceptCopper(double voltage, double current, AcceptContext ctx) => Heat(voltage, current, current * current * _effective, ctx);

        private void Heat(double voltage, double current, double power, AcceptContext ctx)
        {
            Voltage = voltage;
            Current = current;
            Power = power;
            if (Thermal == null || ctx.IsDc) return;
            Thermal.Advance(Power, ctx.Dt, ctx.AmbientTempC);
            if (ctx.EnableDamage && !IsFailed && Thermal.TemperatureC >= MaxTempC) Burn(ctx);
        }

        /// <summary>It has reached the temperature it burns at.</summary>
        protected virtual void Burn(AcceptContext ctx) =>
            Fail(FailureMode.Open, EventCodes.ResistorBurnt, $"{Thermal!.TemperatureC:F0} °C'de yandı ({PowerRating:G3} W'lık parçada {Power:F2} W)",
                Invariant($"burnt out at {Thermal.TemperatureC:F0} °C ({Power:F2} W in a {PowerRating:G3} W part)"), ctx);

        protected internal override double HeatNow => Power;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "P", Power);
            sink.Write(Id, "R", _effective);
            if (Thermal != null) sink.Write(Id, "T", Thermal.TemperatureC);
        }

        /// <summary>[gurultu-analizi] Johnson–Nyquist: 4kT/R at its own temperature.</summary>
        public override void Noise(NoiseContext ctx) => ctx.Current(A, B, NoiseContext.Thermal(ctx.KelvinOf(this), Math.Max(MinResistance, _effective)), "thermal");
    }

    /// <summary>
    /// Capacitor with optional series resistance, leakage, voltage rating and
    /// polarity (electrolytics fail when reverse-biased or over-volted).
    /// </summary>
    public sealed class Capacitor : AnalogDevice
    {
        private int _plate;
        private double _geq;
        private double _ieq;
        private double _vPrev;
        private double _iPrev;

        public Capacitor(string id, int a, int b, double capacitance) : base(id)
        {
            A = a;
            B = b;
            Capacitance = capacitance;
        }

        /// <summary>Positive terminal for polarised parts.</summary>
        public int A { get; }
        public int B { get; }

        public double Capacitance { get; set; }

        /// <summary>[isi-etken] Its dielectric ("C0G", "X7R", "X5R", "Y5V", "Z5U", "electrolytic"; empty: none), which sets how its value and ESR follow its temperature.</summary>
        public string Dielectric { get; set; } = string.Empty;

        /// <summary>[isi-etken] Its body's temperature (°C) from the world's heat; NaN: the circuit's ambient.</summary>
        public double BodyTempC
        {
            get => _bodyFollows != null ? _bodyFollows() : _bodyTempC;
            set => _bodyTempC = value;
        }

        private double _bodyTempC = double.NaN;
        private Func<double>? _bodyFollows;

        /// <summary>[hf-ortak-nesne] Reads its body's temperature from its part's record instead of a copy; null: its own again.</summary>
        public void FollowBody(Func<double>? temperature) => _bodyFollows = temperature;

        private double _cEff, _esrEff;

        /// <summary>Its value now, at its temperature (F).</summary>
        public double EffectiveCapacitance => _cEff > 0 ? _cEff : Capacitance;

        /// <summary>Equivalent series resistance in ohms (0 = ideal).</summary>
        public double SeriesResistance { get; set; }

        /// <summary>Parallel leakage resistance in ohms (0 = none).</summary>
        public double LeakageResistance { get; set; }

        /// <summary>Voltage across the plates at t = 0.</summary>
        public double InitialVoltage { get; set; }

        /// <summary>Maximum working voltage; 0 disables the check.</summary>
        public double VoltageRating { get; set; }

        public bool Polarized { get; set; }

        public double Voltage { get; private set; }
        public double Current { get; private set; }

        /// <summary>[yanan-acilir] What a burst one has turned into heat since (J).</summary>
        private double _burnt;

        /// <summary>
        /// [yanan-acilir] What it takes to boil a burst one dry and melt its foils' tabs (J): about 1 kJ for each cm³, and a capacitor
        /// holds about 0.1 J in each cm³ at its rating (1000 µF at 16 V in 1.3 cm³, 100 nF at 50 V in 1 mm³).
        /// </summary>
        private double BurnsThrough
        {
            get
            {
                double rating = VoltageRating > 0.0 ? VoltageRating : 16.0;
                return 1e4 * Math.Max(1e-6, 0.5 * Capacitance * rating * rating);
            }
        }

        /// <summary>Energy stored in the dielectric, joules.</summary>
        public double Energy => 0.5 * EffectiveCapacitance * _vPrev * _vPrev;

        internal override double Stored => IsFailed ? 0.0 : Energy;

        public override void Setup(AnalogCircuit circuit)
        {
            _plate = SeriesResistance > 0.0 ? circuit.InternalNode(Id, "esr") : A;
        }

        public override void Reset()
        {
            _vPrev = InitialVoltage;
            _iPrev = 0.0;
            _burnt = 0.0;
            Voltage = InitialVoltage;
            Current = 0.0;
        }

        public override void Repair()
        {
            base.Repair();
            _burnt = 0.0;
        }

        public override void BeginStep(StepInfo step)
        {
            double tempC = double.IsNaN(BodyTempC) ? step.AmbientTempC : BodyTempC;
            _cEff = Capacitance * TemperatureEffects.CapacitanceFactor(Dielectric, tempC);
            _esrEff = SeriesResistance * TemperatureEffects.EsrFactor(Dielectric, tempC);
            if (step.IsDc || IsFailed)
            {
                _geq = 0.0;
                _ieq = 0.0;
                return;
            }

            if (step.Trapezoidal)
            {
                _geq = 2.0 * _cEff / step.Dt;
                _ieq = -_geq * _vPrev - _iPrev;
            }
            else
            {
                _geq = _cEff / step.Dt;
                _ieq = -_geq * _vPrev;
            }
        }

        public override void Stamp(StampContext ctx)
        {
            if (SeriesResistance > 0.0) ctx.AddConductance(A, _plate, 1.0 / (_esrEff > 0 ? _esrEff : SeriesResistance));

            if (Failure == FailureMode.Short)
            {
                ctx.AddConductance(_plate, B, 1.0 / 0.05);
                return;
            }

            if (LeakageResistance > 0.0) ctx.AddConductance(_plate, B, 1.0 / LeakageResistance);
            if (Failure == FailureMode.Open) return;

            if (_geq > 0.0)
            {
                ctx.AddConductance(_plate, B, _geq);
                ctx.AddCurrent(_plate, B, _ieq);
            }
        }

        public override void Accept(AcceptContext ctx)
        {
            double v = ctx.V(_plate, B);
            if (IsFailed)
            {
                Voltage = v;
                Current = Failure == FailureMode.Short ? v / 0.05 : 0.0;
                _vPrev = v;
                _iPrev = 0.0;
                if (Failure == FailureMode.Short && !ctx.IsDc && ctx.EnableDamage && (_burnt += HeatNow * ctx.Dt) >= BurnsThrough) OpenShort(ctx);
                return;
            }

            double i = ctx.IsDc ? 0.0 : _geq * v + _ieq;
            if (!ctx.IsDc && !ctx.Trapezoidal) ctx.Damped += 0.5 * _cEff * (v - _vPrev) * (v - _vPrev);
            _vPrev = v;
            _iPrev = i;
            Voltage = v;
            Current = i;

            if (!ctx.EnableDamage || ctx.IsDc) return;
            if (VoltageRating > 0.0 && Math.Abs(v) > VoltageRating * 1.3)
            {
                Fail(FailureMode.Short, EventCodes.CapacitorOvervoltage, $"dielektrik delindi, kondansatör patladı: {v:F1} V (anma {VoltageRating:G3} V)",
                    Invariant($"dielectric broke down, the capacitor burst: {v:F1} V (rated {VoltageRating:G3} V)"), ctx);
            }
            else if (Polarized && v < -1.5)
            {
                Fail(FailureMode.Short, EventCodes.CapacitorReversed, $"ters gerilim {v:F1} V: elektrolitik kondansatör patladı",
                    Invariant($"reverse voltage {v:F1} V: the electrolytic capacitor burst"), ctx);
            }
        }

        /// <summary>[devre-isi] An ideal one (an op-amp's pole, a transistor's gate) loses nothing, and none that cannot fail will.</summary>
        protected internal override bool ReportsHeat => SeriesResistance > 0.0 || LeakageResistance > 0.0 || VoltageRating > 0.0 || Polarized;

        /// <summary>[devre-isi] Its series resistance's and its leakage's loss; a burst one is a 50 mΩ short.</summary>
        protected internal override double HeatNow
        {
            get
            {
                double leak = Failure != FailureMode.Short && LeakageResistance > 0.0 ? Voltage / LeakageResistance : 0.0, through = Current + leak;
                double heat = through * through * (SeriesResistance > 0.0 ? _esrEff > 0.0 ? _esrEff : SeriesResistance : 0.0) + Voltage * leak;
                return Failure == FailureMode.Short ? heat + Voltage * Current : heat;
            }
        }

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "E", Energy);
        }
    }

    /// <summary>Inductor with series (winding) resistance and, when its saturation current is given, a core that saturates.</summary>
    public sealed class Inductor : AnalogDevice, IWinding
    {
        private double _iPrev;
        private WindingCharge _through;
        private double _vPrev;
        private double _req;
        private double _veq;
        private double _factor;   // [dr-bobin-induksiyon] 2/dt (trapezoidal), 1/dt (backward Euler), 0 (DC)
        private readonly List<(IWinding Other, double M)> _couplings = new List<(IWinding, double)>();

        public Inductor(string id, int a, int b, double inductance) : base(id)
        {
            A = a;
            B = b;
            Inductance = inductance;
        }

        public int A { get; }
        public int B { get; }
        public double Inductance { get; set; }

        /// <summary>Winding resistance; a small non-zero value keeps inductor loops solvable.</summary>
        public double SeriesResistance { get; set; } = 1e-3;

        public double InitialCurrent { get; set; }

        /// <summary>[bobin-akimi] The current its winding carries all day (A rms, its data sheet's); 0: it neither warms nor burns.</summary>
        public double RatedCurrent { get; set; }

        /// <summary>
        /// [bobin-doyma] The current at which a tenth of its inductance is gone (A), as its makers give it: beyond it the inductance falls
        /// away (<see cref="CoreSaturation"/>). 0: not told, and it does not saturate. Fault finding holds the peaks against it.
        /// </summary>
        public double SaturationCurrent { get; set; }

        /// <summary>How much a watt in its winding warms it (K/W); 0: 40 K at its rated current, as its makers rate it.</summary>
        public double ThermalResistance { get; set; }

        /// <summary>The temperature at which its wire's enamel burns and the winding gives way.</summary>
        public double MaxTempC { get; set; } = 250;

        public ThermalState? Thermal { get; private set; }

        /// <summary>Current flowing from A to B.</summary>
        public double Current { get; private set; }
        public double Voltage { get; private set; }
        public double Energy => Saturates ? Inductance * Knee * Knee * CoreSaturation.Energy(_iPrev / Knee) : 0.5 * Inductance * _iPrev * _iPrev;

        private bool Saturates => SaturationCurrent > 0;

        private double Knee => SaturationCurrent * CoreSaturation.KneeOverRated;

        /// <summary>[bobin-doyma] Its inductance at the current it carries now, dλ/di (H).</summary>
        public double InductanceNow => Slope(Current);

        private double Slope(double i) => Saturates ? Inductance * CoreSaturation.Share(i / Knee) : Inductance;

        private double Flux(double i) => Inductance * Knee * CoreSaturation.Flux(i / Knee);

        public override bool IsNonlinear => Saturates;

        private double _at, _fluxLine, _slopeLine;   // [bobin-doyma] the current its flux was last drawn as a line at, and that line

        /// <summary>[sargi-bakir] How much its copper's resistance rises per kelvin (from 25 °C); it follows its temperature when it has one.</summary>
        public double TempCoefficient { get; set; } = 3.93e-3;

        /// <summary>Its winding's resistance as this step is solved: at its temperature, or burnt through.</summary>
        public double Copper { get; private set; } = double.NaN;

        public override void Setup(AnalogCircuit circuit)
        {
            if (!(RatedCurrent > 0) || !(SeriesResistance > 0) || Thermal != null) return;
            double rth = ThermalResistance > 0 ? ThermalResistance : 40 / (RatedCurrent * RatedCurrent * SeriesResistance * (1 + 40 * TempCoefficient));
            Thermal = new ThermalState(rth, 180 / rth);   // about three minutes; a part's holds what its body does (PartHeat)
        }

        public override void Repair()
        {
            base.Repair();
            Thermal?.Reset(25);
        }

        internal override double Stored => Energy + Winding.Shared(_couplings, _iPrev);

        /// <summary>
        /// [dr-bobin-induksiyon] The voltage the world induces in it from outside (V), driving current from A to B: a magnet
        /// passing, a cable's current changing near it.
        /// </summary>
        public double Emf { get; set; }

        /// <summary>[dr-bobin-induksiyon] The mutual inductances (H) to the windings near it (the world sets them from where they are).</summary>
        public IReadOnlyList<(IWinding Other, double M)> Couplings => _couplings;

        public double PreviousCurrent => _iPrev;

        public double TakeMeanCurrent() => _through.TakeMean(_iPrev);

        public void SetMutual(IWinding other, double m)
        {
            if (Winding.Set(_couplings, other, m)) PendingDiscontinuity = true;
        }

        public override int BranchCount => 1;
        public override bool IntegratesInBranches => true;   // [durum-hata] its current

        public override void Reset()
        {
            _iPrev = InitialCurrent;
            _through = default;
            _vPrev = 0.0;
            Current = InitialCurrent;
            Voltage = 0.0;
            Thermal?.Reset(25);
        }

        public override void BeginStep(StepInfo step)
        {
            _through.Begin(step);
            // [yanan-bobin] held for the step: what burns at its end warmed it with the resistance it had, not with an open circuit's
            Copper = IsFailed ? 1e12 : Thermal == null ? SeriesResistance : SeriesResistance * Math.Max(0.5, 1 + TempCoefficient * (Thermal.TemperatureC - 25));
            if (step.IsDc)
            {
                _factor = 0.0;
                _req = 0.0;
                _veq = 0.0;
                return;
            }

            if (step.Trapezoidal)
            {
                _factor = 2.0 / step.Dt;
                _req = _factor * Inductance;
                _veq = -_req * _iPrev - _vPrev;
            }
            else
            {
                _factor = 1.0 / step.Dt;
                _req = _factor * Inductance;
                _veq = -_req * _iPrev;
            }

            if (Saturates) _veq += _req * _iPrev - _factor * Flux(_iPrev);   // [bobin-doyma] the flux it had, not L·i
            foreach (var (other, m) in _couplings) _veq -= _factor * m * other.PreviousCurrent;   // [dr-bobin-induksiyon]
        }

        public override void Stamp(StampContext ctx)
        {
            int k = BranchBase;
            ctx.AddBranchCurrent(A, B, k);

            // V(A) - V(B) - (Rs + Req) * i - Σ Mreq * i_other = Veq - e
            ctx.AddRowNode(k, A, 1.0);
            ctx.AddRowNode(k, B, -1.0);
            double line = 0;
            if (Saturates && !ctx.IsDc)
            {
                // [bobin-doyma] a line through the flux at the last guess
                double i = _at = ctx.Unknown(k);
                (_fluxLine, _slopeLine) = (Flux(i), Slope(i));
                line = _factor * (_fluxLine - _slopeLine * i);
                ctx.AddMatrix(k, k, -(Copper + _factor * _slopeLine));
            }
            else ctx.AddMatrix(k, k, -(Copper + _req));
            foreach (var (other, m) in _couplings)
                if (other.BranchBase >= 0) ctx.AddMatrix(k, other.BranchBase, -_factor * m);
            ctx.AddRhs(k, _veq + line - (ctx.IsDc ? 0 : Emf));
        }

        internal override bool TellsIfHeld => Saturates;

        internal override bool Held(StampContext ctx, double relative, double volts, double amperes)
        {
            if (ctx.IsDc) return true;
            double i = ctx.Unknown(BranchBase), off = i - _at;
            if (off == 0) return true;
            double flux = Flux(i);
            return _factor * Math.Abs(flux - (_fluxLine + _slopeLine * off)) <= relative * _factor * Math.Abs(flux - _fluxLine) + volts;
        }

        public override void Accept(AcceptContext ctx)
        {
            double i = ctx.Unknown(BranchBase);
            double terminal = ctx.V(A, B);
            double vInductance = terminal - Copper * i + Emf;   // the inductive part, its own and the mutual
            _through.Accept(_iPrev, i);
            if (!ctx.IsDc && !ctx.Trapezoidal) ctx.Damped += 0.5 * (i - _iPrev) * vInductance * ctx.Dt;
            _iPrev = i;
            _vPrev = ctx.IsDc ? 0.0 : vInductance;
            Current = i;
            Voltage = terminal;
            if (Thermal == null || ctx.IsDc) return;
            Thermal.Advance(HeatNow, ctx.Dt, ctx.AmbientTempC);
            if (ctx.EnableDamage && !IsFailed && Thermal.TemperatureC >= MaxTempC)
                Fail(FailureMode.Open, EventCodes.InductorBurnt, $"sargısı {Thermal.TemperatureC:F0} °C'de yandı ({Math.Abs(i):F2} A, anma {RatedCurrent:G3} A)",
                    Invariant($"its winding burnt out at {Thermal.TemperatureC:F0} °C ({Math.Abs(i):F2} A, rated {RatedCurrent:G3} A)"), ctx);
        }

        protected internal override bool ReportsHeat => SeriesResistance > 0.0;

        protected internal override double HeatNow => Current * Current * Copper;   // [devre-isi]

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "E", Energy);
            if (Thermal != null) sink.Write(Id, "T", Thermal.TemperatureC);
        }
    }

    /// <summary>Two-terminal contact: push button, toggle switch, relay contact.</summary>
    public sealed class Switch : AnalogDevice
    {
        private bool _closed;
        private ArcColumn? _arc;
        private double _travelled;        // how far the contacts have parted (m)
        private double _lastCurrent;
        private bool _parting;            // opened carrying a current: its gap is watched for breakdown as it opens
        private double _vPrev, _gc;       // the gap's capacitance's last voltage and conductance this step
        private bool _told;               // [kenar-adim] the spark that burns now was told: its going out is too
        private bool _ran;                // [acik-kontak] a step of the run has been taken: contacts open before the first have always been open

        // [kontak-sicramasi] how long the contacts are together and apart in turns after they are worked (s), which of these runs
        // and what is left of it; empty: they are at rest
        private double[] _turns = Array.Empty<double>();
        private int _turn;
        private double _left;
        private ulong _worked;            // how many times they have been worked in this run

        public Switch(string id, int a, int b, bool closed = false) : base(id)
        {
            A = a;
            B = b;
            _closed = closed;
            _travelled = closed ? 0 : double.PositiveInfinity;   // [acik-kontak] built open: its whole travel apart (Travel, set after this)
        }

        public int A { get; }
        public int B { get; }
        public double OnResistance { get; set; } = 0.05;
        public double OffResistance { get; set; } = 1e10;

        /// <summary>
        /// [em-induksiyon] Its contacts' metal (silver unless set; null: an ideal contact that never arcs, a logic switch's).
        /// Parting with at least its least arc current they draw an arc at once (the molten bridge); otherwise the gap breaks
        /// down when an inductive spike passes the air's voltage at the gap they have opened (<see cref="ArcColumn.Breakdown"/>).
        /// </summary>
        public WireMaterial? ContactMaterial { get; set; } = WireMaterial.Silver;

        /// <summary>How fast the contacts part (m/s) and how far (m): a small relay's 0.5 m/s over 0.4 mm.</summary>
        public double OpeningSpeed { get; set; } = 0.5;

        public double Travel { get; set; } = 0.4e-3;

        /// <summary>The air's pressure at the gap (Pa).</summary>
        public double Pressure { get; set; } = 101325;

        /// <summary>[kontak-siniri] The current its contacts are sold to carry (A, 0: not told). Nothing gives way at it; fault finding holds the load against it.</summary>
        public double RatedCurrent { get; set; }

        /// <summary>A contact's face (m²) and the metal its rivet holds (m³): the arcs' melting wears it away.</summary>
        public double ContactArea { get; set; } = 3e-6;

        public double ContactVolume { get; set; } = 2e-9;

        /// <summary>
        /// The capacitance across the open gap and its leads (F): what a coil's current, cut, charges into a spike instead of
        /// vanishing (taken while the contacts part carrying a current).
        /// </summary>
        public double GapCapacitance { get; set; } = 10e-12;

        /// <summary>
        /// [kontak-sicramasi] How long its contacts bounce as they come together (s, the mean of many times; 0: they meet once
        /// and stay). The moving one strikes the other, springs back and strikes again, each flight as much shorter as the blow
        /// gave back; no two times are alike, and a run gives the same ones again (docs/gelistirici/tasarim/kontak-sicramasi.md).
        /// </summary>
        public double BounceTime { get; set; }

        /// <summary>Whether its contacts touch now: while they bounce, not what they are worked to (<see cref="Closed"/>).</summary>
        public bool Touching => (_turn < _turns.Length && _turn % 2 == 1) != _closed;

        /// <summary>The flights and the touches between them, from the first touch on (closing) or from the first parting (opening), of its <paramref name="worked"/>th time.</summary>
        internal static double[] Bounces(string id, ulong worked, double mean, bool closing)
        {
            if (!(mean > 0)) return Array.Empty<double>();
            ulong of = Sandbox.Radio.RadioRandom.Hash(id), draw = 0;
            double Draw() => Sandbox.Radio.RadioRandom.Uniform(of, worked, draw++);
            if (!closing && Draw() < 0.5) return Array.Empty<double>();   // wiped off clean
            double struck = Draw(), all = mean * (closing ? 1 : 0.5) * (0.4 + 1.8 * struck * struck);   // how hard it is worked: 1 on average
            var turns = new List<double>();
            for (double flight = 1; flight > 0.04; flight *= 0.5 + 0.35 * Draw())
            {
                turns.Add(flight * (0.2 + 0.8 * Draw()));
                turns.Add(flight);
            }

            if (!closing) turns.Reverse();   // letting go is meeting run backwards: the touches grow rarer and shorter
            double sum = 0;
            foreach (double t in turns) sum += t;
            return turns.Select(t => t * all / sum).ToArray();
        }

        // [ark-gerilimi] what the step under way is solved with: a relay works its contacts at the end of its own step, before
        // they have accepted theirs, and that step was still the old way
        private bool _solvedClosed, _workedSince;
        private int _solvedArc;           // the arc it is solved with: its current's direction, or 0
        private int _stillFor;            // steps the voltage across the parting contacts has stood still

        public override void BeginStep(StepInfo step)
        {
            _gc = !Touching && _parting && !step.IsDc && ContactMaterial != null ? GapCapacitance / step.Dt : 0;
            _solvedClosed = Touching;
            _solvedArc = _solvedClosed ? 0 : _arc?.Sign ?? 0;
            _workedSince = false;
        }

        public bool Closed
        {
            get => _closed;
            set
            {
                if (_closed == value) return;
                bool touched = Touching;
                _closed = value;
                _workedSince = true;
                PendingDiscontinuity = true;
                _turns = _ran ? Bounces(Id, _worked++, BounceTime, value) : Array.Empty<double>();
                _turn = 0;
                _left = _turns.Length > 0 ? _turns[0] : 0;
                if (touched == Touching) return;   // (worked again while they bounced)
                if (value) Meet();
                else Part();
            }
        }

        /// <summary>A new run: the contacts are new and at rest, as they were last worked to.</summary>
        public override void Reset()
        {
            Renew();
            _ran = _told = _parting = _workedSince = false;
            _travelled = _closed ? 0 : double.PositiveInfinity;
            _turns = Array.Empty<double>();
            _turn = 0;
            _left = _lastCurrent = _vPrev = _gc = 0;
            _worked = 0;
            Voltage = Current = 0;
        }

        /// <summary>A replacement part: its contacts are new.</summary>
        public override void Repair()
        {
            base.Repair();
            Renew();
        }

        /// <summary>[ariza-api] The largest current its contacts have parted with (A).</summary>
        public double LargestParted { get; private set; }

        private void Renew()
        {
            _arc = null;
            _hot = _gone = LargestParted = 0;
        }

        private void Meet()
        {
            _arc?.Quench();
            _travelled = 0;
        }

        private void Part()
        {
            _travelled = _ran ? 0 : double.PositiveInfinity;   // [acik-kontak] set open before the run began: as if built so
            _parting = Math.Abs(_lastCurrent) >= 1e-3;
            LargestParted = Math.Max(LargestParted, Math.Abs(_lastCurrent));
            _stillFor = 0;
            // parting with enough current: the last bridge of molten metal becomes an arc
            if (ContactMaterial == null || IsFailed) return;
            _arc ??= new ArcColumn(ContactMaterial);
            _arc.Gap = 0;
            if (Math.Abs(_lastCurrent) < ContactMaterial.ArcMinCurrent) return;
            _arc.Strike(_lastCurrent);
            _told = true;
        }

        public double Voltage { get; private set; }
        public double Current { get; private set; }

        /// <summary>[em-induksiyon] Whether an arc burns across its contacts, and what its arcs have done: energy (J) and the share of its contacts worn.</summary>
        public bool Arcing => _arc?.Burning ?? false;

        public double ArcEnergy => _arc?.Energy ?? 0;

        public double Wear => _arc == null ? 0 : Math.Min(1, (Thrown * _arc.Melted + _gone) / Math.Max(1e-15, 2 * ContactVolume));

        /// <summary>
        /// [ark-gerilimi] Of the metal an arc's falls melt, the share thrown off for good; the rest sets again where it was. All
        /// of it was counted as lost: a relay's contacts were gone after some thirty openings of 230 V AC and 10 A, and such
        /// relays are sold to open it a hundred thousand times.
        /// </summary>
        public const double Thrown = 2.7e-4;

        /// <summary>What leads the contacts' heat away, their spring and their terminal (W/K): an arc that lasts heats them through and melts them away.</summary>
        public double ContactConductance { get; set; } = 0.02;

        private double _hot, _gone;   // how much warmer than the air they are (K), and what has melted away (m³)

        private void WarmContacts(double watts, AcceptContext ctx)
        {
            var metal = ContactMaterial!;
            double capacity = 2 * ContactVolume * metal.Density * metal.SpecificHeat, melting = metal.MeltingPointC - ctx.AmbientTempC;
            double steady = watts / ContactConductance;
            _hot = steady + (_hot - steady) * Math.Exp(-ctx.Dt * ContactConductance / capacity);
            if (_hot > melting)
            {
                _gone += (_hot - melting) * capacity / (metal.Density * metal.LatentHeat);
                _hot = melting;
            }
            else if (watts <= 0 && _hot < 0.01) _hot = 0;
        }

        /// <summary>The voltage across its contacts that breaks the gap down now (V).</summary>
        public double BreakdownVoltage => ArcColumn.Breakdown(Math.Max(1e-9, Math.Min(Travel, _travelled)), Pressure);

        private double Made => OnResistance / Math.Max(0.05, 1 - Wear);   // worn contacts touch on less metal

        public override void Stamp(StampContext ctx)
        {
            if (_gc > 0)
            {
                // the gap's capacitance, backward Euler: i = C·(v − v_prev)/Δt
                ctx.AddConductance(A, B, _gc);
                ctx.AddCurrent(A, B, -_gc * _vPrev);
            }

            bool touching = ctx.IsDc ? _closed : Touching;
            if (!touching && _arc is { Burning: true } && !ctx.IsDc)
            {
                _arc.Stamp(ctx, A, B, OnResistance + 0.02);
                return;
            }

            ctx.AddConductance(A, B, 1.0 / (touching && !IsFailed ? Made : OffResistance));
        }

        public override void Accept(AcceptContext ctx)
        {
            Voltage = ctx.V(A, B);
            if (!ctx.IsDc) _ran = true;
            if (_hot > 0 && !Arcing && !ctx.IsDc) WarmContacts(0, ctx);
            if (_workedSince && !ctx.IsDc)
            {
                Current = _solvedArc != 0 && _arc is { } arc ? arc.CurrentAt(Voltage, OnResistance + 0.02, _solvedArc) : Voltage / (_solvedClosed && !IsFailed ? Made : OffResistance);
                _lastCurrent = Current;
                _vPrev = Voltage;
                return;
            }

            bool touching = ctx.IsDc ? _closed : Touching;
            if (!touching && _arc is { Burning: true } && !ctx.IsDc)
            {
                Current = _arc.CurrentAt(Voltage, OnResistance + 0.02);
                WarmContacts(Math.Abs(Voltage * Current), ctx);
                _arc.Gap = Math.Min(Travel, _travelled);
                if (!_arc.Step(Current, ctx.Dt, ctx.AmbientTempC, ContactArea, false))
                {
                    Current = 0;
                    ctx.RequestDiscontinuity();
                    if (_told) ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.ArcOut,
                        Invariant($"kontaklar arasındaki ark söndü ({_travelled * 1000:F2} mm)"), Invariant($"the arc across the contacts went out ({_travelled * 1000:F2} mm)")));
                }

                if (Wear >= 1 && !IsFailed)
                {
                    _arc.Quench();   // nothing left to burn between
                    Current = 0;
                    ctx.RequestDiscontinuity();
                    Fail(FailureMode.Open, EventCodes.ContactsWorn, "kontaklar arklarla aşınıp bitti", "the contacts were worn away by their arcs", ctx);
                }
            }
            else Current = Voltage / (touching && !IsFailed ? Made : OffResistance);

            if (!touching && !ctx.IsDc)
            {
                _travelled = Math.Min(Travel, _travelled + OpeningSpeed * ctx.Dt);
                // an inductive spike past the gap's breakdown: a spark crosses and burns while the circuit keeps it
                // [ark-gerilimi] (one that stands still far under it has passed or never comes: a resistor's. It was followed in
                // steps of two microseconds until the contacts stood their whole way apart, seven hundred for each opening)
                bool still = !(_arc?.Burning ?? false) && Math.Abs(Voltage) < 0.5 * BreakdownVoltage && Math.Abs(Voltage - _vPrev) < 0.01 * BreakdownVoltage;
                _stillFor = still ? _stillFor + 1 : 0;
                if (_stillFor >= 4) _parting = false;
                // [kenar-adim] (no arc stands on less than its own falls: a gap a few atoms wide has nothing to burn at 5 V)
                if (ContactMaterial != null && !IsFailed && !(_arc?.Burning ?? false) && Math.Abs(Voltage) >= Math.Max(BreakdownVoltage, ContactMaterial.ArcVoltage))
                {
                    _arc ??= new ArcColumn(ContactMaterial);
                    _arc.Gap = _travelled;
                    _arc.Strike(Voltage);
                    ctx.RequestDiscontinuity();
                    // told from a micrometre on: nearer than that the rough faces have not parted everywhere, and a supply of
                    // some tens of volts crosses for a moment at every opening
                    _told = _travelled >= 1e-6;
                    if (_told) ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.StateChange, EventCodes.GapBreakdown,
                        Invariant($"{_travelled * 1e6:F0} µm'lik aralık {Math.Abs(Voltage):F0} V'ta delindi, kıvılcım"), Invariant($"the {_travelled * 1e6:F0} µm gap broke down at {Math.Abs(Voltage):F0} V: a spark")));
                }
            }

            _lastCurrent = Current;
            _vPrev = Voltage;
            if (_turn >= _turns.Length || ctx.IsDc) return;
            _left -= ctx.Dt;
            if (_left > 1e-10) return;
            if (++_turn < _turns.Length) _left += _turns[_turn];
            if (Touching) Meet();
            else Part();
            ctx.RequestDiscontinuity();
        }

        /// <summary>While its contacts part carrying a current it is stepped finely (a spike builds in microseconds); an arc burning, every 0.1 ms.</summary>
        public override double NextBreakpoint(double time)
        {
            double next = _turn < _turns.Length ? time + Math.Max(1e-10, _left) : double.PositiveInfinity;   // [kontak-sicramasi]
            return Touching || ContactMaterial == null ? next
                : _arc is { Burning: true } ? Math.Min(next, time + 1e-4)   // a burning arc changes as its gap does: slowly
                : _parting && _travelled < Travel ? Math.Min(next, time + 2e-6) : next;
        }

        protected internal override double HeatNow => Voltage * Current;   // [devre-isi] its contacts' resistance, or its arc

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", Voltage);
            sink.Write(Id, "I", Current);
            sink.Write(Id, "CLOSED", Touching ? 1.0 : 0.0);
            sink.Write(Id, "ARC", Arcing ? 1.0 : 0.0);
        }
    }

    public enum PotTaper
    {
        Linear,
        Logarithmic
    }

    /// <summary>Three-terminal potentiometer: A - wiper - B.</summary>
    /// <remarks>
    /// [pot-gucu] Its track turns power into heat where the current runs, not all along it: the heat spreads along the track's
    /// board over <see cref="Spread"/> of its length and leaves to the air. The hottest place is an end or the wiper; there it
    /// burns, and the half that carried more (or the wiper's contact) is open from then on.
    /// </remarks>
    public sealed class Potentiometer : AnalogDevice
    {
        private double _position = 0.5;
        private double _rise;             // [pot-gucu] how much warmer than the room its hottest place is (K)
        private double _around = 25;
        private Piece _gone;              // what burnt away

        private enum Piece { Nothing, HalfA, HalfB, Wiper }

        /// <summary>A place's heat settles in a few seconds (s), as a resistor's of its size does.</summary>
        private const double Settles = 4;

        /// <summary>The wiper touches the track over this part of its length.</summary>
        private const double Touches = 0.02;

        public Potentiometer(string id, int a, int wiper, int b, double resistance) : base(id)
        {
            A = a;
            Wiper = wiper;
            B = b;
            Resistance = resistance;
        }

        public int A { get; }
        public int Wiper { get; }
        public int B { get; }
        public double Resistance { get; set; }
        public double WiperResistance { get; set; } = 1.0;
        public PotTaper Taper { get; set; } = PotTaper.Linear;

        /// <summary>Shaft position: 0 puts the wiper at A, 1 at B.</summary>
        public double Position
        {
            get => _position;
            set => _position = AnalogMath.Clamp(value, 0.0, 1.0);
        }

        public double WiperVoltage { get; private set; }

        /// <summary>[pot-gucu] The power its whole track may turn into heat (W, its data sheet's); 0: it neither warms nor burns.</summary>
        public double PowerRating { get; set; }

        /// <summary>How much warmer than the room its track is at that power (K): from where its sheet begins to derate it to where nothing is left.</summary>
        public double RiseAtRating { get; set; } = 30;

        /// <summary>How far the heat spreads along the track, of its length: 0.2 for carbon on a phenolic board, 4 for cermet on a ceramic one.</summary>
        public double Spread { get; set; } = 0.2;

        /// <summary>The track's temperature at which it burns through.</summary>
        public double MaxTempC { get; set; } = 250;

        /// <summary>The temperature of its track's hottest place (°C).</summary>
        public double TrackTempC => _around + _rise;

        /// <summary>The power (W) that would warm the whole track as much as its hottest place gets: what its rating is held against.</summary>
        public double TrackPower { get; private set; }

        /// <summary>[spice-aygit] The resistances from A to the wiper and from the wiper to B, with the wiper's own.</summary>
        internal (double A, double B) Halves
        {
            get
            {
                double f = Fraction();
                double a = Math.Max(Resistance * f, 0.0) + WiperResistance, b = Math.Max(Resistance * (1.0 - f), 0.0) + WiperResistance;
                return (_gone is Piece.HalfA or Piece.Wiper ? Burnt : a, _gone is Piece.HalfB or Piece.Wiper ? Burnt : b);
            }
        }

        private const double Burnt = 1e12;

        public override void Reset()
        {
            _rise = 0;
            TrackPower = 0;
        }

        /// <summary>A new one, turned to where the old one stood.</summary>
        public override void Repair()
        {
            base.Repair();
            _gone = Piece.Nothing;
            _rise = 0;
        }

        /// <summary>
        /// The track as a strip that loses its heat to the air all along and lets nothing out at its ends: ga and gb are what
        /// its two halves turn into heat, per length and times the whole length (W), p what the wiper's contact does. The
        /// steady temperature at the two ends and at the wiper, over the rise a watt spread evenly makes, is this closed form.
        /// </summary>
        private void Warm(double ia, double ib, AcceptContext ctx)
        {
            double x = _position, f = Fraction(), track = Math.Max(0, Resistance);
            double ga = x > 0 ? ia * ia * track * f / x : 0, gb = x < 1 ? ib * ib * track * (1 - f) / (1 - x) : 0;
            double p = (ia * ia + ib * ib) * WiperResistance;
            double a = x / Spread, b = (1 - x) / Spread, sa = Math.Sinh(a), sb = Math.Sinh(b), ca = Math.Cosh(a), cb = Math.Cosh(b);
            double s = sa * cb + ca * sb, point = p / Spread / s;
            double atA = ga + (gb - ga) * sb / s + point * cb, atB = gb + (ga - gb) * sa / s + point * ca;
            double atWiper = ga + (gb - ga) * sb * ca / s + point * ca * cb;
            TrackPower = Math.Max(atWiper, Math.Max(atA, atB));
            _around = ctx.AmbientTempC;
            if (ctx.IsDc || IsFailed) return;

            // where the heat is made it warms at once, and settles the sooner the more of it runs off along the track
            double kelvinPerWatt = RiseAtRating / PowerRating, here = Math.Max(Math.Max(ga, gb) + p / Touches, 1e-300);
            double settled = TrackPower * kelvinPerWatt, soon = Settles * Math.Min(1, TrackPower / here);
            _rise = settled + (_rise - settled) * Math.Exp(-ctx.Dt / Math.Max(soon, 1e-9));
            if (!ctx.EnableDamage || TrackTempC < MaxTempC) return;
            _gone = point * ca * cb > Math.Max(ga, gb) ? Piece.Wiper : ga >= gb ? Piece.HalfA : Piece.HalfB;
            Fail(FailureMode.Open, EventCodes.ResistorBurnt,
                _gone == Piece.Wiper ? $"orta ucun değdiği yer {TrackTempC:F0} °C'de yandı ({Math.Max(Math.Abs(ia), Math.Abs(ib)) * 1000:F0} mA)"
                                     : $"direnç yolu {TrackTempC:F0} °C'de yandı ({Math.Max(Math.Abs(ia), Math.Abs(ib)) * 1000:F0} mA, {PowerRating:G3} W'lık parça)",
                _gone == Piece.Wiper ? Invariant($"where its wiper touches burnt at {TrackTempC:F0} °C ({Math.Max(Math.Abs(ia), Math.Abs(ib)) * 1000:F0} mA)")
                                     : Invariant($"its track burnt through at {TrackTempC:F0} °C ({Math.Max(Math.Abs(ia), Math.Abs(ib)) * 1000:F0} mA in a {PowerRating:G3} W part)"), ctx);
        }

        private double Fraction()
        {
            if (Taper == PotTaper.Linear) return _position;
            // Audio taper: about 10 % of the resistance at mid rotation.
            return (Math.Pow(81.0, _position) - 1.0) / 80.0;
        }

        public override void Stamp(StampContext ctx)
        {
            var (ra, rb) = Halves;
            ctx.AddConductance(A, Wiper, 1.0 / ra);
            ctx.AddConductance(Wiper, B, 1.0 / rb);
        }

        private double _lost;   // [devre-isi] in the track's two halves and the wiper (W)

        public override void Accept(AcceptContext ctx)
        {
            WiperVoltage = ctx.V(Wiper);
            var (ra, rb) = Halves;
            double a = ctx.V(A, Wiper), b = ctx.V(Wiper, B);
            _lost = a * a / ra + b * b / rb;
            if (PowerRating > 0) Warm(a / ra, b / rb, ctx);
        }

        protected internal override double HeatNow => _lost;

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "V", WiperVoltage);
            sink.Write(Id, "POS", _position);
            sink.Write(Id, "P", _lost);
            if (PowerRating > 0) sink.Write(Id, "T", TrackTempC);
        }
    }

    /// <summary>Fuse with an I-squared-t heating model; blows open and stays open.</summary>
    public sealed class Fuse : AnalogDevice
    {
        private double _heat;

        /// <summary>[quiet] When the last step was taken, for the moment the element melts.</summary>
        private double _acceptedAt = double.NaN;

        public Fuse(string id, int a, int b, double ratedCurrent) : base(id)
        {
            A = a;
            B = b;
            RatedCurrent = ratedCurrent;
        }

        public int A { get; }
        public int B { get; }
        public double RatedCurrent { get; set; }
        public double ColdResistance { get; set; } = 0.05;

        /// <summary>Thermal time constant: about 0.1 s for fast-acting, 10 s for slow-blow.</summary>
        public double TimeConstant { get; set; } = 0.1;

        public double Current { get; private set; }

        public override void Reset()
        {
            _heat = 0.0;
            _acceptedAt = double.NaN;
            Current = 0.0;
        }

        /// <summary>A new fuse cartridge.</summary>
        public override void Repair()
        {
            base.Repair();
            _heat = 0.0;
        }

        public override void Stamp(StampContext ctx) =>
            ctx.AddConductance(A, B, IsFailed ? 1e-12 : 1.0 / ColdResistance);

        public override void Accept(AcceptContext ctx)
        {
            Current = IsFailed ? 0.0 : ctx.V(A, B) / ColdResistance;
            if (ctx.IsDc || IsFailed) return;

            // heat' = I^2 - heat / tau; the element melts at the heat of 1.35 x rated current.
            double target = Current * Current * TimeConstant;
            _heat = target + (_heat - target) * Math.Exp(-ctx.Dt / TimeConstant);
            _acceptedAt = ctx.Time;
            double limit = 1.35 * RatedCurrent;
            if (ctx.EnableDamage && _heat >= limit * limit * TimeConstant * (1.0 - 1e-9))
            {
                Fail(FailureMode.Open, EventCodes.FuseBlown, $"{Math.Abs(Current):F2} A ile attı (anma {RatedCurrent:G3} A)",
                    Invariant($"blew at {Math.Abs(Current):F2} A (rated {RatedCurrent:G3} A)"), ctx);
            }
        }

        /// <summary>
        /// [quiet] At the present current, the moment the element melts: a step ends there, so the fuse blows when it would
        /// (its time-current curve) and not at the end of a long step taken while the circuit was at rest.
        /// </summary>
        public override double NextBreakpoint(double time)
        {
            if (IsFailed || double.IsNaN(_acceptedAt)) return double.PositiveInfinity;
            double limit = 1.35 * RatedCurrent, melt = limit * limit * TimeConstant, target = Current * Current * TimeConstant;
            if (target <= melt || _heat >= melt) return double.PositiveInfinity;
            double t = _acceptedAt + TimeConstant * Math.Log((target - _heat) / (target - melt));
            return t > time ? t : double.PositiveInfinity;
        }

        protected internal override double HeatNow => Current * Current * ColdResistance;   // [devre-isi]

        public override void Report(ISignalSink sink)
        {
            sink.Write(Id, "I", Current);
            sink.Write(Id, "BLOWN", IsFailed ? 1.0 : 0.0);
        }
    }

    /// <summary>NTC thermistor following the Beta equation; sensed temperature is set by the host.</summary>
    public sealed class Thermistor : Resistor
    {
        /// <summary>[parca-kutle] A 3 mm epoxy bead's datasheet (MF52): 2 mW/K to still air, 7 s behind it, rated 50 mW.</summary>
        private const double Dissipation = 2e-3, TimeConstant = 7;

        public Thermistor(string id, int a, int b, double resistanceAt25, double beta = 3950.0)
            : base(id, a, b, resistanceAt25)
        {
            Beta = beta;
            PowerRating = 0.05;
            Thermal = new ThermalState(1 / Dissipation, Dissipation * TimeConstant);
        }

        public double Beta { get; set; }

        /// <summary>Temperature of the sensed medium in Celsius.</summary>
        public double SensedTempC { get; set; } = 25.0;

        protected override double NominalResistance()
        {
            double t = SensedTempC + AnalogMath.ZeroCelsius;
            double t0 = 25.0 + AnalogMath.ZeroCelsius;
            return Resistance * Math.Exp(Beta * (1.0 / t - 1.0 / t0));
        }
    }

    /// <summary>Light-dependent resistor: R = R10 * (lux / 10)^-gamma.</summary>
    public sealed class Photoresistor : Resistor
    {
        public Photoresistor(string id, int a, int b, double resistanceAt10Lux, double gamma = 0.7)
            : base(id, a, b, resistanceAt10Lux)
        {
            Gamma = gamma;
        }

        public double Gamma { get; set; }
        public double DarkResistance { get; set; } = 1e6;

        /// <summary>Illuminance on the sensor in lux.</summary>
        public double Lux { get; set; } = 100.0;

        protected override double NominalResistance()
        {
            if (Lux <= 0.01) return DarkResistance;
            return Math.Min(DarkResistance, Resistance * Math.Pow(Lux / 10.0, -Gamma));
        }
    }
}
