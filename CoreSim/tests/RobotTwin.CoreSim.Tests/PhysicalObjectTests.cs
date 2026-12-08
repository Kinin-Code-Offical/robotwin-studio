using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [hf-ortak-nesne] Each world object is one shared record: its identity, body, material and temperature. A cell's
    /// temperature on the circuit side is the record's own (followed, not copied each thermal step).
    /// </summary>
    public class PhysicalObjectTests
    {
        private readonly ITestOutputHelper _out;

        public PhysicalObjectTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void ACellReadsItsPartsTemperatureFromTheSharedRecord()
        {
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { X = -0.2 });
            var res = w.AddComponent(lib, "resistor", new WorldPose { X = 0.2 });
            res.Parameters["resistance"] = "3";
            res.Parameters["power"] = "50";
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = res.Id, Pin = "B" }, new CableEnd { ObjectId = bat.Id, Pin = "-" }, 22);
            var wc = WorldCompiler.Compile(w, lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, lib).GeometryOf, wc);
            var cell = wc.Compiled.DevicesOf(wc.ComponentRef(bat.Id)!).OfType<Battery>().Single();
            var record = p.ObjectOf(bat.Id)!;
            for (int i = 0; i < 5000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            _out.WriteLine($"{record.Name} ({record.Material}): {record.Temperature:F4} °C in its record, {cell.Thermal.TemperatureC:F4} °C on the circuit side, TemperatureOf {p.TemperatureOf(bat.Id):F4} °C");
            Assert.Equal(bat.Id, record.Id);
            Assert.NotNull(record.Body);
            Assert.True(record.Temperature > 25.05, "the cell warmed");
            Assert.Equal(record.Temperature, cell.Thermal.TemperatureC);   // the same value, not a copy
            // a heated part's own model stands on its part's temperature: the record's, read, not copied
            var resistor = wc.Compiled.DevicesOf(wc.ComponentRef(res.Id)!).OfType<Resistor>().Single();
            var model = ThermalState.Of(resistor);
            _out.WriteLine($"resistor: its part {p.ObjectOf(res.Id)!.Temperature:F4} °C, its model's ambient {model?.AmbientOverride:F4} °C, its element {model?.TemperatureC:F4} °C");
            Assert.NotNull(model);
            Assert.Equal(p.ObjectOf(res.Id)!.Temperature, model!.AmbientOverride);
            Assert.Equal(p.PhysicalObjects.Count, p.PhysicalObjects.Select(o => o.Id).Distinct().Count());
        }
    }
}
