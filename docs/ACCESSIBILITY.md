# Accessibility

RobotWin Studio is a dense engineering tool (schematic, PCB, 3D world, plots). This page states
plainly what works today, what does not yet, and how to tell us when something blocks you.

## What works today

### Text and contrast

The dark theme's text colours meet WCAG 2.1 AA (4.5:1) on every surface they are used on:

| Text | Colour | On canvas `#0E0E10` | On panels `#161618` | On raised `#1C1C1F` |
| --- | --- | --- | --- | --- |
| Primary | `#EDEDEF` | 16.5:1 | 15.5:1 | 14.5:1 |
| Secondary | `#B4B4BC` | 9.4:1 | 8.8:1 | 8.3:1 |
| Muted (captions, hints) | `#94949D` | 6.4:1 | 6.0:1 | 5.7:1 |
| Disabled | `#5C5C63` | 2.9:1 | 2.7:1 | 2.6:1 |

Disabled controls are intentionally dimmer (WCAG exempts inactive components). No UI text is
smaller than 11.5 px (the type scale's caption; at the system's own scale it grows with it), and labels in Properties wrap instead of being cut off.

### Keyboard

- Every menu command is reachable from the keyboard. **Ctrl+K** opens the command palette, which
  searches all commands, pages and templates. *Yardım → Klavye kısayolları* lists every shortcut.
- Common shortcuts: Ctrl+N / O / S (file), Ctrl+Z / Y (undo / redo), Ctrl+C / X / V / D (clipboard,
  duplicate), Ctrl+F (find), F5 / Shift+F5 (start / stop the circuit simulation), F7 (compile the
  code), Esc (leave full screen or the current tool).
- Schematic: W draws a wire, L places a label, R rotates, X mirrors, Del deletes.
- PCB routing: click a ratsnest line to start, **F** finishes to the nearest pad of the net,
  **V** places a via.

### Not relying on colour alone

- Simulation problems (burned parts, overloaded cables, a lid that will not close) are written out
  as text in the inspector, the event log and the status bar, not only shown as colours.
- Cable diagnostics list measured values (current, voltage drop, length) next to the colour coding.
- The PCB editor has a *Yüksek kontrast* option that dims every layer except the active one.

### Tooltips

Most toolbar buttons, switches and inspector fields carry a tooltip that explains them.

## Known gaps

These are real limitations today. They are listed so you can plan around them.

- **Screen readers.** Standard controls such as menus, buttons, text boxes and lists expose their
  text to Narrator and NVDA through WPF, and the icon-only tool buttons carry their names. The drawing
  surfaces do not: the schematic, the PCB, the 3D world and the plots are custom-drawn, so they are
  invisible to screen readers.
- **Windows High Contrast** is not followed by itself: choose the app's own **High contrast** theme
  (Settings → Appearance and theme) instead.
- **Colour maps.** Stress and speed colouring in the render window use a blue→red scale, which is
  hard to read for some kinds of colour blindness and is not perceptually uniform. The numbers are in
  the colour bar (linear or logarithmic, with a threshold that greys out what is under it), the plots,
  the inspector and the render's pins, which show the exact value at the point clicked. The world's
  thermal camera uses the monotonic "iron" palette and shows the exact temperature under the mouse.
- **Motion.** Renders and replays animate continuously. There is no "reduce motion" setting yet,
  but playback can always be paused.
- **Picked with the mouse only.** Tab does not reach the theme and accent swatches, the folding panel
  headings or the template cards on the start page. Ctrl+K finds the templates.
- **Faint box outlines.** In every theme but High contrast, a text box's outline and the selected row of
  a list are hard to tell from the panel.
- **Mouse-heavy editing.** Placing and wiring parts, routing tracks and orbiting the 3D view need
  a mouse or touchpad. Keyboard alternatives exist for many commands, but not for every drag operation.

## Also today

- **Themes.** Seventeen colour themes: dark ones (graphite, OLED black, night blue, ocean, forest,
  plum, rose night, espresso, high contrast), light ones (white, paper, pink, peach, lavender, mint,
  sky) and a custom one. Every page's text is checked against its background in every theme (small text at
  least 4.5:1, large text 3:1) before a release.
- **Language.** The interface opens in English; Turkish is built in, and further languages can be
  added as language packs (a translation file in the user's language folder).
- **Errors in words.** A number that cannot be taken is refused with the reason under its box, a
  failure in a run is written in the event list (a dot, bold text, its area) and in Problems, not
  only shown as a colour.

## Planned

- UI Automation names and descriptions for the canvases and the inspector.
- Following the Windows High Contrast setting by itself.
- A colour-blind-safe sequential colour map (viridis-type) as the default.
- A "reduce motion" option for replays and the 3D view.

## Reporting a problem

If something in RobotWin Studio is hard or impossible for you to use, please
[open an issue](https://github.com/Kinin-Code-Offical/robotwin-studio/issues). Tell us what you were
trying to do, what got in the way, and which assistive technology you use (screen reader,
magnifier, keyboard only, high-contrast theme …). Accessibility reports are treated as bugs, not
feature requests.
