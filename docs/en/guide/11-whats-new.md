# 11. What's new

What each release brought, changed and fixed. After an update, the first start shows this release's news on the start page; this page is always under **Help → 11. What's new**. Every technical detail: [CHANGELOG.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/CHANGELOG.md).

## 0.12.0 — 2 December 2026 (Early access)

**Physics depth and validation: an energy ledger across the solvers; liquids, heat and contacts see each other right. In the app: a project explorer, a pie menu, a selection brush and measuring as CAD does.**

### New

- **Project explorer:** beside the rail, the projects, parts, worlds, studies and recordings in the open document's folder, each with its state (green up to date, amber a robot whose project changed, red unreadable) and in how many worlds it is used. A click opens it in its editor; it follows the folder's files as they change. **Project** on the rail or **Ctrl+Shift+E**. The rail's editors are no longer joined by a line: they are views of the same project, not steps taken in order.
- **Menus and selection:** in the World, a pie menu round the pointer while Z is held (the views, measure, fit); a small toolbar of six buttons beside the selected part; the last row of every right-click menu, **Edit the menu…**, pins items to the top or hides them; **C** is a selection brush that picks what it passes over. The brushes keep their settings and follow a pen's pressure.
- **Part editor:** faces picked in face mode become a flexible region, the band between bends as a living hinge and bends on screen in the world too; the measure tool gives a flat face's area and perimeter and a hole's diameter; mass properties in the part's own axes.
- **World:** a joint row in the inspector's Links card outlines the joint in the scene, and a Heat links card shows the heat going to each joined part; a cable row says when a wire broke or stretched for good; a part picked on the circuit or the PCB glows on every board in the world; an edit takes tens of milliseconds, not a second.
- **Circuit, PCB and measurement:** a DC sweep (`circuit.dc_sweep`), the oscilloscope's FFT, zoom in the render's graphs, a heat layer of the parts' temperature and power loss on the PCB, the Manufacturing button's arrow; **Settings → Simulation and physics → Start the circuit at rest**. The render's **Accuracy** tab gives a run's numerical uncertainty, its **Energy** tab the energy ledger.
- **API and headless:** `energy.balance`; `world.edit` screws, glues or solders two objects together (`join`, `unjoin`); `environment` takes humidity and every setting an experiment can vary; `start: rest`; odometry from the wheels' encoders; the live state of a vehicle's motors.
- **Interface:** the standing explanations on the circuit, PCB, part and settings pages become tips put away once read; settings that act at once are switches; text stays readable in a small window (the scale goes no lower than 85 %, the left panels fold); a code template, a version restored and a library closed come with Undo.

### Fixes

- `drive.differential` on a vehicle took the body's width for its track; it uses the wheels' spacing.
- `sensor.add` with its settings inside `params` ran the sensor on its defaults.
- The part measure wrote numbers with a dot in Turkish; a battery's chemistry read the code's word ("LithiumIon"); a servo's speed wrote its unit twice.
- A part document (.rwmodel) opened through the main window went to the project loader; it opens in the Part editor.

### Physics

- **An energy ledger across the solvers:** every coupling books the energy it moves each step, under its own name, between eight accounts: electrical, mechanical, thermal, chemical, vapour, fluid, elastic and the room. A resistor's heat, a motor's shaft, a joint's friction and a cell's charge are all couplings. Each account that holds energy says what it is short of, so a coupling that books nothing, or books twice, shows. Every example world closes its books over 10 s within 1 % of what moved. The water rocket's hard landing is the one exception, at 1.05 %. The render's Energy tab and `energy.balance` show the books. The ledger found ten wrong couplings, all fixed. A board's USB supply warmed the board by everything the board drew, while an ESP32 and a WS2812 warmed nothing. A stepper driver's switch losses came from nowhere, and a condensate drop joined its pool too cold.
- **Friction and impacts heat the surfaces:** what a sliding contact or an impact takes out of the motion warms the two surfaces where they touch. The heat is shared by how readily each surface takes it: a steel block on a wooden floor keeps 98 %, a PLA block on concrete 24 %. A box sliding to a stop makes heat equal to its kinetic energy within 0.1 %.
- **Cold cells sag:** a cell's internal resistance and the charge it can deliver follow its own temperature. An 18650's 50 mΩ is 163 mΩ at −10 °C. There a lithium-ion cell gives 82 % of its charge and an alkaline one 45 %. A cold cell reads emptier and cuts out sooner, then gives the charge back as its own I²R warms it.
- **Heaters and Peltier modules:** cartridge heaters and a silicone pad turn their power into heat in their bodies. A Peltier module pumps heat from the part on its cold face to the part on its hot face. A TEC1-12706 on 12 V between two 43 g aluminium blocks cools the lower block from 25 to 18.3 °C in 30 s and heats the upper one to 68.2 °C. Turned over, it works the other way round.
- **Parts warm as their packages do:** a part's world body takes its package's size, mass and material: an axial resistor sized by its rating, TO-220, DIP and SMD packages, an electrolytic can. Before, every part was a 30 × 20 × 12 mm, 10 g stand-in. Convection now comes from each part's size and temperature, through published correlations for still air and for a draught. Before, one formula served every part. A ¼ W 470 Ω resistor reaches 92 % of its temperature rise in 180 s, as its datasheet's time constant gives. A 2 W resistor in a 4 m/s draught rises 0.45 as much as in still air.
- **A box dropped flat lands flat:** a flat contact's corners are solved together, so a symmetric load is shared evenly. A 10 cm box dropped flat from 1 m now rests where it fell. It used to slide off at 0.14 m/s, spin and come to rest 85 mm away.
- **Steel and rubber bounce as measured:** steel's coefficient of restitution is 0.92 and rubber's 0.80. A pair of materials gives back energy by how much of the impact each side takes up. Rubber bounces 0.78 on wood, and steel 0.62 on concrete, where a ball bearing measures 0.60.
- **Water and vapour:** a liquid's push on a body acts in the same step. A stone landing under water is now damped instead of thrown back off the floor: it leaves the floor at 0.05 m/s at both substeps, where it was 0.59 m/s. A glass evaporates up the air column above its water. 40 °C water 85 mm down gives 95 µg/s, where it gave 484 as a bare surface. Under a lid, the air fills with vapour and evaporation slows. The dew point is within 0.02 K of the Magnus–Sonntag formula; it was 0.45 K low.
- **Compressors and hydraulic units draw from the circuit:** wired by L and N, the motor draws its power through the circuit. A 750 W compressor draws 3.26 A at 230 V, and five times that for 0.3 s as it starts, so a fuse, a breaker or a thin wire sees it. A weak supply stalls it.
- **Glass is clear to light and solid to sound:** light passes through glass, clear acrylic and PET. A LiDAR or an IR range finder sees through a pane at an angle to what is behind it, and a beam square on comes back as from a mirror. An ultrasonic sensor's echo comes off the glass at any angle. With a pane 1 m ahead of a wall 2 m away, an IR range finder reads 0.967 m square on and 1.920 m turned 20°.

## 0.11.0 — 2 December 2026 (Early access)

**Project structure and interface: links instead of copies. A robot goes into a world linked to its project and is brought up to date when the project changes; the interface asks less and takes fewer clicks.**

