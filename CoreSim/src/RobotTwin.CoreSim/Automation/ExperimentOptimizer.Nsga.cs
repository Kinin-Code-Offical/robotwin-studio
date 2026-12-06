using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [tasarim-optimizasyon-2] NSGA-II: a population of designs bred over generations (binary tournaments on rank and crowding,
    /// simulated binary crossover, polynomial mutation in [0, 1] per variable), the next generation the parents and children's
    /// best fronts with the most spread-out designs kept. Constraints by constrained domination: a feasible design beats an
    /// infeasible one, two infeasible ones by how far outside. With a low-fidelity screen, twice the children are tried short
    /// and only the better half is run in full.
    /// </summary>
    public static partial class ExperimentOptimizer
    {
        internal static void Nsga2(OptimizeSpec spec, Random rng, int budget, Func<double[], int, bool, OptimizeResult.Trial> evaluate,
            IReadOnlyList<OptimizeObjective> objectives, OptimizeResult result, Action record)
        {
            int n = spec.Variables.Count;
            int size = Math.Max(4, spec.Population ?? Math.Max(8, 4 * n));
            if (size % 2 == 1) size++;
            double[] Key(OptimizeResult.Trial t) => t.Objectives.Select((x, k) => double.IsNaN(x) ? double.PositiveInfinity : Minimised(objectives[k], x)).ToArray();
            bool Dominates(OptimizeResult.Trial a, OptimizeResult.Trial b)
            {
                if (a.Class != b.Class) return a.Class < b.Class;
                if (a.Class == 1) return a.Violation < b.Violation;
                if (a.Class == 2) return false;
                var ka = Key(a);
                var kb = Key(b);
                bool better = false;
                for (int i = 0; i < ka.Length; i++)
                {
                    if (ka[i] > kb[i]) return false;
                    if (ka[i] < kb[i]) better = true;
                }

                return better;
            }

            var pop = new List<(double[] U, OptimizeResult.Trial T)>();
            for (int i = 0; i < size && result.Trials.Count < budget; i++)
            {
                var u = Enumerable.Range(0, n).Select(k => spec.Variables[k].Start is double s && i == 0
                    ? (s - spec.Variables[k].Min) / Math.Max(1e-12, spec.Variables[k].Max - spec.Variables[k].Min) : rng.NextDouble()).ToArray();
                pop.Add((u, evaluate(u, 1, false)));
            }

            result.Generations = 1;
            record();
            var (rank, crowd) = Sort(pop.Select(p => p.T).ToList(), Dominates, Key);
            for (int g = 2; result.Trials.Count < budget; g++)
            {
                int Tournament()
                {
                    int a = rng.Next(pop.Count), b = rng.Next(pop.Count);
                    if (rank[a] != rank[b]) return rank[a] < rank[b] ? a : b;
                    return crowd[a] >= crowd[b] ? a : b;
                }

                int want = spec.Fidelity != null ? 2 * size : size;
                var children = new List<double[]>();
                while (children.Count < want)
                {
                    var (c1, c2) = Cross(pop[Tournament()].U, pop[Tournament()].U, rng);
                    children.Add(Mutate(c1, rng));
                    if (children.Count < want) children.Add(Mutate(c2, rng));
                }

                var offspring = new List<(double[] U, OptimizeResult.Trial T)>();
                if (spec.Fidelity != null)
                {
                    // the short runs screen the children: the better half by their own ranking is run in full
                    var screened = new List<(double[] U, OptimizeResult.Trial T)>();
                    foreach (var c in children)
                    {
                        if (result.Trials.Count >= budget) break;
                        screened.Add((c, evaluate(c, g, true)));
                    }

                    var (sr, sc) = Sort(screened.Select(x => x.T).ToList(), Dominates, Key);
                    int keep = Math.Max(1, (int)Math.Round(screened.Count * Math.Max(0.1, Math.Min(1, spec.Fidelity.Keep))));
                    foreach (int i in Enumerable.Range(0, screened.Count).OrderBy(i => sr[i]).ThenByDescending(i => sc[i]).Take(Math.Min(keep, size)))
                    {
                        if (result.Trials.Count >= budget) break;
                        offspring.Add((screened[i].U, evaluate(screened[i].U, g, false)));
                    }
                }
                else
                    foreach (var c in children)
                    {
                        if (result.Trials.Count >= budget) break;
                        offspring.Add((c, evaluate(c, g, false)));
                    }

                var union = pop.Concat(offspring).ToList();
                var (ur, uc) = Sort(union.Select(x => x.T).ToList(), Dominates, Key);
                pop = Enumerable.Range(0, union.Count).OrderBy(i => ur[i]).ThenByDescending(i => uc[i]).Take(size).Select(i => union[i]).ToList();
                (rank, crowd) = Sort(pop.Select(p => p.T).ToList(), Dominates, Key);
                result.Generations = g;
                record();
            }

            result.Stop = "budget";
        }

        /// <summary>Fast non-dominated sorting: each trial's front (0 the best) and its crowding distance within the front.</summary>
        private static (int[] Rank, double[] Crowd) Sort(List<OptimizeResult.Trial> trials, Func<OptimizeResult.Trial, OptimizeResult.Trial, bool> dominates,
            Func<OptimizeResult.Trial, double[]> key)
        {
            int m = trials.Count;
            var rank = new int[m];
            var crowd = new double[m];
            var dominated = new List<int>[m];
            var count = new int[m];
            var fronts = new List<List<int>> { new List<int>() };
            for (int p = 0; p < m; p++)
            {
                dominated[p] = new List<int>();
                for (int q = 0; q < m; q++)
                {
                    if (p == q) continue;
                    if (dominates(trials[p], trials[q])) dominated[p].Add(q);
                    else if (dominates(trials[q], trials[p])) count[p]++;
                }

                if (count[p] == 0) fronts[0].Add(p);
            }

            for (int f = 0; fronts[f].Count > 0; f++)
            {
                var next = new List<int>();
                foreach (int p in fronts[f])
                {
                    rank[p] = f;
                    foreach (int q in dominated[p])
                        if (--count[q] == 0) next.Add(q);
                }

                fronts.Add(next);
            }

            foreach (var front in fronts.Where(x => x.Count > 0))
            {
                int k = key(trials[front[0]]).Length;
                for (int o = 0; o < k; o++)
                {
                    var sorted = front.OrderBy(i => key(trials[i])[o]).ToList();
                    double lo = key(trials[sorted[0]])[o], hi = key(trials[sorted[sorted.Count - 1]])[o];
                    crowd[sorted[0]] = crowd[sorted[sorted.Count - 1]] = double.PositiveInfinity;
                    if (!(hi > lo) || double.IsInfinity(hi - lo)) continue;
                    for (int j = 1; j + 1 < sorted.Count; j++)
                        crowd[sorted[j]] += (key(trials[sorted[j + 1]])[o] - key(trials[sorted[j - 1]])[o]) / (hi - lo);
                }
            }

            return (rank, crowd);
        }

        /// <summary>Simulated binary crossover (η = 15) in [0, 1], each variable with probability one half.</summary>
        private static (double[], double[]) Cross(double[] a, double[] b, Random rng)
        {
            const double eta = 15;
            var c1 = (double[])a.Clone();
            var c2 = (double[])b.Clone();
            for (int i = 0; i < a.Length; i++)
            {
                if (rng.NextDouble() > 0.5 || Math.Abs(a[i] - b[i]) < 1e-14) continue;
                double u = rng.NextDouble();
                double beta = u <= 0.5 ? Math.Pow(2 * u, 1 / (eta + 1)) : Math.Pow(1 / (2 * (1 - u)), 1 / (eta + 1));
                c1[i] = Clamp01(0.5 * ((1 + beta) * a[i] + (1 - beta) * b[i]));
                c2[i] = Clamp01(0.5 * ((1 - beta) * a[i] + (1 + beta) * b[i]));
            }

            return (c1, c2);
        }

        /// <summary>Polynomial mutation (η = 20), each variable with probability 1/n.</summary>
        private static double[] Mutate(double[] x, Random rng)
        {
            const double eta = 20;
            var y = (double[])x.Clone();
            for (int i = 0; i < y.Length; i++)
            {
                if (rng.NextDouble() > 1.0 / y.Length) continue;
                double u = rng.NextDouble();
                double d = u < 0.5 ? Math.Pow(2 * u, 1 / (eta + 1)) - 1 : 1 - Math.Pow(2 * (1 - u), 1 / (eta + 1));
                y[i] = Clamp01(y[i] + d);
            }

            return y;
        }

        private static double Clamp01(double v) => Math.Max(0, Math.Min(1, v));
    }
}
