using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [api-anlik] A connection's way to hear from the session without asking: the events of a run pushed as JSON-RPC
    /// notifications ({"method": "events", "params": {time, events}}) while a step runs, not polled after it. The server makes
    /// one per connection and writes its lines; a program in the same process gives it its own sink.
    /// </summary>
    public sealed class ApiPush
    {
        /// <summary>[istemci-dayanikli] The most characters kept for a subscriber that does not read: past it the oldest are left out, and it is told how many.</summary>
        internal const int MaxWaiting = 8 * 1024 * 1024;

        private readonly Action<string> _send;
        private readonly Queue<(string Line, int Events, double Time)>? _waiting;
        private long _characters;
        private int _missed;
        private double _missedTime;
        private bool _writing, _closed;

        public ApiPush(Action<string> send) => _send = send;

        /// <summary>[istemci-dayanikli] A network connection's: its lines wait for a thread of their own, a run never waits for a client to read.</summary>
        internal ApiPush(Action<string> send, bool beside) : this(send)
        {
            if (beside) _waiting = new Queue<(string, int, double)>();
        }

        /// <summary>The connection's writer: a pushed line and an answer never interleave.</summary>
        public object Gate { get; } = new object();

        internal HashSet<string>? Codes { get; set; }

        internal HashSet<string>? Kinds { get; set; }

        internal bool Wants(RunnerEvent e) =>
            (Codes == null || Codes.Contains(e.Code)) && (Kinds == null || Kinds.Contains(e.Kind.ToString().ToLowerInvariant()));

        internal void Send(string line, int events, double time)
        {
            if (_waiting == null)
            {
                lock (Gate) _send(line);
                return;
            }

            lock (_waiting)
            {
                if (_closed) throw new ObjectDisposedException(nameof(ApiPush));
                while (_waiting.Count > 0 && _characters + line.Length > MaxWaiting)
                {
                    var old = _waiting.Dequeue();
                    _characters -= old.Line.Length;
                    _missed += old.Events;
                    _missedTime = old.Time;
                }

                _waiting.Enqueue((line, events, time));
                _characters += line.Length;
                if (!_writing)
                {
                    _writing = true;
                    new Thread(WriteLoop) { IsBackground = true, Name = "RobotWin API events" }.Start();
                }

                Monitor.Pulse(_waiting);
            }
        }

        /// <summary>Writes what waits, oldest first, with <see cref="Gate"/> held: before an answer too, so the events of a step come before it.</summary>
        internal void Flush()
        {
            if (_waiting == null) return;
            while (true)
            {
                string line;
                lock (_waiting)
                {
                    if (_missed > 0)
                    {
                        line = new JsonObject
                        {
                            ["jsonrpc"] = "2.0", ["method"] = "events",
                            ["params"] = new JsonObject { ["time"] = J.N(_missedTime), ["events"] = new JsonArray(), ["missed"] = _missed },
                        }.ToJsonString(J.Wire);
                        _missed = 0;
                    }
                    else if (_waiting.Count == 0)
                    {
                        return;
                    }
                    else
                    {
                        line = _waiting.Dequeue().Line;
                        _characters -= line.Length;
                    }
                }

                _send(line);
            }
        }

        private void WriteLoop()
        {
            try
            {
                while (true)
                {
                    lock (_waiting!)
                    {
                        while (_waiting.Count == 0 && _missed == 0 && !_closed) Monitor.Wait(_waiting);
                        if (_closed) return;
                    }

                    lock (Gate) Flush();
                }
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is ObjectDisposedException || ex is InvalidOperationException || ex is System.Net.Sockets.SocketException)
            {
                Close();   // the connection is gone: the next event finds out and it is unsubscribed
            }
        }

        /// <summary>The connection is over: nothing is kept for it any more.</summary>
        internal void Close()
        {
            if (_waiting == null) return;
            lock (_waiting)
            {
                _closed = true;
                _waiting.Clear();
                Monitor.PulseAll(_waiting);
            }
        }
    }

    /// <summary>
    /// [api-anlik] Snapshots of a run and the events pushed to subscribers. The simulation is deterministic (the same world,
    /// seed and calls give the same run to the bit: the golden traces hold it), so a snapshot is the world as loaded and
    /// every call that changed the run since, and a restore loads the world again and makes those calls again: every part of
    /// the state comes back exactly (the boards' memory, the circuit, the liquids …), however it is held, an ESP32's native
    /// code too. A restore takes as long as getting there did, without pacing. A board that talks to the outside world
    /// (the internet, a Modbus master outside) does not hear the same answers again.
    /// </summary>
    public sealed partial class ApiSession
    {
        private readonly List<(string Method, JsonObject? Params)> _journal = new List<(string, JsonObject?)>();
        private readonly Dictionary<string, Snapshot> _snapshots = new Dictionary<string, Snapshot>(StringComparer.Ordinal);
        private readonly List<ApiPush> _subscribers = new List<ApiPush>();
        private ApiPush? _caller;
        private bool _replaying;
        private int _snapshotCount;
        private long _published;

        /// <summary>At most this many snapshots are kept (the oldest goes).</summary>
        public const int MaxSnapshots = 64;

        private sealed class Snapshot
        {
            public string Id = string.Empty;
            public double Time;
            public JsonObject Load = new JsonObject();
            public byte[]? File;   // [api-0.13] the world file's bytes as loaded (never changed: shared, not copied)
            public List<(string Method, JsonObject? Params)> Calls = new List<(string, JsonObject?)>();
            public DateTime Taken;
        }

        /// <summary>
        /// Calls that do not change the run (or change only a copy of it): not journaled, not made again on a restore. Every
        /// other call is, a sensor's reading too (its noise draws from the run's random numbers). [geri-donus-dosya] One that
        /// writes a file belongs here, or in <see cref="WritesFile"/>: made again, it wrote over what the file had become since.
        /// </summary>
        private static readonly HashSet<string> Pure = new HashSet<string>(StringComparer.Ordinal)
        {
            "hello", "ping", "methods", "shutdown", "api.schema", "world.load", "world.describe", "world.save", "world.export_geometry", "world.export_urdf", "parts.list", "parts.describe",
            // [snapshot] an edit builds the world again from its start: the load a snapshot keeps holds it (made again, it doubled)
            "world.edit", "world.links", "project.map", "load.list", "breaks.list", "region.set",   // [mesh-bolge] region.set builds it again as world.edit does
            "sim.status", "sim.cancel", "sim.snapshot", "sim.restore", "sim.snapshots", "sim.forget", "events.codes",
            // [gercek-checkpoint] a checkpoint holds the journal as it was; a restore puts that one back
            "sim.checkpoint", "sim.checkpoint_restore", "sim.checkpoint_diff", "sim.checkpoints", "sim.checkpoint_forget",
            "events.subscribe", "events.unsubscribe", "project.diff", "project.validate",
            // [geri-donus-dosya] pictures, reports, files and calculations made from the run, which stays as it is
            "doc.render", "report.build", "dataset.generate", "world.export_fmu", "cloth.export", "cfd.solve", "board.solder_life", "material.calibrate", "parts.import",
            "world.check", "plc.program", "plc.blocks",   // [plc-api] a PLC's program looked at
            "scope.read", "meter.read",   // [alet-api] looking at an instrument
            // an edit taken back: a world's is in the load that follows it, a draft's is not the run's
            "edit.undo", "edit.redo", "world.undo", "world.redo",
        };

        /// <summary>
        /// Whole families that leave the run as it is: studies on worlds of their own, pictures, the part's and the board's drafts, and
        /// [d12-6] the circuit's (made again on a restore it was built twice; its tolerances went back to what they had been, [sema-api]);
        /// a part's strength and vibration, solved again they made a restore 40 times slower; the draft's assembly, which opened is a world
        /// of its own that the load holds; measuring between solids.
        /// </summary>
        private static readonly string[] PureFamilies = { "analysis.", "experiment.", "render.", "model.", "pcb.", "circuit.", "part.", "assembly.", "geometry." };

        /// <summary>[geri-donus-dosya] Calls that move the run and also write a file: made again without the file.</summary>
        internal static readonly Dictionary<string, string> WritesFile = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sensors.record"] = "path", ["fusion.slam"] = "path", ["fusion.ekf"] = "path",
        };

        /// <summary>[bakilan-kosu] Of those families, the calls that do change the run: not made again on a restore, a part replaced was burnt again.</summary>
        private static readonly HashSet<string> OfTheRun = new HashSet<string>(StringComparer.Ordinal) { "circuit.repair", "circuit.energy" };

        internal static bool Journaled(string method) => OfTheRun.Contains(method) || !Pure.Contains(method) && !PureFamilies.Any(f => method.StartsWith(f, StringComparison.Ordinal));

        /// <summary>[durum-imza] Does the call reach outside the program: a real board on a port, a PLC or a robot at an address?</summary>
        private static bool ReachesOut(string method, JsonObject? p) => method == "hil.connect" || method == "modbus.client" || (method == "twin.shadow" && J.Has(p, "url"));

        private void AddSnapshotMethods()
        {
            Add("sim.snapshot", "{name?} → {id, time, calls} — the run now, to come back to with sim.restore", p =>
            {
                var r = R;
                if (_loadParams == null) throw new ApiException(ApiException.NotLoaded, "Nothing is loaded: call world.load first");
                string id = J.Str(p, "name") is { Length: > 0 } name ? name : "s" + (++_snapshotCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (_snapshots.Count >= MaxSnapshots && !_snapshots.ContainsKey(id))
                    _snapshots.Remove(_snapshots.Values.OrderBy(s => s.Taken).First().Id);
                _snapshots[id] = new Snapshot
                {
                    Id = id, Time = r.Time, Load = (JsonObject)_loadParams.DeepClone(), File = _loadedFile, Taken = DateTime.UtcNow,
                    Calls = _journal.Select(c => (c.Method, (JsonObject?)c.Params?.DeepClone())).ToList(),
                };
                return new JsonObject { ["id"] = id, ["time"] = J.N(r.Time), ["calls"] = _journal.Count };
            });
            Add("sim.restore", "{id} → {id, time, calls, took_s} — the run back as it was at sim.snapshot, to the bit", p =>
            {
                string id = J.ReqStr(p, "id");
                if (!_snapshots.TryGetValue(id, out var snap)) throw ApiException.Missing("snapshot", id);
                var watch = Stopwatch.StartNew();
                RestoreSnapshot(snap);
                return new JsonObject { ["id"] = id, ["time"] = J.N(R.Time), ["calls"] = snap.Calls.Count, ["took_s"] = J.N(watch.Elapsed.TotalSeconds) };
            });
            Add("sim.snapshots", "→ [{id, time, calls}]", p => new JsonArray(_snapshots.Values.OrderBy(s => s.Taken)
                .Select(s => (JsonNode)new JsonObject { ["id"] = s.Id, ["time"] = J.N(s.Time), ["calls"] = s.Calls.Count }).ToArray()));
            Add("sim.forget", "{id?} → bool — drops one snapshot, or every one", p =>
            {
                if (J.Str(p, "id") is { } id) return _snapshots.Remove(id);
                _snapshots.Clear();
                return true;
            });
            Add("events.subscribe", "{codes?[], kinds?[]} → {subscribed} — events pushed as notifications {method: \"events\", params: {time, events, missed?}} while steps run; missed: how many were left out because this connection did not read them", p =>
            {
                var push = _caller ?? throw new ApiException(ApiException.Unsupported, "events.subscribe needs a connection that can be written to", "unsupported", null);
                var codes = J.StrList(p, "codes");
                var kinds = J.StrList(p, "kinds");
                // [uzun-ad] a code or a kind nothing ever has is refused, not listened for in silence
                foreach (string code in codes) KnownCode(code, "codes");
                foreach (string kind in kinds) KnownKind(kind, "kinds");
                push.Codes = codes.Count > 0 ? new HashSet<string>(codes, StringComparer.Ordinal) : null;
                push.Kinds = kinds.Count > 0 ? new HashSet<string>(kinds.Select(k => k.ToLowerInvariant()), StringComparer.Ordinal) : null;
                lock (_subscribers)
                    if (!_subscribers.Contains(push)) _subscribers.Add(push);
                if (Runner != null) _published = Runner.EventCount;   // from now on
                return new JsonObject { ["subscribed"] = true, ["codes"] = J.Strs(codes), ["kinds"] = J.Strs(kinds) };
            });
            Add("events.unsubscribe", "→ bool", p => _caller != null && Unsubscribe(_caller));
        }

        /// <summary>
        /// The run as it was at a snapshot: its world loaded again and its calls made again. <paramref name="foreign"/>: the
        /// calls come from somebody else's file, and those that would reach outside the program are left out (returned).
        /// </summary>
        private List<string> RestoreSnapshot(Snapshot snap, bool foreign = false)
        {
            var leftOut = new List<string>();
            bool filmed = Filming;
            _replaying = true;
            try
            {
                Load((JsonObject)snap.Load.DeepClone(), snap.File);
                Fresh();   // [api-0.13] nothing of the run after the snapshot: no command on its way, no latency
                // [api-atomik] another world's edits are not this one's to undo; the drafts' stay, which a restore does not touch
                _undo.RemoveAll(e => e.Kind == "world");
                _redo.RemoveAll(e => e.Kind == "world");
                _journal.Clear();
                foreach (var (method, asked) in snap.Calls)
                {
                    if (!Journaled(method)) continue;   // a file's list may hold any call (an older version's its exports): only the run's are made
                    if (foreign && ReachesOut(method, asked))
                    {
                        leftOut.Add(method);
                        continue;
                    }

                    var prm = (JsonObject?)asked?.DeepClone();
                    if (WritesFile.TryGetValue(method, out var file)) prm?.Remove(file);
                    try
                    {
                        Call(method, (JsonObject?)prm?.DeepClone());
                    }
                    catch (ApiException)
                    {
                        // it failed the same way the first time, having changed what it changed then (data.time)
                    }

                    _journal.Add((method, prm));
                }
            }
            finally
            {
                _replaying = false;
            }

            _published = R.EventCount;   // what the calls made again raised was heard the first time
            if (filmed) FilmGoesOn();
            return leftOut;
        }

        /// <summary>[api-anlik] A connection that went away hears nothing more.</summary>
        public bool Unsubscribe(ApiPush push)
        {
            lock (_subscribers) return _subscribers.Remove(push);
        }

        /// <summary>Called after a method ran (or failed having changed the run): kept for the snapshots.</summary>
        private void Journal(string method, JsonObject? p, JsonNode? result)
        {
            if (_replaying || !Journaled(method) || method == "circuit.energy" && !J.Bool(p, "reset", false)) return;   // (that one only looks but for a count begun anew)
            if (method == "world.reset" && J.Get(p, "seed") == null && Runner != null)
            {
                // a reset without a seed keeps the run's: written down, so a restore after another seed's load does the same
                p = p == null ? new JsonObject() : (JsonObject)p.DeepClone();
                p["seed"] = Runner.Seed;
            }
            else if (method == "sim.step" && result is JsonObject r)
            {
                // the steps it took (a wall-clock limit or sim.cancel may have stopped it short), never paced again
                var q = p == null ? new JsonObject() : (JsonObject)p.DeepClone();
                if (r["steps"] is JsonValue done && done.TryGetValue(out int steps)) q["steps"] = steps;
                // [api-0.13] a duration cut short (cancelled, or the wall-clock limit) is made again as the whole steps it took
                if (J.Bool(r, "cancelled", false) || J.Bool(r, "truncated", false)) q.Remove("duration");
                q.Remove("pace");
                p = q;
            }
            else
            {
                p = (JsonObject?)p?.DeepClone();
            }

            _journal.Add((method, p));
        }

        /// <summary>[api-anlik] The events raised since the last push, to every subscriber that wants them.</summary>
        private void Publish(SimRunner r)
        {
            if (_replaying) return;
            List<ApiPush> subs;
            lock (_subscribers)
            {
                if (_subscribers.Count == 0)
                {
                    _published = r.EventCount;
                    return;
                }

                subs = _subscribers.ToList();
            }

            var fresh = r.EventsSince(_published);
            _published = r.EventCount;
            if (fresh.Count == 0) return;
            foreach (var push in subs)
            {
                var mine = fresh.Where(push.Wants).ToList();
                if (mine.Count == 0) continue;
                string line = new JsonObject
                {
                    ["jsonrpc"] = "2.0", ["method"] = "events",
                    ["params"] = new JsonObject { ["time"] = J.N(r.Time), ["events"] = new JsonArray(mine.Select(e => (JsonNode)e.ToJson()).ToArray()) },
                }.ToJsonString(J.Wire);
                try
                {
                    push.Send(line, mine.Count, r.Time);
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                    Unsubscribe(push);   // the connection is gone
                }
            }
        }
    }
}
