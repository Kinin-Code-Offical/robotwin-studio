"""A training run's record: every episode's return, length and end, their moving average, and a report.

    log = TrainingLog()
    env = log.watch(RobotWinEnv(load_task("task.json")))     # every episode recorded as it ends
    ... train (Stable-Baselines3, your own loop) ...
    log.save("runs/ppo-1", title="PPO on drive-to-line")      # training.csv, returns.png, report.md

``callback()`` gives a Stable-Baselines3 callback that does the same when SB3 is installed. Standard library only.

Türkçe: Eğitim kaydı — her bölümün getirisi, uzunluğu ve sonu, hareketli ortalaması, CSV, grafik ve rapor.
"""

from __future__ import annotations

import csv
import os
import time
from typing import Any, Dict, List

from .plot import chart_png

__all__ = ["TrainingLog"]


class TrainingLog:
    """Episodes as they end. ``window`` is the moving average's width (episodes)."""

    def __init__(self, window: int = 20):
        self.window = max(1, int(window))
        self.rows: List[Dict[str, Any]] = []
        self._started = time.time()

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
            def __init__(self):
                self.ret, self.steps = 0.0, 0

            def started(self):
                self.ret, self.steps = 0.0, 0

            def stepped(self, reward, terminated, truncated, info):
                self.ret += float(reward)
                self.steps += 1
                if terminated or truncated:
                    end = ("success" if info.get("success") else "failure" if info.get("failure") or info.get("failed")
                           else "time" if truncated else "ended")
                    log.add(self.ret, self.steps, end)

        try:
            import gymnasium  # type: ignore
        except ImportError:
            gymnasium = None

        if gymnasium is not None and isinstance(env, gymnasium.Env):
            class _GymWatched(gymnasium.Wrapper):
                def __init__(self, inner):
                    super().__init__(inner)
                    self._rec = _Recorder()

                def reset(self, **kwargs):
                    self._rec.started()
                    return self.env.reset(**kwargs)

                def step(self, action):
                    obs, reward, terminated, truncated, info = self.env.step(action)
                    self._rec.stepped(reward, terminated, truncated, info)
                    return obs, reward, terminated, truncated, info

            return _GymWatched(env)

        class _Watched:
            def __init__(self, inner):
                self._inner, self._rec = inner, _Recorder()

            def __getattr__(self, name):
                return getattr(self._inner, name)

            def reset(self, *args, **kwargs):
                self._rec.started()
                return self._inner.reset(*args, **kwargs)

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
        """training.csv (every episode), returns.png (each return and the moving average), report.md; their paths."""
        os.makedirs(folder, exist_ok=True)
        paths = [os.path.join(folder, n) for n in ("training.csv", "returns.png", "report.md")]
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
        with open(paths[2], "w", encoding="utf-8") as f:
            f.write("\n".join(lines) + "\n")
        return paths

    def __len__(self) -> int:
        return len(self.rows)

    def __repr__(self) -> str:
        s = self.summary()
        return "TrainingLog(%d episodes%s)" % (s["episodes"], ", last mean %.4g" % s["last_mean_return"] if s["episodes"] else "")

