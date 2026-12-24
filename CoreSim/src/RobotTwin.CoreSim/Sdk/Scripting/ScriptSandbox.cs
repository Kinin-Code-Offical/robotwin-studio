using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Fmi;
using RobotTwin.CoreSim.IPC;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sdk;

namespace RobotTwin.CoreSim.Sdk.Scripting
{
    /// <summary>
    /// [e-ayri-surec] C# behaviour scripts in a process of their own (RobotWin.Headless --script-sandbox), as an FMU's binary:
    /// held in a job object (its memory limited, killed with this process) and, where it can be had, at low integrity (it cannot
    /// write the user's files). The scripts' types are still listed in this process, but they are made and run only there.
    /// Every call of a behaviour (start, step, after the step, stop) takes the world as it is now (the bodies, the joints, the
    /// air, gravity, the behaviour's random stream) there; what the script asks of the world (raycasts, the wind at a point, a
    /// circuit's voltage or signal, a published value) is answered from here while it runs, and what it does (forces, torques,
    /// teleports, joint settings, published values, log lines) comes back and is done here in its order, so a script runs as it
    /// would in this process. A body's <c>Object</c> and a circuit's devices are not reachable from there. [betik-ayri] A script's
    /// force fields and wind sources are made and run there too, and what it prints is its log.
    /// </summary>
    public sealed class ScriptSandbox : IDisposable
    {
        /// <summary>How long one call may run before the process is stopped (an endless loop).</summary>
        public static int TimeoutMs { get; set; } = 5000;

        /// <summary>
        /// How long the calls may take until the process has answered its first script call: starting a .NET process, loading
        /// the scripts' assembly and compiling their code takes seconds on a busy or slow machine, and that is no endless loop.
        /// </summary>
        public static int StartTimeoutMs { get; set; } = 60000;

        public static double MemoryLimitMb { get; set; } = 1024;

        private const int MostMessages = 200;

        private readonly object _gate = new object();
        private readonly Process _process;
        private readonly LineReader _answers;
        private IntPtr _job;
        private bool _dead;
        private int _next;
        private bool _warm;

