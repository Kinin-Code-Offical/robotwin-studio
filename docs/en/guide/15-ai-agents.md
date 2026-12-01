# 15. AI agents

RobotWin Studio runs without its window for a program or an AI agent: the same circuit, firmware, physics and sensors as
the app, driven over a JSON-RPC API (`RobotWin.Headless`, or the app with `--api`), from Python, or through an MCP server
for AI assistants. An agent sees the whole simulation, acts on it, runs experiments on it and gets every result in a form
it can read: numbers, pictures, video, reports and test results.

## Two ways in

- **An AI assistant (MCP):** `python -m robotwin.mcp` serves RobotWin over the Model Context Protocol (stdio, the Python
  package alone). In the assistant's configuration:

  ```json
  {"mcpServers": {"robotwin": {"command": "python", "args": ["-m", "robotwin.mcp", "--example", "kagit-dusurme"]}}}
  ```

  An assistant on another computer reaches it over HTTP: `python -m robotwin.mcp --http 0.0.0.0:8765` with a token
  (`--http-token` or `ROBOTWIN_MCP_TOKEN`), the endpoint `http://HOST:8765/mcp`, each client its own simulator.

- **A script or an agent of your own:** `from robotwin import launch` starts a headless server in its own process and
  gives a client; every API method is `sim.call("method", ...)`, the common ones have their own Python methods. The
  methods are listed in [the API reference](../../API.md).

## A whole experiment without the app

`python/examples/paper_drop.py` is the pattern: load a world, run a designed experiment judged by criteria, record one run,
write one HTML page with the verdict, every run, the replay as a moving picture and the charts.

```python
from robotwin import launch

with launch(example="kagit-dusurme", firmware=False, extra_args=["--workdir", out]) as server, server.client() as sim:
    result = sim.experiment(spec, out=out + "/experiment")        # verdict, every run, junit.xml
    sim.analysis(seconds=5, accuracy="fast", rate=100)            # one run recorded as the render does
    sim.export(out + "/report.html", video={"fps": 20})           # verdict + video + charts in one page
```

The experiment (`spec`) names what varies (`factors`), how often (`repeats`, each with its seed) and what is measured
(`metrics`): a body's position, speed, tilt or temperature, a node's voltage, a machine's quantity, reduced to one number
(`final`, `max`, `mean`, a moment such as `time <= 0.01`, a `period`), with the range a run must meet (`accept`) and the
value theory gives (`theory`). See [13. Experiments](13-experiments.md).

The MCP server also offers resources an assistant reads by itself: the running API's methods with their parameters
(`robotwin://api/methods`) and, from a source checkout, this guide, the API reference, the experiments guide, the paper-drop
example and the benchmarks. Its two prompts start a whole task: `experiment` answers a question with an experiment and a
report with its video, `diagnose` reproduces a problem, finds its cause and tests a fix from a saved state.

## What an agent can do

| Need | API | MCP tool |
| --- | --- | --- |
| Open a ready-made world, a file, or JSON; build and edit one | `world.load`, `world.edit`, `parts.list` | `load_world`, `call` |
| See what is in it | `world.describe`, `object.list`, `machine.list` | `describe_world` |
| Act and observe in one call | `sim.step` with `actions` and `observe` | `step` |
| Read sensors (a camera as a picture) and drive actuators | `sensor.read`, `actuator.set`, `pin.write` | `read_sensors`, `set_actuator` |
| Try another way from the same point | `sim.snapshot`, `sim.restore` (to the bit) | `save_state`, `restore_state` |
| Train for the real robot: masses and friction drawn anew every episode | `world.reset {randomize: {mass, friction}}` | `reset` |
| Hear events without polling | `events.subscribe` (pushed while steps run), `events.poll` | `events` |
| Record a run and read every channel | `analysis.run`, `analysis.channels`, `analysis.channel` | `run_analysis`, `list_channels`, `plot_channels` |
| Look at the run | `analysis.frame`, `analysis.video`, `render.frame` | `render_replay`, `replay_video`, `render_view` |
| Read what happened first, in a few lines | `analysis.summary` (failures with their likeliest cause, warnings, limits passed) | `run_summary` |
| Get its reports | `analysis.report`, `analysis.export` (HTML or JSON) | `analysis_report`, `export_report` |
| Run an experiment | `experiment.run` | `run_experiment` |
| Set a real robot's recording beside the simulation (offset, error, lag, verdict) | `analysis.compare` | `compare_recording` |
| Change a board's code, build it, test it in the world | `firmware.build` (messages by line), then `experiment.run` (`junit.xml`) | `build_firmware`, `run_experiment` |
| Train a policy on a task written as JSON (world, observations, actions, reward, success) | Python `robotwin.task.load_task`, `evaluate` | – |
| Find the best design values within bounds and criteria | `experiment.optimize` | `optimize_design` |
| See which solver is slow | `sim.profile` | `solver_profile` |
| Know the shape of every reading, action and event (versioned JSON Schema) | `api.schema`, `hello {schema_version}` | resource `robotwin://api/schema` |
| Build a circuit pin to pin, check it, run and save it | `circuit.new`, `circuit.edit`, `circuit.netlist`, `circuit.run`, `circuit.save` | `build_circuit`, `run_circuit` |

## Good habits for an agent

- **Seeds make runs repeatable:** the same world, seed and calls give the same run to the bit. Name the seed in
  `world.load` and keep it in what you report.
- **Branch with snapshots, not reloads:** `sim.snapshot` before a decision, `sim.restore` to try the other one. A restore
  takes as long as getting there did.
- **Key on codes, not wording:** every event has a permanent `code` (`events.codes` lists them); its message is for people.
- **Judge with criteria and theory:** put `accept` and `theory` on every metric; the experiment's `passed`, `junit.xml` and
  the report's verdict then say it, instead of numbers to compare by hand.
- **Keep runs fast:** `sim.profile` names the solver that holds a run back; a recording with `accuracy: "fast"` steps as the
  experiment's runs do.
- **Files stay in the workspace:** a server reads and writes only under its `--workdir`; give paths inside it.
- **Check against the benchmarks:** `python benchmarks/run.py` runs worlds with expected results and theory; a change that
  breaks one shows there first.
