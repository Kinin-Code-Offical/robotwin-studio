# Physics and maths

In RobotWin Studio no feature is a separate "effect": everything is part of one physics. Circuit, mechanics, heat, air, gas and radio are solved coupled in the same time step: the current a motor draws pulls the battery voltage down and heats the winding; as the winding warms its resistance rises, its torque falls, the car slows and the air resists it less… This section gives every solver's equations, assumptions and validation.

## Coupled solvers

```mermaid
flowchart LR
    FW["Firmware<br/>(ATmega328P / ESP32)"] -- "pins, PWM, I²C, UART" --> C["Circuit<br/>MNA + Newton-Raphson"]
    C -- "pin voltages, ADC" --> FW
    C -- "motor torque, servo command" --> M["Mechanics<br/>rigid bodies + contact"]
    M -- "shaft speed → back-EMF, load torque" --> C
    C -- "I²R, switching loss" --> T["Heat network<br/>lumped nodes"]
    T -- "winding resistance, battery temperature" --> C
    M -- "velocity, position" --> A["Air<br/>drag, wings, propellers"]
    A -- "forces, moments" --> M
    A -- "convection (air speed)" --> T
    G["Gas<br/>vessels, nozzles, propellant"] -- "thrust, mass" --> M
    G -- "wall heat" --> T
    M -- "position" --> R["Radio<br/>path loss, shadowing"]
    R -- "packets, RSSI" --> FW
```

## One time step

The world page advances the simulation in small slices every frame. Within a slice:

```mermaid
sequenceDiagram
    participant F as Firmware
    participant R as Radio
    participant C as Circuit
    participant M as Mechanics (1 ms)
    participant H as Heat
    F->>C: pin states, PWM duty cycles
    R->>F: incoming packets, controller reports
    C->>C: Newton-Raphson, adaptive step (≤ 1 ms)
    C->>M: motor and servo commands
    M->>M: air, gas and wing forces + rigid-body step
    M->>C: shaft speeds, load torques
    M->>H: air speeds
    C->>H: power losses
    H->>C: winding and battery temperatures
```

## Solvers

| Domain | Method | Step | Page |
| --- | --- | --- | --- |
| Circuit | Modified nodal analysis (MNA), Newton-Raphson, trapezoidal / backward Euler, adaptive step from the local truncation error | 1 µs – 1 ms | [Circuit solver](01-circuit.md) |
| Mechanics | Semi-implicit (symplectic) Euler, implicit gyroscopic term that keeps the spin's energy, soft sequential impulses for contacts and joints | 1 ms, sub-stepped | [Rigid bodies and contact](02-mechanics.md) |
| Heat | Lumped thermal network: one or more nodes per part, conduction + convection + radiation | 50 ms | [Heat](03-heat.md) |
| Air | Direction-dependent drag (leading face, base, friction; joined parts shield each other), strip theory + lifting line, propeller C_T/C_P | 1 ms | [Aerodynamics](04-aerodynamics.md) |
| Gas | Ideal gas, isentropic nozzle flow, Bernoulli water jet, pressure-dependent solid propellant burning | 1 ms, internally sub-stepped | [Gas and rockets](05-gas-and-rockets.md) |
| Radio | Free-space + log-distance path loss, obstacle loss, log-normal shadowing, FSK bit errors | per packet | [Radio](06-radio.md) |
| Liquids | Position-based fluids (PBF), density-map walls, real viscosity and surface tension, two-way coupling | substeps (CFL), at most 3 ms live | [Liquids](07-liquids.md) |
| Flexible bodies | A chain of rigid pieces joined by angular springs (EI/ℓ, GJ/ℓ); a plate lattice (D and Poisson diagonals); Brazier ovalisation and local buckling, thermal expansion and stress, Euler buckling, bimetal, curved bodies | the rigid-body substep (ω·h ≤ 1.5–6) | [Flexible bodies](08-flexible-bodies.md) |
| Vapour | The air that carries visible steam solved in cells (incompressible flow, buoyancy, k–ε eddies), weak vapour in puffs; mist where supersaturated, condensation below the dew point, Tate's drops | 50 ms (thermal step) | [Liquids](07-liquids.md#vapour-mist-and-condensation) |

