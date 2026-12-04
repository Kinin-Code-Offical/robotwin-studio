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
            ValidationRecord.Row("hyd.out", 0.198 / (q / areaA), outTime, "s", 3, 1);   // [d21-1b]
            Assert.InRange(outTime, 0.9 * 0.198 / (q / areaA), 1.1 * 0.198 / (q / areaA));

            // at the end stop the pump's flow has nowhere to go but over the relief valve: full pressure, full force
            r.Step(0.5);
            _out.WriteLine($"stalled: line {u.Pressure / 1e5:0.0} bar, relief {u.ReliefFlow * 60000:0.0} of {u.PumpFlow * 60000:0.0} L/min, force {cy.Force:0} N, motor {u.MotorWatts:0} W");
            Assert.InRange(u.Pressure, 100e5, 111e5);
            Assert.Equal(u.PumpFlow, u.ReliefFlow, 6);
            {
                static string G(double v) => Math.Round(v).ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(",", " ");   // [d21-1b]
                double relief = 110e5 * areaA;
                var d = ValidationRecord.Num(cy.Force - relief, "+0");
                ValidationRecord.Cells("hyd.force", ValidationRecord.Cell.Of(G(relief) + " N"), ValidationRecord.Cell.Of(G(cy.Force) + " N"),
                    ValidationRecord.Cell.Of(d.Tr == "0" ? "0" : d.Tr + " N", d.En == "0" ? "0" : d.En + " N"), new ValidationRecord.Cell((cy.Force / relief - 1) * 100, "+0", "", true));
            }

            Assert.InRange(cy.Force, 0.95 * areaA * 100e5, 1.12 * areaA * 100e5);
            Assert.InRange(cy.PressureA, 100e5, 111e5);
            // [machines] the end cap holds the rod at its stroke under the full force: within 0.5 mm, and the reported position
            // never past it (its soft limit gave 6.4 mm and the position read 206.38 of 200 mm)
            _out.WriteLine($"stalled at the end: position {cy.Position * 1000:F2} mm of {cy.Stroke * 1000:F0}, overrun {cy.Overrun * 1000:F3} mm");
            Assert.True(cy.Position <= cy.Stroke);
            ValidationRecord.Cells("hyd.end-stop", ValidationRecord.Text("0 / {0} mm", "0 / {0} mm", ValidationRecord.Num(cy.Stroke * 1000, "0")),   // [d21-1b]
                ValidationRecord.Text("{0} mm / {1} mm", "{0} mm / {1} mm", ValidationRecord.Num(cy.Overrun * 1000, "0.000"), ValidationRecord.Num(cy.Position * 1000, "0.00")),
                ValidationRecord.Text("{0} mm", "{0} mm", ValidationRecord.Num(cy.Overrun * 1000, "0.000")), ValidationRecord.Cell.Of("—"));
            Assert.InRange(cy.Overrun, 0, 0.0005);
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
            ValidationRecord.Row("hyd.back", 0.198 / (q / areaB), backTime, "s", 3, 1);   // [d21-1b]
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

        /// <summary>[analysis] An analysis run records the machines: the cylinder's stroke and pressures, the unit's line and oil.</summary>
        [Fact]
        public void AnAnalysisRunRecordsTheFluidPower()
        {
            var world = WorldExamples.HydraulicPress(PartLibrary.Default);
            var s = new RobotTwin.CoreSim.Analysis.AnalysisSettings
            {
                Preset = RobotTwin.CoreSim.Analysis.AnalysisPreset.Custom, Duration = 3.0, OutputRate = 50, Firmware = false
            };
            var r = RobotTwin.CoreSim.Analysis.AnalysisRun.Run(world, s);
            string cyl = world.Objects.Single(o => o.Name == "Silindir").Id, unit = world.Objects.Single(o => o.Name == "HPU1").Id;
            var x = r.Channels.Find("machine/" + cyl + "/x")!;
            var pa = r.Channels.Find("machine/" + cyl + "/pa")!;
            var line = r.Channels.Find("machine/" + unit + "/p")!;
            Assert.NotNull(r.Channels.Find("machine/" + unit + "/oil"));
            Assert.NotNull(r.Channels.Find("machine/" + world.Objects.Single(o => o.Name == "PLC").Id + "/step"));
            Assert.Equal(r.Channels.Count, x.Count);
            Assert.InRange(x.Max(), 0.19, 0.201);   // it went out to the end of its 200 mm stroke
            Assert.True(line.Max() > 100, $"the line rose to the relief setting at the end: {line.Max():0.0} bar");
            Assert.True(pa.Max() > 90);
            Assert.Contains(r.Channels.Channels, c => c.Group.StartsWith("Makineler/", System.StringComparison.Ordinal));
        }

        /// <summary>[analysis] The factory cell's render records what its replay draws: the arm's axes as it works, the cartons the feeder brings.</summary>
        [Fact]
        public void TheFactoryCellsRecordingCarriesTheArmAndTheCartons()
        {
            var world = RobotTwin.CoreSim.Sandbox.FactoryCell.Build();
            var s = new RobotTwin.CoreSim.Analysis.AnalysisSettings
            {
                Preset = RobotTwin.CoreSim.Analysis.AnalysisPreset.Custom, Duration = 10.0, OutputRate = 50, Firmware = false
            };
            var r = RobotTwin.CoreSim.Analysis.AnalysisRun.Run(world, s);
            var arm = world.Objects.Single(o => o.PartId == CellParts.ArmId);
            double moved = 0;
            for (int k = 1; k <= 6; k++)
            {
                var q = r.Channels.Find("machine/" + arm.Id + "/q" + k)!;
                double a = q.Where(double.IsFinite).Min(), b = q.Where(double.IsFinite).Max();
                _out.WriteLine($"axis {k}: {a:0.000} … {b:0.000} rad");
                moved = Math.Max(moved, b - a);
            }

            var spawns = r.Channels.Channels.Where(c => c.Name.StartsWith("spawn/", System.StringComparison.Ordinal) && c.Name.EndsWith("/px", System.StringComparison.Ordinal)).ToList();
            _out.WriteLine($"{spawns.Count} cartons recorded; {r.Channels.Channels.Count(c => c.Group.StartsWith("Makineler/", System.StringComparison.Ordinal))} machine channels");
            Assert.True(moved > 0.1, "the arm moved");
            Assert.NotEmpty(spawns);
            Assert.Contains(spawns, c => c.Count(double.IsFinite) > 10);
        }

        /// <summary>One stroke out with a fault on the cylinder or the unit, then a while at the end stop.</summary>
        private (double Out, double Force, double StopFlow, double Line, double Relief, bool Run, int Spool) Faulted(string? cylinderFault, string? unitFault, double limit = 3)
        {
            var (world, part, unitPart) = Rig();
            if (cylinderFault != null) MachineFaults.Set(part, MachineFaults.For(part.PartId).Single(f => f.Id == cylinderFault));
            if (unitFault != null) MachineFaults.Set(unitPart, MachineFaults.For(unitPart.PartId).Single(f => f.Id == unitFault));
            using var r = new WorldRunner(world, new RunnerOptions { Firmware = false });
            var cy = r.Physics!.HydraulicCylinderOf(part.Id)!;
            var u = r.Physics.HydraulicUnitOf(unitPart.Id)!;
            var io = r.Physics.ModbusDevices.Single().Image;
            r.Step(0.05);
            lock (io.Gate) io.Coils[0] = true;
            double t = Until(r, () => cy.Extended, limit);
            r.Step(0.4);
            _out.WriteLine($"{cylinderFault ?? unitFault ?? "healthy"}: out in {t:0.000} s, force {cy.Force:0} N, flow at the stop {cy.Flow * 60000:0.00} L/min, line {u.Pressure / 1e5:0.0} bar, relief {u.ReliefFlow * 60000:0.0} L/min, motor {(u.Running ? "on" : "off")}");
            return (t, cy.Force, cy.Flow, u.Pressure, u.ReliefFlow, u.Running, cy.Spool);
        }

        /// <summary>
        /// [fault] The oil side's faults act through the same flow balance as the healthy circuit: a worn piston seal keeps
        /// drawing oil at the end stop (what crosses the piston is c·Δp), a worn pump strokes slower by its lost flow, a
        /// relief valve that opens early cuts the force, a tripped motor leaves no pressure, a jammed spool ignores its coil.
        /// </summary>
        [Fact]
        public void TheHydraulicFaultsActThroughTheFlowBalance()
        {
            double areaA = Math.PI / 4 * 0.04 * 0.04;
            var healthy = Faulted(null, null);
            Assert.Equal(0, healthy.StopFlow);

            var leak = Faulted("internal_leak", null);
            double c = 0.05 / 60000 / 1e5;
            Assert.InRange(leak.StopFlow, 0.9 * c * leak.Line, 1.05 * c * leak.Line);   // ≈ 5 L/min at 100 bar
            Assert.True(leak.Relief < healthy.Relief - 0.8 * leak.StopFlow, "what leaks across the piston no longer goes over the relief valve");
            Assert.True(leak.Out >= healthy.Out - 0.01);

            var worn = Faulted(null, "pump_worn");
            Assert.InRange(worn.Out / healthy.Out, 0.95 * 0.93 / 0.6, 1.05 * 0.93 / 0.6);

            var low = Faulted(null, "relief_low");
            Assert.InRange(low.Line, 40e5, 45e5);
            Assert.InRange(low.Force, 0.95 * areaA * 40e5, 1.12 * areaA * 40e5);

            var trip = Faulted(null, "motor_trip", 0.6);
            Assert.False(trip.Run);
            Assert.Equal(0, trip.Line);
            Assert.True(trip.Out >= 0.6);

            var stuck = Faulted("valve_stuck", null, 0.6);
            Assert.Equal(0, stuck.Spool);
            Assert.True(stuck.Out >= 0.6);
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
