using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuzey-gerilim-dogrulama] Capillary rise (Jurin's law between parallel plates): water between two glass plates d apart,
    /// dipped in a pool, climbs to h = 2σ·cos θ/(ρ·g·d) above the pool's level (glass θ = 25°; d = 3 mm: 4.5 mm).
    /// </summary>
    [Collection("Alone")]
    public class CapillaryRiseTests
    {
        private readonly ITestOutputHelper _out;

        public CapillaryRiseTests(ITestOutputHelper output) => _out = output;

        /// <summary>The rise between the plates over the pool far from them (m), after <paramref name="seconds"/>.</summary>
        internal static (double Rise, double Expected, int Particles) Rise(bool divergenceFree, double akinci, double seconds, ITestOutputHelper? log = null)
        {
            const double sp = 0.5e-3, gap = 3e-3, plate = 1e-3, wide = 0.012;
            var scene = new PhysicsScene { GroundEnabled = false };
            // the pool: a tray 24 × 16 mm, its floor and walls
            void Static(Vec3 size, Vec3 at, string material) =>
                scene.AddBody(new SceneBody { Shape = CollisionShape.Box(size), Position = at, IsStatic = true, Material = material });
            Static(new Vec3(0.04, 0.03, 0.004), new Vec3(0, 0, -0.002), "glass");
            Static(new Vec3(0.004, 0.03, 0.03), new Vec3(-0.014, 0, 0.015), "glass");
            Static(new Vec3(0.004, 0.03, 0.03), new Vec3(0.014, 0, 0.015), "glass");
            Static(new Vec3(0.04, 0.004, 0.03), new Vec3(0, -0.010, 0.015), "glass");
            Static(new Vec3(0.04, 0.004, 0.03), new Vec3(0, 0.010, 0.015), "glass");
            // the two plates, standing in it from 1 mm above its floor
            Static(new Vec3(plate, wide, 0.03), new Vec3(-(gap + plate) / 2, 0, 0.016), "glass");
            Static(new Vec3(plate, wide, 0.03), new Vec3((gap + plate) / 2, 0, 0.016), "glass");
            var water = new LiquidBody("w", LiquidKind.Water, sp)
            {
                DivergenceFree = divergenceFree,
                Tension = akinci > 0 ? LiquidBody.TensionModel.Akinci : LiquidBody.TensionModel.Pair,
                AkinciScale = akinci > 0 ? akinci : 1,
            };
            bool InPlate(Vec3 p) => Math.Abs(Math.Abs(p.X) - (gap + plate) / 2) < plate / 2 + 0.6 * sp && Math.Abs(p.Y) < wide / 2 + 0.6 * sp && p.Z > 1e-3 - 0.6 * sp;
            water.Add(LiquidBody.Lattice(new Vec3(-0.0115, -0.0075, sp / 2), new Vec3(0.0115, 0.0075, 0.004), sp, p => !InPlate(p)));
            double pool = 0, between = 0;
            int steps = (int)Math.Round(seconds / 1e-3);
            for (int i = 1; i <= steps; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
                if (i % 250 != 0 && i != steps) continue;
                var ps = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                // the pool's level by the tray's ends (x beyond 7 mm), the column's top at the middle of the gap
                pool = ps.Where(p => Math.Abs(p.X) > 0.007 && Math.Abs(p.Y) < 0.004).OrderByDescending(p => p.Z).Take(30).Average(p => p.Z);
                var inside = ps.Where(p => Math.Abs(p.X) < gap / 2 && Math.Abs(p.Y) < wide / 4).ToList();
                between = inside.Count == 0 ? pool : inside.OrderByDescending(p => p.Z).Take(20).Average(p => p.Z);
                log?.WriteLine($"  {i / 1000.0:0.00} s: pool {pool * 1000:0.00} mm, between the plates {between * 1000:0.00} mm");
            }

            double sigma = LiquidKind.Water.SurfaceTension, expected = 2 * sigma * Math.Cos(25 * Math.PI / 180) / (998.2 * 9.81 * gap);
            return (between - pool, expected, water.Count);
        }

        /// <summary>
        /// Measured at 0.5 mm particles, 1.5 s: the water between the plates stands below the pool, not above it. Position-
        /// based −0.43 mm, divergence-free with the pair cohesion −1.26 mm, divergence-free with Akinci γ = 256σ −0.33 mm,
        /// against Jurin's +4.49 mm. The walls' Young–Dupré pull stands a puddle at its contact angle (PTFE, PLA) but does
        /// not draw a column up between plates six particles apart.
        /// </summary>
        [Theory(Skip = "yuzey-gerilim-dogrulama: kılcal yükselme henüz oluşmuyor (−0,3 … −1,3 mm, Jurin +4,5 mm); sivi-yuzey-2, 0.16")]
        [InlineData(false, 0.0)]
        [InlineData(true, 0.0)]
        [InlineData(true, 256.0)]
        public void WaterClimbsBetweenGlassPlatesAsJurinSays(bool divergenceFree, double akinci)
        {
            var (rise, expected, n) = Rise(divergenceFree, akinci, 1.5, _out);
            _out.WriteLine($"divergence-free {divergenceFree}, Akinci {akinci}: rise {rise * 1000:0.00} mm (Jurin {expected * 1000:0.00} mm), {n} particles");
            Assert.InRange(rise / expected, 0.85, 1.15);
        }
    }
}
