using System.Windows.Media;
using RobotTwin.CoreSim.Analysis;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [render] A colour mode's colours and caption for the window (its physics, the modes, ranges and values, is
    /// CoreSim's <see cref="RenderColourModes"/>): blue at the scale's low end through green and yellow to red at its high
    /// end, as the stress view's scale.
    /// </summary>
    public static class RenderColours
    {
        /// <summary>A value's colour on a scale.</summary>
        public static Color At(this RenderColourScale scale, double value) => LinePlot.Heat(scale.Fraction(value));

        /// <summary>The scale's caption in the interface's language, with its unit.</summary>
        public static string Title(this RenderColourScale scale) =>
            string.IsNullOrEmpty(scale.Unit) ? Shell.Lang.T(scale.Label) : Shell.Lang.T(scale.Label) + " (" + scale.Unit + ")";
    }
}
