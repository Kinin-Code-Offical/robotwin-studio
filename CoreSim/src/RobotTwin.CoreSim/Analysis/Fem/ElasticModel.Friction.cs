using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>
    /// [fem-temas] Contact with Coulomb friction, node to surface with small sliding. The loads go on in steps (the slip
    /// depends on the path); each step is solved by a semi-smooth Newton iteration on the contact's own laws:
    /// <list type="bullet">
    /// <item>the normal: p = ⟨λ − ε·g⟩, its multiplier λ augmented after the step settles until the gaps are closed;</item>
    /// <item>the tangent: a trial force ε_T·(s − s_p) against the slip s since the last settled step; within μ·p it sticks,
    /// past it it slides at μ·p along the trial's direction (return mapping), s_p kept from the step before;</item>
    /// <item>the consistent tangent, sliding nodes included: μ·p·ε_T/|t*|·(P − ŝŝᵀ) across, and −μ·ε·ŝnᵀ coupling the
    /// sliding force to the normal one. That coupling is not symmetric: the step's linear systems are solved by BiCGSTAB,
    /// preconditioned with the symmetric part factored once per iteration (it differs from the whole by a term of rank one
    /// per sliding node, so a few products settle it).</item>
    /// </list>
    /// Three earlier tries kept the systems symmetric (a fixed point on the normal forces or the slip states, a Newton with
    /// the coupling dropped): they settled too slowly, swung or diverged (design notes, fizik-0.14.md).
    /// </summary>
    public sealed partial class ElasticModel
    {
        private sealed class FrictionLink
        {
            public ContactLink Link = null!;
            public double Mu, Lambda;
            public Vec3 Anchor;   // where its slip is measured from: the slip the last settled step (or round) left
            public Vec3 LambdaT;  // the friction force held there (the tangential multiplier)
            public Vec3 Tangent;  // the friction force on the slave (along the surface)
            public double Normal; // the pressing force
            public bool Sliding;
        }

        // the symmetric part's factor, kept while it still preconditions well (refactored when BiCGSTAB slows), and the
        // two matrices' pattern, made once
        private SkylineCholesky? _frictionFactor;
        private SparseMatrix? _frictionFull, _frictionSym;
        private double _lastResidual;

        /// <summary>The steps the loads go on in when there is friction.</summary>
        public int FrictionSteps { get; set; } = 8;

        /// <summary>
        /// [fem-temas] The part taken along a load path with its <paramref name="pairs"/> in contact: from nothing to the first
        /// load, then from each to the next (pressed, then pushed: friction answers to the order), each leg in
        /// <see cref="FrictionSteps"/> steps. Without friction the end alone decides: the last load is solved.
        /// </summary>
        public ContactSolution SolveContactPath(IReadOnlyList<double[]> loads, bool[] fixedDof, IReadOnlyList<ContactPair> pairs, CancellationToken cancel = default) =>
            loads.Count == 0 ? new ContactSolution { Displacement = new double[DofCount], Converged = true }
            : pairs.Any(p => p.Friction > 0) ? SolveFriction(loads, fixedDof, pairs, cancel)
            : SolveContact(loads[loads.Count - 1], fixedDof, pairs, 40, cancel);

        private ContactSolution SolveFriction(IReadOnlyList<double[]> path, bool[] fixedDof, IReadOnlyList<ContactPair> pairs, CancellationToken cancel)
        {
            if (Stiffness == null) Assemble(cancel);
            var links = new List<FrictionLink>();
            foreach (var pr in pairs)
                foreach (var l in Pair(new[] { pr }))
                    links.Add(new FrictionLink { Link = l, Mu = Math.Max(0, pr.Friction) });
            int dofs = DofCount;
            double h = Math.Max(1e-6, Mesh.ElementSize > 0 ? Mesh.ElementSize : Mesh.Bounds().Size.Length / 20);
            double eps = 10 * Material.E * h, epsT = eps;
            var graph = new List<int[]>(Mesh.Elements);
            foreach (var l in links)
                if (l.Link.Master.Length > 0) graph.Add(new[] { l.Link.Slave }.Concat(l.Link.Master).ToArray());
            _frictionFactor = null;
            _frictionFull = SparseMatrix.FromNodeGraph(Mesh.Nodes.Count, graph, 3);
            _frictionSym = SparseMatrix.FromNodeGraph(Mesh.Nodes.Count, graph, 3);
            var u = new double[dofs];
            var result = new ContactSolution { Converged = true };
            // each leg's fractions; the first leg's two small ones first, so a part set on another (touching along a line or
            // at a point) forms its contact patch before it is pressed through the other, then even steps
            int steps = Math.Max(1, FrictionSteps);
            var from = new double[dofs];
            var now = new double[dofs];
            var legs = new List<(double[] From, double[] To, double Fraction)>();
            foreach (var to in path)
            {
                var fractions = new List<double>();
                if (legs.Count == 0) fractions.AddRange(new[] { 1.0 / 64, 1.0 / 16 });
                for (int k = 1; k <= steps; k++) fractions.Add(k / (double)steps);
                foreach (double x in fractions.Distinct()) legs.Add((from, to, x));
                from = to;
            }

            foreach (var (f0, f1, load) in legs)
            {
                for (int i = 0; i < dofs; i++) now[i] = f0[i] + load * (f1[i] - f0[i]);
                double fScale = Math.Sqrt(now.Sum(x => x * x));
                bool stepDone = false, converged = false;
                for (int aug = 0; aug < 12 && !stepDone; aug++)
                {
                    converged = NewtonStep(now, 1, fixedDof, links, graph, u, eps, epsT, h, fScale, result, cancel);
                    // the multipliers take the forces found: the gaps close a little more each round, and a sticking node's
                    // friction is held as a force about its anchor, so it creeps no further on the penalty's give (held by
                    // the penalty alone it crept, and the stick zone of a cylinder pushed sideways came out 30 % narrow)
                    double change = 0, top = 1e-12;
                    foreach (var l in links)
                    {
                        change = Math.Max(change, Math.Abs(l.Normal - l.Lambda));
                        top = Math.Max(top, l.Normal);
                        l.Lambda = l.Normal;
                        if (l.Normal <= 0 || l.Sliding) continue;
                        change = Math.Max(change, (l.Tangent - l.LambdaT).Length);
                        l.LambdaT = l.Tangent;
                    }

                    stepDone = change <= 1e-4 * top;
                }

                if (!converged || !stepDone) result.Converged = false;   // the step's last round decides
                result.Residual = Math.Max(result.Residual, _lastResidual);

                // the step settled: its slip becomes the next one's start
                foreach (var l in links)
                {
                    var (d, n) = (Relative(l.Link, u), l.Link.Normal);
                    var s = d - n * d.Dot(n);
                    l.Anchor = s;   // the trial at this slip gives back the force found
                    l.LambdaT = l.Normal > 0 ? l.Tangent : Vec3.Zero;
                }
            }

            result.Displacement = u;
            _frictionFactor = null;
            _frictionFull = _frictionSym = null;
            foreach (var l in links)
            {
                result.Forces.Add((l.Link.Slave, l.Normal));
                result.TotalNormal += l.Normal;
                result.Tangential.Add((l.Link.Slave, l.Tangent));
                result.TotalTangential += l.Tangent;
                if (l.Normal > 0) _ = l.Sliding ? result.Sliding++ : result.Sticking++;
            }

            return result;
        }

        /// <summary>The contact laws at <paramref name="u"/>: each link's normal and friction forces, and its 3 × 3 tangent (full and symmetric).</summary>
        private static void ContactLaw(FrictionLink l, double[] u, double eps, double epsT, double h, out Vec3 force, double[]? full, double[]? sym)
        {
            var n = l.Link.Normal;
            var d = Relative(l.Link, u);
            double g = l.Link.Gap0 + d.Dot(n);
            var s = d - n * d.Dot(n);
            double p = Math.Max(0, l.Lambda - eps * g);
            l.Normal = p;
            if (full != null) Array.Clear(full, 0, 9);
            if (sym != null) Array.Clear(sym, 0, 9);
            if (p <= 0)
            {
                l.Tangent = Vec3.Zero;
                l.Sliding = false;
                force = Vec3.Zero;
                if (g > 1e-9 * h || full == null) return;
                // touching without pressing yet (a part set on another): stiff as a stuck contact, so the first step does
                // not throw it off before the load presses it on
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        double nn = (i == 0 ? n.X : i == 1 ? n.Y : n.Z) * (j == 0 ? n.X : j == 1 ? n.Y : n.Z);
                        double v = eps * nn + (l.Mu > 0 ? epsT * ((i == j ? 1 : 0) - nn) : 0);
                        full[3 * i + j] += v;
                        if (sym != null) sym[3 * i + j] += v;
                    }

                return;
            }

            // the force on the slave (into the part along n, against its slip): p·n + t
            var trial = l.LambdaT - (s - l.Anchor) * epsT;
            double limit = l.Mu * p, size = trial.Length;
            double[] nv = { n.X, n.Y, n.Z };
            void Put(double[]? m, int i, int j, double v)
            {
                if (m != null) m[3 * i + j] += v;
            }

            // its derivative by d, the slave's motion against the master: ∂(p·n)/∂d = −ε·nnᵀ; the stiffness is minus that
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    Put(full, i, j, eps * nv[i] * nv[j]);
                    Put(sym, i, j, eps * nv[i] * nv[j]);
                }

            if (size <= limit)
            {
                l.Tangent = l.Mu > 0 ? trial : Vec3.Zero;
                l.Sliding = false;
                if (l.Mu > 0)
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                        {
                            double pij = (i == j ? 1 : 0) - nv[i] * nv[j];
                            Put(full, i, j, epsT * pij);
                            Put(sym, i, j, epsT * pij);
                        }
            }
            else
            {
                var dir = trial / size;   // the friction force's direction (against the slip)
                l.Tangent = dir * limit;
                l.Sliding = true;
                double[] sv = { dir.X, dir.Y, dir.Z };
                double across = limit * epsT / size;
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        double pij = (i == j ? 1 : 0) - nv[i] * nv[j] - sv[i] * sv[j];
                        Put(full, i, j, across * pij);
                        Put(sym, i, j, across * pij);
                        // t = μ·p·ŝ with p = λ − ε·(g₀ + n·d): ∂t/∂d = −μ·ε·ŝnᵀ, the stiffness its negative
                        Put(full, i, j, l.Mu * eps * sv[i] * nv[j]);
                    }
            }

            force = n * p + l.Tangent;
        }

        /// <summary>One load step's Newton iteration at the normal multipliers held; false when it did not settle.</summary>
        private bool NewtonStep(double[] f, double load, bool[] fixedDof, List<FrictionLink> links, List<int[]> graph, double[] u,
            double eps, double epsT, double h, double fScale, ContactSolution result, CancellationToken cancel)
        {
            int dofs = DofCount;
            var full = new double[9];
            var sym = new double[9];
            var r = new double[dofs];
            double Residual(double[] at, bool[] fx)
            {
                Stiffness!.Multiply(at, r);
                for (int i = 0; i < dofs; i++) r[i] -= load * f[i];
                foreach (var l in links)
                {
                    ContactLaw(l, at, eps, epsT, h, out var force, null, null);
                    if (force.LengthSquared == 0) continue;
                    // the force on the slave, −Nₖ times it on the master's nodes: the residual takes it away
                    Spread(r, l.Link, force, -1);
                }

                double sum = 0;
                for (int i = 0; i < dofs; i++)
                {
                    if (fx[i]) r[i] = 0;
                    sum += r[i] * r[i];
                }

                return Math.Sqrt(sum);
            }

            double tol = 1e-9 * Math.Max(fScale * load, 1e-12) + 1e-12;
            for (int it = 0; it < 40; it++)
            {
                cancel.ThrowIfCancellationRequested();
                double norm = Residual(u, fixedDof);
                if (norm <= tol)
                {
                    _lastResidual = norm / Math.Max(1e-30, fScale * load);
                    return true;
                }

                var kFull = _frictionFull!;
                var kSym = _frictionSym!;
                Array.Clear(kFull.Values, 0, kFull.Values.Length);
                Array.Clear(kSym.Values, 0, kSym.Values.Length);
                CopyInto(Stiffness!, kFull);
                CopyInto(Stiffness!, kSym);
                foreach (var l in links)
                {
                    ContactLaw(l, u, eps, epsT, h, out _, full, sym);
                    if (full.All(x => x == 0)) continue;
                    AddBlock(kFull, l.Link, full);
                    AddBlock(kSym, l.Link, sym);
                }

                var rhs = (double[])r.Clone();
                for (int i = 0; i < dofs; i++) rhs[i] = -rhs[i];
                var du = new double[dofs];
                result.Iterations++;
                if (!SolveTangent(kFull, kSym, rhs, du, fixedDof, cancel)) return false;
                // backtracking: the step that lowers the residual (a sliding state changing makes the law kink)
                double alpha = 1;
                var trial = new double[dofs];
                for (int half = 0; half < 8; half++)
                {
                    for (int i = 0; i < dofs; i++) trial[i] = u[i] + alpha * du[i];
                    if (Residual(trial, fixedDof) < norm || half == 7) break;
                    alpha *= 0.5;
                }

                Array.Copy(trial, u, dofs);
            }

            double end = Residual(u, fixedDof);
            _lastResidual = end / Math.Max(1e-30, fScale * load);
            return end <= tol * 1e3;
        }

        /// <summary>A force on the slave (and −Nₖ times it on the master's nodes) into <paramref name="v"/>, times <paramref name="sign"/>.</summary>
        private static void Spread(double[] v, ContactLink l, Vec3 force, double sign)
        {
            v[3 * l.Slave] += sign * force.X;
            v[3 * l.Slave + 1] += sign * force.Y;
            v[3 * l.Slave + 2] += sign * force.Z;
            for (int i = 0; i < l.Master.Length; i++)
            {
                int m = l.Master[i];
                double w = -l.Weight[i] * sign;
                v[3 * m] += w * force.X;
                v[3 * m + 1] += w * force.Y;
                v[3 * m + 2] += w * force.Z;
            }
        }

        /// <summary>Bᵀ·D·B into the matrix: D the link's 3 × 3, B its slave's +1 and its master nodes' −Nₖ.</summary>
        private static void AddBlock(SparseMatrix k, ContactLink l, double[] d)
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

            for (int a = 0; a < cnt; a++)
                for (int b = 0; b < cnt; b++)
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                        {
                            double v = w[a] * w[b] * d[3 * i + j];
                            if (v != 0) k.Add(3 * nodes[a] + i, 3 * nodes[b] + j, v);
                        }
        }

        /// <summary>
        /// BiCGSTAB on A·x = b over the free unknowns, right-preconditioned with the symmetric <paramref name="pre"/>: by its
        /// factor, kept from an earlier iteration while it still settles the system within 25 products (refactored when it
        /// no longer does); conjugate gradients on it when its profile is too wide to factor.
        /// </summary>
        private bool SolveTangent(SparseMatrix a, SparseMatrix pre, double[] b, double[] x, bool[] fixedDof, CancellationToken cancel)
        {
            if (_frictionFactor != null)
            {
                var tryX = (double[])x.Clone();
                if (BiCgStab(a, pre, _frictionFactor, (double[])b.Clone(), tryX, fixedDof, 25, cancel))
                {
                    Array.Copy(tryX, x, x.Length);
                    return true;
                }
            }

            _frictionFactor = SkylineCholesky.TryFactor(pre, fixedDof, cancel);
            return BiCgStab(a, pre, _frictionFactor, b, x, fixedDof, 200, cancel);
        }

        private static bool BiCgStab(SparseMatrix a, SparseMatrix pre, SkylineCholesky? factor, double[] b, double[] x, bool[] fixedDof, int maxIterations, CancellationToken cancel)
        {
            int n = b.Length;
            void Precondition(double[] v, double[] z)
            {
                if (factor != null) factor.Solve(v, z);
                else
                {
                    Array.Clear(z, 0, n);
                    ConjugateGradient.Solve(pre, v, z, fixedDof, 1e-10, 0, cancel);
                }

                for (int i = 0; i < n; i++)
                    if (fixedDof[i]) z[i] = 0;
            }

            void Apply(double[] v, double[] av)
            {
                a.Multiply(v, av);
                for (int i = 0; i < n; i++)
                    if (fixedDof[i]) av[i] = 0;
            }

            double Dot(double[] p, double[] q)
            {
                double s = 0;
                for (int i = 0; i < n; i++) s += p[i] * q[i];
                return s;
            }

            for (int i = 0; i < n; i++)
                if (fixedDof[i]) b[i] = 0;
            var r = (double[])b.Clone();
            var r0 = (double[])b.Clone();
            double bnorm = Math.Sqrt(Dot(b, b));
            if (bnorm == 0) return true;
            var p = new double[n];
            var v = new double[n];
            var ph = new double[n];
            var sh = new double[n];
            var s = new double[n];
            var t = new double[n];
            double rho = 1, alpha = 1, omega = 1;
            for (int it = 0; it < maxIterations; it++)
            {
                cancel.ThrowIfCancellationRequested();
                double rhoNew = Dot(r0, r);
                if (Math.Abs(rhoNew) < 1e-300) return false;
                double beta = rhoNew / rho * (alpha / omega);
                rho = rhoNew;
                for (int i = 0; i < n; i++) p[i] = r[i] + (it == 0 ? 0 : beta * (p[i] - omega * v[i]));
                Precondition(p, ph);
                Apply(ph, v);
                alpha = rho / Dot(r0, v);
                for (int i = 0; i < n; i++) s[i] = r[i] - alpha * v[i];
                if (Math.Sqrt(Dot(s, s)) <= 1e-12 * bnorm)
                {
                    for (int i = 0; i < n; i++) x[i] += alpha * ph[i];
                    return true;
                }

                Precondition(s, sh);
                Apply(sh, t);
                omega = Dot(t, s) / Math.Max(1e-300, Dot(t, t));
                for (int i = 0; i < n; i++)
                {
                    x[i] += alpha * ph[i] + omega * sh[i];
                    r[i] = s[i] - omega * t[i];
                }

                if (Math.Sqrt(Dot(r, r)) <= 1e-12 * bnorm) return true;
            }

            return false;
        }
    }
}
