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
            Assert.Equal(0, other);   // no carton lost on the floor
            Assert.InRange(bin, 5, 7);   // a carton every 5 s, every second one sorted out
            Assert.InRange(pallet, 4, 6);
            Assert.True(bin + pallet + belt >= 11);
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
