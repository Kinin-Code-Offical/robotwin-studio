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
    /// <summary>
    /// [e-buhar-basinc] A closed vessel's gas: a glass of 95 °C water heated by a 900 °C steel cube in it, under a steel lid
    /// resting on its rim. The air shut in and the vapour gathering over the water raise its pressure; a lid lighter than
    /// that pressure over the headspace's area lifts, lets it out and falls back (it rattles); a heavy one holds it, and the
    /// water boils at that pressure, above 100 °C. A lid held over a gap builds none.
    /// </summary>
    public class VesselPressureTests
    {
        private readonly ITestOutputHelper _out;

        public VesselPressureTests(ITestOutputHelper output) => _out = output;

        private static string F(double v) => v.ToString(CultureInfo.InvariantCulture);

        private static (WorldPhysics P, WorldObject Lid) Pot(bool seated, double lidKg)
        {
            var w = new WorldDocument();
            const double ro = 0.035, ri = ro - 0.0025 - 0.0005, height = 0.10;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            glass.Parameters["temperature"] = "95";
            var water = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.03, new WorldPose { Z = 0.0065 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.Parameters["temperature"] = "95";
            var stone = w.AddBody("box", 0.015, 0.015, 0.015, new WorldPose { Z = 0.0065 }, "steel");   // under the water
            stone.MassKg = 7850 * 0.015 * 0.015 * 0.015;
            stone.Parameters["temperature"] = "900";
            var lid = w.AddBody("box", 0.12, 0.12, 0.002, new WorldPose { Z = height + (seated ? 0 : 0.005) }, "steel");
            lid.MassKg = lidKg;
            lid.IsStatic = !seated;
            lid.Parameters["temperature"] = "95";
            w.Environment.AmbientC = 20;
            w.Sdk.Atmosphere.Humidity = 0.5;
            return (WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null), lid);
        }

        [Fact]
        public void ALightLidRattlesAsItsPotsPressurePassesItsWeight()
        {
            const double LidKg = 0.226;
            var (p, _) = Pot(true, LidKg);
            var l = p.Liquids.Single();
            int vents = 0;
            bool was = false;
            double before = 0, first = double.NaN, area = 0, rise = 0;
            for (int i = 1; i <= 2000; i++)
            {
                p.Advance(1e-3, null);
                if (p.HeadspaceOf(l) is not { } hs) continue;
                area = Math.PI * hs.Radius * hs.Radius;
                if (!hs.Vented)
                {
                    if (vents == 0) rise = Math.Max(rise, hs.Pressure - 101325 - before);   // a thermal step's rise (50 ms)
                    before = hs.Pressure - 101325;
                }
                else if (!was && ++vents == 1) first = before;
                was = hs.Vented;
            }

            double lift = LidKg * 9.81 / area;
            _out.WriteLine($"lifted {vents} times in 2 s; first at {first:F0} Pa over the room's (its weight over the headspace's {area * 1e4:F1} cm²: {lift:F0} Pa; the pressure rose by up to {rise:F0} Pa a thermal step)");
            Assert.InRange(first, 0.95 * lift, lift + rise);   // it lifts on the thermal step after its steam outweighs it
            Assert.True(vents >= 3, "it rattles: lifts, lets the steam out, falls back and seals again");
        }

        [Fact]
        public void AHeavyLidHoldsThePressureAndTheWaterBoilsAboveAHundred()
        {
            var (p, _) = Pot(true, 5);
            var l = p.Liquids.Single();
            double most = 0, boils = 0;
            for (int i = 1; i <= 1000; i++)
            {
                p.Advance(1e-3, null);
                if (p.HeadspaceOf(l) is not { Vented: false } hs) continue;
                if (hs.Pressure - 101325 > most)
                {
                    most = hs.Pressure - 101325;
                    boils = l.BoilingPoint;
                }
            }

            double theory = LiquidKind.Water.BoilingPointAt(101325 + most);
            _out.WriteLine($"held {most:F0} Pa over the room's; the water boils at {boils:F2} °C there (Antoine: {theory:F2} °C)");
            Assert.True(most > 3000, "its steam presses on the lid it cannot lift");
            Assert.InRange(boils, theory - 0.01, theory + 0.01);
            Assert.True(boils > 100.5, "and the water boils above 100 °C");
        }

        [Fact]
        public void ALidHeldOverAGapBuildsNoPressure()
        {
            var (p, _) = Pot(false, 0.226);
            var l = p.Liquids.Single();
            double most = 0;
            bool found = false;
            for (int i = 1; i <= 500; i++)
            {
                p.Advance(1e-3, null);
                if (p.HeadspaceOf(l) is not { } hs) continue;
                found = true;
                Assert.True(hs.Vented, "its gas goes out round it");
                most = Math.Max(most, Math.Abs(hs.Pressure - 101325));
            }

            Assert.True(found, "it still holds the vapour over the water (a headspace)");
            Assert.Equal(0, most);
        }
    }
}
