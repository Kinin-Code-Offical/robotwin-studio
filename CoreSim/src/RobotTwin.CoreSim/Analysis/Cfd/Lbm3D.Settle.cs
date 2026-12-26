using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    /// <summary>
    /// [hava-testere] In thin air a cell's stress keeps no memory of what it should be: each collision turns it round to the other side of its right value (its factor 1 − 1/τ is
    /// all but −1), and what a wall or a box's face once put wrong goes on through the air from cell to cell for ever, its sign changing at each. Between two cells such a saw-tooth
    /// weighs nothing; where it ends (a box's face, a wall) it is a pressure that is not there: up to a quarter of the wind's, for or against, by whether an even or an odd number
    /// of cells lies between, and a cube's drag 0.9 or 1.2. So a share of the stress is taken from how the speed changes round the cell (the stress itself, wherever the flow is
    /// resolved): the saw-tooth loses <see cref="Settles"/> of itself a step. Air viscous enough to lose that by itself is left as it is.
    /// </summary>
    public sealed partial class Lbm3D
    {
        /// <summary>How much of a stress that is none the air loses a step, at least (0: what its viscosity takes).</summary>
        public double Settles { get; set; } = 0.04;

        /// <summary>The share of the stress to take anew after each step (0: none).</summary>
        internal double SettleShare => Math.Max(0, Settles - (1 - Math.Abs(1 - 1 / Tau)));

        /// <summary><paramref name="share"/> of each cell's stress taken from its neighbours' speeds; its density and its momentum stay. (By a wall, and at the box's faces, it is left.)</summary>
        internal void Settle(double share)
        {
            int nx = Nx, ny = Ny, nz = Nz, layer = nx * ny;
            if (nx < 3 || ny < 3 || nz < 3) return;
            var solid = Solid;
            Mechanics.WorkTeam.For(nz - 2, 1, zz =>
            {
                for (int y = 1; y < ny - 1; y++)
                {
                    int row = ((zz + 1) * ny + y) * nx, end = row + nx - 1;
                    for (int i = row + 1; i < end;)
                    {
                        // from here on, the cells with no wall round them
                        int run = i;
                        while (run < end && !(solid[run] || solid[run - nx] || solid[run + nx] || solid[run - layer] || solid[run + layer] || solid[run - 1] || solid[run + 1])) run++;
                        if (run > i) Settle(i, run, (float)share);
                        i = run + 1;
                    }
                }
            });
        }

        /// <summary>The cells from <paramref name="i"/> up to <paramref name="end"/>, as many at a time as the processor takes: the last ones in lanes some of which lie idle, so every cell is reckoned alike.</summary>
        private void Settle(int i, int end, float share)
        {
            int n = Nx * Ny * Nz, nx = Nx, layer = Nx * Ny, wide = Vector<float>.Count;
            float[] f = _f, rho = _rho, ux = _ux, uy = _uy, uz = _uz;
            var part = new Vector<float>(share);
            var tau0 = new Vector<float>((float)(Tau - 1));
            var eddy = new Vector<float>((float)(3 * Smagorinsky * Smagorinsky));
            Vector<float> half = new Vector<float>(0.5f), quarter = new Vector<float>(0.25f), eighth = new Vector<float>(0.125f), two = new Vector<float>(2f), sesqui = new Vector<float>(1.5f);
            Vector<float> third = new Vector<float>(1f / 3), less = new Vector<float>(-2f / 3);
            Span<float> last = stackalloc float[wide];
            for (; i < end; i += wide)
            {
                int left = Math.Min(wide, end - i);
                Vector<float> r = At(rho, i, left), u = At(ux, i, left), v = At(uy, i, left), w = At(uz, i, left);
                var xx = half * (At(ux, i + 1, left) - At(ux, i - 1, left));
                var yy = half * (At(uy, i + nx, left) - At(uy, i - nx, left));
                var zz = half * (At(uz, i + layer, left) - At(uz, i - layer, left));
                var xy = quarter * (At(uy, i + 1, left) - At(uy, i - 1, left) + At(ux, i + nx, left) - At(ux, i - nx, left));
                var yz = quarter * (At(uz, i + nx, left) - At(uz, i - nx, left) + At(uy, i + layer, left) - At(uy, i - layer, left));
                var zx = quarter * (At(ux, i + layer, left) - At(ux, i - layer, left) + At(uz, i + 1, left) - At(uz, i - 1, left));
                var t = less * r * (tau0 + eddy * Vector.SquareRoot(two * (xx * xx + yy * yy + zz * zz + two * (xy * xy + yz * yz + zx * zx))));
                Vector<float> f1 = At(f, n + i, left), f2 = At(f, 2 * n + i, left), f3 = At(f, 3 * n + i, left), f4 = At(f, 4 * n + i, left), f5 = At(f, 5 * n + i, left), f6 = At(f, 6 * n + i, left);
                Vector<float> f7 = At(f, 7 * n + i, left), f8 = At(f, 8 * n + i, left), f9 = At(f, 9 * n + i, left), f10 = At(f, 10 * n + i, left), f11 = At(f, 11 * n + i, left), f12 = At(f, 12 * n + i, left);
                Vector<float> f13 = At(f, 13 * n + i, left), f14 = At(f, 14 * n + i, left), f15 = At(f, 15 * n + i, left), f16 = At(f, 16 * n + i, left), f17 = At(f, 17 * n + i, left), f18 = At(f, 18 * n + i, left);
                Vector<float> a = f7 + f8, b = f9 + f10, c = f11 + f12, d = f13 + f14, e = f15 + f16, g = f17 + f18, rest = r * third;
                // what the stress should be, less what it is
                xx = part * (t * xx - (f1 + f2 + a + b + c + d - rest - r * u * u));
                yy = part * (t * yy - (f3 + f4 + a + b + e + g - rest - r * v * v));
                zz = part * (t * zz - (f5 + f6 + c + d + e + g - rest - r * w * w));
                xy = part * (t * xy - (a - b - r * u * v));
                zx = part * (t * zx - (c - d - r * w * u));
                yz = part * (t * yz - (e - g - r * v * w));
                // f_q += 4.5·w_q·(c_q·Δ·c_q − tr Δ/3)
                Vector<float> sum = (xx + yy + zz) * third, sx = quarter * (xx - sum), sy = quarter * (yy - sum), sz = quarter * (zz - sum);
                To(f, i, left, At(f, i, left) - sesqui * sum, last);
                To(f, n + i, left, f1 + sx, last);
                To(f, 2 * n + i, left, f2 + sx, last);
                To(f, 3 * n + i, left, f3 + sy, last);
                To(f, 4 * n + i, left, f4 + sy, last);
                To(f, 5 * n + i, left, f5 + sz, last);
                To(f, 6 * n + i, left, f6 + sz, last);
                Vector<float> p = eighth * (xx + yy - sum), m = quarter * xy;
                To(f, 7 * n + i, left, f7 + (p + m), last);
                To(f, 8 * n + i, left, f8 + (p + m), last);
                To(f, 9 * n + i, left, f9 + (p - m), last);
                To(f, 10 * n + i, left, f10 + (p - m), last);
                (p, m) = (eighth * (xx + zz - sum), quarter * zx);
                To(f, 11 * n + i, left, f11 + (p + m), last);
                To(f, 12 * n + i, left, f12 + (p + m), last);
                To(f, 13 * n + i, left, f13 + (p - m), last);
                To(f, 14 * n + i, left, f14 + (p - m), last);
                (p, m) = (eighth * (yy + zz - sum), quarter * yz);
                To(f, 15 * n + i, left, f15 + (p + m), last);
                To(f, 16 * n + i, left, f16 + (p + m), last);
                To(f, 17 * n + i, left, f17 + (p - m), last);
                To(f, 18 * n + i, left, f18 + (p - m), last);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector<float> At(float[] a, int i, int left) => left == Vector<float>.Count ? new Vector<float>(a, i) : Few(a, i, left);

        private static Vector<float> Few(float[] a, int i, int left)
        {
            Span<float> few = stackalloc float[Vector<float>.Count];
            few.Clear();
            a.AsSpan(i, left).CopyTo(few);
            return MemoryMarshal.Cast<float, Vector<float>>(few)[0];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void To(float[] a, int i, int left, Vector<float> v, Span<float> last)
        {
            if (left == Vector<float>.Count)
            {
                v.CopyTo(a, i);
                return;
            }

            MemoryMarshal.Cast<float, Vector<float>>(last)[0] = v;
            last.Slice(0, left).CopyTo(a.AsSpan(i, left));
        }
    }
}
