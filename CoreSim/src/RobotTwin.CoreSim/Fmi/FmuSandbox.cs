using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.IPC;

namespace RobotTwin.CoreSim.Fmi
{
    /// <summary>[e-ayri-surec] An FMU's process died under it: the simulation goes on, the FMU stops.</summary>
    public sealed class FmuSandboxCrashedException : InvalidOperationException
    {
        public FmuSandboxCrashedException(string turkish, string message) : base(message) => Turkish = turkish;

        /// <summary>The same reason in Turkish: the event's Turkish text had the English one in it.</summary>
        public string Turkish { get; }
    }

    /// <summary>
    /// [e-ayri-surec] An FMU's native binary in a process of its own (RobotWin.Headless --fmu-sandbox): a crash, a hang or a
    /// leak in someone else's binary takes that process down, not the simulation. One line of JSON each way per call; the
    /// inputs set since the last step travel with the step, the outputs come back with it.
    /// </summary>
    public sealed class SandboxedFmuInstance : IFmuInstance
    {
        private readonly Process _process;
        private readonly LineReader _answers;
        private readonly Dictionary<string, double> _pending = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _values = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly string _copy;
        private bool _dead;

        /// <summary>The program that hosts FMUs (RobotWin.Headless); null: beside this one, or ROBOTWIN_HEADLESS.</summary>
        public static string? HostPath { get; set; }

        /// <summary>The time a call may take before the FMU is taken for hung (ms).</summary>
        public static int TimeoutMs { get; set; } = 30_000;

        /// <summary>[e-ayri-surec] The most memory the FMU's process may commit (MB); past it its allocations fail.</summary>
        public static double MemoryLimitMb { get; set; } = 1024;

        private IntPtr _job;

        /// <summary>[e-ayri-surec] The memory limit its process is held to (MB; 0 where none) and its integrity level (0x1000 low; −1 where unknown).</summary>
        public double JobMemoryLimitMb => SandboxSecurity.MemoryLimitMb(_job);

        public int IntegrityLevel => _dead ? -1 : SandboxSecurity.IntegrityLevel(_process);

        /// <summary>[kurulum-arm64] The x64 FMU host on Windows on ARM; null: x64host\ beside this program, or ROBOTWIN_HEADLESS_X64.</summary>
        public static string? X64HostPath { get; set; }

        /// <summary>
        /// [kurulum-arm64] The host for an FMU built for <paramref name="processor"/>: on an ARM64 PC an x64 binary needs the
        /// x64 host (RobotWin.Headless published for win-x64, which the ARM64 install carries in x64host\); otherwise this
        /// process's own (<see cref="FindHost()"/>).
        /// </summary>
        public static string? FindHost(Architecture processor)
        {
            if (processor == RuntimeInformation.ProcessArchitecture) return FindHost();
            if (processor != Architecture.X64) return null;
            foreach (var c in new[] { X64HostPath, Environment.GetEnvironmentVariable("ROBOTWIN_HEADLESS_X64"), Path.Combine(AppContext.BaseDirectory, "x64host", "RobotWin.Headless.exe") })
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            return null;
        }

        public static string? FindHost()
        {
            foreach (var c in new[] { HostPath, Environment.GetEnvironmentVariable("ROBOTWIN_HEADLESS"), Path.Combine(AppContext.BaseDirectory, "RobotWin.Headless.exe"),
                         Path.Combine(AppContext.BaseDirectory, "Headless", "RobotWin.Headless.exe"), Path.Combine(AppContext.BaseDirectory, "RobotWin.Headless") })
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            return null;
        }

        public SandboxedFmuInstance(FmuArchive fmu, byte[] packed, string instanceName) : this(fmu, packed, instanceName, null)
        {
        }

        /// <param name="host">[kurulum-arm64] The host program to start (the x64 one for an x64 FMU on ARM64); null: <see cref="FindHost()"/>.</param>
        public SandboxedFmuInstance(FmuArchive fmu, byte[] packed, string instanceName, string? host)
        {
            Description = fmu.Description;
            host ??= FindHost() ?? throw new FileNotFoundException("FMU sunucusu (RobotWin.Headless) bulunamadı");
            _copy = Path.Combine(Path.GetTempPath(), "robotwin-fmu-" + Guid.NewGuid().ToString("N") + ".fmu");
            File.WriteAllBytes(_copy, packed);
            // [e-ayri-surec] where low integrity is to be had, the host lowers itself and unpacks the FMU where low processes write
            string? low = SandboxSecurity.LowTemp;
            var start = new ProcessStartInfo(host, low != null ? "--fmu-sandbox --low" : "--fmu-sandbox")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                StandardOutputEncoding = new System.Text.UTF8Encoding(false)
            };
            if (low != null)
            {
                start.Environment["TMP"] = low;
                start.Environment["TEMP"] = low;
            }

