#if NET7_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [per-simd] The interior's collision four cells at a time (Vector256&lt;double&gt;): a run of four fluid cells whose
    /// eighteen neighbours are all fluid (most of a flow box) pulls, collides and writes in vector lanes. Every lane does the
    /// scalar path's operations in the scalar path's order, in double precision, and rounds to float where it does, so the
    /// results are the same bit for bit; walls, faces and force links keep the scalar path.
    /// </summary>
    public sealed partial class Lbm3D
    {
        private static readonly double[] Cxd = new double[19], Cyd = new double[19], Czd = new double[19], Wd = new double[19];
        private static readonly double[] Cxx = new double[19], Cyy = new double[19], Czz = new double[19], Cxy = new double[19], Cyz = new double[19], Czx = new double[19];
        private static readonly double[] Qa = new double[19], Qb = new double[19], Qc = new double[19], Rxy = new double[19], Ryz = new double[19], Rzx = new double[19], W45 = new double[19];

        static partial void BuildSimdTables()
        {
            for (int q = 0; q < 19; q++)
            {
                Cxd[q] = Cx[q];
                Cyd[q] = Cy[q];
                Czd[q] = Cz[q];
                Wd[q] = W[q];
                // the moments' weights as the scalar path forms them: an integer product, then a double
                Cxx[q] = Cx[q] * Cx[q];
                Cyy[q] = Cy[q] * Cy[q];
                Czz[q] = Cz[q] * Cz[q];
                Cxy[q] = Cx[q] * Cy[q];
                Cyz[q] = Cy[q] * Cz[q];
                Czx[q] = Cz[q] * Cx[q];
                // the regularized part's: double cx = c; (cx·cx − 1/3), cx·cy …
                double cx = Cx[q], cy = Cy[q], cz = Cz[q];
                Qa[q] = cx * cx - 1.0 / 3;
                Qb[q] = cy * cy - 1.0 / 3;
                Qc[q] = cz * cz - 1.0 / 3;
                Rxy[q] = cx * cy;
                Ryz[q] = cy * cz;
                Rzx[q] = cz * cx;
                W45[q] = 4.5 * W[q];
            }
        }

        /// <summary>[per-simd] Whether the interior goes four cells at a time where the processor can (off: the scalar path everywhere, for comparison).</summary>
        public static bool UseSimd { get; set; } = true;

        private static bool SimdReady => UseSimd && Vector256.IsHardwareAccelerated;

        /// <summary>Whether cells i … i+3 are fluid and every one of their neighbours is too.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Plain4(bool[] solid, int[] off, int i)
        {
            for (int k = 0; k < 4; k++)
            {
                int c = i + k;
                if (solid[c]) return false;
                for (int q = 1; q < 19; q++)
                    if (solid[c - off[q]]) return false;
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> Load4(float[] a, int at)
        {
            var f = Vector128.LoadUnsafe(ref a[at]);
            return Vector256.Create(Vector128.WidenLower(f), Vector128.WidenUpper(f));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Store4(float[] a, int at, Vector256<double> v) => Vector128.Narrow(v.GetLower(), v.GetUpper()).StoreUnsafe(ref a[at]);

        /// <summary>Pull, collide and write cells i … i+3 (all plain), with their relaxation times before the eddy viscosity.</summary>
        private static void Collide4(float[] src, float[] dst, int n, int[] off, int i, Vector256<double> t0, double smag, bool les, bool reg,
            float[] rhoA, float[] uxA, float[] uyA, float[] uzA)
        {
            Span<Vector256<double>> fq = stackalloc Vector256<double>[19];
            Span<Vector256<double>> fe = stackalloc Vector256<double>[19];
            var rho = Vector256<double>.Zero;
            var mx = Vector256<double>.Zero;
            var my = Vector256<double>.Zero;
            var mz = Vector256<double>.Zero;
            for (int q = 0; q < 19; q++)
            {
                var v = Load4(src, q * n + i - off[q]);
                fq[q] = v;
                rho += v;
                mx += Vector256.Create(Cxd[q]) * v;
                my += Vector256.Create(Cyd[q]) * v;
                mz += Vector256.Create(Czd[q]) * v;
            }

            var ux = mx / rho;
            var uy = my / rho;
            var uz = mz / rho;
            var uu = ux * ux + uy * uy + uz * uz;
            var one = Vector256.Create(1.0);
            var three = Vector256.Create(3.0);
            var fourHalf = Vector256.Create(4.5);
            var oneHalf3 = Vector256.Create(1.5) * uu;
            var pxx = Vector256<double>.Zero;
            var pyy = Vector256<double>.Zero;
            var pzz = Vector256<double>.Zero;
            var pxy = Vector256<double>.Zero;
            var pyz = Vector256<double>.Zero;
            var pzx = Vector256<double>.Zero;
            for (int q = 0; q < 19; q++)
            {
                var cq = Vector256.Create(Cxd[q]) * ux + Vector256.Create(Cyd[q]) * uy + Vector256.Create(Czd[q]) * uz;
                var e = Vector256.Create(Wd[q]) * rho * (one + three * cq + fourHalf * cq * cq - oneHalf3);
                fe[q] = e;
                var neq = fq[q] - e;
                pxx += Vector256.Create(Cxx[q]) * neq;
                pyy += Vector256.Create(Cyy[q]) * neq;
                pzz += Vector256.Create(Czz[q]) * neq;
                pxy += Vector256.Create(Cxy[q]) * neq;
                pyz += Vector256.Create(Cyz[q]) * neq;
                pzx += Vector256.Create(Czx[q]) * neq;
            }

            var tau = t0;
            if (les)
            {
                var two = Vector256.Create(2.0);
                var qn = Vector256.Sqrt(pxx * pxx + pyy * pyy + pzz * pzz + two * (pxy * pxy + pyz * pyz + pzx * pzx));
                tau = Vector256.Create(0.5) * (t0 + Vector256.Sqrt(t0 * t0 + Vector256.Create(smag) * qn / rho));
            }

            var keep = one - one / tau;
            var twoR = Vector256.Create(2.0);
            for (int q = 0; q < 19; q++)
            {
                Vector256<double> neq;
                if (reg)
                {
                    var qp = Vector256.Create(Qa[q]) * pxx + Vector256.Create(Qb[q]) * pyy + Vector256.Create(Qc[q]) * pzz
                             + twoR * (Vector256.Create(Rxy[q]) * pxy + Vector256.Create(Ryz[q]) * pyz + Vector256.Create(Rzx[q]) * pzx);
                    neq = Vector256.Create(W45[q]) * qp;
                }
                else
                {
                    neq = fq[q] - fe[q];
                }

                Store4(dst, q * n + i, fe[q] + keep * neq);
            }

            Store4(rhoA, i, rho);
            Store4(uxA, i, ux);
            Store4(uyA, i, uy);
            Store4(uzA, i, uz);
        }
    }
}
#endif
