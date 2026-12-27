# 2. Circuit

The **Circuit** page (the **Schematic** button at the start of the toolbar, Alt+1) is where you draw schematics and simulate them live. The simulation runs on a real analog circuit solver: voltages, currents, heating and part damage are computed.

![Circuit page: line-follower schematic and oscilloscope](../../images/en/schematic.png)

The parts of the page:

- **Left:** a searchable part list.
- **Centre:** the schematic canvas and the toolbar above it (**Simulate** button, speed selector). A small bar appears over what is selected: rotate, mirror, duplicate, delete. A button with a marked corner is a group; hold it down or right-click it for its other tools.
- **Right:** the properties panel: the selected part, project info, part tolerance, shortcuts.
- **Bottom:** tabs in three groups: **Measurement** (oscilloscope, multimeter, board pins, nets), **Analysis** (fault finding, Monte Carlo, frequency response, DC sweep) and **Run** (serial monitor, events).

## A new circuit

1. Open a project or make one with **File → New project…** (Ctrl+N); then **File → Add a new circuit and board to the project**, or **+** → **New circuit and board** in the project explorer. The circuit is saved in the project's folder and opens.
2. The empty canvas says: pick a part on the left and click on the canvas; start at a pin and click another pin to draw a wire.

## Adding parts

1. Type the part's name in the search box on the left (e.g. `resistor 10k`, `LED`, `LM358`, `arduino`).
2. Pick it from the list and click on the canvas to place it.
3. The **A** key also opens the searchable part list.
4. The **P** key adds a power symbol (GND, +5V…).

The library has passives, diodes and LEDs, transistors and MOSFETs, op-amps, 74HC logic ICs, regulators, batteries and power supplies, switches and relays, DC motors and servos, sensors, displays and I²C modules, motor drivers, Arduino Uno / Nano, ESP32 boards and wireless devices.

The category list above the search box has two levels. Main categories (e.g. **Passive**, **Power**, **Measurement & Source**) have their sub-categories under them (e.g. **Resistor**, **Capacitor**, **Power supply**, **Signal generator**). Each line shows how many parts it holds. Picking a sub-category lists only that kind of part. The **Library** page has the same layout: below the main category buttons, the picked category's sub-categories appear on a second row. Picking a part shows its **model status** badges on the right first: **Electrical model** (whether it simulates), **PCB footprint**, **3D model**, **Mechanical model** (whether the world knows it as a solid with its own size and mass, and whether it has a moving output such as a servo horn or a motor shaft; amber: its mass is not given and a generic one is assumed), **Firmware** on programmable boards and **Model limits**; green means there, amber partial, grey not, and the tooltip says what each means. Under the badges come its **Manufacturer**, **Part number**, **Source** and **Licence** (built-in parts are RobotWin's MIT-licensed generic models; your own and imported parts are edited in the part creator, and the KiCad, Fritzing and SPICE importers fill them in). Parts compared with their maker's datasheet (LM7805, LM7809, LM7812, AMS1117-3.3; IRFZ44N, IRF540N, IRLZ44N, AO3400, IRF9540N, 2N7000; 1N4148, 1N4007, 1N5408, 1N5819, 1N5822, BAT54, BZX55C5V1; BC547B, BC557B, 2N2222A, 2N3904, 2N3906, S8050, BD139, TIP31C, TIP120, TIP122) also have a **Datasheet** badge and a **Compared with the datasheet** table: each row gives the quantity and its conditions, the model's value found by simulating the part as the library builds it, the datasheet's typical value and range, and whether it is in range, with the source under them. The same comparison is a test, so what the app shows is what is tested. Below them comes a **Properties** table. It lists every value of its simulation model (the ones this part sets differently from the default in bold), its pins and the model's name.

