using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-olcum] A tap pours 30 mL into a glass through a measuring section: what crosses the section, what the glass
    /// holds and what the tap gave are the same mass; the section's flow while it pours is the tap's; the water at rest in
    /// the glass is within its solver's compression of its density.
    /// </summary>
    public class LiquidMeasureTests
    {
        private readonly ITestOutputHelper _out;

        public LiquidMeasureTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void WhatCrossesASectionIsWhatTheTapGaveAndWhatTheGlassHolds()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var glass = w.AddBody("cylinder", 0.06, 0.06, 0.08, new WorldPose { Z = 0 }, "PLA");
            glass.IsStatic = true;
            glass.Parameters["tube.wall"] = "0.003";
            glass.Parameters["tube.bottom"] = "0.003";
            var tap = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.2 }, "PLA");
            tap.IsStatic = true;
            tap.Parameters["liquid"] = "water";
            tap.Parameters["liquid.spacing"] = "0.004";
            tap.Parameters["liquid.flow"] = "1";
            tap.Parameters["liquid.flow.dir"] = "-z";
            tap.Parameters["liquid.empty"] = "true";
            tap.Parameters["liquid.flow.max"] = "0.03";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.AddLiquidSection("pipe", new Vec3(0, 0, 0.13), new Vec3(0, 0, -1), 0.03);
            double pouring = double.NaN;
            for (int i = 0; i < 3000; i++)
            {
                p.Advance(1e-3, null);
                if (i == 1000) pouring = p.LiquidSectionFlow("pipe")!.Value.MassFlow;
            }

            var water = p.Liquids.Single();
            double given = p.LiquidSourceEmitted(tap.Id) * water.Body.RestDensity;
            var crossed = p.LiquidSectionFlow("pipe")!.Value;
            var held = p.LiquidIn(tap.Id, glass.Id)!.Value;
            var density = p.LiquidDensityError(tap.Id)!.Value;
            double set = 1.0 / 1000 / 60 * water.Body.RestDensity;
            _out.WriteLine($"the tap gave {given * 1000:F2} g; {crossed.Total * 1000:F2} g crossed the section ({pouring * 60:F3} kg/min while pouring, the tap's {set * 60:F3}); the glass holds {held.Mass * 1000:F2} g ({held.Volume * 1e6:F2} mL, {held.Particles} particles); inside its density {density.Mean * 100:+0.00;-0.00} % on average, {density.Largest * 100:F2} % at most ({density.Inside} particles)");
            ValidationRecord.Row("liquid.section-total", given * 1000, crossed.Total * 1000, "g", 2, 2);
            ValidationRecord.Row("liquid.glass-holds", given * 1000, held.Mass * 1000, "g", 2, 2);
            Assert.InRange(crossed.Total, 0.999 * given, 1.001 * given);
            Assert.InRange(held.Mass, 0.97 * given, 1.001 * given);
            Assert.InRange(pouring, 0.8 * set, 1.2 * set);   // a 0.1 s window of a stream of layers
            Assert.InRange(Math.Abs(density.Mean), 0, 0.03);
        }

        /// <summary>[sivi-kesit-sayimi] A lump of water falls through forty discs two millimetres apart, whole layers of it at once: each counts all of it, once.</summary>
        [Fact]
        public void WhatFallsThroughASectionIsCountedOnce()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var lump = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { Z = 0.2 }, "PLA");
            lump.Parameters["liquid"] = "water";
            lump.Parameters["liquid.spacing"] = "0.004";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            for (int k = 0; k < 40; k++) p.AddLiquidSection("s" + k, new Vec3(0, 0, 0.18 - 0.002 * k), new Vec3(0, 0, -1), 0.05);
            for (int i = 0; i < 170; i++) p.Advance(1e-3, null);
            var water = p.Liquids.Single().Body;
            var all = Enumerable.Range(0, 40).Select(k => p.LiquidSectionFlow("s" + k)!.Value.Total / water.TotalMass).ToArray();
            _out.WriteLine($"{water.Count} particles, the highest at {Enumerable.Range(0, water.Count).Max(i => water.Position(i).Z) * 1000:F0} mm; through each disc {string.Join(" ", all.Select(x => x.ToString("P0")))}");
            Assert.All(all, x => Assert.Equal(1, x, 9));
        }
    }
}
