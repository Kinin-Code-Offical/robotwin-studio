using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Analog;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>
    /// [fmi] An FMU in the circuit, co-simulated with it: each of its inputs reads a pin's voltage (against the block's
    /// reference pin), each output drives a pin as a source behind a small resistance. The circuit and the FMU meet at
    /// communication points (every <see cref="CommunicationStep"/>, also a breakpoint of the circuit's solver): the inputs
    /// the circuit has reached go in, <c>fmi2DoStep</c> runs the FMU's own solver over the interval, and the outputs it
    /// gives drive the circuit until the next point (a zero-order hold, as co-simulation masters do). FMI 2.0 and [fmi3] 3.0
    /// FMUs alike (<see cref="FmuInstance.Open"/>).
    /// </summary>
    public sealed class FmuBlock : AnalogDevice, IDisposable
    {
        /// <summary>[split] Native FMU code is solved one at a time (an FMU may keep state outside its instance).</summary>
        protected internal override bool RunsBesideOthers => false;

        private readonly IFmuInstance _fmu;
        private readonly int _reference;
        private readonly List<(FmuVariable Var, int Node)> _inputs;
        private readonly List<(FmuVariable Var, int Node)> _outputs;
        private readonly double[] _drive;
        private readonly IReadOnlyDictionary<string, double> _parameters;
        private bool _started;
        private Told? _refused;   // [fmu-saglam] why it did not start, said at the first step
        private double _step;

        public FmuBlock(string id, IFmuInstance fmu, int reference, IEnumerable<(FmuVariable Var, int Node)> inputs,
            IEnumerable<(FmuVariable Var, int Node)> outputs, IReadOnlyDictionary<string, double>? parameters = null)
            : base(id)
        {
            _fmu = fmu;
            _reference = reference;
            _inputs = inputs.ToList();
            _outputs = outputs.ToList();
            _drive = new double[_outputs.Count];
            _parameters = parameters ?? new Dictionary<string, double>();
            CommunicationStep = fmu.Description.DefaultStep is double s && s > 0 ? s : 1e-3;
        }

        /// <summary>Time between communication points, s.</summary>
        public double CommunicationStep
        {
            get => _step;
            set => _step = Checked(Id, value);
        }

        /// <summary>[fmu-saglam] A step the clock can take; one of 1e-300 s stepped for ever at one instant.</summary>
        internal static double Checked(string id, double step) =>
            step >= FmuDescription.ShortestStep && !double.IsInfinity(step) ? step
                : throw new ToldException($"{id}: FMU'nun iletişim adımı en az 1 ns olmalı ({step.ToString("R", CultureInfo.InvariantCulture)} s verildi).",
                    $"{id}: the FMU's communication step must be 1 ns or more ({step.ToString("R", CultureInfo.InvariantCulture)} s was given).");

        /// <summary>The resistance each output drives its pin through, Ω.</summary>
        public double OutputResistance { get; set; } = 1.0;

        public IFmuInstance Instance => _fmu;

        /// <summary>The value each output drives now (what the FMU gave at the last communication point).</summary>
        public IReadOnlyList<double> Drive => _drive;

        private void Start(double time, Func<int, double> volts)
        {
            var start = new Dictionary<string, double>(_parameters);
            foreach (var (v, node) in _inputs) start[v.Name] = volts(node) - volts(_reference);
            _started = true;
            try
            {
                _fmu.Initialise(time, start);
                for (int k = 0; k < _outputs.Count; k++) _drive[k] = Output(k);
            }
            catch (Exception ex) when (Stops(ex))
            {
                Array.Clear(_drive, 0, _drive.Length);
                _refused = Told.Of(ex);
            }
        }

        /// <summary>[fmu-saglam] What an FMU may answer a call with: that it cannot go on. It is that FMU's end, not the run's.</summary>
        private static bool Stops(Exception ex) => ex is InvalidOperationException || ex is ArgumentException || ex is InvalidDataException || ex is IOException;

        /// <summary>The value the FMU gives an output now; one that is no number would make every voltage of the circuit none.</summary>
        private double Output(int k)
        {
            var v = _outputs[k].Var;
            double y = _fmu.Get(v);
            return !double.IsNaN(y) && !double.IsInfinity(y) ? y
                : throw new ToldException($"'{v.Name}' çıkışının değeri sayı değil ({y.ToString(CultureInfo.InvariantCulture)})", $"its output '{v.Name}' is not a number ({y.ToString(CultureInfo.InvariantCulture)})");
        }

        private void Stop(Told why, bool crashed, AcceptContext ctx)
        {
            Array.Clear(_drive, 0, _drive.Length);
            if (crashed)
                Fail(FailureMode.Open, EventCodes.FmuCrashed, Id + ": FMU'nun süreci çöktü, FMU durdu (" + why.Turkish + ")", Id + ": the FMU's process crashed and the FMU stopped (" + why.English + ")", ctx);
            else Fail(FailureMode.Open, EventCodes.FmuFailed, Id + ": FMU durdu: " + why.Turkish, Id + ": the FMU stopped: " + why.English, ctx);
            ctx.RequestDiscontinuity();
        }

        public override void Stamp(StampContext ctx)
        {
            if (!_started) Start(ctx.Time, ctx.V);
            double g = IsFailed || _refused != null ? 1e-12 : 1.0 / OutputResistance;   // stopped: its outputs let go
            for (int k = 0; k < _outputs.Count; k++)
            {
                int node = _outputs[k].Node;
                ctx.AddConductance(node, _reference, g);
                ctx.AddCurrent(_reference, node, g * _drive[k]);
            }

            foreach (var (_, node) in _inputs) ctx.AddConductance(node, _reference, 1e-12);   // an input reads, it does not load
        }

        public override void Accept(AcceptContext ctx)
        {
            if (ctx.IsDc || !_started || IsFailed) return;
            if (_refused is { } why)
            {
                Stop(why, false, ctx);
                return;
            }

            // At each communication point the circuit has reached (its breakpoints land on them), one whole step: the
            // circuit's own steps in between exchange nothing, so the outputs change, and the circuit restarts, only there.
            while (ctx.Time - _fmu.Time >= CommunicationStep * (1 - 1e-9))
            {
                double h = CommunicationStep;
                bool changed = false;
                try
                {
                    foreach (var (v, node) in _inputs) _fmu.Set(v, ctx.V(node) - ctx.V(_reference));
                    _fmu.Step(h);
                    for (int k = 0; k < _outputs.Count; k++)
                    {
                        double y = Output(k);
                        changed |= Math.Abs(y - _drive[k]) > 1e-12;
                        _drive[k] = y;
                    }
                }
                catch (Exception ex) when (Stops(ex))
                {
                    // [e-ayri-surec] its process died, or [fmu-saglam] it says it cannot go on: this FMU stops, the simulation goes on
                    Stop(Told.Of(ex), ex is FmuSandboxCrashedException, ctx);
                    return;
                }

                if (changed) ctx.RequestDiscontinuity();
            }
        }

        public override double NextBreakpoint(double time)
        {
            if (!_started || IsFailed || _refused != null) return double.PositiveInfinity;
            double next = _fmu.Time + CommunicationStep;
            return next > time + 1e-12 ? next : double.PositiveInfinity;
        }

        public void Dispose() => _fmu.Dispose();
    }
}
