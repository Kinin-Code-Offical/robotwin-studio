"""MCP server: RobotWin Studio as an engineering tool for AI assistants (Model Context Protocol over stdio).

    python -m robotwin.mcp [--example NAME | --world FILE] [--seed N] [--no-firmware] [--server PATH]
    python -m robotwin.mcp --connect HOST:PORT [--token T]          (a running app or headless server)
    python -m robotwin.mcp --http [HOST:]PORT [--http-token T]      (remote: streamable HTTP at /mcp)

An MCP client starts it as a command, for example in its configuration:

    {"mcpServers": {"robotwin": {"command": "python", "args": ["-m", "robotwin.mcp", "--example", "factory-cell"]}}}

The headless simulator starts on the first tool call and stops when the client goes away. The tools load a world,
step it, read its sensors (a camera's frame comes back as a picture), set its actuators and read its events; the
"call" tool reaches every method of the automation API (docs/API.md). Standard library only.

Türkçe: RobotWin Studio'yu AI asistanlarına bir mühendislik aracı olarak sunan MCP sunucusu (stdio üzerinden).
"""

from __future__ import annotations

import argparse
import base64
import hmac
import json
import math
import os
import secrets
import struct
import sys
import tempfile
import threading
import urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import Any, Callable, Dict, List, Optional, Sequence, Tuple

from .client import RobotWinClient, RobotWinError, launch, png_bytes

__all__ = ["McpServer", "TOOLS", "main", "http_server"]

PROTOCOLS = ("2025-06-18", "2025-03-26", "2024-11-05")   # newest first; an older client gets its own
SERVER_INFO = {"name": "robotwin", "title": "RobotWin Studio", "version": "1.0.0"}
INSTRUCTIONS = (
    "RobotWin Studio simulates robots, circuits, firmware and machines with real physics. The tools are grouped by domain: "
    "project_, circuit_, pcb_, model_ (parts), assembly_, world_, geometry_, firmware_, sim_, checkpoint_, sensor_, analysis_, "
    "render_, validation_, optimization_, diagnosis_, experiment_ and report_. Load a world first (world_load; ready-made "
    "worlds by name such as car, factory-cell, servo-arm, hydraulic-press, sarkac), read it with world_describe, advance time "
    "with sim_step or sim_run_until, read sensors with sensor_read (sensor_record: on one clock with the ground truth), act "
    "with sim_actuator and watch faults with sim_events and sim_status. analysis_investigate answers a question about a world "
    "in one call (a recorded run, what happened, how far it can be trusted, a summary); experiment_run runs a designed "
    "experiment, diagnosis_experiment says why one failed, experiment_compare sets two side by side; optimization_run searches "
    "the best design values. checkpoint_save and checkpoint_restore branch a run. A result too large to send comes back as a "
    "file and a link with its outline. api_call reaches every other API method (methods lists them). Objects are named O1, "
    "O2 …; times are simulated seconds, lengths metres, angles radians unless a name says _deg. The names before 0.13 "
    "(load_world, step, run_experiment …) still answer.")


# ---------------------------------------------------------------------- resources and prompts [ai]

def _repo_file(*parts: str) -> Optional[str]:
    """A file of the repository this package sits in (a source checkout), or None (an installed package)."""
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", *parts)
    return path if os.path.isfile(path) else None


def _methods_text(sim) -> str:
    listed = sim.call("methods") or {}
    lines = ["RobotWin automation API: every method and its parameters (JSON-RPC 2.0; call them with the call tool).", ""]
    lines += ["%s  %s" % (name, help_) for name, help_ in sorted(listed.items())] if isinstance(listed, dict) else [str(listed)]
    return "\n".join(lines)


# (uri, name, title, description, MIME type, the file's parts in the repository or None for the live list)
RESOURCES = [
    ("robotwin://api/methods", "api-methods", "API methods", "Every method of the running simulator's API with its parameters.", "text/plain", None),
    ("robotwin://api/schema", "api-schema", "Observation and action schema", "The versioned JSON Schema of the sensors' readings, the observations, the actions, the events and a step's answer.", "application/schema+json", None),
    ("robotwin://docs/ai-agents", "ai-agents", "AI agents (guide)", "How an agent drives RobotWin: the tools beside the API, a whole experiment, good habits.", "text/markdown", ("docs", "en", "guide", "15-ai-agents.md")),
    ("robotwin://docs/api", "api-reference", "Automation API reference", "Every JSON-RPC method, its parameters and results.", "text/markdown", ("docs", "API.md")),
    ("robotwin://docs/experiments", "experiments", "Experiments (guide)", "Factors, seeded repeats, metrics and their reductions, criteria, theory, reports.", "text/markdown", ("docs", "en", "guide", "13-experiments.md")),
    ("robotwin://examples/paper_drop.py", "paper-drop-example", "The paper-drop example", "An experiment and its video report end to end without the app.", "text/x-python", ("python", "examples", "paper_drop.py")),
    ("robotwin://benchmarks", "benchmarks", "Benchmarks", "Worlds with expected results checked against theory.", "text/markdown", ("benchmarks", "README.md")),
]

PROMPTS = {
    "experiment": {
        "title": "Answer a question with an experiment",
        "description": "Load a world, design and run an experiment judged by criteria and theory, record a run and write a report with its video.",
        "arguments": [{"name": "world", "description": "A ready-made world by name (car, sarkac, kagit-dusurme …) or a file", "required": True},
                      {"name": "question", "description": "What to find out", "required": True}],
        "text": ("Use RobotWin to answer this question: {question}\n\n"
                 "1. Load the world {world} with world_load (a fixed seed) and look at it with world_describe.\n"
                 "2. Design an experiment for experiment_run: the factors to vary, repeats, and metrics read from the objects "
                 "(x, y, z, speed, tilt, temperature, a machine's quantity) reduced to one number (final, max, mean, time <= level, "
                 "period). Put the range a run must meet in accept and, where a formula gives one, the value in theory.\n"
                 "3. Run it and read the verdict, each combination's mean and confidence interval and each metric's difference from theory.\n"
                 "4. Record one run with analysis_run (accuracy fast steps as the experiment does) and write the report with "
                 "report_export (path .html, video true): the verdict, every run, the replay and the charts in one page.\n"
                 "5. Answer the question with the numbers, say how sure they are, and give the report's path."),
    },
    "diagnose": {
        "title": "Diagnose a problem",
        "description": "Reproduce a problem in a world, find its cause from events, sensors and the solvers' load, and test a fix from a saved state.",
        "arguments": [{"name": "world", "description": "The world by name or file", "required": True},
                      {"name": "symptom", "description": "What goes wrong", "required": True}],
        "text": ("In RobotWin, find out why this happens: {symptom}\n\n"
                 "1. Load the world {world} with world_load (a fixed seed) and read it with world_describe.\n"
                 "2. checkpoint_save at the start. Step in short slices (sim_step) with observe on what the symptom concerns; read sim_events "
                 "after each (key on their code, not the wording) and sim_status for faults.\n"
                 "3. If the run is slow, sim_profile says which solver holds it back.\n"
                 "4. When the symptom shows, record the run (analysis_run), read analysis_summary first (each failure with what "
                 "came just before it) and look at it (analysis_plot, render_replay).\n"
                 "5. Test a fix: checkpoint_restore, change one thing (sim_actuator, or world_edit), step the same way, compare.\n"
                 "6. Report the cause with the evidence (events by code, values over time) and what changed it."),
    },
}


def _schema(properties: Dict[str, dict], required: Optional[List[str]] = None) -> dict:
    s: Dict[str, Any] = {"type": "object", "properties": properties, "additionalProperties": False}
    if required:
        s["required"] = required
    return s


def _pick(args: dict, *names: str) -> dict:
    return {k: args[k] for k in names if k in args and args[k] is not None}


def _parts(sim: Any, args: dict) -> dict:
    """The parts that match and how many there are: a list cut to fit an answer says so."""
    rows = sim.call("parts.list", **_pick(args, "query", "category"))
    return {"total": len(rows), "parts": rows[:args.get("max") or 100]}


class Tool:
    """A tool: its name, what it does, its input schema and how it runs. ``calls`` names the API methods it makes (in
    order), so every tool is one API method or a stated sequence of them; ``aliases`` are its names before 0.13."""

    def __init__(self, name: str, title: str, description: str, schema: dict, run: Callable[[Any, dict], Any],
                 read_only: bool = False, calls: Sequence[str] = (), aliases: Sequence[str] = ()):
        self.name, self.title, self.description, self.schema, self.run, self.read_only = name, title, description, schema, run, read_only
        self.calls, self.aliases = list(calls), list(aliases)

    def listing(self) -> dict:
        return {"name": self.name, "title": self.title, "description": self.description, "inputSchema": self.schema,
                "annotations": {"readOnlyHint": self.read_only, "openWorldHint": False}}


def _plot(sim, a: dict):
    """[d12-7] Channels of the last analysis as a chart picture, with the legend and the numbers in text beside it."""
    from .plot import chart_png, COLOUR_NAMES
    names = list(a["names"])[:8]
    params: Dict[str, Any] = {"names": names, "max": 600}
    params.update(_pick(a, "from", "to"))
    data = sim.call("analysis.channel", **params)
    time = data["time"]
    shared = bool(a.get("shared_y", len({c["unit"] for c in data["channels"]}) <= 1))
    png = chart_png([(time, c["values"]) for c in data["channels"]], width=int(a.get("width", 640)), height=int(a.get("height", 360)), shared_y=shared)
    lines = ["time %.4g … %.4g s; %s vertical scale" % (time[0] if time else 0, time[-1] if time else 0, "one shared" if shared else "each its own")]
    for n, c in enumerate(data["channels"]):
        lines.append("%s: %s (%s) [%s] min %s, max %s, mean %s, last %s" % (
            COLOUR_NAMES[n % len(COLOUR_NAMES)], c["label"], c["name"], c["unit"], c["min"], c["max"], c["mean"], c["last"]))
    return {"__mcp_content__": [{"type": "text", "text": "\n".join(lines)},
                                {"type": "image", "data": base64.b64encode(png).decode("ascii"), "mimeType": "image/png"}]}


