using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [d9-8] A single-acting cylinder on a 3/2 valve (the spring returns it; its rod end breathes the room) and a
    /// rack-and-pinion rotary actuator (the cylinder's air turning a table), driven from a Modbus output as a PLC would.
    /// </summary>
    public class PneumaticVariantTests
    {
        private readonly ITestOutputHelper _out;

        public PneumaticVariantTests(ITestOutputHelper output) => _out = output;

        private static (WorldDocument World, WorldObject Part) Rig(string preset, double? wallAt = null)
        {
            var w = new WorldDocument();
            var cy = w.AddComponent(PartLibrary.Default, preset, new WorldPose { Z = 0.05 });
            cy.IsStatic = true;
            var io = w.AddComponent(PartLibrary.Default, "modbus-io-8di8do", new WorldPose { X = -0.4, Y = 0.3 });
            io.Parameters["port"] = "0";
            w.Connect(new CableEnd { ObjectId = io.Id, Pin = "DO1" }, new CableEnd { ObjectId = cy.Id, Pin = "SOL" });
            w.Connect(new CableEnd { ObjectId = io.Id, Pin = "GND" }, new CableEnd { ObjectId = cy.Id, Pin = "GND" });
            w.Connect(new CableEnd { ObjectId = cy.Id, Pin = "EXT" }, new CableEnd { ObjectId = io.Id, Pin = "DI1" });
            w.Connect(new CableEnd { ObjectId = cy.Id, Pin = "RET" }, new CableEnd { ObjectId = io.Id, Pin = "DI2" });
            if (wallAt is { } at)
            {
                var g = CellGeometry.For(cy)!;
                var wall = w.AddBody("box", 0.1, 0.2, 0.2, new WorldPose { X = g.Max.X + 0.02 + at + 0.05, Z = 0 }, "steel");
                wall.IsStatic = true;
            }

            return (w, cy);
        }

        private static double Until(WorldRunner r, Func<bool> done, double limit)
        {
            double start = r.Time;
            while (!done() && r.Time - start < limit) r.Step(0.001);
            return r.Time - start;
        }

        private static void Coil(WorldRunner r, bool on)
        {
            var io = r.Physics!.ModbusDevices.Single().Image;
            lock (io.Gate) io.Coils[0] = on;
        }

        [Fact]
        public void ASingleActingCylinderGoesOutOnAirAndBackOnItsSpring()
        {
            var (world, part) = Rig("cylinder-single-20x50");
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false });
            var cy = r.Physics!.CylinderOf(part.Id)!;
            Assert.True(cy.SingleActing);
            r.Step(0.05);
            Assert.True(cy.Retracted);
            double before = cy.AirUsed;
            Coil(r, true);
            double outTime = Until(r, () => cy.Extended, 2);
            r.Step(0.3);
            double gaugeA = (cy.PressureA - 101325) / 1e5, gaugeB = (cy.PressureB - 101325) / 1e5;
            double used = cy.AirUsed - before;
            // the spring at full stroke: 12 % of 6 bar on Ø20 (188.5 N), 22.6 N; the air's net push is the rest
            _out.WriteLine($"ileri {outTime * 1000:0} ms; uçta A {gaugeA:0.00} bar, B {gaugeB:0.000} bar, yay {cy.SpringForce:0.0} N, net {cy.Force:0.0} N; hava {used:0.000} NL");
            // no back pressure on a breathing rod end: an unloaded Ø20 rod is out in some 15 ms (a double-acting one's exhaust holds it back)
            Assert.InRange(outTime, 0.005, 0.6);
            Assert.InRange(gaugeA, 5.9, 6.01);
            Assert.InRange(gaugeB, -0.02, 0.02);   // the rod end only breathes: no air from the supply goes there
            Assert.InRange(cy.SpringForce, 22, 23.2);
            // the cap end alone, 0.016 L × 6 bar and its dead volume: about half a double-acting stroke's air
            Assert.InRange(used, 0.05, 0.15);

            Coil(r, false);
            double backTime = Until(r, () => cy.Retracted, 3);
            _out.WriteLine($"geri {backTime * 1000:0} ms (yayla)");
            Assert.InRange(backTime, 0.03, 1.5);
            Assert.True(cy.Retracted);
        }

        [Fact]
        public void TheSpringTakesItsShareOfTheForceAgainstAWall()
        {
            var (world, part) = Rig("cylinder-single-20x50", wallAt: 0.03);
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false });
            var cy = r.Physics!.CylinderOf(part.Id)!;
            Coil(r, true);
            r.Step(1.0);
            double ideal = 6e5 * Math.PI / 4 * 0.02 * 0.02;   // 188.5 N of air on the piston
            double spring = cy.SpringForce;
            _out.WriteLine($"duvarda: konum {cy.Position * 1000:0.0} mm, net kuvvet {cy.Force:0.0} N = {ideal:0.0} N hava − {spring:0.0} N yay");
            Assert.InRange(cy.Position, 0.026, 0.032);
            Assert.InRange(cy.Force, ideal - spring - 3, ideal - spring + 1);
        }

        [Fact]
        public void ARotaryActuatorTurnsItsTableThroughItsAngleAndBack()
        {
            var (world, part) = Rig("rotary-actuator-90");
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false });
            var cy = r.Physics!.CylinderOf(part.Id)!;
            Assert.True(cy.Rotary);
            r.Step(0.05);
            Assert.True(cy.Retracted);
            Coil(r, true);
            double outTime = Until(r, () => cy.Extended, 2);
            r.Step(0.3);
            double angle = cy.TableAngle * 180 / Math.PI;
            // the torque the air gives at the end stop: 6 bar on Ø32 (482.5 N) on an 8 mm pinion, 3.86 N·m
            double torque = cy.Force * 0.008;
            _out.WriteLine($"90°: {outTime * 1000:0} ms, açı {angle:0.0}°, tork {torque:0.00} N·m");
            Assert.InRange(outTime, 0.02, 0.6);
            Assert.InRange(angle, 88.5, 90.5);
            Assert.InRange(torque, 3.7, 3.9);
            Coil(r, false);
            double backTime = Until(r, () => cy.Retracted, 2);
            Assert.InRange(backTime, 0.02, 0.6);
            r.Step(0.2);
            Assert.InRange(cy.TableAngle * 180 / Math.PI, -0.5, 0.5);
        }
    }
}
