using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [toprak-izgara] What a body digs out of loose ground is the soil under it, whatever the ground's grid: a dig took the whole of every grid cell
    /// it touched, and the same 100 × 5 mm blade took 21 cm³ out of a 10 mm grid and 1.4 litres out of a 500 mm one. And the clumps it
    /// comes out as lie side by side: all of a step's were put at one point, and burst apart.
    /// </summary>
    public class DugSoilTests
    {
        private readonly ITestOutputHelper _out;

        public DugSoilTests(ITestOutputHelper output) => _out = output;

        private static (TerrainMap Map, TerrainRun Run, PhysicsScene Scene) Ground(double cell)
        {
            var map = new TerrainMap(4, 4, cell, 0, 0, "sand");
            var run = new TerrainRun(map);
            map.Run = run;
            return (map, run, new PhysicsScene { Terrain = new TerrainSurface(map) });
        }

        /// <summary>A 100 × 5 mm blade on its edge under a steady push; over a grid's vertex, or as far from one as may be.</summary>
        private static (double Sunk, double Dug, int Clumps, double Fastest) Press(double cell, double offset, double newtons, double seconds = 0.6)
        {
            var (_, run, s) = Ground(cell);
            var blade = s.AddBody(SceneBody.Box("blade", new Vec3(0.1, 0.005, 0.2), 0.8, new Vec3(offset * cell, offset * cell, 0.1), "steel"));
            s.Joints.Add(new SceneJoint("slide", JointKind.Slider, blade, null, blade.Position, Vec3.UnitZ) { MotorTorque = -newtons });
            double fastest = 0;
            for (int i = 0; i < seconds / 1e-3; i++)
            {
                s.Step(1e-3);
                foreach (var c in s.SoilClumps) fastest = Math.Max(fastest, c.Velocity.Length);
            }

            return (0.1 - blade.Position.Z, run.Dug, s.SoilClumps.Count(), fastest);
        }

        [Fact]
        public void ABladeDigsAsDeepAndAsMuchOnAnyGrid()
        {
            var got = new List<(double Cell, double Sunk, double Dug)>();
            foreach (double cell in new[] { 0.01, 0.02, 0.05, 0.1, 0.25, 0.5 })
                foreach (double offset in new[] { 0.0, 0.5 })
                {
                    var r = Press(cell, offset, 40);
                    got.Add((cell, r.Sunk, r.Dug));
                    _out.WriteLine($"grid {cell * 1000:F0} mm, {offset} of a cell off: sank {r.Sunk * 1000:F2} mm, dug {r.Dug * 1e6:F2} cm³ ({r.Dug / (0.1 * 0.005 * r.Sunk):F2} of what it stands in), {r.Clumps} clumps, the fastest {r.Fastest:F2} m/s");
                }

            double sunk = got.Average(g => g.Sunk), dug = got.Average(g => g.Dug);
            Assert.All(got, g => Assert.InRange(g.Sunk / sunk, 0.95, 1.05));
            Assert.All(got, g => Assert.InRange(g.Dug / dug, 0.95, 1.05));
            Assert.All(got, g => Assert.InRange(g.Dug / (0.1 * 0.005 * g.Sunk), 0.8, 1.05));   // (the first of it is pressed in, not dug)
        }

        /// <summary>
        /// [toprak-izgara] A standing wheel sinks as Bekker says, W = b·∫(k_c/b + k_φ)·z^n over its arc, on any grid and wherever on
        /// it stands. Read from the grid's vertices, its floor was their mean: 10.2 mm deep on one grid and 16.1 on another, for 14.8.
        /// </summary>
        [Fact]
        public void AStandingWheelSinksAsBekkerSaysOnAnyGrid()
        {
            const double r = 0.05, b = 0.04, mass = 1.5;
            var sand = TerrainLayers.Find("sand")!.SoilAt(0)!.Value;
            double low = 0, high = r;
            for (int i = 0; i < 60; i++)
            {
                double z = 0.5 * (low + high);
                if (sand.WheelLoad(z, r, b) < mass * 9.81) low = z;
                else high = z;
            }

            foreach (double cell in new[] { 0.01, 0.02, 0.05, 0.1, 0.25 })
                foreach (double offset in new[] { 0.0, 0.5 })
                {
                    var (_, _, s) = Ground(cell);
                    var wheel = SceneBody.Cylinder("wheel", r, b, mass, new Vec3(offset * cell, offset * cell, r), "rubber");
                    wheel.Orientation = Quat.FromAxisAngle(Vec3.UnitX, Math.PI / 2);
                    s.AddBody(wheel);
                    for (int i = 0; i < 2000; i++) s.Step(1e-3);
                    double sunk = r - wheel.Position.Z, lean = Math.Abs(wheel.Orientation.Rotate(Vec3.UnitZ).Z);
                    _out.WriteLine($"grid {cell * 1000:F0} mm, {offset} of a cell off: sank {sunk * 1000:F2} mm (Bekker {low * 1000:F2}), leaning by {lean:F4}");
                    Assert.InRange(sunk / low, 0.95, 1.05);
                    Assert.True(lean < 0.02, $"on a {cell * 1000:F0} mm grid the wheel leans by {lean:F3}");
                }
        }
    }
}