def _step(sim, a: dict):
    dt = float(a.get("dt", 0.01))
    seconds = float(a.get("seconds", 0.1))
    if not (math.isfinite(dt) and dt > 0 and math.isfinite(seconds) and seconds >= 0):
        raise ValueError("seconds and dt must be finite, dt > 0")
    params: Dict[str, Any] = {"dt": dt, "steps": max(1, int(round(seconds / dt)))}
    params.update(_pick(a, "actions", "observe", "stop_on_failure"))
    return sim.call("sim.step", **params)


def _read_sensors(sim, a: dict):
    names = a.get("names")
    if names:
        return sim.call("sensor.read", names=list(names))
    return sim.call("sensor.read")


def _build_circuit(sim, a: dict):
    """[d12-6] A new draft (unless keep) and the edits on it, all or none; the draft's netlist and rule check back."""
    if not a.get("keep"):
        sim.call("circuit.new", **_pick(a, "title"))
    ops = list(a.get("ops") or [])
    if not ops:
        return sim.call("circuit.netlist")
    return sim.call("circuit.edit", ops=ops)


TOOLS: List[Tool] = [
    Tool("load_world", "Load a world",
         "Loads a world and returns its description (objects, boards, actuators, sensors). Give one of: example, the name "
         "of a ready-made world (car, factory-cell, servo-arm, z-axis, hydraulic-press, esp32-quad, su-bardagi, "
         "esnek-govdeler, buhar-kapak, sarkac …, or the vehicles line-follower, obstacle-avoider, quadcopter, or a ready circuit: led-button, rc-filter, arduino-blink …; the "
         "server's hello lists them all); or path, a .rwworld or .rwproj file. seed makes runs repeatable; firmware=false "
         "runs the boards without their programs.",
         _schema({"example": {"type": "string", "description": "A ready-made world's name, e.g. factory-cell"},
                  "path": {"type": "string", "description": "A .rwworld or .rwproj file"},
                  "seed": {"type": "integer", "description": "Random seed (default 0)"},
                  "firmware": {"type": "boolean", "description": "Run the boards' programs (default true)"},
                  "language": {"type": "string", "enum": ["en", "tr"], "description": "A ready example's names and programs (default en)"}}),
         lambda sim, a: sim.call("world.load", **_pick(a, "example", "path", "seed", "firmware", "language"))),
    Tool("list_parts", "List parts to add",
         "What can be added to a world with edit_world: the catalogue's ready parts and bare parts with their pins. query "
         "narrows by id, name or description (e.g. motor, battery, led, esp32, servo); category by the catalogue's category. "
         "Answers {total, parts}: the first max (100 unless asked) of the total that match.",
         _schema({"query": {"type": "string"}, "category": {"type": "string"}, "max": {"type": "integer", "minimum": 1, "maximum": 5000}}),
         _parts, read_only=True),
    Tool("edit_world", "Build or change the world",
         "Edits the loaded world, all of the edits or none, then starts it again from its beginning. Start from the empty "
         "workshop (load_world example=empty) to build one. Each op: add_part {part, name?, position? [x,y,z] m, rpy_deg?, "
         "fixed?, params?}; add_body {shape: box|plate|cylinder|sphere|wheel, size [x,y,z] m, material?, ...}; move {id, "
         "position?, rpy_deg?}; set {id, name?, fixed?, mass_g?, material?, size?, infill?, color?, layer?, params?}; remove {id}; "
         "connect {a: 'object:pin', b: 'object:pin', awg?, length?, color?, soldered_a?, soldered_b?}; cable {cable, ...} changes "
         "one; disconnect {cable}; layers {a, b, collide}; join {a, b, kind?: fixed|hinge|slider|character|configurable, axis?, anchor?} "
         "and joint {joint, ...} with lower, upper, break_force, motor {mode, target, max_force}, spring, bearing, follows; "
         "unjoin {joint}; couple; fit_belt {a, b}; air {wind_speed, wind_direction_deg, ...}; field; behavior {id, type, params}; script "
         "{name, source}. api_call method \"methods\" tells each op's fields. Returns the ids made and the world's description.",
         _schema({"ops": {"type": "array", "items": {"type": "object"}, "minItems": 1, "maxItems": 500}}, ["ops"]),
         lambda sim, a: sim.call("world.edit", ops=a["ops"])),
    Tool("describe_world", "Describe the world",
         "The loaded world: its objects with ids, boards, actuators (motors, servos, drivers), sensors and machines.",
         _schema({}), lambda sim, a: sim.call("world.describe"), read_only=True),
    Tool("step", "Advance time",
         "Advances the simulation by seconds (default 0.1) in steps of dt (default 0.01 s) and returns the time, the "
         "real-time factor and the observation. actions are applied first, e.g. "
         "[{\"actuator\": \"M1\", \"mode\": \"voltage\", \"value\": 5}]; observe lists what to return, e.g. "
         "[\"pose:O1\", \"sensor:imu\"]. stop_on_failure stops at the first fault.",
         _schema({"seconds": {"type": "number", "minimum": 0}, "dt": {"type": "number", "exclusiveMinimum": 0},
                  "actions": {"type": "array", "items": {"type": "object"}},
                  "observe": {"type": "array", "items": {"type": "string"}},
                  "stop_on_failure": {"type": "boolean"}}), _step),
    Tool("status", "Simulation status",
         "The simulated time, the real-time factor, whether a world is loaded and the run's faults (a part burnt, a "
         "cable broken, a PLC in STOP, a machine faulted, a joint broken, the solver stopped).",
         _schema({}), lambda sim, a: sim.call("sim.status"), read_only=True),
    Tool("reset", "Reset the world",
         "Restarts the loaded world from its start (optionally with another seed).",
         _schema({"seed": {"type": "integer"}}), lambda sim, a: sim.call("world.reset", **_pick(a, "seed"))),
    Tool("get_pose", "Object pose",
         "An object's position (m), orientation (quaternion x, y, z, w and roll-pitch-yaw) and velocities.",
         _schema({"id": {"type": "string", "description": "Object id such as O1"}}, ["id"]),
         lambda sim, a: sim.call("object.get_pose", id=a["id"]), read_only=True),
    Tool("read_sensors", "Read sensors",
         "Reads sensors by name (sensor names come from describe_world); without names, every sensor but the cameras. "
         "A camera's frame comes back as a picture, a depth camera's as a grey picture (near is light).",
         _schema({"names": {"type": "array", "items": {"type": "string"}}}), _read_sensors, read_only=True),
    Tool("render_view", "Look at the world",
         "A picture of the world now from any viewpoint: with nothing given the whole scene is framed; object looks at one "
         "object; eye and target ([x, y, z] m) place the camera. overlay \"temperature\" tints every part by its temperature, "
         "\"stress\" the flexible bodies by their stress against their yield (blue low, red at yield). output \"segmentation\" "
         "or \"instance\" gives each pixel's class or object (with the legend), \"points\" the point cloud's size, \"depth\" distances. "
         "hide leaves objects out, ghost draws them see-through, section {point, normal} cuts away the normal's side, background "
         "transparent gives a PNG with only the objects, crop [x, y, width, height] a region. A colour picture shows real "
         "materials, sun, sky, the world's lamps and reflections; style flat gives each body one colour. layers draws the physics over it and "
         "gives its numbers: forces (every force and moment on each part, in N and N·m), contacts, com (centres of mass), "
         "inertia, joints (angles, limits, loads), collision (the shapes contacts are found on).",
         _schema({"object": {"type": "string"}, "output": {"type": "string", "enum": ["rgb", "depth", "segmentation", "instance", "points", "normal", "material", "motion", "flow", "visibility", "wireframe", "field:temperature", "field:speed"]},
                  "eye": {"type": "array", "items": {"type": "number"}, "minItems": 3, "maxItems": 3},
                  "target": {"type": "array", "items": {"type": "number"}, "minItems": 3, "maxItems": 3},
                  "width": {"type": "integer", "minimum": 8, "maximum": 1280}, "height": {"type": "integer", "minimum": 8, "maximum": 960},
                  "overlay": {"type": "string", "enum": ["temperature", "stress"]}, "depth": {"type": "boolean"},
                  "view": {"type": "string", "enum": ["front", "back", "left", "right", "top", "iso"]},
                  "hide": {"type": "array", "items": {"type": "string"}}, "ghost": {"type": "array", "items": {"type": "string"}},
                  "background": {"type": "string", "enum": ["sky", "transparent"]},
                  "style": {"type": "string", "enum": ["real", "flat"]},
                  "layers": {"type": "array", "items": {"type": "string", "enum": ["collision", "contacts", "forces", "com", "inertia", "joints"]}},
                  "layer_objects": {"type": "array", "items": {"type": "string"}},
                  "crop": {"type": "array", "items": {"type": "integer", "minimum": 0}, "minItems": 4, "maxItems": 4},
                  "section": {"type": "object", "properties": {"point": {"type": "array", "items": {"type": "number"}, "minItems": 3, "maxItems": 3},
                                                               "normal": {"type": "array", "items": {"type": "number"}, "minItems": 3, "maxItems": 3}}}}),
         lambda sim, a: sim.call("render.frame", **_pick(a, "object", "output", "eye", "target", "width", "height", "overlay", "layers", "layer_objects", "depth",
                                                         "view", "hide", "ghost", "background", "crop", "section"),
                                 **({"style": a.get("style", "real")} if "style" in a or a.get("output", "rgb") in ("rgb", "depth", "segmentation", "instance", "points", "normal") else {})), read_only=True),
    Tool("run_analysis", "Record a run",
         "Runs the loaded world from its start for seconds (a copy: the live run is not touched) the way the app's render does "
         "and records every channel: positions, speeds, forces, currents, voltages, temperatures, machines, radio. stress "
         "(true or object ids) also solves the parts' stress, thermal their temperature fields. Then list_channels and "
         "plot_channels read it.",
         _schema({"seconds": {"type": "number", "exclusiveMinimum": 0, "maximum": 600},
                  "accuracy": {"type": "string", "enum": ["fast", "standard", "fine", "reference"]},
                  "rate": {"type": "number"}, "stress": {}, "thermal": {}, "firmware": {"type": "boolean"}}),
         lambda sim, a: sim.call("analysis.run", **_pick(a, "seconds", "accuracy", "rate", "stress", "thermal", "firmware"))),
    Tool("list_channels", "List recorded channels",
         "The channels of the last run_analysis: name, label, unit, group. prefix narrows by name (body/, motor/, cable/, "
         "radio/ …), group by the group's name.",
         _schema({"prefix": {"type": "string"}, "group": {"type": "string"}, "max": {"type": "integer", "minimum": 1}}),
         lambda sim, a: sim.call("analysis.channels", **_pick(a, "prefix", "group", "max")), read_only=True),
    Tool("plot_channels", "Plot recorded channels",
         "A chart of up to 8 channels of the last run_analysis over time, as a picture, with each line's colour, label, unit "
         "and its min, max, mean and last value in text. from and to narrow the time (s).",
         _schema({"names": {"type": "array", "items": {"type": "string"}, "minItems": 1, "maxItems": 8},
                  "from": {"type": "number"}, "to": {"type": "number"}, "shared_y": {"type": "boolean"},
                  "width": {"type": "integer", "minimum": 64, "maximum": 1600}, "height": {"type": "integer", "minimum": 48, "maximum": 1200}}, ["names"]),
         _plot, read_only=True),
    Tool("render_replay", "Look at a recorded run",
         "A picture of the last run_analysis' replay at time (s), as the app's render shows it, from any viewpoint (object, "
         "or eye and target [x, y, z] m). overlay paints every body by its stress against its yield, its fatigue damage, its "
         "temperature or its speed; the scale and each body's value come back in text.",
         _schema({"time": {"type": "number"}, "object": {"type": "string"},
                  "overlay": {"type": "string", "enum": ["stress", "fatigue", "temperature", "speed"]},
                  "output": {"type": "string", "enum": ["rgb", "depth", "segmentation", "instance", "points"]},
                  "eye": {"type": "array", "items": {"type": "number"}, "minItems": 3, "maxItems": 3},
                  "target": {"type": "array", "items": {"type": "number"}, "minItems": 3, "maxItems": 3},
                  "width": {"type": "integer", "minimum": 8, "maximum": 1280}, "height": {"type": "integer", "minimum": 8, "maximum": 960}}, ["time"]),
         lambda sim, a: sim.call("analysis.frame", **_pick(a, "time", "object", "overlay", "output", "eye", "target", "width", "height")), read_only=True),
    Tool("solver_profile", "See which solver holds the run back",
         "Each solver's wall-clock milliseconds per simulated second and its share since the world was loaded (or since the "
         "last call with reset): the boards' firmware, the circuit, and the world's physics as its timers split it (rigid "
         "bodies, cables, liquids, heat, drives, air and gas, scripts, ranging sensors); the run's speed against the clock. A "
         "run keeps real time while the milliseconds add up to under 1000.",
         _schema({"reset": {"type": "boolean"}}),
         lambda sim, a: sim.call("sim.profile", **_pick(a, "reset")), read_only=True),
    Tool("compare_versions", "Compare two versions of a project",
         "What changed between two .rwproj (or two .rwworld) files, in the project's words: parts added, removed or renamed, "
         "their values, the pins each net gained or lost, the lines of a board's code; in a world the objects moved or changed "
         "and the cables. a is the older, b the newer.",
         _schema({"a": {"type": "string"}, "b": {"type": "string"}}, ["a", "b"]),
         lambda sim, a: sim.call("project.diff", **_pick(a, "a", "b")), read_only=True),
    Tool("build_circuit", "Build a circuit",
         "Builds a circuit part by part as a draft and returns its netlist: each part's pins and the net each is on, the "
         "nets, the pins on none and the electrical-rule check. ops, all or none: add_part {part (an id from parts.list, "
         "e.g. resistor, led5-red, bat-9v, arduino-uno), ref?, params? {resistance: \"470\"}, x?, y?}; connect {a, b as "
         "\"REF.PIN\" (\"R1.A\", \"U1.D13\"), net?}; net {pins[], name} (GND is the ground); disconnect {pin}; set {ref, "
         "params?, new_ref?}; remove {ref}; firmware {board, path (.hex, or .ino for an ESP32) or hex}; vehicle {kind: rover or "
         "quadcopter, arena?} makes it a vehicle; mount {ref, x?, y?, yaw_deg?, pitch_deg?, role?} puts a part where it is "
         "wanted on it; link {name, parent?, joint?: hinge|slider|fixed, x?, y?, z?, axis?, length?, servo?} joints an arm or a "
         "gripper's finger to it; environment {gravity?, friction?, obstacles?, terrain?, …} is the ground it runs on "
         "(circuit_vehicle tells where they all are). Two named nets are "
         "never joined (a short); keep=true edits the draft there is instead of starting a new one. run_circuit runs it.",
         _schema({"ops": {"type": "array", "items": {"type": "object"}, "maxItems": 500},
                  "title": {"type": "string"}, "keep": {"type": "boolean"}}),
         _build_circuit),
    Tool("run_circuit", "Run the circuit",
         "Loads the circuit built with build_circuit as the simulation; then step, events and call (circuit.voltage with a "
         "net's name, circuit.part, pin.read, serial.read) as with any world. save with path keeps it as a .rwproj the app "
         "opens.",
         _schema({"seed": {"type": "integer"}, "firmware": {"type": "boolean"}, "ambient": {"type": "number"},
                  "save": {"type": "string", "description": "A .rwproj path to save the circuit to first"}}),
         lambda sim, a: (sim.call("circuit.save", path=a["save"]) if a.get("save") else None,
                         sim.call("circuit.run", **_pick(a, "seed", "firmware", "ambient")))[1]),
    Tool("save_state", "Save the run",
         "Keeps the run's state as it is now under a name (or a new id): restore_state brings it back to the bit, the "
         "boards' firmware, the physics and everything else, to try another way from the same point. Answers its digest.",
         _schema({"name": {"type": "string"}}),
         lambda sim, a: sim.call("sim.checkpoint", **_pick(a, "name"))),
    Tool("restore_state", "Go back to a saved run",
         "Brings the run back to a save_state in the time a copy takes, however long the run went (a run that holds "
         "something outside the program, an ESP32's native fast mode, makes its calls again: replayed).",
         _schema({"id": {"type": "string"}}, ["id"]),
         lambda sim, a: sim.call("sim.checkpoint_restore", **_pick(a, "id"))),
    Tool("run_experiment", "Run a designed experiment",
         "Runs the loaded world for every combination of the factors, each with its seeded repeats, from its start, and "
         "judges each run by the metrics' criteria. spec: {name, duration (s), sample_interval (s), repeats, seed, "
         "factors: [{target: environment.<setting> | <object>.<parameter> | <object>.x|y|z|roll|pitch|yaw|mass, values}], "
         "metrics: [{name, source: <object>.x|y|z|speed|distance|roll|pitch|yaw|tilt|temperature | node:<net> | "
         "machine:<object>.<quantity> | pin:<board>.<pin>, reduce: final|mean|min|max|rms|range|time <= level|time >= level, "
         "accept: '<= 0.2' | '> 1' | '0.1 .. 0.3'}]}. out also writes its tables. The result: passed, every run's values "
         "and what it missed, each combination's mean and 95 % confidence interval; export_report puts it in the report.",
         _schema({"spec": {"type": "object"}, "file": {"type": "string"}, "out": {"type": "string"}}),
         lambda sim, a: sim.call("experiment.run", **_pick(a, "spec", "file", "out"))),
    Tool("build_firmware", "Build a board's code",
         "Builds a board's sketch (source: its text) and, when it builds, loads it on the board and starts the run again; "
         "a board of a world keeps it for resets and experiments. The answer: ok, the compiler's messages by file, line, column "
         "and severity, the flash and RAM it takes. A sketch that does not build comes back with its messages (fix and build "
         "again); no compiler is an error (no_toolchain).",
         _schema({"source": {"type": "string"}, "board": {"type": "string"}, "fqbn": {"type": "string"}, "apply": {"type": "boolean"}}, ["source"]),
         lambda sim, a: sim.call("firmware.build", **_pick(a, "source", "board", "fqbn", "apply"))),
    Tool("optimize_design", "Optimize a design",
         "Finds the best design values on the loaded world: every trial runs it as an experiment's run does, the search is "
         "CMA-ES (no gradient needed; noise and coupled variables are fine). spec: {name, duration (s), sample_interval (s), "
         "repeats (default 1), metrics (as run_experiment's; their accept criteria are constraints: a design outside them ranks "
         "after every one inside), variables: [{target (as a factor's), min, max, integer?, start?}], objective: {metric, "
         "goal: min | max | target, target?} or objectives (the first is searched; with more, the Pareto front of the tried "
         "designs comes too), budget (trials, default 40), method: cmaes | bayes (a slow run: few trials) | random}. The result: the best trial with its "
         "values, the best objective by generation, the Pareto front, every trial; out also writes its tables.",
         _schema({"spec": {"type": "object"}, "file": {"type": "string"}, "out": {"type": "string"}}),
         lambda sim, a: sim.call("experiment.optimize", **_pick(a, "spec", "file", "out"))),
    Tool("replay_video", "Record a run's replay as a video",
         "Writes the last run_analysis' replay as an MP4 (path ends in .mp4), a WebM (.webm) or an animated GIF (.gif): from and to (s), fps, speed (0.5 = "
         "slow motion), width, height; one view holds everything that moved unless object follows one or eye and target "
         "set it; overlay paints the bodies by stress, fatigue, temperature or speed; style real (the default without an overlay) "
         "shows materials, sun and reflections, flat one colour a body. closeups: true goes in to every break and hard blow and "
         "slows down there; cameras films the same run from several sides, one file each (path-name.mp4 or .webm).",
         _schema({"path": {"type": "string"}, "style": {"type": "string", "enum": ["real", "flat"]}, "from": {"type": "number"}, "to": {"type": "number"},
                  "fps": {"type": "number", "minimum": 1, "maximum": 60}, "speed": {"type": "number", "exclusiveMinimum": 0},
                  "width": {"type": "integer", "minimum": 16, "maximum": 1920}, "height": {"type": "integer", "minimum": 16, "maximum": 1080},
                  "object": {"type": "string"}, "overlay": {"type": "string", "enum": ["stress", "fatigue", "temperature", "speed"]},
                  "eye": {"type": "array", "items": {"type": "number"}, "minItems": 3, "maxItems": 3},
                  "target": {"type": "array", "items": {"type": "number"}, "minItems": 3, "maxItems": 3},
                  "closeups": {"type": "boolean"},
                  "cameras": {"type": "array", "maxItems": 16, "items": {"type": "object", "properties": {
                      "name": {"type": "string"}, "view": {"type": "string", "enum": ["front", "back", "left", "right", "top", "iso"]},
                      "object": {"type": "string"}, "eye": {"type": "array", "items": {"type": "number"}},
                      "target": {"type": "array", "items": {"type": "number"}}}}}}, ["path"]),
         lambda sim, a: sim.call("analysis.video", style=a.get("style", "flat" if a.get("overlay") else "real"),
                                 **_pick(a, "path", "from", "to", "fps", "speed", "width", "height", "object", "overlay", "eye", "target",
                                         "closeups", "cameras"))),
    Tool("export_report", "Write a run's report",
         "Writes the last run_analysis as one self-contained HTML page (path .html: charts, motion, joints, contacts, "
         "fatigue, falling plates, power, events) or as JSON (.json). video (true or {from, to, fps, speed, width, height, "
         "object, overlay}) puts the replay in the page as a moving picture; the last run_experiment goes in with its "
         "verdict, criteria and every run.",
         _schema({"path": {"type": "string"}, "language": {"type": "string", "enum": ["en", "tr"]}, "video": {},
                  "experiment": {"type": "boolean"}}, ["path"]),
         lambda sim, a: sim.call("analysis.export", **_pick(a, "path", "language", "video", "experiment"))),
    Tool("compare_recording", "Compare a real recording with the simulation",
         "Sets a real robot's recording beside the last run_analysis. path: a CSV with a header (time_column, default time), a "
         "rosbag2 (.mcap, .db3: JointState, Odometry, PoseStamped, Twist, Imu, Float64 … as columns topic.field, '/odom.pose.x', "
         "'/joint_states.position[elbow]'; topics limits them) or a board's serial log (.log: the serial monitor's time stamps, "
         "key=value or key:value). "
         "channels maps each column to its channel (list_channels names them). For each: the bias (simulation − real), RMS and "
         "largest error and when, correlation and the lag (positive: the simulation is late), judged by tolerance {column: "
         "RMS}. offset_s shifts the recording's clock (a bag's starts at 0); out writes the tables, report.md, report.html (the "
         "two runs drawn over each other) and junit.xml.",
         _schema({"path": {"type": "string"}, "channels": {"type": "object"}, "tolerance": {"type": "object"}, "time_column": {"type": "string"},
                  "offset_s": {"type": "number"}, "max_lag_s": {"type": "number"}, "out": {"type": "string"},
                  "format": {"type": "string", "enum": ["csv", "mcap", "db3", "serial"]}, "topics": {"type": "array", "items": {"type": "string"}}},
                 ["path", "channels"]),
         lambda sim, a: sim.call("analysis.compare", **_pick(a, "path", "channels", "tolerance", "time_column", "offset_s", "max_lag_s", "out", "format", "topics")),
         read_only=True),
    Tool("run_summary", "Summarise a recorded run",
         "The last run_analysis told in a few lines by rules, the first thing to read: what failed and when, what came just "
         "before each failure (its likeliest cause), the warnings, a part's stress against its yield or a thin safety factor, "
         "fatigue, resonance, a battery run down, then the numbers worth knowing (the body that went furthest or fastest, the "
         "hardest-loaded joint, the hardest impact, the hottest part). language en or tr.",
         _schema({"language": {"type": "string", "enum": ["en", "tr"]}, "max_notes": {"type": "integer", "minimum": 0, "maximum": 50}}),
         lambda sim, a: sim.call("analysis.summary", **_pick(a, "language", "max_notes")), read_only=True),
    Tool("analysis_report", "Report on a recorded run",
         "The render's reports of the last run_analysis: motion (every body's path, top speed and acceleration), joints "
         "(angle range, speed, reaction force and moment, drive torque, power, work), contacts (largest contact force, impulse, "
         "impacts), fatigue (the solved parts' damage and life), spectrum (the strongest vibration frequencies, resonance "
         "against the natural frequencies), energy (kinetic, potential, what the batteries gave, the drives' work, heat) and "
         "power (every circuit part's mean and peak power, a battery's charge and time to empty). kinds narrows it.",
         _schema({"kinds": {"type": "array", "items": {"type": "string", "enum": ["motion", "joints", "contacts", "fatigue", "spectrum", "energy", "power"]}}}),
         lambda sim, a: sim.call("analysis.report", **_pick(a, "kinds")), read_only=True),
    Tool("set_actuator", "Drive an actuator",
         "Sets a motor, servo or driver: mode is voltage, duty, speed, torque, angle or release; value in volts, 0..1, "
         "rad/s, N·m or degrees. Takes effect from the next step.",
         _schema({"name": {"type": "string"}, "mode": {"type": "string", "enum": ["voltage", "duty", "speed", "torque", "angle", "release"]},
                  "value": {"type": "number"}, "max_torque": {"type": "number"}, "supply": {"type": "number"}}, ["name", "mode"]),
         lambda sim, a: sim.call("actuator.set", **_pick(a, "name", "mode", "value", "max_torque", "supply"))),
    Tool("events", "Read events",
         "Events since the last read: failures with their area (circuit, cable, machine, mechanics, vehicle, solver), "
         "warnings, collisions and the boards' messages.",
         _schema({"max": {"type": "integer", "minimum": 1}}), lambda sim, a: sim.call("events.poll", **_pick(a, "max"))),
    Tool("call", "Call any API method",
         "Calls any method of the RobotWin automation API by name with its parameters, e.g. method \"machine.get\" "
         "with params {\"id\": \"O3\"}, \"plc.get\", \"plc.set\", \"pin.write\", \"serial.read\", \"display.read\", \"circuit.voltage\", \"world.save\". The "
         "method \"methods\" lists them all; docs/API.md describes each.",
         _schema({"method": {"type": "string"}, "params": {"type": "object"}}, ["method"]),
         lambda sim, a: sim.call(a["method"], **(a.get("params") or {}))),
]

