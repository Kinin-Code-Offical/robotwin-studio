using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analog
{
    /// <summary>How a failed part behaves electrically.</summary>
    public enum FailureMode
    {
        None,
        Open,
        Short
    }

    /// <summary>Receives named measurements from a device after an accepted time step.</summary>
    public interface ISignalSink
    {
        void Write(string deviceId, string key, double value);
    }

    /// <summary>
    /// Base class for every element of the analog netlist. A device contributes
    /// to the MNA system through <see cref="Stamp"/>, which is called once per
    /// Newton iteration, and updates its history in <see cref="Accept"/> once the
    /// time step has converged.
    /// </summary>
    public abstract class AnalogDevice
    {
        protected AnalogDevice(string id)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
        }

        public string Id { get; }

        /// <summary>
        /// [isi-ayri-paket] It sits in a package of its own beside the other devices of its part (a strip's LEDs), so its way to
        /// the air adds to theirs. Off: the part is one package, its datasheet's resistance every device's together.
        /// </summary>
        public bool OwnPackage { get; set; }

        /// <summary>
        /// [regulator-siniri] The package of a chip that stands on its part's own board ("SOT223", "SOT23-5", "SOT23", "DPAK", "DFN3X3", "POWERSSO36"): it warms by itself and
        /// gives its heat to that board. Null: the part's body is the device's.
        /// </summary>
        public string? ChipPackage { get; set; }

        /// <summary>[paket-isi] The package it is in, laid by the compilers; null for one that keeps its own figures.</summary>
        internal PackageHeat? Package { get; set; }

        /// <summary>[paket-isi] Gives the device's temperature model, made in its set-up, the package it is in.</summary>
        internal void Pack()
        {
            if (Package != null && ThermalState.Of(this) is { } heat) heat.Package = Package;
        }

        /// <summary>
        /// [split] The component the device was built for (a schematic part's designator), set by the compilers. The devices
        /// of one component are solved in one part of the circuit: they may reach each other's state directly (an encoder
        /// that reads its motor's shaft), which the solver cannot see.
        /// </summary>
        internal string? Group;

        /// <summary>
        /// [kirilma-kart] The nodes it was built on that it is no longer on, with the ones it is on now: a board that broke left
        /// its piece a net of its own (<see cref="AnalogSimulator.Separate"/>). Null for nearly every device.
        /// </summary>
        internal Dictionary<int, int>? Moved;

        /// <summary>The device goes from one node to another, wherever it was built.</summary>
        internal void MoveTo(int from, int to)
        {
            Moved ??= new Dictionary<int, int>();
            foreach (int built in Moved.Where(kv => kv.Value == from).Select(kv => kv.Key).ToList()) Moved[built] = to;
            if (!Moved.ContainsKey(from)) Moved[from] = to;
        }

        /// <summary>The node the device is on now where it was built on <paramref name="node"/>.</summary>
        public int NodeNow(int node) => Now(Moved, node);

        /// <summary>Where the device is now that was built on a node.</summary>
        internal static int Now(Dictionary<int, int>? moved, int node) => moved != null && moved.TryGetValue(node, out int now) ? now : node;

        /// <summary>Number of extra MNA unknowns (branch currents etc.).</summary>
        public virtual int BranchCount => 0;

        /// <summary>
        /// [durum-hata] Where a device that integrates over a step keeps what it integrates. One that reads the step's length
        /// while it builds the step is taken to integrate on its nodes (a capacitor's voltage), and the step's error is held
        /// to the tolerance there. A device that keeps it in its own unknowns instead (a winding's current, a motor's
        /// current and speed) says so here: the error is held on those, and its terminals' voltages only follow.
        /// </summary>
        public virtual bool IntegratesInBranches => false;

        /// <summary>
        /// [verilen-hiz] Whether its own unknown number <paramref name="branch"/> comes of the circuit's own integration. One that is given from outside
        /// (a shaft's speed where the bodies turn it) moves when it is given anew and has no error of the step in it.
        /// </summary>
        public virtual bool Integrates(int branch) => true;

        /// <summary>[verilen-hiz] What it integrates is another set from now on: the step control learns it anew.</summary>
        protected void StatesChanged()
        {
            _statesChanged = true;
            PendingDiscontinuity = true;
        }

        private bool _statesChanged;

        internal bool ConsumeStatesChanged()
        {
            bool changed = _statesChanged;
            _statesChanged = false;
            return changed;
        }

        /// <summary>
        /// [durum-hata] It looks at the waveform on its nodes between steps (an instrument's probe, a meter): the step's error
        /// is held there as on what is integrated, so what it shows is followed as closely as before.
        /// </summary>
        public virtual bool WatchesItsNodes => false;

        /// <summary>Index of the first branch unknown inside the solution vector.</summary>
        public int BranchBase { get; internal set; } = -1;

        /// <summary>True if the stamp depends on the current solution estimate.</summary>
        public virtual bool IsNonlinear => false;

        /// <summary>
        /// Set by a device when an external change (switch flipped, pin driven)
        /// makes the previous solution history invalid.
        /// </summary>
        public bool PendingDiscontinuity { get; protected set; }

        internal bool ConsumeDiscontinuity()
        {
            bool pending = PendingDiscontinuity;
            PendingDiscontinuity = false;
            return pending;
        }

        /// <summary>Failure state. A failed part stays failed until <see cref="Repair"/>.</summary>
        public FailureMode Failure { get; protected set; } = FailureMode.None;

        public bool IsFailed => Failure != FailureMode.None;

        /// <summary>[parca-degistir] Whether a new part has to be put in for it: it has failed, or something of it that is replaced by itself (a meter's fuse).</summary>
        public virtual bool Damaged => IsFailed;

        public string FailureReason { get; protected set; } = string.Empty;

        /// <summary>[api-olaylar] The failure's permanent code (<see cref="EventCodes"/>); empty while the part works.</summary>
        public string FailureCode { get; protected set; } = string.Empty;

        /// <summary>[api-olaylar] <see cref="FailureReason"/> in English.</summary>
        public string FailureReasonEnglish { get; protected set; } = string.Empty;

        /// <summary>[parca-degistir] A part of it failed, and it with it: its failure is told once, by the part.</summary>
        protected void FailsWith(AnalogDevice inner)
        {
            (Failure, FailureReason, FailureReasonEnglish, FailureCode) = (inner.Failure, inner.FailureReason, inner.FailureReasonEnglish, inner.FailureCode);
        }

        /// <summary>[ters-besleme] What it burnt out with: the silicon it lies on. Its failure is told there.</summary>
        internal AnalogDevice? DiedWith { get; private set; }

        internal void DieWith(AnalogDevice silicon, FailureMode mode)
        {
            if (IsFailed) return;
            FailsWith(silicon);
            Failure = mode;
            DiedWith = silicon;
            PendingDiscontinuity = true;
        }

        public virtual void Repair()
        {
            Failure = FailureMode.None;
            DiedWith = null;
            FailureReason = string.Empty;
            FailureCode = string.Empty;
            FailureReasonEnglish = string.Empty;
            PendingDiscontinuity = true;
        }

        protected void Fail(FailureMode mode, string code, string reason, string english, AcceptContext ctx)
        {
            if (IsFailed) return;
            Failure = mode;
            FailureCode = code;
            FailureReason = reason;
            FailureReasonEnglish = english;
            ctx.RequestDiscontinuity();
            ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Failure, code, reason, english));
        }

        /// <summary>[yanan-acilir] Where the bond wires inside a chip melt (°C): aluminium's melting point.</summary>
        internal const double BondWiresMeltC = 660;

        /// <summary>
        /// [yanan-acilir] A chip that burnt out as a short goes on carrying whatever its supply gives, until the wires from its leads to
        /// the die melt: then it is open. (Left short, a small MOSFET across 48 V drew 2 kW for ever, millions of degrees hot.)
        /// </summary>
        internal void OpenIfMelted(AcceptContext ctx)
        {
            if (Failure != FailureMode.Short || !ctx.EnableDamage || ctx.IsDc || !(ThermalState.Of(this) is { } heat) || heat.TemperatureC < BondWiresMeltC) return;
            if (!heat.Driven) heat.Set(BondWiresMeltC);   // it got no hotter: the rest of the step's heat melted them
            OpenShort(ctx);
        }

        /// <summary>[yanan-acilir] What burnt out as a short has burnt through and is open; why it failed first stays its reason.</summary>
        protected void OpenShort(AcceptContext ctx)
        {
            const string tr = "kısa devre olan parçanın iletkenleri eridi: artık açık devre", en = "the shorted part's wires melted: it is open now";
            Failure = FailureMode.Open;
            FailureReason += "; " + tr;
            FailureReasonEnglish += "; " + en;
            ctx.RequestDiscontinuity();
            ctx.Events.Add(new AnalogEvent(ctx.Time, Id, AnalogEventKind.Failure, EventCodes.ShortedPartOpened, tr, en));
        }

        /// <summary>Called once before simulation; allocate internal nodes or child devices here.</summary>
        public virtual void Setup(AnalogCircuit circuit) { }

        /// <summary>Called before the Newton loop of each time step.</summary>
        public virtual void BeginStep(StepInfo step) { }

        /// <summary>
        /// [newton-sonum] The junction voltages its last solve came to are where the next one's limiting starts (the next step
        /// of a search for the operating point that goes there by degrees); or none, to start from rest.
        /// </summary>
        internal virtual void KeepGuess(bool atRest) { }

        /// <summary>Add this device's contribution for the current Newton iterate.</summary>
        public abstract void Stamp(StampContext ctx);

        /// <summary>
        /// [ilk-tur] It can tell by itself whether its last stamp still holds at a solution (<see cref="Held"/>). One that cannot
        /// has it told from what it read: nothing of that may have moved.
        /// </summary>
        internal virtual bool TellsIfHeld => false;

        /// <summary>
        /// [ilk-tur] Whether its last stamp, a straight line through where it was, gives at the solution in
        /// <paramref name="ctx"/> what the device itself would: a current within <paramref name="relative"/> of it (and
        /// <paramref name="amperes"/>), a voltage within <paramref name="relative"/> (and <paramref name="volts"/>).
        /// </summary>
        internal virtual bool Held(StampContext ctx, double relative, double volts, double amperes) => false;

        /// <summary>Called after the step converged; commit history and integrate slow state.</summary>
        public virtual void Accept(AcceptContext ctx) { }

        /// <summary>Earliest time after <paramref name="time"/> at which this device has a waveform corner.</summary>
        public virtual double NextBreakpoint(double time) => double.PositiveInfinity;

        /// <summary>Publish measurements (voltage, current, power, temperature...).</summary>
        public virtual void Report(ISignalSink sink) { }

        /// <summary>
        /// [devre-defteri] The power it turns into heat now (W; its report's "P" or "PLOSS", where it has one), for whoever
        /// adds it up over every step the circuit takes: a report writes each of its measurements by name, and a car's hundred
        /// parts wrote all of theirs forty thousand times a second to have this one picked out. NaN: only its report says it.
        /// </summary>
        protected internal virtual double HeatNow => double.NaN;

        /// <summary>[devre-defteri] False: it never turns any into heat (an ideal capacitor), so nobody has to ask.</summary>
        protected internal virtual bool ReportsHeat => true;

        /// <summary>
        /// [devre-enerjisi] The power it takes in at its pins now (W), for one that gives part of it on as something else than
        /// heat (a motor's shaft, a servo's horn, a pump's flow); NaN: what it takes, it turns into heat or holds.
        /// </summary>
        internal virtual double TakenNow => double.NaN;

        /// <summary>[devre-enerjisi] What it has given on since the run began (J), for one whose mechanism is solved outside the circuit and tells it (a servo); NaN: its own model tells its heat, the rest is work.</summary>
        internal virtual double GivenOn => double.NaN;

        /// <summary>[devre-isi] The energy it holds now (J): a capacitor's field, a coil's, a turning rotor's.</summary>
        internal virtual double Stored => 0.0;

        /// <summary>[sonen-enerji] The device its heat is told by: a relay, for its coil and its contacts; null: itself.</summary>
        internal AnalogDevice? ToldBy { get; set; }

        /// <summary>[gurultu-analizi] Its noise sources at the operating point, as noise currents between nodes (see <see cref="NoiseContext"/>).</summary>
        public virtual void Noise(NoiseContext ctx) { }

        /// <summary>Return to the power-on state (history cleared, damage kept).</summary>
        public virtual void Reset() { }

        /// <summary>
        /// [split] Whether the device's code may run while another part of the circuit is being solved on another core
        /// (<see cref="AnalogOptions.SplitIndependentParts"/>). The simulator's own devices may; a device of a plugin or of
        /// the app, and native FMU code, are solved one at a time, on one thread with each other.
        /// </summary>
        protected internal virtual bool RunsBesideOthers => GetType().Assembly == typeof(AnalogDevice).Assembly;
    }

    /// <summary>[durum-hata] Whether the device asked has read the step's length (see <see cref="StepInfo.Watched"/>).</summary>
    internal sealed class StepReads
    {
        internal bool Dt;
    }

    public readonly struct StepInfo
    {
        private readonly double _dt;
        private readonly StepReads? _reads;

        public StepInfo(double time, double dt, bool isDc, bool trapezoidal, double ambientTempC = 25.0, bool averagePwm = false)
        {
            Time = time;
            _dt = dt;
            _reads = null;
            IsDc = isDc;
            Trapezoidal = trapezoidal;
            AmbientTempC = ambientTempC;
            AveragePwm = averagePwm;
        }

        private StepInfo(StepInfo of, StepReads reads)
        {
            Time = of.Time;
            _dt = of._dt;
            _reads = reads;
            IsDc = of.IsDc;
            Trapezoidal = of.Trapezoidal;
            AmbientTempC = of.AmbientTempC;
            AveragePwm = of.AveragePwm;
        }

        /// <summary>[durum-hata] The same step, telling <paramref name="reads"/> when its length is read.</summary>
        internal StepInfo Watched(StepReads reads) => new StepInfo(this, reads);

        /// <summary>[h13] Drive PWM pins by their average (<see cref="AnalogOptions.AveragePwm"/>).</summary>
        public bool AveragePwm { get; }

        /// <summary>[semitemp] The circuit's ambient temperature (°C): a junction without a thermal model of its own is at it.</summary>
        public double AmbientTempC { get; }

        /// <summary>Time at the end of the step being solved.</summary>
        public double Time { get; }
        public double Dt
        {
            get
            {
                if (_reads != null) _reads.Dt = true;
                return _dt;
            }
        }

        public bool IsDc { get; }
        public bool Trapezoidal { get; }
    }

    public enum AnalogEventKind
    {
        Failure,
        Warning,
        StateChange
    }

    public readonly struct AnalogEvent
    {
        public AnalogEvent(double time, string deviceId, AnalogEventKind kind, string code, string message, string english)
        {
            Time = time;
            DeviceId = deviceId;
            Kind = kind;
            Code = code;
            Message = message;
            English = english;
        }

        public double Time { get; }
        public string DeviceId { get; }
        public AnalogEventKind Kind { get; }

        /// <summary>[api-olaylar] The event's permanent code (<see cref="EventCodes"/>).</summary>
        public string Code { get; }

        /// <summary>The message in Turkish (the app translates it with its language pack).</summary>
        public string Message { get; }

        /// <summary>[api-olaylar] The message in English, its numbers in the invariant culture.</summary>
        public string English { get; }

        public override string ToString() => $"[{Time:G6}s] {Kind} {DeviceId}: {Message}";
    }

    /// <summary>
    /// View of the MNA system handed to devices while stamping. Node 0 is ground;
    /// node n (n &gt; 0) owns unknown n-1. Branch unknowns follow the node unknowns.
    /// </summary>
    public sealed class StampContext
    {
        internal MnaSystem Mna = null!;
        internal double[] X = Array.Empty<double>();
        internal UnknownWatch? Watch;   // [split] what the devices read is checked too
        internal Dictionary<int, int>? Moved;   // [kirilma-kart] the stamping device's
        internal bool DtRead;   // [durum-hata] the step's length has been read since this was cleared
        internal bool IterateRead;   // [damga-taban] so has the solution (or a junction was limited, which is told from it)
        internal bool[] Looked = Array.Empty<bool>();   // [ilk-tur] the unknowns any device's stamp has read, ever
        internal bool LookedMore;   // and one was read for the first time since this was cleared
        internal bool Marking;      // the device stamping does not tell by itself whether its stamp still holds: what it reads is noted
        private double _dt;

        public double Time { get; internal set; }
        public double Dt
        {
            get
            {
                DtRead = true;
                return _dt;
            }
            internal set => _dt = value;
        }

        /// <summary>[besleme-payi] The step's length for a device whose nodes hold no state for it: unlike <see cref="Dt"/>, reading it does not set the step by them.</summary>
        internal double Length => _dt;

        public bool IsDc { get; internal set; }
        public bool Trapezoidal { get; internal set; }
        public double Gmin { get; internal set; }
        public double SourceScale { get; internal set; } = 1.0;
        public double AmbientTempC { get; internal set; } = 25.0;

        /// <summary>Set by a device that had to limit a junction voltage; forces another iteration.</summary>
        public bool LimitingApplied
        {
            get => _limiting;
            set
            {
                _limiting = value;
                if (value) IterateRead = true;
            }
        }

        private bool _limiting;

        public double V(int node)
        {
            IterateRead = true;
            if (Moved != null) node = AnalogDevice.Now(Moved, node);
            if (node <= 0) return 0.0;
            Look(node - 1);
            Watch?.Read(node - 1);
            return X[node - 1];
        }

        private void Look(int unknown)
        {
            if (!Marking || (uint)unknown >= (uint)Looked.Length || Looked[unknown]) return;
            Looked[unknown] = true;
            LookedMore = true;
        }

        public double V(int a, int b) => V(a) - V(b);

        public double Unknown(int index)
        {
            IterateRead = true;
            Look(index);
            Watch?.Read(index);
            return X[index];
        }

        /// <summary>Conductance g between nodes a and b.</summary>
        public void AddConductance(int a, int b, double g)
        {
            if (Moved != null) (a, b) = (AnalogDevice.Now(Moved, a), AnalogDevice.Now(Moved, b));
            Mna.AddConductance(a - 1, b - 1, g);
        }

        /// <summary>A node's own row (its index among the unknowns); −1 for the reference.</summary>
        public int Row(int node) => Math.Max(0, AnalogDevice.Now(Moved, node)) - 1;

        /// <summary>Independent current i flowing through the device from node <paramref name="from"/> to node <paramref name="to"/>.</summary>
        public void AddCurrent(int from, int to, double i)
        {
            if (Moved != null) (from, to) = (AnalogDevice.Now(Moved, from), AnalogDevice.Now(Moved, to));
            if (from > 0) Mna.AddRhs(from - 1, -i);
            if (to > 0) Mna.AddRhs(to - 1, i);
        }

        /// <summary>Current g*(V(cp)-V(cm)) flowing through the device from <paramref name="from"/> to <paramref name="to"/>.</summary>
        public void AddTransconductance(int from, int to, int cp, int cm, double g)
        {
            if (Moved != null)
                (from, to, cp, cm) = (AnalogDevice.Now(Moved, from), AnalogDevice.Now(Moved, to), AnalogDevice.Now(Moved, cp), AnalogDevice.Now(Moved, cm));
            int rf = from - 1, rt = to - 1, kp = cp - 1, km = cm - 1;
            if (rf >= 0)
            {
                if (kp >= 0) Mna.Add(rf, kp, g);
                if (km >= 0) Mna.Add(rf, km, -g);
            }
            if (rt >= 0)
            {
                if (kp >= 0) Mna.Add(rt, kp, -g);
                if (km >= 0) Mna.Add(rt, km, g);
            }
        }

        /// <summary>
        /// Couples a branch unknown into KCL: the branch current flows through the
        /// device from <paramref name="from"/> to <paramref name="to"/>.
        /// </summary>
        public void AddBranchCurrent(int from, int to, int branch)
        {
            if (Moved != null) (from, to) = (AnalogDevice.Now(Moved, from), AnalogDevice.Now(Moved, to));
            if (from > 0) Mna.Add(from - 1, branch, 1.0);
            if (to > 0) Mna.Add(to - 1, branch, -1.0);
        }

        /// <summary>Adds coeff*V(node) to the equation in row <paramref name="row"/>.</summary>
        public void AddRowNode(int row, int node, double coeff)
        {
            if (Moved != null) node = AnalogDevice.Now(Moved, node);
            if (node > 0) Mna.Add(row, node - 1, coeff);
        }

        /// <summary>Raw matrix access using unknown indices.</summary>
        public void AddMatrix(int row, int col, double value) => Mna.Add(row, col, value);

        public void AddRhs(int row, double value) => Mna.AddRhs(row, value);
    }

    public sealed class AcceptContext
    {
        internal double[] X = Array.Empty<double>();
        internal UnknownWatch? Watch;   // [split]
        internal Dictionary<int, int>? Moved;   // [kirilma-kart]
        private bool _discontinuity;

        public double Time { get; internal set; }
        public double Dt { get; internal set; }
        public bool IsDc { get; internal set; }

        /// <summary>
        /// [edges] The step began at a discontinuity (a pin switched, a breakpoint): a resistive path moved to its new level
        /// at the step's start, not along it, so a level crossed in this step crossed at its start (with a capacitance, a
        /// slow change crosses in a later, ordinary step).
        /// </summary>
        public bool AfterBreak { get; internal set; }

        /// <summary>[sonen-enerji] The step was solved by the trapezoidal rule, not by the backward Euler rule.</summary>
        internal bool Trapezoidal;

        /// <summary>
        /// [sonen-enerji] What the backward Euler rule took out of what holds energy in this step, beyond what its last voltages
        /// and currents say (J): ½·C·ΔV² of a capacitance, ½·L·ΔI² of an inductance. See AnalogSimulator.ShareDamped.
        /// </summary>
        internal double Damped;

        public double AmbientTempC { get; internal set; } = 25.0;
        public bool EnableDamage { get; internal set; } = true;
        public List<AnalogEvent> Events { get; } = new List<AnalogEvent>();

        public double V(int node)
        {
            if (Moved != null) node = AnalogDevice.Now(Moved, node);
            if (node <= 0) return 0.0;
            Watch?.Read(node - 1);
            return X[node - 1];
        }

        public double V(int a, int b) => V(a) - V(b);

        public double Unknown(int index)
        {
            Watch?.Read(index);
            return X[index];
        }

        /// <summary>A device changed state abruptly; the next step restarts with a small backward-Euler step.</summary>
        public void RequestDiscontinuity() => _discontinuity = true;

        internal bool ConsumeDiscontinuity()
        {
            bool value = _discontinuity;
            _discontinuity = false;
            return value;
        }
    }

    /// <summary>
    /// A part's temperature, driven by the power it turns into heat through a thermal resistance to its ambient: one body, or
    /// [paket-isi] a package's body with what makes the heat inside it.
    /// </summary>
    public sealed class ThermalState
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, System.Reflection.PropertyInfo?> Property =
            new System.Collections.Concurrent.ConcurrentDictionary<Type, System.Reflection.PropertyInfo?>();

        public ThermalState(double thermalResistance, double thermalCapacitance)
        {
            ThermalResistance = thermalResistance;
            ThermalCapacitance = thermalCapacitance;
        }

        /// <summary>A device's own thermal state (its <c>Thermal</c> property), or null when it has none.</summary>
        public static ThermalState? Of(AnalogDevice device) =>
            Property.GetOrAdd(device.GetType(), t => t.GetProperty("Thermal", typeof(ThermalState)))?.GetValue(device) as ThermalState;

        /// <summary>Kelvin per watt, body to ambient.</summary>
        public double ThermalResistance { get; set; }

        /// <summary>Joule per kelvin.</summary>
        public double ThermalCapacitance { get; set; }

        private double _temperatureC = 25.0;
        private Func<double>? _follows;

        private PackageHeat? _package;
        private double[] _over = Array.Empty<double>();   // how much hotter each stretch inside the package is than the next (K)
        private double _bodyC = 25.0;

        /// <summary>[paket-isi] The package it is in; null for one body of <see cref="ThermalCapacitance"/>.</summary>
        internal PackageHeat? Package
        {
            get => _package;
            set
            {
                _package = value;
                _over = value == null ? Array.Empty<double>() : new double[value.Inner.Count];
                _bodyC = _temperatureC;
            }
        }

        /// <summary>[paket-isi] Its package's inside as this part has it: all of it, or less for a part whose whole resistance is less.</summary>
        private double Inside => _package is { InnerResistance: > 0 } p ? Math.Min(1, PackageHeat.MostInside * ThermalResistance / p.InnerResistance) : 0;

        /// <summary>[paket-isi] Kelvin per watt from what makes the heat to its package's body; 0 for one body.</summary>
        public double InnerResistance => Inside * (_package?.InnerResistance ?? 0);

        /// <summary>[paket-isi] Kelvin per watt from its body to its ambient.</summary>
        public double OuterResistance => ThermalResistance - InnerResistance;

        /// <summary>[paket-isi] What its body holds (J/K).</summary>
        public double BodyCapacity => _package?.BodyCapacity ?? ThermalCapacitance;

        /// <summary>[paket-isi] In a world, a part standing by itself: the node its heat goes to is its body, which is not here a second time.</summary>
        internal bool BodyIsNode { get; set; }

        /// <summary>[sonen-enerji] Heat that came all at once (J).</summary>
        internal void Take(double joules)
        {
            if (Driven || _follows != null) return;
            if (_package == null)
            {
                if (ThermalCapacitance > 0) _temperatureC += joules / ThermalCapacitance;
                return;
            }

            double inside = Inside;
            for (int i = 0; i < _over.Length; i++) _over[i] += joules * inside * _package.Inner[i].Resistance / _package.Inner[i].Seconds;
            if (!BodyIsNode) _bodyC += joules / _package.BodyCapacity;
            Sum();
        }

        private void Sum()
        {
            double t = _bodyC;
            foreach (double over in _over) t += over;
            _temperatureC = t;
        }

        /// <summary>What is left of a difference after <paramref name="dt"/>.</summary>
        private static double Kept(double dt, double seconds)
        {
            double x = dt / seconds;
            return x < 1e-4 ? 1 - x * (1 - 0.5 * x) : Math.Exp(-x);
        }

        /// <summary>Its temperature (°C): its own, or the one it follows (<see cref="Follow"/>).</summary>
        public double TemperatureC
        {
            get => _follows != null ? _follows() : _temperatureC;
            private set => _temperatureC = value;
        }

        public bool Initialized { get; private set; }

        /// <summary>
        /// [hf-ortak-nesne] Reads its temperature from where it is kept (a world object's record, its node in the heat network)
        /// instead of holding a copy set each thermal step; null lets it keep its own again.
        /// </summary>
        public void Follow(Func<double>? temperature)
        {
            _follows = temperature;
            if (temperature != null) Initialized = true;
        }

        public void Reset(double ambientC)
        {
            TemperatureC = _bodyC = ambientC;
            Array.Clear(_over, 0, _over.Length);
            Initialized = true;
        }

        /// <summary>
        /// [thermal] The temperature is set from outside (a world thermal network that also knows the
        /// part's mounting, airflow and neighbours); <see cref="Advance"/> then leaves it alone.
        /// </summary>
        public bool Driven { get; set; }

        /// <summary>Sets the temperature computed by the outside model (see <see cref="Driven"/>).</summary>
        public void Set(double temperatureC)
        {
            TemperatureC = _bodyC = temperatureC;
            Array.Clear(_over, 0, _over.Length);
            Initialized = true;
        }

        /// <summary>
        /// [shared] Where the part sits in the world's heat network: its node's temperature (a board, or the part's own body)
        /// stands for the ambient, NaN for the simulator's room.
        /// </summary>
        public double AmbientOverride
        {
            get => _ambientFollows != null ? _ambientFollows() : _ambientOverride;
            set => _ambientOverride = value;
        }

        private double _ambientOverride = double.NaN;
        private Func<double>? _ambientFollows;

        /// <summary>
        /// [hf-ortak-nesne] Reads the temperature standing for its ambient from where it is kept (its part's record in the
        /// heat network) instead of a copy set each thermal step; null lets <see cref="AmbientOverride"/> hold its own again.
        /// </summary>
        public void FollowAmbient(Func<double>? ambient) => _ambientFollows = ambient;

        /// <summary>
        /// [shared] The part of <see cref="OuterResistance"/> left between the part and that node (the rest the node models:
        /// its surface to the air, its leads and board); NaN for all of it.
        /// </summary>
        public double ResistanceToAmbient { get; set; } = double.NaN;

        public void Advance(double powerW, double dt, double ambientC) => Advance(powerW, dt, ambientC, powerW);

        /// <summary>
        /// [paket-isi] A step with <paramref name="powerW"/> of heat; <paramref name="insideW"/>: what of it warms the way from the
        /// junction to the body (a MOSFET's avalanche warms its die by a book of its own).
        /// </summary>
        internal void Advance(double powerW, double dt, double ambientC, double insideW)
        {
            if (Driven) return;
            if (!double.IsNaN(AmbientOverride)) ambientC = AmbientOverride;
            if (!Initialized) Reset(ambientC);
            if (dt <= 0.0 || ThermalResistance <= 0.0) return;
            if (_package != null)
            {
                double inside = Inside, body = BodyIsNode ? ThermalCapacitance : _package.BodyCapacity;
                double outer = double.IsNaN(ResistanceToAmbient) ? OuterResistance : Math.Max(0.0, ResistanceToAmbient), over = ambientC + powerW * outer;
                _bodyC = body <= 0 || outer <= 1e-9 ? over : over + (_bodyC - over) * Kept(dt, outer * body);
                for (int i = 0; i < _over.Length; i++)
                {
                    double to = insideW * inside * _package.Inner[i].Resistance;
                    _over[i] = to + (_over[i] - to) * Kept(dt, _package.Inner[i].Seconds);
                }

                Sum();
                return;
            }

            double r = double.IsNaN(ResistanceToAmbient) ? ThermalResistance : Math.Max(0.0, ResistanceToAmbient);
            if (ThermalCapacitance <= 0.0 || r <= 1e-9)
            {
                TemperatureC = ambientC + powerW * r;
                return;
            }

            // Exact solution of the first-order ODE over the step, so large dt stays stable.
            double tau = r * ThermalCapacitance;
            double target = ambientC + powerW * r;
            TemperatureC = target + (TemperatureC - target) * Math.Exp(-dt / tau);
        }
    }

    internal static class AnalogMath
    {
        public const double Boltzmann = 1.380649e-23;
        public const double ElectronCharge = 1.602176634e-19;
        public const double ZeroCelsius = 273.15;

        public static double ThermalVoltage(double tempC) =>
            Boltzmann * (tempC + ZeroCelsius) / ElectronCharge;

        /// <summary>exp() that continues linearly above the overflow guard.</summary>
        public static double SafeExp(double x, out double derivative)
        {
            const double Limit = 80.0;
            if (x > Limit)
            {
                double e = Math.Exp(Limit);
                derivative = e;
                return e * (1.0 + (x - Limit));
            }

            double value = Math.Exp(x);
            derivative = value;
            return value;
        }

        /// <summary>SPICE pn-junction voltage limiting.</summary>
        public static double LimitJunction(double vNew, double vOld, double vt, double vCrit, ref bool limited)
        {
            if (vNew > vCrit && Math.Abs(vNew - vOld) > vt + vt)
            {
                if (vOld > 0.0)
                {
                    double arg = 1.0 + (vNew - vOld) / vt;
                    vNew = arg > 0.0 ? vOld + vt * Math.Log(arg) : vCrit;
                }
                else
                {
                    vNew = vt * Math.Log(vNew / vt);
                }

                limited = true;
            }

            return vNew;
        }

        public static double CriticalVoltage(double vt, double saturationCurrent) =>
            vt * Math.Log(vt / (Math.Sqrt(2.0) * saturationCurrent));

        public static double Clamp(double value, double min, double max) =>
            value < min ? min : (value > max ? max : value);
    }
}
