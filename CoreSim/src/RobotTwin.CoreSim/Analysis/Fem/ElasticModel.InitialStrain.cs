using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [sunme] A strain the elements take without stress (a creep strain, a swelling, a plastic strain carried over): six
    /// components (xx, yy, zz, xy, yz, zx; tensor shears, as <see cref="ElementFields"/> gives them) either for each element
    /// (constant in it: 6 × elements) or for each of its stiffness's integration points (<see cref="StiffnessRule"/>: 6 × the
    /// rule's points × elements, an element's points in turn), between them the linear field through its points. It loads
    /// the part as ∫∇N·(D·ε₀) dV at those points (<see cref="LoadVector"/> adds it; a load built by hand adds it with
    /// <see cref="AddInitialStrainLoad"/>), and the stress read back is D·(ε − ε₀). Null: none, the part as before.
    /// </summary>
    public sealed partial class ElasticModel
    {
        public double[]? InitialStrain { get; set; }

        /// <summary>
        /// The integration rule the stiffness is assembled with (barycentric points, weights summing to 1/6): four Gauss points
        /// for a quadratic mesh, the centroid for a linear one. A creep strain kept at these points relaxes the element's
        /// whole strain field (a constant one leaves its linear part stiff).
        /// </summary>
        public IReadOnlyList<(double[] L, double W)> StiffnessRule
        {
            get
            {
                var rules = Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
                var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
                var r = new (double[], double)[rules.Length];
                for (int q = 0; q < rules.Length; q++) r[q] = (rules[q], weights[q]);
                return r;
            }
        }

        /// <summary>The initial strain at a barycentric point of an element (6; zero without one).</summary>
        private void InitialStrainAt(int e, double[] l, double[] eps)
        {
            Array.Clear(eps, 0, 6);
            var src = InitialStrain;
            if (src == null) return;
            int ne = Mesh.Elements.Count, q = Mesh.Order == 2 ? 4 : 1;
            if (src.Length == 6 * ne)
            {
                Array.Copy(src, 6 * e, eps, 0, 6);
                return;
            }

            if (src.Length != 6 * q * ne) return;
            if (q == 1)
            {
                Array.Copy(src, 6 * e, eps, 0, 6);
                return;
            }

            // the linear field through the four Gauss points (point j at Lj = a, the others at b): its value at point j's
            // corner cj = (εj − b·Σε)/(a − b), and at l Σ cj·lj
            double ga = Gauss4[0][0], gb = Gauss4[0][1];
            int o = 6 * 4 * e;
            for (int k = 0; k < 6; k++)
            {
                double sum = 0;
                for (int j = 0; j < 4; j++) sum += src[o + 6 * j + k];
                double v = 0;
                for (int j = 0; j < 4; j++) v += (src[o + 6 * j + k] - gb * sum) / (ga - gb) * l[j];
                eps[k] = v;
            }
        }

        /// <summary>The stress the initial strain at a point would carry if held: D·ε₀ (6, Pa).</summary>
        private void InitialStress(int e, double[] l, FibreStiffness? way, double lam, double mu, double[] s0)
        {
            var eps = new double[6];
            InitialStrainAt(e, l, eps);
            double tr = lam * (eps[0] + eps[1] + eps[2]);
            s0[0] = tr + 2 * mu * eps[0];
            s0[1] = tr + 2 * mu * eps[1];
            s0[2] = tr + 2 * mu * eps[2];
            s0[3] = 2 * mu * eps[3];
            s0[4] = 2 * mu * eps[4];
            s0[5] = 2 * mu * eps[5];
            way?.AddStress(eps[0], eps[1], eps[2], 2 * eps[3], 2 * eps[4], 2 * eps[5], s0, 0);
        }

        /// <summary>Adds the initial strain's equivalent load ∫∇N·(D·ε₀) dV, at the stiffness's points, to <paramref name="f"/>.</summary>
        public void AddInitialStrainLoad(double[] f)
        {
            if (InitialStrain == null) return;
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var s0 = new double[6];
            var rule = StiffnessRule;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                var way = Elastic(e, out _, out double lam, out double mu);
                foreach (var (l, wq) in rule)
                {
                    InitialStress(e, l, way, lam, mu, s0);
                    if (s0[0] == 0 && s0[1] == 0 && s0[2] == 0 && s0[3] == 0 && s0[4] == 0 && s0[5] == 0) continue;
                    double w = wq * Math.Abs(Gradients(el, l, n, dn, g));
                    for (int a = 0; a < _npe; a++)
                    {
                        double gx = g[3 * a], gy = g[3 * a + 1], gz = g[3 * a + 2];
                        int nd = el[a];
                        f[3 * nd] += w * (s0[0] * gx + s0[3] * gy + s0[5] * gz);
                        f[3 * nd + 1] += w * (s0[3] * gx + s0[1] * gy + s0[4] * gz);
                        f[3 * nd + 2] += w * (s0[5] * gx + s0[4] * gy + s0[2] * gz);
                    }
                }
            }
        }

        /// <summary>
        /// The stress D·(ε − ε₀) at integration point <paramref name="point"/> of <see cref="StiffnessRule"/> in an element, from
        /// the displacement <paramref name="u"/> (6, Pa; the strain into <paramref name="strain"/>, 6).
        /// </summary>
        public void PointStress(int element, int point, double[] u, double[] strain, double[] stress) =>
            ElementFields(element, StiffnessRule[point].L, u, new double[9], strain, stress);
    }
}