## Energy ledger

The solvers step one after another, and each coupling between them is its own code: a resistor's power into its body's heat, a contact's friction into the two surfaces, a motor's shaft into the bodies. The ledger (`WorldPhysics.Energy`, read with `EnergyBalance()`) checks them all at once: every coupling books the energy it moves each step from one account to another under its own name, and each account says what it holds.

| Account | What it holds |
| --- | --- |
| Electrical | what the capacitors, coils and the motors' turning rotors hold: ½CV², ½LI², ½Jω² |
| Mechanical | the bodies' motion and height: ½mv² + ½ωᵀIω + m·g·z |
| Thermal | the parts' and liquids' heat above the room: Σ C·(T − T_room) |
| Chemical | the cells' charge × their open-circuit voltage along its curve |
| Vapour | the heat gone with what evaporated and boiled |
| Fluid | gas, fuel and liquids: a vessel's pressure and burning, a hydraulic or pneumatic cylinder, the liquids' push |
| Elastic | what is stretched or bent: cables, flexible bodies, joints' springs |
| Room | outside the world: the air, the floor, a mains or bench supply, a script's push |

The last four keep no store here (their own models do). What one of the first four is short of is Δstore − (in − out): what a coupling did not book, or booked twice. The sites:

| Site | From → to |
| --- | --- |
| cells (charge × their charge's voltage), supplies (V·I) | Chemical → Electrical, Room → Electrical |
| the energy left in a cell that burnt; the heat its reactions leave in its body | Chemical → Room; Room → Thermal |
| the parts' losses, a cell's internal resistance and the charge it cannot store, a motor's copper, friction and gear losses, a Peltier's input | Electrical → Thermal |
| the cables' copper and plug contacts; a fan's blades into the air | Electrical → Room |
| a motor's, a servo's and a stepper's shaft | Electrical → Mechanical |
| other joints' drives, end stops, the solver's hold on rigid joints | Room ↔ Mechanical |
| joints' springs, flexible bodies, cables pulling | Elastic ↔ Mechanical |
| the air's drag and lift, wings, propellers, parachutes; the room's wind, buoyancy and spin drag; a moving belt; scripts and constant forces | Room ↔ Mechanical |
| gas thrust and propellant gone, cylinders, the liquids' push | Fluid ↔ Mechanical |
| joints' and bearings' friction; contacts' friction, rolling resistance and impacts (a floor's share to the room) | Mechanical → Thermal (→ Room) |
| hot gas, jets, dew | Room → Thermal |
| heat to the room's air | Thermal → Room |
| evaporation and boiling with the vapour's own warmth, c·(T − T_room); condensation, and its drops joining a pool | Thermal → Vapour; Vapour → Thermal |

