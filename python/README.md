# robotwin — RobotWin Studio için Python / Python for RobotWin Studio

Yalnızca standart kütüphane: istemci, Gymnasium uyumlu ortam, paralel ortamlar, taklit öğrenme, URDF,
rosbridge. `gymnasium`, `numpy`, `stable-baselines3` varsa kendiliğinden kullanılır; yoksa her şey yine çalışır.

Standard library only: client, Gymnasium-compatible env, vector envs, imitation learning, URDF export,
rosbridge server, MCP server for AI assistants. `gymnasium`, `numpy` and `stable-baselines3` are used when installed and skipped otherwise.

---

## Türkçe

### Kurulum

```bash
dotnet build tools/RobotWin.Headless -c Release      # başsız simülatör (Windows / Linux / macOS)
pip install -e python                                 # ya da: PYTHONPATH=python
```

İstemci sunucuyu şu sırayla arar: `ROBOTWIN_SERVER` ortam değişkeni (exe, yerel ikili ya da `dotnet` ile
çalışan `.dll`), depodaki `builds/RobotWin.Headless/{Release,Debug}/net10.0/`, sonra `PATH`.
Uygulamanın birebir 3B geometrisini kullanmak için `ROBOTWIN_SERVER=…\RobotWinStudio.exe` verin (Windows).

### İlk adımlar

```python
from robotwin import launch

with launch(example="car", seed=1) as server:          # kendi sürecinde başsız sunucu
    sim = server.client()
    sim.add_sensor("lidar", name="scan", object="O1", offset=[0, 0, 0.05])
    sim.add_sensor("odometry", name="odom", object="O1")
    sim.drive(0.2, 0.0)                                 # 0.2 m/s ileri
    r = sim.step(dt=0.01, steps=100, observe=["scan", "odom"])
    print(r["time"], r["rtf"], r["observation"]["odom"]["position"])
    sim.reset(seed=1)                                   # aynı tohum → aynı koşu
```

Çalışan bir sunucuya bağlanmak: `RobotWinClient("127.0.0.1", 5555)`.

Koşuyu saklayıp aynı noktadan başka bir yol denemek: `sim.snapshot("once")`, sonra `sim.restore("once")` (bit bit aynı koşu).
Olayları yoklamadan almak: `sim.subscribe(callback=print)`; adım sürerken gelirler. Bir koşuyu kaydedip raporlamak:
`sim.analysis(seconds=2)`, `sim.export("rapor.html", video=True)` (videolu tek sayfa), `sim.video("oynatma.gif")`; deney:
`sim.experiment(spec, out="sonuclar")` (karar, her koşu, `junit.xml`). Uygulama açılmadan baştan sona bir deney:
`examples/paper_drop.py`.

### Pekiştirmeli öğrenme

```python
from robotwin import RobotWinEnv
from robotwin.tasks import obstacle_stop

env = RobotWinEnv(obstacle_stop())          # gymnasium.Env (kuruluysa)
obs, info = env.reset(seed=0)
obs, reward, terminated, truncated, info = env.step(env.action_space.sample())
```

`EnvSpec` ile kendi görevinizi tanımlayın: gözlemler (sensör alanları, `pose:<nesne>`, pinler),
eylemler (eyleyici modu, diferansiyel sürüş `v`/`w`, uçuş çubukları, pin PWM/servo), ödül ve bitiş
fonksiyonları, `randomize`, `camera` (render için). Hazır görevler: `tasks.obstacle_stop`,
`tasks.line_follow`, `tasks.hover`.

Görev Python yazmadan bir JSON dosyası da olabilir (`robotwin.task`): dünya, eklenecek sensörler, gözlemler, eylemler,
koşudan okunan adlı değerler (`"x": "pose:O1.position[0]"`) ve onlar üstünde ödül, başarı ve başarısızlık ifadeleri
(`"reward": "-abs(x - 0.5)"`, `"success": "abs(x - 0.5) < 0.03"`; yalnız sayılar, işleçler ve abs, min, max, sqrt, clip …
çalışır). `RobotWinEnv(load_task("gorev.json"))`; `load_task(..., example="empty")` aynı görevi başka bir dünyaya taşır;
`evaluate(env, politika, episodes=10)` her bölümün getirisini, uzunluğunu ve sonunu (başarı, başarısızlık, süre) verir.
`task_experiment("gorev.json", repeats=10, path="experiment.json")` aynı görevi uygulamanın ve `experiment.run`'ın
koştuğu deney olarak yazar: dünyanın kendi denetleyicisi bir bölüm boyu, nesnelerin konum değerleri ölçüt, başarı ifadesinin
söylediği aralık kabul ölçütü. Örnek: `examples/tasks/drive-to-line.json`.

