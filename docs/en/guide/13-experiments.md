# 13. Experiments: parameter sweeps and confidence intervals

Running a world once gives one result. An experiment runs the same world at every combination of the settings you vary, each one several times with its own seed (sensor noise, part tolerances, `random()`), and gives every metric's mean, standard deviation and 95 % confidence interval. Experiments run without a window, in the background, with the app's own circuit, physics and sensor solvers.

## The experiment file

An experiment is a JSON file:

```json
{
  "name": "Free fall",
  "worldFile": "falling-ball.rwworld",
  "duration": 0.3,
  "sampleInterval": 0.005,
  "repeats": 5,
  "seed": 1,
  "tolerances": false,
  "firmware": true,
  "factors": [
    { "target": "environment.Gravity", "values": ["9.81", "1.62"] },
    { "target": "Ball.z", "from": 0.5, "to": 1.5, "steps": 3 }
  ],
  "metrics": [
    { "name": "top speed", "source": "Ball.speed", "reduce": "max" },
    { "name": "drop", "source": "Ball.z", "reduce": "range" }
  ]
}
```

- **duration** is each run's simulated time (s), **sampleInterval** how often the metrics are read.
- **repeats** is how many times each combination runs; the seeds are `seed`, `seed + 1`, … The same seed gives the same noise and the same tolerance draw, so an experiment repeats exactly.
- With **tolerances** on, the part values are drawn again from their tolerance bands in every run (Monte Carlo).
- With **firmware** off the boards' firmware does not run: the circuit and the mechanics only.

### Factors

| Target | What changes |
| --- | --- |
| `environment.<setting>` | The environment: `AmbientC`, `Gravity`, `Friction`, `WindX`, `WallHeight`, `AirDensity` … |
| `<object>.<parameter>` | A part's parameter, by its key: `rpm`, `fault`, `fault_value`, `model` … |
| `<object>.x`, `.y`, `.z`, `.roll`, `.pitch`, `.yaw` | Where it is placed (m) and how it is turned (°) |
| `<object>.mass` | Its mass (kg) |

An object is named by its name or its id. The values are listed with `values`, or a range `from`–`to` in `steps`. Every value of every factor is combined with every other.

### Metrics

| Source | What is read |
| --- | --- |
| `<object>.x`, `.y`, `.z` | Its position (m) |
| `<object>.speed` | Its speed (m/s) |
| `<object>.distance` | The path it travelled through the run (m) |
| `<object>.roll`, `.pitch`, `.yaw` | Its attitude (°) |
| `<object>.tilt` | How far its own up leans from the vertical (°): a sheet's tilt from lying flat, whichever way |
| `<object>.temperature` | Its temperature (°C) |
| `node:<net or part.pin>` | A voltage (V) |
| `machine:<object>.<quantity>` | A machine's quantity, by the API's `machine.get` keys: a cylinder's `x` (m), `v`, `pa`, `pb` (bar), a unit's `p` … |
| `pin:<board>.<pin>` | A board pin's voltage (V) |
| `pose:<object>.x` … | The same as `<object>.x` (the API's name) |
| `latency:<source>@<level> -> <source>@<level>` | A delay (s): each time the first source rises through its level a clock starts, and it stops when the second rises through its own; each stop is one sample. Either source can be any of the above. For example, from a sensor's output to a motor's speed: `latency:node:Sensor.OUT@2.5 -> Motor.speed@0.1` |
| `hinge:<object>.<band>.<quantity>` | A living hinge's band (from 1): `angle` (°), `moment` (N·m), `strain`, `peak_strain`, `set_angle` (°), `cycles` (folds), `damage` (Miner's sum), `broken` (0 or 1) |

A loop's time splits this way: one latency metric from the sensor to the board's input, from the input to its output (the code's reaction), from the output to the driver and the motor, each gives one link of the chain. A code's reaction from pin to pin is resolved to the co-simulation's step (the board sees a change on its input at the next step). Measured on a Uno loop copying D2 to D9, a DRV8833 and a TT motor: the code one step (50 µs), the bridge conducting half the time 1.37 ms (its input's 2 ms filter), the motor's current at half its stall current 1.9 ms, the motor at half speed 19 ms. The same at every edge.

