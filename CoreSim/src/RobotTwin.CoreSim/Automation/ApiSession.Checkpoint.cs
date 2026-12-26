using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [gercek-checkpoint] Checkpoints that hold the run's state itself, not the calls that led to it: the runner and every
    /// object it reaches copied whole (<see cref="StateCopy"/>), with the session's part of the run (commands on their way,
    /// their latency, the noise basis, the undo history, the calls made so far). A restore takes as long as a copy, however
    /// long the run went; the run goes on from it to the bit as it went on from the checkpoint. A run that holds something
    /// outside the process (an ESP32's native fast mode, an FMU) is kept as a snapshot is, by its calls, and the answer says
    /// so (replayed). Each checkpoint has a digest (SHA-256 of the state, part by part) and two can be compared value by value.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>At most this many checkpoints are kept (the oldest goes): each holds a whole run.</summary>
        public const int MaxCheckpoints = 16;

        private readonly Dictionary<string, RunCheckpoint> _checkpoints = new Dictionary<string, RunCheckpoint>(StringComparer.Ordinal);
        private int _checkpointCount;

        /// <summary>The run's state: the runner and the session's part of the run.</summary>
        private sealed class RunState
        {
            public SimRunner? Runner;
            public SessionPart Session = new SessionPart();
        }

        private sealed class SessionPart
        {
            public List<(string Method, JsonObject? Params)> Journal = new List<(string, JsonObject?)>();
            public List<EditState> Undo = new List<EditState>(), Redo = new List<EditState>();
            public List<(double Due, JsonObject Action)> Pending = new List<(double, JsonObject)>();
            public double Latency;
            public Dictionary<SensorSpec, Dictionary<string, double>>? NoiseBase;
            public object? PhysicalBase;
            public object? ProfileMark;
            public TaskTracker? Task;
            public JsonObject? LoadParams;
            public InputJournal? Inputs;   // [api-girdi-oynat] what was given to the run by then
            public Ros.TwinShadow? Twin;   // the live shadow and its ear on the run: a restore left it listening to the run before
            public Action<double>? TwinPump;
        }

        private sealed class RunCheckpoint
        {
            public string Id = string.Empty;
            public double Time;
            public DateTime Taken;
            public RunState? State;        // the copy (never run: a restore copies it again)
            public Snapshot? Replay;       // a run that could not be copied: its calls
            public string? ReplayReason;
            public byte[]? LoadedFile;
            public string Hash = string.Empty;
            public List<(string Part, string Hash)> Parts = new List<(string, string)>();
            public int Objects;
            public long Bytes;
        }

        private RunState Live()
        {
            (Runner as WorldRunner)?.Physics?.WaitSteam();   // [buhar-bekle] read while it is written, a state is neither the one before nor the one after
            return new RunState
            {
                Runner = Runner,
                Session = new SessionPart
                {
                    Journal = _journal, Undo = _undo, Redo = _redo, Pending = _pendingActions, Latency = _actionLatency, NoiseBase = _noiseBase,
                    PhysicalBase = _physicalBase, ProfileMark = _profileMark, Task = _task, LoadParams = _loadParams, Inputs = _inputs,
                    Twin = _twin != null && ReferenceEquals(_twin.Runner, Runner) ? _twin : null, TwinPump = _twin != null && ReferenceEquals(_twin.Runner, Runner) ? _twinPump : null,
                },
            };
        }

        /// <summary>The run's state now, its parts by name (for tests that compare two sessions).</summary>
        internal List<(string Part, object? Value)> StateParts() => PartsOf(Live());

        private object[] SharedWithRun() => _loadedFile != null ? new object[] { this, _host, _loadedFile } : new object[] { this, _host };

        /// <summary>The state's parts (the runner's members and the session's part) and their digests.</summary>
        private static List<(string Part, object? Value)> PartsOf(RunState s)
        {
            var parts = new List<(string, object?)>();
            if (s.Runner != null)
                foreach (var f in StateCopy.FieldsOf(s.Runner.GetType()).Where(f => !StateCopy.Measure(f)))
                    parts.Add((StateDiff.Name(f), f.GetValue(s.Runner)));
            parts.Add(("session", s.Session));
            return parts;
        }

        private (string Hash, List<(string, string)> Parts) Digest(RunState s)
        {
            var parts = PartsOf(s);
            var hashes = StateDigest.Of(parts.Select(p => p.Value).ToList(), NameOf);   // the session's own by name, as the file holds them
            var named = parts.Select((p, i) => (p.Part, StateDigest.Hex(hashes[i]))).ToList();
            return (StateDigest.Hex(StateDigest.Combine(hashes)), named);
        }

        private static JsonObject PartsJson(RunCheckpoint c)
        {
            var o = new JsonObject();
            foreach (var (part, hash) in c.Parts) o[part] = hash;
            return o;
        }

        /// <summary>A checkpoint written to a file.</summary>
        public const string StateExtension = ".rwstate";

        /// <summary>Puts a run's state (a copy no one else holds) in place of the session's run.</summary>
        private void Apply(RunState s, byte[]? loadedFile)
        {
            _loadedFile = loadedFile;
            bool filmed = Filming;
            var old = Runner;
            Runner = s.Runner;
            if (old != null && !ReferenceEquals(old, Runner)) old.Dispose();
            var part = s.Session;
            _journal.Clear();
            _journal.AddRange(part.Journal);
            _undo.Clear();
            _undo.AddRange(part.Undo);
            _redo.Clear();
            _redo.AddRange(part.Redo);
            _pendingActions.Clear();
            _pendingActions.AddRange(part.Pending);
            _actionLatency = part.Latency;
            _noiseBase = part.NoiseBase;
            _physicalBase = ((WorldRunner Runner, Dictionary<string, (double Built, double? Own)> Masses, double Friction)?)part.PhysicalBase;
            _profileMark = ((double Sim, double Wall, Dictionary<string, double> Seconds, long Substeps, long Newton, Dictionary<string, double> Phases, long SceneSubsteps, Dictionary<string, long> Bytes)?)part.ProfileMark;
            _task = part.Task;
            _loadParams = part.LoadParams;
            _inputs = part.Inputs ?? new InputJournal();
            if (!ReferenceEquals(_twin, part.Twin))
            {
                StopTwin();
                _twin = part.Twin;
                _twinPump = part.TwinPump;
            }

            _published = R.EventCount;   // what was raised before the checkpoint was heard then
            if (filmed) FilmGoesOn();
        }

        /// <summary>What a state file names rather than holds: this session's own.</summary>
        private string? NameOf(object o) => ReferenceEquals(o, this) ? "session" : ReferenceEquals(o, _host) ? "host" : o is Design.PartLibrary ? "library" : null;

        private object Named(string name) => name switch
        {
            "session" => this,
            "host" => _host,
            "library" => _host.Library,
            _ => throw new System.IO.InvalidDataException("a name a state file does not use: " + name),
        };

        /// <summary>The build a state file's bytes belong to: this program's and the runtime's own modules.</summary>
        private static JsonObject Build() => new JsonObject
        {
            ["core"] = typeof(ApiSession).Assembly.ManifestModule.ModuleVersionId.ToString(),
            ["corelib"] = typeof(object).Assembly.ManifestModule.ModuleVersionId.ToString(),
            ["version"] = typeof(ApiSession).Assembly.GetName().Version?.ToString(),
            ["runtime"] = Environment.Version.ToString(),
        };

        /// <summary>
        /// [gercek-checkpoint] A .rwstate file: a zip of manifest.json, the state (state.bin, when the run's state could be
        /// written), the world as loaded (world.bin) and the calls since (calls.json), so a file of another build, or of a run
        /// that holds something outside the program, can still be made again by its calls. [durum-imza] A signature over all of
        /// them says who wrote it: the state of a file from somebody else is never read.
        /// </summary>
        private (long Bytes, bool Written, string? Why) WriteFile(RunCheckpoint c, string path)
        {
            byte[]? state = null;
            string? why = c.ReplayReason;
            if (c.State != null)
                try
                {
                    state = StateFile.Write(c.State, NameOf);
                }
                catch (StateFile.Unwritable ex)
                {
                    why = Told.Of(ex).English;
                }

            var load = c.State?.Session.LoadParams ?? c.Replay?.Load;
            var calls = c.State?.Session.Journal ?? c.Replay?.Calls ?? new List<(string, JsonObject?)>();
            var manifest = new JsonObject
            {
                ["format"] = 1, ["id"] = c.Id, ["time"] = J.N(c.Time), ["taken"] = c.Taken.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                ["hash"] = c.Hash, ["parts"] = PartsJson(c), ["build"] = Build(), ["state"] = state != null, ["world"] = c.LoadedFile != null,
            };
            if (why != null) manifest["replay_reason"] = why;
            var recorded = new JsonObject
            {
                ["load"] = load?.DeepClone(),
                ["calls"] = new JsonArray(calls.Select(x => (JsonNode)new JsonObject { ["method"] = x.Method, ["params"] = x.Params?.DeepClone() }).ToArray()),
            };
            string? dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
            string temp = path + ".tmp";
            using (var zip = new System.IO.Compression.ZipArchive(System.IO.File.Create(temp), System.IO.Compression.ZipArchiveMode.Create))
            {
                var said = System.Text.Encoding.UTF8.GetBytes(manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                var made = System.Text.Encoding.UTF8.GetBytes(recorded.ToJsonString());
                void Put(string name, byte[] bytes, System.IO.Compression.CompressionLevel level)
                {
                    using var s = zip.CreateEntry(name, level).Open();
                    s.Write(bytes, 0, bytes.Length);
                }

                Put("manifest.json", said, System.IO.Compression.CompressionLevel.Optimal);
                Put("calls.json", made, System.IO.Compression.CompressionLevel.Optimal);
                if (c.LoadedFile != null) Put("world.bin", c.LoadedFile, System.IO.Compression.CompressionLevel.Optimal);
                if (state != null) Put("state.bin", state, System.IO.Compression.CompressionLevel.Fastest);
                Put(StateSeal.Entry, StateSeal.Of(said, made, c.LoadedFile, state), System.IO.Compression.CompressionLevel.NoCompression);
            }

            Formats.DocumentFile.Put(temp, path);
            return (new System.IO.FileInfo(path).Length, state != null, state != null ? null : why);
        }

        /// <summary>
        /// A .rwstate file read whole before anything changes: its state put in place, or its calls made again (LeftOut: those of
        /// somebody else's file that would have reached outside the program).
        /// </summary>
        private (string Id, bool Replayed, List<string> LeftOut) RestoreFile(string path, bool replay)
        {
            if (!System.IO.File.Exists(path)) throw ApiException.Missing("checkpoint", path);
            JsonObject manifest;
            byte[]? state = null, world = null;
            JsonObject recorded;
            bool mine;
            try
            {
                using var zip = Formats.PackedEntry.Open(path);
                byte[]? Get(string name)
                {
                    var e = zip.GetEntry(name);
                    return e == null ? null : Formats.PackedEntry.Bytes(e);
                }

                byte[] said = Get("manifest.json") ?? throw new System.IO.InvalidDataException("no manifest.json");
                byte[] made = Get("calls.json") ?? throw new System.IO.InvalidDataException("no calls.json");
                state = Get("state.bin");
                world = Get("world.bin");
                mine = StateSeal.Mine(Get(StateSeal.Entry), said, made, world, state);
                manifest = (JsonNode.Parse(said) ?? throw new System.IO.InvalidDataException("no manifest.json")).AsObject();
                recorded = (JsonNode.Parse(made) ?? throw new System.IO.InvalidDataException("no calls.json")).AsObject();
            }
            catch (Exception ex) when (ex is System.IO.InvalidDataException || ex is System.Text.Json.JsonException || ex is InvalidOperationException || ex is System.IO.IOException)
            {
                throw new ApiException(ApiException.InvalidParams, "Not a checkpoint file: " + Told.Of(ex).English, "bad_checkpoint", null);
            }

            string id = J.Str(manifest, "id") ?? System.IO.Path.GetFileNameWithoutExtension(path);
            bool sameBuild = JsonNode.DeepEquals(manifest["build"], Build());
            if (!sameBuild && !replay)
                throw new ApiException(ApiException.InvalidParams, "The checkpoint was written by another build (" + manifest["build"]?.ToJsonString() + "): its state is not this build's; replay: true makes its calls again", "checkpoint_version", null);
            if (!mine && !replay)
                throw new ApiException(ApiException.InvalidParams, "The checkpoint was not written by this user on this computer, or was changed since: its state is not read; replay: true makes its calls again", "checkpoint_foreign", null);
            if (state != null && sameBuild && mine)
            {
                RunState s;
                try
                {
                    s = (RunState)StateFile.Read(state, Named);
                }
                catch (Exception ex) when (ex is System.IO.InvalidDataException || ex is System.IO.EndOfStreamException || ex is InvalidCastException || ex is ArgumentException || ex is TypeLoadException || ex is TargetInvocationException)
                {
                    throw new ApiException(ApiException.InvalidParams, "The checkpoint's state cannot be read: " + Told.Of(ex).English, "bad_checkpoint", null);
                }

                Apply(s, world);
                return (id, false, new List<string>());
            }

            var calls = new List<(string, JsonObject?)>();
            foreach (var x in recorded["calls"] as JsonArray ?? new JsonArray())
                calls.Add((J.Str(x as JsonObject, "method") ?? throw new ApiException(ApiException.InvalidParams, "Not a checkpoint file: a call without its method", "bad_checkpoint", null), J.Get(x as JsonObject, "params") as JsonObject));
            var snap = new Snapshot
            {
                Id = id, Load = recorded["load"] as JsonObject ?? throw new ApiException(ApiException.InvalidParams, "The checkpoint holds no world", "bad_checkpoint", null),
                File = world, Taken = DateTime.UtcNow, Calls = calls,
            };
            if (!J.Has(snap.Load, "language")) snap.Load["language"] = "tr";   // [ornek-dili] written before ready examples came in English: its calls name their parts in Turkish
            return (id, true, RestoreSnapshot(snap, !mine));
        }

        private void AddCheckpointMethods()
        {
            Add("sim.checkpoint", "{name?, path?} → {id, time, hash, parts, objects, bytes, took_s, replayed, path?, file_bytes?} — the run's state itself, to come back to with sim.checkpoint_restore (path: also a .rwstate file)", p =>
            {
                var r = R;
                if (_loadParams == null) throw new ApiException(ApiException.NotLoaded, "Nothing is loaded: call world.load first");
                string id = J.Str(p, "name") is { Length: > 0 } name ? name : "c" + (++_checkpointCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var watch = Stopwatch.StartNew();
                var c = new RunCheckpoint { Id = id, Time = r.Time, Taken = DateTime.UtcNow, LoadedFile = _loadedFile };
                try
                {
                    (c.State, c.Objects, c.Bytes) = Unfilmed(() =>
                    {
                        var copy = StateCopy.Copy(Live(), SharedWithRun(), out var copier);
                        return (copy, copier.Objects, copier.Bytes);
                    });
                }
                catch (StateCopy.NotCopyable ex)
                {
                    c.State = null;
                    c.ReplayReason = Told.Of(ex).English;
                    c.Replay = new Snapshot
                    {
                        Id = id, Time = r.Time, Load = (JsonObject)_loadParams.DeepClone(), File = _loadedFile, Taken = c.Taken,
                        Calls = _journal.Select(x => (x.Method, (JsonObject?)x.Params?.DeepClone())).ToList(),
                    };
                }

                (c.Hash, c.Parts) = Unfilmed(() => Digest(c.State ?? Live()));
                if (_checkpoints.Count >= MaxCheckpoints && !_checkpoints.ContainsKey(id))
                    _checkpoints.Remove(_checkpoints.Values.OrderBy(x => x.Taken).First().Id);
                _checkpoints[id] = c;
                var answer = new JsonObject
                {
                    ["id"] = id, ["time"] = J.N(c.Time), ["hash"] = c.Hash, ["parts"] = PartsJson(c), ["objects"] = c.Objects, ["bytes"] = c.Bytes,
                    ["took_s"] = J.N(watch.Elapsed.TotalSeconds), ["replayed"] = c.State == null,
                };
                if (c.ReplayReason != null) answer["replay_reason"] = c.ReplayReason;
                if (J.Str(p, "path") is { } file)
                {
                    string path = SafePath(file.EndsWith(StateExtension, StringComparison.OrdinalIgnoreCase) ? file : file + StateExtension, StateExtension);
                    var (bytes, written, why) = WriteFile(c, path);
                    answer["path"] = path;
                    answer["file_bytes"] = bytes;
                    answer["file_replayed"] = !written;
                    if (why != null) answer["file_reason"] = why;
                }

                answer["took_s"] = J.N(watch.Elapsed.TotalSeconds);
                return answer;
            });
            Add("sim.checkpoint_restore", "{id | path, replay?=false} → {id, time, hash, took_s, replayed, left_out?[]} — the run back at its checkpoint, its state itself (or its calls made again); a .rwstate file of another build, user or computer only with replay; left_out: the calls of somebody else's file that would have connected to a port or an address", p =>
            {
                var watch = Stopwatch.StartNew();
                string id;
                bool replayed;
                var leftOut = new List<string>();
                if (J.Str(p, "path") is { } file)
                {
                    (id, replayed, leftOut) = RestoreFile(SafePath(file, StateExtension), J.Bool(p, "replay", false));
                }
                else
                {
                    id = J.Str(p, "id") ?? throw ApiException.BadParam("id", "a checkpoint's id, or path: a .rwstate file");
                    if (!_checkpoints.TryGetValue(id, out var c)) throw ApiException.Missing("checkpoint", id, _checkpoints.Keys);
                    replayed = c.State == null;
                    if (c.State == null) RestoreSnapshot(c.Replay!);
                    else Apply(StateCopy.Copy(c.State, SharedWithRun(), out _), c.LoadedFile);
                }

                double took = watch.Elapsed.TotalSeconds;
                var answer = new JsonObject
                {
                    ["id"] = id, ["time"] = J.N(R.Time), ["hash"] = Unfilmed(() => Digest(Live()).Hash), ["took_s"] = J.N(took), ["replayed"] = replayed,
                };
                if (leftOut.Count > 0) answer["left_out"] = J.Strs(leftOut);
                return answer;
            });
            Add("sim.checkpoint_diff", "{a: name, b: name, tolerance?=0} → {equal, parts: {part: {equal, max_abs, differences, first: {key, a, b}}}} — two checkpoints (or \"now\") value by value", p => Unfilmed(() =>
            {
                double tol = J.Num(p, "tolerance", 0, double.MaxValue) ?? 0;
                RunState Find(string key)
                {
                    string id = J.ReqStr(p, key);
                    if (id == "now") return Live();
                    if (!_checkpoints.TryGetValue(id, out var c)) throw ApiException.Missing("checkpoint", id, _checkpoints.Keys);
                    if (c.State == null)
                        throw new ApiException(ApiException.Unsupported, "Checkpoint '" + id + "' keeps its calls, not its state (" + c.ReplayReason + "): restore it and compare with \"now\"", "checkpoint_replayed", null);
                    return c.State;
                }

                var a = PartsOf(Find("a"));
                var b = PartsOf(Find("b"));
                var parts = new JsonObject();
                bool equal = a.Count == b.Count;
                foreach (var (part, va) in a)
                {
                    var match = b.FirstOrDefault(x => x.Part == part);
                    var d = StateDiff.Of(va, match.Value, part, tol);
                    var o = new JsonObject { ["equal"] = d.Equal, ["max_abs"] = J.N(d.MaxAbs), ["differences"] = d.Differences };
                    if (d.Fields.Count > 0) o["fields"] = J.Strs(d.Fields.OrderBy(x => x, StringComparer.Ordinal).Take(50));
                    if (d.FirstKey != null) o["first"] = new JsonObject { ["key"] = d.FirstKey, ["a"] = d.FirstA, ["b"] = d.FirstB };
                    parts[part] = o;
                    equal &= d.Equal;
                }

                return (JsonNode)new JsonObject { ["equal"] = equal, ["parts"] = parts };
            }));
            Add("sim.checkpoints", "→ [{id, time, hash, replayed}]", p => new JsonArray(_checkpoints.Values.OrderBy(c => c.Taken)
                .Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["time"] = J.N(c.Time), ["hash"] = c.Hash, ["replayed"] = c.State == null }).ToArray()));
            Add("sim.checkpoint_forget", "{id?} → bool — drops one checkpoint, or every one", p =>
            {
                if (J.Str(p, "id") is { } id) return _checkpoints.Remove(id);
                _checkpoints.Clear();
                return true;
            });
        }
    }
}
