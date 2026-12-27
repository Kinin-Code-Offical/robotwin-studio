# 11. What's new

What each release brought, changed and fixed. After an update, the first start shows this release's news on the start page; this page is always under **Help → 11. What's new**. Every technical detail: [CHANGELOG.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/CHANGELOG.md).

## 0.15.15 — 27 December 2026 (Early access)

**In an assembly, parts are held by a face, a hole, an edge or a corner and mated by it. Fault finding can be asked through the API too, and tells where a circuit's energy goes, which part is past its rating and how many steps a stepper has lost. The pins of boards and modules are protected as the real ones are, and burn out as they do. What stands under water, stands in a cup or falls into water is lifted as it should be. Some twenty faults of the interface, found by using it, are put right.**

### Added

- **A panel for mates:** the face, hole, shaft, edge or corner under the pointer lights up; Tab goes to the next one there, and a filter picks one sort only. The two picks stand in a list and each is changed by itself. The middle between two faces can be picked as a reference, and the part is shown in its new place before the mate is made.
- **The ruler** picks the same things: faces, hole and shaft axes, edges, corners.
- **A constraint's source** is picked in the view with a pipette: the part under the pointer is outlined, a click makes it the source.
- **Fault finding through the API** (`circuit.diagnose`, `circuit.part`): what is wrong in a drawing or in a running circuit, vehicle or world, why it matters and what to do.
- **A circuit's energy** (`circuit.energy`) and **supplies** (`circuit.supplies`), part by part: what was given, what became heat and what became work; what voltage each part saw and how often it dipped.
- **Fault finding sees more:** the current through contacts, a stepper's lost steps, too high a supply on a motor driver, a supply wired the wrong way round, a missing ground wire, a part with its ends joined, a relay on a 74HC output, a fan or a buzzer wired backwards.
- **Pins are protected, and burn, as the real ones do:** an Arduino's pin passes what is too much into its supply, an ESP32's burns out; so do nineteen kinds of module past their supply's limit, and an overloaded potentiometer or inductor. A resettable fuse conducts again once it is cold.
- **A battery's discharge rate** (C) is typed as on its label; its age and cycle count are among its settings.
- **The MS5611, MS5837 and ADXL375** answer a program, and the interrupt pins of the MCP2515, GY-521, GY-271 and ADXL375 reach the board. All modules at one I²C address answer.
- **A circuit's FMU through the API** (`circuit.export_fmu`), with the room's temperature and your own parts.
- **Gears, pulleys, bearings, shafts, lead screws and racks through the API,** joined to one another by where they stand.
- **`parts.describe`** tells which settings a part takes, with their units; **`object.features`** lists a part's faces, holes and edges.
- **A brittle material's Weibull modulus** is typed in the material editor.

### Changed

- **A stepper motor** is worked out in half the time: the ready Z axis takes 41,000 solves a second instead of 79,500.
- **The API's realistic picture** is drawn about twice as fast, and the program closes in 0.2 seconds instead of 14 after using the graphics card.
- **Stress** is solved for several parts side by side: a whole car in 110 seconds instead of 177.
- **Cloth:** a sheet that lies still is not worked out again, and sheets apart from one another are solved side by side (a world of four runs 2.5 to 3 times as fast).
- **A heap of jointed parts** is worked out two to four times as fast.
- **Small parts that warm up** let a world rest: the ready lights run in a third of the time.
- **A stepper driver** runs once its RST and SLP pins are wired, as on the bench. **A relay's common contact** takes 1.4 milliseconds to cross over.
- **Glass, ceramic, concrete and acrylic** wear by the stress that pulls them, not by the one that presses.
- **An inductor** loses inductance as it saturates: 100 µH rated 2.1 A reaches 20 A, not 6, after 60 microseconds on 12 V. **The windings of inductors and relays** gain resistance as they warm, and a 5 V relay burns out on 24 V.
- **The ready examples** open wholly in English, in the app and through the API.
- **Panels and reports** no longer carry sentences that explain them; they show their values only.

### Fixed

- **Under water:** a part leaning on the floor or standing on its edge is lifted, not pressed down; a thin plate in the deep is lifted by what it displaces; the water in a cup and the water round it stay apart; the water under what falls into it is not left pressed together.
- **On waves** what floats goes with the water, and a boat does not lie over by itself.
- **In an air flow** the wake behind a body swings by itself, and the result does not hang on where the body stands in its cells.
- **In sand and mud** a wheel rolls instead of hopping, and the rut it leaves does not hang on its speed or on the calculation step.
- **Wires** are held on an edge by friction, do not creep over a table and do not shake a light part at their end. **Cloth** comes to rest and does not hold back what slides under it.
- **A pile of light things under a heavy load** stands still; it does not shake or throw the load. **A wheel on a loose plate** rolls on its own axle. **What whirls on joints** gains no energy from nothing, and nothing far away changes how a machine goes.
- **Screwed parts** pass heat through the face they meet on: a transistor on its heatsink was shown far too hot. **Plywood** was taken five times too stiff in its own plane.
- **On the ready production line** the wires are out of the cartons' way; a stepper that is out of step slips as much as it would, however busy the computer is.
- **The ready line follower** holds the matte tape and looks for a line it has lost; its two wheels stand in line, and it can turn on the spot.
- **Parts lighter than 0.1 gram** warm and cool by their own weight. **The emergency stop, the safety relay and the door switch** weigh what the real ones do (190, 200 and 110 grams).
- **A circuit without a ground symbol** measures from its supply's minus end.
- **A value that cannot be read** is told of: a resistor written "47 kohmm" in a file was solved as 1 kΩ without a word. Your own parts go along with a project, a world and an FMU.
- **An op-amp or a servo whose supply dies,** or a motor driver on a weak supply, does not stop a simulation.
- **Thermometers** on a bench and a vehicle read the room's temperature; a BMP280 takes its own time to measure.
- **An Uno** at 5 V is not painted red; a burnt chip says "The chip is burnt out", not that its supply is low. An Uno or a Nano without its ground wire is off.
- **Mates:** perpendicular and parallel between a shaft and a face are measured to the face itself; 0° and 180° hold exactly.
- **In a sketch** the second click of a circle or a rectangle is not lost. **The first click on a button after typing a value** is not lost.
- **The following camera** keeps to its part when it is let go of, and returns with it when the run stops. **The new-project window** does not slide as templates are chosen, and fits a small screen. The exploded view and clearance windows open beside the part, not over it. A project made from a template shows its picture on the start page at once.
- **A client that connects as a server closes** (API, Modbus) no longer takes the program down.

## 0.15.14 — 26 December 2026 (Early access)

**Parts break by the way they are made: a print comes apart between its layers, wood and plywood along their grain, glass and concrete give when pulled at a small share of what they bear pressed, and a weak blow leaves a crack that stops. Electronic parts tear off their solder, and glue opens from its edge. A vehicle reads its own modules, keeps the speed asked for, drives backwards, and goes on four wheels and on encoder motors too; the vehicle, its ground and its arms are built through the API. A large part's stress takes a third of the memory.**

### Added

- **A print's layers and a wood's grain:** a print comes apart between its layers at about half of what it bears along them, and wood splits along its grain. The way they lie is **Layer direction** or **Grain direction** in Properties, `grain` in the API. Infill counts too: a PLA part filled 30 % is 0.55 as strong and as stiff as a solid one. The Design page's strength analysis, a render's safety factor, wear and flexible parts all know it.
- **A crack that stops:** a blow too weak to part a brittle part leaves a crack; it is drawn as a line, and the next blow goes on from there. It is in an analysis's recording, its replay and the API's pictures as well.
- **Electronic parts that come off a board:** each is held by its own solder and leads. Pulled by a cable, struck, or as the board stops short, it tears off, lies on the floor as the part it is and is gone from the circuit.
- **Glue, tape and solder** let go the way they are pulled: a joint opened by a lever starts at its edge, and a short blow has to bring the energy parting takes.
- **Nylon, PTFE, foam, concrete and ceramic** with their own strength, stiffness, weight and colour. A material of your own takes a compressive strength.
- **LiDAR and camera modules on a vehicle,** and its own GPS, compass, IMU and encoders: a sketch reads them as on the real board, and the API by name. With them a vehicle maps its room.
- **Vehicles with four wheels,** gear motors with an encoder, and the L298N and TB6612FNG boards with both their bridges.
- **Vehicles through the API:** a circuit is made a vehicle and its parts placed on it; arms, grippers and forks are fitted; its ground, hills, tapes and obstacles are laid out; its assembly is built from its circuit.
- **Worked by hand through the API:** a button is pressed, a switch closed, a potentiometer turned, a sensor given the light or the distance it sees (`control.list`, `control.set`).
- **The contacts of buttons, switches and relays bounce:** a sketch that counts presses by an interrupt counts too many, as on a real board. How long is the part's **Contact bounce**; 0 is a clean contact.
- **Burnt parts are replaced through the API:** `circuit.repair` works in a circuit, on a vehicle and in a world.
- **The clash list** tells how deep two parts share space.

### Changed

- **Stress:** a large part takes a third of the memory it took (4.3 GB instead of 13.5), with the same answer to the last digit. Detailed models are meshed up to twenty times sooner: 15 panels of a car in 53 seconds instead of 425.
- **Worlds with an Uno or a Nano** run up to 1.7 times as fast: a simulated second of the servo arm takes 184 milliseconds instead of 320, of the printer's Z axis 256 instead of 402. What the program sees and does is the same to the last bit.
- **A blow that breaks a part into many pieces** is worked out in half the time, with the same result.
- **A circuit with a stepper motor** runs in a third less time, and its coils' current is exact. The edges of digital lines interrupt the circuit less.
- **Plywood and MDF** are soft through their thickness: MDF 37 times, plywood 7. Wood and carbon are soft across their fibres; a short thick shelf and a clamped lath bend by that.
- **What is left of a broken part** is stronger than the whole was, since the flaw it broke at is gone: a struck glass strip goes into 20 pieces instead of 48.
- **A DC motor's winding** has its iron's loss, and does not ring at a PWM edge.
- **Still water** sleeps together with what floats in it.
- **A vehicle's sensors** run the same models as a world's: the ultrasonic module hears a wall's top, the floor and a leaning face, an MPU-6050 wants calibrating, the line module sees the floor from 4 mm.
- **`drive.differential`** keeps a vehicle at the speed asked for; it used to give a share of a guessed top speed.
- **A vehicle in the API's pictures** is drawn by its own parts.

### Fixed

