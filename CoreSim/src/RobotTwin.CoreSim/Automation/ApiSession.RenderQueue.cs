using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [kaynak-yonetimi] The render queue: pictures drawn in the background, apart from the simulation, on at most the cores
    /// given. The scene is frozen when the queue is made (a copy of the world with every body where it is), so the session
    /// steps on meanwhile and the pictures are of that moment; each job is a render.frame's parameters and the PNG's path.
    /// </summary>
    public sealed partial class ApiSession
    {
        /// <summary>The scene a render on this thread draws in place of the session's own (the queue's frozen copy).</summary>
        [ThreadStatic] private static SimRunner? _renderOn;

        private sealed class RenderQueueEntry
        {
            public string Id = string.Empty;
            public int Total, Done;
            public string State = "running";
            public readonly List<string> Files = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly CancellationTokenSource Cancel = new CancellationTokenSource();
            public readonly System.Diagnostics.Stopwatch Watch = System.Diagnostics.Stopwatch.StartNew();
        }

        private readonly Dictionary<string, RenderQueueEntry> _renderQueues = new Dictionary<string, RenderQueueEntry>(StringComparer.OrdinalIgnoreCase);

        private void AddRenderQueueMethods()
        {
            Add("render.queue", "{jobs: [{path (.png), …render.frame's parameters (an rgb picture)}], cores?: integer (half the machine's)} → {queue_id, total, state} — pictures of the scene as it is now drawn in the background; render.queue_status follows them, render.queue_cancel stops them", RenderQueue);
            Add("render.queue_status", "{queue_id?} → {queue_id, state: running|done|cancelled, done, total, files[], errors[], elapsed_s} (no id: every queue)", p =>
            {
                lock (_renderQueues)
                {
                    if (J.Str(p, "queue_id") is { } id)
                        return _renderQueues.TryGetValue(id, out var q) ? QueueStatus(q) : throw ApiException.Missing("queue", id, _renderQueues.Keys);
                    return new JsonArray(_renderQueues.Values.Select(q => (JsonNode)QueueStatus(q)).ToArray());
                }
            });
            Add("render.queue_cancel", "{queue_id} → status — the pictures not yet begun are not drawn", p =>
            {
                lock (_renderQueues)
                {
                    string id = J.ReqStr(p, "queue_id");
                    if (!_renderQueues.TryGetValue(id, out var q)) throw ApiException.Missing("queue", id, _renderQueues.Keys);
                    q.Cancel.Cancel();
                    return QueueStatus(q);
                }
            });
        }

        private static JsonObject QueueStatus(RenderQueueEntry q) => new JsonObject
        {
            ["queue_id"] = q.Id, ["state"] = q.State, ["done"] = q.Done, ["total"] = q.Total,
            ["files"] = new JsonArray(q.Files.Select(f => (JsonNode)f).ToArray()), ["errors"] = new JsonArray(q.Errors.Select(e => (JsonNode)e).ToArray()),
            ["elapsed_s"] = J.N(q.Watch.Elapsed.TotalSeconds)
        };

        private JsonNode RenderQueue(JsonObject? p)
        {
            if (!(J.Get(p, "jobs") is JsonArray jobs) || jobs.Count == 0) throw ApiException.BadParam("jobs", "a list of pictures: [{path, …render.frame's parameters}]");
            var list = new List<(string Path, JsonObject Frame, PhysicsLayers? Layers)>();
            for (int i = 0; i < jobs.Count; i++)
            {
                if (!(jobs[i] is JsonObject o)) throw ApiException.BadParam("jobs", "each job an object {path, …}");
                CheckAction("render.frame", "jobs[" + i + "]", o, "path");   // [api-ic-ad]
                string path = SafePath(J.ReqStr(o, "path"), ".png");
                if ((J.Str(o, "output") ?? "rgb") != "rgb") throw ApiException.BadParam("jobs", "the queue draws colour pictures (output rgb)");
                var frame = (JsonObject)o.DeepClone();
                frame.Remove("path");
                list.Add((path, frame, LayersOf(R, frame, CameraOutput.Rgb)));   // [ai-katman] the frozen copy has no contacts and no loads
            }

            int cores = J.Int(p, "cores") ?? Math.Max(1, Environment.ProcessorCount / 2);
            if (cores < 1 || cores > 4096) throw ApiException.BadParam("cores", "1 … 4096");
            var scene = FrozenScene(R);
            var q = new RenderQueueEntry { Id = Provenance.NewRunId(), Total = list.Count };
            lock (_renderQueues) _renderQueues[q.Id] = q;
            // Threads of their own: on the shared pool the pictures would not begin until a heavy run (a parameter study, a
            // render) lets go of it.
            int next = -1, drawing = Math.Min(cores, list.Count);
            for (int t = drawing; t > 0; t--)
                new Thread(Draw) { IsBackground = true, Name = "render.queue" }.Start();
            void Draw()
            {
                try
                {
                    for (int k; !q.Cancel.IsCancellationRequested && (k = Interlocked.Increment(ref next)) < list.Count;) One(k);
                }
                finally
                {
                    if (Interlocked.Decrement(ref drawing) == 0)
                    {
                        lock (_renderQueues) q.State = q.Done == q.Total ? "done" : "cancelled";
                        if (!ReferenceEquals(scene, R)) scene.Dispose();
                    }
                }
            }

            void One(int k)
            {
                var (path, frame, layers) = list[k];
                try
                {
                    _renderOn = scene;
                    _layersOn = layers;
                    RayCamera.OwnCores = Math.Max(1, cores / Math.Min(cores, list.Count));
                    var reading = (JsonObject)RenderFrame(frame);
                    var png = reading["png"] is JsonValue b64 ? Convert.FromBase64String(b64.GetValue<string>())
                        : Formats.PngImage.Encode(Convert.FromBase64String((string)reading["data"]!), (int)reading["width"]!, (int)reading["height"]!);
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                    File.WriteAllBytes(path, png);
                    lock (_renderQueues) q.Files.Add(path);
                }
                catch (Exception ex)   // on a thread of its own nothing above would take it: it is the picture's answer
                {
                    lock (_renderQueues) q.Errors.Add(path + ": " + Told.Of(ex).English);
                }
                finally
                {
                    _renderOn = null;
                    _layersOn = null;
                    RayCamera.OwnCores = 0;
                    lock (_renderQueues) q.Done++;
                }
            }

            return new JsonObject { ["queue_id"] = q.Id, ["total"] = q.Total, ["state"] = "running" };
        }

        /// <summary>The scene as it is now, apart from the session: a copy of the world with every body where it is and moving as it is.</summary>
        private static SimRunner FrozenScene(SimRunner r)
        {
            if (!(r is WorldRunner wr)) throw new ApiException(ApiException.Unsupported, "the render queue draws a world", "unsupported", "jobs");
            var copy = new WorldRunner(wr.World.Clone(), new RunnerOptions { Firmware = false, Seed = wr.Seed }, wr.Geometry);
            if (wr.Physics == null || copy.Physics == null) return copy;
            foreach (var o in wr.World.Objects)
            {
                var now = wr.Physics.BodiesOf(o.Id);
                var frozen = copy.Physics.BodiesOf(o.Id);
                for (int i = 0; i < now.Count && i < frozen.Count; i++)
                {
                    frozen[i].Position = now[i].Position;
                    frozen[i].Orientation = now[i].Orientation;
                    frozen[i].Velocity = now[i].Velocity;
                    frozen[i].AngularVelocity = now[i].AngularVelocity;
                }
            }

            return copy;
        }
    }
}
