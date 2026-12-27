"""Standard-library client for the RobotWin Studio automation API.

The server (``RobotWin.Headless --api <port>`` or ``RobotWinStudio.exe --api <port>``) speaks
JSON-RPC 2.0 with one JSON object per line over TCP.  See ``docs/API.md`` for every method.

Türkçe: RobotWin Studio otomasyon API'si için yalnızca standart kütüphane kullanan istemci.
"""

from __future__ import annotations

import base64
import collections
import itertools
import json
import math
import os
import shutil
import socket
import struct
import subprocess
import sys
import threading
import time
import warnings
from pathlib import Path
from typing import Any, Callable, Dict, Iterable, List, Optional, Sequence, Tuple, Union

__all__ = ["RobotWinClient", "RobotWinError", "Server", "launch", "find_server", "decode_image", "save_ppm", "save_png",
           "png_bytes", "mask_ids", "save_mask_png", "save_ply"]

DEFAULT_PORT = 5555


class RobotWinWarning(UserWarning):
    """A parameter the server did not use: a name some other method reads, sent to one that does not take it
    (``sim.step(seconds=1)`` steps its default ``dt``). Turn it into an error with
    ``warnings.simplefilter("error", RobotWinWarning)``."""


class RobotWinError(RuntimeError):
    """Error returned by the server (JSON-RPC error object).

    ``reason`` is a stable English word for programs (``unknown_object``, ``invalid_param``, ``not_loaded`` …),
    ``param`` the parameter at fault when there is one, and ``time`` the simulated time when the request had already
    changed the simulation (a request that fails before that has changed nothing).
    """

    def __init__(self, code: int, message: str, method: str = "", data: Optional[dict] = None):
        super().__init__(f"[{code}] {message}" + (f" ({method})" if method else ""))
        self.code = code
        self.message = message
        self.method = method
        self.data = data or {}
        self.reason = self.data.get("reason", "")
        self.param = self.data.get("param")
        self.time = self.data.get("time")

    @classmethod
    def from_error(cls, err: dict, method: str = "") -> "RobotWinError":
        return cls(err.get("code", -1), err.get("message", "?"), method, err.get("data") if isinstance(err.get("data"), dict) else None)


