# Performance from release to release

At every release all the world templates run headless and the milliseconds of computing each simulated second takes are measured (`--perf-check`). That time is divided by a fixed CPU workload timed in the same run (a 384 × 384 matrix product and a square-root and sine sum, one thread, the best of five; `cpu-1`): the resulting **score** compares with a release measured on another computer too. A smaller score is a faster template. Each template is measured in a process of its own, warmed up for at least 1.5 s and timed as the best of three runs, so what one template leaves behind (its methods' profile, the heap) does not reach the next one's time.

The calibration workload is independent of the engine. It used to be 64 boxes' physics for 1 s: as the physics got slower so did the calibration (from 134 ms to 841 ms since 0.8.0), and a slower engine looked faster by its scores. A measurement saved with the old calibration is compared by raw times on the same computer only.

At every push CI makes the same measurement against `tools/perf/baseline.json` and writes a template that got slower as a warning; the history here keeps one point per release (`tools/perf/history.json`).

![Each template's score from release to release, each in a small chart of its own](../images/en/perf-history.svg)

Each release's score and its change from the release before:

<!-- perf-history:begin -->

| Template | 0.8.0 | 0.11.0 |
| --- | ---: | ---: |
| arazi-parkuru | 1.91 | 3.33 (+74 %) |
| buhar-kapak | — | 18.2 |
| camera-line | 2.09 | 2.49 (+19 %) |
| car | 1.44 | 2.41 (+67 %) |
| containers | 0.529 | 3.81 (+620 %) |
| displays | 5.39 | 5.86 (+9 %) |
| empty | 0.0203 | 0.0339 (+67 %) |
| esnek-govdeler | — | 140 |
| esp32-espnow | — | 8.14 |
| esp32-internet | — | 6.87 |
| esp32-mdns | — | 4.81 |
| esp32-neopixel | 1.53 | 2.95 (+94 %) |
| esp32-quad | 7.07 | 19.3 (+172 %) |
| factory-cell | 4.83 | 7.24 (+50 %) |
| glider | 4.14 | 7.98 (+93 %) |
| hydraulic-press | — | 1.78 |
| kagit-dusurme | — | 35 |
| kapali-atolye | 1.71 | 2.94 (+72 %) |
| kapali-gezgin | 6.8 | 9.95 (+46 %) |
| lights | 2.04 | 2.27 (+11 %) |
| line-follower | 15.6 | 17.2 (+10 %) |
| mecanum | 2.1 | 5.55 (+164 %) |
| mini-drone | 3.38 | 10.5 (+209 %) |
| motor-glider | 7.42 | 13 (+76 %) |
| motor-wheel | 0.696 | 1.35 (+95 %) |
| production-line | — | 12 |
| prop-stand | 1.09 | 3.08 (+183 %) |
| ps5-car | 3.53 | 6.43 (+82 %) |
| ps5-plane | 11.2 | 20.6 (+84 %) |
| sarkac | 0.184 | 0.568 (+209 %) |
| scara-cell | 1.54 | 4.42 (+188 %) |
| sensor-rover | 7.12 | 8.38 (+18 %) |
| servo-arm | 4.92 | 7.07 (+44 %) |
| shell-box | 0.963 | 1.02 (+6 %) |
| solid-rocket | 2.48 | 2.92 (+18 %) |
| sonar | 0.422 | 0.504 (+20 %) |
| su-bardagi | 26.1 | 42.6 (+63 %) |
| sugar-motor | 0.186 | 0.199 (+7 %) |
| surfaces | 0.0449 | 0.188 (+319 %) |
| trafik-isigi | 3.96 | 5.69 (+44 %) |
| two-boards | 0.288 | 0.309 (+7 %) |
| water-rocket | 0.294 | 0.466 (+58 %) |
| wind-lab | 0.267 | 0.976 (+265 %) |
| z-axis | 24.2 | 38.4 (+59 %) |

<!-- perf-history:end -->

## On a weak computer

`tools/scripts/weak_machine.ps1` runs the same check inside a job object: 2 cores, each 30 % of one of this computer's cores (a hard cap on CPU time), 4 GB of memory; every process the app starts is under the same limits. It stands for a low-end laptop. The table is each template's real-time ratio (simulated seconds per wall-clock second; 1 keeps pace with real time), measured on 6 December on this computer (Core Ultra 9 275HX, 24 cores); the first column is the run without limits.

```powershell
powershell -ExecutionPolicy Bypass -File tools\scripts\weak_machine.ps1
powershell -ExecutionPolicy Bypass -File tools\scripts\weak_machine.ps1 -Cores 4 -Speed 0.5 -MemoryGB 8 -Filter car,scara-cell
```

| Template | This computer (24 cores) | Weak computer (2 cores × 30 %, 4 GB) |
|---|---:|---:|
| arazi-parkuru | 7.3 | 7.4 |
| buhar-kapak | 1.3 | 0.1 |
| camera-line | 10.0 | 9.2 |
| car | 9.9 | 1.2 |
| cloth | 0.4 | 0.2 |
| containers | 19.2 | 14.4 |
| displays | 3.8 | 0.7 |
| empty | 439 | 32.0 |
| esnek-govdeler | 0.5 | 0.3 |
| esp32-espnow | 5.0 | 0.4 |
| esp32-internet | 7.2 | 0.5 |
| esp32-mdns | 6.7 | 0.5 |
| esp32-neopixel | 13.2 | 2.1 |
| esp32-quad | 2.1 | 0.9 |
| factory-cell | 5.4 | 1.7 |
| glider | 8.0 | 4.4 |
| hydraulic-press | 10.4 | 2.1 |
| kagit-dusurme | 2.9 | 1.7 |
| kapali-atolye | 7.2 | 6.3 |
| kapali-gezgin | 2.1 | 0.9 |
| kizaran-tel | 12.3 | 12.5 |
| lake | 79.2 | 23.8 |
| lights | 5.7 | 3.4 |
| line-follower | 1.2 | 0.7 |
| mecanum | 4.0 | 1.5 |
| mini-drone | 0.9 | 0.3 |
| motor-glider | 2.6 | 0.9 |
| motor-wheel | 18.0 | 3.4 |
| production-line | 2.0 | 0.2 |
| prop-stand | 3.2 | 1.2 |
| ps5-car | 5.3 | 1.7 |
| ps5-plane | 1.2 | 0.5 |
| sarkac | 110 | 54.1 |
| scara-cell | 7.8 | 1.7 |
| sensor-rover | 2.1 | 0.8 |
| servo-arm | 2.7 | 0.6 |
| shell-box | 49.5 | 66.5 |
| solid-rocket | 7.0 | 7.0 |
| sonar | 48.4 | 4.7 |
| su-alti-robotu | 9.4 | 9.7 |
| su-bardagi | 0.7 | 0.1 |
| sugar-motor | 104 | 14.2 |
| surfaces | 28.2 | 24.3 |
| trafik-isigi | 5.7 | 1.4 |
| two-boards | 79.1 | 11.5 |
| water-rocket | 68.3 | 26.1 |
| wind-lab | 42.3 | 40.7 |
| z-axis | 0.6 | 0.1 |

On the weak computer 30 of the 48 templates run at real time or faster. The slowest: `su-bardagi` (0.1×), `z-axis` (0.1×), `buhar-kapak` (0.1×), `cloth` (0.2×), `production-line` (0.2×), `esnek-govdeler` (0.3×); liquids, steam, flexible bodies and the ESP32's network templates. A template's headless check used at most 0.21 GB of memory; the windowed app adds its interface and drawing. The minimum requirements come from this measurement: [Getting started](en/guide/01-getting-started.md).

## A new release's point

The release workflow (`.github/workflows/release.yml`) makes the measurement itself and puts `perf-run.json` among the release's artifacts. By hand:

```powershell
RobotWinStudio.exe --perf-check perf.txt --perf-json perf-run.json
python tools/scripts/perf_history.py add perf-run.json --version 0.14.3
python tools/scripts/perf_history.py render
python tools/scripts/perf_history.py check --tolerance 25
```

`add` puts the run into the history (replacing the same version), `render` rewrites this page's table and chart in both languages, `check` compares the newest release with the one before and names the templates slower than the tolerance (exit code 1).

The first point (0.8.0) is the times measured on 28 November, two days before 0.8.0 was released, on this computer (24 cores); its score is reckoned with the new calibration measured on the same computer (49.7 ms; `perf_history.py add … --calibration 49.69`). The 0.11.0 point was measured on 2 December from main after 0.11.0 (commit `28262da`) on the same computer. Between the two, 26 of the 44 templates got more than 25 % slower; most of all `containers` (+620 %), `surfaces` (+319 %), `wind-lab` (+265 %), `mini-drone` (+209 %) and `sarkac` (+209 %).
