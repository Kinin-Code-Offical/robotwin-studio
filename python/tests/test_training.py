"""A training run's record: episodes as they end, the moving average, the files.

    python -m unittest discover -s python/tests -v
"""

import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from robotwin.training import TrainingLog  # noqa: E402


class _Toy:
    """Three steps an episode; the reward grows with the episode number; every second episode succeeds."""

    def __init__(self):
        self.episode, self.t = 0, 0

    def reset(self, seed=None):
        self.episode += 1
        self.t = 0
        return [0.0], {}

    def step(self, action):
        self.t += 1
        done = self.t == 3
        return [0.0], float(self.episode), done, False, ({"success": True} if done and self.episode % 2 == 0 else {})


class _FilmingClient:
    """The server's two recording calls: each film says which episode it was."""

    def __init__(self):
        self.calls, self.n = [], 0

    def call(self, method, **params):
        import base64
        self.calls.append((method, params))
        if method == "render.record_stop":
            self.n += 1
            return {"data": base64.b64encode(b"GIF89a film %d" % self.n).decode(), "frames": 3}
        return {"recording": True}


class _FilmedToy(_Toy):
    def __init__(self):
        super().__init__()
        self.client = _FilmingClient()


class TrainingLogTests(unittest.TestCase):
    def test_the_chosen_episodes_are_filmed_and_linked(self):
        log = TrainingLog(videos={"episodes": ["first", "best", "last", 2], "fps": 5, "width": 64, "height": 48})
        env = log.watch(_FilmedToy())
        rewards = []
        for _ in range(4):
            env.reset()
            done = False
            while not done:
                _, r, terminated, truncated, _ = env.step([0])
                done = terminated or truncated
        calls = env.client.calls
        self.assertEqual(4, sum(1 for m, _ in calls if m == "render.record_stop"))   # best and last film every episode
        self.assertEqual({"fps": 5, "width": 64, "height": 48}, calls[0][1])
        self.assertEqual(1, log.videos["first"][0])
        self.assertEqual(4, log.videos["best"][0])   # the return grows with the episode
        self.assertEqual(4, log.videos["last"][0])
        self.assertEqual(b"GIF89a film 2", log.videos["episode-2"][2])
        with tempfile.TemporaryDirectory() as d:
            paths = log.save(d, title="Toy")
            self.assertTrue(os.path.isfile(os.path.join(d, "videos", "best.gif")))
            with open(os.path.join(d, "report.md"), encoding="utf-8") as f:
                report = f.read()
            self.assertIn("## Episodes filmed", report)
            self.assertIn("![best](videos/best.gif)", report)
            self.assertIn("Episode 2: episode 2", report)
            self.assertEqual(7, len(paths))

    def test_without_videos_nothing_is_filmed(self):
        log = TrainingLog()
        env = log.watch(_FilmedToy())
        env.reset()
        env.step([0])
        self.assertEqual([], env.client.calls)

    def test_episodes_are_recorded_as_they_end(self):
        log = TrainingLog(window=2)
        env = log.watch(_Toy())
        for _ in range(4):
            env.reset()
            done = False
            while not done:
                _, _, terminated, truncated, _ = env.step([0])
                done = terminated or truncated
        self.assertEqual([3.0, 6.0, 9.0, 12.0], log.returns)
        self.assertEqual([3.0, 4.5, 7.5, 10.5], log.moving_average())
        self.assertEqual(["ended", "success", "ended", "success"], [r["end"] for r in log.rows])
        self.assertEqual(4, env.episode)   # the wrapper passes everything else through

        with tempfile.TemporaryDirectory() as d:
            paths = log.save(d, title="Toy")
            self.assertTrue(all(os.path.isfile(p) for p in paths))
            with open(paths[0], encoding="utf-8") as f:
                self.assertEqual(5, len(f.read().strip().splitlines()))
            with open(paths[1], "rb") as f:
                self.assertEqual(b"\x89PNG", f.read(4))
            with open(paths[2], encoding="utf-8") as f:
                report = f.read()
            self.assertIn("# Toy", report)
            self.assertIn("| Success, last tenth | 100 % |", report)
            self.assertIn("![Returns](returns.png)", report)

    def test_a_gymnasium_env_stays_one(self):
        # Stable-Baselines3's Monitor takes only a gymnasium.Env: the watched environment must still be one
        import types
        fake = types.ModuleType("gymnasium")

        class Env:
            pass

        class Wrapper(Env):
            def __init__(self, env):
                self.env = env

        fake.Env, fake.Wrapper = Env, Wrapper
        saved = sys.modules.get("gymnasium")
        sys.modules["gymnasium"] = fake
        try:
            class GymToy(_Toy, Env):
                pass

            log = TrainingLog()
            env = log.watch(GymToy())
            self.assertIsInstance(env, Wrapper)
            env.reset()
            done = False
            while not done:
                _, _, terminated, truncated, _ = env.step([0])
                done = terminated or truncated
            self.assertEqual([3.0], log.returns)
        finally:
            if saved is None:
                del sys.modules["gymnasium"]
            else:
                sys.modules["gymnasium"] = saved

    def test_an_empty_log_saves_too(self):
        with tempfile.TemporaryDirectory() as d:
            paths = TrainingLog().save(d)
            with open(paths[2], encoding="utf-8") as f:
                self.assertIn("No episode ended.", f.read())


if __name__ == "__main__":
    unittest.main()
