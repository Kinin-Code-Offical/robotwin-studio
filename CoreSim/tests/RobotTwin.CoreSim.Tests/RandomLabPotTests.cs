using System;
using System.Collections.Generic;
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
    /// [hf-lab] Random pots: one or two liquids, a hot or a cold stone in them, a lid on them or over them, in a warm or a cold, a dry or a damp room. All water is
    /// somewhere (in the pot, in the air, on the lid, in the room), the books of mass, momentum and heat close, two liquids push each other alike, and nothing gets hotter
    /// than the hottest or colder than the coldest there was.
    /// </summary>
    public class RandomLabPotTests
    {
        private readonly ITestOutputHelper _out;

        public RandomLabPotTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(2)]   // a lid the room's dew gathers on
        [InlineData(5)]   // oil on water
        public void APotsBooksCloseWhateverIsInIt(int seed) => Run(seed);

        [Theory]
        [Trait("Speed", "Slow")]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(4)]
        public void MorePotsBooksClose(int seed) => Run(seed);

        private void Run(int seed)
        {
            var r = new Random(4200 + seed);
            double U(double lo, double hi) => lo + (hi - lo) * r.NextDouble();
            string Of(params string[] of) => of[r.Next(of.Length)];
            var w = new WorldDocument();
            double hottest = U(0, 38), coldest = hottest;
            w.Environment.AmbientC = hottest;
            w.Sdk.Atmosphere.Humidity = U(0.4, 0.95);
            var said = new List<string> { $"room {hottest:0} °C {w.Sdk.Atmosphere.Humidity:0%}" };
            WorldObject Put(string shape, double wide, double high, double x, double z, string material, double temp, string what)
            {
                var o = w.AddBody(shape, wide, wide, high, new WorldPose { X = x, Z = z }, material);
                o.Parameters["temperature"] = temp.ToString(CultureInfo.InvariantCulture);
                (hottest, coldest) = (Math.Max(hottest, temp), Math.Min(coldest, temp));
                said.Add($"{what} {wide * 1000:0} × {high * 1000:0} mm {temp:0} °C");
                return o;
            }

            double outer = U(0.025, 0.04), wall = U(0.002, 0.004), floor = U(0.003, 0.007), tall = U(0.05, 0.09), inner = outer - wall - 0.0003, z = floor + 0.0003;
            var pot = Put("cylinder", 2 * outer, tall, 0, 0, Of("CAM", "steel", "ALÜMİNYUM"), U(5, 95), "pot");
            pot.IsStatic = true;
            pot.Parameters["tube.wall"] = wall.ToString(CultureInfo.InvariantCulture);
            pot.Parameters["tube.bottom"] = floor.ToString(CultureInfo.InvariantCulture);
            int liquids = 1 + seed % 2;
            for (int k = 0; k < liquids; k++)
            {
                double deep = U(0.15, 0.3) * tall;
                string kind = k == 0 ? "water" : Of("water", "oil", "glycerol");
                Put("cylinder", 2 * inner, deep, 0, z, "PLA", U(5, 95), kind).Parameters["liquid"] = kind;
                z += deep;
            }

            double stone = U(0.008, 0.4 * inner);
            Put(Of("box", "sphere", "cylinder"), stone, stone, 0.3 * inner, floor + 0.0005, Of("steel", "BAKIR", "CAM"), r.Next(2) == 0 ? U(-30, 10) : U(100, 600), "stone");
            if (seed % 3 != 0) Put("box", 2.6 * outer, U(0.001, 0.004), 0, tall + U(0.0002, 0.01), Of("steel", "CAM", "ALÜMİNYUM"), U(-5, 25), "lid").IsStatic = seed % 3 == 1;

            var p = WorldPhysics.Build(w, new ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            p.EnergyBalance();
            double water = 0, mass = 0, momentum = 0, apart = 0, heat = 0, most = double.MinValue, least = double.MaxValue;
            for (int i = 1; i <= 400; i++)
            {
                p.Advance(1e-3, null);
                if (i % 20 != 0) continue;
                foreach (var o in w.Objects)
                {
                    double t = p.TemperatureOf(o.Id);
                    (most, least) = (Math.Max(most, t), Math.Min(least, t));
                }

                var media = p.MomentumBalance().Media;
                water = Math.Max(water, media.Max(m => Math.Abs(m.UnaccountedWater)));
                mass = Math.Max(mass, media.Max(m => Math.Abs(m.UnaccountedMass)));
                momentum = Math.Max(momentum, media.Max(m => m.Unaccounted.Length / m.Total));
                apart = Math.Max(apart, media.Aggregate(Vec3.Zero, (sum, m) => sum + m.Others).Length / media.Sum(m => m.Gravity.Length));
                heat = Math.Max(heat, Math.Abs(p.EnergyBalance().Single(e => e.Account == EnergyAccount.Thermal).Unaccounted));
            }

            var all = p.MomentumBalance().Media;
            _out.WriteLine($"{seed}: {string.Join(", ", said)}: water off by {water * 1e9:0.000} µg, mass {mass * 1e9:0.000} µg, momentum {momentum:0.0e0}, heat {heat:0.0e0} J; " +
                           $"{all[0].VapourMade * 1e6:0.0} mg steamed off, {p.DewCondensed * 1e6:0.0} mg of dew, {p.CondensateDried * 1e6:0.0} mg dried; {least:0.0} to {most:0.0} °C");
            Assert.InRange(water, 0, 1e-12);
            Assert.InRange(mass, 0, 1e-12);
            Assert.InRange(momentum, 0, 0.01);
            Assert.InRange(apart, 0, 1e-9);
            Assert.InRange(heat, 0, 1e-6);
            Assert.InRange(most, coldest, hottest + 0.01);
            Assert.InRange(least, coldest - 0.01, hottest);
            if (liquids == 2) Assert.True(all[^1].Others.Z > 0.5 * all[^1].Gravity.Length, "the lower carries the upper");
        }
    }
}
