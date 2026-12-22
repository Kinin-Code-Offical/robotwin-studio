using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Analog
{
    /// <summary>[ac] One point of a frequency response: the frequency (Hz) and the output over the input as a complex number.</summary>
    public readonly struct AcPoint
    {
        public AcPoint(double frequency, Complex gain)
        {
            Frequency = frequency;
            Gain = gain;
        }

        public double Frequency { get; }

        public Complex Gain { get; }

        /// <summary>|H| in decibels and the phase in degrees.</summary>
        public double Decibels => 20 * Math.Log10(Math.Max(1e-30, Gain.Magnitude));

        public double PhaseDegrees => Gain.Phase * 180 / Math.PI;
    }

    /// <summary>
    /// [ac] Small-signal AC analysis about the present operating point, as SPICE's .AC: every device stamps itself as it
    /// does in a backward-Euler step of length h, which is affine in 1/h (a capacitor C/h, an inductor's branch −L/h, a
    /// transistor's conductances at its operating point independent of h). Stamping at two step lengths separates the
    /// circuit into G + C/h; the frequency response is then (G + jωC)·x = b with the chosen voltage source driven by 1 V
    /// and every other independent source at rest. Nothing is integrated, so the circuit's state is untouched.
    /// </summary>
    public sealed partial class AnalogSimulator
    {
        /// <summary>
        /// The response at <paramref name="frequencies"/> (Hz) of the voltage between <paramref name="outPlus"/> and
        /// <paramref name="outMinus"/> (nodes; 0 = ground) to the voltage source <paramref name="sourceId"/>, about the
        /// operating point the simulator is at (solve one first, or run the circuit until it settles).
        /// </summary>
        public List<AcPoint> AcResponse(string sourceId, int outPlus, int outMinus, IEnumerable<double> frequencies)
        {
            if (!_initialized) throw new InvalidOperationException("Call Initialize() first.");
            var source = _devices.OfType<VoltageSource>().FirstOrDefault(d => d.Id == sourceId)
                         ?? throw new ArgumentException($"'{sourceId}' bir gerilim kaynağı değil.", nameof(sourceId));
            var system = SmallSignal();

            // The device states the two stamps set up are the next real step's to set again.
            ForceBackwardEulerEverywhere();
            var result = new List<AcPoint>();
            foreach (double f in frequencies)
            {
                var x = system.Solve(2 * Math.PI * f, (source.BranchBase, 1));
                if (x == null)
                {
                    result.Add(new AcPoint(f, new Complex(double.NaN, double.NaN)));
                    continue;
                }

                Complex vp = outPlus > 0 ? x[outPlus - 1] : Complex.Zero, vm = outMinus > 0 ? x[outMinus - 1] : Complex.Zero;
                result.Add(new AcPoint(f, vp - vm));
            }

            return result;
        }

        /// <summary>The circuit split into G + C/h about the operating point.</summary>
        private AcSystem SmallSignal(bool transposed = false)
        {
            const double h1 = 1e-3, h2 = 2e-3;
            var m1 = Linearised(h1);
            var m2 = Linearised(h2);
            return new AcSystem(_size, m1, m2, 1 / h1, 1 / h2, transposed);
        }

        /// <summary>The circuit's Jacobian at the operating point for a backward-Euler step of <paramref name="h"/> s (no history: right-hand sides dropped).</summary>
        private Dictionary<(int Row, int Col), double> Linearised(double h)
        {
            var info = new StepInfo(Time, h, false, false, Options.AmbientTempC);
            foreach (var device in _devices) device.BeginStep(info);
            ConfigureStamp(_whole, Time, h, false, false, Options.Gmin, 1.0);
            _mna.Clear();
            _stamp.X = _x;
            foreach (var device in _devices)
            {
                _stamp.Moved = device.Moved;
                device.Stamp(_stamp);
            }
            _mna.AddDiagonal(_nodeCount, _stamp.Gmin);
            return _mna.Entries();
        }

        /// <summary>
        /// [ac-seyrek] (G + jωC)·x = b for one frequency after another: a circuit's matrix has a few entries a row, so its
        /// elimination order is chosen once and only the numbers are worked out again. In real numbers, the real and the
        /// imaginary part each an unknown: [G −ωC; ωC G].
        /// </summary>
        private sealed class AcSystem
        {
            private readonly int _n;
            private readonly int[] _i, _j;         // the entries of G + jωC
            private readonly double[] _g, _c;
            private readonly int[] _rows, _cols;   // of the real system: four to one
            private readonly double[] _values, _rhs, _x, _left, _more;
            private readonly SparseLu _lu = new SparseLu();

            public AcSystem(int n, Dictionary<(int Row, int Col), double> m1, Dictionary<(int Row, int Col), double> m2, double s1, double s2, bool transposed)
            {
                _n = n;
                var at = m1.Keys.Union(m2.Keys).ToArray();
                int count = at.Length;
                _i = new int[count];
                _j = new int[count];
                _g = new double[count];
                _c = new double[count];
                _rows = new int[4 * count];
                _cols = new int[4 * count];
                for (int e = 0; e < count; e++)
                {
                    double a = m1.TryGetValue(at[e], out double v1) ? v1 : 0, b = m2.TryGetValue(at[e], out double v2) ? v2 : 0;
                    (_i[e], _j[e]) = transposed ? (at[e].Col, at[e].Row) : at[e];
                    _c[e] = (a - b) / (s1 - s2);
                    _g[e] = a - s1 * _c[e];
                    for (int part = 0; part < 4; part++)
                    {
                        _rows[4 * e + part] = _i[e] + (part / 2) * n;
                        _cols[4 * e + part] = _j[e] + (part % 2) * n;
                    }
                }

                _values = new double[4 * count];
                _rhs = new double[2 * n];
                _x = new double[2 * n];
                _left = new double[2 * n];
                _more = new double[2 * n];
            }

            /// <summary>The answer to these right-hand sides; null when the system is singular.</summary>
            public Complex[]? Solve(double w, params (int Row, double Value)[] driven)
            {
                for (int e = 0; e < _g.Length; e++)
                {
                    _values[4 * e] = _values[4 * e + 3] = _g[e];
                    _values[4 * e + 2] = w * _c[e];
                    _values[4 * e + 1] = -_values[4 * e + 2];
                }

                Array.Clear(_rhs, 0, _rhs.Length);
                foreach (var (row, value) in driven) _rhs[row] += value;
                bool factored = _lu.IsAnalyzed && _lu.Refactor(_values);
                if (!factored) factored = _lu.Analyze(2 * _n, _values.Length, _rows, _cols, _values) && _lu.Refactor(_values);
                if (!factored || !_lu.Solve(_rhs, _x)) return Dense(w, driven);

                // once more on what is left over: the order was chosen for few entries, not for the largest pivots
                Array.Copy(_rhs, _left, _rhs.Length);
                for (int e = 0; e < _values.Length; e++) _left[_rows[e]] -= _values[e] * _x[_cols[e]];
                if (_lu.Solve(_left, _more))
                    for (int k = 0; k < _x.Length; k++) _x[k] += _more[k];
                var x = new Complex[_n];
                for (int k = 0; k < _n; k++) x[k] = new Complex(_x[k], _x[k + _n]);
                return x;
            }

            private Complex[]? Dense(double w, (int Row, double Value)[] driven)
            {
                var a = new Complex[_n, _n];
                for (int e = 0; e < _g.Length; e++) a[_i[e], _j[e]] = new Complex(_g[e], w * _c[e]);
                var b = new Complex[_n];
                foreach (var (row, value) in driven) b[row] += value;
                return SolveComplex(a, b);
            }

            /// <summary>Gaussian elimination with partial pivoting on a dense complex system; null when singular.</summary>
            private static Complex[]? SolveComplex(Complex[,] a, Complex[] b)
            {
                int n = b.Length;
                for (int k = 0; k < n; k++)
                {
                    int pivot = k;
                    double best = a[k, k].Magnitude;
                    for (int i = k + 1; i < n; i++)
                    {
                        double m = a[i, k].Magnitude;
                        if (m > best)
                        {
                            best = m;
                            pivot = i;
                        }
                    }

                    if (best < 1e-300) return null;
                    if (pivot != k)
                    {
                        for (int j = k; j < n; j++) (a[k, j], a[pivot, j]) = (a[pivot, j], a[k, j]);
                        (b[k], b[pivot]) = (b[pivot], b[k]);
                    }

                    for (int i = k + 1; i < n; i++)
                    {
                        var f = a[i, k] / a[k, k];
                        if (f == Complex.Zero) continue;
                        for (int j = k; j < n; j++) a[i, j] -= f * a[k, j];
                        b[i] -= f * b[k];
                    }
                }

                var x = new Complex[n];
                for (int i = n - 1; i >= 0; i--)
                {
                    var s = b[i];
                    for (int j = i + 1; j < n; j++) s -= a[i, j] * x[j];
                    x[i] = s / a[i, i];
                }

                return x;
            }
        }

        /// <summary>Frequencies from <paramref name="from"/> to <paramref name="to"/> Hz, <paramref name="perDecade"/> to a decade (logarithmic).</summary>
        public static IEnumerable<double> Decades(double from, double to, int perDecade = 20)
        {
            double lo = Math.Log10(Math.Max(1e-6, from)), hi = Math.Log10(Math.Max(from, to));
            int count = Math.Max(1, (int)Math.Round((hi - lo) * perDecade));
            for (int i = 0; i <= count; i++) yield return Math.Pow(10, lo + (hi - lo) * i / count);
        }

        /// <summary>The first frequency where the response falls 3 dB below its value at the lowest frequency (a corner), or NaN.</summary>
        public static double Corner(IReadOnlyList<AcPoint> response)
        {
            if (response.Count < 2) return double.NaN;
            double reference = response[0].Decibels - 3.0103;
            for (int i = 1; i < response.Count; i++)
            {
                double a = response[i - 1].Decibels, b = response[i].Decibels;
                if (a >= reference && b < reference)
                {
                    double t = (reference - a) / (b - a);
                    return Math.Pow(10, Math.Log10(response[i - 1].Frequency) + t * (Math.Log10(response[i].Frequency) - Math.Log10(response[i - 1].Frequency)));
                }
            }

            return double.NaN;
        }
    }
}
