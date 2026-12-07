using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Compute
{
    /// <summary>[gpu-toplu-deney] One box of the batch's world: its size, mass and friction, or fixed in place (a wall, a ramp).</summary>
    public sealed class BatchBox
    {
        public string Name { get; set; } = "";

        /// <summary>Full size along its own x, y, z (m).</summary>
        public double SizeX { get; set; } = 0.1;

        public double SizeY { get; set; } = 0.1;
        public double SizeZ { get; set; } = 0.1;
        public double Mass { get; set; } = 1;

        /// <summary>Coulomb's friction coefficient (a pair uses the mean of its two; the ground uses the box's).</summary>
        public double Friction { get; set; } = 0.5;

        /// <summary>Does not move (its mass is not used).</summary>
        public bool Fixed { get; set; }
    }

    /// <summary>[gpu-toplu-deney] A box's state in one run: position (m), orientation (w, x, y, z), velocity (m/s), angular velocity (rad/s), friction.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BatchState
    {
        public float Px, Py, Pz, Qw;
        public float Qx, Qy, Qz, Vx;
        public float Vy, Vz, Wx, Wy;
        public float Wz, Mu, Pad0, Pad1;

        public static BatchState At(double x, double y, double z, double mu) => new BatchState { Px = (float)x, Py = (float)y, Pz = (float)z, Qw = 1, Mu = (float)mu };
    }

    /// <summary>[gpu-toplu-deney] A batch's answer: every run's final state of every box (run-major), and how fast it went.</summary>
    public sealed class BatchResult
    {
        public BatchState[] Final { get; set; } = Array.Empty<BatchState>();
        public int Runs { get; set; }
        public int Bodies { get; set; }
        public int Steps { get; set; }
        public string Device { get; set; } = "cpu";
        public double Seconds { get; set; }
        public double RunsPerSecond => Seconds > 0 ? Runs / Seconds : double.PositiveInfinity;

        public ref BatchState At(int run, int body) => ref Final[run * Bodies + body];
    }

    /// <summary>
    /// [gpu-toplu-deney] Many runs of one rigid world at once (docs/gelistirici/tasarim/test-api-0.14-kalan.md, 6): the same boxes
    /// on the ground (z = 0), each run from its own start, stepped by XPBD in small steps (Macklin et al., "Small Steps in Physics
    /// Simulation", 2019): per substep the boxes move under gravity, their contacts are pushed apart once in order (the corners
    /// of each box against the ground and inside every other box), Coulomb's friction limits each contact's sideways correction
    /// to μ times its push, and the velocities are what the positions did. One GPU thread runs one run from start to end (the
    /// HLSL kernel <see cref="Source"/>); <see cref="RunCpu"/> is the same algorithm in the same single precision, run by run
    /// across the cores, so the two agree to rounding. Contacts are corner against face only: two edges crossing are not met.
    /// </summary>
    public sealed class BatchRigid
    {
        public List<BatchBox> Boxes { get; } = new List<BatchBox>();
        public double Gravity { get; set; } = 9.80665;

        /// <summary>The step (s) and how many substeps it is cut into.</summary>
        public double Step { get; set; } = 1.0 / 60;

        public int Substeps { get; set; } = 8;

        /// <summary>
        /// How many times a substep's contacts are gone through (each pass from where the last left them). 8 substeps × 4 passes
        /// leave three stacked boxes still to about a millimetre a second for the cost of 16 × 1, which leaves them at a few
        /// centimetres a second.
        /// </summary>
        public int Iterations { get; set; } = 4;

        /// <summary>
        /// The fastest a contact pushes two boxes apart in one pass (m/s): a deep overlap (boxes placed inside each other, two
        /// edges crossing unseen until a face meets) is undone over a few substeps instead of flinging the boxes at its depth over
        /// one substep. A box landing at up to this speed per pass is stopped in one substep, as before.
        /// </summary>
        public double MaxSeparation { get; set; } = 2;

        [StructLayout(LayoutKind.Sequential)]
        internal struct BoxRec
        {
            public float Hx, Hy, Hz, InvMass;
            public float Ix, Iy, Iz, Pad;   // the inverse inertia in the box's own axes
        }

        internal BoxRec[] Records()
        {
            var recs = new BoxRec[Boxes.Count];
            for (int i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i];
                double m = b.Mass, x = b.SizeX, y = b.SizeY, z = b.SizeZ;
                bool moves = !b.Fixed && m > 0;
                recs[i] = new BoxRec
                {
                    Hx = (float)(x / 2), Hy = (float)(y / 2), Hz = (float)(z / 2), InvMass = moves ? (float)(1 / m) : 0,
                    Ix = moves ? (float)(12 / (m * (y * y + z * z))) : 0, Iy = moves ? (float)(12 / (m * (x * x + z * z))) : 0, Iz = moves ? (float)(12 / (m * (x * x + y * y))) : 0,
                };
            }

            return recs;
        }

        /// <summary>The set-up's faults (empty: it can run).</summary>
        public string[] Faults(int runs, int steps)
        {
            var list = new List<string>();
            if (Boxes.Count == 0 || Boxes.Count > 64) list.Add("1 … 64 boxes");
            foreach (var b in Boxes)
                if (!(b.SizeX > 0 && b.SizeY > 0 && b.SizeZ > 0) || !(b.Fixed || b.Mass > 0) || !(b.Friction >= 0)) { list.Add("a box needs a size above 0, a mass above 0 (or fixed) and a friction of 0 or more"); break; }
            if (!(Step > 0 && Step <= 0.1) || Substeps < 1 || Substeps > 256 || Iterations < 1 || Iterations > 16) list.Add("a step of 0 … 0.1 s, 1 … 256 substeps and 1 … 16 passes");
            if (!(MaxSeparation > 0)) list.Add("a separation speed above 0");
            if (runs < 1 || runs > 1_000_000 || steps < 1) list.Add("1 … 1 000 000 runs and a step or more");
            return list.ToArray();
        }

        /// <summary>
        /// Every run from its start (<paramref name="start"/>: run-major, a state per box; a run's friction per box in Mu) for
        /// <paramref name="steps"/> steps. On a GPU device when one is given, else across the CPU's cores.
        /// </summary>
        public BatchResult Run(BatchState[] start, int runs, int steps, IGpuDevice? device = null, CancellationToken cancel = default)
        {
            var faults = Faults(runs, steps);
            if (faults.Length > 0) throw new ArgumentException(faults[0]);
            if (start.Length != runs * Boxes.Count) throw new ArgumentException("a start state per run and box");
            return device != null ? RunGpu(device, start, runs, steps, cancel) : RunCpu(start, runs, steps, cancel);
        }

        // ---------------------------------------------------------------- the CPU twin (single precision, as the kernel) ----------

        public BatchResult RunCpu(BatchState[] start, int runs, int steps, CancellationToken cancel = default)
        {
            var recs = Records();
            int nb = recs.Length;
            var state = (BatchState[])start.Clone();
            float h = (float)(Step / Substeps), g = (float)Gravity, cap = (float)(MaxSeparation * Step / Substeps);
            var watch = Stopwatch.StartNew();
            Parallel.For(0, runs, new ParallelOptions { CancellationToken = cancel }, r =>
            {
                var s = new Span<BatchState>(state, r * nb, nb);
                for (int step = 0; step < steps; step++)
                for (int sub = 0; sub < Substeps; sub++) Substep(recs, s, h, g, Iterations, ((step * Substeps + sub) & 1) != 0, cap);
            });
            return new BatchResult { Final = state, Runs = runs, Bodies = nb, Steps = steps, Device = "cpu", Seconds = watch.Elapsed.TotalSeconds };
        }

        private static void Rot(float qw, float qx, float qy, float qz, float vx, float vy, float vz, out float ox, out float oy, out float oz)
        {
            // v + 2·q×(q×v + w·v)
            float cx = qy * vz - qz * vy + qw * vx, cy = qz * vx - qx * vz + qw * vy, cz = qx * vy - qy * vx + qw * vz;
            ox = vx + 2 * (qy * cz - qz * cy);
            oy = vy + 2 * (qz * cx - qx * cz);
            oz = vz + 2 * (qx * cy - qy * cx);
        }

        private static void InvInertia(in BoxRec b, in BatchState s, float vx, float vy, float vz, out float ox, out float oy, out float oz)
        {
            Rot(s.Qw, -s.Qx, -s.Qy, -s.Qz, vx, vy, vz, out float lx, out float ly, out float lz);
            Rot(s.Qw, s.Qx, s.Qy, s.Qz, lx * b.Ix, ly * b.Iy, lz * b.Iz, out ox, out oy, out oz);
        }

        /// <summary>A rotation vector a turned onto the orientation: q + ½·(a, 0)·q, normalised.</summary>
        private static void Spin(ref BatchState s, float ax, float ay, float az)
        {
            float qw = s.Qw - 0.5f * (ax * s.Qx + ay * s.Qy + az * s.Qz);
            float qx = s.Qx + 0.5f * (ax * s.Qw + ay * s.Qz - az * s.Qy);
            float qy = s.Qy + 0.5f * (ay * s.Qw + az * s.Qx - ax * s.Qz);
            float qz = s.Qz + 0.5f * (az * s.Qw + ax * s.Qy - ay * s.Qx);
            float n = MathF.Sqrt(qw * qw + qx * qx + qy * qy + qz * qz);
            s.Qw = qw / n;
            s.Qx = qx / n;
            s.Qy = qy / n;
            s.Qz = qz / n;
        }

        private static float Weight(in BoxRec b, in BatchState s, float rx, float ry, float rz, float nx, float ny, float nz)
        {
            if (b.InvMass == 0) return 0;
            float cx = ry * nz - rz * ny, cy = rz * nx - rx * nz, cz = rx * ny - ry * nx;
            InvInertia(b, s, cx, cy, cz, out float ix, out float iy, out float iz);
            return b.InvMass + cx * ix + cy * iy + cz * iz;
        }

        /// <summary>
        /// A box takes a summed push, scaled by k (one over the contact's corners): it moves P/m and turns Θ (the summed
        /// I⁻¹(r × p)), and its velocities take the same over the substep (as (x − x₀)/h would, without subtracting two large
        /// positions in single precision).
        /// </summary>
        private static void Apply(ref BatchState s, in BoxRec b, float px, float py, float pz, float tx, float ty, float tz, float k, float h)
        {
            if (b.InvMass == 0) return;
            float dx = px * b.InvMass * k, dy = py * b.InvMass * k, dz = pz * b.InvMass * k;
            float ax = tx * k, ay = ty * k, az = tz * k;
            s.Px += dx;
            s.Py += dy;
            s.Pz += dz;
            s.Vx += dx / h;
            s.Vy += dy / h;
            s.Vz += dz / h;
            s.Wx += ax / h;
            s.Wy += ay / h;
            s.Wz += az / h;
            Spin(ref s, ax, ay, az);
        }

        /// <summary>I⁻¹(r × p) of a box (zero for a fixed one).</summary>
        private static void Torque(in BoxRec b, in BatchState s, float rx, float ry, float rz, float px, float py, float pz, out float ox, out float oy, out float oz)
        {
            if (b.InvMass == 0)
            {
                ox = oy = oz = 0;
                return;
            }

            InvInertia(b, s, ry * pz - rz * py, rz * px - rx * pz, rx * py - ry * px, out ox, out oy, out oz);
        }

        /// <summary>
        /// Point idx (0 … 15) of a box's face (axis k, side σ): its four edges, each in four steps from its corner, in the box's
        /// frame. Sampling both faces' edges covers the boundary of the patch two parallel faces share, whose corners are where
        /// the edges cross.
        /// </summary>
        private static void FacePoint(in BoxRec b, int k, float side, int idx, out float x, out float y, out float z)
        {
            int e = idx >> 2;
            float t = (idx & 3) * 0.25f;
            // the face's corners in order round it: (−,−), (+,−), (+,+), (−,+) on its two other axes
            float u0 = e == 0 || e == 3 ? -1 : 1, v0 = e < 2 ? -1 : 1;
            float u1 = e == 0 || e == 1 ? 1 : -1, v1 = e == 0 ? -1 : 1;
            if (e == 3)
            {
                u1 = -1;
                v1 = -1;
            }

            float u = u0 + (u1 - u0) * t, v = v0 + (v1 - v0) * t;
            int ka = k == 0 ? 1 : 0, kb = k == 2 ? 1 : 2;
            float hk = side * Half(b, k), ha = u * Half(b, ka), hb = v * Half(b, kb);
            if (k == 0) (x, y, z) = (hk, ha, hb);
            else if (k == 1) (x, y, z) = (ha, hk, hb);
            else (x, y, z) = (ha, hb, hk);
        }

        /// <summary>
        /// Point c of the contact and its depth (not touching when d ≤ 0). Against the ground, or two faces not parallel
        /// (axis2 &lt; 0): c &lt; 8 the incident box's corners, into the ground or into the reference face (axis, flip) within its
        /// sides (tol to spare). Two parallel faces: c &lt; 16 points of the incident face (axis2, facing the reference) into the
        /// reference face, c 16 … 31 points of the reference face into the incident one.
        /// </summary>
        private static void Probe(in BatchState a, in BoxRec ri, in BatchState b, in BoxRec rr, int refB, int axis, float flip, int axis2, float flip2, float tol, int c,
            out float px, out float py, out float pz, out float d)
        {
            px = py = pz = d = 0;
            bool faces = refB >= 0 && axis2 >= 0;
            if (!faces && c >= 8) return;
            if (faces && c >= 16)
            {
                // the reference face's point into the incident box's face that looks at it
                FacePoint(rr, axis, flip, c - 16, out float ex, out float ey, out float ez);
                Rot(b.Qw, b.Qx, b.Qy, b.Qz, ex, ey, ez, out float fx, out float fy, out float fz);
                px = b.Px + fx;
                py = b.Py + fy;
                pz = b.Pz + fz;
                Rot(a.Qw, -a.Qx, -a.Qy, -a.Qz, px - a.Px, py - a.Py, pz - a.Pz, out float vx, out float vy, out float vz);
                float v = axis2 == 0 ? vx : axis2 == 1 ? vy : vz;
                float tola = 1e-3f * MathF.Max(ri.Hx, MathF.Max(ri.Hy, ri.Hz));
                d = Half(ri, axis2) + flip2 * v;
                bool inside = (axis2 == 0 || MathF.Abs(vx) <= ri.Hx + tola) && (axis2 == 1 || MathF.Abs(vy) <= ri.Hy + tola) && (axis2 == 2 || MathF.Abs(vz) <= ri.Hz + tola);
                if (!inside || d > 2 * Half(ri, axis2)) d = 0;   // a point past the far face is not inside
                return;
            }

            float lx, ly, lz;
            if (faces) FacePoint(ri, axis2, -flip2, c, out lx, out ly, out lz);
            else
            {
                lx = (c & 1) != 0 ? ri.Hx : -ri.Hx;
                ly = (c & 2) != 0 ? ri.Hy : -ri.Hy;
                lz = (c & 4) != 0 ? ri.Hz : -ri.Hz;
            }

            Rot(a.Qw, a.Qx, a.Qy, a.Qz, lx, ly, lz, out float wx, out float wy, out float wz);
            px = a.Px + wx;
            py = a.Py + wy;
            pz = a.Pz + wz;
            if (refB < 0)
            {
                d = -pz;
                return;
            }

            Rot(b.Qw, -b.Qx, -b.Qy, -b.Qz, px - b.Px, py - b.Py, pz - b.Pz, out float ux, out float uy, out float uz);
            float u = axis == 0 ? ux : axis == 1 ? uy : uz;
            d = Half(rr, axis) - flip * u;
            bool within = (axis == 0 || MathF.Abs(ux) <= rr.Hx + tol) && (axis == 1 || MathF.Abs(uy) <= rr.Hy + tol) && (axis == 2 || MathF.Abs(uz) <= rr.Hz + tol);
            if (!within || d > 2 * Half(rr, axis)) d = 0;   // a point past the far face is not inside
        }

        /// <summary>
        /// A contact: the incident box's corners into the ground or into the reference box's face along n (pushing the incident
        /// box out). Each corner's push is found from the same state and the pushes are applied together, averaged (Jacobi): no
        /// corner goes first, so a box at rest does not creep, and a tilted face is pushed level. Then friction the same way: each
        /// corner's sideways slip over the substep (its velocity times h) taken back, by at most μ times its push.
        /// </summary>
        private static void Manifold(BoxRec[] recs, Span<BatchState> s, int inc, int refB, int axis, float flip, int axis2, float flip2, float nx, float ny, float nz, float tol, float h, bool odd, float cap)
        {
            var ri = recs[inc];
            var rr = refB >= 0 ? recs[refB] : default;
            var a0 = s[inc];
            var b0 = refB >= 0 ? s[refB] : default;
            float mu = refB >= 0 ? 0.5f * (a0.Mu + b0.Mu) : a0.Mu;
            int count = 0;
            float sx = 0, sy = 0, sz = 0, tax = 0, tay = 0, taz = 0, tbx = 0, tby = 0, tbz = 0, mx0 = 0, my0 = 0, mz0 = 0;
            for (int c = 0; c < 32; c++)
            {
                Probe(a0, ri, b0, rr, refB, axis, flip, axis2, flip2, tol, c, out float px, out float py, out float pz, out float d);
                if (d <= 0) continue;
                float rax = px - a0.Px, ray = py - a0.Py, raz = pz - a0.Pz, rbx = px - b0.Px, rby = py - b0.Py, rbz = pz - b0.Pz;
                float w = Weight(ri, a0, rax, ray, raz, nx, ny, nz) + (refB >= 0 ? Weight(rr, b0, rbx, rby, rbz, nx, ny, nz) : 0);
                if (w <= 0) continue;
                count++;
                mx0 += px;
                my0 += py;
                mz0 += pz;
                float dl = MathF.Min(d, cap) / w;
                sx += nx * dl;
                sy += ny * dl;
                sz += nz * dl;
                Torque(ri, a0, rax, ray, raz, nx * dl, ny * dl, nz * dl, out float ox, out float oy, out float oz);
                tax += ox;
                tay += oy;
                taz += oz;
                if (refB >= 0)
                {
                    Torque(rr, b0, rbx, rby, rbz, nx * dl, ny * dl, nz * dl, out ox, out oy, out oz);
                    tbx += ox;
                    tby += oy;
                    tbz += oz;
                }
            }

            if (count == 0) return;
            float k = 1f / count;
            Apply(ref s[inc], ri, sx, sy, sz, tax, tay, taz, k, h);
            if (refB >= 0) Apply(ref s[refB], rr, -sx, -sy, -sz, -tbx, -tby, -tbz, k, h);

            // friction the same way, from the velocities the push left: each point's slip over the substep (its velocity times h)
            // taken back, by at most μ times its push, all from one state and averaged
            var a1 = s[inc];
            var b1 = refB >= 0 ? s[refB] : default;
            sx = sy = sz = tax = tay = taz = tbx = tby = tbz = 0;
            for (int c = 0; c < 32; c++)
            {
                Probe(a0, ri, b0, rr, refB, axis, flip, axis2, flip2, tol, c, out float px, out float py, out float pz, out float d);
                if (d <= 0) continue;
                float w = Weight(ri, a0, px - a0.Px, py - a0.Py, pz - a0.Pz, nx, ny, nz) + (refB >= 0 ? Weight(rr, b0, px - b0.Px, py - b0.Py, pz - b0.Pz, nx, ny, nz) : 0);
                if (w <= 0) continue;
                float dl = MathF.Min(d, cap) / w;
                float rax = px - a1.Px, ray = py - a1.Py, raz = pz - a1.Pz, rbx = px - b1.Px, rby = py - b1.Py, rbz = pz - b1.Pz;
                float mx = a1.Vx + (a1.Wy * raz - a1.Wz * ray), my = a1.Vy + (a1.Wz * rax - a1.Wx * raz), mz = a1.Vz + (a1.Wx * ray - a1.Wy * rax);
                if (refB >= 0)
                {
                    mx -= b1.Vx + (b1.Wy * rbz - b1.Wz * rby);
                    my -= b1.Vy + (b1.Wz * rbx - b1.Wx * rbz);
                    mz -= b1.Vz + (b1.Wx * rby - b1.Wy * rbx);
                }

                float along = mx * nx + my * ny + mz * nz;
                float tx = (mx - along * nx) * h, ty = (my - along * ny) * h, tz = (mz - along * nz) * h;
                float len = MathF.Sqrt(tx * tx + ty * ty + tz * tz);
                if (len <= 1e-12f) continue;
                tx /= len;
                ty /= len;
                tz /= len;
                float wt = Weight(ri, a1, rax, ray, raz, tx, ty, tz) + (refB >= 0 ? Weight(rr, b1, rbx, rby, rbz, tx, ty, tz) : 0);
                if (wt <= 0) continue;
                float f = MathF.Min(len / wt, mu * dl);
                sx -= tx * f;
                sy -= ty * f;
                sz -= tz * f;
                Torque(ri, a1, rax, ray, raz, -tx * f, -ty * f, -tz * f, out float ox, out float oy, out float oz);
                tax += ox;
                tay += oy;
                taz += oz;
                if (refB >= 0)
                {
                    Torque(rr, b1, rbx, rby, rbz, -tx * f, -ty * f, -tz * f, out ox, out oy, out oz);
                    tbx += ox;
                    tby += oy;
                    tbz += oz;
                }
            }

            Apply(ref s[inc], ri, sx, sy, sz, tax, tay, taz, k, h);
            if (refB >= 0) Apply(ref s[refB], rr, -sx, -sy, -sz, -tbx, -tby, -tbz, k, h);

            // the contact's velocity step: the push moved the boxes apart at its depth over the substep, which is a velocity no
            // collision gave them. At the patch's middle the two are left not separating along n (an inelastic contact): a
            // deep overlap is undone in position without flinging the boxes.
            float qx = mx0 * k, qy = my0 * k, qz = mz0 * k;
            ref var A = ref s[inc];
            float rax2 = qx - A.Px, ray2 = qy - A.Py, raz2 = qz - A.Pz;
            float vn = (A.Vx + (A.Wy * raz2 - A.Wz * ray2)) * nx + (A.Vy + (A.Wz * rax2 - A.Wx * raz2)) * ny + (A.Vz + (A.Wx * ray2 - A.Wy * rax2)) * nz;
            float rbx2 = 0, rby2 = 0, rbz2 = 0;
            if (refB >= 0)
            {
                ref var B = ref s[refB];
                rbx2 = qx - B.Px;
                rby2 = qy - B.Py;
                rbz2 = qz - B.Pz;
                vn -= (B.Vx + (B.Wy * rbz2 - B.Wz * rby2)) * nx + (B.Vy + (B.Wz * rbx2 - B.Wx * rbz2)) * ny + (B.Vz + (B.Wx * rby2 - B.Wy * rbx2)) * nz;
            }

            if (vn > 0)
            {
                float wn = Weight(ri, s[inc], rax2, ray2, raz2, nx, ny, nz) + (refB >= 0 ? Weight(rr, s[refB], rbx2, rby2, rbz2, nx, ny, nz) : 0);
                if (wn > 0)
                {
                    float j = -vn / wn;
                    Kick(ref s[inc], ri, nx * j, ny * j, nz * j, rax2, ray2, raz2);
                    if (refB >= 0) Kick(ref s[refB], rr, -nx * j, -ny * j, -nz * j, rbx2, rby2, rbz2);
                }
            }
        }

        /// <summary>An impulse J at offset r on a box's velocities only: v += J/m, ω += I⁻¹(r × J).</summary>
        private static void Kick(ref BatchState s, in BoxRec b, float jx, float jy, float jz, float rx, float ry, float rz)
        {
            if (b.InvMass == 0) return;
            Torque(b, s, rx, ry, rz, jx, jy, jz, out float ax, out float ay, out float az);
            s.Vx += jx * b.InvMass;
            s.Vy += jy * b.InvMass;
            s.Vz += jz * b.InvMass;
            s.Wx += ax;
            s.Wy += ay;
            s.Wz += az;
        }

        private static void Substep(BoxRec[] recs, Span<BatchState> s, float h, float g, int iterations, bool odd, float cap)
        {
            int nb = recs.Length;
            for (int i = 0; i < nb; i++)
            {
                if (recs[i].InvMass == 0) continue;
                ref var b = ref s[i];
                b.Vz -= g * h;
                b.Px += b.Vx * h;
                b.Py += b.Vy * h;
                b.Pz += b.Vz * h;
                Spin(ref b, b.Wx * h, b.Wy * h, b.Wz * h);
            }

            for (int it = 0; it < iterations; it++)
            {
                // the ground: every corner below z = 0
                for (int i = 0; i < nb; i++)
                    if (recs[i].InvMass != 0) Manifold(recs, s, i, -1, 2, 1, -1, 0, 0, 0, 1, 0, h, odd, cap);

                // box against box: by the face axis they overlap least on (SAT over the six face axes)
                for (int i = 0; i < nb; i++)
                for (int j = i + 1; j < nb; j++)
                    if (!(recs[i].InvMass == 0 && recs[j].InvMass == 0)) Pair(recs, s, i, j, h, odd, cap);
            }
        }

        private static float Half(in BoxRec b, int k) => k == 0 ? b.Hx : k == 1 ? b.Hy : b.Hz;

        private static void Axis(in BatchState s, int k, out float x, out float y, out float z) =>
            Rot(s.Qw, s.Qx, s.Qy, s.Qz, k == 0 ? 1 : 0, k == 1 ? 1 : 0, k == 2 ? 1 : 0, out x, out y, out z);

        /// <summary>A box's half extent along a world direction: Σ hₖ·|a·eₖ|.</summary>
        private static float Reach(in BoxRec b, in BatchState s, float ax, float ay, float az)
        {
            float r = 0;
            for (int k = 0; k < 3; k++)
            {
                Axis(s, k, out float ex, out float ey, out float ez);
                r += Half(b, k) * MathF.Abs(ax * ex + ay * ey + az * ez);
            }

            return r;
        }

        /// <summary>
        /// Two boxes: the face axis (of either) they overlap least along gives the contact's face and the incident box (the
        /// other); its corners pushed into that face, within its sides (a thousandth of its size to spare), are the contact.
        /// Two edges crossing are not found.
        /// </summary>
        private static void Pair(BoxRec[] recs, Span<BatchState> s, int i, int j, float h, bool odd, float cap)
        {
            float dx = s[i].Px - s[j].Px, dy = s[i].Py - s[j].Py, dz = s[i].Pz - s[j].Pz;
            float best = float.MaxValue;
            int owner = -1, axis = 0;
            float sign = 1;
            for (int o = 0; o < 2; o++)
            for (int k = 0; k < 3; k++)
            {
                int on = o == 0 ? j : i;
                Axis(s[on], k, out float ax, out float ay, out float az);
                float along = dx * ax + dy * ay + dz * az;
                float overlap = Reach(recs[i], s[i], ax, ay, az) + Reach(recs[j], s[j], ax, ay, az) - MathF.Abs(along);
                // a near tie keeps the first: the reference face must not swap from substep to substep
                if (overlap < best - 1e-3f * MathF.Min(recs[i].Hz, recs[j].Hz) * (owner < 0 ? 0 : 1))
                {
                    best = overlap;
                    owner = on;
                    axis = k;
                    sign = along >= 0 ? 1 : -1;   // from j towards i
                }
            }

            if (best <= 0) return;
            int refB = owner, inc = owner == j ? i : j;
            float flip = owner == j ? sign : -sign;
            var rr = recs[refB];
            Axis(s[refB], axis, out float nx, out float ny, out float nz);
            float tol = 1e-3f * MathF.Max(rr.Hx, MathF.Max(rr.Hy, rr.Hz));
            nx *= flip;
            ny *= flip;
            nz *= flip;
            // the incident box's face most square to n; when it is parallel to the reference face, its own corners count too
            int axis2 = -1;
            float flip2 = 1, square = 0;
            for (int k = 0; k < 3; k++)
            {
                Axis(s[inc], k, out float ex, out float ey, out float ez);
                float dot = ex * nx + ey * ny + ez * nz;
                if (MathF.Abs(dot) > square)
                {
                    square = MathF.Abs(dot);
                    axis2 = k;
                    flip2 = dot >= 0 ? 1 : -1;
                }
            }

            if (square < 0.98f) axis2 = -1;
            Manifold(recs, s, inc, refB, axis, flip, axis2, flip2, nx, ny, nz, tol, h, odd, cap);
        }

        // ---------------------------------------------------------------- the GPU ----------------------------------------------

        private static readonly object Gate = new object();

        public BatchResult RunGpu(IGpuDevice device, BatchState[] start, int runs, int steps, CancellationToken cancel = default)
        {
            var recs = Records();
            int nb = recs.Length;
            var watch = Stopwatch.StartNew();
            IGpuKernel kernel;
            lock (Gate) kernel = device.CreateKernel(Source, "Batch");
            using (kernel)
            using (var boxBuf = device.CreateBuffer(nb, Marshal.SizeOf<BoxRec>()))
            using (var stateBuf = device.CreateBuffer(runs * nb, Marshal.SizeOf<BatchState>()))
            {
                device.Upload<BoxRec>(boxBuf, recs);
                device.Upload<BatchState>(stateBuf, start);
                // a dispatch stays well under the display driver's two-second watchdog: as many steps as about 2·10⁸ body-substeps
                long perStep = (long)runs * nb * nb * Substeps * Iterations;
                int chunk = (int)Math.Max(1, Math.Min(steps, 200_000_000L / Math.Max(1, perStep)));
                var constants = new byte[32];
                for (int done = 0; done < steps; done += chunk)
                {
                    cancel.ThrowIfCancellationRequested();
                    int n = Math.Min(chunk, steps - done);
                    var c = MemoryMarshal.Cast<byte, int>(constants.AsSpan());
                    c[0] = runs;
                    c[1] = nb;
                    c[2] = n;
                    c[3] = Substeps;
                    var f = MemoryMarshal.Cast<byte, float>(constants.AsSpan());
                    f[4] = (float)(Step / Substeps);
                    f[5] = (float)Gravity;
                    c[6] = Iterations;
                    f[7] = (float)(MaxSeparation * Step / Substeps);
                    device.Dispatch(kernel, (runs + 63) / 64, 1, 1, constants, boxBuf, stateBuf);
                }

                var final = new BatchState[runs * nb];
                device.Download<BatchState>(stateBuf, final);
                return new BatchResult { Final = final, Runs = runs, Bodies = nb, Steps = steps, Device = "gpu: " + device.Name, Seconds = watch.Elapsed.TotalSeconds };
            }
        }

        /// <summary>
        /// The kernel: one thread a run, the substep exactly as <see cref="Substep"/> (the same order and operations, single
        /// precision, square roots written out). FXC notes (per-gpu.md): no local arrays (state lives in the buffers), no return
        /// inside a loop.
        /// </summary>
        public const string Source = @"
struct Box { float Hx; float Hy; float Hz; float InvMass; float Ix; float Iy; float Iz; float Pad; };
struct State { float Px; float Py; float Pz; float Qw; float Qx; float Qy; float Qz; float Vx; float Vy; float Vz; float Wx; float Wy; float Wz; float Mu; float Pad0; float Pad1; };

cbuffer Constants : register(b0) { int Runs; int Bodies; int Steps; int Substeps; float H; float G; int Iterations; float Cap; };

RWStructuredBuffer<Box> Boxes : register(u0);
RWStructuredBuffer<State> S : register(u1);

float3 Rot(float4 q, float3 v)
{
    float3 c = float3(q.z * v.z - q.w * v.y + q.x * v.x, q.w * v.x - q.y * v.z + q.x * v.y, q.y * v.y - q.z * v.x + q.x * v.z);
    return float3(v.x + 2 * (q.z * c.z - q.w * c.y), v.y + 2 * (q.w * c.x - q.y * c.z), v.z + 2 * (q.y * c.y - q.z * c.x));
}

float4 QOf(State s) { return float4(s.Qw, s.Qx, s.Qy, s.Qz); }
float4 Conj(float4 q) { return float4(q.x, -q.y, -q.z, -q.w); }

float3 InvInertia(Box b, State s, float3 v)
{
    float3 l = Rot(Conj(QOf(s)), v);
    return Rot(QOf(s), float3(l.x * b.Ix, l.y * b.Iy, l.z * b.Iz));
}

State Spin(State s, float3 a)
{
    float qw = s.Qw - 0.5f * (a.x * s.Qx + a.y * s.Qy + a.z * s.Qz);
    float qx = s.Qx + 0.5f * (a.x * s.Qw + a.y * s.Qz - a.z * s.Qy);
    float qy = s.Qy + 0.5f * (a.y * s.Qw + a.z * s.Qx - a.x * s.Qz);
    float qz = s.Qz + 0.5f * (a.z * s.Qw + a.x * s.Qy - a.y * s.Qx);
    float n = sqrt(qw * qw + qx * qx + qy * qy + qz * qz);
    s.Qw = qw / n; s.Qx = qx / n; s.Qy = qy / n; s.Qz = qz / n;
    return s;
}

float Weight(Box b, State s, float3 r, float3 n)
{
    float w = 0;
    if (b.InvMass != 0)
    {
        float3 c = float3(r.y * n.z - r.z * n.y, r.z * n.x - r.x * n.z, r.x * n.y - r.y * n.x);
        float3 i = InvInertia(b, s, c);
        w = b.InvMass + (c.x * i.x + c.y * i.y + c.z * i.z);
    }
    return w;
}

State Apply(State s, Box b, float3 p, float3 t, float k)
{
    if (b.InvMass != 0)
    {
        float3 d = float3(p.x * b.InvMass * k, p.y * b.InvMass * k, p.z * b.InvMass * k);
        float3 a = float3(t.x * k, t.y * k, t.z * k);
        s.Px += d.x; s.Py += d.y; s.Pz += d.z;
        s.Vx += d.x / H; s.Vy += d.y / H; s.Vz += d.z / H;
        s.Wx += a.x / H; s.Wy += a.y / H; s.Wz += a.z / H;
        s = Spin(s, a);
    }
    return s;
}

float3 Torque(Box b, State s, float3 r, float3 p)
{
    float3 o = float3(0, 0, 0);
    if (b.InvMass != 0) o = InvInertia(b, s, float3(r.y * p.z - r.z * p.y, r.z * p.x - r.x * p.z, r.x * p.y - r.y * p.x));
    return o;
}

State Kick(State s, Box b, float3 j, float3 r)
{
    if (b.InvMass != 0)
    {
        float3 a = Torque(b, s, r, j);
        s.Vx += j.x * b.InvMass; s.Vy += j.y * b.InvMass; s.Vz += j.z * b.InvMass;
        s.Wx += a.x; s.Wy += a.y; s.Wz += a.z;
    }
    return s;
}

float Half(Box b, int k) { return k == 0 ? b.Hx : (k == 1 ? b.Hy : b.Hz); }

float3 Axis(State s, int k) { return Rot(QOf(s), float3(k == 0 ? 1 : 0, k == 1 ? 1 : 0, k == 2 ? 1 : 0)); }

float Reach(Box b, State s, float3 a)
{
    float r = 0;
    [loop] for (int k = 0; k < 3; k++)
    {
        float3 e = Axis(s, k);
        r += Half(b, k) * abs(a.x * e.x + a.y * e.y + a.z * e.z);
    }
    return r;
}

// point idx of a box's face (axis k, side), its edges in four steps from each corner, in the box's frame
float3 FacePoint(Box b, int k, float side, int idx)
{
    int e = idx >> 2;
    float t = (idx & 3) * 0.25f;
    float u0 = (e == 0 || e == 3) ? -1 : 1;
    float v0 = e < 2 ? -1 : 1;
    float u1 = (e == 0 || e == 1) ? 1 : -1;
    float v1 = e == 0 ? -1 : 1;
    if (e == 3) { u1 = -1; v1 = -1; }
    float u = u0 + (u1 - u0) * t;
    float v = v0 + (v1 - v0) * t;
    int ka = k == 0 ? 1 : 0;
    int kb = k == 2 ? 1 : 2;
    float3 l = float3(0, 0, 0);
    float hk = side * Half(b, k);
    float ha = u * Half(b, ka);
    float hb = v * Half(b, kb);
    if (k == 0) l = float3(hk, ha, hb);
    else if (k == 1) l = float3(ha, hk, hb);
    else l = float3(ha, hb, hk);
    return l;
}

// a contact's point and its depth (w); not touching when w <= 0
float4 Probe(State a, Box ri, State b, Box rr, int refB, int axis, float flip, int axis2, float flip2, float tol, int c)
{
    float3 p = float3(0, 0, 0);
    float d = 0;
    bool faces = refB >= 0 && axis2 >= 0;
    if (faces && c >= 16)
    {
        float3 f = Rot(QOf(b), FacePoint(rr, axis, flip, c - 16));
        p = float3(b.Px + f.x, b.Py + f.y, b.Pz + f.z);
        float3 v = Rot(Conj(QOf(a)), float3(p.x - a.Px, p.y - a.Py, p.z - a.Pz));
        float vk = axis2 == 0 ? v.x : (axis2 == 1 ? v.y : v.z);
        float tola = 1e-3f * max(ri.Hx, max(ri.Hy, ri.Hz));
        d = Half(ri, axis2) + flip2 * vk;
        bool inside = (axis2 == 0 || abs(v.x) <= ri.Hx + tola) && (axis2 == 1 || abs(v.y) <= ri.Hy + tola) && (axis2 == 2 || abs(v.z) <= ri.Hz + tola);
        if (!inside || d > 2 * Half(ri, axis2)) d = 0;
    }
    else if (faces || c < 8)
    {
        float3 l = faces ? FacePoint(ri, axis2, -flip2, c) : float3((c & 1) != 0 ? ri.Hx : -ri.Hx, (c & 2) != 0 ? ri.Hy : -ri.Hy, (c & 4) != 0 ? ri.Hz : -ri.Hz);
        float3 w = Rot(QOf(a), l);
        p = float3(a.Px + w.x, a.Py + w.y, a.Pz + w.z);
        d = -p.z;
        if (refB >= 0)
        {
            float3 u = Rot(Conj(QOf(b)), float3(p.x - b.Px, p.y - b.Py, p.z - b.Pz));
            float uk = axis == 0 ? u.x : (axis == 1 ? u.y : u.z);
            d = Half(rr, axis) - flip * uk;
            bool within = (axis == 0 || abs(u.x) <= rr.Hx + tol) && (axis == 1 || abs(u.y) <= rr.Hy + tol) && (axis == 2 || abs(u.z) <= rr.Hz + tol);
            if (!within || d > 2 * Half(rr, axis)) d = 0;
        }
    }
    return float4(p, d);
}

void Manifold(int bs, int inc, int refB, int axis, float flip, int axis2, float flip2, float3 n, float tol)
{
    int rb = max(refB, 0);
    Box ri = Boxes[inc];
    Box rr = Boxes[rb];
    State a0 = S[bs + inc];
    State b0 = S[bs + rb];
    float mu = refB >= 0 ? 0.5f * (a0.Mu + b0.Mu) : a0.Mu;
    int count = 0;
    float3 mid = float3(0, 0, 0);
    float3 sp = float3(0, 0, 0);
    float3 ta = float3(0, 0, 0);
    float3 tb = float3(0, 0, 0);
    [loop] for (int c = 0; c < 32; c++)
    {
        float4 pd = Probe(a0, ri, b0, rr, refB, axis, flip, axis2, flip2, tol, c);
        if (pd.w > 0)
        {
            float3 ra = float3(pd.x - a0.Px, pd.y - a0.Py, pd.z - a0.Pz);
            float3 rbv = float3(pd.x - b0.Px, pd.y - b0.Py, pd.z - b0.Pz);
            float w = Weight(ri, a0, ra, n);
            if (refB >= 0) w += Weight(rr, b0, rbv, n);
            if (w > 0)
            {
                count++;
                mid += pd.xyz;
                float dl = min(pd.w, Cap) / w;
                float3 p = float3(n.x * dl, n.y * dl, n.z * dl);
                sp += p;
                ta += Torque(ri, a0, ra, p);
                if (refB >= 0) tb += Torque(rr, b0, rbv, p);
            }
        }
    }
    if (count > 0)
    {
        float k = 1.0f / count;
        S[bs + inc] = Apply(S[bs + inc], ri, sp, ta, k);
        if (refB >= 0) S[bs + rb] = Apply(S[bs + rb], rr, -sp, -tb, k);
        State a1 = S[bs + inc];
        State b1 = S[bs + rb];
        sp = float3(0, 0, 0);
        ta = float3(0, 0, 0);
        tb = float3(0, 0, 0);
        [loop] for (int c2 = 0; c2 < 32; c2++)
        {
            float4 pd = Probe(a0, ri, b0, rr, refB, axis, flip, axis2, flip2, tol, c2);
            if (pd.w > 0)
            {
                float w = Weight(ri, a0, float3(pd.x - a0.Px, pd.y - a0.Py, pd.z - a0.Pz), n);
                if (refB >= 0) w += Weight(rr, b0, float3(pd.x - b0.Px, pd.y - b0.Py, pd.z - b0.Pz), n);
                if (w > 0)
                {
                    float dl = min(pd.w, Cap) / w;
                    float3 ra = float3(pd.x - a1.Px, pd.y - a1.Py, pd.z - a1.Pz);
                    float3 rbv = float3(pd.x - b1.Px, pd.y - b1.Py, pd.z - b1.Pz);
                    float3 m = float3(a1.Vx + (a1.Wy * ra.z - a1.Wz * ra.y), a1.Vy + (a1.Wz * ra.x - a1.Wx * ra.z), a1.Vz + (a1.Wx * ra.y - a1.Wy * ra.x));
                    if (refB >= 0) m -= float3(b1.Vx + (b1.Wy * rbv.z - b1.Wz * rbv.y), b1.Vy + (b1.Wz * rbv.x - b1.Wx * rbv.z), b1.Vz + (b1.Wx * rbv.y - b1.Wy * rbv.x));
                    float along = m.x * n.x + m.y * n.y + m.z * n.z;
                    float3 t = float3((m.x - along * n.x) * H, (m.y - along * n.y) * H, (m.z - along * n.z) * H);
                    float len = sqrt(t.x * t.x + t.y * t.y + t.z * t.z);
                    if (len > 1e-12f)
                    {
                        t = float3(t.x / len, t.y / len, t.z / len);
                        float wt = Weight(ri, a1, ra, t);
                        if (refB >= 0) wt += Weight(rr, b1, rbv, t);
                        if (wt > 0)
                        {
                            float f = min(len / wt, mu * dl);
                            float3 p = float3(-t.x * f, -t.y * f, -t.z * f);
                            sp += p;
                            ta += Torque(ri, a1, ra, p);
                            if (refB >= 0) tb += Torque(rr, b1, rbv, p);
                        }
                    }
                }
            }
        }
        S[bs + inc] = Apply(S[bs + inc], ri, sp, ta, k);
        if (refB >= 0) S[bs + rb] = Apply(S[bs + rb], rr, -sp, -tb, k);

        // the contact's velocity step: not separating along n at the patch's middle
        float3 q = float3(mid.x * k, mid.y * k, mid.z * k);
        State A = S[bs + inc];
        State B = S[bs + rb];
        float3 ra2 = float3(q.x - A.Px, q.y - A.Py, q.z - A.Pz);
        float3 rb2 = float3(q.x - B.Px, q.y - B.Py, q.z - B.Pz);
        float vn = (A.Vx + (A.Wy * ra2.z - A.Wz * ra2.y)) * n.x + (A.Vy + (A.Wz * ra2.x - A.Wx * ra2.z)) * n.y + (A.Vz + (A.Wx * ra2.y - A.Wy * ra2.x)) * n.z;
        if (refB >= 0) vn -= (B.Vx + (B.Wy * rb2.z - B.Wz * rb2.y)) * n.x + (B.Vy + (B.Wz * rb2.x - B.Wx * rb2.z)) * n.y + (B.Vz + (B.Wx * rb2.y - B.Wy * rb2.x)) * n.z;
        if (vn > 0)
        {
            float wn = Weight(ri, A, ra2, n);
            if (refB >= 0) wn += Weight(rr, B, rb2, n);
            if (wn > 0)
            {
                float jn = -vn / wn;
                S[bs + inc] = Kick(A, ri, n * jn, ra2);
                if (refB >= 0) S[bs + rb] = Kick(B, rr, -n * jn, rb2);
            }
        }
    }
}

void Pair(int bs, int i, int j)
{
    State si = S[bs + i];
    State sj = S[bs + j];
    Box bi = Boxes[i];
    Box bj = Boxes[j];
    float dx = si.Px - sj.Px;
    float dy = si.Py - sj.Py;
    float dz = si.Pz - sj.Pz;
    float best = 3.0e38f;
    int owner = -1;
    int axis = 0;
    float sgn = 1;
    [loop] for (int o = 0; o < 2; o++)
    [loop] for (int k = 0; k < 3; k++)
    {
        int on = o == 0 ? j : i;
        float3 a = o == 0 ? Axis(sj, k) : Axis(si, k);
        float along = dx * a.x + dy * a.y + dz * a.z;
        float overlap = Reach(bi, si, a) + Reach(bj, sj, a) - abs(along);
        if (overlap < best - 1e-3f * min(bi.Hz, bj.Hz) * (owner < 0 ? 0 : 1))
        {
            best = overlap;
            owner = on;
            axis = k;
            sgn = along >= 0 ? 1 : -1;
        }
    }
    if (best > 0)
    {
        int refB = owner;
        int inc = owner == j ? i : j;
        float flip = owner == j ? sgn : -sgn;
        Box rr = Boxes[refB];
        float3 n = Axis(S[bs + refB], axis);
        float tol = 1e-3f * max(rr.Hx, max(rr.Hy, rr.Hz));
        n = float3(n.x * flip, n.y * flip, n.z * flip);
        int axis2 = -1;
        float flip2 = 1;
        float square = 0;
        State si2 = S[bs + inc];
        [loop] for (int k2 = 0; k2 < 3; k2++)
        {
            float3 e = Axis(si2, k2);
            float dt = e.x * n.x + e.y * n.y + e.z * n.z;
            if (abs(dt) > square)
            {
                square = abs(dt);
                axis2 = k2;
                flip2 = dt >= 0 ? 1 : -1;
            }
        }
        if (square < 0.98f) axis2 = -1;
        Manifold(bs, inc, refB, axis, flip, axis2, flip2, n, tol);
    }
}

[numthreads(64, 1, 1)]
void Batch(uint3 id : SV_DispatchThreadID)
{
    int r = (int)id.x;
    if (r < Runs)
    {
        int bs = r * Bodies;
        [loop] for (int step = 0; step < Steps; step++)
        [loop] for (int sub = 0; sub < Substeps; sub++)
        {
            [loop] for (int i = 0; i < Bodies; i++)
            {
                if (Boxes[i].InvMass != 0)
                {
                    State b = S[bs + i];
                    b.Vz -= G * H;
                    b.Px += b.Vx * H; b.Py += b.Vy * H; b.Pz += b.Vz * H;
                    S[bs + i] = Spin(b, float3(b.Wx * H, b.Wy * H, b.Wz * H));
                }
            }
            [loop] for (int it = 0; it < Iterations; it++)
            {
            [loop] for (int g = 0; g < Bodies; g++)
            {
                if (Boxes[g].InvMass != 0) Manifold(bs, g, -1, 2, 1, -1, 1, float3(0, 0, 1), 0);
            }
            [loop] for (int i2 = 0; i2 < Bodies; i2++)
            [loop] for (int j = i2 + 1; j < Bodies; j++)
            {
                if (!(Boxes[i2].InvMass == 0 && Boxes[j].InvMass == 0)) Pair(bs, i2, j);
            }
            }
        }
    }
}
";
    }
}
