using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>[param] A named value of a model ("genislik = 60", "delik_x = genislik / 2 - 10").</summary>
    public sealed class ModelParameter
    {
        public string Name { get; set; } = "";

        /// <summary>A number or a formula of other parameters (Modeling/Expressions.cs).</summary>
        public string Expression { get; set; } = "0";

        public string Comment { get; set; } = "";

        /// <summary>What the formula came to when the parameters were last worked out.</summary>
        [JsonIgnore]
        public double Value { get; internal set; }

        /// <summary>Why it could not be worked out, if it could not.</summary>
        [JsonIgnore]
        public string? Error { get; internal set; }

        public ModelParameter Clone() => new ModelParameter { Name = Name, Expression = Expression, Comment = Comment, Value = Value, Error = Error };
    }

    /// <summary>
    /// [param] The model's parameters worked out in the order they need each other (a loop is reported, not followed), and
    /// pushed into what is bound to them: a part's dimensions (<see cref="PrimitiveSpec.Expressions"/>), its features' measures
    /// (<see cref="ModelFeature.Expressions"/>) and a dimensioned sketch's dimensions (<see cref="SketchConstraint.Expression"/>),
    /// whose sketches are then solved again.
    /// </summary>
    public static class ModelParameters
    {
        /// <summary>Works every parameter out; returns the problems (unknown names, loops, bad formulas), empty when none.</summary>
        public static List<string> Evaluate(ModelDocument doc)
        {
            var problems = new List<string>();
            var list = doc.Parameters ?? new List<ModelParameter>();
            var byName = new Dictionary<string, ModelParameter>(StringComparer.Ordinal);
            foreach (var p in list)
            {
                p.Error = null;
                if (!Expression.IsName(p.Name)) p.Error = $"'{p.Name}' ad olamaz";
                else if (byName.ContainsKey(p.Name)) p.Error = $"'{p.Name}' iki kez tanımlı";
                else byName[p.Name] = p;
            }

            var state = new Dictionary<string, int>(StringComparer.Ordinal);   // 1 working out, 2 done
            double? Value(string name, List<string> path)
            {
                if (!byName.TryGetValue(name, out var p)) return null;
                if (state.TryGetValue(name, out int s))
                {
                    if (s == 2) return p.Error == null ? p.Value : (double?)null;
                    p.Error = "döngü: " + string.Join(" → ", path.Concat(new[] { name }));
                    return null;
                }

                state[name] = 1;
                path.Add(name);
                string? inner = null;
                bool ok = Expression.TryEvaluate(p.Expression, n =>
                {
                    double? v = Value(n, path);
                    if (v == null && inner == null) inner = byName.TryGetValue(n, out var q) && q.Error != null ? $"'{n}' çözülemedi" : $"'{n}' tanımlı değil";
                    return v;
                }, out double value, out string? error);
                path.RemoveAt(path.Count - 1);
                state[name] = 2;
                if (p.Error != null) return null;   // a loop through it
                if (!ok)
                {
                    p.Error = inner ?? error;
                    return null;
                }

                p.Value = value;
                return value;
            }

            foreach (var p in list)
                if (p.Error == null && byName.TryGetValue(p.Name, out var same) && ReferenceEquals(same, p))
                    Value(p.Name, new List<string>());
            foreach (var p in list)
                if (p.Error != null) problems.Add($"{p.Name}: {p.Error}");
            return problems;
        }

        /// <summary>The value of a formula with the model's parameters (as last worked out).</summary>
        public static bool TryValue(ModelDocument doc, string formula, out double value, out string? error)
        {
            var map = (doc.Parameters ?? new List<ModelParameter>()).Where(p => p.Error == null)
                .GroupBy(p => p.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
            return Expression.TryEvaluate(formula, n => map.TryGetValue(n, out double v) ? v : (double?)null, out value, out error);
        }

        /// <summary>
        /// Works the parameters out and sets every bound dimension; sketches with bound dimensions are solved again (a
        /// sketch the new values make contradict itself keeps its old values). Returns the problems.
        /// </summary>
        public static List<string> Apply(ModelDocument doc)
        {
            var problems = Evaluate(doc);
            foreach (var o in doc.Objects)
            {
                if (o.Primitive is { } spec)
                {
                    // the dimensions first worked out, then set together: the part is moved once, its foot where it was
                    var values = new List<(string Key, double Value)>();
                    foreach (var kv in spec.Expressions ?? new Dictionary<string, string>())
                    {
                        if (TryValue(doc, kv.Value, out double v, out string? error)) values.Add((kv.Key, v));
                        else problems.Add($"{o.Name} · {kv.Key}: {error}");
                    }

                    if (values.Any(x => spec.Get(x.Key) != x.Value))
                        ModelFeatures.KeepFoot(o, () =>
                        {
                            foreach (var (key, value) in values) spec.Set(key, value);
                        });
                    foreach (var sketch in Sketches(spec)) Solve(doc, o, o.Name, sketch, problems);
                }

                // [api-cad] the features' own measures, each set by its formula
                foreach (var f in o.Features ?? new List<ModelFeature>())
                {
                    foreach (var kv in f.Expressions ?? new Dictionary<string, string>())
                    {
                        string where = $"{o.Name} · {f.Name} · {kv.Key}";
                        if (!TryValue(doc, kv.Value, out double v, out string? error)) problems.Add($"{where}: {error}");
                        else if (ModelFeatures.SetDimension(doc, o, f, kv.Key, v) is { } why) problems.Add($"{where}: {why}");
                    }

                    if (f.Primitive != null)
                        foreach (var sketch in Sketches(f.Primitive)) Solve(doc, o, $"{o.Name} · {f.Name}", sketch, problems);
                }
            }

            return problems;
        }

        /// <summary>[api-cad] Every profile a shape is made from: its section, a loft's other end, a boundary solid's sections.</summary>
        public static IEnumerable<Sketch2D> Sketches(PrimitiveSpec spec) =>
            new[] { spec.Sketch, spec.Sketch2 }.Concat(spec.Sections ?? new List<Sketch2D>()).Where(x => x != null).Select(x => x!);

        /// <summary>A dimensioned sketch's formulas put into its dimensions and the sketch solved again; one they contradict stays as it was.</summary>
        private static void Solve(ModelDocument doc, ModelObject o, string name, Sketch2D profile, List<string> problems)
        {
            var sketch = profile.Constrained;
            if (sketch == null || sketch.Constraints.All(c => string.IsNullOrWhiteSpace(c.Expression))) return;
            var trial = sketch.Clone();
            foreach (var c in trial.Constraints)
            {
                if (string.IsNullOrWhiteSpace(c.Expression)) continue;
                if (TryValue(doc, c.Expression!, out double v, out string? error)) c.Value = v;
                else problems.Add($"{name} · {c.Id}: {error}");
            }

            if (trial.Solve(explain: false).State == SketchState.Conflicting)
            {
                problems.Add($"{name}: eskiz bu değerlerle çelişiyor, eski hâlinde kaldı");
                return;
            }

            profile.Constrained = trial;
            profile.ApplyConstrained();
            o.Invalidate();
        }

        /// <summary>Whether anything in the model uses a parameter (so a rename or removal can be warned about).</summary>
        public static bool IsUsed(ModelDocument doc, string name) =>
            (doc.Parameters ?? new List<ModelParameter>()).Any(p => p.Name != name && Expression.Names(p.Expression).Contains(name)) ||
            doc.Objects.Any(o => (o.Primitive != null && Uses(o.Primitive, name)) ||
                                 (o.Features?.Any(f => f.Expressions?.Values.Any(e => Expression.Names(e).Contains(name)) == true || (f.Primitive != null && Uses(f.Primitive, name))) ?? false));

        private static bool Uses(PrimitiveSpec spec, string name) =>
            spec.Expressions?.Values.Any(e => Expression.Names(e).Contains(name)) == true ||
            Sketches(spec).Any(x => x.Constrained?.Constraints.Any(c => c.Expression != null && Expression.Names(c.Expression).Contains(name)) == true);
    }
}
