using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [dunya-duzenleme] The terrace, pinch and smudge brushes: a slope turns into flat steps, an offset bump is drawn towards
    /// the brush's centre, and a bump is carried along the brush's move. The brush's shapes (a turned square reaching its
    /// corners, a rock's uneven edge, blotches) and erosion at each layer's own angle of repose.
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

        [Fact]
        public void ASquareBrushReachesItsCornersAndTurns()
        {
            var b = new TerrainBrush { Radius = 0.3, Hardness = 1, Shape = TerrainBrushShape.Square };
            Assert.Equal(1, b.Weight(0.28, 0.28));                                   // a corner: past the radius, inside the square
            Assert.Equal(0, new TerrainBrush { Radius = 0.3, Hardness = 1 }.Weight(0.28, 0.28));
            Assert.Equal(0.3 * Math.Sqrt(2), b.Reach, 9);
            var map = new TerrainMap(1.2, 1.2, 0.01);
            TerrainSculpt.Raise(map, b, 0, 0, 0.01);
            Assert.Equal(0.01, map.Height(0.28, 0.28), 5);                            // the sculpt works out to the corner

            b.Rotation = 45;
            Assert.Equal(0, b.Weight(0.28, 0.28));                                   // turned: that corner is now outside
            Assert.Equal(1, b.Weight(0.4, 0));
            Assert.Equal(0.3, b.Extent(Math.PI / 4), 9);
            Assert.Equal(0.3 * Math.Sqrt(2), b.Extent(0), 9);
        }

        [Fact]
        public void ARockBrushHasAnUnevenEdgeAndABlotchBrushHasHoles()
        {
            var rock = new TerrainBrush { Radius = 0.5, Hardness = 1, Shape = TerrainBrushShape.Rock };
            int cut = 0;
            for (int i = 0; i < 72; i++)
            {
                double a = 2 * Math.PI * i / 72, ca = Math.Cos(a), sa = Math.Sin(a);
                Assert.Equal(1, rock.Weight(0.29 * ca, 0.29 * sa));                  // whole inside 0.6 of its radius
                Assert.Equal(0, rock.Weight(0.501 * ca, 0.501 * sa));                // never past its radius
                if (rock.Weight(0.42 * ca, 0.42 * sa) == 0) cut++;
                Assert.InRange(rock.Extent(a), 0.3, 0.5);
            }

            Assert.InRange(cut, 8, 64);                                               // its edge comes in on some sides only

            var blotch = new TerrainBrush { Radius = 0.5, Hardness = 1, Shape = TerrainBrushShape.Blotch };
            double lo = 1, hi = 0;
            for (double x = -0.3; x <= 0.3; x += 0.02)
            for (double y = -0.3; y <= 0.3; y += 0.02)
            {
                double w = blotch.Weight(x, y);
                Assert.InRange(w, 0, 1);
                lo = Math.Min(lo, w);
                hi = Math.Max(hi, w);
            }

            Assert.True(lo < 0.3 && hi > 0.9, lo + " … " + hi);
        }

        [Fact]
        public void ErosionSettlesEachLayerAtItsOwnAngleOfRepose()
        {
            double tan40 = Math.Tan(40 * Math.PI / 180);
            TerrainMap Cone(string layer)
            {
                var m = new TerrainMap(1.2, 1.2, 0.01, 0, 0, layer);
                m.Fill((x, y) => Math.Max(0, 0.2 - tan40 * Math.Sqrt(x * x + y * y)));
                return m;
            }

            var b = new TerrainBrush { Radius = 0.5, Hardness = 1 };
            var sand = Cone("sand");                                                  // 34°: a 40° heap slumps
            TerrainSculpt.Erode(sand, b, 0, 0, 20, 1);
            Assert.True(sand.Height(0, 0) < 0.199, sand.Height(0, 0).ToString());

            var grass = Cone("grass");                                                // 45°: it stands
            TerrainSculpt.Erode(grass, b, 0, 0, 20, 1);
            Assert.Equal(0.2, grass.Height(0, 0), 6);

            TerrainSculpt.Erode(grass, b, 0, 0, 20, 1, talusDeg: 30);                 // an angle given wins
            Assert.True(grass.Height(0, 0) < 0.199, grass.Height(0, 0).ToString());
        }
    }
}