**reduce** turns the samples into one number: `final` (the last value), `mean`, `min`, `max`, `rms`, `range` (largest − smallest),
or a moment: `time ≤ 0.01` (also `time <= 0.01`) is when the value first fell to 0.01, `time ≥ 1` when it first rose to 1 (s),
placed between the two samples it crossed in; a run where it never did has no number. A sheet's landing is
`{ "source": "Sheet.z", "reduce": "time <= 0.01" }`. `period` is the mean time between the value's rising passes through
the middle of its swing (s): a pendulum's, a spring's. A body's or a machine's moment is dated by when the physics computed
it (it steps in 1 ms and keeps the rest for the next), so it comes out the same however finely it is sampled.

**accept** (optional) is what a run must give to pass: `"≤ 0.2"`, `"< 0.2"`, `"≥ 1"`, `"> 1"` or `"0.1 … 0.3"` (`<=`, `>=` and
`..` read too). A run passes when every metric with a criterion falls in it; the report opens with the verdict (**Passed** or
**Not passed**, how many runs met every criterion, and what each run that missed gave), each judged metric's table has a
*passed* column, `runs.csv` an `accepted` column and `summary.csv` `accepted` and `runs` columns.

```json
{ "name": "stroke", "source": "machine:Cylinder.x", "reduce": "max", "accept": "≤ 0.2" }
```

**theory** (optional) is the value a formula gives for the metric: the report sets each combination's measured mean beside
it with the difference as a share of it. A box dropped 0.2 m reaches it in √(2h/g) = 0.2019 s; measured, 0.2017 s (−0.08 %):

```json
{ "name": "0.2 m down", "source": "Box.z", "reduce": "time <= 0.3", "theory": 0.2019 }
```

The whole experiment is checked before the first run: a factor's target or value, a metric's source, reduction or criterion
that is not right stops it with every problem listed at once (exit code 2), rather than failing every run with the same
error. Runs that still fail are summarised at the top of the report, error by error with the runs it hit, and a combination
with no finished run shows no numbers (—), not zeros.

From the window: **Simulation → Experiment: parameter sweep…** offers the open world's factors and metrics in lists, runs the experiment in the background, shows each combination's mean and confidence interval, and writes the files under **Documents\RobotWin\Experiments** with a copy of the world as run. **Save experiment** keeps the settings as JSON; the command line runs the same file.

In a world with nothing random in it (no noisy sensor, no tolerances, no `random()`) every seed gives the same result, and the standard deviation is 0.

## Running it

```powershell
RobotWinStudio.exe --experiment experiment.json --experiment-out results
```

`--experiment-world world.rwworld` takes the place of the experiment's world file. The folder gets:

- **runs.csv:** every run with its combination, seed, factor values and metrics;
- **summary.csv:** each combination's n, mean, standard deviation and 95 % confidence interval per metric;
- **report.md:** what was run, and a table per metric;
- **experiment.json:** the experiment as run, with the world file's full path (to repeat it);
- **junit.xml:** the runs as JUnit test cases, the test report CI reads (GitHub Actions, GitLab, Jenkins): a run that missed
  a criterion is a failure with what it missed, one that could not finish an error, every metric's value in its output;
- **progress.log:** progress.

Exit code 0: every run finished (and met its criteria); 1: some failed (their error is in `runs.csv` and at the top of the
report); 2: the experiment could not start (every problem is printed); 3: every run finished, but some missed a criterion.

## Through the API, without the app

An agent or a script runs the same experiment over the API: `experiment.run` with the experiment as `spec` (or a saved
`file`) runs the loaded world and returns the verdict, every combination's statistics and every run; `out` writes the same
four files. Then `analysis.run` records one run as the render does, and `analysis.export` with `video` writes one HTML page:
the experiment's verdict, criteria and runs first, then the replay as a moving picture (each frame's time in its corner, the
bodies' shadows on the floor) and the charts. `python/examples/paper_drop.py` does this for the A4 paper drop:

