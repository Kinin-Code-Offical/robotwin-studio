using System.Collections.Generic;
using System.Linq;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [men-bos] The World's Add menu as a search: Shift+A, or a right-click on empty room in the view, lists the bodies, an
    /// empty, every ready part of the library by its category, and a robot, a board or a model from a file; typing narrows
    /// it word by word (Shell/SearchMenu.cs), Enter adds the first.
    /// </summary>
    public partial class WorldPage
    {
        private void ShowAddSearch()
        {
            if (ShowAddSearch(string.Empty) is { } menu) menu.Closed += (_, _) => Dispatcher.BeginInvoke(new System.Action(() => Scene.AddAt = null), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>[men-bos] --snapshot --fault add-search: the Add menu with "motor" typed, as the picture.</summary>
        public void SnapshotAddSearch()
        {
            if (ShowAddSearch("motor") is { } popup) App.SnapshotTarget = popup.Child as System.Windows.FrameworkElement;
        }

        private System.Windows.Controls.Primitives.Popup? ShowAddSearch(string typed)
        {
            if (Scene.ReadOnly) return null;
            var entries = new List<PaletteCommand>
            {
                new PaletteCommand("Oluştur › Gövde", "Kutu", () => AddBody("box", 0.05, 0.05, 0.05)) { Keywords = "box cube" },
                new PaletteCommand("Oluştur › Gövde", "Plaka", () => AddBody("box", 0.10, 0.08, 0.004)) { Keywords = "plate şase chassis" },
                new PaletteCommand("Oluştur › Gövde", "Silindir", () => AddBody("cylinder", 0.04, 0.04, 0.06)) { Keywords = "cylinder" },
                new PaletteCommand("Oluştur › Gövde", "Küre", () => AddBody("sphere", 0.04, 0.04, 0.04)) { Keywords = "sphere ball bilye" },
                new PaletteCommand("Oluştur", "Boş nesne", CreateEmpty) { Keywords = "empty group grup" },
            };
            // [montaj-ortami] an assembly takes the library's parts; a world takes assemblies (its parts are put together in one)
            if (World?.IsAssembly == true)
            {
                foreach (var preset in Lib.Presets.OrderBy(x => x.Category).ThenBy(x => x.Name))
                {
                    string id = preset.Id;
                    entries.Add(new PaletteCommand("Oluştur › Parça › " + preset.Category, preset.Name, () => AddComponent(id), null, preset.Description) { Keywords = preset.Id });
                }
            }
            else
            {
                foreach (var (title, path) in _main.ProjectAssemblies())
                {
                    string file = path;
                    entries.Add(new PaletteCommand("Ekle › Montaj", title, () => _main.AddFileTo(W.ActiveDocument, file, null)) { Keywords = "montaj assembly" });
                }

                entries.Add(new PaletteCommand("Ekle", "Dosyadan montaj ekle…", AddAssemblyFromFile) { Keywords = "robot montaj assembly" });
            }

            entries.AddRange(FloorEntries());   // [sonsuz-taban] Pages/WorldPage.Floor.cs
            entries.Add(new PaletteCommand("Ekle", "3D model içe aktar", ImportModel) { Keywords = "stl step obj model urdf" });
            return SearchMenu.Show(Scene, entries, typed, "Ekle");
        }
    }
}
