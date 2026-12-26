# Flexible bodies

A box, plate, cylinder or wing given **Add component → Flexible body** bends and twists as the real part does, in the same rigid-body solver as everything else. It is a chain (a beam) or a lattice (a plate) of rigid pieces joined by angular springs whose stiffness comes from the material and the section. The pieces collide, carry weight and take forces like any part, so a flexible body needs no separate solver and nothing in the world has to know it is flexible.

![The flexible bodies template: a steel ruler bending under the weight at its tip, a twisting aluminium plate, a steel arch and a bimetal strip](../../images/en/world-flex-bodies.png)

## Beams: a chain of pieces

The body is cut along its longest side into $`n`$ pieces (10 by default). Neighbours are joined at their shared face by three angular springs, two in bending and one in torsion, each from the section and the piece length $`\ell`$:

```math
k_{b} = \frac{E\,I}{\ell}, \qquad k_{t} = \frac{G\,J}{\ell}, \qquad I_{y} = \frac{b\,h^3}{12},\; I_{z} = \frac{h\,b^3}{12}
```

A round rod's section is a disc and a tube's (with `tube.wall`) a ring: $`I = \pi(r_o^4 - r_i^4)/4`$ each way and $`J = 2I`$. The springs are damped by the **damping ratio** (0.02 by default) of each piece's own swing. A **static** body is clamped at its −axis end; a joint holds the piece where it is attached.

**The pieces are solved together.** A flexible body's pieces, the springs between them and what is fastened to it (a weight hung at its tip) are one banded system of equations in each substep. The point two neighbours share gives as the material itself does: $`E A/\ell`$ along the gap, $`\tfrac{5}{6}\,G A/\ell`$ in shear (0.9 for a round section). The bending and torsion springs are taken with the substep's mean speed, so a swinging body loses its energy to its own damping only, whatever the substep. The stretch and the shear are taken where the substep ends: hundreds of times faster than it, they go straight to their balance.

A flexible piece's contact is not soft: its own springs give, and the contact holds it exactly. Pieces built into something from the start part from it gently. The sides where pieces join are not the body's surface, and nothing meets it there. In a body that touches something a quarter of the springs is taken with the substep's last speed: the mean keeps the fastest modes going too, and a contact would feed them from substep to substep. A body swinging free has no such share.

**Substep.** The pieces' own swing sets no bound. The substep goes by the body's first vibration with both ends free, $`\omega_1`$: $`h = 0.25/\omega_1`$, at most 0.25 ms; a body that spins as a whole turns no more than 1/40 of a radian in one. The error of that vibration's frequency is $`(\omega_1 h)^2/12`$, half a percent. When a section is far stiffer one way (a strip's bending in its own plane, a wing's in its chord) and the substep cannot resolve it, that axis is taken where the substep ends too, and its moment is read from the joint's reaction torque. A living hinge's bands are solved one after another: at $`\omega = \sqrt{k/I_p}`$ they need $`\omega h \le 6`$ alone and $`\omega h \le 1.5`$ while something touches.

**Stress and yield.** Each joint's moment gives its section's stress:

```math
\sigma = \frac{M_y\,c_y}{I_y} + \frac{M_z\,c_z}{I_z}, \qquad \tau = \frac{T\,r}{J}, \qquad \sigma_{eq} = \sqrt{\sigma^2 + 3\tau^2}
```

added at the corner where both bending stresses meet (a round section: the resultant moment, $`\sigma = M\,r/I`$). Past the material's yield an event says so; a section that reaches its plastic moment ($`\sigma_y\,b\,h^2/4`$, a tube's $`4\sigma_y(r_o^3 - r_i^3)/3`$) becomes a plastic hinge and keeps the set when the load goes. The hinge hardens as its material does: its plastic moment grows by $`(H/E)\,k`$ for each radian it has turned plastically, where $`H = (\sigma_u - \sigma_y)/(\varepsilon_b - \sigma_y/E)`$ is the material's linear hardening modulus (steel S235 0.48 GPa, PLA 0.11 GPa) and $`k = E\,I/\ell`$ the section's spring. A hinged section whose outer fibre stretches past the material's elongation at break ($`\theta\,h/(2\ell) \ge \varepsilon_b`$) snaps: its joint lets go, an event says where, and the rest falls away. A 2 mm PLA strip snaps folded about 35° at its first section; a steel one of the same size only bends. The material's E and yield are those at the body's temperature (PLA softens near its glass transition).