Paralel: `VectorEnv(spec, n)` (her ortam ayrı sunucu süreci) ya da gymnasium kuruluysa
`vector.make_gym_vector_env(make_spec, n)`.

### Taklit öğrenme

`imitation.record_episodes(env, uzman_politika, "demos/x.jsonl")` gösterimleri JSON Lines olarak kaydeder;
`load_demos`, `to_arrays`/`save_npz` (numpy), `fit_linear_policy` (saf Python davranış klonlama).

### Yüksek seviyeli SDK (`robotwin.sdk`)

Dünya, koşular, deneyler ve raporlar Python nesneleri olarak; altında JSON-RPC:

```python
from robotwin.sdk import World

with World.open(example="empty", workdir="out") as w:
    kutu = w.add_box("Kutu", size=(0.05, 0.05, 0.05), position=(0, 0, 0.3))
    kutu.mass = 0.2                          # world.edit
    run = w.run(seconds=0.5)                 # analysis.run
    z = run.channels[kutu.channel("pz")]     # NumPy dizisi (NumPy varsa)
    run.report("out/dusme.pdf", purpose="Kutu ne hızla düşer?")
    ex = w.experiment(factors=[{"target": "environment.Gravity", "values": [9.81, 1.62]}],
                      metrics=[{"name": "low", "source": "Kutu.z", "reduce": "min", "accept": "< 0.06"}], duration=0.35)
    print(ex.passed, ex.uncertainty()["success"], ex.cause(verify=True)["causes"])
```

`Run`: `channels`, `time`, `frame()`, `report()`, `compare()`, `overlay()`, `calibrate()`, `reliability()`. `ExperimentRun`:
`uncertainty()`, `diagnose()`, `cause()`, `regression()`. Dosyalar `workdir`'in altına yazılır.

### Deneyler (parametre taraması)

```python
from robotwin.experiment import Experiment, Factor, Metric

exp = Experiment(world="araba.rwworld", duration=2, repeats=5,
                 factors=[Factor("environment.AmbientC", [0, 25, 40])],
                 metrics=[Metric("Plaka.distance", "final", "yol")])
sonuc = exp.run()          # RobotWin.Headless --experiment, uygulamanın kendi çözücüleri
kosular, ozet = sonuc.to_pandas()
```

Her birleşim kendi tohumlarıyla çalışır; `sonuc.metric("yol")` ortalamayı ve %95 güven aralığını verir. Uygulamanın **Deney** penceresinde kaydedilen bir dosya `run_spec("deney.json")` ile çalışır. Jupyter örneği: `examples/experiment.ipynb`.

### AI asistanları (MCP)

`python -m robotwin.mcp`, RobotWin'i bir AI asistanına Model Context Protocol üzerinden bir mühendislik aracı olarak sunar
(stdio, yalnız standart kütüphane). Asistanın yapılandırmasına:

```json
{"mcpServers": {"robotwin": {"command": "python", "args": ["-m", "robotwin.mcp", "--example", "factory-cell"]}}}
```

Araçlar dünya yükler, zamanı ilerletir, sensörleri okur (kamera karesi resim olarak döner), eyleyicileri sürer, olayları
ve arızaları okur, koşuyu saklayıp geri getirir (`save_state`, `restore_state`), koşuyu kaydedip grafiğini, resmini, videosunu
ve videolu raporunu çıkarır, deney yapar (`run_experiment`); `call` aracı API'nin bütün yöntemlerine ulaşır. Ayrıntılar: [docs/gelistirici/API.md](../docs/gelistirici/API.md).

### Görüntü veri setleri

