using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-hiz] What makes a render's liquid quick changes nothing of it: four neighbours at a time and any number of cores give the same positions to the
    /// last bit, and water laid down to a per cent before its own step starts as still as it stood after ten times the work.
    /// </summary>
    public class LiquidSpeedTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidSpeedTests(ITestOutputHelper output) => _out = output;

        /// <summary>
        /// [tasan-sira] The pushes of walls a particle has no slot for are summed in an order of their own: whichever thread brought them first, the sum is the same
        /// to the last bit, for two pushes of one body on one particle too.
        /// </summary>
        [Fact]
        public void SpilledPushesAddUpTheSameWhicheverCameFirst()
        {
            var r = new Random(5);
            var pushes = new List<(int Particle, int Body, Vec3 Push)>();
            for (int i = 0; i < 60; i++) pushes.Add((r.Next(12), r.Next(2), new Vec3(r.NextDouble() - 0.5, r.NextDouble() - 0.5, r.NextDouble() - 0.5)));
            Vec3 Sum(List<(int Particle, int Body, Vec3 Push)> of)
            {
                of.Sort(LiquidBody.InTurn);
                var sum = Vec3.Zero;
                foreach (var x in of) sum += x.Push;
                return sum;
            }

            var first = Sum(new List<(int, int, Vec3)>(pushes));
            for (int k = 0; k < 40; k++) Assert.Equal(first, Sum(pushes.OrderBy(_ => r.Next()).ToList()));
        }

        /// <summary>A column of water let go on the ground beside a wall, with a render's tolerance: it falls, spreads and splashes up the wall.</summary>
        private static LiquidBody Dam(int cores, int steps, double step = 1e-3)
        {
            const double s = 0.004;
            var scene = new PhysicsScene();
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(0.02, 0.2, 0.2)), Position = new Vec3(0.11, 0, 0.1), IsStatic = true });
            var water = new LiquidBody("w", LiquidKind.Water, s) { Iterations = 8, MaxStep = step == 1e-3 ? 5e-4 : step, SleepEnabled = false, CompressionTolerance = 0.005, Cores = cores };
            water.Add(LiquidBody.Lattice(new Vec3(-0.05, -0.04, 0), new Vec3(0.05, 0.04, 0.08), s, _ => true));
            for (int k = 0; k < steps; k++)
            {
                scene.Step(step);
                water.Step(scene, step);
            }

            return water;
        }

        private static double[] Places(LiquidBody b)
        {
            var x = new double[3 * b.Count];
            for (int i = 0; i < b.Count; i++)
            {
                int k = 3 * b.ParticleId(i);
                var (p, v) = (b.Position(i), b.Velocity(i));
                (x[k], x[k + 1], x[k + 2]) = (p.X + 1e-3 * v.X, p.Y + 1e-3 * v.Y, p.Z + 1e-3 * v.Z);
            }

            return x;
        }

        [Theory]
        [InlineData(1e-3, 60)]
        [InlineData(3e-3, 25)]   // [sivi-adim] longer than a millisecond, each pair's push is weighed on the way
        public void FourNeighboursAtOnceAndAnyCoresGiveTheSameWaterBitForBit(double step, int steps)
        {
            bool was = LiquidBody.UseSimd;
            try
            {
                LiquidBody.UseSimd = false;
                var one = Dam(0, steps, step);
                LiquidBody.UseSimd = true;
                var four = Dam(0, steps, step);
                var wide = Dam(Environment.ProcessorCount + 3, steps, step);
                _out.WriteLine($"{one.Count} particles, the fastest {Enumerable.Range(0, one.Count).Max(i => one.Velocity(i).Length):F2} m/s");
                Assert.True(one.Count >= 8000);   // from where every core shares it
                Assert.True(Enumerable.Range(0, one.Count).Max(i => one.Velocity(i).Length) > 0.3);
                Assert.Equal(Places(one), Places(four));
                Assert.Equal(Places(one), Places(wide));
            }
            finally
            {
                LiquidBody.UseSimd = was;
            }
        }

        /// <summary>
        /// It is laid on a cubic lattice, which gives way to a jumble some time after the start: its middle sinks a thousandth of the depth or two then
        /// (24 to 63 µm in four tanks of 1700 to 8000 particles) and stays there. With the pull that ended at two spacings that came at 0.3 to 0.5 s.
        /// </summary>
        [Fact]
        public void WaterLaidDownForARenderStartsStill()
        {
            const double s = 0.003, l = 0.06, deep = 0.06;
            var scene = new PhysicsScene();
            foreach (var (c, size) in new[] { (new Vec3(-l / 2 - 0.005, 0, 0.05), new Vec3(0.01, l + 0.02, 0.1)), (new Vec3(l / 2 + 0.005, 0, 0.05), new Vec3(0.01, l + 0.02, 0.1)),
                                               (new Vec3(0, -l / 2 - 0.005, 0.05), new Vec3(l, 0.01, 0.1)), (new Vec3(0, l / 2 + 0.005, 0.05), new Vec3(l, 0.01, 0.1)) })
                scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = c, IsStatic = true });
            var water = new LiquidBody("w", LiquidKind.Water, s) { Iterations = 8, MaxStep = 2.5e-4, SleepEnabled = false, CompressionTolerance = 0.005 };
            water.Add(LiquidBody.Lattice(new Vec3(-l / 2, -l / 2, 0), new Vec3(l / 2, l / 2, deep), s, _ => true));
            water.SetTotalMass(LiquidKind.Water.Density * l * l * deep);
            water.Settle(scene);
            double z0 = water.CentreOfMass().Z, speed = 0, off = 0;
            for (int k = 0; k < 250; k++)
            {
                water.Step(scene, 1e-3);
                speed = Math.Max(speed, Math.Sqrt(2 * water.KineticEnergy() / water.TotalMass));
                off = Math.Max(off, Math.Abs(water.CentreOfMass().Z - z0));
            }

            _out.WriteLine($"{water.Count} particles lay down in {water.LastSettleSeconds * 1000:F0} ms; then at most {speed * 1000:F1} mm/s on average, the middle {off * 1e6:F0} µm off, compressed {water.MaxCompression:P2}");
            Assert.InRange(water.LastSettleSeconds, 0.06, 0.3);
            Assert.True(water.MaxCompression < 0.005);
            Assert.True(speed < 0.025, $"{speed:F4} m/s");
            Assert.True(off < 0.0015 * deep, $"{off * 1e6:F0} µm");
        }
    }
}
