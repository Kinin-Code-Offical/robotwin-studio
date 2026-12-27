using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using RobotTwin.CoreSim.Design;

namespace RobotWin.Studio.Theme
{
    /// <summary>
    /// [k10-k14] The note under a number box: while a value is typed, how it reads ("= 1 mΩ", "= 25.4 mm") or why it
    /// cannot be taken ("'abc' bir sayı olarak okunamadı"), with the box's border in the warning colour; after a refused
    /// value the box shows its value again and the note says why for a few seconds. Every number box of the app goes
    /// through <see cref="NumberInput"/> and this note, so no field takes a value silently.
    /// </summary>
    public sealed class NumberCheck
    {
        private readonly TextBox _box;
        private readonly Func<string, NumberRead> _read;
        private readonly string _unit;
        private readonly Func<string, (string Note, bool Ok)>? _say;   // [tolerans-zinciri] a box that takes words besides numbers
        private readonly Popup _popup;
        private readonly TextBlock _text;
        private readonly DispatcherTimer _timer;
        private bool _quiet;

        private NumberCheck(TextBox box, string unit, Func<string, NumberRead> read, Func<string, (string Note, bool Ok)>? say = null)
        {
            _box = box;
            _say = say;
            _unit = unit.Trim();
            _read = read;
            _text = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 280 };
            var card = new Border
            {
                Padding = new Thickness(8, 3, 8, 4),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Child = _text
            };
            card.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            _popup = new Popup
            {
                PlacementTarget = box,
                Placement = PlacementMode.Bottom,
                VerticalOffset = 2,
                AllowsTransparency = true,
                StaysOpen = true,
                IsHitTestVisible = false,
                Focusable = false,
                Child = card
            };
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                if (!_box.IsKeyboardFocusWithin) Hide();
            };
            box.TextChanged += (_, _) =>
            {
                if (_quiet || !box.IsKeyboardFocusWithin) return;
                Live();
            };
            box.LostKeyboardFocus += (_, _) =>
            {
                if (!_timer.IsEnabled) Hide();
            };
            box.Unloaded += (_, _) => Hide();
            // A number is typed over: the first click into the box (or Tab) takes its whole value, so typing replaces it.
            // A click landed the caret anywhere: "20 mm" typed 140 read "20 mm140" (refused), typed 18 read "2018 mm".
            box.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (box.IsKeyboardFocusWithin || !box.IsEnabled) return;
                box.Focus();
                e.Handled = true;
            };
            // at once (keys typed right after the click came before a later selection: "110" read "1020"), and again after
            // the box's own handlers, before any key (a bound value is edited as its formula: the text changes on focus)
            box.GotKeyboardFocus += (_, _) =>
            {
                box.SelectAll();
                box.Dispatcher.BeginInvoke(new Action(box.SelectAll), DispatcherPriority.Send);
            };
        }

        private static readonly ConditionalWeakTable<TextBox, NumberCheck> Notes = new ConditionalWeakTable<TextBox, NumberCheck>();

        /// <summary>
        /// The box's note, made on the first call (later calls get the same note): read by <see cref="NumberInput.Read"/> in
        /// <paramref name="unit"/> within the range, whole or above zero when asked.
        /// </summary>
        public static NumberCheck Of(TextBox box, string unit = "", double min = double.NegativeInfinity, double max = double.PositiveInfinity, bool whole = false, bool positive = false)
        {
            if (Notes.TryGetValue(box, out var c)) return c;
            c = new NumberCheck(box, unit, t => Positive(NumberInput.Read(t, unit, min, max, whole), positive));
            Notes.Add(box, c);
            return c;
        }

        /// <summary>
        /// Reads a box (see <see cref="Of"/>): true with the value, or false with the reason under the box. The caller
        /// does not act on a refused value (or says it keeps the previous one).
        /// </summary>
        public static bool TryTake(TextBox box, out double value, string unit = "", double min = double.NegativeInfinity, double max = double.PositiveInfinity, bool whole = false, bool positive = false)
        {
            var r = Of(box, unit, min, max, whole, positive).Take();
            value = r.Ok ? r.Value : double.NaN;
            return r.Ok;
        }

        /// <summary>A box's value for a setting that must have one: the typed value, or <paramref name="fallback"/> with the reason under the box.</summary>
        public static double ValueOr(TextBox box, double fallback, string unit = "", double min = double.NegativeInfinity, double max = double.PositiveInfinity, bool whole = false, bool positive = false) =>
            TryTake(box, out double v, unit, min, max, whole, positive) ? v : fallback;

        private static NumberRead Positive(NumberRead r, bool positive) => positive && r.Ok && r.Value <= 0 ? new NumberRead(NumberProblem.NotPositive) : r;

        /// <summary>A note for <paramref name="box"/>; <paramref name="read"/> reads its text as the field would.</summary>
        public static NumberCheck Attach(TextBox box, string unit, Func<string, NumberRead> read) => new NumberCheck(box, unit, read);

        /// <summary>A note for a box read by <see cref="NumberInput.Read"/> in <paramref name="unit"/> and the range.</summary>
        public static NumberCheck Attach(TextBox box, string unit = "", double min = double.NegativeInfinity, double max = double.PositiveInfinity, bool whole = false) =>
            new NumberCheck(box, unit, t => NumberInput.Read(t, unit, min, max, whole));

        /// <summary>[tolerans-zinciri] A note for a box that takes more than a number (a tolerance: H7, ±0.1): what the text reads as while it is typed, or why it cannot be taken.</summary>
        public static NumberCheck Attach(TextBox box, Func<string, (string Note, bool Ok)> say) => new NumberCheck(box, string.Empty, _ => new NumberRead(NumberProblem.Empty), say);

        /// <summary>Whether such a box's text can be taken; one that cannot is noted with its reason.</summary>
        public bool Taken()
        {
            string t = _box.Text.Trim();
            if (_say == null || t.Length == 0 || _say(t) is not { Ok: false } bad) return true;
            Note(bad.Note, true);
            _timer.Stop();
            _timer.Start();
            return false;
        }

        /// <summary>Reads the box's text; a refused value is noted (see <see cref="Refused"/>).</summary>
        public NumberRead Take()
        {
            var r = _read(_box.Text);
            if (!r.Ok) Refused(r, _box.Text);
            else if (!_box.IsKeyboardFocusWithin) Hide();
            return r;
        }

        /// <summary>Reads the box's text without a note (a box read on every keystroke: its live note already says why).</summary>
        public NumberRead Peek() => _read(_box.Text);

        /// <summary>
        /// A typed value that was not taken: the caller has put the old value back in the box (quietly: the note stays),
        /// and the note says why for a few seconds.
        /// </summary>
        public void Refused(NumberRead r, string typed)
        {
            Note(Message(r, typed, _unit), true);
            _timer.Stop();
            _timer.Start();
        }

        /// <summary>Sets the box's text without the live note reacting (the value shown again after a commit).</summary>
        public void SetQuietly(string text)
        {
            _quiet = true;
            try
            {
                _box.Text = text;
            }
            finally
            {
                _quiet = false;
            }

            _box.ClearValue(Control.BorderBrushProperty);
        }

        public void Hide()
        {
            _popup.IsOpen = false;
            _box.ClearValue(Control.BorderBrushProperty);
        }

        private void Live()
        {
            string t = _box.Text.Trim();
            if (t.Length == 0)
            {
                Hide();
                return;
            }

            if (_say != null)
            {
                var (note, ok) = _say(t);
                if (note.Length == 0) Hide();
                else Note(note, !ok);
                return;
            }

            var r = _read(t);
            if (r.Ok)
            {
                // the echo only says something when the text is not already the plain number
                string echo = NumberText.Local(NumberInput.Echo(r.Value, _unit));
                bool plain = double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double p) && p == r.Value && _unit.Length == 0;
                if (plain) Hide();
                else Note(echo, false);
            }
            else if (r.Problem != NumberProblem.Empty)
            {
                Note(Message(r, t, _unit), true);
            }
        }

        private void Note(string text, bool bad)
        {
            _text.Text = text;
            _text.SetResourceReference(TextBlock.ForegroundProperty, bad ? "B.Danger" : "B.TextSecondary");
            if (bad) _box.SetResourceReference(Control.BorderBrushProperty, "B.Danger");
            else _box.ClearValue(Control.BorderBrushProperty);
            _popup.MinWidth = Math.Min(_box.ActualWidth, 280);
            _popup.IsOpen = true;
        }

        /// <summary>Why a typed number was refused, in words.</summary>
        public static string Message(NumberRead r, string typed, string unit = "")
        {
            string u = unit.Trim();
            string Bound(double v) => NumberText.Local(NumberInput.Show(v)) + (u.Length > 0 ? (u == "°" || u == "%" ? u : " " + u) : string.Empty);
            string T(string s) => Shell.Lang.T(s);
            return r.Problem switch
            {
                NumberProblem.Empty => T("Değer boş"),
                NumberProblem.NotANumber => string.Format(CultureInfo.CurrentCulture, T("'{0}' bir sayı olarak okunamadı."), typed.Trim())
                    + (NumberInput.TakesPrefix(u) && u != "m" ? " " + T("Örnek: 4k7, 100n, 2.2M, 500m.") : string.Empty),
                NumberProblem.NotFinite => T("Sonsuz ya da tanımsız bir değer olamaz."),
                NumberProblem.TooLarge => string.Format(CultureInfo.CurrentCulture, T("Bu kadar büyük bir değer olamaz (en çok {0})."), NumberInput.Show(NumberInput.Largest)),
                NumberProblem.BelowMin => string.Format(CultureInfo.CurrentCulture, T("En az {0} olabilir."), Bound(r.Limit)),
                NumberProblem.AboveMax => string.Format(CultureInfo.CurrentCulture, T("En çok {0} olabilir."), Bound(r.Limit)),
                NumberProblem.NotWhole => T("Tam sayı olmalı."),
                NumberProblem.NotPositive => T("Sıfırdan büyük olmalı."),
                NumberProblem.Separators => T("Birden çok ondalık ayırıcı"),
                _ => string.Empty
            };
        }
    }
}