`robotwin.dataset.collect(sim, "veriseti", samples=200)` yüklü dünyayı sahnenin çevresinde dönen bir kameradan çizer ve her
örnek için renkli resmi, 16 bit örnek ve sınıf maskelerini ve görünen her nesnenin kutusunu (`labels/*.json`) yazar;
`randomize` ile her örnekten önce dünya kendi tohumu ve pozlarıyla yeniden başlar. `vary_light` her örnekte ışığın yönünü ve
pozlamayı, `vary_colours` nesnelerin rengini değiştirir (gölgeler ışıkla döner); `formats=("coco", "yolo")` veri setini eğitim
araçları için de yazar: COCO (`annotations/instances.json`: kutular, alanlar, maskelerin koşu uzunlukları) ve YOLO
(`labels/0000.txt`, `data.yaml`). `save_mask_png` ve `save_ply` maskeleri ve nokta bulutlarını tek başına yazar; `save_pcd`
nokta bulutunu Point Cloud Library'nin PCD biçiminde (ASCII ya da ikili), `lidar_points` bir LiDAR taramasını sensörün
çerçevesinde noktalar olarak verir (her katman kendi yükselişinde).

### Örnekler (`python/examples`)

| Dosya | Ne gösterir |
|---|---|
| `random_agent.py` | En küçük RL döngüsü (bağımlılıksız) |
| `pid_obstacle.py` | LiDAR + PID ile duvardan 25 cm önce durma |
| `pid_line_follower.py` | Oval pistte 5 sanal çizgi sensörüyle PID çizgi izleme |
| `quadcopter_waypoints.py` | İHA: kurma, irtifa tutma, konum PID'iyle rota |
| `imitation_bc.py` | PID uzmanından gösterim kaydı + davranış klonlama |
| `train_ppo.py` | Stable-Baselines3 PPO (yalnızca kuruluysa çalışır) |
| `parallel_envs.py` | N paralel simülatörün verimi |
| `firmware_serial.py` | Gerçek Arduino yazılımı, seri çıktı, pinlerle devralma |
| `export_urdf.py` | Robotun URDF'si |
| `paper_drop.py` | A4 kâğıt düşürme deneyi baştan sona: üç eğim, kabul ölçütleri, videolu HTML rapor |
| `build_circuit.py` | Devreyi API'den pinden pine kurmak: netlist, koşu, Ohm yasası, .rwproj, iki sürümün farkı |
| `optimize_drop.py` | Tasarım optimizasyonu: CMA-ES ve Bayes ile bırakma yüksekliği, serbest düşüşle karşılaştırma, kısıtlı en büyükleme |

### Testler

```bash
python -m unittest discover -s python/tests -v
```

---

## English

### Install

```bash
dotnet build tools/RobotWin.Headless -c Release
pip install -e python            # or PYTHONPATH=python
```

Server lookup: `$ROBOTWIN_SERVER` (an .exe, a native binary, or a .dll run through `dotnet`), the repo's
`builds/RobotWin.Headless/{Release,Debug}/net10.0/`, then `PATH`. Point `ROBOTWIN_SERVER` at
`RobotWinStudio.exe` (Windows) to use the app's exact 3D geometry.

### Client API (`robotwin.RobotWinClient`)

| Area | Methods |
|---|---|
| Session | `call(method, **params)`, `batch([(method, params), ...])`, `close()`, `shutdown()` |
| World | `load(path=, example=, seed=, firmware=, sensors=, **options)`, `reset(seed=, randomize=, observe=)`, `describe()`, `step(dt, steps, actions, observe, pace, stop_on_failure, events)`, `status()`, `events()` |
| Objects | `objects()`, `get_pose(id)`, `set_pose(id, position, orientation, rpy_deg)` |
| Sensors | `sensors()`, `read_sensor(name)`, `read_sensors(names)`, `add_sensor(type, name, object, offset, rpy_deg, **params)`, `remove_sensor(name)`, `camera(name)` → image |
| Actuators | `actuators()`, `set_actuator(name, mode, value, **kw)`, `release(name=None)`, `pin_write(pin, mode, board, **kw)`, `pin_read`, `servo_write(pin, angle)`, `drive(v, w)`, `stop()` |
| UAV | `arm(armed)`, `flight(throttle=, roll=, pitch=, yaw=, mode=, target_altitude=)`, `flight_status()`, `motors([d1..d4])` |
| Board / circuit | `serial_read(board)`, `serial_write(text)`, `set_firmware(board, hex/path)`, `enable_firmware(bool)`, `voltage(node)`, `part(ref)`, `signals(prefix)` |
| Snapshots and events | `snapshot(name)`, `restore(id)` (the run back to the bit), `subscribe(codes, kinds, callback)` (events pushed while steps run), `unsubscribe()`, `notifications()` |
| Recording and reports | `analysis(seconds, accuracy)`, `channels(prefix)`, `channel(names)`, `report(*kinds)`, `frame(time, overlay)`, `video(path, **view)`, `export(path, video=, experiment=)`, `experiment(spec, out=)` |

