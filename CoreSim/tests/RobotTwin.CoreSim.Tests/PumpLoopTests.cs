using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d20-19] A pump running for a while: water circulating between two tanks. The 12 V pump on the first tank's floor lifts
    /// the water over the second (its hose's end 0.2 m up), and it runs back through a slot at the foot of the wall between
    /// them, driven by the difference in their levels. Over six seconds (steady from two) not a drop is made or lost (the particles' count,
    /// the liquid's mass); the loop settles where the slot gives back what the pump lifts (the second tank stands higher
    /// by what drives that flow through the slot); and the energy closes: what the pump drew is its heat and what it gave
    /// the water, to a few tenths of a per cent.
    /// </summary>
    public class PumpLoopTests
    {
        private readonly ITestOutputHelper _out;

        public PumpLoopTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private const double L = 0.12, W = 0.06, H = 0.15, T = 0.01, Slot = 0.012, Hose = 0.2;
        private const double Bx = L + T;   // the second tank starts past the wall between them

        private static (WorldDocument World, WorldObject Pump) Tanks(bool wired)
        {
            const double bx = Bx;
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            void Wall(double x, double y, double z, double sx, double sy, double sz)
            {
                var b = w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, "AHŞAP");
                b.IsStatic = true;
            }

            Wall(-T / 2, W / 2, 0, T, W + 2 * T, H);   // the first tank's back wall
            Wall(L + T / 2, W / 2, Slot, T, W + 2 * T, H - Slot);   // the wall between them, its slot at the floor
            Wall(bx + L + T / 2, W / 2, 0, T, W + 2 * T, H);   // the second tank's far wall
            Wall(bx / 2 + L / 2, -T / 2, 0, bx + L, T, H);   // the sides, both tanks long
            Wall(bx / 2 + L / 2, W + T / 2, 0, bx + L, T, H);
            var pump = w.AddComponent(Lib, "pump-12v-240lh", new WorldPose { X = 0.022, Y = W / 2 });
            pump.IsStatic = true;
            pump.Parameters["hose.x"] = (bx + L / 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            pump.Parameters["hose.y"] = (W / 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            pump.Parameters["hose.z"] = Hose.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var water = w.AddBody("box", bx + L - 0.046, W - 0.001, 0.05, new WorldPose { X = 0.045 + (bx + L - 0.046) / 2, Y = W / 2, Z = 0.0005 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.MassKg = 998.2 * (bx + L - 0.046) * (W - 0.001) * 0.05;
            var psu = w.AddComponent(Lib, "psu-12v", new WorldPose { X = -0.3 });
            if (!wired) return (w, pump);
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = pump.Id, Pin = "+" }, 20);
            w.Connect(new CableEnd { ObjectId = pump.Id, Pin = "-" }, new CableEnd { ObjectId = psu.Id, Pin = "-" }, 20);
            return (w, pump);
        }

        /// <summary>How high the water stands in each tank, by its particles' volume (m).</summary>
        private static (double A, double B) Levels(LiquidBody liquid)
        {
            int a = 0, b = 0;
            for (int k = 0; k < liquid.Count; k++)
            {
                var x = liquid.Position(k);
                if (x.Z > 0.12) continue;   // the jet in the air
                if (x.X < L) a++;
                else if (x.X > Bx) b++;
            }

            // the first tank's floor less the pump's 40 × 30 mm under its 35 mm top
            double cell = liquid.Mass / liquid.RestDensity, va = a * cell, open = L * W - 0.040 * 0.030, below = open * 0.035;
            return (va <= below ? va / open : 0.035 + (va - below) / (L * W), b * cell / (L * W));
        }

        [Trait("Speed", "Slow")]   // [ci] over 150 s on the Linux runner: CI runs it in the slow job
        [Fact]
        public void WaterPumpedRoundTwoTanksKeepsItsMassAndItsBooks()
        {
            const double Seconds = 6;   // [ci] steady from 3 s (10 s took 4 min on Linux)
            // Still water in the same tanks: the pump in one takes up a little more or less room than its own among particles of 5.8 mm, so the two read
            // up to a millimetre apart where they stand level.
            var (idle, _) = Tanks(false);
            var rest = WorldPhysics.Build(idle, new ApproximateGeometry(idle, Lib).GeometryOf, null);
            for (int i = 0; i < 2500; i++) rest.Advance(1e-3, null);
            var (restA, restB) = Levels(rest.Liquids.Single().Body);

            var (w, pump) = Tanks(true);
            var geo = new ApproximateGeometry(w, Lib);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            var dev = wc.Compiled.DevicesOf(wc.ComponentRef(pump.Id)!).OfType<Pump>().Single();
            var liquid = p.Liquids.Single().Body;
            int count0 = liquid.Count;
            double mass0 = liquid.TotalMass;
            p.EnergyBalance();
            double drawn = 0, hydraulic = 0, deliveredAtHalf = 0;
            var levels = new List<(double T, double A, double B)>();
            for (int i = 1; i <= (int)(Seconds * 1000); i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
                drawn += dev.Voltage * dev.Current * 1e-3;
                hydraulic += dev.HydraulicPower * 1e-3;
                if (i == (int)(Seconds * 500)) deliveredAtHalf = p.PumpReadout(pump.Id)!.Value.Delivered;
                if (i % 10 != 0) continue;
                var (a, b) = Levels(liquid);
                levels.Add((i * 1e-3, a, b));
            }

            var r = p.PumpReadout(pump.Id)!.Value;
            double half = Seconds / 2, lastHalf = (r.Delivered - deliveredAtHalf) / 1000;   // m³ the pump gave in the run's second half
            var lines = p.EnergyBalance();
            double unaccounted = lines.Where(l => l.Account is EnergyAccount.Electrical or EnergyAccount.Thermal).Sum(l => Math.Abs(l.Unaccounted));
            foreach (var lv in levels.Where((_, k) => (k + 1) % 200 == 0)) _out.WriteLine($"t {lv.T:F1} s: first tank {lv.A * 1000:F1} mm, second {lv.B * 1000:F1} mm");
            var end = levels.Skip(levels.Count / 2).ToList();
            double lift = end.Average(x => x.B - x.A) - (restB - restA);
            // what drives the slot's return flow: the pump's flow through it, Cd·A·√(2g·Δh) (Cd about 0.6 past a sharp edge)
            double q = lastHalf / half, slotArea = Slot * W;
            double cdSeen = q / (slotArea * Math.Sqrt(2 * 9.81 * Math.Max(lift, 1e-6)));
            _out.WriteLine($"{count0} particles, {liquid.Count} after {Seconds} s; mass {mass0:F5} → {liquid.TotalMass:F5} kg");
            _out.WriteLine($"pump {r.Flow:F3} L/min now, {lastHalf * 1e6:F1} mL in the last {half:F0} s; the second tank stands {lift * 1000:F2} mm higher than at rest ({(restB - restA) * 1000:F2}; the slot's Cd that gives back the flow: {cdSeen:F2})");
            _out.WriteLine($"drew {drawn:F2} J, gave the water {hydraulic:F3} J; the books are short {unaccounted * 1000:F2} mJ ({unaccounted / drawn * 100:F3} %)");
            ValidationRecord.Cells("hyd.pump-loop", ValidationRecord.Cell.Of("korunur; 0", "conserved; 0"),   // [d21-1b]
                count0 == liquid.Count && mass0 == liquid.TotalMass
                    ? ValidationRecord.Text("önce ve sonra {0} parçacık, {1} kg; {2} J'de {3} mJ", "{0} particles, {1} kg before and after; {3} mJ of {2} J", ValidationRecord.Num(count0, "0"), ValidationRecord.Num(mass0, "0.00000"), ValidationRecord.Num(drawn, "0.00"), ValidationRecord.Num(unaccounted * 1000, "0.00"))
                    : ValidationRecord.Text("{0} → {1} parçacık, {2} → {3} kg; {4} J'de {5} mJ", "{0} → {1} particles, {2} → {3} kg; {5} mJ of {4} J", ValidationRecord.Num(count0, "0"), ValidationRecord.Num(liquid.Count, "0"), ValidationRecord.Num(mass0, "0.00000"), ValidationRecord.Num(liquid.TotalMass, "0.00000"), ValidationRecord.Num(drawn, "0.00"), ValidationRecord.Num(unaccounted * 1000, "0.00")),
                ValidationRecord.Text("{0}", "{0}", ValidationRecord.Num(liquid.Count - count0, "+0")),
                ValidationRecord.Text("{0} %; {1}", "{0} %; {1}", ValidationRecord.Num((liquid.TotalMass / mass0 - 1) * 100, "+0"), ValidationRecord.Pct(unaccounted / drawn * 100, "0.00000")));
            Assert.Equal(count0, liquid.Count);   // not a drop made or lost
            Assert.Equal(mass0, liquid.TotalMass, 9);
            Assert.InRange(r.Flow, 3.0, 4.0);   // 0.2 m up: near its 4 L/min free flow
            Assert.InRange(lastHalf / (r.Flow / 60000 * half), 0.9, 1.05);   // steady
            Assert.True(lift > 0, "the second tank stands higher, driving the water back");
            // The return through two particles across a 12 mm slot in a 10 mm wall. (Over ten seconds 0.64 to 0.72, by where the first particle stands; the level wanders by a fifth of a
            // millimetre from second to second, and three seconds of it give 0.61 to 0.77.)
            Assert.InRange(cdSeen, 0.45, 0.85);
            Assert.True(unaccounted < 0.005 * drawn, "what it drew is its heat and what it gave the water");
        }
    }
}
