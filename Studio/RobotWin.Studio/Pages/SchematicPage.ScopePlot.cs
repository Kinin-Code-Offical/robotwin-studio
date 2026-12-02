using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.Analysis;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [d7-8] The transient on the shared plot: the oscilloscope's capture (each channel and the math trace, in their own
    /// units against time) opened in place of the scope's screen on the plot the AC and DC analyses use, with its zoom
    /// (Ctrl+wheel), A/B cursors and a second axis for a second unit; time from the capture's start. The math trace comes
    /// along when its unit is one of the two (a third, the watts of V×A, would leave both axes without their units). The
    /// capture is held as it was when it was opened; the button again goes back to the live screen.
    /// </summary>
    public partial class SchematicPage
    {
        private LinePlot? _scopePlot;

        private void ToggleScopePlot()
        {
            if (_scopePlot is { Visibility: Visibility.Visible })
            {
                _scopePlot.Visibility = Visibility.Collapsed;
                Scope.Visibility = Visibility.Visible;
                return;
            }

            var frame = W.Simulation.Scope.Frame;
            if (frame is not { Length: > 1 } || frame.Traces.Count == 0)
            {
                W.Status = Shell.Lang.T("Grafikte açılacak bir kayıt yok: önce bir dalga yakalayın");
                return;
            }

            if (_scopePlot == null)
            {
                _scopePlot = new LinePlot { Title = "Osiloskop kaydı", XLabel = "t (s)", Margin = Scope.Margin };
                if (Scope.Parent is Grid host) host.Children.Add(_scopePlot);
            }

            var t = Enumerable.Range(0, frame.Length).Select(i => frame.TimeAt(i) - frame.StartTime).ToArray();
            _scopePlot.Series.Clear();
            foreach (var trace in frame.Traces)
            {
                int ch = trace.Channel?.Index ?? -1;
                _scopePlot.Series.Add(new PlotSeries { Name = trace.Name, Unit = trace.Unit, X = t, Y = trace.Values.Take(frame.Length).ToArray(), Color = ScopeView.ColorOf(ch) });
            }

            var units = _scopePlot.Series.Select(s => s.Unit).Distinct().ToList();
            if (frame.Math is { } math && math.Values.Length >= frame.Length && W.Simulation.Scope.MathFunction != RobotTwin.CoreSim.Instruments.ScopeMathFunction.Fft
                && (units.Contains(math.Unit) || units.Count < 2))
                _scopePlot.Series.Add(new PlotSeries { Name = math.Name, Unit = math.Unit, X = t, Y = math.Values.Take(frame.Length).ToArray(), Color = ScopeView.MathColor, Dashed = true });
            _scopePlot.XLabel = "t (s) · t₀ = " + SiValue.Format(frame.StartTime, "s");
            _scopePlot.XTickLabel = v => SiValue.Format(v, "s");
            _scopePlot.View = null;
            _scopePlot.Visibility = Visibility.Visible;
            Scope.Visibility = Visibility.Collapsed;
            _scopePlot.Refresh();
        }
    }
}
