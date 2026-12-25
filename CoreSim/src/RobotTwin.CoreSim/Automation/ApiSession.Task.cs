using System;
using System.Text.Json.Nodes;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [ai-gorev-kalan] A task followed through the API: task.open loads its world and judges every sim.step after it as
    /// robotwin.env does (values, reward, success, failure, the step limit); world.reset starts the next episode; task.status
    /// says the episode, its return and the episodes so far. Loading another world closes the task.
    /// </summary>
    public sealed partial class ApiSession
    {
        private TaskTracker? _task;

        private void AddTaskMethods()
        {
            Add("task.open", "{path | task: {…}, world?, example?, seed?} → {name, world, dt, max_episode_steps, values[], reward, success, failure} — loads a task file's world and follows its episodes: each sim.step a step, world.reset the next episode", TaskOpen);
            Add("task.status", "→ {name, episode, step, return, ended: null|success|failure|steps, values, episodes[{episode, steps, return, end, time_s}], success_rate, mean_return}", p => Tracked().Status());
            Add("task.close", "→ bool — stops following the task (the world stays loaded)", p =>
            {
                bool was = _task != null;
                _task = null;
                return JsonValue.Create(was);
            });
        }

        private TaskTracker Tracked() => _task ?? throw new ApiException(ApiException.NotLoaded, "No task is open: call task.open first");

        private JsonNode TaskOpen(JsonObject? p)
        {
            string? world = J.Str(p, "world"), example = J.Str(p, "example");
            int? seed = J.Int(p, "seed");
            TaskSpec spec;
            try
            {
                if (J.Get(p, "task") is JsonObject inline) spec = TaskSpec.Parse(inline, world, example, seed);
                else if (J.Str(p, "path") is { } path)
                {
                    path = SafePath(path, ".json");
                    if (!System.IO.File.Exists(path)) throw ApiException.Missing("file", path);
                    spec = TaskSpec.Load(path, world, example, seed);
                }
                else throw ApiException.BadParam("path", "give path (a task file) or task (its JSON)");
            }
            catch (TaskException ex)
            {
                throw new ApiException(ApiException.InvalidParams, "The task cannot be used: " + Told.Of(ex).English, "bad_task", "task");
            }

            Call("world.load", spec.LoadParameters());
            _task = new TaskTracker(spec);
            return new JsonObject
            {
                ["name"] = spec.Name,
                ["world"] = spec.WorldPath ?? spec.Example,
                ["dt"] = J.N(spec.Dt),
                ["frame_skip"] = spec.FrameSkip,
                ["max_episode_steps"] = spec.MaxEpisodeSteps,
                ["values"] = J.Strs(spec.Values.Keys),
                ["reward"] = spec.Reward?.Text,
                ["success"] = spec.Success?.Text,
                ["failure"] = spec.Failure?.Text,
            };
        }

        /// <summary>
        /// [ai-gorev-kalan] After a step: the task's values from what the step observed, else read without effect (a sensor's
        /// reading without its noise, so the agent's own readings go on as they would).
        /// </summary>
        private void TrackTask(SimRunner r, JsonObject? observed)
        {
            if (_task == null) return;
            _task.AfterStep(name =>
            {
                if (observed != null && observed.TryGetPropertyValue(name, out var seen)) return seen;
                if (r.Sensors.TryGet(name, out _)) return r.Sensors.ReadTruth(name) ?? r.Sensors.Read(name);
                return Observe(name);
            }, r.Time, r.Failed.Count > 0, r.Halted);
        }
    }
}
