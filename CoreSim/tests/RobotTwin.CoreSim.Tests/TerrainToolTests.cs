using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dunya-duzenleme] The terrace, pinch and smudge brushes: a slope turns into flat steps, an offset bump is drawn towards
    /// the brush's centre, and a bump is carried along the brush's move.
    /// </summary>
    public class TerrainToolTests
    {
        private static (double X, double Height) Peak(TerrainMap map, double y)
        {
            double bx = 0, bh = double.MinValue;
            for (int c = 0; c < map.Columns; c++)
            {
                double x = map.VertexX(c), h = map.Height(x, y);
                if (h > bh) (bx, bh) = (x, h);
            }

            return (bx, bh);
        }

        [Fact]
        public void TerraceTurnsASlopeIntoFlatSteps()
        {
            var map = new TerrainMap(2, 2, 0.02);
            map.Fill((x, y) => 0.1 * x);
            var b = new TerrainBrush { Radius = 0.6, Hardness = 1 };
            TerrainSculpt.Terrace(map, b, 0, 0, 0.02, 1);
            int onStep = 0, inside = 0;
            for (int c = 0; c < map.Columns; c++)
            {
                double x = map.VertexX(c);
                if (Math.Abs(x) > 0.5) continue;
                inside++;
                double h = map.Height(x, 0), k = Math.Round(h / 0.02);
                if (Math.Abs(h - k * 0.02) < 1e-5) onStep++;
                Assert.InRange(h, 0.1 * x - 0.02 - 1e-5, 0.1 * x + 1e-5);   // never above the slope, never a step below
            }

            Assert.True(onStep >= inside * 0.8, onStep + " of " + inside);
            Assert.Equal(0.1 * 0.8, map.Height(0.8, 0), 5);   // outside the brush the slope is untouched
        }

        [Fact]
        public void PinchDrawsABumpTowardsTheCentreAndInvertPushesItOut()
        {
            TerrainMap Bump()
            {
                var m = new TerrainMap(2, 2, 0.01);
                m.Fill((x, y) => 0.05 * Math.Exp(-((x - 0.3) * (x - 0.3) + y * y) / (2 * 0.05 * 0.05)));
                return m;
            }

            var b = new TerrainBrush { Radius = 0.6, Hardness = 0.8 };
            var a = Bump();
            for (int i = 0; i < 3; i++) TerrainSculpt.Pinch(a, b, 0, 0, 1);   // 0.3 m × 0.8³
            Assert.InRange(Peak(a, 0).X, 0.1, 0.22);

            var o = Bump();
            for (int i = 0; i < 2; i++) TerrainSculpt.Pinch(o, b, 0, 0, -1);
            Assert.InRange(Peak(o, 0).X, 0.35, 0.6);
        }

        [Fact]
        public void SmudgeCarriesTheGroundAlongTheMove()
        {
            var map = new TerrainMap(2, 2, 0.01);
            map.Fill((x, y) => 0.05 * Math.Exp(-((x + 0.1) * (x + 0.1) + y * y) / (2 * 0.04 * 0.04)));
            var b = new TerrainBrush { Radius = 0.3, Hardness = 1 };
            double before = Peak(map, 0).X;
            for (int i = 0; i < 10; i++) TerrainSculpt.Smudge(map, b, -0.1 + 0.02 * i, 0, 0.02, 0, 1);
            var after = Peak(map, 0);
            Assert.InRange(after.X - before, 0.15, 0.25);
            Assert.InRange(after.Height, 0.045, 0.055);   // carried, not flattened
            Assert.Equal(default, TerrainSculpt.Smudge(map, b, 0, 0, 0, 0, 1));   // no move, no change
        }
    }
}
