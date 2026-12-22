using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RobotTwin.CoreSim.Design;

namespace RobotWin.Studio.Editor
{
    /// <summary>[secim-cubugu] What the bar beside the selection needs from the sheet (Shell/SelectionBar.cs, Pages/SchematicPage.SelectionBar.cs).</summary>
    public sealed partial class SchematicCanvas
    {
        /// <summary>The sheet was drawn: where the selection stands on it now, or null while the bar would be in the way.</summary>
        public event Action<Rect?>? Drawn;

        private Rect? SelectionOnScreen()
        {
            if (_selection.Count == 0 || Simulating || _tool != EditorTool.Select || _placingLead != null || _floating != null || _keyMove || _moveOp != null
                || _drag is not (DragMode.None or DragMode.Pan)) return null;
            if (SchematicEditing.Bounds(_selection, Lib) is not { } b) return null;
            return new Rect(ToScreen(b.MinX, b.MinY), ToScreen(b.MaxX, b.MaxY));
        }

        /// <summary>The picked items over the view; the whole sheet when nothing is picked.</summary>
        public void FitSelection()
        {
            if (ActualWidth < 10 || ActualHeight < 10) return;
            if (_selection.Count == 0 || SchematicEditing.Bounds(_selection, Lib) is not { } b)
            {
                FitToContent();
                return;
            }

            double w = Math.Max(4, b.MaxX - b.MinX), h = Math.Max(4, b.MaxY - b.MinY);
            _scale = Math.Max(MinScale, Math.Min(MaxScale, Math.Min(48, Math.Min((ActualWidth - 200) / w, (ActualHeight - 200) / h))));
            _offset = new Vector(ActualWidth / 2 - (b.MinX + b.MaxX) / 2 * _scale, ActualHeight / 2 - (b.MinY + b.MaxY) / 2 * _scale);
            ZoomChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }

        /// <summary>The right-click menu of what is picked, opened from the bar's … button.</summary>
        public void OpenSelectionMenu(UIElement from)
        {
            if (_selection.FirstOrDefault() is not { } item) return;
            _mouseGrid = item switch   // the menu speaks of the place under the pointer: a point on the item
            {
                SchematicPart p => p.Position,
                SchematicWire { Points.Count: > 1 } w => new GridPoint((w.Points[0].X + w.Points[1].X) / 2, (w.Points[0].Y + w.Points[1].Y) / 2),
                NetLabel l => l.Position,
                _ => SchematicEditing.PivotOf(_selection.ToList(), Lib)
            };
            var menu = BuildContextMenu(item);
            menu.PlacementTarget = from;
            menu.Placement = PlacementMode.Bottom;
            menu.Closed += (_, _) => Focus();
            menu.IsOpen = true;
        }

        /// <summary>--select-part: parts picked for a picture (w1, w2 …: wires by their place in the sheet).</summary>
        internal void SelectForSnapshot(IReadOnlyCollection<string> refs)
        {
            _selection.Clear();
            foreach (var p in SheetParts.Where(p => refs.Contains(p.RefDes, StringComparer.OrdinalIgnoreCase))) _selection.Add(p);
            for (int i = 0; i < Doc.Wires.Count; i++) if (refs.Contains("w" + (i + 1))) _selection.Add(Doc.Wires[i]);
            NotifySelection();
            InvalidateVisual();
        }

        /// <summary>The net of the picked wire or label, highlighted; again: not any more.</summary>
        public void HighlightSelectedNet()
        {
            OnSelectedNet(net =>
            {
                _netHighlight = string.Equals(_netHighlight, net, StringComparison.OrdinalIgnoreCase) ? null : net;
                InvalidateVisual();
            });
        }

        private void OnSelectedNet(Action<string> act)
        {
            var netlist = Netlist;
            foreach (var o in _selection)
            {
                string? net = null;
                if (o is SchematicWire w && Doc.Wires.IndexOf(w) is int i && i >= 0 && i < netlist.WireNets.Count) net = netlist.WireNets[i];
                else if (o is NetLabel l && Doc.Labels.IndexOf(l) is int k && k >= 0 && k < netlist.LabelNets.Count) net = netlist.LabelNets[k];
                if (net == null) continue;
                act(net);
                return;
            }
        }
    }
}
