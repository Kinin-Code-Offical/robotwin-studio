using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Simulation
{
    /// <summary>
    /// [devre-kosucu] The same for the circuits and the vehicles: every ready project run by the Circuit page's session and by the runner the
    /// API uses. The page's takes its time in uneven pieces, as the clock and the frames give it; the runner's goes in even ones.
    /// </summary>
    internal static partial class RunParity
    {
        /// <summary>The longest a project is run (s): its boards have started and its loops have gone round many times by then.</summary>
        private const double ProjectSeconds = 2;

        private static SortedDictionary<string, long> ProjectPage(Schematic circuit, double seconds, bool fast, out List<string> said)
        {
            var workspace = new Workspace();
            workspace.Load(circuit, null);
            var session = workspace.Simulation;
            session.Fast = fast;
            using (SimThread.Hold())   // the simulation thread takes no turn of its own before the pause
            {
                if (!session.Start()) throw new InvalidOperationException(session.StatusText);
                session.Pause();
            }

            try
            {
                var run = session.Run!;
                var pieces = new Random(1);
                long slices = (long)Math.Round(seconds / run.Slice), done = 0;
                while (done < slices)
                {
                    long n = Math.Min(slices - done, pieces.Next(1, 400));
                    session.StepOnce(n * run.Slice);
                    done += n;
                }

                var state = Digest(run, session.SerialText);
                said = session.Log.Select(e => e.Message).Distinct().ToList();
                return state;
            }
            finally
            {
                session.Stop();
            }
        }

        private static SortedDictionary<string, long> ProjectRunner(Schematic circuit, double seconds, bool fast, out List<string> told)
        {
            var settings = AppSettings.Current;
            var options = new RunnerOptions
            {
                Library = PartLibrary.Default, Esp32Builder = Automation.StudioApiHost.BuildEsp32, Rp2040Builder = Automation.StudioApiHost.BuildRp2040, AvrBuilder = Automation.StudioApiHost.BuildAvr,
                FirmwareFile = SimulationSession.ResolveFirmwarePath, MaxStep = settings.MaxStep, RelTol = settings.RelTol, EnableDamage = settings.EnableDamage, StartAtRest = settings.StartAtRest, AmbientC = settings.AmbientTempC, Fast = fast
            };
            using SimRunner run = circuit.Assembly is { Kind: not VehicleKind.None } ? new VehicleRunner(circuit, null, options) : new CircuitRunner(circuit, null, options, settings.AmbientTempC);
            var printed = new System.Text.StringBuilder();
            run.SerialWritten += (_, text) => printed.Append(text);
            long slices = (long)Math.Round(seconds / run.Slice), each = Math.Max(1, (long)Math.Round(Piece / run.Slice));
            for (long done = 0; done < slices; done += each) run.Step(Math.Min(each, slices - done) * run.Slice);
            told = run.DrainEvents().Select(World.WorldSession.TextOf).Distinct().ToList();
            return Digest(run, printed.ToString());
        }

        /// <summary>The run's state, by name: the circuit's signals (without the page's own instruments), the boards' chips, what they printed, the vehicle's motion.</summary>
        private static SortedDictionary<string, long> Digest(SimRunner run, string printed)
        {
            var state = new SortedDictionary<string, long>(StringComparer.Ordinal);
            void Put(string key, double v) => state[key] = BitConverter.DoubleToInt64Bits(v);
            void PutVec(string key, Vec3 v)
            {
                Put(key + ".x", v.X);
                Put(key + ".y", v.Y);
                Put(key + ".z", v.Z);
            }

            var sim = run.Simulator ?? throw new InvalidOperationException("nothing runs");
            // a ready project's board runs its program: two that idle for the same reason are the same too ([kart-isareti])
            if (run.Boards.FirstOrDefault(b => b.State != BoardInfo.Runs && (b.Mcu == "atmega328p" || RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCompiler.IsToolchainAvailable)) is { } idle)
                throw new InvalidOperationException($"{idle.RefDes} runs no program ({idle.State}): {RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.LastError}");
            Put("zaman", sim.Time);
            foreach (var kv in sim.Signals.Where(s => !s.Key.StartsWith("~", StringComparison.Ordinal))) Put("sinyal " + kv.Key, kv.Value);
            foreach (var b in run.Boards)
                if (b.Avr != null) state["kart " + b.RefDes] = (long)b.Avr.Mcu.Cycles;
            if ((run as VehicleRunner)?.Mechanics?.Body is { } body)
            {
                PutVec("gövde", body.Position);
                PutVec("hız", body.Velocity);
                PutVec("dönüş", new Vec3(body.Orientation.X, body.Orientation.Y, body.Orientation.Z));
            }

            Printed(state, new Dictionary<string, string> { ["seri"] = printed });
            return state;
        }
    }
}
