using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Design;
using System.Windows.Input;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// A part card's right-click menu: what its detail panel's buttons do (put it in the circuit, a new part from it, open it in
    /// the part creator; a user part's export too), with the card picked as a left click picks it.
    /// </summary>
    public partial class LibraryPage
    {
        private void OnPartMenu(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (ItemsControl.ContainerFromElement(PartGrid, e.OriginalSource as DependencyObject) is not ListBoxItem { DataContext: PartPreset preset }) return;
            PartGrid.SelectedItem = preset;
            bool user = UserLibrary.PartIds.Contains(preset.Id);
            var menu = new ContextMenu { PlacementTarget = PartGrid };
            MenuItem Item(string header, System.Action act)
            {
                var m = new MenuItem { Header = Lang.T(header) };
                m.Click += (_, _) => act();
                return m;
            }

            menu.Items.Add(Item("Devreye ekle", () => _shell.PlacePart(preset.Id)));
            menu.Items.Add(Item("Bundan yeni parça", () => ShowEditor(preset)));
            menu.Items.Add(Item(user ? "Düzenle" : "Oluşturucuda aç", () =>
            {
                if (user && LoadUserPart(preset) is { } part) OpenCreator(part, null);
                else OpenCreator(null, preset);
            }));
            if (user)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(Item("Dışa aktar", () => ExportPart(preset)));
            }

            menu.IsOpen = true;
        }
    }
}
