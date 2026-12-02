using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[d10-3] The collision shape against the model, in numbers.</summary>
    public class CollisionFitTests
    {
        /// <summary>An L bracket of two 10 × 10 × 2 mm plates: its hull fills the corner, its box more.</summary>
        [Fact]
        public void AHullAddsTheCornerAndABoxMore()
        {
            var v = new List<Vec3>();
            var t = new List<int>();
            void Box(double x0, double y0, double z0, double x1, double y1, double z1)
            {
                int s = v.Count;
                for (int i = 0; i < 8; i++) v.Add(new Vec3((i & 1) == 0 ? x0 : x1, (i & 2) == 0 ? y0 : y1, (i & 4) == 0 ? z0 : z1));
                int[] f = { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 };
                foreach (int k in f) t.Add(s + k);
            }

            Box(0, 0, 0, 0.010, 0.010, 0.002);      // the base
            Box(0, 0, 0.002, 0.002, 0.010, 0.010);  // the upright
            double model = 0.010 * 0.010 * 0.002 + 0.002 * 0.010 * 0.008;
            Assert.Equal(model, System.Math.Abs(CollisionFit.EnclosedVolume(v, t)), 9);
            var hull = new WorldBodyGeometry { Shape = "hull", Hull = v, Min = new Vec3(0, 0, 0), Max = new Vec3(0.01, 0.01, 0.01) };
            var fit = CollisionFit.Of(v, t, hull);
            Assert.True(fit.ShapeRatio > 1.5 && fit.ShapeRatio < 2.0, fit.ShapeRatio.ToString());   // the hull fills half the corner
            Assert.Equal(1e-6 / model, fit.BoxRatio, 3);   // the 10 mm cube
            // [d10-3b] the hull's face across the corner stands 4 mm off both plates at its middle
            Assert.InRange(fit.ShapeBeyond * 1000, 3.5, 4.3);
            Assert.InRange(fit.ModelBeyond * 1000, 0, 0.01);   // a hull holds every vertex
        }

        private static (List<Vec3> V, List<int> T) Ball(double r, int rings = 24, int segs = 48)
        {
            var v = new List<Vec3>();
            var t = new List<int>();
            for (int i = 0; i <= rings; i++)
            {
                double th = System.Math.PI * i / rings;
                for (int j = 0; j < segs; j++)
                {
                    double ph = 2 * System.Math.PI * j / segs;
                    v.Add(new Vec3(r * System.Math.Sin(th) * System.Math.Cos(ph), r * System.Math.Sin(th) * System.Math.Sin(ph), r * System.Math.Cos(th)));
                }
            }

            for (int i = 0; i < rings; i++)
            for (int j = 0; j < segs; j++)
            {
                int a = i * segs + j, b = i * segs + (j + 1) % segs, c = a + segs, d = b + segs;
                t.AddRange(new[] { a, c, b, b, c, d });
            }

            return (v, t);
        }

        [Fact]
        public void ABoxRoundABallReachesOutAtItsCorners()
        {
            // [d10-3b] a 100 mm cube round a Ø100 ball: its corners stand (√3 − 1) × 50 = 36.6 mm off the ball
            var (v, t) = Ball(0.05);
            var box = new WorldBodyGeometry { Shape = "box", Min = new Vec3(-0.05, -0.05, -0.05), Max = new Vec3(0.05, 0.05, 0.05) };
            var fit = CollisionFit.Of(v, t, box);
            Assert.InRange(fit.ShapeBeyond * 1000, 35.5, 38.5);
            Assert.InRange(fit.ModelBeyond * 1000, 0, 0.01);
            var ball = new WorldBodyGeometry { Shape = "sphere", Min = box.Min, Max = box.Max };
            Assert.InRange(CollisionFit.Of(v, t, ball).ShapeBeyond * 1000, 0, 0.8);   // a ball shape on a faceted ball: within its facets
        }

        [Fact]
        public void APinOutOfTheShapeIsMeasuredThoughTheVolumesAgree()
        {
            // [d10-3b] a 20 mm block with a 2 × 2 × 15 mm pin on top, its shape the block's box: the pin collides with nothing
            var v = new List<Vec3>();
            var t = new List<int>();
            void Box(double x0, double y0, double z0, double x1, double y1, double z1)
            {
                int s = v.Count;
                for (int i = 0; i < 8; i++) v.Add(new Vec3((i & 1) == 0 ? x0 : x1, (i & 2) == 0 ? y0 : y1, (i & 4) == 0 ? z0 : z1));
                int[] f = { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 };
                foreach (int k in f) t.Add(s + k);
            }

            Box(0, 0, 0, 0.02, 0.02, 0.02);
            Box(0.009, 0.009, 0.02, 0.011, 0.011, 0.035);
            var g = new WorldBodyGeometry { Shape = "box", Min = Vec3.Zero, Max = new Vec3(0.02, 0.02, 0.02) };
            var fit = CollisionFit.Of(v, t, g);
            Assert.InRange(fit.ShapeRatio, 0.98, 1.0);   // the volumes nearly agree
            Assert.InRange(fit.ModelBeyond * 1000, 14.9, 15.1);
        }

        [Fact]
        public void APrimitiveShapeHasItsOwnVolume()
        {
            var g = new WorldBodyGeometry { Shape = "cylinder-z", Min = new Vec3(-0.01, -0.01, 0), Max = new Vec3(0.01, 0.01, 0.05) };
            Assert.Equal(System.Math.PI * 0.01 * 0.01 * 0.05, CollisionFit.ShapeVolume(g), 12);
        }
    }
}