# [mcp-yuksek-seviye] the tools by domain: each hand-written tool's 0.13 name (its old one stays an alias) and the calls it makes
_DOMAIN_NAMES = {
    "load_world": "world_load", "list_parts": "world_parts", "edit_world": "world_edit", "describe_world": "world_describe",
    "get_pose": "world_pose", "step": "sim_step", "status": "sim_status", "reset": "sim_reset", "set_actuator": "sim_actuator",
    "events": "sim_events", "solver_profile": "sim_profile", "save_state": "checkpoint_save", "restore_state": "checkpoint_restore",
    "read_sensors": "sensor_read", "render_view": "render_view", "render_replay": "render_replay", "replay_video": "render_video",
    "run_analysis": "analysis_run", "list_channels": "analysis_channels", "plot_channels": "analysis_plot",
    "run_summary": "analysis_summary", "analysis_report": "report_analysis", "export_report": "report_export",
    "compare_recording": "validation_recording", "compare_versions": "project_compare", "build_circuit": "circuit_build",
    "run_circuit": "circuit_run", "build_firmware": "firmware_build", "run_experiment": "experiment_run",
    "optimize_design": "optimization_run", "call": "api_call",
}
_CALLS = {'load_world': ['world.load'], 'list_parts': ['parts.list'], 'edit_world': ['world.edit'], 'describe_world': ['world.describe'], 'step': ['sim.step'], 'status': ['sim.status'], 'reset': ['world.reset'], 'get_pose': ['object.get_pose'], 'read_sensors': ['sensor.read'], 'render_view': ['render.frame'], 'run_analysis': ['analysis.run'], 'list_channels': ['analysis.channels'], 'plot_channels': ['analysis.channel'], 'render_replay': ['analysis.frame'], 'solver_profile': ['sim.profile'], 'compare_versions': ['project.diff'], 'build_circuit': ['circuit.new', 'circuit.edit', 'circuit.netlist'], 'run_circuit': ['circuit.save', 'circuit.run'], 'save_state': ['sim.checkpoint'], 'restore_state': ['sim.checkpoint_restore'], 'run_experiment': ['experiment.run'], 'build_firmware': ['firmware.build'], 'optimize_design': ['experiment.optimize'], 'replay_video': ['analysis.video'], 'export_report': ['analysis.export'], 'compare_recording': ['analysis.compare'], 'run_summary': ['analysis.summary'], 'analysis_report': ['analysis.report'], 'set_actuator': ['actuator.set'], 'events': ['events.poll'], 'call': ['*']}
for _t in TOOLS:
    _t.calls = list(_CALLS[_t.name])
    if _DOMAIN_NAMES[_t.name] != _t.name:
        _t.aliases.append(_t.name)
        _t.name = _DOMAIN_NAMES[_t.name]


