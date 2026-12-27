# 5. Part

The **Part** page is where you model your robot's mechanical parts (chassis, brackets, boxes, wheel hubs …) in 3D, with an object mode, an edit mode and quick keyboard transforms.

One file holds as many parts as you like:
- In the **Parts** list on the right, every top-level object is a part of its own.
- Parent one object to another (**Ctrl+P**) and the two are one part, like a tyre on its hub.
- Finished parts go into the robot's [Assembly](06-assembly.md) with **Send to assembly**; each one becomes a body of its own.

![Part page](../../images/en/modeler.png)

## Navigation

| Mouse / key | Function |
| --- | --- |
| Drag with the middle button | Orbit |
| Shift + drag with the middle button | Pan |
| Drag with the right button | Pan |
| Wheel | Nears or leaves what is under the pointer |
| Numpad 1 / 3 / 7 | Front / right / top view |
| Numpad 5 | Perspective / orthographic |
| Home | Fit everything |
| Numpad . | Focus on the selection |

The view turns, pans and zooms while a tool runs too, and the tool keeps the value it had; where the wheel is the tool's own (a loop cut's number of cuts, a bevel's segments), **Ctrl** + wheel zooms.

## Adding objects

The toolbar's **+ (Add)** or **Shift+A** opens the **Add** panel over the view; the page opens without a library column at the side, the view wide. The panel holds everything that can be added in groups that fold, and the groups start closed: **Shapes**, **From a profile** (they come with a sample sketch to change in **Properties**), **Bodies and plates**, **Brackets and mounts**, **Bolts and nuts**, **Motion** and **Power**. Each row is a small picture of what it adds, its name and its material; with the pointer resting on a row for half a second a preview opens beside it: the picture large, what it is, its material and how many measures it takes. With the panel open, typing searches (by name, description or material; a search opens the groups it finds in): **Enter** adds the first one found, **Esc** closes the panel. A click adds a row at the view's centre; dragged onto the view, it is added where the floor is under the pointer, on the grid. What you added last appears under **Recently used**. At the panel's foot are **Reference plane / axis / point** and **Import STL / OBJ / PLY / STEP…**. The same list stays in the **Library** panel, opened from the **Window** menu, for whoever wants it.

![The Add panel: the groups start closed, two of them open](../../images/en/model-add-panel.png)

What can be added:

