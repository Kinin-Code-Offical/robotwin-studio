using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotWin.Studio.Analysis;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [d5-6] A dynamic study's answer beside the static one: the part's natural frequencies, and how the point the loads
    /// move most answers them swinging (amplitude against frequency, on log axes, each mode marked) or put on in time
    /// (displacement against time, with the held load's deflection as a line), with the peak over the held load (the
    /// dynamic amplification) and where or when it comes.
    /// </summary>
    public partial class ModelPage
    {
        private static string ModeHz(double f) => f >= 1000 ? (f / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " kHz" : f.ToString("0.0", CultureInfo.CurrentCulture) + " Hz";

        /// <summary>[fem-mod-gorunumu] Each node's share of a mode's largest motion (0–1).</summary>
        private static double[] ModeSize(float[] shape)
        {
            var size = new double[shape.Length / 3];
            double top = 1e-30;
            for (int n = 0; n < size.Length; n++)
            {
                size[n] = Math.Sqrt(shape[3 * n] * shape[3 * n] + shape[3 * n + 1] * shape[3 * n + 1] + shape[3 * n + 2] * shape[3 * n + 2]);
                top = Math.Max(top, size[n]);
            }

            for (int n = 0; n < size.Length; n++) size[n] /= top;
            return size;
        }

        /// <summary>
        /// [fem-mod-gorunumu] The modes: each one's frequency and effective mass along X, Y, Z (% of the part's), their sums;
        /// a click on a mode shows its shape on the part.
        /// </summary>
        private void ModeTable(PartStudyResult r)
        {
            _study.Children.Add(Overline(Lang.T("Modlar")));
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 6) };
            foreach (var w in new[] { new GridLength(44), new GridLength(1, GridUnitType.Star), new GridLength(40), new GridLength(40), new GridLength(40) })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            int row = 0;
            void Cell(string text, int col, bool head = false)
            {
                var t = new TextBlock
                {
                    Text = text, Style = (Style)FindResource(head ? "Text.Caption" : "Text.Body"), VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = col >= 2 ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(0, 1, 4, 1)
                };
                Grid.SetRow(t, row);
                Grid.SetColumn(t, col);
                grid.Children.Add(t);
            }

            string Pct(double v) => (100 * v).ToString("0", CultureInfo.CurrentCulture);
            grid.RowDefinitions.Add(new RowDefinition());
            Cell("f", 1, true);
            Cell("X %", 2, true);
            Cell("Y %", 3, true);
            Cell("Z %", 4, true);
            for (int m = 0; m < r.Modes.Length; m++)
            {
                row++;
                grid.RowDefinitions.Add(new RowDefinition());
                int k = m;
                var pick = new System.Windows.Controls.Primitives.ToggleButton
                {
                    Content = (m + 1).ToString(CultureInfo.CurrentCulture), IsChecked = _plot == "mode" && _mode == m, Style = (Style)FindResource("Chip"),
                    Margin = new Thickness(0, 1, 6, 1), IsEnabled = m < r.ModeShapes.Count, ToolTip = Lang.T("Mod biçimi")
                };
                pick.Click += (_, _) =>
                {
                    bool again = _plot == "mode" && _mode == k;   // the mode shown, clicked again: back to the stress
                    _plot = again ? "mises" : "mode";
                    _mode = k;
                    ShowResult();
                    BuildStudy();
                };
                Grid.SetRow(pick, row);
                grid.Children.Add(pick);
                Cell(ModeHz(r.Modes[m]), 1);
                for (int a = 0; a < 3; a++) Cell(Pct(r.ModeMassShare(m, a)), 2 + a);
            }

            if (r.ModeMass.Length > 0)
            {
                row++;
                grid.RowDefinitions.Add(new RowDefinition());
                Cell("Σ", 0, true);
                for (int a = 0; a < 3; a++) Cell(Pct(Enumerable.Range(0, r.Modes.Length).Sum(m => r.ModeMassShare(m, a))), 2 + a, true);
            }

            _study.Children.Add(grid);
        }

        private void DynamicResults(PartStudyResult r)
        {
            string Hz(double f) => f >= 1000 ? (f / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " kHz" : f.ToString("0.0", CultureInfo.CurrentCulture) + " Hz";
            string axis = "XYZ"[Math.Max(0, Math.Min(2, r.WatchAxis))].ToString();
            double still = Math.Abs(r.WatchStatic);
            const double scale = 1;   // metres: the plot writes them as mm or µm itself
            const string unit = "m";
            ModeTable(r);
            _study.Children.Add(Overline(Lang.T("Dinamik yanıt")));
            var plot = new LinePlot { Height = 190, Margin = new Thickness(0, 6, 0, 4) };
            if (r.Kind == PartStudy.Frequency && r.ResponseHz.Length > 1)
            {
                // the amplitude against log₁₀ f: the modes far apart in frequency all on one axis
                plot.Title = Lang.T($"Genlik, {axis} ekseni");
                plot.XLabel = "f";
                plot.XTickLabel = x => Hz(Math.Pow(10, x));
                plot.LogX = true;
                plot.Series.Add(new PlotSeries
                {
                    Name = Lang.T("Genlik"), Unit = unit, Color = LinePlot.Palette[0],
                    X = r.ResponseHz.Select(Math.Log10).ToArray(),
                    Y = r.ResponseAmplitude.Select(a => a * scale).ToArray(),
                });
                plot.Series.Add(new PlotSeries
                {
                    Name = Lang.T("Yük dururken"), Unit = unit, Color = LinePlot.Palette[2], Dashed = true,
                    X = new[] { Math.Log10(r.ResponseHz[0]), Math.Log10(r.ResponseHz[^1]) },
                    Y = new[] { still * scale, still * scale },
                });
                _study.Children.Add(plot);
                _study.Children.Add(Pcb.PcbForms.Caption(Lang.T($"Tepe {Hz(r.PeakAt)} · ×{r.Amplification:0.#}"), 2));
            }
            else if (r.Kind == PartStudy.Transient && r.TransientTime.Length > 1)
            {
                plot.Title = Lang.T($"Yer değiştirme, {axis} ekseni");
                plot.XLabel = "t (ms)";
                plot.Series.Add(new PlotSeries
                {
                    Name = Lang.T("Yer değiştirme"), Unit = unit, Color = LinePlot.Palette[0],
                    X = r.TransientTime.Select(t => t * 1000).ToArray(),
                    Y = r.TransientDisplacement.Select(d => d * scale).ToArray(),
                });
                plot.Series.Add(new PlotSeries
                {
                    Name = Lang.T("Yük dururken"), Unit = unit, Color = LinePlot.Palette[2], Dashed = true,
                    X = new[] { 0.0, r.TransientTime[^1] * 1000 },
                    Y = new[] { r.WatchStatic * scale, r.WatchStatic * scale },
                });
                _study.Children.Add(plot);
                _study.Children.Add(Pcb.PcbForms.Caption(Lang.T($"Tepe {r.PeakAt * 1000:0.###} ms · ×{r.Amplification:0.##}"), 2));
            }

        }
    }
}
