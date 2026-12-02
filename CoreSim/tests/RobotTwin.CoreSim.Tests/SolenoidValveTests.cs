using System;
using System.Collections.Generic;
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
    /// [cf-aktuator] A 12 V normally closed solenoid valve (Sandbox/WorldPhysics.Valves.cs) in the slot at the foot of a water
    /// tank's wall, its coil on a 12 V supply through a switch. Shut, it holds the water as the wall does; switched on, its
    /// coil draws its 0.25 A (a little less as it warms) and pulls in, and the tank drains through the slot as through an
    /// orifice (√h falling straight in time, the discharge coefficient the particles give a sharp-edged slot). On 5 V, under
    /// its 70 % pull-in, it stays shut.
    /// </summary>
    public class SolenoidValveTests
    {
        private readonly ITestOutputHelper _out;

        public SolenoidValveTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private const double L = 0.12, W = 0.025, H = 0.15, T = 0.01, Slot = 0.03, H0 = 0.09;

        private sealed record Run(List<(double Time, double Inside, double Outside)> Samples, double Amps, bool Open, double Total);

        private Run Drain(string supply, double switchAt, double seconds)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            WorldObject Wall(double x, double y, double z, double sx, double sy, double sz)
            {
                var b = w.AddBody("box", sx, sy, sz, new WorldPose { X = x, Y = y, Z = z }, "AHŞAP");
                b.IsStatic = true;
                return b;
            }

            Wall(-T / 2, W / 2, 0, T, W + 2 * T, H);   // the back wall
            Wall(L + T / 2, W / 2, Slot, T, W + 2 * T, H - Slot);   // the front wall over the slot
            Wall((L + 0.15 - T) / 2, -T / 2, 0, L + 0.15 + T, T, H);   // the side walls, on past the slot
            Wall((L + 0.15 - T) / 2, W + T / 2, 0, L + 0.15 + T, T, H);
            var valve = w.AddComponent(Lib, "solenoid-valve-12v", new WorldPose { X = L + 0.0175, Y = W / 2 });   // fills the slot: 35 × 25 × 30 mm
            valve.IsStatic = true;
            var water = w.AddBody("box", L - 0.001, W - 0.001, H0, new WorldPose { X = L / 2, Y = W / 2, Z = 0.0005 }, "PLA");
            water.Parameters["liquid"] = "water";
            water.MassKg = 998.2 * (L - 0.001) * (W - 0.001) * H0;
            var psu = w.AddComponent(Lib, supply, new WorldPose { X = -0.2 });
            var sw = w.AddComponent(Lib, "toggle-spst", new WorldPose { X = -0.2, Y = 0.1 });
            w.Connect(new CableEnd { ObjectId = psu.Id, Pin = "+" }, new CableEnd { ObjectId = sw.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = sw.Id, Pin = "B" }, new CableEnd { ObjectId = valve.Id, Pin = "+" }, 22);
            w.Connect(new CableEnd { ObjectId = valve.Id, Pin = "-" }, new CableEnd { ObjectId = psu.Id, Pin = "-" }, 22);

            var geo = new ApproximateGeometry(w, Lib);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            var coil = wc.Compiled.DevicesOf(wc.ComponentRef(valve.Id)!).OfType<Resistor>().Single();
            var liquid = p.Liquids.Single().Body;
            var samples = new List<(double, double, double)>();
            int total = liquid.Count;
            for (int i = 1; i <= (int)(seconds * 1000); i++)
            {
                if (i == (int)(switchAt * 1000)) p.SetSwitch(sw.Id, true);
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
                if (i % 10 != 0) continue;
                int inside = 0, outside = 0;
                for (int k = 0; k < liquid.Count; k++)
                {
                    double x = liquid.Position(k).X;
                    if (x < L) inside++;
                    else if (x > L + 0.035) outside++;
                }

                samples.Add((i * 1e-3, inside, outside));
            }

            return new Run(samples, Math.Abs(coil.Current), p.ValveOpen(valve.Id) ?? false, total);
        }

        [Fact]
        public void AShutValveHoldsTheTankAndAnOpenOneDrainsItThroughTheSlot()
        {
            const double opensAt = 0.4;
            var run = Drain("psu-12v", opensAt, 1.0);
            var shut = run.Samples.Where(s => s.Time <= opensAt).ToList();
            double leaked = shut.Max(s => s.Outside) / run.Total;
            _out.WriteLine($"{run.Total} particles; shut for {opensAt} s: {leaked * 100:F2} % past the valve; coil {run.Amps * 1000:F0} mA, open {run.Open}");
            Assert.True(leaked < 0.005, "shut, it holds the water");
            Assert.True(run.Open);
            Assert.InRange(run.Amps, 0.22, 0.26);   // 12 V over 48 Ω at 25 °C: 255 mA in a 20 °C room, less as the copper warms

            // drained through the slot as through an orifice: √h falls straight, its slope Cd·A·√(2g)/(2·A_tank)
            double cell = H0 / shut[^1].Inside, area = Slot * W;   // the level a particle makes, the slot's area
            var fit = run.Samples.Where(s => s.Time >= opensAt + 0.08).Select(s => (s.Time, Head: s.Inside * cell - Slot / 2)).Where(s => s.Head > 1.5 * Slot).ToList();
            double mt = fit.Average(s => s.Time), mr = fit.Average(s => Math.Sqrt(s.Head));
            double slope = fit.Sum(s => (s.Time - mt) * (Math.Sqrt(s.Head) - mr)) / fit.Sum(s => (s.Time - mt) * (s.Time - mt));
            double cd = -2 * L * W * slope / (area * Math.Sqrt(2 * 9.81));
            _out.WriteLine($"open: {fit.Count} samples, head {fit[0].Head * 1000:F1} → {fit[^1].Head * 1000:F1} mm, Cd {cd:F3}");
            Assert.True(fit.Count >= 5, "it drains over a while");
            Assert.InRange(cd, 0.45, 0.72);   // a sharp-edged slot's 0.6–0.7, the particles' a little under at this resolution
        }

        [Fact]
        public void UnderItsPullInVoltageItStaysShut()
        {
            var run = Drain("psu-5v", 0.1, 0.5);
            double leaked = run.Samples.Max(s => s.Outside) / run.Total;
            _out.WriteLine($"on 5 V: coil {run.Amps * 1000:F0} mA, open {run.Open}, {leaked * 100:F2} % past the valve");
            Assert.False(run.Open);
            Assert.True(leaked < 0.005);
        }
    }
}
