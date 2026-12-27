# Circuit solver

All boards, parts and cables in a world are solved as one analog circuit. Cables are in the circuit with their real copper resistance; two boards without a GND cable between them share no ground either. Each plugged end adds its contact: a jumper's Dupont socket 25 mΩ (AWG 22 and thinner), and the plug sized for a thicker wire less with the square of its cross-section (AWG 16 1.6 mΩ, AWG 12 0.3 mΩ). A cable heats with its own copper and insulation and burns through at 160 °C. A 3S LiPo shorted through 20 cm of AWG 30 burns it within 30 ms; through AWG 12 it drives 200–300 A for 2.3 s, its cells heating by some 20 K a second, before the lead burns.

## Modified nodal analysis (MNA)

The unknowns are every node voltage and the current of every voltage source (battery, regulator output, inductor). Kirchhoff's current law gives one equation per node and every source adds a constraint:

```math
\begin{bmatrix} G & B \\ C & D \end{bmatrix}
\begin{bmatrix} \mathbf{v} \\ \mathbf{i} \end{bmatrix}
=
\begin{bmatrix} \mathbf{i}_s \\ \mathbf{e} \end{bmatrix}
```

$`G`$ is the conductance matrix, $`B, C`$ connect the sources to their nodes, $`\mathbf{i}_s`$ are current sources and $`\mathbf{e}`$ source voltages. Every device "stamps" its contribution into this matrix: a resistor $`R`$ adds $`1/R`$ between its two nodes.

