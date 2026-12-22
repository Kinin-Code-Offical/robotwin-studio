using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using RobotTwin.CoreSim.Pcb;

namespace RobotWin.Studio.Pcb
{
    /// <summary>[secim-cubugu] What the bar beside the selection needs from the board (Shell/SelectionBar.cs, Pages/PcbPage.SelectionBar.cs).</summary>
    public sealed partial class BoardCanvas
    {
        /// <summary>The board was drawn: where the selection stands on it now, or null while the bar would be in the way.</summary>
        public event Action<Rect?>? Drawn;

        private Rect? SelectionOnScreen()
        {
            if (_sel.Count == 0 || _tool != PcbTool.Select || _moving || _drag is not (DragKind.None or DragKind.RightPan)) return null;
            return SelectionExtent() is { } e ? new Rect(S(e.X0, e.Y0), S(e.X1, e.Y1)) : null;
        }

        /// <summary>The right-click menu of what is picked, opened from the bar's … button.</summary>
        public void OpenSelectionMenu(UIElement from)
        {
            if (_sel.Count == 0) return;
            var (x, y) = _selected switch
            {
                BoardComponent c => (c.X, c.Y),
                Via v => (v.X, v.Y),
                _ => SelectionExtent() is { } e ? ((e.X0 + e.X1) / 2, (e.Y0 + e.Y1) / 2) : _cursor
            };
            ShowContextMenu(x, y, from);
        }

        /// <summary>What is picked, by kind, for the bar's buttons.</summary>
        public IReadOnlyList<object> Picked => _sel;

        /// <summary>The picked track's or via's net highlighted; again: not any more.</summary>
        public void HighlightSelectedNet()
        {
            string? net = _sel.Select(o => o switch { Track t => t.Net, Via v => v.Net, Zone z => z.Net, _ => null }).FirstOrDefault(n => !string.IsNullOrEmpty(n));
            if (net != null) SetHighlight(string.Equals(HighlightNet, net, StringComparison.OrdinalIgnoreCase) ? null : net);
        }
    }
}
