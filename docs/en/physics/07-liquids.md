# Liquids

Water, oil, honey and other liquids are solved as particles in the world. Each particle carries an equal share of the liquid's mass. The particles rest at the real density and flow with the real viscosity and surface tension. The liquid pushes on solid parts and the parts push back: a glass carries the weight of its water, and a part dropped into water feels buoyancy.

## The liquid itself: position-based fluids (PBF)

Incompressibility is one density constraint per particle (Macklin & Müller 2013). It is solved like every other XPBD constraint in the scene, such as the cables' wire.

- **Density:** an SPH sum over the neighbours, $`\rho_i = \sum_j m\,W(\lVert x_i - x_j\rVert, h)`$. $`W`$ is the cubic-spline kernel; $`h`$ is twice the particle spacing, which gives about 33 neighbours.
- **Particle mass:** $`m = \rho_0 / S_0`$, where $`S_0`$ is the kernel sum of a perfect cubic lattice. A resting liquid is therefore exactly at the real density.
- **Constraint:** $`C_i = \max(\rho_i/\rho_0 - 1,\ 0)`$. Pressure only pushes; the free surface stays free.
- **Correction:** $`\lambda_i = -C_i / (\sum_k \lvert\nabla_k C_i\rvert^2 + \varepsilon)`$ and $`\Delta x_i = \tfrac{m}{\rho_0}\sum_j (\lambda_i + \lambda_j)\nabla W_{ij}`$. This is iterated a few times per substep: 4 in the live view, 5–12 in a render.
- **Pressure the same every way:** each pair pushes along its own line, so a particle's pushes carry the stress $`\lambda_i S_i`$, where $`S_i = -\tfrac{m}{\rho_0}\sum_j \tfrac{W'(r)}{r}\,r\otimes r`$ is how its neighbours lie. An arrangement that has been sheared carries more one way than another. Water in rows between narrow walls then held shear as a heap of grains does, and stood 25–60 % off its level. Each particle's pressure is weighed with the inverse of its $`S_i`$, which leaves $`\lambda_i`$ alone; a wall gives its share across it ($`2\pi\int_d^h z^2 W\,\mathrm{d}z`$). Where a particle's surroundings are empty (a free surface, an edge, a drop in the air) its pushes stay as they are.
- **The line a push takes:** a pair pushes along the line between where the two stood at the substep's start, and a wall along its normal as it stood then. The velocity is taken from the move, and only such a push turns the liquid no more than it should. $`S_i`$ is summed along the same lines. Summed along the lines at the substep's end, what the flow had sheared in that substep, times the pressure, was a shear stress: an artificial viscosity of $`\nu \approx p\,\Delta t/\rho`$, at the bottom of 50 mm of water some 500 times its own. And with a wall pushing along its normal at the end, water turning with its vessel was braked by its own pressure. How hard the pair pushes is weighed by how far apart the two stand a millisecond into the substep, however long it is. Weighed at its end, sloshing water lost another 0.5 % of critical damping for every millisecond of the substep; weighed at its start, nothing stills the particles, and still water quivers at 30–50 mm/s.
- **The rounds' shares:** in a liquid followed live each particle's $`\lambda`$ gathers over the rounds. The first begins with 0.4 of what the last substep came to, the second is the coarse level's (below), and those after it take 0.7 and 0.4 of the correction they find. Where no particle carries pressure there is no coarse level, and the shares are 0.7, 0.4 and 0.5. What it does not begin with is found anew each substep from how far the water stands pressed together. In a render the rounds go on until the tolerance is met.
- **The coarse level:** a round carries a push no farther than the neighbours, and the weight of deep water has to reach its floor. In the second round the wide, smooth part of the pressure is found on nodes 8 particle spacings apart: $`\lambda_i = \sum_a N_a(x_i)\,\Lambda_a`$, $`N_a`$ the node's trilinear share. $`\Lambda`$ makes the compression each node weighs vanish under the very pushes the particles give each other: $`A\,\Lambda = -\sum_i N_a C_i`$, $`A = \sum_i G_i^\top G_i`$, $`G_i`$ how far the particle moves for a pressure of one at each node (the walls' images are in it). It is solved by conjugate gradients, and the particles' own rounds take the rough rest. A particle at a surface, which carries no pressure, takes no part. In water held together by its surface tension the pressure climbs to 200 Pa within two layers of particles, which the nodes cannot follow; each particle's share is weighed by its own pressure over that of its nodes (a mean over 20 ms, at most 1.5). Without this level 50 mm of water in 2 mm particles stood 1.8 % too dense, 150 mm 3.8 % and 200 mm up to 7.6 %; all are within 0.01 % now. With the smooth part no longer left to the rounds a step takes no longer, and in deep water less.
- **The substep follows the pressure:** a particle out of its place by δ is pushed on by the pressure, by a share of δ that goes with $`p\,\Delta t^2/(\rho s^2)`$; where that comes near a half, still water flies apart. The substep keeps it under 0.3: 1 ms down to 120 mm of water in 2 mm particles, shorter below that.

**Divergence-free solver (experimental, off).** `LiquidBody.DivergenceFree` (in a world, `LiquidQuality.DivergenceFree`) solves the pressure at the velocity level (DFSPH; Bender & Koschier 2015). Each substep runs two solves. First the velocity field's compressing divergence is removed; then gravity, viscosity and surface tension act; then the density the velocities would leave at the substep's end is brought back to the rest density. Both are Jacobi iterations with the α factor, and the walls are the same density maps. The position-based solver takes velocities from the moves it corrects, so it dissipates more the longer the step. A weightless drop stretched 15 % does not ring at 1 ms substeps, and at 0.1 ms it only creeps back. With Akinci's surface tension (`TensionModel.Akinci`: a cohesion that pushes apart up close and pulls further out, and a curvature term from the neighbours' surface normals), the drop rings and keeps its energy. It rings at 7.5 Hz at γ = 64σ (Rayleigh: 10.9 Hz). The mode's energy passes to the particles' own motion: the mode dies within a few swings, while the total kinetic energy stays. Calibrating γ against σ and this mixing are still open. The default is the position-based solver.

## Walls

**A wall is a mirror.** Behind it stands the image of the liquid before it: two particles $`d_i`$ and $`d_j`$ from the wall are $`r'^2 = r^2 + 4\,d_i d_j`$ apart through the mirror, and each particle sees its own image too. An image carries the same pressure, and the same stress as the mirror shows it. In a corner two walls are mirrors of each other as well, and the images of images stand there; at a corner of 120° the two walls' own images fill all that is behind, and wider yet each wall's reach to the plane between them. A wall that nowhere stands out of a nearer one's plane is no wall of its own (the next board of the same wall, a table under a glass), and one that runs on behind the corner is there with its face, not with its hidden edge: still water comes to rest in tanks of boards, tiles and six or eight walls too. A wall taken as a half-space of liquid at rest (the map below) knows nothing of how the particles before it lie: where the flow thins the water along a wall it goes on giving what it gives an even layer, the contact at half a spacing bears the pressure, and a contact only takes energy. The image thins and thickens with the layer. The contact waits at 0.8 of half a spacing and holds only a particle thrown at the wall or pressed there from one side. Nothing passes a gap half a particle wide; one three quarters of a particle wide lets less through than a real one would.