The matrix is sparse (a node touches only its neighbours) and is solved with a sparse LU: the pivot order is chosen once by the Markowitz rule with threshold pivoting (a pivot at least a tenth of its column's largest entry, the fewest new entries first) and reused for every Newton iteration and time step until a pivot becomes too small. Both the choice and the matrix's index work on the entries that exist, so a circuit of thousands of nodes starts in moments.

## Nonlinear devices: Newton-Raphson

Diodes, transistors, MOSFETs and motor drivers are not linear. Every step solves $`\mathbf{F}(\mathbf{x}) = 0`$ by Newton-Raphson:

```math
J(\mathbf{x}_k)\,\Delta\mathbf{x} = -\mathbf{F}(\mathbf{x}_k), \qquad \mathbf{x}_{k+1} = \mathbf{x}_k + \Delta\mathbf{x}
```

Each device stamps its slope at the present operating point (its Jacobian entries) and an equivalent current. A diode (Shockley):

```math
I = I_s\left(e^{V/(n V_T)} - 1\right), \qquad V_T = \frac{kT}{q} \approx 25.9\ \text{mV}\ (27\,^\circ\text{C})
```

The voltage step is limited so the exponential cannot overflow (SPICE's "pnjlim"). An iteration that goes back and forth between two guesses is shortened step by step until it settles. Where the operating point is not found at once, the circuit is brought to it by degrees: every node held back by a conductance that is taken away, then the sources raised from zero in steps that adapt. A thousand random circuits of resistors, diodes and transistors each get one, the same whatever order their parts are written in (`RandomLabCircuitTests`).

## Time stepping

Capacitors and inductors are replaced in every step by an equivalent conductance and current source (companion model). Trapezoidal rule:

```math
i_{n+1} = \frac{2C}{h}\left(v_{n+1} - v_n\right) - i_n
```

After an abrupt change (a switch, a PWM edge, a device failing) two backward-Euler steps of 0.1 µs follow so the trapezoidal rule cannot ring: $`i_{n+1} = \tfrac{C}{h}(v_{n+1} - v_n)`$. Their curvature sets the length of the third, up to a sixth of the pace the circuit was going at, and from there on every step is held to the tolerance: what follows an edge is resolved, and an edge nothing follows (a logic level into an input's few picofarads) costs a handful of steps. Behind one pole of a microsecond or longer every solved point of a pulse train is within 0.45 % of the closed form, and none passes the level it goes to by more than 0.2 %. Where the rule still leaves a node zigzagging about its answer (a drain behind a MOSFET's few milliohms), one more backward-Euler step ends it. Where a coil's current rises while something fast dies away, the third step lasts only as long as what dies needs, and the trapezoidal rule takes the pace up from there: backward Euler moves a current at the value the step ends with, and in one step of 200 µs a pulsed valve drew 5 % too much from its supply. The energy the backward-Euler steps damp away (½·C·ΔV², ½·L·ΔI²) is not lost: it is heat in whatever carried the current in that step. A MOSFET that empties 100 nF from 24 V 5000 times a second is warmed by 0.144 W of it.

The step size follows the local truncation error, estimated for the trapezoidal rule from the third derivative of the voltages:

```math
\text{LTE} \approx \frac{h^3}{12}\,\dddot{v}, \qquad h_\text{new} = h\left(\frac{\varepsilon}{\text{LTE}}\right)^{1/3}
```

Each unknown is held to its own error. What a device integrates over the step (a capacitor's voltage, a winding's current, a motor's current and speed) is held to the tolerance. A node that nothing integrates is solved anew at every step from those and from the sources, so it holds no error of its own: it stays watched, for the shape of its waveform and because a device's inner state that is added up after each step (a fuse's wire heating towards its melting) shows only there, but with a wider absolute part (5 mV for 0.1 mV). The corner where a driver's diode takes the load's current over no longer has steps rejected for a tenth of a millivolt at a node near ground. Which unknowns are integrated is learned from the devices (one that uses the step's length while it builds the step's model integrates on what it stamps; a winding and a motor keep theirs in their own unknowns); `sim.accuracy` reports how many (`error_states` of `unknowns`) and which unknowns hold the step (`held_by`). A coil let go by its transistor at 1 kHz reaches zero 276.3 µs after the edge, 278.0 µs by a run at a fiftieth of the tolerance; watched only through the node behind its 10 Ω it got there at 295–309 µs. A 50 mV sine through a divider takes 204 steps in 20 ms for 523, and the divider's node is right to the last digit at every step.

| Situation | Method | Step |
| --- | --- | --- |
| Quiet circuit | Trapezoidal | up to 1 ms; at rest up to 10 ms, and the step in which something wakes it is taken again in short ones |
| Fast change, PWM edge | Trapezoidal, shrinking step | microseconds |
| After a switch / failure | Backward Euler (two steps, a third where something fast is still dying away) | 0.1 µs, then what those two allow |

### Independent parts

In a world, parts of the circuit that share only the reference (two robots, each with its own battery and board) never meet in the matrix. Each such part is solved with its own matrix, step size, error history and restarts, so an edge in one does not shorten the steps of the other; all parts meet at the end of every slice the boards and the mechanics work in. A part is everything a device ties together: the nodes it stamps and reads, its own branch currents, and the devices it consists of (a relay's coil and its contacts are one part). A device that later reaches into another part (a pin that starts to drive its supply, a switch closing onto another net) joins the two before they are solved apart again. The parts may be solved side by side on several cores; the result is the same either way.

## Device models (a selection)

### DC motor

The electrical and mechanical equations are solved together:

```math
V = R(T)\,I + L\frac{dI}{dt} + K_e\,\omega, \qquad
J\frac{d\omega}{dt} = K_t I - b\,\omega - T_c\,\mathrm{sgn}(\omega) - \lambda\,\frac{T_\text{load}}{N}
```

The winding resistance follows copper's temperature coefficient: $`R(T) = R_{25}\,[1 + 0.00393\,(T - 25)]`$. The winding temperature comes from the [heat network](03-heat.md); the load torque $`T_\text{load}`$ from the [rigid body](02-mechanics.md) on the shaft. The dry friction $`T_c`$ of the brushes and bearings is against the motion; at rest it is whatever keeps the rotor still, up to $`T_c`$: a car parked on a slope stays where it is.

A gearbox takes its share of what passes it, whichever side drives: $`\lambda = 1/\eta`$ while the motor drives the load, $`\lambda = \eta`$ while the load drives the motor (a weight coming down, a car running on). The rest is heat in the gearbox. In a world this share is friction on the motor's shaft, $`1-\eta`$ of the larger of what the rotor gives and what the load takes, and the bodies' solve finds which way it acts. The rotor's dry friction $`T_c`$ is there too. An arm that the motor presses on a stop presses with $`\eta (K_t I - T_c) N`$, a weight it has lifted stays up until it reaches $`(K_t I + T_c) N/\eta`$, and a motor without current holds $`T_c N/\eta`$ without moving: 27 mN·m on a yellow 1:48 motor. On a vehicle the change from one side to the other takes a fifth of a radian of the rotor, and at rest the gears hold with any share between the two. The part's **Gear efficiency** sets $`\eta`$. At 0 it is the usual one for the ratio: a stage for each 4:1, 90 % through plastic gears and 92 % through metal ones (73 % for a yellow 1:48 motor). A direct motor loses nothing.

### Motor drivers

Motor drivers and a flight controller's MOSFETs are solved with an averaged model. Following switching at tens of kilohertz step by step would make every step tiny without changing what the motor sees. A half bridge's output is the supply for the share of the time its PWM is high and ground for the rest; their average is given behind the switch's resistance. The current drawn from the input is the output's times that share, so power is conserved.

A stepper's rotor is solved inside the same Newton iteration: its torque, its windings' back-EMF and its bearing's friction are taken at the angle and speed the step ends on, not frozen at the start of the step. Held at 1 A, a NEMA 17 is a spring of $`N K I`$ = 8.3 N·m/rad on its 5.4·10⁻⁶ kg·m² rotor: it rings near 197 Hz, and a 1 ms step must not put energy into that ring. It settles within 0.1 s whatever the step. Its dry friction is what leaves the rotor standing at the step's end, up to $`T_c`$: with current it stops anywhere within that of its target (0.04 of a full step at 1 A), and without current the magnets and the bearings hold a load of up to $`T_\text{detent} + T_c`$ still. In a world the shaft's joint has both frictions, the dry one and the one that grows with speed. Full steps at that rate kick it in time with its swing, and it loses steps between about 150 and 210 full steps a second, as a bare NEMA 17 does; 1/16 steps at the same speed follow. In the operating point a stepper driver holds each phase at its target current, as a settled chopper does. A bench supply has its output capacitor (470 µF): it cannot sink current, and a driver's decay or a motor braking sends a brief current back into it.

A stepper driver's current regulation is solved by its average too: a phase is either full on until it reaches its target or held there, and a let-go winding's current either runs through the diodes or has ended. Which of the two it is, is settled inside the step's solution. So a driver set to 1 A gives 1 A where no winding holds the current as well (a resistor, a small coil). When the motor supply falls below what the chip runs from (8 V for an A4988, 8.2 V for a DRV8825, 4.75 V for a TMC2209) its outputs turn off, and they come back 1 ms after the voltage does. For the A4988 that is the time its data sheet gives the charge pump to fill, for the DRV8825 the time for its internal circuits to settle; no figure was found for the TMC2209, and the same is taken. If the voltage the chip's logic runs from (VDD for an A4988, the motor supply for the others) falls, its step counter goes back to its home position. A real A4988 with its leads shorted turns off for 30 µs after every blanking time of 1 µs, and its current comes in pulses; the averaged model does not show them and gives the set current.

What a switch would carry into a load at one output is worked out from the average: the current that leaves the pair of outputs runs through a resistance R there, and a switch turned on takes V/(R + R_on/2). Where that stays past the chip's limit for 3 µs, the chip turns its bridges off and they stay off: an A4988 at 2.1 A for a short to ground, until SLP goes low or VDD is removed; a DRV8825 at 3 A for a short to ground, to the supply or across a winding, until RST goes low or the motor supply is removed. The diagnosis names the output. No figure was found for the TMC2209: its short is told of and its bridges go on. Two outputs of different phases joined to each other do not lock a chip in the model. With the driver switched off, only its switches' body diodes are left at the outputs: at voltages between ground and the motor supply no current flows, and one outside them goes through the 0.7 V diodes.

- **H-bridge (DRV8833):** the datasheet's table applies. With one input high it drives: its output high, the other low. With both low it coasts: both outputs off, the motor turns freely. With both high it brakes: both outputs low.
- **Bridges with inputs of their own for direction, speed and sleep (the L298N and TB6612FNG boards):** in the L298N each output follows its own input; with both the same the motor brakes, and with ENA low both outputs are off. PWM on ENA is therefore fast decay and PWM on an input slow decay. In the TB6612FNG the bridge brakes while PWMA is low, and it coasts with both direction inputs low or STBY low. The chip pulls STBY to ground inside: left open, the driver sleeps. Without a logic supply the outputs of both are off.
- **PWM:** PWM on one input with the other low is fast decay; between the pulses the bridge is off. With the other high it is slow decay; between the pulses it brakes. In fast decay the motor's current falls to zero within each pause, as it does at analogWrite's hundreds of hertz on a small motor. Averaged, the current flows only for the bridge's share of the time, so the winding's resistance is taken over that share as the bridge's is. At half duty a lightly loaded motor therefore runs at half its full speed in slow decay and faster in fast decay. At tens of kilohertz the current keeps flowing through the diodes between the pulses; there fast decay is slower than the model says.
- **Bipolar bridge (L298N):** its switches drop a saturation voltage whatever the current, plus a resistance: 1.4 V + 1.15 Ω. That is the datasheet's typical 2.55 V at 1 A and 3.7 V at 2 A. MOSFET bridges (TB6612 0.5 Ω, DRV8833 0.36 Ω) have the resistance only.
- **Inputs:** a chip reads an input as high from its datasheet's V(IH) up: 2 V in the DRV8833, 2.3 V in the L298N, 0.7 of the logic supply in the TB6612. The PWM of a 3.3 V board therefore gives the motor the same share as a 5 V board's.
- **The driver's own protection:** in the DRV8833 a switch holds an output's current at 3.3 A; when that lasts 4 µs all switches of that H-bridge turn off, the load's current dies away through the body diodes back into the supply, and the bridge tries again after 1.35 ms. The other bridge goes on. A stalled motor therefore does not burn the chip; it is pushed in jerks by a bridge that tries hundreds of times a second. At a junction temperature of 160 °C in the DRV8833, 175 °C in the TB6612 and 150 °C in the L298N all outputs turn off, and they come back once it has cooled by 45 K in the DRV8833 and 20 K in the others. The L298's data sheet gives neither its shutdown temperature nor its hysteresis; these two are assumed. The DRV8833's four outputs are one die: what all of them lose warms the same junction, and the switches' resistance grows by 0.19 % per kelvin as it does (the data sheet's figure 4). The carrier board's thermal resistance to the air (88 K/W) and its heat capacity (0.42 J/K) are fitted to a carrier maker's trial at room temperature: 1.5 A in each of the two motors for about a minute, 1.2 to 1.3 A for as long as wanted. The TB6612 and the L298N do not look at their current. A bridge of bare MOSFETs has none of this: it burns when it gets too hot.

### Battery

```math
V = n\,\text{OCV}(\text{SoC}) - V_p - I\,R(\text{SoC}), \qquad
\frac{dV_p}{dt} = \frac{I R_p - V_p}{\tau}, \qquad
\frac{d\,\text{SoC}}{dt} = -\frac{I}{3600\,Q}
```

| Chemistry | OCV (0 / 20 / 50 / 100 % charge) | Cell resistance | Polarization (per cell $`R_p`$, $`\tau`$) |
| --- | --- | --- | --- |
| Alkaline | 0.90 / 1.20 / 1.30 / 1.60 V | 0.15 Ω | 0.25 Ω, 15 s |
| NiMH | 1.00 / 1.20 / 1.25 / 1.40 V | 0.03 Ω | 0.02 Ω, 30 s |
| Li-ion | 3.00 / 3.70 / 3.82 / 4.20 V | 0.05 Ω | 0.02 Ω, 30 s |
| LiFePO4 | 2.50 / 3.25 / 3.30 / 3.45 V | 0.03 Ω | 0.015 Ω, 30 s |

The resistance rises towards the end of the discharge: $`R = R_0\,[1 + 3(1-\text{SoC})^4]`$. Over the last 0.2 % the voltage falls linearly off the knee to zero (not in one step).

A cell's chemistry slows in the cold. Its resistance and its polarization resistance follow Arrhenius, a fifth of them (the contacts and current collectors) unchanged:

```math
R(T) = R_{25}\left[0.2 + 0.8\,e^{\frac{E_a}{R_g}\left(\frac{1}{T} - \frac{1}{298.15\,\text{K}}\right)}\right]
```

$`E_a`$ is 25 kJ/mol for lithium-ion, NiMH and coin cells, 30 kJ/mol for LiFePO4 and alkaline cells, 32 kJ/mol for zinc–carbon and 22 kJ/mol for lead–acid. An 18650's 50 mΩ is then 111 mΩ at 0 °C, 163 mΩ at −10 °C and 31 mΩ at 45 °C. The charge a cell can deliver also shrinks in the cold: a lithium-ion cell 92 % of it at 0 °C, 82 % at −10 °C and 70 % at −20 °C, an alkaline cell 70, 45 and 20 %. The part the cold holds back is the last of it, so a cold cell reads emptier and cuts sooner (an event says so), and gives the rest back as it warms. The temperature is the cell's own: its I²R heats it against what its weight holds (1 J/g·K) and, in a world, the heat network carries it. A 3 Ah cell under 7 A in a −10 °C room warms to 20 °C in five minutes, and its resistance falls from 163 to 57 mΩ. Every circuit part starts a run at the room's temperature.

A cell takes no more charge than it can store: a rechargeable one none once it is full, an alkaline, zinc–carbon or coin cell none at any time. All the power still pushed into it becomes heat inside it. In a step it warms by

```math
Q_\text{heat} = E_\text{chem} - \int V I\,dt - \Delta\left(\tfrac12 \frac{\tau}{R_p} V_p^2\right)
```

where $`E_\text{chem}`$ is the energy its charge gave up, and the last term is what its polarization holds and lets go as heat once the load is gone. The diagnosis tells of a cell being charged that cannot be recharged (`BATTERY_CHARGED`), of current still pushed into a full one (`BATTERY_OVERCHARGED`), and of a charging current above its limit (1C for lithium and NiMH, 0.4C for lead–acid).

### A computer's USB port

The port that feeds a board is a power switch in front of 5 V (the TPS2041B's data sheet). Up to 1 A only the resistance of the cable and the connector is seen; above it the switch holds the current at 1 A. A port that stays at its limit for 8 ms without a pause turns off, and the computer turns it on again 100 ms later (the time in Linux's hub driver). Current that flows back into the port is not held up. The switch's heat stays in the computer and is not booked to the board. The diagnosis tells of a port that turned off (`USB_PORT_OFF`), and of a lasting current above 0.5 A on boards without a fuse of their own. An Uno and a Nano are protected by their own 0.5 A fuse. USB 3 ports and chargers give more; for those, feed the board from a source at its 5V pin.

### 24 V outputs

The 24 V outputs of the PLC, the remote I/O module and the sensors of cylinders and power units only give current (PNP). On, an output is joined to its supply by 1 Ω; off, it is free, so several outputs may share one input. Into a short the current is held at 1.1 A, and the output turns off at 180 °C and tries again whenever it has cooled to 160 °C (ST's VNI8200XP; its heat path is the sheet's curve). An output that turns off lets a coil's current die 50 V under the supply: on 24 V its pin goes down to −26 V. The event is `output_off` and the finding `OUTPUT_OFF`; a lasting current above 0.5 A is told too. Outputs with `io_v=5` drive both ways, as a microcontroller's input needs. The remote I/O module's 0–10 V analog outputs give no more than 24 mA.

### USB-C rechargeable lithium battery

The electronics inside the pack are built from real devices:

```mermaid
flowchart LR
    USB["USB-C 5 V"] --> CHG["CC/CV charger"]
    CHG --> CELL["Cell(s)"]
    CELL --> REG["Regulated output<br/>(1.5 V AA only)"]
    REG --> OUT["Battery +"]
    CELL --> FET["Discharge and charge FETs<br/>+ body diodes"]
    FET --> NEG["Battery −"]
    BMS["Protection IC (DW01)"] -. "cuts / reconnects" .-> FET
```

| Protection | Threshold | Cuts | Reconnects |
| --- | --- | --- | --- |
| Over-discharge | cell < 2.4 V for 40 ms | the discharge FET (a charger's current still passes through its body diode) | only when a charger is connected |
| Over-charge | cell > 4.28 V for 80 ms | the charge FET (a load's current still passes through its body diode) | cell < 4.1 V, or a load drawing with the cell under 4.28 V |
| Over-current | > 3 A (single cell) / > 6 A (2S pack) for 10 ms | the discharge FET | retries after 1 s |

The delays are the chip's own (DW01A, typical): a spike of microseconds at a switching edge is neither a full nor an empty cell and cuts nothing.

The charger is a 4.2 V-per-cell converter limited to $`I_\text{charge}`$: constant current until the cell reaches 4.2 V, then constant voltage with a tapering current. An empty cell gets a tenth of that current first (up to 2.9 V a cell, 3 V with the step-up). The charge ends when the current has fallen to a tenth of its setting (with the step-up, a fifth, for 30 seconds); it begins again when a full cell falls below 4.05 V (4.0 V with the step-up).

What the converter draws from USB is the power it gives the cells and what it loses:

- **A single-cell pack (TP4056):** linear. It draws the same current that goes into the cell; the voltage between is heat. AA cells are charged each by itself, so four of them draw four times as much.
- **A pack of several cells (IP2326):** steps the 5 V up. It loses by 0.14 Ω at its input and the 20 mA it takes itself. For 8 V · 1 A it draws 1.7 A from USB, 94 % efficient; 92 % at 8 V · 1.5 A. With its input under 4.65 V it cuts its current back, and at 4.55 V it stands still.
- **The step-down of a 1.5 V AA:** loses I² · 0.35 Ω. A cell drawn at 1 A gives an eighth less charge than one drawn at 0.3 A (the 1863 and 2120 mAh measured of an XTAR AA). Its cell holds 0.7 Ah: the 2600 mWh written on it.

The batteries' USB-C input is a 5 V charger, not a computer's port.

### Parts at their own temperature

Every part runs at its own temperature: its body's in the world's heat network, its junction's or its winding's above that. A resistor follows its temperature coefficient, a diode's junction its saturation current's law, a cell its cold (above), a motor its winding's copper and its magnets.

- **LED:** its light falls as e^(−(Tj − 25 °C)/T0): T0 = 107 K for red AlInGaP, 62 K for amber, orange and yellow, 650 K for green InGaN, flat for blue and white. Its forward voltage drifts −1.8 mV/K (AlInGaP) or −2.0 mV/K (InGaN). Both are fitted to Broadcom's Moonstone curves (AV02-0129EN).
- **Ceramic capacitor:** its value by its class's typical curve (C0G flat; X7R and X5R within ±15 %; Y5V +22/−82 %; Z5U).
- **Aluminium electrolytic:** −18 % of its value and 7.5 times its ESR at −40 °C.
- **Microcontroller clock:** an Uno's ceramic resonator −36 ppm/K (±0.2 % over −20…80 °C); a Nano's AT-cut crystal Bechmann's cubic, within ±10 ppm; a tuning fork −0.034 ppm/K². Its millis() and its timers run with it, at its board's temperature.
- **Liquid-crystal display:** its response slows with its viscosity, Arrhenius at 0.4 eV: 4 times at 0 °C, 16 times at −20 °C (`DisplayResponseFactor`).

## Losses and failures

Every device reports its instantaneous power loss; the [heat network](03-heat.md) turns it into temperature. Devices driven beyond their ratings fail as real ones do: a resistor burns open, a MOSFET's gate oxide punches through, a lithium cell goes into thermal runaway, a cable melts. A failed device stays in the circuit in its new state (open / short).

## Validity range

The model's accuracy has been measured over the range below; the figures are from `CircuitAccuracyTests` and `AnalogSimulatorTests`, and those of time stepping are in the [Validation](../guide/12-validation.md) chapter too.

| Subject | Model | Measured | Outside the model |
| --- | --- | --- | --- |
| Circuit equations | MNA, Newton-Raphson for nonlinear parts; the whole world is one circuit | The same inputs give bit-identical results; loops of voltage sources are reported as a singular matrix | Distributed circuits: transmission lines, reflections, antenna effects (wires only through their copper resistance) |
| Time stepping | Trapezoidal rule, step from the local truncation error (0.2 ms at most in the app) | An RC charge (τ 1 ms) stays within 5.21 mV of the exponential (of 5 V); an RL current within 1.04 mA (of 1 A). A lossless LC tank keeps its amplitude at 1.0000 V over 100 periods; at 64 steps a period its period comes out 0.080 % long, the trapezoidal rule's (ωh)²/12: halving the step shrinks that error 3.99–4.00 times (second order). At the step the solver chooses for a swing (about 25 a period) it is 0.7 % long | Events faster than the step are not seen one by one: MHz clock edges, the ns transitions of a switching power stage (they enter through their average) |
| Semiconductors | Diode: Shockley, series resistance, breakdown; BJT: Ebers-Moll + Early effect; MOSFET: Shichman-Hodges (level 1) + body diode, with breakdown and the die's heating where its avalanche energy is given; saturation current with temperature | An LED's current as its resistor and forward voltage give, an NPN in saturation below 0.25 V, β 140–160 in the active region, a zener at 5.1–5.35 V | Short-channel effects, subthreshold conduction, stored charge (reverse recovery), manufacturers' detailed SPICE models |
| Potentiometer and inductor | Potentiometer: two resistances, its track a strip that gives its heat to the air; where it is hottest it burns through at 250 °C (a half, or the wiper, open). Inductor: inductance + winding resistance, warmed by I²·R, its copper's resistance rising as it warms (0.393 %/K), burnt open at 250 °C; given its saturation current its core saturates: a tenth of the inductance is gone at that current, a fifth is left at twice it | A 10 kΩ carbon track is at 55.0 °C at its rated 0.05 W, a 10 kΩ cermet one at 80.0 °C at 0.5 W; the track's temperature is that of a strip in 400 pieces. At four times their rated current inductors burn in 59.7–128.0 s, the closed form says 59.7–128.0 s. The current of a 100 µH inductor saturating at 12 V is ngspice-47's within two in ten thousand | A saturation current that falls as the core warms up, core loss |
| Relay | Coil: inductance + warming copper (75 K/W), pulling in and dropping out by its current; fault finding tells when it has more than 130 % of its rated voltage, and it burns at 225 °C. Contacts: travel, bounce, arc | Measured inside the coil of a relay of the same size: 26.6 K at its rated voltage, 45.6 K at one and a half times it; the model says 24.3 K and 50.2 K. Its pull-in voltage rises by 24 % from 20 °C to 80 °C, measured 22 % | The contacts' current warming the coil, turns that short as it burns |
| Pins | A board's, a module's and a gate's pin is protected as its chip's data sheet says: it conducts 0.6 V under the ground, and 0.6 V above its supply where it has a diode to it; one without conducts to the ground 1 V above its limit. A pin whose protection turns 0.25 W to heat burns | 12 V through 1 kΩ on a gate fed with 5 V: 6.27 mA (as by hand), within the 20 mA its sheet allows | A chip's latch-up; modules whose sheet gives no input limit or whose board's schematic was not found (OLED, GPS, MS5611, ADXL375, TMC2209) |
| Air-core coil, solenoid, electromagnet | Copper resistance (rising with its temperature) + inductance: that of the turns in air (Nagaoka), or of its iron circuit where that is more. In a world it is renewed every step for the gap and the current | The current is at 63 % after L/R (within 1 %); the inductance on the bench is the world's | The iron's hysteresis |
| Battery | OCV(SoC) curve, internal resistance, polarisation (RC), by chemistry; a chemistry that slows in the cold, ageing; charge it cannot store is heat | The voltage sags under load, the charge falls with the current. The chemical account of 16 ready batteries filled and emptied by pulses closes within 1 mJ | The falling charge efficiency and −ΔV of a NiMH cell nearing full, a lithium cell's voltage above 4.2 V when overcharged |
| Heater, Peltier and fan | Heater: a resistance of V²/P whose power becomes heat in its body, its heat path only its leads (30 K/W); Peltier: R plus the Seebeck EMF S·ΔT, pumping Qc = S·I·Tc − ½I²R − K·ΔT out of its cold face and giving Qc + P to its hot face; S, R, K and how much the resistance rises with temperature (0.45 %/K) from the datasheet's Vmax, Imax, ΔTmax, Qmax. Fan (cased, brushless, with its own driver): its rated current at its rated voltage (a load of V/I), its rated speed × V/V_rated from its starting voltage (45 % of rated) with its spin-up time; in the world a disc the size of its blades' ring blows out of its +Z face, its thrust the momentum of its rated airflow (2ρQ²/A), its slipstream cooling what is in front of it, the blades' power to the room and the rest of what it draws heating it; in a circuit alone the power of the same airflow is set apart too (`FanAirTests`: an 80 mm fan draws 1.80 W on 12 V, 1.37 W of it the air's) | A TEC1-12706 draws 5.8 A on 12 V and pumps 49 W at ΔT = 0; at 6.4 A it gives its Qmax of 50 W, and nothing at ΔT = 66 K; a 40 W cartridge out of its block passes 300 °C in 60 s in air; a 40 mm 5 V fan on 6.27 V turns 7519 rpm, draws 125.5 mA and blows 12.78 m³/h (its rating × V/5 V), and its jet leaves a 2 W resistor 30 mm over it at 42.73 K over the room (73.41 K in still air, 42.74 K in a draught of the jet's 6.92 m/s) | The fan's airflow at free delivery: no back pressure from a duct or a heatsink's fins; reversed it neither draws nor turns |
| Solenoid valve | Its coil a copper winding (V/I at 25 °C, +0.39 %/K, so it draws less as it warms; a time constant of 2 ms a watt, from IEC 60947-5-1's category DC-13), pulling in at 65 % of its rated current and letting go under 30 %; normally closed (NC) or open (NO). In the world its body is the seat in the passage it sits in: shut it holds the liquid, open the liquid passes through it as fast as the passage lets it | A 12 V NC valve in a 30 × 25 mm slot at the foot of a tank: shut it holds the water (none past it in 0.4 s); switched on its coil draws 254 mA (12 V on 48 Ω in a 20 °C room) and the tank drains through the slot with √h falling straight, Cd 0.539 (the particles' 0.53–0.55 for that slot, a sharp edge's 0.61 as they grow finer); on 5 V it stays shut | It lags by its coil's current (6 ms for 12 V 3 W), its plunger's own travel time is left out (a real one takes 10–50 ms); the passage's size, not the valve's own orifice, sets the flow |
| Liquid pump | Its rated current at its rated voltage; its impeller at V/V_rated of its speed from a third of its rated voltage. It draws the liquid round it and gives it out at its hose's end (a point in the world; without one, out of its top), as fast as its curve lifts it there: H₀·s² − (H₀/Q₀²)·Q² = Δz + v²/2g, from its maximum flow Q₀ and shut-off head H₀, both scaling with its speed s; what it gives the liquid, ρgQ(Δz + v²/2g), goes to the liquids in the energy ledger, the rest heats it | A 12 V pump (240 L/h, 3 m) in a tank of water, its hose's end 0.5 m up: 3.654 L/min against 0.468 m, on its curve at 0.995 of its speed (the wires' drop), 61.0 mL out in a second as that flow gives; 398 mA; over its shut-off head, or dry, it gives nothing; the books close to 0.2 % | The hose is not simulated (no water in it, no friction in it); the current does not follow the load |
| Failures | A part driven beyond its limits fails and stays in the circuit open or shorted | An overloaded resistor goes open, an LED without a resistor burns out | Wear and ageing within the ratings: a part fails only beyond its limits |
