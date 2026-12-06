using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [fem-plastik] A flexible beam's sections yield fibre by fibre, by the same law as the FEM's plasticity: each section a
    /// grid of fibres (a rectangle 16 × 16, a rod's annulus 8 rings × 32 sectors) strained by its curvatures, ε = κa·z + κb·y
    /// (κ = the joint's bend over the piece), each fibre J2 in one dimension with the material's mixed hardening (its
    /// isotropic share grows the yield, its kinematic share moves it: a bend reversed yields 2σy back from the stress it
    /// reached), the section's moments the fibres' stresses summed. The section yields from its first yield My on, its moment
    /// rising towards the plastic moment (1.5·My for a rectangle) as the yield spreads in from the outer fibres, keeping its
    /// fibres' plastic strains and so its set and residual stress when the load goes. The joint's spring carries the
    /// moment by its rest angle moving (bend − M/k), as the plastic hinge's did; a section that never reached its first yield
    /// costs nothing. Thin-walled tubes keep their plastic hinge (their wall buckles or the section collapses before it
    /// yields through), and so do bimetals (two materials).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private sealed class FlexFibres
        {
            public double[] Y = Array.Empty<double>(), Z = Array.Empty<double>(), A = Array.Empty<double>();

            /// <summary>The grid's own Σz²A, Σy²A, and the section's exact second moments.</summary>
            public double IaGrid, IbGrid, Ia, Ib;

            /// <summary>Each joint's fibres' plastic strain, back stress and equivalent plastic strain; null until it first yields.</summary>
            public double[]?[] Ep = Array.Empty<double[]?>(), Back = Array.Empty<double[]?>(), Alpha = Array.Empty<double[]?>();
        }

        /// <summary>[fem-plastik] Whether this beam's sections yield by fibres (else by the plastic hinge).</summary>
        private static bool YieldsByFibres(FlexInfo f) => f.Material != null && f.Layer == null && f.Plate == null && (!f.Rod || ThinTube(f) == null);

        private static FlexFibres FibreGrid(FlexInfo f)
        {
            var fb = new FlexFibres();
            if (f.Rod)
            {
                const int rings = 8, sectors = 32;
                double ro = f.RodOuter, ri = Math.Max(0, f.RodInner);
                fb.Y = new double[rings * sectors];
                fb.Z = new double[rings * sectors];
                fb.A = new double[rings * sectors];
                for (int r = 0; r < rings; r++)
                {
                    double r1 = ri + (ro - ri) * r / rings, r2 = ri + (ro - ri) * (r + 1) / rings;
                    double area = Math.PI * (r2 * r2 - r1 * r1) / sectors, re = Math.Sqrt((r1 * r1 + r2 * r2) / 2);   // the ring's second moment kept
                    for (int s = 0; s < sectors; s++)
                    {
                        double phi = 2 * Math.PI * (s + 0.5) / sectors;
                        int k = r * sectors + s;
                        fb.Y[k] = re * Math.Cos(phi);
                        fb.Z[k] = re * Math.Sin(phi);
                        fb.A[k] = area;
                    }
                }

                fb.Ia = fb.Ib = Math.PI * (Math.Pow(ro, 4) - Math.Pow(ri, 4)) / 4;
            }
            else
            {
                const int n = 16;
                fb.Y = new double[n * n];
                fb.Z = new double[n * n];
                fb.A = new double[n * n];
                double area = f.SideA * f.SideB / (n * n);
                for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                {
                    int k = a * n + b;
                    fb.Y[k] = -f.SideA / 2 + (a + 0.5) * f.SideA / n;   // along A: the lever of bending about B
                    fb.Z[k] = -f.SideB / 2 + (b + 0.5) * f.SideB / n;   // along B: the lever of bending about A
                    fb.A[k] = area;
                }

                fb.Ia = f.SideA * Math.Pow(f.SideB, 3) / 12;
                fb.Ib = f.SideB * Math.Pow(f.SideA, 3) / 12;
            }

            for (int k = 0; k < fb.A.Length; k++)
            {
                fb.IaGrid += fb.Z[k] * fb.Z[k] * fb.A[k];
                fb.IbGrid += fb.Y[k] * fb.Y[k] * fb.A[k];
            }

            fb.Ep = new double[]?[f.Joints.Count];
            fb.Back = new double[]?[f.Joints.Count];
            fb.Alpha = new double[]?[f.Joints.Count];
            return fb;
        }

        /// <summary>
        /// [fem-plastik] Joint <paramref name="i"/>'s bending by its section's fibres: its moments from its bends now
        /// (<paramref name="b1"/> about A, <paramref name="b2"/> about B, rad) and its springs (<paramref name="K"/>), its
        /// elastic turns <paramref name="e1"/>, <paramref name="e2"/> the moments over the springs, its rest angles the rest.
        /// </summary>
        private static void BendFibres(FlexInfo f, int i, Vec3 K, double b1, double b2, ref double e1, ref double e2, ref double ry, ref double rz, ref double gy, ref double gz, ref bool moved)
        {
            var fb = f.Fibres ??= FibreGrid(f);
            if (f.LockA) b1 = 0;
            if (f.LockB) b2 = 0;
            var ep = fb.Ep[i];
            if (ep == null)
            {
                // never yielded: elastic while its worst fibre stays under the yield
                double ma = K.Y * b1, mb = K.Z * b2;
                double sigma = f.Rod ? Math.Sqrt(ma * ma + mb * mb) * f.RodOuter / fb.Ia : Math.Abs(ma) * f.SideB / 2 / fb.Ia + Math.Abs(mb) * f.SideA / 2 / fb.Ib;
                if (!(sigma > f.Yield)) return;
                ep = fb.Ep[i] = new double[fb.A.Length];
                fb.Back[i] = new double[fb.A.Length];
                fb.Alpha[i] = new double[fb.A.Length];
            }

            var back = fb.Back[i]!;
            var alpha = fb.Alpha[i]!;
            var m = f.Material!;
            double e = m.E * f.Softening, h = m.Hardening * f.Softening, kin = Math.Max(0, Math.Min(1, m.KinematicShare));
            double hi = (1 - kin) * h, hk = kin * h, yield = f.Yield;
            double k1 = b1 / f.Piece, k2 = b2 / f.Piece, mA = 0, mB = 0, work = 0;
            for (int k = 0; k < fb.A.Length; k++)
            {
                double eps = k1 * fb.Z[k] + k2 * fb.Y[k];
                double s = e * (eps - ep[k]), xi = s - back[k], fy = yield + hi * alpha[k];
                if (Math.Abs(xi) > fy)
                {
                    double dg = (Math.Abs(xi) - fy) / (e + hi + hk), sg = Math.Sign(xi);
                    ep[k] += sg * dg;
                    back[k] += sg * hk * dg;
                    alpha[k] += dg;
                    s -= sg * e * dg;
                    work += Math.Abs(s) * dg * fb.A[k] * f.Piece;
                }

                mA += s * fb.Z[k] * fb.A[k];
                mB += s * fb.Y[k] * fb.A[k];
            }

            // the grid's second moments to the section's (its elastic moment exactly the spring's)
            mA *= fb.Ia / fb.IaGrid;
            mB *= fb.Ib / fb.IbGrid;
            f.PlasticWork += work;
            if (!f.LockA && K.Y > 0)
            {
                double eNew = mA / K.Y * (K.Y * f.Piece / (e * fb.Ia));   // its elastic turn: M·ℓ/(E·I), the spring's own E·I/ℓ
                double rNew = b1 - eNew;
                if (Math.Abs(rNew - ry) > 1e-15)
                {
                    gy += Math.Abs(rNew - ry);
                    ry = rNew;
                    moved = true;
                }

                e1 = eNew;
            }

            if (!f.LockB && K.Z > 0)
            {
                double eNew = mB / K.Z * (K.Z * f.Piece / (e * fb.Ib));
                double rNew = b2 - eNew;
                if (Math.Abs(rNew - rz) > 1e-15)
                {
                    gz += Math.Abs(rNew - rz);
                    rz = rNew;
                    moved = true;
                }

                e2 = eNew;
            }
        }
    }
}
