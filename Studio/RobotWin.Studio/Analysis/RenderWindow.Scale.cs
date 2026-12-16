using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-alanlar] One colour scale for the render's fields (stress, temperature, cable current): its range the whole
    /// recording's, this frame's or a fixed one typed in the field's unit; linear or logarithmic (a stress that spans
    /// decades shows its small values too); and a threshold under which the field is grey, so that only what goes over
    /// a limit stands out. The colour bar at the view's edge labels the same mapping. Each field keeps the choices as they
    /// are when the colour mode changes (one set of boxes, read for the field shown).
    /// </summary>
    public sealed partial class RenderWindow
    {
        /// <summary>The scale's choice "this frame's highest" (after the run's, the yield, the fixed range).</summary>
        private const int ScaleFrame = 3;

        private readonly CheckBox _logScale = new CheckBox { Content = "Logaritmik", Foreground = Brushes.White, Margin = new Thickness(0, 6, 0, 0), ToolTip = "Log ölçek" };
        private readonly StackPanel _thresholdRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        private readonly TextBox _threshold = new TextBox { Width = 60, ToolTip = "Eşik" };
        private readonly TextBlock _thresholdUnit = new TextBlock { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        private static readonly Color Neutral = Color.FromRgb(0x5A, 0x5A, 0x60);
        private static readonly ImageBrush HeatPlain = MakeScaleBrush(false), HeatGrey = MakeScaleBrush(true);

        /// <summary>The log box and the threshold row under the range boxes.</summary>
        private void AttachFieldScale(StackPanel controls)
        {
            _logScale.Click += (_, _) => Seek(_t);
            var row = _thresholdRow;
            row.Children.Add(new TextBlock { Text = "Eşik", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            row.Children.Add(_threshold);
            row.Children.Add(_thresholdUnit);
            var check = Theme.NumberCheck.Of(_threshold);
            _threshold.TextChanged += (_, _) =>
            {
                if (_threshold.Text.Trim().Length == 0 || check.Peek().Ok) Seek(_t);
            };
            controls.Children.Add(_logScale);
            controls.Children.Add(row);
        }

        /// <summary>Sets the log scale and the threshold (in the field's unit; NaN: none), as the boxes do (scripts, snapshots).</summary>
        public void SetFieldScale(bool log, double threshold)
        {
            _logScale.IsChecked = log;
            _threshold.Text = double.IsNaN(threshold) ? string.Empty : threshold.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Seek(_t);
        }

        /// <summary>The range the colours span: the fixed one typed (in the field's unit × <paramref name="factor"/>), this frame's, or the run's.</summary>
        private (double Low, double High, bool Fixed) FieldRange(double runLow, double runHigh, double frameLow, double frameHigh, double factor)
        {
            if (_scale.SelectedIndex == 2 && TryNumber(_scaleLow, out double lo) && TryNumber(_scaleHigh, out double hi) && hi > lo) return (lo * factor, hi * factor, true);
            if (_scale.SelectedIndex == ScaleFrame) return (frameLow, Math.Max(frameHigh, frameLow + 1e-12), false);
            return (runLow, Math.Max(runHigh, runLow + 1e-12), false);
        }

        /// <summary>The threshold typed, in the field's unit × <paramref name="factor"/>; NaN when there is none.</summary>
        private double Threshold(double factor) =>
            _threshold.Text.Trim().Length > 0 && Theme.NumberCheck.Of(_threshold).Peek() is { Ok: true } r ? r.Value * factor : double.NaN;

        private bool LogScale => _logScale.IsChecked == true;

        /// <summary>A value's place on the scale (0 the bottom, 1 the top; logarithmic when chosen); NaN under the threshold.</summary>
        private double Frac(double v, double low, double high, double threshold)
        {
            if (!double.IsFinite(v)) return double.NaN;
            if (!double.IsNaN(threshold) && v < threshold) return double.NaN;
            if (LogScale)
            {
                if (high <= 0) return 0;
                double l = LogFloor(low, high);
                return Math.Clamp((Math.Log10(Math.Max(v, l)) - Math.Log10(l)) / Math.Max(1e-12, Math.Log10(high) - Math.Log10(l)), 0, 1);
            }

            return Math.Clamp((v - low) / Math.Max(1e-12, high - low), 0, 1);
        }

        /// <summary>The value at a place on the scale: the colour bar's labels.</summary>
        private double ValueAt(double f, double low, double high)
        {
            if (!LogScale || high <= 0) return low + f * (high - low);
            double l = LogFloor(low, high);
            return Math.Pow(10, Math.Log10(l) + f * (Math.Log10(high) - Math.Log10(l)));
        }

        private static double LogFloor(double low, double high) => Math.Max(low > 0 ? low : 0, high * 1e-4);

        /// <summary>The colour bar's palette: the field's palette over the scale, grey under the threshold.</summary>
        private Func<double, Color> BarPalette(Func<double, Color> palette, double low, double high, double threshold) =>
            f => !double.IsNaN(threshold) && ValueAt(f, low, high) < threshold ? Neutral : palette(f);

        /// <summary>The note under the bar: the fixed range, the log scale, the threshold.</summary>
        private string ScaleNote(bool fixedRange, double threshold, Func<double, string> text)
        {
            // each piece in the language in use (the bar translates the note whole, which a joined one would miss)
            var parts = new System.Collections.Generic.List<string>();
            if (fixedRange) parts.Add(Shell.Lang.T("Sabit aralık: dışındaki değerler uç renklerde"));
            else if (_scale.SelectedIndex == ScaleFrame) parts.Add(Shell.Lang.T("Bu karenin aralığı"));
            if (LogScale) parts.Add(Shell.Lang.T("logaritmik"));
            if (!double.IsNaN(threshold)) parts.Add(Shell.Lang.T("eşik") + " " + text(threshold));
            return string.Join(" · ", parts);
        }

        /// <summary>The stress mesh's texture coordinate for a place on the scale (NaN: the grey band, under the threshold).</summary>
        private static double TextureU(double f) => double.IsNaN(f) ? 0.004 : 0.016 + 0.98 * Math.Clamp(f, 0, 1);

        /// <summary>The stress mesh's texture: with the grey band at its start when a threshold is set.</summary>
        private ImageBrush StressBrush(double threshold, bool clear = false) => double.IsNaN(threshold) ? clear ? HeatPlainClear : HeatPlain : clear ? HeatGreyClear : HeatGrey;

        private static readonly ImageBrush HeatPlainClear = Cleared(HeatPlain), HeatGreyClear = Cleared(HeatGrey);

        private static ImageBrush Cleared(ImageBrush brush)
        {
            var clear = brush.Clone();
            clear.Opacity = 0.4;
            clear.Freeze();
            return clear;
        }

        private static ImageBrush MakeScaleBrush(bool grey)
        {
            var px = new byte[256 * 4];
            for (int i = 0; i < 256; i++)
            {
                double f = Math.Clamp((i / 255.0 - 0.016) / 0.98, 0, 1);
                var c = grey && i < 3 ? Neutral : LinePlot.Heat(f);
                px[4 * i] = c.B;
                px[4 * i + 1] = c.G;
                px[4 * i + 2] = c.R;
                px[4 * i + 3] = 255;
            }

            var bmp = BitmapSource.Create(256, 1, 96, 96, PixelFormats.Bgra32, null, px, 256 * 4);
            bmp.Freeze();
            var brush = new ImageBrush(bmp) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
            brush.Freeze();
            return brush;
        }
    }
}
