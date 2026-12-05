using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>
    /// [sonuc-sorgu] Questions asked of a recorded channel, each its textbook formula over the samples (time-weighted where
    /// the sampling may be uneven): extremes and when, mean, RMS, integral, derivative, percentile, threshold crossings and
    /// the time spent above a level, settling time and overshoot of a step, the strongest frequencies, and the correlation and
    /// phase between two channels. NaN samples are left out; the time axis is ascending.
    /// </summary>
    public static class ChannelQuery
    {
        /// <summary>The finite samples of a channel between two times.</summary>
        public static (double[] T, double[] Y) Window(IReadOnlyList<double> t, IReadOnlyList<double> y, double from, double to)
        {
            var tt = new List<double>();
            var yy = new List<double>();
            int n = Math.Min(t.Count, y.Count);
            for (int i = 0; i < n; i++)
            {
                if (t[i] < from - 1e-12 || t[i] > to + 1e-12 || !double.IsFinite(y[i])) continue;
                tt.Add(t[i]);
                yy.Add(y[i]);
            }

            return (tt.ToArray(), yy.ToArray());
        }

        /// <summary>The smallest sample and its time.</summary>
        public static (double Value, double At) Min(double[] t, double[] y)
        {
            int k = -1;
            for (int i = 0; i < y.Length; i++)
                if (k < 0 || y[i] < y[k]) k = i;
            return k < 0 ? (double.NaN, double.NaN) : (y[k], t[k]);
        }

        /// <summary>The largest sample and its time.</summary>
        public static (double Value, double At) Max(double[] t, double[] y)
        {
            int k = -1;
            for (int i = 0; i < y.Length; i++)
                if (k < 0 || y[i] > y[k]) k = i;
            return k < 0 ? (double.NaN, double.NaN) : (y[k], t[k]);
        }

        /// <summary>∫ y dt by the trapezoid rule.</summary>
        public static double Integral(double[] t, double[] y)
        {
            double s = 0;
            for (int i = 1; i < y.Length; i++) s += 0.5 * (y[i - 1] + y[i]) * (t[i] - t[i - 1]);
            return s;
        }

        /// <summary>The time mean: ∫ y dt / T (the plain mean of one sample).</summary>
        public static double Mean(double[] t, double[] y)
        {
            if (y.Length == 0) return double.NaN;
            double span = t[^1] - t[0];
            return span > 0 ? Integral(t, y) / span : y.Average();
        }

        /// <summary>The root mean square: √(∫ y² dt / T).</summary>
        public static double Rms(double[] t, double[] y)
        {
            if (y.Length == 0) return double.NaN;
            return Math.Sqrt(Mean(t, y.Select(v => v * v).ToArray()));
        }

        /// <summary>The p-th percentile (0–100) of the samples, linear between the ranks.</summary>
        public static double Percentile(double[] y, double p)
        {
            if (y.Length == 0) return double.NaN;
            var s = y.OrderBy(v => v).ToArray();
            double rank = p / 100 * (s.Length - 1);
            int lo = (int)Math.Floor(rank), hi = Math.Min(s.Length - 1, lo + 1);
            return s[lo] + (rank - lo) * (s[hi] - s[lo]);
        }

        /// <summary>The times a level is crossed (linear between the samples around it): up, down or both ways.</summary>
        public static List<double> Crossings(double[] t, double[] y, double level, string direction = "both")
        {
            var r = new List<double>();
            for (int i = 1; i < y.Length; i++)
            {
                double a = y[i - 1] - level, b = y[i] - level;
                bool up = a < 0 && b >= 0, down = a >= 0 && b < 0;
                if (!(up && direction != "down" || down && direction != "up")) continue;
                double f = a == b ? 0 : a / (a - b);
                r.Add(t[i - 1] + f * (t[i] - t[i - 1]));
            }

            return r;
        }

        /// <summary>The time spent above a level (s), its crossings found between the samples.</summary>
        public static double TimeAbove(double[] t, double[] y, double level)
        {
            double s = 0;
            for (int i = 1; i < y.Length; i++)
            {
                double a = y[i - 1] - level, b = y[i] - level, dt = t[i] - t[i - 1];
                if (a >= 0 && b >= 0) s += dt;
                else if (a >= 0 || b >= 0) s += dt * Math.Max(a, b) / Math.Abs(a - b);
            }

            return s;
        }

        /// <summary>
        /// The settling time of a step (s from the window's start): the last time the signal is outside a band of ±band × the
        /// step (final − first value) round its final value; 0 when it never leaves it.
        /// </summary>
        public static double Settling(double[] t, double[] y, double band)
        {
            if (y.Length < 2) return double.NaN;
            double final = y[^1], step = Math.Abs(final - y[0]);
            if (!(step > 0)) return 0;
            double tol = band * step;
            for (int i = y.Length - 1; i >= 0; i--)
                if (Math.Abs(y[i] - final) > tol)
                    return (i + 1 < y.Length ? t[i + 1] : t[i]) - t[0];
            return 0;
        }

        /// <summary>The overshoot of a step (% of the step): how far past its final value it went, towards the step's side.</summary>
        public static double Overshoot(double[] y)
        {
            if (y.Length < 2) return double.NaN;
            double first = y[0], final = y[^1], step = final - first;
            if (step == 0) return 0;
            double peak = step > 0 ? y.Max() : y.Min();
            return Math.Max(0, (peak - final) / step * 100);
        }

        /// <summary>The samples resampled on an even grid (the FFT's), and the rate.</summary>
        public static (double[] Y, double Rate) Even(double[] t, double[] y)
        {
            if (y.Length < 2) return (y, double.NaN);
            double span = t[^1] - t[0];
            int n = y.Length;
            double rate = (n - 1) / span;
            var r = new double[n];
            for (int i = 0; i < n; i++) r[i] = Spectral.Interpolate(t, y, t[0] + i / rate);
            return (r, rate);
        }

        /// <summary>The strongest frequencies (Hann window): local peaks of the amplitude spectrum, largest first.</summary>
        public static List<(double Hz, double Amplitude)> Peaks(double[] t, double[] y, int max = 5)
        {
            var (e, rate) = Even(t, y);
            if (e.Length < 8) return new List<(double, double)>();
            var s = Spectral.AmplitudeSpectrum(e, rate);
            var peaks = new List<(double, double)>();
            for (int k = 1; k < s.Amplitude.Length - 1; k++)
            {
                double a = s.Amplitude[k];
                if (!(a > s.Amplitude[k - 1] && a >= s.Amplitude[k + 1])) continue;
                double l = s.Amplitude[k - 1], r = s.Amplitude[k + 1], d = l - 2 * a + r;
                double shift = d != 0 ? 0.5 * (l - r) / d : 0;   // the parabola through the three bins
                peaks.Add((s.Frequency[k] + shift * (s.Frequency[1] - s.Frequency[0]), a - 0.25 * (l - r) * shift));
            }

            return peaks.OrderByDescending(p => p.Item2).Take(max).ToList();
        }

        /// <summary>Pearson's correlation of two channels on the first one's times (the second interpolated to them).</summary>
        public static double Correlation(double[] t, double[] y, IReadOnlyList<double> t2, IReadOnlyList<double> y2)
        {
            var z = t.Select(x => Spectral.Interpolate(t2, y2, x)).ToArray();
            int n = 0;
            double ma = 0, mb = 0;
            for (int i = 0; i < y.Length; i++)
            {
                if (!double.IsFinite(z[i])) continue;
                ma += y[i];
                mb += z[i];
                n++;
            }

            if (n < 2) return double.NaN;
            ma /= n;
            mb /= n;
            double sab = 0, saa = 0, sbb = 0;
            for (int i = 0; i < y.Length; i++)
            {
                if (!double.IsFinite(z[i])) continue;
                sab += (y[i] - ma) * (z[i] - mb);
                saa += (y[i] - ma) * (y[i] - ma);
                sbb += (z[i] - mb) * (z[i] - mb);
            }

            return saa > 0 && sbb > 0 ? sab / Math.Sqrt(saa * sbb) : double.NaN;
        }

        /// <summary>
        /// The phase of the second channel against the first at a frequency (degrees, −180 … 180; positive: the second
        /// leads), from each one's Fourier coefficient at that frequency over the window.
        /// </summary>
        public static double Phase(double[] t, double[] y, IReadOnlyList<double> t2, IReadOnlyList<double> y2, double hz)
        {
            var z = t.Select(x => Spectral.Interpolate(t2, y2, x)).ToArray();
            (double Re, double Im) Coefficient(double[] v)
            {
                double re = 0, im = 0, mean = Mean(t, v);
                for (int i = 1; i < v.Length; i++)
                {
                    double dt = t[i] - t[i - 1], tm = 0.5 * (t[i] + t[i - 1]), vm = 0.5 * (v[i] + v[i - 1]) - mean;
                    re += vm * Math.Cos(2 * Math.PI * hz * tm) * dt;
                    im -= vm * Math.Sin(2 * Math.PI * hz * tm) * dt;
                }

                return (re, im);
            }

            var a = Coefficient(y);
            var b = Coefficient(z);
            double d = Math.Atan2(b.Im, b.Re) - Math.Atan2(a.Im, a.Re);
            while (d > Math.PI) d -= 2 * Math.PI;
            while (d < -Math.PI) d += 2 * Math.PI;
            return d * 180 / Math.PI;
        }
    }
}
