"""[python-sdk-2] A world, its runs, its experiments and its reports as Python objects over the JSON-RPC API.

    from robotwin.sdk import World

    with World.open(example="empty") as w:
        box = w.add_box("Box", size=(0.05, 0.05, 0.05), position=(0, 0, 0.3))
        box.mass = 0.2                      # world.edit set
        run = w.run(seconds=0.5)            # analysis.run
        z = run.channels[box.channel("pz")] # a NumPy array when NumPy is there
        run.report("fall.pdf", purpose="How fast a box falls.")
        ex = w.experiment(factors=[{"target": "environment.Gravity", "values": [9.81, 1.62]}],
                          metrics=[{"name": "low", "source": "Box.z", "reduce": "min", "accept": "< 0.06"}], duration=0.35)
        print(ex.passed, ex.uncertainty()["success"], ex.cause(verify=True)["causes"])

Every object keeps its client: what it reads comes from the server when asked (``run.channels[...]`` reads one channel).
"""
from __future__ import annotations

import os

from typing import Any, Dict, Iterator, List, Mapping, Optional, Sequence

from .client import RobotWinClient, Server, launch

try:  # NumPy is optional: lists without it
    import numpy as _np  # type: ignore
except ImportError:  # pragma: no cover
    _np = None


def _array(values: Sequence[float]):
    return _np.asarray(values, dtype=float) if _np is not None else list(values)


class Object:
    """A world object: its id and name, its pose, its mass (writable) and its recorded channels' names."""

    def __init__(self, world: "World", id: str, name: str, kind: str):
        self._world, self.id, self.name, self.kind = world, id, name, kind

    @property
    def pose(self) -> dict:
        return self._world.client.call("object.get_pose", id=self.id)

    @property
    def position(self):
        return _array(self.pose["position"])

    @property
    def mass(self) -> Optional[float]:
        return self._world.client.call("geometry.mass", object=self.id).get("mass_kg")

    @mass.setter
    def mass(self, kg: float) -> None:
        self._world.edit([{"op": "set", "id": self.id, "mass_g": float(kg) * 1000}])

    def set(self, **fields: Any) -> None:
        """``world.edit`` ``set`` on this object (name, position, rpy_deg, fixed, mass_g, params …)."""
        self._world.edit([dict({"op": "set", "id": self.id}, **fields)])

    def channel(self, quantity: str) -> str:
        """The recorded channel of this object's body: ``pz``, ``vz``, ``speed`` … → ``body/<id>/<quantity>``."""
        return "body/" + self.id + "/" + quantity

    def __repr__(self) -> str:
        return f"Object({self.name or self.id!r}, {self.kind})"


class Objects(Mapping[str, Object]):
    """The world's objects by name (or id)."""

    def __init__(self, world: "World"):
        self._world = world

    def _all(self) -> List[Object]:
        return [Object(self._world, o["id"], o.get("name", ""), o.get("kind", "")) for o in self._world.client.call("object.list")]

    def __getitem__(self, key: str) -> Object:
        for o in self._all():
            if key in (o.id, o.name):
                return o
        raise KeyError(key)

    def __iter__(self) -> Iterator[str]:
        return iter([o.name or o.id for o in self._all()])

    def __len__(self) -> int:
        return len(self._all())


class Channels(Mapping[str, Any]):
    """A run's recorded channels by name, each read from the server when asked (a NumPy array with NumPy)."""

    def __init__(self, run: "Run"):
        self._run = run
        self._names: Optional[List[str]] = None
        self._cache: Dict[str, Any] = {}

    def names(self) -> List[str]:
        if self._names is None:
            self._names = [c["name"] for c in self._run.client.call("analysis.channels")]
        return self._names

    def __getitem__(self, name: str):
        if name not in self._cache:
            got = self._run.client.call("analysis.channel", name=name, max=100000)
            self._cache[name] = _array(got["channels"][0]["values"])
            self._run._time = self._run._time if self._run._time is not None else _array(got["time"])
        return self._cache[name]

    def __iter__(self) -> Iterator[str]:
        return iter(self.names())

    def __len__(self) -> int:
        return len(self.names())


class Run:
    """The last ``analysis.run``: its channels, its time axis, pictures of its moments, its report and its comparisons."""

    def __init__(self, client: RobotWinClient, summary: dict):
        self.client, self.summary = client, summary
        self.channels = Channels(self)
        self._time = None

    @property
    def run_id(self) -> Optional[str]:
        return self.summary.get("run_id")

    @property
    def time(self):
        if self._time is None:
            first = self.channels.names()[0]
            self._time = _array(self.client.call("analysis.channel", name=first, max=100000)["time"])
        return self._time

    def frame(self, time: float, **view: Any) -> dict:
        """``analysis.frame`` at a time (overlay, eye, target, width, height …)."""
        return self.client.call("analysis.frame", time=time, **view)

    def report(self, path: str, purpose: Optional[str] = None, **kw: Any) -> dict:
        """``report.build``: HTML, Markdown, PDF or JSON by the extension."""
        if purpose is not None:
            kw["purpose"] = purpose
        return self.client.call("report.build", path=path, **kw)

    def compare(self, path: str, channels: Dict[str, str], **kw: Any) -> dict:
        """``analysis.compare``: a real recording (CSV, rosbag2, serial log) beside this run."""
        return self.client.call("analysis.compare", path=path, channels=dict(channels), **kw)

    def overlay(self, channel: str, **kw: Any) -> dict:
        """``analysis.overlay``: the channel with a measurement, a formula and its runs' band."""
        return self.client.call("analysis.overlay", channel=channel, **kw)

    def calibrate(self, recording: dict, channels: Dict[str, str], params: List[dict], **kw: Any) -> dict:
        """``analysis.calibrate``: the parameters closest to the recording."""
        return self.client.call("analysis.calibrate", recording=recording, channels=dict(channels), params=list(params), **kw)

    def reliability(self, **kw: Any) -> dict:
        return self.client.call("analysis.reliability", **kw)

    def __repr__(self) -> str:
        return f"Run({self.run_id}, {self.summary.get('simulated_s')} s)"


