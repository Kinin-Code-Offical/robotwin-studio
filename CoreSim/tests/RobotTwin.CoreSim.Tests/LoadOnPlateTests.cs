using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yigin-kayma] A light plate sliding on the floor with a load on it, held by more friction than the floor gives: the two stop
    /// as one, after v²/2μg, whatever the load weighs.
    /// </summary>
    public class LoadOnPlateTests
    {
        private readonly ITestOutputHelper _out;

        public LoadOnPlateTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneBody Plate, SceneBody Load) Make(double ratio, double floor, double grip)
        {
            var s = new PhysicsScene { AirDensity = 0 };
            var ground = s.AddBody(SceneBody.Box("ground", new Vec3(4, 4, 0.1), 10, new Vec3(0, 0, -0.05), "concrete"));
            ground.IsStatic = true;
            var plate = s.AddBody(SceneBody.Box("plate", new Vec3(0.1, 0.1, 0.01), 0.124, new Vec3(0, 0, 0.005), "PLA"));
            var load = s.AddBody(SceneBody.Box("load", new Vec3(0.06, 0.06, 0.03), 0.124 * ratio, new Vec3(0, 0, 0.025), "aluminium"));
            plate.DragArea = load.DragArea = Vec3.Zero;
            s.SetPair("PLA", "concrete", new ContactProperties(floor, floor, 0, 0, 1e7));
            s.SetPair("PLA", "aluminium", new ContactProperties(grip, grip, 0, 0, 1e7));
            for (int i = 0; i < 200; i++) s.Step(1e-3);
            return (s, plate, load);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(5)]
        [InlineData(10)]
        [InlineData(20)]
        [InlineData(35)]
        [InlineData(70)]
        [InlineData(200)]
        [InlineData(1000)]
        public void ALoadStaysOnTheLightPlateThatStopsIt(double ratio)
        {
            var (s, plate, load) = Make(ratio, 0.35, 0.458);
            double x0 = plate.Position.X, x1 = load.Position.X;
            plate.Velocity = load.Velocity = new Vec3(0.8, 0, 0);
            for (int i = 0; i < 800; i++) s.Step(1e-3);
            double expected = 0.8 * 0.8 / (2 * 0.35 * 9.81), far = plate.Position.X - x0, with = load.Position.X - x1;
            _out.WriteLine($"load {ratio} times the plate: the plate {far * 1000:F2} mm, the load {with * 1000:F2}, v2/2ug {expected * 1000:F2}");
            Assert.InRange(far / expected, 0.99, 1.01);
            Assert.InRange(with / expected, 0.99, 1.01);
        }

        /// <summary>Held by less than the floor gives, the load slides on over the plate, each braked by its own friction.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(20)]
        [InlineData(70)]
        public void ALoadHeldByLessSlidesOnOverIt(double ratio)
        {
            var (s, plate, load) = Make(ratio, 0.5, 0.2);
            double x0 = plate.Position.X, x1 = load.Position.X, push = 0.2 * 9.81;
            plate.Velocity = load.Velocity = new Vec3(0.3, 0, 0);
            for (int i = 0; i < 400; i++) s.Step(1e-3);
            // the load: u2·g; the plate: (u1·(M + m)·g - u2·M·g) / m, and at rest the load cannot move it
            double a = (0.5 * (1 + ratio) * 9.81 - ratio * push), far = 0.3 * 0.3 / (2 * a), with = 0.3 * 0.3 / (2 * push);
            _out.WriteLine($"load {ratio} times the plate: the plate {(plate.Position.X - x0) * 1000:F3} mm ({far * 1000:F3}), the load {(load.Position.X - x1) * 1000:F2} ({with * 1000:F2})");
            Assert.InRange((load.Position.X - x1) / with, 0.98, 1.02);
            Assert.True(Math.Abs(plate.Position.X - x0 - far) < 0.2e-3);
        }
    }
}
