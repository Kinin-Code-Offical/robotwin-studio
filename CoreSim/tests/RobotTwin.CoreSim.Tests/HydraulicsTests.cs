using System;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[hydr] A hydraulic cylinder fed by a power unit: pump-limited speeds, the relief valve's force, the closed centre.</summary>
    public class HydraulicsTests
    {
        private readonly ITestOutputHelper _out;

        public HydraulicsTests(ITestOutputHelper output) => _out = output;

        private static (WorldDocument World, WorldObject Cylinder, WorldObject Unit) Rig()
        {
            var w = new WorldDocument();
            var cy = w.AddComponent(PartLibrary.Default, "hydraulic-cylinder-40x200", new WorldPose { Z = 0.05 });
            cy.IsStatic = true;
            var io = w.AddComponent(PartLibrary.Default, "modbus-io-8di8do", new WorldPose { X = -0.5, Y = 0.4 });
            io.Parameters["port"] = "0";
            void Cable(WorldObject a, string pa, WorldObject b, string pb) => w.Connect(new CableEnd { ObjectId = a.Id, Pin = pa }, new CableEnd { ObjectId = b.Id, Pin = pb });
            Cable(io, "DO1", cy, "SOLA");
            Cable(io, "DO2", cy, "SOLB");
            Cable(io, "GND", cy, "GND");
            Cable(cy, "EXT", io, "DI1");
            Cable(cy, "RET", io, "DI2");
            var hpu = w.AddComponent(PartLibrary.Default, "hydraulic-unit-8cc", new WorldPose { X = 0.8 });
            hpu.Name = "HPU1";
            hpu.IsStatic = true;
            cy.Parameters["unit"] = "HPU1";
            Cable(hpu, "GND", io, "GND");
            return (w, cy, hpu);
        }

        private static double Until(WorldRunner r, Func<bool> done, double limit)
        {
            double start = r.Time;
            while (!done() && r.Time - start < limit) r.Step(0.001);
            return r.Time - start;
        }

        [Fact]
        public void ThePumpSetsTheSpeedAndTheReliefValveTheForce()
        {
            var (world, part, unitPart) = Rig();
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false });
            var cy = r.Physics!.HydraulicCylinderOf(part.Id)!;
            var u = r.Physics.HydraulicUnitOf(unitPart.Id)!;
            var io = r.Physics.ModbusDevices.Single().Image;
            Assert.Same(u, cy.Unit);
            r.Step(0.05);

            // 8 cm³ × 1450 rpm × 0.93 = 10.8 L/min; the valve could pass far more, so the pump sets the speed: Q / area
            double q = 8e-6 * 1450 / 60 * 0.93;
            double areaA = Math.PI / 4 * 0.04 * 0.04, areaB = areaA - Math.PI / 4 * 0.022 * 0.022;
            lock (io.Gate) io.Coils[0] = true;
            double outTime = Until(r, () => cy.Extended, 5);
            _out.WriteLine($"out in {outTime:0.000} s (pump-limited {0.198 / (q / areaA):0.000} s), line {u.Pressure / 1e5:0.0} bar while moving");
            Assert.InRange(outTime, 0.9 * 0.198 / (q / areaA), 1.1 * 0.198 / (q / areaA));

            // at the end stop the pump's flow has nowhere to go but over the relief valve: full pressure, full force
            r.Step(0.5);
            _out.WriteLine($"stalled: line {u.Pressure / 1e5:0.0} bar, relief {u.ReliefFlow * 60000:0.0} of {u.PumpFlow * 60000:0.0} L/min, force {cy.Force:0} N, motor {u.MotorWatts:0} W");
            Assert.InRange(u.Pressure, 100e5, 111e5);
            Assert.Equal(u.PumpFlow, u.ReliefFlow, 6);
            Assert.InRange(cy.Force, 0.95 * areaA * 100e5, 1.12 * areaA * 100e5);
            Assert.InRange(cy.PressureA, 100e5, 111e5);
            double warm = u.OilTemperature;
            r.Step(5);
            Assert.True(u.OilTemperature > warm + 0.15, $"the relief valve's power heats the oil ({warm:0.00} → {u.OilTemperature:0.00} °C)");

            // back: the rod end's smaller area makes it faster
            lock (io.Gate)
            {
                io.Coils[0] = false;
                io.Coils[1] = true;
            }

            double backTime = Until(r, () => cy.Retracted, 5);
            _out.WriteLine($"back in {backTime:0.000} s (pump-limited {0.198 / (q / areaB):0.000} s)");
            Assert.InRange(backTime, 0.9 * 0.198 / (q / areaB), 1.1 * 0.198 / (q / areaB));
            Assert.True(backTime < outTime);
        }

        /// <summary>The hydraulic-press template: its PLC strokes the cylinder end to end, out at the pump-limited speed.</summary>
        [Fact]
        public void ThePressTemplatesPlcStrokesTheCylinder()
        {
            var world = WorldExamples.HydraulicPress(PartLibrary.Default);
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false });
            var plc = world.Objects.Single(o => o.Name == "PLC");
            var cyl = r.Physics!.HydraulicCylinderOf(world.Objects.Single(o => o.Name == "Silindir").Id)!;
            Assert.NotNull(cyl.Unit);
            r.Step(8);
            double strokes = r.Physics.PlcOf(plc.Id)!.Program!.Read("STROK");
            _out.WriteLine($"{strokes} strokes in 8 s; line {cyl.Unit!.Pressure / 1e5:0.0} bar");
            Assert.InRange(strokes, 2, 4);   // out 1.4 s, a second's hold, back 1.0 s: about 3.4 s a stroke
        }

        [Fact]
        public void TheClosedCentreHoldsTheRodWhereTheValveLeftIt()
        {
            var (world, part, _) = Rig();
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false });
            var cy = r.Physics!.HydraulicCylinderOf(part.Id)!;
            var io = r.Physics.ModbusDevices.Single().Image;
            r.Step(0.05);
            lock (io.Gate) io.Coils[0] = true;
            Until(r, () => cy.Position > 0.08, 5);
            lock (io.Gate) io.Coils[0] = false;   // both coils off: the springs centre the spool, the ports close
            r.Step(0.05);
            double held = cy.Position;
            r.Step(1.0);
            Assert.Equal(0, cy.Spool);
            Assert.Equal(held, cy.Position, 3);
            Assert.InRange(held, 0.08, 0.1);
            Assert.False(cy.Extended || cy.Retracted);
        }
    }
}
