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
| Mechanics | Semi-implicit (symplectic) Euler, implicit gyroscopic term, soft sequential impulses for contacts and joints | 1 ms, sub-stepped | [Rigid bodies and contact](02-mechanics.md) |
| Heat | Lumped thermal network: one or more nodes per part, conduction + convection + radiation | 50 ms | [Heat](03-heat.md) |
| Air | Direction-dependent drag (leading face, base, friction; joined parts shield each other), strip theory + lifting line, propeller C_T/C_P | 1 ms | [Aerodynamics](04-aerodynamics.md) |
| Gas | Ideal gas, isentropic nozzle flow, Bernoulli water jet, pressure-dependent solid propellant burning | 1 ms, internally sub-stepped | [Gas and rockets](05-gas-and-rockets.md) |
| Radio | Free-space + log-distance path loss, obstacle loss, log-normal shadowing, FSK bit errors | per packet | [Radio](06-radio.md) |
| Liquids | Position-based fluids (PBF), density-map walls, real viscosity and surface tension, two-way coupling | substeps (CFL), at most 3 ms live | [Liquids](07-liquids.md) |
| Flexible bodies | A chain of rigid pieces joined by angular springs (EI/ℓ, GJ/ℓ); a plate lattice (D and Poisson diagonals); Brazier ovalisation and local buckling, thermal expansion and stress, Euler buckling, bimetal, curved bodies | the rigid-body substep (ω·h ≤ 1.5–6) | [Flexible bodies](08-flexible-bodies.md) |
| Vapour | A liquid's vapour in puffs: buoyancy, thermal entrainment and mixing, mist where supersaturated, condensation below the dew point, Tate's drops | 50 ms (thermal step) | [Liquids](07-liquids.md#vapour-mist-and-condensation) |

## Energy ledger

The solvers step one after another, and each coupling between them is its own code: a resistor's power into its body's heat, a contact's friction into the two surfaces, a cell's charge into the circuit. The ledger (`WorldPhysics.Energy`, read with `EnergyBalance()`) checks them all at once: every coupling books the energy it moves each step from one account to another under its own name, and each account says what it holds.

| Account | What it holds |
| --- | --- |
| Electrical | nothing kept: what comes in goes on (a capacitor's or a coil's millijoules aside) |
| Mechanical | the bodies' motion and height: ½mv² + ½ωᵀIω + m·g·z |
| Thermal | the parts' and liquids' heat above the room: Σ C·(T − T_room) |
| Chemical | the cells' charge × their open-circuit voltage along its curve |
| Vapour | the latent heat gone with what evaporated and boiled |
| Room | outside the world: the air, the floor, a mains or bench supply |

What an account is short of is Δstore − (in − out): what a coupling did not book, or booked twice. Booked so far:

| Site | From → to |
| --- | --- |
| cells (OCV·I), supplies (V·I) | Chemical → Electrical, Room → Electrical |
| the parts' losses, a cell's internal resistance, a motor's copper, friction and gear losses, a Peltier's input | Electrical → Thermal |
| the cables' copper and plug contacts | Electrical → Room |
| bearings' friction; contacts' friction and impacts (a floor's share to the room) | Mechanical → Thermal (→ Room) |
| hot gas, jets, dew | Room → Thermal |
| heat to the room's air | Thermal → Room |
| evaporation and boiling; condensation | Thermal → Vapour; Vapour → Thermal |

Not yet booked: a motor's shaft into the bodies, the air's forces on them, and the gas, hydraulic and pneumatic stores; until they are, they show as what the circuit and the bodies are short of. Measured (EnergyLedgerTests):

- a 1 kg steel box sliding at 3 m/s to a stop on concrete: 4.484 J out of the bodies, 0.016 J short;
- a 120 °C steel block cooling for 20 s: 118.70 J to the room, nothing short;
- four AA cells on a 10 Ω resistor for a minute: 212.50 J into the circuit, 185.33 J into the resistor, 24.84 J into the cells' own resistance, 2.33 J into the wires, 0.008 J (0.004 %) short. The cells' store reads 0.18 J (0.09 %) off what they booked: their open-circuit curve is integrated on 50 points.

The ledger is an audit: booking changes nothing the solvers do.

## Determinism

The same world and the same inputs give bit-identical results: everything that looks random (shadowing, tolerance draws) is a fixed function of the world and a seed. A recording can therefore be replayed, tests give definite answers, and the render window can recompute a live run exactly. The work spread over several cores (islands, the contact search, cables, liquids) does not break this: a scene that uses all of it, run a hundred times, ends in the same whole state every time, bit for bit.

## Headless and desktop

The headless build (`RobotWin.Headless`, the Python package) and the desktop app run the same physics engine. What differs is how the world is handed to it:

- **Body shapes:** the app builds every part's body from its own 3D model. Without a geometry file the app made, the headless build takes the bodies of all but a few parts as boxes of their catalogue size, so the contact points, inertia and drag change with it. The file `--bake-geometry` writes gives the app's bodies; `sim.status`'s `geometry` field says which is used.
- **Cables:** a cable is simulated as a rope (sag, pull, snag) only where its plugs' places are known, and those come from the app's models. Without them a cable carries its current but has no physics (`cable_physics`).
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
