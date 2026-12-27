# Rigid bodies and contact

Every object in the world is a rigid body: a position at its centre of mass, an orientation (unit quaternion), linear and angular velocity, a mass and principal moments of inertia. Servo horns and motor shafts are separate small rotors hinged to their body.

## Equations of motion

```math
m\,\dot{\mathbf{v}} = \mathbf{F}, \qquad
I\,\dot{\boldsymbol{\omega}} + \boldsymbol{\omega} \times (I\boldsymbol{\omega}) = \boldsymbol{\tau}
```

Forces: gravity, contacts, joints, [air](04-aerodynamics.md) (drag, wings, propellers), [gas thrust](05-gas-and-rockets.md), cables (as ropes), environment force fields (wind, fans, magnets).

## Integration

Each physics step (1 ms) is split into fixed sub-steps. Each sub-step uses semi-implicit (symplectic) Euler with the gyroscopic term solved implicitly, so a fast-spinning propeller or wheel does not gain energy and drift. The gyroscopic term only turns the spin (ω·(ω × Iω) = 0), but the implicit step bleeds a tumbling body's energy off as it turns it; the step's direction is kept and its size put back to the energy ½ωᵀIω it had, so a body tumbling free keeps its energy (a plate spun about its middle axis flips over and over and keeps it to a billionth). Its orientation turns by exactly ω·h each sub-step, as its joints' arms and the energy ledger take it (the first-order quaternion step turned it 2·atan(ω·h/2): 0.93 rad of the 1 rad due at 2000 rad/s in a 0.5 ms sub-step):

```math
\mathbf{v}_{n+1} = \mathbf{v}_n + h\,\frac{\mathbf{F}}{m}, \qquad
\mathbf{x}_{n+1} = \mathbf{x}_n + h\,\mathbf{v}_{n+1}, \qquad
q_{n+1} = \operatorname{normalize}\!\left(q_n + \tfrac{h}{2}\,\boldsymbol{\omega}_{n+1} \otimes q_n\right)
```

Thin, fast bodies (a propeller blade, a falling bullet-like part) get more sub-steps (continuous collision detection), so they cannot pass through something in one step.

**Multi-rate steps.** The bodies are grouped into islands that cannot meet within the step: joined by a joint, a weld, a tether or a coupling, or by bounds that could touch (each body's grown by how far it can go in the step). Each island takes the sub-step its most demanding body needs: a flexible body's pieces their own swing's (a steel ruler about 30 µs), the rest of the world the scene's 0.5 ms. The islands of one rate step together while the others are held still, as sleeping bodies are, since they share nothing to push. Each rate keeps its own contacts' warm start, and the slowest rate goes first. The order is fixed, so the same world gives the same result on every run and every machine. While a kinematic body moves, every body takes the finest sub-step. The flexible bodies' template runs 2 s in 6.0 s instead of 13.6 s, its bodies within 0.9 mm of where one rate leaves them.

**Adaptive steps.** With the step set to "Adaptive" in the world's settings, each body takes the substep its own error estimate allows. The estimate is measured from the body's motion: its acceleration over the step, a, and how much that changed from the step before, ȧ. Semi-implicit Euler moves a body by its velocity at the substep's end, so its position runs ahead by ½·h·|a| a second. It takes the acceleration as constant over the substep, so its velocity misses ½·h²·|ȧ| each substep, which comes to ¼·h·|ȧ| of position in a second. Their sum (its turning's added at its radius) is the error the tolerance bounds: the position error the body gathers in a second (mm/s). Above the tolerance, the next step's substep shrinks at once by the ratio (down to 20 µs); under half of it, it grows by the ratio (at most twice); between, it stays. The estimate is measured after the step is taken, and no step is solved twice: an impact is met at the substep the body had, and the steps after it are finer. It is taken over the whole step, where the solver's small scatter between substeps averages out; measured from one substep to the next it grows as 1/h and would shrink the step for nothing.

A body that touches something, is near the ground or a fixed body, or is joined by a joint, a weld, a wire or a coupling takes at most the fixed 0.5 ms. Contacts and joints are springs tuned to that step, and a longer one makes them softer (at 1 ms a box on a 20° steel ramp slid a fifth as far). Only bodies in free flight take longer substeps. The bodies' substeps are the multi-rate islands'. The default tolerance is 3 mm/s: a body falling freely under 1 g gathers 2.45 mm/s at 0.5 ms, so it keeps the fixed step. The same world gives the same result on every run. The default step is "Fixed".

**Longer steps while nothing changes.** In the fast mode, or with `sim.mode`'s `longer_steps`, an island whose contacts, holds and drives have stayed as they are for four steps takes one sub-step of 1 ms instead of two of 0.5 ms; the first change brings the usual ones back at once. Its contacts and joints keep the stiffness of the usual step, so what rests does not move when the step changes. A driven car's bodies cost about two thirds. Its place after a drive is off by up to twice what the usual step's is: 1 to 3.4 mm a metre against 0.6 to 1.8, measured against a step of 0.0625 ms. A block of PTFE down a steel ramp of 35° goes 956.6 mm in 0.6 s against 955.8, a rolling ball the same 701.8 mm. In the accurate mode it is off.

Measured:

- A body falling freely for 0.5 s is off by 1.23 mm at 3 mm/s and by 0.13 mm at 0.3 mm/s (53 µs), where 1.5 and 0.15 mm are allowed.
- A free box without gravity takes 135 substeps a second at 10 ms steps instead of 2000, and ends exactly where it should.
- A steel ball dropped from 0.5 m bounces the same 423.1 mm as at the fixed step; after the impact its substep falls to 20 µs, then returns to 0.5 ms.
- A 30° pendulum's period is within 0.01 % of theory.
- The pendulum and servo arm templates end 2 s within 0.16 and 0.05 mm of where the fixed step leaves them. At the default tolerance they take 7619 and 6656 substeps instead of 4000: the error their jointed bodies gather at 0.5 ms is above 3 mm/s.

## Contacts and joints: soft sequential impulses

Contacts and joints are velocity-level constraints solved with Catto's "soft step". The impulse of a constraint:

```math
\lambda = -\,m_\text{eff}\,\big(J\mathbf{v} + \beta\,C/h\big)\,\gamma, \qquad m_\text{eff} = \left(J M^{-1} J^\top\right)^{-1}
```