            SandboxSecurity.Prepare(start, MemoryLimitMb);
            _process = Process.Start(start) ?? throw new InvalidOperationException("FMU sunucusu başlamadı");
            _job = SandboxSecurity.Confine(_process, MemoryLimitMb);   // its memory held, and killed with this process
            _answers = new LineReader(_process.StandardOutput, "FMU sandbox " + _process.Id);   // read off the thread pool
            _process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is { Length: > 0 } line) Say("[süreç] " + line);
            };
            _process.BeginErrorReadLine();
            try
            {
                Call(new JsonObject { ["op"] = "open", ["fmu"] = _copy, ["name"] = instanceName });
            }
            catch
            {
                Dispose();   // [fmu-saglam] one that does not open left its process waiting
                throw;
            }
        }

        /// <summary>One more message, the last 200 kept: an FMU that writes a line a step filled the memory.</summary>
        private void Say(string line)
        {
            lock (Messages)
            {
                Messages.Add(line);
                if (Messages.Count > 200) Messages.RemoveRange(0, Messages.Count - 200);
            }
        }

        /// <summary>
        /// [fmu-saglam] The host's answer in a line, or null when the line is none: a binary's own printf may stand in the same stream,
        /// also in front of an answer. What it printed is one of its messages.
        /// </summary>
        private JsonObject? Answer(string line)
        {
            int at = line.LastIndexOf("{\"ok\":", StringComparison.Ordinal);
            JsonObject? answer = null;
            if (at >= 0)
            {
                try
                {
                    answer = JsonNode.Parse(line.Substring(at)) as JsonObject;
                }
                catch (System.Text.Json.JsonException)
                {
                }
            }

            string printed = (answer == null ? line : line.Substring(0, at)).Trim();
            if (printed.Length > 0) Say("[süreç] " + printed);
            return answer;
        }

        public FmuDescription Description { get; }
        public double Time { get; private set; }
        public List<string> Messages { get; } = new List<string>();
        public int ProcessId => _process.Id;

        private JsonObject Call(JsonObject request)
        {
            if (_dead) throw new FmuSandboxCrashedException("FMU'nun süreci durmuş", "the FMU's process has stopped");
            string? line = null;
            JsonObject? answer = null;
            try
            {
                _process.StandardInput.WriteLine(request.ToJsonString());
                _process.StandardInput.Flush();
                var watch = Stopwatch.StartNew();
                do
                {
                    if (!_answers.TryRead(Math.Max(0, TimeoutMs - (int)Math.Min(int.MaxValue, watch.ElapsedMilliseconds)), out line))
                    {
                        Kill();
                        string waited = (TimeoutMs / 1000.0).ToString("0.#", CultureInfo.InvariantCulture);
                        throw new FmuSandboxCrashedException($"FMU '{request["op"]}' isteğine {waited} s içinde yanıt vermedi ve durduruldu",
                            $"the FMU did not answer '{request["op"]}' in {waited} s and was stopped");
                    }
                }
                while (line != null && (answer = Answer(line)) == null);
            }
            catch (IOException)
            {
                line = null;
            }

            if (answer == null)
            {
                _dead = true;
                _process.WaitForExit(2000);
                string code = _process.HasExited ? "0x" + _process.ExitCode.ToString("X8", CultureInfo.InvariantCulture) : "?";
                bool full = SandboxSecurity.MemoryExceeded(_job);
                string mb = JobMemoryLimitMb.ToString("0", CultureInfo.InvariantCulture);
                string turkish = full ? $"FMU'nun süreci {mb} MB'tan fazla bellek tuttu, '{request["op"]}' sırasında durduruldu"
                    : $"FMU'nun süreci '{request["op"]}' sırasında kapandı (çıkış kodu {code})";
                Say("[ölümcül] " + turkish);
                throw new FmuSandboxCrashedException(turkish, full ? $"the FMU's process held more than {mb} MB and was stopped during '{request["op"]}'"
                    : $"the FMU's process ended during '{request["op"]}' (exit code {code})");
            }

            if (answer["messages"] is JsonArray ms)
                foreach (var m in ms) Say((string?)m ?? string.Empty);
            if ((bool?)answer["ok"] != true)
            {
                string english = (string?)answer["error"] ?? "the FMU refused " + request["op"];
                throw Told.Invalid((string?)answer["error_tr"] ?? english, english);
            }

            if (answer["time"] is JsonValue t) Time = (double)t;
            if (answer["values"] is JsonObject values)
                foreach (var kv in values) _values[kv.Key] = FmuSandboxHost.Number(kv.Value);
            return answer;
        }

        private JsonObject Pending()
        {
            var o = new JsonObject();
            foreach (var kv in _pending) o[kv.Key] = FmuSandboxHost.Said(kv.Value);
            _pending.Clear();
            return o;
        }

        public void Initialise(double startTime, IReadOnlyDictionary<string, double>? values = null)
        {
            if (values != null)
                foreach (var kv in values) _pending[kv.Key] = kv.Value;
            Call(new JsonObject { ["op"] = "init", ["start"] = startTime, ["values"] = Pending() });
        }

        public void Set(FmuVariable v, double value)
        {
            _pending[v.Name] = value;
            _values[v.Name] = value;
        }

        public double Get(FmuVariable v)
        {
            if (_values.TryGetValue(v.Name, out double x)) return x;
            var answer = Call(new JsonObject { ["op"] = "get", ["name"] = v.Name });
            return FmuSandboxHost.Number(answer["value"]);
        }

        public void Step(double h) => Call(new JsonObject { ["op"] = "step", ["h"] = h, ["values"] = Pending() });

        private void Kill()
        {
            _dead = true;
            try
            {
                if (!_process.HasExited) _process.Kill();
            }
            catch (InvalidOperationException)
            {
            }
        }

        public void Dispose()
        {
            if (!_dead)
            {
                try
                {
                    _process.StandardInput.WriteLine(new JsonObject { ["op"] = "close" }.ToJsonString());
                    _process.StandardInput.Flush();
                    if (!_process.WaitForExit(2000)) Kill();
                }
                catch (IOException)
                {
                }
            }

            Kill();
            SandboxSecurity.Release(_job);
            _job = IntPtr.Zero;
            _process.Dispose();
            try
            {
                File.Delete(_copy);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>[e-ayri-surec] The FMU host's side: one FMU in this process, its calls answered line by line.</summary>
    public static class FmuSandboxHost
    {
        public static int Serve(TextReader input, TextWriter output)
        {
            IFmuInstance? fmu = null;
            try
            {
                string? line;
                while ((line = input.ReadLine()) != null)
                {
                    var request = JsonNode.Parse(line)!.AsObject();
                    var answer = new JsonObject { ["ok"] = true };
                    try
                    {
                        switch ((string?)request["op"])
                        {
                            case "open":
                                fmu = FmuInstance.Open(FmuArchive.Open((string)request["fmu"]!), (string?)request["name"] ?? "fmu");
                                break;
                            case "init":
                                Need(fmu).Initialise((double)request["start"]!, Values(request));
                                Report(fmu!, answer);
                                break;
                            case "step":
                                foreach (var kv in Values(request)) Need(fmu).Set(Var(fmu!, kv.Key), kv.Value);
                                Need(fmu).Step((double)request["h"]!);
                                Report(fmu!, answer);
                                break;
                            case "get":
                                answer["value"] = Said(Need(fmu).Get(Var(fmu!, (string)request["name"]!)));
                                break;
                            case "close":
                                fmu?.Dispose();
                                fmu = null;
                                output.WriteLine(answer.ToJsonString());
                                output.Flush();
                                return 0;
                            default:
                                throw new InvalidOperationException("unknown op " + request["op"]);
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is InvalidDataException || ex is FormatException
                        || ex is NotSupportedException || ex is UnauthorizedAccessException)
                    {
                        var told = Told.Of(ex);
                        answer["ok"] = false;
                        answer["error"] = told.English;
                        answer["error_tr"] = told.Turkish;
                    }

                    if (fmu != null && fmu.Messages.Count > 0)
                    {
                        answer["messages"] = new JsonArray(fmu.Messages.Select(m => (JsonNode)m).ToArray());
                        fmu.Messages.Clear();   // [fmu-saglam] counted from the first, none came after the 200th: the list keeps no more
                    }

                    output.WriteLine(answer.ToJsonString());
                    output.Flush();
                }

                return 0;
            }
            finally
            {
                fmu?.Dispose();
            }
        }

        private static IFmuInstance Need(IFmuInstance? fmu) => fmu ?? throw new InvalidOperationException("no FMU is open");

        private static FmuVariable Var(IFmuInstance fmu, string name) => fmu.Description.Find(name) ?? throw new ArgumentException("no variable " + name);

        private static Dictionary<string, double> Values(JsonObject request)
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            if (request["values"] is JsonObject o)
                foreach (var kv in o) d[kv.Key] = Number(kv.Value);
            return d;
        }

        /// <summary>[fmu-saglam] A value as JSON, which has no "not a number" and no infinity: those go as text (an output of NaN ended the FMU's process).</summary>
        internal static JsonNode Said(double x) =>
            double.IsNaN(x) || double.IsInfinity(x) ? JsonValue.Create(x.ToString(CultureInfo.InvariantCulture))! : JsonValue.Create(x);

        internal static double Number(JsonNode? node) =>
            node is JsonValue v && v.TryGetValue(out string? text) ? double.Parse(text, CultureInfo.InvariantCulture) : (double)node!;

        private static void Report(IFmuInstance fmu, JsonObject answer)
        {
            answer["time"] = fmu.Time;
            var values = new JsonObject();
            foreach (var v in fmu.Description.Outputs.Where(v => v.Type != FmuType.String)) values[v.Name] = Said(fmu.Get(v));
            answer["values"] = values;
        }
    }
}
