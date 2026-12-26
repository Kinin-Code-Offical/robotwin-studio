using System;
using System.Runtime.CompilerServices;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [analiz-katmanlari-kalan] A solved part's strain and principal stresses at its nodes, from its displacement field: each
    /// tetrahedron's strain from its corners (linear shape functions), averaged at the nodes by volume; the stress from it
    /// by Hooke's law with the part's E and ν (elastic: a yielded part's plastic strain is not in it). Beams have none.
    /// </summary>
    public sealed class NodalFields
    {
        private static readonly ConditionalWeakTable<StressFrame, NodalFields> Cache = new ConditionalWeakTable<StressFrame, NodalFields>();

        /// <summary>Equivalent (von Mises) strain at each node (m/m).</summary>
        public double[] EquivalentStrain { get; private set; } = Array.Empty<double>();

        /// <summary>The largest principal stress at each node (Pa, tension positive).</summary>
        public double[] Principal1 { get; private set; } = Array.Empty<double>();

        /// <summary>The smallest principal stress at each node (Pa, compression negative).</summary>
        public double[] Principal3 { get; private set; } = Array.Empty<double>();

        public static NodalFields Of(StressResult s, StressFrame f) => Cache.GetValue(f, _ => Compute(s, f));

        private static NodalFields Compute(StressResult s, StressFrame f)
        {
            int n = s.NodeCount;
            var result = new NodalFields { EquivalentStrain = Fill(n), Principal1 = Fill(n), Principal3 = Fill(n) };
            var m = s.Stuff;
            if (s.Method == "beam")
            {
                // a beam's stress is along it: its strain is that stress over the modulus (no tetrahedra to differentiate)
                if (n > 1 && s.Grain.LengthSquared > 0) m = m.Lengthwise(s.Grain.Dot((s.Node(n - 1) - s.Node(0)).Normalized()));
                for (int i = 0; i < n && i < f.VonMises.Length; i++) result.EquivalentStrain[i] = f.VonMises[i] / m.E;
                return result;
            }

            if (f.Displacement.Length < 3 * n || s.Elements.Length == 0) return result;
            double E = m.E, nu = Math.Max(0, Math.Min(0.49, m.Nu));
            double lambda = E * nu / ((1 + nu) * (1 - 2 * nu)), mu = E / (2 * (1 + nu));
            var fibres = s.Fibres;
            var six = new double[6];
            if (fibres != null) (lambda, mu) = (fibres.Lame, fibres.Shear);
            int per = s.NodesPerElement;
            var sum = new double[n, 6];
            var weight = new double[n];
            for (int e = 0; e + per <= s.Elements.Length; e += per)
            {
                int a = s.Elements[e], b = s.Elements[e + 1], c = s.Elements[e + 2], d = s.Elements[e + 3];
                var x0 = s.Node(a);
                var J = new double[3, 3];
                var X = new[] { s.Node(b) - x0, s.Node(c) - x0, s.Node(d) - x0 };
                for (int i = 0; i < 3; i++)
                {
                    J[i, 0] = X[i].X;
                    J[i, 1] = X[i].Y;
                    J[i, 2] = X[i].Z;
                }

                double det = J[0, 0] * (J[1, 1] * J[2, 2] - J[1, 2] * J[2, 1]) - J[0, 1] * (J[1, 0] * J[2, 2] - J[1, 2] * J[2, 0]) + J[0, 2] * (J[1, 0] * J[2, 1] - J[1, 1] * J[2, 0]);
                if (Math.Abs(det) < 1e-30) continue;
                var inv = Inverse(J, det);
                // the gradients of the corners' shape functions: N1..N3 from the inverse's columns, N0 = −(their sum)
                var g = new Vec3[4];
                for (int k = 0; k < 3; k++) g[k + 1] = new Vec3(inv[0, k], inv[1, k], inv[2, k]);
                g[0] = -(g[1] + g[2] + g[3]);
                var corners = new[] { a, b, c, d };
                var du = new double[3, 3];
                for (int k = 0; k < 4; k++)
                {
                    int node = corners[k];
                    double ux = f.Displacement[3 * node], uy = f.Displacement[3 * node + 1], uz = f.Displacement[3 * node + 2];
                    du[0, 0] += ux * g[k].X; du[0, 1] += ux * g[k].Y; du[0, 2] += ux * g[k].Z;
                    du[1, 0] += uy * g[k].X; du[1, 1] += uy * g[k].Y; du[1, 2] += uy * g[k].Z;
                    du[2, 0] += uz * g[k].X; du[2, 1] += uz * g[k].Y; du[2, 2] += uz * g[k].Z;
                }

                double exx = du[0, 0], eyy = du[1, 1], ezz = du[2, 2];
                double exy = 0.5 * (du[0, 1] + du[1, 0]), eyz = 0.5 * (du[1, 2] + du[2, 1]), exz = 0.5 * (du[0, 2] + du[2, 0]);
                double vol = Math.Abs(det) / 6;
                for (int k = 0; k < per; k++)
                {
                    int node = s.Elements[e + k];
                    sum[node, 0] += exx * vol;
                    sum[node, 1] += eyy * vol;
                    sum[node, 2] += ezz * vol;
                    sum[node, 3] += exy * vol;
                    sum[node, 4] += eyz * vol;
                    sum[node, 5] += exz * vol;
                    weight[node] += vol;
                }
            }

            for (int i = 0; i < n; i++)
            {
                if (weight[i] <= 0) continue;
                double exx = sum[i, 0] / weight[i], eyy = sum[i, 1] / weight[i], ezz = sum[i, 2] / weight[i];
                double exy = sum[i, 3] / weight[i], eyz = sum[i, 4] / weight[i], exz = sum[i, 5] / weight[i];
                double mean = (exx + eyy + ezz) / 3;
                double dxx = exx - mean, dyy = eyy - mean, dzz = ezz - mean;
                result.EquivalentStrain[i] = Math.Sqrt(2.0 / 3.0 * (dxx * dxx + dyy * dyy + dzz * dzz + 2 * (exy * exy + eyz * eyz + exz * exz)));
                double tr = exx + eyy + ezz;
                double sxx = lambda * tr + 2 * mu * exx, syy = lambda * tr + 2 * mu * eyy, szz = lambda * tr + 2 * mu * ezz;
                double sxy = 2 * mu * exy, syz = 2 * mu * eyz, sxz = 2 * mu * exz;
                if (fibres != null)
                {
                    (six[0], six[1], six[2], six[3], six[4], six[5]) = (sxx, syy, szz, sxy, syz, sxz);
                    fibres.AddStress(exx, eyy, ezz, 2 * exy, 2 * eyz, 2 * exz, six, 0);
                    (sxx, syy, szz, sxy, syz, sxz) = (six[0], six[1], six[2], six[3], six[4], six[5]);
                }

                var (p1, _, p3) = Principal(sxx, syy, szz, sxy, syz, sxz);
                result.Principal1[i] = p1;
                result.Principal3[i] = p3;
            }

            return result;
        }

        /// <summary>The eigenvalues of a symmetric 3 × 3 tensor, largest first (the trigonometric solution of its cubic).</summary>
        public static (double S1, double S2, double S3) Principal(double xx, double yy, double zz, double xy, double yz, double xz)
        {
            double p1 = xy * xy + yz * yz + xz * xz;
            double q = (xx + yy + zz) / 3;
            if (p1 < 1e-30 * (1 + q * q))
            {
                var d = new[] { xx, yy, zz };
                Array.Sort(d);
                return (d[2], d[1], d[0]);
            }

            double p2 = (xx - q) * (xx - q) + (yy - q) * (yy - q) + (zz - q) * (zz - q) + 2 * p1;
            double p = Math.Sqrt(p2 / 6);
            double bxx = (xx - q) / p, byy = (yy - q) / p, bzz = (zz - q) / p, bxy = xy / p, byz = yz / p, bxz = xz / p;
            double detB = bxx * (byy * bzz - byz * byz) - bxy * (bxy * bzz - byz * bxz) + bxz * (bxy * byz - byy * bxz);
            double r = Math.Max(-1, Math.Min(1, detB / 2));
            double phi = Math.Acos(r) / 3;
            double e1 = q + 2 * p * Math.Cos(phi);
            double e3 = q + 2 * p * Math.Cos(phi + 2 * Math.PI / 3);
            double e2 = 3 * q - e1 - e3;
            return (e1, e2, e3);
        }

        private static double[,] Inverse(double[,] m, double det)
        {
            var r = new double[3, 3];
            r[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) / det;
            r[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) / det;
            r[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) / det;
            r[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) / det;
            r[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) / det;
            r[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) / det;
            r[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) / det;
            r[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) / det;
            r[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) / det;
            return r;
        }

        private static double[] Fill(int n)
        {
            var a = new double[n];
            for (int i = 0; i < n; i++) a[i] = double.NaN;
            return a;
        }
    }
}
