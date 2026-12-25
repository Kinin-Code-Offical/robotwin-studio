using System;
using System.Numerics;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kumas-hiz] The linear system of a cloth's Newton step, (M/h² + H)·Δ = −g, by conjugate gradients. The sheet is a grid, so its
    /// constraints are too: the springs along u, along v and on each diagonal, the bends along u and v and the cells' twists stand as
    /// runs of numbers, a constraint at its particle's place, and H·d goes over each run with the processor's vectors. Each constraint's
    /// direction, force and stiffness are worked out once a step.
    /// <para>
    /// The same numbers on every computer: a run adds to all its first ends, then to all its second ones, whatever the vectors' width,
    /// and the sums over the sheet are four running ones, always the same four.
    /// </para>
    /// </summary>
    public sealed partial class ClothSheet
    {
        /// <summary>A kind of constraint over the grid: each one's numbers at its place, in runs of the sheet's particles.</summary>
        private sealed class Run
        {
            public Run(int numbers, int long1) => C = new double[numbers * long1];

            public readonly double[] C;
        }

        // springs: the direction scaled by the root of the stiffness along it (x y z), and the stiffness across it
        private readonly Run[] _spring = new Run[4];

        // bends: the two outer particles' gradients, scaled by the root of the bend's stiffness; twists: the cell's normal, so scaled
        private readonly Run[] _bend = new Run[2];
        private Run _twist = new Run(0, 0);

        private Vec3 Of(double[] run, int first, int k) => new Vec3(run[first * _run + _pad + k], run[(first + 1) * _run + _pad + k], run[(first + 2) * _run + _pad + k]);

        /// <summary>Where each constraint stands: a spring's kind · n + its place, a bend's, a twist's place.</summary>
        private int[] _springAt = Array.Empty<int>(), _bendAt = Array.Empty<int>(), _twistAt = Array.Empty<int>();

        /// <summary>How far each kind of spring's two ends are from its place.</summary>
        private (int A, int B)[] _springEnds = Array.Empty<(int, int)>();

        private double[] _heavy = Array.Empty<double>();   // M/h²
        private double[] _inverse = Array.Empty<double>();   // each particle's inverse 3 × 3 block (xx yy zz xy xz yz), the preconditioner
        private Vec3[] _from = Array.Empty<Vec3>();

        // the vectors x y z as three runs; d and q with room for two grid lines before and after each
        private double[] _cr = Array.Empty<double>(), _cz = Array.Empty<double>(), _cx = Array.Empty<double>(), _cd = Array.Empty<double>(), _cq = Array.Empty<double>();
        private const double Rough = 1e-3;
        private double _work, _spare;   // the work over the substep of what is left out of balance, and how much of it is let be (J)
        private double _solveFrom, _inert;   // the first solve's residual; twice the inertia's energy
        private double[] _pushes = Array.Empty<double>();   // each kind of constraint's pushes along x, y and z, in runs with the same room about them
        private double[] _ones = Array.Empty<double>();
        private int _pad, _run;

        private void LayOut()
        {
            int n = _x.Length;
            _pad = 2 * Ny + 2 + Vector<double>.Count;
            _run = n + 2 * _pad;
            for (int i = 0; i < 4; i++) _spring[i] = new Run(4, _run);
            for (int i = 0; i < 2; i++) _bend[i] = new Run(6, _run);
            _twist = new Run(3, _run);
            _springEnds = new[] { (0, Ny), (0, 1), (0, Ny + 1), (Ny, 1) };
            _springAt = new int[_links.Length];
            for (int c = 0; c < _links.Length; c++)
            {
                int a = _links[c].A, b = _links[c].B, kind = b - a == 1 ? 1 : b - a == Ny ? 0 : b - a == Ny + 1 ? 2 : 3;
                _springAt[c] = kind * n + a - _springEnds[kind].A;
            }

            _bendAt = new int[_hinges.Length];
            for (int c = 0; c < _hinges.Length; c++) _bendAt[c] = (_hinges[c].B - _hinges[c].M == 1 ? n : 0) + _hinges[c].M;
            _twistAt = new int[_twists.Length];
            for (int c = 0; c < _twists.Length; c++) _twistAt[c] = _twists[c].A;
            _heavy = new double[_run];
            _made = new double[Made * _run];
            _asMade = false;
            _place = new double[3 * _run];
            _frame = new double[9 * _run];
            _force = new double[3 * _run];
            _stiff = new double[6 * _run];
            _holds = new double[_run];
            _ones = new double[n];
            for (int k = 0; k < n; k++) _ones[k] = 1;
            _went = new double[3 * n];
            _goes = new double[3 * n];
            _inverse = new double[6 * n];
            _from = new Vec3[n];
            _cr = new double[3 * n];
            _cz = new double[3 * n];
            _cx = new double[3 * n];
            _cd = new double[3 * _run];
            _cq = new double[3 * _run];
            _pushes = new double[27 * _run];
        }

        /// <summary>The Newton step, as near as what is left out of balance is worth <paramref name="enough"/> (J), or a <see cref="Rough"/> part of what there was: the next pass looks at the touches again anyway.</summary>
        private void Solve(double enough, bool goesOn)
        {
            int n = _x.Length;
            Array.Clear(_cx, 0, _cx.Length);
            double r0 = Dot(_cr, 0, _cr, 0, 3 * n);
            if (!(r0 > 0)) return;
            if (_solveFrom == 0) _solveFrom = r0;   // [kumas-temas] a solve gone on with is as near as the first
            int patience = Patience(n);
            bool with = _outright && --_again > 0;   // Mechanics/Cloth.Factor.cs: tried without it now and then
            if (with) Frames(n);
            if (with && _stale) Factor(n);
            Precondition(n, with);
            double rz = Dot(_cr, 0, _cz, 0, 3 * n), most = Math.Max(enough, Rough * rz);
            if (goesOn && GoOn(n, with)) rz = Dot(_cr, 0, _cz, 0, 3 * n);
            for (int a = 0; a < 3; a++) Array.Copy(_cz, a * n, _cd, a * _run + _pad, n);
            LastIterations = 0;
            LastResidual = 1;
            int since = 0;
            for (int it = 0; it < Iterations; it++)
            {
                Multiply(n);
                double dq = 0;
                for (int a = 0; a < 3; a++) dq += Dot(_cd, a * _run + _pad, _cq, a * _run + _pad, n);
                (LastIterations, since) = (it + 1, since + 1);
                if (!(dq > 0)) break;
                double alpha = rz / dq;
                for (int a = 0; a < 3; a++)
                {
                    Add(_cx, a * n, _cd, a * _run + _pad, alpha, n);
                    Add(_cr, a * n, _cq, a * _run + _pad, -alpha, n);
                }

                double rr = Dot(_cr, 0, _cr, 0, 3 * n);
                LastResidual = Math.Sqrt(rr / r0);
                if (rr < Math.Max(1e-8 * _solveFrom, 1e-22 * r0)) break;   // a ten-thousandth of where the substep started
                Precondition(n, with);
                double next = Dot(_cr, 0, _cz, 0, 3 * n), beta = next / rz;
                if (next < most && Math.Abs(Worked(n)) < _spare + Moves * _inert) break;
                if (!with && since >= patience)
                {
                    // longer than it would have taken with the factor
                    Frames(n);
                    if (!_outright || _stale) Factor(n);
                    _apart = _outright ? Math.Min(2 * _apart, 1000) : 20;
                    (with, _outright, _again, since) = (true, true, _apart, 0);
                    Precondition(n, true);
                    (next, beta) = (Dot(_cr, 0, _cz, 0, 3 * n), 0);
                }

                rz = next;
                for (int a = 0; a < 3; a++) Follow(_cd, a * _run + _pad, _cz, a * n, beta, n);
            }

            Took(since, goesOn, with);
            (Solves, SolveIterations) = (Solves + 1, SolveIterations + LastIterations);
        }

#if NETSTANDARD2_1
        private static Vector<double> At(double[] a, int i) => new Vector<double>(a, i);

        private static void Store(Vector<double> v, double[] to, int i) => v.CopyTo(to, i);

        private static Vector<float> At(float[] a, int i) => new Vector<float>(a, i);

        private static void Store(Vector<float> v, float[] to, int i) => v.CopyTo(to, i);
#else
        // (every index is a run's own, laid out with the runs: asked again at each of some hundred loads a particle, the bounds took as long as the sums)
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static Vector<double> At(double[] a, int i) => Vector.LoadUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(a), (nuint)i);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static void Store(Vector<double> v, double[] to, int i) => v.StoreUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(to), (nuint)i);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static Vector<float> At(float[] a, int i) => Vector.LoadUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(a), (nuint)i);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static void Store(Vector<float> v, float[] to, int i) => v.StoreUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(to), (nuint)i);
#endif

        /// <summary>
        /// [kumas-hiz] A sheet goes on much as it went: as far along its last substep's way as leaves the least out of balance, and the solve from there. True when it went.
        /// </summary>
        private bool GoOn(int n, bool with)
        {
            for (int a = 0; a < 3; a++) Array.Copy(_goes, a * n, _cd, a * _run + _pad, n);
            double dr = 0, dq = 0;
            for (int a = 0; a < 3; a++) dr += Dot(_cd, a * _run + _pad, _cr, a * n, n);
            if (!(dr > 0)) return false;
            Multiply(n);
            for (int a = 0; a < 3; a++) dq += Dot(_cd, a * _run + _pad, _cq, a * _run + _pad, n);
            if (!(dq > 0)) return false;
            double by = dr / dq;
            for (int a = 0; a < 3; a++)
            {
                Add(_cx, a * n, _cd, a * _run + _pad, by, n);
                Add(_cr, a * n, _cq, a * _run + _pad, -by, n);
            }

            Precondition(n, with);
            return true;
        }

        /// <summary>
        /// q = (M/h² + H)·d over the free particles; a pinned one's d is nought, and so is its q. Every constraint's pushes first, then what comes together at each particle:
        /// each particle's sum is read and written once, not once for each end of each kind.
        /// </summary>
        private void Multiply(int n)
        {
            double[] d = _cd, q = _cq;
            int w = Vector<double>.Count, x = _pad, y = _run + _pad, z = 2 * _run + _pad;
            bool twists = _twists.Length > 0;
            for (int k = 0; k < n; k += w) Pushes(k);
            for (int a = 0; a < 3; a++)
            {
                int at = a * _run + _pad;
                for (int k = 0; k < n; k += w) Store(Gathered(At(d, at + k) * At(_heavy, k), a, k, twists), q, at + k);
            }

            MultiplyTouches(d, q);
            for (int k = 0; k < n; k++)
                if (_pinned[k]) q[x + k] = q[y + k] = q[z + k] = 0;
        }

        /// <summary>What the constraints push a vector's width of particles with along x, y or z, added to <paramref name="sum"/>.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private Vector<double> Gathered(Vector<double> sum, int a, int k, bool twists)
        {
            var f = _pushes;
            // where each kind's run along this axis begins, its first particle's place
            int m = 3 * _run, u = Ny, s0 = a * _run + _pad + k, s1 = s0 + m, s2 = s1 + m, s3 = s2 + m, a0 = s3 + m, b0 = a0 + m, a1 = b0 + m, b1 = a1 + m, t = b1 + m;
            sum = sum + At(f, s0) - At(f, s0 - u) + At(f, s1) - At(f, s1 - 1) + At(f, s2) - At(f, s2 - u - 1) + At(f, s3 - u) - At(f, s3 - 1)
                + At(f, a0 + u) - At(f, a0) - At(f, b0) + At(f, b0 - u) + At(f, a1 + 1) - At(f, a1) - At(f, b1) + At(f, b1 - 1);
            return twists ? sum + At(f, t) - At(f, t - u) - At(f, t - 1) + At(f, t - u - 1) : sum;
        }

        /// <summary>What the constraints at a vector's width of places push with, each kind's in its own run.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void Pushes(int k)
        {
            double[] d = _cd, f = _pushes;
            int m = _run, u = Ny, x = _pad + k, y = x + m, z = y + m, to = _pad + k;
            Vector<double> x0 = At(d, x), y0 = At(d, y), z0 = At(d, z), xu = At(d, x + u), yu = At(d, y + u), zu = At(d, z + u);
            Vector<double> x1 = At(d, x + 1), y1 = At(d, y + 1), z1 = At(d, z + 1), xd = At(d, x + u + 1), yd = At(d, y + u + 1), zd = At(d, z + u + 1);
            Spring(_spring[0].C, x0 - xu, y0 - yu, z0 - zu, to);
            Spring(_spring[1].C, x0 - x1, y0 - y1, z0 - z1, to + 3 * m);
            Spring(_spring[2].C, x0 - xd, y0 - yd, z0 - zd, to + 6 * m);
            Spring(_spring[3].C, xu - x1, yu - y1, zu - z1, to + 9 * m);
            Bend(_bend[0].C, At(d, x - u) - x0, At(d, y - u) - y0, At(d, z - u) - z0, xu - x0, yu - y0, zu - z0, to + 12 * m);
            Bend(_bend[1].C, At(d, x - 1) - x0, At(d, y - 1) - y0, At(d, z - 1) - z0, x1 - x0, y1 - y0, z1 - z0, to + 18 * m);
            if (_twists.Length == 0) return;
            var c = _twist.C;
            Vector<double> ux = At(c, x), uy = At(c, y), uz = At(c, z);
            var sum = ux * (x0 - xu - x1 + xd) + uy * (y0 - yu - y1 + yd) + uz * (z0 - zu - z1 + zd);
            to += 24 * m;
            Store(ux * sum, f, to);
            Store(uy * sum, f, to + m);
            Store(uz * sum, f, to + 2 * m);

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
            void Spring(double[] c, Vector<double> rx, Vector<double> ry, Vector<double> rz, int to)
            {
                Vector<double> ux = At(c, x), uy = At(c, y), uz = At(c, z), s = At(c, z + m);
                var along = ux * rx + uy * ry + uz * rz;
                Store(rx * s + ux * along, f, to);
                Store(ry * s + uy * along, f, to + m);
                Store(rz * s + uz * along, f, to + 2 * m);
            }

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
            void Bend(double[] c, Vector<double> ox, Vector<double> oy, Vector<double> oz, Vector<double> ex, Vector<double> ey, Vector<double> ez, int to)
            {
                Vector<double> ax = At(c, x), ay = At(c, y), az = At(c, z), bx = At(c, z + m), by = At(c, z + 2 * m), bz = At(c, z + 3 * m);
                var sum = ax * ox + ay * oy + az * oz + bx * ex + by * ey + bz * ez;
                Store(ax * sum, f, to);
                Store(ay * sum, f, to + m);
                Store(az * sum, f, to + 2 * m);
                Store(bx * sum, f, to + 3 * m);
                Store(by * sum, f, to + 4 * m);
                Store(bz * sum, f, to + 5 * m);
            }
        }

        /// <summary>z = each particle's own block's inverse on r; or the whole system's, but for the sheet's touches on itself.</summary>
        private void Precondition(int n, bool with)
        {
            if (with)
            {
                Outright(n);
                return;
            }

            double[] m = _inverse, r = _cr, t = _cz;
            int xx = 0, yy = n, zz = 2 * n, xy = 3 * n, xz = 4 * n, yz = 5 * n, k = 0, w = Vector<double>.Count;
            for (; k + w <= n; k += w)
            {
                Vector<double> x = At(r, k), y = At(r, n + k), z = At(r, 2 * n + k);
                Vector<double> a = At(m, xy + k), b = At(m, xz + k), c = At(m, yz + k);
                Store(At(m, xx + k) * x + a * y + b * z, t, k);
                Store(a * x + At(m, yy + k) * y + c * z, t, n + k);
                Store(b * x + c * y + At(m, zz + k) * z, t, 2 * n + k);
            }

            for (; k < n; k++)
            {
                double x = r[k], y = r[n + k], z = r[2 * n + k];
                t[k] = m[xx + k] * x + m[xy + k] * y + m[xz + k] * z;
                t[n + k] = m[xy + k] * x + m[yy + k] * y + m[yz + k] * z;
                t[2 * n + k] = m[xz + k] * x + m[yz + k] * y + m[zz + k] * z;
            }
        }

        /// <summary>to += from · s.</summary>
        private static void Add(double[] to, int at, double[] from, int start, double s, int n)
        {
            var by = new Vector<double>(s);
            int k = 0, w = Vector<double>.Count;
            for (; k + w <= n; k += w) Store(At(to, at + k) + At(from, start + k) * by, to, at + k);
            for (; k < n; k++) to[at + k] += from[start + k] * s;
        }

        /// <summary>to = from + to · s.</summary>
        private static void Follow(double[] to, int at, double[] from, int start, double s, int n)
        {
            var by = new Vector<double>(s);
            int k = 0, w = Vector<double>.Count;
            for (; k + w <= n; k += w) Store(At(from, start + k) + At(to, at + k) * by, to, at + k);
            for (; k < n; k++) to[at + k] = from[start + k] + to[at + k] * s;
        }

        /// <summary>The sum of the products, in four running sums whatever the processor adds at once.</summary>
        private static double Dot(double[] a, int ia, double[] b, int ib, int n)
        {
            double s0 = 0, s1 = 0, s2 = 0, s3 = 0;
            int k = 0;
            if (Vector<double>.Count == 4)
            {
                var sum = Vector<double>.Zero;
                for (; k + 4 <= n; k += 4) sum += At(a, ia + k) * At(b, ib + k);
                (s0, s1, s2, s3) = (sum[0], sum[1], sum[2], sum[3]);
            }

            for (; k + 4 <= n; k += 4)
            {
                s0 += a[ia + k] * b[ib + k];
                s1 += a[ia + k + 1] * b[ib + k + 1];
                s2 += a[ia + k + 2] * b[ib + k + 2];
                s3 += a[ia + k + 3] * b[ib + k + 3];
            }

            for (; k < n; k++) s0 += a[ia + k] * b[ib + k];
            return s0 + s1 + (s2 + s3);
        }
    }
}
