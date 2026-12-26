using System;
using System.Collections.Generic;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>A concentrated force on the part (body frame, metres / newtons).</summary>
    public sealed class PointLoad
    {
        public PointLoad(Vec3 point, Vec3 force, string source = "")
        {
            Point = point;
            Force = force;
            Source = source;
        }

        public Vec3 Point { get; }
        public Vec3 Force { get; }
        public string Source { get; }
    }

    /// <summary>Loads on a part at one instant (body frame).</summary>
    /// <summary>[analysis] A joint's force at its anchor and its moment (part frame, N and N·m).</summary>
    public readonly struct JointLoad
    {
        public JointLoad(Vec3 point, Vec3 force, Vec3 moment)
        {
            Point = point;
            Force = force;
            Moment = moment;
        }

        public Vec3 Point { get; }
        public Vec3 Force { get; }
        public Vec3 Moment { get; }
    }

    public sealed class FemLoadCase
    {
        public double Time { get; set; }
        public List<PointLoad> Loads { get; } = new List<PointLoad>();

        /// <summary>
        /// [part-study] Forces put straight on mesh nodes (N), as they are: a load spread evenly over faces in its consistent
        /// shares (a <see cref="PointLoad"/> is spread again over the surface around its point).
        /// </summary>
        public List<(int Node, Vec3 Force)> NodeLoads { get; } = new List<(int Node, Vec3 Force)>();

        /// <summary>
        /// [analysis] What a joint passes to the part: its force at the anchor and its moment, spread over the part's surface
        /// around the anchor (<see cref="ElasticModel.AddJointLoad"/>), as a weld or a bolted flange spreads it.
        /// </summary>
        public List<JointLoad> Joints { get; } = new List<JointLoad>();

        /// <summary>[hf-render] What presses on the part where it touches something (<see cref="ElasticModel.AddTouch"/>).</summary>
        public List<TouchLoad> Touches { get; } = new List<TouchLoad>();

        /// <summary>Gravity in the body frame (m/s²).</summary>
        public Vec3 Gravity { get; set; }

        /// <summary>Angular velocity of the part (body frame, rad/s) for centrifugal loads.</summary>
        public Vec3 Omega { get; set; }

        /// <summary>[fem-yukler] The part turning about axes of its own frame, held by its supports (<see cref="ElasticModel.AddSpin"/>).</summary>
        public List<SpinLoad> Spins { get; } = new List<SpinLoad>();

        /// <summary>[fem-yukler] The part's spin changing (rad/s², the part's frame): the body force −ρ·α × r about its centre of mass that answers it.</summary>
        public Vec3 AngularAcceleration { get; set; }

        /// <summary>[darbe-yuku] The part swinging in itself (<see cref="SwingLoad"/>).</summary>
        public SwingLoad? Swing { get; set; }

        /// <summary>[fem-yukler] This load at each of several moments, when it has them (loads from a simulation); itself is the first one's.</summary>
        internal List<FemLoadCase> Moments { get; } = new List<FemLoadCase>();

        /// <summary>
        /// Inertia relief: the part is free; the rigid-body acceleration that balances every applied
        /// load is applied as a d'Alembert body force and a statically determinate 3-2-1 support removes
        /// the rigid motion (its reactions are ~0). False = only the user's fixed supports hold the part.
        /// </summary>
        public bool InertiaRelief { get; set; } = true;

        /// <summary>[fem-yukler] The loads this case is made of, each a case of its own (empty when it was not put together from others).</summary>
        internal List<FemLoadCase> Parts { get; } = new List<FemLoadCase>();

        /// <summary>[fem-yukler] Adds another case's loads, each times <paramref name="factor"/>.</summary>
        internal void Include(FemLoadCase other, double factor = 1)
        {
            foreach (var l in other.Loads) Loads.Add(new PointLoad(l.Point, l.Force * factor, l.Source));
            foreach (var (n, force) in other.NodeLoads) NodeLoads.Add((n, force * factor));
            foreach (var j in other.Joints) Joints.Add(new JointLoad(j.Point, j.Force * factor, j.Moment * factor));
            foreach (var t in other.Touches) Touches.Add(t.Times(factor));
            foreach (var s in other.Spins) Spins.Add(new SpinLoad(s.Omega, s.Point, s.Factor * factor));
            Gravity += other.Gravity * factor;
            AngularAcceleration += other.AngularAcceleration * factor;
        }
    }

    /// <summary>Result of one static solve.</summary>
    public sealed class FemSolution
    {
        public double Time { get; set; }

        /// <summary>Nodal displacement (3 per node, m).</summary>
        public double[] Displacement { get; set; } = Array.Empty<double>();

        /// <summary>Nodal stress (6 per node: σxx σyy σzz τxy τyz τzx, Pa), averaged over the elements.</summary>
        public double[] Stress { get; set; } = Array.Empty<double>();

        /// <summary>Nodal von Mises stress (Pa).</summary>
        public double[] VonMises { get; set; } = Array.Empty<double>();

        public double MaxVonMises { get; set; }
        public int MaxVonMisesNode { get; set; }
        public double MaxDisplacement { get; set; }
        public double MinSafetyFactor { get; set; }

        /// <summary>
        /// [katman-dayanimi] With <see cref="ElasticModel.Weak"/> planes: the largest share of what they bear (1: one parts), its node, and each node's
        /// share of what it bears, of its yield or of such a plane's strength, whichever is nearer.
        /// </summary>
        public double Split { get; set; }

        public int SplitNode { get; set; } = -1;
        public double[] Used { get; set; } = Array.Empty<double>();

        /// <summary>[fem-yukler] Each node's yield stress (its weakest material's, at its own temperature; ∞ where nothing touches it).</summary>
        public double[] YieldAt { get; set; } = Array.Empty<double>();

        /// <summary>[katman-dayanimi] The same of its strength, where it has <see cref="ElasticModel.Weak"/> planes.</summary>
        public double[] PartsAt { get; set; } = Array.Empty<double>();

        /// <summary>[gevrek-olcut] What a node's material bears pulled and pressed, where it breaks without flowing (∞ where it flows; empty: it does everywhere).</summary>
        public double[] BreaksAt { get; set; } = Array.Empty<double>();

        public double[] CrushesAt { get; set; } = Array.Empty<double>();

        /// <summary>Rigid-body acceleration balancing the loads (inertia relief), body frame.</summary>
        public Vec3 ReliefAcceleration { get; set; }

        /// <summary>|support reactions| / |applied loads| — ≈0 when inertia relief balanced the part.</summary>
        public double ReactionRatio { get; set; }

        public double TotalLoad { get; set; }
        public SolveReport Solver { get; set; }

        public double DisplacementMagnitude(int node)
        {
            double x = Displacement[3 * node], y = Displacement[3 * node + 1], z = Displacement[3 * node + 2];
            return Math.Sqrt(x * x + y * y + z * z);
        }
    }

    /// <summary>
    /// [analysis] Linear static elasticity on a <see cref="TetMesh"/> (4- or 10-node tetrahedra,
    /// isotropic Hooke material, small strains). Stiffness is assembled once; any number of load
    /// cases are solved with block-Jacobi preconditioned conjugate gradients (warm started).
    /// </summary>
    public sealed partial class ElasticModel
    {
        private static readonly double[][] Gauss4;
        private static readonly double[] Gauss4W;
        private static readonly double[][] Gauss5;
        private static readonly double[] Gauss5W;

        static ElasticModel()
        {
            double a = 0.5854101966249685, b = 0.1381966011250105;
            Gauss4 = new[] { new[] { a, b, b, b }, new[] { b, a, b, b }, new[] { b, b, a, b }, new[] { b, b, b, a } };
            Gauss4W = new[] { 1.0 / 24, 1.0 / 24, 1.0 / 24, 1.0 / 24 };
            double s = 1.0 / 6;
            Gauss5 = new[] { new[] { 0.25, 0.25, 0.25, 0.25 }, new[] { 0.5, s, s, s }, new[] { s, 0.5, s, s }, new[] { s, s, 0.5, s }, new[] { s, s, s, 0.5 } };
            Gauss5W = new[] { -2.0 / 15, 3.0 / 40, 3.0 / 40, 3.0 / 40, 3.0 / 40 };
        }

        private readonly int _npe;
        private double[]? _nodeMass;
        private Vec3[]? _nodeMoment;
        private double[]? _lastU;
        private List<int>? _surfaceList;

        public ElasticModel(TetMesh mesh, StructuralMaterial material)
        {
            Mesh = mesh;
            Material = material;
            _npe = mesh.NodesPerElement;
            Fixed = new bool[mesh.Nodes.Count * 3];
        }

        public TetMesh Mesh { get; }
        public StructuralMaterial Material { get; private set; }

        /// <summary>[katman-dayanimi] The planes the part comes apart along (the mesh's frame): what is read of a solution then says how near they are to it; null: it is as strong every way.</summary>
        public WeakPlanes? Weak { get; set; }
        public SparseMatrix? Stiffness { get; private set; }

        /// <summary>Fixed displacement components (3 per node).</summary>
        public bool[] Fixed { get; }

        /// <summary>
        /// [fem-yer-degistirme] How far each fixed component is taken (m, 3 per node; null: none goes anywhere). The linear solves count it: what it stretches is moved
        /// to the load's side, K·u = f − K·ū over what is free, and ū added to the answer.
        /// </summary>
        public double[]? Moves { get; set; }

        /// <summary>[fem-yer-degistirme] Each component's fixture by its number (3 per node; −1: none), for what each takes (<see cref="Taken"/>).</summary>
        internal int[]? HeldBy { get; set; }

        /// <summary>[fem-yer-degistirme] The force (N) each of <paramref name="count"/> fixtures puts on the part, K·u − f over what it fixes.</summary>
        internal Vec3[] Taken(double[] u, double[] f, int count)
        {
            var ku = new double[u.Length];
            Stiffness!.Multiply(u, ku);
            var sum = new double[3 * count];
            for (int i = 0; i < u.Length; i++)
                if (Fixed[i] && HeldBy![i] is var by && by >= 0) sum[3 * by + i % 3] += ku[i] - f[i];
            return Enumerable.Range(0, count).Select(k => new Vec3(sum[3 * k], sum[3 * k + 1], sum[3 * k + 2])).ToArray();
        }

        public double Mass { get; private set; }
        public Vec3 CenterOfMass { get; private set; }

        /// <summary>Inertia tensor about the centre of mass (row-major 3×3).</summary>
        public double[] Inertia { get; private set; } = new double[9];

        public double Tolerance { get; set; } = 1e-8;

        /// <summary>[fem-yukler] What putting a study's loads on the mesh changed of them (a format and its value).</summary>
        internal List<(string Text, double Value)> LoadNotes { get; } = new List<(string Text, double Value)>();

        /// <summary>
        /// Uniform free thermal strain α·ΔT of the part (temperature above the assembly temperature).
        /// A free part just grows; where it is held it builds thermal stress σ = D(ε − α·ΔT·I).
        /// </summary>
        public double ThermalStrain { get; set; }

        public int DofCount => Mesh.Nodes.Count * 3;

        public void FixNodes(Func<Vec3, bool> where, bool x = true, bool y = true, bool z = true)
        {
            for (int n = 0; n < Mesh.Nodes.Count; n++)
            {
                if (!where(Mesh.Nodes[n])) continue;
                if (x) Fixed[3 * n] = true;
                if (y) Fixed[3 * n + 1] = true;
                if (z) Fixed[3 * n + 2] = true;
            }
        }

        public bool HasUserSupports
        {
            get
            {
                foreach (bool f in Fixed)
                    if (f) return true;
                return false;
            }
        }

        // ================================================================ shape functions

        /// <summary>Shape functions and their derivatives with respect to (ξ, η, ζ) = (L1, L2, L3).</summary>
        internal static void Shape(int order, double[] l, double[] n, double[] dn)
        {
            // dL/dξ for L0..L3
            if (order == 1)
            {
                for (int i = 0; i < 4; i++) n[i] = l[i];
                SetD(dn, 0, -1, -1, -1);
                SetD(dn, 1, 1, 0, 0);
                SetD(dn, 2, 0, 1, 0);
                SetD(dn, 3, 0, 0, 1);
                return;
            }

            for (int i = 0; i < 4; i++)
            {
                n[i] = l[i] * (2 * l[i] - 1);
                double f = 4 * l[i] - 1;
                SetD(dn, i, f * DL(i, 0), f * DL(i, 1), f * DL(i, 2));
            }

            for (int k = 0; k < 6; k++)
            {
                int a = TetMesh.Edges[k, 0], b = TetMesh.Edges[k, 1];
                n[4 + k] = 4 * l[a] * l[b];
                SetD(dn, 4 + k, 4 * (l[a] * DL(b, 0) + l[b] * DL(a, 0)), 4 * (l[a] * DL(b, 1) + l[b] * DL(a, 1)), 4 * (l[a] * DL(b, 2) + l[b] * DL(a, 2)));
            }
        }

        private static double DL(int i, int c) => i == 0 ? -1 : i - 1 == c ? 1 : 0;

        private static void SetD(double[] dn, int i, double a, double b, double c)
        {
            dn[3 * i] = a;
            dn[3 * i + 1] = b;
            dn[3 * i + 2] = c;
        }

        /// <summary>Gradients dN/dx (3 per node) at natural point l; returns det J.</summary>
        private double Gradients(int[] el, double[] l, double[] n, double[] dn, double[] g)
        {
            Shape(Mesh.Order, l, n, dn);
            return Gradients(el, dn, g);
        }

        /// <summary>[carpan-secimi] The shape functions' own derivatives at each of the points: the same for every element, so they are found once.</summary>
        private double[][] ShapesAt(double[][] points)
        {
            var n = new double[10];
            return Array.ConvertAll(points, l =>
            {
                var dn = new double[30];
                Shape(Mesh.Order, l, n, dn);
                return dn;
            });
        }

        /// <summary>An element's own nodes in natural coordinates: its corners, then the middles of its edges.</summary>
        private double[][] OwnNodes()
        {
            var at = new double[_npe][];
            for (int a = 0; a < _npe; a++)
            {
                at[a] = new double[4];
                if (a < 4) at[a][a] = 1;
                else at[a][TetMesh.Edges[a - 4, 0]] = at[a][TetMesh.Edges[a - 4, 1]] = 0.5;
            }

            return at;
        }

        /// <summary>Gradients dN/dx (3 per node) from the shape functions' own derivatives; returns det J.</summary>
        private double Gradients(int[] el, double[] dn, double[] g)
        {
            double j00 = 0, j01 = 0, j02 = 0, j10 = 0, j11 = 0, j12 = 0, j20 = 0, j21 = 0, j22 = 0;
            for (int a = 0; a < _npe; a++)
            {
                var x = Mesh.Nodes[el[a]];
                double d0 = dn[3 * a], d1 = dn[3 * a + 1], d2 = dn[3 * a + 2];
                j00 += x.X * d0;
                j01 += x.X * d1;
                j02 += x.X * d2;
                j10 += x.Y * d0;
                j11 += x.Y * d1;
                j12 += x.Y * d2;
                j20 += x.Z * d0;
                j21 += x.Z * d1;
                j22 += x.Z * d2;
            }

            double det = j00 * (j11 * j22 - j12 * j21) - j01 * (j10 * j22 - j12 * j20) + j02 * (j10 * j21 - j11 * j20);
            double inv = 1 / det;
            // inverse of J
            double i00 = (j11 * j22 - j12 * j21) * inv, i01 = (j02 * j21 - j01 * j22) * inv, i02 = (j01 * j12 - j02 * j11) * inv;
            double i10 = (j12 * j20 - j10 * j22) * inv, i11 = (j00 * j22 - j02 * j20) * inv, i12 = (j02 * j10 - j00 * j12) * inv;
            double i20 = (j10 * j21 - j11 * j20) * inv, i21 = (j01 * j20 - j00 * j21) * inv, i22 = (j00 * j11 - j01 * j10) * inv;
            for (int a = 0; a < _npe; a++)
            {
                double d0 = dn[3 * a], d1 = dn[3 * a + 1], d2 = dn[3 * a + 2];
                // dN/dx_r = Σ_c invJ[c][r] dN/dξ_c
                g[3 * a] = i00 * d0 + i10 * d1 + i20 * d2;
                g[3 * a + 1] = i01 * d0 + i11 * d1 + i21 * d2;
                g[3 * a + 2] = i02 * d0 + i12 * d1 + i22 * d2;
            }

            return det;
        }

        // ================================================================ assembly

        private (int[] RowStart, int[] Columns)? _pattern;

        /// <summary>[carpan-secimi] An empty matrix over the mesh's nodes, each tied to those it shares an element with: one pattern for all the model's matrices.</summary>
        private SparseMatrix Pattern()
        {
            if (_pattern is { } p) return SparseMatrix.Blocks(DofCount, p.RowStart, p.Columns, 3);
            var first = SparseMatrix.FromNodeGraph(Mesh.Nodes.Count, Mesh.Elements, 3);
            _pattern = (first.RowStart, first.Columns);
            return first;
        }

        public void Assemble(CancellationToken cancel = default)
        {
            _mass = new KeptMass();
            var k = Pattern();
            var g = new double[30];
            var ke = new double[_npe * 3 * _npe * 3];
            var rules = ShapesAt(Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } });
            var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            int m3 = _npe * 3;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                if ((e & 1023) == 0) cancel.ThrowIfCancellationRequested();
                var el = Mesh.Elements[e];
                var way = Elastic(e, out _, out double lam, out double mu);   // [fem-isil-gerilme] a layered part: each element its own material; [malzeme-sicaklik] at its temperature
                Array.Clear(ke, 0, ke.Length);
                for (int q = 0; q < rules.Length; q++)
                {
                    double det = Gradients(el, rules[q], g);
                    double w = weights[q] * Math.Abs(det);
                    for (int a = 0; a < _npe; a++)
                    {
                        double ax = g[3 * a], ay = g[3 * a + 1], az = g[3 * a + 2];
                        for (int b = 0; b < _npe; b++)
                        {
                            double bx = g[3 * b], by = g[3 * b + 1], bz = g[3 * b + 2];
                            double dot = mu * (ax * bx + ay * by + az * bz);
                            int r0 = 3 * a * m3 + 3 * b;
                            // K_ab,ij = λ a_i b_j + μ a_j b_i + μ δij (a·b)
                            ke[r0] += w * (lam * ax * bx + mu * ax * bx + dot);
                            ke[r0 + 1] += w * (lam * ax * by + mu * ay * bx);
                            ke[r0 + 2] += w * (lam * ax * bz + mu * az * bx);
                            ke[r0 + m3] += w * (lam * ay * bx + mu * ax * by);
                            ke[r0 + m3 + 1] += w * (lam * ay * by + mu * ay * by + dot);
                            ke[r0 + m3 + 2] += w * (lam * ay * bz + mu * az * by);
                            ke[r0 + 2 * m3] += w * (lam * az * bx + mu * ax * bz);
                            ke[r0 + 2 * m3 + 1] += w * (lam * az * by + mu * ay * bz);
                            ke[r0 + 2 * m3 + 2] += w * (lam * az * bz + mu * az * bz + dot);
                            way?.AddStiffness(ke, r0, m3, w, new Vec3(ax, ay, az), new Vec3(bx, by, bz));
                        }
                    }
                }

                double share = _elementScale != null ? _elementScale[e] : 1;   // [topoloji] Analysis/Fem/ElasticModel.Topology.cs
                for (int a = 0; a < _npe; a++)
                {
                    int row = 3 * el[a], wide = k.RowStart[row + 1] - k.RowStart[row];   // a node's three rows are alike
                    for (int b = 0; b < _npe; b++)
                    {
                        int pos = k.Find(row, 3 * el[b]);
                        int src = 3 * a * m3 + 3 * b;
                        for (int i = 0; i < 3; i++, pos += wide, src += m3)
                        {
                            k.Values[pos] += share * ke[src];
                            k.Values[pos + 1] += share * ke[src + 1];
                            k.Values[pos + 2] += share * ke[src + 2];
                        }
                    }
                }
            }

            Stiffness = k;
            ComputeMassProperties();
        }

        /// <summary>Mass, centre of mass, inertia and the nodal integrals ρ∫N dV and ρ∫N (x−c) dV used for body forces.</summary>
        private void ComputeMassProperties()
        {
            int nn = Mesh.Nodes.Count;
            var nm = new double[nn];
            var nx = new Vec3[nn];
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            // [hf-render] The inertia is summed at the same places as the body forces, so a free part's balance is exact on curved
            // elements too: from straight-sided ones it was a percent off on a round part, and the moment left over stood on the
            // nodes that hold it while it is solved (up to four times the part's own largest stress, at one node of its rim).
            double mass = 0, xx = 0, yy = 0, zz = 0, xy = 0, yz = 0, zx = 0;
            var first = Vec3.Zero;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                double rho = MaterialOf(e).Density;
                for (int q = 0; q < Gauss5.Length; q++)
                {
                    double det = Gradients(el, Gauss5[q], n, dn, g);
                    double w = Gauss5W[q] * Math.Abs(det) * rho;
                    var x = Vec3.Zero;
                    for (int a = 0; a < _npe; a++) x += Mesh.Nodes[el[a]] * n[a];
                    for (int a = 0; a < _npe; a++)
                    {
                        nm[el[a]] += w * n[a];
                        nx[el[a]] += x * (w * n[a]);
                    }

                    mass += w;
                    first += x * w;
                    xx += x.X * x.X * w;
                    yy += x.Y * x.Y * w;
                    zz += x.Z * x.Z * w;
                    xy += x.X * x.Y * w;
                    yz += x.Y * x.Z * w;
                    zx += x.Z * x.X * w;
                }
            }

            var c = mass > 0 ? first / mass : Vec3.Zero;
            for (int i = 0; i < nn; i++) nx[i] -= c * nm[i];
            xx -= mass * c.X * c.X;
            yy -= mass * c.Y * c.Y;
            zz -= mass * c.Z * c.Z;
            xy -= mass * c.X * c.Y;
            yz -= mass * c.Y * c.Z;
            zx -= mass * c.Z * c.X;
            Mass = mass;
            CenterOfMass = c;
            Inertia = new[] { yy + zz, -xy, -zx, -xy, xx + zz, -yz, -zx, -yz, xx + yy };
            _nodeMass = nm;
            _nodeMoment = nx;
        }

        // ================================================================ loads and solve

        private List<int> SurfaceList()
        {
            if (_surfaceList != null) return _surfaceList;
            var list = new List<int>(Mesh.SurfaceNodes);
            list.Sort();
            return _surfaceList = list;
        }

        private double _jointRadius;

        /// <summary>
        /// [analysis] How far round a joint's anchor its load enters the part: half the part's middle width (a 20 mm wide bar's
        /// 10 mm).
        /// </summary>
        public double JointRadius
        {
            get
            {
                if (_jointRadius > 0) return _jointRadius;
                var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
                var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
                foreach (var p in Mesh.Nodes)
                {
                    lo = Vec3.Min(lo, p);
                    hi = Vec3.Max(hi, p);
                }

                var d = new[] { hi.X - lo.X, hi.Y - lo.Y, hi.Z - lo.Z };
                Array.Sort(d);
                return _jointRadius = 0.5 * d[1];
            }
        }

        /// <summary>
        /// [analysis] A joint's force <paramref name="force"/> at <paramref name="point"/> and its moment <paramref name="moment"/>,
        /// spread over the surface round it as a distributing coupling does, falling to nothing <see cref="JointRadius"/> away along
        /// it: the total and the moment are exactly the joint's. A weld's
        /// moment used to reach the part as two forces 10 mm apart at the anchor: a 200 × 20 × 5 mm cantilever read 136 % over
        /// beam theory at its root. [hf-render] An anchor inside the part (a motor's shaft on its axis) reaches to the surface round
        /// it: half a round or square part's width ends at its surface, where the load fell on the few nodes a hair nearer and a
        /// small motor's stress read 2.4 MPa on 1.7 mm elements and 31 on 0.5 mm ones.
        /// </summary>
        public void AddJointLoad(double[] f, Vec3 point, Vec3 force, Vec3 moment)
        {
            if (!AroundJoint(Mesh, point, JointRadius, f, force, moment) && !Round(Mesh, point, JointRadius, f, force, moment))
                throw new InvalidOperationException("Bir eklem yükü parçanın yüzeyine oturmadı.");
        }

        /// <summary>Spreads a point force over the surface nodes within ~1.5 element sizes (linear weights).</summary>
        public void AddPointLoad(double[] f, Vec3 point, Vec3 force)
        {
            var surf = SurfaceList();
            double r = Math.Max(1e-9, 1.5 * Mesh.ElementSize);
            double wsum = 0;
            int nearest = -1;
            double best = double.PositiveInfinity;
            foreach (int n in surf)
            {
                double d = (Mesh.Nodes[n] - point).Length;
                if (d < best)
                {
                    best = d;
                    nearest = n;
                }

                if (d < r) wsum += 1 - d / r;
            }

            if (wsum <= 1e-12)
            {
                if (nearest < 0) return;
                f[3 * nearest] += force.X;
                f[3 * nearest + 1] += force.Y;
                f[3 * nearest + 2] += force.Z;
                return;
            }

            foreach (int n in surf)
            {
                double d = (Mesh.Nodes[n] - point).Length;
                if (d >= r) continue;
                double w = (1 - d / r) / wsum;
                f[3 * n] += force.X * w;
                f[3 * n + 1] += force.Y * w;
                f[3 * n + 2] += force.Z * w;
            }
        }

        /// <summary>
        /// Uniform traction (Pa, vector) on the boundary faces whose centroid satisfies <paramref name="where"/>,
        /// as consistent nodal loads (quadratic faces: mid nodes carry 1/3 of the face force each, corners 0).
        /// Returns the total applied force.
        /// </summary>
        public Vec3 AddTraction(double[] f, Func<Vec3, bool> where, Vec3 traction)
        {
            var total = Vec3.Zero;
            foreach (var s in Mesh.Surface)
            {
                var a = Mesh.Nodes[s[0]];
                var b = Mesh.Nodes[s[1]];
                var c = Mesh.Nodes[s[2]];
                if (!where((a + b + c) / 3)) continue;
                double area = 0.5 * (b - a).Cross(c - a).Length;
                var force = traction * area;
                total += force;
                if (Mesh.Order == 2)
                {
                    for (int k = 3; k < 6; k++)
                    {
                        f[3 * s[k]] += force.X / 3;
                        f[3 * s[k] + 1] += force.Y / 3;
                        f[3 * s[k] + 2] += force.Z / 3;
                    }
                }
                else
                {
                    for (int k = 0; k < 3; k++)
                    {
                        f[3 * s[k]] += force.X / 3;
                        f[3 * s[k] + 1] += force.Y / 3;
                        f[3 * s[k] + 2] += force.Z / 3;
                    }
                }
            }

            return total;
        }

        /// <summary>Uniform body acceleration field a (gravity or d'Alembert): f = ρ∫N a dV.</summary>
        public void AddBodyAcceleration(double[] f, Vec3 a)
        {
            if (_nodeMass == null) throw new InvalidOperationException("Assemble first");
            for (int n = 0; n < _nodeMass.Length; n++)
            {
                f[3 * n] += _nodeMass[n] * a.X;
                f[3 * n + 1] += _nodeMass[n] * a.Y;
                f[3 * n + 2] += _nodeMass[n] * a.Z;
            }
        }

        private Vec3 InertiaTimes(Vec3 v) => new Vec3(
            Inertia[0] * v.X + Inertia[1] * v.Y + Inertia[2] * v.Z,
            Inertia[3] * v.X + Inertia[4] * v.Y + Inertia[5] * v.Z,
            Inertia[6] * v.X + Inertia[7] * v.Y + Inertia[8] * v.Z);

        /// <summary>
        /// [fem-yukler] A case's loads as nodal forces (N, 3 a node) without what the part strains itself with (heat, creep,
        /// bolts): their total and moment about the centre of mass (gravity's left out: it pulls at the centre), and the sum of
        /// their sizes. <paramref name="into"/>: an array of <see cref="DofCount"/> to put them in, whatever it holds.
        /// </summary>
        public double[] Loads(FemLoadCase lc, out Vec3 sumF, out Vec3 sumM, out double totalLoad, double[]? into = null)
        {
            if (_nodeMass == null || _nodeMoment == null) Assemble();
            var f = into ?? new double[DofCount];
            if (into != null) Array.Clear(into, 0, into.Length);
            sumF = Vec3.Zero;
            sumM = Vec3.Zero;
            totalLoad = 0;
            foreach (var l in lc.Loads)
            {
                AddPointLoad(f, l.Point, l.Force);
                sumF += l.Force;
                sumM += (l.Point - CenterOfMass).Cross(l.Force);
                totalLoad += l.Force.Length;
            }

            foreach (var (n, force) in lc.NodeLoads)
            {
                f[3 * n] += force.X;
                f[3 * n + 1] += force.Y;
                f[3 * n + 2] += force.Z;
                sumF += force;
                sumM += (Mesh.Nodes[n] - CenterOfMass).Cross(force);
                totalLoad += force.Length;
            }

            foreach (var j in lc.Joints)
            {
                AddJointLoad(f, j.Point, j.Force, j.Moment);
                sumF += j.Force;
                sumM += (j.Point - CenterOfMass).Cross(j.Force) + j.Moment;
                totalLoad += j.Force.Length;
            }

            foreach (var t in lc.Touches)
            {
                AddTouch(Mesh, t, f);
                foreach (var (p, force, moment) in t.Places)
                {
                    sumF += force;
                    sumM += (p - CenterOfMass).Cross(force) + moment;
                    totalLoad += force.Length;
                }
            }

            foreach (var spin in lc.Spins)
            {
                // about the centre of mass the spin's body force turns the part by −ω × (I·ω) and pushes it by its total
                var push = AddSpin(f, spin, out double size);
                sumF += push;
                sumM -= spin.Omega.Cross(InertiaTimes(spin.Omega)) * spin.Factor;
                totalLoad += size;
            }

            if (lc.AngularAcceleration.LengthSquared > 0)
            {
                var turn = lc.AngularAcceleration;
                for (int n = 0; n < _nodeMoment!.Length; n++)
                {
                    var fn = turn.Cross(_nodeMoment[n]);
                    f[3 * n] -= fn.X;
                    f[3 * n + 1] -= fn.Y;
                    f[3 * n + 2] -= fn.Z;
                    totalLoad += fn.Length;
                }

                sumM -= InertiaTimes(turn);
            }

            if (lc.Swing != null)
            {
                var ma = new double[DofCount];
                Masses().Multiply(lc.Swing.On(Mesh), ma);
                for (int n = 0; n < Mesh.Nodes.Count; n++)
                {
                    var fn = new Vec3(-ma[3 * n], -ma[3 * n + 1], -ma[3 * n + 2]);
                    f[3 * n] += fn.X;
                    f[3 * n + 1] += fn.Y;
                    f[3 * n + 2] += fn.Z;
                    sumF += fn;
                    sumM += (Mesh.Nodes[n] - CenterOfMass).Cross(fn);
                }
            }

            AddBodyAcceleration(f, lc.Gravity);
            totalLoad += Mass * lc.Gravity.Length;
            return f;
        }

        /// <summary>Builds the load vector of a case; with inertia relief also returns the balancing acceleration.</summary>
        public double[] LoadVector(FemLoadCase lc, out Vec3 reliefAccel, out double totalLoad, double[]? into = null)
        {
            if (_nodeMass == null || _nodeMoment == null) Assemble();
            var f = Loads(lc, out var sumF, out var sumM, out totalLoad, into);
            AddThermalLoad(f);   // self-balanced: it never changes the inertia-relief acceleration
            AddInitialStrainLoad(f);   // [sunme] self-balanced too
            AddPrestrainLoad(f);   // [fem-ag-iyilestirme] bolts' preload, self-balanced too
            reliefAccel = Vec3.Zero;
            if (!lc.InertiaRelief) return f;

            // Rigid acceleration: m·a0 = ΣF + m·g ; I·α + ω×(Iω) = ΣM (about the centre of mass).
            var a0 = (sumF + lc.Gravity * Mass) / Math.Max(1e-12, Mass);
            var w = lc.Omega;
            var rhs = sumM - w.Cross(InertiaTimes(w));
            var inv = (double[])Inertia.Clone();
            var alpha = Vec3.Zero;
            if (ConjugateGradient.Invert(inv, 3))
                alpha = new Vec3(inv[0] * rhs.X + inv[1] * rhs.Y + inv[2] * rhs.Z, inv[3] * rhs.X + inv[4] * rhs.Y + inv[5] * rhs.Z, inv[6] * rhs.X + inv[7] * rhs.Y + inv[8] * rhs.Z);
            reliefAccel = a0;
            // d'Alembert body force −ρ(a0 + α×r + ω×(ω×r)), r = x − c.
            for (int n = 0; n < _nodeMass!.Length; n++)   // Assemble() above has made both
            {
                var s = _nodeMoment![n];
                var fn = a0 * _nodeMass[n] + alpha.Cross(s) + w.Cross(w.Cross(s));
                f[3 * n] -= fn.X;
                f[3 * n + 1] -= fn.Y;
                f[3 * n + 2] -= fn.Z;
            }

            return f;
        }

        /// <summary>Statically determinate 3-2-1 support (used with inertia relief when the user fixed nothing).</summary>
        public bool[] ThreeTwoOne()
        {
            var fixedDof = new bool[DofCount];
            int corners = Mesh.Nodes.Count;
            int a = -1;
            double best = double.PositiveInfinity;
            var used = new HashSet<int>();
            foreach (var el in Mesh.Elements)
                for (int i = 0; i < 4; i++)
                    used.Add(el[i]);
            var list = new List<int>(used);
            list.Sort();
            foreach (int n in list)
            {
                double d = (Mesh.Nodes[n] - CenterOfMass).Length;
                if (d < best)
                {
                    best = d;
                    a = n;
                }
            }

            int b = a;
            best = -1;
            foreach (int n in list)
            {
                double d = (Mesh.Nodes[n] - Mesh.Nodes[a]).Length;
                if (d > best)
                {
                    best = d;
                    b = n;
                }
            }

            var ab = (Mesh.Nodes[b] - Mesh.Nodes[a]).Normalized();
            int c = a;
            best = -1;
            foreach (int n in list)
            {
                var v = Mesh.Nodes[n] - Mesh.Nodes[a];
                double d = (v - ab * v.Dot(ab)).Length;
                if (d > best)
                {
                    best = d;
                    c = n;
                }
            }

            fixedDof[3 * a] = fixedDof[3 * a + 1] = fixedDof[3 * a + 2] = true;
            // B: the two directions most perpendicular to AB.
            var comps = new[] { Math.Abs(ab.X), Math.Abs(ab.Y), Math.Abs(ab.Z) };
            int major = comps[0] >= comps[1] && comps[0] >= comps[2] ? 0 : comps[1] >= comps[2] ? 1 : 2;
            for (int i = 0; i < 3; i++)
                if (i != major)
                    fixedDof[3 * b + i] = true;
            // C: the direction closest to the normal of plane ABC.
            var nrm = ab.Cross(Mesh.Nodes[c] - Mesh.Nodes[a]).Normalized();
            var nc = new[] { Math.Abs(nrm.X), Math.Abs(nrm.Y), Math.Abs(nrm.Z) };
            int nmaj = nc[0] >= nc[1] && nc[0] >= nc[2] ? 0 : nc[1] >= nc[2] ? 1 : 2;
            if (c != a && c != b) fixedDof[3 * c + nmaj] = true;
            return fixedDof;
        }

        /// <summary>[r-simulasyon] The next solve starts from zero, not from the last solution (a block of instants on its own).</summary>
        public void ColdStart() => _lastU = null;

        /// <summary>
        /// [r-simulasyon] The stiffness factored now for the held components a load case with (or without) inertia relief uses,
        /// so every solve after is direct — the same answer whatever was solved before it. False when it does not factor (then
        /// the solves go by conjugate gradients, from where the last one ended).
        /// </summary>
        public bool PrepareDirect(bool inertiaRelief, CancellationToken cancel = default, int cores = 0)
        {
            if (Stiffness == null) Assemble(cancel);
            var k = Stiffness!;
            var fixedDof = inertiaRelief && !HasUserSupports ? ThreeTwoOne() : Fixed;
            if (!(ReferenceEquals(_factorOf, k) && Same(_factorFixed, fixedDof)))
            {
                _factor = FactorOf(k, fixedDof, cancel, cores);
                _factorOf = k;
                _factorFixed = (bool[])fixedDof.Clone();
                _seenOf = k;
                _seenFixed = (bool[])fixedDof.Clone();
            }

            return _factor != null;
        }

        /// <summary>[render-serit] The entries <see cref="PrepareDirect"/> will keep (0: it does not factor).</summary>
        internal long FactorSize(bool inertiaRelief) => WayOf(Stiffness!, inertiaRelief && !HasUserSupports ? ThreeTwoOne() : Fixed)?.Entries ?? 0;

        /// <summary>
        /// [hf-render] This assembled and factored model for another thread: the mesh, the stiffness, its factor and what is held
        /// are shared (none of them changes any more), the material's state, the thermal strain and the last solution are its own.
        /// Each of a render's threads used to assemble and factor the same part again.
        /// </summary>
        public ElasticModel Beside()
        {
            var m = (ElasticModel)MemberwiseClone();
            m.Material = Material.Clone();
            m._lastU = null;
            m._factor = _factor?.Beside();
            m._grid = null;
            m._gridOf = null;
            return m;
        }

        public FemSolution Solve(FemLoadCase lc, CancellationToken cancel = default)
        {
            if (Stiffness == null) Assemble(cancel);
            var f = LoadVector(lc, out var relief, out double total);
            bool[] fixedDof;
            if (lc.InertiaRelief && !HasUserSupports) fixedDof = ThreeTwoOne();
            else fixedDof = Fixed;
            var sol = new FemSolution { Displacement = Moved(f, fixedDof, cancel, out var rep), Solver = rep };
            Read(sol, lc, f, fixedDof, relief, total);
            return sol;
        }

        /// <summary>[hf-render] A case's solution from its displacements: the stresses, what its supports take, and a free part's motion as a whole left out.</summary>
        internal void Read(FemSolution sol, FemLoadCase lc, double[] f, bool[] fixedDof, Vec3 relief, double total)
        {
            RecoverStress(sol);
            sol.Time = lc.Time;
            sol.ReliefAcceleration = relief;
            sol.TotalLoad = total;
            sol.ReactionRatio = total > 0 ? Reactions(sol.Displacement, f, fixedDof) / total : 0;
            if (lc.InertiaRelief && !HasUserSupports)
            {
                sol.Displacement = Deformed(sol.Displacement);
                sol.MaxDisplacement = 0;
                for (int n = 0; n < Mesh.Nodes.Count; n++) sol.MaxDisplacement = Math.Max(sol.MaxDisplacement, sol.DisplacementMagnitude(n));
            }
        }

        /// <summary>[cok-izgara] The unknowns from which conjugate gradients go with a multigrid preconditioner (under it building one costs more than it saves).</summary>
        public const int MultigridFrom = 15000;

        // [cok-izgara] the preconditioner for the stiffness and the held components it was last built for (null: it could not be)
        private ElasticMultigrid? _grid;
        private SparseMatrix? _gridOf;
        private bool[]? _gridFixed;

        /// <summary>
        /// [cok-izgara] K·u = f by conjugate gradients from <paramref name="u"/>, a large system's preconditioned by a multigrid
        /// built once for the stiffness and its held components; one it does not bring down goes on as a small one does.
        /// </summary>
        private SolveReport Iterate(SparseMatrix k, double[] f, double[] u, bool[] fixedDof, double tolerance, CancellationToken cancel)
        {
            if (k.Size >= MultigridFrom)
            {
                if (!(ReferenceEquals(_gridOf, k) && Same(_gridFixed, fixedDof)))
                {
                    _grid = ElasticMultigrid.TryBuild(k, Mesh.Nodes, fixedDof, cancel);
                    _gridOf = k;
                    _gridFixed = (bool[])fixedDof.Clone();
                }

                if (_grid != null)
                {
                    var rep = ConjugateGradient.Solve(k, f, u, fixedDof, tolerance, 1000, cancel, _grid);
                    if (rep.Converged) return rep;
                    _grid = null;
                }
            }

            return ConjugateGradient.Solve(k, f, u, fixedDof, tolerance, 0, cancel);
        }

        // [f-render-hiz-2] the stiffness matrix factored for the held components it was last solved with
        private DirectFactor? _factor;

        /// <summary>[genis-carpan] The entries a wide part's factor may take (0: as many as one part alone may): fewer where many parts' are kept at once.</summary>
        internal long MostFactor { get; set; }
        private SparseMatrix? _factorOf, _seenOf;
        private bool[]? _factorFixed, _seenFixed;

        // [carpan-secimi] how matrices of one pattern and what it holds are factored: a load path's tangents are all of the stiffness's own
        private DirectFactor.Way? _way;
        private int[]? _wayOf;
        private bool[]? _wayFixed;

        private DirectFactor.Way? WayOf(SparseMatrix k, bool[] fixedDof)
        {
            if (ReferenceEquals(_wayOf, k.Columns) && Same(_wayFixed, fixedDof)) return _way;
            (_way, _wayOf, _wayFixed) = (DirectFactor.Way.Of(k, Mesh.Nodes, fixedDof, MostFactor), k.Columns, (bool[])fixedDof.Clone());
            return _way;
        }

        /// <summary>[carpan-secimi] A matrix over the mesh's nodes factored for what is held; null when it does not fit or is not positive definite.</summary>
        private DirectFactor? FactorOf(SparseMatrix k, bool[] fixedDof, CancellationToken cancel = default, int cores = 0) => WayOf(k, fixedDof)?.Factor(k, cancel, cores);

        /// <summary>
        /// Solves K·u = f with the given fixed components and recovers stresses. [f-render-hiz-2] The first solve with a
        /// stiffness and its held components goes by conjugate gradients; a second with the same factors K once (a render's
        /// instants, a sweep of loads), and every one after is two triangular sweeps.
        /// </summary>
        public FemSolution Solve(double[] f, bool[] fixedDof, CancellationToken cancel = default)
        {
            var sol = new FemSolution { Displacement = Moved(f, fixedDof, cancel, out var rep), Solver = rep };
            RecoverStress(sol);
            return sol;
        }

        /// <summary>[hf-render] The displacements alone (<see cref="Solve(double[], bool[], CancellationToken)"/> without the stresses).</summary>
        internal double[] Moved(double[] f, bool[] fixedDof, CancellationToken cancel, out SolveReport rep)
        {
            if (Stiffness == null) Assemble(cancel);
            var k = Stiffness!;
            var moves = Moves;
            if (moves != null)
            {
                var stretched = new double[DofCount];
                k.Multiply(moves, stretched);
                f = f.Select((v, i) => v - stretched[i]).ToArray();
            }

            if (!(ReferenceEquals(_factorOf, k) && Same(_factorFixed, fixedDof)))
            {
                _factor = null;
                // a second solve with these factors them; so does a first whose factoring costs less than the conjugate
                // gradients would (a slender part: 61 000 unknowns factored and solved in 1.9 s against 4.3 s of CG)
                var way = WayOf(k, fixedDof);
                if (ReferenceEquals(_seenOf, k) && Same(_seenFixed, fixedDof) || way != null && Pays(way, k))
                {
                    _factor = way?.Factor(k, cancel);
                    _factorOf = k;
                    _factorFixed = (bool[])fixedDof.Clone();
                }

                _seenOf = k;
                _seenFixed = (bool[])fixedDof.Clone();
            }

            var u = _lastU != null && _lastU.Length == DofCount ? (double[])_lastU.Clone() : new double[DofCount];
            if (_factor != null)
            {
                _factor.Solve(f, u);
                rep = new SolveReport(0, Residual(k, f, u, fixedDof), true);
            }
            else rep = Iterate(k, f, u, fixedDof, Tolerance, cancel);
            _lastU = u;
            return moves == null ? u : u.Select((v, i) => v + moves[i]).ToArray();
        }

        /// <summary>
        /// [f-render-hiz-2] Whether factoring K costs less than the conjugate gradients it saves: its multiply–adds against
        /// <see cref="CgIterationsWeighed"/> iterations of about two per nonzero each. A part a few elements thick factors. [genis-carpan] A large one that
        /// is cut up pays wherever it has the room: a rubber cone of 104 000 unknowns factored in 1.2 s, and one solution of it took the conjugate
        /// gradients 5 to 14 s.
        /// </summary>
        private static bool Pays(DirectFactor.Way way, SparseMatrix k) =>
            way.MultiplyAdds < CgIterationsWeighed * 2.0 * k.NonZeros || way.Cuts && k.Size >= MultigridFrom;

        /// <summary>
        /// [f-render-hiz-2] The conjugate-gradient iterations a factorization is weighed against. Measured on a 200 × 20 × 20 mm
        /// bar (61 000 unknowns): CG took 2467 iterations, 1.7 ms each; the factorization 1.35·10¹⁰ multiply–adds (1413 such
        /// iterations' worth, vectorised and in order) took 1.9 s. Thin parts, whose envelope is narrow, are the ones CG
        /// iterates long on.
        /// </summary>
        public const double CgIterationsWeighed = 2000;

        private static bool Same(bool[]? a, bool[] b)
        {
            if (a == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>|f − K·u| / |f| over the free components.</summary>
        private static double Residual(SparseMatrix k, double[] f, double[] u, bool[] fixedDof)
        {
            var ku = new double[u.Length];
            k.Multiply(u, ku);
            double r = 0, b = 0;
            for (int i = 0; i < u.Length; i++)
            {
                if (fixedDof[i]) continue;
                r += (f[i] - ku[i]) * (f[i] - ku[i]);
                b += f[i] * f[i];
            }

            return b > 0 ? Math.Sqrt(r / b) : 0;
        }

        private double Reactions(double[] u, double[] f, bool[] fixedDof)
        {
            var ku = new double[u.Length];
            Stiffness!.Multiply(u, ku);
            double sum = 0;   // [hf-render] their sizes: two that turn the part against each other cancel as vectors
            for (int n = 0; n < u.Length / 3; n++)
            {
                double rx = fixedDof[3 * n] ? ku[3 * n] - f[3 * n] : 0;
                double ry = fixedDof[3 * n + 1] ? ku[3 * n + 1] - f[3 * n + 1] : 0;
                double rz = fixedDof[3 * n + 2] ? ku[3 * n + 2] - f[3 * n + 2] : 0;
                sum += Math.Sqrt(rx * rx + ry * ry + rz * rz);
            }

            return sum;
        }

        /// <summary>
        /// The nodal stresses of any displacement field (3 a node, m): averaged from the elements round each node as a solve
        /// recovers them, with von Mises, its peak and the safety factor (a mode's shape, a superposed response, a field read
        /// back). The model's thermal strain and temperatures count as they do in a solve.
        /// </summary>
        public FemSolution StressOf(double[] displacement)
        {
            if (displacement.Length != DofCount) throw new ArgumentException($"{DofCount} components expected, {displacement.Length} given", nameof(displacement));
            var sol = new FemSolution { Displacement = (double[])displacement.Clone() };
            RecoverStress(sol);
            return sol;
        }

        private void RecoverStress(FemSolution sol)
        {
            int nn = Mesh.Nodes.Count;
            var s = new double[nn * 6];
            var count = new int[nn];
            var g = new double[30];
            var u = sol.Displacement;
            var own = OwnNodes();
            var shapes = ShapesAt(own);
            var yieldAt = new double[nn];
            var partsAt = Weak != null ? new double[nn] : null;   // [katman-dayanimi]
            double[]? breaksAt = null, crushesAt = null;   // [gevrek-olcut]
            var s0 = new double[6];
            for (int i = 0; i < nn; i++) yieldAt[i] = double.PositiveInfinity;
            if (partsAt != null)
                for (int i = 0; i < nn; i++) partsAt[i] = double.PositiveInfinity;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                var way = Elastic(e, out var me, out double lam, out double mu);
                for (int a = 0; a < _npe; a++)
                {
                    Gradients(el, shapes[a], g);
                    double exx = 0, eyy = 0, ezz = 0, gxy = 0, gyz = 0, gzx = 0;
                    for (int b = 0; b < _npe; b++)
                    {
                        int nb = el[b];
                        double ux = u[3 * nb], uy = u[3 * nb + 1], uz = u[3 * nb + 2];
                        double gx = g[3 * b], gy = g[3 * b + 1], gz = g[3 * b + 2];
                        exx += ux * gx;
                        eyy += uy * gy;
                        ezz += uz * gz;
                        gxy += ux * gy + uy * gx;
                        gyz += uy * gz + uz * gy;
                        gzx += uz * gx + ux * gz;
                    }

                    // [fem-isil-gerilme] the free thermal strain where the node is: the part's uniform α·ΔT and its own temperature's
                    double free = ThermalStrain + FreeStrainAt(e, el[a]), tr = lam * (exx + eyy + ezz) - (3 * lam + 2 * mu) * free;
                    int o = el[a] * 6;
                    if (me.Crushes > 0)
                    {
                        (breaksAt ??= Endless(nn))[el[a]] = Math.Min(breaksAt[el[a]], me.Ultimate);
                        (crushesAt ??= Endless(nn))[el[a]] = Math.Min(crushesAt[el[a]], me.Crushes);
                    }
                    else yieldAt[el[a]] = Math.Min(yieldAt[el[a]], me.Yield);
                    if (partsAt != null) partsAt[el[a]] = Math.Min(partsAt[el[a]], me.Ultimate);
                    s[o] += tr + 2 * mu * exx;
                    s[o + 1] += tr + 2 * mu * eyy;
                    s[o + 2] += tr + 2 * mu * ezz;
                    s[o + 3] += mu * gxy;
                    s[o + 4] += mu * gyz;
                    s[o + 5] += mu * gzx;
                    way?.AddStress(exx - free, eyy - free, ezz - free, gxy, gyz, gzx, s, o);
                    Prestress(e, way, lam, mu, s, o);   // [fem-ag-iyilestirme] a bolt's preload strain
                    if (InitialStrain != null)
                    {
                        // [sunme] less what its initial strain carries
                        InitialStress(e, own[a], way, lam, mu, s0);
                        for (int c = 0; c < 6; c++) s[o + c] -= s0[c];
                    }
                    count[el[a]]++;
                }
            }

            var vm = new double[nn];
            if (partsAt != null || breaksAt != null) sol.Used = new double[nn];
            double max = 0, maxU = 0, safety = double.PositiveInfinity;
            int maxNode = 0;
            for (int i = 0; i < nn; i++)
            {
                if (count[i] > 0)
                    for (int k = 0; k < 6; k++)
                        s[i * 6 + k] /= count[i];
                vm[i] = VonMises(s, i);
                if (vm[i] > 0 && count[i] > 0) safety = Math.Min(safety, yieldAt[i] / vm[i]);   // each node against its weakest material
                if (sol.Used.Length > 0 && count[i] > 0)
                {
                    double split = partsAt != null ? Weak!.At(s, 6 * i, partsAt[i], out _) : 0;
                    if (breaksAt != null && !double.IsInfinity(breaksAt[i])) split = Math.Max(split, new Mechanics.BrittleStrength(breaksAt[i], crushesAt![i]).At(s, 6 * i));
                    if (split > sol.Split) (sol.Split, sol.SplitNode) = (split, i);
                    sol.Used[i] = Math.Max(split, vm[i] / yieldAt[i]);
                }
                if (vm[i] > max)
                {
                    max = vm[i];
                    maxNode = i;
                }

                maxU = Math.Max(maxU, sol.DisplacementMagnitude(i));
            }

            sol.Stress = s;
            sol.VonMises = vm;
            sol.YieldAt = yieldAt;
            if (partsAt != null) sol.PartsAt = partsAt;
            if (breaksAt != null) (sol.BreaksAt, sol.CrushesAt) = (breaksAt, crushesAt!);
            sol.MaxVonMises = max;
            sol.MaxVonMisesNode = maxNode;
            sol.MaxDisplacement = maxU;
            if (sol.Split > 0) safety = Math.Min(safety, 1 / sol.Split);
            sol.MinSafetyFactor = max > 0 ? safety : double.PositiveInfinity;
        }

        private static double[] Endless(int count)
        {
            var a = new double[count];
            for (int i = 0; i < count; i++) a[i] = double.PositiveInfinity;
            return a;
        }

        public static double VonMises(double[] s, int node)
        {
            int o = node * 6;
            double sx = s[o], sy = s[o + 1], sz = s[o + 2], txy = s[o + 3], tyz = s[o + 4], tzx = s[o + 5];
            return Math.Sqrt(0.5 * ((sx - sy) * (sx - sy) + (sy - sz) * (sy - sz) + (sz - sx) * (sz - sx)) + 3 * (txy * txy + tyz * tyz + tzx * tzx));
        }

        /// <summary>Displacement interpolated at a point (nearest node).</summary>
        public int NearestNode(Vec3 p)
        {
            int best = -1;
            double bd = double.PositiveInfinity;
            for (int i = 0; i < Mesh.Nodes.Count; i++)
            {
                double d = (Mesh.Nodes[i] - p).LengthSquared;
                if (d < bd)
                {
                    bd = d;
                    best = i;
                }
            }

            return best;
        }
    }
}
