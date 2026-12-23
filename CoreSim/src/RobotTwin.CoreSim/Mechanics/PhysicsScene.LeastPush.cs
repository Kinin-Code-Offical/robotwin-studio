using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [en-az-itis] Many contacts of one chain, pushing at once: what gives the speeds asked of them, and of all the ways to do it the one that
    /// pushes least. Four wheels stand on more points than it takes to carry a car, and are geared to more than it takes to hold it: solved
    /// one after the other, each found what the one before had left, and what they pushed against each other stayed.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>What pushes along some lines give the speeds along them, and which of them were solved together lately.</summary>
        private sealed class PushSets
        {
            private const int Most = 8;

            private sealed class Set
            {
                public ulong Key;
                public int Rank;
                public double[] L = Array.Empty<double>(), S = Array.Empty<double>();   // K's factor (a row a push), as wide as its rank, and that of its square
            }

            private readonly Set?[] _sets = new Set?[Most];
            private int _count, _next;
            public double[] K = Array.Empty<double>();   // NaN: not worked out yet
            public int Wide;

            /// <summary>Nothing known of it: <paramref name="wide"/> pushes.</summary>
            public void Start(int wide)
            {
                Wide = wide;
                Grow(ref K, wide * wide);
                Array.Fill(K, double.NaN, 0, wide * wide);
                Forget();
            }

            public void Forget() => _count = _next = 0;

            /// <summary>A push goes another way now.</summary>
            public void Changed(int row)
            {
                for (int i = 0; i < Wide; i++) K[row * Wide + i] = K[i * Wide + row] = double.NaN;
                Forget();
            }

            public bool Knows(ulong key) => Find(key) != null;

            private Set? Find(ulong key)
            {
                for (int i = 0; i < _count; i++)
                    if (_sets[i]!.Key == key) return _sets[i];
                return null;
            }

            /// <summary>
            /// The least push <paramref name="x"/> along <paramref name="rows"/> that leaves the least of the speed <paramref name="r"/> to give. K = L·Lᵀ, L as wide
            /// as what these pushes can move (what rounding leaves of the rest would be taken for a speed a huge push gives): x = L·(Lᵀ·L)⁻²·Lᵀ·r.
            /// What no push of theirs can give, a gear closing its error under wheels that stand, is left, and winds up nothing.
            /// Each gives by <paramref name="own"/> besides (none: rigid); what gives less than <paramref name="least"/> is nothing but rounding.
            /// </summary>
            public void Solve(ulong key, Span<int> rows, Span<double> own, double least, Span<double> r, Span<double> x)
            {
                int m = rows.Length;
                var set = Find(key);
                if (set == null)
                {
                    int at = _count < Most ? _count++ : _next++ % Most;
                    set = _sets[at] ??= new Set();
                    set.Key = key;
                    Factor(set, rows, own, least);
                }

                int k = set.Rank;
                double[] l = set.L, f = set.S;
                Span<double> y = stackalloc double[k];
                y.Clear();
                for (int i = 0; i < m; i++)
                    if (r[i] != 0) for (int c = 0; c < k; c++) y[c] += l[i * k + c] * r[i];
                for (int twice = 0; twice < 2; twice++)
                {
                    for (int a = 0; a < k; a++)
                    {
                        double s = y[a];
                        for (int b = 0; b < a; b++) s -= f[a * k + b] * y[b];
                        y[a] = s * f[a * k + a];
                    }

                    for (int a = k - 1; a >= 0; a--)
                    {
                        double s = y[a];
                        for (int b = a + 1; b < k; b++) s -= f[b * k + a] * y[b];
                        y[a] = s * f[a * k + a];
                    }
                }

                for (int i = 0; i < m; i++)
                {
                    double s = 0;
                    for (int c = 0; c < k; c++) s += l[i * k + c] * y[c];
                    x[i] = s;
                }
            }

            private void Factor(Set to, Span<int> rows, Span<double> own, double least)
            {
                int m = rows.Length, k = 0;
                Grow(ref to.L, 2 * m * m);
                Grow(ref to.S, m * m);
                double[] l = to.L, f = to.S;
                Span<double> left = stackalloc double[m];
                for (int i = 0; i < m; i++) left[i] = K[rows[i] * (Wide + 1)] + (own.Length > 0 ? own[i] : 0);
                for (int o = m * m; k < m; k++)   // (as columns of m, behind; by the stiffest left each time)
                {
                    int at = 0;
                    for (int i = 1; i < m; i++) if (left[i] > left[at]) at = i;
                    if (!(left[at] > least)) break;
                    double over = 1 / Math.Sqrt(left[at]);
                    for (int i = 0; i < m; i++)
                    {
                        double s = K[rows[i] * Wide + rows[at]] + (i == at && own.Length > 0 ? own[i] : 0);
                        for (int c = 0; c < k; c++) s -= l[o + c * m + i] * l[o + c * m + at];
                        l[o + k * m + i] = s * over;
                        left[i] -= s * over * s * over;
                    }

                    left[at] = 0;
                }

                for (int i = 0; i < m; i++)
                    for (int c = 0; c < k; c++) l[i * k + c] = l[m * m + c * m + i];
                for (int a = 0; a < k; a++)
                    for (int b = 0; b <= a; b++)
                    {
                        double s = 0;
                        for (int i = 0; i < m; i++) s += l[i * k + a] * l[i * k + b];
                        for (int c = 0; c < b; c++) s -= f[a * k + c] * f[b * k + c];
                        f[a * k + b] = a == b ? 1 / Math.Sqrt(s) : s * f[b * k + b];
                    }

                to.Rank = k;
            }
        }
    }
}