In the divergence-free solver a wall is a density map.

### Density maps

Every solid part and the ground contributes the density of the liquid a wall would hold back (Koschier & Bender 2017). The contribution is a function of the particle's distance $`d`$ to the wall, assuming the wall is locally flat:

```math
\rho_\text{wall}(d) = \frac{m}{s^3}\,\Phi(d), \qquad \Phi(d) = \int_{z>d} W\,\mathrm{d}V = \int_d^h A(z)\,\mathrm{d}z, \qquad A(z) = 2\pi\int_z^h W(r)\,r\,\mathrm{d}r
```

$`\Phi`$ and $`A`$ are tabulated once. This has three consequences:

- The wall carries the hydrostatic pressure of the liquid behind it.
- A particle is pushed back without ever touching the wall.
- The reaction to that push is the force on the wall's body.

The liquid is stepped before the bodies, against where their speeds take them over the step, and its push acts on them in that same step. Stepped after them, its push came a step late: a steel stone landing on the floor of a glass under water was pushed by the water it squeezed against the floor while it was already springing back, and left the floor faster than off the dry glass (0.59 m/s at a 0.125 ms substep). Now a film of water under a landing block damps it: the stone rises off the floor at 0.05 m/s at both 0.5 and 0.125 ms, against 0.61 m/s off the dry glass.

**What moves in the liquid is solved with it.** Water met by a piston does not go at the piston's full speed: the piston slows as it sets the water going. Each round of the pressure therefore moves the body too, by what has pushed it so far,

```math
\Delta v = \Delta t\,\left(a + m^{-1}(F + F_\sigma)\right)
```

$`F`$ is the pressure's push and twist, $`m`$ the body's mass and inertia (those of everything welded to it), $`a`$ what else speeds it up, gravity first, and $`F_\sigma`$ what the liquid's surface and viscosity gave it in the last step. A round's pushes are found against a wall that stands, so in it the body goes only as far as it goes with the water it takes along, $`m\,(m + M)^{-1}`$ of the way; the coarse level's equations hold its six motions themselves. $`M`$ is gathered over the face it wets as $`\rho\,\ell\,n n^T`$, with $`\ell`$ a quarter of the root of the face it turns to the water, whichever way it goes and turns: a sphere's $`\tfrac{1}{2}\rho V`$ and a square plate's $`0.455\,\rho a^3`$ within 10 %. What the last round leaves between body and water is shared out between them in the same way. The body gets all of the push in the same step, to the last digit.

- **What bears a body bears it in the liquid too:** the contacts of the bodies' last step, with their friction, and those it is about to reach. A 26 g cup on a table stands still with 295 g of water in it.
- **A body goes on at its speed.** Where it is not where the liquid thought, because a table has stopped it since, that is no motion of its own: the difference is made good over 20 ms, and so is what the rounds leave pressed together over what they mostly do. Taken for motion, the millimetre a dropped cup's water had gone too far threw the water back up, up to four times as fast as it had come. Sixteen cups and boxes of five liquids dropped from 5 to 60 mm: their liquid goes up at 0.12 of the speed it lands with at most.
- **In the divergence-free solver** the body's walls are part of the pressures, and it gets the push that speeds it up together with its water, $`F' = m\,(m + M)^{-1}\,(F + R)`$. What is held back, $`R \leftarrow F + R - F'`$, is owed to it: over the steps it gets all of the push.

That reaction is kept on the surface too: in cells two particle spacings wide in the body's own frame, each cell's push over the area it wets there (the volume of each particle lying against the face over the thickness of the layer from the face to half a spacing beyond it: a spacing² at rest), it makes a pressure map (the render colours a wetted surface with it; it is recorded step by step). A floor and the wall that rises from it are separate cells even where they meet. A cell's area is the surface it wets, so a cell a curved wall only grazes, or one half dry at a floor's rim, reads its own pressure. The map's cells together carry the body's whole force. On the side wall of 6 cm of still water the pressure is within 3 % of ρ·g·d at every depth; the floor of a glass holding 3 cm of water reads ρ·g·H within 2 % from its middle to the foot of its wall (295 Pa in the middle, 290 at the rim, for 294).

Simple flat-faced bodies (a box, the ground) use this flat-wall formula. For bodies made of pieces or meshes (a glass), the kernel integral of the solid itself is precomputed on a grid in the body's frame: $`\Phi(x) = \int_\text{solid} W(\lVert x - y\rVert)\,\mathrm{d}y`$, each cell's solid share taken from the signed distance and convolved with the kernel. The inside corner of a glass, its thin wall and a part behind that wall then press as much as they really do. Of two flat faces facing the same way, the one behind adds no pressure: it lies in the nearer one's shadow. Particles with a wall between them are no neighbours, however thin it is: what stands on its two sides is pressed by the wall alone.

The distance comes from each body's signed distance function. For bodies made of pieces or meshes, such as a glass built from 25 convex pieces, it is sampled once on a grid in the body's own frame. The cell is a third of the particle spacing. A query is then a trilinear interpolation, and the normal is the field's gradient.

**No tunnelling:** a particle may not cross a solid within a step. This is judged in the body's own frame, because the glass may be turning. The distance can change by at most the distance moved, so a particle whose clearances at both ends together exceed its move skips the exact ray test; most particles pass this cheap check.

## Viscosity and surface tension

