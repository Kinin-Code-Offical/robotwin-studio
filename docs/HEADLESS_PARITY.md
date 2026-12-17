# Headless and desktop parity

On the roadmap: `basliksiz-esitlik`. Everything that can be done on the desktop should be possible headless too (API, Python,
MCP). This page keeps the differences between them; it gets shorter with every release. The differences between the Linux and
Windows headless packages are here too.

The last column of each row is the roadmap item that closes the gap; `ParityListTests` checks that these items are on the
roadmap. When a gap closes, its row moves to "Closed".

## Open gaps

| Area | On the desktop | Headless | Item |
|---|---|---|---|
| Camera | The camera part is drawn on the GPU, lit and textured. | `render.frame`, `render.record`, `analysis.frame` and `analysis.video` draw real materials, sun, sky, shadows and reflections with `style: real` (up to 4096 pixels); a circuit part is its box, not its 3D model, the world's lamps do not light the picture, and the camera part's own sensor (up to 640 × 480) draws flat colours. | `d11-1` |
| Documents | Schematic, PCB (3D included), technical drawing, PLC ladder and FBD, oscilloscope and material curve on screen. | `doc.render`: schematic SVG, PCB SVG and PDF, part PNG, the last analysis's channels (`scope`) and the material curve (`material_curve`) as SVG and PNG. No 3D PCB, technical drawing, assembly drawing, PLC ladder or FBD. | `belge-goruntu-kalan` |
| Analysis layers | — | `analysis.frame` has no current density, voltage drop or centre of buoyancy layers. | `analiz-katmanlari-kalan` |
| Physics | The app builds the world in its own session. | The headless runner builds the subsystems itself: both paths must give the same result; a subsystem forgotten in one makes the results part. | `per-surec` |
| App side | — (the other way round) | The task file (`robotwin.task`) exists headless; in the app a task cannot be chosen and followed. | `ai-gorev-kalan` |

## Linux and Windows headless packages

| Area | Windows | Linux | Item |
|---|---|---|---|
| Chaotic results | — | With the same seed, small numerical differences can grow in a chaotic world. They are reproduced on Windows with golden traces and small nudges (`1e-9 K`, `1e-7 m`). | `per-surec` |

## Closed

| Area | Closed |
|---|---|
| ESP32, Pico and STM32 fast mode on Linux | 17 December: the sketch is built with g++ (`g++-multilib`) into a 32-bit static program of its own and runs in its sandbox, as on Windows; the golden record gives the same serial text and pin times on both (`Esp32GoldenTests`). Exported world FMUs carry a Linux binary, imported FMUs load there, and scripts in their own process keep a 1 GB memory limit. |
| Assembly joint | 6 December: when a `join`'s axis and point are not given they are found from the parts by the app's joint tool's rule (`JointFrames`, in the core; `ApiJoinKindTests`: the pendulum's hinge comes out as the template's). |
| Training | 6 December: `TrainingLog(videos=…)` films the chosen episodes with `render.record` and links them in the report. |
| Hinge and slider joints | 6 December: `world.edit` `join` `kind`, `axis`, `anchor` (`ApiJoinKindTests`: a rebuilt pendulum hinge gives the template's period within 0.2%). |
| ESP32, Pico and STM32 build messages | 6 December: `firmware.build` gives the messages by file, line and column (`Esp32BuildMessagesTests`). |
| Measurement and interference | The assembly's measuring tool and interference check: `geometry.distance`, `geometry.overlap`. |
| Recording rate, memory limit, point-by-point temperature | 6 December: `analysis.run` `record` `liquid_hz`, `heat_hz`, `cable_hz`, `memory_mb`; `analysis.frame` `temperature` from the field's cells (`RecordHistoryTests`). |
| Exploded and multi-core pictures | 6 December: `render.frame` `exploded`; the ray camera's rows on every core, bit for bit the same as on one core (`RenderCoresExplodedTests`). |
| The physics over a picture | 14 December: `render.frame` and `render.record` `layers` (collision shapes, contacts, forces, centres of mass, principal axes, joints), drawn and as numbers (`PhysicsLayersTests`). |
| Transparent, section and cropped pictures | 6 December: `render.frame` `ghost`, `section`, `background: transparent`, `crop`. |
