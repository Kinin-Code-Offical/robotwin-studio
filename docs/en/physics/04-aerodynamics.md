# Aerodynamics

## Atmosphere

Air density, pressure and temperature come from the International Standard Atmosphere (ISA) at the body's height. In the troposphere:

```math
T = T_0 - L\,h, \qquad p = p_0\left(\frac{T}{T_0}\right)^{g/(R L)}, \qquad \rho = \frac{p}{R\,T}
```

$`T_0 = 288.15`$ K, $`L = 0.0065`$ K/m, $`p_0 = 101\,325`$ Pa, $`R = 287.05`$ J/kg·K.

## Drag, face by face

A body's resistance to the air has three parts, each computed where it really acts:

| Part | Where | Coefficient |
| --- | --- | --- |
| Stagnation pressure | The face meeting the flow (leading) | 70 % of the lone body's pressure drag |
| Base suction | The face behind (trailing) | 30 % |
| Skin friction | The sides the flow runs along | $`C_f = 0.004`$ (turbulent plate, $`Re \approx 10^5\text{–}10^6`$) |

```math
\mathbf{F} = -\tfrac{1}{2}\,\rho\,(C_D A)(\hat{\mathbf{u}})\,\lvert\mathbf{u}\rvert\,\mathbf{u}, \qquad \mathbf{u} = \mathbf{v}_\text{body} - \mathbf{v}_\text{wind}
```

A body on its own keeps its measured $`C_D`$ exactly (friction is part of it):

| Shape | $`C_D`$ | Source |
| --- | --- | --- |
| Sphere | 0.47 | subcritical $`Re`$ (10³–2·10⁵) |
| Box face | 1.05 | flat-faced block |
| Cylinder, side-on | 1.0 | cross-flow |
| Cylinder, along its axis | 0.9 | short cylinder |
| Model body (hull) | from its faces | see below |

