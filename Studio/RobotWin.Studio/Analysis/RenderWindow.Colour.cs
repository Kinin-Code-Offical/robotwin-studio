using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Media;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Fem;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [render] The colour modes' physics on the replay beyond the stress view's meshes: in the stress mode a flexible body
    /// is coloured piece by piece by its recorded stress (CoreSim's RenderColourModes) on the same scale as the solved parts,
    /// one colour for one stress: the render's highest covers both, the yield scale divides each by its own material's yield.
    /// </summary>
    public sealed partial class RenderWindow
    {
        /// <summary>The highest stress (Pa) any flexible body's piece carries in the render, 0 when none kept its stress.</summary>
        private static double FlexStressPeak(AnalysisResult r)
        {
            double peak = 0;
            foreach (var c in r.Channels.Channels)
                if (c.Name.StartsWith("flexs/", StringComparison.Ordinal))
                    for (int k = 0; k < c.Count; k++)
                        if (double.IsFinite(c[k])) peak = Math.Max(peak, c[k] * 1e6);
            return peak;
        }

        /// <summary>The flexible bodies' piece colours at frame <paramref name="i"/>, or null when the render kept no piece stress.</summary>
        private Func<string, int, Color?>? FlexStressTints(int i, StringBuilder legend)
        {
            if (_result == null || !RenderColourModes.Available(_result).Contains(RenderColourMode.Stress)) return null;
            bool yield = _scale.SelectedIndex == 1;
            var yields = new Dictionary<string, double>();
            double worst = 0;
            string worstName = string.Empty;
            foreach (var o in _world.Objects)
                for (int k = 0; ; k++)
                {
                    var c = _result.Channels.Find("flexs/" + o.Id + "/" + k);
                    if (c == null) break;
                    if (k == 0) yields[o.Id] = StructuralMaterial.For(o.Material).Yield;
                    if (i < c.Count && c[i] > worst)
                    {
                        worst = c[i];
                        worstName = o.Name;
                    }
                }

            // [r-alanlar] the run's, this frame's or the fixed range; log; the threshold (Analysis/RenderWindow.Scale.cs)
            var (low, high, fixedRange) = FieldRange(0, _stressMax, 0, worst * 1e6, StressUnit().Factor);
            double thr = Threshold(StressUnit().Factor);
            if (_result.Stress.Count == 0)
            {
                // no solved part drew the scale: the flexible bodies show it
                _fieldShown = (low, high, StressUnit().Factor);
                ShowStressBar(yield, low, high, fixedRange, thr);
            }

            if (worstName.Length > 0) legend.AppendLine($"Esnek gövdeler parça parça gerilmeleriyle; en yükseği {worstName} {StressText(worst * 1e6)}");
            return (id, piece) =>
            {
                var c = _result.Channels.Find("flexs/" + id + "/" + piece);
                if (c == null || i >= c.Count || !double.IsFinite(c[i])) return null;
                double pa = c[i] * 1e6;
                double share = yield ? Frac(pa, 0, Math.Max(1, yields.TryGetValue(id, out double y) ? y : 0), thr) : Frac(pa, low, high, thr);
                return double.IsNaN(share) ? Neutral : LinePlot.Heat(share);
            };
        }
    }
}
