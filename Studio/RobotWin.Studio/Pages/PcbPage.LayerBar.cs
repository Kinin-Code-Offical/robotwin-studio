using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Pcb;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;
using Geometry = System.Windows.Media.Geometry;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [ui-pcb-katman] The copper layers at the canvas's edge, always in sight: each its colour and short name, the active
    /// one marked, a click makes it active and its eye hides or shows it. Beside the layers panel's rows, which stay; and the
    /// board's stackup with its fabrication outputs in one section of that panel.
    /// </summary>
    public partial class PcbPage
    {
        private void BuildLayerBar()
        {
            LayerBarRows.Children.Clear();
            var board = Board;
            foreach (var layer in board.CopperLayers())
            {
                var l = layer;
                bool active = l == Canvas.ActiveLayer, hidden = Canvas.HiddenLayers.Contains(l);
                var row = new Grid { Height = 22, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 1), ToolTip = PcbLayers.DisplayName(l) };
                row.SetResourceReference(Panel.BackgroundProperty, active ? "B.Pressed" : "B.Transparent");
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
                row.Children.Add(new Rectangle { Width = 8, Height = 8, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(BoardCanvas.LayerColor(l)), Opacity = hidden ? 0.35 : 1, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                var name = new TextBlock { Text = PcbLayers.KiCadName(l), FontSize = TypeScale.Caption, FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
                name.SetResourceReference(TextBlock.ForegroundProperty, active ? "B.Text" : hidden ? "B.TextMuted" : "B.TextSecondary");
                Lang.SetKeep(name, true);
                Grid.SetColumn(name, 1);
                row.Children.Add(name);
                var eye = new Border { Background = Brushes.Transparent, Width = 20, Height = 20, ToolTip = Lang.T(hidden ? "Göster" : "Gizle"), Child = new Theme.Icon { Data = (Geometry)FindResource(hidden ? "I.EyeOff" : "I.Eye"), Size = 12 } };
                ((Theme.Icon)eye.Child).SetResourceReference(Theme.Icon.ForegroundProperty, "B.TextMuted");
                System.Windows.Automation.AutomationProperties.SetName(eye, PcbLayers.DisplayName(l) + " · " + Lang.T(hidden ? "Göster" : "Gizle"));
                eye.MouseLeftButtonUp += (_, e) =>
                {
                    if (Canvas.HiddenLayers.Contains(l)) Canvas.HiddenLayers.Remove(l);
                    else if (l != Canvas.ActiveLayer) Canvas.HiddenLayers.Add(l);
                    else W.Status = Lang.T("Etkin katman gizlenmez");
                    Canvas.InvalidateVisual();
                    UpdateLayersPanel();
                    e.Handled = true;
                };
                Grid.SetColumn(eye, 2);
                row.Children.Add(eye);
                row.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.Handled) return;
                    Canvas.HiddenLayers.Remove(l);   // the active layer is always shown
                    Canvas.ActiveLayer = l;
                    UpdateLayersPanel();
                };
                LayerBarRows.Children.Add(row);
            }

            LayerBar.Visibility = View3D.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>The board's stackup and what goes to the fab, in one section of the layers panel.</summary>
        private void FabricationSection(BoardDocument board)
        {
            var st = board.Stackup;
            LayersPanel.Children.Add(Overline("Üretim", 8));
            double outer = board.Rules.CopperThicknessUm;
            string Oz(double um) => string.Format(CultureInfo.CurrentCulture, "{0:0.#} µm ({1:0.##} oz)", um, BoardStackup.UmToOz(um));
            var rows = new (string, string?)[]
            {
                (Lang.T("Bakır katman"), board.LayerCount.ToString(CultureInfo.CurrentCulture)),
                (Lang.T("Kalınlık"), string.Format(CultureInfo.CurrentCulture, "{0:0.##} mm", st.Thickness)),
                (Lang.T("Dış bakır"), Oz(outer)),
                (Lang.T("İç bakır"), board.LayerCount > 2 ? Oz(st.InnerCopperUm) : null),
                (Lang.T("Dielektrik"), st.Dielectric + string.Format(CultureInfo.CurrentCulture, " · εr {0:0.##}", st.DielectricConstant)),
            };
            LayersPanel.Children.Add(Theme.InfoTable.Build(rows.Where(r => r.Item2 != null).ToArray()));
            LayersPanel.Children.Add(Row("Yüzey kaplaması", Combo(new[] { "HAL lead-free", "HAL SnPb", "ENIG", "OSP", "None" }, st.Finish, f =>
            {
                if (f != st.Finish) Edit(Lang.T("Yüzey kaplaması") + ": " + f, () => st.Finish = f);
            }, f => f), 150));
            LayersPanel.Children.Add(Row("Lehim maskesi", Combo(BoardStackup.MaskColors, st.MaskColor, c =>
            {
                if (c != st.MaskColor) Edit(Lang.T("Lehim maskesi") + ": " + Lang.T(BoardStackup.MaskColorName(c)), () => st.MaskColor = c);
            }, c => Lang.T(BoardStackup.MaskColorName(c))), 150));

            // what the fabrication files hold, then the files themselves
            int bom = board.Components.GroupBy(c => (c.Value, c.FootprintId)).Count();
            LayersPanel.Children.Add(Theme.InfoTable.Build(new (string, string?)[]
            {
                ("Gerber", string.Format(CultureInfo.CurrentCulture, Lang.T("{0} bakır katman, maske, dizgi, kenar"), board.LayerCount)),
                (Lang.T("Delik"), string.Format(CultureInfo.CurrentCulture, Lang.T("{0} via, {1} montaj deliği"), board.Vias.Count, board.MountingHoles.Count)),
                (Lang.T("Dizgi"), string.Format(CultureInfo.CurrentCulture, Lang.T("{0} parça"), board.Components.Count)),
                ("BOM", string.Format(CultureInfo.CurrentCulture, Lang.T("{0} kalem"), bom)),
            }));
            var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Button Action(string text, Action run)
            {
                var b = new Button { Content = Lang.T(text), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6) };
                b.SetResourceReference(StyleProperty, "Btn.Ghost");
                b.Click += (_, _) => run();
                return b;
            }

            buttons.Children.Add(Action("Üretim dosyaları…", () => OnExport(this, new RoutedEventArgs())));
            buttons.Children.Add(Action("Üretime hazır mı?", ShowReadiness));
            buttons.Children.Add(Action("Katman çizimi…", ShowPlotDialog));
            LayersPanel.Children.Add(buttons);
        }

        /// <summary>[ui-pcb-katman] --fault pcb-layers: the layer bar's rows and the fabrication section's values.</summary>
        internal string LayerBarSnapshot()
        {
            BuildLayerBar();
            var names = LayerBarRows.Children.OfType<Grid>().Select(g => g.Children.OfType<TextBlock>().First().Text);
            return "bar: " + string.Join(", ", names) + " · active " + PcbLayers.KiCadName(Canvas.ActiveLayer)
                + "\nstackup: " + Board.LayerCount + " layers, " + Board.Stackup.Thickness + " mm, " + Board.Stackup.Finish + ", mask " + Board.Stackup.MaskColor;
        }
    }
}
