"""Task files: a reinforcement-learning task written as JSON instead of Python.

A task names its world, the sensors to add, what the agent observes and what it may do (as :class:`robotwin.env.EnvSpec`
takes them), a few named values read from the run, and the reward, success and failure as small expressions over them:

    {
      "name": "Drive to the line",
      "world": {"example": "car"}, "seed": 0, "firmware": false,
      "dt": 0.05, "max_episode_steps": 200,
      "sensors": [{"type": "odometry", "name": "odom", "object": "O1"}],
      "observations": [{"pose": "O1", "field": "position", "index": [0], "low": -2, "high": 2}],
      "actions": [{"drive": "v", "low": -0.3, "high": 0.3}],
      "values": {"x": "pose:O1.position[0]", "v": "odom.linear_velocity[0]"},
      "reward": "-abs(x - 0.5) - 0.1 * abs(v)",
      "success": "abs(x - 0.5) < 0.03 and abs(v) < 0.05", "success_reward": 10,
      "failure": "x > 1.0", "failure_reward": -10
    }

``load_task(path)`` gives the EnvSpec (``RobotWinEnv(load_task(...))``); ``world=`` / ``example=`` move the same task to
another world. ``evaluate(env, policy, episodes)`` runs a policy over seeded episodes and gives the return, the success
rate and the length of each, with their means: the task's experiment. ``task_experiment(task)`` writes the same task as
an experiment the app and experiment.run run (experiment.json): the world's own controller over seeded repeats, the
task's position values as metrics, its success as their criteria where it says a range.

A value is ``<sensor>.<field>`` or ``pose:<object>.<field>`` with an optional ``[i]`` or ``[a:b]``, or an object
``{"sensor" | "pose" | "pin" (with "board"), "field", "index"?, "reduce"?: min | max | mean | sum}``. An expression
uses the values, ``time``, ``step`` and ``failed``, numbers, + − × / ** %, comparisons, and / or / not, ``a if c else b``
and abs, min, max, sqrt, exp, log, hypot, clip(x, lo, hi), sum, mean: nothing else runs.

Türkçe: Görev dosyası — pekiştirmeli öğrenme görevi Python yerine JSON olarak (dünya, gözlemler, eylemler, ödül, başarı).
"""

from __future__ import annotations

import ast
import json
import math
import re
from dataclasses import replace
from typing import Any, Callable, Dict, List, Optional, Sequence, Union

from .env import EnvSpec

__all__ = ["load_task", "evaluate", "task_experiment", "TaskError", "Expression"]


class TaskError(ValueError):
    """A task file that cannot be used, with every problem at once."""


_FUNCS: Dict[str, Callable[..., float]] = {
    "abs": abs, "min": min, "max": max, "sqrt": math.sqrt, "exp": math.exp, "log": math.log, "hypot": math.hypot,
    "clip": lambda x, lo, hi: min(hi, max(lo, x)), "sum": lambda *a: sum(a[0] if len(a) == 1 and isinstance(a[0], list) else a),
    "mean": lambda *a: (lambda xs: sum(xs) / len(xs) if xs else math.nan)(list(a[0]) if len(a) == 1 and isinstance(a[0], list) else list(a)),
}

_BINOPS = {ast.Add: lambda a, b: a + b, ast.Sub: lambda a, b: a - b, ast.Mult: lambda a, b: a * b, ast.Div: lambda a, b: a / b,
           ast.Pow: lambda a, b: a ** b, ast.Mod: lambda a, b: a % b}
_CMPS = {ast.Lt: lambda a, b: a < b, ast.LtE: lambda a, b: a <= b, ast.Gt: lambda a, b: a > b, ast.GtE: lambda a, b: a >= b,
         ast.Eq: lambda a, b: a == b, ast.NotEq: lambda a, b: a != b}