Helpers: `launch(world=, example=, seed=, firmware=)` → `Server` (own process, exits with Python),
`decode_image(reading)` (numpy array if available), `save_png` / `save_ppm` (stdlib).

Every method and parameter is documented in [`docs/API.md`](../docs/API.md).

### Reinforcement learning

`RobotWinEnv(EnvSpec(...))` is a `gymnasium.Env` when gymnasium is installed (otherwise the same API with a
tiny built-in `Box`). The spec declares:

* `observations`: `{"sensor": name, "field": "ranges", "size": 7, "low": 0, "high": 3}` (long lists are
  down-sampled keeping the nearest return per bin; null → `high`), `{"pose": "O1", "field": "position"}`,
  `{"pin": "D2", "field": "voltage"}`, `"index": [..]` to pick components, `"scale"`.
* `actions`: `{"actuator": "O2", "mode": "voltage", "low": -6, "high": 6}`, `{"drive": "v"|"w"}`,
  `{"flight": "throttle"|"roll"|"pitch"|"yaw"}`, `{"pin": "D5", "mode": "pwm"|"servo"}`.
* `reward(raw, info)`, `terminate(raw, info)`, `max_episode_steps`, `dt`, `frame_skip`, `randomize` (also
  `{"mass": 0.2, "friction": 0.3, "sensor_noise": 0.5, "action_latency_ms": [10, 40]}`: every episode draws the free objects'
  masses, the floor's friction and the added sensors' noise within ±20 %, ±30 % and ±50 % of the world as loaded and the
  time an action takes to arrive, from its seed, for a policy that holds on a real robot; `reset()`'s `info["randomized"]` holds
  the draws),
  `on_reset(client)`, `camera` (→ `render()` RGB array), `load_options` (e.g. `environment={"obstacles": [...]}`),
  `drive_options`.

`reset(seed=None)` uses `spec.seed + episode` so runs are reproducible; failures (burned parts, crashes)
terminate an episode unless `terminate_on_failure=False`.

A task can also be a JSON file instead of Python (`robotwin.task`): the world, the sensors to add, the observations and
actions as above, named values read from the run (`"x": "pose:O1.position[0]"`, `"v": "odom.linear_velocity[0]"`, or
`{"sensor": "scan", "field": "ranges", "slice": [10, 20], "reduce": "min"}`) and the reward, success and failure as
expressions over them (`"reward": "-abs(x - 0.5) - 0.1 * abs(v)"`, `"success": "abs(x - 0.5) < 0.03 and abs(v) < 0.05"`,
`success_reward`, `failure_reward`; only numbers, operators, comparisons, and/or/not, `a if c else b` and abs, min, max,
sqrt, exp, log, hypot, clip, sum, mean run). `RobotWinEnv(load_task("task.json"))`; `load_task(..., example="empty")`
moves the same task to another world; `evaluate(env, policy, episodes=10)` gives each episode's return, length and end
(success, failure, time) with their means; `task_experiment("task.json", repeats=10, path="experiment.json")` writes the
same task as the experiment the app and `experiment.run` run (the world's own controller for an episode's length, the
objects' position values as metrics, the success's range as their criteria). Example: `examples/tasks/drive-to-line.json` (a proportional controller
reaches the line in about 58 steps; reversing fails).

Parallel training: `VectorEnv(spec, n)` (threads on our side, one server process per env) or
`make_gym_vector_env(make_spec, n)` / SB3 `SubprocVecEnv` (see `examples/train_ppo.py`).

The training's record: `log = TrainingLog()`, `env = log.watch(env)` (or `log.callback()` for SB3) records every episode as
it ends (return, length, success / failure / time); `log.save("runs/ppo-1", title=...)` writes `training.csv`,
`returns.png` (each return and the moving average) and `report.md`. `TrainingLog(videos={"episodes": ["first", "best",
"last", 50], "fps": 10})` films those episodes through the server's camera (`render.record`; `width`, `height`, `eye`,
`target` or `object` too) and `save` writes them to `videos/` and shows them in the report.