How work is measured: a force's work is the force × how far its body went in the substep, a torque's × how far it turned, both from its velocity and spin over the substep (v·h, ω·h), as the joints' rows and its kinetic energy count them. A joint's drive and its friction: their impulse over the substep × how far the joint moved; the rows' impulses inside a Gauss–Seidel solve push against each other, so their pass-by-pass sums are not what a joint did. A rigid hold or an end stop struck, moving faster than 0.1 m/s as the substep starts or ends (a part bounced off the floor while its joint held it to another): its impulse over the mean of its speed before and after, −½·P·(v₀ + v₁), as a contact's impact, since it stops the two at once with no travel to measure. A stage that changes a body directly (a launch's velocity, a rocket's mass gone, a body added) books the change in the bodies' energy under its own name. A contact's heat is the work of its impulses over the mean of the motion at the solve's start and end, −½·P·(v₀ + v₁) over its rows: exactly the energy its impulses take out, however the solve shares them out. In an impact that holds for its friction too (a slanted edge strikes still and leaves sliding); a contact that stays, sliding or at rest, is charged at the slip it leaves with, so the step's gravity on a body at rest makes no heat; under the impact's threshold, the approach it stops as it was before the substep's forces (a faceted wheel's rollers striking the floor as it rolls).

Measured (EnergyLedgerTests):

- a 1 kg steel box sliding at 3 m/s to a stop on concrete: 4.484 J out of the bodies, 0.016 J short;
- a 120 °C steel block cooling for 20 s: 118.70 J to the room, nothing short;
- four AA cells on a 10 Ω resistor for a minute: 212.50 J into the circuit, 185.33 J into the resistor, 24.84 J into the cells' own resistance, 2.33 J into the wires, 0.008 J (0.004 %) short;
- a PET cylinder 20° off dropped at 16 and 25 m/s: 144 and 295 J of motion lost, each short by 0.04 J (it was 9.1 and 7.9 J);
- every example world over 10 s: each account short by under 1 % of the energy moved (10 mJ in a quiet world); the most, the water rocket's nose-first landing, 0.05 % (it was 1.05 %);
- the circuit's account alone, against what the cells and supplies gave it: short by under 0.1 % in every example world (it was up to 4 % in the worlds with motors: their rotors' motion was in no account, and many parts told none of their heat). What each catalogue part tells as heat is held against V·I over its pins in random circuits (ToldPowerTests).

