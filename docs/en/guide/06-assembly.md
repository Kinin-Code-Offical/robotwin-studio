# 6. Assembly

**Assembly** is where all of a robot's parts come together:
- your projects' boards and parts arrive as real 3D parts,
- they are joined with the bodies, brackets and wheels you modelled on the [Part](05-model.md) page.

The Assembly is part of its project:
- it is saved inside the project file,
- **Ctrl+S** saves it with the project,
- each time it is opened it takes the project's circuit, PCB and code changes.

Everything runs on the same real physics as the [World](07-world.md) page. While an Assembly is open, the page shows an orange **ASSEMBLY** badge on the left, and the run button reads **Run the assembly**.

![Assembly: the obstacle-avoiding robot on its chassis](../../images/en/montaj-rover.png)

## Setting the Assembly up

The first time you open **Assembly** in a project it asks what goes in. Nothing is guessed silently.

![The Set up assembly window](../../images/en/montaj-dialog.png)

- **Projects**: this project and the other open projects are listed. Pick a form for each:
  - **With PCB**: the parts placed on the board on the PCB page arrive as one board, soldered. Parts off the board (motors, batteries, servos) arrive separately and are cabled to it.
  - **Without PCB**: every part arrives separately and is cabled pin to pin, like a prototype on jumper wires.
  - **Automatic**: with its PCB when parts are placed on it, without otherwise.
- **Add project from file (.rwproj)…**: another `.rwproj` joins the same Assembly, set up beside what is there. This is how several projects' circuits come together in one Assembly.
- **Part page**: should the parts you modelled come too? Each one becomes a body of its own.

Vehicle examples (**Vehicle: Obstacle Avoider (Arduino)**, **Vehicle: Line Follower**) do not ask: the example is the vehicle.

## What goes where

| In the project | In the Assembly |
| --- | --- |
| Parts placed on the PCB (with PCB) | On the board; the board is one object with its circuit and code inside |
| Other parts (motors, servos, batteries, sensors, Arduino/ESP32 modules …) | Each its own real 3D part |
| Nets | Cables; jumpers in 5 cm steps, long enough for the way round the parts; the wires of a brushed motor are soldered to its tabs, cut to their way and tied along it. The board's pins appear as `RefDes.Pin` (e.g. `J2.1`) |
| The vehicle's mechanics (a rover of two or four motors) | A chassis plate, wheels on the motor shafts; with two motors a ball caster, with four a second axle. The board, battery and modules stand on the deck without touching; the sensors are where the mechanics put them, a LiDAR on a post over the middle of the deck, a camera on one at its front; the robot stands at its arena's start |

![Assembly: the line follower on its oval track](../../images/en/montaj-line.png)

On a rover the right motor is mounted mirrored and its leads are swapped, as on real kits, so "forward" in the code drives forward.

A sensor, a board, a battery or a motor added to the vehicle's circuit later takes a free place on it by itself: sensors side by side at the front, boards on the deck, a motor on the wheel that has none.

Each project joining the Assembly is set up beside what is there, on the floor. Nothing starts inside anything else (the physics would throw such bodies apart).

## The Assembly follows its project

Each time you open the Assembly (or press **Update from project** on the right), the project's changes come in:

- A part added to the circuit is added and cabled. On a vehicle it is fixed to the chassis in a free place; in any other Assembly it is put beside it. A part removed is removed.
- A motor put in for a wheel motor takes its place and its wheel.
- A changed part (type, values) and its code are updated where they stand. The board takes the latest PCB and code.
- The cables follow the nets.

What you did is kept:
- where you put things,
- the joints you made,
- the cables you laid yourself.

The assembly follows parts by their identity, not their names: renaming a part in the circuit (R1 → R7) leaves it where it is in the assembly; only its name changes.

The status bar says what changed.

A board's code in the Assembly is its project's code. The **Code** page does not list these boards as separate boards: you write the code in the project. Selecting a board in the Assembly and choosing **Schematic**, **PCB** or **Code** opens the project itself, not a copy.

## The Assembly's projects

With nothing selected, the inspector has a **Projects in the assembly** section:

- Each project's form can be changed (With PCB / Without PCB / Automatic). The Assembly switches at once.
- **+ Add project** adds another project.
- **Remove from assembly** removes the project's board, parts and cables.

## Robot document

A robot can be a document of its own: a file holding its own Assembly. In the project explorer **New robot** on the **+** menu opens an empty robot document; on a circuit, **Save the Assembly as a robot document** makes the project's Assembly one (the project keeps its own too). A robot document may take boards and parts from several projects; each stays linked to its own. It sits under **Robots** in the explorer and opens as an Assembly. **Place in the open world as a robot** on its right-click menu places it in the world as a robot linked to the document: when the document changes the world shows it as out of date and updates it where it stands (as a project's robot).

## Parts from the Part page

On the Part page, **Send to assembly** sends each part as a body of its own:

- The parts arrive arranged as modelled (a chassis and its wheels in place), set up beside what is in the Assembly, on the floor.
- Sending a changed part again updates its shape, mass and material where it stands. Even when the part grew on one side, its own origin, and with it its screw holes and joints, stays put.
- The parts are live-linked to their model: saving the model on the Part page updates its parts in the open Assemblies and worlds by itself (one undo step each). An Assembly or a world opened after its parts' model changed says so (**Part whose model changed**); **Update** brings them up to date where they stand, with their joints and cables.
- A part you deleted on the Part page but still in the Assembly is offered for removal.
- Two separate parts inside each other (a tyre and its hub) get a warning. If they are one part, parent one to the other with **Ctrl+P** on the Part page; if they are separate, join them in the Assembly with **Attach**.

