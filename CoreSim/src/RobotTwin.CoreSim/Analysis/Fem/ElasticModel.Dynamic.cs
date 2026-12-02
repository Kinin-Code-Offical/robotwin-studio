using System;
using System.Collections.Generic;
using System.Numerics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[d5-6] A part's steady response to a load that swings at each of a list of frequencies.</summary>
    public sealed class FrequencyResponseResult
    {
        /// <summary>The frequencies (Hz).</summary>
        public double[] Frequencies { get; set; } = Array.Empty<double>();

        /// <summary>The degrees of freedom read (3·node + axis).</summary>
        public int[] Dofs { get; set; } = Array.Empty<int>();

        /// <summary>Amplitude and phase of each read degree of freedom at each frequency: [frequency, dof] (m; the phase against the load).</summary>
        public Complex[,] Response { get; set; } = new Complex[0, 0];

        /// <summary>The same load held still: each read degree of freedom (m).</summary>
        public double[] Static { get; set; } = Array.Empty<double>();

        /// <summary>The amplitude of read degree of freedom <paramref name="dof"/> at frequency <paramref name="frequency"/> (m).</summary>
        public double Amplitude(int frequency, int dof) => Response[frequency, dof].Magnitude;
    }

    /// <summary>[d5-6] A part's motion under a load that changes in time: the read degrees of freedom at every step.</summary>
    public sealed class TransientResult
    {
        public double TimeStep { get; set; }

        public int[] Dofs { get; set; } = Array.Empty<int>();

        /// <summary>[step, dof] (m), step 0 at t = 0.</summary>
        public double[,] Displacement { get; set; } = new double[0, 0];

        /// <summary>The load at its full value, held still: each read degree of freedom (m).</summary>
        public double[] Static { get; set; } = Array.Empty<double>();

        public int Steps => Displacement.GetLength(0);

        /// <summary>The largest |displacement| read degree of freedom <paramref name="dof"/> reached, and when (s).</summary>
        public (double Value, double Time) Peak(int dof)
        {
            double best = 0, at = 0;
            for (int s = 0; s < Steps; s++)
            {
                double v = Math.Abs(Displacement[s, dof]);
                if (v > best)
                {
                    best = v;
                    at = s * TimeStep;
                }
            }

            return (best, at);
        }
    }

    /// <summary>
    /// [d5-6] Dynamic analysis by modal superposition: the part's lowest modes (<see cref="NaturalFrequencies"/>, M-normalised)
    /// carry the motion, each a damped oscillator q̈ + 2ζωq̇ + ω²q = φᵀF(t), and the modes left out answer the load as it
    /// stands (the mode-acceleration correction: the static solution less what the kept modes give statically), so a slow load
    /// gives the static answer exactly and a few modes do for a load that swings near them.
    /// </summary>
    public sealed partial class ElasticModel
    {
        /// <summary>
        /// The steady response to a load pattern <paramref name="force"/> swinging as F·cos(2πft) at each frequency, with modal
        /// damping <paramref name="damping"/> (ζ, the same for every mode): u = Σ φ(φᵀF)/(ω² − Ω² + 2iζωΩ), plus the static
        /// solution <paramref name="staticDisplacement"/> less the kept modes' static share. Without it, the kept modes alone.
        /// </summary>
        public FrequencyResponseResult FrequencyResponse(ModalResult modes, double[] force, IReadOnlyList<double> frequencies, double damping, int[] dofs, double[]? staticDisplacement = null)
        {
            int m = modes.Frequencies.Count;
            var w = new double[m];
            var load = new double[m];
            for (int i = 0; i < m; i++)
            {
                w[i] = 2 * Math.PI * modes.Frequencies[i];
                load[i] = Project(modes.Shapes[i], force);
            }

            var result = new FrequencyResponseResult { Frequencies = new double[frequencies.Count], Dofs = dofs, Response = new Complex[frequencies.Count, dofs.Length], Static = new double[dofs.Length] };
            for (int d = 0; d < dofs.Length; d++) result.Static[d] = staticDisplacement?[dofs[d]] ?? Statically(modes, w, load, dofs[d]);
            for (int f = 0; f < frequencies.Count; f++)
            {
                result.Frequencies[f] = frequencies[f];
                double big = 2 * Math.PI * frequencies[f];
                for (int d = 0; d < dofs.Length; d++)
                {
                    int dof = dofs[d];
                    var u = new Complex(staticDisplacement != null ? staticDisplacement[dof] : 0, 0);
                    for (int i = 0; i < m; i++)
                    {
                        double share = modes.Shapes[i][dof] * load[i];
                        if (share == 0 || w[i] <= 0) continue;
                        u += share / new Complex(w[i] * w[i] - big * big, 2 * damping * w[i] * big);
                        if (staticDisplacement != null) u -= share / (w[i] * w[i]);
                    }

                    result.Response[f, d] = u;
                }
            }

            return result;
        }

        /// <summary>
        /// The motion from rest under the load pattern <paramref name="force"/> scaled in time by <paramref name="history"/>
        /// (straight between steps), with modal damping ζ: each mode's oscillator stepped exactly for a load straight between
        /// steps (Nigam and Jennings' recurrence), plus the static solution scaled by the load less the kept modes' static share.
        /// </summary>
        public TransientResult Transient(ModalResult modes, double[] force, Func<double, double> history, double duration, double step, double damping, int[] dofs, double[]? staticDisplacement = null)
        {
            if (damping < 0 || damping >= 1) throw new ArgumentOutOfRangeException(nameof(damping), "0 ≤ ζ < 1");
            int m = modes.Frequencies.Count, steps = (int)Math.Round(duration / step) + 1;
            var result = new TransientResult { TimeStep = step, Dofs = dofs, Displacement = new double[steps, dofs.Length], Static = new double[dofs.Length] };
            var w = new double[m];
            var load = new double[m];
            for (int i = 0; i < m; i++)
            {
                w[i] = 2 * Math.PI * modes.Frequencies[i];
                load[i] = Project(modes.Shapes[i], force);
            }

            for (int d = 0; d < dofs.Length; d++) result.Static[d] = staticDisplacement?[dofs[d]] ?? Statically(modes, w, load, dofs[d]);
            var q = new double[m];
            var qd = new double[m];
            var c = new Oscillator[m];
            for (int i = 0; i < m; i++) c[i] = new Oscillator(w[i], damping, step);
            double g0 = history(0);
            for (int s = 0; s < steps; s++)
            {
                double g1 = history(s * step);
                if (s > 0)
                    for (int i = 0; i < m; i++)
                        if (w[i] > 0)
                            c[i].Step(ref q[i], ref qd[i], load[i] * g0, load[i] * g1);
                for (int d = 0; d < dofs.Length; d++)
                {
                    int dof = dofs[d];
                    double u = staticDisplacement != null ? staticDisplacement[dof] * g1 : 0;
                    for (int i = 0; i < m; i++)
                    {
                        if (w[i] <= 0) continue;
                        double shape = modes.Shapes[i][dof];
                        u += shape * q[i];
                        if (staticDisplacement != null) u -= shape * load[i] * g1 / (w[i] * w[i]);
                    }

                    result.Displacement[s, d] = u;
                }

                g0 = g1;
            }

            return result;
        }

        private static double Project(float[] shape, double[] force)
        {
            double s = 0;
            for (int k = 0; k < force.Length; k++) s += shape[k] * force[k];
            return s;
        }

        private static double Statically(ModalResult modes, double[] w, double[] load, int dof)
        {
            double u = 0;
            for (int i = 0; i < w.Length; i++)
                if (w[i] > 0) u += modes.Shapes[i][dof] * load[i] / (w[i] * w[i]);
            return u;
        }

        /// <summary>
        /// [d5-6] A unit-mass damped oscillator q̈ + 2ζωq̇ + ω²q = p(t) stepped exactly for p straight between steps (Nigam and
        /// Jennings 1969; Chopra, Dynamics of Structures, §5.2): q₁ = A q₀ + B q̇₀ + C p₀ + D p₁, q̇₁ = A′q₀ + B′q̇₀ + C′p₀ + D′p₁.
        /// </summary>
        internal readonly struct Oscillator
        {
            private readonly double _a, _b, _c, _d, _a1, _b1, _c1, _d1;

            public Oscillator(double w, double zeta, double h)
            {
                double k = w * w, r = Math.Sqrt(1 - zeta * zeta), wd = w * r, e = Math.Exp(-zeta * w * h), s = Math.Sin(wd * h), co = Math.Cos(wd * h);
                double zr = zeta / r;
                _a = e * (zr * s + co);
                _b = e * s / wd;
                _c = (2 * zeta / (w * h) + e * (((1 - 2 * zeta * zeta) / (wd * h) - zr) * s - (1 + 2 * zeta / (w * h)) * co)) / k;
                _d = (1 - 2 * zeta / (w * h) + e * ((2 * zeta * zeta - 1) / (wd * h) * s + 2 * zeta / (w * h) * co)) / k;
                _a1 = -e * w / r * s;
                _b1 = e * (co - zr * s);
                _c1 = (-1 / h + e * ((w / r + zeta / (h * r)) * s + co / h)) / k;
                _d1 = (1 - e * (zr * s + co)) / (k * h);
            }

            public void Step(ref double q, ref double qd, double p0, double p1)
            {
                double q1 = _a * q + _b * qd + _c * p0 + _d * p1;
                double qd1 = _a1 * q + _b1 * qd + _c1 * p0 + _d1 * p1;
                q = q1;
                qd = qd1;
            }
        }
    }
}
