# Tools

Everyday development needs only the .NET CLI, the app's own command-line modes and one PowerShell script.

## .NET CLI

| Task | Command |
| --- | --- |
| Build (debug) | `dotnet build RobotWinStudio.sln -c Debug` |
| Build (release) | `dotnet build RobotWinStudio.sln -c Release` |
| Unit tests | `dotnet test RobotWinStudio.sln` |
| Run the app | `builds\RobotWin.Studio\Debug\net10.0-windows\RobotWinStudio.exe` |
| Clean | `dotnet clean RobotWinStudio.sln` (or delete `builds\`) |
| Vulnerable packages | `dotnet list RobotWinStudio.sln package --vulnerable` |

## App command-line modes

`RobotWinStudio.exe` doubles as a tool. All modes exit when done. Snapshot, benchmark, self-test, gallery and overlap runs start from the default settings, panel layout and an empty recent-files list, and save none of them: the user's own settings are untouched.

| Mode | Use |
| --- | --- |
| `--selftest [--selftest-out file]` | Headless end-to-end check of every example (see [TESTING.md](TESTING.md#self-test)). |
| `--snapshot out.png --page <page> [...]` | Renders a page to PNG for documentation and visual checks (see [TESTING.md](TESTING.md#snapshot-testing)). |
| `--gallery <dir> [--gallery-filter text] [--gallery-columns 4] [--gallery-tile 460x340]` | Contact sheets of every code-generated 3D component model. |
| `--overlap-report <file>` | Builds every world template and lists parts that overlap or do not fit their shell. |
| `--bench <file> [--bench-seconds 4] [--bench-filter id,id] [--bench-copies N] [--bench-warmup 0.5]` | Frame-rate benchmark: opens every world template (or the ones named), measures it standing and running (the run after a warm-up of `--bench-warmup` simulated seconds, 0.5 by default, so its start does not count), and writes fps, frame times, the cost of each part of a frame and where opening the template went; its "düzenleme" (edit) line gives what one edit costs (the page's refresh: the scene, the collision view, the palette, the inspector). While running it also writes how much of real time the simulation kept up with, and where it ran (its own thread or the UI's frames); its lines `durmalar` and `takılmalar` give the run's stops of a frame and more by the solver that took them, and the frames that came late by what made them late (the wait for the simulation, the read, the building, the drawing, the collector, the window's other work or its standing idle). The log is written as it goes; its last line names the step under way. |
| `--perf-check <file> [--perf-baseline tools/perf/baseline.json] [--perf-tolerance 25] [--perf-seconds 1] [--perf-filter id,id] [--perf-update] [--perf-json run.json]` | Performance regression check: every world template runs headless (a warm-up, then the timed simulated seconds, best of three, each template in a process of its own) and its cost per simulated second is compared with the baseline. Each cost is also divided by a fixed CPU workload timed in the same run (a floating-point kernel none of the engine's code is in, `cpu-1`), so a baseline from another computer still compares; on the same computer the raw times are compared. Slower than the tolerance (%) is a regression: listed, and the exit code is 1. With no baseline, or with `--perf-update`, the run becomes the baseline; `--perf-json` writes the run in the baseline's format with the build's version and commit, for the release history ([Performance by release](PERFORMANCE.md)). Each line also says where the time went: the boards' code, the circuit (with its solver's steps per simulated second) and the mechanics' parts. The bodies have the shapes the world page gives the physics (the parts' 3D hulls), so the costs are those of the app. The code runs as in the app (tiered compilation with dynamic PGO): the check starts the app again with methods counted for the optimising tier at once, measures each chosen world in a process of its own, untimed first (again until its code has had 1.5 s to be optimised), and collects the garbage before each timed run, so a world's cost does not depend on what was measured before it. |
| `--run-parity <file> [--parity-only id,id] [--parity-seconds 5] [--parity-share folder]` | Every ready world run twice, by the World page's session and by the runner the API uses, and compared bit by bit: bodies, circuit signals, the boards' cycles and what they printed. Lists what differs; the exit code is 1 when a world does. Several at once sharing one empty folder with `--parity-share` divide the worlds between them. |
| `--longrun <file> [--longrun-seconds 120] [--longrun-filter id,id]` | Long-run check: every world template runs headless for minutes of simulated time, in one-second chunks, watched for the solver halting, exceptions, poses turning NaN or flying off, and managed memory that grows while it runs or stays after the run; failures and warnings are counted with the first few listed. Exit code 1 when a template has a problem. |
| `--startup-report <file>` | A normal start (splash included) that writes each start step's time from the process start, then exits. |
| `--snapshot out.png --page splash` | Draws the splash window as it looks part-way through the start. |
| `--snapshot out.png --page <page> --theme pembe:gul` | Draws a page in a theme and accent, for this run only (nothing is saved). |
| `--sim-thread on\|off` | With `--bench` or `--snapshot`: runs live simulations on their own thread (the default) or inside the UI's frames, for this run only, to compare the two. |
| `--snapshot out.png --page world --fault robot.urdf[#link]` | Imports a robot description (URDF or xacro) into a world of its own and draws it, the named link selected (its motor shows in the inspector). |
| `--snapshot out.png --page world --fault <template> --renderer wpf` | Draws the 3D view with WPF for this run (or with our own renderer, `gpu`); nothing is saved. Works with `--bench` too, to compare the two renderers. |
| `--snapshot out.png --page world --fault <template> --quality low` | The 3D quality profile for this run (`low`, `medium`, `high`): the GPU renderer's anti-aliasing, shadow cascades and texture filtering; nothing is saved. Works with `--bench` too. |
| `--snapshot out.gif --page world --fault <template> --simulate 1 --wait 2 [--frames 40] [--frame-interval 100] [--frame-step s] [--frame-crop x,y,w,h] [--frame-scale 0.5]` | A moving picture: after the wait the page is captured `--frames` times, `--frame-interval` ms apart, the world stepped on `--frame-step` simulated seconds between frames (the interval by default, so it plays at its own speed), cut and scaled, and written as one looping GIF. Each frame has its own 256-colour palette. `<template>:clean` leaves nothing selected (no handles or label over the robot). `<template>:vapour` turns on the vapour density view for that picture only: the World view's, and with `--analysis` the render window's (the liquids' clear vapour coloured by liquid; the setting is not saved). A shot in `docs/images/shots.json` with `"gif": true` is made this way by `doc_images.py`. |
| `--snapshot out.frames --page world --fault <template> [the moving picture's options]` | The same frames as a moving picture's, each written as a PNG into that folder as it is captured (`frame0000.png` …): a video's hundreds of full frames do not have to fit in memory. |
| `--esp32-build sketch.ino [--esp32-out folder] [--esp32-install]` | Builds the sketch for a real ESP32 with Espressif's toolchain (the hardware-compatible mode); `.bin`, `.bootloader.bin`, `.partitions.bin`, `.merged.bin` and `.elf` are copied to the folder, the log goes to `sketch.esp32build.txt`. `--esp32-install` installs the toolchain first when it is missing. |
| `--snapshot out.png --page world --fault sugar-motor:set.nozzle=1.5 --simulate 0.25 --dock-log` | `…:set.<parameter>=<value>` sets that parameter on every object of the template that has it before the run (here a narrower throat: the motor bursts, a real failure in **Events** and on its object). |
| `--snapshot out.png --page schematic --example esp32-dimmer --esp32-mode hardware --simulate 1.5 --fault serial` | Runs every ESP32 of this run, circuit and world, in the hardware-compatible mode (on the Xtensa emulator, nothing is saved; `fast` the other way) and shows the serial monitor (`--fault log`: the events). |
| `--esp32-compare report.md [--esp32-seconds 8] [--esp32-compare-filter id,id]` | The two modes side by side (stage 6): every ESP32 world template runs the same simulated time in the fast mode and on the Xtensa emulator; the report lists, per template, the serial lines (exact and with the numbers masked, boot logs aside), each ESP32 output pin's final level or PWM, and how fast each mode ran; templates needing what the emulator lacks are listed with the reason. `--esp32-compare-filter` runs only the named templates. |
| `--esp32-libs report.md --esp32-libroot folder [--esp32-seconds 6]` | Third-party libraries: each library's own small sketch is built for the fast mode and for the real chip, and both run for a few seconds on a lone ESP32 DevKitC; the report gives each library's version, whether it builds and runs in each mode and the result line it printed (the guide's table). The libraries are installed in the folder with arduino-cli. |
| `--esp32-compat report.txt` | The two modes' compatibility: every ESP32 sketch in the world templates and examples built with the real toolchain; flash, RAM, time or the first error for each. Exit code 0 when all build. |
| `--render-test file` | Render test: the scene mirror and the GPU renderer, checked by drawing small scenes and reading them back (see [Testing](TESTING.md)). |
| `--render-compat report.md` | Graphics card compatibility: the renderer opens on every graphics card of this computer (the software card and WARP too) at each feature level from 11.1 down to 10.0; the render checks, a template's cover (a PNG beside the report, compared with the first card's) and its time, whether the picture can be shared with WPF, and which card the app picks are written (see [Testing](TESTING.md#graphics-card-compatibility)). |
| `--snapshot out.png --page world --fault <template> --simulate <s> --wait <s> --perf` | Shows the performance indicator for this run only (nothing is saved); the world, stepped for `--simulate` seconds, then runs live for `--wait` seconds, so the indicator shows each solver's cost per simulated second. |
| `--snapshot out.png --page world --fault <template> --simulate 1 --wait 300 --memory-log file.tsv` | A long live run: the world runs for `--wait` seconds while the managed memory after a full collection and the working set are written every two seconds. A leak shows as a line that keeps rising. |
| `--soak report.md [--soak-seconds 20] [--soak-rounds 2] [--soak-filter id,id]` | Soak run: every world template opened, run live, stopped and closed, round after round. After each close the memory is measured after a full collection, and a weak reference says whether the closed world was let go; the report ends with the growth from round to round and any world still held, and with one second of layout: the elements whose size changed most often, every LayoutUpdated handler's runs and how often it left the layout dirty, and the operations waiting in the dispatcher's queue (a layout that dirties itself shows as hundreds of thousands of runs a second). |
| `--snapshot out.png --page <page> --theme <theme> --contrast-report file` | Adds to the file every text on the page (and its open windows and popups) that cannot be read in that theme: below WCAG AA's contrast against the solid backgrounds behind it, translucent ones mixed in (4.5:1 for small text, 3:1 from 24 px or from 18.66 px bold; `--contrast-min <ratio>` sets one bar for all). Text over a 3D view (labels, measurements, overlays) is judged against the scene itself: twelve points of the page's picture around it, with its own backing laid over them, the worst counting (marked `3B sahne üstünde`). One line per text: page, theme, ratio, colours, where, text. |
| `python tools/scripts/contrast_check.py <RobotWinStudio.exe> [--quick]` | Runs `--contrast-report` over every page in all 16 themes, and over the guide's picture states (dialogs, popups, tuners) and every Help chapter in four of them; prints the unreadable texts grouped, and the controls the theme has no style for (drawn by Windows), and exits 1 when there is any or when a state ended in an error or never. A few states run side by side (`tools/scripts/ui_runs.py`, as in the two checks below). |
| `python tools/scripts/token_scan.py [--list \| --check \| --update]` | Counts the places in the interface's own files that bypass the design tokens: colour values in XAML, `Color.FromRgb` / `Brushes.*` in C#, and font sizes off the type scale (12, 13, 14, 20, 30). Drawing code (canvases, 3D, symbols, instruments) draws technical colours on purpose and is not counted. `--check` exits 1 when a file's count grew past `tools/tokens/baseline.json`; `--update` makes today's counts the baseline. |
| `--snapshot out.png --page <page> [--fault …] --press <name>` | The button of that name (its `x:Name`) is pressed before the picture, so the menu or the window it opens is in it, e.g. `--page world --press ViewButton`. |
| `--snapshot out.png --page <page> --keyboard-report file` | Appends to the file every control a mouse can use (button, switch, box, list, slider, tab) that the window's Tab order never stops at, with the reason where it is known (out of the Tab order, cannot take the focus). The order is worked out by WPF's own rule from the window's first stop, without moving the focus; a control inside a list counts as reached when its item is. The last line says where the round ends (a trap shows there). |
| `python tools/scripts/layout_check.py <RobotWinStudio.exe> [--sizes 1280x720,960x540]` | Runs `--layout-report` over every page at the sizes a 1920 × 1080 screen gives at 100 %, 125 %, 150 % and 200 % (1920 × 1080, 1536 × 864, 1280 × 720, 960 × 540): a button, box or list cut off by the window or by a panel that does not scroll, or lying over another one (`Shell/LayoutAudit.cs`); scrolled out of view does not count. The windows that open beside the main one (materials, experiment, HMI, render…; `WINDOWS` in `ui_runs.py`) are opened as on a 1080p screen at 150 % (`--screen 1280x680`) and checked the same way; a window larger than the screen is a finding too. A new window is added to that list. It also counts each page's icon buttons (`Shell/ButtonCount.cs`; panels and the selection's bar left out) against a limit. Exits 1 on any finding. |
| `python tools/scripts/keyboard_check.py <RobotWinStudio.exe>` | Runs `--keyboard-report` over every page (empty, and with a design open on the schematic and the PCB) and over the windows that open beside the main one (`WINDOWS` in `ui_runs.py`): the controls a mouse can use that the window's Tab order never lands on. Exits 1 on any finding. |
| `--lang en` | Runs in a language pack's language, for this run only (with `--snapshot`, draws a page in it). |
| `--lang-missing <file>` | With `--snapshot`: adds the page's texts the pack leaves untranslated to the file, one JSON line each (`--page library` adds the whole part catalogue and the examples). Every entry of the run's event logs, world and circuit, is checked too, shown or not. |
| `--api <port> [--world f.rwworld]` | The app as a windowless automation server (see [API.md](API.md)). |
| `--bake-geometry f.rwworld [--out g.json]` | Writes the app's body geometry (model hulls included) beside a world for the headless tool. |
| `--export-logo <dir>` | Exports the logo as PNG sizes + ICO (also on Settings → *About*). |
| `--register-file-types`, `--unregister-file-types` | Registers / removes `.rwproj`, `.rwworld`, `.rwsim`, `.rwpart`, `.rwlib`, `.rwfp`, `.rwmodel` for the current user (HKCU). Used by the installer. |
| `<file>` | Opens a RobotWin file. |

### Refreshing the guide's pictures

Every picture in the guide is listed in `docs/images/shots.json` with the arguments that make it (and a crop where it is cut from the window). `tools/scripts/doc_images.py` renders them:

```powershell
$exe = "builds\RobotWin.Studio\Release\net10.0-windows\RobotWinStudio.exe"
python tools\scripts\doc_images.py $exe                         # Turkish: docs\images\
python tools\scripts\doc_images.py $exe --lang en               # English: docs\images\en\
python tools\scripts\doc_images.py $exe --lang en home modeler  # only these
python tools\scripts\doc_images.py $exe --jobs 3                # three at a time
```

Each run has an empty profile on a drive letter mapped with `subst`: a picture that shows a folder shows `R:\Documents\…`, not the computer's own path. A world's render ends before its picture is taken (`--wait` starts after it). Pictures are written with 256 colours where the difference is not seen.

A picture that looks as it did is not written again; `--all` writes them all. `docs/images/made.json` holds the version each was last looked at with, and `doc_check.py` warns of those not looked at since the version changed: run both languages before a release.

The English guide uses `docs/images/en/` and falls back to the Turkish picture where an English one is missing. Selectors such as `--frame`, `--arm` and `--pid` take an object's Turkish name; in English they also find the English name an example gives it.

## tools/build-installer.ps1

Publishes the app, lays out the components (the app, its own .NET 10 runtime, the Arduino compiler, the Open CASCADE bridge), packs each into an `.rwpack` with the native setup, compiles the one setup `RobotWinStudio-Setup-<version>.exe` with their sizes and SHA-256, and proves it by installing them all into a portable folder; output in `builds\installer\release`. `-NoArduino` skips the Arduino compiler, `-Repo owner/name` sets where the setup downloads from. See [BUILD_RELEASE.md](BUILD_RELEASE.md).

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 -Version 1.7.0
```

## tools/scripts/build_fmu_runtime.ps1

Builds the binary every exported circuit FMU carries: the solver compiled with NativeAOT into one DLL with the FMI 2.0 co-simulation functions (`tools/RobotWin.FmuRuntime`, about 35 MB, nothing to install on the importer's side). The app's build copies it to `FmuRuntime\` beside the app; `tools/build-installer.ps1` runs it first. Needs Visual Studio's C++ tools (the native linker).

```powershell
powershell -ExecutionPolicy Bypass -File tools\scripts\build_fmu_runtime.ps1
```

## External tools the app calls

| Tool | Called by | For |
| --- | --- | --- |
| `arduino-cli` | `Studio/RobotWin.Studio/Firmware/ArduinoCompiler.cs` | `arduino-cli compile --fqbn arduino:avr:uno` (or `arduino:avr:nano`) → `sketch.ino.hex` in `%LOCALAPPDATA%\RobotWinStudio\Build` |
| MSVC `cl.exe`, `lib.exe` (via `vcvars64.bat`) | `CoreSim/.../Firmware/Esp32/Esp32SketchCompiler.cs` | ESP32 sketch DLLs and the `rw_esp32hal.lib` HAL library, cached in `%LOCALAPPDATA%\RobotWin\esp32hal-cache` |
| `dotnet build` | `CoreSim/.../Sdk` | The C# scripts in worlds (see [Physics scripts](SDK.md)) |

## Legacy tools

The rest of `tools/` belongs to the 1.x Unity-based design and is not needed for the current app: `rt_tool.py` (setup/build orchestration for Unity and the C++ engines), `scripts/` (native/firmware build scripts, Blender/FBX/GLB conversion, QA helpers), `debug_console/`, `RobotWinFirmwareMonitor/`, `GoldenTraceRecorder/`, `RpiSmokeTest/`, `rpi/`, `fixtures/`, `issue_bodies/`. Their documentation is in [archive/](https://github.com/Kinin-Code-Offical/robotwin-studio/tree/main/docs/archive).
