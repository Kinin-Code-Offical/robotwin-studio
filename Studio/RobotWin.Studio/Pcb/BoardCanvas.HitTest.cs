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
        // ================================================================ hit testing

        private BoardComponent? HitComponent(double x, double y)
        {
            if (Board == null) return null;
            foreach (var comp in Board.Components.AsEnumerable().Reverse())
            {
                var fp = FootprintLibrary.Get(comp.FootprintId);
                if (fp == null) continue;
                if (comp.Side == CopperLayer.Bottom && HiddenLayers.Contains(CopperLayer.Bottom) || comp.Side == CopperLayer.Top && HiddenLayers.Contains(CopperLayer.Top)) continue;
                var b = comp.Courtyard(fp);
                if (x >= b.MinX && x <= b.MaxX && y >= b.MinY && y <= b.MaxY) return comp;
            }

            return null;
        }

        private Track? HitTrack(double x, double y)
        {
            if (Board == null) return null;
            Track? best = null;
            double bestD = double.PositiveInfinity;
            foreach (var t in Board.Tracks)
            {
                if (!Visible(t.Layer)) continue;
                double d = Geometry.PointSegmentDistance(x, y, t.X1, t.Y1, t.X2, t.Y2);
                double tol = Math.Max(t.Width / 2, 4 / _scale);
                if (d > tol) continue;
                if (t.Layer == _activeLayer) d -= 1000;   // prefer the active layer
                if (d < bestD)
                {
                    bestD = d;
                    best = t;
                }
            }

            return best;
        }

        private Via? HitVia(double x, double y) =>
            Board?.Vias.FirstOrDefault(v => Math.Sqrt((v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y)) <= Math.Max(v.Diameter / 2, 4 / _scale));

        private PlacedPad? HitPad(double x, double y)
        {
            if (Board == null) return null;
            PlacedPad? best = null;
            foreach (var p in Board.Pads())
            {
                if (!p.Pad.IsThroughHole && !Visible(p.SmdLayer)) continue;
                if (Math.Abs(x - p.X) <= p.Width / 2 + 0.1 && Math.Abs(y - p.Y) <= p.Height / 2 + 0.1)
                {
                    if (best == null || p.Pad.IsThroughHole || p.SmdLayer == _activeLayer) best = p;
                }
            }

            return best;
        }

        private MountingHole? HitHole(double x, double y) =>
            Board?.MountingHoles.FirstOrDefault(h => Math.Sqrt((h.X - x) * (h.X - x) + (h.Y - y) * (h.Y - y)) <= Math.Max(h.Drill, h.PadDiameter) / 2 + 0.2);

        private BoardText? HitText(double x, double y)
        {
            if (Board == null) return null;
            foreach (var t in Board.Texts.AsEnumerable().Reverse())
            {
                var b = Bounds(RobotTwin.CoreSim.Pcb.Silk.TextStrokes(t));
                if (x >= b.MinX - 0.3 && x <= b.MaxX + 0.3 && y >= b.MinY - 0.3 && y <= b.MaxY + 0.3) return t;
            }

            return null;
        }

        private BoardDimension? HitDimension(double x, double y)
        {
            if (Board == null || !ShowDrawings) return null;
            foreach (var d in Board.Dimensions)
            {
                var geo = d.Geometry();
                if (geo.Lines.Any(l => Geometry.PointSegmentDistance(x, y, l.X1, l.Y1, l.X2, l.Y2) <= 5 / _scale)) return d;   // [dims] any of its lines
                if (Math.Abs(x - geo.TextX) < 2 && Math.Abs(y - geo.TextY) < d.TextSize) return d;
            }

            return null;
        }

        private Zone? HitZoneEdge(double x, double y)
        {
            if (Board == null) return null;
            double tol = 5 / _scale;
            foreach (var z in Board.Zones.OrderByDescending(z => z.Layer == _activeLayer))
            {
                if (!Visible(z.Layer)) continue;
                var pts = z.IsWholeBoard ? null : z.Outline;
                if (pts == null) continue;
                for (int i = 0; i < pts.Count; i++)
                {
                    var a = pts[i];
                    var b = pts[(i + 1) % pts.Count];
                    if (Geometry.PointSegmentDistance(x, y, a.X, a.Y, b.X, b.Y) <= tol) return z;
                }
            }

            return null;
        }

        private bool HitOutlineEdge(double x, double y)
        {
            if (Board == null) return false;
            var poly = Board.OutlinePolygon(0.05);
            double tol = 5 / _scale;
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                if (Geometry.PointSegmentDistance(x, y, a.X, a.Y, b.X, b.Y) <= tol) return true;
            }

            return false;
        }

        /// <summary>Net of the copper under the point (pad, via, track, zone fill), for highlighting.</summary>
        public string? NetAt(double x, double y)
        {
            if (Board == null) return null;
            var pad = HitPad(x, y);
            if (pad != null && pad.Value.Net.Length > 0) return pad.Value.Net;
            var via = HitVia(x, y);
            if (via != null) return via.Net;
            var t = HitTrack(x, y);
            if (t != null) return t.Net;
            foreach (var z in Board.Zones.Where(z => z.Layer == _activeLayer && z.IsFilled))
            {
                if (Polygon.AnyContains(z.FilledRegions, x, y)) return z.Net;
            }

            return null;
        }
    }
}
