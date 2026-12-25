using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotWin.Studio.Firmware;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Simulation
{
    /// <summary>[devre-kosucu] The same for the Circuit page's session, and its slow motion: a slice that would take a while to see goes in parts.</summary>
    internal static partial class RunStops
    {
        private static IEnumerable<(string What, Func<(string? Wrong, string Said)> Check)> ProjectChecks(bool threaded)
        {
            yield return ("devrede kesme noktası", () => ProjectBreakpoint(threaded));
            yield return ("devrede arızada dur", () => ProjectFault(threaded, true));
            yield return ("devrede arızada durma", () => ProjectFault(threaded, false));
            yield return ("kurulamayan devre", Unbuildable);
            if (threaded) yield return ("ağır çekim", SlowMotion);
        }

        private static SimulationSession BeginProject(Schematic circuit)
        {
            var workspace = new Workspace();
            workspace.Load(circuit, null);
            if (!workspace.Simulation.Start()) throw new InvalidOperationException(workspace.Simulation.StatusText);
            return workspace.Simulation;
        }

        private static void Advance(SimulationSession session, double seconds, bool threaded)
        {
            double end = session.Time + seconds - 1e-9;
            var clock = Stopwatch.StartNew();
            while (session.State == SimState.Running && session.Time < end && clock.Elapsed.TotalSeconds < 60)
            {
                if (!threaded)
                {
                    session.StepOnce(Math.Min(0.02, end - session.Time + 2e-9));
                    // a step by hand leaves the run paused; it goes on unless something stopped it
                    if (session.State == SimState.Paused && FirmwareDebugger.Halted == null && !session.StoppedByFailure) session.Resume();
                    continue;
                }

                using (SimThread.Hold()) session.Frame();
                Thread.Sleep(5);
            }
        }

        private static (string?, string) ProjectBreakpoint(bool threaded)
        {
            var session = BeginProject(Examples.ExampleProjects.All.First(x => x.Id == "arduino-blink").Build());
            int told = 0;
            void Told(DebugProgram p) => told++;
            FirmwareDebugger.Stopped += Told;
            try
            {
                Advance(session, 0.1, threaded);
                var program = FirmwareDebugger.Running.FirstOrDefault(p => p.Owner == session && p.IsAvr);
                if (program == null) return ("hata ayıklayıcıda kart yok", string.Empty);
                var mcu = program.Cosim.Mcu;
                int at;
                using (SimThread.Hold()) at = mcu.ProgramCounter;
                double asked = session.Time;
                for (bool set = false; !set && session.Time < asked + 0.5;)
                {
                    Advance(session, 0.0005, threaded);
                    using var gate = SimThread.Hold();
                    if (set = mcu.ProgramCounter != at) program.Debugger.SetBreakpoints(new[] { at });
                }

                Advance(session, 3, threaded);
                if (session.State != SimState.Paused) return ("durmadı", string.Empty);
                double stopped = session.Time, clock = mcu.Cycles / mcu.ClockHz;
                if (!program.IsHalted || told != 1) return ($"{told} kez söyledi, durmuş görünüyor: {program.IsHalted}", string.Empty);
                if (mcu.ProgramCounter != at) return ($"0x{mcu.ProgramCounter:X} adresinde durdu, istenen 0x{at:X}", string.Empty);
                if (Math.Abs(clock - stopped) > 1e-3) return (Text("kartın saati {0:0.000000} s, devreninki {1:0.000000} s", clock, stopped), string.Empty);
                ulong cycles = mcu.Cycles;
                session.StepOnce(0.02);
                if (mcu.Cycles != cycles) return ("dururken ilerledi", string.Empty);
                using (SimThread.Hold())
                {
                    program.Debugger.SetBreakpoints(Array.Empty<int>());
                    FirmwareDebugger.Continue(program);
                }

                Advance(session, 0.1, threaded);
                double ran = session.Time - stopped;
                return ran < 0.099 ? (Text("sürdürülünce {0:0.000} s ilerledi", ran), string.Empty)
                    : (null, Text("kartla devre arası {0:0.00} µs, sürdürülünce {1:0.000} s ilerledi", (clock - stopped) * 1e6, ran));
            }
            finally
            {
                FirmwareDebugger.Stopped -= Told;
                session.Stop();
            }
        }

        /// <summary>A LED across a 9 V battery without a resistor.</summary>
        private static (string?, string) ProjectFault(bool threaded, bool pauses)
        {
            AppSettings.Current.PauseOnFailure = pauses;
            var library = PartLibrary.Default;
            var circuit = new Schematic();
            var battery = circuit.AddPart(library, "bat-9v", new GridPoint(0, 0));
            var led = circuit.AddPart(library, "led5-red", new GridPoint(20, 0));
            VehicleTemplates.Tie(circuit, library, battery, "+", "VCC");
            VehicleTemplates.Tie(circuit, library, led, "A", "VCC");
            VehicleTemplates.Tie(circuit, library, battery, "-", "GND");
            VehicleTemplates.Tie(circuit, library, led, "K", "GND");
            var session = BeginProject(circuit);
            int told = 0;
            session.Failure += (_, _) => told++;
            try
            {
                Advance(session, 1, threaded);
                using var gate = session.State == SimState.Running ? SimThread.Hold() : default;
                if (!session.BurnTimes.ContainsKey(led.RefDes) || !session.IsPartFailed(led.RefDes)) return ("LED yanmadı", string.Empty);
                if (told != 1) return ($"{told} kez söylendi", string.Empty);
                var line = session.Log.First(e => e.Kind == RobotTwin.CoreSim.Analog.AnalogEventKind.Failure);
                if ((session.State == SimState.Paused) != pauses) return (pauses ? "durmadı" : "istenmeden durdu", string.Empty);
                if (!pauses) return (null, Text("LED {0:0.0} ms'de yandı, koşu sürdü", line.Time * 1000));
                double after = session.Time - line.Time, stood = session.Time;
                if (after > 0.002) return (Text("arızadan {0:0.0} ms sonra durdu", after * 1000), string.Empty);
                session.Resume();
                Advance(session, 0.1, threaded);
                return session.Time - stood < 0.099 ? (Text("sürdürülünce {0:0.000} s ilerledi", session.Time - stood), string.Empty)
                    : (null, Text("LED {0:0.0} ms'de yandı, {1:0.00} ms sonra durdu, sürdürülünce ilerledi", line.Time * 1000, after * 1000));
            }
            finally
            {
                session.Stop();
            }
        }

        /// <summary>
        /// A part whose model fails while the circuit is made: the run does not start, and the status and the log say why. One that asks for a
        /// pin it does not have is left out, and said once.
        /// </summary>
        private static (string?, string) Unbuildable()
        {
            var library = PartLibrary.Default;
            const string fails = "sinama-cozulmez", lacks = "sinama-bacaksiz";
            if (library.Find(fails) == null) library.Add(new PartDefinition { Id = fails, Name = fails, Build = _ => throw new RobotTwin.CoreSim.Analog.AnalogSimulationException("çözülmedi") });
            if (library.Find(lacks) == null) library.Add(new PartDefinition { Id = lacks, Name = lacks, Build = c => c.Pin("yok") });
            SimulationSession Session(string id)
            {
                var circuit = new Schematic();
                circuit.Parts.Add(new SchematicPart { PartId = id, RefDes = "X1" });
                var workspace = new Workspace();
                workspace.Load(circuit, null);
                return workspace.Simulation;
            }

            var session = Session(fails);
            if (session.Start()) return ("çözücü hatasıyla başladı", string.Empty);
            if (session.IsActive || session.Compiled != null) return ("başlamadı ama açık görünüyor", string.Empty);
            if (session.Log.Count != 1 || session.StatusText != "çözülmedi") return ("nedeni söylenmedi: " + session.StatusText, string.Empty);
            session = Session(lacks);
            if (!session.Start()) return ("eksik modelle başlamadı: " + session.StatusText, string.Empty);
            int said = session.Log.Count(e => e.Message.Contains("X1", StringComparison.Ordinal));
            session.Stop();
            return said == 1 ? (null, "nedeni durum satırında ve günlükte") : ($"eksik model günlükte {said} kez", string.Empty);
        }

        private static (string?, string) SlowMotion()
        {
            var session = BeginProject(Examples.ExampleProjects.All.First(x => x.Id == "arduino-blink").Build());
            try
            {
                double slice = session.Run!.Slice;
                session.Speed = 0.001;
                var parts = new HashSet<long>();
                for (int i = 0; i < 400 && parts.Count < 3; i++)
                {
                    Thread.Sleep(5);
                    using var gate = SimThread.Hold();
                    session.Frame();
                    double within = session.Time / slice - Math.Floor(session.Time / slice);
                    if (within > 0.01 && within < 0.99) parts.Add((long)Math.Round(within * 100));
                }

                return parts.Count < 3 ? ("yalnız bütün dilimler koştu", string.Empty) : (null, Text("{0:0} µs'lik dilim parça parça koştu", slice * 1e6));
            }
            finally
            {
                session.Stop();
            }
        }
    }
}
