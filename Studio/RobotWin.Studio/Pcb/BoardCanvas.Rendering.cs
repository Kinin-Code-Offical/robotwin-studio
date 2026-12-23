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
        // ================================================================ rendering

        protected override void OnRender(DrawingContext dc)
        {
            RenderBoard(dc);
            Drawn?.Invoke(SelectionOnScreen());   // [secim-cubugu]
        }

        private void RenderBoard(DrawingContext dc)
        {
            dc.DrawRectangle(SymbolRenderer.Brush(Back), null, new Rect(0, 0, ActualWidth, ActualHeight));
            var board = Board;
            if (board == null) return;

            // Substrate in the real outline.
            var outline = board.OutlinePolygon(0.02);
            dc.DrawGeometry(SymbolRenderer.Brush(Substrate), P(SubstrateEdge, 1), Poly(outline));
            if (ShowGrid) DrawGrid(dc, board);   // [grid] KiCad's View → Show Grid

            // Copper layers: bottom of the stack first, the active layer last.
            var stack = board.CopperLayers().Reverse().Where(Visible).ToList();
            if (stack.Remove(_activeLayer)) stack.Add(_activeLayer);
            var pads = board.Pads().ToList();
            foreach (var layer in stack) DrawLayer(dc, board, layer, pads);

            // Through-hole pads (all layers) and holes.
            foreach (var pad in pads.Where(p => p.Pad.IsThroughHole)) DrawPad(dc, pad, pad.Pad.NonPlated ? Back : PadGold, Fade(pad.Net, null));
            foreach (var via in board.Vias) DrawVia(dc, board, via);
            foreach (var h in board.MountingHoles)
            {
                var c = S(h.X, h.Y);
                if (h.Plated) dc.DrawEllipse(SymbolRenderer.Brush(A(PadGold, Fade(h.Net, null))), null, c, h.PadDiameter / 2 * _scale, h.PadDiameter / 2 * _scale);
                dc.DrawEllipse(SymbolRenderer.Brush(Back), P(A(SubstrateEdge, (byte)0xC0), 1), c, h.Drill / 2 * _scale, h.Drill / 2 * _scale);
            }

            if (ShowPadNames && _scale > 16) DrawPadNames(dc, pads);
            if (ShowSilk) DrawSilk(dc, board);
            if (ShowDrawings) DrawDrawings(dc, board);
            DrawGraphics(dc, board);   // [graphics] each by its layer's switch
            DrawRuleAreas(dc, board);   // [keepout]
            if (ShowRatsnest || LocalRatsnest.Count > 0 || _sel.OfType<BoardComponent>().Any()) DrawRatsnest(dc, board);   // [local-rats]
            DrawHeat(dc, board);   // [d7-7] the heat layer while the circuit runs
            DrawSelection(dc, board);
            DrawGraphicPreview(dc);   // [graphics]
            DrawDiffPreview(dc);   // [diffroute]

            // DRC markers.
            foreach (var v in Violations)
            {
                var c = S(v.X, v.Y);
                bool focus = ReferenceEquals(v, FocusedViolation);
                var color = v.Severity == DrcSeverity.Error ? Danger : Warning;
                double r = focus ? 14 : 9;
                dc.DrawEllipse(SymbolRenderer.Brush(A(color, focus ? (byte)0x70 : (byte)0x40)), P(color, focus ? 2.4 : 1.6), c, r, r);
                var ft = Text("!", 12, color);
                dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
            }

            // Scale bar.
            double mm = _scale >= 20 ? 5 : (_scale >= 6 ? 10 : 50);
            var bar = new Point(16, ActualHeight - 22);
            dc.DrawLine(P(Rats, 2), bar, new Point(bar.X + mm * _scale, bar.Y));
            dc.DrawText(Text(Length(mm), 11, Rats, true), new Point(bar.X, bar.Y - 16));

            DrawRoutePreview(dc, board);
            DrawPolygonPreview(dc);
            DrawMeasure(dc);
            DrawDimensionPreview(dc);
            DrawMagnetMark(dc);   // [magnet]
            DrawOrigins(dc, board);   // [origins]
            if (FullCrosshair && IsMouseOver)
            {
                // [crosshair] KiCad's full-window crosshair: two thin lines through the pointer, edge to edge
                var c = S(_cursor.X, _cursor.Y);
                var pen = P(A(Accent, (byte)0x90), 1, false);
                dc.DrawLine(pen, new Point(0, c.Y), new Point(ActualWidth, c.Y));
                dc.DrawLine(pen, new Point(c.X, 0), new Point(c.X, ActualHeight));
            }
        }

        private StreamGeometry Poly(IReadOnlyList<PcbPoint> pts)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                if (pts.Count > 0)
                {
                    c.BeginFigure(S(pts[0].X, pts[0].Y), true, true);
                    c.PolyLineTo(pts.Skip(1).Select(p => S(p.X, p.Y)).ToList(), true, true);
                }
            }

            g.Freeze();
            return g;
        }

        /// <summary>[grid] Whether the editing grid is drawn (snapping is unchanged either way).</summary>
        public bool ShowGrid
        {
            get => _showGrid;
            set
            {
                _showGrid = value;
                InvalidateVisual();
            }
        }

        private bool _showGrid = true;

        private void DrawGrid(DrawingContext dc, BoardDocument board)
        {
            double g = GridSize;
            if (g <= 0) return;
            while (g * _scale < 10) g *= 5;
            var pen = P(Shell.CanvasColors.PcbGrid, 1, false);
            var (x0, y0) = ToBoard(new Point(0, 0));
            var (x1, y1) = ToBoard(new Point(ActualWidth, ActualHeight));
            x0 = Math.Max(0, x0);
            y0 = Math.Max(0, y0);
            x1 = Math.Min(board.Width, x1);
            y1 = Math.Min(board.Height, y1);
            double ox = board.GridOrigin?.X ?? 0, oy = board.GridOrigin?.Y ?? 0;   // [origins] the grid runs through its origin
            for (double x = ox + Math.Ceiling((x0 - ox) / g) * g; x <= x1; x += g) dc.DrawLine(pen, S(x, y0), S(x, y1));
            for (double y = oy + Math.Ceiling((y0 - oy) / g) * g; y <= y1; y += g) dc.DrawLine(pen, S(x0, y), S(x1, y));
        }

        private StreamGeometry ZoneGeometry(Zone z)
        {
            var key = z.FilledRegions;
            if (_zoneGeo.TryGetValue(z, out var cached) && ReferenceEquals(cached.Key, key) && Math.Abs(cached.Geo.Bounds.Width - 0) >= 0 && _geoScale == _scale && _geoOffset == _offset)
            {
                return cached.Geo;
            }

            var g = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var c = g.Open())
            {
                foreach (var region in key)
                {
                    foreach (var contour in region.Contours())
                    {
                        if (contour.Count < 3) continue;
                        c.BeginFigure(S(contour[0].X, contour[0].Y), true, true);
                        c.PolyLineTo(contour.Skip(1).Select(p => S(p.X, p.Y)).ToList(), true, false);
                    }
                }
            }

            g.Freeze();
            _zoneGeo[z] = (key, g);
            return g;
        }

        private double _geoScale;
        private Vector _geoOffset;

        private void DrawLayer(DrawingContext dc, BoardDocument board, CopperLayer layer, List<PlacedPad> pads)
        {
            var color = LayerColor(layer);
            bool active = layer == _activeLayer;
            if (_geoScale != _scale || _geoOffset != _offset)
            {
                _zoneGeo.Clear();
                _geoScale = _scale;
                _geoOffset = _offset;
            }

            if (ShowZones)
            {
                foreach (var z in board.Zones.Where(z => z.Layer == layer))
                {
                    double f = Fade(z.Net, layer);
                    if (z.IsFilled)
                    {
                        var zc = CopperColor(board, layer, z.Net);
                        if (ZoneOutlines) dc.DrawGeometry(null, P(A(zc, (active ? 0.95 : 0.7) * f * ZoneOpacity), 1.2, false), ZoneGeometry(z));   // [zone-look] the fill's edge only
                        else dc.DrawGeometry(SymbolRenderer.Brush(A(zc, (active ? 0.42 : 0.3) * f * ZoneOpacity)), null, ZoneGeometry(z));
                    }
                    if (!z.IsWholeBoard)
                    {
                        var pen = new Pen(SymbolRenderer.Brush(A(color, 0.8 * f)), 1) { DashStyle = DashStyles.Dash };
                        pen.Freeze();
                        dc.DrawGeometry(null, pen, Poly(z.Outline));
                    }
                }
            }

            foreach (var td in TeardropsNow(board).Where(d => d.Layer == layer))   // [teardrop] copper like the track's (Pcb/BoardCanvas.Teardrops.cs)
            {
                double f = Fade(td.Net, layer);
                dc.DrawGeometry(SymbolRenderer.Brush(A(CopperColor(board, layer, td.Net), (active ? 0.92 : 0.8) * f * TrackOpacity)), null, Poly(td.Outline));
            }

            foreach (var t in board.Tracks.Where(t => t.Layer == layer))
            {
                double f = Fade(t.Net, layer);
                dc.DrawLine(P(A(CopperColor(board, layer, t.Net), (active ? 0.92 : 0.8) * f * TrackOpacity), Math.Max(1, t.Width * _scale)), S(t.X1, t.Y1), S(t.X2, t.Y2));
            }

            foreach (var pad in pads.Where(p => !p.Pad.IsThroughHole && p.SmdLayer == layer))
            {
                DrawPad(dc, pad, Blend(color, PadGold, 0.45), Fade(pad.Net, layer));
            }
        }

        private static Color Blend(Color a, Color b, double t) =>
            Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        private void DrawPad(DrawingContext dc, PlacedPad pad, Color color, double fade = 1)
        {
            var c = S(pad.X, pad.Y);
            double w = pad.Width * _scale, h = pad.Height * _scale;
            var brush = SymbolRenderer.Brush(A(color, fade * PadOpacity));   // [opacity]
            if (!(pad.Pad.IsThroughHole && pad.Pad.NonPlated))
            {
                switch (pad.Pad.Shape)
                {
                    case PadShape.Circle:
                        dc.DrawEllipse(brush, null, c, Math.Max(w, h) / 2, Math.Max(w, h) / 2);
                        break;
                    case PadShape.Rect:
                        dc.DrawRectangle(brush, null, new Rect(c.X - w / 2, c.Y - h / 2, w, h));
                        break;
                    default:
                        double r = pad.CornerRadius * _scale;
                        dc.DrawRoundedRectangle(brush, null, new Rect(c.X - w / 2, c.Y - h / 2, w, h), r, r);
                        break;
                }
            }

            if (pad.Pad.IsThroughHole)
            {
                dc.DrawEllipse(SymbolRenderer.Brush(Back), null, c, pad.Pad.Drill / 2 * _scale, pad.Pad.Drill / 2 * _scale);
            }
        }

        private void DrawVia(DrawingContext dc, BoardDocument board, Via via)
        {
            var c = S(via.X, via.Y);
            double f = Fade(via.Net, null) * ViaOpacity;   // [opacity]
            var ring = NetColor(board, via.Net) is { } own ? Blend(own, PadGold, 0.25) : PadGold;   // [net-colors]
            dc.DrawEllipse(SymbolRenderer.Brush(A(ring, f)), null, c, via.Diameter / 2 * _scale, via.Diameter / 2 * _scale);
            if (!via.IsThrough(board.LayerCount))
            {
                // Blind/buried: a ring in the colours of the two end layers.
                var (from, to) = via.Span(board.LayerCount);
                double r = (via.Diameter / 2 + via.Drill / 2) / 2 * _scale;
                var g = new StreamGeometry();
                using (var sg = g.Open())
                {
                    sg.BeginFigure(new Point(c.X - r, c.Y), false, false);
                    sg.ArcTo(new Point(c.X + r, c.Y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                }

                var g2 = new StreamGeometry();
                using (var sg = g2.Open())
                {
                    sg.BeginFigure(new Point(c.X + r, c.Y), false, false);
                    sg.ArcTo(new Point(c.X - r, c.Y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
                }

                double w = Math.Max(1, (via.Diameter - via.Drill) / 2 * _scale * 0.7);
                dc.DrawGeometry(null, P(LayerColor(from), w, false), g);
                dc.DrawGeometry(null, P(LayerColor(to), w, false), g2);
            }

            dc.DrawEllipse(SymbolRenderer.Brush(Back), null, c, via.Drill / 2 * _scale, via.Drill / 2 * _scale);
        }

        /// <summary>[theme] Letters that read on <paramref name="ground"/>: near-black on a light one, near-white on a dark one.</summary>
        private static (Color Strong, Color Soft) LabelOn(Color ground)
        {
            double l = (0.2126 * ground.R + 0.7152 * ground.G + 0.0722 * ground.B) / 255.0;
            return l > 0.45 ? (Color.FromRgb(0x10, 0x10, 0x12), Color.FromRgb(0x20, 0x20, 0x24)) : (Color.FromRgb(0xF2, 0xF2, 0xF5), Color.FromRgb(0xD8, 0xD8, 0xDE));
        }

        private void DrawPadNames(DrawingContext dc, List<PlacedPad> pads)
        {
            foreach (var p in pads)
            {
                if (!p.Pad.IsThroughHole && !Visible(p.SmdLayer)) continue;
                double size = Math.Min(p.Width, p.Height) * _scale * 0.42;
                if (size < 6) continue;
                size = Math.Min(size, 13);
                var c = S(p.X, p.Y);
                // [ayak-adi] each line on what lies under it: the drill hole (the page's own colour, dark in the dark themes) or
                // the copper. One that runs over the hole's edge would need both a light and a dark ink there: a plate of the
                // hole's colour goes under it.
                double hole = p.Pad.IsThroughHole ? p.Pad.Drill / 2 * _scale : 0;
                double probe = Text(p.Pad.Name, size, PadGold).Height;
                double dy = string.IsNullOrEmpty(p.Net) || size < 8 ? 0 : -probe * 0.45;
                DrawOnPad(dc, p.Pad.Name, size, true, c, dy - probe / 2, hole);
                if (dy == 0) continue;
                string netText = p.Net.Length > 8 ? p.Net.Substring(0, 8) : p.Net;
                if (Text(netText, size * 0.75, PadGold).Width < p.Width * _scale * 1.1) DrawOnPad(dc, netText, size * 0.75, false, c, probe * 0.05, hole);
            }
        }

        /// <summary>One line of a pad's label, centred on the pad <paramref name="c"/>, its top <paramref name="top"/> from the pad's middle.</summary>
        private void DrawOnPad(DrawingContext dc, string s, double size, bool strong, Point c, double top, double hole)
        {
            var probe = Text(s, size, PadGold);
            // the letters' own box (the line's is taller)
            double low = top + probe.Height + probe.OverhangAfter, high = low - probe.Extent, half = probe.Width / 2;
            double near = high <= 0 && low >= 0 ? 0 : Math.Min(Math.Abs(high), Math.Abs(low));
            double far = Math.Sqrt(half * half + Math.Max(high * high, low * low));
            var onHole = LabelOn(Back);
            var ink = near < hole ? onHole : LabelOn(PadGold);
            if (near < hole && far > hole && onHole != LabelOn(PadGold))
                dc.DrawRoundedRectangle(SymbolRenderer.Brush(Back), null, new Rect(c.X - half - 1, c.Y + high - 1, probe.Width + 2, probe.Extent + 2), 2, 2);
            dc.DrawText(Text(s, size, strong ? ink.Strong : ink.Soft), new Point(c.X - half, c.Y + top));
        }

        /// <summary>[b57-ayak-izi-projede] A part whose footprint is not known here: a dashed frame where it stands, its name and the footprint's in it.</summary>
        private void DrawBare(DrawingContext dc, BoardComponent comp)
        {
            var e = comp.Extent();
            Point a = S(e.MinX, e.MinY), b = S(e.MaxX, e.MaxY);
            var pen = new Pen(SymbolRenderer.Brush(Danger), 1.4) { DashStyle = DashStyles.Dash };
            pen.Freeze();
            dc.DrawRectangle(null, pen, new Rect(a, b));
            double size = Math.Max(9, Math.Min(15, 1.1 * _scale));
            var name = Text(comp.RefDes, size, Danger);
            dc.DrawText(name, new Point((a.X + b.X - name.Width) / 2, (a.Y + b.Y) / 2 - name.Height));
            var missing = Text(comp.FootprintId, size * 0.8, A(Danger, 0xC0));
            if (missing.Width < Math.Abs(b.X - a.X) - 4) dc.DrawText(missing, new Point((a.X + b.X - missing.Width) / 2, (a.Y + b.Y) / 2));
        }

        private void DrawSilk(DrawingContext dc, BoardDocument board)
        {
            foreach (var comp in board.Components)
            {
                var fp = FootprintLibrary.Get(comp.FootprintId);
                bool bottom = comp.Side == CopperLayer.Bottom;
                if (bottom && HiddenLayers.Contains(CopperLayer.Bottom) || !bottom && HiddenLayers.Contains(CopperLayer.Top)) continue;
                if (fp == null)
                {
                    DrawBare(dc, comp);
                    continue;
                }

                var pen = P(A(Silk, bottom ? (byte)0x50 : (byte)0x90), Math.Max(1, board.Rules.SilkWidth * _scale));
                foreach (var s in RobotTwin.CoreSim.Pcb.Silk.FootprintStrokes(comp, fp)) dc.DrawLine(pen, S(s.X1, s.Y1), S(s.X2, s.Y2));
                if (_scale > 3)
                {
                    var box = comp.Courtyard(fp);
                    double size = Math.Max(9, Math.Min(15, 1.1 * _scale));
                    var ft = Text(comp.RefDes, size, A(Silk, bottom ? (byte)0x70 : (byte)0xB0));
                    var at = S(box.MinX, box.MinY);
                    dc.DrawText(ft, new Point(at.X, at.Y - ft.Height));
                }
            }

            foreach (var t in board.Texts.Where(t => t.Layer == GraphicLayer.SilkTop || t.Layer == GraphicLayer.SilkBottom))
            {
                var pen = P(A(Silk, t.Layer == GraphicLayer.SilkBottom ? (byte)0x60 : (byte)0xC0), Math.Max(1, t.Thickness * _scale));
                foreach (var s in RobotTwin.CoreSim.Pcb.Silk.TextStrokes(t)) dc.DrawLine(pen, S(s.X1, s.Y1), S(s.X2, s.Y2));
            }
        }

        private void DrawDrawings(DrawingContext dc, BoardDocument board)
        {
            var pen = P(A(Drawing, (byte)0xC0), 1);
            foreach (var d in board.Dimensions)
            {
                foreach (var s in RobotTwin.CoreSim.Pcb.Silk.DimensionStrokes(d, UseMil)) dc.DrawLine(pen, S(s.X1, s.Y1), S(s.X2, s.Y2));
            }

            foreach (var t in board.Texts.Where(t => t.Layer != GraphicLayer.SilkTop && t.Layer != GraphicLayer.SilkBottom))
            {
                var p = P(A(Drawing, (byte)0xC0), Math.Max(1, t.Thickness * _scale));
                foreach (var s in RobotTwin.CoreSim.Pcb.Silk.TextStrokes(t)) dc.DrawLine(p, S(s.X1, s.Y1), S(s.X2, s.Y2));
            }
        }

        private (BoardDocument Board, long Stamp, List<(string Net, PlacedPad A, PlacedPad B)> Lines)? _rats;

        /// <summary>[hava-hatti] The missing connections, looked for again only when the copper or the parts changed: not at each zoom, pan and hover.</summary>
        private List<(string Net, PlacedPad A, PlacedPad B)> RatsNow(BoardDocument board)
        {
            long stamp = BoardConnectivity.Stamp(board);
            if (_rats is not { } was || was.Board != board || was.Stamp != stamp) _rats = was = (board, stamp, board.Ratsnest());
            return was.Lines;
        }

        private void DrawRatsnest(DrawingContext dc, BoardDocument board)
        {
            var pen = P(A(Rats, (byte)0xB0), 1, true);
            // [local-rats] with the board's ratsnest off, KiCad's local ratsnest: the lines of the parts it was switched on for, and of the selected ones
            var own = ShowRatsnest ? null : new HashSet<BoardComponent>(board.Components.Where(c => LocalRatsnest.Contains(c.RefDes)).Concat(_sel.OfType<BoardComponent>()));
            if (own is { Count: 0 }) return;
            foreach (var (net, a, b) in RatsNow(board))
            {
                if (HighlightNet != null && !string.Equals(net, HighlightNet, StringComparison.OrdinalIgnoreCase)) continue;
                if (own != null && !own.Contains(a.Component) && !own.Contains(b.Component)) continue;
                if (!CurvedRatsnest)
                {
                    dc.DrawLine(pen, S(a.X, a.Y), S(b.X, b.Y));
                    continue;
                }

                // [rats-curve] KiCad's curved ratsnest: a gentle bow (a tenth of its length) so lines on one row stay apart
                var p0 = S(a.X, a.Y);
                var p1 = S(b.X, b.Y);
                var mid = new Point((p0.X + p1.X) / 2 - (p1.Y - p0.Y) * 0.1, (p0.Y + p1.Y) / 2 + (p1.X - p0.X) * 0.1);
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(p0, false, false);
                    ctx.QuadraticBezierTo(mid, p1, true, false);
                }

                g.Freeze();
                dc.DrawGeometry(null, pen, g);
            }
        }

        /// <summary>[crosshair] A crosshair across the whole board view through the pointer (KiCad's full-window cursor).</summary>
        public bool FullCrosshair { get; set; }

        protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (FullCrosshair) InvalidateVisual();   // [crosshair] gone with the pointer
        }

        /// <summary>[local-rats] The parts (by reference) whose ratsnest is drawn while the board's is switched off.</summary>
        public HashSet<string> LocalRatsnest { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[locks] KiCad's Override locks: locked parts move, turn and flip like the rest (the lock stays on them).</summary>
        public bool OverrideLocks { get; set; }

        /// <summary>Whether a part's lock holds it now.</summary>
        private bool Held(BoardComponent c) => c.Locked && !OverrideLocks;

        /// <summary>[rats-curve] Draws the ratsnest as gentle curves (KiCad's option): overlapping straight lines on one row are told apart.</summary>
        public bool CurvedRatsnest { get; set; }

        private void DrawSelection(DrawingContext dc, BoardDocument board)
        {
            foreach (var comp in new[] { _hover }.Concat(_sel.OfType<BoardComponent>()))
            {
                if (comp == null) continue;
                var box = comp.Extent();
                var r = new Rect(S(box.MinX, box.MinY), S(box.MaxX, box.MaxY));
                bool sel = _sel.Contains(comp);
                dc.DrawRoundedRectangle(null, P(A(Accent, sel ? (byte)0xD0 : (byte)0x60), 1, false), r, 3, 3);
            }

            var glow = A(Accent, (byte)0x90);
            foreach (var t in _sel.OfType<Track>()) dc.DrawLine(P(glow, t.Width * _scale + 6), S(t.X1, t.Y1), S(t.X2, t.Y2));
            foreach (var v in _sel.OfType<Via>())
            {
                dc.DrawEllipse(null, P(glow, 3), S(v.X, v.Y), v.Diameter / 2 * _scale + 3, v.Diameter / 2 * _scale + 3);
            }

            foreach (var item in _sel)
            {
                DrawSelected(dc, board, item);
            }

            DrawBox(dc);
        }

        private void DrawSelected(DrawingContext dc, BoardDocument board, object item)
        {
            switch (item)
            {
                case Zone z:
                {
                    var pts = z.IsWholeBoard ? board.OutlinePolygon(0.05) : z.Outline;
                    var pen = new Pen(SymbolRenderer.Brush(Accent), 1.6) { DashStyle = DashStyles.Dash };
                    pen.Freeze();
                    dc.DrawGeometry(null, pen, Poly(pts));
                    if (!z.IsWholeBoard)
                    {
                        foreach (var p in z.Outline) dc.DrawRectangle(SymbolRenderer.Brush(Accent), null, new Rect(S(p.X, p.Y) - new Vector(3, 3), new Size(6, 6)));
                    }

                    break;
                }

                case MountingHole h:
                    dc.DrawEllipse(null, P(Accent, 1.6), S(h.X, h.Y), Math.Max(h.Drill, h.PadDiameter) / 2 * _scale + 3, Math.Max(h.Drill, h.PadDiameter) / 2 * _scale + 3);
                    break;
                case BoardGraphic g:   // [graphics]
                    DrawSelectedGraphic(dc, g);
                    break;
                case RuleArea a:   // [keepout]
                    foreach (var p in a.Outline) dc.DrawRectangle(SymbolRenderer.Brush(Accent), null, new Rect(S(p.X, p.Y) - new Vector(3, 3), new Size(6, 6)));
                    dc.DrawGeometry(null, P(Accent, 2), Poly(a.Outline));
                    break;
                case BoardText t:
                {
                    var b = Bounds(RobotTwin.CoreSim.Pcb.Silk.TextStrokes(t));
                    dc.DrawRectangle(null, P(Accent, 1, false), new Rect(S(b.MinX - 0.3, b.MinY - 0.3), S(b.MaxX + 0.3, b.MaxY + 0.3)));
                    break;
                }

                case BoardDimension d:
                    foreach (var s in RobotTwin.CoreSim.Pcb.Silk.DimensionStrokes(d, UseMil)) dc.DrawLine(P(A(Accent, (byte)0xC0), 2), S(s.X1, s.Y1), S(s.X2, s.Y2));
                    break;
            }

            if (item is OutlineSelection && board.Outline.Count >= 3)
            {
                foreach (var p in board.Outline) dc.DrawRectangle(SymbolRenderer.Brush(Accent), null, new Rect(S(p.X, p.Y) - new Vector(3.5, 3.5), new Size(7, 7)));
            }
        }

        private static (double MinX, double MinY, double MaxX, double MaxY) Bounds(IEnumerable<Segment2> segs)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach (var s in segs)
            {
                minX = Math.Min(minX, Math.Min(s.X1, s.X2));
                minY = Math.Min(minY, Math.Min(s.Y1, s.Y2));
                maxX = Math.Max(maxX, Math.Max(s.X1, s.X2));
                maxY = Math.Max(maxY, Math.Max(s.Y1, s.Y2));
            }

            return double.IsInfinity(minX) ? (0, 0, 0, 0) : (minX, minY, maxX, maxY);
        }

        /// <summary>[select-filter] Which kinds of items can be picked (KiCad's Selection Filter).</summary>
        public PcbSelectionFilter SelectionFilter { get; } = new PcbSelectionFilter();

        /// <summary>Marker object selected when the board outline is picked.</summary>
        public sealed class OutlineSelection
        {
        }

        private static readonly OutlineSelection TheOutline = new OutlineSelection();
    }
}
