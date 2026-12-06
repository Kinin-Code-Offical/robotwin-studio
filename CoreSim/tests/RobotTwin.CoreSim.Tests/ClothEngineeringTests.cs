using System;
using System.IO;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [kumas-muhendislik] A cloth's engineering read-out: its strain and stress map (a strip hung with a block carries the
    /// block's and the strip's own weight below as N = F/W), its bending energy (a short strip overhanging a table edge holds
    /// q²·l⁵/(40·B·w), the cantilever's under its own weight), and its deformed mesh as OBJ.
    /// </summary>
    public class ClothEngineeringTests
    {
        private static readonly SheetStiffness Cotton = new SheetStiffness(5000, 5000, 50, 1e-4, 1e-4, 0.15);
        private readonly ITestOutputHelper _out;

        public ClothEngineeringTests(ITestOutputHelper output) => _out = output;

        private static void Run(PhysicsScene scene, ClothSheet cloth, double seconds, double dt = 1e-3)
        {
            for (int i = 0, n = (int)Math.Round(seconds / dt); i < n; i++)
            {
                scene.Step(dt);
                cloth.Step(scene, dt);
            }
        }

        [Fact]
        public void AHungStripsForcePerWidthIsTheWeightBelowIt()
        {
            const double L = 0.2, W = 0.05, M = 0.5;
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            int nx = 21, ny = 6;
            var cloth = new ClothSheet("strip", nx, ny, L, W, 3e-4, Cotton, (i, j) => new Vec3(j * W / (ny - 1), 0, 1 - i * L / (nx - 1)), "fabric");
            var block = scene.AddBody(SceneBody.Box("block", new Vec3(0.06, 0.02, 0.02), M, new Vec3(W / 2, 0, 1 - L - 0.01)));
            block.DragArea = Vec3.Zero;
            block.LinearDamping = 2;
            for (int j = 0; j < ny; j++)
            {
                cloth.Pin(cloth.Index(0, j), null);
                cloth.Pin(cloth.Index(nx - 1, j), block);
            }

            Run(scene, cloth, 2);
            int row = (nx - 1) / 2;
            double force = 0, strain = 0;
            for (int k = 0; k < 1000; k++)   // the block still swings a little: its mean over a second
            {
                Run(scene, cloth, 1e-3);
                var cells = cloth.StrainMap().Where(c => c.I == row).ToList();
                force += cells.Average(c => c.ForceU) / 1000;
                strain += cells.Average(c => c.StrainU) / 1000;
            }

            var map = cloth.StrainMap();
            Assert.Equal((nx - 1) * (ny - 1), map.Count);
            double below = M * 9.81 + cloth.Mass * 9.81 * (1 - (row + 0.5) / (nx - 1));
            _out.WriteLine($"row {row}: N {force:0.00} N/m, ε {strain * 100:0.000} % (weight below over the width {below / W:0.00} N/m); shear {map.Max(c => Math.Abs(c.Shear)):E2} rad");
            Assert.InRange(force / (below / W), 0.95, 1.05);
            Assert.InRange(strain, 0.95 * below / W / Cotton.StretchU, 1.05 * below / W / Cotton.StretchU);
        }

        [Fact]
        public void AShortOverhangHoldsTheCantileversBendingEnergy()
        {
            double w = 0.025, q = Cotton.Areal * 9.81 * w, c = Math.Pow(Cotton.BendU / (Cotton.Areal * 9.81), 1.0 / 3);
            int nx = 24;
            double l = 0.5 * c, dx = l / (nx - 2);   // two rows held, the rest a short overhang: small deflection
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            var cloth = new ClothSheet("strip", nx, 4, dx * (nx - 1), w, 3e-4, Cotton, (i, j) => new Vec3(i * dx, j * w / 3, 1), "fabric") { Damping = 5 };
            for (int j = 0; j < 4; j++)
            {
                cloth.Pin(cloth.Index(0, j), null);
                cloth.Pin(cloth.Index(1, j), null);
            }

            Run(scene, cloth, 3);
            var (membrane, bending) = cloth.ElasticEnergy();
            double expected = q * q * Math.Pow(l, 5) / (40 * Cotton.BendU * w);
            _out.WriteLine($"overhang {l * 1000:0.0} mm: bending {bending * 1e9:0.000} nJ (q²l⁵/(40·B·w) {expected * 1e9:0.000} nJ), membrane {membrane * 1e9:0.000} nJ");
            Assert.InRange(bending / expected, 0.85, 1.15);

            string path = Path.Combine(Path.GetTempPath(), "cloth-" + Guid.NewGuid().ToString("N") + ".obj");
            try
            {
                File.WriteAllText(path, cloth.ToObj());
                var lines = File.ReadAllLines(path);
                Assert.Equal(nx * 4, lines.Count(x => x.StartsWith("v ")));
                Assert.Equal(cloth.Triangles().Count(), lines.Count(x => x.StartsWith("f ")));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// [kumas-muhendislik] The same strip carries 98 N/m at rest, and twice that as the block first drops on it (a load
        /// applied at once): at a strength of 80 N/m it tears through and lets the block fall, at 400 N/m it holds; a seam
        /// across it holding 20 % of 400 N/m (80 N/m) parts there.
        /// </summary>
        [Theory]
        [InlineData(80, -1, 0.8, true, false)]
        [InlineData(400, -1, 0.8, false, false)]
        [InlineData(400, 10, 0.2, true, true)]
        public void AStripTearsWhereItsStrengthOrItsSeamGives(double strength, int seam, double efficiency, bool tears, bool atSeam)
        {
            const double L = 0.2, W = 0.05, M = 0.5;
            var scene = new PhysicsScene { GroundEnabled = false, AirDensity = 0 };
            int nx = 21, ny = 6;
            var cloth = new ClothSheet("strip", nx, ny, L, W, 3e-4, Cotton, (i, j) => new Vec3(j * W / (ny - 1), 0, 1 - i * L / (nx - 1)), "fabric", seamU: seam)
                { Strength = strength, SeamEfficiency = efficiency };
            var block = scene.AddBody(SceneBody.Box("block", new Vec3(0.06, 0.02, 0.02), M, new Vec3(W / 2, 0, 1 - L - 0.01)));
            block.DragArea = Vec3.Zero;
            block.LinearDamping = 2;
            for (int j = 0; j < ny; j++)
            {
                cloth.Pin(cloth.Index(0, j), null);
                cloth.Pin(cloth.Index(nx - 1, j), block);
            }

            double z0 = block.Position.Z;
            Run(scene, cloth, 1.5);
            _out.WriteLine($"strength {strength} N/m, seam {seam}: {cloth.Torn} springs torn, first at z {cloth.FirstTearAt.Z:0.000} m, at the seam {cloth.SeamTorn}; the block {(z0 - block.Position.Z) * 1000:0} mm down");
            Assert.Equal(tears, cloth.Torn >= ny);   // a tear runs right across
            Assert.Equal(tears, z0 - block.Position.Z > 0.05);
            Assert.Equal(atSeam, cloth.SeamTorn);
            if (atSeam) Assert.InRange(cloth.FirstTearAt.Z, 1 - 11.0 / 20 * L, 1 - 10.0 / 20 * L);
        }
    }
}
