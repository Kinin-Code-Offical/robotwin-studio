# Automation API

RobotWin Studio ships a **headless, deterministic simulation runner** and a local **JSON-RPC API server**
so it can be scripted for academic robotics, ROS 2, autonomous-vehicle / UAV work and robot learning:

- the circuit, the boards' real firmware (ATmega328P emulation, ESP32 HAL model) and the mechanics are
  advanced in lockstep with the app's exact slicing; same seed + same commands ⇒ bit-identical runs;
- runs are as fast as the CPU allows (RTF ≫ 1 for most scenes), resettable, and many instances run in
  parallel as separate processes;
- sensors are read by name (ultrasonic parts, encoders, vehicle line/obstacle mounts, plus virtual IMU,
  GPS, odometry, 2D/3D LiDAR, RGB/depth cameras, range and line sensors attachable to any object);
- actuators can be commanded at three levels: **pins** (the client replaces the firmware), **drivers**
  (PWM duty of motor-driver channels / ESCs) and **joints** (ideal DC-motor voltage, speed, torque, servo angle);
- vehicles: differential-drive helper, quadcopter arming / throttle / attitude / altitude-hold setpoints;
- circuit introspection: node voltages, per-part currents, temperatures and failures, raw solver signals;
- serial in/out per board, firmware replacement, events (part failures, crashes, impacts, warnings).

## Quick start (Python)

```python
from robotwin import launch

with launch(example="car", seed=1) as server:            # a headless server in its own process
    sim = server.client()
    sim.add_sensor("lidar", name="scan", object="O1", offset=[0, 0, 0.05])
    sim.add_sensor("odometry", name="odom", object="O1")
    sim.drive(0.2, 0.0)                                   # 0.2 m/s forward
    r = sim.step(dt=0.01, steps=100, observe=["scan", "odom"])
    print(r["time"], r["rtf"], r["observation"]["odom"]["position"])
    sim.reset(seed=1)                                     # same seed → the same run
```

Connect to a running server with `RobotWinClient("127.0.0.1", 5555)`. Reinforcement learning (`RobotWinEnv`, Gymnasium compatible), parallel environments and imitation learning are described in [`python/README.md`](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/python/README.md).

## Without the Python client

The protocol is plain JSON lines over TCP, so any language works. PowerShell:

```powershell
$c = [System.Net.Sockets.TcpClient]::new("127.0.0.1", 5555)
$s = $c.GetStream(); $w = [System.IO.StreamWriter]::new($s); $r = [System.IO.StreamReader]::new($s)
$w.WriteLine('{"jsonrpc":"2.0","id":1,"method":"world.load","params":{"example":"car"}}'); $w.Flush(); $r.ReadLine()
$w.WriteLine('{"jsonrpc":"2.0","id":2,"method":"sim.step","params":{"dt":0.01,"steps":100,"observe":["pose:O1"]}}'); $w.Flush(); $r.ReadLine()
```

## How it fits together

```mermaid
flowchart LR
    P["Your code<br/>Python, ROS 2, C#, PowerShell…"] -- "JSON-RPC 2.0<br/>one JSON per line over TCP" --> S["API server<br/>RobotWin.Headless or RobotWinStudio.exe --api"]
    S --> R["WorldRunner / VehicleRunner"]
    R --> F["Firmware<br/>ATmega328P, ESP32"]
    R --> C["Circuit solver"]
    R --> M["World physics<br/>bodies, air, gas, heat"]
    R --> RA["Radio medium<br/>ESP32 ↔ controllers"]
    R -- "observation, events" --> S
    S -- "result" --> P
```

## Starting a server

| Command | What it does |
|---|---|
| `RobotWin.Headless --api 5555` | Cross-platform headless server (.NET 10, Windows/Linux/macOS). On Windows with MSVC (Visual Studio Build Tools, Desktop development with C++) ESP32, Pico and STM32 boards run their code as in the app, their builds kept in `%LOCALAPPDATA%/RobotWin/build`; without it, or on Linux and macOS, they idle and an event says why. An Uno's or a Nano's sketch that comes as source only (no HEX) is built with arduino-cli as the app builds it: the installed app's compiler and AVR core, or the one given (`--arduino-cli`, `ROBOTWIN_ARDUINO_CLI`) or installed (Arduino CLI, the PATH); its HEX is kept in `%LOCALAPPDATA%/RobotWin/build/avr` and a sketch that fails is not built again; without a compiler the board idles and an event says why. |
| `RobotWin.Headless --api 0 --example car --parent-pid 1234` | Free port, preloaded example; prints `ROBOTWIN_API_READY port=<n>`; exits with its parent. |
| `RobotWin.Headless --run 5 --world robot.rwworld [--dt 0.01] [--seed 3]` | Batch run, JSON report on stdout with `build` (version, commit, platform, runtime) (exit code 4 if the solver halted, 5 if a part or a machine failed, such as a PLC in STOP). |
| `RobotWinStudio.exe --api 5555 [--world f.rwworld]` | The app itself, windowless: world bodies come from the app's 3D models (identical physics to the UI), ESP32 sketches are compiled with the app's MSVC settings. |
| `RobotWinStudio.exe --bake-geometry f.rwworld [--out g.json]` | Writes the app's body geometry beside the world (`f.rwworld.geometry.json`); the headless tool picks it up automatically. |

Common options: `--seed N`, `--no-firmware`, `--firmware-dir DIR` (for `builtin:` hex files),
`--host ADDR --allow-remote` (non-loopback), `--token T`, `--workdir DIR`, `--compute auto|cpu|gpu` (where an analysis's airflow and
rays run: the GPU through Direct3D 11 on Windows, as in the app; the CPU elsewhere; `--compute-info` names the device). Build the tool with
`dotnet build tools/RobotWin.Headless -c Release` (output in `builds/RobotWin.Headless/Release/net10.0/`).

**In a container.** The repository's `Dockerfile` builds the headless tool for Linux x64 on its own .NET:

```bash
docker build -t robotwin-headless .
docker run --rm -p 5555:5555 robotwin-headless                     # the API; its token is on the ready line
docker run --rm robotwin-headless --run 2 --example car            # a batch run, the JSON report on stdout
docker run --rm -v "$PWD:/work" robotwin-headless --experiment /work/sweep.json --out /work/results
```

The API listens on every address inside the container and asks for its token; it reads and writes files only under `/work`.
CI builds the image and runs it on every push.

## Security

- **A token by default.** A server makes a token for its run unless `--token T` gives one, and prints it in its ready line
  (`ROBOTWIN_API_READY port=5555 ... token=…`); a client sends `hello {"token": "…"}` before anything else (the Python
  `Server` does it for you). `--no-token` turns it off, on a loopback address only.
- **Files stay in a workspace.** `world.load`, `geometry`, `world.save`, `world.export_geometry` and `firmware.set` take paths
  inside `--workdir` (default: the folder the server was started in), relative ones from it, each with its own extension.
- **Bounded requests.** A line is at most 32 M characters, a batch at most 256 requests, one `sim.step` at most 300 s on
  the wall clock (it then returns with `"truncated": true`); at most 16 clients at once. A connection whose first line is
  not a JSON object or array (an HTTP request from a web page, say) is closed unread. A method's error is always an
  answer, never the server's end.
- **Worlds' network servers stay local.** A world loaded through the API serves Modbus TCP and OPC UA on 127.0.0.1 only,
  unless the server itself was started with `--allow-remote`.

## Wire protocol

JSON-RPC 2.0 over TCP, **one JSON value per line** (UTF-8, `\n`). Requests may be batched (a JSON array).
Notifications (no `id`) get no reply. Non-finite numbers are sent as `null` (e.g. a LiDAR beam with no return).
Requests from all connections are executed one at a time in arrival order, except three light ones that another
connection gets answered at once while a step runs: `ping`, `sim.status` (the running step's status, left every 50 ms,
with `stepping: {done, of}`) and `sim.cancel` (stops the running step after its current slice; its result then has
`"cancelled": true`).

```text
→ {"jsonrpc":"2.0","id":1,"method":"world.load","params":{"example":"car","seed":7}}
← {"jsonrpc":"2.0","id":1,"result":{"kind":"world","title":"Araba","objects":[...],...}}
→ {"jsonrpc":"2.0","id":2,"method":"sim.step","params":{"dt":0.01,"steps":50,"actions":[{"drive":{"v":0.2,"w":0}}],"observe":["O2.encoder","pose:O1"]}}
← {"jsonrpc":"2.0","id":2,"result":{"time":0.5,"steps":50,"rtf":1.8,"observation":{...},"failed":[],"halted":false}}
```

Error codes: `-32700` parse error, `-32600` invalid request, `-32601` unknown method, `-32602` bad
params, `-32603` internal, `-32001` nothing loaded, `-32002` not found, `-32003` unsupported in this mode,
`-32004` unauthorized.

Every error carries `data`: `reason`, a stable English word for programs (`parse_error`, `invalid_request`,
`unknown_method`, `invalid_param`, `invalid_data`, `invalid_world`, `not_loaded`, `unsupported`, `unauthorized`,
`outside_workspace`, `no_firmware`, `circuit_error`, `internal`, `invalid_state` (a step left a body not a finite number: the bodies are back at the last good step, the message names the body, the deepest contact and the most open joint, and every later step answers the same until the world is loaded again), or `unknown_<kind>` for a thing that is not there:
`unknown_object`, `unknown_sensor`, `unknown_board`, `unknown_pin`, `unknown_part`, `unknown_actuator`,
`unknown_machine`, `unknown_body`, `unknown_file`, `unknown_observation`); `param`, the parameter at fault, when
there is one (`steps`, `actions[1].pin` …); and `time`, the simulated time, when the request had already changed the
simulation. It also carries `received`, what was sent for that parameter; `suggestions`, the likely meant values when the error knows them (a material, a liquid, a part, a parameter name: `waterr` → `water`); `world_modified`, true only when the request had already changed the simulation (then `time` says when); and `recoverable`, true unless the server itself failed: the session goes on as it was. Messages are English and for people; programs read `reason`.

A world body's parameters (`world.edit` `params`) are checked as the physics reads them: a name a slip away from one it reads is refused (`unknown_param`, `cloth.cellz` → `cloth.cells`), a liquid's or open water's name must be one there is (`unknown_liquid`), and a counted or sized one within its range (`out_of_range`: `cloth.cells` 2 … 80, `flex.segments` 2 … 40 …); a name far from every one is kept and listed in the result's `warnings`. `collision.shape` takes `none`, `hull`, `box` or `pieces` (`unknown_collision_shape` otherwise): how a part with a model collides, `none` for any part; `collision.assembly` takes `off`: the parts joined to this one do not collide with one another.

```text
← {"jsonrpc":"2.0","id":3,"error":{"code":-32602,"message":"'steps': expected a whole number","data":{"reason":"invalid_param","param":"steps","received":2.5,"world_modified":false,"recoverable":true}}}
```

**All or nothing.** A request checks all its parameters, looks up its observation names and tries its actions
without effect before it changes anything: `sim.step`, `world.reset` and `world.load` that answer with an error
have not moved the time, applied an action, reset or replaced the world. **Numbers are JSON numbers:** finite (no
`"3"`, no `true`, no `Infinity`), whole where a count is meant (`steps`, `seed`, `max`: `2.5` is refused, not
rounded), within a sensible range (a position within ±100 km, `dt` within 1 µs … 10 s, a motor voltage within
±1000 V). Switches take only `true` and `false`. `world_json` is read strictly: a field a world does not have, or a
value of the wrong kind, is an error that names it. A batch is not all or nothing: its requests run one by one and
each answers on its own.

Units: SI (m, s, rad, V, A, °C); `rpy_deg`/`angle` in degrees where named so. Frames: world Z-up,
x forward / y left / z up for bodies and sensors (ROS REP-103). Quaternions are `[x, y, z, w]`.

## Timing model

`sim.step {dt, steps}` advances `steps × dt` simulated seconds. Internally each `dt` is cut into the app's
lockstep slices (1 ms; 50 µs with an ATmega328P; 100 µs with an ESP32): firmware → circuit solver
(adaptive, `max_step` default 2e-4 s like the app) → mechanics (1 ms fixed steps). The reply reports the
wall time and the real-time factor of that call; `sim.status` has running averages. `pace: 1.0` locks the
call to wall-clock time (0.5 = half speed). Typical RTF on a desktop CPU: micro quadcopter ≈ 15–30×, analog
line follower ≈ 14×, two-wheel world car ≈ 1.7× (world physics, 16 solver iterations), Arduino robot with
firmware ≈ 0.8× (cycle-accurate AVR emulation). Use more processes for throughput.

The mechanics move in whole 1 ms steps: what a call's `dt` leaves over waits for the next call, so a pose is the
mechanics' last whole step (`sim.status` gives its time as `mechanics_time`, at most 1 ms behind `time`), and the same
total time gives the same poses however it is cut into calls.

## Modes

* **World** (`.rwworld`, or `example` with the name of one of the World page's ready-made worlds): sandbox worlds of the
  World page. Objects have ids `O1`, `O2` …; components with a moving port (motor shaft, servo horn) are actuators; boards
  are programmable. The names are the app's template names, every one of them: `empty`, `two-boards`, `servo-arm`, `z-axis`, `displays`, `car`, `sonar`, `motor-wheel`, `production-line`, `factory-cell`, `scara-cell`, `prop-stand`, `mini-drone`, `esp32-quad`, `shell-box`, `motor-glider`, `glider`, `mecanum`, `lights`, `esp32-mdns`, `esp32-internet`, `hydraulic-press`, `esp32-espnow`, `esp32-neopixel`, `trafik-isigi`, `ps5-car`, `kapali-gezgin`, `ps5-plane`, `water-rocket`, `sugar-motor`, `solid-rocket`, `surfaces`, `containers`, `su-bardagi`, `esnek-govdeler`, `buhar-kapak`, `sarkac`, `kagit-dusurme`, `su-alti-robotu`, `line-follower`, `sensor-rover`, `camera-line`, `wind-lab`, `arazi-parkuru`, `kapali-atolye`; `hello` lists them.
  A layout that reads a part's 3D model (a motor's shaft, a pack's body) takes the numbers the core holds for that model.
  `line-follower` is also the name of a built-in vehicle (below), which it opens; `"world": true` opens the app's
  line-follower world instead.
* **Vehicle** (`.rwproj` with a Montaj-page assembly, or `example: "line-follower" | "obstacle-avoider" | "quadcopter"`):
  the robot car / quadcopter of the schematic simulation with its arena. The body is object `vehicle`;
  built-in sensors `odom`, `imu`, `gps` plus one per mounted sensor (by refdes).
* **Circuit** (`.rwproj` without a robot assembly): the Circuit page's simulation with its boards' code (the project's
  compiled HEX for Unos / Nanos, its sketches for ESP32s). No objects or actuators; pins, nets, serial, sensors and
  `circuit.*` work as in the other modes.

## Method reference

### Session

| Method | Params | Result |
|---|---|---|
| `hello` | `token?`, `schema_version?` (the schema version a client was written for) | name, `api_version` ("1.0"), what is running (`version`, `commit`, `platform`, `runtime`: record them with a result to repeat it), backend (`headless`/`studio`), sensor types, examples, `schema_version`; with `schema_version` asked, `schema_compatible` (the same major version) and `schema_note` |
| `api.schema` | `def?` (one definition: `sensor_reading`, `reading_lidar`, `observation`, `action`, `event`, `step_result` …) | the JSON Schema (2020-12) of the sensors' readings, the observations, the actions, the events and `sim.step`'s answer, with its `version`; published as [`schema/robotwin-api.schema.json`](schema/robotwin-api.schema.json). A field added raises the minor version, one taken away or renamed the major; a client ignores fields it does not know |
| `api.schema` `{method}` | `method` | a method's params as JSON Schema 2020-12, read from its signature (`type`, `enum`, `default`, `required`, `x-instead-of`), its result's description, and `checked` (whether its parameter names are checked) |
| `api.openrpc` | – | the OpenRPC 1.3 document of every method, for client generators |
| (every method) | | a parameter name a slip away from one of the method's ("durationn") is refused with it (`suggestions`); one far from all of them is answered, the result's `warnings` saying it was not used; a number out of its range says it in `expected` {type, min, max} |
| `ping` | – | `"pong"` |
| `methods` | – | `{method: help}` |
| `shutdown` | – | `true`; the process exits |

### World

| Method | Params | Result |
|---|---|---|
| `world.load` | one of `path` (.rwworld / .rwproj), `example`, `world_json`, `world_data` (a .rwworld in base64: its terrain and embedded designs with it, which `world_json` leaves out), `project_data` (a .rwproj in base64); `seed`=0, `firmware`=true, `start`=`steady` (`rest`: the circuit powered up at t = 0, every capacitor empty, as a real one; `steady`: from its DC operating point), `isolate_scripts`=false (the world's C# scripts run in a process of their own, held to 1 GB and, on Windows, at low integrity: they cannot write the user's files, one that does not return in 5 s is stopped; where that process cannot be had they do not run and the event `script_isolation_failed` says why), `network`=false (the world's Modbus TCP and OPC UA servers open while it runs, on the addresses and ports their modules give: a PLC or SCADA program reads and drives them as real modules), `max_step`=2e-4, `rel_tol`=1e-3, `damage`=true, `mode`=`accurate` (`fast`: as `sim.mode`), `geometry` (baked JSON path), `cable_ropes`=false (without a baked geometry, plug the cables in at the core's pin places and run them as ropes), `world`=false (with `example`: the app's world of a name a built-in vehicle shares), `environment` (world mode: `{track: "oval"\|"eight"\|"none", track_scale, friction, gravity, ambient_c, humidity (0 … 1; 0 by default), and any other world setting an experiment can vary in snake_case or as named (air_density, wind_x, wind_y, wind_z, gust, floor_material …; a mistyped one is refused), obstacles: [{x, y, size_x, size_y, height}], clear_obstacles}`), `arena` (vehicle mode: `oval`, `eight`, `obstacles`, `empty` …), `sensors` (list of `sensor.add` params) | same as `world.describe` |
| `parts.list` | `query?`, `category?`, `max`=200 | what can be added: the catalogue's ready parts (a TT motor, a 4×AA pack) and its bare parts, `[{id, name, category, part, pins[]}]` |
| `world.edit` | `ops`: a list of edits (below), at most 500 | `{ids, world}`: the id each edit made or touched, and `world.describe`. All of them or none: an edit that fails leaves the loaded world as it was; when they all take, the world is built again from its start with the load's settings (seed, firmware, solver) |
| `edit.undo`, `edit.redo` | – | the last edit (`world.edit`, `circuit.edit` or `pcb.edit`, `model.edit`) taken back or done again, as many as 50 `{undone \| redone, left, world?}`; `world.undo` and `world.redo` are the same. Every edit method also takes `dry_run`: checked as a whole, nothing applied, and `world.edit` says what it `would` add, remove and change |
| `world.reset` | `seed?`, `randomize?: {position: σ m, yaw_deg: σ, mass: spread, friction: spread, sensor_noise: spread, action_latency_ms: ms or [low, high]}`, `observe?: [names]` | `{time: 0, seed, randomized?, observation?}` — rebuilds circuit, firmware and physics; added sensors stay; actuator commands are cleared. In a world, `mass` (0 … 0.9) draws every free object's mass and `friction` the floor's within ± that share of the world as loaded, from the seed (the same seed, the same world; for domain randomization), `sensor_noise` draws every added sensor's noise (σ) the same way, in a vehicle too; `action_latency_ms` makes every `sim.step` action arrive that long after it is sent (a number, or drawn within [low, high]), the step split where it arrives; `randomized` gives the draws (`mass_kg` by object, `friction`, `sensor_noise` by sensor, `action_latency_ms`); a reset without them puts the world back as loaded |
| `project.map` | `folder`, `depth`=3 | `{folder, documents: [{path, kind, title, modified, unreadable, used_in, uses}]}`: the folder's RobotWin documents (project, model (a Parça document), world, part, library, analysis, recording) and, for a project, the worlds that use it (`used_in`), for a world, the projects it holds (`uses`), each `{world, project, as: robot \| board, name, state}` |
| `project.validate` | `path` (a .rwproj, .rwworld, .rwpart, model file or a folder), `depth`=3 | the documents opened with the app's own loaders, and what would not open whole and editable: `{documents, errors, warnings, clean, issues[{document, severity, code, subject, detail}]}`. Errors `unreadable`, `unknown_part` (the app shows an empty box it cannot edit), `broken_link` (a joint, cable or sensor on no object), `missing_file` (a model or a robot's project not there), `missing_field`, `duplicate` (two parts with one reference), `erc` (the circuit's electrical-rule errors); warnings `out_of_date` (a robot's project changed since it was placed), `no_firmware` |
| `world.links` | – | `{robots: [{id, name, path, state, objects, overrides: [{object, field, robot, now}]}], boards: [{design, name, path, state, objects}]}`: the robots placed from projects and the boards placed on their own, `state` `up_to_date`, `source_changed`, `source_missing` or `source_unreadable` (the project read again from `path`) |
| `world.describe` | – | `kind`, `title`, `environment` (incl. track `start` [x, y, yaw] and `light`: sun_elevation_deg, sun_azimuth_deg, sun_lux, ambient_lux, room_light, exposure_ev100), `objects` (id, name, kind, part, pose, geometry: shape/min/max/mass/port/sensor; a scene light's `light`: kind, lumens or lux, kelvin, range_m, angle_deg, inner_pct, on), `joints`, `cables`, `boards`, `actuators`, `sensors` (vehicle mode: `vehicle` block with type, mass, dimensions) |
| `world.life` | – | `parts` [{`object`, `name`, `material`, `damage` (the worst point's Miner sum; at one the part parts), `cycles`, `peak_mpa`, `floor_mpa` (what wears it at all), `point`, `normal`, `area_mm2` (its worst section), `life_h`, `seconds`}] (the rigid parts a load that comes and goes wears, while `environment.fracture` is on); `flex` [{`object`, `name`, `material`, `damage` (the worst fibre's Miner sum), `section` (0 the clamp), `corner`, `cycles`, `life_h`, `seconds`}] (a flexible body's fibres counted by rainflow as it moves); `linear_bearings` [{`joint`, `part`, `name`, `c_n` (for 50 km), `c0_n`, `travel_m`, `load_n` (across the rod), `mean_load_n`, `damage`, `life_km`, `life_h`, `static_safety`}] (ISO 14728-1: (C/P)³ × 50 km); `bearings` [{`joint`, `part`, `name`, `c_n`, `c0_n` (the catalogue's dynamic and static load ratings), `revolutions`, `load_n` (the equivalent load now), `mean_load_n` (the run's cube mean), `damage` (the share of L10 used), `life_revolutions`, `life_h` (L10 at the run's loads and speed), `static_safety` (C0 over the largest static load), `peak_static_n`}]: the rolling bearings the world's shafts turn in (608, 688, 625, 6000), by ISO 281 and Palmgren–Miner; `gears` [{`coupling`, `part`, `name`, `teeth`, `module_mm`, `material`, `form_factor` (Lewis's Y), `root_stress_mpa`, `peak_root_stress_mpa`, `revolutions`, `damage` (Miner's sum of a tooth's cycles), `life_h`}]: the meshing gears' teeth's bending fatigue on their material's S-N line; `bushes` [{`joint`, `kind` (plastic: dry POM; bronze: oil-impregnated), `bore_mm`, `load_n`, `sliding_m`, `worn_mm3`, `worn_um` (Archard, V = k·F·s), `temperature_c`, `oil_cst` (VG 68 by Walther), `hersey` (μN/P), `petroff_mu`}]; `bolts` [{`joint`, `screws`, `torque_nm`, `assembly_preload_n`, `preload_n` (as the joint's temperature moved it), `axial_n` and `shear_n` (the force along and across the screws), `holding_shear_n` (the shear the faces hold under that pull), `temperature_c`, `load_n`, `slip_n`, `separating_n`, `grip_mm`}]: screwed joints (`vida-somun`); the events `bolt_loose`, `bolt_slipping`, `bearing_l10_reached`, `bearing_overloaded` and `gear_tooth_fatigue` |
| `world.phase` | – | `species` [{`species` (the liquid or vapour, e.g. `water`), `boiled`, `evaporated`, `mist_formed`, `mist_evaporated`, `condensed_on_parts`, `dew`, `frost`, `dried`, `sublimated`, `frozen`, `melted` (each {`kg`, `heat_j`}: the mass that changed phase that way since the world started and the latent heat it took or gave), `heat_taken_j` (vaporisation, sublimation, melting), `heat_given_j` (condensation, deposition, freezing), `vapour_in_kg`, `vapour_out_kg` (into and out of the air)}] |
| `world.vessel` | `id` (a liquid) | `id`, `closed` (false: the liquid is open to the room, nothing else follows), `pressure_pa`, `air_pa` (the air shut in), `vapour_pa`, `saturation_pa` (the vapour's at the liquid's temperature), `relative_saturation`, `temperature_c`, `volume_l` (the headspace), `boiling_point_c` (at that pressure), `vented` |
| `world.save` | `path` | saves the loaded world (with `environment` edits) as `.rwworld` — opens in the app's World page. It saves the design: an episode's randomized masses and friction are left out, and the sensors added through the API go with it (added again when it is loaded), except those added with `temporary: true` |
| `world.export_geometry` | `path?` | body geometry + cable lengths (the `.geometry.json` format) |
| `world.export_fmu` | `path` (.fmu), `inputs`[] (`actuator.mode`: voltage, duty, speed, torque or angle; `pin.PIN`: a PWM duty 0 … 1), `outputs`[] (`sensor.field`, dots into the reading and numbers into its lists; `actuator.field` from `actuator.list`; `object.x`, `y`, `z`, `vx`, `vy`, `vz`, `wx`, `wy`, `wz`, `roll`, `pitch`, `yaw`; `pin.PIN.voltage`; `time`), `step_s`=0.01, `fmi_version`=2 \| 3, `firmware`=false, `name?`, `runtime?` (robotwin_fmu.dll) | the loaded world, with its sensors, as an FMI 2.0 co-simulation FMU (`binaries/win64`): the engine inside the FMU's binary runs the world, each communication step sets the inputs and runs it in steps of `step_s`; the outputs come with their units. The names are checked by running the world once. `{path, bytes, identifier, guid, step_s, inputs[{name, vr, unit}], outputs[…]}`. Errors: `runtime_missing` (tools/scripts/build_fmu_runtime.ps1 builds it), `invalid_param` (a name it cannot drive or read, under `inputs` or `outputs`) |

