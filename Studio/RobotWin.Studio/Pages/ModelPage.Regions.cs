using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [mesh-bolge] A part's flexible regions in the part editor: faces picked in edit mode (face select) become a region
    /// that bends while the rest of the part stays rigid (a living hinge, a fold line), with its own material, thickness
    /// and damping. The physics builds the region from these faces when the part goes into a world
    /// (Sandbox/WorldPhysics.MeshRegions.cs); the viewport tints a flexible region's faces.
    /// </summary>
    public partial class ModelPage
    {
        /// <summary>The regions section: always in edit mode (where faces are picked), in object mode when the part has regions.</summary>
        private void RegionsSection(ModelObject o, bool editing)
        {
            var regions = o.Regions ?? new List<MeshRegion>();
            if (!editing && regions.Count == 0) return;
            Section(Shell.Lang.T("Esnek bölgeler"), regions.Count == 0 ? null : Shell.Lang.T($"{regions.Count} bölge"));
            var picked = editing ? _ed.SelectedFaceList() : new List<int>();
            int faceCount = editing && _ed.EditMesh != null ? _ed.EditMesh.Faces.Count : o.LocalMesh().Faces.Count;

            for (int i = 0; i < regions.Count; i++)
            {
                int k = i;
                var r = regions[i];
                bool lost = r.Surface is { Lost: > 0 };   // [analiz-yuzey] its surface is not on the part any more
                var row = new DockPanel { Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 2) };
                var del = new Button { Content = "×", Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(6, 0, 6, 0), ToolTip = Shell.Lang.T("Bölgeyi kaldır (yüzler parçada kalır)") };
                del.Click += (_, _) => RegionEdit(o, Shell.Lang.T($"'{r.Name}' bölgesi kaldırıldı"), list => list.RemoveAt(k));
                DockPanel.SetDock(del, Dock.Right);
                row.Children.Add(del);
                var name = new Button
                {
                    Content = Shell.Lang.T($"{r.Name} · {r.Faces.Count} yüz") + (r.Flexible ? string.Empty : " · " + Shell.Lang.T("rijit")),
                    Style = (Style)FindResource("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 2, 6, 2),
                    ToolTip = Shell.Lang.T("Bölgenin yüzlerini seçili göster"),
                };
                name.Click += (_, _) => ShowRegion(o, r);
                row.Children.Add(name);
                Props.Children.Add(row);
                if (lost) Caption(Shell.Lang.T("Yüzeyi parçada yok"));

                var host = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
                Props.Children.Add(host);
                var nameBox = new TextBox { Text = r.Name, Margin = new Thickness(0, 0, 0, 6), ToolTip = Shell.Lang.T("Bölgenin adı (deneyde ve API'de bu adla)") };
                void Rename()
                {
                    string t = nameBox.Text.Trim();
                    if (t.Length == 0 || t == r.Name) return;
                    RegionEdit(o, Shell.Lang.T($"Bölge adı: {t}"), list => list[k].Name = t);
                }

                nameBox.LostFocus += (_, _) => Rename();
                nameBox.KeyDown += (_, e) =>
                {
                    if (e.Key == System.Windows.Input.Key.Enter) Rename();
                };
                host.Children.Add(nameBox);
                var flex = new CheckBox { Content = Shell.Lang.T("Esnek"), ToolTip = null, IsChecked = r.Flexible, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 6) };
                flex.Click += (_, _) => RegionEdit(o, Shell.Lang.T(flex.IsChecked == true ? "Bölge esnek" : "Bölge rijit"), list => list[k].Flexible = flex.IsChecked == true);
                host.Children.Add(flex);
                if (r.Flexible)
                {
                    var mat = new ComboBox { Margin = new Thickness(0, 0, 0, 6), ToolTip = null };
                    mat.Items.Add(new ComboBoxItem { Content = Shell.Lang.T("Parçanın malzemesi"), Tag = string.Empty, IsSelected = string.IsNullOrEmpty(r.Material) });
                    foreach (var m in StructuralMaterial.Names)
                        mat.Items.Add(new ComboBoxItem { Content = StructuralMaterial.For(m).Name, Tag = m, IsSelected = !string.IsNullOrEmpty(r.Material) && StructuralMaterial.For(m).Name == StructuralMaterial.For(r.Material!).Name });
                    mat.SelectionChanged += (_, _) =>
                    {
                        if (mat.SelectedItem is not ComboBoxItem it || it.Tag is not string m) return;
                        string? now = m.Length == 0 ? null : m;
                        if (now == r.Material) return;
                        RegionEdit(o, Shell.Lang.T($"Bölge malzemesi: {now ?? Shell.Lang.T("parçanınki")}"), list => list[k].Material = now);
                    };
                    host.Children.Add(mat);
                    Num(host, Shell.Lang.T("Kalınlık"), r.Thickness * 1000, "mm", v => r.Thickness = Math.Max(0, v) / 1000,
                        Shell.Lang.T("Bölge kalınlığı"), false, 0.1, 2, 0, 50);
                    Num(host, Shell.Lang.T("Sönüm oranı"), r.Damping, string.Empty, v => r.Damping = Math.Max(0, Math.Min(1, v)),
                        Shell.Lang.T("Bölge sönümü"), false, 0.01, 3, 0, 1);
                }

                if (editing && picked.Count > 0)
                {
                    var wrap = new WrapPanel();
                    wrap.Children.Add(SmallButton(Shell.Lang.T("Seçili yüzleri ekle"), () => RegionEdit(o, Shell.Lang.T($"'{r.Name}' bölgesine {picked.Count} yüz eklendi"),
                        list => Repick(list[k], list[k].Faces.Where(f => f >= 0 && f < faceCount).Union(picked)))));
                    wrap.Children.Add(SmallButton(Shell.Lang.T("Seçili yüzleri çıkar"), () => RegionEdit(o, Shell.Lang.T($"'{r.Name}' bölgesinden yüz çıkarıldı"),
                        list => Repick(list[k], list[k].Faces.Where(f => f >= 0 && f < faceCount).Except(picked)))));
                    wrap.Children.Add(SmallButton(Shell.Lang.T("Seçili yüzler bu bölge olsun"), () => RegionEdit(o, Shell.Lang.T($"'{r.Name}' bölgesinin yüzleri yeniden seçildi"),
                        list => Repick(list[k], picked))));
                    host.Children.Add(wrap);
                }
            }

            if (!editing)
            {
                Props.Children.Add(SmallButton(Shell.Lang.T("Yüzleri düzenle"), _ed.ToggleEditMode));
                return;
            }

            var add = SmallButton(Shell.Lang.T("+ Seçili yüzlerden bölge"), () =>
            {
                string next = NextRegionName(regions);
                RegionEdit(o, Shell.Lang.T($"'{next}' bölgesi yapıldı ({picked.Count} yüz)"), list => list.Add(new MeshRegion { Name = next, Faces = picked.OrderBy(f => f).ToList() }));
            }, picked.Count == 0 ? Shell.Lang.T("Yüz seçilmedi") : null);
            add.IsEnabled = picked.Count > 0;
            ToolTipService.SetShowOnDisabled(add, true);
            Props.Children.Add(add);
        }

        /// <summary>[analiz-yuzey] The region on other faces: where it was before is forgotten.</summary>
        private static void Repick(MeshRegion r, IEnumerable<int> faces)
        {
            r.Faces = faces.OrderBy(f => f).ToList();
            r.Surface = null;
        }

        /// <summary>A change to a part's regions as one undo step; the list is dropped when it becomes empty.</summary>
        private void RegionEdit(ModelObject o, string what, Action<List<MeshRegion>> change)
        {
            _ed.Do(what, () =>
            {
                var list = o.Regions ?? new List<MeshRegion>();
                change(list);
                list.RemoveAll(r => r.Faces.Count == 0 && r.Surface is not { Lost: > 0 });
                o.Regions = list.Count > 0 ? list : null;
            }, ModelChange.View);
            _vp.Rebuild();
        }

        /// <summary>The region's faces selected (entering edit mode when needed), to see where it is.</summary>
        private void ShowRegion(ModelObject o, MeshRegion r)
        {
            if (_ed.Mode != EditorMode.Edit || _ed.ActiveId != o.Id)
            {
                if (_ed.Mode == EditorMode.Edit) _ed.ToggleEditMode();
                _ed.Select(o.Id);
                _ed.ToggleEditMode();
            }

            _ed.SelectFaces(r.Faces);
        }

        internal static string NextRegionName(IReadOnlyCollection<MeshRegion> regions)
        {
            for (int n = regions.Count + 1; ; n++)
            {
                string name = Shell.Lang.T("Bölge") + " " + n.ToString(CultureInfo.InvariantCulture);
                if (regions.All(r => r.Name != name)) return name;
            }
        }
    }
}
