using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[fem-isil-gerilme] How heat leaves or enters a part in a steady conduction solve.</summary>
    public sealed class ThermalBoundary
    {
        /// <summary>A node's held temperature (°C), null where it is free.</summary>
        public Func<Vec3, double?>? Held { get; set; }

        /// <summary>Film coefficient to the surroundings h (W/m²·K); 0: no convection.</summary>
        public double Film { get; set; }

        /// <summary>The surroundings' temperature (°C).</summary>
        public double Ambient { get; set; } = 20;

        /// <summary>Which surface faces the film acts on (their middle); null: every face.</summary>
        public Func<Vec3, bool>? FilmOn { get; set; }

        /// <summary>Heat flux into the part through faces (W/m², by the face's middle).</summary>
        public List<(Func<Vec3, bool> Where, double WattsPerM2)> Fluxes { get; } = new List<(Func<Vec3, bool>, double)>();
    }

    /// <summary>[fem-isil-gerilme] One material's layer of a part and the stress in it (Pa, at the elements' middles).</summary>
    public sealed class LayerStress
    {
        public string Material { get; set; } = "";
        public int Elements { get; set; }
        public double Volume { get; set; }

        /// <summary>The stress along the report's axis: its least, greatest and volume mean.</summary>
        public double MinAxial { get; set; }
        public double MaxAxial { get; set; }
        public double MeanAxial { get; set; }

        public double MaxVonMises { get; set; }
        public double SafetyFactor { get; set; }
    }

    /// <summary>
    /// [fem-isil-gerilme] Thermal stress from a temperature field. Each node has a temperature (the world's heat field, or
    /// this part's own steady conduction <see cref="SolveTemperature"/>); at a Gauss point the free thermal strain is
    /// α·(T − T_ref)·I of the element's own material, its equivalent nodal loads ∫Bᵀ·D·ε_th dV, and the stress
    /// D·(ε − ε_th). Elements may each have their material (a bimetal strip, a layered board), and the stress is
    /// reported layer by layer.
    /// </summary>
    public sealed partial class ElasticModel
    {
        private StructuralMaterial[]? _elementMaterials;

        /// <summary>Each element's material (null entries, or none: <see cref="Material"/>). Set before assembling.</summary>
        public StructuralMaterial[]? ElementMaterials
        {
            get => _elementMaterials;
            set
            {
                _elementMaterials = value;
                Stiffness = null;   // assembled again with them
            }
        }

        public StructuralMaterial MaterialOf(int element) =>
            _elementMaterials != null && element < _elementMaterials.Length && _elementMaterials[element] is { } m ? m : Material;

        /// <summary>Gives each element the material where its middle is.</summary>
        public void SetMaterials(Func<Vec3, StructuralMaterial> at)
        {
            var list = new StructuralMaterial[Mesh.Elements.Count];
            for (int e = 0; e < list.Length; e++) list[e] = at(Middle(Mesh.Elements[e]));
            ElementMaterials = list;
        }

        private double[]? _nodeTemperature;
        private StructuralMaterial[]? _hot;

        /// <summary>
        /// Each node's temperature (°C); null: the part is at <see cref="ReferenceTemperature"/> (bar <see cref="ThermalStrain"/>).
        /// [malzeme-sicaklik] Each element then has its material's properties at its own temperature (assembled again).
        /// </summary>
        public double[]? NodeTemperature
        {
            get => _nodeTemperature;
            set
            {
                _nodeTemperature = value;
                _hot = null;
                Stiffness = null;
            }
        }

        /// <summary>[malzeme-sicaklik] An element's material at its mean temperature (its own when the part has no temperatures).</summary>
        private StructuralMaterial Effective(int e)
        {
            if (_nodeTemperature == null) return MaterialOf(e);
            _hot ??= new StructuralMaterial[Mesh.Elements.Count];
            return _hot[e] ??= MaterialOf(e).AtTemperature(MeanTemperature(e, _nodeTemperature));
        }

        /// <summary>[lif-esnekligi] An element's elasticity: its material, λ and μ, and what its fibres add (null for one as stiff every way).</summary>
        private FibreStiffness? Elastic(int e, out StructuralMaterial m, out double lam, out double mu)
        {
            m = Effective(e);
            var way = Weak is { Layers: false } weak ? FibreStiffness.Of(m, weak.Axis) : null;
            (lam, mu) = way != null ? (way.Lame, way.Shear) : (m.Lame, m.ShearModulus);
            return way;
        }

        private double MeanTemperature(int e, double[] t)
        {
            var el = Mesh.Elements[e];
            double sum = 0;
            for (int a = 0; a < 4; a++) sum += t[el[a]];
            return sum / 4;
        }

        /// <summary>The temperature the part has no thermal strain at (°C): where it was made or assembled.</summary>
        public double ReferenceTemperature { get; set; } = 20;

        /// <summary>Samples a temperature field at the nodes (the world's heat field, a formula).</summary>
        public void SetTemperature(Func<Vec3, double> at)
        {
            var t = new double[Mesh.Nodes.Count];
            for (int i = 0; i < t.Length; i++) t[i] = at(Mesh.Nodes[i]);
            NodeTemperature = t;
        }

        /// <summary>An element's free thermal strain at a node, ∫α dT from the reference, beyond the part's uniform <see cref="ThermalStrain"/>.</summary>
        private double FreeStrainAt(int e, int node) =>
            _nodeTemperature == null ? 0 : MaterialOf(e).FreeStrain(ReferenceTemperature, _nodeTemperature[node]);

        private Vec3 Middle(int[] el) => (Mesh.Nodes[el[0]] + Mesh.Nodes[el[1]] + Mesh.Nodes[el[2]] + Mesh.Nodes[el[3]]) / 4;

        /// <summary>Equivalent nodal loads of the thermal strain: ∫ Bᵀ·D·ε_th dV = (3λ+2μ)·∫ ε_th·∇N dV, element by element.</summary>
        private void AddThermalLoad(double[] f)
        {
            if (ThermalStrain == 0 && NodeTemperature == null) return;
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            // a temperature varying across the element (quadratic on T10) times ∇N: degree 3, the five-point rule
            var rules = NodeTemperature != null ? Gauss5 : Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
            var weights = NodeTemperature != null ? Gauss5W : Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                var way = Elastic(e, out _, out double lam, out double mu);
                double k = 3 * lam + 2 * mu;
                for (int q = 0; q < rules.Length; q++)
                {
                    double det = Gradients(el, rules[q], n, dn, g);
                    double strain = ThermalStrain;
                    if (NodeTemperature != null)
                    {
                        double t = 0;
                        for (int a = 0; a < _npe; a++) t += n[a] * NodeTemperature[el[a]];
                        strain += MaterialOf(e).FreeStrain(ReferenceTemperature, t);
                    }

                    double w = weights[q] * Math.Abs(det) * k * strain;
                    for (int a = 0; a < _npe; a++)
                    {
                        int o = 3 * el[a];
                        f[o] += w * g[3 * a];
                        f[o + 1] += w * g[3 * a + 1];
                        f[o + 2] += w * g[3 * a + 2];
                        if (way == null) continue;
                        var more = way.FreeLoad(new Vec3(g[3 * a], g[3 * a + 1], g[3 * a + 2])) * (w / k);
                        f[o] += more.X;
                        f[o + 1] += more.Y;
                        f[o + 2] += more.Z;
                    }
                }
            }
        }

        // the 7-point rule on a triangle (degree 5, Dunavant): area coordinates and weights
        // the seven points' places and weights in full: their ten digits left a load 2·10⁻¹⁰ off its total
        private static readonly double Root15 = Math.Sqrt(15), NearSide = (6 + Root15) / 21, NearCorner = (6 - Root15) / 21, SideW = (155 + Root15) / 1200, CornerW = (155 - Root15) / 1200;

        private static readonly double[][] Tri7 =
        {
            new[] { 1.0 / 3, 1.0 / 3, 1.0 / 3 },
            new[] { 1 - 2 * NearSide, NearSide, NearSide }, new[] { NearSide, 1 - 2 * NearSide, NearSide }, new[] { NearSide, NearSide, 1 - 2 * NearSide },
            new[] { 1 - 2 * NearCorner, NearCorner, NearCorner }, new[] { NearCorner, 1 - 2 * NearCorner, NearCorner }, new[] { NearCorner, NearCorner, 1 - 2 * NearCorner }
        };

        private static readonly double[] Tri7W = { 0.225, SideW, SideW, SideW, CornerW, CornerW, CornerW };

        /// <summary>A surface face's shape functions at area coordinates l (a, b, c, ab, bc, ca; the linear three when it has no mid nodes).</summary>
        private static int FaceShape(int[] face, double[] l, double[] n)
        {
            if (face.Length < 6 || face[3] < 0)
            {
                n[0] = l[0];
                n[1] = l[1];
                n[2] = l[2];
                return 3;
            }

            n[0] = l[0] * (2 * l[0] - 1);
            n[1] = l[1] * (2 * l[1] - 1);
            n[2] = l[2] * (2 * l[2] - 1);
            n[3] = 4 * l[0] * l[1];
            n[4] = 4 * l[1] * l[2];
            n[5] = 4 * l[2] * l[0];
            return 6;
        }

        /// <summary>
        /// The part's steady temperature: k·∇²T = 0 inside (each element its material's k), held temperatures, a film
        /// h·(T − T∞) and fluxes on the surface; the same mesh and shape functions as the stress. Sets
        /// <see cref="NodeTemperature"/> and returns it.
        /// </summary>
        public double[] SolveTemperature(ThermalBoundary boundary)
        {
            // [malzeme-sicaklik] k(T): solved again with each element's k at the last solve's temperature until it settles
            bool varies = false;
            for (int e = 0; e < Mesh.Elements.Count && !varies; e++) varies = MaterialOf(e).ConductivityCurve != null;
            double[]? last = null;
            double[] t = Array.Empty<double>();
            for (int pass = 0; pass < (varies ? 40 : 1); pass++)
            {
                t = SolveTemperatureOnce(boundary, last);
                if (last != null)
                {
                    double change = 0, span = 1e-9;
                    for (int i = 0; i < t.Length; i++)
                    {
                        change = Math.Max(change, Math.Abs(t[i] - last[i]));
                        span = Math.Max(span, Math.Abs(t[i] - t[0]));
                    }

                    if (change < 1e-9 * span + 1e-12) break;
                }

                last = t;
            }

            NodeTemperature = t;
            return t;
        }

        private double[] SolveTemperatureOnce(ThermalBoundary boundary, double[]? previous)
        {
            int nn = Mesh.Nodes.Count;
            var k = SparseMatrix.FromNodeGraph(nn, Mesh.Elements, 1);
            var b = new double[nn];
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var rules = Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
            var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                double c = previous == null ? MaterialOf(e).Conductivity : MaterialOf(e).ConductivityAt(MeanTemperature(e, previous));
                for (int q = 0; q < rules.Length; q++)
                {
                    double w = weights[q] * Math.Abs(Gradients(el, rules[q], n, dn, g)) * c;
                    for (int a = 0; a < _npe; a++)
                    for (int bb = 0; bb < _npe; bb++)
                        k.Values[k.Find(el[a], el[bb])] += w * (g[3 * a] * g[3 * bb] + g[3 * a + 1] * g[3 * bb + 1] + g[3 * a + 2] * g[3 * bb + 2]);
                }
            }

            // film and fluxes over the surface faces
            var fn = new double[6];
            foreach (var face in Mesh.Surface)
            {
                Vec3 pa = Mesh.Nodes[face[0]], pb = Mesh.Nodes[face[1]], pc = Mesh.Nodes[face[2]];
                double area = (pb - pa).Cross(pc - pa).Length / 2;
                var mid = (pa + pb + pc) / 3;
                double h = boundary.Film > 0 && (boundary.FilmOn == null || boundary.FilmOn(mid)) ? boundary.Film : 0;
                double flux = 0;
                foreach (var (where, watts) in boundary.Fluxes)
                    if (where(mid)) flux += watts;
                if (h == 0 && flux == 0) continue;
                for (int q = 0; q < Tri7.Length; q++)
                {
                    int cnt = FaceShape(face, Tri7[q], fn);
                    double w = Tri7W[q] * area;
                    for (int a = 0; a < cnt; a++)
                    {
                        b[face[a]] += w * fn[a] * (h * boundary.Ambient + flux);
                        if (h == 0) continue;
                        for (int bb = 0; bb < cnt; bb++) k.Values[k.Find(face[a], face[bb])] += w * h * fn[a] * fn[bb];
                    }
                }
            }

            // held nodes: the unknown is the departure from the held values (zero there)
            var held = new bool[nn];
            var lift = new double[nn];
            bool any = false;
            if (boundary.Held != null)
                for (int i = 0; i < nn; i++)
                    if (boundary.Held(Mesh.Nodes[i]) is double t)
                    {
                        held[i] = true;
                        lift[i] = t;
                        any = true;
                    }

            if (any)
            {
                var kl = new double[nn];
                k.Multiply(lift, kl);
                for (int i = 0; i < nn; i++) b[i] -= kl[i];
            }

            var x = new double[nn];
            ConjugateGradient.Solve(k, b, x, any ? held : null, 1e-12);
            for (int i = 0; i < nn; i++) x[i] = held[i] ? lift[i] : x[i] + lift[i];
            return x;
        }

        /// <summary>
        /// The stress in each material's layer, at the elements' middles: along <paramref name="axis"/> (a strip's length)
        /// its least, greatest and volume mean, and the greatest von Mises with its safety factor against that material.
        /// </summary>
        public List<LayerStress> Layers(FemSolution sol, Vec3 axis)
        {
            axis = axis.Normalized();
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var centre = new[] { 0.25, 0.25, 0.25, 0.25 };
            var layers = new Dictionary<StructuralMaterial, LayerStress>();
            var sums = new Dictionary<StructuralMaterial, double>();
            var u = sol.Displacement;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                var way = Elastic(e, out var me, out double lam, out double mu);
                double det = Gradients(el, centre, n, dn, g);
                double exx = 0, eyy = 0, ezz = 0, gxy = 0, gyz = 0, gzx = 0, t = 0;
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
                }

                double free = ThermalStrain + (NodeTemperature != null ? MaterialOf(e).FreeStrain(ReferenceTemperature, t) : 0);
                double tr = lam * (exx + eyy + ezz) - (3 * lam + 2 * mu) * free;
                double sxx = tr + 2 * mu * exx, syy = tr + 2 * mu * eyy, szz = tr + 2 * mu * ezz, txy = mu * gxy, tyz = mu * gyz, tzx = mu * gzx;
                if (way != null || (_prestrain != null && _prestrain.ContainsKey(e)))
                {
                    var c6 = new[] { sxx, syy, szz, txy, tyz, tzx };
                    way?.AddStress(exx - free, eyy - free, ezz - free, gxy, gyz, gzx, c6, 0);
                    Prestress(e, way, lam, mu, c6, 0);
                    (sxx, syy, szz, txy, tyz, tzx) = (c6[0], c6[1], c6[2], c6[3], c6[4], c6[5]);
                }
                double along = axis.X * (sxx * axis.X + txy * axis.Y + tzx * axis.Z)
                             + axis.Y * (txy * axis.X + syy * axis.Y + tyz * axis.Z)
                             + axis.Z * (tzx * axis.X + tyz * axis.Y + szz * axis.Z);
                double vm = Math.Sqrt(0.5 * ((sxx - syy) * (sxx - syy) + (syy - szz) * (syy - szz) + (szz - sxx) * (szz - sxx)) + 3 * (txy * txy + tyz * tyz + tzx * tzx));
                double v = Math.Abs(det) / 6;
                var key = MaterialOf(e);
                if (!layers.TryGetValue(key, out var layer))
                {
                    layer = new LayerStress { Material = key.Name, MinAxial = double.PositiveInfinity, MaxAxial = double.NegativeInfinity, SafetyFactor = double.PositiveInfinity };
                    layers[key] = layer;
                    sums[key] = 0;
                }

                layer.Elements++;
                layer.Volume += v;
                layer.MinAxial = Math.Min(layer.MinAxial, along);
                layer.MaxAxial = Math.Max(layer.MaxAxial, along);
                layer.MaxVonMises = Math.Max(layer.MaxVonMises, vm);
                if (vm > 0) layer.SafetyFactor = Math.Min(layer.SafetyFactor, me.Yield / vm);   // against its strength at its own temperature
                sums[key] += along * v;
            }

            foreach (var (m, layer) in layers) layer.MeanAxial = layer.Volume > 0 ? sums[m] / layer.Volume : 0;

            return layers.Values.ToList();
        }
    }
}
