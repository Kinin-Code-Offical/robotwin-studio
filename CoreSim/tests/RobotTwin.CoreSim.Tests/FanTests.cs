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
    /// [cf-aktuator] A cased fan (Analog/Devices/Fan.cs, Sandbox/WorldPhysics.Fans.cs): a 40 × 10 mm 5 V fan (6000 rpm,
    /// 0.10 A, 10.2 m³/h) on the floor, blowing up at a 10 Ω 2 W resistor 30 mm over it. It spins and draws as its datasheet
    /// says for the voltage it gets, blows its airflow scaled by its speed, and its jet cools the resistor as a draught of the
    /// same speed does; on one cell, under its starting voltage, it does not start. What it draws is its heat and the air's.
    /// </summary>
    public class FanTests
    {
        private readonly ITestOutputHelper _out;

        public FanTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private sealed record Outcome(double Rise, double Air, double Rpm, double Airflow, double Thrust, double Volts, double Amps, double Unaccounted, double Drawn);

        private Outcome Run(string? fanCells, double wind, double seconds)
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            w.Environment.WindX = wind;
            var res = w.AddComponent(Lib, "res-10R-2W", new WorldPose { Z = 0.04 });
            res.MassKg = 0.002;
            res.IsStatic = true;
            var cells = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = 0.3 });
            w.Connect(new CableEnd { ObjectId = cells.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = cells.Id, Pin = "-" }, new CableEnd { ObjectId = res.Id, Pin = "B" }, 22);
            WorldObject? fan = null;
            if (fanCells != null)
            {
                fan = w.AddComponent(Lib, "fan-4010-5v", new WorldPose { Z = 0.005 });
                fan.IsStatic = true;
                var pack = w.AddComponent(Lib, fanCells, new WorldPose { X = -0.3 });
                w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "+" }, new CableEnd { ObjectId = fan.Id, Pin = "+" }, 22);
                w.Connect(new CableEnd { ObjectId = pack.Id, Pin = "-" }, new CableEnd { ObjectId = fan.Id, Pin = "-" }, 22);
            }

            var geo = new ApproximateGeometry(w, Lib);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, geo.GeometryOf, wc);
            p.EnergyBalance();
            var device = wc.Compiled.DevicesOf(wc.ComponentRef(res.Id)!).OfType<Resistor>().Single();
            Fan? fd = fan != null ? wc.Compiled.DevicesOf(wc.ComponentRef(fan.Id)!).OfType<Fan>().Single() : null;
            double drawn = 0;
            for (int i = 0; i < (int)(seconds * 1000); i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
                if (fd != null) drawn += fd.Voltage * fd.Current * 1e-3;
            }

            var lines = p.EnergyBalance();
            // the accounts the fan's power goes through (the cells' own chemical store is theirs, the same with no fan)
            double unaccounted = lines.Where(l => l.Account is EnergyAccount.Electrical or EnergyAccount.Thermal).Sum(l => Math.Abs(l.Unaccounted));
            var fr = fan != null ? p.FanReadout(fan.Id) : null;
            return new Outcome(device.Thermal!.TemperatureC - 25, p.AirSpeedOver(res.Id), fr?.Rpm ?? 0, fr?.Airflow ?? 0, fr?.Thrust ?? 0, fd?.Voltage ?? 0, fd?.Current ?? 0, unaccounted, drawn);
        }

        [Fact]
        public void AFanSpinsAndDrawsAsItsDatasheetSaysForItsVoltage()
        {
            var on = Run("bat-4aa", 0, 5);
            double ratio = on.Volts / 5;
            _out.WriteLine($"on 4×AA: {on.Volts:F3} V, {on.Amps * 1000:F1} mA, {on.Rpm:F0} rpm, {on.Airflow:F2} m³/h, thrust {on.Thrust * 1000:F2} mN ({on.Thrust * 1000 / 9.81:F2} gf)");
            Assert.InRange(on.Rpm / (6000 * ratio), 0.99, 1.01);
            Assert.InRange(on.Amps / (0.1 * ratio), 0.99, 1.01);
            Assert.InRange(on.Airflow / (10.2 * ratio), 0.98, 1.02);   // the flow follows the speed (Q ∝ ω)
            var under = Run("bat-aa", 0, 3);
            _out.WriteLine($"on one AA: {under.Volts:F3} V, {under.Amps * 1000:F1} mA, {under.Rpm:F0} rpm (starts at 2.25 V)");
            Assert.True(under.Rpm < 1, "under its starting voltage it does not start");
        }

        [Fact]
        public void AFansJetCoolsAResistorAsADraughtOfItsSpeedDoes()
        {
            const double seconds = 60;
            var blown = Run("bat-4aa", 0, seconds);
            var still = Run(null, 0, seconds);
            var draught = Run(null, blown.Air, seconds);
            double area = Math.PI / 4 * Math.Pow(0.95 * 0.040, 2) * 0.84, vi = blown.Airflow / 3600 / area;
            _out.WriteLine($"fan {blown.Rpm:F0} rpm, {blown.Airflow:F2} m³/h, v_i {vi:F2} m/s; air over the resistor {blown.Air:F2} m/s");
            _out.WriteLine($"after {seconds} s the resistor is {blown.Rise:F2} K over the room in the fan's jet, {still.Rise:F2} K in still air, {draught.Rise:F2} K in a {blown.Air:F2} m/s draught");
            _out.WriteLine($"the fan drew {blown.Drawn:F3} J; the books are short {blown.Unaccounted * 1000:F2} mJ");
            Assert.InRange(blown.Air, vi, 2 * vi);
            Assert.True(blown.Rise < 0.9 * still.Rise, "the fan cools the resistor");
            Assert.InRange(blown.Rise, 0.97 * draught.Rise, 1.03 * draught.Rise);
            Assert.True(blown.Unaccounted < 0.002 * blown.Drawn, "what it draws is its heat and the air's");
        }
    }
}
