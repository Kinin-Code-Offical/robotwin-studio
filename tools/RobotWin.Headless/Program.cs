using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Automation;

namespace RobotWin.Headless
{
    /// <summary>
    /// RobotWin Studio without a window: runs worlds / vehicles from the command line and serves the
    /// automation API (docs/API.md). Works on Windows, Linux and macOS (.NET 10).
    /// </summary>
    public static class Program
    {
        private const string Usage = @"RobotWin.Headless — RobotWin Studio başsız simülatör / headless simulator

Kullanım / usage:
  RobotWin.Headless --api <port> [--host 127.0.0.1] [--allow-remote] [--token T | --no-token] [--workdir DIR] [--parent-pid PID]
                    [--world FILE.rwworld | --project FILE.rwproj | --example NAME (car, factory-cell, servo-arm … the app's ready-made worlds; line-follower|obstacle-avoider|quadcopter; led-button, rc-filter, arduino-blink … its ready circuits)]
                    [--seed N] [--no-firmware] [--firmware-dir DIR] [--network (the world's Modbus TCP and OPC UA servers)] [--arduino-cli PATH]
  RobotWin.Headless --run SECONDS (--world ... | --example ...) [--dt 0.01] [--seed N]   (toplu koşu / batch run, JSON on stdout)
  RobotWin.Headless --experiment SPEC.json [--world FILE.rwworld] [--out DIR]
                    (deney / experiment: runs.csv, summary.csv, report.md, experiment.json; 'progress n/total' on stdout)
  RobotWin.Headless --textconv FILE      (bir .rwproj/.rwworld/.rwanalysis metin olarak / a file as text, for git's textconv)
  RobotWin.Headless --diff OLD NEW [--json]   (iki sürüm arasında ne değişti / what changed; exit 1 when something did)
  --compute auto|cpu|gpu   (analizlerin hava akışı ve ışınları / the analyses' airflow and rays; GPU: Direct3D 11 on Windows)
  RobotWin.Headless --compute-info   (hangi aygıt / which device computes)

--api 0 picks a free port; the line 'ROBOTWIN_API_READY port=<n> ... token=<t>' on stdout tells launchers it is listening.
A client sends hello {""token"": t} first. Without --token a token is made for the run (--no-token: none, loopback only).
The API reads and writes files only inside --workdir (default: the current folder).
--scripts runs the worlds' C# scripts, in a process of their own that cannot write your files but can read them (off by default).
";

        public static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            string? Arg(string name)
            {
                int i = Array.IndexOf(args, name);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            }

            bool Flag(string name) => args.Contains(name);

            if (args.Length == 0 || Flag("--help") || Flag("-h"))
            {
                Console.WriteLine(Usage);
                return args.Length == 0 ? 1 : 0;
            }

            // an option it has not got is said, not passed over: --workspace for --workdir wrote the files somewhere else
            var known = System.Text.RegularExpressions.Regex.Matches(Usage, "--[a-z][a-z0-9-]*").Select(m => m.Value).Concat(new[] { "--help", "--fmu-sandbox", "--script-sandbox", "--low" }).Distinct().ToList();
            if (args.FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal) && !known.Contains(a)) is { } unknown)
            {
                Console.Error.WriteLine("Unknown option " + unknown + (ApiException.Closest(unknown, known) is { } near ? " — did you mean " + near + "?" : string.Empty) + " (--help lists them)");
                return 2;
            }

            // [per-gpu] the GPU as the app has it: Direct3D 11 compute on Windows (an analysis's airflow, its LiDAR and camera
            // rays), the CPU elsewhere or without a card; --compute picks, an API call's device overrides it
            if (OperatingSystem.IsWindows())
            {
                RobotTwin.CoreSim.Compute.GpuCompute.Provider = () => RobotWin.Studio.Render.GpuComputeDevice.TryCreate();
                // [cikis-karti] a device still open held the process's end for 14 s
                AppDomain.CurrentDomain.ProcessExit += (_, _) => RobotWin.Studio.Render.GpuComputeDevice.ReleaseAll();
            }

            RobotTwin.CoreSim.Compute.GpuCompute.Preference = (Arg("--compute") ?? "auto") switch
            {
                "cpu" => RobotTwin.CoreSim.Compute.ComputeDevice.Cpu,
                "gpu" => RobotTwin.CoreSim.Compute.ComputeDevice.Gpu,
                _ => RobotTwin.CoreSim.Compute.ComputeDevice.Auto,
            };
            if (Flag("--compute-info"))
            {
                using var device = RobotTwin.CoreSim.Compute.GpuCompute.Open();
                Console.WriteLine(device != null ? "gpu: " + device.Name : "cpu: " + (RobotTwin.CoreSim.Compute.GpuCompute.LastProblem.Length > 0 ? RobotTwin.CoreSim.Compute.GpuCompute.LastProblem : "chosen"));
                return 0;
            }

            // [e-ayri-surec] an FMU in a process of its own: its calls on standard input, answers on standard output
            if (Flag("--fmu-sandbox"))
            {
                RobotTwin.CoreSim.Fmi.FmuInstance.Isolate = false;
                // [e-ayri-surec] someone else's binary runs at low integrity: it cannot write the user's files
                if (Flag("--low") && !RobotTwin.CoreSim.Fmi.SandboxSecurity.LowerSelf()) Console.Error.WriteLine("could not lower the process's integrity");
                return RobotTwin.CoreSim.Fmi.FmuSandboxHost.Serve(Console.In, RobotTwin.CoreSim.Fmi.AnswerStream.Take());
            }

            // [e-ayri-surec] the world's C# scripts in a process of their own: their calls on standard input, what they do on standard output
            if (Flag("--script-sandbox"))
            {
                if (Flag("--low") && !RobotTwin.CoreSim.Fmi.SandboxSecurity.LowerSelf()) Console.Error.WriteLine("could not lower the process's integrity");
                return RobotTwin.CoreSim.Sdk.Scripting.ScriptSandboxHost.Serve(Console.In, Console.Out);
            }

            // [d16-9] git: a project, world or render as stable text (textconv), and what changed between two versions
            if (Arg("--textconv") is { } converted)
            {
                Console.Out.Write(RobotTwin.CoreSim.Formats.ProjectText.Canonical(converted));
                return 0;
            }

            if (Arg("--diff") is { } older)
            {
                int at = Array.IndexOf(args, "--diff");
                if (at + 2 >= args.Length)
                {
                    Console.Error.WriteLine("--diff OLD NEW");
                    return 2;
                }

                var changes = RobotTwin.CoreSim.Formats.ProjectDiff.Compare(older, args[at + 2], RobotTwin.CoreSim.Design.PartLibrary.Default);
                if (Flag("--json"))
                    Console.WriteLine(new JsonArray(changes.Select(c => (JsonNode)new JsonObject { ["kind"] = c.Kind, ["subject"] = c.Subject, ["detail"] = c.Detail }).ToArray()).ToJsonString());
                else
                    foreach (var c in changes) Console.WriteLine(c.ToString());
                return changes.Count == 0 ? 0 : 1;
            }

            // [experiment] a designed experiment (CoreSim Automation/Experiment.cs), before any world is loaded for the API
            if (Arg("--experiment") is { } specPath) return Experiment(specPath, Arg("--world"), Arg("--out"), Arg("--arduino-cli"));

            var host = new ApiHostOptions { Backend = "headless", Token = Arg("--token") };
            RobotTwin.CoreSim.Sandbox.ProjectAssembly.Words = RobotTwin.CoreSim.Sandbox.ProjectAssembly.English;   // [montaj-kur-api] an assembly's part names, as the rest of its answers
            host.FirmwareSearchPath.Add(Path.Combine(AppContext.BaseDirectory, "Firmware"));
            if (Arg("--firmware-dir") is { } fwDir) host.FirmwareSearchPath.Insert(0, Path.GetFullPath(fwDir));
            host.Scripts = Flag("--scripts");   // [davranis-api] the worlds' C# scripts, in a process of their own
            if (Arg("--arduino-cli") is { } cli) host.ArduinoCli = Path.GetFullPath(cli);   // [ai-yazilim-dongusu] firmware.build
            // [esp32-headless] ESP32, Pico and STM32 boards run their code here too (MSVC on Windows), built as the app builds them
            host.Esp32Builder = RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.Builder();
            host.Rp2040Builder = RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.Builder(target: "rp2040");
            // [avr-basliksiz] an Uno's or a Nano's sketch that came as source only, built with the app's compiler as the app builds it
            host.AvrBuilder = RobotTwin.CoreSim.Firmware.AvrSketchCache.Builder(cli: host.ArduinoCli);
            using var session = new ApiSession(host);

            // Optional preload (same parameters as world.load).
            var load = new JsonObject { ["seed"] = int.Parse(Arg("--seed") ?? "0", CultureInfo.InvariantCulture), ["firmware"] = !Flag("--no-firmware"), ["network"] = Flag("--network") };
            if (Arg("--world") is { } world) load["path"] = Path.GetFullPath(world);
            else if (Arg("--project") is { } project) load["path"] = Path.GetFullPath(project);
            else if (Arg("--example") is { } example) load["example"] = example;
            bool preload = load.ContainsKey("path") || load.ContainsKey("example");

            try
            {
                if (preload) session.Call("world.load", load);
            }
            catch (Exception ex) when (ex is ApiException || ex is IOException || ex is InvalidDataException || ex is JsonException || ex is FormatException
                || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException)
            {
                // [hata-dili] a file that does not read is an answer, not a crash with its stack
                Console.Error.WriteLine("Could not load: " + RobotTwin.CoreSim.Told.Of(ex).English);
                return 2;
            }

            if (Arg("--run") is { } runText)
            {
                if (!preload)
                {
                    Console.Error.WriteLine("--run needs --world, --project or --example.");
                    return 2;
                }

                return Batch(session, double.Parse(runText, CultureInfo.InvariantCulture), double.Parse(Arg("--dt") ?? "0.01", CultureInfo.InvariantCulture));
            }

            if (Arg("--api") is not { } portText)
            {
                Console.Error.WriteLine(Usage);
                return 1;
            }

            var address = IPAddress.Parse(Arg("--host") ?? "127.0.0.1");
            // [api-safe] a token (made when none is given), the workspace, worlds' servers local, a step's wall-clock limit
            if (ApiServerSetup.Secure(host, address, Arg("--workdir"), Flag("--allow-remote"), Flag("--no-token")) is { } refused)
            {
                Console.Error.WriteLine(refused);
                return 1;
            }

            using var done = new ManualResetEventSlim(false);
            host.Shutdown = () => ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(100);   // let the response go out first
                done.Set();
            });
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                done.Set();
            };

            using var server = new ApiServer(session);
            try
            {
                server.Start(int.Parse(portText, CultureInfo.InvariantCulture), address);
            }
            catch (System.Net.Sockets.SocketException ex)
            {
                Console.Error.WriteLine("The port could not be opened: " + ex.Message);
                return 3;
            }

            Console.WriteLine(ApiServerSetup.ReadyLine(server, host));
            Console.Out.Flush();

            if (Arg("--parent-pid") is { } pidText && int.TryParse(pidText, out int pid))
            {
                // Exit when the launching process (e.g. a Python training script) goes away.
                var watch = new Thread(() =>
                {
                    while (!done.IsSet)
                    {
                        try
                        {
                            using var parent = Process.GetProcessById(pid);
                            if (parent.HasExited) break;
                        }
                        catch (ArgumentException)
                        {
                            break;
                        }
                        catch (InvalidOperationException)
                        {
                            break;
                        }

                        Thread.Sleep(1000);
                    }

                    done.Set();
                }) { IsBackground = true };
                watch.Start();
            }

            done.Wait();
            server.Stop();
            return 0;
        }

