using System;

namespace RobotWin.Studio.Theme
{
    /// <summary>[ui-sayi] The step of a dragged number label, apart from WPF so the tests read it.</summary>
    public static partial class NumberScrub
    {
        /// <summary>The value change per pixel dragged: 1, 2 or 5 × a power of ten.</summary>
        public static double StepFor(double value, double min, double max, bool whole = false)
        {
            double raw = !double.IsInfinity(min) && !double.IsInfinity(max) && max > min && max - min < 1e9
                ? (max - min) / 500
                : Math.Max(Math.Abs(value), 1e-3) / 200;
            double p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double m = raw / p;
            double step = (m < 1.5 ? 1 : m < 3.5 ? 2 : m < 7.5 ? 5 : 10) * p;
            return whole ? Math.Max(1, Math.Round(step)) : step;
        }
    }
}