What the ledger found, now fixed: a source's power counted as heat in its own part (a board's USB supply warmed the board by all the board drew, 0.28 W on an Arduino; a bench supply by all it gave); an ESP32's own 0.26 W and a WS2812's draw heated nothing; a stepper driver handed its winding more than it drew, its switches' R_on·i² (0.55 W holding at 0.7 A) coming from nowhere, and its and its motor's losses heated nothing; a linear regulator reported its quiescent draw as V_in·I_q while the circuit drew V_in²·I_q/12 V; a holding servo turned 85 % of its draw into heat and the rest into nothing; a bearing's heat was its friction × the speed at the heat step's end, now all of a joint's friction as the solver took it over the step; rolling resistance and spin friction took motion and heated nothing; a liquid's heat at the start was missed until its first heat step, the vapour leaving it took its warmth unbooked, and a condensate drop joined its pool at the pool's temperature instead of its own (a 75 mg drop off a 60 °C lid into 90 °C water: 9 J); a slanted impact's friction was charged at the slip the edge left with, not over the slip it went through (a PET cylinder 20° off at 16 m/s booked 9.1 J more heat than the motion it lost); a tumbling body's implicit gyroscopic step bled its energy off, which nothing took (a PET cylinder tumbling at 70 rad/s lost 6.5 W); a body bounced off the floor alone while a rigid joint held it to another, and the joint stopped the two against each other a step later, an inelastic collision no force moved anything through, and a ball joint's point was not metered at all (the water rocket's nose cone on its bottle: 8.2 J of its 19.1 J landing); a turn read from a body's orientation fell short of ω·h as it grew, so a prop's drag torque read 16 % low against its motor's drive at 2650 rad/s (the prop stand 1.8 % short); a faceted wheel's small impacts under the threshold took motion and heated nothing (the mecanum car 1.4 % short); an HC-SR04's 75 mW heated nothing.

The ledger is an audit: booking changes nothing the solvers do.

### Momentum books

Beside the energy, the bodies' momentum is booked (`WorldPhysics.MomentumBalance()`): each source's linear impulse and its angular impulse about the world's origin, what the moving bodies hold (Σ m·v, Σ x × m·v + I·ω), and what no source booked.

| Source | What it is |
| --- | --- |
| Gravity | m·g over each substep |
| Ground | every solver impulse between a moving body and one that cannot move: the floor, a fixed or kinematic part, a joint to the world, a resting part |
| Air | drag and lift on the bodies |
| Wheels | the tyre model's forces |
| Propellers | thrust and in-plane drag |
| Outside | forces from outside the scene: liquids, cables, gas, fields, magnets, scripts |
| Damping | a body's drag |

Impulses between two moving bodies are equal and opposite and leave the total alone, so the unbooked change is Δ(what they hold) − Σ sources. Free bodies colliding keep their linear momentum exactly. A box falling onto the floor takes from gravity what the floor gives back. The pendulum template and a motor on its wheel leave nothing unbooked. The Outside row is split by its sites (`OutsideSites`: the liquid's push, the cables' pull, the gas, the fields, the magnets, a constant force), each the impulse of the same push the energy ledger books the work of. The other side of the pairs keeps its own books too: each liquid (its momentum against its walls and its mass; `Media`), each gas vessel (the mass gone out of its nozzle; `Vessels`) and each cable's wire (`Cables`). A wire's books hold its gravity, its own damping, the air, the ground, the parts it touches and the two plugs' push on it, each apart. At each plug the wire and the part take equal and opposite pushes: a hanging wire's weight rests on its plugs' parts. A wire with both plugs on one assembly (a welded or jointed frame) gives that assembly its weight and what pushes it from outside, whole, at its centre of mass. Its own inertia and the push of the prop discs' keep-out (nothing solid is there: the wire is moved, nothing is pushed) stay the wire's (the `Kept` row). Given to the frame, the keep-out's push rolled the uncontrolled mini drone four times as fast as its wires' weight did.

## Determinism

The same world and the same inputs give bit-identical results: everything that looks random (shadowing, tolerance draws) is a fixed function of the world and a seed. A recording can therefore be replayed, tests give definite answers, and the render window can recompute a live run exactly. The work spread over several cores (islands, the contact search, cables, liquids) does not break this: a scene that uses all of it, run a hundred times, ends in the same whole state every time, bit for bit.

## Headless and desktop

The headless build (`RobotWin.Headless`, the Python package) and the desktop app run the same physics engine. What differs is how the world is handed to it:

- **Body shapes:** the app builds every part's body from its own 3D model: its convex hull, without thin legs and leads. The headless build takes the same hulls from the same models (`ModelBody`), and both build a design's board from its outline and what stands on it (`BoardBody`). Of 33 ready worlds run both ways, 31 are within 0.02 mm of each other after one second; the other two are 0.05 mm apart and a robot adrift in water, whose own path changes by as much when it starts 0.1 µm higher. The file `--bake-geometry` writes gives the app's bodies to the last digit; `sim.status`'s `geometry` field says which is used.
- **Cables:** a cable is simulated as a rope (sag, pull, snag) from its plugs' places, which come from the app's models. Without a geometry file a headless cable carries its current but has no physics, unless the run asks for the core's pin places (`cable_ropes`, `PinPlaces`): a design board's headers and connectors exactly where the app's board model has them (it takes them from the same place), a part's pins where its model has them (`ModelBody`), on the body the core has for the part. `cable_physics` says how many are ropes.
- **ESP32:** on a machine that cannot build sketches the headless build leaves ESP32 boards idle.
- **Joint commands and virtual sensors** are idealised additions of the API; pin and driver commands go through the real circuit.

The full list is in the [API's fidelity notes](../../API.md#fidelity-notes-what-is-not-identical-to-the-app). The same world with the same geometry gives the same result on either side.

## Validation

Every model is compared in its own test with a textbook solution or a published measurement. Examples:

| Model | Compared with | Result |
| --- | --- | --- |
| Air tank blowdown | Adiabatic and isothermal closed-form solutions | Between the two; within 1 % of adiabatic over the first 0.5 s |
| KNSB motor | Steady burn pressure $`p = (K_n \rho a c^*)^{1/(1-n)}`$ | 2.36 MPa (theory 2.26 MPa), Isp 130 s |
| Water rocket (2 L, 0.6 L, 4 bar) | Published flights and simulators (30–50 m) | 39.6 m |
| Sphere drag | $`C_D = 0.47`$ (subcritical Re) | 0.470 in every direction |
| Rolling cylinder | A true cylinder vs the model-shaped body | The model body rolls 63 % as far as a true cylinder, a box 5 % |
| Gamepad car | Straight driving, one axle | 4 mm off line over 1.86 m, 0.93 m/s |