- **Basic shapes**: box, cylinder, cone, sphere, torus, tube, wedge, perforated plate.
- **Profile**: extrude a rectangle, circle, polygon, channel or a free sketch to a thickness. A **Draft** angle leans the walls inwards going up and opens the holes, for parts that come out of a mould or print easily; a negative angle widens instead.
- **Loft**: a solid passing from the bottom profile to the top one: a funnel from a square base to a round mouth, a duct transition. Either profile can be a rectangle, circle, polygon or channel; **Height** is the distance between them, **Twist** turns the top profile.
- **Sweep**: carries a section along a 3D path: a handle, a pipe, a bent bar, a cable duct. The section comes from the profile editor, the path is typed into **Path points** as "x,y,z; …" (mm). At a corner the section lies in the bisecting plane, so the wall keeps its thickness round the bend; the section does not turn about the path as it goes.
- **Helix (spring)**: winds a round wire on a helix: compression, extension and open springs. Give the **Mean diameter**, **Wire diameter**, **Pitch** (the rise per turn), **Turns** and **Closed ends**. With closed ends the first and last turns are wound at the wire's thickness, so the end coils touch. A pitch below the wire is opened up to it, so the coils never run into each other.
- **Wrap**: lays a profile round a cylinder. The profile's X runs along the circumference (starting from +X), its Y along the axis; draw it with its holes as a shape or lettering. **Cylinder diameter** is the diameter of the face it wraps. **Emboss (+) / deboss (−)** gives the body its thickness out of the surface or into it. **Step angle** is how finely it follows the curve. The body reaches 0.1 mm past the surface: with **Join** on a cylinder of the same diameter it is an emboss, with **Cut** a deboss (a nameplate on a shaft, a grip groove on a knob).
- **Boundary solid**: a body through more than two profiles (a bottle, a vase, an ergonomic handle). Draw the profiles bottom to top with the shape editor and type their **Profile heights** as `0; 25; 50`; **Add a profile on top** and **Remove the top profile** change how many there are. The body passes through the profiles on curves rather than straight runs. With **Square to the ends** it leaves the bottom and top profiles straight up (like a bottle's neck); without it the curve runs on at the ends. **Rows between profiles** is how finely it follows the curve. The profiles are matched from the right (+X), as in a loft.
- **Revolve**: turn a profile around an axis into a solid.
- **Bodies and plates**: 2WD chassis plate, enclosure box + lid, Arduino Uno mounting plate (standoffs on the Uno's own four holes), Raspberry Pi mounting plate (the 58 × 49 mm hole pattern).
- **Brackets and mounts**: SG90 servo bracket, L bracket, hex standoff (M3), spacer, HC-SR04 holder, N20 motor clamp, cable clip.
- **Bolts and nuts**: hexagon (ISO 4017), socket head cap (ISO 4762) and countersunk (ISO 10642) screws, set screw (ISO 4026), hexagon nut (ISO 4032), washer (ISO 7089) and threaded rod. The **Size** is picked from a list (M2–M20); the head, the key and the pitch come from the standard. The threads are real (ISO 68-1): a bolt sits in the nut of its size on the flanks. With **Real thread** at 0 a plain bar of the same volume takes the thread's place, light in an assembly of many bolts. **Thread clearance** is for 3D printing.
- **Motion**: wheel hub, spur and helical gear, ring gear, rack, GT2 pulley, shaft coupler and deep groove ball bearing (604–6205, to the dimensions of ISO 15). A gear's root is the curve the cutting tool leaves: a gear of few teeth is undercut, and **Profile shift** takes that away. Two gears of one module and pressure angle drive each other with their pitch circles touching, (m·z₁ + m·z₂) / 2 apart.
- **Power**: 18650 cell holder (1–6 cells).

The parts' measures are changed afterwards in **Properties**. A part on the floor stays there when its measures change. Validation (`GearGeometryTests`, `ScrewThreadTests`, `RobotPartsLibraryTests`): a gear's outline is within 0.2 µm of what a rolling rack cutter leaves (6–40 teeth, shifted profiles too); gears in pairs turn through a whole tooth without cutting into each other and keep the play they were given; the threads' diameters are ISO 724's and their volume the profile's own within a thousandth; every standard part is a closed solid in every size; a gear of m = 1.5, z = 24 has a 39 mm tip circle and a 32.25 mm root circle; the hex standoff is 5.5 mm across the flats; the Uno plate's standoffs stand at the board's hole coordinates.

### Dimensioned sketch

You can also draw a profile as a dimensioned sketch. Select the profile and press **Turn into a dimensioned sketch…** in the inspector. A rectangular outline and round holes come with their dimensions. In the sketch window:

1. Draw roughly with **Line**, **Rectangle**, **Circle**, **Arc**, **Ellipse** and **Spline**. Clicking near a point shares it; a line drawn nearly level or upright stays so. **Ellipse**: the centre, the end of the major axis, then the minor axis' width; the major axis turns with its end point, and its half minor axis takes a dimension like a radius (radius, diameter, equal, concentric). **Spline**: click the points it passes through in order; a double click, Enter, Esc or a right click ends it, and clicking the first point closes it. Its points are ordinary sketch points: they move and take relations and dimensions, and the curve passes through them (centripetal Catmull-Rom: no knots where they bunch up). An open spline closed by a line or an arc, a closed ellipse and a closed spline on its own all make profiles; they are mirrored and patterned, not trimmed.
2. Select and give relations: horizontal, vertical, parallel, perpendicular, equal, tangent, coincident, midpoint, concentric, symmetric, fixed.
3. Give dimensions: length, distance, horizontal/vertical dimension, diameter, radius, angle. Change a value in the constraint list.
4. Select the point where two lines meet and **Corner fillet** and **Chamfer** appear beside an mm box. The lines are cut back and joined by an arc tangent to both (its radius comes as a dimension) or by a straight edge. The corner stays as a virtual sharp on the lines' extensions, and the lines' length dimensions keep measuring to it. With **Construction geometry** on, what is drawn makes no edge of the profile; it only guides.
5. **Mirror**: select one construction line (the axis) together with the lines, circles and arcs to mirror. The copies land on the other side of the axis; each copied point is held symmetric to its original, so the copy follows any later change. Points on the axis are shared, not copied; copied circles stay equal to their originals.
6. **Trim**: the clicked piece of a line, between the crossings on either side, goes; a line nothing crosses goes whole. Circles and arcs trim too: a circle cut in two places becomes the arc that is left (its dimension and relations stay on it), an arc is shortened from an end or has its middle taken out, leaving two arcs of equal radius; a circle cut in only one place is not trimmed. A cut end is held on the entity that cut it. **Extend**: the line's free end nearer the click runs on to the first line, circle or arc ahead of it. A trimmed or extended line loses its length dimension (that line is no longer there).
7. **Linear pattern / Circular pattern**: with lines, circles or arcs selected, a **Qty** box (the original included) and the X and Y step (mm) appear below; select a point as well and the copies turn round it, with the **Angle** they spread over in place of the step (360° is a full turn, evenly spaced). Each copy is held to the one before it by dimensions: in a row, a horizontal and a vertical dimension; round a point, construction spokes from the centre, equal and at the step's angle. Move or grow the original and the whole pattern follows; change any one gap's dimension in the constraint list.

Dragging with the right button pans; let go without a drag it opens the menu for what is selected (relations, construction geometry, copy, duplicate). A copied shape is pasted with the relations and dimensions it has within itself.

Each change is solved at once and the drawing settles onto the dimensions. The right side of the window shows the sketch's state:
- how many degrees of freedom are left;
- that it is **fully constrained** (every point and radius set, the lines turn green);
- which constraint repeats others.

A constraint that contradicts the others is taken back, and the ones it fights are named. Closed loops of lines and arcs become the profile: the largest is the outline, the ones inside it holes.

After the window closes, the dimensions stay in the inspector. Change one and the part is solved again.

### Parameters and formulas

With nothing selected, the inspector has a **Parameters** section. Define named values there: `genislik = 80`, `yukseklik = genislik / 2`, `delik_x = genislik * 3 / 4`. A parameter is a number or a formula of other parameters. Whatever order the list is in, they are worked out in the order they need each other. A loop (a = b, b = a), an unknown name and a name defined twice are reported by name.

Type a formula such as `=genislik` into a part's dimension (thickness, diameter…) or a dimensioned sketch's dimension to bind it to the parameter. A bound value shows **ƒ** before its name, and clicking its box shows the formula. When a parameter changes, the bound dimensions and the sketches are solved again. Typing a plain number into the value removes the binding. Renaming a parameter renames it in every formula that uses it.

The row shows what the formula comes to. The number at its end is how many formulas the parameter is in; click it to open the tree beneath: the parameters worked out from it, those worked out from them, and at the ends the parts' measures. Clicking a measure selects its part. The parameter's description is written there too.

Formulas can use:
- `+ − * / % ^` and brackets;
- a decimal point or comma (`2,5`);
- `pi`;
- `sin cos tan asin acos atan atan2` in degrees, and `sqrt abs min max round floor ceil hypot`.

Separate function arguments with `;` (`max(a; b)`), or with a comma followed by a space (`max(a, b)`). Plain number fields take arithmetic too: `20*2`, `sqrt(2)*10`.

## Move, rotate, scale

1. Click an object to select it (**A** selects all, **Alt+A** clears the selection).
2. **G** move, **R** rotate, **S** scale.
3. Optionally lock to an axis with **X**, **Y** or **Z** and type a number (e.g. `G` `X` `20` → 20 mm along X).
4. **Enter** confirms, **Esc** cancels.

You can also drag the on-screen move / rotate / scale handles. With **Snap** on it snaps to the grid; holding **Ctrl** turns snapping off for the moment. Rotation snaps to the rotate step of the **Grid and snap** window of Assembly and World (15° by default): the three pages share one step. The handles behave alike too: only the camera-facing half of each rotate ring is drawn and picked, the handle stays while it is dragged, and the turn so far shows as a sector on the ring's plane with its angle beside it.

## Boolean (CSG) operations

To drill holes, cut pockets or join parts:

1. Select the "tool" objects first and the main object last (the last selected is the active one; Shift+click adds to the selection).
2. Pick in the **Cut, trim, join** section of the properties panel (or on the right-click menu or the Q tool menu):
   - **Difference (trim)**: carves the volume of the overlapping tools out of the active object (hole, pocket, trim).
   - **Union**: joins the tools with the active object into one closed body.
   - **Intersection**: keeps only the shared volume.

The tool objects leave the scene but are not lost: each becomes a feature in the active object's **Feature history**. The result is again a closed (watertight) body.

**Compare bodies**: with two bodies selected, right-click ▸ **Compare bodies…** shows each one's volume, surface area and size, the volume they share where they stand and the volume only one of them has, so a revised part can be checked against the old one; the same body says "Same body".

### Feature history

Difference, union, intersection and the hole wizard's holes do not turn the part into a mesh. The part's base (a box and its sizes, say) stays as it is, the operations are listed in order under **Feature history** in the inspector, and the part is rebuilt from them on every change. So a longer box is still cut through by its groove.

When a size changes the features go with the part. A hole, a pocket and a boss stay on their face and, each way, as far from the edge or from the middle, whichever they are nearer to. So a hole 10 mm from the end stays 10 mm from it, and a motor's four holes in the middle of a plate do not spread. A circular pattern goes with its axis and keeps its radius. A chamfer and a fillet stay on their edge, and a body joined to the part stays at the edge it is near. When a boss's or a pocket's own size or place changes, what stands on it goes along. For another place give **Position** a formula (`=width / 4`).

- Each feature's box **suppresses** it: it is left out of the part but kept.
- The base heads the list (◆ Box); a click on a feature's name opens it: the tool's own sizes (a cylinder's diameter and height) and its **Position X / Y / Z**; for a hole, **Size**, **Type** and **Depth**. Each takes a number or a formula of the model's parameters (`=width / 2`).
- The row's **⋯** menu: **Edit**, **Move up** / **Move down** (the order changes: a boss joined before a hole is drilled gets drilled too), **Linear pattern**, **Circular pattern** and **Mirror** (the feature is made again in a row, round an axis or beyond a plane), **Separate the tool** (the tool becomes an object of its own again) and **Delete** (the feature leaves the history).
- A pattern's measures open under it: **Qty** (the original included), the step, the rows and their step; round an axis the axis, the centre and the angle; for a mirror the plane and its place. The copies follow their original: when the hole's size or place changes they all do, and they go when it is suppressed.
- **Cut a thread** (under a cylinder's dimensions) puts the metric thread of its own diameter on the bar's end; **Depth** is the thread's length, and a **Pitch** of 0 is the coarse one.
- **Rib…** (Cut, trim, join section): give a line's two ends in one of the part's own XZ, YZ or XY planes, the plane's place and a thickness. The rib fills from the line towards the near side of the part, out to the part's bounds, equally thick either side of the plane. In an L bracket's inside corner it fills the triangle between the line and the walls (a gusset). It joins the history as **Rib**; its ends and thickness can change later.
- **Chamfers and fillets** on chosen edges join the history too: open the part in edit mode (Tab), select the edges and chamfer them with **Ctrl+B** (the wheel or **+** rounds them). If the part is still parametric (a base, or a mesh with a history, nothing else changed in this edit), the result is not baked into a mesh but joins the history as **Chamfer** or **Fillet**; its **Width** and **Segments** can change later. The edges are kept by their ends, go with the part's sizes and are found again on the same line when the features before them change: a longer, wider or thicker box is rounded along its whole edge, a notch before it that splits the edge in two has both pieces rounded, and an edge no longer there is marked with ⚠.
- **Apply history to mesh** turns the base and its features into one editable mesh (on a part whose base is already a mesh too). A geometry change in edit mode, a move or an extrusion, does the same.
- A feature that does not do its work or fails is marked in the history with ⚠ in yellow, its reason under it: an empty tool, a cut or a hole that misses the part, a hole or a pocket closed inside it that opens at no surface, a union that stays inside it, an intersection that does not overlap, a cut that removes the whole part; when an operation cannot be applied the part stays as it was before that feature. The hole feature's boxes are labelled **Size** and **Type**.

Every change can be undone.

### Hole wizard

**Hole wizard…** in the **Cut, trim, combine** section makes a hole by the screw size, not by a diameter: **Type** (clearance, socket head counterbore, 90° countersink, a hole with its thread cut, tap drill, heat-set insert), **Size** (M2–M20, heat-set inserts up to M10), **Fit** (close / normal / loose, ISO 273) and **Depth** (0: all the way through; for an insert, the insert's length). The figures are the standards': counterbores DIN 974-1, countersinks ISO 15065, coarse-thread tap drills. After **Place on a surface**, each click drills a hole into the clicked surface along its normal; a right click finishes. Every hole can be undone.

## Slicing

To split an object in two, select it and press **K** (or **Slice**). Click the start and the end of the cut line on the screen: the object is cut along that line, in the viewing direction. Both pieces are capped with the section, so both are closed bodies. Holes in the section stay open (a sliced tube shows a ring). Then select one piece and move it with **G** or turn it with **R**.

![A sliced tube, a bevelled block and a solidified tray](../../images/en/modeler-cut.png)

Other object operations: **Ctrl+J** join, mirror copy (X / Y / Z), linear and circular array, **Ctrl+P** set parent, **Alt+P** clear parent, **Shift+D** duplicate, **H** hide, **Alt+H** show all. A duplicate, a mirror and an array take what is parented under the object too; a copy's children hang on the copy.

**Reference geometry**: **Add** (Shift+A) ▸ **Reference plane**, **Reference axis** or **Reference point** is made from what is selected. A plane: through three points selected in edit mode, 20 mm from a selected plane, half way between two selected parallel planes, or square to a selected axis. An axis: through two points, along a selected round part (cylinder, cone, tube, torus, revolve), or where two selected planes meet. A point: at a selected point or at the middle of the selected parts. With nothing selected, a level plane, an upright axis or a point comes at the middle of the view. References have no solid: they stay out of export, mass and the assembly; each is drawn as a thin frame, a dashed axis line or a cross, with its name, and is selected by clicking its line. Moving, turning and parenting work as on any object; the inspector shows only its place and drawn size. With a plane selected together with parts, right-click ▸ **Mirror copy · across Plane1** mirrors the parts in that plane; with an axis selected, **Circular array…** spreads the copies round that axis.

The panels work as on the other pages: **Library** on the left, **Parts** and **Properties** on the right. Drag one by its header to the other side or into a window of its own, or minimize it to a strip or hide it with the buttons in its header; the layout is kept. **N** minimizes the right-hand panels to a strip and brings them back, **T** hides and brings back the tool strip on the left; **Ctrl+Space** clears everything round the view.

With a part selected, **Properties** is split into four tabs under its name; one shows at a time, and the tab chosen stays from part to part. The chosen tab shows its name, the others their icon (the name on hover):

| Tab | What is in it |
| --- | --- |
| **Object** | Transform (Position, Rotation and Scale, each on one row as X · Y · Z; dragging the letter changes the value), Size and the shape's own dimensions |
| **Operations** | The feature history and **Cut, trim, join** (the hole wizard is here too: the pointer on a face shows the hole's mouth, a click drills it); a ⚠ on the tab when a feature does nothing |
| **Material** | Material, infill, layer or grain direction, colour (the colour box opens the palette, a #RRGGBB is typed beside it) and shading |
| **Analysis** | Measurement (size, volume, mass, centre of mass, inertia) and the 3D print check |

## Edit mode

Enter edit mode with **Tab**. **1**, **2**, **3** select vertices, edges and faces. Move, rotate and scale the selected vertices, edges or faces with **G** / **R** / **S** (with axis locks and typed numbers, as in object mode).

Selection: in face mode a click takes the whole of a flat face with a hole in it; clicking the same place again takes only the piece under the pointer. **Alt+click** (without dragging) selects the loop of the clicked edge, the face loop in face mode; **Shift+Alt+click** adds to it. **L** selects the whole piece connected to the selection. **Ctrl+Numpad +/−** grows or shrinks the selection by one ring.

| Key | Function |
| --- | --- |
| Tool strip | Extrude, inset, bevel, round, thickness and shell wait in hand: press on the view, drag and let go, or type the value and press Enter. Esc or a right click puts the tool down. The keys below start under the pointer at once. With **Shift** the drag goes at a tenth of its speed |
| E | Extrude: pulls faces out along their normal; in vertex/edge mode new faces grow from the selected edges and move with the mouse |
| I | Inset |
| K | Knife: cuts along a line drawn on the screen (only the selected faces when there is a selection). **C** switches the mode: cut / delete the right side / delete the left side; the opening of the deleted side is capped |
| Ctrl+R | Loop cut: a loop of new edges along the ring of quads of the edge under the pointer. Press, drag along the edge and let go: the cut stands there. Near the middle it holds to it (not with Shift); the two lengths stand beside it. A typed number is the length from the nearer end in mm, a negative one from the other end. The wheel or +/− changes the number of cuts |
| O | Proportional editing on / off: while selected points are moved, turned or scaled with G, R or S, the points within the radius come along. Those near the selection come far, those further off a little, making a smooth hill or dip. The mouse wheel changes the radius while moving; the circle of influence shows dashed round the pivot. While on, the mode line says "proportional"; the choice and the radius are kept. |
| Right-click ▸ Spin | the selected faces (with no face, the selected edges) are copied round the object's X, Y or Z axis through the given centre, **Steps** times through the **Angle**. A whole 360° turn closes on itself (a pulley, a flange, a vase from a profile); less ends in a copy of the selection. Points on the axis stay single, so a profile touching the axis becomes a solid body. |
| Ctrl+B | Bevel: flat chamfer faces in place of the selected edges; set the width with the mouse or type mm. A corner face closes the corner where three chamfers meet. The wheel or **+** adds segments: the chamfer becomes round |
| Round (fillet) | the selected edges are rounded by a circular arc tangent to both faces (starts with 8 segments, the wheel changes them); a corner whose edges are all rounded closes with a piece of a sphere and the body stays closed |
| F | Fill a face |
| M | Merge |
| P | Separate the selection into its own object |
| X or Del | Delete |
| Shift+N | Recalculate normals |

**Solidify** gives the surface a wall thickness inward: an open surface becomes a thick wall, a closed body becomes a hollow shell (for example a box without its top face → a tray). The thickness stays even at the corners. **Shell** does the same with the selected faces opened: in face mode (3) select the faces to open (a box's top, one side), press **Shell** and drag or type the wall thickness; the body becomes an open-mouthed housing with even walls.

**Subdivide**, **Smooth** (Catmull–Clark), merge by distance, triangulate and flip normals are in the panel and the right-click menu.

![Edit mode: loop cuts and a solidified tray](../../images/en/modeler-cut-edit.png)

### Flexible regions

Part of a part can bend while the rest stays rigid: a lidded box's hinge band, a fold line. In edit mode (Tab), select the faces that bend in face mode (3); **+ Region from the selected faces** in the Properties' **Flexible regions** section makes them a region. The region's name, whether it bends, its material (the part's when none is chosen), its thickness (0 measures it from its faces) and its damping change there; **Add the selected faces**, **Remove the selected faces** and **Make the selected faces this region** correct its faces, and clicking the region's name shows its faces selected. Flexible regions are drawn in orange. When the part goes into a world, the physics builds the region from these faces: the region splits the part into rigid pieces and bends between them as a living hinge (see [Flexible bodies](../physics/08-flexible-bodies.md)). If the mesh's faces change afterwards, the section says how many of the region's faces are gone.

![A flexible region: the hinge band across the lid in orange, the faces of a new region selected](../../images/en/modeler-regions.png)

## Material and mass

Give each object a material (PLA, PETG, ABS, nylon, acrylic, plywood, MDF, FR4, aluminium, steel, carbon, rubber) and an infill ratio (for 3D printing). **Layer direction** (**Grain direction** for a wood and carbon) is one of the part's own axes: it turns with the part and goes to the world with it; **Automatic** takes a print as laid with its shortest side up and a wood as cut along its longest. The mass is computed from the volume; it is used when you send the part to the world. The **Measurement** section of the properties panel shows the size, volume, surface area, mass, centre of mass and principal moments of inertia. **Mass properties…** opens the full report: the inertia tensor at the centre of mass (g·mm²), the principal axes and moments; for one object the values are given along the **World axes** or **The object's axes** (its own origin and turn); with several objects selected, their total (by the parallel axis theorem). **Copy to clipboard** gives the report as text.

### Laminate

For a part made of fibre plies, choose **+ Laminate** in the **Material** tab of the properties panel. The first laminate is four carbon plies (0°, 90°, 90°, 0°; T300/5208) pulled with 100 N/mm along x. The plies run from the bottom up. Each row holds the ply's material (T300/5208, AS/3501, Scotchply 1002), its fibre angle **θ** (from the part's x axis, −90…90°) and its thickness **t** (mm), which starts at the material's ply thickness. **+ Ply** adds a copy of the top ply above it, and × removes a ply. **N (N/mm)** is the force per width along x, along y and in shear (xy), and **M (N·m/m)** the moment per width. The section is worked out at once by classical lamination theory. Its heading gives the number of plies and the total thickness. **First ply failure** names the first ply to break by the Tsai–Wu criterion and how many times the loads can grow until it does (red below 1). Under it are the mid-plane strains (εx, εy, γxy, in µε). The table gives each ply's stresses, at the face where its Tsai–Wu index is higher, in its own axes (σ1 along the fibres, σ2 across them, τ12 shear; MPa) and its Tsai–Wu index, red at 1 and above. A ply material written out with its own values through the API shows by its name and is kept. **Remove the laminate** turns the part back into one material.

### 3D print check

A part in a printed material (PLA, PETG, ABS, nylon) has a **3D printing** section in its inspector. Pick your printer; the part is checked as it stands (Z up, its lowest point on the bed):
- **Bed:** whether it fits the printer's build volume (turned sideways too).
- **Mesh:** whether it is closed; an open mesh cannot be sliced.
- **Overhang:** the area of downward faces flatter than 45° that are not on the bed; they need support. If one of the six ways down gives less overhang it says so, and **Put this face on the bed** turns the part that way.
- **Wall:** the thinnest wall, measured from each face through the part to the other side. Places thinner than two lines (0.9 mm) are flagged.
- **Bed contact** and the **estimate:** filament (g, m), time and layer count. The estimate counts the perimeters, the infill inside and the support under the overhangs at the printer's flow.

## View modes

Two buttons stand at the right of the toolbar. The **View** menu has how the part is drawn; the button beside it has the section, the analysis and the static analysis (hold it or right-click it for the three; the button opens and closes the one picked last).

- **Solid view** (Z), **Wireframe** (Shift+Z), **X-ray (transparent)** (Alt+Z), **Edges**; the first three are in the **Z** menu too.
- **Measure** tool: click two points to see the distance (snaps to vertices). It also gives the angle between the two faces you clicked, and for parallel faces the gap square to them (a wall's thickness, the space between two flanges). A click on a hole's wall shows the hole's diameter, centre and depth (holes are found from the part's own shape). When the first click lands on a flat face it also gives that face's area and perimeter (every polygon joined to it in the same plane counts as the one face; a face with holes counts their outlines too). Lengths and areas are in the unit chosen in Settings › Units (mm, cm, inch, mil).
- **Section**: every object is cut by a plane across X, Y or Z, the half facing the camera is taken away and the cut is shown hatched in the part's colour, so walls, holes and ribs show. Two parts side by side are hatched in different directions; where they run into each other the hatching crosses. The bar over the view picks the axis, the slider moves the plane through the model, **Flip** shows the other half. Display only: the objects do not change; the object in edit mode is not cut. **Properties…** on the bar shows the section's properties: the area of the cut at the plane, its perimeter, centroid, second moments and product about axes through the centroid, principal moments and the principal axis' angle, polar moment, radii of gyration and section moduli (mm, mm², mm³, mm⁴). It takes the selected objects, or the visible ones when nothing is selected, and copies to the clipboard. Use it to see how well a beam or a profile resists bending.

  ![Section: a plate and the bearing seat in its hole, hatched in different directions](../../images/en/model-section.png)

- **Analysis**: the faces are coloured by an analysis, and the bar below gives each colour's area and share. **Draft**: each face's draft angle along the pull direction (X, Y, Z, **Flip**), 90° less its angle to the pull; at least the minimum angle is **positive** (green, it comes out of one half of the mould), at most minus that is **negative** (red, the other half), in between **requires draft** (yellow: straight walls drag along the mould). Type the minimum angle and press Enter. **Curvature**: how tightly each face bends with its neighbours (its radius), in bands: flat, R > 50 mm, 10…50, 2…10 and tighter than 2 mm; sharp edges are not bends. **Symmetry**: faces with no mirror image across the X, Y or Z plane through the middle of the bodies show red. Display only; it also works with the section view.
- **Static analysis** (the loaded beam icon): a linear analysis of the part, in a study panel on the left from top to bottom: **Analysis type** (**Static**: the load held still, with **Large displacement** on the part's rotations followed step by step; **Frequency response**: the load swings; **Transient**: a sudden load or a knock; **Random vibration**: the part shaken where it is held by a random acceleration; **Buckling**: the load grown until the part buckles; **Plastic**: the load put on past the yield and taken off; **Crack**: the loads open a crack in the part; the dynamic kinds take a **Damping ratio ζ**, the transient its load's shape and the knock's length), **Material** (with E, ν and the yield stress), **Fixtures** (faces selected in edit mode, Tab, with face select, then **+ Fix the selected faces**; with **Held axes** XYZ every node on them is held, with one or two axes the faces stay put along those and slide without friction the other ways: a roller, a symmetry plane; **+ Elastic support**: the faces rest on a spring per unit area, **Stiffness** in N/mm³, every way or along X, Y or Z only: a rubber pad, the ground), **Loads** (from the **+ Load** menu, on the selected faces or the whole part; the kinds are below; **Temperature**, °C: the faces are held at it, the part warms through by steady conduction, its other faces insulated, and the thermal stress is taken from the **Stress-free T**; **Gravity**), **Mesh** (element size, 0 = automatic; the **mesh convergence check** solves on two coarser meshes too), the **Pre-check** (what is missing: no fixture, no load, faces no longer on the part; also a part that can still turn about an axis though it is held, a face given two temperatures, or a load that goes straight into a fixture) and **Solve**. A click on a row shows its faces selected. The part is meshed in quadratic tetrahedra (T10) and solved with the app's own finite element solver. Around holes, notches and inside corners, where the stress gathers, the mesh is cut up to three times finer than the element size (the report says how fine). The automatic element size goes down until the mesh fills the part; a typed size that leaves more than half of the part out of the mesh (walls thinner than an element) is not solved, and the panel says so.

  The faces picked are followed when the part changes: after a hole, a chamfer or a cut the study holds and loads the same surface, every piece of it if it was divided. When it was cut away, **Pre-check** tells which fixture or load has lost its surface.

  The kinds of load (a direction or an axis is along X, Y or Z, or three numbers):

  - **Force** (N) and **Pressure** (kPa): spread evenly over the faces; a pressure pushes each face inwards.
  - **Torque** (N·m): twists the faces about the axis, right-handed; on a shaft's end it is torsion's own distribution, T·r/J. The axis of a round or a flat face is taken by itself.
  - **Remote load** (N): a force at a point off the part (**Position**, mm), carried to the selected faces as a force and a moment, such as a load on an arm held 20 cm away.
  - **Point load** (N): put at a place on the surface and spread over its **Radius** (0: one and a half elements). A force on a single node would give a stress that grows without bound as the mesh is refined, so the radius is never smaller than an element.
  - **Bearing load** (N): pushes a round hole as a pin does; the pressure follows a cosine over the half it pushes, with none on the other half.
  - **Bolt** (N): the clamping force of a bolt through the selected round hole. Its head presses the ring round the hole's one end and the part it is bolted to presses the ring round the other with the same force; with a **Tightening torque** typed, the force comes from T = 0.2·F·d (d from the hole's diameter). In a hole open at one end only the thread holds the bolt: it pulls the hole's wall towards the open end, and the ring there is pressed back. A bolt clamps the part and does not push it, so a part with nothing but bolts on it needs no fixture.
  - **Acceleration** (g): pulls the whole part along the direction in proportion to its mass, as gravity does (a 5 g drop, a landing).
  - **Centrifugal** (rpm): the part turns steadily about the axis through **Position**; every point is pulled outwards by ρ·ω²·r (a propeller, a fan blade, a flywheel).

  - **From simulation**: the contact, joint, weld and rope forces the part carried in a run of a world. A run rendered in the world's **Render** window with the part's **Stress** on keeps that part's loads; in the part's analysis **+ Load ▸ From simulation** lists the runs of a part of this shape. The loads come with their twelve hardest moments; each is solved and the one with the highest stress is shown, and the **Moment** list picks one. The part's weight and acceleration come too, so the loads balance: no fixture is needed, the part's own inertia holds it. A part that stood fixed in the world needs the face it is held by.

  The loads are drawn on the part too: a force as an arrow, a torque and a spin as a ring, a pressure as small arrows spread over its faces, each with its value. Dragging an arrow along itself makes the load larger or smaller, dragging the dot at its end turns it (it settles on the axes and on the face's normal; not with **Shift** held), and a click on the value types it. **Esc** while dragging puts it back.

  The crack and topology kinds take every load but acceleration, centrifugal and a simulation's. Where the loads are not all forces, a crack's swing in a cycle is typed as a percentage of them.

  **Load cases** (in a static analysis) tell the loads apart by name: each load's **Load case** field takes a name (dead, live, wind). **+ Combination** adds the cases up with their factors (1.35·dead + 1.5·live); with no combination each case is solved on its own. The mesh is made once and all of them are solved on it, and the combination with the highest stress is shown by itself; the table gives every one's stress and safety, and the **Combination** list shows one of them on the part.

  **Load at the yield limit** (in a static analysis) says how much the part takes: the factor on all the loads together, and each load's size (N, N·m, rpm…) that brings the safety factor to 1 with the others as they are. A temperature's stress is not factored.

  In a transient analysis each load can have a **time table**: t (ms) and a factor, typed or read from a two-column **CSV** file, straight between the points and the last value held. Loads without one follow the study's sudden load or knock.
  The dynamic kinds find the part's lowest eight natural frequencies where it is held, and follow the point the held load moves most. The **Modes** table gives each mode's frequency and its effective mass along X, Y and Z (as a percentage of the part's mass); the **Σ** row adds them up, and near 90 % each way says the modes found carry the loads. A click on a mode's number colours the part with that mode's shape (exaggerated) and the size of its motion (0–1); a result chip goes back to the usual view. The **Dynamic response** section shows a plot. For **Frequency response** the plot is amplitude against frequency (logarithmic), with a peak at each mode. For **Transient** it is displacement against time. In both, a dashed line marks the held load's value, and below it the peak's place and how many times the held load's it is. The stress grows by the same factor. The modes are solved by superposition (each mode a damped oscillator with the same damping; the modes left out answer the load as if it were held). A steel cantilever's first mode comes out at 814 Hz (beam theory 815 Hz). At ζ = 0.02 its tip goes 24.3 times as far at resonance as under the held load (1/2ζ = 25), and 1.89 times under a sudden load.
  **+ Displacement** (in a static study) takes the picked faces not by a force but as far as you say (mm): a part pressed into place, an end a jack lifts. How many newtons that takes is written in the results table. It works in the small-displacement study, without load cases and load limits.
  **Large displacement** (in a static analysis) bends the part step by step under the load. The loads keep their directions and the part carries them as it bends. The stress is the bent part's own (Cauchy). For a long thin strip this corrects the deflection the linear analysis overstates: a 60 × 4 × 1 mm PLA strip pushed at its tip by 2·EI/L² drops 29.3 mm (the elastica 29.6 mm), where the linear analysis gives 39.3 mm.
  The **Buckling** kind finds by how many times the loads the part buckles. These are linear buckling's lowest four load factors, written as a note; the lowest shows in the results table as the **Buckling factor**. A factor under 1 means the part buckles under these loads, and is warned in red. With **Deformed shape** on, the part is drawn in its first buckling shape. The loads' stress softens the part through its geometric stiffness, and the part buckles where (K + λ·Kσ)·φ = 0. A part that is only pulled does not buckle. A 200 × 10 × 10 mm steel column held at one end and pushed along its axis at the other buckles 0.13 % above Euler's π²EI/(4L²). The geometry is taken as perfect: a real part buckles at a lower load because of its imperfections.
  The **Plastic** kind puts the loads on step by step and takes them off completely. Once the material yields it flows by J2 (von Mises) plasticity, hardening by its yield, tensile strength and elongation at break. Von Mises and displacement show the plastic solution under the load. Once the load is off, **Permanent set** shows the shape the part keeps and **Residual stress** the stress left inside; the table gives the largest of each and the largest plastic strain. A steel bar bent by end moments of 1.4 times its first yield and let go keeps beam theory's curvature to 0.7 %.
  The **Creep** kind holds the loads for hours: the part creeps by Norton–Bailey's law (ε̇ = A·e^(−Q/RT)·σⁿ·tᵐ) and its stresses relax and spread. Under **Creep law** go A (in MPa and hours, as sources give it), n, m, an optional Q (kJ/mol) and the temperature A was measured at; a material with a measured law brings its own. Then come the part's **Temperature**, the **Hours** and how many **Moments** to keep. With temperature faces each point creeps at its own temperature. In the result a **Time** bar moves between the moments (hours can be typed). A table sets the displacement and von Mises at t = 0 against the end. The most displaced point's curve over log time and a **Creep strain** layer follow, on one colour scale for every moment.
  The **Topology** kind looks for the distribution of material that carries the loads with the least give, on the part's own mesh (SIMP). The **Volume fraction** (5–95 %) is how much of the part stays. Faces selected with **+ Keep selected faces** stay solid too; the held and loaded faces always do. Gravity is off for this kind. The whole part's static solution comes first, then up to 150 iterations of the optimisation. While it solves, the status line gives its progress in percent and **Stop** ends it. In the result **Density** shows how full each node is (0 empty, 1 solid). The table gives the volume fraction kept and the compliance (the loads' work) at the first and the last iteration, and a chart its course over the iterations. **Add as a part** adds the part the densities leave, of the same material, as a new part beside this one. A part of 3456 elements takes about a minute.
  In the **Random vibration** kind the part is shaken at its held faces by a random acceleration along one axis (base excitation). The loads, temperatures and gravity are not used in this kind: the shaking is the load. Each row of the **Vibration density (PSD)** table takes a frequency (Hz) and a density (g²/Hz), drawn log–log between the points. The first table is NASA GEVS's qualification level for a component (14.1 g rms). **+ Row** adds a row an octave above the last, × removes one, and the input's g rms shows under the table. **Direction** is X, Y or Z; **Modes** (1–100) are the lowest modes used; the **Damping ratio ζ** is the same for every mode. In the result **RMS von Mises** (1σ) shows the RMS of the equivalent stress at every point, **Safety factor** the yield over the 3σ peak, and **Life** the life in hours by Dirlik's method on the material's S-N line. The table gives the input, the highest RMS stress, the 3σ peak, the lowest safety factor and the shortest life. The **Modes** table lists the modes that move at least 1 % of the mass, with their frequencies and their shares of the mass along the axis; **Σ** adds up every mode, and below 80 % more modes are advised.
  The **Crack** kind solves an edge crack with a straight front, running into the part from its surface, under the loads. **Position (mm)** is the crack's mouth (X, Y, Z in the part's own axes); **Plane normal** is the axis across the crack's plane, **Front** the axis its tip runs along, and **Depth (mm)** how far it goes in. The first crack sits on the part's top at its middle, across its longer side and a tenth of its height deep. **+ From the selected face** puts the mouth at the selected face's middle and turns the crack to grow from that face into the part. **K_IC (MPa√m)** is the material's toughness; another value can be typed. With **Load cycles** on, the loads repeat from nothing to their peak: **ΔF (N)** is the force's swing, and **Paris C**, **Paris m** and **ΔK_th** are the material's and can be changed. This kind takes force and pressure loads only (no temperatures, no gravity) and does not use the mesh check. In the result the **Crack front** table gives K_I, K_II, K_III, the equivalent K, J, K_IC and the safety (K_IC / K_eq), averaged along the front; a warning shows when K_eq exceeds K_IC. A chart shows K_eq against the crack's length with the K_IC line. With cycles, the **Growth** section gives the cycles to failure (∞ under the threshold), the critical length and the crack's length against the cycles. The colours are the cracked part's stress and displacement; at the crack's tip the stress is past the yield by its nature, so the yield warning is not shown for this kind.

  The solution assumes:

  - The material is linear elastic and the displacement small; the stress holds under the yield (apart from **Large displacement** and **Plastic**).
  - A print is as strong and as stiff as its infill makes it (PLA filled 30 %: 0.55 of a solid one). PLA, PETG, ABS, nylon, plywood and MDF come apart between their layers, and wood and carbon along their fibres, under a lower load; the safety factor, the life and the load at the yield limit count that. The random vibration and crack kinds do not, and their pre-check says so.
  - Glass, ceramic, concrete and acrylic break without flowing; their safety factor is read from what they bear pulled and pressed, not from the von Mises stress. Pressed glass bears more than ten times what pulled glass does.
  - A force and a pressure spread evenly over their faces. A sharp inside corner and a fixture's edge give a singular peak that grows as the mesh is refined, so the 98th percentile is written beside the highest value.
  - A fixed face is held completely, stiffer than a real joint. A sliding face does not move along the axis held and slides without friction the other ways. An elastic support pulls as well as pushes and does not let go.
  - A bolt's clamping force does not change under the load: the joint does not open and the bolt takes no share of the outer load.
  - The temperature spreads by steady conduction; faces given none are insulated, and load combinations do not factor it.
  - Buckling is for a perfect shape; a real part buckles at a lower load.
  - The stress round a badly shaped element cannot be trusted: make the elements smaller.

![Strength analysis: a steel cantilever's frequency response, its peak at 814 Hz](../../images/en/part-frequency.png)
  The result shows on the part in colours: **von Mises**, **displacement**, **safety factor** (against the yield stress and the load at which the layers or the grain part, whichever comes first; below 1 is flagged in red), **life**, **mesh quality** or, when temperatures are given, **temperature**. **Mesh quality** colours each node by its worst element: the lower of its scaled Jacobian and, for curved elements, its Jacobian ratio, 1 for a regular element and under 0.1 poor (red); the stress where it is red is not to be trusted. **Life** is how many cycles each point lasts before it fails in fatigue when the loads are repeated (S-N curve); a short life is red, and the shortest is written in the table. You choose how the load repeats: **0 → peak** (it comes and goes) or **± peak** (it reverses). For 0 → peak the mean stress is taken in by Goodman's line: where the part is pulled it wears faster than where it is pressed, and a compressive mean earns no credit. A steel with an endurance limit lasts for ever under it at ± peak, and under 2·Se·σu/(Se + σu) at 0 → peak; lives past that are written as 10⁹. The colour scale has ten bands: its unit (MPa / kPa / Pa, mm / µm), the result's own range or a range given by hand with **Fixed scale** (studies compare on the same scale); **Deformed shape** shows the part exaggerated. **Reliability** gives the mesh (element count and size, fixed and loaded nodes), the solver (iterations, residual, total load), the mesh uncertainty (GCI, from the 98th percentile stress on three meshes, with the mesh-independent value) and the **reference solution** (a case with a known answer, a steel cantilever loaded at its end, solved with the same solver and set against beam theory); under them stand this solve's own notes (the finest element, nodes left off a curved surface, badly shaped elements). Solved again after a change, **Comparison** puts the previous and the current result side by side; **Side by side in two views** splits the view: the current solve on the left (in the editor's own view), the previous one on the right, on the same camera (orbiting turns both) and on one colour scale spanning both (a colour is the same value in either view). When the part's shape changes the result no longer fits it: the colours come off the part and the panel asks for a new solve. The study is saved with the part.

![Static analysis: the stress in a steel cantilever](../../images/en/part-study.png)

## Saving and exporting

- The model is saved as a `.rwmodel` file (Ctrl+S).
Both are in the toolbar's **…** menu.

- **Import**: STL, OBJ, PLY, COLLADA (`.dae`) and CAD files: STEP (.step, .stp) and IGES (.iges, .igs). CAD files are meshed with Open CASCADE; every body of an assembly comes at its place and in its colour. STL, OBJ and PLY carry no unit: before the import a small window asks for it (mm, cm, m, in), shows the size each unit gives and suggests the one that gives a plausible size (an OBJ exported in millimetres and read as metres would be a 50 m part); it warns when the part comes out under a millimetre or over 20 metres in the unit chosen. Several files chosen together are asked once. The same is asked when a model is added in the **World**. An imported mesh is mended as it comes in: coincident vertices are welded, faces of no area and faces given twice are removed, T-junctions are split, holes of up to 64 edges (the gap a few missing triangles leave) are filled with a fan from their middle, and every face is turned the same way, outwards. The status bar says what was done and what could not be mended (`Mesh repaired: 1 holes filled, 1 inside-out faces turned`; when a larger opening or an edge three faces share is left, how many and that the part is not a closed solid); a sound mesh comes in as it is. Validation (`MeshRepairTests`): a 10 mm cube with its top missing, one triangle inside out, one given twice and one of no area becomes the closed 1000 mm³ cube; a tube with open ends stays open under a 16-edge limit and says so, without it both ends are filled.
- **Technical drawing**: **Technical drawing…** in the **…** list shows the part's sheet before it is saved (the export's **PDF technical drawing** writes the same sheet straight away): three views and an isometric one on A4, overall sizes, hidden lines, material and mass. Its round holes are named (A1, A2, B1 …; one letter is one diameter and depth) and the table on the right gives each one's diameter, depth and place from the view's lower left corner; the sheet becomes A3 when the table does not fit A4. **DXF** writes one view's visible lines (from the top, the front or the left) at full size in millimetres: it is for cutting with a laser or a water jet, and holes are true circles. Validation: `PartDrawingTests`.
  - **Section**: with **Vertical section** or **Horizontal section** on, a click on a view cuts the part there. The plane comes to a hole's axis or the middle when it is near; the cut face is hatched and named A–A. It is dragged by its line, or its place is typed in the list beside the sheet; it can look from the other side too.
  - **Detail**: a circle dragged on a view or a section is drawn larger on the sheet, at a scale of its own choosing or one from the list.
  - Delete takes the picked one off, Ctrl+Z undoes. The sheet grows from A4 to A0 as needed and the part keeps its scale. Sections and details stay with the part; the sheet is saved as PDF, SVG or DXF. In the world and the assembly the same window opens from **Technical drawing…** in the view's camera menu. Validation: `SheetSectionTests`.
- **Export**: STL (mm), OBJ, PLY, STEP (mm), PDF and DXF. STEP gets surfaces, not triangles: flat faces are whole, and cylinders, cones, spheres and rounded edges are true surfaces, so the program that opens the file sees a hole with its diameter. A screw thread, a gear's flank and a drawn curve such as an ellipse are curved surfaces too, one each: a plate with eight M6 threads is 694 faces and 3.6 MB instead of 16,230 triangles. Open (not closed) meshes are warned about. Use STL for 3D printers. Validation (`StepWriterTests`, `RealStepTests`): sixteen solids with slanted, crossed and countersunk holes, balls, a ring and a rounded block open as one closed solid each, and gmsh's kernel measures their volumes as their own formulas give them within 10⁻¹² (2·10⁻⁶ where two cylinders cross). Threads come within 3·10⁻⁶ of their formula and gears within 4·10⁻⁵ (`StepSweepTests`, `RealStepTests`); a gear of fewer than sixteen teeth, undercut at the root, comes within 3·10⁻⁴, as near as its mesh lets it. Against the same kernel the box, cylinder, sphere, plate with a hole and block with rounded edges gmsh writes come in with gmsh's volume and bounding box (exact on flat faces, within the mesh's deviation on curved ones: −0.40 … +0.06 %); the STEP files the bridge writes read in gmsh as one solid each, the same volume to a millionth and the same box to 0.1 µm.

## Send to the assembly

**Send to assembly** sends the selected parts (all of them when nothing is selected) to the project's [Assembly](06-assembly.md):

- Each part becomes a body of its own, with its computed mass.
- The parts arrive arranged as modelled, set up beside what is in the Assembly, on the floor.
- A project without an Assembly gets one first. You stay on the Part page.
- Sending a changed part again updates it where it stands. Its own origin and joints stay put.
- Two separate parts inside each other get a warning. Deleted parts are offered for removal from the Assembly.

![Parts sent to the Assembly, beside the robot](../../images/en/montaj-parts.png)

Each part's collision body is its own shape ([Rigid bodies and contact](../physics/02-mechanics.md)). To put a part into a test world as **one body** (an obstacle, a ramp), use **Put into the test world as a single body (obstacle, ramp …)** in the right-click menu. It targets an open test world, never the Assembly.

---

[← Previous: 4. Code](04-code.md) · [Contents](README.md) · [Next: 6. Assembly →](06-assembly.md)