- **Viscosity:** the liquid's real kinematic viscosity $`\nu = \mu/\rho`$, using the SPH Laplacian of Morris et al. (1997):

  ```math
  \frac{\mathrm{d}v_i}{\mathrm{d}t} = \sum_j \frac{2\nu\,m}{\rho_j}\,\frac{r_{ij}\cdot\nabla W_{ij}}{r_{ij}^2 + 0.01\,\ell^2}\,(v_i - v_j)
  ```

  It is taken implicitly, so honey ($`\nu \approx 7\cdot10^{-3}`$ m²/s) is stable at the same step. In a thin liquid one pass over the neighbours does. In a thick one, where a particle would take more than about a twentieth of its neighbours' speed in a substep, one pass takes from a particle what no neighbour gets: honey sank between two plates up to five times too fast. There all the particles, the walls and the bodies that move in the liquid are solved together (conjugate gradients, each pair with one weight both ways), and what one loses another gains.

  The wall is a no-slip boundary moving with its body: at its face the liquid goes as fast as it. The liquid's image behind it goes on along that line, at $`-z/d`$ of a particle's speed $`z`$ behind the face when the particle is $`d`$ before it, so the wall's share is $`\tfrac{2\pi}{d}\int_d^h z\,W(z)\,\mathrm{d}z`$. The eddies' share (below) is over a half-space at rest, $`2\pi\int_d^h W(z)\,\mathrm{d}z`$. A slab of honey, glycerol or oil in six layers between two plates sinks 5 to 12 % faster than the theory of a rectangular duct, and the plates bear all of its weight.
- **Turbulence finer than the particles:** at a few millimetres and metres a second, water is turbulent below the particle spacing. Those eddies carry momentum between neighbours far faster than its own viscosity does. Smagorinsky's eddy viscosity gives them, $`\nu_t = (C_s\,\Delta)^2\,|S|`$: $`C_s = 0.12`$ (Dalrymple and Rogers 2006, for SPH), $`\Delta`$ the particle spacing, $`|S| = \sqrt{2\,S:S}`$ the strain rate from the neighbours' velocities. It is added to each pair's viscosity ($`\nu + \bar\nu_t`$) and to the wall's. In slow flow it is next to nothing; in a jet or a splash it grows. Without it, the water squeezed out at 6 m/s from under a block landing on a glass's floor ran up the wall and left the glass as a single particle.
- **Surface tension:** a particle lacks energy where liquid lacks round it. With a smooth kernel that reaches four spacings, $`w(r) = \tfrac{315}{64\pi H^3}\left(1 - r^2/H^2\right)^3`$ and $`H = 4s`$, the share of its surroundings that is liquid is $`\varphi_i = s^3\sum_j w(r_{ij})`$, and the surface's energy is

  ```math
  E = \frac{\sigma s^2}{\Lambda}\sum_i (1 - \varphi_i)
  ```

  $`\Lambda = \tfrac{1}{s}\int_{z>0} z\,w\,dV = \tfrac{63}{512}\,H/s = 0.492`$ is what the particles under one $`s^2`$ of a flat surface lack together, so that a square metre costs the liquid's real $`\sigma`$. (Under the face of a cubic lattice it is 0.466, but a liquid does not lie so.) Its slope is a pull between every two particles, $`\propto (1 - r^2/H^2)^2\,r`$. Inside the liquid the pulls cancel; at a surface, in a thin sheet and along a stream they hold the liquid together. The reach matters: pulls that end at two spacings hold their arrangement like springs. With those a drop rang at three quarters of its period, and in a shallow glass tank the slosh lost 70 % of its height in each swing (19 % of critical).

  A layer one particle thick, or thinner, is given what its energy lacks of the two surfaces it has: $`2\sigma`$ a square metre down to about half a spacing, less what the wall under it gives back, so a film on a wall draws together with $`\sigma(1 - \cos\theta)`$ however far it is spread. Its floor drags it by its own thickness, $`3\nu/h^2`$, not by a particle's.

  $`\sigma`$ follows the liquid's temperature: water and what is mostly water by the IAPWS equation (72.74 mN/m at 20 °C, 58.91 at 100 °C), ethanol, glycerol, oil and honey by their measured slopes (0.06–0.08 mN/m per kelvin).
- **Capillarity:** its surface tension moves the liquid by itself, followed live as in a render. A weightless drop let go stretched goes round and swings at Rayleigh's period: 5 mm in particles of 0.5 mm in 90 ms for 92, 12 mm in particles of 2 mm in 366 for 342. Water climbs in a narrow gap: between two glass legs of 3 and 9 mm the levels stand 3.0 mm apart for the law's 3.0, in PTFE −1.1 for −1.1. Water 16 mm deep in a 63 mm glass tank sloshes at 0.99 of its frequency and its swing dies away at 5.9 % of critical (the boundary layers' 1.3 %, its edge's hold on the glass 3.5 %).
- **Wetting:** each wall pulls like a liquid-filled half-space, scaled by $`(1 + \cos\theta)/2`$ and by 1.027 for the liquid's lying in rows beside it. This gives Young–Dupré's work of adhesion $`W = \sigma(1 + \cos\theta)`$. A puddle of 0.7 mL lies as deep as Young and Laplace's drop of its volume to 3 %. It draws along its own normal and by its distance alone, so it drives no flow along itself. Of what lies past two walls at an angle, half goes to each; how thick a wall is does not matter, only its face. The contact angle $`\theta`$ comes from the body's material:

  | Material | Glass | Steel | PLA | ABS | Acrylic | Wood | Rubber | PTFE |
  | --- | --- | --- | --- | --- | --- | --- | --- | --- |
  | Water contact angle θ | 25° | 70° | 75° | 80° | 70° | 60° | 100° | 110° |
  | Advancing / receding | 35 / 8° | 79 / 60° | 90 / 59° | 90 / 70° | 78 / 61° | 69 / 50° | 118 / 83° | 118 / 103° |

  Oil and alcohol wet most surfaces better (≈20°). The wall carries the liquid's pull as a reaction.
