using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-gorev-kalan] A task file (python/robotwin/task.py's format): its world, the sensors to add, what the agent observes
    /// and does, named values read from the run, and the reward, success and failure as <see cref="TaskExpression"/>s. Read
    /// and checked as load_task checks it: every problem at once.
    /// </summary>
    public sealed class TaskSpec
    {
        private static readonly HashSet<string> Known = new HashSet<string>(StringComparer.Ordinal)
        {
            "name", "description", "world", "seed", "firmware", "dt", "frame_skip", "max_episode_steps", "sensors", "observations",
            "actions", "values", "reward", "success", "success_reward", "failure", "failure_reward", "randomize", "camera",
            "load_options", "drive_options", "terminate_on_failure",
        };

        private static readonly HashSet<string> ValueKeys = new HashSet<string>(StringComparer.Ordinal) { "sensor", "pose", "pin", "board", "field", "index", "slice", "reduce" };

        private static readonly Regex PathPattern = new Regex(@"^(pose:[^.\[]+|[^.\[:]+)\.(\w+)(?:\[(-?\d+)(?::(-?\d+))?\])?$", RegexOptions.CultureInvariant);
        private static readonly Regex NamePattern = new Regex(@"^[A-Za-z_]\w*$", RegexOptions.CultureInvariant);

        public string Name { get; private set; } = "task";
        public string? Example { get; private set; }
        public string? WorldPath { get; private set; }
        public int Seed { get; private set; }
        public bool Firmware { get; private set; } = true;
        public double Dt { get; private set; } = 0.02;
        public int FrameSkip { get; private set; } = 1;
        public int MaxEpisodeSteps { get; private set; } = 500;
        public bool TerminateOnFailure { get; private set; } = true;
        public JsonArray Sensors { get; private set; } = new JsonArray();
        public JsonObject LoadOptions { get; private set; } = new JsonObject();
        public Dictionary<string, TaskValueItem> Values { get; } = new Dictionary<string, TaskValueItem>(StringComparer.Ordinal);
        public TaskExpression? Reward { get; private set; }
        public TaskExpression? Success { get; private set; }
        public TaskExpression? Failure { get; private set; }
        public double SuccessReward { get; private set; }
        public double FailureReward { get; private set; }
        public int Observations { get; private set; }
        public int Actions { get; private set; }

        /// <summary>The task's JSON; <paramref name="world"/> or <paramref name="example"/> run the same task in another world.</summary>
        public static TaskSpec Parse(JsonObject task, string? world = null, string? example = null, int? seed = null)
        {
            var spec = new TaskSpec();
            var problems = new List<string>();
            var unknown = task.Select(kv => kv.Key).Where(k => !Known.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (unknown.Count > 0) problems.Add("unknown keys: " + string.Join(", ", unknown));
            spec.Name = Str(task["name"]) ?? "task";
            var w = task["world"] as JsonObject;
            spec.Example = Str(w?["example"]);
            spec.WorldPath = Str(w?["path"]);
            if (world != null || example != null)
            {
                spec.WorldPath = world;
                spec.Example = world == null ? example : null;
            }

            if (string.IsNullOrEmpty(spec.WorldPath) && string.IsNullOrEmpty(spec.Example)) problems.Add("world: give {\"example\": NAME} or {\"path\": FILE}");
            spec.Observations = (task["observations"] as JsonArray)?.Count ?? 0;
            spec.Actions = (task["actions"] as JsonArray)?.Count ?? 0;
            if (spec.Observations == 0) problems.Add("observations: the agent must observe something");

            try
            {
                spec.Seed = seed ?? (int)Num(task["seed"], 0);
                spec.Firmware = Bool(task["firmware"], true);
                spec.Dt = Num(task["dt"], 0.02);
                spec.FrameSkip = (int)Num(task["frame_skip"], 1);
                spec.MaxEpisodeSteps = (int)Num(task["max_episode_steps"], 500);
                spec.TerminateOnFailure = Bool(task["terminate_on_failure"], true);
                spec.SuccessReward = Num(task["success_reward"], 0);
                spec.FailureReward = Num(task["failure_reward"], 0);
            }
            catch (FormatException ex)
            {
                problems.Add(ex.Message);
            }

            if (task["sensors"] is JsonArray sensors) spec.Sensors = (JsonArray)sensors.DeepClone();
            if (task["load_options"] is JsonObject load) spec.LoadOptions = (JsonObject)load.DeepClone();

            if (task["values"] is JsonObject values)
            {
                foreach (var kv in values)
                {
                    if (!NamePattern.IsMatch(kv.Key) || TaskExpression.Builtins.Contains(kv.Key))
                    {
                        problems.Add("value '" + kv.Key + "': a name of letters, digits and _ (not time, step or failed)");
                        continue;
                    }

                    try
                    {
                        spec.Values[kv.Key] = Item(kv.Key, kv.Value);
                    }
                    catch (TaskException ex)
                    {
                        problems.Add(ex.Message);
                    }
                }
            }

            var names = spec.Values.Keys.ToList();
            try
            {
                if (Str(task["reward"]) is { } reward) spec.Reward = new TaskExpression(reward, names);
                if (Str(task["success"]) is { } success) spec.Success = new TaskExpression(success, names);
                if (Str(task["failure"]) is { } failure) spec.Failure = new TaskExpression(failure, names);
            }
            catch (TaskException ex)
            {
                problems.Add(ex.Message);
            }

            if (problems.Count > 0) throw new TaskException(string.Join("; ", problems));
            return spec;
        }

        /// <summary>A task file read from disk (JSON).</summary>
        public static TaskSpec Load(string path, string? world = null, string? example = null, int? seed = null)
        {
            JsonObject task;
            try
            {
                task = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new TaskException("a task file is a JSON object");
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new TaskException("not JSON: " + ex.Message);
            }

            var spec = Parse(task, world, example, seed);
            // a world file named relative to the task's own folder
            if (spec.WorldPath != null && !Path.IsPathRooted(spec.WorldPath) && Path.GetDirectoryName(Path.GetFullPath(path)) is { } dir
                && File.Exists(Path.Combine(dir, spec.WorldPath)))
                spec.WorldPath = Path.Combine(dir, spec.WorldPath);
            return spec;
        }

        /// <summary>A value's definition: "&lt;sensor&gt;.&lt;field&gt;[i]", "pose:&lt;object&gt;.&lt;field&gt;[a:b]" or an object.</summary>
        public static TaskValueItem Item(string name, JsonNode? spec)
        {
            if (spec is JsonObject o)
            {
                var item = new TaskValueItem
                {
                    Sensor = Str(o["sensor"]),
                    Pose = Str(o["pose"]),
                    Pin = Str(o["pin"]),
                    Board = Str(o["board"]),
                    Field = Str(o["field"]) ?? "value",
                    Reduce = Str(o["reduce"]),
                };
                if (item.Sensor == null && item.Pose == null && item.Pin == null) throw new TaskException("value '" + name + "': give sensor, pose or pin");
                var unknown = o.Select(kv => kv.Key).Where(k => !ValueKeys.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
                if (unknown.Count > 0) throw new TaskException("value '" + name + "': unknown keys: " + string.Join(", ", unknown));   // [api-ic-ad] "feild" read "value", which was no number
                if (o["index"] is JsonArray idx) item.Index = idx.Select(x => (int)Num(x, 0)).ToArray();
                if (o["slice"] is JsonArray sl && sl.Count == 2) item.Slice = ((int)Num(sl[0], 0), (int)Num(sl[1], 0));
                if (item.Reduce != null && !(item.Reduce is "min" or "max" or "sum" or "mean"))
                    throw new TaskException("value '" + name + "': reduce is one of min, max, sum, mean");
                return item;
            }

            string text = Str(spec)?.Trim() ?? string.Empty;
            var m = PathPattern.Match(text);
            if (!m.Success) throw new TaskException("value '" + name + "': '" + text + "' is not <sensor>.<field>[i] or pose:<object>.<field>[i]");
            string source = m.Groups[1].Value;
            var result = source.StartsWith("pose:", StringComparison.Ordinal)
                ? new TaskValueItem { Pose = source.Substring(5) }
                : new TaskValueItem { Sensor = source };
            result.Field = m.Groups[2].Value;
            if (m.Groups[3].Success && !m.Groups[4].Success) result.Index = new[] { int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) };
            else if (m.Groups[3].Success) result.Slice = (int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture));
            return result;
        }

        /// <summary>The world.load parameters that open the task's world (its world, seed, firmware, sensors and load options).</summary>
        public JsonObject LoadParameters()
        {
            var p = (JsonObject)LoadOptions.DeepClone();
            if (WorldPath != null) p["path"] = WorldPath;
            else p["example"] = Example;
            p["seed"] = Seed;
            p["firmware"] = Firmware;
            if (Sensors.Count > 0) p["sensors"] = Sensors.DeepClone();
            return p;
        }

        /// <summary>The observation names the values read ("odom", "pose:O1", "pin:U1.D3"), each once.</summary>
        public IReadOnlyList<string> Sources => Values.Values.Select(v => v.Source).Distinct(StringComparer.Ordinal).ToList();

        private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        private static double Num(JsonNode? n, double fallback)
        {
            if (n == null) return fallback;
            if (n is JsonValue v)
            {
                var x = TaskValueItem.NumberOf(v);
                if (!double.IsNaN(x.Number)) return x.Number;
                if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
            }

            throw new FormatException("'" + n.ToJsonString() + "' is not a number");
        }

        private static bool Bool(JsonNode? n, bool fallback)
        {
            if (n == null) return fallback;
            if (n is JsonValue v)
            {
                if (v.TryGetValue<bool>(out var b)) return b;
                double d = TaskValueItem.NumberOf(v).Number;
                if (!double.IsNaN(d)) return d != 0;
            }

            throw new FormatException("'" + n.ToJsonString() + "' is not true or false");
        }
    }

    /// <summary>[ai-gorev-kalan] Where a task's value comes from and which part of the reading it is.</summary>
    public sealed class TaskValueItem
    {
        public string? Sensor { get; set; }
        public string? Pose { get; set; }
        public string? Pin { get; set; }
        public string? Board { get; set; }
        public string Field { get; set; } = "value";
        public int[]? Index { get; set; }
        public (int From, int To)? Slice { get; set; }
        public string? Reduce { get; set; }

        /// <summary>The observation it is read from, as task.py names it.</summary>
        public string Source => Sensor ?? (Pose != null ? "pose:" + Pose : "pin:" + (Board != null ? Board + "." : string.Empty) + Pin);

        /// <summary>The value from the source's reading, as task.py's _read takes it: a number, a list, or NaN.</summary>
        public TaskValue Read(JsonNode? reading)
        {
            JsonNode? value = reading is JsonObject o ? (o.TryGetPropertyValue(Field, out var f) ? f : null) : reading;
            if (value is JsonArray arr)
            {
                var all = arr.ToList();
                if (Index != null)
                {
                    var picked = Index.Select(i => i >= -all.Count && i < all.Count ? all[i < 0 ? all.Count + i : i] : null).ToList();
                    if (picked.Count == 1) return Number(picked[0]);
                    all = picked;
                }
                else if (Slice is { } s)
                {
                    int n = all.Count;
                    int a = Math.Max(0, Math.Min(n, s.From < 0 ? n + s.From : s.From)), b = Math.Max(0, Math.Min(n, s.To < 0 ? n + s.To : s.To));
                    all = b > a ? all.GetRange(a, b - a) : new List<JsonNode?>();
                }

                var xs = all.Where(x => x != null).Select(x => Number(x).Number).ToArray();
                if (Reduce == null) return TaskValue.Of(xs);
                if (xs.Length == 0) return TaskValue.Of(double.NaN);
                return TaskValue.Of(Reduce switch
                {
                    "min" => xs.Min(),
                    "max" => xs.Max(),
                    "sum" => xs.Sum(),
                    _ => xs.Average(),
                });
            }

            return Number(value);
        }

        private static TaskValue Number(JsonNode? n) => n is JsonValue v ? NumberOf(v) : TaskValue.Of(double.NaN);

        /// <summary>A JSON value as a number: one made in code holds its own type (int, long, float), one parsed converts to any.</summary>
        internal static TaskValue NumberOf(JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return TaskValue.Of(d);
            if (v.TryGetValue<int>(out var i)) return TaskValue.Of(i);
            if (v.TryGetValue<long>(out var l)) return TaskValue.Of(l);
            if (v.TryGetValue<float>(out var f)) return TaskValue.Of(f);
            if (v.TryGetValue<decimal>(out var m)) return TaskValue.Of((double)m);
            if (v.TryGetValue<bool>(out var b)) return TaskValue.Of(b);
            return TaskValue.Of(double.NaN);
        }
    }
}
