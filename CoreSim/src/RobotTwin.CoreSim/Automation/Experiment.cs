using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [experiment] A designed experiment on a world: the factors to vary (each over its values), how many seeded
    /// repeats of every combination, how long to run, and what to measure. Saved beside the results, so a run can be
    /// repeated exactly: same world, same values, same seeds.
    /// </summary>
    public sealed class ExperimentSpec
    {
        public string Name { get; set; } = NewNames.Of("Deney");   // [api-metin]

        /// <summary>The world file (.rwworld JSON) when the spec stands on its own; the host's open world otherwise.</summary>
        public string? WorldFile { get; set; }

        /// <summary>Simulated seconds per run, and how often the metrics are sampled.</summary>
        public double Duration { get; set; } = 5;

        public double SampleInterval { get; set; } = 0.01;

        /// <summary>Runs per combination, each with its own seed (sensor noise, tolerances, random()): Seed, Seed + 1, …</summary>
        public int Repeats { get; set; } = 3;

        public int Seed { get; set; } = 1;

        /// <summary>[per-surec] The Unix time (s) every run starts at (<see cref="RunnerOptions.Clock"/>): set when the experiment starts, and saved with it.</summary>
        public double? Clock { get; set; }

        /// <summary>Part values drawn from their tolerance bands in every run (Monte Carlo); off, each circuit's own setting holds.</summary>
        public bool Tolerances { get; set; }

        /// <summary>Run the boards' firmware (off: the circuit and the mechanics alone).</summary>
        public bool Firmware { get; set; } = true;

        public List<ExperimentFactor> Factors { get; set; } = new List<ExperimentFactor>();

        public List<ExperimentMetric> Metrics { get; set; } = new List<ExperimentMetric>();

        /// <summary>
        /// [d20-21] "grid" (every combination of the factors' levels), "random" or "latin" (Latin hypercube): then
        /// <see cref="Samples"/> runs' factors are drawn from each factor's distribution (Automation/ExperimentSampling.cs).
        /// </summary>
        public string Sampling { get; set; } = "grid";

        /// <summary>[d20-21] How many samples a random or Latin hypercube campaign draws (each run <see cref="Repeats"/> times).</summary>
        public int Samples { get; set; } = 100;

        /// <summary>
        /// [d20-21] Runs side by side on the cores, each on its own copy of the world; the results are the same and in the
        /// same order as one after the other. [per-deney] On unless asked otherwise: eight runs of the servo arm with its
        /// board's code took 12.0 s one after the other and 1.8 s side by side, every number the same to the bit.
        /// </summary>
        public bool Parallel { get; set; } = true;

        /// <summary>
        /// [gercek-checkpoint] A checkpoint (sim.checkpoint) every run starts from, each on its own copy of that state:
        /// experiments that branch from the same moment. <see cref="Duration"/> counts from it; the factors are then commands
        /// given at that moment ("actuator.&lt;name&gt;.voltage|duty|speed|torque|angle"), and every repeat would be the same
        /// run (the random generators are part of the state), so there is one.
        /// </summary>
        public string? FromCheckpoint { get; set; }

        /// <summary>
        /// [gpu-toplu-deney] Runs as a batch: on every core (not one kept free for the rest of the computer), and the result says
        /// how fast (runs a second, the speed-up over one core). A GPU path for the rigid bodies' step has a design of its own.
        /// </summary>
        public bool Batch { get; set; }

        /// <summary>
        /// [kosul-durdur] A run ends when this holds, as sim.run_until's "until" ({expr} | {event} | {any} | {all}); its metrics
        /// are taken up to then. Null: every run lasts <see cref="Duration"/>.
        /// </summary>
        public System.Text.Json.Nodes.JsonObject? StopWhen { get; set; }

        /// <summary>
        /// [d12-9] What ran it last: the program's version and commit, the system and the runtime (BuildInfo.Line), written
        /// with the results so they can be repeated with the same build; a spec that is run again gets the new one.
        /// </summary>
        public string? MadeWith { get; set; }

        /// <summary>
        /// [bilimsel-iz] The last run's record (Provenance): its id, the build, the world's and its inputs' SHA-256, the seed and
        /// the result's SHA-256; experiment.replay checks the world against it and says whether the result came out the same.
        /// </summary>
        public System.Text.Json.Nodes.JsonObject? Provenance { get; set; }

        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public string ToJson() => JsonSerializer.Serialize(this, Json);

        public static ExperimentSpec FromJson(string json) => JsonSerializer.Deserialize<ExperimentSpec>(json, Json) ?? new ExperimentSpec();
    }

    /// <summary>
    /// [experiment] One factor: what it sets and the values it takes. <see cref="Target"/> is
    /// "environment.&lt;setting&gt;" (AmbientC, Gravity, Friction, WindX …), "&lt;object&gt;.&lt;parameter&gt;" (a part's
    /// parameter by its key: "rpm", "fault_value" …), "&lt;object&gt;.x|y|z|roll|pitch|yaw" (its placed pose, m and degrees) or
    /// "&lt;object&gt;.mass" (kg); an object by its name or id. Values are listed, or a range From–To in Steps.
    /// </summary>
    public sealed class ExperimentFactor
    {
        public string Target { get; set; } = "";

        public List<string> Values { get; set; } = new List<string>();

        public double? From { get; set; }

        public double? To { get; set; }

        public int Steps { get; set; } = 3;

        /// <summary>
        /// [d20-21] In a sampled campaign: "uniform" between From and To, "log" (log-uniform, both ends above 0), "normal" (From
        /// and To its 95 % band); a factor with listed values draws one of them.
        /// </summary>
        public string Distribution { get; set; } = "uniform";

        /// <summary>[monte-carlo-dunya] A manufacturing tolerance: the nominal value and its ± band (absolute, or a percentage of
        /// the nominal); the band is the distribution's 95 % (normal) or its whole range (uniform). From and To win when given.</summary>
        public double? Nominal { get; set; }

        public double? Tolerance { get; set; }
        public double? TolerancePercent { get; set; }

        public IReadOnlyList<string> Levels()
        {
            if (Values.Count > 0) return Values;
            double? from = From, to = To;
            if (from == null && to == null && Nominal is double nom)   // [monte-carlo-dunya] the tolerance band's ends
            {
                double tol = Tolerance ?? (TolerancePercent is double pct ? Math.Abs(nom) * pct / 100 : 0);
                (from, to) = (nom - tol, nom + tol);
            }

            if (from is not double a || to is not double b) return Array.Empty<string>();
            int n = Math.Max(1, Steps);
            return Enumerable.Range(0, n).Select(i => (n == 1 ? a : a + (b - a) * i / (n - 1)).ToString("R", CultureInfo.InvariantCulture)).ToList();
        }
    }

    /// <summary>
    /// [kaynak-yonetimi] What an experiment run in the background may use and how it is steered: the cores it runs on, the
    /// memory past which it waits for a run to end before starting another, a pause between runs, and each finished run handed
    /// over as it ends (the partial results).
    /// </summary>
    public sealed class ExperimentControl
    {
        private readonly System.Threading.ManualResetEventSlim _go = new System.Threading.ManualResetEventSlim(true);
        private int _active;

        public int? Cores { get; set; }
        public double? MemoryMb { get; set; }
        public bool Paused => !_go.IsSet;
        public Action<int, ExperimentResult.Run>? OnRun { get; set; }

        /// <summary>
        /// [deney-durdur] An experiment stopped before its end gives the runs it had finished (<see cref="ExperimentResult.Stopped"/>)
        /// instead of throwing; with none finished it throws as before.
        /// </summary>
        public bool KeepFinished { get; set; }

        public void Pause() => _go.Reset();

        public void Resume() => _go.Set();

        internal void BeforeRun(CancellationToken cancel)
        {
            _go.Wait(cancel);
            if (MemoryMb is double limit)
                while (System.Threading.Volatile.Read(ref _active) > 0 && GC.GetTotalMemory(false) / 1e6 > limit)
                {
                    cancel.ThrowIfCancellationRequested();
                    System.Threading.Thread.Sleep(20);
                }

            System.Threading.Interlocked.Increment(ref _active);
        }

        internal void AfterRun() => System.Threading.Interlocked.Decrement(ref _active);

        internal void Finished(int index, ExperimentResult.Run run) => OnRun?.Invoke(index, run);

        /// <summary>
        /// [kaynak-yonetimi] Runs already done (a checkpoint read back), by their index: not run again. A run is taken only when
        /// its combination's levels and its seed are the ones this experiment gives that index.
        /// </summary>
        public Dictionary<int, ExperimentResult.Run> Done { get; } = new Dictionary<int, ExperimentResult.Run>();

        /// <summary>[kaynak-yonetimi] Results of runs done before, by what makes a run the same (null: none kept).</summary>
        public ExperimentRunCache? Cache { get; set; }

        /// <summary>How many runs came from <see cref="Done"/> and from <see cref="Cache"/> in the last experiment.</summary>
        public int Resumed { get; internal set; }

        public int Cached { get; internal set; }
    }

    /// <summary>
    /// [kaynak-yonetimi] Results of runs kept to be given again: a run is the same when its world, its experiment's definition
    /// (duration, sampling, metrics, tolerances, firmware), its factors' levels and its seed are (a SHA-256 of all of them).
    /// The simulation is deterministic from its seed, so a kept run is the run.
    /// </summary>
    public sealed class ExperimentRunCache
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ExperimentResult.Run> _runs = new System.Collections.Concurrent.ConcurrentDictionary<string, ExperimentResult.Run>();

        public int Count => _runs.Count;

        /// <summary>The most runs kept; past it the cache is emptied before the next is kept.</summary>
        public int Capacity { get; set; } = 100_000;

        public static string Key(string worldJson, string specJson, string[] levels, int seed)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var bytes = System.Text.Encoding.UTF8.GetBytes(worldJson + "\u0001" + specJson + "\u0001" + string.Join("\u0002", levels) + "\u0001" + seed.ToString(CultureInfo.InvariantCulture));
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }

        public bool TryGet(string key, out ExperimentResult.Run run) => _runs.TryGetValue(key, out run!);

        public void Keep(string key, ExperimentResult.Run run)
        {
            if (run.Error.Length > 0) return;   // a failure is not kept: it may not fail again
            if (_runs.Count >= Capacity) _runs.Clear();
            _runs[key] = run;
        }

        public void Clear() => _runs.Clear();
    }

    /// <summary>
    /// [experiment] One measurement per run: <see cref="Source"/> is "&lt;object&gt;.x|y|z" (its origin, m: the base point it was placed by, turning
    /// with it), ".cx|cy|cz" (its centre of mass, m), ".speed" (its centre of mass's, m/s), ".distance" (the path its centre of
    /// mass travelled, m), ".roll|pitch|yaw" (degrees), ".tilt" (degrees its own up leans from the vertical: a sheet's from
    /// lying flat), ".temperature" (°C) of an object, "node:&lt;net or part.pin&gt;" (V),
    /// or one of the API's observation names: "machine:&lt;object&gt;.&lt;quantity&gt;" (machine.get's keys: a cylinder's x,
    /// a unit's p …), "pin:&lt;board&gt;.&lt;pin&gt;" (V), "pose:&lt;object&gt;.x" (as "&lt;object&gt;.x"), or a delay between two of
    /// these, "latency:&lt;source&gt;@&lt;level&gt; -> &lt;source&gt;@&lt;level&gt;" (s, one sample each time the first rises through its
    /// level and the second then rises through its own: <see cref="LatencyMeter"/>);
    /// <see cref="Reduce"/> turns its samples into one number: final, mean, min, max, rms, range, "period" (s: the mean
    /// time between its rising passes through the middle of its swing, a pendulum's or a spring's), or "time ≤ level" /
    /// "time ≥ level": the moment (s) it first fell to or rose to the level, placed between the two samples it crossed in
    /// (a sheet's landing: "time ≤ 0.01" of its height); no number when it never did.
    /// </summary>
    public sealed class ExperimentMetric
    {
        public string Name { get; set; } = "";

        public string Source { get; set; } = "";

        public string Reduce { get; set; } = "final";

        /// <summary>
        /// [experiment-accept] What a run must give to pass: "≤ 0.2", "&lt; 0.2", "≥ 1", "&gt; 1" or "0.1 … 0.3" (also "&lt;=",
        /// "&gt;=", ".."; a decimal comma reads too). Empty: the metric is measured, not judged.
        /// </summary>
        public string? Accept { get; set; }

        /// <summary>
        /// [api-rapor] The value theory gives for it (a formula's: a free fall's √(2h/g), a drag's ½ρv²C_D·A …): the report sets
        /// each combination's measured mean beside it with the difference, as a share of it.
        /// </summary>
        public double? Theory { get; set; }

        /// <summary>
        /// [olcum-grafigi] A measurement graph in place of <see cref="Source"/> and <see cref="Reduce"/>: its channels sampled
        /// through the run, its criterion node's value the metric's; its acceptance the criterion node's when
        /// <see cref="Accept"/> is empty. The node editor's file, the headless runner's and the API's are this one.
        /// </summary>
        public MeasureGraph? Graph { get; set; }

        /// <summary>[olcum-grafigi] The graph's criterion node, the one whose value the metric is.</summary>
        [JsonIgnore]
        public MeasureNode? GraphCriterion => Graph?.Nodes.FirstOrDefault(n => n.Kind == "criterion");
    }

    /// <summary>[experiment-accept] A metric's acceptance criterion: the range a run's value must fall in.</summary>
    public sealed class AcceptCriterion
    {
        public double Low { get; private set; } = double.NegativeInfinity;

        public double High { get; private set; } = double.PositiveInfinity;

        public bool LowOpen { get; private set; }

        public bool HighOpen { get; private set; }

        public string Text { get; private set; } = "";

        public bool Holds(double v) => !double.IsNaN(v) && (LowOpen ? v > Low : v >= Low) && (HighOpen ? v < High : v <= High);

        public static AcceptCriterion Parse(string text)
        {
            string t = text.Trim().Replace("<=", "≤").Replace(">=", "≥").Replace("..", "…").Replace(",", ".");
            var c = new AcceptCriterion { Text = text.Trim() };
            static bool Num(string x, out double v) => double.TryParse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
            int dots = t.IndexOf('…');
            if (dots > 0 && Num(t.Substring(0, dots), out double lo) && Num(t.Substring(dots + 1), out double hi) && lo <= hi)
            {
                c.Low = lo;
                c.High = hi;
                return c;
            }

            if (t.Length > 1 && Num(t.Substring(1), out double v))
            {
                switch (t[0])
                {
                    case '≤': c.High = v; return c;
                    case '<': c.High = v; c.HighOpen = true; return c;
                    case '≥': c.Low = v; return c;
                    case '>': c.Low = v; c.LowOpen = true; return c;
                }
            }

            throw new ToldException($"'{text}' bir kabul ölçütü değil: ≤ 0,2, ≥ 1 ya da 0,1 … 0,3 yazın.", $"'{text}' is not an acceptance criterion: write ≤ 0.2, ≥ 1 or 0.1 … 0.3.");
        }
    }

    /// <summary>[experiment] An experiment that cannot run, with every reason at once (not the first, run after run).</summary>
    public sealed class ExperimentSpecException : ToldException
    {
        public ExperimentSpecException(IReadOnlyList<Told> problems) : base(problems) => Problems = problems;

        public IReadOnlyList<Told> Problems { get; }
    }

    /// <summary>[experiment] What a whole experiment gave: every run, and every combination's statistics over its seeds.</summary>
    public sealed class ExperimentResult
    {
        public sealed class Run
        {
            public int Combination { get; internal set; }
            public int Seed { get; internal set; }
            public string[] Levels { get; internal set; } = Array.Empty<string>();
            public double[] Values { get; internal set; } = Array.Empty<double>();
            public string Error { get; internal set; } = "";

            /// <summary>[experiment-accept] Whether the run met every metric's criterion; null when no metric has one.</summary>
            public bool? Accepted { get; internal set; }

            /// <summary>[experiment-accept] What it missed: "top speed 2.31 (≤ 2)", one per metric, "; " between.</summary>
            public string Missed { get; internal set; } = "";

            /// <summary>[gpu-toplu-deney] The run's own wall time (s), from its world's copy to its last metric.</summary>
            public double Seconds { get; internal set; }

            /// <summary>[olcum-grafigi] What its graphs' trace nodes drew: each trace's name and samples.</summary>
            public List<(string Name, MeasureSeries Series)> Traces { get; } = new List<(string, MeasureSeries)>();
        }

        /// <summary>A metric over one combination's runs: count, mean, sample standard deviation, 95 % confidence half-width.</summary>
        public sealed class Stat
        {
            public int N { get; internal set; }
            public double Mean { get; internal set; }
            public double Sd { get; internal set; }
            public double Ci95 { get; internal set; }
            public double Min { get; internal set; }
            public double Max { get; internal set; }
        }

        public ExperimentSpec Spec { get; internal set; } = new ExperimentSpec();
        public List<string> Factors { get; } = new List<string>();
        public List<string> Metrics { get; } = new List<string>();
        public List<string[]> Combinations { get; } = new List<string[]>();
        public List<Run> Runs { get; } = new List<Run>();
        public DateTime Started { get; internal set; }
        public TimeSpan Elapsed { get; internal set; }

        /// <summary>[deney-durdur] The runs the experiment was to make; more than <see cref="Runs"/> when it was stopped.</summary>
        public int Planned { get; internal set; }

        public bool Stopped => Runs.Count < Planned;

        /// <summary>[gpu-toplu-deney] The cores the runs were spread over (1 when they ran one after another).</summary>
        public int Cores { get; internal set; } = 1;

        /// <summary>Statistics of metric <paramref name="m"/> over combination <paramref name="c"/>'s runs that finished.</summary>
        public Stat StatOf(int c, int m)
        {
            var xs = Runs.Where(r => r.Combination == c && r.Error.Length == 0 && !double.IsNaN(r.Values[m])).Select(r => r.Values[m]).ToList();
            var s = new Stat { N = xs.Count };
            if (xs.Count == 0)
            {
                // [experiment] nothing measured is no number, not 0 (a table of zeros read as a result)
                s.Mean = s.Sd = s.Ci95 = s.Min = s.Max = double.NaN;
                return s;
            }

            s.Mean = xs.Average();
            s.Min = xs.Min();
            s.Max = xs.Max();
            if (xs.Count > 1)
            {
                s.Sd = Math.Sqrt(xs.Sum(x => (x - s.Mean) * (x - s.Mean)) / (xs.Count - 1));
                s.Ci95 = StudentT95(xs.Count - 1) * s.Sd / Math.Sqrt(xs.Count);
            }

            return s;
        }

        /// <summary>Two-sided 95 % critical value of Student's t for <paramref name="df"/> degrees of freedom.</summary>
        public static double StudentT95(int df)
        {
            double[] t = { 12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228, 2.201, 2.179, 2.160, 2.145, 2.131, 2.120, 2.110, 2.101, 2.093, 2.086, 2.080, 2.074, 2.069, 2.064, 2.060, 2.056, 2.052, 2.048, 2.045, 2.042 };
            if (df < 1) return double.NaN;
            if (df <= t.Length) return t[df - 1];
            return df <= 60 ? 2.042 - (df - 30) * (2.042 - 2.000) / 30 : df <= 120 ? 2.000 - (df - 60) * (2.000 - 1.980) / 60 : 1.960;
        }

        private static string N(double v) => double.IsNaN(v) ? "" : v.ToString("G9", CultureInfo.InvariantCulture);

        private static string Q(string s) => s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

        /// <summary>[experiment-accept] Whether any metric has an acceptance criterion.</summary>
        public bool HasCriteria => Spec.Metrics.Any(m => !string.IsNullOrWhiteSpace(m.Accept));

        /// <summary>[experiment-accept] The runs that met every criterion.</summary>
        public int AcceptedRuns => Runs.Count(r => r.Accepted == true);

        /// <summary>Every run: its combination, seed, factor levels and metrics (and whether it passed, with criteria).</summary>
        public string RunsCsv()
        {
            var sb = new StringBuilder();
            sb.Append("combination,seed,").Append(string.Join(",", Factors.Select(Q))).Append(Factors.Count > 0 ? "," : "").Append(string.Join(",", Metrics.Select(Q)))
              .Append(HasCriteria ? ",accepted" : "").Append(",error\n");
            foreach (var r in Runs)
                sb.Append(r.Combination + 1).Append(',').Append(r.Seed).Append(',').Append(string.Join(",", r.Levels.Select(Q))).Append(Factors.Count > 0 ? "," : "")
                  .Append(string.Join(",", r.Values.Select(N))).Append(HasCriteria ? (r.Accepted == true ? ",true" : ",false") : "").Append(',').Append(Q(r.Error)).Append('\n');
            return sb.ToString();
        }

        /// <summary>Every combination with each metric's n, mean, standard deviation and 95 % confidence interval.</summary>
        public string SummaryCsv()
        {
            if (ExperimentSampling.Sampled(Spec)) return ExperimentSampling.SummaryCsv(this);   // [d20-21] one row per metric
            var sb = new StringBuilder();
            sb.Append("combination,").Append(string.Join(",", Factors.Select(Q))).Append(Factors.Count > 0 ? "," : "");
            sb.Append(string.Join(",", Metrics.Select(m => $"{Q(m + " n")},{Q(m + " mean")},{Q(m + " sd")},{Q(m + " ci95_low")},{Q(m + " ci95_high")}")))
              .Append(HasCriteria ? ",accepted,runs" : "").Append('\n');
            for (int c = 0; c < Combinations.Count; c++)
            {
                sb.Append(c + 1).Append(',').Append(string.Join(",", Combinations[c].Select(Q))).Append(Factors.Count > 0 ? "," : "");
                sb.Append(string.Join(",", Metrics.Select((_, m) =>
                {
                    var s = StatOf(c, m);
                    return $"{s.N},{N(s.Mean)},{N(s.Sd)},{N(s.Mean - s.Ci95)},{N(s.Mean + s.Ci95)}";
                })));
                if (HasCriteria) sb.Append(',').Append(Runs.Count(r => r.Combination == c && r.Accepted == true)).Append(',').Append(Runs.Count(r => r.Combination == c));
                sb.Append('\n');
            }

            return sb.ToString();
        }

        /// <summary>
        /// [api-deney] The folder of results: runs.csv, summary.csv, report.md and experiment.json (the spec as run, with its
        /// seeds and build), as the headless command, the app and the API write it. Returns the files' paths.
        /// </summary>
        public IReadOnlyList<string> Save(string folder, string worldTitle)
        {
            Directory.CreateDirectory(folder);
            var utf8 = new UTF8Encoding(false);
            var files = new List<string>();
            void W(string name, string text)
            {
                string path = Path.Combine(folder, name);
                File.WriteAllText(path, text, utf8);
                files.Add(path);
            }

            W("runs.csv", RunsCsv());
            W("summary.csv", SummaryCsv());
            W("report.md", Markdown(worldTitle));
            W("experiment.json", Spec.ToJson());
            W("junit.xml", JUnit(worldTitle));
            if (Runs.Any(r => r.Traces.Count > 0)) W("traces.csv", TracesCsv());
            return files;
        }

        /// <summary>[olcum-grafigi] Every run's traces in one long table: combination, seed, trace, t (s), value.</summary>
        public string TracesCsv()
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder("combination,seed,trace,t,value\n");
            foreach (var r in Runs)
            foreach (var (name, series) in r.Traces)
                for (int i = 0; i < series.Count; i++)
                    sb.Append(r.Combination + 1).Append(',').Append(r.Seed).Append(",\"").Append(name.Replace("\"", "\"\"")).Append("\",")
                      .Append(series.T[i].ToString("R", inv)).Append(',').Append(series.V[i].ToString("R", inv)).Append('\n');
            return sb.ToString();
        }

        /// <summary>[api-rapor] The measured mean's difference from the metric's theory, as a share of it (NaN without one).</summary>
        public double TheoryDifference(int combination, int metric)
        {
            if (metric >= Spec.Metrics.Count || Spec.Metrics[metric].Theory is not double theory) return double.NaN;
            double mean = StatOf(combination, metric).Mean;
            return Math.Abs(theory) > 1e-300 ? (mean - theory) / Math.Abs(theory) : mean - theory;
        }

        /// <summary>
        /// [api-rapor] The runs as JUnit XML, the test report CI reads (GitHub Actions, GitLab, Jenkins): one test case per
        /// run, named by its combination and seed; a run that missed a criterion is a failure with what it missed, one that
        /// could not finish an error; every metric's value in its output.
        /// </summary>
        public string JUnit(string worldTitle)
        {
            var inv = CultureInfo.InvariantCulture;
            string X(string s) => SecurityElement.Escape(s) ?? string.Empty;
            int failures = Runs.Count(r => r.Error.Length == 0 && r.Accepted == false), errors = Runs.Count(r => r.Error.Length > 0);
            double each = Runs.Count > 0 ? Elapsed.TotalSeconds / Runs.Count : 0;
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            sb.Append("<testsuites name=\"").Append(X(Spec.Name)).Append("\" tests=\"").Append(Runs.Count).Append("\" failures=\"").Append(failures)
              .Append("\" errors=\"").Append(errors).Append("\" time=\"").Append(Elapsed.TotalSeconds.ToString("0.###", inv)).Append("\">\n");
            sb.Append("  <testsuite name=\"").Append(X(Spec.Name)).Append("\" tests=\"").Append(Runs.Count).Append("\" failures=\"").Append(failures)
              .Append("\" errors=\"").Append(errors).Append("\" time=\"").Append(Elapsed.TotalSeconds.ToString("0.###", inv))
              .Append("\" timestamp=\"").Append(Started.ToString("yyyy-MM-ddTHH:mm:ss", inv)).Append("\">\n");
            sb.Append("    <properties>\n");
            sb.Append("      <property name=\"world\" value=\"").Append(X(worldTitle)).Append("\"/>\n");
            sb.Append("      <property name=\"made_with\" value=\"").Append(X(Spec.MadeWith ?? BuildInfo.Line)).Append("\"/>\n");
            if (Spec.Provenance?["run_id"] is { } runId)   // [bilimsel-iz]
                sb.Append("      <property name=\"run_id\" value=\"").Append(X(runId.GetValue<string>())).Append("\"/>\n");
            foreach (var f in Spec.Factors) sb.Append("      <property name=\"factor ").Append(X(f.Target)).Append("\" value=\"").Append(X(string.Join(", ", f.Levels()))).Append("\"/>\n");
            for (int m = 0; m < Spec.Metrics.Count; m++)
            {
                var metric = Spec.Metrics[m];
                sb.Append("      <property name=\"metric ").Append(X(Metrics[m])).Append("\" value=\"").Append(X(metric.Reduce + " of " + metric.Source
                    + (string.IsNullOrWhiteSpace(metric.Accept) ? string.Empty : ", accepted at " + metric.Accept!.Trim())
                    + (metric.Theory is double th ? ", theory " + th.ToString("G6", inv) : string.Empty))).Append("\"/>\n");
            }

            sb.Append("    </properties>\n");
            foreach (var r in Runs)
            {
                string name = (Factors.Count > 0 ? string.Join(", ", Factors.Select((f, k) => f + " = " + (k < r.Levels.Length ? r.Levels[k] : "?"))) + ", " : string.Empty) + "seed " + r.Seed;
                sb.Append("    <testcase classname=\"").Append(X(Spec.Name)).Append("\" name=\"").Append(X(name)).Append("\" time=\"").Append(each.ToString("0.###", inv)).Append('"');
                string values = string.Join("\n", Metrics.Select((m, k) => m + " = " + (k < r.Values.Length && !double.IsNaN(r.Values[k]) ? r.Values[k].ToString("G6", inv) : "—")));
                sb.Append(">\n");
                if (r.Error.Length > 0) sb.Append("      <error message=\"").Append(X(r.Error)).Append("\"/>\n");
                else if (r.Accepted == false) sb.Append("      <failure message=\"").Append(X(r.Missed)).Append("\">").Append(X(r.Missed)).Append("</failure>\n");
                sb.Append("      <system-out>").Append(X(values)).Append("</system-out>\n");
                sb.Append("    </testcase>\n");
            }

            sb.Append("  </testsuite>\n</testsuites>\n");
            return sb.ToString();
        }

        /// <summary>A readable report: what was run, then a table per metric of mean ± 95 % CI for every combination.</summary>
        public string Markdown(string worldTitle)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("# ").Append(Spec.Name).Append("\n\n");
            sb.Append("- World: ").Append(worldTitle).Append('\n');
            sb.Append("- Made with: ").Append(Spec.MadeWith ?? BuildInfo.Line).Append('\n');   // [d12-9] the version, commit and system
            if (Spec.Provenance?["run_id"] is { } runId)   // [bilimsel-iz]
                sb.Append("- Run: ").Append(runId.GetValue<string>()).Append(", world SHA-256 ").Append(Spec.Provenance["world"]?["sha256"]?.GetValue<string>() ?? "?")
                  .Append(", results SHA-256 ").Append(Spec.Provenance["results_sha256"]?.GetValue<string>() ?? "?").Append('\n');
            sb.Append("- Started: ").Append(Started.ToString("yyyy-MM-dd HH:mm:ss", inv)).Append(", took ").Append(Elapsed.TotalSeconds.ToString("0.0", inv)).Append(" s\n");
            sb.Append("- Each run: ").Append(Spec.Duration.ToString("0.###", inv)).Append(" s simulated, sampled every ").Append((Spec.SampleInterval * 1000).ToString("0.###", inv)).Append(" ms\n");
            sb.Append("- ").Append(Combinations.Count).Append(" combinations × ").Append(Spec.Repeats).Append(" seeds (").Append(Spec.Seed).Append('–').Append(Spec.Seed + Spec.Repeats - 1).Append(") = ").Append(Runs.Count).Append(" runs");
            int failed = Runs.Count(r => r.Error.Length > 0);
            if (failed > 0) sb.Append(", **").Append(failed).Append(" failed**");
            if (HasCriteria) sb.Append(", ").Append(AcceptedRuns).Append(" passed the acceptance criteria");
            sb.Append('\n');
            if (Stopped) sb.Append("- **Stopped before its end:** ").Append(Runs.Count).Append(" of ").Append(Planned).Append(" runs made\n");
            sb.Append("- Part tolerances: ").Append(Spec.Tolerances ? "drawn per run (Monte Carlo)" : "as the design sets them").Append("; firmware: ").Append(Spec.Firmware ? "on" : "off").Append("\n\n");
            foreach (var f in Spec.Factors)
                sb.Append("Factor `").Append(f.Target).Append("`: ").Append(ExperimentSampling.Sampled(Spec) && f.Values.Count == 0
                    ? $"{f.Distribution} {N(f.From ?? double.NaN)} … {N(f.To ?? double.NaN)}" : string.Join(", ", f.Levels())).Append('\n');
            foreach (var m in Spec.Metrics)
            {
                sb.Append("Metric **").Append(m.Name).Append("**: ").Append(m.Reduce).Append(" of `").Append(m.Source).Append('`');
                if (!string.IsNullOrWhiteSpace(m.Accept)) sb.Append(", accepted at ").Append(m.Accept!.Trim());
                if (m.Theory is double th) sb.Append(", theory ").Append(N(th));
                sb.Append('\n');
            }

            // [experiment] What went wrong comes first, not under the tables: a table of a run that measured nothing is empty.
            if (failed > 0)
            {
                sb.Append("\n## Failed runs\n\n**").Append(failed).Append(" of ").Append(Runs.Count).Append(" runs failed** and measured nothing:\n\n| Error | Runs |\n| --- | --- |\n");
                foreach (var g in Runs.Where(r => r.Error.Length > 0).GroupBy(r => r.Error).OrderByDescending(g => g.Count()))
                    sb.Append("| ").Append(g.Key.Replace("|", "\\|").Replace("\n", " ")).Append(" | ").Append(string.Join(", ", g.Select(r => (r.Combination + 1) + "/" + r.Seed))).Append(" |\n");
            }

            if (HasCriteria)
            {
                int pass = AcceptedRuns;
                sb.Append("\n## Acceptance\n\n**").Append(pass < Runs.Count ? "Not passed" : Stopped ? "Passed so far" : "Passed").Append(":** ").Append(pass).Append(" of ").Append(Runs.Count)
                  .Append(" runs met every criterion.\n");
                var missed = Runs.Where(r => r.Error.Length == 0 && r.Accepted == false).ToList();
                if (missed.Count > 0)
                {
                    sb.Append("\n| Run | Missed |\n| --- | --- |\n");
                    foreach (var r in missed.Take(20)) sb.Append("| ").Append(r.Combination + 1).Append('/').Append(r.Seed).Append(" | ").Append(r.Missed).Append(" |\n");
                    if (missed.Count > 20) sb.Append("| … | ").Append(missed.Count - 20).Append(" more |\n");
                }
            }

            if (ExperimentSampling.Sampled(Spec))
            {
                // [d20-21] thousands of samples: what they say together, not a row each (runs.csv has every run)
                ExperimentSampling.Markdown(this, sb);
                return sb.ToString();
            }

            for (int m = 0; m < Metrics.Count; m++)
            {
                bool judged = m < Spec.Metrics.Count && !string.IsNullOrWhiteSpace(Spec.Metrics[m].Accept);
                bool theory = m < Spec.Metrics.Count && Spec.Metrics[m].Theory != null;
                sb.Append("\n## ").Append(Metrics[m]).Append("\n\n| ");
                foreach (var f in Factors) sb.Append(f).Append(" | ");
                sb.Append("n | mean | sd | 95 % CI |").Append(theory ? " theory | difference |" : "").Append(judged ? " passed |" : "").Append("\n|");
                for (int i = 0; i < Factors.Count + 4 + (theory ? 2 : 0) + (judged ? 1 : 0); i++) sb.Append(" --- |");
                sb.Append('\n');
                AcceptCriterion? criterion = judged ? AcceptCriterion.Parse(Spec.Metrics[m].Accept!) : null;
                for (int c = 0; c < Combinations.Count; c++)
                {
                    var s = StatOf(c, m);
                    sb.Append("| ");
                    foreach (var level in Combinations[c]) sb.Append(level).Append(" | ");
                    sb.Append(s.N).Append(" | ").Append(s.N > 0 ? N(Math.Round(s.Mean, 6)) : "—").Append(" | ").Append(s.N > 1 ? N(Math.Round(s.Sd, 6)) : "—").Append(" | ");
                    sb.Append(s.N > 1 ? $"{N(Math.Round(s.Mean - s.Ci95, 6))} … {N(Math.Round(s.Mean + s.Ci95, 6))}" : "—").Append(" |");
                    if (theory)
                    {
                        double d = TheoryDifference(c, m);
                        sb.Append(' ').Append(N(Spec.Metrics[m].Theory!.Value)).Append(" | ").Append(double.IsNaN(d) ? "—" : (d * 100).ToString("+0.##;-0.##;0", inv) + " %").Append(" |");
                    }

                    if (criterion != null)
                    {
                        int mi = m, ci = c;
                        var runs = Runs.Where(r => r.Combination == ci).ToList();
                        sb.Append(' ').Append(runs.Count(r => r.Error.Length == 0 && criterion.Holds(r.Values[mi]))).Append('/').Append(runs.Count).Append(" |");
                    }

                    sb.Append('\n');
                }
            }

            return sb.ToString();
        }
    }

    /// <summary>
    /// [experiment] Runs an <see cref="ExperimentSpec"/> headless: every combination of the factors' levels, each with
    /// its seeds, on a fresh copy of the world in <see cref="WorldRunner"/> (the same circuit, physics and sensors as the
    /// app), sampling the metrics through the run and reducing them to one number per run.
    /// </summary>
    public static class ExperimentRunner
    {
        /// <summary>
        /// Builds an ESP32's sketch for the runs (source → co-simulation DLL), set by the app; without it an ESP32 board
        /// sits idle in every run, and the experiment measures a world that is not the one the app runs.
        /// </summary>
        public static Func<string, string?>? Esp32Builder { get; set; }

        /// <summary>[rp2040] The same for a Raspberry Pi Pico's sketch.</summary>
        public static Func<string, string?>? Rp2040Builder { get; set; }

        /// <summary>[avr-basliksiz] The same for an Uno's or a Nano's sketch that came as source only ((sketch, FQBN) → HEX).</summary>
        public static Func<string, string, string?>? AvrBuilder { get; set; }

        public static ExperimentResult Run(ExperimentSpec spec, WorldDocument world, IProgress<(int Done, int Total)>? progress = null, CancellationToken cancel = default) =>
            Run(spec, world, progress, cancel, null);

        /// <summary>[gercek-checkpoint] Where a branching experiment's runs start: a fresh copy of a run's state for each.</summary>
        public sealed class Branch
        {
            public Branch(Func<WorldRunner> start) => Start = start;

            public Func<WorldRunner> Start { get; }
        }

        public static ExperimentResult Run(ExperimentSpec spec, WorldDocument world, IProgress<(int Done, int Total)>? progress, CancellationToken cancel, ExperimentControl? control) =>
            Run(spec, world, progress, cancel, control, null);

        public static ExperimentResult Run(ExperimentSpec spec, WorldDocument world, IProgress<(int Done, int Total)>? progress, CancellationToken cancel, ExperimentControl? control, Branch? branch)
        {
            if (branch == null && spec.FromCheckpoint != null) throw new ExperimentSpecException(new Told[] { ("from_checkpoint: oturumun checkpoint'i burada yok (yüklü bir dünyayla experiment.run).", "from_checkpoint: the session's checkpoint is not here (experiment.run with a loaded world).") });
            // [experiment] the whole definition checked before the first run: a metric no world has used to fail every run,
            // its reason only in runs.csv (H10 of the 0.8.0 review)
            var problems = Validate(spec, world);
            if (problems.Count > 0) throw new ExperimentSpecException(problems);
            // [olcum-grafigi] a graph's criterion node judges when the metric itself does not say
            foreach (var m in spec.Metrics)
                if (string.IsNullOrWhiteSpace(m.Accept) && m.GraphCriterion?.Param("accept") is { Length: > 0 } accept) m.Accept = accept;
            var result = new ExperimentResult { Spec = spec, Started = DateTime.Now };
            spec.Clock ??= RunnerOptions.Now;
            spec.MadeWith = BuildInfo.Line;   // [d12-9] saved with the results (experiment.json, report.md)
            var watch = System.Diagnostics.Stopwatch.StartNew();
            result.Factors.AddRange(spec.Factors.Select(f => f.Target));
            result.Metrics.AddRange(spec.Metrics.Select(m => string.IsNullOrWhiteSpace(m.Name) ? m.Reduce + " " + m.Source : m.Name));
            var criteria = spec.Metrics.Select(m => string.IsNullOrWhiteSpace(m.Accept) ? null : AcceptCriterion.Parse(m.Accept!)).ToList();
            List<string[]> combos;
            if (ExperimentSampling.Sampled(spec))
            {
                combos = ExperimentSampling.Draws(spec);   // [d20-21] a campaign: each sample's factors drawn from the seed
            }
            else
            {
                var levels = spec.Factors.Select(f => f.Levels()).ToList();
                // Every combination, the first factor slowest.
                combos = new List<string[]> { Array.Empty<string>() };
                foreach (var l in levels) combos = combos.SelectMany(c => l.Select(v => c.Append(v).ToArray())).ToList();
            }

            result.Combinations.AddRange(combos);
            string json = world.ToJson();
            int repeats = branch != null ? 1 : Math.Max(1, spec.Repeats), total = combos.Count * repeats, done = 0;
            var runs = new ExperimentResult.Run[total];
            // [kaynak-yonetimi] what makes a run the same, for the cache: the definition without its name and provenance
            string specKey = control?.Cache != null ? SpecKey(spec) : "";
            string worldKey = control?.Cache != null ? WorldKey(world, json) : "";
            int resumed = 0, cached = 0;
            void One(int index)
            {
                int c = index / repeats, r = index % repeats;
                control?.BeforeRun(cancel);   // [kaynak-yonetimi] paused, over its memory: it waits here
                try
                {
                    cancel.ThrowIfCancellationRequested();
                    // [kaynak-yonetimi] done before: from the checkpoint, or the same run from the cache
                    if (control != null && control.Done.TryGetValue(index, out var before) && before.Seed == spec.Seed + r && before.Levels.SequenceEqual(combos[c]))
                    {
                        runs[index] = before;
                        System.Threading.Interlocked.Increment(ref resumed);
                        control.Finished(index, before);
                        progress?.Report((System.Threading.Interlocked.Increment(ref done), total));
                        return;
                    }

                    string cacheKey = control?.Cache != null ? ExperimentRunCache.Key(worldKey, specKey, combos[c], spec.Seed + r) : "";
                    if (control?.Cache != null && control.Cache.TryGet(cacheKey, out var kept))
                    {
                        runs[index] = kept;
                        System.Threading.Interlocked.Increment(ref cached);
                        control.Finished(index, kept);
                        progress?.Report((System.Threading.Interlocked.Increment(ref done), total));
                        return;
                    }

                    var run = new ExperimentResult.Run { Combination = c, Seed = spec.Seed + r, Levels = combos[c], Values = Enumerable.Repeat(double.NaN, spec.Metrics.Count).ToArray() };
                    var runWatch = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        var w = world.Rehydrate(json);   // [terrain] with its ground
                        if (branch == null)
                            for (int f = 0; f < spec.Factors.Count; f++) Apply(w, spec.Factors[f].Target, combos[c][f]);
                        var graphs = new List<MeasureResult?>();
                        var levels = combos[c];
                        run.Values = branch == null ? Measure(w, spec, run.Seed, cancel, graphs)
                            : Measure(w, spec, run.Seed, cancel, graphs, branch.Start, r =>
                            {
                                for (int f = 0; f < spec.Factors.Count; f++) ApplyLive(r, spec.Factors[f].Target, levels[f]);
                            });
                        foreach (var g in graphs)
                            if (g != null) run.Traces.AddRange(g.Traces.Select(x => (x.Name, x.Series)));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        run.Error = ex.Message;
                    }

                    if (criteria.Any(x => x != null))
                    {
                        // [experiment-accept] a run passes when every judged metric falls in its range; a failed run does not
                        var missed = new List<string>();
                        for (int m = 0; m < criteria.Count; m++)
                        {
                            if (criteria[m] is not { } k || run.Error.Length > 0 || k.Holds(run.Values[m])) continue;
                            missed.Add(result.Metrics[m] + " " + (double.IsNaN(run.Values[m]) ? "—" : run.Values[m].ToString("G6", CultureInfo.InvariantCulture)) + " (" + k.Text + ")");
                        }

                        run.Accepted = run.Error.Length == 0 && missed.Count == 0;
                        run.Missed = string.Join("; ", missed);
                    }

                    run.Seconds = runWatch.Elapsed.TotalSeconds;
                    runs[index] = run;
                    if (control?.Cache != null) control.Cache.Keep(cacheKey, run);
                    control?.Finished(index, run);
                    progress?.Report((System.Threading.Interlocked.Increment(ref done), total));
                }
                finally
                {
                    control?.AfterRun();
                }
            }

            try
            {
                // [d20-21] side by side on the cores when asked, each run on its own copy of the world; kept in order either way
                if ((spec.Parallel || spec.Batch) && total > 1)
                {
                    try
                    {
                        int width = control?.Cores is int cores ? Math.Max(1, cores) : Math.Max(1, Environment.ProcessorCount - (spec.Batch ? 0 : 1));
                        result.Cores = Math.Min(width, total);
                        System.Threading.Tasks.Parallel.For(0, total, new System.Threading.Tasks.ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = width }, One);
                    }
                    catch (AggregateException ex) when (ex.InnerException is OperationCanceledException oce)
                    {
                        throw oce;
                    }
                }
                else
                {
                    for (int i = 0; i < total; i++) One(i);
                }
            }
            catch (OperationCanceledException) when (control?.KeepFinished == true && runs.Any(r => r != null))
            {
                // [deney-durdur] stopped: the runs that had ended are its result (Parallel.For waits for the ones going on)
            }

            result.Planned = total;
            result.Runs.AddRange(runs.Where(r => r != null));
            result.Elapsed = watch.Elapsed;
            if (control != null)
            {
                control.Resumed = resumed;
                control.Cached = cached;
            }

            return result;
        }

        /// <summary>[kaynak-yonetimi] The definition as the cache compares it: everything but its name, provenance and results folder.</summary>
        /// <summary>[terrain] What the run cache knows a world by: its JSON and its terrain, which the JSON leaves out.</summary>
        private static string WorldKey(WorldDocument world, string json)
        {
            if (world.Terrain == null) return json;
            using var sha = System.Security.Cryptography.SHA256.Create();
            return json + "\u0003" + Convert.ToBase64String(sha.ComputeHash(world.Terrain.ToBytes()));
        }

        private static string SpecKey(ExperimentSpec spec)
        {
            var copy = ExperimentSpec.FromJson(spec.ToJson());
            copy.Name = "";
            copy.Provenance = null;
            copy.MadeWith = "";
            copy.Clock = null;
            return copy.ToJson();
        }

        private static readonly string[] Reductions = { "final", "mean", "min", "max", "rms", "range", "period", "ortalama", "en az", "en çok", "aralık", "periyot" };

        /// <summary>
        /// [api-deney] "time ≤ 0.01" (also "time <= 0.01", "zaman ≤ 0,01"): the level a value first falls to (≤) or rises to
        /// (≥), whose moment is the metric; null for the other reductions. Throws on a time reduction without a level.
        /// </summary>
        internal static (double Level, bool Falling)? TimeReduction(string reduce)
        {
            string t = reduce.Trim().ToLowerInvariant().Replace("<=", "≤").Replace(">=", "≥");
            string rest;
            if (t.StartsWith("time", StringComparison.Ordinal)) rest = t.Substring(4);
            else if (t.StartsWith("zaman", StringComparison.Ordinal)) rest = t.Substring(5);
            else return null;
            rest = rest.Trim();
            if (rest.Length < 2 || (rest[0] != '≤' && rest[0] != '≥')
                || !double.TryParse(rest.Substring(1).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double level) || !double.IsFinite(level))
                throw new ToldException($"'{reduce}' bir zaman indirgemesi değil: time ≤ 0,01 ya da time ≥ 1 yazın.", $"'{reduce}' is not a time reduction: write time ≤ 0.01 or time ≥ 1.");
            return (level, rest[0] == '≤');
        }

        private static bool IsReduction(string? reduce, out Told? why)
        {
            why = null;
            string r = (reduce ?? "final").Trim().ToLowerInvariant();
            if (Reductions.Contains(r)) return true;
            try
            {
                if (TimeReduction(r) != null) return true;
            }
            catch (ArgumentException ex)
            {
                why = Told.Of(ex);
                return false;
            }

            return false;
        }

        /// <summary>
        /// [experiment] Everything wrong with a definition, at once, before any run: the run's numbers, every factor's every
        /// level set on a copy of the world, every metric's reduction and criterion, and every metric's source found in a
        /// world built once (without the boards' code, which a name does not need).
        /// </summary>
        public static List<Told> Validate(ExperimentSpec spec, WorldDocument world)
        {
            var problems = new List<Told>();
            if (spec.Metrics.Count == 0) problems.Add(("Ölçülecek bir şey yok: en az bir ölçüt ekleyin.", "Nothing to measure: add at least one metric."));
            if (!(spec.Duration > 0) || double.IsInfinity(spec.Duration)) problems.Add(("Süre 0'dan büyük olmalı.", "The duration must be above 0."));
            if (!(spec.SampleInterval > 0) || double.IsInfinity(spec.SampleInterval)) problems.Add(("Örnekleme aralığı 0'dan büyük olmalı.", "The sample interval must be above 0."));
            if (spec.Repeats < 1) problems.Add(("Tekrar sayısı en az 1 olmalı.", "The repeats must be at least 1."));
            problems.AddRange(ExperimentSampling.Problems(spec));   // [d20-21] the campaign's sampling and distributions
            string json = world.ToJson();
            foreach (var f in spec.Factors)
            {
                var levels = f.Levels();
                if (levels.Count == 0)
                {
                    problems.Add(($"'{f.Target}' için değer yok.", $"No values for '{f.Target}'."));
                    continue;
                }

                if (spec.FromCheckpoint != null)
                {
                    // [gercek-checkpoint] a run under way takes commands, not a world built otherwise
                    if (LiveTarget(f.Target) == null)
                        problems.Add(($"Etken '{f.Target}': checkpoint'ten dallanan deneyde etkenler o anda verilen komutlardır: actuator.<ad>.voltage|duty|speed|torque|angle.", $"Factor '{f.Target}': where an experiment branches from a checkpoint the factors are commands given at that moment: actuator.<name>.voltage|duty|speed|torque|angle."));
                    else if (levels.Any(l => !double.TryParse(l, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                        problems.Add(($"Etken '{f.Target}': değerler sayı olmalı.", $"Factor '{f.Target}': its values must be numbers."));
                    continue;
                }

                foreach (var level in levels)
                {
                    try
                    {
                        Apply(WorldDocument.FromJson(json), f.Target, level);
                    }
                    catch (Exception ex) when (ex is ArgumentException || ex is FormatException || ex is OverflowException)
                    {
                        problems.Add((ex is ArgumentException ? Told.Of(ex) : ("sayı değil.", "not a number.")).Under($"Etken '{f.Target}' = {level}: ", $"Factor '{f.Target}' = {level}: "));
                        break;
                    }
                }
            }

            foreach (var m in spec.Metrics)
            {
                string label = string.IsNullOrWhiteSpace(m.Name) ? m.Source : m.Name;
                Told Of(Told said) => said.Under($"Ölçüt '{label}': ", $"Metric '{label}': ");
                if (m.Graph != null)
                {
                    // [olcum-grafigi] the graph's own problems, and the one criterion node whose value the metric is
                    problems.AddRange(m.Graph.Problems().Select(Of));
                    int ends = m.Graph.Nodes.Count(n => n.Kind == "criterion");
                    if (ends != 1) problems.Add(($"Ölçüt '{label}': ölçüm grafiğinde tek bir Ölçüt düğümü olmalı ({ends} var).", $"Metric '{label}': the measurement graph must have one Criterion node (it has {ends})."));
                    continue;
                }

                if (m.Theory is double th && (double.IsNaN(th) || double.IsInfinity(th))) problems.Add(($"Ölçüt '{label}': teorik değer bir sayı olmalı.", $"Metric '{label}': the theoretical value must be a number."));
                if (!IsReduction(m.Reduce, out Told? why))
                    problems.Add(Of(why ?? ($"'{m.Reduce}' bir indirgeme değil: final, mean, min, max, rms, range, period ya da time ≤ seviye.",
                        $"'{m.Reduce}' is not a reduction: final, mean, min, max, rms, range, period or time ≤ level.")));
                if (!string.IsNullOrWhiteSpace(m.Accept))
                {
                    try
                    {
                        AcceptCriterion.Parse(m.Accept!);
                    }
                    catch (ArgumentException ex)
                    {
                        problems.Add(Of(Told.Of(ex)));
                    }
                }
            }

            if (spec.Metrics.Count > 0 && problems.Count == 0)
            {
                try
                {
                    var w = world.Rehydrate(json);
                    if (spec.FromCheckpoint == null)   // [gercek-checkpoint] a branch's factors are commands, not the world's settings
                        for (int f = 0; f < spec.Factors.Count; f++) Apply(w, spec.Factors[f].Target, spec.Factors[f].Levels()[0]);
                    using var runner = new WorldRunner(w, new RunnerOptions { Seed = spec.Seed, Firmware = false });
                    foreach (var m in spec.Metrics.SelectMany(m => m.Graph != null
                                 ? m.Graph.Sources().Select(src => new ExperimentMetric { Name = m.Name, Source = src })
                                 : new[] { m }))
                    {
                        try
                        {
                            ProbeOf(runner, w, m);
                        }
                        catch (Exception ex) when (ex is ArgumentException || ex is ApiException)
                        {
                            string label = string.IsNullOrWhiteSpace(m.Name) ? m.Source : m.Name;
                            problems.Add(Told.Of(ex).Under($"Ölçüt '{label}': ", $"Metric '{label}': "));
                        }
                    }
                }
                catch (Exception ex) when (ex is ArgumentException || ex is ApiException || ex is InvalidOperationException)
                {
                    problems.Add(Told.Of(ex).Under("Dünya kurulamadı: ", "The world could not be built: "));
                }
            }

            return problems;
        }

        private static WorldObject Find(WorldDocument w, string key) =>
            w.Objects.FirstOrDefault(o => string.Equals(o.Name, key, StringComparison.OrdinalIgnoreCase))
            ?? w.Find(key) ?? throw new ToldException($"Dünyada '{key}' adında bir nesne yok.", $"There is no object called '{key}' in the world.");

        private static double Num(string v) => double.Parse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);

        /// <summary>Sets one factor's level on a world copy.</summary>
        /// <summary>[gercek-checkpoint] "actuator.&lt;name&gt;.&lt;mode&gt;": the actuator and the mode a branching run's factor commands.</summary>
        internal static (string Name, string Mode)? LiveTarget(string target)
        {
            const string prefix = "actuator.";
            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            int dot = target.LastIndexOf('.');
            if (dot <= prefix.Length) return null;
            string mode = target.Substring(dot + 1).ToLowerInvariant();
            return mode is "voltage" or "duty" or "speed" or "torque" or "angle" ? (target.Substring(prefix.Length, dot - prefix.Length), mode) : null;
        }

        /// <summary>[gercek-checkpoint] A branching run's factor given as the command it is, at the checkpoint's moment.</summary>
        internal static void ApplyLive(WorldRunner runner, string target, string value)
        {
            var (name, mode) = LiveTarget(target) ?? throw new ToldException($"'{target}' bir komut değil: actuator.<ad>.voltage|duty|speed|torque|angle yazın.", $"'{target}' is not a command: write actuator.<name>.voltage|duty|speed|torque|angle.");
            runner.SetActuator(name, new System.Text.Json.Nodes.JsonObject { ["mode"] = mode, ["value"] = Num(value) });
        }

        public static void Apply(WorldDocument w, string target, string value)
        {
            int dot = target.LastIndexOf('.');
            if (dot <= 0) throw new ToldException($"'{target}' bir hedef değil: nesne.ayar ya da environment.ayar yazın.", $"'{target}' is not a target: write object.setting or environment.setting.");
            string head = target.Substring(0, dot), key = target.Substring(dot + 1);
            if (head.Equals("environment", StringComparison.OrdinalIgnoreCase) || head.Equals("ortam", StringComparison.OrdinalIgnoreCase))
            {
                var prop = typeof(WorldSpec).GetProperties().FirstOrDefault(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                           ?? throw new ToldException($"Ortamda '{key}' ayarı yok.", $"The environment has no '{key}' setting.");
                object v = prop.PropertyType == typeof(double) || prop.PropertyType == typeof(double?) ? Num(value)
                    : prop.PropertyType == typeof(bool) ? bool.Parse(value)
                    : prop.PropertyType == typeof(string) ? value
                    : throw new ToldException($"Ortamın '{key}' ayarı deneyle değiştirilemez.", $"The environment's '{key}' setting cannot be set by an experiment.");
                // [api-ortam] as world.load takes it
                if (v is double d && EnvironmentValues.Range(prop.Name) is var (least, most) && !(d >= least && d <= most))
                    throw new ToldException(FormattableString.Invariant($"Ortamın '{key}' ayarı {least} … {most} arasında olmalı: {value}"), FormattableString.Invariant($"The environment's '{key}' setting must be within {least} … {most}: {value}"));
                if (v is string s && EnvironmentValues.WordsOf(prop.Name) is { } words)
                    v = EnvironmentValues.Word(prop.Name, s) ?? throw new ToldException($"Ortamın '{key}' ayarı bunlardan biri olmalı: {string.Join(", ", words)}", $"The environment's '{key}' setting must be one of: {string.Join(", ", words)}");
                prop.SetValue(w.Environment, v);
                return;
            }

            var o = Find(w, head);
            var pose = o.Pose;
            switch (key.ToLowerInvariant())
            {
                case "x":
                    o.Pose = new WorldPose { X = Num(value), Y = pose.Y, Z = pose.Z, Roll = pose.Roll, Pitch = pose.Pitch, Yaw = pose.Yaw };
                    return;
                case "y":
                    o.Pose = new WorldPose { X = pose.X, Y = Num(value), Z = pose.Z, Roll = pose.Roll, Pitch = pose.Pitch, Yaw = pose.Yaw };
                    return;
                case "z":
                    o.Pose = new WorldPose { X = pose.X, Y = pose.Y, Z = Num(value), Roll = pose.Roll, Pitch = pose.Pitch, Yaw = pose.Yaw };
                    return;
                case "yaw":
                    o.Pose = new WorldPose { X = pose.X, Y = pose.Y, Z = pose.Z, Roll = pose.Roll, Pitch = pose.Pitch, Yaw = Num(value) };
                    return;
                case "roll":
                    o.Pose = new WorldPose { X = pose.X, Y = pose.Y, Z = pose.Z, Roll = Num(value), Pitch = pose.Pitch, Yaw = pose.Yaw };
                    return;
                case "pitch":
                    o.Pose = new WorldPose { X = pose.X, Y = pose.Y, Z = pose.Z, Roll = pose.Roll, Pitch = Num(value), Yaw = pose.Yaw };
                    return;
                case "mass":
                    o.MassKg = Num(value);
                    return;
                default:
                    o.Parameters[key] = value;
                    return;
            }
        }

        private sealed class Probe
        {
            public Func<double> Read = () => double.NaN;
            public string Reduce = "final";
            public double Sum, SumSq, Min = double.PositiveInfinity, Max = double.NegativeInfinity, Last = double.NaN;
            public int Count;
            public Vec3? LastPos;
            public double Distance;
            public bool IsDistance;

            // [api-deney] a "time ≤ level" reduction: the previous sample, and the moment it crossed
            public (double Level, bool Falling)? Until;
            public double PrevT = double.NaN, PrevV = double.NaN, Crossed = double.NaN;

            // [d19-11] a "period" reduction: every sample, its time
            public List<(double T, double V)>? Swing;

            // [d19-11] a body's or a machine's quantity: its state is as old as the physics' last step, and dated so
            public bool Physical;
        }

        /// <summary>
        /// [d19-11] The mean time between a signal's rising passes through the middle of its swing ((largest + smallest) / 2),
        /// each placed between its two samples; NaN with fewer than two passes.
        /// </summary>
        internal static double Period(IReadOnlyList<(double T, double V)> s)
        {
            if (s.Count < 3) return double.NaN;
            double lo = s.Min(x => x.V), hi = s.Max(x => x.V), mid = (lo + hi) / 2;
            if (!(hi > lo)) return double.NaN;
            double first = double.NaN, last = double.NaN;
            int passes = 0;
            for (int i = 1; i < s.Count; i++)
            {
                if (!(s[i - 1].V < mid && s[i].V >= mid)) continue;
                double t = s[i - 1].T + (s[i].T - s[i - 1].T) * (mid - s[i - 1].V) / (s[i].V - s[i - 1].V);
                if (passes++ == 0) first = t;
                last = t;
            }

            return passes >= 2 ? (last - first) / (passes - 1) : double.NaN;
        }

        /// <summary>
        /// [olcum-grafigi] One run of the experiment's first combination (its first seed) measured through
        /// <paramref name="graph"/>: every node's value, for the node editor's "Dene" to show on its links.
        /// </summary>
        public static MeasureResult Trial(WorldDocument world, ExperimentSpec spec, MeasureGraph graph, CancellationToken cancel = default)
        {
            var problems = graph.Problems();
            if (problems.Count > 0) throw new ToldException(problems);
            var one = ExperimentSpec.FromJson(spec.ToJson());
            one.Metrics.Clear();
            one.Metrics.Add(new ExperimentMetric { Name = "deneme", Graph = graph });
            var w = world.Clone();
            foreach (var f in one.Factors)
                if (f.Levels().Count > 0) Apply(w, f.Target, f.Levels()[0]);
            var results = new List<MeasureResult?>();
            Measure(w, one, one.Seed, cancel, results);
            return results[0]!;
        }

        /// <param name="start">[gercek-checkpoint] the run's start other than its world built afresh (a copy of a checkpoint's state)</param>
        /// <param name="live">commands given to the run before its first step</param>
        internal static double[] Measure(WorldDocument w, ExperimentSpec spec, int seed, CancellationToken cancel, List<MeasureResult?>? graphs = null,
            Func<WorldRunner>? start = null, Action<WorldRunner>? live = null)
        {
            var options = new RunnerOptions { Seed = seed, Clock = spec.Clock, Firmware = spec.Firmware, Esp32Builder = Esp32Builder, Rp2040Builder = Rp2040Builder, AvrBuilder = AvrBuilder };
            if (spec.Tolerances)
            {
                // A new draw of every part's value from its tolerance band per run (the seed picks the "board").
                options.Tolerances = new Design.ToleranceSettings { Mode = Design.ToleranceMode.MonteCarlo, Seed = spec.Seed };
                options.ToleranceRun = seed - spec.Seed;
            }

            using var runner = start?.Invoke() ?? new WorldRunner(w, options);
            live?.Invoke(runner);
            double end = runner.Time + spec.Duration;   // [gercek-checkpoint] from the branch's moment (0 for a run of its own)
            var probes = spec.Metrics.Select(m => m.Graph != null ? new Probe() : ProbeOf(runner, w, m)).ToList();
            // [olcum-grafigi] each graph channel's source recorded whole (its times and values), once however many graphs read it
            var recorded = new Dictionary<string, (Probe Probe, List<double> T, List<double> V)>(StringComparer.Ordinal);
            foreach (var src in spec.Metrics.Where(m => m.Graph != null).SelectMany(m => m.Graph!.Sources()))
                if (!recorded.ContainsKey(src)) recorded[src] = (ProbeOf(runner, w, new ExperimentMetric { Source = src }), new List<double>(), new List<double>());
            double dt = Math.Max(1e-4, spec.SampleInterval);
            void Sample()
            {
                foreach (var (p, ts, vs) in recorded.Values)
                {
                    double v = p.Read();
                    if (p.IsDistance) v = p.Distance;
                    if (double.IsNaN(v)) continue;
                    double at = p.Physical ? runner.Time - runner.StateLag : runner.Time;
                    if (ts.Count > 0 && at <= ts[ts.Count - 1] + 1e-12) continue;
                    ts.Add(at);
                    vs.Add(v);
                }

                foreach (var p in probes)
                {
                    double v = p.Read();
                    if (p.IsDistance)
                    {
                        v = p.Distance;
                    }

                    if (double.IsNaN(v)) continue;
                    // [d19-11] when the value was so: a body's state is the physics' last step, up to a step before the clock
                    // (sampled finer than the step, the same state came twice and a crossing was placed up to a step late)
                    double at = p.Physical ? runner.Time - runner.StateLag : runner.Time;
                    if (p.Swing != null && (p.Swing.Count == 0 || at > p.Swing[p.Swing.Count - 1].T + 1e-12)) p.Swing.Add((at, v));
                    if (p.Until is { } u && double.IsNaN(p.Crossed) && (double.IsNaN(p.PrevT) || at > p.PrevT + 1e-12))
                    {
                        // [api-deney] the first sample at or past the level, the moment placed where the line between the two crosses it
                        bool past = u.Falling ? v <= u.Level : v >= u.Level;
                        if (past)
                            p.Crossed = double.IsNaN(p.PrevV) || p.PrevV == v ? at
                                : p.PrevT + (at - p.PrevT) * Math.Max(0, Math.Min(1, (u.Level - p.PrevV) / (v - p.PrevV)));
                        p.PrevT = at;
                        p.PrevV = v;
                    }

                    p.Last = v;
                    p.Sum += v;
                    p.SumSq += v * v;
                    p.Count++;
                    p.Min = Math.Min(p.Min, v);
                    p.Max = Math.Max(p.Max, v);
                }
            }

            Sample();
            long mark = runner.EventCount;
            var stop = spec.StopWhen is { } when
                ? ApiSession.BuildCondition(when, "stop_when", () => runner, k => runner.ResolveObject(k).Id, new Dictionary<string, Func<double>>(), () => mark, _ => { })
                : null;
            while (runner.Time < end - 1e-9)
            {
                cancel.ThrowIfCancellationRequested();
                runner.Step(Math.Min(dt, end - runner.Time));
                Sample();
                if (stop != null && stop()) break;   // [kosul-durdur] the run's own end
                mark = runner.EventCount;
            }

            // [machine-events] A station whose PLC fell into STOP did not run the cycle being measured: the run failed.
            if (runner.Physics?.Plcs.FirstOrDefault(p => p.Program?.Fault != null) is { } stopped)
                throw new InvalidOperationException($"{stopped.Object.Name}: PLC STOP: {stopped.Program!.FaultEnglish}");

            MeasureSeries? Channel(string src) => recorded.TryGetValue(src, out var r) ? new MeasureSeries(r.T.ToArray(), r.V.ToArray()) : null;
            double Graphed(MeasureGraph graph)
            {
                var r = graph.Evaluate(Channel);
                graphs?.Add(r);
                return r.Criteria.Select(c => c.Value).DefaultIfEmpty(double.NaN).First();
            }

            return probes.Select((p, i) => spec.Metrics[i].Graph is { } graph
                ? Graphed(graph)
                : p.Count == 0 ? double.NaN : p.Until != null ? p.Crossed : p.Swing != null ? Period(p.Swing) : p.Reduce switch
            {
                "mean" or "ortalama" => p.Sum / p.Count,
                "min" or "en az" => p.Min,
                "max" or "en çok" => p.Max,
                "rms" => Math.Sqrt(p.SumSq / p.Count),
                "range" or "aralık" => p.Max - p.Min,
                _ => p.Last
            }).ToArray();
        }

        private static Probe ProbeOf(WorldRunner runner, WorldDocument w, ExperimentMetric m)
        {
            var p = new Probe { Reduce = (m.Reduce ?? "final").Trim().ToLowerInvariant() };
            p.Until = TimeReduction(p.Reduce);
            if (p.Reduce == "period" || p.Reduce == "periyot") p.Swing = new List<(double, double)>();
            string src = m.Source.Trim();
            if (src.StartsWith("latency:", StringComparison.OrdinalIgnoreCase))
            {
                // [latency] d6-5: from a cause rising through its level to its effect rising through its own, each time
                var (from, fromLevel, to, toLevel) = LatencyMeter.Parse(src);
                var cause = ProbeOf(runner, w, new ExperimentMetric { Source = from });
                var effect = ProbeOf(runner, w, new ExperimentMetric { Source = to });
                var meter = new LatencyMeter(cause.Read, fromLevel, effect.Read, toLevel);
                p.Read = () => meter.Sample(runner.Time);
                return p;
            }

            if (src.StartsWith("hinge:", StringComparison.OrdinalIgnoreCase))
            {
                // [canli-mentese] a living hinge's band: hinge:<object>.<band, from 1>.<angle|moment|strain|peak_strain|set_angle|cycles|damage|broken>
                string rest = src.Substring(6);
                int q = rest.LastIndexOf('.'), k = q > 0 ? rest.LastIndexOf('.', q - 1) : -1;
                if (k <= 0 || !int.TryParse(rest.Substring(k + 1, q - k - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int band) || band < 1)
                    throw new ToldException($"'{src}' bir ölçüt değil: hinge:nesne.bant.büyüklük yazın (bant 1'den, büyüklük angle, moment, strain, peak_strain, set_angle, cycles, damage ya da broken).", $"'{src}' is not a metric: write hinge:object.band.quantity (the band from 1, the quantity angle, moment, strain, peak_strain, set_angle, cycles, damage or broken).");
                var ho = Find(w, rest.Substring(0, k));
                string what = rest.Substring(q + 1).ToLowerInvariant();
                // [mesh-bolge] a model's flexible regions are living hinges too
                int bands = WorldPhysics.IsHinged(ho) ? WorldPhysics.HingeCuts(ho).Length : WorldPhysics.SplitByRegions(ho)?.Bands.Count ?? 0;
                if (bands == 0) throw new ToldException($"'{ho.Name}' canlı menteşeli bir parça değil.", $"'{ho.Name}' has no living hinge.");
                if (band > bands) throw new ToldException($"'{ho.Name}' parçasının {bands} bandı var.", $"'{ho.Name}' has {bands} band(s).");
                LivingHinge? Band() => runner.Physics?.LivingHingesOf(ho.Id) is { } list && band <= list.Count ? list[band - 1] : null;
                const double toDeg = 180 / Math.PI;
                p.Read = what switch
                {
                    "angle" => () => Band() is { } h ? h.Angle * toDeg : double.NaN,
                    "moment" => () => Band()?.Moment ?? double.NaN,
                    "strain" => () => Band()?.Strain ?? double.NaN,
                    "peak_strain" => () => Band()?.PeakStrain ?? double.NaN,
                    "set_angle" => () => Band() is { } h ? h.SetAngle * toDeg : double.NaN,
                    "cycles" => () => Band()?.Cycles ?? double.NaN,
                    "damage" => () => Band()?.Damage ?? double.NaN,
                    "broken" => () => Band() is { } h ? (h.Broken ? 1 : 0) : double.NaN,
                    _ => throw new ToldException($"'{what}' bir menteşe büyüklüğü değil: angle, moment, strain, peak_strain, set_angle, cycles, damage ya da broken.", $"'{what}' is not a hinge's quantity: angle, moment, strain, peak_strain, set_angle, cycles, damage or broken.")
                };
                p.Physical = true;
                return p;
            }

            if (src.StartsWith("node:", StringComparison.OrdinalIgnoreCase))
            {
                string node = src.Substring(5);
                p.Read = () => runner.NodeVoltage(node);
                return p;
            }

            // [experiment] the API's observation names measure as they observe (one language for both, H10)
            if (src.StartsWith("machine:", StringComparison.OrdinalIgnoreCase))
            {
                string rest = src.Substring(8);
                int at = rest.LastIndexOf('.');
                if (at <= 0) throw new ToldException($"'{src}' bir ölçüt değil: machine:nesne.büyüklük yazın (machine.get'in anahtarları).", $"'{src}' is not a metric: write machine:object.quantity (machine.get's keys).");
                var mo = Find(w, rest.Substring(0, at));
                string qk = rest.Substring(at + 1);
                var all = runner.Physics is { } ph ? MachineQuantities.Of(ph, w).Where(q => q.Object.Id == mo.Id).ToList() : new List<MachineQuantities.Quantity>();
                if (all.Count == 0) throw new ToldException($"'{mo.Name}' bir makine değil.", $"'{mo.Name}' is not a machine.");
                var quantity = all.FirstOrDefault(q => string.Equals(q.Key, qk, StringComparison.OrdinalIgnoreCase))
                               ?? throw new ToldException($"'{mo.Name}' makinesinin '{qk}' büyüklüğü yok ({string.Join(", ", all.Select(q => q.Key))}).", $"The machine '{mo.Name}' has no quantity '{qk}' ({string.Join(", ", all.Select(q => q.Key))}).");
                p.Read = quantity.Read;
                p.Physical = true;
                return p;
            }

            if (src.StartsWith("pin:", StringComparison.OrdinalIgnoreCase))
            {
                string rest = src.Substring(4);
                int at = rest.IndexOf('.');
                var pin = at > 0 ? runner.PinDevice(rest.Substring(0, at), rest.Substring(at + 1)) : runner.PinDevice(null, rest);
                p.Read = () => pin.Voltage;
                return p;
            }

            if (src.StartsWith("pose:", StringComparison.OrdinalIgnoreCase)) src = src.Substring(5);

            int dot = src.LastIndexOf('.');
            if (dot <= 0) throw new ToldException($"'{src}' bir ölçüt değil: nesne.x, nesne.speed … ya da node:… yazın.", $"'{src}' is not a metric: write object.x, object.speed … or node:….");
            var o = Find(w, src.Substring(0, dot));
            string key = src.Substring(dot + 1).ToLowerInvariant();
            BodyState? State() => runner.TryGetBody(o.Id, out var s) ? s : (BodyState?)null;
            // [hf-kiyas] the object's centre of mass, every solid of it by its mass (a bending sheet: its mean frame). Its origin
            // (x, y, z) is the base point it was placed by and turns with it: a rolling ball's traced a cycloid, so its speed
            // read 0 … 2v and its path ran long. Speed and path are the centre of mass's; without a world, the origin's.
            (Vec3 Position, Vec3 Velocity)? Centre()
            {
                if (runner.Physics is not { } ph) return State() is { } s ? (s.Position, s.Velocity) : null;
                if (ph.SheetFrameOf(o.Id) is { } sheet) return (sheet.Position, sheet.Velocity);
                var bodies = ph.BodiesOf(o.Id);
                if (bodies.Count == 0) return State() is { } s0 ? (s0.Position, s0.Velocity) : null;
                double mass = 0;
                Vec3 at = Vec3.Zero, v = Vec3.Zero;
                foreach (var b in bodies)
                {
                    double m = b.IsStatic ? 0 : Math.Max(0, b.Mass);
                    mass += m;
                    at += b.Position * m;
                    v += b.Velocity * m;
                }

                return mass > 0 ? (at * (1 / mass), v * (1 / mass)) : (bodies[0].Position, Vec3.Zero);
            }

            p.Physical = true;
            const double deg = 180 / Math.PI;
            switch (key)
            {
                case "x":
                    p.Read = () => State()?.Position.X ?? double.NaN;
                    break;
                case "y":
                    p.Read = () => State()?.Position.Y ?? double.NaN;
                    break;
                case "z":
                    p.Read = () => State()?.Position.Z ?? double.NaN;
                    break;
                case "cx":
                    p.Read = () => Centre()?.Position.X ?? double.NaN;
                    break;
                case "cy":
                    p.Read = () => Centre()?.Position.Y ?? double.NaN;
                    break;
                case "cz":
                    p.Read = () => Centre()?.Position.Z ?? double.NaN;
                    break;
                case "speed":
                    p.Read = () => Centre()?.Velocity.Length ?? double.NaN;
                    break;
                case "roll":
                    p.Read = () => State() is { } s ? s.Orientation.ToEuler().Roll * deg : double.NaN;
                    break;
                case "pitch":
                    p.Read = () => State() is { } s ? s.Orientation.ToEuler().Pitch * deg : double.NaN;
                    break;
                case "yaw":
                    p.Read = () => State() is { } s ? s.Orientation.ToEuler().Yaw * deg : double.NaN;
                    break;
                case "tilt":
                    // [api-deney] how far its own up leans from the world's: a sheet's tilt from lying flat, whichever way
                    p.Read = () => State() is { } s ? Math.Acos(Math.Max(-1, Math.Min(1, s.Orientation.Rotate(Vec3.UnitZ).Z))) * deg : double.NaN;
                    break;
                case "temperature":
                    p.Read = () => runner.Physics?.TemperatureOf(o.Id) ?? double.NaN;
                    break;
                case "distance":
                    p.IsDistance = true;
                    p.Read = () =>
                    {
                        if (Centre() is not { } c) return double.NaN;
                        if (p.LastPos is { } last) p.Distance += (c.Position - last).Length;
                        p.LastPos = c.Position;
                        return p.Distance;
                    };
                    break;
                default:
                    throw new ToldException($"'{key}' ölçülemiyor: x, y, z, cx, cy, cz, speed, distance, roll, pitch, yaw, tilt, temperature ya da node:… kullanın.", $"'{key}' cannot be measured: use x, y, z, cx, cy, cz, speed, distance, roll, pitch, yaw, tilt, temperature or node:….");
            }

            return p;
        }
    }
}
