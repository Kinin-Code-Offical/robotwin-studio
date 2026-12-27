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
        public string? Error => ErrorTold?.Turkish;

        /// <summary>[api-dil] <see cref="Error"/> in both languages.</summary>
        [JsonIgnore]
        public Told? ErrorTold { get; internal set; }

        public ModelParameter Clone() => new ModelParameter { Name = Name, Expression = Expression, Comment = Comment, Value = Value, ErrorTold = ErrorTold };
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
        public static List<string> Evaluate(ModelDocument doc) => EvaluateTold(doc).ConvertAll(p => p.Turkish);

        /// <summary>[api-dil] <see cref="Evaluate"/>, its problems in both languages.</summary>
        public static List<Told> EvaluateTold(ModelDocument doc)
        {
            var problems = new List<Told>();
            var list = doc.Parameters ?? new List<ModelParameter>();
            var byName = new Dictionary<string, ModelParameter>(StringComparer.Ordinal);
            foreach (var p in list)
            {
                p.ErrorTold = null;
                if (!Expression.IsName(p.Name)) p.ErrorTold = ($"'{p.Name}' ad olamaz", $"'{p.Name}' cannot be a name");
                else if (byName.ContainsKey(p.Name)) p.ErrorTold = ($"'{p.Name}' iki kez tanımlı", $"'{p.Name}' is defined twice");
                else byName[p.Name] = p;
            }

            var state = new Dictionary<string, int>(StringComparer.Ordinal);   // 1 working out, 2 done
            double? Value(string name, List<string> path)
            {
                if (!byName.TryGetValue(name, out var p)) return null;
                if (state.TryGetValue(name, out int s))
                {
                    if (s == 2) return p.Error == null ? p.Value : (double?)null;
                    string round = string.Join(" → ", path.Concat(new[] { name }));
                    p.ErrorTold = ("döngü: " + round, "loop: " + round);
                    return null;
                }

                state[name] = 1;
                path.Add(name);
                Told? inner = null;
                var error = Expression.Evaluate(p.Expression, n =>
                {
                    double? v = Value(n, path);
                    if (v == null && inner == null)
                        inner = byName.TryGetValue(n, out var q) && q.Error != null ? ($"'{n}' çözülemedi", $"'{n}' could not be worked out") : ($"'{n}' tanımlı değil", $"'{n}' is not defined");
                    return v;
                }, out double value);
                path.RemoveAt(path.Count - 1);
                state[name] = 2;
                if (p.Error != null) return null;   // a loop through it
                if (error != null)
                {
                    p.ErrorTold = inner ?? error;
                    return null;
                }

                p.Value = value;
                return value;
            }

            foreach (var p in list)
                if (p.Error == null && byName.TryGetValue(p.Name, out var same) && ReferenceEquals(same, p))
                    Value(p.Name, new List<string>());
            foreach (var p in list)
                if (p.ErrorTold is { } why) problems.Add(why.Under(p.Name + ": ", p.Name + ": "));
            return problems;
        }

        /// <summary>The value of a formula with the model's parameters (as last worked out).</summary>
        public static bool TryValue(ModelDocument doc, string formula, out double value, out string? error)
        {
            var why = ValueOf(doc, formula, out value);
            error = why?.Turkish;
            return why == null;
        }

        /// <summary>[api-dil] As <see cref="TryValue"/>; returns why it has no value, in both languages, or null.</summary>
        public static Told? ValueOf(ModelDocument doc, string formula, out double value)
        {
            var map = (doc.Parameters ?? new List<ModelParameter>()).Where(p => p.Error == null)
                .GroupBy(p => p.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
            return Expression.Evaluate(formula, n => map.TryGetValue(n, out double v) ? v : (double?)null, out value);
        }

        /// <summary>
        /// Works the parameters out and sets every bound dimension; sketches with bound dimensions are solved again (a
        /// sketch the new values make contradict itself keeps its old values). Returns the problems.
        /// </summary>
        public static List<string> Apply(ModelDocument doc) => ApplyTold(doc).ConvertAll(p => p.Turkish);

        /// <summary>[api-dil] <see cref="Apply"/>, its problems in both languages.</summary>
        public static List<Told> ApplyTold(ModelDocument doc)
        {
            var problems = EvaluateTold(doc);
            void Problem(string where, Told why) => problems.Add(why.Under(where + ": ", where + ": "));
            foreach (var o in doc.Objects)
            {
                if (o.Primitive is { } spec)
                {
                    // the dimensions first worked out, then set together: the part is moved once, its foot where it was
                    var values = new List<(string Key, double Value)>();
                    foreach (var kv in spec.Expressions ?? new Dictionary<string, string>())
                    {
                        if (ValueOf(doc, kv.Value, out double v) is { } error) Problem($"{o.Name} · {kv.Key}", error);
                        else values.Add((kv.Key, v));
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
                        if ((ValueOf(doc, kv.Value, out double v) ?? ModelFeatures.SetDimensionTold(doc, o, f, kv.Key, v)) is { } why) Problem(where, why);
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
        private static void Solve(ModelDocument doc, ModelObject o, string name, Sketch2D profile, List<Told> problems)
        {
            var sketch = profile.Constrained;
            if (sketch == null || sketch.Constraints.All(c => string.IsNullOrWhiteSpace(c.Expression))) return;
            var trial = sketch.Clone();
            foreach (var c in trial.Constraints)
            {
                if (string.IsNullOrWhiteSpace(c.Expression)) continue;
                if (ValueOf(doc, c.Expression!, out double v) is { } error) problems.Add(error.Under($"{name} · {c.Id}: ", $"{name} · {c.Id}: "));
                else c.Value = v;
            }

            if (trial.Solve(explain: false).State == SketchState.Conflicting)
            {
                problems.Add(($"{name}: eskiz bu değerlerle çelişiyor, eski hâlinde kaldı", $"{name}: the sketch contradicts these values; it stayed as it was"));
                return;
            }

            ModelFeatures.Following(o, () =>
            {
                profile.Constrained = trial;
                profile.ApplyConstrained();
            });
        }

        /// <summary>Whether anything in the model uses a parameter (so a rename or removal can be warned about).</summary>
        public static bool IsUsed(ModelDocument doc, string name) => UsesOf(doc, name).Any();

        /// <summary>[parametre-agaci] Every formula a parameter is named in: another parameter's, then the parts' measures in the document's order.</summary>
        public static IEnumerable<ParameterUse> UsesOf(ModelDocument doc, string name)
        {
            bool Has(string? formula) => !string.IsNullOrWhiteSpace(formula) && Expression.Names(formula!).Contains(name);
            foreach (var p in doc.Parameters ?? new List<ModelParameter>())
                if (p.Name != name && Has(p.Expression)) yield return new ParameterUse(p, null, null, p.Name, p.Expression);

            IEnumerable<ParameterUse> Measures(ModelObject o, ModelFeature? f, PrimitiveSpec? spec)
            {
                foreach (var kv in (f?.Expressions ?? new Dictionary<string, string>()).Concat(spec?.Expressions ?? new Dictionary<string, string>()))
                    if (Has(kv.Value)) yield return new ParameterUse(null, o, f, kv.Key, kv.Value);
                foreach (var c in spec == null ? Enumerable.Empty<SketchConstraint>() : Sketches(spec).SelectMany(x => x.Constrained?.Constraints ?? new List<SketchConstraint>()))
                    if (Has(c.Expression)) yield return new ParameterUse(null, o, f, c.Id, c.Expression!);
            }

            foreach (var o in doc.Objects)
            {
                foreach (var use in Measures(o, null, o.Primitive)) yield return use;
                foreach (var f in o.Features ?? new List<ModelFeature>())
                    foreach (var use in Measures(o, f, f.Primitive)) yield return use;
            }
        }

        /// <summary>
        /// [b51-kopan-baglar] Gives a parameter another name, and every formula that uses it the new name with it. Returns why it
        /// cannot be called that (<see cref="WhyNot"/>), or null.
        /// </summary>
        public static Told? Rename(ModelDocument doc, ModelParameter parameter, string name)
        {
            string old = parameter.Name;
            if (name == old) return null;
            if (WhyNot(doc, parameter, name) is { } no) return no;
            var list = doc.Parameters ?? new List<ModelParameter>();
            parameter.Name = name;
            if (list.Any(p => p.Name == old)) return null;   // two had the name: the formulas go on with the other

            string New(string formula) => Expression.Renamed(formula, old, name);
            void All(Dictionary<string, string>? formulas)
            {
                if (formulas != null)
                    foreach (string key in formulas.Keys.ToList()) formulas[key] = New(formulas[key]);
            }

            void Shape(PrimitiveSpec? spec)
            {
                if (spec == null) return;
                All(spec.Expressions);
                foreach (var c in Sketches(spec).SelectMany(x => x.Constrained?.Constraints ?? new List<SketchConstraint>()))
                    if (c.Expression != null) c.Expression = New(c.Expression);
            }

            foreach (var p in list) p.Expression = New(p.Expression);
            foreach (var o in doc.Objects)
            {
                Shape(o.Primitive);
                foreach (var f in o.Features ?? new List<ModelFeature>())
                {
                    All(f.Expressions);
                    Shape(f.Primitive);
                }
            }

            return null;
        }

        /// <summary>Why a parameter cannot have this name, or null.</summary>
        public static Told? WhyNot(ModelDocument doc, ModelParameter parameter, string name) =>
            !Expression.IsName(name) ? ($"'{name}' ad olamaz: harfle başlar; harf, rakam ve _ içerir", $"'{name}' cannot be a name: it starts with a letter and has letters, digits and _")
            : doc.Parameters?.Any(p => p != parameter && p.Name == name) == true ? ($"'{name}' adlı bir parametre zaten var", $"there is already a parameter called '{name}'")
            : (Told?)null;
    }

    /// <summary>[parametre-agaci] A formula a parameter is named in: another parameter's, or a measure of a part or of one of its features.</summary>
    public readonly struct ParameterUse
    {
        public ParameterUse(ModelParameter? parameter, ModelObject? part, ModelFeature? feature, string key, string formula) =>
            (Parameter, Part, Feature, Key, Formula) = (parameter, part, feature, key, formula);

        public ModelParameter? Parameter { get; }
        public ModelObject? Part { get; }
        public ModelFeature? Feature { get; }

        /// <summary>The parameter's name, the measure's key, or the sketch dimension's id.</summary>
        public string Key { get; }
        public string Formula { get; }
    }
}