## Plates: a lattice

A thin, wide body (its middle side more than three cells across, its thickness under half a cell) becomes a lattice of pieces that bends both ways: half pieces along the edges, quarter ones at the corners. Neighbours are joined at the middle of their shared edge, bending about the in-plane axis and twisting about the edge; each cell's two diagonals carry a bending spring about their in-plane normal, which gives Poisson's coupling. The springs make the lattice's energy the plate's:

```math
D = \frac{E\,h^3}{12(1 - \nu^2)}, \qquad U = \frac{D}{2}\left[\kappa_u^2 + \kappa_v^2 + 2\nu\,\kappa_u\kappa_v + 2(1-\nu)\,\kappa_{uv}^2\right]
```

A narrow strip therefore bends with $`E\,I`$ as a beam and curls across freely, a wide sheet with $`D`$. Each piece's curvatures come from its edges' turns; the moments $`m = D(\kappa + \nu\kappa')`$ and $`D(1-\nu)\kappa_{uv}`$ give the surface stresses $`6m/h^2`$ and von Mises' plane stress. Every piece's stress is kept; the render colours the plate cell by cell with it. A 200 mm steel plate sagging under its own weight carries 3.63 MPa in the root cell at its middle; a wide cantilever's $`6m/h^2`$ at that cell's side is 3.88 MPa, and the restraint across, $`\nu\sigma`$, takes von Mises a little lower. The stress falls towards the free edge as the moment $`q(a-x)^2/2`$ does, to 0.15 MPa there. A plate reports yield as an event and has no plastic hinges. A static plate is clamped along its −u edge. Its pieces' collision boxes are at least 1 mm thick; the plate bends and carries stress at its drawn thickness (a 0.1 mm sheet of paper does not bend a thousand times as stiffly as a 1 mm card). A flexible plate joined to nothing flies through the air as one sheet ([a falling plate](04-aerodynamics.md)).

In wood and carbon the lattice's two ways are of different stiffness. The coefficients of plane stress come from the way the fibres run ($`D_u`$, $`D_v`$, their coupling $`D_{uv}`$, twisting $`D_t = G h^3/12`$):

```math
U = \tfrac12\left[D_u\kappa_u^2 + D_v\kappa_v^2 + 2D_{uv}\,\kappa_u\kappa_v + 4D_t\,\kappa_{uv}^2\right]
```

What fibres askew to the plate's edges couple between bending and twisting is left out.

## Infill, layers and grain

A print's infill lowers $`E`$, its yield and its strength by the same share as its weight ($`0.35 + 0.65\times`$infill). In a fibrous material a beam's $`E`$ comes from the angle its length makes with the fibres:

```math
\frac1E = \frac{\cos^4\theta}{E_\parallel} + \frac{\sin^4\theta}{E_\perp} + \sin^2\theta\cos^2\theta\left(\frac1G - \frac{2\nu}{E_\parallel}\right)
```

In pine $`E_\perp = 0.078\,E_\parallel`$ and $`G = 0.075\,E_\parallel`$. At the pulled outer fibre of a section the share its layers or its grain bear is measured: $`(\sigma/Z)^2 + (\tau/S)^2`$. At one, a weak plane that runs across the body snaps it there; one that runs along it is told once, and the two halves stay side by side. Wear is counted in that plane too; a plane that is pressed does not wear. The criterion in full (in Turkish): [layers and grain](../../gelistirici/tasarim/katman-dayanimi.md).

## Brittle materials

