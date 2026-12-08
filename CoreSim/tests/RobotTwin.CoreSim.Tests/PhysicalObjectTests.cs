using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Analysis.Fem;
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

        /// <summary>
        /// [hf-ortak-nesne] An object's material is one record every table reads: its contact surface the material table's
        /// (Turkish and English names alike, MDF as wood, a name the table does not know as PLA), its structure the structural
        /// table's, its conductivity the eddy-current table's (annealed copper 5.8e7 S/m, 100 % IACS; steel and rubber none
        /// there), and the body the solver moves touches with that surface.
        /// </summary>
        [Fact]
        public void AnObjectsMaterialIsOneRecordEveryTableReads()
        {
            var w = new WorldDocument();
            var cases = new (string Name, string Surface, double Sigma)[]
            {
                ("ÇELİK", "steel", 0), ("BAKIR", "copper", 5.8e7), ("KAUÇUK", "rubber", 0), ("MDF", "wood", 0),
                ("steel", "steel", 0), ("unobtainium", "pla", 0),
            };
            var ids = cases.Select((c, i) => w.AddBody("box", 0.04, 0.04, 0.04, new WorldPose { X = i * 0.1, Z = 0.02 }, c.Name).Id).ToArray();
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
            for (int i = 0; i < cases.Length; i++)
            {
                var (name, surface, sigma) = cases[i];
                var m = p.ObjectOf(ids[i])!.Material;
                _out.WriteLine($"{name}: surface {m.Surface}, E {m.Structure().E:E3} Pa, ρ {m.Structure().Density} kg/m³, σ {m.Conductivity:E2} S/m, η {m.LossFactor}");
                Assert.Equal(name, m.Name);
                Assert.Equal(surface, m.Surface);
                Assert.Equal(surface, p.ObjectOf(ids[i])!.Body!.Material);
                Assert.Equal(StructuralMaterial.For(name).E, m.Structure().E);
                Assert.Equal(StructuralMaterial.For(name).Density, m.Structure().Density);
                Assert.Equal(StructuralMaterial.LossFactorOf(name), m.LossFactor);
                Assert.Equal(sigma, m.Conductivity);
                Assert.False(ReferenceEquals(m.Structure(), m.Structure()));   // each reader its own copy, as before
            }
        }
    }
}
