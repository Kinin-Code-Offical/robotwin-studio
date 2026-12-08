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
        /// (Turkish and English names alike, MDF as itself, a name the table does not know as PLA), its structure the structural
        /// table's, its conductivity the eddy-current table's (annealed copper 5.8e7 S/m, 100 % IACS; steel and rubber none
        /// there), and the body the solver moves touches with that surface.
        /// </summary>
        [Fact]
        public void AnObjectsMaterialIsOneRecordEveryTableReads()
        {
            var w = new WorldDocument();
            var cases = new (string Name, string Surface, double Sigma)[]
            {
                ("ÇELİK", "steel", 0), ("BAKIR", "copper", 5.8e7), ("KAUÇUK", "rubber", 0), ("MDF", "mdf", 0),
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

        /// <summary>
        /// [hf-ortak-nesne] A material touches as itself whichever side it is on: an MDF block on a steel floor and a steel
        /// block on an MDF floor slide v₀²/(2·μk·g) from 1 m/s, μk the table's MDF–steel kinetic friction scaled by the floor's
        /// grip (each floor pair so that a rubber tyre grips 0.9, the default). A body of MDF used to touch as wood
        /// (steel–wood μk 0.35 against MDF–steel's 0.43: 113 mm on steel for 91 mm), a floor of it as MDF.
        /// </summary>
        [Fact]
        public void AMaterialTouchesAsItselfOnEitherSide()
        {
            double mu = Mechanics.Materials.Pair("mdf", "steel").KineticFriction;
            double Expected(string floor) => 1.0 / (2 * mu * 0.9 / Mechanics.Materials.Pair("rubber", floor).StaticFriction * 9.81);
            double Slide(string floor, string block)
            {
                var w = new WorldDocument();
                w.Environment.FloorMaterial = floor;
                var o = w.AddBody("box", 0.1, 0.05, 0.015, new WorldPose { Z = 0.0075 }, block);
                o.MassKg = 0.2;
                var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, PartLibrary.Default).GeometryOf, null);
                var body = p.Scene.Bodies.First(b => b.Tag == o);
                for (int i = 0; i < 200; i++) p.Advance(5e-4, null);   // settle
                double x0 = body.Position.X;
                body.Velocity = new Mechanics.Vec3(1, 0, 0);
                for (int i = 0; i < 2000; i++) p.Advance(5e-4, null);
                Assert.True(body.Velocity.Length < 1e-3);
                return body.Position.X - x0;
            }

            double mdfBlock = Slide("ÇELİK", "MDF"), mdfFloor = Slide("MDF", "ÇELİK");
            double onSteel = Expected("steel"), onMdf = Expected("mdf");
            _out.WriteLine($"μk(MDF–steel) {mu:F4}: MDF block on steel {mdfBlock * 1000:F1} mm for {onSteel * 1000:F1} mm, steel block on MDF {mdfFloor * 1000:F1} mm for {onMdf * 1000:F1} mm");
            Assert.InRange(mdfBlock, 0.98 * onSteel, 1.02 * onSteel);
            Assert.InRange(mdfFloor, 0.98 * onMdf, 1.02 * onMdf);
        }

        /// <summary>
        /// [hf-ortak-nesne] An object's state is read from its one owner through its record, never copied: a clamped 300 mm
        /// steel ruler's deformation is its flexible solver's (its tip sagging q·L⁴/(8·E·I) under its own weight), an N42
        /// magnet's magnetisation its source's Br/μ0 along its axis, a part's phase the heat network's, and a resistor's devices
        /// the circuit's own (its current theirs).
        /// </summary>
        [Fact]
        public void AnObjectsStateIsReadFromItsOwner()
        {
            const double L = 0.30, B = 0.025, H = 0.001;
            var lib = PartLibrary.Default;
            var w = new WorldDocument();
            var steel = StructuralMaterial.For("steel");
            var ruler = w.AddBody("box", L, B, H, new WorldPose { Z = 0.5 }, "steel");
            ruler.MassKg = steel.Density * L * B * H;
            ruler.IsStatic = true;   // clamped at its -x end
            ruler.Parameters[WorldPhysics.FlexKey] = "true";
            ruler.Parameters[WorldPhysics.FlexDampingKey] = "0.3";
            var magnet = w.AddBody("cylinder", 0.01, 0.01, 0.005, new WorldPose { X = 0.5 }, "PLA");
            magnet.Parameters[WorldPhysics.MagnetKey] = "N42";
            var block = w.AddBody("box", 0.02, 0.02, 0.02, new WorldPose { X = -0.5 }, "PLA");
            var bat = w.AddComponent(lib, "bat-4aa", new WorldPose { Y = -0.3 });
            var res = w.AddComponent(lib, "resistor", new WorldPose { Y = 0.3 });
            res.Parameters["resistance"] = "10";
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = res.Id, Pin = "B" }, new CableEnd { ObjectId = bat.Id, Pin = "-" }, 22);
            var wc = WorldCompiler.Compile(w, lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, lib).GeometryOf, wc);
            for (int i = 0; i < 3000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var bent = p.ObjectOf(ruler.Id)!.Deformation;
            double sag = steel.Density * B * H * 9.81 * Math.Pow(L, 4) / (8 * steel.E * B * H * H * H / 12);
            double m = p.ObjectOf(magnet.Id)!.Magnetisation, br = Mechanics.Magnetics.Remanence("N42");
            var devices = p.ObjectOf(res.Id)!.Devices;
            var resistor = devices.OfType<Resistor>().Single();
            _out.WriteLine($"ruler: tip {bent!.Value.TipDeflection * 1000:F2} mm for q·L⁴/(8EI) {sag * 1000:F2} mm; magnet: M {m:E4} A/m for Br/μ0 {br / Mechanics.MagneticField.Mu0:E4}; " +
                           $"block: {p.ObjectOf(block.Id)!.Phase}; resistor: {devices.Count} device(s), {resistor.Current * 1000:F1} mA");
            Assert.Equal(p.FlexStateOf(ruler.Id)!.Value.TipDeflection, bent.Value.TipDeflection);
            Assert.InRange(bent.Value.TipDeflection, 0.97 * sag, 1.03 * sag);
            Assert.Null(p.ObjectOf(block.Id)!.Deformation);
            Assert.Equal(br / Mechanics.MagneticField.Mu0, m, 6);
            Assert.Equal(0, p.ObjectOf(block.Id)!.Magnetisation);
            Assert.Equal(p.MaterialStateOf(block.Id), p.ObjectOf(block.Id)!.Phase);
            Assert.Same(wc.Compiled.DevicesOf(wc.ComponentRef(res.Id)!).OfType<Resistor>().Single(), resistor);
            Assert.True(Math.Abs(resistor.Current) > 0.05, "the cell drives the resistor");
            Assert.Empty(p.ObjectOf(block.Id)!.Devices);
        }
    }
}
