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
            public Run(int numbers, int n) => C = new double[numbers * n];

            public readonly double[] C;
        }

        // springs: the direction scaled by the root of the stiffness along it (x y z), and the stiffness across it
        private readonly Run[] _spring = new Run[4];

        // bends: the two outer particles' gradients, scaled by the root of the bend's stiffness; twists: the cell's normal, so scaled
        private readonly Run[] _bend = new Run[2];
        private Run _twist = new Run(0, 0);

        /// <summary>Where each constraint stands: a spring's kind · n + its place, a bend's, a twist's place.</summary>
        private int[] _springAt = Array.Empty<int>(), _bendAt = Array.Empty<int>(), _twistAt = Array.Empty<int>();

        /// <summary>How far each kind of spring's two ends are from its place.</summary>
        private (int A, int B)[] _springEnds = Array.Empty<(int, int)>();

        private double[] _heavy = Array.Empty<double>();   // M/h²
        private double[] _inverse = Array.Empty<double>();   // each particle's inverse 3 × 3 block (xx yy zz xy xz yz), the preconditioner
        private Sym[] _diag = Array.Empty<Sym>();
        private Vec3[] _grad = Array.Empty<Vec3>(), _from = Array.Empty<Vec3>();

        // the vectors x y z as three runs; d and q with room for two grid lines before and after each
        private double[] _cr = Array.Empty<double>(), _cz = Array.Empty<double>(), _cx = Array.Empty<double>(), _cd = Array.Empty<double>(), _cq = Array.Empty<double>();
        private const double Rough = 1e-2;
        private double _work, _spare;   // the work over the substep of what is left out of balance, and how much of it is let be (J)
        private double _solveFrom, _inert;   // the first solve's residual; twice the inertia's energy
        private double[] _push1 = Array.Empty<double>(), _push2 = Array.Empty<double>();
        private int _pad, _run;

        private void LayOut()
        {
            int n = _x.Length;
            _pad = 2 * Ny + 2;
            _run = n + 2 * _pad;
            for (int i = 0; i < 4; i++) _spring[i] = new Run(4, n);
            for (int i = 0; i < 2; i++) _bend[i] = new Run(6, n);
            _twist = new Run(3, n);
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
            _heavy = new double[n];
            _inverse = new double[6 * n];
            _diag = new Sym[n];
            _grad = new Vec3[n];
            _from = new Vec3[n];
            _cr = new double[3 * n];
            _cz = new double[3 * n];
            _cx = new double[3 * n];
            _cd = new double[3 * _run];
            _cq = new double[3 * _run];
            _push1 = new double[3 * n];
            _push2 = new double[3 * n];
        }

        /// <summary>Each constraint's direction, force and stiffness at the particles' places now. The energy of their inertia and their constraints (J).</summary>
        private double Linearise(double invH2)
        {
            int n = _x.Length;
            if (_cx.Length != 3 * n) LayOut();
            double energy = 0;
            for (int k = 0; k < n; k++)
            {
                double mh = _heavy[k] = _pinned[k] ? 0 : _m[k] * invH2;
                var off = _p[k] - _y[k];
                energy += mh * off.LengthSquared;
                _grad[k] = off * mh;
                _diag[k] = new Sym { Xx = mh, Yy = mh, Zz = mh };
            }

            _inert = energy;
            for (int c = 0; c < _links.Length; c++)
            {
                ref var l = ref _links[c];
                var d = _p[l.A] - _p[l.B];
                double len = d.Length, kk = 1 / l.Compliance, side = 0;
                var along = Vec3.Zero;
                if (len >= 1e-12 && kk > 0)
                {
                    var dir = d / len;
                    side = kk * Math.Max(0, 1 - l.Rest / len);   // (its compression's sideways part left out, which keeps it positive)
                    along = dir * Math.Sqrt(kk - side);
                    var f = dir * (kk * (len - l.Rest));
                    energy += kk * (len - l.Rest) * (len - l.Rest);
                    _grad[l.A] += f;
                    _grad[l.B] -= f;
                    _diag[l.A].Add(along, side);
                    _diag[l.B].Add(along, side);
                }

                int at = _springAt[c] % n;
                var run = _spring[_springAt[c] / n].C;
                (run[at], run[n + at], run[2 * n + at], run[3 * n + at]) = (along.X, along.Y, along.Z, side);
            }

            for (int c = 0; c < _hinges.Length; c++)
            {
                ref var hg = ref _hinges[c];
                Vec3 ga = Vec3.Zero, gb = Vec3.Zero;
                if (hg.K > 0)
                {
                    double phi = Turn(ref hg, _p, out var t, out var a, out var b), la = a.LengthSquared, lb = b.LengthSquared;
                    if (la >= 1e-20 && lb >= 1e-20)
                    {
                        double root = Math.Sqrt(hg.K), err = phi - hg.Rest;
                        if (err > Math.PI) err -= 2 * Math.PI;
                        else if (err < -Math.PI) err += 2 * Math.PI;
                        energy += hg.K * err * err;
                        ga = t.Cross(a) * (root / la);
                        gb = t.Cross(b) * (root / lb);
                        var gm = -(ga + gb);
                        _grad[hg.A] += ga * (root * err);
                        _grad[hg.M] += gm * (root * err);
                        _grad[hg.B] += gb * (root * err);
                        _diag[hg.A].Add(ga, 0);
                        _diag[hg.M].Add(gm, 0);
                        _diag[hg.B].Add(gb, 0);
                    }
                }

                int at = _bendAt[c] % n;
                var run = _bend[_bendAt[c] / n].C;
                (run[at], run[n + at], run[2 * n + at]) = (ga.X, ga.Y, ga.Z);
                (run[3 * n + at], run[4 * n + at], run[5 * n + at]) = (gb.X, gb.Y, gb.Z);
            }

            for (int c = 0; c < _twists.Length; c++)
            {
                ref var tw = ref _twists[c];
                var nrm = (_p[tw.D] - _p[tw.A]).Cross(_p[tw.C] - _p[tw.B]);
                double nl = nrm.Length, kt = 1 / tw.Compliance;
                if (nl >= 1e-20 && kt > 0)
                {
                    nrm *= Math.Sqrt(kt) / nl;
                    double twist = (_p[tw.A] - _p[tw.B] - _p[tw.C] + _p[tw.D]).Dot(nrm);
                    var f = nrm * twist;
                    energy += twist * twist;
                    _grad[tw.A] += f;
                    _grad[tw.B] -= f;
                    _grad[tw.C] -= f;
                    _grad[tw.D] += f;
                    _diag[tw.A].Add(nrm, 0);
                    _diag[tw.B].Add(nrm, 0);
                    _diag[tw.C].Add(nrm, 0);
                    _diag[tw.D].Add(nrm, 0);
                }
                else nrm = Vec3.Zero;

                int at = _twistAt[c];
                var run = _twist.C;
                (run[at], run[n + at], run[2 * n + at]) = (nrm.X, nrm.Y, nrm.Z);
            }

            return 0.5 * energy;
        }

        /// <summary>The system's right side and its preconditioner. What is out of balance, an energy (J): each particle's force against its own stiffness.</summary>
        private double RightSide()
        {
            int n = _x.Length;
            double off = 0;
            for (int k = 0; k < n; k++)
            {
                var g = _pinned[k] ? Vec3.Zero : _grad[k];
                _work += g.Dot(_p[k] - _x[k]);
                (_cr[k], _cr[n + k], _cr[2 * n + k]) = (-g.X, -g.Y, -g.Z);
                Invert(k);
                var m = _inverse;
                off += g.X * g.X * m[k] + g.Y * g.Y * m[n + k] + g.Z * g.Z * m[2 * n + k] + 2 * (g.X * g.Y * m[3 * n + k] + g.X * g.Z * m[4 * n + k] + g.Y * g.Z * m[5 * n + k]);
            }

            return off;
        }

        /// <summary>The work of what the solve leaves out of balance over the substep (J): what it would give the sheet from nowhere.</summary>
        private double Worked(int n)
        {
            double work = 0;
            for (int k = 0; k < n; k++)
                if (!_pinned[k])
                {
                    var way = _p[k] - _x[k];
                    work -= _cr[k] * (way.X + _cx[k]) + _cr[n + k] * (way.Y + _cx[n + k]) + _cr[2 * n + k] * (way.Z + _cx[2 * n + k]);
                }

            return work;
        }

        private void Invert(int k)
        {
            int n = _x.Length;
            var m = _inverse;
            ref var h = ref _diag[k];
            double c00 = h.Yy * h.Zz - h.Yz * h.Yz, c01 = h.Xz * h.Yz - h.Xy * h.Zz, c02 = h.Xy * h.Yz - h.Xz * h.Yy;
            double det = h.Xx * c00 + h.Xy * c01 + h.Xz * c02;
            double w = _pinned[k] || !(Math.Abs(det) > 1e-300) ? 0 : 1 / det;
            m[k] = c00 * w;
            m[n + k] = (h.Xx * h.Zz - h.Xz * h.Xz) * w;
            m[2 * n + k] = (h.Xx * h.Yy - h.Xy * h.Xy) * w;
            m[3 * n + k] = c01 * w;
            m[4 * n + k] = c02 * w;
            m[5 * n + k] = (h.Xy * h.Xz - h.Xx * h.Yz) * w;
        }

        /// <summary>The Newton step, as near as what is left out of balance is worth <paramref name="enough"/> (J), or a <see cref="Rough"/> part of what there was: the next pass looks at the touches again anyway.</summary>
        private void Solve(double enough)
        {
            int n = _x.Length;
            Array.Clear(_cx, 0, _cx.Length);
            double r0 = Dot(_cr, 0, _cr, 0, 3 * n);
            if (!(r0 > 0)) return;
            if (_solveFrom == 0) _solveFrom = r0;   // [kumas-temas] a solve gone on with is as near as the first
            _outright = _factored > 0;
            if (_outright)
            {
                Factor(n);   // Mechanics/Cloth.Factor.cs
                _factored--;
            }

            Precondition(n);
            double rz = Dot(_cr, 0, _cz, 0, 3 * n), most = Math.Max(enough, Rough * rz);
            for (int a = 0; a < 3; a++) Array.Copy(_cz, a * n, _cd, a * _run + _pad, n);
            LastIterations = 0;
            LastResidual = 1;
            for (int it = 0; it < Iterations; it++)
            {
                Multiply(n);
                double dq = 0;
                for (int a = 0; a < 3; a++) dq += Dot(_cd, a * _run + _pad, _cq, a * _run + _pad, n);
                LastIterations = it + 1;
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
                Precondition(n);
                double next = Dot(_cr, 0, _cz, 0, 3 * n), beta = next / rz;
                if (!_outright && it == Dear)
                {
                    (_outright, _factored) = (true, 20);
                    Factor(n);
                    Precondition(n);
                    (next, beta) = (Dot(_cr, 0, _cz, 0, 3 * n), 0);
                }

                if (!_outright && next < most && Math.Abs(Worked(n)) < _spare + 0.25 * _inert) break;
                rz = next;
                for (int a = 0; a < 3; a++) Follow(_cd, a * _run + _pad, _cz, a * n, beta, n);
            }
        }

