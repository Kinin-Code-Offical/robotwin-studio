using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analog
{
    public enum IntegrationMethod
    {
        Trapezoidal,
        BackwardEuler
    }

    public enum InitialState
    {
        /// <summary>Everything discharged and at rest; supplies switch on at t = 0.</summary>
        Zero,

        /// <summary>Solve the DC operating point first (capacitors open, inductors shorted).</summary>
        OperatingPoint
    }

    public sealed class AnalogOptions
    {
        public double RelTol { get; set; } = 1e-3;

        /// <summary>
        /// [h13] The fast mode's circuit: a pin driving PWM (analogWrite) drives its average, duty·Vcc behind its driver's
        /// resistance (its high and low halves in parallel, weighted by the duty), with no edges for the solver to stop at.
        /// What filters it sees the same (a motor driver following its input, an RC filter, an LED's mean current); what
        /// samples it as logic (another board's pulseIn) sees a steady level. Can change while running.
        /// </summary>
        public bool AveragePwm { get; set; }
        public double VoltageTol { get; set; } = 1e-6;
        public double CurrentTol { get; set; } = 1e-9;
        public double Gmin { get; set; } = 1e-12;
        public int MaxNewtonIterations { get; set; } = 60;
        public double MaxStep { get; set; } = 1e-3;
        public double MinStep { get; set; } = 1e-11;

        /// <summary>
        /// [perf] How far a part of the circuit at rest may step at once: one whose solution stopped changing over its last
        /// two steps (every voltage within <see cref="VoltageTol"/>, every current within <see cref="CurrentTol"/>, a
        /// millionth of their size aside) is not held to <see cref="MaxStep"/>, since there is nothing between the steps to
        /// resolve; the first step that changes anything, and any discontinuity, brings it back to <see cref="MaxStep"/>. What
        /// the host changes between calls is still taken at every call (a part steps at least once per call), and when it wakes
        /// the part (<see cref="Wakes"/>) that call's long step is taken again in short ones. A world's idle
        /// boards and their circuits took five solves per millisecond at the 0.2 ms default to get the same numbers.
        /// </summary>
        public double QuietMaxStep { get; set; } = 1e-2;

        /// <summary>[uyanma] Times the tolerance a part at rest has to change by to have been woken, rather than to drift.</summary>
        internal const double Wakes = 100;

        /// <summary>The two steps taken right after a discontinuity (switch, edge, device failure); the next is as long as they allow.</summary>
        public double RestartStep { get; set; } = 1e-7;

        public IntegrationMethod Method { get; set; } = IntegrationMethod.Trapezoidal;

        /// <summary>Reject steps whose solution strays too far from the linear prediction.</summary>
        public bool ErrorControl { get; set; } = true;
        public double ErrorRelTol { get; set; } = 5e-3;
        public double ErrorAbsTol { get; set; } = 1e-4;

        /// <summary>
        /// [durum-hata] Each unknown's error is held to what the unknown is (AnalogSimulator.States.cs): what a device
        /// integrates (a capacitor's node, a winding's current, a motor's current and speed) to the tolerance, a branch with
        /// <see cref="ErrorAbsTolBranch"/> for its absolute part; a node that only follows from those, with the wider
        /// <see cref="ErrorAbsTolFollowing"/>. Off: every node's voltage to <see cref="ErrorAbsTol"/> and no branch, as before.
        /// </summary>
        public bool ErrorOnStates { get; set; } = true;

        /// <summary>[durum-hata] The absolute part of the allowed error on a branch a device integrates (A for a current).</summary>
        public double ErrorAbsTolBranch { get; set; } = 1e-5;

        /// <summary>
        /// [durum-hata] The absolute part of the allowed error at a node nothing integrates (V): it holds no error of its own,
        /// and what is followed there is the shape of its waveform.
        /// </summary>
        public double ErrorAbsTolFollowing { get; set; } = 5e-3;

        public double AmbientTempC { get; set; } = 25.0;

        /// <summary>Parts overheat, burn out or break down when driven outside their ratings.</summary>
        public bool EnableDamage { get; set; } = true;

        /// <summary>
        /// [split] Parts of the circuit that share nothing but the reference (two robots in one world, each with its own
        /// battery) are solved on their own, each at its own step, and side by side on the cores when there are enough of
        /// them: an edge in one no longer cuts the step of all. The parts are found from what the devices touch in the
        /// operating point and the first step, and joined again when a device reaches into another part later.
        /// <see cref="AnalogSimulator.SubstepAccepted"/> then comes once per accepted step of each part (times rise within a
        /// part, not across parts); an instrument that samples nodes uses <see cref="AnalogSimulator.Observe"/>.
        /// </summary>
        public bool SplitIndependentParts { get; set; }
    }

    public sealed class StepStatistics
    {
        public int Substeps { get; internal set; }
        public int NewtonIterations { get; internal set; }
        public int RejectedSteps { get; internal set; }
        public int ForcedSteps { get; internal set; }
        public double SmallestStep { get; internal set; }
        public bool Converged => ForcedSteps == 0;

        /// <summary>
        /// [d6-8] The accepted steps' largest local truncation error against its tolerance (≤ 1 where the step control held it;
        /// 0 when no step was checked: error control off, or only steps right after a discontinuity).
        /// </summary>
        public double MaxErrorRatio { get; internal set; }

        /// <summary>[d6-8] That step's local truncation error at its worst node (V).</summary>
        public double MaxLocalError { get; internal set; }

        internal void Reset()
        {
            Substeps = 0;
            NewtonIterations = 0;
            RejectedSteps = 0;
            ForcedSteps = 0;
            SmallestStep = double.PositiveInfinity;
            MaxErrorRatio = 0;
            MaxLocalError = 0;
        }

        /// <summary>[split] Adds a part's counts to the whole call's.</summary>
        internal void Add(StepStatistics part)
        {
            Substeps += part.Substeps;
            NewtonIterations += part.NewtonIterations;
            RejectedSteps += part.RejectedSteps;
            ForcedSteps += part.ForcedSteps;
            if (part.SmallestStep < SmallestStep) SmallestStep = part.SmallestStep;
            if (part.MaxErrorRatio > MaxErrorRatio)
            {
                MaxErrorRatio = part.MaxErrorRatio;
                MaxLocalError = part.MaxLocalError;
            }
        }
    }

    public sealed class AnalogSimulationException : Exception
    {
        public AnalogSimulationException(string message) : base(message) { }
    }

    /// <summary>
    /// Transient circuit simulator: modified nodal analysis, Newton-Raphson for the
    /// nonlinear devices, trapezoidal/backward-Euler integration with adaptive
    /// sub-stepping. Fully deterministic: the same netlist and the same sequence of
    /// calls produce bit-identical results.
    /// </summary>
    public sealed partial class AnalogSimulator : ISignalSink
    {
        private readonly AnalogCircuit _circuit;
        private readonly MnaSystem _mna = new MnaSystem();   // the whole circuit: operating point, AC, and the transient when not split
        private readonly StampContext _stamp = new StampContext();
        private readonly AcceptContext _accept = new AcceptContext();
        private readonly SignalTable _signals = new SignalTable();   // [perf] by slot, not by name, each step
        private readonly List<AnalogEvent> _events = new List<AnalogEvent>();
        private readonly SignalKeyCache _signalKeys = new SignalKeyCache();
        private int[] _netSlots = Array.Empty<int>();

        private AnalogDevice[] _devices = Array.Empty<AnalogDevice>();
        private double[] _x = Array.Empty<double>();
        private double[] _xNew = Array.Empty<double>();
        private double[] _xPrev = Array.Empty<double>();
        private double[] _xPrev2 = Array.Empty<double>();
        private bool _floatingReported;

        private int _nodeCount;
        private int _size;
        private bool _initialized;

        /// <summary>
        /// The whole circuit as one part: the operating point and the AC analysis always, the transient while it is not
        /// split (<see cref="AnalogOptions.SplitIndependentParts"/>). Its arrays are the simulator's own.
        /// </summary>
        private Part _whole = new Part();

        public AnalogSimulator(AnalogCircuit circuit, AnalogOptions? options = null)
        {
            _circuit = circuit ?? throw new ArgumentNullException(nameof(circuit));
            Options = options ?? new AnalogOptions();
        }

        public AnalogOptions Options { get; }

        /// <summary>
        /// Called after every accepted internal time step with the new time. Node
        /// voltages and device state are current at that point, which lets
        /// instruments sample waveforms at the solver's own resolution (edges included).
        /// [split] When the circuit is solved in parts, once per accepted step of each part, the parts one after the other
        /// (never two at once): times rise within a part, not across parts.
        /// </summary>
        public Action<double>? SubstepAccepted { get; set; }

        /// <summary>Safety net against a pathological netlist that keeps the step size tiny.</summary>
        public int MaxSubstepsPerCall { get; set; } = 200_000;

        public AnalogCircuit Circuit => _circuit;

        public double Time { get; private set; }

        public StepStatistics Statistics { get; } = new StepStatistics();

        /// <summary>Failures, warnings and state changes raised since the last call to <see cref="DrainEvents"/>.</summary>
        public IReadOnlyList<AnalogEvent> Events => _events;

        /// <summary>
        /// The measurements at the last step's end ("NET:node", "device:key"). [yayin-sorulunca] Written out when they are first
        /// asked for after a step: ask for the table again after the next one.
        /// </summary>
        public IReadOnlyDictionary<string, double> Signals
        {
            get
            {
                if (_unpublished) PublishSignals();
                return _signals;
            }
        }

        // [yayin-sorulunca] a step has been taken since the signals were last written out: every part of a car wrote each of its
        // measurements ten thousand times a second, for a recorder or a panel that reads them a few hundred times at most
        private bool _unpublished;

        public int UnknownCount => _size;

        public List<AnalogEvent> DrainEvents()
        {
            var copy = new List<AnalogEvent>(_events);
            _events.Clear();
            return copy;
        }

        /// <summary>Prepares the system. Must be called after the netlist is complete.</summary>
        public void Initialize(InitialState state = InitialState.Zero)
        {
            // Setup may append child devices (body diodes, gate capacitors...), so walk by index.
            // [split] A device added by another's Setup is of its family (a relay's coil and contacts): one part.
            var family = new List<int>();
            for (int i = 0; i < _circuit.Devices.Count; i++)
            {
                while (family.Count < _circuit.Devices.Count) family.Add(-1);
                int before = _circuit.Devices.Count;
                _circuit.Devices[i].Setup(_circuit);
                for (int k = before; k < _circuit.Devices.Count; k++) family.Add(i);
            }

            _devices = new AnalogDevice[_circuit.Devices.Count];
            for (int i = 0; i < _devices.Length; i++) _devices[i] = _circuit.Devices[i];
            while (family.Count < _devices.Length) family.Add(-1);
            // a second Initialize adds no children (Setup ran already): the children keep their parent's id before a '#'
            Dictionary<string, int>? byId = null;
            for (int i = 0; i < _devices.Length; i++)
            {
                string id = _devices[i].Id;
                if (family[i] >= 0 || id.IndexOf('#') < 0) continue;
                if (byId == null)
                {
                    byId = new Dictionary<string, int>(StringComparer.Ordinal);
                    for (int k = 0; k < _devices.Length; k++) byId[_devices[k].Id] = k;
                }

                for (int cut = id.LastIndexOf('#'); cut > 0; cut = id.LastIndexOf('#', cut - 1))
                {
                    if (byId.TryGetValue(id.Substring(0, cut), out int parent) && parent != i)
                    {
                        family[i] = parent;
                        break;
                    }
                }
            }

            _family = family.ToArray();

            _nodeCount = _circuit.NodeCount;
            _signals.Clear();
            _signalKeys.Clear();
            _netSlots = new int[_nodeCount + 1];
            for (int n = 1; n <= _nodeCount; n++) _netSlots[n] = _signals.Slot("NET:" + _circuit.NodeNames[n]);
            int branch = _nodeCount;
            bool nonlinear = false;
            foreach (var device in _devices)
            {
                device.BranchBase = device.BranchCount > 0 ? branch : -1;
                branch += device.BranchCount;
                if (device.IsNonlinear) nonlinear = true;
            }

            _size = branch;
            _mna.Resize(_size);
            _x = new double[_size];
            _xNew = new double[_size];
            _xPrev = new double[_size];
            _xPrev2 = new double[_size];
            _rejectedBy = new int[_size];
            _slowedBy = new int[_size];
            LayOutEdges();

            var all = new int[_size];
            for (int i = 0; i < _size; i++) all[i] = i;
            _whole = new Part
            {
                Unknowns = all,
                NodeCount = _nodeCount,
                Devices = _devices,
                Mna = _mna,
                Scratch = new double[_size],
                HasNonlinear = nonlinear,
                Stamp = _stamp,
                Accept = _accept,
                Stats = Statistics,
                Events = _events,
                HNext = Options.RestartStep
            };

            Time = 0.0;
            _events.Clear();
            _floatingReported = false;
            StartRecording();   // [split] what the devices touch from here to the end of the first step

            foreach (var device in _devices)
            {
                device.Reset();
                device.Moved = null;   // [kirilma-kart] a new run's boards are whole
                if (device is Devices.DigitalPin pin) pin.Alone = false;   // [bos-uc] until the run's first steps have found it so
                // [cold-cell] every part starts at the room's temperature, not 25 °C (a cell in a −10 °C room took over
                // twenty minutes to cool from 25 °C); a world's heat network sets it from there
                if (ThermalState.Of(device) is { Driven: false } thermal) thermal.Reset(Options.AmbientTempC);
            }

            _initialized = true;

            if (state == InitialState.OperatingPoint)
            {
                if (!SolveOperatingPoint())
                {
                    throw new AnalogSimulationException("DC çalışma noktası yakınsamadı: devre kararlı bir başlangıç durumuna oturmuyor.");
                }
            }

            PublishSignals();
        }

        public double NodeVoltage(int node) => node <= 0 ? 0.0 : _x[node - 1];

        public double NodeVoltage(string name)
        {
            if (!_circuit.TryGetNode(name, out int node))
            {
                throw new ArgumentException($"Bilinmeyen düğüm '{name}'.", nameof(name));
            }

            return NodeVoltage(node);
        }

        public bool TryGetSignal(string deviceId, string key, out double value) =>
            Signals.TryGetValue(deviceId + ":" + key, out value);

        public double Signal(string deviceId, string key) =>
            Signals.TryGetValue(deviceId + ":" + key, out double value)
                ? value
                : throw new KeyNotFoundException($"'{deviceId}:{key}' sinyali yayımlanmıyor.");

        void ISignalSink.Write(string deviceId, string key, double value) =>
            _signals.Set(_signalKeys.Slot(deviceId, key, _signals), value);

        /// <summary>Tells the simulator that something outside changed abruptly (used by hosts that edit devices directly).</summary>
        public void NotifyDiscontinuity()
        {
            if (_parts == null && _whole.StepsSinceDiscontinuity >= 2) KeepBeforeEdge(_whole, _whole.HNext);
            _whole.Restart(Options);   // [islands] a switch may have joined or cut off a part of the circuit
            if (_parts != null)
                foreach (var p in _parts)
                {
                    if (p.StepsSinceDiscontinuity >= 2) KeepBeforeEdge(p, p.HNext);
                    p.Restart(Options);
                }
        }

        /// <summary>Advances simulated time by exactly <paramref name="dt"/> seconds.</summary>
        public StepStatistics Step(double dt)
        {
            if (!_initialized) throw new InvalidOperationException("Call Initialize() first.");
            if (!(dt > 0.0)) throw new ArgumentOutOfRangeException(nameof(dt));

            Statistics.Reset();
            double tEnd = Time + dt;
            double timeEps = Math.Max(1e-15, Math.Abs(tEnd) * 1e-13);

            if (_parts == null) StepWhole(tEnd, timeEps, dt);
            else StepParts(tEnd, timeEps, dt);   // [split] AnalogSimulator.Split.cs

            Time = tEnd;
            _unpublished = true;
            return Statistics;
        }

        private void StepWhole(double tEnd, double timeEps, double dt)
        {
            foreach (var device in _devices)
            {
                if (device.ConsumeDiscontinuity()) NotifyDiscontinuity();
            }

            _whole.Time = Time;
            Advance(_whole, tEnd, timeEps, dt);
            if (_recording != null) Split();   // [split] the operating point and the first step decide the parts
        }

        /// <summary>Takes one part of the circuit (or all of it) from its time to <paramref name="tEnd"/>.</summary>
        private void Advance(Part p, double tEnd, double timeEps, double dt)
        {
            var stats = p.Stats;
            int guard = 0;
            while (tEnd - p.Time > timeEps)
            {
                if (++guard > MaxSubstepsPerCall)
                {
                    throw new AnalogSimulationException(
                        $"Zaman adımı çöktü: t = {p.Time:G6} s anında {dt:G3} s'lik adım için {MaxSubstepsPerCall} alt adımdan fazlası gerekti.");
                }

                double cap = p.Quiet ? Math.Max(Options.MaxStep, Options.QuietMaxStep) : Options.MaxStep;
                double planned = Math.Min(p.HNext, cap);
                double h = Math.Min(planned, tEnd - p.Time);
                // [perf] No sliver before the end of the call: a full step that would leave less than a quarter of itself
                // becomes two even ones (a host slicing time in 50 µs pieces otherwise took a 0.1 µs step at the end of
                // most of them, and the next piece had to climb back from it).
                double rest = tEnd - p.Time - h;
                if (rest > timeEps && rest < 0.25 * h) h = (tEnd - p.Time) / 2;
                bool cut = h < planned * (1 - 1e-9);   // shortened to end the call where asked, not by the error
                bool hitsBreakpoint = false;
                double breakpoint = NextBreakpoint(p, p.Time);
                if (breakpoint - p.Time > timeEps && breakpoint < p.Time + h - timeEps)
                {
                    h = breakpoint - p.Time;
                    hitsBreakpoint = true;
                }
                else if (Math.Abs(breakpoint - (p.Time + h)) <= timeEps)
                {
                    hitsBreakpoint = true;
                }

                bool trapezoidal = Options.Method == IntegrationMethod.Trapezoidal && !p.ForceBackwardEuler;
                bool converged = SolveStep(p, p.Time + h, h, trapezoidal, out int iterations);
                if (p.BrokenAtStart)
                {
                    // [adim-basi] a device found at the step's start that it is another from here on (a bridge back from full on to its regulating): the
                    // step begins short, as after any break. Taken whole it was turned down three and four times, and the break was made
                    // after it, in the middle of what followed.
                    p.BrokenAtStart = false;
                    if (p.StepsSinceDiscontinuity >= 2) KeepBeforeEdge(p, planned);   // [sessiz-kenar] it may bend nothing
                    p.Restart(Options);
                    continue;
                }
                stats.NewtonIterations += iterations;
                if (!converged && h <= Options.MinStep * 1.0001)
                {
                    // [son-care] Nothing shorter to try. Over so short a step the stray capacitance of its wires holds every node
                    // near where it was, so an iteration that ran off between two ways the transistors may stand has one left.
                    p.HoldAll = true;
                    converged = SolveStep(p, p.Time + h, h, trapezoidal, out iterations);
                    p.HoldAll = false;
                    stats.NewtonIterations += iterations;
                }

                bool forced = false;
                if (!converged)
                {
                    if (h <= Options.MinStep * 1.0001)
                    {
                        // Nothing smaller to try: accept the best iterate and report it.
                        forced = true;
                        stats.ForcedSteps++;
                        p.Events.Add(new AnalogEvent(p.Time + h, "solver", AnalogEventKind.Warning, EventCodes.SolverNotConverged,
                            "Newton yinelemesi en küçük zaman adımında yakınsamadı.",
                            "The Newton iteration did not converge at the smallest time step."));
                    }
                    else
                    {
                        stats.RejectedSteps++;
                        p.HNext = Math.Max(h * 0.25, Options.MinStep);
                        p.ForceBackwardEuler = true;
                        if (p.ResumedAfter > 0) FollowTheEdge(p);
                        continue;
                    }
                }

                if (p.ResumedAfter > 0)
                {
                    if (!forced && Bent(p, h))
                    {
                        stats.RejectedSteps++;
                        FollowTheEdge(p);
                        continue;
                    }

                    p.ResumedAfter = 0;
                }

                double growth = p.StepsSinceDiscontinuity < 2 && iterations <= 4 ? 4.0 : 2.0;
                if (!forced && Options.ErrorControl && p.StepsSinceDiscontinuity >= 2 && p.HPrev > 0.0)
                {
                    // Local truncation error from divided differences; the step size follows
                    // h·ratio^(-1/(order+1)), so steps settle where the error is just inside
                    // tolerance instead of oscillating between doubling and rejection.
                    double ratio = EstimateErrorRatio(p, h, trapezoidal);
                    double exponent = p.WorstCubic ? 1.0 / 3.0 : 0.5;
                    double factor = ratio > 1e-12 ? 0.9 * Math.Pow(ratio, -exponent) : 4.0;
                    if (ratio > 1.0 && h > Options.MinStep * 4.0)
                    {
                        stats.RejectedSteps++;
                        if (p.WorstAt >= 0) _rejectedBy[p.WorstAt]++;   // [adimi-tutan] AnalogSimulator.States.cs
                        p.HNext = Math.Max(h * Math.Max(0.2, Math.Min(0.9, factor)), Options.MinStep);
                        continue;
                    }

                    if (factor < 1.5 && p.WorstAt >= 0) _slowedBy[p.WorstAt]++;   // [adimi-tutan] the step may hardly grow for it
                    growth = Math.Max(0.5, Math.Min(4.0, factor));
                    if (ratio > stats.MaxErrorRatio)
                    {
                        stats.MaxErrorRatio = ratio;   // [d6-8] the accepted step's error, as the step control measured it
                        stats.MaxLocalError = p.WorstLte;
                    }
                }

                // [uyanma] A part at rest woken by what its host changed (a load put on a motor's shaft) was let take that step whole,
                // up to ten milliseconds of a rotor's swing in one: from its rest again, in steps of the usual length.
                if (p.Quiet && !forced && h > Options.MaxStep * (1 + 1e-9) && Woke(p))
                {
                    stats.RejectedSteps++;
                    p.Quiet = false;
                    p.QuietSteps = 0;
                    p.HNext = Options.MaxStep;
                    continue;
                }

                bool damped = p.Damping > 0, free = growth >= 4.0 - 1e-9 && !damped;
                if (iterations > 12) growth = Math.Min(growth, 1.0);
                if (damped)
                {
                    growth = Math.Min(growth, 1.0);   // [zikzak] its two steps go unjudged: no longer than the last one that was
                    p.Damping--;
                }

                // Commit the step.
                var u = p.Unknowns;
                bool moved = false;
                for (int i = 0; i < u.Length && !moved; i++)
                {
                    int k = u[i];
                    double change = Math.Abs(_xNew[k] - _x[k]), size = Math.Max(Math.Abs(_xNew[k]), Math.Abs(_x[k]));
                    moved = change > (i < p.NodeCount ? Options.VoltageTol : Options.CurrentTol) + 1e-6 * size;
                }

                for (int i = 0; i < u.Length; i++)
                {
                    int k = u[i];
                    _xPrev2[k] = _xPrev[k];
                    _xPrev[k] = _x[k];
                    _x[k] = _xNew[k];
                }

                p.HPrev2 = p.HPrev;
                p.HPrev = h;
                p.Time += h;
                stats.Substeps++;
                if (h < stats.SmallestStep) stats.SmallestStep = h;

                var accept = p.Accept;
                accept.X = _x;
                accept.Time = p.Time;
                accept.Dt = h;
                accept.IsDc = false;
                accept.AfterBreak = p.StepsSinceDiscontinuity == 0 && !damped || p.StepAtBreak;   // [edges]
                accept.AmbientTempC = Options.AmbientTempC;
                accept.EnableDamage = Options.EnableDamage;
                accept.Trapezoidal = trapezoidal;
                accept.Damped = 0;
                AcceptAll(p, accept);
                if (accept.Damped > 0 || p.Damped > 0) ShareDamped(p, accept.Damped);
                if (p.Watching) EndWatched(p);   // [durum-hata] AnalogSimulator.States.cs
                StepTaken?.Invoke(p.Devices, h, accept.AfterBreak, trapezoidal);
                if (accept.Events.Count > 0)
                {
                    p.Events.AddRange(accept.Events);
                    accept.Events.Clear();
                }

                if (p.Observers != null)
                    foreach (var o in p.Observers) o(p.Time);   // [split] instruments and boards on this part's nodes
                SubstepAccepted?.Invoke(p.Time);

                bool discontinuity = accept.ConsumeDiscontinuity() || hitsBreakpoint;
                foreach (var device in p.Devices)
                {
                    if (device.ConsumeDiscontinuity()) discontinuity = true;
                }

                // [perf] at rest after two steps that changed nothing; the first change ends it
                if (discontinuity || moved || forced)
                {
                    p.Quiet = false;
                    p.QuietSteps = 0;
                }
                else if (++p.QuietSteps >= 2) p.Quiet = true;

                if (discontinuity)
                {
                    // not where the edge came inside the step just taken (a device that switched at its start): the node that
                    // jumped held that step short, and its points before the jump are no history of what follows
                    if (p.StepsSinceDiscontinuity >= 2 && !forced && !(growth < 1.5 && p.WorstFollows))
                        KeepBeforeEdge(p, Math.Min(Options.MaxStep, growth >= 4.0 - 1e-9 ? Math.Max(h * growth, planned) : h * growth));
                    p.Damping = 0;
                    p.IslandsStale = true;   // [islands]
                    p.ForceBackwardEuler = true;
                    p.StepsSinceDiscontinuity = 0;
                    p.HNext = p.RestartStep(Options);
                    p.Onward = 0;
                }
                else
                {
                    p.ForceBackwardEuler = false;
                    p.StepsSinceDiscontinuity++;
                    if (p.Zigzag)
                    {
                        // [zikzak] A node far faster than the step (a drain behind a MOSFET's few milliohms) is left swinging by
                        // the trapezoidal rule about its answer, a step up and a step down, and hardly dies: 0.1 mV of it read
                        // as error held the steps after a PWM edge at tens of nanoseconds for hundreds of them. One backward
                        // Euler step ends it, and the error is told from the points after it.
                        p.Zigzag = false;
                        p.Damping = 2;
                        p.ForceBackwardEuler = true;
                        p.StepsSinceDiscontinuity = 0;
                    }
                    // Never below the floor: a step accepted at the minimum because the error could not be met there would
                    // otherwise halve on every step, down to 1e-21 s where the companion models are all round-off.
                    p.HNext = Math.Min(Math.Max(h * growth, Options.MinStep), p.Quiet ? Math.Max(Options.MaxStep, Options.QuietMaxStep) : Options.MaxStep);
                    if (p.Onward > 0 && !forced) p.HNext = Math.Max(p.HNext, p.Onward);   // [rampa]
                    p.Onward = 0;
                    if (p.StepsSinceDiscontinuity <= 2 && !p.Zigzag && !damped && !forced && GoesOnAsBefore(p)) continue;   // [sessiz-kenar]
                    if (p.StepsSinceDiscontinuity != 1 || !p.Zigzag && !damped) AfterShortStep(p);
                    // [perf] a step cut short only to end the call, with the error allowing all the growth there is: the next
                    // call goes on at the step that was planned, not at four times the cut one. (Nor at the cut one where the solver
                    // took its time over it: each call then ended on a shorter step than the last, down to nanoseconds.)
                    if (cut && !hitsBreakpoint && free) p.HNext = Math.Max(p.HNext, planned);
                    if (p.StepsSinceDiscontinuity >= 3) p.HCruise = p.HNext;   // settled: the pace a restart starts from
                }
            }

            p.Time = tEnd;
        }

        /// <summary>The step after the first and the second short one behind a discontinuity.</summary>
        private void AfterShortStep(Part p)
        {
            if (p.StepsSinceDiscontinuity == 1)
            {
                // [kenar-adim] A second short step: the first two go unjudged, and a restart at a hundredth of the pace
                // before it (14 µs, then four times that) went past whatever followed the edge. A coil's current chopped
                // at 1 kHz was 2 % off, a 50 Ω and 10 nF rise of 1.1 µs read 7.6 µs, and the trapezoidal rule's first
                // step from there swung its output 5 % past its level.
                p.ForceBackwardEuler = true;
                p.HNext = Math.Min(p.RestartStep(Options), p.HNext);
            }
            else if (p.StepsSinceDiscontinuity == 2 && Options.ErrorControl)
            {
                // [kenar-tempo] nothing that is integrated is bent by it: on at the pace before the edge, in a step that is judged
                double foreseen = Foreseen(p, out bool dying, out double dead, out double ramp), longest = double.IsPositiveInfinity(foreseen) ? Math.Min(Math.Max(p.Stride(Options), p.HCruise), Options.MaxStep) : p.Stride(Options);
                p.HNext = Math.Max(Options.MinStep, Math.Min(longest, foreseen));
                p.ForceBackwardEuler = dying;
                // [rampa] the backward Euler rule moves a step's charge at the current it ends with: a coil's rising current drew half its
                // rise too much from its supply, up to a twentieth of what the supply gave. So where something slow goes on meanwhile,
                // that step is only as long as what dies away needs, and the trapezoidal rule takes the pace up from there.
                dead = Math.Max(dead, p.HPrev);
                if (dying && ramp * p.HNext > 0.01 && dead < 0.25 * p.HNext) (p.Onward, p.HNext) = (p.HNext, dead);
            }
        }

        /// <summary>
        /// [kenar-adim] The step the curvature of the two short steps after a discontinuity allows: what is integrated goes on
        /// from where it was, so three points of it stand there. What is far quicker than those steps (an input's few
        /// picofarads) is all but there already and dies in one step of the backward Euler rule, however long
        /// (<paramref name="dying"/>); the trapezoidal rule would swing it about its answer. <paramref name="dead"/> is how long that
        /// takes it (s), <paramref name="ramp"/> how fast the rest goes on: the most of itself any of it changes by (1/s).
        /// </summary>
        private double Foreseen(Part p, out bool dying, out double dead, out double ramp)
        {
            dying = false;
            dead = ramp = 0;
            if (!Options.ErrorOnStates || p.Checked is not { } check || p.HPrev2 <= 0) return double.PositiveInfinity;
            double h2 = p.HPrev, h1 = p.HPrev2, euler = double.PositiveInfinity, most = double.PositiveInfinity;
            var u = p.Unknowns;
            for (int c = 0; c < check.Length; c++)
            {
                byte kind = p.Kinds![c];
                if (kind != Integrated && kind != Branch) continue;
                int i = u[check[c]];
                double was = (_xPrev[i] - _xPrev2[i]) / h1, now = (_x[i] - _xPrev[i]) / h2;   // its slopes
                double allowed = Options.ErrorRelTol * Math.Abs(_x[i]) + (kind == Branch ? Options.ErrorAbsTolBranch : Options.ErrorAbsTol);
                if (Math.Abs(now) >= 0.5 * Math.Abs(was)) ramp = Math.Max(ramp, Math.Abs(now) / (Math.Abs(_x[i]) + 100 * (kind == Branch ? Options.ErrorAbsTolBranch : Options.ErrorAbsTol)));
                if (Math.Abs(now - was) * h2 <= (kind == Branch ? Options.CurrentTol : Options.VoltageTol) + 1e-9 * Math.Abs(_x[i])) continue;   // what the iteration leaves
                double half = Math.Abs(now - was) / (h1 + h2);   // x″/2
                if (Math.Abs(now) < 0.5 * Math.Abs(was))
                {
                    dying = true;
                    double rate = now == 0 ? double.PositiveInfinity : (Math.Abs(was / now) - 1) / h2, s = rate * p.Stride(Options);
                    // what it has left to go is x′/rate: within the tolerance of its swing as it stands (who reads the waveform
                    // draws a line to the next point), and what that step leaves of it too little for the trapezoidal rule to swing
                    double left = Math.Abs(now) / rate;
                    if (now == 0 || left <= allowed + Options.ErrorRelTol * Math.Abs(was) * h1 && left / (1 + s) <= 0.1 * allowed)
                    {
                        if (now != 0) dead = Math.Max(dead, (left / (0.1 * allowed) - 1) / rate);
                        continue;
                    }
                }

                // the trapezoidal rule's own order from there: h³·x‴/12, and what dies away has x‴ = x″²/x′
                double second = Math.Sqrt(allowed / half), third = Math.Pow(3 * allowed * Math.Abs(now) / (half * half), 1.0 / 3.0);
                euler = Math.Min(euler, second);
                most = Math.Min(most, Math.Max(second, third));
            }

            return 0.9 * (dying ? euler : most);
        }

        /// <summary>How much of a step's change the backward Euler rule is off by where a slope dies away in it at <paramref name="s"/> per step: (1 − (1 + s)·e⁻ˢ)/s.</summary>
        private static double EulerShare(double s) => s < 1e-3 ? s / 2 : (1 - (1 + s) * Math.Exp(-s)) / s;

        private bool Woke(Part p)
        {
            var u = p.Unknowns;
            for (int i = 0; i < u.Length; i++)
            {
                int k = u[i];
                double change = Math.Abs(_xNew[k] - _x[k]), size = Math.Max(Math.Abs(_xNew[k]), Math.Abs(_x[k]));
                if (change > AnalogOptions.Wakes * ((i < p.NodeCount ? Options.VoltageTol : Options.CurrentTol) + 1e-6 * size)) return true;
            }

            return false;
        }

        /// <summary>
        /// [devre-defteri] After each step a part of the circuit took: its devices, the step's length (s), whether it began at a
        /// break, and whether the trapezoidal rule solved it (false: backward Euler). Parts solved side by side call it side by side.
        /// </summary>
        internal Action<AnalogDevice[], double, bool, bool>? StepTaken;

        /// <summary>[sonen-enerji] Heat (J) a device made in a step beyond its power at the step's end times its length; before that step's <see cref="StepTaken"/>.</summary>
        internal Action<AnalogDevice, double>? HeatAdded;

        /// <summary>
        /// [sonen-enerji] What the backward Euler rule damped away in a step is heat in what the current went through. A MOSFET
        /// empties 100 nF through its 20 mΩ in a few nanoseconds, all of it inside the step of 10 ns that follows its edge: at
        /// that step's end the current is all but over, and the ½·C·V² was nobody's heat (three quarters of what a small valve
        /// on such a MOSFET took from its supply). What carried it is what makes less heat one step later, when it is over: a
        /// load that goes on drawing beside it had no part in it. Where nothing makes less, all that made any share it.
        /// </summary>
        private void ShareDamped(Part p, double damped)
        {
            p.Heating ??= p.Devices.Where(MakesHeatHere).Select(d => (d, ThermalState.Of(d))).ToArray();
            int n = p.Heating.Length;
            if (p.HeatThen.Length != n) (p.HeatThen, p.HeatNow) = (new double[n], new double[n]);
            for (int i = 0; i < n; i++) p.HeatNow[i] = HeatHere(p.Heating[i].Device);
            if (p.Damped > 0) PayDamped(p, true);
            p.Damped = damped;
            (p.HeatThen, p.HeatNow) = (p.HeatNow, p.HeatThen);
        }

        private void PayDamped(Part p, bool followed)
        {
            double joules = p.Damped, all = 0;
            p.Damped = 0;
            if (followed)
                for (int i = 0; i < p.HeatThen.Length; i++) all += Math.Max(0, p.HeatThen[i] - p.HeatNow[i]);
            followed &= all > 0;
            if (!followed)
                foreach (double heat in p.HeatThen) all += heat;
            if (!(all > 0) || double.IsInfinity(all)) return;
            for (int i = 0; i < p.HeatThen.Length; i++)
            {
                double heat = joules / all * (followed ? p.HeatThen[i] - p.HeatNow[i] : p.HeatThen[i]);
                if (!(heat > 0)) continue;
                p.Heating![i].Thermal?.Take(heat);
                HeatAdded?.Invoke(p.Heating[i].Device, heat);
            }
        }

        /// <summary>[sonen-enerji] The parts are about to be laid afresh: what the last step damped is shared without waiting for the next one.</summary>
        private void SettleDamped()
        {
            if (_whole.Damped > 0) PayDamped(_whole, false);
            if (_parts == null) return;
            foreach (var p in _parts)
                if (p.Damped > 0) PayDamped(p, false);
        }

        /// <summary>A resistance of the circuit's own: not a source, nor what turns part of what it takes into work, nor what is told with another's heat.</summary>
        private static bool MakesHeatHere(AnalogDevice d) =>
            d.ReportsHeat && (double.IsNaN(d.TakenNow) || d is Devices.Peltier) && !(d is Devices.VoltageSource || d is Devices.CurrentSource || d is Devices.BenchSupply || d is Devices.Relay || d is Devices.Diode { Die: { } });

        private static double HeatHere(AnalogDevice d)
        {
            double heat = d is Devices.Battery b ? (b.OpenCircuitVoltage - b.Voltage) * b.Current : d.HeatNow;
            return heat > 0 ? heat : 0;
        }

        /// <summary>Every device of the part takes the accepted step; while the parts are being found, each one's reads are told apart.</summary>
        private void AcceptAll(Part p, AcceptContext accept)
        {
            var devices = p.Devices;
            if (_recording != null && ReferenceEquals(p, _whole))
            {
                for (int i = 0; i < devices.Length; i++)
                {
                    _recording.Device = i;
                    accept.Moved = devices[i].Moved;
                    devices[i].Accept(accept);
                    if (devices[i].Failure == FailureMode.Short) devices[i].OpenIfMelted(accept);
                }

                _recording.Device = -1;
                return;
            }

            foreach (var device in devices)
            {
                accept.Moved = device.Moved;
                device.Accept(accept);
                if (device.Failure == FailureMode.Short) device.OpenIfMelted(accept);
            }
        }

        /// <summary>The last operating point's switches, relays and output stages agree with its voltages.</summary>
        internal bool StatesSettled { get; private set; }

        /// <summary>Solves the DC operating point and loads it as the present state.</summary>
        public bool SolveOperatingPoint()
        {
            if (!_initialized) throw new InvalidOperationException("Call Initialize() first.");
            Array.Clear(_x, 0, _size);

            // Devices with discrete state (logic, relays) may change state once the
            // first solution is known; re-solve until the state is self-consistent.
            // A device that takes a voltage from the last solution (what a module draws at its supply) is settled when the next
            // solution is the same.
            StatesSettled = false;
            bool changed = false;
            var before = new double[_nodeCount];
            for (int pass = 0; pass < 20; pass++)
            {
                Array.Copy(_x, before, _nodeCount);
                // [calisma-noktasi] states that keep changing one another are followed as in time, each node held near its last
                // voltage and let go: a buzzer alone goes on changing
                if (!SolveOperatingPointOnce(gradual: pass >= 10 && changed)) return false;
                changed = _accept.ConsumeDiscontinuity();
                foreach (var device in _devices)
                {
                    if (device.ConsumeDiscontinuity()) changed = true;
                }

                if (changed || Moved(before)) continue;
                StatesSettled = true;
                break;
            }

            _whole.ForceBackwardEuler = true;
            _whole.StepsSinceDiscontinuity = 0;
            _whole.Kept = false;   // [sessiz-kenar] what was integrated is not what it was
            _whole.ResumedAfter = 0;
            if (_parts != null)
                foreach (var p in _parts)
                {
                    p.Restart(Options);   // [split] every part starts again from the new state
                    p.Kept = false;
                }
            return true;
        }

        private bool Moved(double[] before)
        {
            for (int i = 0; i < before.Length; i++)
                if (Math.Abs(_x[i] - before[i]) > 1e-6 + 1e-6 * Math.Abs(_x[i])) return true;
            return false;
        }

        private bool SolveOperatingPointOnce(bool gradual)
        {
            _whole.IslandsStale = true;   // [islands] devices may have changed state since the last pass
            double[]? loose = null;
            bool ok = gradual && SolvePseudoTransient() && Refine(ref loose);
            if (!ok) ok = SolveDc(Options.Gmin, 1.0) && Refine(ref loose);

            if (!ok)
            {
                // Pseudo-transient continuation: every node gets a shunt to its previous
                // value that is relaxed away. Robust for saturating amplifiers/regulators.
                FromRest();
                ok = SolvePseudoTransient() && Refine(ref loose);
            }
            if (!ok)
            {
                // Gmin stepping: start heavily damped and relax towards the real circuit.
                FromRest();
                ok = true;
                for (double gmin = 1e-2; gmin >= Options.Gmin * 0.999; gmin *= 0.1)
                {
                    if (!SolveDc(gmin, 1.0))
                    {
                        ok = false;
                        break;
                    }

                    KeepGuess();
                }

                if (ok) ok = SolveDc(Options.Gmin, 1.0) && Refine(ref loose);
            }

            if (!ok)
            {
                // Source stepping: ramp every independent source from zero, each solved from the last one that was found; a step
                // too far (a transistor that comes on within it) is halved, and grows back where the going is easy.
                FromRest();
                double at = 0, step = 0.05;
                for (int tries = 0; tries < 400 && at < 1 && step > 1e-5; tries++)
                {
                    double to = Math.Min(1, at + step);
                    if (SolveDc(Options.Gmin, to))
                    {
                        KeepGuess();
                        at = to;
                        step = Math.Min(0.05, step * 2);
                    }
                    else step *= 0.25;
                }

                ok = at >= 1 && Refine(ref loose);
            }

            if (!ok && loose != null)
            {
                Array.Copy(loose, _x, _size);
                ok = true;
            }

            if (!ok) return _singular != null ? throw _singular : false;

            Array.Copy(_x, _xPrev, _size);
            Array.Copy(_x, _xPrev2, _size);
            _accept.X = _x;
            _accept.Time = Time;
            _accept.Dt = 0.0;
            _accept.IsDc = true;
            _accept.AfterBreak = false;
            _accept.AmbientTempC = Options.AmbientTempC;
            _accept.EnableDamage = false;
            AcceptAll(_whole, _accept);
            _accept.Events.Clear();
            return true;
        }

        /// <summary>
        /// [calisma-noktasi] The operating point found is taken on to where it no longer moves. A step within
        /// <see cref="AnalogOptions.RelTol"/> of its size ended the search: on a 12 V node that is 12 mV, and a transistor a few
        /// millivolts past its threshold then carried five times its current. In time the next steps put that right; an
        /// operating point has no next step, and an AC sweep takes its gains from it. One that keeps moving was none (a guess
        /// thrown to -287 kV, where a thousandth is 287 V): the next way of looking is tried, and it is only given
        /// (<paramref name="loose"/>, the first such) when no way finds better.
        /// </summary>
        private bool Refine(ref double[]? loose)
        {
            var found = new double[_size];
            Array.Copy(_x, found, _size);
            KeepGuess();
            _dcRelTol = 1e-8;
            bool ok = SolveDc(Options.Gmin, 1.0);
            _dcRelTol = double.PositiveInfinity;
            if (!ok) loose ??= found;
            return ok;
        }

        private double _dcRelTol = double.PositiveInfinity;

        /// <summary>[newton-sonum] Another way of looking for the operating point starts with every node and junction at 0 V.</summary>
        private void FromRest()
        {
            Array.Clear(_x, 0, _size);
            foreach (var device in _devices) device.KeepGuess(true);
        }

        private void KeepGuess()
        {
            foreach (var device in _devices) device.KeepGuess(false);
        }

        private bool SolvePseudoTransient()
        {
            var anchor = new double[_size];
            double g = 1.0;
            for (int iteration = 0; iteration < 400; iteration++)
            {
                Array.Copy(_x, anchor, _size);
                if (SolveDc(Options.Gmin, 1.0, g, anchor))
                {
                    KeepGuess();
                    if (g < 1e-12) return SolveDc(Options.Gmin, 1.0);
                    g *= 0.3;
                }
                else
                {
                    Array.Copy(anchor, _x, _size);
                    g *= 8.0;
                    if (g > 1e6) return false;
                }
            }

            return false;
        }

        private bool SolveDc(double gmin, double sourceScale, double shunt = 0.0, double[]? anchor = null)
        {
            var info = new StepInfo(Time, 0.0, true, false, Options.AmbientTempC);
            foreach (var device in _devices) device.BeginStep(info);
            Array.Copy(_x, _xNew, _size);
            ConfigureStamp(_whole, Time, 0.0, true, false, gmin, sourceScale);
            _shunt = shunt;
            _shuntAnchor = anchor;
            bool ok;
            _singular = null;
            try
            {
                ok = Newton(_whole, Options.MaxNewtonIterations * 3, out _);
            }
            catch (AnalogSimulationException ex)
            {
                // [newton-sonum] a guess far off (a junction's current past any conductance beside it) makes the matrix singular
                // too: the next way of looking starts elsewhere. A circuit that has no answer is singular every way.
                _singular = ex;
                ok = false;
            }
            finally
            {
                _shunt = 0.0;
                _shuntAnchor = null;
            }

            if (ok) Array.Copy(_xNew, _x, _size);
            return ok;
        }

        private AnalogSimulationException? _singular;
        private double _shunt;
        private double[]? _shuntAnchor;

        private bool SolveStep(Part p, double time, double h, bool trapezoidal, out int iterations)
        {
            var info = new StepInfo(time, h, false, trapezoidal, Options.AmbientTempC, Options.AveragePwm);
            bool switched = false;
            // [durum-hata] who reads the step's length is noted in a part's first step over time and in the step after every
            // discontinuity (a device changes what it does there, if anywhere); AnalogSimulator.States.cs
            p.Watching = Options.ErrorControl && Options.ErrorOnStates && _recording == null && (p.Checked == null || p.StepsSinceDiscontinuity == 0);
            if (p.Watching) BeginWatched(p, info, ref switched);
            else
            {
                foreach (var device in p.Devices)
                {
                    device.BeginStep(info);
                    if (device.PendingDiscontinuity) switched = true;   // [edges] a level it was told to take at this step's start
                }
            }

            p.StepAtBreak = switched;
            if (switched && Options.ErrorControl)
            {
                // what changed changed at this step's start: a step that starts short has made its break with it, and needs no second one after it
                foreach (var device in p.Devices) device.ConsumeDiscontinuity();
                p.BrokenAtStart = p.StepsSinceDiscontinuity > 0 || h > p.RestartStep(Options) * (1 + 1e-9);
                iterations = 0;
                if (p.BrokenAtStart) return false;
            }

            var u = p.Unknowns;
            for (int i = 0; i < u.Length; i++) _xNew[u[i]] = _x[u[i]];
            ConfigureStamp(p, time, h, false, trapezoidal, Options.Gmin, 1.0);
            return Newton(p, Options.MaxNewtonIterations, out iterations);
        }

        private void ConfigureStamp(Part p, double time, double h, bool isDc, bool trapezoidal, double gmin, double sourceScale)
        {
            var stamp = p.Stamp;
            if (stamp.Looked.Length < _size) Array.Resize(ref stamp.Looked, _size);
            stamp.Mna = p.Mna;
            stamp.Time = time;
            stamp.Dt = h;
            stamp.IsDc = isDc;
            stamp.Trapezoidal = trapezoidal;
            stamp.Gmin = gmin;
            stamp.SourceScale = sourceScale;
            stamp.AmbientTempC = Options.AmbientTempC;
        }

        /// <summary>
        /// [islands] A part of the circuit with no path to ground (a battery and a motor on their own, the side of an
        /// encoder motor or a relay that nothing references) has no potential of its own: with only gmin holding it, its
        /// common level rode on round-off, a millivolt from one solve to the next, and the error control cut the step to
        /// nothing chasing it (a stalled battery-motor drive stuck at 1e-11 s). Each such part gets one reference, at the
        /// node a designer would call its ground ("GND…", then "-"), as strong as its own conductances. One connection to a
        /// part that has no other carries no current, so nothing in it changes but its level, which is now 0 V there.
        /// </summary>
        private void FindIslandTies(Part p)
        {
            p.Ties.Clear();
            foreach (var (nodes, scale) in p.Mna.FloatingIslands(p.NodeCount))
            {
                int best = nodes[0], bestScore = -1;
                foreach (int k in nodes)
                {
                    int score = ReferenceScore(_circuit.NodeNames[p.Unknowns[k] + 1]);
                    if (score > bestScore)
                    {
                        best = k;
                        bestScore = score;
                    }
                }

                p.Ties.Add((best, Math.Max(scale, 1e-3)));
            }
        }

        /// <summary>How much a node's name says it is a reference: "…GND" 4, "…-" / "V-" 3, a cathode, emitter or source 1.</summary>
        private static int ReferenceScore(string name)
        {
            int dot = name.LastIndexOf('.');
            string pin = dot >= 0 ? name.Substring(dot + 1) : name;
            if (pin.StartsWith("GND", StringComparison.OrdinalIgnoreCase) || pin.EndsWith("GND", StringComparison.OrdinalIgnoreCase)) return 4;
            if (pin == "-" || pin == "V-" || pin.Equals("VSS", StringComparison.OrdinalIgnoreCase)) return 3;
            return pin == "K" || pin == "E" || pin == "S" ? 1 : 0;
        }

        /// <summary>[damga-taban] Every device stamps in every iteration and no step ends at its first solve: what the tests hold the quicker way against.</summary>
        internal bool Plain { get; set; }

        private const int DampFrom = 14;
        private const double JunctionWalk = 0.15;   // V: a few thermal voltages, each times the junction's ideality
        private double[] _walked = Array.Empty<double>(), _aimed = Array.Empty<double>();   // each node's last move in a long iteration, and where to

        /// <summary>
        /// [newton-sonum] How much of a long iteration's move to take: half, then a fifth, for one that goes back and forth. But the
        /// junction of a lamp whose wire just melted walks: its current is e times less a twentieth of a volt further down, so every
        /// iteration moves by just that much, and sixty of them, shortened, did not bring it from 1.8 V to nought. A move as long as
        /// the last one and the same way, no longer than a junction's, is such a walk; it is taken four times as long. (A transistor's
        /// square law has walks too, of volts, and lengthened they never end.)
        /// </summary>
        private double Share(Part p, double[] solved, int iteration, bool never, bool isDc)
        {
            if (isDc) return iteration < DampFrom ? 1.0 : iteration < 34 ? 0.5 : 0.2;   // no step is shorter there, and no walk ends in one
            var u = p.Unknowns;
            double along = 0.0, last = 0.0, longest = 0.0, all = 0.0, turned = 0.0;
            for (int i = 0; i < p.NodeCount; i++)
            {
                double move = solved[i] - _xNew[u[i]], was = _walked[u[i]];
                along += move * was;
                last += was * was;
                longest = Math.Max(longest, Math.Abs(move));
                double aim = solved[i] - _aimed[u[i]];
                all += move * move;
                turned += aim * aim;
                _walked[u[i]] = move;
                _aimed[u[i]] = solved[i];
            }

            if (iteration < DampFrom)
            {
                p.Walked = 0;
                return 1.0;
            }

            if (!never && last > 0.0 && longest < JunctionWalk && Math.Abs(along - last) < 0.1 * last)
            {
                p.Walked = iteration;
                return 4.0;
            }

            if (turned < 0.01 * all) return 1.0;   // it is sent to where it was sent before: that is no going back and forth

            int late = iteration - p.Walked;   // after a walk the iteration begins anew
            return late < DampFrom ? 1.0 : late < 34 ? 0.5 : 0.2;
        }

        /// <summary>
        /// [kacak-siga] What a loose group of wires has to its surroundings. A battery behind a blocked diode is held by a
        /// picoampere, and what holds it together conducts as C/h: in a microsecond's step fifteen orders more, so its level came
        /// out of round-off, the error control cut the step for it, and the shorter step made it worse until none was left. The
        /// stray capacitance every wire has grows with C/h too and keeps the level. A group once found keeps it: had in the short
        /// steps and not in the long ones, it put a coil's last nanoamperes at -5000 V in every other.
        /// </summary>
        private const double StrayFarad = 10e-12;

        /// <summary>[kacak-siga] Gives the groups the matrix just solved hardly holds their stray capacitance; whether there was one.</summary>
        private bool HoldLoose(Part p, double dt)
        {
            bool any = false;
            foreach (int node in p.Mna.LooseIslands(p.NodeCount))
            {
                if (p.Strays.Contains(node)) continue;
                p.Strays.Add(node);
                HoldLevel(p, node, StrayFarad / dt);
                any = true;
            }

            return any;
        }

        /// <summary>[kacak-siga] A capacitance to ground at a node, over a step: a conductance back to where the node was.</summary>
        private void HoldLevel(Part p, int node, double g)
        {
            p.Mna.AddOwn(node, node, g);
            p.Mna.AddOwnRhs(node, g * _x[p.Unknowns[node]]);
        }

        /// <summary>Newton-Raphson on the part's unknowns of the iterate held in <c>_xNew</c>.</summary>
        private bool Newton(Part p, int maxIterations, out int iterations)
        {
            var scratch = p.Scratch;
            var mna = p.Mna;
            var stamp = p.Stamp;
            var u = p.Unknowns;
            int size = u.Length, nodes = p.NodeCount;

            for (iterations = 1; iterations <= maxIterations; iterations++)
            {
                stamp.X = _xNew;
                stamp.LimitingApplied = false;
                StampAll(p, stamp, iterations > 1);
                if (p.IslandsStale)
                {
                    FindIslandTies(p);
                    p.IslandsStale = false;
                }

                foreach (var (node, g) in p.Ties) mna.AddOwn(node, node, g);
                if (p.HoldAll)
                    for (int node = 0; node < nodes; node++) HoldLevel(p, node, StrayFarad / stamp.Dt);
                else if (!stamp.IsDc)
                    foreach (int node in p.Strays) HoldLevel(p, node, StrayFarad / stamp.Dt);
                mna.AddDiagonal(nodes, stamp.Gmin);
                if (_shunt > 0.0 && _shuntAnchor != null)
                {
                    mna.AddDiagonal(nodes, _shunt);
                    for (int n = 0; n < nodes; n++) mna.AddOwnRhs(n, _shunt * _shuntAnchor[u[n]]);
                }

                if (!mna.Solve(scratch, out int singular))
                {
                    // Floating islands (parts whose pins go nowhere) have no DC reference.
                    // Tie every node to ground through a growing shunt before giving up;
                    // a genuine loop of voltage sources stays singular and is reported.
                    bool solved = false;
                    for (double shunt = 1e-9; shunt <= 1e-3 && !solved; shunt *= 1000.0)
                    {
                        mna.AddDiagonal(nodes, shunt);
                        solved = mna.Solve(scratch, out singular);
                    }

                    if (!solved)
                    {
                        // [uzak-tahmin] a guess far off (a Zener diode in a long step, its current past any conductance beside it), not the
                        // circuit: it had an answer where the step began. A shorter step stays near that one.
                        if (!stamp.IsDc && iterations > 1 && !(p.HoldAll && stamp.Dt <= Options.MinStep * 1.0001)) return false;
                        throw new AnalogSimulationException(DescribeSingular(p, singular));
                    }

                    if (!_floatingReported && !p.FloatingReported)
                    {
                        // [split] said once per part, so parts solved side by side decide it alone (deterministic)
                        p.FloatingReported = true;
                        if (ReferenceEquals(p, _whole)) _floatingReported = true;
                        p.Events.Add(new AnalogEvent(stamp.Time, "solver", AnalogEventKind.Warning, EventCodes.CircuitFloating,
                            "Devrede referanssız (boşta) kısımlar var; toprağa yüksek dirençle bağlanarak çözüldü.",
                            "Parts of the circuit have no reference (they float); they were solved tied to ground through a high resistance."));
                    }
                }

                if (iterations == 1 && !stamp.IsDc && mna.LostDigits && HoldLoose(p, stamp.Dt) && !mna.Solve(scratch, out singular))
                    throw new AnalogSimulationException(DescribeSingular(p, singular));

                bool converged = !stamp.LimitingApplied;
                bool nonlinear = p.HasNonlinear || stamp.IsDc;   // a converter's operating point is, its steps over time are not
                bool first = iterations == 1 && converged && nonlinear && !stamp.IsDc && !Plain && _recording == null && LooksHeld(p, stamp, scratch);
                if (converged && nonlinear)
                {
                    double relTol = Math.Min(Options.RelTol, stamp.IsDc ? _dcRelTol : double.PositiveInfinity), voltageTol = Options.VoltageTol, currentTol = Options.CurrentTol;
                    for (int i = 0; i < size; i++)
                    {
                        double a = scratch[i], b = _xNew[u[i]];
                        double tol = relTol * Math.Max(Math.Abs(a), Math.Abs(b)) +
                                     (i < nodes ? voltageTol : currentTol);
                        if (Math.Abs(a - b) > tol)
                        {
                            converged = false;
                            break;
                        }
                    }
                }

                // [newton-sonum] An iteration that has gone on this long goes back and forth between two guesses (a MOSFET
                // conducting backwards beside its body diode: -3.2 V, 620 V, -3.2 V, ...): shorter steps end it. What is
                // accepted is judged by the whole step, so the answer is the same.
                double part = converged || iterations < DampFrom - 1 ? 1.0 : Share(p, scratch, iterations, stamp.LimitingApplied, stamp.IsDc);
                if (part == 1.0) for (int i = 0; i < size; i++) _xNew[u[i]] = scratch[i];
                else for (int i = 0; i < size; i++) _xNew[u[i]] += part * (scratch[i] - _xNew[u[i]]);
                if (!nonlinear) return true;
                if (converged && iterations > 1) return true;
                if (first && StampsHold(p, stamp)) return true;
            }

            iterations = maxIterations;
            return false;
        }

        /// <summary>[ilk-tur] How much of the iteration's own tolerance what the devices look at may move for the first solve to stand.</summary>
        private const double FirstPassShare = 0.05;

        /// <summary>
        /// [ilk-tur] Whether the step's first solve is its answer: what the devices looked at while they stamped is where it was,
        /// within a twentieth of what an iteration is held to. The rest of the circuit is linear, and one solve is exact for it
        /// however far it moved; what is left out at a junction goes with the square of its own movement. A second solve only
        /// said so again, at every step of a circuit whose motors and pins moved while its lamps and regulators stood. A diode
        /// and a regulator are not judged by this but by themselves (<see cref="StampsHold"/>).
        /// </summary>
        private bool LooksHeld(Part p, StampContext stamp, double[] solved)
        {
            var u = p.Unknowns;
            if (p.LookedAt == null || stamp.LookedMore)
            {
                stamp.LookedMore = false;
                var at = new List<int>();
                for (int i = 0; i < u.Length; i++)
                    if (stamp.Looked[u[i]]) at.Add(i);
                p.LookedAt = at.ToArray();
            }

            foreach (int i in p.LookedAt)
            {
                double a = solved[i], b = _xNew[u[i]];
                double tol = Options.RelTol * Math.Max(Math.Abs(a), Math.Abs(b)) + (i < p.NodeCount ? Options.VoltageTol : Options.CurrentTol);
                if (!(Math.Abs(a - b) <= FirstPassShare * tol)) return false;
            }

            return true;
        }

        /// <summary>
        /// [ilk-tur] Whether the devices that can tell (<see cref="AnalogDevice.TellsIfHeld"/>) find their stamps true at the
        /// solution just taken: a blocked diode's node may go anywhere, and a regulator's input while it regulates.
        /// </summary>
        private bool StampsHold(Part p, StampContext stamp)
        {
            var reads = p.ReadsIterate!;
            p.Askable ??= p.Devices.Where((d, i) => reads[i] != 0 && d.TellsIfHeld).ToArray();
            double relative = FirstPassShare * Options.RelTol, volts = FirstPassShare * Options.VoltageTol, amperes = FirstPassShare * Options.CurrentTol;
            foreach (var d in p.Askable)
            {
                stamp.Moved = d.Moved;
                if (!d.Held(stamp, relative, volts, amperes)) return false;
            }

            return true;
        }

        /// <summary>
        /// Every device of the part stamps, into a cleared matrix; while the parts are being found, each one's touches are told
        /// apart.
        /// <para>
        /// [damga-taban] A device whose stamp does not read the solution (a wire, a resistor, a pin, a capacitor) stamps the same
        /// in every iteration of a step: what these gave in the first one is kept, and the next ones
        /// (<paramref name="again"/>) start from it, only the devices that look stamping anew. Nobody declares it: the first
        /// read tells, and from then on that device is one of those that look.
        /// </para>
        /// </summary>
        private void StampAll(Part p, StampContext stamp, bool again)
        {
            var devices = p.Devices;
            var mna = stamp.Mna;
            if (!again) p.BaseKept = false;
            if (again && p.BaseKept) mna.BackToBase();
            else mna.Clear();
            if (_recording != null && ReferenceEquals(p, _whole))
            {
                for (int i = 0; i < devices.Length; i++)
                {
                    _recording.Device = i;
                    stamp.Moved = devices[i].Moved;
                    devices[i].Stamp(stamp);
                }

                _recording.Device = -1;
                return;
            }

            if (p.Watching)
            {
                StampWatched(p, stamp);   // [durum-hata]
                return;
            }

            if (Plain)
            {
                foreach (var device in devices)
                {
                    stamp.Moved = device.Moved;
                    device.Stamp(stamp);
                }

                return;
            }

            var reads = p.ReadsIterate;
            if (reads == null || reads.Length != devices.Length)
            {
                p.ReadsIterate = reads = new byte[devices.Length];
                p.Askable = null;
                p.BaseKept = false;
            }

            if (!p.BaseKept)
            {
                bool learned = false;
                for (int i = 0; i < devices.Length; i++)
                {
                    if (reads[i] != 0) continue;
                    var device = devices[i];
                    stamp.IterateRead = false;
                    stamp.Marking = !device.TellsIfHeld;
                    stamp.Moved = device.Moved;
                    device.Stamp(stamp);
                    if (!stamp.IterateRead) continue;
                    reads[i] = 2;   // it has stamped already in this iteration
                    learned = true;
                }

                if (learned) p.Askable = null;
                else
                {
                    mna.KeepBase();
                    p.BaseKept = true;
                }
            }

            for (int i = 0; i < devices.Length; i++)
            {
                if (reads[i] == 0) continue;
                if (reads[i] == 2)
                {
                    reads[i] = 1;
                    continue;
                }

                stamp.Moved = devices[i].Moved;
                stamp.Marking = !devices[i].TellsIfHeld;
                devices[i].Stamp(stamp);
            }

            stamp.Marking = false;
        }

        /// <summary>
        /// Worst ratio of the estimated local truncation error to the allowed error over
        /// the part's node voltages. Trapezoidal: LTE ≈ h³·x‴/12 from the third divided difference
        /// of the last four points; backward Euler: LTE ≈ h²·x″/2 from the second. Above 1 the step is too coarse.
        /// </summary>
        private double EstimateErrorRatio(Part p, double h, bool trapezoidal)
        {
            // [cinlama] What a step gets wrong on the way to a level dies out with it; in a swing it is phase, and adds up: at
            // 5·10⁻³ a step a ringing tank was followed in 16 steps a period and rang 1.3 % too slow. Where the third derivative
            // pulls against the slope (x‴ = −ω²·x′) the error is held four times closer: 25 steps a period, 0.7 %.
            const double Ringing = 4;
            double worst = 0.0;
            p.WorstLte = 0;
            p.WorstAt = -1;
            p.WorstFollows = false;
            p.Zigzag = false;
            bool zigzag = false;
            double relTol = Options.ErrorRelTol, absTol = Options.ErrorAbsTol, absBranch = Options.ErrorAbsTolBranch;
            double h1 = p.HPrev, h2 = p.HPrev2;
            bool third = trapezoidal && h2 > 0.0 && p.StepsSinceDiscontinuity >= 3;
            // [kenar-adim] two steps after a discontinuity the oldest point is the one before it: what is integrated went on
            // from there, and has its third difference already
            bool early = trapezoidal && h2 > 0.0 && p.StepsSinceDiscontinuity == 2;
            p.WorstCubic = third;
            var u = p.Unknowns;
            // [durum-hata] every node, each held by its kind once that is known, and the branches something integrates
            var check = Options.ErrorOnStates ? p.Checked : null;
            var kinds = p.Kinds;
            double absFollowing = Options.ErrorAbsTolFollowing;
            int count = check?.Length ?? p.NodeCount;
            for (int c = 0; c < count; c++)
            {
                int j = check != null ? check[c] : c;
                int i = u[j];
                double xn = _xNew[i], x0 = _x[i], x1 = _xPrev[i];
                double d1a = (xn - x0) / h, d1b = (x0 - x1) / h1;
                double d2a = (d1a - d1b) / (h + h1);
                double lte;
                bool swings = false, cubic = third;
                if (early && kinds != null && (kinds[c] == Integrated || kinds[c] == Branch))
                {
                    double d1c = (x1 - _xPrev2[i]) / h2;
                    double d3 = (d2a - (d1b - d1c) / (h1 + h2)) / (h + h1 + h2);
                    double second = h * h * Math.Abs(d2a);
                    lte = 0.5 * h * h * h * Math.Abs(d3);
                    cubic = lte < second;
                    if (!cubic) lte = second;
                }
                else if (!trapezoidal && p.StepsSinceDiscontinuity == 2)
                {
                    lte = h * h * Math.Abs(d2a);
                    double before = (x1 - _xPrev2[i]) / h2;   // [kenar-adim] what dies in this step is as far off as its rate says
                    if (Math.Abs(d1b) < 0.5 * Math.Abs(before))
                        lte = Math.Min(lte, d1b == 0 ? 0 : EulerShare((Math.Abs(before / d1b) - 1) * h / h1) * Math.Abs(xn - x0));
                }
                else if (third)
                {
                    double d1c = (x1 - _xPrev2[i]) / h2;
                    double d2b = (d1b - d1c) / (h1 + h2);
                    double d3 = (d2a - d2b) / (h + h1 + h2);
                    lte = 0.5 * h * h * h * Math.Abs(d3);
                    // up, down, up by like amounts: the rule's own zigzag, not the circuit's
                    double s1 = xn - x0, s2 = x0 - x1, s3 = x1 - _xPrev2[i];
                    swings = s1 * s2 < 0 && s2 * s3 < 0 && Math.Abs(s1 + s2) < 0.5 * Math.Abs(s2) && Math.Abs(s3 + s2) < 0.5 * Math.Abs(s2);
                    if (d3 * d1b < 0 && !swings) lte *= Ringing;
                    // [kenar-adim] the oldest slope is still the edge's: gone since, it is no bend of the waveform now
                    if (p.StepsSinceDiscontinuity == 3) lte = Math.Min(lte, h * h * Math.Abs(d2a));
                }
                else
                {
                    lte = h * h * Math.Abs(d2a);
                }

                double floor = check == null || kinds == null ? absTol : kinds[c] == Integrated ? absTol : kinds[c] == Branch ? absBranch : absFollowing;
                double allowed = relTol * Math.Max(Math.Abs(xn), Math.Abs(x0)) + floor;
                double ratio = lte / allowed;
                if (ratio > worst)
                {
                    worst = ratio;
                    p.WorstLte = lte;
                    p.WorstAt = i;
                    p.WorstFollows = check != null && kinds != null && kinds[c] == Following;
                    p.WorstCubic = cubic;
                    zigzag = swings;
                }
            }

            p.Zigzag = zigzag && worst > 0.1;
            return worst;
        }

        private static double NextBreakpoint(Part p, double time)
        {
            double next = double.PositiveInfinity;
            foreach (var device in p.Devices)
            {
                double candidate = device.NextBreakpoint(time);
                if (candidate < next) next = candidate;
            }

            return next;
        }

        private void PublishSignals()
        {
            _unpublished = false;
            for (int n = 1; n <= _nodeCount; n++)
            {
                _signals.Set(_netSlots[n], _x[n - 1]);
            }

            _signalKeys.Rewind();
            foreach (var device in _devices) device.Report(this);
        }

        private string DescribeSingular(Part p, int index)
        {
            if (index >= 0 && index < p.NodeCount)
            {
                return $"Devre matrisi '{_circuit.NodeNames[p.Unknowns[index] + 1]}' düğümünde tekil (çözülemiyor).";
            }

            int unknown = index >= 0 && index < p.Unknowns.Length ? p.Unknowns[index] : -1;
            foreach (var device in p.Devices)
            {
                if (device.BranchBase >= 0 && unknown >= device.BranchBase && unknown < device.BranchBase + device.BranchCount)
                {
                    return $"Devre matrisi '{device.Id}' parçasında tekil (çözülemiyor); " +
                           "büyük olasılıkla gerilim kaynakları ya da bobinler bir döngü oluşturuyor.";
                }
            }

            return "Devre matrisi tekil (çözülemiyor).";
        }
    }
}