Glass, ceramic, concrete and acrylic break without flowing; pulled they bear $`T`$, pressed a much larger $`C`$. A render's stress, the Design page's analysis and live breaking read one criterion: with the largest and the least principal stress ($`\sigma_1 \ge \sigma_3`$) the share used is

```math
\max\left(\frac{\sigma_1}{T},\; \sigma_1\left(\frac1T - \frac1C\right) - \frac{\sigma_3}{C},\; \frac{\sigma_1 - \sigma_3}{C}\right)
```

and at one the part breaks. The middle line is there only when $`C > 2T`$. In full (in Turkish): [brittle breaking](../../gelistirici/tasarim/gevrek-kirilma.md).

Wear reads the same share. For each end of a cycle the share of half the swing towards it is the amplitude and what is left of that end's own share the mean; Goodman's line makes them one fully reversed pull, and the worse end counts. The part of a swing that presses holds a crack shut and is not counted. Glass pressed by 100 MPa and let go therefore wears as if pulled by ±3.5 MPa. Under random vibration the life is read on the plane whose normal stress varies most.

## Thin-walled tubes

A tube with $`r/t \ge 5`$ also bends with its own wall:

- **Ovalisation (Brazier):** bent to a curvature $`\kappa`$ its section flattens by $`\zeta = (1-\nu^2)\,\kappa^2 r^4/t^2`$ and bends with $`E I (1 - 3\zeta/2)`$. The moment peaks at $`0.987\,E\,r\,t^2/\sqrt{1-\nu^2}`$, where the section collapses ($`\zeta = 2/9`$).
- **Local buckling:** the compressed wall buckles at $`\sigma_{cr} = \gamma\,E\,t/(r\sqrt{3(1-\nu^2)})`$, with NASA SP-8007's knockdown in bending $`\gamma = 1 - 0.731\,(1 - e^{-\sqrt{r/t}/16})`$.

Whichever comes first, or the plastic moment, kinks the section: an event, and the section carries no more than that moment. Its fall after the collapse is not modelled.

## Curved bodies

A **curvature radius** lays the body out along an arc: a beam curves across its thin side (an arch, a ring's segment, a hook), a plate along its long side toward its face (a cylindrical panel). The joints' rest angles hold the curve: the body bends about its curved rest shape, its pieces placed and drawn along the arc (also when stopped).

## Heat

To the heat model a flexible body is one part: all of its mass and its surface, so the same bar cools as fast flexible as rigid ([Heat](03-heat.md)).

- **Expansion:** a beam grows by $`\alpha\,\Delta T`$ from the room's temperature, where its size is as made. The pieces stay rigid; the joints' anchors move apart, so the tip goes where a continuous bar's does.
- **Thermal stress and buckling:** held at both ends by static parts it cannot grow, and carries $`\sigma = -E\,\alpha\,\Delta T`$ in its yield check. At Euler's load, $`\pi^2 E I/(K L)^2`$ with $`K`$ = 0.5 (both ends clamped), 0.7 (one pinned) or 1 (both pinned), it buckles: an event. The strain over the critical one is the beam's extra length $`\Delta L`$: it bows out along its first mode by $`a = (2/\pi)\sqrt{L\,\Delta L}`$ (clamped, $`w = \tfrac a2(1 - \cos 2\pi x/L)`$; pinned, $`w = a\sin \pi x/L`$: either shortens the chord by $`a^2\pi^2/(4L)`$), each joint turning by the mode's curvature over its piece, the way the beam already leant. The springs hold the bow, which counts as bending in its stresses ($`M = E I \kappa`$); the compression stays at the buckling stress. Cooled under Euler's load it straightens.
- **Bimetal:** a second layer on the strip's thin face curls it toward the less expanding layer by Timoshenko's curvature,

```math
\kappa = \frac{6\,\Delta\alpha\,\Delta T\,(1+m)^2}{h\left[3(1+m)^2 + (1+mn)\left(m^2 + \frac{1}{mn}\right)\right]}, \qquad m = \frac{t_1}{t_2},\; n = \frac{E_1}{E_2}
```

  straight at the room's temperature; its bending stiffness is the two layers' section.
- **Plates:** a plate grows by $`\alpha\,\Delta T`$ both ways; its pieces stay rigid and the joints along each side take the growth (anchors along u by $`1 + \alpha\Delta T\,L_u/(L_u - c_u/2)`$, across by the same with v), its clamped edge spreading across from its middle. Held at both ends along u it carries $`-E\,\alpha\,\Delta T`$ there and still grows across.

## Wings

A flexible wing bends and twists along its span. Each lifting strip ([Aerodynamics](04-aerodynamics.md)) sees the air where its own piece is, bent, twisted and moving as it is, and its lift, drag and pitching moment push that piece, so the wing's bending and twist change its local angle of attack.

## Living hinges

A thin band of a box part's own material can join two stiffer pieces of it: a box and its lid, a clip, a tray that folds up. Its parameters:

- `hinge.at`: where the band is along the part's longest side, from its middle (m). Several bands are separated by `;`.
- `hinge.thickness`: the band's thickness t (0.4 mm by default).
- `hinge.length`: its length along the part, L (1.5 mm).
- `hinge.face`: the face across the thin side it is flush with (+1 the upper, −1 the lower, 0 the middle).
- `hinge.damping`: its damping ratio (0.02).

A model's (mesh's) band is made by picking its faces: **mesh regions**. In the part editor, a region is made from faces selected in edit mode (Properties › Flexible regions) and given flexibility, a material, a thickness and damping; the rest stays rigid. Sent to a world, the region goes as the model's triangles. The API sets one with `region.set` too.