- **What cuts the power:** a pressed emergency stop opens both its contacts and a residual-current breaker both its poles; breakers have an open and close button on the World page.
- **On the Assembly page** a wheel that came off is no longer drawn on its axle, nor a module that tore off on the deck; a sensor mounted at a tilt is drawn tilted.
- **Glass, ceramic, concrete and acrylic** are judged by what they bear pulled and what they bear pressed; pressed glass was said to break at the load that breaks it pulled.
- **A blow through a joint beside a part's middle** no longer runs away. The same blow no longer gives a third of the stress when what struck is named first.
- **Three taps apart in time** are not one load that stays.
- **A relay** breaks the load its data sheet says and keeps its arc under a stronger direct current; a switch lets go of 24 V and 2 A. A repaired relay or switch has new contacts.
- **Jointed parts wedged in one another** do not fly apart. Open fault: a part jammed in too narrow a gap and held by a hinge can very rarely be thrown out.
- **What bounces on a springy part** leaves at the speed the part gives back; up to 7 % off before, under 1 % now.
- **What is thrown at 100 m/s and more** does not pass through the block before it; what breaks as it is thrown flies on.
- **A circuit board** balances by the weight of what stands on it; when it breaks, its halves carry their momentum and their parts.
- **Cylinders, thin overlaps and small boxes** are found where they touch; a coin rolling on a table comes to rest as it should; hinged parts gain no energy as they strike the floor; a pile wakes with what carries it; half of a turned bar is not spun up.
- **Cables** go round a part's corners instead of through it, and a built vehicle's cables reach.
- **Stirred water** goes on turning in a round glass. Water is pushed only by the walls its vessel has; drops no longer shoot off in a glass's corner. In a precise render a sinking block does not throw the water up.
- **A busy computer** no longer restarts an ESP32, a Pico or an STM32; a task that runs out of its stack does not end the app, its board starts again.
- **Motor drivers** read a 3.3 V board's pins rightly; a vehicle on a DRV8833 goes backwards, turns on the spot and brakes. An encoder misses no line.
- **A burnt-out part** lets go of its supply; a transistor that failed short does not carry current for ever.
- **The circuit solver** does not stop at a supply behind a reversed LED, an op-amp without a supply, a MOSFET lying backwards, an ammeter with its leads together or a servo behind a coil.
- **Models with their faces turned in, touching along an edge or drawn through one another** are solved on their own surfaces. A steel part's principal stress is no longer shown forty times too small. A part standing on a bevelled edge does not show far more stress there than it has.
- **The section (2D) air flow** has an answer between Reynolds numbers of 400 and 1000 too; its drag could come out as no number or the wrong way round.
- **Framing a running liquid or the whole scene** no longer ends in an error.
- **In English** a closed switch read "Off", a resistance "Resistor" and a battery's capacity "Capacitance"; corrected.

## 0.15.13 — 25 December 2026 (Early access)

**A drive keeps up with real time: a vehicle's bodies, its cables and its circuit are computed at once, each on a core of its own. Liquids are solved together with what is in them: a cup that is set down keeps its water, and light things lie still. Taut cables, stacks and squeezed parts come to rest, gears hold in the air too, and cloth is 1.3 to 2.7 times as fast. The PLC page knows every function of the language; a circuit, a board, terrain, an assembly and a world can be made through the API from beginning to end.**

### Added

- **Editing a world through the API:** wind and air, force fields, behaviours, C# scripts; every setting of a joint, an object's size, infill, colour and collision layer, a cable's gauge and length.
- **Designing through the API:** a circuit's alternatives, electrical rules, parts list and numbering; a board's outline, its stack of up to 32 layers, its rules and drawings; tolerances and Monte Carlo; mating an assembly's parts and its exploded view; terrain and uneven ground.
- **A rope lies round a drum with whole turns:** in the rope's card and through the API. A turn more round a fixed drum holds six times the load.
- **Propellers, fans, pumps and magnets** are read through the API, in observations, experiments and recordings: speed, thrust, flow, power, pull.
- **The operator panel** is built and read through the API; the run itself watches its alarms after every scan of the PLC, so one that lasts a single scan is on the list too.
- **PLC:** shifts, logarithms, trigonometry, conversions and text functions, addresses of every size (`%MD1`, `%QB0`), new blocks in a block diagram. The library lists them all; pressing an error goes to its line, its rung or its block.
- **What a behaviour or a script does wrong** comes as an event in a run without a window too.
- **An oscilloscope and a multimeter** go on a running circuit through the API too: probes, trigger, channel maths, spectrum, protocol decoder.
- **The ready circuits through the API,** by name (`led-button`, `rc-filter`, `arduino-blink` …), in the headless program and in Python too.
- **Fast run** on the Circuit page too, in the run button's arrow: ready vehicles run 1.3 to 1.5 times as fast.
- **More of the ESP32 core in the fast mode:** 143 of the core's 229 examples build (51 before). Software timers (`esp_timer`, `Ticker`, FreeRTOS's, the Pico's alarms), LED fades, touch interrupts, `WiFiMulti`, `AsyncUDP`, the hash and HMAC classes, WebServer's path patterns, the IDF's LED PWM and ADC drivers.
- **The ESP32's sleep and clock:** `RTC_DATA_ATTR` variables outlive deep sleep, `time()` reads the chip's clock, and a board wakes by several pads or by touch.
- **A PLC's program through the API** is read, loaded into the running PLC and started again; a world's flow box and a part's material, colour and history are written through it too.
- **A circuit over several sheets** is built through the API: sub-sheets, their pins, the sheet each part is on.

### Changed

- **Driving:** a vehicle with 25 cables runs at 0.99 of real time in the app instead of 0.86–0.92, and goes up to 1.3 when asked for more. **Bodies on their own core** in the run button's arrow; on from the start. Recording, a virtual IMU and ROS neither slow it down nor change it.
- **The longest stop of a drive** is a third of what it was: one step of a 36-second drive took 54 to 163 ms, the longest takes about 30 ms now.
- **ESP32, Pico and STM32 programs** no longer wait for one another on a busy computer: a second of the car driven by a PS5 controller takes 0.22 seconds instead of 0.50, the quadcopter's 0.75 instead of 3.5. The result is the same.
- **The fast mode** takes longer steps while nothing changes: a vehicle runs a second in 233 ms instead of 344. The accurate mode is as it was.
- **Cloth and thin sheets** are 1.3 to 2.7 times as fast, and six times nearer to the exact solution.
- **Worlds with sensors** gain from three cores too: a line follower takes a third less computing.
- **The Circuit, Assembly and Code pages** run on the same runner as the API, so a circuit gives the same result in both. An Uno's or a Nano's sketch that has not been built is built when Run is pressed, and the window does not freeze meanwhile.
- **At part throttle** the circuit takes a third to a half fewer steps, and cables do a quarter less work.
- **The mouse wheel and the camera's button** do not wait for a long step in a heavy world.
- **Worlds with quiet water** are faster: water boiling under a lid is computed in half the time.
- **The DRV8833** heats up as a real board does: it carries 1.5 A in two motors for about a minute, 1.2–1.3 A for good.

### Fixed

- **HTTPS and MQTT over TLS** work again on a hardware-compatible ESP32. In that mode a board no longer restarts when a second one asks it for something, and its clock goes on through sleep.
- **A short reply from one board to another** is not lost when the sender closes the connection.
- **A load is shared rightly by what bears it:** each foot of a beam on four posts and of a table with light legs bears what the closed form says, and goes on bearing it.
- **Glass** breaks at the blow that should break it, and not under a weight laid on it gently.
- **A gear or a rack on a tumbling body,** and a propeller that hits a wall, leave the body's momentum as it is.
- **A servo on a weak supply** turns with the voltage it gets, and the circuit does not stop when its supply sags.
- **A flow box** settles, lets out what goes in, and gives the same result whichever way it is turned; two pressure faces may lie side by side.
- **A PLC's variable table** writes the changed row alone; a ladder or a block diagram that cannot be read is not opened empty and written over, and the reason is told.
- **A hole, a pattern or a thread added to a rolled back part** goes in where the bar stands, and is seen.
- **The checks for clashes, clearances and holes** measure the parts' real surfaces: a board inside a hollow box is no longer a clash, and a pair that touches has a clearance of 0 mm. All three can be asked for through the API.
- **A light part at the end of a wire** does not walk over the table: in the ready lights world the resistors slid 7 mm in a second and a half, and now stop within 0.1 mm.
- **A part on a wet floor** feels the thin film of water: it is slowed as it slides, and a disc coming down flat is slowed as it squeezes the film out.
- **The load on a part held in water** no longer trembles: in still water it swung by a third of its weight.
- **Saving** is not cut short by another program that is reading the file.
- **A part squeezed into a gap** no longer flies out, it is pressed as far as it is in; a standing stack does not start by itself; a part on four legs stands on all four.
- **A part passing by another** is not thrown back by the air between them; a thin sheet does not throw a box that lies on it.
- **What hangs on a wire** is held by its copper: 100 g sank 14 cm on a 12 cm wire, and a ring that slid to the plug fell off. A plug pulled too hard slides out by millimetres instead of coming out at once.
- **Ropes over pulleys** hold in a blow; askew pulleys give no energy from nowhere, and a pulley at a boom's tip loads the boom there.
- **A warm part of many corners** does not lose corners and shrink; it grows as it warms.
- **A chosen design alternative** holds everywhere: analyses, SPICE and fabrication files, the 3D board, a world, a vehicle.
- **A compass and a GPS** work on the Circuit and Assembly pages too.
- **An STM32's and a Pico W's sketch** is built for its own board: a Blue Pill's sketch with a hardware timer did not compile, `LED_BUILTIN` was another pin, and the sketch's other files were left out.
- **A circuit drawn with wires** keeps its nets when it is edited through the API; the side rail counts electrical errors as the check does.
- **Gears, belts and screws** no longer throw about a machine in the air or one of many parts; jointed parts set into each other stay together; a linkage in a slightly turned plane works as it should.
- **A thin sheet** stays on the edge of a table; a struck part does not go into what it rests on; a broken piece that is still pushed does not rattle; a stalled vehicle rests where it should.
- **A cup set down or dropped** keeps its water; what falls into a glass falls into its water, and a block sinking to the floor does not throw the water up; a light float and a thin cup do not shake; honey, glycerol and oil flow as slowly as they are thick; a puddle is as deep as the theory has it.
- **What lies at the bottom** is pushed by the water from below too: a stone block bore on the floor with 1.5 times its weight, now it is as much lighter as the water lifts it; wood comes up from the floor.
- **A circuit right after a switch or a PWM edge** is right from the first microsecond: a coil's current chopped at 1 kHz was 2.2 % off. Machines with many PWM pins take somewhat more steps.
- **An op-amp that turns its own supply round** gives no power from nowhere and comes to rest.
- **The ready underwater vehicle** swims in circles in its pool; it tumbled in a corner.
- **A sheet's edge on the floor** does not lift the box beside it.
- **Two windows building the same sketch at once** no longer get in each other's way.
- **ESP32 sketches with `catch` or `while` on a line of its own** build too.
- **A turned ball or cylinder** has the same drag in water every way it lies; the ground helps a propeller only where it blows on it; every force is in a part's list of loads.
- **A PLC's numbers** are worked out in the width of their types; a variable with an address starts at its first value; a rung's coils take one power; UA_READ and UA_WRITE always show BUSY. REAL is single precision now: use LREAL where more digits are needed.
- **A vehicle's accelerometer and barometer** on the Assembly page read its world's gravity, temperature and height.
- **The app** ends at once when it is closed; its process does not stay for another 15 to 20 seconds.
- **A taut cable against an edge** comes to rest; the panel tells a cable's true resistance.
- **A fixed joint** parts at the torque it is given; the gear, belt and load of a removed joint do not stay in the world.
- **A part in the wind** has enough air round it; one with a drag coefficient of its own is pushed along the wind.
- **Every part that heats up** warms what it sits on; a sensor's output falls under load; a regulator fed backwards or a shorted converter gives no power from nowhere.
- **A motor driven by PWM** no longer has a ripple in its current that a real one does not.
- **A stepper motor** keeps its steps with the bodies on their own core; recordings and virtual sensors see whole steps.
- **An ESP32** runs the program it is given; another chip's program or a damaged file is refused with its reason.
- **Files from somebody else:** a run file and scripts cannot run code inside the app, and a robot description does not connect to another computer on the network.
- **An FMU or a script that goes wrong** does not end the run; it alone stops, and an event says why.
- **A Modbus device or an OPC UA server that does not answer** is told as such.
- **A vacuum cup's vacuum** read a thousand times too small through the API; change a script written to the old number.

