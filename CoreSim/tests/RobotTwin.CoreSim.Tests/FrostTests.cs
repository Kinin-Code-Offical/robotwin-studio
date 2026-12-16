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
    /// [f-kiragi] Frost: below 0 °C the room's moisture comes out on a part as ice, against ice's vapour pressure (lower than
    /// water's), and gives the part the heat of sublimation; warmed past 0 °C it melts and runs as water.
    /// </summary>
    public class FrostTests
    {
        private readonly ITestOutputHelper _out;

        public FrostTests(ITestOutputHelper output) => _out = output;

        private static string F(double v) => v.ToString(CultureInfo.InvariantCulture);

        private static (WorldPhysics Physics, WorldObject Part) Cold(double sx, double sy, double sz, double tempC, double roomC, double humidity)
        {
            var w = new WorldDocument();
            var part = w.AddBody("box", sx, sy, sz, new WorldPose(), "steel");
            part.IsStatic = true;
            part.MassKg = 7850 * sx * sy * sz;
            part.Parameters["temperature"] = F(tempC);
            w.Environment.AmbientC = roomC;
            w.Sdk.Atmosphere.Humidity = humidity;
            return (WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null), part);
        }

        /// <summary>
        /// A −10 °C steel block in a 25 °C room at 60 % gathers frost, not water: at first as fast as the heat–mass analogy
        /// gives over its faces in the air against ice's vapour density at its temperature, and it warms faster than its twin
        /// in a dry room by the heat of sublimation of what it gathered.
        /// </summary>
        [Fact]
        public void AFreezingBlockGathersFrostWithTheHeatOfSublimation()
        {
            const double Side = 0.06, Room = 25, Rh = 0.6, T0 = -10;
            var (humid, block) = Cold(Side, Side, Side, T0, Room, Rh);
            var (dry, _) = Cold(Side, Side, Side, T0, Room, 0);
            double first = double.NaN;
            for (int i = 1; i <= 10000; i++)
            {
                humid.Advance(1e-3, null);
                dry.Advance(1e-3, null);
                if (i == 200) first = humid.DewCondensed / 0.2;
            }

            // the analogy over its five faces in the air, with the still air's h at its temperature (as the dew's test does)
            double ts = T0, hc = ConvectionReference.StillAir(Side, ts, Room, Rh, ConvectionReference.CubeAtRest);
            double rho = RobotTwin.CoreSim.Sdk.Atmosphere.Density(Room, 101325, Rh);
            double alpha = (0.0241 + 7.6e-5 * ts) / (rho * 1006);
            double hm = hc / (rho * 1006 * Math.Pow(alpha / LiquidKind.Water.VapourDiffusivity, 2.0 / 3));
            double roomVapour = WorldPhysics.SamePressure(Rh * LiquidKind.Water.VapourDensity(Room), Room, ts);
            double e = 611.15 * Math.Exp((23.036 - ts / 333.7) * ts / (279.82 + ts));   // Buck (1996), over ice
            double overIce = e * 0.018015 / (8.314462 * (ts + 273.15));
            double rate = hm * 5 * Side * Side * (roomVapour - overIce);

            var steel = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For("steel");
            double capacity = block.MassKg!.Value * steel.SpecificHeat;
            double th = humid.TemperatureOf(block.Id), td = dry.TemperatureOf(block.Id);
            double frost = humid.Frost.Sum(f => f.Kg), water = humid.Condensate.Sum(c => c.Kg);
            double latent = humid.DewCondensed * (LiquidKind.Water.LatentHeatAt(0.5 * (T0 + th)) + 333.55e3), extra = (th - td) * capacity;
            _out.WriteLine($"first {first * 1e6:F3} mg/s, the analogy over ice {rate * 1e6:F3} mg/s; 10 s: frost {frost * 1e6:F2} mg, water {water * 1e6:F3} mg; " +
                           $"{th:F3} °C against its dry twin's {td:F3} °C: {extra:F2} J more, the sublimation's {latent:F2} J");
            {
                double all = humid.DewCondensed;   // [d21-1b]
                ValidationRecord.Cells("vap.frost", ValidationRecord.Text("{0} mg/s; hepsi; {1} J", "{0} mg/s; all; {1} J", ValidationRecord.Num(rate * 1e6, "0.000"), ValidationRecord.Num(latent, "0.00")),
                    ValidationRecord.Text("{0} mg/s; {1} / {2} mg; {3} J", "{0} mg/s; {1} of {2} mg; {3} J", ValidationRecord.Num(first * 1e6, "0.000"), ValidationRecord.Num(frost * 1e6, "0.00"), ValidationRecord.Num(all * 1e6, "0.00"), ValidationRecord.Num(extra, "0.00")),
                    ValidationRecord.Text("{0}; {1}; {2} J", "{0}; {1}; {2} J", ValidationRecord.Num((first - rate) * 1e6, "+0.000"), ValidationRecord.Num((frost - all) * 1e6, "+0.00"), ValidationRecord.Num(extra - latent, "+0.00")),
                    ValidationRecord.Text("{0}; {1}; {2}", "{0}; {1}; {2}", ValidationRecord.Pct((first / rate - 1) * 100, "+0"), ValidationRecord.Pct((frost / all - 1) * 100, "+0"), ValidationRecord.Pct((extra / latent - 1) * 100, "+0.0")));
            }

            Assert.InRange(first / rate, 0.95, 1.05);
            Assert.InRange(frost, 0.999 * humid.DewCondensed, 1.001 * humid.DewCondensed);   // all of it ice
            Assert.Equal(0, water);
            Assert.InRange(extra, 0.9 * latent, 1.1 * latent);
        }

        /// <summary>
        /// A −1 °C steel plate in a warm, humid room frosts over while it is below 0 °C; warmed past it, its frost melts as
        /// its heat over 0 °C allows and runs as water, and none of the water is lost.
        /// </summary>
        [Fact]
        public void FrostMeltsToWaterAsThePartWarmsPastZero()
        {
            var (p, plate) = Cold(0.03, 0.03, 0.002, -1, 30, 0.9);
            double frostBelow = 0, warmAt = double.NaN;
            for (int i = 1; i <= 40000; i++)
            {
                p.Advance(1e-3, null);
                double t = p.TemperatureOf(plate.Id);
                if (t < 0) frostBelow = p.Frost.Sum(f => f.Kg);
                else if (double.IsNaN(warmAt) && t > 0.5) warmAt = i * 1e-3;
                if (!double.IsNaN(warmAt) && i * 1e-3 > warmAt + 1) break;
            }

            double frost = p.Frost.Sum(f => f.Kg), water = p.Condensate.Sum(c => c.Kg) + p.Liquids.Sum(l => l.Body.TotalMass);
            _out.WriteLine($"frost below 0 °C {frostBelow * 1e6:F2} mg; past 0.5 °C at {warmAt:F1} s: frost {frost * 1e6:F3} mg, water {water * 1e6:F2} mg; " +
                           $"gathered {p.DewCondensed * 1e6:F2} mg, dried {p.CondensateDried * 1e6:F3} mg");
            Assert.True(frostBelow > 1e-6, "it frosts over below 0 °C");
            Assert.False(double.IsNaN(warmAt), "it warms past 0 °C");
            Assert.Equal(0, frost, 9);   // the frost has melted
            ValidationRecord.Cells("vap.frost-melts", ValidationRecord.Cell.Of("0 °C'yi geçince kırağı 0; su = toplanan", "frost 0 past 0 °C; water = gathered"),   // [d21-1b]
                ValidationRecord.Text("önce {0} mg kırağı, sonra {1}; toplanan {2} mg'ye {3} mg su", "{0} mg of frost before, {1} after; {3} mg of water for {2} gathered",
                    ValidationRecord.Num(frostBelow * 1e6, "0.00"), ValidationRecord.Num(frost * 1e6, "0"), ValidationRecord.Num(p.DewCondensed * 1e6, "0.00"), ValidationRecord.Num((water + p.CondensateDried) * 1e6, "0.00")),
                ValidationRecord.Text("{0} mg", "{0} mg", ValidationRecord.Num((water + p.CondensateDried - p.DewCondensed) * 1e6, "+0.000")),
                ValidationRecord.Text("{0}", "{0}", ValidationRecord.Pct(((water + p.CondensateDried) / p.DewCondensed - 1) * 100, "+0.0")));
            Assert.InRange(water + p.CondensateDried, 0.999 * p.DewCondensed, 1.001 * p.DewCondensed);   // as water, none lost
        }
    }
}