#if NETSTANDARD2_1
        private static Vector<double> At(double[] a, int i) => new Vector<double>(a, i);

        private static void Store(Vector<double> v, double[] to, int i) => v.CopyTo(to, i);
#else
        // (every index is a run's own, laid out with the runs: asked again at each of some hundred loads a particle, the bounds took as long as the sums)
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static Vector<double> At(double[] a, int i) => Vector.LoadUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(a), (nuint)i);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static void Store(Vector<double> v, double[] to, int i) => v.StoreUnsafe(ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(to), (nuint)i);
#endif

        /// <summary>q = (M/h² + H)·d over the free particles; a pinned one's d is nought, and so is its q.</summary>
        private void Multiply(int n)
        {
            double[] d = _cd, q = _cq, f = _push1, g = _push2;
            int w = Vector<double>.Count, x = _pad, y = _run + _pad, z = 2 * _run + _pad;
            Array.Clear(q, 0, q.Length);
            for (int a = 0; a < 3; a++)
            {
                int at = a * _run + _pad, k = 0;
                for (; k + w <= n; k += w) Store(At(d, at + k) * At(_heavy, k), q, at + k);
                for (; k < n; k++) q[at + k] = d[at + k] * _heavy[k];
            }

            for (int i = 0; i < 4; i++)
            {
                var c = _spring[i].C;
                var (ea, eb) = _springEnds[i];
                int k = 0;
                for (; k + w <= n; k += w)
                {
                    var rx = At(d, x + ea + k) - At(d, x + eb + k);
                    var ry = At(d, y + ea + k) - At(d, y + eb + k);
                    var rz = At(d, z + ea + k) - At(d, z + eb + k);
                    Vector<double> ux = At(c, k), uy = At(c, n + k), uz = At(c, 2 * n + k), s = At(c, 3 * n + k);
                    var along = ux * rx + uy * ry + uz * rz;
                    Store(rx * s + ux * along, f, k);
                    Store(ry * s + uy * along, f, n + k);
                    Store(rz * s + uz * along, f, 2 * n + k);
                }

                for (; k < n; k++)
                {
                    double rx = d[x + ea + k] - d[x + eb + k], ry = d[y + ea + k] - d[y + eb + k], rz = d[z + ea + k] - d[z + eb + k];
                    double s = c[3 * n + k], along = c[k] * rx + c[n + k] * ry + c[2 * n + k] * rz;
                    f[k] = rx * s + c[k] * along;
                    f[n + k] = ry * s + c[n + k] * along;
                    f[2 * n + k] = rz * s + c[2 * n + k] * along;
                }

                Put(q, ea, f, 1, n);
                Put(q, eb, f, -1, n);
            }

            for (int i = 0; i < 2; i++)
            {
                var c = _bend[i].C;
                int e = i == 0 ? Ny : 1, k = 0;
                for (; k + w <= n; k += w)
                {
                    Vector<double> mx = At(d, x + k), my = At(d, y + k), mz = At(d, z + k);
                    Vector<double> ax = At(c, k), ay = At(c, n + k), az = At(c, 2 * n + k);
                    Vector<double> bx = At(c, 3 * n + k), by = At(c, 4 * n + k), bz = At(c, 5 * n + k);
                    var sum = ax * (At(d, x - e + k) - mx) + ay * (At(d, y - e + k) - my) + az * (At(d, z - e + k) - mz)
                        + bx * (At(d, x + e + k) - mx) + by * (At(d, y + e + k) - my) + bz * (At(d, z + e + k) - mz);
                    Store(ax * sum, f, k);
                    Store(ay * sum, f, n + k);
                    Store(az * sum, f, 2 * n + k);
                    Store(bx * sum, g, k);
                    Store(by * sum, g, n + k);
                    Store(bz * sum, g, 2 * n + k);
                }

                for (; k < n; k++)
                {
                    double mx = d[x + k], my = d[y + k], mz = d[z + k];
                    double sum = c[k] * (d[x - e + k] - mx) + c[n + k] * (d[y - e + k] - my) + c[2 * n + k] * (d[z - e + k] - mz)
                        + c[3 * n + k] * (d[x + e + k] - mx) + c[4 * n + k] * (d[y + e + k] - my) + c[5 * n + k] * (d[z + e + k] - mz);
                    for (int a = 0; a < 3; a++) (f[a * n + k], g[a * n + k]) = (c[a * n + k] * sum, c[(3 + a) * n + k] * sum);
                }

                Put(q, -e, f, 1, n);
                Put(q, 0, f, -1, n);
                Put(q, 0, g, -1, n);
                Put(q, e, g, 1, n);
            }

            if (_twists.Length > 0)
            {
                var c = _twist.C;
                int b = Ny, e = Ny + 1, k = 0;
                for (; k + w <= n; k += w)
                {
                    Vector<double> ux = At(c, k), uy = At(c, n + k), uz = At(c, 2 * n + k);
                    var sum = ux * (At(d, x + k) - At(d, x + b + k) - At(d, x + 1 + k) + At(d, x + e + k))
                        + uy * (At(d, y + k) - At(d, y + b + k) - At(d, y + 1 + k) + At(d, y + e + k))
                        + uz * (At(d, z + k) - At(d, z + b + k) - At(d, z + 1 + k) + At(d, z + e + k));
                    Store(ux * sum, f, k);
                    Store(uy * sum, f, n + k);
                    Store(uz * sum, f, 2 * n + k);
                }

                for (; k < n; k++)
                {
                    double sum = c[k] * (d[x + k] - d[x + b + k] - d[x + 1 + k] + d[x + e + k]) + c[n + k] * (d[y + k] - d[y + b + k] - d[y + 1 + k] + d[y + e + k])
                        + c[2 * n + k] * (d[z + k] - d[z + b + k] - d[z + 1 + k] + d[z + e + k]);
                    for (int a = 0; a < 3; a++) f[a * n + k] = c[a * n + k] * sum;
                }

                Put(q, 0, f, 1, n);
                Put(q, b, f, -1, n);
                Put(q, 1, f, -1, n);
                Put(q, e, f, 1, n);
            }

            MultiplyTouches(d, q);
            for (int k = 0; k < n; k++)
                if (_pinned[k]) q[x + k] = q[y + k] = q[z + k] = 0;
        }

        /// <summary>A run's pushes on one of its ends.</summary>
        private void Put(double[] q, int end, double[] f, double sign, int n)
        {
            var by = new Vector<double>(sign);
            for (int a = 0; a < 3; a++)
            {
                int at = a * _run + _pad + end, from = a * n, k = 0, w = Vector<double>.Count;
                for (; k + w <= n; k += w) Store(At(q, at + k) + At(f, from + k) * by, q, at + k);
                for (; k < n; k++) q[at + k] += f[from + k] * sign;
            }
        }

        /// <summary>z = each particle's own block's inverse on r; or the whole system's, but for the sheet's touches on itself.</summary>
        private void Precondition(int n)
        {
            if (_outright)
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
