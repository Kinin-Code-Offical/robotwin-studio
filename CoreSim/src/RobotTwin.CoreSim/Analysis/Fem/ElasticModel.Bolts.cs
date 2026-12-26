using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[fem-ag-iyilestirme] A bolt's preload: its shank's elements, its axis and the force it is tightened to (N).</summary>
    public sealed class BoltPreload
    {
        public BoltPreload(Func<Vec3, bool> shank, Vec3 axis, double force)
        {
            Shank = shank;
            Axis = axis.Normalized();
            Force = force;
        }

        public Func<Vec3, bool> Shank { get; }
        public Vec3 Axis { get; }
        public double Force { get; }

        /// <summary>The shrink strain found to tighten it (negative: it wants to be shorter).</summary>
        public double Strain { get; internal set; }
    }

    /// <summary>
    /// [fem-ag-iyilestirme] Bolt preload as a tightened bolt is: its shank given an initial axial strain ε0·(a⊗a) (it would
    /// be shorter), found so that, with the parts it clamps and the part's own supports and no other load, the shank
    /// carries the preload. External loads then act on the preloaded joint: the bolt takes its share of them by the
    /// joint's own stiffnesses (the joint diagram), as a real bolt does.
    /// </summary>
    public sealed partial class ElasticModel
    {
        private Dictionary<int, (Vec3 Axis, double Strain)>? _prestrain;
        private readonly List<(BoltPreload Bolt, List<int> Elements)> _bolts = new List<(BoltPreload, List<int>)>();

        /// <summary>Adds a bolt; its strain is found by <see cref="TightenBolts"/>.</summary>
        public BoltPreload AddBolt(Func<Vec3, bool> shank, Vec3 axis, double force)
        {
            var bolt = new BoltPreload(shank, axis, force);
            var list = new List<int>();
            for (int e = 0; e < Mesh.Elements.Count; e++)
                if (shank(Middle(Mesh.Elements[e]))) list.Add(e);
            if (list.Count == 0) throw new ArgumentException("no element lies in the bolt's shank");
            _bolts.Add((bolt, list));
            return bolt;
        }

        /// <summary>
        /// Finds every bolt's strain so each carries its preload together (one solve per bolt, then the small system between
        /// them), holding the components in <paramref name="fixedDof"/> (null: the model's own supports).
        /// </summary>
        public void TightenBolts(bool[]? fixedDof = null)
        {
            int n = _bolts.Count;
            if (n == 0) return;
            if (Stiffness == null) Assemble();
            var held = fixedDof ?? Fixed;
            var force = new double[n, n];
            for (int i = 0; i < n; i++)
            {
                _prestrain = new Dictionary<int, (Vec3, double)>();
                foreach (int e in _bolts[i].Elements) _prestrain[e] = (_bolts[i].Bolt.Axis, 1e-3);
                var f = new double[DofCount];
                AddPrestrainLoad(f);
                var sol = Solve(f, held);
                for (int j = 0; j < n; j++) force[j, i] = AxialForce(sol, _bolts[j].Bolt, _bolts[j].Elements) / 1e-3;
            }

            var a = new double[n * n];
            var b = new double[n];
            for (int j = 0; j < n; j++)
            {
                b[j] = _bolts[j].Bolt.Force;
                for (int i = 0; i < n; i++) a[j * n + i] = force[j, i];
            }

            if (!Numerics.Dense.Solve(a, b, n)) throw new InvalidOperationException("the bolts cannot be tightened (a bolt clamps nothing)");
            _prestrain = new Dictionary<int, (Vec3, double)>();
            for (int i = 0; i < n; i++)
            {
                _bolts[i].Bolt.Strain = b[i];
                foreach (int e in _bolts[i].Elements) _prestrain[e] = (_bolts[i].Bolt.Axis, b[i]);
            }
        }

        /// <summary>The force along a bolt's axis in a solution (N): its shank's mean axial stress × its volume ÷ its length.</summary>
        public double BoltForce(FemSolution sol, BoltPreload bolt)
        {
            foreach (var (b, elements) in _bolts)
                if (ReferenceEquals(b, bolt)) return AxialForce(sol, b, elements);
            throw new ArgumentException("not one of this model's bolts");
        }

        private double AxialForce(FemSolution sol, BoltPreload bolt, List<int> elements)
        {
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var centre = new[] { 0.25, 0.25, 0.25, 0.25 };
            var a = bolt.Axis;
            double sum = 0, lo = double.MaxValue, hi = double.MinValue;
            var c6 = new double[6];
            foreach (int e in elements)
            {
                var el = Mesh.Elements[e];
                var way = Elastic(e, out _, out double lam, out double mu);
                double det = Gradients(el, centre, n, dn, g);
                double exx = 0, eyy = 0, ezz = 0, gxy = 0, gyz = 0, gzx = 0;
                for (int k = 0; k < _npe; k++)
                {
                    int nk = el[k];
                    double ux = sol.Displacement[3 * nk], uy = sol.Displacement[3 * nk + 1], uz = sol.Displacement[3 * nk + 2];
                    double gx = g[3 * k], gy = g[3 * k + 1], gz = g[3 * k + 2];
                    exx += ux * gx;
                    eyy += uy * gy;
                    ezz += uz * gz;
                    gxy += ux * gy + uy * gx;
                    gyz += uy * gz + uz * gy;
                    gzx += uz * gx + ux * gz;
                }

                double tr = lam * (exx + eyy + ezz);
                c6[0] = tr + 2 * mu * exx;
                c6[1] = tr + 2 * mu * eyy;
                c6[2] = tr + 2 * mu * ezz;
                c6[3] = mu * gxy;
                c6[4] = mu * gyz;
                c6[5] = mu * gzx;
                way?.AddStress(exx, eyy, ezz, gxy, gyz, gzx, c6, 0);
                Prestress(e, way, lam, mu, c6, 0);
                double along = a.X * (c6[0] * a.X + c6[3] * a.Y + c6[5] * a.Z) + a.Y * (c6[3] * a.X + c6[1] * a.Y + c6[4] * a.Z) + a.Z * (c6[5] * a.X + c6[4] * a.Y + c6[2] * a.Z);
                sum += along * Math.Abs(det) / 6;
                for (int k = 0; k < 4; k++)
                {
                    double t = Mesh.Nodes[el[k]].Dot(a);
                    lo = Math.Min(lo, t);
                    hi = Math.Max(hi, t);
                }
            }

            return sum / Math.Max(1e-12, hi - lo);
        }

        /// <summary>
        /// The loads of the part's own initial strains into a load vector built by hand (the thermal strain and the bolts'
        /// preload; <see cref="Solve(FemLoadCase, System.Threading.CancellationToken)"/> adds them itself).
        /// </summary>
        public void AddInitialStrainLoads(double[] f)
        {
            AddThermalLoad(f);
            AddPrestrainLoad(f);
        }

        /// <summary>Takes an element's initial strain's stress D·ε0·(a⊗a) = ε0·(λ·I + 2μ·a⊗a) off a stress (six components from <paramref name="at"/>).</summary>
        private void Prestress(int e, FibreStiffness? way, double lam, double mu, double[] s, int at)
        {
            if (_prestrain == null || !_prestrain.TryGetValue(e, out var p)) return;
            var a = p.Axis;
            double k = p.Strain;
            s[at] -= k * (lam + 2 * mu * a.X * a.X);
            s[at + 1] -= k * (lam + 2 * mu * a.Y * a.Y);
            s[at + 2] -= k * (lam + 2 * mu * a.Z * a.Z);
            s[at + 3] -= k * 2 * mu * a.X * a.Y;
            s[at + 4] -= k * 2 * mu * a.Y * a.Z;
            s[at + 5] -= k * 2 * mu * a.Z * a.X;
            way?.AddStress(-k * a.X * a.X, -k * a.Y * a.Y, -k * a.Z * a.Z, -2 * k * a.X * a.Y, -2 * k * a.Y * a.Z, -2 * k * a.Z * a.X, s, at);
        }

        /// <summary>Equivalent nodal loads of the initial strains: ∫Bᵀ·D·ε0·(a⊗a) dV = ε0·∫(λ·∇N + 2μ·a·(a·∇N)) dV.</summary>
        private void AddPrestrainLoad(double[] f)
        {
            if (_prestrain == null || _prestrain.Count == 0) return;
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var rules = Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
            var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            var more = new double[6];
            foreach (var (e, p) in _prestrain)
            {
                var el = Mesh.Elements[e];
                var way = Elastic(e, out _, out double lam, out double mu);
                var a = p.Axis;
                for (int q = 0; q < rules.Length; q++)
                {
                    double w = weights[q] * Math.Abs(Gradients(el, rules[q], n, dn, g)) * p.Strain;
                    for (int k = 0; k < _npe; k++)
                    {
                        var grad = new Vec3(g[3 * k], g[3 * k + 1], g[3 * k + 2]);
                        var load = grad * lam + a * (2 * mu * a.Dot(grad));
                        if (way != null)
                        {
                            Array.Clear(more, 0, 6);
                            way.AddStress(a.X * a.X, a.Y * a.Y, a.Z * a.Z, 2 * a.X * a.Y, 2 * a.Y * a.Z, 2 * a.Z * a.X, more, 0);
                            load += new Vec3(more[0] * grad.X + more[3] * grad.Y + more[5] * grad.Z, more[3] * grad.X + more[1] * grad.Y + more[4] * grad.Z, more[5] * grad.X + more[4] * grad.Y + more[2] * grad.Z);
                        }

                        int o = 3 * el[k];
                        f[o] += w * load.X;
                        f[o + 1] += w * load.Y;
                        f[o + 2] += w * load.Z;
                    }
                }
            }
        }
    }
}
