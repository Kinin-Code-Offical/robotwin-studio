using System;
using System.Collections.Generic;
using System.Threading;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[topoloji] How a part's own mesh is optimised (<see cref="ElasticModel.OptimiseTopology"/>).</summary>
    public sealed class TopologyOptions
    {
        /// <summary>The share of the part's volume that is kept (0–1).</summary>
        public double VolumeFraction { get; set; } = 0.4;

        /// <summary>SIMP's penalty p: an element's stiffness E_min + xᵖ·(E₀ − E_min).</summary>
        public double Penalty { get; set; } = 3;

        /// <summary>The density filter's radius (m); 0: 1.5 element sizes.</summary>
        public double FilterRadius { get; set; }

        /// <summary>An empty element's stiffness, as a share of the material's.</summary>
        public double MinStiffness { get; set; } = 1e-3;

        /// <summary>The most a density moves in one update.</summary>
        public double Move { get; set; } = 0.2;

        /// <summary>It stops when no density moves more than this.</summary>
        public double Tolerance { get; set; } = 0.01;

        public int MaxIterations { get; set; } = 150;

        /// <summary>
        /// The filtered densities projected towards 0 and 1 (a smoothed Heaviside step at 0.5, its steepness β doubled from 1
        /// to <see cref="MaxSharpness"/> each time the design settles, at most every 25 iterations): a crisp part, whose
        /// surface carries what its densities did. Off: the filtered densities as they are (grey between solid and empty).
        /// </summary>
        public bool Projection { get; set; } = true;

        public double MaxSharpness { get; set; } = 16;

        /// <summary>Elements kept solid (where it is held and loaded, faces the user keeps); null: none.</summary>
        public bool[]? Solid { get; set; }
    }

    /// <summary>[topoloji] An optimised part's densities.</summary>
    public sealed class TopologyResult
    {
        /// <summary>Each element's density (filtered: the one its stiffness came from).</summary>
        public double[] Density { get; set; } = Array.Empty<double>();

        /// <summary>Each node's density: its elements' by volume (a middle node's, its edge's ends').</summary>
        public double[] NodeDensity { get; set; } = Array.Empty<double>();

        /// <summary>The compliance (fᵀu, J) at each iteration.</summary>
        public List<double> Compliance { get; } = new List<double>();

        public int Iterations { get; set; }

        public bool Converged { get; set; }

        /// <summary>The share of the volume the densities fill.</summary>
        public double VolumeFraction { get; set; }
    }

    /// <summary>
    /// [topoloji] Minimum-compliance topology optimisation on the part's own tetrahedra, as <see cref="Simp3D"/> does it on
    /// a grid: each element of stiffness E_min + x̄ᵖ·(E₀ − E_min), x̄ the density filter's x̃ (cone of radius r over the
    /// elements' middles, weighted by their volumes) projected by a smoothed Heaviside step (Wang, Lazarov and Sigmund
    /// 2011), the compliance's sensitivity −p·x̄ᵖ⁻¹·(E₀ − E_min)·uₑᵀk⁰ₑuₑ taken back through the projection and the
    /// filter, and the optimality-criteria update (move 0.2, the volume held by bisection) until no density moves more
    /// than the tolerance at the projection's full steepness. The volume is the elements' own, so unequal elements count
    /// as they are. The filter alone leaves a grey band a filter radius wide; cut at its middle, the cantilever's part was
    /// 7.4 times as flexible as the whole box, where its densities had said 3.3.
    /// </summary>
    public sealed partial class ElasticModel
    {
        // [topoloji] each element's share of its stiffness while a topology is optimised (null: whole)
        private double[]? _elementScale;

        /// <summary>[topoloji] Optimises the part for the least compliance under <paramref name="loads"/> at the given volume.</summary>
        public TopologyResult OptimiseTopology(FemLoadCase loads, TopologyOptions o, CancellationToken cancel = default, Action<int, double>? progress = null)
        {
            int ne = Mesh.Elements.Count;
            double vf = Math.Max(0.01, Math.Min(1, o.VolumeFraction)), p = o.Penalty, emin = Math.Max(1e-9, Math.Min(0.1, o.MinStiffness));
            var solid = o.Solid ?? new bool[ne];
            var volume = new double[ne];
            var middle = new Vec3[ne];
            double total = 0;
            for (int e = 0; e < ne; e++)
            {
                var el = Mesh.Elements[e];
                volume[e] = Math.Abs(TetMesh.TetVolume(Mesh.Nodes[el[0]], Mesh.Nodes[el[1]], Mesh.Nodes[el[2]], Mesh.Nodes[el[3]]));
                middle[e] = Middle(el);
                total += volume[e];
            }

            double radius = o.FilterRadius > 0 ? o.FilterRadius : 1.5 * Mesh.ElementSize;
            var (near, weight, sum) = Filter(middle, volume, radius);
            var x = new double[ne];
            for (int e = 0; e < ne; e++) x[e] = solid[e] ? 1 : vf;
            var phys = new double[ne];
            var slope = new double[ne];   // dx̄/dx̃
            double beta = o.Projection ? 1 : 0;
            void Physical(double[] from)
            {
                double t0 = Math.Tanh(0.5 * beta), t1 = t0 + Math.Tanh(0.5 * beta);
                for (int e = 0; e < ne; e++)
                {
                    if (solid[e])
                    {
                        phys[e] = 1;
                        slope[e] = 0;
                        continue;
                    }

                    double s = 0;
                    var nb = near[e];
                    var w = weight[e];
                    for (int k = 0; k < nb.Length; k++) s += w[k] * from[nb[k]];
                    double xt = s / sum[e];
                    if (beta <= 0)
                    {
                        phys[e] = xt;
                        slope[e] = 1;
                        continue;
                    }

                    double th = Math.Tanh(beta * (xt - 0.5));
                    phys[e] = (t0 + th) / t1;
                    slope[e] = beta * (1 - th * th) / t1;
                }
            }

            double Filled()
            {
                double v = 0;
                for (int e = 0; e < ne; e++) v += phys[e] * volume[e];
                return v / total;
            }

            var f = LoadVector(loads, out _, out _);
            var result = new TopologyResult();
            var energy = new double[ne];
            var dct = new double[ne];
            var dc = new double[ne];
            var dv = new double[ne];
            var xnew = new double[ne];
            _elementScale = new double[ne];
            try
            {
                int since = 0;
                for (int it = 1; it <= Math.Max(1, o.MaxIterations); it++)
                {
                    cancel.ThrowIfCancellationRequested();
                    Physical(x);
                    for (int e = 0; e < ne; e++) _elementScale[e] = emin + Math.Pow(phys[e], p) * (1 - emin);
                    Stiffness = null;
                    Assemble(cancel);
                    var u = Solve(f, Fixed, cancel).Displacement;
                    double c = 0;
                    for (int i = 0; i < f.Length; i++) c += f[i] * u[i];
                    result.Compliance.Add(c);
                    ElementEnergies(u, energy);
                    for (int e = 0; e < ne; e++) dct[e] = solid[e] ? 0 : -p * Math.Pow(phys[e], p - 1) * (1 - emin) * energy[e] * slope[e];
                    // back through the projection (dx̄/dx̃) and the filter: ∂x̃ₑ/∂xⱼ = Hₑⱼ / Σⱼ Hₑⱼ
                    Array.Clear(dc, 0, ne);
                    Array.Clear(dv, 0, ne);
                    for (int e = 0; e < ne; e++)
                    {
                        if (solid[e]) continue;
                        var nb = near[e];
                        var w = weight[e];
                        for (int k = 0; k < nb.Length; k++)
                        {
                            double h = w[k] / sum[e];
                            dc[nb[k]] += h * dct[e];
                            dv[nb[k]] += h * volume[e] * slope[e];
                        }
                    }

                    // optimality criteria: the multiplier that keeps the volume, by bisection
                    // the move shrinks as the projection steepens: at β 16 a 0.2 step flipped elements across the step and
                    // the compliance chattered every other iteration (±3 %, a 100 mm bar's last fifty iterations)
                    double l1 = 0, l2 = 1e9, move = beta > 4 ? o.Move * 4 / beta : o.Move;
                    double scaleC = 0;
                    for (int e = 0; e < ne; e++) scaleC = Math.Max(scaleC, -dc[e] / Math.Max(1e-30, dv[e]));
                    if (scaleC > 0) l2 = scaleC * 1e3;
                    while ((l2 - l1) / Math.Max(1e-300, l1 + l2) > 1e-4)
                    {
                        double lmid = 0.5 * (l1 + l2);
                        for (int e = 0; e < ne; e++)
                        {
                            if (solid[e])
                            {
                                xnew[e] = 1;
                                continue;
                            }

                            double b = Math.Max(0, -dc[e]) / Math.Max(1e-30, dv[e] * lmid);
                            double v = x[e] * Math.Sqrt(b);
                            xnew[e] = Math.Max(0, Math.Max(x[e] - move, Math.Min(1, Math.Min(x[e] + move, v))));
                        }

                        Physical(xnew);
                        if (Filled() > vf) l1 = lmid;
                        else l2 = lmid;
                    }

                    double change = 0;
                    for (int e = 0; e < ne; e++)
                    {
                        change = Math.Max(change, Math.Abs(xnew[e] - x[e]));
                        x[e] = xnew[e];
                    }

                    result.Iterations = it;
                    progress?.Invoke(it, c);
                    since++;
                    bool settled = change < o.Tolerance;
                    if (beta > 0 && beta < o.MaxSharpness && (settled || since >= 25))
                    {
                        beta = Math.Min(o.MaxSharpness, 2 * beta);   // steeper: the design settles again at it
                        since = 0;
                        continue;
                    }

                    if (settled)
                    {
                        result.Converged = true;
                        break;
                    }
                }
            }
            finally
            {
                _elementScale = null;
                Stiffness = null;
            }

            Physical(x);
            result.Density = (double[])phys.Clone();
            result.VolumeFraction = Filled();
            result.NodeDensity = NodeDensities(phys, volume);
            return result;
        }

        /// <summary>Each element's neighbours within the radius (itself among them), their weights (r − d)·Vⱼ and their sum.</summary>
        private static (int[][] Near, double[][] Weight, double[] Sum) Filter(Vec3[] middle, double[] volume, double radius)
        {
            int ne = middle.Length;
            var cells = new Dictionary<(int, int, int), List<int>>();
            (int, int, int) Cell(Vec3 m) => ((int)Math.Floor(m.X / radius), (int)Math.Floor(m.Y / radius), (int)Math.Floor(m.Z / radius));
            for (int e = 0; e < ne; e++)
            {
                var key = Cell(middle[e]);
                if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
                list.Add(e);
            }

            var near = new int[ne][];
            var weight = new double[ne][];
            var sum = new double[ne];
            var ids = new List<int>();
            var ws = new List<double>();
            for (int e = 0; e < ne; e++)
            {
                ids.Clear();
                ws.Clear();
                var (cx, cy, cz) = Cell(middle[e]);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            if (!cells.TryGetValue((cx + dx, cy + dy, cz + dz), out var list)) continue;
                            foreach (int j in list)
                            {
                                double d = (middle[j] - middle[e]).Length;
                                if (d >= radius) continue;
                                ids.Add(j);
                                ws.Add((radius - d) * volume[j]);
                            }
                        }

                near[e] = ids.ToArray();
                weight[e] = ws.ToArray();
                double s = 0;
                foreach (double w in weight[e]) s += w;
                sum[e] = Math.Max(1e-300, s);
            }

            return (near, weight, sum);
        }

        /// <summary>Each element's uₑᵀk⁰ₑuₑ at its whole stiffness: ∫ (λ·tr(ε)² + 2μ·ε:ε) dV.</summary>
        private void ElementEnergies(double[] u, double[] energy)
        {
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var rules = Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
            var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                var me = MaterialOf(e);
                var way = Weak is { Layers: false } weak ? FibreStiffness.Of(me, weak.Axis) : null;
                double lam = way?.Lame ?? me.Lame, mu = way?.Shear ?? me.ShearModulus, sum = 0;
                var six = way != null ? new double[6] : null;
                for (int q = 0; q < rules.Length; q++)
                {
                    double det = Gradients(el, rules[q], n, dn, g);
                    double exx = 0, eyy = 0, ezz = 0, gxy = 0, gyz = 0, gzx = 0;
                    for (int a = 0; a < _npe; a++)
                    {
                        double ux = u[3 * el[a]], uy = u[3 * el[a] + 1], uz = u[3 * el[a] + 2];
                        double ax = g[3 * a], ay = g[3 * a + 1], az = g[3 * a + 2];
                        exx += ax * ux;
                        eyy += ay * uy;
                        ezz += az * uz;
                        gxy += ay * ux + ax * uy;
                        gyz += az * uy + ay * uz;
                        gzx += ax * uz + az * ux;
                    }

                    double tr = exx + eyy + ezz;
                    double ee = exx * exx + eyy * eyy + ezz * ezz + 0.5 * (gxy * gxy + gyz * gyz + gzx * gzx);
                    double more = 0;
                    if (way != null)
                    {
                        Array.Clear(six!, 0, 6);
                        way.AddStress(exx, eyy, ezz, gxy, gyz, gzx, six!, 0);
                        more = six![0] * exx + six[1] * eyy + six[2] * ezz + six[3] * gxy + six[4] * gyz + six[5] * gzx;
                    }

                    sum += weights[q] * Math.Abs(det) * (lam * tr * tr + 2 * mu * ee + more);
                }

                energy[e] = sum;
            }
        }

        /// <summary>Each node's density: its elements' by volume; a middle node's, its edge's ends'.</summary>
        private double[] NodeDensities(double[] density, double[] volume)
        {
            int nn = Mesh.Nodes.Count;
            var d = new double[nn];
            var w = new double[nn];
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                for (int a = 0; a < 4; a++)
                {
                    d[el[a]] += density[e] * volume[e];
                    w[el[a]] += volume[e];
                }
            }

            for (int i = 0; i < nn; i++)
                if (w[i] > 0) d[i] /= w[i];
            if (Mesh.Order == 2)
                foreach (var el in Mesh.Elements)
                    for (int k = 0; k < 6; k++)
                        d[el[4 + k]] = 0.5 * (d[el[TetMesh.Edges[k, 0]]] + d[el[TetMesh.Edges[k, 1]]]);
            return d;
        }
    }
}
