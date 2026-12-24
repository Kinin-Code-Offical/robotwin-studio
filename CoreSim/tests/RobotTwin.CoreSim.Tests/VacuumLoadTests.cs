using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Robotics;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[vantuz-yuku] The load shown beside a vacuum cup's holding force is the one it lets go at: under it the part stays, over it it goes.</summary>
    public class VacuumLoadTests
    {
        private readonly ITestOutputHelper _out;

        public VacuumLoadTests(ITestOutputHelper output) => _out = output;

        private static WorldBodyGeometry Geometry(WorldObject o) =>
            CellGeometry.For(o) ?? new WorldBodyGeometry { Min = new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), Max = new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), MassKg = o.MassKg ?? 0.1 };

        /// <summary>A plate is picked up and swung sideways: its shear and its tilt come on together.</summary>
        [Theory]
        [InlineData(2, 0.02, 1000)]
        [InlineData(5, 0.02, 2000)]
        [InlineData(6, 0.02, 2000)]
        [InlineData(7, 0.02, 2000)]
        [InlineData(3, 0.12, 2000)]
        public void AHeldPartsLoadIsUnderItsForceAndALostOnesOverIt(double mass, double thick, double speed)
        {
            var w = new WorldDocument();
            var armObj = w.AddComponent(PartLibrary.Default, "arm-rw6-850", new WorldPose());
            armObj.IsStatic = true;
            var toolObj = w.AddComponent(PartLibrary.Default, "vacuum-cup-50", new WorldPose());
            w.Joints.Add(new WorldJoint { Id = "J1", ObjectA = toolObj.Id, ObjectB = armObj.Id, PortB = "flange" });
            CellGeometry.SeatTools(w, armObj);
            var table = w.AddBody("box", 0.4, 0.4, 0.3, new WorldPose { X = 0.6 }, "AHŞAP");
            table.IsStatic = true;
            var plate = w.AddBody("box", 0.16, 0.12, thick, new WorldPose { X = 0.6, Z = 0.3 }, "AHŞAP");
            plate.MassKg = mass;
            string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
            armObj.Parameters["points"] = $"UST = C(600, 0, {F((0.45 + thick) * 1000)}, 180, 0, 0)\nAL = C(600, 0, {F((0.295 + thick) * 1000)}, 180, 0, 0)\nYAN = C(500, 350, {F((0.45 + thick) * 1000)}, 180, 0, 0)";
            armObj.Parameters["program"] = $"MOVEJ UST HIZ=80\nMOVEL AL HIZ=200\nKAVRA\nTUTUSBEKLE 1.5\nBEKLE 0.3\nMOVEL UST HIZ=200\nMOVEL YAN HIZ={F(speed)}\nMOVEL UST HIZ={F(speed)}\nBEKLE 0.3";
            armObj.Parameters["loop"] = "false";
            var p = WorldPhysics.Build(w, Geometry, null);
            var arm = p.ArmOf(armObj.Id)!;
            Assert.True(arm.Controller.Start());
            var tool = arm.Tool!;
            double most = 0, over = 0;
            var lost = new List<string>();
            for (int i = 0; i < 15000 && arm.Controller.State == ArmState.Running; i++)
            {
                p.Advance(1e-3, null);
                if (tool.Grip != null && tool.SealTime > 0.15)
                {
                    most = Math.Max(most, tool.Load);
                    over = Math.Max(over, tool.Load - tool.HoldForce);
                }

                foreach (var m in p.DrainMachineMessages()) if (m.English.Contains("let go")) lost.Add(m.English);
            }

            _out.WriteLine($"{mass} kg, {thick * 1000:0} mm: at most {most:0.0} N of {tool.HoldForce:0.0} N, over by {over:0.0}; {lost.Count} lost");
            foreach (var text in lost)
            {
                var n = Regex.Match(text, @"pulls ([\d.]+) N, the cups hold ([\d.]+) N").Groups.Cast<Group>().Skip(1).Select(g => double.Parse(g.Value, CultureInfo.InvariantCulture)).ToArray();
                _out.WriteLine(text);
                Assert.True(n[0] >= n[1], text);
            }

            Assert.True(most > mass * 9.8);
            Assert.True(over <= 0, $"held with a load {over:0.0} N over its force");
        }
    }
}
