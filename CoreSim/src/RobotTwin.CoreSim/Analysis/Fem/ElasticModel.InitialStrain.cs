using System;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [sunme] A strain each element takes without stress (a creep strain, a swelling, a plastic strain carried over): six
    /// components an element (xx, yy, zz, xy, yz, zx; tensor shears, as <see cref="ElementFields"/> gives them), constant in
    /// it. It loads the part as ∫∇N·(D·ε₀) dV (<see cref="LoadVector"/> adds it; a load built by hand adds it with
    /// <see cref="AddInitialStrainLoad"/>), and the stress read back is D·(ε − ε₀). Null: none, the part as before.
    /// </summary>
    public sealed partial class ElasticModel
    {
        public double[]? InitialStrain { get; set; }

        /// <summary>The stress the element's initial strain would carry if held: D·ε₀ (6, Pa); zero without one.</summary>
        private void InitialStress(int e, double lam, double mu, double[] s0)
        {
            Array.Clear(s0, 0, 6);
            var eps = InitialStrain;
            if (eps == null || eps.Length < 6 * (e + 1)) return;
            int o = 6 * e;
            double tr = lam * (eps[o] + eps[o + 1] + eps[o + 2]);
            s0[0] = tr + 2 * mu * eps[o];
            s0[1] = tr + 2 * mu * eps[o + 1];
            s0[2] = tr + 2 * mu * eps[o + 2];
            s0[3] = 2 * mu * eps[o + 3];
            s0[4] = 2 * mu * eps[o + 4];
            s0[5] = 2 * mu * eps[o + 5];
        }

        /// <summary>Adds the initial strain's equivalent load ∫∇N·(D·ε₀) dV to <paramref name="f"/>.</summary>
        public void AddInitialStrainLoad(double[] f)
        {
            if (InitialStrain == null) return;
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var s0 = new double[6];
            var rules = Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
            var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                var me = Effective(e);
                InitialStress(e, me.Lame, me.ShearModulus, s0);
                if (s0[0] == 0 && s0[1] == 0 && s0[2] == 0 && s0[3] == 0 && s0[4] == 0 && s0[5] == 0) continue;
                for (int q = 0; q < rules.Length; q++)
                {
                    double w = weights[q] * Math.Abs(Gradients(el, rules[q], n, dn, g));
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
    }
}
