using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RobotWin.Studio.Shell
{
    /// <summary>[k4-k5] An editor window's side of its undo history: the keys and the question on closing.</summary>
    public static class SnapshotUndoWindow
    {
        /// <summary>Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z on a window, except while a text box has the keys (it undoes its own text).</summary>
        public static void Keys<T>(this SnapshotUndo<T> history, Window window) where T : class
        {
            window.PreviewKeyDown += (_, e) =>
            {
                if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase) return;
                bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
                if (e.Key == Key.Z && !shift) history.Undo();
                else if (e.Key == Key.Y || (e.Key == Key.Z && shift)) history.Redo();
                else return;
                e.Handled = true;
            };
        }

        /// <summary>
        /// The question on closing with changes left: true when the window may close. <paramref name="keep"/> is the label of
        /// the button that keeps them ("Uygula": runs <paramref name="save"/>, which says whether it went through); without
        /// one the choice is to close without them or to go back. <paramref name="leave"/>: the button that drops them.
        /// </summary>
        public static bool MayClose<T>(this SnapshotUndo<T> history, Window window, string what, string? keep = null, Func<bool>? save = null, string leave = "Kaydetmeden kapat") where T : class
        {
            // a window made and never shown (closed with the app) has nobody to ask, and no window to ask over
            if (!history.Dirty || new System.Windows.Interop.WindowInteropHelper(window).Handle == IntPtr.Zero) return true;
            string message = string.Format(System.Globalization.CultureInfo.CurrentCulture, Lang.T("{0} değişti ve bu değişiklikler kaydedilmedi."), Lang.T(what));
            if (keep != null && save != null)
            {
                int pick = Dialog.Show(window, Lang.T("Kaydedilmemiş değişiklikler"), message, Lang.T(keep), Lang.T(leave), Lang.T("Vazgeç"));
                return pick == 0 ? save() : pick == 1;
            }

            return Dialog.Show(window, Lang.T("Kaydedilmemiş değişiklikler"), message, Lang.T(leave), Lang.T("Vazgeç")) == 0;
        }

        /// <summary>Undo and redo as two icon buttons, enabled as the history allows.</summary>
        public static StackPanel Buttons<T>(this SnapshotUndo<T> history) where T : class
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (icon, tip, redo) in new[] { ("I.Undo", "Geri al (Ctrl+Z)", false), ("I.Redo", "Yinele (Ctrl+Y)", true) })
            {
                var glyph = new Theme.Icon { Size = 16 };
                glyph.SetResourceReference(Theme.Icon.DataProperty, icon);
                glyph.SetResourceReference(Theme.Icon.ForegroundProperty, "B.TextSecondary");
                var b = new Button { Content = glyph, ToolTip = Lang.T(tip), Margin = new Thickness(0, 0, 4, 0), IsEnabled = false, Opacity = 0.4 };
                b.SetResourceReference(FrameworkElement.StyleProperty, "Btn.Icon");
                b.Click += (_, _) =>
                {
                    if (redo) history.Redo();
                    else history.Undo();
                };
                history.StateChanged += () =>
                {
                    b.IsEnabled = redo ? history.CanRedo : history.CanUndo;
                    b.Opacity = b.IsEnabled ? 1 : 0.4;   // the icon's ink does not follow the button's state
                };
                row.Children.Add(b);
            }

            return row;
        }
    }
}
