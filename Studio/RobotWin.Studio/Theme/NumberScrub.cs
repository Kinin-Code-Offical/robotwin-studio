using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RobotWin.Studio.Theme
{
    /// <summary>
    /// [ui-sayi] A number field's label dragged sideways changes its value (Blender's and Unity's scrubbing): the box shows it
    /// as it goes and the value is set once, when the mouse is let go (one undo step). The step suits the field: a range's
    /// five-hundredth, else a two-hundredth of the value, rounded to 1, 2 or 5; Shift a tenth of it, Ctrl ten times. A click
    /// without a drag puts the keyboard in the box, where arithmetic, an SI prefix and the unit can be typed (NumberInput).
    /// </summary>
    public static partial class NumberScrub
    {
        public static void Attach(FrameworkElement label, TextBox box, Func<double> get, Action<double> commit,
            double min = double.NegativeInfinity, double max = double.PositiveInfinity, string format = "0.###", bool whole = false)
        {
            label.Cursor = Cursors.SizeWE;
            Point start = default;
            double from = 0, now = 0;
            bool dragging = false;
            string before = string.Empty;
            label.MouseLeftButtonDown += (_, e) =>
            {
                if (!box.IsEnabled || box.IsReadOnly) return;
                start = e.GetPosition(label);
                from = now = get();
                before = box.Text;
                dragging = false;
                label.CaptureMouse();
                e.Handled = true;
            };
            label.MouseMove += (_, e) =>
            {
                if (!label.IsMouseCaptured) return;
                double dx = e.GetPosition(label).X - start.X;
                if (!dragging && Math.Abs(dx) < 3) return;   // a click, not yet a drag
                dragging = true;
                double step = StepFor(from, min, max, whole);
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) step *= 0.1;
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) step *= 10;
                double v = from + Math.Round(dx) * step;
                v = Math.Round(v / step) * step;   // on the step's grid, so the box does not read 0.30000000000000004
                if (whole) v = Math.Round(v);
                now = Math.Max(min, Math.Min(max, v));
                box.Text = now.ToString(format, CultureInfo.InvariantCulture);
            };
            label.MouseLeftButtonUp += (_, e) =>
            {
                if (!label.IsMouseCaptured) return;
                label.ReleaseMouseCapture();
                e.Handled = true;
                if (!dragging)
                {
                    box.Focus();
                    box.SelectAll();
                    return;
                }

                dragging = false;
                if (Math.Abs(now - from) > 1e-12) commit(now);
                else box.Text = before;
            };
            label.LostMouseCapture += (_, _) =>
            {
                if (!dragging) return;   // let go elsewhere (Alt+Tab, a dialog): nothing set
                dragging = false;
                box.Text = before;
            };
        }
    }
}
