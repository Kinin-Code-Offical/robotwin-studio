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
| Open a ready-made world, a file, or JSON; build and edit one | `world.load`, `world.edit`, `parts.list`, `parts.describe` | `world_load`, `api_call` |
| Take the parts of a KiCad, SPICE or Fritzing library, or a maker's own SPICE model | `parts.import` | `api_call` |
| See what is in it | `world.describe`, `object.list`, `machine.list` | `world_describe` |
| Put parts together by their faces and axes, and see what can still move | `world.edit` (`mate`, `mate_joint`), `world.mates` | `world_edit`, `world_mates` |
| Put a circuit's parts, its board and its wires together in 3D, and keep that assembly up to date with the circuit | `assembly.sync`, `assembly.add`, `assembly.remove`, `assembly.open`, `assembly.save` | `assembly_sync`, `assembly_add`, `assembly_remove`, `assembly_open`, `assembly_save` |
| Lay the ground, shape and paint it, put course pieces on it | `world.edit` (`terrain`, `ground`, `add_prop`), `terrain.describe`, `terrain.sample` | `world_edit`, `world_terrain`, `world_terrain_at` |
| How much of their life the wearing parts used: rolling bearings' L10 | `world.life` | `world_life` |
| A fit's limits, a dimension chain's gap (worst case, RSS, Monte Carlo, thermal growth), a screw's preload, a contact's heat conductance | `assembly.fit`, `assembly.tolerance`, `assembly.bolt`, `assembly.contact` | `assembly_fit`, `assembly_tolerance`, `assembly_bolt`, `assembly_contact` |
| Act and observe in one call | `sim.step` with `actions` and `observe` | `sim_step` |
| Read sensors (a camera as a picture) and drive actuators | `sensor.read`, `actuator.set`, `pin.write` | `sensor_read`, `sim_actuator` |
| Try another way from the same point | `sim.checkpoint`, `sim.checkpoint_restore` (to the bit, in milliseconds), `sim.checkpoint_diff` | `checkpoint_save`, `checkpoint_restore`, `checkpoint_diff` |
| Train for the real robot: masses and friction drawn anew every episode | `world.reset {randomize: {mass, friction}}` | `sim_reset` |
| Hear events without polling | `events.subscribe` (pushed while steps run), `events.poll` | `sim_events` |
| Record a run and read every channel | `analysis.run`, `analysis.channels`, `analysis.channel` | `analysis_run`, `analysis_channels`, `analysis_plot` |
| Look at the run | `analysis.frame`, `analysis.video`, `render.frame` | `render_replay`, `render_video`, `render_view` |
| Read what happened first, in a few lines | `analysis.summary` (failures with their likeliest cause, warnings, limits passed) | `analysis_summary` |
| Get its reports | `analysis.report`, `analysis.export` (HTML or JSON) | `report_analysis`, `report_export` |
| Run an experiment | `experiment.run` | `experiment_run` |
| Answer a question about a world in one call: a recorded run, what happened, how far it can be trusted, a summary | `analysis.run`, `analysis.findings`, `analysis.reliability`, `analysis.summary` | `analysis_investigate` |
| Find out why an experiment failed, or set two side by side | `experiment.diagnose`, `experiment.result` | `diagnosis_experiment`, `experiment_compare` |
| Record sensors on one clock with the ground truth | `sensors.record` | `sensor_record` |
| Fuse GPS and IMU, added ones or the robot's own modules, with an extended Kalman filter and see its error | `fusion.ekf` | `sensor_fusion` |
| Map a room with 2D SLAM from a LiDAR, an added one or the robot's own module, and see the map's error | `fusion.slam` | `sensor_slam` |
| Put a real board in the loop over its serial line | `hil.connect` | `hardware_connect` |
| Follow a real robot live: its ROS 2 joint states beside the simulated ones | `twin.shadow`, `twin.status` | `hardware_twin`, `hardware_twin_status` |
| Hand the world to another tool as an FMI 2.0 FMU | `world.export_fmu` | `world_export_fmu` |
| Hand a circuit to another tool as an FMI 2.0 or 3.0 FMU | `circuit.export_fmu` | `circuit_export_fmu` |
| The real boards in the loop, round trip and losses | `hil.status` | `hardware_status` |
| Take a real board out of the loop | `hil.disconnect` | `hardware_disconnect` |
| The computer's serial ports | `hil.ports` | `hardware_ports` |
| A PLC's program: its text, rungs or networks, its variables and what does not build | `plc.program` | `world_plc_program` |
| Load a program into a running PLC, or try whether it builds | `plc.load` | `world_plc_load` |
| The blocks and cells a PLC's drawing is made of | `plc.blocks` | `world_plc_blocks` |
| Put a real PLC in a world PLC's place over Modbus TCP | `modbus.client` | `hardware_plc` |
| The real PLC's link: polls, errors, outputs | `modbus.client_status` | `hardware_plc_status` |
| Take the real PLC out | `modbus.client_stop` | `hardware_plc_stop` |
| Keep the run to the wall clock | `sim.realtime` | `sim_realtime` |
| Follow a task file's episodes (reward, success, failure) | `task.open`, `task.status`, `task.close` | `sim_task`, `sim_task_status`, `sim_task_close` |
| Set a real robot's recording beside the simulation (offset, error, lag, verdict) | `analysis.compare` | `validation_recording` |
| Draw a channel with a measurement, a formula and its runs' band; their errors | `analysis.overlay` | `analysis_overlay` |
| Keep an analysis in a file; answer from a kept one with nothing run again | `analysis.save`, `analysis.open` | `analysis_save`, `analysis_open` |
| Find the world's parameters closest to a real recording, with their errors | `analysis.calibrate` | `analysis_calibrate` |
| Make labelled training pictures (COCO, YOLO, NumPy) with the light, camera and colours varied | `dataset.generate` | `render_dataset` |
| Read a sampled experiment as Monte Carlo: success rate and interval, critical parameters, spreads | `experiment.uncertainty` | `experiment_uncertainty` |
| Write a regression test (world, experiment, pytest) from a failed run | `experiment.regression` | `experiment_regression` |
| Find why a failed run's fault happened: its chain of events and the certain cause | `experiment.cause` | `diagnosis_cause` |
| What each result of a run is worth: its method, its uncertainty, its class | `analysis.trust` | `validation_trust` |
| What the engine's methods were checked against | `validation.list` | `validation_cases` |
| Write an engineering report of the last analysis (HTML, Markdown, PDF, JSON) | `report.build` | `report_build` |
| Compare two experiments' runs at the same moment and draw the difference | `experiment.diff` | `experiment_diff` |
| Write the results as data files at a level (CSV, JSON, Parquet, VTU, STL, glTF) | `analysis.data` | `analysis_data` |
| Run experiments in the background with a budget; pause, resume, cancel, estimate | `experiment.start`, `experiment.status`, `experiment.estimate` | `experiment_start`, `experiment_status`, `experiment_estimate` |
| A material's or model's numbers from a laboratory curve | `material.calibrate` | `analysis_material` |
| Change a board's code, build it, test it in the world | `firmware.build` (messages by line), then `experiment.run` (`junit.xml`) | `firmware_build`, `experiment_run` |
| Train a policy on a task written as JSON (world, observations, actions, reward, success) | Python `robotwin.task.load_task`, `evaluate`; `task_experiment` writes it as an experiment | – |
| Find the best design values within bounds and criteria | `experiment.optimize` | `optimization_run` |
| See which solver is slow | `sim.profile` | `sim_profile` |
| Know the shape of every reading, action and event (versioned JSON Schema) | `api.schema`, `hello {schema_version}` | resource `robotwin://api/schema` |
| Build a circuit pin to pin, check it, run and save it | `circuit.new`, `circuit.edit`, `circuit.netlist`, `circuit.run`, `circuit.save` | `circuit_build`, `circuit_run` |
| Check a circuit's electrical rules, set their severities, accept a marker with its reason | `circuit.erc`, `circuit.edit` | `circuit_erc`, `circuit_build` |
| Find what is wrong with a circuit or a run and what to do about it; put new parts in for those that burnt | `circuit.diagnose`, `circuit.part`, `circuit.repair` | `circuit_diagnose`, `sim_repair` |
| See where a circuit's energy goes and how long its battery lasts | `circuit.energy` | `circuit_energy` |
| See whether each part got the supply its data sheet asks for, and when it dipped | `circuit.supplies` | `circuit_supplies` |
| Keep a design's alternatives, choose one, run them side by side | `circuit.variants`, `circuit.compare_variants`, `circuit.edit` | `circuit_variants`, `circuit_compare_variants`, `circuit_build` |
| Make a circuit a vehicle, place its sensors, boards and motors on it, joint an arm or a gripper to it | `circuit.vehicle`, `circuit.edit` | `circuit_vehicle`, `circuit_build` |
| List the parts to buy with sources and prices, write a supplier's order file | `circuit.bom`, `circuit.edit` | `circuit_bom`, `circuit_build` |
| Split a circuit over several sheets, joined by the sheets' pins | `circuit.edit`, `circuit.netlist` | `circuit_build` |
| Number the parts, put notes, tables and drawings on the sheet, give nets their class | `circuit.edit`, `circuit.drawings` | `circuit_build`, `circuit_drawings` |
| Lay out a board and set its layers, rules, net classes and drawings; read back what lies on it | `pcb.layout`, `pcb.edit`, `pcb.items`, `pcb.settings` | `pcb_layout`, `pcb_edit`, `pcb_items`, `pcb_settings` |
| Check and measure a board: rules, readiness for the fab, lengths and delays, impedance | `pcb.drc`, `pcb.readiness`, `pcb.report`, `pcb.impedance` | `pcb_drc`, `pcb_readiness`, `pcb_report`, `pcb_impedance` |
| Put an oscilloscope or a multimeter on a running circuit: waveform, frequency, duty, spectrum, decoded UART, I²C or SPI | `scope.set`, `scope.read`, `meter.set`, `meter.read` | `circuit_scope`, `circuit_scope_read`, `circuit_meter`, `circuit_meter_read` |
| A circuit's frequency response and noise: density at the output and at the input, RMS, which part makes it | `circuit.ac`, `circuit.noise` | `circuit_ac`, `circuit_noise` |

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
