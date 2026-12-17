using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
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
    /// would in this process. A body's <c>Object</c> and a circuit's devices are not reachable from there.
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
                if (e.Data is { Length: > 0 } line) lock (Messages) Messages.Add(line);
            };
            _process.BeginErrorReadLine();
            Exchange(new JsonObject { ["op"] = "hello" }, null);
        }

        public List<string> Messages { get; } = new List<string>();

        public int ProcessId => _process.Id;

        public int IntegrityLevel => _dead ? -1 : SandboxSecurity.IntegrityLevel(_process);

        public double JobMemoryLimitMb => SandboxSecurity.MemoryLimitMb(_job);

        public bool Alive => !_dead;

        /// <summary>A script behaviour made there: its index for the calls, and whether it has an after-step hook.</summary>
        public (int Id, bool After) Create(Type type, IReadOnlyDictionary<string, string> parameters)
        {
            int id = ++_next;
            var ps = new JsonObject();
            foreach (var kv in parameters) ps[kv.Key] = kv.Value;
            var answer = Exchange(new JsonObject { ["op"] = "create", ["id"] = id, ["assembly"] = type.Assembly.Location, ["type"] = type.FullName, ["params"] = ps }, null);
            return (id, (bool?)answer["after"] == true);
        }

        /// <summary>One call of a behaviour there, the world taken from <paramref name="ctx"/> and what it did done on it.</summary>
        public void Run(int id, string hook, IBehaviorContext ctx, double dt)
        {
            var request = new JsonObject
            {
                ["op"] = "run", ["id"] = id, ["hook"] = hook, ["t"] = ctx.Time, ["dt"] = dt, ["step"] = ctx.StepIndex,
                ["g"] = V(ctx.Gravity), ["air"] = new JsonArray(ctx.Air.Density, ctx.Air.TemperatureC, ctx.Air.Pressure),
                ["self"] = ctx.Self?.Id, ["rnd"] = Rnd(ctx.Random), ["params"] = Params(ctx.Parameters),
                ["bodies"] = new JsonArray(ctx.Bodies.Select(b => (JsonNode)BodyJson(b)).ToArray()),
                ["joints"] = new JsonArray(ctx.Joints.Select(j => (JsonNode)JointJson(j)).ToArray())
            };
            var answer = Exchange(request, ctx);
            if (answer["rnd"] is JsonArray r) SetRnd(ctx.Random, r);
            if (answer["cmds"] is JsonArray cmds) Apply(ctx, cmds);
            if (answer["logs"] is JsonArray logs)
                foreach (var l in logs.OfType<JsonObject>())
                {
                    if ((string?)l["level"] == "warn") ctx.Warn((string?)l["msg"] ?? "");
                    else ctx.Log((string?)l["msg"] ?? "");
                }

            if (answer["error"] is JsonValue e) throw new ScriptSandboxException((string)e!);
        }

        private JsonObject Exchange(JsonObject request, IBehaviorContext? ctx)
        {
            if (_dead) throw new ScriptSandboxException("the scripts' process has stopped");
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
                        throw new ScriptSandboxException($"the script did not finish {request["hook"] ?? request["op"]} in {limit / 1000.0:0.#} s and its process was stopped");
                    }

                    if (line == null)
                    {
                        _dead = true;
                        _process.WaitForExit(2000);
                        string code = _process.HasExited ? "0x" + _process.ExitCode.ToString("X8", CultureInfo.InvariantCulture) : "?";
                        throw new ScriptSandboxException(SandboxSecurity.MemoryExceeded(_job)
                            ? $"the scripts' process held more than {JobMemoryLimitMb.ToString("0", CultureInfo.InvariantCulture)} MB and was stopped"
                            : $"the scripts' process ended (exit code {code})");
                    }

                    var msg = JsonNode.Parse(line)!.AsObject();
                    if (msg["req"] is JsonValue req)
                    {
                        // the script asks of the world while it runs
                        var reply = ctx != null ? Answer((string)req!, msg, ctx) : new JsonObject();
                        _process.StandardInput.WriteLine(reply.ToJsonString());
                        _process.StandardInput.Flush();
                        continue;
                    }

                    if ((bool?)msg["ok"] != true && msg["fatal"] is JsonValue f) throw new ScriptSandboxException((string)f!);
                    if ((string?)request["op"] == "run") _warm = true;
                    return msg;
                }
            }
            catch (IOException ex)
            {
                _dead = true;
                throw new ScriptSandboxException("the scripts' process cannot be reached: " + ex.Message);
            }
        }

        private static JsonObject Answer(string req, JsonObject msg, IBehaviorContext ctx)
        {
            switch (req)
            {
                case "ray":
                {
                    var ignore = msg["ignore"] is JsonValue iv ? ctx.Body((string)iv!) : null;
                    bool hit = ctx.Raycast(P(msg["o"]), P(msg["d"]), (double)msg["max"]!, out var h, ignore);
                    return new JsonObject { ["hit"] = hit, ["dist"] = h.Distance, ["p"] = V(h.Point), ["n"] = V(h.Normal), ["body"] = h.Body?.Id };
                }

                case "wind":
                    return new JsonObject { ["v"] = V(ctx.Air.WindAt(P(msg["p"]))) };
                case "volt":
                    return new JsonObject { ["v"] = ctx.Circuit.Voltage((string)msg["obj"]!, (string)msg["pin"]!), ["available"] = ctx.Circuit.Available };
                case "signal":
                    return new JsonObject { ["v"] = ctx.Circuit.Signal((string)msg["key"]!), ["available"] = ctx.Circuit.Available };
                case "read":
                    return new JsonObject { ["v"] = Num(ctx.Read((string)msg["name"]!)) };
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
                    ctx.Publish((string)c["name"]!, (double)c["x"]!);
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
                    double x = c["x"] is JsonValue xv && xv.TryGetValue(out double d) ? d : 0;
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

        internal static JsonNode? Num(double v) => double.IsFinite(v) ? JsonValue.Create(v) : null;

        internal static JsonArray V(Vec3 v) => new JsonArray(v.X, v.Y, v.Z);

        internal static Vec3 P(JsonNode? n) => n is JsonArray a && a.Count == 3 ? new Vec3((double)a[0]!, (double)a[1]!, (double)a[2]!) : Vec3.Zero;

        internal static Quat Q(JsonNode? n) => n is JsonArray a && a.Count == 4 ? new Quat((double)a[0]!, (double)a[1]!, (double)a[2]!, (double)a[3]!) : Quat.Identity;

        internal static JsonArray Rnd(SdkRandom r)
        {
            var (state, spare, has) = r.State;
            return new JsonArray(state.ToString(CultureInfo.InvariantCulture), spare, has, r.Seed.ToString(CultureInfo.InvariantCulture));
        }

        internal static void SetRnd(SdkRandom r, JsonArray a) =>
            r.State = (ulong.Parse((string)a[0]!, CultureInfo.InvariantCulture), (double)a[1]!, (bool)a[2]!);

        private static JsonObject BodyJson(ISimBody b) => new JsonObject
        {
            ["id"] = b.Id, ["name"] = b.Name, ["static"] = b.IsStatic, ["kin"] = b.IsKinematic, ["m"] = b.Mass, ["I"] = V(b.Inertia),
            ["p"] = V(b.Position), ["q"] = new JsonArray(b.Orientation.W, b.Orientation.X, b.Orientation.Y, b.Orientation.Z), ["v"] = V(b.Velocity),
            ["w"] = V(b.AngularVelocity), ["vol"] = b.Volume, ["mat"] = b.Material, ["drag"] = V(b.DragArea), ["sdk"] = V(b.LastSdkForce)
        };

        private static JsonObject JointJson(ISimJoint j) => new JsonObject
        {
            ["id"] = j.Id, ["kind"] = (int)j.Kind, ["a"] = j.Angle, ["s"] = j.Speed, ["broken"] = j.Broken, ["axis"] = V(j.Axis), ["anchor"] = V(j.Anchor),
            ["mt"] = j.MotorTorque, ["drive"] = (int)j.Drive, ["ta"] = j.TargetAngle, ["ts"] = j.TargetSpeed, ["st"] = j.Stiffness, ["dm"] = j.Damping,
            ["mx"] = Num(j.MaxTorque), ["rf"] = V(j.ReactionForce), ["rt"] = V(j.ReactionTorque), ["parent"] = j.Parent?.Id, ["child"] = j.Child.Id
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
        public ScriptSandboxException(string message) : base(message)
        {
        }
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
    /// [e-ayri-surec] The scripts' process: it loads each script's assembly, makes its behaviours with their parameters and
    /// runs their calls on the world it is sent, asking back for what it cannot know.
    /// </summary>
    public static class ScriptSandboxHost
    {
        public static int Serve(TextReader input, TextWriter output)
        {
            var behaviours = new Dictionary<int, (IWorldBehavior B, SdkTypeInfo Info)>();
            var loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
            var registry = new BehaviorRegistry();
            string? line;
            while ((line = input.ReadLine()) != null)
            {
                JsonObject request;
                try
                {
                    request = JsonNode.Parse(line)!.AsObject();
                }
                catch (Exception ex) when (ex is System.Text.Json.JsonException || ex is InvalidOperationException)
                {
                    Send(output, new JsonObject { ["ok"] = false, ["fatal"] = "a request that is not JSON" });
                    continue;
                }

                string op = (string?)request["op"] ?? "";
                if (op == "close") return 0;
                if (op == "hello")
                {
                    Send(output, new JsonObject { ["ok"] = true, ["pid"] = Process.GetCurrentProcess().Id });
                    continue;
                }

                if (op == "create")
                {
                    try
                    {
                        string path = (string)request["assembly"]!;
                        if (!loaded.TryGetValue(path, out var asm))
                        {
                            asm = Assembly.LoadFrom(path);
                            loaded[path] = asm;
                        }

                        var type = asm.GetType((string)request["type"]!, true)!;
                        var info = registry.RegisterType(type, BehaviorRegistry.ScriptId);
                        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        if (request["params"] is JsonObject ps)
                            foreach (var kv in ps)
                                values[kv.Key] = (string?)kv.Value ?? "";
                        var warnings = new List<string>();
                        var b = (IWorldBehavior)BehaviorRegistry.Create(info, values, warnings.Add);
                        behaviours[(int)request["id"]!] = (b, info);
                        bool after = b is IAfterStep || (b is WorldBehavior && b.GetType().GetMethod(nameof(WorldBehavior.OnAfterStep))!.DeclaringType != typeof(WorldBehavior));
                        Send(output, new JsonObject { ["ok"] = true, ["after"] = after, ["warnings"] = new JsonArray(warnings.Select(w => (JsonNode)w).ToArray()) });
                    }
                    catch (Exception ex)
                    {
                        Send(output, new JsonObject { ["ok"] = false, ["fatal"] = Describe(ex) });
                    }

                    continue;
                }

                if (op == "run")
                {
                    var ctx = new RemoteContext(request, input, output);
                    string? error = null;
                    try
                    {
                        var (b, _) = behaviours[(int)request["id"]!];
                        double dt = (double)request["dt"]!;
                        switch ((string?)request["hook"])
                        {
                            case "start": b.OnStart(ctx); break;
                            case "step": b.OnStep(ctx, dt); break;
                            case "after":
                                if (b is IAfterStep a) a.OnAfterStep(ctx, dt);
                                else if (b is WorldBehavior wb) wb.OnAfterStep(ctx, dt);
                                break;
                            case "stop": b.OnStop(ctx); break;
                        }
                    }
                    catch (Exception ex)
                    {
                        error = Describe(ex);
                    }

                    var answer = new JsonObject { ["ok"] = error == null, ["cmds"] = ctx.Commands, ["logs"] = ctx.Logs, ["rnd"] = ScriptSandbox.Rnd(ctx.Random) };
                    if (error != null) answer["error"] = error;
                    Send(output, answer);
                }
            }

            return 0;
        }

        private static string Describe(Exception ex)
        {
            if (ex is TargetInvocationException { InnerException: { } inner }) ex = inner;
            return ex.GetType().Name + ": " + ex.Message;
        }

        internal static void Send(TextWriter output, JsonObject o)
        {
            output.WriteLine(o.ToJsonString());
            output.Flush();
        }

        /// <summary>The world as it was sent, what the script does to it written down, what it asks asked of the host.</summary>
        private sealed class RemoteContext : IBehaviorContext, IAirState, ICircuitAccess
        {
            private readonly TextReader _in;
            private readonly TextWriter _out;
            private readonly List<RemoteBody> _bodies;
            private readonly List<RemoteJoint> _joints;
            private readonly double _rho, _tc, _p;

            public RemoteContext(JsonObject r, TextReader input, TextWriter output)
            {
                _in = input;
                _out = output;
                Time = (double)r["t"]!;
                Dt = (double)r["dt"]!;
                StepIndex = (long)r["step"]!;
                Gravity = ScriptSandbox.P(r["g"]);
                var air = (JsonArray)r["air"]!;
                (_rho, _tc, _p) = ((double)air[0]!, (double)air[1]!, (double)air[2]!);
                var rnd = (JsonArray)r["rnd"]!;
                Random = new SdkRandom(long.Parse((string)rnd[3]!, CultureInfo.InvariantCulture));
                ScriptSandbox.SetRnd(Random, rnd);
                _bodies = ((JsonArray)r["bodies"]!).OfType<JsonObject>().Select(b => new RemoteBody(this, b)).ToList();
                _joints = ((JsonArray)r["joints"]!).OfType<JsonObject>().Select(j => new RemoteJoint(this, j)).ToList();
                Self = r["self"] is JsonValue s ? Body((string)s!) : null;
                var ps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (r["params"] is JsonObject po)
                    foreach (var kv in po)
                        ps[kv.Key] = (string?)kv.Value ?? "";
                Parameters = ps;
            }

            public JsonArray Commands { get; } = new JsonArray();
            public JsonArray Logs { get; } = new JsonArray();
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

            public void Publish(string name, double value) => Commands.Add(new JsonObject { ["k"] = "pub", ["name"] = name, ["x"] = value });

            public double Read(string name) => (double?)Ask(new JsonObject { ["req"] = "read", ["name"] = name })["v"] ?? double.NaN;

            public bool Raycast(Vec3 origin, Vec3 direction, double maxDistance, out RayHit hit, ISimBody? ignore = null)
            {
                var a = Ask(new JsonObject { ["req"] = "ray", ["o"] = ScriptSandbox.V(origin), ["d"] = ScriptSandbox.V(direction), ["max"] = maxDistance, ["ignore"] = ignore?.Id });
                hit = new RayHit
                {
                    Distance = (double)a["dist"]!, Point = ScriptSandbox.P(a["p"]), Normal = ScriptSandbox.P(a["n"]),
                    Body = a["body"] is JsonValue b ? Body((string)b!) : null
                };
                return (bool)a["hit"]!;
            }

            public void Log(string message) => Logs.Add(new JsonObject { ["level"] = "info", ["msg"] = message });

            public void Warn(string message) => Logs.Add(new JsonObject { ["level"] = "warn", ["msg"] = message });

            double IAirState.Density => _rho;
            double IAirState.TemperatureC => _tc;
            double IAirState.Pressure => _p;
            Vec3 IAirState.WindAt(Vec3 point) => ScriptSandbox.P(Ask(new JsonObject { ["req"] = "wind", ["p"] = ScriptSandbox.V(point) })["v"]);

            bool ICircuitAccess.Available => (bool?)Ask(new JsonObject { ["req"] = "signal", ["key"] = "" })["available"] ?? false;

            double ICircuitAccess.Voltage(string objectIdOrName, string pin) => (double)Ask(new JsonObject { ["req"] = "volt", ["obj"] = objectIdOrName, ["pin"] = pin })["v"]!;

            double ICircuitAccess.Signal(string key) => (double)Ask(new JsonObject { ["req"] = "signal", ["key"] = key })["v"]!;

            /// <summary>A circuit's devices stay in the host: none here.</summary>
            IReadOnlyList<AnalogDevice> ICircuitAccess.Devices(string objectIdOrName, string? innerRefDes) => Array.Empty<AnalogDevice>();

            private JsonObject Ask(JsonObject request)
            {
                Send(_out, request);
                string line = _in.ReadLine() ?? throw new IOException("the host has gone");
                return JsonNode.Parse(line)!.AsObject();
            }

            internal void Do(JsonObject command) => Commands.Add(command);
        }

        private sealed class RemoteBody : ISimBody
        {
            private readonly RemoteContext _ctx;
            private Vec3 _drag;
            private bool _kin;

            public RemoteBody(RemoteContext ctx, JsonObject b)
            {
                _ctx = ctx;
                Id = (string)b["id"]!;
                Name = (string)b["name"]!;
                IsStatic = (bool)b["static"]!;
                _kin = (bool)b["kin"]!;
                Mass = (double)b["m"]!;
                Inertia = ScriptSandbox.P(b["I"]);
                Position = ScriptSandbox.P(b["p"]);
                var q = (JsonArray)b["q"]!;
                Orientation = new Quat((double)q[0]!, (double)q[1]!, (double)q[2]!, (double)q[3]!);
                Velocity = ScriptSandbox.P(b["v"]);
                AngularVelocity = ScriptSandbox.P(b["w"]);
                Volume = (double)b["vol"]!;
                Material = (string?)b["mat"] ?? "";
                _drag = ScriptSandbox.P(b["drag"]);
                LastSdkForce = ScriptSandbox.P(b["sdk"]);
            }

            public string Id { get; }
            public string Name { get; }
            public WorldObject? Object => null;
            public bool IsStatic { get; }

            public bool IsKinematic
            {
                get => _kin;
                set
                {
                    _kin = value;
                    _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "kin", ["x"] = value });
                }
            }

            public double Mass { get; }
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
                    _drag = value;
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
                Position = position;
                Orientation = orientation;
                _ctx.Do(new JsonObject { ["b"] = Id, ["k"] = "tp", ["p"] = ScriptSandbox.V(position), ["q"] = new JsonArray(orientation.W, orientation.X, orientation.Y, orientation.Z) });
            }

            public void SetVelocity(Vec3 linear, Vec3 angular)
            {
                Velocity = linear;
                AngularVelocity = angular;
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
                Angle = (double)j["a"]!;
                Speed = (double)j["s"]!;
                Broken = (bool)j["broken"]!;
                Axis = ScriptSandbox.P(j["axis"]);
                Anchor = ScriptSandbox.P(j["anchor"]);
                _mt = (double)j["mt"]!;
                _drive = (JointDrive)(int)j["drive"]!;
                _ta = (double)j["ta"]!;
                _ts = (double)j["ts"]!;
                _st = (double)j["st"]!;
                _dm = (double)j["dm"]!;
                _mx = (double?)j["mx"] ?? double.PositiveInfinity;
                ReactionForce = ScriptSandbox.P(j["rf"]);
                ReactionTorque = ScriptSandbox.P(j["rt"]);
                Parent = j["parent"] is JsonValue pv ? ctx.Body((string)pv!) : null;
                Child = ctx.Body((string)j["child"]!)!;
            }

            private double Set(string k, double v)
            {
                _ctx.Do(new JsonObject { ["j"] = Id, ["k"] = k, ["x"] = ScriptSandbox.Num(v) });
                return v;
            }

            public string Id { get; }
            public JointKind Kind { get; }
            public double Angle { get; }
            public double Speed { get; }
            public bool Broken { get; }
            public Vec3 Axis { get; }
            public Vec3 Anchor { get; }
            public double MotorTorque { get => _mt; set => _mt = Set("mt", value); }

            public JointDrive Drive
            {
                get => _drive;
                set
                {
                    _drive = value;
                    Set("drive", (int)value);
                }
            }

            public double TargetAngle { get => _ta; set => _ta = Set("ta", value); }
            public double TargetSpeed { get => _ts; set => _ts = Set("ts", value); }
            public double Stiffness { get => _st; set => _st = Set("st", value); }
            public double Damping { get => _dm; set => _dm = Set("dm", value); }
            public double MaxTorque { get => _mx; set => _mx = Set("mx", value); }
            public Vec3 ReactionForce { get; }
            public Vec3 ReactionTorque { get; }
            public ISimBody? Parent { get; }
            public ISimBody Child { get; }
        }
    }
}
