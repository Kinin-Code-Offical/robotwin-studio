"""Task files: a reinforcement-learning task as JSON — its expressions, its values, the env it makes, its evaluation.

    python -m unittest discover -s python/tests -v
"""

import json
import os
import pickle
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin import find_server  # noqa: E402
from robotwin.task import Expression, TaskError, evaluate, load_task  # noqa: E402

try:
    find_server()
    HAVE_SERVER = True
except FileNotFoundError:
    HAVE_SERVER = False

TASK = os.path.join(os.path.dirname(__file__), "..", "examples", "tasks", "drive-to-line.json")


def raw(x, v):
    return {"pose:O1": {"position": [x, 0.0, 0.04]}, "odom": {"linear_velocity": [v, 0.0, 0.0]}}


class ExpressionTests(unittest.TestCase):
    def test_arithmetic_comparisons_and_functions(self):
        e = Expression("-abs(x - 0.5) - 0.1 * clip(v, -1, 1) ** 2 if x > 0 else -1", ["x", "v"])
        self.assertAlmostEqual(-0.2 - 0.1 * 0.25, e({"x": 0.3, "v": 0.5}))
        self.assertEqual(-1, e({"x": -0.3, "v": 0}))
        self.assertTrue(Expression("0 < x <= 1 and not failed", ["x"])({"x": 1, "failed": 0}))
        self.assertAlmostEqual(1.0, Expression("mean([a, b, 3]) + min(a, b) - sqrt(4)", ["a", "b"])({"a": 1, "b": 2}))

    def test_nothing_else_runs(self):
        for bad in ("__import__('os').system('x')", "x.__class__", "open('f')", "(lambda: 1)()", "[i for i in x]", "'text'", "y + 1"):
            with self.assertRaises(TaskError, msg=bad):
                Expression(bad, ["x"])

    def test_it_pickles_as_its_text(self):
        e = pickle.loads(pickle.dumps(Expression("x * 2 + time", ["x", "v"])))
        self.assertEqual(5.0, e({"x": 2, "time": 1}))


class LoadTests(unittest.TestCase):
    def test_the_file_makes_an_env_spec_with_its_reward_and_ends(self):
        spec = load_task(TASK)
        self.assertEqual(("car", 0.05, 200, 1), (spec.example, spec.dt, spec.max_episode_steps, len(spec.actions)))
        self.assertEqual({"pose": "O1", "field": "position", "index": [0]}, spec.watch[0])
        info = {"time": 1.0, "step": 20}
        self.assertAlmostEqual(-0.2 - 0.01, spec.reward(raw(0.3, 0.1), info))
        self.assertFalse(spec.terminate(raw(0.3, 0.1), info))
        done = {"time": 3.0}
        self.assertAlmostEqual(10 - 0.01 - 0.001, spec.reward(raw(0.49, 0.01), done))   # on the line, nearly still
        self.assertTrue(done["success"] and spec.terminate(raw(0.49, 0.01), done))
        lost = {}
        spec.reward(raw(-0.4, -0.3), lost)
        self.assertTrue(lost["failure"])
        # the same task in another world; and through pickle, as a worker process gets it
        self.assertEqual("empty", load_task(TASK, example="empty").example)
        again = pickle.loads(pickle.dumps(spec.reward))
        self.assertAlmostEqual(-0.2 - 0.01, again(raw(0.3, 0.1), {}))

    def test_every_problem_at_once(self):
        with self.assertRaises(TaskError) as e:
            load_task({"world": {}, "values": {"time": "odom.x", "x": "no path"}, "reward": "y * 2", "colour": "red"})
        text = str(e.exception)
        for part in ("unknown keys: colour", "world:", "observations:", "value 'time'", "value 'x'"):
            self.assertIn(part, text)

    def test_a_values_misnamed_key(self):
        for value, part in (({"sensor": "odom", "feild": "x"}, "value 'v': unknown keys: feild"), ({"sensor": "scan", "reduce": "least"}, "value 'v': reduce")):
            with self.assertRaises(TaskError) as e:
                load_task({"world": {"example": "car"}, "observations": [{"sensor": "odom"}], "values": {"v": value}, "reward": "v"})
            self.assertIn(part, str(e.exception))

    def test_a_slice_reduced(self):
        spec = load_task({"world": {"example": "car"}, "observations": [{"sensor": "scan", "field": "ranges"}],
                          "values": {"ahead": {"sensor": "scan", "field": "ranges", "slice": [1, 4], "reduce": "min"}},
                          "reward": "ahead"})
        self.assertEqual(0.5, spec.reward({"scan": {"ranges": [0.1, 2.0, None, 0.5, 0.2]}}, {}))
        # an index past the end reads as no number, and a reward that is no number counts as 0
        beyond = load_task({"world": {"example": "car"}, "observations": [{"pose": "O1"}], "values": {"z": "pose:O1.position[5]"}, "reward": "z"})
        self.assertEqual(0.0, beyond.reward({"pose:O1": {"position": [1.0, 2.0, 3.0]}}, {}))


