using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [govde-zarf] The body a design's board gives the physics, with a window or without: the convex hull of its laminate, cut
    /// to the outline it was drawn with, and of the parts standing on it, each over its footprint as high as its body. As a box
    /// as high as its one terminal block it weighed as much up there all over; a run without a window had that box and the app a
    /// hull of its own.
    /// </summary>
    public static class BoardBody
    {
        /// <summary>A hull of more points than this is taken on a coarser grid.</summary>
        public const int MaxVertices = 120;

        /// <summary>What a courtyard keeps clear around the part it is drawn for (mm; <see cref="Footprint.FitCourtyard"/>).</summary>
        private const double Clear = 0.25;

        /// <summary>The hull's points in the board object's frame (metres: centred, its lower face at z = 0); null when it spans no volume.</summary>
        /// <param name="off">Parts the chosen alternative leaves off the board.</param>
        public static List<Vec3>? Hull(BoardDocument board, ICollection<string>? off = null)
        {
            double w = board.Width, h = board.Height;
            var points = new List<Vec3>();
            var outline = board.OutlinePolygon(0.02).Select(p => (p.X, p.Y)).ToList();
            if (outline.Count < 3) outline = new List<(double, double)> { (0, 0), (w, 0), (w, h), (0, h) };
            foreach (var (x, y) in outline) Post(x, y, PinPlaces.BoardThickness);
            foreach (var on in board.Components)
            {
                if (on.Side == CopperLayer.Bottom || on.FootprintId.StartsWith("WIRE-", StringComparison.OrdinalIgnoreCase)) continue;   // (what hangs under it is let into the floor, a battery's wires are all there is of it here)
                if (FootprintLibrary.Get(on.FootprintId) is not { } fp || off?.Contains(on.RefDes) == true) continue;
                double top = PinPlaces.BoardThickness + PinPlaces.BodyHeight(fp);
                foreach (double x in new[] { fp.CourtyardMinX + Clear, fp.CourtyardMaxX - Clear })
                    foreach (double y in new[] { fp.CourtyardMinY + Clear, fp.CourtyardMaxY - Clear })
                    {
                        var (bx, by) = on.ToBoard(x, y);
                        Post(bx, by, top);
                    }
            }

            for (double grid = 1e-4; ; grid *= 2)
            {
                var hull = ConvexHull.Compute(points.Select(p => new Vec3(Math.Round(p.X / grid) * grid, Math.Round(p.Y / grid) * grid, Math.Round(p.Z / grid) * grid)).Distinct().ToList());
                if (hull.IsDegenerate) return null;
                if (hull.Vertices.Count <= MaxVertices || grid > 0.004) return hull.Vertices.ToList();
            }

            void Post(double x, double y, double top)
            {
                points.Add(new Vec3(x - w / 2, h / 2 - y, 0) * 1e-3);
                points.Add(new Vec3(x - w / 2, h / 2 - y, top) * 1e-3);
            }
        }
    }
}
