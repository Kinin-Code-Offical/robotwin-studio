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
    /// [faz-degisim-izleme] Every phase change booked by its mass and latent heat: hot water steaming in the open (what
    /// evaporated is the liquid's own count, at its latent heat; the vapour that came into the air less what left it is the
    /// vapour in the air and mixed into the room), a block below 0 °C gathering the room's moisture as frost (at the heat of
    /// sublimation, the vapour's and the ice's), and a sealed pot's gas (its air and vapour adding to its pressure, the
    /// vapour no more than saturates it, the water boiling where Antoine's curve meets that pressure).
    /// </summary>
    public class PhaseBookTests
    {
        private readonly ITestOutputHelper _out;

        public PhaseBookTests(ITestOutputHelper output) => _out = output;

        private static string F(double v) => v.ToString(CultureInfo.InvariantCulture);

        private static WorldPhysics Build(WorldDocument w) => WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);

        /// <summary>A glass of water at <paramref name="tempC"/> in a 20 °C room at 50 %, under a 5 kg steel lid resting on its rim when <paramref name="lid"/>, a 900 °C steel cube in it when <paramref name="boil"/>.</summary>
        private static (WorldDocument World, WorldObject Water) Glass(double tempC, bool lid, bool boil)
        {
            var w = new WorldDocument();
            const double ro = 0.035, ri = ro - 0.0025 - 0.0005, height = 0.10;
            var glass = w.AddBody("cylinder", 2 * ro, 2 * ro, height, new WorldPose(), "CAM");
            glass.IsStatic = true;
            glass.MassKg = 0.21;
            glass.Parameters["tube.wall"] = "0.0025";
            glass.Parameters["tube.bottom"] = "0.006";
            glass.Parameters["temperature"] = F(tempC);
            var water = w.AddBody("cylinder", 2 * ri, 2 * ri, 0.03, new WorldPose { Z = 0.0065 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.Parameters["temperature"] = F(tempC);
            if (boil)
            {
                var stone = w.AddBody("box", 0.015, 0.015, 0.015, new WorldPose { Z = 0.0065 }, "steel");
                stone.MassKg = 7850 * 0.015 * 0.015 * 0.015;
                stone.Parameters["temperature"] = "900";
            }

            if (lid)
            {
                var cover = w.AddBody("box", 0.12, 0.12, 0.002, new WorldPose { Z = height }, "steel");
                cover.MassKg = 5;
                cover.Parameters["temperature"] = F(tempC);
            }

            w.Environment.AmbientC = 20;
            w.Sdk.Atmosphere.Humidity = 0.5;
            return (w, water);
        }

        [Fact]
        public void SteamingWaterIsBookedByItsMassAndLatentHeat()
        {
            var (w, _) = Glass(95, false, false);
            var p = Build(w);
            var l = p.Liquids.Single();
            for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
            var book = p.PhaseBooks["water"];
            var (air, mist, mixed, _) = p.VapourOf("water");
            double latent = LiquidKind.Water.LatentHeatAt(l.T), inAir = book.VapourIn - book.VapourOut;
            _out.WriteLine($"2 s: evaporated {book.Evaporated.Kg * 1e6:F1} mg ({l.Evaporated * 1e6:F1} by the liquid's count), {book.Evaporated.Heat:F2} J ({book.Evaporated.Heat / book.Evaporated.Kg / 1e6:F4} MJ/kg, L at {l.T:F1} °C {latent / 1e6:F4}); " +
                           $"mist formed {book.MistFormed.Kg * 1e6:F1} mg, evaporated again {book.MistEvaporated.Kg * 1e6:F1} mg; condensed on parts {book.CondensedOnParts.Kg * 1e6:F2} mg; " +
                           $"vapour in less out {inAir * 1e6:F1} mg, in the air and mixed into the room {(air + mixed) * 1e6:F1} mg (mist {mist * 1e6:F1} mg); heat taken {book.HeatTaken:F2} J, given {book.HeatGiven:F2} J");
            Assert.True(book.Evaporated.Kg > 1e-5, "it steams");
            Assert.Equal(l.Evaporated, book.Evaporated.Kg, 12);
            Assert.Equal(l.Boiled, book.Boiled.Kg, 12);
            Assert.InRange(book.Evaporated.Heat / book.Evaporated.Kg, 0.99 * latent, 1.01 * latent);
            Assert.True(book.MistFormed.Kg > 0 && book.MistFormed.Heat > 0, "its steam condenses into mist, giving its heat to the air");
            // what is under a puff (3 mm) waits for the next step, as VapourTests counts it
            Assert.InRange(inAir, 0.97 * (air + mixed), (air + mixed) * 1.001 + 1e-9);
        }

        [Fact]
        public void ABlockBelowFreezingGathersFrostAtTheHeatOfSublimation()
        {
            var w = new WorldDocument();
            var block = w.AddBody("box", 0.06, 0.06, 0.06, new WorldPose(), "steel");
            block.IsStatic = true;
            block.MassKg = 7850 * 0.06 * 0.06 * 0.06;
            block.Parameters["temperature"] = "-10";
            w.Environment.AmbientC = 25;
            w.Sdk.Atmosphere.Humidity = 0.6;
            var p = Build(w);
            for (int i = 0; i < 5000; i++) p.Advance(1e-3, null);
            var book = p.PhaseBooks["water"];
            double t = p.TemperatureOf(block.Id), sublimation = LiquidKind.Water.LatentHeatAt(t) + 333.55e3;
            _out.WriteLine($"5 s: frost {book.Frost.Kg * 1e6:F2} mg, {book.Frost.Heat:F3} J ({book.Frost.Heat / Math.Max(1e-30, book.Frost.Kg) / 1e6:F4} MJ/kg; L + L_f at {t:F2} °C {sublimation / 1e6:F4}); dew {book.Dew.Kg * 1e6:F2} mg; room dew count {p.DewCondensed * 1e6:F2} mg");
            Assert.True(book.Frost.Kg > 1e-7, "the room's moisture comes out on it as frost");
            Assert.Equal(0, book.Dew.Kg);
            Assert.InRange(book.Frost.Kg, 0.999 * p.DewCondensed, 1.001 * p.DewCondensed);
            Assert.InRange(book.Frost.Heat / book.Frost.Kg, 0.99 * sublimation, 1.01 * sublimation);
        }

        [Fact]
        public void ASealedPotsGasIsItsAirAndItsVapour()
        {
            var (w, water) = Glass(95, true, true);
            var p = Build(w);
            VesselReading? last = null;
            double worstSum = 0, mostSaturated = 0;
            for (int i = 1; i <= 1000; i++)
            {
                p.Advance(1e-3, null);
                if (p.VesselState(water.Id) is not { Vented: false } r) continue;
                last = r;
                worstSum = Math.Max(worstSum, Math.Abs(r.Air + r.Vapour - r.Pressure) / r.Pressure);
                mostSaturated = Math.Max(mostSaturated, r.RelativeSaturation);
            }

            var s = last!.Value;
            _out.WriteLine($"1 s: {s.Pressure:F0} Pa = air {s.Air:F0} + vapour {s.Vapour:F0} (saturation at {s.TemperatureC:F2} °C {s.Saturation:F0}, {s.RelativeSaturation * 100:F1} %); boils at {s.BoilingPoint:F2} °C (Antoine at that pressure {LiquidKind.Water.BoilingPointAt(s.Pressure):F2}); headspace {s.Volume * 1e6:F1} cm³");
            Assert.True(worstSum < 1e-12, "its air and its vapour make its pressure");
            Assert.True(s.Pressure > 101325 + 3000, "the lid holds its steam's pressure");
            Assert.True(mostSaturated <= 1.02, $"its vapour no more than saturates it ({mostSaturated:F3})");
            Assert.InRange(s.BoilingPoint, LiquidKind.Water.BoilingPointAt(s.Pressure) - 0.01, LiquidKind.Water.BoilingPointAt(s.Pressure) + 0.01);
            Assert.Null(p.VesselState("nothing"));
        }
    }
}
