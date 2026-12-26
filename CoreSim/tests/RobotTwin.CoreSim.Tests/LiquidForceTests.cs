using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[sivi-kuvvet] What a liquid does to a body in it or under it, against what is known in closed form: a ball sinking in honey, a tap's water on a tray, a light ball let go under water.</summary>
    public class LiquidForceTests
    {
        private const double G = 9.80665;
        private readonly ITestOutputHelper _out;
        public LiquidForceTests(ITestOutputHelper output) => _out = output;

        private static string F(double v) => v.ToString(CultureInfo.InvariantCulture);

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        /// <summary>A ball in the middle of a glass 80 mm wide with 100 mm of a liquid in it.</summary>
        private static (WorldPhysics Physics, WorldObject Ball) Glass(string liquid, double spacing, double radius, double density, double bottom)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var glass = w.AddBody("cylinder", 0.086, 0.086, 0.14, new WorldPose(), "CAM");
            glass.IsStatic = true;
            (glass.Parameters["tube.wall"], glass.Parameters["tube.bottom"]) = ("0.003", "0.003");
            var body = w.AddBody("cylinder", 0.0794, 0.0794, 0.1, new WorldPose { Z = 0.0033 }, "PLA");
            (body.Parameters["liquid"], body.Parameters["liquid.spacing"]) = (liquid, F(spacing));
            var ball = w.AddBody("sphere", 2 * radius, 2 * radius, 2 * radius, new WorldPose { Z = 0.003 + bottom }, "PLA");
            ball.MassKg = density * 4 / 3 * Math.PI * radius * radius * radius;
            return (Build(w), ball);
        }

        [Fact]
        [Trait("Speed", "Slow")]
        public void ABallSinksInHoneyAsStokesAndFaxenSay()
        {
            // Stokes: v = 2(ρ_b − ρ)gR²/9μ; Faxén, on a tube's axis: × 1 − 2.104λ + 2.089λ³ − 0.948λ⁵, λ = R/R_tube (Re 0.03)
            const double R = 0.01, tube = 0.04, dense = 2500;
            var (p, ball) = Glass("honey", 0.0045, R, dense, 0.065);
            var body = p.Scene.FindBody(ball.Id)!;
            for (int i = 0; i < 500; i++) p.Advance(1e-3, null);
            double from = body.Position.Z;
            for (int i = 0; i < 400; i++) p.Advance(1e-3, null);
            var honey = p.Liquids.Single().Body;
            double speed = (from - body.Position.Z) / 0.4, l = R / tube;
            double theory = 2.0 / 9 * (dense - honey.RestDensity) * G * R * R / honey.DynamicViscosity * (1 - 2.10444 * l + 2.08877 * Math.Pow(l, 3) - 0.94813 * Math.Pow(l, 5));
            _out.WriteLine($"it sinks at {speed * 1e3:0.00} mm/s; {theory * 1e3:0.00} by Stokes and Faxén");
            ValidationRecord.Row("liq.ball-honey", theory * 1e3, speed * 1e3, "mm/s", 1, 1);
            Assert.InRange(speed / theory, 0.9, 1.1);
        }

        [Fact]
        public void ATapsWaterPushesATrayByItsWeightAndItsMomentum()
        {
            // what the tray holds is weighed, and what comes in at speed v is stopped: ρQv + mg
            const double perMinute = 1.5e-3, wall = 0.004, floor = 0.05;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var tray = w.AddBody("box", 0.08, 0.08, 0.03, new WorldPose { Z = floor }, "PLA");
            tray.IsStatic = true;
            (tray.Parameters["shell"], tray.Parameters["wall"]) = ("true", F(wall));
            var tap = w.AddBody("box", 0.012, 0.012, 0.012, new WorldPose { Z = 0.204 }, "PLA");
            tap.IsStatic = true;
            foreach (var (name, value) in new[] { ("liquid", "water"), ("liquid.spacing", "0.003"), ("liquid.flow", F(perMinute * 1e3)), ("liquid.flow.dir", "-z"), ("liquid.empty", "true"), ("liquid.flow.max", "0.2") })
                tap.Parameters[name] = value;
            var p = Build(w);
            var body = p.Scene.FindBody(tray.Id)!;
            double push = 0, held = 0, speed = 0;
            int steps = 0, seen = 0;
            for (int i = 1; i <= 550; i++)
            {
                p.Advance(1e-3, null);
                if (i <= 250) continue;
                var water = p.Liquids.Single().Body;
                steps++;
                push -= water.LastForces.TryGetValue(body, out var f) ? f.Z : 0;
                for (int k = 0; k < water.Count; k++)
                {
                    double z = water.Position(k).Z - floor - wall;
                    if (z < 0.02) held += water.Mass;
                    else if (z < 0.026) (speed, seen) = (speed - water.Velocity(k).Z, seen + 1);
                }
            }

            double carried = perMinute / 60 * p.Liquids.Single().Body.RestDensity * speed / seen, theory = carried + held / steps * G;
            _out.WriteLine($"the tray is pushed by {push / steps * 1e3:0.0} mN; ρQv {carried * 1e3:0.0} (at {speed / seen:0.00} m/s) and the {held / steps * 1e3:0.0} g it holds: {theory * 1e3:0.0}");
            ValidationRecord.Row("liq.tap-tray", theory * 1e3, push / steps * 1e3, "mN", 1, 1);
            Assert.InRange(push / steps / theory, 0.95, 1.05);
        }

        [Fact]
        [Trait("Speed", "Slow")]
        public void ALightBallLetGoUnderWaterStartsAsItsAddedMassSays()
        {
            // what it goes up against is its own mass and half the water it displaces (× 1 + 3λ³ on a tube's axis), and a drag of Cd 0.5.
            // The start is right; after it the particles' water is too thick for a ball this small (07-liquids, the limits)
            const double R = 0.01, tube = 0.04, light = 100, cd = 0.5;
            var (p, ball) = Glass("water", 0.004, R, light, 0.02);
            var body = p.Scene.FindBody(ball.Id)!;
            double rho = p.Liquids.Single().Body.RestDensity, volume = 4.0 / 3 * Math.PI * R * R * R;
            double added = light + 0.5 * rho * (1 + 3 * Math.Pow(R / tube, 3)), v = 0, up = 0, first = 0, firstTheory = 0, from = body.Position.Z;
            for (int i = 1; i <= 40; i++)
            {
                p.Advance(1e-3, null);
                for (int k = 0; k < 10; k++)
                {
                    v += 1e-4 * ((rho - light) * G / added - 0.5 * rho * cd * Math.PI * R * R * v * v / (added * volume));
                    up += 1e-4 * v;
                }

                if (i == 10) (first, firstTheory) = (body.Velocity.Z, v);
            }

            double rose = body.Position.Z - from;
            _out.WriteLine($"after 10 ms it rises at {first:0.000} m/s ({firstTheory:0.000}); after 40 ms it is {rose * 1e3:0.0} mm up ({up * 1e3:0.0})");
            ValidationRecord.Cells("liq.ball-light", ValidationRecord.Text("{0} m/s; {1} mm", "{0} m/s; {1} mm", ValidationRecord.Num(firstTheory, "0.000"), ValidationRecord.Num(up * 1e3, "0.0")),
                ValidationRecord.Text("{0} m/s; {1} mm", "{0} m/s; {1} mm", ValidationRecord.Num(first, "0.000"), ValidationRecord.Num(rose * 1e3, "0.0")), ValidationRecord.Cell.Of("—"),
                ValidationRecord.Text("{0}; {1}", "{0}; {1}", ValidationRecord.Pct((first / firstTheory - 1) * 100, "+0"), ValidationRecord.Pct((rose / up - 1) * 100, "+0")));
            Assert.InRange(first / firstTheory, 0.85, 1.1);
            Assert.InRange(rose / up, 0.6, 1.05);
        }

        /// <summary>
        /// [kucuk-basinc] A part only a few spacings wide is pressed by the depth it is at, on each side of it, over its own surface. What lies beside it was counted as lying on it: a plate
        /// of 20 x 5 mm in water of 6 mm particles read 278 Pa from below for 433, and 133 for 411 at its sides, over 2190 mm² of its 1200.
        /// </summary>
        [Theory]
        [InlineData("box", 0.005, 0.006)]
        [InlineData("box", 0.005, 0.003)]
        [InlineData("box", 0.020, 0.006)]
        [InlineData("sphere", 0.020, 0.005)]
        [InlineData("cylinder", 0.020, 0.005)]
        public void ASmallPartIsPressedByTheDepthItIsAtOverItsOwnSurface(string shape, double tall, double spacing)
        {
            const double wide = 0.02, tank = 0.07, wall = 0.005, deep = 0.06, up = 0.025;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var box = w.AddBody("box", tank + 2 * wall, tank + 2 * wall, 0.09, new WorldPose(), "CAM");
            box.IsStatic = true;
            (box.Parameters["shell"], box.Parameters["wall"]) = ("true", F(wall));
            var poured = w.AddBody("box", tank - 0.0006, tank - 0.0006, deep, new WorldPose { Z = wall + 0.0003 }, "PLA");
            (poured.Parameters["liquid"], poured.Parameters["liquid.spacing"]) = ("water", F(spacing));
            var part = w.AddBody(shape, wide, wide, tall, new WorldPose { X = 0.0011, Y = 0.0007, Z = wall + up }, "steel");
            part.IsStatic = true;
            var p = Build(w);
            var water = p.Liquids.Single().Body;
            var body = p.Scene.FindBody(part.Id)!;
            double volume = wide * wide * tall * (shape == "box" ? 1 : shape == "sphere" ? Math.PI / 6 : Math.PI / 4);
            double surface = shape == "box" ? 2 * wide * wide + 4 * wide * tall : shape == "sphere" ? Math.PI * wide * wide : Math.PI * wide * (wide / 2 + tall);
            double top = wall + (water.TotalMass / water.RestDensity + volume) / (tank * tank), area = 0;
            double[] push = new double[3], over = new double[3], due = new double[3];
            Vec3 cells = Vec3.Zero, whole = Vec3.Zero;
            for (int i = 1; i <= 600; i++)
            {
                p.Advance(1e-3, null);
                if (i <= 400 || i % 10 != 0) continue;
                whole += water.LastForces[body];
                foreach (var c in p.LiquidPressureOn(part.Id))
                {
                    int side = c.Normal.Z > 0.5 ? 0 : c.Normal.Z < -0.5 ? 2 : 1;   // from above, at its sides, from below
                    push[side] += c.Pressure * c.Area;
                    over[side] += c.Area;
                    due[side] += water.RestDensity * G * (top - c.Position.Z) * c.Area;
                    cells -= c.Normal * (c.Pressure * c.Area);
                    area += c.Area / 20;
                }
            }

            var told = push.Zip(over, (f, s) => f / s).ToArray();
            var deepness = due.Zip(over, (f, s) => f / s).ToArray();
            _out.WriteLine($"{shape} {tall * 1e3:0} mm tall, {spacing * 1e3:0} mm particles: {told[0]:0} / {told[1]:0} / {told[2]:0} Pa from above, at the sides, from below ({deepness[0]:0} / {deepness[1]:0} / {deepness[2]:0} by depth) over {area * 1e6:0} mm2 of its {surface * 1e6:0}");
            for (int k = 0; k < 3; k++) Assert.InRange(told[k] / deepness[k], 0.85, 1.15);
            Assert.InRange(area / surface, 0.8, 1.1);
            Assert.InRange((cells - whole).Length / whole.Length, 0, 0.01);   // and every push is among the cells
        }
    }
}
