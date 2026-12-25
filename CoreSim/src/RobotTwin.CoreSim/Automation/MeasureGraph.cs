using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Numerics;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>[olcum-grafigi] What travels on a link: a signal over time, a 0/1 signal (a threshold's), or one number.</summary>
    public enum MeasurePortType
    {
        Signal,
        Logic,
        Number
    }

    /// <summary>[olcum-grafigi] One node of a measurement graph: its kind, its settings, where it sits on the canvas.</summary>
    public sealed class MeasureNode
    {
        public string Id { get; set; } = "";

        public string Kind { get; set; } = "";

        public Dictionary<string, string> Params { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public double X { get; set; }

        public double Y { get; set; }

        public string Param(string key, string fallback = "") => Params.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;
    }

    /// <summary>[olcum-grafigi] A link from a node's output to another node's input (by the input's key: in, a, b).</summary>
    public sealed class MeasureLink
    {
        public string From { get; set; } = "";

        public string To { get; set; } = "";

        public string Input { get; set; } = "in";
    }

    /// <summary>[olcum-grafigi] A kind of node: its inputs (key and type), its output's type, its settings.</summary>
    public sealed class MeasureKind
    {
        internal MeasureKind(string key, string label, (string Key, MeasurePortType Type)[] inputs, MeasurePortType? output, string[] settings, string group)
        {
            Key = key;
            Label = label;
            Inputs = inputs;
            Output = output;
            Settings = settings;
            Group = group;
        }

        public string Key { get; }
        public string Label { get; }
        public IReadOnlyList<(string Key, MeasurePortType Type)> Inputs { get; }

        /// <summary>The output's type; null for an end (a criterion, a trace).</summary>
        public MeasurePortType? Output { get; }

        public IReadOnlyList<string> Settings { get; }

        /// <summary>Kanal, İşlem, Özet or Çıkış: how the add menu groups it.</summary>
        public string Group { get; }
    }

    /// <summary>A sampled signal: each sample's time (s, rising) and value.</summary>
    public sealed class MeasureSeries
    {
        public MeasureSeries(double[] t, double[] v)
        {
            T = t;
            V = v;
        }

        public double[] T { get; }
        public double[] V { get; }
        public int Count => T.Length;
    }

    /// <summary>[olcum-grafigi] What a graph gave: each node's value (a number's, or a signal's last), its criteria and traces.</summary>
    public sealed class MeasureResult
    {
        public Dictionary<string, MeasureSeries> Signals { get; } = new Dictionary<string, MeasureSeries>(StringComparer.Ordinal);

        public Dictionary<string, double> Numbers { get; } = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Each criterion node: its value, its acceptance text and whether it holds (null without one).</summary>
        public List<(string Node, string Name, double Value, string? Accept, bool? Holds)> Criteria { get; } = new List<(string, string, double, string?, bool?)>();

        /// <summary>Each trace node: its name and the signal it draws (on the scope, into the CSV).</summary>
        public List<(string Node, string Name, MeasureSeries Series)> Traces { get; } = new List<(string, string, MeasureSeries)>();

        /// <summary>The value on a node's output as a link shows it while running: a number, or a signal's latest sample.</summary>
        public double ValueOf(string node) =>
            Numbers.TryGetValue(node, out double n) ? n : Signals.TryGetValue(node, out var s) && s.Count > 0 ? s.V[s.Count - 1] : double.NaN;
    }

    /// <summary>
    /// [olcum-grafigi] A measurement graph: channels (whatever an experiment or the API observes: a node's voltage, a body's
    /// speed, a machine's quantity, a scope channel) through filters, a derivative, an integral, arithmetic and thresholds,
    /// reduced to numbers (RMS, mean, the largest, a spectrum's peak, the first time a threshold rose), ending in a
    /// criterion (an experiment's measurement, with its acceptance) or a trace (on the scope, into the CSV). One file for the
    /// app's node editor, the headless experiment and the AI: the experiment spec carries it in its metric.
    /// Links are typed: a number does not go where a signal is wanted; a 0/1 signal goes wherever a signal does.
    /// </summary>
    public sealed partial class MeasureGraph
    {
        public List<MeasureNode> Nodes { get; set; } = new List<MeasureNode>();

        public List<MeasureLink> Links { get; set; } = new List<MeasureLink>();

        private static readonly (string, MeasurePortType)[] One = { ("in", MeasurePortType.Signal) };

        /// <summary>Every kind, in the add menu's order.</summary>
        public static readonly IReadOnlyList<MeasureKind> Kinds = new[]
        {
            new MeasureKind("channel", "Kanal", Array.Empty<(string, MeasurePortType)>(), MeasurePortType.Signal, new[] { "source" }, "Kanal"),
            new MeasureKind("lowpass", "Alçak geçiren süzgeç", One, MeasurePortType.Signal, new[] { "fc" }, "İşlem"),
            new MeasureKind("highpass", "Yüksek geçiren süzgeç", One, MeasurePortType.Signal, new[] { "fc" }, "İşlem"),
            new MeasureKind("derivative", "Türev", One, MeasurePortType.Signal, Array.Empty<string>(), "İşlem"),
            new MeasureKind("integral", "İntegral", One, MeasurePortType.Signal, Array.Empty<string>(), "İşlem"),
            new MeasureKind("scale", "Ölçek", One, MeasurePortType.Signal, new[] { "gain", "offset" }, "İşlem"),
            new MeasureKind("abs", "Mutlak değer", One, MeasurePortType.Signal, Array.Empty<string>(), "İşlem"),
            new MeasureKind("math", "İki kanal", new[] { ("a", MeasurePortType.Signal), ("b", MeasurePortType.Signal) }, MeasurePortType.Signal, new[] { "op" }, "İşlem"),
            new MeasureKind("threshold", "Eşik", One, MeasurePortType.Logic, new[] { "level", "hysteresis" }, "İşlem"),
            new MeasureKind("reduce", "Özet", One, MeasurePortType.Number, new[] { "how" }, "Özet"),
            new MeasureKind("fft", "FFT", One, MeasurePortType.Number, new[] { "what", "min_hz" }, "Özet"),
            new MeasureKind("edge", "Kenar", new[] { ("in", MeasurePortType.Logic) }, MeasurePortType.Number, new[] { "what" }, "Özet"),
            new MeasureKind("criterion", "Ölçüt", new[] { ("in", MeasurePortType.Number) }, null, new[] { "name", "accept" }, "Çıkış"),
            new MeasureKind("trace", "İz", One, null, new[] { "name" }, "Çıkış"),
        };

        /// <summary>The settings' choices, where a setting takes one of a few.</summary>
        public static readonly IReadOnlyDictionary<string, string[]> Choices = new Dictionary<string, string[]>
        {
            ["op"] = new[] { "+", "-", "*", "/" },
            ["how"] = new[] { "rms", "mean", "min", "max", "range", "final", "period" },
            ["what:fft"] = new[] { "peak_hz", "peak_amplitude" },
            ["what:edge"] = new[] { "first_rise", "first_fall", "rises", "high_time", "duty" },
        };

        public static MeasureKind? KindOf(string kind) => Kinds.FirstOrDefault(k => string.Equals(k.Key, kind, StringComparison.OrdinalIgnoreCase));

        public MeasureNode? Node(string id) => Nodes.FirstOrDefault(n => n.Id == id);

        private static readonly System.Text.Json.JsonSerializerOptions Json = new System.Text.Json.JsonSerializerOptions
        {
            WriteIndented = true, PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
        };

        /// <summary>The graph as its file holds it (as an experiment spec's metric carries it).</summary>
        public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this, Json);

        public static MeasureGraph FromJson(string json) => System.Text.Json.JsonSerializer.Deserialize<MeasureGraph>(json, Json) ?? new MeasureGraph();

        /// <summary>A copy to edit, the original left as it was.</summary>
        public MeasureGraph Copy() => FromJson(ToJson());

        /// <summary>Whether a link may carry <paramref name="from"/> into an input of <paramref name="to"/>: the same, or 0/1 into a signal.</summary>
        public static bool Fits(MeasurePortType from, MeasurePortType to) => from == to || (from == MeasurePortType.Logic && to == MeasurePortType.Signal);

        /// <summary>A new node's id: the kind's key and the first free number.</summary>
        public string NewId(string kind)
        {
            for (int i = 1; ; i++)
            {
                string id = kind + i.ToString(CultureInfo.InvariantCulture);
                if (Node(id) == null) return id;
            }
        }

        /// <summary>A node with its kind's usual settings.</summary>
        public MeasureNode Add(string kind, double x = 0, double y = 0, IDictionary<string, string>? settings = null)
        {
            var k = KindOf(kind) ?? throw new ToldException($"'{kind}' bir düğüm türü değil ({string.Join(", ", Kinds.Select(x => x.Key))}).", $"'{kind}' is not a kind of node ({string.Join(", ", Kinds.Select(x => x.Key))}).");
            var n = new MeasureNode { Id = NewId(k.Key), Kind = k.Key, X = x, Y = y };
            foreach (var (key, value) in Defaults(k.Key)) n.Params[key] = value;
            if (settings != null) foreach (var kv in settings) n.Params[kv.Key] = kv.Value;
            Nodes.Add(n);
            return n;
        }

        private static IEnumerable<(string, string)> Defaults(string kind)
        {
            switch (kind)
            {
                case "lowpass":
                case "highpass": yield return ("fc", "10"); break;
                case "scale": yield return ("gain", "1"); yield return ("offset", "0"); break;
                case "math": yield return ("op", "-"); break;
                case "threshold": yield return ("level", "0.5"); yield return ("hysteresis", "0"); break;
                case "reduce": yield return ("how", "rms"); break;
                case "fft": yield return ("what", "peak_hz"); yield return ("min_hz", "0"); break;
                case "edge": yield return ("what", "first_rise"); break;
            }
        }

        /// <summary>Links <paramref name="from"/>'s output to <paramref name="to"/>'s input, replacing what that input had; refused when the types differ.</summary>
        public MeasureLink Connect(string from, string to, string input = "in")
        {
            var a = Node(from) ?? throw new ToldException($"'{from}' adlı düğüm yok.", $"There is no node '{from}'.");
            var b = Node(to) ?? throw new ToldException($"'{to}' adlı düğüm yok.", $"There is no node '{to}'.");
            var ka = KindOf(a.Kind)!;
            var kb = KindOf(b.Kind)!;
            if (ka.Output is not MeasurePortType outType) throw new ToldException($"'{a.Id}' ({ka.Label}) bir çıkış; ondan bağ çıkmaz.", $"'{a.Id}' ({ka.Key}) is an output; no link leaves it.");
            var port = kb.Inputs.FirstOrDefault(p => p.Key == input);
            if (port.Key == null) throw new ToldException($"'{b.Id}' ({kb.Label}) düğümünün '{input}' girişi yok ({string.Join(", ", kb.Inputs.Select(p => p.Key))}).", $"The node '{b.Id}' ({kb.Key}) has no input '{input}' ({string.Join(", ", kb.Inputs.Select(p => p.Key))}).");
            if (!Fits(outType, port.Type)) throw new ToldException($"{TypeName(outType)} {TypeName(port.Type)} girişine bağlanmaz ('{a.Id}' → '{b.Id}.{input}').", $"{TypeNameEnglish(outType)} cannot go into {TypeNameEnglish(port.Type)} ('{a.Id}' → '{b.Id}.{input}').");
            if (from == to || Reaches(to, from)) throw new ToldException($"'{a.Id}' → '{b.Id}' bir döngü kurar.", $"'{a.Id}' → '{b.Id}' would close a loop.");
            Links.RemoveAll(l => l.To == to && l.Input == input);
            var link = new MeasureLink { From = from, To = to, Input = input };
            Links.Add(link);
            return link;
        }

        public static string TypeName(MeasurePortType t) => t switch
        {
            MeasurePortType.Signal => "sinyal",
            MeasurePortType.Logic => "0/1 sinyali",
            _ => "sayı"
        };

        private static string TypeNameEnglish(MeasurePortType t) => t switch
        {
            MeasurePortType.Signal => "a signal",
            MeasurePortType.Logic => "a 0/1 signal",
            _ => "a number"
        };

        /// <summary>Whether <paramref name="to"/> is downstream of <paramref name="from"/>.</summary>
        private bool Reaches(string from, string to)
        {
            var seen = new HashSet<string>();
            var stack = new Stack<string>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                string at = stack.Pop();
                if (at == to) return true;
                if (!seen.Add(at)) continue;
                foreach (var l in Links) if (l.From == at) stack.Push(l.To);
            }

            return false;
        }

        public void Remove(string id)
        {
            Nodes.RemoveAll(n => n.Id == id);
            Links.RemoveAll(l => l.From == id || l.To == id);
        }

        /// <summary>The channels' sources (as an experiment's metric names them), each once.</summary>
        public IEnumerable<string> Sources() => Nodes.Where(n => n.Kind == "channel").Select(n => n.Param("source")).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal);

        /// <summary>Everything wrong with the graph at once: unknown kinds, unlinked inputs, mismatched types, cycles, settings that are not numbers.</summary>
        public List<Told> Problems()
        {
            var problems = new List<Told>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in Nodes)
            {
                if (string.IsNullOrWhiteSpace(n.Id) || !ids.Add(n.Id)) problems.Add(($"'{n.Id}': her düğümün kendi adı olmalı.", $"'{n.Id}': every node must have a name of its own."));
                var k = KindOf(n.Kind);
                if (k == null)
                {
                    problems.Add(($"'{n.Id}': '{n.Kind}' bir düğüm türü değil.", $"'{n.Id}': '{n.Kind}' is not a kind of node."));
                    continue;
                }

                foreach (var port in k.Inputs)
                    if (!Links.Any(l => l.To == n.Id && l.Input == port.Key))
                        problems.Add(($"'{n.Id}' ({k.Label}): '{port.Key}' girişi bağlı değil.", $"'{n.Id}' ({k.Key}): input '{port.Key}' is not linked."));
                if (k.Key == "channel" && n.Param("source").Length == 0) problems.Add(($"'{n.Id}' (Kanal): neyi ölçtüğü yazılmalı (node:NET, machine:nesne.x, nesne.speed …).", $"'{n.Id}' (Channel): write what it measures (node:NET, machine:object.x, object.speed …)."));
                foreach (string s in new[] { "fc", "gain", "offset", "level", "hysteresis", "min_hz" })
                    if (k.Settings.Contains(s) && !Num(n.Param(s, "0"), out _)) problems.Add(($"'{n.Id}' ({k.Label}): {s} bir sayı olmalı.", $"'{n.Id}' ({k.Key}): {s} must be a number."));
                if ((k.Key == "lowpass" || k.Key == "highpass") && (!Num(n.Param("fc", "10"), out double fc) || fc <= 0)) problems.Add(($"'{n.Id}' ({k.Label}): köşe frekansı sıfırdan büyük olmalı.", $"'{n.Id}' ({k.Key}): the corner frequency must be above zero."));
                foreach (string s in k.Settings)
                {
                    string key = Choices.ContainsKey(s + ":" + k.Key) ? s + ":" + k.Key : s;
                    if (Choices.TryGetValue(key, out var options) && !options.Contains(n.Param(s, options[0]), StringComparer.OrdinalIgnoreCase))
                        problems.Add(($"'{n.Id}' ({k.Label}): {s} '{n.Param(s)}' değil, şunlardan biri: {string.Join(", ", options)}.", $"'{n.Id}' ({k.Key}): {s} is not '{n.Param(s)}' but one of: {string.Join(", ", options)}."));
                }

                if (k.Key == "criterion" && n.Param("accept").Length > 0)
                {
                    try
                    {
                        AcceptCriterion.Parse(n.Param("accept"));
                    }
                    catch (ArgumentException ex)
                    {
                        problems.Add(Told.Of(ex).Under($"'{n.Id}' (Ölçüt): ", $"'{n.Id}' (Criterion): "));
                    }
                }
            }

            foreach (var l in Links)
            {
                var a = Node(l.From);
                var b = Node(l.To);
                if (a == null || b == null)
                {
                    problems.Add(($"Bağ '{l.From}' → '{l.To}': iki ucu da var olan düğüm olmalı.", $"Link '{l.From}' → '{l.To}': both its ends must be nodes there are."));
                    continue;
                }

                var ka = KindOf(a.Kind);
                var kb = KindOf(b.Kind);
                if (ka == null || kb == null) continue;
                var port = kb.Inputs.FirstOrDefault(p => p.Key == l.Input);
                if (port.Key == null) problems.Add(($"Bağ '{l.From}' → '{l.To}.{l.Input}': öyle bir giriş yok.", $"Link '{l.From}' → '{l.To}.{l.Input}': there is no such input."));
                else if (ka.Output is not MeasurePortType o) problems.Add(($"Bağ '{l.From}' → '{l.To}': '{l.From}' bir çıkış; ondan bağ çıkmaz.", $"Link '{l.From}' → '{l.To}': '{l.From}' is an output; no link leaves it."));
                else if (!Fits(o, port.Type)) problems.Add(($"Bağ '{l.From}' → '{l.To}.{l.Input}': {TypeName(o)} {TypeName(port.Type)} girişine bağlanmaz.", $"Link '{l.From}' → '{l.To}.{l.Input}': {TypeNameEnglish(o)} cannot go into {TypeNameEnglish(port.Type)}."));
            }

            if (Order() == null) problems.Add(("Grafikte döngü var: bir düğümün çıkışı kendi girişine dönüyor.", "The graph has a loop: a node's output comes back to its own input."));
            return problems;
        }

        /// <summary>The nodes in an order where each comes after what feeds it; null with a cycle.</summary>
        private List<MeasureNode>? Order()
        {
            var indegree = Nodes.ToDictionary(n => n.Id, n => Links.Count(l => l.To == n.Id && Node(l.From) != null), StringComparer.Ordinal);
            var ready = new Queue<MeasureNode>(Nodes.Where(n => indegree[n.Id] == 0));
            var order = new List<MeasureNode>();
            while (ready.Count > 0)
            {
                var n = ready.Dequeue();
                order.Add(n);
                foreach (var l in Links.Where(l => l.From == n.Id))
                    if (indegree.ContainsKey(l.To) && --indegree[l.To] == 0) ready.Enqueue(Node(l.To)!);
            }

            return order.Count == Nodes.Count ? order : null;
        }

        /// <summary>
        /// Runs the graph over the channels' samples (each source's times and values, as <paramref name="channel"/> gives them;
        /// a source it does not know gives no samples). A node whose input has no samples gives NaN, and so does all after it.
        /// </summary>
        public MeasureResult Evaluate(Func<string, MeasureSeries?> channel)
        {
            var problems = Problems();
            if (problems.Count > 0) throw new ToldException(problems);
            var result = new MeasureResult();
            MeasureSeries Empty() => new MeasureSeries(Array.Empty<double>(), Array.Empty<double>());
            MeasureSeries In(MeasureNode n, string input = "in")
            {
                var l = Links.First(x => x.To == n.Id && x.Input == input);
                return result.Signals.TryGetValue(l.From, out var s) ? s : Empty();
            }

            double InNumber(MeasureNode n) => result.Numbers.TryGetValue(Links.First(x => x.To == n.Id).From, out double v) ? v : double.NaN;
            foreach (var n in Order()!)
            {
                double P(string key, double fallback) => Num(n.Param(key), out double v) ? v : fallback;
                switch (n.Kind)
                {
                    case "channel": result.Signals[n.Id] = channel(n.Param("source")) ?? Empty(); break;
                    case "lowpass": result.Signals[n.Id] = LowPass(In(n), P("fc", 10)); break;
                    case "highpass":
                    {
                        var x = In(n);
                        var lp = LowPass(x, P("fc", 10));
                        result.Signals[n.Id] = new MeasureSeries(x.T, x.V.Select((v, i) => v - lp.V[i]).ToArray());
                        break;
                    }

                    case "derivative": result.Signals[n.Id] = Derivative(In(n)); break;
                    case "integral": result.Signals[n.Id] = Integral(In(n)); break;
                    case "scale":
                    {
                        var x = In(n);
                        double g = P("gain", 1), o = P("offset", 0);
                        result.Signals[n.Id] = new MeasureSeries(x.T, x.V.Select(v => v * g + o).ToArray());
                        break;
                    }

                    case "abs":
                    {
                        var x = In(n);
                        result.Signals[n.Id] = new MeasureSeries(x.T, x.V.Select(Math.Abs).ToArray());
                        break;
                    }

                    case "math": result.Signals[n.Id] = Combine(In(n, "a"), In(n, "b"), n.Param("op", "-")); break;
                    case "threshold": result.Signals[n.Id] = Threshold(In(n), P("level", 0.5), Math.Abs(P("hysteresis", 0))); break;
                    case "reduce": result.Numbers[n.Id] = Reduce(In(n), n.Param("how", "rms").ToLowerInvariant()); break;
                    case "fft": result.Numbers[n.Id] = Fft(In(n), n.Param("what", "peak_hz").ToLowerInvariant(), P("min_hz", 0)); break;
                    case "edge": result.Numbers[n.Id] = Edge(In(n), n.Param("what", "first_rise").ToLowerInvariant()); break;
                    case "criterion":
                    {
                        double v = InNumber(n);
                        string? accept = n.Param("accept").Length > 0 ? n.Param("accept") : null;
                        bool? holds = accept != null ? AcceptCriterion.Parse(accept).Holds(v) : (bool?)null;
                        result.Numbers[n.Id] = v;
                        result.Criteria.Add((n.Id, n.Param("name", n.Id), v, accept, holds));
                        break;
                    }

                    case "trace": result.Traces.Add((n.Id, n.Param("name", n.Id), In(n))); break;
                }
            }

            return result;
        }

        private static bool Num(string s, out double v) =>
            double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>A first-order low-pass at <paramref name="fc"/> Hz, exact for each step's own length (samples need not be even).</summary>
        internal static MeasureSeries LowPass(MeasureSeries x, double fc)
        {
            var y = new double[x.Count];
            if (x.Count == 0) return new MeasureSeries(x.T, y);
            double tau = 1 / (2 * Math.PI * Math.Max(1e-12, fc));
            y[0] = x.V[0];
            for (int i = 1; i < x.Count; i++)
            {
                double a = 1 - Math.Exp(-Math.Max(0, x.T[i] - x.T[i - 1]) / tau);
                y[i] = y[i - 1] + a * (x.V[i] - y[i - 1]);
            }

            return new MeasureSeries(x.T, y);
        }

        internal static MeasureSeries Derivative(MeasureSeries x)
        {
            var y = new double[x.Count];
            for (int i = 0; i < x.Count; i++)
            {
                int a = Math.Max(0, i - 1), b = Math.Min(x.Count - 1, i + 1);
                double dt = x.T[b] - x.T[a];
                y[i] = dt > 0 ? (x.V[b] - x.V[a]) / dt : 0;
            }

            return new MeasureSeries(x.T, y);
        }

        internal static MeasureSeries Integral(MeasureSeries x)
        {
            var y = new double[x.Count];
            for (int i = 1; i < x.Count; i++) y[i] = y[i - 1] + 0.5 * (x.V[i] + x.V[i - 1]) * (x.T[i] - x.T[i - 1]);
            return new MeasureSeries(x.T, y);
        }

        /// <summary>A op B on A's times, B read between its own samples.</summary>
        internal static MeasureSeries Combine(MeasureSeries a, MeasureSeries b, string op)
        {
            var y = new double[a.Count];
            for (int i = 0; i < a.Count; i++)
            {
                double bv = At(b, a.T[i]);
                y[i] = op switch
                {
                    "+" => a.V[i] + bv,
                    "*" or "×" => a.V[i] * bv,
                    "/" or "÷" => bv != 0 ? a.V[i] / bv : double.NaN,
                    _ => a.V[i] - bv
                };
            }

            return new MeasureSeries(a.T, y);
        }

        private static double At(MeasureSeries s, double t)
        {
            if (s.Count == 0) return double.NaN;
            if (t <= s.T[0]) return s.V[0];
            if (t >= s.T[s.Count - 1]) return s.V[s.Count - 1];
            int i = Array.BinarySearch(s.T, t);
            if (i >= 0) return s.V[i];
            i = ~i;
            double f = (t - s.T[i - 1]) / (s.T[i] - s.T[i - 1]);
            return s.V[i - 1] + f * (s.V[i] - s.V[i - 1]);
        }

        /// <summary>1 above the level, 0 below it; with hysteresis it rises above level + h/2 and falls below level − h/2.</summary>
        internal static MeasureSeries Threshold(MeasureSeries x, double level, double hysteresis)
        {
            var y = new double[x.Count];
            bool high = x.Count > 0 && x.V[0] > level;
            for (int i = 0; i < x.Count; i++)
            {
                if (!high && x.V[i] > level + hysteresis / 2) high = true;
                else if (high && x.V[i] < level - hysteresis / 2) high = false;
                y[i] = high ? 1 : 0;
            }

            return new MeasureSeries(x.T, y);
        }

        /// <summary>The time-weighted mean, RMS, the extremes, the last value, or the period of its swing.</summary>
        internal static double Reduce(MeasureSeries x, string how)
        {
            var finite = Enumerable.Range(0, x.Count).Where(i => !double.IsNaN(x.V[i]) && !double.IsInfinity(x.V[i])).ToList();
            if (finite.Count == 0) return double.NaN;
            switch (how)
            {
                case "min": return finite.Min(i => x.V[i]);
                case "max": return finite.Max(i => x.V[i]);
                case "range": return finite.Max(i => x.V[i]) - finite.Min(i => x.V[i]);
                case "final": return x.V[finite[finite.Count - 1]];
                case "period": return ExperimentRunner.Period(finite.Select(i => (x.T[i], x.V[i])).ToList());
            }

            if (finite.Count == 1) return how == "rms" ? Math.Abs(x.V[finite[0]]) : x.V[finite[0]];
            // over time, as a meter averages: each stretch between two samples weighs its length (trapezoids)
            double sum = 0, sumSq = 0, span = 0;
            for (int k = 1; k < finite.Count; k++)
            {
                int i = finite[k - 1], j = finite[k];
                double dt = x.T[j] - x.T[i];
                if (dt <= 0) continue;
                sum += 0.5 * (x.V[i] + x.V[j]) * dt;
                sumSq += 0.5 * (x.V[i] * x.V[i] + x.V[j] * x.V[j]) * dt;   // the samples' squares, as a meter squares what it samples
                span += dt;
            }

            if (span <= 0) return how == "rms" ? Math.Sqrt(finite.Average(i => x.V[i] * x.V[i])) : finite.Average(i => x.V[i]);
            return how == "rms" ? Math.Sqrt(Math.Max(0, sumSq / span)) : sum / span;
        }

        /// <summary>The spectrum's highest line (above min_hz): its frequency (Hz) or its amplitude; the signal read on an even grid at its mean step.</summary>
        internal static double Fft(MeasureSeries x, string what, double minHz)
        {
            if (x.Count < 4) return double.NaN;
            double span = x.T[x.Count - 1] - x.T[0];
            if (!(span > 0)) return double.NaN;
            double dt = span / (x.Count - 1);
            var even = new double[x.Count];
            for (int i = 0; i < even.Length; i++) even[i] = At(x, x.T[0] + i * dt);
            var sp = Spectral.AmplitudeSpectrum(even, 1 / dt);
            double f = sp.PeakFrequency(Math.Max(minHz, 1e-12));
            if (what == "peak_hz") return f;
            int best = -1;
            for (int i = 1; i < sp.Amplitude.Length; i++)
                if (sp.Frequency[i] >= minHz && (best < 0 || sp.Amplitude[i] > sp.Amplitude[best])) best = i;
            return best < 0 ? double.NaN : sp.Line(best).Amplitude;
        }

        /// <summary>A 0/1 signal's first rise or fall (s), how many times it rose, how long it was high (s), its share of time high.</summary>
        internal static double Edge(MeasureSeries x, string what)
        {
            if (x.Count == 0) return double.NaN;
            int rises = 0;
            double first = double.NaN, high = 0;
            for (int i = 1; i < x.Count; i++)
            {
                bool was = x.V[i - 1] > 0.5, now = x.V[i] > 0.5;
                if (was) high += x.T[i] - x.T[i - 1];
                if (!was && now)
                {
                    rises++;
                    if (what == "first_rise" && double.IsNaN(first)) first = x.T[i];
                }

                if (was && !now && what == "first_fall" && double.IsNaN(first)) first = x.T[i];
            }

            double span = x.T[x.Count - 1] - x.T[0];
            return what switch
            {
                "rises" => rises,
                "high_time" => high,
                "duty" => span > 0 ? high / span : double.NaN,
                _ => first
            };
        }
    }
}
