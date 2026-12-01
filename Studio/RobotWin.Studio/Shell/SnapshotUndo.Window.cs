using System;
using System.Windows;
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
        /// one the choice is to close without them or to go back.
        /// </summary>
        public static bool MayClose<T>(this SnapshotUndo<T> history, Window window, string what, string? keep = null, Func<bool>? save = null) where T : class
        {
            if (!history.Dirty) return true;
            string message = string.Format(System.Globalization.CultureInfo.CurrentCulture, Lang.T("{0} değişti ve bu değişiklikler kaydedilmedi."), Lang.T(what));
            if (keep != null && save != null)
            {
                int pick = Dialog.Show(window, Lang.T("Kaydedilmemiş değişiklikler"), message, Lang.T(keep), Lang.T("Kaydetmeden kapat"), Lang.T("Vazgeç"));
                return pick == 0 ? save() : pick == 1;
            }

            return Dialog.Show(window, Lang.T("Kaydedilmemiş değişiklikler"), message, Lang.T("Kaydetmeden kapat"), Lang.T("Vazgeç")) == 0;
        }
    }
}
