using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;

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

        private sealed class KeptMass
        {
            public SparseMatrix? Matrix;
            public (double[] Frequencies, List<double[]> Shapes)? Smooth;   // [kip-hiz]
            public (bool[] Fixed, bool Free, ModalResult Modes, double[] Off)? Modes;   // [genis-carpan] the last found, and how near each is
        }

        private KeptMass _mass = new KeptMass();   // shared by the models beside it

        /// <summary>[darbe-yuku] <see cref="AssembleMass"/>, made once for an assembled model.</summary>
        internal SparseMatrix Masses(CancellationToken cancel = default)
        {
            var kept = _mass;
            lock (kept) return kept.Matrix ??= AssembleMass(cancel);
        }

        /// <summary>[modal] The consistent mass matrix, on the stiffness matrix's own pattern (so the two add value by value).</summary>
        public SparseMatrix AssembleMass(CancellationToken cancel = default)
        {
            var m = SparseMatrix.FromNodeGraph(Mesh.Nodes.Count, Mesh.Elements, 3);
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var me = new double[_npe * _npe];
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                double rho = MaterialOf(e).Density;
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
        /// [kip-saglam] Subspace iteration on K + αM with the free part's six rigid motions known and taken out of every vector, and the
        /// vectors made M-orthonormal each round. Left in, the rigid motions grew a million times faster than the rest, the vectors
        /// became one another and the solver gave up in its first round: thirty modes of a plate, or twelve on a fine mesh, came
        /// out as 0 Hz.
        /// </summary>
        /// <param name="near">[kip-hiz] Modes found before (fewer of them, or the same part's): the search goes on from their shapes.</param>
        public ModalResult NaturalFrequencies(int count, bool[]? fixedDof = null, bool free = false, CancellationToken cancel = default, Action<double>? progress = null, double settle = 1e-7, ModalResult? near = null)
        {
            if (Stiffness == null) Assemble(cancel);
            var k = Stiffness!;
            var mass = Masses(cancel);
            int n = DofCount;
            fixedDof ??= new bool[n];
            free = free || !fixedDof.Any(f => f);
            if (near == null && Found(count, fixedDof, free, settle) is { } found) return found;
            var result = new ModalResult();
            var rigid = free ? RigidMotions(mass) : new List<(double[] V, double[] Mv)>();
            int held = fixedDof.Count(f => f), q = Math.Min(n - held - rigid.Count, count + Math.Max(6, Math.Min(count, 12)));
            if (q <= 0) return result;
            result.RigidModes = rigid.Count;

            // The shift keeps K + αM positive definite for a free part (and well conditioned for a barely held one): about
            // (2π·10 Hz)², far under any stiff part's first mode, so it costs nothing in accuracy (Rayleigh–Ritz uses K alone).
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

            var rng = new Random(7);
            double[] Fresh()
            {
                var v = new double[n];
                for (int i = 0; i < n; i++)
                    if (!fixedDof[i]) v[i] = rng.NextDouble() - 0.5;
                return v;
            }

            static double Dot(double[] u, double[] v) => Columns.Dot(u, v);
            static void Less(double[] v, double c, double[] u) => Columns.Add(v, -c, u);

            // M-orthonormal, each against the rigid motions and those before it, twice; one that is them already starts afresh
            var mx = new double[q][];
            for (int j = 0; j < q; j++) mx[j] = new double[n];
            void Straighten(double[][] v)
            {
                // [kip-hiz] all of them together, on the cores; one by one only when two are as good as the same
                for (int j = 0; j < q; j++) mass.Multiply(v[j], mx[j]);
                if (Columns.Orthonormal(v, mx, rigid)) return;
                for (int j = 0; j < q; j++)
                    for (int tries = 0; ; tries++)
                    {
                        mass.Multiply(v[j], mx[j]);
                        double was = Dot(v[j], mx[j]), now = was;
                        for (int pass = 0; pass < 2; pass++)
                        {
                            foreach (var (r, mr) in rigid) Less(v[j], Dot(v[j], mr), r);
                            for (int b = 0; b < j; b++) Less(v[j], Dot(v[j], mx[b]), v[b]);
                        }

                        mass.Multiply(v[j], mx[j]);
                        now = Dot(v[j], mx[j]);
                        if (!(now > 1e-20 * was) && tries < 3)
                        {
                            v[j] = Fresh();
                            continue;
                        }

                        double scale = 1 / Math.Sqrt(Math.Max(now, 1e-300));
                        for (int i = 0; i < n; i++)
                        {
                            v[j][i] *= scale;
                            mx[j][i] *= scale;
                        }

                        break;
                    }
            }

            var x = new double[q][];
            var smooth = free ? Smoothest(mass, rigid).Shapes : new List<double[]>();   // near already: half the rounds
            int known = near == null ? 0 : near.Shapes.Count(s => s.Length == n);
            for (int j = 0; j < q; j++)
            {
                // the last third from nowhere: a mode of a symmetry no cubic has (a plate's with two waves each way) is found by these alone
                x[j] = Fresh();
                if (j < known)
                {
                    for (int i = 0; i < n; i++) x[j][i] = near!.Shapes[j][i];
                    continue;
                }

                if (j >= smooth.Count || 3 * j >= 2 * q) continue;
                for (int i = 0; i < n; i++) x[j][i] = smooth[j][i];
            }

            Straighten(x);

            // [f-render-hiz-2] K + αM factored once (it is the same every round): each solve is two triangular sweeps, the vectors
            // shared by the cores; too wide to factor, conjugate gradients under a multigrid
            var factor = Numerics.DirectFactor.TryFactor(a, Mesh.Nodes, fixedDof, cancel, most: MostFactor);
            var last = new double[q];
            var lambda = new double[q];
            var phi = new double[q, q];
            // [kip-hiz] too wide to factor: all of them together through a multigrid
            bool done = factor == null && n >= MultigridFrom && ElasticMultigrid.TryBuild(a, Mesh.Nodes, fixedDof, cancel) is { } grid
                        && ModesTogether(k, mass, grid, alpha, ref x, lambda, Math.Min(q, count), fixedDof, rigid, settle, result, cancel, progress);
            if (!done && factor == null) Straighten(x);
            double[]? left;
            // [genis-carpan] factored: the modes out of every vector solved for so far, where the part has room for them
            if (factor != null && n - held - rigid.Count >= KeptFrom * q && ModesKept(factor, k, mass, x, Math.Min(known, q / 2), lambda, Math.Min(q, count), fixedDof, rigid, settle, result, cancel, progress, out var kept, out left))
                (x, done) = (kept, true);
            else left = null;
            for (int it = 1; it <= 60 && !done; it++)
            {
                cancel.ThrowIfCancellationRequested();
                var z = new double[q][];
                if (factor != null)
                {
                    for (int j = 0; j < q; j++) z[j] = new double[n];
                    factor.Solve(mx.Select(Held).ToArray(), z);
                }
                else
                    for (int j = 0; j < q; j++)
                    {
                        z[j] = new double[n];
                        if (it > 1) Less(z[j], -1 / Math.Max(lambda[j] + alpha, 1e-30), x[j]);
                        // [kip-hiz] only as near as the round needs: ten times nearer than the vector it starts from, whose own error this round
                        // takes down by little more (each was solved to 1e-8, thousands of iterations for a steel ball's six modes)
                        var rhs = Held(mx[j]);
                        double tolerance = Math.Min(Tolerance, 1e-8), off = Residual(a, rhs, z[j], fixedDof);
                        Iterate(a, rhs, z[j], fixedDof, Math.Max(tolerance, Math.Min(1e-2, 0.1 * off)), cancel);
                    }

                double[] Held(double[] f)
                {
                    if (held == 0) return f;
                    var y = (double[])f.Clone();
                    for (int i = 0; i < n; i++)
                        if (fixedDof[i]) y[i] = 0;
                    return y;
                }

                // Rayleigh–Ritz in the straightened vectors: Kr = Zᵀ K Z, their mass matrix one
                Straighten(z);
                var one = new double[q * q];
                var kz = new double[q][];
                for (int c = 0; c < q; c++)
                {
                    k.Multiply(z[c], kz[c] = new double[n]);
                    one[c * q + c] = 1;
                }

                var kr = Columns.Gram(z, kz);
                if (!GeneralisedEigen(kr, one, q, lambda, phi)) break;
                x = Columns.Combine(z, phi);
                mx = Columns.Combine(mx, phi);
                result.Iterations = it;
                bool settled = it > 2;
                for (int j = 0; j < Math.Min(q, count); j++)
                    if (Math.Abs(lambda[j] - last[j]) > settle * Math.Abs(lambda[j])) settled = false;
                Array.Copy(lambda, last, q);
                progress?.Invoke(Math.Min(1, it / 20.0));
                if (settled)
                {
                    result.Converged = true;
                    break;
                }
            }

            if (result.Iterations == 0) return result;
            for (int j = 0; j < Math.Min(q, count); j++)
            {
                result.Frequencies.Add(Math.Sqrt(Math.Max(0, lambda[j])) / (2 * Math.PI));
                result.Shapes.Add(x[j].Select(v => (float)v).ToArray());
            }

            if (left != null)
                lock (_mass) _mass.Modes = ((bool[])fixedDof.Clone(), free, result, left);
            return result;
        }

        /// <summary>[genis-carpan] The first of the modes last found for the same supports, where they are near enough: a blow's are the report's too.</summary>
        private ModalResult? Found(int count, bool[] fixedDof, bool free, double settle)
        {
            lock (_mass)
            {
                if (_mass.Modes is not { } had || had.Free != free || had.Modes.Frequencies.Count < count || !Same(had.Fixed, fixedDof)) return null;
                for (int j = 0; j < count; j++)
                    if (!(had.Off[j] <= settle)) return null;
                var its = new ModalResult { RigidModes = had.Modes.RigidModes, Iterations = had.Modes.Iterations, Converged = true };
                its.Frequencies.AddRange(had.Modes.Frequencies.Take(count));
                its.Shapes.AddRange(had.Modes.Shapes.Take(count));
                return its;
            }
        }

        /// <summary>
        /// [darbe-yuku] A free part's lowest frequencies from above and at once (Rayleigh–Ritz): the best its modes can be as cubics of the
        /// place. A compact part's first is within a few per cent; one of thin walls or long arms is softer than that.
        /// </summary>
        internal double[] FrequenciesAtMost(CancellationToken cancel = default)
        {
            if (Stiffness == null) Assemble(cancel);
            var mass = Masses(cancel);
            return Smoothest(mass, null).Frequencies;
        }

        /// <summary>[kip-hiz] <see cref="SmoothModes"/>, made once for an assembled model.</summary>
        private (double[] Frequencies, List<double[]> Shapes) Smoothest(SparseMatrix mass, List<(double[] V, double[] Mv)>? rigid)
        {
            var kept = _mass;
            lock (kept) return kept.Smooth ??= SmoothModes(mass, rigid ?? RigidMotions(mass));
        }

        private (double[] Frequencies, List<double[]> Shapes) SmoothModes(SparseMatrix mass, List<(double[] V, double[] Mv)> rigid)
        {
            int n = DofCount, nodes = Mesh.Nodes.Count;
            var box = Mesh.Bounds();
            var middle = (box.Min + box.Max) * 0.5;
            var half = (box.Max - box.Min) * 0.5;
            // [kip-hiz] every product of the three places up to the third power along each axis, then each in turn taken out of the ones after it, on the cores
            var powers = new List<(int A, int B, int C, int Axis)>();
            for (int order = 1; order <= 3; order++)
                for (int a = order; a >= 0; a--)
                    for (int b = order - a; b >= 0; b--)
                        for (int c = 0; c < 3; c++) powers.Add((a, b, order - a - b, c));
            var made = new (double[] V, double[] Mv)[powers.Count];
            var was = new double[powers.Count];
            static double Power(double x, int by) => by == 0 ? 1 : by == 1 ? x : by == 2 ? x * x : x * x * x;
            System.Threading.Tasks.Parallel.For(0, made.Length, m =>
            {
                var (a, b, c, axis) = powers[m];
                var v = new double[n];
                for (int k = 0; k < nodes; k++)
                {
                    var p = Mesh.Nodes[k] - middle;
                    v[3 * k + axis] = Power(p.X / Math.Max(1e-9, half.X), a) * Power(p.Y / Math.Max(1e-9, half.Y), b) * Power(p.Z / Math.Max(1e-9, half.Z), c);
                }

                made[m] = (v, new double[n]);
            });
            for (int m = 0; m < made.Length; m++) mass.Multiply(made[m].V, made[m].Mv);
            System.Threading.Tasks.Parallel.For(0, made.Length, m =>
            {
                was[m] = Columns.Dot(made[m].V, made[m].Mv);
                for (int pass = 0; pass < 2; pass++)
                    foreach (var f in rigid) Less(made[m], f);
            });
            static void Less((double[] V, double[] Mv) of, (double[] V, double[] Mv) f)
            {
                double c = -Columns.Dot(of.V, f.Mv);
                Columns.Add(of.V, c, f.V);
                Columns.Add(of.Mv, c, f.Mv);
            }

            var fields = new List<(double[] V, double[] Mv)>();
            for (int m = 0; m < made.Length; m++)
            {
                foreach (var f in fields) Less(made[m], f);   // once more against those before: what the first time left of them
                double now = Columns.Dot(made[m].V, made[m].Mv);
                if (!(now > 1e-12 * was[m])) continue;   // one of the motions as a whole, or of those before it
                double scale = 1 / Math.Sqrt(now);
                var own = made[m];
                for (int i = 0; i < n; i++)
                {
                    own.V[i] *= scale;
                    own.Mv[i] *= scale;
                }

                fields.Add(own);
                System.Threading.Tasks.Parallel.For(m + 1, made.Length, l => Less(made[l], own));
            }

            int q = fields.Count;
            var shapes = new List<double[]>();
            if (q == 0) return (Array.Empty<double>(), shapes);
            var kr = new double[q * q];
            var one = new double[q * q];
            var kz = new double[n];
            for (int c = 0; c < q; c++)
            {
                Stiffness!.Multiply(fields[c].V, kz);
                one[c * q + c] = 1;
                for (int r = 0; r <= c; r++) kr[r * q + c] = kr[c * q + r] = Columns.Dot(fields[r].V, kz);
            }

            var lambda = new double[q];
            var phi = new double[q, q];
            if (!GeneralisedEigen(kr, one, q, lambda, phi)) return (Array.Empty<double>(), shapes);
            for (int j = 0; j < q; j++)
            {
                var v = new double[n];
                for (int c = 0; c < q; c++) Columns.Add(v, phi[c, j], fields[c].V);

                shapes.Add(v);
            }

            return (lambda.Select(l => Math.Sqrt(Math.Max(0, l)) / (2 * Math.PI)).ToArray(), shapes);
        }

        /// <summary>[kip-saglam] A free part's six motions as a whole, M-orthonormal: its shifts and its turns about its centre of mass, with M times each.</summary>
        private List<(double[] V, double[] Mv)> RigidMotions(SparseMatrix mass)
        {
            int n = DofCount;
            var all = new List<(double[], double[])>();
            for (int m = 0; m < 6; m++)
            {
                var v = new double[n];
                for (int node = 0; node < Mesh.Nodes.Count; node++)
                {
                    var axis = m % 3 == 0 ? Vec3.UnitX : m % 3 == 1 ? Vec3.UnitY : Vec3.UnitZ;
                    var d = m < 3 ? axis : axis.Cross(Mesh.Nodes[node] - CenterOfMass);
                    (v[3 * node], v[3 * node + 1], v[3 * node + 2]) = (d.X, d.Y, d.Z);
                }

                foreach (var (r, mr) in all)
                {
                    double c = 0;
                    for (int i = 0; i < n; i++) c += v[i] * mr[i];
                    for (int i = 0; i < n; i++) v[i] -= c * r[i];
                }

                var mv = new double[n];
                mass.Multiply(v, mv);
                double size = 0;
                for (int i = 0; i < n; i++) size += v[i] * mv[i];
                if (!(size > 0)) continue;
                double scale = 1 / Math.Sqrt(size);
                for (int i = 0; i < n; i++)
                {
                    v[i] *= scale;
                    mv[i] *= scale;
                }

                all.Add((v, mv));
            }

            return all;
        }

        /// <summary>Kr φ = λ Mr φ for small symmetric matrices: Cholesky of Mr, Jacobi on L⁻¹ Kr L⁻ᵀ; λ ascending, φ M-normalised in columns.</summary>
        internal static bool GeneralisedEigen(double[] kr, double[] mr, int q, double[] lambda, double[,] phi)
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