class TaskExperimentTests(unittest.TestCase):
    """[ai-gorev] A task written as the experiment the app and experiment.run run."""

    def test_positions_become_metrics_and_the_success_their_range(self):
        from robotwin.task import task_experiment
        out = task_experiment(TASK, repeats=4)
        spec = out["spec"]
        self.assertEqual(10.0, spec["duration"])   # dt 0.05 × 200 steps
        self.assertEqual(0.05, spec["sampleInterval"])
        self.assertEqual((4, 0, False), (spec["repeats"], spec["seed"], spec["firmware"]))
        self.assertEqual([{"name": "x", "source": "O1.x", "reduce": "final", "accept": "0.47 … 0.53"}], spec["metrics"])
        self.assertEqual(["v"], out["skipped"])   # a sensor's value: no experiment source
        self.assertEqual({"example": "car"}, out["load"])

    def test_one_sided_criteria_and_a_task_without_positions(self):
        from robotwin.task import TaskError, _criteria, task_experiment
        self.assertEqual({"x": "> 1.5", "y": "<= -0.2"}, _criteria("x > 1.5 and y <= -0.2"))
        self.assertEqual({}, _criteria("hypot(x, y) < 0.1"))
        with open(TASK, encoding="utf-8") as f:
            task = json.load(f)
        task["values"] = {"v": "odom.linear_velocity[0]"}
        task["reward"] = "-abs(v)"
        task["success"] = None
        task["failure"] = None
        with self.assertRaises(TaskError):
            task_experiment(task)


@unittest.skipUnless(HAVE_SERVER, "RobotWin.Headless not built")
class RunTests(unittest.TestCase):
    def test_the_tasks_experiment_runs(self):
        from robotwin import launch
        from robotwin.task import task_experiment
        out = task_experiment(TASK, repeats=2)
        spec = dict(out["spec"], duration=0.5)
        with launch(**out["load"], firmware=False) as server:
            r = server.client().call("experiment.run", spec=spec)
        self.assertEqual(2, len(r["runs"]))
        self.assertIn("x", r["runs"][0]["values"])

    def test_a_controller_reaches_the_line_and_reversing_fails(self):
        from robotwin.env import RobotWinEnv
        env = RobotWinEnv(load_task(TASK))
        try:
            def steer(obs):
                x, v = obs[0], obs[1]
                return [max(-0.3, min(0.3, 2.0 * (0.5 - x) - v))]

            good = evaluate(env, steer, episodes=2)
            self.assertEqual(1.0, good["success_rate"])
            self.assertTrue(all(r["end"] == "success" for r in good["episodes"]))
            bad = evaluate(env, lambda obs: [-0.3], episodes=1)
            self.assertEqual("failure", bad["episodes"][0]["end"])
            self.assertLess(bad["mean_return"], good["mean_return"])
        finally:
            env.close()

    def test_each_episode_draws_its_masses_and_friction(self):
        from robotwin.env import RobotWinEnv
        with open(TASK, encoding="utf-8") as f:
            task = json.load(f)
        task["randomize"] = {"mass": 0.2, "friction": 0.3, "position": 0, "yaw_deg": 0}
        env = RobotWinEnv(load_task(task))
        try:
            first = env.reset(seed=5)[1]["randomized"]
            self.assertIn("O1", first["mass_kg"])
            self.assertEqual(first, env.reset(seed=5)[1]["randomized"])   # the same seed, the same world
            self.assertNotEqual(first["friction"], env.reset(seed=6)[1]["randomized"]["friction"])
        finally:
            env.close()


if __name__ == "__main__":
    unittest.main()
