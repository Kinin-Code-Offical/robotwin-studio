using System;
using System.Globalization;
using System.Linq;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>[fmi-me] What our integrator needs of a model-exchange FMU, whatever its FMI version.</summary>
    internal interface IModelExchangeModel
    {
        string Name { get; }

        /// <summary>The model needs a completed-integrator-step call after every accepted step.</summary>
        bool NeedsCompletedIntegratorStep { get; }

        void SetTime(double time);

        void SetStates(double[] x);

        void GetStates(double[] x);

        void GetDerivatives(double[] dx);

        void GetIndicators(double[] z);

        /// <summary>The states' nominal values; false when the FMU does not give them.</summary>
        bool GetNominals(double[] nominal);

        void EnterEventMode();

        void EnterContinuousTimeMode();

        /// <summary>One round of event mode's iteration (fmi2NewDiscreteStates, fmi3UpdateDiscreteStates).</summary>
        (bool NeedsMore, bool Terminate, bool NextEventDefined, double NextEvent) UpdateDiscreteStates();

        (bool EnterEventMode, bool Terminate) CompletedIntegratorStep();
    }

    /// <summary>
    /// [fmi-me] A model-exchange FMU solved by our own integrator, for FMI 2.0 and 3.0 alike: the FMU gives its states'
    /// derivatives and its event indicators, an adaptive Dormand–Prince 5(4) method integrates the states (relative and
    /// absolute tolerances scaled by the states' nominal values). Time events (the FMU's next event time), state events
    /// (an event indicator changing sign, located by bisection to a picosecond) and step events (completed integrator
    /// step) are handled as the standard asks: event mode, the discrete states iterated until they settle, continuous-time
    /// mode again. Inputs hold over a communication step, as with a co-simulation FMU.
    /// </summary>
    internal sealed class ModelExchangeSolver
    {
        private readonly IModelExchangeModel _m;
        private double[] _x = Array.Empty<double>(), _z = Array.Empty<double>(), _nominal = Array.Empty<double>();
        private double _nextEvent = double.PositiveInfinity, _h;

        public ModelExchangeSolver(IModelExchangeModel model) => _m = model;

        public double RelativeTolerance { get; set; } = 1e-6;

        public double AbsoluteTolerance { get; set; } = 1e-8;

        public long IntegratorSteps { get; private set; }

        public long RejectedSteps { get; private set; }

        public long StateEvents { get; private set; }

        public long TimeEvents { get; private set; }

        public double[] States => (double[])_x.Clone();

        /// <summary>After initialisation (the model is in event mode): the first event iteration, continuous-time mode, the states read.</summary>
        public void Start(int states, int indicators)
        {
            if (states < 0 || states > MostStates || indicators < 0 || indicators > MostStates)   // [fmu-saglam] FMI 3.0's binary counts them itself
                throw Told.Invalid($"{_m.Name}: FMU'nun durum ya da olay göstergesi sayısı olamaz ({states}, {indicators}).", $"{_m.Name}: the FMU cannot have so many states or event indicators ({states}, {indicators}).");
            _x = new double[states];
            _z = new double[indicators];
            _nominal = Enumerable.Repeat(1.0, states).ToArray();
            EventIteration();
            _m.EnterContinuousTimeMode();
            ReadStates();
            if (states > 0 && _m.GetNominals(_nominal))
                for (int i = 0; i < states; i++) _nominal[i] = Math.Abs(_nominal[i]) > 0 ? Math.Abs(_nominal[i]) : 1;
            _h = 0;
        }

        private void ReadStates()
        {
            if (_x.Length > 0) _m.GetStates(_x);
            if (_z.Length > 0) _m.GetIndicators(_z);
        }

        /// <summary>Event mode's iteration: new discrete states until the model needs none; the next time event it names.</summary>
        private void EventIteration()
        {
            (bool NeedsMore, bool Terminate, bool NextEventDefined, double NextEvent) info = (true, false, false, 0);
            for (int k = 0; info.NeedsMore; k++)
            {
                if (k >= 1000) throw new InvalidOperationException($"{_m.Name}: olay yinelemesi durulmadı (1000 kez).");
                info = _m.UpdateDiscreteStates();
                if (info.Terminate) throw Told.Invalid($"{_m.Name}: FMU benzetimin bitmesini istedi.", $"{_m.Name}: the FMU asked for the simulation to end.");
            }

            _nextEvent = info.NextEventDefined ? info.NextEvent : double.PositiveInfinity;
            if (double.IsNaN(_nextEvent)) throw Told.Invalid($"{_m.Name}: FMU'nun bildirdiği olay zamanı sayı değil.", $"{_m.Name}: the time of the next event the FMU gave is not a number.");
        }

        private static string Said(double t) => t.ToString("0.######", CultureInfo.InvariantCulture);

        private const int MostStates = 1_000_000;

        /// <summary>The most events in a row that leave the time where it is.</summary>
        private const int MostEventsAtOnce = 1000;

        /// <summary>An event at <paramref name="time"/> with the states <paramref name="x"/>: event mode, iteration, back to continuous time.</summary>
        private void HandleEvent(double time, double[] x)
        {
            _m.SetTime(time);
            if (x.Length > 0) _m.SetStates(x);
            _m.EnterEventMode();
            EventIteration();
            _m.EnterContinuousTimeMode();
            ReadStates();   // the event may have reset them (a bounce)
        }

        private double[] Derivatives(double t, double[] x)
        {
            var dx = new double[x.Length];
            _m.SetTime(t);
            if (x.Length == 0) return dx;
            _m.SetStates(x);
            _m.GetDerivatives(dx);
            return dx;
        }

        private double[] Indicators(double t, double[] x)
        {
            var z = new double[_z.Length];
            _m.SetTime(t);
            if (x.Length > 0) _m.SetStates(x);
            if (z.Length > 0) _m.GetIndicators(z);
            return z;
        }

        // Dormand–Prince 5(4): the stages' times, coefficients, the 5th-order weights and the error weights (5th − 4th).
        private static readonly double[] C = { 0, 1.0 / 5, 3.0 / 10, 4.0 / 5, 8.0 / 9, 1, 1 };
        private static readonly double[][] A =
        {
            new double[0],
            new[] { 1.0 / 5 },
            new[] { 3.0 / 40, 9.0 / 40 },
            new[] { 44.0 / 45, -56.0 / 15, 32.0 / 9 },
            new[] { 19372.0 / 6561, -25360.0 / 2187, 64448.0 / 6561, -212.0 / 729 },
            new[] { 9017.0 / 3168, -355.0 / 33, 46732.0 / 5247, 49.0 / 176, -5103.0 / 18656 },
            new[] { 35.0 / 384, 0, 500.0 / 1113, 125.0 / 192, -2187.0 / 6784, 11.0 / 84 }
        };
        private static readonly double[] E = { 71.0 / 57600, 0, -71.0 / 16695, 71.0 / 1920, -17253.0 / 339200, 22.0 / 525, -1.0 / 40 };

        /// <summary>One Dormand–Prince step: the 5th-order solution at t + h and the error's norm (≤ 1 is within tolerance).</summary>
        private double[] TryStep(double t, double[] x, double h, out double error)
        {
            int n = x.Length;
            var k = new double[7][];
            var y = new double[n];
            for (int s = 0; s < 7; s++)
            {
                for (int i = 0; i < n; i++)
                {
                    double sum = x[i];
                    for (int j = 0; j < s; j++) sum += h * A[s][j] * k[j][i];
                    y[i] = sum;
                }

                k[s] = Derivatives(t + C[s] * h, y);
            }

            // y is now the 5th-order solution (the last stage is evaluated at it)
            double norm = 0;
            for (int i = 0; i < n; i++)
            {
                double err = 0;
                for (int s = 0; s < 7; s++) err += h * E[s] * k[s][i];
                double scale = AbsoluteTolerance * _nominal[i] + RelativeTolerance * Math.Max(Math.Abs(x[i]), Math.Abs(y[i]));
                norm += (err / scale) * (err / scale);
            }

            error = n > 0 ? Math.Sqrt(norm / n) : 0;
            return (double[])y.Clone();
        }

        private static bool Crossed(double before, double after) => (before > 0) != (after > 0);

        /// <summary>Integrates the states from <paramref name="start"/> to <paramref name="end"/>, handling the events on the way.</summary>
        public void IntegrateTo(double start, double end)
        {
            double t = start;
            int guard = 0, still = 0;
            while (t < end - 1e-15 * Math.Max(1, Math.Abs(end)))
            {
                if (++guard > 10_000_000) throw new InvalidOperationException($"{_m.Name}: tümleyici ilerlemiyor.");
                double target = Math.Min(end, _nextEvent);
                double span = target - t;
                if (span <= 0)
                {
                    // a time event now
                    if (++still > MostEventsAtOnce)   // [fmu-saglam] an FMU whose next event is never later
                        throw Told.Invalid($"{_m.Name}: FMU'nun olay zamanı ilerlemiyor ({Said(t)} s).", $"{_m.Name}: the time of the FMU's next event does not advance ({Said(t)} s).");
                    TimeEvents++;
                    HandleEvent(t, _x);
                    continue;
                }

                still = 0;
                double h = _h > 0 ? Math.Min(_h, span) : Math.Min(span, Math.Max(1e-6, span / 10));
                double[] xNew;
                double error;
                while (true)
                {
                    xNew = TryStep(t, _x, h, out error);
                    if (error <= 1) break;
                    // [fmu-saglam] a derivative that is no number may lie past the end of a model's range: a shorter step stays
                    // inside it. It made the step no number either, and the search for one had no end.
                    bool none = double.IsNaN(error) || double.IsInfinity(error);
                    if (h < 1e-13 * Math.Max(1, Math.Abs(t)))
                    {
                        if (!none) break;
                        throw Told.Invalid($"{_m.Name}: tümleme {Said(t)} s'de durdu, FMU'nun verdiği türev sayı değil.", $"{_m.Name}: the integration stopped at {Said(t)} s, a derivative the FMU gave is not a number.");
                    }

                    RejectedSteps++;
                    h *= none ? 0.2 : Math.Max(0.2, 0.9 * Math.Pow(error, -0.2));
                }

                double tNew = t + h;
                if (span - h < 1e-12 * Math.Max(1, Math.Abs(target))) tNew = target;   // land on the target, not a hair before it
                IntegratorSteps++;
                double grow = error > 0 ? Math.Min(5, Math.Max(0.2, 0.9 * Math.Pow(error, -0.2))) : 5;
                if (tNew < target) _h = h * grow;   // a step cut short by the target says nothing about the next one

                var zNew = Indicators(tNew, xNew);
                int crossed = -1;
                for (int i = 0; i < zNew.Length; i++)
                    if (Crossed(_z[i], zNew[i])) crossed = i;
                if (crossed >= 0)
                {
                    // a state event inside the step: bisect to it, then take the state just past it
                    double lo = t, hi = tNew;
                    double[] xHi = xNew;
                    for (int it = 0; it < 60 && hi - lo > 1e-12 * Math.Max(1, Math.Abs(hi)); it++)
                    {
                        double mid = 0.5 * (lo + hi);
                        var xMid = TryStep(t, _x, mid - t, out _);
                        var zMid = Indicators(mid, xMid);
                        if (Enumerable.Range(0, zMid.Length).Any(i => Crossed(_z[i], zMid[i])))
                        {
                            hi = mid;
                            xHi = xMid;
                        }
                        else lo = mid;
                    }

                    StateEvents++;
                    t = hi;
                    HandleEvent(t, xHi);
                    _h = Math.Max(_h * 0.1, 1e-9);   // start gently after the event
                    continue;
                }

                t = tNew;
                _x = xNew;
                _z = zNew;
                if (_m.NeedsCompletedIntegratorStep)
                {
                    var (enterEvent, terminate) = _m.CompletedIntegratorStep();
                    if (terminate) throw Told.Invalid($"{_m.Name}: FMU benzetimin bitmesini istedi.", $"{_m.Name}: the FMU asked for the simulation to end.");
                    if (enterEvent) HandleEvent(t, _x);   // a step event
                }

                if (t >= _nextEvent - 1e-12 * Math.Max(1, Math.Abs(t)))
                {
                    TimeEvents++;
                    HandleEvent(t, _x);
                }
            }

            // the model left at the end's time and states, so its outputs are read there
            _m.SetTime(end);
            if (_x.Length > 0) _m.SetStates(_x);
        }
    }
}