### New

- **Robots in a world, linked to their projects:** a project's assembly (board, parts, chassis, joints, cables) goes into a world as one piece with Boards › Add robot. A changed project is named when the world opens; Update brings the robot along keeping where it stands, the cables and joints made to the world and the values changed on it in the world (bold and dotted, Revert to source puts them back). Boards placed on their own follow their projects too. Several robots run their own code in one world. Motors, batteries and modules are bodies of their own in the assembly even with a footprint on the PCB.
- **Project map:** File → Project map shows a folder's projects, worlds, parts, analyses and recordings, with the worlds each project is used in as a robot or a board and whether that use is up to date. Saving a project names the worlds that use it.
- **Interface:** notifications with Undo and a bell instead of questions; Undo says what it undoes; long right-click menus are searched by typing, and in the World Shift+A or a right-click on empty room opens a searched Add menu; every right-click menu in one order; dragging a number field's label changes its value; two or three short choices side by side, yes/no settings as switches; several objects edited at once; Add component first; an arrow beside Run with its options; Tab moves from field to field in the inspector; the left rail and the card headers work with the keyboard and a screen reader; Analysis and Beginner workspaces (words beside the icons).
- **Brushes:** the track brush turns a line drawn on the floor into a smooth line-following tape; scattering strews boxes, stones or posts none touching another; [ ] and Shift+wheel are the brushes' shared controls.
- **API and headless:** circuits built through the API (`circuit.new`, `circuit.edit`); sketches compiled with arduino-cli (`firmware.build`); designs optimised (`experiment.optimize`: CMA-ES, Bayesian, Pareto); a run told in a few lines (`analysis.summary`); a real recording beside the simulation (`analysis.compare`); projects read as diffs in git; a versioned observation schema, task files, remote MCP; robots and the project map (`world.links`, `project.map`); mistyped fields refused and close names suggested; ESP32, Pico and STM32 code in the headless tool.
- **Learning:** domain randomization at reset (mass, friction, sensor noise, action latency), a training run's record and chart (`TrainingLog`).

### Fixes

