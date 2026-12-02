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
        private void DynamicResults(PartStudyResult r)
        {
            string Hz(double f) => f >= 1000 ? (f / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " kHz" : f.ToString("0.0", CultureInfo.CurrentCulture) + " Hz";
            string axis = "XYZ"[Math.Max(0, Math.Min(2, r.WatchAxis))].ToString();
            double still = Math.Abs(r.WatchStatic);
            const double scale = 1;   // metres: the plot writes them as mm or µm itself
            const string unit = "m";
            _study.Children.Add(Overline(Lang.T("Dinamik yanıt")));
            _study.Children.Add(Pcb.PcbForms.Caption(Lang.T("Doğal frekanslar") + ": " + string.Join(" · ", r.Modes.Select(Hz)), 0));
            var plot = new LinePlot { Height = 190, Margin = new Thickness(0, 6, 0, 4) };
            if (r.Kind == PartStudy.Frequency && r.ResponseHz.Length > 1)
            {
                // the amplitude against log₁₀ f: the modes far apart in frequency all on one axis
                plot.Title = Lang.T($"Genlik, {axis} ekseni");
                plot.XLabel = "f";
                plot.XTickLabel = x => Hz(Math.Pow(10, x));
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
                _study.Children.Add(Pcb.PcbForms.Caption(Lang.T($"Tepe {Hz(r.PeakAt)} · yük dururkenkinin {r.Amplification:0.#} katı"), 2));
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
                _study.Children.Add(Pcb.PcbForms.Caption(Lang.T($"Tepe {r.PeakAt * 1000:0.###} ms · yük dururkenkinin {r.Amplification:0.##} katı"), 2));
            }

            if (r.Amplification > 1.5)
                _study.Children.Add(Colored(Lang.T($"Gerilme de {r.Amplification:0.#} kat: emniyet katsayısı {r.Amplification:0.#}'e bölünür"), "B.Warning"));
        }
    }
}
