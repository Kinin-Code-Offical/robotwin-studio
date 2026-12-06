using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-gorev-kalan] Follows a task through its episodes as robotwin.env and task.py judge them: after each step the values
    /// are read, the reward (with the success or failure reward on the step that reaches it) added to the return; the episode
    /// ends at success, at failure (also a failed part or a halted solver, unless the task says otherwise) or at its step limit.
    /// A reset starts the next episode. Used by the API (task.open) and the app's world page.
    /// </summary>
    public sealed class TaskTracker
    {
        private readonly List<Episode> _episodes = new List<Episode>();
        private Dictionary<string, TaskValue> _values = new Dictionary<string, TaskValue>(StringComparer.Ordinal);

        public TaskTracker(TaskSpec spec)
        {
            Spec = spec ?? throw new ArgumentNullException(nameof(spec));
        }

        public TaskSpec Spec { get; }

        /// <summary>The episode under way (1 at first).</summary>
        public int EpisodeNumber { get; private set; } = 1;

        /// <summary>Steps of this episode so far.</summary>
        public int Steps { get; private set; }

        /// <summary>The return of this episode so far.</summary>
        public double Return { get; private set; }

        /// <summary>How this episode ended: null while it runs, "success", "failure" or "steps".</summary>
        public string? End { get; private set; }

        /// <summary>The episode's simulated time at its last step.</summary>
        public double Time { get; private set; }

        public IReadOnlyList<Episode> Episodes => _episodes;

        /// <summary>The values at the last step (NaN: not readable).</summary>
        public IReadOnlyDictionary<string, TaskValue> Values => _values;

        /// <summary>
        /// One step of the agent: <paramref name="read"/> gives an observation's reading by its name (null: none). Nothing is
        /// counted once the episode has ended.
        /// </summary>
        public void AfterStep(Func<string, JsonNode?> read, double time, bool failed, bool halted)
        {
            if (End != null) return;
            Steps++;
            Time = time;
            var readings = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
            var v = new Dictionary<string, TaskValue>(StringComparer.Ordinal);
            foreach (var kv in Spec.Values)
            {
                string source = kv.Value.Source;
                if (!readings.TryGetValue(source, out var reading))
                {
                    try
                    {
                        reading = read(source);
                    }
                    catch (ApiException)
                    {
                        reading = null;
                    }

                    readings[source] = reading;
                }

                v[kv.Key] = kv.Value.Read(reading);
            }

            v["time"] = TaskValue.Of(time);
            v["step"] = TaskValue.Of(Steps);
            v["failed"] = TaskValue.Of(failed);
            _values = v;

            double reward = Spec.Reward?.Number(v) ?? 0;
            bool success = Spec.Success?.Truth(v) == true, failure = Spec.Failure?.Truth(v) == true;
            if (success) reward += Spec.SuccessReward;
            if (failure) reward += Spec.FailureReward;
            if (!double.IsFinite(reward)) reward = 0;
            Return += reward;

            if (success) End = "success";
            else if (failure || (Spec.TerminateOnFailure && (failed || halted))) End = "failure";
            else if (Steps >= Spec.MaxEpisodeSteps) End = "steps";
            if (End != null) _episodes.Add(new Episode(EpisodeNumber, Steps, Return, End, Time));
        }

        /// <summary>The world was reset: the next episode starts (an episode cut short is kept as "reset"; none before a step).</summary>
        public void NewEpisode()
        {
            if (Steps == 0 && End == null) return;
            if (End == null) _episodes.Add(new Episode(EpisodeNumber, Steps, Return, "reset", Time));
            EpisodeNumber++;
            Steps = 0;
            Return = 0;
            End = null;
            Time = 0;
            _values = new Dictionary<string, TaskValue>(StringComparer.Ordinal);
        }

        /// <summary>The finished episodes that ended by success, among those that ended by the task (not by a reset).</summary>
        public double SuccessRate
        {
            get
            {
                var judged = _episodes.Where(e => e.End != "reset").ToList();
                return judged.Count == 0 ? double.NaN : judged.Count(e => e.End == "success") / (double)judged.Count;
            }
        }

        public double MeanReturn
        {
            get
            {
                var judged = _episodes.Where(e => e.End != "reset").ToList();
                return judged.Count == 0 ? double.NaN : judged.Average(e => e.Return);
            }
        }

        public JsonObject Status()
        {
            var values = new JsonObject();
            foreach (var kv in _values)
                values[kv.Key] = kv.Value.List != null ? new JsonArray(kv.Value.List.Select(x => (JsonNode?)J.N(x)).ToArray()) : J.N(kv.Value.Number);
            return new JsonObject
            {
                ["name"] = Spec.Name,
                ["episode"] = EpisodeNumber,
                ["step"] = Steps,
                ["return"] = J.N(Return),
                ["ended"] = End,
                ["values"] = values,
                ["episodes"] = new JsonArray(_episodes.Select(e => (JsonNode)e.ToJson()).ToArray()),
                ["success_rate"] = J.N(SuccessRate),
                ["mean_return"] = J.N(MeanReturn),
            };
        }

        /// <summary>One finished episode.</summary>
        public sealed class Episode
        {
            public Episode(int number, int steps, double ret, string end, double time)
            {
                Number = number;
                Steps = steps;
                Return = ret;
                End = end;
                Time = time;
            }

            public int Number { get; }
            public int Steps { get; }
            public double Return { get; }

            /// <summary>"success", "failure", "steps" or "reset".</summary>
            public string End { get; }

            public double Time { get; }

            public JsonObject ToJson() => new JsonObject
            {
                ["episode"] = Number,
                ["steps"] = Steps,
                ["return"] = J.N(Return),
                ["end"] = End,
                ["time_s"] = J.N(Time),
            };
        }
    }
}