- **What holds a drop:** a drop's edge moves out only past the advancing angle and in only past the receding one. Each metre of it resists by up to $`\tfrac{1}{2}\sigma(\cos\theta_r - \cos\theta_a)`$, square to itself. A drop on a slope stays up to Furmidge's tilt, $`m g \sin\alpha = \sigma\,w\,(\cos\theta_r - \cos\theta_a)`$, and slides past it. Spilt water that has parted into drops stays where it is; a puddle that spreads slowly stops at the advancing angle's height, one that draws together at the receding one's. The edge on a tank's wall holds as well and damps the sloshing. The angles of glass, acrylic, nylon, PET, PLA, PTFE and rubber are measured; the receding angle of the others is from $`\theta_r = 0.9\,\theta_a - 11.5°`$, a line through the measurements of many surfaces. All are for clean, smooth surfaces.
- **Air drag:** particles exposed to the air (spray, drops, thin streams) are dragged by the world's air. Each one is treated as a sphere of its own volume, with the drag coefficient from Schiller–Naumann ($`C_D = 24/Re\,(1 + 0.15\,Re^{0.687})`$, 0.44 above Re 1000). The wind is included. The bulk of the liquid shields itself.
- **Squeeze film:** two surfaces closing through the liquid squeeze it out of the gap, and its viscosity holds them back. A gap narrower than a particle holds no particles, so each wet contact patch gets the film from Reynolds' lubrication, at the patch's centre. A patch is wet where a particle beside it touches both surfaces with no other body in between: what is in a cup does not wet the table under it. A face on a face is a disc of the patch's area, against its closing speed, $`F = \tfrac{3\pi}{2}\,\mu R^4 v / h^3`$ (Stefan), and against its tilt, $`M = \tfrac{\pi}{8}\,\mu R^6 \omega / h^3`$. A curved body is a sphere, $`F = 6\pi\,\mu R^2 v / h`$. Each is an implicit damper solved with the contacts, so it holds however narrow the gap; below 10 µm the surfaces' roughness meets. It fades out as the gap widens to a particle, where the particles carry it. It pulls as the surfaces part, up to the ambient pressure over the film, where the film cavitates. Its work is the contact's heat. A disc settling onto a floor through water follows Stefan's law to 0.6 %, a ball settling through honey the sphere's law to 0.6 %. An edge or a corner (no patch area) has no film.

| Liquid (20 °C) | Density (kg/m³) | Viscosity (mPa·s) | Surface tension (mN/m) |
| --- | --- | --- | --- |
| Water | 998.2 | 1.002 | 72.8 |
| Sea water | 1024.8 | 1.08 | 73.5 |
| Ethanol | 789.3 | 1.20 | 22.3 |
| Milk | 1030 | 2.0 | 45 |
| Sunflower oil | 919 | 55.8 | 33.5 |
| Glycerol | 1261 | 1410 | 63.4 |
| Honey | 1420 | ≈10 000 | 50 |

## Time step

No particle moves more than 0.3 spacing in a substep (the CFL condition). As the liquid speeds up, the number of substeps rises on its own.

The particles' pulls are stepped explicitly, so a substep is no longer than 0.55 of the time of a capillary wave on one particle either: $`\sqrt{\rho s^3/2\pi\sigma}`$ (Brackbill, Kothe and Zemach 1992), for water 4.2 ms at a spacing of 2 mm, 1.5 ms at 1 mm and 0.52 ms at 0.5 mm. In particles of 1.15 mm and coarser that is over 1 ms. Up to 0.6 of it still water goes at about 1 mm/s, at 0.7–0.9 at 10–40, and at twice it, it leaves its vessel. The laying down before the world starts keeps to the same limit.

**The live view** is interactive:

- The liquid (about 3000 particles, 4 iterations) is solved every 3 ms while it is quiet, and with every physics step of 1 ms once a particle or a wall would go more than 0.3 of a spacing in that time, or something it carries is about to come down on something. At 3 ms still water keeps its mean density and its weight on the floor; the particle pressed together most is 1.2 % too dense, 0.3 % at 1 ms. Where the water's pressure asks for less, the step is shorter too (above: the substep follows the pressure). It is solved ahead of the bodies by its own step, against where they are going, and pushes them all that time, so they get exactly the impulse the liquid gave.
- Still water in a still glass sleeps.

**A render** computes everything in full, however long it takes:

- The liquid's substep goes by how far apart its particles are: at most 0.5 ms on Fast, 0.25 on Standard, 0.2 on Precise and 0.1 on Reference, and there is no sleeping.
- With **Accuracy** on **Automatic**, the path of the liquid's middle counts too when two steps are compared (the difference may be a tenth of its way, or 0.5 mm).
- When the world starts, the liquid is laid out on a lattice that fills its whole volume (a whole number of layers in height), its mass is set to ρ(T₀)·V at its starting temperature's density, and the density constraint is projected without time passing: the water starts still, at its real mass and density.
- The pressure is iterated until the largest compression falls below a tolerance (0.2 % on the finest everyday setting, 0.05 % on Reference), not for a fixed number of iterations.
- It uses 8 000–120 000 particles depending on the accuracy setting (40 000 on Hassas).
- The surface is extracted on a finer grid.

## Look

The surface is built from the particles in four steps:

1. Particle centres are smoothed towards their neighbours (Yu & Turk 2013), which flattens a resting surface.
2. Each particle's kernel is stretched along the principal axes of its neighbours' covariance. These are Yu & Turk's anisotropic kernels:
   - flat in a thin sheet;
   - long along a thin stream;
   - round inside the liquid.

   A sheet spreading over a dry floor and a falling stream therefore read as continuous.
3. The field $`\phi = \sum_j W(\lvert G_j(x - \bar x_j)\rvert)\det G_j / S_0`$ is sampled on a grid.
4. The surface $`\phi = 1/2`$ is extracted with surface nets; normals come from the field's gradient.
5. Particles flying alone, with fewer than two neighbours, are drawn as drops. In the live view each drop is stretched along its velocity by the streak a real camera would record in a 1/60 s exposure, so a thin falling stream reads as a stream rather than separate beads.

WPF has no shaders, so the optics are computed per vertex:

- The Fresnel reflectance towards the camera uses Schlick's approximation; for water $`F_0 = ((n-1)/(n+1))^2 \approx 0.02`$.
- Looking straight in, the liquid is nearly clear and shows its own colour.
- At grazing angles it mirrors the sky.
- A sharp highlight carries the sun.

Glass and acrylic parts are drawn after the liquid, so water shows through a glass.

## Several liquids

Liquids that touch are solved as one. Each keeps its own mass, temperature, measurements and books; in the step their particles stand in one solver.

