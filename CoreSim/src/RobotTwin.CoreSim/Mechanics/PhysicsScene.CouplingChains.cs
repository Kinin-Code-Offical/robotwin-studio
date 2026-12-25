using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    public sealed partial class PhysicsScene
    {
        /// <summary>
        /// [couple] Rigid couplings joined through the bodies they turn (a gear train, a gearbox's stages, belts in a row)
        /// solved as one system each pass, not one after the other. One after the other, a mesh's give under load was its
        /// own gear's inertia × ω² (the soft step's stiffness): a load reached the motor of a hundred-gear train through 99
        /// meshes that each gave, 12 % of a turn in all, and a pass carried a change only a mesh or two down the train.
        /// Solved together, each mesh is as stiff as the whole train it holds back: the speeds keep their ratios exactly
        /// and the give is that of the train's inertia. The system K = J M⁻¹ Jᵀ is banded (rows ordered along the train,
        /// Cuthill–McKee), factored once a substep (banded Cholesky, n·b²) and solved each pass (n·b).
        /// </summary>
        private sealed class CouplingChain
        {
            public int[] Rows = Array.Empty<int>();   // rows of _couplingRows, along the chain
            public int Count, Band;
            public int Leader;   // the lowest row: its turn in a pass solves the whole chain
            public double[] Factor = Array.Empty<double>();   // lower band, row i's [i − Band … i] at i·(Band + 1)
            public double[] R = Array.Empty<double>(), X = Array.Empty<double>();
            /// <summary>[tasiyici] Its system as between free bodies in this substep (Mechanics/PhysicsScene.CoupledChains.cs).</summary>
            public bool Plain;
            /// <summary>[uzun-disli] The band of the bodies its rows share; <see cref="Band"/> is wider where rows are bound through the joints between them.</summary>
            public int Shared;
            /// <summary>[uzun-disli] Rows that turn nothing the joints and the rows before them do not already hold: they push nothing.</summary>
            public bool[] Held = Array.Empty<bool>();
        }

        /// <summary>Rigid couplings joined through a moving body are solved together from this many (1 = never).</summary>
        internal static int ChainsFrom = 2;

        /// <summary>Largest n·b² a chain's factor may cost; beyond it the couplings are solved one by one.</summary>
        private const double ChainWork = 4e6;

        private readonly List<CouplingChain> _chains = new List<CouplingChain>();
        private int _chainCount;
        private int[] _chainOf = new int[4];
        private long _chainSignature;
        private int _chainRows = -1;

        /// <summary>[couple] How many coupling chains this substep solves as one (for tests and the profiler).</summary>
        internal int CouplingChains => _chainCount;

        /// <summary>Finds the chains among this substep's coupling rows and factors each one's system.</summary>
        private void BuildCouplingChains()
        {
            int n = _couplingCount;
            if (n < ChainsFrom || ChainsFrom < 2)
            {
                // [zincir-unutma] no chain this substep (its couplings ride with a held train, or sleep): the ones known
                // from before are not known for the next search (as the joints' chains, Mechanics/PhysicsScene.JointChains.cs)
                _chainCount = 0;
                _chainRows = -1;
                return;
            }

            // [perf] the same rows on the same bodies as the last substep: the same chains, only K changed (the bodies turned)
            long signature = n;
            for (int i = 0; i < n; i++)
            {
                ref var r = ref _couplingRows[i];
                signature = signature * 1000003 + r.Count;
                signature = signature * 1000003 + (r.Half > 0 || r.Gamma > 0 ? 1 : 0);
                for (int k = 0; k < r.Count; k++) signature = signature * 1000003 + Body(ref r, k) * 2 + (_state[Body(ref r, k)].InvMass > 0 ? 1 : 0);
            }

            if (signature == _chainSignature && n == _chainRows)
            {
                bool all = true;
                for (int c = 0; c < _chainCount && all; c++)
                {
                    _chains[c].Band = _chains[c].Shared;
                    all = Factor(_chains[c]);
                }

                if (all) return;
            }

            _chainSignature = signature;
            _chainRows = n;
            _chainCount = 0;
            if (_chainOf.Length < n) Array.Resize(ref _chainOf, 2 * n);
            for (int i = 0; i < n; i++) _chainOf[i] = -1;

            // rows by the moving bodies they turn: two rigid rows on one such body belong to one chain
            var rowsOf = new Dictionary<int, List<int>>();
            for (int i = 0; i < n; i++)
            {
                ref var r = ref _couplingRows[i];
                if (r.Half > 0 || r.Gamma > 0) continue;   // play or stretch: a limit or a spring, solved on its own
                for (int k = 0; k < r.Count; k++)
                {
                    int b = Body(ref r, k);
                    if (_state[b].InvMass <= 0) continue;   // the world (or anything held) joins nothing
                    if (!rowsOf.TryGetValue(b, out var list)) rowsOf[b] = list = new List<int>(2);
                    if (list.Count == 0 || list[list.Count - 1] != i) list.Add(i);
                }
            }

            var seen = new bool[n];
            var queue = new List<int>();
            var near = new List<int>?[n];
            List<int> Near(int i) => near[i] ??= Neighbours(i, rowsOf);
            for (int start = 0; start < n; start++)
            {
                if (seen[start] || !Rigid(start) || Near(start).Count == 0) continue;
                // the component: every row reachable through shared moving bodies
                var component = new List<int>();
                var stack = new Stack<int>();
                stack.Push(start);
                seen[start] = true;
                while (stack.Count > 0)
                {
                    int i = stack.Pop();
                    component.Add(i);
                    foreach (int j in Near(i))
                    {
                        if (seen[j]) continue;
                        seen[j] = true;
                        stack.Push(j);
                    }
                }

                if (component.Count < ChainsFrom) continue;

                // Cuthill–McKee from a row with the fewest neighbours (a train's end): a chain's band is 1
                int first = component[0], fewest = int.MaxValue;
                foreach (int i in component)
                {
                    int d = Near(i).Count;
                    if (d < fewest || (d == fewest && i < first))
                    {
                        fewest = d;
                        first = i;
                    }
                }

                var placed = new Dictionary<int, int>(component.Count);
                queue.Clear();
                queue.Add(first);
                placed[first] = 0;
                for (int q = 0; q < queue.Count; q++)
                {
                    var next = new List<int>(Near(queue[q]));
                    next.Sort((a, b) =>
                    {
                        int byDegree = Near(a).Count.CompareTo(Near(b).Count);
                        return byDegree != 0 ? byDegree : a.CompareTo(b);
                    });
                    foreach (int j in next)
                    {
                        if (placed.ContainsKey(j)) continue;
                        placed[j] = queue.Count;
                        queue.Add(j);
                    }
                }

                int m = queue.Count, band = 0;
                foreach (var list in rowsOf.Values)
                {
                    if (list.Count < 2 || !placed.TryGetValue(list[0], out int p0)) continue;
                    int lo = p0, hi = p0;
                    foreach (int i in list)
                    {
                        int p = placed[i];
                        lo = Math.Min(lo, p);
                        hi = Math.Max(hi, p);
                    }

                    band = Math.Max(band, hi - lo);
                }

                if ((double)m * band * band > ChainWork) continue;
                var chain = NextChain(m, band);
                int leader = int.MaxValue;
                for (int p = 0; p < m; p++)
                {
                    chain.Rows[p] = queue[p];
                    leader = Math.Min(leader, queue[p]);
                }

                chain.Leader = leader;
                if (!Factor(chain))
                {
                    _chainCount--;   // redundant couplings (a closed loop of gears): left to the one-by-one passes
                    continue;
                }

                for (int p = 0; p < m; p++) _chainOf[chain.Rows[p]] = _chainCount - 1;
            }

            bool Rigid(int i) => _couplingRows[i].Half <= 0 && _couplingRows[i].Gamma <= 0;
        }

        private static int Body(ref CouplingRow r, int k) => k switch { 0 => r.B0, 1 => r.B1, 2 => r.B2, _ => r.B3 };

        private static Vec3 Lin(ref CouplingRow r, int k) => k switch { 0 => r.L0, 1 => r.L1, 2 => r.L2, _ => r.L3 };

        private static Vec3 Ang(ref CouplingRow r, int k) => k switch { 0 => r.A0, 1 => r.A1, 2 => r.A2, _ => r.A3 };

        /// <summary>The rows sharing a moving body with row i (each once, ascending).</summary>
        private List<int> Neighbours(int i, Dictionary<int, List<int>> rowsOf)
        {
            var result = new List<int>(2);
            ref var r = ref _couplingRows[i];
            for (int k = 0; k < r.Count; k++)
            {
                if (!rowsOf.TryGetValue(Body(ref r, k), out var list)) continue;
                foreach (int j in list)
                    if (j != i && !result.Contains(j)) result.Add(j);
            }

            result.Sort();
            return result;
        }

        private CouplingChain NextChain(int count, int band)
        {
            if (_chainCount == _chains.Count) _chains.Add(new CouplingChain());
            var c = _chains[_chainCount++];
            c.Count = count;
            c.Band = c.Shared = band;
            if (c.Rows.Length < count)
            {
                c.Rows = new int[count];
                c.Held = new bool[count];
            }

            if (c.R.Length < count)
            {
                c.R = new double[count];
                c.X = new double[count];
            }

            int size = count * (band + 1);
            if (c.Factor.Length < size) c.Factor = new double[size];
            return c;
        }

        /// <summary>K's entry between two rows: the effective inverse mass through the bodies they share.</summary>
        private double Coupled(ref CouplingRow a, ref CouplingRow b)
        {
            double k = 0;
            for (int i = 0; i < a.Count; i++)
            {
                int body = Body(ref a, i);
                for (int j = 0; j < b.Count; j++)
                {
                    if (Body(ref b, j) != body) continue;
                    ref var s = ref _state[body];
                    k += Lin(ref a, i).Dot(Lin(ref b, j)) * s.InvMass + Ang(ref a, i).Dot(s.InvI * Ang(ref b, j));
                }
            }

            return k;
        }

        /// <summary>Banded Cholesky of the chain's K (in place in its factor); false when K is singular (redundant rows), or with <paramref name="hold"/> without those rows.</summary>
        private bool Factor(CouplingChain ch, bool hold = false)
        {
            int n = ch.Count, b = ch.Band, w = b + 1;
            var f = ch.Factor;
            for (int i = 0; i < n; i++)
            {
                ref var ri = ref _couplingRows[ch.Rows[i]];
                ch.Held[i] = false;
                for (int j = Math.Max(0, i - b); j <= i; j++)
                {
                    ref var rj = ref _couplingRows[ch.Rows[j]];
                    double kij = Coupled(ref ri, ref rj) - (ch.Plain ? 0 : Through(ch.Rows[i], ch.Rows[j])), sum = kij;   // [tasiyici] less what the joints give back
                    for (int k = Math.Max(0, i - b); k < j; k++)
                        if (k >= j - b) sum -= f[i * w + (i - k)] * f[j * w + (j - k)];
                    if (i == j)
                    {
                        if (hold && !(sum > 1e-9 * ri.Own))
                        {
                            ch.Held[i] = true;
                            for (int k = 1; k <= Math.Min(i, b); k++) f[i * w + k] = 0;
                            f[i * w] = 1;
                            continue;
                        }

                        if (!(sum > 1e-9 * kij)) return false;   // what is left of it is rounding: the row repeats others
                        f[i * w] = Math.Sqrt(sum);
                    }
                    else if (ch.Held[j]) f[i * w + (i - j)] = 0;
                    else f[i * w + (i - j)] = sum / f[j * w];
                }
            }

            return true;
        }

        /// <summary>
        /// One pass over a chain: every row's error at once, K x = (ċ + β·C), then the soft step's impulses (or, relaxing,
        /// the rigid ones) applied together.
        /// </summary>
        private void SolveChain(CouplingChain ch, bool useBias, double biasRate, double massScale, double impulseScale)
        {
            int n = ch.Count, b = ch.Band, w = b + 1;
            var f = ch.Factor;
            var y = ch.R;
            for (int p = 0; p < n; p++)
            {
                ref var r = ref _couplingRows[ch.Rows[p]];
                double cdot = 0;
                if (r.Count > 0) cdot += Velocity(r.B0, r.L0, r.A0);
                if (r.Count > 1) cdot += Velocity(r.B1, r.L1, r.A1);
                if (r.Count > 2) cdot += Velocity(r.B2, r.L2, r.A2);
                if (r.Count > 3) cdot += Velocity(r.B3, r.L3, r.A3);
                if (useBias) AimAgain(ref r);   // [disli-donus]
                y[p] = ch.Held[p] ? 0 : useBias ? cdot + r.Aim + biasRate * r.Err : cdot;
            }

            // L y = rhs, then Lᵀ x = y
            for (int i = 0; i < n; i++)
            {
                double s = y[i];
                for (int k = Math.Max(0, i - b); k < i; k++) s -= f[i * w + (i - k)] * y[k];
                y[i] = s / f[i * w];
            }

            var x = ch.X;
            for (int i = n - 1; i >= 0; i--)
            {
                double s = y[i];
                for (int k = i + 1; k <= Math.Min(n - 1, i + b); k++) s -= f[k * w + (k - i)] * x[k];
                x[i] = s / f[i * w];
            }

            for (int p = 0; p < n; p++)
            {
                ref var r = ref _couplingRows[ch.Rows[p]];
                var c = r.Coupling;
                double lambda = ch.Held[p] ? (useBias ? -c.Impulse : 0) : useBias ? -massScale * x[p] - impulseScale * c.Impulse : -x[p];   // (one held lets go of what it bore)
                c.Impulse += lambda;
                c.StepImpulse += lambda;
                Apply(ref r, lambda);
                if (_throughAny && lambda != 0) HandOn(ch.Rows[p], lambda);   // [tasiyici] held by the joints at the pass's end
            }
        }
    }
}
