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

        public string ToolHint() => _tool switch
        {
            PcbTool.Route => "Yol: bir pede/yola/viaya tıklayın · tıklayarak ilerleyin (engellerin etrafından dolaşır) · V: via + katman · PgUp/PgDn: katman · W: genişlik · /: açı yönü · Boşluk: 45°/90° · Geri: son parça · Enter: bitir · Esc: iptal · F1: kısayollar",
            PcbTool.Zone => "Dolgu alanı: köşelere tıklayın · çift tık veya Enter: kapat · Geri: son köşeyi sil · Esc: iptal",
            PcbTool.Measure => "Ölç (Ctrl+Shift+M): iki noktaya tıklayın (pedlere ve vialara yapışır) · Esc: çık",
            PcbTool.Text => "Yazı: serigrafiye yazı koymak için tıklayın",
            PcbTool.Line => "Çizgi: başlangıca ve bitişe tıklayın; her bitiş yeni çizginin başı olur · Esc: bitir",
            PcbTool.Rectangle => "Dikdörtgen: iki karşı köşeye tıklayın · Esc: iptal",
            PcbTool.Circle => "Daire: merkeze, sonra çevresinden bir noktaya tıklayın · Esc: iptal",
            PcbTool.Arc => "Yay: merkeze, başlangıca ve bitişe tıklayın (saat yönünün tersine) · Esc: iptal",
            PcbTool.Bezier => "Bezier eğrisi: başlangıca, bitişe, sonra iki denetim noktasına tıklayın · Esc: iptal",
            PcbTool.Table => "Tablo: sol üst köşesine tıklayın (3 × 3); sonra hücreler yazılır · Esc: iptal",
            PcbTool.Image => "Resim: koymak istediğiniz yere tıklayın (seçenek çubuğundaki katmana; üretime girmez, yalnız yol gösterir) · Esc: iptal",
            PcbTool.Polygon => "Çokgen: köşelere tıklayın · çift tık, ilk köşeye tıklamak ya da Enter: kapat · Esc: iptal",
            PcbTool.Via => "Via: yere tıklayın (altındaki yolun, pedin ya da dolgunun hattını alır) · Esc: çık",
            PcbTool.Keepout => "Yasak bölge: köşelere tıklayın · çift tık veya Enter: kapat · seçenek çubuğundan katman ve neyin yasak olduğu · Esc: iptal",
            PcbTool.DiffPair => "Fark çifti: bir çiftin (D+/D−, CAN H/L, _P/_N …) pedine tıklayın · tıklayarak ilerleyin, iki yol çiftin aralığıyla birlikte gider · karşı uçtaki çift pedine tıklayınca biter · Enter: burada bitir · Geri: son parça · Esc: iptal",
            PcbTool.Tune => "Uzunluk ayarı: kısa kalan hattın uzun, düz bir parçasına tıklayın; kıvrımlar hattı çiftinin ya da grubunun uzunluğuna getirir · Esc: çık",
            PcbTool.Erase => "Silici: tıklanan öğe silinir (seçim süzgecinin izin verdikleri) · Ctrl+Z geri alır · Esc: çık",
            PcbTool.Dimension => DimKind switch
            {
                DimensionKind.Orthogonal => "Dik ölçü: iki noktaya tıklayın, sonra üstüne/altına (yatay) ya da yanına (dikey) çekip tıklayın",
                DimensionKind.Radial => "Yarıçap: merkeze, sonra çemberin bir noktasına tıklayın, sonra dışarı çekip tıklayın",
                DimensionKind.Leader => "Kılavuz: okun ucuna, sonra yazının yerine tıklayın; not sorulur",
                DimensionKind.Center => "Merkez işareti: merkeze, sonra işaretin ucuna tıklayın",
                _ => "Ölçü çizgisi: başlangıç ve bitişe tıklayın, sonra kaydırıp tıklayın"
            },
            PcbTool.Outline => "Kart kenarı: köşelere tıklayın · çift tık veya Enter: kapat (köşe yarıçapı panelden) · Esc: iptal",
            PcbTool.Hole => "Montaj deliği: yerleştirmek için tıklayın",
            PcbTool.Highlight => "Hattı vurgula: bir yola, pede, via'ya ya da dolguya tıklayın · aynı hatta ya da boşa tıklayınca kalkar · Esc: çık",
            _ => "Sağ tık: menü · Sürükle: kutu seçimi · M: taşı · G: yollarla sürükle · D: yol sürükle · R: döndür · F: çevir · Del: sil · U: tüm yol · W: genişlik · `: hat vurgula · B: doldur · X: yol · Ctrl+Z: geri al · F1 / ?: kısayollar"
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
