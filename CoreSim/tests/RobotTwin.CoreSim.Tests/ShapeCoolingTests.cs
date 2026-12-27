using System;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [yuzey-alani] A small hot part loses its heat by its own surface and shape. Every one had the box's surface round it and an
    /// endless cylinder's still air: a 25 mm ball had 1.91 times its surface and half its film, a 2 mm one a third of it.
    /// </summary>
    public class ShapeCoolingTests
    {
        private const double Sigma = 5.670374419e-8;
        private readonly ITestOutputHelper _out;

        public ShapeCoolingTests(ITestOutputHelper output) => _out = output;

        private static WorldPhysics Build(WorldDocument w) =>
            WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default).GeometryOf, null);

        /// <summary>
        /// Yovanovich's law for a body of any shape, on √A: its number at rest and G·F(Pr)·Ra^¼, F = 0.670/[1 + (0.5/Pr)^(9/16)]^(4/9)
        /// (a ball 3.545 and 1.023, a cube 3.388 and 0.951). The engine's laws are Churchill's for a ball and Churchill and Chu's for the rest.
        /// </summary>
        private static double Film(double rest, double g, double area, double t, double air, double fall)
        {
            double tf = (t + air) / 2, rho = Sdk.Atmosphere.Density(tf, 101325, 0), k = 0.0241 + 7.6e-5 * tf;
            double nu = Sdk.Atmosphere.Viscosity(tf) / rho, alpha = k / (rho * 1006), l = Math.Sqrt(area);
            double ra = fall * Math.Abs(t - air) / (tf + 273.15) * l * l * l / (nu * alpha);
            return (rest + g * 0.670 / Math.Pow(1 + Math.Pow(0.5 * alpha / nu, 9.0 / 16), 4.0 / 9) * Math.Pow(ra, 0.25)) * k / l;
        }

        [Theory]
        [InlineData("sphere", 0.025)]
        [InlineData("sphere", 0.005)]
        [InlineData("box", 0.025)]
        [InlineData("box", 0.005)]
        [InlineData("sphere", 0.002)]
        [InlineData("sphere", 0.002, true)]
        public void ASmallPartCoolsByItsOwnSurfaceAndShape(string shape, double size, bool loose = false)
        {
            const double air = 25;
            var w = new WorldDocument();
            w.Environment.AmbientC = air;
            var b = w.AddBody(shape, size, size, size, new WorldPose { Z = 0.5 }, "ALÜMİNYUM");
            b.IsStatic = !loose;
            b.Parameters["temperature"] = "80";
            double fall = loose ? 0 : 9.81;   // let go it hangs where it is, and its warm air with it
            w.Environment.Gravity = fall;
            var p = Build(w);

            bool ball = shape == "sphere";
            double area = ball ? Math.PI * size * size : 6 * size * size, volume = ball ? Math.PI / 6 * size * size * size : size * size * size;
            var mat = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("ALÜMİNYUM");
            double t = 80, seconds = size > 0.01 ? 200 : size > 0.004 ? 30 : 8;
            const double dt = 1e-2;
            while (p.Scene.Time < seconds - 1e-9)
            {
                p.Advance(dt, null);
                double h = ball ? Film(3.545, 1.023, area, t, air, fall) : Film(3.388, 0.951, area, t, air, fall);
                double tk = t + 273.15, ta = air + 273.15;
                t -= (h * (t - air) + mat.Emissivity * Sigma * (tk * tk * tk * tk - ta * ta * ta * ta)) * area * dt / (mat.Density * volume * mat.SpecificHeatAt(t));
            }

            double model = p.TemperatureOf(b.Id);
            _out.WriteLine($"{shape} {size * 1000:0} mm, {seconds:0} s: {model:F2} °C, by the law {t:F2} °C ({((80 - model) / (80 - t) - 1) * 100:+0.0;-0.0} % of what it lost)");
            if (size > 0.01) ValidationRecord.Row(ball ? "heat.ball" : "heat.small-cube", t, model, "°C", 2, 0);
            Assert.InRange((80 - model) / (80 - t), 0.95, 1.05);
        }

        /// <summary>A part's number at rest is its electrostatic capacitance's: a ball's 2√π, a thin disc's 8·r/√(2π·r²), a cube's 0.6607·4π·a/√(6·a²).</summary>
        [Fact]
        public void APartsNumberAtRestIsItsCapacitance()
        {
            double Off(double model, double exact, string what)
            {
                _out.WriteLine($"{what}: {model:F3}, exact {exact:F3} ({(model / exact - 1) * 100:+0.0;-0.0} %)");
                return Math.Abs(model / exact - 1);
            }

            double cube = WorldPhysics.RestOf(new Mechanics.Vec3(0.01, 0.01, 0.01), null);
            double ball = WorldPhysics.RestOf(new Mechanics.Vec3(0.01, 0.01, 0.01), Mechanics.CollisionShape.Sphere(0.005));
            double disc = WorldPhysics.RestOf(new Mechanics.Vec3(0.1, 0.1, 1e-5), Mechanics.CollisionShape.Cylinder(0.05, 1e-5));
            // a needle's, 2π·L/[ln(L/r) − (1 − ln 2)] to the second order in 1/ln(L/r)
            const double length = 0.4, r = 0.002;
            double needle = WorldPhysics.RestOf(new Mechanics.Vec3(2 * r, 2 * r, length), Mechanics.CollisionShape.Cylinder(r, length));
            Assert.True(Off(ball, 2 * Math.Sqrt(Math.PI), "ball") < 1e-9);
            Assert.True(Off(disc, 8 / Math.Sqrt(2 * Math.PI), "disc") < 0.01);
            Assert.True(Off(cube, 4 * Math.PI * 0.6607 / Math.Sqrt(6), "cube") < 0.01);
            Assert.True(Off(needle, 2 * Math.PI * length / (Math.Log(length / r) - 0.307) / Math.Sqrt(2 * Math.PI * r * (r + length)), "needle") < 0.1);
        }
    }
}
