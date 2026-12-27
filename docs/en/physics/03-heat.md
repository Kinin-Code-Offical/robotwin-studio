# Heat

Every part is one or more thermal nodes. Electrical losses, friction and hot gas heat the nodes; heat flows by conduction to the parts they are screwed to and by convection and radiation to the air. The temperature feeds back into the circuit and the mechanics.

## Node equation

```math
C_i\,\frac{dT_i}{dt} = P_i \;-\; \sum_j G_{ij}\,(T_i - T_j) \;-\; h_c A_i\,(T_i - T_\infty) \;-\; \varepsilon\,\sigma A_i\,\left(T_i^4 - T_\infty^4\right)
```

| Symbol | Meaning |
| --- | --- |
| $`C_i = m_i\,c_p`$ | Heat capacity (J/K): mass × the material's specific heat |
| $`P_i`$ | Power heating the node (W): $`I^2R`$, switching, friction, gas |
| $`G_{ij}`$ | Conductance between joined parts (W/K) |
| $`h_c`$ | Convection coefficient (W/m²K) |
| $`\varepsilon`$ | The material's emissivity (PLA 0.92, aluminium 0.1…) |

The network advances in 50 ms steps. Radiation is linearised: $`h_r = \varepsilon\sigma\,(T^2 + T_\infty^2)(T + T_\infty)`$.

Parts radiate to each other as well. A part's view of the others, $`F_{ij}`$, is found by casting rays from a grid of points on its body's faces in cosine-weighted directions; the first part a ray meets takes its share, so a part behind another is shadowed, and the ground counts as the room. Two parts exchange $`\sigma (T_i^4 - T_j^4) / [(1-\varepsilon_i)/(\varepsilon_i A_i) + 1/(A F) + (1-\varepsilon_j)/(\varepsilon_j A_j)]`$ ($`A_i`$, $`A_j`$ the faces of each that see the other), shared out between the cells that see each other; what of a part's surface sees the others no longer radiates to the room. The views are cast again every half second while some part is more than half a kelvin from another or the room. Rays leave only from the parts more than a quarter kelvin from the room: two within it are less than half a kelvin apart, and nothing flows between them. A cooler part's share of its exchange with a warmer one comes from the warmer one's view of it ($`A_i F_{ij} = A_j F_{ji}`$), its faces in the exchange those the warmer one's rays landed on. A part warming past the quarter kelvin adds its own rays to the views that stand. A part grown with its temperature casts from its grown shape, and its $`A F`$ counts its grown faces (a PLA plate at 120 °C has 1.4 % more face). The views follow it: grown or shrunk by a thousandth since they were cast, they are cast again although nothing has moved.

## Convection with the real air speed

A solid's convection coefficient comes from its size, its temperature and the air speed over it, across the size the air flows round: its middle dimension $`D`$ (a rod's or a resistor's diameter, a cube's side, a board's width). Natural convection follows Churchill and Chu's correlation and forced convection Churchill and Bernstein's, the two combined as $`\text{Nu} = (\text{Nu}_n^3 + \text{Nu}_f^3)^{1/3}`$:

```math
\text{Nu}_n = \left[0.6 + \frac{0.387\,\text{Ra}^{1/6}}{\left[1 + (0.559/\text{Pr})^{9/16}\right]^{8/27}}\right]^2, \qquad
\text{Nu}_f = 0.3 + \frac{0.62\,\text{Re}^{1/2}\,\text{Pr}^{1/3}}{\left[1 + (0.4/\text{Pr})^{2/3}\right]^{1/4}}\left[1 + \left(\frac{\text{Re}}{282000}\right)^{5/8}\right]^{4/5}, \qquad
h_c = \frac{\text{Nu}\,k}{D}
```

The air's properties are taken at the film temperature, and $`h_c`$ never falls under 2 W/m²K, since a room's air is never quite still. In still air a 60 mm block 20 K from the air gets 5.0 W/m²K, a board 10 K over it 4.2, a 3 mm rod 50 K over it 15, and a 2 W resistor's 5 mm body 120 K over it 14; at 4 m/s the resistor gets 94. It used to be $`\max(6, 10.45 - v + 10\sqrt v)`$ (a wind-chill formula for a person) whatever the part's size and temperature, so small hot parts cooled too little in a draught and large ones too much in still air.

