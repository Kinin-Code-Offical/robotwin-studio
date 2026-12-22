using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Automation;
using Xunit;

namespace RobotTwin.CoreSim.Tests
{
    /// <summary>
    /// [ai-gorev-kalan] Task files in the core: the expression language gives what python/robotwin/task.py gives, nothing outside
    /// it runs, a task's problems come at once, and task.open / task.status follow a world's episodes.
    /// </summary>
    public sealed class TaskTests
    {
        private static string DriveToLine()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "python", "examples", "tasks", "drive-to-line.json"))) dir = dir.Parent;
            Assert.NotNull(dir);
            return Path.Combine(dir!.FullName, "python", "examples", "tasks", "drive-to-line.json");
        }

        private static Dictionary<string, TaskValue> Values(params (string Name, double Value)[] values)
        {
            var d = new Dictionary<string, TaskValue>(StringComparer.Ordinal);
            foreach (var (n, v) in values) d[n] = TaskValue.Of(v);
            return d;
        }

        [Theory]
        // the values python/robotwin/task.py's Expression gives (Python's precedence, % and functions)
        [InlineData("-2**2", 0, -4.0)]
        [InlineData("2**-1", 0, 0.5)]
        [InlineData("-7 % 3", 0, 2.0)]
        [InlineData("7 % -3", 0, -2.0)]
        [InlineData("2**3**2", 0, 512.0)]
        [InlineData("1 < x < 3", 2, 1.0)]
        [InlineData("x if x > 1 else -x", 0.5, -0.5)]
        [InlineData("hypot(3, 4) + log(8, 2) + exp(0)", 0, 9.0)]
        [InlineData("max([1, x, 3]) - min(x, 0)", 5, 5.0)]
        [InlineData("sum(1, 2, 3) / 2", 0, 3.0)]
        [InlineData("not x or x == 0", 0, 1.0)]
        [InlineData("True + True * 3", 0, 4.0)]
        [InlineData("clip(x, 0, 1) - abs(-x)", 1.5, -0.5)]
        [InlineData("1e-3 * 2.5e3 + .5", 0, 3.0)]
        [InlineData("(x - 1) * (x + 1)", 3, 8.0)]
        public void ExpressionsGiveWhatPythonGives(string text, double x, double expected)
        {
            var e = new TaskExpression(text, new[] { "x" });
            Assert.Equal(expected, e.Number(Values(("x", x))), 12);
        }

        [Fact]
        public void TheTasksOwnExamplesEvaluateAsInPython()
        {
            var e = new TaskExpression("-abs(x - 0.5) - 0.1 * clip(v, -1, 1) ** 2 if x > 0 else -1", new[] { "x", "v" });
            Assert.Equal(-0.2 - 0.1 * 0.25, e.Number(Values(("x", 0.3), ("v", 0.5))), 12);
            Assert.Equal(-1, e.Number(Values(("x", -0.3), ("v", 0))));
            Assert.True(new TaskExpression("0 < x <= 1 and not failed", new[] { "x" }).Truth(Values(("x", 1), ("failed", 0))));
            Assert.Equal(1.0, new TaskExpression("mean([a, b, 3]) + min(a, b) - sqrt(4)", new[] { "a", "b" }).Number(Values(("a", 1), ("b", 2))), 12);
            Assert.True(new TaskExpression("x", new[] { "x" }).Truth(Values(("x", double.NaN))));   // bool(nan) is True
        }

        [Theory]
        [InlineData("__import__('os').system('x')")]
        [InlineData("x.__class__")]
        [InlineData("open('f')")]
        [InlineData("(lambda: 1)()")]
        [InlineData("[i for i in x]")]
        [InlineData("'text'")]
        [InlineData("y + 1")]
        [InlineData("x // 2")]
        [InlineData("x[0]")]
        [InlineData("abs(x=1)")]
        [InlineData("")]
        public void NothingElseRuns(string text)
        {
            Assert.Throws<TaskException>(() => new TaskExpression(text, new[] { "x" }));
        }

        [Fact]
        public void TheFileReadsAsTaskPyReadsItAndJudgesTheSteps()
        {
            var spec = TaskSpec.Load(DriveToLine());
            Assert.Equal(("car", 0.05, 200, 1), (spec.Example, spec.Dt, spec.MaxEpisodeSteps, spec.Actions));
            Assert.Equal("pose:O1", spec.Values["x"].Source);
            Assert.Equal(new[] { 0 }, spec.Values["x"].Index);

            JsonNode? Raw(string source, double x, double v) => source == "pose:O1"
                ? new JsonObject { ["position"] = new JsonArray(x, 0.0, 0.04) }
                : new JsonObject { ["linear_velocity"] = new JsonArray(v, 0.0, 0.0) };

            var t = new TaskTracker(spec);
            t.AfterStep(s => Raw(s, 0.3, 0.1), 1.0, false, false);
            Assert.Equal(-0.2 - 0.01, t.Return, 12);
            Assert.Null(t.End);
            t.AfterStep(s => Raw(s, 0.49, 0.01), 3.0, false, false);   // on the line, nearly still
            Assert.Equal(-0.2 - 0.01 + 10 - 0.01 - 0.001, t.Return, 12);
            Assert.Equal("success", t.End);
            t.AfterStep(s => Raw(s, 0.49, 0.01), 3.05, false, false);   // the episode has ended: not counted
            Assert.Equal(2, t.Steps);
            t.NewEpisode();
            t.AfterStep(s => Raw(s, -0.4, -0.3), 0.5, false, false);
            Assert.Equal("failure", t.End);
            Assert.Equal(-0.9 - 0.03 - 10, t.Return, 12);
            Assert.Equal(new[] { "success", "failure" }, new[] { t.Episodes[0].End, t.Episodes[1].End });
            Assert.Equal(0.5, t.SuccessRate);
        }

        [Fact]
        public void ATasksProblemsComeAtOnce()
        {
            var bad = new JsonObject
            {
                ["world"] = new JsonObject(),
                ["values"] = new JsonObject { ["time"] = "pose:O1.position[0]", ["far"] = "nothing here" },
                ["reward"] = "far +",
                ["colour"] = "red",
            };
            var ex = Assert.Throws<TaskException>(() => TaskSpec.Parse(bad));
            foreach (var part in new[] { "unknown keys: colour", "world:", "observations:", "value 'time'", "value 'far'", "far +" })
                Assert.Contains(part, ex.Message);
        }

        [Fact]
        public void AValuesMisnamedKeyIsAProblem()
        {
            var bad = new JsonObject
            {
                ["world"] = new JsonObject { ["example"] = "car" }, ["observations"] = new JsonArray(new JsonObject { ["sensor"] = "odom" }),
                ["values"] = new JsonObject { ["v"] = new JsonObject { ["sensor"] = "odom", ["feild"] = "x" } }, ["reward"] = "v",
            };
            Assert.Contains("value 'v': unknown keys: feild", Assert.Throws<TaskException>(() => TaskSpec.Parse(bad)).Message);
        }

        [Fact]
        public void TaskOpenFollowsTheEpisodesOfTheLoadedWorld()
        {
            var task = (JsonObject)JsonNode.Parse(File.ReadAllText(DriveToLine()))!;
            task["max_episode_steps"] = 4;
            using var s = new ApiSession();
            var opened = s.Call("task.open", new JsonObject { ["task"] = task })!;
            Assert.Equal("Drive to the line", (string?)opened["name"]);
            Assert.Equal("car", (string?)opened["world"]);
            s.Call("world.reset", new JsonObject { ["seed"] = 0 });   // before any step: still the first episode
            for (int i = 0; i < 6; i++) s.Call("sim.step", new JsonObject { ["dt"] = 0.05, ["observe"] = new JsonArray("odom") });
            var status = s.Call("task.status", null)!;
            Assert.Equal(1, (int)status["episode"]!);
            Assert.Equal(4, (int)status["step"]!);
            Assert.Equal("steps", (string?)status["ended"]);
            double ret = (double)status["return"]!;
            Assert.InRange(ret, -4 * 0.55, -4 * 0.3);   // no agent: the car near its start, about half a metre from the line
            Assert.InRange((double)status["values"]!["x"]!, -0.2, 0.2);

            s.Call("world.reset", new JsonObject { ["seed"] = 1 });
            s.Call("sim.step", new JsonObject { ["dt"] = 0.05 });
            status = s.Call("task.status", null)!;
            Assert.Equal(2, (int)status["episode"]!);
            Assert.Equal(1, (int)status["step"]!);
            Assert.Single(status["episodes"]!.AsArray());
            Assert.Equal(ret, (double)status["mean_return"]!, 6);

            s.Call("world.load", new JsonObject { ["example"] = "car", ["firmware"] = false });   // another world closes the task
            var ex = Assert.Throws<ApiException>(() => s.Call("task.status", null));
            Assert.Equal(ApiException.NotLoaded, ex.Code);
        }

        [Fact]
        public void AnUnusableTaskIsRefusedWithItsProblems()
        {
            using var s = new ApiSession();
            var ex = Assert.Throws<ApiException>(() => s.Call("task.open", new JsonObject { ["task"] = new JsonObject { ["world"] = new JsonObject { ["example"] = "car" } } }));
            Assert.Equal(ApiException.InvalidParams, ex.Code);
            Assert.Contains("observations", ex.Message);
        }
    }
}
