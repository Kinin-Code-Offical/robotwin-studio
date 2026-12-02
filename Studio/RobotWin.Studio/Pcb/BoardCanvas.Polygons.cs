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
        // ================================================================ polygons: zones and board outline

        private readonly List<PcbPoint> _polyPts = new List<PcbPoint>();

        private void PolygonClick(double x, double y, bool doubleClick)
        {
            var p = Magnet(x, y);   // [magnet] a zone's or the edge's corner on a pad, a track or a drawing
            if (_polyPts.Count > 0) p = Angle45(_polyPts[^1], p);   // [angle45]
            if (_tool == PcbTool.Outline) p = new PcbPoint(Math.Max(0, p.X), Math.Max(0, p.Y));
            if (doubleClick || _polyPts.Count >= 3 && Math.Abs(_polyPts[0].X - p.X) * _scale < 6 && Math.Abs(_polyPts[0].Y - p.Y) * _scale < 6)
            {
                ClosePolygon();
                return;
            }

            if (_polyPts.Count == 0 || !_polyPts[_polyPts.Count - 1].Equals(p)) _polyPts.Add(p);
            InvalidateVisual();
        }

        private bool PolygonKey(Key key)
        {
            switch (key)
            {
                case Key.Enter:
                    ClosePolygon();
                    return true;
                case Key.Back:
                    if (_polyPts.Count > 0) _polyPts.RemoveAt(_polyPts.Count - 1);
                    InvalidateVisual();
                    return true;
                case Key.Escape when _polyPts.Count > 0:
                    _polyPts.Clear();
                    InvalidateVisual();
                    return true;
            }

            return false;
        }

        private void ClosePolygon()
        {
            if (_polyPts.Count < 3)
            {
                Say("En az üç köşe gerekli.");
                return;
            }

            var pts = _polyPts.ToList();
            _polyPts.Clear();
            if (Math.Abs(Polygon.Area(pts)) < 1e-3)
            {
                Say("Alan sıfır; çokgen iptal edildi.");
                return;
            }

            if (_tool == PcbTool.Zone) ZoneDrawn?.Invoke(this, pts);
            else if (_tool == PcbTool.Keepout) KeepoutDrawn?.Invoke(this, pts);   // [keepout]
            else OutlineDrawn?.Invoke(this, pts);
            InvalidateVisual();
        }

        private void DrawPolygonPreview(DrawingContext dc)
        {
            if (_tool != PcbTool.Zone && _tool != PcbTool.Outline && _tool != PcbTool.Keepout || _polyPts.Count == 0) return;
            var color = _tool == PcbTool.Zone ? LayerColor(_activeLayer) : _tool == PcbTool.Keepout ? Danger : SubstrateEdge;
            var pen = P(color, 1.6);
            var cur = Angle45(_polyPts[^1], Magnet(_cursor.X, _cursor.Y));   // [magnet] [angle45]
            var pts = _polyPts.Concat(new[] { cur }).ToList();
            if (pts.Count >= 3) dc.DrawGeometry(SymbolRenderer.Brush(A(color, (byte)0x30)), null, Poly(pts));
            for (int i = 1; i < pts.Count; i++) dc.DrawLine(pen, S(pts[i - 1].X, pts[i - 1].Y), S(pts[i].X, pts[i].Y));
            var dash = new Pen(SymbolRenderer.Brush(A(color, (byte)0x80)), 1) { DashStyle = DashStyles.Dash };
            dash.Freeze();
            dc.DrawLine(dash, S(cur.X, cur.Y), S(pts[0].X, pts[0].Y));
            foreach (var p in _polyPts) dc.DrawRectangle(SymbolRenderer.Brush(color), null, new Rect(S(p.X, p.Y) - new Vector(3, 3), new Size(6, 6)));
        }
    }
}
