using System;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using Xunit;
using Xunit.Abstractions;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>[plc] A PLC in the world, wired as on a panel: its example program runs a pusher station on a real cylinder.</summary>
    public class PlcWorldTests
    {
        private readonly ITestOutputHelper _out;

        public PlcWorldTests(ITestOutputHelper output) => _out = output;

        private static void Wire(WorldDocument w, WorldObject a, string pa, WorldObject b, string pb) =>
            w.Connect(new CableEnd { ObjectId = a.Id, Pin = pa }, new CableEnd { ObjectId = b.Id, Pin = pb });

        [Fact]
        public void TheExampleProgramPushesAPartOutAndCountsIt()
        {
            var w = new WorldDocument();
            var plc = w.AddComponent(PartLibrary.Default, "plc-st-8di8do", new WorldPose { X = -0.3, Y = 0.3 });
            var cyl = w.AddComponent(PartLibrary.Default, "cylinder-20x100", new WorldPose { Z = 0.05 });
            cyl.IsStatic = true;
            var io = w.AddComponent(PartLibrary.Default, "modbus-io-8di8do", new WorldPose { X = 0.3, Y = 0.3 });
            io.Parameters["port"] = "0";
            Wire(w, io, "DO1", plc, "I1");      // "a part is there", from a Modbus output standing in for a sensor
            Wire(w, cyl, "EXT", plc, "I2");
            Wire(w, cyl, "RET", plc, "I3");
            Wire(w, plc, "Q2", cyl, "SOL");
            Wire(w, plc, "GND", cyl, "GND");
            Wire(w, io, "GND", plc, "GND");
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var machine = r.Physics!.PlcOf(plc.Id)!;
            var cylinder = r.Physics.CylinderOf(cyl.Id)!;
            var image = r.Physics.ModbusDevices.Single().Image;
            Assert.True(machine.Running, string.Join("; ", machine.Errors));
            r.Step(0.3);
            Assert.True(cylinder.Retracted);

            lock (image.Gate) image.Coils[0] = true;   // a part arrives
            bool wentOut = false;
            for (int i = 0; i < 1000 && machine.Program!.Memory[0] == 0; i++)
            {
                r.Step(0.002);
                wentOut |= cylinder.Extended;
                if (wentOut) lock (image.Gate) image.Coils[0] = false;   // pushed away: the sensor sees nothing
            }

            _out.WriteLine($"{r.Time:0.000} s: itildi {wentOut}, sayı {machine.Program!.Memory[0]}, {machine.Program.Scans} tarama, adım {machine.Program.Read("ADIM")}");
            Assert.True(wentOut);
            Assert.Equal(1, machine.Program.Memory[0]);
            r.Step(0.3);
            Assert.True(cylinder.Retracted);
            Assert.Equal(0, machine.Program.Read("ADIM"));
            Assert.Equal(1, machine.Program.Memory[0]);   // no part, no second push
        }

        [Fact]
        public void AFaultStopsThePlcWithItsOutputsOffUntilANewProgramIsLoaded()
        {
            var w = new WorldDocument();
            var plc = w.AddComponent(PartLibrary.Default, "plc-st-8di8do", new WorldPose());
            plc.Parameters["program"] = "VAR q AT %QX0.0 : BOOL; n, d : INT; END_VAR\nq := TRUE;\nn := n + 1;\nIF n > 5 THEN n := n / d; END_IF";
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var machine = r.Physics!.PlcOf(plc.Id)!;
            r.Step(0.03);
            Assert.True(machine.Running);
            Assert.True(machine.Program!.Outputs[0]);
            r.Step(0.05);   // the sixth scan divides by zero
            Assert.False(machine.Running);
            Assert.Contains("sıfıra bölme", machine.Program.Fault);

            var errors = r.Physics.LoadPlcProgram(plc.Id, "VAR q AT %QX0.0 : BOOL; END_VAR\nq := FALSE;");
            Assert.Empty(errors);
            r.Step(0.02);
            Assert.True(machine.Running);
            Assert.NotEmpty(r.Physics.LoadPlcProgram(plc.Id, "q := ;"));   // a bad download keeps the running program
            Assert.True(machine.Running);
        }

        /// <summary>
        /// [plc-safe] H1 of the 0.8.0 review, as it was found: the hydraulic press's program divides by zero a number of scans
        /// into a push. In STOP the valve's output must be off in every step after it (it was driven from the frozen image
        /// between scans: Q0 stayed at 23.6 V and the cylinder ran to the end of its stroke), the image and the coils it
        /// serves too, and the cylinder must stop where it was.
        /// </summary>
        [Theory]
        [InlineData(5)]
        [InlineData(20)]
        [InlineData(40)]
        public void APlcInStopDrivesNoOutputAndTheCylinderStops(int faultScan)
        {
            var w = WorldExamples.HydraulicPress(PartLibrary.Default);
            var plcObject = w.Objects.First(o => o.Parameters.ContainsKey("program"));
            string program = plcObject.Parameters["program"];
            // the fault: a division by zero once the program has run faultScan scans
            plcObject.Parameters["program"] = program.Insert(program.IndexOf("END_VAR", StringComparison.Ordinal), "    rwScan, rwZero : INT;\n").TrimEnd()
                + $"\nrwScan := rwScan + 1;\nIF rwScan > {faultScan} THEN rwScan := rwScan / rwZero; END_IF;\n";
            using var r = new WorldRunner(w, new RunnerOptions { Firmware = false });
            var machine = r.Physics!.PlcOf(plcObject.Id)!;
            var sim = r.Simulator!;
            for (int k = 0; k < 400 && machine.Running; k++) r.Step(0.005);
            Assert.False(machine.Running);
            Assert.Contains("sıfıra bölme", machine.Program!.Fault);

            var cylinder = r.Physics.HydraulicCylinders.First();
            double stopped = cylinder.Position;
            double highest = 0;
            for (int k = 0; k < 160; k++)   // 8 s in 50 ms slices, the pins read between the PLC's scans too
            {
                r.Step(0.05);
                foreach (var pin in machine.OutputPins)
                {
                    if (pin == null) continue;
                    Assert.Equal(PinMode.OutputLow, pin.Mode);
                    highest = Math.Max(highest, sim.NodeVoltage(pin.Pin) - (pin.Ground > 0 ? sim.NodeVoltage(pin.Ground) : 0));
                }
            }

            _out.WriteLine($"fault after {faultScan} scans: STOP with the cylinder at {stopped * 1000:F2} mm, after 8 s {cylinder.Position * 1000:F2} mm; highest output {highest:F2} V");
            Assert.True(highest < 1.0, $"an output at {highest:F2} V in STOP");
            Assert.DoesNotContain(true, machine.Program.Outputs);
            Assert.True(Math.Abs(cylinder.Position - stopped) < 0.005, $"the cylinder moved {(cylinder.Position - stopped) * 1000:F1} mm in STOP");

            // [machine-events] H2: the STOP is a failure event, its PLC is failed, and machine.get says why
            var events = r.DrainEvents();
            Assert.Contains(events, e => e.Kind == RunnerEventKind.Failure && e.Source == plcObject.Id && e.Message.Contains("PLC STOP"));
            Assert.Contains(plcObject.Id, r.Failed);
            // [u8] one fault model: the failure carries its area, and the run keeps it after the events were drained
            var stop = events.First(e => e.Kind == RunnerEventKind.Failure && e.Source == plcObject.Id);
            Assert.Equal(FaultArea.Machine, stop.Area);
            Assert.Equal("machine", (string?)stop.ToJson()["area"]);
            Assert.Contains(r.Faults, f => f.Object == plcObject.Id && f.Event.Area == FaultArea.Machine);
            var faults = r.Status()["faults"]!.AsArray();
            Assert.Contains(faults, f => (string?)f!["object"] == plcObject.Id && (string?)f["area"] == "machine");
            var q = MachineQuantities.Of(r.Physics, w).Where(x => x.Object.Id == plcObject.Id).ToDictionary(x => x.Key, x => x.Read());
            Assert.Equal(0, q["run"]);
            Assert.Equal(0, q["q0"]);
            Assert.True(q["scans"] > faultScan);
        }

        /// <summary>[machine-events] An experiment's run whose PLC falls into STOP is a failed run, with the reason.</summary>
        [Fact]
        public void AnExperimentRunWithAPlcInStopFails()
        {
            var w = WorldExamples.HydraulicPress(PartLibrary.Default);
            var plcObject = w.Objects.First(o => o.Parameters.ContainsKey("program"));
            string program = plcObject.Parameters["program"];
            plcObject.Parameters["program"] = program.Insert(program.IndexOf("END_VAR", StringComparison.Ordinal), "    rwScan, rwZero : INT;\n").TrimEnd()
                + "\nrwScan := rwScan + 1;\nIF rwScan > 5 THEN rwScan := rwScan / rwZero; END_IF;\n";
            var spec = new ExperimentSpec { Duration = 0.5, Repeats = 1, Firmware = false, Metrics = { new ExperimentMetric { Source = plcObject.Id + ".z", Reduce = "final" } } };
            var result = ExperimentRunner.Run(spec, w);
            Assert.Single(result.Runs);
            Assert.Contains("PLC STOP", result.Runs[0].Error);
        }
    }
}
