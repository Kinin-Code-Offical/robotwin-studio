using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Threading;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Firmware;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [per-surec] What stops the world page's run, tried on the page's own session, stepped by hand and on the simulation
    /// thread: a program that comes to a breakpoint, and a part that burns while "Arıza olunca duraklat" is on. The run has
    /// to stand at that moment, say so once, and go on when told. With <see cref="RunParity"/> (<c>--parity-only duraklar</c>).
    /// </summary>
    internal static partial class RunStops
    {
        public const string Id = "duraklar";

        /// <summary>One line a check, "AYNI" when it holds; false when one does not.</summary>
        public static bool Run(List<string> report)
        {
            bool good = true, pauses = Shell.AppSettings.Current.PauseOnFailure;
            try
            {
                foreach (bool threaded in new[] { false, true })
                {
                    if (threaded) SimThread.Install(Dispatcher.CurrentDispatcher);
                    string how = threaded ? "iş parçacığında" : "elle";
                    if (threaded && !SimThread.Enabled)
                    {
                        report.Add($"{Id,-18} ATLANDI  {how}: ayarlarda kapalı");
                        continue;
                    }

                    Check("kesme noktası, " + how, () => Breakpoint(threaded));
                    Check("arızada dur, " + how, () => Fault(threaded, true));
                    Check("arızada durma, " + how, () => Fault(threaded, false));
                    foreach (var (what, check) in ProjectChecks(threaded)) Check(what + ", " + how, check);   // [devre-kosucu]
                }
            }
            finally
            {
                Shell.AppSettings.Current.PauseOnFailure = pauses;
            }

            return good;

            void Check(string what, Func<(string? Wrong, string Said)> check)
            {
                var (wrong, said) = check();
                good &= wrong == null;
                report.Add($"{Id,-18} {(wrong == null ? "AYNI" : "FARKLI")}  {what}: {wrong ?? said}");
            }
        }

        private static (string?, string) Breakpoint(bool threaded)
        {
            var world = Examples.WorldTemplates.All.First(t => t.Id == "servo-arm").Build();
            var session = Begin(world);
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
                for (bool set = false; !set && session.Time < asked + 0.5;)   // set while the program is elsewhere: it has to come to it, inside a slice
                {
                    Advance(session, 0.0005, threaded);
                    using var gate = SimThread.Hold();
                    if (set = mcu.ProgramCounter != at) program.Debugger.SetBreakpoints(new[] { at });
                }

                asked = session.Time;
                Advance(session, 1, threaded);
                if (session.State != SimState.Paused) return ("durmadı", string.Empty);
                double stopped = session.Time, clock = mcu.Cycles / mcu.ClockHz;   // it stands: nobody else is at it
                if (!program.IsHalted || told != 1) return ($"{told} kez söyledi, durmuş görünüyor: {program.IsHalted}", string.Empty);
                if (mcu.ProgramCounter != at) return ($"0x{mcu.ProgramCounter:X} adresinde durdu, istenen 0x{at:X}", string.Empty);
                if (Math.Abs(clock - stopped) > 1e-3) return (Text("kartın saati {0:0.000000} s, dünyanınki {1:0.000000} s", clock, stopped), string.Empty);
                ulong cycles = mcu.Cycles;
                session.StepOnce(0.02);
                if (mcu.Cycles != cycles) return ("dururken ilerledi", string.Empty);

                using (SimThread.Hold())
                {
                    program.Debugger.SetBreakpoints(Array.Empty<int>());
                    FirmwareDebugger.Continue(program);
                }

                Advance(session, 0.1, threaded);
                if (session.State != SimState.Running || program.IsHalted) return ("sürdürülünce ilerlemedi", string.Empty);
                double ran = session.Time - stopped;
                return ran < 0.099 ? (Text("sürdürülünce {0:0.000} s ilerledi", ran), string.Empty)
                    : (null, Text("{0:0.0000} ms sonra durdu, kartla dünya arası {1:0.00} µs, sürdürülünce {2:0.000} s ilerledi", (stopped - asked) * 1000, (clock - stopped) * 1e6, ran));
            }
            finally
            {
                FirmwareDebugger.Stopped -= Told;
                session.Stop();
            }
        }

        private static (string?, string) Fault(bool threaded, bool pauses)
        {
            Shell.AppSettings.Current.PauseOnFailure = pauses;
            var world = new WorldDocument();
            var battery = world.AddComponent(PartLibrary.Default, "bat-9v", new WorldPose { X = -0.1, Z = 0.02 });
            var led = world.AddComponent(PartLibrary.Default, "led5-red", new WorldPose { X = 0.1, Z = 0.02 });
            world.Connect(new CableEnd { ObjectId = battery.Id, Pin = "+" }, new CableEnd { ObjectId = led.Id, Pin = "A" }, 30);
            world.Connect(new CableEnd { ObjectId = battery.Id, Pin = "-" }, new CableEnd { ObjectId = led.Id, Pin = "K" }, 30);
            var session = Begin(world);
            try
            {
                Advance(session, 1, threaded);
                using var gate = session.State == SimState.Running ? SimThread.Hold() : default;   // the run that went on is still going
                if (session.FaultOf(led.Id) is not { } fault) return ("LED yanmadı", string.Empty);
                if ((session.State == SimState.Paused) != pauses) return (pauses ? "durmadı" : "istenmeden durdu", string.Empty);
                double after = session.Time - fault.Time;
                if (!pauses) return (null, Text("LED {0:0.0} ms'de yandı, koşu sürdü", fault.Time * 1000));
                if (after > 0.002) return (Text("arızadan {0:0.0} ms sonra durdu", after * 1000), string.Empty);
                double stood = session.Time;
                session.Resume();
                Advance(session, 0.1, threaded);
                return session.Time - stood < 0.099 ? (Text("sürdürülünce {0:0.000} s ilerledi", session.Time - stood), string.Empty)
                    : (null, Text("LED {0:0.0} ms'de yandı, {1:0.00} ms sonra durdu, sürdürülünce ilerledi", fault.Time * 1000, after * 1000));
            }
            finally
            {
                session.Stop();
            }
        }

        private static World.WorldSession Begin(WorldDocument world)
        {
            DriveAssembly.Assemble(world);
            var session = new World.WorldSession(PartLibrary.Default) { Windowless = true };
            if (!session.Start(world, Automation.StudioApiHost.SceneGeometry.For(world), out string why)) throw new InvalidOperationException(why);
            return session;
        }

        /// <summary>
        /// On by <paramref name="seconds"/>, or to where the run pauses: in pieces of a frame, or with the frames of a window while the
        /// simulation thread runs it. A frame reads the run as the window's does, with the simulation thread held off (without, the
        /// list of what sounds changed under it now and then).
        /// </summary>
        private static void Advance(World.WorldSession session, double seconds, bool threaded)
        {
            double end = session.Time + seconds - 1e-9;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (session.State == SimState.Running && session.Time < end && clock.Elapsed.TotalSeconds < 60)
            {
                if (!threaded)
                {
                    session.StepOnce(Math.Min(0.02, end - session.Time + 2e-9));
                    continue;
                }

                using (SimThread.Hold()) session.Frame();
                Thread.Sleep(5);
            }
        }

        private static string Text(string format, params object[] values) => string.Format(CultureInfo.InvariantCulture, format, values);
    }
}