class Expression:
    """A small arithmetic expression over named values, checked when it is made: only numbers, the names it is given,
    the operators and the functions listed above; no attribute, no call of anything else, no import."""

    def __init__(self, text: str, names: Sequence[str]):
        self.text = text
        try:
            tree = ast.parse(text.strip(), mode="eval")
        except SyntaxError as exc:
            raise TaskError("'%s': %s" % (text, exc.msg)) from None
        self._check(tree.body, set(names) | {"time", "step", "failed"})
        self._tree = tree.body

    def __getstate__(self):   # pickled into worker processes as its text
        return {"text": self.text, "names": self._names}

    def __setstate__(self, state):
        self.__init__(state["text"], state["names"])

    @property
    def _names(self) -> List[str]:
        return sorted({n.id for n in ast.walk(self._tree) if isinstance(n, ast.Name)} - set(_FUNCS))

    def _check(self, node: ast.AST, names: set) -> None:
        if isinstance(node, ast.Constant):
            if not isinstance(node.value, (int, float, bool)):
                raise TaskError("'%s': only numbers may be written in it" % self.text)
        elif isinstance(node, ast.Name):
            if node.id not in names:
                raise TaskError("'%s': '%s' is not a value of the task (%s)" % (self.text, node.id, ", ".join(sorted(names))))
        elif isinstance(node, ast.BinOp) and type(node.op) in _BINOPS:
            self._check(node.left, names)
            self._check(node.right, names)
        elif isinstance(node, ast.UnaryOp) and isinstance(node.op, (ast.USub, ast.UAdd, ast.Not)):
            self._check(node.operand, names)
        elif isinstance(node, ast.BoolOp):
            for v in node.values:
                self._check(v, names)
        elif isinstance(node, ast.Compare) and all(type(o) in _CMPS for o in node.ops):
            self._check(node.left, names)
            for c in node.comparators:
                self._check(c, names)
        elif isinstance(node, ast.IfExp):
            for part in (node.test, node.body, node.orelse):
                self._check(part, names)
        elif isinstance(node, ast.Call) and isinstance(node.func, ast.Name) and node.func.id in _FUNCS and not node.keywords:
            for a in node.args:
                self._check(a, names)
        elif isinstance(node, (ast.List, ast.Tuple)):
            for e in node.elts:
                self._check(e, names)
        else:
            raise TaskError("'%s': %s is not allowed in a task's expression" % (self.text, type(node).__name__))

    def __call__(self, values: Dict[str, Any]) -> Any:
        return self._eval(self._tree, values)

    def _eval(self, node: ast.AST, v: Dict[str, Any]) -> Any:
        if isinstance(node, ast.Constant):
            return node.value
        if isinstance(node, ast.Name):
            return v.get(node.id, math.nan)
        if isinstance(node, ast.BinOp):
            return _BINOPS[type(node.op)](self._eval(node.left, v), self._eval(node.right, v))
        if isinstance(node, ast.UnaryOp):
            x = self._eval(node.operand, v)
            return (not x) if isinstance(node.op, ast.Not) else (-x if isinstance(node.op, ast.USub) else +x)
        if isinstance(node, ast.BoolOp):
            if isinstance(node.op, ast.And):
                return all(self._eval(e, v) for e in node.values)
            return any(self._eval(e, v) for e in node.values)
        if isinstance(node, ast.Compare):
            left = self._eval(node.left, v)
            for op, right_node in zip(node.ops, node.comparators):
                right = self._eval(right_node, v)
                if not _CMPS[type(op)](left, right):
                    return False
                left = right
            return True
        if isinstance(node, ast.IfExp):
            return self._eval(node.body, v) if self._eval(node.test, v) else self._eval(node.orelse, v)
        if isinstance(node, ast.Call):
            return _FUNCS[node.func.id](*[self._eval(a, v) for a in node.args])
        return [self._eval(e, v) for e in node.elts]


_PATH = re.compile(r"^(pose:[^.\[]+|[^.\[:]+)\.(\w+)(?:\[(-?\d+)(?::(-?\d+))?\])?$")