## 0.15.12 — 24 December 2026 (Early access)

**The window goes on while the world is computed: pressing Run, a long step and a save no longer hold it up, and a drive keeps its pace on a busy computer. A running world no longer stops for good. Most parts have new models, the same in the app, in a replay and in a picture made without a window. A project of several boards is worked on as one, and liquids, cloth and joints are solved together with what they touch.**

### Added

- **New part models:** sensors, cameras, lidars, controllers, LED strips, the machines of a robot cell, stepper motors and drivers, fans, pumps, valves, breakout boards, supplies and protection parts, with real sizes and weights.
- **Several boards in a project:** made, renamed and removed on the PCB page; parts move between them, and the project comes into a world with all its boards and its harness.
- **Displays on your own boards** are live in the World, and an LED on a board lights what stands beside it.
- **Motor drivers protect themselves:** a DRV8833 cuts off the current of a stalled or shorted motor; it, the TB6612 and the L298N stop when too hot, and the circuit check says so.
- **Hole wizard up to M20** for clearance, counterbore, countersink, tap drill and threaded holes.
- **Contact sensor:** what presses on a part, where, which way and with how many newtons.
- **ROS 2:** the World page says which command the robot did not follow, and why.
- **Robot descriptions** bring their cameras and other sensors, and a robot of the world is written as a URDF.
- **More in the API:** materials, board readiness, every board of a project, KiCad projects both ways, SPICE netlists, other programs' parts, saved analyses, what a display shows.
- **The small editors** (ladder, function block, HMI, footprint, sketch, measurement graph) have a right-click menu, copy and paste.

### Changed

- **The window does not wait:** pressing Run held it for 0.4 to 2 seconds and now for 0.1 to 0.4; the glass of water is drawn at 212 frames a second instead of 120.
- **Speed:** the circuit of a driven car costs 40 % less, solids are joined and cut in a fraction of the time (a part of 800 holes in 0.9 s instead of 12.5), copper pours fill eight times sooner, and a drawing of hundreds of lines is solved up to five times faster.
- **Physics:** a contact, a stop or a motor pushes all that hangs on the part it touches; every push is in the energy book; liquids that touch see each other, and a drop holds on to what it lies on.
- **Pictures without a window** are realistic by default, with the world's own ground, and the first one comes in 0.4 s instead of 5.
- **Two versions of a circuit** are compared as drawings, with what changed marked.
- **Threads and gear teeth** are curved surfaces in STEP.
- **Panels** take the height of what is in them; text boxes, the selected row and small text, also in the code editor, stand out in every theme.

### Fixed

- **A running world does not stop for good:** in 0.15.11 the picture could stand still while the camera still turned, until the app was started again.
- **An ESP32, Pico or STM32 sketch** no longer holds the run up while other programs work: a drive that fell to a third of its pace keeps to over three quarters.
- **A save** no longer fails because the project explorer, a virus scanner or a synced folder has the file open at that moment.
- **A damaged or half-downloaded file** says so; some opened as another world or as half a part.
- **Mecanum wheels** are named for the right corners: the ready car slid instead of turning.
- **Holes, bevels, loads, accepted warnings and behaviours** stay with their part when it is resized, copied, renamed or renumbered.
- **The Code page** no longer writes over a file on disk unasked, and a footprint of your own goes with the project.
- **Glass that breaks** keeps its energy, thin cups stand with their water, and cloth set into something comes out of it quietly.
- **Stepper drivers and regulators** have the real boards' footprints; draw the tracks to them again in a saved project.
- **Everything the mouse can do** can be done from the keyboard, and errors say what happened and what to do, in the language chosen.
- **The PLC's OPC UA server** can no longer be ended by a client, and its sessions are their client's own.

## 0.15.11 — 22 December 2026 (Early access)

**The world's ground can be endless and is drawn to the horizon, the camera follows a part in three ways, and the pages have fewer buttons, with the tools beside what is selected. A drive no longer stutters while other programs work, and large boards, schematics and worlds are edited at once. An experiment can be paused, and one that is stopped keeps what it ran.**

### Added

- **Endless ground:** a world's ground is limited or endless; added from the right-click menu or the add search, set with its material in the scene tree's **Ground** row, and in the API with `environment: {endless: true}`. New worlds start on it.
- **Ground to the horizon:** the grid and the material no longer end a few steps away, and the lines stay a pixel wide at any distance.
- **Three ways to follow:** alongside, from behind or watching from one place; hold the follow button down to choose, Shift+F turns it on and off. The part no longer runs ahead of the camera as it speeds up.
- **Tools beside the selection:** rotate, mirror, lock, duplicate and delete stand over what is selected in the schematic and the board; tools of a kind share one button.
- **An experiment paused:** pause and resume, or stop and keep the runs that have ended; `experiment.cancel` in the API gives them too.
- **Undo in more windows:** the material editor, the HMI designer, the measurement graph and the function block diagram.
- **The same keys on every page:** Home and Ctrl+F in the world, the assembly and the part page, whose tree has a search box now.
- **An analysis replays a session:** `analysis.run` with `inputs` gives the run what the live world was given, at the same moments.

### Changed

- **Large jobs:** 2000 objects are added in 0.03 s instead of 7, the rule check of 800 parts takes 0.12 s instead of 5.7, the placement of 384 parts 0.5 s instead of 7.9; the results are the same.
- **No waiting while dragging:** in a mated chain of 40 parts a mouse move takes 0.04 s instead of 2.9, in a sketch of 320 lines 0.007 s instead of 0.44. The undo history takes a sixth of the room; AC and noise analyses are a hundred times faster on large circuits.
- **Physics:** parts that lean on each other and joints held together are solved faster; the SCARA cell runs 28 % faster.
- **Windows:** one opens no larger than its screen, and where it was last.
- **The guide's pictures** show today's interface in both languages.

### Fixed

- **A drive beside other programs:** a build or a test running next to the app no longer makes the picture stutter, a frame no longer waits for Windows' timer, and a controller's lights and rumble are written beside the window.
- **Section view:** each part's cut has its own colour and hatching; where parts run into each other the hatching crosses.
- **Check boxes** are dark with a light tick in the dark themes, and so are radio buttons and folding headers.
- **Copies keep to their own:** a copied box has its own lid, a copied aeroplane its own servos, a copied car its own controller; ropes and sensors are copied too, and a robot placed from its project keeps its links.
- **Materials by any spelling:** a part of "Bakır", "pmma" or "concrete" weighs and bends as that material; it was taken for PLA.
- **Joints:** an end stop does not give, a part fixed to one that cannot move stands with it, a fast rotor stays on its shaft, and a motor's housing takes its rotor's reaction.
- **Liquids:** water in a tank sloshes at its own frequency, and still water in a tank of separate walls lies still.
- **Messages in the language chosen:** a PLC's faults and the errors of an experiment, an optimization and a measurement graph; the API gives them in English.
- **Numbers:** plot axes, the thermal map and values with a unit follow the language's decimal separator; a tolerance typed as -10/+50 is kept.
- **The API** refuses a parameter of another name, a value of the wrong kind or one nothing has, and says what was meant.
- **A stress render** lets go of its memory: a dropped drone's result keeps 0.15 GB instead of 1.3.

## 0.15.10 — 20 December 2026 (Early access)

**Driving a car with wiring runs faster and without the stops: the cables' step runs beside the circuit, the thermal views are cast again only where parts have moved, wires are drawn with their parts at the same moment, and neither the look for controllers nor the collector's full pass stops the run; a minute's drive has its longest stop at 30 ms instead of 97. The circuit's step holds each unknown to its own error. A screen reader names every button.**

### Added

- **Cables on their own core:** the step of the cables simulated as ropes runs beside the circuit's next slices (the bodies in a row); on from the start, switched off under the run button's arrow; `sim.mode` `ropes_beside` in the API. A car with 25 wires drives at 0.93 to 0.95 of real time instead of 0.81, its frames as smooth as before.
- **Why a wire is stepped:** `sim.accuracy` names each stepped cable, the reason and which part lies how near it (`cables.stepped`).
- **A controller through the API:** `gamepad.list`, `gamepad.get` and `gamepad.set` drive a world's wireless controller without a hand on it.
- **Who holds the circuit's step:** `sim.accuracy` `circuit.held_by` names the unknowns that reject or slow the steps.
- **The Python client** says when a parameter was not used.

### Changed

- **The circuit's step error by kind:** the unknowns a device really integrates are held to the tolerance, nodes that only follow to 5 mV; a driven car takes a third fewer circuit substeps for the same result.
- **Thermal views:** when parts move only the bodies that moved are asked, the cast is shared out face by face on every core, and a part spinning on the spot does not cast them anew; a drive's stops of 20 ms and more fall from 7 or 8 a run to 2.
- **Wires:** a wire unchanged in its part keeps its tube, which moves with the part; a tube built anew is written into the buffers it has (the drawing thread allocates 30 MB/s instead of 49 in a drive); a stepped wire is left out piece by piece by how far it stood from a surface.

### Fixed

- **No stop for the collector in a drive:** a drive was cut with every thread stopped, 85 to 97 ms at its start and 59 to 79 ms about once a minute after; the cause was the collector's memory-conserving setting at its highest. The app runs with it eased, and a run starts with one full pass (50 ms): a minute's drive has no full pass. The price is memory: 835 MB instead of 731 for the driven car, and the mini-drone's 20-second stress render (the Structure preset, its accuracy raised to fine) peaks at 17.9 GB instead of 16.0. The headless tool's setting is unchanged.
- **Wires at the same moment as their parts:** while a world ran a wire, but for its ends, was drawn ahead of its part (25 mm at 4.4 m/s).
- **The look for controllers:** in a world with no real controller the look every two seconds held the drawing thread 11 to 63 ms; it runs in the background now.
- **Screen-reader names:** 57 of the 66 buttons of a world's page, its four inputs and the tabs had no name; names are in the language shown.
- **Objects' names shown whole:** in a language other than Turkish a name beginning with "Sol" was half translated in the scene tree, a part's connections and the cables' rows.
- **Stepper driver:** a driver that lets go of its windings ends their current at zero.
- **Open vessel:** liquid stays in a vessel whose model is not watertight.
- **The API host** says why a sketch did not build; a picture asked of a world file that is not there ends with an error.

## 0.15.9 — 20 December 2026 (Early access)

**A car with wiring drives twice as fast: wires inside a body of open panels come to rest, a wire asks only the parts in its reach, and the bodies' and the wires' steps can run beside the circuit's. A motor's rotor is one inertia with what it turns; a lithium pack's protection waits as its chip does. Laminate panels are solved by shell elements, with their layers coming apart; STEP, IGES and BREP are read on Linux too.**

### Added

