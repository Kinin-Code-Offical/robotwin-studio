using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Analog
{
    /// <summary>
    /// [gurultu-analizi] What a device's noise sources see while they are asked: the frequency, the temperature, the operating
    /// point; a device adds each source as a noise current between two nodes, its one-sided density in A²/Hz.
    /// </summary>
    public sealed class NoiseContext
    {
        private readonly double[] _x;
        private readonly Action<int, int, double, string> _add;

        internal NoiseContext(double[] x, double ambientC, Action<int, int, double, string> add)
        {
            _x = x;
            AmbientC = ambientC;
            _add = add;
        }

        /// <summary>Hz.</summary>
        public double Frequency { get; internal set; }

        /// <summary>The circuit's ambient (°C); a part with its own thermal state is at its own temperature.</summary>
        public double AmbientC { get; }

        /// <summary>Kelvin of a device: its own thermal state's temperature, else the ambient.</summary>
        public double KelvinOf(AnalogDevice device) => (ThermalState.Of(device)?.TemperatureC ?? AmbientC) + AnalogMath.ZeroCelsius;

        public double V(int node) => node <= 0 ? 0.0 : _x[node - 1];

        public double V(int a, int b) => V(a) - V(b);

        /// <summary>A noise current between <paramref name="from"/> and <paramref name="to"/>, <paramref name="density"/> A²/Hz, of <paramref name="kind"/> (thermal, shot, flicker, voltage, current).</summary>
        public void Current(int from, int to, double density, string kind)
        {
            if (density > 0.0 && (from > 0 || to > 0)) _add(from, to, density, kind);
        }

        /// <summary>4kT/R: the thermal noise current of a resistance R at T.</summary>
        public static double Thermal(double kelvin, double resistance) => resistance > 0.0 ? 4.0 * AnalogMath.Boltzmann * kelvin / resistance : 0.0;

        /// <summary>2qI: the shot noise of a current crossing a junction.</summary>
        public static double Shot(double current) => 2.0 * AnalogMath.ElectronCharge * Math.Abs(current);
    }

    /// <summary>[gurultu-analizi] One frequency of a noise analysis.</summary>
    public sealed class NoisePoint
    {
        /// <summary>Hz.</summary>
        public double Frequency { get; init; }

        /// <summary>The output's noise density, V/√Hz.</summary>
        public double Output { get; init; }

        /// <summary>The input source's gain to the output there (NaN without an input).</summary>
        public double Gain { get; init; } = double.NaN;

        /// <summary>The output's noise referred to the input, V/√Hz (the output over the gain; NaN without an input).</summary>
        public double Input => double.IsNaN(Gain) || Gain <= 0 ? double.NaN : Output / Gain;

        /// <summary>Each part's share of the output's density, V²/Hz, by part (a part's inner devices under its own name) and kind.</summary>
        public IReadOnlyDictionary<(string Part, string Kind), double> Contributions { get; init; } = new Dictionary<(string, string), double>();
    }

    /// <summary>[gurultu-analizi] A noise analysis: the densities and, over the band, the noise's RMS.</summary>
    public sealed class NoiseResult
    {
        public List<NoisePoint> Points { get; } = new List<NoisePoint>();

        /// <summary>The output's RMS noise over the analysed band, V (the density squared integrated over frequency).</summary>
        public double OutputRms => Math.Sqrt(Integrate(p => p.Output * p.Output));

        /// <summary>The input-referred RMS over the band, V (NaN without an input).</summary>
        public double InputRms => Points.Count > 0 && !double.IsNaN(Points[0].Gain) ? Math.Sqrt(Integrate(p => p.Input * p.Input)) : double.NaN;

        /// <summary>Each part's RMS at the output over the band, V, largest first.</summary>
        public IEnumerable<(string Part, double Rms)> PartRms() =>
            Points.SelectMany(p => p.Contributions.Keys.Select(k => k.Part)).Distinct()
                .Select(part => (part, Math.Sqrt(Integrate(p => p.Contributions.Where(kv => kv.Key.Part == part).Sum(kv => kv.Value)))))
                .OrderByDescending(x => x.Item2);

        /// <summary>The trapezoid over the points' frequencies (a logarithmic grid integrates power-law densities to well under 1 %).</summary>
        public double Integrate(Func<NoisePoint, double> density)
        {
            double sum = 0;
            for (int k = 1; k < Points.Count; k++)
            {
                double a = density(Points[k - 1]), b = density(Points[k]);
                if (double.IsNaN(a) || double.IsNaN(b)) continue;
                double f0 = Points[k - 1].Frequency, f1 = Points[k].Frequency;
                // a density that falls or rises as a power of f between two points is integrated as that power
                if (a > 0 && b > 0 && f0 > 0 && Math.Abs(a - b) > 1e-12 * Math.Max(a, b))
                {
                    double n = Math.Log(b / a) / Math.Log(f1 / f0);
                    sum += Math.Abs(n + 1) < 1e-9 ? a * f0 * Math.Log(f1 / f0) : a * f0 / (n + 1) * (Math.Pow(f1 / f0, n + 1) - 1);
                }
                else sum += 0.5 * (a + b) * (f1 - f0);
            }

            return sum;
        }
    }

    public sealed partial class AnalogSimulator
    {
        /// <summary>
        /// [gurultu-analizi] Small-signal noise analysis about the present operating point, as SPICE's .NOISE: every device's
        /// noise sources (a resistance's 4kT/R, a junction's 2qI, a channel's ⁸⁄₃kT·g, flicker K_F·I^A_F/f, an op-amp's input
        /// voltage and current noise) are uncorrelated currents between two nodes; the output's density is the sum of each
        /// one's density times its transimpedance to the output squared. One transposed solve a frequency gives every
        /// transimpedance at once (the adjoint network). With <paramref name="inputSource"/> (a voltage source) the gain from
        /// it gives the input-referred noise.
        /// </summary>
        public NoiseResult Noise(int outPlus, int outMinus, IEnumerable<double> frequencies, string? inputSource = null)
        {
            if (!_initialized) throw new InvalidOperationException("Call Initialize() first.");
            VoltageSource? source = null;
            if (inputSource != null)
                source = _devices.OfType<VoltageSource>().FirstOrDefault(d => d.Id == inputSource)
                         ?? throw new ArgumentException($"'{inputSource}' bir gerilim kaynağı değil.", nameof(inputSource));
            var (g, c) = SmallSignal();
            int n = _size;
            var sources = new List<(string Part, string Kind, int From, int To, double Density)>();
            AnalogDevice? asking = null;
            var ctx = new NoiseContext(_x, Options.AmbientTempC, (from, to, density, kind) =>
            {
                string id = asking!.Id;
                int cut = id.IndexOf('#');
                sources.Add((cut > 0 ? id.Substring(0, cut) : id, kind, from, to, density));
            });

            var result = new NoiseResult();
            foreach (double f in frequencies)
            {
                double w = 2 * Math.PI * f;
                // the adjoint: Aᵀ·y = e, e the output's selector; a current i from node a to node b then gives (y_b − y_a)·i
                var at = new Complex[n, n];
                for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    at[j, i] = new Complex(g[i, j], w * c[i, j]);
                var e = new Complex[n];
                if (outPlus > 0) e[outPlus - 1] += 1;
                if (outMinus > 0) e[outMinus - 1] -= 1;
                var y = SolveComplex(at, e);
                if (y == null) continue;

                sources.Clear();
                ctx.Frequency = f;
                foreach (var device in _devices)
                {
                    if (device.IsFailed && device.Failure == FailureMode.Open) continue;
                    asking = device;
                    device.Noise(ctx);
                }

                var parts = new Dictionary<(string, string), double>();
                double total = 0;
                foreach (var s in sources)
                {
                    Complex z = (s.To > 0 ? y[s.To - 1] : Complex.Zero) - (s.From > 0 ? y[s.From - 1] : Complex.Zero);
                    double share = z.Magnitude * z.Magnitude * s.Density;
                    total += share;
                    parts[(s.Part, s.Kind)] = parts.TryGetValue((s.Part, s.Kind), out double was) ? was + share : share;
                }

                double gain = double.NaN;
                if (source != null)
                {
                    var a = new Complex[n, n];
                    for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                        a[i, j] = new Complex(g[i, j], w * c[i, j]);
                    var b = new Complex[n];
                    b[source.BranchBase] = Complex.One;
                    var x = SolveComplex(a, b);
                    if (x != null)
                        gain = ((outPlus > 0 ? x[outPlus - 1] : Complex.Zero) - (outMinus > 0 ? x[outMinus - 1] : Complex.Zero)).Magnitude;
                }

                result.Points.Add(new NoisePoint { Frequency = f, Output = Math.Sqrt(total), Gain = gain, Contributions = parts });
            }

            ForceBackwardEulerEverywhere();
            return result;
        }

        /// <summary>The circuit split into G + C/h about the operating point (see <see cref="AcResponse"/>).</summary>
        private (double[,] G, double[,] C) SmallSignal()
        {
            int n = _size;
            const double h1 = 1e-3, h2 = 2e-3;
            var m1 = Linearised(h1);
            var m2 = Linearised(h2);
            double s1 = 1 / h1, s2 = 1 / h2;
            var g = new double[n, n];
            var c = new double[n, n];
            for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                double cij = (m1[i, j] - m2[i, j]) / (s1 - s2);
                c[i, j] = cij;
                g[i, j] = m1[i, j] - s1 * cij;
            }

            return (g, c);
        }
    }
}