The edits of `world.edit` (positions in m, angles in degrees, an object by its id or name):

| `op` | Fields |
|---|---|
| `add_part` | `part` (an id from `parts.list`), `name?`, `position?`, `rpy_deg?`, `fixed?`, `mass_g?`, `params?` |
| `add_body` | `shape` (box, plate, cylinder, sphere, wheel), `size` [x, y, z], `material?`, `name?`, `position?`, `rpy_deg?`, `fixed?`, `mass_g?`, `params?` |
| `add_light` | `kind` (point, spot, directional, area), `position?`, `rpy_deg?` (it shines along its −Z), `lumens?` (point, spot, area), `lux?` (directional), `kelvin?`, `range_m?`, `angle_deg?` and `inner_pct?` (spot), `name?`: a scene light; light sensors receive it (beam, shadows, bounce) |
| `add_model` | `path?` (a .rwmodel; the part draft of `model.*` when not given), `objects?` [the part's object ids or names; its visible parts when not given], `origin?` [`base`: the position is the middle of the model's base, the default; `own`: the model's own origin, so a cam drawn off its shaft stays off it], `material?`, `name?`, `position?`, `rpy_deg?`, `fixed?`, `mass_g?`, `params?` |
| `move` | `id`, `position?`, `rpy_deg?` |
| `set` | `id`, `name?`, `fixed?`, `mass_g?`, `material?` (a body), `params?` (`{name: value}`, null takes one off) |
| `remove` | `id` (its cables and joints go with it) |
| `connect` | `a`, `b` as `object:pin` (`"Pil:+"`; a part's pin is checked against the catalogue; `GND` is a board's first ground where they are numbered, an Uno's GND1), `awg?`=24, `length?` (m), `color?`, `tied?` (cut to its way and held along it), `electrical_only?` (it carries its current alone: no rope; listed as `electrical_only` in `world.describe` and `cable.state`) |
| `disconnect` | `cable` (id or name) |
| `add_rope` | `a`, `b` as `{object?, at}` (a point in the object's own frame, m; no object: the world), `wraps?` as `[{object, at?, axis?=[0,0,1], radius?, side?, friction?}]` in order from `a` (a part the rope goes round: the circle it bears on, in the part's frame; `radius` 0 = the part's own; `side` 1 counter-clockwise about the axis, -1 clockwise, 0 = the way that bends the rope round it; `friction` μ, 0.25 when left out), `length?` (m; 0 = just taut), `diameter?`=0.004 m, `modulus?`=2e9 Pa, `name?` — a mechanical rope: it pulls only, loads the parts it wraps, turns them and slips past the capstan's limit; returns its id |
| `remove_rope` | `rope` (id or name) |
| `join` | `a`, `b` (objects), `fastening?` (`vida-somun`, `vida-plastik`, `siyanoakrilat`, `epoksi`, `sicak-tutkal`, `bant`, `kelepce`, `lehim`, `yuva`: its strength and heat path; `yuva` is `a` fitted in a bore of `b`, a cartridge heater or a thermistor in a block, touching with its whole surface), `name?` — the two fixed together as the app joins them; `kind`: `fixed` (default) \| `hinge` \| `slider` with `axis?` [x, y, z] and `anchor?` [x, y, z] m (world frame): `a` turns about or slides along the axis on `b`, as the app's joint tool makes it; what is not given is found from the parts as that tool finds it (a hinge about the moving part's round axis or thinnest side, at a small holder's middle or the part's end nearest its holder; a slider along its longest side) (a fastening holds a fixed joint only); returns the joint id |
| `unjoin` | `joint` (id or name) |
| `add_robot` | `path` (a `.rwproj`), `position?`, `yaw_deg?`, `name?` — the project's Montaj (the saved one, else one put together from its circuit) placed as one robot linked to the project, its middle at `position`; the id is the robot's (`R1`) |
| `refresh_robot` | `robot` (id or name) — brought up to date from its project when the project changed: where it stands and the cables and joints made to the world are kept, a link whose part is gone dropped |
| `unlink_robot` | `robot` — its objects stay as the world's own, no longer following the project |
| `remove_robot` | `robot` — its objects, joints and cables taken out |
| `revert` | `id`, `field?` (`name`, `material`, `mass`, `static`, `color`, `param:<key>`) — a robot's part back as its robot brought it, one field or every one changed in the world |
| `scatter` | `shape` (box, sphere, cylinder), `count`=20 (≤2000), `center` [x, y, z], `radius`=1 m, `size_min`=0.05, `size_max`=0.15 m, `seed`=1, `material?`, `fixed`=true — obstacles of random size and direction strewn apart within the circle; its id is the list of the ones made (fewer when the circle cannot keep them apart) |
| `friction_pair` | `a`, `b` (materials), `static?`, `kinetic?` (≤ static), `stribeck_speed?` m/s, `stribeck_exponent?` (2), `viscous?` s/m, `remove`=false — a pair of materials' own friction over the table's: μ(v) = μk + (μs − μk)·e^(−(v/v_s)^δ) + σv·v; a value left out is the table's (the scene's v_s), and a 0 is a 0 (`static: 0, kinetic: 0` is frictionless); its id is "a\|b" |
| `refresh_board` | `board` (a board object's id or name, or its design's id) — every copy of the board takes its project's circuit, PCB and code where it stands; a cable to a part the board no longer has is dropped (a robot's board follows its robot) |

A field an edit does not take (`positon`) is refused with the likely one; an unknown part id (`cap-100ue`, `18650`) with the likely part (`ecap-100u`, `bat-18650`) and those like it; so is a part parameter a slip away from one of the part's (`resistanse`). Start from the empty workshop (`world.load {"example": "empty"}`) to build a world from nothing. In Python: `sim.parts("motor")`,
`sim.edit([{"op": "add_part", "part": "bat-4aa", "name": "Pil"}, …])`.

### Stepping and events

| Method | Params | Result |
|---|---|---|
| `sim.step` | `dt`=0.01 (≤10), `steps`=1 (or `duration`: whole steps of `dt`, the last one cut short to end exactly on it), `actions?` (applied first, see below), `observe?` (names), `pace?`, `stop_on_failure?`, `events?` | `time`, `state_time`, `steps`, `sim_time`, `wall_time`, `rtf`, `halted`, `failed` (object ids), `events_pending`, `observation?`, `events?` |
| `sim.run_until` | `until`: {`expr`} \| {`event`: {`code`, `source?`}} \| {`any`: […]} \| {`all`: […]}, `timeout_s`=10, `check_every_s`=0.01 | runs until the condition holds `{met, reason: condition \| event \| timeout \| halted, time, took_s, values{}, event?}`: an expression of the expression language over objects' `x`, `y`, `z`, `vx`, `vy`, `vz`, `speed`, `w`, `temperature` (by id or name, `Kutu.z < 0.05 && t > 0.2`) and `t`, an event by its code (from a source), or any or all of several; checked every `check_every_s`; a timeout is an answer, not an error; the events stay in `events.poll`. An experiment's `stop_when` takes the same and ends each run there |
| `sim.status` | – | time, seed, rtf, rtf_average, wall_time, halted, failed, `faults` (every failure of the run until a reset: `{time, object, source, area, message}`), boards, `cable_physics`, `geometry` (world mode; while a step runs, asked from another connection: also `stepping: {done, of}`) |
| `sim.profile` | `reset?` | which solver holds the run back, since the world was loaded (or since the last `sim.profile` with `reset: true`): `simulated_s`, `wall_s`, `rtf`, `solvers` costliest first `[{name, seconds, ms_per_sim_s, share, allocated_bytes, allocated_mb_per_sim_s}]` (the bytes each allocated on the managed heap over the stretch: the garbage collector's work it makes) (`firmware`, `circuit`, and a world's physics as its own timers split it: `rigid_bodies`, `flexible_bodies` (their stresses, yield and bands; their pieces' joints are in `rigid_bodies`), `cables`, `liquids`, `heat`, `drives`, `air_and_gas`, `scripts`, `ranging_sensors`, `mechanics_other`), `circuit_substeps`, `newton_iterations`, `physics_steps`, `memory` (the process now: `managed_bytes`, `working_set_bytes`, `peak_working_set_bytes`, `collections` [gen 0, 1, 2]; `gpu` null: the solvers run on the CPU, the GPU only draws), and inside the rigid-body solver `rigid_body_phases` costliest first `[{name, seconds, ms_per_sim_s, share}]` (`collision_bounds`: the bounds and their sort; `collision_contacts`: the sweep and the narrow phase; `constraint_setup`: joints', tethers' and couplings' rows, islands, joint chains; `solve`: the solver's passes; `integrate`; `relax`: the relaxation and restitution; `joint_loads`; `other`), `rigid_body_substeps`, `bodies`, `joints`. A run keeps real time while the milliseconds per simulated second add up to under 1000 |
| `sim.operators` | – | the world's step as its operators, in the order it runs them, since the world was loaded: each one's `id`, `name`, `kind` (physics, supervision, ledger, script, sensor), `time_scale`, the state it `reads`, `writes` (as its one owner) and `adds` to, its power `ports` (translation, rotation, electrical, thermal, flow, magnetic, light) and `property_ports`, what it cost (`calls`, `skipped`: its turns with nothing to apply to, `seconds`, `ms_per_sim_s`, `allocated_bytes`) and what the energy ledger booked under its sites (`ledger`: `{site, from, to, joules}`, `energy_j`, `mean_power_w`); `shared_writes` (the fields more than one operator writes, with why), `shared_sites`, `external` (the circuit, stepped before the world's step) |
| `sim.plan` | – | the world's step compiled from its operators: `learned` (who answered each learned operator at its checks: `answered` by the model, or `classical` by the engine alone with why, as counts: `set aside`, or the scope's reason such as `not on the floor`, `fixed body`, `parts`, `apart`; `set_aside`), `order`, every coupling (`links`: `{from, to, field, lagged}`, lagged when the reader runs first and sees the last step's value; `circuit` is the circuit, stepped before the world's step), the `loops` of operators that feed each other round beyond the bodies' own mechanical one, the `two_way` pairs, and `errors` (a field read that nothing gives, an unnamed second writer) and `warnings` (an exchange without its port); with a world loaded, `idle`: the operators with nothing to apply to in it, skipped at their turn |
| `sim.accuracy` | `reset?` | each solver's own error since the world was loaded (or the last `sim.accuracy` with `reset: true`), beside its cost: `circuit` {`max_error_ratio` (the accepted steps' worst local truncation error over its tolerance, ≤ 1 where the step control held it; 0 when no step was checked), `max_local_error_v`, `error_rel_tol`, `error_abs_tol_v`, `rejected_steps`, `forced_steps` (accepted at the smallest step without converging)}, `rigid_bodies` {`deepest_penetration_m` (the deepest a contact went in as a substep began; contacts are solved ahead of the touch, so 0 for a body dropped on the floor, millimetres for a gram under a kilogram), `between`, `worst_joint_drift_m` (the most a joint's two anchors came apart; a slider's slide left out), `joint`, `joint_drift_now_m`}, `cables` {`count`, `max_stretch` (path over length − 1), `cable`, `max_penetration_m`}, `liquids` [{`id`, `max_compression` (ρ/ρ₀ − 1, last substep), `mean_density_error`, `compression_tolerance`}], `energy` {`unaccounted_share` (as `energy.balance`), `worst_account`, `unaccounted_j`} |
| `sim.mode` | `mode?`: `fast` or `accurate` | `{mode, firmware_slice_s}`. Fast: the boards' firmware runs in slices ten times as long (an Uno's 0.5 ms instead of 50 µs, an ESP32's 1 ms instead of 100 µs), so the circuit and the mechanics are stepped a tenth as often while firmware runs; the program still runs every cycle and sees each input change at its own cycle, one slice later. From the next slice on; without `mode` it says the run's mode |
| `sim.cancel` | – | `true` when a step was running (it stops after its current slice and answers with `"cancelled": true`), else `false` |
| `events.codes` | – | `[{code, description}]`: every event's permanent code with a line on what it means |
| `sim.snapshot` | `name?` | `{id, time, calls}`: keeps the run as it is now (the world as loaded — a file's content as it was read, not its path — its seed and every call that changed the run since); a restore keeps nothing of what came after it (no command still on its way, no latency set since) |
| `sim.restore` | `id` | `{id, time, calls, took_s}`: the run back as it was at that snapshot, to the bit: the world is loaded again and the calls are made again (the simulation is deterministic), so every part of the state comes back however it is held (a board's memory, the circuit, liquids, an ESP32's native code). It takes as long as getting there did, unpaced. A board that talks to the outside (the internet, a Modbus master outside) does not hear the same answers again |
| `sim.snapshots` / `sim.forget` | – / `id?` | the snapshots kept (at most 64; the oldest goes) / drop one or all |
| `sim.checkpoint` | `name?`, `path?` (a `.rwstate` file as well) | `{id, time, hash, parts, objects, bytes, took_s, replayed, path?, file_bytes?, file_replayed?}`: keeps the run's state itself, not the calls that led to it: everything the run holds is copied whole (bodies and their contacts' warm-started impulses, sleep and the adaptive step, the circuit, the boards' memory, heat, liquids, cables, every random generator) with the session's part of the run (commands on their way, their latency, the undo history). `hash` is a SHA-256 of every value, `parts` each part's; wall-clock measures (step times, bytes allocated) are left out. A run that holds something outside the program (an ESP32's native fast mode, an FMU, a solve still running in the background) is kept by its calls as `sim.snapshot` keeps it: `replayed: true` and `replay_reason` say so |
| `sim.checkpoint_restore` | `id` or `path`, `replay?`=false | `{id, time, hash, took_s, replayed}`: the run back at its checkpoint in the time a copy takes (milliseconds), however long the run went; it goes on to the bit as it went on from there. A `.rwstate` file (a zip: `manifest.json`, the state, the world as loaded and the calls since) brings its own world back in any session of the same build, whatever is loaded; a file is read whole before anything changes. Errors: `bad_checkpoint` (not a checkpoint, or damaged), `checkpoint_version` (written by another build: `replay: true` makes its calls again instead) |
| `sim.checkpoint_diff` | `a, b, tolerance?=0` | `{equal, parts: {part: {equal, max_abs, differences, fields, first: {key, a, b}}}}`: two checkpoints, or one and `"now"`, value by value: the largest numeric difference, the fields that differ and the first place they do |
| `sim.checkpoints` / `sim.checkpoint_forget` | – / `id?` | the checkpoints kept (at most 16; the oldest goes) / drop one or all |
| `events.subscribe` | `codes?`, `kinds?` | `{subscribed}`: from now on the run's events are pushed to this connection while steps run (whoever steps), as JSON-RPC notifications `{"jsonrpc": "2.0", "method": "events", "params": {time, events: [...]}}` after each step slice; `codes` and `kinds` narrow them. They stay in the `events.poll` queue too. A client that does not expect them can skip any line without an `id` |
| `events.unsubscribe` | – | `true` when this connection was subscribed |
| `events.poll` | `max?` | `[{time, source, kind: info\|warning\|failure\|impact, code, message, message_tr, value, area?}]` (drained): `code` is the event's permanent code (`vessel_burst`, `firmware_running`, `joint_broken`, `plc_stop`, `cylinder_extended`, `light_curtain_broken`, `arm_tracking_error` … see `events.codes`; key on it, not on the wording), `message` its English text and `message_tr` the app's Turkish; a failure's `area` says where it came from: `circuit` (a part burnt or broke), `cable`, `machine` (a PLC in STOP or FAULT, a machine's fault), `mechanics` (a joint or a part broke or came off), `vehicle`, `solver` (the run stopped) |

`actions` items: `{actuator, mode, value, ...}` (as `actuator.set`), `{pin, board?, mode, duty?, frequency?, angle?}`
(as `pin.write`), `{drive: {v, w, ...}}`, `{flight: {...}}` (as `flight.set`), or `{method, params}` with one of
`actuator.set`, `actuator.release`, `pin.write`, `drive.differential`, `drive.stop`, `flight.arm`, `flight.set`,
`flight.motors`, `serial.write`, `object.set_pose`. All are tried before the first is applied: one bad action and
none is.

`observe` names: any sensor name, `pose:<object>`, `machine:<object>`, `pin:<board>.<pin>` (or `pin:<pin>`),
`part:<ref>`, `status`, `flight`.

