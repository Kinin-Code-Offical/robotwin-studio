#if NET7_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [kesit-hiz] The section's plain cells four at a time (Vector256&lt;double&gt;), as Lbm3D.Simd.cs does the box's: a run of four
    /// fluid cells with fluid all round them and no wall on their links pulls, collides and writes in vector lanes. Every lane does
    /// the scalar path's operations in the scalar path's order, in double precision (what is multiplied by 0 or ±1 there is left out or
    /// its sign changed, which rounds nothing), so the results are the same bit for bit; walls, edges and links keep the scalar path.
    /// </summary>
    public sealed partial class Lbm2D
    {
        /// <summary>[kesit-hiz] Whether the plain cells go four at a time where the processor can (off: the scalar path everywhere, for comparison).</summary>
        public static bool UseSimd { get; set; } = true;

        private static bool SimdReady => UseSimd && Vector256.IsHardwareAccelerated;

        /// <summary>Whether cells i … i+3 and all round them are fluid, with no wall on a link of theirs (cells i+4, i+5, i+6 are in their row).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Plain4(bool[] solid, int[]? wallBase, int nx, int i)
        {
            const ulong six = 0x0000FFFFFFFFFFFFUL;   // cells i−1 … i+4 of a row, a byte each
            ulong any = Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<bool, byte>(ref solid[i - nx - 1]))
                        | Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<bool, byte>(ref solid[i - 1]))
                        | Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<bool, byte>(ref solid[i + nx - 1]));
            if ((any & six) != 0) return false;
            return wallBase == null || Vector128.EqualsAll(Vector128.LoadUnsafe(ref wallBase[i]), Vector128.Create(-1));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> Load4(float[] a, int at)
        {
            var f = Vector128.LoadUnsafe(ref a[at]);
            return Vector256.Create(Vector128.WidenLower(f), Vector128.WidenUpper(f));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Store4(float[] a, int at, Vector256<double> v) => Vector128.Narrow(v.GetLower(), v.GetUpper()).StoreUnsafe(ref a[at]);

        /// <summary>Pull, collide (regularised) and write cells i … i+3, all plain; <paramref name="les"/> is 18·√2·C_s² (0: no eddy viscosity).</summary>
        private static void Collide4(float[] src, float[] dst, int n, int nx, int i, double tau0, double les, double fxB, double fyB,
            float[] rhoA, float[] uxA, float[] uyA)
        {
            var f0 = Load4(src, i);
            var f1 = Load4(src, n + i - 1);
            var f2 = Load4(src, 2 * n + i - nx);
            var f3 = Load4(src, 3 * n + i + 1);
            var f4 = Load4(src, 4 * n + i + nx);
            var f5 = Load4(src, 5 * n + i - nx - 1);
            var f6 = Load4(src, 6 * n + i - nx + 1);
            var f7 = Load4(src, 7 * n + i + nx + 1);
            var f8 = Load4(src, 8 * n + i + nx - 1);
            var rho = f0 + f1 + f2 + f3 + f4 + f5 + f6 + f7 + f8;
            var ux = (f1 - f3 + f5 - f6 - f7 + f8) / rho;
            var uy = (f2 - f4 + f5 + f6 - f7 - f8) / rho;

            Equilibria(rho, ux, uy, out var e0, out var e1, out var e2, out var e3, out var e4, out var e5, out var e6, out var e7, out var e8);
            var n5 = f5 - e5;
            var n6 = f6 - e6;
            var n7 = f7 - e7;
            var n8 = f8 - e8;
            var pxx = f1 - e1 + (f3 - e3) + n5 + n6 + n7 + n8;
            var pyy = f2 - e2 + (f4 - e4) + n5 + n6 + n7 + n8;
            var pxy = n5 - n6 + n7 - n8;

            var two = Vector256.Create(2.0);
            var half = Vector256.Create(0.5);
            var t0 = Vector256.Create(tau0);
            var tau = t0;
            if (les > 0)
            {
                var qn = Vector256.Sqrt(pxx * pxx + pyy * pyy + two * pxy * pxy);
                tau = half * (t0 + Vector256.Sqrt(t0 * t0 + Vector256.Create(les) * qn / rho));
            }

            var keep = Vector256<double>.One - Vector256<double>.One / tau;
            var three = Vector256.Create(3.0);
            var fourHalf = Vector256.Create(4.5);
            var along = Vector256.Create(1 - 1.0 / 3);
            var across = Vector256.Create(0 - 1.0 / 3);
            var rest = Vector256.Create(W[0]);
            var axis = Vector256.Create(W[1]);
            var diagonal = Vector256.Create(W[5]);
            bool forced = fxB != 0 || fyB != 0;
            if (forced)
            {
                // the body force by the equilibrium's shift, as the scalar path: the second moment anew, and the momentum it carries
                var (bx, by) = (Vector256.Create(fxB), Vector256.Create(fyB));
                var uex = ux + tau * bx / rho;
                var uey = uy + tau * by / rho;
                Equilibria(rho, uex, uey, out e0, out e1, out e2, out e3, out e4, out e5, out e6, out e7, out e8);
                n5 = f5 - e5;
                n6 = f6 - e6;
                n7 = f7 - e7;
                n8 = f8 - e8;
                pxx = f1 - e1 + (f3 - e3) + n5 + n6 + n7 + n8;
                pyy = f2 - e2 + (f4 - e4) + n5 + n6 + n7 + n8;
                pxy = n5 - n6 + n7 - n8;
                var jx = rho * (ux - uex);
                var jy = rho * (uy - uey);
                var pd = along * pxx + along * pyy;
                var (px, py) = (fourHalf * (along * pxx + across * pyy), fourHalf * (across * pxx + along * pyy));
                var (pp, pm) = (fourHalf * (pd + two * pxy), fourHalf * (pd - two * pxy));
                Store4(dst, i, e0 + keep * (rest * (fourHalf * (across * pxx + across * pyy))));
                Store4(dst, n + i, e1 + keep * (axis * (three * jx + px)));
                Store4(dst, 2 * n + i, e2 + keep * (axis * (three * jy + py)));
                Store4(dst, 3 * n + i, e3 + keep * (axis * (px - three * jx)));
                Store4(dst, 4 * n + i, e4 + keep * (axis * (py - three * jy)));
                Store4(dst, 5 * n + i, e5 + keep * (diagonal * (three * (jx + jy) + pp)));
                Store4(dst, 6 * n + i, e6 + keep * (diagonal * (three * (jy - jx) + pm)));
                Store4(dst, 7 * n + i, e7 + keep * (diagonal * (pp - three * (jx + jy))));
                Store4(dst, 8 * n + i, e8 + keep * (diagonal * (three * (jx - jy) + pm)));
                Store4(rhoA, i, rho);
                Store4(uxA, i, ux + half * bx / rho);
                Store4(uyA, i, uy + half * by / rho);
                return;
            }

            var both = along * pxx + along * pyy;
            var x2 = keep * (axis * (fourHalf * (along * pxx + across * pyy)));
            var y2 = keep * (axis * (fourHalf * (across * pxx + along * pyy)));
            var d1 = keep * (diagonal * (fourHalf * (both + two * pxy)));
            var d2 = keep * (diagonal * (fourHalf * (both - two * pxy)));
            Store4(dst, i, e0 + keep * (rest * (fourHalf * (across * pxx + across * pyy))));
            Store4(dst, n + i, e1 + x2);
            Store4(dst, 2 * n + i, e2 + y2);
            Store4(dst, 3 * n + i, e3 + x2);
            Store4(dst, 4 * n + i, e4 + y2);
            Store4(dst, 5 * n + i, e5 + d1);
            Store4(dst, 6 * n + i, e6 + d2);
            Store4(dst, 7 * n + i, e7 + d1);
            Store4(dst, 8 * n + i, e8 + d2);
            Store4(rhoA, i, rho);
            Store4(uxA, i, ux);
            Store4(uyA, i, uy);
        }

        /// <summary><see cref="Equilibrium"/> in every direction, four cells of it: W·ρ·(1 + 3·c + 4.5·c·c − 1.5·u²).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Equilibria(Vector256<double> rho, Vector256<double> ux, Vector256<double> uy, out Vector256<double> e0, out Vector256<double> e1,
            out Vector256<double> e2, out Vector256<double> e3, out Vector256<double> e4, out Vector256<double> e5, out Vector256<double> e6, out Vector256<double> e7, out Vector256<double> e8)
        {
            var one = Vector256<double>.One;
            var three = Vector256.Create(3.0);
            var fourHalf = Vector256.Create(4.5);
            var uu = Vector256.Create(1.5) * (ux * ux + uy * uy);
            var axis = Vector256.Create(W[1]) * rho;
            var diagonal = Vector256.Create(W[5]) * rho;
            var (p, m) = (ux + uy, ux - uy);
            var (cx, cy, cp, cm) = (three * ux, three * uy, three * p, three * m);
            var (xx, yy, pp, mm) = (fourHalf * ux * ux, fourHalf * uy * uy, fourHalf * p * p, fourHalf * m * m);
            e0 = Vector256.Create(W[0]) * rho * (one - uu);
            e1 = axis * (one + cx + xx - uu);
            e2 = axis * (one + cy + yy - uu);
            e3 = axis * (one - cx + xx - uu);
            e4 = axis * (one - cy + yy - uu);
            e5 = diagonal * (one + cp + pp - uu);
            e6 = diagonal * (one - cm + mm - uu);
            e7 = diagonal * (one - cp + pp - uu);
            e8 = diagonal * (one + cm + mm - uu);
        }
    }
}
#endif
