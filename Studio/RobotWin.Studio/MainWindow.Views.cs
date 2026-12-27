using System;
using System.Collections.Generic;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        // ================================================================ [gorunum-dugmeleri] a circuit's views (Shell/ViewSwitch.cs)

        private ViewSwitch[] _switches = Array.Empty<ViewSwitch>();

        private void AttachViews()
        {
            _switches = new[] { _schematic.Views, _pcb.Views, _code.Views, _world.Views };
            _schematic.Views.Attach(this, _schematic);
            _pcb.Views.Attach(this, _pcb);
            _code.Views.Attach(this, _code);
            _world.Views.Attach(this, _world);
            W.ActiveDocumentChanged += (_, _) => RefreshViews();
        }

        private void RefreshViews()
        {
            foreach (var s in _switches) s.Refresh();
        }

        /// <summary>
        /// What the bar of a page offers: the circuit's three views, with the world the circuit's board stands in, or the assembly made of it,
        /// before them. A world without a board has no circuit to look at, and offers nothing.
        /// </summary>
        internal IReadOnlyList<string> ViewsInHand(string page)
        {
            var views = new List<string>();
            var doc = W.ActiveDocument;
            if (doc.IsMontaj) views.Add("assembly");
            else if (doc.Kind == DocumentKind.World)
            {
                if (ActiveWorldBoards().Count == 0) return views;
                views.Add("world");
            }
            else if (page == "world") return views;
            else if (doc.OwnerWorld is { } owner) views.Add(owner.World?.IsAssembly == true ? "assembly" : "world");
            else if (W.MontajOf(W.DesignDocument) != null || W.DesignDocument.Package.Montaj != null) views.Add("assembly");

            views.AddRange(new[] { "schematic", "pcb", "code" });
            return views;
        }

        internal void ShowView(string page)
        {
            if (page is "world" or "assembly" && (W.ActiveDocument.Kind == DocumentKind.World ? W.ActiveDocument : W.ActiveDocument.OwnerWorld) is { } world)
            {
                W.Activate(world);
                Navigate("world");
                return;
            }

            Navigate(page);
        }
    }
}
