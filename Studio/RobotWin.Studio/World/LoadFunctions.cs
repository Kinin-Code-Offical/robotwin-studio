using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk.Expressions;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [yuk-formul] A box a function of the time is written in: what cannot be read is said under it as it is typed, its menu puts a
    /// variable, a function or a ready shape where the caret is. A plain number is a function too.
    /// </summary>
    internal sealed class FunctionBox : StackPanel
    {
        private readonly TextBox _box;
        private readonly TextBlock _wrong;
        private readonly Action _take;
        private readonly IReadOnlyList<LoadSeries>? _series;
        private string _was;

        /// <summary>[yuk-dizi] Asks for a file and reads its columns as series for this box; null: the menu does not offer it.</summary>
        public Action? FromFile { get; set; }

        /// <summary>The text as it is typed (it may not be readable yet).</summary>
        public Action? Typing { get; set; }

        public FunctionBox(string label, string text, IReadOnlyList<(string Name, string Text)> ready, bool mayBeEmpty, Action<string> take, IReadOnlyList<LoadSeries>? series = null)
        {
            _series = series;
            _was = text;
            Margin = new Thickness(0, 0, 0, 8);
            var caption = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 3) };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            Children.Add(caption);
            var row = new DockPanel();
            var menu = new Button { Width = 26, Height = 26, Margin = new Thickness(4, 0, 0, 0), Focusable = false, ToolTip = Lang.T("Fonksiyon ekle"), Content = new Icon { Size = 15 } };
            ((Icon)menu.Content).SetResourceReference(Icon.DataProperty, "I.Function");
            menu.SetResourceReference(StyleProperty, "Btn.Icon");
            menu.Click += (_, _) => OpenMenu(menu, ready);
            DockPanel.SetDock(menu, Dock.Right);
            row.Children.Add(menu);
            _box = new TextBox { Text = text, MaxLength = 2000 };
            _box.SetResourceReference(Control.FontFamilyProperty, "F.Mono");
            System.Windows.Automation.AutomationProperties.SetName(_box, Shell.Lang.T(label));
            row.Children.Add(_box);
            Children.Add(row);
            _wrong = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), Visibility = Visibility.Collapsed };
            _wrong.SetResourceReference(TextBlock.ForegroundProperty, "B.Danger");
            Children.Add(_wrong);

            _box.TextChanged += (_, _) =>
            {
                Say();
                Typing?.Invoke();
            };
            void Take()
            {
                string now = Clean(_box.Text);
                if (now == Clean(_was) || (now.Length == 0 && !mayBeEmpty) || now.Length > 0 && TimedLoad.FunctionProblem(now, _series) != null) return;
                _was = _box.Text;
                take(now);
            }

            _take = Take;
            // a number is typed over, as in every number box: the first click takes the whole of it; in a function the click is where one
            // writes on, and a triple click takes it all
            _box.PreviewMouseLeftButtonDown += (_, e) =>
            {
                bool number = double.TryParse(Clean(_box.Text), NumberStyles.Float, CultureInfo.InvariantCulture, out double _);
                if (e.ClickCount < 3 && (_box.IsKeyboardFocusWithin || !number)) return;
                _box.Focus();
                _box.SelectAll();
                e.Handled = true;
            };
            _box.GotKeyboardFocus += (_, _) =>
            {
                if (Mouse.LeftButton != MouseButtonState.Pressed) _box.SelectAll();   // by Tab
            };
            _box.LostKeyboardFocus += (_, _) => Take();
            _box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Take();
                else if (e.Key == Key.Escape) _box.Text = _was;
                else return;
                e.Handled = true;
            };
        }

        /// <summary>The function in the box as it is now; null when it cannot be read.</summary>
        public string? Now => Clean(_box.Text) is { Length: > 0 } f && TimedLoad.FunctionProblem(f, _series) == null ? f : null;

        public bool Empty => string.IsNullOrWhiteSpace(_box.Text);

        private void Say()
        {
            string f = Clean(_box.Text);
            var wrong = f.Length == 0 ? null : TimedLoad.FunctionProblem(f, _series);
            _wrong.Text = wrong is { } w ? Lang.T(w.Turkish) : string.Empty;
            _wrong.Visibility = wrong == null ? Visibility.Collapsed : Visibility.Visible;
            if (wrong == null) _box.ClearValue(Control.BorderBrushProperty);
            else _box.SetResourceReference(Control.BorderBrushProperty, "B.Danger");
        }

        /// <summary>A function as people write it, in the language's own signs: "0,5·t²" is 0.5*t^2. A comma with a space after it parts two values.</summary>
        public static string Clean(string text) => TimedLoad.CleanFunction(Regex.Replace(text, @"(?<=\d),(?=\d)", "."));

        /// <summary>What a load's function or number reads in a box: its function as written, or the number in the language's way.</summary>
        public static string Shown(string? function, double number) =>
            function != null && !double.TryParse(function, NumberStyles.Float, CultureInfo.InvariantCulture, out number) ? function : number.ToString("0.######", CultureInfo.CurrentCulture);

        private void Put(string text, bool call)
        {
            int at = _box.SelectionStart;
            _box.Focus();
            string chosen = _box.SelectedText, put = call ? text + "(" + chosen + ")" : text;
            _box.SelectedText = put;
            _box.SelectionLength = 0;
            _box.SelectionStart = at + (call && chosen.Length == 0 ? put.Length - 1 : put.Length);
        }

        private void OpenMenu(Button from, IReadOnlyList<(string Name, string Text)> ready)
        {
            var m = new ContextMenu { PlacementTarget = from, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            MenuItem Item(string header, string side, Action act)
            {
                var i = new MenuItem { Header = header, InputGestureText = side };
                Lang.SetKeep(i, true);
                i.Click += (_, _) => act();
                return i;
            }

            foreach (var (name, text) in ready)
                m.Items.Add(Item(Lang.T(name), text, () =>
                {
                    _box.Text = text;
                    _box.Focus();
                    _box.SelectAll();
                    _take();
                }));
            foreach (var s in _series ?? Array.Empty<LoadSeries>()) m.Items.Add(Item(s.Name + "(t)", s.File ?? string.Empty, () => Put(s.Name + "(t)", false)));
            if (FromFile != null) m.Items.Add(Item(Lang.T("Dosyadan…"), "CSV", FromFile));
            if (m.Items.Count > 0) m.Items.Add(new Separator());
            foreach (var (v, what) in new[]
                     {
                         ("t", "Yükün başlamasından beri (s)"), ("T", "Yükün süresi (s)"), ("time", "Koşunun saati (s)"), ("x", "Yeri (m)"), ("y", "Yeri (m)"), ("z", "Yeri (m)"),
                         ("vx", "Hızı (m/s)"), ("vy", "Hızı (m/s)"), ("vz", "Hızı (m/s)"), ("pi", "3.14159…")
                     })
                m.Items.Add(Item(v, Lang.T(what), () => Put(v, false)));
            m.Items.Add(new Separator());
            var all = new MenuItem { Header = Lang.T("Fonksiyonlar") };
            foreach (var (name, signature, what) in ExpressionProgram.Functions) all.Items.Add(Item(signature, Lang.T(what), () => Put(name, true)));
            m.Items.Add(all);
            m.IsOpen = true;
        }
    }

    /// <summary>[yuk-formul] What a load gives over its time, as its functions are typed: its size, and its three parts where its direction changes.</summary>
    internal sealed class LoadCurve : FrameworkElement
    {
        private TimedLoad? _load;

        public LoadCurve() => Height = 92;

        /// <summary>The unit it is in; null: the load's kind's own.</summary>
        public string? Unit { get; set; }

        public TimedLoad? Load
        {
            get => _load;
            set
            {
                _load = value;
                Visibility = value == null || value.Problem() != null || value.FollowsThePart ? Visibility.Collapsed : Visibility.Visible;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (_load is not { } l || w < 40 || l.Problem() != null || l.FollowsThePart) return;
            Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
            var line = new Pen(Res("B.Border"), 1);
            dc.DrawRoundedRectangle(Res("B.Base"), line, new Rect(0.5, 0.5, w - 1, h - 1), 4, 4);
            int n = (int)Math.Max(60, Math.Min(600, w));
            var values = new Vec3[n + 1];
            var sizes = new double[n + 1];
            double most = 0, least = 0;
            for (int i = 0; i <= n; i++)
            {
                double t = l.Duration * Math.Min(i + 1e-6, n - 1e-6) / n;
                values[i] = l.VectorAt(t);
                sizes[i] = l.SignedAt(t);
                foreach (double v in l.Turning && !l.OfJoint ? new[] { values[i].X, values[i].Y, values[i].Z, sizes[i] } : new[] { sizes[i] })
                {
                    most = Math.Max(most, v);
                    least = Math.Min(least, v);
                }
            }

            if (!(most > least)) return;
            const double pad = 8;
            double X(int i) => pad + (w - 2 * pad) * i / n;
            double Y(double v) => pad + (h - 2 * pad) * (most - v) / (most - least);
            dc.DrawLine(line, new Point(pad, Y(0)), new Point(w - pad, Y(0)));
            void Draw(Func<int, double> of, string brush, double wide)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(X(0), Y(of(0))), false, false);
                    for (int i = 1; i <= n; i++) c.LineTo(new Point(X(i), Y(of(i))), true, true);
                }

                g.Freeze();
                dc.DrawGeometry(null, new Pen(Res(brush), wide) { LineJoin = PenLineJoin.Round }, g);
            }

            if (l.Turning && !l.OfJoint)
            {
                Draw(i => values[i].X, "B.Danger", 1.2);
                Draw(i => values[i].Y, "B.Success", 1.2);
                Draw(i => values[i].Z, "B.Info", 1.2);
            }

            Draw(i => sizes[i], "B.Text", 1.6);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            void Text(string s, double x, double y, bool right)
            {
                var f = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10.5, Res("B.TextSecondary"), dpi);
                var at = new Point(right ? x - f.Width : x, y);
                dc.DrawRectangle(Res("B.Base"), null, new Rect(at.X - 2, at.Y, f.Width + 4, f.Height));
                dc.DrawText(f, at);
            }

            string N(double v) => v.ToString(Math.Abs(v) >= 100 ? "0" : Math.Abs(v) >= 10 ? "0.#" : "0.###", CultureInfo.CurrentCulture);
            string unit = " " + (Unit ?? TimedLoad.UnitOf(l.Kind));
            Text(N(most) + unit, 6, 3, false);
            if (least < 0) Text(N(least) + unit, 6, h - 17, false);
            Text(N(l.Duration) + " s", w - 6, h - 17, true);
        }
    }
}
