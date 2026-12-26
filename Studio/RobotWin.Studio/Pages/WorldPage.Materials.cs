using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [malzeme-editor] The material editor from the world: a row of an object's material table opens it at that property,
    /// the world's own inspector (nothing picked) has its button. One editor at a time.
    /// </summary>
    public partial class WorldPage
    {
        private MaterialEditorWindow? _materialEditor;

        /// <summary>Opens the material editor on a material (a project material's name or a library key) and a tab ("ss", "sn", "t").</summary>
        internal MaterialEditorWindow? OpenMaterialEditor(string? material, string tab = "ss")
        {
            if (World is not { } world || W.ActiveDocument is not { } doc) return null;
            _materialEditor?.Close();
            if (_materialEditor is { } kept)   // [malzeme-sor] its changes are kept: it stays
            {
                kept.Activate();
                return kept;
            }

            var owner = Window.GetWindow(this);
            if (owner == null) return null;
            _materialEditor = new MaterialEditorWindow(owner, () => doc.World ?? world, (what, change) =>
            {
                if (W.ActiveDocument != doc && W.Documents.Contains(doc)) W.Activate(doc);   // the world it was opened on, whatever tab is in front
                Edit(what, change);
            }, material, tab);
            _materialEditor.Closed += (_, _) => _materialEditor = null;
            _materialEditor.Show();
            return _materialEditor;
        }

        private void MaterialsButton()
        {
            var open = new Button { Content = Lang.T("Malzemeler"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 8, 0, 0) };
            open.SetResourceReference(StyleProperty, "Btn.Ghost");
            open.Click += (_, _) => OpenMaterialEditor(null);
            Inspector.Children.Add(open);
        }

        /// <summary>
        /// [malzeme-editor] --fault material-editor: a steel box; the editor opened on steel, a measured tension curve (a
        /// Ramberg–Osgood curve, E 205 GPa, yield 355 MPa, tensile 490 MPa, 22 %) read as CSV and fitted, the yield point
        /// dragged to 360 MPa, saved in the project and given to the box; an S-N curve read on the S-N tab. What the
        /// solvers then see by the box's material, and the editor in the picture.
        /// </summary>
        private void MaterialEditorSnapshot(bool glass = false)
        {
            var w = new WorldDocument { Title = Lang.T("Malzemeler") };
            var box = w.AddBody("box", 0.1, 0.05, 0.02, new WorldPose { Z = 0.01 }, "ÇELİK");
            box.Name = "Plaka";
            _main.NewWorld(w);
            OnShown();
            var ed = OpenMaterialEditor(glass ? "CAM" : "ÇELİK");
            if (ed == null) return;
            if (glass)
            {
                App.SnapshotTarget = ed.Content as FrameworkElement;   // [gevrek-olcut] as it opens, with what it bears pressed
                return;
            }

            var csv = new StringBuilder("Uzama (%);Gerilme (MPa)\n0;0\n");
            const double E = 205e9, Sy = 355e6, Su = 490e6;
            for (int i = 1; i <= 40; i++)
            {
                double st = Su * i / 40;
                double strain = st / E + 0.002 * Math.Pow(st / Sy, 12);
                if (strain > 0.22) break;
                csv.Append((strain * 100).ToString("0.#####", CultureInfo.InvariantCulture).Replace('.', ',')).Append(';').Append((st / 1e6).ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',')).Append('\n');
            }

            csv.Append("22;490\n");
            ed.ImportText(csv.ToString());
            ed.Chart.DragForCheck("yield", 360e6);
            ed.Save();
            string name = ed.Working.Name;
            Edit("Malzeme değişti", () => World!.Find(box.Id)!.Material = name);

            var sn = new StringBuilder("N;Sa (MPa)\n");
            foreach (var n in new[] { 1e3, 1e4, 1e5, 1e6, 1e7 }) sn.Append(n.ToString("0", CultureInfo.InvariantCulture)).Append(';').Append((MaterialFit.BasquinAt(1100e6, -0.1, n) / 1e6).ToString("0.#", CultureInfo.InvariantCulture)).Append('\n');
            ed.ShowTab("sn");
            ed.ImportText(sn.ToString());
            ed.Save();
            ed.ShowTab("ss");

            var s = StructuralMaterial.For(World!.Find(box.Id)!.Material);
            string report = $"materials {World!.Materials?.Count ?? 0}, box {World!.Find(box.Id)!.Material}: E {s.E / 1e9:0.#} GPa, yield {s.Yield / 1e6:0.#} MPa, " +
                            $"tensile {s.Ultimate / 1e6:0.#} MPa, elongation {s.Elongation:P1}, density {MechatronicSystem.DensityOf(name):0}, contact {Materials.Canonical(name)}, " +
                            $"Basquin {s.BasquinCoefficient / 1e6:0} MPa {s.BasquinExponent:0.###}, life at 400 MPa {Fatigue.CyclesToFailure(s, 400e6):E2}";
            if (App.SnapshotPath != null)
            {
                System.IO.File.WriteAllText(System.IO.Path.ChangeExtension(App.SnapshotPath, ".txt"), report);
                App.SnapshotTarget = ed.Content as FrameworkElement;
            }
        }
    }
}
