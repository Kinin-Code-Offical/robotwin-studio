using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[ai-optimizasyon] A design value the optimizer may change, within its bounds.</summary>
    public sealed class OptimizeVariable
    {
        /// <summary>What it sets, as an experiment's factor does ("Kutu.z", "Motor.rpm", "environment.Friction").</summary>
        public string Target { get; set; } = "";

        public double Min { get; set; }

        public double Max { get; set; }

        /// <summary>Whole numbers only (a count of teeth, of cells).</summary>
        public bool Integer { get; set; }

        /// <summary>Where the search starts; the middle of the bounds when not given.</summary>
        public double? Start { get; set; }

        /// <summary>[tasarim-optimizasyon-2] A choice among values instead of a range (a library part, a material, a motor): the
        /// search picks one of them by its place in the list.</summary>
        public List<string> Choices { get; set; } = new List<string>();
    }

    public sealed class OptimizeRobust
    {
        public int Runs { get; set; } = 8;
        public Dictionary<string, double> Tolerances { get; set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        /// <summary>"worst" or "mean_k_sigma".</summary>
        public string Reduce { get; set; } = "worst";

        public double K { get; set; } = 2;
    }

    public sealed class OptimizeFidelity
    {
        public double Duration { get; set; } = 1;
        public double Keep { get; set; } = 0.5;
    }

    /// <summary>[ai-optimizasyon] What a design is judged by: a metric made as small or as large as it goes, or brought to a value.</summary>
    public sealed class OptimizeObjective
    {
        /// <summary>The metric by its name (or its source when it has none).</summary>
        public string Metric { get; set; } = "";

        /// <summary>"min", "max" or "target" (then <see cref="Target"/>: |value − target| made small).</summary>
        public string Goal { get; set; } = "min";

        public double? Target { get; set; }
    }

    /// <summary>
    /// [ai-optimizasyon] An optimization on a world: the variables and their bounds, the metrics measured in every trial as an
    /// experiment measures them (their acceptance criteria are the design's constraints), what is optimized, how many trials
    /// it may take and how it searches (CMA-ES, or random for a baseline).
    /// </summary>
    public sealed class OptimizeSpec
    {
        public string Name { get; set; } = NewNames.Of("Optimizasyon");   // [api-metin]
        public string? WorldFile { get; set; }
        public double Duration { get; set; } = 5;
        public double SampleInterval { get; set; } = 0.01;

        /// <summary>Seeded runs per trial, their metrics averaged: more than one when the run has noise in it.</summary>
        public int Repeats { get; set; } = 1;

        public int Seed { get; set; } = 1;
        public bool Tolerances { get; set; }
        public bool Firmware { get; set; } = true;
        public List<ExperimentMetric> Metrics { get; set; } = new List<ExperimentMetric>();
        public List<OptimizeVariable> Variables { get; set; } = new List<OptimizeVariable>();

        /// <summary>The objectives: the search follows the first; with more than one, the tried designs' Pareto front is given too.</summary>
        public List<OptimizeObjective> Objectives { get; set; } = new List<OptimizeObjective>();

        /// <summary>One objective, as a shorter way to give it.</summary>
        public OptimizeObjective? Objective { get; set; }

        /// <summary>The most trials it may take.</summary>
        public int Budget { get; set; } = 40;

        /// <summary>"cmaes" (default), "bayes" (few trials of a slow run: a Gaussian process and the expected improvement), "nsga2" (several objectives: a Pareto front bred over generations) or "random".</summary>
        public string Method { get; set; } = "cmaes";

        /// <summary>Trials per CMA-ES generation (4 + 3·ln n when not given); NSGA-II's population (4 n, at least 8).</summary>
        public int? Population { get; set; }

        /// <summary>[tasarim-optimizasyon-2] A design judged against its manufacturing tolerances: each trial run <c>Runs</c> times
        /// with the variables moved within ± their tolerance, its objectives the worst of them or the mean plus K σ.</summary>
        public OptimizeRobust? Robust { get; set; }

        /// <summary>[tasarim-optimizasyon-2] A low-fidelity screen (NSGA-II): children first run for <c>Duration</c> seconds,
        /// the better <c>Keep</c> share of them run in full.</summary>
        public OptimizeFidelity? Fidelity { get; set; }

        public string? MadeWith { get; set; }

        /// <summary>[per-surec] As <see cref="ExperimentSpec.Clock"/>.</summary>
        public double? Clock { get; set; }

        public IReadOnlyList<OptimizeObjective> AllObjectives() =>
            Objectives.Count > 0 ? Objectives : Objective != null ? new[] { Objective } : Array.Empty<OptimizeObjective>();

        internal ExperimentSpec ToExperiment() => new ExperimentSpec
        {
            Name = Name, Duration = Duration, SampleInterval = SampleInterval, Repeats = Math.Max(1, Repeats), Seed = Seed, Clock = Clock, Tolerances = Tolerances,
            Firmware = Firmware, Metrics = Metrics,
            Factors = Variables.Select(v => new ExperimentFactor { Target = v.Target, Values = new List<string> { Text(v.Min), Text(v.Max) } }).ToList(),
        };

        internal static string Text(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public string ToJson() => JsonSerializer.Serialize(this, Json);

        public static OptimizeSpec FromJson(string json) => JsonSerializer.Deserialize<OptimizeSpec>(json, Json) ?? new OptimizeSpec();
    }

    /// <summary>[ai-optimizasyon] What an optimization gave: every trial, the best design, the progress and the Pareto front.</summary>
    public sealed partial class OptimizeResult
    {
        public sealed class Trial
        {
            public int Index { get; internal set; }
            public int Generation { get; internal set; }
            public double[] X { get; internal set; } = Array.Empty<double>();
            public double[] Values { get; internal set; } = Array.Empty<double>();

            /// <summary>Each objective's own number: the metric, or its distance from a target.</summary>
            public double[] Objectives { get; internal set; } = Array.Empty<double>();

            public bool Feasible { get; internal set; }

            /// <summary>How far outside its criteria it fell (0 when feasible), summed over the metrics as a share of each bound.</summary>
            public double Violation { get; internal set; }

            public string Missed { get; internal set; } = "";
            public string Error { get; internal set; } = "";

            /// <summary>[tasarim-optimizasyon-2] "low" for a screening run (short, not a result), "high" otherwise.</summary>
            public string Fidelity { get; internal set; } = "high";

            /// <summary>0 a feasible design with its objective, 1 one outside its criteria, 2 one that gave no number.</summary>
            internal int Class => Error.Length > 0 || Objectives.Length == 0 || double.IsNaN(Objectives[0]) ? 2 : Feasible ? 0 : 1;
        }

        public OptimizeSpec Spec { get; internal set; } = new OptimizeSpec();
        public List<string> Metrics { get; } = new List<string>();
        public List<Trial> Trials { get; } = new List<Trial>();
        public Trial? Best { get; internal set; }
        public List<Trial> Pareto { get; } = new List<Trial>();

        /// <summary>The best objective found by the end of each generation (NaN while nothing feasible was).</summary>
        public List<double> History { get; } = new List<double>();

        public int Generations { get; internal set; }

        /// <summary>[tasarim-optimizasyon-2] How each variable goes with each objective over the full-fidelity trials (Spearman ρ).</summary>
        public List<(string Variable, string Objective, double Rho)> Sensitivity { get; } = new List<(string, string, double)>();

        public bool Converged { get; internal set; }
        public string Stop { get; internal set; } = "";
        public TimeSpan Elapsed { get; internal set; }

        /// <summary>trials.csv, optimize.json and report.md in a folder; their paths.</summary>
        public IReadOnlyList<string> Save(string folder, string world)
        {
            Directory.CreateDirectory(folder);
            var inv = CultureInfo.InvariantCulture;
            static string Csv(string s) => s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            string N(double v) => double.IsNaN(v) ? "" : v.ToString("G9", inv);
            var sb = new StringBuilder("trial,generation");
            foreach (var v in Spec.Variables) sb.Append(',').Append(Csv(v.Target));
            foreach (var m in Metrics) sb.Append(',').Append(Csv(m));
            sb.Append(",objective,feasible,violation,missed,error\n");
            foreach (var t in Trials)
            {
                sb.Append(t.Index).Append(',').Append(t.Generation);
                foreach (var x in t.X) sb.Append(',').Append(N(x));
                foreach (var x in t.Values) sb.Append(',').Append(N(x));
                sb.Append(',').Append(N(t.Objectives.Length > 0 ? t.Objectives[0] : double.NaN)).Append(',').Append(t.Feasible ? "true" : "false")
                  .Append(',').Append(N(t.Violation)).Append(',').Append(Csv(t.Missed)).Append(',').Append(Csv(t.Error)).Append('\n');
            }

            var files = new List<string>();
            string trials = Path.Combine(folder, "trials.csv"), spec = Path.Combine(folder, "optimize.json"), report = Path.Combine(folder, "report.md");
            File.WriteAllText(trials, sb.ToString());
            File.WriteAllText(spec, Spec.ToJson());
            File.WriteAllText(report, Report(world));
            files.Add(trials);
            files.Add(spec);
            files.Add(report);
            if (Pareto.Count > 0)
            {
                string chart = Path.Combine(folder, "pareto.svg");
                File.WriteAllText(chart, ParetoSvg());
                files.Add(chart);
            }

            return files;
        }

        /// <summary>The best design, how the search went and the Pareto front, in Markdown.</summary>
        public string Report(string world)
        {
            var inv = CultureInfo.InvariantCulture;
            string N(double v) => double.IsNaN(v) ? "—" : v.ToString("G6", inv);
            var objectives = Spec.AllObjectives();
            var sb = new StringBuilder();
            sb.Append("# ").Append(Spec.Name).Append("\n\n");
            sb.Append("World: ").Append(world).Append(". Method: ").Append(Spec.Method).Append(", ").Append(Trials.Count).Append(" trials in ")
              .Append(Generations).Append(" generations (").Append(Stop).Append("), ").Append(Elapsed.TotalSeconds.ToString("0.#", inv)).Append(" s.");
            if (Spec.MadeWith != null) sb.Append(" Made with ").Append(Spec.MadeWith).Append('.');
            sb.Append("\n\n## Objective\n\n");
            foreach (var o in objectives)
                sb.Append("- ").Append(o.Goal == "target" ? "bring " + o.Metric + " to " + N(o.Target ?? double.NaN) : o.Goal + "imise " + o.Metric).Append('\n');
            var criteria = Spec.Metrics.Where(m => !string.IsNullOrWhiteSpace(m.Accept)).ToList();
            if (criteria.Count > 0)
            {
                sb.Append("\nConstraints: ");
                sb.Append(string.Join(", ", criteria.Select(m => (string.IsNullOrWhiteSpace(m.Name) ? m.Source : m.Name) + " " + m.Accept))).Append('\n');
            }

            sb.Append("\n## Best design\n\n");
            if (Best == null) sb.Append("No trial gave a number.\n");
            else
            {
                sb.Append("Trial ").Append(Best.Index).Append(Best.Feasible ? "" : " (no trial met every criterion; this one came closest)").Append(".\n\n| | |\n|---|---|\n");
                for (int i = 0; i < Spec.Variables.Count; i++) sb.Append("| ").Append(Spec.Variables[i].Target).Append(" | ").Append(N(Best.X[i])).Append(" |\n");
                for (int i = 0; i < Metrics.Count; i++) sb.Append("| ").Append(Metrics[i]).Append(" | ").Append(N(Best.Values[i])).Append(" |\n");
            }

            sb.Append("\n## Progress\n\n| Generation | Best objective |\n|---|---|\n");
            for (int g = 0; g < History.Count; g++) sb.Append("| ").Append(g + 1).Append(" | ").Append(N(History[g])).Append(" |\n");
            if (Pareto.Count > 0)
            {
                sb.Append("\n## Pareto front\n\nThe tried designs no other beats in every objective.\n\n![Pareto front](pareto.svg)\n\n| Trial |");
                foreach (var v in Spec.Variables) sb.Append(' ').Append(v.Target).Append(" |");
                foreach (var o in objectives) sb.Append(' ').Append(o.Metric).Append(" |");
                sb.Append('\n').Append(string.Concat(Enumerable.Repeat("|---", 1 + Spec.Variables.Count + objectives.Count))).Append("|\n");
                foreach (var t in Pareto)
                {
                    sb.Append("| ").Append(t.Index).Append(" |");
                    foreach (var x in t.X) sb.Append(' ').Append(N(x)).Append(" |");
                    foreach (var o in objectives) sb.Append(' ').Append(N(t.Values[Metrics.IndexOf(MetricName(Spec, o))])).Append(" |");
                    sb.Append('\n');
                }
            }

            return sb.ToString();
        }

        internal static string MetricName(OptimizeSpec spec, OptimizeObjective o)
        {
            var m = ExperimentOptimizer.FindMetric(spec, o.Metric);
            return m == null ? o.Metric : string.IsNullOrWhiteSpace(m.Name) ? m.Reduce + " " + m.Source : m.Name;
        }
    }

    /// <summary>
    /// [ai-optimizasyon] Searches a world's design values for the best by an objective, every trial run as an experiment runs
    /// it (a fresh copy of the world, the values set, the metrics measured and judged). The search is CMA-ES (the covariance
    /// matrix adaptation evolution strategy): it learns which way and how far to step from the trials it ranks, so it needs no
    /// gradient and copes with noise, coupled variables and runs that fail. A design outside a metric's criterion ranks after
    /// every one inside them (the nearer the better), so the criteria are the design's constraints.
    /// </summary>
    public static partial class ExperimentOptimizer
    {
        public static OptimizeResult Run(OptimizeSpec spec, WorldDocument world, IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default)
        {
            var problems = Validate(spec, world);
            if (problems.Count > 0) throw new ExperimentSpecException(problems);
            spec.Clock ??= RunnerOptions.Now;
            spec.MadeWith = BuildInfo.Line;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var exp = spec.ToExperiment();
            var result = new OptimizeResult { Spec = spec };
            result.Metrics.AddRange(spec.Metrics.Select(m => string.IsNullOrWhiteSpace(m.Name) ? m.Reduce + " " + m.Source : m.Name));
            var objectives = spec.AllObjectives();
            var objectiveIndex = objectives.Select(o => spec.Metrics.IndexOf(FindMetric(spec, o.Metric)!)).ToArray();
            var criteria = spec.Metrics.Select(m => string.IsNullOrWhiteSpace(m.Accept) ? null : AcceptCriterion.Parse(m.Accept!)).ToList();
            string json = world.ToJson();
            int n = spec.Variables.Count, budget = spec.Budget;
            var rng = new Random(spec.Seed);

            // in [0, 1] per variable: the search steps alike in every one whatever its unit
            double[] Real(double[] u) => u.Select((x, i) =>
            {
                var v = spec.Variables[i];
                if (v.Choices.Count > 0) return Math.Min(v.Choices.Count - 1, Math.Floor(Math.Max(0, Math.Min(1, x)) * v.Choices.Count));   // the choice's place
                double r = v.Min + Math.Max(0, Math.Min(1, x)) * (v.Max - v.Min);
                return v.Integer ? Math.Round(r) : r;
            }).ToArray();
            string Text(int i, double x) => spec.Variables[i].Choices.Count > 0 ? spec.Variables[i].Choices[(int)x] : OptimizeSpec.Text(x);
            var lowExp = spec.Fidelity != null ? ExperimentSpec.FromJson(exp.ToJson()) : null;
            if (lowExp != null) lowExp.Duration = Math.Max(1e-3, spec.Fidelity!.Duration);

            OptimizeResult.Trial Evaluate(double[] u, int generation, bool low = false)
            {
                cancel.ThrowIfCancellationRequested();
                var t = new OptimizeResult.Trial { Index = result.Trials.Count + 1, Generation = generation, X = Real(u), Fidelity = low ? "low" : "high" };
                var robust = spec.Robust;
                var perRun = new List<double[]>();
                var jitter = new Random(unchecked(spec.Seed * 7919 + t.Index * 104729));
                var sums = new double[spec.Metrics.Count];
                var counts = new int[spec.Metrics.Count];
                var missed = new List<string>();
                double violation = 0;
                int repeats = robust != null ? Math.Max(1, robust.Runs) : Math.Max(1, spec.Repeats);
                try
                {
                    for (int r = 0; r < repeats; r++)
                    {
                        var w = world.Rehydrate(json);   // [terrain] with its ground
                        for (int i = 0; i < n; i++)
                        {
                            double x = t.X[i];
                            // [tasarim-optimizasyon-2] a robust trial: the variable as made, somewhere within its tolerance
                            if (robust != null && spec.Variables[i].Choices.Count == 0 && robust.Tolerances.TryGetValue(spec.Variables[i].Target, out double tol) && r > 0)
                                x += (2 * jitter.NextDouble() - 1) * tol;
                            ExperimentRunner.Apply(w, spec.Variables[i].Target, Text(i, x));
                        }

                        var values = ExperimentRunner.Measure(w, low ? lowExp! : exp, spec.Seed + r, cancel);
                        perRun.Add(values);
                        for (int m = 0; m < values.Length; m++)
                        {
                            if (!double.IsNaN(values[m]))
                            {
                                sums[m] += values[m];
                                counts[m]++;
                            }

                            if (criteria[m] is not { } k || k.Holds(values[m])) continue;
                            violation += Outside(k, values[m]) / repeats;
                            if (r == 0) missed.Add(result.Metrics[m] + " " + (double.IsNaN(values[m]) ? "—" : values[m].ToString("G6", CultureInfo.InvariantCulture)) + " (" + k.Text + ")");
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    t.Error = ex.Message;
                }

                t.Values = sums.Select((s, m) => counts[m] > 0 ? s / counts[m] : double.NaN).ToArray();
                t.Objectives = objectives.Select((o, k) =>
                {
                    if (robust == null || perRun.Count < 2) return Score(o, t.Values[objectiveIndex[k]]);
                    // the worst of the runs (or the mean K σ towards worse), in the objective's own direction
                    var scores = perRun.Select(v => Minimised(o, Score(o, v[objectiveIndex[k]]))).Where(x => !double.IsNaN(x)).ToList();
                    if (scores.Count == 0) return double.NaN;
                    double mean = scores.Average(), sd = Math.Sqrt(scores.Sum(x => (x - mean) * (x - mean)) / Math.Max(1, scores.Count - 1));
                    double worst = string.Equals(robust.Reduce, "mean_k_sigma", StringComparison.OrdinalIgnoreCase) ? mean + robust.K * sd : scores.Max();
                    return o.Goal == "max" ? -worst : worst;
                }).ToArray();
                t.Violation = violation;
                t.Feasible = t.Error.Length == 0 && violation == 0;
                t.Missed = string.Join("; ", missed);
                result.Trials.Add(t);
                progress?.Report((result.Trials.Count, budget));
                return t;
            }

            var ranked = Comparer<OptimizeResult.Trial>.Create((a, b) =>
            {
                int c = a.Class.CompareTo(b.Class);
                if (c != 0) return c;
                c = a.Class switch
                {
                    0 => Minimised(objectives[0], a.Objectives[0]).CompareTo(Minimised(objectives[0], b.Objectives[0])),
                    1 => a.Violation.CompareTo(b.Violation),
                    _ => 0,
                };
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });

            void Record()
            {
                result.Best = result.Trials.Where(t => t.Fidelity != "low").OrderBy(t => t, ranked).FirstOrDefault();
                result.History.Add(result.Best != null && result.Best.Class == 0 ? result.Best.Objectives[0] : double.NaN);
            }

            if (spec.Method == "random")
            {
                // a baseline: as many trials, each anywhere within the bounds
                int per = Math.Max(4, spec.Population ?? 10);
                for (int g = 1; result.Trials.Count < budget; g++)
                {
                    for (int k = 0; k < per && result.Trials.Count < budget; k++) Evaluate(Enumerable.Range(0, n).Select(_ => rng.NextDouble()).ToArray(), g);
                    result.Generations = g;
                    Record();
                }

                result.Stop = "budget";
            }
            else if (spec.Method == "bayes")
            {
                Bayes(spec, rng, budget, (u, g) => Evaluate(u, g), objectives[0], result, Record);
            }
            else if (spec.Method == "nsga2")
            {
                Nsga2(spec, rng, budget, (u, g, low) => Evaluate(u, g, low), objectives, result, Record);   // [tasarim-optimizasyon-2]
            }
            else
            {
                Cmaes(spec, rng, budget, (u, g) => Evaluate(u, g), ranked, result, Record);
            }

            // the designs no other beats in every objective (all of them made smaller-is-better)
            if (objectives.Count > 1)
            {
                var feasible = result.Trials.Where(t => t.Class == 0 && t.Fidelity != "low" && t.Objectives.All(x => !double.IsNaN(x))).ToList();
                double[] Key(OptimizeResult.Trial t) => t.Objectives.Select((x, k) => Minimised(objectives[k], x)).ToArray();
                result.Pareto.AddRange(ParetoFront(feasible.Select(Key).ToList()).Select(i => feasible[i]).OrderBy(t => Key(t)[0]));
            }

            // [tasarim-optimizasyon-2] which variable moves which objective, over the trials run in full
            var full = result.Trials.Where(t => t.Fidelity != "low" && t.Class != 2).ToList();
            if (full.Count >= 3)
                for (int i = 0; i < n; i++)
                    for (int k = 0; k < objectives.Count; k++)
                        result.Sensitivity.Add((spec.Variables[i].Target, objectives[k].Metric,
                            ExperimentSampling.Spearman(full.Select(t => t.X[i]).ToList(), full.Select(t => t.Objectives[k]).ToList())));

            result.Elapsed = watch.Elapsed;
            return result;
        }

        /// <summary>The indices of the points no other one is at least as good as in every coordinate and better in one (all minimised).</summary>
        internal static List<int> ParetoFront(IReadOnlyList<double[]> points)
        {
            var front = new List<int>();
            for (int i = 0; i < points.Count; i++)
            {
                bool dominated = false;
                for (int j = 0; j < points.Count && !dominated; j++)
                {
                    if (i == j) continue;
                    bool noWorse = true, better = false;
                    for (int k = 0; k < points[i].Length; k++)
                    {
                        if (points[j][k] > points[i][k]) noWorse = false;
                        if (points[j][k] < points[i][k]) better = true;
                    }

                    dominated = noWorse && better;
                }

                if (!dominated) front.Add(i);
            }

            return front;
        }

        /// <summary>An objective's number as given back: the metric itself, or its distance from the target.</summary>
        private static double Score(OptimizeObjective o, double value) => o.Goal == "target" ? Math.Abs(value - (o.Target ?? 0)) : value;

        /// <summary>The same made smaller-is-better for ranking.</summary>
        private static double Minimised(OptimizeObjective o, double score) => o.Goal == "max" ? -score : score;

        /// <summary>How far a value lies outside a criterion, as a share of the bound it passed; a value that never came, 1.</summary>
        private static double Outside(AcceptCriterion k, double v)
        {
            if (double.IsNaN(v)) return 1;
            double bound = v < k.Low ? k.Low : k.High;
            return Math.Abs(v - bound) / Math.Max(Math.Abs(bound), 1e-3) + 1e-9;   // a hair above 0: an open bound's own value is outside
        }

        internal static ExperimentMetric? FindMetric(OptimizeSpec spec, string name) =>
            spec.Metrics.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? spec.Metrics.FirstOrDefault(m => string.IsNullOrWhiteSpace(m.Name) && string.Equals(m.Source, name, StringComparison.OrdinalIgnoreCase));

        public static List<Told> Validate(OptimizeSpec spec, WorldDocument world)
        {
            var problems = new List<Told>();
            if (spec.Variables.Count == 0) problems.Add(("Değiştirilecek bir değişken yok: en az bir değişken (target, min, max) ekleyin.", "Nothing to change: add at least one variable (target, min, max)."));
            if (spec.Variables.Count > 30) problems.Add(("En çok 30 değişken.", "At most 30 variables."));
            foreach (var v in spec.Variables)
            {
                if (v.Choices.Count > 0)
                {
                    (v.Min, v.Max) = (0, Math.Max(1, v.Choices.Count - 1));   // [tasarim-optimizasyon-2] a choice's place
                    continue;
                }

                if (!double.IsFinite(v.Min) || !double.IsFinite(v.Max) || !(v.Min < v.Max)) problems.Add(($"Değişken '{v.Target}': min, max'tan küçük iki sayı olmalı.", $"Variable '{v.Target}': min and max must be two numbers, min the smaller."));
                else if (v.Start is double s && (s < v.Min || s > v.Max)) problems.Add(($"Değişken '{v.Target}': başlangıç ({s}) sınırların içinde olmalı.", $"Variable '{v.Target}': its start ({s}) must be within the bounds."));
            }

            var objectives = spec.AllObjectives();
            if (objectives.Count == 0) problems.Add(("Hedef yok: objective {metric, goal: min | max | target} verin.", "No objective: give objective {metric, goal: min | max | target}."));
            foreach (var o in objectives)
            {
                if (FindMetric(spec, o.Metric) == null) problems.Add(($"Hedef '{o.Metric}' ölçütlerden biri değil.", $"The objective '{o.Metric}' is not one of the metrics."));
                if (o.Goal != "min" && o.Goal != "max" && o.Goal != "target") problems.Add(($"Hedef '{o.Metric}': goal min, max ya da target olmalı.", $"Objective '{o.Metric}': its goal must be min, max or target."));
                if (o.Goal == "target" && !(o.Target is double t && double.IsFinite(t))) problems.Add(($"Hedef '{o.Metric}': target bir sayı olmalı.", $"Objective '{o.Metric}': its target must be a number."));
            }

            if (spec.Budget < 1 || spec.Budget > 5000) problems.Add(("Deneme sayısı (budget) 1 … 5000 olmalı.", "The number of trials (budget) must be 1 … 5000."));
            if (spec.Method != "cmaes" && spec.Method != "bayes" && spec.Method != "random" && spec.Method != "nsga2") problems.Add(("Yöntem cmaes, bayes, nsga2 ya da random olmalı.", "The method must be cmaes, bayes, nsga2 or random."));
            if (spec.Population is int pop && (pop < 2 || pop > 500)) problems.Add(("Nüfus (population) 2 … 500 olmalı.", "The population must be 2 … 500."));
            // the rest as an experiment checks it: the run's numbers, every variable at both bounds, every metric found
            if (spec.Variables.All(v => double.IsFinite(v.Min) && double.IsFinite(v.Max))) problems.AddRange(ExperimentRunner.Validate(spec.ToExperiment(), world));
            return problems;
        }

        // ------------------------------------------------------------------ CMA-ES

        /// <summary>
        /// (μ/μ_w, λ)-CMA-ES as Hansen's tutorial gives it, in the unit cube (a step out of it is pulled back to its face): the
        /// mean moves to the weighted best half, the covariance learns from the evolution path and the best steps (rank-one and
        /// rank-μ updates), the step size follows the conjugate path's length.
        /// </summary>
        private static void Cmaes(OptimizeSpec spec, Random rng, int budget, Func<double[], int, OptimizeResult.Trial> evaluate,
            IComparer<OptimizeResult.Trial> ranked, OptimizeResult result, Action record)
        {
            int n = spec.Variables.Count;
            int lambda = Math.Max(2, spec.Population ?? 4 + (int)Math.Floor(3 * Math.Log(n)));
            int mu = Math.Max(1, lambda / 2);
            var weights = Enumerable.Range(1, mu).Select(i => Math.Log(mu + 0.5) - Math.Log(i)).ToArray();
            double wsum = weights.Sum();
            for (int i = 0; i < mu; i++) weights[i] /= wsum;
            double mueff = 1 / weights.Sum(w => w * w);
            double cc = (4 + mueff / n) / (n + 4 + 2 * mueff / n);
            double cs = (mueff + 2) / (n + mueff + 5);
            double c1 = 2 / ((n + 1.3) * (n + 1.3) + mueff);
            double cmu = Math.Min(1 - c1, 2 * (mueff - 2 + 1 / mueff) / ((n + 2) * (n + 2) + mueff));
            double damps = 1 + 2 * Math.Max(0, Math.Sqrt((mueff - 1) / (n + 1)) - 1) + cs;
            double chiN = Math.Sqrt(n) * (1 - 1.0 / (4 * n) + 1.0 / (21.0 * n * n));

            var mean = spec.Variables.Select(v => v.Start is double s ? (s - v.Min) / (v.Max - v.Min) : 0.5).ToArray();
            double sigma = spec.Variables.Any(v => v.Start != null) ? 0.2 : 0.3;
            var C = Identity(n);
            var B = Identity(n);
            var D = Enumerable.Repeat(1.0, n).ToArray();
            var invSqrtC = Identity(n);
            var pc = new double[n];
            var ps = new double[n];
            int evaluated = 0;
            result.Stop = "budget";
            for (int g = 1; evaluated < budget; g++)
            {
                var trials = new List<(double[] U, OptimizeResult.Trial T)>();
                for (int k = 0; k < lambda && evaluated < budget; k++, evaluated++)
                {
                    var z = Enumerable.Range(0, n).Select(_ => Gaussian(rng)).ToArray();
                    var y = new double[n];
                    for (int i = 0; i < n; i++)
                        for (int j = 0; j < n; j++) y[i] += B[i, j] * D[j] * z[j];
                    var u = mean.Select((m, i) => Math.Max(0, Math.Min(1, m + sigma * y[i]))).ToArray();
                    trials.Add((u, evaluate(u, g)));
                }

                result.Generations = g;
                record();
                if (trials.Count < lambda) break;   // the budget ran out inside the generation

                var best = trials.OrderBy(t => t.T, ranked).Take(mu).Select(t => t.U).ToList();
                var old = mean;
                mean = new double[n];
                for (int k = 0; k < mu; k++)
                    for (int i = 0; i < n; i++) mean[i] += weights[k] * best[k][i];
                var yw = mean.Select((m, i) => (m - old[i]) / sigma).ToArray();
                var cy = new double[n];
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++) cy[i] += invSqrtC[i, j] * yw[j];
                for (int i = 0; i < n; i++) ps[i] = (1 - cs) * ps[i] + Math.Sqrt(cs * (2 - cs) * mueff) * cy[i];
                double psNorm = Math.Sqrt(ps.Sum(x => x * x));
                bool hsig = psNorm / Math.Sqrt(1 - Math.Pow(1 - cs, 2.0 * evaluated / lambda)) / chiN < 1.4 + 2.0 / (n + 1);
                for (int i = 0; i < n; i++) pc[i] = (1 - cc) * pc[i] + (hsig ? Math.Sqrt(cc * (2 - cc) * mueff) * yw[i] : 0);
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                    {
                        double rankMu = 0;
                        for (int k = 0; k < mu; k++) rankMu += weights[k] * (best[k][i] - old[i]) / sigma * (best[k][j] - old[j]) / sigma;
                        C[i, j] = (1 - c1 - cmu) * C[i, j] + c1 * (pc[i] * pc[j] + (hsig ? 0 : cc * (2 - cc) * C[i, j])) + cmu * rankMu;
                    }

                sigma *= Math.Exp(cs / damps * (psNorm / chiN - 1));
                sigma = Math.Min(sigma, 1.0);
                Eigen(C, B, D);
                for (int i = 0; i < n; i++) D[i] = Math.Sqrt(Math.Max(D[i], 1e-30));
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                    {
                        double s = 0;
                        for (int k = 0; k < n; k++) s += B[i, k] / D[k] * B[j, k];
                        invSqrtC[i, j] = s;
                    }

                // steps a ten-thousandth of the bounds wide: nothing more to learn
                if (sigma * D.Max() < 1e-4)
                {
                    result.Converged = true;
                    result.Stop = "converged";
                    break;
                }
            }
        }

        private static double Gaussian(Random rng)
        {
            double a = 1 - rng.NextDouble(), b = rng.NextDouble();
            return Math.Sqrt(-2 * Math.Log(a)) * Math.Cos(2 * Math.PI * b);
        }

        private static double[,] Identity(int n)
        {
            var m = new double[n, n];
            for (int i = 0; i < n; i++) m[i, i] = 1;
            return m;
        }

        /// <summary>A symmetric matrix's eigenvalues (into values) and eigenvectors (vectors' columns), by cyclic Jacobi rotations.</summary>
        internal static void Eigen(double[,] matrix, double[,] vectors, double[] values)
        {
            int n = values.Length;
            var a = (double[,])matrix.Clone();
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++) vectors[i, j] = i == j ? 1 : 0;
            for (int sweep = 0; sweep < 100; sweep++)
            {
                double off = 0;
                for (int i = 0; i < n; i++)
                    for (int j = i + 1; j < n; j++) off += a[i, j] * a[i, j];
                if (off < 1e-30) break;
                for (int p = 0; p < n; p++)
                    for (int q = p + 1; q < n; q++)
                    {
                        if (Math.Abs(a[p, q]) < 1e-300) continue;
                        double theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                        double t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < n; k++)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq;
                            a[k, q] = s * akp + c * akq;
                        }

                        for (int k = 0; k < n; k++)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk;
                            a[q, k] = s * apk + c * aqk;
                        }

                        for (int k = 0; k < n; k++)
                        {
                            double vkp = vectors[k, p], vkq = vectors[k, q];
                            vectors[k, p] = c * vkp - s * vkq;
                            vectors[k, q] = s * vkp + c * vkq;
                        }
                    }
            }

            for (int i = 0; i < n; i++) values[i] = a[i, i];
        }
    }
}
