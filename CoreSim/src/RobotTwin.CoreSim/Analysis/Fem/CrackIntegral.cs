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

        /// <summary>
        /// [kirilma-mekanigi] K_I and K_II apart at a straight front, by the interaction integral (Yau, Wang and Corten 1980;
        /// Shih and Asaro 1988) over the same domain as <see cref="J"/>: the body's fields superposed with an auxiliary
        /// near-tip field of unit K (Williams' mode I, then mode II), I = ∫_V (σ_ij·u^aux_i,1 + σ^aux_ij·u_i,1 − σ^aux_ik·ε_ik·δ_1j)·q,j dV
        /// in the front's own axes (1 the growth, 2 out of the crack's plane, 3 along the front), and K = E'/2·I, E' as in
        /// <see cref="StressIntensity"/>. Their J is (K_I² + K_II²)/E'. The crack's faces lie behind the tip in the plane of
        /// <paramref name="front"/> and <paramref name="growth"/>; K_II is positive when the side that front × growth
        /// points to slides along the growth against the other.
        /// </summary>
        public static (double KI, double KII) StressIntensities(ElasticModel model, double[] u, Vec3 tip, Vec3 front, Vec3 growth, double inner, double outer, double length, bool planeStrain = true)
        {
            var (ki, kii, _) = StressIntensitiesAll(model, u, tip, front, growth, inner, outer, length, planeStrain);
            return (ki, kii);
        }

        /// <summary>
        /// [kirilma-mekanigi] All three modes: K_I and K_II as <see cref="StressIntensities"/>, and K_III (tearing, the faces
        /// sliding along the front) by the interaction integral with Williams' antiplane field of unit K_III,
        /// u3 = (2/μ)·√(r/2π)·sin(θ/2), σ13 = −sin(θ/2)/√(2πr), σ23 = cos(θ/2)/√(2πr): K_III = μ·I.
        /// </summary>
        public static (double KI, double KII, double KIII) StressIntensitiesAll(ElasticModel model, double[] u, Vec3 tip, Vec3 front, Vec3 growth, double inner, double outer, double length, bool planeStrain = true)
        {
            var mesh = model.Mesh;
            var e3 = front.Normalized();
            var e1 = (growth - e3 * growth.Dot(e3)).Normalized();
            var e2 = e3.Cross(e1);
            var rot = new[] { e1, e2, e3 };
            double modulus = model.Material.E, nu = model.Material.Nu, mu = modulus / (2 * (1 + nu));
            double kappa = planeStrain ? 3 - 4 * nu : (3 - nu) / (1 + nu);
            double prime = planeStrain ? modulus / (1 - nu * nu) : modulus;
            int npe = mesh.NodesPerElement;
            var q = new double[mesh.Nodes.Count];
            for (int i = 0; i < q.Length; i++)
            {
                var r = mesh.Nodes[i] - tip;
                double rho = (r - e3 * r.Dot(e3)).Length;
                q[i] = rho <= inner ? 1 : rho >= outer ? 0 : (outer - rho) / (outer - inner);
            }

            var n = new double[npe];
            var g = new double[3 * npe];
            var gradU = new double[9];
            var strain = new double[6];
            var stress = new double[6];
            var sl = new double[3, 3];
            var gl = new double[3, 3];
            var el3 = new double[3, 3];
            var sa = new double[3, 3];
            var dua = new double[3];
            double sumI = 0, sumII = 0, sumIII = 0;
            for (int e = 0; e < mesh.Elements.Count; e++)
            {
                var el = mesh.Elements[e];
                bool mixed = false;
                for (int k = 1; k < npe && !mixed; k++) mixed = q[el[k]] != q[el[0]];
                if (!mixed) continue;
                foreach (var (l, w) in ElasticModel.ElementRule)
                {
                    model.ElementGradients(e, l, n, g);
                    double det = model.ElementFields(e, l, u, gradU, strain, stress);
                    var x = Vec3.Zero;
                    var gq = Vec3.Zero;
                    for (int k = 0; k < npe; k++)
                    {
                        x += mesh.Nodes[el[k]] * n[k];
                        gq += new Vec3(g[3 * k], g[3 * k + 1], g[3 * k + 2]) * q[el[k]];
                    }

                    // the body's stress, displacement gradient and strain in the front's axes: R·A·Rᵀ
                    var s = new[,] { { stress[0], stress[3], stress[5] }, { stress[3], stress[1], stress[4] }, { stress[5], stress[4], stress[2] } };
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                        {
                            double a = 0, b = 0;
                            for (int k = 0; k < 3; k++)
                                for (int m = 0; m < 3; m++)
                                {
                                    double r = Component(rot[i], k) * Component(rot[j], m);
                                    a += r * s[k, m];
                                    b += r * gradU[3 * k + m];
                                }

                            sl[i, j] = a;
                            gl[i, j] = b;
                        }

                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++) el3[i, j] = 0.5 * (gl[i, j] + gl[j, i]);
                    var rel = x - tip;
                    double x1 = rel.Dot(e1), x2 = rel.Dot(e2);
                    var gqL = new[] { gq.Dot(e1), gq.Dot(e2), gq.Dot(e3) };
                    for (int mode = 1; mode <= 3; mode++)
                    {
                        Auxiliary(mode, x1, x2, mu, kappa, nu, planeStrain, sa, dua);
                        double w12 = 0;
                        for (int i = 0; i < 3; i++)
                            for (int k = 0; k < 3; k++) w12 += sa[i, k] * el3[i, k];
                        double integrand = 0;
                        for (int j = 0; j < 3; j++)
                        {
                            double term = j == 0 ? -w12 : 0;
                            for (int i = 0; i < 3; i++) term += sl[i, j] * dua[i] + sa[i, j] * gl[i, 0];
                            integrand += term * gqL[j];
                        }

                        if (mode == 1) sumI += integrand * w * Math.Abs(det);
                        else if (mode == 2) sumII += integrand * w * Math.Abs(det);
                        else sumIII += integrand * w * Math.Abs(det);
                    }
                }
            }

            return (prime / 2 * sumI / length, prime / 2 * sumII / length, mu * sumIII / length);
        }

        private static double Component(Vec3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;

        /// <summary>
        /// Williams' near-tip field of unit K in mode I or II at (x1, x2) in the front's axes: its stress <paramref name="s"/>
        /// and ∂u/∂x1 <paramref name="du"/> (in closed form).
        /// </summary>
        public static void Auxiliary(int mode, double x1, double x2, double mu, double kappa, double nu, bool planeStrain, double[,] s, double[] du)
        {
            double r = Math.Sqrt(x1 * x1 + x2 * x2), th = Math.Atan2(x2, x1);
            double c = Math.Cos(th / 2), sn = Math.Sin(th / 2), c3 = Math.Cos(1.5 * th), s3 = Math.Sin(1.5 * th);
            double f = 1 / Math.Sqrt(2 * Math.PI * r);
            if (mode == 3)
            {
                // antiplane: σ13 = μ·∂u3/∂x1, σ23 = μ·∂u3/∂x2; ∂u3/∂x1 = cos θ·∂u3/∂r − sin θ/r·∂u3/∂θ = −sin(θ/2)/(μ√(2πr))
                Array.Clear(s, 0, 9);
                s[0, 2] = s[2, 0] = -f * sn;
                s[1, 2] = s[2, 1] = f * c;
                du[0] = du[1] = 0;
                du[2] = -f * sn / mu;
                return;
            }

            double s11, s22, s12;
            // the displacement u = √(r/2π)/(2μ)·(g1(θ), g2(θ)); ∂u/∂x1 = cos θ·∂u/∂r − sin θ/r·∂u/∂θ
            double g1, g2, d1, d2;
            if (mode == 1)
            {
                s11 = f * c * (1 - sn * s3);
                s22 = f * c * (1 + sn * s3);
                s12 = f * sn * c * c3;
                g1 = c * (kappa - Math.Cos(th));
                g2 = sn * (kappa - Math.Cos(th));
                d1 = -0.5 * sn * (kappa - Math.Cos(th)) + c * Math.Sin(th);
                d2 = 0.5 * c * (kappa - Math.Cos(th)) + sn * Math.Sin(th);
            }
            else
            {
                s11 = -f * sn * (2 + c * c3);
                s22 = f * sn * c * c3;
                s12 = f * c * (1 - sn * s3);
                g1 = sn * (kappa + 2 + Math.Cos(th));
                g2 = -c * (kappa - 2 + Math.Cos(th));
                d1 = 0.5 * c * (kappa + 2 + Math.Cos(th)) - sn * Math.Sin(th);
                d2 = 0.5 * sn * (kappa - 2 + Math.Cos(th)) + c * Math.Sin(th);
            }

            double amp = Math.Sqrt(r / (2 * Math.PI)) / (2 * mu);
            // ∂/∂r of √r·g is g/(2√r); ∂/∂θ is √r·g'
            double ct = Math.Cos(th), st = Math.Sin(th);
            du[0] = amp * (ct * g1 / (2 * r) - st / r * d1);
            du[1] = amp * (ct * g2 / (2 * r) - st / r * d2);
            du[2] = 0;
            Array.Clear(s, 0, 9);
            s[0, 0] = s11;
            s[1, 1] = s22;
            s[0, 1] = s[1, 0] = s12;
            s[2, 2] = planeStrain ? nu * (s11 + s22) : 0;
        }

        /// <summary>Williams' displacement of a mode I and mode II field (K_I, K_II) at (x1, x2) in the front's axes.</summary>
        public static (double U1, double U2) WilliamsDisplacement(double ki, double kii, double x1, double x2, double mu, double kappa)
        {
            double r = Math.Sqrt(x1 * x1 + x2 * x2), th = Math.Atan2(x2, x1);
            double c = Math.Cos(th / 2), sn = Math.Sin(th / 2), ct = Math.Cos(th);
            double amp = Math.Sqrt(r / (2 * Math.PI)) / (2 * mu);
            return (amp * (ki * c * (kappa - ct) + kii * sn * (kappa + 2 + ct)),
                    amp * (ki * sn * (kappa - ct) - kii * c * (kappa - 2 + ct)));
        }

        /// <summary>[kirilma-mekanigi] Williams' antiplane displacement of a mode III field: u3 = (2·K_III/μ)·√(r/2π)·sin(θ/2).</summary>
        public static double WilliamsAntiplane(double kiii, double x1, double x2, double mu)
        {
            double r = Math.Sqrt(x1 * x1 + x2 * x2), th = Math.Atan2(x2, x1);
            return 2 * kiii / mu * Math.Sqrt(r / (2 * Math.PI)) * Math.Sin(th / 2);
        }

        /// <summary>K_I from J in a linear elastic body: √(E'·J), E' = E/(1 − ν²) in plane strain.</summary>
        public static double StressIntensity(double j, double modulus, double poisson, bool planeStrain) =>
            Math.Sqrt(Math.Max(0, j) * (planeStrain ? modulus / (1 - poisson * poisson) : modulus));
    }
}
