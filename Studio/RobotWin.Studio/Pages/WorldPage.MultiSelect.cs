using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [multiselect] Unity's multi-selection on the Montaj and Dünya pages: Ctrl+click adds or takes out (view and tree),
    /// Shift+click selects a range in the tree, Ctrl+A everything. The inspector shows the active one; the handle,
    /// copy, cut, duplicate and delete take them all.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>The scene tree's objects in the order they are listed (for a Shift+click range).</summary>
        private readonly List<string> _treeOrder = new List<string>();

        /// <summary>Where a Shift+click range starts: the last row clicked without Shift.</summary>
        private string? _rangeAnchor;

        private void ClickTreeRow(string id)
        {
            // [montaj-ortami] with the joint tool on, a row is the part to join to: a thin part (a 3 mm arm) is hard to
            // hit in the view, and a pick went through it to the part behind
            if (Scene.Tool == WorldTool.Joint && Scene.Selected is { } source && !string.Equals(source, id, StringComparison.OrdinalIgnoreCase))
            {
                OnJointTarget(id);
                return;
            }

            var mods = Keyboard.Modifiers;
            if (mods.HasFlag(ModifierKeys.Shift) && (_rangeAnchor ?? Scene.Selected) is { } anchor)
            {
                int a = _treeOrder.FindIndex(x => string.Equals(x, anchor, StringComparison.OrdinalIgnoreCase));
                int b = _treeOrder.FindIndex(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
                if (a >= 0 && b >= 0)
                {
                    var range = _treeOrder.Skip(Math.Min(a, b)).Take(Math.Abs(a - b) + 1).ToList();
                    range.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
                    range.Insert(0, id);   // the row clicked is the active one
                    if (mods.HasFlag(ModifierKeys.Control)) range.AddRange(Scene.SelectedAll);   // Ctrl+Shift adds the range
                    Scene.SelectMany(range.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
                    return;
                }
            }

            _rangeAnchor = id;
            if (mods.HasFlag(ModifierKeys.Control)) Scene.ToggleSelect(id);
            else Scene.Select(id);
        }

        /// <summary>The selected objects that exist, the active one first.</summary>
        private List<string> SelectionIds()
        {
            var world = World;
            return world == null ? new List<string>() : Scene.SelectedAll.Where(id => world.Find(id) != null).ToList();
        }

        /// <summary>Ctrl+A: every object (the switched-off ones too, as Unity).</summary>
        private void SelectAllObjects()
        {
            if (World is not { } world || world.Objects.Count == 0) return;
            var ids = world.Objects.Select(o => o.Id).ToList();
            if (Scene.Selected != null && ids.Remove(Scene.Selected)) ids.Insert(0, Scene.Selected);
            Scene.SelectMany(ids);
        }

        /// <summary>[multiselect] Unity's Select Invert (Ctrl+I): every object that was not selected, and none that was.</summary>
        private void InvertSelection()
        {
            if (World is not { } world) return;
            var was = new HashSet<string>(Scene.SelectedAll, StringComparer.OrdinalIgnoreCase);
            var ids = world.Objects.Select(o => o.Id).Where(id => !was.Contains(id)).ToList();
            if (ids.Count == 0) Scene.Select(null);
            else Scene.SelectMany(ids);
        }

        /// <summary>[multiselect] Unity's Select Children: the object and everything mounted on it, down the tree.</summary>
        private void SelectChildren(string id)
        {
            if (World is not { } world || world.Find(id) == null) return;
            var ids = new List<string> { id };
            ids.AddRange(world.MountedOn(id).Select(o => o.Id));
            Scene.SelectMany(ids.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }

        /// <summary>The inspector's line under the name when more than one object is selected.</summary>
        private void MultiSelectNote()
        {
            int n = Scene.SelectedAll.Count;
            if (n > 1)
            {
                Inspector.Children.Add(Note($"+{n - 1} nesne daha seçili"));
                MultiEditCard();
            }
        }

        /// <summary>
        /// [ui-karisik] With several objects selected, the settings they share in one card: a value that differs among them
        /// shows "—" (a switch half way), a value set there goes to every one of them, as one change.
        /// </summary>
        private void MultiEditCard()
        {
            var world = World;
            if (world == null) return;
            var all = Scene.SelectedAll.Select(id => world.Find(id)).Where(o => o != null).Select(o => o!).ToList();
            if (all.Count < 2) return;
            Inspector.Children.Add(Caption(Shell.Lang.T($"Seçilen {all.Count} nesnenin hepsi")));

            // fixed: on, off, or mixed (the switch half way; a click sets it for all)
            bool? fixedAll = all.All(o => o.IsStatic) ? true : all.All(o => !o.IsStatic) ? false : (bool?)null;
            var st = new CheckBox { Content = "Sabit (zemine/masaya sabitlenmiş)", IsThreeState = false, IsChecked = fixedAll, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 6) };
            st.Click += (_, _) =>
            {
                bool on = st.IsChecked == true;
                Edit($"{all.Count} nesnenin sabitliği değişti", () => { foreach (var o in all) o.IsStatic = on; });
            };
            Inspector.Children.Add(st);

            // mass (g, 0 automatic): "—" while they differ, a typed value for all
            var masses = all.Select(o => o.MassKg ?? 0).Distinct().ToList();
            var mass = new TextBox { Text = masses.Count == 1 ? (masses[0] * 1000).ToString("0.###", CultureInfo.InvariantCulture) : "—", HorizontalContentAlignment = HorizontalAlignment.Right,
                ToolTip = masses.Count == 1 ? null : Shell.Lang.T("Seçilenlerin kütleleri farklı; yazılan değer hepsine verilir") };
            var check = Theme.NumberCheck.Attach(mass, "g", 0, 1e7);
            void ApplyMass()
            {
                string t = mass.Text.Trim();
                if (t == "—" || t.Length == 0) return;
                var r = check.Take();
                if (!r.Ok) return;
                double kg = r.Value / 1000;
                Edit($"{all.Count} nesnenin kütlesi değişti", () => { foreach (var o in all) o.MassKg = kg > 0 ? kg : (double?)null; });
            }

            mass.LostFocus += (_, _) => ApplyMass();
            mass.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) ApplyMass();
            };
            Inspector.Children.Add(Labeled("Kütle (g)", mass));

            // material, for the bodies and models among them
            var shaped = all.Where(o => o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model).ToList();
            if (shaped.Count > 0)
            {
                var names = shaped.Select(o => RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material).Name).Distinct().ToList();
                var mat = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
                if (names.Count > 1) mat.Items.Add(new ComboBoxItem { Content = "—", Tag = null, IsSelected = true, ToolTip = Shell.Lang.T("Seçilenlerin malzemeleri farklı") });
                foreach (var m in RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.Names)
                    mat.Items.Add(new ComboBoxItem { Content = Shell.Lang.T(RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(m).Name), Tag = m, IsSelected = names.Count == 1 && RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(m).Name == names[0] });   // [montaj-ortami] by its name
                mat.SelectionChanged += (_, _) =>
                {
                    if (mat.SelectedItem is ComboBoxItem it && it.Tag is string m)
                        Edit($"{shaped.Count} nesnenin malzemesi değişti", () => { foreach (var o in shaped) o.Material = m; });
                };
                Inspector.Children.Add(Labeled(shaped.Count == all.Count ? "Malzeme" : Shell.Lang.T($"Malzeme ({shaped.Count} gövde)"), mat));
            }
        }
    }
}