- A world built with `world.edit`, snapshot and restored had its cables doubled (2 → 4, an RC circuit's 3 → 6) and its circuit's values changed; the steps before the edit were taken again.
- A single-beam range sensor read a distance below its least range as valid; `sensor.add` took a least range above the most, negative distances and out-of-range counts, silently clipped.
- A sensor added with `sensor.add` was lost by the next `world.edit`.
- The outside review's other findings: motors driven through the API run at their datasheet speed, mistyped fields are refused, a name not found is answered with the closest.

### Physics

- **Joint chains as one system:** joints joined through their bodies (a robot's arm, a chain of links, a weight hanging from light links) are solved as one system each pass. A weight hanging from two 10 g links opens their hinges 0.004 mm at every ratio from 1:1 to 100 000:1; before, it opened them 8.8 mm at 1000:1, and 17 000:1 broke the solver. Closed loops such as a parallelogram linkage or a shaft in two bearings are solved too.
- **Wires stretch and break:** a pulled wire first straightens its curl, then its copper carries the load: it flows, hardens and breaks at its elongation at break, and its circuit opens. Once the wire is straight, the rigid solver carries its pull, so a thin wire holding a heavy load is solved stably. 30 cm of 22 AWG wire breaks at 71.6 N, stretched 45.7 %. The permanent stretch stays. A 2 kg weight the wire holds still breaks it when dropped 25 cm.
- **Mesh regions:** a region made from a model's chosen faces bends, and the rest stays rigid. The physics splits the model into the rigid pieces the region separates, measures the band between them from its faces (thickness, length, width, fold line) and bends it as a living hinge. The API has `region.list` and `region.set`; choosing the faces in the part editor comes in 0.12.
- **The profile shows the solver's inside:** `sim.profile` gives the rigid solver's phases apart: the collision's bounds and contacts, the constraints' setup, the solver's passes, relaxation and the joints' loads. It also gives the substep count and the flexible bodies' own work.
- **Vapour's mass balance checked:** under a lid, every gram of the water is somewhere at every step: in the glass, as vapour or mist, on the lid, dripped back or mixed into the room. The total holds to the last microgram.
- A soldered wire end came out of its pad like a plugged one; now it holds, and a wire pulled too hard breaks.

## 0.10.0 — 1 December 2026 (Early access)

**AI and headless: an agent sees the whole simulation, runs experiments on it and gets machine-readable results and reports, without the app.**

### New

- **An experiment and its report without the app:** `experiment.run` runs a designed experiment over the API (factors, seeded repeats, every metric judged by its criterion and set beside theory), `analysis.run` records a run as the render does, `analysis.video` writes its replay as a GIF (shadows, each frame's time, a fall seen from the side) and `analysis.export` one HTML page with the verdict, every run, the video and the charts; each experiment also writes `junit.xml` for CI. New measures: a moment (`time <= level`), a period, a tilt. `python/examples/paper_drop.py` does the A4 paper drop this way in about 13 s.
- **Snapshots and pushed events:** `sim.snapshot` keeps a run and `sim.restore` brings it back to the bit (the boards' firmware, the circuit, the physics), to try another way from the same point; `events.subscribe` pushes the run's events while steps run instead of being polled.
- **Everything a render computed, through the API:** the reports (motion, joints, contacts, fatigue, spectrum, energy, power), every channel, a picture of the replay at any moment with stress, fatigue, temperature or speed painted on, the temperature and stress fields, the LiDAR scans, the flow's frames and the events, each with a permanent code; `sim.profile` says which solver holds a run back.
- **Pictures and data without a screen:** `render.frame` gives colour, depth, class and object masks and point clouds, with the light's side, the exposure and shadows; image datasets with varied light and colours are written for COCO and YOLO; point clouds as PCD and ROS `PointCloud2`; a world is built and edited through the API; the headless tool runs in a container, with Modbus TCP and OPC UA.
- **Open benchmarks:** `benchmarks/` checks free fall, a pendulum's period, a PLC-driven hydraulic cylinder and the paper drop against theory on every CI run (free fall within 0.005 %, the pendulum within 0.1 %).
- **For AI assistants:** the MCP server gains `run_experiment`, `save_state`, `restore_state`, `solver_profile`, `run_analysis`, `plot_channels`, `render_replay`, `replay_video`, `export_report` and `analysis_report`; a guide page ([15. AI agents](15-ai-agents.md)) shows the tools beside the API and a whole experiment without the app, and the site gives `llms.txt` for language models.
- **Living hinges:** **Add component → Living hinge** gives a box part thin bands of its own material to fold at (a box and its lid, a clip, a tray): each band bends, yields and keeps part of its fold, tires with every fold and tears past its elongation at break (a 0.4 mm PLA band at 26°; polypropylene folds flat without tearing). The card gives the band's stiffness and limits and, while running, each band's fold, strain, set, folds and fatigue; the API reads them (`hinge.get`) and an experiment measures them. Polypropylene joins the materials. Picking the band on the part in the part editor comes next.
- **The render:** a catalogue of result kinds with seven new ones and a report of them (HTML); fatigue damage in 3D; a thermal map; a loading screen with its log; the cameras' pictures and every sensor in the replay (LiDAR points and rays, line sensors' spots, a card of readings); a flow section to place where you want, readable as a flow; the air of what flies, in a box that follows it.

### Fixes

- A Modbus TCP module answers while the simulation is busy: its server waited on the shared thread pool and could keep a master past its timeout.
- An experiment's moment no longer depends on how finely it is sampled (a body's state is dated by when the physics computed it).
- A flexible body is one body in the render's reports; its pieces were rows of their own and the joints between them were listed as joints.
- Replay pictures and videos of many bodies are as fast as of one.

### Physics

- **A falling sheet falls as it does:** a thin plate joined to nothing (a sheet of paper, a card, a loose plate) no longer only drags through the air. Andersen, Pesavento and Wang's (2005) falling-plate model, in three dimensions, gives it lift from its travel and its turning, drag by its angle and the air it carries: it flutters or tumbles. An aluminium plate falling in water flutters within 11 % of its measured speeds. The **A4 kâğıt düşürme** template (A4 paper drop) comes down 1.5 m in about 1.6 s.
- **It lands on its air:** as a plate nears the floor or a table, the air under it is squeezed out past its edges (Reynolds' thin film, solved over the face). A sheet falling flat does not strike the floor but is pushed with at most 3.5 times its weight, where the report used to show a 153 g impact. It sinks the last half millimetre by Stefan's law, and a sheet pushed sideways skates 1 m on its air.
- **Paper bends:** the template's sheet is a flexible plate 0.1 mm thick that flies as one sheet. Where its corner meets the floor it bends, and the blow is a tenth of a rigid sheet's.
- **The temperature inside a part:** a part whose material and shape ask for it (a plastic part, a long thin metal one) is a grid of cells over its own solid, not one temperature. Heat enters where it comes in, the far end warms late, and each joint weakens with the temperature of the cell it sits on.
- **A plate's stress cell by cell:** a flexible plate keeps every cell's stress, and the render's stress view colours the plate cell by cell.
- **Propellers push the render's air as thrust discs:** propeller tips at 90 m/s set a tiny step for the whole flight and overflowed the air. The PS5 plane's 7 s flight is now stable, in 5.9 cm cells.
- A body nothing holds no longer falls asleep in mid-air: a sheet sinking on its air cushion froze half a millimetre above the floor.
- A flexible plate drawn thinner than a millimetre bends at its own thickness: a 0.1 mm sheet bent a thousand times too stiffly. A flexible body's pieces judge their blows against the whole body's weight.
- A thin sheet's buoyancy is its own volume's: paper's was ten times too large.

## 0.9.0 — 1 December 2026 (Early access)

**Accuracy and visibility: every failure shows, every input is checked, the documents use the app's own names.**

### New

- **One fault model:** a part of the circuit that burns out, a cable that breaks, a PLC in STOP or FAULT, a machine that faults, a joint or a part that breaks and a solver that stops all go the same way: written to **Events** as a failure, marking their object until the next run (a burnt part is charred, any other failure pulses red; the scene tree and the inspector say why), listed in **Problems** under **Failures in the run**, and stopping time at every failure when **Pause simulation on fault** is on. Through the API the same failures come as `failure` events with their area (`circuit`, `cable`, `machine`, `mechanics`, `vehicle`, `solver`), and `sim.status` lists them as `faults`.
- **The event list, sorted:** each line's dot tells its kind; buttons above the list show or hide each kind with its count, the lines group by source and a box searches them; a failure's line selects what failed.
- **Every number box reads the same way:** a number, arithmetic, an SI prefix in electrical units ("4k7", "100n", "3V3") and the unit after it; a point and a comma are both the decimal separator and there is no thousands separator. A value that does not read, an infinite or absurd one, or one outside the box's range is never taken silently: the box says why ("At most 50 m.") and the value is not pulled to the limit; while you type the box shows how it reads ("= 4.7 kΩ").
- **PLC and HMI checked before they run:** a PLC program that does not build and a panel element bound to a variable its PLC's program does not have (a typo such as "Sicaklk") are listed in **Problems** under **PLC and HMI**; the HMI designer suggests the nearest name. Saving a program that does not build asks first.
- **Undo in the sub-editors:** the dimensioned sketch, the footprint editor and the part creator take back every change (Ctrl+Z, Ctrl+Y) and ask before closing with unsaved changes.
- **New in the render:** pins that give a point's value in every frame; result slots, and measuring with cursors, FFT and a second axis in the charts; the flow's streamlines, a speed section and the liquid's pressure on the parts; one colour scale for stress, temperature and cable current (range, logarithmic, threshold); PNG, PNG sequence, GIF and MP4 with Windows' own encoder; the next render's estimated time; the radio and the physical cables recorded too, and a list of what is not recorded.
- **The unit asked at import:** STL, OBJ and PLY carry no unit, so the unit is asked before the import, the resulting size is shown and an unusual size is warned about.
- **The collision shape in numbers:** the inspector gives the volume of the shape the physics collides against the model's, and the box a headless run uses.
- **Where each feature stands:** the validation page lists every feature as validated against references, tested for function, or experimental; experimental features carry a tag in the app.
- **Acceptance criteria in experiments** and measuring by the API's names (`machine:`, `pin:`, `pose:`); in the headless tool `ping`, `sim.status` and `sim.cancel` while a step runs.
- **For AI assistants:** an MCP server (`python -m robotwin.mcp`) offers RobotWin to an AI assistant as an engineering tool: it loads a world, steps it, reads its sensors (a camera's frame comes back as a picture), drives its actuators and reads its events and faults. The API opens the World page's 27 ready-made worlds by the app's names; `hello`, experiment reports and batch runs record the version, the commit and the system.

### Fixes

- A typed value is never taken silently: "abc" in a resistance no longer becomes 1 kΩ, and "∞" and "1e308" are refused everywhere.
- In the app a machine's or a PLC's fault was only a warning and a broken joint did not mark its object; both are failures now.
- What a camera sees no longer depends on the computer's speed or the graphics settings: each frame is taken on time and drawn at one quality.
- The code editor never writes over a file it cannot read (binary, or not UTF-8).
- The World's event list follows its newest line while it shows the end, and stays where it is when scrolled up to read.
- Pressing Run no longer freezes the window while a sketch builds; the first-robot guide no longer gets stuck; the ladder editor's comments can be typed while the world runs.
- API requests apply all or nothing, parameters are finite numbers only, and errors come in English with a stable reason.
- Files older versions saved: every example world and project as 0.8.0 and 1.7.0 saved them is opened and run in the tests.

### Physics

- **A hundred runs alike, bit for bit:** a scene using every computation spread over several cores (islands, the contact search, cables, liquids), run a hundred times, ends in the same whole state every time.
- **Strong gravity:** a slide, a stopping distance, a stack of cubes, a pendulum and a steel ruler are compared with theory at 1, 10 and 100 g; at 100 g the results are those of 1 g (the pendulum's period within 0.03 %, its hinge opening 4.6 µm).
- **A hundred-gear train:** 100 gears of 20 and 40 teeth in turn, each mesh 98 % efficient: the last gear turns at the product of the ratios (within 10⁻⁵), the motor pays the load's torque over the meshes' efficiencies (1/0.98⁹⁹, within 0.01 %), and the train runs steady.
- **An unbalanced rotor:** a disc carrying 10 g 50 mm off its axis shakes its frame on a sprung, damped slider within 0.5 % of forced-vibration theory; at resonance the motor's work equals what the damper takes within 0.05 %.
- **A floating hull:** a hollow PLA hull carrying 100 g floats 1.8 mm shallower than Archimedes says (22.3 mm, theory 24.1); tipped 10° it rights itself with its load on its floor and capsizes with the load on top of a post.
- **A fan cooling a circuit:** a propeller turned by a motor sends 9.2 m/s of air over a 10 Ω 2 W resistor beside it; in a minute the resistor warms 81 K instead of still air's 97 K, and 81 K in a draught of the same speed.
- **Two boards, one motor:** two Unos on their real firmware, each on one input of the same DRV8833 channel: one's PWM runs the motor, and once the other adds its own the bridge alternates brake and coast and the motor stops.
- **Latency measured:** experiments have a new metric, `latency:source@level -> source@level`, the time from a cause rising through its level to its effect rising through its own. On a Uno loop the code takes one step, the driver 1.37 ms, the motor's current 1.9 ms and the motor 19 ms to half speed, the same at every edge.
- **Mesh quality:** every stress result writes its mesh's aspect ratio, scaled Jacobian and the curved elements' Jacobian ratio; where elements are badly shaped it says how many and where the worst one is.
- **The air's grid:** the air solved over time writes in its notes the cell size, how many cells the smallest part spans, the boundary layer and y+; it warns when a part is under four cells wide and when the cells grew to fit the budget.
- **A liquid's pressure map:** how a liquid presses on a part is kept on its surface cell by cell, two particle spacings wide, and recorded by the render. A glass with 3 cm of water reads ρ·g·H on its floor within 3 % from its middle to its rim, and its cells carry the water's weight within 0.2 %.
- **Joined bodies of very different masses:** measured, and given on the mechanics page as a limit. A weight hung from 10 g links opens the joints 0.9 mm at 100:1 and 8.8 mm at 1000:1.
- **The models' assumptions:** the physics pages say what differs between the headless build and the desktop, and that bodies that are not wings only feel drag in the air (falling paper falls flat instead of fluttering).
- **Fixes:**
    - Motor drivers made energy: the switch resistance had the wrong sign, and a 12 V bridge gave a 10 Ω load 15 V. The output now falls with the current; motors' speeds and currents change a little.
    - A DRV8833 with both inputs LOW braked; as its datasheet says, it now coasts, and brakes with both HIGH. An L298N now drops 1.4 V of saturation plus 1.15 Ω (its datasheet's 2.55 V at 1 A and 3.7 V at 2 A).
    - Gear trains gave under load: in a 100-gear train the last gear fell 12 % of its turn behind in 2 s. Gears joined through a body are now solved together; the gap is 0.2 %.
    - Joint springs damped by themselves: a 10 Hz sprung frame swung 14 % short at resonance. The damping now comes from the damper alone.
    - At 100 g with a 1 ms step a stack of cubes fell through itself; a scene is now solved on its own gravity's clock.
    - Joints bled energy: a frictionless double pendulum lost 87 % of its swing energy in a minute, now 20 %.
    - The render's stress solution took a joint's moment at two points: a cantilever welded to a wall read 33.5 MPa at its root (theory 14.2), now 14.13 MPa.
    - Round parts' stress meshes kept thin elements on their surface (2.4 % of a sphere's); none now, and the surface stays round.
    - A NaN or absurd size, mass, place or gravity broke the world; it is now replaced where it is read by the part's own value and listed in Problems. A part with a mass of 0 takes the automatic mass everywhere.
    - A glass's pressure map merged mirrored cells and read 500 Pa in the middle of its floor (ρ·g·H 294), and the corner's upward push was lost. The floor now reads 286–297 Pa from its middle to its rim.
    - A vehicle's MPU-6050 read the acceleration twenty times over in one slice of twenty; it now reads the acceleration over the mechanics' own step.
    - A PET bottle that burst took off from its nozzle on 6.5 kN: the tear was taken for a nozzle grown to 30 % of the bore. A vessel now empties sideways through a tear in its side wall; a bottle burst at 10 bar falls over on its pad instead of taking off.

## 0.8.1 — 1 December 2026 (Early access)

**Urgent fixes: safety, security and data loss. Every bug the independent review of 0.8.0 reproduced in headless runs is fixed, and each is held by a test.**

### Fixes

- **A PLC's outputs in STOP:** a PLC that fell into STOP on a fault kept its valve's output on between scans, and the cylinder ran to the end of its stroke. A PLC that is not running now holds every output off in every step, and clears its Modbus coils and OPC UA variables.
- **Machine faults:** a PLC in STOP, a compile error and injected faults went unseen in headless runs and in the API. They are now failure events, their object is in `failed`, `--run` ends with code 5 and an experiment counts the run as failed.
- **The automation API:** a file that was not a world brought the server down; every error is now an answer. The server asks for a token by default, reads and writes files only in its workspace, bounds lines, batches, steps and clients, and closes a web page's request unread. The ROS bridge's command topic runs a short list of methods.
- **Undo in the World:** only part of the document came back (mates, the HMI, layers, the room light did not), and a board deleted and brought back came without its circuit and code. The whole document comes back now, the boards' circuits and code with it.
- **Backups and settings:** two projects of one name in different folders shared one backup history; each document has its own now. Settings, panel layouts and workspaces cannot be half written; a file that does not read is kept aside before anything writes over it, and the app says so.
- **Prompts:** Enter pressed "Delete" in delete prompts. A destructive button is never the default now; Enter presses Cancel.
- **ESP32 isolation:** when its sandbox could not be set up, a sketch could run inside the app in silence. The event log now always says where a sketch runs, and the sketch of an untrusted file from another computer never runs without its sandbox.
- **Updates:** the installer was checked only against the hash its own release gave. Releases are signed now, and the app runs an update only after checking the signature with the key it carries.
- **Logo:** the title bar's logo vanished on light themes; it is the same in every theme now.
- **Supply warnings:** named their part twice.

### New

- **Step order check:** the render repeats the run's start with the coupled solvers' order reversed and measures the difference; with the time-step check on as well, it gives the order's effect as a share of the step's.
- **A PLC's I/O readable:** `machine.get` and the render's channels give I0–I7, Q0–Q7 and the scan count; `machine.get` also says why a PLC is in STOP.
- **CI on Linux:** the core's tests, the headless tool and the Python client are tested on Linux too; the documented Python test command runs every test.
- **Bug report template:** the version, the system, the expected and actual result, the logs; the headless tool, Python and ROS as components.

### Physics

- **A buckled beam bows out:** a beam held at both ends that heats past Euler's load takes the length it gained into a bow along its first mode. The bow is drawn, its bending adds to the stress, and it straightens as it cools. A 300 mm steel strip at +30 K bows 3.35 mm at its middle (theory 3.41 mm).
- **Plates grow with heat:** a flexible plate grows by α·ΔT both ways with its temperature, and its clamped edge grows with it. Held at both ends it cannot grow and carries the thermal stress.
- **Condensate runs down a slope:** a drop on a part slides once its weight overcomes its contact line's hold, and takes up the drops in its way. A sloped lid drips off its low edge; the film on a glass's wall runs back into the water. The drops show in the World view and in the render.
- **Dew from the room's own moisture:** a part below the room air's dew point gathers its moisture with no liquid in the world (a cold can sweats) and takes its latent heat; above it the condensate dries. With no liquid in the world a falling drop starts a new one.
- **Turbulence finer than the particles:** liquids carry the damping of eddies smaller than their particle spacing with Smagorinsky's model; sloshing water settles more as it really does.
- **Fixes:**
    - A 200 mm hydraulic cylinder read 206.38 mm at its end. Its end caps are now a hard stop; the position stays within the stroke, and how far it went past is a quantity of its own (`over`).
    - Whether the steam's lid dripped hung on a billionth of a kelvin; on Linux it never dripped. A splash under the lid was taken for the water's surface. The vapour now leaves the water's surface.
    - The pendulum, the flexible bodies and the steam template are compared on every platform with the traces recorded on Windows.

## 0.8.0 — 30 November 2026 (Early access)

**The first early access release: flexible bodies, steam and liquids' heat, a real lifting line; the Raspberry Pi Pico, STM32 and Bluetooth; comparisons with reference programs; a quick setup at the first start.**

### New

- **Early access:** versions are now numbered 0.x; this is the first release after 1.7.0. The app shows "Early access" beside its version, and the updater counts the releases published as 1.0–1.7 as older.
- **Flexible bodies:** beams, plates that bend both ways, rods, thin tubes that ovalise and buckle, curved bodies such as arches and cylindrical panels, and wings bend and twist as the real parts do; stress, yield and permanent set, thermal growth and buckling, a bimetal strip. New template: **Flexible bodies**.
- **Liquids and steam:** a liquid has its own temperature; its viscosity and density follow it; it evaporates and boils where its air's pressure says. Steam rises into the room, turns to mist, condenses on cold surfaces and drips back; **Overlays → Vapour density** shows what cannot be seen. New template: **Steam: boiling water and a cold lid**.
- **Flight:** wings on a real lifting line (within 0.5 % of Glauert's solution, compared with AVL); a flexible wing bends under its own lift; the motor glider's flight board levels its wings with the rudder.
- **New boards:** the Raspberry Pi Pico and Pico W (second core, PIO, I²C, SPI, LED strips, Bluetooth), the STM32 Blue Pill and Nucleo-F401RE; the Uno reads its inputs at their own cycle.
- **Bluetooth and networks:** BLE on the ESP32 (NimBLE and Bluedroid), Bluetooth Classic and BluetoothSerial, the HC-05 / HC-06 module, Bluepad32 gamepads; an internet server in the world (MQTT, HTTP(S), NTP, DNS, TLS); metal bodies shadow radios.
- **ESP32:** flash that outlives a restart with LittleFS, SPIFFS and Preferences, WiFiManager, FastLED, WebServer, HTTPClient; all of MCPWM; RSA, SHA and AES on the emulator; a sketch the fast mode cannot build runs in the hardware-compatible mode by itself; a third-party library table.
- **Ambient sensors:** NTC, LM35, TMP36, LDR, PIR, microphone, IR obstacle, reflectance and soil moisture sensors read what they measure from the world itself (heat, light, motion, sound, liquid).
- **Analysis:** fatigue (rainflow and Miner's sum), natural frequencies, machines, beams, liquids and flexible bodies in the render's channels; FMI 3.0 and a circuit exported as an FMU; a hydraulic cylinder, valve and power unit; a mask test and a reference trace on the oscilloscope.
- **Validation:** the same scenarios in MuJoCo, PyBullet, ngspice, KiCad's DRC and AVL; 184 measurements against theory; a long-run check of the templates and a memory soak of the app.
- **Use:** a quick setup at the first start (language, theme, interface size, guide); favourites and recent commands in a palette that understands sentences; "Commonly used" and "Modified" in Settings; a start page that uses the window's width, with examples and recent work as cards; workspaces; quick fixes in the Problems panel.
- **Large scenes and security:** a thousand-object world opens and runs, the solvers spread over the cores, copies of one board share their memory; permissions and signatures for plugins, a trust prompt for code in files from elsewhere, ESP32 sketches in a sandboxed process.

### Physics

- **Flexible bodies:** boxes, plates, rods, tubes and wings bend and twist as the real parts do. A plate bends both ways, a thin-walled tube ovalises and buckles, curved bodies (arches, rings, cylindrical panels) rest on their own arc. Stress, yield and permanent set are checked as they run.
- **Heat and flexible bodies:** a beam grows with heat, carries thermal stress when both ends are held and buckles at Euler's load. A bimetal strip curls by Timoshenko's curvature; materials soften with temperature.
- **Liquids' heat:** a liquid takes heat from the parts it wets, and its viscosity and density follow its temperature. It evaporates as measured pools do and boils where the air's pressure says (water at 93.4 °C at 2000 m).
- **Steam:** vapour rises into the room, shows as mist where it mixes with the room's air, and condenses and drips from a cold lid. **Overlays → Vapour density** shows the clear vapour too. New template: **Steam: boiling water and a cold lid**.
- **Wings:** a real lifting line, within 0.5 % of Glauert's solution; a flexible wing bends under its own lift. The motor glider levels its wings with the rudder.
- **Radio shadows:** moving metal bodies shadow radios where they are; copper, lead and invar count as metals too.
- **Fixes:** a block sinking onto a glass's floor was thrown out by trapped water; fixed parts' screws hung in the air; a plate's recording replayed flat.

### Fixes

- **Toolbar and label:** on the World and Circuit pages the run group moved as the time changed; a selected part's label hid under the view cube and the tool strips.
- **Board:** the DRC missed four things KiCad finds (unconnected copper, silkscreen overlap and edge, references over pads); exported references moved; every copy of a board filled memory on its own (25 copies: 1.7 GB → 0.37 GB).
- **Circuit and supply:** a BJT's saturation current did not follow its temperature; a supply hovering on its limit logged every crossing, a servo every move; supply warnings named their part twice.
- **Materials:** brass and zinc parts were simulated as PLA; LED colours written in capitals were not recognised.
- **Pictures:** skies came out beige in moving pictures; every detail in [CHANGELOG.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/CHANGELOG.md).

## 1.7.0 — 26 November 2026

**A big release: an English interface, our own GPU renderer, the ESP32 emulator, mechanisms, the PLC and industrial cells, KiCad and FMU bridges.**

### New

- **Language and look:** the app starts in English, Turkish is one click away (Settings → General → Language), and more languages come as packs. A gallery of 16 themes and your own, accent colours, readable text in every theme. Settings in categories with search, changeable shortcuts, settings export and import. Backups per document and earlier versions one click away.
- **Speed:** every 3D view is drawn by our own GPU renderer (sun shadows in three cascades); simulations run on their own thread; the splash comes at once and the first window opens in 712 ms instead of 1174 ms. The performance overlay says which solver holds a world back.
- **ESP32, two run modes:** the fast mode (the sketch compiled on the PC) and the hardware-compatible mode, where **our own Xtensa LX6 core** runs real ESP32 firmware on both cores: UART, I²C, SPI, RMT (WS2812), PCNT (encoders), MCPWM, DAC, touch, deep and light sleep, watchdogs, Wi-Fi station and soft-AP with the firmware's own lwIP. The two modes were compared template by template. The fast mode has ESP-NOW, and warns when a sketch holds more memory than a real ESP32's heap. Building and uploading for real boards too.
- **Arduino Uno:** Registers and Timeline (logic analyzer) tabs in the debugger; the UART's TX and RX pins bit by bit; a bit-timed SPI master (an MCP3008, say); an Arduino compatibility matrix.
- **NeoPixel (WS2812B) strips** in circuit and world, with real firmware.
- **Mechanisms:** gears, pulleys, GT2 belts, bearings whose friction follows the load, shafts, lead screws, racks, backlash and belt stretch, springs and dampers in joints. Stepper motors with A4988, DRV8825 and TMC2209 drivers; an Arduino Z-axis example.
- **Robotics:** kinematics of the arms and wheeled robots you build, speed and position PID tuners, arm path and load checks. URDF and xacro import; a ROS 2 bridge (rosbridge: clock, joint states and commands, mobile robots; the world's LiDARs, IMUs, cameras, GPS and compasses publish to ROS too; the FollowJointTrajectory action for MoveIt).
- **Industrial cells:** a PLC running Structured Text (IEC 61131-3) with its own function blocks and functions, arrays (of more dimensions too), structures, enumerations, VAR_IN_OUT and STRING. A ladder diagram editor, an HMI operator panel, station cycle time and bottleneck. Modbus TCP and RTU (server, client, remote I/O) and an **OPC UA server and client** (UA_READ, UA_WRITE). Pneumatic cylinders, 5/2 and double-solenoid valves, compressor, air tank, vacuum ejector; photoelectric sensor, limit switch; equipment fault scenarios.
- **Circuit:** AC analysis (Bode), manufacturers' SPICE models, UART/I²C/SPI decoding and math channels on the oscilloscope, switching regulator modules, batteries from a value, line fault injection, pins damaged by heat, **FMU models** (FMI 2.0 co-simulation), **opening KiCad schematics** (connections identical to kicad-cli's).
- **PCB:** manufacture and test checks (DFM/DFT), differential pairs and length matching, an enclosure check, a Gerber cross-check, a layout imported back from KiCad, what the schematic's changes did to the board, a bill of materials with sourcing and costing.
- **Part and Montaj:** dimensioned sketches, parameters and formulas, assembly mates, a 3D print check, STEP and IGES (Open CASCADE).
- **Measuring and validating:** sensor logs and failure scenarios, temperature's effect on sensors, attitude fusion experiments, experiments with confidence intervals and Python, conservation and time-step convergence checks, each model's limits shown with its part.
- **Project check:** what a project needs that this computer lacks; parts keep their identity when renamed; design alternatives.

Every detail and fix: [CHANGELOG.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/CHANGELOG.md).

## 1.6.1 — 24 November 2026

**The tabs at the top: scrolling, pinning, a full list and file names.**

### New

- **Working with many tabs:**
  - When the tabs do not fit, the strip scrolls with the mouse wheel and with arrows that appear. The active tab is always brought into view.
  - The **▾** button lists every open tab, the ones out of view too.
  - Right-click and **Pin**: the tab stays at the left with a pin where the close button is. A middle click and the bulk closes leave it open, and the file opens pinned next time too.
  - **Ctrl+Shift+T** opens the closed file again.

### Changes

- **A tab shows its file's name:** a saved project or world shows its file name instead of the title stored inside. For example, "osiloskop test.rwproj" no longer shows as "New Circuit". **Save as** gives the document that name inside too (the Part page already did).
- Two tabs of the same name are told apart by their folder, two new documents by a number.
- Unsaved changes are a dot where the close button is, instead of a "•" added to the name. The close button comes back under the pointer.

## 1.6.0 — 24 November 2026

**Debugging: follow Arduino code line by line; when the board stops on a line, the circuit and the world stop at that instant too.**

### New

- **Breakpoints, steps and variables (Arduino Uno / Nano):**
  - Click a line number on the code page to put a breakpoint on the line.
  - When the board reaches it, it stops. The circuit simulation or the world stops at the same simulated instant, so you see the code, the voltages, the cables and the parts at one moment.
  - Go on with **Continue** (F5), **Step** (F10), **Into** (F11), **Out** (Shift+F11) and **Stop at line**.
  - The **Variables** tab shows your code's global and `static` variables with their types and addresses. The values also refresh while the board runs; changed ones are shown in colour.

  Details: [4. Code](04-code.md#debugging-breakpoints-steps-variables).

### Fixes

- **The Uno's clock ran ahead of the circuit's:** the cycles that ran over at the end of each time slice piled up (about 0.05 % fast). The program now runs to the cycle that belongs to the slice's end time; after one simulated second it is at exactly 16 000 000 cycles.
- **A running world stood still while its page was out of view:** on the code page the world said it was running but did not advance at all, and its serial output stopped. It now keeps running in the background; the 3D view catches up when you go back to it.

## 1.5.1 — 24 November 2026

**The Arduino compiler comes with the installer; an interactive guide gets your first robot running in 5–10 minutes.**

### New

- **The Arduino compiler comes with the installer:** arduino-cli, the Arduino AVR core and the library list are installed with the app. Uno / Nano code builds right after installing; there is nothing else to install. You can pick an arduino-cli of your own under **Settings → Compilers**.
- **Your first robot, an interactive guide:** offered on the first start; **Start** and the **Help** menu open it again. The steps:
  - open the ready servo arm;
  - change its Arduino code and load it onto the board;
  - watch the arm move;
  - measure the current in **Cables and measurements**;
  - save.

  At each step the card shows what to press and notices by itself when you have done it. The card's button does the step for you. Details: [1. Getting started](01-getting-started.md#your-first-robot-an-interactive-guide).

### Fixes

- **A heavy simulation kept the rest of the app waiting:** a world or circuit that needs more than a frame's time filled every frame. While it ran, saving code, autosave, the rail, sensor views, panel-layout saves, the guide's checks and the automation API all waited (the line follower, running at 0.7× real time, was one such world). Now, once that work has waited 0.2 s, the next frame gives the simulation only a sliver and the waiting work runs. A heavy simulation runs about a tenth slower; light ones run as before. The line follower's world draws 49 frames a second instead of 36.
- **Snapshot, benchmark and self-test runs wrote into the user's settings:**
  - they saved their own window placement (off screen), panel layout and recent files over the user's;
  - documentation screenshots showed the user's recent files and backups.

  Runs from the command line now start from the default settings and save nothing.

## 1.5.0 — 24 November 2026

**The rail, Part and Assembly redone: all of a robot's parts in one place, and the Assembly follows its project. Arduino libraries on the ESP32, PCBs of up to 32 layers.**

### New

- **The rail in three groups:** **ELECTRONICS** (Circuit, PCB, Code), **MECHANICAL** (Part, Assembly), **TEST** (World).
  - Home no longer looks like a step of the flow; it is with the tools at the bottom and on the logo at the top left.
  - Assembly has its own mark.
  - Expanded (Ctrl+B), every page says what it is for and its status.
- **Model is now Part, and one file holds as many parts as you like.** Every top-level object is a part. **Send to assembly** makes each part a body of its own:
  - The parts arrive arranged as modelled, beside what is there, touching nothing.
  - Sending a changed part again updates it where it stands; its own origin and joints stay put.
  - Deleted parts are offered for removal from the Assembly; separate parts inside each other get a warning.
- **The Assembly is the robot itself:**
  - Setting it up asks which projects go in and how: **With PCB** (the soldered board plus separate motors and batteries), **Without PCB** (every part separate) or **Automatic** (automatic).
  - Several projects can share one Assembly side by side, and the Part page's parts can come too.
  - It is saved with its project (**Ctrl+S**).
  - An orange **ASSEMBLY** badge and a **Run the assembly** button set it apart from the world.
  - Details: [6. Assembly](06-assembly.md).
- **The Assembly follows its project:** each time it opens, circuit, PCB and code changes come in.
  - New parts are added, removed ones removed, changed parts and code updated where they stand.
  - Where you put things, the joints you made and your own cables are kept.
- **Robot examples are real vehicles in the Assembly:** the obstacle-avoiding and line-following robots are built from real parts:
  - a chassis, wheels on the motor shafts, a ball caster;
  - the board, battery and modules on the deck without touching;
  - in their own arena, on their own code.
- **Environment to try it in:** try the Assembly in a workshop, on a line track, or in an obstacle or ramp field.
- **Arduino libraries on the ESP32:** the installed libraries a sketch includes compile with it, with their own dependencies. The libraries tab searches for the ESP32 too.
- **PCBs of up to 32 copper layers**. The board set-up window gives the least thickness the stack needs.
- **The line-following example uses real optical TCRT5000 modules** (IR LED, phototransistor, LM393). In its Assembly it follows the oval track on real wheels: a lap in 8 seconds, at most 22 mm off.
- **World on the rail while an Assembly is open** now goes to a test world instead of showing the Assembly again.

### Fixes

- **Sensors were blind in headless runs and in the render:** the world's sensors (line modules, cameras, LiDAR, GPS, encoders) were built only when an IMU was in the circuit, so a render of a line follower saw nothing. They are now built as in the app.
- **A world made from an arena lost its start and its floor:** the oval track's start (its bottom straight) was dropped, and the floor looked dark grey instead of white to optical sensors.

- **The Assembly was a one-time copy of its project:**
  - Later circuit and code changes never reached it.
  - Renaming the project made an empty Assembly.
  - Two projects with the same title shared one Assembly.
  - Closing the app lost the assembly work.
- **Sending parts from the Part page jumped to the world page.** The parts landed on the circuit's board and started inside each other.
- **The code page listed an Assembly's board as a separate board.** "Edit board" in the Assembly opened a copy.
- **Robot examples opened an Assembly of scattered parts.** The start page also described a "Start" button that did not exist.
- **MSVC messages came out garbled on Turkish Windows** ("i�erme dosyas�").
- **Two `.cpp` files of the same name under `src/` overwrote each other's output.**
- **The board set-up window could run off small screens.**
- **Long status messages ran over the counts on the right.**

## 1.4.2 — 24 November 2026

**The code page works like a code editor: folders, loading onto any board, completion from the real headers and Arduino libraries. An adjustable AC/DC power supply and a part library in categories.**

### New

- **An explorer on the code page:**
  - **BOARDS** lists every programmable board of the project and of the open world, each with its own code folder.
  - **MY CODE FOLDERS** lists folders on disk: `Documents\RobotWin\Kod` and every folder you open from disk (e.g. an Arduino IDE sketch folder).
  - Folders take files and subfolders (`src/`); files and folders can be imported (drag and drop works too).
  - A folder can be saved anywhere as an Arduino sketch folder, exported as a zip, renamed and deleted.
- **Code loads onto any board:** the **Board** list holds every Arduino Uno, Nano and ESP32 of the project and of the open world. **Upload to board and run** copies the folder's code into the board, compiles it and runs the project or the world.
- **Multi-file sketches:** the main `.ino`, the `.h` / `.cpp` files next to it and `src/` subfolders compile together as one sketch, on the Uno / Nano and on the ESP32 alike.
- **Code completion** comes from the board's real header files: it opens after `.`, `->`, `::` and `#include <`, or with **Ctrl+Space**. It knows a variable's type: `kol.` lists the `Servo` members. The panel on the right shows the signature and a description. Opening a parenthesis shows the parameters above the line.
- **Libraries tab:** searches about 10 000 Arduino libraries. **Install and add** installs a library and adds its `#include` line; installed libraries can be removed. A header no installed library provides is flagged and the library that provides it is suggested.
- **Adjustable AC/DC power supply:** DC (CV/CC), AC (RMS voltage, frequency, phase) or AC on top of DC. On AC the current limit holds in both directions and the report gives true RMS values. Presets: 12 V~ 50 Hz, 24 V~ 60 Hz, 230 V~ mains, 12 V DC + 1 V ripple. Details: [8. Instruments](08-instruments.md#adjustable-acdc-power-supply).
- **A part library in categories:** every part has a main category and a sub-category (e.g. Passive → Resistor, Capacitor; Measurement & Source → Power supply, Signal generator), with part counts. On the **Library** page every part has a **Properties** table.

### Fixed

- **The servo-arm template's second arm spun around its own joint:** the firmware drove the elbow the opposite way to the shoulder across the whole range. The elbow now follows the shoulder at half range, in 2° steps.
- **Pin labels on module boards could name the wrong pins:** board prints were cached without the pin names, so a module with another pin order (or an edited pin map) could show the previous one's VCC / GND labels over pins that carry other signals.
- **The HC-SR04's front print was mirrored against its pins:** seen from the front, "Vcc" stood over the GND pin.
- **Simple world models:** the servo cable has three colours (brown GND, red V+, orange SIG); motors' A / B terminals are red / black.

## 1.4.1 — 24 November 2026

**The render's air is the real air; cables in a render are the simulated ropes; the circuit page's bottom panels can be moved, closed and opened in their own windows.**

### Changed

- **The render's air is the real air**, solved over the whole recording. The parts move as recorded and push the air with their own surface velocity; the world's wind blows in at the box's faces; the ground is a wall. With no wind and nothing moving there is no flow. Before, a 2 m/s "test speed" was blown at an assembly that stood still.
- **The air is shown as 3D smoke:** particles carried by the air leave short streaks along their velocity (blue slow, red fast). The flat cut plane is gone.
- **The wind-tunnel test** is a separate option with its own speed, direction (0° = +X, 90° = +Y) and elevation.
- **Stress for servos, motors and boards:** components are in the render's list; the ones something is fastened to (a servo carrying a second servo) are marked by default.
- **The circuit page's bottom tabs** (oscilloscope, multimeter, fault finding, Monte Carlo, board pins, serial monitor, events) work like the world page's panels:
  - resized by dragging their top edge;
  - closed, docked beside the drawing or opened in their own window;
  - buttons at the right of the strip float, place or close the picked tab, or fold the pane.

  Closed ones come back with **View → Circuit panels**.
- **The rail:** the project's stages (Circuit → PCB → Code → Model → Assembly) share the line; the world, a document of its own, sits below a divider.
- **Assembly explains itself** when the project's circuit is empty instead of opening an empty world.
- **A world's boards from the circuit page:** an empty circuit page lists the open world's Arduino / ESP32 boards; one click opens a board's circuit and code, and a template's built-in program becomes editable code.
- **Attach to a servo horn / motor shaft:** "… · mount on …" lays the part flat on the output; a long part such as an arm reaches out with its end over the pivot. "… · fix to … where it is" is the old behaviour.

### Fixed

- **Cables in a render stretched into long streaks:** they were drawn from the editor's layout, and the render did not lay them as ropes at all. Renders now simulate, record and replay the same ropes as the live world.
- **Parts and cables could be dragged in a render;** the render is for watching only now.
- **A saved render lost its air;** the air is written to the file now, with the cables.
- **Space and the arrow keys did not type in the render's channel search.**
- **A servo case read 10¹³ MPa:** mid-edge nodes moved onto the curved surface nearly folded some elements. Curved elements that would be distorted now stay straight, and loose bits not face-connected to the part are left out of the mesh.
- **A saved render showed the window's default settings** on the left; it now shows the ones it was computed with.
- **Stray probe badges and meter leads on an empty circuit page.**

## 1.4.0 — 23 November 2026

**Liquids flow with real physics; flow analysis at the real Reynolds number; every solver's deviation from theory on one page.**

### New

- **Liquids:** water, sea water, ethanol, milk, sunflower oil, glycerol and honey flow as particles. Each one's real density, viscosity and surface tension are used. A liquid presses on its container's walls with its real pressure; a container carries its water's weight, and a part dropped in water feels buoyancy. Water wets by material: glass very well, PLA less, PTFE not at all. Drops in the air are dragged by the world's air.
- **Glass and containers:** the **Glass (soda-lime)** material is drawn see-through, so water shows through a glass. A cylinder with a wall thickness (**tube.wall**) and a bottom (**tube.bottom**) becomes a glass or a bowl. **Mechanical → Liquids (real flow with particles)** adds a glass, full or empty, and a volume of water.
- **Glass of water template:** an ESP32 tips a glass held on a sideways SG90's horn by 90°; 193 ml of water pours into a bowl.
- **Water that looks like water:** the surface is built continuously from the particles. A thin sheet and a falling stream read as continuous. Fresnel reflection (clear looking in, sky at grazing angles), a sun highlight and drops streaked by a 1/60 s exposure.
- **Renders compute everything in full:**
  - the liquid is solved at the accuracy's physics step (0.1 ms on Hassas);
  - the pressure is iterated until the compression is under 0.2 %;
  - up to 40 000 particles are used (120 000 on Reference);
  - the replay draws a finer surface.
- **Open a saved render:** the render window replays a `.rwanalysis` without computing it again.
- **Flow analysis at the real Reynolds number:** a regularized collision with LES, and curved walls at their true position. Each result states how far to trust it: grid uncertainty (GCI), boundary layer (y+) and blockage.
- **Validation page:** **Help → 12. Validation** and the README list every solver's deviation from theory and benchmarks, with tolerances. For example: the Schäfer–Turek cylinder 0.8 %, hydrostatic water pressure 2.1 %, the dam-break experiment 4–8 %.

### Fixed

- **ESP32 boards sat idle in renders:** the render's runner had no sketch compiler. A render now runs the same firmware as the live world.
- **Sphere drag was 30 % high** (Re 20); it is now within 8–11 % of the standard curve.
- **A channel inlet delivered 93 % of its flow rate;** it is now a velocity boundary with the exact rate.
- **Help tables with many columns** squeezed their last column to one letter.

## 1.3.0 — 23 November 2026

**Cables run where a real wire can; joined parts no longer sink into each other; a PS5-controlled plane; rocket ignition along its real chain.**

### New

- **Cable routing:** each cable is laid along the shortest way between its plugs that touches no solid. A wire inside a closed body stays inside, and one that must leave goes out through a real hole. The automatic length is that run plus 10 % and 15 mm.
- **Real cable holes:** a shell wall marked with a cable hole is the frame around the opening, so wires and pushrods pass through the opening only. Size, height and offset can be set per side.
- **No tunnelling:** a fast wire cannot jump a thin wall in one step, and a wire drawn against a hole's edge slides back into the hole instead of through the wall.
- **Consistency audit:** when a run starts, the **Events** tab reports joined parts sunk into each other (a board with its pins in the floor), wires through solids, plugs inside other parts, and wires with no way between their ends.
- **Hollow tubes:** a cylinder can have a wall thickness. A rocket's motor sits in the body tube's bore on centering rings.
- **PS5-controlled plane:** a 1 m trainer takes off from a model airfield's runway and is flown with a DualSense, with stabilisation, failsafe out of range and a chase camera.
- **Live inputs replayed in the render:** controller, serial, USB, IR, conveyor and switch events are recorded with their times, and the analysis recomputes the run with the same inputs.
- **Welded parts as one rigid body**, **rocket ignition along its real chain** (igniter, grain heating, flame spread, erosive burning, real gas, nozzle separation, casing heating, countdown switch, parachute), **screws and glue as real physics**, **materials and finishes**, **movable panels**.
- **A tidier inspector:** it shows only what the object uses; a pressure vessel, a parachute, own air settings and behaviours appear when on (with **Remove**), the rest are under **Add feature ▾**.
- **Headless runs simulate the app's cables**, using the plug positions stored in the exported geometry file.
- **New templates:** enclosed rover (cable holes; an ESP32 drives a square), traffic light with a pedestrian button (ESP32), pendulum (period within 0.1 % of theory), PS5-controlled plane, solid-fuel rocket.

### Fixed

- **Wires went through walls:** 9 wires left the PS5 plane's pod through its side walls. From take-off to landing, none goes through a wall now.
- **Wires trailed moving parts by a step** (12 mm in a plane at 12 m/s), and they were damped against the world (a false pull of about 4 g in flight).
- **Rocket fins stood tangent to the body;** they now stand straight out.
- **Parts sunk into each other in the templates:** boards on their pins, a battery inside a servo, a floating servo, crossed X-frame arms, a LiDAR mast inside an Uno, and pushrods inside the tail are all fixed.
- **Propeller thrust falls with the advance ratio in forward flight,** the part masses of the app and the headless runner match, and the game view draws the terrain.

## 1.2.0 — 22 November 2026

Cutting tools in the modeller: knife, slice, difference/union/intersection, loop cut, bevel, solidify, edge extrude, ring and linked selection. The app's messages are in one language.

## 1.1.0 — 21 November 2026

One shared physics for circuit, rigid bodies, heat, air, gas and radio: real assemblies, model-shaped collision, flight, gas and rockets, heat network, analysis and render, an industrial robot cell, sensors and cameras, a terrain editor, automation API and SDK, in-app help, news and automatic updates.

## 1.0.0 — 20 November 2026

First public release: the design-to-reality pipeline (Circuit → PCB → Code → Model → Assembly → World), a schematic editor, PCB, Arduino and ESP32 emulation, a modeller, an open world, radio and controllers, and instruments.