Here $`v`$ is the real air speed over the part: the body's speed relative to the air (wind included), the slipstream of a propeller above it and its own spinning surface (an outrunner's bell). The slipstream, from disc theory with induced velocity $`v_i`$, at a distance $`d`$ from the disc:

```math
v_\text{slip} = v_i\left(1 + \frac{d}{\sqrt{d^2 + r^2}}\right)
```

A fan works the same way: a propeller turned by a motor the circuit powers cools a resistor or a board in its slipstream along the wind's own path. An 8520 motor on a 1S LiPo with a 55 mm propeller (24,000 rpm, 18 gf) sends 9.8 m/s of air over a 10 Ω 2 W resistor beside it (its own 15 × 5 mm body); in a minute the resistor warms 39 K instead of still air's 73 K, and 39 K in a 9.8 m/s draught too.

## Motors: the real heat path

A motor is not one node; heat goes through the parts it really passes:

```mermaid
flowchart LR
    W["Winding<br/>copper loss I²R(T)"] -- "G = 0.12 W/K" --> K["Motor can<br/>brush, bearing friction"]
    K -- "G = 0.02 W/K" --> D["Gearbox (TT)<br/>gear friction"]
    D -- "screws" --> S["The chassis it is on"]
    K --> H["Air"]
    D --> H
```

The winding temperature changes copper's resistance (+0.393 % per °C): a warm motor draws less current at the same voltage and gives less torque. A yellow TT motor's screws go into its plastic gearbox, so little heat reaches the chassis: the winding heats, not the chassis.

The magnets' flux drops with temperature too: ferrite magnets by −0.2 % per °C, NdFeB by −0.12 %. A warm motor's back-EMF and torque constant shrink; it spins faster unloaded and gives less torque per amp. A ferrite motor whose housing has warmed from 25 °C to 92 °C spins 13.6 % faster unloaded (`MotorThermalTests`).

Outside the world (the Circuit page, a vehicle assembly) the motor runs its own model, built from the same construction (`MotorHeat`): its weight, its faces, its winding's share and, where it has one, its plastic gearbox are what they are in a world. The winding is light and heats within seconds when the motor stalls; the housing is heavy and takes minutes. Its air is still, and the motor is fastened to nothing. Measured (`MotorHeatTests`): the winding of a yellow TT motor held at 6 V burns after 81 s in a circuit and after 82 s in a world. The `rth` and `cth` parameters hold in both. In the world the thermal network above does this, and the magnets follow its housing (can) node.

Bearings heat too. A joint's bearing friction (load × μ × bore/2) times its speed is heat, half of it going into each of the two parts the joint holds (`WorldPhysics.BearingHeat`). A steel disc at 20 rev/s makes 2.28 W of heat in a plastic bushing, and a hundredth of that in a ball bearing (`BearingHeatTests`). A fast-turning pin in a PLA hinge thus warms the plastic around it, which softens near its glass transition as any warm part does.

Rubbing and striking surfaces heat too. What a contact takes out of the motion is heat where it touches: its kinetic friction at the slip left after the solve ($`\mu N\,v_\text{slip}`$ over the step; a contact that sticks makes none) and an impact's inelastic part, the work of its normal impulse over the mean of its approach and rebound ($`\tfrac12 m(1-e^2)v_n^2`$). A blow on a part that turns meanwhile is counted in two halves, each push over the speeds and at the place of its own half, and through everything pressed or joined together: what the bodies lose is what the contacts warm by. The two surfaces share it by their effusivities $`\sqrt{k\rho c}`$, as two bodies at one contact temperature do: a steel block on a wooden floor keeps 98 % of it, a PLA one on concrete 24 %, and the floor's share goes into the floor. It goes into the part where the contact was on it at that moment: a disc that rubs one point of the floor as it spins warms all round its rim. A 1 kg box sliding to a stop from 3 m/s makes 4.497 J of heat for its 4.5 J, a steel block sliding down a 30° steel ramp turns the 3.9709 J it loses into 3.9709 J of heat, a steel ball's bounce on concrete 98.9 mJ for $`\tfrac12 mv^2(1-e^2)`$ = 98.8 mJ, and a 0.2 kg aluminium block from 5 m/s on concrete warms 12.75 mK on average (its 92 % share: 12.79 mK), its rubbing face 18 mK. A rolling wheel's hysteresis does not heat its tyre yet.