![The library: Measurement & Source → Power supply and the adjustable AC/DC supply's specifications](../../images/en/library-categories.png)

**Switching regulator modules:** **Power → Regulator** has step-down modules (LM2596 3 A, MP1584 mini 3 A, XL4015 5 A) and step-up modules (MT3608, XL6009). Use them to take 5 V or 12 V from a battery or an adapter. A module's IN+ / IN− go to the input and its OUT+ / OUT− to the load; the output voltage is the board's trimmer (**Output voltage**). The model is the chip averaged over its switching period. The inductor current, the current limit and the output and input capacitors behave as they do on the bench:
- **Efficiency:** the input draws the output power plus the switch, inductor, diode and switching losses. An LM2596 from 12 V to 5 V at 1 A, for example, gives about 85 %.
- **Dropout:** a step-down's output stays below its input. The LM2596's switch drops about 1.1 V, so it cannot make 5 V from 5.5 V.
- **Current limit:** past the limit the current stays at it and the output falls.
- **Power-up:** below its UVLO voltage the module is off. When it turns on, the output rises over the soft-start time, and the capacitors' charging current shows too.
- **Heating:** the losses heat the module, up to its thermal shutdown.

**Inductors** saturate: at its **Saturation current** an inductor has lost a tenth of its inductance and at twice it four fifths; instead of drawing a straight ramp its current runs away and strains the switch, the diode and the supply. An inductor whose saturation current is 0 does not saturate.

**A relay's coil** warms as it works, and a hot relay pulls in at a higher voltage. Fault finding tells when it is given more than 130 % of its **Coil voltage**: the coil of a 5 V relay reaches 133 °C on 12 V and burns within two minutes on 24 V.

**Modules' inputs** don't stand a voltage above their supply. Give 5 V to a pin of a module or a gate fed with 3.3 V, or 12 V to a motor driver's input, and fault finding tells which pin was at how many volts; with nothing to limit the current the pin burns and the module falls silent. Put a voltage divider or a level shifter in between. A GY-BMP280 has no regulator: feed it with 3.3 V.

**Linear regulators** (LM7805, AMS1117 …) let their output sag a little under load (load regulation; about 12 mV from 5 mA to 1.5 A on an LM7805). Their control loop is not infinitely fast: on a quick load step the output dips for a moment and, with a small output capacitor, rings a few times as it recovers (a 0.5 A step on 0.1 µF dips an LM7805 by ≈ 0.24 V). The part's **Output resistance**, **Output inductance** and **Open-loop resistance** set this; the LM7805's come from its datasheet's output impedance curve. The **Rated current** is what the data sheet promises, and the diagnosis tells of a load beyond it. The regulator holds its output up to the **Current limit**, gives that current into a short, and shuts down when its package reaches the **Thermal shutdown** temperature: an LM7805 on 12 V without a heat sink in 1.3 s, an Uno's 3.3 V in 0.2 s.

**The model's limits:** every model has limits. A part's page in the library and its inspector in the circuit have a **The model's limits** heading saying what that model leaves out or simplifies. For example, the regulator modules have no switching ripple, a button's contacts never get dirty, and the MOSFET is a level 1 model. Keep it in mind when reading a result.

## Wiring

1. Click a pin; the wire starts.
2. Click where you want corners.
3. Click the target pin; the wire ends. A double-click or **Esc** also ends it.

Helper keys:

| Key | Function |
| --- | --- |
| W | Wire tool |
| / | Corner direction (horizontal first / vertical first) |
| Shift+Space | Wire mode: 90° → 45° → free |
| Backspace | Undo the last corner |
| L / Ctrl+L | Net label / global label |
| Q | No-connect (NC) marker |
| J | Junction: wires crossing under the pointer join; pressed again on a junction placed by hand, they part |
| Eraser (toolbar) | Every click deletes what is under it (a wire, a part, a label, a note, an NC flag); the tool stays on, Esc goes back to select |
| Right-click empty space ▸ Units | The coordinates in the bottom-left corner in grid steps, mm, mil or inches; the choice is kept |
| T | Text: a note, title or description on the sheet (a text box when framed); double-click to edit |

Labels with the same name are connected; the name `GND` means ground. Two wires that cross are not connected; where the end or a corner of one lands on the other (a T) they join and a dot is drawn. To join two crossing wires, click the crossing with the junction tool in the toolbar (J); a dot is drawn and both wires become one net. Clicking a junction placed by hand again takes it away. Right-clicking a wire offers **Split wire**, **Delete this segment** and **Add label**.

## Editing

**Drawing**: the **Drawing** button in the left tool strip opens a strip of its own beside it (pressed again, it closes) with **Line** (click the corners; double click, Enter or Esc ends it), **Rectangle** (two corners), **Circle** (the centre, then a point on it) **Arc** (start, a point on it, end), **Bezier curve** (start, end, then its two control points; their handles show while drawing), **Table** (click its top-left corner: a 3 × 3 table comes and its editor opens: the cells, rows and columns added or taken away, column widths and row heights in mm, the text size and the rule; a double click or right-click ▸ Edit the table… opens it again; it stays upright when rotated) and **Picture…** (a PNG, JPG, BMP or GIF file; it follows the cursor and goes down where you click, at its 300 ppi size). A picture stays upright when rotated or mirrored, only its place changes; it is embedded in the project as PNG (large photos are scaled to 2048 pixels on their longest side). Drawings are a block's frame, a divider or a mechanical sketch; they carry no net and do not change the circuit. They are selected, moved, rotated, mirrored, copied and deleted like everything else, go into the PNG/SVG image and the KiCad schematic (as polyline, rectangle, circle, arc, bezier, table and image), and come in when a KiCad schematic is opened.

**Net class directive** (a directive label): right-click a wire and pick **Add a net class directive**; a stalk with a diamond on top and the class name in braces (first `{Power}`) stands on the wire. It names no net; the net it touches takes that net class when the PCB is brought up to date. Change the class with a double click, V or in Properties; a class the board does not have starts as a copy of Default, and its rules are set in the board's net classes. It moves, copies and groups like a label; ERC only warns when it touches no wire or pin. It goes to KiCad as the board's net class assignment.

**Rule area**: pick **Rule area** in the **Drawing** strip and click two corners; a dashed frame comes with the class in braces at its top left (first `{Power}`). Every net with a wire, a pin or a label inside it takes that net class when the PCB is brought up to date; a net class directive inside the area comes first. Change the class with a double click, right-click ▸ **Edit the net class…** or in Properties; the area is picked, moved, copied and deleted like a drawing.

**Hierarchical sheets**: a large circuit is split into blocks. Pick **Hierarchical sheet** from the toolbar's **Hierarchy** button, or press **S**, and click two corners; the frame shows its name above it (typed in place) and how many parts it holds below it. Double-click a sheet to open it. On the sub-sheet, parts, wires and labels are drawn as usual. A net leaves the sub-sheet through a **hierarchical label** (**H**, dashed outline) and joins the **sheet pin** of the same name on the sheet symbol's edge. Add the pin with the **Sheet pin** tool by clicking the edge, or with right-click ▸ **Sync sheet pins** from the labels inside. Set the pin's and the label's direction (input, output, bidirectional, tri-state, passive) with a right-click. Wires start from a sheet pin too, so a net on the parent sheet runs down into the sub-sheet.

The connection rules:

- A sub-sheet's local labels are its own and are named by the sheet path in the netlist, such as `/Motor/IN1`; a label of the same name on another sheet is a separate net.
- Global labels and power symbols (GND, +5V) are the same net on every sheet.
- The label button in the tool strip is a group: press and hold or right-click to list **Net label** (L), **Global label** (Ctrl+L) and **Hierarchical label** (H); the one picked becomes the button's face.
- Parts standing at the same place on different sheets do not touch.

With a sheet open, a path bar appears at the top left: **◀ Back**, **▲ Up** and **▶ Forward**, then every step from the root to the sheet (each one clickable); **▾** lists the sheets below. Shortcuts: Alt+↑ or Alt+Backspace goes up, Alt+← back, Alt+→ forward. Find, ERC and **Go to ▸ PCB** reach a part on another sheet by opening that sheet. ERC warns about a hierarchical label with no pin on its sheet symbol and a sheet pin with no label inside. All the sheets are one design: the PCB, the simulation, the bill of materials and the netlist see them together. Exported to KiCad, every sub-sheet becomes its own `.kicad_sch` file, standing on the root sheet as a KiCad sheet symbol.

**Bus**: a single thick blue line that carries many nets. Draw it like a wire from the **Hierarchy** menu or with **B**, and put a label on it named `D[0..7]` (a vector: D0…D7) or `{SDA SCL}` (a group). A **bus entry** (**Z**) draws a short 45° stub down and to the right of where you click on the bus (to the left with Shift); the wire on the stub gets a label with the member's name (`D3`). The bus itself joins no wire it touches; the members join by their labels' names. When a sheet pin and the hierarchical label inside carry a bus name (`D[0..7]`), each member joins the member of the same name in the sub-sheet. ERC does not warn about a bus's free end or its label.

| Key | Function |
| --- | --- |
| M / G | Move / drag (with G the wires stretch) |
| R / Shift+R | Rotate |
| X / Y | Mirror horizontally / vertically |
| Ctrl+D | Duplicate |
| Ctrl+C / Ctrl+X / Ctrl+V | Copy / cut / paste (also between tabs) |
| Del | Delete |
| E | Properties (also with several parts selected) |
| V, F2 or double-click | Edit the value in place (e.g. `4k7`) |
| D | The part's datasheet |
| Ctrl+F / Ctrl+H | Find / find and replace (`*` and `?` wildcards) |
| ? | All shortcuts |

- **Annotate** (in the toolbar's **…** menu): numbers part names (R1, R2, C1…) by row or column; the names on the PCB and in the assembly follow.
- **Fields table** (right-click empty space): every part of the sheet in one table with its reference, kind, value, package and description. The same kind and value share a row (or one row per part if you like). A row's value typed or picked from its list changes every part of the row, one step to undo; a value with a unit that does not read (4k7, 100nF) is refused. Clicking the references selects those parts on the sheet.
- **Group** (Ctrl+G): the selected parts, wires, labels, texts and shapes become one group. Clicking any item of a group selects the whole group, so a sub-circuit moves, turns, copies and deletes as one piece. A selected group shows a dashed frame with its name. **Ungroup** (Ctrl+Shift+G) takes it apart. Groups are saved with the file; a copied and pasted group is a new group. Both are also in the right-click menu and in a multiple selection's properties.
- **Electrical rules check (ERC)**: finds unconnected pins, single-pin nets, output conflicts and unpowered power inputs. Right-clicking a row offers **Mark as exclusion…** with a note (kept with the part and the net, so it holds when the part moves) or the rule's severity (error, warning, info, **Do not check**); both are saved with the schematic and can be undone. The **Exclusions** box lists the accepted ones too.
- **PCB footprint**: choose the footprint the part uses on the PCB.

## Simulation

1. Press **Simulate** on the toolbar, or **F5**.
2. While it runs:
   - Click buttons and switches.
   - Turn potentiometers with the mouse wheel.
   - Click a wire: the oscilloscope starts measuring there.
   - The **Simulation layers** button on the top bar (the layers icon) switches what is drawn over the sheet one by one: **Voltage** (wires coloured by their net's voltage), **Current flow** (dots moving along two-pin parts), **Stress (power, temperature)** (a part using more than 60% of one of its ratings glows from amber to red, with which rating and how much), **Digital (logic level)** (1, 0 or ? on the nets of MCU pins and logic gates: 70% of the supply or more is 1, 30% or less is 0, in between undefined: a floating input, a weak pull or outputs fighting) and **Fault points** (a damaged part ringed in red with the reason, findable when zoomed out). The choices are kept.
   - Select a part: **Live values** appear at the top of the Properties panel: its pins' voltages, the current through it (a MOSFET's VGS, ID and power loss; a servo's target and actual angle, current and its torque from the current) and every rating it is held to (voltage, current, power, temperature) with its value and limit; the bar under each shows how close it is (green comfortable, amber near, red over). It refreshes a few times a second.
3. **F5** again pauses, **Shift+F5** stops. **Step 1 ms** advances one step.
4. Speed: **0.01×**, **0.1×**, **Real time**, **5×**, **20×**.
5. The run button's arrow has **Fast run**: the boards' code runs in slices ten times as long, and the circuit is stepped less often meanwhile. The code still runs every cycle and sees each input change at its own cycle, one slice later.

The status bar shows simulation time. If the PC cannot keep up with real time it shows "…% of real time".

### Part damage

A circuit that would burn in real life burns here too: an LED without a resistor, a motor drawing too much current, an electrolytic capacitor fitted backwards… A burned part is marked and written to the **Events** tab.

Most semiconductors first burn out as a short. If the supply keeps giving current, the wires inside melt at 660 °C and the part is open; a burst capacitor opens too, once it has boiled dry.

- In the **Fault finding** tab, **Why?** explains why the part burned.
- While the simulation runs, a click on a problem in fault finding shows the part's **current path**: the parts in series with it (their current between a tenth and ten times its own) and the supply are marked and the wires between them glow amber; the path closes through the supply to ground. Side branches and idle parts are left out.
- After fixing the circuit, renew the parts with **Repair damaged parts**.
- To switch damage off entirely, turn off **Simulation → Part damage (burning out, fuses)**.

### Fuses and protection

- **Fuse:** fast and time-lag glass (5×20, 6.3×32), ceramic and blade (mini, standard, maxi). Its element heats with the current; its time–current curve comes from the heat balance. A blown glass fuse shows its element parted and its glass sooted.
- **Fuse box:** one supply in, four fused ways out; each way's rating and body are typed (0 = an empty slot). An overloaded way blows alone.
- **Circuit breaker (B, C, D):** a click in the simulation opens and closes it as a switch. The thermal release trips on an overload by its bimetal (in 1–60 s at 2.55 In), the magnetic release on a short circuit at its curve's threshold (B 3–5, C 5–10, D 10–20 times). After a trip the bimetal stays warm for a while.
- **Residual-current device:** compares the current going out on the line with the current coming back on the neutral. When the difference (what leaks to earth) passes its rated residual current (30 mA) it opens both poles: not at half of it, within 300 ms at it, within 40 ms at five times it. A click opens and closes both poles together.
- **USB port:** the computer's port that feeds a board gives 1 A at most. When the load asks for more, the port turns off after 8 ms and is tried again 0.1 s later; it goes on turning on and off for as long as a short is there. The **USB 5 V** source has a limit of 1 A as well, and every fixed source has a **Current limit** setting (0 = none).

### Nets (net navigator)

With the eye-shaped **Highlight net** tool in the Select tool's group (hold the Select button or right-click it), clicking a pin, wire or label makes that net stand out on the schematic and the board; clicking the same net or empty space clears it (the key left of 1 highlights the one under the cursor).

The **Nets** tab lists every net of the sheet with its pin count: ground first, then the named nets, last the ones named after a pin (dimmed). The search box filters by net name or by pin (`GND`, `R1`, `R1.2`). Picking a net highlights it on the sheet, takes the view there and highlights it on the PCB too; its pins are listed on the right with their part kinds, and picking a pin selects its part.

### Board pins

You can drive the pins of an Arduino or ESP32 that has no code by hand in the **Board pins** tab: input, pull-up, LOW, HIGH or PWM.

## Design alternatives

You can keep versions of the same circuit together: alternatives in which some parts are left off, or some values or parts are different. For example a cheaper version without the flyback diode, or one with 1 kΩ instead of 330 Ω for a longer battery life.

1. In **Simulation → Design alternative → Alternatives…**, add one with **New alternative**, and write its name and what it is for.
2. With the alternative chosen, select a part. In the **Alternative** section of its inspector, give its state in that alternative with **Not fitted in this alternative** or **Value in this alternative**. The parameters above belong to every alternative.
3. A part that is not fitted shows faded and crossed out on the sheet; a part with another value shows that value highlighted.

The chosen alternative is changed in the list beside **Simulate**. It is the one simulated, and the one that goes into the bill of materials (BOM), the manufacturing files (the BOM and pick-and-place file of the Gerber package) and the assembly. A part that is not fitted keeps its pads on the board; the board is one for every alternative.

**Compare** simulates each alternative and the design as drawn for the same second and puts them side by side: the supply's mean and peak power, the charge drawn (mAh), the hottest part and the parts that failed. With **Run the boards' code too** ticked (the default), the Unos' / Nanos' compiled code and the ESP32s' sketches run in each alternative too; ESP32 sketches are built first. Each board's last printed line shows in the **Board output** column, so how an alternative changes the code's behaviour is compared as well. Unticked, only the circuit runs.

![Design alternatives](../../images/en/variants-window.png)

Alternatives follow parts by their identity, not their names: renaming a part keeps what it is in each alternative.

## Opening a KiCad schematic

**File → Open…** (Ctrl+O) opens a KiCad schematic (`.kicad_sch`, KiCad 6–10) as a new circuit; its sub-sheets are read from the same folder.

- The connections are worked out by KiCad's rules: wire ends and labels on a wire join it, a crossing without a junction does not; labels of a name join within their sheet, global labels and power symbols across the design, hidden power pins by their name; a sheet pin joins the sub-sheet's hierarchical label of its name (on each copy when the sheet is used more than once).
- Buses too: vectors (`D[0..7]`, members matched by their place), groups (`I2C{SDA SCL}`, members by name), aliases (`{USB}`, defined in the schematic or the project); a bus passes into sub-sheets through sheet pins.
- The nets are KiCad's own netlist: this is tried against what `kicad-cli` exports for every example design that ships with KiCad (73-sheet ones included).
- Each symbol is mapped onto a simulation model by the same rules as importing a library; its value (10k, 100nF, 5V…) and footprint come from its own fields. The value is told apart from what is written beside it: "10 uF 50V", "0402 4k7 1%", "100NF/X7R", "0R", "104" (a capacitor's three-digit code, 100 nF). A capacitor's or an inductor's value without its unit ("100") is not guessed: the part keeps its own. A battery's voltage becomes the cell count of a real chemistry (9 V = 6 alkaline cells); when none fits it is a Li-ion pack with a regulator (5 V: two cells and a regulator).
- A circuit exported with **Export to KiCad** comes back as it was: its symbols say in hidden fields which part they are and what is set on them (they stay when KiCad saves the file). A value or a footprint changed in KiCad is taken over.
- A symbol whose units are drawn apart (the two halves of a dual op-amp) becomes a part per unit: U1A, U1B.
- The parts keep KiCad's places and orientations; our symbols are larger, so the drawing is spread in proportion, and a part that does not fit moves right or down. Every sub-sheet becomes a sheet of its own, standing on its parent as a sheet symbol where KiCad had it (double-click to open it); the sub-sheets' labels are global, so the nets join across the sheets by their names. Each pin joins its net by a short wire and a net label; GND gets a ground symbol, the other power nets a supply symbol. Pins left open come with their markers.
- Symbols with no model and no generic part of their pin count are left out; those marked "do not populate" (DNP) in KiCad are not simulated. Which ones is said when it opens.

![A circuit opened from a KiCad schematic](../../images/en/kicad-schematic-import.png)

## FMU models (FMI 2.0 and 3.0)

An **FMU** (`.fmu`: FMI 2.0 or 3.0, co-simulation or model exchange) exported from tools such as Modelica, Simulink, 20-sim or OpenModelica runs as a block in the circuit.

- **File → Open…** opens an `.fmu` as a new circuit with its block placed; **FMU (FMI 2.0 / 3.0, .fmu)…** in the menu of the external library icon on the **Library** page's top bar adds it to your library as a part. The FMU file is inside the part: it travels with the project.
- Each **input** of the block is a pin on the left, each **output** a pin on the right; **REF** is the reference the voltages are measured from and driven against (usually joined to GND). An input reads its pin's voltage against REF; an output drives its value onto its pin through 1 Ω.
- The FMU's parameters are the part's parameters (with their start values); **Communication step** is how often the circuit and the FMU meet (by default the FMU's own step, or 1 ms). At each one the inputs go in, the FMU moves on with its own solver, and the outputs hold until the next.
- FMUs with a 64-bit Windows binary run (`binaries/win64` in FMI 2.0, `binaries/x86_64-windows` in FMI 3.0). FMI 3.0's typed variables (Float64, Float32, Int8–UInt64, Boolean, Enumeration) are read and written through their own functions; array variables and clocks are not exchanged with the circuit. A co-simulation FMU steps with its own solver. A model-exchange-only FMU has its states solved by RobotWin's own integrator. That integrator is an adaptive Dormand–Prince 5(4) method; time events, state events (the instant an event indicator changes sign, found by bisection) and step events are handled as FMI 2.0 and 3.0 ask; the same integrator solves both versions.
- In the headless engine an FMU's binary runs in a process of its own. If that binary crashes, only the FMU stops: its outputs let go, the event `fmu_crashed` says so, and the simulation goes on. The same holds for an FMU that reports an error or gives a value that is not a number; the event is then `fmu_failed`, with the reason and the FMU's own last message. What the binary prints is kept as one of its messages.
- The circuit and the FMU meet only at the communication points: the inputs are the voltages there, and the outputs hold until the next point (a zero-order hold).

![An FMU block](../../images/en/fmu-block.png)

## Exporting

From the circuit page you can export:

- Bill of materials (BOM): below
- KiCad netlist (`.net`)
- SPICE netlist (`.cir`): below
- FMU (`.fmu`, FMI 2.0 or 3.0 co-simulation): below
- Image (PNG / SVG)
- Print / PDF (Ctrl+P)

### SPICE

The `.cir` file is the circuit the simulation solves: a heater's resistance, a battery's voltage and internal resistance and the transistors' models are written with the same values; a regulator, an op-amp and a relay are behavioural sources. It runs in ngspice as it is (`.op` and `.tran`). Parts SPICE has nothing for, such as motors, servos and boards, are named in the file on a `not exported` line. Semiconductors do not warm up with their current in the file, so a transistor that gets hot drifts apart over time. From a script: `circuit.export_spice`.

### FMU

**FMU (FMI 2.0 / 3.0 co-simulation, .fmu)…** saves the circuit (its active alternative) as an FMU that other tools (Modelica tools, Simulink, Python's FMPy, another RobotWin) run as a block. The version is the file type in the save dialog: FMI 2.0 opens in the most tools, FMI 3.0 also gives time as its independent variable. Both pass FMPy's validation with no problems, and an RC filter follows the RC curve within 0.02 V.

- Its **ports** are the root sheet's global labels whose **Direction** (right-click the label) is **Input** or **Output**. An input label's net is driven against GND by an ideal source at the value the importing tool sets (held over each communication step); an output label gives its net's voltage against GND. Both are in volts.
- The room's temperature is a **parameter**, `ambient` (25 °C unless the importing tool sets it before the first step).
- The FMU carries the schematic and RobotWin's own solver compiled to a native 64-bit Windows binary: the importing side needs nothing installed.
- The parts you made or brought in go along, without their 3D models and footprints. The boards' code does not run in the FMU: it carries the circuit's electrical model.
- From a script: `circuit.export_fmu`, where any net or pin can be a port.

### Bill of materials and sourcing

The **BOM** command opens the bill of materials in a window. Identical parts are one line; instruments, generators and lab supplies are simulation's tools, not taken onto the board, so they are not listed.

- Give each line its **manufacturer**, **manufacturer part number** (MPN), **supplier**, **supplier part number**, **unit price** and the supplier's **minimum order**. They are kept with the project; parts with a model (IRLZ44N, LM7805, 1N5819…) get it as their MPN on their own.
- With **Boards** given, each line's order is worked out: what the boards need, or the supplier's minimum when that is more (in orange). The bottom line gives the total, the cost per board and how many lines have no price yet.
- **Save CSV** saves the whole list.
- **JLCPCB / LCSC**, **Digi-Key** and **Mouser** give that supplier's lines in its own upload format: JLCPCB's assembly BOM (Comment, Designator, Footprint, LCSC Part #), and Digi-Key's and Mouser's bulk add files.

## Next step

When your circuit is ready, go to the **PCB** page (Alt+2) or write the board's code (Alt+3). The instruments are covered in [8. Instruments](08-instruments.md). How the solver works: [Circuit solver](../physics/01-circuit.md).

---

[← Previous: 1. Getting started](01-getting-started.md) · [Contents](README.md) · [Next: 3. PCB →](03-pcb.md)
