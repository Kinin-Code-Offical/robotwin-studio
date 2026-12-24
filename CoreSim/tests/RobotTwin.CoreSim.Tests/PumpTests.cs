using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cf-aktuator] A 12 V liquid pump (240 L/h free, 3 m shut-off; Sandbox/WorldPhysics.Pumps.cs) on the floor of a tank of
    /// water, its hose's end outside the tank. Switched on it lifts the water there at the flow its curve gives for that
    /// lift, H₀ − (H₀/Q₀²)·Q² = Δz + v²/2g, and what leaves the tank is what it gives out; with the hose's end over its
    /// shut-off head, or in an empty tank, it gives nothing. What it draws is its heat and what it gave the water.
    /// </summary>
    public class PumpTests
    {
        private readonly ITestOutputHelper _out;

        public PumpTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private const double L = 0.12, W = 0.08, H = 0.15, T = 0.01;

        private sealed record Outcome(double Flow, double Head, double Delivered, double Left, double Surface, double Amps, double Speed, double Hydraulic, double Unaccounted, double Drawn);

        private Outcome Run(double hoseZ, bool water, double onFor)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            void Wall(double x, double y, double sx, double sy)
            {
                var b = w.AddBody("box", sx, sy, H, new WorldPose { X = x, Y = y }, "AHŞAP");
                b.IsStatic = true;
            }

            Wall(-T / 2, W / 2, T, W + 2 * T);
            Wall(L + T / 2, W / 2, T, W + 2 * T);
            Wall(L / 2, -T / 2, L, T);
            Wall(L / 2, W + T / 2, L, T);
            var pump = w.AddComponent(Lib, "pump-12v-240lh", new WorldPose { X = 0.022, Y = W / 2 });
            pump.IsStatic = true;
            pump.Parameters["hose.x"] = "0.3";
            pump.Parameters["hose.y"] = (W / 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            pump.Parameters["hose.z"] = hoseZ.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (water)
            {
                var wb = w.AddBody("box", L - 0.046, W - 0.001, 0.08, new WorldPose { X = 0.045 + (L - 0.046) / 2, Y = W / 2, Z = 0.0005 }, "PLA");
                wb.Parameters["liquid"] = "water";
                wb.MassKg = 998.2 * (L - 0.046) * (W - 0.001) * 0.08;
            }

            var psu = w.AddComponent(Lib, "psu-12v", new WorldPose { X = -0.3 });
            var sw = w.AddComponent(Lib, "toggle-spst", new WorldPose { X = -0.3, Y = 0.15 });
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = sw.Id, Pin = "A" }, 20);
            w.Connect(new CableEnd { ObjectId = sw.Id, Pin = "B" }, new CableEnd { ObjectId = pump.Id, Pin = "+" }, 20);
            w.Connect(new CableEnd { ObjectId = pump.Id, Pin = "-" }, new CableEnd { ObjectId = psu.Id, Pin = "-" }, 20);

            var geo = new ApproximateGeometry(w, Lib);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            var dev = wc.Compiled.DevicesOf(wc.ComponentRef(pump.Id)!).OfType<Pump>().Single();
            const double settle = 0.4;
            for (int i = 0; i < (int)(settle * 1000); i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            p.EnergyBalance();   // the books from here
            p.SetSwitch(sw.Id, true);
            double drawn = 0, hydraulic = 0;
            for (int i = 0; i < (int)(onFor * 1000); i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
                drawn += dev.Voltage * dev.Current * 1e-3;
                hydraulic += dev.HydraulicPower * 1e-3;
            }

            var r = p.PumpReadout(pump.Id)!.Value;
            var told = MachineQuantities.Of(p, w).Where(q => q.Object.Id == pump.Id).ToDictionary(q => q.Key, q => q.Read());   // [makine-okuma] what the API reads
            Assert.Equal((r.Flow, r.Head, r.Delivered), (told["q"], told["head"], told["given"]));
            double left = 0, surface = double.NaN;
            if (water)
            {
                var liquid = p.Liquids.Single().Body;
                double cell = liquid.Mass / liquid.RestDensity;
                var inTank = Enumerable.Range(0, liquid.Count).Select(liquid.Position).Where(x => x.X < L).ToList();
                left = inTank.Count * cell * 1000;
                surface = inTank.Count > 0 ? inTank.Average(x => x.Z) * 2 : 0;   // a level layer's top: twice its particles' mean height
            }

            var lines = p.EnergyBalance();
            double unaccounted = lines.Where(l => l.Account is EnergyAccount.Electrical or EnergyAccount.Thermal).Sum(l => Math.Abs(l.Unaccounted));
            return new Outcome(r.Flow, r.Head, r.Delivered, left, surface, Math.Abs(dev.Current), dev.SpeedRatio, hydraulic, unaccounted, drawn);
        }

        [Fact]
        public void APumpLiftsWaterToItsHoseAsItsCurveSays()
        {
            const double hoseZ = 0.5, on = 1.0;
            var run = Run(hoseZ, true, on);
            // its curve at its speed (the supply's 12 V less the wires') and the head it worked against, v²/2g in it:
            // Q = √((H₀·s² − H)/H₀)·Q₀
            double q0 = 240 / 1000.0 / 3600, h0 = 3, s = run.Speed, q = Math.Sqrt(Math.Max(0, h0 * s * s - run.Head) / h0) * q0 * 60000;
            _out.WriteLine($"hose at {hoseZ} m: {run.Flow:F3} L/min against {run.Head:F3} m (the curve there at {s:F4} of its speed {q:F3} L/min), {run.Delivered * 1000:F1} mL given out in {on} s, {run.Left * 1000:F1} mL left in the tank; {run.Amps * 1000:F0} mA");
            _out.WriteLine($"surface in the tank {run.Surface * 1000:F1} mm; the pump drew {run.Drawn:F3} J, gave the water {run.Hydraulic:F4} J; the books are short {run.Unaccounted * 1000:F2} mJ");
            {
                double given = run.Flow / 60 * on;   // [d21-1b] litres its flow gives in the time
                ValidationRecord.Cells("hyd.pump-curve",
                    ValidationRecord.Text("{0} m'de, devir oranı {1}: {2} L/dk; {3} mL", "{2} L/min at {0} m, {1} of its speed; {3} mL", ValidationRecord.Num(run.Head, "0.000"), ValidationRecord.Num(s, "0.000"), ValidationRecord.Num(q, "0.000"), ValidationRecord.Num(given * 1000, "0.0")),
                    ValidationRecord.Text("{0} L/dk; {1} mL", "{0} L/min; {1} mL", ValidationRecord.Num(run.Flow, "0.000"), ValidationRecord.Num(run.Delivered * 1000, "0.0")),
                    ValidationRecord.Text("{0}", "{0}", ValidationRecord.Num(run.Flow - q, "+0.000")),
                    ValidationRecord.Text("{0} %; {1} %", "{0} %; {1} %", ValidationRecord.Num((run.Flow / q - 1) * 100, "+0.0"), ValidationRecord.Num((run.Delivered / given - 1) * 100, "+0.0")));
            }

            Assert.InRange(run.Flow / q, 0.999, 1.001);   // on its curve
            Assert.InRange(run.Head, hoseZ - 0.08, hoseZ);   // the lift from the tank's surface (40–60 mm up) to the hose's end
            Assert.InRange(run.Delivered / (run.Flow / 60 * on), 0.85, 1.05);   // what it gave out is what its flow says (whole layers)
            Assert.InRange(run.Amps, 0.39, 0.41);
            Assert.True(run.Unaccounted < 0.005 * run.Drawn, "what it draws is its heat and what it gave the water");
        }

        [Fact]
        public void OverItsShutOffHeadOrDryItGivesNothing()
        {
            var high = Run(3.2, true, 0.3);
            var dry = Run(0.5, false, 0.3);
            _out.WriteLine($"hose at 3.2 m: {high.Flow:F3} L/min, {high.Delivered * 1000:F1} mL; dry: {dry.Flow:F3} L/min, drawing {dry.Amps * 1000:F0} mA");
            Assert.Equal(0, high.Delivered);
            Assert.Equal(0, dry.Delivered);
            Assert.True(dry.Amps > 0.39, "dry, it turns and draws");
        }
    }
}
