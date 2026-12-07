using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [kompozit] A part made as a laminate, in its Material tab: the plies from the bottom up (material, fibre angle, thickness,
    /// the material's own until another is typed), the in-plane forces and moments it carries, and classical lamination
    /// theory's answer at once (the core's PartLaminate.Analyze): the thickness, the first ply to fail by Tsai–Wu and the
    /// factor the loads take until it does, the mid-plane strains, and each ply's stresses in its own axes with its index.
    /// </summary>
    public partial class ModelPage
    {
        private void LaminateSection(ModelObject o)
        {
            if (o.Laminate is not { } lam)
            {
                // one material until asked: a cross-ply of carbon under a pull along x to start from
                var host = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
                host.Children.Add(SmallButton(Shell.Lang.T("+ Laminat"), () => _ed.Do(Shell.Lang.T("Laminat eklendi"), () => o.Laminate = new PartLaminate
                {
                    Plies = { new LaminatePly { AngleDeg = 0 }, new LaminatePly { AngleDeg = 90 }, new LaminatePly { AngleDeg = 90 }, new LaminatePly { AngleDeg = 0 } },
                    N = new[] { 100.0, 0, 0 },
                }, ModelChange.Selection)));
                Props.Children.Add(host);
                return;
            }

            void Change(string what, Action<PartLaminate> change) => _ed.Do(Shell.Lang.T("Laminat") + ": " + Shell.Lang.T(what), () =>
            {
                if (o.Laminate != null) change(o.Laminate);
            }, ModelChange.Selection);

            double Own(LaminatePly p)
            {
                try
                {
                    return p.ToLamina().PlyThickness * 1000;
                }
                catch (ArgumentException)
                {
                    return 0;
                }
            }

            double total = lam.Plies.Sum(p => p.ThicknessMm > 0 ? p.ThicknessMm : Own(p));
            Section(Shell.Lang.T("Laminat"), Shell.Lang.T($"{lam.Plies.Count} katman · {total.ToString("0.###", CultureInfo.CurrentCulture)} mm"));

            // the plies, bottom first: number, material, angle (°), thickness (mm), remove
            var names = Lamina.Library.Keys.ToList();
            var head = PlyGrid();
            void Head(string text, int col)
            {
                var t = new TextBlock { Text = text, FontSize = Shell.TypeScale.Caption, Foreground = Res("B.TextMuted"), Margin = new Thickness(0, 0, 4, 2) };
                Grid.SetColumn(t, col);
                head.Children.Add(t);
            }

            Head(Shell.Lang.T("Malzeme"), 1);
            Head("θ (°)", 2);
            Head("t (mm)", 3);
            Props.Children.Add(head);
            for (int i = 0; i < lam.Plies.Count; i++)
            {
                int k = i;
                var p = lam.Plies[i];
                var row = PlyGrid();
                row.Margin = new Thickness(0, 0, 0, 3);
                row.Children.Add(new TextBlock { Text = (i + 1).ToString(CultureInfo.CurrentCulture), FontSize = 12, Foreground = Res("B.TextMuted"), VerticalAlignment = VerticalAlignment.Center });
                // a ply written out (through the API) keeps its own values: named, not chosen from the list
                var items = p.Custom != null ? names.Append(p.Custom.Name).ToList() : names;
                var material = Pcb.PcbForms.Combo(items, p.Custom != null ? p.Custom.Name : p.Material, m => Change("katman malzemesi", l =>
                {
                    if (p.Custom != null && m == p.Custom.Name) return;
                    l.Plies[k].Custom = null;
                    l.Plies[k].Material = m;
                }));
                material.Margin = new Thickness(0, 0, 4, 0);
                Grid.SetColumn(material, 1);
                row.Children.Add(material);
                var angle = Pcb.PcbForms.Number(p.AngleDeg, v => Change("katman açısı", l => l.Plies[k].AngleDeg = v), -90, 90, true);
                angle.Margin = new Thickness(0, 0, 4, 0);
                angle.Padding = new Thickness(4, 4, 4, 4);
                Grid.SetColumn(angle, 2);
                row.Children.Add(angle);
                double own = Own(p);
                var thick = Pcb.PcbForms.Number(p.ThicknessMm > 0 ? p.ThicknessMm : own, v => Change("katman kalınlığı", l => l.Plies[k].ThicknessMm = Math.Abs(v - own) < 1e-12 ? 0 : v), 0, 100);
                thick.Margin = new Thickness(0, 0, 4, 0);
                thick.Padding = new Thickness(4, 4, 4, 4);
                Grid.SetColumn(thick, 3);
                row.Children.Add(thick);
                var del = new Button { Content = "×", Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(6, 0, 6, 0), ToolTip = Shell.Lang.T("Kaldır"), IsEnabled = lam.Plies.Count > 1 };
                del.Click += (_, _) => Change("katman kaldırıldı", l => l.Plies.RemoveAt(k));
                Grid.SetColumn(del, 4);
                row.Children.Add(del);
                Props.Children.Add(row);
            }

            var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            buttons.Children.Add(SmallButton(Shell.Lang.T("+ Katman"), () => Change("katman eklendi", l => l.Plies.Add(l.Plies.Count > 0 ? l.Plies[^1].Clone() : new LaminatePly()))));
            buttons.Children.Add(SmallButton(Shell.Lang.T("Laminatı kaldır"), () => _ed.Do(Shell.Lang.T("Laminat kaldırıldı"), () => o.Laminate = null, ModelChange.Selection)));
            Props.Children.Add(buttons);

            // what it carries: forces per width (N/mm) and moments per width (N·mm/mm, which is N·m/m), x, y and the shear xy
            Triple(Props, "N (N/mm)", string.Empty, Shell.Lang.T("Laminat") + ": N", 10, 2,
                (lam.N[0], v => o.Laminate!.N[0] = v), (lam.N[1], v => o.Laminate!.N[1] = v), (lam.N[2], v => o.Laminate!.N[2] = v), new[] { "x", "y", "xy" });
            Triple(Props, "M (N·m/m)", string.Empty, Shell.Lang.T("Laminat") + ": M", 1, 2,
                (lam.M[0], v => o.Laminate!.M[0] = v), (lam.M[1], v => o.Laminate!.M[1] = v), (lam.M[2], v => o.Laminate!.M[2] = v), new[] { "x", "y", "xy" });

            var faults = PartLaminate.Faults(lam);
            foreach (string f in faults)
                Props.Children.Add(new TextBlock { Text = Shell.Lang.T(f), FontSize = 12, Foreground = Res("B.Danger"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
            if (faults.Length > 0) return;
            LaminateAnswer a;
            try
            {
                a = lam.Analyze();
            }
            catch (ArgumentException ex)
            {
                Props.Children.Add(new TextBlock { Text = Shell.Lang.T(ex.Message), FontSize = 12, Foreground = Res("B.Danger"), TextWrapping = TextWrapping.Wrap });
                return;
            }

            static string Clean(double v, string format)
            {
                string text = v.ToString(format, CultureInfo.CurrentCulture);
                return text.TrimStart('-').Trim('0', ',', '.').Length == 0 ? 0.0.ToString(format, CultureInfo.CurrentCulture) : text;
            }

            string Micro(double e) => Clean(e * 1e6, "0");
            // the first ply is a ply's number (from 0); the answer's rows are two a ply, its bottom and its top face
            if (a.FirstPly >= 0 && a.FirstPly < lam.Plies.Count)
            {
                double firstAngle = lam.Plies[a.FirstPly].AngleDeg;
                Line(Shell.Lang.T("İlk katman hasarı"), Shell.Lang.T($"{a.FirstPly + 1}. katman ({firstAngle.ToString("0.#", CultureInfo.CurrentCulture)}°)") + " · ×" + a.FirstPlyFactor.ToString("0.##", CultureInfo.CurrentCulture),
                    a.FirstPlyFactor < 1 ? Res("B.Danger") : null);
            }

            Line("εx · εy · γxy (µε)", Micro(a.Strains[0]) + " · " + Micro(a.Strains[1]) + " · " + Micro(a.Strains[2]));

            // each ply at the face where Tsai–Wu's index is higher (a moment bends one face harder), in its own axes (MPa)
            var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var w in new[] { 18.0, 36, 0, 0, 0, 44 })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w > 0 ? new GridLength(w) : new GridLength(1, GridUnitType.Star) });
            int r = 0;
            void Cell(string text, int col, bool headCell = false, Brush? brush = null)
            {
                var t = new TextBlock
                {
                    Text = text, FontSize = headCell ? Shell.TypeScale.Caption : 12, FontFamily = headCell ? FontFamily : (FontFamily)FindResource("F.Mono"),
                    Foreground = brush ?? Res(headCell ? "B.TextMuted" : "B.TextSecondary"), HorizontalAlignment = col >= 2 ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    Margin = new Thickness(0, 1, col == 5 ? 0 : 4, 1),
                };
                Grid.SetRow(t, r);
                Grid.SetColumn(t, col);
                grid.Children.Add(t);
            }

            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell("θ", 1, true);
            Cell("σ1", 2, true);
            Cell("σ2", 3, true);
            Cell("τ12", 4, true);
            Cell("Tsai–Wu", 5, true);
            foreach (var p in a.Plies.GroupBy(x => x.Ply).Select(g => g.OrderByDescending(x => x.TsaiWu).First()))
            {
                r++;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                string F(double v) => Clean(v, Math.Abs(v) >= 100 ? "0" : "0.#");
                Cell((p.Ply + 1).ToString(CultureInfo.CurrentCulture), 0);
                Cell(p.AngleDeg.ToString("0.#", CultureInfo.CurrentCulture) + "°", 1);
                Cell(F(p.S1), 2);
                Cell(F(p.S2), 3);
                Cell(F(p.T12), 4);
                Cell(p.TsaiWu.ToString("0.###", CultureInfo.CurrentCulture), 5, false, p.TsaiWu >= 1 ? Res("B.Danger") : null);
            }

            Props.Children.Add(grid);
            Props.Children.Add(new TextBlock { Text = "MPa", FontSize = Shell.TypeScale.Caption, Foreground = Res("B.TextMuted"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 0) });
        }

        /// <summary>A ply row's columns: its number, its material, its angle, its thickness, its remove button.</summary>
        private static Grid PlyGrid()
        {
            var g = new Grid();
            foreach (var w in new[] { 18.0, 0, 52, 56, 26 })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = w > 0 ? new GridLength(w) : new GridLength(1, GridUnitType.Star) });
            return g;
        }
    }
}