_VALUE_KEYS = {"sensor", "pose", "pin", "board", "field", "index", "slice", "reduce"}


def _value_item(name: str, spec: Union[str, dict]) -> dict:
    """A value's definition as an observation-like item {sensor | pose | pin, field, index?, slice?, reduce?}."""
    if isinstance(spec, dict):
        if not any(k in spec for k in ("sensor", "pose", "pin")):
            raise TaskError("value '%s': give sensor, pose or pin" % name)
        unknown = sorted(set(spec) - _VALUE_KEYS)
        if unknown:
            raise TaskError("value '%s': unknown keys: %s" % (name, ", ".join(unknown)))
        if spec.get("reduce") not in (None, "min", "max", "sum", "mean"):
            raise TaskError("value '%s': reduce is one of min, max, sum, mean" % name)
        return dict(spec)
    m = _PATH.match(str(spec).strip())
    if not m:
        raise TaskError("value '%s': '%s' is not <sensor>.<field>[i] or pose:<object>.<field>[i]" % (name, spec))
    source, field, a, b = m.groups()
    item: Dict[str, Any] = {"pose": source[5:]} if source.startswith("pose:") else {"sensor": source}
    item["field"] = field
    if a is not None and b is None:
        item["index"] = [int(a)]
    elif a is not None:
        item["slice"] = [int(a), int(b)]
    return item


def _source(item: dict) -> str:
    if "sensor" in item:
        return item["sensor"]
    if "pose" in item:
        return "pose:" + item["pose"]
    return "pin:" + (item["board"] + "." if item.get("board") else "") + item["pin"]


def _read(item: dict, raw: Dict[str, Any]) -> Any:
    reading = raw.get(_source(item), {})
    value = reading.get(item.get("field", "value")) if isinstance(reading, dict) else reading
    if isinstance(value, list):
        if "index" in item:
            picked = [value[i] if -len(value) <= i < len(value) else None for i in item["index"]]
            value = picked[0] if len(picked) == 1 else picked
        elif "slice" in item:
            value = value[item["slice"][0]:item["slice"][1]]
    if isinstance(value, list):
        xs = [float(x) for x in value if x is not None]
        how = item.get("reduce")
        if how:
            if not xs:
                return math.nan
            return {"min": min, "max": max, "sum": sum, "mean": lambda q: sum(q) / len(q)}[how](xs)
        return xs
    if value is None:
        return math.nan
    return float(value) if isinstance(value, (int, float, bool)) else value


class _TaskJudge:
    """The task's reward and its ends, as one picklable callable pair (they run in worker processes too)."""

    def __init__(self, values: Dict[str, dict], reward: Optional[str], success: Optional[str], failure: Optional[str],
                 success_reward: float, failure_reward: float):
        names = list(values)
        self.values = values
        self.reward_expr = Expression(reward, names) if reward else None
        self.success_expr = Expression(success, names) if success else None
        self.failure_expr = Expression(failure, names) if failure else None
        self.success_reward = success_reward
        self.failure_reward = failure_reward

    def read(self, raw: Dict[str, Any], info: Dict[str, Any]) -> Dict[str, Any]:
        v = {k: _read(item, raw) for k, item in self.values.items()}
        v["time"] = float(info.get("time", 0.0))
        v["step"] = float(info.get("step", 0))
        v["failed"] = 1.0 if info.get("failed") else 0.0
        return v

    def reward(self, raw: Dict[str, Any], info: Dict[str, Any]) -> float:
        v = self.read(raw, info)
        r = float(self.reward_expr(v)) if self.reward_expr else 0.0
        if self.success_expr is not None and self.success_expr(v):
            r += self.success_reward
            info["success"] = True
        if self.failure_expr is not None and self.failure_expr(v):
            r += self.failure_reward
            info["failure"] = True
        return r if math.isfinite(r) else 0.0

    def terminate(self, raw: Dict[str, Any], info: Dict[str, Any]) -> bool:
        if "success" in info or "failure" in info:
            return True
        v = self.read(raw, info)
        return bool((self.success_expr and self.success_expr(v)) or (self.failure_expr and self.failure_expr(v)))


