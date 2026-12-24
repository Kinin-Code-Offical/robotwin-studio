#if NET7_0_OR_GREATER
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [sivi-hiz] The pressure iterations' loops over a particle's neighbours, four of them at a time (Vector256&lt;double&gt;). What each pair gives is
    /// worked out in lanes with the scalar loops' operations in their order; the sums are then taken neighbour by neighbour, three or four of them
    /// side by side in a vector, so each grows by the same numbers in the same order and comes out the same to the last bit.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>[sivi-hiz] Whether the neighbours go four at a time where the processor can (off: one by one everywhere, for comparison).</summary>
        public static bool UseSimd { get; set; } = true;

        private static bool SimdReady => UseSimd && Vector256.IsHardwareAccelerated;

        /// <summary>Places (3 doubles each) 3·j0 … of four particles, as x, y and z lanes.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Places(ref double a, ref int j, out Vector256<double> x, out Vector256<double> y, out Vector256<double> z)
        {
            ref double a0 = ref Unsafe.Add(ref a, 3 * j);
            ref double a1 = ref Unsafe.Add(ref a, 3 * Unsafe.Add(ref j, 1));
            ref double a2 = ref Unsafe.Add(ref a, 3 * Unsafe.Add(ref j, 2));
            ref double a3 = ref Unsafe.Add(ref a, 3 * Unsafe.Add(ref j, 3));
            var even = Vector256.Create(Vector128.LoadUnsafe(ref a0), Vector128.LoadUnsafe(ref a2));   // x0 y0 x2 y2
            var odd = Vector256.Create(Vector128.LoadUnsafe(ref a1), Vector128.LoadUnsafe(ref a3));
            x = Low(even, odd);
            y = High(even, odd);
            z = Vector256.Create(Unsafe.Add(ref a0, 2), Unsafe.Add(ref a1, 2), Unsafe.Add(ref a2, 2), Unsafe.Add(ref a3, 2));
        }

        /// <summary>a0 b0 a2 b2.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> Low(Vector256<double> a, Vector256<double> b) =>
            System.Runtime.Intrinsics.X86.Avx.IsSupported ? System.Runtime.Intrinsics.X86.Avx.UnpackLow(a, b) : Vector256.Create(a[0], b[0], a[2], b[2]);

        /// <summary>a1 b1 a3 b3.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> High(Vector256<double> a, Vector256<double> b) =>
            System.Runtime.Intrinsics.X86.Avx.IsSupported ? System.Runtime.Intrinsics.X86.Avx.UnpackHigh(a, b) : Vector256.Create(a[1], b[1], a[3], b[3]);

        /// <summary>Four pairs' shares of four sums, added to them pair by pair.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> Add4(Vector256<double> sum, Vector256<double> a, Vector256<double> b, Vector256<double> c, Vector256<double> d)
        {
            Vector256<double> ab = Low(a, b), cd = Low(c, d), ab1 = High(a, b), cd1 = High(c, d);
            sum += Vector256.Create(ab.GetLower(), cd.GetLower());
            sum += Vector256.Create(ab1.GetLower(), cd1.GetLower());
            sum += Vector256.Create(ab.GetUpper(), cd.GetUpper());
            return sum + Vector256.Create(ab1.GetUpper(), cd1.GetUpper());
        }

        /// <summary>Four pairs' lines from where they stood apart (e) to as long as they are now (d): <see cref="Line"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Line4(Vector256<double> ex, Vector256<double> ey, Vector256<double> ez, ref Vector256<double> dx, ref Vector256<double> dy, ref Vector256<double> dz)
        {
            var e2 = ex * ex + ey * ey + ez * ez;
            var d2 = dx * dx + dy * dy + dz * dz;
            var dot = ex * dx + ey * dy + ez * dz;
            var old = Vector256.GreaterThan(e2, Vector256.Create(1e-24)) & Vector256.GreaterThan(dot, Vector256<double>.Zero)
                      & Vector256.GreaterThan(dot * dot, Vector256.Create(0.9025) * e2 * d2);   // within 18°
            var scale = Vector256.Sqrt(d2 / e2);
            dx = Vector256.ConditionalSelect(old, ex * scale, dx);
            dy = Vector256.ConditionalSelect(old, ey * scale, dy);
            dz = Vector256.ConditionalSelect(old, ez * scale, dz);
        }

        /// <summary>[sivi-adim] <see cref="LineAt"/> for four pairs: how long their lines are along the substep, and which of them are taken there.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> LineAt4(Vector256<double> ex, Vector256<double> ey, Vector256<double> ez, Vector256<double> lean, Vector256<double> reach,
            ref Vector256<double> dx, ref Vector256<double> dy, ref Vector256<double> dz, out Vector256<double> old)
        {
            var e2 = ex * ex + ey * ey + ez * ez;
            var d2 = dx * dx + dy * dy + dz * dz;
            var dot = ex * dx + ey * dy + ez * dz;
            var was = Vector256.Sqrt(e2);
            var at = was + lean * (Vector256.Sqrt(d2) - was);
            old = Vector256.GreaterThan(e2, Vector256.Create(1e-24)) & Vector256.GreaterThan(dot, Vector256<double>.Zero)
                  & Vector256.GreaterThan(dot * dot, Vector256.Create(0.9025) * e2 * d2) & Vector256.LessThan(at, reach);
            var scale = at / was;
            dx = Vector256.ConditionalSelect(old, ex * scale, dx);
            dy = Vector256.ConditionalSelect(old, ey * scale, dy);
            dz = Vector256.ConditionalSelect(old, ez * scale, dz);
            return at;
        }

        /// <summary>A particle's sums over its neighbours for its density and its constraint's gradient.</summary>
        private struct Around
        {
            public double Sum, Gx, Gy, Gz, G2, Sxx, Syy, Szz, Sxy, Syz, Szx;
        }

        /// <summary>The first 4·k of particle <paramref name="i"/>'s <paramref name="count"/> neighbours into its sums, each pair's W′/r·m/ρ₀ kept; how many that was.</summary>
        private int Around4(int i, int count, double m, double rho0, ref Around to)
        {
            int b0 = i * MaxNeighbours, whole = count & ~3;
            if (whole == 0) return 0;
            ref double p = ref MemoryMarshal.GetArrayDataReference(_p);
            ref double x = ref MemoryMarshal.GetArrayDataReference(_x);
            ref int nb = ref _nb[b0];
            ref double nbw = ref _nbw[b0];
            var px = Vector256.Create(_p[3 * i]);
            var py = Vector256.Create(_p[3 * i + 1]);
            var pz = Vector256.Create(_p[3 * i + 2]);
            var xx = Vector256.Create(_x[3 * i]);
            var xy = Vector256.Create(_x[3 * i + 1]);
            var xz = Vector256.Create(_x[3 * i + 2]);
            var reach = Vector256.Create(_h);
            var l = Vector256.Create(_l);
            var one = Vector256<double>.One;
            var two = Vector256.Create(2.0);
            var sigma = Vector256.Create(_sigma);
            var slope = Vector256.Create(_sigma / _l);
            var tail = Vector256.Create(_sigma * 0.25);
            var tailSlope = Vector256.Create(-_sigma / _l * 0.75);
            var mass = Vector256.Create(m);
            var rest = Vector256.Create(rho0);
            var tiny = Vector256.Create(1e-12);
            bool leans = _lean < 1;
            var lean = Vector256.Create(_lean);
            var s1 = Vector256.Create(to.Sum, to.Gx, to.Gy, to.Gz);
            var s2 = Vector256.Create(to.G2, to.Sxx, to.Syy, to.Szz);
            var s3 = Vector256.Create(to.Sxy, to.Syz, to.Szx, 0);
            for (int a = 0; a < whole; a += 4)
            {
                Places(ref p, ref Unsafe.Add(ref nb, a), out var qx, out var qy, out var qz);
                var dx = px - qx;
                var dy = py - qy;
                var dz = pz - qz;
                var r = Vector256.Sqrt(dx * dx + dy * dy + dz * dz);
                var near = Vector256.LessThan(r, reach);
                var q = r / l;
                var t = two - q;
                var inner = Vector256.LessThan(q, one);
                var w = Vector256.ConditionalSelect(inner, sigma * (one - Vector256.Create(1.5) * q * q + Vector256.Create(0.75) * q * q * q), tail * t * t * t);
                var wd = Vector256.ConditionalSelect(inner, slope * (Vector256.Create(-3.0) * q + Vector256.Create(2.25) * q * q), tailSlope * t * t);
                w &= near & Vector256.LessThan(q, two);
                var apart = near & Vector256.LessThan(q, two) & Vector256.GreaterThanOrEqual(r, tiny);
                var f = wd / r * mass / rest & apart;
                f.StoreUnsafe(ref Unsafe.Add(ref nbw, a));
                var ex = f * dx;
                var ey = f * dy;
                var ez = f * dz;
                s1 = Add4(s1, w, ex, ey, ez);
                var g2 = ex * ex + ey * ey + ez * ez;
                Places(ref x, ref Unsafe.Add(ref nb, a), out qx, out qy, out qz);
                if (leans)   // [sivi-adim]
                {
                    var at = LineAt4(xx - qx, xy - qy, xz - qz, lean, reach, ref dx, ref dy, ref dz, out var old);
                    q = at / l;
                    t = two - q;
                    wd = Vector256.ConditionalSelect(Vector256.LessThan(q, one), slope * (Vector256.Create(-3.0) * q + Vector256.Create(2.25) * q * q), tailSlope * t * t);
                    f = Vector256.ConditionalSelect(old, wd / at * mass / rest & Vector256.LessThan(q, two), f) & apart;
                    f.StoreUnsafe(ref Unsafe.Add(ref nbw, a));
                }
                else Line4(xx - qx, xy - qy, xz - qz, ref dx, ref dy, ref dz);
                s2 = Add4(s2, g2, -(f * dx * dx), -(f * dy * dy), -(f * dz * dz));
                s3 = Add4(s3, -(f * dx * dy), -(f * dy * dz), -(f * dz * dx), Vector256<double>.Zero);
            }

            (to.Sum, to.Gx, to.Gy, to.Gz) = (s1[0], s1[1], s1[2], s1[3]);
            (to.G2, to.Sxx, to.Syy, to.Szz) = (s2[0], s2[1], s2[2], s2[3]);
            (to.Sxy, to.Syz, to.Szx) = (s3[0], s3[1], s3[2]);
            return whole;
        }

        /// <summary>How far the first 4·k of particle <paramref name="i"/>'s neighbours push it (the correction's pair part); how many that was.</summary>
        private int Pushed4(int i, int count, double li, ref double ux, ref double uy, ref double uz)
        {
            int b0 = i * MaxNeighbours, whole = count & ~3;
            if (whole == 0) return 0;
            ref double p = ref MemoryMarshal.GetArrayDataReference(_p);
            ref double x = ref MemoryMarshal.GetArrayDataReference(_x);
            ref double lam = ref MemoryMarshal.GetArrayDataReference(_lam);
            ref double even = ref MemoryMarshal.GetArrayDataReference(_even);
            ref int nb = ref _nb[b0];
            ref double nbw = ref _nbw[b0];
            var px = Vector256.Create(_p[3 * i]);
            var py = Vector256.Create(_p[3 * i + 1]);
            var pz = Vector256.Create(_p[3 * i + 2]);
            var xx = Vector256.Create(_x[3 * i]);
            var xy = Vector256.Create(_x[3 * i + 1]);
            var xz = Vector256.Create(_x[3 * i + 2]);
            var own = Vector256.Create(li);
            int e6 = 6 * i;
            var ixx = Vector256.Create(_even[e6]);
            var iyy = Vector256.Create(_even[e6 + 1]);
            var izz = Vector256.Create(_even[e6 + 2]);
            var ixy = Vector256.Create(_even[e6 + 3]);
            var iyz = Vector256.Create(_even[e6 + 4]);
            var izx = Vector256.Create(_even[e6 + 5]);
            var zero = Vector256<double>.Zero;
            bool leans = _lean < 1;
            Vector256<double> lean = Vector256.Create(_lean), reach = Vector256.Create(_h);
            var u = Vector256.Create(ux, uy, uz, 0);
            for (int a = 0; a < whole; a += 4)
            {
                var w = Vector256.LoadUnsafe(ref Unsafe.Add(ref nbw, a));
                if (Vector256.EqualsAll(w, zero)) continue;
                ref int j = ref Unsafe.Add(ref nb, a);
                int j0 = j, j1 = Unsafe.Add(ref j, 1), j2 = Unsafe.Add(ref j, 2), j3 = Unsafe.Add(ref j, 3);
                var f = (own + Vector256.Create(Unsafe.Add(ref lam, j0), Unsafe.Add(ref lam, j1), Unsafe.Add(ref lam, j2), Unsafe.Add(ref lam, j3))) * w;
                Places(ref p, ref j, out var qx, out var qy, out var qz);
                var dx = px - qx;
                var dy = py - qy;
                var dz = pz - qz;
                Places(ref x, ref j, out qx, out qy, out qz);
                if (leans) LineAt4(xx - qx, xy - qy, xz - qz, lean, reach, ref dx, ref dy, ref dz, out _);   // [sivi-adim]
                else Line4(xx - qx, xy - qy, xz - qz, ref dx, ref dy, ref dz);

                ref double c0 = ref Unsafe.Add(ref even, 6 * j0);
                ref double c1 = ref Unsafe.Add(ref even, 6 * j1);
                ref double c2 = ref Unsafe.Add(ref even, 6 * j2);
                ref double c3 = ref Unsafe.Add(ref even, 6 * j3);
                Pair(ref c0, ref c1, ref c2, ref c3, 0, out var cxx, out var cyy);
                Pair(ref c0, ref c1, ref c2, ref c3, 2, out var czz, out var cxy);
                Pair(ref c0, ref c1, ref c2, ref c3, 4, out var cyz, out var czx);
                cxx = ixx + cxx;
                cyy = iyy + cyy;
                czz = izz + czz;
                cxy = ixy + cxy;
                cyz = iyz + cyz;
                czx = izx + czx;
                var gone = Vector256.Equals(w, zero);   // out of reach: nothing, whatever stands there
                u = Add4(u, Vector256.AndNot(f * dx + w * (cxx * dx + cxy * dy + czx * dz), gone), Vector256.AndNot(f * dy + w * (cxy * dx + cyy * dy + cyz * dz), gone),
                    Vector256.AndNot(f * dz + w * (czx * dx + cyz * dy + czz * dz), gone), zero);
            }

            (ux, uy, uz) = (u[0], u[1], u[2]);
            return whole;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static void Pair(ref double c0, ref double c1, ref double c2, ref double c3, int at, out Vector256<double> first, out Vector256<double> second)
            {
                var ev = Vector256.Create(Vector128.LoadUnsafe(ref Unsafe.Add(ref c0, at)), Vector128.LoadUnsafe(ref Unsafe.Add(ref c2, at)));
                var od = Vector256.Create(Vector128.LoadUnsafe(ref Unsafe.Add(ref c1, at)), Vector128.LoadUnsafe(ref Unsafe.Add(ref c3, at)));
                first = Low(ev, od);
                second = High(ev, od);
            }
        }
    }
}
#endif
