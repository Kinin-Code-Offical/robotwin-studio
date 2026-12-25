using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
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

        /// <summary>
        /// [gercek-yuzey] The board as a solid in the same frame: its laminate, cut to its outline and open at its mounting holes,
        /// and the parts standing on it, each a box as high as its body. A screw goes through its hole here, and what stands beside
        /// the tallest part is beside it.
        /// </summary>
        /// <param name="off">Parts the chosen alternative leaves off the board.</param>
        public static MeshModel Solid(BoardDocument board, ICollection<string>? off = null)
        {
            Vec2 At(double x, double y) => new Vec2((x - board.Width / 2) * 1e-3, (board.Height / 2 - y) * 1e-3);
            static double Area(IReadOnlyList<Vec2> p) => Enumerable.Range(0, p.Count).Sum(i => p[i].X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * p[i].Y) / 2;

            var outline = board.OutlinePolygon(0.02).Select(p => At(p.X, p.Y)).ToList();
            if (outline.Count < 3) outline = new List<Vec2> { At(0, 0), At(board.Width, 0), At(board.Width, board.Height), At(0, board.Height) };
            if (Area(outline) < 0) outline.Reverse();
            var rings = new List<IReadOnlyList<Vec2>> { outline };
            foreach (var hole in board.MountingHoles.Where(h => h.Drill > 0))
            {
                const int around = 32;   // its flats outside the drilled circle: a screw as wide as the hole goes through
                double r = hole.Drill / 2 / Math.Cos(Math.PI / around);
                var ring = Enumerable.Range(0, around).Select(i => At(hole.X + r * Math.Cos(2 * Math.PI * i / around), hole.Y + r * Math.Sin(2 * Math.PI * i / around))).ToList();
                if (Area(ring) > 0) ring.Reverse();
                if (ring.All(p => WithinOutline(outline, p))) rings.Add(ring);
            }

            var mesh = new MeshModel();
            var flat = rings.SelectMany(r => r).ToList();
            double top = PinPlaces.BoardThickness * 1e-3;
            foreach (double z in new[] { 0, top })
                foreach (var p in flat) mesh.Vertices.Add(new Vec3(p.X, p.Y, z));
            int n = flat.Count;
            var tris = Triangulator.Triangulate(outline, rings.Skip(1).ToList());
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                mesh.AddTriangle(tris[i], tris[i + 2], tris[i + 1]);
                mesh.AddTriangle(n + tris[i], n + tris[i + 1], n + tris[i + 2]);
            }

            int start = 0;
            foreach (var ring in rings)
            {
                for (int i = 0; i < ring.Count; i++)
                {
                    int a = start + i, b = start + (i + 1) % ring.Count;
                    mesh.AddTriangle(a, b, n + b);
                    mesh.AddTriangle(a, n + b, n + a);
                }

                start += ring.Count;
            }

            foreach (var on in board.Components)
            {
                if (on.Side == CopperLayer.Bottom || on.FootprintId.StartsWith("WIRE-", StringComparison.OrdinalIgnoreCase)) continue;
                if (FootprintLibrary.Get(on.FootprintId) is not { } fp || off?.Contains(on.RefDes) == true) continue;
                double x0 = fp.CourtyardMinX + Clear, x1 = fp.CourtyardMaxX - Clear, y0 = fp.CourtyardMinY + Clear, y1 = fp.CourtyardMaxY - Clear, high = PinPlaces.BodyHeight(fp) * 1e-3;
                if (!(x1 > x0 && y1 > y0 && high > 0)) continue;
                var foot = new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) }.Select(c => on.ToBoard(c.Item1, c.Item2)).Select(c => At(c.Item1, c.Item2)).ToList();
                if (Area(foot) < 0) foot.Reverse();
                int first = mesh.Vertices.Count;
                foreach (double z in new[] { top, top + high })
                    foreach (var p in foot) mesh.Vertices.Add(new Vec3(p.X, p.Y, z));
                mesh.AddTriangle(first, first + 2, first + 1);
                mesh.AddTriangle(first, first + 3, first + 2);
                mesh.AddTriangle(first + 4, first + 5, first + 6);
                mesh.AddTriangle(first + 4, first + 6, first + 7);
                for (int i = 0; i < 4; i++)
                {
                    int a = first + i, b = first + (i + 1) % 4;
                    mesh.AddTriangle(a, b, b + 4);
                    mesh.AddTriangle(a, b + 4, a + 4);
                }
            }

            return mesh;
        }

        /// <summary>
        /// [parca-kopma] The board as convex solids once parts came off it (the board object's frame): its laminate, and the parts still on it
        /// taken together as far as no place left empty lies between them.
        /// </summary>
        public static List<List<Vec3>> Blocks(BoardDocument board, IEnumerable<PartMount> on, IReadOnlyList<PartMount> lost)
        {
            var outline = board.OutlinePolygon(0.05).Select(p => (p.X, p.Y)).ToList();
            if (outline.Count < 3) outline = new List<(double, double)> { (0, 0), (board.Width, 0), (board.Width, board.Height), (0, board.Height) };
            double thick = (board.Stackup?.Thickness is > 0 and var made ? made : 1.6) * 1e-3;
            var blocks = new List<List<Vec3>> { new[] { 0, thick }.SelectMany(z => outline.Select(p => new Vec3((p.Item1 - board.Width / 2) * 1e-3, (board.Height / 2 - p.Item2) * 1e-3, z))).ToList() };
            blocks.AddRange(Standing(on, lost));
            return blocks;
        }

        /// <summary>The parts on a board as convex solids, taken together as far as nothing that is gone from it lies between them.</summary>
        internal static List<List<Vec3>> Standing(IEnumerable<PartMount> on, IReadOnlyList<PartMount> lost)
        {
            var blocks = new List<List<Vec3>>();
            foreach (var side in on.GroupBy(p => p.Under)) Take(side.ToList(), lost.Where(p => p.Under == side.Key).ToList());
            return blocks;

            void Take(List<PartMount> parts, List<PartMount> gone)
            {
                double x0 = parts.Min(p => p.Low.X), x1 = parts.Max(p => p.High.X), y0 = parts.Min(p => p.Low.Y), y1 = parts.Max(p => p.High.Y);
                if (parts.Count == 1 || !gone.Any(g => g.Low.X < x1 && g.High.X > x0 && g.Low.Y < y1 && g.High.Y > y0))
                {
                    blocks.Add(parts.SelectMany(p => p.Body().Vertices).ToList());
                    return;
                }

                bool wide = x1 - x0 > y1 - y0;
                var row = parts.OrderBy(p => wide ? p.Middle.X : p.Middle.Y).ThenBy(p => p.RefDes, StringComparer.Ordinal).ToList();
                Take(row.Take(row.Count / 2).ToList(), gone);
                Take(row.Skip(row.Count / 2).ToList(), gone);
            }
        }

        private static bool WithinOutline(IReadOnlyList<Vec2> ring, Vec2 p)
        {
            bool within = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                if (ring[i].Y > p.Y != ring[j].Y > p.Y && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X) within = !within;
            return within;
        }
    }
}