### Objects

| Method | Params | Result |
|---|---|---|
| `object.list` | – | `[{id, name, kind, static}]` |
| `object.get_pose` | `id` (id or name) | `position`, `orientation` [x,y,z,w], `rpy` (rad), `linear_velocity`, `angular_velocity` (world frame), `state_time` (the moment this state is of, s: a world's physics runs in whole steps, 1 ms, and keeps the rest for the next; after a `sim.step` shorter than 1 ms `time` has moved on and the bodies are where they were at the last whole step) |
| `object.set_pose` | `id`, `position?`, `orientation?` or `rpy_deg?`, `keep_velocity?` | new pose — the whole jointed assembly is moved rigidly, velocities zeroed; `velocity?` [x, y, z] m/s and `angular_velocity?` [x, y, z] rad/s set it moving as one rigid body (a throw, a shot, a crash; not a fixed body) |

### Machines

The same quantities a render records for the world's machines (its *Machines* channels), read while the world runs.

| Method | Params | Result |
|---|---|---|
| `machine.list` | – | `[{id, name, part, quantities: [{key, label, unit}]}]` — pneumatic and hydraulic cylinders, compressors, hydraulic units, grippers and vacuum cups, conveyors, light curtains (with each beam's reach), photoelectric sensors, limit switches, PLCs, robot arms, pressure vessels, wings |
| `machine.get` | `id` (id or name) | `{key: value}` now: e.g. a hydraulic cylinder's `x` (m, within its stroke), `over` (m past an end stop, 0 within the stroke), `v` (m/s), `pa`, `pb` (bar gauge), `f` (N), `q` (L/min), `spool`; a hydraulic unit's `p`, `qp`, `qr`, `power`, `oil`, `run`; a PLC's `run`, `step`, `scan` (µs); an arm's `q1`…`qN` (rad) |

In Python: `sim.machines()` and `sim.machine("Silindir")`; in a step, `observe=["machine:Silindir"]`.

| Method | Params | Result |
|---|---|---|
| `switch.set` | `id` (id or name), `closed` | `{id, closed}`: works a button, a switch or an emergency stop in the world by hand, as a click on it does, and keeps it so (an emergency stop pressed is `closed: false`: its NC contacts open) |
| `switch.get` | `id` | `{id, closed}` |

### PLCs

A world's PLC seen whole: its process image, every variable of its program and why it is not running.

| Method | Params | Result |
|---|---|---|
| `plc.list` | – | `[{id, name, running, fault}]` |
| `plc.get` | `id` (id or name) | `running`, `fault` (a run-time fault, the build errors or "no program"), `scans`, `scan_us`, `clock_ms`, `inputs` and `outputs` (%IX0.0–0.7 and %QX0.0–0.7 as true or false), `variables` (every variable by its upper-case name: a BOOL as true or false, a STRING as text, an array's elements one by one), `step` (a sequence program's step) |
| `plc.set` | `id`, `name`, `value` | writes a variable as an operator panel does: it holds until the program changes it; an input (its pin sets it every scan) and a value its type does not take are refused. Returns `plc.get` |

In Python: `sim.plcs()`, `sim.plc("PLC")`, `sim.plc_set("PLC", "Hedef", 40)`.

### Cables

A world's cables as the app's inspector shows them (a vehicle has none).

| Method | Params | Result |
|---|---|---|
| `cable.list` | – | every cable: `id`, `name`, `a` and `b` (`object:pin`), `awg`, `length_m`; in the circuit `current_a` (from end A to end B), `drop_v`, `power_w` (turned to heat), `resistance_ohm` (copper and both contacts), `burnt` (and `failure`); physically `plug_a`, `plug_b` (still in its pin), `tension_a_n`, `tension_b_n` (the rope's pull), `physics` (false: no rope here) |
| `cable.get` | `id` (id or name) | one of them |

In Python: `sim.cables()`, `sim.cable("C1")`.

### Flexible bodies

A flexible body (beam, plate, rod, thin tube, curved body, flexible wing) as the inspector reads it while it runs.

| Method | Params | Result |
|---|---|---|
| `flex.list` | – | `[{id, name}]` |
| `flex.get` | `id` (id or name) | `tip_deflection_m`, `moment_nm` (the largest, at `where_m` from the −axis end), `bending_stress_pa`, `shear_stress_pa`, `equivalent_stress_pa` (von Mises), `yield_pa`, `safety` (yield over stress), `plastic` and `residual_tip_m` (a plastic hinge and the set it leaves), `ovalization` and `buckled` (a thin tube), `thermal_stress_pa`, `thermal_buckled`; `pieces_stress_pa` piece by piece (a plate's cell by cell, in the order of `pieces`); `pieces`: each piece's `position`, `orientation` and `length_m` |
| `load.add` | `target`, `kind` (`force` N, `torque` N·m, `impulse` N·s, `angular_impulse` N·m·s, `velocity` m/s, `angular_velocity` rad/s, `acceleration` m/s², and over the whole world `wind` m/s and `gravity` m/s²: their target is `world`, they are added to its own; on a hinge or a slide `joint_force` N·m or N, `joint_speed` rad/s or m/s, `joint_position` rad or m: their target is the joint's id or name, their value `value` in place of `vector`), `vector` [x,y,z] (each a number or a function such as `"5*sin(2*pi*t)"`), `size?` (a function), `series?` [{`name`, `t` [s], `v` [SI]} or {`file`: .csv, .txt}] (curves the functions call by name: `"2*Fx(t)"`; a file's first column is the time; without a `duration` the load lasts as long as the record), `frame?` (`world`, `part`), `at?` [x,y,z] (m, the part's frame; its centre of mass when not given), `start?` (s; now), `duration?` (s), `rise?`, `fall?`, `shape?` (`constant`, `half_sine`, `sine`, `square`, `triangle`), `frequency_hz?`, `repeat?`, `every?`, `limit?`, `whole?`, `enabled?`, `name?`, `when?` {`event`, `of?`, `with?`, `zone?`, `node?`, `level?`, `again?`} | the load with its `id`: a push, a twist, a blow or a speed on a part at its time, saved with the world and shown on the editor's timeline. A blow gives its whole impulse however short it is; a speed without a duration is given at once, with one it is held along its direction by the force it takes (at most `limit`); `whole` acts on everything joined to the part. A function reads `t` (s since the load started), `T` (its duration), `time` (the run's clock), `x y z` (its point, m) and `vx vy vz` (that point's speed, m/s); `size` gives the vector's length over time, its direction kept; `now.value` in `load.list` is what it gives now. `when` starts it on an event in place of the clock, its `start` (0 when not given) then counted from it: `contact` (`of` the target when not given, `with` a part, `"world"` for the ground, or anything; `level`: the least force, N), `enter` and `exit` (a trigger `zone`, `of` a part or any), `above` and `below` (`node`: `"object:pin"` or a net, `level` V), `break` (`of` a part or a joint); once, or with `again` every time. The answer's `when.happened` is the event's time |
| `load.list` / `load.set` / `load.remove` | – / `id` and the fields to change / `id` or `all` | the loads, each with `now` {level, force, torque, point} while it acts / the load changed, taken up by a running world at once / `{removed}` |
| `load.pull` | `target`, `to` [x,y,z] (m, world), `at?` [x,y,z] (m, the part's frame; its centre of mass when not given), `limit?` (N; 12 times the weight of what moves with it) | `{target, point, to, force, limit, since}`: takes hold of a part of the running world and draws the held point to a place, as the mouse does in the editor; called again it goes on to the new place. One part at a time |
| `load.release` | `keep`=false | `{released, load?}`: lets go of the part; with `keep` its pull becomes a load of the world (`track`: its force every 0.01 s) that gives the same push again |
| `breaks.list` | | the rigid parts that broke, while the world's `environment.fracture` is on: `{enabled, breaks: [{object, name, time, point, normal, area_m2, tension_pa, used, energy_j, cause (knock, load, fatigue), cycles (fatigue), pieces}], bends: [{object, name, time, kind (bend, twist), point, axis, angle_deg, holds_nm (the moment that bends it further), strain (at its outside), energy_j, parted}] (a ductile part that flowed; its sides are pieces held together there), pieces: [{object, mass_kg, position, orientation, velocity, temperature_c, parts}]}` (`parts`: the components left on that piece of a broken board); `used` is the share of the section's strength |
| `cloth.list` | | the world's cloths `[{id, name, nx, ny, particles, kinetic_j, creased}]` |
| `cloth.state` | `id`, `positions`=false, `max_points`=20000 | a cloth's state: `stretch` {max, mean, where} (a link's length over its rest length, less 1), `shear` {max_deg} (a cell's corner off square), `bend` {max_curvature_1_m, where}, `folds` [{from, to, angle_deg}] (edges whose triangles face more than 120° apart, joined into lines), `pinned`, `creased`, `kinetic_j`; with `positions` its particles `[x, y, z …]` (every `stride`-th past `max_points`); with `map`=true each cell's `strain_u`, `strain_v`, `shear_rad` and the forces per width across it, `force_u_n_m`, `force_v_n_m`, `force_shear_n_m` (its springs' and diagonals' forces through the cut); `energy` {`membrane_j`, `bending_j`}: the elastic energy it holds (kumas-muhendislik) |
| `cloth.export` | `id`, `path` (.obj) | `path`, `vertices`, `triangles`, `bytes`: the cloth's deformed mesh now, as a Wavefront OBJ |
| `region.list` / `region.set` | `id` / `id`, `regions` | a model's regions picked by its triangles `[{name, faces, flexible, material, thickness_m, damping}]`, the rigid `pieces` the physics splits it into (`triangles`, `volume_m3`), each `band` measured from its faces (`thickness_m`, `length_m`, `width_m`, `axis`, `pivot_m`, `material`, `stiffness_nm_per_rad`, `yield_fold_deg`, `tear_fold_deg`) and the regions it could not use (`problems`) / sets the model's regions (`faces` the model's triangles; an empty list removes them) and loads the world again |
| `hinge.list` / `hinge.get` | – / `id` | the parts with living hinges, a model's flexible regions too `[{id, name, bands}]` / one part's bands: their size as the physics takes it (`thickness_m`, `length_m`, `width_m`), `stiffness_nm_per_rad` (E·w·t³/(12·L)), the folds at which they yield and tear (`yield_fold_deg`, `tear_fold_deg`), and each band now: `angle_deg`, `moment_nm`, `strain`, `peak_strain`, `yielded`, `set_angle_deg`, `cycles` (folds counted), `damage` (Miner), `life_folds`, `broken`, `broken_by` (`tore` or `fatigue`); each band also its own `thickness_m`, `length_m`, `width_m` and `material` (a model's bands are measured each from its faces; `at_m` is null for them) |

In Python: `sim.flexes()`, `sim.flex("Cetvel")`.

### Heat, liquids and steam

| Method | Params | Result |
|---|---|---|
| `thermal.list` | – | every object's `temperature_c` (its hottest outer surface; a liquid's own; the room's when it exchanges no heat); `surface_max_c`, `surface_mean_c` (its outer surface's hottest and area-weighted mean), `core_c` (the cell nearest its middle), `mean_c` (heat-capacity mean), `min_c`, `max_c`, `lumped` (one temperature: all equal) |
| `contacts.list` | `object?`, `min_force_n`=0 | every contact of the last physics step `[{a, a_name, b, b_name, point, normal, normal_force_n, friction_force_n, friction [x, y, z], slip_speed_m_s, penetration_m, asleep?}]` (`b` null: the floor; `asleep`: a body at rest the solver has put to sleep, its contacts as last solved); a body's contacts' frictions add up as vectors. An `impact` event carries `peak_force_n`, `duration_s` (the contact's time, Hertz's for a round body), `relative_speed_m_s` and `impulse_ns`; `analysis.report`'s `contacts.impacts` the same |
| `geometry.bounds` | `object` | the box round an object's solids now `{min, max, size, centre}` (m, world frame) |
| `geometry.mass` | `object` | `{mass_kg, com, inertia_kg_m2 [[3×3]] (about the centre of mass, world axes), volume_m3, material}` as the physics holds them |
| `geometry.distance` | `a`, `b` | the gap between two objects' solids and their nearest points `{distance_m, point_a, point_b, touching}` (GJK; 0 and touching when they meet) |
| `geometry.raycast` | `from`, `direction`, `max_m`=10, `ignore?` | the first solid or the floor a ray meets `{hit, object, name, point, normal, distance_m}` |
| `geometry.overlap` | `a?`, `b?`, `min_depth_m`=0.0001 | the solids overlapping now `[{a, b, depth_m, point}]` |
| `geometry.collision` | `object?` | what the physics collides for a part beside its model `[{object, name, shape, pieces, model_volume_m3, shape_volume_m3, ratio, beyond_m, beyond_at, left_out_m, holes}]`: `beyond_m` is how far the shape stands out of the model, `left_out_m` how far the model stands out of the shape. Each hole has its `diameter_m`, `depth_m`, `point`, `axis`, `clear_m` (the thickest pin that still goes in) and `blocked`. `shape`: `own` is a part whose shape is its model |
| `world.check` | `min_m`=0.001, `holes`=true | what could not be built as it stands, before it runs `{ok, overlaps, gaps, holes, cables}`: parts inside each other (`joined`: fixed to each other, so nothing pushes them apart), parts fixed to each other across the air, holes the collision shape closes, cables through a solid |
| `world.graph` | `contacts`=true | `{nodes [{id, name, kind}], edges [{a, b, kind: joint \| cable \| contact \| rope \| heat \| magnet \| liquid \| gas \| induction \| light, id?, detail?, measure?, unit?, operator?}]}`: who acts on whom now, from the engine's interaction graph: what is joined (`measure` the joint's reaction, N), wired (the cable's current, A), touching (the normal force, N; a resting body's too), roped (the tension, N), heat-linked (the path's conductance, W/K), magnetically pulled or pushed (N), pressed by a liquid (its push, N) or a closed vessel's gas (on its lid, N) coupled through a field (two windings' mutual inductance, H) and lit (a light's share of a light sensor's illuminance, lx, by the sensors' `sensing`), each with the `operator` that makes it; `world` is the floor and the room |
| `world.couplings` | `model?` | the learned connection model's advice on the loaded world beside the engine's own answer: each pair of parts and each part with the floor (`a`, `b`, the probability of `temas`, `surtunme`, `surtunme_isisi`, `iletim`, and `contact_now`: whether the engine has them touching), each part's `temperature_friction`, the setup's `strong` coupling; asked neighbourhood by neighbourhood, so a world of any size: parts that are near each other, or that their speed and push can bring together within the model's 4 s, form a group, and a group larger than the model was trained on is asked round each of its parts (`windows`: how many; a pair not listed is not a neighbour). A neighbourhood outside what the model was trained on (its card's `kapsam`: the parts of a window, their shapes, materials, sizes, temperatures, speeds and pushes, the floor's grip where the card names it, joints or ropes between them, a fixed body it has not seen) is answered by the engine alone: `declined` (`parts`, `why`); when every one is, `model` is null with `out_of_scope`, `card` and `classical`, the engine's own contacts; `model` its file (else `ROBOTWIN_LINK_MODEL`), refused unless its own check example matches the trainer's; `model.check_error`, `model.card` (its validation on unseen setups, and in `surtunme_sinavi` what it knows of friction: the shipped model finds it in all 80 cases next to a fixed body and all 20 on the floor, and says it does not matter in all 60 where it does not; `temas_sinavi`: its contacts, kind by kind, and which the exam leaves out; `ucuncu_dis_kume`: 232 setups of four kinds kept apart from all training and tuning, beside the last model, with the lines where the new one does worse); once given, the step's `links` operator sets the model's contact advice against the engine's own contacts every half second (`agreement`: `checks`, `contact_precision`, `contact_recall`) |
| `field.at` | `x`, `y`, `z`, `earth`=true | the magnetic field at a point `{b_t [x, y, z], magnitude_t, magnitude_g}`: the cables', coils' and magnets' and, with `earth`, the Earth's |
| `field.lines` | `per_source`=8, `earth`=false, `max_points`=600 | field lines through every magnet and coil and round every cable carrying current `[{points [[x, y, z] …]}]` |
| `field.slice` | `corner`, `u`, `v` [x, y, z], `nu`=24, `nv`=24, `earth`=true | B over a plane `{nu, nv, b_t [[x, y, z] …], magnitude_t []}`, row by row along `u` |
| `field.cable_force` | `cable` | the magnetic force on a cable now `{cable, force_n [x, y, z], magnitude_n}` |
| `sound.at` | `id` or `x`, `y`, `z`, `tones`=8 | the sound at an object or a point now `{db, pa, tones [{hz, pa}]}`: its level (dB SPL, free field) and its loudest tones (rms Pa), the same the microphone module hears |
| `terrain.soil` | `x`, `y` | the soil at a point as the run left it `{layer, loose, moisture, saturation, pressed_m, height_change_m, repose_deg, bearing_kpa, bekker {n, kc, kphi, cohesion_pa, friction_deg}, dug_m3, poured_m3, clumps}` |
| `terrain.wet` | `x`, `y`, `radius`=0.1, `moisture` | sets the moisture θ of the loose ground within a radius (held to each soil's porosity) for the rest of the run |
| `sound.sources` | – | every source sounding now `[{key, object, kind, position, db_1m, tones [{hz, pa_1m}]}]`: motors, steppers, fans, propellers, gear pairs, buzzers and the impacts still ringing |
| `energy.balance` | `reset?` (start the books again), `mute?` [site names: a coupling left out, to test the audit] | `accounts` [{`account`: electrical, mechanical, thermal, chemical, vapour, room; `store_j`, `in_j`, `out_j`, `unaccounted_j`: Δstore − (in − out)}], `flows` [{`from`, `to`, `joules`}], `sites` [{`site` (English), `site_tr`, `from`, `to`, `joules`}, largest first], `total_flow_j`, `unaccounted_share` (the largest shortfall over all that moved, or over 10 mJ where less moved). Every coupling between the solvers books what it moves; a shortfall is a coupling not booked or booked twice. World only |
| `liquid.list` | – | every liquid: `temperature_c`, `boiling_c` (at the room's pressure), `boiled_kg`, `evaporated_kg`, `vapour_rate_kg_s` (leaving it now), `condensed_kg` (dripped back) |
| `vapour.get` | `max`=200 (0 … 3000) | the steam above the liquids: `parcels`, `vapour_kg`, `mist_kg`, `balance` (where everything the liquids gave off is: `left_kg` against `in_air_kg`, `mist_kg`, `mixed_kg` into the room, `condensed_kg` (of it `film_kg` on parts now and `dripped_kg` back), `pending_kg` not yet a puff, and `unaccounted_kg`, which stays 0; `dew_kg` and `dried_kg` are the room's own moisture), and the field as its puffs, the densest first (where the air over a liquid is solved, the means of 4 × 4 × 4 of its cells): `position`, `radius_m`, `vapour_density` and `mist_density` (kg/m³ above the room's), `opacity` (0–1), `temperature_c`, `age_s`, `species`, `source` |

In Python: `sim.temperatures()`, `sim.liquids()`, `sim.vapour()`.

### Pictures without a screen

| Method | Params | Result |
|---|---|---|
| `render.frame` | `eye?` [x, y, z], and `target?` [x, y, z] or `object?` (looked at), or `camera` (a kept one) or `view`: front, back, left, right, top or iso (with `distance?`), `width`=320 and `height`=240 (8 … 4096, 64 MB a picture), `fov_deg`=60 or `focal_mm` with `sensor_mm`=[36, 24], `projection`: perspective or orthographic (`ortho_height_m`), `samples`=1, 4 or 16, `hide?` [objects], `output?`: `rgb`, `depth`, `segmentation`, `instance` or `points` (`depth: true` as `output: depth`), `overlay?`: `temperature` or `stress`, `layers?` [`collision`, `contacts`, `forces`, `com`, `inertia`, `joints`] with `layer_objects?` [objects], `arrow_scale?` (m a newton) and `labels`=true, `range_max?`, `shadows?`, `light?` [x, y, z] (towards the light), `exposure`=1, `colour_seed?` (each object in a colour drawn from the seed: a dataset's variety) | a camera's reading (see the camera sensors below) of the world now, with `eye`, `target`, `time`, and with an overlay its `scale` (`low`, `high`, `unit`: °C, or the share of the yield). With neither eye nor target the whole scene is framed; with an object only, it is framed close. The same ray cast as the headless camera: `style` `flat` (the default) gives one colour a body under one light, as datasets have it; `style` `real` gives every surface its material's colour, pattern, roughness and metalness (the app's own table), the sun with soft shadows, the sky with what closes it off, reflections, glass and water that bend the light, and steam; `seed`=1 of its rays (the same world, camera and seed give the same picture on any number of cores); a colour picture's only. A cloth is drawn by its particles, a liquid by the surface around its particles (seen through its glass), open water by its waves, and a CAD part by its own mesh (its pockets, holes and fillets, where the physics holds it by its hull), as the app draws them; the same world, seed and camera give the same picture.. An orthographic picture says `projection` and `metres_per_pixel`; `samples` 4 or 16 renders 2 × 2 or 4 × 4 rays a pixel and averages them (colour only); a picture past 64 MB is `invalid_param` with `expected.max_bytes`. `section` {point, normal} cuts away what is on the normal's side (the answer says the plane; a depth is still from the camera); `ghost` [objects] draws them see-through over what is behind them (`ghost_alpha` 0 … 1, 0.35); `shadow: true` draws the real robot of `twin.shadow` see-through where it is (`shadow_alpha`=0.45; the answer's `shadow` {pixels, alpha}); `background`: `transparent` makes the picture `rgba8`, clear where no object is (the sky, the floor), and adds `png` (base64, RGBA); `crop` [x, y, width, height] gives that region (`cx`, `cy` moved with it). `exploded` 0–1 draws the parts moved out from their assembly's middle by that share of the automatic explode, in a copy of the scene (the run's bodies stay). The rows are drawn on every core; the picture is the one a single core draws, bit for bit. A crop outside the picture is `invalid_param` with `expected` {width, height}; ghost and a clear background are colour pictures' Channels for AI (`output`): `normal` (float32 x y z in the world frame, and `png` as (n + 1)/2), `material` (mono16 ids that stay the same for a name, `materials[{id, name}]`), `motion` (float32 du/dt, dv/dt: pixels a second the seen point moves), `flow` (motion × `dt`=1/30: pixels a frame), `visibility` (`visibility[{object, name, visible_px, unoccluded_px, fraction}]`, each object's visible pixels over the pixels it covers alone), `wireframe` (rgb8: where the object or the surface's direction changes by more than `crease_deg`=30), `field:temperature` and `field:speed` (float32: the seen object's surface temperature °C or speed m/s, NaN where none). In the app the first rays of every pixel run on the GPU (Settings → Hesap aygıtı; the headless tool on the CPU): the same bodies, a depth within micrometres of the CPU's. `layers` lays the physics over the picture and gives its numbers (below) |
| `dataset.generate` | `path` (a folder), `frames`=10, `width`=320, `height`=240, `eye?`, `target?` \| `view?`, `randomize?` {`camera_m`=0.05, `light`=true, `colours`=true, `noise`=0.02}, `outputs?` [`rgb`, `depth`, `instance`, `pose6d`, `grasp`, `physics`] (rgb and instance), `format`: `coco` \| `yolo` \| `numpy` \| `hdf5` \| `parquet` \| `rosbag` = coco, `grasp_max_m`=0.085, `predict_s`=1, `seed`=1, `min_area_px`=20 | labelled pictures of the world for training: the camera moved a little each frame, the light from another side, the objects in other colours, noise on the colour; the world is not changed. Boxes are each instance's pixels' bounds (category: the object's name). `coco`: `images/*.png`, `*_instance.npy`, `*_depth.npy`, `annotations.json`; `yolo`: `images/`, `labels/*.txt` (class cx cy w h, normalised), `classes.txt`; `numpy`: `rgb.npy` (N, H, W, 3), `depth.npy` (float32), `instance.npy` (uint16), `boxes.json`; `hdf5`: `dataset.h5` (`rgb`, `depth`, `instance`, `K`, `boxes`; the labels as its `labels` attribute); `parquet`: `labels.parquet` (a row a box, the pose where asked), `images/`, `labels.json`; `rosbag`: a ROS 2 bag `bag/` (MCAP: `/camera/image_raw`, `/camera/depth`, `/camera/instance`, `/camera/camera_info`, a picture each 0.1 s), `labels.json`. Each image has `K` (pinhole, OpenCV axes: x right, y down, z forward) and `camera_pose`; `pose6d` gives each box the object's pose in the camera (`t`, `R`, `quaternion_wxyz`, `uv`); each object in `objects[]` has its pose and `shape` in its own frame, `grasp` a parallel gripper's grasps (centre, closing axis, approach, width), `physics` where it is after `predict_s` (a copy of the world run on). Returns `{path, frames, format, boxes, categories[], images[], objects[], files[]}` |
| `render.queue` | `jobs` [{`path` (.png), …`render.frame`'s parameters, a colour picture}], `cores`=half the machine's | the pictures drawn in the background on at most `cores` cores, of the scene as it was when queued (a frozen copy: the session steps on meanwhile). `{queue_id, total, state}` |
| `render.queue_status` | `queue_id?` | `{queue_id, state: running \| done \| cancelled, done, total, files[], errors[], elapsed_s}`; without an id every queue |
| `render.queue_cancel` | `queue_id` | the pictures not yet begun are not drawn; the status |
| `render.pick` | `x`, `y` (pixel), `width`=320, `height`=240, `eye`, `target`, `fov_deg`=60; `time` (or `event`, `peak`) and `overlay?` for the last analysis' replay | what a picture's pixel sees, through the same pinhole as `render.frame`: `{hit, object, name, class, point, normal, distance, ray}` (`floor` for the ground), and `value` with `unit` of the overlay there |
| `render.record` | `path?` (.mp4: coded as it runs, so an hour of it is no more than its file), `fps`=10 (to 60), `width`=320, `height`=240, `eye?` and `target?` or `object?`, `fov_deg`=60, `style?`, `samples?`, `shadows?`, `layers?`, `layer_objects?`, `arrow_scale?` and `labels?` as `render.frame`'s, `quality`=70 (1 … 100, an .mp4's), `max_frames`=600 (36000 with an .mp4 path) | starts filming the live run: one picture each 1/`fps` of simulated time, taken while the steps run (a long step gives its frames from within it), the time stamped on each. `{recording, fps, width, height}` |
| `render.record_stop` | `path?` (.gif or .mp4), `quality`=70 | the pictures since `render.record` as a GIF or an MP4 (H.264, written by the engine itself on Windows and Linux, played by every browser); a recording begun with an .mp4 `path` is closed: `{frames, seconds, bytes, full, path}`, or the GIF itself as `data` (base64) without a path. Error `not_recording` |
| `doc.render` | `kind`: schematic, pcb, pcb3d, model, scope, material_curve, ladder, fbd, drawing or assembly; pcb3d (png) the draft's board in 3D (laminate cut to its outline, mask, tracks, the pads' gold and holes, vias, silkscreen, each part's body as tall as its footprint), `view`=iso, top, bottom or front, `width`=960, `height`=640; the answer gives `triangles`, `bodies`; drawing `object` (a part on an A4 sheet in three first-angle views and an isometric one, hidden lines dashed, its overall sizes, at a standard scale, with a title block; `hidden`=true; the answer gives `scale`, `sizes_mm`, `lines`), assembly `objects?` [ids or names] (all parts when not given), `exploded`=1 (0 … 1), `title?`, `hidden`=false (an exploded isometric view with item balloons and the parts list; the answer gives `items` [{`item`, `name`, `quantity`, `material`, `mass_g`, `objects`}]), both svg or pdf; `format` (schematic svg, pcb svg or pdf, model png, scope and material_curve svg or png, ladder and fbd svg or pdf); ladder and fbd `object?` (the world's PLC: its program in IEC 61131-3's graphical symbols; the answer gives `rungs` or `networks`, `language`), fbd `network?` (index; all when not given); scope `channels?` [names] (the last analysis's; the first four when none), material_curve `material` (its engineering stress–strain curve as the physics takes it: the measured points when it has them, else elastic to the yield and a line to the ultimate at the elongation at break; the answer gives `e_gpa`, `yield_mpa`, `ultimate_mpa`, `elongation`, `measured`), `width`=960 and `height`=400 for these charts; `path?`; schematic `page?` (index, name or uid), `net?` (highlighted), `part?` (marked); pcb `layers?` [KiCad names] or `side`=top or bottom; model `object`, `view`=iso, `width`=640, `height`=480 | the circuit draft's schematic, its board's layers or a world object as a picture: `{kind, format, bytes, digest (SHA-256), path or data (base64)}`, the schematic's `pages`, the board's `layers` and `available`; `unknown_layer`, `unknown_part`, `unknown_page` with the likely name, `no_board` before `pcb.layout` |
| `camera.add` | `name`; `eye` and `target`, or `view` (with `distance`), or `follow` (an object) with `offset`; `fov_deg?`, `projection?`, `ortho_height_m?` | a camera kept with the world, in the same list as the app's saved views (target, distance, yaw, pitch); a following one keeps its offset from its object. `render.frame {camera}` looks through it |
| `camera.list` | | the kept cameras `[{name, eye, target, distance, yaw_deg, pitch_deg, follow?, offset?, fov_deg?, projection?, ortho_height_m?}]`, a following one where its object is now |
| `camera.remove` | `name` | `{removed}`; `unknown_camera` with the likely name |

**The physics over a picture** (`render.frame` and `render.record` with `layers`, a colour picture of a world). Each layer is drawn
through the picture's own camera, fainter where a body is in front of it, and comes back as rows in `layers.<name>`; a row has the
pixel it is drawn at (`px`, and an arrow's tip `tip_px`) and whether nothing is in front of it (`visible`), so no arrow has to be
read off the picture.

| Layer | Drawn | Each row |
| --- | --- | --- |
| `collision` | the edges of the shapes the contacts are found on | `object`, `name`, `shapes` [{`shape`: box, sphere, cylinder, hull, mesh or points, with its size}] |
| `contacts` | each contact point and its normal | as `contacts.list` gives it |
| `forces` | every force on each moving part as an arrow, a moment worth the name as a turning one | `object`, `source`: `weight`, `contact`, `joint`, `rope` or `rest`, `by` and `id` (the other part, the joint or rope), `point`, `force` [N], `force_n`, `torque` [N·m] about the point, `torque_nm` |
| `com` | each moving part's centre of mass, and in magenta that of the parts joined together | `object` (or `objects`), `point`, `mass_kg` |
| `inertia` | the principal axes, each as long as its radius of gyration | `point`, `moments_kg_m2`, `axes`, `gyration_m`, from the smallest up |
| `joints` | the axis, the angle or the slide and its limits | `id`, `kind`, `a`, `b`, `moving`, `point`, `axis`, `angle_deg` or `position_m` with `lower_…` and `upper_…`, the speed, `force` and `torque` on the moving part |

A part's forces add up to its mass times its acceleration over the last step. `rest` is what none of the others gives: the air, a
liquid, a magnet, a propeller. It needs each contact's force over the whole step, which is kept from the first picture with
`forces` on; that first one says `contacts_over: substep` and has no `rest`. `legend` gives the colours, `metres_per_newton` and
`metres_per_newton_metre` the arrows' scale.

In Python: `save_png(sim.render(overlay="stress"), "stress.png")`. Through MCP the `render_view` tool returns the picture.

### Recording a run (the render's analysis)

| Method | Params | Result |
|---|---|---|
| `analysis.run` | `seconds`=2, `accuracy`: `auto`, `fast`, `standard` (default), `fine` or `reference` (`auto` runs the world coarse first and finer until every object's path stays within 1 % of its way, or of its size up to 0.5 mm, every part's hardest load within 5 %, and how far and how hard each flexible body bends too; with each step its pieces and the steaming air's cells are cut finer, a body with its own `flex.segments` left as it is; a part that works between 5 and 125 % of its strength is meshed finer where it works hardest until its largest stress stays within 5 % too, unless `element_mm` is given; the reply's `step` {`accuracy`, `refine`, `step_s`, `against_s`, `settled`, `position_m`, `position_object`, `load_relative`, `load_object`} says where it stopped and what is left), `refine`=1 (0.5 to 4: how many times finer flexible bodies and steaming air are cut on a given accuracy), `rate`=200 samples/s, `stress?` and `thermal?` (true for every body, or a list of objects), `firmware?`; the analysis window's settings: `fem?` {`method`: `auto`, `tet` or `beam`, `element_mm`, `cells`, `instants`, `mesh_check`, `modal`}, `heat?` {`cell_mm`, `convection_h` (the still air's convection coefficient, W/m²K; each part's own by default), `extend_s`, `frames`}, `cfd?`: true or {`object` (the first body that moves without it), `speed_m_s`, `axis` (`+X` … `-Z`), `three_d`, `tunnel`, `direction_deg`, `elevation_deg`, `resolution`, `passes`, `smagorinsky`, `follow`}, `record?` {`bodies`, `joints`, `circuit`, `nodes`}, `uncertainty_runs?`, `time_step_check?`, `order_check?`; a key a slip away from one of these is refused with it | runs the loaded world from its start as the app's render does, on a copy (the live run stays where it is), and keeps the result: `simulated_s`, `took_s`, `samples`, `channels`, `groups`, `stress`, `thermal`, `events`. `sim.status` says how far it is and `sim.cancel` stops it `record` also takes the replay's histories: `liquid_hz`=60 (the liquids with their vapour and pressure), `heat_hz`=60 (the parts' temperature fields), `cable_hz`=60, and `memory_mb`=1024; past it every second frame of these histories goes and their rates halve (event `record_thinned`). `record` `dense_window_s`=0.05 and `dense_factor`=10: after an impact or a failure that long is recorded at every sub-step into a second record beside the main one (0: none); `cores?` (0 = all) for the stress instants, the result the same on any; `device?`: `auto` (the app's setting), `cpu` or `gpu` for the 3D airflow (Windows, Direct3D 11; it agrees with the CPU within 0.1 %, not bit for bit), and the result's `compute_device` (also in `analysis.provenance`) names where it ran; `checkpoint?` {`path`, `every_s`} writes the record so far there as it goes, for `analysis.resume` |
| `analysis.resume` | `path` | a render cut short carried on from its checkpoint in the loaded world: run again unrecorded to it, then recorded on; the same record bit for bit as an uncut one, the same reply as `analysis.run`. A checkpoint of another world or other settings is `bad_param` |
| `analysis.channels` | `prefix?`, `group?`, `max`=2000 | `[{name, label, unit, group, count}]` |
| `analysis.channel` | `name` or `names` (up to 32), `from?`, `to?` (s), `max`=2000 points | `{time, every, channels: [{name, label, unit, values, min, max, mean, last}]}`, thinned evenly to `max` points with the last sample kept |
| `analysis.stress` | – | the solved parts: `object`, `name`, `material`, `yield_pa`, `frames` [{time, max_von_mises_pa}], `broke_at` and `changed_at` (s; when it broke, when it broke or bent; null for a part that did not: its stress is the whole part's up to `changed_at`), `pieces` [{name, numbers, frames}] (from then on: each piece that came off, and as one solid those its bends hold together, whose `numbers` are several) |
| `analysis.summary` | `language?`: `en` (default) or `tr`, `max_notes`=8 | the last analysis told by rules, the first thing to read: `headline`, `failures`, `warnings`, `findings` [{`severity` (failure, warning, note), `time`, `source`, `code`, `text`, `count`, `cause` (what came just before it: the same source's last failure, warning or impact in the second before, or an impact), `value`, `unit`}] — the run stopping, every part's failure, the warnings by code, a solved part passing its yield (`stress_yield`) or holding with a safety factor under 1.5 (`stress_margin`), fatigue within the run or in under 10 000 repeats, resonance, a battery left under 20 %; then the notes: the body that went furthest and fastest, the hardest-loaded joint, the hardest impact, the hottest part, the part with the least margin, the batteries; `text` (all of it in lines). The HTML report opens with it and the JSON export carries it (`summary`) |
| `analysis.compare` | `path` (a real recording: a CSV with a header; a rosbag2 `.mcap` (chunks plain, zstd or lz4) or `.db3`, its messages as columns `topic.field`: `/joint_states.position[elbow]`, `/odom.pose.x`, `/odom.pose.yaw`, `/imu.linear_acceleration.z`, `/cmd_vel.linear.x`, `/x.data` from JointState, Odometry, PoseStamped, Pose, Twist(Stamped), Imu, Float64/32, Int32/64, Bool, the time from each header from 0; a board's serial `.log`: the serial monitor's `12:01:02.345 -> a=1 b=2`, `a:1,b:2` or `key=value`, timed by `t_s`, `t`/`ms`/`millis` or the stamp), `format?`: `csv` \| `mcap` \| `db3` \| `serial` (from the extension), `topics?[]`, `time_column`="time", `channels` {column: channel}, `tolerance?` {column: RMS}, `offset_s?` (added to the recording's times), `max_lag_s`=0.5, `out?` | the real robot beside the last analysis, each column against its channel on the recording's own times: `{passed, channels: [{column, channel, unit, samples, bias (simulation − real), rms, max_error, max_error_time, nrms (RMS / range), correlation, lag_s (positive: the simulation late), tolerance, passed}], files}`; `out` writes each column's `comparison-<column>.csv`, `report.md`, `report.html` (each channel's real and simulated values drawn over each other and their difference below, offline) and `junit.xml` |
| `analysis.overlay` | `channel`, `measured?` {`path` (CSV, bag, serial log as `analysis.compare` reads), `column`, `time`="time", `offset_s`=0}, `formula?` (in `t`, with `+ - * / ^`, `sin cos exp sqrt log abs …`, `pi`, `g0`), `vars?` {name: value}, `runs?` (2–50), `path?` (.svg \| .png) | the last analysis's channel with what it is compared with on one chart: the measurement as points, the formula as a line, and the band its runs spread over with other seeds (mean ± 1.96 σ). `{channel, unit, samples, vs_measured{samples, rms, bias (simulation − measured), max_abs, at}, vs_formula{…}, band{runs, method, mean_width, measured_inside}, figure}`. Errors: `unknown_channel`, `invalid_formula` (where it stops reading), `invalid_param` |
| `analysis.calibrate` | `recording` {`path` (CSV, bag, serial log), `format?`, `topics?[]`, `time`="time", `offset_s`=0}, `channels` {column: channel}, `params` [{`target` (`object.setting` \| `environment.setting`, as experiment factors), `min`, `max`, `start?`}], `budget`=40, `seconds?`, `out?` (.md) | the parameters that bring the last analysis's world closest to a real recording: every evaluation runs the world again with them; bounded Levenberg–Marquardt on each channel's error over its range. `{params[{target, value, sigma (one standard error, from the Jacobian), min, max, start}], cost, rms[{column, rms}], runs, converged, history[]}`; `out` writes a table. Errors: `invalid_param` (a target the world does not have), `unknown_channel`, `unsupported` (no analysis of a world) |
| `material.calibrate` | `test`: `tensile` \| `heating` \| `damping`, `data` {`path`, `x`, `y`} (strain and stress; time and temperature; time and displacement), `stress_unit`=MPa \| Pa, `mass_kg?`, `area_m2?`, `specific_heat?` | a material's or a model's numbers from a laboratory curve, fitted to the law the simulation uses: tensile → `E_pa`, `yield_pa`, `ultimate_pa` on the structural solver's bilinear law (elongation: the last strain); heating → `ambient_c`, `start_c`, `tau_s` (and `h_w_m2k` with mass, area and specific heat); damping → `amplitude`, `zeta`, `omega_rad_s`, `phase_rad`, `offset`, `frequency_hz`. `{test, params{}, sigma{}, rms, samples, converged, model}` |
| `analysis.report` | `kinds?`: any of `motion`, `joints`, `contacts`, `fatigue`, `spectrum`, `energy`, `power` (all without it) | the render's reports, one key each: `motion` [{body, name, path_m, max_speed_m_s, max_acceleration_m_s2, rise_m, displacement_m}], `joints` [{joint, name, kind (linear | rotary), min_mm, max_mm (a slider's travel), speed_unit, drive_unit, peak_drive_n (a slider), min_angle_deg, max_angle_deg, max_speed, peak_force_n, peak_torque_nm, peak_drive_nm, peak_power_w, work_j}], `contacts` {bodies: [{name, peak_force_n, peak_time_s, impulse_ns}], impacts: [{time, source, code, message}]}, `fatigue` [{part, material, damage, repetitions, life_s, peak_amplitude_pa, cycles}] (the parts whose stress was solved), `spectrum` [{body, channel, frequency_hz, amplitude_m_s2, near_mode_hz, near_mode_part}], `energy` {kinetic_end_j, potential_change_j, mechanical_change_j, battery_out_j, joint_work_j, device_heat_j}, `power` [{device, name, mean_w, peak_w, energy_j, battery, soc_start, soc_end, runtime_s}] (`runtime_s` null when the battery does not run down) |
| `analysis.export` | `path` (.html or .json), `format?` (from the extension), `language?`: `en` (default) or `tr`, `video?`: true or `{from, to, fps, speed, width, height, object, overlay}`, `experiment?`=true | writes the last analysis: an HTML page (the energy, speed, height, stress and power charts drawn in it, a falling sheet's lift, drag, air cushion and tilt, a flexible body's bending, the reports as tables, the events; nothing outside the file; a flexible body is one body in the reports, by its middle) or JSON (the run's figures, `summary` as `analysis.summary` gives it, `reports` as `analysis.report` gives them, `events`) for a CI job to check. `video` puts the replay in the page as a moving picture (as `analysis.video` makes it; beside a .json file as a .gif); the session's last `experiment.run` goes in first, with its verdict, criteria and every run (`experiment: false` leaves it out); `{path, format, bytes, video, experiment}` |
| `report.build` | `path` (.html \| .md \| .pdf \| .json), `purpose?`, `plots?` [channel], `sections?` [`purpose`, `project`, `boundary`, `models`, `picture`, `measurements`, `plots`, `faults`, `reliability`, `theory`] = all | an engineering report of the last analysis: the purpose, the parts (kind, material, mass, fixed), the boundary conditions (gravity, ambient, friction, fixed parts, joints, cables), the models and solver settings, a picture of the end, each channel's min, max and final, plots, the faults and warnings, the reliability report and the experiment's metrics beside their theory values. HTML with the pictures inline, Markdown with them beside it (`<name>_files/`), PDF, JSON. `{path, format, sections[], bytes, files[]}` |
| `analysis.data` | `path` (.csv \| .json \| .parquet \| .arrow \| .h5 \| .vtu \| .xdmf \| .stl \| .glb \| .step), `level`: `summary` \| `stats` \| `reduced` \| `region` \| `raw` = raw, `channels?[]` (names or prefixes), `from?`, `to?` (s), `points`=2000, `time?` (.vtu .xdmf .stl .glb .step: the moment), `object?` (.vtu .xdmf) | the last analysis's results as a data file: each channel's min, max and final (`summary`), its mean, sd, min, max, RMS, 5 / 50 / 95 % and final (`stats`), the series reduced to `points`, a window (`region`) or all of it (`raw`); CSV (metadata as `#` lines), JSON or Parquet (double columns, the metadata as key–value pairs); `.vtu` a solved part's stress field (von Mises, displacement, strain, principal stress at the nodes) or a temperature field; `.stl` and `.glb` the world's solids at the moment. Every file carries `run_id`, the frame and units, the sampling. `{path, format, level, rows, columns, bytes, metadata{}}` |
| `analysis.provenance` | `run_id?` (default: the session's last run) | the run's record: `run_id` (UUID v7, ordered by time), `kind` (`analysis` \| `experiment`), `made_at`, `version`, `commit`, `platform`, `runtime`, `processors`, `world{title, sha256}` (the saved world without its preview), `inputs[]` (each design and custom part with its SHA-256: circuits with their code, generated geometry), `seed`, `settings` (the call's parameters or the experiment's spec), `took_s`, `results_sha256` (an analysis: every channel's samples bit for bit; an experiment: every run's seed, levels and values). `analysis.run` and `experiment.run` return it as `provenance`; it goes into `experiment.json`, `report.md`, `junit.xml` and the analysis export. Errors: `no_run`, `unknown_run` |
| `analysis.frame` | `time`, or `event` {`code?`, `source?`, `index`=0 (−1 the last), `offset_s`}, or `peak` {`channel`, `of`: max or min, `offset_s`}; `eye?`, `target?` or `object?`, `width`=320, `height`=240, `fov_deg`=60, `output?` and `style?` as `render.frame`, `overlay?`: `stress`, `fatigue`, `temperature` or `speed`, `overlays?` [{`kind`, `alpha`=1}], `scale?` {`min`, `max`, `palette`: heat, viridis, inferno, coolwarm or grey, `log`}, `deform_scale?`, `shadows`=true | a picture of the replay at that second (every body where the recording had it, its shadow on what is under it) as `render.frame` gives one, with `time`; an overlay paints each body by its stress against its yield, its fatigue damage (log₁₀), its temperature or its speed and adds `scale` and each body's value (`values`) The replay draws what the recording kept: its cloths' particles, its flexible bodies' pieces, its liquids and the water's waves at that time.. The moment can be an event of the recording or a channel's peak (`moment` says which, `unknown_event` lists the recorded codes, `out_of_range` outside the recording); between two samples the bodies are placed between them and the frame says `interpolated` (`sample_time` the sample before). The overlays' scale is the whole recording's range unless `scale` gives one, so a colour is the same value in every frame; several `overlays` blend by their `alpha` (`overlays` in the reply); `deform_scale` draws each solved part by its surface bent by its displacement times that. Overlays also `safety_factor` (low drawn red), `displacement`, `velocity`, and as lines over the picture `contact_forces` (arrows, `arrow_scale` m/N) and `streamlines`; a solved part under `stress`, `safety_factor` or `displacement` is coloured node by node on its own surface. Each layer comes back in `legend` [{kind, unit, min, max, palette, log, reversed, per_node or lines}]; `notes` name the parts no stress was solved for and kinds not kept per part (`strain`, `heat_flux`, `pressure`); an unknown kind is `unknown_overlay` with the likely one, and `render.frame` answers the analysis-only kinds `unsupported` With the `temperature` overlay a part that has a temperature field is coloured point by point from its cells. More overlays: `strain` (equivalent strain at the solved parts' nodes, m/m), `principal_stress` (the largest principal stress, Pa), `mode_shape` (with `mode`=1 and `deform_scale`: the part bent into that vibration mode; needs `fem` `modal`), `heat_flux` (k·|∇T| from a temperature field's cells, point by point, W/m²), `pressure` (the liquid's pressure on a wetted surface, from the nearest patch, Pa); as lines: `current_density` (each cable in a circuit coloured by |I| over its gauge's cross-section, A/mm²), `voltage_drop` (the voltage each cable drops, V), `center_of_lift` (each wing's centre of lift, its strips' points weighted by their lift, as a cross with its lift's arrow, N; `arrow_scale`). Line overlays are hidden behind bodies (`occlude`=true). |
| `analysis.moments` | `most`=10, `from?`, `to?` (s), `codes?` | what happened in the last recording, the hardest first: parts that broke, joints and cables that let go, then blows by the energy they struck with: `[{time, kind (break, parting, impact, event), code, object, message, point, radius_m, speed_m_s, energy_j}]`; `codes` takes events of those codes instead |
| `analysis.video` | `path` (.gif or .mp4), `from?`, `to?` (s) or `around` {`event` or `peak` as `analysis.frame`, `before_s`=0.5, `after_s`=0.5}, `fps`=20, `speed`=1 (0.5: slow motion), `width`=480, `height`=360, `fov_deg`=50, `eye?`, `target?` or `object?`, `overlay?`, `overlays?`, `scale?`, `deform_scale?`, `shadows`=true, `style`=flat or real as `render.frame`, `quality`=70 (1 … 100, an .mp4's) | the replay as an animated GIF (to 1280 × 960, 1500 frames) or an MP4 (H.264, to 1920 × 1080, 18000 frames, its sides even), frame by frame as `analysis.frame` draws it, each frame's time in its corner. Without `object`, `eye` or `target` one view holds everything that moved, from nearly level when it moved up or down more than across (a fall); `{path, bytes, frames, width, height, fps, from, to, eye, target}`; frames between two samples are marked * after their time. `closeups` (true, or `{most=3, slow?, zoom=1, codes?}`) finds the recording's breaks and hard blows (`analysis.moments`), goes in to each past whatever stands in front of it and slows down there, the film's speed beside the time; they come back as `moments` with the `rate` each was filmed at. `cameras` (`[{name, eye?, target?, object?, view?: front, back, left, right, top, iso, fov_deg?, closeups?}]`, to 16) films the same run at the same times, a file each (`run-side.mp4` from `run.mp4`), in `films` |
| `analysis.thermal` | `object?`, `time?` | without `object`: the heated parts with their grid (`nx`, `ny`, `nz`, `dx`…), heat sources, peak and history (max, mean, power); with it: that part's temperature grid at the frame for `time` (`values_c`, `values[(k·ny + j)·nx + i]`), min and max |
| `analysis.heat_field` | `object?`, `time?` | the temperature inside a part (a part whose material and shape ask for it holds a grid of cells on its solid): without `object` the parts that have one (`cells`, `hottest_c`, `coldest_c`); with it each cell's centre in the object's frame (`centres`, x, y, z each, m) and its temperature at `time` (`values_c`) |
| `analysis.lidar` | `object?`, `time?` | the LiDARs' recorded scans (up to 20 a second): without `object` `[{object, name, scans}]`; with it the scan nearest `time`: `origin` and `points` (x, y, z each, world, m). The other sensors' readings are channels: `analysis.channels` with `prefix` `sense/` (line sensors' reflectance, output and spot, IMU acceleration and turn rate, compass heading, GPS fix, encoder count and rpm, camera exposure and frame rate) |
| `analysis.stress_field` | `object`, `time` | a solved part at the nearest frame: `nodes` (x, y, z each, m), `surface` (triangles), `von_mises_pa`, `displacement_m` and `fatigue_damage` per node |
| `analysis.modal` | – | `[{object, name, frequencies_hz}]` of the parts whose natural frequencies were solved |
| `analysis.flow` | `time?` | without `time`: the air flow's frames (`cd`, `cl`, `drag_n`, `strouhal`, grid, `converged`); with it: the nearest frame's slice (`ux`, `uy`, `pressure_pa`, `vorticity`, `solid`) and its streamlines |
| `analysis.events` | `from?`, `to?`, `kind?`, `code?`, `max`=1000 | the analysis' events `[{time, source, kind, code, message, message_tr, value}]` (`message` in English, `value` an impact's force in N, a part's temperature …) |
| `analysis.query` | `channel` or `channels[]`, `op`, `from?`, `to?`; `p` (percentile), `level` and `direction`=both (crossings, time_above), `band`=0.02 (settling), `with` (correlation, phase), `hz` (phase), `max_peaks`=5 (fft) | a question asked of a channel of the last analysis: `min`, `max` (with `at`, its time), `mean` and `rms` (time-weighted), `integral` (trapezoid, unit × s), `derivative` (central difference, a series in unit/s), `percentile`, `crossings` (their `times`), `time_above` (s), `settling` (s to stay within ±band × the step of its final value), `overshoot` (% of the step), `fft` (`peaks` [{hz, amplitude}], Hann window), `correlation` (Pearson), `phase` (degrees, + when `with` leads) → `{channel, op, value, unit, samples, rate_hz, …}`; `unknown_channel` with the likely name |
| `analysis.field` | `kind`: temperature, stress, displacement, velocity or pressure; `object` (temperature, stress, displacement); `time?` (the last frame); `at`: `[x, y, z]`, a line `{from, to, n=20}` or a square of a plane `{origin, normal, size, n=10}` | a field's values at points: inside a heated part (°C, the part's frame), in a solved part (von Mises Pa, displacement m with `vectors`, its tetrahedra interpolated; the part's frame), in the 3D air flow (m/s with `vectors`, Pa; world frame) → `{kind, unit, time, frame, points, values, vectors?, value?}`; a point outside is `null` |
| `analysis.findings` | `severity?` (critical, warning or info: that and worse), `kinds?[]` | the run's important happenings found by themselves `[{code, time, until?, objects, severity, value, unit, limit, count, message}]`: `overcurrent` and `overheat` (the parts' own limits), `stall` (a motor drawing current with its shaft still ≥ 0.2 s), `yield` (a solved part past its yield stress, or a flex part yielding), `break`, `oscillation` (a joint's or body's swing growing half as large again), `cable_break`, `nonconvergence` |
| `analysis.reliability` | `determinism`=false, `determinism_s`=0.2 | how far the last analysis' numbers can be trusted: `{verdict: ok, caution or unreliable, reasons, skipped, checks}`; each check `{status, value, unit, threshold {ok_below, caution_below}, note, enable?}`: `time_step` (the run against half the step, % of a channel's range: < 2 ok, < 10 caution), `order` (against the mechanics solved first, the same), `energy` (the ledger's unexplained share of all that flowed: < 1 %, < 5 %), `contacts` (the deepest contact and widest joint gap, mm; a model limit passed is unreliable), `circuit` (steps not converged, a stopped solver), `fem` (peak stress on a finer mesh: < 5 %, < 15 %), `cfd` (unsettled frames, the grid's uncertainty), `determinism` (two short runs from the same seed, their recordings' SHA-256 alike). A check not run is `skipped` with `enable`, what turns it on |
| `analysis.trust` | `results?` | each result of the last analysis by itself (`motion`, `loads`, `flexible_bodies`, `stress`, `fracture`, `temperature`, `circuit`, `drag_and_lift`, `air_flow`, `liquids`, `vapour_and_gas`, `hydraulics`, `magnets`, `cables`; those the recording holds): `{classes: {name: meaning}, results: [{result, class, why, method: {solver, operators}, uncertainty?: {value, unit, of}, validated: {rows, worst, ids}, enable?}]}`. `class`, the best first: `verified` (converged here, and its method was checked against theory or measurement), `converged`, `unchecked` (not compared in this run; `enable` says what compares it), `unsettled` (a finer step, mesh or grid still moves it), `out_of_range` (past the range a model was checked in), `unsupported` (something the engine does not compute decides it), `unstable`. `uncertainty` is only what was measured; `operators` are `sim.operators`' ids, `validated.ids` `validation.list`'s |
| `validation.list` | `subject?` (the ids' first part: `mech`, `fem`, `heat`, `cfd`, `liq`, `el` …), `search?`, `id?` | what the engine's methods were checked against, the [validation page](en/guide/12-validation.md)'s rows as the tests last measured them: `[{id, subject, section, quantity, theory, simulation, error, relative, tolerance, deviation_pct}]` |

In Python: `sim.analysis(seconds=1)`, `sim.channels("body/")`, `sim.channel(["body/O1/pz"])`, `sim.report("motion", "energy")`, `sim.export("run.html", video=True)`, `sim.video("run.gif", speed=0.5)`, `sim.frame(0.5, overlay="stress")`, `sim.thermal()`, `sim.stress_field("O3", 0.5)`, `sim.flow(0.5)`.
Through MCP `run_analysis`, `list_channels`, `plot_channels` (the chart as a picture, its lines' labels and numbers in text)
`analysis_report`, `render_replay` (the replay at a second as a picture, painted by a field), `replay_video` and
`export_report`.

### Experiments

| Method | Params | Result |
|---|---|---|
| `experiment.run` | `spec` (an experiment as in [the guide](en/guide/13-experiments.md): `name`, `duration`, `sample_interval`, `repeats`, `seed`, `tolerances`, `firmware`, `factors`, `metrics`; a campaign: `sampling` (`grid`, `random`, `latin`), `samples`, `parallel`, `batch` (every core, none kept free), each factor's `distribution` (`uniform`, `log`, `normal`), and the result's `campaign` (each metric's n, mean, sd, min, p5, median, p95, max and `rho` with each factor); `from_checkpoint`: a checkpoint's id (`sim.checkpoint`): every run starts from its own copy of that state, `duration` counts from it, the factors are commands given then (`actuator.<name>.voltage|duty|speed|torque|angle`) and there is one run a combination (the random generators are part of the state); the result says `from_checkpoint {id, time, hash}`; snake_case or camelCase, a factor's levels as numbers or text) or `file` (a saved one), `out?` (a folder) | runs the loaded world, or the spec's `world_file`, for every combination of the factors with its seeded repeats, each run from the world's start, every metric reduced and judged by its criterion; `{name, world, made_with, took_s, throughput {batch, cores, wall_s, runs_s, runs_per_s, speedup (the runs' own time over the wall time), mean_run_s}, runs_total, runs_failed, runs_accepted, passed, combinations: [{levels, runs, accepted, metrics: [{name, source, reduce, accept, n, mean, sd, ci95_low, ci95_high, min, max, theory, difference, passed}]}], runs: [{combination, seed, levels, values, accepted, missed, error}], files}` (`difference`: the mean's distance from a metric's `theory`, as a share of it). `out` also writes `runs.csv`, `summary.csv`, `report.md`, `experiment.json` and `junit.xml` (every run a test case, for CI). A definition that cannot run is refused with every problem at once; `sim.status` says how many runs are done and `sim.cancel` stops it |
| `experiment.optimize` | `spec`: `name`, `duration`, `sample_interval`, `repeats`=1 (seeded runs a trial, averaged), `seed`, `firmware`, `metrics` (as an experiment's; their `accept` criteria are the design's constraints), `variables` [{`target` (as a factor's), `min`, `max`, `integer?`, `start?`}], `objective` {`metric`, `goal`: `min`, `max` or `target` with `target`: a number} or `objectives` (the search follows the first; with more, the Pareto front of the tried designs), `budget`=40 (trials at most), `method`: `cmaes` (default), `bayes` (a slow run: a Gaussian process and the expected improvement, few trials) or `random`, `population?`; or `file`; `out?` (a folder) | the best design values: every trial runs the loaded world (or the `world_file`) as an experiment runs it, the search is CMA-ES (it learns the direction and the step from the ranked trials: no gradient, noise and coupled variables taken), a design outside a criterion ranks after every one inside them, the nearer the better; `{name, world, made_with, method, took_s, trials_total, generations, converged, stop, best: {trial, generation, levels, values, objective, feasible, violation, missed}, history (the best objective by generation), pareto, trials, files}`. `out` writes `trials.csv`, `optimize.json`, `report.md` and, with two objectives, `pareto.svg`; `sim.status` follows it and `sim.cancel` stops it `method`: `nsga2` breeds a Pareto front over generations (several objectives, constraints by the metrics' acceptance). A variable can be `choices` [values] (a library part, a material) instead of a range. `robust` {`runs`=8, `tolerances` {target: ±}, `reduce`: `worst` \| `mean_k_sigma`, `k`=2} judges each trial against its tolerances. `fidelity` {`duration`, `keep`=0.5} screens NSGA-II's children with short runs first (`fidelity`: `low` in the trials, never a result). The result adds `sensitivity[{variable, objective, spearman}]` and each trial's `objectives[]`. |
| `task.open` | `path` (a task file, as [robotwin.task](../python/robotwin/task.py) writes them) or `task` (its JSON); `world?`, `example?`, `seed?` run the same task in another world | loads the task's world as `world.load` does (its world, seed, firmware, sensors and `load_options`) and follows its episodes: every `sim.step` after it is a step, judged as robotwin.env judges it (the values from what the step observed, else read without a sensor's noise; the reward, the success or failure reward on the step that reaches it; the episode ends at success, at failure, at a failed part or a halted solver unless `terminate_on_failure` is false, or at `max_episode_steps`), and `world.reset` starts the next. `{name, world, dt, frame_skip, max_episode_steps, values, reward, success, failure}`. A task that cannot be used is refused with all its problems (`bad_task`); loading another world closes it |
| `task.status` | – | `{name, episode, step, return, ended` (`null` while it runs, `success`, `failure` or `steps`), `values` (each value at the last step), `episodes: [{episode, steps, return, end, time_s}]` (`end`: also `reset` for one cut short), `success_rate, mean_return}`; without an open task `-32001` |
| `task.close` | – | `true` when a task was open; the world stays loaded |
| `experiment.replay` | `path` (an `experiment.json` written with `out`) or `run_id` (an experiment of this session), `out?` | the experiment's result run again, with `replay_of` (the recorded run's id) and `same_results` (its results' SHA-256 matches). The world must be the one recorded: otherwise `provenance_mismatch`, with both worlds' SHA-256 as `received` and `expected`. An `experiment.json` saved before 0.13 has no record: `invalid_param` |
| `experiment.result` | `run_id?` (default: the last experiment) | the experiment's result as `experiment.run` gave it, with its `provenance`: to set two experiments side by side (the MCP tool `experiment_compare`). Errors: `unknown_experiment` |
| `experiment.diagnose` | `run_id?` (default: the last experiment), `seconds?` (the replays' length; default the experiment's duration) | `failed[]` (each failed run: `combination`, `seed`, `levels`, `missed` or `error`); `factors[]` strongest first (`failure_rate` per level, `rank_correlation`: Spearman of a numeric level with failing, + failing as it grows; `strength`); `failed_run` and `reference_run` (a passing run, the same seed when there is one), both recorded again; `first_deviation` (`channel`, `unit`, `time`, `failed`, `reference`, `from_start`: the first channel to go more than 5 % of the passing run's range apart; one apart from the first sample, a setting the factor changed, only when nothing goes apart later); `suspects[]` (`cause`: a finding kind, `objects`, `time`, `confidence`: `high` \| `medium` \| `low`, `evidence[]`): the failed run's happenings the passing run did not have, high when critical and before or within 0.1 s after the deviation. Nothing failed: empty `failed`, not an error. Errors: `unknown_experiment` |
| `experiment.uncertainty` | `run_id?` (default: the last experiment), `bins`=12 | a sampled experiment read as a Monte Carlo study: `{runs, success{passed, failed, rate, wilson95[lo, hi]}, parameters[{factor, coefficient (logistic regression of failing on the standardised levels), odds_per_sd, spearman_with_failure, mean_passed, mean_failed}] (the strongest first), metrics[{name, n, mean, sd, ci95[lo, hi], p5, p50, p95, histogram{edges[], counts[]}}]}`. Factors can be given as a manufacturing tolerance: `nominal` with `tolerance` (±, absolute) or `tolerancePercent` |
| `experiment.regression` | `run_id?` (default: the last experiment), `run?` (1-based; default the first failed), `out` (a folder) | a regression test for a run: `world.rwworld` (the experiment's world with the run's factor levels set in it), `experiment.json` (one run with the run's seed and the same metrics and acceptance, as `experiment.run {file}` reads it) and `test_regression.py` (a pytest that runs it through the headless server and asserts it passes). `{files[], run{combination, seed, levels{}, missed?, error?}, reproduces}`. Error `no_failed_run` |
| `experiment.cause` | `run_id?` (default: the last experiment), `event?` (its code; default the first fault the passing run did not have), `verify`=false, `seconds?` | why a failed run's fault happened: the failed run and a passing one replayed; the fault and the events before it that the passing run did not have, chained through what is linked to it (the same object, a joint, a cable); the factors that differ as causes, each tried with `verify` (the failed run again with that one factor at the passing run's level): `certain` when the fault goes, `ruled_out` when it stays, `possible` untried. `{failed_run, reference_run, event{time, code, source, message}, chain[{time, code, source, message, relation, before_s}], causes[{factor, failed_level, reference_level, verdict}], verified}`. Errors `no_failed_run`, `no_passing_run`, `unknown_event` |
| `experiment.diff` | `a`, `b` (run ids), `run_a`=1, `run_b`=1, `at`: {`time`} \| {`event`: code} \| {`cycle`: n, `object`, `by?`: `turn` \| `scan`}, `quantity`: `position` \| `speed` \| `temperature` \| `stress` \| `geometry` = position, `object?` (stress, geometry: the part), `width`=320, `height`=240, `palette`=heat | two experiments' runs replayed and compared at the same moment (a time, each at its own first event of a kind, or each at the start of the same cycle: an object's n-th turn, its spin added up, or a PLC's n-th scan): each object's difference in place, speed and temperature, and a picture of the first run's scene with every object coloured by its difference. `stress` and `geometry` compare inside a part: both runs analysed to their moment, node by node on the first run's mesh |σA − σB| (von Mises, Pa) or the distance between the deformed nodes (m), the part coloured point by point and the rest grey. `{a{run_id, run, time}, b{…}, quantity, objects[{object, name, position_m, speed_m_s, temperature_c}], largest{object, name, value}, part?{object, unit, max, a{frame_time, nodes, max_von_mises_pa, max_displacement_m}, b{…}}, picture{width, height, data, png, scale{min, max, unit, palette}}}`. Error `unknown_event` (a run without that event or cycle) |
| `experiment.start` | `spec` (as `experiment.run`), `budget?` {`cores`, `memory_mb`, `seconds`}, `cache?`=false, `checkpoint?` (a path), `resume?` (a path) | an experiment in the background, beside others: on at most `cores` cores, no new run started while the process holds more than `memory_mb`, stopped at `seconds` (state `over_budget`). `cache`: a run done before in the session with the same world, definition, levels and seed is given again, not run. `checkpoint`: each run written as it ends (a line naming the experiment and its world, then a line a run); `resume`: the runs a checkpoint of the same experiment and world has are not run again (another's is refused on `resume`). The result says how many were `resumed` and `cached`. `{experiment_id, total, state, resumed}` |
| `experiment.status` | `experiment_id?`, `wait_s?` | `{experiment_id, name, state: running \| paused \| done \| cancelled \| failed \| over_budget, done, total, passed, failed, elapsed_s, eta_s, result?}` (the result as `experiment.run`'s, with its run id, when done; `wait_s` waits for the end that long); without an id every background experiment |
| `experiment.pause` / `experiment.resume` / `experiment.cancel` | `experiment_id` | a paused experiment starts no new run; a cancelled one stops its runs at their next step. The status |
| `experiment.estimate` | `spec` | how long it will take, from one run of its first levels: `{runs, seconds_per_run, cores, estimate_s, memory_mb_per_run}` |
| `experiment.gpu_batch` | `boxes` [{`name?`, `size` [x, y, z] m, `mass` kg, `friction`=0.5, `fixed`=false, `position` [x, y, z] m, `turn?` [w, x, y, z], `velocity?` m/s, `spin?` rad/s}] (1 … 64), `runs`=1000 (≤ 1 000 000), `seconds` or `steps`, `step`=1/60 s, `substeps`=8, `passes`=4, `gravity`=9.80665, `vary?` {`position_m` (σ), `velocity_m_s` (σ), `turn_deg` (σ, about a random axis), `friction` (± share)}, `seed`=1, `device`=auto \| cpu \| gpu, `ends`=false (≤ 20000 runs) | many runs of a world of boxes on the ground at once, each from its own seeded start: on the GPU one thread a run (XPBD in small steps, the contacts of the ground and of box faces, Coulomb friction, inelastic contacts), else the same algorithm across the CPU's cores. `{device, runs, steps, seconds, runs_per_s, boxes: [{name, mean [x, y, z], spread [x, y, z], lowest, highest, moving (runs it ends faster than 1 cm/s in)}], ends?: [[[x, y, z, qw, qx, qy, qz]…]…]}`. Two edges crossing are not met. A GPU asked for where there is none: `invalid_param` with why |

An agent runs a whole experiment and its report without the app: `world.load`, `experiment.run`, `analysis.run`, then
`analysis.export` with `video` gives one page with the verdict, every run, the replay and the charts.
`python/examples/paper_drop.py` does it for the A4 paper drop (three tips, each judged by its landing time, how far its
air rocks it and whether it lies still after) in under fifteen seconds. In Python `sim.experiment(spec, out="results")`;
through MCP `run_experiment`.

### Sensors

| Method | Params | Result |
|---|---|---|
| `sensor.list` | – | descriptions (`name`, `type`, `object`, limits, resolution) |
| `sensor.types` | – | types available to `sensor.add` |
| `sensor.read` | `name` or `names[]` (none = all except cameras), `truth?` (with `name`) | reading(s); every reading has `time`; `truth: true` adds `truth`, the same reading at the same instant without the sensor's noise |
| `sensor.add` | `type`, `name?`, `object?`, `offset?` [x,y,z] (object frame), `rpy_deg?`, `temporary?` (the run's only: not saved with the world), type parameters (top level or nested in `params`); any sensor also takes `rate_hz` (its own sampling clock), `latency_s` (sampling to delivery), `baud` and `message_bytes` (a serial sensor: the message's transfer, 10 bits a byte, adds to the delivery; a GPS's message is 72 bytes by default) | description |
| `sensor.remove` | `name` | bool |
| `sensors.record` | `sensors?[]` (none = all except cameras), `observe?[]` (`pose:`, `pin:`, `part:`, `machine:`), `rate_hz` = 100, `duration_s` = 1, `align`: `hold` \| `nearest` \| `linear` = `hold`, `path?` (.csv) | runs the world and records on one time axis: `times[]` and `channels{"imu.linear_acceleration.z": {measured[], truth[], sampled_at[], delivered_at[]}}`. `truth` is the noise-free value at the row's instant; a sensor with its own `rate_hz` samples on its clock (rows between repeat its last sample with `hold`, take the nearer one with `nearest`, are drawn between two with `linear`); `delivered_at` adds `latency_s` and a serial message's transfer. `observe` channels are true values. `warnings[]`: `rate_above_sensor` with `expected` when the record is faster than the sensor. With `path` a CSV (t, then each channel's four columns) and `channel_names[]` instead of the arrays. Errors: `unknown_sensor` (with the names there are), `invalid_param` |
| `fusion.ekf` | `imu`, `gps`, `odom?`, `duration_s`=10, `rate_hz`=100, `gps_hz`=5, `gps_sigma?` (the sensor's `noise`, else 1 m), `heading`=true, `gps_outage?` [t0, t1], `path?` (.csv) | runs the world and fuses its GPS and IMU (and an odometer's speed, the IMU's attitude heading at 10 Hz) with an extended Kalman filter, state [x, y, heading, speed, gyro bias, accelerometer bias]; against the GPS antenna's true place at every step. `{rms_m, max_m, final_sigma_m, biases{gyro, accel}, gps_sigma_m, outage{start, end, error_at_end_m, sigma_at_end_m, error_1s_after_m}?, track{t[], est[[x,y]], truth[[x,y]], sigma[]}, path?}`. Errors: `invalid_param` (a sensor of another type), `no_fix` |
| `fusion.slam` | `lidar` (a LiDAR on an object), `drive?` {`path` [[x, y], …], `speed`=0.3} (the object moved along it; else the world runs `duration_s`), `rate_hz`=10, `resolution_m`=0.05, `particles`=30, `beams`=90, `odom_noise`=0.02, `extent_m`=12, `path?` (.pgm) | 2D SLAM from the LiDAR and the odometry (the true motion with noise in proportion): a particle filter on an occupancy grid. The map is set against the world: each occupied cell's distance to the nearest solid at the sensor's height. `{map_error_m, map_error_p95_m, occupied_cells, pose_rms_m, final_pose_error_m, scans, map{width, height, resolution_m, origin}, path}` |
| `hil.connect` | `board`, `port?` (COM5, /dev/ttyACM0) or `tcp?` (host:port), `baud` = 115200, `wait_hello` = true, `slow_ms` = 50, `realtime` = true | a real board running a sketch with the RobotWinHil library (`tools/hil/RobotWinHil`, protocol RWHIL/1) stands in for a world board: the world board's firmware stops, its pins follow the real board's writes (digital, PWM, servo pulse), its inputs go to the real board (millivolts, levels) when they change and every 100 ms of simulated time; the run keeps to the wall clock. Returns `{board, transport, firmware, connected}`. Events `hil_connected`, `hil_lost` (silent for 0.5 s), `hil_back`, `hil_slow` (echo round trip over `slow_ms`). Errors: `port_unavailable` (with the ports there are), `no_hello` (no hello in 2 s), `already_connected` |
| `hil.status` | `board?` | `links[]` with `{board, transport, firmware, alive, frames_in, frames_out, crc_errors, garbage, lost, round_trip_ms{mean, p95, max, samples}, last_frame_age_ms, outputs[]}` and `realtime` (as `sim.realtime`) |
| `hil.disconnect` | `board?` | the real board leaves: the world board's pins are let go and its own firmware runs again; `{disconnected}` |
| `hil.ports` | — | `{ports[]}`: the serial ports of this computer |
| `sim.realtime` | `lock?`: bool, `max_lag_ms` = 50 | keeps the run to the wall clock: it waits while ahead; when it cannot keep up it goes on and says how far behind it is. `{locked, lag_ms, worst_lag_ms, max_lag_ms, behind, behind_s, slowest{subsystem: firmware \| circuit \| mechanics, ms_per_sim_s}}`. Events `realtime_behind` (lag over `max_lag_ms`), `realtime_caught_up` |
| `modbus.client` | `plc`, `host`, `port` = 502, `unit` = 1, `outputs` = `coil:0` (`coil` \| `di` \| `hr` \| `ir`:offset), `inputs` = `coil:16` (`coil` \| `hr`:offset), `period_ms` = 20, `timeout_ms` = 1000 | a real PLC stands in for a world PLC over Modbus TCP: every period the world PLC's input levels I0–I7 are written to it (8 coils, or the low 8 bits of a holding register) and its outputs Q0–Q7 read back (8 coils or discrete inputs, or a register's low 8 bits). The world PLC's program stops; `plc.get` shows the real PLC's inputs and outputs. A failed poll turns the outputs off (event `remote_plc_lost`, then `remote_plc_back`). Returns `modbus.client_status`. Errors: `connect_failed`, `invalid_param` (an address that is not table:offset, inputs to a read-only table) |
| `modbus.client_status` | `plc` | `{plc, host, port, unit, outputs, inputs, period_ms, connected, healthy, polls, errors, last_error, round_trip_ms, outputs_now[], inputs_now[]}`; `last_error` names a server's exception (`Modbus exception 2 (illegal data address) to function 3`). Error `no_client` |
| `modbus.client_stop` | `plc` | the real PLC leaves; the world PLC's own program runs again. `{stopped}` |
| `twin.shadow` | `object` (the robot, or one of its parts), `url?` (rosbridge, `ws://host:9090`; without it the messages come by `twin.feed`), `joints_topic`=/joint_states, `pose_topic?` (`geometry_msgs/PoseStamped`, or `nav_msgs/Odometry` when the name has odom), `threshold_rad`=0.05, `threshold_m`=0.05, `timeout_s`=10 | a real robot's live shadow: its joint states and base pose pose a see-through copy of the world's robot (no physics, it touches nothing), by forward kinematics from where the simulation has the robot. Returns `twin.status`. Events `twin_diverged` (a joint or the base differs past its threshold; the value is the largest difference) and `twin_back`. Errors: `connect_failed`, `not_found` |
| `twin.feed` | `message` (a `sensor_msgs/JointState` {`name`[], `position`[]}, or a pose message), `topic?` (the joints topic) | a message from the real robot given directly (a recording, or a robot without ROS); returns `twin.status` |
| `twin.status` | — | `{robot, source, connected, joints_topic, pose_topic, messages, joints[{name, kind, real, sim, diff}], pose_diff_m, age_ms, diverged, threshold_rad, threshold_m, unknown[]}` (`unknown`: names in the messages the robot has no joint for) |
| `twin.stop` | — | the shadow ends and its ROS link closes; `{stopped}` |

Built-in sensors — world: `<object>.range` (HC-SR04 part: `range`, `in_range`, beam `from`/`to`, `echo_pulse`),
`<object>.encoder` (motor/servo port: `angle`, `velocity`, `ticks` @1440 cpr). Vehicle: `odom`, `imu`, `gps`,
and each mount by refdes (`value`, `triggered`, `range`).

Virtual sensor types (`sensor.add`), parameters with defaults:

| Type | Parameters | Reading |
|---|---|---|
| `imu` | `accel_noise`=0, `gyro_noise`=0 (σ), `filter_tau`=0.004 s | `orientation`, `rpy`, `angular_velocity` (sensor frame), `linear_acceleration` (specific force, ≈ +9.81 z at rest) |
| `gps` | `origin_lat`=41.0082, `origin_lon`=28.9784, `origin_alt`=40, `noise`=0 m, `noise_vertical` | `latitude`, `longitude`, `altitude`, `position_enu`, `velocity_enu`, `covariance_diagonal` (x = east, y = north) |
| `odometry` / `pose` | `noise`=0; `source`: `truth` (default) / `wheels`, with `cpr`=0 (encoder counts per wheel turn, 0 = ideal) and `velocity_tau`=0.05 s | `position`, `orientation`, `rpy`, `linear_velocity` / `angular_velocity` (body frame, ROS odometry), `linear_velocity_world`; `wheels` dead-reckons from the drive wheels' encoders like a real robot (starts at the true pose, drifts with slip, does not see a robot carried off) and adds `distance` |
| `lidar` | `samples`=360, `angle_min`=−π, `angle_max`=π, `range_min`=0.05, `range_max`=8, `layers`=1, `vfov_deg`, `noise`=0, `ignore_own`=true | LaserScan fields: `angle_min/max/increment`, `range_min/max`, `ranges` (null = no return; `layers × samples` values for 3D) |
| `range` | `range_min`=0.02, `range_max`=4, `noise` | `range` (null = no distance), `status`: `ok`, `below_min` (closer than `range_min`: `valid` false) or `no_return` (nothing within `range_max`), `hit_object` |
| `camera` | `width`=64, `height`=48 (≤640×480), `fov_deg`=60, `range_max`=20, `k1`, `k2` (−1 … 1), `p1`, `p2` (−0.1 … 0.1): the lens's Brown–Conrady distortion (a negative k1 is barrel: the rays at the edges reach further), `exposure_ms`=0 (0 … 1000): the shutter open that long while the camera moves, five looks back over it averaged (motion blur) | `encoding` "rgb8", `width`, `height`, `step`, `fx`, `fy`, `cx`, `cy`, `data` (base64, row-major from top-left) |
| `depth` | as camera | `encoding` "32FC1" (little-endian float32 metres, +inf = nothing) |
| `segmentation` | as camera | `encoding` "mono16" (little-endian uint16 per pixel: its class), `classes` [{id, name}] of those in view: 0 nothing, 1 floor, then board, component, body, model … (the same numbers every time) |
| `instance` | as camera | `encoding` "mono16" (each pixel's object, 0 for the floor and the sky), `instances` [{id, object, name}]: an object keeps its number from frame to frame |
| `pointcloud` | as camera | `encoding` "xyz32" (little-endian float32 x, y, z in the world frame, metres), `count` |
| `thermal_camera` | `width`=160, `height`=120, `fov_deg`=45, `netd_k`=0.05, `palette`: `iron` \| `rainbow` \| `gray`, `scale_min?`, `scale_max?` (°C), `sky_c?` (room − 20), `range_max`=50 | `encoding` "32FC1": each pixel's apparent temperature (°C, little-endian float32, row by row) as a radiometer reads it: the seen object's surface temperature through its material's emissivity with the room reflected, the ground at the room's temperature, the sky colder; NETD noise per pixel. `min_c`, `max_c`, `scale{min_c, max_c, palette}`, `objects{id: °C}`, `png` (the palette picture, base64) |
| `detector` | `width`=320, `height`=240, `fov_deg`=60, `miss`=0.05, `min_px`=64, `box_noise_px`=2, `confusion`=0.02, `range_max`=50 | an object detector: `detections[{object, class (the object's name), box [x, y, w, h], confidence, visible_px}]`, made from the instance picture as a trained detector makes them: each object missed at `miss`, more as its visible area falls below `min_px`, each box edge off by `box_noise_px`, now and then another class in view (`confusion`). The truth (`sensor.read` `truth`) misses nothing |
| `line` | `threshold`=0.4, `noise` | `value` (floor reflectance: black line ≈ 0.06, white ≈ 0.85), `on_line` |

A setting no real sensor has is refused with the setting and the reason (`invalid_param`), not clipped: `range_min` not below `range_max`, a negative distance, noise or rate, `samples` outside 1 … 4096, `layers` 1 … 64, `width` 1 … 640, `height` 1 … 480 (whole numbers), `fov_deg` outside (0, 180), `threshold` outside 0 … 1, `angle_min` not below `angle_max` or a scan wider than 2π.

Extending (C#): other modules register part sensors with
`SensorRegistry.RegisterProvider(runner => IEnumerable<ISimSensor>)` and new virtual types with
`SensorRegistry.RegisterType("name", (runner, spec) => ISimSensor)`; they then appear in `sensor.list`,
`sensor.read`, `sim.step observe` and the ROS bridges without API changes.

### Actuators

| Method | Params | Result |
|---|---|---|
| `actuator.list` | – | world: one per moving port (`type` motor / servo / joint, `modes`, motor constants; what it does now: `angle_rad`, `speed_rad_s`, `speed_rpm`; a motor's `voltage_v`, `current_a`, `winding_c`, `jammed`; a servo's `angle_deg` and `target_deg` on its 0 … 180° scale) and per PWM driver device; vehicle: wheel/prop motors (with their driver, `duty`, `voltage_v`, `current_a`, `speed_rpm` at the output shaft, `winding_c`, `jammed`, and a wheel's `detached` or a propeller's `broken`) and drivers |
| `actuator.set` | `name`, `mode`, `value`, `max_torque?`, `supply?`=6 V | see below |
| `actuator.release` | `name?` (all when omitted) | `true` — back to the circuit/firmware |
| `pin.write` | `board?` (object id/name/refdes; optional with one board), `pin` ("D5", "A0", "IO21"), `mode`: `high` `low` `input` `pullup` `pwm` (`duty` 0–1, `frequency`=490) `servo` (`angle` 0–180°, 50 Hz) `release` | pin state |
| `pin.read` | `board?`, `pin` | `voltage`, `level`, `mode`, `current`, `pwm_frequency`, `pwm_duty`, `overridden` |
| `drive.differential` | `v` m/s, `w` rad/s (+ = left), `left?`/`right?` motor ids, `base?`, `wheel_radius?`, `track?`, `mode`: `speed` (default) / `voltage`, `max_torque?`, `supply?`; vehicle: `max_speed`=0.6 | wheels used (motor, side, wheel speed / duty) |
| `drive.stop` | – | releases everything |

Actuation levels:

1. **Pins** — the firmware's view: hold a board pin at a level / PWM / servo pulse every slice. Best with
   `firmware: false` (or `firmware.enable {enabled:false}`), so the client *is* the controller and the signal
   still goes through the real circuit (drivers, H-bridges, servos).
2. **Drivers** — `mode: duty` on a PWM switch (motor-driver channel, FC MOSFET): its logic input is ignored
   while commanded. Vehicles: wheel/prop motors are addressed by refdes and resolved to their driver.
3. **Joints** (world mode) — ideal command of a moving port, bypassing the circuit: `voltage` (DC-motor
   torque–speed line from the part's motor constant, resistance and gear ratio), `duty` (= value × `supply`),
   `speed` (rad/s at the output shaft, limited by `max_torque`), `torque` (N·m), `angle` (servo horn, degrees,
   90 = centre, driven by the servo's own torque/speed model).

`drive.differential` (world) finds wheel motors (sideways axle), their side from the chassis frame (+x
forward of the base object, default: what the motors are fixed to), wheel radius and track from the
attached wheels, then commands output-shaft speeds. It is open loop: close the loop with `odom` for accuracy
(caster scrub and slip make the real turn rate lower). In vehicle mode it sets the drivers' duty
(`side speed / max_speed`, the track being the driven wheels' spacing; single-direction drivers cannot reverse).

### Flight (UAV, vehicle mode, quadcopter)

| Method | Params | Result |
|---|---|---|
| `flight.status` | – | `armed`, `powered`, `mode`, `throttle`, stick inputs, `target_altitude`, `altitude`, `roll`/`pitch`/`yaw` estimate, `motor_commands`, `props_broken`, `speed`, `distance`, `mass` |
| `flight.arm` | `armed`=true | status |
| `flight.set` | `throttle` 0–1, `roll` / `pitch` / `yaw` −1…1 (sticks: max 25° tilt, 3 rad/s yaw), `mode`: `angle` (manual throttle) / `altitude` (throttle = climb-rate stick, 0.5 holds), `target_altitude` m, `armed` | status |
| `flight.motors` | `duty`: [4] (null releases one) | raw motor PWM duties (overrides the flight controller) |

Arming in altitude mode centres the throttle (0.5) and holds the current height (≥ 0.6 m) unless
`target_altitude` is given. Positive pitch tilts nose-down (accelerates +x), positive roll rolls right
(accelerates −y), positive yaw turns left.

### Serial, firmware, circuit

| Method | Params | Result |
|---|---|---|
| `serial.read` | `board?`, `clear`=true | `{refdes: text}` since the last read |
| `serial.write` | `text`, `board?` | `true` (to the board's RX) |
| `firmware.set` | `board`, `hex` or `path` (Intel HEX; omit both to clear) | board — applied on the next `world.reset` |
| `firmware.build` | `board?`, `source` (the sketch's text) or `path` (.ino), `fqbn?` (from the board: `arduino:avr:uno`, `arduino:avr:nano`), `apply`=true, `timeout_s`=300 | builds the sketch and, when it builds, loads it on the board and starts the run again (a board of a world keeps it: a reset, a restore and an experiment's runs take it): `{ok, board, fqbn, diagnostics: [{file, line, column, severity, message}], flash_bytes, ram_bytes, applied, took_s, log?}`. A build that fails is an answer with its messages, not an error. An AVR board builds with arduino-cli (the headless tool's `--arduino-cli`, `ROBOTWIN_ARDUINO_CLI`, the one beside the program, then the PATH's; none: `no_toolchain`); an ESP32, a Pico or an STM32 placed in a world builds as the run starts, as in the app, and a failed build gives the compiler's own messages by the sketch's file, line and column too (from the cached failure as well); without a compiler, the run's sentence saying why |
| `firmware.enable` | `enabled` | status — resets the run |
| `firmware.registers` | `board?` (the first ATmega328P) | an Uno's or a Nano's registers as the program would read them now: `pc`, `sp`, `sreg`, `flags`, `cycles`, `r` [32], `io` {name: value} (reading takes no byte off the UART, latches no timer); an ESP32 in the hardware-compatible mode: `chip`: `esp32`, `cores` [{`core` pro / app, `pc`, `a` [16] (the window's a0–a15), `sar`, `ps`, `windowbase`, `cycles`}]. The ESP32's fast mode, the Pico and the STM32 boards run the sketch built for this computer and have no chip to look into |
| `debug.breakpoints` | `board?`, `lines` (line numbers, or `{file?, line}`: `file` a tab's name or index, the main .ino 0; `[]` clears) | an ESP32 in the fast mode, a Pico or an STM32 board: its breakpoints, kept over reboots; the state as `debug.state` |
| `debug.state` | `board?` | `halted`, and while halted `file`, `line`, `time`; `breakpoints`; `supported` (false for a sketch built before line hooks) |
| `debug.continue` | `board?`, `run_s`=0 | the stopped sketch goes on; with `run_s` the run steps until it stops again or that much time passed |
| `debug.step` | `board?`, `max_s`=1 | goes on to the next line any task of the sketch reaches, stepping the run until then |
| `firmware.memory` | `board?`, `space`=`data` \| `flash` \| `eeprom`, `from` (0x100 for data, else 0), `length`=256 (≤ 4096) | the memory now: `hex` (sixteen bytes a line), `bytes`, `size`, `sp`, `stack_bytes`, `program_bytes`, `eeprom_used`; an ESP32 in the hardware-compatible mode: `from` is an address (its data RAM 0x3FFAE000 by default) and `bytes` are null outside its RAM (the flash and the peripherals are not read) |
| `circuit.voltage` | `node`: net name, or `object:pin` in a world | volts; an unknown net (or a pin left unconnected) is `unknown_node` with the nearest name and the nets there are |
| `circuit.part` | `ref`: component object id, `object/R2` (part on a board), or a refdes | `devices` (id, type, failed, failure, `signals`: I, V, P, T …), `temperature`, `failed` |
| `circuit.signals` | `prefix`, `max`=500 | raw solver signals |

### Building a circuit

A circuit is built as a draft, part by part, its pins joined by net labels at their tips as the schematic editor joins
them; it is read back as a netlist with the electrical-rule check, run as the session's simulation and saved as a
project the app opens.

| Method | Params | Result |
|---|---|---|
| `circuit.new` | `title?` | the draft (as `circuit.netlist`) — an empty one |
| `circuit.open` | `path?` (.rwproj) | the draft — the project, or with no path the circuit loaded now |
| `circuit.edit` | `ops` (all or none, at most 500) | the draft and `results` (each edit's designator or net) |
| `circuit.netlist` | – | `title`, `parts` [{`ref`, `part`, `preset`, `params`, `pins` {pin: net or null}}], `nets` [{`name`, `ground`, `pins` ["R1.A" …]}], `unconnected`, `warnings`, `erc` [{`severity`, `code`, `message`, `ref`, `net`}], `firmware` [{`board`, `file`, `target`, `hex`, `source`}] |
| `circuit.dc_sweep` | `source` (a voltage source's ref, not a battery), `from`, `to` (V), `points`=51 (2 … 10001), `nets?` (default every net), `ambient?` | `source`, `values` [V], `nets` {name: [V]}, `current` [A out of the source's +], `failed` (points with no operating point; their values null). SPICE's .DC on the draft; the running simulation is not touched and nothing is damaged |
| `circuit.ac` | `source` (a voltage source's ref), `output` (a net), `reference`=GND, `from`=1, `to`=1e6 (Hz), `per_decade`=20, `ambient?` | `frequencies` [Hz], `db`, `phase_deg`, `corner_hz` (−3 dB; NaN if none): about the draft's operating point, as the circuit page's AC analysis |
| `circuit.noise` | `output`, `reference`=GND, `source?` (for the gain and the input-referred noise), `from`=1, `to`=1e6 (Hz), `per_decade`=20, `ambient?` (°C) | `frequencies`, `output_nv` [nV/√Hz], `rms_uv` [µV over the band]; with `source`: `gain`, `input_nv`, `input_rms_uv`; `parts` [{part, rms_uv, share}], `kinds` [{kind: thermal \| shot \| flicker \| voltage \| current, rms_uv}]. Resistors' thermal noise 4kT/R at their temperature, junctions' shot noise 2qI, MOSFET channels' ⁸⁄₃kT·g, flicker K_F·I^A_F/f, op-amps' input noise from their data sheets |
| `circuit.param_sweep` | `ref` (a part), `param` (its key, as the Properties panel: `resistance`, `position`, …; a mistyped one is refused with the likely key), `from`, `to`, `points`=21 (2 … 2001), `log?` (by decades; both ends above zero), `nets?` (default every net), `ambient?` | `ref`, `param`, `values`, `nets` {name: [V]}, `current` [A, the part's own], `failed`. SPICE's .STEP over the operating point on a copy of the draft: the part's value in the draft is not changed and nothing is damaged |
| `circuit.run` | as `world.load`: `seed`, `firmware`, `start` (rest | steady), `ambient`, `max_step`, `rel_tol`, `damage`, `sensors` | as `world.describe` — the draft loaded as the simulation; a snapshot taken after it restores this circuit |
| `circuit.save` | `path` (.rwproj) | the full path |
| `project.diff` | `a`, `b` (two .rwproj or two .rwworld) | `{same, changes: [{kind, subject, detail}]}`: what changed in the project's words — `part_added`, `part_removed`, `part_changed` (renamed, another part, values, moved), `net_added`, `net_removed`, `net_changed` (the pins it gained and lost), `firmware_added`, `firmware_removed`, `firmware_changed` (lines of the sketch, built again), `entry_changed` (the PCB, the assembly, the library, the Montaj); in a world `object_added`, `object_removed`, `object_changed` (moved, turned, size, material, mass, values, sketch), `cable_added`, `cable_removed`. The headless tool gives it as `--diff OLD NEW`, and `--textconv FILE` the file as text for git |

| `op` | Fields |
|---|---|
| `add_part` | `part` (a part or a ready part from `parts.list`: `resistor`, `led5-red`, `bat-9v`, `arduino-uno` …), `ref?` (else the next free one: R1, R2 …), `params?` (`{resistance: "4k7"}`), `x?`, `y?` (grid; else to the right of the others), `rotation?` (90° steps) |
| `connect` | `a`, `b` as `REF.PIN` (`"R1.A"`, `"U1.D13"`; a pin by its name or pad, `U1.GND` a board's first ground), `net?` (else the net one of them is on, or N1, N2 …) |
| `net` | `pins` (or `pin`), `name` — the pins on that net; `GND` is the ground |
| `disconnect` | `pin` — its labels taken off |
| `set` | `ref`, `params?` (null takes one off), `new_ref?`, `x?`, `y?`, `rotation?` (its nets go with it) |
| `remove` | `ref` (its labels and code go with it) |
| `firmware` | `board`, `path` (.hex, or .ino for an ESP32, an RP2040 or an STM32) or `hex` / `source`; neither takes the code off |

Two named nets are never joined (`net_conflict`: joining 5V and GND would short them; disconnect one first); a part placed
on another's pin, a label or a wire is refused (it would join it by chance). `world.load` takes a project's .rwproj bytes in
base64 too (`project_data`). In Python: `sim.new_circuit()`, `sim.circuit_edit([...])`, `sim.run_circuit()`,
`sim.save_circuit("led.rwproj")`.

### Building the board, the part and the assembly

The circuit draft's board, a part for the Part page and the project's assembly are built the same way: a draft, edits that
all take or none does, a reading back, a file the app opens.

| Method | Params | Result |
|---|---|---|
| `pcb.layout` | `width?`, `height?` (mm), `layers?` (2, 4, 6), `place`=true | the board (as `pcb.get`) brought up to date with the draft: a footprint for every part, its nets; what has no place yet is placed (a new board is sized to its parts) |
| `pcb.edit` | `ops` (at most 500) | the board and `results`: `place` {`ref`, `x`, `y`, `rotation?` (90° steps), `side?` top/bottom, `locked?`}, `track` {`net`, `points` [[x, y], …], `layer?`, `width?`}, `via` {`net`, `x`, `y`, `diameter?`, `drill?`}, `board` {`width?`, `height?`, `layers?`, `corner_radius?`}, `route` {`nets?`}: the PCB page's router ({`connections`, `routed`, `vias`, `length_mm`, `failed`}), `clear` {`net?`}: its tracks and vias taken off |
| `pcb.get` | – | `width`, `height`, `layers`, `components` [{`ref`, `footprint`, `x`, `y`, `rotation`, `side`}], `nets` [{`name`, `pads`, `routed`}], `tracks`, `vias`, `unrouted` |
| `pcb.drc` | – | `errors`, `warnings`, `violations` [{`severity`, `rule`, `message`, `x`, `y`, `net`}], as the PCB page checks |
| `pcb.gerber` | `path` (.zip) | `{path, files}`: the Gerber layers, the drill file, the BOM and the pick-and-place |
| `model.new` / `model.open` | `title?` / `path` (.rwmodel) | the part draft (as `model.get`) |
| `model.edit` | `ops` (at most 500) | the part and `results`: `add_shape` {`kind` (box, cylinder, cone, sphere, torus, tube, wedge, plate, helix, extrude, revolve, loft, sweep, wrap, boundary), `params?` (their keys, as the Properties panel; a mistyped one is refused with the likely key), `at?` [x, y, z] mm: the point it stands on, `name?`, `path?` (a sweep's [[x, y, z]…]), `heights?` (a boundary solid's), `holes?` (a plate's [{`x`, `y`, `d`}])}, `add_part` {`template` (`model.library` lists them: brackets, plates, gears, bolts, nuts, bearings…), `params?`, `at?`, `name?`}, `move` {`id`, `position?`, `rotation?` (°), `scale?`}, `set` {`id`, `params?`, `name?`, `path?`, `heights?`, `holes?`}, `boolean` {`target`, `tools` [], `mode`: union / cut / intersect, `keep_tools?`}, `array` {`id`, `count`, `step` [x, y, z] or `axis`, `center?`, `angle?`}: copies, each a part of its own, `duplicate` {`id`}, `remove` {`id`}; an object by its id or name. A value in `params` is a number, a formula of the model's parameters (`"w / 2"`, worked out again when they change) or a standard size by its name (`"M6"`); a part that changes keeps its foot where it stands |
| `model.feature` | `id` (the part), `kind` and its own fields, `name?`. `hole`: `at`, `direction`=[0, 0, −1] (into the part), `size`=M3, `type`=clearance (counterbore, countersink, tapped, threaded, insert), `fit`=normal (close, loose), `depth`=0 (through). `pocket` and `boss`: `at`, `direction`, `shape`=rect (`width`, `length`) or round (`diameter`), `depth` (a pocket's 0: through). `thread`: `at`, `direction`, `size` (`M6`, or `M8x1` for a fine pitch), `depth` (0: through), `external`=false (true: on a bar of that diameter), `clearance?` (mm on the diameter). `fillet`, `chamfer`: `edges`: all, vertical (kept as a rule: found again when the part changes) or [[x, y, z]…] (the sharp edge nearest each point), `radius` (or `size`), `segments`=6. `boolean`: `tools` [ids], `mode`=cut (join, intersect). `pattern`: `of` [features], `count` with the original; a row: `step` [x, y, z], and `count2`, `step2` for rows of rows; a ring: `axis`=z (x, y or a direction), `center`, `angle`=360. `mirror`: `of`, `plane`=x (y, z) or `normal`, `center` (the part's middle). `set`: `feature`, `values` {measure: number or formula}. `suppress`, `unsuppress`, `remove`, `move` (`to`): `feature` or `index`. Places are [x, y, z] in mm in the model, or a list of them; each of the three may be a formula | `{id, name, made [ids], features [{index, id, name, kind, suppressed, values, formulas?, of?, note}], volume_mm3, size}`: each feature stays in the part's history, editable in the Part page; a pattern's copies follow their originals; `note` says why one did nothing |
| `model.sketch` | a new one: `make`: extrude (`height`, `plane?`=xy, xz, yz), revolve (`angle`=360; X the radius, Y the height), wrap (`diameter`, `depth`), or `cut` / `boss` into a part's face (`id`, `at`, `normal`=[0, 0, 1], `x_axis?`, `depth`); an existing one: `id`, `feature?`, `section?` (a loft's bottom / top, a boundary solid's number). `points` {name: [x, y]}, `entities` [{`id?`, `construction?`, one of `line` [a, b], `polyline` [a, b, …], `rect` {`from`, `to`}, `circle` {`center`, `diameter`}, `arc` {`center`, `from`, `to`} (counter-clockwise) or {`from`, `to`, `through`}, `ellipse` {`center`, `major`, `minor`}, `spline` [a, b, c, …]}], `constraints` [{`id?`, `kind`, `a`, `b?`, `c?`, `value?`}], `fillet` [{`point`, `radius`}], `chamfer` [{`point`, `size`}], `mirror` [{`entities`, `line`}], `pattern` [{`entities`, `count`, `step` or `center`, `angle?`}], `remove` [ids], `set` {dimension: number or formula}, `replace`=false (draw it anew) | `{id, feature?, state (full, free, redundant), freedom, residual_mm, redundant, closed, area_mm2, sketch {points, entities, constraints}}`: a dimensioned sketch, solved; with only `id` it is read. A point is a name or [x, y]; the same place is the same point. Rules that contradict each other change nothing and are named. The relations and what each takes are in `model.library` |
| `model.library` | `search?` | `shapes` and `parts` with their `params` [{`key`, `name`, `unit`, `default`, `min`, `max`, `choices?`}], the hole sizes and the sketch relations |
| `model.constrain` | `parameters?` {name: number or formula of others}, `bind?` [{`id`, `param`, `formula`}] (a part's dimension follows the formula), `place?` [{`id`, `face`: top, bottom, left, right, front or back, `to`, `to_face?` (the facing one), `offset?` (mm or a formula), `center?` [x, y, z: the axes along which its middle goes onto the other's]} | the model (as `model.get`) and `parameters` [{`name`, `expression`, `value`}]; a loop, an unknown name or a bad formula refuses the whole request. The parts follow their parameters every time they change; a placement is done once |
| `model.get` | – | `title`, `parameters?`, `objects` [{`id`, `name`, `kind`, `template?`, `params`, `formulas?`, `features?`, `position`, `rotation`, `scale`, `size` (mm), `volume_mm3`}], `size` |
| `model.save` | `path` (.rwmodel) | the path: the Part page opens it |
| `model.export` | `path` (.stl, .obj, .ply, .step, .stp), `objects?` [] | `{path, triangles}`: a mesh in mm for a printer, or for a world (`add_body` takes a mesh file); for STEP `{path, solids, faces, curved, open}`: solids with their flat faces whole and their cylinders, cones, spheres and rounded edges as true surfaces, on any system |
| `model.import` | `path` (.stl, .obj, .ply, .dae; .step, .stp, .iges, .igs, .brep on Windows), `name?`, `at?`, `units?` (mm, cm, m, inch; an STL is in mm, an OBJ and a PLY in m unless said), `deflection_mm?` (a CAD file's fineness) | `{id, faces, closed, size, volume_mm3, repaired}`: the file as an object of the draft |
| `assembly.open` | – | the draft's assembly (its Montaj, or an empty one) as the session's world (as `world.describe`): build it with `world.edit` |
| `assembly.save` | – | `{objects, joints}`: the world as it is now put back into the draft as its Montaj; `circuit.save` writes it into the .rwproj |
| `assembly.fit` | `size_mm`, `fit` (hole/shaft: `H7/g6`, `H7/p6`, …), `hole_material?`, `shaft_material?`, `hole_c`=20, `shaft_c`=20 | `hole`, `shaft` {`class`, `lower_um`, `upper_um`}, `min_um`, `max_um` (the clearance; negative an interference), `kind` (clearance \| transition \| interference), `at_temperature?` {`min_um`, `max_um`, `kind`}: ISO 286's limits (IT5–IT11; shafts d e f g h js k m n p, holes D E F G H JS; to 500 mm) |
| `assembly.tolerance` | `dims` [{`name?`, `nominal_mm`, `lower_mm`, `upper_mm` or `class` (an ISO 286 class at the nominal), `direction`=1 (−1 takes from the gap), `distribution`=normal \| uniform, `material?`, `temperature_c`=20}], `limit_mm`=0, `runs`=10000, `seed`=1 | `nominal_mm`, `mean_mm`, `worst` {`min_mm`, `max_mm`}, `rss` {`sigma_mm`, `min_mm`, `max_mm`, `below_limit`}, `monte_carlo` {`runs`, `mean_mm`, `sigma_mm`, `min_mm`, `max_mm`, `below_limit`}: a dimension chain's gap, each dimension grown from 20 °C by its material |
| `assembly.bolt` | `torque_nm?` (default: as far as the screw or the part allows), `grip_mm`=6, `part_material`=steel, `thread_friction`=0.12, `head_friction`=0.12, `face_friction`=0.2, `delta_t`=0 | `preload_n`, `screw_limit_n` (VDI 2230: ν 0.9 of R_p0.2), `bearing_limit_n` (the part's yield under the nut), `torque_at_limit_nm`, `screw_stiffness_n_um`, `part_stiffness_n_um` (Shigley's frusta), `joint_constant`, `thermal_change_n`, `separating_n`, `slip_n`: an M3 8.8 screw and nut |
| `assembly.contact` | `material_a`, `material_b`=material_a, `pressure_kpa`, `roughness_um`=1 (RMS, each surface), `roughness_b_um?`, `air`=true | `solid_w_m2k`, `gas_w_m2k`, `total_w_m2k`, `resistance_m2k_w`, `regime` (plastic \| elastic): two pressed surfaces' thermal contact conductance, Mikic–Yovanovich through the asperities, Yovanovich's gas gap |
| `analysis.topology` | `nelx`=60, `nely`=20, `nelz`=1 (2 or more: a box of hexahedra, (nely + 1)·(nelz + 1) ≤ 300, x the long side), `volume`=0.5, `penalty`=3, `radius`=2.4, `filter`=sensitivity \| density, `preset?` (mbb; in a box through its whole depth), `loads?` [{`x`, `y`, `z?`, `fx`, `fy`, `fz?`}], `supports?` [{`x`, `y`, `z?`, `fix`: x \| y \| z \| xy \| xyz …}], `max_iterations`=500 (200 in a box) | `compliance`, `iterations`, `volume`, `densities` (row by row from the top; in a box layer by layer from z 0): where material goes in a rectangle or a box of elements under its loads and supports, SIMP with the optimality criteria (as the 88-line code, and as top3d in 3D) |

A bracket from its sketch to its file, its measures the model's parameters:

```json
{"method": "model.new", "params": {"title": "Bracket"}}
{"method": "model.constrain", "params": {"parameters": {"w": 60, "h": 40, "t": 5, "holes": 4}}}
{"method": "model.sketch", "params": {"make": "extrude", "name": "Bracket", "height": "t", "points": {"corner": [0, 0]},
  "entities": [{"id": "edge", "rect": {"from": [0, 0], "to": [60, 40]}}],
  "constraints": [{"kind": "fix", "a": "corner"}, {"id": "wide", "kind": "length", "a": "edge_bottom", "value": "w"}, {"id": "high", "kind": "length", "a": "edge_left", "value": "h"}]}}
{"method": "model.feature", "params": {"id": "Bracket", "kind": "hole", "size": "M4", "type": "threaded", "at": [10, 10, "t"], "name": "Bolt hole"}}
{"method": "model.feature", "params": {"id": "Bracket", "kind": "pattern", "of": ["Bolt hole"], "count": "holes", "step": ["(w - 20) / (holes - 1)", 0, 0]}}
{"method": "model.constrain", "params": {"parameters": {"w": 90, "holes": 6}}}
{"method": "model.export", "params": {"path": "bracket.step"}}
```

### A part's strength

On the part draft (`model.new` / `model.open`), the study the Part page runs: the part held by its faces (`fixed`, or
`fixtures` with the axes each holds) or by `supports`, any number of `loads`, the stress and the displacement they give.
Faces are indices as `model.get` counts them or a side of the part (`"-x"` … `"+z"`); places are mm in the part's frame.

| A load's `kind` | Its fields | What it does |
|---|---|---|
| `force` | `faces`, `force` [x, y, z] N | a total force spread evenly over the faces |
| `pressure` | `faces`, `pressure` MPa | pushes on each face along its inward normal |
| `torque` | `faces`, `torque` [x, y, z] N·m | a torque about its own direction, right-handed, spread as T·r/J |
| `remote` | `faces`, `force` N, `at` mm | a force at a point off the part, carried to the faces with its moment |
| `point` | `at` mm, `force` N, `radius?` mm, `faces?` | a force at a place on the surface, its pressure falling to nothing at the radius (an element at least; 1.5 elements by default) |
| `bearing` | `faces`, `force` N | a pin pushing a round hole (or a shaft): p₀·cos θ over the half it pushes, p₀ = 2F/(π·R·L) |
| `acceleration` | `acceleration` [x, y, z] m/s² | every kilogram of the part pushed along it, as gravity pulls |
| `spin` | `rpm`, `axis?`=z, `at?` mm | the part turning about the axis through `at` (its centre of mass by default): ρ·ω²·r outward |

| Method | Params | Result |
|---|---|---|
| `part.stress` | `object?`, `fixed?`, `fixtures?` [{`faces`, `axes`=xyz, `move?` [x, y, z] mm}] (`move` takes the faces that far along the axes held, in a static study of small displacements; `holds` in the reply is then the force it takes), `supports?` [{`faces`, `stiffness` N/mm³, `axis?`}], `loads`, `gravity?`=false, `gravity_case?`, `combinations?` [{`name?`, `factors` {case: factor}}], `material?`, `element_size?` mm, `large_displacement?`=false, `limits?`=false, `probe?` mm, `field?`=`stress` \| `displacement` | `max_stress`, `stress_p98`, `yield` MPa, `safety_factor`, `max_displacement` mm, `worst` mm, `holds` [[x, y, z] N, each fixture on the part], `applied` [{`kind`, `force` N, `moment` N·m about the part's origin, `nodes`, `unbalanced?`}] (the totals of the nodal forces each load became), `mesh`, `probe` {`point`, `displacement`, `stress`}, `cases` [{`name`, `max_stress`, `stress_p98`, `safety_factor`, `max_displacement`, `worst`}] and `worst_case` with load cases, `notes`, `field` {`nodes`, `values`} |

`{kind: bolt, faces, preload | tightening, head?}` is a bolt tightened through the round hole `faces` make: `preload` N, or the
torque `tightening` N·m (F = T/(0.2·d), d the hole's diameter less a tenth), pressed evenly on the rings under its head (`head` mm
its diameter, 1.55 times the hole's by default) and under the part it is bolted to; in a hole open at one end the thread pulls the
wall instead. Its total and its moment are nothing, so a part with bolts alone needs nothing fixed. Checked (`StudyBoltTests`): a
sleeve under its whole end reads F/A and shortens by F·L/(E·A).

`{kind: world, object, time? | from?, to?, moments?=12}` takes the loads the part carried in the last `analysis.run` (one that
recorded them: `stress: [id]`): its contacts, joints, welds and ropes, its weight and its inertia, at one moment or at several, half
of them where the loads are largest. They balance, so nothing has to be fixed; `applied[].unbalanced` is the share they miss by
(the air, a magnet, a liquid; with none of them a knock balances within 0.1 % too). Several moments are solved one by one: `cases` gives each
one's `time` and the answer is the worst one's. The draft has to be the part the world has (the same size, the same axes).

A load with a `case` (a name) belongs to that load case. With more than one case, or with `combinations`, each combination (none
given: each case on its own) is solved and the answer is the worst one's, the one with the highest stress; `cases` lists them all.

With `limits` the answer says how far the loads can go before the part yields: `limits.all`, the factor on all of them together,
and for each of `loads` its `factor` and its `size` at the limit (N, MPa, N·m, m/s² or rev/min) with the others as they are. The
part is linear, so each is found from one solve; solving again at a limit gives a safety factor of 1 (`StudyLimitTests`).

Checked (`StudyLoadKindTests`, `ApiPartStressTests`): a bar hanging under 5 g carries ρ·a·L within 0.2 % and stretches
ρ·a·L²/2E; a ring at 10 000 rev/min grows by σ·r/E within 1 %; a 20 mm shaft twists T·L/(G·J) within 2 %; a cantilever under a
force 200 mm past its tip goes down F·L³/3EI + F·a·L²/2EI within 0.4 %; every load's nodal forces sum to the force and the moment asked.

### A part's dynamic analysis

On the part draft (`model.new` / `model.open`), the part set up as the Part page's study is: `object?` (its id or name; the
first part by default), `fixed` and `load` (the faces held and the faces loaded: indices as `model.get` counts them, or a side
of the part, `"-x"`, `"+x"`, `"-y"`, `"+y"`, `"-z"`, `"+z"`: its faces looking that way at that edge), `force` [x, y, z] N
(spread over the loaded faces; or `loads`, any kinds, as `part.stress` takes them), `material?` (the part's own by default), `element_size?` mm, `modes?`=8, `damping?`=0.02 (ζ,
the same for every mode), `probe?` [x, y, z] mm (the point read: the mesh node nearest it; the loaded faces' middle by
default). The motion is the lowest modes' (modal superposition) with the modes left out answering the load as it stands, so a
slow load gives the static deflection exactly.

| Method | Params | Result |
|---|---|---|
| `part.frequency_response` | the setup, `from?`, `to?` (Hz; a tenth of the first mode to 1.5 × the last by default), `points?`=120, `log?`=true | `natural_frequencies` [Hz], `frequencies`, `amplitude` {x, y, z} [mm], `magnitude` [mm], `phase` [°] along the load's main axis (`phase_axis`), `static` [x, y, z] mm, `peak` {frequency, amplitude}, `probe`: the steady swing under the load going back and forth at each frequency |
| `part.transient` | the setup, `history?`: `step` (default), `impulse:<s>`, `sine:<Hz>`, `ramp:<s>` or [[t, scale], …] (straight between), `duration?` s (5 periods of the first mode), `step?` s (a twentieth of the highest mode's period) | `natural_frequencies`, `time` [s], `displacement` {x, y, z} [mm], `magnitude` [mm], `static`, `peak` {value mm, time s}, `dynamic_factor` (the peak over the static deflection), `probe`: the motion from rest; a load of `loads` with its own `history` follows that one, the others the call's |

Checked (`ApiPartDynamicsTests`): a 100 × 10 × 10 mm steel cantilever held at one end, 100 N down at the other: first mode
813 Hz against Euler–Bernoulli's 815 Hz, at 50 Hz the static deflection (0.1996 / 0.1989 mm), the peak at 812 Hz magnified
24.2 times (1/2ζ = 25), a load put on at once 1.89 times its static deflection (1 + e^(−πζ) = 1.94), a 50 ms ramp 1.00.

### A part's creep

The same setup (`object?`, `fixed`, `load`, `force`, `material?`, `element_size?`, `probe?`), or any `loads`, `fixtures` and `gravity?` as `part.stress` takes them; the load is held for `hours`
under a Norton–Bailey law, ε̇_c = A·exp(−Q/(R·T))·σⁿ·tᵐ, given in the call. The part is at `celsius` everywhere, its
stiffness and strength taken there. The answer is kept at t = 0 and at `frames` moments spaced evenly in log time from a
thousandth of the duration.

| Method | Params | Result |
|---|---|---|
| `part.creep` | the setup, `A`, `n` (≥ 1), `m?`=0 (−1 < m ≤ 0), `units?`=`MPa-h` (A for MPa and hours, as sources give it) \| `SI` (Pa and seconds), `q?` kJ/mol (0: no temperature law), `reference_c?` (°C, A's temperature; needed with `q`), `celsius?`=20, `hours`, `load_history?` [[h, factor]…] (the load's factor from each hour on, held until the next; 1 before the first), `temperatures?` [{`faces`, `celsius`}], `creep_fatigue?` {`lmp` [[stress MPa, LMP]…] (a Larson–Miller rupture curve), `lmp_c`=20, `cycles`, `at?` [x, y, z] mm} (creep Σ Δt/t_r and fatigue n/N_f at a point or the worst; `creep_fatigue` {`creep`, `fatigue`, `total`, `holds`, `point`} in the answer) (faces held at temperatures: each point creeps at its own, by the law's Arrhenius coefficient), `frames?`=20 (1 … 200), `field?`=`displacement` \| `stress` \| `creep_strain`, `at?` h (the nearest moment; the end by default) | `times` [h], `probe` [mm], at the read point `displacement` [mm], `stress` [MPa, von Mises], `creep_strain` at each moment, `max` {displacement, stress, creep_strain} of the part at each moment, `material`, `notes`; with `field`: `field` {name, at, nodes [mm], values} |
| `part.viscoelastic` | the setup (as `part.creep`; the material gives Poisson's ratio), `prony` {`e_inf_mpa`, `arms` [[`e_mpa`, `tau_s`]…]}, `seconds` or `hours`, `frames`=20, `probe?` | a load held from t = 0 on a linear viscoelastic part: `times` s, `probe`, `displacement` mm, `compliance` J(t) 1/MPa, `relaxation` E(t) MPa, `instant_mpa`, `long_term_mpa` (one material, one load: the correspondence principle, exact) |
| `cfd.solve` | `box` [[x, y, z], [x, y, z]] m, `cell_mm?` (a sixteenth of the narrowest side), `fluid`=air (water, or {`density`, `viscosity` Pa·s}), `faces` {x_min … z_max: `wall` \| {`pressure_pa`} \| {`velocity_m_s`: [x, y, z]}} (a wall where not given), `regions?` [{`box`, `kind`: solid \| porous, `resistance` μ/K Pa·s/m²}], `world_solids`=true (the loaded world's parts are solid), `max_steps?` | steady flow in the box by the lattice Boltzmann solver: `faces` {name: {`kind`, `flow_m3_s` (into the box), `pressure_pa` (mean, on the first slice inside)}}, `pressure_drop_pa` (between the open faces), `steps`, `converged`, `max_speed_m_s`, `reynolds`, `time_step_s`, `cell_mm`, `notes`. A velocity face carries u·A; a porous region takes Darcy's drop with Brinkman's layer at the walls. `seconds` follows the flow in time after it has developed (the two z faces may both be `periodic`: a thin slice for a long body): the answer's `unsteady` {`shedding_hz` (the cross-flow velocity's strongest frequency at `probe`, two widths behind the solids unless given), `strouhal` (f·L/U: `length_m` the solids' width across the flow unless given, `speed_m_s` a velocity face's own), `reynolds`, `probe`, `drop_mean_pa`, `drop_swing_pa`, `times`, `cross_m_s`}; a thin absorbing layer at the faces keeps the eddies from reflecting |
| `part.crack` | the setup (as `part.creep`), `crack` {`point` [x, y, z] mm where it opens on the surface (a surface crack's middle), `normal`, `front`, `length_mm` (its depth), `surface_length_mm?` (a semi-elliptical surface crack's length on the surface, 2c)}, `k_ic?` MPa√m (the material's when not given), `cycles?` {`delta_force` N (the force's swing; the force its top) or `swing` (0–1, its share of the loads, which need not be forces then), `paris_c?` m/cycle for ΔK in MPa√m, `paris_m?`, `threshold?` MPa√m (the material's when not given)} | `k_i`, `k_ii`, `k_iii`, `k_eq` (√(K_I² + K_II² + K_III²/(1 − ν))), `k_ic`, `safety` (K_IC/K_eq) MPa√m, `j` J/m², `front_mm`, `element_mm`, `curve` [{`length_mm`, `k`}]; with cycles `growth` [{`cycles`, `length_mm`}], `cycles_to_failure` (null: below ΔK_th), `critical_length_mm`. Without `surface_length_mm` an edge crack with a straight front through the part; with it a semi-elliptical surface crack, its K_I given round the front as `front` [{`phi_deg` (the parametric angle: 0 and 180 where it meets the surface, 90 its deepest point), `k`}], `k_i` the largest, `k_ii` and `k_iii` null; under cycles it keeps its depth to length as it grows. A pulled plate's crack 3 mm deep and 12 mm long has Newman and Raju's K within 4 % at every 10° |
| `part.laminate` | `plies` [{`material`: T300/5208, AS/3501, Scotchply 1002 or {`e1`, `e2`, `g12` GPa, `nu12`, `xt`, `xc`, `yt`, `yc`, `s` MPa}, `angle_deg`, `thickness_mm?` (0.125)}] from the bottom up, `n?` [Nx, Ny, Nxy] N/mm, `m?` [Mx, My, Mxy] N·mm/mm | `thickness_mm`, `abd` {`a` N/mm, `b` N, `d` N·mm}, `strains`, `curvatures` 1/mm, `plies` [{`ply`, `angle_deg`, `material`, `z_mm`, `s1`, `s2`, `t12` MPa, `tsai_wu`, `hashin`, `mode`}], `first_ply` {`ply`, `factor`, `n`, `m`} (the load factor at Tsai–Wu's first failure and the resultants then), `materials` |
| `part.random_vibration` | `object?`, `fixed`, `psd` [[Hz, g²/Hz]…] (log–log between points), `axis` x, y, z or [x, y, z], `material?`, `modes`=20, `damping`=0.02, `element_size?`, `field?`: rms or life | `grms`, `frequencies`, `mass_shares` (each mode's share of the moving mass along the axis), `rms_mpa` and `sigma3_mpa` (the highest RMS von Mises), `life_h` (Dirlik on the material's S-N line, the shortest), `worst` {`point` mm, `life_h`, `rms_mpa`}, `highest` {`point`, `rms_mpa`}, `notes`, `field?` {`name`, `nodes`, `values`} |
| `board.solder_life` | `delta_t_c`, `mean_c`, `cycles_per_day`, `joint_mm`=0.1, `board_alpha_ppm`=16 | the draft board's leadless ceramic chip parts (R, C; every pad surface mounted): `parts` [{`ref`, `footprint`, `l_d_mm`, `delta_alpha_ppm`, `strain`, `cycles`, `years`}], `worst`, `skipped`; Engelmaier (IPC-SM-785) for eutectic tin–lead, alumina 6.5 ppm/K |

Checked (`ApiPartCreepTests`): a 100 × 10 × 10 mm PLA bar held at one end and pulled with 500 N for 100 h creeps in its
middle the closed form A·σⁿ·t^(m+1)/(m + 1) at 5 MPa at every moment (4.0000·10⁻⁴ at 100 h), its stress staying 5 MPa; the
same law in SI gives the same run.

## MCP server (AI assistants)

`python -m robotwin.mcp` serves RobotWin Studio to an AI assistant over the Model Context Protocol (stdio, the Python
package only, no other dependency). The assistant starts it as a command:

```json
{"mcpServers": {"robotwin": {"command": "python", "args": ["-m", "robotwin.mcp", "--example", "factory-cell"]}}}
```

The headless simulator starts on the first tool call and stops when the assistant goes away; `--connect HOST:PORT
--token T` uses a running app or server instead, `--example NAME` / `--world FILE` load a world at the start and
`--no-firmware` runs the boards without their programs. Besides its tools it offers resources (the running API's
methods, `robotwin://api/methods`, and from a source checkout the AI agents guide, this reference, the experiments guide,
the paper-drop example and the benchmarks) and two prompts: `experiment` (answer a question with an experiment and a
report with its video) and `diagnose` (reproduce a problem, find its cause, test a fix from a saved state).

**From another computer.** `--http [HOST:]PORT` serves the same server over streamable HTTP at `/mcp` instead of stdio:
a POST carries a message and its answer comes back as JSON, `initialize` opens a session (`Mcp-Session-Id`) with its own
simulator, `DELETE` closes it (`--max-sessions`, 4 by default). It listens on 127.0.0.1 unless given a host; anywhere else
it needs a token (`--http-token T` or `ROBOTWIN_MCP_TOKEN`) that every request sends as `Authorization: Bearer T`. A
browser page may call it only from this computer or from an origin named with `--allow-origin`. The headless server's
own workspace limit (`--workdir`) keeps every file it writes in one folder.

```bash
ROBOTWIN_MCP_TOKEN=… python -m robotwin.mcp --http 0.0.0.0:8765 --example factory-cell
```

The tools:

| Tool | Does |
| --- | --- |
| `load_world` | loads a ready-made world by name (`example`) or a `.rwworld` / `.rwproj` (`path`); returns its description |
| `describe_world` | objects, boards, actuators, sensors, machines |
| `step` | advances `seconds` (default 0.1) in steps of `dt`, with `actions` first and `observe` back |
| `status` | time, real-time factor, the run's faults |
| `reset` | restarts the world (optionally with another `seed`) |
| `get_pose` | an object's position, orientation and velocities |
| `read_sensors` | sensors by name; a camera's frame comes back as a PNG picture, a depth camera's as grey |
| `set_actuator` | a motor, servo or driver: voltage, duty, speed, torque, angle or release |
| `events` | failures with their area, warnings, collisions, the boards' messages |
| `save_state`, `restore_state` | keeps the run as it is now and brings it back to the bit, to try another way from the same point |
| `solver_profile` | which solver holds the run back: each one's milliseconds per simulated second and share |
| `build_circuit`, `run_circuit` | builds a circuit part by part, pin to pin (all or none; its netlist and rule check back), then runs it as the simulation and saves it as a .rwproj |
| `run_experiment` | a designed experiment on the loaded world: factors, seeded repeats, metrics with their criteria; the verdict and every run |
| `compare_versions` | what changed between two versions of a project or a world, in the project's words |
| `build_firmware` | builds a board's sketch and loads it: the messages by file, line and column, or the board running the new code |
| `optimize_design` | the best design values by an objective, within bounds and the metrics' criteria (CMA-ES): the best trial, the progress, the Pareto front |
| `run_analysis`, `list_channels`, `plot_channels` | records a run as the app's render does, lists its channels, charts them as a picture |
| `render_replay`, `replay_video` | the recorded run at a second as a picture (painted by a field), or as an animated GIF |
| `compare_recording` | a real robot's recording (CSV) beside the last analysis: offset, errors, correlation, lag and a verdict per column |
| `run_summary` | the recorded run told in a few lines: its failures with what came just before each, the warnings, the limits passed, the numbers worth knowing |
| `analysis_report`, `export_report` | the recorded run's reports, or one HTML page with the experiment's verdict, the replay and the charts |
| `call` | any method of this API by name with its parameters |

## Python, ROS 2, rosbridge

* Python client, Gymnasium env, vector envs, imitation learning: [`python/README.md`](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/python/README.md).
* ROS 2 node, launch file, URDF export: [`ros2/robotwin_bridge/README.md`](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/ros2/robotwin_bridge/README.md).
* No-ROS WebSocket (rosbridge v2 subset, for roslibjs / web dashboards): `python -m robotwin.rosbridge --example car --port 9090`.

## Fidelity notes (what is not identical to the app)

* Wi-Fi, BLE and Bluetooth links between ESP32 boards and game controllers run headless too (`WorldRunner.Radio`:
  set a controller's `Input` to drive it). IR remotes, sounds and the USB-cable gating of the serial monitor are
  not part of headless runs.
* `RobotWin.Headless` approximates body geometry from datasheet sizes when no baked geometry exists (TT motor, ESP32, Nano, Uno
  and 4×AA pack match the app; other parts are boxes). `RobotWinStudio.exe --api` or `--bake-geometry` give the
  app's exact bodies. Cables are ropes (sag, pull, snag) with their plugs' places, which come from the app's models in a
  baked file; without one a cable carries its current but no physics, unless `world.load`'s `cable_ropes` asks for the
  core's pin places: a design board's headers and connectors exactly where the app's board model has them (`PinPlaces`), a
  part's pins where the app's model generators put them (`PinTable`: a table the app writes, `RobotWinStudio --bake-pins`,
  for every library part and preset and every part the built-in worlds place; its self-test fails when the table falls
  behind the generators), carried onto the body the core has for the part. Off by default: on the production line the
  conveyor's ground wire runs across the moving belt, which drags it until the supply's plug pulls out (as a real wire
  would; the app lays the same wires). `sim.status` says how it is:
  `cable_physics` (`none`, `on`, `partial`, `off`, with `cables_without_physics`) and `geometry` (`baked`, `stale`,
  `approximate`, `app`), and a warning event says so once at the start. A value no part can have (a NaN or absurd size, mass,
  place or joint axis in the world file) is replaced where the run reads it and listed in `sim.status` as `input_issues`, each
  also a warning event at the start. A run that goes past where a model was checked (a contact held more than a millimetre
  in, a joint held a millimetre open, for 0.2 s: a light body under one more than a hundred times heavier) says so once: a
  `model_limit` warning event and `model_limits` in `sim.status`. A baked file keeps a key of the world it was
  made from; a world changed since (objects or cables) loads it with `geometry: "stale"` and a warning: bake it again.
* ESP32, Pico and STM32 boards run only where their sketches can be built (MSVC on Windows), Uno and Nano sketches without a HEX only where arduino-cli is found; elsewhere such a board idles and an event says why. A program of its own embedding `ApiSession` gives the builds (`ApiHostOptions.Esp32Builder`, `Rp2040Builder`, `AvrBuilder`: `AvrSketchCache.Builder()`).
* Joint-level actuator commands and virtual sensors are idealised additions (documented above); pin and driver
  commands go through the real circuit.
* The ray-cast camera is flat-shaded and low resolution — for learning pipelines, not photorealism.