$`C`$ is the constraint error (penetration depth, joint drift), $`\beta`$ the soft position correction and $`\gamma`$ the softness. The constraints are swept 4 times in Gauss-Seidel order, then 2 relax passes follow; the previous step's impulses are the starting point (warm starting). Since the relaxation comes after the positions have moved, the joints' anchor arms and a hinge's axes are turned with their bodies first: the relaxation is solved where the anchors are now. Solved with the arms of the step's start, every joint lost energy and angular momentum: a frictionless double pendulum lost half its swing energy in 20 s. The solve with bias aims a joint's point where its anchors will be at the sub-step's end: an arm turns on its arc, R(ω·h)·r, while the centre of mass goes straight, and the push that bends the anchors onto their arcs is held rigidly, outside the soft step's give. Aimed along the tangent, an unbalanced rotor's anchor left the axis outward every sub-step and the relaxation took the radial part of its speed back: a disc with its centre of mass 1 mm off a frictionless hinge lost 18 % of its energy in a second at 500 rad/s and 81 % at 2000 (the soft joint also opened 1.8 mm under the rotor's own turning). It keeps it to 0.001 % now.

| Constraint | What it does |
| --- | --- |
| Contact (normal) | Prevents penetration: acts like a stiff, heavily damped spring from the first micrometre (no dead band), so the pressed side of a tilted interface pushes back. A corner's depth is measured against the face of the other body that it faces. Two surfaces coming together may close exactly the gap between them by the substep's end; two bodies with nothing else about them bounce where they meet, so a falling ball turns back on the floor and not above it. In a crowd the speed of approach is held beforehand to the gap of the next substep, so that bodies do not run into each other. Restitution from the material pair |
| Friction | Coulomb cone: $`\lvert \lambda_t \rvert \le \mu\,\lambda_n`$, separate static and kinetic $`\mu`$. A contact slipping slower than 5 mm/s at the start of the step sticks ($`\mu_s`$); the velocity the step's own forces add (gravity along a slope, a push) does not change that, static friction cancels it |
| Rolling resistance | Tyres, balls: $`\tau \le c_{rr}\,r\,\lambda_n`$ |
| Fixed joint | Two bodies as one (screws, glue) |
| Hinge | Rotation about one axis; limits, drives (position: PD, speed: motor) |
| Slider | Translation along one axis |
| Ball | Anchors coincide, rotation free |

A joint breaks when its design force is exceeded; the event is written to the **Events** tab.

### Contact patches

Where a flat face touches a flat face (a box dropped on the floor, a box resting on a table), the patch's points are solved as one system: $`K\,\Delta\lambda = -(v_n + \text{bias})`$, with $`K = J M^{-1} J^\top`$ over the patch's points. Four coplanar points hold three directions only ($`K`$ is singular); the least-squares, least-norm solution (its pseudo-inverse, by Jacobi's eigenvalue method) shares a symmetric load evenly. Points that would have to pull let go together and the rest are solved again (an active set). The patch's soft-step mode is chosen once, from its mean separation. Friction is solved at each point after the normal impulses have settled, and the bounce is given the same way, together.

Solved point by point, the first corner stopped the whole box by itself for an instant and tipped it, and each corner's friction pushed against the tip. A 10 cm box dropped flat from 1 m left the floor sliding sideways at 0.14 m/s and turning at 0.17 rad/s, and came to rest 85 mm from where it fell. Solved together, its sideways speed and spin stay at 10⁻¹², and it rests where it fell (at 0°, at 45°, and on another face). Only truly flat patches are solved together (one normal, points spread apart, gaps within 10 µm); a tilted part, or a flexible body's light piece half in contact, is solved point by point as before.

The corners carry the load; the friction acts over the face. An evenly pressed face turning about its normal is braked by $`M = \mu N \bar r`$, with $`\bar r`$ the mean distance of the face from its middle: 2/3 of a disc's radius, 0.54 of a square's half diagonal, half of a line's half length. Rubbing at the corners, a 60 mm steel block spinning at 10 rad/s on wood stopped after 8.2°; it takes 15.3°. Each corner's friction, in the cone of its own load, is applied that much nearer the middle of the load, so a straight slide and the load's share between the corners are unchanged. A table's feet or a tube's rim rub where they stand (`FaceFrictionTests`).

### A part at rest on rough ground

Where the points a part stands on face different ways (a box on rough ground, a block across two plates that lean a little), they can push against each other: forces along the line between them that add up to nothing. Each point is pushed out of its own depth along its own normal, and a rigid part can follow that only by such a pair; the pair moves nothing, so nothing took it back, and it grew with every substep. A 0.25 kg box on mud pushed with 3 N at each corner at a 500 µs step and with 102 N at 100 µs; its motion was right, the forces and the stress in it were not. At the end of a substep the part of the forces that cancels out is taken from the points that do not slide: between two points what acts along their line, among three or more what is left in their plane once the total push and turn are shared out by least squares. What remains is the least that holds the part as it is held; no point pulls, and none leaves its friction cone. Points whose normals are more than 20° apart (a groove, a ring on a pin) grip, and keep what they squeeze with.

- The same box's hardest point carries 1.235 N at every step (it weighs 2.453 N).
- A rubber block across two leaning plates pushes each sideways with at most 1 % of what it carries; it used 96 % (`SelfStressTests`, 30 random blocks).

### A blow on a jointed part

A part held by a joint takes a blow with what holds it. In a substep with a blow, the contacts and the joints are solved in turn until nothing changes (60 rounds at most): first in the solve that moves the bodies, then in the rigid one that leaves their speeds, and last in the bounce, where the struck points are thrown back at $`v_n' = -e\,v_n`$. Where a contact pushes almost straight into a joint, the two give the push back to each other and ordinary passes do not settle it; the rounds are sped up as a conjugate gradient is (Silcowitz, Niebe and Erleben 2010). The blow's impulse is kept out of what the next substep starts from.

- A steel bar on a hinge leaves a fixed block at 0.920 of the speed it came with (e = 0.92; wood 0.500, rubber 0.800), its hinge opens by 0.04 µm, and all the energy gone is in the faces that met (`JointedBlowTests`). Taking the blow as a free part first and pulled back by its hinge after, it left at 0.64, and four fifths of the heat were booked to the hinge.
- A pin nine tenths of whose push goes into its axle stops in the substep it meets a slanted face; it took six milliseconds.
- A chain running over a pulley opens its pins by 0.07 mm, and by 0.17 mm as its end whips off (1.1 mm before).
- The contact and joint forces on a part add up to its mass × acceleration within a millionth: each push is counted along the way it had when it was given (`BodyLoadsTests`).

Small parts touch as large ones do. Two convex bodies in each other part by their shortest way: moved out along the way known, they turn to the one their nearest points show for as long as it is shorter. A part with no corner over the face it rests on (a pin wider than its pallet) touches where the two faces cross.

### A heavy load on a light part

The contacts on both sides of a light part holding up a heavy load (a 10 g block under 10 kg, a shim under a machine's foot) are solved as one system each pass, their normals and their friction. Solved patch by patch, a contact's give under load was the soft step's: its effective mass × ω². That effective mass was the light part's, whatever it carried. A load a thousand times the block's mass sank 1.08 mm into it at rest, one 100 000 times 20 mm, and the block 12.6 mm into the floor. Solved together ($`K = J M^{-1} J^\top`$ over all their rows), each contact is as stiff as what it holds back, and the load's weight on the block and the block's on the floor balance through $`K`$. A stack's rows are rigid, and a pressed-in point is pushed out at the soft step's rate. Softness given back row by row left an impulse a few per cent of the load's on the light block, which threw it. A stack is the flat patches and single points round a part whose heaviest moving neighbour is ten times its mass or more (up to 16 points). The points that would have to pull let go one at a time, the hardest pulling first, and one that closes again is taken back. A face whose friction would leave its cone slides: its friction is held at the cone's edge against its slip, the most overloaded face first, and the rest is solved again. A load up to a thousand times its plate's mass then stops with the plate that slides under it, after v²/2μg (`LoadOnPlateTests`); solved point by point there, one 70 times as heavy slid on and left it. At every ratio from 1:1 to 100 000:1 the load rests within a few micrometres (`MassRatioContactTests`).

Where the heavy load is a force rather than a body (a clamp, a press, a gripper, a magnet) the part's contacts are solved the same way, together and rigidly. A contact's softness is a spring of 480 Hz on the mass it sees: it keeps tall stacks from swaying, but it let a 3 g part sink 2.7 mm under 100 N and go through the floor under 1000 N. The part now stays on the surface under both (`PressedContactTests`). A force from outside, a slide's motor's too, is followed from face to face the way it pushes; a part pressed through joints is known by the load its face has carried for a while. The limit is 50 times the part's weight (`PhysicsScene.HeavyLoad`); below it a contact at rest gives by some 50 µm at most. Parts built more than 20 µm into each other are still parted gently: a load held firmly while they part would grow until one of them broke.

Parts drawn into each other (a shaft in its bush, a nut on its screw) are no heavy load: where two of their faces push from opposite sides, or they are deeper in each other than twice what their push sinks them by, they keep the soft contact. Held without give, the two faces asked each other for pushes without end; in the ready Z axis the coupling and the screw pushed with 2.7 MN for a step, and the largest force between two of its parts is 0.6 kN now.

### Gear trains

Gear, belt and screw couplings are constraints that tie joints' speeds by a ratio. Rigid couplings joined through a body (a gear train, a gearbox's stages) are solved together as one system of equations each pass. The system's matrix $`K = J M^{-1} J^T`$ is banded in the train's order; it is factored once a substep (banded Cholesky) and solved in linear time each pass.

Solved one by one, each coupling gave under load like a spring only as stiff as its own gear's inertia. In a hundred-gear train the last gear fell 12 % of its turn behind in two seconds. Solved together, each coupling is as stiff as the whole train it holds: the speeds keep their ratios exactly, and the load reaches the motor through the product of the meshes' efficiencies. Couplings with play (backlash) or stretch are solved on their own. A servo's gear play is its `backlash` setting (degrees). Inside the play the horn turns free of the gears, on its bearing's friction alone; the last gear closes the play at the motor's free speed, and once it meets either flank the drive reaches the horn as before. So a servo commanded back turns its horn later by the play over the gear's speed (SG90, 4°: 4.1 ms). Its feedback being on the horn, the play leaves no standing error.

A rigid coupling (no play, no stretch) is held without the soft step's give, its error mended at the soft step's rate. It turns a joint's child and leans on its parent, the carrier: a wheel's gear drive leans on the steering knuckle the wheel turns in. Where joints hold the carrier in a chain, the carrier's share of the coupling's row is taken through the chain, $`J M^{-1} J^\top - y^\top y`$ with $`L\,y = C`$ ($`L`$ the chain's banded factor, $`C`$ what a unit of the lean asks of the chain's rows), and what each pass leans on it is handed on through the joints at the pass's end. With the soft step's give a coupling was a spring of its lightest part's inertia × ω²: a belt from a servo horn to a 2.5 g steering knuckle that a tyre pulls back with 1 mN·m let the knuckle stand 4.8° from the horn. It stands within 0.01° now, and a geared wheel's knuckle does not turn about the axle its hinge holds (`CouplingTests`).

**Joints at rest.** A hinge or a slider that stands still where something holds it (its drive asking for no speed, its stop, its friction) rides with the body it hangs on as one rigid body, and is let go the step its load passes what holds it. Joints that cannot move without each other stand or go as one train: those a gear, a belt or a screw ties, and those that turn the same rigid parts about one line (a motor's shaft and the hinge drawn for the piece fixed on it). A train stands while there are pulls its meshes can pass that leave every joint's load within what holds that joint: a rigid mesh passes any pull, one with play only at a touching flank and only that flank's push, a stretched belt what its stretch gives, and a mesh that passes a share $`\eta`$ of the power holds $`(1/\eta - 1)`$ of its pull itself (a fine screw holds its nut). A drive that is a damper toward a speed pushes at rest with that speed's torque: a servo short of its place, pushing with less than its gears' friction, stands. What the ground gives a part is not a load of the part's: the ground's pushes on four wheels are not determined one by one, and held they settle at a self-balanced pattern that is gone the moment a wheel may turn. So a train with a part on something that cannot move stands, once the solver has brought it to rest, until something other than the ground changes (a joint's load without the ground's part, what all but the ground ask of its body, what holds it, a drive's push); then it is let go and solved. A train let go that did not move is taken again after twice the wait, from 50 ms up to 3.2 s.

**A drive that can turn nothing.** A drive between two parts of one rigid body turns nothing and still pushes: a drive that holds a speed with its most, a damper or a spring with that speed's or that place's torque. A motor whose wheel is fixed to its own housing therefore sees its load and draws its stall current.

**A motor's rotor.** A DC motor's circuit model runs its rotor a step on under the load its shaft took the step before; the bodies then solve the step with the rotor in it, as an inertia that turns with the shaft's joint: $`J_r N^2`$ at the output of a gear of ratio $`N`$, whose loss is friction on that shaft. It has no place among the bodies and carries no spin round with them. Left alone it would end the step where the circuit took it without that load; what the shaft moves takes its share, the two end at one speed, and that speed and the torque that passed go back to the circuit model. Motor and load therefore speed up and stop as one inertia whatever the share of each: a gearless 130 motor with twelve times its rotor's inertia on the shaft follows the one-inertia model within 0.05 % of its end speed, a geared one within 0.2 %. A run begins with each motor's model where its shaft is.

**A hobby servo.** A geared motor under proportional control of its horn's angle: no drive inside a dead band of 1°, full drive 4° out, along the motor's torque–speed line. Its gears' friction is what its no-load current says, half of it there at any speed and half growing with speed (as the DC motor's model splits it), so its free speed is the datasheet's and at the dead band's edge the drive still beats the friction: unloaded, the horn ends inside the dead band, the motor off and the servo at its idle current. When a damper drive is switched off or turned round, the joint's own rows (drive, friction, damping) start afresh: the impulses kept from the substep before were for the drive as it was told then.

**A servo on a weak supply.** Its motor's current goes with the voltage it is given, as a winding's does, so behind a resistor the two meet where a divider puts them: the servo turns slower and stalls at less. Its electronics let go between 3 V and 2.5 V. Where the supply cannot give what the motor took, the motor is left without drive until that work is paid for, and the horn twitches. A servo therefore never gives a mechanism more than it took from the circuit: an arm pressed on the floor on four AA cells behind 8 Ω ends where a stiff supply puts it; behind 200 Ω it turns 5° in the first second, 17 mJ of the 49 mJ taken.

### Joint chains

The rigid rows of joints joined through their bodies (a robot's arm, a chain of links, a weight hanging from light links) are also solved as one system each pass: the rows that hold the anchors together and the turns a hinge or a fixed joint forbids. Limits, drives, springs and friction stay rows of their own. The rows are ordered along the chain (Cuthill–McKee), so $`K = J M^{-1} J^T`$ is banded; it is factored once a substep and again after the arms turn before the relaxation, and solved in linear time each pass. Joints that are a flexible body's material (hard points) are solved one by one as before. A chained hinge's limit, drive and spring are plain rows: the chain holds its point each pass.

Solved one by one, a joint's give under load was the soft step's stiffness: the light link's effective mass × ω². However heavy the load, that set the give. A weight a thousand times two 10 g links' mass opened their hinges 8.8 mm, more passes did not change it, and 17 000 times broke the solver. Solved together, each joint is as stiff as the whole chain it holds back. The hinges open 0.004 mm at every ratio from 1:1 to 100 000:1, and the thousand-times weight let go from 60° loses 0.26 % of its swing's energy in 2 s (one by one: 18 mm and 82 %).

A closed loop (a parallelogram linkage, a delta robot's arms) holds some directions twice, so its system is singular there. The factor leaves out each row the rows before it already hold; the rest hold it. It judges this on the geometry, not the masses (every body of unit mass with its own radii of gyration): a shaft's second bearing off its first's axis by a thousandth of their spacing still counts as on it. Judged with the masses, a light link's row under a heavy weight would look like a repeat too, and a second bearing a few micrometres off would be kept and bind the shaft as misaligned bearings do (a driven pinion slowed 3.5 %). A 10 kg bar carried on two 10 g cranks swings as a parallelogram: the hinges open 0.007 mm, the bar stays level, and 0.1 % of the energy goes (one by one: 3.8 mm and 21 %).

A parallelogram, or any linkage whose shortest and longest links are together as long as the other two, comes onto one line twice a turn. There its last pin holds nothing the other pins do not, and a little off the line it asks for a push without bound to mend an opening without importance. While the links are within a few substeps of the line the pin's weak direction is let go, and the linkage passes on its own speed. Around the line the pin's opening is how far the linkage is off its way times a lever that falls to nothing at the line. Were the opening held, the way off would grow without bound; so it shrinks and grows with the lever, and away from the line it is mended within a part of a turn. A parallelogram going crossed, its links turning against each other, turns the same way: let go at 30 to 550 rad/s, after 1.5 s its energy is within 0.2 %.

### A chain resting on contacts

In a hoist's chain over its pulley each link is pressed on the pulley by the chain's pull and not by its own weight: hundreds of times as hard when 5 kg hang from 3 g links. Solved in turn, the contacts and the joints both gave as the link's small mass lets them: the hinges opened by 0.5 mm under half a kilogram, and under 5 kg the numbers went invalid. Under a heavy load all the contacts of one set of joined bodies are one system, and push the bodies as their joints let them move:

```math
K = J M^{-1} J^\top - C^\top \left(G M^{-1} G^\top\right)^{-1} C
```

with $`J`$ the contacts' rows, $`G`$ the joints' and $`C`$ their coupling through the bodies they share; the inverse is the chain's own banded factor. Each solve's change is handed on through the joints at once, and the joints hold what the contacts push without giving. A part that 50 times its weight hangs from is solved so from its first touch, before its load has shown. Links a load pulls straight swing like the beads of a string ($`\omega^2 = \sum F r / I`$, 4000 rad/s under 5 kg); such a chain takes the substep its swing needs.

- A chain with 0.5, 5 and 50 kg on each end (up to 17,000 times a link): its hinges open by 29 µm at most at rest, and the pulley carries the whole weight (982.2 N of 982.0). Loads of 0.5 and 5 kg that drop 5 mm and come to rest with a jerk hold too.
- On a fixed drum a steel chain holds four to one without sliding; one that slides goes down at what the belt equation ($`T_2/T_1 = e^{\mu\pi}`$) leaves, within 2 % (`ChainOverPulleyTests`).
- In 400 random hinged chains and pendulums the widest opening is 0.55 mm (`RandomLabTests`).

A set of joints that a gear or a belt couples is not solved so: the chain's system holds no coupling, and contacts solved through the joints turned the part the coupling held. Its contacts are under a heavy load only as a single part's are, by what they have carried for a while. A 1:20 car of 3.9 N, one shaft turning all four wheels and its two knuckles steered by belts from a servo horn, turns on its four wheels: in a tight turn no wheel carries more than 8.9 N (one shaft makes the wheels scrub and skip there), the knuckles stay within 0.011° of the horn and the car keeps 1.5 m/s. Solved through the joints its wheels were pressed with 30 to 59 N and the car slowed to 0.3 to 0.85 m/s (`SteeredCarTests`).
- Limit: a chain that carries less than 50 times its links stays with the soft step and opens by up to 0.1 mm. In a scene whose substep is fixed at 100 µs by hand, 100 kg dropping onto 3 g links cannot be solved.

### Islands

Bodies that move are joined into islands by every contact, joint and coupling between them; a body that does not move (static, kinematic, asleep) joins nothing, as it takes no impulse. Islands share no moving body, so each one's constraints are swept on their own, in their order in the whole list, and the islands side by side on several cores: the result is exactly that of sweeping everything together. Two robots on one floor are two islands. Run a hundred times, the same scene (towers toppling in islands, cables and water poured into a glass side by side on the cores) ends in the same whole state every time, bit for bit.

Before two solids are tested face by face, a pair whose bounding boxes overlap is first checked for a gap with the Gilbert-Johnson-Keerthi algorithm on their support functions: once its lower bound on the gap passes the contact margin no contact can come of the pair. The proved gap is remembered with the second body's pose in the first one's frame; while the bodies move less than that, relative to each other, the pair is not tested again.

### Sleep

An island that something holds and that stays slower than 2 mm/s for 0.4 s sleeps: it is left out of the solve and does not move. An island with a driven joint, a wheel or a propeller never sleeps. A sleeper remembers what it rests by: the place, the shape, the material and the belt speed of the bodies it touches, the ground under it, its own locks and mass, and the joints, ropes and gears that hold it. When one of these changes (a support moves by more than 20 µm, a mass by more than 1 %), when a force acts on it or a moving body reaches it, it wakes, and with it the whole pile it fell asleep in.

- A box whose shelf, joint, rope or lock is taken away falls freely from that moment: 1.23 m in half a second.
- When the top one of three boxes asleep on a spring is taken off, the plate rises 3.92 mm, and when it grows three times as heavy the plate sinks 7.85 mm: what the spring gives (`SleepWakeTests`).

### Welded parts: one rigid body

A soft constraint is as stiff as the bodies it joins are heavy. A chain between a heavy body and a light part, such as a 400 g airframe → a 6 g wire leg → a 10 g wheel, is therefore far softer than real steel: the wheel toes in by degrees under load. So **unbreakable fixed bonds** (fixed joints with no break force or fastening set, shell walls, screwed lids) are not solved as separate constraints. Every step, the parts they join are gathered into one rigid body:

```math
M = \sum m_i, \qquad \mathbf{x}_G = \frac{\sum m_i \mathbf{x}_i}{M}, \qquad I_G = \sum \Big( R_i I_i R_i^\top + m_i \big(\lVert\mathbf{d}_i\rVert^2 E - \mathbf{d}_i\mathbf{d}_i^\top\big) \Big), \quad \mathbf{d}_i = \mathbf{x}_i - \mathbf{x}_G
```

- **The group's velocity** comes from the parts' momentum and angular momentum, so nothing done to a part between steps (a launch, a push) is lost.
- **Forces:** forces and torques on any part (gravity, drag, wings, propellers, motors) are summed onto the group, which is integrated as one body with its full inertia tensor and an implicit gyroscopic term.
- **Contacts and joints:** each part still collides with its own shape. Contacts, and joints to other bodies, act on the group with arms from its centre of mass.
- **Internal loads:** what the welds inside a group carry comes from inverse dynamics. For the parts on one side of a weld, the change of momentum over the step minus every outside impulse (applied, contact, other joints) is the weld's load. Recordings, strain readings and the render's FEM loads use these values.

**A group lasts from step to step.** While the welds are the same ones between the same parts, the group is kept. While nothing has touched any of its parts since the group last placed them (pose, velocity, mass and inertia, compared to the last bit), it goes on from its own pose and velocity and gathers nothing. Its inertia is held in its own axes and turned to the world once a substep, $I_G = R\,I_{\text{group}}\,R^\top$, in place of the sum over the parts above. A part that anything moved, pushed or changed between two steps has the group gathered from its parts again, so the first point still holds. The tree of welds along which the internal loads are summed is found when the group is made (breadth first from the heaviest part; a weld closing a loop is left out and carries no load).

In a body of 364 parts fixed together these three (gathering the group, its inertia, its welds' loads) took 0.32 s of every half second simulated, the loads' share growing with the square of the parts; they take 0.11 s. In a group of 201 parts at rest every weld carries the weight beyond it to 0.03 %.

Validation: a 0.5 kg part welded on a block makes its weld carry 4.905 N (0.5 × 9.81). A 0.2 kg cantilever with its centre 0.1 m out gives a weld moment of 0.196 N·m (expected 0.1962). In a chain shoved with 2 N at its light end, the parts turn less than 10⁻⁶ degrees relative to each other. Breakable fastenings (screws, glue) stay ordinary joints, because their failure is tested against the joint's own force.

### Cables: action and reaction

Cables are ropes with mass. A cable resting against a body pushes it: the correction the wire receives, $`m\,\Delta x/h^2`$, is applied to the body equal and opposite. In earlier versions the contact was one-way: a wire pulled on its plugs while the body it rested on felt nothing, which lifted a resting quad off the floor before its motors ran. A cable with both plugs on the same rigid body still rests on it (for its shape), but the forces between them are internal: its pull on the plugs and its push on the frame cancel, so neither is applied. If they were, the difference between a lagging, filtered plug tension and an instant contact push would kick the frame. Propeller discs are not solid to cables, because the disc is only the volume the blades sweep. A wire in a real prop disc would be cut; that is not modelled yet.

### The start of a run

When Run is pressed everything starts where it stands. A free part placed into the floor (an Arduino placed by its board's underside, its solder pins 2.9 mm into the floor), or a group of parts joined only to each other, is set on the floor before the first step. A group is lifted whole by its deepest point, so its joints keep their shape. A group held by a static part or joined to the world stays where it is. Otherwise the floor would throw the part up in the first steps and the cables plugged into it would swing for seconds. The cables are settled for up to 1500 steps before the first step; a cable that has come to rest ends its settling early, so a jumper lying still is asleep at once. The settling's last fifth is damped near critical (15/s): a hanging jumper's slowest swing is 1 to 2 Hz, and stronger damping turns its sag into a half-second creep.

### Natural frequencies and the resonance warning

The mechanism is linearised where it stands, in its joints' free coordinates (a hinge's angle, a slider's travel, a ball joint's three turns): $`M\,\ddot q + K\,q = 0`$. $`M`$ is the bodies' mass and world inertia through the joints' Jacobians; $`K`$ is the joints' springs, their position drives, a hobby servo's position loop (its stall torque across its band) and gravity's curvature. The generalised symmetric eigenproblem is solved through $`M`$'s Cholesky factor and Jacobi rotations. A double pendulum's two modes match the closed forms and a mass on a spring $`\sqrt{k/m}/2\pi`$; the solver swings the pendulum at the frequency found. A motor's shaft (once a turn), its rotor behind a gearbox, and a propeller's turning and blade passing raise `resonance_near` when they come within 10 % of a natural frequency or pass over it within a step; it is armed again 15 % away. The modes are found again once a second while something turns. Trees held by a static part or the world count; a free-floating mechanism, a joint closing a loop and gear couplings do not.

### Cable stretch and breaking

A cut wire is never quite straight, and its strands settle into one another. Pulled, it first straightens: 0.5 % of its length, at its own rope's soft stiffness. Then the copper carries the pull. The straight wire's axial stiffness is the copper's E·A (38.1 kN at 22 AWG). The copper starts to flow at its yield strength, hardens to its tensile strength with the square root of its permanent stretch, and breaks at its elongation at break. The values are annealed copper's from the shared material table: 117 GPa, 70 and 220 MPa, 45 %. Annealed strands are ductile and share the pull to the end, so the conductor holds its copper's whole strength. Against a published value: soft 22 AWG 7/30 wire breaks at 17.2 lb at least, 215 MPa on its copper; the model gives 220 MPa.

Once the wire is straight, the copper's pull is the rigid solver's. The wire is solved between its two plugs as a one-sided (pull-only) implicit spring: its length where the curl is straight, its stiffness E·A over the wire's length, its pull at most the flow force at the time and what the plug holds. So a thin wire holding a heavy load and a thick wire pulling a light part are both solved stably. A slack wire gives the solver nothing: it joins no islands and does not count as holding a falling part up. Where the wire wraps around a part (the part inside its bend), its path runs through those points and each plug is pulled towards where its side wraps, as over a pulley. The wire's flow is worked out from where it is at every step (a return mapping). The permanent stretch stays: unloaded, the wire shortens only by its elastic part, and its rope is that much longer.

A plug pulled harder than it holds (a Dupont plug at 3.5 N) slides out of its socket, held with that force, and is out after 4 mm. A jerk with less energy in it than the work of that force over 4 mm (14 mJ) moves the plug but does not take it out. A soldered end does not; the wire breaks there. A wire stretched to its elongation at break breaks at the plug pulled hardest, lets go of it and opens its circuit (`cable_broken`). A 24 AWG jumper's plug comes out long before its copper is strained; a 36 AWG wire on the same plug breaks first (2.8 N).

A sudden load pulls far harder than a steady one. A 2 kg weight hangs on 30 cm of 22 AWG wire with no permanent stretch. Dropped through 5 cm of the wire's slack, it stretches it 15.1 % (pulling it up to 51 N). Dropped 25 cm, it breaks it: the wire cannot take that much energy before it breaks.

### Cable routes, holes and continuous collision

A cable runs only where a real wire can:

- **Routing:** The space around the plugs is cut into cells. A cell is blocked when a solid (or the floor) comes closer to its centre than the wire's radius plus a third of a cell, so even a 2 mm wall blocks a whole layer of 4 mm cells. The shortest chain of free cells (A*) is then pulled taut and runs straight wherever the straight line touches no solid. When the coarse grid cannot pass a narrow opening (a 10 mm cable hole, the gap between two servos), a finer one is searched, and the path is checked with exact ray tests. The wire is laid along the path with a bit of it at every corner, so none of its pieces cuts a corner of the part it goes round. The automatic cable length is that run plus 10 % and 15 mm.
- **Plug exit:** A wire leaves its pin along the part's up axis, or the first clear direction of the part's frame when another part is right there (a motor's terminals under a plate). An LED or a bulb shines along its up axis and has its legs behind it: its wire leaves the other way, down its legs, so a lamp set in a hole of a body's wall is wired from inside the body and not out through its lens.
- **Real holes:** A shell wall listed in `holes` is the four-piece frame around its opening (`hole`, `hole.z`, `hole.u`, or per side such as `hole.+x.size`). Wires and pushrods pass through the opening only, and the editor draws the same frame.
- **Open models:** A part whose model is an open surface (not watertight: a sheet, a shell with a face left out) meets other bodies as its convex hull. A wire meets the surface itself, its triangles from either side, and so do a liquid, steam's air and a cloth (water poured into an open vessel stays in it; the hull threw it out). The hull would fill the part's own hollow: the wiring of a body made of such panels lay inside every panel's hull at once, with no free way between its plugs, pushed by all of them at every step. A wire lies in the hollow against the inside of a wall or on its outside, and a sheet holds it whichever way it faces. A surface has no inside to push a wire out of, so what crosses it is taken back: a bit stopped on one face slides no farther than the next face lets it, and a piece that comes to cut a panel (its ends on either side of a rim, neither having crossed) goes back along its move of that substep to where it did not.
- **Passages:** Where a wire can only be laid across a part (its plug sits behind the part's wall, a lamp's lead leaves through the panel the lamp is set in, a box has no cable hole), it passes the part there: the bits of wire at the crossing do not meet that part, and the rest of the wire does. A real wire has an opening there. A part that can go hangs on the wire by its opening: pulled straight, the wire runs from plug to opening to plug, and its copper and its curl pull on the part as on the plugs (20 g to 1 kg on 12 cm of wire: within 0.6 % of the statics' m·g over the two slopes). A cable with no free way at all is still reported.
- **Hollow tubes:** A cylinder with `tube.wall` (m) is a tube open at both ends. It collides as 16 wall segments and has a tube's inertia. A rocket's motor sits in its body tube's bore on centering rings.
- **Continuous collision:** A wire particle's move over a substep, judged in the body's frame (the body may have moved too), stops on the face it reached instead of entering or crossing a solid. A 1 cm move crosses a 2 mm wall in one step, and the push-out alone would put the wire out on the far side. Each segment is a capsule of the wire's radius, and separating axes give the least push that frees it, so a wire drawn against the top edge of a cable hole slides back into the hole instead of through the wall. These contacts are applied once more after the length pass, so a taut wire's chords do not cut the corners it wraps.
- **Step order:** Cables are stepped after the bodies and collide with where the parts are now. Stepped first, a wire inside a plane at 12 m/s trailed its fuselage by 12 mm. Their pull on the plugs is applied in the next step.
- **What a wire lies against is part of its solve:** While a wire's length and stiffness are solved, the parts it lies against are solved with them in every pass. Solved apart, a taut wire was drawn into the part at every step, and the contact put it back out by one face in one step and by the next in another: a wire against an edge never came to rest. The push that takes a piece of wire out is shared between its two ends by their levers, and the part gets the reaction on the same line; given to both alike, it fed energy to a hanging span at every step. The parts held within the solve are those that stand and those of the wire's own body; a light, free part (a washer on the wire) is met after the wire's solve, with its own mass. The friction of an edge against the middle of a piece of wire is not modelled yet, that of the wire's particles is.
- **Damping and air:** The wire's own (material) damping acts on its motion relative to its plugged ends, not relative to the world, which would push a wire inside a plane at 12 m/s back with about 4 g. Air drag is separate and real: a cylinder across the flow (Cd ≈ 1.2), against the wind for an exposed wire, and against the air carried inside a closed fuselage when both plugs sit in it.
- **Wiring carried with its body:** A wire with both plugs on one rigid body, and nothing else within 1 mm of it as it comes to rest, is carried rigidly with that body once it has lain still relative to it for 0.2 s. This holds while the change of the effective gravity the body feels (g − a, in its frame) would swing the wire's deepest bit by less than 3 mm: a hanging wire turns about the line through its two ends, so that bit moves by its depth below the line times the change over g. A loop hanging 70 mm deep is let go at a twentieth of g, a wire 10 mm deep rides through a fifth. Beyond that (a take-off run, a turn, a landing) the wire is stepped again. An aircraft's wiring in steady flight costs nothing, as a still cable on a bench already does. A wire **tied** along its way is held to the body by its cable ties and does not hang by its own weight: before a run it settles along the way it was laid, and it is carried as soon as nothing but its body is at it, without the wait, and through any acceleration; it is stepped again only when something else comes within 1 mm of it. A car's harness of forty tied wires is carried through a start at 0.4 g, where forty loose wires are let go and swing.
- **What a carried wire feels and what counts as near:** The body's acceleration is taken over 20 ms. A jolt of one step (a wheel over a seam, 0.15 g for a millisecond) changes a wire's speed by a millimetre a second and does not let it go. A part behind a wall of the wire's own body (a wheel behind its arch) cannot be reached and does not count as near, and the floor counts as any other part does. Near is 1 mm plus how far the wire may swing under the gravity it feels now (4 mm at most).
- **Gravities already tried:** A wire that is let go often does not swing at all: it is short and stiff, or lies against a part. The gravities it lay still under are kept (twelve at most), and one between them is not new either, since the pushes that hold the wire mix as the two loads do. The wire is let go again only by a gravity outside them, and all are forgotten when it comes to lie elsewhere. A wire between two walls is not stepped at all in the second round of the same start and stop (441 steps in the first); one that hangs free swings in every round.
- **Parts out of reach:** A part is near a wire by its bounding sphere, which in an assembly holds the whole wire for most parts. Each bit of wire is asked once which of them lie farther than a piece's half length, the wire's radius and 4 mm; those are left out for that bit until the wire and the part have moved 4 mm against each other, seen from the part the wire is plugged in and with both taken where they stood when the wire was last stepped (the bodies are a step ahead: a centimetre at 10 m/s). Nothing a bit could have met is left out, and the wire lies bit for bit where it lies when every part is asked.

### Rope and pulley

In the core a tether (a rope, a wire) can wrap round parts on its way: a pulley, a drum, a peg, a bollard. The part a rope wraps round carries it on a circle (its radius, axis, and which way the rope goes round). The way runs straight from end A to the first circle, round each circle on its arc, straight between two circles, to end B. Each circle lies in its own plane, wherever the ends and the other parts stand beside it: seen along a part's axis, the straight run touches its circle, as a rope kept in a groove does. What the rope gives its parts is the exact slope of its length with where they are, so askew pulleys gain neither momentum nor energy from it. The tangent points come each substep from where the parts are, so the arcs move with them. An arc goes on from what it was: a drum winds the rope on turn after turn, a part the rope comes off is passed by until it bears on it again, and an end tied to a drum within its circle holds at the rim there; run out, it winds on the other way round. A hole the rope runs through is a point of its way: it goes on from there whichever way the rest pulls it. There are two kinds of rows:

- **Length:** one-sided (a rope only pulls), the rope's spring past its length. Its impulse is the pull all along the rope; it acts on the ends and on each part it wraps where it bears on it, so a pulley carries its load, and a pulley at a boom's tip bears on the boom there.
- **No slip:** one at each wrap. The rope's flow onto the part equals the part's rim speed at the tangent point. Its impulse is the difference between the pulls on the two sides and turns the part. It is held to the capstan's limit: the tight side at most e^(μθ) times the slack one (μ the rope's friction on the part, θ the angle the rope lies on it); past it the rope slips.

The pulley's inertia, the rope's friction and slip on it, and a block and tackle's mechanical advantage thus come from the same equations, with no relation written for them (`RopePulleyTests`):

| Set-up | Analytic | Measured |
| --- | --- | --- |
| Atwood, 1 and 1.5 kg, a 1 kg pulley on a bearing | a = (m₂ − m₁)·g / (m₁ + m₂ + I/r²) = 1.635 m/s² | 1.638 m/s²; the rim at the rope's speed |
| A fixed pulley without friction | (m₂ − m₁)·g / (m₁ + m₂) = 1.962 m/s² | 1.965 m/s² |
| Capstan, μ 0.3, wrapped π (e^μθ = 2.566), 2 : 1 | holds | 0.0002 m/s² |
| The same, 3 : 1 | g·(m₂ − e^μθ·m₁) / (m₂ + e^μθ·m₁) = 0.764 m/s² | 0.780 m/s²; the pulls exactly e^μθ apart |
| 2 : 1 block and tackle, a 2 kg moving pulley, a 1.5 kg weight | g·(m_b − m_p/2) / (m_b + m_p/4) = 2.453 m/s² | 2.457 m/s²; the load travels half the weight's way |
| A 1 kg beam hinged at one end, a rope round a peg (or through a hole) at its other | m·g/4 = 2.4525 N | 2.4525 N |
| A weight on 0.5 m of rope drawn 50 mm along the peg | a pendulum's quarter, 0.3548 s | 0.3546 s |
| A bollard, μ 0.15, two and a half turns, 5 % over what they hold | 47.85 mm/s more in 0.2 s | 47.86 mm/s |

A rope joins the parts it touches into one island, and in a blow its rows are solved with the joints and contacts, to the end. The world's mechanical rope (`WorldRope`, through the API `add_rope` in `world.edit`) uses it: its ends are tied to points in parts' own frames (or to the world) and it is laid round the parts given, in order. Its stiffness is the rope's E·A over its length; with no length it is laid just taut as the run starts, with no side it goes the way that bends it round the part rather than through it, with no radius it takes the part's own. In the world, boxes of 1 and 1.5 kg over a 1 kg pulley on a bearing come down at 1.638 m/s² (analytic 1.635), and over a frictionless fixed pulley laid through the API at 1.965 m/s² (1.962). Electrical cables still pass through the points where they bend, as before ([design](../../gelistirici/tasarim/ip-makara.md)).

### Consistency audit

Parts joined to each other do not collide, because they touch at their mounting faces, so a motor sunk halfway into the firewall it is screwed to would never be noticed by the physics. The audit reports what the collision filter hides:

- **embedded**: two joined parts overlap by more than 1 mm. Bearings are excluded, because an axle runs through its bore. The pins and leads under boards and modules reach 2.9 mm below them, and a board is set on a surface standing on those pins.
- **kablo** (wire): a wire runs through a solid, or a plug sits inside another part.
- **no path**: there is no way between a wire's ends that avoids every solid (a closed box with no hole).

It is written to the **Events** tab when a run starts, to the snapshot log, and to the all-templates overlap report (`--overlap-report`). A known limit: a populated board collides as its convex hull, so a wire running between its components can count as inside it.

### Magnetic field

Every source of a world adds up to one field, read anywhere (`MagneticFieldAt`):

- **a cable carrying a current**: each straight piece of its rope by Biot–Savart's exact finite-segment field, its current from end A to end B as the circuit solves it; inside its copper's radius the field falls to zero at the axis, as Ampère's law gives in a round conductor;
- **a coil** (a solenoid, a holding electromagnet): a finite solenoid of its turns × current over its height at its winding's mean radius, along its part's Z axis;
- **a permanent magnet**: a uniformly magnetised cylinder, a sheet current Br/μ0 round its side; the finite solenoid's field is closed-form inside and out (Derby and Olbert, over Bulirsch's general complete elliptic integral);
- **the Earth**: the environment's field (its strength, dip and declination).

On a pulsed supply (PWM) a step of the bodies sees one place of the pulse only. So the field goes by the current's mean over the last step, and the pull on iron and between wires by the mean of its square (`PulsedMagnetTests`: within 1 % from 490 Hz to 5 kHz, at any phase of the pulse).

A cable's current feels I·dl × B on each piece (four Gauss points; a piece near another wire split into parts as short as the gap): two leads with their currents alike pull together, out and back they push apart. Each push is put on the rope's particles, its plugs' share on the parts they sit in, and a magnet or coil is pushed back as much with the twist of the pieces' arms. The compass reads the same field where it sits, on top of the Earth's, and a linear Hall sensor (SS49E) the field through its branded flat face (+Y): half its supply at none, 1.4 mV/G at 5 V, saturating past ±1000 G. For drawing, `MagneticFieldLines` traces lines through each magnet and coil and round each wire carrying a current, and `MagneticFieldSlice` gives the field over a plane.

A wire's field from the others is kept per ampere where they lie and made again when they have moved enough to change its push by a thousandth of its weight. The moves are measured against each other: a shift the wires all share (a drone's wires flying with it) changes no push. Pieces of another wire within 3 mm (a crossing) are taken as they lie, and kept until their moves against each other could change their pushes, summed, by a quarter of that thousandth; each touching segment is integrated in parts as short as its own gap. The mini drone carried at 2 m/s makes its kernels 768 times in 500 steps instead of 3993. A pair whose largest possible push is under that thousandth is skipped. Limits: a wire's own field on itself (its hoop force) is left out; a coil has no iron core. Two magnets attract or repel and turn each other by their poles: one's magnetisation as its side's sheet current (M = Br/μ0) in rings in the other's exact field, each ring's I·dl × B summed; beyond twelve sizes apart, as two dipoles. Two small magnets stuck together swing about their line-up thousands of times a second; the step cannot follow that, so the torque is held to what turns the magnet as far as it is off the field in that step.

**A pair of magnets:** two magnets push, pull and turn each other by their poles. The force is the I·dl × B the narrower one's sheet current feels in the other's field: 8–16 Gauss points along it and 24–64 round it, more as the surfaces come closer (within 0.6 % from 10 µm on, 0.01 % from a tenth of the radius). The poles lie under the plating: 20 µm are left between two that touch. A pair closing in goes millimetres in a millisecond just before it meets, so its force is found again in every substep, where the two are then. The substep is at most a twentieth of the swing that the pull's steepness and the twist would give; a pair at rest needs none of its own, its contact carries the pull. A magnet's and a coil's pull on steel is worked out the same way. A pair of Ø10 × 5 mm N42 discs meets from 6–10 mm with the energy the field gives (within 4 %), stays together side by side, and while touching holds nine tenths of the 31.9 N the formula gives and lets go a tenth above it (`MagnetPairTests`). With the force found once a millisecond, eleven of twelve pairs met and flew apart with more energy than they had been given, and a touching pair let go at half its load.

### Induction

A winding (the **Winding (air core)** part, a solenoid's, a holding electromagnet's) is in the circuit as its copper's resistance, its own inductance and an induced voltage in series:

- **Induced voltage:** e = −dλ/dt each step, λ the flux of what is outside it through its turns. The circuit goes through a millisecond first and the bodies through the same one after it: the voltage is the flux change of that millisecond (told from the parts' speed as it starts; what was told wrong is made up in the next), and the push on the magnet is that of the mean current that went through in it, at the middle of the magnet's way. What the circuit takes is what the shaft loses: within 2 % in 12 random generators, most of them under 1 % (`RandomLabGeneratorTests`). A magnet's flux comes circle to circle (Neumann's integral between the winding's turns and the magnet's sheet current); a cable's comes over the winding's section. A magnet passing through a winding, or turning in front of it, makes a voltage; loaded, its current brakes the magnet.
- **Inductance:** in air, Nagaoka's coefficient × μ0·N²·π·a²/ℓ. With iron, the iron circuit's incremental inductance at the current it carries and the gap it has, which falls as the iron saturates. A plunger closing the gap induces its back-EMF.
- **Transformer:** windings near each other are coupled in the circuit by their mutual inductance, solved implicitly. M comes from where they are and how they face, circle to circle by Neumann's integral: for two coaxial windings it is Maxwell's loop formula, in every orientation the flux of one's field through the other's turns; flipped its sign turns, side by side it is negative, across it is nought (`CoilCouplingTests`). A shorted secondary's current runs against the primary's (Lenz) and the primary sees the secondary reflected into its loop. While the windings do not move, M is not worked out again.
- **Circuit inductor:** an **Inductor** placed in the world is a winding too: in its body, as many turns as give its own inductance in air, its axis along its body's long side (its core taken as air). Two inductors side by side, or one by a coil, are a transformer; a magnet passing one induces a voltage in it.
- **Eddy currents:** a tube of copper, aluminium or brass (`tube.wall`) is a stack of rings, each its resistance 2π·r/(σ·w·h) and inductance, coupled by Maxwell's coaxial-loop formula. A magnet moving along the tube changes their flux, their currents brake it (implicitly, so a light magnet in a thick tube settles), and their heat goes into the tube.

Limits:

- the eddy tube's magnet must lie along its axis;
- plates and discs carry no eddy currents yet;
- a winding's iron does not gather the outside flux.

### Sparks and arcs

One arc model serves a melted wire's parted ends, a fuse's element and opening contacts. It burns at its electrodes' falls (silver 12 V, copper 13 V) plus its column's voltage, goes out below its least current (0.4 A), and its falls' heat melts the electrodes. The column's voltage grows with the gap and falls as the current rises, by the fits to seven laboratories' measurements (J. Paukert, 1993): 36.32·I⁻⁰·¹²⁴ V across 1 mm, 71.39·I⁻⁰·¹⁸⁶ V across 5 mm, 105.25·I⁻⁰·²³⁹ V across 10 mm. A switch's silver contacts part at 0.5 m/s over 0.4 mm, a relay's over 0.7 mm, so a relay breaks the loads on its datasheet's curve (25 V DC 10 A, 40 V 2 A, 56 V 1 A; 230 V AC 10 A):

- **Molten bridge:** parting with at least the least arc current, they draw an arc at once.
- **Inductive spike:** cutting a smaller current, a coil's spike charges the gap's 10 pF until the air breaks down. That is Paschen's law (A = 11.25 /(Pa·m), B = 273.75 V/(Pa·m), γ = 0.01), or field emission at 75 V/µm in a micro-gap, whichever is less, and never under the arc's own falls (12 V on silver): nothing burns on less. A spark crosses (`gap_breakdown`).
- **Open from the start:** contacts that were open before the run began stand their whole travel apart (0.4 mm, some kilovolts); only contacts that part in the run open from nothing.
- **Lasting arc:** an arc the circuit keeps burning (48 V DC across 0.4 mm) heats the contacts through; if the heat comes faster than their spring and terminal lead it away (0.02 W/K), they melt away and no longer make contact (`contacts_worn`). A short arc melts only their faces, of which 2.7 parts in ten thousand are thrown off and the rest sets again: 230 V AC and 10 A can be opened a hundred thousand times. A flyback diode keeps the spike, and the spark, away.

### Contact bounce

The moving contact of a button, a switch or a relay strikes the fixed one, springs back and strikes again. Each flight is the last one's by what the blow gives back (0.5–0.85). Once a flight is shorter than 4 % of the first, the contact rests.

| Part | Mean bounce |
| --- | --- |
| Button, switch | 1.5 ms |
| Microswitch | 0.6 ms |
| Reed switch | 0.1 ms |
| Roller and tongue switches, emergency stop, safety relay | 1 ms |
| Relay, NO (closed by the coil) | 1 ms |
| Relay, NC (closed by the spring) | 2.6 ms |

- **No two times are alike:** the time is 0.4–2.2 times the mean; in a press the contact parts 6–13 times, for a few microseconds up to a millisecond. The same run gives the same bounces again.
- **Opening,** the contact lets go cleanly half of the time and otherwise bounces for half as long.
- **Under load** every parting draws its own arc and wears the contact.
- The part's **Contact bounce** value is the mean time; 0 is a contact that changes cleanly.

The times are measured ones: J. Ganssle's 18 switches pressed 300 times each (1.56 ms on average, 6.2 ms at most; a relay 0.41–1.08 ms closing and 2.3–2.9 ms letting go). The reed switch's is its datasheet's (0.3 ms at most). Test: `ContactBounceTests`.

## Collision shapes

```mermaid
flowchart TD
    M["The part's 3D model"] --> V["Vertices<br/>(object frame)"]
    V --> T{"Thin piece?<br/>(two short edges < 4 mm)"}
    T -- "yes: lead, pin, cable" --> X["Skipped"]
    T -- "no" --> C["Clipped to the collision bounds"]
    C --> H["Convex hull<br/>(at most 120 vertices)"]
    H --> B["Rigid body<br/>centre of mass and inertia from the hull"]
```

| Object | Collision shape |
| --- | --- |
| Box, plate | Box (exact) |
| Cylinder, wheel | Cylinder (exact, analytic) |
| Sphere, ball | Sphere (exact) |
| Catalogue part, board, wing | Convex hull of its own 3D model |
| Model from the modeller or imported (STL/OBJ) | The mesh itself: its hull when convex, the union of convex pieces when hollow (tray, cup, tube, U bracket) |
| Static obstacle, terrain | Box / triangle mesh (with a BVH) |

To see them: **View → Collision shapes (world)**.

### Hollow parts: convex decomposition

A single convex hull fills the inside of a tray or a tube, so nothing could be put in it. A closed model mesh whose hull clearly exceeds the solid is therefore split into convex pieces, and collisions use their union. Mass, centre of mass and inertia always come from the mesh itself.

The "slack" of a piece is how much its hull exceeds it:

```math
E = V_{\text{hull}} - V
```

The split is greedy: the piece with the largest $`E`$ is cut by a plane into two closed pieces (the sections are capped, holes in a section stay open), and each side splits into its separate solids. Planes come in two kinds:

| Inside of the piece | Candidate planes | Choice |
| --- | --- | --- |
| A few flat inside faces (tray, bracket, pocket) | Planes of the faces next to reflex (inside-corner) edges | Least remaining hull volume; cut even when the volume does not drop yet, as every cut removes an inside corner |
| Curved inside (bore, bend) | Axis planes at vertex coordinates and planes through the deepest notch | Largest drop of $`\sum V_{\text{hull}}`$ |

It stops when every piece has $`E \le 0.03\,V_{\text{total}}`$ or at 24 pieces. Example: a 90 × 60 × 30 mm tray with 2.5 mm walls splits into exactly 5 pieces (floor and four walls), a Ø40/Ø30 mm tube, an extruded ring, exactly into 32 prisms (below). A part's `collision.tolerance` (the hull excess allowed, as a percentage of the solid's volume) and `collision.pieces` (the most pieces) change these limits for it.

**Round holes.** A hole is a small part of its solid's volume, and the volume tolerance would close it: a 60 × 40 × 30 mm block bored Ø10 down and Ø6 across came out as two solid pieces. So the holes are taken out first: the square column of material round each is cut out and replaced by eight convex pieces whose inner faces touch the hole's circle. The hole stays open at its full diameter, with at most 8 % of its radius to spare between two faces. The 24 widest holes of a part are kept open. A hole without whole material round it (too near an edge, or crossed by another) cannot be taken out so; whether it closed is told by `world.check` and the assembly check.

**Extruded outlines.** A solid made by extruding an outline straight (a gear, a sprocket, a cam, a bracket cut from a plate: every face along one axis or across it, its corners on two planes) is not cut with planes but split exactly: its top face's triangles are merged two by two while their union stays convex (Hertel–Mehlhorn), and each convex polygon becomes a prism between the two planes. Nothing of the hollow is filled: an involute gear's tooth spaces stay open (at 12, 20 and 60 teeth the pieces' hulls are 100.000 % of the solid; two pieces a tooth). Cut greedily to a volume allowance and 24 pieces, the spaces closed and the teeth met as discs and jammed. A piece's hull keeps all its corners (up to 128), so involute flanks stay as drawn. Two self-drawn gears (20 and 30 teeth), with no gear relation between them, turn by contact alone at −20/30: measured −0.6678, overlap at most 0.011 mm (`EvolventGearTests`).

When two bodies collide every pair of pieces is tested; rays (ultrasonic, LiDAR, cameras) and cable contact use the pieces too, so a ray from above hits the tray's inner floor.

**A cut is no surface.** The face two pieces share is only a cut, not a face of the part. A piece's nearest way out is not looked for there, and a contact that leads past a cut is the next piece's, so the cut's line on a flat face is no edge. Taken for surfaces, they caught a block sliding over a plate with holes: it rose 6 mm and fell off the plate. A block, a puck, a ball and a roller now go as far as on a plate without holes (within 50 µm). A 3 g ball, roller or block pressed with 1000 N into a tube of 32, 128 or 256 flat facets stays on its surface. A cylinder lying along an edge meets it at both ends. In a bearing of two 256-sided rings and eight balls, turning at 100 rad/s under 20 N, the balls go round at 34.9 rad/s where rolling gives 38.5, and go at most 39 µm into the race (`HollowContactTests`).

Parts joined by at most two joints (e.g. motor – rotor – wheel) do not collide with each other; in reality screws and sockets hold an assembly together.

## Materials

Friction and restitution come from the material pair of the two surfaces (rubber–floor, steel–steel, PLA–wood…). A material's coefficient of restitution is its bounce on a rigid flat (hardened steel 0.92, solid rubber 0.80, wood 0.45). A pair gives back the energy each side does, in proportion to the share of the impact it takes up, which is its compliance (the two surfaces are springs in series): $`e^2 = (e_a^2/k_a + e_b^2/k_b)/(1/k_a + 1/k_b)`$. A rubber ball then bounces as rubber on anything hard (0.78 on wood, 0.79 on concrete), and a steel ball on concrete nearer the concrete's (0.62; a ball bearing dropped on a concrete floor measures 0.60). Soft, lossy floors (carpet, grass, sand) keep their measured pairs. Floor regions (carpet, tiles, sand) carry their own friction. Mass is volume × material density × infill, or typed in. A mass of 0 means automatic (the physics menu's **Reset** writes it too).

**A part that springs.** A long thin part (three times longer than wide, ten times longer than thick) bends under what strikes it, keeps some of the blow ringing in itself and throws the striker back as it springs straight. A blow of 0.3 m/s or more on one is solved to its end with the part in slices, each held to the next by its section, what holds it and what strikes it beside it; the striker goes on at the speed that gives. A 3 mm aluminium strip on two stands sends a 0.26 kg steel ball back at 0.83 of its speed, where a thick bar gives 0.43; in empty space the ball goes on, and the strip with it. The whole bounce comes at once, not over the hundredths of a second the strip takes. Plates, parts jointed to moving ones and strikers that touch something else bounce by their materials alone.

**How a break looks.** The crack of a brittle part goes across the largest principal tension where it begins, which a bending moment and a torque give together (½·atan2(2τ, σ) from the section); a ductile one parts along its section. A pane (not much longer than wide, six times wider than thick) struck or pressed on its face away from its edges opens in a star. Its cracks are four at the energy that just bends the pane to its strength, $`\sigma^2 V / 18E`$, and grow as the fourth root of the blow's energy over that, so as the root of its speed, as measured on glass and acrylic panes (Vandenberghe and others, Phys. Rev. Lett. 110, 174302); 14 at the most. The solids are cut by the cracks' planes, and their masses, inertias and collisions come from that. The rough surface is the drawn pieces' alone: glass has its mirror round the origin, as wide as its stress says ($`\sigma\sqrt{r} = 2.7\,K_{Ic}`$), and hackle beyond it; wood its splinters along the grain; a metal dimples and a lip at 45°. Its sizes are shares of the part's thickness, not measured on a break. Both sides get the same surface: they are closed, fit, and have the volume of the whole within 10⁻⁴ (`BrokenSurfaceTests`). It is made beside the run, and a run nobody looks at makes none.

**Wet contacts.** Water between two surfaces (a liquid they are in, or condensate or dew on either) lubricates them. While it is there their friction is the pair's wet share of the dry, and it comes back when the film dries. Each material has a share: a rough, porous surface drains the water (asphalt and concrete 0.85, so a tyre keeps about 0.7 of its grip on a wet road), a smooth hard one is lubricated by it (glass 0.40, tile 0.45, metals 0.60, ice 0.35), plastics barely change (0.85) and PTFE not at all. A pair takes √(wa·wb). These are typical values from friction tables (dry against wet or lubricated); a real pair varies with roughness and speed. A wet patch closing on another also gets its squeeze film (see Liquids).

**From static to kinetic.** Friction falls from static to kinetic as the surfaces slide past each other, along the Stribeck curve $`\mu = \mu_k + (\mu_s - \mu_k)\,e^{-(v/v_s)^2}`$ with $`v_s`$ = 5 mm/s (velocity weakening, as measured on dry contacts). A body at rest has its whole static friction; one sliding at 10 mm/s is nearly at the kinetic. The slip speed is read at the start of the substep, before its forces, so a slope's pull never decides it. Stick-slip follows: a block dragged through a spring breaks loose at μs·m·g and slips until the spring has fallen by 2(μs − μk)·m·g, cycle after cycle. Friction does not change with temperature (a tyre's warm-up, a polymer near its glass transition, ice near 0 °C).

**A pair's own curve.** A world can give a pair of materials its own friction (`WorldDocument.FrictionPairs`): static and kinetic coefficients, the Stribeck speed $`v_s`$, its exponent $`\delta`$ (1–2 on measured curves) and a lubricated pair's viscous term $`\sigma_v`$: $`\mu(v) = \mu_k + (\mu_s - \mu_k)\,e^{-(v/v_s)^\delta} + \sigma_v\,v`$. A value it leaves out is the table's. Other pairs keep the table's. On a slope a block holds until $`\tan\theta = \mu_s`$, a sliding block stops over $`v^2/(2\,\mu_k\,g)`$, a block on a belt against a spring sticks and slips as the Coulomb closed form says, and the contact's coefficient follows the curve exactly (see [Validation](../guide/12-validation.md)).

### Invalid values

A value no part can carry does not break the simulation: a size, mass or place that is not a number (NaN) or absurdly large such as 1e308, NaN angles, a joint's NaN anchor or axis, a NaN or 1e308 gravity. The value is replaced where it is read by the one the part would have without it; the world document stays as it was. The rules are:

- A side that is not a number is the smallest size (2 mm), and a side over a kilometre is a kilometre.
- A mass that is not a positive number is the automatic one, held between 0.1 g and a million tonnes.
- A coordinate that is not a number is 0, and one past a thousand kilometres is held there.
- A part whose angles are not numbers is unturned.
- A joint's anchor that is not a number is the part's centre, and an axis that is not a number is the vertical.
- A gravity that is not a number is Earth's, and gravity is held within ±10 000 m/s² (a thousand g).

The rest of the world runs as it would. Each replaced value is listed in `WorldPhysics.InputIssues`, for example "Box 2: its mass is invalid (NaN kg); 0.079 kg used."

A NaN size or mass used to stop the build, a NaN anchor or gravity made every body's motion NaN, and a 1e308 mass made its own part's motion NaN. The validation page tests 26 such cases, each with a sound block falling beside the bad part.

## Validity range

The model's accuracy has been measured over the range below; the test behind each figure is in the [Validation](../guide/12-validation.md) chapter.

| Subject | Model | Measured | Outside the model |
| --- | --- | --- | --- |
| Bodies | Rigid: parts neither bend nor stretch | Linear and angular momentum kept to machine precision | Flexing, vibration, shape change before breaking (stress is a separate, static FEM analysis) |
| Time step | 0.5 ms substep, semi-implicit Euler (first order) | A thrown body 2.45 mm ahead after 1 s; a pendulum's period right to 2·10⁻⁷ | Oscillations above ~100 Hz (the torsion of a short stiff shaft) are not resolved at the step and behave as if damped |
| Contact | Soft constraints that act like a stiff, heavily damped spring: micrometres of overlap under load, and the pressed side of a tilted interface pushes back | A dropped box's centre rests at 29.999 mm at 0.5 ms, 29.936 mm at 4 ms (theory 30); the top of a twenty-block (2 m) stack drifts 0.029 mm in 20 s | Deforming contact patches, surface roughness. Very tall stacks: at 0.5 ms thirty blocks sway by about 1 mm and forty creep slowly; at 2 ms fifteen blocks stand, twenty topple |
| Friction | Coulomb, static and kinetic μ apart, from the material pair; whether a contact sticks or slides follows the motion at the start of the step | Wood on wood (μs 0.50): a box on a 25° slope (the limit is 26.6°) creeps 0.000 mm in 30 s (0.015 mm at 2 ms); on 30° it breaks away and slides at 2.357 m/s² (theory 2.356) | Lubrication, μ that changes with temperature, the frequency of stick-slip |
| Mass ratio | Sequential impulses (4 passes + 2 relaxation) | A light block under one 100 times heavier is pressed 0.16 mm into the ground and into it | Joint chains are solved as one system, so a heavy load hung from light links opens the joints the same at every ratio (0.004 mm from 1:1 to 100 000:1). Contacts are still sequential: a light block under a heavy stack sinks further in as the ratio grows |
| Joints | Velocity-level constraints + position correction | A swinging chain of five links separates 0.05 mm (0.54 mm at 4 ms); a hinged pair tumbling in space loses 0.5 % of its energy and 1.5 % of its angular momentum in a minute; a chaotic double pendulum keeps its swing energy to 0.2 % for a minute at a 1 ms step; a disc spinning at 2000 rad/s with its centre of mass 1 mm off a frictionless hinge keeps its energy | A hinge's or slider's own play (gear couplings and servos have it) and joint compliance, gear tooth contact. A rotor tilted 1° on its shaft loses 3.5 % of its energy a second at 2000 rad/s (the implicit gyroscopic step). A heavy rotor spinning faster than the joints' soft step (240 Hz, about 1500 rad/s) makes the free frame it rides on unstable: a 0.3 kg disc at 2000 rad/s on a 1 kg frame throws the frame's 3.2 rad/s tumble past 150 rad/s within 0.3 s; joints stiffer than the spin (2400 Hz at a 0.1 ms substep) hold it. Slower, the frame's tumbling dies away within a second, where a real gyrostat keeps it (a 30 g drone's 5 rad/s roll with four 2500 rad/s props) |
| Gravity | A scene is solved on its own gravity's clock. A scene at k·g makes the same motion as at 1 g, √k times faster. So once g is more than 5 % over 1 g, the substep is √(g / 10.3 m/s²) times shorter and the contacts and joints that much stiffer | At 1, 10 and 100 g a block's slide down a slope and its stopping distance are within 0.15 % of theory. Five stacked cubes stand, pressed 0.028 mm into each other. A pendulum's period is within 0.03 %, its hinge opens 4.6 µm (4.4 at 1 g). A steel ruler's root stress at 10 g is 103.6 MPa (theory 104.0) | The run is √k times slower: ten times at 100 g, 31 times at the 10 000 m/s² ceiling (a thousand g). Material crushed under such loads is not modelled; a contact's stiffness does not come from its material |
| Gear trains | Rigid couplings joined through a body are one system each pass (banded Cholesky) | In a 100-gear train the speed ratio is right to 10⁻⁵; the motor's torque is the load's over the meshes' efficiencies multiplied (1/0.98⁹⁹) to 0.01 %; the last gear's angle parts from the ratio by 0.21 % of its turn in 2 s (from the start's jolt) | Tooth contact and tooth bending. A closed loop of gears (over-constrained) is solved mesh by mesh |
| Cables | Ropes with mass (XPBD). Once straight, the copper's stretch, flow and breaking are a one-sided spring in the rigid solver | 22 AWG wire's tensile curve as theory; it breaks stretched 45.70 % at 71.62 N (theory 45.69 %, 71.62 N); the permanent stretch 4 kg leaves 5.109 % (theory 5.109 %) | The load a wire carries onto a part it wraps (that part gets only the wire's own push); strands breaking one by one; heated copper's strength; breaking mid-length (it breaks at the plug pulled hardest) |
| Fast bodies | More substeps for thin fast bodies (continuous collision) | Propellers and bullet-like parts do not pass through walls | Supersonic speeds, shock waves |
