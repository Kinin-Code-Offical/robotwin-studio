using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [sivi-degme-cizgisi] What a drop's edge holds: the tilt it starts down a plate at is Furmidge's, m·g·sin α = σ·w·(cos θ_r − cos θ_a); under it, it stays where it is.
    /// </summary>
    public class DropHoldTests
    {
        private readonly ITestOutputHelper _out;

        public DropHoldTests(ITestOutputHelper output) => _out = output;

        private static (PhysicsScene Scene, SceneBody Plate, LiquidBody Water) Drop(string material, double microlitres, double s, bool free = false)
        {
            var scene = new PhysicsScene { GroundEnabled = false };
            var plate = new SceneBody { Shape = CollisionShape.Box(new Vec3(0.3, 0.1, 0.01)), Position = new Vec3(0, 0, -0.005), IsStatic = !free, Material = material };
            scene.AddBody(plate);
            var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false };
            double r = Math.Pow(3 * microlitres * 1e-9 / (2 * Math.PI), 1.0 / 3);
            water.Add(LiquidBody.Lattice(new Vec3(-r, -r, s / 2), new Vec3(r, r, r), s, p => p.LengthSquared < r * r));
            return (scene, plate, water);
        }

        private static void Run(PhysicsScene scene, LiquidBody water, double seconds)
        {
            for (int i = 0; i < seconds * 1000 - 0.5; i++)
            {
                scene.Step(1e-3);
                water.Step(scene, 1e-3);
                water.ApplyForces();
            }
        }

        /// <summary>How wide the drop is across the plate, where it lies on it (m).</summary>
        private static double Width(LiquidBody water)
        {
            var across = Enumerable.Range(0, water.Count).Select(water.Position).Where(p => p.Z < water.Spacing).Select(p => p.Y).ToList();
            return across.Max() - across.Min() + water.Spacing;
        }

        [Theory]
        [InlineData("pla", 0.5)]
        [InlineData("acrylic", 0.5)]
        [InlineData("ptfe", 0.5)]
        [InlineData("steel", 1.0)]
        public void ADropStartsDownAPlateAtTheTiltItsAnglesSay(string material, double mm)
        {
            var (scene, _, water) = Drop(material, 60, mm * 1e-3);
            Run(scene, water, 0.4);
            double wide = Width(water), hold = LiquidBody.ContactHold(material, LiquidKind.Water), weight = water.Mass * water.Count * 9.81;
            double sine = LiquidKind.Water.SurfaceTension * wide * hold / weight, says = Math.Asin(sine) * 180 / Math.PI, x0 = water.CentreOfMass().X, slides = double.NaN;
            for (double tilt = 0.5 * says; tilt < 2 * says && double.IsNaN(slides); tilt += says / 1000)   // half a second for the half of it
            {
                scene.Gravity = new Vec3(9.81 * Math.Sin(tilt * Math.PI / 180), 0, -9.81 * Math.Cos(tilt * Math.PI / 180));
                Run(scene, water, 1e-3);
                if (water.CentreOfMass().X - x0 > 0.25 * wide) slides = tilt;
            }

            double ratio = Math.Sin(slides * Math.PI / 180) / sine;
            _out.WriteLine($"{material}: {water.Count} particles, {wide * 1e3:0.0} mm wide, cos θr − cos θa = {hold:0.00}: Furmidge {says:0.0}°, slides at {slides:0.0}° (sin {ratio:0.00} of it)");
            if (material is "pla" or "ptfe") ValidationRecord.Row(material == "pla" ? "liq.drop-slides" : "liq.drop-slides-ptfe", says, slides, "°", 1, 0);
            Assert.InRange(ratio, 0.8, 1.42);   // (eight drops of steel's 36 particles that began a micrometre apart: 1.34 to 1.38)
        }

        [Fact]
        public void ADropUnderItsTiltDoesNotCreep()
        {
            var (scene, _, water) = Drop("pla", 60, 0.5e-3);
            Run(scene, water, 0.4);
            double says = Math.Asin(LiquidKind.Water.SurfaceTension * Width(water) * LiquidBody.ContactHold("pla", LiquidKind.Water) / (water.Mass * water.Count * 9.81));
            scene.Gravity = new Vec3(9.81 * Math.Sin(0.65 * says), 0, -9.81 * Math.Cos(0.65 * says));
            Run(scene, water, 0.3);   // it leans into it
            double x0 = water.CentreOfMass().X;
            Run(scene, water, 0.7);
            double crept = water.CentreOfMass().X - x0;
            _out.WriteLine($"at {0.65 * says * 180 / Math.PI:0.0}° it moves {crept * 1e3:0.00} mm in 0.7 s");
            Assert.InRange(crept, -0.1e-3, 0.25e-3);   // without a hold along the edge 1.5 mm, without any 1 m
        }

        /// <summary>
        /// A puddle fed from above stands higher than one whose edge holds nothing, one that dries up lower: the difference of ½·ρ·g·h² at the same radius is what a
        /// metre of its edge holds with, σ·(cos θ_r − cos θ_a)/2 either way. (Some of the edge goes on by what comes down over it, which it does not hold:
        /// it holds with less than the formula's.)
        /// </summary>
        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(true)]
        [InlineData(false)]
        public void APuddlesEdgeHoldsAsItIsFedAndAsItDries(bool fed)
        {
            const double s = 0.75e-3;
            List<(double Radius, double High)> Goes(double factor)
            {
                var scene = new PhysicsScene { GroundEnabled = false };
                scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(0.1, 0.1, 0.01)), Position = new Vec3(0, 0, -0.005), IsStatic = true, Material = "pla" });
                var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false, ContactHoldFactor = factor };
                double wide = fed ? 0.016 : 0.018, high = fed ? 3.6e-3 : 5e-3;
                water.Add(LiquidBody.Lattice(new Vec3(-wide / 2, -wide / 2, s / 2), new Vec3(wide / 2, wide / 2, high), s, p => p.X * p.X + p.Y * p.Y < wide * wide / 4));
                Run(scene, water, 0.5);
                var random = new Random(1);
                var was = new List<(double, double)>();
                double radii = 0, heights = 0;
                for (int i = 1; i <= 1000; i++)
                {
                    if (fed)
                    {
                        double turn = random.NextDouble() * 2 * Math.PI, out_ = 5e-3 * Math.Sqrt(random.NextDouble()), x = out_ * Math.Cos(turn), y = out_ * Math.Sin(turn);
                        double top = Enumerable.Range(0, water.Count).Select(water.Position).Where(p => (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y) < s * s).Select(p => p.Z).DefaultIfEmpty(0).Max();
                        water.Add(new[] { new Vec3(x, y, top + s) }, new Vec3(0, 0, -0.05));
                    }
                    else water.Take(water.Position(random.Next(water.Count)), s, 1, 9.81, out _);

                    Run(scene, water, 1e-3);
                    var all = Enumerable.Range(0, water.Count).Select(water.Position).ToList();
                    var low = all.Where(p => p.Z < s).Select(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)).OrderBy(r => r).ToList();
                    radii += low[(int)(0.95 * (low.Count - 1))] / 50;
                    heights += 2 * all.Where(p => p.X * p.X + p.Y * p.Y < 25e-6).Average(p => p.Z) / 50;   // twice its middle's mean height
                    if (i % 50 != 0) continue;
                    was.Add((radii, heights));
                    radii = heights = 0;
                }

                return was;
            }

            List<(double Radius, double High)> free = Goes(0), held = Goes(1);
            var holds = new List<double>();
            foreach (var (radius, high) in held.Skip(4))   // its edge is under way
            {
                var (at, stands) = free.OrderBy(f => Math.Abs(f.Radius - radius)).First();
                if (Math.Abs(at - radius) < 0.2e-3) holds.Add(0.5 * LiquidKind.Water.Density * 9.81 * (high * high - stands * stands) * (fed ? 1 : -1));
            }

            double formula = LiquidKind.Water.SurfaceTension * LiquidBody.ContactHold("pla", LiquidKind.Water) / 2, mean = holds.Average();
            _out.WriteLine($"PLA, {(fed ? "fed" : "drying")}: its edge holds with {mean * 1e3:0.0} mN on a metre at {holds.Count} radii ({holds.Min() * 1e3:0.0} to {holds.Max() * 1e3:0.0}); σ·(cos θr − cos θa)/2 = {formula * 1e3:0.0}");
            ValidationRecord.Row(fed ? "liq.edge-fed" : "liq.edge-dries", formula * 1e3, mean * 1e3, "mN/m", 1, 0);
            Assert.True(holds.Count >= 4, "the two puddles had the same radius at some time");
            Assert.InRange(mean / formula, fed ? 0.45 : 0.65, 1.15);
        }

        [Fact]
        public void SpiltWaterThatPartedIntoDropsStaysWhereItIs()
        {
            const double s = 2e-3;
            var scene = new PhysicsScene { GroundEnabled = false };
            scene.AddBody(new SceneBody { Shape = CollisionShape.Box(new Vec3(1.2, 1.2, 0.01)), Position = new Vec3(0, 0, -0.005), IsStatic = true, Material = "ptfe" });
            var water = new LiquidBody("w", LiquidKind.Water, s) { SleepEnabled = false };
            water.Add(LiquidBody.Lattice(new Vec3(-0.01, -0.01, 0.021), new Vec3(0.01, 0.01, 0.04), s, _ => true));
            double Reach() => Enumerable.Range(0, water.Count).Select(water.Position).Select(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)).OrderBy(r => r).ElementAt((int)(0.95 * (water.Count - 1)));
            Run(scene, water, 1);
            double after1 = Reach();
            Run(scene, water, 1);
            double after2 = Reach();
            _out.WriteLine($"8 mL dropped on PTFE: 95 % within {after1 * 1e3:0} mm after 1 s, {after2 * 1e3:0} mm after 2 s");
            Assert.InRange(after2 / after1, 0.97, 1.03);
        }

        [Fact]
        public void ADropGoesAlongWithThePlateAndPushesBackOnIt()
        {
            var (scene, plate, water) = Drop("pla", 60, 1e-3, free: true);
            plate.Mass = 0.05;
            plate.Inertia = new Vec3(1, 1, 1);   // it goes straight
            scene.Gravity = Vec3.Zero;
            Run(scene, water, 0.3);
            // the plate set going on its own; the drop holds on to it by its edge alone (water hardly drags at this size)
            double m = water.Mass * water.Count, before = plate.Velocity.X * plate.Mass + m * Mean(water).X;
            plate.Velocity = new Vec3(0.02, 0, 0);
            double given = plate.Mass * 0.02, apart = water.CentreOfMass().X - plate.Position.X;
            Run(scene, water, 0.3);
            double after = plate.Velocity.X * plate.Mass + m * Mean(water).X;
            double slipped = apart - (water.CentreOfMass().X - plate.Position.X);
            _out.WriteLine($"the plate goes {plate.Position.X * 1e3:0.00} mm and the drop {slipped * 1e3:0.00} mm less; momentum {after * 1e6:0.0} µN·s of {(given + before) * 1e6:0.0}");
            Assert.InRange(slipped, -0.3e-3, 0.3e-3);
            Assert.InRange(after / (given + before), 0.99, 1.01);
        }

        private static Vec3 Mean(LiquidBody water)
        {
            var sum = Vec3.Zero;
            for (int i = 0; i < water.Count; i++) sum += water.Velocity(i);
            return sum * (1.0 / water.Count);
        }
    }
}
