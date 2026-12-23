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

### Campaigns: thousands of runs with drawn values

Instead of the grid, each run's factors can be drawn: `"sampling": "random"` or `"latin"` (Latin hypercube: each factor's range is cut into as many strata as there are samples, each drawn once) and `"samples": 2000`. A range's distribution is chosen with `distribution`: `uniform` (the default), `log` (for ratio ranges: a mass from 1 g to 10 kg), `normal` (`from` and `to` its 95 % band); a factor with listed values draws one of them. The draws come from `seed`, so the same campaign gives the same runs. The runs are spread over the cores, and the results are the same to the bit as one after the other (with the boards' code too); `"parallel": false` runs them one after the other. In the app the **Design** box, the **Samples** count and the **Side by side on the cores** switch do the same; a factor's range ends in `log` or `normal` (`0.001..10 log`).

From the API an experiment can also branch from one moment of a run: `"from_checkpoint": "c1"` (a checkpoint taken with `sim.checkpoint`) starts every run from its own copy of that state, `duration` counts from it, and the factors are commands given then, such as `"actuator.M1.voltage"` with values `[3, 6, 9]`. Each combination runs once: the random generators are part of the state, so a repeat would be the same run.

A factor can also be written as a manufacturing tolerance: `{"target": "Arm.length", "nominal": 0.12, "tolerance": 0.0005}` or `"tolerancePercent": 2`; the band is the whole range with `uniform` and the 95 % with `normal`. `experiment.uncertainty` reads such a campaign as a Monte Carlo study: the success rate and its Wilson 95 % interval, the factors behind the failures (a logistic regression's coefficient and Spearman ρ), and each metric's mean, interval, percentiles and histogram.

A campaign's report reads its runs together rather than one by one: each metric's mean, spread and percentiles (5 %, median, 95 %), its rank correlation with each factor (Spearman's ρ: ±1 follows it, near 0 does not depend on it), and the factors' ranges over the runs that missed their criteria. `summary.csv` is one row per metric; every run is in `runs.csv`.

`ExperimentCampaignTests` checks it with three campaigns. Of 2000 boxes of 1 g–10 kg (log) dropped from 0.1–1 m, each lands within 0.2 % of √(2h/g) in vacuum (ρ with the height +1.000, with the mass −0.035); in air the lightest tenth lands 9.5 % late and the heaviest tenth on time. 2000 boxes of 1 g–100 kg, dropped from 0.1–2 m turned any way, all come to rest on a face. Of 1000 balls dropped onto a 1 mm plate from up to 30 m at up to 100 g (233 m/s), none goes through. 2000 runs take 1–5 s on this computer.

### Metrics

| Source | What is read |
| --- | --- |
| `<object>.x`, `.y`, `.z` | Its origin's position (m): the base point it was placed by, turning with it |
| `<object>.cx`, `.cy`, `.cz` | Its centre of mass's position (m) |
| `<object>.speed` | Its centre of mass's speed (m/s) |
| `<object>.distance` | The path its centre of mass travelled through the run (m) |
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

### Measurement graph

A metric can also be measured through a node graph instead of a source and a reduction: **Graph…** on its row opens it in the node editor (starting from the row's source and reduction: Channel → summary → Criterion). Channels can be any of the sources above; between them go the **Low-pass** and **High-pass filter** (first order, corner frequency in Hz), **Derivative**, **Integral**, **Scale** (gain, offset), **Absolute value**, **Two channels** (A + B, A − B, A × B, A ÷ B; B read at A's moments) and **Threshold** (level and hysteresis; it gives a 0/1 signal). Summaries reduce a signal to one number: **RMS**, **Mean** (both weighted by time), **Largest**, **Smallest**, **Range**, **Last value**, **Period**, **FFT** (the peak's frequency or amplitude, above a lower limit), and a 0/1 signal's **First rise**, **First fall**, **Number of rises**, **Time high**, **Duty cycle**. The graph ends in one **Criterion** node: the metric's value is the number at its input, and its acceptance can be written there too. A **Trace** node writes the signal it is linked to into `traces.csv` in the experiment's folder (combination, seed, trace, t, value).

Sockets are coloured by type (signal blue, 0/1 orange, number green) and a wrong type does not link: a number does not go into an input that wants a signal, a 0/1 signal goes into any signal input, and no loop is closed. Add with **Add node**, **Shift+A** or a double-click on the canvas, by searching; drag a link from an output to an input, and drag from a linked input to take its link off and lay it elsewhere; **Delete** removes the selected nodes, the wheel zooms, dragging with the right or middle button pans, **F** fits everything. The selected node's settings are on the right and whatever the graph is missing is written under it; an incomplete graph is not kept. **Try** runs the experiment's first combination once, writes each link's value on it and whether the Criterion passed, and draws the traces on the shared plot below.

![Measurement graph: the pendulum bob's x through a high-pass filter into an FFT and the criterion; tried, 0.913 Hz, passed](../../images/en/measure-graph.png)

The graph lives inside the metric in the experiment file; a headless run, the API and the AI measure with the same file. The pendulum's swing frequency:

```json
{ "name": "Swing frequency", "accept": "0.5 … 1.5", "graph": {
  "nodes": [
    { "id": "channel1", "kind": "channel", "params": { "source": "Pendulum bob (Ø40 steel).x" } },
    { "id": "highpass1", "kind": "highpass", "params": { "fc": "0.1" } },
    { "id": "fft1", "kind": "fft", "params": { "what": "peak_hz", "min_hz": "0.2" } },
    { "id": "criterion1", "kind": "criterion", "params": { "name": "Swing frequency" } },
    { "id": "trace1", "kind": "trace", "params": { "name": "Swing" } } ],
  "links": [
    { "from": "channel1", "to": "highpass1", "input": "in" }, { "from": "highpass1", "to": "fft1", "input": "in" },
    { "from": "fft1", "to": "criterion1", "input": "in" }, { "from": "highpass1", "to": "trace1", "input": "in" } ] } }
```

Validation (`MeasureGraphTests`): for a 50 Hz sine of amplitude 1 on 0.5 DC, RMS √0.75, mean 0.5, the FFT's peak at 50 Hz, a 0.5 Hz low-pass lets the DC through and a 1 Hz high-pass the sine, half the time above the threshold and one rise a period; a ramp's derivative is its slope and its integral ∫3t dt = 1.5. A ball let go from 1 m passes half way through the threshold at √(2·0.5/g) = 0.319 s; the largest of its height's derivative equals the measured speed (4.39 m/s); a link of the wrong type and a graph without a Criterion node are refused before any run. The pendulum swings at 0.913 Hz (period 1.095 s; the compound pendulum formula ≈ 1.11 s).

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