## Circuit parts

A circuit part's own temperature lives in the world's heat network: its ambient is its body's node (or the board it sits on). The datasheet's $`R_{th}`$ is split between the part and that node. The body's surface sheds what its convection and radiation give in still air; what that falls short of $`1/R_{th}`$ goes through its leads, its board and its mount, whatever the air does. A draught, a propeller's slipstream or a liquid cools only the surface, on top of them. A 2 W resistor's own 15 × 5 mm body sheds a third of $`1/R_{th}`$ from its surface in still air (14 W/m²K with radiation), its leads the rest; in a 4 m/s draught its surface's $`h`$ is 94 W/m²K and its rise falls to 0.45 of still air's.

A part warms as fast as its package lets it, on the circuit page as in a world. Its body holds what its weight does (mass × specific heat). The junction warms before its body; the way between them is a sum of a few exponential rises taken from the transient thermal impedance curve of a data sheet. One watt for 10 ms raises a 1N4007's junction by 1 K, for 1 s by 20 K; in a BZX55 the same times give 63 and 130 K. In a resistor, a winding and a heater the heat is made all over the body, so they have one temperature. With this weight a quarter-watt resistor stands 2.5 times its rated voltage for the 5 s its standard asks for, and burns when that goes on.

A module on its own board (a sensor, a display, a driver, a radio) holds the heat its board's weight does (900 J/kgK) and cools by its faces: a line sensor taking 0.14 W is 8 K warmer than its room (`ModuleHeatTests`). A part on wires from a design's board (a cell, a motor, a servo, a Peltier module, a heater, a fan, a coil) warms its own body, not the board, and gives its heat to the air round the board, as the same part standing alone in the world does. What is soldered to the board warms the board (`HungPartsTests`). A part whose shape is unknown has a stand-in box for a body (30 × 20 × 12 mm, 10 g). The box is not the part: in still air its surface sheds no more than the datasheet's $`1/R_{th}`$ (a draught adds to it in proportion), and it holds the part's datasheet heat capacity (or the mass given for the part). A part on its package's own body holds the heat its package does (a resistor's ceramic under epoxy 850 J/kgK, a TO-220's moulding with its copper tab 650, a cartridge heater's stainless 500), unless a material was chosen for it: a ¼ W resistor on its 0.25 g AXIAL-400 body reaches 92 % of its rise in 180 s (R_th·C ≈ 72 s). The element and its body then read the same temperature: a ¼ W 470 Ω resistor on a 9 V battery (0.19 W, 340 K/W) warms to 90.2 °C, and so does its world body. The box used to shed twelve times the heat from its surface and hold fifty times as much: the element read 87 °C while its body stayed at 27 °C.

A thermoelectric (Peltier) module has two faces of its own in the network: its +Z side is the hot face, its −Z side the cold one, each with half its heat and half its surface, and a part joined to it warms or cools the face on its side. Each thermal step its pumped heat goes in, $`Q_c = S I T_c - \tfrac12 I^2 R - K\,\Delta T`$ out of the cold face and $`Q_h = Q_c + V I`$ into the hot one. $`I`$ and $`I^2 R`$ are gathered over all of the circuit's steps in that time, so a module driven by PWM pumps what its current carries too. The module reads both faces' temperatures, so its Seebeck EMF and its pumping follow them. Both faces are the module's alumina plates, and glue conducts alike on either. A TEC1-12706 on 12 V glued with epoxy between two 43 g aluminium blocks cools the one under it from 25 to 17.6 °C in 30 s and heats the one over it to 62.8 °C (at most 0.1 °C from a separate model of four temperatures); without a heatsink its hot face runs so hot that it reaches its largest difference (70 K) and pumps almost nothing.

