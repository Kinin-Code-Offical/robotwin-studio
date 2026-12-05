using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [montaj-ortami] A part's right-click menu as a CAD program's: its most used commands as a row of icons on top (mate,
    /// joint, fix, focus, switch off, open its part, measure, copy, delete), then its own links (its mates and joints only,
    /// each to remove or to go to the other part), then the other commands. The same menu opens on the part in the view
    /// and on its row in the tree. The assembly's toolbar (Montaj bar) and its mass card are here too.
    /// </summary>
    public partial class WorldPage
    {
        /// <summary>The icon row on top of a part's menu (each closes the menu and does its command).</summary>
        private FrameworkElement MenuIconRow(ContextMenu menu, WorldObject o)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 2, 6, 2) };
            void Gap()
            {
                var line = new Border { Width = 1, Margin = new Thickness(4, 6, 4, 6) };
                line.SetResourceReference(Border.BackgroundProperty, "B.Border");
                row.Children.Add(line);
            }

            void Add(string icon, string tip, Action act)
            {
                var b = new Button { Style = (Style)FindResource("Btn.Icon"), ToolTip = Lang.T(tip), Margin = new Thickness(1), Content = new Theme.Icon { Data = (Geometry)FindResource(icon), Size = 16 } };
                b.Click += (_, _) =>
                {
                    menu.IsOpen = false;
                    act();
                };
                row.Children.Add(b);
            }

            string id = o.Id;
            if (World?.IsAssembly == true) Add("I.Assembly", "Bağ kur (H)", () => { Scene.Select(id); SetTool(WorldTool.Mate); });
            Add("I.Joint", "Eklem (B)", () => { Scene.Select(id); SetTool(WorldTool.Joint); });
            Add("I.Lock", o.IsStatic ? "Serbest bırak" : "Sabitle", () => { Scene.Select(id); OnAnchorSelected(this, new RoutedEventArgs()); });
            Add("I.Focus", "Odakla (F)", () => { Scene.Select(id); Scene.FrameSelected(); });
            Add("I.Eye", WorldBuilding.IsActive(o) ? "Devre dışı bırak (Alt+Shift+A)" : "Etkinleştir (Alt+Shift+A)", () => ToggleActive(o));
            if (!string.IsNullOrEmpty(o.ModelPath) && System.IO.File.Exists(o.ModelPath)) Add("I.Part", "Parçayı aç", () => _main.OpenFile(o.ModelPath!));
            Add("I.Measure", "Ölç (M)", () => SetTool(WorldTool.Measure));
            Gap();
            Add("I.Cut", "Kes (Ctrl+X)", () => { Scene.Select(id); CutSelection(); });
            Add("I.Copy", "Kopyala (Ctrl+C)", () => { Scene.Select(id); CopySelection(); });
            Add("I.Plus", "Çoğalt (Ctrl+D)", () => { Scene.Select(id); Duplicate(); });
            Add("I.Text", "Yeniden adlandır (F2)", () => StartRename(id));
            Add("I.Delete", "Sil (Del)", () => { Scene.Select(id); Delete(); });
            return new Border { Child = row, Tag = MenuCustom.TopTag };
        }

        /// <summary>The part's own links (its mates and joints), each to remove it or to go to the other part; null when it has none.</summary>
        private MenuItem? LinksMenu(WorldObject o)
        {
            var world = World;
            if (world == null) return null;
            var mates = world.Mates?.Where(m => m.Features.Any(f => f.Object == o.Id)).ToList() ?? new List<WorldMate>();
            var joints = world.Joints.Where(j => j.ObjectA == o.Id || j.ObjectB == o.Id).ToList();
            if (mates.Count + joints.Count == 0) return null;
            var links = new MenuItem { Header = Lang.T("Bağlantılar") + " (" + (mates.Count + joints.Count).ToString(CultureInfo.CurrentCulture) + ")" };
            Lang.SetKeep(links, true);

            MenuItem Link(string header, string? other, string kind, string linkId)
            {
                var item = new MenuItem { Header = header };
                Lang.SetKeep(item, true);
                if (other != null && world.Find(other) is { } x)
                {
                    var go = new MenuItem { Header = Lang.Name(x.Name) + " · " + Lang.T("seç") };
                    Lang.SetKeep(go, true);
                    go.Click += (_, _) => Scene.Select(x.Id);
                    item.Items.Add(go);
                }

                var remove = new MenuItem { Header = Lang.T(kind == "mate" ? "Bağı sil" : "Bağlantıyı çöz") };
                remove.Click += (_, _) =>
                {
                    _treeLink = (kind, linkId);
                    DeleteTreeLink();
                };
                item.Items.Add(remove);
                return item;
            }

            var numbers = new Dictionary<MateKind, int>();
            foreach (var m in world.Mates ?? new List<WorldMate>())
            {
                numbers[m.Kind] = numbers.TryGetValue(m.Kind, out int n) ? n + 1 : 1;
                if (!mates.Contains(m)) continue;
                string? other = m.Features.Select(f => f.Object).FirstOrDefault(x => x != o.Id);
                string otherName = other != null && world.Find(other) is { } ox ? Lang.Name(ox.Name) : string.Empty;
                links.Items.Add(Link(Lang.T(MateLabel(m.Kind)) + " " + numbers[m.Kind] + (otherName.Length > 0 ? " · " + otherName : string.Empty), other, "mate", m.Id));
            }

            foreach (var j in joints)
            {
                string? other = j.ObjectA == o.Id ? j.ObjectB : j.ObjectA;
                string kind = Lang.T(j.Kind switch
                {
                    WorldJointKind.Hinge => "menteşe",
                    WorldJointKind.Slider => "kızak",
                    WorldJointKind.Character => "karakter",
                    WorldJointKind.Configurable => "yapılandırılabilir",
                    _ => "sabit"
                });
                string otherName = !string.IsNullOrEmpty(other) && world.Find(other!) is { } ox ? Lang.Name(ox.Name) : Lang.T("zemin");
                links.Items.Add(Link((j.ObjectA == o.Id ? "→ " : "← ") + otherName + " (" + kind + ")", other, "joint", j.Id));
            }

            return links;
        }

        // ================================================================ the assembly's bar

        private void OnMontajAction(object sender, RoutedEventArgs e)
        {
            switch ((string?)((FrameworkElement)sender).Tag)
            {
                case "Pattern":
                    if (Scene.Selected == null)
                    {
                        W.Status = "Seçim yok";
                        return;
                    }

                    ShowPatternDialog();
                    break;
            }
        }

        private bool _massShown;

        private void OnMassToggle(object sender, RoutedEventArgs e)
        {
            if (MassToggle.IsChecked != true)
            {
                ClearMeasure();
                return;
            }

            if (Scene.Tool == WorldTool.Measure) SetTool(WorldTool.Select);
            _massShown = true;
            MassToggle.IsChecked = true;
            ShowMassCard();
        }

        /// <summary>The assembly's mass and centre of mass: the symbol at the centre, the values in the card.</summary>
        private void ShowMassCard()
        {
            if (World is not { } world || world.Objects.Count == 0)
            {
                ClearMeasure();
                return;
            }

            MassResult r;
            try
            {
                r = AssemblyMass.Of(world, new SceneGeometry(Scene).GeometryOf);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is ArithmeticException)
            {
                W.Status = ex.Message;
                return;
            }

            string g = r.MassKg >= 1 ? r.MassKg.ToString("0.###", CultureInfo.CurrentCulture) + " kg" : (r.MassKg * 1000).ToString("0.#", CultureInfo.CurrentCulture) + " g";
            var rows = new List<(string, string)> { (Lang.T("Kütle"), g) };
            string Mm(double m) => (m * 1000).ToString("0.#", CultureInfo.CurrentCulture) + " mm";
            rows.Add((Lang.T("Ağırlık merkezi") + " X", Mm(r.CentreOfMass.X)));
            rows.Add((Lang.T("Ağırlık merkezi") + " Y", Mm(r.CentreOfMass.Y)));
            rows.Add((Lang.T("Ağırlık merkezi") + " Z", Mm(r.CentreOfMass.Z)));
            if (r.Assumed.Count > 0) rows.Add((Lang.T("Varsayılan kütle"), r.Assumed.Count.ToString(CultureInfo.CurrentCulture)));
            Scene.ShowMass(new Point3D(r.CentreOfMass.X, r.CentreOfMass.Y, r.CentreOfMass.Z), rows);
            W.Status = Lang.T("Kütle") + ": " + g;
        }
    }
}
