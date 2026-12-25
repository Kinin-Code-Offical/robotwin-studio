using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [fem-temas] Where two surfaces of the model may touch: its slave nodes against a master, either a rigid plane (a
    /// point on it and its normal toward the slaves) or the model's own boundary faces (another part meshed beside it,
    /// <see cref="TetMesh.Combine"/>); frictionless.
    /// </summary>
    public sealed class ContactPair
    {
        public List<int> Slaves { get; } = new List<int>();

        /// <summary>The master's boundary faces (6 nodes each, as <see cref="TetMesh.Surface"/>); empty for a rigid plane.</summary>
        public List<int[]> MasterFaces { get; } = new List<int[]>();

        public Vec3 PlanePoint { get; set; }

        public Vec3 PlaneNormal { get; set; } = Vec3.UnitZ;

        /// <summary>[fem-temas] Coulomb's friction coefficient μ between the slaves and the master; 0: frictionless.</summary>
        public double Friction { get; set; }
    }

    /// <summary>[fem-temas] A contact solution: the displacement, each slave node's normal force (N), the total pressed.</summary>
    public sealed class ContactSolution
    {
        public double[] Displacement { get; set; } = Array.Empty<double>();

        /// <summary>Each slave node's normal force (N, pressing), in the pairs' order.</summary>
        public List<(int Node, double Normal)> Forces { get; } = new List<(int, double)>();

        public double TotalNormal { get; set; }

        /// <summary>[fem-temas] Each slave node's friction force (N, along the surface, on the slave), with friction.</summary>
        public List<(int Node, Vec3 Force)> Tangential { get; } = new List<(int, Vec3)>();

        public Vec3 TotalTangential { get; set; }

        /// <summary>[fem-temas] The pressed slave nodes sliding (at μ·p) and sticking.</summary>
        public int Sliding { get; set; }

        public int Sticking { get; set; }

        /// <summary>[fem-temas] With friction: the largest residual a load step ended at (its last round), over its loads (|r| / |f|).</summary>
        public double Residual { get; set; }

        public int Iterations { get; set; }

        public bool Converged { get; set; }
    }

    /// <summary>
    /// [fem-temas] Contact by node-to-surface constraints, small sliding: each slave node is paired, where the part is as made,
    /// with the nearest point of its master (a face's quadratic shape functions there, the face's normal), and its gap
    /// g = g₀ + (u_s − Σ N_k u_k)·n must stay ≥ 0. The constraints are met by the augmented Lagrangian: each round solves
    /// the part with a penalty ε on the gaps that are closed and the multipliers λ held as forces, then λ ← max(0, λ − ε·g),
    /// until the gaps that press are closed and none that is open presses. With friction (a pair's μ) the loads go on in
    /// steps by a Newton iteration instead (Analysis/Fem/ElasticModel.Friction.cs).
    /// </summary>
    public sealed partial class ElasticModel
    {
        private sealed class ContactLink
        {
            public int Slave;
            public int[] Master = Array.Empty<int>();
            public double[] Weight = Array.Empty<double>();
            public Vec3 Normal;
            public double Gap0, Lambda;
            public bool Active;
        }

        /// <summary>[fem-temas] Solves the part under <paramref name="f"/> held at <paramref name="fixedDof"/> with its <paramref name="pairs"/> in contact.</summary>
        public ContactSolution SolveContact(double[] f, bool[] fixedDof, IReadOnlyList<ContactPair> pairs, int rounds = 40, CancellationToken cancel = default)
        {
            if (pairs.Any(p => p.Friction > 0)) return SolveFriction(new[] { f }, fixedDof, pairs, cancel);   // Analysis/Fem/ElasticModel.Friction.cs
            if (Stiffness == null) Assemble(cancel);
            var links = Pair(pairs);
            int dofs = DofCount;
            var result = new ContactSolution();
            double h = Math.Max(1e-6, Mesh.ElementSize > 0 ? Mesh.ElementSize : Mesh.Bounds().Size.Length / 20);
            double eps = 10 * Material.E * h;   // N/m: stiff beside a node's own (≈ E·h), its error a tenth of what it holds
            // the pattern: the elements' and each link's (its slave with its master's nodes)
            var graph = new List<int[]>(Mesh.Elements);
            foreach (var l in links)
                if (l.Master.Length > 0) graph.Add(new[] { l.Slave }.Concat(l.Master).ToArray());
            var pattern = SparseMatrix.FromNodeGraph(Mesh.Nodes.Count, graph, 3);
            var u = new double[dofs];
            bool settled = false;
            for (int round = 0; round < rounds && !settled; round++)
            {
                cancel.ThrowIfCancellationRequested();
                var k = SparseMatrix.Like(pattern);
                CopyInto(Stiffness!, k);
                var rhs = (double[])f.Clone();
                foreach (var l in links)
                {
                    // where it presses or the last round closed it: the penalty on its gap, its multiplier a force
                    double g = Gap(l, u);
                    l.Active = l.Lambda > 0 || g <= 1e-9 * h;   // touching counts: a part resting on another is held by it
                    if (!l.Active) continue;
                    var n = l.Normal;
                    // the gap's gradient: +n on the slave, −N_k·n on the master's nodes; ε·∇g∇gᵀ, and the force λ·∇g
                    // plus ε·(the part of g that does not depend on u) pushed back
                    AddLink(k, rhs, l, n, eps, l.Lambda + eps * -l.Gap0, true);
                }

                result.Iterations++;
                Solve(k, fixedDof, rhs, u, cancel);
                // update the multipliers and the friction's states
                settled = true;
                foreach (var l in links)
                {
                    double g = Gap(l, u);
                    double lam = Math.Max(0, l.Lambda - eps * g);
                    if (l.Active && Math.Abs(lam - l.Lambda) > 1e-4 * Math.Max(1e-12, MaxLambda(links)) || !l.Active && g < -1e-6 * h) settled = false;
                    l.Lambda = lam;
                }
            }

            result.Converged = settled;
            result.Displacement = u;
            foreach (var l in links)
            {
                result.Forces.Add((l.Slave, l.Lambda));
                result.TotalNormal += l.Lambda;
            }

            return result;
        }

        private static double MaxLambda(List<ContactLink> links)
        {
            double m = 0;
            foreach (var l in links) m = Math.Max(m, l.Lambda);
            return m;
        }

        /// <summary>The gap now: g₀ + (u_s − Σ N_k u_k)·n.</summary>
        private static double Gap(ContactLink l, double[] u) => l.Gap0 + Relative(l, u).Dot(l.Normal);

        /// <summary>The slave's displacement relative to its master point's.</summary>
        private static Vec3 Relative(ContactLink l, double[] u)
        {
            var d = new Vec3(u[3 * l.Slave], u[3 * l.Slave + 1], u[3 * l.Slave + 2]);
            for (int i = 0; i < l.Master.Length; i++)
            {
                int m = l.Master[i];
                d -= new Vec3(u[3 * m], u[3 * m + 1], u[3 * m + 2]) * l.Weight[i];
            }

            return d;
        }

        /// <summary>ε·∇g∇gᵀ into the matrix and the force <paramref name="push"/> along the normal into the right-hand side.</summary>
        private static void AddLink(SparseMatrix k, double[] rhs, ContactLink l, Vec3 n, double eps, double push, bool normal)
        {
            int cnt = 1 + l.Master.Length;
            var nodes = new int[cnt];
            var w = new double[cnt];
            nodes[0] = l.Slave;
            w[0] = 1;
            for (int i = 0; i < l.Master.Length; i++)
            {
                nodes[i + 1] = l.Master[i];
                w[i + 1] = -l.Weight[i];
            }

            double[] nv = { n.X, n.Y, n.Z };
            for (int a = 0; a < cnt; a++)
            {
                for (int i = 0; i < 3; i++)
                {
                    rhs[3 * nodes[a] + i] += push * w[a] * nv[i];
                    for (int b = 0; b < cnt; b++)
                    for (int j = 0; j < 3; j++)
                        k.Add(3 * nodes[a] + i, 3 * nodes[b] + j, eps * w[a] * w[b] * nv[i] * nv[j]);
                }
            }
        }

        private static void CopyInto(SparseMatrix from, SparseMatrix to)
        {
            for (int r = 0; r < from.Size; r++)
                for (int p = from.RowStart[r]; p < from.RowStart[r + 1]; p++)
                    to.Add(r, from.Columns[p], from.Values[p]);
        }

        /// <summary>Each slave node paired with its master where the part is as made: a plane's foot, or a face's nearest point within two element sizes.</summary>
        private List<ContactLink> Pair(IReadOnlyList<ContactPair> pairs)
        {
            var links = new List<ContactLink>();
            double reach = 2 * Math.Max(1e-6, Mesh.ElementSize);
            foreach (var pr in pairs)
            {
                foreach (int s in pr.Slaves)
                {
                    var x = Mesh.Nodes[s];
                    if (pr.MasterFaces.Count == 0)
                    {
                        var n = pr.PlaneNormal.Normalized();
                        links.Add(new ContactLink { Slave = s, Normal = n, Gap0 = (x - pr.PlanePoint).Dot(n) });
                        continue;
                    }

                    ContactLink? best = null;
                    double bestD = double.PositiveInfinity;
                    foreach (var face in pr.MasterFaces)
                    {
                        if (Array.IndexOf(face, s) >= 0) continue;
                        Vec3 a = Mesh.Nodes[face[0]], b = Mesh.Nodes[face[1]], c = Mesh.Nodes[face[2]];
                        var nrm = (b - a).Cross(c - a);
                        double area2 = nrm.Length;
                        if (area2 <= 0) continue;
                        nrm /= area2;
                        double dist = (x - a).Dot(nrm);
                        var q = x - nrm * dist;
                        // barycentric of the foot, held inside the face
                        double l1 = (b - q).Cross(c - q).Dot(nrm) / area2, l2 = (c - q).Cross(a - q).Dot(nrm) / area2, l3 = 1 - l1 - l2;
                        double c1 = Math.Max(0, l1), c2 = Math.Max(0, l2), c3 = Math.Max(0, l3), sum = c1 + c2 + c3;
                        c1 /= sum;
                        c2 /= sum;
                        c3 /= sum;
                        var foot = a * c1 + b * c2 + c * c3;
                        double d = (x - foot).Length;
                        if (d > reach || d >= bestD) continue;
                        bestD = d;
                        // the quadratic face's shape functions there: corners ζ(2ζ − 1), middles 4ζiζj (ab, bc, ca)
                        double[] wts = face.Length == 6
                            ? new[] { c1 * (2 * c1 - 1), c2 * (2 * c2 - 1), c3 * (2 * c3 - 1), 4 * c1 * c2, 4 * c2 * c3, 4 * c3 * c1 }
                            : new[] { c1, c2, c3 };
                        // the master's outward normal (its face's own: the boundary faces wind outward) toward the slave
                        best = new ContactLink { Slave = s, Master = face.Take(wts.Length).ToArray(), Weight = wts, Normal = nrm, Gap0 = (x - foot).Dot(nrm) };
                    }

                    if (best != null) links.Add(best);
                }
            }

            return links;
        }
    }
}
