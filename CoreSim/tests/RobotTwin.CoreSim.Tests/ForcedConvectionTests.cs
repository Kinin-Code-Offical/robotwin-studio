using System;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Mechanics;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cht] The correlations a part too small for the flow grid takes its h from: Churchill–Bernstein's cylinder against
    /// Hilpert's table (within 10 % at Re 2270), Whitaker's sphere reaching conduction's Nu 2 in still air, Churchill–Ozoe's
    /// plate against Pohlhausen's 0.664·Re^½·Pr^⅓ (1.8 % under it for air, its own correction for the Prandtl number), and a part's shape, turn and the air's direction
    /// choosing among them.
    /// </summary>
    public class ForcedConvectionTests
    {
        private const double Nu = 1.5e-5, K = 0.0257, Pr = 0.71;

        [Fact]
        public void TheCorrelationsMeetTheirReferences()
        {
            double re = 2267;
            double hilpert = 0.683 * Math.Pow(re, 0.466) * Math.Cbrt(Pr);
            Assert.InRange(ForcedConvection.Cylinder(re, Pr) / hilpert, 0.9, 1.1);
            Assert.Equal(2, ForcedConvection.Sphere(0, Pr), 12);
            double pohlhausen = 0.664 * Math.Sqrt(1e4) * Math.Cbrt(Pr);
            Assert.InRange(ForcedConvection.Plate(1e4, Pr) / pohlhausen, 0.98, 1.0);   // 0.982 for air: its Prandtl correction
            Assert.True(ForcedConvection.Plate(2e6, Pr) > ForcedConvection.Plate(4.99e5, Pr) * 2, "the turbulent layer carries more");
        }

        [Fact]
        public void APartsShapeAndTheAirsDirectionChooseTheLaw()
        {
            var cyl = new Vec3(0.00425, 0.00425, 0.01);   // Ø8.5 × 20 mm, its axis along z
            var across = ForcedConvection.Part("cylinder", cyl, Quat.Identity, new Vec3(4, 0, 0), Nu, K, Pr);
            Assert.Equal(ForcedConvection.Cylinder(4 * 0.0085 / Nu, Pr) * K / 0.0085, across.H, 9);
            Assert.Contains("Churchill–Bernstein", across.Law);
            var along = ForcedConvection.Part("cylinder", cyl, Quat.Identity, new Vec3(0, 0, 4), Nu, K, Pr);
            Assert.Equal(ForcedConvection.Plate(4 * 0.02 / Nu, Pr) * K / 0.02, along.H, 9);
            var sphere = ForcedConvection.Part("sphere", new Vec3(0.01, 0.01, 0.01), Quat.Identity, new Vec3(0, 3, 0), Nu, K, Pr);
            Assert.Equal(ForcedConvection.Sphere(3 * 0.02 / Nu, Pr) * K / 0.02, sphere.H, 9);
            // a board 60 × 40 × 1.6 mm with the air along its 60 mm side: a plate that long
            var board = ForcedConvection.Part("box", new Vec3(0.03, 0.02, 0.0008), Quat.Identity, new Vec3(2, 0, 0), Nu, K, Pr);
            Assert.Equal(ForcedConvection.Plate(2 * 0.06 / Nu, Pr) * K / 0.06, board.H, 9);
            // a cube: a bluff block, a cylinder its side across
            var cube = ForcedConvection.Part("box", new Vec3(0.01, 0.01, 0.01), Quat.Identity, new Vec3(2, 0, 0), Nu, K, Pr);
            Assert.Equal(ForcedConvection.Cylinder(2 * 0.02 / Nu, Pr) * K / 0.02, cube.H, 9);
            Assert.Equal(0, ForcedConvection.Part("box", new Vec3(0.01, 0.01, 0.01), Quat.Identity, Vec3.Zero, Nu, K, Pr).H);
        }
    }
}
