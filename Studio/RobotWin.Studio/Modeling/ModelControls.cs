using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Modeling
{
    /// <summary>
    /// Label + numeric text box. Dragging the label left/right scrubs the value (Shift = fine,
    /// Ctrl = whole steps), Enter or leaving the box commits the typed value. [k10-k14] A typed value is read by
    /// <see cref="NumberInput"/> (arithmetic, SI prefixes for electrical units, the unit after it, one decimal separator)
    /// and must lie in [<see cref="Min"/>, <see cref="Max"/>]: anything else is refused with the reason under the box
    /// (<see cref="NumberCheck"/>), never clamped or guessed; the note also echoes how a value reads ("= 25.4 mm").
    /// </summary>
    public sealed class NumberField : Grid
    {
        private readonly TextBox _box = new TextBox();
        private readonly TextBlock _label = new TextBlock();
        private double _value;
        private string? _formula;
        private readonly string _labelText;
        private Point? _drag;
        private double _dragStart;
        private bool _scrubbing;
        private readonly NumberCheck _check;

        public NumberField(string label, double value, string unit = "", double step = 0.5, int decimals = 2)
        {
            Unit = unit;
            Step = step;
            Decimals = decimals;
            _value = value;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            Margin = new Thickness(0, 0, 0, 4);
            _label.Text = label;
            _labelText = label;
            _label.FontSize = 12;
            _label.Foreground = (Brush)Application.Current.FindResource("B.TextSecondary");
            _label.VerticalAlignment = VerticalAlignment.Center;
            _label.Cursor = Cursors.SizeWE;
            _label.Background = Brushes.Transparent;
            _label.TextTrimming = TextTrimming.CharacterEllipsis;
            _label.ToolTip = null;
            _box.FontFamily = (FontFamily)Application.Current.FindResource("F.Mono");
            _box.FontSize = 12;
            _box.Padding = new Thickness(6, 2, 6, 2);
            _box.MinHeight = 24;
            SetColumn(_box, 1);
            Children.Add(_label);
            Children.Add(_box);
            _check = NumberCheck.Attach(_box, unit, ReadTyped);
            Show();
            if (IsLength)
            {
                // [units] shown in the chosen unit, and again when it changes
                EventHandler follow = (_, _) => Show();
                Loaded += (_, _) => RobotWin.Studio.Shell.LengthUnits.Changed += follow;
                Unloaded += (_, _) => RobotWin.Studio.Shell.LengthUnits.Changed -= follow;
            }
            _box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    CommitText();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    Show();
                    Keyboard.ClearFocus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Up || e.Key == Key.Down)
                {
                    SetValue(_value + (e.Key == Key.Up ? Step : -Step), true);
                    e.Handled = true;
                }
            };
            _box.LostKeyboardFocus += (_, _) =>
            {
                Leaving = true;
                try { CommitText(); }
                finally { Leaving = false; }
            };
            _box.GotKeyboardFocus += (_, _) =>
            {
                // A bound value is edited as its formula.
                if (_formula != null && FormulaCommitted != null) _box.Text = "=" + _formula;
                _box.SelectAll();   // [bag-secim] what is typed next takes the value's place
            };
            _box.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (_box.IsKeyboardFocusWithin) return;   // a second click puts the caret
                _box.Focus();
                e.Handled = true;
            };
            _box.TextChanged += (_, _) =>
            {
                if (Typed != null && _box.IsKeyboardFocused && ReadTyped(_box.Text) is { Ok: true } r) Typed(r.Value);
            };
            _label.MouseLeftButtonDown += (_, e) =>
            {
                _drag = e.GetPosition(this);
                _dragStart = _value;
                _scrubbing = false;
                _label.CaptureMouse();
                e.Handled = true;
            };
            _label.MouseMove += (_, e) =>
            {
                if (_drag == null || e.LeftButton != MouseButtonState.Pressed) return;
                double dx = e.GetPosition(this).X - _drag.Value.X;
                if (!_scrubbing && Math.Abs(dx) < 3) return;
                if (!_scrubbing)
                {
                    _scrubbing = true;
                    ScrubStarted?.Invoke();
                }

                double k = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.1 : 1;
                double v = _dragStart + dx * Step * 0.2 * k;
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) v = Math.Round(v / Step) * Step;
                SetValue(v, false);
            };
            _label.MouseLeftButtonUp += (_, _) =>
            {
                if (_drag == null) return;
                _drag = null;
                _label.ReleaseMouseCapture();
                if (_scrubbing)
                {
                    _scrubbing = false;
                    ScrubEnded?.Invoke(_value);
                }
                else
                {
                    _box.Focus();
                    _box.SelectAll();
                }
            };
        }

        public string Unit { get; }

        /// <summary>[units] A length (its values in millimetres): shown in the chosen unit, typed in any.</summary>
        private bool IsLength => Unit == "mm";
        public double Step { get; set; }
        public int Decimals { get; set; }
        public double Min { get; set; } = double.NegativeInfinity;
        public double Max { get; set; } = double.PositiveInfinity;
        public bool Integer { get; set; }

        public double Value => _value;

        /// <summary>
        /// [param] The formula the value comes from ("genislik / 2"), shown in the box while it is being edited; typing
        /// "=…" binds one and typing a plain number unbinds it (<see cref="FormulaCommitted"/>, set only where a value can
        /// take a formula).
        /// </summary>
        public string? Formula
        {
            get => _formula;
            set
            {
                _formula = string.IsNullOrWhiteSpace(value) ? null : value;
                _label.Text = _formula != null ? "ƒ " + RobotWin.Studio.Shell.Lang.T(_labelText) : _labelText;
                _box.ToolTip = _formula != null ? "= " + _formula : null;
                _box.FontStyle = _formula != null ? FontStyles.Italic : FontStyles.Normal;
            }
        }

        /// <summary>[param] A formula typed ("=…"), or null when a plain number replaced the formula.</summary>
        public event Action<string?>? FormulaCommitted;

        /// <summary>Typed or stepped value (final).</summary>
        public event Action<double>? Committed;

        /// <summary>[bag-secim] The value read in the box while it is still being typed (not committed).</summary>
        public event Action<double>? Typed;

        /// <summary>Value while dragging the label.</summary>
        public event Action<double>? Scrubbed;

        public event Action? ScrubStarted;
        public event Action<double>? ScrubEnded;

        private void SetValue(double v, bool final)
        {
            v = Math.Max(Min, Math.Min(Max, v));
            if (Integer) v = Math.Round(v);
            _value = v;
            Show();
            if (final) Committed?.Invoke(v);
            else Scrubbed?.Invoke(v);
        }

        private void Show() => _check.SetQuietly(Shown());

        private string Shown() => _showUnit || ShownUnit.Length == 0 ? TextWithUnit : TextWithUnit.Substring(0, TextWithUnit.Length - ShownUnit.Length).TrimEnd();

        /// <summary>The value as the box shows it with its unit after it.</summary>
        internal string TextWithUnit => IsLength && !Integer
            ? RobotWin.Studio.Shell.LengthUnits.Format(_value, Decimals, CultureInfo.CurrentCulture)
            : Format(_value) + (Unit.Length > 0 ? " " + Unit : string.Empty);

        /// <summary>The unit read in the box: the chosen length unit for a length.</summary>
        internal string ShownUnit => IsLength && !Integer ? RobotWin.Studio.Shell.LengthUnits.Suffix.Trim() : Unit;

        private bool _showUnit = true;

        /// <summary>[b55-tek-ad] Whether the unit stands in the box; a row of axes writes it beside its name (<see cref="AxisRow"/>).</summary>
        internal bool ShowUnit
        {
            get => _showUnit;
            set
            {
                if (_showUnit == value) return;
                _showUnit = value;
                if (!_box.IsKeyboardFocused) Show();
            }
        }

        /// <summary>[k10-k14] The box's text as this field reads it (a formula being typed is not read here).</summary>
        private NumberRead ReadTyped(string text)
        {
            string raw = text.Trim();
            if (FormulaCommitted != null && raw.StartsWith("=", StringComparison.Ordinal)) return new NumberRead(NumberProblem.Empty);
            if (IsLength && !Integer)
            {
                // [units] "25.4 mm", "1 in", "2*3 cm" or a bare number in the chosen unit
                if (raw.Length == 0) return new NumberRead(NumberProblem.Empty);
                var r = NumberInput.Read(raw, string.Empty, double.NegativeInfinity, double.PositiveInfinity);
                if (r.Problem == NumberProblem.Separators || r.Problem == NumberProblem.NotFinite) return r;
                return RobotWin.Studio.Shell.LengthUnits.TryParse(raw, out double mm, s => (TryEval(s, out double x), x))
                    ? NumberInput.Check(mm, Min, Max, Integer)
                    : new NumberRead(NumberProblem.NotANumber);
            }

            return NumberInput.Read(raw, Unit, Min, Max, Integer);
        }

        private string Format(double v) => RobotWin.Studio.Shell.LengthUnits.NoMinusZero(Integer ? v.ToString("0", CultureInfo.CurrentCulture) : v.ToString("0." + new string('#', Math.Max(1, Decimals)), CultureInfo.CurrentCulture));

        /// <summary>[alan-sekme] True while a field commits because the keyboard went on to another one.</summary>
        internal static bool Leaving { get; private set; }

        private void CommitText()
        {
            string raw = _box.Text.Trim();
            if (FormulaCommitted != null && raw.StartsWith("=", StringComparison.Ordinal))
            {
                string formula = raw.Substring(1).Trim();
                if (formula.Length > 0 && formula != _formula) FormulaCommitted(formula);
                else Show();
                return;
            }

            if (raw == Shown().Trim()) return;   // nothing typed: the value stays as it is
            var r = ReadTyped(raw);
            if (!r.Ok)
            {
                // [k10-k14] refused, with the reason under the box; the value stays
                Show();
                _check.Refused(r, raw);
                return;
            }

            _check.Hide();
            if (_formula != null && FormulaCommitted != null)
            {
                // A plain number in place of the formula: the formula goes, the number stays.
                FormulaCommitted(null);
                SetValue(r.Value, true);
                return;
            }

            if (Math.Abs(r.Value - _value) > 1e-12) SetValue(r.Value, true);
            else Show();
        }

        /// <summary>Numbers and arithmetic ("20*2", "100/3", "2,5", "sqrt(2)*10"), finite only: <see cref="NumberInput"/>.</summary>
        internal static bool TryEval(string text, out double value)
        {
            var r = NumberInput.Read(text);
            value = r.Ok ? r.Value : 0;
            return r.Ok;
        }
    }

    /// <summary>Themed dialog with a few numeric fields (array counts, offsets, distances …).</summary>
    public static class ParamDialog
    {
        public static double[]? Show(Window? owner, string title, string message, params (string Label, double Value)[] fields)
        {
            double[]? result = null;
            var window = new Window
            {
                Owner = owner,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false
            };
            var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 18), Width = 340 };
            panel.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("Text.Title"), FontSize = 17 });
            if (!string.IsNullOrEmpty(message))
                panel.Children.Add(new TextBlock { Text = message, Style = (Style)Application.Current.FindResource("Text.Body"), Margin = new Thickness(0, 6, 0, 12) });
            var boxes = new List<TextBox>();
            var checks = new List<NumberCheck>();
            foreach (var (label, value) in fields)
            {
                var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                row.Children.Add(new TextBlock { Text = label, Foreground = (Brush)Application.Current.FindResource("B.TextSecondary"), VerticalAlignment = VerticalAlignment.Center });
                var box = new TextBox { Text = value.ToString(CultureInfo.CurrentCulture), FontFamily = (FontFamily)Application.Current.FindResource("F.Mono"), Padding = new Thickness(6, 3, 6, 3) };
                Grid.SetColumn(box, 1);
                row.Children.Add(box);
                panel.Children.Add(row);
                boxes.Add(box);
                checks.Add(NumberCheck.Attach(box));
            }

            var ok = new Button { Content = "Uygula", MinWidth = 90, IsDefault = true, Style = (Style)Application.Current.FindResource("Btn.Primary") };
            ok.Click += (_, _) =>
            {
                var vals = new double[boxes.Count];
                for (int i = 0; i < boxes.Count; i++)
                {
                    var r = checks[i].Take();
                    if (!r.Ok)
                    {
                        boxes[i].Focus();
                        boxes[i].SelectAll();
                        return;
                    }

                    vals[i] = r.Value;
                }

                result = vals;
                window.Close();
            };
            panel.Children.Add(Shell.ButtonRow.Of(new Thickness(0, 18, 0, 0), ok, Shell.ButtonRow.Cancel(window.Close)));
            var card = new Border
            {
                Margin = new Thickness(20),
                Background = (Brush)Application.Current.FindResource("B.Overlay"),
                BorderBrush = (Brush)Application.Current.FindResource("B.BorderStrong"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Child = panel
            };
            card.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) window.DragMove();
            };
            window.Content = card;
            window.Loaded += (_, _) =>
            {
                if (boxes.Count > 0)
                {
                    boxes[0].Focus();
                    boxes[0].SelectAll();
                }
            };
            window.ShowDialog();
            return result;
        }
    }
}
