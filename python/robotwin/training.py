"""A training run's record: every episode's return, length and end, their moving average, and a report.

    log = TrainingLog()
    env = log.watch(RobotWinEnv(load_task("task.json")))     # every episode recorded as it ends
    ... train (Stable-Baselines3, your own loop) ...
    log.save("runs/ppo-1", title="PPO on drive-to-line")      # training.csv, returns.png, report.md

``TrainingLog(videos={"episodes": ["first", "best", "last", 50]})`` also films those episodes through the server's camera
(render.record: ``fps``, ``width``, ``height``, ``eye``, ``target`` or ``object`` may be given too); ``save`` writes them
to videos/ and links them in the report. "best" and "last" film every episode and keep the one that turns out so.

``callback()`` gives a Stable-Baselines3 callback that does the same when SB3 is installed. Standard library only.

Türkçe: Eğitim kaydı — her bölümün getirisi, uzunluğu ve sonu, hareketli ortalaması, CSV, grafik ve rapor.
"""

from __future__ import annotations

import csv
import os
import time
from typing import Any, Dict, List, Optional

from .plot import chart_png

__all__ = ["TrainingLog"]


class TrainingLog:
    """Episodes as they end. ``window`` is the moving average's width (episodes)."""

    def __init__(self, window: int = 20, videos: Optional[Dict[str, Any]] = None):
        self.window = max(1, int(window))
        self.rows: List[Dict[str, Any]] = []
        self._started = time.time()
        self.video_spec = dict(videos) if videos else None
        # label -> (episode, return, GIF bytes): "first", "best", "last" and "episode-N"
        self.videos: Dict[str, Any] = {}

    def _wanted(self, episode: int) -> bool:
        if not self.video_spec:
            return False
        marks = self.video_spec.get("episodes", ["first", "best", "last"])
        return "best" in marks or "last" in marks or episode in marks or ("first" in marks and episode == 1)

    def _keep(self, episode: int, ret: float, gif: bytes) -> None:
        marks = self.video_spec.get("episodes", ["first", "best", "last"]) if self.video_spec else []
        if "first" in marks and episode == 1:
            self.videos["first"] = (episode, ret, gif)
        if episode in marks:
            self.videos["episode-%d" % episode] = (episode, ret, gif)
        if "last" in marks:
            self.videos["last"] = (episode, ret, gif)
        if "best" in marks and ("best" not in self.videos or ret > self.videos["best"][1]):
            self.videos["best"] = (episode, ret, gif)

    def add(self, ret: float, steps: int, end: str = "", **extra: Any) -> None:
        """One episode: its return, its length in steps, how it ended (success, failure, time …) and anything else to keep."""
        self.rows.append({"episode": len(self.rows) + 1, "return": float(ret), "steps": int(steps), "end": end,
                          "wall_s": round(time.time() - self._started, 3), **extra})

    @property
    def returns(self) -> List[float]:
        return [r["return"] for r in self.rows]

    def moving_average(self) -> List[float]:
        out, total = [], 0.0
        xs = self.returns
        for i, v in enumerate(xs):
            total += v
            if i >= self.window:
                total -= xs[i - self.window]
            out.append(total / min(i + 1, self.window))
        return out

    def summary(self) -> Dict[str, Any]:
        n = len(self.rows)
        if n == 0:
            return {"episodes": 0}
        last = self.rows[-max(1, n // 10):]
        ends = [r["end"] for r in self.rows if r["end"]]
        return {
            "episodes": n,
            "steps": sum(r["steps"] for r in self.rows),
            "best_return": max(self.returns),
            "last_mean_return": sum(r["return"] for r in last) / len(last),
            "first_mean_return": sum(r["return"] for r in self.rows[:len(last)]) / len(last),
            "success_rate_last": (sum(1 for r in last if r["end"] == "success") / len(last)) if ends else None,
            "wall_s": self.rows[-1]["wall_s"],
        }

    # ------------------------------------------------------------------ recording from an environment

    def watch(self, env: Any) -> Any:
        """The environment with every episode recorded as it ends (its reward summed, its steps counted, its end read from
        info: success, failure, a failed part, or the time limit). A gymnasium environment stays one (a
        ``gymnasium.Wrapper``), so Stable-Baselines3's Monitor and VecEnvs take it."""
        log = self

        class _Recorder:
            def __init__(self, inner):
                self.ret, self.steps = 0.0, 0
                self.inner, self.filming = inner, False

            def _client(self):
                env = getattr(self.inner, "unwrapped", self.inner)
                return getattr(env, "client", None) or getattr(self.inner, "client", None)

            def started(self):
                self.ret, self.steps = 0.0, 0

            def filming_starts(self):
                # after the environment's own reset (a reset reloads the world, which would end the recording)
                self.filming = False
                episode = len(log.rows) + 1
                client = self._client()
                if client is not None and log._wanted(episode):
                    view = {k: v for k, v in log.video_spec.items() if k != "episodes"}
                    client.call("render.record", **view)
                    self.filming = True

            def stepped(self, reward, terminated, truncated, info):
                self.ret += float(reward)
                self.steps += 1
                if terminated or truncated:
                    end = ("success" if info.get("success") else "failure" if info.get("failure") or info.get("failed")
                           else "time" if truncated else "ended")
                    log.add(self.ret, self.steps, end)
                    if self.filming:
                        self.filming = False
                        import base64
                        film = self._client().call("render.record_stop")
                        log._keep(len(log.rows), self.ret, base64.b64decode(film["data"]))

        try:
            import gymnasium  # type: ignore
        except ImportError:
            gymnasium = None

        if gymnasium is not None and isinstance(env, gymnasium.Env):
            class _GymWatched(gymnasium.Wrapper):
                def __init__(self, inner):
                    super().__init__(inner)
                    self._rec = _Recorder(inner)

                def reset(self, **kwargs):
                    self._rec.started()
                    out = self.env.reset(**kwargs)
                    self._rec.filming_starts()
                    return out

                def step(self, action):
                    obs, reward, terminated, truncated, info = self.env.step(action)
                    self._rec.stepped(reward, terminated, truncated, info)
                    return obs, reward, terminated, truncated, info

            return _GymWatched(env)

        class _Watched:
            def __init__(self, inner):
                self._inner, self._rec = inner, _Recorder(inner)

            def __getattr__(self, name):
                return getattr(self._inner, name)

            def reset(self, *args, **kwargs):
                self._rec.started()
                out = self._inner.reset(*args, **kwargs)
                self._rec.filming_starts()
                return out

            def step(self, action):
                obs, reward, terminated, truncated, info = self._inner.step(action)
                self._rec.stepped(reward, terminated, truncated, info)
                return obs, reward, terminated, truncated, info

        return _Watched(env)

    def callback(self) -> Any:
        """A Stable-Baselines3 callback recording each finished episode (from the Monitor's info) into this log."""
        from stable_baselines3.common.callbacks import BaseCallback  # type: ignore

        log = self

        class _Callback(BaseCallback):
            def _on_step(self) -> bool:
                for info in self.locals.get("infos", []):
                    ep = info.get("episode")
                    if ep:
                        log.add(ep["r"], ep["l"], "success" if info.get("success") else "failure" if info.get("failure") else "")
                return True

        return _Callback()

    # ------------------------------------------------------------------ the record on disk

    def save(self, folder: str, title: str = "Training") -> List[str]:
        """training.csv (every episode), returns.png (each return and the moving average), report.md, and the filmed
        episodes as videos/LABEL.gif; their paths."""
        os.makedirs(folder, exist_ok=True)
        paths = [os.path.join(folder, n) for n in ("training.csv", "returns.png", "report.md")]
        films = []
        if self.videos:
            os.makedirs(os.path.join(folder, "videos"), exist_ok=True)
            order = ["first", "best", "last"] + sorted(k for k in self.videos if k.startswith("episode-"))
            for label in [k for k in order if k in self.videos]:
                episode, ret, gif = self.videos[label]
                name = "videos/%s.gif" % label
                with open(os.path.join(folder, name), "wb") as f:
                    f.write(gif)
                films.append((label, episode, ret, name))
                paths.append(os.path.join(folder, name))
        keys = ["episode", "return", "steps", "end", "wall_s"] + sorted({k for r in self.rows for k in r} - {"episode", "return", "steps", "end", "wall_s"})
        with open(paths[0], "w", newline="", encoding="utf-8") as f:
            w = csv.DictWriter(f, fieldnames=keys)
            w.writeheader()
            for r in self.rows:
                w.writerow(r)
        xs = [float(r["episode"]) for r in self.rows] or [0.0]
        with open(paths[1], "wb") as f:
            f.write(chart_png([(xs, self.returns or [0.0]), (xs, self.moving_average() or [0.0])], width=720, height=360))
        s = self.summary()
        lines = ["# " + title, ""]
        if s["episodes"] == 0:
            lines.append("No episode ended.")
        else:
            lines += [
                "%d episodes, %d steps, %.0f s." % (s["episodes"], s["steps"], s["wall_s"]),
                "",
                "| | |", "|---|---|",
                "| Mean return, first tenth | %.4g |" % s["first_mean_return"],
                "| Mean return, last tenth | %.4g |" % s["last_mean_return"],
                "| Best return | %.4g |" % s["best_return"],
            ]
            if s["success_rate_last"] is not None:
                lines.append("| Success, last tenth | %.0f %% |" % (100 * s["success_rate_last"]))
            lines += ["", "![Returns](returns.png)", "",
                      "Blue: each episode's return; red: the mean of the last %d." % self.window]
            if films:
                lines += ["", "## Episodes filmed", ""]
                for label, episode, ret, name in films:
                    lines += ["%s: episode %d, return %.4g" % (label.replace("-", " ").capitalize(), episode, ret), "",
                              "![%s](%s)" % (label, name), ""]
        with open(paths[2], "w", encoding="utf-8") as f:
            f.write("\n".join(lines) + "\n")
        return paths

    def __len__(self) -> int:
        return len(self.rows)

    def __repr__(self) -> str:
        s = self.summary()
        return "TrainingLog(%d episodes%s)" % (s["episodes"], ", last mean %.4g" % s["last_mean_return"] if s["episodes"] else "")

