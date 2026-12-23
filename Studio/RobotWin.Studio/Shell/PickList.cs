using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b63-klavye] A search box over a list to pick from, by keyboard: Down goes from the box into the list and Up from its first row
    /// back, Enter picks the row (from the box: the one marked, else the first found).
    /// </summary>
    internal static class PickList
    {
        public static void Attach(TextBox search, ListBox list, Action pick)
        {
            search.PreviewKeyDown += (_, e) =>
            {
                if (list.Items.Count == 0 || e.Key is not (Key.Down or Key.Enter)) return;
                if (list.SelectedIndex < 0) list.SelectedIndex = 0;
                if (e.Key == Key.Enter) pick();
                else Focus(list);
                e.Handled = true;
            };
            list.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && list.SelectedItem != null) pick();
                else if (e.Key == Key.Up && list.SelectedIndex <= 0) search.Focus();
                else return;
                e.Handled = true;
            };
        }

        private static void Focus(ListBox list)
        {
            list.ScrollIntoView(list.SelectedItem);
            list.UpdateLayout();
            if (list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) is UIElement row) row.Focus();
            else list.Focus();
        }
    }
}
