using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RobotTwin.CoreSim.Design;

namespace RobotWin.Studio.Theme
{
    /// <summary>
    /// [slider-input] A slider's typed twin: a box beside it shows the value with its unit and takes a typed one, so a
    /// value can be given to the millimetre instead of dragged (SolidWorks' and Fusion's spin boxes beside their sliders).
    /// Enter or leaving the box applies it, Esc puts back the shown value, ↑/↓ step by the slider's small change (Shift:
    /// the large change). A slider whose value is not what is typed (a log scale, a fraction shown as a percent) gives the
    /// two conversions. [k10-k14] The typed value is read by <see cref="NumberInput"/> and must lie in the slider's range:
    /// "abc", "12abc", "∞" or a value beyond the ends is refused with the reason under the box (<see cref="NumberCheck"/>),
    /// not clamped or picked out of the text.
    /// </summary>
    public static class SliderInput
    {
        /// <summary>A new box for a slider.</summary>
        public static TextBox Create(Slider slider, string format, string unit = "", Func<double, double>? toShown = null, Func<double, double>? fromShown = null,
            Action? committed = null, double width = 72)
        {
            var box = new TextBox { Width = width, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, Margin = new Thickness(6, 0, 0, 0) };
            Attach(slider, box, format, unit, toShown, fromShown, committed);
            return box;
        }

        /// <summary>Keeps a box and a slider together.</summary>
        public static void Attach(Slider slider, TextBox box, string format, string unit = "", Func<double, double>? toShown = null, Func<double, double>? fromShown = null,
            Action? committed = null)
        {
            var to = toShown ?? (v => v);
            var from = fromShown ?? (v => v);
            Attach(slider, box, v => to(v).ToString(format, CultureInfo.CurrentCulture) + unit, text =>
            {
                // the range in the shown unit (a percent of a fraction, a distance on a log scale)
                double a = to(slider.Minimum), b = to(slider.Maximum);
                var r = NumberInput.Read(text, unit.Trim(), Math.Min(a, b), Math.Max(a, b));
                return r.Ok ? new NumberRead(from(r.Value)) : r;
            }, committed, unit.Trim());
        }

        /// <summary>
        /// [units] A slider over millimetres, its box in the chosen length unit (Settings → Birimler) and reading any unit
        /// typed after the number ("12.5 mm", "0.5 in", "2 cm"); it follows a change of the unit.
        /// </summary>
        public static TextBox CreateLength(Slider slider, Action? committed = null, double width = 86)
        {
            var box = new TextBox { Width = width, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, Margin = new Thickness(6, 0, 0, 0) };
            AttachLength(slider, box, committed);
            return box;
        }

        public static void AttachLength(Slider slider, TextBox box, Action? committed = null)
        {
            var show = Attach(slider, box, v => RobotWin.Studio.Shell.LengthUnits.Format(v), text =>
            {
                var plain = NumberInput.Read(text);
                if (plain.Problem is NumberProblem.Separators or NumberProblem.NotFinite or NumberProblem.Empty) return plain;
                return RobotWin.Studio.Shell.LengthUnits.TryParse(text, out double mm, t =>
                    {
                        var x = NumberInput.Read(t);
                        return (x.Ok, x.Value);
                    })
                    ? NumberInput.Check(mm, slider.Minimum, slider.Maximum)
                    : new NumberRead(NumberProblem.NotANumber);
            }, committed, "mm");
            EventHandler follow = (_, _) => show();
            box.Loaded += (_, _) => RobotWin.Studio.Shell.LengthUnits.Changed += follow;
            box.Unloaded += (_, _) => RobotWin.Studio.Shell.LengthUnits.Changed -= follow;
        }

        /// <summary>
        /// The core: shows the slider's value through <paramref name="show"/>, reads a typed one through <paramref name="read"/>
        /// (in the slider's own values, its range checked). Returns its "show again".
        /// </summary>
        public static Action Attach(Slider slider, TextBox box, Func<double, string> show, Func<string, NumberRead> read, Action? committed = null, string unit = "")
        {
            if (box.ToolTip == null) box.ToolTip = RobotWin.Studio.Shell.Lang.T("Değeri yazıp Enter'a basın · ↑/↓ adım (Shift: büyük adım)");
            var check = NumberCheck.Attach(box, unit, read);
            void Show() => check.SetQuietly(show(slider.Value));
            Show();
            slider.ValueChanged += (_, _) =>
            {
                if (!box.IsKeyboardFocusWithin) Show();
            };

            bool Apply()
            {
                if (box.Text.Trim() == show(slider.Value).Trim()) return false;   // nothing typed
                var r = check.Take();
                if (!r.Ok)
                {
                    Show();
                    return false;
                }

                double v = Math.Max(slider.Minimum, Math.Min(slider.Maximum, r.Value));   // the shown-unit round trip's last bit
                bool changed = Math.Abs(v - slider.Value) > 1e-12;
                slider.Value = v;
                Show();
                if (changed) committed?.Invoke();
                return changed;
            }

            box.KeyDown += (_, e) =>
            {
                switch (e.Key)
                {
                    case Key.Enter:
                        Apply();
                        box.SelectAll();
                        e.Handled = true;
                        break;
                    case Key.Escape:
                        Show();
                        Keyboard.ClearFocus();
                        e.Handled = true;
                        break;
                }
            };
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Up && e.Key != Key.Down) return;
                double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? slider.LargeChange : slider.SmallChange;
                double v = Math.Max(slider.Minimum, Math.Min(slider.Maximum, slider.Value + (e.Key == Key.Up ? step : -step)));
                slider.Value = v;
                Show();
                box.SelectAll();
                committed?.Invoke();
                e.Handled = true;
            };
            box.GotKeyboardFocus += (_, _) => box.SelectAll();
            box.LostKeyboardFocus += (_, _) => Apply();
            return Show;
        }
    }
}
