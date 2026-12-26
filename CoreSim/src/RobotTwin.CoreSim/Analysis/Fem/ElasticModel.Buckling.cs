using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[fem-burkulma] A part's linear buckling: the load factors it buckles at (lowest first) and their shapes.</summary>
    public sealed class BucklingResult
    {
        /// <summary>The factors λ the loads are multiplied by for the part to buckle (λ &lt; 1: it buckles under the loads as they are).</summary>
        public List<double> Factors { get; } = new List<double>();

        /// <summary>Each factor's buckling shape: 3 displacement components a node, the largest node's length 1.</summary>
        public List<float[]> Shapes { get; } = new List<float[]>();

        /// <summary>The loads' own solution (the stress the geometric stiffness is built from).</summary>
        public FemSolution? Reference { get; set; }

        public int Iterations { get; set; }

        public bool Converged { get; set; }
    }

    /// <summary>
    /// [fem-burkulma] Linear (eigenvalue) buckling: the loads' stress σ₀ softens the part by its geometric stiffness
    /// Kσ = ∫ Gᵀ σ₀ G dV (G the shape functions' gradients, each displacement component alike), and the part buckles where
    /// (K + λ Kσ) φ = 0. Solved as −Kσ φ = μ K φ, λ = 1/μ, for the largest μ by subspace iteration on K⁻¹(−Kσ) (K factored
    /// once, by the conjugate-gradient solver when its profile is too wide) with Rayleigh–Ritz on the subspace (K positive
    /// definite where the part is held). Compression gives μ &gt; 0; a part only pulled has none and does not buckle.
    /// The stress is the elastic one, mechanical and thermal; a bolt's preload is left out.
    /// </summary>
    public sealed partial class ElasticModel
    {
        /// <summary>
        /// [fem-burkulma] The geometric stiffness of the stress the displacement <paramref name="u"/> gives, on the stiffness
        /// matrix's pattern: Kσ_ai,bi = ∫ ∇Na·σ·∇Nb dV (a degree-5 rule, exact for the T10 element's linear stress).
        /// </summary>
        public SparseMatrix GeometricStiffness(double[] u, CancellationToken cancel = default)
        {
            var kg = Pattern();
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var ke = new double[_npe * _npe];
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                if ((e & 1023) == 0) cancel.ThrowIfCancellationRequested();
                var el = Mesh.Elements[e];
                var way = Elastic(e, out _, out double lam, out double mu);
                var six = way != null ? new double[6] : null;
                Array.Clear(ke, 0, ke.Length);
                foreach (var (l, wq) in Degree5)
                {
                    double det = Gradients(el, l, n, dn, g);
                    double w = wq * Math.Abs(det);
                    double exx = 0, eyy = 0, ezz = 0, gxy = 0, gyz = 0, gzx = 0, free = ThermalStrain;
                    for (int b = 0; b < _npe; b++)
                    {
                        int nb = el[b];
                        double ux = u[3 * nb], uy = u[3 * nb + 1], uz = u[3 * nb + 2];
                        double gx = g[3 * b], gy = g[3 * b + 1], gz = g[3 * b + 2];
                        exx += ux * gx;
                        eyy += uy * gy;
                        ezz += uz * gz;
                        gxy += ux * gy + uy * gx;
                        gyz += uy * gz + uz * gy;
                        gzx += uz * gx + ux * gz;
                        if (_nodeTemperature != null) free += n[b] * FreeStrainAt(e, nb);
                    }

                    double tr = lam * (exx + eyy + ezz) - (3 * lam + 2 * mu) * free;
                    double sxx = tr + 2 * mu * exx, syy = tr + 2 * mu * eyy, szz = tr + 2 * mu * ezz, sxy = mu * gxy, syz = mu * gyz, szx = mu * gzx;
                    if (way != null)
                    {
                        (six![0], six[1], six[2], six[3], six[4], six[5]) = (sxx, syy, szz, sxy, syz, szx);
                        way.AddStress(exx - free, eyy - free, ezz - free, gxy, gyz, gzx, six, 0);
                        (sxx, syy, szz, sxy, syz, szx) = (six[0], six[1], six[2], six[3], six[4], six[5]);
                    }

                    for (int a = 0; a < _npe; a++)
                    {
                        // σ·∇Na
                        double ax = g[3 * a], ay = g[3 * a + 1], az = g[3 * a + 2];
                        double sx = sxx * ax + sxy * ay + szx * az, sy = sxy * ax + syy * ay + syz * az, sz = szx * ax + syz * ay + szz * az;
                        for (int b = 0; b < _npe; b++)
                            ke[a * _npe + b] += w * (sx * g[3 * b] + sy * g[3 * b + 1] + sz * g[3 * b + 2]);
                    }
                }

                for (int a = 0; a < _npe; a++)
                for (int b = 0; b < _npe; b++)
                {
                    double v = ke[a * _npe + b];
                    for (int i = 0; i < 3; i++) kg.Add(3 * el[a] + i, 3 * el[b] + i, v);
                }
            }

            return kg;
        }

        /// <summary>[fem-burkulma] The <paramref name="count"/> lowest buckling factors of the loads <paramref name="f"/> on the part held at <paramref name="fixedDof"/>.</summary>
        public BucklingResult Buckling(double[] f, bool[] fixedDof, int count = 4, CancellationToken cancel = default, Action<double>? progress = null)
        {
            if (Stiffness == null) Assemble(cancel);
            var k = Stiffness!;
            int n = DofCount;
            var result = new BucklingResult();
            var reference = Solve(f, fixedDof, cancel);
            result.Reference = reference;
            var kg = GeometricStiffness(reference.Displacement, cancel);
            int freeDof = fixedDof.Count(x => !x);
            int q = Math.Min(freeDof, Math.Max(2 * count, count + 8));
            if (q < 1) return result;

            var rng = new Random(11);
            var x = new double[q][];
            var z = new double[q][];
            for (int j = 0; j < q; j++)
            {
                x[j] = new double[n];
                z[j] = new double[n];
                for (int node = 0; node < Mesh.Nodes.Count; node++)
                {
                    var p = Mesh.Nodes[node];
                    for (int c = 0; c < 3; c++)
                    {
                        int dof = 3 * node + c;
                        if (fixedDof[dof]) continue;
                        x[j][dof] = j < 3 ? (c == j ? 1 : 0) : rng.NextDouble() - 0.5;
                    }
                }
            }

            var factor = FactorOf(k, fixedDof, cancel);
            var y = new double[n];
            var last = new double[q];
            var mu = new double[q];
            var phi = new double[q, q];
            var kz = new double[q][];
            var gz = new double[q][];
            for (int j = 0; j < q; j++)
            {
                kz[j] = new double[n];
                gz[j] = new double[n];
            }

            int wanted = 0;
            for (int it = 1; it <= 300; it++)
            {
                cancel.ThrowIfCancellationRequested();
                for (int j = 0; j < q; j++)
                {
                    kg.Multiply(x[j], y);
                    for (int i = 0; i < n; i++) y[i] = fixedDof[i] ? 0 : -y[i];
                    if (factor != null) factor.Solve(y, z[j]);
                    else ConjugateGradient.Solve(k, y, z[j], fixedDof, Math.Min(Tolerance, 1e-10), 0, cancel);
                }

                // Rayleigh–Ritz: Ar = Zᵀ(−Kσ)Z, Br = Zᵀ K Z
                var ar = new double[q * q];
                var br = new double[q * q];
                for (int j = 0; j < q; j++)
                {
                    k.Multiply(z[j], kz[j]);
                    kg.Multiply(z[j], gz[j]);
                }

                for (int r = 0; r < q; r++)
                for (int c = r; c < q; c++)
                {
                    double sk = 0, sg = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (fixedDof[i]) continue;
                        sk += z[r][i] * kz[c][i];
                        sg -= z[r][i] * gz[c][i];
                    }

                    br[r * q + c] = br[c * q + r] = sk;
                    ar[r * q + c] = ar[c * q + r] = sg;
                }

                if (!GeneralisedEigen(ar, br, q, mu, phi)) break;
                // largest μ first (the lowest buckling factors); the Ritz vectors are the next round's start
                for (int jj = 0; jj < q; jj++)
                {
                    int j = q - 1 - jj;
                    var v = x[jj];
                    Array.Clear(v, 0, n);
                    for (int c = 0; c < q; c++)
                    {
                        double fc = phi[c, j];
                        if (fc == 0) continue;
                        var zc = z[c];
                        for (int i = 0; i < n; i++) v[i] += fc * zc[i];
                    }
                }

                Array.Reverse(mu);
                result.Iterations = it;
                wanted = 0;
                double size = Math.Max(Math.Abs(mu[0]), Math.Abs(mu[q - 1]));
                while (wanted < Math.Min(count, q) && mu[wanted] > 1e-9 * size) wanted++;   // round-off's μ about zero is no buckling
                bool settled = it > 2;
                for (int j = 0; j < wanted; j++)
                    if (Math.Abs(mu[j] - last[j]) > 1e-9 * Math.Abs(mu[j])) settled = false;
                Array.Copy(mu, last, q);
                progress?.Invoke(Math.Min(1, it / 30.0));
                if (settled)
                {
                    result.Converged = true;
                    break;
                }
            }

            for (int j = 0; j < wanted; j++)
            {
                double top = 0;
                for (int node = 0; node < Mesh.Nodes.Count; node++)
                {
                    double a = x[j][3 * node], b = x[j][3 * node + 1], c = x[j][3 * node + 2];
                    top = Math.Max(top, a * a + b * b + c * c);
                }

                double s = top > 0 ? 1 / Math.Sqrt(top) : 0;
                result.Factors.Add(1 / mu[j]);
                result.Shapes.Add(x[j].Select(v => (float)(v * s)).ToArray());
            }

            return result;
        }
    }
}