class RobotWinClient:
    """Connection to one RobotWin simulation.

    >>> with launch(example="car") as server:
    ...     sim = server.client()
    ...     sim.drive(0.2, 0.0)
    ...     sim.step(dt=0.01, steps=100)
    """

    def __init__(self, host: str = "127.0.0.1", port: int = DEFAULT_PORT, timeout: float = 120.0,
                 token: Optional[str] = None, connect_timeout: float = 10.0):
        self.host, self.port, self.timeout = host, port, timeout
        self._ids = itertools.count(1)
        self._lock = threading.Lock()
        deadline = time.monotonic() + connect_timeout
        last: Optional[Exception] = None
        while True:
            try:
                self._sock = socket.create_connection((host, port), timeout=timeout)
                break
            except OSError as exc:  # server still starting
                last = exc
                if time.monotonic() > deadline:
                    raise ConnectionError(f"RobotWin API {host}:{port} unreachable: {exc}") from last
                time.sleep(0.1)
        self._sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        self._buffer = b""
        self._pushed: "collections.deque[dict]" = collections.deque(maxlen=10000)
        self._on_events: Optional[Callable[[dict], None]] = None
        self.info = self.call("hello", token=token) if token else self.call("hello")

    # ------------------------------------------------------------------ transport

    def close(self) -> None:
        try:
            self._sock.shutdown(socket.SHUT_RDWR)
        except OSError:
            pass
        self._sock.close()

    def __enter__(self) -> "RobotWinClient":
        return self

    def __exit__(self, *exc) -> None:
        self.close()

    def _readline(self) -> bytes:
        while b"\n" not in self._buffer:
            chunk = self._sock.recv(1 << 20)
            if not chunk:
                raise ConnectionError("RobotWin API connection closed")
            self._buffer += chunk
        line, _, self._buffer = self._buffer.partition(b"\n")
        return line

    def call(self, method: str, /, **params: Any) -> Any:
        """Calls one API method; raises :class:`RobotWinError` on errors."""
        params = {k: v for k, v in params.items() if v is not None}
        request = {"jsonrpc": "2.0", "id": next(self._ids), "method": method, "params": params}
        data = (json.dumps(request, separators=(",", ":"), allow_nan=False) + "\n").encode("utf-8")
        with self._lock:
            self._sock.sendall(data)
            response = self._answer(lambda r: isinstance(r, dict) and r.get("id") == request["id"])
        if "error" in response and response["error"] is not None:
            raise RobotWinError.from_error(response["error"], method)
        result = response.get("result")
        # [api-uyari] a name the method does not take is answered, not refused: say so where the script runs
        if isinstance(result, dict) and isinstance(result.get("warnings"), list):
            for w in result["warnings"]:
                if isinstance(w, str) and " is not a parameter of " in w:
                    warnings.warn(RobotWinWarning(w), stacklevel=2)
        return result

    def _answer(self, mine) -> Any:
        """The next answer that is this call's: a late answer to an earlier call that timed out is dropped, not taken
        for this one's. An error the server could not tie to a request (id null: the line was not valid JSON) ends the
        wait with that error."""
        while True:
            response = json.loads(self._readline().decode("utf-8"))
            if isinstance(response, dict) and "method" in response and "id" not in response:
                self._notified(response)  # pushed by the server (events.subscribe), not an answer
                continue
            if mine(response):
                return response
            if isinstance(response, dict) and response.get("id") is None and response.get("error"):
                raise RobotWinError.from_error(response["error"])

    def _notified(self, message: dict) -> None:
        params = message.get("params") or {}
        if message.get("method") == "events" and self._on_events is not None:
            self._on_events(params)
        else:
            self._pushed.append(params)

    # ------------------------------------------------------------------ snapshots and pushed events

    def hinges(self, obj: Optional[str] = None) -> Any:
        """The living-hinged parts ([{id, name, bands}]), or one part's bands: each one's fold, moment, strain, set, folds
        counted, fatigue damage and life, and whether (and how) it broke."""
        return self.call("hinge.get", id=obj) if obj else self.call("hinge.list")

    def snapshot(self, name: Optional[str] = None) -> dict:
        """Keeps the run as it is now: ``restore`` brings it back to the bit (firmware, physics, everything). {id, time}."""
        return self.call("sim.snapshot", name=name)

    def restore(self, snapshot: str) -> dict:
        """The run back as it was at ``snapshot(...)``: the world loaded again and every call since made again (the
        simulation is deterministic), so it takes as long as getting there did. {id, time, calls, took_s}."""
        return self.call("sim.restore", id=snapshot)

    def checkpoint(self, name: Optional[str] = None, path: Optional[str] = None) -> dict:
        """Keeps the run's state itself: ``checkpoint_restore`` brings it back in the time a copy takes. {id, time, hash,
        parts, replayed} (replayed: the run holds something outside the program and is kept by its calls). ``path``
        also writes a .rwstate file, which brings the run back in another session of the same build."""
        return self.call("sim.checkpoint", name=name, path=path)

    def checkpoint_restore(self, checkpoint: Optional[str] = None, path: Optional[str] = None, replay: bool = False) -> dict:
        """The run back at ``checkpoint(...)`` (by its id, or from its .rwstate file); it goes on to the bit as it did from
        there. The state is read only from a file this user wrote on this computer with the same build; ``replay`` makes
        the calls of any other file again. {id, time, hash, took_s, replayed, left_out?} (left_out: the calls of somebody
        else's file that would have connected to a port or an address)."""
        return self.call("sim.checkpoint_restore", id=checkpoint, path=path, replay=replay or None)

    def checkpoint_diff(self, a: str, b: str = "now", tolerance: float = 0) -> dict:
        """Two checkpoints (or one and ``"now"``) value by value: {equal, parts: {part: {equal, max_abs, first}}}."""
        return self.call("sim.checkpoint_diff", a=a, b=b, tolerance=tolerance)

    def subscribe(self, codes: Optional[Sequence[str]] = None, kinds: Optional[Sequence[str]] = None,
                  callback: Optional[Callable[[dict], None]] = None) -> dict:
        """Events pushed while steps run, without polling: ``callback({"time", "events"})`` as each batch arrives, or kept
        for :meth:`notifications`. A run does not wait for a program that does not read: ``missed`` in a batch says how many
        events were left out. ``codes`` and ``kinds`` narrow them (``events.codes`` lists the codes)."""
        self._on_events = callback
        return self.call("events.subscribe", codes=list(codes) if codes else None, kinds=list(kinds) if kinds else None)

    def unsubscribe(self) -> bool:
        self._on_events = None
        return self.call("events.unsubscribe")

    def notifications(self) -> List[dict]:
        """The pushed batches received so far ({"time", "events"}), oldest first; taken out of the queue."""
        out = list(self._pushed)
        self._pushed.clear()
        return out

    def batch(self, calls: Sequence[tuple]) -> List[Any]:
        """Several calls in one round trip: ``batch([("sensor.read", {"name": "imu"}), ...])``."""
        reqs = []
        index: Dict[int, int] = {}
        for i, (method, params) in enumerate(calls):
            rid = next(self._ids)
            index[rid] = i
            reqs.append({"jsonrpc": "2.0", "id": rid, "method": method, "params": params or {}})
        with self._lock:
            self._sock.sendall((json.dumps(reqs, allow_nan=False) + "\n").encode("utf-8"))
            responses = self._answer(lambda r: isinstance(r, list) and all(isinstance(x, dict) and x.get("id") in index for x in r))
        out: List[Any] = [None] * len(reqs)
        for r in responses:
            i = index[r["id"]]
            if r.get("error"):
                raise RobotWinError.from_error(r["error"], calls[i][0])
            out[i] = r.get("result")
        return out

    # ------------------------------------------------------------------ world

    def load(self, path: Optional[str] = None, example: Optional[str] = None, seed: int = 0,
             firmware: bool = True, sensors: Optional[List[dict]] = None, **options: Any) -> dict:
        """Loads a .rwworld / .rwproj file or a built-in example: the World page's ready-made worlds by name (car, factory-cell, servo-arm …; info['examples'] lists them) or a ready circuit (led-button, rc-filter, arduino-blink …) or a vehicle (line-follower, obstacle-avoider, quadcopter)."""
        if path is not None:
            path = str(Path(path).resolve())
        return self.call("world.load", path=path, example=example, seed=seed, firmware=firmware, sensors=sensors, **options)

    def reset(self, seed: Optional[int] = None, randomize: Optional[dict] = None,
              observe: Optional[Iterable[str]] = None) -> dict:
        return self.call("world.reset", seed=seed, randomize=randomize, observe=list(observe) if observe else None)

    def describe(self) -> dict:
        return self.call("world.describe")

    def phase(self) -> List[dict]:
        """Each species' phase changes since the world started (boiled, evaporated, mist, condensed, dew, frost, dried,
        sublimated, frozen, melted), each as {kg, heat_j}, with the latent heat taken and given."""
        return self.call("world.phase")["species"]

    def vessel(self, id: str) -> dict:
        """A liquid's closed vessel: pressure, the air and vapour in it, the vapour's saturation, volume and boiling point
        at that pressure (closed False when the liquid is open to the room)."""
        return self.call("world.vessel", id=id)

    def step(self, dt: float = 0.01, steps: int = 1, actions: Optional[List[dict]] = None,
             observe: Optional[Iterable[str]] = None, pace: Optional[float] = None,
             stop_on_failure: bool = False, events: bool = False) -> dict:
        """Advances the simulation ``steps`` × ``dt`` seconds (after applying ``actions``)."""
        return self.call("sim.step", dt=dt, steps=steps, actions=actions,
                         observe=list(observe) if observe else None, pace=pace,
                         stop_on_failure=stop_on_failure or None, events=events or None)

    def cancel(self) -> bool:
        """Stops the step another connection is running, after its current slice (True when one was running).
        Answered at once, as are ``ping`` and ``status`` while a step runs."""
        return bool(self.call("sim.cancel"))

    def status(self) -> dict:
        return self.call("sim.status")

    def mode(self, mode: Optional[str] = None) -> dict:
        """Fast or accurate mode (``"fast"`` / ``"accurate"``) from the next slice on; without one, the run's mode."""
        return self.call("sim.mode", mode=mode)

    def task_open(self, path: Optional[str] = None, task: Optional[dict] = None, world: Optional[str] = None,
                  example: Optional[str] = None, seed: Optional[int] = None) -> dict:
        """Loads a task file's world and follows its episodes in the server: every step after it is judged as the task says,
        ``reset`` starts the next episode; ``task_status`` gives the episode, its return and the episodes so far."""
        return self.call("task.open", path=path, task=task, world=world, example=example, seed=seed)

    def task_status(self) -> dict:
        return self.call("task.status")

    def task_close(self) -> bool:
        return bool(self.call("task.close"))

    def sound_at(self, id: Optional[str] = None, point: Optional[Sequence[float]] = None, tones: int = 8) -> dict:
        """The sound at an object or a point now: ``{db, pa, tones: [{hz, pa}]}``, what the microphone module hears there."""
        if point is not None:
            x, y, z = point
            return self.call("sound.at", x=x, y=y, z=z, tones=tones)
        return self.call("sound.at", id=id, tones=tones)

    def terrain_soil(self, x: float, y: float) -> dict:
        """The soil at a point as the run left it: its layer, moisture, how deep it is pressed, how much the ground moved, its
        Bekker set and what it bears, and the soil dug and poured so far."""
        return self.call("terrain.soil", x=x, y=y)

    def terrain_wet(self, x: float, y: float, moisture: float, radius: float = 0.1) -> bool:
        """Sets the moisture (volumetric water content θ) of the loose ground within a radius for the rest of the run."""
        return bool(self.call("terrain.wet", x=x, y=y, radius=radius, moisture=moisture))

    def sound_sources(self) -> List[dict]:
        """Every source sounding now (motors, steppers, fans, propellers, gear pairs, buzzers) and the impacts still ringing."""
        return self.call("sound.sources")

    def events(self, max: int = 1000) -> List[dict]:
        return self.call("events.poll", max=max)

    @property
    def time(self) -> float:
        return self.status()["time"]

    # ------------------------------------------------------------------ objects

    def objects(self) -> List[dict]:
        return self.call("object.list")

    def get_pose(self, object_id: str) -> dict:
        return self.call("object.get_pose", id=object_id)

    def set_pose(self, object_id: str, position: Optional[Sequence[float]] = None,
                 orientation: Optional[Sequence[float]] = None, rpy_deg: Optional[Sequence[float]] = None,
                 keep_velocity: bool = False) -> dict:
        return self.call("object.set_pose", id=object_id, position=_list(position), orientation=_list(orientation),
                         rpy_deg=_list(rpy_deg), keep_velocity=keep_velocity or None)

    # ------------------------------------------------------------------ joints

    def joints(self, joint: Optional[str] = None) -> List[dict]:
        """The running world's joints (or one, by id or name): how far each has turned or slid and how fast, the force and
        torque that go through it, whether it has parted, and its motor's target and torque."""
        return self.call("world.joints", joint=joint)

    def joint_target(self, joint: str, value: float) -> dict:
        """Sends a joint's motor to an angle (deg) or a place (m), or to a speed (deg/s, m/s) where it is a speed motor.

        >>> sim.edit([{"op": "joint", "joint": "Lid", "lower": 0, "upper": 110, "motor": {"target": 0, "max_force": 2}}])
        >>> sim.joint_target("Lid", 90)
        >>> sim.step(0.01, steps=200)
        >>> sim.joints("Lid")[0]["angle_deg"]
        """
        return self.call("joint.target", joint=joint, value=value)

    # ------------------------------------------------------------------ worked by hand

    def controls(self) -> List[dict]:
        """What of the run is worked by hand: its buttons, switches, USB cables and knobs, and what a sensor of a bare circuit sees."""
        return self.call("control.list")

    def control(self, id: str, value: Any) -> dict:
        """Works a part by hand and keeps it so: True presses a button, closes a switch or plugs a USB cable in, a number is in the part's unit.

        >>> sim.control("S1", True)
        >>> sim.control("T1", 60)
        """
        return self.call("control.set", id=id, value=value)

    # ------------------------------------------------------------------ machines

    def machines(self) -> List[dict]:
        """The world's machines (cylinders, hydraulic and pneumatic units, grippers, conveyors, curtains, sensors, PLCs,
        arms, pressure vessels, wings) with the quantities each gives: [{id, name, part, quantities: [{key, label, unit}]}]."""
        return self.call("machine.list")

    def machine(self, object_id: str) -> dict:
        """A machine's state now, {key: value} (pressures in bar gauge, positions in m, flows in L/min)."""
        return self.call("machine.get", id=object_id)

    def cables(self) -> List[dict]:
        """The world's cables: ends, gauge, current, voltage, heat, burnt, plugs and the rope's pull."""
        return self.call("cable.list")

    def cable(self, cable_id: str) -> dict:
        """One cable by id or name (see cables())."""
        return self.call("cable.get", id=cable_id)

    def flexes(self) -> List[dict]:
        """The world's flexible bodies: [{id, name}]."""
        return self.call("flex.list")

    def flex(self, object_id: str) -> dict:
        """A flexible body now: tip deflection, moment, stresses against yield, safety, plastic hinge, a beam's piece stresses."""
        return self.call("flex.get", id=object_id)

    def parts(self, query: Optional[str] = None, category: Optional[str] = None, max: Optional[int] = None) -> List[dict]:
        """What can be added to a world: [{id, name, category, part, pins}] (ready parts first): all of them, or the first max."""
        params: Dict[str, Any] = {}
        if max is not None:
            params["max"] = max
        if query:
            params["query"] = query
        if category:
            params["category"] = category
        return self.call("parts.list", **params)

    def describe_part(self, part: str) -> Dict[str, Any]:
        """What a part of list_parts is: its pins and pads, and the settings it takes in params with their units, values and choices."""
        return self.call("parts.describe", part=part)

    def import_parts(self, paths: Union[str, List[str]], names: Optional[List[str]] = None, options: Optional[Dict[str, dict]] = None,
                     dry_run: bool = False, out: Optional[str] = None) -> dict:
        """Brings the parts of KiCad, SPICE, Fritzing and RobotWin library files or folders to what parts() lists:
        {parts: [{id, name, state, pins, footprint, model, ...}], left_out, issues, ...}. options by part name:
        {"footprint": ..., "pads": {pin: pad}, "own_pins": ..., "pin_names": {node: name}}; out keeps them in a .rwlib."""
        params: Dict[str, Any] = {"paths": paths}
        if names:
            params["names"] = names
        if options:
            params["options"] = options
        if dry_run:
            params["dry_run"] = True
        if out:
            params["out"] = out
        return self.call("parts.import", **params)

    def project_map(self, folder: str, depth: int = 3) -> dict:
        """A folder's RobotWin documents, and which world uses which project as a robot or a board (and whether it is up to date)."""
        return self.call("project.map", folder=folder, depth=depth)

    def links(self) -> dict:
        """The robots placed in the world from their projects (world.edit add_robot) and the boards placed on their own,
        each with its state against its project: up_to_date, source_changed, source_missing, source_unreadable or outside_workspace."""
        return self.call("world.links")

    def edit(self, ops: List[dict]) -> dict:
        """Edits the world (add_part, add_body, move, set, remove, connect, disconnect, join, joint, unjoin; add_robot, refresh_robot,
        unlink_robot, remove_robot for a project's Montaj placed as a linked robot; refresh_board), all or none; the world starts again.

        >>> sim.load(example="empty")
        >>> sim.edit([{"op": "add_part", "part": "bat-4aa", "name": "Pil"},
        ...           {"op": "add_part", "part": "motor-tt", "name": "Motor", "position": [0.1, 0, 0.03]},
        ...           {"op": "connect", "a": "Pil:+", "b": "Motor:A"}, {"op": "connect", "a": "Pil:-", "b": "Motor:B"}])
        """
        return self.call("world.edit", ops=list(ops))

    def render(self, eye: Optional[Sequence[float]] = None, target: Optional[Sequence[float]] = None, object: Optional[str] = None,
               width: int = 320, height: int = 240, fov_deg: float = 60, depth: bool = False, overlay: Optional[str] = None,
               output: Optional[str] = None, style: Optional[str] = None) -> dict:
        """A picture of the world now without a screen, as a camera reading (save_png() writes it), in its materials under
        its sun, sky and lamps (style "real") or in one colour a body ("flat", an overlay's); overlay "temperature" or "stress"; output "depth", "segmentation", "instance" (masks: save_mask_png()) or "points" (save_ply())."""
        params: Dict[str, Any] = {"width": width, "height": height, "fov_deg": fov_deg, "output": output or ("depth" if depth else "rgb")}
        if eye is not None:
            params["eye"] = list(eye)
        if target is not None:
            params["target"] = list(target)
        if object:
            params["object"] = object
        if overlay:
            params["overlay"] = overlay
        if style:
            params["style"] = style
        return self.call("render.frame", **params)

    def analysis(self, seconds: float = 2.0, accuracy: str = "standard", rate: float = 200, stress: Any = None,
                 thermal: Any = None, firmware: Optional[bool] = None) -> dict:
        """Runs the loaded world from its start as the app's render does (on a copy) and records every channel; returns a summary."""
        params: Dict[str, Any] = {"seconds": seconds, "accuracy": accuracy, "rate": rate}
        for key, value in (("stress", stress), ("thermal", thermal), ("firmware", firmware)):
            if value is not None:
                params[key] = value
        return self.call("analysis.run", **params)

    def channels(self, prefix: Optional[str] = None, group: Optional[str] = None) -> List[dict]:
        """The last analysis' channels: [{name, label, unit, group, count}]."""
        params: Dict[str, Any] = {}
        if prefix:
            params["prefix"] = prefix
        if group:
            params["group"] = group
        return self.call("analysis.channels", **params)

    def channel(self, names, start: Optional[float] = None, end: Optional[float] = None, max: int = 2000) -> dict:
        """Time series of one or more channels of the last analysis: {time, channels: [{name, unit, values, min, max, mean, last}]}."""
        params: Dict[str, Any] = {"names": [names] if isinstance(names, str) else list(names), "max": max}
        if start is not None:
            params["from"] = start
        if end is not None:
            params["to"] = end
        return self.call("analysis.channel", **params)

    def schema(self, definition: Optional[str] = None) -> dict:
        """The versioned JSON Schema of the readings, observations, actions, events and a step's answer (or one definition)."""
        return self.call("api.schema", **({"def": definition} if definition else {}))

    def summary(self, language: str = "en", max_notes: int = 8) -> dict:
        """The last analysis told by rules: headline, failures in order with what came just before each, warnings, limits passed, the numbers worth knowing; ``text`` holds it in lines."""
        return self.call("analysis.summary", language=language, max_notes=max_notes)

    def compare_recording(self, path: str, channels: Dict[str, str], tolerance: Optional[Dict[str, float]] = None,
                          time_column: str = "time", offset_s: float = 0.0, max_lag_s: float = 0.5, out: Optional[str] = None,
                          format: Optional[str] = None, topics: Optional[List[str]] = None) -> dict:
        """A real robot's recording beside the last analysis: a CSV (a time column and measured quantities), a rosbag2 (.mcap,
        .db3; columns named topic.field, "/odom.pose.x") or a board's serial log (.log). For each column {column: channel}, the
        bias, RMS and largest error, correlation and lag, judged by its tolerance (RMS); out also writes report.html."""
        params: Dict[str, Any] = {"path": path, "channels": dict(channels), "time_column": time_column, "offset_s": offset_s, "max_lag_s": max_lag_s}
        if format:
            params["format"] = format
        if topics:
            params["topics"] = list(topics)
        if tolerance:
            params["tolerance"] = dict(tolerance)
        if out:
            params["out"] = out
        return self.call("analysis.compare", **params)

    def report(self, *kinds: str) -> dict:
        """The render's reports of the last analysis (motion, joints, contacts, fatigue, spectrum, energy, power; all without kinds)."""
        return self.call("analysis.report", **({"kinds": list(kinds)} if kinds else {}))

    def export_urdf(self, path: Optional[str] = None, object: Optional[str] = None, name: Optional[str] = None,
                    root_link: Optional[str] = None, package: Optional[str] = None) -> dict:
        """Writes a robot of the world as a ROS robot description: the parts joined to ``object`` (without it, to what stands
        on the ground) with their shapes, masses, inertias and joints. With a ``path`` the .urdf and its meshes/ are written
        (named in the ROS ``package`` when given); without one the text comes back under ``urdf``, its shapes simplified."""
        given = {"path": path, "object": object, "name": name, "root_link": root_link, "package": package}
        return self.call("world.export_urdf", **{k: v for k, v in given.items() if v is not None})

    def export(self, path: str, language: str = "en", video: Any = None, experiment: bool = True) -> dict:
        """Writes the last analysis as an HTML page (charts, reports, events) or, for a .json path, as JSON for CI.

        ``video`` (True, or {from, to, fps, speed, width, height, object, overlay}) puts the replay in the page as a moving
        picture (beside a .json, as a .gif); the session's last :meth:`experiment` goes in with its verdict unless
        ``experiment`` is False."""
        params: Dict[str, Any] = {"path": path, "language": language, "experiment": experiment}
        if video is not None:
            params["video"] = video
        return self.call("analysis.export", **params)

    def video(self, path: str, **options: Any) -> dict:
        """The last analysis' replay as an animated GIF (from, to, fps, speed, width, height, fov_deg, eye, target or object,
        overlay): one view holds the whole of what moved unless it follows an object. ``closeups=True`` (or {most, slow, zoom,
        codes}) goes in to the breaks and blows and slows down there; ``cameras=[{"name": "side", "view": "left"}, …]`` films the
        same run by several cameras, a file each. Returns {path, frames, bytes}, with closeups the ``moments`` and with cameras
        the ``films``."""
        return self.call("analysis.video", path=path, **options)

    def trust(self, *results: str) -> dict:
        """Each result of the last analysis by itself: {classes, results: [{result, class, why, method, uncertainty, validated,
        enable}]}; ``results`` names those wanted (motion, loads, stress, temperature, circuit …), none means all."""
        return self.call("analysis.trust", **({"results": list(results)} if results else {}))

    def validation(self, subject: Optional[str] = None, search: Optional[str] = None) -> list:
        """What the engine's methods were checked against, the validation page's rows: [{id, quantity, theory, simulation,
        relative, deviation_pct}]."""
        return self.call("validation.list", **{k: v for k, v in (("subject", subject), ("search", search)) if v})

    def moments(self, most: int = 10, **options: Any) -> list:
        """The last analysis' breaks, partings and blows, the hardest first: [{time, kind, object, message, point, speed_m_s,
        energy_j}]; ``codes`` takes other events instead."""
        return self.call("analysis.moments", most=most, **options)

    def experiment(self, spec: Optional[dict] = None, file: Optional[str] = None, out: Optional[str] = None) -> dict:
        """Runs a designed experiment on the loaded world (or the spec's world_file): every combination of its factors with
        its seeded repeats, each metric reduced and judged by its criterion. ``spec`` as :class:`robotwin.experiment.Experiment`
        writes it ({name, duration, sample_interval, repeats, factors, metrics}); ``out`` also writes runs.csv, summary.csv,
        report.md and experiment.json there. Returns {passed, runs_accepted, combinations, runs}."""
        params: Dict[str, Any] = {}
        if spec is not None:
            params["spec"] = spec
        if file:
            params["file"] = file
        if out:
            params["out"] = out
        return self.call("experiment.run", **params)

    def optimize(self, spec: Optional[dict] = None, file: Optional[str] = None, out: Optional[str] = None) -> dict:
        """Finds the best design values by an objective within bounds and the metrics' criteria (CMA-ES), every trial run as
        an experiment's run. ``spec``: {name, duration, sample_interval, repeats, metrics, variables: [{target, min, max,
        integer, start}], objective: {metric, goal: min | max | target, target} or objectives, budget, method}; ``out``
        also writes trials.csv, optimize.json and report.md there. Returns {best, history, pareto, trials}."""
        params: Dict[str, Any] = {}
        if spec is not None:
            params["spec"] = spec
        if file:
            params["file"] = file
        if out:
            params["out"] = out
        return self.call("experiment.optimize", **params)

    def frame(self, time: float, overlay: Optional[str] = None, **view: Any) -> dict:
        """A picture of the last analysis' replay at that second (eye, target or object, width, height, fov_deg, output);
        overlay paints the bodies by stress, fatigue, temperature or speed (the scale and each body's value come with it)."""
        params: Dict[str, Any] = dict(view, time=time)
        if overlay:
            params["overlay"] = overlay
        return self.call("analysis.frame", **params)

    def thermal(self, obj: Optional[str] = None, time: Optional[float] = None) -> Any:
        """The heated parts (grid, sources, history), or one part's temperature grid at a time (°C)."""
        params: Dict[str, Any] = {}
        if obj:
            params["object"] = obj
        if time is not None:
            params["time"] = time
        return self.call("analysis.thermal", **params)

    def stress_field(self, obj: str, time: float) -> dict:
        """A solved part's nodes, surface, von Mises stress, displacement and fatigue damage at every node."""
        return self.call("analysis.stress_field", object=obj, time=time)

    def modal(self) -> List[dict]:
        """Every solved part's natural frequencies (Hz)."""
        return self.call("analysis.modal")

    def flow(self, time: Optional[float] = None) -> Any:
        """The air flow's frames (forces, coefficients), or one frame's slice fields and streamlines."""
        return self.call("analysis.flow", **({} if time is None else {"time": time}))

    def analysis_events(self, **filters: Any) -> List[dict]:
        """The analysis' events (from, to, kind, code, max)."""
        return self.call("analysis.events", **filters)

    def temperatures(self) -> List[dict]:
        """Every object's temperature (°C): [{id, name, temperature_c}]."""
        return self.call("thermal.list")

    def liquids(self) -> List[dict]:
        """Every liquid: temperature, boiling point, boiled, evaporated and condensed mass, the vapour leaving it."""
        return self.call("liquid.list")

    def vapour(self, max: int = 200) -> dict:
        """The steam above the liquids: totals and its densest parcels (position, size, densities, opacity, temperature)."""
        return self.call("vapour.get", max=max)

    def plcs(self) -> List[dict]:
        """The world's PLCs: [{id, name, running, fault}]."""
        return self.call("plc.list")

    def plc(self, object_id: str) -> dict:
        """A PLC now: running or why not, scans, its 8 inputs and 8 outputs, every variable by name, a sequence's step."""
        return self.call("plc.get", id=object_id)

    def plc_set(self, object_id: str, name: str, value: Any) -> dict:
        """Writes a PLC variable as an operator panel does (it holds until the program changes it); returns plc()."""
        return self.call("plc.set", id=object_id, name=name, value=value)

    def plc_program(self, object_id: str) -> dict:
        """A PLC's program: its language, its text, rungs or networks, its variable table and what does not build."""
        return self.call("plc.program", id=object_id)

    def plc_load(self, object_id: str, **program: Any) -> dict:
        """Loads a program into the running PLC (text=, or rungs= or networks=, variables=, dry_run=True to try it only);
        what is not given stays. One that does not build raises, and nothing changes."""
        return self.call("plc.load", id=object_id, **program)

    def plc_restart(self, object_id: str) -> dict:
        """Clears a PLC's fault and starts its program cold; returns plc()."""
        return self.call("plc.restart", id=object_id)

    def plc_blocks(self) -> dict:
        """What a block diagram's networks and a ladder's rungs are made of: every kind with its pins."""
        return self.call("plc.blocks")

    def panel(self) -> dict:
        """The world's operator panel: its size, screens, widgets with their variables' values now, and problems (a variable
        or PLC that does not answer). edit() changes it with the ops panel, screen, widget and alarm; plc_set() presses."""
        return self.call("panel.get")

    def alarms(self, history: int = 0) -> dict:
        """The panel's alarms, checked after every scan of their PLC: {active, unacknowledged, alarms: [{index, text, active,
        acknowledged, count, raised_s, …}]}; history: that many of the latest occurrences too, newest first."""
        return self.call("alarm.list", **({"history": history} if history else {}))

    def acknowledge(self, alarm: Union[int, str, None] = None) -> dict:
        """The operator has seen an alarm (its number or text; every one when none is named); returns alarms()."""
        return self.call("alarm.acknowledge", **({} if alarm is None else {"alarm": alarm}))

    # ------------------------------------------------------------------ sensors

    def sensors(self) -> List[dict]:
        return self.call("sensor.list")

    def read_sensor(self, name: str) -> dict:
        return self.call("sensor.read", name=name)

    def read_sensors(self, names: Optional[Iterable[str]] = None) -> Dict[str, dict]:
        return self.call("sensor.read", names=list(names) if names else None)

    def add_sensor(self, type: str, name: Optional[str] = None, object: Optional[str] = None,
                   offset: Optional[Sequence[float]] = None, rpy_deg: Optional[Sequence[float]] = None, **params: Any) -> dict:
        """Attaches a virtual sensor: imu, gps, odometry, lidar, range, camera, depth, contact, line."""
        return self.call("sensor.add", type=type, name=name, object=object, offset=_list(offset), rpy_deg=_list(rpy_deg), **params)

    def remove_sensor(self, name: str) -> bool:
        return self.call("sensor.remove", name=name)

    def camera(self, name: str):
        """Reads a camera/depth sensor and decodes it (numpy array if numpy is installed, else nested lists)."""
        return decode_image(self.read_sensor(name))

    # ------------------------------------------------------------------ actuators

    def actuators(self) -> List[dict]:
        return self.call("actuator.list")

    def set_actuator(self, name: str, mode: str, value: Optional[float] = None, **kw: Any) -> dict:
        """mode: voltage | duty | speed | torque | angle | release (see docs/API.md)."""
        return self.call("actuator.set", name=name, mode=mode, value=value, **kw)

    def release(self, name: Optional[str] = None) -> bool:
        return self.call("actuator.release", name=name)

    def gamepads(self) -> List[dict]:
        """The world's wireless controllers."""
        return self.call("gamepad.list")

    def gamepad(self, id: Optional[str] = None) -> dict:
        """A controller's report now and what its board shows on it (lightbar, player lights, rumble)."""
        return self.call("gamepad.get", id=id)

    def set_gamepad(self, id: Optional[str] = None, **report: Any) -> dict:
        """Holds a controller until the next call: throttle, brake (0 … 1), left, right ([x, y], −1 … 1), buttons,
        release, power, pairing (see docs/API.md)."""
        return self.call("gamepad.set", id=id, **report)

    def ir_remotes(self) -> dict:
        """The world's infrared remotes and receivers, and the remote's keys with their NEC commands."""
        return self.call("ir.list")

    def press_ir(self, key: Optional[str] = None, id: Optional[str] = None, command: Optional[int] = None) -> dict:
        """Presses an infrared remote's key ("play", "vol+", "5" …) or sends a NEC command; tells which receivers see it."""
        return self.call("ir.send", id=id, key=key, command=command)

    def radios(self) -> dict:
        """The world's radios with their state, the links that are up and the servers behind the router (see docs/API.md)."""
        return self.call("radio.list")

    def pin_write(self, pin: str, mode: str, board: Optional[str] = None, **kw: Any) -> dict:
        """mode: high | low | input | pullup | pwm (duty, frequency) | servo (angle) | release."""
        return self.call("pin.write", pin=pin, mode=mode, board=board, **kw)

    def displays(self, display: Optional[str] = None, rows: bool = False) -> list:
        """What the run's displays show: size, light, a character display's text and, with rows, the dots."""
        return self.call("display.read", display=display, rows=rows)["displays"]

    def pin_read(self, pin: str, board: Optional[str] = None) -> dict:
        return self.call("pin.read", pin=pin, board=board)

    def servo_write(self, pin: str, angle: float, board: Optional[str] = None) -> dict:
        return self.pin_write(pin, "servo", board=board, angle=angle)

    def drive(self, v: float, w: float = 0.0, **kw: Any) -> dict:
        """Differential drive: forward speed v (m/s), turn rate w (rad/s, + = left / CCW)."""
        return self.call("drive.differential", v=v, w=w, **kw)

    def stop(self) -> bool:
        return self.call("drive.stop")

    # ------------------------------------------------------------------ flight (UAV)

    def arm(self, armed: bool = True) -> dict:
        return self.call("flight.arm", armed=armed)

    def flight(self, **setpoints: Any) -> dict:
        """throttle (0..1), roll/pitch/yaw (−1..1), mode ('angle'|'altitude'), target_altitude (m), armed."""
        return self.call("flight.set", **setpoints)

    def flight_status(self) -> dict:
        return self.call("flight.status")

    def motors(self, duties: Sequence[float]) -> dict:
        return self.call("flight.motors", duty=list(duties))

    # ------------------------------------------------------------------ serial / firmware / circuit

    def serial_read(self, board: Optional[str] = None, clear: bool = True) -> Dict[str, str]:
        return self.call("serial.read", board=board, clear=clear)

    def serial_write(self, text: str, board: Optional[str] = None) -> bool:
        return self.call("serial.write", text=text, board=board)

    def set_firmware(self, board: Optional[str] = None, hex: Optional[str] = None, path: Optional[str] = None) -> dict:
        """A board's program, loaded at the next reset: Intel HEX for an AVR board, an ESP-IDF project's .elf or its folder
        (path) for an ESP32; neither clears it."""
        return self.call("firmware.set", board=board, hex=hex, path=path)

    def build_firmware(self, source: Optional[str] = None, path: Optional[str] = None, board: Optional[str] = None,
                       fqbn: Optional[str] = None, apply: bool = True) -> dict:
        """Builds a board's sketch and loads it (the run starts again): {ok, diagnostics: [{file, line, column, severity,
        message}], flash_bytes, ram_bytes, applied}. A build that fails comes back with its messages, not as an error."""
        params: Dict[str, Any] = {"apply": apply}
        for key, value in (("source", source), ("path", path), ("board", board), ("fqbn", fqbn)):
            if value is not None:
                params[key] = value
        return self.call("firmware.build", **params)

    def enable_firmware(self, enabled: bool) -> dict:
        return self.call("firmware.enable", enabled=enabled)

    def voltage(self, node: str) -> Optional[float]:
        return self.call("circuit.voltage", node=node)

    def part(self, ref: str) -> dict:
        return self.call("circuit.part", ref=ref)

    def repair(self, ref: Optional[str] = None) -> List[str]:
        """Puts new parts in for the damaged ones of the run (or for the one named); the ids of those replaced.

        >>> sim.repair()
        ['R1', 'K1']
        """
        return self.call("circuit.repair", **({} if ref is None else {"ref": ref}))["repaired"]

    def diagnose(self, of: Optional[str] = None, severity: str = "info", ref: Optional[str] = None) -> dict:
        """What is wrong with the circuit, why it matters and what to do; of "run" (what its parts bore) or "draft" (the drawing).

        >>> for f in sim.diagnose(severity="error")["findings"]: print(f["code"], f["parts"], f["title"])
        LED_NO_RESISTOR ['D1'] D1: no current-limiting resistor
        """
        return self.call("circuit.diagnose", severity=severity, **{k: v for k, v in (("of", of), ("ref", ref)) if v is not None})

    def circuit_energy(self, ref: Optional[str] = None, reset: bool = False) -> dict:
        """Where the circuit's energy went since the run began or the last reset (J), the parts that used most first.

        >>> e = sim.circuit_energy()
        >>> for p in e["parts"][:3]: print(p["ref"], p["heat_j"], p["work_j"], p.get("left_hours"))
        """
        return self.call("circuit.energy", reset=reset, **({} if ref is None else {"ref": ref}))

    def circuit_supplies(self, ref: Optional[str] = None) -> List[dict]:
        """What each part with a supply range in its data sheet was fed, in the order they came up (V, s).

        >>> for w in sim.circuit_supplies(): print(w["ref"], w["state"], w["now_v"], w["dips"])
        """
        return self.call("circuit.supplies", **({} if ref is None else {"ref": ref}))["supplies"]

    def signals(self, prefix: str = "", max: Optional[int] = None) -> Dict[str, float]:
        return self.call("circuit.signals", prefix=prefix, **({} if max is None else {"max": max}))

    # ---------------------------------------------------------------- a circuit built through the API [d12-6]

    def new_circuit(self, title: Optional[str] = None) -> dict:
        """Starts an empty circuit draft; circuit_edit() builds it, run_circuit() runs it, save_circuit() saves it."""
        return self.call("circuit.new", **({"title": title} if title else {}))

    def open_circuit(self, path: Optional[str] = None) -> dict:
        """Opens a .rwproj or a KiCad schematic (.kicad_sch) as the draft, or (no path) the circuit loaded now."""
        return self.call("circuit.open", **({"path": path} if path else {}))

    def circuit_edit(self, ops: List[dict]) -> dict:
        """Edits the draft (add_part, set, remove, connect, net, disconnect, sheet, sheet_pin, firmware …), all or none; returns its netlist.

        >>> sim.new_circuit("LED")
        >>> sim.circuit_edit([{"op": "add_part", "part": "battery", "params": {"cells": 6}},
        ...                   {"op": "add_part", "part": "resistor", "params": {"resistance": "470"}},
        ...                   {"op": "add_part", "part": "led5-red"},
        ...                   {"op": "connect", "a": "BT1.+", "b": "R1.A"}, {"op": "connect", "a": "R1.B", "b": "D1.A"},
        ...                   {"op": "net", "pins": ["D1.K", "BT1.-"], "name": "GND"}])
        """
        return self.call("circuit.edit", ops=list(ops))

    def circuit_netlist(self) -> dict:
        """The draft: its parts and the net of each pin, its nets, the pins on none, the electrical-rule check."""
        return self.call("circuit.netlist")

    def run_circuit(self, **params: Any) -> dict:
        """Loads the draft as the simulation (seed, firmware, ambient …); then step(), voltage(), part() as with any load."""
        return self.call("circuit.run", **params)

    def save_circuit(self, path: str) -> str:
        """Saves the draft as a .rwproj the app opens."""
        return self.call("circuit.save", path=path)

    def project_diff(self, a: str, b: str) -> dict:
        """What changed between two versions of a project (.rwproj) or a world (.rwworld), in the project's words:
        {same, changes: [{kind, subject, detail}]} (a part added or renamed, a value, the pins a net gained or lost …)."""
        return self.call("project.diff", a=a, b=b)

    def shutdown(self) -> None:
        try:
            self.call("shutdown")
        except (ConnectionError, OSError):
            pass