        /// <summary>
        /// [experiment] --experiment spec.json [--world file.rwworld] [--out folder]: every combination of the spec's factors
        /// with its seeded repeats, the metrics reduced per run, statistics per combination. Progress goes to stdout as
        /// "progress n/total", then "ROBOTWIN_EXPERIMENT_DONE folder=…". 0: every run finished (and met its acceptance
        /// criteria); 1: some failed; 2: no start (every problem of the definition listed); 3: every run finished, some missed a criterion.
        /// </summary>
        private static int Experiment(string specPath, string? worldPath, string? outFolder, string? arduinoCli)
        {
            try
            {
                var spec = ExperimentSpec.FromJson(File.ReadAllText(specPath));
                string specDir = Path.GetDirectoryName(Path.GetFullPath(specPath)) ?? ".";
                string? world = worldPath ?? (spec.WorldFile is { Length: > 0 } wf ? (Path.IsPathRooted(wf) ? wf : Path.Combine(specDir, wf)) : null);
                if (world == null || !File.Exists(world))
                {
                    Console.Error.WriteLine("No world file: give --world or the spec's worldFile.");
                    return 2;
                }

                var doc = RobotTwin.CoreSim.Sandbox.WorldDocument.Load(world);
                // [avr-basliksiz] the boards run their code in every run, as in the app (ESP32 and Pico boards idled here too)
                ExperimentRunner.Esp32Builder ??= RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.Builder();
                ExperimentRunner.Rp2040Builder ??= RobotTwin.CoreSim.Firmware.Esp32.Esp32SketchCache.Builder(target: "rp2040");
                ExperimentRunner.AvrBuilder ??= RobotTwin.CoreSim.Firmware.AvrSketchCache.Builder(cli: arduinoCli is { } given ? Path.GetFullPath(given) : null);
                string stem = string.Concat(spec.Name.Split(Path.GetInvalidFileNameChars()));
                string folder = Path.GetFullPath(outFolder ?? Path.Combine(specDir, stem + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
                Directory.CreateDirectory(folder);
                var result = ExperimentRunner.Run(spec, doc, new ConsoleProgress());
                spec.WorldFile = Path.GetFullPath(world);
                result.Save(folder, doc.Title);   // runs.csv, summary.csv, report.md, experiment.json
                Console.WriteLine("ROBOTWIN_EXPERIMENT_DONE folder=" + folder);
                return result.Runs.Exists(r => r.Error.Length > 0) ? 1 : result.HasCriteria && result.AcceptedRuns < result.Runs.Count ? 3 : 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is JsonException || ex is InvalidDataException)
            {
                Console.Error.WriteLine("The experiment could not start: " + RobotTwin.CoreSim.Told.Of(ex).English);
                return 2;
            }
        }

        private sealed class ConsoleProgress : IProgress<(int Done, int Total)>
        {
            public void Report((int Done, int Total) value) => Console.WriteLine($"progress {value.Done}/{value.Total}");
        }

        private static int Batch(ApiSession session, double seconds, double dt)
        {
            int steps = Math.Max(1, (int)Math.Round(seconds / dt));
            var step = (JsonObject)session.Call("sim.step", new JsonObject { ["dt"] = dt, ["steps"] = steps })!;
            var result = new JsonObject
            {
                ["status"] = session.Call("sim.status", null),
                ["step"] = step,
                ["events"] = session.Call("events.poll", new JsonObject { ["max"] = 200 }),
                ["serial"] = session.Call("serial.read", null),
                ["build"] = BuildInfo.ToJson()   // [d12-9] what made it: version, commit, system, runtime
            };
            if (session.ExpectedFaults is { Count: > 0 } expected) result["expected_faults"] = new JsonArray(expected.Select(code => (JsonNode)code).ToArray());   // [ornek-arizasiz] what the example is built to show
            Console.WriteLine(result.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            // 4: the solver halted; 5: a part or a machine failed (a PLC in STOP, a burnt part); 0: neither.
            return session.Runner?.Halted == true ? 4 : session.Runner?.Failed.Count > 0 ? 5 : 0;
        }
    }
}