- **Bodies on their own core:** with the option under the run button's arrow the rigid bodies' step, and after it the wires', run beside the circuit's and the boards' next millisecond; `sim.mode` `side_by_side` in the API. A car with 25 wires at half throttle in a turn: 1.4 times real time instead of 0.87.
- **A laminate as a panel:** `part.laminate` takes a `panel` and solves the laminate as a flat panel of shell elements: its deflection, each ply's worst Tsai–Wu index and the first ply to fail with its load factor.
- **Layers coming apart:** `panel.delamination` bonds two shell layers by a cohesive interface; opening and sliding apart, followed after the load has fallen too.
- **STEP, IGES and BREP on Linux:** the headless package reads these files there as well (`model.import`).
- **Seeking in a WebM film:** the file carries an index of its key pictures; a player moves through a long film at once.

### Changed

- **A wire asks only the parts in its reach:** in an assembly most parts are near a wire by their bounding sphere; those out of reach are not asked until wire and part have moved 4 mm against each other. The same result bit for bit, and a stepped wire's step takes a third of the time.
- **Heat views between parts are cast only from the parts that differ from the room.**
- **Printed parts with sharp inside corners are meshed on far fewer elements.**

### Fixed

- **Wiring inside a body of open panels comes to rest:** a model that is not watertight collides as its convex hull, and the hulls fill the body's inside; every wire of a car with 25 of them was pushed by the hulls at every step. A wire now meets the model's own surface. The same car parked: 3.5 times real time instead of 0.5; at full throttle 1.0–1.3 instead of 0.5; driven in the app 0.76 instead of 0.39.
- **A wire laid across a part passes it there;** a wire whose plug sits behind a wall is not pushed for the whole run.
- **A carried wire is let go by how far it would swing:** a jolt of one step does not let it go, and a loop hanging deep swings under gentle braking too.
- **A motor and what it turns are one inertia:** the rotor's inertia takes part in the bodies' solve through its gears; a run begins with motors whose shafts already turn.
- **A switch that is open stays open:** a contact open when the run begins does not spark a pulse through in its first microsecond.
- **A lithium pack's protection waits as its chip does,** a full cell still feeds its load, and it stays cut from a charger with a winding.
- **A mechanism let go from a hold is solved in its chains again;** a fast shaft on no loop does not slow a whole mechanism.
- **A fast shaft keeps count of its turns:** one turning more than half a turn a substep does not lose a turn and its gears stay on their ratio, after every step and beside a part stepped more finely.
- **A servo at rest draws its idle current,** a drive switched off lets go at once, and a micro gear motor comes up to speed in its own time.
- **A hot part's heat radiation leaves from where its solid is.**
- **A liquid's surface carries no shear of its own:** a drop of a fine-particle liquid rings nearer its true period.
- **A command from a menu does not run beside the simulation:** changing an option from the run menu while a world ran could end the run.

## 0.15.8 — 18 December 2026 (Early access)

**A car built from real parts drives at real time: its shut doors, standing wheels and gear trains ride with its body, its wires can be current alone, and a still motor is pushed back through its gears. ESP32, Pico and STM32 sketches and exported FMUs run on Linux. Printed boxes, bowls and thin walls have a stress mesh. Headless pictures are lit by the world's own lamps, and films are written as WebM too.**

### Added

- **Cables that only carry current:** **Electrical only** on a cable's card makes no rope for it; it is drawn along the way it was laid and rides with the parts at its two ends.
- **How a model collides:** automatic, none, hull, box or pieces, in the part's **Physics** section.
- **No collisions within the assembly:** one switch keeps the parts joined into an assembly from colliding with one another.
- **Which way a coupling turns:** with a coupled part selected, an arrow round each of the two shafts shows the turn.
- **A servo's lead has a length:** **Cable length** on the servo; at 0 the plug sits at the case.
- **Gears, belts and robot descriptions through the API:** `world.edit` takes `couple`, `uncouple` and `add_urdf`, and `world.describe` lists the couplings with their ratios.
- **Sketches and FMUs on Linux:** the headless package builds ESP32, Pico and STM32 sketches there, and an exported world or circuit carries its Linux binary.
- **Checkpoints that hold the run itself:** `sim.checkpoint` copies everything a run holds and `sim.checkpoint_restore` brings it back in milliseconds; the run goes on from it to the bit.
- **Surface cracks with a curved front** in a part's crack study.
- **WebM films:** `render.record` and `analysis.video` write a WebM where the path ends in .webm, coded by the engine itself, on Windows and Linux.
- **The world's lamps in the headless picture:** with `style: real` the scene's lights and the circuit's LEDs and bulbs light the world, as bright as their current makes them, with the shadows of what stands between.

### Changed

- **What stands still costs next to nothing:** doors held shut, geared wheels and belted steering at rest ride with the body they hang on. A standing car of 53 parts runs at 3.7 times real time (3.0 before).
- **A body of many parts fixed together is kept from step to step,** and a closed model is cut into its collision pieces once: a car of eleven closed panels opens in 4 s the second time (40 s before), after an update of the app too.
- **The views between warm parts are cast on every core.**

### Fixed

- **A still motor is turned back through its gears:** wheels geared to a motor at rest were locked to the body.
- **A car steered through belts drives on its four wheels,** and a belt or a rigid gear holds what it turns where its driver is.
- **A servo reads its pulses in the fast mode,** and times each pulse where its edges fall.
- **Wires inside a moving body ride with it:** past shut doors, and tied cables whatever the body does. An LED's wire leaves behind its light.
- **A robot from a URDF does not collide with itself** unless its description asks for it.
- **Printed parts have a stress mesh:** thin flat walls, boxes with rounded edges, bowls and domes brought in as triangles. A box shell is solved with its walls and weighs what it is given.
- **A `char` in a sketch is unsigned,** as on the board.

## 0.15.7 — 17 December 2026 (Early access)

**What breaks looks like its material: metal bends and stays bent, glass parts in a star, a circuit board takes its circuit with it, and the render goes on with the stress of the pieces. The part editor's tools wait in hand for a press and a drag. Heavy parts come in within seconds, and a render no longer stands still on one part.**

### Added

