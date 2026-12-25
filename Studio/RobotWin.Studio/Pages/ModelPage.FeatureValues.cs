using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [api-cad] A feature's measures in the inspector, the same ones the API reads and sets (CoreSim Modeling/FeatureDimensions.cs):
    /// each a number or a formula of the model's parameters. The patterns and the mirror made from a feature's own menu, and a
    /// size picked from a standard chosen from its list.
    /// </summary>
    public partial class ModelPage
    {
        private static readonly Dictionary<string, (string Label, string Unit, double Step)> MeasureNames = new Dictionary<string, (string, string, double)>(StringComparer.Ordinal)
        {
            ["at.x"] = ("Konum X", "mm", 0.5), ["at.y"] = ("Konum Y", "mm", 0.5), ["at.z"] = ("Konum Z", "mm", 0.5), ["depth"] = ("Derinlik", "mm", 0.5),
            ["radius"] = ("Genişlik", "mm", 0.1), ["segments"] = ("Bölüm sayısı", "", 1), ["thickness"] = ("Kalınlık", "mm", 0.5),
            ["count"] = ("Adet", "", 1), ["angle"] = ("Açı", "°", 5), ["step.x"] = ("Adım X", "mm", 0.5), ["step.y"] = ("Adım Y", "mm", 0.5), ["step.z"] = ("Adım Z", "mm", 0.5),
            ["count2"] = ("Sıra", "", 1), ["step2.x"] = ("Sıra adımı X", "mm", 0.5), ["step2.y"] = ("Sıra adımı Y", "mm", 0.5), ["step2.z"] = ("Sıra adımı Z", "mm", 0.5)
        };

        /// <summary>The feature's measures, each with its field.</summary>
        private void FeatureMeasures(Panel host, ModelObject o, ModelFeature f)
        {
            foreach (var (key, value) in ModelFeatures.Dimensions(_ed.Doc, o, f))
            {
                string k = key;
                var spec = f.Primitive == null ? null : PrimitiveSchema.For(f.Primitive).FirstOrDefault(x => x.Key == k);
                if (spec?.Choices != null)
                {
                    ChoiceField(host, spec, value, v => ModelFeatures.SetDimension(_ed.Doc, o, f, k, v));
                    continue;
                }

                string label, unit;
                double step, min = double.NegativeInfinity, max = double.PositiveInfinity;
                bool whole = k is "count" or "count2" or "segments";
                if (MeasureNames.TryGetValue(k, out var named)) (label, unit, step) = named;
                else if (spec != null)
                {
                    (label, unit, step, whole) = (spec.Label, spec.Unit, spec.Integer ? 1 : spec.Unit == "°" ? 5 : 0.5, spec.Integer);
                    (min, max) = (spec.Min, spec.Max);
                }
                else if (f.Primitive?.Sketch?.Constrained?.Dimensions.FirstOrDefault(d => d.Id == k) is { } dimension)
                    (label, unit, step) = (DimensionLabel(dimension), dimension.Kind == SketchConstraintKind.Angle ? "°" : "mm", 0.5);
                else continue;
                if (k is "count" or "count2") (min, max) = (1, ModelFeatures.MostCopies);
                else if (k is "depth" or "radius" or "thickness") min = 0;
                else if (k == "angle" && f.Pattern != null) (min, max) = (-360, 360);
                Num(host, label, value, unit, v =>
                {
                    if (ModelFeatures.SetDimension(_ed.Doc, o, f, k, v) is { } why) _ed.Status($"{Shell.Lang.T(label)}: {Shell.Lang.T(why)}");
                }, "Özellik değişti", true, step, whole ? 0 : 3, min, max, whole,
                    f.Expressions != null && f.Expressions.TryGetValue(k, out var bound) ? bound : null,
                    formula => BindFormula(label, formula, () =>
                    {
                        if (formula == null) f.Expressions?.Remove(k);
                        else (f.Expressions ??= new Dictionary<string, string>(StringComparer.Ordinal))[k] = formula;
                        if (f.Expressions is { Count: 0 }) f.Expressions = null;
                    }));
            }
        }

        /// <summary>A size picked from a standard's list ("M6"), never a value between two of them.</summary>
        private void ChoiceField(Panel host, ParamSpec spec, double value, Action<double> apply)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var label = new TextBlock { Text = Shell.Lang.T(spec.Label), Width = 110, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            row.Children.Add(label);
            var pick = new ComboBox { ToolTip = null };
            foreach (var (_, name) in spec.Choices!) pick.Items.Add(name);
            pick.SelectedItem = spec.ChoiceName(spec.Clamp(value));
            pick.SelectionChanged += (_, _) =>
            {
                if (pick.SelectedIndex >= 0 && Math.Abs(spec.Choices![pick.SelectedIndex].Value - value) > 1e-9) _ed.Do(spec.Label, () => apply(spec.Choices![pick.SelectedIndex].Value));
            };
            row.Children.Add(pick);
            host.Children.Add(row);
        }

        /// <summary>A pattern's axis or a mirror's plane: one of the part's own, through a point of it.</summary>
        private void PatternPlace(Panel host, ModelFeature f)
        {
            var p = f.Pattern!;
            if (p.Kind == PatternKind.Linear) return;
            var a = p.Axis ??= new double[] { 0, 0, 0, 0, 0, 1 };
            string[] names = p.Kind == PatternKind.Mirror ? new[] { "YZ", "XZ", "XY" } : new[] { "X", "Y", "Z" };
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var label = new TextBlock { Text = Shell.Lang.T(p.Kind == PatternKind.Mirror ? "Düzlem" : "Eksen"), Width = 110, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            row.Children.Add(label);
            var pick = new ComboBox { ToolTip = null };
            foreach (var n in names) pick.Items.Add(n);
            int now = Array.FindIndex(new[] { a[3], a[4], a[5] }, v => Math.Abs(v) > 0.999);
            pick.SelectedIndex = now;
            pick.SelectionChanged += (_, _) =>
            {
                if (pick.SelectedIndex < 0 || pick.SelectedIndex == now) return;
                int axis = pick.SelectedIndex;
                _ed.Do("Özellik değişti", () => (a[3], a[4], a[5]) = (axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0));
            };
            row.Children.Add(pick);
            host.Children.Add(row);
            string[] at = { "Merkez X", "Merkez Y", "Merkez Z" };
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                if (now == k && p.Kind == PatternKind.Circular) continue;   // along the axis nothing changes
                if (now != k && p.Kind == PatternKind.Mirror) continue;   // nor along the plane
                Num(host, at[k], a[k], "mm", v => a[k] = v, "Özellik değişti", true, 0.5, 3);
            }
        }

        /// <summary>The feature made again: in a row, round the part's axis or mirrored; its measures open to be set.</summary>
        private void AddPatternOf(ModelObject o, ModelFeature source, PatternKind kind)
        {
            if (source.EdgeRule != null)
            {
                _ed.Status("Kuralla seçilen kenarlar çoğaltılmaz; deseni önce koyun");
                return;
            }

            var b = o.LocalMesh().Bounds;
            var middle = (b.Min + b.Max) * 0.5;
            _ed.Do("Desen eklendi", () =>
            {
                var p = new FeaturePattern { Kind = kind, Count = kind == PatternKind.Circular ? 6 : kind == PatternKind.Linear ? 3 : 2 };
                // a row along the part's longer side, a ring about its upright axis, a mirror across its middle: where most of them go
                bool alongX = b.Size.X >= b.Size.Y;
                double step = Math.Max(1, Math.Round((alongX ? b.Size.X : b.Size.Y) / 5));
                if (kind == PatternKind.Linear) p.Step = alongX ? new[] { step, 0, 0 } : new[] { 0, step, 0 };
                else if (kind == PatternKind.Circular) p.Axis = new double[] { 0, 0, 0, 0, 0, 1 };
                else p.Axis = new[] { middle.X, middle.Y, middle.Z, 1, 0, 0 };
                var made = ModelFeatures.AddPattern(o, new[] { source }, p);
                _openFeature = (o.Id, o.Features!.IndexOf(made));   // [cubuk-yeri] a history rolled back takes it in where its bar stands
            }, ModelChange.All);
            ShowPropsTab("history");
        }

        /// <summary>A round bar's end threaded: the coarse thread of its own diameter, its length open to be set.</summary>
        private void ThreadBar(ModelObject o)
        {
            if (o.Primitive is not { Kind: PrimitiveKind.Cylinder } bar) return;
            double d = bar.Get("d"), h = bar.Get("h");
            _ed.Do("Diş açıldı", () =>
            {
                var f = ModelFeatures.AddThread(o, new Vec3(0, 0, h / 2), -Vec3.UnitZ, d, 0, Math.Min(h, 2 * d), external: true);
                _openFeature = (o.Id, o.Features!.IndexOf(f));
            }, ModelChange.All);
            ShowPropsTab("history");   // where its length and its pitch are set
        }
    }
}
