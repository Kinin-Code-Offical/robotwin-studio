using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Industrial;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>What the hosting program (headless tool or the app) provides to an API session.</summary>
    public sealed class ApiHostOptions
    {
        /// <summary>"headless" (cross-platform tool) or "studio" (the app's exact 3D geometry).</summary>
        public string Backend { get; set; } = "headless";

        public PartLibrary Library { get; set; } = PartLibrary.Default;

        /// <summary>Geometry for a world (world, its file path or null). Null = baked file beside the world, else approximate.</summary>
        public Func<WorldDocument, string?, IWorldGeometry>? Geometry { get; set; }

        public List<string> FirmwareSearchPath { get; } = new List<string>();
        public Func<string, string?>? Esp32Builder { get; set; }

        /// <summary>[rp2040] Builds a Raspberry Pi Pico's sketch (source → co-simulation DLL); without it a Pico sits idle.</summary>
        public Func<string, string?>? Rp2040Builder { get; set; }

        /// <summary>[avr-basliksiz] Builds an Uno's or a Nano's sketch that came as source only ((sketch, FQBN) → HEX); without it such a board idles.</summary>
        public Func<string, string, string?>? AvrBuilder { get; set; }

        /// <summary>[ai-yazilim-dongusu] The arduino-cli firmware.build uses; null: ROBOTWIN_ARDUINO_CLI, the one beside the program, then the PATH's.</summary>
        public string? ArduinoCli { get; set; }

        /// <summary>[ai-yazilim-dongusu] Whether an arduino-cli found on the PATH may be used (false: only the one given or beside the program).</summary>
        public bool ArduinoCliFromPath { get; set; } = true;

        /// <summary>Asked to exit by the "shutdown" method.</summary>
        public Action? Shutdown { get; set; }

        /// <summary>Required in "hello" before anything else when set.</summary>
        public string? Token { get; set; }

        /// <summary>
        /// [api-safe] The folder the API's files must be in (world.load, geometry, world.save, world.export_geometry,
        /// firmware.set), with their own extensions; relative paths are taken from it. Null: no limit (the app's own
        /// process, the tests). A server sets it: a client must not read or write the computer's other files.
        /// </summary>
        public string? Workspace { get; set; }

        /// <summary>
        /// [api-safe] Worlds loaded through the API may open network servers (Modbus TCP, OPC UA) on every interface
        /// ("bind" 0.0.0.0). False: they listen on 127.0.0.1 only, whatever the world says.
        /// </summary>
        public bool AllowRemoteServers { get; set; }

        /// <summary>[api-safe] The longest a single sim.step may run on the wall clock (s); it then returns early, "truncated". 0: no limit.</summary>
        public double MaxStepWallSeconds { get; set; }

        /// <summary>
        /// [davranis-api] A world's C# scripts are compiled and run, in a process of their own. That process cannot write the user's files, but
        /// it can read them and reach the network, which the workspace otherwise keeps a client from: whoever starts the server decides.
        /// </summary>
        public bool Scripts { get; set; }

        /// <summary>[davranis-api] Where compiled scripts are kept; null: the user's own folder for them (ScriptCompiler.WorkRoot).</summary>
        public string? ScriptFolder { get; set; }

        /// <summary>[api-safe] The most requests one batch line may hold.</summary>
        public int MaxBatch { get; set; } = 256;
    }

    /// <summary>
    /// The automation API: JSON-RPC 2.0 methods over one simulation (world or vehicle). Transport-free —
    /// <see cref="ApiServer"/> feeds it lines from TCP clients; tests call <see cref="Handle"/> directly.
    /// Not thread-safe: the server serialises calls.
    /// </summary>
    public sealed partial class ApiSession : IDisposable
    {
        public const string ApiVersion = "1.0";

        /// <summary>
        /// [api-sablon] The names world.load takes as "example": the built-in vehicles, then every world the core builds by the app's template
        /// names, then the ready circuits ([hazir-devre-api]).
        /// </summary>
        public static IReadOnlyList<string> Examples { get; } = new[] { "line-follower", "obstacle-avoider", "quadcopter" }.Concat(WorldCatalog.Names).Concat(CircuitExamples.Names).Distinct().ToArray();

        private readonly ApiHostOptions _host;
        private readonly Dictionary<string, (Func<JsonObject?, JsonNode?> Run, string Help)> _methods =
            new Dictionary<string, (Func<JsonObject?, JsonNode?>, string)>(StringComparer.Ordinal);

        private JsonObject? _loadParams;

        public ApiSession(ApiHostOptions? host = null)
        {
            _host = host ?? new ApiHostOptions();
            Register();
        }

        public SimRunner? Runner { get; private set; }

        public IReadOnlyCollection<string> MethodNames => _methods.Keys;

        public void Dispose()
        {
            Runner?.Dispose();
            Runner = null;
            _replay?.Dispose();   // [api-analiz] the analysis' replay world
            _replay = null;
            _scriptsNext?.Dispose();   // [davranis-api]
            _scriptsNext = null;
            ScriptsStand();
        }

        // ================================================================ JSON-RPC framing

        private int _busy;

        /// <summary>[api-quick] Whether a request is being handled now (a light one asked meanwhile waits for its answer, not its turn).</summary>
        public bool Busy => Volatile.Read(ref _busy) > 0;

        /// <summary>Handles one JSON-RPC request (or batch) line; returns the response line (null for notifications).</summary>
        public string? Handle(string line, ref bool authorized) => Handle(line, ref authorized, null);

        /// <summary>
        /// One line from a connection; <paramref name="push"/> is how the session reaches that connection unasked (events it
        /// subscribed to, while a step runs).
        /// </summary>
        public string? Handle(string line, ref bool authorized, ApiPush? push)
        {
            Interlocked.Increment(ref _busy);
            var caller = _caller;
            _caller = push;
            try
            {
                return HandleLine(line, ref authorized);
            }
            finally
            {
                _caller = caller;
                Interlocked.Decrement(ref _busy);
            }
        }

        private string? HandleLine(string line, ref bool authorized)
        {
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(line);
            }
            catch (JsonException ex)
            {
                return Error(null, ApiException.ParseError, "Not valid JSON: " + ex.Message).ToJsonString(J.Wire);
            }

            if (node is JsonArray batch)
            {
                if (batch.Count == 0) return Error(null, ApiException.InvalidRequest, "An empty batch").ToJsonString(J.Wire);
                if (batch.Count > _host.MaxBatch) return Error(null, ApiException.InvalidRequest, $"A batch carries at most {_host.MaxBatch} requests").ToJsonString(J.Wire);
                var results = new JsonArray();
                foreach (var item in batch)
                {
                    var r = HandleOne(item as JsonObject, ref authorized);
                    if (r != null) results.Add(r);
                }

                return results.Count == 0 ? null : results.ToJsonString(J.Wire);
            }

            return HandleOne(node as JsonObject, ref authorized)?.ToJsonString(J.Wire);
        }

        /// <summary>[api-quick] Methods another connection gets answered at once, while a long step holds the session.</summary>
        public static readonly string[] QuickMethods = { "ping", "sim.status", "sim.cancel" };

        private volatile string? _stepStatus;
        private volatile bool _stepping, _cancelStep;

        /// <summary>
        /// [api-quick] Answers a light request without the session's lock: ping, sim.cancel, and sim.status while a step
        /// runs (from the status the step leaves every 50 ms, with how far it is). A watcher (a status screen, the ROS bridge)
        /// waited out a whole step for its ping (1.9 s behind a 30 s step, H16 of the 0.8.0 review). False: the request goes
        /// the usual way, in turn.
        /// </summary>
        public bool TryQuick(string line, bool authorized, out string? response) => TryQuick(line, authorized, out response, out _);

        /// <summary>
        /// [api-quick] As <see cref="TryQuick(string, bool, out string?)"/>; <paramref name="later"/> says the request is a
        /// light one that has no quick answer yet (a status asked while the session is busy but before a step has left one).
        /// </summary>
        public bool TryQuick(string line, bool authorized, out string? response, out bool later)
        {
            response = null;
            later = false;
            if (_host.Token != null && !authorized) return false;
            JsonObject? req;
            try
            {
                req = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException)
            {
                return false;
            }

            if (req == null || !(req["method"] is JsonValue mv) || !mv.TryGetValue(out string? method) || Array.IndexOf(QuickMethods, method) < 0) return false;
            JsonNode? result;
            switch (method)
            {
                case "ping":
                    result = "pong";
                    break;
                case "sim.cancel":
                    result = Cancel();
                    break;
                default:
                    if (!(_stepStatus is { } status))
                    {
                        later = true;   // no step running (yet): in turn, from the session itself, unless one starts
                        return false;
                    }

                    result = JsonNode.Parse(status);
                    break;
            }

            if (req.ContainsKey("id")) response = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = req["id"]?.DeepClone(), ["result"] = result }.ToJsonString(J.Wire);
            return true;
        }

        /// <summary>[api-quick] Asks the step that runs now to stop after its current slice (true when one was running).</summary>
        private bool Cancel()
        {
            bool running = _stepping;
            if (running) _cancelStep = true;
            return running;
        }

        /// <summary>Convenience for in-process use (always authorised).</summary>
        public string? Handle(string line)
        {
            bool ok = true;
            return Handle(line, ref ok);
        }

        private JsonObject? HandleOne(JsonObject? req, ref bool authorized)
        {
            if (req == null) return Error(null, ApiException.InvalidRequest, "A request must be a JSON object");
            var id = req["id"]?.DeepClone();
            bool notification = !req.ContainsKey("id");
            if (!(req["method"] is JsonValue mv && mv.TryGetValue(out string? method) && method != null))
                return Error(id, ApiException.InvalidRequest, "A request needs a 'method' (a string)");
            var p = req["params"] as JsonObject;
            // [api-errors] params by name only: an array or a bare value is refused, not dropped
            if (req["params"] != null && p == null) return Error(id, ApiException.InvalidParams, "'params' must be an object", null, "params");
            try
            {
                if (_host.Token != null && !authorized)
                {
                    if (method != "hello" || J.Str(p, "token") != _host.Token)
                        throw new ApiException(ApiException.Unauthorized, "Send hello {token} first");
                    authorized = true;
                }

                var asked = Journaled(method) ? (JsonObject?)p?.DeepClone() : null;   // [api-anlik] as asked, for the snapshots
                JsonNode? result;
                try
                {
                    result = Call(method, p);
                }
                catch (ApiException ex) when (ex.Time != null)
                {
                    Journal(method, asked, null);   // it had changed the run before it failed: made again on a restore
                    throw;
                }

                Journal(method, asked, result);
                if (notification) return null;
                return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
            }
            catch (ApiException ex)
            {
                // [api-hata] what was sent for the faulty parameter, when the error did not say it itself
                var received = ex.Received ?? (ex.Param != null && p != null && p.TryGetPropertyValue(ex.Param, out var sent) ? sent?.DeepClone() : null);
                return notification ? null : Error(id, ex.Code, ex.Message, ex.Reason, ex.Param, ex.Time, received, ex.Suggestions, ex.Expected);
            }
            catch (Exception ex) when (ex is JsonException || ex is InvalidDataException || ex is FormatException)
            {
                // [api-safe] a file or a value that is not what it was said to be (a world, a geometry, a number): the
                // client's mistake, answered as such
                return notification ? null : Error(id, ApiException.InvalidParams, ex.GetType().Name + ": " + Told.Of(ex).English, "invalid_data");
            }
            catch (PathTooLongException)
            {
                return notification ? null : Error(id, ApiException.InvalidParams, "The file's path is too long", "invalid_param", "path");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // [api-safe] Whatever a method throws is an answer, never the server's end: one client's bad request took the
                // whole process down (a non-world file given to world.load, H5 of the 0.8.0 review).
                return notification ? null : Error(id, ApiException.InternalError, ex.GetType().Name + ": " + Told.Of(ex).English);
            }
        }

        /// <summary>
        /// [api-errors] A JSON-RPC error with data.reason, a stable English word for programs (unknown_object,
        /// invalid_param …), data.param when one parameter is at fault, and data.time when the request had already changed
        /// the simulation.
        /// </summary>
        private static JsonObject Error(JsonNode? id, int code, string message, string? reason = null, string? param = null, double? time = null,
            JsonNode? received = null, IReadOnlyList<string>? suggestions = null, JsonObject? expected = null)
        {
            var data = new JsonObject { ["reason"] = reason ?? ApiException.ReasonOf(code) };
            if (param != null) data["param"] = param;
            if (time is { } t) data["time"] = J.N(t);
            // [api-hata] what was sent, what was likely meant, whether the world changed before the error (only when the
            // request had already moved the simulation: data.time), and whether the session goes on as it was
            if (received != null) data["received"] = ApiException.Shown(received);
            // [uzun-ad] a message repeats what was sent; the start and the end say what is wrong
            if (message.Length > 8000) message = message.Substring(0, 4000) + FormattableString.Invariant($" … ({message.Length - 6000} characters left out) … ") + message.Substring(message.Length - 2000);
            if (suggestions is { Count: > 0 }) data["suggestions"] = J.Strs(suggestions);
            if (expected != null) data["expected"] = expected.DeepClone();
            data["world_modified"] = time != null;
            data["recoverable"] = code != ApiException.InternalError;
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["error"] = new JsonObject { ["code"] = code, ["message"] = message, ["data"] = data }
            };
        }

        /// <summary>Runs one method with its params (throws <see cref="ApiException"/> on errors).</summary>
        public JsonNode? Call(string method, JsonObject? p)
        {
            if (!_methods.TryGetValue(method, out var m)) throw ApiException.Missing("method", method, _methods.Keys).With(ApiException.MethodNotFound);
            var warnings = CheckNames(method, SchemaOf(method, m.Help), p, _replaying);
            using var own = Analysis.Fem.UserMaterials.Own((Runner as WorldRunner)?.World.Materials).Enter();   // [malzeme-oturum] this session's world's, whatever another has under the name
            using var named = NewNames.In(EnglishNames);   // [adsiz-adlar] what it makes without a name is named in the session's language
            using var asked = Sdk.Scripting.ScriptTypes.Ask(_host.Scripts);   // [davranis-api] and its scripts', where it may run them
            var result = m.Run(p);
            if (warnings != null && result is JsonObject o)
            {
                if (o["warnings"] is JsonArray said) foreach (string w in warnings) said.Add(w);   // beside the method's own
                else if (!o.ContainsKey("warnings")) o["warnings"] = J.Strs(warnings);
            }

            return result;
        }

        /// <summary>[adsiz-adlar] The session speaks English: always, but over a world loaded with language "tr".</summary>
        private bool EnglishNames => J.Str(_loadParams, "language") != "tr";

        /// <summary>[api-tam-sema] Each method's parameters, read once from its signature.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ApiMethodSchema> Schemas =
            new System.Collections.Concurrent.ConcurrentDictionary<string, ApiMethodSchema>(StringComparer.Ordinal);

        public static ApiMethodSchema SchemaOf(string method, string help) => Schemas.GetOrAdd(method, _ => ApiMethodSchema.Parse(method, help));

        private SimRunner R => Runner ?? throw new ApiException(ApiException.NotLoaded, "Nothing is loaded: call world.load first");

        private WorldRunner W => R as WorldRunner ?? throw new ApiException(ApiException.Unsupported, "This method works on a world (.rwworld)");

        private VehicleRunner V => R as VehicleRunner ?? throw new ApiException(ApiException.Unsupported, "This method works on a vehicle project");

        /// <summary>
        /// One method by its name. A name given twice is a mistake, never a replacement: the connection model's world.links
        /// silently took the place of the robots' own, and every agent reading its robots got the model's answer instead.
        /// </summary>
        private void Add(string name, string help, Func<JsonObject?, JsonNode?> run)
        {
            if (_methods.ContainsKey(name)) throw new InvalidOperationException("API method '" + name + "' is added twice");
            _methods[name] = (run, help);
        }

        // ================================================================ methods

        private void Register()
        {
            Add("hello", "{token?: text, schema_version?} → {name, version, commit, protocol, api_version, schema_version, backend, runtime, platform, loaded, examples[], sensor_types[]}", p =>
            {
                var o = new JsonObject
                {
                    ["name"] = "RobotWin Studio",
                    ["api_version"] = ApiVersion,
                    // [d12-9] what is running, for a result to be repeated
                    ["version"] = BuildInfo.Version,
                    ["commit"] = BuildInfo.Commit,
                    ["platform"] = BuildInfo.Platform,
                    ["runtime"] = BuildInfo.Runtime,
                    ["protocol"] = "JSON-RPC 2.0, one JSON object a line (UTF-8, \\n)",
                    ["backend"] = _host.Backend,
                    ["loaded"] = Runner != null,
                    ["sensor_types"] = J.Strs(SensorRegistry.Types),
                    ["examples"] = J.Strs(Examples),
                    ["schema_version"] = ApiSchema.Version,   // [ai-sozlesme] the observations', actions' and events' schema (api.schema)
                };
                if (J.Str(p, "schema_version") is { } wanted)
                {
                    o["schema_compatible"] = ApiSchema.Compatible(wanted, out string note);
                    o["schema_note"] = note;
                }

                return o;
            });
            Add("api.schema", "{def?, method?} → the JSON Schema of the observations, actions, events and sim.step's answer (versioned), one of its definitions, or a method's params and result", p =>
            {
                if (J.Str(p, "method") is { } wanted)
                {
                    // [api-tam-sema] a method's parameters as JSON Schema, read from its signature
                    if (!_methods.TryGetValue(wanted, out var mm)) throw ApiException.Missing("method", wanted, _methods.Keys);
                    var ms = SchemaOf(wanted, mm.Help);
                    return new JsonObject
                    {
                        ["method"] = wanted, ["params"] = ms.ParamsSchema(), ["result"] = new JsonObject { ["description"] = ms.Result },
                        ["checked"] = !ms.Open, ["help"] = mm.Help,
                    };
                }

                var doc = ApiSchema.Document();
                if (J.Str(p, "def") is not { } name) return doc;
                var defs = (JsonObject)doc["$defs"]!;
                if (defs[name] is not JsonNode one) throw ApiException.BadParam("def", "one of " + string.Join(", ", defs.Select(kv => kv.Key)));
                return new JsonObject { ["version"] = ApiSchema.Version, ["name"] = name, ["schema"] = one.DeepClone() };
            });
            Add("ping", "→ \"pong\"", p => "pong");
            Add("api.openrpc", "→ the OpenRPC 1.3 document of every method (params from its signature, its help as description)", p =>
            {
                // [api-tam-sema] for client generators: every method with its params' schema
                var methods = new JsonArray();
                foreach (var kv in _methods.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    var ms = SchemaOf(kv.Key, kv.Value.Help);
                    var ps = new JsonArray();
                    foreach (var prm in ms.Params)
                    {
                        var one = (JsonObject)ms.ParamsSchema()["properties"]![prm.Name]!.DeepClone();
                        ps.Add(new JsonObject { ["name"] = prm.Name, ["required"] = !prm.Optional, ["schema"] = one });
                    }

                    methods.Add(new JsonObject
                    {
                        ["name"] = kv.Key, ["description"] = kv.Value.Help, ["paramStructure"] = "by-name", ["params"] = ps,
                        ["result"] = new JsonObject { ["name"] = "result", ["schema"] = new JsonObject { ["description"] = ms.Result } },
                    });
                }

                return new JsonObject
                {
                    ["openrpc"] = "1.3.2",
                    ["info"] = new JsonObject { ["title"] = "RobotWin Studio API", ["version"] = ApiVersion },
                    ["methods"] = methods,
                };
            });
            Add("methods", "→ the list of methods", p =>
            {
                var o = new JsonObject();
                foreach (var kv in _methods.OrderBy(k => k.Key, StringComparer.Ordinal)) o[kv.Key] = kv.Value.Help;
                return o;
            });
            Add("shutdown", "→ closes the server", p =>
            {
                _host.Shutdown?.Invoke();
                return true;
            });

            // ---------------------------------------------------------------- loading
            Add("world.load", "{path | example | world_json | world_data | project_data, world?: bool, seed?, clock? (Unix s), firmware?, start?: rest|steady, max_step?, rel_tol?, damage?, geometry?, environment?: {…}, arena?, sensors?[], cable_ropes?, network?: bool, isolate_scripts?: bool, ambient? (a circuit's or a vehicle's room, °C), mode?: fast|accurate, language?: en|tr = en (a ready example's names and programs, what the built-in programs print)} → describe, expected_faults[] for an example built to show a failure", p =>
            {
                Load(p ?? new JsonObject());
                Fresh();
                _undo.Clear();   // [api-atomik] another world's edits are not this one's to undo
                _redo.Clear();
                ForgetResults();   // [api-yeni-proje] a new world starts without the last one's analysis and experiment
                _journal.Clear();   // [api-anlik] a snapshot from here on is this world and what is done to it
                var described = R.Describe();
                // [ornek-arizasiz] what the example is built to show failing, so a client can tell it from a broken one
                if (ExpectedFaults is { Count: > 0 } expected) described["expected_faults"] = J.Strs(expected);
                if (_loadNotes is { Count: > 0 } notes) described["warnings"] = J.Strs(notes);   // [api-ortam]
                return described;
            });
            Add("world.reset", "{seed?, randomize?: {position=0.02 m, yaw_deg=5, mass=0 (0.2: 20 % to either side), friction=0, sensor_noise=0, action_latency_ms?: number | [least, most]}, observe?[]} → {time, seed, randomized?, observation}", Reset);
            Add("world.describe", "→ {title, kind, description, environment, objects[], joints[], couplings[], mechanism, cables[], boards[], actuators[], sensors[], flow_box?}", p => R.Describe());
            AddPartsMethods();   // [parca-al-api] parts.import (Automation/ApiSession.Parts.cs)
            AddEditMethods();   // [d12-6] parts.list, world.edit (Automation/ApiSession.Edit.cs)
            AddRenderMethods();   // [api-render] render.frame (Automation/ApiSession.Render.cs)
            AddMateMethods();   // [montaj-api] world.mates (Automation/ApiSession.Assembly.cs)
            AddFeatureMethods();   // [bag-secim] object.features
            AddAnalysisMethods();   // [d12-7] analysis.run, analysis.channels, analysis.channel, analysis.stress (Automation/ApiSession.Analysis.cs)
            AddSnapshotMethods();   // [api-anlik] sim.snapshot, sim.restore, events.subscribe (Automation/ApiSession.Snapshot.cs)
            AddCheckpointMethods();   // [gercek-checkpoint] sim.checkpoint, sim.checkpoint_restore, sim.checkpoint_diff (Automation/ApiSession.Checkpoint.cs)
            AddProfileMethods();   // [d6-8] sim.profile (Automation/ApiSession.Profile.cs)
            AddOperatorMethods();   // [hf-operator] sim.operators (Automation/ApiSession.Operators.cs)
            AddTaskMethods();   // [ai-gorev-kalan] task.open, task.status, task.close (Automation/ApiSession.Task.cs)
            AddAccuracyMethods();   // [d6-8] sim.accuracy (Automation/ApiSession.Accuracy.cs)
            AddMemoryMethods();   // [d8-9] firmware.registers, firmware.memory (Automation/ApiSession.Memory.cs)
            AddDebugMethods();   // [d8-7] debug.breakpoints, debug.state, debug.continue, debug.step (Automation/ApiSession.Debug.cs)
            AddCircuitMethods();   // [d12-6] circuit.new, circuit.edit, circuit.netlist, circuit.run, circuit.save (Automation/ApiSession.Circuit.cs)
            AddPcbMethods();   // [d12-6] pcb.layout, pcb.edit, pcb.get, pcb.drc, pcb.gerber (Automation/ApiSession.Pcb.cs)
            AddPartDynamicsMethods();   // [d5-6] part.frequency_response, part.transient (Automation/ApiSession.PartDynamics.cs)
            AddPartStressMethods();   // [fem-yukler] part.stress (Automation/ApiSession.PartStress.cs)
            AddPartCreepMethods();   // [sunme] part.creep (Automation/ApiSession.PartCreep.cs)
            AddPartViscoelasticMethods();   // [sunme] part.viscoelastic (Automation/ApiSession.PartViscoelastic.cs)
            AddPartCrackMethods();   // [kirilma-mekanigi] part.crack (Automation/ApiSession.PartCrack.cs)
            AddPartLaminateMethods();   // [kompozit] part.laminate (Automation/ApiSession.PartLaminate.cs)
            AddGpuBatchMethods();   // [gpu-toplu-deney] experiment.gpu_batch (Automation/ApiSession.GpuBatch.cs)
            AddPartRandomVibrationMethods();   // [yorulma-omur] part.random_vibration (Automation/ApiSession.PartRandomVibration.cs)
            AddSolderLifeMethods();   // [yorulma-omur] board.solder_life (Automation/ApiSession.SolderLife.cs)
            AddCfdSolveMethods();   // [cfd-sinir] cfd.solve (Automation/ApiSession.CfdSolve.cs)
            AddRenderQueueMethods();   // [kaynak-yonetimi] render.queue (Automation/ApiSession.RenderQueue.cs)
            AddModelSketchMethods();   // [api-cad] model.sketch (Automation/ApiSession.ModelSketch.cs)
            AddModelFeatureMethods();   // [basliksiz-uretim] model.feature, model.constrain (Automation/ApiSession.ModelFeature.cs)
            AddModelMethods();   // [d12-6] model.new, model.open, model.edit, model.get, model.save, model.export (Automation/ApiSession.Model.cs)
            AddVehicleMethods();   // [arac-yerlesim] circuit.vehicle (Automation/ApiSession.Vehicle.cs)
            AddAssemblyBuildMethods();   // [montaj-kur-api] assembly.sync, assembly.add, assembly.remove (Automation/ApiSession.AssemblyBuild.cs)
            AddAssemblyMethods();   // [d12-6] assembly.open, assembly.save: the draft's Montaj built as a world
            AddRegionMethods();   // [mesh-bolge] region.list, region.set (Automation/ApiSession.Regions.cs)
            AddBreakMethods();   // [canli-kirilma] breaks.list (Automation/ApiSession.Breaks.cs)
            AddLoadMethods();   // [yuk-cizelgesi] load.add, load.list, load.set, load.remove (Automation/ApiSession.Loads.cs)
            AddClothMethods();   // [h-kumas-durum] cloth.list, cloth.state (Automation/ApiSession.Cloth.cs)
            AddRunUntilMethods();
            AddSensorRecordMethods();
            AddPoolMethods();   // [kaynak-yonetimi] experiment.start/status/pause/resume/cancel/estimate (Automation/ApiSession.Pool.cs)
            AddDataExportMethods();   // [buyuk-veri] analysis.data (Automation/ApiSession.DataExport.cs)
            AddExperimentDiffMethods();   // [deney-karsilastirma] experiment.diff (Automation/ApiSession.ExperimentDiff.cs)
            AddReportBuildMethods();   // [otomatik-rapor] report.build (Automation/ApiSession.ReportBuild.cs)
            AddCauseMethods();   // [nedensel-ariza] experiment.cause (Automation/ApiSession.Cause.cs)
            AddRegressionMethods();   // [regresyon-uret] experiment.regression (Automation/ApiSession.Regression.cs)
            AddUncertaintyMethods();   // [monte-carlo-dunya] experiment.uncertainty (Automation/ApiSession.Uncertainty.cs)
            AddDatasetMethods();   // [sentetik-veri] dataset.generate (Automation/ApiSession.Dataset.cs)
            AddFusionMethods();   // [fuzyon-ekf] fusion.ekf (Automation/ApiSession.Fusion.cs)
            AddMaterialMethods();   // [malzeme-api] materials.list (Automation/ApiSession.Materials.cs)
            AddCalibrateMethods();   // [ikiz-kalibrasyon] [model-kalibrasyon] analysis.calibrate, material.calibrate (Automation/ApiSession.Calibrate.cs)
            AddOverlayMethods();   // [deney-csv-karsilastirma] analysis.overlay (Automation/ApiSession.Overlay.cs)
            AddHilMethods();   // [hil-seri] [hil-zaman] hil.*, sim.realtime (Automation/ApiSession.Hil.cs)
            AddGamepadMethods();   // [api-kumanda] gamepad.* (Automation/ApiSession.Gamepad.cs)
            AddIrMethods();   // [api-ir] ir.* (Automation/ApiSession.Ir.cs)
            AddDisplayMethods();   // display.read (Automation/ApiSession.Display.cs)
            AddRadioMethods();   // [api-radyo] radio.list (Automation/ApiSession.Radio.cs)
            AddTwinMethods();   // [ikiz-ros-canli] twin.* (Automation/ApiSession.Twin.cs)
            AddLifeMethods();   // [rulman-asinma] world.life (Automation/ApiSession.Life.cs)
            AddPhaseMethods();   // [faz-degisim-izleme] world.phase, world.vessel (Automation/ApiSession.Phase.cs)
            AddToleranceMethods();   // [tolerans-analiz] assembly.fit, assembly.tolerance (Automation/ApiSession.Tolerance.cs)
            AddTopologyMethods();   // [topoloji] analysis.topology (Automation/ApiSession.Topology.cs)
            AddFmuExportMethods();   // [fmu-disa] world.export_fmu (Automation/ApiSession.Fmu.cs)
            AddUrdfExportMethods();   // [urdf-yaz] world.export_urdf (Automation/ApiSession.Urdf.cs)
            AddRecordMethods();   // [ai-rl-paralel-kalan] render.record, render.record_stop (Automation/ApiSession.Record.cs)
            AddProvenanceMethods();
            AddDiagnoseMethods();   // [deney-teshis] experiment.diagnose (Automation/ApiSession.Diagnose.cs)   // [bilimsel-iz] analysis.provenance, experiment.replay (Automation/ApiSession.Provenance.cs)   // [sensor-zaman-esit] sensors.record (Automation/ApiSession.SensorRecord.cs)   // [kosul-durdur] sim.run_until (Automation/ApiSession.RunUntil.cs)
            AddGeometryMethods();   // [geometri-sorgu] geometry.*, world.graph (Automation/ApiSession.Geometry.cs)
            AddResultMethods();   // [sonuc-sorgu] analysis.query, analysis.field, analysis.findings (Automation/ApiSession.Results.cs)
            AddReliabilityMethods();   // [guvenilirlik-raporu] analysis.reliability (Automation/ApiSession.Reliability.cs)
            AddTrustMethods();   // [hf-guvenilirlik] analysis.trust, validation.list (Automation/ApiSession.Trust.cs)
            AddDocMethods();   // [belge-goruntu] doc.render (Automation/ApiSession.Docs.cs)
            AddFieldMethods();   // [em-alan] field.at, field.lines, field.slice, field.cable_force (Automation/ApiSession.Field.cs)
            AddSoundMethods();   // [ses] sound.at, sound.sources (Automation/ApiSession.Sound.cs)
            AddSoilMethods();   // [e-toprak] terrain.soil, terrain.wet (Automation/ApiSession.Soil.cs)
            AddFirmwareMethods();   // [ai-yazilim-dongusu] firmware.build (Automation/ApiSession.Firmware.cs)
            Add("world.save", "{path} → path — saves the loaded world as a .rwworld (the app opens it)", p =>
            {
                string path = J.ReqStr(p, "path");
                if (!path.EndsWith(WorldDocument.Extension, StringComparison.OrdinalIgnoreCase)) path += WorldDocument.Extension;
                path = SafePath(path, WorldDocument.Extension);
                var design = Design(W, sensors: true);
                design.CarryParts(_host.Library);   // [parca-al-api]
                design.Save(path);
                _worldFile = path;   // [kayit-eksik] the world an analysis saved from here on opens with
                return path;
            });
            Add("world.export_geometry", "{path?} → this world's body geometry (JSON)", p =>
            {
                var w = W;
                string json = BakedGeometry.Export(w.World, w.Geometry);
                if (J.Str(p, "path") is { } path) File.WriteAllText(SafePath(path, ".json"), json);
                return JsonNode.Parse(json);
            });

            // ---------------------------------------------------------------- stepping
            Add("sim.step", "{dt=0.01, steps=1, duration?, actions?[], observe?[], pace? (1: the wall clock), stop_on_failure?, events?} → {time, state_time, rtf, observation, ...}", Step);
            Add("sim.status", "→ the time, the real-time factor, the faults", p => R.Status());
            Add("sim.mode", "{mode?: fast|accurate, longer_steps?: bool, side_by_side?: bool, ropes_beside?: bool} → {mode, longer_steps, side_by_side, ropes_beside, firmware_slice_s} — [h13] fast: the firmware's slices ten times as long, the circuit and the mechanics stepped less often, longer_steps on; longer_steps: the bodies take substeps twice as long while nothing they touch or are pushed by changes, for up to twice the error along the way; side_by_side: the bodies, the cables' ropes and the circuit at once (recorded or not, the run is the same); ropes_beside: the cables' ropes alone beside the circuit", SimMode);
            Add("sim.cancel", "→ bool — stops the running step after its current slice (from another connection)", p => Cancel());
            Add("events.codes", "→ [{code, description}] — the events' lasting codes", p =>
                new JsonArray(EventCodes.Descriptions.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (JsonNode)new JsonObject { ["code"] = kv.Key, ["description"] = kv.Value }).ToArray()));
            Add("events.poll", "{max?} → [{time, source, kind, code, message, message_tr, value, ...}] — events (a fault, a warning, an impact)", p =>
                new JsonArray(R.DrainEvents(Count(p, "max", 1000)).Select(e => (JsonNode)e.ToJson()).ToArray()));

            // ---------------------------------------------------------------- objects
            Add("object.list", "→ [{id, name, kind}]", p =>
            {
                var a = new JsonArray();
                if (R is WorldRunner wr)
                {
                    foreach (var o in wr.World.Objects) a.Add(new JsonObject { ["id"] = o.Id, ["name"] = o.Name, ["kind"] = o.Kind.ToString().ToLowerInvariant(), ["static"] = o.IsStatic });
                }
                else
                {
                    foreach (var id in R.ObjectIds()) a.Add(new JsonObject { ["id"] = id, ["name"] = R.NameOf(id), ["kind"] = id.Split(':')[0] });
                }

                return a;
            });
            Add("object.get_pose", "{id} → {position, orientation[x,y,z,w], rpy, linear_velocity, angular_velocity, state_time}", p => Pose(ObjectId(J.ReqStr(p, "id"))));

            // ---------------------------------------------------------------- machines [api] (Sandbox/MachineQuantities.cs)
            Add("machine.list", "→ [{id, name, part, quantities:[{key, label, unit}]}] — cylinders, hydraulic and pneumatic units, grippers, conveyors, light curtains, sensors, PLCs, arms, vessels, blades, propellers, fans, pumps, magnets", p =>
            {
                var a = new JsonArray();
                foreach (var g in Machines().GroupBy(q => q.Object))
                {
                    var qs = new JsonArray();
                    foreach (var q in g) qs.Add(new JsonObject { ["key"] = q.Key, ["label"] = CatalogueEnglish.Of(q.Label), ["unit"] = CatalogueEnglish.Of(q.Unit) });
                    a.Add(new JsonObject { ["id"] = g.Key.Id, ["name"] = g.Key.Name, ["part"] = g.Key.PartId, ["quantities"] = qs });
                }

                return a;
            });
            Add("machine.get", "{id} → {key: value} — the machine's state now (pressure bar, vacuum kPa, position m, flow L/min, thrust N …)", p => Machine(ObjectId(J.ReqStr(p, "id"))));
            AddControlMethods();   // [elle-isletme]
            // [h12] a PLC seen whole: its inputs and outputs, every variable, whether it runs and why not
            // [h12] the world's cables: current, voltage, heat, burnt; plugs and the rope's pull
            Add("cable.list", "→ [{id, name, a, b, awg, length_m, current_a, drop_v, power_w, burnt, plug_a, plug_b, tension_a_n, tension_b_n, slid_a_m, slid_b_m, resistance_ohm, temperature_c, insulation, melted, arcing, physics}]", p =>
            {
                var w = WorldOnly("cable.list");
                return new JsonArray(w.World.Cables.Select(c => (JsonNode)w.CableState(c)).ToArray());
            });
            Add("cable.get", "{id (an id or a name)} → one item of cable.list", p =>
            {
                var w = WorldOnly("cable.get");
                string key = J.ReqStr(p, "id");
                var c = w.World.Cables.FirstOrDefault(x => x.Id == key) ?? w.World.Cables.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                    ?? throw ApiException.Missing("cable", key);
                return w.CableState(c);
            });
            // [h12] the flexible bodies: deflection, moment, stresses against yield, plastic hinges, piece by piece
            Add("flex.list", "→ [{id, name}] — flexible bodies", p =>
            {
                var w = WorldOnly("flex.list");
                return new JsonArray(w.World.Objects.Where(WorldPhysics.IsFlexible).Select(o => (JsonNode)new JsonObject { ["id"] = o.Id, ["name"] = o.Name }).ToArray());
            });
            // [canli-mentese] living hinges: each band's fold, moment, strain, set, folds counted and fatigue, and how it broke
            Add("hinge.list", "→ [{id, name, bands}] — parts with a living hinge", p =>
            {
                var w = WorldOnly("hinge.list");
                // [mesh-bolge] a model's flexible regions bend as living hinges too
                int Bands(WorldObject o) => WorldPhysics.IsHinged(o) ? WorldPhysics.HingeCuts(o).Length : w.Physics?.LivingHingesOf(o.Id)?.Count ?? 0;
                return new JsonArray(w.World.Objects.Where(o => Bands(o) > 0).Select(o => (JsonNode)new JsonObject
                {
                    ["id"] = o.Id, ["name"] = o.Name, ["bands"] = Bands(o),
                }).ToArray());
            });
            Add("hinge.get", "{id} → {thickness_m, length_m, width_m, stiffness_nm_per_rad, yield_fold_deg, tear_fold_deg, bands:[{at_m, angle_deg, moment_nm, strain, peak_strain, yielded, set_angle_deg, cycles, damage, life_folds, broken, broken_by}]}", p =>
            {
                var w = WorldOnly("hinge.get");
                string key = J.ReqStr(p, "id"), id = ObjectId(key);
                var o = w.World.Find(id);
                var bands = w.Physics?.LivingHingesOf(id);
                if (o == null || bands == null || bands.Count == 0) throw ApiException.Missing("hinge", key);
                // [mesh-bolge] a model's bands are measured from their faces, each its own: the first stands for the part
                static (double Thickness, double Length, double Width, double Stiffness, double YieldFold, double TearFold) Of(LivingHinge h) =>
                    (h.Thickness, h.Length, h.Width, h.Stiffness, 2 * h.Length * (h.Material.Yield / h.Material.E) / h.Thickness, 2 * h.Length * h.Material.Elongation / h.Thickness);
                var b = WorldPhysics.IsHinged(o) ? WorldPhysics.HingeBand(o) : Of(bands[0]);
                const double deg = 180 / Math.PI;
                return new JsonObject
                {
                    ["id"] = o.Id, ["name"] = o.Name, ["material"] = bands[0].Material.Name,
                    ["thickness_m"] = J.N(b.Thickness), ["length_m"] = J.N(b.Length), ["width_m"] = J.N(b.Width),
                    ["stiffness_nm_per_rad"] = J.N(b.Stiffness), ["yield_fold_deg"] = J.N(b.YieldFold * deg), ["tear_fold_deg"] = J.N(b.TearFold * deg),
                    ["bands"] = new JsonArray(bands.Select(h => (JsonNode)new JsonObject
                    {
                        ["at_m"] = J.N(h.At), ["thickness_m"] = J.N(h.Thickness), ["length_m"] = J.N(h.Length), ["width_m"] = J.N(h.Width), ["material"] = h.Material.Name,
                        ["angle_deg"] = J.N(h.Angle * deg), ["moment_nm"] = J.N(h.Moment), ["strain"] = J.N(h.Strain),
                        ["peak_strain"] = J.N(h.PeakStrain), ["yielded"] = h.Yielded, ["set_angle_deg"] = J.N(h.SetAngle * deg),
                        ["cycles"] = J.N(h.Cycles), ["damage"] = J.N(h.Damage), ["life_folds"] = J.N(h.Life),
                        ["broken"] = h.Broken, ["broken_by"] = h.BrokenBy,
                    }).ToArray()),
                };
            });
            Add("flex.get", "{id} → {tip_deflection_m, moment_nm, equivalent_stress_pa, yield_pa, safety, plastic, pieces_stress_pa[] …}", p =>
            {
                var w = WorldOnly("flex.get");
                string id = ObjectId(J.ReqStr(p, "id"));
                var reading = w.Physics?.FlexStateOf(id) ?? throw ApiException.Missing("flex", J.ReqStr(p, "id"));
                var o = Flex(id, reading, w.Physics!.FlexPieceStresses(id));
                if (w.Physics.FlexPieces(id, render: false) is { } pieces)
                    o["pieces"] = new JsonArray(pieces.Select(x => (JsonNode)new JsonObject { ["position"] = J.V(x.Position), ["orientation"] = J.Q(x.Orientation), ["length_m"] = J.N(x.Length) }).ToArray());
                return o;
            });
            // [h12] temperatures, liquids and the steam above them
            // [cf-enerji-defteri] the world's energy books: each account's store, what came in and went out, what it is short of
            Add("energy.balance", "{reset?, mute?[]} → {accounts[{account, store_j, in_j, out_j, unaccounted_j}], flows[{from, to, joules}], sites[{site, site_tr, from, to, joules}], total_flow_j, unaccounted_share}", p =>
                EnergyBalanceJson(WorldOnly("energy.balance"), p));
            // [h-temas-kuvvet] every contact of the last physics substep: where, between whom, the normal and friction forces
            Add("contacts.list", "{object?, min_force_n=0} → [{a, a_name, b, b_name, point, normal, normal_force_n, friction_force_n, friction[x,y,z], slip_speed_m_s, penetration_m, asleep?, wheel?}] — the contacts now (b null: the floor)", p =>
            {
                var w = R is VehicleRunner ? R : WorldOnly("contacts.list");
                double min = J.Num(p, "min_force_n", 0, 1e9) ?? 0;
                string? only = J.Str(p, "object") is { } key ? ObjectId(key) : null;
                var (samples, awake) = PhysicsLayers.ContactsNow(w);
                var list = new JsonArray();
                for (int k = 0; k < samples.Count; k++)
                {
                    var c = samples[k];
                    if (only != null && w.LabelOf(c.A).Id != only && (c.B == null || w.LabelOf(c.B).Id != only)) continue;
                    if (c.NormalForce < min) continue;
                    list.Add(PhysicsLayers.ContactRow(w, c, k >= awake));
                }

                if (w is VehicleRunner v)   // [arac-temas] its wheels, by their places
                    foreach (var (role, c) in v.WheelContacts())
                    {
                        if (only != null && only != VehicleRunner.VehicleId && (c.B == null || w.LabelOf(c.B).Id != only) || c.NormalForce < min) continue;
                        var row = PhysicsLayers.ContactRow(w, c, false);
                        row["wheel"] = role;
                        list.Add(row);
                    }

                return list;
            });
            Add("thermal.list", "→ [{id, name, temperature_c, surface_max_c, surface_mean_c, core_c, mean_c, min_c, max_c, lumped}] — each object's temperature (temperature_c: its hottest outer surface) and its spread", p =>
            {
                var w = WorldOnly("thermal.list");
                return new JsonArray(w.World.Objects.Select(o =>
                {
                    var row = new JsonObject { ["id"] = o.Id, ["name"] = o.Name, ["temperature_c"] = J.N(w.Physics?.TemperatureOf(o.Id) ?? w.World.Environment.AmbientC) };
                    // [h-isil-ayrim] its surface's hottest and mean, its core, its mean, its range apart
                    if (w.Physics?.ThermalDetail(o.Id) is { } t)
                    {
                        row["surface_max_c"] = J.N(t.SurfaceMax);
                        row["surface_mean_c"] = J.N(t.SurfaceMean);
                        row["core_c"] = J.N(t.Core);
                        row["mean_c"] = J.N(t.Mean);
                        row["min_c"] = J.N(t.Min);
                        row["max_c"] = J.N(t.Max);
                        row["lumped"] = t.Lumped;
                    }

                    return (JsonNode)row;
                }).ToArray());
            });
            Add("liquid.list", "→ [{id, name, temperature_c, boiling_c, boiled_kg, evaporated_kg, vapour_rate_kg_s, condensed_kg}]", p =>
            {
                var w = WorldOnly("liquid.list");
                return new JsonArray((w.Physics?.Liquids ?? Array.Empty<WorldPhysics.LiquidItem>()).Select(l => (JsonNode)new JsonObject
                {
                    ["id"] = l.Object.Id, ["name"] = l.Object.Name, ["temperature_c"] = J.N(w.Physics!.TemperatureOf(l.Object.Id)), ["boiling_c"] = J.N(l.BoilingTemperature),
                    ["boiled_kg"] = J.N(l.Boiled), ["evaporated_kg"] = J.N(l.Evaporated), ["vapour_rate_kg_s"] = J.N(l.VapourRate), ["condensed_kg"] = J.N(l.Condensed),
                }).ToArray());
            });
            Add("vapour.get", "{max=200} → {parcels, vapour_kg, mist_kg, balance:{left_kg, in_air_kg, mist_kg, mixed_kg, condensed_kg, film_kg, dripped_kg, pending_kg, unaccounted_kg, dew_kg, dried_kg}, field:[{position, radius_m, vapour_density, mist_density, opacity, temperature_c, age_s, species, source}]}", p =>
            {
                var w = WorldOnly("vapour.get");
                int max = J.Int(p, "max") ?? 200;
                if (max < 0 || max > 3000) throw ApiException.BadParam("max", "must be within 0 … 3000");
                var all = w.Physics?.Vapour ?? Array.Empty<WorldPhysics.VapourParcel>();
                // [vapour] where everything the liquids gave off is (from an outside review: the air alone left a tenth out)
                var ph = w.Physics;
                double left = 0, mixed = 0, condensed = 0, film = 0, dripped = 0, pending = 0;
                if (ph != null)
                {
                    foreach (var l in ph.Liquids)
                    {
                        left += l.Evaporated + l.Boiled;
                        dripped += l.Condensed;
                        pending += ph.VapourPendingOf(l);
                        film += ph.VapourFrom(l).Condensed - l.Condensed;
                    }

                    foreach (var sp in ph.VapourSpecies)
                    {
                        var t = ph.VapourOf(sp);
                        mixed += t.Mixed;
                        condensed += t.Condensed;
                    }
                }

                double air = all.Sum(v => v.Vapour), mist = all.Sum(v => v.Mist);
                return new JsonObject
                {
                    ["parcels"] = all.Count,
                    ["vapour_kg"] = J.N(air),
                    ["mist_kg"] = J.N(mist),
                    ["balance"] = new JsonObject
                    {
                        ["left_kg"] = J.N(left), ["in_air_kg"] = J.N(air), ["mist_kg"] = J.N(mist), ["mixed_kg"] = J.N(mixed),
                        ["condensed_kg"] = J.N(condensed), ["film_kg"] = J.N(film), ["dripped_kg"] = J.N(dripped), ["pending_kg"] = J.N(pending),
                        ["unaccounted_kg"] = J.N(left - (air + mist + mixed + condensed + pending)),
                        ["dew_kg"] = J.N(ph?.DewCondensed ?? 0), ["dried_kg"] = J.N(ph?.CondensateDried ?? 0),
                    },
                    // the steam field as its parcels, the densest first
                    ["field"] = new JsonArray(all.OrderByDescending(v => v.VapourDensity).Take(max).Select(v => (JsonNode)new JsonObject
                    {
                        ["position"] = J.V(v.Position), ["radius_m"] = J.N(v.Radius), ["vapour_density"] = J.N(v.VapourDensity), ["mist_density"] = J.N(v.MistDensity),
                        ["opacity"] = J.N(v.Opacity), ["temperature_c"] = J.N(v.Temperature), ["age_s"] = J.N(v.Age), ["species"] = v.Species, ["source"] = v.Source.Object.Id,
                    }).ToArray()),
                };
            });
            Add("plc.list", "→ [{id, name, running, fault}]", p => new JsonArray(Plcs().Select(m => (JsonNode)new JsonObject
            {
                ["id"] = m.Object.Id, ["name"] = m.Object.Name, ["running"] = m.Running, ["fault"] = PlcFault(m)
            }).ToArray()));
            Add("plc.get", "{id} → {running, fault, scans, scan_us, clock_ms, inputs[], outputs[], variables{}, step?}", p => Plc(PlcFor(J.ReqStr(p, "id"))));
            Add("plc.set", "{id, name, value: number | bool | text} — writes a variable as the HMI does (held until the program changes it) → plc.get", p =>
            {
                var m = PlcFor(J.ReqStr(p, "id"));
                string name = J.ReqStr(p, "name");
                var prog = m.Program ?? throw new ApiException(ApiException.Unsupported, "PLC '" + m.Object.Id + "' has no program that builds", "no_program", "id");
                var tag = prog.Tags.FirstOrDefault(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
                if (tag.Name == null) throw ApiException.Missing("variable", name, m.Object.Id);
                if (!tag.Writable) throw ApiException.BadParam("name", "'" + tag.Name + "' is an input: its pin sets it every scan");
                bool written = tag.Type == StType.String
                    ? prog.WriteText(tag.Name, J.ReqStr(p, "value"))
                    : prog.Write(tag.Name, p?["value"] is JsonValue b && b.TryGetValue(out bool flag) ? (flag ? 1 : 0) : J.ReqNum(p, "value", -1e15, 1e15));
                if (!written) throw ApiException.BadParam("value", "'" + tag.Name + "' (" + tag.TypeName + ") does not take it");
                return Plc(m);
            });
            Add("object.set_pose", "{id, position?, orientation?[x,y,z,w] | rpy_deg?, keep_velocity?, velocity?[x,y,z] m/s, angular_velocity?[x,y,z] rad/s} — the whole assembly moves together; given a velocity, the assembly moves with it as a rigid body", p =>
            {
                string id = ObjectId(J.ReqStr(p, "id"));
                var q = J.Quat(p, "orientation");
                if (q == null && J.Vec(p, "rpy_deg", 3600) is { } rpy) q = J.FromRpy(rpy.X * Math.PI / 180, rpy.Y * Math.PI / 180, rpy.Z * Math.PI / 180);
                // [api-errors] a place within 100 km: 1e308 m was taken and the solver then stopped with a circuit's message
                var v = J.Vec(p, "velocity", 1e4);   // [set-velocity] a thrown, shot or crashing body: up to 10 km/s
                var w = J.Vec(p, "angular_velocity", 1e5);
                R.SetPose(id, J.Vec(p, "position", 1e5), q, !J.Bool(p, "keep_velocity", false) && v == null && w == null);
                if (v != null || w != null) R.SetVelocity(id, v, w);
                return Pose(id);
            });

            // ---------------------------------------------------------------- sensors
            Add("sensor.list", "→ [{name, type, object, ...}]", p => R.Sensors.List());
            Add("sensor.types", "→ [type] — the types sensor.add takes", p => J.Strs(SensorRegistry.Types));
            Add("sensor.read", "{name | names[], truth?: bool} → its reading, or their readings; truth: true adds each sensor's noise-free value at the same instant", p =>
            {
                var names = J.StrList(p, "names");
                if (names.Count == 0 && J.Str(p, "name") is { } one)
                {
                    var reading = R.Sensors.Read(one);
                    if (J.Bool(p, "truth", false)) reading["truth"] = R.Sensors.ReadTruth(one);   // [sensor-zaman-esit]
                    return reading;
                }
                var o = new JsonObject();
                foreach (var n in names.Count > 0 ? names : R.Sensors.All.Where(s => s.Type != "camera" && s.Type != "depth").Select(s => s.Name).ToList())
                {
                    var read = Observe(n);
                    if (J.Bool(p, "truth", false) && read is JsonObject withTruth && R.Sensors.TryGet(n, out _)) withTruth["truth"] = R.Sensors.ReadTruth(n);   // [api-deger-turu] was left out of several
                    o[n] = read;
                }

                return o;
            });
            Add("sensor.add", "{name?, type, object?, offset?[x,y,z], rpy_deg?[r,p,y] | rotation?[x,y,z,w], temporary?: bool, params?{}, ...params (" + SensorRegistry.SettingsText() + ")} → {name, type, object, offset, rotation, params}", p => AddSensor(R, p));
            Add("sensor.remove", "{name} → bool", p => R.Sensors.Remove(J.ReqStr(p, "name")));

            // ---------------------------------------------------------------- actuators
            Add("actuator.list", "→ [{name, type, modes[], commanded, ...}] — motors, servos, drivers", p => R.ListActuators());
            Add("actuator.set", "{name, mode: voltage|duty|speed|torque|angle|release, value? | duty? (mode duty) | angle? (mode angle), max_torque?, supply?}", p => R.SetActuator(J.ReqStr(p, "name"), p!));
            Add("actuator.release", "{name? (all of them when none is given)}", p =>
            {
                if (J.Str(p, "name") is { } n) R.ReleaseActuator(n);
                else R.ReleaseAll();
                return true;
            });
            Add("pin.write", "{board?, pin, mode: high|low|input|pullup|pwm|servo|release, duty?, frequency?, angle?}", p =>
            {
                R.WritePin(J.Str(p, "board"), J.ReqStr(p, "pin"), J.ReqStr(p, "mode"), J.Num(p, "duty", 0), J.Num(p, "frequency", 490), J.Num(p, "angle", 90));
                return R.ReadPin(J.Str(p, "board"), J.ReqStr(p, "pin"));
            });
            Add("pin.read", "{board?, pin} → {voltage, level, mode, pwm_duty}", p => R.ReadPin(J.Str(p, "board"), J.ReqStr(p, "pin")));
            Add("drive.differential", "{v: number (m/s), w=0 (rad/s), left?[], right?[], base? (the body they carry), wheel_radius?, track?, mode?: speed|voltage, max_speed?, max_torque?, supply? (V)}", p =>
                R.DriveDifferential(J.ReqNum(p, "v"), J.Num(p, "w", 0), p ?? new JsonObject()));
            Add("drive.stop", "→ true — lets the wheels go", p =>
            {
                R.ReleaseAll();
                return true;
            });

            // ---------------------------------------------------------------- flight (UAV)
            Add("flight.status", "→ {armed, mode, throttle, altitude, roll, pitch, yaw, ...}", p => V.FlightStatus());
            Add("flight.arm", "{armed=true}", p => V.SetFlight(new JsonObject { ["armed"] = J.Bool(p, "armed", true) }));
            Add("flight.set", "{throttle? (0 … 1), roll? (−1 … 1), pitch? (−1 … 1), yaw? (−1 … 1), mode?: angle|altitude, target_altitude? (m), armed?}", p => V.SetFlight(p ?? new JsonObject()));
            Add("flight.motors", "{duty[4]} — over the flight controller's own while it is armed", p =>
            {
                var fc = V.Flight;
                if (!(J.Get(p, "duty") is JsonArray d) || d.Count > 4) throw ApiException.BadParam("duty", "expected [d1, d2, d3, d4] (null releases one)");
                var duties = new double?[d.Count];
                for (int i = 0; i < d.Count; i++) duties[i] = d[i] == null ? (double?)null : J.Item(d, i, "duty");
                for (int i = 0; i < duties.Length; i++)
                {
                    var o = fc.Outputs[i];
                    if (o == null) continue;
                    if (duties[i] is { } duty) R.SetDriverDuty(o, duty);
                    else R.ReleaseDriver(o);
                }

                return V.FlightStatus();
            });

            // ---------------------------------------------------------------- serial / firmware
            Add("serial.read", "{board?, clear=true} → {refdes: text}", p =>
            {
                var o = new JsonObject();
                foreach (var kv in R.ReadSerial(J.Str(p, "board"), J.Bool(p, "clear", true))) o[kv.Key] = kv.Value;
                return o;
            });
            Add("serial.write", "{text, board?}", p =>
            {
                string text = J.ReqStr(p, "text");
                string? board = J.Str(p, "board");
                R.WriteSerial(text, board);
                _inputs.Note(R.Time, InputEvent.Serial, board ?? string.Empty, 0, text);   // [api-girdi-oynat]
                return true;
            });
            Add("firmware.set", "{board, hex? | path?} — loaded at a reset; an AVR board takes a HEX, an ESP32 an ESP-IDF project's .elf or its folder (path); another chip's program is refused", p =>
            {
                var b = R.ResolveBoard(J.Str(p, "board"));
                // [d8-3] an ESP32's program built with ESP-IDF: its .elf, its project folder or its project_description.json
                if (J.Str(p, "path") is { } idfPath && (idfPath.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) || idfPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || Directory.Exists(SafePath(idfPath))))
                {
                    string full = SafePath(idfPath);
                    if (!SimRunner.IsEsp32Part(b.PartId)) throw ApiException.BadParam("path", b.PartId + " does not run an ESP-IDF program: that is an ESP32's; give this board a HEX, or its sketch to firmware.build");
                    if (Firmware.Esp32.EspIdfProject.Find(full) is not { } idf) throw ApiException.BadParam("path", "no ESP-IDF application .elf there (build the project with idf.py build)");
                    try
                    {
                        Firmware.Esp32.EspIdfProject.Check(File.ReadAllBytes(SafePath(idf.Elf)));   // [esp-elf] (a project's description may name a build folder anywhere)
                    }
                    catch (InvalidDataException ex)
                    {
                        throw ApiException.BadParam("path", Told.Of(ex).English);
                    }

                    R.FirmwareOverrides[b.RefDes] = "elf:" + full;
                    return b.ToJson();
                }

                string? hex = J.Str(p, "hex") ?? (J.Str(p, "path") is { } path ? File.ReadAllText(SafePath(path, ".hex", ".ihex")) : null);
                // [esp-elf] an ESP32, a Pico or an STM32 took a HEX without a word and ran on as before
                if (hex != null && SimRunner.IsHalModelPart(b.PartId))
                    throw ApiException.BadParam(J.Str(p, "hex") != null ? "hex" : "path", b.PartId + " does not run a HEX: give its sketch to firmware.build" + (SimRunner.IsEsp32Part(b.PartId) ? ", or an ESP-IDF project's .elf" : string.Empty));
                if (hex == null) R.FirmwareOverrides.Remove(b.RefDes);
                else R.FirmwareOverrides[b.RefDes] = hex;
                return b.ToJson();
            });
            Add("firmware.enable", "{enabled} — the boards' firmware on or off (resets)", p =>
            {
                R.Options.Firmware = J.Bool(p, "enabled", true);
                R.Reset();
                return R.Status();
            });

            RegisterBehaviors();   // [davranis-api]
            RegisterJoints();   // [eklem-api]
            RegisterPanel();   // [panel-api]
            RegisterPlc();   // [plc-api]
            RegisterInstruments();   // [alet-api]

            // ---------------------------------------------------------------- circuit
            Add("circuit.voltage", "{node: text (a net's name, or \"object:pin\")} → number (V)", p => J.N(R.NodeVoltage(J.ReqStr(p, "node"))));
            Add("circuit.part", "{ref: \"O3\" | \"O1/R2\" | refdes} → its current, temperature and faults, and how much of its ratings it uses and has used at most", p =>
                R.PartState(R.PartRef(J.ReqStr(p, "ref"))));
            Add("circuit.signals", "{prefix?, max?} → {name: value} — the solver's signals, all of them or the first max", p => R.Signals(J.Str(p, "prefix") ?? string.Empty, J.Int(p, "max", 1, 1_000_000) ?? int.MaxValue));   // [kesik-liste]
        }

        // ================================================================ load / reset / step

        /// <summary>
        /// [api-0.13] The bytes of the file the world was loaded from, as they were read: a snapshot keeps them, so a restore
        /// loads the world it was taken in even when the file has changed since (it read the file again: a box moved in the
        /// file after the snapshot came back moved).
        /// </summary>
        private byte[]? _loadedFile;

        /// <summary>[api-0.13] A project from its file's bytes: a package (a zip), or a first-version project (one schematic's JSON).</summary>
        private static ProjectPackage ProjectFrom(byte[] bytes, string path)
        {
            if (bytes.Length > 1 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K') return ProjectPackage.FromBytes(bytes);
            string copy = Path.Combine(Path.GetTempPath(), "rw-project-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
            try
            {
                File.WriteAllBytes(copy, bytes);
                return ProjectPackage.Load(copy);
            }
            finally
            {
                File.Delete(copy);
            }
        }

        private void Load(JsonObject p, byte[]? file = null)
        {
            _loadNotes = null;
            _scriptsNext?.Dispose();   // [davranis-api] a load before this one that failed
            _scriptsNext = null;
            // [rest-start] "rest": the circuit powered up at t = 0 (every capacitor empty, every inductor still), as a real one;
            // "steady" (the default): from its DC operating point, as if it had been on for ever
            string start = J.Str(p, "start") ?? "steady";
            if (start != "rest" && start != "steady") throw ApiException.BadParam("start", "one of rest | steady");
            // [ornek-dili] the language of a ready example's names and programs, and of what the built-in programs print
            string language = J.Str(p, "language") ?? "en";
            if (language != "en" && language != "tr") throw ApiException.BadParam("language", "one of en | tr");
            bool english = language == "en";
            var options = new RunnerOptions
            {
                EnglishPrograms = english,
                StartAtRest = start == "rest",
                Library = _host.Library,
                Seed = J.Int(p, "seed", 0),
                Clock = J.Num(p, "clock", 0, 4.29e9),   // [per-surec] the date and time it starts at
                Firmware = J.Bool(p, "firmware", true),
                CableRopes = J.Bool(p, "cable_ropes", false),   // [api-fis] the cables as ropes from the core's pin places
                Network = J.Bool(p, "network", false),   // [e-modbus-basliksiz] the world's Modbus TCP and OPC UA servers
                MaxStep = J.Num(p, "max_step", 1e-9, 0.1) ?? 2e-4,
                RelTol = J.Num(p, "rel_tol", 1e-9, 0.5) ?? 1e-3,
                EnableDamage = J.Bool(p, "damage", true),
                TellsBehaviors = true,   // [davranis-api]
                Fast = FastMode(p) ?? false,   // [h13]
                IsolateScripts = J.Get(p, "isolate_scripts") != null ? J.Bool(p, "isolate_scripts", false) : (bool?)null,   // [e-ayri-surec]
                Esp32Builder = _host.Esp32Builder,
                Rp2040Builder = _host.Rp2040Builder,
                AvrBuilder = _host.AvrBuilder
            };
            options.FirmwareSearchPath.AddRange(_host.FirmwareSearchPath);
            options.Workspace = _host.Workspace;   // [calisma-klasoru]
            SimRunner runner;
            string? path = J.Str(p, "path");
            string? example = J.Str(p, "example");
            string? json = J.Str(p, "world_json");
            byte[]? read = null;
            if (path != null)
            {
                path = SafePath(path, WorldDocument.Extension, ".rwproj", ".rwpkg", ".json");
                if (file == null && !File.Exists(path)) throw ApiException.Missing("file", path);
                read = file ?? File.ReadAllBytes(path);
                if (path.EndsWith(WorldDocument.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    var world = WorldDocument.FromBytes(read);
                    ApplyEnvironment(world, p);
                    runner = new WorldRunner(world, options, GeometryFor(world, path, J.Str(p, "geometry")));
                }
                else
                {
                    runner = ProjectRunner(ProjectFrom(read, path), options, p);
                }
            }
            else if (J.Str(p, "project_data") is { } data)
            {
                // [d12-6] a project's .rwproj bytes in base64: the circuit built through the API (circuit.run) loads this way
                ProjectPackage pkg;
                try
                {
                    pkg = ProjectPackage.FromBytes(Convert.FromBase64String(data));
                }
                catch (Exception ex) when (ex is FormatException || ex is InvalidDataException || ex is JsonException || ex is IOException)
                {
                    throw new ApiException(ApiException.InvalidParams, "'project_data': " + Told.Of(ex).English, "invalid_project", "project_data");
                }

                runner = ProjectRunner(pkg, options, p);
            }
            else if (J.Str(p, "world_data") is { } worldData)
            {
                // [terrain] a world's .rwworld bytes in base64, its terrain and embedded designs with it: world.edit and edit.undo
                // build the edited world again this way
                WorldDocument world;
                try
                {
                    world = WorldDocument.FromBytes(Convert.FromBase64String(worldData));
                }
                catch (Exception ex) when (ex is FormatException || ex is InvalidDataException || ex is JsonException || ex is IOException)
                {
                    throw new ApiException(ApiException.InvalidParams, "'world_data': " + Told.Of(ex).English, "invalid_world", "world_data");
                }

                ApplyEnvironment(world, p);
                runner = new WorldRunner(world, options, GeometryFor(world, null, J.Str(p, "geometry")));
            }
            else if (json != null)
            {
                WorldDocument world;
                try
                {
                    world = WorldDocument.FromJsonStrict(json);
                }
                catch (Exception ex) when (ex is JsonException || ex is InvalidDataException)
                {
                    throw new ApiException(ApiException.InvalidParams, "'world_json': " + Told.Of(ex).English, "invalid_world", "world_json");
                }

                ApplyEnvironment(world, p);
                runner = new WorldRunner(world, options, GeometryFor(world, null, J.Str(p, "geometry")));
            }
            else if (example != null)
            {
                // [api-sablon] the built-in vehicles first (their names came first), then every world the core builds by
                // the app's template names (Sandbox/WorldCatalog)
                // a name both carry ("line-follower") is the vehicle; "world": true opens the app's world of that name
                // [hazir-devre-api] and "esp32-neopixel", a world and a circuit, is the world; "world": false opens the circuit
                bool? asWorld = J.Get(p, "world") is { } ? J.Bool(p, "world", false) : (bool?)null;
                using var asWritten = NewNames.In(null);   // an example is built as it is written, and put into the language whole
                if (asWorld != true && VehicleRunner.Template(example, options.Library) is { } sch)
                {
                    using var said = NewNames.In(english);   // [api-metin] the arena it stands in is made with the run
                    runner = VehicleRun(english ? ExampleText.InEnglish(sch) : sch, null, options, p);
                }
                else if (asWorld != true && (asWorld == false || !WorldCatalog.Names.Contains(example, StringComparer.OrdinalIgnoreCase)) && CircuitExamples.Build(example, options.Library) is { } circuit)
                {
                    runner = new CircuitRunner(english ? ExampleText.InEnglish(circuit) : circuit, null, options, J.Celsius(p, "ambient", 25));
                }
                else
                {
                    var world = WorldCatalog.Build(example, options.Library)
                        ?? throw ApiException.BadParam("example", WorldCatalog.AppOnly.Contains(example, StringComparer.OrdinalIgnoreCase)
                            ? "'" + example + "' is built only in the app for now; one of " + string.Join(" | ", Examples)
                            : J.Bool(p, "world", false) && Examples.Contains(example, StringComparer.OrdinalIgnoreCase)
                                ? "'" + example + "' is a " + (CircuitExamples.Names.Contains(example, StringComparer.OrdinalIgnoreCase) ? "circuit" : "vehicle") + ", not a world: leave 'world' out, or one of " + string.Join(" | ", WorldCatalog.Names)
                                : "one of " + string.Join(" | ", J.Bool(p, "world", false) ? WorldCatalog.Names : Examples));
                    if (english) ExampleText.InEnglish(world);
                    ApplyEnvironment(world, p);
                    runner = new WorldRunner(world, options, GeometryFor(world, null, J.Str(p, "geometry")));
                }
            }
            else
            {
                throw ApiException.BadParam("path", "one of path, example, world_json or project_data is required");
            }

            // [api-atomic] The new world is whole, its sensors added, before it takes the old one's place: a sensor that
            // cannot be added leaves the old world loaded, not half of the new one (H4 of the 0.8.0 review).
            try
            {
                var listed = J.Get(p, "sensors") is JsonArray ls ? ls.OfType<JsonObject>().Select(x => J.Str(x, "name")).Where(n => n != null).ToHashSet() : new HashSet<string?>();
                if (runner is WorldRunner wr && wr.World.Sensors is { } saved)
                {
                    wr.World.Sensors = null;   // [api-0.13] the run holds them now (an edit carries them, a save writes them back)
                    foreach (var so in saved)
                        if (!listed.Contains(J.Str(so, "name"))) AddSensor(runner, (JsonObject)so.DeepClone(), true);
                }

                if (J.Get(p, "sensors") is { } list)
                {
                    if (!(list is JsonArray sensors)) throw ApiException.BadParam("sensors", "expected a list of sensors");
                    for (int i = 0; i < sensors.Count; i++)
                    {
                        if (!(sensors[i] is JsonObject so)) throw ApiException.BadParam("sensors[" + i + "]", "expected a sensor (an object)");
                        AddSensor(runner, so);
                    }
                }
            }
            catch
            {
                runner.Dispose();
                throw;
            }

            NoteUnused(runner, p);
            Runner?.Dispose();
            Runner = runner;
            ScriptsStand();
            _inputs = new InputJournal { Clock = runner.Clock };   // [api-girdi-oynat] another run: nothing given to it yet
            _task = null;   // [ai-gorev-kalan] another world: the task is closed (task.open sets it after loading)
            _loadParams = (JsonObject)p.DeepClone();
            _loadParams["clock"] = runner.Clock;   // built again for a snapshot, an edit: the same start
            _loadParams["language"] = language;   // and the same names, whatever the default is where a checkpoint file is read
            _loadedFile = read;
            _worldFile = path != null && J.Get(p, "environment") == null && path.EndsWith(WorldDocument.Extension, StringComparison.OrdinalIgnoreCase) ? path : null;
        }

        /// <summary>[variants-code] A project with a robot assembly runs as a vehicle; a plain circuit runs with its boards' code.</summary>
        private SimRunner ProjectRunner(ProjectPackage pkg, RunnerOptions options, JsonObject p)
        {
            if (pkg.Schematic.Assembly == null || pkg.Schematic.Assembly.Kind == VehicleKind.None)
                return new CircuitRunner(pkg.Schematic, pkg, options, J.Celsius(p, "ambient", 25));
            return VehicleRun(pkg.Schematic, pkg, options, p);
        }

        /// <summary>[devre-kosucu] A vehicle on the arena asked for; the ready arenas are as warm as 'ambient' says.</summary>
        private VehicleRunner VehicleRun(Schematic sch, ProjectPackage? pkg, RunnerOptions options, JsonObject p)
        {
            ApplyArena(sch, p);
            if (sch.Assembly != null && J.Has(p, "environment")) SetGround(sch.Assembly, J.Get(p, "environment"), note => (_loadNotes ??= new List<string>()).Add(note));   // [arac-alani]
            options.AmbientC = J.Celsius(p, "ambient", 25);
            return new VehicleRunner(sch, pkg, options);
        }

        /// <param name="kept">It was kept in a world's file, another version's perhaps: a setting it does not know is left.</param>
        private JsonObject AddSensor(SimRunner r, JsonObject? p, bool kept = false)
        {
            var spec = new SensorSpec
            {
                Name = J.Str(p, "name") ?? string.Empty,
                Type = J.ReqStr(p, "type"),
                Object = J.Str(p, "object") is { } obj ? ObjectId(obj, r) : null,
                Offset = J.Vec(p, "offset", 1e3) ?? Vec3.Zero
            };
            if (J.Vec(p, "rpy_deg", 3600) is { } rpy) spec.Rotation = J.FromRpy(rpy.X * Math.PI / 180, rpy.Y * Math.PI / 180, rpy.Z * Math.PI / 180);
            else if (J.Quat(p, "rotation") is { } q) spec.Rotation = q;
            var prm = p != null ? (JsonObject)p.DeepClone() : new JsonObject();
            foreach (var k in new[] { "name", "type", "object", "offset", "rpy_deg", "rotation", "temporary", "robot" }) prm.Remove(k);   // ("robot": the assembly that brought it)
            // [sensor-params] the settings nested as world.edit nests a part's ("params": {...}) are the sensor's too: they
            // were kept as one setting named "params" and the sensor ran on its defaults
            if (prm["params"] is JsonObject nested)
            {
                prm.Remove("params");
                foreach (var kv in nested)
                    if (!prm.ContainsKey(kv.Key)) prm[kv.Key] = kv.Value?.DeepClone();
            }

            var unused = kept ? null : CheckSettings(spec.Type, prm);
            spec.Params = prm;
            spec.Asked = p != null ? (JsonObject)p.DeepClone() : new JsonObject();
            var s = r.Sensors.Add(spec);
            var d = s.Describe();
            d["name"] = s.Name;
            d["type"] = s.Type;
            d["object"] = s.Object;
            if (unused != null) d["warnings"] = J.Strs(unused);
            return d;
        }

        /// <summary>[api-errors] A count: a whole number, 0 or more.</summary>
        private static int Count(JsonObject? p, string name, int fallback)
        {
            int n = J.Int(p, name, fallback);
            if (n < 0) throw ApiException.BadParam(name, "must be 0 or more");
            return n;
        }

        /// <summary>[ornek-arizasiz] The event codes of the failures the loaded example is built to show (none for the rest).</summary>
        public IReadOnlyList<string> ExpectedFaults => Runner is WorldRunner && J.Str(_loadParams, "example") is { } example ? WorldCatalog.ExpectedFaults(example) : Array.Empty<string>();

        /// <summary>
        /// [api-safe] A path a client named, as a full path inside the host's workspace with one of the allowed extensions.
        /// Outside it the answer says so before anything looks at the file, so it does not tell what exists elsewhere.
        /// </summary>
        private string SafePath(string path, params string[] extensions)
        {
            string full;
            // [uzun-ad] a name no disk takes is the client's slip, said before the file system throws it back as an error of its own
            if (path.Length > 4096 || path.Split('/', '\\').Any(piece => piece.Length > 255)) throw ApiException.BadParam("path", "the path or a name in it is too long");
            try
            {
                full = Path.GetFullPath(_host.Workspace != null && !Path.IsPathRooted(path) ? Path.Combine(_host.Workspace, path) : path);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                throw ApiException.BadParam("path", "must be a valid file path");
            }

            if (_host.Workspace is { } workspace)
            {
                // [api-safe] inside the workspace; a folder asked for (no extension) may be the workspace itself
                if (!WorkFolder.Holds(workspace, full, extensions.Length == 0))
                    throw new ApiException(ApiException.Unauthorized, "The file is outside the API's workspace: " + workspace, "outside_workspace", "path");
            }

            if (extensions.Length > 0 && !extensions.Any(e => full.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
                throw ApiException.BadParam("path", "the extension must be " + string.Join(" | ", extensions));
            return full;
        }

        /// <summary>[api-safe] A world loaded through the API keeps its network servers on this computer unless the host allows more.</summary>
        private void LocalServersOnly(WorldDocument world)
        {
            if (_host.AllowRemoteServers) return;
            foreach (var o in world.Objects)
                if (o.Parameters.TryGetValue("bind", out var bind) && !string.IsNullOrWhiteSpace(bind) && bind.Trim() != "127.0.0.1" && !bind.Trim().Equals("localhost", StringComparison.OrdinalIgnoreCase))
                    o.Parameters["bind"] = "127.0.0.1";
        }

        private IWorldGeometry GeometryFor(WorldDocument world, string? path, string? bakedPath)
        {
            var approx = new ApproximateGeometry(world, _host.Library);
            if (bakedPath != null) return BakedGeometry.Parse(File.ReadAllText(SafePath(bakedPath, ".json")), approx);
            if (_host.Geometry != null) return _host.Geometry(world, path);
            if (path != null && BakedGeometry.TryLoadBeside(path, approx) is { } baked) return baked;
            return approx;
        }

        private JsonNode Reset(JsonObject? p)
        {
            var r = R;
            // [api-atomic] everything checked before the world is reset
            int? seed = J.Int(p, "seed");
            var rnd = J.Get(p, "randomize");
            if (rnd != null && !(rnd is JsonObject)) throw ApiException.BadParam("randomize", "expected {position, yaw_deg, mass, friction}");
            var ro = rnd as JsonObject;
            double position = J.Num(ro, "position", 0, 100) ?? 0.02;
            double yaw = J.Num(ro, "yaw_deg", 0, 360) ?? 5;
            double mass = J.Num(ro, "mass", 0, 0.9) ?? 0, friction = J.Num(ro, "friction", 0, 0.9) ?? 0, sensorNoise = J.Num(ro, "sensor_noise", 0, 0.9) ?? 0;
            var (latencyLo, latencyHi) = LatencyRange(ro);
            if ((mass > 0 || friction > 0) && !(r is WorldRunner)) throw ApiException.BadParam("randomize", "mass and friction are drawn in a world");
            var observe = J.StrList(p, "observe");
            foreach (var n in observe) CheckObservation(n);
            var drawn = r is WorldRunner w ? Physical(w, seed ?? r.Seed, mass, friction) : null;
            if (SensorNoise(r, seed ?? r.Seed, sensorNoise) is { } noises) (drawn ??= new JsonObject())["sensor_noise"] = noises;
            _pendingActions.Clear();
            _actionLatency = latencyHi > latencyLo ? latencyLo + (latencyHi - latencyLo) * new NoiseSource((seed ?? r.Seed) * 7919 + 59).Uniform() : latencyLo;
            if (_actionLatency > 0) (drawn ??= new JsonObject())["action_latency_ms"] = J.N(_actionLatency * 1000);
            bool filmed = Filming, shadowed = _twin != null && ReferenceEquals(_twin.Runner, r);
            r.Reset(seed);   // (it lets go of whatever listened to its steps)
            if (filmed) FilmGoesOn();
            if (shadowed && _twinPump != null) r.AddPump(_twinPump);
            if (rnd != null) r.Randomize(new NoiseSource(r.Seed * 7919 + 17), position, yaw * Math.PI / 180);
            var result = new JsonObject { ["time"] = J.N(r.Time), ["seed"] = r.Seed };
            if (drawn != null) result["randomized"] = drawn;
            if (observe.Count > 0) result["observation"] = ObserveAll(observe);
            _task?.NewEpisode();   // [ai-gorev-kalan]
            return result;
        }

        /// <summary>
        /// [ai-rl-paralel] How long an action takes to reach the machine (s): a command sent over a bus, a controller's cycle. The
        /// episode's own, drawn at reset (randomize action_latency_ms: a number, or [low, high] drawn from the seed).
        /// </summary>
        private double _actionLatency;

        /// <summary>
        /// [api-0.13] What a newly loaded world starts from, whatever loaded it (world.load, an edit, a restore): no action on its
        /// way, no latency, the world's own masses and sensor noise as the basis of any randomization. A restore used to keep
        /// them: a command sent after the snapshot, 100 ms on its way, still arrived in the restored run.
        /// </summary>
        private void Fresh()
        {
            _physicalBase = null;   // [ai-rl-paralel] the new world's own masses are its basis
            _noiseBase = null;
            _actionLatency = 0;
            _pendingActions.Clear();
            _profileMark = null;   // [d6-8] its solvers from its start
        }

        /// <summary>[ai-rl-paralel] Actions on their way: each applied when the run's time reaches its due time.</summary>
        private readonly List<(double Due, JsonObject Action)> _pendingActions = new List<(double, JsonObject)>();

        private static (double Lo, double Hi) LatencyRange(JsonObject? ro)
        {
            switch (J.Get(ro, "action_latency_ms"))
            {
                case null:
                    return (0, 0);
                case JsonArray a when a.Count == 2 && J.TryNumber(a[0], out double lo) && J.TryNumber(a[1], out double hi) && lo >= 0 && hi >= lo && hi <= 10000:
                    return (lo / 1000, hi / 1000);
                default:
                    double ms = J.Num(ro, "action_latency_ms", 0, 10000) ?? throw ApiException.BadParam("randomize.action_latency_ms", "milliseconds, or [low, high]");
                    return (ms / 1000, ms / 1000);
            }
        }

        /// <summary>[ai-rl-paralel] Each added sensor's noise settings as it was asked for, while an episode draws them anew.</summary>
        private Dictionary<SensorSpec, Dictionary<string, double>>? _noiseBase;

        private static readonly string[] NoiseKeys = { "noise", "noise_vertical", "accel_noise", "gyro_noise" };

        /// <summary>
        /// [ai-rl-paralel] Every added sensor's noise (σ: noise, noise_vertical, accel_noise, gyro_noise) drawn within ± the
        /// spread of its own from the episode's seed; no spread puts each back. A sensor without noise stays without.
        /// </summary>
        private JsonObject? SensorNoise(SimRunner r, int seed, double spread)
        {
            if (spread <= 0)
            {
                if (_noiseBase != null)
                    foreach (var (spec, keys) in _noiseBase.Select(kv => (kv.Key, kv.Value)))
                        foreach (var kv in keys) spec.Params[kv.Key] = kv.Value;
                _noiseBase = null;
                return null;
            }

            _noiseBase ??= new Dictionary<SensorSpec, Dictionary<string, double>>();
            var noise = new NoiseSource(seed * 7919 + 47);
            var drawn = new JsonObject();
            foreach (var spec in r.Sensors.Specs.OrderBy(s => s.Name, StringComparer.Ordinal))
            {
                if (!_noiseBase.TryGetValue(spec, out var basis))
                {
                    basis = NoiseKeys.Where(k => J.Num(spec.Params, k) is double v && v > 0).ToDictionary(k => k, k => J.Num(spec.Params, k)!.Value);
                    _noiseBase[spec] = basis;
                }

                if (basis.Count == 0) continue;
                var mine = new JsonObject();
                foreach (var kv in basis.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    double v = kv.Value * (1 + spread * (2 * noise.Uniform() - 1));
                    spec.Params[kv.Key] = v;
                    mine[kv.Key] = J.N(v);
                }

                drawn[spec.Name] = mine;
            }

            return drawn.Count > 0 ? drawn : null;
        }

        /// <summary>[ai-rl-paralel] The world as it was loaded: each free object's mass as the run took it, its own mass setting, the floor's friction.</summary>
        private (WorldRunner Runner, Dictionary<string, (double Built, double? Own)> Masses, double Friction)? _physicalBase;

        /// <summary>
        /// [ai-rl-paralel] Domain randomization: every free object's mass and the floor's friction drawn anew for the episode,
        /// each within ± its spread of the world as loaded, from the episode's seed (the same seed draws the same world); no
        /// spread puts the world back as it was. The draws, to be logged with the episode.
        /// </summary>
        private JsonObject? Physical(WorldRunner w, int seed, double mass, double friction)
        {
            if (mass <= 0 && friction <= 0)
            {
                if (_physicalBase is { } back && ReferenceEquals(back.Runner, w))
                {
                    foreach (var o in w.World.Objects)
                        if (back.Masses.TryGetValue(o.Id, out var m)) o.MassKg = m.Own;
                    w.World.Environment.Friction = back.Friction;
                    _physicalBase = null;
                }

                return null;
            }

            if (!(_physicalBase is { } b0) || !ReferenceEquals(b0.Runner, w))
            {
                var masses = new Dictionary<string, (double, double?)>(StringComparer.OrdinalIgnoreCase);
                foreach (var o in w.World.Objects.Where(o => !o.IsStatic))
                    if (w.Physics?.ObjectMass(o.Id) is double built && built > 0) masses[o.Id] = (built, o.MassKg);
                _physicalBase = (w, masses, w.World.Environment.Friction);
            }

            var basis = _physicalBase!.Value;
            var noise = new NoiseSource(seed * 7919 + 31);
            double Draw(double spread) => 1 + spread * (2 * noise.Uniform() - 1);
            var drawn = new JsonObject();
            if (mass > 0)
            {
                var kg = new JsonObject();
                foreach (var o in w.World.Objects.OrderBy(o => o.Id, StringComparer.Ordinal))
                {
                    if (!basis.Masses.TryGetValue(o.Id, out var m)) continue;
                    o.MassKg = m.Built * Draw(mass);
                    kg[o.Id] = J.N(o.MassKg.Value);
                }

                drawn["mass_kg"] = kg;
            }
            else foreach (var o in w.World.Objects)
                    if (basis.Masses.TryGetValue(o.Id, out var m)) o.MassKg = m.Own;

            w.World.Environment.Friction = friction > 0 ? basis.Friction * Draw(friction) : basis.Friction;
            if (friction > 0) drawn["friction"] = J.N(w.World.Environment.Friction);
            return drawn;
        }

        /// <summary>
        /// [api-0.13] The world as designed, apart from the run: an episode's randomized masses and friction taken back out
        /// (they are the episode's, drawn at its reset, not the design's: a mass drawn once was saved, and kept through an edit
        /// after randomization was turned off), and with <paramref name="sensors"/> the project's sensors added through the API.
        /// </summary>
        private WorldDocument Design(WorldRunner w, bool sensors = false)
        {
            bool drawn = _physicalBase is { } b0 && ReferenceEquals(b0.Runner, w);
            var asked = sensors ? w.Sensors.Specs.Where(s => s.Asked != null && !J.Bool(s.Asked, "temporary", false) && (s.Object == null || w.World.Find(s.Object) != null))
                .Select(s => (JsonObject)s.Asked!.DeepClone()).ToList() : null;
            if (!drawn && (asked == null || asked.Count == 0)) return w.World;
            var copy = w.World.Clone();
            if (drawn)
            {
                var b = _physicalBase!.Value;
                foreach (var o in copy.Objects)
                    if (b.Masses.TryGetValue(o.Id, out var m)) o.MassKg = m.Own;
                copy.Environment.Friction = b.Friction;
            }

            if (asked != null && asked.Count > 0) copy.Sensors = asked;
            return copy;
        }

        /// <summary>[api-atomic] The shortest step a request may take (1 µs): below it a "step" is rounding, not time.</summary>
        public const double MinDt = 1e-6;

        /// <summary>Methods a sim.step action may call: commands that can be tried without effect first.</summary>
        private static readonly string[] ActionMethods =
            { "actuator.set", "actuator.release", "pin.write", "drive.differential", "drive.stop", "flight.arm", "flight.set", "flight.motors", "serial.write", "object.set_pose", "joint.target", "control.set" };

        /// <summary>[h13] "mode": fast or accurate; null when not given.</summary>
        private static bool? FastMode(JsonObject? p) => J.Str(p, "mode") switch
        {
            null => null,
            "fast" => true,
            "accurate" => false,
            _ => throw ApiException.BadParam("mode", "one of fast | accurate"),
        };

        /// <summary>[h13] Fast or accurate mode from the next slice on; without "mode" the mode the run is in.</summary>
        private JsonNode SimMode(JsonObject? p)
        {
            var r = R;
            if (FastMode(p) is bool fast) r.Fast = fast;
            if (J.Get(p, "longer_steps") is { }) r.LongerSteps = J.Bool(p, "longer_steps", false);   // [sakin-adim]
            if (J.Get(p, "side_by_side") is { }) r.SideBySide = J.Bool(p, "side_by_side", false);   // [yan-yana]
            if (J.Get(p, "ropes_beside") is { }) r.RopesBeside = J.Bool(p, "ropes_beside", false);   // [halat-yaninda]
            return new JsonObject
            {
                ["mode"] = r.Fast ? "fast" : "accurate",
                ["longer_steps"] = r.LongerSteps,
                ["side_by_side"] = r.SideBySide,
                ["ropes_beside"] = r.RopesBeside,
                ["firmware_slice_s"] = r.FirmwareSliceNow > 0 ? J.N(r.FirmwareSliceNow) : null,
            };
        }

        private JsonNode Step(JsonObject? p)
        {
            var r = R;
            // [api-atomic] Every parameter is read and checked, every observation name looked up and every action tried
            // without effect before anything changes: a request that answers with an error has changed nothing. It used to
            // apply its actions and step the time, then fail on an observation name (H4 of the 0.8.0 review).
            double dt = J.Num(p, "dt", 0.01);
            if (dt < MinDt || dt > 10) throw ApiException.BadParam("dt", "must be within 1e-6 … 10 s");
            int steps = J.Int(p, "steps", 1);
            double last = 0;   // [api-0.13] a duration's last step, cut short to land on it (0: every step is dt)
            if (J.Num(p, "duration") is { } duration)
            {
                if (!(duration > 0) || duration / dt > 10_000_000) throw ApiException.BadParam("duration", "must be above 0 and at most 1e7 steps of dt");
                // whole steps of dt, then what is left of the duration: 0.15 s at dt 0.1 is 0.1 + 0.05 (rounded to the
                // nearest whole step, 0.15 / 0.1 = 1.4999… ran one step of 0.1 and said nothing)
                steps = (int)Math.Floor(duration / dt + 1e-9);
                double rest = duration - steps * dt;
                if (rest > MinDt) (steps, last) = (steps + 1, rest);
                steps = Math.Max(1, steps);
            }

            if (steps < 0 || steps > 10_000_000) throw ApiException.BadParam("steps", "must be a whole number within 0 … 10 000 000");
            double pace = J.Num(p, "pace", 0, 1e6) ?? 0;
            bool stopOnFailure = J.Bool(p, "stop_on_failure", false);
            bool drain = J.Bool(p, "events", false);
            var observe = J.StrList(p, "observe");
            var actions = new List<JsonObject>();
            if (J.Get(p, "actions") is { } list)
            {
                if (!(list is JsonArray arr)) throw ApiException.BadParam("actions", "expected a list of actions");
                for (int i = 0; i < arr.Count; i++)
                    actions.Add(arr[i] as JsonObject ?? throw ApiException.BadParam("actions[" + i + "]", "expected an action (an object)"));
            }

            r.DryRun = true;
            try
            {
                for (int i = 0; i < actions.Count; i++)
                {
                    try
                    {
                        Act(actions[i]);
                    }
                    catch (ApiException ex)
                    {
                        throw new ApiException(ex.Code, "actions[" + i + "]: " + ex.Message, ex.Reason, "actions[" + i + "]" + (ex.Param != null ? "." + ex.Param : string.Empty));
                    }
                }
            }
            finally
            {
                r.DryRun = false;
            }

            foreach (var n in observe) CheckObservation(n);
            try
            {
                return StepChecked(r, actions, dt, steps, pace, stopOnFailure, drain, observe, last);
            }
            catch (ApiException ex)
            {
                ex.Time ??= r.Time;   // it came after the request had begun to change things: say where the time is
                throw;
            }
        }

        private JsonNode StepChecked(SimRunner r, List<JsonObject> actions, double dt, int steps, double pace, bool stopOnFailure, bool drain, List<string> observe, double last = 0)
        {
            _cancelStep = false;
            _stepping = true;
            try
            {
                return StepLoop(r, actions, dt, steps, pace, stopOnFailure, drain, observe, last);
            }
            finally
            {
                _stepping = false;
                _stepStatus = null;
            }
        }

        /// <summary>[ai-rl-paralel] One step of dt with the actions on their way applied at their due times, the step split there.</summary>
        private double StepWithArrivals(SimRunner r, double dt)
        {
            double end = r.Time + dt, covered = 0;
            while (true)
            {
                for (int k = 0; k < _pendingActions.Count; k++)
                    if (_pendingActions[k].Due <= r.Time + 1e-12)
                    {
                        Act(_pendingActions[k].Action);
                        _pendingActions.RemoveAt(k--);
                    }

                double next = _pendingActions.Count > 0 ? _pendingActions.Min(x => x.Due) : double.PositiveInfinity;
                double to = Math.Min(end, next);
                if (to - r.Time <= 1e-12) return covered;
                double part = r.Step(to - r.Time);
                covered += part;
                if (part <= 0 || r.Halted || to >= end - 1e-12) return covered;
            }
        }

        /// <summary>[api-quick] The status another connection reads while the step runs: the runner's, and how far the step is.</summary>
        private void LeaveStatus(SimRunner r, int done, int steps)
        {
            var s = r.Status();
            s["stepping"] = new JsonObject { ["done"] = done, ["of"] = steps };
            _stepStatus = s.ToJsonString(J.Wire);
        }

        private readonly PaceClock _pace = new PaceClock();

        private JsonNode StepLoop(SimRunner r, List<JsonObject> actions, double dt, int steps, double pace, bool stopOnFailure, bool drain, List<string> observe, double last = 0)
        {
            foreach (var a in actions)
            {
                if (_actionLatency > 0) _pendingActions.Add((r.Time + _actionLatency, a));   // [ai-rl-paralel] on its way
                else Act(a);
            }

            int failedBefore = r.Failed.Count;
            var wall = Stopwatch.StartNew();
            double simTime = 0, lastStatus = 0;
            int done = 0;
            bool truncated = false, cancelled = false;
            if (pace > 0 && !_replaying) _pace.Begin(r, r.Time, pace);
            LeaveStatus(r, 0, steps);
            for (int i = 0; i < steps; i++)
            {
                double h = last > 0 && i == steps - 1 ? last : dt;
                double covered = _pendingActions.Count == 0 ? r.Step(h) : StepWithArrivals(r, h);
                simTime += covered;
                done++;
                Publish(r);   // [api-anlik] its events to the subscribers as they come
                if (pace > 0 && !_replaying) _pace.Wait(covered, r.Time);

                if (wall.Elapsed.TotalSeconds - lastStatus > 0.05)
                {
                    lastStatus = wall.Elapsed.TotalSeconds;
                    LeaveStatus(r, done, steps);
                }

                if (_cancelStep && !_replaying)   // [api-anlik] a restore makes the steps the run took, whatever else is asked
                {
                    cancelled = true;   // [api-quick] sim.cancel from another connection
                    break;
                }

                if (r.Halted || (stopOnFailure && r.Failed.Count > failedBefore)) break;
                if (r.BreakBoard != null) break;   // [d8-7] a sketch stands at a breakpoint
                if (!_replaying && _host.MaxStepWallSeconds > 0 && wall.Elapsed.TotalSeconds > _host.MaxStepWallSeconds)
                {
                    truncated = true;   // [api-safe] one call does not hold the server (and every other client) for ever
                    break;
                }
            }

            double wallTime = wall.Elapsed.TotalSeconds;
            var result = new JsonObject
            {
                ["time"] = J.N(r.Time),
                ["state_time"] = J.N(r.Time - r.StateLag),   // [api-zaman] the bodies' state is of this moment
                ["steps"] = done,
                ["sim_time"] = J.N(simTime),
                ["wall_time"] = J.N(wallTime),
                ["rtf"] = J.N(wallTime > 0 ? simTime / wallTime : double.NaN),
                ["halted"] = r.Halted,
                ["failed"] = J.Strs(r.Failed.OrderBy(x => x, StringComparer.Ordinal)),
                ["events_pending"] = r.PendingEvents,
                ["break"] = r.BreakBoard is Firmware.Esp32.Esp32CoSimulation stop
                    ? new JsonObject { ["board"] = stop.BoardRefDes, ["file"] = stop.BreakPlace.File, ["line"] = stop.BreakPlace.Line }
                    : null,
                ["truncated"] = truncated,
                ["cancelled"] = cancelled
            };
            if (observe.Count > 0) result["observation"] = ObserveAll(observe);
            TrackTask(r, result["observation"] as JsonObject);   // [ai-gorev-kalan] the open task's step
            if (drain) result["events"] = new JsonArray(r.DrainEvents().Select(e => (JsonNode)e.ToJson()).ToArray());
            return result;
        }

        /// <summary>One action of sim.step: {actuator|name, mode, value} | {pin, board?, mode,...} | {drive: {v, w}} | {flight: {...}}.</summary>
        private void Act(JsonObject a)
        {
            if (J.Get(a, "drive") is JsonObject d)
            {
                CheckAction("drive.differential", "drive", d);
                R.DriveDifferential(J.ReqNum(d, "v", -1000, 1000), J.Num(d, "w", -1e4, 1e4) ?? 0, d);
            }
            else if (J.Get(a, "flight") is JsonObject f)
            {
                CheckAction("flight.set", "flight", f);
                V.SetFlight(f);
            }
            else if (J.Str(a, "pin") is { } pin)
            {
                CheckAction("pin.write", "a pin's action", a);
                R.WritePin(J.Str(a, "board"), pin, J.ReqStr(a, "mode"), J.Num(a, "duty", 0), J.Num(a, "frequency", 490), J.Num(a, "angle", 90));
            }
            else if ((J.Str(a, "actuator") ?? J.Str(a, "name")) is { } name)
            {
                CheckAction("actuator.set", "an actuator's action", a, "actuator");
                R.SetActuator(name, a);
            }
            else if (J.Str(a, "method") is { } method)
            {
                if (Array.IndexOf(ActionMethods, method) < 0) throw ApiException.BadParam("method", "an action calls one of " + string.Join(", ", ActionMethods));
                var prm = J.Get(a, "params");
                if (prm != null && !(prm is JsonObject)) throw ApiException.BadParam("params", "must be an object");
                Call(method, prm as JsonObject);
            }
            else
            {
                throw ApiException.BadParam("action", "expected {actuator, mode, value} | {pin, mode} | {drive} | {flight} | {method, params}");
            }
        }

        private JsonObject ObserveAll(IEnumerable<string> names)
        {
            var o = new JsonObject();
            foreach (var n in names) o[n] = Observe(n);
            return o;
        }

        /// <summary>A sensor by name, "pose:&lt;object&gt;", "machine:&lt;object&gt;", "status", "flight", or a part's circuit state ("part:&lt;ref&gt;").</summary>
        private JsonNode? Observe(string name)
        {
            var r = R;
            if (r.Sensors.TryGet(name, out _)) return r.Sensors.Read(name);
            if (name.StartsWith("pose:", StringComparison.Ordinal)) return Pose(ObjectId(name.Substring(5)));
            if (name.StartsWith("machine:", StringComparison.Ordinal)) return Machine(ObjectId(name.Substring(8)));   // [api]
            if (name.StartsWith("part:", StringComparison.Ordinal)) return Call("circuit.part", new JsonObject { ["ref"] = name.Substring(5) });
            if (name.StartsWith("pin:", StringComparison.Ordinal))
            {
                var parts = name.Substring(4).Split('.');
                return parts.Length == 2 ? r.ReadPin(parts[0], parts[1]) : r.ReadPin(null, parts[0]);
            }

            if (name == "status") return r.Status();
            if (name == "flight") return V.FlightStatus();
            throw UnknownObservation(name);
        }

        private static ApiException UnknownObservation(string name) => new ApiException(ApiException.InvalidParams,
            "Unknown observation '" + name + "' (a sensor's name, pose:<object>, machine:<object>, part:<ref>, pin:<board>.<pin>, status or flight)",
            "unknown_observation", "observe");

        /// <summary>
        /// [api-atomic] An observation name checked before a request changes anything. A name that is nothing is the
        /// request's mistake (-32602, reason unknown_…), not a missing thing; the names other than sensors read without side
        /// effects, so they are simply read once (a sensor is not: its noise would move on).
        /// </summary>
        private void CheckObservation(string name)
        {
            var r = R;
            if (r.Sensors.TryGet(name, out _) || name == "status") return;
            if (name == "flight")
            {
                _ = V;
                return;
            }

            if (!(name.StartsWith("pose:", StringComparison.Ordinal) || name.StartsWith("machine:", StringComparison.Ordinal)
                  || name.StartsWith("part:", StringComparison.Ordinal) || name.StartsWith("pin:", StringComparison.Ordinal)))
                throw UnknownObservation(name);
            try
            {
                Observe(name);
            }
            catch (ApiException ex) when (ex.Code == ApiException.NotFound)
            {
                throw new ApiException(ApiException.InvalidParams, "'observe': " + ex.Message, ex.Reason, "observe");
            }
        }

        private (WorldPhysics Physics, List<MachineQuantities.Quantity> List)? _machineList;

        /// <summary>[api] The loaded world's machine quantities (made again when a reset builds new physics).</summary>
        private List<MachineQuantities.Quantity> Machines()
        {
            if (R is not WorldRunner wr || wr.Physics is not { } ph) return new List<MachineQuantities.Quantity>();
            if (_machineList is not { } m || !ReferenceEquals(m.Physics, ph)) _machineList = m = (ph, MachineQuantities.Of(ph, wr.World));
            return m.List;
        }

        private JsonObject Machine(string id)
        {
            var o = new JsonObject();
            foreach (var q in Machines().Where(q => q.Object.Id == id)) o[q.Key] = q.Read();
            if (o.Count == 0) throw ApiException.Missing("machine", id);
            if (R is WorldRunner w && w.Physics?.PlcOf(id) is { } plc)
            {
                // [machine-events] why a PLC is in STOP (a fault while running, or a program that did not compile)
                o["fault"] = plc.Program?.FaultEnglish ?? (plc.Errors.Count > 0 ? string.Join("; ", plc.Errors.Select(e => e.InEnglish())) : null);
            }
            return o;
        }

        /// <summary>[h12] The loaded world's runner, or "unsupported" for a vehicle.</summary>
        /// <summary>[cf-enerji-defteri] The ledger's sites in English (they are booked under Turkish names, as the app shows them).</summary>
        private static readonly Dictionary<string, string> EnergySiteEnglish = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["hücre"] = "cell", ["besleme"] = "supply", ["parça kaybı"] = "part loss", ["motor"] = "motor", ["hücre direnci"] = "cell resistance", ["hücre yangını"] = "cell fire",
            ["Peltier"] = "Peltier", ["fan havası"] = "fan's air", ["pompa"] = "pump", ["mıknatıs"] = "magnet", ["bobin"] = "coil", ["kablo"] = "cable", ["yatak"] = "bearing", ["temas"] = "contact", ["temas (zemin)"] = "contact (floor)",
            ["sıcak gaz"] = "hot gas", ["çiy"] = "dew", ["havaya"] = "to the air", ["buharlaşma ve kaynama"] = "evaporation and boiling", ["yoğuşma"] = "condensation", ["sıvı kaynağı"] = "liquid source", ["ısı kaynağı"] = "heat source",
            ["motor mili"] = "motor shaft", ["servo mili"] = "servo shaft", ["step motor mili"] = "stepper shaft",
            ["eklem sürücüsü"] = "joint drive", ["eklem sürtünmesi"] = "joint friction", ["eklem yayı"] = "joint spring",
            ["eklem sınırı"] = "joint end stop", ["eklem kısıtı"] = "joint hold", ["kayış esnemesi"] = "belt stretch", ["dişli ve kayış"] = "gears and belts", ["yatak (oda)"] = "bearing (room)",
            ["hava"] = "air", ["pervane"] = "propeller", ["tekerlek"] = "wheel", ["sönüm"] = "damping",
            ["yürüyen yüzey"] = "moving surface", ["adımlar arası itiş"] = "push between steps",
            ["makara çekişi"] = "roller traction", ["makineler"] = "machines", ["betik"] = "script", ["fırlatma"] = "launch",
            ["kanatlar"] = "wings", ["gaz"] = "gas", ["paraşüt"] = "parachute", ["sabit kuvvet"] = "constant force", ["zamanlı yük"] = "timed load",
            ["esnek gövdeler"] = "flexible bodies", ["sıvı itişi"] = "liquid push", ["kablo çekişi"] = "cable pull",
            ["buharın duyulur ısısı"] = "vapour's sensible heat", ["ortam"] = "environment", ["damla"] = "drop", ["pil yaşlanması"] = "battery aging", ["yanan hücre"] = "burnt cell"
        };

        private static string SiteEnglish(string site) => EnergySiteEnglish.TryGetValue(site, out var english) ? english : CatalogueEnglish.Of(site);

        private static string AccountName(EnergyAccount a) => a.ToString().ToLowerInvariant();

        private static JsonObject EnergyBalanceJson(WorldRunner w, JsonObject? p)
        {
            var physics = w.Physics ?? throw new ApiException(ApiException.Unsupported, "The world has no physics");
            var ledger = physics.Energy;
            if (J.Get(p, "mute") is JsonArray mute)
            {
                // the names as booked, or their English: a coupling switched off from here on (a test of the audit itself).
                // [api-atomik] every name checked before any is taken: a wrong one left the mute list cleared (an outside
                // tester's 0.12 report: a failed call changed the settings)
                var muting = new List<string>();
                for (int i = 0; i < mute.Count; i++)
                {
                    if (!(mute[i] is JsonValue v && v.TryGetValue(out string? site) && site != null))
                        throw new ApiException(ApiException.InvalidParams, "'mute[" + i + "]': expected a site's name", null, "mute") { Received = mute[i]?.DeepClone() };
                    string? turkish = EnergySiteEnglish.FirstOrDefault(kv => string.Equals(kv.Value, site, StringComparison.OrdinalIgnoreCase)).Key;
                    if (turkish == null && !EnergySiteEnglish.ContainsKey(site)) throw ApiException.Missing("site", site, EnergySiteEnglish.Values);
                    muting.Add(turkish ?? site);
                }

                ledger.Muted.Clear();
                foreach (var s in muting) ledger.Muted.Add(s);
            }

            if (J.Bool(p, "reset", false)) ledger.Reset();
            var accounts = new JsonArray();
            double worst = 0;
            foreach (var (account, store, inJ, outJ, unaccounted) in physics.EnergyBalance())
            {
                worst = Math.Max(worst, Math.Abs(unaccounted));
                accounts.Add(new JsonObject
                {
                    ["account"] = AccountName(account), ["store_j"] = J.N(store), ["in_j"] = J.N(inJ), ["out_j"] = J.N(outJ), ["unaccounted_j"] = J.N(unaccounted)
                });
            }

            var flows = new JsonArray();
            foreach (EnergyAccount a in Enum.GetValues(typeof(EnergyAccount)))
                foreach (EnergyAccount b in Enum.GetValues(typeof(EnergyAccount)))
                    if (ledger.Flow(a, b) > 0) flows.Add(new JsonObject { ["from"] = AccountName(a), ["to"] = AccountName(b), ["joules"] = J.N(ledger.Flow(a, b)) });
            var sites = new JsonArray();
            foreach (var (site, from, to, joules) in ledger.Sites)
                sites.Add(new JsonObject
                {
                    ["site"] = SiteEnglish(site), ["site_tr"] = site,
                    ["from"] = AccountName(from), ["to"] = AccountName(to), ["joules"] = J.N(joules)
                });
            double total = ledger.TotalFlow;
            return new JsonObject
            {
                ["accounts"] = accounts, ["flows"] = flows, ["sites"] = sites, ["total_flow_j"] = J.N(total),
                // a world where next to nothing moves (a box at rest: 16 mJ) reads its millijoule as a share of at least 10 mJ
                ["unaccounted_share"] = J.N(worst / Math.Max(total, 0.01)),
                ["muted"] = J.Strs(ledger.Muted.Select(SiteEnglish))
            };
        }

        /// <summary>"AirDensity" → "air_density", "ambient_c" as it is.</summary>
        private static string SnakeCase(string name)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsUpper(c))
                {
                    if (i > 0 && name[i - 1] != '_' && !char.IsUpper(name[i - 1])) sb.Append('_');
                    sb.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private WorldRunner WorldOnly(string method) =>
            R as WorldRunner ?? throw new ApiException(ApiException.Unsupported, method + " needs a world; " + (R is VehicleRunner ? "a vehicle" : "a circuit") + " is loaded", "unsupported", null);

        /// <summary>
        /// [h12] A flexible body now, as the inspector reads it: the tip's deflection, the largest moment and where it is, the
        /// bending, shear and equivalent stress against the yield and their ratio, a plastic hinge and the set it leaves, a thin
        /// tube's flattening and buckling, the thermal stress; and its stress piece by piece (a plate's cell by cell, in its lattice's order).
        /// </summary>
        private static JsonObject Flex(string id, FlexReading f, double[]? pieces)
        {
            var o = new JsonObject
            {
                ["id"] = id,
                ["tip_deflection_m"] = J.N(f.TipDeflection),
                ["moment_nm"] = J.N(f.Moment),
                ["bending_stress_pa"] = J.N(f.BendingStress),
                ["shear_stress_pa"] = J.N(f.ShearStress),
                ["equivalent_stress_pa"] = J.N(f.EquivalentStress),
                ["yield_pa"] = J.N(f.Yield),
                ["where_m"] = J.N(f.Where),
                ["safety"] = J.N(f.SafetyFactor),
                ["split"] = f.Split > 0 ? J.N(f.Split) : null,
                ["along"] = f.SplitsFirst ? f.Layered ? "layers" : "grain" : null,   // [katman-esnek]
                ["plastic"] = f.Plastic,
                ["residual_tip_m"] = J.N(f.ResidualTip),
                ["ovalization"] = J.N(f.Ovalization),
                ["buckled"] = f.Buckled,
                ["thermal_stress_pa"] = J.N(f.ThermalStress),
                ["thermal_buckled"] = f.ThermalBuckled,
            };
            if (pieces != null) o["pieces_stress_pa"] = J.Arr(pieces);
            return o;
        }

        /// <summary>[h12] The loaded world's PLCs (none in a vehicle).</summary>
        private IReadOnlyList<MachinePlc> Plcs() => R is WorldRunner w && w.Physics != null ? w.Physics.Plcs : Array.Empty<MachinePlc>();

        private MachinePlc PlcFor(string key)
        {
            string id = ObjectId(key);
            return Plcs().FirstOrDefault(m => m.Object.Id == id) ?? throw ApiException.Missing("plc", key);
        }

        private static string? PlcFault(MachinePlc m) =>
            m.Program != null ? m.Program.FaultEnglish   // [plc-api] a refused download's errors are not the running program's fault
                : m.Errors.Count > 0 ? string.Join("; ", m.Errors.Select(e => e.InEnglish())) : "no program";

        /// <summary>
        /// [h12] A PLC now: running or why not, its scans and clock, the 8 inputs and 8 outputs its pins carry (%IX0.0–0.7,
        /// %QX0.0–0.7) and every variable with its value (a BOOL as true or false, a STRING as text), and the step of a
        /// sequence program.
        /// </summary>
        private static JsonObject Plc(MachinePlc m)
        {
            var o = new JsonObject
            {
                ["id"] = m.Object.Id,
                ["name"] = m.Object.Name,
                ["running"] = m.Running,
                ["fault"] = PlcFault(m),
                ["scan_us"] = J.N(m.ScanMicros),
            };
            if (m.Program is { } prog)
            {
                o["scans"] = prog.Scans;
                o["clock_ms"] = J.N(prog.Clock);
                o["inputs"] = new JsonArray(prog.Inputs.Take(8).Select(b => (JsonNode)b).ToArray());
                o["outputs"] = new JsonArray(prog.Outputs.Take(8).Select(b => (JsonNode)b).ToArray());
                var vars = new JsonObject();
                foreach (var t in prog.Tags)
                    vars[t.Name] = t.Type == StType.String ? JsonValue.Create(t.Text ?? string.Empty)
                        : t.Type == StType.Bool ? JsonValue.Create(t.Value != 0) : (JsonNode?)J.N(StProgram.Shown(t.TypeName, t.Value));
                o["variables"] = vars;
            }

            if (m.StepVariable.Length > 0 && double.IsFinite(m.CurrentStep)) o["step"] = J.N(m.CurrentStep);
            return o;
        }

        private string ObjectId(string key, SimRunner? runner = null)
        {
            var r = runner ?? R;
            if (r is WorldRunner w) return w.ResolveObject(key).Id;
            if (r.TryGetBody(key, out _)) return key;
            if (r.IdByName(key) is { } named) return named;   // [arac-alani]
            throw ApiException.Missing("object", key);
        }

        private JsonObject Pose(string id)
        {
            if (!R.TryGetBody(id, out var s)) throw ApiException.Missing("body", id);
            var o = Observations.Pose(id, s);   // [ai-gorev-kalan] the app's task strip reads the same
            // [api-zaman] the moment this state is of: a world's physics runs in whole steps (1 ms) and keeps the rest for the
            // next, so after a 100 µs step the bodies were where they were at the last whole step, while "time" ran on
            o["state_time"] = J.N(R.Time - R.StateLag);
            return o;
        }
    }
}
