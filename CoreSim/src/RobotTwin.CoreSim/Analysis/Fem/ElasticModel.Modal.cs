using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[modal] A part's natural frequencies (Hz, lowest first) and their mode shapes (3 displacement components a node, M-normalised).</summary>
    public sealed class ModalResult
    {
        public List<double> Frequencies { get; } = new List<double>();

        public List<float[]> Shapes { get; } = new List<float[]>();

        /// <summary>Rigid-body modes found (a free part has six) and left out of the frequencies.</summary>
        public int RigidModes { get; set; }

        public int Iterations { get; set; }

        public bool Converged { get; set; }
    }

    /// <summary>
    /// [modal] Free vibration of the part: K φ = ω² M φ with the consistent mass matrix (∫ρ NᵀN dV, a degree-5 rule exact for
    /// the T10 element's products), solved for the lowest modes by shift-invert subspace iteration: each round M X, then
    /// (K + αM) Z = M X (by its Cholesky factor, made once; by the conjugate-gradient solver, warm-started from the last
    /// round, when its profile is too wide to factor), then Rayleigh–Ritz on the
    /// subspace (the small generalised problem by Cholesky and Jacobi rotations). Held nodes stay fixed; a free part's six
    /// rigid-body modes come out at zero and are left out.
    /// </summary>
    public sealed partial class ElasticModel
    {
        // Walkington's 14-point rule on the unit tetrahedron (degree 5): barycentric points and weights (summing to 1/6).
        private static readonly (double[] L, double W)[] Degree5 = BuildDegree5();

        private static (double[] L, double W)[] BuildDegree5()
        {
            var r = new List<(double[], double)>();
            void Corner(double a, double w)
            {
                double b = 1 - 3 * a;
                r.Add((new[] { b, a, a, a }, w));
                r.Add((new[] { a, b, a, a }, w));
                r.Add((new[] { a, a, b, a }, w));
                r.Add((new[] { a, a, a, b }, w));
            }

            Corner(0.0927352503108912264, 0.0122488405193936582);
            Corner(0.310885919263300610, 0.0187813209530026417);
            double c = 0.454496295874350351, d = 0.0455037041256496494, w6 = 0.00709100346284691107;
            int[][] pairs = { new[] { 0, 1 }, new[] { 0, 2 }, new[] { 0, 3 }, new[] { 1, 2 }, new[] { 1, 3 }, new[] { 2, 3 } };
            foreach (var p in pairs)
            {
                var l = new[] { d, d, d, d };
                l[p[0]] = c;
                l[p[1]] = c;
                r.Add((l, w6));
            }

            return r.ToArray();
        }

        /// <summary>[modal] The rule's points and weights, for tests (barycentric coordinates; weights sum to 1/6).</summary>
        internal static IReadOnlyList<(double[] L, double W)> MassRule => Degree5;

        /// <summary>[modal] The consistent mass matrix, on the stiffness matrix's own pattern (so the two add value by value).</summary>
        public SparseMatrix AssembleMass(CancellationToken cancel = default)
        {
            var m = SparseMatrix.FromNodeGraph(Mesh.Nodes.Count, Mesh.Elements, 3);
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var me = new double[_npe * _npe];
            double rho = Material.Density;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                if ((e & 1023) == 0) cancel.ThrowIfCancellationRequested();
                var el = Mesh.Elements[e];
                Array.Clear(me, 0, me.Length);
                foreach (var (l, wq) in Degree5)
                {
                    double det = Gradients(el, l, n, dn, g);
                    double w = wq * Math.Abs(det) * rho;
                    for (int a = 0; a < _npe; a++)
                    for (int b = 0; b < _npe; b++)
                        me[a * _npe + b] += w * n[a] * n[b];
                }

                for (int a = 0; a < _npe; a++)
                for (int b = 0; b < _npe; b++)
                {
                    double v = me[a * _npe + b];
                    for (int i = 0; i < 3; i++) m.Add(3 * el[a] + i, 3 * el[b] + i, v);
                }
            }

            return m;
        }

        /// <summary>
        /// [modal] The <paramref name="count"/> lowest natural frequencies with the nodes in <paramref name="fixedDof"/> held
        /// (none held, or <paramref name="free"/>: the part flies free and its rigid-body modes are left out).
        /// </summary>
        public ModalResult NaturalFrequencies(int count, bool[]? fixedDof = null, bool free = false, CancellationToken cancel = default, Action<double>? progress = null)
        {
            if (Stiffness == null) Assemble(cancel);
            var k = Stiffness!;
            var mass = AssembleMass(cancel);
            int n = DofCount;
            fixedDof ??= new bool[n];
            free = free || !fixedDof.Any(f => f);
            int rigid = free ? 6 : 0;
            int q = Math.Min(n - fixedDof.Count(f => f), count + rigid + Math.Max(4, count));
            var result = new ModalResult();
            if (q <= rigid) return result;

            // The shift keeps K + αM positive definite for a free part (and well conditioned for a barely held one): about
            // (2π·10 Hz)², far under any stiff part's first mode, so it costs nothing in accuracy (Rayleigh–Ritz uses K and M).
            double kd = 0, md = 0;
            for (int i = 0; i < n; i++)
            {
                if (fixedDof[i]) continue;
                kd += k.Diagonal(i);
                md += mass.Diagonal(i);
            }

            double alpha = free ? Math.Min(Math.Pow(2 * Math.PI * 10, 2), 1e-6 * kd / Math.Max(md, 1e-30)) : 1e-9 * kd / Math.Max(md, 1e-30);
            var a = SparseMatrix.FromNodeGraph(Mesh.Nodes.Count, Mesh.Elements, 3);
            for (int i = 0; i < a.Values.Length; i++) a.Values[i] = k.Values[i] + alpha * mass.Values[i];

            // Start vectors: a smooth field per direction and node position mixes, then pseudo-random ones.
            var rng = new Random(7);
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
                        x[j][dof] = j < 3 ? (c == j ? 1 : 0) : j < 6 ? (c == j - 3 ? p.X + p.Y + p.Z : 0) : rng.NextDouble() - 0.5;
                    }
                }
            }

            // [f-render-hiz-2] K + αM factored once (it is the same every round): each solve is two triangular sweeps
            var factor = Numerics.SkylineCholesky.TryFactor(a, fixedDof, cancel);
            var y = new double[n];
            var last = new double[q];
            double[] lambda = new double[q];
            double[,] phi = new double[q, q];
            for (int it = 1; it <= 60; it++)
            {
                cancel.ThrowIfCancellationRequested();
                for (int j = 0; j < q; j++)
                {
                    mass.Multiply(x[j], y);
                    for (int i = 0; i < n; i++)
                        if (fixedDof[i]) y[i] = 0;
                    if (factor != null) factor.Solve(y, z[j]);
                    else ConjugateGradient.Solve(a, y, z[j], fixedDof, Math.Min(Tolerance, 1e-8), 0, cancel);
                }

                // Rayleigh–Ritz: Kr = Zᵀ K Z, Mr = Zᵀ M Z
                var kr = new double[q * q];
                var mr = new double[q * q];
                var kz = new double[q][];
                var mz = new double[q][];
                for (int j = 0; j < q; j++)
                {
                    kz[j] = new double[n];
                    mz[j] = new double[n];
                    k.Multiply(z[j], kz[j]);
                    mass.Multiply(z[j], mz[j]);
                }

                for (int r = 0; r < q; r++)
                for (int c = r; c < q; c++)
                {
                    double sk = 0, sm = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (fixedDof[i]) continue;
                        sk += z[r][i] * kz[c][i];
                        sm += z[r][i] * mz[c][i];
                    }

                    kr[r * q + c] = kr[c * q + r] = sk;
                    mr[r * q + c] = mr[c * q + r] = sm;
                }

                if (!GeneralisedEigen(kr, mr, q, lambda, phi)) break;
                for (int j = 0; j < q; j++)
                {
                    var v = x[j];
                    Array.Clear(v, 0, n);
                    for (int c = 0; c < q; c++)
                    {
                        double f = phi[c, j];
                        if (f == 0) continue;
                        var zc = z[c];
                        for (int i = 0; i < n; i++) v[i] += f * zc[i];
                    }
                }

                // the Ritz vectors are the next round's start; each solve warm-starts from what it will nearly give, x / (λ + α)
                for (int j = 0; j < q; j++)
                {
                    double scale = 1 / Math.Max(lambda[j] + alpha, 1e-30);
                    for (int i = 0; i < n; i++) z[j][i] = x[j][i] * scale;
                }
                result.Iterations = it;
                bool settled = it > 2;
                for (int j = rigid; j < Math.Min(q, rigid + count); j++)
                    if (Math.Abs(lambda[j] - last[j]) > 1e-7 * Math.Abs(lambda[j])) settled = false;
                Array.Copy(lambda, last, q);
                progress?.Invoke(Math.Min(1, it / 20.0));
                if (settled)
                {
                    result.Converged = true;
                    break;
                }
            }

            // a free part's rigid modes: at (numerically) zero, well under the first elastic one
            int skip = 0;
            if (free)
            {
                double top = lambda[Math.Min(q - 1, rigid)];
                while (skip < Math.Min(rigid, q) && lambda[skip] < 1e-4 * Math.Abs(top)) skip++;
            }

            result.RigidModes = skip;
            for (int j = skip; j < Math.Min(q, skip + count); j++)
            {
                result.Frequencies.Add(Math.Sqrt(Math.Max(0, lambda[j])) / (2 * Math.PI));
                result.Shapes.Add(x[j].Select(v => (float)v).ToArray());
            }

            return result;
        }

        /// <summary>Kr φ = λ Mr φ for small symmetric matrices: Cholesky of Mr, Jacobi on L⁻¹ Kr L⁻ᵀ; λ ascending, φ M-normalised in columns.</summary>
        private static bool GeneralisedEigen(double[] kr, double[] mr, int q, double[] lambda, double[,] phi)
        {
            var l = new double[q * q];
            for (int i = 0; i < q; i++)
            for (int j = 0; j <= i; j++)
            {
                double s = mr[i * q + j];
                for (int t = 0; t < j; t++) s -= l[i * q + t] * l[j * q + t];
                if (i == j)
                {
                    if (s <= 0) return false;
                    l[i * q + i] = Math.Sqrt(s);
                }
                else l[i * q + j] = s / l[j * q + j];
            }

            // C = L⁻¹ K L⁻ᵀ
            var tmp = new double[q * q];
            for (int c = 0; c < q; c++)
            for (int i = 0; i < q; i++)
            {
                double s = kr[i * q + c];
                for (int t = 0; t < i; t++) s -= l[i * q + t] * tmp[t * q + c];
                tmp[i * q + c] = s / l[i * q + i];
            }

            var cmat = new double[q * q];
            for (int r = 0; r < q; r++)
            for (int i = 0; i < q; i++)
            {
                double s = tmp[r * q + i];
                for (int t = 0; t < i; t++) s -= l[i * q + t] * cmat[r * q + t];
                cmat[r * q + i] = s / l[i * q + i];
            }

            for (int i = 0; i < q; i++)
            for (int j = i + 1; j < q; j++)
                cmat[i * q + j] = cmat[j * q + i] = 0.5 * (cmat[i * q + j] + cmat[j * q + i]);

            // Jacobi rotations
            var v = new double[q * q];
            for (int i = 0; i < q; i++) v[i * q + i] = 1;
            for (int sweep = 0; sweep < 100; sweep++)
            {
                double off = 0, diag = 0;
                for (int i = 0; i < q; i++)
                {
                    diag += cmat[i * q + i] * cmat[i * q + i];
                    for (int j = i + 1; j < q; j++) off += cmat[i * q + j] * cmat[i * q + j];
                }

                if (off <= 1e-30 * Math.Max(diag, 1e-300)) break;
                for (int p = 0; p < q; p++)
                for (int r = p + 1; r < q; r++)
                {
                    double apr = cmat[p * q + r];
                    if (Math.Abs(apr) < 1e-300) continue;
                    double theta = (cmat[r * q + r] - cmat[p * q + p]) / (2 * apr);
                    double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    if (theta == 0) t = 1;
                    double cs = 1 / Math.Sqrt(t * t + 1), sn = t * cs;
                    for (int k = 0; k < q; k++)
                    {
                        double akp = cmat[k * q + p], akr = cmat[k * q + r];
                        cmat[k * q + p] = cs * akp - sn * akr;
                        cmat[k * q + r] = sn * akp + cs * akr;
                    }

                    for (int k = 0; k < q; k++)
                    {
                        double apk = cmat[p * q + k], ark = cmat[r * q + k];
                        cmat[p * q + k] = cs * apk - sn * ark;
                        cmat[r * q + k] = sn * apk + cs * ark;
                    }

                    for (int k = 0; k < q; k++)
                    {
                        double vkp = v[k * q + p], vkr = v[k * q + r];
                        v[k * q + p] = cs * vkp - sn * vkr;
                        v[k * q + r] = sn * vkp + cs * vkr;
                    }
                }
            }

            // sort ascending; φ = L⁻ᵀ v
            var order = Enumerable.Range(0, q).OrderBy(i => cmat[i * q + i]).ToArray();
            for (int jj = 0; jj < q; jj++)
            {
                int j = order[jj];
                lambda[jj] = cmat[j * q + j];
                for (int i = q - 1; i >= 0; i--)
                {
                    double s = v[i * q + j];
                    for (int t = i + 1; t < q; t++) s -= l[t * q + i] * phi[t, jj];
                    phi[i, jj] = s / l[i * q + i];
                }
            }

            return true;
        }
    }
}
