using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Pcb;

namespace RobotTwin.CoreSim.Analysis.Thermal
{
    /// <summary>
    /// [render-isi] How well a board spreads heat, from its own layout: copper carries it a thousand times better than the glass
    /// and resin between, so a place's conductivity in the board's plane is its copper's share. The tracks, pads and filled zones
    /// of every copper layer are drawn on a fine raster and each cell takes k = (Σ k_Cu·t·φ + k_FR4·t_board)/t_board, φ its
    /// covered share of a layer t thick. A board used to conduct 0.9 W/m·K whatever was on it: a full ground plane makes it 17.
    /// </summary>
    internal static class BoardCopper
    {
        public const double CopperK = 390, LaminateK = 0.3;   // W/m·K; the laminate's through the board and between its copper

        /// <summary>The raster's step (mm): a 0.3 mm track is seen.</summary>
        private const double Step = 0.2;

        /// <summary>Each cell's conductivity in the board's plane (cells row by row from the board's bottom-left corner, y up).</summary>
        public static double[] Conductivity(BoardDocument board, int nx, int ny)
        {
            double w = board.Width, h = board.Height, thick = board.Stackup.Thickness > 0 ? board.Stackup.Thickness : 1.6;
            int rx = Math.Max(nx, (int)Math.Ceiling(w / Step)), ry = Math.Max(ny, (int)Math.Ceiling(h / Step));
            double sx = w / rx, sy = h / ry;
            var layers = new Dictionary<CopperLayer, bool[]>();
            bool[] On(CopperLayer layer) => layers.TryGetValue(layer, out var l) ? l : layers[layer] = new bool[rx * ry];

            // a shape's places, its box's one by one (y down, as the board counts it)
            void Fill(bool[] raster, double x0, double y0, double x1, double y1, Func<double, double, bool> inside)
            {
                int a0 = Math.Max(0, (int)Math.Floor(x0 / sx)), a1 = Math.Min(rx - 1, (int)Math.Floor(x1 / sx));
                int b0 = Math.Max(0, (int)Math.Floor(y0 / sy)), b1 = Math.Min(ry - 1, (int)Math.Floor(y1 / sy));
                for (int b = b0; b <= b1; b++)
                    for (int a = a0; a <= a1; a++)
                        if (!raster[b * rx + a] && inside((a + 0.5) * sx, (b + 0.5) * sy)) raster[b * rx + a] = true;
            }

            foreach (var t in board.Tracks)
            {
                double r = t.Width / 2;
                Fill(On(t.Layer), Math.Min(t.X1, t.X2) - r, Math.Min(t.Y1, t.Y2) - r, Math.Max(t.X1, t.X2) + r, Math.Max(t.Y1, t.Y2) + r,
                    (x, y) => Pcb.Geometry.PointSegmentDistance(x, y, t.X1, t.Y1, t.X2, t.Y2) <= r);
            }

            foreach (var z in board.Zones)
                foreach (var region in z.FilledRegions)
                {
                    if (region.Outer.Count < 3) continue;
                    Fill(On(z.Layer), region.Outer.Min(p => p.X), region.Outer.Min(p => p.Y), region.Outer.Max(p => p.X), region.Outer.Max(p => p.Y), region.Contains);
                }

            foreach (var c in board.Components)
            {
                if (FootprintLibrary.Get(c.FootprintId) is not { } fp) continue;
                foreach (var pad in fp.Pads)
                {
                    if (pad.NonPlated) continue;
                    var (px, py) = c.ToBoard(pad.X, pad.Y);
                    var (pw, ph) = c.PadSize(pad);
                    bool round = pad.Shape == PadShape.Circle;
                    foreach (var side in pad.IsThroughHole ? new[] { CopperLayer.Top, CopperLayer.Bottom } : new[] { c.Side })
                        Fill(On(side), px - pw / 2, py - ph / 2, px + pw / 2, py + ph / 2, (x, y) => !round || (x - px) * (x - px) + (y - py) * (y - py) <= pw * pw / 4);
                }
            }

            var k = new double[nx * ny];
            var count = new int[nx * ny];
            for (int b = 0; b < ry; b++)
                for (int a = 0; a < rx; a++)
                {
                    int cell = (ny - 1 - Math.Min(ny - 1, b * ny / ry)) * nx + Math.Min(nx - 1, a * nx / rx);
                    count[cell]++;
                    foreach (var (layer, raster) in layers)
                        if (raster[b * rx + a]) k[cell] += CopperK * (PcbLayers.IsOuter(layer) ? board.Rules.CopperThicknessUm : board.Stackup.InnerCopperUm) * 1e-3 / thick;
                }

            for (int i = 0; i < k.Length; i++) k[i] = LaminateK + k[i] / Math.Max(1, count[i]);
            return k;
        }
    }
}
