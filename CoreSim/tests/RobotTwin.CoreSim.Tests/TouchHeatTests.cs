using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[temas-isi] Heat between parts that only touch: the path the contact's load and places give, gone when they part.</summary>
    public class TouchHeatTests
    {
        private readonly ITestOutputHelper _out;

        public TouchHeatTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Run(WorldDocument w, double seconds)
        {
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < seconds * 1000; i++) p.Advance(1e-3, null);
            return p;
        }

        /// <summary>A heated copper block on an aluminium one: the lower takes what the path says, the two's heat is what was put in.</summary>
        [Fact]
        public void ABlockWarmsTheOneItLiesOn()
        {
            var w = new WorldDocument { Title = "touch" };
            var low = w.AddBody("box", 0.05, 0.05, 0.01, new WorldPose { Z = 0.2 }, "aluminium");
            low.IsStatic = true;
            var hot = w.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { Z = 0.21 }, "copper");
            hot.Parameters["heat.w"] = "20";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            double through = 0;
            for (int i = 0; i < 60000; i++)
            {
                p.Advance(1e-3, null);
                if (i % 50 == 49) through += p.HeatLinksOf(hot.Id).Sum(l => l.FlowW) * 0.05;
            }

            double tHot = p.TemperatureOf(hot.Id), tLow = p.TemperatureOf(low.Id);
            var link = p.HeatLinksOf(hot.Id).Single(l => l.OtherId == low.Id);
            // the model's own: the block's weight on 50 x 50 mm, flat to 0.2 mm
            var edge = p.Graph().Edges.Single(e => e.Kind == InteractionKind.Heat && new[] { e.A, e.B }.Contains(low.Id) && new[] { e.A, e.B }.Contains(hot.Id));
            _out.WriteLine($"after 60 s: the copper {tHot:F2}, the aluminium {tLow:F2} °C; the path {link.ConductanceWK:F3} W/K carries {link.FlowW:F2} W; the graph's {edge}");
            // what came through is what the lower one holds, and the little its own surface gave the air
            double kept = 0.05 * 0.05 * 0.01 * 2700 * 897 * (tLow - 25);
            _out.WriteLine($"{through:F1} J through the path, {kept:F1} J in the lower block");
            Assert.InRange(kept / through, 0.95, 1.0);
            Assert.True(tLow > 25.8, "the lower block is warmed");
            Assert.Equal(link.ConductanceWK, edge.Measure, 6);
            Assert.InRange(link.ConductanceWK, 0.3, 30);
        }

        /// <summary>Held a hair above it, nothing conducts; let down, it does; lifted, it stops.</summary>
        [Fact]
        public void ThePathComesAndGoesWithTheContact()
        {
            var w = new WorldDocument { Title = "touch" };
            var low = w.AddBody("box", 0.1, 0.1, 0.02, new WorldPose(), "aluminium");
            low.IsStatic = true;
            var hot = w.AddBody("box", 0.05, 0.05, 0.02, new WorldPose { Z = 0.03 }, "steel");
            hot.Parameters["temperature"] = "90";
            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            Assert.Empty(p.HeatLinksOf(hot.Id));
            for (int i = 0; i < 400; i++) p.Advance(1e-3, null);
            var down = p.HeatLinksOf(hot.Id);
            Assert.Single(down);
            Assert.True(down[0].FlowW > 0, "out of the hot one");
            var body = p.BodiesOf(hot.Id).First();
            for (int i = 0; i < 200; i++)
            {
                body.AddForce(new RobotTwin.CoreSim.Mechanics.Vec3(0, 0, body.Mass * 9.81 * 3));
                p.Advance(1e-3, null);
            }

            _out.WriteLine($"down: {down[0].ConductanceWK:F2} W/K, {down[0].FlowW:F1} W; lifted {body.Position.Z * 1000:F0} mm: {p.HeatLinksOf(hot.Id).Count} paths");
            Assert.Empty(p.HeatLinksOf(hot.Id));
        }

        /// <summary>A ball and a lying cylinder pass far less than a block of their weight: they touch at a spot and along a line.</summary>
        [Fact]
        public void ABallTouchesAtASpotAndACylinderAlongALine()
        {
            double G(string shape)
            {
                var w = new WorldDocument { Title = shape };
                var low = w.AddBody("box", 0.2, 0.2, 0.02, new WorldPose(), "steel");
                low.IsStatic = true;
                var up = shape switch
                {
                    "sphere" => w.AddBody("sphere", 0.04, 0.04, 0.04, new WorldPose { Z = 0.02 }, "steel"),
                    "cylinder" => w.AddBody("cylinder", 0.04, 0.04, 0.04, new WorldPose { Z = 0.04, Roll = 90 }, "steel"),
                    "disc" => w.AddBody("cylinder", 0.04, 0.04, 0.04, new WorldPose { Z = 0.02 }, "steel"),
                    _ => w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { Z = 0.02 }, "steel"),
                };
                up.MassKg = 0.3;
                up.Parameters["temperature"] = "60";
                var p = Run(w, 1);
                return p.HeatLinksOf(up.Id).Sum(l => l.ConductanceWK);
            }

            double box = G("box"), disc = G("disc"), line = G("cylinder"), ball = G("sphere");
            _out.WriteLine($"a block {box:F3}, a disc on its end {disc:F3}, a cylinder on its side {line:F4}, a ball {ball:F4} W/K");
            Assert.InRange(disc / box, 0.7, 0.9);   // π/4 of the block's area, the same load
            Assert.InRange(line, 0.01, box / 2);
            Assert.InRange(ball, 0.005, line);
        }
    }
}
