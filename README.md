# RobotWin Studio

[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![Windows](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6.svg)](#download-and-install)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/Kinin-Code-Offical/robotwin-studio?label=release)](https://github.com/Kinin-Code-Offical/robotwin-studio/releases/latest)
[![Documentation](https://img.shields.io/badge/docs-user%20guide%20%C2%B7%20physics%20%C2%B7%20API-2ea44f.svg)](https://kinin-code-offical.github.io/robotwin-studio/en/)
[![Early access](https://img.shields.io/badge/status-early%20access%20(0.x)-orange.svg)](#robotwin-studio)

**English** · [Türkçe](#türkçe)

**Early access (0.x).** RobotWin Studio can be used today, and it is still being finished and tested. Please report what you find in [Issues](https://github.com/Kinin-Code-Offical/robotwin-studio/issues).

> ### Documentation: [kinin-code-offical.github.io/robotwin-studio](https://kinin-code-offical.github.io/robotwin-studio/en/)
> [User guide](https://kinin-code-offical.github.io/robotwin-studio/en/guide/) · [Your first project in 5–10 minutes](https://kinin-code-offical.github.io/robotwin-studio/en/guide/01-getting-started.html) · [Physics and maths](https://kinin-code-offical.github.io/robotwin-studio/en/physics/) · [Validation against theory and other tools](https://kinin-code-offical.github.io/robotwin-studio/en/guide/12-validation.html) · [Roadmap](https://kinin-code-offical.github.io/robotwin-studio/yol-haritasi/) · [Developer docs: API, SDK, build](https://kinin-code-offical.github.io/robotwin-studio/docs/) · [Türkçe kılavuz](https://kinin-code-offical.github.io/robotwin-studio/kullanim/)

| ![An Arduino turns a two-servo arm](docs/images/world-servo-arm-run.gif) | ![A servo tips a glass; the water pours into a bowl](docs/images/world-glass-pour-run.gif) | ![An ESP32 flight board takes a plane off the runway](docs/images/world-ps5-plane-flight-run.gif) |
| --- | --- | --- |
| An Arduino Uno runs its sketch; the two servos turn the arm | A servo tips a glass of water; the liquid pours as particles | A PS5 pad and an ESP32 flight board take the plane off the runway (chase camera) |

**RobotWin Studio** (early access) is a Windows engineering environment: draw a circuit, lay out its PCB, write its firmware, model a part, put parts together in an assembly and try any of it in a world with real physics, from one part's strength to a 3D printer, water in a tank or a test rig hung on ropes. No document is a required step. Arduino (ATmega328P) firmware runs as real compiled HEX on an emulated MCU, ESP32 sketches run in co-simulation with the circuit, and motors, servos, sensors, cables and parts genuinely affect each other. The interface starts in English; Turkish and other language packs are chosen in Settings → General → Language.

The [documentation site](https://kinin-code-offical.github.io/robotwin-studio/en/) holds the step-by-step user guide (complete in English and Turkish, with pictures of the current interface), the physics and maths reference and the developer docs; in the app: *Help → Online documentation*.

> **Early access.** RobotWin Studio is in early access: from 0.8.0 on its versions are numbered 0.x. The releases published as 1.0–1.7 came before that; the app and its updater count them as older than 0.8.0, so it never offers one of them as an update.
>
> **New in 0.14.0 (real hardware, digital twins and new physics):** a real board, PLC or robot runs in the loop with the simulation, and a measurement is laid over its result and calibrates it. The strength analysis gains creep, topology optimisation, random vibration and cracks, a part can be a laminate, and a world holds a flow box, sand that keeps its tracks and sound. The physics step adapts to each body, and the 3D views draw on a thread of their own. On the API: GPU batches of thousands of runs, world FMUs (FMI 2.0 and 3.0), technical drawings without the app, and Windows on ARM.
>
> **New in 0.13.0 (performance, reliability and integration):** an assembly opens in its own environment, with a mate panel, shaft and hole fits, interference by the parts' real meshes, and its mates become the world's joints; a part's right-click goes to its circuit, PCB and code. A material editor fits measured stress–strain and S-N curves and keeps the material in the project; steel and aluminium follow their temperature tables. Cables heat, glow, smoke, melt and arc; fuses blow by their standards' curves, circuit breakers and a residual-current device trip, and the magnetic field of wires, coils and magnets is drawn live and in the render. The stress analysis refines its mesh by its error, takes pressure, elastic supports, symmetry, bolt preload and thermal stress. The headless API gives every method's schema, undo and dry runs, a record of each run, queries over results and geometry, and engineering documents as pictures. Details: [What's new](docs/en/guide/11-whats-new.md).
>
> **New in 0.12.0 (physics depth and a project-centred interface):** an energy ledger across the solvers, so liquids, heat and contacts see each other right; pumps, valves, fans, heaters and Peltier modules that draw from the circuit and act in the world. A project is a folder and the explorer the one way round it; a robot and an analysis are documents of their own, and parts stay live-linked to their models. Each template's cover is drawn in 3D from the template itself, rows show details on a moment's rest, the schematic reads as a technical drawing, and Part, Assembly and World share one navigation and view cube. The render shows the force flow through the joints, contacts and impacts, fields inside the parts, and draws with ambient occlusion, refraction and see-through layers; a part's strength analysis gives its frequency response and transient load. Cloth, paper and open water with waves; parts in their own two-way 3D air; magnets, solenoids and radiation between parts. Details: [What's new](docs/en/guide/11-whats-new.md).

> **New in 0.11.0 (project structure and interface):** a project's whole robot goes into a world linked to its project and is brought up to date when the project changes, keeping where it stands, its cables to the world and the values changed on it; several robots run their own code in one world; File → Project map shows what uses what. The interface asks less: notifications with Undo instead of questions, menus searched by typing (Shift+A adds), one order for every right-click menu, number labels dragged to change values, short choices side by side, several objects edited at once, Analysis and Beginner workspaces, the track brush and scattered obstacles. Through the API a circuit is built, a sketch compiled, a design optimised and a real recording compared; mistyped fields and impossible sensors are refused with the reason.
>
> **New in 0.10.0 (AI and headless):** an agent runs an experiment and its report without the app (`experiment.run`, a recorded run, its replay as a video and one HTML page with the verdict, `junit.xml`); snapshots brought back to the bit and events pushed while steps run; everything a render computed through the API; image datasets for COCO and YOLO, point clouds as PCD and ROS `PointCloud2`; open benchmarks checked against theory on every CI run; new MCP tools for AI assistants. Details: [What's new](docs/en/guide/11-whats-new.md).
>
> **New in 0.9.0 (accuracy and visibility):** one fault model (every failure in Events, on its object, in Problems and in the API with its area); every number box checked as it is typed; the event list sorted and searchable; PLC and HMI checked before they run; undo in the sub-editors; pins, result slots, streamlines, one colour scale and MP4 in the render; the unit asked at mesh import; an MCP server for AI assistants. Details: [11. What's new](docs/en/guide/11-whats-new.md).
>
> **New in 0.8.1 (urgent fixes):** a PLC in STOP drives no output; machine faults reach the API and batch runs; the automation API locked down (a token by default, files kept to a workspace, bounded requests); the World's undo restores the whole document; backups per project and settings written whole; Enter never presses "Delete"; signed releases; Linux in CI.
>
> **New in 0.8.0 (early access):** flexible bodies (beams, plates, rods, thin tubes, curved bodies, wings), steam that rises, turns to mist, condenses and drips, liquids with their own temperature, wings on a real lifting line; the Raspberry Pi Pico and Pico W, the STM32 Blue Pill and Nucleo; BLE, Bluetooth Classic and the HC-05 on the ESP32; ambient sensors that read the world; fatigue and natural frequencies; comparisons with MuJoCo, PyBullet, ngspice, KiCad and AVL; a quick setup at the first start. Details: [11. What's new](docs/en/guide/11-whats-new.md).
>
> **New in 1.7.0 (a big release):** an English interface with language packs and 16 themes; our own GPU renderer; a hardware-compatible ESP32 mode running real firmware on our own Xtensa core; gears, belts, bearings, lead screws, steppers and their drivers; a PLC with Structured Text and ladder diagrams, an HMI, Modbus TCP/RTU, OPC UA and pneumatics; URDF/xacro and ROS 2; AC analysis, SPICE models, FMU models and opening KiCad schematics; DFM/DFT, differential pairs and a costed BOM on the PCB; dimensioned sketches, STEP/IGES. Details: [11. What's new](docs/en/guide/11-whats-new.md).
>
> **New in 1.6.1:** tabs scroll, pin and list; a tab shows its file's own name.
>
> **New in 1.6.0:** breakpoints, steps and variables in Arduino code. When the board stops on a line, the circuit and the world stop at that instant too.
>
> **New in 1.5.1:** the Arduino compiler comes with the installer (Uno / Nano code builds right away), and the *first robot* guide gets your first robot running in 5–10 minutes.
>
> **New in 1.5.0:** The rail in three groups (electronics, mechanics, test). The Part page holds several parts per file, and *Send to assembly* makes each one a body of its own. The Assembly is the robot itself: projects come in with or without their PCB, several projects share one Montaj, and it is saved with its project and follows its circuit, PCB and code. Robot examples are built as real vehicles. Arduino libraries on the ESP32, PCBs of up to 32 layers. **1.4.2:** the code page is a code editor. Details: [11. What's new](docs/en/guide/11-whats-new.md), [CHANGELOG.md](CHANGELOG.md).

## What's inside

The editors are icons in the title bar (circuit, PCB, code, part, assembly, world, then the library and the help), each with its state on it; the project explorer on the left shows the open document's folder: its projects, parts and worlds, their state and where each is used.

| Stage | Shortcut | What you do |
| --- | --- | --- |
| **Circuit** | Ctrl+1 | Schematic capture with 256 real parts, live analog simulation, 4-channel oscilloscope, multimeter, bench supply, tolerances, Monte Carlo, fault diagnosis, ERC; BOM/KiCad/SPICE/PNG/SVG export. |
| **PCB** | Ctrl+2 | Boards of 2 to 32 copper layers, copper zones, interactive router that walks around obstacles, auto-placement and auto-routing, DRC, Gerber RS-274X X2 + Excellon + BOM + CPL, KiCad 8 project export, footprint editor, 3D board view. |
| **Code** | Ctrl+3 | Write, build (F7) and run (F5) firmware: Arduino Uno/Nano via `arduino-cli` on a cycle-counted ATmega328P emulator (timers/PWM, USART, ADC, EEPROM, watchdog, TWI with SSD1306/LCD/MPU-6050 models); ESP32 sketches compiled natively with MSVC against an Arduino-level HAL (GPIO, ADC, LEDC, DAC, timers, FreeRTOS, Wire, Servo, simulated Wi-Fi, BLE subset, Bluepad32). Source-level debugging of Uno/Nano code (breakpoints, steps, variables from the build's DWARF) on one clock with the circuit and the world. |
| **Part** | Ctrl+4 | 3D modeller, several parts per file: primitives, edit mode (vertex/edge/face, extrude, inset, knife, loop cut, bevel, solidify, subdivide, …), slicing into two closed pieces, CSG union/difference/intersection, mirror/array, parametric robot parts, materials and mass, STL/OBJ/PLY import/export; *send to assembly* makes each part a body of its own. A strength analysis on the part's own mesh: static (with large displacements), frequency response, transient, random vibration, buckling, plastic, creep, topology optimisation and cracks; a part can be a laminate (classical lamination theory, first ply failure). |
| **Assembly** | Ctrl+5 | Parts put together: the boards and parts of one or more projects (with or without their PCB) and the bodies modelled on the Part page, joined. Saved with the project and brought up to date with its circuit, PCB and code when opened; rover projects are built on their chassis with the wheels on the motor shafts. Record and run fault experiments. |
| **World** | Ctrl+6 | Place your boards, catalogue parts, mechanical bodies and imported meshes in a physics world; wire them with real cables (AWG, standard jumper lengths, resistance and voltage drop, rope physics that pulls plugs out when too short, burn-out), join them (fixed, servo horn/motor shaft, hinge, slider) and run everything in lock-step: circuit, firmware, radio and rigid-body physics. Pressure vessels, water rockets and solid motors share one gas physics: Noble–Abel real gas for hot products, isentropic nozzle flow with Schmucker separation, ignition through the real chain (bridgewire, pyrogen, grain surface soak by convection and radiation, flame spread from the head end; a weak igniter fails), erosive burning, wall and throat heating (Dittus–Boelter, Bartz) shown in the thermal camera, launch switches on a countdown and parachutes at apogee — the **solid rocket** template climbs to ~1 km and comes down under its canopy. Ultrasonic sensors ray-cast the scene; BLE/Wi-Fi/Bluetooth gamepads and IR remotes are simulated; a PC + USB cable powers a board and opens its serial port. **Record and render** (● Record, Ctrl+R; Simulation › Render, Ctrl+F5): the recorded stretch is recomputed off-screen at full accuracy — every pose, force and signal, FEM stress of every part at video frame rate, 3D lattice-Boltzmann flow around the whole assembly and heating — and replayed like a video in the same 3D scene with a timeline, slow motion, per-part stress colours, force arrows, a flow slice and graphs that jump to the clicked second. A steady flow box (CFD) in the Environment tab, soil that sinks, slips and keeps its tracks, sound from motors and impacts. Real hardware in the loop: a real board over its serial line, a real PLC over Modbus TCP, a real robot's live shadow, a measurement laid over the result and calibrating it. |

Plus **Home** (Ctrl+0), **Library** (Ctrl+7: browse parts, make custom `.rwpart` parts, import KiCad symbols/footprints) and **Settings** (Ctrl+,). Window features: document tabs, split view (Ctrl+\\), detach a page into its own window, focus mode, full screen (F11), command palette (Ctrl+K), autosave backups.

**Physics since 1.7.0.** Bodies can be flexible: beams, plates that bend both ways, rods and tubes whose thin walls ovalise and buckle, curved arches and panels, and wings that bend under their own lift. Their stress, yield and permanent set are checked as they run; they grow with heat, carry thermal stress, buckle at Euler's load, and a bimetal strip curls as Timoshenko says ([Flexible bodies](docs/en/physics/08-flexible-bodies.md)). Liquids hold their heat: they take it from the parts they wet, thin and swell as they warm, evaporate as measured pools do and boil where the air's pressure says. Their vapour rises as steam that shows as mist and condenses and drips from a cold lid ([Liquids](docs/en/physics/07-liquids.md)). Wings have a real lifting line ([Aerodynamics](docs/en/physics/04-aerodynamics.md)); moving metal bodies shadow radios where they are. The [World](docs/en/guide/07-world.md) chapter shows how to use each.

## Screenshots

| | |
| --- | --- |
| ![Circuit editor and live simulation](docs/images/en/schematic.png) | ![PCB editor](docs/images/en/pcb.png) |
| **Circuit:** schematic editor and live simulation | **PCB:** layers, tracks, DRC |
| ![3D modeller](docs/images/en/modeler.png) | ![World: two-axis servo arm](docs/images/en/world-servo-arm.png) |
| **Part:** the 3D modeller | **World:** a two-axis servo arm driven by an Arduino |
| ![Part: slicing, bevel and thickness](docs/images/en/modeler-cut.png) | ![Part: loop cuts](docs/images/en/modeler-cut-edit.png) |
| **Part:** a sliced and turned tube, a bevelled block, a tray given thickness | **Part:** loop cuts in edit mode |
| ![World: remote-controlled car](docs/images/en/world-ps5-car.png) | ![World: ultrasonic sensor](docs/images/en/world-sonar.png) |
| **World:** a car on an ESP32 driven with a PS5 pad | **World:** an ultrasonic sensor measures by ray tracing |
| ![World: PS5-controlled plane on the runway](docs/images/en/world-ps5-plane.png) | ![World: the plane taking off, chase camera](docs/images/en/world-ps5-plane-flight.png) |
| **World:** a PS5-controlled plane: balsa cabin, wing with ailerons, tricycle gear | **World:** take-off from the runway, chase camera |
| ![World: enclosed rover, x-ray view](docs/images/en/world-enclosed-rover.png) | ![World: traffic light and pedestrian button](docs/images/en/world-traffic-light.png) |
| **World:** electronics in a closed box; the cables leave through a hole in the back wall (x-ray) | **World:** an ESP32 traffic light, green for the pedestrian |
| ![World: pendulum](docs/images/en/world-pendulum.png) | ![World: solid rocket on the pad](docs/images/en/world-rocket-pad.png) |
| **World:** a pendulum; its period within 0.1 % of theory | **World:** a solid-fuel rocket with radial fins |
| ![World: a glass of water pouring](docs/images/en/world-glass-pour.png) | ![World: cables and their measurements](docs/images/en/world-cables.png) |
| **Render (precise):** a servo tips a glass of water; 40 000 particles pour into the bowl with water's real density, viscosity and surface tension | **World:** each cable's length, distance between its ends, current and voltage drop |
| ![World: steam under a cold lid](docs/images/en/world-vapour.png) | ![World: flexible bodies](docs/images/en/world-flex-bodies.png) |
| **World:** water boiled by a hot stone; the steam turns to mist under a cold lid, condenses and drips back | **World:** a steel ruler, a twisting plate, an arch and a bimetal strip bend as beams and plates |

## Validation: how far from theory?

Every solver is checked against problems with a known answer: analytic solutions, published benchmarks and datasheet values. Each row is an automated test that runs on every build and fails it when the deviation exceeds the tolerance.

| Area | Measurement | Theory / reference | Simulation | Deviation | Tolerance |
| --- | --- | --- | --- | --- | --- |
| Mechanics | <!--d:mech.hinge-pendulum-->Hinged pendulum period | 0.89769 s | 0.89767 s | −0.003 % | ±0.5 % |
| Mechanics | <!--d:mech.terminal-->Terminal velocity of a sphere in air | 8.5568 m/s | 8.5567 m/s | ≈0 % | ±0.5 % |
| Flexible bodies | <!--d:flex.ruler-sag-->Steel ruler, tip sag under its own weight (q·L⁴/(8·E·I)) | 4.678 mm | 4.659 mm | −0.4 % | ±3 % |
| Flexible bodies | <!--d:flex.plate-f1-->Cantilever square plate, first frequency (Leissa) | 42.31 Hz | 42.35 Hz | +0.09 % | ±3 % |
| Flexible bodies | <!--d:flex.bar-held-->Steel bar held at both ends, +50 K: thermal stress (−E(T)·α·ΔT) | −119.97 MPa | −119.95 MPa | +0.01 % | ±1 % |
| Flexible bodies | <!--d:flex.bimetal-->Bimetal strip's curl, +49.7 K (Timoshenko) | 6.933 mm | 6.937 mm | +0.05 % | ±3 % |
| FEM | <!--d:fem.cantilever-tip-->Cantilever tip deflection (Timoshenko) | 0.20156 mm | 0.19993 mm | −0.81 % | −3 / +2 % |
| FEM | <!--d:fem.adaptive-kt#3-->Plate with a hole, Kt, the mesh refined by its error estimate | 3.133 | 3.162 | +0.9 % | ±3 % |
| Heat | <!--d:heat.plate-->Energy balance of a heated plate | 18.797 K | 18.798 K | +0.004 % | ±2 % |
| Aerodynamics | <!--d:aero.glauert-cl#1-->Wing C_L (AR 6, 4°), Glauert's lifting-line solution | 0.3170 | 0.3157 | −0.4 % | ±1 % |
| Flow (CFD) | <!--d:cfd.st1-cd-->Cylinder Cd, Schäfer–Turek 2D-1 (Re 20) | 5.5795 | 5.624 | +0.8 % | ±2 % |
| Flow (CFD) | <!--d:cfd.st2-st-->Cylinder Strouhal, Schäfer–Turek 2D-2 (Re 100) | 0.300 | 0.2999 | −0.05 % | ±5 % |
| Flow (CFD) | <!--d:cfd.sphere100-->Sphere Cd (Re 100, Schiller–Naumann) | 1.092 | 1.176 | +7.7 % | −8 / +10 % |
| Flow (CFD) | <!--d:cfd.cube-->Cube Cd, Re 10⁵ (real Re, LES) | ≈1.05 (Hoerner) | 0.883 | −15.9 % | −22 / +15 % |
| Liquids | <!--d:liq.wall-force-->Force of 6 cm of still water on a side wall | 1.0576 N | 1.0846 N | +2.6 % | ±5 % |
| Liquids | <!--d:liq.dam-break#1-->Dam-break front (Martin & Moyce 1952), T = 2.98 | 3.67 | 3.72 | +7.4 % | ±12 % |
| Liquids | <!--d:liq.evaporation#3-->Evaporation off 1 m² of 80 °C water (Shah 2012, measured pools) | 11.16 kg/h | 11.09 kg/h | −0.6 % | ±15 % |
| Liquids | <!--d:liq.boiling-point#1-->Water's boiling point at 2000 m (steam tables) | 93.4 °C | 93.36 °C | −0.04 °C | ±0.3 °C |
| Liquids | <!--d:vap.mist-->Steam over a 95 °C glass: densest mist (mixing line's peak) | 10.1 g/m³ | 9.9 g/m³ | −2 % | ±15 % |
| Gas | <!--d:gas.blowdown-->Air tank blow-down, 0.5 s (adiabatic) | 4.671 bar | 4.709 bar | +0.8 % | −2 / +3 % |
| Electrical | <!--d:el.no-load-->A TT motor's no-load speed and current at 6 V (datasheet) | 200 rpm / 0.15 A | 200 rpm / 0.15 A | 0 / 0 % | ±2 / ±10 % |

All 184 measurements in eight areas, grid convergence and a before/after comparison: **[12. Validation](docs/en/guide/12-validation.md)**.


## Download and install

1. Download the one installer, `RobotWinStudio-Setup-<version>.exe` (about half a megabyte), from [Releases](https://github.com/Kinin-Code-Offical/robotwin-studio/releases/latest). It downloads the components you choose from the [setup packs](https://github.com/Kinin-Code-Offical/robotwin-studio/releases/tag/packs) (every version's `RobotWinStudio-<version>-app.rwpack`, `-dotnet.rwpack`, `-arduino.rwpack`, `-occt.rwpack`; put them next to the installer to install offline) and checks each with SHA-256. Each release also has: `RobotWinStudio-<version>-win-x64-portable.zip` (no installation: unzip and run), `RobotWin-Headless-<version>-win-x64.zip` and `RobotWin-Headless-<version>-linux-x64.tar.gz` (the windowless simulator and automation API; the graphical app is Windows-only), `SHA256SUMS.txt` with its signature, and GitHub's own *Source code* archives.
2. Run it. On the first page choose the **language** (the wizard's and the app's) and the **kind of installation**: **Full** (recommended: the app, its own .NET 10, the Arduino compiler and STEP / IGES support; everything works offline right away), **Lite** (the app alone on the PC's .NET 10 Desktop Runtime, adding its own copy only when there is none) or **Custom** (choose the components).
3. Then choose **how**: for this user (default, `%LOCALAPPDATA%\Programs\RobotWin Studio`), for all users (`Program Files`, administrator) or **portable** (a folder only: no shortcuts, registry or file types). Components can be added or removed later with **Settings → Updates → Change components…** or Windows *Apps → Modify*. Command line: `/S` (silent; updates an existing installation with its kind and components), `/PASSIVE`, `/TYPE=full|lite`, `/COMPONENTS=app,arduino,occt`, `/LANG=en|tr`, `/ALLUSERS`, `/PORTABLE`, `/D=<dir>`, `/SOURCE=<folder or URL>`, `/NODESKTOP`, `/NOTYPES`, `/LAUNCH`. Uninstall from Windows *Apps* or `Uninstall.exe`.

Optional compilers for your own firmware (bundled examples ship precompiled): `winget install ArduinoSA.CLI` then `arduino-cli core install arduino:avr` for AVR; Visual Studio 2022 / Build Tools with the **Desktop development with C++** workload for ESP32. Paths can be overridden in **Settings → Compilers** (*Ayarlar → Derleyiciler*).

## Quick start: your first world in 5 steps

1. **New project** (Ctrl+N) with the empty template, then **New world** on the project explorer's **+** (Ctrl+Shift+N): an empty 4 × 3 m workshop opens.
2. In the **Parts** tab add **4×AA Battery 6 V** and **TT Gear Motor 1:48**; select the motor and switch on **Physics → Fixed (anchored to the ground/table)** in the **Properties** panel.
3. From the **Mechanical** tab add a **Wheel**; with the wheel selected, take the **Attach** tool (B), click the motor and choose **"… · fix to Motor shaft where it is (rotates with it)"**.
4. With the **Draw cable** tool (K) connect the battery's `+` to one motor pin and `−` to the other.
5. **Run the world** (F5): the motor spins the wheel, you hear it, and the **Cables and measurements** tab shows the cable current. Shift+F5 stops and rewinds.

Or pick a template on the Home page (e.g. *Two-axis servo arm with Arduino*): it becomes a new project; press F5. The step-by-step version: [7. World](docs/en/guide/07-world.md).

## Keyboard shortcuts

Ctrl+N new project · Ctrl+Shift+N add a world to the project · Ctrl+O open · Ctrl+S save · Ctrl+Shift+S save as · Ctrl+Z/Ctrl+Y undo/redo · Ctrl+K command palette · Ctrl+0…7 pages · Ctrl+, settings · Ctrl+B project explorer · Ctrl+\\ split view · Ctrl+Tab/Ctrl+Shift+Tab/Ctrl+W tabs · F5/Shift+F5 run-pause/stop · F7 build · F10 menu bar · F11 full screen. Page-specific keys: [docs/kullanim/09-kisayollar.md](docs/kullanim/09-kisayollar.md).

## File types

All are versioned ZIP containers with a `manifest.json`: `.rwproj` (project/board: schematic, PCB, assembly, firmware sources and builds), `.rwworld` (world, with embedded boards), `.rwpart` (custom part), `.rwlib` (part collection), `.rwsim` (simulation recording), `.rwmodel` (modeller document), `.rwfp` (footprint).

## Build from source

Requirements: Windows 10/11 x64, .NET 10 SDK (pinned by `global.json`), Git.

```powershell
git clone https://github.com/Kinin-Code-Offical/robotwin-studio.git
cd robotwin-studio
dotnet build RobotWinStudio.sln -c Debug
builds\RobotWin.Studio\Debug\net10.0-windows\RobotWinStudio.exe
```

Installer (needs Visual Studio C++ tools): `powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 -Version 0.14.4` → `builds\installer\release\RobotWinStudio-Setup-0.14.4.exe` and the components it downloads (`*.rwpack`), proven by installing them all into a portable folder. Pushing a `v*` tag runs `.github/workflows/release.yml`, which builds every release file on the system it is for (the installer and its components, the portable zip, the Windows and Linux headless packages, the source archives), checks that the portable app starts on its own .NET and that the headless simulators run, and attaches them with `SHA256SUMS.txt` to the GitHub release. See [docs/BUILD_RELEASE.md](docs/BUILD_RELEASE.md).

## Tests

`dotnet test RobotWinStudio.sln` runs the xUnit suite in `CoreSim/tests`. `RobotWinStudio.exe --selftest --selftest-out selftest.txt` builds, simulates, auto-places, auto-routes and DRC-checks every example project and must end with `SELFTEST PASS`. `--snapshot` renders any page to PNG for visual checks. See [docs/TESTING.md](docs/TESTING.md).

**How far to trust it.**
- **Checked against analytic results:** cantilever deflection and stress, the plate-with-hole stress concentration (Kt ≈ 3), torsion, inertia relief, Poiseuille flow, cylinder shedding (Strouhal), sphere drag (Schiller–Naumann), heat conduction, the BMP280 datasheet example, and the motor's datasheet no-load current and speed against the physics shaft's turns.
- **For your own part:** the mesh and the supports matter more than any table. Two tools address this. The *mesh convergence check* re-solves the worst instant on a finer mesh and reports the change. The *.inp export* writes the same case (mesh, material, supports, loads at that instant) for CalculiX, ANSYS or Abaqus, so you can compare against an independent solver.
- **Part spread:** datasheet values are typical. Clone servos and motors differ by 30–40 % in current. Readings show this uncertainty, and the render's uncertainty band draws the range real parts may fall in. Bench-check before sizing a supply.
- **ESP32 behaves like the real chip:** SPI talks to the device that is really wired, and wiring or mode mistakes give wrong data as on the bench. The ESP-IDF task watchdog fires and reboots the chip.

## Command line

`RobotWinStudio.exe <file>` opens a file; `--selftest [--selftest-out f]`; `--snapshot out.png --page home|schematic|pcb|code|model|assembly|world|library|settings [--example id] [--simulate s] [--fault name] [--size WxH] [--wait s] [--nav-expanded]`; `--gallery <dir>`; `--export-logo <dir>`; `--register-file-types` / `--unregister-file-types`.

## Project layout

`Studio/RobotWin.Studio` (WPF app) → `CoreSim/src/RobotTwin.CoreSim` (simulation core) with `CoreSim/native/esp32hal` (ESP32 HAL sources) and `CoreSim/tests` (xUnit). `Installer/` + `tools/build-installer.ps1` produce the setup. `FirmwareEngine/` and `NativeEngine/` are legacy C++ engines from the 1.x design and are not used by the app. See [docs/PROJECT_STRUCTURE.md](docs/PROJECT_STRUCTURE.md) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Roadmap

**[The roadmap page](https://kinin-code-offical.github.io/robotwin-studio/yol-haritasi/)** (in Turkish) lists every item phase by phase and ticks it when it is done; the [0.8.0 review](docs/gelistirici/INCELEME_0.8.0.md) holds the evidence behind the open ones. RobotWin Studio is in early access (0.x) and comes out phase by phase; every change goes to `main` and the [CHANGELOG](CHANGELOG.md)'s *Unreleased* section first.

- **0.8.1, urgent fixes:** a PLC in STOP drives no output; machine faults reach the API's events and the exit codes; the API server survives a bad request and is locked down by default; the World's undo restores the whole document; backups keyed by project and settings written atomically; destructive prompts default to Cancel; a sketch never runs outside its sandbox unasked; the update's signature is checked; the logo in light themes; a Linux CI job.
- **0.9, accuracy and visibility:** released (1 December): every fault visible in the app and as a failure event in the API, every number checked as it is typed, the guide's labels matching the app's.
- **0.10, AI and headless:** released (1 December): an agent sees the whole simulation and gets machine-readable results; it runs the paper-drop experiment and its video report without the app (snapshots, headless rendering, datasets, benchmarks, an MCP server).
- **0.11, project structure and interface:** released (2 December): robots linked to their projects in a world, a project map, component cards, notifications with undo, searched menus, the track brush; what was left moved to 0.12.
- **0.12, physics depth and validation:** released (4 December): an energy ledger across the solvers, pumps, valves and heaters acting in the world, projects as folders, robots and analyses as documents, template covers, the force flow and frequency response.
- **0.13, performance, reliability and integration:** released (6 December): the assembly in its own environment, a material editor, wires that heat and fuses that blow, the magnetic field, a reliable and queryable headless API; what was left moved to 0.14.
- **0.14, real hardware, digital twins and new physics:** released (7 December): a real board, PLC or robot in the loop, a recording laid over the simulation and calibrating it; creep, topology, random vibration, cracks and laminates in the strength analysis; a flow box, sand and sound in the world; adaptive physics steps; what was left moved to 0.15.
- **0.15.x, general physics and a hybrid engine:** mechanisms work from general physical rules without code written for each (hand-drawn gears, a physical rope over a pulley, magnets by their poles, induction between separate coils), accuracy measured against independent benchmarks; learned models speed up costly computations invisibly, classical solvers give the results.
- **0.16, sharing and physics extensions:** a run and its report shared as one link, replayed in a browser without the app, commented on; the physics and performance extensions left from 0.14.
- **0.17, RP2040 chip emulator:** Pico and Pico W firmware run instruction by instruction: the Cortex-M0+ core, both cores, PIO, DMA, USB and the Pico W radio, checked against a real board.
- **0.18, STM32 chip emulator:** Blue Pill and Nucleo-F401RE on Cortex-M3 and M4F, STM32duino and HAL builds unchanged, timers, ADC and DMA cycle-accurate.
- **0.19, industrial buses:** CAN and CANopen (CiA 402 drives), EtherNet/IP, PROFINET and EtherCAT; BLE gamepads; a block cache that speeds up the emulators.
- **0.20, physics and manufacturing:** large-deformation and plastic FEM, immiscible liquids and bubbles, soil and sand, motor and impact sounds, warping FDM prints, GPS/IMU fusion and SLAM.
- **0.21, CAD, PCB and platform:** B-rep parametric CAD, drawings and tolerance stacks, signal integrity, push-and-shove routing and board heat, a Linux desktop.

## License

MIT. See [LICENSE](LICENSE). Documentation: [kinin-code-offical.github.io/robotwin-studio](https://kinin-code-offical.github.io/robotwin-studio/en/) · Contributions: [CONTRIBUTING.md](CONTRIBUTING.md) · Security: [SECURITY.md](SECURITY.md) · Accessibility: [ACCESSIBILITY.md](docs/ACCESSIBILITY.md) · Changes: [CHANGELOG.md](CHANGELOG.md).

---

# Türkçe

[English](#robotwin-studio) · **Türkçe**

**Erken erişim (0.x).** RobotWin Studio bugün kullanılabilir, bitirilmesi ve sınanması sürüyor. Karşılaştığınız sorunları [Issues](https://github.com/Kinin-Code-Offical/robotwin-studio/issues) bölümüne yazın.

> ### Belgeler: [kinin-code-offical.github.io/robotwin-studio](https://kinin-code-offical.github.io/robotwin-studio/)
> [Kullanım kılavuzu](https://kinin-code-offical.github.io/robotwin-studio/kullanim/) · [İlk projeniz 5–10 dakikada](https://kinin-code-offical.github.io/robotwin-studio/kullanim/01-baslarken.html) · [Fizik ve matematik](https://kinin-code-offical.github.io/robotwin-studio/fizik/) · [Teoriyle ve başka araçlarla doğrulama](https://kinin-code-offical.github.io/robotwin-studio/kullanim/12-dogrulama.html) · [Yol haritası](https://kinin-code-offical.github.io/robotwin-studio/yol-haritasi/) · [Geliştirici belgeleri: API, SDK, derleme](https://kinin-code-offical.github.io/robotwin-studio/gelistirici/) · [English guide](https://kinin-code-offical.github.io/robotwin-studio/en/guide/)
>
> Kılavuzun kaynakları: [docs/kullanim](docs/kullanim/README.md). Uygulama içinde: *Yardım → Çevrimiçi belgeler*.

**RobotWin Studio** (erken erişim), bir Windows mühendislik ortamıdır: devre çizin, PCB'sini çıkarın, kodunu yazın, parça modelleyin, parçaları montajda bir araya getirin ve bunların herhangi birini gerçek fizikli bir dünyada deneyin; tek bir parçanın dayanımından 3B yazıcıya, tanktaki sudan iplere asılı bir deney düzeneğine kadar. Hiçbir belge zorunlu bir adım değildir. Arduino (ATmega328P) kodu gerçek derlenmiş HEX olarak emüle edilir, ESP32 kodu devreyle eş zamanlı (co-simulation) çalışır; motorlar, servolar, sensörler, kablolar ve parçalar birbirini gerçekten etkiler.

> **Erken erişim.** RobotWin Studio erken erişimde: 0.8.0'dan başlayarak sürümleri 0.x olarak numaralanır. 1.0–1.7 olarak yayımlanan sürümler bundan öncedir; uygulama ve güncelleyicisi onları 0.8.0'dan eski sayar, hiçbirini güncelleme olarak önermez.
>
> **0.14.0'da yeni (gerçek donanım, dijital ikiz ve yeni fizik):** gerçek bir kart, PLC ya da robot simülasyonla aynı döngüde çalışır; ölçüm sonucun üstüne çizilir ve onu kalibre eder. Dayanım analizine sünme, topoloji optimizasyonu, rastgele titreşim ve çatlak gelir; parça laminat olabilir; dünyada akış kutusu, izini tutan kum ve ses var. Fizik adımı her gövdeye uyar, 3B görünümler kendi iş parçacığında çizer. API'de binlerce koşu GPU'da tek seferde, dünya FMU'su (FMI 2.0 ve 3.0), uygulamasız teknik resim ve Windows on ARM.
>
> **0.13.0'da yeni (performans, güvenilirlik ve bütünleşme):** montaj kendi ortamında açılır: eşleme paneli, mil ve delik geçmesi, parçaların gerçek ağlarıyla çakışma; eşlemeleri dünyada eklem olur; parçanın sağ tıkı devresine, PCB'sine ve koduna götürür. Malzeme editörü ölçülmüş gerilme–şekil değiştirme ve S-N eğrilerini uydurur, malzemeyi projede saklar; çelik ve alüminyum sıcaklık tablolarını izler. Kablolar ısınır, kızarır, dumanlanır, erir ve ark atar; sigortalar standartlarının eğrileriyle atar, otomatik sigorta ve kaçak akım rölesi açar; tellerin, bobinlerin ve mıknatısların manyetik alanı canlı ve render'da çizilir. Gerilme analizi ağını hatasına göre inceltir; basınç, esnek destek, simetri, cıvata ön yükü ve ısıl gerilme alır. Başsız API her metodun şemasını, geri alma ve deneme kipini, her koşunun kaydını, sonuç ve geometri sorgularını, mühendislik belgelerini resim olarak verir. Ayrıntılar: [Yenilikler](docs/kullanim/11-yenilikler.md).
>
> **0.12.0'da yeni (fizik derinliği ve proje merkezli arayüz):** çözücüler arasında bir enerji defteri; sıvı, ısı ve temas birbirini doğru görür; devreden çekip dünyada iş gören pompalar, valfler, fanlar, ısıtıcılar ve Peltier modülleri. Proje bir klasördür, gezgin tek gezinmedir; robot ve analiz kendi belgeleridir, parçalar modellerine canlı bağlıdır. Her şablonun kapağı şablonun kendisinden 3B çizilir, satırlar bekleyince ayrıntı gösterir, şema teknik çizim gibi okunur, Parça, Montaj ve Dünya tek gezinme ve görünüm küpüyle gezilir. Render yükün eklemlerden geçişini, temasları ve darbeleri, parçaların içindeki alanları gösterir; ortam engellemesi, kırılma ve saydam katmanlarla çizer; parçanın dayanım analizi frekans yanıtını ve geçici yükü verir. Kumaş, kâğıt ve dalgalı açık su; kendi iki yönlü 3B havasında uçan parçalar; mıknatıs, solenoid ve parçalar arası ışınım. Ayrıntılar: [Yenilikler](docs/kullanim/11-yenilikler.md).

> **0.11.0'da yeni (proje yapısı ve arayüz):** bir projenin bütün robotu dünyaya projesine bağlı konur, proje değişince yerini, dünyaya kabloları ve üzerinde değiştirilen değerleri koruyarak güncellenir; birden çok robot bir dünyada kendi koduyla koşar; Dosya → Proje haritası neyin neyi kullandığını gösterir. Arayüz daha az sorar: sorular yerine Geri al'lı bildirimler, yazarak aranan menüler (Shift+A ekler), bütün sağ tık menülerinde tek düzen, etiketi sürüklenen sayı alanları, yan yana kısa seçenekler, çoklu düzenleme, Analiz ve Yeni başlayan çalışma alanları, pist fırçası ve engel serpme. API'den devre kurulur, çizim derlenir, tasarım optimize edilir ve gerçek bir kayıt karşılaştırılır; yanlış yazılmış alanlar ve olamayacak sensörler nedeniyle reddedilir.
>
> **0.10.0'da yeni (AI ve başsız):** bir ajan uygulama açılmadan deney ve raporunu yapar (`experiment.run`, kaydedilen koşu, oynatmanın videosu ve kararıyla tek HTML sayfası, `junit.xml`); anlık görüntüler bit bit geri gelir, olaylar adımlar sürerken itilir; render'ın hesapladığı her şey API'den; COCO ve YOLO için görüntü veri setleri, PCD ve ROS `PointCloud2` olarak nokta bulutları; her CI koşusunda teoriyle karşılaştırılan açık kıyaslama dünyaları; AI asistanları için yeni MCP araçları. Ayrıntılar: [Yenilikler](docs/kullanim/11-yenilikler.md).
>
> **0.9.0'da yeni (doğruluk ve görünürlük):** tek arıza modeli (her arıza Olaylar'da, nesnesinde, Sorunlar'da ve API'de alanıyla); her sayı kutusu yazılırken denetlenir; olay listesi düzenli ve aranabilir; PLC ve HMI çalışmadan denetlenir; alt düzenleyicilerde geri alma; render'da iğneler, sonuç yuvaları, akım çizgileri, ortak renk ölçeği ve MP4; model içe aktarırken birim sorulur; AI asistanları için MCP sunucusu. Ayrıntılar: [11. Yenilikler](docs/kullanim/11-yenilikler.md).
>
> **0.8.1'de yeni (acil düzeltmeler):** STOP'taki PLC hiçbir çıkışı sürmez; makine arızaları API'ye ve toplu koşulara ulaşır; otomasyon API'si kilitli (varsayılan belirteç, çalışma klasörü, sınırlı istekler); Dünya'da geri alma bütün belgeyi geri yükler; yedekler proje başına, ayarlar bütün yazılır; Enter hiçbir zaman "Sil"e basmaz; imzalı sürümler; CI'da Linux.
>
> **0.8.0'da yeni (erken erişim):** esnek gövdeler (kiriş, plaka, çubuk, ince boru, eğri gövde, kanat); yükselip sise dönen, yoğuşup damlayan buhar; kendi sıcaklığı olan sıvılar; gerçek taşıyıcı çizgiyle kanatlar; Raspberry Pi Pico ve Pico W, STM32 Blue Pill ve Nucleo; ESP32'de BLE, Bluetooth Classic ve HC-05; dünyayı okuyan ortam sensörleri; yorulma ve doğal frekanslar; MuJoCo, PyBullet, ngspice, KiCad ve AVL ile karşılaştırma; ilk açılışta hızlı kurulum. Ayrıntılar: [11. Yenilikler](docs/kullanim/11-yenilikler.md).
>
> **1.7.0'da yeni (büyük sürüm):** İngilizce arayüz ve dil paketleri, 16 tema; kendi GPU çizicimiz; ESP32 için kendi Xtensa çekirdeğimizle gerçek firmware çalıştıran donanım uyumlu mod; dişli, kayış, rulman, vidalı mil, step motor ve sürücüleri; Yapısal Metin ve merdiven diyagramlı PLC, HMI, Modbus TCP/RTU, OPC UA, pnömatik; URDF/xacro ve ROS 2; AC analizi, SPICE modelleri, FMU modelleri, KiCad şemalarını açma; PCB'de DFM/DFT, diferansiyel çiftler, maliyetli malzeme listesi; ölçülendirilmiş eskizler, STEP/IGES. Ayrıntılar: [11. Yenilikler](docs/kullanim/11-yenilikler.md).
>
> **1.6.1'de yeni:** sekmeler kaydırılır, sabitlenir ve listelenir; sekme dosyanın kendi adını gösterir.
>
> **1.6.0'da yeni:** Arduino kodunda kesme noktası, adım ve değişkenler. Kart bir satırda durunca devre ve dünya da aynı anda durur.
>
> **1.5.1'de yeni:** Arduino derleyicisi kurulumla gelir (Uno / Nano kodu hemen derlenir) ve **İlk robotun** rehberi ilk robotunuzu 5–10 dakikada çalıştırır.
>
> **1.5.0'da yeni:** Sol çubuk üç grupta (Elektronik, Mekanik, Test). Parça sayfasında bir dosyada birden çok parça; **Montaja gönder** her parçayı ayrı gövde yapar. Montaj robotun kendisi: projeler PCB'li ya da PCB'siz gelir, birden çok proje bir arada durur, montaj projeyle kaydedilir ve devre, PCB, kod değişikliklerini izler. Robot örnekleri gerçek araç olarak kurulur. ESP32'de Arduino kütüphaneleri, 32 katmanlı PCB. **1.4.2:** kod sayfası bir kod editörü. Ayrıntılar: [11. Yenilikler](docs/kullanim/11-yenilikler.md), [CHANGELOG.md](CHANGELOG.md).

![Başlangıç sayfası](docs/images/home.png)

## İçindekiler

- [Ne yapabilirsiniz?](#ne-yapabilirsiniz)
- [Ekran görüntüleri](#ekran-görüntüleri)
- [Doğrulama: teoriden ne kadar sapıyor?](#doğrulama-teoriden-ne-kadar-sapıyor)
- [İndirme ve kurulum](#indirme-ve-kurulum)
- [Hızlı başlangıç: ilk dünyanız 5 adımda](#hızlı-başlangıç-ilk-dünyanız-5-adımda)
- [Aşama aşama özellikler](#aşama-aşama-özellikler)
- [Klavye kısayolları](#klavye-kısayolları)
- [Dosya türleri](#dosya-türleri)
- [Kaynaktan derleme](#kaynaktan-derleme)
- [Testler](#testler)
- [Komut satırı](#komut-satırı)
- [Proje yapısı](#proje-yapısı)
- [Yol haritası](#yol-haritası)
- [Lisans](#lisans)
- [English](#english)

## Ne yapabilirsiniz?

Editörler başlık çubuğunda simgelerdir (Devre, PCB, Kod, Parça, Montaj, Dünya, ardından Kütüphane ve Yardım), her birinin durumu üstünde; soldaki proje gezgini açık belgenin klasörünü gösterir: projelerini, parçalarını ve dünyalarını, durumlarını ve her birinin nerede kullanıldığını.

| Aşama | Kısayol | Ne yapılır |
| --- | --- | --- |
| **Devre** | Ctrl+1 | Şema çizin, 256 gerçek parçadan seçin, analog çözücüyle canlı simüle edin; osiloskop, multimetre, Monte Carlo, arıza tespiti. |
| **PCB** | Ctrl+2 | 2'den 32'ye kadar katmanlı kart, bakır alanlar, etkileşimli ve otomatik yol çizimi, DRC, Gerber/Excellon ve KiCad 8 dışa aktarımı. |
| **Kod** | Ctrl+3 | Arduino Uno/Nano (arduino-cli ile) ve ESP32 (MSVC ile) kodu yazın, derleyin, emüle karta yükleyip çalıştırın. Uno / Nano kodunda kesme noktası, adım ve değişkenler: kart durunca devre ve dünya da durur. |
| **Parça** | Ctrl+4 | 3D modelleyici, bir dosyada birden çok parça: temel şekiller, nokta/kenar/yüz düzenleme, ekstrüzyon, bıçak ve dilimleme, halka kesim, pah, kalınlık, CSG (birleşim/fark/kesişim), hazır robot parçaları, STL/OBJ/PLY. **Montaja gönder** her parçayı ayrı gövde yapar. |
| **Montaj** | Ctrl+5 | Parçaların bir araya geldiği yer: bir ya da birden çok projenin kartı ve parçaları (PCB'li ya da PCB'siz) ile Parça'da modellenen gövdeler bir arada, bağlantılarıyla. Projeyle birlikte kaydedilir, açılınca devre, PCB ve kod değişikliklerini alır; araç projeleri şasesi ve tekerlekleriyle kurulur. |
| **Dünya** | Ctrl+6 | Kartları, parçaları, gövdeleri ve modelleri gerçek fizikli bir dünyaya koyun; kablolayın, mekanik olarak bağlayın, çalıştırın. |

Ayrıca **Başlangıç** (Ctrl+0), **Kütüphane** (Ctrl+7) ve **Ayarlar** (Ctrl+,) sayfaları vardır. Arayüz İngilizce açılır; Türkçe ve başka diller Ayarlar → Genel → Dil ile seçilir.

## Ekran görüntüleri

| ![Arduino iki servolu kolu döndürüyor](docs/images/world-servo-arm-run.gif) | ![Servo bardağı deviriyor, su kâseye dökülüyor](docs/images/world-glass-pour-run.gif) | ![ESP32 uçuş kartı uçağı pistten kaldırıyor](docs/images/world-ps5-plane-flight-run.gif) |
| --- | --- | --- |
| Arduino Uno kodunu çalıştırıyor; iki servo kolu döndürüyor | Servo su dolu bardağı deviriyor; sıvı parçacık olarak dökülüyor | PS5 kumandası ve ESP32 uçuş kartı uçağı pistten kaldırıyor (takip kamerası) |

| | |
| --- | --- |
| ![Devre editörü ve canlı simülasyon](docs/images/schematic.png) | ![PCB editörü](docs/images/pcb.png) |
| **Devre:** şema editörü ve canlı simülasyon | **PCB:** katmanlar, yollar, DRC |
| ![3D modelleyici](docs/images/modeler.png) | ![Dünya: iki eksenli servo kol](docs/images/world-servo-arm.png) |
| **Parça:** 3D modelleyici | **Dünya:** Arduino ile iki eksenli servo kol |
| ![Parça: dilimleme, pah ve kalınlık](docs/images/modeler-cut.png) | ![Parça: halka kesimler](docs/images/modeler-cut-edit.png) |
| **Parça:** dilimlenip döndürülmüş boru, pahlı blok, kalınlık verilmiş tepsi | **Parça:** düzenleme modunda halka kesimler ve yeni araçlar |
| ![Dünya: kumandalı araba](docs/images/world-ps5-car.png) | ![Dünya: ultrasonik sensör](docs/images/world-sonar.png) |
| **Dünya:** ESP32 + PS5 kumandalı araba | **Dünya:** ultrasonik sensör ışın izleme ile ölçer |
| ![Dünya: PS5 kumandalı uçak pistte](docs/images/world-ps5-plane.png) | ![Dünya: uçak kalkışta, takip kamerası](docs/images/world-ps5-plane-flight.png) |
| **Dünya:** PS5 kumandalı uçak: balsa kabin, kanatçıklı kanat, üç tekerlekli iniş takımı | **Dünya:** pistten kalkış, takip kamerası |
| ![Dünya: kapalı gövdeli gezgin, röntgen görünümü](docs/images/world-enclosed-rover.png) | ![Dünya: trafik ışığı ve yaya butonu](docs/images/world-traffic-light.png) |
| **Dünya:** kapalı kutudaki elektronik; kablolar arka duvardaki delikten çıkar (röntgen) | **Dünya:** ESP32 trafik ışığı, yayaya yeşil |
| ![Dünya: sarkaç](docs/images/world-pendulum.png) | ![Dünya: katı yakıtlı roket rampada](docs/images/world-rocket-pad.png) |
| **Dünya:** sarkaç; periyodu teoriyle %0,1 içinde | **Dünya:** katı yakıtlı roket, radyal kanatçıklar |
| ![Dünya: su bardağı dökülüyor](docs/images/world-glass-pour.png) | |
| **Render (Hassas):** servo su dolu cam bardağı devirir; 40 000 parçacıklı su gerçek yoğunluk, viskozite ve yüzey gerilimiyle kâseye dökülür | |
| ![Dünya: soğuk kapağın altında buhar](docs/images/world-vapour.png) | ![Dünya: esnek gövdeler](docs/images/world-flex-bodies.png) |
| **Dünya:** kızgın taşın kaynattığı su; buhar soğuk kapağın altında sise döner, yoğuşur ve damlar | **Dünya:** çelik cetvel, burulan plaka, kemer ve bimetal şerit kiriş ve plaka olarak eğilir |

### Dünya şablonları

Başlangıç sayfasındaki **Dünyalar** listesinde 34 hazır dünya vardır. Hepsi açılınca çalışır; hiçbirinde iç içe geçmiş parça ya da katı bir parçadan geçen kablo yoktur (tutarlılık denetimi). Tek bilinçli istisna: elektronik kutusundaki dik pil, sığma denetimini göstermek için kapağa çarpar.

<details>
<summary>Tüm şablonlar</summary>

| Şablon | Ne gösterir |
| --- | --- |
| Boş atölye | 4 × 3 m zemin; kendi kartlarınız ve parçalarınız için |
| Kabloyla bağlı iki kart | Ayrı PCB'ler, aralarında kablo; güç kartı LED kartını besler |
| Arduino ile iki eksenli servo kol | Uno iki SG90'ı sürer; kol kendi ağırlığıyla durur |
| Arduino, LCD ve OLED | I²C ekranlar 3B modelde canlı |
| İki tekerlekli araba | TT motorlar, sarhoş teker, zeminde gerçek sürtünme |
| Ultrasonik mesafe sensörü | HC-SR04 dünyaya ışın atarak ölçer |
| Pil, motor ve tekerlek | Test sehpasında dönen tekerlek |
| Fabrika hücresi | 6 eksenli kol, vakum tutucu, konveyör |
| SCARA al-bırak | Paralel tutucuyla blok taşıma |
| Pervane itki standı | Devir, itki ve akım |
| Mini drone kalkışı | Dört çekirdeksiz motor, X gövde |
| ESP32 dörtlü | Fırçasız motorlar, ESC, IMU, kendi uçuş yazılımı |
| Elektronik kutusu | Kapaklı içi boş gövde ve sığma denetimi |
| Motorlu planör (İHA) | ESP32 uçuş kartı, ağırlık merkezi pil ile |
| Planör | Balsa gövde, karbon kuyruk borusu, Arduino Nano |
| Mekanum araba | Yana kayan tekerlekler |
| Işıklar | LED'ler, güç LED'i, lamba, LED şerit (karanlık oda) |
| Trafik ışığı ve yaya butonu | ESP32 araç ve yaya ışıklarını yönetir |
| Kumandalı araba | ESP32 + PS5 kumanda, tasarlanmış kontrol kartı |
| Kapalı gövdeli gezgin | Kablo delikleri; ESP32 kare çizer |
| PS5 kumandalı uçak | Pistten kalkış, dengeleme, failsafe |
| Su roketi | 2 L PET şişe, 4 bar |
| Katı yakıtlı motor test standı | KNSB yanma, basınç ve itki |
| Katı yakıtlı roket | E-kibritle ateşleme, ~1 km, paraşüt |
| Malzeme ve yüzey vitrini | Ahşap, karbon, alüminyum yüzeyler |
| Kap ve bilyeler | İçi boş modellere bir şey konur |
| Su bardağı | Servo cam bardağı devirir, su kâseye dökülür (parçacıklı sıvı) |
| Sarkaç | Periyot ve sönüm, teoriyle karşılaştırma |
| Çizgi izleyen araç | Mat, solmuş ve parlak bant |
| Sensör gezgini | Kamera, LiDAR, GPS, IMU |
| ESP32 + OV2640 kamera | Kameradan bant bulma |
| Rüzgâr, fan, konveyör | Türbülanslı rüzgâr ve ifadeler |
| Arazi parkuru | Tepeler, asfalt yol, hız kesiciler |
| Kapalı atölye | Fayans, paspas, halı, ıslak zemin |

</details>

## Doğrulama: teoriden ne kadar sapıyor?

Her çözücü sonucu bilinen problemlerle sınanır: analitik çözümler, yayımlanmış kıyaslama problemleri ve datasheet değerleri. Aşağıdaki her satır, her derlemede çalışan bir otomatik testtir; sapma kabul sınırını aşarsa derleme başarısız olur.

| Alan | Ölçüm | Teori / referans | Simülasyon | Sapma | Kabul sınırı |
| --- | --- | --- | --- | --- | --- |
| Mekanik | <!--d:mech.hinge-pendulum-->Menteşeli sarkacın periyodu | 0,89769 s | 0,89767 s | −0,003 % | ±0,5 % |
| Mekanik | <!--d:mech.terminal-->Havada düşen kürenin son hızı | 8,5568 m/s | 8,5567 m/s | ≈0 % | ±0,5 % |
| Mekanik | <!--d:mech.car-torque-->Sabit torkla araba ivmesi | 0,9714 m/s² | 0,9714 m/s² | ≈0 % | ±5 % |
| Esnek gövde | <!--d:flex.ruler-sag-->Çelik cetvelin kendi ağırlığıyla uç sehimi (q·L⁴/(8·E·I)) | 4,678 mm | 4,659 mm | −0,4 % | ±3 % |
| Esnek gövde | <!--d:flex.plate-f1-->Konsol kare plakanın ilk frekansı (Leissa) | 42,31 Hz | 42,35 Hz | +0,09 % | ±3 % |
| Esnek gövde | <!--d:flex.bar-held-->İki ucu tutulu çelik çubuk, +50 K: ısıl gerilme (−E(T)·α·ΔT) | −119,97 MPa | −119,95 MPa | +0,01 % | ±1 % |
| Esnek gövde | <!--d:flex.bimetal-->Bimetal şeridin kıvrılması, +49,7 K (Timoshenko) | 6,933 mm | 6,937 mm | +0,05 % | ±3 % |
| FEM | <!--d:fem.cantilever-tip-->Konsol uç sehimi (Timoshenko) | 0,20156 mm | 0,19993 mm | −0,81 % | −3 / +2 % |
| FEM | <!--d:fem.cantilever-root-->Konsol kök gerilmesi | 60,00 MPa | 60,06 MPa | +0,11 % | ±5 % |
| FEM | <!--d:fem.adaptive-kt#3-->Delikli plakada gerilme yığılması Kt, ağ hata tahminiyle inceltilerek | 3,133 | 3,162 | +0,9 % | ±3 % |
| Isı | <!--d:heat.plate-->Isıtılan plakanın enerji dengesi | 18,797 K | 18,798 K | +0,004 % | ±2 % |
| Aerodinamik | <!--d:aero.glauert-cl#1-->Kanat C_L (AR 6, 4°), Glauert'ün taşıyıcı çizgi çözümü | 0,3170 | 0,3157 | −0,4 % | ±1 % |
| Akış (CFD) | <!--d:cfd.poiseuille-->Kanal akışı (Poiseuille) u_max | 1,0837·10⁻³ | 1,0770·10⁻³ | −0,6 % | ±1 % |
| Akış (CFD) | <!--d:cfd.st1-cd-->Silindir Cd, Schäfer–Turek 2D-1 (Re 20) | 5,5795 | 5,624 | +0,8 % | ±2 % |
| Akış (CFD) | <!--d:cfd.st2-st-->Silindir Strouhal, Schäfer–Turek 2D-2 (Re 100) | 0,300 | 0,2999 | −0,05 % | ±5 % |
| Akış (CFD) | <!--d:cfd.sphere100-->Küre Cd (Re 100, Schiller–Naumann) | 1,092 | 1,176 | +7,7 % | −8 / +10 % |
| Akış (CFD) | <!--d:cfd.cube-->Küp Cd, Re 10⁵ (gerçek Re, LES) | ≈1,05 (Hoerner) | 0,883 | −15,9 % | −22 / +15 % |
| Sıvı | <!--d:liq.wall-force-->6 cm durgun suyun yan duvara kuvveti (ρgD²L/2) | 1,0576 N | 1,0846 N | +2,6 % | ±5 % |
| Sıvı | <!--d:liq.dam-break#1-->Baraj yıkılması cephesi (Martin ve Moyce 1952), T = 2,98 | 3,67 | 3,72 | +7,4 % | ±12 % |
| Sıvı | <!--d:liq.evaporation#3-->80 °C suyun 1 m²'sinden buharlaşma (Shah 2012, ölçülmüş havuzlar) | 11,16 kg/h | 11,09 kg/h | −0,6 % | ±15 % |
| Sıvı | <!--d:liq.boiling-point#1-->Suyun 2000 m'de kaynama noktası (buhar tabloları) | 93,4 °C | 93,36 °C | −0,04 °C | ±0,3 °C |
| Sıvı | <!--d:vap.mist-->95 °C bardağın buharı: en yoğun sis (karışma çizgisinin tepesi) | 10,1 g/m³ | 9,9 g/m³ | −2 % | ±15 % |
| Gaz | <!--d:gas.blowdown-->Hava tankı boşalması, 0,5 s (adyabatik) | 4,671 bar | 4,709 bar | +0,8 % | −2 / +3 % |
| Elektrik | <!--d:el.no-load-->TT motorun 6 V'ta yüksüz devri ve akımı (datasheet) | 200 rpm / 0,15 A | 200 rpm / 0,15 A | 0 / 0 % | ±2 / ±10 % |
| Sensör | <!--d:el.gps-->GPS medyan yatay hatası (datasheet CEP) | 2,50 m | 2,64 m | +5 % | 1,2–4,5 m |

Mekanik, FEM ve ısı teoriyle binde birler düzeyinde uyuşur; en büyük sapmalar akışta, kaba ağlarda ve sonlu çözüm alanındadır. Akış çözücüsü ağ inceldikçe ikinci derece yakınsar (küp 20 hücreyle −%3,9, DFG silindiri 40 hücreyle +%0,2). Sekiz alandaki 184 ölçümün tamamı, ağ yakınsaması ve önce/sonra karşılaştırması: **[12. Doğrulama](docs/kullanim/12-dogrulama.md)** (uygulamada **Yardım → 12. Doğrulama**).


## İndirme ve kurulum

1. [Sürümler (Releases)](https://github.com/Kinin-Code-Offical/robotwin-studio/releases/latest) sayfasından tek kurulum dosyasını, `RobotWinStudio-Setup-<sürüm>.exe`'yi indirin (yarım megabayt kadar). Seçtiğiniz bileşenleri [kurulum paketlerinden](https://github.com/Kinin-Code-Offical/robotwin-studio/releases/tag/packs) kendisi indirir ve her birini SHA-256 ile doğrular. Her sürümde şu dosyalar bulunur:

   | Dosya | Ne için |
   | --- | --- |
   | `RobotWinStudio-Setup-<sürüm>.exe` | Windows x64 kurulum programı: tam, hafif ya da özel kurulum; bu kullanıcı, tüm kullanıcılar ya da taşınabilir; dil de burada seçilir |
   | `RobotWinStudio-<sürüm>-win-x64-portable.zip` | Kurulumsuz: açın ve `RobotWinStudio.exe`'yi çalıştırın |
   | `RobotWin-Headless-<sürüm>-win-x64.zip` | Ekransız simülatör ve otomasyon API'si (Windows) |
   | `RobotWin-Headless-<sürüm>-linux-x64.tar.gz` | Ekransız simülatör ve otomasyon API'si (Linux; içindeki `OKUBENI.txt`'ye bakın) |
   | *Source code* (zip / tar.gz) | Kaynak kodu (GitHub'ın her sürüme eklediği arşivler) |
   | `SHA256SUMS.txt` | Her dosyanın SHA-256 özeti |

   Kurulumun indirdiği bileşenler (`RobotWinStudio-<sürüm>-app.rwpack`, `-dotnet.rwpack`, `-arduino.rwpack`, `-occt.rwpack`: uygulama, kendi .NET 10'u, Arduino derleyicisi, STEP / IGES desteği) [kurulum paketleri](https://github.com/Kinin-Code-Offical/robotwin-studio/releases/tag/packs) girdisindedir; kurulum dosyasının yanına konunca kurulum internetsiz yapılır.

   Grafik arayüz Windows içindir; Linux'ta simülasyon çekirdeği ekransız çalışır (ESP32 kodu orada derlenemez).
2. Çalıştırın. Sihirbazın ilk sayfasında **dili** (sihirbazın ve uygulamanın dili) ve **kurulum türünü** seçin:
   - **Tam** (önerilen): uygulama, kendi .NET 10'u, Arduino derleyicisi ve STEP / IGES desteği; her şey kurulur kurulmaz internetsiz çalışır.
   - **Hafif**: yalnız uygulama; bilgisayardaki .NET 10 Masaüstü Çalışma Zamanı'nı kullanır (yoksa kendi kopyasını ekler). Derleyici ve STEP / IGES sonradan eklenebilir.
   - **Özel**: bileşenleri tek tek seçin.
3. Sonra **kurulum biçimini** seçin: bu kullanıcı için (varsayılan, `%LOCALAPPDATA%\Programs\RobotWin Studio`), tüm kullanıcılar için (`Program Files`, yönetici izni) ya da **taşınabilir** (yalnız bir klasör, USB bellek için; kısayol, kayıt defteri ve dosya türü yok). Başlat menüsü kısayolu, isteğe bağlı masaüstü kısayolu ve dosya türü ilişkilendirmeleri eklenir.
4. Bileşen eklemek ya da kaldırmak için: uygulamada **Ayarlar → Güncellemeler → Bileşenleri değiştir…** ya da Windows *Uygulamalar → RobotWin Studio → Değiştir*. Kaldırmak için *Uygulamalar* listesini ya da kurulum klasöründeki `Uninstall.exe`'yi kullanın.

**Komut satırından kurulum seçenekleri:**

| Komut | Etki |
| --- | --- |
| `RobotWinStudio-Setup-0.14.4.exe /S` | Sessiz kurulum (bu kullanıcı için, tam; var olan bir kurulumu aynı tür ve bileşenlerle günceller) |
| `... /TYPE=lite`, `/TYPE=full`, `/COMPONENTS=app,arduino,occt` | Kurulum türü ya da tam olarak bu bileşenler |
| `... /LANG=tr`, `/LANG=en` | Uygulamanın dili |
| `... /S /ALLUSERS` | Tüm kullanıcılar için (`Program Files`, yönetici izni gerekir) |
| `... /S /D=C:\Araclar\RobotWin` | Kurulum klasörünü seçer |
| `... /S /PORTABLE /D=E:\RobotWin` | Taşınabilir: yalnızca dosyaları açar (USB bellek için; kısayol ve kayıt defteri yok) |
| `... /SOURCE=D:\RobotWin-0.14.4` | Bileşenleri GitHub yerine bu klasörden (internetsiz) ya da bir adresten al |
| `... /NODESKTOP`, `/NOTYPES`, `/LAUNCH`, `/PASSIVE` | Masaüstü kısayolu yok, dosya türü ilişkilendirmesi yok, kurulumdan sonra başlat, soru sormadan yalnız ilerlemeyi göster |

**İsteğe bağlı derleyiciler** (yalnızca kendi kodunuzu derlemek için; hazır örnekler derlenmiş olarak gelir):

- **Arduino Uno/Nano:** `winget install ArduinoSA.CLI` ve ardından `arduino-cli core install arduino:avr`.
- **ESP32:** Visual Studio 2022 (veya Build Tools) ile **"C++ ile masaüstü geliştirme"** iş yükü. ESP32 çizimleri bilgisayarınızda MSVC ile yerel olarak derlenir.

Yollar otomatik bulunur; bulunamazsa **Ayarlar → Derleyiciler** bölümünden `arduino-cli` ve `vcvars64.bat` yollarını elle girebilirsiniz.

## Hızlı başlangıç: ilk dünyanız 5 adımda

En hızlı yol: **Başlangıç** sayfasında bir dünya şablonu seçin (örneğin *Arduino ile iki eksenli servo kol*); yeni bir proje olur, **F5** ile çalıştırın.

Sıfırdan küçük bir dünya kurmak için:

1. **Yeni proje** (Ctrl+N) boş şablonla, sonra proje gezgininin **+** menüsünden **Yeni dünya** (Ctrl+Shift+N). 4 × 3 m'lik boş bir atölye açılır.
2. **Parçalar** sekmesinde *4×AA Pil 6 V* ve *TT Redüktörlü Motor 1:48* arayıp ekleyin. Motoru seçip **Özellikler** panelinde **Fizik → Sabit** anahtarını açın (masaya sabitlenmiş gibi durur).
3. **Mekanik** sekmesinden bir **Tekerlek** ekleyin. Tekerlek seçiliyken **Bağla** aracını (B) seçip motora tıklayın ve **"Motor miline sabitle (birlikte döner)"** seçeneğini seçin.
4. **Kablo çek** aracıyla (K) pilin `+` ucunu motorun bir ucuna, `−` ucunu diğer ucuna bağlayın. Fare pinin üzerindeyken pin adı ve gerilimi görünür.
5. **Dünyayı çalıştır** (F5). Motor döner, tekerlek döner, motorun sesi duyulur; alttaki **Kablolar ve ölçümler** sekmesinde akımı görürsünüz. **Shift+F5** durdurup başa döner.

Ayrıntılı anlatım: [docs/kullanim/07-dunya.md](docs/kullanim/07-dunya.md).

## Aşama aşama özellikler

### Devre

- Aranabilir parça kütüphanesi: dirençler, kondansatörler, diyotlar, LED'ler, BJT/MOSFET'ler, op-amp'ler (LM358, TL072…), 74HC lojik, regülatörler (7805, AMS1117…), piller, röleler, DC motorlar (TT, N20, 25GA-370…), servolar (SG90, MG996R…), sensörler (HC-SR04, TCRT5000, LM35, PIR…), I²C ekranlar (SSD1306, 1602/2004 LCD), MPU-6050, motor sürücüler (TB6612, L298N, DRV8833), Arduino Uno/Nano, ESP32 DevKitC/DevKit V1, kablosuz cihazlar.
- Kablo (W), etiket (L), genel etiket (Ctrl+L), güç sembolü (P), numaralandırma, bul/değiştir (Ctrl+F/Ctrl+H), elektriksel kural denetimi (ERC).
- **Canlı simülasyon** (F5): modifiye düğüm analizi + Newton-Raphson çözücü, ısınma ve parça hasarı (yanma, sigorta atması), simülasyon hızı 0.01×…20×. Çalışırken butonlara basın, potansiyometreleri çevirin, kablolara tıklayıp ölçün.
- Alt paneller: **Osiloskop** (4 kanal, tetikleme, ölçümler, imleçler), **Multimetre** (6000 sayım, true-RMS, sigortalı akım girişleri), **Seri monitör**, **Kart pinleri**, **Monte Carlo** (toleranslarla N koşu, histogram), **Olaylar**, **Arıza tespiti** (ters LED, dirençsiz LED, kısa devre, geri dönüş diyodu eksik… ve "Neden yandı?" açıklaması).
- Dışa aktarma: BOM (CSV), KiCad netlist, SPICE netlist, PNG/SVG, yazdır/PDF.

### PCB

- 2, 4 veya 6 bakır katman; kart ayarları (kalınlık, bakır ağırlığı, kör/gömülü via, hat sınıfları).
- Bakır alanlar (Z): ısıl bağlantı, öncelik, ada temizleme; **Doldur**.
- Etkileşimli yol çizimi (X): engellerin etrafından dolaşır, V ile via, 45°/90°; otomatik yerleştirme ve otomatik yol çizimi.
- DRC: boşluklar, yol genişliği, delik, halka, kart kenarı, avlu çakışması, bağlanmamış ağlar, akım kapasitesi.
- **Üretim:** Gerber RS-274X (X2) + Excellon + BOM + CPL tek ZIP'te. **KiCad'e aktar:** KiCad 8 projesi (`.kicad_pro/.kicad_sch/.kicad_pcb`, kütüphaneler). 3D kart görünümü, footprint editörü, kartı modül parça olarak kaydetme.

### Kod

- Kart başına kod; şablonlar (Blink, PWM, buton, analog okuma, HC-SR04, engelden kaçan robot, çizgi izleyen, I²C tarayıcı, MPU-6050).
- **Derle** (F7) ve **Yükle ve çalıştır** (F5). Hatalar Türkçeleştirilir ve satırında gösterilir.
- **ATmega328P emülatörü:** tam komut seti, kesmeler, Timer0/1/2 (PWM), USART, ADC, EEPROM, watchdog, I²C (TWI); SSD1306, PCF8574+HD44780 LCD ve MPU-6050 cihaz modelleri. Hazır HEX dosyası da yüklenebilir.
- **ESP32 eş zamanlı simülasyonu:** çizim MSVC ile yerel bir DLL'e derlenir ve Arduino API düzeyinde devreyle adım adım çalışır: GPIO, ADC, LEDC PWM, DAC, zamanlayıcılar, FreeRTOS görevleri/kuyrukları, Wire, Servo, Wi-Fi (dünya içinde sanal ağ), BLE alt kümesi, Bluepad32 kumandaları.

### Parça

- Bir dosyada birden çok parça: en üstteki her nesne ayrı bir parçadır, altına bağlanan (Ctrl+P) nesneler onunla tek parça olur.
- Kutu, silindir, koni, küre, simit, boru, kama, delikli plaka, profil (ekstrüzyon), döndürme.
- Düzenleme modu (Tab): köşe/kenar/yüz seçimi ve G/R/S ile taşıma-döndürme-ölçekleme, ekstrüzyon (E, yüzlerden ya da kenarlardan), içe öteleme (I), bıçak (K), halka kesim (Ctrl+R), pah kırma (Ctrl+B), kalınlık verme, bölme, yumuşatma, birleştirme.
- Dilimleme (K): nesneyi çizilen çizgi boyunca iki kapalı parçaya ayırır; parçalar ayrı ayrı taşınıp döndürülür.
- CSG: birleşim, fark (iç içe geçen kısmı kırpma), kesişim; ayna, dizi, ebeveyn bağlama.
- **Dayanım analizi:** parçanın kendi ağında FEM: statik (büyük yer değiştirmeyle), frekans yanıtı, geçici yük, rastgele titreşim, burkulma, plastik, sünme, topoloji optimizasyonu ve çatlak; parça laminat olabilir (klasik laminasyon kuramı, ilk katman hasarı).
- Hazır robot parçaları: 2WD şasi plakası, SG90 servo braketi, L braket, tekerlek göbeği, muhafaza kutusu + kapak.
- Malzeme ve doluluk oranından kütle; STL/OBJ/PLY içe/dışa aktarma; **Montaja gönder**: her parça ayrı gövde, yeniden gönderince yerinde güncellenir (kendi orijini ve bağlantıları korunur).

### Montaj

- Parçaların bir araya geldiği yer: kurulurken hangi projelerin ve nasıl geleceği sorulur. **PCB'li**: PCB'ye lehimli parçalar kartın üzerinde, motor, servo, pil, sensör ve modüller ayrı gerçek 3D parçalar olarak, ağlara göre pin pin kablolu. **PCB'siz**: her parça ayrı. Birden çok proje aynı montajda yan yana.
- Projeyle birlikte kaydedilir. Her açılışta devre, PCB ve kod değişikliklerini alır: yeni parça eklenir, silinen kalkar, kod güncellenir; yerleştirdiğiniz yerler, bağlantılar ve kendi kablolarınız korunur.
- Araç projeleri (iki motorlu gezgin) gerçek parçalarla kurulur: şase plakası, motor millerine takılı tekerlekler, sarhoş teker, şase üstünde birbirine değmeden kart ve modüller, arenasında. Sağ motor gerçek kitlerdeki gibi aynalı takılır ve kabloları ters bağlanır.
- Parça sayfasındaki parçalar ayrı gövdeler olarak gelir; bağlantılar Bağla aracıyla kurulur, her şey gerçek fizikle çalışır.

### Dünya

- **Nesneler:** kendi tasarladığınız kartlar (devre + PCB + kod, aynı tasarımdan birden fazla kopya), tek başına katalog parçaları, mekanik gövdeler (kutu, plaka, kol, silindir, tekerlek, küre, masa), içe aktarılan 3D modeller (STL, OBJ, PLY).
- **Kablolar:** AWG kesiti, uzunluk ve renk; hazır jumper boyları (10/15/20/30/50 cm); gerçek bakır direnci ve voltaj düşümü, akım sınırı, aşırı yükte ısınıp yanma. Halat fiziğiyle sarkar; kısa kalırsa gerilir, fişi çekip çıkarır. **Kablolar ve ölçümler** sekmesi her kablonun boyunu uçlar arası mesafeyle karşılaştırır (bol / yeterli / gergin / yetmiyor) ve akım, güç, voltaj düşümü, yük yüzdesini gösterir.

  ![Kablolar ve ölçümler: boy, uçlar arası mesafe, voltaj düşümü](docs/images/world-cables.png)
- **Mekanik bağlantılar:** sabit (vida/yapıştırıcı), servo koluna/motor miline sabitleme, menteşe, kızak.
- **Fizik:** yerçekimi (Dünya, Ay, Mars, Jüpiter, sıfır), malzemeye göre sürtünme ve sekme, kutu/küre/silindir/üçgen ağ çarpışmaları, her parça kendi 3D modelinin biçimiyle çarpışır ve içi boş modeller (tepsi, kap, boru) dışbükey parçalara ayrılarak içlerine bir şey konabilir, 1 ms sabit adım; servolar ve DC motorlar devreyle çift yönlü bağlıdır (yük devreye geri döner).
- **Gaz ve roketler:** basınçlı kaplar, su roketi ve katı yakıtlı motorlar tek gaz fiziğiyle çalışır. Sıcak ürünlerde Noble–Abel gerçek gaz, izentropik lüle akışı ve Schmucker ayrılması hesaplanır. Ateşleme gerçek zincirle olur: e-kibritin köprü teli ısınır, ateşleyici barutu yanar, yakıt yüzeyi taşınım ve ışınımla ısınıp tutuşma sıcaklığına çıkar, alev baştan lüleye yayılır. Ateşleyici zayıfsa motor ateşlenmez. Yanma hızı r = a·pⁿ ile dar kanallarda aşındırıcı yanmayı (Lenoir–Robillard) içerir. Çeper ve lüle boğazı ısınır (Dittus–Boelter, Bartz) ve ısı kamerasında görünür. Geri sayımla kapanan fırlatma anahtarı ve tepe noktasında açılan paraşüt de vardır. **Katı yakıtlı roket** şablonu ~1 km'ye çıkıp paraşütle iner.

  ![Katı yakıtlı roket: ateşlemeden 0,1 s sonra 24 bar, 1275 °C, 100 N](docs/images/world-rocket-ignite.png)
- **Sıvılar:** su, deniz suyu, alkol, süt, yağ, gliserin, bal; gerçek yoğunluk, viskozite ve yüzey gerilimiyle parçacık olarak akar (konum tabanlı akışkan). Duvarlara gerçek basıncını uygular; kap suyun ağırlığını taşır, içindeki parçalar kaldırma kuvveti görür. Cam ve akrilik saydam çizilir, su yüzeyi Fresnel yansımasıyla görünür. Render'da sıvı tam hesaplanır (30 000 parçacığa kadar). **Su bardağı** şablonunda servo bardağı devirip suyu kâseye döker.
- **Sensörler:** HC-SR04 ultrasonik sensör dünyadaki nesnelere ışın izleme ile gerçekten ölçer; I²C ekranlar 3D model üzerinde canlı görünür.
- **Radyo ve USB:** 2.4 GHz ortamı (BLE, Wi-Fi, Bluetooth Classic kumandalar), uzaklık ve engelle zayıflama, IR (NEC) kumanda; DualSense/DualShock 4/Xbox kumandalar (gerçek kumanda veya ekrandaki sanal kumanda); bilgisayar + USB kablosu ile besleme ve seri monitör.
- **Sahne ağacı**, olay günlüğü, kablo ölçümleri, RF paneli; simülasyon sesleri (motor, servo, buzzer, röle, yanma).
- **Kayıt ve render** (Dünya araç çubuğunda ● Kayıt, Ctrl+R; ya da Simülasyon › Render, Ctrl+F5): kaydı bitirdiğinizde o süre ekrandan bağımsız olarak, seçtiğiniz doğrulukta (0,05 ms'ye kadar fizik adımı) baştan hesaplanır: her parçanın konumu, hızı, kuvvetleri, tüm akım/gerilim/güç sinyalleri; video kare hızında **her parçada FEM gerilmesi** (dörtyüzlü ya da kiriş elemanlar), **tüm montajın etrafında 3B hava akışı** (lattice-Boltzmann, montaja etkiyen kuvvet ve Cd) ve **ısınma**. Ardından aynı 3B sahnede video gibi oynatılır: zaman çizelgesinde gezinin, ağır çekim izleyin, her parçayı gerilmesine göre renklendirin (deformasyon büyütülmüş), temas ve eklem kuvvetlerini ok olarak, hava akışını kesit olarak görün; grafiğe tıklayınca o saniyeye atlanır. Sonuçlar `.rwanalysis` ya da CSV olarak saklanır.

  ![Render: her parçada gerilme, kuvvetler ve montaj etrafında hava akışı](docs/images/world-render.png)

- **Esnek gövdeler:** kutu, plaka, çubuk, boru ve kanat **Bileşen ekle → Esnek gövde** ile gerçek parça gibi eğilir ve burulur. Plaka iki yönde eğilir, ince cidarlı boru ovalleşip burkulur, eğri gövdeler (kemer, halka, silindirik panel) kendi yayında durur. Çalışırken gerilmesi, akması ve kalıcı şekli izlenir. Isınınca uzar, iki ucu tutuluysa ısıl gerilme taşır ve Euler yükünde burkulur; bimetal şerit Timoshenko'nun dediği gibi kıvrılır ([kılavuz](docs/kullanim/07-dunya.md#esnek-gövde), [fizik](docs/fizik/08-esnek-govdeler.md)).
- **Sıvıların ısısı ve buharı:** sıvı ıslattığı parçalardan ısı alır, ısınınca incelir ve genleşir. Ölçülmüş havuzlar gibi buharlaşır, havanın basıncının dediği yerde kaynar. Buharı odaya yükselir, sis olarak görünür, soğuk bir kapakta yoğuşup damlar; **Kaplamalar → Buhar yoğunluğu** görünmez buharı da gösterir ([fizik](docs/fizik/07-sivilar.md#buhar-sis-ve-yoğuşma)).
- **Kanatlar:** gerçek taşıyıcı çizgi (Glauert'ün çözümüyle %0,5 içinde); esnek kanat kendi kaldırmasıyla eğilir ([fizik](docs/fizik/04-aerodinamik.md)).
- **Radyo gölgeleri:** hareket eden metal gövdeler radyoyu bulundukları yerde ve döndükleri gibi gölgeler.
- **Akış kutusu ve toprak:** Ortam sekmesinde kararlı akış kutusu (CFD: basınç, hız ve periyodik yüzler, gözenekli bölgeler, basınç düşümü, girdap kopması); kum, nemli kum ve kil tekerleği batırır, kaydırır ve izini tutar (Kum ve toprak şablonu).

### Endüstri hücreleri

- **PLC:** Yapısal Metin (IEC 61131-3): kendi fonksiyon blokları ve fonksiyonları, diziler (çok boyutlu da), yapılar, sayımlar, VAR_IN_OUT, metin (STRING). Merdiven diyagramı düzenleyicisi; istasyonun çevrim süresi ve darboğazı.
- **Haberleşme:** Modbus TCP ve RTU (sunucu, istemci, uzak G/Ç modülü), OPC UA sunucusu; HMI operatör paneli PLC değişkenlerine bağlanır.
- **Saha:** pnömatik silindir, 5/2 ve çift bobinli valf, kompresör ve hava tankı, vakum ejektörü, fotoelektrik sensör, limit anahtarı; ekipman arıza senaryoları.

### Mekanizmalar ve robotik

- Dişliler, kasnaklar, GT2 kayışlar, rulmanlar, miller, vidalı miller ve kremayerler gerçek parça olarak; boşluk, kayış esnemesi, eklemde yay ve sönümleyici. Step motorlar ve A4988, DRV8825, TMC2209 sürücüleri.
- Kol ve tekerlekli robot kinematiği, PID ayarlayıcılar; URDF ve xacro içe aktarma, ROS 2 köprüsü (rosbridge).

### Köprüler

- **KiCad:** şemayı açıp simüle etme (bağlantılar kicad-cli ile birebir), KiCad 8 projesi dışa aktarma, yerleşimi geri alma.
- **FMU (FMI 2.0 ve 3.0):** başka araçların modelleri devrede bir blok olarak çalışır; dünya da FMU olarak dışa aktarılır.
- **Gerçek donanım döngüde:** gerçek bir kart seri hattan, gerçek bir PLC Modbus TCP ile simüle edilen dünyayı sürer; gerçek robotun canlı gölgesi dünyada görünür; ölçüm sonucun üstüne çizilir ve onu kalibre eder.
- **STEP ve IGES** (Open CASCADE), STL/OBJ/PLY.

### Pencere ve gezinme

- Belge sekmeleri (sürükleyerek sıralama), **bölünmüş görünüm** (Ctrl+\\), sayfayı **ayrı pencereye alma**, **odak modu**, **tam ekran** (F11), **komut paleti** (Ctrl+K) ile her şeyi arama.
- Otomatik yedekleme (`Belgeler\RobotWin\Yedekler`), son açılan dosyalar, arayüz ölçeği %75–150.

## Klavye kısayolları

| Kısayol | İşlev |
| --- | --- |
| Ctrl+N / Ctrl+Shift+N | Yeni proje · Projeye dünya ekle |
| Ctrl+O / Ctrl+S / Ctrl+Shift+S | Aç · Kaydet · Farklı kaydet |
| Ctrl+Z / Ctrl+Y | Geri al · Yinele |
| Ctrl+K | Komut paleti (her şeyi ara) |
| Ctrl+0 … Ctrl+7 | Başlangıç, Devre, PCB, Kod, Parça, Montaj, Dünya, Kütüphane |
| Ctrl+, | Ayarlar |
| Ctrl+B | Proje gezginini göster / gizle |
| Ctrl+\\ | Bölünmüş görünüm aç / kapat |
| Ctrl+Tab / Ctrl+Shift+Tab / Ctrl+W | Sonraki / önceki sekme · Sekmeyi kapat |
| F5 / Shift+F5 / Ctrl+F5 / Ctrl+R | Simülasyonu başlat-duraklat · Durdur · Render (Dünya) · Kayıt al (Dünya) |
| F7 | Derle (Kod sayfası) |
| F10 | Menü çubuğu |
| F11 / Esc | Tam ekran · Tam ekrandan çık |

Sayfalara özgü kısayolların (devre, PCB, modelleyici, dünya) tam listesi: [docs/kullanim/09-kisayollar.md](docs/kullanim/09-kisayollar.md).

## Dosya türleri

Hepsi içinde `manifest.json` bulunan sürümlü ZIP kapsayıcılarıdır.

| Uzantı | İçerik |
| --- | --- |
| `.rwproj` | Proje / kart: şema, PCB, mekanik montaj, kart kodları ve son derlemeler, projeye özel parçalar, önizleme |
| `.rwworld` | Dünya: ortam, nesneler, kablolar, mekanik bağlantılar; içindeki kartlar tam proje olarak saklanır |
| `.rwpart` | Tek kullanıcı parçası (simülasyon modeli, parametreler, isteğe bağlı footprint ve 3D model) |
| `.rwlib` | Paylaşım için parça koleksiyonu |
| `.rwsim` | Simülasyon kaydı: ölçüm kanalları (CSV), olaylar, seri çıktı, araç yörüngesi, proje |
| `.rwmodel` | Parça sayfasının 3D model belgesi |
| `.rwfp` | Footprint (PCB ayak izi) |

Kurulum bu türleri Windows'a kaydeder; elle yapmak için **Ayarlar → Gelişmiş → Dosya türleri** (yalnızca bu kullanıcı, HKCU).

## Kaynaktan derleme

Gereksinimler: Windows 10/11 x64, [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`global.json` 10.0.100 ve üstünü ister), Git.

```powershell
git clone https://github.com/Kinin-Code-Offical/robotwin-studio.git
cd robotwin-studio
dotnet build RobotWinStudio.sln -c Debug
builds\RobotWin.Studio\Debug\net10.0-windows\RobotWinStudio.exe
```

Çıktılar `builds\<proje adı>\` altına gider (`Directory.Build.props`). Kurulum dosyası üretmek için Visual Studio C++ araçları gerekir:

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1 -Version 0.14.4
# -> builds\installer\release\RobotWinStudio-Setup-0.14.4.exe ve indirdiği bileşenler (*.rwpack)
```

Ayrıntılar: [docs/SETUP_WINDOWS.md](docs/SETUP_WINDOWS.md), [docs/BUILD_RELEASE.md](docs/BUILD_RELEASE.md).

## Testler

```powershell
dotnet test RobotWinStudio.sln
builds\RobotWin.Studio\Debug\net10.0-windows\RobotWinStudio.exe --selftest --selftest-out selftest.txt
```

`--selftest` her örnek projeyi derler, simüle eder, PCB'sini yerleştirip yollarını çizer ve DRC çalıştırır; sonuç `SELFTEST PASS` olmalıdır. CI (`.github/workflows/ci.yml`) her push ve PR'da derleme, birim testleri ve self-test çalıştırır. Ayrıntılar: [docs/TESTING.md](docs/TESTING.md).

### Doğruluk: neye ne kadar güvenebilirsiniz

- **Analitik çözümlerle ve kıyaslama problemleriyle doğrulananlar:** konsol kiriş sehimi ve gerilmesi, delikli plakada gerilme yığılması (Kt ≈ 3), burulma, serbest parçada atalet dengesi, Poiseuille akışı, Schäfer–Turek silindir kıyaslamaları (Re 20 sürüklemesi, Re 100 girdap kopması), küre ve küp sürüklemesi, ısı iletimi, BMP280 datasheet örneği (adc_T = 519888 → 25,08 °C), motorun datasheet yüksüz akımı ve devri ile fizikteki mil turunun birbirini tutması. Sapmalar ve hata payları: [Doğrulama](#doğrulama-teoriden-ne-kadar-sapıyor).
- **Sizin parçanız için:** analitik tablolar, sizin parçanızın ağının ve mesnetlerinin gerçeğe ne kadar yakın olduğunu söylemez. Bunun için iki araç vardır. **Ağ yakınsaması denetimi** en kötü anı daha ince ağla yeniden çözer ve farkı yazar. **.inp dışa aktarma** aynı durumu (ağ, malzeme, mesnetler, o anki yükler) CalculiX / ANSYS / Abaqus'a taşır; sonucu orada çözüp karşılaştırırsınız. Nokta yüklerin hemen altındaki tepe gerilme her FEM kodunda ağ inceldikçe büyür, bu yüzden karşılaştırmada %98'lik değer kullanılır.
- **Parça yayılımı:** datasheet değeri gerçek parçanın tipik değeridir. Klon (yan sanayi) servo ve motorlar akımda %30–40 sapar. Ekranda okunan akımlar bu belirsizlikle (±%) gösterilir; render'daki belirsizlik bandı gerçek parçaların düşebileceği aralığı çizer. Güç kaynağı ve kablo kesiti seçerken tezgâh ölçümüyle doğrulayın.
- **Firmware:** ESP32'de SPI gerçekten bağlı cihazla konuşur. Yanlış CS pini, bağlanmamış MISO, uyumsuz SPI modu ve fazla yüksek saat gerçek karttaki gibi hatalı veri verir. Görev watchdog'u ESP-IDF 5 gibi çalışır: besleme kesilirse rapor basar ve kartı yeniden başlatır.

## Komut satırı

| Komut | Etki |
| --- | --- |
| `RobotWinStudio.exe <dosya>` | Bir `.rwproj`, `.rwworld`, `.rwsim`, `.rwpart` veya `.rwlib` dosyası açar |
| `--selftest [--selftest-out rapor.txt]` | Arayüzsüz uçtan uca kontrol; çıkış kodu 0 = geçti |
| `--snapshot ekran.png --page <sayfa> [--example <id>] [--simulate <sn>] [--fault <senaryo>] [--size 1600x960] [--wait <sn>] [--nav-expanded]` | Bir sayfayı PNG olarak kaydeder (belgeler ve görsel test için) |
| `--gallery <klasör> [--gallery-filter …] [--gallery-columns 4] [--gallery-tile 460x340]` | Tüm 3D parça modellerinin PNG özet sayfaları |
| `--export-logo <klasör>` | Logoyu PNG + ICO olarak dışa aktarır |
| `--register-file-types` / `--unregister-file-types` | Dosya türlerini kaydeder / kaldırır (kurulum programı kullanır) |

`--page` değerleri: `home`, `schematic`, `pcb`, `code`, `model`, `assembly`, `world`, `library`, `settings`. Dünya sayfasında `--fault` bir dünya şablonu kimliğidir (örneğin `--page world --fault ps5-car`).

## Proje yapısı

```text
RobotWinStudio.sln        Uygulama + çekirdek + testler
Studio/RobotWin.Studio/   WPF masaüstü uygulaması (sayfalar, dünya, 3D modeller, modelleyici, PCB, ölçü aletleri)
CoreSim/src/RobotTwin.CoreSim/  Simülasyon çekirdeği (analog çözücü, parçalar, firmware, PCB, fizik, dünya, dosya biçimleri)
CoreSim/native/esp32hal/  ESP32 Arduino HAL katmanı (C++; çizimlerle birlikte MSVC ile derlenir)
CoreSim/tests/            xUnit testleri
Installer/                Yerel Win32 kurulum programı (setup.cpp)
tools/build-installer.ps1 Kurulum dosyası üretir
docs/                     Belgeler, kullanım kılavuzu, ekran görüntüleri
FirmwareEngine/, NativeEngine/  Eski C++ motorları (uygulama kullanmaz)
```

Ayrıntılar: [docs/PROJECT_STRUCTURE.md](docs/PROJECT_STRUCTURE.md), mimari: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Yol haritası

**[Yol haritası sayfası](https://kinin-code-offical.github.io/robotwin-studio/yol-haritasi/)** her işi aşama aşama listeler ve biteni tikler; açık işlerin kanıtları [0.8.0 incelemesinde](docs/gelistirici/INCELEME_0.8.0.md). RobotWin Studio erken erişimde (0.x) ve aşama aşama çıkar; her değişiklik önce `main` dalına ve [CHANGELOG](CHANGELOG.md)'un *Unreleased* bölümüne işlenir.

- **0.8.1, acil düzeltmeler:** STOP'taki PLC hiçbir çıkışı sürmez; makine arızaları API'nin olaylarına ve çıkış kodlarına ulaşır; API sunucusu bozuk bir istekle çökmez ve varsayılan olarak kilitlidir; Dünya'da geri alma bütün belgeyi geri yükler; yedekler proje kimliğiyle, ayarlar atomik yazılır; yıkıcı onaylarda varsayılan Vazgeç'tir; çizim sorulmadan yalıtımın dışında çalışmaz; güncellemenin imzası denetlenir; logo açık temalarda düzgün; CI'da Linux işi.
- **0.9, doğruluk ve görünürlük:** yayımlandı (1 Aralık): her arıza uygulamada ve API'de arıza olayı olarak görünür, her sayı yazılırken denetlenir, kılavuzun etiketleri uygulamanınkilerle aynıdır.
- **0.10, AI ve Headless:** yayımlandı (1 Aralık): bir ajan simülasyonun tamamını görür ve sonucu makinenin okuyacağı biçimde alır; kâğıt düşürme deneyini ve videolu raporunu uygulama açılmadan yapar (anlık görüntüler, ekransız render, veri setleri, kıyaslamalar, MCP sunucusu).
- **0.11, proje yapısı ve arayüz:** yayımlandı (2 Aralık): dünyada projesine bağlı robotlar, proje haritası, bileşen kartları, Geri al'lı bildirimler, aranan menüler, pist fırçası; kalanlar 0.12'ye taşındı.
- **0.12, fizik derinliği ve doğrulama:** yayımlandı (4 Aralık): çözücüler arasında enerji defteri, dünyada iş gören pompalar, valfler ve ısıtıcılar, klasör olarak projeler, belge olarak robot ve analiz, şablon kapakları, kuvvet akışı ve frekans yanıtı.
- **0.13, performans, güvenilirlik ve bütünleşme:** yayımlandı (6 Aralık): kendi ortamında montaj, malzeme editörü, ısınan teller ve atan sigortalar, manyetik alan, güvenilir ve sorgulanabilir başsız API; kalanlar 0.14'e taşındı.
- **0.14, gerçek donanım, dijital ikiz ve yeni fizik:** yayımlandı (7 Aralık): gerçek kart, PLC ya da robot döngüde, kayıt simülasyonun üstünde ve onu kalibre ediyor; dayanım analizinde sünme, topoloji, rastgele titreşim, çatlak ve laminat; dünyada akış kutusu, kum ve ses; uyarlanabilir fizik adımı; kalanlar 0.15'e taşındı.
- **0.15.x, genel fizik ve hibrit motor:** mekanizmalar kendilerine özel kod olmadan genel fizik kurallarından çalışır (kendi çizilen dişliler, fiziksel ip ve makara, kutuplu mıknatıslar, ayrı bobinler arasında indüksiyon), doğruluk bağımsız kıyaslarla ölçülür; ortak fiziksel nesne, operatör kütüphanesi, etkileşim grafiği ve fizik derleyicisi; öğrenilmiş modeller bu iskelete görünmez biçimde takılır, sayıları ve doğrulamayı klasik çözücüler yapar.
- **0.16, paylaşım ve fizik genişlemeleri:** bir koşu ve raporu tek bağlantıyla paylaşılır, uygulama kurulmadan tarayıcıda oynatılır, yorumlanır; 0.14'ten kalan fizik ve performans genişlemeleri (sıvılar, FEM, kırılma, kompozit, akış, 3B yazıcı, toprak, çekirdek ve süreç ayrımı).
- **0.17, RP2040 yonga emülatörü:** Pico ve Pico W yazılımı komut komut çalışır: Cortex-M0+ çekirdeği, iki çekirdek, PIO, DMA, USB ve Pico W'nin radyosu, gerçek kartla karşılaştırılmış.
- **0.18, STM32 yonga emülatörü:** Blue Pill ve Nucleo-F401RE, Cortex-M3 ve M4F ile; STM32duino ve HAL derlemeleri değiştirilmeden, zamanlayıcılar, ADC ve DMA çevrim doğruluğunda.
- **0.19, endüstriyel veriyolları:** CAN ve CANopen (CiA 402 sürücüler), EtherNet/IP, PROFINET ve EtherCAT; BLE kumandalar; emülatörleri hızlandıran blok önbelleği.
- **0.20, fizik ve imalat:** büyük şekil değiştirmeli ve plastik FEM, karışmayan sıvılar ve kabarcıklar, toprak ve kum, motor ve çarpma sesleri, çarpılan FDM baskılar, GPS/IMU füzyonu ve SLAM.
- **0.21, CAD, PCB ve platform:** B-rep parametrik CAD, teknik resim ve tolerans yığını, sinyal bütünlüğü, itip kaydırmalı yönlendirme ve kartın ısısı, Linux masaüstü.

## Katkı, güvenlik, belgeler

- **[Belge sitesi](https://kinin-code-offical.github.io/robotwin-studio/)** · [Kullanım kılavuzu (Türkçe)](docs/kullanim/README.md) · [User guide (English)](docs/en/guide/README.md) · [Geliştirici belgeleri](docs/gelistirici/README.md) · [Sürüm notları](CHANGELOG.md)
- [Katkıda bulunma](CONTRIBUTING.md) · [Güvenlik](SECURITY.md) · [Davranış kuralları](CODE_OF_CONDUCT.md) · [Erişilebilirlik](docs/ACCESSIBILITY.md) · [Üçüncü taraf bildirimleri](THIRD_PARTY_NOTICES.md)
- Sorun bildirmek için: [GitHub Issues](https://github.com/Kinin-Code-Offical/robotwin-studio/issues)

## Lisans

MIT. Ayrıntılar için [LICENSE](LICENSE) dosyasına bakın.

---
