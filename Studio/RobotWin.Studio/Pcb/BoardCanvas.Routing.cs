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
        // ================================================================ interactive routing

        /// <summary>A finished manual route.</summary>
        public sealed class RouteResult
        {
            /// <summary>Pad the route started on (null when it started on a track or via).</summary>
            public PlacedPad? StartPad { get; set; }

            /// <summary>Pad the route ended on (null for a free end or an end on copper of the net).</summary>
            public PlacedPad? EndPad { get; set; }

            /// <summary>Net of the start copper (empty for an unconnected pad).</summary>
            public string Net { get; set; } = string.Empty;

            public double Width { get; set; }
            public List<(double X1, double Y1, double X2, double Y2, CopperLayer Layer)> Segments { get; } = new List<(double, double, double, double, CopperLayer)>();
            public List<(double X, double Y, CopperLayer From, CopperLayer To)> Vias { get; } = new List<(double, double, CopperLayer, CopperLayer)>();
        }

        public event EventHandler<RouteResult>? RouteFinished;

        private readonly List<(PcbPoint P, CopperLayer Layer)> _routePts = new List<(PcbPoint, CopperLayer)>();
        private readonly List<(double X, double Y, CopperLayer From, CopperLayer To)> _routeVias = new List<(double, double, CopperLayer, CopperLayer)>();
        private List<PcbPoint> _preview = new List<PcbPoint>();
        private bool _previewReached;
        private InteractiveRouter? _router;
        private PlacedPad? _routeStartPad;
        private string _routeNet = string.Empty;
        private CopperLayer _routeLayer = CopperLayer.Top;
        private bool _diagonalFirst = true;
        private bool _only90;

        /// <summary>Enters or leaves the routing tool (X key or the tool strip).</summary>
        public void ToggleRouting() => SetTool(_tool == PcbTool.Route ? PcbTool.Select : PcbTool.Route);

        private (PcbPoint P, PlacedPad? Pad, Track? Track, Via? Via) RouteTarget(double x, double y)
        {
            var pad = HitPad(x, y);
            if (pad != null) return (new PcbPoint(pad.Value.X, pad.Value.Y), pad, null, null);
            var via = HitVia(x, y);
            if (via != null) return (new PcbPoint(via.X, via.Y), null, null, via);
            return (new PcbPoint(SnapX(x), SnapY(y)), null, null, null);
        }

        private void RouteClick(double x, double y, bool doubleClick)
        {
            var board = Board!;
            if (_routePts.Count == 0)
            {
                // Start on a pad, a via or a track.
                var pad = HitPad(x, y);
                var via = pad == null ? HitVia(x, y) : null;
                var track = pad == null && via == null ? HitTrack(x, y) : null;
                PcbPoint start;
                CopperLayer layer = _activeLayer;
                if (pad != null)
                {
                    start = new PcbPoint(pad.Value.X, pad.Value.Y);
                    _routeNet = pad.Value.Net;
                    _routeStartPad = pad;
                    if (!pad.Value.OnLayer(layer)) layer = pad.Value.SmdLayer;
                }
                else if (via != null)
                {
                    start = new PcbPoint(via.X, via.Y);
                    _routeNet = via.Net;
                    if (!via.Spans(layer, board.LayerCount)) layer = via.Span(board.LayerCount).From;
                }
                else if (track != null)
                {
                    // Nearest point on the segment, snapped to an end when close.
                    double dx = track.X2 - track.X1, dy = track.Y2 - track.Y1, len2 = dx * dx + dy * dy;
                    double tt = len2 > 0 ? Math.Max(0, Math.Min(1, ((x - track.X1) * dx + (y - track.Y1) * dy) / len2)) : 0;
                    start = new PcbPoint(track.X1 + dx * tt, track.Y1 + dy * tt);
                    if (Math.Abs(start.X - track.X1) + Math.Abs(start.Y - track.Y1) < 0.3) start = new PcbPoint(track.X1, track.Y1);
                    else if (Math.Abs(start.X - track.X2) + Math.Abs(start.Y - track.Y2) < 0.3) start = new PcbPoint(track.X2, track.Y2);
                    _routeNet = track.Net;
                    layer = track.Layer;
                }
                else
                {
                    if (StartFromRatsnest(x, y)) return;   // clicking a ratsnest line routes that connection
                    Say("Yol çizmeye başlamak için bir pede, yola, viaya veya bir ratsnest çizgisine tıklayın.");
                    return;
                }

                _routeLayer = layer;
                if (layer != _activeLayer) ActiveLayer = layer;
                _router = new InteractiveRouter(board, _routeNet, RouteWidth);   // [flyout] the options bar's width, or the net class's
                _routePts.Add((start, layer));
                _preview.Clear();
                Say($"{(_routeNet.Length > 0 ? _routeNet : "yeni hat")} · {_router.Width:0.###} mm ({board.ClassNameFor(_routeNet)}) · {PcbLayers.DisplayName(layer)}");
                InvalidateVisual();
                return;
            }

            UpdateRoutePreview();
            var target = RouteTarget(x, y);
            bool reached = _previewReached;
            CommitPreview();
            if (!reached)
            {
                Say("Hedefe kuralları bozmadan ulaşılamıyor; yol engelin önünde durdu. Başka bir noktaya tıklayın veya via ile katman değiştirin.");
                InvalidateVisual();
                return;
            }

            // Finish on a pad, or on copper of the same net, or by double click.
            bool sameNet(string? n) => _routeNet.Length > 0 && string.Equals(n, _routeNet, StringComparison.OrdinalIgnoreCase);
            var endTrack = target.Pad == null && target.Via == null ? HitTrack(x, y) : null;
            bool startPad = _routeStartPad != null && target.Pad != null && target.Pad.Value.Component == _routeStartPad.Value.Component && target.Pad.Value.Pad == _routeStartPad.Value.Pad && _routePts.Count <= 2;
            if (target.Pad != null && !startPad && (target.Pad.Value.OnLayer(_routeLayer) || true))
            {
                if (!target.Pad.Value.OnLayer(_routeLayer) && !target.Pad.Value.Pad.IsThroughHole)
                {
                    // SMD pad on the other side: a via first.
                    if (!AddVia(target.Pad.Value.SmdLayer)) return;
                }

                FinishRoute(target.Pad);
                return;
            }

            if (target.Via != null && sameNet(target.Via.Net) || endTrack != null && sameNet(endTrack.Net) || doubleClick)
            {
                if (_routeNet.Length == 0)
                {
                    Say("Hattı olmayan bir pedden başlayan yol bir pedde bitmeli.");
                    return;
                }

                FinishRoute(null);
                return;
            }

            InvalidateVisual();
        }

        private void UpdateRoutePreview()
        {
            if (_routePts.Count == 0 || _router == null || Board == null)
            {
                _preview.Clear();
                return;
            }

            var last = _routePts[_routePts.Count - 1].P;
            var target = RouteTarget(_cursor.X, _cursor.Y).P;
            _preview = _router.Walkaround(_routeLayer, last, target, _diagonalFirst, _only90);
            var end = _preview[_preview.Count - 1];
            _previewReached = Math.Abs(end.X - target.X) < 1e-6 && Math.Abs(end.Y - target.Y) < 1e-6;
            RouteStatusChanged?.Invoke(this, EventArgs.Empty);   // [routebar]
        }

        private void CommitPreview()
        {
            for (int i = 1; i < _preview.Count; i++) _routePts.Add((_preview[i], _routeLayer));
            _preview.Clear();
        }

        private bool AddVia(CopperLayer newLayer)
        {
            var board = Board!;
            if (newLayer == _routeLayer || _router == null) return false;
            var at = _routePts[_routePts.Count - 1].P;
            bool blind = board.Stackup.AllowBlindBuriedVias && board.LayerCount >= 4;
            var from = blind ? _routeLayer : CopperLayer.Top;
            var to = blind ? newLayer : CopperLayer.Bottom;
            if (!_router.ViaClear(at.X, at.Y, from, to))
            {
                Say("Via buraya sığmıyor (aralık veya delik kuralı). Biraz ilerleyip tekrar deneyin.");
                return false;
            }

            _routeVias.Add((at.X, at.Y, from, to));
            _routeLayer = newLayer;
            _routePts.Add((at, newLayer));
            ActiveLayer = newLayer;
            UpdateRoutePreview();
            Say($"Via ({(blind ? "kör/gömülü" : "geçişli")}) · {PcbLayers.DisplayName(newLayer)}");
            InvalidateVisual();
            return true;
        }

        private bool RouteKey(Key key, bool shift)
        {
            if (_routePts.Count == 0) return false;
            var board = Board!;
            switch (key)
            {
                case Key.V:
                {
                    UpdateRoutePreview();
                    if (_previewReached) CommitPreview();
                    var target = _activeLayer != _routeLayer ? _activeLayer : PairedWith(_routeLayer);   // [layer-pair]
                    AddVia(target);
                    return true;
                }

                case Key.PageUp:
                case Key.PageDown:
                {
                    UpdateRoutePreview();
                    if (_previewReached) CommitPreview();
                    var stack = board.CopperLayers().ToList();
                    int i = stack.IndexOf(_routeLayer) + (key == Key.PageDown ? 1 : -1);
                    if (i >= 0 && i < stack.Count) AddVia(stack[i]);
                    return true;
                }

                case Key.F:
                    FinishToTarget();
                    return true;
                case Key.W:
                    CycleTrackWidth(shift ? -1 : 1);
                    return true;
                case Key.Space:
                    _only90 = !_only90;
                    UpdateRoutePreview();
                    Say(_only90 ? "90° mod: yalnızca yatay/dikey" : "45° mod");
                    InvalidateVisual();
                    return true;
                case Key.Back:
                    if (_routePts.Count > 1)
                    {
                        var removed = _routePts[_routePts.Count - 1];
                        _routePts.RemoveAt(_routePts.Count - 1);
                        if (_routeVias.Count > 0 && removed.Layer != _routePts[_routePts.Count - 1].Layer)
                        {
                            _routeVias.RemoveAt(_routeVias.Count - 1);
                            _routeLayer = _routePts[_routePts.Count - 1].Layer;
                            ActiveLayer = _routeLayer;
                        }
                    }
                    else
                    {
                        CancelInteractions();
                    }

                    UpdateRoutePreview();
                    InvalidateVisual();
                    return true;
                case Key.Enter:
                    UpdateRoutePreview();
                    if (_previewReached) CommitPreview();
                    if (_routeNet.Length == 0)
                    {
                        Say("Hattı olmayan bir pedden başlayan yol bir pedde bitmeli.");
                        return true;
                    }

                    FinishRoute(null);
                    return true;
                case Key.Escape:
                    CancelInteractions();
                    Say(ToolHint());
                    return true;
            }

            return false;
        }

        private void FinishRoute(PlacedPad? endPad)
        {
            var result = new RouteResult
            {
                StartPad = _routeStartPad,
                EndPad = endPad,
                Net = _routeNet,
                Width = _router?.Width ?? Board!.TrackWidthFor(_routeNet)
            };
            for (int i = 1; i < _routePts.Count; i++)
            {
                var a = _routePts[i - 1];
                var b = _routePts[i];
                if (a.Layer != b.Layer) continue;   // via
                if (Math.Abs(a.P.X - b.P.X) < 1e-9 && Math.Abs(a.P.Y - b.P.Y) < 1e-9) continue;
                result.Segments.Add((a.P.X, a.P.Y, b.P.X, b.P.Y, b.Layer));
            }

            result.Vias.AddRange(_routeVias);
            CancelInteractions();
            if (result.Segments.Count == 0 && result.Vias.Count == 0) return;
            RouteFinished?.Invoke(this, result);
            InvalidateVisual();
        }

        private void DrawRoutePreview(DrawingContext dc, BoardDocument board)
        {
            if (_tool != PcbTool.Route) return;
            var cross = P(A(Accent, (byte)0xA0), 1, false);
            var c = S(_cursor.X, _cursor.Y);
            dc.DrawLine(cross, new Point(c.X - 8, c.Y), new Point(c.X + 8, c.Y));
            dc.DrawLine(cross, new Point(c.X, c.Y - 8), new Point(c.X, c.Y + 8));
            if (_routePts.Count == 0 || _router == null) return;

            double width = Math.Max(1, _router.Width * _scale);
            for (int i = 1; i < _routePts.Count; i++)
            {
                var a = _routePts[i - 1];
                var b = _routePts[i];
                if (a.Layer != b.Layer) continue;
                dc.DrawLine(P(LayerColor(b.Layer), width), S(a.P.X, a.P.Y), S(b.P.X, b.P.Y));
            }

            var ghost = P(A(LayerColor(_routeLayer), (byte)0xA0), width);
            for (int i = 1; i < _preview.Count; i++) dc.DrawLine(ghost, S(_preview[i - 1].X, _preview[i - 1].Y), S(_preview[i].X, _preview[i].Y));
            if (_preview.Count > 0)
            {
                // Clearance outline around the head of the route.
                var head = _preview[_preview.Count - 1];
                double halo = (_router.Width / 2 + _router.Class.Clearance) * _scale;
                var pen = new Pen(SymbolRenderer.Brush(A(_previewReached ? Accent : Danger, (byte)0x90)), 1) { DashStyle = DashStyles.Dot };
                pen.Freeze();
                dc.DrawEllipse(null, pen, S(head.X, head.Y), halo, halo);
                if (!_previewReached)
                {
                    var target = RouteTarget(_cursor.X, _cursor.Y).P;
                    var tp = S(target.X, target.Y);
                    var red = P(Danger, 2);
                    dc.DrawLine(red, new Point(tp.X - 5, tp.Y - 5), new Point(tp.X + 5, tp.Y + 5));
                    dc.DrawLine(red, new Point(tp.X - 5, tp.Y + 5), new Point(tp.X + 5, tp.Y - 5));
                }
            }

            var cls = _router.Class;
            foreach (var v in _routeVias)
            {
                dc.DrawEllipse(SymbolRenderer.Brush(PadGold), null, S(v.X, v.Y), cls.ViaDiameter / 2 * _scale, cls.ViaDiameter / 2 * _scale);
                dc.DrawEllipse(SymbolRenderer.Brush(Back), null, S(v.X, v.Y), cls.ViaDrill / 2 * _scale, cls.ViaDrill / 2 * _scale);
            }

            string mode = (_only90 ? "90°" : "45°") + (_diagonalFirst ? " · önce çapraz" : " · önce düz");
            var (routeLen, netLen) = RouteLengths();
            var label = Text($"{PcbLayers.DisplayName(_routeLayer)} · {(_routeNet.Length > 0 ? _routeNet : "yeni hat")} · {Length(_router.Width)} · {mode}\nbu yol {Length(routeLen)}" + (netLen > 0 ? $" · hattın çizili toplamı {Length(netLen)}" : string.Empty) + " · F: hedefe bitir", 12, Silk);
            dc.DrawText(label, new Point(c.X + 14, c.Y + 10));
            DrawRouteTargets(dc);
        }

        /// <summary>For snapshots: start a route at (x0, y0) and show the walkaround preview towards (x1, y1).</summary>
        public void SimulateRouteForSnapshot(double x0, double y0, double x1, double y1)
        {
            RouteClick(x0, y0, false);
            _cursor = (x1, y1);
            UpdateRoutePreview();
            InvalidateVisual();
        }

        /// <summary>For snapshots: a click of the route tool (finishes on a pad).</summary>
        public void RouteClickForSnapshot(double x, double y) => RouteClick(x, y, false);

        /// <summary>For snapshots: a measurement from (x0, y0) to the cursor at (x1, y1).</summary>
        public void SimulateMeasureForSnapshot(double x0, double y0, double x1, double y1)
        {
            MeasureClick(x0, y0);
            _cursor = (x1, y1);
            InvalidateVisual();
        }
    }
}
