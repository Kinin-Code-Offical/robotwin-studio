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
        }

        [Fact]
        public void APrimitiveShapeHasItsOwnVolume()
        {
            var g = new WorldBodyGeometry { Shape = "cylinder-z", Min = new Vec3(-0.01, -0.01, 0), Max = new Vec3(0.01, 0.01, 0.05) };
            Assert.Equal(System.Math.PI * 0.01 * 0.01 * 0.05, CollisionFit.ShapeVolume(g), 12);
        }
    }
}
