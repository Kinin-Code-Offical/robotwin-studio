# 1. Getting started

In this chapter you install RobotWin Studio, learn the parts of the screen and open your first project.

## Installing

**Requirements.** Windows 10 or 11, x64 (on Windows on ARM the app runs; the STEP / IGES and FMU components are not there yet). Minimum: 2 cores, 4 GB of memory, a graphics card with Direct3D 10.1 (without one the view is drawn in software). At this level most templates run at real time or faster; liquids, steam and flexible bodies slow down. Recommended: 4 or more cores, 8 GB, Direct3D 11. The measurement: [Performance from release to release](../../PERFORMANCE.md).

1. From the [GitHub Releases page](https://github.com/Kinin-Code-Offical/robotwin-studio/releases/latest) download the installer, `RobotWinStudio-Setup-<version>.exe`. It is small: it downloads the parts you choose from the same release and checks each one.
2. Run it. On the first page choose the **language** (the installer's and the app's) and the **kind of installation**:
   - **Full** (recommended): the app, its own .NET 10, the Arduino compiler and STEP / IGES support. Everything works offline right away.
   - **Lite**: the app alone; it uses the .NET 10 Desktop Runtime of your PC (and brings its own copy if there is none). The compiler and STEP / IGES can be added later.
   - **Custom**: tick the components yourself.
3. Choose **how**: for this user (default, no administrator rights), for all users (asks for an administrator) or **portable** (a folder only, e.g. on a USB stick: no shortcuts, registry entries or file types).
4. When it finishes, open **RobotWin Studio** from the Start menu.

To add or remove components later, use **Settings → Updates → Change components…** (or Windows **Settings → Apps → RobotWin Studio → Modify**). To uninstall, use Windows **Settings → Apps**. An update downloads only the files that changed; components that did not change stay as they are. At the first start, the row at the top of Home shows what the computer has (.NET, the graphics card, the Arduino and ESP32 compilers, STEP / IGES, the projects folder); clicking a missing component installs it. Once closed, it stays under **Settings → Updates → System**. **Settings → Updates → Check** compares every installed file with how it was installed, **Repair** installs again the components with a missing or damaged file; **Downloads** shows the ESP32 toolchain and the Bluepad32 core the app fetches when first needed, with their sizes (downloaded now, or removed), and clears the build cache and the downloaded setups; the download speed is limited there too. To compare a version (0.14 or later) with an older or newer one, use **Install beside** under **Settings → Updates → Older versions**: that version is installed into its own folder with its version in its Start menu name, and the open copy stays as it is; settings, library and projects are shared. The copies on the computer are listed under **Settings → Updates**. An update tries the new version once after installing it; if it does not start, the previous version is restored as it was. To install without the internet, put the release's `.rwpack` files next to the installer.

### To compile your own code

| Board | Tool needed | How to install |
| --- | --- | --- |
| Arduino Uno / Nano | The Arduino compiler: `arduino-cli`, the AVR core and the library list | **A component of the installer** (in the full installation); in a lite one, add it with **Settings → Updates → Change components…** |
| ESP32 | Visual Studio C++ tools (MSVC) | Visual Studio 2022 or Build Tools with the **"Desktop development with C++"** workload |

To use an `arduino-cli` of your own, enter its path under **Settings → Compilers**. The app finds MSVC itself; if it cannot, enter its path there too.

## First launch

A splash screen appears while the app opens: the product's name and version, on the bottom band what is being loaded and how far it has got, and a thin progress bar along the edge. The photo behind it is a licence-free stock photo standing in until RobotWin's own artwork; its author is credited on the bottom line. Then the **Start** page.

![Splash screen](../../images/en/splash.png)

The home page has:

- The **New project**, **Open project…** and **Open document…** buttons. A project is a folder: its circuits and boards, its parts and its worlds live in it. **New project** asks for a name, a place (Documents\RobotWin Projects by default; a folder the app made under its Turkish name, RobotWin Projeleri, is listed too) and a template: an empty project, a circuit or robot example, or a world template; the project's folder opens and the template's document is saved and opened.
- **Templates**: one list, **Empty project** first, then ready circuits at beginner, intermediate and robot level (LED and button, Arduino Blink, LCD + OLED, ESP32 PWM, motor with a MOSFET, op-amp, 7805, RC filter, relay, NAND, line follower, obstacle avoider, micro quadcopter). Each example is a card: its cover is drawn in 3D from the example itself (a circuit's board with its parts, a robot's robot), with its level and the areas it uses (Circuit, PCB, Code, Assembly, World) under it. Resting the pointer on a card shows its cover large with its description. Clicking a card first shows a short info screen: what it teaches, its parts and the tools it needs (for example whether its firmware comes prebuilt or needs the Arduino compiler); **Open** makes a new project from it.
- At the end of the list, ready-made world templates, their covers their own scenes; a click opens **New project** with that template (empty workshop, servo arm, two-wheel car, ultrasonic sensor, remote-controlled car, water rocket, solid-propellant motor…).
- On the right: **Recent**, **Automatic backups** and common **Shortcuts**.

![Home page](../../images/en/home.png)

![Example info screen](../../images/en/example-info.png)

> Tip: an example opens in a new tab. Do not be afraid of breaking examples; the original stays unchanged unless you save over it.

## Your first project: an interactive guide

The first time you open the app a small quick-setup window asks for the language (English, Türkçe), the theme (dark, light), the interface size and whether to start the 5–10 minute guide. The theme and the size apply as you pick them; for a new language the app opens again and starts the guide there if you asked for it. All of them can be changed later in **Settings**. The guide is offered only on this first start (**Skip** passes it); later **Help → First project guide** starts it again at any time.

The guide stays in the bottom right corner as a small card. At each step it says what to press and draws an orange outline around that control. It notices by itself when you have done the step and moves on. The card's button (for example **Open servo arm** or **Upload and run**) does the step for you; **Skip this step** moves on.

1. **Open the ready servo arm:** an Arduino Uno drives two SG90 servos.
2. **Run it and watch:** the arm sweeps.
3. **Open the code:** the arm's Arduino code opens on the Code page.
4. **Change the code:** the 2 in `step = 2` on line 23 comes selected; type 6. The arm sweeps three times as fast.
5. **Load it onto the board:** the code is compiled, loaded onto the Uno, and the world starts over.
6. **Measure the current:** the **Cables and measurements** tab shows the current in the servos' cables live.
7. **Save:** the world is kept with the code you changed.

![The first-robot guide](../../images/en/guide.png)

## The parts of the screen

| Part | Where | What it does |
| --- | --- | --- |
| Menu bar | Top | **File**, **Edit**, **View**, **Simulation**, **Window**, **Help**. **F10** opens it from the keyboard. |
| Document tabs | Next to the menu | Open circuits and worlds; a saved file shows its own name. Unsaved changes show as a dot where the close button is. When the tabs do not fit, the strip scrolls with the mouse wheel or its arrows; **▾** lists every open tab. Right-click and **Pin** keeps a tab at the left, out of the bulk closes, and the file opens pinned next time too. Drag tabs to reorder them. **Ctrl+Tab** next tab, **Ctrl+W** closes a tab, **Ctrl+Shift+T** opens the closed file again. |
| Editors | In the document itself | The editors are not a line of their own: a click on a document in the project explorer opens it in its editor (a circuit and board in Circuit, a part in Part, a world in World). The circuit's three views are the buttons at the start of the toolbar: **Schematic**, **PCB**, **Code**; a world with a board in it and an assembly have them too, and the explorer lists them under the document. The title bar keeps only the tools every project shares: **Library** and **Help**. **Alt+1**, **Alt+2** and **Alt+3** open the circuit's schematic, board and code, **Ctrl+1…8** the tab in that place and **Ctrl+9** the last one; the logo at the top left or **Ctrl+0** returns to Start. |
| Project explorer | Left edge | The project's folder by kind: **Circuits and boards**, **Assemblies**, **Parts**, **Worlds**, **Studies** and recordings. Open documents that have no file yet stand at the top under **Unsaved**, with their views. Each document starts with its kind's icon and shows its state and where it is used: in how many assemblies and worlds a circuit or a part is, what a world holds. An amber icon is a document whose circuit or part has changed since it was put there, a red one a document that cannot be read or whose source is missing. The **+** in its header (or a right click on the list's empty part) adds a **Circuit and board**, a **Part**, an **Assembly** or a **World**, and **Import…** copies another project's documents in; documents dragged from Windows' explorer are imported too. A right click on a document: **Open**, a circuit's views, **Add to assembly**, **Add to world**, **Rename…** (F2; the worlds that use it follow the new name and stay up to date), **Duplicate**, **Export…** (one file, to take to another project), **Delete…** (Delete; to the recycle bin), **Show in folder**, **Copy path**. An assembly is a document of its own: it may take boards and parts from several projects, each staying linked to its own. **Move its assembly into a document of its own**, on a circuit's right click, frees an assembly that still lies inside an older project. The list follows the folder's files as they change; a document opened from outside the project opens its own folder as the project; the project open last comes back at the next start. It folds on a narrow window and in focus mode. |
| Page | Centre | The editor of the document in front. |
| Status bar | Bottom | Problem counters (errors ⊗, warnings ⚠), latest message, simulation state, part and cable counts. |

![The project explorer: projects, parts and worlds with their state; the open world highlighted](../../images/en/project-explorer.png)


![New project: its name, its place and the chosen template's cover](../../images/en/new-project.png)

### Window features

- **Workspaces:** the **Workspace** picker in the title bar (or **Window → Workspace**) opens layouts ready for a task: Circuit design, Measuring (the sheet with the oscilloscope below), Code, PCB, Mechanics, World, World simulation (cables and measurements below), Analysis (the sensors' log below and the analysis window beside it) and Beginner (the circuit page, with each toolbar icon's short name beside it; **Settings → Appearance → Words beside the toolbars' icons** turns that on and off). The built-in workspaces also set the tool strips on the canvas edge for the task: open for designing, folded to their handle in Measuring and World simulation, and the grid strip closed in World simulation. Arrange the panels and strips as you like and **Save the layout on screen as a workspace…** to make your own (the strips' places and states are kept with the panels); **Reset to the default layout** puts the panels back where they start. **Save the layout on screen in the project** writes the layout into the project: it is saved with it, comes back by itself whenever the project opens and stands in the picker as **Project layout**; **Remove the project layout** takes it out. World and Montaj files carry their own layout too: with one open the menu offers **Save the layout on screen to the world** (**to the Montaj** in a Montaj), the layout is written into the .rwworld file and comes back when it opens.
- **Command palette (Ctrl+K):** find any command, page or part by typing its name. You can also type what you want like a sentence, in any word order: "add MOSFET", "watch U3 current", "run design rule check", "show the selected part on the PCB", "check the assembly mates" (the Turkish interface also takes Turkish case endings: "servo motorun akımını izle"). The open page's commands come first, and only the commands that can run right now (such as "show on the PCB" while a part is selected) are listed. Click the ☆ at the end of a row (or press Ctrl+D) to add the command to **Favorites**: with nothing typed the palette shows the favorites first, then **Recently used** (the last six commands).
- **Split view (Ctrl+\\):** shows two pages side by side, e.g. the circuit and the PCB together.
- **Detach:** **Window → Move this page to a separate window** moves a page to a second window (e.g. a second monitor).
- **Focus mode:** **View → Focus mode** hides the project explorer and the status bar.
- **Explanations:** panels hold only labels, values and states. What a panel shows and how it is used is under the **?** in its header, which appears only while what it shows has an explanation. Outside the panels (settings cards, the library's detail) a small **?** in its place opens it.
- **Moving, minimizing and tearing off panels:** on the world, circuit and PCB pages the side panels (scene tree, add list, part library, properties) and the bottom tabs tear off into their own window when dragged by their header; drop the window on an edge to dock it left, right or in the bottom panel. The **Minimize** button in a header folds that side into a thin strip with the panels' names at the edge; a click on the strip opens it again. **Ctrl+Space** is full view: every panel steps aside and the canvas takes the whole window; pressing it again brings the panels back as they were. The layout is kept. See [World → Arranging the panels](07-world.md#arranging-the-panels).
- **Folding sections**: in the Circuit, PCB and Part property panels every section heading has an arrow before it; a click on the heading folds or opens the section. The World inspector's component cards work the same way. Which sections are folded is kept between sessions.
- **Tool strips**: on the Circuit, PCB, Part and World pages the tools stand in a column of icons on the canvas' left edge. Drag one by its **≡** handle: dropped on another edge or a corner it settles there, elsewhere it floats. A double click on the handle, or right-click ▸ **Move to its own window**, takes the strip out into a small window (a second screen too); a double click again or **Put back** docks it. A group's tools (drawing) open in a strip of their own beside the main one. Where they stand is kept page by page. The top bars are icons only as well; the name and the shortcut are in each icon's tooltip.
- **Problems:** the counters at the left of the status bar count the whole project's errors and warnings: the circuit's ERC, the PCB's last DRC, the last build's errors, the **Assembly** (an assembly behind its projects), what the **Project** check found missing (compilers, libraries, parts; a PCB behind its schematic) the **Assembly check** (in the open world or Montaj, run with **Check**: parts that overlap, holes off-axis, cables too short or too tight, a board and its parts reaching past the walls, floor or lid of the box its PCB is given (PCB → DRC → **Box**); parts fixed to each other or to the same body do not count, and a row selects the part or the cable) and, as notes, **Model limits** (what the simulation models of the circuit's parts leave out: thermal noise, core loss, the radio being a model …; a row shows the part). When an area's check is older than its last change, an info mark shows beside them. A click on the counters (or "Problems" in the command palette) opens the list: at the top each area's state ("Circuit: OK", "PCB: 2 warnings", "Project: not checked"; a click goes to that area), below it each area's errors and warnings; items that are only info fold under a "▸ N info" line. A row goes to its place (the part selected, the DRC marker or the code line shown; Project and Assembly rows open the check's window with its fixes), and an out-of-date area is checked again with **Check**. A row with a fix has a wrench button on its right (its tooltip says what it does): **Annotate** for unnumbered or duplicate designators, an NC mark on an unconnected pin, deleting a stray NC mark, removing the NC mark from a wired pin, deleting a dangling wire segment, deleting a label that touches nothing, finishing a labelled net with one pin (when the same name is written another way — "MOTOR_EN" / "Motor-EN" — the label takes that net's name; when there is exactly one free pin of that name, such as "SDA" or "A4/SDA", the label goes on its tip), **Redraw the net** on the PCB for a missing connection, a track too near something or a loose track end (that net's tracks are taken up, the autorouter draws it alone among the other nets and the DRC runs again), **Mark as an exception** for the other ERC and DRC markers; on Project and Assembly rows the PCB page, updating the assembly, installing the toolchain or the Library page. Fixes in the circuit undo in one step; after a fix the list is checked again and an "info" fold you opened stays open.
- **Project explorer:** the sidebar button at the far left of the title bar, **Ctrl+B** or **View → Project explorer** closes and opens it; the choice is kept. With no project open the explorer offers **New project**, **Open project…** and **Open document…**; an empty project shows rows that add its first document.
- **Folding the bottom pane:** ⌄ at the right of the bottom pane folds it to a thin strip of its tabs; a click on a tab or ⌃ opens it again. The World page starts with its bottom pane folded; it opens by itself when something such as serial output arrives.
- **Sliders:** the value box beside every slider takes a typed value (Enter applies, ↑/↓ steps, Shift a large step).
- **Right-click and copying in the sub-editors:** in the ladder, FBD, measurement graph, HMI designer, footprint and dimensioned sketch editors a right-click opens what can be done with what is selected; **Ctrl+X / C / V**, **Ctrl+D**, **Ctrl+A** and **Delete** work as on the pages. Except in the ladder, select several with **Ctrl** or by drawing a frame from an empty place. What is copied can be pasted into another window of the same kind and into another project.
- **Undo in the sub-editors:** the dimensioned sketch, the footprint editor, the part creator and the ladder editor take back every change: **Ctrl+Z** undoes, **Ctrl+Y** (or Ctrl+Shift+Z) redoes, and the two arrows in the window's corner do the same. Small changes one after the other (a drag, what is typed into a box) are one step. Closing the window with changes not saved (not applied, in the sketch) asks first. The code editor opens a binary file or one not in UTF-8 read-only and never writes over it; the status line says why.
- **Number boxes:** every number box follows the same rule. Type a number, arithmetic ("20*2", "sqrt(2)*10") or, in electrical and other SI units, a value with a prefix ("4k7", "100n", "2.2M", "500m", "4R7", "R47" and "1MEG" in a resistance, "3V3" in a voltage); the unit may follow it ("10 kΩ", "12 V", "45°"). The decimal separator may be a point or a comma ("2.5" = "2,5"); there is no thousands separator, so "1.234,5" is refused rather than guessed. Function arguments are split by ";" or ", " ("max(2; 5)"). While you type, the note under the box shows how the value reads ("= 4.7 kΩ"). A value that does not read ("abc"), an infinite or undefined one ("∞", "NaN"), an absurdly large one ("1e308"), one outside the box's range, or a fraction where a whole number is asked is not taken: the box goes back to its value and the note under it says why ("At most 50 m.") for a few seconds. A value outside the range is never quietly pulled to the limit. An unreadable part value left in an older project (a resistance of "abc", say) shows in **Problems** as a warning.
- **Full screen (F11):** leave with **Esc** or **F11**.
- **Interface scale:** **View → Interface scale**. The default is **Automatic (proportional to the screen)**: the interface scales with the window; at 1920 × 1080 it is 100 %, on a smaller screen or at a large Windows display scale (150 %, 200 %) icons, text and panels shrink by the same ratio, on a large screen they grow (85–150 %). Nothing scrolls, spills over or wraps into a second column; the proportions stay the same on every screen. It does not go below 85 %, so text stays readable: in a small window that does not fit at that size, every page's left side panels fold to the strip of their names, and open again when the window grows (this folding is not written to the saved layout). A fixed scale (75–150 %) can be chosen for presenting or by preference.
- **How a circuit starts:** with Settings › Simulation and physics › **Start the circuit at rest** on, a run starts with its capacitors empty and its inductors without current, its supplies switching on at t = 0 (an RC charging, the inrush shows); off (the default), the circuit starts settled at its DC operating point.
- **Compute device:** Settings › Simulation and physics › **Compute device** picks where an analysis's 3D airflow and its camera rays are worked out: **Automatic** uses the graphics card when there is one and the processor otherwise; **CPU** and **GPU** pick one. The render's credits name the device used.
- **Right-click menus:** are in one order on every page: first what is particular to the thing clicked, then cut, copy, paste, duplicate, rename, delete (with their shortcuts). Typing a letter into a long menu searches it. A menu's last row, **Edit the menu…**, pins items to the top or hides them: a pinned item stands first in every menu it is in, a hidden one goes under **Hidden** at the menu's end (and is still found by typing). These choices are kept with a saved workspace.

## Files

| Extension | What it stores |
| --- | --- |
| `.rwproj` | A circuit / board project: schematic, PCB, assembly, the boards' code |
| `.rwworld` | A world: objects, cables, joints and the boards inside it |
| `.rwmodel` | A 3D model you made on the Part page |
| `.rwsim` | A simulation recording (measurements, events, serial output) |
| `.rwpart`, `.rwlib` | Your own part / part library |

- **Save:** Ctrl+S. **Save as:** Ctrl+Shift+S. **Open:** Ctrl+O.
- The app backs up unsaved work at intervals to `Documents\RobotWin\Yedekler`. Open backups from the **Automatic backups** list on the home page.
- The installer registers these file types with Windows; double-clicking a file opens RobotWin Studio.

## Library

The **Library** (Ctrl+Shift+L) page shows every part with its schematic symbol, PCB footprint and 3D preview.

- **New part from this**: creates a new part (`.rwpart`) with your own values using an existing part's simulation model.
- **Change 3D model…**: replaces a part's 3D look with your own STL / OBJ / PLY / WRL or STEP / IGES file. **Revert to the generated model** restores it.
- **Import…**: `.rwpart` / `.rwlib` files and KiCad symbol (`.kicad_sym`) and footprint (`.kicad_mod`, `.pretty` folder) files.
- **Export my library**: share your parts in one `.rwlib` file.
- A saved project or world carries your own parts it uses, those of its alternatives, modules and boards too: it opens the same on a computer without your library.

## Settings

The **Settings** (Ctrl+,) page is split into categories. Pick one in the list on the left, or type a word into the **Search settings** box at the top; the search looks through every category. The page opens on **Commonly used**: the language, units, theme, interface, automatic backup and simulation together. **Modified** shows only the cards with a setting that differs from its default (changed shortcuts included); when something behaves differently than expected, look there first.

| Category | What it holds |
| --- | --- |
| General | Language, home page at startup, the first-robot guide, project folder, recent files, length unit (mm, cm, inch, mil: length boxes show this unit and read a value typed with any unit, such as "1 in", "25.4 mm", "2 cm") |
| Appearance and theme | Theme gallery (9 dark, 7 light themes and a custom one), accent colour, interface scale, performance overlay, effects and sound, 3D quality, 3D renderer (our own GPU renderer or WPF) |
| Saving and backup | Autosave interval, keeping the previous version on save, crash recovery, backup folder, copies kept per document, the folder's size limit |
| Keyboard shortcuts | Change the window's and every page's shortcuts, clash warnings, reset one or all |
| Simulation and physics | Part damage, pause on failure, ambient temperature, time step, starting speed, running the simulation on its own thread |
| World and editing | Gravity of new worlds, world editor grid |
| Compilers | `arduino-cli` path, `vcvars64.bat` path |
| Updates, Plugins | Version checks; plug-in folders and scripts |
| Advanced | Export settings to a file and import them, error log, file types |

**Language:**

- The app starts in English. Choose English or Türkçe in **General → Language**. The language applies everywhere once the app starts again; the card has a **Restart now** button.
- The language changes:
  - every text of the windows, canvases and instruments;
  - number and date formats (1.5 mm in English, 1,5 mm in Turkish);
  - the guide on the Help page and the News;
  - the part catalogue's names and descriptions;
  - the examples' names and their code's comments.
- Searches (parts, settings, the command palette) work in both languages: "resistor" and "direnç" both find it.
- **To make a language pack of your own:**
  1. Copy `Lang/en.json` and name it like `de.json`. Its keys are the interface's source texts (Turkish) and its values their English: translate the values into your language. In patterns with `{…}`, numbers and names go into `{0}`, `{1}` in order.
  2. Set `"language"` at the top of the file to the language's name, and `"culture"` to its number and date format (for example `"de-DE"`).
  3. Put the new file in the folder the **Language packs folder** button opens (`%APPDATA%\RobotWin\lang`). The file name is the language's id.
  4. The pack shows in the list as "(your own pack)". Texts you have not translated show in English, not Turkish, so a pack can grow a piece at a time.

**Themes:** the gallery in **Appearance and theme** shows each theme as a small picture of the window. The theme you click is applied at once.

![The theme gallery: dark, light and custom themes; accent colours](../../images/en/settings-themes.png)

- **Dark:** Graphite (the default), Black (OLED), Midnight blue, Deep ocean, Forest, Plum, Dusty rose night, Espresso, High contrast.
- **Light:** Light, Paper, Pink, Peach, Lavender, Mint, Sky. On a light theme, the schematic is drawn in dark ink as if printed on paper, the PCB shows a pale board with dark silkscreen (copper keeps its colours), the code editor turns light too, and the syntax colours switch to tones that read on a light background.
- **Custom:**
  - **Ton (hue):** 0 red, 120 green, 200 blue, 330 pink.
  - **Doygunluk (tint):** how coloured the backgrounds are.
  - The **Light background** switch.
  - The window changes colour while you drag; the setting is saved when you let go.
- **Accent colour:**
  - Ten colours for selected items, focus and links; the one marked **T** is the theme's own colour.
  - On light themes the accent turns darker for contrast.
  - 3D views and instrument screens keep their own lighting.

**How backups work:**

- Unsaved tabs are copied into the backup folder at the interval you choose; your own file is not changed.
- When you save over a file, its old version is kept as `name-önceki-date`.
- Each document's newest copies are kept and the folder stays under its size limit; the oldest go first.
- If the app closes unexpectedly, the home page shows that run's backups at the next start.

**Changing a shortcut:** in **Keyboard shortcuts**, click the button and press the new keys. The keys of the Circuit, PCB, World, Code and Part pages are there too; they can be single letters. **Esc** cancels, **Backspace** removes the keys. A key that another command uses is marked with an orange note. A single letter cannot be a window shortcut, because it would fire while you type; press it with **Ctrl**, **Alt** or **Shift**. **F1–F12** work on their own.

---

[Contents](README.md) · [Next: 2. Circuit →](02-circuit.md)
