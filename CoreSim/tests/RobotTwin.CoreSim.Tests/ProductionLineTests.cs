using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d9-11] The production line: a PLC's sorting station puts every second carton through the guides' reject gate into the
    /// bin, the arm stacks the rest on the pallet, and the emergency stop through the safety relay stops the belt and the arm
    /// until a reset. Headless the cell's parts are the bodies the app collides (the pallet holds the stack: before, the
    /// cartons fell through its 30 mm stand-in onto the floor).
    /// </summary>
    public class ProductionLineTests
    {
        private readonly ITestOutputHelper _out;

        public ProductionLineTests(ITestOutputHelper output) => _out = output;

        private static (int Bin, int Pallet, int Belt, int Elsewhere) Where(WorldRunner r, HashSet<string> before)
        {
            int bin = 0, pallet = 0, belt = 0, other = 0;
            foreach (var b in r.Physics!.Scene.Bodies.Where(b => !before.Contains(b.Id) && b.Id.Contains(":box")))
            {
                var p = b.Position;
                if (p.Y < -0.15 && p.Y > -0.67 && p.X > 2.1 && p.X < 2.8 && p.Z > 0.2) bin++;
                else if (p.Y < -0.25 && p.X > -0.45 && p.X < 0.45 && p.Z > 0.15) pallet++;
                else if (Math.Abs(p.Y) < 0.2 && p.Z > 0.55) belt++;
                else other++;
            }

            return (bin, pallet, belt, other);
        }

        [Fact]
        public void EverySecondCartonGoesToTheBinAndTheRestOntoThePallet()
        {
            using var r = new WorldRunner(FactoryCell.Line(), new RunnerOptions { Firmware = false });
            var before = new HashSet<string>(r.Physics!.Scene.Bodies.Select(b => b.Id));
            r.Step(62);
            var (bin, pallet, belt, other) = Where(r, before);
            var plc = r.Physics.PlcOf(r.World.Objects.First(o => o.Name == "PLC").Id)!;
            _out.WriteLine($"62 s: kasada {bin}, palette {pallet}, bantta {belt}, başka yerde {other}");
            _out.WriteLine($"çevrimler: {string.Join(" ", plc.Cycles.Select(c => c.ToString("0.00")))} s · adımlar: {string.Join(" ", plc.Steps.Select(s => $"{s.Key}: {s.Value.Seconds:0.00} s/{s.Value.Visits}"))}");
            Assert.Equal(0, other);   // no carton lost on the floor
            Assert.InRange(bin, 5, 7);   // a carton every 5 s, every second one sorted out
            Assert.InRange(pallet, 4, 6);
            Assert.True(bin + pallet + belt >= 11);
            // [hat-adim] the station's steps: every second carton is a cycle, 1.25 s on its way to the gate and 0.9 s of the pusher in it
            Assert.All(plc.Cycles.Skip(1), c => Assert.InRange(c, 9.5, 10.5));
            Assert.InRange(plc.Steps[1].Seconds / plc.Steps[1].Visits, 1.24, 1.27);
            Assert.InRange(plc.Steps[2].Seconds / plc.Steps[2].Visits, 0.89, 0.92);
        }

        /// <summary>[hat-kablo] Six wires lay over the belt, 1–33 mm above it: every carton dragged them, and at 13.5 s one had pulled a plug out of its socket.</summary>
        [Theory]
        [InlineData("production-line")]
        [InlineData("factory-cell")]
        public void NoWireLiesInTheCartonsWay(string name)
        {
            using var r = new WorldRunner(WorldCatalog.Build(name, Design.PartLibrary.Default)!, new RunnerOptions { Firmware = false, CableRopes = true });
            var ph = r.Physics!;
            var before = new HashSet<string>(ph.Scene.Bodies.Select(b => b.Id));
            string? InTheWay()
            {
                foreach (var c in r.World.Cables)
                    foreach (var q in ph.CablePoints(c.Id) ?? Array.Empty<Mechanics.Vec3>())
                    {
                        if (q.X > 0.5 && q.X < 3.2 && Math.Abs(q.Y) < 0.15 && q.Z > FactoryCell.ConveyorHeight - 0.02 && q.Z < FactoryCell.ConveyorHeight + 0.15) return $"{c.Id} over the belt at {q}";
                        foreach (var b in ph.Scene.Bodies)
                        {
                            if (before.Contains(b.Id) || !b.Id.Contains(":box")) continue;
                            var l = b.Orientation.Conjugate.Rotate(q - b.Position);
                            if (Math.Max(Math.Abs(l.X), Math.Max(Math.Abs(l.Y), Math.Abs(l.Z))) < 0.055 && b.Position.X > 0.5 && b.Position.Z > 0.55) return $"{c.Id} on a carton at {b.Position}";
                        }
                    }

                return null;
            }

            Assert.NotEmpty(r.World.Cables);
            Assert.All(r.World.Cables, c => Assert.NotNull(ph.CablePoints(c.Id)));
            Assert.Empty(ph.BlockedCables);
            for (int i = 0; i <= 15; i++)
            {
                Assert.Null(InTheWay());
                r.Step(1);
            }

            Assert.All(r.World.Cables, c => Assert.False(ph.CableBroken(c.Id), c.Id));
        }

        [Fact]
        public void TheEmergencyStopHaltsTheBeltAndTheArmUntilAReset()
        {
            using var r = new WorldRunner(FactoryCell.Line(), new RunnerOptions { Firmware = false });
            var ph = r.Physics!;
            string stop = r.World.Objects.First(o => o.Name == "Acil durdurma").Id, reset = r.World.Objects.First(o => o.Name == "Reset").Id;
            var conveyor = ph.Conveyors.First();
            r.Step(8);
            Assert.True(conveyor.Running);
            ph.SetSwitch(stop, false);   // pressed
            r.Step(0.5);
            Assert.False(conveyor.Running);
            Assert.Contains(ph.Arms, a => a.Controller.State == Robotics.ArmState.SafetyStop);
            ph.SetSwitch(stop, true);   // twisted to release: nothing starts by itself
            r.Step(1);
            Assert.False(conveyor.Running);
            ph.SetSwitch(reset, true);
            r.Step(0.2);
            ph.SetSwitch(reset, false);
            r.Step(0.5);
            Assert.True(conveyor.Running);
            Assert.DoesNotContain(ph.Arms, a => a.Controller.State == Robotics.ArmState.SafetyStop);
        }
    }
}