A body from the modeller or a file gets its drag from its own faces, not from the box around it. A face meeting the flow at angle $`\theta`$ carries $`C_p \approx 0.8\,\sin^2\theta`$ on its projected area (Hoerner's subsonic forebody estimate): a flat face 0.8, a 20° cone ≈ 0.09, a slender ogive nose almost nothing. Trailing faces see a base suction of $`0.15\,\sin^2\theta`$; a tapering tail recovers it, a blunt base does not.

### Joined parts shield each other

Where a joined part covers a face of another, that face sees neither stagnation pressure nor base suction. Coverage is measured on every axis face of every body with lines through the real collision shapes (12 × 12 samples):

```mermaid
flowchart LR
    N["Nose cone<br/>front: open<br/>base: covered by the tube"] --- B["Body tube<br/>front: covered by the nose<br/>base: open<br/>sides: friction"]
    B --- F["Fins<br/>wing forces"]
```

So a rocket's drag is not "the sum of its parts flying alone" but the nose's front + the tail's base + friction along it. Coverage is sampled over each body's own extent, so a slender tube (Ø41 × 500 mm) is measured correctly too. Validation: nose + tube axial $`C_D`$ was 1.37 as separate parts and is 0.64 as an assembly (real blunt-based rockets: 0.5–0.7); the solid rocket with an ogive nose and three square-edged fins has 0.62 (OpenRocket-class estimates 0.5–0.7) and keeps it through the flight; the water rocket's apogee went from 26 m to 39.6 m (published flights: 30–50 m).

### Oblique flow

Each axis sees the dynamic pressure of its own velocity component (Allen and Perkins' cross-flow principle). The force need not be exactly against the flow; a tilted flat face also pushes sideways:

```math
F_i = -\tfrac{1}{2}\,\rho\,(C_D A)_i\,\lvert u_i\rvert\,u_i \quad (\text{box, each axis on its own}), \qquad
\mathbf{F}_\perp = -\tfrac{1}{2}\,\rho\,(C_D A)_\text{side}\,\lvert\mathbf{u}_\perp\rvert\,\mathbf{u}_\perp \quad (\text{a cylinder's round section})
```

So the cross-flow drag a slender body adds at a small angle of attack ($`\alpha`$) grows as $`\sin^2\alpha`$, not as $`\sin\alpha`$: a 2° wobble barely changes a rocket's drag. A sphere shows the same area every way and sees the whole speed. For model bodies, whether a section is round or flat is found by measuring the shadow at 45°.

## Wings: strip theory + lifting line

A wing is cut into spanwise strips, narrower towards the tips (cosine spacing) where the loading falls fastest. Each strip sees its own local air velocity ($`\mathbf{V} + \boldsymbol{\omega}\times\mathbf{r}`$), so roll damping and asymmetric stall follow from the geometry.

On a mirrored surface (a wing, a tailplane) each strip has a horseshoe vortex on its quarter-chord line: its bound segment runs along the strip, its two legs trail downstream to infinity, and its strength is $`\Gamma_j = \tfrac12 V_j c_j C_{l,j}`$. The downwash all of them induce at a strip's centre (Biot–Savart) is that strip's induced angle:

```math
\alpha_{i,k} = \sum_j K_{kj}\, C_{l,j}\, \frac{V_j}{V_k}, \qquad \alpha_{e,k} = \alpha_k - \alpha_{i,k}
```

It is solved together with the section polars (a nonlinear $`C_l`$ into stall; Phillips and Snyder 2000) by quasi-Newton steps with the matrix $`I + a_0 K`$. The section force is tilted back by the induced angle; the induced drag is $`D_i = \sum_k L_k \sin\alpha_{i,k}`$. The span loading, the tip loss and which strips stall first follow the planform: a rectangular AR 6 wing gets $`e \approx 0.95`$, a 0.5-tapered one $`\approx 0.98`$, as Glauert's series solution gives. A single panel (a fin on a fuselage) and a set aspect ratio keep each strip's own $`\alpha_i = C_l/(\pi e AR)`$. Section coefficients come from the airfoil's polar over ±180° (Clark Y, NACA 0012, NACA 2412, flat plate), stall and post-stall included. Control surfaces shift the angle by $`\tau\,\eta(\delta)\,\delta`$ and return their hinge moment to the servo. A tail sees the downwash of the wing ahead: $`\varepsilon = 2C_{L,w}/(\pi AR_w)`$.

![The motor glider climbing under power: its wings on the lifting line, the flight board keeping them level with the rudder](../../images/en/world-motor-glider-run.gif)

## A falling plate: paper, a card, a sheet

A thin box joined to nothing (its thickness under a quarter of its shorter side; not a wing) flies as a plate. A sheet of paper, a card and a loose plate are such boxes. The model is the quasi-steady model of Andersen, Pesavento and Wang (J. Fluid Mech. 541, 2005), taken to three dimensions. The plane through the plate's normal and its motion is the model's plane, with the chord along the motion and the span across it.

- **Lift** comes from the circulation $`\Gamma = -C_T\,c\,u\,v/|V| + \tfrac12 C_R\,c^2\,\omega`$. The first term comes from its translation and stalls at high angles; the second comes from its own rotation and lifts a tumbling card. The force is $`\rho\,\Gamma`$ over the span, across the motion. $`C_T = 1.0`$ and $`C_R = 1.2`$ are the values fitted to the paper's experiment (1.0–1.4).
- **Drag** acts against the motion: $`\tfrac12\rho A\,(C_D(0)\cos^2\alpha + C_D(\pi/2)\sin^2\alpha)\,|V|\,V`$. Edge-on it is the edge's pressure on a thick plate ($`1.1\,h/c`$; the paper's 0.08 and 0.13) and the faces' laminar friction on a thin one ($`2\cdot1.328/\sqrt{Re}`$).
- **The rotation is damped** by the pressure on each patch of the face at its own normal speed, $`\tfrac12\rho\,C_D(\pi/2)\,|v_n|\,v_n`$. The uniform part gives no moment about the centre; the speed that the rotation varies across the face does.
- **The fluid it carries** (Kirchhoff's added mass) is $`\alpha\,\rho\,\tfrac{\pi}{4}\,a^2 b`$ across its face (DNV-RP-C205: 0.579 for a square, 1 for an endless strip). The coupling force and the moment $`(M_a V) \times V`$ that turns the plate broadside to the flow come from it as well. The plate accelerates with that mass only while it flies; lying on something, its whole weight is there.
- **Buoyancy**: the fluid it displaces lifts it.
- **The air cushion under it**: as its face nears the floor or a table, the air under it is squeezed out past its edges (Reynolds' thin-film flow, with the flow's inertia). The pressure is solved on a grid over the face (24 cells along its longer side) from Reynolds' equation, $`-\nabla\cdot(h^3/12\mu\,\nabla p) = v`$, with $`p = 0`$ at the edges where the air leaves. The flow's inertia enters as $`\mu + \rho\,v\,h/6`$, which on an even gap gives $`12\mu\,v/h^3 + 2\rho\,v^2/h^2`$. The film's air it carries comes from $`-\nabla\cdot(h/\rho\,\nabla p) = \dot v`$, $`\rho\,\dot v/h`$ on an even gap. Each cell uses its own gap, so the pressure gathers where the gap is narrow and escapes where it is wide. That gives the moment that levels a plate landing tilted, while a plate resting on one edge falls flat quickly. The film is solved implicitly, so it stays stable at gaps under a millimetre. The air between a sliding face and the floor is sheared ($`\mu\,u/h`$). Once the gap passes half the face's shorter side the effect fades, and it is gone a whole shorter side away. The sheet's own waviness (0.5 mm) is added to the gap the last of the air escapes through.

For a finite span, the translation's lift is cut by the lifting line's $`AR/(AR + 2)`$ (the attached flow of a glide). The rotation's lift is not: a short plate pitching through large angles keeps it in the vortices off its edges, and with that lift cut too an A4 sheet fell flat. The broadside drag follows Hoerner's table of aspect ratios (1.18 for a square, 2.0 for an endless strip).

With the paper's own coefficients (C_T 1.2, C_R π, A 1.4, B 1.0, μ₁ = μ₂ = 0.2), an endless strip flutters at I* = 1.1 and tumbles at 1.4, as the paper's figure 3 shows. Against the measured aluminium plates falling in water (19 cm long, 0.81 mm thick):

- The plate 14 times as wide as thick flutters. The model moves 21.1 cm/s sideways and 8.0 cm/s down (measured 19.8 and 9.0) and turns 35 % faster.
- The plate 8 times as wide, released at 60°, tumbles. The model moves 12.1 cm/s sideways (measured 15.9).

An A4 sheet (the **A4 paper drop** template) comes down 1.5 m in 1.6 s, 0.2 s later than a sheet falling flat at its terminal speed, rocking by up to 18°.

The template's sheet bends: it is a flexible plate 0.1 mm thick in 6 × 4 cells ([flexible bodies](08-flexible-bodies.md)). The whole sheet's air (its lift, drag, rotation damping, the air it carries, buoyancy and the air cushion) is computed on its mean motion and spread over its pieces as that motion. Each piece's own flapping outside that motion is damped by the pressure on its face. So the air turns and slows the sheet as a whole and only resists its bending. The pieces' impacts are judged against the whole sheet's weight. A sheet let go at 10° meets the floor with a corner while tilted 58°: rigid, it would stop there within one step at 210 times its weight; paper bends there, and the impact is 18.5 times its weight.

An A4 sheet falling flat lands on the air under it: it is pushed by at most 3.5 times its weight, where the rigid floor would stop it within one step. Over its last half millimetre it sinks as Stefan's thin-film law gives, $`W h^3/(12\mu\int\varphi)`$: 1.740 mm/s against the law's 1.744 mm/s. Let go just above the floor at 1 m/s sideways, the sheet skates 1.02 m on its air; without air it stops after 0.16 m.

## Propellers

With the advance ratio $`J = V/(nD)`$ (fitted to the trends of the UIUC database, Brandt & Selig 2011):

```math
T = C_T\,\rho\,n^2 D^4, \qquad Q = \frac{C_P}{2\pi}\,\rho\,n^2 D^5, \qquad
C_T = C_{T0}\left(1 - \frac{J}{J_0}\right), \qquad C_P = C_{P0}\left(1 - \left(\frac{J}{1.2\,J_0}\right)^2\right)
```

$`J_0 \approx 1.05\,P/D`$ (pitch / diameter). The propeller's torque loads its motor; the thrust acts on the body.


Every propeller in a world uses this curve: thrust falls with the speed of the air entering the disc along its axis, reaches zero as the aircraft approaches the prop's pitch speed, and beyond it the prop brakes (windmills). Example: an 8×4.5" prop at 8,200 rpm pushes ≈ 4.2 N on the ground and ≈ 1.3 N at 12 m/s (J ≈ 0.4). Earlier versions used only the static $`k_T\,\omega^2`$ for world propellers, so this page and the code disagreed; fixed.

The ground under a propeller's wake makes it push harder: $`T' = T\,(1 + \tfrac14 e^{-h/(0.6\,D\cos\theta)})`$, with $`h`$ the disc's height over the ground and $`\theta`$ the angle between its wake and straight down. A drone about to land gets up to a quarter more; a propeller that blows along the ground or upwards gets nothing. Only the terrain counts as ground here, not a table or a box under the disc. The thrust shown for a propeller or a fan includes this share.

**The propeller as a body.** A spinning propeller's forces are all in the model above. Standing still, the axial flow only meets the blades' own area: solidity $`\sigma \approx 0.1`$, a tenth of the disc ($`C_D \approx 1.1`$), fading as $`V^2/(V^2 + (0.75\,\omega R)^2)`$ while the blades speed up. Edgewise the flow sees the blade thickness across the diameter. A propeller does not drag like a solid disc (on an 8" prop that would be a phantom 1.1 N brake at 8 m/s).

## Limits and validation

- **Bodies that are neither wings nor free plates** only feel drag in the air: the force acts at the body's centre of mass, ½ρ·C_D·A·v² along the body's axes. There is no lift and no moment from a centre of pressure. A thin plate joined into an assembly takes the assembly's drag.
- **The falling plate** is quasi-steady: vortices hitting the plate's own wake and the delay of lift while it accelerates (Wagner) are not modelled. Its change from fluttering to tumbling is at a heavier plate than measured. A plate near that change has more than one motion: the aluminium plate 8 times as wide as thick rocks and turns over at times when released at 15°, and tumbles when released at 60°. How fast the tumbling one sinks hangs on its rotational lift (4–10 cm/s; measured 11.5). The air cushion is only against fixed surfaces (the floor, a table); a plate landing on a moving body squeezes no film. A bending sheet's film is computed from its mean plane. A tilted face sliding over the floor draws no air under itself (a slider bearing's lift). The sheet's cells are 5 cm, so the row along an edge that strikes the floor still stops within one step, and the impact is larger than real paper's. The sheet does not fold or crumple.
- **Real-time flight** uses the strip + lifting-line model above at every physics step. Not modelled: the propeller slipstream on the wing and tail, wing–body interference. A flexible wing bends and twists under its strips' loads, and its bending changes their angle of attack ([Flexible bodies](08-flexible-bodies.md)). The tail sees only the wing's downwash.
- **3D air (both ways):** with "Add component → 3D air" a part flies in the world in its own flow box (lattice Boltzmann, LES). Each of the part's pieces is laid out in the box at every air step as a moving wall; the air's force and moment on each piece are given back to that piece, to each piece of a flexible part on its own. The part's strip model and its generic drag are then off. Boxes stand in one another in it, each half as wide as the one round it, with cells half as large (three as it comes): the air has room to go round the part, and the small cells are only beside it. The outer box gives the inner one its wind, and the inner one gives its own air back where the two lie over each other, so the part's wake is the same in both. Settings: the box's size in the part's size (10), how many of the smallest cells go along that size (128), the fastest air expected (10 m/s). Limits: the box holds only that part (the floor and other parts are no walls in it); a surface must be at least one cell thick. Validation: [Validation](../guide/12-validation.md), section 5.
- **3D flow (lattice-Boltzmann)** is solved only in the render, at a few instants of the recording (one per half second, at most six), and is not fed back into the flight. The solver is a D3Q19 lattice:
- **Car-like bodies on the render's grid:** a rounded nose a few cells across separates where the real one keeps its flow, and there is no wall model for a boundary layer thinner than a cell: the Ahmed body drags about three times its tunnel value (Validation, section CFD). Over a ground the flow box's bottom face can be a free-slip road (`FloorSlip`); a resting floor's boundary layer at a car's Reynolds number is not resolved.
  - **Collision:** regularized BGK; the non-equilibrium part is rebuilt from its second moment. This stays stable down to a relaxation time τ → ½, so the flow is solved at the **real Reynolds number** (≈ 10⁵ on a 1 m model plane). Eddies smaller than a cell are represented by the Smagorinsky sub-grid model (LES) with C = 0.1, the value for a flow that a body shears. The 0.17 of turbulence far from any body thickened the air next to a round one, which left it too early: a sphere on 20 cells dragged 20 % too much, and drags 12 % too much with 0.1. The section (2D) flow keeps 0.17, its eddies being fewer and larger; a strength given in the API (`cfd.smagorinsky`) holds in both.
  - **Renewing the stress:** in air this thin a cell's stress does not fade; each collision turns its sign. A stress that a corner once put wrong goes on from cell to cell, its sign changing at each, and where it ends, at a box's face or a wall, it leaves a pressure that is not there. So at every step 4 % of the stress is taken from the speeds of the cells round it; density and momentum do not change. A flow viscous enough to damp it by itself (a small Reynolds number per cell) is left alone.
  - **The first gusts:** the air begins with small eddies of 1 % of its speed. In perfectly even air the wake of a symmetric body never woke, and a cube dragged a quarter less than a real one; a square rod in the section (2D) flow took 1.65 where 2.1 is measured, and nothing pushed it across the wind. The gusts are laid once and leave with the flow; in a slow flow they die out.
  - **Walls:** from each part's signed distance function, the true surface position on every lattice link is found and interpolated bounce-back (Bouzidi) is applied. Curved surfaces are seen with second-order accuracy instead of as a staircase. Parts thinner than a cell are represented one cell thick. The air feels a flat face square to the grid where the cells it fills end, so the box's place and the cell size (by 5 % at most) are chosen to put such faces where cells meet, in the world's 3D air as well.
  - **Boundaries:** the inlet is a moving-wall velocity boundary (Ladd) that delivers the exact flow rate. The sides are open at ambient pressure, so air displaced by the parts can leave sideways. What is drawn in comes along with the tunnel's wind, and the faster it is drawn the lower its pressure, by its own ½ρv² and by 2ρUv for the air farther out, which has to follow. The 2 is chosen, not derived: of the shares tried it is the one with which an eddy at a side dies away and a cube's and a cylinder's drag hang least on the tunnel's width (a cube takes 1.05 in one 4 cubes wide, 1.10 in one 8 wide). An absorbing layer along the edges keeps pressure waves and eddies from reflecting back off the boundary.
  - **Domain:** 1.5 assembly sizes ahead, 4 behind, 3.2 across. The force is read once successive averaging windows agree within 1 %.
  - **Trust:** each result's notes give the blockage ratio, the boundary-layer thickness and the y+ of the first cell, and a grid uncertainty (GCI, Roache) from solving the first instant on two grids. When the boundary layer is thinner than a cell, skin friction is under-resolved; the pressure drag of sharp-edged bluff bodies is still valid. The result does not replace a mesh study with an industrial CFD solver.
  - **The air solved over time** (the real air the parts push, with the wind tunnel off) writes its grid in its notes too: the cell size, how many cells the smallest part and the assembly span, and the boundary layer of the part that pushes the air hardest (of the assembly, in the wind) with the first cell's y+. When the smallest part spans under four cells, it says the eddies and the wake around it are not resolved and the force on it is approximate. When the cells were made larger to fit the recording's length and the accuracy, it says so.
  - **A box that goes with what flies:** an assembly that travels more than its own size over the recording and stays together (a plane taking off, a vehicle driving away) has its air solved in a box around it, not in one over its whole path. The box goes with the assembly and solves the air as the assembly meets it: as its speed changes all the air gains as much the other way, parts that go together stand in their cells, undisturbed air comes in ahead and the wake leaves through the trailing face. So a cube going through still air takes the force of the same cube standing in the same wind (a coefficient of 1.1 for both at 2.65 m/s). Cells left by parts that turn or slide past one another are filled with the air round them. Its cells are therefore finer than those of a box over the whole path: 1.52 mm for a 10 mm block falling 0.2 m (1.96 mm in the fixed box), and 22 mm for a thrown glider gliding 10.3 m in 2 s (34 mm in the fixed box), its lift and drag of the same order in both. A 40 mm falling block's drag is still ½ρv²·C_D·A with the box going along (2.91 mN). The render settings' `aero_follow` turns it off.
  - **Propellers as thrust discs:** spinning blades are not resolved on this grid. A 203 mm prop's tips at 90 m/s set the step for a whole flight and overflowed the air. A propeller is given to the air as its disc: its recorded thrust is added as momentum to the disc's cells (within its radius, a cell thick along its axis), pushing the air back along its axis. The step is set by the speed of what flies and by the fastest slipstream ($`2\sqrt{T/(2\rho A)}`$), not by the tips. The box leaves the disc room: two diameters along its axis and one across. An 8520 motor's 55 mm prop on a stand (200 mN) moves the air through its disc at 5.4 m/s; disc theory's $`v_i`$ is 5.9 m/s.
  - **The box's faces:** where the air leaves, it leaves at its own velocity and ambient pressure. Where it flows in, it comes from the still (or windy) air outside. Fed the edge's own inflow back, the air a prop's slipstream drew in through a face fed itself and ran away to 0.3 of the lattice's speed.
  - **Overflow:** every frame's fastest cell is measured. When it nears the lattice's speed of sound (0.35), the air stops, and the frames that had already begun to overflow (faster than 0.25) are dropped; the render never draws an overflowed frame as flow. The note says how many frames remain.
- **Validation tests** run with every release. All the numbers are on the [12. Validation](../guide/12-validation.md) page:
  - Poiseuille channel flow;
  - the Schäfer–Turek DFG cylinder benchmarks: 2D-1 (Re 20) drag within 1 %, 2D-2 (Re 100) Strouhal number within 0.1 %;
  - sphere drag at Re 20 and Re 100, 8–11 % above the standard drag curve (Schiller–Naumann), a finite-domain effect;
  - in FEM, thermal expansion and the inertia-relief balance of a freely accelerating bar.
  Flow at model-aircraft scale has not been validated independently (wind tunnel or flight data) yet.
- **Parts inside a closed body:** parts inside a hollow body (a shell) do not see the air; the drag is on the shell's outer faces.

## Wind and turbulence

Random gusts filtered to first order with the Dryden model are added to the mean wind, along it, across it and up, so the same wind brings the same gusts from whichever side it blows. Wind changes the drag, the angle the wings see and [convective cooling](03-heat.md).
