using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kirilma-mekanigi] The J-integral of a straight crack front out of a solved elastic body, by the equivalent domain
    /// integral (de Lorenzi 1982; Shih, Moran and Nakamura 1986): J·∫q ds = ∫_V (σ_ij·∂u_i/∂x_k·d_k − W·d_j)·∂q/∂x_j dV, with d
    /// the crack's growth direction and q a weight 1 within <c>inner</c> of the front, falling linearly to 0 at <c>outer</c>
    /// (interpolated from the nodes, so it need not follow the elements). The fields at each point of the elements' rule come
    /// from the model itself (<see cref="ElasticModel.ElementFields"/>: its displacement gradient, strain and stress), W = ½σ:ε.
    /// For a linear elastic body J = G = K²/E', so K_I = √(E'·J) in pure mode I (E' = E/(1 − ν²) in plane strain). A model of
    /// half the body across the crack's plane (its symmetry held) carries half the integral: <c>symmetric</c> doubles it.
    /// </summary>
    public static class CrackIntegral
    {
        /// <summary>
        /// J (J/m²) at a front through <paramref name="tip"/> along <paramref name="front"/>, growing along
        /// <paramref name="growth"/>, over <paramref name="length"/> of front inside the body, for displacements <paramref name="u"/>.
        /// </summary>
        public static double J(ElasticModel model, double[] u, Vec3 tip, Vec3 front, Vec3 growth, double inner, double outer, double length, bool symmetric = false)
        {
            var mesh = model.Mesh;
            var t = front.Normalized();
            var dir = growth.Normalized();
            var d = new[] { dir.X, dir.Y, dir.Z };
            int npe = mesh.NodesPerElement;
            var q = new double[mesh.Nodes.Count];
            for (int i = 0; i < q.Length; i++)
            {
                var r = mesh.Nodes[i] - tip;
                double rho = (r - t * r.Dot(t)).Length;
                q[i] = rho <= inner ? 1 : rho >= outer ? 0 : (outer - rho) / (outer - inner);
            }

            var n = new double[npe];
            var g = new double[3 * npe];
            var gradU = new double[9];
            var strain = new double[6];
            var stress = new double[6];
            double sum = 0;
            for (int e = 0; e < mesh.Elements.Count; e++)
            {
                var el = mesh.Elements[e];
                // ∇q is nothing where q is the same at every node of an element
                bool mixed = false;
                for (int k = 1; k < npe && !mixed; k++) mixed = q[el[k]] != q[el[0]];
                if (!mixed) continue;
                foreach (var (l, w) in ElasticModel.ElementRule)
                {
                    model.ElementGradients(e, l, n, g);
                    double det = model.ElementFields(e, l, u, gradU, strain, stress);
                    double qx = 0, qy = 0, qz = 0;
                    for (int k = 0; k < npe; k++)
                    {
                        double qk = q[el[k]];
                        qx += qk * g[3 * k];
                        qy += qk * g[3 * k + 1];
                        qz += qk * g[3 * k + 2];
                    }

                    // σ as a 3 × 3 (xx, yy, zz, xy, yz, zx), W = ½σ:ε with tensor shears counted twice
                    double sxx = stress[0], syy = stress[1], szz = stress[2], sxy = stress[3], syz = stress[4], szx = stress[5];
                    double wd = 0.5 * (sxx * strain[0] + syy * strain[1] + szz * strain[2] + 2 * (sxy * strain[3] + syz * strain[4] + szx * strain[5]));
                    var s = new[,] { { sxx, sxy, szx }, { sxy, syy, syz }, { szx, syz, szz } };
                    var gq = new[] { qx, qy, qz };
                    double integrand = 0;
                    for (int j = 0; j < 3; j++)
                    {
                        double term = -wd * d[j];
                        for (int i = 0; i < 3; i++)
                            for (int k = 0; k < 3; k++) term += s[i, j] * gradU[3 * i + k] * d[k];
                        integrand += term * gq[j];
                    }

                    sum += integrand * w * Math.Abs(det);
                }
            }

            double jv = sum / length;
            return symmetric ? 2 * jv : jv;
        }

        /// <summary>K_I from J in a linear elastic body: √(E'·J), E' = E/(1 − ν²) in plane strain.</summary>
        public static double StressIntensity(double j, double modulus, double poisson, bool planeStrain) =>
            Math.Sqrt(Math.Max(0, j) * (planeStrain ? modulus / (1 - poisson * poisson) : modulus));
    }
}