### High-level SDK (`robotwin.sdk`)

The world, its runs, experiments and reports as Python objects over the JSON-RPC API:

```python
from robotwin.sdk import World

with World.open(example="empty", workdir="out") as w:
    box = w.add_box("Box", size=(0.05, 0.05, 0.05), position=(0, 0, 0.3))
    box.mass = 0.2                           # world.edit
    run = w.run(seconds=0.5)                 # analysis.run
    z = run.channels[box.channel("pz")]      # a NumPy array (with NumPy)
    run.report("out/fall.pdf", purpose="How fast does a box fall?")
    ex = w.experiment(factors=[{"target": "environment.Gravity", "values": [9.81, 1.62]}],
                      metrics=[{"name": "low", "source": "Box.z", "reduce": "min", "accept": "< 0.06"}], duration=0.35)
    print(ex.passed, ex.uncertainty()["success"], ex.cause(verify=True)["causes"])
```

`Run`: `channels`, `time`, `frame()`, `report()`, `compare()`, `overlay()`, `calibrate()`, `reliability()`. `ExperimentRun`:
`uncertainty()`, `diagnose()`, `cause()`, `regression()`. Files are written under `workdir`.

### Experiments (parameter sweeps)

```python
from robotwin.experiment import Experiment, Factor, Metric

exp = Experiment(world="car.rwworld", duration=2, repeats=5,
                 factors=[Factor("environment.AmbientC", [0, 25, 40])],
                 metrics=[Metric("Plaka.distance", "final", "distance")])
result = exp.run()        # RobotWin.Headless --experiment, the app's own solvers
runs, summary = result.to_pandas()
```

Every combination runs with its own seeds; `result.metric("distance")` gives the mean and its 95 % confidence interval. A file saved from the app's **Experiment** window runs with `run_spec("experiment.json")`. Jupyter example: `examples/experiment.ipynb`.

### Imitation learning

```python
from robotwin.imitation import record_episodes, load_demos, fit_linear_policy, save_npz
record_episodes(env, expert_policy, "demos/run.jsonl", episodes=10)
demos = load_demos("demos/run.jsonl")
save_npz("demos/run.npz", demos)          # observations, actions, rewards, terminals, episode_starts
policy = fit_linear_policy(demos)         # pure-Python behaviour-cloning baseline
```

### AI assistants (MCP)

`python -m robotwin.mcp` serves RobotWin to an AI assistant as an engineering tool over the Model Context Protocol
(stdio, standard library only). In the assistant's configuration:

```json
{"mcpServers": {"robotwin": {"command": "python", "args": ["-m", "robotwin.mcp", "--example", "factory-cell"]}}}
```

The tools load a world, step it, read its sensors (a camera's frame comes back as a picture), drive its actuators, read
its events and faults, keep a run and bring it back (`save_state`, `restore_state`), record a run and give its charts,
pictures, video and a report with the video, and run experiments (`run_experiment`); the `call` tool reaches every API
method. `examples/paper_drop.py` runs a whole experiment and its report without the app. Details: [docs/API.md](../docs/API.md).

### Image datasets

`robotwin.dataset.collect(sim, "dataset", samples=200)` renders the loaded world from a camera turning round the scene and
writes, for each sample, the colour picture, 16-bit instance and class masks and the box of every object seen
(`labels/*.json`); with `randomize` the world starts again with its own seed and poses before each one. `vary_light` draws the
light's side and the exposure for each sample and `vary_colours` the objects' colours (the shadows turn with the light);
`formats=("coco", "yolo")` also writes it for the usual trainers: COCO (`annotations/instances.json`: boxes, areas and
run-length masks) and YOLO (`labels/0000.txt`, `data.yaml`). `save_pcd` writes a point cloud as the Point Cloud Library's
PCD (ASCII or binary) and `lidar_points` turns a LiDAR scan into points in the sensor's frame (each layer at its elevation);
`save_mask_png` and `save_ply` write masks and point clouds on
their own.

### ROS without ROS

`python -m robotwin.rosbridge --example car --port 9090` serves the bridge topics over a rosbridge-v2
compatible WebSocket (roslibjs, web dashboards). The ROS 2 node lives in `ros2/robotwin_bridge`.

### Tests

```bash
python -m unittest discover -s python/tests -v
```
