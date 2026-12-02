using System;
using System.Linq;

namespace RobotTwin.CoreSim.Instruments
{
    /// <summary>
    /// [scope] The oscilloscope's math channel: A − B, A + B, A × B (a voltage times a current is the power), ∫A dt (a
    /// current's charge, a power's energy), dA/dt (a slew rate) and A's spectrum (FFT), on what the screen shows, in the
    /// units that follow.
    /// </summary>
    public static class ScopeMath
    {
        public sealed class Result
        {
            public Result(string name, string unit, double[] values, bool clipped)
            {
                Name = name;
                Unit = unit;
                Values = values;
                Clipped = clipped;
            }

            public string Name { get; }
            public string Unit { get; }
            public double[] Values { get; }
            public bool Clipped { get; }

            /// <summary>[scope-fft] A spectrum's right edge (Hz), 0 for a trace over time.</summary>
            public double FrequencySpan { get; set; }

            public double PeakFrequency { get; set; } = double.NaN;
            public double PeakLevel { get; set; } = double.NaN;
        }

        /// <summary>The math trace; null when it cannot be made (a source is off, or A ± B of different units).</summary>
        /// <param name="fftZoom">[scope-fft] the spectrum's span as a part of the Nyquist frequency: 1 (all of it), 10, 100, 1000.</param>
        public static Result? Compute(ScopeMathFunction f, ScopeTrace? a, ScopeTrace? b, double dt, int sourceA, int sourceB, int fftZoom = 1)
        {
            if (f == ScopeMathFunction.Off || a == null) return null;
            string na = "CH" + (sourceA + 1), nb = "CH" + (sourceB + 1);
            int n = a.Values.Length;
            var v = new double[n];
            switch (f)
            {
                case ScopeMathFunction.Add:
                case ScopeMathFunction.Subtract:
                case ScopeMathFunction.Multiply:
                {
                    if (b == null || b.Values.Length != n) return null;
                    bool sum = f != ScopeMathFunction.Multiply;
                    if (sum && a.Unit != b.Unit) return null;   // volts and amps do not add
                    for (int i = 0; i < n; i++)
                        v[i] = f == ScopeMathFunction.Add ? a.Values[i] + b.Values[i] : f == ScopeMathFunction.Subtract ? a.Values[i] - b.Values[i] : a.Values[i] * b.Values[i];
                    string name = f == ScopeMathFunction.Add ? na + "+" + nb : f == ScopeMathFunction.Subtract ? na + "−" + nb : na + "×" + nb;
                    return new Result(name, sum ? a.Unit : Product(a.Unit, b.Unit), v, a.Clipped || b.Clipped);
                }

                case ScopeMathFunction.Integrate:
                    // the trapezoid rule from the screen's left edge
                    for (int i = 1; i < n; i++) v[i] = v[i - 1] + 0.5 * (a.Values[i] + a.Values[i - 1]) * dt;
                    return new Result("∫" + na, Integral(a.Unit), v, a.Clipped);

                case ScopeMathFunction.Differentiate:
                    if (n < 2 || dt <= 0) return null;
                    for (int i = 0; i < n; i++)
                    {
                        int lo = Math.Max(0, i - 1), hi = Math.Min(n - 1, i + 1);
                        v[i] = (a.Values[hi] - a.Values[lo]) / ((hi - lo) * dt);   // central differences inside, one-sided at the ends
                    }

                    return new Result("d" + na + "/dt", a.Unit + "/s", v, a.Clipped);

                case ScopeMathFunction.Fft:
                    return Spectrum(a, dt, na, fftZoom);
            }

            return null;
        }

        /// <summary>The floor a spectrum's level is drawn down to (dB): a line 200 dB under 1 V is no line.</summary>
        public const double FloorDb = -200;

