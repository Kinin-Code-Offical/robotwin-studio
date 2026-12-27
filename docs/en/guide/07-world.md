# 7. World

The **World** page is where everything comes together. Put the boards you designed, catalogue parts, mechanical bodies and 3D models into an environment with real physics, connect them with cables, join them with screws or hinges and run them all together. The circuit, the boards' firmware, the radio and the physics are computed at the same time, step by step.

![A two-axis servo arm driven by an Arduino](../../images/en/world-servo-arm.png)

![Running: the Arduino turns the two servos in turn, the arms turn with them](../../images/en/world-servo-arm-run.gif)

## The same navigation in the three 3D editors

Part, Assembly and World take the same mouse: a middle drag or an Alt+left drag turns the view, a Shift+middle drag or a right drag pans it, the wheel zooms; a right click without a drag opens the menu. In Assembly and World a left drag on empty space turns the view too (on the Part page it box-selects there). The three have the same view cube in the top right: a click on a face or a corner looks from there. On the Part page the perspective/orthographic and fit-all buttons stay under the cube. The right-hand panel is **Properties** on every page.

## Properties: an object's inspector

The **Properties** panel on the right (the object's inspector, named as on the Circuit, PCB and Part pages) shows only the sections the selected object really uses: first its name, position and orientation, physics (fixed, material, mass), size and look, then the sections of its kind (board, component, wing linkage, shell, switch, controller). The extra physics a body can be given (**Shell**, **Pressure vessel**, **Recovery parachute**, **Air (custom setting)**, **Behaviour**) appear only when they are on, with **Remove** in their header; the others are under **Properties → Add component**.

The inspector is made of component cards: **Position and orientation**, **Physics**, and sections by the object's kind (kinematics, vehicle, shell …). A click on a card's header folds it (remembered while the app runs). The ⋮ menu in the header: on **Position and orientation**, copy the position / rotation and paste it onto another part, reset the rotation, drop to the floor; on **Physics**, reset; on every card, fold / unfold all. **Add component** opens a searchable list: it filters as you type, categories open their own list, Enter adds the first; what the component under the pointer adds is described under the list. An added component arrives in its own card, open, the view scrolls to it and the card is marked for a moment: its settings (a shell's wall and cable holes, a parachute's canopy and opening time, a vessel's gas and nozzle …) are right there. A joint's spring, bearing or gear link opens under that joint in the **Mechanical joints** card. A component comes off with **Remove** in its card's header or ⋮ → **Remove component**. The **?** in the header opens the guide at that component's section (a card without one searches the guide for its name). The shell, pressure vessel, parachute and fault scenario have a box in their header: untick it and the component is off, the run behaves as if it were not there (a shell is a solid body again), but its settings are kept and come back as they were when it is ticked again. These components' ⋮ menu has **Copy component** and **Paste values**; on a part that can carry the copied component but has none yet, any card's ⋮ menu offers **Paste as new component** (a shell only onto a box, never a shell and a vessel on one body). The **Physics** card's ⋮ menu copies fixed, material, infill, mass, damping and frozen axes onto another part.

## Opening a world

- **New world** (Ctrl+Shift+N): an empty workshop on endless ground.
- **Put this circuit into a new world**: puts your open circuit into a new world as a board.
- **Open…**: a saved `.rwworld` file.
- **World templates** (home page or **File → From a world template**):

| Template | Contents |
| --- | --- |
| Empty workshop | Endless ground, 25 °C |
| Two boards connected by cable | A 9 V power board and an LED board on separate PCBs; the LEDs light once two cables connect them |
| Two-axis servo arm with Arduino | An Uno drives two SG90 servos; the second servo is screwed to the first one's horn |
| Stepper Z axis with Arduino (lead screw) | An Uno turns a NEMA 17 through an A4988; a T8 lead screw lifts the carriage 40 mm and lowers it with a speed ramp |
| Arduino, LCD and OLED (I²C wired) | Uno, 16×2 LCD, 128×64 OLED and a potentiometer on I²C cables |
| Two-wheeled car (real physics) | PLA chassis, two TT motors and wheels on one axle, ball caster, 4×AA pack |
| Ultrasonic distance sensor and obstacles | An HC-SR04 really measures the obstacle in front of it |
| Battery, motor and wheel | A 4×AA pack drives a TT motor with a wheel on its shaft |
| Factory cell (robot arm + conveyor) | Six-axis arm, conveyor belt, light curtain |
| Production line (sorting, robot, safety) | A 2.8 m conveyor, a PLC's sorting station (photo-eye, pusher, reject bin), the arm palletizing, an emergency stop and a guard door through a safety relay |
| SCARA pick-and-place (parallel gripper) | A SCARA arm carries parts with a parallel gripper |
| Propeller thrust stand | 8520 motors with propellers: speed, thrust, torque, current live |
| Mini drone take-off | A 40 g X frame with four 8520 motors lifts off on its thrust |
| ESP32 quad | Brushless motors, ESCs, MPU-6050; the flight firmware on the ESP32 keeps the frame level |
| Electronics box | A hollow body with a lid, an Uno and a 9 V battery inside; fit check, X-ray and exploded views |
| Powered glider (UAV) | A 1 m glider, a 2212 brushless motor, an ESP32 flight board; balanced by the battery's position alone |
| Glider | Balsa pod, carbon tail boom, Nano + two servos, pushrods; hand-launched |
| Mecanum-wheel car (moves sideways) | Four TT motors on mecanum wheels slide sideways |
| Lights | LEDs, an RGB LED, a power LED, a bulb and an LED strip in a dark room |
| Gamepad-controlled car (ESP32 + PS5 controller) | Its own ESP32 + DRV8833 PCB, a USB-C rechargeable 2S pack, a paired DualSense |
| PS5 gamepad-controlled aircraft: runway take-off | 1 m trainer, ailerons, tricycle gear, Bluepad32 flight controller, model airfield ([details](#the-ps5-controlled-plane)) |
| Water rocket | 2 L PET bottle, 0.6 L water, 4 bar; water jet, air thrust, fins |
| Solid rocket motor test stand (KNSB) | Two BATES sugar grains; pressure and thrust follow from the burn rate |
| Solid-fuel rocket: e-match launch and parachute | A 41 mm rocket on a G-class KNSB motor; a switch closed by a 2 s countdown fires the e-match, the rocket climbs to ~1 km and throws its parachute at apogee |
| Container and balls: hollow parts | A tray and a tube made in the modeller; balls and cubes fall into the tray, one ball drops down the tube's bore to the ground |
| Glass of water: a servo pours the water | An ESP32 tips a glass held on a sideways SG90's horn by 90°; 193 ml of water pours into a bowl ([liquids](#liquids)) |
| Line-following vehicle | A 5-channel TCRT5000 over matte, faded and glossy tape |
| Sensor rover | Camera, LiDAR, GPS, IMU, compass and encoders live |
| Tape finding with ESP32 + OV2640 camera | The camera sees the track from above, the ESP32 finds the tape |
| Wind, fan, conveyor and expressions | Turbulent wind, a fan, a conveyor and forces written as expressions |
| Terrain course, Indoor workshop | Sculpted terrain, painted floor layers |
| Flexible bodies: ruler, plate, arch, bimetal | A steel ruler bending under the weight at its tip, an aluminium plate twisting from its corner, a curved arch and a bimetal strip that curls as it warms; the card shows deflection, moment and stress live |
| Steam: boiling water and a cold lid | A 900 °C stone boils the water; the steam turns to visible mist, condenses on a cold lid and drips back |

## The parts of the screen

- **Top toolbar** (icons only; their names are in the tooltips):
  - On the left: the world's or the assembly's icon, undo / redo, the **Connect** group (cable K, joint B, mate H, rope) and the ruler (M). Hold a group or right-click it for its other tools. In an assembly the connect tools, fix, the exploded view and the checks stand in the middle.
  - In the middle: run / pause, step 10 ms, stop and rewind, record and the speed (1× real time).
  - On the right: the camera, camera follow, frame all and **View** (scene + game, the overlays, where the panels are).
- **The bar beside the selection:** fit, turn by the rotate step, duplicate, fix, enable, connect and delete; an assembly's has pattern too.
- **Overlays over the scene**: **Tools** on the left (select, move, rotate, scale; all in one and rect in one button), **Grid and snap** along the top (magnet, step, the full window), and the frameless **view cube** in the top right corner. Click one of the cube's faces to look from that side (top, front, right…), or a corner for the isometric view from it. The cube turns with the camera and its faces carry the axis colours (X red, Y green, Z blue); the overlay menu hides it. Frame all (F) is at the right of the top bar.
- **Left panel tabs:** **Scene**, **Boards**, **Parts**, **Mechanical**, **Environment**.
- **Centre:** the 3D view.
- **Right:** the inspector: the selected object's name, position, physics, cables and joints.
- **Bottom tabs:** **Events**, **Serial monitor**, **Cables and measurements**, **RF**, **Sensors**.
- **PLC and HMI check:** the world's PLC programs and its operator panel are checked as they stand, before anything runs. A program that does not build (the PLC would start the next run in STOP) and a panel element bound to a variable its PLC's program does not have (a typo such as "Sicaklk"; the element used to stay dead without a word) are listed in **Problems** under **PLC and HMI**. In the HMI designer, the nearest name the program has is suggested under such a variable's box ("Did you mean SICAKLIK?"). Saving a program that does not build asks first (**Save anyway** / **Cancel**); saved from an editor window, it is said at once. A running PLC does not load a program that does not build and goes on with its old one, as a real PLC refuses a download that does not compile.
- **Events and failures:** the dot at the start of each line tells its kind (red a failure, yellow a warning, grey information), and a failure's text is bold. The three buttons above the list show each kind with its count and hide or show it when pressed; the layers button groups the lines by their source, and the search box searches the source and the message. A click on a failure's line selects what failed. Failures go through one model: a part of the circuit that burns out, a cable that breaks, a PLC that falls into STOP or FAULT and a machine that faults, a joint or a part that breaks, a solver that stops. Each is written to **Events** as a failure, marks its object until the next run (a burnt part is charred, any other failure pulses red; the scene tree shows a "fault" mark and which area failed, the inspector's **STATUS** line says why) and is listed in **Problems** under **Failures in the run**. With **Pause simulation on fault** on, time stops at every failure, whatever its kind. Through the API the same failures come as `failure` events with their area.

  ![A failure in Events: the sugar motor with a narrowed throat bursts from overpressure; its line has a red dot and bold text, the list counts one failure, and the status bar gives the error count and the cause](../../images/en/world-fault-events.png)

### Arranging the panels

**Scene** (the tree of what is in the world), **Add** (the parts that can be added), **Properties** and each bottom tab (events, serial monitor, cables and measurements, RF, sensors) are movable panels:

- **Into its own window:** drag a panel's header or its bottom tab. The panel tears off into its own window and follows the mouse; the window button in the header does the same. Move the window to a second screen if you like. A panel in its own window keeps updating live while the world runs.
- **Docking:** drag the window by its title over the main window and the **Left**, **Right** and **Bottom** guides appear. Near an edge, the area the panel will take is highlighted; release to dock it there. A window released in the middle stays a window. The **To the left / To the right / To the bottom** buttons at the top of the window dock it without dragging. Closing the window puts the panel back where it last was.
- **Several panels on one side:** panels docked on the same side stack. A panel with little in it takes only the room its content needs and the others get the rest. Drag the line between them and the heights stay as you left them; a double click on the line lets them follow their contents again. Drag the edge line to set the column width. For example, put the serial monitor under Properties and the events under Add, then hide the bottom panel to give the scene more room.
- **Panel menu:** the **⋯** button in the header, or a right click on the header or tab: **On the left**, **On the right**, **In the bottom pane (tab)**, **In a separate window**, **Move up** / **Move down**, **Hidden**. Scene, Add and Properties cannot go in the bottom panel.
- **View** (the button at the right end of the toolbar) or **View → World panels**: shows and changes where each panel is. Hidden panels come back from here. It also has **Show bottom pane**, **Swap the left and right panels**, **Dock separate windows back** and **Reset layout**.

The layout is kept, including the position and size of each panel window, and comes back the next time you start the program. In the Scene + Game view (G) with **Panels** off, the side columns and the bottom panel are hidden; panels in their own windows stay open.

![Properties and the serial monitor on the left, Scene, Add and events on the right; cables and measurements at the bottom](../../images/en/world-panels.png)

![The docking guides shown while a panel window is dragged; the left edge is picked and the area the panel will take is highlighted](../../images/en/world-panel-guides.png)

### Pictures, video and camera views

The **Camera** button over the view (the picture icon):

- **Save picture** saves the view as a PNG: at the view's size, Full HD (1920 × 1080), 4K (3840 × 2160) or twice the view. The picture is not enlarged but drawn again at that size: by the GPU renderer with its lights, shadows and materials, or by WPF at the same resolution on a computer where Direct3D 11 cannot start.
- **Record video (MP4)…** records the view from that moment until it is stopped as an MP4 at 30 frames a second (at the view's size, at most 1920 pixels wide): whatever the view shows while the run goes on. The status bar shows the time while it records; **Stop recording** in the same menu closes the file. The video keeps real time: on a slow frame the last frame is repeated.
- **Save view…** keeps the camera's place (the point it looks at, its distance, turn and tilt) under a name with the world; the saved views are listed in the menu, a click takes the camera back there, and **Delete a saved view** removes one. Every picture and video can be taken from the same framing.

A recorded run's slow-motion film, GIF or frames are in the render window (**Analysis**).

### Following with the camera

The follow button at the top right (Shift+F) ties the camera to the selected part while the world runs, or to the first moving part when nothing is selected. Hold the button down or right-click it to choose how:

| Way | What it does |
| --- | --- |
| **Follow alongside** | Goes with the part, its direction unchanged |
| **Follow from behind** | Turns with the way the part goes; stays behind a vehicle that backs up |
| **Watch from here** | Stands where it is and looks at the part |

At a steady speed the camera has no lag, and knocks and rattle do not shake the picture. Orbiting, panning and zooming work while it follows. **Save view…** keeps the following too: going back to that view follows the same part again.

### The ground

The ground's grid runs to the horizon; farther away the fine lines fade and those ten times as far apart remain. The **Environment › Ground** row of the scene tree opens its settings:

- **Limited:** ground with a width and a depth. Its material, and what the sensors see of it, end at its edge; walls can stand round it. The walls are part of the world: what runs into them stops, liquids stay behind them, and cameras and distance sensors see them.
- **Endless:** ground everywhere, for vehicles that go far; it has no walls.
- **Material:** grid, concrete, asphalt, wood, tile, carpet, grass, sand, ice, steel or rubber. It also decides how parts slide on it.

Endless ground can also be added from the right-click menu (**Create › Ground › Endless ground**) or the add search (Shift+A). New worlds start on endless ground. In a world with a terrain the ground is the terrain, and the texture at its edge goes on to the horizon.

## Step by step: your first world

In this example a battery turns a motor and the motor turns a wheel.

1. Open a **New world** (Ctrl+Shift+N).
2. In the **Parts** tab search for `battery` and add **4×AA Battery 6 V**. Then search `motor` and add **TT Gear Motor 1:48**.
3. Select the motor. In the **Physics** section on the right switch on **Fixed in place**, so the motor does not run away while turning.
4. Add a **Wheel** from the **Mechanical** tab.
5. With the wheel selected, take the **Attach** tool (B) and click the motor. In the menu that opens choose the line that puts it on the motor's shaft ("… · Put on the shaft: its end sits on the shaft, they turn together").
6. Take the **Draw cable** tool (K). Click the battery's `+` pin, then a pin of the motor. Do the same for the battery's `−` pin and the motor's other pin. With the mouse over a pin you see its name, live voltage and how many cables are connected.
7. **Run the world** (F5). The motor turns, the wheel turns, you hear the motor.
8. In the **Cables and measurements** tab below, see each cable's current, power and load percentage.
9. **Stop and rewind** (Shift+F5) puts everything back to the start.

## Object types

### Boards

Your own circuit + PCB + code. In the **Boards** tab:

- **From open tab**: turns an open circuit into a board and adds it.
- **Add board from project file (.rwproj)…**
- **Design a new blank board**
- **Ready-made module boards**: Arduino Uno, Arduino Nano, ESP32 DevKit V1, ESP32 DevKitC, a brushed flight controller.

The same design can be placed several times; the copies share one circuit. With a board selected, the inspector has:

- **Schematic · PCB · Code:** open the board's circuit, printed circuit board and code ([4. Code](04-code.md)); the buttons at the start of the toolbar and the right-click menu's **Go to** lead to the same places.
- **Export as a separate project file…**

### Robots: an assembly linked to its project

To put a project's whole assembly (board, separate parts, chassis, joints, cables) in the world rather than its board alone, use **Robot from open tab** or **Add robot from project file…** (a circuit project or a robot document: a file holding its own Assembly) under **Add robot** in the **Boards** tab. The robot comes in as one piece and stays linked to its project:

- When the world opens, robots whose projects changed are named in a notification; **Update** replaces the robot with its project's current assembly. Where it stands in the world and the cables and joints you made to the world (a screw into a table, a supply's cable) are kept; a link whose part left the project is removed and named. One undo takes it back.
- With one of the robot's parts selected, the inspector's **Robot** card shows its project's state: **Update from its project**, **Unlink** (the parts stay in the world and no longer follow the project) and **Remove robot**.
- When its project cannot be found, the robot keeps running from its copy in the world.
- Values you change in the world on one of the robot's parts (mass, material, a parameter) count as changed from its robot: the Robot card lists them, a parameter's label shows bold with a dotted underline, and **Revert to source** puts them back. They are kept when the robot is updated from its project.

A board placed on its own from a project file follows its project too: a changed project is named when the world opens, and with the board selected the inspector shows **Update from its project**; cables to parts the board no longer has are removed and named.

The **project explorer** on the left (**Ctrl+B**) shows the same at all times: the folder's documents, in how many worlds each project is used, and the robots whose project changed with an amber dot (see [Getting started](01-getting-started.md)). **File → Project map…** lists the projects, worlds, parts, libraries, analyses and recordings in the open document's folder: which world uses each project as a robot or a board, and whether that use is up to date; a click on a row opens the document. When a project is saved, the worlds that use it (in its folder and among the recent ones) are named in a notification.

### Scattering obstacles

The **Scatter obstacles** section of the **Environment** tab puts the number of boxes, stones (spheres) or posts (cylinders) you ask for at random size and direction, none touching another, within a circle round the view's middle (for LiDAR and navigation tests). Choose the smallest and largest size, the count and the area's radius; each press strews another field, and Ctrl+Z takes them all back.

### The liquid and heat brushes

Under the liquids in the **Mechanical** tab there is the **Liquid brush**: pick the liquid (water, sea water, ethanol, milk, oil, glycerol, honey), how full a cup fills and how deep a poured layer is, and switch it on. A click on a glass or a bowl (an upright cylinder with a wall and a bottom) fills it to that level inside its wall, on its bottom; a drag on the floor or on a part's top pours a layer of the liquid that deep over the rectangle dragged, and a single click pours a 10 cm square. When the world runs the liquid flows as particles: a poured layer spreads as it would. In **Tap** mode a click puts a small tap 10 cm over the spot, or over the mouth of the cup clicked, pouring down at the flow set (L/min) up to the most set. The **Tap** switch in a liquid's inspector turns any liquid volume into a source: its flow, most, the face it flows from, starting empty, and what has flowed so far while it runs.

The **Heat brush** in the **Environment** tab paints one of three things on objects: a **Temperature** (they start the world at it; the heat network, the liquids and the energy ledger read it), a **Source** (that many watts go into their body all the time: a hot plate) or a **Thermostat** (it holds them at that temperature, taking heat out if it must; a most power written is its limit). Type the value, switch it on and drag so that its circle passes over the objects; dragging with Ctrl takes what it painted away. A painted object's inspector has a **Heat** card (starting temperature, heat source, thermostat and the power applied while it runs); **Add component → Heat** adds it too. **[ ]** or **Shift+wheel** size the circle. Either brush is put away with **Esc** or a right-click, a stroke is one undo, and one brush is in the hand at a time.

### Parts

A single catalogue part: servo, motor, battery, sensor, display, Arduino… The **Parts** tab has a search box and categories: Development, Electromechanical, Power, Sensor, Display, Switching, **Wireless and USB**. Change parameters in the inspector's **Parameters** section.

A loose Arduino or ESP32 becomes a programmable board with **Convert to board design and open its code**.

### Mechanical bodies

The **Basic shapes** in the **Mechanical** tab: box, plate / chassis, arm / bar, cylinder, wheel (with a rubber tyre), sphere / ball, table / fixed floor. Set size and colour in the inspector. **Enclosure shells (hollow, with lids)** hold boards and batteries inside; **Flight surfaces** (wing, tailplane with elevator, fin with rudder) produce real lift, drag and moments.

### Collision shapes

Every part's rigid body comes from its own 3D model: a round motor can rolls, a wing collides with its tapered shape, a controller with its own outline (not a bounding box). Thin pieces such as leads, pins and cable ends are left out. **View → Collision shapes (world)** draws the bodies the physics really collides, translucent over the models; they move with the bodies while the simulation runs. Hollow models (a tray, cup, tube or U bracket made in the modeller or imported) are split into convex pieces, so things can be put inside them and a ball passes down a tube's bore. Round holes stay open at their full size: a Ø9.8 pin goes through a Ø10 hole and a Ø10.4 one does not. Holes that cross each other have no whole material round them and may stay closed; the **Assembly check** lists a closed hole, parts inside each other, and parts fixed to each other with a gap between them. Example: the **Container and balls: hollow parts** template. The maths: [Rigid bodies and contact](../physics/02-mechanics.md).

The difference is given in numbers too: under the **Physics** card of a model's or a part's inspector, the collision shape's kind (convex hull, box, sphere, cylinder) and its volume as a share of the model's; well over 100% says the shape adds air around the part (an L bracket's hull fills its corner). Two distances say where: how far the shape reaches past the model at its worst point (a 10 mm L bracket's hull stands 4 mm off its corner, a cube round a Ø100 ball 36.6 mm at its corners), and how far the model reaches out of the shape, when it does (a pin or a tab the shape leaves out collides with nothing, though the volumes may agree). The same line gives the share of the box a headless run uses without baked geometry; bake the geometry with `--bake-geometry` to have the model's own shape headless too ([API](../../API.md)).

![Containers: the tray's floor and wall pieces, the tube's slices](../../images/en/world-containers.png)

### Pressure vessels and rockets

The **Mechanical → Pressure vessels and rockets (gas physics)** section has a PET bottle (water rocket), an air tank, a solid-propellant motor and a rocket fin. Any cylinder, box or sphere body becomes a vessel with **Add component → Pressure vessel (gas physics)** in the inspector:

- **Gas, pressure, inner volume, wall, water:** what the vessel holds. The gas follows the ideal gas law (p·V = m·R·T).
- **Nozzle:** throat and exit diameter, the face the jet leaves from. The flow is isentropic; at a high enough pressure ratio it reaches the speed of sound at the throat, and an expanding nozzle accelerates the gas supersonically. The thrust ṁ·vₑ + (pₑ − pₐ)·Aₑ acts on the body where the nozzle is.
- **Valve opens (s, releases from the pad)**: the launcher holds the nozzle closed until then.
- **Water:** while it covers the nozzle, water leaves first (Bernoulli; the rocket's acceleration presses the water onto the nozzle), then the air.
- **Solid propellant:** a KNSB, KNDX or APCP grain; the burn rate depends on pressure (r = a·pⁿ). The chamber pressure comes out of the balance between the gas the burning surface makes and the gas leaving the nozzle; no ready thrust curve is read. It ignites when an **e-match** joined to the motor is fired from the circuit, or at the **Ignition time (s, empty = e-match)**.
- **Bursting:** if the pressure brings the wall's hoop stress (σ = p·r/t) to the material's strength, the vessel bursts.

The vessel's mass falls as gas, water and propellant leave; hot gas heats the wall and the nozzle throat (visible in the thermal camera). While running, the inspector shows pressure, temperature, thrust, the grain surface temperature, the burning share of the surface and the state live. Start with the **Water rocket**, **Solid rocket motor test stand (KNSB)** and **Solid-fuel rocket** templates. The maths: [Gas and rockets](../physics/05-gas-and-rockets.md).

### Ignition and launch

A solid grain does not burn the moment the e-match fires. The match and the pyrogen on it burn; their hot gas heats the grain surface, a zone whose surface reaches the ignition temperature lights and the flame spreads towards the nozzle. In the inspector set **Igniter powder (g, extra per e-match)** and **Igniter burn time (ms)**. With the charge at 0 only the match head is left; a sugar motor usually fails to light and the event log says why ("the grain surface reached at most 122 °C").

There are two ways to fire the e-match:

- **Launch controller:** battery → switch → e-match → battery. In the switch's inspector, **Closes by itself (s, countdown)** gives a countdown. While the simulation runs, the **Close** button closes the switch by hand.
- **From a board:** drive a MOSFET from a board to fire the e-match (for example from an altimeter or a radio).

The e-match is chosen in the motor's **Ignition (e-match)** setting or mechanically joined to the motor.

### Parachute

Give any body a parachute with **Add component → Recovery parachute** in its inspector and set its **Canopy diameter (m)**. The parachute is thrown when the altimeter sees the climb end (or at the set **Deployment time**). The canopy opens over its filling time once the lines are taut; the opening shock and the descent rate come out of the physics. While running, the canopy is drawn in the scene.

![The solid rocket on its pad: kraft tube, fins, battery and launch switch](../../images/en/world-rocket-pad.png)

### Tag and layer

The inspector shows a **Tag** and a **Layer** under the object's name. A tag is a word that tells scripts and searches what the part is (obstacle, target); pick one from the list or type one with **Add tag…**. A layer is a group for collisions: **Add layer…** names a new layer (up to 31), **Collision matrix…** opens the layer collision matrix. Two layers whose box is unticked there pass through each other; the floor, the terrain and cables always collide. A change applies to every selected object and takes effect in the run. The scene tree's search finds objects by name or kind; `t:` before a word filters by tag and `l:` by layer (`t:obstacle`, `l:walls`).

Parts joined by joints do not collide with each other when they are at most two joints apart; parts farther apart collide as they would in reality. To keep all parts of an assembly from colliding with one another, turn on **No collisions within the assembly** in the **Physics** section of any of its parts. The assembly still collides with the floor, walls and other objects.

What a part with a 3D model of its own touches is set by the collision choice in its **Physics** section. **Automatic**: a closed model is cut into convex pieces (its hollow stays hollow), an open one is its hull. **None**: the part meets nothing, the floor neither; its mass counts and its joints and welds hold (for parts inside a body). **Hull**: the model's hull, one convex shape. **Box**: the model's bounding box. **Pieces**: a closed model cut into convex pieces. Its mass and inertia are its model's whichever is chosen. Only **Automatic** and **Pieces** cut the model; the result is kept on disk. A model is cut once: its pieces come back from the disk every time its world opens afterwards, after an update of the app too. A hollow body brought in closed (walls with a thickness, no missing triangle) keeps its hollow this way, and cables laid inside it stay inside; brought in open it is its hull, which fills the hollow and pushes the cables in it out to its surface.

### Trigger zone

Give a body **Add component → Trigger zone** and the part becomes a zone nothing bumps into and things pass through (the floor and other parts do not touch it). The moment a part's bounding sphere reaches the zone's box an **entered** event is logged, and **left** when it no longer does; while running, its card lists the parts inside. A zone fixed on a part rides with it: a gripper's reach, the sensing area at a conveyor's end. Switched off with its card's box, it is a solid part again.

### Flexible body

Giving a box body **Add component → Cloth** makes it a sheet over its two longer sides; its thinnest side is its thickness. Cotton (material **fabric**) stretches, shears and bends with its own stiffness along warp and weft; any other material (paper, a thin metal or plastic sheet) takes its stiffness from its E and keeps a crease once bent past its plastic moment. The card has **Cells** (along the longer side, 24 by default) and **Held by** (a joint holds only the particles at its point, or the **Whole edge**). The cloth touches the floor and parts with its friction and drags in the air; while running it is drawn as its particles stand, and a render records them. Example: the **Cloth: a tablecloth and a flag in the wind** template.

Giving a box body **Add component → Open water** makes the box a pool, a lake or a sea; its top is the water's surface. The card has the **Liquid** (fresh water, seawater …), the **Wave** (amplitude), **Wavelength**, **Wave heading** and the **Current**; the waves travel by the dispersion relation of the depth. Every part in it takes buoyancy for its volume under the local surface, drag against the water and added mass; a hollow hull floats until water comes over its rim, then swamps. While running the surface is drawn with its waves. Examples: the **Lake: a boat and a buoy in the waves** and **Underwater vehicle** templates.

**Add component → 3D air** makes a part fly in the world in its own flow box: every step the air puts a force and a moment on each of its pieces, and the part pushes the air as it moves (a flexible part piece by piece). The part's strip model and generic drag are then off. The card has the box's size in the part's size (**Box**), how many of the smallest cells go along it (**Cells**) and the **Fastest air** expected. Only the air beside the part has cells that small; outwards they are two and four times as large. More cells bring the force nearer to the real one and take longer. The box holds only that part; a surface must be at least a cell thick.

**Add component → Magnet** makes a body a permanent magnet along its own Z axis (**Grade** N35 … N52 or ferrite); both faces pull the steel parts in front of them, and the magnet is pulled back. Two magnets pull or push by their poles; once they touch they stay together until a force greater than their pull parts them. A linear solenoid and a holding electromagnet are under **Parts → Actuators**: their coils draw current from the circuit, and they pull the steel in front of their +Z face (a solenoid's plunger).

Giving a box- or plate-shaped body **Add component → Flexible body** makes it bend and twist along its longest side as a beam does: a steel ruler, a board, a carbon rod, a thin arm. Its bending stiffness comes from its material's E and its section's second moment of area (width × thickness³ / 12, each way apart), its torsion from G·J; its mass is the part's own. The card sets **Pieces** (10 by default) and **Damping ratio** (0.02 by default) and gives the first bending frequency when the part is held at one end. A **Static** body is clamped at its −axis end and free elsewhere; a joint holds the piece where it is attached (a weight hung at the tip pulls the tip). While running the beam is drawn bent as it is; the events give the number of pieces and the substep the physics chose. The pieces are solved together: more of them do not make the substep smaller, only the sum larger. A print's infill lowers its stiffness and strength by as much as its weight. Wood and carbon are 12 to 33 times softer across their fibres than along them, and the part bends by the **Grain direction** chosen. A print whose layers stand square to its length snaps between them all at once when bent; a board with its grain across it splits. The card says which gives first. All of them side by side: the **Flexible bodies: ruler, plate, arch, bimetal** template.

A **cylinder** longer than it is wide can be flexible too: it bends and twists along its axis as a round beam (a steel shaft, a carbon tube, an aluminium pipe). A solid rod's section is a disc and a tube's (with `tube.wall`) a ring: I = π(r⁴out − r⁴in)/4 every way across, J = 2I (a round section does not warp). Its pieces are cylinders, a tube's are rings. Stress comes from the moments' resultant as σ = M·r/I and τ = T·r/J. The plastic moment is 4·σy·(r³out − r³in)/3, against the resultant of the two bending moments. A tube's default mass is now its ring's (and its bottom's when it has one); without a mass given it used to weigh as much as the solid cylinder.

How true it is (`FlexRodTests`), a rod and a tube held level under their own weight:

- A Ø8 mm × 400 mm steel rod's tip sags 0.306 mm (qL⁴/8EI: 0.308) and its first bending frequency is 35.36 Hz (35.30).
- A Ø20 × 1 mm × 600 mm aluminium tube's tip sags 0.1375 mm (0.1374) and its first bending frequency is 53.33 Hz (52.85); its mass is the ring's 96.7 g.
- At the rod's root the moment is 0.3089 N·m (qL²/2: 0.3097) and the stress 6.145 MPa (M·r/I: 6.161).
- A Ø4 mm rod with 1.3 times its plastic moment hung on it yields and stays bent.

A thin-walled tube's ovalisation and local buckling are below; a dome's membrane (a doubly curved shell) is not modelled. The physics in detail: [Flexible bodies](../physics/08-flexible-bodies.md).

To the rest of the world a flexible body is one part:

- **Heat:** the heat model sees all of its mass and surface; the same bar cools as fast flexible as rigid.
- **Thermal expansion:** a beam grows by α·ΔT from the room's temperature, where its size is as made (a 300 mm aluminium bar 0.69 mm at 100 K). Held at both ends by static parts it cannot: it carries −E·α·ΔT (a 100 mm steel bar −118 MPa at 50 K), which counts in its yield check. When that reaches Euler's buckling load the beam buckles (an event) and its stress stays at the buckling stress. Past it, the length it gained over the critical strain goes into a bow along its first mode (the way it leant, down for a level strip), drawn as it is, and its bending adds to its stress; cooled, it straightens. A plate grows both ways, its clamped edge across with it; held at both ends it carries −E·α·ΔT along them (its buckling is not modelled).
- **Bimetal:** choosing **Bimetal: second layer** on the card puts a second material on the strip's thin face (**Second layer's share of the thickness** half by default). Warmed, it curls toward its less expanding layer (Timoshenko's curvature) and is straight at the room's temperature; placed warm it is curled from the start, held its tip presses on what holds it. A 100 × 10 × 1 mm strip, half Invar and half brass, warmed by 50 K curls 6.9 mm at its tip.
- **Constant push:** it acts at the centre of mass; a free flexible bar moves as a whole at F/m, both ends together.
- **Trigger zone:** a zone sees every piece; a clamped ruler counts as soon as its tip is in the zone.
- **Temperature:** its stiffness and yield stress are the material's at that temperature. A PLA ruler in 55 °C air, near its 60 °C glass transition, sags 1.45 times as much as at 25 °C.
- **Substep:** it goes by the body's own first vibration, 0.25 ms at most, whatever the number of its pieces and whether something touches it. A 50 g block dropped on a clamped steel ruler lands and stays.
- **Analyses:** an analysis's accuracy cannot make a flexible body's substep coarser than it needs, and the time-step check's half step halves it too.

**Thin-walled tubes** (r/t ≥ 5) also bend with their own walls:

- **Ovalisation (Brazier):** bent, the section flattens by ζ = (1−ν²)·κ²·r⁴/t². The tube bends with E·I·(1 − 3ζ/2), so it sags more than linear theory says. The moment peaks at 0.987·E·r·t²/√(1−ν²), where the section collapses (ζ = 2/9).
- **Local buckling:** the compressed wall buckles at σcr = γ·E·t/(r·√(3(1−ν²))). γ is NASA SP-8007's knockdown in bending: γ = 1 − 0.731·(1 − e^(−√(r/t)/16)).

Whichever comes first (or the plastic moment) kinks the section there, and the event goes to the log. A kinked section carries no more than that moment; its fall after the collapse is not modelled. A Ø40 × 0.2 mm aluminium tube collapses at Brazier's limit (57.4 N·m). A Ø66 × 0.1 mm drinks can's wall buckles locally at 65 MPa (22 N·m).

**A wing can be a flexible body too** (a symmetric wing; not a single fin): it bends and twists along its span as a beam. Each lifting strip sees the air where its own piece is, bent and twisted as it is, and its lift, drag and pitching moment push that piece. So the wing's bending and twist change its local angle of attack. While it runs, the wing is drawn bent in slices of its own airfoil.

When a section is far stiffer one way (a strip's or a wing's bending in its own plane) and the substep cannot resolve it, the bending that way goes straight to its balance and its moment is read from the joint's reaction torque.

How true it is: a 300 × 25 × 1 mm steel ruler held at one end sags 4.66 mm under its own weight (beam theory 4.68) and its first bending frequency is 9.08 Hz (theory 9.06); with 20 g at its tip it sags 8.76 mm (theory 8.81). `FlexBodyTests`.

A thin, wide body becomes a **plate** rather than a beam and bends in both directions: one whose middle side is more than three cells across and whose thickness is under half a cell (a sheet, a board, a panel). It becomes a lattice of pieces: half pieces along the edges and quarter ones at the corners, the cells as near square as the sides allow, 6 along the long side by default. Neighbours are joined at the middle of their shared edge: bending about the in-plane axis, twisting about the edge, stiff in the in-plane turn. Each cell's two diagonals carry only a bending spring about their in-plane normal, which gives Poisson's coupling. The springs are chosen so that the lattice's energy is the plate's: D = E·h³/(12(1 − ν²)), D/2·[κu² + κv² + 2ν·κu·κv + 2(1 − ν)·κuv²]. So a narrow strip bends with E·I as a beam and curls across freely, while a wide sheet bends with D and cannot. A static plate is clamped along its −u edge. The card gives its D, its ν and a square plate's first frequency when it is held along one edge. While running, each piece's curvatures come from its edges' turns. From them come the moments m = D(κ + ν·κ′) and D(1 − ν)·κuv, the surface stresses 6·m/h² and von Mises' plane stress. The deflection is the free edge's middle. Each cell's stress is recorded too, in the **Scene → Stress (replay)** group: in a replay the stress mode colours the plate cell by cell. A plate has no plastic hinges; yield is reported as an event only.

How true it is (`FlexPlateTests`), for a 200 × 200 × 2 mm steel plate held along one edge:

- Its first (bending) frequency is 42.34 Hz, against Leissa's cantilever square plate (λ² = 3.492) at 42.31 Hz.
- Its second (twisting) frequency is 99.48 Hz, against Leissa's λ² = 8.525 at 103.29 Hz (−3.7 %). With 10 cells they are 42.17 and 101.35 Hz (−0.3 %, −1.9 %).
- Its own weight sags the free edge's middle 0.215 mm: between the wide plate's q·a⁴/(8D) (0.212) and the strip's (0.231).

**Curvature radius** (m; 0 straight, negative the other way) lays the body out along an arc: a beam curves across its thin side (an arch, a ring's segment, a hook), a plate along its long side toward its face (a cylindrical panel). The curve is the body's rest shape; it bends about it, and it is drawn curved when stopped too. A quarter-circle steel strip of 200 mm radius (20 × 1 mm) held at its foot sags 2.31 mm under its own weight and leans 2.93 mm forward; curved-beam theory gives 2.27 and 2.91 mm. A straight strip of the same length would sag 5.63 mm. Doubly curved shells (domes) are not available.

Its cost grows with the cells; its substep does not get finer (0.24 ms for this plate). On the test computer it takes about 2.3 ms to compute a simulated millisecond with 6 cells, 7 ms with 10 and 23 ms with 16.

While running the card reads live: the tip deflection, the largest bending moment, the equivalent (von Mises) stress and where it is, and the safety factor against yield. Stress comes from σ = M·c/I in each section (both directions, added at the corner) and torsion's τ; a static body's clamped end is a section of its own (the ruler's own weight gives 20.74 MPa at the root, theory 20.79). When the stress passes the material's yield an event says so. From there the section yields fibre by fibre, by the same plasticity as the strength analysis, its moment rising towards the plastic moment (σy·b·h²/4) as the yield spreads in from the outer fibres. The body stays bent when the load goes, keeping its residual stress (the card gives the set). A section bent one way and then the other yields back sooner when its material's hardening is kinematic. Thin-walled tubes and bimetals still yield all at once at the plastic moment. All of it goes into a recording: a replay draws the body bent as it was, and the graphs have the tip deflection, moment, stress, safety and set under **Flexible body**. Each piece's stress (the worse of the sections at its ends) is recorded too, under **Scene → Stress (playback)**: it colours the body by its stress in a replay.

![The flexible bodies template: a steel ruler bending under the weight at its tip, a twisting aluminium plate, a steel arch and a bimetal strip](../../images/en/world-flex-bodies.png)

### Living hinge

Giving a box-shaped body **Add component → Living hinge** makes the part fold at thin bands of its own material: a box and
its lid, a clip, a tray that folds up. The card sets **Band positions** (along the longest side from its middle, m; several
separated by `;`), **Band thickness** (0.4 mm), **Band length** (1.5 mm), **Face the band is flush with** and **Damping
ratio**. It gives the band's stiffness (E·w·t³/(12·L)), the fold at which it yields and keeps a set and the fold at which it
tears (a 0.4 mm PLA band yields at 6.1° and tears at 26°; polypropylene does not tear even folded flat), and while running
each band's fold, strain, set, folds counted and fatigue damage. A band that tears or cracks through from fatigue is written
to the events. The physics: [Flexible bodies](../physics/08-flexible-bodies.md).

### Constant force

Add it to a part that can move with **Add component → Constant force**: **Force (N) X · Y · Z** acts on the part's centre of mass on every physics step (F = m·a), **Torque (N·m) X · Y · Z** turns it. The boxes under them give the value along the part's own axes instead of the world's, so a rocket's thrust or a propeller's pull turns with the part. Z is up. Gravity, drag, contacts and joints keep working in the same physics; a fixed part cannot take one. The card's box switches it off, and its ⋮ menu copies it to paste on another part.

### Constraints

There are four constraints under **Add component → Constraints**. Pick the **Source** on the card from the list, or in the view with the pipette beside it: the part under the pointer is outlined, a click makes it the source, **Esc** lets go. The part keeps the offset it has then, follows when the source is moved or turned, and the parts mounted on it come along.

- **Aim constraint**: the part's **Aim axis** (a camera and a distance sensor look along +X) keeps turning to the source, without rolling over.
- **Position constraint**: the part stays the same distance from its source; **Followed axes** X, Y, Z are chosen one by one, and the **Offset (mm)** can be typed.
- **Rotation constraint**: the part turns with its source; **Angle offset (°)** is the angle between them.
- **Parent constraint**: the part is carried and turned with its source as if mounted on it, without changing the scene tree.

**Keep where it is now** makes the part's present place relative to the source the new offset. Constraints hold while you lay out the world. A run moves parts by physics alone: forces, joints and contacts. So a run starts from where the constraints put things; mount or mate a part that must go along while running. There is no scale constraint, because a part's size is its real size. The card's box switches a constraint off; copied together with its source, the copy follows the source's copy.

![0.1 s after ignition: 24 bar, 1275 °C, 100 N of thrust; the whole grain surface is burning](../../images/en/world-rocket-ignite.png)

![Descending under the 45 cm parachute thrown at apogee](../../images/en/world-rocket-chute.png)

### Liquids

![The glass of water template: a servo tips the glass, the water pours into a bowl](../../images/en/world-glass-pour.png)

![Pouring: the water particles run over the glass's rim and gather in the bowl](../../images/en/world-glass-pour-run.gif)

**Mechanical → Liquids (real flow with particles)** adds a glass, full of water or empty, or a volume of water (a box or a cylinder). A liquid object's box or cylinder is the volume the liquid fills when the world starts; solid parts standing in it are left out. In the inspector you pick the liquid: water, sea water, ethanol, milk, sunflower oil, glycerol or honey. Each one's real density, viscosity and surface tension are used.

- The liquid is solved as particles and presses on its container's walls with its real pressure. A glass carries the weight of its water, a part dropped in water feels buoyancy, honey flows slowly.
- Liquids that touch push each other: a tap raises the water in a glass, oil comes up through water and lies on it. Those that would mix (water and ethanol) push each other too, but do not dissolve in each other.
- Glass (material **CAM**), acrylic and PET are drawn see-through in any shape, so water shows through a glass. Water, the other liquids and these materials bend what is behind them by Snell's law with their refractive index: water 1.333, oil 1.474, glass 1.52, acrylic 1.49, PET 1.575. The arm behind a full glass of water looks bent, and a pool's floor looks higher than it is; a thin glass wall shifts what is behind it only by its thickness. A cylinder with a wall thickness (**tube.wall**) and a bottom (**tube.bottom**) becomes a glass or a cup.
- The live view uses about 3000 particles per liquid, solved every 3 ms while it is quiet and every 1 ms when it moves fast; still water sleeps.
- A render computes everything in full (6000–30 000 particles by accuracy, on every physics step) and replays the liquid with a finer surface.
- The liquid takes heat from the surface it wets. Still water's coefficient is ~500 W/m²K against the air's ~10; a more viscous liquid's is lower by (μ_water/μ)^¼ (sunflower oil ~180, honey ~50). The liquid has a temperature of its own: its **temperature** value at the start (the room's by default), then it warms with the heat it takes (water's c_p is 4182 J/kg·K). All of it is at one temperature, as if it mixes. It gives heat to the air over its free surface, its volume over its depth. A 20 mm steel cube at 80 °C dropped into water cools 4.3 K in 2 s, in air 0.13 K. The water and the glass take 99.9 % of the heat the block gives. Its viscosity follows its temperature (Andrade's μ(T), fitted to the handbook's values): honey at 40 °C runs about ten times thinner than at 20 °C, water at 80 °C three times. Its density follows its temperature too: water's by Kell's equation, the others' by their expansion coefficient. Water at 80 °C takes 2.7 % more room than at 20 °C, and a liquid placed warm fills its volume at that temperature's density. At its boiling point (water 100 °C, ethanol 78.4 °C) its temperature stays there. The heat that comes on boils it away with its latent heat (water's 2.257 MJ/kg); the boiled mass leaves its surface, and the start of boiling is logged as an event. Oil and honey smoke or caramelise before they would boil, so they do not boil.

Equations and validation: [Liquids](../physics/07-liquids.md).

**Steam.** Where a liquid is hot enough for its steam to show, the air over it is solved: warmed, it rises with the vapour it carries, flows from under a lid to its open edge, widens and cools as it takes in room air, and the vapour it can no longer hold becomes visible mist. Thinned further, the mist evaporates again. Over boiling water the steam is clear right at the surface and turns white a few centimetres up. A cooler liquid's vapour leaves as parcels of saturated air: ethanol's is heavier than air, so it spills over the glass and stays low. The scene draws steam as a volume that light goes through: the sun, the parts' shadows and the steam's own fall on it, and a part in front hides it. Vapour touching a part below its dew point condenses there, warms the part with its latent heat; its drops show on the part, run down a slope and drip back into the liquid. The room's own moisture (**Environment → Air → Relative humidity**) gathers as dew on parts below its dew point too: a cold can sweats. **Overlays → Vapour density** shows the invisible vapour coloured by species (its legend at the scene's top left); the render window has the same box. To try it: the **Steam: boiling water and a cold lid** template. The physics: [Liquids](../physics/07-liquids.md).

![The steam template: steam from water boiled by a hot stone comes out round the lid and rises, turning to mist](../../images/en/world-vapour.png)

![The vapour density overlay: the invisible water vapour, with the densest value at the top left](../../images/en/world-vapour-density.png)

![Steam condensing on the cold lid drips back into the glass](../../images/en/world-vapour-drips.gif)

![The render window: on the timeline the water's mass falls while the evaporated mass rises; vapour in the air, mist and condensed mass have their own lanes](../../images/en/world-render-steam.png)

### 3D models

Add your own model with **External model → Import 3D model or robot (STL, OBJ, PLY, DAE, STEP, IGES, URDF)…**. Mass, centre of mass and inertia are computed from the material. A part you made on the Part page comes here as one body with **Put into the test world as a single body (obstacle, ramp …)** in its right-click menu; the robot's parts go to its assembly with **Send to assembly** ([5. Part](05-model.md), [6. Assembly](06-assembly.md)).


### Robot descriptions (URDF and xacro)

Bring in a robot written for ROS (`.urdf` or `.xacro`) with the same button, or with **File → Open**, which opens it in a world of its own. Every link with a body becomes a part, placed at the zero configuration; its shape comes from its visual meshes (STL, OBJ, PLY, COLLADA `.dae`, STEP), or its collision meshes when a visual cannot be read, its colours from the URDF's materials. A COLLADA mesh is read in its own unit, placed by its scene's node transforms and coloured by its materials (the file's up axis is not applied, as in RViz and Gazebo). xacro's `load_yaml` works too: a YAML file's mappings are read with `cfg['joint_limits']['shoulder']` or `cfg.joint_limits.shoulder`, and `!degrees` becomes radians. Frames without a body (such as `tool0`) fold into the link above. Revolute and continuous joints become hinges, prismatic ones sliders, with their limits. Every moving joint has a **motor** (when the URDF lists its actuated joints with `<ros2_control>` or `<transmission>`, only those; the others, such as a caster's swivel, turn freely. A listed joint whose `command_interface` is `velocity` takes a speed, `position` a position. A `<mimic>` joint, such as a gripper's second finger, has no target of its own: it follows its joint with the `multiplier` and `offset`, and the inspector shows that joint instead of a target): the URDF's `effort` is its torque limit, its `velocity` its top speed. Revolute and prismatic joints hold a position (0 at first), continuous ones take a speed (standing at first), so an arm keeps its pose against gravity. Select a part and change **Motor target** in the inspector's **Mechanical joints** section; while running, the joint turns there at once. The robot's links do not collide with each other, as the simulators the format is written for read it, unless the description asks for it (a `<gazebo>` element with `<selfCollide>true</selfCollide>`); the floor and every other object meet them. The switch is the first part's **No collisions within the assembly** in its **Physics** section.

When the root link is ROS's `world`, the part fixed to it is bolted down as the base. Any other root without a body (a mobile robot's `base_footprint`) is a frame of the robot, carried by the part below it. Otherwise an arm stands fixed and a robot on wheels of its own (continuous joints with *wheel* in the name) stays free. `package://pkg/…` meshes are found by looking for the package's folder (by its name or the one in its `package.xml`) from the URDF's folder upwards, and in the repositories beside it. A xacro is opened as its format says: properties and their scopes, macros with default and block parameters, `include` with `ns`, `if`/`unless`, `load_yaml`, `arg` and `$(find …)`; what is in `${…}` is read as a Python expression, with its lists, dictionaries, `a if b else c`, text formatting and the math functions. An argument without a default is given through the API (`add_urdf`, `args`). Sensors written for Gazebo (`<gazebo reference="link"><sensor …>`) are put on the part with their rate, their pose on the link, their resolution, reach and noise and their plugin's topic names (`~/out:=scan`, `<topicName>`, `<topic>`): laser scanners of one layer or many, IMUs, cameras with their lens, depth cameras, ultrasonic and infrared distance sensors, and contact sensors. They are the run's own sensors: the API and Python read them by their names, and the ROS connection publishes them. A robot's camera sees the rest of its robot; the housing it sits in, and what is nearer than its near clip distance, are not in its picture. Whatever could not be read is listed at the end of the import.

A link weighs what its `<inertial>` says: its mass, its centre of mass and its inertia, products included. A link without one gets them from its shape and material. A mass on a frame without a body goes to the part it is fixed to, and an inertia no body can have is worked out from the shape and named in the list. A joint's `<dynamics>` gives its damping and friction.

A robot of the world is written as a description from the API (`world.export_urdf`), from Python (`sim.export_urdf("robot.urdf")`) or with `python/examples/export_urdf.py`: the parts joined to one another, their shapes as STL files in `meshes/`, their masses, inertias, joints, motors and sensors. The answer names what a description cannot hold, such as a joint that closes a loop.

### ROS 2 connection (rosbridge)

A world can connect to `rosbridge_server` running on the ROS 2 side (in ROS 2: `ros2 launch rosbridge_server rosbridge_websocket_launch.xml`, in WSL or on another computer). In the Add panel's **Environment** tab, type the address in **ROS 2 (rosbridge)** (by default `ws://localhost:9090`) and press **Connect to ROS 2**. While the world runs:

| Topic | Direction | Type | Content |
| --- | --- | --- | --- |
| `/clock` | published | `rosgraph_msgs/msg/Clock` | The simulation's clock, 100 Hz (for nodes running with `use_sim_time`). |
| `/joint_states` | published | `sensor_msgs/msg/JointState` | Each hinge's and slider's position (rad / m) and velocity, by its URDF name, 50 Hz. |
| `/joint_command` | subscribed | `sensor_msgs/msg/JointState` | The named joints' motor targets: a position (rad / m), or a velocity (rad/s) for continuous joints. |
| `/joint_trajectory` | subscribed | `trajectory_msgs/msg/JointTrajectory` | Position-driven joints pass the points at their times (as on ros2_control's trajectory controller topic): a cubic through positions and velocities between two points, a straight line without velocities; they hold the last point. The motors track with their own torque and speed limits. A new trajectory or a `/joint_command` replaces the running one. One with a point that cannot be followed (a joint without a position, NaN, a time that does not go forward) is refused whole. |
| `/joint_trajectory_controller/follow_joint_trajectory` | action server | `control_msgs/action/FollowJointTrajectory` | MoveIt's controller: the goal's trajectory runs as on `/joint_trajectory`, with feedback (desired, actual, error) ten times a second. At its end the goal succeeds when the joints it gives position tolerances for are within them; if they are not there within its time tolerance (1 s when none is given), it is aborted with GOAL_TOLERANCE_VIOLATED. A joint the world lacks gives INVALID_JOINTS, a new goal preempts the running one, and a cancel holds the joints where they are. Needs rosbridge's action support (ROS 2 Jazzy and later). In MoveIt's `moveit_controllers.yaml` it is `joint_trajectory_controller` with `action_ns: follow_joint_trajectory`. |
| `/odom` | published | `nav_msgs/msg/Odometry` | A robot free on the ground: its root frame's (`base_footprint`) pose from where it started and its velocity in its own frame, 50 Hz. The simulation's truth (no wheel slip in it). |
| `/tf` | published | `tf2_msgs/msg/TFMessage` | `odom` → the root frame. The links above it are published by `robot_state_publisher` from the URDF and `/joint_states`. |
| `/cmd_vel` | subscribed | `geometry_msgs/msg/Twist` | Forward speed (`linear.x`, m/s) and turn rate (`angular.z`, rad/s), turned into the drive wheels' speeds as a differential drive does. With no new command for 0.5 s the wheels stop. |
| `/scan` | published | `sensor_msgs/msg/LaserScan` | A laser scanner the URDF declares: its rays are cast into this world at its rate (it does not see its own robot), with its declared noise; a ray with no return reads past `range_max`. One of several layers publishes them all as a `sensor_msgs/msg/PointCloud2` when its plugin gives that, else the layer nearest the horizon. |
| `/imu` | published | `sensor_msgs/msg/Imu` | An IMU the URDF declares: orientation, angular rate and specific force (9.81 m/s² upwards on a robot standing still) from the motion of the part it rides on, with its declared noise. |
| `/<camera>/image_raw`, `/camera_info` | published | `sensor_msgs/msg/Image`, `CameraInfo` | A camera the URDF declares, on the topics its plugin names (rgb8): its resolution, field of view, lens distortion and noise. A depth camera's picture is in metres (32FC1), its points are a `sensor_msgs/msg/PointCloud2`. |
| `/<sensor>` | published | `sensor_msgs/msg/Range`, `gazebo_msgs/msg/ContactsState` | A distance sensor's nearest echo, past `max_range` when there is none, and what presses on the part of a contact sensor: where, which way and how hard. |
| `/robotwin/<part>/scan` | published | `sensor_msgs/msg/LaserScan` | A LiDAR part in the world (RPLIDAR, LD06, 16-channel): the sweep it measured with its own scan pattern and noise, counter-clockwise in even steps; of a many-channel one, the channel nearest the horizon. `<part>` is the part's name (`Front LiDAR` → `front_lidar`), and so is the frame. |
| `/robotwin/<part>/imu` | published | `sensor_msgs/msg/Imu` | An IMU in the world (MPU-6050 …): the acceleration and angular rate it measured, with its bias and noise. |
| `/robotwin/<part>/image_raw` | published | `sensor_msgs/msg/Image` | A camera in the world: every new frame, processed with its exposure and noise (bgra8). |
| `/robotwin/<part>/fix`, `/magnetic_field`, `/pressure` | published | `sensor_msgs/msg/NavSatFix`, `MagneticField`, `FluidPressure` | A GPS's position (covariance from its HDOP), the field a compass measured (tesla) and what a BMP280, MS5611 or MS5837 measured (Pa). An ADXL375 publishes `/imu` with −1 as the first covariance of what it does not measure. A sensor without supply publishes nothing. |

The drive wheels are the speed-driven joints on the base whose axis points across the robot; their track and radius are measured from the robot's own shapes (the values written by hand into ros2_control's diff drive controller). A second robot's topics and frames go under `/robot2`. The robot's cameras take a quarter of the computer's time at most: a picture whose turn does not come is left out, and the simulation does not slow down for it. On a network slower than the pictures the oldest waiting ones are left out (8 MB of a topic wait at most). A command whose value is NaN or infinite is not followed. The section shows the messages sent and received, the joints ROS sees, the rover's wheels, track and radius, the last `/cmd_vel` and unknown names in the commands. The connection stays open when the world stops and is used by the next run.
**With MoveIt and Nav2:** the world's arm and rover are driven by ROS 2's own tools. MoveIt's `move_group` (OMPL, KDL, the simple controller manager), with the arm's URDF and a controller named `joint_trajectory_controller`, sends the trajectory it plans to the action server above; Nav2's `navigation_launch.py` (planner, controller, behaviours, BT navigator, velocity smoother, collision monitor) drives the rover to its goal through `/cmd_vel` from `/odom`, `/tf` and `/scan`; without a map every frame is `odom` and both costmaps are rolling windows around the rover. Both run on the world's `/clock` (`use_sim_time`). Example set-ups: `tools/ros/moveit_demo.py` and `tools/ros/nav2_demo.py`. Validation (`RealRosTests`, CI's moveit and nav2 jobs, ROS 2 Jazzy): MoveIt plans and executes a 17-point trajectory for the four-joint arm and its joints stand within 0.03 rad of the goal; Nav2 drives the rover to a goal 1.3 m away (SUCCEEDED, within 0.35 m of it).

### Path checking on the robot arm

The arm with a controller in **Mechanical → Robot cell** tries every move along its whole path before it starts: the move is sampled so that no joint turns more than 1° (a prismatic one 2 mm) between samples, and at each sample the link boxes, the tool on the flange and the part it carries are tested against every other solid in the world, the floor, and the arm's own links two joints away. Contacts that already exist when the move starts (the box it picks touching the conveyor) do not count. With **Collision check along the path** on *warn* (the default) a move that would collide goes to **Events** with what hits what and how many seconds into the move, and the arm goes ahead (the physics plays the collision out); on *stop* the arm faults before it moves; *off* turns the check off. Obstacles are taken where they are now: where a box riding the conveyor will be later is not predicted.

The **Sag** line on the cell panel gives how far the arm's tool sinks under the weight it holds: each axis's reducer winds up under load (about 350 N·m/rad per N·m of rating for an industrial reducer, about 6 for a hobby servo's position loop) and those small joint angles are carried to the tool through the Jacobian. **from the load** is what the picked part adds: a point taught with no load sits that much lower once the box is held. A six-axis industrial arm reaching out sags a few tenths of a millimetre with 5 kg, a servo arm millimetres with 150 g.

### Photoelectric sensor and limit switch

Under **Mechanical → Robot cell**. The **photoelectric sensor**'s lens faces the part's +X. In *diffuse* mode it sees the light an object returns: its range is for a white card (90 % reflectance), and as the returned light falls with the square of the distance it is shorter on a dark object (rubber, 8 %: about 90 mm on a 300 mm sensor). In *retro-reflective* and *through-beam* modes the beam goes to a reflector or receiver at the range, and anything that comes between cuts it, whatever its colour. **Output on** chooses whether OUT is high while an object is there or while none is; the output follows after the **response time**. While the world runs the beam is drawn in the scene.

The **limit switch**'s roller lever reaches out along +X. When something pushes the roller past the **pre-travel**, C–NO closes and C–NC opens; it lets go half a millimetre before. The contacts are real switches in the circuit: wire them to a PLC input, a Modbus module, a relay or straight into a motor's circuit.

### Production line

The **Production line** template grows the factory cell into a line of stations. A 2.8 m conveyor brings a carton every
5 s past a sorting station: a photo-eye 35 cm ahead of the gate tells the PLC a carton is coming, and 1.25 s later the PLC
drives a Ø32 × 300 mm cylinder with a 140 × 60 mm push plate, which puts every second carton through an opening in the
belt's side guides into the reject bin. The other cartons reach the end stop, and the arm stacks them on the pallet. The
emergency stop and the maintenance door's switch run through the safety relay. Its first safety contact carries the light
curtain's OSSD on to the arm's SAFE input; its second tells the PLC the line may run, so the belt and the pusher stop too.
At the start the operator's reset (the Reset button, pressed for 0.2 s) closes it. Click the emergency stop, or move the
door's tongue away: the arm makes a controlled stop and the belt stops. Release the stop or put the tongue back, and
nothing starts until Reset. Any conveyor takes such an opening: **Opening in the guides** (where along the belt, from its
middle) and its **width**; any cylinder takes a **push plate** (width × height, mm).

### Emergency stop, safety relay and guard door

Under **Mechanical → Robot cell** (*Safety*). The **emergency stop** is a latching red mushroom with two NC contacts (11–12, 21–22):
a click in the world (or **Close/Open** in its inspector, `switch.set` in the API) presses it, both contacts open and stay
open until it is twisted to release. The **guard door switch** closes its two channels while the door's tongue is in its head
(its head faces +X; a body within 12 mm counts as the tongue, 8 mm in closes it), and forces them open when the door opens.
The **safety relay** (24 V on A1/A2) watches both: S11–S12 and S21–S22 are its two channels, S33–S34 its monitored reset. Its
safety contacts 13–14 and 23–24 close only when the reset button is *released* with both channels closed, so a jammed or
bridged button never restarts the machine; either channel opening drops them within 20 ms and they stay open until the next
reset. If the two channels disagree for longer than 0.5 s (one contact welded shut) it locks out until both open. 31–32 is an
NC auxiliary contact for a PLC; wire 13–14 to a contactor's coil or a robot's SAFE input.

### PLC (Structured Text)

**Mechanical → Robot cell → PLC** is a PLC with eight digital inputs (I0–I7 → `%IX0.0`–`%IX0.7`) and eight outputs (Q0–Q7 ← `%QX0.0`–`%QX0.7`) that runs IEC 61131-3 Structured Text (ST). Every **cycle time** it reads its inputs (1 above half the I/O voltage), runs the program once and writes its outputs. The editor in the inspector checks the program as you write it and shows errors with their line. **Save and download to the PLC** also downloads the program into a running world's PLC (it starts cold). The panel shows RUN/STOP, the scan count, the input and output bits and the variables live; the PLC's lamp is green in RUN and red in STOP.

**Workspace…** (on Structured Text and ladder PLCs) opens the program in a window of its own: the project tree on the left (the program, its variables, the function blocks and functions it defines; a click goes to the line) and the block library (timers, counters, edges, latches, Modbus, functions; a click writes the call at the cursor), the **Program**, **Variables** and **Watch** tabs in the middle, and the console below. **Variables** shows the `VAR` blocks as a table: section, name, address (`%IX0.0`, `%QX0.0`, `%MW0`), type, initial value, comment and, while the world runs, the live value; every change in the table is written into the program's text, and lines the table cannot hold (several names on one line, `TYPE` blocks) stay as they are. Variables ticked **Watch** (up to four) are drawn with their last seconds in the **Watch** tab. The console shows the check's messages; a click on an error goes to its line. The title shows RUN/STOP, the scan count and the cycle time live; **Save and download to the PLC** (Ctrl+S) saves the program and, if the world is running, downloads it into the PLC. On a ladder PLC the **Program** tab is the ladder editor (with live contacts and coils), the variable table edits its declarations (**As text** edits the `VAR` blocks as text too), and the library's TON, TOF, TP, CTU and edge blocks go on the selected cell.

![PLC workspace](../../images/en/plc-workspace.png)

Supported: `VAR … END_VAR` (with `AT` addresses: a bit `%IX0.0`, `%QX0.0`, `%MX4.7`, a byte `%MB3`, a word `%MW2`, two words `%MD1` (`%MW2` and `%MW3`, the low one first), four words `%ML0`; a REAL or a DINT bound to a `%MW` takes the next word too, and two names of one address are one place), BOOL, the whole numbers SINT, INT, DINT, LINT, their unsigned USINT, UINT, UDINT, ULINT, BYTE, WORD, DWORD, LWORD, REAL, LREAL, TIME (`T#1s500ms`), STRING, and numbers written 16#FF, 2#1010 or with their type, `WORD#16#FF`; the TON, TOF, TP, R_TRIG, F_TRIG, CTU, CTD, CTUD, SR, RS blocks; the Modbus client blocks MB_READ and MB_WRITE (below); `IF … ELSIF … ELSE`, `CASE … OF` (a station's steps), `FOR`, `WHILE`, `REPEAT`, `EXIT`; the functions below. A program that does not compile, or a fault while running (division by zero, a loop that does not end), puts the PLC in STOP with its outputs off; **Restart** takes it back to RUN. A new PLC comes with an example program: a lamp, a flasher and a pusher station (when a part comes, drive the cylinder out, bring it back when it is out, count when it is back). Turn on its **Modbus TCP server** (port 5021 by default) and a SCADA or HMI connects to the PLC: holding registers are `%MW0`–`%MW255` (writable; the program sees a write at its next scan), discrete inputs `%IX`, coils `%QX`.

**Functions.** ABS, SQRT, LN, LOG, EXP, EXPT, SIN, COS, TAN, ASIN, ACOS, ATAN, ATAN2, TRUNC; MIN, MAX, LIMIT, SEL, MUX, MOVE; SHL, SHR, ROL, ROR; ADD, SUB, MUL, DIV and GT, GE, EQ, LE, LT, NE, the operators as functions; conversions between two types (`INT_TO_REAL`, `TO_INT`); and LEN, LEFT, RIGHT, MID, CONCAT, INSERT, DELETE, REPLACE, FIND for text. Inputs go in order or by name: `LIMIT(MN := 0, IN := x, MX := 100)`. A function the program defines itself comes first, so a `DEG_TO_RAD` of your own is yours.

**Numbers.** The program reckons as a PLC's registers do. Two whole numbers are worked out in 32 bits (64 when one of them is a LINT, unsigned when the wider one is) and the result is cut to the variable it goes into; `now - last` of two UDINTs is right after the counter has gone round. NOT and the shifts keep the width of what they work on. REAL is single precision, about seven digits: a small step added to a large sum can vanish, as it does in a real PLC; LREAL is double precision. LINT, ULINT and LWORD are exact up to 2^53.

Validation (`RandomStProgramsTests`, `StNumbersTests`): 3,000 random programs give, variable by variable, what a second reckoning of their types gives.

**Modbus client.** The PLC reads and writes the world's other Modbus devices (remote I/O modules, other PLCs with Modbus on) over the plant network by their unit ID:

- `MB_READ`: on a rising edge of `REQ` it asks the device at `UNIT` for the value at `ADDR` with `FC` 1 (coil), 2 (discrete input), 3 (holding register) or 4 (input register);
- `MB_WRITE`: writes `VALUE` with `FC` 5 (coil) or 6 (holding register);
- `BUSY` until the answer comes back (the plant network's round trip, 5 ms), then `DONE` for one scan (a read's value is in `VALUE`);
- on a failure, `ERROR` and `STATUS`: the device's exception code (1 function, 2 address, 3 value), or 11 when nothing answered within 200 ms (no such device, or the network is down).

```
Read(REQ := TRUE, UNIT := 2, FC := 3, ADDR := 1);
IF Read.DONE THEN Level := Read.VALUE; END_IF
```

**OPC UA client.** `UA_READ` and `UA_WRITE`: the PLC as an OPC UA client. On a rising edge of `REQ` they read or write the variable `NODE` (`'ns=1;s=Line1.SPEED'`, `'ns=2;i=1001'`, a GUID as `g=…`, bytes as `b=…` in base64) on the server at `URL` (`'opc.tcp://192.168.0.10:4840'`). `UA_READ` gives a number in `VALUE` and text in `TEXT`; `UA_WRITE` writes `VALUE`, or `TEXT` to a String node, in the node's own type. `BUSY` while the request is on the network, then `DONE` for one scan, or `ERROR` with `STATUS` (the OPC UA status code's upper word: 32820 = 0x8034 no such node, 0x803B not writable, 32773 = 0x8005 no connection, 32775 = 0x8007 an answer that cannot be read). The scan never waits; the connection stays open between requests, and is made again when the server closed it or was restarted. For a secured server give `SECURITY := 'SIGNANDENCRYPT'` (or `'SIGN'`) and, for a user, `USER` and `PASSWORD` (Basic256Sha256). The PLC's own certificate is made on first use. It refuses a server it does not know (`STATUS` 0x801A); the server's certificate lands in `%LOCALAPPDATA%\RobotWinStudio\pki\rejected`, and once moved to `trusted` the PLC connects. A wrong password gives `STATUS` 0x801F.

**OPC UA server.** With the PLC's **OPC UA server** on (port 4840 by default) a running world is an OPC UA server: UaExpert, a SCADA or an HMI connects to `opc.tcp://127.0.0.1:4840`. Under **Objects** there is an object named after the PLC, holding each program variable (`ns=1;s=<PLC>.<VARIABLE>`, array elements as `A[3]`) and its RUN state. The types come from the IEC types: BOOL → Boolean, INT → Int16, DINT → Int32, UINT/WORD → UInt16, REAL → Float, LREAL and TIME (ms) → Double. Inputs (%IX) are read-only; a value written to the others is seen by the program at its next scan. Browse, Read, Write and subscriptions (a notification when a value changes, a keep-alive when nothing does) are supported. PLCs on the same port and address are separate objects on the same server. It serves up to 100 clients; a session answers only on the connection it was opened or last activated on, and is closed when no request comes within the timeout the client asked for (10 s to an hour).

**OPC UA security.** With the OPC UA server on, three more settings appear on the PLC:

- **OPC UA security:** `none` (no security, the default), `signed` (Basic256Sha256 signed, or signed and encrypted) or `signed and encrypted` (encrypted only). With security on, no unsecured session can be opened; only the endpoints can be asked for. The server's certificate is made on the first start and kept (`%LOCALAPPDATA%\RobotWinStudio\pki\own`); clients such as UaExpert trust it once.
- **OPC UA users:** `operator:password, viewer:password:ro`. A user ending in `:ro` (or `:okur`) reads but cannot write. With users named, anonymous login is off. The password always crosses the network encrypted with the server's certificate.
- **Accepted clients:** `trusted only` accepts the certificates in the `pki\trusted` folder. An unknown client is refused; its certificate lands in `pki\rejected` and the event log says where to move it. `all` accepts every client (for a closed test network).

With the listening address `0.0.0.0` and neither security nor users, the event log warns: anyone on the network can read and write the PLC.

**Code in a file from elsewhere.** If a project or world downloaded from the internet (marked so by Windows) carries code, that code does not get the app's rights. The world's C# scripts, with the force fields and wind sources they define, and the FMU parts run in a process of their own: at most 1 GB of memory, no writing to your files, stopped when a call takes longer than 5 s. A script's own circuit parts are left out, since they would run in the circuit's solver. Where that process cannot be had you are asked whether you trust the file's source before the simulation starts. **Trust and run** removes the file's mark and it is not asked again. ESP32 code runs in a sandbox and Arduino code in the emulator, so they are not asked about; if the sandbox cannot be set up, the ESP32 code of such a file does not run at all.

**Your own blocks, functions and arrays.** A program can define its own `FUNCTION_BLOCK`s and `FUNCTION`s (before or after the program):

- A `FUNCTION_BLOCK`'s `VAR_INPUT`, `VAR_OUTPUT` and `VAR` variables are separate in each instance and kept between scans; it can use blocks such as TON and other blocks of your own. An instance is called like the standard blocks: `D1(IN := Button, Q => Lamp);`, its output `D1.Q`.
- A `FUNCTION` keeps nothing (its variables start afresh at every call); its result is assigned to its own name. It is called with named arguments (`Scale(Raw := x, Hi := 10.0)`) or in the order of its `VAR_INPUT` (`Scale(x, 0.0, 10.0)`); an input not given takes its initial value. It cannot call itself.
- Arrays: `ARRAY[1..8] OF INT := [3, 1, 4]`, arrays of timers and blocks too (`Delay : ARRAY[0..3] OF TON;` → `Delay[i](IN := …);`, `Delay[i].Q`). An index outside the array puts the PLC in STOP. In the panel and on an HMI the elements show as `A[3]`.
- Inside blocks and functions there are no direct addresses (`%IX0.0`) or `AT`: the program reads the inputs and gives them to the block.
- Types are defined in `TYPE … END_TYPE`. Structures: `Part : STRUCT Id : INT; Weight : REAL := 0.5; END_STRUCT;`. Their fields are read and written as `P.Id`; structures nest, a field can be an array (`P.Marks[2]`), and there are arrays of structures (`Line[i].Id`). `P := Q;` and `Line[i] := P;` copy a whole structure field by field; an initial value is given as `P : Part := (Id := 1, Weight := 2.0);`. In the panel and on an HMI the fields show as `P.Id`, `Line[2].Id`.
- Enumerations: `State : (Idle, Run := 10, Fault);`. Their values are used by name (`Run`) or as `State#Run`, and can be `CASE` labels.
- `VAR_IN_OUT` gives a block or a function the caller's own variable; what the block changes is written back to the caller. Structures and arrays are passed to blocks this way: `Move(Target := Line[2]);`. It must be given on every call.
- Text is declared as `STRING` (at most 80 characters) or `STRING[20]`; longer text is cut to that length. It is written `'Hello'`; inside it `$'` is a quote, `$$` a dollar, `$N` a line break, and two hex digits like `$41` one character. The functions are IEC 61131-3's, positions counting from 1: `LEN`, `LEFT(S, 3)`, `RIGHT`, `MID(S, L, P)`, `CONCAT(A, B, …)`, `INSERT`, `DELETE`, `REPLACE`, `FIND`; inputs can be named too (`MID(IN := S, L := 2, P := 3)`). To convert: `INT_TO_STRING`, `REAL_TO_STRING`, `TIME_TO_STRING`, `STRING_TO_INT('42')`, `STRING_TO_REAL`. Strings compare with `=`, `<`, `>` and join with `CONCAT`, not `+`. There are arrays of strings, and strings can be structure fields, block inputs and function results; the panel shows them in quotes, and OPC UA reads and writes them as String.
- Arrays of more dimensions: `M : ARRAY[1..3, 0..3] OF INT;`, an element is `M[i, j]`. Initial values go row by row; `[10(0), 2(1)]` is ten 0s and two 1s. Arrays of structures, strings and blocks can have more dimensions too (`Grid[1, 2].Full`).

```
FUNCTION_BLOCK Debounce
VAR_INPUT IN : BOOL; PT : TIME := T#30ms; END_VAR
VAR_OUTPUT Q : BOOL; END_VAR
VAR OnDelay, OffDelay : TON; END_VAR
OnDelay(IN := IN, PT := PT);
OffDelay(IN := NOT IN, PT := PT);
IF OnDelay.Q THEN Q := TRUE; ELSIF OffDelay.Q THEN Q := FALSE; END_IF
END_FUNCTION_BLOCK
```

With **Language** set to *Ladder* the program is a ladder diagram (LD): **Open the ladder editor** shows the variables on the left (`VAR … END_VAR`) and the rungs in the middle. Each rung has seven columns of contacts and blocks and the coil column on the right; from the toolbar put on the selected cell a normally open or closed contact, a rising or falling edge, a comparison, TON, TOF, TP, CTU, a wire, a coil, a negated coil, a set or a reset coil; **│ link** draws a vertical link from the cell's right side to the row below (a parallel branch: this is how a seal-in latch is built). The selected cell's variable, parameter (`T#2s`, `5`, `>= 50`) and a counter's reset are in the boxes above (**Enter** goes to the box, and from the box back to the cell). The arrows go from cell to cell and rung to rung, **Delete** empties the cell. Click a rung's name to select the whole rung: copy, duplicate, paste or move it. The copy's timers and counters get names of their own (`T1` → `T2`, `T1.Q` → `T2.Q`), declared among the variables. The program is checked as it is drawn; **Generated Structured Text** shows what the rungs turn into. While the world runs, the contacts that pass power and the coils that are TRUE light green.

With **Language** set to *FBD* the program is a function block diagram (IEC 61131-3 FBD): **Open the FBD editor** shows its blocks on a node canvas. Pick the network at the top (**Add network**, **Delete network**; networks run in order, top to bottom, each with its comment in the box beside it). **Add block**, Shift+A or a double-click places a block by searching; several blocks are selected and moved together, and copied with their links: a variable read or written (its name or a direct address such as `%IX0.0`, `%QX0.1`, `%MW2`), a constant (`TRUE`, `5`, `2.5`, `T#2s`), AND, OR, XOR, NOT, the comparisons (>, ≥, <, ≤, =, ≠), ADD, SUB, MUL, DIV, MOD, MAX, MIN, LIMIT, SEL, MUX (up to four inputs), ABS, SQRT, EXPT, LN, LOG, EXP, the trigonometric functions, TRUNC, the shifts SHL, SHR, ROL and ROR, and the TON, TOF, TP, CTU, CTD, CTUD, R_TRIG, F_TRIG, SR and RS blocks. Drag an output to an input to link them; pins are coloured by type (BOOL green, a number blue, a TIME orange, grey when the type comes from its variable) and a link whose types do not fit is not made (a TON's ET does not go into an AND), nor is a feedback loop (write the value to a variable and read it again). An unlinked PT or PV takes the block's value (`PT = T#2s`); an unlinked R of a CTU or an SR is FALSE. On the right are the selected block's variable or instance name (one is given when it is empty) and value, with the program's `VAR` blocks under them; at the bottom whether the diagram builds. The diagram turns into Structured Text and runs in the same interpreter; every link's value is kept in a hidden variable, so while the world runs each link has its value on it (TRUE / FALSE, a number, seconds) and the band at the top says RUN, STOP or FAULT. **Save and load** loads it into a running PLC too.

![The FBD editor: the TON's input TRUE, its elapsed time 1.19 s, its lamp still FALSE](../../images/en/fbd-editor.png)

Validation (`FbdTests`): a seal-in start / stop through SR holds when pressed and released and drops on Stop; a 200 ms TON leaves the lamp off at 190 ms and lights it at 210 ms; its elapsed time reads 100 ms from the link's hidden variable; with `%MW0` at 58 the ≥ 50 alarm is on and 58 + 5 is limited to 60 by LIMIT; a TIME does not link into a BOOL input nor a BOOL into a PT, a feedback loop is refused; a world's PLC builds and runs its FBD. `RandomDiagramsTests`: 3,000 random diagrams give exactly what their blocks nested in one Structured Text expression give. An error names its network and block.

**Cycle time and bottleneck:** the PLC's **Step variable** (by default `Adim`, the variable a station's `CASE` steps run on) is watched: the panel shows the current step and how long it has been there, the finished cycles (each return to the first step) and the average cycle time, the step that takes longest and its share of the cycle. The step that slows the station (a throttled cylinder stroke, say) is found this way.

### HMI (operator panel)

The **HMI** tab in the bottom panel is an operator panel bound to the PLCs' variables. The panel is drawn in the **HMI designer**, opened with **Design…**:

- **Screens** (top left): a panel can have several screens; **+ Screen** adds one, a click on a chip designs that screen. With no element selected, the screen's name is changed on the right, or the screen is deleted (with the elements on it); the first screen is the one the panel opens on. A **Go to screen** button opens the screen it names.
- **Palette** (left): indicators (lamp, number, bar, dial, trend), controls (button, switch, set point, motor), the alarm list, text and the screen button. Drag an element onto the panel, or click it.
- **Panel** (middle): the size of an HMI screen (800 × 480, 1024 × 600, 1280 × 800, 1024 × 768), on a grid. Drag an element to move it, pull a corner to size it; with one selected the arrows nudge it by the grid step (Shift: 1 pixel), **Delete** removes it, **Ctrl+D** duplicates it. Several move together; the right-click menu aligns them, spaces them evenly, brings them to the front or sends them to the back, and copies them to another screen. Zoom 50–150 %.
- **Properties** (right): label, PLC and variable (from the program's variables, or an address such as `%MW3`), the range of a bar, dial, set point or trend, the unit; a trend's up to four series and the time it shows; a motor's **Start**, **Stop**, **Running** and **Fault** variables; position and size.
- **Alarms** tab: each alarm is bound to a PLC variable: its level (HH high-high, H high, L low, LL low-low, message), its condition (`>=`, `>`, `<=`, `<`, `=`, `<>`) and threshold, and the text the operator reads.

Every change can be undone and the panel is saved with the world; panels made before the designer are laid out row by row.

![HMI designer](../../images/en/hmi-designer.png)

While the world runs the panel is live: lamps, numbers, the bar and the dial show the program's values and a trend draws the last seconds; a **button** holds its variable TRUE while pressed (as an operator's finger), a **switch** turns it on and off, a **set point** gives the program the value typed when Enter is pressed, and a motor's **Start** and **Stop** write TRUE while pressed too. An alarm comes when its condition holds and goes when it stops; it stays in the alarm list until acknowledged (click it, or **Acknowledge** for all), and the tab's bar counts the active and unacknowledged alarms. The panel is shown at its own size with scroll bars; **Fit** fits it to the tab. With several screens, the list above the tab picks one too. Variables bound to an input (`%IX`) cannot be written: their pins set them.

![A running HMI panel](../../images/en/hmi-panel.png)

### Pneumatic cylinder

**Mechanical → Robot cell → Pneumatic Cylinder** is a double-acting cylinder with a single-coil 5/2 valve on top; the rod comes out along the part's +X. When the **SOL** coil is energised (it pulls in at 65 % of the coil's rated current and drops out at 30 %) the supply goes to the cap end, the rod end to exhaust, and the piston goes out; released, it comes back. Each chamber is solved with its own mass and temperature of air: the valve's flow follows ISO 6358 (choked below the critical pressure ratio), filling air heats, expanding air cools and the wall brings it back to room temperature. Pressure × area pushes the piston, the seals rub and the stroke ends at the stops. **Speed** throttles the exhaust (meter-out speed control). **EXT** and **RET** are the outputs of the magnetic sensors at the end positions. The coil is a real load in the circuit: drive it from a Modbus module, a board or a limit switch's contacts. The rod pushes boxes; the panel shows the position, speed, both chambers' pressures, the force and the air used (normal litres).

With **Valve** set to `double coil` (or with the *double solenoid* ready-made part) the valve has no spring: **SOL** sends the piston out, **SOL2** back, with both released it stays where it was (a valve with memory), and with both energised it does not move. Choose it when the cylinder must stay where it is when the power goes.

With **Action** set to `single-acting (spring)` (or with the *single-acting* ready-made part) it is a single-acting cylinder
on a 3/2 valve: energised, the valve fills the cap end; released, it vents it and the spring pushes the piston back. The rod
end breathes the room through its vent, so it takes no air from the supply: about half a double-acting stroke's. The spring
pushes back with some 6 % of the full force retracted and 12 % at full stroke (set them under **Spring force**), so against
a wall a Ø20 single-acting cylinder at 6 bar pushes 188.5 N less the spring's 18 N.

**Mechanical → Robot cell → Rotary actuator** is a rack-and-pinion rotary actuator with a 5/2 valve: energised, its table on top
turns about the part's +Z through its **angle** (90° or 180°); released, it turns back. It is the cylinder's air: the rack
travels the pinion's radius times the angle, and the torque is the pressure times the piston's area times that radius
(Ø32 on an 8 mm pinion at 6 bar: 3.86 N·m). Fix a part to the table to turn it; EXT and RET are its end sensors.

### Compressor and air tank

**Mechanical → Robot cell → Compressor** is a piston compressor, its tank and its pressure switch:

- the motor starts when the tank falls to the **cut-in pressure** (6 bar by default) and stops at the **cut-out pressure** (8 bar); the pump delivers its **free air delivery**, a little less the harder the pressure it works against;
- name the compressor (e.g. `KMP1`) as a cylinder's **Air source** and the cylinder takes its air from that tank. Its supply is the lower of its own **supply pressure** (the regulator) and the tank's;
- the air the cylinders draw leaves the tank: if the compressor cannot keep up, the pressure falls and the cylinders slow down and weaken. A line stroking a Ø32 × 200 mm cylinder twice a second wants about 116 NL a minute, which a small 30 L/min compressor cannot keep up with;
- **RUN** is high while the motor runs, **PS** while the tank is above the cut-in pressure: a PLC builds its "no air" alarm from it;
- **L** and **N** are its motor's supply (**Motor supply voltage**, 230 V by default). Wired, the motor draws its power from the circuit: 750 W at 230 V is 3.26 A, five times that for the first 0.3 s of a start, so a fuse, a breaker or a supply's limit sees it (and a thin wire burns). A supply under 80 % of the rating will not start it, and one that sags under it stalls it (event `motor_supply_low`). The hydraulic unit has the same pins: its current follows the pressure its pump works against. Left open, either runs off an ideal supply of its own, as before;
- the panel shows the tank pressure, the motor's duty, how often it cut in, and the air pumped and drawn.

With a vacuum cup's **Vacuum generator** set to `ejector` (or with the *with ejector* ready-made part) its vacuum comes from a venturi run on compressed air:

- the vacuum it can reach rises with its supply pressure: it gets to its best (85 kPa by default) at about 4.5 bar and to a third of it at 1.5 bar;
- while on, it draws its **air consumption** from the tank of the compressor named as its **Air source**;
- a weak air line weakens the hold: a Ø50 mm cup lifts a 5 kg box at 6 bar and cannot at 1.5 bar.

Once the vacuum holds, the cup's bellows closes and draws the part up by itself, 12 mm at most. A part it has lost is taken again only when the cup is pressed onto it anew.

### Hydraulic cylinder and hydraulic power unit

**Mechanical → Robot cell → Hydraulic Cylinder** is a double-acting cylinder with a 4/3 directional valve on it (closed centre, spring-centred); the rod comes out along the part's +X. With **SOLA** energised the pressure goes to the cap end and the piston goes out, with **SOLB** to the rod end and it comes back; with both released the ports close and the trapped oil holds the rod where it is (a load does not drop when the power goes).

- The **speed** comes from the flow through the valve's two edges: the oil coming in from the pressure side and going out to the tank flows at the same rate, Q = Kv √Δp at each edge (turbulent orifice flow). The **valve rated flow** is one edge's flow at a 10 bar drop. A bigger load leaves less drop for the inlet edge, and the cylinder slows.
- The **force** is pressure × area. A load more than the oil can give stops the cylinder. At an end or against an obstacle the pump's flow goes over the relief valve, the pressure rises to the valve's setting and the cylinder pushes with its full force.
- It comes back faster: the rod side's area is smaller, so the same flow moves the piston faster.
- The coils are real loads in the circuit (10 W by default: 0.42 A at 24 V). The cell I/O's 24 V outputs are protected 0.5 A transistor outputs; a stronger coil needs a relay in between, or the output overheats and turns off.

**Mechanical → Robot cell → Hydraulic Power Unit** is an electric motor, a fixed-displacement gear pump, an oil tank and a pressure-relief valve:

- the pump's flow is **displacement × speed** (with a 93 % volumetric efficiency): 8 cm³ × 1450 rpm ≈ 10.8 L/min;
- with the unit's name in a cylinder's **Hydraulic unit** (e.g. `HPU1`) the cylinder is fed from it. The line pressure is where the pump's flow equals what the cylinders take plus what returns to the tank over the relief valve: with a large valve and a small pump the cylinders' speed is set by the pump's flow (a Ø40 mm cylinder on 10.8 L/min ≈ 0.14 m/s);
- when the cylinders stop, the flow goes over the relief valve. The pressure rises to the valve's setting (and 10 % above it at full flow), that power heats the oil, and the tank's surface gives the heat to the room;
- **RUN** is high while the motor runs, **PS** while the line pressure is above 80 % of the setting;
- the panel shows the line pressure, the pump's flow and what returns over the relief valve, the motor's power and the oil's temperature; the cylinder's panel the valve's position, the chambers' pressures, the force and the flow it takes.

The **Hydraulic cylinder (with a PLC)** template is a ready example: a unit with an 8 cm³ pump feeds a Ø40 × 200 mm cylinder, and a PLC drives it out and back to its end sensors, counting the strokes.

The pressure waves of the oil's compressibility die out within a millisecond, under the world's step. So the hydraulic network is solved quasi-statically each step: the speed comes from the valve's flow and the load, the force from the pressure; the rod's slider follows that speed with a drive whose force is limited to pressure × area.

### Fault scenarios

A photoelectric sensor, limit switch, pneumatic cylinder or Modbus module can fail at a set time with **Add component → Fault scenario** in the inspector: a dirty lens (the range drops), a stuck or dead output, a welded contact, a broken lever, a seal leak, a stuck valve, a low supply, a lost network. Set its **start time** and, where it has one, its **size** (the range left, the leak, the pressure); when it begins it is written to **Events**. A PLC program's reaction to the fault (a step that waits forever, a timeout alarm) can so be tried before it meets the real one.

The hydraulic side's faults go through the same flow balance as the healthy circuit:
- **Hydraulic cylinder:** a stuck valve (the spool stays where it is), an internal leak (a worn piston seal, L/(min·bar): it slows down under load, draws oil even standing at its end stop and heats the oil; the flow over the relief valve falls by as much).
- **Hydraulic unit:** a worn pump (the volumetric efficiency left, %: the flow and the speed fall with it), a low relief valve (bar: the line pressure and the force fall, the PS pressure switch never closes), a tripped motor protection (the pump stops, the pressure falls to zero, the RUN output goes off).

A robot's sensors can fail the same way:
- **IMU (MPU-6050):** gyro drift (°/s), vibration noise (m/s²), a frozen reading, no answer on I²C.
- **Compass (HMC5883L):** a magnet nearby (µT), no answer on I²C.
- **GPS:** sky lost (the NMEA goes on with no valid position), multipath (a shift east, m).
- **LiDAR:** a dirty window (the range shortens), a stalled motor.
- **Line sensors:** a dirty lens (the signal drops), a burnt-out IR LED on the TCRT5000.

The firmware's reaction to bad readings can so be tried: a heading integrator drifting, a timeout when a sensor goes silent, sensor fusion rejecting the bad input.

### Modbus TCP remote I/O

The **Mechanical → Robot cell → Modbus TCP Remote I/O** module has 8 digital inputs (DI1–DI8) and 8 digital outputs (DO1–DO8), wired with cables to a light curtain, a conveyor's photo-eye or a robot's inputs. While the world runs the module is a Modbus TCP server (by default `127.0.0.1:5020`, unit 1): a PLC, HMI or SCADA program on the same computer (Codesys, Node-RED, `pymodbus` …) connects as to a real module. Set **Listening address** to `0.0.0.0` to let other computers on the network connect.

| Modbus | Address | Meaning |
| --- | --- | --- |
| Coil (01, 05, 15) | 0–7 | DO1–DO8: the value written drives the output pin |
| Discrete input (02) | 0–7 | DI1–DI8: 1 when the pin's voltage is above half the I/O voltage |
| Input register (04) | 0 | The inputs' bit word (DI1 = bit 0) |
| Holding register (03, 06, 16, 23) | 0 | The outputs' bit word; writing it sets the coils |
| Input register (04) | 1–4 | AI1–AI4: 0–10 V analog inputs, in millivolts (12 bits, 2.44 mV steps; 100 kΩ input) |
| Holding register (03, 06, 16) | 1–2 | AO1–AO2: 0–10 V analog outputs, in millivolts (12 bits); load at least 1 kΩ |

Modules sharing a port are told apart by their unit ID (as devices behind a gateway). The ports opened, and any that could not be, are listed in the **Events** tab.

#### Modbus RTU (serial line)

With **Bus** set to `rtu` (or with the **Modbus RTU Remote I/O** ready-made part) the same table is served by Modbus RTU on the module's 5 V TTL serial header (**RX**, **TX**). Wire an Arduino's TX (D1) to the module's RX and the module's TX to the Arduino's RX (D0), and join their GNDs: the sketch is the master over the cable.

- The **RTU baud rate** (1200–115200) and **RTU frame** (`8E1`, Modbus's default, `8O1`, `8N2`, `8N1`) must match the sketch's `Serial.begin(9600, SERIAL_8E1)`. If they do not, the characters arrive broken and the module does not answer, as a real one would not.
- A frame ends with 3.5 characters of silence (1.75 ms above 19200 baud); one whose CRC-16 does not hold, that has a broken character or is for another address goes unanswered.
- Address 0 is a broadcast: carried out, never answered.
- The answer goes out on TX bit by bit 3.5 characters after the request ends.
- The inspector shows the answers, the CRC errors and the broken characters; a line fault injector on the RX line shows how errors are counted.

## Cables

- Every cable has a gauge (AWG), a length and a colour. The default is 24 AWG; 22 AWG when connecting a DC motor or a battery.
- A cable's resistance is real copper resistance. If its current limit is exceeded the cable heats and burns; the **Cables and measurements** tab says **BURNT**.
- A cable is copper of its gauge in PVC: it heats with its current and cools to the air by convection and radiation. Its insulation softens at 105 °C, smokes at 200 °C (smoke rises off the cable) and burns at 300 °C. Hot copper glows in its temperature's colour. At 1085 °C it melts through; if the current is enough, an arc burns across the parted ends, crackling, and goes out as the gap opens. Template: **A glowing wire and an arc**.
- An incandescent lamp's filament and a fuse's element are the same wire model: a lamp draws about thirteen times its rated current cold, warms in a few tens of milliseconds and melts its filament when overdriven. The **Bare wire** part (nichrome, tungsten, copper, steel, aluminium; its diameter and length typed) heats and glows by the same model: a foam cutting wire, a filament without its bulb.
- A cable with **Electrical only** on carries its current and does nothing else: it does not sag, rest on parts, pull its ends or come unplugged. It is drawn along the way it was laid, carried with the parts at its two ends. Harnesses inside a body then take none of the run's time.
- A cable with **Tied** on is cut to its way and held along it with cable ties. Inside one rigid body (both ends on parts fixed together) it rides with that body whatever the body does, a hard start or a tight turn too, and takes almost none of the run's time; a loose cable there swings when the body's acceleration changes by more than 0.15 g. Something else reaching a tied cable (a door swung onto it) still moves it.
- **A servo's own lead** is a parameter of the part: **Cable length** (mm), from the case to the plug. A micro servo comes with 55 mm of it and a standard-size one with 60 mm; the plug sits at its end and cables plug in there. In a narrow body shorten it; at 0 the plug sits at the case, and the cables you plug into it are the servo's whole lead: their length, their way and their **Tied** and **Electrical only** options are any cable's. However long the lead, the servo's collision body is its case.
- Boards are electrically separate until a cable connects them. If you carry a signal between two boards, connect GND too.
- To remove a cable press **Disconnect cable** in the inspector.

### Power report

Every module whose supply range its datasheet gives (GY-521, HC-SR04, GPS and compass modules, LiDARs, the camera, WS2812, servos, TCRT5000, PIR, character LCDs) has its supply pin watched against its own GND through the run. Once the voltage has come into range, a drop below the minimum (a motor's starting current, a weak battery, a thin cable, a regulator's dropout) goes to **Events** at once as a brown-out, and its recovery with how long it lasted and how low it went. Going over the maximum is logged too. When the world stops, the **Power report** lists the order the parts came into range, each one's brown-outs and the ones that never had enough. Boards (Arduino, ESP32) report their own brown-out resets as before.

## Mechanical joints

With an object selected, click another object with the **Attach** (B) tool. A click on a joint's row in the inspector's **Mechanical joints** card shows it in the scene: the part at its other end outlined in amber, where it holds and, for a hinge or a slider, its axis drawn in amber; a second click or another selection hides it. On an object joined to another part, the **Heat links** card under it shows, while the world runs, each heat path to a joined part with its conductance (W/K) and the heat flowing (and which way), naming the piece it reaches (a motor's can or gearbox).

| Option | What happens |
| --- | --- |
| **… · fix to Servo horn / Motor shaft where it is (rotates with it)** | The object is fixed to the servo horn or motor shaft and turns with it. Only offered if the target has a horn or shaft. A potentiometer's knob is one too: what is fixed to it turns the wiper, 280° from stop to stop (a trimmer's screw 25 turns), and its friction (6 mN·m) holds it where it is left; the circuit reads an arm's angle that way. |
| **Fix to the body of … (screw / glue)** | The two objects move as one |
| **Attach with hinge (rotates freely)** | Turns freely about one axis |
| **Attach with slider (slides linearly)** | Slides along a line |
| **Attach with a character joint (shoulder / hip: twists and swings within limits)** | The anchor stays put; the part twists and swings within its limits |
| **Attach with a configurable joint (each axis locked / limited / free)** | Each of the six axes locked, limited or free on its own |

Parts joined by at most two joints do not collide with each other, so parts that touch at a pin do not jam. A joint's **Connected parts collide** box (in its Break section) lifts that for the joint: a flap swung into its frame stops there, an arm's links strike each other. The parts then need their clearance at the pin. Dragging an object brings everything attached to it. Remove a joint with **Detach** in the inspector.

### Rope and pulley

The **Draw a rope** tool in the **Attach** group (hold or right-click the Attach button on the toolbar) lays a mechanical
rope, string or wire. The first click ties one end: on a part or on the ground. Every part clicked after it is a pulley,
drum or peg the rope goes round. A double click on a part, or a click on the ground, ties the other end. While you draw,
the rope's way shows. Backspace takes back the last part, Enter ties the other end where the pointer is, Esc drops the
rope.

The rope only pulls and keeps its length. It loads the parts it goes round, turns them by its friction and slips over
them past the friction limit (e^(μθ)). A click on a rope in the scene tree's **Ropes** section opens its card:

- **Length:** the rope starts taut; made longer by hand it starts slack, **Start taut** puts it back.
- **Diameter**, **Material** (nylon, polyester, aramid, steel wire) and **Young's modulus**.
- For each part it goes round, the **whole turns** it lies round it with (a winch's drum) and the friction (μ).
- **Remove the rope.**

A pulley hinged to the ground with two loads hanging from the rope's ends is Atwood's machine; two pulleys make a block
and tackle. While the world runs the rope is drawn along the simulation's way. The API lays the same rope with
`world.edit` → `add_rope`.

### Limits and breaking

In the inspector every joint has a folded **Break** section under it (**Limits and break** on a hinge or slider). With **Limited travel** ticked a hinge turns between its **Lower limit** and **Upper limit** (°) and a slider slides within them (mm). Past the **Break force** (N) or the **Break torque** (N·m) the joint breaks, the event is logged and the parts come free; a load hung on the end of a cantilever bends its bracket off, for instance. 0 means it never breaks; on a screwed or glued joint the fastening's own strength stands while no force is given.

### Parts that break

With **Parts can break** on in the **Environment** tab, a rigid part comes apart at its most loaded section under a load it cannot carry. The pieces take their mass, inertia and collision shape from the geometry that was cut, and they can break again.

![A steel ball falling half a metre breaks the glass strip on two supports and goes on down through it: falling, as it breaks it, 0.4 s later](../../images/world-break.png)

- **Material:** strength, elongation and fracture toughness come from the part's material. A brittle one, such as glass, ceramic, concrete or acrylic, bears little pulled and much pressed: a concrete post of 40 × 40 mm parts under a pull of 4.2 kN and is crushed under 40 kN. A ductile one such as steel or PLA parts once its whole section flows.
- **Layers and grain:** PLA, PETG, ABS, nylon, plywood and MDF come apart more easily between their layers; wood, balsa and a carbon rod along their fibres. A PLA bar printed upright breaks at half the load of one that lay. The way they run is chosen in **Properties** under **Layer direction** (**Grain direction** for a wood); **Automatic** takes a print as laid with its shortest side up, a wood as cut along its longest. A print filled 20 % bears 0.48 of what a solid one does. A render's safety factor goes by the same strengths.
- **A blow:** a blow lasts less than a few thousandths of a second. The part is strained as far as it can bend in that time, and goes on swinging when the blow is over: a 20 mm steel ball does not break a 4 mm glass strip from 7 cm and does from 20, and a part may break once what struck it has bounced off. A part does not break when what strikes it does not bring the energy the break takes. When it does, the striker gives just that energy and goes on through the pieces.
- **A part that lies flat** is carried all over its face: glass on the floor or on a slab does not bend under a weight on its middle, and does not break when it lands flat. Over two stands the same glass breaks. On a base that is hollow or collides as a mesh it counts as held at its corners.
- **A smaller piece is stronger:** a brittle material breaks at the worst of its flaws, and a smaller piece has a smaller worst one. Half of a broken glass part bears 1.10 times what the whole did, a tenth of it 1.39 times; of concrete, 3 % and 10 % more. Struck glass goes to pieces for that reason, not to dust.
- **A crack that stops:** where what strikes a brittle part does not bring the energy the break takes, a crack begins and stops where that energy ends; the next blow takes it on from there. A concrete bar that one blow parts cracks 25 %, 49 %, 74 % and 95 % of its depth under blows at half that speed and parts at the fifth. A cracked part bears what is left of its section, and as much as a whole one the way that shuts the crack. Plywood and MDF split along their length as well, between their layers; under a load that stays such a split stops where the pressing beside it shuts it, while blow after blow the loose half swings until it tears off. A crack shows as a line on the part, and **Events** has its depth. An analysis's recording has the crack too: its replay draws it from the blow that opened it on.
- **Through the joints:** what is attached to the part that was struck is strained as well: a block that lands can break the bar on it off at its root.
- **Bending:** a ductile part (steel, aluminium, PLA) flows first: it bends, or twists, and stays so. A load that stays bends it until the stiffening metal carries it, a blow until its energy is spent; what that takes turns to heat, and what struck it bounces that much less. Bent past what its material stretches it parts there, and bent to and fro it cracks. Glass and a circuit board break without bending.
- **The crack and its surface:** a brittle part opens across its largest tension: square to a bar that is bent or pulled, at 45° in one that is twisted. A glass pane struck away from its edges parts in a star round the place, in 4 cracks at the least blow that breaks it and up to 14 at a hard one. The surface is the material's: glass is smooth where the crack began and rough away from there, wood leaves splinters along its grain, a metal dimples with a lip along its edge, a plastic grains or tears. Both pieces carry the same surface, so they fit.
- **Fatigue:** a load that comes and goes wears a part, however far under its strength. The stress at the outside of each section is counted cycle by cycle and taken off the material's S–N line; a section that has had its life parts. Steel under its endurance limit never wears.
- **A warm part** bears less: PLA at 55 °C breaks at 69 % of its cold strength.
- **A part that spins fast** pulls at itself, and flies apart at the speed it cannot hold.
- **What is attached:** a joint, a rope, a cable and a load on the timeline go with the piece they are on.
- **Each piece on its own:** a piece takes its share of the part's heat, as warm as the place it was; it gives heat to the air and to what it touches by its own surface, takes the wind by its own face and floats by its own volume. The pieces of a broken magnet are magnets, and a magnet pulls each piece of broken steel.
- **A circuit board** breaks as FR-4 of its outline and thickness does, weaker at its mounting holes. The tracks, pours and leads over the crack part with it. Each piece goes on with the circuit left on it, and what had its supply on the other half goes dark. The nets that opened are in **Events**.
- **A part on a board** comes off where its solder or its leads cannot hold it: pulled by a cable, struck, or left behind when the board stops. It flies on as a body of its own, its pads stay bare, and the circuit loses it; what is plugged into it goes with it. A 10 g relay tears off at a shock that leaves a chip resistor where it is, since breaking solder takes energy a 5 mg part does not bring. Hot solder holds less. **Events** has the part, the load and what it could hold.
- **The load after the break:** what pushes has a weight too. The force follows a piece that gives way no faster than a fall, and presses one that something holds as it did.
- **Stress in a render:** once a part has broken each of its pieces is solved on its own shape under its own loads, and one that bent as the bent solid it is; the colours follow the pieces and the curve. Splinters under a five hundredth of the part stay grey, and the instant a piece is struck is not solved.
![A wooden and a glass bar, whole and broken: the wood's ends in splinters along the grain, the glass rough across](../../images/world-break-surface.png)

- **The record:** the first break is a failure in **Events**, with the section's area and stress. The part is whole again when the world stops.

The rise of stress at a sharp corner (in fatigue too) and, on a wide plate, the bending close round the point it is struck at are not counted; a part's structural analysis has them. The swings inside a blow do not count as fatigue, and a piece that came off begins its life anew. A bend is drawn as the curve it is and collides as two straight sides; the little a metal springs back when the load goes, and bends under a tenth of a degree, are not seen; a hoop or a fork, which a section crosses twice, breaks without bending. The swings of two blows in turn are not added up. A part split along its length bends as one until the split reaches its other end, a crack in a hollow section counts the whole depth as solid, and one that stopped is not drawn while a recording plays. A piece as short as it is thick, or under a two hundredth of the part, does not divide further, and a part falls into 48 pieces at most. Electronic parts do not break, and those on a board do not stiffen it. In the API, [`breaks.list`](../../API.md) gives the breaks, the bends and the cracks that stopped, and `world.life` the life used.

### Character and configurable joints

Both are the same six-axis joint. In the joint's frame, X is the joint's axis, Y its secondary (swing) axis and Z the axis across both. A **character joint** is for a shoulder, a hip or a puppet's limbs. The anchor stays put while the part turns about the axis between its **Twist lower limit** and **Twist upper limit** (−20° … 70° on a new joint). Its lean off the axis stays inside the elliptic cone of **Swing 1 limit** (about Y) and **Swing 2 limit** (about Z), 40° on a new joint. 0° locks that swing.

On a **configurable joint** the inspector's grid sets each axis's **Linear** (slide) and **Angular** (turn) motion on its own: **Locked**, **Limited** or **Free**. A new one has them all free. Only the limited axes' fields appear below it:

- The limited slides share one **Linear limit** (mm): a sphere when all three are limited, a disc for two, a segment for one.
- A limited twist has its lower and upper limit.
- Each swing has its own limit; with both limited they form an elliptic cone.

The folded **Drives** section is a spring and damper that pull the part toward a target. **Slide spring** (N/mm) and **Slide damping** pull it to the **Target position** (joint frame, mm). **Turn spring** (N·mm/°) and **Turn damping** turn it to the **Target twist / swing**. Drives do not act on locked axes. The springs are solved implicitly, so even a stiff one stays stable.

For example, an arm hanging in a 30° cone stops at 30° after a push that would have swung it to 51°. Its anchor stays within 0.2 mm. A vertical slide with a 5 cm linear limit drops 5 cm under gravity and stays there.

### Screwing, gluing, tape, zip ties, solder

For a fixed joint, choose its **fastening** in the inspector. It is not just a label; it sets three pieces of the joint's physics:

1. **Strength:** for screws, the load one screw carries × the number of screws. For glue, tape and solder, the face where the two parts really meet is found, and half of it is taken as bonded. That face is cut into small cells; each has its own strength against opening and against sliding, and takes its own energy to part.
   - Pulled or slid straight, the face carries with its whole area: a weight hung by epoxy from a 1 cm² face holds up to 750 N.
   - A part loaded at its far end opens the face from an edge and lets go of far less: an arm glued to a wall by a 20 × 30 mm face carries 4500 N slid straight, and peels off at 359 N hung 100 mm out.
   - Where the part is weaker than the glue, the part lets go: a weight hung by epoxy from pine, across its grain, tears off the pine at 145 N.
   - The event log says first that it began to open, then whether it was pulled off, slid off or peeled from an edge. The inspector shows the glued face and the most it bears pulled straight; in the API `world.joints` gives them under `glue`.
2. **Heat path:** a layer of glue passes heat by its conductivity ÷ thickness, screws and a zip tie by how hard they press the faces together. A thin glue line over the whole face passes it best: two aluminium blocks joined with epoxy reach the same temperature within a minute, while with a zip tie they stay 10 K apart.
3. **Temperature:** adhesives and plastic threads soften. Strength falls linearly from the softening to the release temperature. The joint's temperature is the mean of the two parts in the heat network. A 1 kg block hot-glued under a beam holds at 25 °C and falls when the parts are at 95 °C.

| Fastening | Strength | Heat path (layer, contact share) | Softens → lets go |
| --- | --- | --- | --- |
| Fixed (unspecified) | unbreakable | pressed by two M3 screws' preload | — |
| M3 screw + nut (2) | 2 × 1000 N | pressed by their preload | — |
| Screw into plastic (M3, 2, self-tapping) | 2 × 250 N | pressed by 2 × 125 N | 60 → 110 °C |
| Cyanoacrylate (super glue) | 6 MPa | 4000 W/m²K, 50 % | 80 → 120 °C |
| Epoxy | 15 MPa | 2000 W/m²K, 70 % | 60 → 110 °C |
| Hot glue | 1.5 MPa | 400 W/m²K, 30 % | 55 → 85 °C |
| Double-sided foam tape | 0.5 MPa (0.48 pulled) | 100 W/m²K, 80 % | 90 → 150 °C |
| Zip tie | 220 N | pressed by 110 N | 80 → 160 °C |
| Solder (Sn63/Pb37) | 30 MPa | 200 000 W/m²K, 30 % | 150 → 183 °C |

A box lid can also be set to **Lid screwed on**; it is screwed down when it seats on the rim, and a "cannot be screwed" warning appears when it does not.

### Gears, belts and lead screws

Select a part on a hinge or a slider, choose **Add component → Gear, belt, lead screw, cam**, then another joint of the world and the kind:

| Kind | Joints | What happens |
| --- | --- | --- |
| **Gear pair** | hinge + hinge | The other gear turns at the ratio of the teeth, the other way. |
| **Belt** | hinge + hinge | It turns at the ratio of the pulley diameters, the same way (a chain does too). |
| **Rack and pinion** | hinge + slider | Each turn of the pinion slides it by its circumference. |
| **Belt-driven carriage** | hinge + slider | Like a 3D printer's X/Y axis: each turn of the pulley moves it by the pulley's circumference. |
| **Lead screw** | hinge + slider | Each turn of the screw advances the nut by its lead. |
| **Cam and follower** | hinge + slider | As the shaft turns, the follower rises along the cam's profile: **Lift** (mm) and **Lobes** (an eccentric has one), lift L/2·(1 − cos nθ). The follower's weight and load come back to the shaft as torque. |

It is a constraint, not a motor: the two joints move together and the driven side's load comes back to the driving one. The motor of a screw lifting a carriage feels its weight as torque. The sizes come from the parts: a cylinder's diameter is its gear's tooth count (module 1), or its pulley's or screw rod's diameter. Other shapes start at 20 and 40 teeth, a GT2 pulley or a T8×8 screw. **Reverse** is a crossed belt, an idler gear between the two, or a left-hand thread.

**Which way it turns:** each joint's positive turn is right-handed about its own axis (thumb along the axis, fingers the positive way). While the driving joint turns the positive way about its axis, a gear pair turns the other joint the negative way about that one's axis and a belt the positive way; **Reverse** swaps this. On shafts whose axes cross (a bevel pair from a propeller shaft to a wheel) "same" and "opposite" are about each shaft's own axis, so it is looked at: with one of the coupled parts selected, the scene draws an arrow round each of the two shafts. The arrows show the way the other shaft turns while the driving one turns the positive way; a wheel that turns the wrong way gets **Reverse**.

**Efficiency** is the friction of the teeth or the thread, proportional to the load they carry. The defaults are 98 % for spur gears, 95 % for a rack and 97 % for a belt. A lead screw's efficiency comes from its thread's angle (trapezoidal thread, plastic or bronze nut, μ = 0.15): about 66 % for a T8×8, about 36 % for a T8×2. At 50 % or less the screw is **self-locking**: with the motor stopped the load cannot turn it back. So a vertical axis on a T8×2 stays where it is, while one on a T8×8 slowly comes down. While running, **Live readings** show the coupling's load and the joint's speed.

**Backlash** is the total play between the teeth, given at the driven side: degrees for a gear, millimetres for a rack, a belt-driven carriage or a screw. Inside the play the two sides move independently, and the teeth push only once their flanks meet. A motor that reverses does not move the driven side until it has crossed the play: 1° of play at 0.1 rad/s is a 175 ms wait. **Belt stiffness** (N/mm) is how much the belt stretches under load: a belt joins the two sides like a spring, and 0 is rigid.

### Spring and damper

Give a part on a hinge or a slider a spring of its own with **Add component → Spring and damper**. On a hinge it is a torsion spring (**N·mm/°**), along a slider a coil spring (**N/mm**). Enter the spring rate as the catalogue gives it. The spring pulls the joint toward its **Free position** and works together with a motor: a motor holding a lever against its return spring carries the spring's k·θ torque. **Damping** is a brake proportional to speed (a shock absorber, a gas strut, a door closer). A spring the substep can follow pushes with its stretch at the substep's start (symplectic), so it loses no energy of its own: the damping comes from **Damping** alone. A spring too stiff for the substep to follow is solved implicitly, so even a very stiff one stays stable. On a slider, 1 kg on a 1000 N/m spring sags 9.81 mm and swings with a 199 ms period; critically damped, it settles without overshooting. While running, **Live readings** show the spring's torque or force and the joint's position.

### Bearings

**Add component → Bearing** chooses what the joint turns in or slides on. Its friction grows with the load it carries. On a hinge the friction torque is μ × load × bore / 2 (SKF's simplified friction moment). On a slider the friction force is μ × the load across the rail.

| Hinge | μ | Slider | μ |
| --- | --- | --- | --- |
| Ball bearing (608) | 0.0015 | Linear bearing (LM8UU) | 0.003 |
| Needle bearing | 0.0025 | Ball rail (MGN) | 0.004 |
| Bronze bushing (oiled) | 0.08 | Wheeled carriage (V-slot) | 0.005 |
| Plastic bushing (POM / PTFE) | 0.15 | Plain slide (plastic, dry) | 0.15 |
| Pin in a printed part (dry) | 0.3 | | |

A 10 kg flywheel at 10 rad/s on an 8 mm ball bearing loses only 0.02 rad/s in two seconds; on a bronze bushing it loses 1.26 rad/s. A heavy part brakes its bearing more. The joint's **friction** value stays as the load-free part (seals, grease). While running, **Live readings** show the bearing's friction at that moment.

On a plain bearing (bronze or plastic bushing, pin) **Fit** chooses an ISO 286 fit (H7/f7 … H7/p6). The list shows each fit's clearance at this bore in µm. The chosen fit's mean clearance stands for the bushing's usual one; a negative one is an interference and grips the bearing at once. A shaft growing with heat can close the clearance. On a screwed joint (**screw and nut**) **Tightening torque** gives the torque per screw; the preload follows from it by VDI 2230. 0 is the highest torque the screw or the part allows.

### Power transmission parts: a mechanism built as in reality

The **Power transmission** group of the **Mechanical** palette has parts at their real sizes: POM spur gears (module 1, 20/30/40/60 teeth, involute profile), a brass z12 pinion, GT2 pulleys (20/40/60 teeth), 608ZZ, 688ZZ, 625ZZ and 6000ZZ bearings, a KP08 pillow block, Ø8 and Ø5 steel shafts, T8 lead screws (lead 8 and 2) with their brass nuts, an LM8UU linear bearing, a shaft collar and a 5 × 8 flexible coupler. Their 3D models are generated from their dimensions: the gear's involute teeth, the pulley's GT2 grooves, the bearing's rings and shields, the screw's multi-start trapezoidal thread. Their masses come from their materials (POM, brass, die-cast zinc, steel, aluminium) or the catalogue. Ring-shaped parts also collide as rings, so a shaft passes through the bore.

Place the parts as in a real machine. You do not draw the joints; **Build the mechanism** (or starting the world) reads them from where the parts are:

- A shaft through the bore of a bearing or a KP08 **turns** in it, with that bearing's friction.
- A gear, pulley, collar or coupler whose bore sits on a shaft is **fixed** to it with its set screw.
- An LM8UU on a rod **slides** along it.
- Two gears with parallel axes and the same module whose pitch circles touch **mesh**: the centre distance must be m·(z₁+z₂)/2.
- A nut on a lead screw **drives** the carriage on slides it is fixed to. A right-hand screw turned clockwise, seen from above, raises its nut.
- Meshing gears start with a tooth in a space, not tooth on tooth: when they are assembled, the driven gear is turned by at most half a tooth pitch.
- A pinion with its axis across a rack and its pitch circle on the rack's pitch line **meshes** with it (an m1 rack's pitch line is 1 mm under its top). If the rack slides on a rail, the pinion drives it. If the rack is fixed, the pinion rolls along it and carries the carriage its shaft turns in, as on a CNC gantry. Each turn of the pinion moves it by its circumference: 62.8 mm for a z20.

**Belts:** select a pulley and press **Fit a belt → (the other pulley)** in the inspector. The axes must be parallel and the belt grooves in one plane. The belt's length comes from its two straight spans and the arcs it wraps. The inspector names the closed GT2 belt to buy and how far to move a pulley to tension it. A 20T and a 40T pulley 80 mm apart need a 220.5 mm belt; for a 232 mm belt, move a pulley 5.75 mm. The shafts are coupled at the ratio of the diameters, turning the same way. The scene draws the belt at real GT2 sizes: a 0.63 mm back, and teeth at a 2 mm pitch that sit in the first pulley's grooves and run with the belt as it turns.

Nothing is assumed: a gear on no shaft falls, a shaft in no bearing is not held, a bore that is too small does not go on, and in one too large the shaft is loose. The **Events** tab and the part's inspector say so. Bolt the bearings and pillow blocks to the frame or mark them **Fixed**; a fixed KP08 shows two M6 bolts in its base slots. The joints it builds appear in **Mechanical joints**, where you can edit them.

**Stepper motor:** build a whole axis with the NEMA 17 (17HS4401 or the pancake 17HS08) and the A4988 driver from the **Parts** tab. Wire it up:
- 12 V → VMOT, 5 V → VDD;
- RST → the SLP beside it (left open, it keeps an A4988 in reset and the motor doesn't turn);
- a board's pin or a square wave to STEP, the direction to DIR;
- 1A/1B → the motor's A+/A−, 2A/2B → B+/B−.

A coupler, gear or pulley that goes on the motor's Ø5 D-cut shaft is fixed to it, and a lead screw in the coupler's other end turns with the motor. The motor runs on its real equations:
- each winding's resistance and inductance;
- back-EMF and torque that follow the rotor's angle (1.8° a step);
- the magnets' detent torque.

The driver counts STEP edges, microsteps down to 1/16 with MS1–MS3, and drives the phase currents to the current limit as far as VMOT allows, so the torque falls as the speed rises. The motor's torque turns the rotor in the physics. The shaft's inertia and the screw's load and friction reach the motor itself: overloaded, or started too fast without a ramp, it loses steps as a real one does. So does a lightly loaded motor in full steps near its rotor's own swing (100 to 200 full steps a second for a NEMA 17): start above it, or wire MS1 for half steps.

The motor counts the steps it loses: the event log tells the first, and **Fault finding** how many steps and degrees its shaft stands from where the pulses say. On the oscilloscope and in a recording it is the `LOST` channel.

Two more drivers sit beside the A4988, with the same pinout:
- **DRV8825:** 1/32 microstepping with M0–M2. It makes its own 3.3 V logic and has no VDD pin (that pin is FAULT). It pulls RST and SLP to ground inside: connect both to 3.3–5 V. VMOT 8.2–45 V.
- **TMC2209:** 1/8, 1/16, 1/32 or 1/64 with MS1/MS2. It spreads each step to 1/256 between two STEP edges (MicroPlyer), so the motor turns quietly and smoothly. VM 4.75–29 V.

Set the current limit with the driver's **Current limit** value; it stands for the Vref setting on the board.

If a motor lead touches ground, an A4988 and a DRV8825 turn off and stay off; a DRV8825 does so for a lead on the supply and a shorted winding too. Remove the short, then take SLP (A4988) or RST (DRV8825) low and high again.

**A Z axis with an Arduino:** the `z-axis-stepper` firmware in the **Stepper Z axis with Arduino** template (built in, no libraries) drives an A4988 from an Uno: D2 → DIR, D3 → STEP, D8 → EN. It lifts the carriage 40 mm on a T8 lead screw and lowers it again, raising and lowering the speed at a steady acceleration (the ramp AccelStepper makes). A motor started at full speed without a ramp stalls; ramped, it follows.

The physics is not an animation. Gears and screws are joined by constraints in the solver, as engineering multibody programs do it. The motor's torque comes from the load, the efficiency, the backlash and the bearing friction. Solving each tooth touching the next with collisions would be slow and unstable, so gears meet in the meshing constraint rather than through their bodies. If you want to use your own 3D models, join them with hinges or slides using the **Join** tool, then pair them with **Add component → Gear, belt, lead screw, cam**. The physics works the same way.

### Mates: placing parts by a face, an edge or an axis

![The mate panel: a hub's hole and a shaft picked, the shaft shown in its place as Concentric](../../images/en/mate-panel.png)

Pick the **Mate** tool on the toolbar (H). The face, hole, shaft, edge or corner under the pointer lights up before you click; a click puts it in row 1 of the panel. Then pick the second one on the other part. The part is shown at once where it would go; **Add** (Enter) makes the mate, and until then the document does not change.

- **What is picked:** the round face of a hole, shaft, wheel or gear gives its axis. Where several lie over one another, **Tab** goes to the next (Shift+Tab back). The filter at the top picks faces, edges, axes or points only.
- **Changing a pick:** click a row in the panel, then pick anew; the other row stays. The cross or Backspace lets one go, Esc all of them.
- **A reference between:** the button at the right of a row takes one more place on the same part. The middle plane of two faces, the axis two faces meet in or the point halfway becomes the mate's end. The part's own planes, axes and centre are there too.
- **The kind of mate:** kinds that do not suit the picks are dimmed. The likeliest is chosen by itself. If the part faces the wrong way, press **Flip**.

The kinds:
- **Face to face:** two faces against each other; **Flush:** two faces the same way, in one plane.
- **Concentric:** a shaft in its hole.
- **Coincident:** a corner on a corner, an edge or a face; an axis in a plane.
- **Parallel**, **Perpendicular**, **Distance** and **Angle**. Between an axis and a face the angle is to the face itself: a shaft standing on a face is at 90°, one lying along it at 0°.
- **Range limit** (with Distance and Angle): the part is free within a range and brought to its nearer end when outside it. Within the range it takes no freedom away.
- **Symmetric:** after two faces, axes or points, row 3 takes the face that is the symmetry plane. **Width:** a face of the groove, a face of the tab, the groove's other face, the tab's other face; the tab settles in the middle of the groove, and **Off the middle** moves it from there.
- **Gear:** two axes turn together; the numbers of teeth are typed.

A fixed part stays put and the other settles into place with as little motion as it can. Parts screwed or grouped to it go along. The mates are listed in the scene tree: a double click opens one in the panel, where its picks and value can be changed. The label in the view shows how many degrees of freedom a part has left. A shaft in its hole, for example, keeps two (it slides and turns), and one once its shoulder rests on the bearing.

Mates place a part; while running, a joint holds it. When one degree of freedom or none is left, **Build the joint from the mates** makes that joint: a hinge on the axis if turning is left, a slider if sliding is, a fixed joint if nothing is. A mate that contradicts the others is not added, and the ones it fights are named. When you drag a part, the parts mated to it come along.

### Arm kinematics: forward and inverse

Select a part of an arm you built with servos (for example **Arm 2** in the servo-arm template). The inspector shows a **Kinematics (arm tip)** section. The program follows the joints to find the chain from a base to the part you selected.

- **Base:** a fixed object or a part joined to the ground. If the arm stands free, the heaviest part of the chain is the base.
- **Axes:** each servo horn, motor shaft, hinge and slider on the chain.
- **Tool point:** the middle of the selected part's face farthest from its last axis.

![Inverse kinematics of the servo arm: reach, skeleton and the servos driven from the panel](../../images/en/world-arm-kinematics.png)

| In the section | What it shows |
| --- | --- |
| Servo rows | Each servo's angle (90° as built, 0–180° travel) and the torque the weight puts on it, as a share of its stall torque. Hinges and sliders read "free": physics decides them. |
| Tip (model) | The tool point computed from the angles (forward kinematics). |
| Tip (physics) | While running, the tool point the physics measures and its difference from the model. The difference comes from joint compliance and the servo's dead band; on the servo arm it is 0.2–0.3 mm. |
| Distance to singularity | At 0% the arm is stretched or folded: the tip moves in some directions only with very large angles. A warning shows below 10%. |
| Reach | The nearest and farthest the tip gets over the servos' whole travel. |

**Inverse kinematics:**

1. Type a target in millimetres, or press **Pick in scene** and click in the scene. The point is taken on the plane at the tip's current height.
2. Press **Solve**. The servo angles are found; free hinges stay as they are.
3. Use the solution:
   - While the world is stopped, **Preview** turns the servos to these angles and shows the arm in the scene.
   - While it runs, **Drive servos** gives the servos these angles. This is like a servo tester on the signal wire: it replaces the firmware's pulses, and the servo turns with its own speed, torque and supply. **Hand back to firmware** gives the command back to the firmware.
   - **Copy angles** puts the angles on the clipboard as constants for your code, with the pin each servo is wired to (for example `const int SHOULDER_SERVO = 75;   // 74.9° · D9`).

If a target cannot be reached, the nearest point and the reason are shown, in detail: when the target lies within the arm's span but an axis' limit is in the way, which axis, the angle it would need and its range ("the elbow servo gets there only at 205°, its range is 0…180°"); when it is out of reach, how far it is from the first axis and the farthest the arm stretches; when it is too close to the first axis, how far in the arm can fold. For this the solver solves the target once more as if the axes had no limits. The solution is checked against the scene too: the arm's moving parts (links, servos, the tip) are tested on the way from the current pose to the solved one, often enough that no axis turns more than 1° between checks, against every object outside the arm and the floor; when something is in the way the result says which part hits what, how far along the way and how deep ("On the way there Arm 1 and Obstacle collide (25 % of the way, 1.6 mm deep)"), or "In this pose … overlap" when the solved pose itself does. The arm's own base and parts are no obstacle; a part already touching something where it starts counts only if it goes deeper, and the surface the tip touches where it arrives (putting its point on a surface) does not count.

If all the servo axes are parallel (as on the servo-arm template), the tip moves in one plane. The target is then brought onto that plane. If it moves by more than 1 mm, this is noted too.

**Motorised axes (imported robots):** the joints of an arm brought in with URDF or xacro have motors ([Robot descriptions](#robot-descriptions-urdf-and-xacro)); inverse kinematics solves them too and their rows show the link's name. While stopped, **Preview** shows the arm in the solved pose and **Make motor targets** saves the solution as the motors' targets (the arm goes there when the world runs; it can be undone). While running, **Drive the axes** gives the motors the solved values; each axis goes with the URDF's torque and speed limits and its row shows the motor's target (→). Motorised axes are not in the board's code: **Copy angles** shows only for servos.

A warning shows when a servo spends more than half its stall torque in the solution. With **Show reach envelope in the scene** on, the scene shows:

| Colour | What |
| --- | --- |
| Blue points | Where the tip can go |
| Yellow line | The arm's skeleton, from the axes to the tip |
| Orange | The target |
| Green | The nearest point reached |

### Kinematics and odometry of a wheeled vehicle

Select a wheeled vehicle's chassis (for example the plate of the car template). The inspector shows a **Drive kinematics** section.

![The mecanum car sliding sideways: wheel speeds, speed from the wheels and the real one, odometry drift, both paths in the scene](../../images/en/world-vehicle-kinematics.png)

The program finds the motors with wheels on their shafts and recognises the kind of drive:

| Kind | What it can do |
| --- | --- |
| Differential (2 wheels and a ball caster) | Drives forward and turns; cannot move sideways. |
| Skid steering (4 wheels) | The wheels slide sideways when it turns. |
| Mecanum | Goes in every direction. Type A wheels go to the front right and rear left, type B to the front left and rear right; with them changed over the car turns slowly and slips, and its turning arm is written here. |
| Omni | Goes in every direction. |

The track, wheelbase and wheel diameter are noted.

| In the section | What it shows |
| --- | --- |
| Wheel rows | While running, each wheel's speed in rpm and whether it turns forward or back. |
| Tekerleklerden (from the wheels) | The chassis speed and turn rate computed from the wheel speeds (forward kinematics). |
| Actual | The speed the chassis really has in the physics. If the difference is large, the slip is shown as a percentage. |
| Odometri (odometry) | The position and heading estimated from the wheel encoders. |
| Sapma (drift) | How far the estimate is from the true pose, and that as a share of the distance driven. |

**Reset odometry** puts the estimate back on the true pose. Every run also starts from zero. With **Show paths in the scene** on, two paths are drawn:

- orange: the estimated path;
- green: the true path.

On a flat floor the two-wheel car drifts less than 1% of the distance over a 46 cm arc. Wheel spin, skid steering and bumps make the drift larger, as they do in reality.

**Inverse kinematics:** type the forward speed you want, the sideways speed (for mecanum and omni) and the turn rate. Right below, each wheel's speed in rpm and its direction appear, with the turning radius. For a skid-steered vehicle a note says the real turn will be slower than the wheels compute.

### PID tuner: a motor's speed loop

Select a DC motor. In the inspector press **Speed control → PID tuner…**, or right-click the motor in the scene tree. The tuner opens in a window of its own.

The experiments run on a copy of the world: no firmware runs, and the physics is complete. The motor's load is the wheel you fitted and the vehicle it drives. Units are your firmware's: the command in PWM (0–255), the speed in rpm of the output shaft.

![The PID tuner: step test and model, the chosen rule's response in the model and in the real physics, the PWM command](../../images/en/world-pid-tuner.png)

1. **Step test:**
   - Enter the supply voltage (taken from the world's battery) and the test PWM, and press **Run the step test**.
   - The PWM is applied to the motor at standstill, and its speed is measured until it settles.
   - A first-order-plus-dead-time model is fitted to it (Smith's two-point method). The gain (K), time constant (τ) and dead time (θ) are shown, and the model is drawn over the measurement.
2. **Rule:**
   - Enter the period your PID runs at in the firmware; half a period is added to the dead time.
   - Optionally, also enter the closed-loop time constant (τc) and the speed to try.
   - Four rules are listed. Each shows its gains (Kp, Ki, Kd) and the rise, overshoot and settling the model predicts:

     | Rule | When to use it |
     | --- | --- |
     | SIMC (PI) | First choice for most motor speed loops |
     | IMC (PID) | When dead time matters |
     | Ziegler–Nichols | Classic, aggressive |
     | Cohen–Coon | Large dead time |

3. **Try in real physics**:
   - The chosen gains run in the physics as the same discrete PID as the copied code: derivative on the measurement, output limits, and the integral held at a limit (anti-windup).
   - The response the model predicts and the one the physics gives are drawn on one graph and compared in numbers.
   - If the PWM sits at its limit most of the time, or the physics overshoots much more than the model, the reason is given.
4. **Copy code**: a `pidStep(setpoint, y)` function for Arduino, with the gains, the period and the limits.

**Position loop (a motor with an encoder, a DC servo):** choose **Position loop** at the top of the window. The step test is the same; the model gives the speed, and the position is its integral.

- The rules are SIMC's rules for an integrating process:

  | Rule | When to use it |
  | --- | --- |
  | SIMC (PD) | First choice: fast, no overshoot |
  | SIMC (PID) | A load that pulls (an arm, gravity): closes the lasting error |
  | SIMC (PID), smooth | Friction and backlash |

- The setpoint is in degrees (empty: 90°). In the physics the angle is counted like an encoder, past a full turn too.
- A position loop drives the motor both ways: **Bidirectional driver** stays on.
- In the copied code `y` is the angle read from the encoder. The sign of the result gives the direction, its size the PWM.

## Physics and environment

Every object's inspector has a **Physics** section:

- **Fixed in place**: the object is fixed to the floor or table and does not move.
- **Material**: every material the physics knows: PLA, PETG, ABS, PET, nylon, PTFE, acrylic, aluminium, steel, copper, lead, carbon, wood, plywood, balsa, MDF, cardboard, rubber, FR4, foam (EPS), glass, concrete, ceramic. Friction and bounce depend on the material. The card under the list gives the material's numbers: density, Young's modulus, yield strength, thermal conductivity, specific heat, emissivity and softening/melting temperature.

- **Advanced physics** (open by itself once used): a **Kinematic** part is not pushed by gravity, forces, collisions or joints; it moves with the **Velocity (m/s)** and **Spin (°/s)** given here (world axes, or what a behaviour gives it with `SetVelocity`) and pushes what it meets as if infinitely heavy: a lift, a piston, a conveyor table. Fixed parts and walls do not stop it; touching a sleeping part wakes it. **Set the centre of mass by hand** gives the centre of mass in the part's own frame (mm): a hidden battery or a counterweight; the part's shape stays where it is, and a part whose centre of mass leaves its footprint tips over. Ticking it starts from the value the shape gives. **Set the inertia by hand** gives the moments of inertia about the part's axes (g·cm², through the centre of mass): measured values or values from CAD. **Interpolation** is how the part is drawn between the 1 ms physics steps: **Interpolate** (the default) draws it between its last two steps, smooth and at most a step late; **Extrapolate** carries it on along its velocity and spin to the frame's time, never late but possibly a step ahead of a collision; **None** draws the last step as it is. Display only: the physics, the sensors and the scripts read the step's own pose. **Linear damping** and **Angular damping** are the share of speed and spin lost each second (1/s; at 2 the speed falls to about a seventh in one second): a greased slide, motion in a fluid, a brake. **Freeze position X · Y · Z** holds the part along that world axis (Z, for example: it does not fall but can still slide), **Freeze rotation** keeps it from turning about that axis. The constraints also hold against contact and joint forces.

The **Appearance and surface** section, for bodies and imported models:

- **Colour**: click a swatch, type `#RRGGBB` in **Colour code**, or go back to the material's own colour with **Material colour**.
- **Surface**: matte paint, gloss paint/varnish, polished metal, brushed metal, black anodising, oxidised/rusty, wood grain, carbon twill, kraft paper, rubber coating, 3D-print layers. The texture is drawn at real size (0.2 mm print layers, 2×2 twill carbon…). In the GPU renderer every finish has its measured roughness and metalness (brushed metal 0.38 and metallic, gloss paint 0.22, matte paint 0.85), and its texture's pattern bends the light as relief: a print's layer grooves, a brush's scratches, wood's growth rings show in the light. The finish is not only a look: it sets the thermal emissivity (ε). Polished aluminium (ε 0.05) radiates very little heat, black anodising (ε 0.85) cools much faster. The heat network, cooling and the thermal camera use this value. Example: the **Material and surface showcase** template.

![Materials and finishes: wood, carbon, brushed aluminium, rust, kraft, rubber, printed PLA](../../images/en/world-surfaces.png)

![Thermal camera after 180 s: the polished block is still hot, the black anodised one has cooled](../../images/en/world-surfaces-thermal.png)
- **Material editor**: a click on a row of the card (or **Materials** in the inspector with nothing picked) opens the editor at that property. On the left the project's materials and the library, in the middle the curve, on the right the values. The **σ–ε** tab draws the stress–strain model: straight to yield, then linear hardening to the tensile strength at the elongation at break. The yield and tensile points are dragged, or typed on the right. **Import CSV…** reads a measured engineering curve (strain, stress; in the header `%`, `‰` or `µε` and a unit: Pa, kPa, MPa, GPa, N/mm², kgf/mm², psi, ksi, bar; a table in a unit that is not known is not read) and fits it: E from the slope of the first straight part, the yield by the 0.2 % offset, the tensile strength from the highest stress, the break from the last strain. The deviation is written under the curve. The **S-N** tab draws the fatigue curve on log axes. Measured points (cycles, amplitude) are fitted with Basquin's σa = σ'f·(2N)^b, and the fatigue check uses that curve. Without them, the point at 10⁷ cycles is dragged. The **Temperature** tab draws E and the yield against temperature; an imported table (°C, E in GPa, yield in MPa; its header may name K, °F or another unit of stress) takes their place. One whose elongation at break is under 5 % takes a **compressive strength** too; left out, it keeps the ratio of the material it was copied from. The **Weibull modulus** says how much its strength scatters from piece to piece (glass 7, concrete 24): where it is low, a small piece bears more than a large one. A library material is never changed: **Save to the project** adds a copy to the project, and an object finds it at the top of the material list. The rigid bodies, flexible bodies, FEM, heat and fatigue use its values. Contact, friction, wetting and electrical conduction are those of the material it was copied from.
- **Infill (%)** and **Mass (g, 0 = automatic)**.

The **Environment** tab:

- **Gravity**: Earth 9.81, Moon 1.62, Mars 3.71, Jupiter 24.8, zero gravity.
- **Physics step** (in the scene tree's **Environment** section): **Fixed** steps every body with the same substep (the default, results as always). **Adaptive** gives each body the substep its own error estimate allows: after an impact the steps get finer (down to 20 µs), a body in free flight takes longer ones; touching and joined bodies stay at 0.5 ms at most. The **Tolerance** (mm/s) is the speed error a body may gather in a second; smaller makes the steps finer. While running, the performance figures show the last step's finest and coarsest substep and the largest error left. Details: [Mechanics](../physics/02-mechanics.md).
- **Ambient temperature**, floor width / depth, floor friction (μ), surrounding walls.
- **Add obstacle** / **Clear obstacles**.
- Air, wind, turbulence and force fields: see [Physics scripts (SDK)](../../SDK.md).
- **Flow box (CFD):** **+ Flow box** puts a steady flow box in the world: 200 × 40 × 40 mm on the ground where the view looks, with air coming in through x− at 0.02 m/s (Re about 53 in the duct) and leaving through x+. The view draws the box's edges in blue and an arrow into each face that blows in. **Corner 1** and **Corner 2** are two opposite corners of the box (mm). With **Cell (mm)** at 0 the cell is a sixteenth of the narrowest side; the cell's size and the cell counts show under it. **Fluid** is air, water or a custom fluid with its density and viscosity typed. Each of the six faces is a **Wall**, a **Pressure** (Pa) or a **Speed** (into the box, m/s). **+ Solid region** and **+ Porous region** put a box inside the flow box (a porous region's resistance μ/K in Pa·s/m²). With **The world's parts are solid in the flow** on, the world's parts block the flow. The two z faces can be **Periodic** together (a slice of a long body). With **Follow in time (s)** above 0 the flow is followed that long after it has developed: the result gives the frequency of the vortices the solids shed, the Strouhal number, the pressure drop's swing and a chart of the cross speed at the probe. **Solve** works out the flow by the lattice Boltzmann method in the background until it settles, and **Stop** ends it. The result gives each open face's flow (L/s, into the box) and mean pressure, the pressure drop between the open faces, the highest speed, the Reynolds number and the cell. A chart shows the mean pressure and the flow along x. The set-up is kept in the world's file; `world.edit`'s `flow_box` in the API makes and changes it, and `cfd.solve` solves it the same way.

Servos read the pulse command from the circuit; the horn's angle and the current it draws go back to the circuit. DC motors turn at the speed the circuit computes; the load on the shaft reflects back into the motor. Hard impacts and broken joints are written to the **Events** tab. Air drag acts face by face: a part's face that a joined part covers sees no air ([Aerodynamics](../physics/04-aerodynamics.md)).

## Thermal camera

**View → Thermal camera (world)** colours the models by temperature like a real thermal camera (iron palette). With the mouse over a part you see the temperature of that point and the part's nodes (a TT motor's winding, can and gearbox). The heat paths between joined or screwed parts are drawn as orange lines: each goes from the hotter part to the colder, the dot at its end on the colder part, thicker the more heat flows (less than 10 mW is not drawn). With the mouse over a part, the heat going to the parts it is joined to is listed in watts too. The maths: [Heat](../physics/03-heat.md).

The circuit's parts (a resistor, a regulator, a MOSFET, a driver, a stepper) share their temperature with the world's heat:

- A part's ambient is the temperature of the node it sits in: its own body, or the board it is on.
- Of its datasheet thermal resistance it keeps only the share the node does not model in still air; the node models the path to the air, the water and its leads.
- The node, in turn, cools in still air as well as its best part's datasheet says. What its surface falls short of, its leads, its board or its mount carry; a draught, a prop's slipstream or a liquid cools it on top of that.

So a standalone 2 W resistor in still air runs at its datasheet's temperature. In water or a draught it runs cooler (in a 4 m/s draught about 72 % of its rise), and beside a hot neighbour or on a warm board hotter. Even an unpowered resistor takes the heat of the hot block it is screwed to.

A motor given its own thermal resistance (`rth`; an 8520's 40 K/W) also runs in still air as its circuit model does: a quarter of it from the winding to the can, the rest from the can to the air. Its prop's slipstream cools it further. On a thrust stand at full throttle, an 8520 drawing 1.5 A settles with its winding at 100 °C.

## Sensors and displays

Sensors do not produce ready-made values. They measure the world with their datasheet properties: they cast rays, look at the floor or take the body's motion, then add their own noise and errors. All of them are on the **Parts** tab.

A sensor on a design's board measures the world too: it moves with the board, from where its footprint is and facing as it is turned there. A LiDAR, a camera or a line array has only its header on the board, and the drawing does not say where it stands. Put these in the world as parts of their own and wire them to the board.

| Sensor | Measures | How it is computed | Errors and limits |
| --- | --- | --- | --- |
| **HC-SR04 ultrasonic** | Distance to an obstacle | The nearest thing whose echo is heard in its beam (half as strong 19° off the axis): a body, water or cloth, where its surface faces the sensor. A wall leaning more than the beam, a pole or a ball too thin and too far gives no echo; the sensor's own assembly does not count. That of a vehicle run on the Circuit page hears the same way | Echo time from the speed of sound at the air's temperature; 2 cm–4 m, 38 ms out of range; σ 1.5 mm jitter per measurement; 450 µs delay |
| **Line sensor** (TCRT5000, QRE1113, TCRT/QTR arrays) | A line on the floor | IR LED and phototransistor: the floor's diffuse reflectance, mirror-like reflection on glossy tape, sun and lamp light. The phototransistor is a real current source in the circuit and saturates | Signal changes with height (TCRT5000 peaks at 2.5 mm, 0.2–15 mm). Matte black tape reflects ≈ 6 %. A patch of the floor of another material and a terrain's painted layer send back their own light. On a vehicle in Assembly the module stands 4 mm above the floor by itself. The simple **TCRT5000 Line Sensor Module**'s eye is on its component side (+Z): it hangs over the line turned over |
| **LiDAR** (A1 class, LD06 class) | 360° range scan | A ray per sample into the scene; scan rate and sample count from the datasheet | A1: 8000 samples/s, 5.5 Hz, 0.15–12 m, ≈ 1 %. LD06: 4500 samples/s, 10 Hz, 0.02–12 m, ±45 mm. The LD06 streams its points out of its TX pin at 230400 baud in its own packets: a board's UART reads them off the wire (`UartPinTests`: a wall at 1 m reads 899 mm, all 447 packets pass their CRC). The A1 takes RPLIDAR requests on its RX pin at 115200 baud: `A5 20` (SCAN) answers with its descriptor and then sends a 5-byte node for every measurement (2000 a second in the standard scan), `A5 25` stops it; GET_INFO, GET_HEALTH and GET_SAMPLERATE are answered (`UartPinTests`: 2002 nodes in 1 s, 6 turns, the wall at 900 mm). EXPRESS_SCAN (`A5 82 05 mode …`) sends 4000 measurements a second in 84-byte capsules in the Express mode (1) and 8000 a second in 132-byte capsules in the Boost mode (2); GET_LIDAR_CONF (`A5 84`) gives the three modes, their sample times (500/250/125 µs), the 12 m range, their answer types (81/82/84), their names and the typical mode (Boost), as firmware 1.29 has them. The A1 is a triangulation scanner: its laser sits 24 mm off the axis and points 8° behind the turret, so a point's bearing trails the turret's angle by between 2.5° (at 25 cm) and 7.8° (at 8 m) depending on distance. The Express capsule carries that difference for each point; the Boost capsule leaves it to the formula in Slamtec's driver. `RplidarModeTests` reads all three modes with Slamtec's own decoding code from its SDK, ported line by line: the wall's points across ±40° land at x = 899–900 mm with a spread of ≈ 9 mm (the A1's 1 % noise). The A1's angle offset stays within 0.05° of Slamtec's formula. On an ESP32 too: 3744 points in Boost and 1920 in Express in half a second, with no checksum error. Dark surfaces return from shorter. The module works the same on a vehicle and in a circuit of its own: on a vehicle it stands over the middle of the deck and sees the arena as high as it is, on the bench it turns and sends its packets with no return in them |
| **IMU** (MPU-6050, GY-521) | Acceleration and rate | The body's real motion in the physics gives specific force and angular rate | Turn-on bias, slow bias drift, white noise (400 µg/√Hz, 0.005 °/s/√Hz), digital low-pass |
| **GPS** (NEO-6M, NEO-M8N) | Position, velocity | From the environment's geographic position; NMEA output | CEP 2.5 m (M8N: 2.0 m), growing with poor sky view; cold start 27 s, hot 1 s; up to 5 Hz (M8N: 10 Hz); a solution describes 80 ms before (stamped with that epoch) |
| **Compass** | Magnetic heading | The Earth's field and the world's own where it sits (magnets, coils, cables carrying a current), and the body's orientation | Hard-iron offset; 2 mG noise floor per axis; 0.73–4.35 mG/LSB resolution and ±0.88–8.1 G range by gain; sensitivity −0.3 % per °C |
| **Hall sensor** (SS49E) | Magnetic flux density | The same field through its branded flat face (+Y) | Half its supply at no field, 1.4 mV/G at 5 V (ratiometric), saturating past ±1000 G |
| **Barometer** (BMP280, MS5611) | Pressure, altitude | The world's air (its sea-level pressure and altitude) at the sensor's height, by the standard atmosphere (ISA), and the water over it when it is under water; its temperature is the object's it sits on | By their data sheets: a measurement takes 5.5 … 37.5 ms (BMP280) or 0.5 … 8.2 ms (MS5611) and a program that reads before it is over gets the one before; the BMP280's filter, standby times and noise (3.3 Pa at ×1, 1.3 Pa at ×16); I²C and SPI |
| **Temperature** (NTC thermistor, LM35, TMP36) | Temperature | The object it sits on, from the heat network: an NTC screwed to a hot block warms with it, one on a circuit board is as warm as the board. On a bench and on a vehicle: the room, unless the part was given a temperature of its own | LM35 10 mV/°C (0–150 °C), TMP36 500 mV + 10 mV/°C (−40…125 °C); the NTC's bead sheds 2 mW/K to still air and follows 7 s behind it, and glued with epoxy to a 90 °C block it reads 87 °C |
| **LDR** | Illuminance | The light on its face (+Z): the room's, what the surfaces round it reflect, the world's LEDs and lamps (beam angle, shadows, floor bounce) | The CdS cell follows light in 20 ms and dark in 30 ms; dark under a closed box |
| **PIR** (HC-SR501) | Motion | Warm things moving in its view (+Z, 110°, 7 m): temperature difference × apparent size × angular speed | 60 s to settle at power-up, 5 s high (longer while the motion goes on), then 2.5 s blind; things at room temperature and still things are invisible |
| **Sound module** | Sound | The world's sound: motors, steppers, fans, propellers, gears, buzzers (85 dB at 10 cm, 2.3 kHz) and impacts; 6 dB less for each doubling of distance | An electret with no preamplifier, 28 mV/Pa: the output is the sound wave itself, the board's ADC samples it |
| **IR obstacle module** | Obstacle | A ray the way its LEDs point (+X, away from its pins): the surface's reflectance / distance squared | Sees white paper from 15 cm, black rubber from 3.6 cm; LOW while it sees something |
| **Soil moisture probe** | Moisture | The conductivity of the liquid or the soil the last 6 cm of its blade (the +X end) stand in, on a 10 kΩ divider | ≈ 35–45 % of the supply in tap water, ≈ 1 % in sea water, 100 % in oil and air |
| **±200 g accelerometer** (ADXL375) | Launch and impact acceleration | The body's real acceleration (1 g at rest, 0 falling) | 49 mg/LSB, 13 bit; zero offset ±400 mg, ±10 mg/°C of it with the temperature; datasheet noise |
| **Depth** (MS5837) | Water pressure, depth | p = p_atm + ρ·g·h: in open water with its waves, in water poured into a vessel by the column that stands over it | The liquid's density sets the reading. Inside a dry hull the hull's air is measured |
| **Motor with encoder** | Rotation | The motor shaft's angle in the physics | Pulse count from the motor model |
| **Camera** | Image | See below | |

**Soil and sand.** Loose ground (sand, damp sand, gravel, clay, mud, grass) changes as the world runs. A wheel sinks as Bekker's relation gives and leaves its rut; a second pass with the same load sinks no deeper. A body pressing harder than the ground bears (Terzaghi–Vesić) makes it give way: the soil dug comes out ahead of the body as small clumps that collide with everything, so a bucket carries them, a blade pushes them and a tilted bucket pours them. A clump at rest on the ground joins it again, and a heap stands at the soil's angle of repose (dry sand 34°, damp 40°). Water on loose ground soaks in at the soil's hydraulic conductivity; damp sand sinks less, clay turns to mud as it gets wet, and wet soil looks darker. A soil moisture probe with its blade in the soil reads the soil's moisture (at 90° about Y its blade points down). When the run stops the ground is the editor's again; from a script, `terrain.soil` and `terrain.wet`.

**The world's sound.** Every source turns a small share of its own power into sound, at frequencies its mechanism makes. A brushed motor sounds at six times its revolutions, a stepper at its full-step rate, a propeller or fan at its blade-passing rate and a gear pair at its tooth-mesh rate. An impact gives a share of its energy, which grows with the square of its speed, and the struck part rings at its own frequency: metal rings long, plastic briefly. A design board's buzzer or fan is heard from its place on the board, a motor wired to the board from where the board is. What the speakers play, what the microphone module hears and what `sound.at` reads are the same sound. It spreads in free field, with no reflections or echo.

**Glass is clear to light and solid to sound.** Glass, clear acrylic and PET let light through (0.92, 0.92 and 0.89 of it, both faces counted; a part's `transmittance` setting, 0 to 1, gives any part its own). A LiDAR's, an IR or ToF range finder's and a depth camera's beam goes through a pane at an angle and measures what is behind it; a pane hit within 3° of square on sends the beam straight back, as a mirror does, and is measured. That is how scanners see glass, and why a robot drives into a glass door it meets at an angle. A camera sees what is behind the glass, dimmed by its share; an ultrasonic sensor's echo comes off the pane at any angle; daylight comes in through a window. With a 6 mm pane 1 m ahead and a wall at 2 m, an IR range finder reads 0.967 m with the pane square on and 1.920 m with it turned 20°; an ultrasonic sensor reads 0.967 m either way. A part's `reflectance` setting (0 to 1; a mirror about 0.9) makes it a mirror: a beam meeting it at an angle turns as light is turned and goes on, and the range read is the whole path, so a LiDAR sees what the mirror shows as standing behind it; square on, the mirror is measured.

- **I²C displays** (SSD1306 OLED, 16×2 LCD) show what the board writes, live on the 3D model.
- LEDs and lamps light up; overheated parts glow red, failing parts spark. The light the 3D view draws and the light an LDR sees come from one model: the LED's current (on a pulse, by its share of the time) and colour, its flux, its beam (a 5 mm diffused lens 60°, a power LED or strip 120°, a bulb all round).
- The room's illuminance is **Illuminance (lx)** × **Room light**: dim the room light and LDRs and cameras see the dark too.

### How the camera works

A camera (OV7670, OV2640 / ESP32-CAM, 720p USB, Pi camera v2 / IMX219) really images the scene through its own lens. The image goes through the steps the sensor itself would take, in order:

1. **Capture:** the camera draws the scene from its lens position (it looks along the object's +X) at the model's horizontal field of view and the chosen resolution. For example 54.5° for the OV2640 and 62.2° for the IMX219. A frame is taken on time: when a camera's frame is due the simulation waits at that instant and goes on once it is drawn, so what the camera sees (and what the code does with it) does not depend on how fast the computer is. The camera always draws at one quality, whatever the view's 3D quality setting.
2. **Focus:** the lens blurs what lies before and behind the distance it is focused at (thin lens). The blur circle is f²/(N·(s − f))·|d − s|/d: f the focal length (from the sensor's width and the field of view), N the aperture (the part's **aperture**, else the model's, f/2), s the focus distance (the part's **focus**; when it is not set, the hyperfocal distance, as such modules are set at the factory: from half of it to infinity sharp to two of the sensor's pixels). An OV2640's hyperfocal distance is about 0.8 m: a floor 10 cm under it blurs over some fifteen of the sensor's pixels. The distance is measured from the camera's view with 32 × 24 rays. Turning realism off (**noise** = false) turns focus off too.
3. **Exposure:** auto exposure sets the shutter first, then the gain. The darker the scene, the noisier the image.
4. **Noise:** photon shot noise (from how full the pixel well gets) and read noise grow with gain. The values come from the model's pixel size and well capacity.
5. **Motion:** while the camera turns, motion blur builds up over the exposure. The rolling shutter reads rows one after another, so a fast turn skews the image.
6. **Lens and output:** the lens's distortion bends the picture when the part's **k1** and **k2** are set (negative k1: barrel, as a wide-angle lens bows straight lines out; positive: pincushion), vignetting darkens the corners, then the image is quantised. If the driver asked for JPEG, the frame is compressed to JPEG.
7. **Frame rate:** limited by the sensor at that resolution (OV2640: 15 fps at UXGA, 30 at SVGA, 60 at CIF). When an ESP32 drives it, its DVP port's limit applies too.

ESP32 sketches use the camera through the real `esp_camera` interface: `esp_camera_init`, `esp_camera_fb_get`, `sensor->set_framesize`. If the camera is not powered by the board, initialisation returns an error. A headless run and a run on the Circuit page draw the sketch's frames too, in flat colours with shadows: a vehicle's camera sees its arena, a circuit's own an empty horizon. The **Sensors** tab shows each sensor's latest reading and the camera's latest frame.

With **Record sensor data (CSV)** switched on, every reading of every sensor through the run goes into a table. Beside what the sensor measured stands the true value the simulation knows (an IMU's real acceleration and rotation rate, a GPS position's real error, the real reflectance of the floor under a line sensor). The last column is the label: the fault scenario active on the sensor at that moment, or `normal`. When the world stops the tables are written to **Documents\RobotWin\Sensor logs\&lt;world&gt;-&lt;time&gt;**, one CSV per sensor and a README; **Open folder** opens it. Labelled data for sensor fusion and fault detection comes from the same run.

**Temperature reaches the sensors.** The ambient temperature (Environment → Ambient temperature) sets the air's density and its speed of sound: an HC-SR04's echo comes back at 331 m/s at 0 °C and 355 m/s at 40 °C, so a sketch dividing by 58 µs/cm reads 1 m as 104 cm in the cold and 97 cm in the heat. An IMU's zero points and sensitivities move with its chip's temperature, each chip by its own coefficients. The chip warms about 3 °C above what it is mounted on over a few minutes, so a gyro calibrated at power-on drifts in the first minutes and again when the motor driver beside it heats the board. The MPU-6050's TEMP_OUT register and the Sensors card show the chip's temperature, and the CSV log has a `chip_temp_c` column. A compass loses 0.3 % of its sensitivity per °C, and a line sensor's phototransistor follows its own temperature.

With **Compare attitude fusion** switched on, the readings of the world's first IMU (and of a compass, if there is one) go through four attitude estimators at once: gyro integration alone, a complementary filter, Mahony and Madgwick. The IMU card shows each one's tilt error (the angle between the true and the estimated vertical) and heading error, now and as RMS over the run. The filters see the sensor's real noise, bias, temperature drift and fault scenarios; the true attitude comes from the simulation. With the log on as well, `fusion_<IMU>.csv` writes every filter's roll, pitch and yaw and their errors beside the truth. Mahony's integral term also estimates the gyro's bias.

![Ultrasonic sensor and an obstacle](../../images/en/world-sonar.png)

## Controllers, radio and USB

![ESP32 and the PS5-controlled car](../../images/en/world-ps5-car.png)

In **Parts → Wireless and USB**: DualSense (PS5), DualShock 4 and Xbox controllers, **Computer + USB cable**, **Wi-Fi Modem (2.4 GHz)**, **Internet Server**, **BLE Beacon Tag**, **IR Remote (NEC, 21 buttons)**, **TSOP38238 IR Receiver**, **HC-05 / HC-06 Bluetooth Serial Module**.

### HC-05 Bluetooth serial module

The module's VCC wants 3.6–6 V (its regulator makes the logic 3.3 V), GND is shared. The board's TX goes to the module's **RXD**, the module's **TXD** to the board's RX (on the Uno D1 → RXD, D0 ← TXD or SoftwareSerial pins; on the ESP32 Serial2). The module is a discoverable slave under its **Bluetooth name** (HC-05 by default): an ESP32's `BluetoothSerial` finds it by name. While connected every frame arriving on RXD goes over the air to the master, and what the master sends comes out on TXD bit by bit (**Baud rate**, 9600 by default, 8N1); **STATE** is HIGH while connected. It draws about 35 mA while it waits for a link and 8 mA linked (its regulator keeps that whatever VCC is). With VCC below 3.6 V the module is off and the link drops. How true it is: 8 characters an ESP32 sends to a module whose TXD is wired to its RXD come back in 24 ms (the frames at 9600 baud and a connection event each way; `Hc05Tests`).

**AT command mode:** with **EN** (KEY) HIGH at power-up (wired to the board's 3V3, say) the module starts in its AT mode: 38400 baud whatever its setting, not discoverable, answering commands that end with CR LF as its datasheet gives them (a line ended with LF alone gets no answer; the serial monitor needs "Both NL & CR"). `AT`, `AT+NAME=…`/`AT+NAME?`, `AT+UART=9600,0,0`/`AT+UART?`, `AT+ROLE=0|1`, `AT+PSWD=…`, `AT+CMODE=0|1`, `AT+BIND=98d3,31,fd1234`, `AT+ADDR?`, `AT+VERSION?`, `AT+STATE?`, `AT+ORGL`, `AT+RESET`, `AT+INIT`, `AT+INQ`, `AT+LINK=…` and the error codes (`ERROR:(0)` an unknown command, `ERROR:(12)` a baud rate it does not have…). The settings stay in the module's flash: when the world stops they are written into the object's properties and the module starts with them next time. The same settings are in the inspector: **Role** (0 slave, 1 master), **Pairing PIN**, **Frame**, and for a master what it **connects to** (0: the **bound address**, 1: any slave).

**Master role:** an HC-05 with role 1 connects by itself when it powers up: in CMODE 1 to the first slave its inquiry finds (1.28 s), in CMODE 0 to its bound address (a page, 0.16 s); when the link drops it tries again. The slave's PIN must be the master's, or the pairing is refused (the event log says so). An ESP32 as a `BluetoothSerial` master offers the PIN it gave `setPin()`; without one Bluedroid leaves the module's PIN request unanswered and there is no pairing (the sketch waits 32 s in `connect()`). The module has no EIR, so the ESP32 finds it by name only once its 20.48 s inquiry ends and the name is asked for (about 21 s); connecting by address (`connect(address)`) does not wait for that. This is how two boards get a wireless serial link with two HC-05s. How true it is, in `Hc05Tests`: the AT mode's answers, the master's connection times (an inquiry in CMODE 1, a page in CMODE 0) and the refused PIN.


### Internet server

The **Internet Server** is a server on the world's internet, behind the modem. Boards see it in either mode through the modem's network (without a modem, the world's virtual home network); an ESP32's own access point has no way out to the internet.

- **MQTT broker** (1883): MQTT 3.1.1; QoS 0, 1 and 2, retained messages, the `+` and `#` wildcards, the will message. Libraries such as PubSubClient connect, subscribe and publish; what one board publishes another receives.
- **HTTP server** (80): GET gives what was last posted to a path (otherwise the **HTTP answer**), `/time` the world's clock as JSON; POST and PUT keep the body under their path.
- **NTP** (123): the world's clock. `configTime(0, 0, "pool.ntp.org")` and `getLocalTime` work.
- **TLS**: MQTT on 8883, HTTPS on 443, with a self-signed certificate (RSA 2048, the server's name in it). A board connects with `WiFiClientSecure` and `setInsecure()`, or verifies the server: **Copy the certificate (for setCACert)** in the inspector puts the certificate on the clipboard as a `ROOT_CA` array to paste into the sketch and give to `setCACert(ROOT_CA)`; the check passes when the board connects to the server by this name. The server's identity (certificate and key) is saved with the world, so a pasted certificate stays valid in later sessions; a new one is made when the server is renamed. In a real-chip build the firmware's own mbedTLS does the handshake; in the fast mode the encryption is skipped and the same service is reached in plain.
- **DNS:** the modem resolves the server's **name** (`sunucu.robotwin` by default) to its **address** (`10.0.0.1` by default). With **Every name to this server** on, every name goes to this server as it would on the internet: names such as `broker.hivemq.com` and `pool.ntp.org` work unchanged.
- **Latency** is the internet's delay one way (10 ms by default).
- While the world runs the inspector shows the connected MQTT clients, the counts of publishes, retained messages, HTTP and NTP requests, and the server's last log lines; clients connecting and dropping are written to **Events** too. The **RF** panel lists the world's servers with their traffic.

In the **Two boards on the internet** template one ESP32 posts a counter to the server every second and takes its time from NTP, the other reads the counter; it runs in both modes.

### Controller

1. Select the controller. Pair it with the ESP32 with **Pairing mode (PS + Create held)** in the inspector.
2. Use the on-screen controller with **Open the virtual gamepad (mouse / keyboard)** (or **Simulation › Virtual gamepad**) (W/S throttle, A/D steering), or connect a real controller to the PC over USB or Bluetooth. If it does not show, **Rescan gamepads**.
3. The **Distance to ESP32** slider (while running) shows how the signal weakens with distance.
4. **Switch gamepad on** / **Switch gamepad off** and **Forget pairing** are here too.
5. A script or an agent holds the same controller through the API with `gamepad.set` (triggers, sticks and buttons, held until the next call); `analysis.run` with `inputs: "session"` drives the analysed run with the same reports at the same instants.

With an ESP32 selected, **Upload example code: gamepad-controlled car (Bluepad32)** loads a ready car program.

### The PS5-controlled plane

![The PS5-controlled plane at the end of the runway: balsa pod, carbon tail boom, wing with ailerons, tricycle gear](../../images/en/world-ps5-plane.png)

The **PS5 gamepad-controlled aircraft** template is a 1 m trainer standing at the end of an asphalt runway on a model airfield. Nothing is scripted: you fly it, and the physics and the flight controller's firmware decide what happens.

- **Airframe:** hollow balsa pod (closed by a screwed balsa hatch under the wing), Ø8 carbon tail boom, 4° dihedral Clark Y wing (ailerons on the outer halves, driven through torque rods by one SG90 standing in the pod right under the wing), elevator and rudder on pushrods.
- **Power:** 2212 1000KV brushless motor, 8×4.5" prop, 20 A ESC, 3S 850 mAh LiPo. 402 g; the centre of gravity sits at 30 % of the chord from the battery position alone, no nose weight.
- **Gear:** steel wire legs and an aluminium strap. The wheels turn freely on their axles, with the friction of a nylon hub on steel wire.
- **Flight controller:** ESP32 + MPU-6050, reading the DualSense through Bluepad32. The code also runs on a real ESP32 (select the ESP32 and open **Code**).

| Controller | Keyboard (on-screen controller) | Does |
| --- | --- | --- |
| Options (≡), with R2 released | Enter | Arms the motor (light bar green, short rumble) |
| ✕ | Space | Disarms: throttle cut at once (light bar red) |
| R2 | F | Throttle |
| Right stick right / left | L / J | Ailerons (roll) |
| Right stick back / forward | K / I | Elevator (nose up / down) |
| Left stick right / left | D / A | Rudder |
| △ | R | **Stabilised** (self-levelling) / **Manual** mode (light bar green / orange) |
| D-pad up / down | ↑ / ↓ | Pitch trim (0.5°) |

**Flying:** arm with Options, squeeze R2 fully. The plane accelerates down the runway; at about 9–10 m/s pull the right stick back a little and it lifts off. In **Stabilised** mode the stick asks for an angle (up to 45° of bank, 25° of pitch) and the plane levels itself when you let go. As the throttle comes back the nose drops slightly by itself, so with the power off it keeps its speed and glides (about 7 m/s, 6:1) instead of stalling. In **Manual** mode the stick moves the surfaces directly.

**Range and failsafe:** the Bluetooth link between the DualSense and the ESP32 weakens with distance like a real radio link and drops at about 90 m in the open (the **RF** tab shows the RSSI). If the link is lost the flight controller cuts the motor and the plane glides down in a wide circle, nose slightly down, banked 10°. As soon as the controller is back in range, control returns.

**Camera:** in the **Scene + Game** view (G) the game side opens on **Pilot view**: it looks at the plane from where the controller is, as an RC pilot sees it, and zooms with the distance. The **chase camera** follows from behind at a distance set by the plane's size.

![Chase camera: the plane climbing out over the asphalt runway and the grass field](../../images/en/world-ps5-plane-flight.png)

![Take-off: the plane speeds up on the runway and lifts off, the camera following it](../../images/en/world-ps5-plane-flight-run.gif)

### USB

Point the **Computer (USB)** object at a board and press **Plug in USB**. While plugged, the board is powered with 5 V and its serial port is connected to the **Serial monitor** tab. **Unplug USB** disconnects it. Through the API `control.set` does the same with the computer's id: `false` pulls the cable out, `true` plugs it in.

**USB-C rechargeable lithium batteries** (**Parts → Power**): an 18650 cell with a USB-C input, a 2S 18650 pack (7.4 V) and USB-C AA cells with a steady 1.5 V. Real electronics run inside: a protection board (cuts at 2.4 V over-discharge, over-charge and over-current; a flat pack wakes only when a charger is connected) and a constant-current / constant-voltage charger (1 A up to 4.2 V, then the current tapers; it stops when the cell is full). The 2S pack's charger steps the 5 V up and draws 1.7 A from USB. Point the **Computer + USB cable** object at the battery and plug it in: the battery charges; unplugged, charging stops.

**A pack's discharge rate:** the C number on its label times its capacity is the current it gives for as long as it lasts (25C × 2.2 Ah = 55 A). Type it into the battery's **Continuous discharge rate**; at 0 its chemistry's usual rate is taken (lithium-ion 5C, NiMH 2C, alkaline 0.5C). Fault finding judges the pack by it.

**A used battery:** the battery's **Age (days)** and **Cycle count** give what it has been through before the run; it starts with less capacity and more internal resistance. When either is above 0, **Past temperature**, **Past charge** and **Cycle depth** are asked for too. A battery with both at 0 is new.

### Radio environment

Wi-Fi, BLE and Bluetooth signals weaken with distance, obstacles and bodies. The **RF** tab below lists devices, signal strength (RSSI), channel and packets per second. **Fading (log-normal, σ = 4 dB)**, **Waves** and **Link lines** switch the radio visualisation on and off. IR remotes work only in line of sight; their keys are in the inspector's **IR remote buttons (NEC)** section. The maths: [Radio](../physics/06-radio.md).

A moving body shadows the radios where the physics has it and turned as it is (a door knocked flat no longer cuts the ray between them), and the devices move with their parts. A robot driving away loses its signal, and a steel door swinging shut takes 20 dB from the ray through it. The loss comes from the material, named in Turkish or English:

| Material | Loss |
| --- | --- |
| Metal | 20 dB |
| Carbon and concrete | 12 dB |
| Wood and MDF | 4 dB |
| Plastic | 2 dB |
| Water | 20 dB |

## Active and inactive objects

The box left of the object's name in the inspector is the **active** switch (Alt+Shift+A, or **Deactivate / Activate** in the scene tree's right-click menu). An inactive object and everything mounted on it leave the scene, their cables are not drawn and the run behaves as if they were not there: no physics body, not in the circuit, no sensor readings. The file keeps them; the scene tree shows them faded, and they can be selected there and switched back on. It cannot be changed while running; stop first. **Hide** only takes an object out of the view; it stays in the simulation.

## Overlays

**View** → **Overlays…** on the toolbar, or the key left of 1, lists the scene view's overlays: **Hint line**, **Handle**, **Technical highlight**, **Vapour density** (the liquids' clear vapour in the air, each in its own colour, with a legend; mist shows with it off too), **Sensor overlays** (distance sensors' beams, cameras' and lidars' fields of view) and **Grid**. Each switches on and off on its own; **Hide all** gives a clean view. The choices are kept.

**Selection filter:** the funnel button at the bottom of the tool strip on the left sets what a click may pick: **Mechanical** (bodies, models, chassis), **Electronics** (boards, parts), **Sensors**, **Cables**. A click on a filtered-out object picks what lies behind it, so in a crowded robot you can reach a sensor past its cables or chassis. The button stays lit while it filters and your choice is kept; **All** clears it.

**Technical highlight** shows what the selected object is tied to, on it: its cables in the accent colour and a little thicker, each joint as an orange dot (its anchor) with the axis a hinge turns about or a slider runs along (and, dashed, how far it may go when it has limits: a hinge's angle range as an arc round the axis, a slider's travel along it; the arc is measured from where the part was placed and does not turn with it), and its centre of mass as the drawing symbol (a circle with two dark quarters, where the physics puts it). On servos and motors the output shaft's axis shows too; while the world runs an arrowed arc round the shaft shows which way its torque turns, and the label gives its value as "τ … N·m". A small label just above the object gives its name, mass, cables and joints, and its speed while the world runs. The marks are always in sight: never hidden inside the part or behind the handle.

Over the scene view stand **overlay panels**:

- **Tools:** the Q W E R handles; Y and T in one button.
- **Grid and snap:** snap (magnet), the move step and the full window.

Drag a panel by its **≡** handle; while you drag, blue drop zones show along the view's edges and in its corners. Let go on a zone and the panel settles there: a row along the top or bottom edge, a column down either side. In a corner, or off the zones, it keeps its own layout; off the zones it floats. Right-click the handle to pick its layout: **Panel** (with its label), **Horizontal** or **Vertical**; on an edge a panel can only be collapsed or expanded. **Collapse** folds the panel to its icon and a ▾, which opens its content; **Hide** puts it away. The **Panels** part of the overlay menu shows or hides each one. Under **Presets**, save the current arrangement under a name, click a name to go back to it, or delete it with ×; **Default layout** brings the first arrangement back. The arrangement is kept in the settings. A double click on the handle, or right-click ▸ **Move to its own window**, takes a panel out into a small window; a double click again or **Put back** docks it. Panels on the same edge stand side by side. At first the tools stand down the left and the grid along the top, none of them with a title.

## Grid and snap

The button at the end of the grid and snap strip opens the **Grid and axes** window:

- **Handle position** (Pivot / Centre) and **Handle axes** (Local / World): where the handles stand and which axes they take.
- **Snap to grid**: move, rotate and size drags snap to the steps. Off, every drag is free; on, holding Alt frees that drag.
- **Show grid** and **Opacity**: the lines on the floor. Thin lines are drawn at the move step, thick ones every ten steps (with very small steps the lines double so they do not crowd). **Plane**: XY is the floor's grid only; with XZ or YZ an upright, see-through grid through the grid's position is drawn as well.
- **Steps**: **Move** (in the chosen length unit; mm, cm, in, mil can be typed), **Rotate** (degrees; the rotate handle and Ctrl+E turn by it), **Size** (the scale handle; 0 uses the move step). Turn **Same step for X, Y and Z** off and Y and Z take their own move steps; drags and the handle snap to each axis' own step, and the floor lines follow.
- **Grid position**: where the grid's lines start in X and Y (mm); snapping counts from there too. **Turn °** turns the grid about the vertical through that point: its lines, the upright grid plane and the X / Y snapping follow it, so parts line up along a wall or a machine standing at an angle. On a turned grid the axis arrows move a part in whole steps along themselves. **From selected** moves the grid to the selected part's place and turn, **Reset to world** back to the world's origin and 0°.
- **Align selected to grid** moves the selected part, with what is mounted on it, to the nearest grid point in X and Y. **Reset to defaults** goes back to 5 mm, 15°, linked steps and the floor grid at the world's origin.

The settings are saved; every world and assembly opens with them.

## Scene tree

The **Scene** tab shows everything in the world as a tree of what is attached to what (e.g. "mounted on servo horn", "mounted on shaft", "fixed"). While running it shows temperatures above 60 °C and **FAULTY** objects. The **Cables** list is below it. Each row is one line: an icon for what the object is (a box, a cylinder, a sphere, a wheel, a motor or servo, a battery, a lamp, a sensor, a board, a liquid, an empty), its name and a short muted note. Resting the pointer on a row for a moment opens a small preview with its kind, material, size, position and layer. The **Scene** and **Cables** headings show their counts and fold when clicked. The **Hierarchy / By kind** switch at the top also groups the tree by kind: boards, parts, mechanics, liquids, 3D models, empty objects. Right-click: **Focus**, **Hide child objects** / **Show child objects**; double-click focuses the object.

**Empty objects:** a named place with no shape, mass or circuit. Right-click in the scene tree → **Create**: **Empty object** (Ctrl+Alt+N; Ctrl+Shift+N is New world here), **Empty child** (Alt+Shift+N, at the selection's place and mounted on it; an arm's tool point, for instance) and **Empty parent** (Ctrl+Shift+G, in the middle of the selection, with the selection under it). What is under an empty moves and turns with it in the editor; a part mounted on something (a servo horn, a shaft) stays where it is so the mechanics do not change, unless they are all fixed to the same part, in which case the group hangs on that part. A run has no empty objects: what is under one counts as mounted where the empty is mounted, or free when the empty stands free, so the physics is unchanged. **Delete only this** removes an empty and leaves what was under it (ungrouping).

**Reparenting by dragging:** dragging a row in the scene tree onto another row fixes it to that object where it stands (a fixed joint); the row it can go under lights up during the drag. Dropping it on empty room in the tree removes the fixed joint and the part stands free. Parts mounted on a servo horn, a shaft or a hinge are not moved by dragging so their mechanics stay (change those with the Connect tool); a part cannot go under itself or under something that rides on it. Each drop is one undo step.

**Patterns:** **Pattern…** (right-click in the scene tree, the bar beside the selection in an assembly, or at the foot of the inspector) lays copies of the selected parts (with what is mounted on them) in a **Linear** row (count and X · Y · Z step, mm) or a **Circular** ring round an axis (X, Y, Z) and a centre (mm). The count includes the original; 360° is shared equally among the copies, a smaller angle puts the last one at its end. The centre starts at the object the part is mounted on (the middle of a plate). With **Fix the copies where the original is fixed** on, the copies of a part screwed to a plate are screwed to the plate the same way. One undo step; the copies come out selected.

**Searching the scene:** what is typed in the box above the **Scene** tab lists, flat, the objects with it in their name, part, kind or tag. A search starting with `t:` looks only at tags (`t:obstacle`), one starting with `l:` only at layers. Changing tabs clears the search.

**Multiple selection:** Ctrl+click (in the view or the tree) adds an object to the selection or takes it out, Shift+click in the tree selects the rows between (Ctrl+Shift+click adds them), Shift+drag on empty space in the view draws a rectangle and selects every visible object whose middle falls inside it (Ctrl+Shift+drag adds them; a plain drag still turns the camera), Ctrl+A selects everything, Ctrl+I inverts the selection (everything that was not selected). The **selection brush** (C) puts a circle under the pointer: dragged with the left button, every object whose middle it passes over joins the selection, dragged with Ctrl they leave it; scattered parts are picked so without catching what lies between them. [ ] or Shift+wheel sizes it as they size the other brushes, Esc or a right-click puts it away. Right-click in the tree ▸ **Select children** selects the object and everything mounted on it. The last one clicked is the **active** object: the inspector and the handle are its, and the inspector says how many more are selected. A small toolbar sits under the selected part's label: frame, duplicate, fix or free (all the selected), switch off, join to another object, delete; each works as its key does, and it hides while the world runs and while dragging. Moving and turning with the handle apply to all of them (with Center they turn about one centre, with Pivot each about its own pivot; a part mounted on another selected part goes with it, a locked one stays); copy, cut, duplicate and delete take them all.

## Timeline

The **Timeline** tab of the bottom panel puts forces, torques, impulses, speeds and accelerations on the parts at their times. Every object has a lane; every clip in it is a load, saved with the world.

![The timeline: four objects' lanes with force, torque, impulse and speed clips; in the running world the loads that act are arrows and turning arcs in the scene](../../images/en/world-timeline.png)

| Clip | What it does |
| --- | --- |
| **Force** (N), **Torque** (N·m) | Pushes or turns for as long as it lasts |
| **Impulse** (N·s), **Angular impulse** (N·m·s) | Gives the whole of itself however short it is: 2 N·s brings a 1 kg box to 2 m/s |
| **Speed** (m/s), **Turning speed** (rad/s) | Holds the part at that speed for as long as it lasts, with the force that takes. It holds its own direction only: a box pushed along x still falls. 0 stops the part |
| **Speed at once**, **Turning at once** | Given at that moment: a launch, a start already turning |
| **Acceleration** (m/s²) | The same acceleration all through the part, as a field gives it |
| **Wind** (m/s), **Gravity** (m/s²) | Act on the whole world and stand in the **Environment** lane at the top of the timeline. They are added to the world's own wind and gravity: 9.81 m/s² up leaves the world weightless for that time. A sideways gravity given by a function or a record is the same as shaking the floor |
| **Joint load** (N·m, on a slide N) | Turns or pushes the two parts of a hinge or a slide against each other: what it gives one it gives the other the opposite way |
| **Joint speed** (rad/s, m/s), **Joint position** (rad, m) | Keeps the joint at that speed, or takes it along the path it is given; a position is counted from where the joint was made. A motor of the joint's own waits for that time and then goes on. **Limited power** sets the most torque or force it uses |

- **Adding:** drag an icon from the bar onto a lane or onto a body in the 3D view; a click on it adds to the picked object at the cursor's moment. A right-click on a lane's empty room opens the same list. An object dropped on the timeline from the scene tree gets an empty lane.
- **Moving:** drag the clip along its lane. Let go on another lane, or on another body in the 3D view, it goes to that body.
- **Longer, shorter:** pull the clip by its end. The squares at its upper corners are its ease in and out.
- **Value:** double-click the clip and type. Its direction, point of application, waveform, repeats and the most force a held speed may use are in **Properties**.
- **Everything joined to it:** the load acts on every part joined to this one, not on it alone (a whole car thrown).
- **Snapping:** clips snap to the cursor, to each other's ends and to the ruler; not while Alt is held.

| Shortcut (with the timeline in focus) | Function |
| --- | --- |
| Del · Ctrl+C / X / V / D | Delete · copy / cut / paste / duplicate |
| S | Split at the cursor |
| ← / → (Shift: a large step) | Shift the picked clips, or the cursor when none is picked |
| F · Home | Fit everything · back to the start |
| Ctrl+wheel · Shift+wheel · middle button | Zoom · scroll · pan |

### Where a load acts

A force or an impulse acts at the centre of mass. To apply it elsewhere, in **Properties → Applied to**:

- press **Pick on the surface** and click a place on the part in the 3D view. Esc leaves it.
- or turn **At the centre of mass** off and type the point in the part's own axes, in mm.

The point goes with the part; a force away from the centre turns the part as well. When a part breaks, the point stays on the piece it is on.

### A clip that changes over time

With **Value → Function** a force, a torque, a speed, a turning speed or an acceleration follows functions you write. Their curve is drawn under them as you type, and the clip carries it too.

![A clip that follows functions: in Properties the magnitude 5*exp(-t), the direction's X and Y as cos and sin, under them the curves of the three parts and of the magnitude; on the timeline the clips with their own curves](../../images/en/world-load-function.png)

| Box | Meaning |
| --- | --- |
| **Magnitude** | The load's size: `5*sin(2*pi*t)`. A minus turns it round |
| **Direction X, Y, Z** | The direction's three parts, each a number or a function. With `cos(2*pi*t)` in X and `sin(2*pi*t)` in Y the direction goes round once a second |

- With the magnitude left empty, X, Y and Z are the load's own parts (N, m/s …).
- **Variables:** `t` the time since the load started, `T` the load's duration, `time` the run's clock (s); `x`, `y`, `z` where its point is (m); `vx`, `vy`, `vz` how fast that point goes (m/s). `-80*x` is a spring, `-2*vx` a damper.
- **Functions:** `sin`, `cos`, `exp`, `sqrt`, `abs`, `min`, `max`, `if(t < 0.5, 5, 0)`, `pulse(t, start, length)`, `square(t, period)`, `smoothstep`, `noise` and the rest are in the *fx* button beside the box, with ready shapes. Angles are in radians.
- A double-click on the clip takes a function as well as a number.
- The ease in and out and the waveform multiply the function.
- A speed whose X, Y, Z are functions is held in each part you write; in a direction left at 0 the part is free.

**A load read from a file:** to put a measured force, a hammer blow or an earthquake's record on a part as it is, choose **From a file…** in the *fx* button beside the box. The file is a CSV or a text table: its first column the time, the others the values.

```
t (ms),Fx (kN),Fy (N)
0,0,0
0.5,1.2,30
1,0.4,12
```

- Each column becomes a function called by its name: `Fx(t)` is written into the box. It takes part in sums such as `2*Fx(t)` or `Fx(t - 0.1)`, and `Fy(t)` can go into another box.
- The clip lasts as long as the record. Between two samples the value runs straight; outside the record it is 0.
- A unit is read from the heading (`F (kN)`, `F/kN`, `F, kN`, `F_kN`) or from a line under the headings: ms, kN, kgf, N·mm, g, rpm and the like are converted. With none, the numbers are seconds and SI.
- The separator may be a semicolon, a tab, a comma or a space; the decimal sign a point or a comma, and thousands may be parted (`1,234.5`). Lines that begin with `#`, `%` or `//` are comments; the headings may stand in one.
- A line that cannot be read is named by its number.
- A record finer than the physics step still gives the part its whole push (N·s).

### A clip started by an event

A clip can start on something that happens in the world instead of the clock. Pick the clip and choose **Starts** in **Properties**:

| Starts | When |
| --- | --- |
| **On contact** | The chosen part touches another part, the ground or anything; with **Force at least**, once the contact carries that force |
| **On entering a zone**, **On leaving a zone** | The chosen part, or any, comes into a trigger zone or leaves it |
| **When a pin rises past**, **falls below** | A circuit part's pin goes past the voltage typed: a sensor's output, a board's pin |
| **On breaking** | The chosen part breaks |

![A clip that waits for an event, dashed on the timeline, and the contact that starts it in Properties: which part, what it touches, the least force](../../images/en/world-load-event.png)

- **Delay:** the clip's start is counted from the event. A clip that waits stands dashed at the timeline's beginning and goes to its event's moment once it happens.
- **Every time:** off, only the first event starts it. On, it waits for the next one when it is over; parts that touch have to be 10 ms apart before they count as touching anew.
- What holds already when the run starts (the contact of a box lying on the ground) starts it at once.

### Pulling a part of the running world

While the world runs, press on a part with the left button and drag: the point you pressed follows the cursor and the part hangs from it. The force stands at the end of the line between the point and the cursor.

![A box of the running world held near a corner, hanging in the air after the cursor; the pull's force at the end of the line](../../images/en/world-pull.png)

- **Distance:** the part moves at the distance it was taken at; the wheel brings it nearer or takes it away as you drag.
- **Strength:** the pull is at most 12 times the weight of the part and everything joined to it. A machine's link is pulled through its joints, a part against a wall presses on it; a fixed part does not come.
- **Letting go:** the part goes on at the speed it has, so it can be thrown. Esc lets go too.
- **Keeping it:** with **Keep mouse pulls as clips** (the hand) on in the timeline's bar, every pull lands on the timeline as a clip of its force, recorded every hundredth of a second. The world run again gives the same push; changing the clip's value scales all of it.

A clip added or changed while the world runs acts at once. A load that acts shows in the 3D view with its value and is written to the event log as it starts and ends; its work is on the energy ledger's **timed load** line. The same loads are in the [API](../../API.md) as `load.add`, `load.list`, `load.set` and `load.remove` (the mouse's pull: `load.pull` and `load.release`).

## Running

| Button / key | Function |
| --- | --- |
| **Run the world** / **Pause** / **Continue** (F5) | Start, pause, resume |
| **Step 10 ms** | One step |
| **Stop and rewind** (Shift+F5) | Stops and puts everything back to the start |
| Speed | 0.01×, 0.1×, 0.5×, real time, 5× |
| **Fast run** (the run button's arrow) | While boards run their code, the circuit and the mechanics are stepped a tenth as often: the code still runs every cycle and sees each input change at its own cycle, half a millisecond later. Bodies take steps twice as long while nothing they touch or are pushed by changes. A driven car runs up to 1.5 times as fast. Off: accurate |
| **Cables on their own core** (the run button's arrow; on from the start) | The bodies are stepped in a row; the step of the cables simulated as ropes runs beside the circuit's and the boards' next slices, on another core. What the cables pull on the bodies with is given before the next step of the bodies, as before; a plug's contact resistance and a plug pulled out reach the circuit a step later. A run gives the same result each time. A car with 25 wires drives at 0.93 to 0.95 of real time instead of 0.81. |
| **Bodies on their own core** (the run button's arrow; on from the start) | The rigid bodies' step on one core, the step of the cables simulated as ropes on another, and the circuit's and the boards' next millisecond on a third, all three at once. A step that takes only a moment is not given to another core. A motor's load, a servo's angle and the sensors' readings reach the circuit a millisecond later; a run gives the same result each time. It gains in a world with firmware, a circuit and many bodies: a car of 54 parts and 25 cables can reach 1.3 of real time instead of 0.9. Sensors that read the bodies (line, lidar, GPS, IMU, compass, encoder) read each step as it ends. A recording and a ROS connection see each step of the bodies whole; neither slows the run down nor changes it |
| **Task…** (the run button's arrow) | A task file (a reinforcement-learning task, in `robotwin.task`'s format) is followed on the open world: the strip over the view shows the episode, its step, its return, the last episodes (green success, red failure, grey step limit) and the success rate. The agent is the world's own code; at an episode's end the world rewinds and runs again. The strip's × closes the task |

If a board has no firmware, the **Events** tab says "No firmware loaded (the board is idle)".

## Recording and rendering

Real-time running has to keep up with the screen. A **render** recomputes a recording from start to end, independent of the screen, then plays it like a video.

1. Press **● Record** on the toolbar (Ctrl+R). A stopped world starts from the beginning; a running one goes on and the recording starts from that moment. The render then steps from the run's start to that moment unrecorded, with the same inputs (gamepad, serial text, switches).
2. Press **Stop recording** whenever you like. The render window opens and first shows the live run's own recording: the timeline (the boards' pin edges and interrupts, serial lines, events), the circuit and motion channels and the replay, recorded as the world ran, with no render to wait for. Then it starts computing that span with full physics (stress, flow, heat), which takes the recording's place when done. You can also enter the duration yourself with **Simulation → Render…** (Ctrl+F5).

![Render: stress, forces and air flow](../../images/world-render.png)

**What to render?** The catalogue on the left of the render window shows every result as a tile: its icon, a line on what it shows, what it costs (**instant**, **light**, **medium**, **heavy**) and, while it is on, its own settings inside. The ready-made choices on top (**Quick look**, **Structure**, **Heat**, **Electrical and energy**, **All**) tick what they name and clear the rest. The solved analyses (stress, natural frequencies, heating, air flow) are computed with the recording; the reports are read from it in a moment, each in its own tab:

- **Motion trails:** every body's path in the scene, coloured by its speed (parts that move together draw one trail; the trail button below turns them on and off); the **Motion** tab gives the path's length, the top speed and acceleration, the height range and the displacement, and a row plots its speed and acceleration.
- **Joints:** every joint's angle range (in turns past one turn), speed, reaction force and moment, drive torque, power and the work it did.
- **Contacts and impacts:** every body's largest contact force, when, and its impulse, and the impact events. Contacts are summed at every step of the physics: the impulse and the peak force do not depend on the recording's rate. A knock's force is its peak over the hundreds of microseconds it lasts (from the materials, Hertz's contact for a round body), whatever the step is; the stress of the part it strikes is solved with the part's own swing, at the moment it is strained most.
- **Fatigue life:** the damage of every part whose stress is solved, and after how many repeats of the recorded loads, and how long, it breaks (ticking it turns the stress on too). In the scene, **Fatigue damage** in the stress colour's field choice on the right paints every point's damage on a log scale (the most damaged point red, a millionth of it blue); a pin reads the damage there.
- **Vibration spectrum:** the strongest frequencies of every body's acceleration and its amplitude spectrum, up to 1 kHz; with the natural frequencies on, a peak within 10 % of a part's is marked as resonance.
- **Energy balance:** kinetic, potential and mechanical energy over time; what the batteries gave, the drives' work and what turned to heat in the parts.
- **Power and battery:** every circuit part's mean and peak power and energy; a battery's charge and how long it lasts at that draw.

![A quick-look render: the catalogue's tiles, the car's trail in the scene, the bodies' paths and speed in the Motion tab](../../images/en/world-render-reports.png)

![Fatigue damage: the servo arm's parts coloured by each point's damage, a pin reading one point's](../../images/en/world-render-fatigue.png)

**While a render is computed** the view gives way to a loading screen: the photo behind, what is being rendered (the analyses and reports chosen), the stage under way, its bar and the time left. **Log** opens the stages so far with the time each began; **Cancel** stops the render. When a render fails the screen stays with the reason and its log, and a click brings the view back. When the render window opens by itself after a recorded run, a **What to render?** card comes first: a ready-made choice starts the render at once, **With my choices** renders what the catalogue on the left has ticked, **Not now** closes the card; the run's own recording plays behind it.

**Sensors show in the render too:** when the world has cameras, the replay shows each one's picture at that moment in the view's corner (its name, resolution and field of view; up to three cameras), drawn from where the recording had the camera with its own field of view. A LiDAR's scan is in the scene as the points its beams hit (up to 20 scans a second are recorded); faint rays from the head to the points show the scan's plane. A 2D LiDAR scans only the plane at its head's height: anything lower is not seen, the beams pass over it to what stands behind (on the sensor rover the head is at 12.4 cm and the 12 cm red box is not seen). Bearings count clockwise from the front; an A1's laser sits 24 mm off its axis, so a near point's bearing shifts as a real one's does. Each line-sensor channel's spot lies on the floor, lighter or darker by the reflectance it saw. The card at the top left gives every sensor's reading at that moment: the line sensors' reflectance and output, the IMU's acceleration and turn rate, the compass heading, the GPS position, the encoder's count and rpm, the camera's exposure and frame rate. The readings are charts too, in the recording's **Sensors** group; the eye button below turns them all on and off.

**What is computed**

- **Every frame:** every object's position and orientation, servo horn and motor shaft angles, velocities, accelerations, contact and joint forces, every part's current, voltage, power and temperature signals, circuit nodes, serial output.
- **Wires, fuses and the magnetic field:** every cable's, fuse's, lamp's and bare wire's copper temperature, current, the state of its insulation, its melting and its arc; a breaker's bimetal heat, an RCD's residual current; the magnetic force on the cables carrying current and the eddy-current braking and heat of conductors moving near a magnet. In the replay the wires glow, their insulation darkens, they part and arc as they did. With a magnet or a coil the magnetic field is recorded ten times a second: in the replay its field lines and strength map (the magnet button below). The analysis tree's **Results** list the hottest wire, the field's strongest value and the moments a wire melted, an arc struck, a fuse blew and a breaker tripped; a click on a row goes to that moment.
- **Stress:** every part you mark is solved with FEM at the "stress frame rate" (default 15 frames/s) and at its most loaded moments, with its real loads at that instant. Slender parts use beam elements. Besides bodies and models, servos, motors and boards are listed too; the ones something is fastened to (a servo carrying a second servo, say) are marked by default.
- **Fatigue:** in the notes of every part whose stress is solved, each node's stress over the whole recording is counted into cycles by rainflow (ASTM E1049), each cycle's damage taken from the material's S-N line (90 % of the tensile strength at 10³ cycles, the fatigue strength at 10⁷; below it endless life for steel, the line goes on for aluminium and plastics) and summed by Miner's rule. The note gives the worst node's cycle count, its largest amplitude, the run's damage and how many times the run can repeat (as running time too). A cycle's amplitude is half the stress difference between its two ends, with the mean stress that pulls meanwhile added by Goodman's line: a small tremble on a constant load counts as a small one. Each turn of a spinning shaft is a cycle, however far apart the samples are. The materials' fatigue strengths are typical values.
- **Natural frequencies:** with **Natural frequencies** ticked, the lowest six natural frequencies of every part whose stress is solved are found too and written in its notes. The part is held as for its stress: a static part by its lowest face, a free part nowhere; a free part's six rigid-body modes are at zero and left out. They are solved with the consistent mass matrix (the volume integral of ρ NᵀN) by shift-invert subspace iteration. A motor, a propeller or a gear that shakes the part near its lowest frequency makes it resonate. In the render window, **Mode 1–6** in the choice under the scale shows the parts' shape in that mode, coloured by amplitude and swinging as it plays.
- **Air flow (3D, over time):** as it can take most of a render's time, the box starts on only when the world has wind or a part that pushes air (a propeller, a wing), and the line under it says why it is on or off. It is the real air of the world, solved through the whole recording (3D lattice-Boltzmann) in a box fixed to the world in which the parts move exactly as recorded, and round the parts in a second one with cells half as large:
  - every moving part pushes and drags the air with its own surface velocity;
  - the world's wind (with its gusts) blows in at the faces;
  - the ground is a wall;
  - the box is fitted around the parts that really move, with cells small enough for the thinnest moving part.

  Nothing else drives the air: with no wind and nothing moving there is no flow, and the **Log** says so. The air is shown in 3D as **smoke** carried by it: each particle leaves a short streak along its velocity (blue slow, red fast), and still air stays invisible. Each frame also gives the force of the air on the moving parts.
- **Wind-tunnel test (optional):** a measurement with steady air the world does not have. The assembly is held at its recorded pose at a few instants and air of the chosen **speed**, **direction** (0° = +X, 90° = +Y) and **elevation** is blown at it. The result is the force on the assembly, its drag coefficient (Cd) and streamlines. The notes say how far to trust it:
  - y+;
  - whether the force settled;
  - the grid uncertainty from the first instant solved on two grids.

  How far each solver is from theory: [12. Validation](12-validation.md).
- **Heating:** the temperature of every part the circuit heats, from the world's own heat: what each part really loses and holds, a motor's winding and can, conduction where parts touch, radiation, the air or the water. A board of your own design is mapped as well: each component's loss goes in over its own footprint and spreads by the board's copper.

**Playback**

- **Play / pause:** Space. **Frame by frame:** ← →. **Start / end:** Home / End. Speed from ×0.05 to ×2 (slow motion).
- **The flow drawn as a flow:** the **streamlines** icon in the view's bar draws lines through the liquid's and the air's flow at that moment, coloured by speed (blue slow, red fast). In a liquid the seeds are its fastest regions, in the air the fastest points of the flow box. The **section** icon draws a speed map on a plane through the 3D flow; only the fluid is coloured, solids and empty space stay clear. Air the parts leave as it was (still air, or the wind) is clear; the further a point's speed departs from it the more solid its colour, and the section is cut down to where the flow changes: the wake, the jet and the flow round the parts show, the rest of the box stays empty. While it is on, the card at the bottom of the view picks the plane (**Along**: vertical with the flow, **Across**: square to it, **Level**, or **All three**) and its slider or a typed percentage moves it from one side of the flow's box to the other; the choice beside them sets what the section shows: **Speed**, **Pressure** (blue low, red high, what is near zero clear) or **Vorticity** (how much the air turns, |∇×v|: the wake's and the tips' eddies red). When only the 2D flow round a part's section was solved, the results get a **Flow (2D)** tab: the flow's picture by speed or vorticity, the mean Cd and Cl, the Strouhal and Reynolds numbers, y+ at the wall, whether it settled, and Cd and Cl over time. With **Colour: pressure** the pressure the liquid puts on the parts shows as small patches on their surfaces, from 0 to the run's highest.
- **The fields inside the parts:** the section card's choice can also be **Temperature**, **Stress** or **Vapour density** instead of the flow. The plane then runs through the box round the parts that carry that field. **Temperature** shows the field the physics solved inside a part cell by cell and a board's heat map, on their own solid cells. **Stress** is read inside the solved part's tetrahedra, between their corners. **Vapour density** shows the vapour's puffs at their density at that moment. The card also draws the same field's **Iso-surface**: where the field crosses the chosen value, picked as a percentage of the scale, see-through in that value's colour. The colours are on the window's one scale: the mode's when it shows the same field (the thermal camera, the stress), else the field's range over the run, on the scale bar on the right.
- **Mesh edges:** the grid icon in the view's bar shows the meshes the fields are solved on as thin lines: a solved part's finite element mesh in its present (exaggerated) shape, the cells of the heat field inside a part, and the air's lattice cells on its section. So you can tell whether a detail comes from the field or from the mesh's coarseness.
- **Force flow:** the **Force flow** icon (a joint) in the view's bar draws how the load goes through the joints: each working joint is a bar from the body before it to the joint's point and on to the body after it, as thick and as warm as the force the joint carries at that moment against the run's largest, with a ball at the point and an arrow of the force on the body after it. A joint to the ground starts at its point. As the load runs through the parts' insides, the parts go see-through while the icon is on. The legend gives how many joints carry load and the most loaded one with its force and torque.


  ![Force flow: the load through the servo arm's joints, the parts see-through](../../images/en/world-render-force-flow.png)
- **Contacts, radio and workspace:** the **Contacts** icon in the view's bar shows where the bodies touch with their forces (orange dots and arrows) and the hardest impacts between frames as red rings; the physics keeps an impact step by step, so a hit shorter than a frame shows too. The **Radio** icon draws a line between the nodes on one channel, green to red by the packets lost over the last second. The **Workspace** icon draws where each arm's tip can reach within its joints' limits as a cloud coloured by height. The **Power and battery** tab also shows each battery's temperature (start → end, its highest) and the circuit's efficiency (the drives' work over the energy the batteries gave).
- **Hot spots in the thermal camera:** with **Colour: temperature** the eight hottest parts half a degree or more over the room each carry an orange label at their hottest point with its °C; the labels go with the parts as the view turns.
- **Estimated time:** the line under the settings says how long the next render will take: the last render's measured times (recording, stress, air, heat, checks) scaled to the settings now; the recording and the heat with the time, the stress with its solves (frame rate × time × parts). An analysis the last render did not measure is named, not guessed; when the accuracy changed the estimate is said to be rough. Before the first render only the air flow's own estimate is shown.
- **Colour scale:** the stress, temperature and cable-current colours use the same scale editor (under the scale at the view's top right): the range is **Render's highest** (the same over the whole recording, so frames compare), **This frame's highest** (each frame to its own highest) or **Fixed range** (typed in the field's unit, so renders compare on one scale); for stress also **Yield**. **Logarithmic** draws in steps of ten: values ten times smaller take a colour too. Values under the one typed in **Threshold** stay grey (in temperature, the part's own colour), so only what goes over a limit stands out. The scale's labels and the note under it follow the same mapping.
- **What is recorded:** the render records the quantities of every solver in the world: bodies, joints, the circuit, machines and the PLC's inputs, outputs and step, flexible bodies, the liquid's and the vapour's temperature, gas, parachutes; and also the radio nodes' packet counts and rates (**Radio**) and the pull at both ends of each physical cable (**Cables**). What is not recorded (camera images and LiDAR scans, a board's memory) is listed under the **Recording** section, so that a missing curve is not taken for a quiet signal.
- **Pictures and video:** the picture button beside the file buttons exports the view as it is (the colours, the overlays, the pins, the frame's line): **This frame (PNG)** for a report; **Every frame (PNG sequence)**, each frame of the recording as a numbered PNG (for a video editor or ffmpeg); **Animated GIF**, a looping film (20 frames a second, at most 300 frames, at most 960 pixels wide); **Video (MP4)**, an H.264 video (30 frames a second, at most 1920 pixels wide, at most five minutes) made by Windows' own encoder, with nothing to install. The frames step at the chosen playback speed: ×0.1 gives a ten times slower film of a fast moment. The scale's own boxes and the mouse hint stay out of the picture. **Video with close-ups (MP4)** goes in to the recording's breaks and hard blows by itself, slows down there and draws back, starting from the view as you have it. It cannot be picked when the recording has no such moment.
- **Sample (pins):** turn on the sample tool in the view's bar and click a part: a pin goes on that point and its label gives the point's value in every frame. In the stress view the von Mises stress interpolated from the nodes of the surface triangle under it, in the thermal camera the point's temperature, in the other views the speed of that material point. The pin moves with its part and its value changes as the replay plays. A right click removes it; at most 12 pins stay. The pins stay where they are through a new render and a change of slot.
- **The timeline's loads:** each clip's value, and the force and torque a held speed or a joint takes, are in the channel list under **Loads**; their curves are drawn beside the other channels', and a clip put on while it runs comes in from then on. The analysis tree lists each clip under **Loads** with when it acts, and a click draws its curve. The length the render window suggests covers the last clip's end.
- **Result slots:** every render of this world (and the live run's recording, and a saved one opened) is kept in a slot of its own; from the second result on, a slot picker shows above the Render button. The chosen slot replays from the same moment, and **Charts** draws the other slots' same channels dashed over it (two settings, two accuracies or two versions of a part on one axis). Six slots are kept; a new one takes the oldest's place. Dragging turns the view and places no pin.
- **Colour:** stress (von Mises, deformed shape exaggerated), velocity arrows, temperature, electrical or pressure. **Pressure** colours pneumatic and hydraulic cylinders by their higher chamber, a compressor by its tank, a hydraulic unit by its line and a gas vessel by its inside; each part reads against its own highest in the render (6 bar of air and 160 bar of oil do not fit one scale), and the legend writes the four highest in bar. The **colour bar** on the view's top right shows the scale with its range (stress, temperature, cable current). For stress the **Scale** is picked under it: the render's maximum, each material's yield strength (the bar then reads as a fraction of yield) or a **fixed range** (the low and high ends typed in; values outside it keep the end colours, so two renders compare on the same scale). **Unit** writes the stress in MPa, kPa or Pa; on automatic the prefix follows the value.
- **Forces:** contact forces as orange arrows, joint forces as cyan arrows. **Air:** the smoke at that instant (in the wind tunnel: streamlines and the aerodynamic force, purple arrow). **Vapour density:** the recorded vapour's clear part too, in its liquid's colour (its mist is always drawn); the densest vapour and mist are in the timeline's **Liquids** group with the liquid's mass and what evaporated, boiled and condensed.
- **Cables** are drawn in the render as the simulated ropes themselves: they sag, tighten, and a pulled plug comes out of its pin. The render scene is for watching only; its parts and cables cannot be moved.
- **Machines are replayed too:** a robot arm by its recorded axis angles, a gripper's fingers and a vacuum cup by their travel, cylinder rods by their position, the belt by its travel, lamps, light curtains and the PLC by their state; a light curtain's beams and a photoelectric sensor's light end where they were cut; the cartons a feeder brings in appear where in the recording they came and are gone once taken away.
- While you type in the channel search, Space and the arrow keys go to the text; the playback shortcuts work outside the box.
- **Timeline:** the whole record on one time axis, in groups that fold: events (failures, warnings, impacts, information), then for each programmable board what it wrote to its serial port, its interrupts (a bar from each handler's entry to its RETI: `TIMER0_OVF`, `USART_UDRE` …) and the pins that moved, edge by edge (on ATmega328P boards from the chip's own logic analyzer; on ESP32 boards the `GPIOn` pads the firmware drives, in either mode), then the machines (cylinders' position, speed, chamber pressures, force and air used or flow; a compressor's and a hydraulic unit's pressure, pump and relief flow, motor power, oil temperature; grippers, conveyors, light curtains, photoelectric sensors, limit switches, the PLC's step and scan time, arm axes, pressure vessels and wings), circuit signals and node voltages, joint angles, the bodies' speed and the scene's contacts. Each group first shows the lanes that tell the story (at most 8; quantities that never changed stay hidden), and **+N** in its header opens the rest. The playback's moment is the vertical line; a click moves the playback there, and dragging with the left button held moves it back and forth with the pointer. The wheel scrolls the lanes, Ctrl+wheel zooms, Shift+wheel or a middle-button drag moves along time, a double-click shows the whole run; the value of the lane under the pointer at that moment is shown at the top. Channels that are only ever 0 or 1 (PLC coils and inputs, a pin's state, a blown fuse) are drawn as logic traces too. Pin traces and interrupts are saved in the `.rwanalysis` file too. On ESP32 boards in the hardware-compatible mode the interrupts are drawn too: a bar from each handler's entry to its return, named by the source the interrupt matrix routes to it (`CCOMPARE0` the RTOS tick, `TG0_T0`, `GPIO`, `UART0` …; the APP core's end in `(APP)`). The fast mode runs no chip core, so it draws none.
- **Graphs:** every recorded channel. Clicking or dragging on a graph jumps to that second. **Shift+click** puts cursor A, the next Shift+click cursor B; the box in the corner gives each channel's value at both, Δt, Δy and 1/Δt (a right click removes the cursors). **Ctrl+wheel** zooms about the pointer, **Ctrl+drag** zooms to the range dragged, the middle button pans, a double click shows all again; the y axis fits what is shown, and the plain wheel still scrolls the page. The events show as ticks along the top (failures red, warnings amber, impacts violet). **Frequency (FFT)** draws the selected channels' amplitude spectra. With two channels in different units the second gets its own axis on the right.
- **Parts · stress**: each part's worst moment and safety factor. Clicking a row goes to that moment.
- The **Heat** tab shows a heated part from above as a thermal map: rainbow, thermal camera or grey colours with a °C scale beside them; the hottest and coldest points and every heat source (a board's components) labelled with their temperatures, the position and temperature under the pointer on top. Drag a line across the map and the temperature along it is plotted in the second chart on the right; the first line runs through the hottest point. A box dragged with **Shift** is a region box: the lowest, highest and mean temperature inside it are written above it. The **Film** button saves the map warming and cooling over the recording, on a fixed scale, as a GIF or an MP4. The chart above shows the part's highest and mean temperature over time.
- **Log** tab; results are saved as `.rwanalysis` or CSV.
- **Study document:** a saved render (`.rwanalysis`) is a document of the project. It keeps its result, its settings and the world it was made on. The first **Save** offers the project's folder, beside its world; later saves write back to its own file. It sits under **Studies** in the project explorer. A click opens its world first, then the render window with the study in it. **Run again** on the right-click menu runs the study again on its world as it now is, with the same settings, and writes it back to its file. **Run every study in turn** runs each study of the project one after another (a render queue). The runs go on in the background, and the status bar says which one is running. The report button below writes the render as one HTML page and opens it: the energy, speed, stress and power charts, the reports' tables and the events; the page loads nothing from outside, opens offline and prints.

**Live inputs are recorded too.** While recording, every input you give is kept with the simulation time it took effect at: controller reports (sticks, triggers, buttons, motion; only when they change), switching a controller on or off, pairing, text sent from the serial monitor, plugging a USB cable in or out, IR key presses, conveyor start / stop, light-curtain tests and launch switches. The render applies them again at the same instants; the **Log** tab says how many were replayed. Dragging objects with the mouse is not recorded yet.

**Accuracy** sets the render's step. On **Automatic** (the default) the world is run at a coarse step, then at a finer one, and the two are compared: it stops once every object's path differs by less than 1 % of its way (for one that goes little, 1 % of its size, 0.5 mm at most) and every part's hardest load, and how far and how hard each flexible body bends at most, by less than 5 %. With each step the pieces of the flexible bodies and the cells of the air over a steaming liquid are cut finer too; a body whose number of pieces you gave is left as it is. Stress, air and heat are solved once, at the step it stopped at; the mesh of a part that works hard is made finer too, where it works hardest, until its largest stress changes by less than 5 %. That step and what is left are written under the result; a difference that does not shrink with the step (parts toppling over one another, say) is marked "does not settle with the step". You can also choose the step yourself: **Fast**, **Standard**, **Precise** or **Reference**. With the same inputs, a chaotic motion (a stalling plane, say) can still drift slightly away from the live run over time.

## Comparing with the bench

The best way to see how close the simulation is to reality is to run the same setup on the bench and measure it. In the render window's **Charts** tab open a measurement log with **Import bench measurement (CSV)…**, pick the simulation channel to compare on the left (e.g. the servo's current) and press **Compare with selected channel**. The first column is the time, in the unit its heading names (`t_ms`, `Time (µs)`, `millis()`; seconds when it names none). Commas, semicolons, tabs or spaces may part the columns, the decimals may have a point or a comma, and the line of units an oscilloscope writes under its headings is read too. Lines cut short are left out.

RobotWin aligns the two signals in time, draws the measurement in orange and reports:

- **gecikme** (delay): how far the log is shifted relative to the simulation;
- **measured ≈ k × sim + c**: the real part's proportional difference from the model (e.g. a clone servo at 1.30×);
- RMSE, the largest difference and when;
- **uyum** (agreement): the share of time the difference stays within 10 % of the measured range;
- **first divergence**: the first moment the two signals part for longer than 50 ms (e.g. when the real arm caught on something).

Log format: the first line is a header, the first column time. If the header has `ms` or `us` that unit is used, otherwise seconds. Separators may be commas, semicolons or tabs; decimal commas work too. Columns with `mA` / `mV` in their header are converted automatically when compared with A / V channels.

An example logging sketch (Arduino + INA219, in series with the servo's supply):

```cpp
#include <Wire.h>
#include <Adafruit_INA219.h>
#include <Servo.h>
Adafruit_INA219 ina;
Servo s;
void setup() {
  Serial.begin(115200);
  ina.begin();
  s.attach(9);
  Serial.println("t_ms,current_mA");
}
void loop() {
  unsigned long t = millis();
  s.write((t / 1000) % 2 ? 135 : 45);   // the same motion as the simulation's command
  Serial.print(t); Serial.print(','); Serial.println(ina.getCurrent_mA());
  delay(5);                             // 200 Hz
}
```

Save the serial monitor output as `.csv` and import it. Load the same sketch into the board in the simulation and render.

## Mouse and keyboard

| Mouse | Function |
| --- | --- |
| Drag an object with the left button | Move (with everything attached); while the world runs, [take hold and pull](#pulling-a-part-of-the-running-world) |
| Shift + drag | Change height |
| Alt + drag | Ignore the 5 mm grid |
| Drag on empty space with the left button | Orbit |
| Drag with the right button | Pan |
| Wheel | Zoom |
| Double-click an object / empty space | Focus / top view |

| Key | Function |
| --- | --- |
| K | Draw cable |
| B | Connect |
| H | Mate: place two parts by a face, an edge, an axis or a point. Enter adds it, Tab goes to the next thing under the pointer, Backspace lets the last pick go, Esc all of them |
| W / E / R / Y / T / Q | Move / rotate / scale / all-in-one / rect handles / no handles |
| Ctrl+C / Ctrl+X / Ctrl+V | Copy / cut / paste (with what is mounted) |
| Ctrl+Shift+V | Paste mounted on the selected part |
| F2 | Rename |
| Ctrl+Alt+F | Move to view |
| Ctrl+Shift+F | Align with view: the selected part takes the camera's place and direction (its front, +X, where the camera looks) |
| Ctrl+E / Ctrl+Shift+E | Rotate 15° / the other way |
| Ctrl+D | Duplicate |
| Del | Delete |
| Ctrl+Z / Ctrl+Y | Undo / redo |
| Shift+F | Camera follows the selected object |
| F | Fit the selection / everything |
| Esc | Cancel, back to the select tool |

Objects can only be moved while the simulation is stopped. You can also type position and angle into the inspector's **Position and orientation** fields.

### The scene tree's menu

A right click on a row of the **Scene** tab: **Cut**, **Copy**, **Paste**, **Paste mounted on this**, **Rename** (F2, the name turns into a box in the row), **Duplicate**, **Delete**, **Delete only this**, **Focus**, **Move to view**, **Align with view**, **Align view to selected** (the camera looks out of the part along its +X: what a camera part will see), **Find references in the scene** and **Create ▸** (empty objects, body shapes, every ready part of the library by its category under **Part ▸**, the LEDs and lamps that light up on current under **Light ▸** and the buzzers and speakers under **Audio ▸**, and the board, part, mechanical and environment tabs). Copying, duplicating and deleting take everything mounted on the part, with the joints, cables and mates among them; a copied arm pastes whole into another world too. A right click on empty room opens paste and create.

**Set as default parent**: from then on every object added, pasted or duplicated is mounted on that object where it stands; with a robot's chassis chosen, sensors and boards are attached to it straight away. An assembly that comes in together is mounted by its base, its parts staying on it. The default parent shows bold in the tree; the same menu clears it, and it is saved with the world.

### Move, rotate and scale handles

The handles on the selected part work; pick them on the tool strip or with W, E, R, Y, T (Y and T share a button), and Q puts them away. They are the same in Assembly and World.

- **Move (W):** an arrow moves along its axis, the coloured squares in the plane of two axes (the square sits in the quarter facing the camera), the middle square in the screen plane.
- **Rotate (E):** the red, green and blue rings turn about X, Y and Z (the half of a ring facing the camera shows); the outer white ring turns about the view axis and the inside of the rings turns freely. While dragging, the angle turned shows as a yellow slice and its value under the view.
- **Scale (R):** the cubes at the ends of the axes size along that axis, the middle cube along all three (bodies and terrain objects; ready-made parts take their size from their model).
- **All in one (Y):** the three together.
- **Rect (T):** A rectangle is drawn across the part's shape box on its face most turned to the camera, with a blue dot on each corner and the pivot ring in the middle. Dragging an edge or a corner resizes the part along that face's axes while the opposite edge stays put; on a corner **Shift** keeps the proportions. Dragging inside moves the part in that plane. Dragging just outside a corner turns it about the face's normal, about its middle. The size step, the grid and the turn step apply, **Alt** frees them. Bodies and terrain objects can be resized.
- **Vertex snapping (V):** hold V while dragging a part freely or by the move handle's middle: the part's corner nearest the cursor is held, and when the cursor comes near another part's corner the two corners meet exactly (a part's corners are those of its shape's box in its own axes), so boxes, boards and parts line up edge to edge. With no corner near, the held corner rides on the surface under the cursor (vertex to surface). While V is held the handles stand on the selected part's corner nearest the cursor (pivot to vertex): the move handle carries that corner, the rotate and scale handles turn and size about it; let V go and the handles are back on the part's own pivot.
- **Surface snapping (Ctrl+Shift):** hold Ctrl+Shift while dragging a part freely or by the move handle's middle: the part's base lands on the surface under the cursor (another part's, the terrain's or the floor's), leaving the part itself and what is mounted on it out.
- **Turn towards a surface (Ctrl+Shift+click, with the rotate handle):** with the rotate handle on (E), Ctrl+Shift+click any surface: the selected part turns so its own +X, the way a camera or a distance sensor looks, points at that spot, without rolling over; what is mounted on it turns along.
- **Pivot / Centre** (in the **Grid and axes** window): the handles sit on the part's pivot or in the middle of its shape. **Local / World:** their axes are the part's own or the world's (scale is always local).

**Terrain mode.** The view's tools rail starts with two modes: **Object** (select, move, rotate …) and **Terrain**. In Terrain its tools are the ground's: raise, lower, smooth, flatten, set height, noise, erode, terrace, pinch, smudge, ramp, stamp, paint and road (keys 1–0, U, I, O and Y). The wide panel on the right is then the chosen tool's: its brush (size, strength, hardness; dragged or typed; its shape a circle, a square, a rock or a blotch, turned with Q / E), what the tool takes (a target height, a stamp, the surface layer by its texture), the history and the ground's size. Picking an object goes back to Object mode. Terrain objects such as stones, trees and cones are in the palette's Environment tab.

**Lights.** The Environment tab's **Lights** put a point, spot, directional or area light in as an object of its own; Add component → **Light** fits one to any part. A light's card has its kind, its luminous flux (lm; a directional light's illuminance in lx), its colour temperature (K), its reach and a spot's cone angle and full-strength core; it shines along its object's −Z and is aimed with the rotate tool. A selected light shows its reach (three circles for a point light), a spot's cone (ending where it meets the ground) and its direction as lines; dragging their small squares sets the reach, the cone angle and the core, and letting go makes one undoable edit. Light sensors receive scene lights as the view draws them.

**The sun and the exposure.** Picking the **Sun** row in the scene tree's Environment section puts an orange square where the sun stands; dragging it moves the sun round the sky (elevation and direction), and both the view and the sensors take it from there. Its card has the sun's own illuminance (**Sun (lx)**: 100 000 a clear noon, 20 000 overcast, 0 indoors), the room's light and the **Exposure**. With the exposure off each light shows on its own scale (a lamp full white at 60 lx, the sun at 50 000 lx); switched to **Manual**, every light (the room, the sun, scene lights, LEDs) is drawn through one camera's exposure: at EV100 full white is 1.2·π·2^EV lx (EV 7 ≈ 480 lx an office, EV 15 ≈ 124 000 lx the sun). The exposure changes the picture only, not the physics.

Moving snaps to the grid and rotating to 15° steps; with **Alt** held it is free. Everything mounted on the part (a servo horn, a sensor, cables) comes with it, and the hinges between them keep their place and axis.

## Saving

**Save** (Ctrl+S) stores the world as a `.rwworld` file. The boards inside are saved with their full projects (circuit, PCB, code); open the file on another PC and everything is ready.

---

[← Previous: 6. Assembly](06-assembly.md) · [Contents](README.md) · [Next: 8. Instruments →](08-instruments.md)
