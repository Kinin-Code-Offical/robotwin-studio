using System.Runtime.CompilerServices;
#if NET7_0_OR_GREATER
using System.Runtime.Intrinsics;
#endif

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [zincir-serit] The two sums a band's factor is made and solved with, four lanes at a time. A chain's factor lies by rows, unit i's
    /// entries [i − Band … i] in order from i·(Band + 1), the last one 1 over the pivot: a row against a row (or against a right side)
    /// is then two runs of memory, and so is a row taken from one. A car's one chain of 30 units is solved 40 times a substep and
    /// factored twice, which entry by entry took a third of the scene's step. The lanes are added the same way whatever the
    /// processor's own width is, and without them (netstandard) the sums are the same to the bit.
    /// </summary>
    internal static class BandRows
    {
        /// <summary>Σ a·b over <paramref name="n"/> entries.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double Dot(ref double a, ref double b, int n)
        {
            double sum = 0;
            int k = 0;
            if (n >= 4)
            {
#if NET7_0_OR_GREATER
                var s = Vector256.LoadUnsafe(ref a) * Vector256.LoadUnsafe(ref b);
                for (k = 4; k + 4 <= n; k += 4) s += Vector256.LoadUnsafe(ref a, (nuint)k) * Vector256.LoadUnsafe(ref b, (nuint)k);
                var half = s.GetLower() + s.GetUpper();
                sum = half.GetElement(0) + half.GetElement(1);
#else
                double s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                for (; k + 4 <= n; k += 4)
                {
                    s0 += Unsafe.Add(ref a, k) * Unsafe.Add(ref b, k);
                    s1 += Unsafe.Add(ref a, k + 1) * Unsafe.Add(ref b, k + 1);
                    s2 += Unsafe.Add(ref a, k + 2) * Unsafe.Add(ref b, k + 2);
                    s3 += Unsafe.Add(ref a, k + 3) * Unsafe.Add(ref b, k + 3);
                }

                sum = (s0 + s2) + (s1 + s3);
#endif
            }

            for (; k < n; k++) sum += Unsafe.Add(ref a, k) * Unsafe.Add(ref b, k);
            return sum;
        }

        /// <summary>Σ row·a and Σ row·b, each as <see cref="Dot"/> gives it.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static (double A, double B) Dot(ref double row, ref double a, ref double b, int n)
        {
#if NET7_0_OR_GREATER
            double sa = 0, sb = 0;
            int k = 0;
            if (n >= 4)
            {
                var r = Vector256.LoadUnsafe(ref row);
                var va = r * Vector256.LoadUnsafe(ref a);
                var vb = r * Vector256.LoadUnsafe(ref b);
                for (k = 4; k + 4 <= n; k += 4)
                {
                    r = Vector256.LoadUnsafe(ref row, (nuint)k);
                    va += r * Vector256.LoadUnsafe(ref a, (nuint)k);
                    vb += r * Vector256.LoadUnsafe(ref b, (nuint)k);
                }

                var ha = va.GetLower() + va.GetUpper();
                var hb = vb.GetLower() + vb.GetUpper();
                (sa, sb) = (ha.GetElement(0) + ha.GetElement(1), hb.GetElement(0) + hb.GetElement(1));
            }

            for (; k < n; k++)
            {
                sa += Unsafe.Add(ref row, k) * Unsafe.Add(ref a, k);
                sb += Unsafe.Add(ref row, k) * Unsafe.Add(ref b, k);
            }

            return (sa, sb);
#else
            return (Dot(ref row, ref a, n), Dot(ref row, ref b, n));
#endif
        }

        /// <summary>to −= c·from over <paramref name="n"/> entries.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Take(ref double to, ref double from, double c, int n)
        {
            int k = 0;
#if NET7_0_OR_GREATER
            var by = Vector256.Create(c);
            for (; k + 4 <= n; k += 4)
                (Vector256.LoadUnsafe(ref to, (nuint)k) - by * Vector256.LoadUnsafe(ref from, (nuint)k)).StoreUnsafe(ref to, (nuint)k);
#endif
            for (; k < n; k++) Unsafe.Add(ref to, k) -= c * Unsafe.Add(ref from, k);
        }

        /// <summary>to += Σ by[i]·from[i] over the first <paramref name="count"/> rows of <paramref name="from"/> (<paramref name="n"/> entries each), one after another as <see cref="Take"/> would.</summary>
        public static void Add(ref double to, ref double from, ref double by, int count, int n)
        {
            int k = 0;
#if NET7_0_OR_GREATER
            for (; k + 8 <= n; k += 8)
            {
                Vector256<double> s = Vector256.LoadUnsafe(ref to, (nuint)k), t = Vector256.LoadUnsafe(ref to, (nuint)k + 4);
                for (int i = 0, at = k; i < count; i++, at += n)
                {
                    var b = Vector256.Create(Unsafe.Add(ref by, i));
                    s += b * Vector256.LoadUnsafe(ref from, (nuint)at);
                    t += b * Vector256.LoadUnsafe(ref from, (nuint)at + 4);
                }

                s.StoreUnsafe(ref to, (nuint)k);
                t.StoreUnsafe(ref to, (nuint)k + 4);
            }

            for (; k + 4 <= n; k += 4)
            {
                var s = Vector256.LoadUnsafe(ref to, (nuint)k);
                for (int i = 0, at = k; i < count; i++, at += n) s += Vector256.Create(Unsafe.Add(ref by, i)) * Vector256.LoadUnsafe(ref from, (nuint)at);
                s.StoreUnsafe(ref to, (nuint)k);
            }
#endif
            for (; k < n; k++)
            {
                double s = Unsafe.Add(ref to, k);
                for (int i = 0, at = k; i < count; i++, at += n) s += Unsafe.Add(ref by, i) * Unsafe.Add(ref from, at);
                Unsafe.Add(ref to, k) = s;
            }
        }

        /// <summary>
        /// Four rows at once, each of <paramref name="n"/> entries: row i = Σ by[q·wide + i]·from[q], over the six rows of <paramref name="from"/> (n apart), or added to what is
        /// there with <paramref name="more"/>; each entry as <see cref="Add"/> has it.
        /// </summary>
        public static void FourRows(ref double t0, ref double t1, ref double t2, ref double t3, ref double from, ref double by, int wide, int n, bool more)
        {
            int k = 0;
#if NET7_0_OR_GREATER
            for (; k + 8 <= n; k += 8)
            {
                Vector256<double> a0, a1, b0, b1, c0, c1, d0, d1;
                if (more)
                {
                    (a0, a1) = (Vector256.LoadUnsafe(ref t0, (nuint)k), Vector256.LoadUnsafe(ref t0, (nuint)k + 4));
                    (b0, b1) = (Vector256.LoadUnsafe(ref t1, (nuint)k), Vector256.LoadUnsafe(ref t1, (nuint)k + 4));
                    (c0, c1) = (Vector256.LoadUnsafe(ref t2, (nuint)k), Vector256.LoadUnsafe(ref t2, (nuint)k + 4));
                    (d0, d1) = (Vector256.LoadUnsafe(ref t3, (nuint)k), Vector256.LoadUnsafe(ref t3, (nuint)k + 4));
                }
                else a0 = a1 = b0 = b1 = c0 = c1 = d0 = d1 = Vector256<double>.Zero;
                ref double row = ref Unsafe.Add(ref from, k);
                ref double times = ref by;
                for (int q = 0; q < 6; q++)
                {
                    Vector256<double> u = Vector256.LoadUnsafe(ref row), v = Vector256.LoadUnsafe(ref row, 4), x = Vector256.Create(times);
                    a0 += x * u;
                    a1 += x * v;
                    x = Vector256.Create(Unsafe.Add(ref times, 1));
                    b0 += x * u;
                    b1 += x * v;
                    x = Vector256.Create(Unsafe.Add(ref times, 2));
                    c0 += x * u;
                    c1 += x * v;
                    x = Vector256.Create(Unsafe.Add(ref times, 3));
                    d0 += x * u;
                    d1 += x * v;
                    row = ref Unsafe.Add(ref row, n);
                    times = ref Unsafe.Add(ref times, wide);
                }

                a0.StoreUnsafe(ref t0, (nuint)k);
                a1.StoreUnsafe(ref t0, (nuint)k + 4);
                b0.StoreUnsafe(ref t1, (nuint)k);
                b1.StoreUnsafe(ref t1, (nuint)k + 4);
                c0.StoreUnsafe(ref t2, (nuint)k);
                c1.StoreUnsafe(ref t2, (nuint)k + 4);
                d0.StoreUnsafe(ref t3, (nuint)k);
                d1.StoreUnsafe(ref t3, (nuint)k + 4);
            }
#endif
            for (; k < n; k++)
            {
                One(ref t0, ref from, ref by);
                One(ref t1, ref from, ref Unsafe.Add(ref by, 1));
                One(ref t2, ref from, ref Unsafe.Add(ref by, 2));
                One(ref t3, ref from, ref Unsafe.Add(ref by, 3));
            }

            void One(ref double to, ref double rows, ref double times)
            {
                double s = more ? Unsafe.Add(ref to, k) : 0;
                for (int q = 0; q < 6; q++) s += Unsafe.Add(ref times, q * wide) * Unsafe.Add(ref rows, q * n + k);
                Unsafe.Add(ref to, k) = s;
            }
        }

        /// <summary>For each of four rows' six entries, Σ of them times <paramref name="lines"/>' six (<paramref name="wide"/> apart), over the runs of four of [from, end): into four rows, or added to what is there.</summary>
        public static void FourSums(ref double t0, ref double t1, ref double t2, ref double t3, ref double g0, ref double g1, ref double g2, ref double g3, ref double lines, int wide, int from, int end, bool more)
        {
#if NET7_0_OR_GREATER
            for (int r = from; r < end; r += 4)
            {
                Vector256<double> a, b, c, d;
                if (more) (a, b, c, d) = (Vector256.LoadUnsafe(ref t0, (nuint)r), Vector256.LoadUnsafe(ref t1, (nuint)r), Vector256.LoadUnsafe(ref t2, (nuint)r), Vector256.LoadUnsafe(ref t3, (nuint)r));
                else a = b = c = d = Vector256<double>.Zero;
                ref double line = ref Unsafe.Add(ref lines, r);
                for (int q = 0; q < 6; q++)
                {
                    var v = Vector256.LoadUnsafe(ref line);
                    a += Vector256.Create(Unsafe.Add(ref g0, q)) * v;
                    b += Vector256.Create(Unsafe.Add(ref g1, q)) * v;
                    c += Vector256.Create(Unsafe.Add(ref g2, q)) * v;
                    d += Vector256.Create(Unsafe.Add(ref g3, q)) * v;
                    line = ref Unsafe.Add(ref line, wide);
                }

                a.StoreUnsafe(ref t0, (nuint)r);
                b.StoreUnsafe(ref t1, (nuint)r);
                c.StoreUnsafe(ref t2, (nuint)r);
                d.StoreUnsafe(ref t3, (nuint)r);
            }
#else
            One(ref t0, ref g0, ref lines);
            One(ref t1, ref g1, ref lines);
            One(ref t2, ref g2, ref lines);
            One(ref t3, ref g3, ref lines);

            void One(ref double to, ref double g, ref double line)
            {
                for (int r = from; r < end; r++)
                {
                    double s = more ? Unsafe.Add(ref to, r) : 0;
                    for (int q = 0; q < 6; q++) s += Unsafe.Add(ref g, q) * Unsafe.Add(ref line, q * wide + r);
                    Unsafe.Add(ref to, r) = s;
                }
            }
#endif
        }

        /// <summary>to −= Σ by[i]·from[i], as <see cref="Add"/>.</summary>
        public static void TakeRows(ref double to, ref double from, ref double by, int count, int n)
        {
            int k = 0;
#if NET7_0_OR_GREATER
            for (; k + 8 <= n; k += 8)
            {
                Vector256<double> s = Vector256.LoadUnsafe(ref to, (nuint)k), t = Vector256.LoadUnsafe(ref to, (nuint)k + 4);
                for (int i = 0, at = k; i < count; i++, at += n)
                {
                    var b = Vector256.Create(Unsafe.Add(ref by, i));
                    s -= b * Vector256.LoadUnsafe(ref from, (nuint)at);
                    t -= b * Vector256.LoadUnsafe(ref from, (nuint)at + 4);
                }

                s.StoreUnsafe(ref to, (nuint)k);
                t.StoreUnsafe(ref to, (nuint)k + 4);
            }

            for (; k + 4 <= n; k += 4)
            {
                var s = Vector256.LoadUnsafe(ref to, (nuint)k);
                for (int i = 0, at = k; i < count; i++, at += n) s -= Vector256.Create(Unsafe.Add(ref by, i)) * Vector256.LoadUnsafe(ref from, (nuint)at);
                s.StoreUnsafe(ref to, (nuint)k);
            }
#endif
            for (; k < n; k++)
            {
                double s = Unsafe.Add(ref to, k);
                for (int i = 0, at = k; i < count; i++, at += n) s -= Unsafe.Add(ref by, i) * Unsafe.Add(ref from, at);
                Unsafe.Add(ref to, k) = s;
            }
        }

        /// <summary>
        /// to −= Σ rowᵀ·row over <paramref name="count"/> rows of <paramref name="n"/> entries, to n by n and the same across its diagonal: each entry as taking the rows from it one after
        /// another leaves it, to the bit, sixteen at a time and one half only.
        /// </summary>
        public static void TakeSquare(ref double to, ref double rows, int count, int n)
        {
            int k = 0;
#if NET7_0_OR_GREATER
            for (; k + 4 <= n; k += 4)
            {
                ref double r0 = ref Unsafe.Add(ref to, k * n), r1 = ref Unsafe.Add(ref r0, n), r2 = ref Unsafe.Add(ref r1, n), r3 = ref Unsafe.Add(ref r2, n);
                int c = k;
                for (; c + 4 <= n; c += 4)
                {
                    Vector256<double> a = Vector256.LoadUnsafe(ref r0, (nuint)c), b = Vector256.LoadUnsafe(ref r1, (nuint)c), d = Vector256.LoadUnsafe(ref r2, (nuint)c), e = Vector256.LoadUnsafe(ref r3, (nuint)c);
                    ref double row = ref rows;
                    for (int i = 0; i < count; i++)
                    {
                        var v = Vector256.LoadUnsafe(ref row, (nuint)c);
                        a -= Vector256.Create(Unsafe.Add(ref row, k)) * v;
                        b -= Vector256.Create(Unsafe.Add(ref row, k + 1)) * v;
                        d -= Vector256.Create(Unsafe.Add(ref row, k + 2)) * v;
                        e -= Vector256.Create(Unsafe.Add(ref row, k + 3)) * v;
                        row = ref Unsafe.Add(ref row, n);
                    }

                    a.StoreUnsafe(ref r0, (nuint)c);
                    b.StoreUnsafe(ref r1, (nuint)c);
                    d.StoreUnsafe(ref r2, (nuint)c);
                    e.StoreUnsafe(ref r3, (nuint)c);
                }

                for (; c < n; c++)
                    for (int q = k; q < k + 4; q++) One(ref to, ref rows, q, c);
            }
#endif
            for (; k < n; k++)
                for (int c = k; c < n; c++) One(ref to, ref rows, k, c);
            for (k = 1; k < n; k++)
                for (int c = 0; c < k; c++) Unsafe.Add(ref to, k * n + c) = Unsafe.Add(ref to, c * n + k);

            void One(ref double to, ref double rows, int k, int c)
            {
                double s = Unsafe.Add(ref to, k * n + c);
                for (int i = 0, at = 0; i < count; i++, at += n) s -= Unsafe.Add(ref rows, at + k) * Unsafe.Add(ref rows, at + c);
                Unsafe.Add(ref to, k * n + c) = s;
            }
        }

        /// <summary>to ·= c over <paramref name="n"/> entries.</summary>
        public static void Scale(ref double to, double c, int n)
        {
            int k = 0;
#if NET7_0_OR_GREATER
            var by = Vector256.Create(c);
            for (; k + 4 <= n; k += 4) (Vector256.LoadUnsafe(ref to, (nuint)k) * by).StoreUnsafe(ref to, (nuint)k);
#endif
            for (; k < n; k++) Unsafe.Add(ref to, k) *= c;
        }
    }
}