- **Metal bends and stays bent:** with **Parts can break** on, a ductile part flows before it parts, curved over the length that flowed; a brittle one opens across its largest tension, and a pane struck away from its edges cracks in a star round the place ([Parts that break](07-world.md#parts-that-break)).
- **The stress goes on after a break:** each piece is solved on its own shape under its own loads, and the colours follow the pieces and the bends in the replay.
- **Parts wear out:** a load that comes and goes is counted at each section and taken off the material's life; a section that has had its life parts.
- **A circuit board breaks with its circuit:** copper and leads over the crack part, and each half goes on with what is left on it.
- **Tools by press, drag and release in the part editor:** extrude, inset, bevel, round, thickness and shell start where the part is pressed; a loop cut slides to where the pointer lets go. The view turns while a tool runs.
- **A menu round the pointer:** **Z** for the views and the shading, **Q** for the tools of the mode. Hold the key, move and let go.
- **A strength study moves a face by millimetres:** **+ Displacement**; the result tells the force that takes.
- **Films that know where to look:** `analysis.video` finds the breaks and the hard blows, goes in to each and slows down; `analysis.trust` says what each result was checked against.

### Changed

- **Renders take less time:** one with a liquid a third, the stress of struck parts under half, the air on the graphics card a ninth to an eleventh.
- **The emulated ESP32 takes the chip's time:** its core counts the pipeline's waits, 0.4 % off the routines measured on the chip for 15 %.

### Fixed

- **A render no longer stands still on one part:** a cone, a ball or a block was solved by iteration for minutes, and a wing's or a tail's sharp edge was meshed to nothing. A struck rubber cone takes 16 s for 157, and the progress goes on within a part.
- **Heavy parts:** a part of 194 thousand triangles comes in within a second and a half and turns smoothly, in edit mode too.
- **The view stays with the pointer:** the wheel goes to what is under it, and turning and panning follow the mouse in every frame.
- **Glasses, bowls, pipes and tubes are solved hollow in a render;** they showed a fraction of their stress.
- **A saved render opens with its parts where they stood.**
- **A blow's heat is what the motion lost,** and what spins very fast keeps its angular momentum.
- **Small parts cool as fast as they should,** water does not jam in a narrow vessel, and air shut in under a piston is a spring that leaks.
- **In an English window** the folders the app makes, the shortcuts page, the render's log and some 60 messages are in English.

## 0.15.6 — 16 December 2026 (Early access)

**Parts break in the running world and are pulled with the mouse; the timeline's loads follow functions, measured records and what happens. A render finds its own step. Blows, stress, fatigue, heat and the air's force were tried against theory again and put right. Bolts, nuts and bearings are in the library with their real threads.**

### Added

- **Parts break:** with **Parts can break** on in the **Environment** tab, a rigid part comes apart at its most loaded section under a load it cannot carry. Each piece goes on with its own mass, heat and drag, and a blow reaches what is joined to the part as well ([Parts that break](07-world.md#parts-that-break)).
- **Pull a part of the running world with the mouse:** the point you press and drag follows the cursor, and the part flies on when you let go; with the hand on in the timeline's bar each pull stays as a clip ([Pulling a part of the running world](07-world.md#pulling-a-part-of-the-running-world)).
- **The timeline's loads:** size and direction can be functions of time or come from a CSV record; a clip can wait for a contact, a zone, a pin's voltage or a break; hinges and slides take loads too; clips on the **Environment** lane blow a wind or change gravity.
- **A render finds its own step:** **Accuracy** is **Automatic** now. The world is run at finer steps until the paths and the hardest loads settle, and the mesh of a part that works hard is made finer where it does. A result that does not settle says so.
- **Bolts, nuts, bearings:** to their ISO sizes in the part library, with real threads. A hole can be cut with its thread. Gears have their root curve, profile shift, backlash and helix angle; ring gears and racks join them.
- **A feature again:** in a row, round an axis or mirrored; the copies follow the original.
- **STEP files with true surfaces:** planes, cylinders, cones, spheres and rounded edges.
- **Steam:** the air over a hot liquid is solved; the steam climbs, runs from under a lid to its open edge and thins into the room. It is drawn as a volume that lets light through.
- **CAD through the API:** dimensioned sketches, features, patterns, formulas and the library (`model.sketch`, `model.feature`, `model.library`, `model.import`), and how a part's collision shape fits its model (`geometry.collision`).

### Changed

- **A render with stress takes a half to a seventh of the time;** renders with liquids no longer go on to steps they do not need.
- **Flexible plates run 3 to 17 times faster, cloths twice as fast.**

### Fixed

- **A blow counts for as long as it lasts:** its force is its own peak, not a mean over the step it fell in, and the part gives way to it together with what it is joined to. A render, a recording and `peak_force_n` give the same number.
- **Stress does not depend on the mesh:** a contact's force enters over the face that touches, and the hardest moment is no longer passed over. A fatigue life counts every cycle of the run.
- **A render's heat is the world's own:** motors, batteries and circuit parts are worked out by the world's heat model. Water cools what is under it.
- **The air's force in a render is no longer twice what it should be:** the box of air is wider, and twice as fine round the parts; a part going through still air is pushed as one standing in the wind.
- **Light parts carry heavy loads:** a part of a few grams in a clamp, a gripper or under a magnet does not sink into the surface. A chain over a pulley stays closed.
- **Holes are open and contacts are where they should be:** a pin goes into its hole, a part slides over a plate with holes without catching, and nothing bounces before it touches.
- **A part at rest does not strain itself,** and a part asleep wakes when what held it goes.
- **Fast and strong mechanisms keep their joints:** four bars and slider cranks go through their dead points with their energy.
- **Worlds with a traffic cone can be rendered;** since 0.15.3 they ran until the memory was full.
- **The component search** finds the names of the language shown, and **a render's channels** are in English in an English window.

## 0.15.5 — 14 December 2026 (Early access)

**The world has a timeline: forces, torques, impulses, speeds and turning are put on parts at their times as clips, dragged, pulled and dropped onto bodies. Linkages no longer stop dead at speed, joints hold exactly, and pictures without a screen show real materials, films and every force on a part.**

### Added

- **A timeline for the world:** the bottom panel's **Timeline** tab has a lane for every object and a clip for every force, torque, impulse, speed and acceleration put on it. Drag a clip along its lane, onto another lane or onto a body in the 3D view; pull its ends, ease its corners, split, copy and repeat it. A running world takes each change up at once, and what acts shows on the parts with its value ([Timeline](07-world.md#timeline)).
- **Films and real pictures without a screen:** the headless server writes MP4 films by itself, shows wood, brushed metal, prints and glass under a sun, and draws the contacts, the centres of mass and every force on each part over them.
- **A model can stand by its own origin:** a cam drawn off its shaft stays off it when it is put into a world through the API (`origin: "own"`).
- **39 more shortcuts can be changed** in **Settings → Keyboard shortcuts**.

### Changed

- **The keyboard follows the project:** Ctrl+1 … Ctrl+8 open the tab in that place, Ctrl+9 the last one; the open circuit's schematic, PCB and code are on Alt+1, Alt+2 and Alt+3, the library on Ctrl+Shift+L, the performance overlay on Ctrl+Alt+P.

### Fixed

- **A linkage no longer stops dead at speed:** a crank, its rod and its piston stood still within a millisecond every time the crank came to about 50 rad/s. Forty linkages of random sizes go through every speed up to 200 rad/s now, with all the motor's work in their motion.
- **Joints hold exactly:** a hanging weight opened a joint by some micrometres and a strong motor a light crank's by 0.4 mm; what pulls at a joint is held whole now. Two parts tumbling on a joint and a door on a crooked hinge keep their turning.
- **The energy books close over a motor:** a drive that set a part going at once was booked twice the energy it gave.
- **Parts that only touch pass heat,** by how hard they press and how they meet.
- **Runs are smoother:** a heavy world no longer freezes the window for a moment at a time, the first run keeps up with the clock, and a run is seen from its start.
- **The window's shortcuts work on every page:** in a world Ctrl+K picked the cable tool instead of opening the palette, on a part Ctrl+W did not close the tab.

## 0.15.4 — 14 December 2026 (Early access)

**The trials that hold random worlds to rules that must always be true grew, and found what was left in contact, circuits and heat: nothing pushes a body at rest, a heavy load stops with the light plate under it, a part spinning on its face stops where its friction says, and every circuit finds its operating point.**

### Added

- **Loads are drawn on the part:** an arrow for a force, a ring for a torque or a spin, arrows over the faces for a pressure, each with its value. Drag an arrow for its size, its dot for its direction, or click the value and type it.

### Fixed

- **A strength analysis no longer hangs on how the part lies:** the mesh follows the part's own flat faces. A box turned 35° did twice the straight one's work on an elastic pad; a turned, moved or scaled part answers alike now.
- **Round parts are meshed round:** a tube's end lost up to a tenth of its area to notches in its rim. The stress at a hole's edge is within 1.5 % of the handbook's on every mesh tried.
- **A fixture holds its own faces only,** and an imported part with gaps in its surface is solved as itself, not as its outer hull.
- **Nothing pushes a cylinder at rest:** one that touched a wall with an end and then came to lie along it kept that end's friction, and rolled off again with no load behind it. No contact rubs harder than its load lets it now, checked in every step of random worlds.
- **A heavy load stays on the light plate that slides under it:** above some 20 times the plate's mass the floor's friction did not reach the load, and at 70 times it slid on and left it. Up to a thousand times the two stop together, after v²/2μg.
- **A light body beside a heavy one does not get into a wall:** a small box beside a body ten times its mass could go 16 mm into a wall before it was met.
- **An upright cylinder rolls along the wall it leans on:** where the wall stood on the same floor, the cylinder's lower rim caught on the wall's underside and a push did not move it. It goes as far as the formula says now.
- **A round part that starts set into a thin plate comes out on its own side:** a disc placed 12 mm into a 20 mm ramp was pushed out below and rolled along under it.
- **What is set aside on a round top stands still:** the corners where a box's edges cross the rim were missing; a rubber box crept 1.8 mm in four seconds by itself, now a thousandth of that.
- **A part spinning on its face stops in the right place:** a face rubbed only at the corners that carry it, half as much again too hard for a disc and almost twice for a square. The whole face rubs now: a 60 mm steel block spinning at 10 rad/s on wood stops after 15.3°, not 8.2°.
- **Circuits find their operating point:** a MOSFET conducting backwards beside its body diode left the solver between two guesses. Three thousand random circuits with diodes and transistors all have one now, the same in whatever order their parts are written.
- **PWM circuits no longer crawl after an edge:** the on-time of the motor example took some 350 steps and takes under 40.
- **A ringing circuit keeps its pitch:** an LC tank's period was 1.3 % too long and is within 0.7 % now.
- **The heat shown on a path is the heat that flows:** the inspector, the thermal camera and the API worked it out from the parts' mean temperatures; now from the places the path joins.
- **A gamepad connects at the edge of its range:** one fade while it was connecting sent it back to the start.
- **Number boxes write the decimal separator of the language:** in Turkish the part and board pages' boxes showed 0.5, now 0,5.

## 0.15.3 — 14 December 2026 (Early access)

**Contact and the conservation laws were checked in depth: parts set on each other a little aside no longer tip over, colliding and freely turning bodies keep their angular momentum, and magnets that meet stay together. The strength analysis also takes torque, remote, point and bearing loads, acceleration and spin, and load cases.**

### Added

- **New loads in the strength analysis:** a torque on a face about an axis, a remote load from a point off the part, a point load spread over a radius, a bearing load in a hole, an acceleration in g and a steady spin. All from the **+ Load** menu; the direction is an axis or three numbers.
- **Load cases:** loads go into named cases and add up in combinations with factors; all are solved on one mesh and the worst is shown. In the transient analysis each load can have its own time table (typed or from a CSV file).
- **How much load a part takes:** the static analysis gives the load that brings the safety factor to 1, for all loads together and for each one alone.
- **Loads from the world:** a part's study can take the contact, joint and rope forces it carried in a rendered run as its loads; its hardest moments, knocks included, are solved.
- **Bolt preload:** a round hole takes a bolt, by its force or its tightening torque; the rings its head and the part under it press are loaded.
- **Every kind of load in the creep, viscoelastic and crack studies:** all three take the static study's list of loads.
- **Strength analysis through the API:** `part.stress` runs the Part page's static study with any number and kind of loads.
- **The connection model in worlds of any size:** the model left worlds of more than six parts to the engine. It is now asked about each group of neighbouring parts; there is no limit on parts any more. A friction exam of 160 worlds with hand-worked answers was added: it finds 20 of 20 cases on a flat floor and 27 of 80 beside a fixed platform, ramp or wall; there the engine's own calculation stands.

### Fixed

- **A part set a little aside no longer tips over:** two boxes met only where a corner of one was inside the other's face, so a block a few millimetres aside both ways rested on two points of a diagonal and fell. The corners of the faces' overlap carry it now: a stack of ten blocks up to 5 mm aside and 5° turned stands, moving 0.16 mm. Imported parts do too.
- **No part gets into another:** a cylinder lying on its side could fall through a box, and a box's edge across a cylinder's side could make no contact. Of 1920 random drops of every shape on every other, sixteen got in before and none does now. Bodies beside the sharp edges of imported parts are no longer pushed by a contact that is not there.
- **Balls no longer creep along a wall:** every ball's contact patch was taken as 6 % of its radius. It comes from its load, its radius and its material now (Hertz), and a ball spinning on the spot slows by exactly what that gives.
- **Thin walls stay in the strength mesh:** a wall about as thick as an element, or thinner, fell between the mesh's cells; a tenth of a ring with a 2 mm wall was solved.
- **Angular momentum is kept:** a body tumbling freely in empty space lost or gained up to 8 % of its angular momentum in ten seconds, colliding bodies up to 0.4 %. Both now keep it to the arithmetic's last digits.
- **Magnets that meet stay together:** two free magnets could turn themselves, and a pair stuck together could work itself loose. Their push is given at the step's start now and the two bodies' torques are held together.
- **Like bodies meeting head on part alike:** two identical balls rolling at each other parted at speeds 4 % apart.
- **The energy ledger:** the circuit's energy is counted over every step its solver takes (when a fuse blew inside a step, close to half of what had flowed was in no book); a joint is booked only for the motion it really stopped.
- **The interaction graph:** a part carried by open water, a magnet near a winding and sleeping bodies' contacts are in it too.
- **Worlds with many parts run several times faster:** the heat parts radiate to each other was set up from nothing at every step.
- **Files:** OBJ and PLY parts saved in millimetres open at their own size; three file parameters of the API can no longer leave the workspace.

## 0.15.2 — 10 December 2026 (Early access)

**The connection model's second version also knows bodies stacked on each other, on a fixed platform or ramp and against a wall; F1 0.991 on an independent exam. The contact, energy and API bugs outside tests found are fixed: boxes whose faces cross no longer pass through each other, chains that fold onto themselves no longer run away.**

### Added

- **The connection model's second version:** the first was trained on bodies resting on the floor in one layer; on stacked bodies and bodies on a fixed platform an independent run measured F1 0.71. The second was trained on stacks 2–4 high, fixed platforms, ramps and walls too, and knows a fixed body as its own kind. On an exam built by a generator other than its training one (floor, stack, platform, ramp, wall) it scores F1 above 0.95 on every kind, 0.991 overall. A world outside its scope is answered by its classical twin; `sim.plan` counts who answered the model's questions.

### Fixed

- **Boxes whose faces cross meet:** two boxes met only where a corner of one was inside the other, so two faces crossing like a plus sign never touched. A sliding door's tall narrow edge went through a wide short stop (77.5 mm) and Jenga blocks sank into the ones they cross (3.1 mm). Now the door stops at its stop and the block rests within 2 µm.
- **A chain folding onto itself no longer runs away:** when two links of a hinged chain touched, the chain's one-system solve and that contact fed each other and its speeds went to infinity in one step.
- **What a push gives is what the body gains:** the energy ledger booked a force's work over each substep's end velocity, so a body set going from rest was booked 5/4 of what it gained (two magnets: 81.0 mJ given for 64.8 mJ gained). It now uses the mean velocity and the books close within 0.01 %.
- **The API dates the bodies' state:** the physics runs in whole 1 ms steps and keeps the rest for the next, so after a step shorter than 1 ms the clock moved on while the bodies stood at the last whole step. `sim.step` and `object.get_pose` now give `state_time`, the moment the state is of.
- **A pin's voltage by the part's name:** `circuit.voltage` read "object:pin" by the object's id alone; "Secondary:1" was not found and an open secondary winding's voltage could not be read.

## 0.15.1 — 9 December 2026 (Early access)

**The general physics engine's frame is in: each object one physical record, 48 operators that describe themselves, the engine's own interaction graph and a physics compiler that builds the step's order from the operators. Benchmark worlds with analytic results and a random physics laboratory check every release; the laboratory found a contact bug on its first round. The first learned model comes with the app.**

### Added

- **The engine's step in the API:** `sim.operators` lists the world's step as 48 operators, each with the state it reads, writes and adds to, the kinds of power it exchanges, its cost in the loaded world and the energy the ledger booked under it. `sim.plan` gives the order the compiler builds: who gives which field to whom, the loops that feed each other (current, loss, temperature and resistance; a drive and its shaft). `world.graph` gives the engine's interaction graph: joints, cables, contacts, ropes, heat paths, magnets' pulls and pushes, a liquid's and a gas's push, two windings' coupling, light on a sensor, each edge with its measure (a contact's force, a rope's tension, a heat path's conductance, a mutual inductance…).
- **The first learned model comes with the app:** the connection model for rigid parts and heat tells ahead which couplings are active between parts in a world (contact, friction, heat conduction, friction heat, friction that changes with temperature). Trained on this machine on 7478 random setups; on 1121 setups it never saw it finds contacts at F1 0.95, friction 0.94, heat conduction 0.91. The engine runs it in our own code in 10 ms, sets its advice against its own contacts every half second and gives the agreement in `world.couplings`; for now it skips nothing. Worlds outside its scope (over 8 parts) and a model file that fails its check stay classical. Its training setups were bodies resting on the floor in one layer: on stacked bodies and bodies on a fixed platform an independent run measured F1 0.71; until the next release such worlds count as out of its scope and are answered by the classical twin.
- **Idle work is skipped:** a computation with nothing to apply to in the world (no gas vessel, flexible part, bearing, fan or magnet) does not run in the step.
- **Benchmark catalogue:** seven new open worlds with analytic results run through the API in every test round and are checked against theory: a block pushed against friction, a frictionless and a rough 30° ramp, a ball pushed into rolling, Atwood's machine on a rope over a hinged pulley, a 10 kg block on a 10 g shim, an aluminium block heated with 20 W, and magnets with unlike and alike poles facing. All within 0.5 % of theory; the numbers are on the validation page.
- **Centre of mass in experiments:** `.cx`, `.cy` and `.cz` read an object's centre of mass.

### Fixed

- **A bar crossing a plate's edge stops on it:** two boxes met only by their faces and corners; a long thin bar falling across a fixed plate's side edge had no corner inside the plate, made no contact and went through a 20 mm plate at 1 m/s. Boxes now also meet edge across edge. Found by the random physics laboratory.
- **A rolling ball's speed is its own:** experiments read an object's speed and path at the base point that turns with it; a rolling ball's speed read anywhere from 0 to twice its own and its path ran long. Speed and path are now the centre of mass's.
- **Turning the fast mode off restores the flexible parts' step:** turning it off put back the fine substep of the moment it was turned on; the rest of a run with flexible parts did twice the work.
- **An MDF part touches as MDF:** an MDF part took wood's friction and bounce; it slid 113 mm from 1 m/s instead of 91 mm.

## 0.15.0 — 8 December 2026 (Early access)

**The general physics engine's first release: mechanisms start working from basic physics, with no code written for each. Gears you draw mesh tooth on tooth, a rope turns its pulley, magnets attract and repel by their poles, coils induce in each other; the bugs the external review of 0.14.1 confirmed are fixed.**

### Added

- **Draw a rope:** a new tool in the Attach group lays a mechanical rope. The first click ties one end (on a part or the ground), parts clicked after it are pulleys the rope goes round, a double click or a click on the ground ties the other end; the rope's way shows while you draw. Ropes are drawn where they lie and along the simulation's way while the world runs; in the scene tree's Ropes section a rope's card sets its length, diameter, material and the friction on each part it goes round. In the API `add_rope` and `remove_rope`.

### Fixed

- **A rope turns its pulley:** a rope passed a part at fixed points; the pulley carried no load and did not turn. Now a rope wraps round parts, keeps its length, turns the pulley by its friction and slips past the friction limit. Atwood's machine with the pulley's inertia, a frictionless pulley, the capstan and a 2:1 block and tackle are within 0.2 % of their textbook values, with no relation written for any of them.
- **Drawn gears mesh tooth on tooth:** a solid extruded from an outline (a gear, a sprocket, a cam) was split coarsely for collisions, which closed the tooth spaces; two gears met as discs, pressed into each other and jammed. The outline is now split exactly: two gears of 20 and 30 teeth with no gear relation turn at −0.6678 by contact alone (their teeth say −0.6667).
- **Magnets by their poles:** two magnets always attracted, as a magnet and steel do; now alike poles repel, unlike attract, and each turns the other towards its field.
- **Coils induce in each other:** an inductor placed in the world had no field; two side by side never coupled. Now each is a winding in its body, coupled to the windings near it by their mutual inductance from where they are and how they face.
- **A heavy load rests on a light part:** a 10 kg load on a 10 g block sank 1 mm into it, a much heavier one 20 mm; now loads up to 100 000:1 rest within a few micrometres.
- **An invalid state stops the run:** a step that took a body's position or speed to a value that is not a number (NaN, infinite) spread it through the contacts and joints; now every body goes back to the last good step, the run stops and names the body, the deepest contact and the most open joint.
- **A blowing fuse's energy is all heat:** what a fuse let through before it opened between two thermal steps heated nothing (85 % unexplained at 1 Ω); losses are now summed over every physics step and the energy books close within 0.04 % at every load.
- **A friction of 0 is frictionless:** an explicit 0 fell back to the material table; a frictionless 20° incline slid at 0.59 instead of 3.35 m/s².
- **A torque alone turns the part:** a constant torque on a part with no constant force was not applied.
- **The API's numbers keep all their digits:** every number was rounded to 9 decimals (0.04 µL/s read 0); now full precision.

## 0.14.4 — 8 December 2026 (Early access)

**The camera pans smoothly: panning and orbiting no longer stand still and jump.**

### Fixed

- **Smooth panning and orbiting:** the World view, the Part editor and the PCB's 3D view moved the camera on every mouse event; a busy frame let the events pile up and the next took two frames' worth, so the view stood still and jumped while the frame rate stayed high. The camera now moves once a frame, to where the pointer is when the frame is drawn. Measured with a pointer swept at a steady speed, the frame-to-frame speed spread fell from 42–62 % to 11–16 % and the frames that did not move from 7–17 % to none (ps5-plane, arazi-parkuru, mini-drone).
- **The follow camera keeps a pan:** a pan while the camera follows a running part leaves the view where it was panned to; it was pulled back to the part every frame.

## 0.14.3 — 8 December 2026 (Early access)

**The lights finished: a selected light's reach and cone are dragged in the view, the sun is the environment's own light (dragged round the sky, its own lux reaching the sensors), and a world can be drawn through one camera's exposure.**

### Added

- **Light handles:** a selected light's reach (a point light's circle, a spot's axis where it ends in the air), its cone and its full-strength core are dragged by small squares in the view; the value shows in the view's line as it moves and letting go is one undoable edit.
- **The sun:** the Environment's light row is the **Sun**. Picked, an orange square stands where the sun is and is dragged round the sky (elevation and direction), the view lit from there as it moves. The sun has its own illuminance (**Sun (lx)**, 0 by default, as before): light sensors receive it by its cosine where nothing shades them and off what it lights (50 000 lx from 60° gives an upturned sensor 43 301 lx, a board over it 0). `world.describe` gives the sun, the room's light and the exposure (`environment.light`).
- **Exposure (EV100):** a world can be drawn through one camera's exposure: the room's light, the sun, the scene lights and the LEDs by their lux against full white at 1.2·π·2^EV lx (EV 7 an office, EV 15 the sun). Off (the default) each light keeps its own scale, as before. It changes the picture, not the physics.

### Fixed

- **The view is lit from where the sun is set:** the view drew a fixed light from 53° · 307° whatever the world's light direction said, while the sensors (reflectance sensors' sunlight) took the setting; the view now takes it too, and the setting's default is that direction, so a world that never set it looks as before.
- **The terrain tools fit a short view:** at 200 % display scale on a 1080p screen the Terrain mode's fourteen tools ran past the view's bottom (Paint and Road out of reach); past the view's height they now flow into a second column.

## 0.14.2 — 8 December 2026 (Early access)

**World editing reworked: the terrain is a mode on the view's tools rail, the brush shows where and how much it works, the textures are sharp and a ground grows to a kilometre; adjustable lights light the scene. A world edited through the API no longer loses its ground.**

### Added

- **Terrain mode:** the view's tools rail starts with two modes, Object and Terrain. In Terrain the rail's tools are the ground's (raise, lower, smooth, flatten, set height, noise, erode, terrace, pinch, smudge, ramp, stamp, paint, road) and the wide panel on the right is the chosen tool's: its brush as sliders with typed values, what the tool takes, the surface layers as tiles of their own textures, the history and the ground's size. The palette's tabs are one row of icons; the terrain's objects (stones, trees, cones) are in Environment, with pictures.
- **The brush shows where it works:** under the brush the ground's height points stand as small squares, each as large as the brush works there, so the ground's shape, how fine its grid is and the brush's falloff can be read; raising blue, lowering orange, smoothing white, painting in the layer's colour. Flatten and Set height show the height they pull to as a disc.
- **Brush shapes:** a circle, a square, an uneven rock outline or a blotch broken by noise, turned by its rotation (Q / E, or typed). A brush's radius goes to 100 m (it was 25 m).
- **Terrace, Pinch and Smudge:** Terrace (U) turns a slope into flat steps of the height set; Pinch (I) draws the ground's shapes towards the brush's centre, with Shift pushes them out; Smudge (O) carries the ground under the brush along as it moves.
- **Paint eyedropper:** Ctrl+click while painting takes the surface layer under the pointer.
- **Larger grounds and Extend:** up to 2049 × 2049 height points (a kilometre square at 50 cm, 40 m at 2 cm; it was 1025 × 1025). **Extend** adds metres on one side and leaves what is sculpted and painted where it is. With a terrain the Environment tab's floor is the terrain; without one the floor goes to 2 km.
- **Scene lights:** point, spot, directional and area lights as objects of their own (Environment → Lights) or as a component on any part (Add component → Light): lumens (lux for a directional light), colour temperature in kelvin, a reach, a spot's cone and the share of it at full intensity. A light shines along its object's −Z and is aimed with the rotate handle. Light sensors receive it by the same model as the LEDs: an 800 lm bulb a metre above a sensor gives 65 lx (64 by the inverse square). A selected light shows its reach, cone or direction as lines. API: `world.edit` → `add_light`; `world.describe` lists the lights.
- **The world palette shows its parts:** every row that puts a part, a shape, a wheel, a propeller, a gear, a vessel or a cell part into the world has a small picture of it; held under the pointer, the picture large and its sizes.

### Changed

- **A terrain world is out of doors:** behind it the sky's colour by the sun's height, under it a plain in the tone of the ground at its edge (the void round it was black). The camera reaches across a large ground (it was cut at 200 m).
- **Sharper ground textures:** about 3 mm a pixel close by (every chunk had 1 cm); the tile's repeat does not show; where two layers meet, the stones and grains of each come through first.
- **A release's page lists what people download:** the setup, the portable app, the headless packages and the checksums. The setup's components (the `.rwpack` files) live in a release of their own, `packs`, and the setup downloads them from there. A release is published only after its setup has installed a copy over the internet and the copy has tested itself.

### Fixed

- **An API edit no longer takes a world's ground away:** `world.edit` built the world again without its terrain and embedded designs; `world.save` wrote it without `terrain.bin` and `edit.undo` did not bring them back. Every copy of a world now carries them: an edit and its undo, an experiment's runs, a render, a calibration. `world.load` takes a world file in base64 too (`world_data`).
- **A terrain stroke ends when the mouse is taken away:** a stroke whose button-up never reached the view (a window in front, a dialog) went on every frame, sculpting and remeshing the ground.
- **Erosion at each soil's own angle:** every slope settled at 30°; now at its layer's angle of repose: sand 34°, gravel 38°, grass and dry clay 45°, mud 20°.
- **No light steps along a road's edge:** the ground's wetness shade took the nearest point's layer; each layer is shaded by its own wetness.
- **The tools rail stays on top:** the selected part's label and mini bar no longer stand over the view's tool strips.
- **An update's size:** the other architecture's packs are no longer counted; a full x64 copy updating from 0.14.0 shows the 50 MB it downloads, not 190 MB.

## 0.14.1 — 8 December 2026 (Early access)

**Fixes for what the first use of 0.14.0 showed. A flying plane no longer jumps back and forth, Record starts where the world is, and a stress render solves every part ticked and gives its memory back.**

### Fixed

- **A flying plane no longer jumps back and forth:** the simulation publishes poses at uneven moments and each frame drew the newest, so some frames stood still and the next jumped. A frame now draws between the last published states by a clock of its own that keeps the run's pace and never goes back. Flying the motor glider, the drawn speed's unevenness fell from 1.18 to 0.33.
- **A selected part's outline stays on it:** while the view panned, the blue outline ran a frame ahead of its part. Frames are no longer recorded on a separate render thread by default.
- **Record starts where the world is:** in a running world Record no longer stops it and starts it again; the recording starts from that moment. The inputs are journalled from every run's start, and the render steps to that moment with them unrecorded.
- **Every ticked part is solved:** the stress render solved only the first 12. A propeller's stress is now its blades', a slender bar a blade long, not the disc it sweeps.
- **Render memory:** a mini-drone stress render went up to 5.5 GB and kept it afterwards. It now peaks at 1.7 GB in the same time; a running world's frame rate is unchanged.
- **The render window:** its title bar follows the theme; the results pane's height drags; in Results › Timeline the left button dragged scrubs back and forth, the middle button pans.
- **Every window's title bar follows the theme:** no white title bars on a dark theme.
- **The maximised window's status bar:** Windows put the window 7 px past the work area on every side, and the status bar's lower half sat under the taskbar. The content now stays in view.
- **Right click in the project explorer:** the Schematic, PCB and Code rows and a board's row opened an empty strip; they now have their own menus.
- **The ground seen from below:** a grid of green skirts between its chunks showed. The ground is now a closed, earth-coloured body.
- **No explanation text:** the Terrain, Cell, Drive, Wireless, ready parts and components catalogues and about twenty options show their names only; eleven buttons lost their sentence tooltips too.
- **Simulation › Virtual gamepad:** the on-screen gamepad opens from the menu too. The gamepad's distance to its ESP32 can be changed while the world runs.
- **The motor glider's pod is closed:** a 2 mm balsa hatch is screwed onto its open top.
- **Percentages in English:** "41%", not "%41", the setup's download line too.
- **Slowing down on loose ground:** a wheel rolling on grass, sand or other loose ground pressed its rut every step, and the whole terrain's vertices were scanned again; on a fine terrain a step took three times as long. Only the changed cells are looked at now: on grass at 5 cm cells a step went from 0.38 ms to 0.11 ms.
- **The setup's download page:** the component in hand was named three times, with an empty log box under the rows. The heading now shows the step and its place (Downloading 2/4); each component's bytes and time left stand in its own row; the log is on the last page; the bar is flat blue in both themes.
- **A script or FMU in its own process, a PLC or a board over TCP, in a busy world:** their answers were waited for on the .NET thread pool, and with the world's physics keeping it busy a sandboxed script was stopped as "did not finish its step in 5 s" with its answer already there (an FMU likewise), and a PLC on the same machine or a board over TCP "did not answer in 1 s". The answers are now read, and the connections made, on threads of their own.
- **Sandboxed FMUs and C# scripts run at low integrity on every profile:** a profile without the low-integrity temp folder gets it made.

## 0.14.0 — 7 December 2026 (Early access)

**Real hardware, digital twins and new physics. A real board, PLC or robot runs in the loop with the simulation and a measurement calibrates the result; the strength analysis grows to creep, topology, random vibration, cracks and laminates; a world holds a flow box, sand that keeps its tracks and sound; the physics step adapts to each body and the 3D views draw on a thread of their own.**

### New

- **Real hardware in the loop:** a real board drives a world over its serial line; a real PLC drives the simulated machine over Modbus TCP; a real robot's live shadow shows in the world; a robot's ROS 2 bag and its board's serial log play beside the simulation; a run can be held to the wall clock.
- **Calibration against a measurement:** a result with its measurement and its formula on one chart; parameters fitted to the measurement.
- **New kinds in the strength analysis:** **Creep** (Norton–Bailey, with temperature and a changing load), **Topology** (a volume fraction, kept faces, the result added as a part), **Random vibration** (a PSD table, the RMS stress, safety against 3σ, the life in hours), **Crack** (K_I, K_II, K_III, J, growth under load cycles); also buckling, a fatigue life map, large displacements, plasticity, contact between parts, a mode table and mode shapes, a mesh quality map.
- **Laminates:** plies, forces and moments in a part's Material tab; the first ply failure and the plies' stresses by classical lamination theory.
- **Flow box (CFD):** in the world's Environment tab; pressure, velocity and periodic faces, solid and porous regions, pressure loss and flow rate, vortex shedding and the Strouhal number; the box is drawn in the view.
- **Soil:** a Sand and soil template; wheels leave tracks and sink, dug soil is carried and poured, moisture changes the soil.
- **Sound:** motors, gears, propellers and impacts sound in the world from where they are.
- **Documents without the app:** technical and assembly drawings, a board in 3D, PLC programs drawn, and charts (doc.render).
- **Experiments and data:** experiments in the background with a budget, Monte Carlo, multi-objective and constrained design optimisation, two experiments compared at the same moment, synthetic training data (pose, grasp and physics labels), results as Arrow, HDF5, Parquet, XDMF and STEP.
- **Sensing:** a thermal camera, GPS and IMU fusion, 2D SLAM, an object detector sensor, a camera's depth of field.
- **Windows on ARM:** the setup brings ARM64 components; the ESP32 capture and the Open CASCADE bridge run on ARM64; x64 FMUs run in an x64 helper.
- **Setup and updates:** updates download only what changed; check and repair the installation; a download speed limit; versions side by side.
- **Code editor:** find and replace, a themed right-click menu.

### Changed

- **The 3D views draw on a thread of their own:** the window does not wait for the GPU, and a running world waits less for the window.
- **Adaptive physics steps** in the scene tree's Environment group (Physics step: Fixed or Adaptive).
- **The docs site is rebuilt in both languages;** the site reads the roadmap live.
- A thin part's stress solves twice as fast the first time; radiation views sleep while the world stands still; radio obstacles shadow by diffraction round their own shape.

### Fixed

- A part sized in its Size fields is analysed at that size; the strength analysis's Stop takes the first click; percentages are written as the language writes them.
- A fault or a hard landing no longer stalls the running world for up to 60 ms; a wire inside an assembly no longer shakes it.
- A driven wheel on sand no longer loses ground at low slip; a wheel standing on sand sinks the same from any start.
- The code editor's right-click menu is themed; File › Recent tells worlds of the same name apart; the startup splash no longer stays over the studio.
- No sentences under the controls in Settings and the inspector.

### Physics

<!-- [fizik-0.14] -->
- **Adaptive physics steps:** each body takes the substep its own error estimate allows, finer after an impact, longer in free flight.
- **Topology optimisation on a part's own mesh:** the strength analysis's Topology kind, at a volume share; the result is added as a new part.
- **Frictional contact in the finite element solver (Coulomb),** checked against the theory's block cases.
- **Momentum books for cables:** plugs push their parts as they push the wire, and a hanging wire's weight rests on its parts.
- **A much cheaper magnetic field between cables:** wires moving together no longer rebuild their field every step.
- **An experimental divergence-free liquid solver (DFSPH) and Akinci surface tension.**

### API, analysis and embedded

- **Flow box (cfd.solve):** pressure, velocity and periodic faces, porous regions, pressure loss and flow rate; in a flow followed in time, the vortex shedding frequency and Strouhal number; a diverging flow stops at once.
- **Fracture mechanics:** cracks in parts (part.crack) with K_I, K_II, K_III, J and Paris growth; delamination in composites and laminate analysis (part.laminate: ABD, Tsai–Wu, Hashin, first-ply failure).
- **Random vibration (PSD) and multi-step load studies;** linear bearing life and the tension and shear split in bolted joints (world.life).
- **FMI 2.0 and 3.0 world FMU export (world.export_fmu);** C# scripts can run in an isolated, limited process.
- **GPU rigid-body batches:** thousands of variations of one scene in one go (experiment.gpu_batch), 16–22 times faster than all the processor's cores.

## 0.13.0 — 6 December 2026 (Early access)

**Performance, reliability and integration. An assembly opens in its own environment and goes into a world with its joints; wires heat, fuses blow, magnets draw their field; the headless API is reliable, queryable and undoable.**

### New

- **The assembly in its own environment:** **Try in a world** (F5) instead of Run. Picking the second face or axis opens a mate panel (the relations that fit, a distance or angle typed). The tree shows each part's freedom and a **Mates** folder; a shaft and hole's fit (clearance, transition, interference) is read from the parts' meshes, and interference is found with the real meshes. The mates become the world's joints; a ruler (M), the joints and the clashes are in the view.
- **Going to what a part is elsewhere:** a part's right-click **Go to** menu in a world or an assembly leads to its circuit, its PCB and its code; the schematic has **Show in assembly**. What is tied to the picked object gets a dashed box.
- **Material editor:** the stress–strain model (its yield and tensile points dragged or typed), the S-N curve on log axes, E and the yield against temperature. **Import CSV…** reads a measured curve and fits it (E, 0.2 % offset yield, tensile strength, break; Basquin). A library material never changes: a copy is kept in the project, and the rigid bodies, flexible bodies, FEM, heat and fatigue use it.
- **Wires that heat:** a cable is copper of its gauge in PVC: it heats with its current, glows, its insulation softens, smokes and burns, it melts through and an arc burns across the parted ends. An incandescent lamp's filament and a fuse's element are the same model; a **Bare wire** part (nichrome, tungsten, copper, steel, aluminium).
- **Fuses and protection:** fast and time-lag glass, ceramic and blade fuses by their standards' curves; a **Fuse box**; B, C and D **circuit breakers** (thermal and magnetic release, opened and closed with a click); a **residual-current device** (30 mA).
- **Magnetic field:** current-carrying cables, coils and magnets in one field; a **Magnetic field** overlay in the world view (field lines and a strength map); induction in a coil, eddy-current braking in a conductor.
- **The new physics in renders:** in the replay wires glow, darken, part and arc as they did; the magnetic field is recorded ten times a second and drawn; the analysis tree lists the hottest wire and the moments a wire melted, an arc struck and a fuse blew (a click goes to the moment). The render window is one workspace on the shared panels, with an analysis tree.
- **Tutorials:** the start page lists the learning path's five levels and nine step-by-step tutorials (part modelling, building an assembly, analysis and render; liquids, heat and steam, cloth, air, flexible bodies, a wire heated by its current).
- **Managing projects:** a recent project's menu (open, rename, show in Explorer, duplicate, pin, remove from the list), **All projects**; a project from an older version is converted to this version's form and what changed is said.
- **Editors:** an object's own turning point; an eye, a lock and a ghost on the scene tree's rows; an **Environment** group (light, wind, gravity, cameras); a layer bar and one Fabrication section on the PCB; the part editor's feature history panel with a rollback bar; Add component finds settings too; settings are searched from the command palette.
- **API and headless:** every method's schema (`api.schema`, `api.openrpc`); undo, redo and dry runs for edits; an id and a record for every run; result queries (`analysis.query`), geometry queries, running until a condition (`sim.run_until`); sensors on one clock with their noise-free value; contact forces; the magnetic field (`field.*`); documents as pictures (schematic SVG, PCB SVG/PDF); a headless camera up to 4096 pixels, sections and see-through drawing; why an experiment failed (`experiment.diagnose`).
- **Setup:** its progress in full detail, in the app's look; a report of what it did (`/REPORT`), installing another release and a list of its switches.

### Changed

- **Choices as icons**, and small text at 4.5:1 contrast at least in every theme (WCAG AA).
- **Facts as small tables;** no explanation lines in the views, field labels only a name and a unit.
- **Every template opens framed;** template schematics show their supplies and ground as their own symbols.
- **An experiment's runs go side by side on the cores:** eight runs of the servo arm with its board's code take 1.8 s instead of 12.0 s. The air and stress solvers are faster with vector instructions.
- **Named as an engineering environment:** the vehicle examples and templates are called vehicles; the app calls the assembly document an assembly.

### Fixed

- The mass box shows a part's mass and a typed mass stays when the material changes; a metal, wood or glass body weighs its whole volume, infill lightens only a print.
- After the window grows or goes full screen the selection box and handles follow the part at once; full screen also covers the taskbar.
- A ball fixed to an arm or a rocket was free in a socket; it is welded now, and only a ball under its part is a caster.
- A block sinking onto the floor of a glass of water sometimes leapt back up and threw the water out; it stays down now.
- Names the user gave are no longer translated; a number box selects its whole value on the first click.
- Turkish reports on the Linux headless package.
- API: misspelt material, liquid and parameter names are refused with the likely one; a snapshot keeps the world it was taken in; a new world does not start with the last one's results.

### Physics

<!-- [fizik-0.13] -->
- **Magnetic fields:** every current-carrying wire and coil makes its field, a magnet its own, and they add up. Two parallel wires attract or repel, a compass and a magnetometer read the world's field, a Hall sensor reads a magnet.
- **Natural frequencies and resonance:** a mechanism's modes come from its joints, springs, servos and gravity. A motor or propeller running near one raises `resonance_near`.
- **Thermal stress in the strength analysis:** temperature node by node (from the world or from the part's own heat conduction), a material per element (a bimetal strip, a layered board), stress layer by layer. A held bar, a plate hot on one face, a bimetal strip and a fin match their closed forms.
- **Properties change with temperature:** structural steel follows EN 1993-1-2, aluminium 6061-T6 its handbook curves, a plastic softens through its glass transition. Flexible bodies, joints, the strength analysis and the world's heat all use them, and the energy ledger counts heat as ∫c_p dT.
- **The mesh refines itself where the error is:** an error estimate per element, refinement in a chosen region or round by round, and pressure, elastic supports, symmetry planes and bolt preload on faces. A plate with a hole converges on its textbook stress concentration.
- **Measured material curves and permanent set:** a material with a measured stress–strain curve hardens along it in the plasticity analysis; a part loaded past its yield keeps its permanent set when the load is taken off.
- **Friction per pair of materials:** static and kinetic friction and a Stribeck curve per pair, set in the inspector or through the API. Stick–slip on a belt follows the closed form.
- **Momentum ledger:** beside the energy ledger, the bodies' momentum by source (gravity, the ground, the air, wheels, propellers, damping, and each outside push by its own source). What no source booked is reported.
- **Validity warnings:** past Mach 0.3, hotter than a material's tables, a Biot number over 0.1, a vibration too fast for the time step, strain over 5 %, a liquid compressed past 3 %, a wing under Reynolds 20 000, a MOSFET past its ratings. Each is reported once going out of range and once coming back.
- **Gear play and cloth:** a servo's backlash, and cloth colliding by its triangles as well as its points (a tablecloth drapes over a table's edge).
- **The start of a run:** parts placed into the floor are set on it, and cables settle before the first step. A model's jumper wires no longer swing for seconds after Run.
- **Parts at their temperature:** an LED's light and forward voltage follow its datasheet's curves with its junction's temperature.
- **Floating parts and liquids:** in open water the submerged volume, centre of buoyancy and metacentric height; a container's liquid and the flow through a section are measured.

## 0.12.0 — 4 December 2026 (Early access)

**Physics depth and validation; a project-centred interface. An energy ledger across the solvers, liquids, heat and contacts seeing each other right; a project is a folder, the explorer the one way round, and a robot and an analysis are documents of their own.**

### New

- **A project is a folder:** **New project** on the start page (a name, a place, a template). The explorer is the one way round: its **+** adds a circuit and board, a robot, a part or a world; its right-click renames (the worlds that use the document follow the new name), duplicates, exports, imports and deletes. The project open last comes back at the next start.
- **Template covers:** each template's cover is drawn in 3D from the template itself (a circuit's board and parts, a robot's robot, a world's scene); circuit, robot and world templates in one list, with no kind tag. The New project window shows the chosen template's cover.
- **A robot is a document of its own:** a file holding its own Assembly; it takes boards and parts from several projects and is placed in a world as a robot linked to its file. A project's Assembly can be saved as a robot document.
- **An analysis is a document:** a saved render (.rwanalysis) remembers its world, opens from the explorer with it and saves back to itself; **Run again** and **Run every study in turn** (a render queue).
- **Parts live-linked to their models:** saving a model on the Part page updates its parts where they stand in the open Assemblies and worlds; a world opened later says which changed.
- **Hover previews:** the explorer's, the scene tree's, the circuit's part list's rows and the template cards are one line; the details open in a card after a moment's rest.
- **Frequency response and transient load in the strength analysis:** a part's natural frequencies, its amplitude against frequency when the load swings (each mode a peak), its displacement under a sudden load or a knock; the dynamic amplification. API: `part.frequency_response`, `part.transient`.
- **Render:** the force flow (how the load goes through the joints, the parts see-through); contacts and the impacts between frames, radio links, the arms' workspaces, the batteries' warming and the circuit's efficiency; fields inside the parts (sections and iso-surfaces); the thermal camera's hottest spots; the energy ledger's flow diagram.
- **3D view:** ambient occlusion, light bent by glass and water, see-through layers in any order, measured surface roughness with relief, copies of one mesh in one draw; PNG, MP4 and saved camera views from the World view.
- **Parts and machines:** cased fans, heaters and Peltier modules, a liquid pump, a solenoid valve for liquids, a single-acting cylinder and a rotary actuator, an emergency stop, a safety relay and a guard door switch; eleven parametric robot parts; a production line template.
- **Magnetic force:** a permanent magnet (any part can be one: N35 … N52, ferrite), a linear solenoid and a holding electromagnet pull steel; the magnet within 8 % of its datasheet, the solenoid within 10 % of its curves.
- **3D air, both ways:** with the "3D air" component a part flies in its own flow box in the world; the air pushes and bends it, and it moves the air. In the flow solver, local refinement (a nested fine box), a rotating geometry (Magnus) and high-Reynolds validations; stall along a finite wing's span.
- **Circuit and PCB:** DC sweep and part value sweep, FFT on the scope, the PCB heat layer, comparing a version side by side (File → Earlier versions → Compare), function block diagrams for the PLC (FBD), the measurement graph.
- **Part page:** flexible regions and living hinges, measuring as CAD does, imported meshes mended, properties in tabs, the library as an Add panel.
- **API and headless:** `energy.balance`, `sim.accuracy`, joining with `world.edit` (`join`), `start: rest`, wheel odometry, the board, the part and the assembly built through the API, headless cables plugged where the app's models put the pins.

### Changed

- **A denser interface:** the automatic scale no longer enlarges on a big screen, text and rows are smaller; the schematic is drawn as a technical drawing with fine lines and small type; the panels, the dialogs and the start page carry no explanation text, and tooltips are only a name and a shortcut: names, values, states and warnings stay.
- **One toolbar per page:** the PCB's view strip over the board moved into its toolbar, the rare actions into **…** and the command palette.
- **The same navigation in the three 3D editors:** Part, Assembly and World take the same mouse (the middle button turns, Shift+middle and the right button pan) and the same view cube; the right-hand panel is **Properties** on every page.
- **One spacing system:** margins on a 2 px scale, by their tokens; the token check watches spacing too.
- **Logo and file icons:** the logo sits in no box anywhere (in the app in the theme's text colour, round on the icon); the file-type icons are one colour, no words, the symbol alone.
- **First-robot guide:** offered only on the first start (**Skip** passes it), afterwards **Help → First robot guide**; no button on the start page. An **Empty project** card on the start page.
- **An edit in the World rebuilds only what it changed:** an edit in the ×4 scenes takes 30–50 ms.

### Fixed

- The render's explanatory drawings (trails, arrows, force bars, streamlines, sections) cast no shadows.
- Plots no longer draw false spikes on dense data.
- The start page could lay itself out for ever.
- A .rwanalysis opened from the explorer was read as a circuit project.
- The stress at a hole's edge depended on where the mesh's grid fell on it.
- Physics had slowed down up to eight times in contact- and flight-heavy worlds.

### Physics

- **Cloth, paper and domes:** a part set as cloth is a sheet that stretches, shears, bends and twists as its material does, drapes over a table, flaps as a flag and slides or holds on a slope by its friction. Paper keeps a fold where cotton opens out again, and falls at a flat sheet's speed. A sheet laid on a sphere is a dome that carries a load as a shell does.
- **Open water:** a pool, a lake or a stretch of sea, with waves and a current, too large for particles. Boats, buoys and underwater robots float in it by the water under its local surface; a hollow hull floats until water comes over its rim, then swamps.
- **Parts bent too far:** a flexible beam's bend hardens as its material does, a flexible plate keeps a permanent bend, and a strip bent past its elongation at break snaps.
- **Contact and friction:** a ball's blow follows Hertz's contact from both materials; friction is higher just before sliding starts (stick–slip) and lower on a wet surface; a thin film of liquid between two faces cushions them as it is squeezed out.
- **Heat:** parts radiate to one another, grow with their temperature (a shaft can seize in its bush), frost in the cold and build pressure in a closed vessel that lifts its lid.
- **Fast spinning parts:** a wheel or rotor spinning fast on a moving frame precesses as a gyroscope does.
- **Flexible parts against rigid ones:** a ruler on two supports sags as beam theory says; held between two jaws it holds or slips by their friction.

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

- **A falling sheet falls as it does:** a thin plate joined to nothing (a sheet of paper, a card, a loose plate) no longer only drags through the air. Andersen, Pesavento and Wang's (2005) falling-plate model, in three dimensions, gives it lift from its travel and its turning, drag by its angle and the air it carries: it flutters or tumbles. An aluminium plate falling in water flutters within 11 % of its measured speeds. The **A4 paper drop** template comes down 1.5 m in about 1.6 s.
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
