using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>
    /// [api-cad] A feature's measures by name, so each can be read, set and given a formula: <c>at.x|y|z</c> (its place, in the
    /// model's frame), <c>depth</c>, <c>radius</c>, <c>segments</c>, <c>thickness</c>, a pattern's <c>count</c>, <c>count2</c>,
    /// <c>angle</c>, <c>step.x|y|z</c> and <c>step2.x|y|z</c>, its tool's own (a pocket's <c>x</c>, <c>y</c>, <c>d</c>) and its
    /// sketch's dimensions by their ids.
    /// </summary>
    public static partial class ModelFeatures
    {
        private static readonly Told NoSuch = new Told("böyle bir ölçüsü yok", "it has no such measure");

        /// <summary>The feature's measures and their values (mm, degrees), in the order they are read.</summary>
        public static List<(string Key, double Value)> Dimensions(ModelDocument doc, ModelObject o, ModelFeature f)
        {
            var list = new List<(string, double)>();
            var world = doc.WorldMatrix(o);
            void Vector(string name, Vec3 v)
            {
                list.Add((name + ".x", Tidy(v.X)));
                list.Add((name + ".y", Tidy(v.Y)));
                list.Add((name + ".z", Tidy(v.Z)));
            }

            if (f.Pattern is { } p)
            {
                if (p.Kind != PatternKind.Mirror) list.Add(("count", p.Count));
                if (p.Kind == PatternKind.Circular) list.Add(("angle", p.Angle));
                if (p.Kind == PatternKind.Linear)
                {
                    Vector("step", world.ApplyVector(V(p.Step)));
                    list.Add(("count2", p.Count2));
                    if (p.Count2 > 1) Vector("step2", world.ApplyVector(V(p.Step2)));
                }

                return list;
            }

            if (f.Kind == FeatureKind.Bevel)
            {
                list.Add(("radius", f.Width));
                list.Add(("segments", f.Segments));
                return list;
            }

            if (f.Kind == FeatureKind.Rib)
            {
                list.Add(("thickness", f.Thickness));
                return list;
            }

            Vector("at", world.Apply(f.Placement.Translation));
            if (f.Drill != null) list.Add(("depth", f.Drill.Depth));
            string? high = f.OnFace && f.Primitive != null ? HeightKey(f.Primitive) : null;
            if (high != null) list.Add(("depth", f.Through ? 0 : f.Primitive!.Get(high)));
            if (f.Primitive != null)
                foreach (var s in PrimitiveSchema.For(f.Primitive))
                    if (s.Key != high) list.Add((s.Key, f.Primitive.Get(s.Key)));
            if (f.Primitive?.Sketch?.Constrained is { } sketch)
                foreach (var c in sketch.Dimensions) list.Add((c.Id, c.Value));
            return list;
        }

        private static double Tidy(double v) => Math.Round(v, 9) + 0.0;

        private static Vec3 V(double[]? v) => v is { Length: >= 3 } ? new Vec3(v[0], v[1], v[2]) : Vec3.Zero;

        private static double[] A(Vec3 v) => new[] { v.X, v.Y, v.Z };

        private static Vec3 With(Vec3 v, char axis, double value) => axis == 'x' ? new Vec3(value, v.Y, v.Z) : axis == 'y' ? new Vec3(v.X, value, v.Z) : new Vec3(v.X, v.Y, value);

        /// <summary>Sets one of the feature's measures; returns why it cannot be, or null.</summary>
        public static string? SetDimension(ModelDocument doc, ModelObject o, ModelFeature f, string key, double value) => SetDimensionTold(doc, o, f, key, value)?.Turkish;

        /// <summary>[api-dil] As <see cref="SetDimension"/>, the reason in both languages. [islem-yuz] What stands on the feature goes with it.</summary>
        public static Told? SetDimensionTold(ModelDocument doc, ModelObject o, ModelFeature f, string key, double value)
        {
            Told? why = null;
            Following(o, () => why = SetMeasure(doc, o, f, key, value));
            return why;
        }

        /// <summary>[cubuk-yeri] A measure of a feature being made: what waits behind the rollback bar was placed on the part without it, and does not go along with its first size.</summary>
        internal static Told? SetMade(ModelDocument doc, ModelObject o, ModelFeature f, string key, double value)
        {
            var why = SetMeasure(doc, o, f, key, value);
            o.Invalidate();
            return why;
        }

        private static Told? SetMeasure(ModelDocument doc, ModelObject o, ModelFeature f, string key, double value)
        {
            if (!double.IsFinite(value)) return new Told("sayı değil", "not a number");
            var world = doc.WorldMatrix(o);
            string name = key.Trim().ToLowerInvariant();
            char axis = name.Length > 2 && name[name.Length - 2] == '.' && "xyz".IndexOf(name[name.Length - 1]) >= 0 ? name[name.Length - 1] : ' ';
            string root = axis == ' ' ? name : name.Substring(0, name.Length - 2);
            o.Invalidate();
            if (f.Pattern is { } p)
            {
                var named = NewNames.Following(f.Name, () => NewNames.Of(p.Describe()));   // [adsiz-adlar] one somebody gave stays
                var why = SetPattern(p, root, axis, value, world);
                if (why == null) f.Name = named();
                return why;
            }

            var bevel = f.Kind == FeatureKind.Bevel ? NewNames.Following(f.Name, () => NewNames.Of(BevelName(f.Width, f.Segments, (f.Edges?.Length ?? 0) / 6))) : null;
            switch (f.Kind)
            {
                case FeatureKind.Bevel when root is "radius" or "width" or "size":
                    if (value < 0.001) return new Told("en az 0,001 mm", "at least 0.001 mm");
                    f.Width = value;
                    f.Name = bevel!();
                    return null;
                case FeatureKind.Bevel when root == "segments":
                    f.Segments = Math.Max(1, Math.Min(64, (int)Math.Round(value)));
                    f.Name = bevel!();
                    return null;
                case FeatureKind.Rib when root == "thickness":
                    if (value < 0.01) return new Told("en az 0,01 mm", "at least 0.01 mm");
                    f.Thickness = value;
                    return null;
                case FeatureKind.Bevel:
                case FeatureKind.Rib:
                    return NoSuch;
            }

            if (root == "at" && axis != ' ')
            {
                var at = world.Inverse().Apply(With(world.Apply(f.Placement.Translation), axis, value));
                var m = f.Placement;
                f.Placement = new Affine(m.M00, m.M01, m.M02, m.M10, m.M11, m.M12, m.M20, m.M21, m.M22, at.X, at.Y, at.Z);
                return null;
            }

            if (f.Drill != null)
            {
                if (root != "depth") return NoSuch;
                if (value < 0) return new Told("eksi olamaz", "cannot be negative");
                ChangeHole(f, drill => drill.Depth = value);
                return null;
            }

            if (f.Primitive == null) return NoSuch;
            string? high = f.OnFace ? HeightKey(f.Primitive) : null;
            if (root == "depth" && high != null)
            {
                if (value < 0 || (value == 0 && f.Kind != FeatureKind.Cut)) return new Told("sıfırdan büyük olmalı", "must be above zero");
                f.Through = value == 0;
                if (value > 0) f.Primitive.Set(high, value);
                return null;
            }

            var spec = PrimitiveSchema.For(f.Primitive).FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
            if (spec != null)
            {
                if (value < spec.Min || value > spec.Max)
                    return new Told(FormattableString.Invariant($"{spec.Min} … {spec.Max} arasında olmalı"), FormattableString.Invariant($"must be within {spec.Min} … {spec.Max}"));
                f.Primitive.Set(spec.Key, spec.Clamp(value));
                return null;
            }

            return f.Primitive.Sketch is { } profile ? SetSketchDimension(profile, key, value) : NoSuch;
        }

        private static Told? SetPattern(FeaturePattern p, string root, char axis, double value, Affine world)
        {
            switch (root)
            {
                case "count":
                case "count2":
                    if (value < 1 || value > MostCopies) return new Told($"1 … {MostCopies} arasında olmalı", $"must be within 1 … {MostCopies}");
                    if (root == "count") p.Count = (int)Math.Round(value);
                    else p.Count2 = (int)Math.Round(value);
                    return null;
                case "angle":
                    if (Math.Abs(value) < 1e-9 || Math.Abs(value) > 360) return new Told("-360 … 360 arasında olmalı, sıfır olamaz", "must be within -360 … 360 and not zero");
                    p.Angle = value;
                    return null;
                case "step" when axis != ' ':
                    p.Step = A(world.Inverse().ApplyVector(With(world.ApplyVector(V(p.Step)), axis, value)));
                    return null;
                case "step2" when axis != ' ':
                    p.Step2 = A(world.Inverse().ApplyVector(With(world.ApplyVector(V(p.Step2)), axis, value)));
                    return null;
                default:
                    return NoSuch;
            }
        }

        /// <summary>A dimensioned sketch's dimension set and the sketch solved again; left as it was when the value contradicts the rest.</summary>
        public static Told? SetSketchDimension(Sketch2D profile, string id, double value)
        {
            var c = profile.Constrained?.Dimensions.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            if (c == null) return NoSuch;
            var trial = profile.Constrained!.Clone();
            trial.Constraints.First(x => x.Id == c.Id).Value = value;
            if (trial.Solve(explain: false).State == SketchState.Conflicting) return new Told("eskiz bu değerle çelişiyor", "the sketch contradicts this value");
            profile.Constrained = trial;
            profile.ApplyConstrained();
            return null;
        }

        /// <summary>
        /// Changes a part's base and keeps what it stands on (<see cref="ModelObject.Anchor"/>): the part's foot stays where it is, so a
        /// plate made thicker grows up from its bottom face. [islem-yuz] Its features go with their faces and edges
        /// (<see cref="Following"/>); one that has none to go with stays where it is in the model.
        /// </summary>
        public static void KeepFoot(ModelObject o, Action change)
        {
            if (o.Anchor != "bottom" || o.Primitive == null)
            {
                Following(o, change);
                return;
            }

            double before = PrimitiveSchema.BottomOffset(o.Primitive);
            var placed = Following(o, change);
            double up = PrimitiveSchema.BottomOffset(o.Primitive) - before;
            o.Invalidate();
            if (Math.Abs(up) < 1e-12) return;
            o.Transform.Position += o.Transform.ToAffine().ApplyVector(new Vec3(0, 0, up));
            var down = Affine.Translate(new Vec3(0, 0, -up));
            foreach (var f in o.Features ?? new List<ModelFeature>())
            {
                if (placed.Contains(f)) continue;
                if (f.Pattern is { Axis: { Length: >= 3 } axis }) axis[2] -= up;
                if (f.Kind == FeatureKind.Pattern || f.EdgeRule != null) continue;
                var moved = Placed(f, down);
                f.Matrix = moved.Matrix;
                f.Rib = moved.Rib;
                f.Edges = moved.Edges;
            }
        }
    }
}
