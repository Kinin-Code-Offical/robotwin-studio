# Headless and desktop parity

On the roadmap: `basliksiz-esitlik`. Everything that can be done on the desktop should be possible headless too (API, Python,
MCP). This page keeps the differences between them; it gets shorter with every release. The differences between the Linux and
Windows headless packages are here too.

The last column of each row is the roadmap item that closes the gap; `ParityListTests` checks that these items are on the
roadmap. When a gap closes, its row moves to "Closed".

## Open gaps

| Area | On the desktop | Headless | Item |
|---|---|---|---|
| Camera | The camera part is drawn on the GPU, lit and textured. | `render.frame`, `analysis.frame` and `analysis.video` draw real materials, sun, sky, lamps, shadows and reflections by themselves, `render.record` with `style: real` (up to 4096 pixels); circuit parts, boards, cables, a robot cell's machines, wings and bending parts are the app's own models, and the camera part's own pictures (a sensor's, an ESP32 sketch's) are flat colours with shadows. | `basliksiz-render-kumas-kalan` |

## Linux and Windows headless packages

| Area | Windows | Linux | Item |
|---|---|---|---|
| Chaotic results | — | With the same seed, small numerical differences can grow in a chaotic world. They are reproduced on Windows with golden traces and small nudges (`1e-9 K`, `1e-7 m`). | `per-surec` |

## Closed

| Area | Closed |
|---|---|
| How a run is put together | 23 December: the World page's run is the headless runner's own, in the app's window; nothing is set up twice. All 49 ready worlds come out the same to the last bit both ways for five seconds, the boards' printed text with them. `--run-parity` compares them, and the full check runs it. |
| The ESP32's camera | 22 December: a sketch that reads a camera with `esp_camera.h` gets its frames in a headless run (raw formats and JPEG), drawn when each one is due, with the exposure, noise, blur and lens the app's have (`Esp32HeadlessCameraTests`). |
| Tapes on the floor | 22 December: the tapes a world's line sensors follow are in the headless pictures and under the API's line sensor too. |
| Parts' bodies | 22 December: a library part has the size, the place and the weight of the app's model in a headless run without baked geometry, and an HC-SR04 looks the same way (`HeadlessBodyTests`); its legs and small overhangs stay out. 23 December: so do a wing's two panels, a design's board with its parts (`WingBodyTests`, `BoardWeightTests`), a coil's bore and a potentiometer's knob (`KnobShaftTests`). And every part has the hull of its model, not the box round it, and a board its outline with what stands on it (`PartHullTests`): of 33 ready worlds, 31 run within 0.02 mm of the app after a second. |
| A robot cell in pictures | 23 December: arms, grippers, conveyors, cylinders, light curtains, fences and the control cabinet's parts are the app's models, in a recording's frames too: links on their recorded axes, fingers, rods, belts and cartons where they were (`CellModelTests`). |
| Radio and infrared | 22 December: what happens on the air is an event, `radio.list` gives the networks, links and gamepads, `ir.list` and `ir.send` press an infrared remote's keys (`ApiRadioTests`, `ApiIrTests`). |
| Sensor modules on a board's bus | 22 December: the compass and the IMU modules answer in a headless run; the boards of a circuit without a world reach their SPI devices and CAN bus. |
| Start-up warnings | 22 December: parts that start inside each other, a cable shorter than its way and one that runs through a part are events at the start, as in the app's log. |
| Lamps in pictures | 18 December: the world's lamps light the pictures of `style: real`. |
| Documents | 7 December: `doc.render` also draws the board in 3D, the technical and assembly drawings, and a PLC's ladder and function blocks (`BoardMeshTests`, `HiddenLinesTests`, `PlcPlotTests`). |
| Analysis layers | 7 December: `analysis.frame` layers for current density, voltage drop and the centre of buoyancy (`AnalysisLayersRemainingTests`). |
| Tasks in the app | 6 December: a task file is opened and followed on the world page; `task.open` and `task.status` for programs (`TaskTests`). |
| ESP32, Pico and STM32 fast mode on Linux | 17 December: the sketch is built with g++ (`g++-multilib`) into a 32-bit static program of its own and runs in its sandbox, as on Windows; the golden record gives the same serial text and pin times on both (`Esp32GoldenTests`). Exported world FMUs carry a Linux binary, imported FMUs load there, and scripts in their own process keep a 1 GB memory limit. |
| Assembly joint | 6 December: when a `join`'s axis and point are not given they are found from the parts by the app's joint tool's rule (`JointFrames`, in the core; `ApiJoinKindTests`: the pendulum's hinge comes out as the template's). |
| Training | 6 December: `TrainingLog(videos=…)` films the chosen episodes with `render.record` and links them in the report. |
| Hinge and slider joints | 6 December: `world.edit` `join` `kind`, `axis`, `anchor` (`ApiJoinKindTests`: a rebuilt pendulum hinge gives the template's period within 0.2%). |
| ESP32, Pico and STM32 build messages | 6 December: `firmware.build` gives the messages by file, line and column (`Esp32BuildMessagesTests`). |
| Measurement and interference | The assembly's measuring tool and interference, clearance and hole alignment checks: `geometry.distance`, `geometry.overlap`, `geometry.clashes`, `geometry.clearance`, `geometry.hole_alignment`. |
| Recording rate, memory limit, point-by-point temperature | 6 December: `analysis.run` `record` `liquid_hz`, `heat_hz`, `cable_hz`, `memory_mb`; `analysis.frame` `temperature` from the field's cells (`RecordHistoryTests`). |
| Exploded and multi-core pictures | 6 December: `render.frame` `exploded`; the ray camera's rows on every core, bit for bit the same as on one core (`RenderCoresExplodedTests`). |
| The physics over a picture | 14 December: `render.frame` and `render.record` `layers` (collision shapes, contacts, forces, centres of mass, principal axes, joints), drawn and as numbers (`PhysicsLayersTests`). |
| Transparent, section and cropped pictures | 6 December: `render.frame` `ghost`, `section`, `background: transparent`, `crop`. |