```json
{
  "name": "A4 paper drop", "duration": 5, "sample_interval": 0.005, "repeats": 1, "firmware": false,
  "factors": [{ "target": "A4 kâğıt (80 g/m²).pitch", "values": [8, 9, 10] }],
  "metrics": [
    { "name": "landing (s)", "source": "A4 kâğıt (80 g/m²).z", "reduce": "time <= 0.01", "accept": "1.43 .. 3" },
    { "name": "largest tilt (°)", "source": "A4 kâğıt (80 g/m²).tilt", "reduce": "max", "accept": "> 12" },
    { "name": "speed at the end (m/s)", "source": "A4 kâğıt (80 g/m²).speed", "reduce": "final", "accept": "<= 0.01" },
    { "name": "tilt at the end (°)", "source": "A4 kâğıt (80 g/m²).tilt", "reduce": "final", "accept": "<= 1" }
  ]
}
```

A sheet falling flat at its terminal speed (about 1.06 m/s) would take 1.43 s for the 1.5 m. Tipped 8°, 9° and 10° about
its short side, the sheets land at 1.73, 1.78 and 1.98 s, their air rocks them up to 18°, 28° and 58°, and their edges bend where they meet the floor. A sheet that lands
drifting sideways skates on the air under it for a while; each lies still and flat after: all three pass. The experiment, a 5 s recording of the fall and the skate after it, its 101-frame video and the page take under fifteen seconds (the bending sheet is 35 pieces).
Through MCP the tools are `run_experiment`, `run_analysis`, `replay_video` and `export_report`.

## Optimizing a design

An experiment measures the levels it is given; `experiment.optimize` looks for the best ones itself. Its spec has the
experiment's run settings and metrics, and instead of factors the **variables**, each with its bounds (`min`, `max`;
`integer` for a count, `start` for where to begin), the **objective** (a metric made as small or as large as it goes, or
brought to a value: `goal: "target"`) and a **budget** of trials. Every trial runs the world as an experiment's run does.
The search is CMA-ES: from each generation of trials, ranked, it learns which way to move and how far, so it needs no
gradient and copes with noise and with variables that act together. The metrics' criteria (`accept`) are the design's
constraints: a design outside them ranks after every design inside them, the nearer the better, so the best one found
often sits on a criterion's edge.

A box dropped onto the floor lands, falling freely, after t = √(2(z₀ − 0.03)/g): asked for the height that lands it at
0.4 s, the search finds 0.815 m in 36 trials (the formula gives 0.8148 m, the landing 0.4004 s); asked for the highest
drop that still lands within 0.35 s, it settles just under the 0.631 m edge:

```json
{
  "name": "Drop to 0.4 s", "duration": 0.6, "sample_interval": 0.002, "firmware": false,
  "variables": [{ "target": "Kutu.z", "min": 0.3, "max": 2.0 }],
  "metrics": [{ "name": "landing", "source": "Kutu.z", "reduce": "time <= 0.03" }],
  "objective": { "metric": "landing", "goal": "target", "target": 0.4 },
  "budget": 36
}
```

With several `objectives` the search follows the first and the answer adds the **Pareto front**: the tried designs no
other one beats in every objective. `out` writes `trials.csv` (every trial), `optimize.json` (the spec, to run it again)
and `report.md` (the best design, the best objective by generation, the front). `method: "random"` tries points anywhere
within the bounds, a baseline to compare against. For a run that takes long, `method: "bayes"` needs far fewer trials: a
Gaussian process learns the objective from the trials so far and the next one goes where the expected improvement is
largest (after a Latin-hypercube start); the box's 0.4 s height comes out at 0.816 m in 12 trials. With two objectives
`out` also draws the front, `pareto.svg`, which the report shows. In Python `sim.optimize(spec)`; through MCP
`optimize_design`.

## Python and Jupyter

`python/robotwin/experiment.py` builds and runs the same experiment from Python (through the headless runner `RobotWin.Headless --experiment`); `to_pandas()` turns the result tables into DataFrames. `python/examples/experiment.ipynb` sweeps temperature and mass and plots them with confidence-interval bars. Details: [python/README.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/python/README.md).

## Confidence interval

If a metric's mean over a combination's *n* runs is *x̄* and its sample standard deviation *s*, the 95 % confidence interval is *x̄ ± t·s/√n*, with *t* the two-sided 95 % value of Student's t with *n − 1* degrees of freedom (12.71 at *n* = 2, 2.26 at *n* = 10, 1.96 for many runs). A combination with a single run has no interval.
