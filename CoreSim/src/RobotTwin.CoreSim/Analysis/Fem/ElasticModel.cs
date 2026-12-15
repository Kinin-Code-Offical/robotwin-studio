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

        /// <summary>Gravity in the body frame (m/s²).</summary>
        public Vec3 Gravity { get; set; }

        /// <summary>Angular velocity of the part (body frame, rad/s) for centrifugal loads.</summary>
        public Vec3 Omega { get; set; }

        /// <summary>[fem-yukler] The part turning about axes of its own frame, held by its supports (<see cref="ElasticModel.AddSpin"/>).</summary>
        public List<SpinLoad> Spins { get; } = new List<SpinLoad>();

        /// <summary>[fem-yukler] The part's spin changing (rad/s², the part's frame): the body force −ρ·α × r about its centre of mass that answers it.</summary>
        public Vec3 AngularAcceleration { get; set; }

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

        /// <summary>[fem-yukler] Each node's yield stress (its weakest material's, at its own temperature; ∞ where nothing touches it).</summary>
        public double[] YieldAt { get; set; } = Array.Empty<double>();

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
        public SparseMatrix? Stiffness { get; private set; }

        /// <summary>Fixed displacement components (3 per node).</summary>
        public bool[] Fixed { get; }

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

        public void Assemble(CancellationToken cancel = default)
        {
            var k = SparseMatrix.FromNodeGraph(Mesh.Nodes.Count, Mesh.Elements, 3);
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var ke = new double[_npe * 3 * _npe * 3];
            var rules = Mesh.Order == 2 ? Gauss4 : new[] { new[] { 0.25, 0.25, 0.25, 0.25 } };
            var weights = Mesh.Order == 2 ? Gauss4W : new[] { 1.0 / 6 };
            int m3 = _npe * 3;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                if ((e & 1023) == 0) cancel.ThrowIfCancellationRequested();
                var el = Mesh.Elements[e];
                var me = Effective(e);   // [fem-isil-gerilme] a layered part: each element its own material; [malzeme-sicaklik] at its temperature
                double lam = me.Lame, mu = me.ShearModulus;
                Array.Clear(ke, 0, ke.Length);
                for (int q = 0; q < rules.Length; q++)
                {
                    double det = Gradients(el, rules[q], n, dn, g);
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
                        }
                    }
                }

                double share = _elementScale != null ? _elementScale[e] : 1;   // [topoloji] Analysis/Fem/ElasticModel.Topology.cs
                for (int a = 0; a < _npe; a++)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        int row = 3 * el[a] + i;
                        for (int b = 0; b < _npe; b++)
                        {
                            int pos = k.Find(row, 3 * el[b]);
                            int src = (3 * a + i) * m3 + 3 * b;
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
            double mass = 0;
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
                }
            }

            var c = mass > 0 ? first / mass : Vec3.Zero;
            for (int i = 0; i < nn; i++) nx[i] -= c * nm[i];
            // Inertia about c from the straight-sided corner tetrahedra (exact second moments of a tetrahedron).
            double ixx = 0, iyy = 0, izz = 0, ixy = 0, iyz = 0, izx = 0;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                double rho = MaterialOf(e).Density;
                var p = new[] { Mesh.Nodes[el[0]] - c, Mesh.Nodes[el[1]] - c, Mesh.Nodes[el[2]] - c, Mesh.Nodes[el[3]] - c };
                double v = Math.Abs(TetMesh.TetVolume(p[0], p[1], p[2], p[3]));
                // ∫ x_i x_j dV = V/20 (Σ_a x_ai x_aj + Σ_a x_ai Σ_b x_bj)
                double Sxx = 0, Syy = 0, Szz = 0, Sxy = 0, Syz = 0, Szx = 0;
                var s = p[0] + p[1] + p[2] + p[3];
                foreach (var a in p)
                {
                    Sxx += a.X * a.X;
                    Syy += a.Y * a.Y;
                    Szz += a.Z * a.Z;
                    Sxy += a.X * a.Y;
                    Syz += a.Y * a.Z;
                    Szx += a.Z * a.X;
                }

                double f = v / 20 * rho;
                double xx = f * (Sxx + s.X * s.X), yy = f * (Syy + s.Y * s.Y), zz = f * (Szz + s.Z * s.Z);
                double xy = f * (Sxy + s.X * s.Y), yz = f * (Syz + s.Y * s.Z), zx = f * (Szx + s.Z * s.X);
                ixx += yy + zz;
                iyy += xx + zz;
                izz += xx + yy;
                ixy -= xy;
                iyz -= yz;
                izx -= zx;
            }

            Mass = mass;
            CenterOfMass = c;
            Inertia = new[] { ixx, ixy, izx, ixy, iyy, iyz, izx, iyz, izz };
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
        /// 10 mm), at least 1.5 element sizes.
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
                return _jointRadius = Math.Max(1.5 * Mesh.ElementSize, 0.5 * d[1]);
            }
        }

        /// <summary>
        /// [analysis] A joint's force <paramref name="force"/> at <paramref name="point"/> and its moment <paramref name="moment"/>,
        /// spread over the surface nodes within <see cref="JointRadius"/> as a distributing coupling does (weights falling to
        /// the edge): f_i = w_i (F/W + ω × r_i), r_i from the nodes' weighted centre, I ω = M + (A − c) × F with I = Σ w_i
        /// (|r_i|² 1 − r_i r_iᵀ). The nodes' forces sum to F and their moment is exactly the joint's. A weld's moment used to
        /// reach the part as two forces 10 mm apart at the anchor: a 200 × 20 × 5 mm cantilever read 136 % over beam theory at
        /// its root. Too few nodes to carry a moment: the force at the anchor.
        /// </summary>
        public void AddJointLoad(double[] f, Vec3 point, Vec3 force, Vec3 moment)
        {
            var surf = SurfaceList();
            double r = JointRadius;
            var nodes = new List<(int N, double W)>();
            double wsum = 0;
            var c = Vec3.Zero;
            foreach (int n in surf)
            {
                double d = (Mesh.Nodes[n] - point).Length;
                if (d >= r) continue;
                double w = 1 - d / r;
                nodes.Add((n, w));
                wsum += w;
                c += Mesh.Nodes[n] * w;
            }

            if (nodes.Count < 3 || wsum <= 1e-12)
            {
                AddPointLoad(f, point, force);
                return;
            }

            c /= wsum;
            double ixx = 0, iyy = 0, izz = 0, ixy = 0, iyz = 0, izx = 0;
            foreach (var (n, w) in nodes)
            {
                var q = Mesh.Nodes[n] - c;
                ixx += w * (q.Y * q.Y + q.Z * q.Z);
                iyy += w * (q.Z * q.Z + q.X * q.X);
                izz += w * (q.X * q.X + q.Y * q.Y);
                ixy -= w * q.X * q.Y;
                iyz -= w * q.Y * q.Z;
                izx -= w * q.Z * q.X;
            }

            var m = moment + (point - c).Cross(force);
            // I w = m (I symmetric; nodes along a line leave it singular about that line: a tiny share of its trace keeps it solvable)
            double eps = 1e-9 * (ixx + iyy + izz);
            double a11 = ixx + eps, a22 = iyy + eps, a33 = izz + eps, a12 = ixy, a23 = iyz, a13 = izx;
            double det = a11 * (a22 * a33 - a23 * a23) - a12 * (a12 * a33 - a23 * a13) + a13 * (a12 * a23 - a22 * a13);
            var omega = Vec3.Zero;
            if (Math.Abs(det) > 1e-300)
            {
                double b11 = (a22 * a33 - a23 * a23) / det, b12 = (a13 * a23 - a12 * a33) / det, b13 = (a12 * a23 - a13 * a22) / det;
                double b22 = (a11 * a33 - a13 * a13) / det, b23 = (a12 * a13 - a11 * a23) / det, b33 = (a11 * a22 - a12 * a12) / det;
                omega = new Vec3(b11 * m.X + b12 * m.Y + b13 * m.Z, b12 * m.X + b22 * m.Y + b23 * m.Z, b13 * m.X + b23 * m.Y + b33 * m.Z);
            }

            foreach (var (n, w) in nodes)
            {
                var q = Mesh.Nodes[n] - c;
                var fi = (force / wsum + omega.Cross(q)) * w;
                f[3 * n] += fi.X;
                f[3 * n + 1] += fi.Y;
                f[3 * n + 2] += fi.Z;
            }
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
        /// their sizes.
        /// </summary>
        public double[] Loads(FemLoadCase lc, out Vec3 sumF, out Vec3 sumM, out double totalLoad)
        {
            if (_nodeMass == null || _nodeMoment == null) Assemble();
            var f = new double[DofCount];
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

            AddBodyAcceleration(f, lc.Gravity);
            totalLoad += Mass * lc.Gravity.Length;
            return f;
        }

        /// <summary>Builds the load vector of a case; with inertia relief also returns the balancing acceleration.</summary>
        public double[] LoadVector(FemLoadCase lc, out Vec3 reliefAccel, out double totalLoad)
        {
            if (_nodeMass == null || _nodeMoment == null) Assemble();
            var f = Loads(lc, out var sumF, out var sumM, out totalLoad);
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
                _factor = SkylineCholesky.TryFactor(k, fixedDof, cancel, cores);
                _factorOf = k;
                _factorFixed = (bool[])fixedDof.Clone();
                _seenOf = k;
                _seenFixed = (bool[])fixedDof.Clone();
            }

            return _factor != null;
        }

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
            var sol = Solve(f, fixedDof, cancel);
            sol.Time = lc.Time;
            sol.ReliefAcceleration = relief;
            sol.TotalLoad = total;
            sol.ReactionRatio = total > 0 ? Reactions(sol.Displacement, f, fixedDof) / total : 0;
            return sol;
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
        private SkylineCholesky? _factor;
        private SparseMatrix? _factorOf, _seenOf;
        private bool[]? _factorFixed, _seenFixed;

        /// <summary>
        /// Solves K·u = f with the given fixed components and recovers stresses. [f-render-hiz-2] The first solve with a
        /// stiffness and its held components goes by conjugate gradients; a second with the same factors K once (a render's
        /// instants, a sweep of loads), and every one after is two triangular sweeps.
        /// </summary>
        public FemSolution Solve(double[] f, bool[] fixedDof, CancellationToken cancel = default)
        {
            if (Stiffness == null) Assemble(cancel);
            var k = Stiffness!;
            if (!(ReferenceEquals(_factorOf, k) && Same(_factorFixed, fixedDof)))
            {
                _factor = null;
                // a second solve with these factors them; so does a first whose factoring costs less than the conjugate
                // gradients would (a slender part: 61 000 unknowns factored and solved in 1.9 s against 4.3 s of CG)
                if (ReferenceEquals(_seenOf, k) && Same(_seenFixed, fixedDof) || FactorPays(k, fixedDof))
                {
                    _factor = SkylineCholesky.TryFactor(k, fixedDof, cancel);
                    _factorOf = k;
                    _factorFixed = (bool[])fixedDof.Clone();
                }

                _seenOf = k;
                _seenFixed = (bool[])fixedDof.Clone();
            }

            var u = _lastU != null && _lastU.Length == DofCount ? (double[])_lastU.Clone() : new double[DofCount];
            SolveReport rep;
            if (_factor != null)
            {
                _factor.Solve(f, u);
                rep = new SolveReport(0, Residual(k, f, u, fixedDof), true);
            }
            else rep = Iterate(k, f, u, fixedDof, Tolerance, cancel);
            _lastU = u;
            var sol = new FemSolution { Displacement = u, Solver = rep };
            RecoverStress(sol);
            return sol;
        }

        /// <summary>
        /// [f-render-hiz-2] Whether factoring K costs less than the conjugate gradients it saves: its multiply–adds against
        /// <see cref="CgIterationsWeighed"/> iterations of about two per nonzero each, its envelope within the memory allowed.
        /// A part a few elements thick factors (its envelope narrow); a block does not (its envelope fills in).
        /// </summary>
        private static bool FactorPays(SparseMatrix k, bool[] fixedDof)
        {
            if (SkylineCholesky.Cost(k, fixedDof) is not { } cost || cost.Entries > SkylineCholesky.MaxEntries) return false;
            return cost.MultiplyAdds < CgIterationsWeighed * 2.0 * k.NonZeros;
        }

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
            var r = Vec3.Zero;
            for (int n = 0; n < u.Length / 3; n++)
            {
                double rx = fixedDof[3 * n] ? ku[3 * n] - f[3 * n] : 0;
                double ry = fixedDof[3 * n + 1] ? ku[3 * n + 1] - f[3 * n + 1] : 0;
                double rz = fixedDof[3 * n + 2] ? ku[3 * n + 2] - f[3 * n + 2] : 0;
                r += new Vec3(rx, ry, rz);
            }

            return r.Length;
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
            var n = new double[10];
            var dn = new double[30];
            var g = new double[30];
            var u = sol.Displacement;
            var l = new double[4];
            var yieldAt = new double[nn];
            var s0 = new double[6];
            for (int i = 0; i < nn; i++) yieldAt[i] = double.PositiveInfinity;
            for (int e = 0; e < Mesh.Elements.Count; e++)
            {
                var el = Mesh.Elements[e];
                var me = Effective(e);
                double lam = me.Lame, mu = me.ShearModulus;
                for (int a = 0; a < _npe; a++)
                {
                    Array.Clear(l, 0, 4);
                    if (a < 4) l[a] = 1;
                    else
                    {
                        l[TetMesh.Edges[a - 4, 0]] = 0.5;
                        l[TetMesh.Edges[a - 4, 1]] = 0.5;
                    }

                    Gradients(el, l, n, dn, g);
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
                    double tr = lam * (exx + eyy + ezz) - (3 * lam + 2 * mu) * (ThermalStrain + FreeStrainAt(e, el[a]));
                    int o = el[a] * 6;
                    yieldAt[el[a]] = Math.Min(yieldAt[el[a]], me.Yield);
                    s[o] += tr + 2 * mu * exx;
                    s[o + 1] += tr + 2 * mu * eyy;
                    s[o + 2] += tr + 2 * mu * ezz;
                    s[o + 3] += mu * gxy;
                    s[o + 4] += mu * gyz;
                    s[o + 5] += mu * gzx;
                    Prestress(e, lam, mu, s, o);   // [fem-ag-iyilestirme] a bolt's preload strain
                    if (InitialStrain != null)
                    {
                        // [sunme] less what its initial strain carries
                        InitialStress(e, l, lam, mu, s0);
                        for (int c = 0; c < 6; c++) s[o + c] -= s0[c];
                    }
                    count[el[a]]++;
                }
            }

            var vm = new double[nn];
            double max = 0, maxU = 0, safety = double.PositiveInfinity;
            int maxNode = 0;
            for (int i = 0; i < nn; i++)
            {
                if (count[i] > 0)
                    for (int k = 0; k < 6; k++)
                        s[i * 6 + k] /= count[i];
                vm[i] = VonMises(s, i);
                if (vm[i] > 0 && count[i] > 0) safety = Math.Min(safety, yieldAt[i] / vm[i]);   // each node against its weakest material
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
            sol.MaxVonMises = max;
            sol.MaxVonMisesNode = maxNode;
            sol.MaxDisplacement = maxU;
            sol.MinSafetyFactor = max > 0 ? safety : double.PositiveInfinity;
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
