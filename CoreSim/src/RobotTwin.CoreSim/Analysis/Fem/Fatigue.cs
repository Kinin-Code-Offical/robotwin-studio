using System;
using System.Collections.Generic;
using System.Globalization;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[fatigue] What the fatigue check found for one part.</summary>
    public sealed class FatigueResult
    {
        /// <summary>Miner's damage of the recorded run at the worst node (1 = failure).</summary>
        public double Damage { get; set; }

        public int WorstNode { get; set; } = -1;

        /// <summary>How many times the recorded run can repeat before the worst node fails (∞ when no cycle damages it).</summary>
        public double Repetitions => Damage > 0 ? 1 / Damage : double.PositiveInfinity;

        /// <summary>The same as running time, s.</summary>
        public double LifeSeconds { get; set; } = double.PositiveInfinity;

        /// <summary>The largest stress amplitude counted at the worst node, Pa.</summary>
        public double PeakAmplitude { get; set; }

        /// <summary>The cycles counted at the worst node (half cycles as 0.5).</summary>
        public double Cycles { get; set; }
    }

    /// <summary>
    /// [fatigue] Stress-life (S-N) fatigue of a part from its analysis frames: at each node the von Mises history is
    /// counted into cycles by rainflow (ASTM E1049-85, half cycles from the residue), each cycle's damage taken from the
    /// material's S-N line (Basquin: 0.9·UTS at 10³ cycles, the fatigue strength at 10⁷; below the endurance limit no
    /// damage for steels, the line goes on for aluminium and polymers, which have none) and summed by Miner's rule. Von
    /// Mises has no sign, so each cycle's peak is taken as a fully reversed amplitude (mean zero): on the safe side for a
    /// load that only pulls (0 → peak), exact for one that reverses. Cycles faster than the frames are not seen.
    /// </summary>
    public static class Fatigue
    {
        /// <summary>Cycles to failure at a fully reversed amplitude <paramref name="amplitude"/> (Pa); ∞ under the endurance limit.</summary>
        public static double CyclesToFailure(StructuralMaterial m, double amplitude)
        {
            if (amplitude <= 0) return double.PositiveInfinity;
            double sUlt = 0.9 * m.Ultimate, sE = m.FatigueStrength;
            if (sUlt <= sE || sE <= 0) return double.PositiveInfinity;
            if (amplitude >= m.Ultimate) return 1;
            if (amplitude < sE && m.EnduranceLimit) return double.PositiveInfinity;
            if (m.BasquinCoefficient > 0 && m.BasquinExponent < 0)   // [malzeme-editor] a measured S-N curve's fit: σa = σ'f·(2N)^b
                return Math.Max(1, 0.5 * Math.Pow(amplitude / m.BasquinCoefficient, 1 / m.BasquinExponent));
            // log N = 3 + 4 · log(sUlt / S) / log(sUlt / sE): 10³ at 0.9·UTS, 10⁷ at the fatigue strength
            double n = 3 + 4 * Math.Log(sUlt / amplitude) / Math.Log(sUlt / sE);
            return Math.Pow(10, Math.Max(0, n));
        }

        /// <summary>
        /// [fem-yorulma] The fully reversed amplitude that wears a node as a load repeated at its peak stress
        /// <paramref name="peak"/> (von Mises, Pa) does: itself for a load that reverses (± peak); for one that goes from
        /// nothing to the peak and back (0 → peak) half the peak about a mean of half the peak, by Goodman's line
        /// σar = σa/(1 − σm/σu) where the mean pulls (<paramref name="trace"/> ≥ 0, the stress's sign by its hydrostatic
        /// part) and as the amplitude alone where it presses (no credit taken for a compressive mean).
        /// </summary>
        public static double EquivalentAmplitude(StructuralMaterial m, double peak, double trace, bool pulsating)
        {
            if (!pulsating) return peak;
            double a = peak / 2;
            if (trace < 0) return a;
            return a >= m.Ultimate ? m.Ultimate : a / (1 - a / m.Ultimate);
        }

        /// <summary>
        /// [fem-yorulma] The part's life map: each node's cycles to failure (∞ under the endurance limit) when the analysed
        /// loads are repeated, 0 → peak (<paramref name="pulsating"/>) or ± peak, from its nodal stress (6 components a node).
        /// </summary>
        public static double[] LifeMap(StructuralMaterial m, double[] stress, bool pulsating, Mechanics.WeakPlanes? weak = null)
        {
            int n = stress.Length / 6;
            var life = new double[n];
            var breaks = Mechanics.BrittleStrength.Of(m);
            for (int i = 0; i < n; i++)
            {
                if (breaks is { } b)
                {
                    // [gevrek-olcut] it cracks where it is pulled: the pull that takes the same share of its strength, there and, for ± peak, back
                    var (most, least) = Mechanics.BrittleStrength.Principal(stress[6 * i], stress[6 * i + 1], stress[6 * i + 2], stress[6 * i + 3], stress[6 * i + 4], stress[6 * i + 5]);
                    double pull = m.Ultimate * (pulsating ? b.Share(most, least) : Math.Max(b.Share(most, least), b.Share(-least, -most)));
                    life[i] = CyclesToFailure(m, EquivalentAmplitude(m, pull, 1, pulsating));
                    continue;
                }

                double trace = stress[6 * i] + stress[6 * i + 1] + stress[6 * i + 2];
                life[i] = CyclesToFailure(m, EquivalentAmplitude(m, ElasticModel.VonMises(stress, i), trace, pulsating));
            }

            // [katman-dayanimi] between its layers or along its grain it wears as the whole would under what they feel: pressed, they stay shut
            var planes = weak?.Counted() ?? Array.Empty<Mechanics.Vec3>();
            double[] to = new double[6], fro = new double[6], swing = new double[6], mean = new double[6], back = pulsating || weak == null ? stress : Array.ConvertAll(stress, v => -v);
            foreach (var q in planes)
                for (int i = 0; i < n; i++)
                {
                    weak!.Felt(stress, 6 * i, q, to, 0);
                    if (!pulsating) weak.Felt(back, 6 * i, q, fro, 0);
                    for (int c = 0; c < 6; c++) (swing[c], mean[c]) = ((to[c] - fro[c]) / 2, (to[c] + fro[c]) / 2);
                    double a = ElasticModel.VonMises(swing, 0), rest = 1 - ElasticModel.VonMises(mean, 0) / m.Ultimate;
                    life[i] = Math.Min(life[i], CyclesToFailure(m, rest > 0 ? Math.Min(m.Ultimate, a / rest) : m.Ultimate));
                }

            return life;
        }

        /// <summary>
        /// [canli-mentese] Cycles to failure at a fully reversed total strain amplitude (strain-life): the elastic part the
        /// S-N line over E (Basquin, as <see cref="CyclesToFailure"/>), the plastic part Coffin–Manson's ε'f·(2N)^c
        /// (<see cref="StructuralMaterial.FatigueDuctility"/>, <see cref="StructuralMaterial.FatigueDuctilityExponent"/>):
        /// ε_a = S(N)/E + ε'f·(2N)^c, solved for N. Half a cycle (one reversal) at the least; ∞ past 10¹² cycles, and
        /// under the endurance limit for steels.
        /// </summary>
        public static double StrainLife(StructuralMaterial m, double amplitude)
        {
            if (!(amplitude > 0)) return double.PositiveInfinity;
            double sUlt = 0.9 * m.Ultimate, sE = m.FatigueStrength, slope = sUlt > sE && sE > 0 ? Math.Log10(sUlt / sE) / 4 : 0;
            if (m.EnduranceLimit && amplitude * m.E < sE) return double.PositiveInfinity;
            double Strain(double logN)
            {
                double s = Math.Min(m.Ultimate, m.BasquinCoefficient > 0 && m.BasquinExponent < 0
                    ? m.BasquinCoefficient * Math.Pow(2 * Math.Pow(10, logN), m.BasquinExponent)   // [malzeme-editor] the measured S-N curve's fit
                    : sUlt * Math.Pow(10, -(logN - 3) * slope));   // the S-N line, no higher than the strength
                return s / m.E + m.FatigueDuctility * Math.Pow(2 * Math.Pow(10, logN), m.FatigueDuctilityExponent);
            }

            double lo = Math.Log10(0.5), hi = 12;
            if (Strain(lo) <= amplitude) return 0.5;
            if (Strain(hi) > amplitude) return double.PositiveInfinity;
            for (int i = 0; i < 60; i++)
            {
                double mid = (lo + hi) / 2;
                if (Strain(mid) > amplitude) lo = mid;
                else hi = mid;
            }

            return Math.Pow(10, (lo + hi) / 2);
        }

        /// <summary>
        /// Rainflow counting of a series (ASTM E1049-85, 5.4.4): the reversals kept, ranges of three points compared, a
        /// range closed by a larger one counts a full cycle, what remains counts half cycles. Each cycle as (range, mean, count).
        /// </summary>
        public static List<(double Range, double Mean, double Count)> Rainflow(IReadOnlyList<double> series)
        {
            var cycles = new List<(double, double, double)>();
            // the reversals: the series' turning points
            var rev = new List<double>();
            foreach (double v in series)
            {
                if (rev.Count >= 1 && v == rev[rev.Count - 1]) continue;
                if (rev.Count >= 2 && (rev[rev.Count - 1] - rev[rev.Count - 2]) * (v - rev[rev.Count - 1]) > 0) rev[rev.Count - 1] = v;
                else rev.Add(v);
            }

            var stack = new List<double>();
            foreach (double p in rev)
            {
                stack.Add(p);
                while (stack.Count >= 3)
                {
                    double x = Math.Abs(stack[stack.Count - 1] - stack[stack.Count - 2]);
                    double y = Math.Abs(stack[stack.Count - 2] - stack[stack.Count - 3]);
                    if (x < y) break;
                    if (stack.Count == 3)
                    {
                        // Y contains the starting point: half a cycle, the start dropped
                        cycles.Add((y, (stack[0] + stack[1]) / 2, 0.5));
                        stack.RemoveAt(0);
                    }
                    else
                    {
                        cycles.Add((y, (stack[stack.Count - 2] + stack[stack.Count - 3]) / 2, 1.0));
                        stack.RemoveAt(stack.Count - 2);
                        stack.RemoveAt(stack.Count - 2);
                    }
                }
            }

            for (int i = 0; i + 1 < stack.Count; i++) cycles.Add((Math.Abs(stack[i + 1] - stack[i]), (stack[i + 1] + stack[i]) / 2, 0.5));
            return cycles;
        }

        /// <summary>Miner's damage of one node's von Mises history (Pa) on the material's S-N line.</summary>
        public static double Damage(StructuralMaterial m, IReadOnlyList<double> vonMises, out double peakAmplitude, out double cycles)
        {
            // from zero: the part starts unloaded, so the first rise is a cycle too
            var series = new List<double>(vonMises.Count + 1) { 0 };
            series.AddRange(vonMises);
            double d = 0;
            peakAmplitude = 0;
            cycles = 0;
            foreach (var (range, mean, count) in Rainflow(series))
            {
                // the cycle's peak (mean + half range) as a fully reversed amplitude: von Mises has no sign
                double amplitude = mean + range / 2;
                peakAmplitude = Math.Max(peakAmplitude, amplitude);
                cycles += count;
                d += count / CyclesToFailure(m, amplitude);
            }

            return d;
        }

        /// <summary>The part's fatigue from its frames: the worst node's damage and life.</summary>
        public static FatigueResult Evaluate(StructuralMaterial m, StressResult r)
        {
            var result = new FatigueResult();
            if (r.Frames.Count == 0) return result;
            int nodes = r.Frames[0].VonMises.Length;
            var history = new double[r.Frames.Count];
            for (int n = 0; n < nodes; n++)
            {
                for (int k = 0; k < r.Frames.Count; k++) history[k] = n < r.Frames[k].VonMises.Length ? r.Frames[k].VonMises[n] : 0;
                double d = Damage(m, history, out double peak, out double cycles);
                if (d > result.Damage || result.WorstNode < 0)
                {
                    result.Damage = d;
                    result.WorstNode = n;
                    result.PeakAmplitude = peak;
                    result.Cycles = cycles;
                }
            }

            double span = r.Frames[r.Frames.Count - 1].Time - r.Frames[0].Time;
            result.LifeSeconds = result.Damage > 0 && span > 0 ? span / result.Damage : double.PositiveInfinity;
            return result;
        }

        /// <summary>The report's line about it.</summary>
        public static string Describe(StructuralMaterial m, FatigueResult f)
        {
            var c = CultureInfo.InvariantCulture;
            string mpa(double pa) => (pa / 1e6).ToString("0.#", c) + " MPa";
            if (f.WorstNode < 0) return "Yorulma: değerlendirilecek kare yok.";
            if (double.IsPositiveInfinity(f.Repetitions))
                return $"Yorulma: en büyük genlik {mpa(f.PeakAmplitude)}, {m.Name} için yorulma dayanımının ({mpa(m.FatigueStrength)}) altında: sonsuz ömür.";
            string life = double.IsPositiveInfinity(f.LifeSeconds) ? "—" : FormatDuration(f.LifeSeconds);
            return $"Yorulma (S-N, rainflow, Miner): en kötü düğümde {f.Cycles.ToString("0.#", c)} döngü, en büyük genlik {mpa(f.PeakAmplitude)}, bu koşunun hasarı D = {f.Damage.ToString("0.###E+0", c)}: koşu {f.Repetitions.ToString("0.###E+0", c)} kez tekrarlanabilir (≈ {life} çalışma).";
        }

        private static string FormatDuration(double s)
        {
            var c = CultureInfo.InvariantCulture;
            if (s < 120) return s.ToString("0.#", c) + " s";
            if (s < 7200) return (s / 60).ToString("0.#", c) + " dk";
            if (s < 172800) return (s / 3600).ToString("0.#", c) + " saat";
            if (s < 3.15e7 * 2) return (s / 86400).ToString("0.#", c) + " gün";
            return s < 3.15e10 ? (s / 3.15e7).ToString("0.#", c) + " yıl" : "1000 yıldan fazla";   // (a damage of 1e-35 gave a number of 27 digits)
        }
    }

    /// <summary>
    /// [canli-mentese] A strain history counted into cycles as it comes (rainflow, ASTM E1049-85's three-point rule on the
    /// reversals so far) and its damage summed by Miner's rule on the material's strain-life
    /// (<see cref="Fatigue.StrainLife"/>): each closed cycle at its range's half, what is still open (the residue, and the
    /// way from its last reversal to now) as half cycles. A turn back smaller than <see cref="Gate"/> is not a reversal.
    /// The mean strain is not corrected for (Morrow's term left out).
    /// </summary>
    public sealed class StrainCycles
    {
        private readonly StructuralMaterial _material;
        private readonly List<double> _stack = new List<double>();
        private double _extreme;
        private int _direction;
        private double _closed, _closedCycles;

        public StrainCycles(StructuralMaterial material, double start = 0, double gate = 1e-4)
        {
            _material = material;
            Gate = gate;
            _stack.Add(start);
            _extreme = start;
        }

        /// <summary>The least turn back that counts as a reversal (strain).</summary>
        public double Gate { get; }

        /// <summary>Cycles so far: the closed ones, and half for each range still open.</summary>
        public double Cycles => _closedCycles + 0.5 * Open().Count;

        /// <summary>Miner's sum so far: one when the material has cracked through.</summary>
        public double Damage
        {
            get
            {
                double d = _closed;
                foreach (double range in Open()) d += 0.5 / Fatigue.StrainLife(_material, range / 2);
                return d;
            }
        }

        public void Add(double strain)
        {
            double last = _stack[_stack.Count - 1];
            if (_direction == 0)
            {
                if (Math.Abs(strain - last) <= Gate) return;
                _direction = Math.Sign(strain - last);
                _extreme = strain;
                return;
            }

            if ((strain - _extreme) * _direction >= 0)
            {
                _extreme = strain;
                return;
            }

            if ((_extreme - strain) * _direction <= Gate) return;
            Push(_extreme);   // it turned back: its extreme is a reversal
            _direction = -_direction;
            _extreme = strain;
        }

        private void Push(double reversal)
        {
            _stack.Add(reversal);
            while (_stack.Count >= 3)
            {
                int n = _stack.Count;
                double x = Math.Abs(_stack[n - 1] - _stack[n - 2]), y = Math.Abs(_stack[n - 2] - _stack[n - 3]);
                if (x < y) break;
                double count = n == 3 ? 0.5 : 1;   // Y holding the start: half a cycle, the start dropped
                _closed += count / Fatigue.StrainLife(_material, y / 2);
                _closedCycles += count;
                if (n == 3) _stack.RemoveAt(0);
                else _stack.RemoveRange(n - 3, 2);
            }
        }

        private List<double> Open()
        {
            var ranges = new List<double>(_stack.Count);
            for (int i = 0; i + 1 < _stack.Count; i++) ranges.Add(Math.Abs(_stack[i + 1] - _stack[i]));
            if (_direction != 0) ranges.Add(Math.Abs(_extreme - _stack[_stack.Count - 1]));
            return ranges;
        }
    }
}
