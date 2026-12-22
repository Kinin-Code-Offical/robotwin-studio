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
    }
}