def _list(v):
    return None if v is None else [float(x) for x in v]


def decode_image(reading: dict):
    """Decodes a camera reading: RGB → H×W×3 uint8, depth → H×W float32, a mask (mono16: class or instance ids) → H×W
    uint16, a point cloud (xyz32) → N×3 float32 in the world frame (numpy if available, lists otherwise)."""
    w, h, enc = reading["width"], reading["height"], reading["encoding"]
    raw = base64.b64decode(reading["data"])
    try:
        import numpy as np  # optional
        if enc == "rgb8":
            return np.frombuffer(raw, dtype=np.uint8).reshape(h, w, 3)
        if enc == "mono16":
            return np.frombuffer(raw, dtype="<u2").reshape(h, w)
        if enc == "xyz32":
            return np.frombuffer(raw, dtype="<f4").reshape(-1, 3)
        return np.frombuffer(raw, dtype="<f4").reshape(h, w)
    except ImportError:
        if enc == "rgb8":
            return [[tuple(raw[(r * w + c) * 3:(r * w + c) * 3 + 3]) for c in range(w)] for r in range(h)]
        if enc == "mono16":
            ids = struct.unpack("<%dH" % (w * h), raw)
            return [list(ids[r * w:(r + 1) * w]) for r in range(h)]
        if enc == "xyz32":
            floats = struct.unpack("<%df" % (len(raw) // 4), raw)
            return [list(floats[i:i + 3]) for i in range(0, len(floats), 3)]
        floats = struct.unpack("<%df" % (w * h), raw)
        return [list(floats[r * w:(r + 1) * w]) for r in range(h)]


def mask_ids(reading: dict) -> List[int]:
    """A mask reading's ids row by row from the top-left (mono16), without numpy."""
    raw = base64.b64decode(reading["data"])
    return list(struct.unpack("<%dH" % (len(raw) // 2), raw))


def save_mask_png(reading: dict, path: str) -> None:
    """Writes a mask reading (mono16 class or instance ids) as a 16-bit greyscale PNG: each pixel's value is its id."""
    import zlib
    w, h = reading["width"], reading["height"]
    raw = base64.b64decode(reading["data"])
    rows = []
    for r in range(h):
        row = raw[r * w * 2:(r + 1) * w * 2]
        rows.append(b"\x00" + b"".join(row[i + 1:i + 2] + row[i:i + 1] for i in range(0, len(row), 2)))   # PNG is big-endian

    def chunk(kind: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 16, 0, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(b"".join(rows), 6)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def lidar_points(reading: dict) -> List[Tuple[float, float, float]]:
    """A LiDAR reading's hits as points in the sensor's frame (x ahead, y left, z up; metres): every layer's beams at their
    bearing and elevation, the beams that hit nothing (or too near) left out."""
    layers = max(1, int(reading.get("layers") or 1))
    ranges = reading["ranges"]
    n = len(ranges) // layers
    a0, inc = float(reading["angle_min"]), float(reading["angle_increment"])
    vfov = float(reading.get("vfov") or 0.0)
    low = reading.get("elevation_min")   # a scanner's layers need not lie evenly about its horizon
    low = -vfov / 2 if low is None else float(low)
    points = []
    for layer in range(layers):
        el = low + vfov * layer / (layers - 1) if layers > 1 else 0.0
        ce, se = math.cos(el), math.sin(el)
        for i in range(n):
            r = ranges[layer * n + i]
            if r is None or not math.isfinite(r):
                continue
            a = a0 + i * inc
            points.append((r * ce * math.cos(a), r * ce * math.sin(a), r * se))
    return points


def cloud_points(cloud: Any) -> List[Tuple[float, float, float]]:
    """Points from a point cloud reading (xyz32, as ``render.frame output=points`` and the pointcloud camera give), a LiDAR
    reading (:func:`lidar_points`) or a list of (x, y, z)."""
    if isinstance(cloud, dict) and "ranges" in cloud:
        return lidar_points(cloud)
    if isinstance(cloud, dict):
        raw = base64.b64decode(cloud["data"])
        n = len(raw) // 12
        xyz = struct.unpack("<%df" % (n * 3), raw)
        return [tuple(xyz[i * 3:i * 3 + 3]) for i in range(n)]
    return [tuple(float(v) for v in p[:3]) for p in cloud]


def save_pcd(cloud: Any, path: str, binary: bool = False) -> int:
    """Writes a point cloud (a reading, a LiDAR scan or a list of points) as PCD v0.7, the Point Cloud Library's format
    (``binary`` for large clouds); returns the number of points."""
    points = cloud_points(cloud)
    head = ("# .PCD v0.7 - Point Cloud Data file format (RobotWin Studio, metres)\nVERSION 0.7\nFIELDS x y z\nSIZE 4 4 4\n"
            "TYPE F F F\nCOUNT 1 1 1\nWIDTH %d\nHEIGHT 1\nVIEWPOINT 0 0 0 1 0 0 0\nPOINTS %d\nDATA %s\n"
            % (len(points), len(points), "binary" if binary else "ascii"))
    with open(path, "wb") as f:
        f.write(head.encode("ascii"))
        if binary:
            f.write(b"".join(struct.pack("<3f", *p) for p in points))
        else:
            f.write("".join("%.6f %.6f %.6f\n" % p for p in points).encode("ascii"))
    return len(points)


def save_ply(reading: Any, path: str) -> None:
    """Writes a point cloud (a reading in xyz32, metres in the world frame; a LiDAR scan; a list of points) as an ASCII PLY file."""
    pts = cloud_points(reading)
    with open(path, "w", encoding="ascii") as f:
        f.write("ply\nformat ascii 1.0\ncomment RobotWin Studio point cloud, metres\nelement vertex %d\n"
                "property float x\nproperty float y\nproperty float z\nend_header\n" % len(pts))
        for p in pts:
            f.write("%.6f %.6f %.6f\n" % p)


def save_ppm(reading: dict, path: str) -> None:
    """Writes an RGB camera reading as a binary PPM (viewable everywhere, no dependencies)."""
    raw = base64.b64decode(reading["data"])
    with open(path, "wb") as f:
        f.write(b"P6\n%d %d\n255\n" % (reading["width"], reading["height"]))
        f.write(raw)


def png_bytes(width: int, height: int, rgb: bytes, scale: int = 1) -> bytes:
    """An RGB picture (``width``×``height``, 3 bytes a pixel, rows top down) as PNG, using only zlib."""
    import zlib
    rows = []
    for r in range(height):
        row = rgb[r * width * 3:(r + 1) * width * 3]
        if scale > 1:
            row = b"".join(row[i:i + 3] * scale for i in range(0, len(row), 3))
        rows.extend([b"\x00" + row] * scale)

    def chunk(kind: bytes, data: bytes) -> bytes:
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width * scale, height * scale, 8, 2, 0, 0, 0))
    return png + chunk(b"IDAT", zlib.compress(b"".join(rows), 6)) + chunk(b"IEND", b"")


def save_png(reading: dict, path: str, scale: int = 1) -> None:
    """Writes an RGB camera reading as PNG using only zlib (``scale`` enlarges pixels for viewing)."""
    with open(path, "wb") as f:
        f.write(png_bytes(reading["width"], reading["height"], base64.b64decode(reading["data"]), scale))


# ====================================================================== server processes

def _repo_root() -> Path:
    return Path(__file__).resolve().parents[2]


def find_server() -> List[str]:
    """Command that starts a headless server.

    Order: $ROBOTWIN_SERVER (an .exe, a native binary or a .dll run with ``dotnet``), the repository's
    build output (builds/RobotWin.Headless/{Release,Debug}/net10.0), then ``RobotWin.Headless`` on PATH.
    """
    env = os.environ.get("ROBOTWIN_SERVER")
    candidates: List[Path] = [Path(env)] if env else []
    root = _repo_root() / "builds" / "RobotWin.Headless"
    for config in ("Release", "Debug"):
        base = root / config / "net10.0"
        candidates += [base / "RobotWin.Headless.exe", base / "RobotWin.Headless", base / "RobotWin.Headless.dll"]
    for c in candidates:
        if c.is_file():
            if c.suffix.lower() == ".dll":
                return [shutil.which("dotnet") or "dotnet", str(c)]
            return [str(c)]
    on_path = shutil.which("RobotWin.Headless")
    if on_path:
        return [on_path]
    raise FileNotFoundError(
        "RobotWin.Headless not found. Build it: dotnet build tools/RobotWin.Headless -c Release, "
        "or set ROBOTWIN_SERVER to its path.")


class Server:
    """A headless RobotWin process listening on a free local port (stopped on close / exit)."""

    def __init__(self, args: Sequence[str] = (), port: int = 0, startup_timeout: float = 60.0,
                 command: Optional[List[str]] = None, quiet: bool = True):
        cmd = list(command or find_server()) + ["--api", str(port), "--parent-pid", str(os.getpid())] + list(args)
        flags = subprocess.CREATE_NO_WINDOW if sys.platform == "win32" else 0
        self.process = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE if quiet else None,
                                        stdin=subprocess.DEVNULL, creationflags=flags)
        self.port = -1
        self.token: Optional[str] = None
        deadline = time.monotonic() + startup_timeout
        lines = []
        while time.monotonic() < deadline:
            line = self.process.stdout.readline()
            if not line:
                break
            text = line.decode("utf-8", "replace").strip()
            lines.append(text)
            if text.startswith("ROBOTWIN_API_READY"):
                fields = dict(f.split("=", 1) for f in text.split()[1:] if "=" in f)
                self.port = int(fields["port"])
                self.token = fields.get("token")  # the server's token for hello (made per run unless --no-token)
                break
        if self.port < 0:
            err = b""
            if self.process.poll() is not None and self.process.stderr is not None:
                err = self.process.stderr.read() or b""
            self.close()
            raise RuntimeError("RobotWin server did not start: " + " | ".join(lines) + err.decode("utf-8", "replace"))
        # Keep draining stdout so the server never blocks on a full pipe.
        threading.Thread(target=self._drain, daemon=True).start()

    def _drain(self) -> None:
        try:
            for _ in iter(self.process.stdout.readline, b""):
                pass
        except (OSError, ValueError):
            pass

    def client(self, **kw: Any) -> RobotWinClient:
        kw.setdefault("token", self.token)
        return RobotWinClient(port=self.port, **kw)

    def close(self) -> None:
        if self.process.poll() is None:
            try:
                with RobotWinClient(port=self.port, token=self.token, connect_timeout=1.0, timeout=5.0) as c:
                    c.shutdown()
                self.process.wait(timeout=5)
            except (OSError, ConnectionError, subprocess.TimeoutExpired, RobotWinError, ValueError):
                self.process.kill()
        for stream in (self.process.stdout, self.process.stderr):
            try:
                if stream is not None:
                    stream.close()
            except OSError:
                pass

    def __enter__(self) -> "Server":
        return self

    def __exit__(self, *exc) -> None:
        self.close()

    def __del__(self):
        try:
            if self.process.poll() is None:
                self.process.kill()
        except Exception:
            pass


def launch(world: Optional[str] = None, example: Optional[str] = None, seed: int = 0,
           firmware: bool = True, extra_args: Sequence[str] = (), scripts: bool = False, **kw: Any) -> Server:
    """Starts a headless server (optionally preloading a world/project/example). ``scripts`` lets the worlds' C# scripts
    run, in a process of their own that cannot write your files but can read them: for worlds you trust so far."""
    args: List[str] = ["--seed", str(seed)]
    if world:
        p = str(Path(world).resolve())
        args += ["--project" if not p.lower().endswith(".rwworld") else "--world", p]
    if example:
        args += ["--example", example]
    if not firmware:
        args.append("--no-firmware")
    if scripts:
        args.append("--scripts")
    return Server(list(args) + list(extra_args), **kw)