Two parts fixed to each other pass heat through the faces that really meet: glued or soldered faces over the area they have in common, with the layer's conductance and the share of it that touches (epoxy 70 % at 2000 W/m²·K, solder 30 % at 200,000). Faces clamped by screws or a tie touch as two faces lying on each other do (below), pressed by the preload instead of a weight: each screw presses its own share of the face with its own force, a screw in plastic and a tie with half of what they bear. A fixed joint that names no fastening is taken as two M3 screws. The 15.5 × 10 mm copper tab of a TO-220 under one dry screw (0.9 N·m) so meets an aluminium sink at 0.95 °C/W; Motorola's AN1040 measures 1.2 (`ContactConductanceTests`). The rest of the way is inside the parts. In a part with a temperature field heat enters the cells under the face, and it takes time to reach a cell's middle: at first it is $`\sqrt{\pi\alpha t}`$ deep. A PLA foot that has stood on a hot plate for 30 seconds is warm a few millimetres deep, not to the middle of its 15 mm cell; it softens, and its joint weakens, by the temperature of that face, not of the cell behind it. In a part of one temperature the heat coming in at a face meets $`L/3kA`$, and what goes out at the far face adds $`L/6kA`$, so heat going through meets the whole length, $`L/kA`$. The far face feels it $`L^2/\pi^2\alpha`$ later. A joint that has let go carries no heat. Measured (`JointHeatTests`): a 10 × 10 × 100 mm bar soldered by its ends between blocks at 80 and 20 °C carries what Fourier's law gives (copper 13.358 W for 13.364, aluminium 6.196 for 6.199, steel 2.003 for 2.011). In a row of 20 mm cubes, copper kept at 45 °C, steel, copper, the last one reaches 38.90 °C in a minute, and a one-dimensional solution written apart from it says 38.90 too. Hinges, slides and parts drawn apart use the smaller part's largest face. A part fitted in a bore of the other (`yuva`: a hole and a set screw, as a 3D printer's hot end holds its cartridge and its thermistor) touches with its whole surface, 80 % of it across a thin air gap at 2500 W/m²·K. A 6 × 20 mm cartridge passes 0.87 W/K that way, where screwed to the block's face it passed 0.007 W/K. A 40 W one fitted in a 40 × 40 × 20 mm aluminium block runs about 30 K above it, and the block warms by 0.4 K/s; screwed on, the cartridge passed 430 °C within 40 s and the block had warmed by 1 K.

Parts that only touch pass heat too, by what the contact carries and where it is. Two flat faces meet on the crowns of their flatness (ISO 2768-2 K): the asperities there conduct at the spot's own pressure (Mikic and Yovanovich), the heat spreads out of the spot, and the air in the gap beside it, half the flatness wide, carries the rest. A ball touches on Hertz's circle, a cylinder on its side along Hertz's strip, each with the air round it. Inside a part of one temperature the heat still has to spread from there, $`(1 - b/B)^{1.5}/(4kb)`$ from a spot of radius $`b`$ on a face of radius $`B`$. The path comes and goes with the contact, is an edge of the interaction graph, and what a face covers gives nothing to the air. In parts with a temperature field the face is cut along both parts' cells, and each cell has the share that lies over it. A part on the ground passes heat into it, a half space at the room's temperature ($`4kb`$). Measured (`TouchHeatTests`): a 40 mm, 0.3 kg steel block on a steel plate 0.41 W/K, a disc of its width on its end 0.32 (π/4 of it), the same cylinder on its side 0.08, a ball 0.03. A 50 mm copper block heated by 20 W passes 53 J a minute into the 10 mm aluminium plate it lies on, and the plate holds as much. Parts with a joint between them keep their fastening's path.

## Battery

A battery heats by what its chemistry gives and its terminals do not get: its internal resistance's I²·R, its polarization's V_p²/R_p and [the power of the charge it cannot store](01-circuit.md). Lithium-ion cells above 130 °C go into thermal runaway: they turn into an open circuit, an event is written, and the cell gives off 1.45 times the electrical energy it held. A quarter of it heats its own body within two seconds (a full 18650 to 450 °C), the rest leaves into the room with the gas and flames; the figures are from calorimeter measurements of 18650 cells. The parts beside it warm from its body through contact, radiation and air; a neighbouring cell that passes 130 °C catches fire too. A LiFePO4 cell fails at 195 °C and does not catch fire.

## A body's own heater or thermostat

`heat.w` puts that many watts into a body's heat (a heater painted on a plate, a hot spot). With `heat.hold` (°C) it is a thermostat: each thermal step it puts in or takes out what holds the body at that temperature, inside the backward Euler step itself, at most |`heat.w`| either way when that is given and without limit when not. It comes from outside the world: the energy ledger books it from the room, to the room when it cools (`ısı kaynağı`, `heat source`). Measured (`SourceTests`): 1 W into a 10 mm steel cube for 20 s books 20.000 J; held at 50 °C it settles to 50.000 °C on the 0.153 W its surface loses; held at 10 °C in a 25 °C room it takes out 0.081 W; with only 0.02 W it heats all it can and reaches 25.15 °C in 30 s. The heat books close to within 10⁻⁴ J.

