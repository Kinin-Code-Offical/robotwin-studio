using System;
using System.Collections.Generic;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [d14-14] A plot's zoom as numbers, kept apart from its drawing: the x range shown, held to the data's ends and
    /// never narrower than a millionth of it (none at all when it would show everything), the wheel's zoom about a point,
    /// a pan, and the y range over what is shown.
    /// </summary>
    public static class PlotZoom
    {
        /// <summary>The view [a, b] held inside [full0, full1]; null when it covers all of it.</summary>
        public static (double From, double To)? Clamp(double a, double b, double full0, double full1)
        {
            double span = full1 - full0;
            if (!(span > 0) || !(b > a) || b - a >= span * 0.999) return null;
            double w = Math.Max(span * 1e-6, b - a);
            a = Math.Max(full0, Math.Min(full1 - w, a));
            return (a, a + w);
        }

        /// <summary>The range a view shows of [full0, full1] (all of it without one, or where they do not meet).</summary>
        public static (double From, double To) Shown((double From, double To)? view, double full0, double full1) =>
            view is { } v && v.To > v.From && v.From < full1 && v.To > full0 ? (Math.Max(full0, v.From), Math.Min(full1, v.To)) : (full0, full1);

        /// <summary>One wheel notch about x = at: in to 80 % of the range shown, out to 125 %.</summary>
        public static (double From, double To)? Wheel(double at, double from, double to, bool zoomIn, double full0, double full1)
        {
            double k = zoomIn ? 0.8 : 1.25;
            return Clamp(at - (at - from) * k, at + (to - at) * k, full0, full1);
        }

        /// <summary>The view moved by a share of its width (the pointer dragged right by a quarter of the plot: −0.25).</summary>
        public static (double From, double To)? Pan(double from, double to, double share, double full0, double full1)
        {
            double shift = share * (to - from);
            return Clamp(from + shift, to + shift, full0, full1);
        }

        /// <summary>
        /// The least and most of the series' samples whose x is inside [x0, x1] (each series its x and one or more y
        /// arrays, as a value and its band), widened 6 % either side, or by ±0.5 for a flat line; NaN when none is there.
        /// </summary>
        public static (double Lo, double Hi) YRange(IEnumerable<(double[] X, double[]?[] Ys)> series, double x0, double x1)
        {
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            foreach (var (xs, ys) in series)
            {
                foreach (var arr in ys)
                {
                    if (arr == null || arr.Length != xs.Length) continue;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        double v = arr[i];
                        if (!double.IsFinite(v) || xs[i] < x0 || xs[i] > x1) continue;
                        if (v < lo) lo = v;
                        if (v > hi) hi = v;
                    }
                }
            }

            if (!double.IsFinite(lo)) return (double.NaN, double.NaN);
            if (hi - lo < 1e-12 * Math.Max(1, Math.Abs(hi)))
            {
                lo -= 0.5;
                hi += 0.5;
            }

            double pad = (hi - lo) * 0.06;
            return (lo - pad, hi + pad);
        }
    }
}