# ---------------------------------------------------------------------- tools made from the API's own schema [mcp-yuksek-seviye]

def _api_schemas() -> Dict[str, dict]:
    """The API methods' parameter schemas and help, as tools/scripts/gen_mcp_schemas.py wrote them from api.schema."""
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "mcp_schemas.json")
    try:
        with open(path, encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return {}


# (tool, API method, title, read only): each a thin tool over one method, its schema and description the API's own
API_TOOLS: List[Tuple[str, str, str, bool]] = [
    ("project_map", "project.map", "What a project holds", True),
    ("project_validate", "project.validate", "Whether a project's documents open whole and editable in the app, and what is wrong", True),
    ("circuit_open", "circuit.open", "Open a project or a KiCad schematic as the circuit", False),
    ("circuit_netlist", "circuit.netlist", "The circuit's netlist", True),
    ("circuit_erc", "circuit.erc", "Check a circuit's electrical rules", True),
    ("circuit_diagnose", "circuit.diagnose", "Find what is wrong with a circuit or a run, why, and what to do", True),
    ("circuit_energy", "circuit.energy", "Where the circuit's energy went, part by part, and how long its battery lasts", True),
    ("circuit_supplies", "circuit.supplies", "What supply each part got against its data sheet: when it came up, how often and how far it dipped", True),
    ("circuit_bom", "circuit.bom", "The parts to buy, costed, or a supplier's order file", False),
    ("circuit_variants", "circuit.variants", "A design's alternatives and what each changes", True),
    ("circuit_compare_variants", "circuit.compare_variants", "A design's alternatives run side by side", True),
    ("circuit_vehicle", "circuit.vehicle", "The vehicle a circuit is: its size, and where its motors, sensors and boards are", True),
    ("circuit_drawings", "circuit.drawings", "A sheet's notes, drawings, open pins and net classes", True),
    ("circuit_voltage", "circuit.voltage", "A net's voltage", True),
    ("circuit_scope", "scope.set", "Put an oscilloscope on the running circuit: probes, trigger, maths, decoder", False),
    ("circuit_scope_read", "scope.read", "The oscilloscope's screen: its measurements, traces, spectrum and decoded frames", False),
    ("circuit_meter", "meter.set", "Put a multimeter's leads on the running circuit", False),
    ("circuit_meter_read", "meter.read", "What the multimeter shows", True),
    ("circuit_sweep", "circuit.param_sweep", "Sweep a circuit part's value", False),
    ("circuit_tolerances", "circuit.tolerances", "How far the circuit's parts are from their labels", False),
    ("circuit_monte_carlo", "circuit.monte_carlo", "A net's spread over the parts' tolerances", True),
    ("circuit_ac", "circuit.ac", "A circuit's frequency response", True),
    ("circuit_noise", "circuit.noise", "A circuit's noise and where it comes from", True),
    ("circuit_export_spice", "circuit.export_spice", "Write a circuit as a SPICE netlist", False),
    ("circuit_export_fmu", "circuit.export_fmu", "Export a circuit as an FMI 2.0 or 3.0 co-simulation FMU", False),
    ("pcb_layout", "pcb.layout", "Lay out the board", False),
    ("pcb_edit", "pcb.edit", "Edit the board: places, copper, layers, rules, net classes, drawings", False),
    ("pcb_get", "pcb.get", "The board's parts, nets and what is not routed", True),
    ("pcb_items", "pcb.items", "What lies on the board, item by item", True),
    ("pcb_settings", "pcb.settings", "The board's shape, stack, rules, net classes and checks", True),
    ("pcb_report", "pcb.report", "The board counted and measured: area, drills, lengths, delays", True),
    ("pcb_impedance", "pcb.impedance", "A track's impedance on the board, or the width for one", True),
    ("pcb_drc", "pcb.drc", "Check the board's design rules", True),
    ("pcb_readiness", "pcb.readiness", "Whether the board can go to the fab, check by check", True),
    ("pcb_gerber", "pcb.gerber", "Write the board's Gerber files", False),
    ("pcb_export_kicad", "pcb.export_kicad", "Write the circuit and its board as a KiCad project", False),
    ("pcb_import_kicad", "pcb.import_kicad", "Bring back a board worked on in KiCad", False),
    ("model_get", "model.get", "A part model's features and size", True),
    ("model_edit", "model.edit", "Edit a part model", False),
    ("model_export", "model.export", "Export a part model", False),
    ("assembly_sync", "assembly.sync", "Build or update an assembly from its circuit", False),
    ("assembly_add", "assembly.add", "Bring another project into an assembly", False),
    ("assembly_remove", "assembly.remove", "Take a project out of an assembly", False),
    ("assembly_open", "assembly.open", "Open an assembly", False),
    ("assembly_save", "assembly.save", "Save an assembly", False),
    ("assembly_fit", "assembly.fit", "An ISO 286 fit's limits and clearance", True),
    ("assembly_tolerance", "assembly.tolerance", "A dimension chain's tolerance stack-up", True),
    ("assembly_bolt", "assembly.bolt", "A screwed joint's preload, stiffness and limits", True),
    ("assembly_contact", "assembly.contact", "Two pressed surfaces' thermal contact conductance", True),
    ("world_part", "parts.describe", "What a part is and the settings it takes", True),
    ("world_graph", "world.graph", "Who acts on whom: joints, cables, contacts, ropes, heat paths, magnets", True),
    ("world_joints", "world.joints", "How far each joint has turned, what it carries, whether it has parted", True),
    ("world_mates", "world.mates", "The assembly's mates, whether they hold, and how each part can still move", True),
    ("world_features", "object.features", "A part's faces, round walls, edges and corners: what a mate can name", True),
    ("world_terrain", "terrain.describe", "The world's ground: its size, lowest and highest point, layers, and its heights when asked", True),
    ("world_terrain_at", "terrain.sample", "The ground's height, slope and layer at given points", True),
    ("world_behaviors", "world.behaviors", "The world's air, force fields, behaviours and scripts, and how they go", True),
    ("world_behavior_types", "behavior.types", "The behaviours, force fields and wind sources there are, with their parameters", True),
    ("world_panel", "panel.get", "The world's operator panel: its elements with their PLC variables' values, and what does not answer", True),
    ("world_plc_program", "plc.program", "A PLC's program: its text, rungs or networks, its variables, and what does not build", True),
    ("world_plc_load", "plc.load", "Load a program into a running PLC (or, with dry_run, try whether it builds)", False),
    ("world_plc_blocks", "plc.blocks", "The blocks of a PLC's block diagram with their pins, and the cells of a ladder", True),
    ("world_life", "world.life", "How much of their life the world's wearing parts used", True),
    ("world_phase", "world.phase", "Each species' phase changes so far, with their mass and latent heat", True),
    ("world_vessel", "world.vessel", "A liquid's closed vessel: its pressure, air, vapour and boiling point", True),
    ("world_save", "world.save", "Save the world", False),
    ("world_export_fmu", "world.export_fmu", "Export the world as an FMI 2.0 co-simulation FMU", False),
    ("world_export_urdf", "world.export_urdf", "Export a robot of the world as a ROS robot description (URDF)", False),
    ("world_undo", "world.undo", "Undo a world edit", False),
    ("geometry_distance", "geometry.distance", "Distance between two objects", True),
    ("geometry_overlap", "geometry.overlap", "Objects that overlap", True),
    ("geometry_clashes", "geometry.clashes", "Parts that share space, by their own surfaces", True),
    ("geometry_clearance", "geometry.clearance", "Parts nearer each other than a gap", True),
    ("geometry_hole_alignment", "geometry.hole_alignment", "Holes that do not line up", True),
    ("geometry_mass", "geometry.mass", "Mass, centre of mass and inertia", True),
    ("geometry_raycast", "geometry.raycast", "Cast a ray into the world", True),
    ("sim_run_until", "sim.run_until", "Run until a condition or an event", False),
    ("sim_joint_target", "joint.target", "Send a joint's motor to a place, or to a speed", False),
    ("sim_controls", "control.list", "What of the run is worked by hand: buttons, switches, USB cables, knobs, what a bench sensor sees", True),
    ("sim_control", "control.set", "Press a button, close a switch, plug a USB cable in or pull it out, turn a knob, give a sensor its light, temperature or distance", False),
    ("sim_repair", "circuit.repair", "Put new parts in for the damaged ones of the run", False),
    ("checkpoint_list", "sim.checkpoints", "List the saved runs", True),
    ("checkpoint_diff", "sim.checkpoint_diff", "Two saved runs (or one and now) value by value", True),
    ("sensor_record", "sensors.record", "Record sensors on one clock with the ground truth", False),
    ("analysis_query", "analysis.query", "Ask a recorded channel", True),
    ("analysis_findings", "analysis.findings", "What happened in a recorded run", True),
    ("analysis_field", "analysis.field", "A field's values inside a part", True),
    ("analysis_provenance", "analysis.provenance", "What a run was", True),
    ("analysis_data", "analysis.data", "The last analysis's results as a data file (CSV, JSON, Parquet, VTU, STL, glTF)", False),
    ("analysis_overlay", "analysis.overlay", "A channel with a measurement, a formula and its runs' band on one chart", True),
    ("analysis_save", "analysis.save", "Keep the last analysis in a file", False),
    ("analysis_open", "analysis.open", "Answer from a kept analysis with nothing run again", False),
    ("analysis_calibrate", "analysis.calibrate", "The world's parameters closest to a real recording", False),
    ("analysis_material", "material.calibrate", "A material's or a model's numbers from a laboratory curve", True),
    ("render_pick", "render.pick", "What is at a pixel", True),
    ("render_dataset", "dataset.generate", "Labelled training pictures of the world (COCO, YOLO, NumPy)", False),
    ("render_document", "doc.render", "A picture of a schematic, board or part", True),
    ("validation_reliability", "analysis.reliability", "How far a recorded run can be trusted", True),
    ("validation_trust", "analysis.trust", "What each result of a run is worth: its method, its uncertainty, its class", True),
    ("validation_cases", "validation.list", "What the engine's methods were checked against", True),
    ("validation_accuracy", "sim.accuracy", "The run's numerical error", True),
    ("validation_energy", "energy.balance", "Where the energy went", True),
    ("diagnosis_experiment", "experiment.diagnose", "Why an experiment failed", False),
    ("experiment_uncertainty", "experiment.uncertainty", "A sampled experiment as a Monte Carlo study", True),
    ("diagnosis_cause", "experiment.cause", "Why a failed run's fault happened: its chain of events and the cause, tried", False),
    ("report_build", "report.build", "An engineering report of the last analysis (HTML, Markdown, PDF, JSON)", False),
    ("experiment_start", "experiment.start", "Start an experiment in the background with a budget", False),
    ("experiment_status", "experiment.status", "A background experiment's progress and result", True),
    ("experiment_estimate", "experiment.estimate", "How long an experiment will take, from one run", False),
    ("experiment_diff", "experiment.diff", "Two experiments' runs compared at the same moment, the difference drawn", True),
    ("experiment_regression", "experiment.regression", "A regression test (world, experiment, pytest) from a failed run", False),
    ("experiment_replay", "experiment.replay", "Run a saved experiment again", False),
    ("experiment_result", "experiment.result", "An experiment's result by its run id", True),
    ("sensor_slam", "fusion.slam", "2D SLAM from a LiDAR and the odometry, the map against the world", False),
    ("sensor_fusion", "fusion.ekf", "Fuse GPS and IMU with an extended Kalman filter, against the truth", False),
    ("hardware_connect", "hil.connect", "Put a real board in the loop over its serial line", False),
    ("hardware_status", "hil.status", "The real boards in the loop and the wall clock lock", True),
    ("hardware_disconnect", "hil.disconnect", "Take a real board out of the loop", False),
    ("hardware_ports", "hil.ports", "The computer's serial ports", True),
    ("hardware_plc", "modbus.client", "Put a real PLC in a world PLC's place over Modbus TCP", False),
    ("hardware_plc_status", "modbus.client_status", "The real PLC's link", True),
    ("hardware_plc_stop", "modbus.client_stop", "Take the real PLC out", False),
    ("hardware_twin", "twin.shadow", "Pose a see-through copy of the world's robot from a real robot's ROS 2 joint states", False),
    ("hardware_twin_status", "twin.status", "The real robot's joints beside the simulated ones, and whether they have parted", True),
    ("sim_realtime", "sim.realtime", "Keep the run to the wall clock", False),
    ("sim_task", "task.open", "Load a task file's world and follow its episodes: reward, success, failure each step", False),
    ("sim_task_status", "task.status", "The task's episode now and the episodes so far: returns, ends, success rate", True),
    ("sim_task_close", "task.close", "Stop following the task (the world stays)", False),
    ("sim_gamepad", "gamepad.set", "Hold a world's controller: its triggers, sticks and buttons", False),
    ("sim_gamepad_state", "gamepad.get", "A world's controller: its report and what its board shows on it", True),
    ("sim_alarms", "alarm.list", "The operator panel's alarms: which hold, how often each came, which nobody has seen", True),
    ("sim_alarm_acknowledge", "alarm.acknowledge", "Acknowledge an alarm of the operator panel, or all of them", False),
    ("sim_ir_remote", "ir.send", "Press a key of a world's infrared remote; which receivers see it", False),
    ("sim_radios", "radio.list", "A world's radios: Wi-Fi, BLE and Bluetooth states, links with their signal, the servers' logs", True),
]


def _api_tool(name: str, method: str, title: str, read_only: bool, schemas: Dict[str, dict]) -> Tool:
    known = schemas.get(method) or {}
    schema = dict(known.get("params") or {"type": "object"})
    schema.setdefault("type", "object")
    help_ = known.get("help") or ("The API method " + method + " (docs/API.md).")
    return Tool(name, title, help_ + " (API: " + method + ")", schema, lambda sim, a, m=method: sim.call(m, **a), read_only=read_only, calls=[method])


_SCHEMAS = _api_schemas()
TOOLS += [_api_tool(n, m, ti, ro, _SCHEMAS) for n, m, ti, ro in API_TOOLS]


def _investigate(sim, a: dict):
    """[mcp-yuksek-seviye] One call for a question about a world: load it (when given), record a run, then what happened,
    how far it can be trusted and the run told in a few lines."""
    if a.get("world"):
        w = str(a["world"])
        sim.call("world.load", **({"path": w} if w.lower().endswith((".rwworld", ".rwproj")) else {"example": w}), **_pick(a, "seed"))
    run = sim.call("analysis.run", seconds=float(a.get("seconds", 2)), **_pick(a, "accuracy", "stress", "thermal", "firmware"))
    out = {"question": a.get("question"), "run": run,
           "findings": sim.call("analysis.findings"),
           "reliability": sim.call("analysis.reliability"),
           "summary": sim.call("analysis.summary", **_pick(a, "language"))}
    return out


def _compare_experiments(sim, a: dict):
    """[mcp-yuksek-seviye] Two experiments of this session side by side: each metric's mean in each combination and the
    difference, the verdicts, and whether the worlds were the same (their SHA-256)."""
    ra, rb = sim.call("experiment.result", run_id=a["a"]), sim.call("experiment.result", run_id=a["b"])

    def means(r):
        out = {}
        for i, c in enumerate(r.get("combinations") or []):
            for m in c.get("metrics") or []:
                out[(json.dumps(c.get("levels"), sort_keys=True), m["name"])] = m.get("mean")
        return out

    ma, mb = means(ra), means(rb)
    rows = []
    for key in sorted(set(ma) | set(mb)):
        x, y = ma.get(key), mb.get(key)
        rows.append({"levels": json.loads(key[0]), "metric": key[1], "a": x, "b": y,
                     "difference": (y - x) if isinstance(x, (int, float)) and isinstance(y, (int, float)) else None})
    pa, pb = ra.get("provenance") or {}, rb.get("provenance") or {}
    return {"a": {"run_id": a["a"], "name": ra.get("name"), "passed": ra.get("passed"), "runs_accepted": ra.get("runs_accepted")},
            "b": {"run_id": a["b"], "name": rb.get("name"), "passed": rb.get("passed"), "runs_accepted": rb.get("runs_accepted")},
            "same_world": (pa.get("world") or {}).get("sha256") == (pb.get("world") or {}).get("sha256"),
            "metrics": rows}


TOOLS += [
    Tool("analysis_investigate", "Investigate a world in one call",
         "Loads a world (world: a ready-made one by name or a file; optional), records a run of seconds (default 2), and "
         "returns what happened (findings: overcurrent, stall, overheat, yield, break, oscillation, cable break), how far "
         "the run can be trusted (reliability) and the run told in a few lines (summary). question is kept with the answer.",
         _schema({"world": {"type": "string"}, "seconds": {"type": "number", "exclusiveMinimum": 0, "maximum": 600},
                  "question": {"type": "string"}, "seed": {"type": "integer"},
                  "accuracy": {"type": "string", "enum": ["fast", "standard", "fine", "reference"]},
                  "stress": {}, "thermal": {}, "firmware": {"type": "boolean"}, "language": {"type": "string", "enum": ["en", "tr"]}}),
         _investigate, calls=["world.load", "analysis.run", "analysis.findings", "analysis.reliability", "analysis.summary"]),
    Tool("experiment_compare", "Compare two experiments",
         "Two experiments of this session by their run ids (experiment_run returns it in provenance): each metric's mean in "
         "each combination side by side with the difference (b − a), both verdicts and whether they ran on the same world.",
         _schema({"a": {"type": "string"}, "b": {"type": "string"}}, ["a", "b"]),
         _compare_experiments, read_only=True, calls=["experiment.result", "experiment.result"]),
]

# the listing's order: by domain, as a project is made and examined
DOMAINS = ("project", "circuit", "pcb", "model", "assembly", "world", "geometry", "firmware", "sim", "checkpoint", "sensor",
           "hardware", "analysis", "render", "validation", "optimization", "diagnosis", "experiment", "report", "api")
TOOLS.sort(key=lambda x: DOMAINS.index(x.name.split("_")[0]) if x.name.split("_")[0] in DOMAINS else len(DOMAINS))


def _picture(reading: dict) -> Optional[bytes]:
    """A camera reading as PNG: RGB as it is, depth as grey (near light, far dark, nothing black)."""
    w, h, enc = reading.get("width"), reading.get("height"), reading.get("encoding")
    if not isinstance(w, int) or not isinstance(h, int) or w <= 0 or h <= 0:
        return None
    raw = base64.b64decode(reading["data"])
    if enc == "rgb8" and len(raw) >= w * h * 3:
        return png_bytes(w, h, raw[:w * h * 3])
    if enc == "32FC1" and len(raw) >= w * h * 4:
        depth = struct.unpack("<%df" % (w * h), raw[:w * h * 4])
        seen = [d for d in depth if math.isfinite(d) and d > 0]
        if not seen:
            return png_bytes(w, h, bytes(w * h * 3))
        near, far = min(seen), max(seen)
        span = max(far - near, 1e-9)
        grey = bytes(0 if not (math.isfinite(d) and d > 0) else int(round(255 - 215 * (d - near) / span)) for d in depth)
        return png_bytes(w, h, b"".join(bytes((g, g, g)) for g in grey))
    return None


def _mask_picture(reading: dict) -> Optional[bytes]:
    """A mask (mono16 ids) as a picture: every id its own colour, 0 black."""
    w, h = reading.get("width"), reading.get("height")
    if not isinstance(w, int) or not isinstance(h, int) or w <= 0 or h <= 0:
        return None
    raw = base64.b64decode(reading["data"])
    if len(raw) < w * h * 2:
        return None
    ids = struct.unpack("<%dH" % (w * h), raw[:w * h * 2])

    def colour(i: int) -> bytes:
        if i == 0:
            return b"\x00\x00\x00"
        x = (i * 2654435761) & 0xFFFFFF   # well spread, the same for an id every time
        return bytes((64 + (x & 0xBF), 64 + ((x >> 8) & 0xBF), 64 + ((x >> 16) & 0xBF)))

    return png_bytes(w, h, b"".join(colour(i) for i in ids))


def _content(result: Any) -> List[dict]:
    """The tool's answer: the result as JSON text, with each camera frame lifted out as a picture."""
    pictures: List[dict] = []

    def lift(node: Any) -> Any:
        if isinstance(node, dict):
            if "data" in node and node.get("encoding") == "xyz32":   # a point cloud: its count, not its bytes
                return {k: v for k, v in node.items() if k != "data"}
            if "data" in node and node.get("encoding") in ("rgb8", "rgba8", "32FC1", "mono16"):
                if node.get("encoding") == "rgba8":   # [render-kamera] a clear background: the server's own PNG
                    png = base64.b64decode(node["png"]) if node.get("png") else None
                else:
                    png = _picture(node) if node.get("encoding") != "mono16" else _mask_picture(node)
                if png is not None:
                    pictures.append({"type": "image", "data": base64.b64encode(png).decode("ascii"), "mimeType": "image/png"})
                    rest = {k: v for k, v in node.items() if k not in ("data", "png")}
                    rest["picture"] = len(pictures)
                    return rest
            return {k: lift(v) for k, v in node.items()}
        if isinstance(node, list):
            return [lift(v) for v in node]
        return node

    text = json.dumps(lift(result), ensure_ascii=False, separators=(",", ":"))
    return [{"type": "text", "text": text}] + pictures


LARGE_RESULT = 256 * 1024   # characters of JSON text: above it a result goes to a file and the answer refers to it


def _results_dir() -> str:
    folder = os.environ.get("ROBOTWIN_MCP_RESULTS") or os.path.join(tempfile.gettempdir(), "robotwin-mcp")
    os.makedirs(folder, exist_ok=True)
    return folder


def _referenced(tool: str, content: List[dict]) -> List[dict]:
    """[mcp-yuksek-seviye] A large result as a file and a link to it (resource_link), with its outline in text: the top-level
    keys and how big each is, so the assistant reads only what it needs."""
    if not content or content[0].get("type") != "text" or len(content[0]["text"]) <= LARGE_RESULT:
        return content
    text = content[0]["text"]
    path = os.path.join(_results_dir(), "%s-%s.json" % (tool, secrets.token_hex(6)))
    with open(path, "w", encoding="utf-8") as f:
        f.write(text)
    try:
        value = json.loads(text)
    except ValueError:
        value = None
    if isinstance(value, dict):
        outline = {k: (len(v) if isinstance(v, (list, dict, str)) else v) for k, v in value.items()}
    elif isinstance(value, list):
        outline = {"items": len(value)}
    else:
        outline = {}
    summary = {"large_result": {"path": path, "characters": len(text), "outline": outline}}
    uri = "file:///" + path.replace("\\", "/").lstrip("/")
    return [{"type": "text", "text": json.dumps(summary, ensure_ascii=False)},
            {"type": "resource_link", "uri": uri, "name": os.path.basename(path), "mimeType": "application/json",
             "description": "The whole result of " + tool}] + content[1:]


class McpServer:
    """The protocol: handle() answers one JSON-RPC message (None for a notification); serve() runs it over stdio.

    ``connect`` makes the simulation client on the first tool call (a launched headless server or a connection).
    """

    def __init__(self, connect: Callable[[], Any], log: Callable[[str], None] = lambda m: print(m, file=sys.stderr, flush=True)):
        self._connect = connect
        self._sim: Any = None
        self._log = log
        self._tools = {t.name: t for t in TOOLS}
        self._tools.update({a: t for t in TOOLS for a in t.aliases})   # the names before 0.13 still answer
        self._resources = [r for r in RESOURCES if r[5] is None or _repo_file(*r[5])]

    @property
    def sim(self) -> Any:
        if self._sim is None:
            self._sim = self._connect()
        return self._sim

    def close(self) -> None:
        sim, self._sim = self._sim, None
        closer = getattr(sim, "close", None)
        if closer is not None:
            try:
                closer()
            except Exception as exc:   # closing must never stop the server's exit
                self._log("robotwin mcp: close: %s" % exc)

    @staticmethod
    def _error(id_: Any, code: int, message: str) -> dict:
        return {"jsonrpc": "2.0", "id": id_, "error": {"code": code, "message": message}}

    def handle(self, msg: Any) -> Optional[dict]:
        if not isinstance(msg, dict) or msg.get("jsonrpc") != "2.0" or not isinstance(msg.get("method"), str):
            if isinstance(msg, dict) and "method" not in msg and ("result" in msg or "error" in msg):
                return None   # an answer to a request of ours (we send none): nothing to say
            return self._error(msg.get("id") if isinstance(msg, dict) else None, -32600, "Invalid Request")
        method, id_ = msg["method"], msg.get("id")
        params = msg.get("params") or {}
        if "id" not in msg:   # a notification (initialized, cancelled …): no answer
            return None
        if not isinstance(params, dict):
            return self._error(id_, -32602, "params must be an object")
        if method == "initialize":
            asked = params.get("protocolVersion")
            version = asked if asked in PROTOCOLS else PROTOCOLS[0]
            return {"jsonrpc": "2.0", "id": id_, "result": {
                "protocolVersion": version,
                "capabilities": {"tools": {"listChanged": False}, "resources": {"listChanged": False}, "prompts": {"listChanged": False}},
                "serverInfo": SERVER_INFO, "instructions": INSTRUCTIONS}}
        if method == "ping":
            return {"jsonrpc": "2.0", "id": id_, "result": {}}
        if method == "tools/list":
            return {"jsonrpc": "2.0", "id": id_, "result": {"tools": [t.listing() for t in TOOLS]}}
        if method == "resources/list":
            return {"jsonrpc": "2.0", "id": id_, "result": {"resources": [
                {"uri": u, "name": n, "title": t, "description": d, "mimeType": m} for u, n, t, d, m, _ in self._resources]}}
        if method == "resources/read":
            uri = params.get("uri")
            found = next((r for r in self._resources if r[0] == uri), None)
            if found is None:
                return self._error(id_, -32002, "Resource not found: %s" % uri)
            try:
                if found[5] is None and uri == "robotwin://api/schema":
                    text = json.dumps(self.sim.call("api.schema"), ensure_ascii=False, indent=2)
                elif found[5] is None:
                    text = _methods_text(self.sim)
                else:
                    with open(_repo_file(*found[5]), encoding="utf-8") as f:
                        text = f.read()
            except (RobotWinError, OSError, ConnectionError, RuntimeError) as exc:
                return self._error(id_, -32603, "%s: %s" % (uri, exc))
            return {"jsonrpc": "2.0", "id": id_, "result": {"contents": [{"uri": uri, "mimeType": found[4], "text": text}]}}
        if method == "prompts/list":
            return {"jsonrpc": "2.0", "id": id_, "result": {"prompts": [
                {"name": k, "title": v["title"], "description": v["description"], "arguments": v["arguments"]} for k, v in PROMPTS.items()]}}
        if method == "prompts/get":
            prompt = PROMPTS.get(params.get("name"))
            if prompt is None:
                return self._error(id_, -32602, "Unknown prompt: %s" % params.get("name"))
            args = params.get("arguments") or {}
            missing = [a["name"] for a in prompt["arguments"] if a["required"] and not args.get(a["name"])]
            if missing:
                return self._error(id_, -32602, "Missing argument(s): " + ", ".join(missing))
            return {"jsonrpc": "2.0", "id": id_, "result": {"description": prompt["description"], "messages": [
                {"role": "user", "content": {"type": "text", "text": prompt["text"].format(**{a["name"]: args.get(a["name"], "") for a in prompt["arguments"]})}}]}}
        if method == "tools/call":
            tool = self._tools.get(params.get("name"))
            if tool is None:
                return self._error(id_, -32602, "Unknown tool: %s" % params.get("name"))
            args = params.get("arguments") or {}
            if not isinstance(args, dict):
                return self._error(id_, -32602, "arguments must be an object")
            missing = [k for k in tool.schema.get("required", []) if k not in args]
            if missing:
                return self._error(id_, -32602, "Missing argument(s): " + ", ".join(missing))
            try:
                out = tool.run(self.sim, args)
                content = out["__mcp_content__"] if isinstance(out, dict) and "__mcp_content__" in out else _content(out)
                content = _referenced(tool.name, content)
                return {"jsonrpc": "2.0", "id": id_, "result": {"content": content, "isError": False}}
            except RobotWinError as exc:
                text = "%s failed [%s]: %s" % (exc.method or tool.name, exc.reason or exc.code, exc.message)
            except (ValueError, TypeError, KeyError) as exc:
                text = "%s: %s" % (tool.name, exc)
            except (OSError, ConnectionError, RuntimeError) as exc:   # the simulator could not start or went away
                self.close()
                text = "The RobotWin simulator is not reachable: %s" % exc
            return {"jsonrpc": "2.0", "id": id_, "result": {"content": [{"type": "text", "text": text}], "isError": True}}
        return self._error(id_, -32601, "Method not found: %s" % method)

    def serve(self, stdin=None, stdout=None) -> None:
        stdin = stdin or sys.stdin.buffer
        stdout = stdout or sys.stdout.buffer
        try:
            for line in iter(stdin.readline, b""):
                line = line.strip()
                if not line:
                    continue
                try:
                    msg = json.loads(line.decode("utf-8"))
                except (ValueError, UnicodeDecodeError):
                    answer: Optional[dict] = self._error(None, -32700, "Parse error")
                else:
                    answer = self.handle(msg)
                if answer is not None:
                    stdout.write(json.dumps(answer, ensure_ascii=False, separators=(",", ":")).encode("utf-8") + b"\n")
                    stdout.flush()
        finally:
            self.close()


# ---------------------------------------------------------------------- remote: streamable HTTP [ai-mcp-uzak]

_LOOPBACK = ("127.0.0.1", "::1", "localhost")


def _origin_ok(origin: str, allowed: Sequence[str]) -> bool:
    """A browser page may call only from this computer or an origin allowed by name (DNS rebinding: a page on another
    site must not reach a server that listens here)."""
    if origin in allowed:
        return True
    host = urllib.parse.urlsplit(origin).hostname or ""
    return host in _LOOPBACK


def http_server(make: Callable[[], "McpServer"], host: str = "127.0.0.1", port: int = 8765, token: Optional[str] = None,
                origins: Sequence[str] = (), max_sessions: int = 4,
                log: Callable[[str], None] = lambda m: print(m, file=sys.stderr, flush=True)) -> ThreadingHTTPServer:
    """The MCP server over streamable HTTP (one endpoint, /mcp): a POST carries a message and its answer comes back as
    JSON; initialize opens a session (Mcp-Session-Id), each with its own simulator, closed by DELETE or when the server
    stops. With a token every request needs ``Authorization: Bearer <token>``. Not started: serve_forever() runs it."""
    sessions: Dict[str, Tuple["McpServer", threading.Lock]] = {}
    guard = threading.Lock()
    expected = ("Bearer " + token).encode("utf-8") if token else None
    MOST_BODY = 16 * 1024 * 1024

    def error(code: int, message: str) -> dict:
        return {"jsonrpc": "2.0", "id": None, "error": {"code": code, "message": message}}

    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"
        server_version = "RobotWinMCP/1"

        def log_message(self, fmt: str, *args: Any) -> None:   # quiet: one line for what was refused
            pass

        def handle_one_request(self) -> None:
            self._unread: Optional[int] = None   # the request's body still to be read; None: not looked at yet
            super().handle_one_request()

        def _length(self) -> int:
            """The body's length by its header; -1 when that is no length (or the body comes in chunks, which are not read)."""
            text = (self.headers.get("Content-Length") or "0").strip()
            return -1 if self.headers.get("Transfer-Encoding") or not (text.isascii() and text.isdigit()) else int(text)

        def _drain(self) -> None:
            """Reads and drops what is left of the request before it is answered. A refusal that left the body unread broke the
            connection under the client still sending it (the answer was lost), and on a connection that was kept the body
            was taken for the next request. One too long, or of no known length, is not waited for: the connection closes."""
            left = self._length() if self._unread is None else self._unread
            self._unread = 0
            if left < 0 or left > MOST_BODY:
                self.close_connection = True
                return
            try:
                self.connection.settimeout(10)   # a body that never comes does not hold the thread
                while left > 0:
                    piece = self.rfile.read(min(left, 65536))
                    if not piece:
                        break
                    left -= len(piece)
            except OSError:
                pass
            finally:
                self.connection.settimeout(None)
            if left > 0:
                self.close_connection = True

        def _send(self, code: int, body: Any = None, headers: Optional[Dict[str, str]] = None) -> None:
            self._drain()
            data = b"" if body is None else json.dumps(body, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
            self.send_response(code)
            if body is not None:
                self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(data)))
            if self.close_connection:
                self.send_header("Connection", "close")
            for k, v in (headers or {}).items():
                self.send_header(k, v)
            self.end_headers()
            if data:
                self.wfile.write(data)

        def _allowed(self) -> bool:
            if self.path.split("?", 1)[0].rstrip("/") != "/mcp":
                self._send(404, error(-32601, "The MCP endpoint is /mcp"))
                return False
            origin = self.headers.get("Origin")
            if origin and not _origin_ok(origin, origins):
                log("robotwin mcp: refused a request from %s" % origin)
                self._send(403, error(-32600, "Origin not allowed: %s" % origin))
                return False
            if expected is not None and not hmac.compare_digest(self.headers.get("Authorization", "").encode("utf-8"), expected):
                self._send(401, error(-32600, "A bearer token is required"), {"WWW-Authenticate": 'Bearer realm="robotwin"'})
                return False
            version = self.headers.get("MCP-Protocol-Version")
            if version and version not in PROTOCOLS:
                self._send(400, error(-32600, "Unsupported MCP-Protocol-Version: %s" % version))
                return False
            return True

        def do_POST(self) -> None:
            if not self._allowed():
                return
            length = self._length()
            if length <= 0 or length > MOST_BODY:
                self._send(413 if length > 0 else 400, error(-32600, "A JSON-RPC message of up to 16 MB is expected"))
                return
            text = self.rfile.read(length)
            self._unread = 0
            try:
                msg = json.loads(text.decode("utf-8"))
            except (ValueError, UnicodeDecodeError):
                self._send(400, error(-32700, "Parse error"))
                return
            sid = self.headers.get("Mcp-Session-Id")
            opening = isinstance(msg, dict) and msg.get("method") == "initialize"
            if opening:
                with guard:
                    if len(sessions) >= max_sessions:
                        self._send(503, error(-32603, "Too many sessions (%d); close one (DELETE) first" % max_sessions))
                        return
                    sid = secrets.token_hex(16)
                    sessions[sid] = (make(), threading.Lock())
            elif not sid:
                self._send(400, error(-32600, "The Mcp-Session-Id header is required (initialize first)"))
                return
            entry = sessions.get(sid)
            if entry is None:
                self._send(404, error(-32001, "Session not found: initialize again"))
                return
            mcp, lock = entry
            answers = []
            with lock:   # one simulator answers one call at a time
                for m in (msg if isinstance(msg, list) else [msg]):
                    a = mcp.handle(m)
                    if a is not None:
                        answers.append(a)
            if not answers:
                self._send(202)
                return
            self._send(200, answers if isinstance(msg, list) else answers[0], {"Mcp-Session-Id": sid} if opening else None)

        def do_GET(self) -> None:
            if self._allowed():
                self._send(405, error(-32600, "This server sends no stream: POST messages"), {"Allow": "POST, DELETE"})

        def do_DELETE(self) -> None:
            if not self._allowed():
                return
            with guard:
                entry = sessions.pop(self.headers.get("Mcp-Session-Id") or "", None)
            if entry is None:
                self._send(404, error(-32001, "Session not found"))
                return
            entry[0].close()
            self._send(200)

    httpd = ThreadingHTTPServer((host, port), Handler)
    httpd.daemon_threads = True

    def close_all() -> None:
        with guard:
            left = list(sessions.values())
            sessions.clear()
        for mcp, _ in left:
            mcp.close()

    httpd.close_sessions = close_all  # type: ignore[attr-defined]
    httpd.sessions = sessions  # type: ignore[attr-defined]
    return httpd