## Joining and trying it

1. **Attach** (B): select a part and click where it goes. That can be another part, a servo horn or a motor shaft. The right-click menu has moving joints such as hinges. To seat it exactly, **Mate** (H): pick a face, a hole, a shaft, an edge or a corner on each of two parts ([more](07-world.md#mates-placing-parts-by-a-face-an-edge-or-an-axis)).
2. Lay your own cables with **Wire** (K).
3. **Run the assembly** (F5): the boards' code, the circuit and the mechanics run together. Motors turn at the speed the circuit computes, sensors measure the world, and load and collisions feed back into the circuit.
4. **Test environment**: pick a workshop, an empty floor, an oval or figure-eight line track, or an obstacle or ramp field from the list on the right. The robot moves with its Assembly to the environment's start.

Several robots or a custom test area go in separate worlds on the [World](07-world.md) page.

## Interference detection

The check button's group on the toolbar (hold it or right-click it) has **Interference detection**, clearance, hole alignment and **Mass and centre of mass**. **Interference detection** (in the command palette: "detect interference") lists the pairs of parts taking up the same space with their common volume (mm³). Parts are compared by their own surfaces where they stand: a hole is open (a shaft in its hole does not interfere) and so is a hollow box. Gears in mesh and press-fitted parts count as joined; liquids and trigger zones are no solids. Options:

- **Count touching faces as interference:** parts that only touch are listed too.
- **Check parts joined by a joint too:** parts overlapping on purpose, as a servo horn and its servo or a wheel and its motor, count too (skipped by default).
- **Only the selected part:** the selected part's interferences with the others.

Picking a row selects its first part, and the status bar gives the overlap's volume and middle. The scene stays usable while the window is open; **Calculate** checks again.

## Clearance verification

The **Clearance verification** button (in the command palette, "verify clearance") lists, the pairs of parts closer to each other than the **Minimum clearance** (mm), with their smallest distance: a cable's bend allowance, a fan's breathing room, a tolerance. The distance is measured exactly between the parts' own surfaces: a Ø3 shaft centred in a Ø3.2 hole has a clearance of 0.1 mm. Picking a row draws a line across the gap between its two ends in the scene. Interfering pairs are listed as "interfering" (this can be turned off); the joined-parts and selected-part options work as in interference detection.

The **Hole alignment** button (in the command palette, "hole alignment") lists, holes in two parts that run on into each other but whose axes are slightly off: where a bolt would not go through. Holes are found from the parts' own shapes (round walls facing inward; a pin or a shaft facing outward is not a hole). Holes whose axes are further apart than the **Maximum deviation** (mm) count as separate holes, and holes exactly in line are not listed; holes with a washer's gap between them (up to 1 mm) still count as running on into each other. Picking a row draws a line between the two axes where the holes meet. The row also gives both holes' diameters.

## Tolerance chain

Shows how much the gap between two faces varies when the parts are made within their tolerances. With the **Measure** tool click two parallel faces of two parts and press **Tolerance chain** on the measurement's card; or choose **Tolerance chain** in the check button's group and click the two faces. The dimensions between them are found through the [mates](07-world.md#mates-placing-parts-by-a-face-an-edge-or-an-axis): each part's length between its two mates, the mates' distances and a shaft's play in its hole.

- **General tolerance:** ISO 2768-1's fine, medium, coarse and very coarse class; its ± follows the dimension's size.
- The **Tolerance** column: a dimension's own tolerance, as a class (`f`, `m`, `c`, `v`), an ISO 286 class (`H7`, `g6`) or deviations (`±0.1`, `+0.1/-0.05`); emptied, it has the general one again.
- **Lower limit** and **Upper limit:** the limits the gap must keep. **Outside** is the share of the assemblies made that fall out of them.
- **Temperature:** when given, every part grows by its material from 20 °C to it.
- **Share:** the dimension's part in the gap's spread; tightening the largest helps most.

The bar draws the worst case (every dimension at its limit) and the ±3σ range (99.7 % of the assemblies) to scale; what passes a limit is red. The dimension you point at is shown on the parts. The chain is saved with the assembly, stands in the scene tree under **Tolerance chains**, and is worked out again when a part's size or place changes. The export button writes it as a PDF or a CSV.

## Exploded view

The **Exploded view** button moves the parts apart step by step (assembly order, servicing, documents); it is display only and the parts stay where they are.

- **New step:** select a part in the scene, give a direction (±X, ±Y, ±Z, or outward from the middle) and a distance, then **Add step**. What is joined onto the part goes with it; its own steps add on top.
- **Auto explode:** the biggest free part stays. Every part joined onto another moves one **Spacing** away from it, so a chain (servo, arm, second servo…) opens up level by level; free parts spread along the axis in order, or outward from the middle. The deepest part comes off first.
- In the **Steps** list, **Up**/**Down** change the order and a step can be deleted. The steps are saved with the world and can be undone.
- The **View** slider goes from assembled to exploded step by step; **Play** and **Collapse** animate it. Cables are drawn slack between moved ends. When the window closes the assembly goes back together.

## Recording and fault experiments

The Assembly is a world, so all world tools work here too:
- **Record** records the run for replay in the render window.
- You can try faults such as a shorted battery or a stalled motor.
- **View → Thermal camera (world)** and **View → Collision shapes (world)** show what is inside.

---

[← Previous: 5. Part](05-model.md) · [Contents](README.md) · [Next: 7. World →](07-world.md)
