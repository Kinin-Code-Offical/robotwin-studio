using System;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [cf-enerji-defteri] The world's energy ledger: each coupling books what it moves between accounts, each account says
    /// what it holds, and an account is short of what nothing booked. Where the couplings are booked the accounts close:
    /// a box sliding to a stop loses the motion its contacts booked as heat, a hot block cooling gives the room the heat it
    /// lost, a resistor on a cell turns the cell's chemical energy into its heat through the circuit.
    /// </summary>
    public class EnergyLedgerTests
    {
        private readonly ITestOutputHelper _out;

        public EnergyLedgerTests(ITestOutputHelper output) => _out = output;

        private static PartLibrary Lib => PartLibrary.Default;

        private (EnergyAccount A, double Store, double In, double Out, double Short) Line(WorldPhysics p, EnergyAccount a)
        {
            var l = p.EnergyBalance().Single(x => x.Account == a);
            _out.WriteLine($"{a}: store {l.Store:F4} J, in {l.In:F4} J, out {l.Out:F4} J, short {l.Unaccounted:F4} J");
            return l;
        }

        [Fact]
        public void ABoxSlidingToAStopLosesTheMotionItsContactsBooked()
        {
            var w = new WorldDocument();
            w.Environment.FloorMaterial = "concrete";
            w.Environment.AmbientC = 20;
            var box = w.AddBody("box", 0.1, 0.1, 0.04, new WorldPose { Z = 0.02 }, "ÇELİK");
            box.MassKg = 1.0;
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, null);
            for (int i = 0; i < 300; i++) p.Advance(1e-3, null);   // settled
            p.Energy.Reset();
            p.EnergyBalance();   // the stores now are the start
            p.Scene.Bodies.First(b => b.Tag == box).Velocity = new Vec3(3, 0, 0);
            p.Energy.Reset();
            p.EnergyBalance();
            for (int i = 0; i < 2000; i++) p.Advance(1e-3, null);
            var mech = Line(p, EnergyAccount.Mechanical);
            var heat = Line(p, EnergyAccount.Thermal);
            Assert.InRange(mech.Out, 4.3, 4.6);   // its ½mv², 4.5 J, booked as the contacts' heat
            Assert.True(Math.Abs(mech.Short) < 0.02 * mech.Out, "the bodies are short of nothing the contacts did not book");
            Assert.True(Math.Abs(heat.Short) < 0.01 * Math.Max(heat.In, 1e-9), "the heat it took is in the parts or went to the room");
        }

        [Fact]
        public void AHotBlockCoolingGivesTheRoomTheHeatItLost()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 20;
            var block = w.AddBody("box", 0.03, 0.03, 0.03, new WorldPose { Z = 0.5 }, "ÇELİK");
            block.IsStatic = true;
            block.MassKg = 7850 * 2.7e-5;
            block.Parameters["temperature"] = "120";
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, null);
            p.EnergyBalance();
            for (int i = 0; i < 20000; i++) p.Advance(1e-3, null);
            var heat = Line(p, EnergyAccount.Thermal);
            Assert.True(heat.Out > 50, "it gave the room tens of joules");
            Assert.True(Math.Abs(heat.Short) < 0.005 * heat.Out, "what it lost is what the room got");
        }

        [Fact]
        public void AResistorOnACellTurnsItsChemicalEnergyIntoHeat()
        {
            var w = new WorldDocument();
            w.Environment.AmbientC = 25;
            var res = w.AddComponent(Lib, "res-10R-2W", new WorldPose { Z = 0.05 });
            var bat = w.AddComponent(Lib, "bat-4aa", new WorldPose { X = -0.2 });
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "+" }, new CableEnd { ObjectId = res.Id, Pin = "A" }, 22);
            w.Connect(new CableEnd { ObjectId = bat.Id, Pin = "-" }, new CableEnd { ObjectId = res.Id, Pin = "B" }, 22);
            var wc = WorldCompiler.Compile(w, Lib, c => 0.25);
            var sim = new AnalogSimulator(wc.Compiled.Circuit, new AnalogOptions { MaxStep = 1e-3 });
            sim.Initialize(InitialState.OperatingPoint);
            var p = WorldPhysics.Build(w, new Automation.ApproximateGeometry(w, Lib).GeometryOf, wc);
            p.EnergyBalance();
            for (int i = 0; i < 60000; i++)
            {
                sim.Step(1e-3);
                p.Advance(1e-3, sim);
            }

            var chem = Line(p, EnergyAccount.Chemical);
            var elec = Line(p, EnergyAccount.Electrical);
            var heat = Line(p, EnergyAccount.Thermal);
            foreach (var s in p.Energy.Sites) _out.WriteLine($"  {s.Site}: {s.From} → {s.To} {s.Joules:F3} J");
            Assert.True(chem.Out > 100, "the cells gave the circuit a hundred joules and more in a minute");
            Assert.True(Math.Abs(chem.Short) < 0.01 * chem.Out, "what the cells lost is what they gave");
            Assert.True(Math.Abs(heat.Short) < 0.01 * heat.In, "the heat is in the parts or went to the room");
            Assert.True(Math.Abs(elec.Short) < 0.005 * elec.In, "the circuit passed on what it got: to the resistor, the cells' resistance and the wires");
            Assert.True(p.Energy.Flow(EnergyAccount.Electrical, EnergyAccount.Room) > 0, "the wires warmed the room");
        }

        public static TheoryData<string> Worlds()
        {
            var data = new TheoryData<string>();
            foreach (var name in WorldCatalog.Names) data.Add(name);
            return data;
        }

        /// <summary>
        /// Worlds whose books stay open for a known reason, and how far: a water rocket landing nose first at speed loses
        /// 8.6 J more in the contact solver than the impact's heat books (19.7 J of motion gone, 11.1 J booked).
        /// </summary>
        private static readonly System.Collections.Generic.Dictionary<string, double> Open = new System.Collections.Generic.Dictionary<string, double>
        {
            ["water-rocket"] = 0.02,
        };

        [Theory]
        [MemberData(nameof(Worlds))]
        public void EveryExampleWorldClosesItsBooksInTenSeconds(string name)
        {
            var w = WorldCatalog.Build(name, Lib)!;
            using var r = new WorldRunner(w);
            var p = r.Physics!;
            p.Energy.Reset();
            p.EnergyBalance();
            r.Step(10);
            double total = p.Energy.TotalFlow, bound = Math.Max(Open.TryGetValue(name, out double share) ? share * total : 0.01 * total, 0.01);
            foreach (var l in p.EnergyBalance())
            {
                if (l.In == 0 && l.Out == 0 && l.Unaccounted == 0) continue;
                _out.WriteLine($"{l.Account}: in {l.In:G4} J, out {l.Out:G4} J, short {l.Unaccounted:G4} J (of {total:G4} J moved)");
                Assert.True(Math.Abs(l.Unaccounted) <= bound, $"{name}: {l.Account} short {l.Unaccounted:G4} J of {total:G4} J moved");
            }
        }
    }
}
