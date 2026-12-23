using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Models3D
{
    internal static class Letters
    {
        internal static (double Width, double Full, double Height) Measure(FormattedText t) => (t.Text.TrimEnd().Length * t.Size * 0.56, t.Text.Length * t.Size * 0.56, t.Size * 1.33);
    }
}
