using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kumas-hiz] The sheet's constraints where its particles are now, for the Newton step: each one's direction, force and stiffness, the energy they hold, and what comes
    /// together of them at each particle. A grid's constraints all look alike, a spring at each place to the next along u, along v and on each diagonal, a bend along u and
    /// v, a cell's twist: each kind is worked out over the whole sheet with the processor's vectors, one there is none of (past an edge, or torn) with a stiffness of nought.
    /// </summary>
    public sealed partial class ClothSheet
    {
        // what the constraints are made of, at their places: a spring's stiffness and rest, the root of a bend's and of a twist's stiffness, a bend's rest
        private double[] _made = Array.Empty<double>();
        private bool _asMade;   // they stand as the constraints are: not once something tore or took a set
        private double[] _place = Array.Empty<double>();   // the particles' places, x y z
        private double[] _force = Array.Empty<double>(), _stiff = Array.Empty<double>();   // the energy's gradient at each particle (x y z), and its stiffness there (xx yy zz xy xz yz)
        private double[] _went = Array.Empty<double>();   // how far each particle went over the substep
        private double[] _goes = Array.Empty<double>();   // and would go over this one, going on as it went, from where the solve starts
        private double[] _holds = Array.Empty<double>();   // the energy of what stands at each place (J, twice)
        private const int Springs = 0, Rests = 4, Bends = 8, Turns = 10, TwistRoot = 12, Next = 13, Made = 17;   // Next: whether there is a particle after it along v, before it, after it along u, before it

        private void Make()
        {
            _asMade = true;
            Array.Clear(_made, 0, _made.Length);
            for (int c = 0; c < _links.Length; c++)
            {
                int i = _springAt[c] / _x.Length, at = _pad + _springAt[c] % _x.Length;
                _made[(Springs + i) * _run + at] = 1 / _links[c].Compliance;
                _made[(Rests + i) * _run + at] = _links[c].Rest;
            }

            for (int c = 0; c < _hinges.Length; c++)
            {
                int i = _bendAt[c] / _x.Length, at = _pad + _bendAt[c] % _x.Length;
                _made[(Bends + i) * _run + at] = Math.Sqrt(Math.Max(0, _hinges[c].K));
                _made[(Turns + i) * _run + at] = _hinges[c].Rest;
            }

            for (int c = 0; c < _twists.Length; c++) _made[TwistRoot * _run + _pad + _twistAt[c]] = Math.Sqrt(1 / _twists[c].Compliance);
            for (int k = 0; k < _x.Length; k++)
            {
                int i = k / Ny, j = k % Ny, at = Next * _run + _pad + k;
                (_made[at], _made[at + _run], _made[at + 2 * _run], _made[at + 3 * _run]) = (j < Ny - 1 ? 1 : 0, j > 0 ? 1 : 0, i < Nx - 1 ? 1 : 0, i > 0 ? 1 : 0);
            }
        }

        /// <summary>Each constraint's direction, force and stiffness at the particles' places now. The energy of their inertia and their constraints (J).</summary>
        private double Linearise(double invH2)
        {
            int n = _x.Length, w = Vector<double>.Count;
            if (_cx.Length != 3 * n) LayOut();
            if (!_asMade) Make();
            int m = _run, p = _pad;
            double inert = 0;
            for (int k = 0; k < n; k++)
            {
                double mh = _heavy[k] = _pinned[k] ? 0 : _m[k] * invH2;
                var at = _p[k];
                var off = at - _y[k];
                (_place[p + k], _place[p + m + k], _place[p + 2 * m + k]) = (at.X, at.Y, at.Z);
                (_force[p + k], _force[p + m + k], _force[p + 2 * m + k]) = (off.X * mh, off.Y * mh, off.Z * mh);
                inert += _holds[k] = mh * off.LengthSquared;
            }

            _inert = inert;
            // (the last vector runs on into the room after the sheet, where nothing stands and nothing comes of it)
            for (int k = 0; k < n; k += w) Strain(k);
            for (int k = 0; k < n; k += w) Together(k);
            return 0.5 * (Dot(_holds, 0, _ones, 0, n));
        }

        /// <summary>The constraints at a vector's width of places.</summary>
        private void Strain(int k)
        {
            double[] at = _place, made = _made, f = _pushes;
            int m = _run, u = Ny, x = _pad + k, y = x + m, z = y + m;
            var held = At(_holds, k);
            Vector<double> x0 = At(at, x), y0 = At(at, y), z0 = At(at, z), xu = At(at, x + u), yu = At(at, y + u), zu = At(at, z + u);
            Vector<double> x1 = At(at, x + 1), y1 = At(at, y + 1), z1 = At(at, z + 1), xd = At(at, x + u + 1), yd = At(at, y + u + 1), zd = At(at, z + u + 1);
            Spring(0, x0 - xu, y0 - yu, z0 - zu);
            Spring(1, x0 - x1, y0 - y1, z0 - z1);
            Spring(2, x0 - xd, y0 - yd, z0 - zd);
            Spring(3, xu - x1, yu - y1, zu - z1);
            // from each particle on to the next along v and along u, and from the one before
            Vector<double> vx = x1 - x0, vy = y1 - y0, vz = z1 - z0, ux = xu - x0, uy = yu - y0, uz = zu - z0;
            Vector<double> bvx = x0 - At(at, x - 1), bvy = y0 - At(at, y - 1), bvz = z0 - At(at, z - 1), bux = x0 - At(at, x - u), buy = y0 - At(at, y - u), buz = z0 - At(at, z - u);
            int next = Next * m + x;
            Vector<double> onV = At(made, next), backV = At(made, next + m), onU = At(made, next + 2 * m), backU = At(made, next + 3 * m);
            Bend(0, vx * onV + bvx * backV, vy * onV + bvy * backV, vz * onV + bvz * backV, bux, buy, buz, ux, uy, uz);
            Bend(1, -(ux * onU + bux * backU), -(uy * onU + buy * backU), -(uz * onU + buz * backU), bvx, bvy, bvz, vx, vy, vz);
            if (_twists.Length > 0)
            {
                Vector<double> ax = xd - x0, ay = yd - y0, az = zd - z0, bx = x1 - xu, by = y1 - yu, bz = z1 - zu;
                Vector<double> nx = ay * bz - az * by, ny = az * bx - ax * bz, nz = ax * by - ay * bx;
                var l = Vector.SquareRoot(nx * nx + ny * ny + nz * nz);
                var there = Vector.GreaterThanOrEqual(l, new Vector<double>(1e-20));
                var by1 = Vector.ConditionalSelect(there, At(made, TwistRoot * m + x) / Vector.ConditionalSelect(there, l, Vector<double>.One), Vector<double>.Zero);
                (nx, ny, nz) = (nx * by1, ny * by1, nz * by1);
                var twist = (x0 - xu - x1 + xd) * nx + (y0 - yu - y1 + yd) * ny + (z0 - zu - z1 + zd) * nz;
                held += twist * twist;
                Put3(_twist.C, x, nx, ny, nz);
                Put3(f, 24 * m + x, nx * twist, ny * twist, nz * twist);
            }

            Store(held, _holds, k);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            void Spring(int i, Vector<double> dx, Vector<double> dy, Vector<double> dz)
            {
                var l = Vector.SquareRoot(dx * dx + dy * dy + dz * dz);
                var there = Vector.GreaterThanOrEqual(l, new Vector<double>(1e-12));
                var stiff = Vector.ConditionalSelect(there, At(made, (Springs + i) * m + x), Vector<double>.Zero);
                var over = Vector<double>.One / Vector.ConditionalSelect(there, l, Vector<double>.One);
                var rest = At(made, (Rests + i) * m + x);
                var side = stiff * Vector.Max(Vector<double>.Zero, Vector<double>.One - rest * over);   // (its compression's sideways part left out, which keeps it positive)
                Vector<double> root = Vector.SquareRoot(Vector.Max(Vector<double>.Zero, stiff - side)) * over, more = l - rest, push = stiff * more * over;
                held += stiff * more * more;
                var c = _spring[i].C;
                Put3(c, x, dx * root, dy * root, dz * root);
                Store(side, c, 3 * m + x);
                Put3(f, 3 * i * m + x, dx * push, dy * push, dz * push);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            void Bend(int i, Vector<double> tx, Vector<double> ty, Vector<double> tz, Vector<double> ax, Vector<double> ay, Vector<double> az, Vector<double> bx, Vector<double> by, Vector<double> bz)
            {
                var one = Vector<double>.One;
                var tl = Vector.SquareRoot(tx * tx + ty * ty + tz * tz);
                var lies = Vector.GreaterThan(tl, new Vector<double>(1e-12));
                var over = one / Vector.ConditionalSelect(lies, tl, one);
                (tx, ty, tz) = (tx * over, ty * over, tz * over);
                Vector<double> ta = tx * ax + ty * ay + tz * az, tb = tx * bx + ty * by + tz * bz;
                (ax, ay, az, bx, by, bz) = (ax - tx * ta, ay - ty * ta, az - tz * ta, bx - tx * tb, by - ty * tb, bz - tz * tb);
                Vector<double> la = ax * ax + ay * ay + az * az, lb = bx * bx + by * by + bz * bz, tiny = new Vector<double>(1e-20);
                var there = Vector.BitwiseAnd(lies, Vector.BitwiseAnd(Vector.GreaterThanOrEqual(la, tiny), Vector.GreaterThanOrEqual(lb, tiny)));
                var root = Vector.ConditionalSelect(there, At(made, (Bends + i) * m + x), Vector<double>.Zero);
                var turned = Angle(tx * (ay * bz - az * by) + ty * (az * bx - ax * bz) + tz * (ax * by - ay * bx), ax * bx + ay * by + az * bz) - At(made, (Turns + i) * m + x);
                Vector<double> half = new Vector<double>(Math.PI), whole = new Vector<double>(2 * Math.PI);
                turned = Vector.ConditionalSelect(Vector.GreaterThan(turned, half), turned - whole, Vector.ConditionalSelect(Vector.LessThan(turned, -half), turned + whole, turned)) * root;
                held += turned * turned;
                Vector<double> ka = root / Vector.ConditionalSelect(there, la, one), kb = root / Vector.ConditionalSelect(there, lb, one);
                Vector<double> gx = (ty * az - tz * ay) * ka, gy = (tz * ax - tx * az) * ka, gz = (tx * ay - ty * ax) * ka;
                Vector<double> hx = (ty * bz - tz * by) * kb, hy = (tz * bx - tx * bz) * kb, hz = (tx * by - ty * bx) * kb;
                var c = _bend[i].C;
                Put3(c, x, gx, gy, gz);
                Put3(c, 3 * m + x, hx, hy, hz);
                Put3(f, (12 + 6 * i) * m + x, gx * turned, gy * turned, gz * turned);
                Put3(f, (15 + 6 * i) * m + x, hx * turned, hy * turned, hz * turned);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            void Put3(double[] to, int first, Vector<double> a, Vector<double> b, Vector<double> c)
            {
                Store(a, to, first);
                Store(b, to, first + m);
                Store(c, to, first + 2 * m);
            }
        }

        /// <summary>What comes together at a vector's width of particles: the constraints' forces on them, and their stiffness there.</summary>
        private void Together(int k)
        {
            int m = _run, u = Ny, at = _pad + k;
            bool twists = _twists.Length > 0;
            for (int a = 0; a < 3; a++) Store(Gathered(At(_force, a * m + at), a, k, twists), _force, a * m + at);
            Vector<double> xx, yy, zz, xy, xz, yz, side;
            xy = xz = yz = side = Vector<double>.Zero;
            xx = yy = zz = At(_heavy, k);
            for (int i = 0; i < 4; i++)
            {
                var (a, b) = _springEnds[i];
                var c = _spring[i].C;
                side += At(c, 3 * m + at - a) + At(c, 3 * m + at - b);
                Of(c, at - a);
                Of(c, at - b);
            }

            for (int i = 0; i < 2; i++)
            {
                int e = i == 0 ? u : 1;
                var c = _bend[i].C;
                Of(c, at + e);
                Of(c, 3 * m + at - e);
                Add(At(c, at) + At(c, 3 * m + at), At(c, m + at) + At(c, 4 * m + at), At(c, 2 * m + at) + At(c, 5 * m + at));
            }

            if (twists)
            {
                var c = _twist.C;
                Of(c, at);
                Of(c, at - u);
                Of(c, at - 1);
                Of(c, at - u - 1);
            }

            double[] to = _stiff;
            Store(xx + side, to, at);
            Store(yy + side, to, m + at);
            Store(zz + side, to, 2 * m + at);
            Store(xy, to, 3 * m + at);
            Store(xz, to, 4 * m + at);
            Store(yz, to, 5 * m + at);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            void Of(double[] c, int place) => Add(At(c, place), At(c, m + place), At(c, 2 * m + place));

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            void Add(Vector<double> x, Vector<double> y, Vector<double> z)
            {
                xx += x * x;
                yy += y * y;
                zz += z * z;
                xy += x * y;
                xz += x * z;
                yz += y * z;
            }
        }

        /// <summary>y over x as an angle, −π…π, to the last bit or two: the processor has none for a vector, and each system's own differs in its last bit.</summary>
        internal static Vector<double> Angle(Vector<double> y, Vector<double> x)
        {
            Vector<double> ax = Vector.Abs(x), ay = Vector.Abs(y), hi = Vector.Max(ax, ay), lo = Vector.Min(ax, ay), one = Vector<double>.One, zero = Vector<double>.Zero;
            var t = lo / Vector.ConditionalSelect(Vector.Equals(hi, zero), one, hi);
            var far = Vector.GreaterThan(t, new Vector<double>(0.66));   // from an eighth of a turn
            t = Vector.ConditionalSelect(far, (t - one) / (t + one), t);
            var s = t * t;
            var above = ((((new Vector<double>(-8.750608600031904122785E-1) * s + new Vector<double>(-1.615753718733365076637E1)) * s + new Vector<double>(-7.500855792314704667340E1)) * s
                + new Vector<double>(-1.228866684490136173410E2)) * s + new Vector<double>(-6.485021904942025371773E1)) * s;
            var below = ((((s + new Vector<double>(2.485846490142306297962E1)) * s + new Vector<double>(1.650270098316988542046E2)) * s + new Vector<double>(4.328810604912902668951E2)) * s
                + new Vector<double>(4.853903996359136964868E2)) * s + new Vector<double>(1.945506571482613964425E2);
            var a = t + t * (above / below) + Vector.ConditionalSelect(far, new Vector<double>(Math.PI / 4), zero);
            a = Vector.ConditionalSelect(Vector.GreaterThan(ay, ax), new Vector<double>(Math.PI / 2) - a, a);
            a = Vector.ConditionalSelect(Vector.LessThan(x, zero), new Vector<double>(Math.PI) - a, a);
            return Vector.ConditionalSelect(Vector.LessThan(y, zero), -a, a);
        }

        /// <summary>The system's right side and its preconditioner. What is out of balance, an energy (J): each particle's force against its own stiffness.</summary>
        private double RightSide()
        {
            int n = _x.Length, m = _run, p = _pad, w = Vector<double>.Count, k = 0;
            double[] f = _force, h = _stiff, inv = _inverse, r = _cr;
            var zero = Vector<double>.Zero;
            for (; k + w <= n; k += w)
            {
                var free = Vector.GreaterThan(At(_heavy, k), zero);
                Vector<double> x = Vector.ConditionalSelect(free, At(f, p + k), zero), y = Vector.ConditionalSelect(free, At(f, p + m + k), zero), z = Vector.ConditionalSelect(free, At(f, p + 2 * m + k), zero);
                Store(-x, r, k);
                Store(-y, r, n + k);
                Store(-z, r, 2 * n + k);
                Vector<double> xx = At(h, p + k), yy = At(h, p + m + k), zz = At(h, p + 2 * m + k), xy = At(h, p + 3 * m + k), xz = At(h, p + 4 * m + k), yz = At(h, p + 5 * m + k);
                Vector<double> c00 = yy * zz - yz * yz, c01 = xz * yz - xy * zz, c02 = xy * yz - xz * yy, det = xx * c00 + xy * c01 + xz * c02;
                var has = Vector.BitwiseAnd(free, Vector.GreaterThan(Vector.Abs(det), new Vector<double>(1e-300)));
                var over = Vector.ConditionalSelect(has, Vector<double>.One / Vector.ConditionalSelect(has, det, Vector<double>.One), zero);
                Vector<double> ixx = c00 * over, iyy = (xx * zz - xz * xz) * over, izz = (xx * yy - xy * xy) * over, ixy = c01 * over, ixz = c02 * over, iyz = (xy * xz - xx * yz) * over;
                Store(ixx, inv, k);
                Store(iyy, inv, n + k);
                Store(izz, inv, 2 * n + k);
                Store(ixy, inv, 3 * n + k);
                Store(ixz, inv, 4 * n + k);
                Store(iyz, inv, 5 * n + k);
                Store(x * x * ixx + y * y * iyy + z * z * izz + new Vector<double>(2) * (x * y * ixy + x * z * ixz + y * z * iyz), _holds, k);
            }

            for (; k < n; k++)
            {
                bool free = _heavy[k] > 0;
                double x = free ? f[p + k] : 0, y = free ? f[p + m + k] : 0, z = free ? f[p + 2 * m + k] : 0;
                (r[k], r[n + k], r[2 * n + k]) = (-x, -y, -z);
                double xx = h[p + k], yy = h[p + m + k], zz = h[p + 2 * m + k], xy = h[p + 3 * m + k], xz = h[p + 4 * m + k], yz = h[p + 5 * m + k];
                double c00 = yy * zz - yz * yz, c01 = xz * yz - xy * zz, c02 = xy * yz - xz * yy, det = xx * c00 + xy * c01 + xz * c02;
                double over = free && Math.Abs(det) > 1e-300 ? 1 / det : 0;
                double ixx = c00 * over, iyy = (xx * zz - xz * xz) * over, izz = (xx * yy - xy * xy) * over, ixy = c01 * over, ixz = c02 * over, iyz = (xy * xz - xx * yz) * over;
                (inv[k], inv[n + k], inv[2 * n + k], inv[3 * n + k], inv[4 * n + k], inv[5 * n + k]) = (ixx, iyy, izz, ixy, ixz, iyz);
                _holds[k] = x * x * ixx + y * y * iyy + z * z * izz + 2 * (x * y * ixy + x * z * ixz + y * z * iyz);
            }

            for (k = 0; k < n; k++)
            {
                var way = _p[k] - _x[k];
                (_went[k], _went[n + k], _went[2 * n + k]) = (way.X, way.Y, way.Z);
            }

            _work -= Dot(r, 0, _went, 0, 3 * n);
            return Dot(_holds, 0, _ones, 0, n);
        }

        /// <summary>The work of what the solve leaves out of balance over the substep (J): what it would give the sheet from nowhere.</summary>
        private double Worked(int n) => -(Dot(_cr, 0, _went, 0, 3 * n) + Dot(_cr, 0, _cx, 0, 3 * n));
    }
}