_KNOWN = {"name", "description", "world", "seed", "firmware", "dt", "frame_skip", "max_episode_steps", "sensors", "observations",
          "actions", "values", "reward", "success", "success_reward", "failure", "failure_reward", "randomize", "camera",
          "load_options", "drive_options", "terminate_on_failure"}


def load_task(task: Union[str, dict], world: Optional[str] = None, example: Optional[str] = None, seed: Optional[int] = None) -> EnvSpec:
    """A task file (a path to its JSON, or the dict) as an EnvSpec; ``world`` / ``example`` run the same task in another world."""
    if not isinstance(task, dict):
        with open(task, encoding="utf-8") as f:
            task = json.load(f)
    problems: List[str] = []
    unknown = sorted(set(task) - _KNOWN)
    if unknown:
        problems.append("unknown keys: " + ", ".join(unknown))
    w = dict(task.get("world") or {})
    if world or example:
        w = {"path": world} if world else {"example": example}
    if not (w.get("path") or w.get("example")):
        problems.append("world: give {\"example\": NAME} or {\"path\": FILE}")
    actions = task.get("actions") or []
    observations = task.get("observations") or []
    if not observations:
        problems.append("observations: the agent must observe something")
    values: Dict[str, dict] = {}
    for name, spec in (task.get("values") or {}).items():
        if not re.match(r"^[A-Za-z_]\w*$", name) or name in ("time", "step", "failed"):
            problems.append("value '%s': a name of letters, digits and _ (not time, step or failed)" % name)
            continue
        try:
            values[name] = _value_item(name, spec)
        except TaskError as exc:
            problems.append(str(exc))
    judge = None
    try:
        judge = _TaskJudge(values, task.get("reward"), task.get("success"), task.get("failure"),
                           float(task.get("success_reward", 0.0)), float(task.get("failure_reward", 0.0)))
    except TaskError as exc:
        problems.append(str(exc))
    if problems:
        raise TaskError("; ".join(problems))
    spec = EnvSpec(
        example=w.get("example"), world=w.get("path"), seed=int(task.get("seed", 0) if seed is None else seed),
        firmware=bool(task.get("firmware", True)), dt=float(task.get("dt", 0.02)), frame_skip=int(task.get("frame_skip", 1)),
        max_episode_steps=int(task.get("max_episode_steps", 500)), sensors=list(task.get("sensors") or []),
        observations=list(observations), actions=list(actions), randomize=task.get("randomize"), camera=task.get("camera"),
        load_options=dict(task.get("load_options") or {}), drive_options=dict(task.get("drive_options") or {}),
        terminate_on_failure=bool(task.get("terminate_on_failure", True)),
        watch=list(values.values()),
    )
    if judge is not None:
        spec = replace(spec, reward=judge.reward, terminate=judge.terminate)
    return spec


def evaluate(env: Any, policy: Callable[[Any], Any], episodes: int = 10, seed: int = 0) -> dict:
    """Runs ``policy(observation) -> action`` over seeded episodes: each one's return, length and end, and their means."""
    rows = []
    for k in range(episodes):
        obs, info = env.reset(seed=seed + k)
        total, steps, end = 0.0, 0, "time"
        while True:
            obs, reward, terminated, truncated, info = env.step(policy(obs))
            total += float(reward)
            steps += 1
            if terminated or truncated:
                end = "success" if info.get("success") else "failure" if info.get("failure") or info.get("failed") else ("time" if truncated else "ended")
                break
        rows.append({"episode": k + 1, "seed": seed + k, "return": total, "steps": steps, "end": end})
    n = max(1, len(rows))
    return {
        "episodes": rows,
        "mean_return": sum(r["return"] for r in rows) / n,
        "success_rate": sum(1 for r in rows if r["end"] == "success") / n,
        "mean_steps": sum(r["steps"] for r in rows) / n,
    }


