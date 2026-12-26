using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[fem-ag-iyilestirme] A box of the part (its frame, m) meshed no coarser than <see cref="Size"/>.</summary>
    public sealed class RefineRegion
    {
        public RefineRegion(Vec3 min, Vec3 max, double size)
        {
            Min = min;
            Max = max;
            Size = size;
        }

        public Vec3 Min { get; }
        public Vec3 Max { get; }
        public double Size { get; }
    }

    /// <summary>[fem-ag-iyilestirme] The estimated discretisation error of a solution.</summary>
    public sealed class FemError
    {
        /// <summary>Each element's error in the energy norm, ‖σ* − σh‖ (J^½).</summary>
        public double[] Element { get; set; } = Array.Empty<double>();

        /// <summary>The solution's strain energy norm (J^½).</summary>
        public double Energy { get; set; }

        /// <summary>The relative error η = √(Σe² / (U + Σe²)).</summary>
        public double Relative { get; set; }
    }

    public sealed partial class ElasticModel
    {
        /// <summary>
        /// [fem-ag-iyilestirme] Zienkiewicz–Zhu's estimate: the nodes' averaged (recovered) stress σ* against the elements'
        /// own σh at their Gauss points, in the energy norm ∫(σ* − σh)ᵀ·C·(σ* − σh) dV with the compliance C of each
        /// element's material. Where they differ the mesh is too coarse for the stress there.
        /// </summary>
        public FemError ErrorEstimate(FemSolution sol)
        {
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var rules = Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
            var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            var u = sol.Displacement;
            var err = new double[Mesh.Elements.Count];
            double total = 0, energy = 0;
            var sh = new double[6];
            var ss = new double[6];
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                var way = Elastic(e, out var me, out double lam, out double mu);
                double sum = 0;
                for (int q = 0; q < rules.Length; q++)
                {
                    double w = weights[q] * Math.Abs(Gradients(el, rules[q], n, dn, g));
                    double exx = 0, eyy = 0, ezz = 0, gxy = 0, gyz = 0, gzx = 0, t = 0;
                    Array.Clear(ss, 0, 6);
                    for (int a = 0; a < _npe; a++)
                    {
                        int na = el[a];
                        double ux = u[3 * na], uy = u[3 * na + 1], uz = u[3 * na + 2];
                        double gx = g[3 * a], gy = g[3 * a + 1], gz = g[3 * a + 2];
                        exx += ux * gx;
                        eyy += uy * gy;
                        ezz += uz * gz;
                        gxy += ux * gy + uy * gx;
                        gyz += uy * gz + uz * gy;
                        gzx += uz * gx + ux * gz;
                        if (NodeTemperature != null) t += n[a] * NodeTemperature[na];
                        for (int k = 0; k < 6; k++) ss[k] += n[a] * sol.Stress[na * 6 + k];
                    }

                    double free = ThermalStrain + (NodeTemperature != null ? MaterialOf(e).FreeStrain(ReferenceTemperature, t) : 0);
                    double tr = lam * (exx + eyy + ezz) - (3 * lam + 2 * mu) * free;
                    sh[0] = tr + 2 * mu * exx;
                    sh[1] = tr + 2 * mu * eyy;
                    sh[2] = tr + 2 * mu * ezz;
                    sh[3] = mu * gxy;
                    sh[4] = mu * gyz;
                    sh[5] = mu * gzx;
                    way?.AddStress(exx - free, eyy - free, ezz - free, gxy, gyz, gzx, sh, 0);
                    Prestress(e, way, lam, mu, sh, 0);
                    sum += w * Compliance(me, way, ss[0] - sh[0], ss[1] - sh[1], ss[2] - sh[2], ss[3] - sh[3], ss[4] - sh[4], ss[5] - sh[5]);
                    energy += w * Compliance(me, way, sh[0], sh[1], sh[2], sh[3], sh[4], sh[5]);
                }

                err[e] = Math.Sqrt(Math.Max(0, sum));
                total += Math.Max(0, sum);
            }

            return new FemError { Element = err, Energy = Math.Sqrt(Math.Max(0, energy)), Relative = Math.Sqrt(total / Math.Max(1e-300, energy + total)) };
        }

        /// <summary>σᵀ·C·σ for an isotropic material: ((1 + ν)·Σσii² − ν·(tr σ)²)/E + Στ²/G.</summary>
        private static double Compliance(StructuralMaterial m, FibreStiffness? way, double sxx, double syy, double szz, double txy, double tyz, double tzx)
        {
            if (way != null) return way.Compliance(sxx, syy, szz, txy, tyz, tzx);
            double tr = sxx + syy + szz;
            return ((1 + m.Nu) * (sxx * sxx + syy * syy + szz * szz) - m.Nu * tr * tr) / m.E + (txy * txy + tyz * tyz + tzx * tzx) / m.ShearModulus;
        }
    }

    /// <summary>[fem-ag-iyilestirme] One round of an adaptive solve: its mesh, solution and estimated error.</summary>
    public sealed class AdaptiveRound
    {
        public TetMesh Mesh { get; set; } = null!;
        public ElasticModel Model { get; set; } = null!;
        public FemSolution Solution { get; set; } = null!;
        public FemError Error { get; set; } = null!;
    }

    /// <summary>
    /// [fem-ag-iyilestirme] Meshes, solves, estimates the error and cuts the mesh finer where the error gathers, until the
    /// relative error is under the target or the rounds or cells run out. Each round the elements whose error is past
    /// half the largest are cut to half their size (with a box round each), and the regions so far are kept.
    /// </summary>
    public static class AdaptiveFem
    {
        public static List<AdaptiveRound> Run(Solid solid, double h, Func<TetMesh, (ElasticModel Model, FemSolution Solution)> solve,
            double target = 0.05, int rounds = 4, int maxCells = 400000, IReadOnlyList<RefineRegion>? start = null)
        {
            var regions = new List<RefineRegion>(start ?? Array.Empty<RefineRegion>());
            var list = new List<AdaptiveRound>();
            for (int r = 0; r < rounds; r++)
            {
                var mesh = TetMesh.FromSolid(solid, h, 2, maxCells, regions);
                var (model, sol) = solve(mesh);
                var error = model.ErrorEstimate(sol);
                list.Add(new AdaptiveRound { Mesh = mesh, Model = model, Solution = sol, Error = error });
                if (error.Relative <= target) break;
                double top = error.Element.Max();
                int before = regions.Count;
                for (int e = 0; e < mesh.Elements.Count; e++)
                {
                    if (error.Element[e] < 0.5 * top) continue;
                    var el = mesh.Elements[e];
                    var lo = mesh.Nodes[el[0]];
                    var hi = lo;
                    for (int a = 1; a < 4; a++)
                    {
                        var p = mesh.Nodes[el[a]];
                        lo = new Vec3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z));
                        hi = new Vec3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z));
                    }

                    var size = hi - lo;
                    double edge = Math.Max(size.X, Math.Max(size.Y, size.Z));
                    regions.Add(new RefineRegion(lo - size * 0.5, hi + size * 0.5, edge / 2));
                }

                if (regions.Count == before) break;
            }

            return list;
        }
    }
}