## The temperature inside a part

Heat spreads through a part over time. In a plastic part, or in a long thin metal one, this leaves a visible temperature difference: a rod held at one end is hot there and cold at its other end. Such a part is not one temperature but a grid of cells over its own solid. Each cell holds the heat capacity of the material in it and its own share of the surface. Neighbouring cells conduct through $`G = k\,A/\Delta x`$.

The number of cells comes from the part's material and shape. Along each axis a fin's decay

```math
m = \sqrt{\frac{h\,P}{k\,A}}
```

($`h = 25`$ W/m²K, $`P`$ and $`A`$ the perimeter and area of the section across that axis) gives $`m\,L / 0.25`$ cells along it. The finite volumes then give the continuous fin within about $`(m\,\Delta x)^2/12`$, half a per cent. An axis has at most 24 cells, and a part at most 128. When more are needed, the axis whose cells would stay finest gives one up, so a long plastic bar keeps its cells along its length and gives up those across its width. A 20 mm steel cube or a short thick aluminium block stays one temperature, because it spreads its heat through itself at once. Circuit parts, motors, batteries and flexible bodies are one temperature today.

Heat enters where it arrives:

- A joint conducts through the cell at its anchor.
- A bearing heats the cell it turns in.
- A liquid heats the cells its particles touch.
- A jet heats the cell it hits.
- A puff of steam gives the cell it touches both its warmth and its latent heat.

Heat spread through the part (the gas in a vessel) goes to the cells by their capacity. Each cell loses heat to the room over its own dry surface, with radiation at its own temperature.

The material responds at each place to its own temperature. Its state follows its hottest cell. Each joint weakens or melts with the cell at its anchor. A PLA bar held at one end in a 120 °C block passes its glass transition at that end, and the joint there drops to 1 % of its strength. The joint at the cold end keeps all of its strength. Glue and screws also weaken with the cell they sit on.

A part's temperature (the API's `temperature_c`, the charts, the thermal camera) is its hottest cell. What the heat balance counts is its mean, its heat over its capacity. A render records the field cell by cell. In the replay, the temperature at any point of the part is read between its cells.

## How materials respond

| State | Criterion | Effect |
| --- | --- | --- |
| Softening | above the glass transition (PLA 60 °C, ABS 105 °C) | Young's modulus drops, joints loosen |
| Melting | at the melting point | The joint lets go, an event is written |
| Thermal stress | $`\sigma = -E\,\alpha\,\Delta T`$ (in the FEM analysis) | Added to the stress map |

**Temperature tables.** Structural steel's and 6061-T6 aluminium's properties come from published curves. Each curve is kept as factors of the 20 °C value, straight between its points. Past a table the end value is used, and that is a validity warning.

| Material | Property | Source |
| --- | --- | --- |
| Structural steel | E, yield (k_E,θ and k_y,θ), conductivity, specific heat (with the Curie peak at 735 °C), expansion (zero through the 750–860 °C phase change) | EN 1993-1-2 |
| Aluminium 6061-T6 | Yield and tensile strength (after 10 000 h at that temperature) | ASM Handbook, Vol. 2 |
| Aluminium 6061-T6 | E (approximate) | MMPDS |
| Aluminium 6061-T6 | Specific heat | NIST-JANAF |

Materials without a table use the softening formula: plastics lose an order of magnitude of E through their glass transition, metals soften slowly. Flexible bodies, living hinges, joint break forces and the stress analysis read these values. In the FEM each element uses E, yield and conductivity at its own mean temperature. The thermal strain is $`\int\alpha\,dT`$. When conductivity varies with temperature, the heat solve repeats until the temperature field settles. The world's heat cells take c_p at their temperature over the step (∫c_p dT over the table, solved exactly, corners and Curie peak included; the energy books count the same) and their conductances at the two cells' mean temperature.

To see it: **View → Thermal camera (world)**. With the mouse over a part, the temperature at that point and the part's nodes are shown.

