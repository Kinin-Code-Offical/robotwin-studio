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
        /// <summary>
        /// [kilit-sikisma] A push that others all but balance: one that moves less than this of what it moves by itself is held by how the parts give where they touch, not by
        /// what they weigh, and that is far more (some hundredths of it, over a substep). A part on a ramp against a wall was held by four points that together moved it as a weight of
        /// 25 000 t would: to stop the last micrometre a second they were asked for three thousand times its weight, and it kept that.
        /// </summary>
        private const double AllButBalanced = 1e-5;

        /// <summary>What pushes along some lines give the speeds along them, and which of them were solved together lately.</summary>
        private sealed class PushSets
        {
            private const int Most = 8;

            private sealed class Set
            {
                public ulong Key;
                public int Rank;
                public double[] Y = Array.Empty<double>();   // L·(Lᵀ·L)⁻¹ of K's factor L, by columns
            }

            private readonly Set?[] _sets = new Set?[Most];
            private int _count, _next;
            private double[] _f = Array.Empty<double>();   // (while one is made)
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

            /// <summary>The same, its <see cref="K"/> to be filled in for the rows of a set before that is asked for.</summary>
            public void Restart(int wide)
            {
                Wide = wide;
                Grow(ref K, wide * wide);
                Forget();
            }

            public bool Knows(ulong key) => Find(key) != null;

            /// <summary>What of the push <paramref name="p"/> gives any speed, into <paramref name="x"/>: the least that gives what it does. Whether some of it gave none.</summary>
            public bool Least(ulong key, Span<int> rows, double least, Span<double> p, Span<double> x)
            {
                int m = rows.Length;
                Span<double> r = stackalloc double[m];
                for (int i = 0; i < m; i++)
                {
                    double s = 0;
                    for (int j = 0; j < m; j++) s += K[rows[i] * Wide + rows[j]] * p[j];
                    r[i] = s;
                }

                Solve(key, rows, default, least, r, x);
                return Find(key)!.Rank < m;
            }

            private Set? Find(ulong key)
            {
                for (int i = 0; i < _count; i++)
                    if (_sets[i]!.Key == key) return _sets[i];
                return null;
            }

            /// <summary>
            /// The least push <paramref name="x"/> along <paramref name="rows"/> that leaves the least of the speed <paramref name="r"/> to give. K = L·Lᵀ, L as wide
            /// as what these pushes can move (what rounding leaves of the rest would be taken for a speed a huge push gives): x = L·(Lᵀ·L)⁻²·Lᵀ·r,
            /// and that is Y·Yᵀ·r with Y = L·(Lᵀ·L)⁻¹: made once, two short runs a column each time.
            /// What no push of theirs can give, a gear closing its error under wheels that stand, is left, and winds up nothing.
            /// Each gives by <paramref name="own"/> besides (none: rigid); what gives less than <paramref name="least"/> is nothing but rounding, and what the
            /// others all but balance (<see cref="AllButBalanced"/>) is theirs.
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

                x.Slice(0, m).Clear();
                for (int c = 0; c < set.Rank; c++)
                {
                    ref double y = ref set.Y[c * m];
                    BandRows.Take(ref x[0], ref y, -BandRows.Dot(ref y, ref r[0], m), m);
                }
            }

            private void Factor(Set to, Span<int> rows, Span<double> own, double least)
            {
                int m = rows.Length, k = 0;
                Grow(ref to.Y, m * m);
                Grow(ref _f, m * m);
                double[] l = to.Y, f = _f;
                Span<double> left = stackalloc double[m], ends = stackalloc double[m];
                for (int i = 0; i < m; i++)
                {
                    left[i] = K[rows[i] * (Wide + 1)] + (own.Length > 0 ? own[i] : 0);
                    ends[i] = Math.Max(least, AllButBalanced * left[i]);
                }

                for (; k < m; k++)   // (L, by columns; by the stiffest left each time)
                {
                    int at = -1;
                    for (int i = 0; i < m; i++) if (left[i] > ends[i] && (at < 0 || left[i] > left[at])) at = i;
                    if (at < 0) break;
                    double over = 1 / Math.Sqrt(left[at]);
                    var column = l.AsSpan(k * m, m);
                    var gives = K.AsSpan(rows[at] * Wide, Wide);
                    for (int i = 0; i < m; i++) column[i] = gives[rows[i]];
                    if (own.Length > 0) column[at] += own[at];
                    for (int c = 0; c < k; c++) BandRows.Take(ref column[0], ref l[c * m], l[c * m + at], m);
                    for (int i = 0; i < m; i++)
                    {
                        column[i] *= over;
                        left[i] -= column[i] * column[i];
                    }

                    left[at] = 0;
                }

                for (int a = 0; a < k; a++)   // F·Fᵀ = Lᵀ·L (1 over its pivots), and L·F⁻ᵀ
                {
                    ref double column = ref l[a * m];
                    for (int b = 0; b <= a; b++)
                    {
                        double s = BandRows.Dot(ref l[a * m], ref l[b * m], m);   // (against what is made already: L·F⁻ᵀ, so F's own entry)
                        if (b < a)
                        {
                            f[a * k + b] = s;
                            BandRows.Take(ref column, ref l[b * m], s, m);
                        }
                        else f[a * k + a] = 1 / Math.Sqrt(s);
                    }

                    for (int i = 0; i < m; i++) l[a * m + i] *= f[a * k + a];
                }

                for (int a = k - 1; a >= 0; a--)   // and that by F⁻¹: L·(Lᵀ·L)⁻¹
                {
                    for (int b = a + 1; b < k; b++) BandRows.Take(ref l[a * m], ref l[b * m], f[b * k + a], m);
                    for (int i = 0; i < m; i++) l[a * m + i] *= f[a * k + a];
                }

                to.Rank = k;
            }
        }
    }
}
