using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b50-kucuk-duzenleyiciler] The common editing commands of a window that has a drawing of its own (a ladder, a node
    /// graph, a panel, a footprint, a sketch), given once: the right-click menu in <see cref="MenuOrder"/>'s order and the
    /// keys the main pages have (Ctrl+X, C, V, D, A, Delete, the menu key). The editor says what each does and what is
    /// particular to what is picked.
    /// </summary>
    internal sealed class EditCommands
    {
        /// <summary>Whether something is picked.</summary>
        public Func<bool> Any { get; set; } = () => false;

        public Action? Copy { get; set; }

        /// <summary>Pastes where the menu was opened, or at the pointer.</summary>
        public Action? Paste { get; set; }

        public Func<bool>? CanPaste { get; set; }

        public Action? Duplicate { get; set; }

        public Func<bool>? CanDuplicate { get; set; }

        public Action? Delete { get; set; }

        public Action? SelectAll { get; set; }

        /// <summary>The items particular to what is picked (or to the empty place), put before the common ones.</summary>
        public Action<ContextMenu>? Own { get; set; }

        /// <summary>The menu for what is picked now.</summary>
        public ContextMenu Menu()
        {
            var m = new ContextMenu();
            Own?.Invoke(m);
            if (m.Items.Count > 0) m.Items.Add(new Separator());
            if (Any())
            {
                if (Copy != null && Delete != null) m.Items.Add(Item("Kes", Cut, "Ctrl+X"));
                if (Copy != null) m.Items.Add(Item("Kopyala", Copy, "Ctrl+C"));
            }

            if (Paste != null) m.Items.Add(Item("Yapıştır", Paste, "Ctrl+V", CanPaste?.Invoke() ?? true));
            if (Any())
            {
                if (Duplicate != null) m.Items.Add(Item("Çoğalt", Duplicate, "Ctrl+D", CanDuplicate?.Invoke() ?? true));
                if (Delete != null) m.Items.Add(Item("Sil", Delete, "Del"));
            }

            if (SelectAll != null)
            {
                m.Items.Add(new Separator());
                m.Items.Add(Item("Hepsini seç", SelectAll, "Ctrl+A"));
            }

            return m;
        }

        public void Open(UIElement over, bool atPointer = true)
        {
            var m = Menu();
            m.PlacementTarget = over;
            m.Placement = atPointer ? PlacementMode.MousePoint : PlacementMode.Center;
            m.IsOpen = true;
        }

        private void Cut()
        {
            Copy!();
            Delete!();
        }

        public static MenuItem Item(string text, Action act, string? keys = null, bool on = true)
        {
            var i = new MenuItem { Header = Lang.T(text), InputGestureText = keys ?? string.Empty, IsEnabled = on };
            i.Click += (_, _) => act();
            return i;
        }

        /// <summary>Whether the keys belong to a box being typed in.</summary>
        public static bool Typing => Keyboard.FocusedElement is TextBoxBase or PasswordBox or ComboBox { IsEditable: true };

        /// <summary>One of the common keys: done and handled. A box being typed in keeps its own.</summary>
        public void OnKey(UIElement over, KeyEventArgs e)
        {
            if (e.Handled || Typing) return;
            if (e.Key == Key.Apps || (e.Key == Key.System && e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                Open(over, over.IsMouseOver);
                e.Handled = true;
                return;
            }

            e.Handled = Press(e.Key, Keyboard.Modifiers);
        }

        /// <summary>What a key does here; false when it is none of these or there is nothing to do it on.</summary>
        public bool Press(Key key, ModifierKeys held)
        {
            if (held == ModifierKeys.None && key == Key.Delete && Delete != null && Any())
            {
                Delete();
                return true;
            }

            if (held != ModifierKeys.Control) return false;
            switch (key)
            {
                case Key.X when Copy != null && Delete != null && Any():
                    Cut();
                    return true;
                case Key.C when Copy != null && Any():
                    Copy();
                    return true;
                case Key.V when Paste != null && (CanPaste?.Invoke() ?? true):
                    Paste();
                    return true;
                case Key.D when Duplicate != null && Any() && (CanDuplicate?.Invoke() ?? true):
                    Duplicate();
                    return true;
                case Key.A when SelectAll != null:
                    SelectAll();
                    return true;
                default:
                    return false;
            }
        }
    }
}
