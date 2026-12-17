using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [kirilma-mekanigi-2] A semi-elliptical surface crack on the plane z = <see cref="Z"/>: it opens on the part's surface
    /// y = <see cref="Y0"/> over |x − <see cref="X0"/>| ≤ <see cref="C"/> and reaches <see cref="A"/> deep into the part
    /// (+y). Its front is x = X0 + C·cos φ, y = Y0 + A·sin φ for φ from 0 to π (φ the parametric angle, as in Newman and
    /// Raju: 0 and π where the front meets the surface, π/2 its deepest point). Lengths in metres.
    /// </summary>
    public sealed class SurfaceCrack
    {
        private readonly double[] _arc;   // arc length from φ = 0 at each of Steps + 1 angles

        private const int Steps = 4000;

        public SurfaceCrack(double x0, double y0, double z, double a, double c)
        {
            if (!(a > 0) || !(c > 0)) throw new ArgumentException("A surface crack needs a depth and a half-length.");
            (X0, Y0, Z, A, C) = (x0, y0, z, a, c);
            _arc = new double[Steps + 1];
            for (int i = 1; i <= Steps; i++) _arc[i] = _arc[i - 1] + (At(Math.PI * i / Steps) - At(Math.PI * (i - 1) / Steps)).Length;
        }

        public double X0 { get; }
        public double Y0 { get; }
        public double Z { get; }
        public double A { get; }
        public double C { get; }

        /// <summary>The front's length.</summary>
        public double Length => _arc[Steps];

        public Vec3 At(double phi) => new Vec3(X0 + C * Math.Cos(phi), Y0 + A * Math.Sin(phi), Z);

        /// <summary>The way the front grows at φ: the outward normal of the ellipse, in the plane.</summary>
        public Vec3 Growth(double phi) => new Vec3(Math.Cos(phi) / C, Math.Sin(phi) / A, 0).Normalized();

        /// <summary>The arc length from φ = 0.</summary>
        public double ArcAt(double phi)
        {
            double f = Math.Max(0, Math.Min(Math.PI, phi)) / Math.PI * Steps;
            int i = Math.Min(Steps - 1, (int)f);
            return _arc[i] + (_arc[i + 1] - _arc[i]) * (f - i);
        }

        /// <summary>The elliptic radius of a point in the plane: below 1 inside the crack, 1 on its front.</summary>
        public double Radius(Vec3 p)
        {
            double u = (p.X - X0) / C, v = (p.Y - Y0) / A;
            return Math.Sqrt(u * u + v * v);
        }

        /// <summary>The front's point nearest <paramref name="p"/> (its angle) and the distance to it.</summary>
        public (double Phi, double Distance) Nearest(Vec3 p)
        {
            double best = double.PositiveInfinity, phi = 0;
            const int coarse = 180;
            for (int i = 0; i <= coarse; i++)
            {
                double t = Math.PI * i / coarse;
                double d = (At(t) - p).LengthSquared;
                if (d < best)
                {
                    best = d;
                    phi = t;
                }
            }

            // Newton on d/dφ |r(φ) − p|² = 0, kept in the bracket of the coarse step
            double lo = Math.Max(0, phi - Math.PI / coarse), hi = Math.Min(Math.PI, phi + Math.PI / coarse);
            for (int k = 0; k < 20; k++)
            {
                double s = Math.Sin(phi), co = Math.Cos(phi);
                double dx = X0 + C * co - p.X, dy = Y0 + A * s - p.Y;
                double g = -C * s * dx + A * co * dy;
                double h = C * C * s * s + A * A * co * co - C * co * dx - A * s * dy;
                if (Math.Abs(h) < 1e-30) break;
                double next = Math.Max(lo, Math.Min(hi, phi - g / h));
                if (Math.Abs(next - phi) < 1e-13) break;
                phi = next;
            }

            return (phi, (At(phi) - p).Length);
        }

        /// <summary>
        /// Moves the mesh's corner nodes on the crack's plane that lie inside the crack and within half of <paramref name="cell"/>
        /// of its front onto the front (outward along the elliptic radius, so a node outside never meets one moved), and puts
        /// the mid-edge nodes of the edges they end back half way: the front runs along a line of nodes. Returns how many moved.
        /// </summary>
        public int FitFront(TetMesh mesh, double cell, double tol)
        {
            var corner = new bool[mesh.Nodes.Count];
            foreach (var el in mesh.Elements)
                for (int k = 0; k < 4; k++) corner[el[k]] = true;
            var moved = new bool[mesh.Nodes.Count];
            int count = 0;
            for (int i = 0; i < mesh.Nodes.Count; i++)
            {
                var p = mesh.Nodes[i];
                if (!corner[i] || Math.Abs(p.Z - Z) > tol || p.Y < Y0 - tol) continue;
                double r = Radius(p);
                if (r >= 1 || r < 1e-9) continue;
                var onFront = new Vec3(X0 + (p.X - X0) / r, Y0 + (p.Y - Y0) / r, Z);
                if ((onFront - p).Length > 0.5 * cell) continue;
                mesh.Nodes[i] = onFront;
                moved[i] = true;
                count++;
            }

            if (count == 0 || mesh.NodesPerElement < 10) return count;
            foreach (var el in mesh.Elements)
                for (int k = 0; k < 6; k++)
                {
                    int a = el[TetMesh.Edges[k, 0]], b = el[TetMesh.Edges[k, 1]];
                    if (moved[a] || moved[b]) mesh.Nodes[el[4 + k]] = (mesh.Nodes[a] + mesh.Nodes[b]) * 0.5;
                }

            return count;
        }

        /// <summary>
        /// Whether a node lies on the crack's open faces: on the plane, inside the front by more than a chord's bulge (a
        /// mid-edge node of the front's own edges stays joined).
        /// </summary>
        public bool Open(Vec3 p, double cell, double tol)
        {
            if (Math.Abs(p.Z - Z) > tol || p.Y < Y0 - tol) return false;
            double r = Radius(p);
            if (r >= 1) return false;
            var onFront = new Vec3(X0 + (p.X - X0) / Math.Max(r, 1e-12), Y0 + (p.Y - Y0) / Math.Max(r, 1e-12), Z);
            return (onFront - p).Length > 0.12 * cell;
        }

        /// <summary>
        /// J (J/m²) at the front's point φ by the equivalent domain integral over a stretch of front: the virtual extension is
        /// q·N, N the front's growth at the point of the front nearest each node, q falling linearly from 1 within
        /// <paramref name="inner"/> of the front to 0 at <paramref name="outer"/>, times a hat along the front of half-width
        /// <paramref name="window"/> about φ. J is that integral over the hat's area along the front (Shih, Moran and Nakamura
        /// 1986; Li, Shih and Needleman 1985 for the curved front).
        /// </summary>
        public double J(ElasticModel model, double[] u, double phi, double inner, double outer, double window)
        {
            var mesh = model.Mesh;
            int nodes = mesh.Nodes.Count, npe = mesh.NodesPerElement;
            double s0 = ArcAt(phi);
            var qx = new double[nodes];
            var qy = new double[nodes];
            var active = new bool[nodes];
            double reach = outer + window;
            for (int i = 0; i < nodes; i++)
            {
                var p = mesh.Nodes[i];
                if (Math.Abs(p.Z - Z) > outer) continue;
                // a quick bound: far from the ellipse's band, far from the front
                // homothetic ellipses lie at least |r − 1| of the shorter half-axis apart: far from the front, nothing to weigh
                if (Math.Abs(Radius(p) - 1) * Math.Min(A, C) > outer + 1e-12) continue;
                if ((p - At(phi)).Length > reach + outer) continue;
                var (t, _) = Nearest(new Vec3(p.X, p.Y, Z));
                var f = At(t);
                double rho = Math.Sqrt((f.X - p.X) * (f.X - p.X) + (f.Y - p.Y) * (f.Y - p.Y) + (p.Z - Z) * (p.Z - Z));
                double qr = rho <= inner ? 1 : rho >= outer ? 0 : (outer - rho) / (outer - inner);
                double qs = Math.Max(0, 1 - Math.Abs(ArcAt(t) - s0) / window);
                double q = qr * qs;
                if (q <= 0) continue;
                var n = Growth(t);
                qx[i] = q * n.X;
                qy[i] = q * n.Y;
                active[i] = true;
            }

            var shape = new double[npe];
            var g = new double[3 * npe];
            var gradU = new double[9];
            var strain = new double[6];
            var stress = new double[6];
            double sum = 0;
            for (int e = 0; e < mesh.Elements.Count; e++)
            {
                var el = mesh.Elements[e];
                bool any = false;
                for (int k = 0; k < npe && !any; k++) any = active[el[k]];
                if (!any) continue;
                foreach (var (l, w) in ElasticModel.ElementRule)
                {
                    model.ElementGradients(e, l, shape, g);
                    double det = model.ElementFields(e, l, u, gradU, strain, stress);
                    // ∂Q_k/∂x_j for the two in-plane components (Q_z is nothing)
                    var dq = new double[3, 3];
                    for (int k = 0; k < npe; k++)
                    {
                        int nd = el[k];
                        if (!active[nd]) continue;
                        for (int j = 0; j < 3; j++)
                        {
                            dq[0, j] += qx[nd] * g[3 * k + j];
                            dq[1, j] += qy[nd] * g[3 * k + j];
                        }
                    }

                    double sxx = stress[0], syy = stress[1], szz = stress[2], sxy = stress[3], syz = stress[4], szx = stress[5];
                    double wd = 0.5 * (sxx * strain[0] + syy * strain[1] + szz * strain[2] + 2 * (sxy * strain[3] + syz * strain[4] + szx * strain[5]));
                    var s = new[,] { { sxx, sxy, szx }, { sxy, syy, syz }, { szx, syz, szz } };
                    double integrand = 0;
                    for (int j = 0; j < 3; j++)
                        for (int k = 0; k < 2; k++)
                        {
                            if (dq[k, j] == 0) continue;
                            double term = j == k ? -wd : 0;
                            for (int i = 0; i < 3; i++) term += s[i, j] * gradU[3 * i + k];
                            integrand += term * dq[k, j];
                        }

                    sum += integrand * w * Math.Abs(det);
                }
            }

            // the hat's area along the front (cut where the front meets the surface)
            double area = 0;
            const int parts = 2000;
            double len = Length;
            for (int i = 0; i < parts; i++)
            {
                double sm = (i + 0.5) / parts * len;
                area += Math.Max(0, 1 - Math.Abs(sm - s0) / window) * len / parts;
            }

            return area > 0 ? sum / area : double.NaN;
        }

        /// <summary>
        /// Newman and Raju's K_I (1981, NASA TM-83200 eq. 1 to 12) of a semi-elliptical surface crack in a plate of thickness
        /// t and width 2b under remote tension σ, at the parametric angle φ, for a/c ≤ 1: within about 5 % of their finite
        /// element results for a/t ≤ 0.8 (lengths in metres, σ in Pa).
        /// </summary>
        public static double NewmanRaju(double sigma, double a, double c, double t, double b, double phi)
        {
            double ac = a / c, at = a / t;
            if (ac > 1) throw new ArgumentException("Newman–Raju here for a/c ≤ 1.");
            double q = 1 + 1.464 * Math.Pow(ac, 1.65);
            double m1 = 1.13 - 0.09 * ac;
            double m2 = -0.54 + 0.89 / (0.2 + ac);
            double m3 = 0.5 - 1 / (0.65 + ac) + 14 * Math.Pow(1 - ac, 24);
            double s = Math.Sin(phi), co = Math.Cos(phi);
            double g = 1 + (0.1 + 0.35 * at * at) * (1 - s) * (1 - s);
            double fphi = Math.Pow(ac * ac * co * co + s * s, 0.25);
            double fw = Math.Sqrt(1 / Math.Cos(Math.PI * c / (2 * b) * Math.Sqrt(at)));
            double f = (m1 + m2 * at * at + m3 * Math.Pow(at, 4)) * g * fphi * fw;
            return sigma * Math.Sqrt(Math.PI * a / q) * f;
        }
    }
}