- **Pressure:** every particle has the same volume, so the constraint counts volumes, not masses (Solenthaler and Pajarola 2008). A pair's pushes are equal and opposite, and each particle moves by its own liquid's $`1/\rho`$. The floor under oil on water carries $`\rho_1 g h_1 + \rho_2 g h_2`$ within 0.1 %.
- **Tension between them:** a pair of two liquids pulls with $`\sigma_1 + \sigma_2 - \sigma_{12}`$, the work that parts them. $`\sigma_{12}`$ is 26 mN/m between sunflower oil and the others ([measured on water](https://doi.org/10.3390/pr9112002)) and 0 between those that mix.
- **Viscosity:** a pair of two liquids drags by the harmonic mean of theirs.
- **Heat:** it passes through a film of each in series, as to a part a liquid wets. Only what lies under the open air evaporates.
- **Particle size:** liquids solved as one have one spacing. Those drawn against or over each other are given it when the world is built. So are a running tap and what stands within 5 cm of it seen from above, and those whose own spacings are within 1.6 times, as in two glasses one of which is poured into the other. Two drawn over each other: the smaller is there, and the larger has that much less.
- **Two sizes that meet:** the others keep their own spacing until they touch. A particle that touches one of the other size goes over to it if, within three of the larger spacings, there is more of the other's: a glass poured into a pool takes the pool's size as it lands. Its mass, momentum and heat go with it. They wait until they make up a particle, which is put in the nearest free place; the room it needs there is made before the step and gives no speed. Of another kind, what goes over is a second liquid of its own kind at that spacing, and a measurement counts the two as one.
- **What it gives:** water drawn in two halves stands as if drawn at once, a tap raises the water it falls into, and 15 mm of oil let go under as much water stands on it within 3 s. Liquids that do not reach each other go as each would alone, to the last bit.

## Open water (a pool, a lake, the sea)

A body with `water` set to a liquid (water, seawater …) is open water instead of particles: a basin over its box, its surface at the box's top, too large to fill with particles. Its surface carries linear (Airy) waves, `water.wave` high, `water.wavelength` long, travelling `water.wavedir` degrees from +x, at $`\omega^2 = g k \tanh(k d)`$ for its depth, and a current (`water.current.x`, `water.current.y`). Every part in it takes Archimedes' buoyancy from the exactly clipped volume under the local surface (tilted to its slope), drag against the moving water (current and wave orbit), damping of its turning face by face and the water it carries as added mass ($`0.5\,\rho V`$), that over the whole jointed assembly it belongs to. A hollow hull displaces its whole outer box below the waterline until water comes over its rim; then it floods and sinks. What lies inside a dry hull takes no buoyancy of its own. A propeller under its surface works on the water's density, as in a particle tank. The same hull floats as deep in a lake as in the particle tank, a box barge rolls at its hydrostatic period and a small buoy rides the waves.

## Where a floating part is held up

- **Open water** (`WaterStability`): the submerged volume and centre of buoyancy, its hull clipped exactly at the surface, and the centre of gravity. It also gives the metacentric heights about the part's own two horizontal axes: BM is the centre of buoyancy's shift as the water plane heels a milliradian at constant displacement (I_waterplane/V for any hull), and GM = BM − BG. A 400 × 300 × 100 mm box barge at half the water's density: B 25.00 mm above its keel, GM 125.00 and 241.67 mm, exactly KB + B²/(12T) − KG.
- **Particle liquid** (`LiquidPush`): the push and twist on a part, and the centre of pressure on their line of action (F × M/|F|² from its centre). On a tank's side wall it acts 19.7 mm up for 60 mm of water (a third: 20.00).

## Validation

The numbers are on the [12. Validation](../guide/12-validation.md) page:

- **Water at rest:** 6 cm of water presses on a side wall with its hydrostatic force within 0.5 %. The interior density is within 0.1 % of the real density, and the largest compression is under 1 % (0.01 % at a render's 0.1 ms step).
- **Start:** the water in a glass has exactly its ρV mass (at the room's 25 °C, ρ 997.05 kg/m³) and is still when the world starts.
- **Free container:** a free container on the floor carries the weight of its water within 0.1 %.
- **Dam break:** the surge front runs 3–8 % ahead of the Martin & Moyce (1952) experiment. Numerical methods usually lead this experiment, because its gate was not removed at once.
- **Evaporation:** a square metre of water evaporates within 6 % of Shah's (2012) correlation of measured pool evaporation (water at 25–80 °C, a room at 20–25 °C). A small dish evaporates faster per square metre, its boundary layer being thinner.
- **A sinking block:** a steel block let go in a glass of water reaches the floor, lands on the film of water under it without bouncing and stays in the glass. The water closes over it and throws a drop or two up, now and then over the rim. A particle caught between the block and the floor gained speed as each wall pushed it into the other; it left at 27 m/s and threw the block out of the glass. Now only the part of a wall's push that stops the particle against the wall (an inelastic contact) gives it speed and the wall a reaction; the rest only frees it from the overlap.
- **A floating hull:** a hollow 100 × 60 × 40 mm PLA hull with 2 mm walls, carrying 100 g, floats 0.1 mm deeper than Archimedes says (24.2 mm, theory 24.1; particle spacing 5 mm). Tipped 10° with its load on its floor it rights itself within 0.3 s; with the load on a 60 mm post (the centre of mass above the metacentre) it capsizes.
- **Draining through a hole (Torricelli):** a tank empties through a 16 mm slot at its floor as √h = √h₀ − Cd·A·√(2g)/(2·A_tank)·t. The particles give Cd 0.566 with four of them across the slot and 0.579 with 5.3; the shortfall is the resolution's, first order in the particles across, and tends to 0.617 (a sharp-edged orifice's 0.61). A gap narrower than a particle holds the water: the liquid is solved at its spacing, so a leak through a crack finer than it is not seen (`OrificeTests`).

## Temperature, density and boiling

A liquid has one temperature (it is taken to mix); it exchanges heat with the parts it wets and with the air over its free surface ([Heat](03-heat.md)).

- **Viscosity:** Andrade, $`\mu(T) = \mu_{20}\,e^{B(1/T - 1/293.15)}`$; up to its boiling point (250 °C at most).
- **Density:** water by Kell's (1975) equation, within 0.01 % of the tables from 0 to 100 °C; the other liquids $`\rho(T) = \rho_{20}/(1 + \beta\,(T - 20))`$. The particles keep their mass and the constraint's $`\rho_0`$ is the temperature's: a warming liquid expands. A liquid placed warm holds $`\rho(T_0)\,V`$.
- **Evaporation:** a liquid evaporates off its free surface below its boiling point too. Between the surface and the air there is a horizontal surface's natural convection (Lloyd and Moran: $`Nu = 0.54\,Ra^{1/4}`$, $`0.15\,Ra^{1/3}`$ for $`Ra > 10^7`$; the air over it is lighter for its warmth and for the vapour in it; at least 2 W/m²K, since a room's air is never quite still). The vapour goes with the same flow (the Chilton–Colburn analogy):

  ```math
  \dot m = \frac{h}{\rho\,c_p\,Le^{2/3}}\,A\,(\rho_{v,s} - \rho_{v,\infty})\,\frac{\ln\big((1 - x_\infty)/(1 - x_s)\big)}{x_s - x_\infty}
  ```

  $`\rho_{v,s}`$ is the saturated vapour's density at the surface's temperature, $`\rho_{v,\infty}`$ the room's humidity's. The last factor is the vapour's own outflow through the still air near boiling (Stefan; a third more off 80 °C water). What evaporates takes its latent heat from the liquid and leaves its surface a particle at a time. The surface is the area the liquid covers seen from above (a glass's mouth, a puddle's top). The room's humidity comes from the world's atmosphere settings (dry air by default).
- **Boiling:** a liquid's vapour pressure follows Antoine's equation, $`\log_{10} p = A - B/(C + T)`$ (p in mmHg, T in °C; in sea water and milk what is dissolved lowers it by 1.9 % and 1 %, Raoult). A liquid boils where its vapour pressure meets the air's: water at 99.997 °C at sea level and at 93.4 °C at 2000 m in the world's atmosphere settings. It does not rise above its boiling point: at each thermal step the net heat flowing in at that temperature, $`P`$, goes into vapour, and $`\Delta m = P\,\Delta t / L(T)`$ leaves its surface, its highest particles first. The latent heat falls as it warms (Watson, $`L \propto (T_c - T)^{0.38}`$: water 2.49 MJ/kg at 20 °C, 2.257 at 100 °C).

| Liquid | ρ (20 °C, kg/m³) | β (1/K) | Boils at (1 atm) | L (MJ/kg, boiling) |
| --- | --- | --- | --- | --- |
| Water | 998.2 | Kell | 100 °C | 2.257 |
| Sea water | 1024.8 | water's curve | 100.6 °C | 2.26 |
| Ethanol | 789.3 | 1.09·10⁻³ | 78.4 °C | 0.846 |
| Milk | 1030 | water's curve | 100.2 °C | 2.26 |
| Sunflower oil | 919 | 7·10⁻⁴ | does not boil | — |
| Glycerol | 1261 | 5·10⁻⁴ | 290 °C | 0.97 |
| Honey | 1420 | 5·10⁻⁴ | does not boil | — |

## Vapour, mist and condensation

The air over a liquid hot enough for its steam to show (mixed with the room's it would hold more than 0.4 g/m³ of mist) is **solved** (`WorldPhysics.Steam.cs`, `Mechanics/AirFlow.cs`). Weaker evaporation goes in puffs, by the rules further down.

The solved air:

- **Grid:** a box round the liquid. Its cells are a fifth of the surface's radius over it and grow outward and upward; its lines lie on the glass's rim and at the lid. Where a surface passes between two cells' middles, the face between them is shut: a glass or a lid far thinner than a cell does not leak.
- **Flow:** an incompressible gas driven by its own weight. Each cell's air is lifted as much as its temperature, vapour and mist make it lighter, $`g(\rho_{room} - \rho)/\rho_{room}`$; the pressure makes the velocity keep its volume (conjugate gradients with a multigrid preconditioner). Only the vapour's own volume comes in, and that of what condenses goes out. Vapour, heat, momentum and eddies go with the air through the faces; none of them is lost.
- **Eddies:** those smaller than a cell are carried as their energy $`k`$ and the rate it turns to heat at, $`\varepsilon`$: $`\nu_t = 0.09\,k^2/\varepsilon`$. $`C_{\varepsilon 1}`$ is the 1.60 of round flows: a rising plume takes in air as measured ones do ($`\alpha = 0.10`$; measured 0.10–0.12), and a ball of warm air let go widens in step with its height while its height's square grows evenly with time. The still room's own eddies (2 cm/s) make the steam sway a little.
- **Temperature, vapour and mist:** a cell is in one balance with the water and the heat in it: what is more water than its air can hold is mist, and has given that air its latent heat. Hot saturated air mixing with cold air supersaturates; that is why steam is seen. The densest cell over a 95 °C glass holds 8.9 g/m³ of mist; the top of the mixing line is 10.1.
- **Parts:** the air beside a part gives it heat or takes it (at its speed there, a plate's laminar layer; in still air its own convection) and is slowed by it. On a surface below its dew point the vapour condenses by the heat–mass analogy, quickened by its own flow to the surface where vapour is most of the air (Stefan, $`\ln\frac{P - e_s}{P - e_\infty}`$). The part takes its latent and its sensible heat.
- **What leaves the box** goes on as puffs and mixes into the room once it has thinned. Its mass is booked to the last digit at every step.
- The air runs on a core of its own beside the rest of the physics, 20 steps a second; its result is the same whenever it finishes.

The picture of the steam is drawn from these cells: light is dimmed along the droplets' extinction $`\beta = 3\,LWC/(2\,\rho_l\,r_d)`$ ($`r_d = 5`$ µm), and the sun's and the sky's is scattered. What is finer than a cell comes from a texture carried along by the flow at the eddies' own size and speed, which leaves the total mist as it is. `render.frame` with `style: real` draws the same volume, and recorded runs replay it.

The puffs:

- **Leaving:** a puff is air saturated at the liquid's temperature, as big as holds that vapour ($`V = m/(\rho_{sat} - \rho_{room})`$), rising as fast as the vapour leaves the surface (Stefan's flux; ~0.1 m/s off boiling water). It leaves the liquid's pools' free surface, over the highest particle of a column picked at random: the vapour leaves the surface evenly. A pool is a part whose particles are joined to neighbours within a spacing and a half and that holds a tenth of the liquid or more. A splash thrown under a lid or the glass's rim, or a drop hanging there, is not the surface, and boiling does not take its particles from there either.
- **Motion:** it is buoyant for its warmth and for its vapour (water vapour is lighter than air, 18 g/mol; ethanol's heavier, 46 g/mol: it spills over the glass and stays low). The air's drag is a sphere's ($`C_D = 0.5`$); the wind carries it.
- **Mixing:** like a rising thermal it widens by 0.2 of the way it goes, and in a still room it spreads by eddies ($`K = 2 \cdot 10^{-4}`$ m²/s). The air it takes in comes at the room's temperature and humidity; the puff cools and thins.
- **Mist:** where a puff holds more vapour than its air can at its temperature, the excess condenses to droplets and its latent heat warms the puff. Hot saturated air mixing with cold air supersaturates; that is why steam is seen. Thinned, the mist evaporates again. What is seen is the droplets' extinction, $`\beta = 3\,LWC/(2\,\rho_l\,r_d)`$, with fresh steam's $`r_d = 5`$ µm droplets.
- **Condensation:** a puff touching a part below its dew point condenses on it by the heat-mass analogy ($`h/(\rho c_p Le^{2/3})`$ over the face it covers) and gives it its latent heat and the sensible heat of its warmth; its mist settles on it too. A puff cannot pass through a lid; it spreads under it.
- **Drops:** the condensed film gathers as far apart as a film hanging under a surface breaks into drops (the Rayleigh–Taylor wavelength $`2\pi\sqrt{2}\,l_c`$, 24 mm for water). Two liquids' condensates on one part, or one on the room's dew, gather, dry and drip apart. At Tate's mass ($`2\pi\,l_c\,\sigma \cdot 0.6/g`$: water 75 mg, ethanol 15 mg) it falls from there as the liquid's own particles and joins the liquid's heat at its own temperature. A boiling liquid loses its pools first; a drop hanging under a lid does not boil.
- **Dew:** the room's own moisture condenses too, on a part colder than its air's dew point (a cold can sweats), with no liquid in the world at all. Its rate comes from the heat-mass analogy with the same $`h`$ that cools the part, over its surface in the air: $`\dot m = h_m A (\rho_{v,room}\,T_{room}/T_s - \rho_{sat}(T_s))`$: the room's vapour is taken at the part's temperature at the same partial pressure, since partial pressure decides condensation. Compared as densities at the two temperatures, the dew point came out 0.45 K low; now it is 16.71 °C at 25 °C and 60 %, within 0.02 K of the Magnus–Sonntag formula. The surface in the air is measured with rays: a face resting on the floor or another part gathers none (5/6 of a cube on the floor). A liquid's evaporation and a puff condensing on a part are worked out at the same partial pressure. It spreads evenly over the surface a drop spacing apart, not where the part rests on something, and the part takes its latent heat. On a part above the dew point, condensate dries back into the room the same way and cools it, over the area it wets: for thin dew, a film of 10 µm at least. It does not dry where steam touches it, since the air there is the steam's. Dew's drops run and fall too; with no water in the world a falling drop becomes water made for it (**Condensed water**).
- **Closed vessel:** with a cover over the liquid (the vessel's walls on every side and a lid above, found by one ray up and eight across from the liquid's surface; a body within the vessel with a way up beside it, a stone falling in, is no lid), the liquid evaporates into the vessel's air, not the room's. That air's vapour is counted from its puffs, which do not thin out into the room, and evaporation stops once that air holds what the liquid's surface holds. Down a vessel the vapour first crosses the air column over the liquid: to the rim in an open one, to the headspace's middle under a lid. That is diffusion, quickened by the column's own convection where its air is lighter at the bottom (warmer, or moister: Globe and Dropkin's layer heated from below, $`\text{Sh} = 0.069\,\text{Ra}^{1/3}\text{Pr}^{0.074}`$, never under 1), in series with the rim's convection; a column of heavier vapour (ethanol's) lies still and only diffuses. A glass of 40 °C water 85 mm down in a 40 °C room at 50 % evaporates 95 µg/s, between its column's pure diffusion (~26) and a bare surface (several hundred, which it used to be). Covered, it starts at the same rate and fills its headspace as $`1 - e^{-t/\tau}`$, τ what the headspace holds over that rate (76 s): 28 % in 30 s; some 5 % leaks under the lid's edge. Every gram of the water is somewhere at every step: in the glass, as vapour and mist in the puffs, as a film on the lid, dripped back, mixed into the room, dried, or waiting to become a puff; their total holds to the last microgram over 6 s.
- **Running down:** a drop on a slope holds by its contact line until its weight along the surface overcomes it. This is Furmidge's criterion, $`m g \sin\alpha = \sigma\,w\,(\cos\theta_r - \cos\theta_a)`$. $`\theta_a`$ and $`\theta_r`$ are the advancing and receding angles of the part's material (*What holds a drop*), and $`w`$ is the drop's width as a hemispherical cap. Water on steel slides at 7 mg on a wall; under a lid tilted more than 12° it runs before it is heavy enough to fall (75 mg). Then it slides as fast as the liquid's wedge at its contact line lets it (Cox–Voinov, $`3\mu U \ln(w/2\lambda)/\theta`$ per length of line, front and back, $`\lambda`$ a nanometre). It follows the part's surface round its edges, takes up the drops in its way and gathers where it can go no lower. A sloped lid drips off its low edge; the film on a glass's wall runs back into the water and joins it a particle at a time.

A cold lid over water boiled by a 900 °C stone takes 0.66 g of condensate in 3 s: some 1.5 kW/m²K over the glass's mouth, usual for steam condensing with a little air in it. The lid's mean warms 15 K from the latent heat. The first drop falls back at ~5 s. Under a lid tilted 25° the steam also spreads up the slope; in 8 s every drop of more than 25 mg has run to the low edge or dripped off it (four fifths of what condensed), and the smaller ones stay where they are. A 60 mm steel block at 5 °C in a 25 °C room at 60 % gathers 6.9 mg of dew in 10 s; its latent heat (17.48 J) is its extra warming over its twin in a dry room (17.41 J). Each part's condensate is a channel of the render (**condensate on it**). The World view draws the mist and the condensate on the parts: each spot a drop of its liquid as wide as its mass sits on the surface, seen running down a slope. Recorded runs replay the drops too. **Overlays (\`) → Vapour density** and the render window's **Vapour density** box show the clear vapour too: each liquid's in its own colour (water blue, ethanol amber), as dark as it is dense above the room's own vapour (log scale), with a legend. Recorded runs replay the steam; each liquid's channels for **its vapour in the air**, **its mist**, **condensed on parts** and **its densest vapour / mist** open in the render's timeline. Template: **Steam: boiling water and a cold lid**.

## A liquid that keeps coming (a tap, a hose, a leak)

A liquid body with `liquid.flow` (L/min) gives off its liquid at that rate through one of its faces: `liquid.flow.dir` names it in the body's own axes (`+z`, the top, unless `-z`, `+x`, `-x`, `+y` or `-y`). The liquid leaves the face as whole layers of particles at the speed the flow takes through it, v = Q / A (the face's area being its particles' cells), at the body's `temperature`, until `liquid.flow.max` litres have come or the liquid holds 200 000 particles. `liquid.empty` (`true`) starts it with none of its own volume, only what flows. The new liquid's warmth mixes into the liquid's one temperature and its heat capacity joins it at once. It comes from outside the world: the energy ledger books its warmth c·m·(T − T_room) and its motion ½·m·v² from the room (`sıvı kaynağı`, `liquid source`). Measured (`SourceTests`): a 20 mm tap at 1 L/min, 60 °C, for 3 s gives 48.72 mL (the flow's 50.00 mL, short of a whole 1.62 mL layer), 47.91 g at 60 °C water's density; the heat books close to 0.0000 J of the 7013 J it brought.

## Measuring a liquid

- **What a container holds** (`LiquidIn`): the particles within its own box (a tube's or a glass's bore and height). Their mass, their volume at the liquid's density at its temperature, and the volume their cells make.
- **Density error** (`LiquidDensityError`): its inside particles' ρ/ρ0 − 1, mean and largest. Inside means those with as many neighbours as most; at the surface and at walls fewer neighbours lower it by design.
- **Flow through a measuring section** (`AddLiquidSection`, `LiquidSectionFlow`): a disc anywhere. Each substep counts the particles crossing it once, from where they stood to where they come to stand, signed along its normal, averaged over 0.1 s, plus the total that has crossed.
- **A source's flow** (`LiquidSourceFlow`): averaged over ten of its layers.

A tap pouring 30 mL into a glass gives 29.90 g; 29.90 g crosses a section under it, the glass holds 29.90 g, and the water at rest in it is within 0.15 % of its density.

## A propeller under water

A propeller works in the medium its disc is in (`WorldPhysics.MediumAt`): a liquid's density where its particles are within the disc's radius, otherwise the air's. Thrust and torque scale with the density: 815 times the air's in water. The water's torque slows the motor and it draws more current. The disc gives the particles behind it the opposite of the thrust it gives its body as an impulse; momentum is kept, and the water speeds up through the disc. The propeller's hub meets the liquid as an actuator disc, not as a solid plate (thin blades do not sweep the water before them). Its drag torque is applied implicitly on the hub's inertia, so a light hub stays stable in water.

## Limits

- **Weak vapour goes in puffs:** a puff is uniform inside; the mixing within it, flow smaller than its eddies and puffs acting on one another are not modelled. In the solved air a difference in density counts in the lift alone (Boussinesq), eddies smaller than a cell enter by their means, and every droplet is taken as 5 µm. The room's humidity comes from the settings and does not rise with the vapour. A closed vessel's air fills with vapour and stops the evaporation. Under a cover resting on its rim (eight rays just under the cover meet the wall all round) its gas's pressure rises: the air shut in when the cover came down, at its temperature and volume now, p·(T/T₀)·(V₀/V), and the vapour gathered since, ρ_v·(R/M)·T. It presses the cover up (pulls it down when lower) and the vessel down as much, and the liquid boils at that pressure (Antoine). A cover lifted more than 0.2 mm lets it out; a light lid on a boiling pot rattles. A cover over a gap builds none. The gas goes with its cover in every physics step: pressed together it warms as p·V^1.4 holds, and gives that warmth to the walls at the pace still air conducts it. Past a piston that goes down inside the walls it leaks through the room round it, g wide: Δp = 12·μ·L·Q/(P·g³) along it, 1.5·ρ·u²/2 on its way in and out. Air thinner than one particle spacing over the liquid has no pressure worked out. The dew's rate goes with the still air's coefficient over the part, from its size and temperature difference (Churchill and Chu, see Heat): about 5 W/m²K for a 60 mm block 20 K colder than the air. It was a fixed 10.45 W/m²K, which made dew form twice as fast. A condensed film gathers and runs as drops; it does not spread as a thin sheet. Below 0 °C a surface gathers the room's moisture as frost, against ice's vapour pressure (Buck), with the heat of sublimation. Its own water freezes on it and its frost melts as its heat above or below 0 °C allows, holding it at 0 °C while it thaws; melted, it runs and drips as water. Frost does not run, insulates its surface (fresh frost, 150 kg/m³ and 0.1 W/m·K) and makes a contact on it slippery. The frost's look (white) is not drawn yet.
- **No film thinner than a particle:** a sheet thinner than one particle (the first water spreading over a dry floor) breaks into pieces. Particles are 3–4 mm in the live view, 1.7 mm in a Hassas render and 1.2 mm on Reference. No finer than 1.2 mm is chosen on its own; a liquid given a particle spacing has it as asked, down to 0.1 mm and up to a million particles. The film running down the outside of a pouring glass does not appear for the same reason. Between two surfaces closing in the liquid the film is not left out: the squeeze film above carries it.
- **The smallest drops:** the live view's particles are 3–4 mm: its water sloshes, drips and climbs a wall, but a drop of a few millimetres is one particle there. A spreading puddle's edge holds with some 0.65 of what its two angles say and a drying one's with 0.85. Steel, aluminium, ABS, wood, concrete and FR4 have no measured pair of angles; theirs come from the line through the others'.
- **Liquids do not dissolve in each other:** water and ethanol push each other and pass heat, but each stays in its own particles. The face between two that mix is two to three spacings thick, and a wave on it goes 7 % slow at 3 mm particles. Each liquid has one temperature. The line where the face between two liquids meets a wall is not held.
- **Where two sizes meet:** what goes over is put up to a spacing away from where it was. In 36 random pours of two to four liquids the energy rose by 4 % at most, but by 6 and 8 % in two of them, with 10 mm particles in layers a few particles deep. A coarse liquid poured into a finer one becomes many more particles (10 mm into 4 mm: 16 for each), and the run slows down with them. The divergence-free solver takes each liquid by itself: two kinds still pass through each other there, and the run says so once (`model_limit`).
- **No bubbles:** no air bubbles form in the liquid.
- **Open water makes no waves:** a body in it does not radiate waves, so its heave and roll lose no energy that way (a boat set down from high bobs on; a dropped one can swamp), and roll carries no added inertia. Its waves are linear and of one train; they do not break. Particles and open water do not meet: a particle liquid poured into a lake stays particles.
- **Water at rest breathes a little:** in a glass that cannot move, still water keeps an rms speed of about 11 mm/s 0.2 s after the start and 7 mm/s after a second (its surface 20 and 16, its interior 10 and 6), the position-based solver's residual at 3–4 mm particles, under a hundredth of a particle a step. It is not a slosh: it does not carry anything and a floating body stays put, but an accelerometer on a small float (40 mm across in 5 mm particles) reads 0.02–0.05 g of it from step to step, and a gyroscope 3–5 °/s.
- **Narrow vessels:** in a press of two legs six to twelve particles wide, water of 4 mm particles stands within half a millimetre of its level; the smaller the particles, the less is left.
- **Side pressure not quite ρ·g·d:** on a side wall 6 cm of still water in 4 mm particles presses within 2 % of ρ·g·d in the lower two thirds and 5 % under nearer the surface; its total is 1 % under.
