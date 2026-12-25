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
        /// <summary>
        /// The highest stress (Pa) any flexible body's piece carries in the render, 0 when none kept its stress: the stress
        /// colour mode's own automatic range (RenderColourModes.ScaleFor, in MPa).
        /// </summary>
        private static double FlexStressPeak(AnalysisResult r) =>
            r.Channels.Channels.Any(c => c.Name.StartsWith("flexs/", StringComparison.Ordinal) && c.Count > 0)
                ? RenderColourModes.ScaleFor(RenderColourMode.Stress, r).High * 1e6   // the scale keeps high above low: none kept → 1 MPa, hence the guard
                : 0;

        /// <summary>
        /// [r-alanlar] The stress scale of frame <paramref name="i"/> (at <paramref name="time"/>), one for the solved parts and
        /// the flexible bodies so that one colour is one stress: the run's (the solved parts' highest with the colour mode's
        /// automatic range), this frame's (the highest of both now), or the fixed one typed.
        /// </summary>
        private RenderColourScale StressScale(int i, double time, out bool fixedRange)
        {
            double frame = _result == null ? 0 : _result.Stress.Where(st => _result.Breaks?.ChangedAt(st.ObjectId) is not { } changed || changed > time + 1e-9).Concat(_result.PieceStress.Where(x => _result.Breaks?.ChangedAt(x.ObjectId) <= time + 1e-9).Select(x => x.Stress)).Where(st => st.Frames.Count > 0).Select(st => st.Frames.OrderBy(x => Math.Abs(x.Time - time)).First().MaxVonMises).DefaultIfEmpty(0).Max();
            if (_result != null)
                foreach (var c in _result.Channels.Channels)
                    if (c.Name.StartsWith("flexs/", StringComparison.Ordinal) && i < c.Count && double.IsFinite(c[i])) frame = Math.Max(frame, c[i] * 1e6);
            var (low, high, fx) = FieldRange(0, _stressMax, 0, frame, StressUnit().Factor);
            fixedRange = fx;
            return new RenderColourScale(RenderColourMode.Stress, "Gerilme (von Mises)", "Pa", low, high);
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
                    if (k == 0) yields[o.Id] = RobotTwin.CoreSim.Sandbox.WorldPhysics.SolidOf(o, o.Material).Yield;
                    if (i < c.Count && c[i] > worst)
                    {
                        worst = c[i];
                        worstName = o.Name;
                    }
                }

            // [r-alanlar] the one stress scale of this frame (the solved parts' too); log; the threshold (Analysis/RenderWindow.Scale.cs)
            var scale = StressScale(i, _result.Channels.Time(i), out bool fixedRange);
            double low = scale.Low, high = scale.High;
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