The physics builds the region from the model's own faces:

- **Pieces:** The faces outside the regions fall into rigid pieces that share no vertex. Vertices are welded by position, so a model that arrives as triangle soup works too. Each piece gets a cap where the band cut it, so it is a closed solid whose mass, inertia and convex pieces come from its own shape. The model's mass is shared among the pieces by their volumes. When the model is held in place, its largest piece is held and the rest are free.
- **Bands:** Each connected set of a region's faces is a band. A band touching exactly two pieces joins them. It is measured from its faces: its edges' main direction on the two pieces is the fold line, the distance between them its length L, its spread along the fold line its width w, and its spread across both its thickness t (unless the region gives one). The pivot is in its middle. The band is the hinge above: the 40-layer elastic–plastic section, the permanent set, fatigue and tearing. Its material is the region's (the part's when none is given).
- **Regions that cannot be used:** A region that does not split the part, or touches more than two pieces, is reported and stays rigid with the part.

Where each piece is can be read while running (`RegionPosesOf`) and in an analysis (the `regp/` channels). While the world runs and while a recording plays, the scene draws each piece where the physics puts it, and each band bent between its two pieces (every point of it goes with the piece on its side, blended along the band). Stopped, the model is one piece again.

The part is cut at the bands into rigid pieces. Each band is a pivot at its middle: a short flexure bends about its centre (Howell's pseudo-rigid-body model). The pivot's moment is the band's own. It is computed at the curvature $`\theta/L`$ over the band's thickness in 40 layers, each elastic and then yielding at the material's yield stress. So the band is $`E\,w\,t^3/(12L)`$ stiff while elastic, carries at most the fully plastic $`\sigma_y\,w\,t^2/4`$, and keeps the bend it yielded to. A polypropylene hinge folded to 90° springs back by $`M/k`$ only and rests at 76°. Its spring is solved implicitly each step from the moment now and its tangent stiffness.

The pieces collide with each other: a lid closes on its box, and folded the other way the groove's sides meet.

The strain of the band's outer layer, $`\varepsilon = t\,\theta/(2L)`$, is counted into cycles as it comes (rainflow). Each cycle's damage is taken from the material's strain–life curve and summed by Miner's rule:

```math
\varepsilon_a = \frac{S(N)}{E} + \varepsilon'_f\,(2N)^c, \qquad \varepsilon'_f = \ln(1 + \text{elongation at break})
```

Here $`S(N)`$ is the material's S-N line (Basquin), and the second term is Coffin–Manson's plastic part. The band cracks through when the sum reaches one. It tears at once if $`\varepsilon`$ passes the material's elongation at break. Either way the joint breaks, the pieces come apart and an event is written (`living_hinge_cracked`, `living_hinge_torn`).

So the hinge's material decides. For a band 0.4 × 1.5 mm:

- **PLA** (6 % elongation at break) tears at 26°.
- **ABS** folded to 60° and back cracks by fatigue after four or five folds.
- **Polypropylene** folds flat (180°) and back a million times.

The elongations are handbook values. The exponent $`c`$ is Manson's universal −0.6. Polypropylene's is fitted to the design guides: a properly moulded homopolymer hinge 0.2–0.4 mm thick and 1.5 mm long outlasts 10⁶ folds of 180°, where the universal −0.6 would break it in ten. Each band's angle, moment, outer strain, set, folds counted, damage, and how many folds as deep as its deepest it lasts can be read (`WorldPhysics.LivingHingesOf`).

## Cloth, paper and shells

A body with `cloth` set is a sheet of particles instead of a rigid part: its box's two longer sides are the sheet, its thinnest side its thickness. Springs along the grid lines carry its stretch along warp and weft, the cells' diagonals its shear, and a hinge at each particle along both grid lines its bending; each cell's corners leaving their plane carry its twist, $`2B(1-\nu)`$. A fabric takes its stiffness per width as given (cotton by default: 150 g/m², 5 kN/m, 50 N/m in shear, $`10^{-4}`$ N·m in bending); paper or a thin metal or plastic sheet takes $`E t`$, $`G t`$ and $`E t^3/(12(1-\nu^2))`$ from its material. Past its plastic moment $`\sigma_y t^2/4`$ a unit width a hinge keeps a crease and hardens as the material does. It is stepped by backward Euler: a substep takes as many Newton steps as its balance needs (two at rest, ten at most), each solved over the whole sheet by conjugate gradients that start from the way the sheet went last. Where the sheet is so stiff that they would take long, its matrix is factored, each particle in its own axes, and the factor kept as their preconditioner while the sheet moves and turns with it; it is made anew once that costs less. Its particles collide with every body and the ground with the two materials' friction, pushing back on what they touch, and keep apart from one another. Its triangles collide too, as plates half its thickness thick (at least 0.5 mm), pushed out of a body the shortest way: by separating axes against a box or a convex hull (the body's faces, the triangle's normal, its edges crossed with the body's axes), by the signed distance at the triangle's middle and its edges' middles against a round body. So the triangle between particles resting on a table's top and hanging down its side does not cut the table's edge. The push goes to where the triangle is in the furthest (the middle of that part, for a box and a hull) and is shared among its three particles by the lever rule: a stiff sheet on a narrow ledge tips over once its middle is past the ledge's edge. What a sheet touches is solved with it: a surface is a spring a hundred times as stiff as the particle's own inertia over the substep, $`k = 100\,m/h^2`$ with $`m`$ what the particle bears, and friction a spring along the surface that holds up to $`\mu_s N`$ and slides at $`\mu_k N`$. A loose body's six unknowns are in the same system, with what it stands on, so a box on a tablecloth presses it against the table and stands still on it. A touch's spring, and what a body stands on, begin the substep with the load they bore in the last one: nothing has to sink anew in every step to be borne. The body gets the push that its solved way comes of, not the springs' of touches that did not settle. A substep ends once what is left out of balance would do no more than a thousandth of the work the sheet's own weight does: landing on something gives a sheet no energy, steel or cotton. A triangle does not collide with the body it is pinned to; the air presses across each triangle ($`\tfrac12\rho C_n v_n^2`$, $`C_n`$ 1.17) and drags along it. A static sheet is held along one edge; a joint holds the particles near its anchor, or its whole edge with `cloth.pin` = `edge`, on the other part, which they pull on. A sheet laid curved keeps that shape as its rest, so a sheet laid on a sphere is a dome that carries load by its membrane.

A sheet none of whose particles goes further than 20 µm in 0.4 s falls asleep: it is not solved again, pushes what it lies on and hangs from as it last did, and holds in place what stands on it alone (a cup on a tablecloth). It wakes when a part beside it or holding it goes faster than 1 mm/s or has gone 5 µm, when another part comes near, when gravity changes, and when the wind or a push on it changes by more than a hundredth of its weight (`cloth.state`: `asleep`).

## Validation

The numbers are on the [12. Validation](../guide/12-validation.md) page, section 1 (`FlexBodyTests`, `FlexPlateTests`, `FlexRodTests`, `FlexThermalTests`, `CurvedFlexTests`, `FlexWingTests`): a steel ruler's sag and first frequency within 0.4 % of beam theory, a cantilever plate's first frequency within 0.07 % of Leissa, Brazier's collapse load within 0.8 %, a bimetal strip's curl within 0.04 % of Timoshenko, a quarter-circle strip within 2.1 % of curved-beam theory. Living hinges (`LivingHingeTests`): a band's elastic bend within 0.3 % of $`M/k`$, a folded band's moment within 0.03 % of the elastic-plastic section's, a PLA band's tearing angle within 0.03° of $`2L\varepsilon/t`$.

## Limits

- **A support close to where a body is held goes by its cells:** a piece does not bend within itself. A 200 mm sheet held at one end and leaning on an edge 10 mm further presses on it with 4, 6 and 7 N with 10, 20 and 40 cells once let go; a beam in one piece would with 8.7 N. Its tip's sag stays within 3 % from 20 cells on.
- **Domes are sheets:** a doubly curved shell is a cloth sheet laid on its curve (its apex under a point load within 6 % of Reissner's); a flexible plate's lattice of rigid cells stays flat or cylindrical.
- **Cloth and paper:** a crease keeps the set its grid allows: the sheet bends at its particles, a hinge staying elastic up to $`\kappa_y\,\Delta x`$ (a paper fold over 1 mm cells opens to about 60°). Fold lines are not drawn in: a sheet creases where it is bent. Two layers of a sheet keep apart by its particles, not its triangles, so a fast fold can pass a particle through. A sheet has no heat model.
- **The bow is the first mode's:** a heated beam's post-buckling shape is its first buckling mode at the amplitude its extra length gives (small deflections); a large, snapping elastica is not modelled.
- **Living hinges:** a band is a pivot at its middle. Folded flat, the pivot gives by the band's thickness, where a real band loops, and the faces meet. Yielded layers do not harden, and the mean strain's effect on life (Morrow) is left out. A box part's bands run across its longest side. A model's band (a mesh region) is a single pivot: a long flexible region (longer than it is wide) is not split like a beam; it bends at its middle. A part the band wraps around takes no load from it; only the pieces collide with each other.
- **Plates do not buckle from heat** (held at both ends they carry the stress). A plate's side hinges at $`\sigma_y h^2/4`$ a unit width and hardens as a beam's joint does, with its cells' diagonals taking the same set; it does not tear.
- **Plasticity is the hinge's:** a section is elastic up to its plastic moment and then hinges at it (the gradual spread of yield between $`\sigma_y b h^2/6`$ and $`\sigma_y b h^2/4`$ is not followed), over one piece's length. Hardening is isotropic and linear: a hinge bent back carries its grown moment both ways (no Bauschinger effect). There is no creep: a plastic part held under a steady load below its yield keeps its sag for ever. The FEM solver is linear elastic: its stresses past yield are elastic ones.
- **Cost:** the system is factored once a substep, which grows with the fourth power of the cells along a side (a steel plate's millisecond takes 2.3 ms with 6 cells, 7 ms with 10, 23 ms with 16).
