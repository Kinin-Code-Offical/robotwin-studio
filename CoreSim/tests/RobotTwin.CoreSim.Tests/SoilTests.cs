using System;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [e-toprak] Soil in the world (docs/gelistirici/tasarim/toprak.md): a wheel's sinkage against Bekker's closed form, the rut it
    /// leaves and a second pass that does not sink again, moisture changing the soil, and the run never touching the map itself.
    /// </summary>
    public class SoilTests
    {
        private readonly ITestOutputHelper _out;

        public SoilTests(ITestOutputHelper output) => _out = output;

        private const double G = 9.81;

        private static (TerrainMap Map, TerrainRun Run, PhysicsScene Scene) Ground(string layer, double length = 4)
        {
            var m = new TerrainMap(length, 1, 0.01, 0, 0, layer);
            var run = new TerrainRun(m);
            m.Run = run;
            return (m, run, new PhysicsScene { Terrain = new TerrainSurface(m), AirDensity = 0 });
        }

        private static SceneBody Wheel(PhysicsScene s, double x, double r, double width, double mass)
        {
            var wheel = SceneBody.Cylinder("w", r, width, mass, new Vec3(x, 0, r), "rubber");
            wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
            return s.AddBody(wheel);
        }

        private static void Run(PhysicsScene s, double seconds, Action? each = null)
        {
            for (int i = 0, n = (int)Math.Round(seconds / 1e-3); i < n; i++)
            {
                s.Step(1e-3);
                each?.Invoke();
            }
        }

        [Fact]
        public void AWheelStandingOnDrySandSinksAsBekkerSays()
        {
            const double r = 0.05, b = 0.04, mass = 1.5;
            var (m, run, s) = Ground("sand");
            var wheel = Wheel(s, 0, r, b, mass);
            Run(s, 1.5);
            // from the sand's first surface (z = 0) to the wheel's bottom: the rut the ground took and what the wheel sank past it
            double total = r - wheel.Position.Z;
            double rut = -run.At(run.Offset, 0, 0);
            double expected = TerrainLayers.Find("sand")!.SoilAt(0.03)!.Value.Sinkage(mass * G, r, b);
            _out.WriteLine($"1.5 kg on a 100 × 40 mm wheel: sinks {total * 1000:F2} mm (rut {rut * 1000:F2} mm), Bekker {expected * 1000:F2} mm");
            Assert.InRange(total, expected * 0.9, expected * 1.1);
            Assert.True(rut > 0.6 * expected, "most of the sinkage is in the ground: a rut the wheel stands in");
            Assert.Equal(0f, m.Heights.Max(h => Math.Abs(h)));   // the map itself is untouched
        }

        [Fact]
        public void ASecondPassSinksNoFurther()
        {
            const double r = 0.05, b = 0.04, mass = 1.5;
            var (_, run, s) = Ground("sand");
            var wheel = Wheel(s, -1.2, r, b, mass);
            double Deepest() => -Enumerable.Range(0, 80).Min(k => run.At(run.Offset, -0.4 + 0.01 * k, 0));
            void Roll(double vx)
            {
                wheel.Velocity = new Vec3(vx, 0, 0);
                wheel.AngularVelocity = new Vec3(0, vx / r, 0);
                for (int i = 0; i < 1600; i++)
                {
                    // held at speed: a driven wheel's own rolling, not its coasting, is what passes
                    wheel.Velocity = new Vec3(vx, 0, wheel.Velocity.Z);
                    wheel.AngularVelocity = new Vec3(0, vx / r, 0);
                    s.Step(1e-3);
                }
            }

            Roll(1.0);
            double first = Deepest();
            Roll(-1.0);
            double second = Deepest();
            _out.WriteLine($"rut after the first pass {first * 1000:F2} mm, after the second {second * 1000:F2} mm");
            Assert.True(first > 0.001, "the first pass leaves a rut");
            Assert.True(second - first < 0.2 * first, "the second pass, the same load, sinks less than a fifth more");
        }

        [Fact]
        public void MoistureMakesSandFirmerAndClayWeaker()
        {
            var sand = TerrainLayers.Find("sand")!;
            var clay = TerrainLayers.Find("clay")!;
            double Sink(TerrainLayer l, double theta) => l.SoilAt(theta)!.Value.Sinkage(15, 0.05, 0.04);
            double dry = Sink(sand, 0.03), damp = Sink(sand, 0.15), soaked = Sink(sand, 0.40);
            double firm = Sink(clay, 0.10), mud = Sink(clay, 0.42);
            _out.WriteLine($"sand: dry {dry * 1000:F2} mm, damp {damp * 1000:F2} mm, saturated {soaked * 1000:F2} mm; clay: θ 0.10 {firm * 1000:F2} mm, θ 0.42 {mud * 1000:F2} mm");
            _out.WriteLine($"sand's cohesion: dry {sand.SoilAt(0.03)!.Value.Cohesion:F0} Pa, damp {sand.SoilAt(0.15)!.Value.Cohesion:F0} Pa; repose {sand.ReposeAt(0.03):F1}° → {sand.ReposeAt(0.15):F1}°");
            Assert.True(damp < dry, "damp sand carries a wheel better");
            Assert.True(soaked > damp, "saturated sand loses its capillary pull");
            Assert.True(mud > 2 * firm, "clay turns to mud as it fills with water");
            Assert.InRange(sand.ReposeAt(0.15), 38, 40.5);   // dry 34°, damp 40°
        }

        [Fact]
        public void DampSandUnderTheWheelSinksLessThanDry()
        {
            double Sink(string layer)
            {
                var (_, _, s) = Ground(layer);
                var wheel = Wheel(s, 0, 0.05, 0.04, 1.5);
                Run(s, 1.5);
                return 0.05 - wheel.Position.Z;
            }

            double dry = Sink("sand"), damp = Sink("wet-sand");
            _out.WriteLine($"the same wheel: dry sand {dry * 1000:F2} mm, damp sand {damp * 1000:F2} mm");
            Assert.True(damp < dry);
        }

        [Fact]
        public void WithoutARunTheGroundIsTheMapsAgain()
        {
            var (m, run, s) = Ground("sand");
            Wheel(s, 0, 0.05, 0.04, 1.5);
            Run(s, 1.0);
            Assert.True(m.Height(0, 0) < -0.001, "the run's rut is in the ground while it runs");
            m.Run = null;
            Assert.Equal(0, m.Height(0, 0), 9);
            Assert.True(run.Offset.Min() < -0.001, "the run keeps what it did, apart from the map");
        }
    }
}
