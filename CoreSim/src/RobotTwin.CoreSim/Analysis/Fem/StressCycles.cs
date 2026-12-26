using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [yorulma-cevrim] The cycles of a point's whole stress tensor over a run that repeats. Von Mises has no sign and no direction: a
    /// shaft turning under its load read two cycles a turn, and a millionth of a tremble on a part that carries 40 MPa a cycle of
    /// ±40. Cycles are counted (rainflow, ASTM E1049-85, the run closed on itself from its largest moment) on the stress deviator as seen from
    /// its largest value, where it has a sign, and from the direction it changes most in; each is worth the von Mises stress of half
    /// the difference between its two ends, and the pull between them (its mean hydrostatic part, a bar's own mean stress) takes
    /// its share by Goodman's line, as Sines has it. For a bar, a shaft or a plate loaded one way it is the textbook's σa and σm.
    /// [gevrek-yorulma] What breaks without flowing (glass, a ceramic, concrete, acrylic) wears by what opens a crack, as its life map in a
    /// study does: each end of a cycle by the pull that takes the same share of its strength (<see cref="Mechanics.BrittleStrength"/>), the
    /// swing towards that end the amplitude and what is left of it the mean, the worse of the two ends. Pressed 100 MPa and let go, glass is
    /// pulled by 6; von Mises has it swing by ±50, past its strength.
    /// </summary>
    public static class StressCycles
    {
        /// <summary>Miner's damage of one pass of a run, the largest amplitude (as a fully reversed one, Pa) and how many cycles there were.</summary>
        public readonly struct Worn
        {
            public Worn(double damage, double amplitude, double cycles)
            {
                Damage = damage;
                Amplitude = amplitude;
                Cycles = cycles;
            }

            public readonly double Damage, Amplitude, Cycles;
        }

        /// <summary>[render-bellek] What a point's cycles are counted in, for the next point: a render counts tens of thousands.</summary>
        internal sealed class Room
        {
            private readonly List<double[]> _seen = new List<double[]>();
            private double[] _own = Array.Empty<double>();

            public readonly double[] Way = new double[6];
            public readonly List<int> Turns = new List<int>(), Open = new List<int>();

            /// <summary>For the way of a count of moments (a run has two of them: all it looked at, and its samples).</summary>
            public double[] Seen(int count)
            {
                foreach (var a in _seen)
                    if (a.Length == count) return a;
                _seen.Add(new double[count]);
                return _seen[_seen.Count - 1];
            }

            /// <summary>For the samples' own stresses: never the array a way is in.</summary>
            public double[] Own(int count) => _own.Length == count ? _own : _own = new double[count];

            /// <summary>[katman-dayanimi] A point's stresses as one of its weak planes feels them.</summary>
            public double[] Felt(int count) => _felt.Length == count ? _felt : _felt = new double[count];

            private double[] _felt = Array.Empty<double>();
        }

        /// <summary>
        /// The damage of a point whose stress is <paramref name="stress"/> (6 a moment: σxx σyy σzz τxy τyz τzx, Pa) at
        /// <paramref name="count"/> moments of a run that goes round and round.
        /// </summary>
        public static Worn Of(StructuralMaterial m, double[] stress, int count) => Of(m, stress, count, new Room());

        /// <param name="felt">[katman-dayanimi] The stress is what a weak plane feels, already a share of the material's von Mises strength.</param>
        internal static Worn Of(StructuralMaterial m, double[] stress, int count, Room room, bool felt = false)
        {
            if (count < 2) return default;
            var breaks = felt ? null : Mechanics.BrittleStrength.Of(m);
            int hard = 0, far = 0;
            double most = -1;
            for (int k = 0; k < count; k++)
            {
                double v = VonMises(stress, k, -1);
                if (v > most) (most, hard) = (v, k);
            }

            most = -1;
            for (int k = 0; k < count; k++)
            {
                double v = VonMises(stress, k, hard);
                if (v > most) (most, far) = (v, k);
            }

            if (!(most > 0)) return default;   // it stands as it is: nothing wears
            var first = Along(m, breaks, stress, count, hard, hard, -1, room);
            var second = Along(m, breaks, stress, count, hard, hard, far, room);
            return second.Damage > first.Damage || second.Damage == first.Damage && second.Amplitude > first.Amplitude ? second : first;
        }

        /// <summary>The von Mises stress of a moment, or of the difference of two (<paramref name="less"/> −1: none).</summary>
        private static double VonMises(double[] s, int k, int less)
        {
            double V(int c) => s[6 * k + c] - (less >= 0 ? s[6 * less + c] : 0);
            double x = V(0), y = V(1), z = V(2), a = V(3), b = V(4), d = V(5);
            return Math.Sqrt(0.5 * ((x - y) * (x - y) + (y - z) * (y - z) + (z - x) * (z - x)) + 3 * (a * a + b * b + d * d));
        }

        /// <summary>[gevrek-yorulma] The fully reversed pull that wears a brittle point as a cycle does, seen from its end <paramref name="i"/> (the other: <paramref name="j"/>).</summary>
        private static double Pulled(Mechanics.BrittleStrength b, double[] s, int i, int j)
        {
            double Pull(double by, double less)
            {
                double V(int c) => by * s[6 * i + c] - less * s[6 * j + c];
                var (most, least) = Mechanics.BrittleStrength.Principal(V(0), V(1), V(2), V(3), V(4), V(5));
                return b.Pulled * b.Share(most, least);
            }

            return b.Reversed(Pull(0.5, 0.5), Pull(1, 0));
        }

        /// <summary>The cycles of the deviator along one direction of its space: that of moment <paramref name="at"/>, less that of <paramref name="from"/> (−1: none).</summary>
        private static Worn Along(StructuralMaterial m, Mechanics.BrittleStrength? breaks, double[] s, int count, int start, int at, int from, Room room)
        {
            var way = room.Way;
            for (int c = 0; c < 6; c++) way[c] = s[6 * at + c] - (from >= 0 ? s[6 * from + c] : 0);
            double mean = (way[0] + way[1] + way[2]) / 3;
            for (int c = 0; c < 3; c++) way[c] -= mean;
            var seen = room.Seen(count);
            for (int k = 0; k < count; k++)
                seen[k] = way[0] * s[6 * k] + way[1] * s[6 * k + 1] + way[2] * s[6 * k + 2] + 2 * (way[3] * s[6 * k + 3] + way[4] * s[6 * k + 4] + way[5] * s[6 * k + 5]);

            double damage = 0, amplitude = 0, cycles = 0;
            void Cycle(int i, int j, double part)
            {
                double a = VonMises(s, i, j) / 2, pull = (s[6 * i] + s[6 * i + 1] + s[6 * i + 2] + s[6 * j] + s[6 * j + 1] + s[6 * j + 2]) / 2;
                if (!(a > 0)) return;
                double reversed = breaks is { } b ? Math.Max(Pulled(b, s, i, j), Pulled(b, s, j, i)) : pull <= 0 ? a : pull >= m.Ultimate ? m.Ultimate : Math.Min(m.Ultimate, a / (1 - pull / m.Ultimate));
                amplitude = Math.Max(amplitude, reversed);
                cycles += part;
                damage += part / Fatigue.CyclesToFailure(m, reversed);
            }

            // the turning points from the largest moment round to it again; a turn back of a ten-thousandth of the whole way is none
            double gate = 1e-4 * (System.Linq.Enumerable.Max(seen) - System.Linq.Enumerable.Min(seen));
            List<int> turns = room.Turns, open = room.Open;
            turns.Clear();
            turns.Add(start);
            for (int q = 1; q <= count; q++)
            {
                int k = (start + q) % count;
                int last = turns[turns.Count - 1];
                if (turns.Count >= 2 && (seen[last] - seen[turns[turns.Count - 2]]) * (seen[k] - seen[last]) > 0) turns[turns.Count - 1] = k;
                else if (Math.Abs(seen[k] - seen[last]) > gate) turns.Add(k);
            }

            open.Clear();
            foreach (int p in turns)
            {
                open.Add(p);
                while (open.Count >= 3)
                {
                    int n = open.Count;
                    double x = Math.Abs(seen[open[n - 1]] - seen[open[n - 2]]), y = Math.Abs(seen[open[n - 2]] - seen[open[n - 3]]);
                    if (x < y) break;
                    Cycle(open[n - 2], open[n - 3], n == 3 ? 0.5 : 1);
                    if (n == 3) open.RemoveAt(0);
                    else open.RemoveRange(n - 3, 2);
                }
            }

            for (int i = 0; i + 1 < open.Count; i++) Cycle(open[i], open[i + 1], 0.5);
            return new Worn(damage, amplitude, cycles);
        }
    }
}
