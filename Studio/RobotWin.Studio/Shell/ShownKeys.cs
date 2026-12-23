using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [tus-ipucu] The key a button's tooltip or a menu names is the one in use: they are written with the default keys, and
    /// the menu's and the tooltip's templates (Theme/Controls.xaml) read them through these two, which put the user's own key
    /// in its place (<see cref="Shortcuts.Shown"/>). A moved wire tool went on saying W.
    /// </summary>
    public static class ShownKeys
    {
        /// <summary>A menu row's key: its text, the row.</summary>
        public static readonly IMultiValueConverter Gesture = new Converter((text, row) => Shortcuts.Shown(PageOf(row as DependencyObject), text as string ?? string.Empty));

        /// <summary>A tooltip's content: a text on a button with its keys in brackets; anything else as it is.</summary>
        public static readonly IMultiValueConverter Tip = new Converter((content, target) =>
            content is string s && target is ButtonBase b ? Shortcuts.ShownTip(PageOf(b), s) : content);

        /// <summary>Grows when a key is changed: a menu made once reads its keys again.</summary>
        public static int Stamp { get; private set; }

        public static event EventHandler? StampChanged;

        static ShownKeys()
        {
            Shortcuts.Changed += () =>
            {
                Stamp++;
                StampChanged?.Invoke(null, EventArgs.Empty);
            };
        }

        /// <summary>The page whose keys work where <paramref name="from"/> is: the page around it, for a menu the page it was opened on.</summary>
        internal static string? PageOf(DependencyObject? from)
        {
            for (var o = from; o != null; o = Up(o))
            {
                switch (o)
                {
                    case Pages.SchematicPage: return PageShortcuts.Schematic;
                    case Pages.PcbPage: return PageShortcuts.Pcb;
                    case Pages.WorldPage: return PageShortcuts.World;
                    case Pages.CodePage: return PageShortcuts.Code;
                    case Pages.ModelPage: return PageShortcuts.Model;
                    case MainWindow main: return main.ShortcutPage;   // its own menus
                    case Window: return null;   // a window of its own knows only the window-wide keys
                }
            }

            return (Application.Current?.MainWindow as MainWindow)?.ShortcutPage;
        }

        private static DependencyObject? Up(DependencyObject o)
        {
            if (o is ContextMenu { PlacementTarget: { } target }) return target;
            if (o is MenuItem item && ItemsControl.ItemsControlFromItemContainer(item) is { } menu) return menu;
            return (o is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(o) : null) ?? LogicalTreeHelper.GetParent(o);
        }

        private sealed class Converter : IMultiValueConverter
        {
            private readonly Func<object?, object?, object?> _read;

            public Converter(Func<object?, object?, object?> read) => _read = read;

            public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
            {
                object? first = values[0] == DependencyProperty.UnsetValue ? null : values[0];
                return _read(first, values[1] == DependencyProperty.UnsetValue ? null : values[1]);
            }

            public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
        }
    }
}
