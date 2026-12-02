using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [men-ortak] One order for every right-click menu of the app, whichever page made it: what is particular to the
    /// thing clicked first, as the page put it; then the common editing commands in one block and one order (cut, copy,
    /// paste, duplicate, rename, delete), each with its shortcut from one table; then the rest ("Diğer"). Before, each of
    /// the 32 menus had its own order and some lacked their shortcuts.
    /// </summary>
    public static class MenuOrder
    {
        /// <summary>The common editing commands in their order, with the one shortcut each has everywhere.</summary>
        public static readonly IReadOnlyList<(string Header, string Keys)> Common = new[]
        {
            ("Kes", "Ctrl+X"), ("Kopyala", "Ctrl+C"), ("Yapıştır", "Ctrl+V"), ("Çoğalt", "Ctrl+D"), ("Yeniden adlandır", "F2"), ("Sil", "Del"),
        };

        public static void RegisterEverywhere() =>
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(OnOpened));

        private static void OnOpened(object sender, RoutedEventArgs e)
        {
            if (sender is ContextMenu menu && ReferenceEquals(e.OriginalSource, menu)) Arrange(menu);
        }

        /// <summary>Puts a menu's common commands together in their order (after its own items), with their shortcuts.</summary>
        public static void Arrange(ItemsControl menu)
        {
            if (menu.ItemsSource != null) return;   // a bound menu is its source's
            MenuCustom.Restore(menu);   // [men-ozel] the hidden ones back in place, the edit row out, before arranging again
            CommonBlock(menu);
            MenuCustom.Apply(menu);   // [men-ozel] pinned first, hidden under "Gizlenenler", "Menüyü düzenle…" last
        }

        private static void CommonBlock(ItemsControl menu)
        {
            var items = menu.Items.Cast<object>().ToList();
            var common = new List<(int Rank, MenuItem Item)>();
            foreach (var it in items.OfType<MenuItem>())
            {
                int rank = RankOf(HeaderOf(it));
                if (rank < 0) continue;
                common.Add((rank, it));
                if (string.IsNullOrEmpty(it.InputGestureText)) it.InputGestureText = Common[rank].Keys;
            }

            if (common.Count < 2) return;   // one common command alone stays where the page put it
            int first = common.Min(c => items.IndexOf(c.Item));
            var rest = items.Where(x => !common.Any(c => ReferenceEquals(c.Item, x))).ToList();
            // the page's own items before the first common one stay first; the block follows them; the others after
            int before = items.Take(first).Count(x => !common.Any(c => ReferenceEquals(c.Item, x)));
            var arranged = rest.Take(before).ToList();
            if (arranged.Count > 0 && arranged[arranged.Count - 1] is not Separator) arranged.Add(new Separator());
            arranged.AddRange(common.OrderBy(c => c.Rank).Select(c => (object)c.Item));
            var after = rest.Skip(before).ToList();
            if (after.Count > 0 && after[0] is not Separator) arranged.Add(new Separator());
            arranged.AddRange(after);
            // no two separators in a row, none at the ends
            var clean = new List<object>();
            foreach (var x in arranged)
            {
                if (x is Separator && (clean.Count == 0 || clean[clean.Count - 1] is Separator)) continue;
                clean.Add(x);
            }

            while (clean.Count > 0 && clean[clean.Count - 1] is Separator) clean.RemoveAt(clean.Count - 1);
            if (clean.SequenceEqual(items)) return;
            menu.Items.Clear();
            foreach (var x in clean) menu.Items.Add(x);
        }

        private static int RankOf(string header)
        {
            for (int i = 0; i < Common.Count; i++)
                if (string.Equals(header, Common[i].Header, StringComparison.CurrentCultureIgnoreCase)
                    || string.Equals(header, Lang.T(Common[i].Header), StringComparison.CurrentCultureIgnoreCase))
                    return i;
            return -1;
        }

        internal static string HeaderOf(MenuItem it) => (it.Header as string ?? (it.Header as TextBlock)?.Text ?? string.Empty).Replace("_", string.Empty).Trim();
    }
}
