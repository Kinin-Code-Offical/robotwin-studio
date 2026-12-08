using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dunya-duzenleme] The ground made larger keeps what is on it (Extend), and a kilometre square is a ground (2049 × 2049
    /// points; it was 1025 × 1025, the panel held 50 m).
    /// </summary>
    public class TerrainExtendTests
    {
        [Fact]
        public void ExtendingKeepsTheSculptedAndPaintedGroundWhereItIs()
        {
            var map = new TerrainMap(4, 3, 0.1, 0, 0, "grass");
            var brush = new TerrainBrush { Radius = 0.5, Hardness = 0.5, Layer = TerrainLayers.IndexOf("sand") };
            TerrainSculpt.Raise(map, brush, 1.2, 0.4, 0.2);
            TerrainSculpt.Paint(map, brush, -1.0, -0.5, 1);
            var next = map.Extended(1, 0, 0, 2)!;
            Assert.NotNull(next);
            Assert.Equal(map.CellSize, next.CellSize, 9);
            Assert.Equal(5, next.Width, 6);
            Assert.Equal(5, next.Depth, 6);
            Assert.Equal(map.OriginX - 1, next.OriginX, 6);
            Assert.Equal(map.OriginY, next.OriginY, 6);
            int sand = TerrainLayers.IndexOf("sand");
            for (int r = 0; r < map.Rows; r += 3)
            for (int c = 0; c < map.Columns; c += 3)
            {
                double x = map.VertexX(c), y = map.VertexY(r);
                Assert.Equal(map.Height(x, y), next.Height(x, y), 6);   // the bump where it was, not stretched
                Assert.Equal(map.LayerWeights(sand)![map.Index(c, r)], next.LayerWeights(sand)![next.Index(c + 10, r)]);
            }

            // the new ground carries on its edge: the west strip as the old west edge, the north as the old north edge
            Assert.Equal(map.Height(map.OriginX, 0.4), next.Height(map.OriginX - 0.8, 0.4), 6);
            Assert.Equal(map.Height(1.2, map.OriginY + map.Depth), next.Height(1.2, map.OriginY + map.Depth + 1.5), 6);
            Assert.Null(map.Extended(0, 0, 0, 0));
        }

        [Fact]
        public void AKilometreSquareIsAGroundAtHalfAMetreAndTheLimitHolds()
        {
            var km = new TerrainMap(1000, 1000, 0.5, 0, 0, "grass");
            Assert.Equal(2001, km.Columns);
            Assert.Equal(2001, km.Rows);
            Assert.Equal(0.5, km.CellSize, 9);
            Assert.Null(km.Extended(50, 0, 0, 0));   // 2101 × 2001 points: past 2049 × 2049
            Assert.NotNull(km.Extended(10, 0, 0, 0));
            var fine = new TerrainMap(1000, 1000, 0.1, 0, 0, "grass");   // asked too fine: the cell grows to fit
            Assert.True((long)fine.Columns * fine.Rows <= TerrainMap.MaxSamples);
            Assert.True(fine.CellSize > 0.1);
        }
    }
}
