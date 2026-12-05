using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Editor;
using Geometry = RobotTwin.CoreSim.Pcb.Geometry;

namespace RobotWin.Studio.Pcb
{
    public sealed partial class BoardCanvas
    {
        // ================================================================ events

        public event EventHandler? SelectionChanged;

        /// <summary>Raised before the board is modified (undo snapshot point).</summary>
        public event EventHandler? BeforeEdit;

        /// <summary>Raised when a started edit was abandoned (nothing changed).</summary>
        public event EventHandler? EditCancelled;

        /// <summary>Raised after the board was modified.</summary>
        public event EventHandler<string>? BoardEdited;

        public event EventHandler? ToolChanged;

        /// <summary>[routebar] The route being laid changed (started, moved, a via, finished): the options bar's live part follows.</summary>
        public event EventHandler? RouteStatusChanged;

        /// <summary>[routebar] What the route being laid is now: its net and class, clearance, width, lengths and whether it gets through.</summary>
        public readonly record struct RouteStatus(string Net, string ClassName, double Clearance, double Width, double RouteLength, double NetLength, bool Clear, CopperLayer Layer, int Vias);

        /// <summary>[routebar] The route being laid, or null when none is.</summary>
        public RouteStatus? CurrentRoute
        {
            get
            {
                if (_router == null || _routePts.Count == 0 || Board == null) return null;
                var (route, net) = RouteLengths();
                return new RouteStatus(_routeNet, Board.ClassNameFor(_routeNet), _router.Class.Clearance, _router.Width, route, net, _preview.Count == 0 || _previewReached, _routeLayer, _routeVias.Count);
            }
        }
        public event EventHandler? ActiveLayerChanged;
        public event EventHandler<string>? Hint;
        public event EventHandler? CursorMoved;
        public event EventHandler<List<PcbPoint>>? ZoneDrawn;
        public event EventHandler<List<PcbPoint>>? OutlineDrawn;
        public event EventHandler<PcbPoint>? TextRequested;
        public event EventHandler<object>? EditRequested;
        public event EventHandler? UndoRequested;

        /// <summary>[ui-geri-al] Items were deleted (after the edit was committed): the page offers to undo it.</summary>
        public event EventHandler<string>? Deleted;
        public event EventHandler? RedoRequested;
        public event EventHandler<string?>? HighlightChanged;

        public (double X, double Y) CursorPosition => _cursor;

        private void Edited(string message)
        {
            BoardEdited?.Invoke(this, message);
            InvalidateVisual();
        }

        private void Say(string text) => Hint?.Invoke(this, text);

        /// <summary>Drops cached geometry (call after the board changed outside the canvas).</summary>
        public void Refresh()
        {
            _zoneGeo.Clear();
            if (_board != null) _sel.RemoveAll(o => !Exists(o));
            InvalidateVisual();
        }

        public void Select(object? item)
        {
            _selected = item;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }

        /// <summary>Replaces the selection with several items (the first one is the primary).</summary>
        public void SetSelection(IEnumerable<object> items)
        {
            _sel.Clear();
            foreach (var i in items)
            {
                if (!_sel.Contains(i)) _sel.Add(i);
            }

            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }

        public IReadOnlyList<object> SelectionItems => _sel;

        private bool Exists(object o)
        {
            var b = _board;
            if (b == null) return false;
            return o switch
            {
                Track t => b.Tracks.Contains(t),
                Via v => b.Vias.Contains(v),
                Zone z => b.Zones.Contains(z),
                BoardComponent c => b.Components.Contains(c),
                MountingHole h => b.MountingHoles.Contains(h),
                BoardText x => b.Texts.Contains(x),
                BoardDimension d => b.Dimensions.Contains(d),
                OutlineSelection => true,
                _ => false
            };
        }

        public void SetHighlight(string? net)
        {
            HighlightNet = string.IsNullOrEmpty(net) ? null : net;
            HighlightChanged?.Invoke(this, HighlightNet);
            InvalidateVisual();
        }

        public void SetTool(PcbTool tool)
        {
            if (tool == PcbTool.Image && _pendingImage == null)
            {
                // [image] the picture first; none picked: the tool stays as it was
                if (RobotWin.Studio.Theme.Pictures.Pick(Window.GetWindow(this)) is not { } data) return;
                var (w, h) = RobotTwin.CoreSim.Design.EmbeddedImage.SizeMm(data);
                if (w <= 0 || h <= 0) return;
                _pendingImage = (data, w, h);
            }
            else if (tool != PcbTool.Image) _pendingImage = null;

            CancelInteractions();
            _tool = tool;
            Cursor = tool == PcbTool.Select ? null : Cursors.Cross;
            ToolChanged?.Invoke(this, EventArgs.Empty);
            Say(ToolHint());
            InvalidateVisual();
        }

        // [ui-aciklama-kalinti] the tool in use, by name; how to use it is in the guide (F1)
        public string ToolHint() => _tool switch
        {
            PcbTool.Route => "Yol",
            PcbTool.Zone => "Dolgu alanı",
            PcbTool.Measure => "Ölç",
            PcbTool.Text => "Yazı",
            PcbTool.Line => "Çizgi",
            PcbTool.Rectangle => "Dikdörtgen",
            PcbTool.Circle => "Daire",
            PcbTool.Arc => "Yay",
            PcbTool.Bezier => "Bezier eğrisi",
            PcbTool.Table => "Tablo",
            PcbTool.Image => "Resim",
            PcbTool.Polygon => "Çokgen",
            PcbTool.Via => "Via",
            PcbTool.Keepout => "Yasak bölge",
            PcbTool.DiffPair => "Fark çifti",
            PcbTool.Tune => "Uzunluk ayarı",
            PcbTool.Erase => "Silici",
            PcbTool.Dimension => DimKind switch
            {
                DimensionKind.Orthogonal => "Dik ölçü",
                DimensionKind.Radial => "Yarıçap",
                DimensionKind.Leader => "Kılavuz",
                DimensionKind.Center => "Merkez işareti",
                _ => "Ölçü çizgisi"
            },
            PcbTool.Outline => "Kart kenarı",
            PcbTool.Hole => "Montaj deliği",
            PcbTool.Highlight => "Hattı vurgula",
            _ => string.Empty
        };

        private void CancelInteractions()
        {
            if (_moving) CancelMove();
            _keyboardSegmentDrag = false;
            bool routing = _router != null;
            _routePts.Clear();
            _routeVias.Clear();
            _preview.Clear();
            _router = null;
            if (routing) RouteStatusChanged?.Invoke(this, EventArgs.Empty);   // [routebar] the route ended
            _routeStartPad = null;
            _polyPts.Clear();
            _gfx.Clear();   // [graphics]
            DiffPairCancel();   // [diffroute]
            _measureA = _measureB = null;
            _dimA = _dimB = null;
            _drag = DragKind.None;
            InvalidateVisual();
        }
    }
}