class _Launched:
    """A headless server started for this MCP session and its client, closed together."""

    def __init__(self, server, client):
        self.server, self.client = server, client

    def call(self, method: str, **params: Any) -> Any:
        return self.client.call(method, **params)

    def close(self) -> None:
        try:
            self.client.close()
        finally:
            self.server.close()


def main(argv: Optional[List[str]] = None) -> int:
    ap = argparse.ArgumentParser(prog="python -m robotwin.mcp", description="RobotWin Studio as an MCP server (stdio, or HTTP with --http).")
    ap.add_argument("--example", help="a ready-made world to load at the start (car, factory-cell, servo-arm …)")
    ap.add_argument("--world", help="a .rwworld or .rwproj file to load at the start")
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument("--no-firmware", action="store_true", help="run the boards without their programs")
    ap.add_argument("--server", help="the headless simulator to start (default: found as the client finds it)")
    ap.add_argument("--connect", metavar="HOST:PORT", help="use a running app or server instead of starting one")
    ap.add_argument("--token", help="the API token of the server given with --connect")
    ap.add_argument("--http", metavar="[HOST:]PORT", help="serve over streamable HTTP at /mcp instead of stdio (host 127.0.0.1 unless given)")
    ap.add_argument("--http-token", help="the bearer token HTTP clients must send (or ROBOTWIN_MCP_TOKEN); required off this computer")
    ap.add_argument("--allow-origin", action="append", default=[], metavar="ORIGIN", help="a browser origin allowed besides this computer's")
    ap.add_argument("--max-sessions", type=int, default=4, help="HTTP sessions at once, each with its own simulator (default 4)")
    a = ap.parse_args(argv)

    def connect():
        if a.connect:
            host, _, port = a.connect.rpartition(":")
            client = RobotWinClient(host=host or "127.0.0.1", port=int(port), token=a.token)
            if a.example or a.world:
                client.call("world.load", **({"example": a.example} if a.example else {"path": a.world}), seed=a.seed,
                            firmware=not a.no_firmware)
            return client
        server = launch(world=a.world, example=a.example, seed=a.seed, firmware=not a.no_firmware,
                        command=[a.server] if a.server else None)
        return _Launched(server, server.client())

    if a.http:
        host, _, port = a.http.rpartition(":")
        host = host.strip("[]") or "127.0.0.1"
        token = a.http_token or os.environ.get("ROBOTWIN_MCP_TOKEN")
        if host not in _LOOPBACK and not token:
            print("robotwin mcp: listening on %s needs a token (--http-token or ROBOTWIN_MCP_TOKEN)" % host, file=sys.stderr)
            return 2
        httpd = http_server(lambda: McpServer(connect), host, int(port), token, a.allow_origin, max(1, a.max_sessions))
        print("robotwin mcp: serving http://%s:%d/mcp" % (host, httpd.server_address[1]), file=sys.stderr, flush=True)
        try:
            httpd.serve_forever()
        except KeyboardInterrupt:
            pass
        finally:
            httpd.server_close()
            httpd.close_sessions()
        return 0

    McpServer(connect).serve()
    return 0


if __name__ == "__main__":
    sys.exit(main())
