using System;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ince-kenar] A sheet laid over a table's edge stays there as long as its middle is on the table, however thin it is. Thinner than the contact margin (2 mm), its upper
    /// corners counted as contacts too; two lower and two upper ones were taken for its whole face, nothing was put where the edge carries it, and it fell off.
    /// </summary>
    public class SheetOverEdgeTests
    {
        private readonly ITestOutputHelper _out;

        public SheetOverEdgeTests(ITestOutputHelper output) => _out = output;

        /// <summary>How far a steel sheet of 300 × 30 mm sinks in 0.3 s with a share of its length beyond the edge of a box, turned about the vertical.</summary>
        private static double Sinks(double thick, double beyond, double turned)
        {
            var s = new PhysicsScene { AirDensity = 0, SleepEnabled = false };
            s.Bodies.Add(new SceneBody { IsStatic = true, Shape = CollisionShape.Box(new Vec3(0.4, 0.4, 0.1)), Material = "wood", Position = new Vec3(-0.2, 0, 0.05) });
            var sheet = s.AddBody(SceneBody.Box("sheet", new Vec3(0.3, 0.03, thick), 7850 * 0.3 * 0.03 * thick, new Vec3((0.3 * beyond - 0.15) * Math.Cos(turned), 0, 0.1 + thick / 2), "steel"));
            sheet.Orientation = Quat.FromAxisAngle(Vec3.UnitZ, turned);
            for (int i = 0; i < 300; i++) s.Step(1e-3);
            return 0.1 + thick / 2 - sheet.Position.Z;
        }

        [Theory]
        [InlineData(0.0003)]
        [InlineData(0.001)]
        [InlineData(0.0015)]
        [InlineData(0.002)]
        [InlineData(0.003)]
        public void WhatIsHeldByTheEdgeStaysOnTheTable(double thick)
        {
            foreach (double turned in new[] { 0, 0.3, 0.7 })
                foreach (double beyond in new[] { 0.1, 0.2, 0.3, 0.42 })
                {
                    double sinks = Sinks(thick, beyond, turned);
                    Assert.True(Math.Abs(sinks) < 1e-5, $"{thick * 1e3} mm, {beyond:P0} beyond the edge, turned by {turned} rad: {sinks * 1e3:F3} mm down");
                }

            double falls = Sinks(thick, 0.55, 0);
            _out.WriteLine($"{thick * 1e3} mm: with 55 % beyond the edge {falls * 1e3:F1} mm down");
            Assert.True(falls > 5e-3, $"{thick * 1e3} mm, its middle beyond the edge: {falls * 1e3:F3} mm down");
        }
    }
}