        /// <summary>
        /// [scope-fft] The screen's record as a spectrum across the screen: each of its samples the strongest bin within
        /// half a sample's width of its frequency (a narrow line is not lost between two samples), in dB of the RMS
        /// (a sine of amplitude A reads 20·log10(A/√2)), the mean taken out first as the window would smear it.
        /// </summary>
        private static Result? Spectrum(ScopeTrace a, double dt, string na, int zoom)
        {
            int n = a.Values.Length;
            if (n < 8 || !(dt > 0)) return null;
            var spectrum = Analysis.Numerics.Spectral.AmplitudeSpectrum(a.Values, 1.0 / dt);
            double nyquist = 0.5 / dt / Math.Max(1, zoom), step = nyquist / (n - 1);
            var bins = spectrum.Frequency;
            var amp = spectrum.Amplitude;
            var v = new double[n];
            int k = 0;
            double peakF = double.NaN, peakA = 0;
            for (int i = 0; i < n; i++)
            {
                double lo = (i - 0.5) * step, hi = (i + 0.5) * step, best = 0;
                while (k < bins.Length && bins[k] < lo) k++;
                int j = k;
                bool any = false;
                for (; j < bins.Length && bins[j] < hi; j++)
                {
                    any = true;
                    if (amp[j] > best) best = amp[j];
                    if (bins[j] > 0 && amp[j] > peakA)
                    {
                        peakA = amp[j];
                        peakF = bins[j];
                    }
                }

                if (!any)
                {
                    // fewer bins than samples: the nearest bin's level
                    int near = (int)Math.Round(i * step / Math.Max(1e-300, bins.Length > 1 ? bins[1] : nyquist));
                    best = amp[Math.Max(0, Math.Min(amp.Length - 1, near))];
                }

                v[i] = Db(best);
            }

            // the highest line's true frequency and level from its bin and its larger neighbour (Grandke's interpolation for
            // the Hann window: δ = (2α − 1)/(α + 1), A = |X|·πδ(1 − δ²)/sin πδ): a line between two bins reads up to
            // 1.4 dB low on the bins alone and its frequency up to half a bin off
            double peakLevel = peakA > 0 ? Db(peakA) : double.NaN;
            int kp = Array.IndexOf(amp, peakA);
            if (peakA > 0 && kp > 0 && kp < amp.Length - 1)
            {
                int side = amp[kp + 1] >= amp[kp - 1] ? 1 : -1;
                double ratio = amp[kp + side] / amp[kp];
                double d = Math.Max(0, Math.Min(0.5, (2 * ratio - 1) / (ratio + 1)));
                double gain = d < 1e-9 ? 1 : Math.PI * d * (1 - d * d) / Math.Sin(Math.PI * d);
                peakF = (kp + side * d) * (bins[1] - bins[0]);
                peakLevel = Db(amp[kp] * gain);
            }

            string unit = "dB" + (string.IsNullOrEmpty(a.Unit) ? string.Empty : a.Unit);
            return new Result("FFT " + na, unit, v, a.Clipped)
            {
                FrequencySpan = nyquist,
                PeakFrequency = peakA > 0 ? peakF : double.NaN,
                PeakLevel = peakLevel
            };
        }

        /// <summary>
        /// [scope-fft] The span that shows a spectrum's highest line and about twenty of its harmonics: the largest of 1, 10,
        /// 100, 1000 that keeps 20 × the line inside, so a 490 Hz PWM at 1 MSa/s is not squeezed into the left pixel.
        /// </summary>
        public static int FitZoom(double peakHz, double nyquistHz)
        {
            if (!(peakHz > 0) || !(nyquistHz > 0)) return 1;
            int zoom = 1;
            while (zoom < 1000 && nyquistHz / (zoom * 10) >= 20 * peakHz) zoom *= 10;
            return zoom;
        }

        /// <summary>A sine's amplitude as dB of its RMS.</summary>
        public static double Db(double amplitude) => Math.Max(FloorDb, 20 * Math.Log10(Math.Max(1e-300, amplitude / Math.Sqrt(2))));

        /// <summary>The unit of a product: V × A = W, V × V = V², else "a·b".</summary>
        public static string Product(string a, string b)
        {
            if ((a == "V" && b == "A") || (a == "A" && b == "V")) return "W";
            if (a == b && (a == "V" || a == "A")) return a + "²";
            return a + "·" + b;
        }

        /// <summary>The unit of a time integral: A·s = C, W·s = J, V·s for a voltage.</summary>
        public static string Integral(string unit) => unit switch
        {
            "A" => "C",
            "W" => "J",
            _ => unit + "·s"
        };

        /// <summary>A 1-2-5 scale (per division) that puts the trace's largest value about three divisions from the centre.</summary>
        public static double NiceScale(double[] values)
        {
            double peak = values.Length == 0 ? 0 : values.Max(x => Math.Abs(x));
            if (!(peak > 0) || double.IsNaN(peak) || double.IsInfinity(peak)) return 1.0;
            double raw = peak / 3.0;
            double decade = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            foreach (double m in new[] { 1.0, 2.0, 5.0, 10.0 })
                if (m * decade >= raw) return m * decade;
            return 10 * decade;
        }
    }
}