**Thermal expansion.** A part's collision shape is its drawn size at the room's temperature, scaled by 1 + α·(T − T_room) (a box, a sphere, a cylinder, a convex hull; a mesh or a part of several pieces keeps its size). A hinge on a plain bearing (a bronze or plastic bush, a pin in a printed hole) is a shaft in a bore with a running clearance of 0.25 % of the bore: when the shaft outgrows its bore the fit presses with Lamé's pressure, p = δ / (d·[(1/E_h)·((D² + d²)/(D² − d²) + ν_h) + (1/E_s)·(1 − ν_s)]) for a solid shaft in a hub twice its bore, and the bearing's friction holds the joint with μ·p·π·d·L·d/2: a hot shaft seizes in a cold bush. A rigid part pressed between other parts as it grows does not carry the thermal stress E·α·ΔT; a flexible part does (see Flexible bodies).

### Thermal stress in the FEM

The stress analysis works with a temperature at each node of the part. It comes from the world's heat field or from the part's own steady conduction solve. The latter solves $`\nabla\cdot(k\,\nabla T) = 0`$ on the same mesh with the same T10 elements, with held temperatures, heat fluxes and a film $`h\,(T - T_\infty)`$ on the surface.

At each Gauss point the element's own material gives the free thermal strain $`\varepsilon_{th} = \alpha\,(T - T_{ref})\,I`$. Its equivalent nodal loads are $`\int B^T D\,\varepsilon_{th}\,dV`$ and the stress is $`D\,(\varepsilon - \varepsilon_{th})`$. Each element may have its own material: a bimetal strip, a layered board. The stress is reported layer by layer: along an axis its least, greatest and volume-mean value, the greatest von Mises, and the safety factor against that layer's material. A node's safety factor is taken against the weakest material touching it.

A bar held at both ends is compressed by $`-E\,\alpha\,\Delta T`$. A free plate with one face hotter curves stress-free with $`\kappa = \alpha\,\Delta T/h`$. An Invar–brass strip curls within 0.3 % of Timoshenko's formula; the brass layer is compressed on average, the Invar pulled, and their forces balance (see [Validation](../guide/12-validation.md)).

## Validity range

The model's accuracy has been measured over the range below; the test behind each figure is in the [Validation](../guide/12-validation.md) chapter.

| Subject | Model | Measured | Outside the model |
| --- | --- | --- | --- |
| Live heat network | A part is one or a few nodes; a part whose material and shape ask for it is a grid of cells over its solid (at most 128); 50 ms step, backward Euler (unconditionally stable) | In a gear motor the winding's heat equals its temperature rise plus what goes into the air, within 10⁻⁶ J; each cell of an aluminium rod held in a hot block on the fin's profile within 0.002 | The temperature field inside a circuit part, a motor, a battery or a flexible body (hot spots: the thermal analysis); detail smaller than a cell; thermal events shorter than 50 ms (a part's own fast thermal model follows those, such as a burning resistor) |
| A circuit part's package | Its body's heat capacity from its weight, the way inside from a data sheet's curve (DO-41, DO-35, DO-201, TO-92, SOT-23, TO-220) | A junction's rise against the sheet's curve: within 5 % for DO-41, TO-92 and a TO-220 FET, 7 % for DO-35, 13 % for a TIP31 | Pulses under 10 ms in a SOT-23 (21 %), an LED's transient curve, a thermal resistance that changes with temperature |
| Thermal analysis | Finite-volume grid inside the part | 1-D transient conduction within 0.0174 K of the Fourier series (for an 80 K step); a heated plate's equilibrium temperature within 0.005 % of the energy balance | Detail smaller than a grid cell |
| Convection | Churchill and Chu (natural) and Churchill and Bernstein (forced) on the part's middle dimension, with the real air speed | — | Convection that depends on a surface's orientation and shape (vertical plate, inner channel), boundary-layer detail |
| Radiation | Grey body, linearised: to the room over the share of its surface other parts leave; between parts by view factors cast as rays, shadowed | Thin plates face to face within +4 % of the exact view factor's grey exchange at a 10 mm gap, 0.3 % at 100 mm | Reflections among three or more surfaces, a liquid's radiation to parts, sunlight |
| Material | Glass transition and melting thresholds, thermal stress (FEM) | — | Creep, thermal fatigue, combustion chemistry |
