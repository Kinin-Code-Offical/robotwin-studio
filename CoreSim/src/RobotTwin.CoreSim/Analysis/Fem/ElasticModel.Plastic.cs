using System;
using System.Collections.Generic;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[kalici-sekil-olcum] A part loaded past its yield and let go.</summary>
    public sealed class PlasticSolution
    {
        /// <summary>Displacement (m, 3 a node) under the full load, and what is left once the load is gone (its permanent set).</summary>
        public double[] Loaded { get; set; } = Array.Empty<double>();

        public double[] Permanent { get; set; } = Array.Empty<double>();

        /// <summary>The equivalent plastic strain at each node (its elements' Gauss points averaged) and the largest anywhere.</summary>
        public double[] PlasticStrain { get; set; } = Array.Empty<double>();

        public double MaxPlasticStrain { get; set; }

        /// <summary>The work that went into plastic flow (J): the part's heat.</summary>
        public double PlasticWork { get; set; }

        /// <summary>Iterations over all its increments, and whether every increment converged.</summary>
        public int Iterations { get; set; }

        public bool Converged { get; set; }
    }

    public sealed partial class ElasticModel
    {
        /// <summary>
        /// [kalici-sekil-olcum] Loads the part with <paramref name="f"/> in <paramref name="steps"/> increments and lets it go
        /// in as many: J2 (von Mises) plasticity with linear isotropic hardening (the material's yield, tensile strength and
        /// elongation: <see cref="StructuralMaterial.Hardening"/>), the stress at each Gauss point by radial return, the
        /// increments' equilibrium found by Newton's method (below).
        /// Small strains; the material unloads elastically. Each increment's equilibrium by Newton's method on the radial
        /// return's consistent tangent (Simo and Taylor 1985), the tangent factored each iteration.
        /// </summary>
        public PlasticSolution SolvePlastic(double[] f, bool[] fixedDof, int steps = 10, CancellationToken cancel = default)
        {
            if (Stiffness == null) Assemble(cancel);
            var k = Stiffness!;
            var factor = SkylineCholesky.TryFactor(k, fixedDof, cancel);
            int dofs = DofCount, ne = Mesh.Elements.Count;
            var rules = Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
            var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            int gp = rules.Length;
            // each Gauss point's committed state: plastic strain (xx, yy, zz, xy, yz, zx, tensor shears) and its equivalent
            var ep = new double[ne * gp * 6];
            var alpha = new double[ne * gp];
            var epTrial = new double[ep.Length];
            var alphaTrial = new double[alpha.Length];
            // each Gauss point's tangent this iteration: β (the deviator's scale) and γ̄ along its flow direction n
            var beta = new double[alpha.Length];
            var gbar = new double[alpha.Length];
            var dir = new double[alpha.Length * 6];
            double lam = Material.Lame, mu = Material.ShearModulus, yield = Material.Yield, h = Material.Hardening;
            // [malzeme-editor] a measured curve's hardening (plastic strain against true stress) where the material has one
            var hard = HardeningTable(Material);
            double SigmaY(double a)
            {
                if (hard == null) return yield + h * a;
                var (ps, ss) = hard.Value;
                if (a <= ps[0]) return ss[0];
                int i = 1;
                while (i < ps.Length && ps[i] < a) i++;
                if (i >= ps.Length) return ss[ss.Length - 1];   // past its necking: flat
                return ss[i - 1] + (ss[i] - ss[i - 1]) * (a - ps[i - 1]) / (ps[i] - ps[i - 1]);
            }

            double Slope(double a)
            {
                if (hard == null) return h;
                var (ps, ss) = hard.Value;
                int i = 1;
                while (i < ps.Length && ps[i] < a) i++;
                return i >= ps.Length ? 0 : Math.Max(0, (ss[i] - ss[i - 1]) / (ps[i] - ps[i - 1]));
            }

            var u = new double[dofs];
            var fint = new double[dofs];
            var r = new double[dofs];
            var du = new double[dofs];
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            double fnorm = 0;
            for (int i = 0; i < dofs; i++)
                if (!fixedDof[i]) fnorm += f[i] * f[i];
            fnorm = Math.Sqrt(fnorm);
            var result = new PlasticSolution { Converged = true };
            double work = 0;

            // the internal force of u from the committed state, the trial state left in epTrial/alphaTrial
            void Internal(double[] uu)
            {
                Array.Clear(fint, 0, dofs);
                for (int e = 0; e < ne; e++)
                {
                    var el = Mesh.Elements[e];
                    for (int q = 0; q < gp; q++)
                    {
                        double det = Gradients(el, rules[q], n, dn, g);
                        double w = weights[q] * Math.Abs(det);
                        double exx = 0, eyy = 0, ezz = 0, exy = 0, eyz = 0, ezx = 0;
                        for (int b = 0; b < _npe; b++)
                        {
                            int nb = el[b];
                            double ux = uu[3 * nb], uy = uu[3 * nb + 1], uz = uu[3 * nb + 2];
                            double gx = g[3 * b], gy = g[3 * b + 1], gz = g[3 * b + 2];
                            exx += ux * gx;
                            eyy += uy * gy;
                            ezz += uz * gz;
                            exy += 0.5 * (ux * gy + uy * gx);
                            eyz += 0.5 * (uy * gz + uz * gy);
                            ezx += 0.5 * (uz * gx + ux * gz);
                        }

                        int s = (e * gp + q) * 6;
                        // trial stress from the elastic strain
                        double xx = exx - ep[s], yy = eyy - ep[s + 1], zz = ezz - ep[s + 2], xy = exy - ep[s + 3], yz = eyz - ep[s + 4], zx = ezx - ep[s + 5];
                        double tr = lam * (xx + yy + zz);
                        double sxx = tr + 2 * mu * xx, syy = tr + 2 * mu * yy, szz = tr + 2 * mu * zz, sxy = 2 * mu * xy, syz = 2 * mu * yz, szx = 2 * mu * zx;
                        double mean = (sxx + syy + szz) / 3;
                        double dxx = sxx - mean, dyy = syy - mean, dzz = szz - mean;
                        double norm = Math.Sqrt(dxx * dxx + dyy * dyy + dzz * dzz + 2 * (sxy * sxy + syz * syz + szx * szx));
                        double q2 = Math.Sqrt(1.5) * norm;   // von Mises
                        int a = e * gp + q;
                        double yieldNow = SigmaY(alpha[a]);
                        for (int c = 0; c < 6; c++) epTrial[s + c] = ep[s + c];
                        alphaTrial[a] = alpha[a];
                        beta[a] = 1;
                        gbar[a] = 0;
                        if (q2 > yieldNow * (1 + 1e-9) && norm > 0)   // past its surface by more than rounding: on it, it unloads elastically
                        {
                            // radial return: Δγ = (q − σy(α))/(3μ + H), the deviator scaled back to the yield surface
                            double dg = (q2 - yieldNow) / (3 * mu + Slope(alpha[a]));
                            // [malzeme-editor] on a measured curve: Newton on q − 3μ·Δγ − σy(α + Δγ) = 0
                            if (hard != null)
                                for (int it = 0; it < 30; it++)
                                {
                                    double res = q2 - 3 * mu * dg - SigmaY(alpha[a] + dg);
                                    if (Math.Abs(res) <= 1e-12 * q2) break;
                                    dg = Math.Max(0, dg + res / (3 * mu + Slope(alpha[a] + dg)));
                                }

                            double hNow = Slope(alpha[a] + dg);
                            double scale = 1 - 3 * mu * dg / q2;
                            double nx = dxx / norm, ny = dyy / norm, nz = dzz / norm, nxy = sxy / norm, nyz = syz / norm, nzx = szx / norm;
                            double flow = Math.Sqrt(1.5) * dg;   // Δεp = √(3/2)·Δγ·n
                            epTrial[s] += flow * nx;
                            epTrial[s + 1] += flow * ny;
                            epTrial[s + 2] += flow * nz;
                            epTrial[s + 3] += flow * nxy;
                            epTrial[s + 4] += flow * nyz;
                            epTrial[s + 5] += flow * nzx;
                            alphaTrial[a] = alpha[a] + dg;
                            beta[a] = scale;
                            gbar[a] = 3 * mu / (3 * mu + hNow) - (1 - scale);
                            dir[6 * a] = nx;
                            dir[6 * a + 1] = ny;
                            dir[6 * a + 2] = nz;
                            dir[6 * a + 3] = nxy;
                            dir[6 * a + 4] = nyz;
                            dir[6 * a + 5] = nzx;
                            sxx = mean + dxx * scale;
                            syy = mean + dyy * scale;
                            szz = mean + dzz * scale;
                            sxy *= scale;
                            syz *= scale;
                            szx *= scale;
                        }

                        for (int b = 0; b < _npe; b++)
                        {
                            int nb = el[b];
                            double gx = g[3 * b], gy = g[3 * b + 1], gz = g[3 * b + 2];
                            fint[3 * nb] += w * (sxx * gx + sxy * gy + szx * gz);
                            fint[3 * nb + 1] += w * (sxy * gx + syy * gy + syz * gz);
                            fint[3 * nb + 2] += w * (szx * gx + syz * gy + szz * gz);
                        }
                    }
                }
            }

            // the consistent tangent: C = κ·I⊗I + 2μβ·(Isym − I⊗I/3) − 2μγ̄·n⊗n, K_ab,ij = Σ g_a,k·C_ikjl·g_b,l
            double kappa = lam + 2 * mu / 3;
            var ke = new double[_npe * 3 * _npe * 3];
            int m3 = _npe * 3;
            SparseMatrix Tangent()
            {
                var kt = SparseMatrix.FromNodeGraph(Mesh.Nodes.Count, Mesh.Elements, 3);
                var ng = new double[30];
                for (int e = 0; e < ne; e++)
                {
                    var el = Mesh.Elements[e];
                    Array.Clear(ke, 0, ke.Length);
                    for (int q = 0; q < gp; q++)
                    {
                        double det = Gradients(el, rules[q], n, dn, g);
                        double w = weights[q] * Math.Abs(det);
                        int a = e * gp + q;
                        double bm = 2 * mu * beta[a], gm = 2 * mu * gbar[a];
                        if (gm != 0)
                            for (int c = 0; c < _npe; c++)
                            {
                                double gx = g[3 * c], gy = g[3 * c + 1], gz = g[3 * c + 2];
                                ng[3 * c] = dir[6 * a] * gx + dir[6 * a + 3] * gy + dir[6 * a + 5] * gz;
                                ng[3 * c + 1] = dir[6 * a + 3] * gx + dir[6 * a + 1] * gy + dir[6 * a + 4] * gz;
                                ng[3 * c + 2] = dir[6 * a + 5] * gx + dir[6 * a + 4] * gy + dir[6 * a + 2] * gz;
                            }

                        for (int pa = 0; pa < _npe; pa++)
                            for (int pb = 0; pb < _npe; pb++)
                            {
                                double dot = g[3 * pa] * g[3 * pb] + g[3 * pa + 1] * g[3 * pb + 1] + g[3 * pa + 2] * g[3 * pb + 2];
                                for (int i = 0; i < 3; i++)
                                    for (int j = 0; j < 3; j++)
                                    {
                                        double gai = g[3 * pa + i], gbj = g[3 * pb + j];
                                        double v = kappa * gai * gbj + bm * (0.5 * (i == j ? dot : 0) + 0.5 * g[3 * pa + j] * g[3 * pb + i] - gai * gbj / 3);
                                        if (gm != 0) v -= gm * ng[3 * pa + i] * ng[3 * pb + j];
                                        ke[(3 * pa + i) * m3 + 3 * pb + j] += w * v;
                                    }
                            }
                    }

                    for (int pa = 0; pa < _npe; pa++)
                        for (int i = 0; i < 3; i++)
                        {
                            int row = 3 * el[pa] + i;
                            for (int pb = 0; pb < _npe; pb++)
                            {
                                int pos = kt.Find(row, 3 * el[pb]);
                                int src = (3 * pa + i) * m3 + 3 * pb;
                                kt.Values[pos] += ke[src];
                                kt.Values[pos + 1] += ke[src + 1];
                                kt.Values[pos + 2] += ke[src + 2];
                            }
                        }
                }

                return kt;
            }

            // the plastic work of an increment: σ̄ (the yield stress over it) times its plastic strain, by volume
            double IncrementWork()
            {
                double sum = 0;
                for (int e = 0; e < ne; e++)
                {
                    var el = Mesh.Elements[e];
                    for (int q = 0; q < gp; q++)
                    {
                        int a = e * gp + q;
                        double d = alphaTrial[a] - alpha[a];
                        if (d <= 0) continue;
                        double det = Gradients(el, rules[q], n, dn, g);
                        sum += weights[q] * Math.Abs(det) * (yield + h * (alpha[a] + d / 2)) * d;
                    }
                }

                return sum;
            }

            double[] loaded = Array.Empty<double>();
            for (int step = 1; step <= 2 * steps; step++)
            {
                double lambda = step <= steps ? (double)step / steps : (double)(2 * steps - step) / steps;
                bool done = false;
                for (int it = 0; it < 60 && !done; it++)
                {
                    if ((it & 15) == 0) cancel.ThrowIfCancellationRequested();
                    Internal(u);
                    double rn = 0;
                    for (int i = 0; i < dofs; i++)
                    {
                        r[i] = fixedDof[i] ? 0 : lambda * f[i] - fint[i];
                        rn += r[i] * r[i];
                    }

                    result.Iterations++;
                    if (Math.Sqrt(rn) <= 1e-8 * Math.Max(fnorm, 1e-12))
                    {
                        done = true;
                        break;
                    }

                    // Newton on the consistent tangent while any point flows; the elastic factor where none does
                    bool flowing = false;
                    for (int a = 0; a < alpha.Length && !flowing; a++) flowing = gbar[a] != 0 || beta[a] != 1;
                    var stepFactor = flowing ? SkylineCholesky.TryFactor(Tangent(), fixedDof, cancel) : factor;
                    if (stepFactor != null) stepFactor.Solve(r, du);
                    else
                    {
                        Array.Clear(du, 0, dofs);
                        ConjugateGradient.Solve(flowing ? Tangent() : k, r, du, fixedDof, Tolerance, 0, cancel);
                    }

                    for (int i = 0; i < dofs; i++)
                        if (!fixedDof[i]) u[i] += du[i];
                }

                if (!done) result.Converged = false;
                work += IncrementWork();
                Array.Copy(epTrial, ep, ep.Length);
                Array.Copy(alphaTrial, alpha, alpha.Length);
                if (step == steps) loaded = (double[])u.Clone();
            }

            // each node's equivalent plastic strain: its elements' Gauss points averaged
            int nn = Mesh.Nodes.Count;
            var nodal = new double[nn];
            var count = new int[nn];
            double most = 0;
            for (int e = 0; e < ne; e++)
            {
                double mean = 0;
                for (int q = 0; q < gp; q++) mean += alpha[e * gp + q];
                mean /= gp;
                for (int q = 0; q < gp; q++) most = Math.Max(most, alpha[e * gp + q]);
                foreach (int node in Mesh.Elements[e])
                {
                    nodal[node] += mean;
                    count[node]++;
                }
            }

            for (int i = 0; i < nn; i++)
                if (count[i] > 0) nodal[i] /= count[i];
            result.Loaded = loaded;
            result.Permanent = u;
            result.PlasticStrain = nodal;
            result.MaxPlasticStrain = most;
            result.PlasticWork = work;
            return result;
        }

        /// <summary>
        /// [malzeme-editor] A measured curve as hardening: its true points past the yield, plastic strain εp = εt − σt/E against
        /// σt, from (0, σy); null when the material has none (the linear model).
        /// </summary>
        private static (double[] Plastic, double[] Stress)? HardeningTable(StructuralMaterial m)
        {
            if (m.TrueStressStrain() is not { Count: > 1 } curve) return null;
            var ps = new List<double> { 0 };
            var ss = new List<double> { m.Yield };
            foreach (var (strain, stress) in curve)
            {
                if (stress <= m.Yield) continue;
                double p = strain - stress / m.E;
                if (p <= ps[ps.Count - 1] + 1e-12) continue;
                ps.Add(p);
                ss.Add(Math.Max(stress, ss[ss.Count - 1]));
            }

            return ps.Count < 2 ? null : (ps.ToArray(), ss.ToArray());
        }
    }
}