class ExperimentRun:
    """An ``experiment.run``'s result, with what can be asked of it afterwards."""

    def __init__(self, client: RobotWinClient, result: dict):
        self.client, self.result = client, result

    @property
    def run_id(self) -> Optional[str]:
        return (self.result.get("provenance") or {}).get("run_id")

    @property
    def passed(self) -> Optional[bool]:
        return self.result.get("passed")

    @property
    def runs(self) -> List[dict]:
        return self.result.get("runs", [])

    def _ask(self, method: str, **kw: Any) -> dict:
        if self.run_id:
            kw.setdefault("run_id", self.run_id)
        return self.client.call(method, **kw)

    def uncertainty(self, **kw: Any) -> dict:
        return self._ask("experiment.uncertainty", **kw)

    def diagnose(self, **kw: Any) -> dict:
        return self._ask("experiment.diagnose", **kw)

    def cause(self, verify: bool = False, **kw: Any) -> dict:
        return self._ask("experiment.cause", verify=verify, **kw)

    def regression(self, out: str, **kw: Any) -> dict:
        return self._ask("experiment.regression", out=out, **kw)

    def __repr__(self) -> str:
        return f"ExperimentRun({self.run_id}, passed={self.passed}, {len(self.runs)} runs)"


class World:
    """A world on a headless server: its objects, editing, stepping, pictures, analyses and experiments."""

    def __init__(self, client: RobotWinClient, server: Optional[Server] = None):
        self.client, self._server = client, server
        self.objects = Objects(self)

    @classmethod
    def open(cls, path: Optional[str] = None, example: Optional[str] = None, firmware: bool = False, seed: int = 0,
             workdir: Optional[str] = None, **kw: Any) -> "World":
        """Starts a headless server with a world file or an example (``world.load``); ``workdir`` is the folder its files go
        to (reports, datasets, regressions: the API writes only under it)."""
        extra = list(kw.pop("extra_args", ()))
        if workdir:
            extra += ["--workdir", os.path.abspath(workdir)]
        server = launch(firmware=firmware, seed=seed, extra_args=extra, **kw)
        client = server.client()
        load: Dict[str, Any] = {"firmware": firmware, "seed": seed}
        if path:
            load["path"] = path
        elif example:
            load["example"] = example
            load["world"] = True
        else:
            load["example"] = "empty"
            load["world"] = True
        client.call("world.load", **load)
        return cls(client, server)

    def __enter__(self) -> "World":
        return self

    def __exit__(self, *exc: Any) -> None:
        self.close()

    def close(self) -> None:
        try:
            self.client.close()
        finally:
            if self._server is not None:
                self._server.close()

    def edit(self, ops: List[dict]) -> dict:
        return self.client.call("world.edit", ops=list(ops))

    def add_box(self, name: str, size=(0.05, 0.05, 0.05), position=(0, 0, 0), **fields: Any) -> Object:
        got = self.edit([dict({"op": "add_body", "shape": "box", "size": list(size), "position": list(position), "name": name}, **fields)])
        self.client.call("sim.step", dt=1e-4, steps=1)   # the scene is built with its first step
        return self.objects[got["ids"][0]]

    def step(self, seconds: float, dt: float = 0.01) -> dict:
        return self.client.call("sim.step", dt=dt, steps=max(1, int(round(seconds / dt))))

    def render(self, **view: Any) -> dict:
        """``render.frame`` (output, eye, target, width, height, overlay …)."""
        return self.client.call("render.frame", **view)

    def run(self, seconds: float = 1.0, accuracy: str = "fast", rate: float = 200, **kw: Any) -> Run:
        """``analysis.run`` and its result."""
        summary = self.client.call("analysis.run", seconds=seconds, accuracy=accuracy, rate=rate, **kw)
        return Run(self.client, summary)

    def experiment(self, factors: Sequence[dict] = (), metrics: Sequence[dict] = (), duration: float = 1.0, repeats: int = 1,
                   name: str = "experiment", **spec: Any) -> ExperimentRun:
        """``experiment.run`` on this world: factors and metrics as the API takes them; sampling, samples, seed … in ``spec``."""
        body = dict({"name": name, "duration": duration, "repeats": repeats, "firmware": False,
                     "factors": list(factors), "metrics": list(metrics)}, **spec)
        return ExperimentRun(self.client, self.client.call("experiment.run", spec=body))

    def __repr__(self) -> str:
        return f"World({len(self.objects)} objects)"