        public ScriptSandbox()
        {
            string host = SandboxedFmuInstance.FindHost() ?? throw new FileNotFoundException("the script host (RobotWin.Headless) is not here");
            string? low = SandboxSecurity.LowTemp;
            var start = new ProcessStartInfo(host, low != null ? "--script-sandbox --low" : "--script-sandbox")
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
            _process = Process.Start(start) ?? throw new InvalidOperationException("the script host did not start");
            _job = SandboxSecurity.Confine(_process, MemoryLimitMb);
            _answers = new LineReader(_process.StandardOutput, "Script sandbox " + _process.Id);
            _process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is { Length: > 0 } line) Say(line);
                else if (e.Data == null) _saidAll.Set();
            };
            _process.BeginErrorReadLine();
            Exchange(new JsonObject { ["op"] = "hello" }, null);
        }

        private readonly System.Threading.ManualResetEventSlim _saidAll = new System.Threading.ManualResetEventSlim();   // (not disposed: the reader may set it after us)

        /// <summary>What the process said beside its answers (a native library's own output, the runtime's last words): the last 200 lines.</summary>
        public List<string> Messages { get; } = new List<string>();

        private void Say(string line)
        {
            lock (Messages)
            {
                if (Messages.Count >= MostMessages) Messages.RemoveAt(0);
                Messages.Add(line);
            }
        }

        public int ProcessId => _process.Id;

        public int IntegrityLevel => _dead ? -1 : SandboxSecurity.IntegrityLevel(_process);

        public double JobMemoryLimitMb => SandboxSecurity.MemoryLimitMb(_job);

        public bool Alive => !_dead;

        /// <summary>
        /// [betik-ayri] The first values of the parameters of an assembly's types (type, parameter, value). A constructor may work them out, so
        /// the types are made for it, in a process of their own.
        /// </summary>
        public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> FirstValues(string assemblyPath)
        {
            using var box = new ScriptSandbox();
            var answer = box.Exchange(new JsonObject { ["op"] = "describe", ["assembly"] = Path.GetFullPath(assemblyPath) }, null);
            var all = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
            if (answer["types"] is JsonObject types)
                foreach (var type in types)
                    all[type.Key] = (type.Value as JsonObject ?? new JsonObject()).ToDictionary(kv => kv.Key, kv => (string?)kv.Value ?? "", StringComparer.Ordinal);
            return all;
        }

        /// <summary>A script's type made there: a behaviour, a force field or a wind source, with its parameters (a field with its place too).</summary>
        /// <param name="told">What it warned of and what it printed while it was made (true: a warning).</param>
        internal ScriptThing Create(SdkTypeInfo info, IReadOnlyDictionary<string, string> parameters, ForceFieldSpec? field = null, Action<string, bool>? told = null)
        {
            int id = ++_next;
            var request = new JsonObject
            {
                ["op"] = "create", ["id"] = id, ["assembly"] = info.AssemblyPath ?? info.Type.Assembly.Location, ["type"] = info.Type.FullName, ["params"] = Params(parameters)
            };
            if (field != null) request["spec"] = JsonSerializer.SerializeToNode(field, SpecJson);
            var answer = Exchange(request, null);
            if (answer["logs"] is JsonArray logs)
                foreach (var l in logs.OfType<JsonObject>()) told?.Invoke((string?)l["msg"] ?? "", (string?)l["level"] == "warn");
            return new ScriptThing(id, (bool?)answer["after"] == true, (bool?)answer["field"] == true, (bool?)answer["wind"] == true);
        }

        internal static readonly JsonSerializerOptions SpecJson = new JsonSerializerOptions { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

        /// <summary>One call of a behaviour there, the world taken from <paramref name="ctx"/> and what it did done on it.</summary>
        public void Run(int id, string hook, IBehaviorContext ctx, double dt)
        {
            var answer = Run(Request(id, hook, ctx, dt), ctx);
            if (answer["error"] is JsonValue e) throw new ScriptSandboxException((string)e!, (string)e!);
        }

        /// <summary>
        /// [betik-ayri] A force field on the bodies <paramref name="on"/>, in their order: its forces are done on them as it gave them. What went
        /// wrong is told body by body (null: the force was not a number), <paramref name="most"/> times.
        /// </summary>
        internal void Field(int id, IBehaviorContext ctx, double dt, IEnumerable<string> on, int most, Action<string, string?> failed)
        {
            var request = Request(id, "field", ctx, dt);
            request["on"] = new JsonArray(on.Select(b => (JsonNode)b).ToArray());
            request["most"] = most;
            var answer = Run(request, ctx);
            if (answer["failed"] is JsonArray all)
                foreach (var f in all.OfType<JsonObject>()) failed((string)f["b"]!, (string?)f["error"]);
            if (answer["error"] is JsonValue e) throw new ScriptSandboxException((string)e!, (string)e!);
        }

        /// <summary>[betik-ayri] A wind source's air velocity at a point.</summary>
        internal Vec3 Wind(int id, Vec3 point, double time) =>
            P(Exchange(new JsonObject { ["op"] = "wind", ["id"] = id, ["p"] = V(point), ["t"] = AnswerStream.Said(time) }, null)["v"]);

        private static JsonObject Request(int id, string hook, IBehaviorContext ctx, double dt) =>
            new JsonObject
            {
                ["op"] = "run", ["id"] = id, ["hook"] = hook, ["t"] = ctx.Time, ["dt"] = dt, ["step"] = ctx.StepIndex,
                ["g"] = V(ctx.Gravity), ["air"] = V(new Vec3(ctx.Air.Density, ctx.Air.TemperatureC, ctx.Air.Pressure)),
                ["self"] = ctx.Self?.Id, ["rnd"] = Rnd(ctx.Random), ["params"] = Params(ctx.Parameters),
                ["bodies"] = new JsonArray(ctx.Bodies.Select(b => (JsonNode)BodyJson(b)).ToArray()),
                ["joints"] = new JsonArray(ctx.Joints.Select(j => (JsonNode)JointJson(j)).ToArray())
            };

        private JsonObject Run(JsonObject request, IBehaviorContext ctx)
        {
            var answer = Exchange(request, ctx);
            if (answer["rnd"] is JsonArray r) SetRnd(ctx.Random, r);
            Do(ctx, answer);
            return answer;
        }

        /// <summary>What the script did and said up to a message, done and told here.</summary>
        private static void Do(IBehaviorContext ctx, JsonObject message)
        {
            if (message["cmds"] is JsonArray cmds) Apply(ctx, cmds);
            if (message["logs"] is JsonArray logs)
                foreach (var l in logs.OfType<JsonObject>())
                {
                    if ((string?)l["level"] == "warn") ctx.Warn((string?)l["msg"] ?? "");
                    else ctx.Log((string?)l["msg"] ?? "");
                }
        }

        private JsonObject Exchange(JsonObject request, IBehaviorContext? ctx)
        {
            // one conversation at a time; within one, the world may ask for a script's wind to answer another script (the same thread)
            lock (_gate) return Talk(request, ctx);
        }

        private JsonObject Talk(JsonObject request, IBehaviorContext? ctx)
        {
            if (_dead) throw new ScriptSandboxException("betiklerin süreci durmuş", "the scripts' process has stopped");
            try
            {
                _process.StandardInput.WriteLine(request.ToJsonString());
                _process.StandardInput.Flush();
                var watch = Stopwatch.StartNew();
                int limit = _warm ? TimeoutMs : Math.Max(TimeoutMs, StartTimeoutMs);
                while (true)
                {
                    // read on a thread of its own: a read finishing on the thread pool waited out the limit while the world's
                    // physics kept the pool busy, and the script was stopped with its answer already in the pipe
                    if (!_answers.TryRead(Math.Max(1, limit - (int)watch.ElapsedMilliseconds), out string? line))
                    {
                        Kill();
                        string what = (string?)(request["hook"] ?? request["op"]) ?? "", within = (limit / 1000.0).ToString("0.#", CultureInfo.InvariantCulture);
                        throw new ScriptSandboxException($"betik {within} saniyede bitmedi ({what}) ve betiklerin süreci durduruldu", $"the script did not finish {what} in {within} s and its process was stopped");
                    }

                    if (line == null)
                    {
                        _dead = true;
                        _process.WaitForExit(2000);
                        _saidAll.Wait(2000);   // the process has ended, its last words may still be on their way
                        string code = _process.HasExited ? "0x" + _process.ExitCode.ToString("X8", CultureInfo.InvariantCulture) : "?";
                        string limitMb = JobMemoryLimitMb.ToString("0", CultureInfo.InvariantCulture), why = LastWords();
                        throw SandboxSecurity.MemoryExceeded(_job)
                            ? new ScriptSandboxException($"betiklerin süreci {limitMb} MB'tan çok bellek tuttu ve durduruldu", $"the scripts' process held more than {limitMb} MB and was stopped")
                            : new ScriptSandboxException($"betiklerin süreci sona erdi (çıkış kodu {code}{why})", $"the scripts' process ended (exit code {code}{why})");
                    }

                    var msg = AnswerStream.Read(line, out string printed, "{\"ok\":", "{\"req\":");
                    if (printed.Length > 0) Say(printed);
                    if (msg == null) continue;
                    if (msg["req"] is JsonValue req)
                    {
                        // the script asks of the world while it runs, of the world as what it did so far left it
                        JsonObject reply;
                        try
                        {
                            if (ctx != null) Do(ctx, msg);
                            reply = ctx != null ? Answer((string)req!, msg, ctx) : new JsonObject();
                        }
                        catch (Exception ex) when (!_dead)
                        {
                            reply = new JsonObject { ["error"] = ex.GetType().Name + ": " + Told.Of(ex).Turkish };   // the script's own to catch, as it would be here
                        }

                        _process.StandardInput.WriteLine(reply.ToJsonString());
                        _process.StandardInput.Flush();
                        continue;
                    }

                    if ((bool?)msg["ok"] != true && msg["fatal"] is JsonValue f) throw new ScriptSandboxException((string)f!, (string)f!);
                    if ((string?)request["op"] == "run") _warm = true;
                    return msg;
                }
            }
            catch (IOException ex)
            {
                _dead = true;
                throw new ScriptSandboxException("betiklerin sürecine ulaşılamıyor: " + Told.Of(ex).Turkish, "the scripts' process cannot be reached: " + Told.Of(ex).English);
            }
        }

        /// <summary>What the runtime said as the process ended: an exception on a thread of the script's own, a stack that ran over.</summary>
        private string LastWords()
        {
            for (int i = 0; i < 25; i++)
            {
                lock (Messages)
                {
                    string? word = Messages.LastOrDefault(m => m.StartsWith("Unhandled exception. ", StringComparison.Ordinal) || m.StartsWith("Stack overflow", StringComparison.Ordinal));
                    if (word != null) return ": " + word.Replace("Unhandled exception. ", "");
                }

                System.Threading.Thread.Sleep(20);   // (its last lines may still be on their way)
            }

            return "";
        }

        private static JsonObject Answer(string req, JsonObject msg, IBehaviorContext ctx)
        {
            switch (req)
            {
                case "ray":
                {
                    var ignore = msg["ignore"] is JsonValue iv ? ctx.Body((string)iv!) : null;
                    bool hit = ctx.Raycast(P(msg["o"]), P(msg["d"]), AnswerStream.Number(msg["max"]), out var h, ignore);
                    return new JsonObject { ["hit"] = hit, ["dist"] = AnswerStream.Said(h.Distance), ["p"] = V(h.Point), ["n"] = V(h.Normal), ["body"] = h.Body?.Id };
                }

                case "wind":
                    return new JsonObject { ["v"] = V(ctx.Air.WindAt(P(msg["p"]))) };
                case "volt":
                    return new JsonObject { ["v"] = AnswerStream.Said(ctx.Circuit.Voltage((string)msg["obj"]!, (string)msg["pin"]!)), ["available"] = ctx.Circuit.Available };
                case "signal":
                    return new JsonObject { ["v"] = AnswerStream.Said(ctx.Circuit.Signal((string)msg["key"]!)), ["available"] = ctx.Circuit.Available };
                case "read":
                    return new JsonObject { ["v"] = AnswerStream.Said(ctx.Read((string)msg["name"]!)) };
                default:
                    return new JsonObject();
            }
        }

        /// <summary>What the script did, done here in its order.</summary>
        private static void Apply(IBehaviorContext ctx, JsonArray cmds)
        {
            foreach (var c in cmds.OfType<JsonObject>())
            {
                string k = (string)c["k"]!;
                if (k == "pub")
                {
                    ctx.Publish((string)c["name"]!, AnswerStream.Number(c["x"]));
                    continue;
                }

                if (c["b"] is JsonValue bv)
                {
                    var b = ctx.Body((string)bv!);
                    if (b == null) continue;
                    switch (k)
                    {
                        case "f": b.ApplyForce(P(c["v"])); break;
                        case "fp": b.ApplyForceAtPoint(P(c["v"]), P(c["p"])); break;
                        case "lf": b.ApplyLocalForce(P(c["v"]), P(c["p"])); break;
                        case "t": b.ApplyTorque(P(c["v"])); break;
                        case "tp": b.Teleport(P(c["p"]), Q(c["q"])); break;
                        case "sv": b.SetVelocity(P(c["v"]), P(c["w"])); break;
                        case "kin": b.IsKinematic = (bool)c["x"]!; break;
                        case "drag": b.DragArea = P(c["v"]); break;
                    }
                }
                else if (c["j"] is JsonValue jv)
                {
                    var j = ctx.Joint((string)jv!);
                    if (j == null) continue;
                    double x = AnswerStream.Number(c["x"]);
                    switch (k)
                    {
                        case "mt": j.MotorTorque = x; break;
                        case "drive": j.Drive = (JointDrive)(int)x; break;
                        case "ta": j.TargetAngle = x; break;
                        case "ts": j.TargetSpeed = x; break;
                        case "st": j.Stiffness = x; break;
                        case "dm": j.Damping = x; break;
                        case "mx": j.MaxTorque = x; break;
                    }
                }
            }
        }

        private static JsonObject Params(IReadOnlyDictionary<string, string> ps)
        {
            var o = new JsonObject();
            foreach (var kv in ps) o[kv.Key] = kv.Value;
            return o;
        }

        internal static JsonArray V(Vec3 v) => new JsonArray(AnswerStream.Said(v.X), AnswerStream.Said(v.Y), AnswerStream.Said(v.Z));

        internal static Vec3 P(JsonNode? n) =>
            n is JsonArray a && a.Count == 3 ? new Vec3(AnswerStream.Number(a[0]), AnswerStream.Number(a[1]), AnswerStream.Number(a[2])) : Vec3.Zero;

        internal static JsonArray V(Quat q) => new JsonArray(AnswerStream.Said(q.W), AnswerStream.Said(q.X), AnswerStream.Said(q.Y), AnswerStream.Said(q.Z));

        internal static Quat Q(JsonNode? n) =>
            n is JsonArray a && a.Count == 4 ? new Quat(AnswerStream.Number(a[0]), AnswerStream.Number(a[1]), AnswerStream.Number(a[2]), AnswerStream.Number(a[3])) : Quat.Identity;

        internal static JsonArray Rnd(SdkRandom r)
        {
            var (state, spare, has) = r.State;
            return new JsonArray(state.ToString(CultureInfo.InvariantCulture), spare, has, r.Seed.ToString(CultureInfo.InvariantCulture));
        }

        internal static void SetRnd(SdkRandom r, JsonArray a) =>
            r.State = (ulong.Parse((string)a[0]!, CultureInfo.InvariantCulture), (double)a[1]!, (bool)a[2]!);

        private static JsonObject BodyJson(ISimBody b) => new JsonObject
        {
            ["id"] = b.Id, ["name"] = b.Name, ["static"] = b.IsStatic, ["kin"] = b.IsKinematic, ["m"] = AnswerStream.Said(b.Mass), ["I"] = V(b.Inertia),
            ["p"] = V(b.Position), ["q"] = V(b.Orientation), ["v"] = V(b.Velocity),
            ["w"] = V(b.AngularVelocity), ["vol"] = AnswerStream.Said(b.Volume), ["mat"] = b.Material, ["drag"] = V(b.DragArea), ["sdk"] = V(b.LastSdkForce)
        };

        private static JsonObject JointJson(ISimJoint j) => new JsonObject
        {
            ["id"] = j.Id, ["kind"] = (int)j.Kind, ["a"] = AnswerStream.Said(j.Angle), ["s"] = AnswerStream.Said(j.Speed), ["broken"] = j.Broken, ["axis"] = V(j.Axis), ["anchor"] = V(j.Anchor),
            ["mt"] = AnswerStream.Said(j.MotorTorque), ["drive"] = (int)j.Drive, ["ta"] = AnswerStream.Said(j.TargetAngle), ["ts"] = AnswerStream.Said(j.TargetSpeed),
            ["st"] = AnswerStream.Said(j.Stiffness), ["dm"] = AnswerStream.Said(j.Damping), ["mx"] = AnswerStream.Said(j.MaxTorque), ["rf"] = V(j.ReactionForce), ["rt"] = V(j.ReactionTorque), ["parent"] = j.Parent?.Id, ["child"] = j.Child.Id
        };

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
        }
    }

    public sealed class ScriptSandboxException : Exception
    {
        public ScriptSandboxException(string turkish, string english) : base(turkish) => Data["english"] = english;
    }

    /// <summary>[betik-ayri] A script's type made in the scripts' process: its number there, and what it can do.</summary>
    internal readonly struct ScriptThing
    {
        public ScriptThing(int id, bool after, bool field, bool wind) => (Id, After, Field, Wind) = (id, after, field, wind);

        public int Id { get; }
        public bool After { get; }
        public bool Field { get; }
        public bool Wind { get; }
    }

    /// <summary>[e-ayri-surec] A script behaviour that runs in the scripts' process: each of its calls goes there.</summary>
    internal sealed class RemoteBehavior : IWorldBehavior, IAfterStep
    {
        private readonly ScriptSandbox _box;
        private readonly int _id;

        public RemoteBehavior(ScriptSandbox box, int id, bool after)
        {
            _box = box;
            _id = id;
            HasAfter = after;
        }

        public bool HasAfter { get; }

        public void OnStart(IBehaviorContext ctx) => _box.Run(_id, "start", ctx, ctx.Dt);

        public void OnStep(IBehaviorContext ctx, double dt) => _box.Run(_id, "step", ctx, dt);

        public void OnAfterStep(IBehaviorContext ctx, double dt)
        {
            if (HasAfter) _box.Run(_id, "after", ctx, dt);
        }

        public void OnStop(IBehaviorContext ctx) => _box.Run(_id, "stop", ctx, ctx.Dt);
    }

    /// <summary>
    /// [e-ayri-surec] The scripts' process: it loads each script's assembly, makes its behaviours, force fields and wind sources with
    /// their parameters and runs their calls on the world it is sent, asking back for what it cannot know.
    /// </summary>
    public static class ScriptSandboxHost
    {
        public static int Serve(TextReader input, TextWriter output)
        {
            // [betik-saglam] the streams are the conversation's: a script prints to its log and has nothing to read
            Console.SetIn(TextReader.Null);
            ScriptConsole.Listen(Console.Error);
            var host = new Host(input, output);
            while (input.ReadLine() is { } line)
                if (!host.Do(line)) return 0;
            return 0;
        }

        private static string Describe(Exception ex) => WorldSdkRuntime.Describe(ex);

        /// <summary>Lines of a log, as they go back; no more of them in one message than the world shows of a script in a whole run.</summary>
        private static void Note(JsonArray logs, string text, bool warning)
        {
            if (logs.Count <= 200) logs.Add(new JsonObject { ["level"] = warning ? "warn" : "info", ["msg"] = text });
        }

        /// <summary>What was made here, and the conversation about it.</summary>
        private sealed class Host
        {
            private readonly TextReader _in;
            private readonly TextWriter _out;
            private readonly Dictionary<int, object> _made = new Dictionary<int, object>();
            private readonly Dictionary<string, Assembly> _loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
            private readonly BehaviorRegistry _registry = new BehaviorRegistry();

            public Host(TextReader input, TextWriter output)
            {
                _in = input;
                _out = output;
            }

            /// <summary>One request, done and answered; false: it was the last.</summary>
            public bool Do(string line)
            {
                JsonObject request;
                try
                {
                    request = JsonNode.Parse(line)!.AsObject();
                }
                catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException)
                {
                    Send(new JsonObject { ["ok"] = false, ["fatal"] = "a request that is not JSON" });
                    return true;
                }

                return Do(request);
            }

            private bool Do(JsonObject request)
            {
                string op = (string?)request["op"] ?? "";
                if (op == "close") return false;
                JsonObject answer;
                try
                {
                    answer = op switch
                    {
                        "hello" => new JsonObject { ["ok"] = true, ["pid"] = Process.GetCurrentProcess().Id },
                        "describe" => First((string)request["assembly"]!),
                        "create" => Create(request),
                        "wind" => new JsonObject { ["ok"] = true, ["v"] = ScriptSandbox.V(((IWindSource)Made(request)).WindAt(ScriptSandbox.P(request["p"]), AnswerStream.Number(request["t"]))) },
                        "run" => Run(request),
                        _ => new JsonObject { ["ok"] = false, ["fatal"] = "a request that is not known: " + op }
                    };
                }
                catch (Exception ex)
                {
                    answer = new JsonObject { ["ok"] = false, ["fatal"] = Describe(ex) };
                }

                Send(answer);
                return true;
            }

            public void Send(JsonObject o)
            {
                _out.WriteLine(o.ToJsonString());
                _out.Flush();
            }

            /// <summary>
            /// What the script asks of the world, answered. What it did and said so far goes along, so the answer is of the world as it left
            /// it. The world may ask for a script's wind on the way to its answer.
            /// </summary>
            public JsonObject Ask(JsonObject request)
            {
                Send(request);
                while (true)
                {
                    string line = _in.ReadLine() ?? throw new IOException("the world has gone");
                    var reply = JsonNode.Parse(line)!.AsObject();
                    if (reply["op"] != null)
                    {
                        if (!Do(reply)) throw new IOException("the world has gone");
                        continue;
                    }

                    if (reply["error"] is JsonValue e) throw new InvalidOperationException((string)e!);
                    return reply;
                }
            }

            private object Made(JsonObject request) => _made[(int)request["id"]!];

            private Assembly Load(string path)
            {
                if (!_loaded.TryGetValue(path, out var asm)) _loaded[path] = asm = Assembly.LoadFrom(path);
                return asm;
            }

            private JsonObject First(string path)
            {
                var types = new JsonObject();
                foreach (var info in new BehaviorRegistry().Register(Load(path), PluginManifest.ForAssembly(path, BehaviorRegistry.ScriptId)))
                {
                    var values = new JsonObject();
                    foreach (var p in info.Parameters) values[p.Name] = p.DefaultText;
                    types[info.Type.FullName ?? info.Type.Name] = values;
                }

                return new JsonObject { ["ok"] = true, ["types"] = types };
            }

            private JsonObject Create(JsonObject request)
            {
                var type = Load((string)request["assembly"]!).GetType((string)request["type"]!, true)!;
                var logs = new JsonArray();
                object made;
                using (ScriptConsole.Enter((text, error) => Note(logs, text, error)))
                {
                    var values = Texts(request["params"]);
                    made = BehaviorRegistry.Create(_registry.RegisterType(type, BehaviorRegistry.ScriptId), values, w => Note(logs, w, true));
                    if (made is ForceField f && request["spec"] is JsonObject o)
                    {
                        var spec = o.Deserialize<ForceFieldSpec>(ScriptSandbox.SpecJson)!;
                        spec.Parameters = values;
                        f.Configure(values, spec);
                    }
                }

                _made[(int)request["id"]!] = made;
                bool after = made is IAfterStep || (made is WorldBehavior && made.GetType().GetMethod(nameof(WorldBehavior.OnAfterStep))!.DeclaringType != typeof(WorldBehavior));
                return new JsonObject { ["ok"] = true, ["after"] = after, ["field"] = made is IForceField, ["wind"] = made is IWindSource, ["logs"] = logs };
            }

            private JsonObject Run(JsonObject request)
            {
                var ctx = new RemoteContext(request, this);
                var answer = new JsonObject();
                try
                {
                    using var printed = ScriptConsole.Enter(ctx.Say);
                    object made = Made(request);
                    double dt = (double)request["dt"]!;
                    switch ((string?)request["hook"])
                    {
                        case "start": ((IWorldBehavior)made).OnStart(ctx); break;
                        case "step": ((IWorldBehavior)made).OnStep(ctx, dt); break;
                        case "after":
                            if (made is IAfterStep a) a.OnAfterStep(ctx, dt);
                            else if (made is WorldBehavior wb) wb.OnAfterStep(ctx, dt);
                            break;
                        case "stop": ((IWorldBehavior)made).OnStop(ctx); break;
                        case "field": answer["failed"] = Field((IForceField)made, ctx, (JsonArray)request["on"]!, (int)request["most"]!); break;
                    }
                }
                catch (Exception ex)
                {
                    answer["error"] = Describe(ex);
                }

                // (first, so the world knows the message by its beginning)
                var all = new JsonObject { ["ok"] = answer["error"] == null, ["rnd"] = ScriptSandbox.Rnd(ctx.Random) };
                ctx.HandOver(all);
                foreach (var kv in answer.ToList())
                {
                    answer.Remove(kv.Key);
                    all[kv.Key] = kv.Value;
                }

                return all;
            }

            /// <summary>The field's force on each body, in order, as the world would do it (WorldSdkRuntime's field runner).</summary>
            private static JsonArray Field(IForceField field, RemoteContext ctx, JsonArray on, int most)
            {
                var failed = new JsonArray();
                foreach (var id in on)
                {
                    if (failed.Count >= most) break;
                    if (ctx.Body((string)id!) is not { } b) continue;
                    try
                    {
                        if (!field.Affects(b)) continue;
                        var (f, t) = field.Evaluate(b, ctx);
                        if (!WorldSdkRuntime.Finite(f) || !WorldSdkRuntime.Finite(t))
                        {
                            failed.Add(new JsonObject { ["b"] = b.Id });
                            continue;
                        }

                        if (f.LengthSquared > 0) b.ApplyForce(f);
                        if (t.LengthSquared > 0) b.ApplyTorque(t);
                    }
                    catch (Exception ex)
                    {
                        failed.Add(new JsonObject { ["b"] = b.Id, ["error"] = Describe(ex) });
                    }
                }

                return failed;
            }
        }

        private static Dictionary<string, string> Texts(JsonNode? node)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (node is JsonObject o)
                foreach (var kv in o)
                    values[kv.Key] = (string?)kv.Value ?? "";
            return values;
        }

        /// <summary>The world as it was sent, what the script does to it written down, what it asks asked of the host.</summary>
        private sealed class RemoteContext : IBehaviorContext, IAirState, ICircuitAccess
        {
            private readonly Host _host;
            private readonly List<RemoteBody> _bodies;
            private readonly List<RemoteJoint> _joints;
            private readonly double _rho, _tc, _p;

            public RemoteContext(JsonObject r, Host host)
            {
                _host = host;
                Time = (double)r["t"]!;
                Dt = (double)r["dt"]!;
                StepIndex = (long)r["step"]!;
                Gravity = ScriptSandbox.P(r["g"]);
                var air = ScriptSandbox.P(r["air"]);
                (_rho, _tc, _p) = (air.X, air.Y, air.Z);
                var rnd = (JsonArray)r["rnd"]!;
                Random = new SdkRandom(long.Parse((string)rnd[3]!, CultureInfo.InvariantCulture));
                ScriptSandbox.SetRnd(Random, rnd);
                _bodies = ((JsonArray)r["bodies"]!).OfType<JsonObject>().Select(b => new RemoteBody(this, b)).ToList();
                _joints = ((JsonArray)r["joints"]!).OfType<JsonObject>().Select(j => new RemoteJoint(this, j)).ToList();
                Self = r["self"] is JsonValue s ? Body((string)s!) : null;
                Parameters = Texts(r["params"]);
            }

            private JsonArray _commands = new JsonArray(), _logs = new JsonArray();

            /// <summary>What the script did and said since the last message, put into this one.</summary>
            public void HandOver(JsonObject message)
            {
                if (_commands.Count > 0) message["cmds"] = _commands;
                if (_logs.Count > 0) message["logs"] = _logs;
                (_commands, _logs) = (new JsonArray(), new JsonArray());
            }

            public void Say(string text, bool warning) => Note(_logs, text, warning);

            public double Time { get; }
            public double Dt { get; }
            public long StepIndex { get; }
            public ISimBody? Self { get; }
            public IReadOnlyList<ISimBody> Bodies => _bodies;

            public ISimBody? Body(string idOrName) =>
                _bodies.FirstOrDefault(b => string.Equals(b.Id, idOrName, StringComparison.OrdinalIgnoreCase))
                ?? _bodies.FirstOrDefault(b => string.Equals(b.Name, idOrName, StringComparison.OrdinalIgnoreCase));

            public IReadOnlyList<ISimJoint> Joints => _joints;
            public ISimJoint? Joint(string id) => _joints.FirstOrDefault(j => string.Equals(j.Id, id, StringComparison.OrdinalIgnoreCase));
            public IAirState Air => this;
            public Vec3 Gravity { get; }
            public ICircuitAccess Circuit => this;
            public IReadOnlyDictionary<string, string> Parameters { get; }

            public double Param(string name, double fallback) =>
                Parameters.TryGetValue(name, out var t) && BehaviorRegistry.TryParse(t, typeof(double), out var v) && v is double d ? d : fallback;
            public SdkRandom Random { get; }

            public void Publish(string name, double value) => Do(new JsonObject { ["k"] = "pub", ["name"] = name, ["x"] = AnswerStream.Said(value) });

            public double Read(string name) => AnswerStream.Number(Ask(new JsonObject { ["req"] = "read", ["name"] = name })["v"]);

            public bool Raycast(Vec3 origin, Vec3 direction, double maxDistance, out RayHit hit, ISimBody? ignore = null)
            {
                var a = Ask(new JsonObject { ["req"] = "ray", ["o"] = ScriptSandbox.V(origin), ["d"] = ScriptSandbox.V(direction), ["max"] = AnswerStream.Said(maxDistance), ["ignore"] = ignore?.Id });
                hit = new RayHit
                {
                    Distance = AnswerStream.Number(a["dist"]), Point = ScriptSandbox.P(a["p"]), Normal = ScriptSandbox.P(a["n"]),
                    Body = a["body"] is JsonValue b ? Body((string)b!) : null
                };
                return (bool)a["hit"]!;
            }

            public void Log(string message) => Say(message, false);

            public void Warn(string message) => Say(message, true);

            double IAirState.Density => _rho;
            double IAirState.TemperatureC => _tc;
            double IAirState.Pressure => _p;
            Vec3 IAirState.WindAt(Vec3 point) => ScriptSandbox.P(Ask(new JsonObject { ["req"] = "wind", ["p"] = ScriptSandbox.V(point) })["v"]);

            bool ICircuitAccess.Available => (bool?)Ask(new JsonObject { ["req"] = "signal", ["key"] = "" })["available"] ?? false;

            double ICircuitAccess.Voltage(string objectIdOrName, string pin) => AnswerStream.Number(Ask(new JsonObject { ["req"] = "volt", ["obj"] = objectIdOrName, ["pin"] = pin })["v"]);

            double ICircuitAccess.Signal(string key) => AnswerStream.Number(Ask(new JsonObject { ["req"] = "signal", ["key"] = key })["v"]);

            /// <summary>A circuit's devices stay in the host: none here.</summary>
            IReadOnlyList<AnalogDevice> ICircuitAccess.Devices(string objectIdOrName, string? innerRefDes) => Array.Empty<AnalogDevice>();

            private JsonObject Ask(JsonObject request)
            {
                HandOver(request);
                return _host.Ask(request);
            }

            internal void Do(JsonObject command) => _commands.Add(command);
        }

        /// <summary>A body as it was sent. What the script sets on it reads back as it would in the world (WorldSdkRuntime.SimBody), which refuses the same values.</summary>
        private sealed class RemoteBody : ISimBody
        {
            private readonly RemoteContext _ctx;
            private readonly double _mass;
            private Vec3 _drag;
            private bool _kin;

            public RemoteBody(RemoteContext ctx, JsonObject b)
            {
                _ctx = ctx;
                Id = (string)b["id"]!;
                Name = (string)b["name"]!;
                IsStatic = (bool)b["static"]!;
                _kin = (bool)b["kin"]!;
                _mass = AnswerStream.Number(b["m"]);
                Inertia = ScriptSandbox.P(b["I"]);
                Position = ScriptSandbox.P(b["p"]);
                Orientation = ScriptSandbox.Q(b["q"]);
                Velocity = ScriptSandbox.P(b["v"]);
                AngularVelocity = ScriptSandbox.P(b["w"]);
                Volume = AnswerStream.Number(b["vol"]);
                Material = (string?)b["mat"] ?? "";
                _drag = ScriptSandbox.P(b["drag"]);
                LastSdkForce = ScriptSandbox.P(b["sdk"]);
            }

            public string Id { get; }
            public string Name { get; }
            public WorldObject? Object => null;
            public bool IsStatic { get; private set; }

            public bool IsKinematic
            {
                get => _kin;
                set
                {
                    if (IsStatic && !_kin) return;   // fixed in the world
                    _kin = value;
                    IsStatic = value;
                    _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "kin", ["x"] = value });
                }
            }

            public double Mass => IsStatic ? double.PositiveInfinity : _mass;
            public Vec3 Inertia { get; }
            public Vec3 Position { get; private set; }
            public Quat Orientation { get; private set; }
            public Vec3 Velocity { get; private set; }
            public Vec3 AngularVelocity { get; private set; }
            public double Volume { get; }
            public string Material { get; }

            public Vec3 DragArea
            {
                get => _drag;
                set
                {
                    if (WorldSdkRuntime.Finite(value)) _drag = value;
                    _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "drag", ["v"] = ScriptSandbox.V(value) });
                }
            }

            public Vec3 LocalToWorld(Vec3 local) => Position + Orientation.Rotate(local);
            public Vec3 WorldToLocal(Vec3 world) => Orientation.Conjugate.Rotate(world - Position);
            public Vec3 PointVelocity(Vec3 worldPoint) => Velocity + AngularVelocity.Cross(worldPoint - Position);
            public void ApplyForce(Vec3 force) => _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "f", ["v"] = ScriptSandbox.V(force) });
            public void ApplyForceAtPoint(Vec3 force, Vec3 worldPoint) => _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "fp", ["v"] = ScriptSandbox.V(force), ["p"] = ScriptSandbox.V(worldPoint) });
            public void ApplyLocalForce(Vec3 localForce, Vec3 localPoint) => _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "lf", ["v"] = ScriptSandbox.V(localForce), ["p"] = ScriptSandbox.V(localPoint) });
            public void ApplyTorque(Vec3 torque) => _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "t", ["v"] = ScriptSandbox.V(torque) });
            public Vec3 LastSdkForce { get; }

            public void Teleport(Vec3 position, Quat orientation)
            {
                if (WorldSdkRuntime.Finite(position)) Position = position;
                if (WorldSdkRuntime.Finite(orientation)) Orientation = orientation.Normalized();
                _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "tp", ["p"] = ScriptSandbox.V(position), ["q"] = ScriptSandbox.V(orientation) });
            }

            public void SetVelocity(Vec3 linear, Vec3 angular)
            {
                if (IsStatic && !_kin) return;
                if (WorldSdkRuntime.Finite(linear)) Velocity = linear;
                if (WorldSdkRuntime.Finite(angular)) AngularVelocity = angular;
                _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "sv", ["v"] = ScriptSandbox.V(linear), ["w"] = ScriptSandbox.V(angular) });
            }
        }

        private sealed class RemoteJoint : ISimJoint
        {
            private readonly RemoteContext _ctx;
            private double _mt, _ta, _ts, _st, _dm, _mx;
            private JointDrive _drive;

            public RemoteJoint(RemoteContext ctx, JsonObject j)
            {
                _ctx = ctx;
                Id = (string)j["id"]!;
                Kind = (JointKind)(int)j["kind"]!;
                Angle = AnswerStream.Number(j["a"]);
                Speed = AnswerStream.Number(j["s"]);
                Broken = (bool)j["broken"]!;
                Axis = ScriptSandbox.P(j["axis"]);
                Anchor = ScriptSandbox.P(j["anchor"]);
                _mt = AnswerStream.Number(j["mt"]);
                _drive = (JointDrive)(int)j["drive"]!;
                _ta = AnswerStream.Number(j["ta"]);
                _ts = AnswerStream.Number(j["ts"]);
                _st = AnswerStream.Number(j["st"]);
                _dm = AnswerStream.Number(j["dm"]);
                _mx = AnswerStream.Number(j["mx"]);
                ReactionForce = ScriptSandbox.P(j["rf"]);
                ReactionTorque = ScriptSandbox.P(j["rt"]);
                Parent = j["parent"] is JsonValue pv ? ctx.Body((string)pv!) : null;
                Child = ctx.Body((string)j["child"]!)!;
            }

            private void Set(ref double field, string k, double v)
            {
                if (WorldSdkRuntime.Finite(v) || k == "mx" && double.IsPositiveInfinity(v)) field = v;
                else if (k == "mt") field = 0;
                _ctx.Do(new JsonObject { ["j"] = Id, ["k"] = k, ["x"] = AnswerStream.Said(v) });
            }

            public string Id { get; }
            public JointKind Kind { get; }
            public double Angle { get; }
            public double Speed { get; }
            public bool Broken { get; }
            public Vec3 Axis { get; }
            public Vec3 Anchor { get; }
            public double MotorTorque { get => _mt; set => Set(ref _mt, "mt", value); }

            public JointDrive Drive
            {
                get => _drive;
                set
                {
                    _drive = value;
                    _ctx.Do(new JsonObject { ["j"] = Id, ["k"] = "drive", ["x"] = (int)value });
                }
            }

            public double TargetAngle { get => _ta; set => Set(ref _ta, "ta", value); }
            public double TargetSpeed { get => _ts; set => Set(ref _ts, "ts", value); }
            public double Stiffness { get => _st; set => Set(ref _st, "st", value); }
            public double Damping { get => _dm; set => Set(ref _dm, "dm", value); }
            public double MaxTorque { get => _mx; set => Set(ref _mx, "mx", value); }
            public Vec3 ReactionForce { get; }
            public Vec3 ReactionTorque { get; }
            public ISimBody? Parent { get; }
            public ISimBody Child { get; }
        }
    }
}
