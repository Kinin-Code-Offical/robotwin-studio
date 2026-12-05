using System.Windows;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [dock] The part editor's panels as the other pages': the library on the left, the parts and their properties on
    /// the right; each moves to the other side or the bottom, minimizes to a strip, tears off into its own window or hides
    /// (Shell/DockManager.cs), and the layout is kept. Blender's N minimizes the right side and brings it back, T hides the
    /// tool strip, Ctrl+Space (the workspace) hides everything round the view.
    /// </summary>
    public partial class ModelPage
    {
        private DockManager? _dock;

        /// <summary>[workspaces] The page's panels (a workspace saves and restores their layout).</summary>
        public DockManager? Panels => _dock;

        private void InitDock()
        {
            _dock = new DockManager("model", this, PageRoot, ContentGrid, 0, 4, DockTabs, DockHost, BottomArea, DockRow, DockLineRow);
            _dock.Add(new DockItem("library", "Kütüphane", LibraryPane, DockPlace.Left));
            _dock.Add(new DockItem("outliner", "Parçalar", OutlinerPane, DockPlace.Right));
            _dock.Add(new DockItem("properties", "Özellikler", PropsPane, DockPlace.Right));
            _dock.Add(new DockItem("history", "Geçmiş", HistoryPane(), DockPlace.Right));   // [ui-cad-gecmis] Pages/ModelPage.HistoryPanel.cs
            _dock.Add(new DockItem("study", "Dayanım analizi", StudyPane(), DockPlace.Left));   // [part-study] static, frequency response, transient (d5-6)
            _dock.Start();
            _dock.SetVisible("study", false);   // opened by its toolbar button
            // [model-kutuphane] the page opens on the view: what the library adds is in the Add panel (+, Shift+A); the
            // Library panel stays for whoever opens it again. Once, for a layout kept from before too.
            if (!FoldingStack.IsFolded("model:library-in-add"))
            {
                _dock.SetVisible("library", false);
                FoldingStack.SetFolded("model:library-in-add", true);
            }
        }

        private void ToggleSidePane()
        {
            if (_dock == null) return;
            bool shown = !_dock.IsMinimized(DockPlace.Right);
            _dock.Minimize(DockPlace.Right, shown);
            _ed.Status(Lang.T(shown ? "Yan panel gizli (N)" : "Yan panel açık (N)"));
        }
    }
}