# ---------------------------------------------------------------------- the task as an experiment [ai-gorev]

_AXES = {0: "x", 1: "y", 2: "z"}
_NUM = r"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?"
_BAND = re.compile(r"^abs\(\s*(\w+)\s*-\s*(" + _NUM + r")\s*\)\s*(<=?)\s*(" + _NUM + r")$")
_SIDE = re.compile(r"^(\w+)\s*(<=?|>=?)\s*(" + _NUM + r")$")


def _criteria(success: Optional[str]) -> Dict[str, str]:
    """The success expression's ranges per value, where it says one: "abs(x - 0.5) < 0.03" → x: "0.47 … 0.53", "x > 1" → x: "> 1",
    joined by and. Anything else is not a range: its value has no criterion."""
    out: Dict[str, str] = {}
    if not success:
        return out
    for part in re.split(r"\band\b", success):
        part = part.strip().strip("()").strip()
        m = _BAND.match(part)
        if m:
            name, centre, _, tol = m.group(1), float(m.group(2)), m.group(3), float(m.group(4))
            out[name] = "%s … %s" % (repr(round(centre - tol, 12)), repr(round(centre + tol, 12)))
            continue
        m = _SIDE.match(part)
        if m:
            out[m.group(1)] = "%s %s" % (m.group(2), m.group(3))
    return out


def task_experiment(task: Union[str, dict], repeats: int = 10, path: Optional[str] = None) -> dict:
    """A task as an experiment (experiment.json): the world's own controller (its firmware or scripts) runs one episode's length
    (dt × max_episode_steps) over seeded repeats, sampled every dt. Each value that is an object's position
    ("pose:O1.position[0]") is a metric read at the end (O1.x), its criterion from the success expression where that says a
    range ("abs(x - 0.5) < 0.03" → 0.47 … 0.53); a value from a sensor has no experiment source and is listed in
    ``skipped``. The world: a task's file goes in world_file; a ready-made one is named in ``load`` to load before
    experiment.run (the spec runs on the loaded world). ``path`` also writes it."""
    if not isinstance(task, dict):
        with open(task, encoding="utf-8") as f:
            task = json.load(f)
    load_task(task)   # every problem of the task at once, before anything is written
    dt, steps = float(task.get("dt", 0.02)), int(task.get("max_episode_steps", 500))
    ranges = _criteria(task.get("success"))
    metrics, skipped = [], []
    for name, spec in (task.get("values") or {}).items():
        item = _value_item(name, spec)
        axis = (item.get("index") or [None])[0] if item.get("field") == "position" else None
        if "pose" in item and axis in _AXES:
            m = {"name": name, "source": "%s.%s" % (item["pose"], _AXES[axis]), "reduce": "final"}
            if name in ranges:
                m["accept"] = ranges[name]
            metrics.append(m)
        else:
            skipped.append(name)
    if not metrics:
        raise TaskError("no value of the task is an object's position (pose:<object>.position[i]): an experiment has nothing to measure")
    w = dict(task.get("world") or {})
    spec: Dict[str, Any] = {
        "name": task.get("name") or "task", "duration": round(dt * steps, 9), "sampleInterval": dt, "repeats": int(repeats),
        "seed": int(task.get("seed", 0)), "firmware": bool(task.get("firmware", True)), "factors": [], "metrics": metrics,
    }
    if w.get("path"):
        spec["worldFile"] = w["path"]
    out = {"spec": spec, "skipped": skipped, "load": {"example": w["example"]} if w.get("example") else {"path": w.get("path")}}
    if path:
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(spec, f, ensure_ascii=False, indent=2)
            f.write("\n")
    return out

