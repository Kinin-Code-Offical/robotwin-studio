using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Analysis.Cfd
{
    public sealed partial class Lbm3D
    {
        private float[] _taken = Array.Empty<float>();   // Take's: ρ, ux, uy, uz of the covered cells, one after the other (ρ 0: all solid)

        /// <summary>
        /// [iki-yonlu-kutu] The air of the box <paramref name="fine"/> within, laid over the cells it covers (from (<paramref name="x0"/>, …), a cell clear of its faces): each takes the
        /// density, the velocity and, from how that changes round it, the stress of its eight finer ones, f_q = f_eq − 3·w_q·ρ·(τ − 1)·(c_q·S·c_q − tr S/3). (Left its own stress, what
        /// a body of coarse cells pressed went on through all of them with next to no viscosity to hold it.)
        /// </summary>
        internal void Take(Lbm3D fine, int x0, int y0, int z0)
        {
            int cx = fine.Nx / 2, cy = fine.Ny / 2, cz = fine.Nz / 2, n = cx * cy * cz;
            if (cx < 3 || cy < 3 || cz < 3) return;
            if (_taken.Length != 4 * n) _taken = new float[4 * n];
            float[] rho = fine.Rho, ux = fine.Ux, uy = fine.Uy, uz = fine.Uz;
            Mechanics.WorkTeam.For(cz, 1, z =>
            {
                for (int y = 0; y < cy; y++) Mean(fine, rho, ux, uy, uz, (z * cy + y) * cx, 2 * (2 * z * fine.Ny + 2 * y) * cx, cx, n);
            });
            Mechanics.WorkTeam.For(cz - 2, 1, zz =>
            {
                for (int y = 1; y < cy - 1; y++)
                {
                    int o = ((zz + 1) * cy + y) * cx, i = ((z0 + zz + 1) * Ny + y0 + y) * Nx + x0;
                    for (int x = 1; x < cx - 1; x += Vector<float>.Count) Take(o + x, i + x, Math.Min(Vector<float>.Count, cx - 1 - x), cx, cx * cy, n);
                }
            });
        }

        /// <summary>A row of coarse cells (from <paramref name="o"/>): the mean density and velocity of the eight finer ones of each (from <paramref name="j"/>), of those that hold air.</summary>
        private void Mean(Lbm3D fine, float[] rho, float[] ux, float[] uy, float[] uz, int o, int j, int cx, int n)
        {
            var mean = _taken;
            int row = 2 * cx, layer = row * fine.Ny;
            Span<int> rows = stackalloc int[4] { j, j + row, j + layer, j + layer + row };
            bool walls = false;
            foreach (int at in rows) walls |= fine.Solid.AsSpan(at, row).IndexOf(true) >= 0;
            for (int x = 0; x < cx; x++)
            {
                float r = 0, mx = 0, my = 0, mz = 0;
                int count = 0;
                foreach (int at in rows)
                for (int k = at + 2 * x; k < at + 2 * x + 2; k++)
                {
                    if (walls && fine.Solid[k]) continue;
                    float here = rho[k];
                    r += here - 1;
                    mx += here * ux[k];
                    my += here * uy[k];
                    mz += here * uz[k];
                    count++;
                }

                (mean[o + x], mean[n + o + x], mean[2 * n + o + x], mean[3 * n + o + x]) = count == 0 ? (0f, 0f, 0f, 0f) : (1 + r / count, mx / (count + r), my / (count + r), mz / (count + r));
            }
        }

        /// <summary><paramref name="left"/> cells of a row at once: o in the covered ones, i in this box.</summary>
        private void Take(int o, int i, int left, int up, int over, int n)
        {
            var m = _taken;
            int all = Nx * Ny * Nz;
            Span<float> last = stackalloc float[Vector<float>.Count];
            var none = Vector<float>.Zero;
            var r = At(m, o, left);
            for (int k = 0; k < left; k++) last[k] = Solid[i + k] ? 0 : 1;
            for (int k = left; k < last.Length; k++) last[k] = 0;
            var air = Vector.GreaterThan(r * MemoryMarshal.Cast<float, Vector<float>>(last)[0], none);
            if (Vector.EqualsAll(air, Vector<int>.Zero)) return;
            Vector<float> u = At(m, n + o, left), v = At(m, 2 * n + o, left), w = At(m, 3 * n + o, left);

            // (over a cell each way; a solid one's own speed does not count)
            Slopes(1, out var xx, out var yx, out var zx);
            Slopes(up, out var xy, out var yy, out var zy);
            Slopes(over, out var xz, out var yz, out var zz);
            Vector<float> half = new Vector<float>(0.5f), two = new Vector<float>(2f);
            Vector<float> a = half * (xy + yx), b = half * (xz + zx), c = half * (yz + zy), third = (xx + yy + zz) * new Vector<float>(1f / 3);
            var tau = new Vector<float>((float)(Tau - 1)) + new Vector<float>((float)(3 * Smagorinsky * Smagorinsky)) * Vector.SquareRoot(two * (xx * xx + yy * yy + zz * zz + two * (a * a + b * b + c * c)));
            Vector<float> still = Vector<float>.One - new Vector<float>(1.5f) * (u * u + v * v + w * w), stress = new Vector<float>(-3f) * tau, three = new Vector<float>(3f), much = new Vector<float>(4.5f);
            for (int q = 0; q < 19; q++)
            {
                Vector<float> cu = none, s = -third;
                if (Cx[q] != 0) (cu, s) = (cu + Cx[q] * u, s + xx);
                if (Cy[q] != 0) (cu, s) = (cu + Cy[q] * v, s + yy);
                if (Cz[q] != 0) (cu, s) = (cu + Cz[q] * w, s + zz);
                if (Cx[q] * Cy[q] != 0) s += 2 * Cx[q] * Cy[q] * a;
                if (Cx[q] * Cz[q] != 0) s += 2 * Cx[q] * Cz[q] * b;
                if (Cy[q] * Cz[q] != 0) s += 2 * Cy[q] * Cz[q] * c;
                Lay(_f, q * all + i, (float)W[q] * r * (still + three * cu + much * cu * cu + stress * s), last);
            }

            Lay(_rho, i, r, last);
            Lay(_ux, i, u, last);
            Lay(_uy, i, v, last);
            Lay(_uz, i, w, last);

            void Slopes(int step, out Vector<float> du, out Vector<float> dv, out Vector<float> dw)
            {
                Vector<int> next = Vector.GreaterThan(At(m, o + step, left), none), before = Vector.GreaterThan(At(m, o - step, left), none);
                var share = Vector.ConditionalSelect(next & before, new Vector<float>(0.5f), Vector<float>.One);
                du = share * (Vector.ConditionalSelect(next, At(m, n + o + step, left), u) - Vector.ConditionalSelect(before, At(m, n + o - step, left), u));
                dv = share * (Vector.ConditionalSelect(next, At(m, 2 * n + o + step, left), v) - Vector.ConditionalSelect(before, At(m, 2 * n + o - step, left), v));
                dw = share * (Vector.ConditionalSelect(next, At(m, 3 * n + o + step, left), w) - Vector.ConditionalSelect(before, At(m, 3 * n + o - step, left), w));
            }

            void Lay(float[] to, int at, Vector<float> value, Span<float> few) => To(to, at, left, Vector.ConditionalSelect(air, value, At(to, at, left)), few);
        }
    }
}
