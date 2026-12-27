# 12. Validation: how far from theory?

Every solver in RobotWin Studio is checked against problems with a known answer: analytic solutions, published benchmark problems and datasheet values. Each row below is an automated test. The tests run on every build (CI), and a build fails when a deviation exceeds its **tolerance**.

- **Theory / reference:** the analytic formula, the published benchmark value or the manufacturer's data.
- **Simulation:** what the test measured on its last run.
- **Absolute error:** the simulation minus the reference, in the measure's own unit (— when the reference is a range or given in words).
- **Relative error:** the same difference over the reference (or the test's own measure).
- **Tolerance:** the largest error the test accepts.
- **Test, source, initial conditions and range of validity:** at the end of each section. The numbers in a row (mass, angle, Reynolds number, circuit values) are the test's initial conditions.
- **Version:** the tables come from the test suite of the main branch after RobotWin Studio 1.7.0 (28 November 2026); when a number changes, the test has changed too. The first rows of the mechanics table, the mass-ratio table and the size table are the tests' own output: the test writes its number, and CI fails on any row where the page says something else (`tools/scripts/validation_tables.py`).

To run the tests yourself: `dotnet test RobotWinStudio.sln`. Each test prints what it measured. In the app this chapter opens from the command palette (**Validation report**) and from the reliability section of a part's static analysis.

## Where each feature stands

Every feature stands in one of three states. **Validated:** compared with problems whose answer is known (an analytical solution, a published benchmark, a datasheet) within an acceptance limit checked in CI; these are the sections below. **Tested:** its function is covered by automated tests, not compared number by number with a reference. **Experimental:** it works but has not been compared with the real thing or a measurement; in the app a yellow **experimental** tag stands beside it and its tooltip says what is missing.

| Feature | State | Evidence |
| --- | --- | --- |
| Rigid bodies, joints, welds, flexible bodies, cable stretch and breaking | Validated | Section 1 |
| Stress analysis (FEM) | Validated | Section 2 |
| Heat | Validated | Section 3 |
| Aerodynamics and flight | Validated | Section 4 |
| Flow (CFD) | Validated | Section 5 |
| Liquids | Validated | Section 6 |
| Gas, rockets, hydraulics | Validated | Section 7 |
| Circuits, electromechanical parts, sensors | Validated | Section 8 |
| AVR (Arduino Uno, Nano) emulation | Validated | `ArduinoCompatTests` (cycle-counted, the real compiler's output) |
| ESP32 hardware-compatible mode | Tested | `Esp32EmulatedBoardTests`, `Esp32SocPeripheralTests` |
| PLC (Structured Text, ladder), HMI | Tested | `StructuredTextTests`, `LadderTests`, `PlcWorldTests`, `HmiCheckTests` |
| Modbus, OPC UA | Tested | `ModbusTests`, `OpcUaTests` |
| FMU co-simulation | Tested | `FmuTests` |
| The timing of the ESP32, Pico and STM32 fast simulation | Experimental | the code runs natively; no instruction-level timing |
| Radio propagation and RSSI | Experimental | `Esp32RadioTests` test the protocol; the propagation is not compared with a measurement |
| ROS 2 bridge | Tested | `RosBridgeTests` for the protocol; `RealRosTests` with a real ROS 2 Jazzy (rosbridge, MoveIt, Nav2), on CI |

## 1. Mechanics (rigid bodies, joints, welds)

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:mech.hinge-pendulum-->Hinged physical pendulum period | 0.89769 s | 0.89767 s | −0.00003 s | −0.003 % | ±0.5 % |
| <!--v:mech.pendulum-template-->Pendulum template period (30°, large-amplitude corrected) | 1.1091 s | 1.1081 s | −0.0010 s | −0.09 % | ±1 % |
| <!--v:mech.pendulum-energy-->Pendulum energy conservation | 0 | ≈0 % | ≈0 % | ≈0 % | ±3 % |
| <!--v:mom.free-collision-->Two free bodies colliding (1 and 3 kg, no gravity): change of their total momentum | 0.000000 % | 0.000000 % | 0 % | — | ±10⁻⁹ N·s |
| <!--v:mom.falling-box-->Steel box falling onto the floor, 1.5 s: momentum no source booked, against all booked | 0.000000 % | 0.000000 % | 0 % | — | ±10⁻⁴ % |
| <!--v:mom.blow-break-->Steel ball at 15 m/s into a free glass strip that breaks 47 times: heat booked by the contacts, against what the motion lost | 0.7155 J | 0.7155 J | 0 J | ≈0 % | ±10⁻⁸ of the ball's energy, each step |
| <!--v:mom.blow-bend-->0.5 kg falling 0.62 m on a clamped PLA bar that bends and breaks: energy booked, against what the motion and the height lost | 5.491 J | 5.491 J | 0 J | ≈0 % | ±0.3 % of the fall's |
| <!--v:mech.bounce-->Bounce height e²·h | 0.4232 m | 0.4228 m | −0.0004 m | −0.10 % | ±5 % |
| <!--v:mech.car-torque-->Car acceleration under constant torque | 0.9714 m/s² | 0.9714 m/s² | 0 m/s² | ≈0 % | ±5 % |
| <!--v:mech.slope-slide-->Sliding acceleration on a slope | 2.356 m/s² | 2.356 m/s² | 0 m/s² | ≈0 % | ±5 % |
| <!--v:mech.p-sag-->Droop of a P-controlled arm | 1.405° | 1.405° | 0° | ≈0 % | ±1 % |
| <!--v:mech.mode-spring-->Natural frequency of a 0.5 kg mass on a 200 N/m spring (√(k/m)/2π) | 3.1831 Hz | 3.1831 Hz | 0 Hz | ≈0 % | ±0.01 % |
| <!--v:mech.mode-pendulum2-->Fast mode of a double pendulum, two 1 kg point masses on 1 m rods (√((g/l)(2 + √2))/2π) | 0.9211 Hz | 0.9211 Hz | 0 Hz | ≈0 % | ±0.1 % |
| <!--v:asm.interference-->Two 20 mm cubes 5 mm into each other, 3 and 2 mm across: the volume their meshes share (5 × 17 × 18 mm) | 1530.0 mm³ | 1530.0 mm³ | 0 mm³ | ≈0 % | ±0.5 % |
| <!--v:mech.backlash-->An SG90 with 4° of gear play commanded back: its horn's delay (the play over the gear's free speed), at 0.1 ms | 4.14 ms | 4.20 ms | +0.06 ms | +1.4 % | ±0.2 ms |
| <!--v:mech.weld-weight-->Weight carried by a weld (0.5 kg) | 4.905 N | 4.905 N | 0 N | ≈0 % | ±2 % |
| <!--v:mech.weld-moment-->Bending moment in a weld | 0.1962 N·m | 0.1962 N·m | 0 N·m | ≈0 % | ±5 % |
| <!--v:mech.weld-group-->Freely spinning welded group, angular momentum | conserved | ≈0 % | — | ≈0 % | ±1.5 % |
| <!--v:mech.wire-momentum-->Momentum between a wire and a block (action–reaction) | 0 | 2.2·10⁻⁵ kg·m/s | +2.2·10⁻⁵ kg·m/s | ≈2.6 % of the exchange | 5·10⁻⁵ |
| <!--v:mech.headon-momentum-->Head-on collision, total momentum (steel, 1 kg and 3 kg) | conserved | off by 4·10⁻¹⁶ kg·m/s | — | ≈0 | 4·10⁻⁹ |
| <!--v:mech.headon-restitution-->Separation / approach speed (Newton's law of restitution, e = 0.92) | 0.9200 | 0.9200 | 0 | ≈0 % | ±0.02 |
| <!--v:mech.restitution-->A 20 mm ball dropped from 0.5 m: its rebound speed over its impact speed. Steel on a steel block (hardened steel 0.9–0.95; a table-tennis ball on the ITTF's steel block 0.89–0.92), rubber on wood and on concrete (a solid rubber ball 0.70–0.85), steel on a concrete floor (a ball bearing: 0.60 measured), steel on wood | 0.9–0.95; 0.70–0.85; 0.70–0.85; 0.60; 0.45–0.62 | 0.920; 0.775; 0.791; 0.624; 0.535 | — | — | the ranges; the pair's e −0.02 / +0.01 |
| <!--v:mech.headon-energy-->Energy lost in the collision, (1 − e²)·½μv² | 0.5184 J | 0.5184 J | 0 J | ≈0 % | ±2 % |
| <!--v:mech.strip-stands-->0.26 kg steel ball at 2 m/s on a 3 mm aluminium strip over two stands: the speed it is thrown back at, against the strip's own modes | 1.692 m/s | 1.728 m/s | +0.036 m/s | +2.1 % | ±0.1 m/s |
| <!--v:mech.strip-spring-->The same on the tip of the strip clamped at one end, against a separate finite-element beam | 1.803 m/s | 1.807 m/s | +0.004 m/s | +0.2 % | ±0.1 m/s |
| <!--v:mech.strip-free-->The same on a strip free in space: the speed the ball goes on at | 1.077 m/s | 1.080 m/s | +0.003 m/s | +0.3 % | ±0.1 m/s |
| <!--v:mech.hertz-->A 20 mm ball dropped 0.5 m on a steel block, its blow as Hertz's contact gives it ((4/3)·E*·√R·δ^(3/2), 2.87·(m²/(R·E*²·v))^⅕): steel / rubber | 6738 N for 56.2 µs / 42 N for 1255.2 µs | 6744 N for 56.2 µs / 42 N for 1255.1 µs | +6 N; 0 | +0.1 %; 0 % | ±5 % |
| <!--v:mech.material-damping-->A 300 × 25 × 2 mm flexible cantilever ringing down (18 Hz, 1 ms step): its damping ratio over the model's own (0.0095–0.010) against its material's η/2, PLA / steel | 0.0150 / 0.0003 | 0.0148 / 0.0003 | 0 / 0 | −2 % / — | ±40 % ± 0.001 |
| <!--v:mech.contact-heat-->Friction and impacts heat the surfaces: a 1 kg steel box sliding to a stop on concrete from 3 m/s / a steel ball's bounce on concrete (½mv²(1 − e²), e 0.624) / a box at rest for 2 s / a 0.2 kg aluminium block from 5 m/s on concrete, its mean warming (its effusivity share 92.3 % of the heat) | 4.5000 J; 98.885 mJ; 0; 12.79 mK | 4.5000 J; 98.922 mJ; 6·10⁻¹⁴ J; 12.74 mK | — | 0 %; +0.04 %; —; −0.4 % | ±2 %; ±3 %; < 10⁻⁶ J; −5 / +2 % |
| <!--v:mech.stack-heat-->A stack of 1 / 2 / 10 boxes (1 kg, 5 cm) dropped 25 mm together, settling for 1 s: the contacts' heat / the energy the stack lost | 1 | 0.999 / 1.000 / 1.001 | — | −0.06 / +0.05 / +0.08 % (the integrator's free flight in its bounces) | 2 / 1.5 / 0.5 % |
| <!--v:mech.ramp-heat-->A 1 kg steel block sliding 0.82 m down a 30° steel ramp (μk 0.57 against tan 30° = 0.577), 1.000 → 1.050 m/s: the potential energy it lost less its gain in speed / the heat | equal | 3.9709 / 3.9708 J | −0.0001 J | ≈0 % | ±2 % |
| <!--v:mech.off-centre-->Off-centre hit: momentum and angular momentum | conserved | 6·10⁻¹⁶ (‖L‖ 0.225) | — | ≈0 | 1 % |
| <!--v:mech.flat-drop-->A 10 cm box dropped flat from 1 m, bouncing and settling for 1.5 s (at 0°, 45°, on another face): the largest sideways speed / spin / how far it rests from where it fell (the contact patch one system) | 0 / 0 / 0 | 7.8·10⁻¹⁴ m/s / 2.0·10⁻¹³ rad/s / 1.4·10⁻¹⁴ m (point by point: 0.26 m/s / 0.83 rad/s / 102 mm) | — | — | 10⁻⁹ |
| <!--v:mech.face-spin-->A steel block spinning at 10 rad/s on wood (μ 0.4975), 60 × 60 / 100 × 20 mm / a 60 mm disc: how far it turns before it stops (an even pressure over the face, ω²·I / (2·μ·N·r̄)) | 15.34 / 19.53 / 13.21° | 15.34 / 19.53 / 13.21° | — | — | ±3 % |
| <!--v:mech.dzhanibekov-l-->Free box about its middle axis (Dzhanibekov): it flips, ‖L‖ over 6 s | conserved | 0 %, direction 0.00° | — | ≈0 % | ±2 %, 1° |
| <!--v:mech.major-axis-->A free box spinning about its major axis, 120 s: ‖L‖ / energy | conserved | 0 % / 0 % | — | — | ±0.5 % / ±1 % |
| <!--v:mech.gyro-nutation-->A 1 kg frame tumbling at 3.2 rad/s with a 0.3 kg disc spinning at 2000 rad/s on its hinge, in free space, 1 s at 0.5 / 0.1 ms substeps: the nutation's frequency, h/√(I₁I₂) | 64.26 Hz | 64.0 / 64.5 Hz | −0.26 / +0.24 Hz | −0.4 % / +0.4 % | ±2 % |
| <!--v:mech.gyro-across-->The same: how fast the frame turns across the disc's axis (I₁ω₁² + I₂ω₂² kept) | 2.266 … 3.343 rad/s | 2.267 … 3.343 / 2.267 … 3.343 rad/s | — | at most 0 % | −3 … +1 % |
| <!--v:mech.gyro-kept-->The same: ‖L‖ / energy / the disc's own spin | conserved | moved 0.00 / 0.00 %; 0 / 0 %; 2000.5000 rad/s | — | — | 0.5 % / 0.001 % / 0.01 rad/s |
| <!--v:mech.gyro-precession-->The same disc on a frame at rest under a steady 0.05 N·m across its axis, 1 s: how far its axis turns (precession at τ/h) | 46.263 mrad | 46.230 mrad (0.012 mrad aside) | −0.033 mrad | −0.07 % | ±1 % |
| <!--v:mech.gyro-drone-->A 30 g drone rolling at 5 rad/s with four props at ±2500 rad/s, 1 s at 0.5 / 0.1 ms: its roll / energy | 5 rad/s; conserved | 5.0000 rad/s; +0.00017 % | 0 | ≈0 % | ±0.2 %; 0.001 % |
| <!--v:mech.gyro-motor-->A motor spinning a disc up on a free frame (0.1 N·m, 0.5 s, through the speed where the disc is stepped as a gyrostat): the pair's angular momentum / energy against the motor's work | 0; equal | 6·10⁻¹⁶ N·m·s (the disc's 0.050); 2.5906 / 2.5906 J | — | ≈0 % | 0.1 % of the disc's; ±0.5 % |
| <!--v:mech.wheel-precession-->A 0.5 kg wheel at 2000 rad/s on a 0.2 m axle pivoted at its end, 1 s at 0.1 / 0.5 ms: how fast it turns round the pivot (m·g·r/(I·ω)); how far it dips | 0.800 rad/s; ~5 mm (2·τ·I/L²) | 0.812 / 0.812 rad/s; 5.3 / 5.3 mm | +0.011 / +0.012 rad/s | +1.4 % / +1.4 % | ±5 %; < 10 mm |
| <!--v:mech.wheel-burnout-->A rubber wheel on a sliding carriage spun against the floor (burnout) by 1.5 N·m for 0.2 s: the tread's slip heat against the motor's work less what the wheel and carriage hold | 69.916 J | 69.915 J | 0 J | ≈0 % | ±3 % |
| <!--v:mech.chain-rest-->A weight hung from two hinged 10 g links, 2 s: how far the joints open at rest (1:1 / 100:1 / 1000:1 / 17 000:1 / 100 000:1; the joint chain one system) | 0 | at most 0.0000 mm at every ratio | +0.0000 mm | — | 0.01 mm |
| <!--v:mech.chain-swing-->The same 1000:1 weight let go from 60°, 2 s: the hinges' largest opening / the swing's energy change | 0 / 0 | 0.000 mm / −0.13 % (one by one: 26 mm / −88 %) | — | −0.13 % | 0.05 mm / −0.5 … +0.1 % |
| <!--v:mech.parallelogram-->A 10 kg bar on two 10 g cranks (a parallelogram, a closed loop), from 45°, 2 s: the hinges' opening / the bar's tilt / energy | 0 / 0 / 0 | 0.0000 mm / 0.0000° / −0.09 % (one by one: 3.8 mm / −20 %) | — | −0.09 % | 0.05 mm / 0.01° / −1 … +0.1 % |
| <!--v:scale.slide-->1 / 10 / 100 g, a block's slide down a 30° wooden slope / theory | 1 | 1.0000 / 0.9993 / 1.0000 | — | at most −0.07 % | ±2 % |
| <!--v:scale.stop-->1 / 10 / 100 g, a steel block's stopping distance on concrete / theory (from 1.5·√k m/s) | 1 | 0.9985 / 0.9987 / 0.9985 | — | at most −0.15 % | ±2 % |
| <!--v:mech.wet-glass-->A steel block on a glass ramp at 20°: dry, how far it creeps in 0.3 s; wetted, how far it slides in 0.3 s (μk 0.40 × 0.49, v̇ = g·(sin θ − μk·cos θ) − μ·A·v/(h·m), its water sheared over 10 µm); dry again, its speed after 2 s | 0; 68.15 mm; 0 | 0.040 mm; 66.81 mm; 0.000 mm/s | −1.34 mm | −2.0 % (its first 8 ms under the 5 mm/s stick speed, at the wet static friction) | 1 mm; −4 / 0 %; 1 mm/s |
| <!--v:mech.stick-slip-->Stick-slip: a 1 kg wooden block on wood (μs 0.50, μk 0.30) dragged through a 50 N/m spring at 10 mm/s, 25 s: the spring's pull when it breaks loose (μs·m·g); how far the spring's pull falls in a slip (2(μs − μk)·m·g); every cycle alike | 4.905 N; 3.924 N | 4.931 N; 3.982 N, all 2 cycles | +0.026 N; +0.058 N | +0.5 %; +1.5 % | −1 / +2 %; ±3 % |
| <!--v:fric.incline-->A block with the same pair on steeper and steeper slopes: it lets go at tan θ = μs (tan θ) | 0.5000 | 0.4998 | −0.0002 | −0.04 % | ±1 % |
| <!--v:fric.stop-->A world's own pair (μs 0.50, μk 0.30): a 1 kg block from 1 m/s stops over v²/(2·μk·g) | 169.89 mm | 169.64 mm | −0.25 mm | −0.15 % | ±1 % |
| <!--v:fric.stick-slip-->The same on a belt at 10 mm/s against a 200 N/m spring: the spring's pull between μk·m·g − k·√(Δ² + (v_b/ω)²) and μs·m·g | 0.976…4.905 N | 0.963…4.912 N | −0.013 / +0.007 N | +0.1 % | ±2 %; ±0.1 N |
| <!--v:fric.stribeck-->Its contact's friction sliding at v_s (10 mm/s, σv 0.5 s/m): μk + (μs − μk)/e + σv·v | 0.3786 μ | 0.3786 μ | 0 μ | ≈0 % | ±2 % |
| <!--v:scale.stack-->1 / 10 / 100 g, five stacked wooden cubes, 1 s: drift; how far they press into each other | 0 | 0.000 / 0.000 / 0.000 mm; 0.027 / 0.028 / 0.028 mm | — | — | 1 mm; 0.05 mm |
| <!--v:scale.pendulum-->1 / 10 / 100 g, a 30 cm rod pendulum (5°): period; how far its hinge opens | 897.69 / 283.88 / 89.769 ms; 0 | 897.67 / 283.89 / 89.769 ms; 0.0 / 0.0 / 0.0 µm | — | at most 0 % | ±1 %; 6 µm |
| <!--v:scale.ruler-->1 / 10 g, a 300 × 25 × 2 mm steel ruler bending under its own weight: root stress; tip sag | 10.40 / 103.96 MPa; 1.170 / 11.696 mm | 10.37 / 103.64 MPa; 1.164 / 11.627 mm | — | −0.3 %; −0.6 % | ±3 % |
| <!--v:mech.repeat-->The same scene 100 times, 0.16 s (towers toppling in islands, six cables stepped side by side, water poured into a glass): the whole state | all alike | all 100 alike, bit for bit | 0 | — | no difference |
| <!--v:mech.gear-train-->A 100-gear train (20 and 40 teeth in turn, each mesh 98 % efficient), 2 s: last gear's speed / product of the ratios; motor torque / (load·0.5 / 0.98⁹⁹); the last gear's angle parting from the ratio | 1; 1; 0 | 1.0000; 1.0000; 0.00 % of its turn | — | ≈0; ≈0 | ±10⁻⁴; ±1 %; 0.5 % (12 % solved mesh by mesh) |
| <!--v:mech.rotor-swing-->An unbalanced rotor (0.5 kg disc, 10 g at 50 mm off its axis) in a 2 kg frame on a sprung, damped slider (10 Hz, 5 %): the frame's swing at ω/ωn = 0.5 / 1 / 2 | 0.0663 / 1.9920 / 0.2650 mm | 0.0662 / 1.9905 / 0.2645 mm | — | −0.05 / −0.08 / −0.19 % | ±1 % |
| <!--v:mech.rotor-work-->The same rotor, the last second of the steady swing: the motor's work / what the damper takes | 1 | 0.9990 / 0.9992 / 0.9992 | — | — | ±1 % |
| <!--v:mech.rotor-offset-->A disc spinning free on a frictionless hinge, its centre of mass 1 mm off the axis, 1 s at 500 / 2000 rad/s (0.5 ms substep): energy | conserved | 0.0000 / 0.0000 % | — | — | ±0.1 % |
| <!--v:mech.rotor-tilted-->The same disc centred but tilted 1° on its shaft (dynamically unbalanced), 1 s at 500 / 2000 rad/s: energy / spin | conserved | 0.0000 / 0.0000 %; 500.000 / 2000.000 rad/s | — | — | ±0.01 % |
| <!--v:mech.hinged-pair-->A hinged pair tumbling in space, 60 s: momentum / angular momentum / energy | conserved | 8·10⁻¹⁵ / 0.0 % / 0 % | — | — | 10⁻⁶ / ±3 % / ±1 % |
| <!--v:mech.double-pendulum-->A frictionless double pendulum released level, 60 s (chaotic, 1 ms step): energy | conserved | at most +0.17 %, at least −0.17 % (of its swing energy) | — | — | none made; ≤ 2 % lost |
| <!--v:mech.boxes-rest-->Boxes at rest on the floor and on a 15° rubber slope, 120 s: creep / fastest | 0 | 0.0 µm / 0.000 mm/s | 0 | — | ≤ 0.1 mm (floor), 1 mm (slope) |
| <!--v:mech.dzhanibekov-e-->The same box's rotational energy, 6 s | conserved | ≈0 % | — | ≈0 % | ±3 % |
| <!--v:mech.vacuum-energy-->Mechanical energy of a body thrown in vacuum, 2 s | conserved | at most 0.087 % | — | 0.087 % | ±0.2 % |
| <!--v:mech.passivity-->Energy gained in bounces (passivity) | 0 | 0 J | 0 J | ≈0 | 1 % of the start |
| <!--v:mech.terminal-->Terminal velocity of a sphere falling in air | 8.5568 m/s | 8.5567 m/s | 0 m/s | ≈0 % | ±0.5 % |
| <!--v:mech.wind-box-->Wind force on a box | 0.31607 N | 0.31557 N | −0.00050 N | −0.16 % | ±2 % |
| <!--v:mech.invalid-->Worlds with invalid values (a NaN or 1e308 size, mass or place; NaN angles, joint anchor and axis; NaN and 1e308 gravity; zero and negative sizes and masses), 26 cases, 0.3 s: errors / bodies moving as NaN / the sound block beside it falling | 0 / 0 / unaffected | 0 / 0 / the same | — | — | 0 / 0 / on the floor |

### Cable stretch and breaking

Tests: `CableStretchTests`. 22 AWG wire: 0.3255 mm² of copper, E·A 38.1 kN, yield 22.8 N, breaking 71.6 N.

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Acceptance |
| --- | --- | --- | --- | --- | --- |
| <!--v:cable.copper-->The copper's breaking stress (soft 22 AWG 7/30, 17.2 lb at least) | 215 MPa | 220 MPa | +5 MPa | +2.5 % | −3 … +5 % |
| <!--v:cable.elastic-->1.5 kg let down slowly on 30 cm of wire: stretch (curl + W/E·A) | 0.53761 % | 0.53761 % | 0 | — | ±0.003 % |
| <!--v:cable.set-->4 kg on the same wire: permanent stretch (the flow curve inverted) | 5.109 % | 5.109 % | 0 | — | ±1 % |
| <!--v:cable.unload-->3 of the 4 kg lifted off: stretch (the set stays, the elastic part springs back) | 5.6334 % | 5.6334 % | 0 | — | ±0.005 % |
| <!--v:cable.curve-->The wire pulled at 0.1 m/s: its tensile curve from 0.2 to 40 % | the copper's curve | the same | — | <0.01 % | 1 % |
| <!--v:cable.break-->The same wire: the stretch / pull it breaks at | 45.69 % / 71.62 N | 45.70 % / 71.62 N | +0.02 % / 0 N | — | ±0.2 % / ±0.1 % |
| <!--v:cable.weakest-->24 AWG / 36 AWG on a Dupont plug and 24 AWG soldered: what happens, at how many N | unplugs 3.50 / breaks 2.79 / breaks 45.04 | unplugs 3.50 / breaks 2.79 / breaks 45.04 | 0 | — | ±0.1 % |
| <!--v:cable.drop-caught-->2 kg dropped through 5 cm of slack: permanent stretch (energy: m·g·(h + δ) = the work under the curve) | 15.21 % | 15.18 % | −0.03 % | — | ±5 % |
| <!--v:cable.drop-breaks-->2 kg dropped 25 cm | breaks | breaks | — | — | the same |
| <!--v:cable.world-->Soldered 24 AWG, a part dragged away with 100 N (world): it breaks, the circuit opens | 45.0 N, open | 45.0 N, 1·10¹² Ω | — | — | ±5 % |

### Flexible bodies (beam and plate)

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Acceptance |
| --- | --- | --- | --- | --- | --- |
| <!--v:flex.ruler-sag-->300 × 25 × 1 mm steel ruler, tip sag under its own weight (q·L⁴/(8·E·I)) | 4.678 mm | 4.652 mm | −0.026 mm | −0.6 % | ±3 % |
| <!--v:flex.ruler-f1-->The same ruler's first bending frequency (βL = 1.875) | 9.06 Hz | 9.08 Hz | +0.02 Hz | +0.2 % | ±3 % |
| <!--v:flex.ruler-20g-->The ruler's sag with 20 g at its tip | 8.81 mm | 8.76 mm | −0.05 mm | −0.5 % | ±3 % |
| <!--v:flex.ruler-stress-->The ruler's root stress (6·M/(b·h²)) | 20.79 MPa | 20.74 MPa | −0.05 MPa | −0.3 % | ±3 % |
| <!--v:flex.yield-set-->A 400 × 10 × 10 mm S235 flexible cantilever in 20 pieces, loaded at its tip to 1.2 × its first yield and let go: the set it keeps (beam theory, bilinear steel) | 160.1 µm | 171.8 µm | +11.7 µm | +7.3 % | ±15 % |
| <!--v:flex.large-bend-->A 200 × 10 × 1 mm PLA flexible strip in 20 pieces under a dead tip load of 2·EI/a²: its tip's displacement (the elastica) | 104.4 mm | 104.3 mm | −0.1 mm | −0.1 % | ±2 % |
| <!--v:flex.over-edge-->A 200 × 60 × 1 mm aluminium sheet held at one end, leaning on a stand's edge 10 mm further: the most the edge bears once it is let go level, against twice its load at rest by hand, as the chain of its own 10 mm pieces: 2·M/a | 6.0 N | 5.8 N | −0.3 N | −5 % | ±10 % |
| <!--v:flex.simply-supported-->A 400 × 25 × 1 mm steel ruler laid on two knife edges 380 mm apart: its sag between them against q·L²·(5L² − 24a²)/(384·E·I) | 1.250 mm | 1.248 mm | −0.002 mm | −0.2 % | ±5 % |
| <!--v:flex.plate-f1-->200 × 200 × 2 mm steel cantilever plate, mode 1 (Leissa, λ² = 3.492, ν = 0.3) | 42.31 Hz | 42.34 Hz | +0.03 Hz | +0.08 % | ±3 % |
| <!--v:flex.plate-f2-->The same plate, mode 2 (twisting, λ² = 8.525) | 103.29 Hz | 99.73 Hz | −3.56 Hz | −3.4 % | ±5 % |
| <!--v:flex.plate-sag-->The same plate's free-edge middle sag: between the wide plate's q·a⁴/(8D) and the strip's q·a⁴/(8D(1−ν²)) | 0.2116–0.2310 mm | 0.2147 mm | — | in the range | range |
| <!--v:flex.rod-sag-->Ø8 × 400 mm steel rod, tip sag under its own weight (I = πr⁴/4) | 0.3080 mm | 0.3069 mm | −0.0012 mm | −0.4 % | ±3 % |
| <!--v:flex.rod-f1-->The same rod's first bending frequency | 35.30 Hz | 35.37 Hz | +0.07 Hz | +0.2 % | ±3 % |
| <!--v:flex.rod-stress-->The same rod's root stress (M·r/I) | 6.161 MPa | 6.145 MPa | −0.015 MPa | −0.3 % | ±3 % |
| <!--v:flex.tube-sag-->Ø20 × 1 × 600 mm aluminium tube, tip sag (I = π(r⁴out − r⁴in)/4) | 0.1374 mm | 0.1365 mm | −0.0009 mm | −0.69 % | ±3 % |
| <!--v:flex.tube-f1-->The same tube's first bending frequency | 52.85 Hz | 52.86 Hz | +0.01 Hz | ≈0 % | ±3 % |
| <!--v:flex.cool-->A 300 × 25 × 2 mm steel bar, flexible and rigid, cooling 5 s from 120 °C in still air | −1.374 K (rigid) | −1.374 K | 0 K | ≈0 % | ±2 % |
| <!--v:flex.push-->A 0.5 N constant push on a free flexible bar: its travel in 0.2 s (½·F/m·t²), at the root and the tip | 84.93 mm | 84.94 / 84.94 mm | +0.01 mm | +0.01 % | ±3 % |
| <!--v:flex.pla-warm-->A 150 × 20 × 3 mm PLA ruler's sag at 55 °C against 25 °C (E(25)/E(55)) | ×1.453 | ×1.453 | 0 | ≈0 % | ±3 % |
| <!--v:flex.drop-energy-->A 50 g block dropped 28 mm on a clamped steel ruler: its largest mechanical energy | 259.96 mJ (start) | 259.96 mJ | 0 mJ | ≈0 % | +0.1 % |
| <!--v:flex.brazier-sag-->A Ø40 × 0.2 mm aluminium tube at 85 % of Brazier's limit, tip sag (M/EI = κ − 1.5·C·κ³ integrated along it; linear theory 3.562) | 3.911 mm | 3.962 mm | +0.052 mm | +1.3 % | ±3 % |
| <!--v:flex.brazier-ovality-->The same load, flattening ζ at the first section (half a piece, 15 mm, from the clamp) | 0.098 | 0.098 | 0 | −0.3 % | ±5 % |
| <!--v:flex.brazier-collapse-->The same tube's collapse load against Brazier's limit (0.987·E·r·t²/√(1−ν²)) | 1.000 | 1.013 | +0.013 | +1.3 % | ±3 % |
| <!--v:flex.local-buckling-->A Ø66 × 0.1 mm aluminium tube's local buckling load against σcr·I/ro (NASA SP-8007's knockdown) | 1.000 | 1.0010 | +0.0010 | +0.10 % | ±3 % |
| <!--v:flex.plate-warm-->A 200 × 200 × 2 mm aluminium plate clamped along one edge, +99.3 K: its free edge's move along it / across (α·ΔT·L) | 0.4579 / 0.4579 mm | 0.4580 / 0.4580 mm | +0.0001 mm | ≈0 % | ±5 % |
| <!--v:flex.plate-held-->The same plate held at both ends: its stress along them (−E(T)·α·ΔT) and its free edge's move | −151 MPa / 0 | −150.0 MPa / 0.0000 mm | — | ≈0 % | −5 / +3 %, ±5 % of α·ΔT·L |
| <!--v:flex.bar-grows-->A 300 mm aluminium bar clamped at one end, +100 K: its tip's move along it (α·ΔT·L) | 0.6900 mm | 0.6898 mm | −0.0002 mm | −0.03 % | −5 / +3 % |
| <!--v:flex.bar-held-->A 100 × 10 × 10 mm steel bar clamped at both ends, +50 K: its thermal stress (−E(T)·α·ΔT) | −119.97 MPa | −119.84 MPa | +0.13 MPa | +0.11 % | ±1 % |
| <!--v:flex.strip-buckling-->A 300 × 25 × 1 mm steel strip clamped at both ends, +30 K: its buckling stress (π²·E·I/(L/2)²/A) | −7.31 MPa | −7.31 MPa | 0 MPa | ≈0 % | ±0.1 % |
| <!--v:flex.strip-bow-->The same strip at +29.6 K: its middle's bow, a = (2/π)·√(L·ΔL) | 3.422 mm | 3.224 mm | −0.198 mm | −5.8 % | ±10 % |
| <!--v:flex.arc-sag-->A quarter-circle steel strip of 200 mm radius (20 × 1 mm) clamped at its foot, its own weight: tip sag (the unit-load method on the same centreline) | 2.267 mm | 2.314 mm | +0.047 mm | +2.1 % | ±5 % |
| <!--v:flex.arc-forward-->The same strip's tip leaning forward | 2.910 mm | 2.933 mm | +0.022 mm | +0.8 % | ±5 % |
| <!--v:flex.panel-->A quarter-cylinder panel 200 mm wide, the same load: its free edge's move (a wide plate's D·b; the strip's E·I 3.843 mm) | 3.520 mm | 3.527 mm | +0.007 mm | +0.2 % | −10 % of D·b … +10 % of E·I |
| <!--v:flex.wood-across-->A 200 × 10 × 3 mm pine lath held at one end, its grain across it, under its own weight: its tip's sag (q·L⁴/(8·E⊥·I)) | 1.863 mm | 1.854 mm | −0.009 mm | −0.5 % | −6 / +3 % |
| <!--v:flex.layers-snap-->A flexible PLA strip held at one end, its layers square to its length, its weight raised: the weight it snaps between them at (at the moment Z·b·h²/6) | 3.667 N | 3.736 N | +0.070 N | +1.9 % | ±4 % |
| <!--v:flex.bimetal-->A 100 × 10 × 1 mm bimetal strip (half Invar, half brass) clamped at one end, +49.7 K: its tip's curl (Timoshenko) | 6.930 mm | 6.933 mm | +0.003 mm | +0.05 % | ±3 % |
| <!--v:flex.hinge-hardening-->A 100 × 10 × 3 mm steel bar under 1.15 times the weight that brings its first section to its plastic moment: the moment its weight puts on its hinge against Mp + (H/E)·k·θp (Mp 5.288 N·m) | 5.645 N·m | 5.692 N·m | +0.047 N·m | +0.8 % | ±25 % of (H/E)·k·θp |
| <!--v:flex.plate-hinge-->A 200 × 200 × 3 mm steel plate clamped along one edge under 1.05 times its first hinge's weight: the moment a unit width its weight puts on its first row against mp + (H/E)·(D/ℓ)·θp (mp = σy·h²/4 = 528.75 N·m/m) | 536.6 N·m/m | 533.6 N·m/m | −3.0 N·m/m | −0.6 % | ±3 % |
| <!--v:flex.plate-set-->The same plate unloaded: its free edge's set against the turns its hinges kept | 40.20 mm | 39.97 mm | −0.23 mm | −0.6 % | ±10 % |
| <!--v:cloth.peirce-->A cotton strip (150 g/m², bending rigidity 10⁻⁴ N·m) held flat and overhanging twice its bending length: its bending length from the chord's angle by Peirce's c = l·[cos(θ/2)/(8·tan θ)]^⅓ against (B/w)^⅓ | 40.81 mm | 40.60 mm | −0.21 mm | −0.5 % | ±5 % |
| <!--v:cloth.stretch-->A 200 × 50 mm cotton strip (5 kN/m) carrying a 0.5 kg block: its stretch against F·L/(Y·W) | 3.930 mm | 3.926 mm | −0.004 mm | −0.1 % | ±5 % |
| <!--v:cloth.paper-fall-->A 200 × 150 mm sheet of paper (80 g/m²) let go flat: its falling speed against √(2·m·g/(ρ·C_n·A)), C_n 1.17 | 1.046 m/s | 1.046 m/s | 0 m/s | ≈0 % | ±10 % |
| <!--v:shell.dome-point-->A steel spherical shell (R 0.5 m, t 1 mm, 160 mm square, held at its rim) pressed at its apex by 2 N: its sinking against Reissner's P·R·√(3(1 − ν²))/(4·E·t²) | 2.07 µm | 2.20 µm | +0.13 µm | +6.3 % | ±15 % |
| <!--v:hinge.sag-->An 80 × 20 × 2 mm PP strip with a 0.4 × 1.5 mm living hinge across its middle, one half held: the band's bend under the other half's weight (M/k, k = E·w·t³/(12·L)) | 2.713 mrad | 2.718 mrad | +0.005 mrad | +0.2 % | ±2 % |
| <!--v:hinge.plastic-->The same band folded to 90°: the moment it carries (the elastic-plastic section's σy·w·t²/4·(1 − (κy/κ)²/3)) | 26.302 mN·m | 26.293 mN·m | −0.010 mN·m | −0.04 % | ±1 % |
| <!--v:hinge.set-->The same band let go slowly: where it rests (θ − M/k) | 75.58° | 75.56° | −0.01° | — | ±0.5° |
| <!--v:hinge.tear-->A PLA band the same size: the angle it tears at (its outer layer at the elongation at break: 2·L·ε/t) | 25.78° | 25.85° | +0.07° | — | 0 … +0.5° |
| <!--v:hinge.fatigue-->An ABS band the same size folded to 60° and back: the folds it cracks after (strain–life at its deepest fold) | 4.28 | 4.5 | +0.22 | — | ±0.75 |
| <!--v:region.band-->A box with its lid open flat as one model (a band 40 mm wide, 1.5 mm across, 0.4 mm thick; its faces a region): the thickness × length × width measured from the band's faces | 0.4 × 1.5 × 40 mm | 0.39999932 × 1.50000118 × 39.99999911 mm (a world keeps its model in float32) | 1.2 nm | — | 10 nm |
| <!--v:region.share-->The same model: the lid's share of the mass (the closed pieces' volumes, 1 600 / 17 600 mm³) | 1/11 = 0.09091 | 0.09091 | 0 | — | ±0.1 % |
| <!--v:region.sag-->The same model, the box held, a polypropylene band: the band's bend under the lid's weight (M/k) | 8.981 mrad | 8.976 mrad | −0.005 mrad | −0.06 % | ±2 % |
| <!--v:region.rigid-->A region that does not split the part (the box's top face) | reported, rigid | reported, one body | — | — | the same |

**Tests:** `FlexBodyTests`, `FlexPlateTests`, `FlexRodTests`, `TubeShellTests`, `FlexThermalTests`, `CurvedFlexTests`, `LivingHingeTests`, `MeshRegionTests`, `SharedPhysicsTests` (a flexible body is one part to the rest of the world: heat, constant push, triggers, stiffness with temperature, energy in contact). The plate with its default 6 cells; the twisting mode approaches Leissa's as the cells shrink (6 → 10 cells: −3.8 % → −1.9 %).

### Time-step convergence

The same motion, run again with the solver's step halved each time, must approach the exact answer, and be close enough at the step the app uses (0.5 ms, `PhysicsScene.MaxSubstep`). Figures from `TimeStepConvergenceTests`:

| Measurement | 4 ms | 2 ms | 1 ms | 0.5 ms (the app) | 0.25 ms |
| --- | --- | --- | --- | --- | --- |
| <!--v:step.projectile-->Thrown body, position error after 1 s | 19.62 mm | 9.81 mm | 4.90 mm | 2.45 mm | 1.23 mm |
| <!--v:step.pendulum-->Hinged pendulum's period, relative error | 3.3·10⁻⁵ | 8.0·10⁻⁶ | 1.8·10⁻⁶ | 3.1·10⁻⁷ | 7.9·10⁻⁸ |
| <!--v:step.box-->Box dropped to rest, height of its centre (theory 30 mm) | 29.936 mm | 29.984 mm | 29.996 mm | 29.999 mm | 29.999 mm |
| <!--v:step.chain-->Swinging chain of five links, largest joint separation in 10 s | 0.00 mm | — | — | 0.000 mm | — |

The thrown body's error halves exactly with each halving: semi-implicit (symplectic) Euler is first order, and the error is what a·T·h/2 gives. The pendulum's period converges at nearly second order; the 1.6·10⁻⁷ at 0.25 ms is the truncation of the analytic formula it is compared with (the θ⁴ term of the large-amplitude correction). A contact acts like a stiff, heavily damped spring: under its weight the box overlaps the ground by at most 64 µm (at the coarsest step, where the spring softens with the step), and neither sinks nor floats. For small fast bodies the solver shortens the step by itself so as not to miss a collision (continuous collision detection); the thrown body is 40 cm across to stay out of that.

### Long rest and stacks

Slow creep and drift only show over time: an impulse solver that loses a little at every step walks a box down a slope it should hold and slowly tilts a stack. Figures from `LongRestTests` (wood on wood, μs 0.50, μk 0.30):

| Measurement | Theory | 0.5 ms (the app) | 2 ms |
| --- | --- | --- | --- |
| <!--v:rest.creep-20-fine--><!--v:rest.creep-20-coarse-->Box on a 20° slope, distance moved in 30 s | 0 | 0.000 mm | 0.000 mm |
| <!--v:rest.creep-25-fine--><!--v:rest.creep-25-coarse-->On 25° (the limit is 26.6°) | 0 | 0.000 mm | 0.000 mm |
| <!--v:rest.slide-theory--><!--v:rest.slide-fine--><!--v:rest.slide-coarse-->Sliding acceleration on 30° | 2.356 m/s² | 2.357 m/s² | 2.361 m/s² |
| <!--v:rest.stack-fine--><!--v:rest.stack-coarse-->Top of a twenty-block stack, 20 s (ten blocks at 2 ms) | 0 | 0.014 mm | 0.001 mm |
| <!--v:rest.heavy-on-light-->A light block under one 100 times heavier, pressed in by | 0 | 0.00 mm | — |
| <!--v:rest.pyramid-->A 120-block pyramid fifteen wide, each row on the gaps of the one under it: its top's drift in 5 s / the most a block sank | 0 / 0 | 0.000 / 0.000 mm | — |
| <!--v:rest.fourbar-swing-->A crank-rocker four-bar (ground 200, crank 50, coupler 200, rocker 150 mm) turned 60 times in a minute: the rocker's swing | 41.810° | 41.810° | — |
| <!--v:rest.fourbar-hinges-->… its hinges' opening: the most in the first / the last 10 s, at the end | 0 | 0.00 / 0.00 / 0.000 mm | — |
| <!--v:rest.gears-minute-->Ten gears (20 and 40 teeth) turned for a minute under a load: the last one's angle off the ratio's, the most in the first / the last 10 s | 0 | 0.0 / 0.0 mrad | — |

Every other block of the stack is 2 mm off centre, so no interface is symmetric. Whether a contact sticks or slides is decided from the motion at the start of the step: the velocity the step's own forces add (gravity along a slope, a push) is what static friction is there to cancel. The limits of taller stacks and coarser steps are in the validity range of the [Mechanics](../physics/02-mechanics.md) chapter.

**Test, source, conditions and validity:** `PhysicsSceneTests`, `ConservationTests`, `TimeStepConvergenceTests`, `LongRestTests` and the weld / cable / wind tests. The references are analytic: a physical pendulum's period (with the large-amplitude series), Newton's law of impact, the conservation of momentum, angular momentum and energy, Euler's equations (the intermediate axis), the terminal speed under quadratic drag. Conditions: gravity 9.81 m/s², the app's step of 0.5 ms (`PhysicsScene.MaxSubstep`); masses, angles, restitution and speeds in the rows. Validity: the range of validity in [Mechanics](../physics/02-mechanics.md).

### Where the models stop being right

Each model was checked over a range, and a run that leaves it says so itself. When a contact stays more than 1 mm in, or a joint stays 1 mm open, for a fifth of a second, a **validity** warning goes into the run's log once: the positions, loads and energy books there are not to be trusted. Headless, the same warning is the `model_limit` event and `model_limits` in `sim.status`. A blow, or parts placed into each other at the start, is pushed out within a few steps; the warning comes only under a load the solver cannot carry. Each model's own range is checked the same way, and said once going past it and once (`model_limit_back`) coming back:

| Model | Its range |
| --- | --- |
| Air (drag, lift, wings) | under Mach 0.3: incompressible |
| Materials with temperature tables | no hotter than their tables reach (6061-T6: 327 °C for its specific heat, 371 °C for its strength; steel 1200 °C) |
| A solid part at one temperature | Biot number h·L/k under 0.1 (while it is more than 1 K off the room) |
| The step | the mechanism's fastest mode over 10 steps |
| Flexible bodies | strain under 5 % |
| Flexible plates held at both ends | sag under their thickness (a plate free on three sides bends as a cylinder, without stretching, however far) |
| Liquids | compressed under 3 % (weakly compressible particles) |
| Liquids through an opening (a pump's hose, a source's face) | at least 4 particles across |
| Two liquids in each other | solved as one (the divergence-free solver takes each by itself: they do not push each other) |
| Cables carrying a current | not folded on themselves so that their own field could push them by a thousandth of their weight (their own field is not taken) |
| Wing sections | chord Reynolds number over 20 000 (while flying faster than 2 m/s) |
| MOSFETs | drain-source voltage and drain current within their ratings (the safe operating area the model was fitted in) |

Each solver's own error over the run is read with `sim.accuracy`.

Mass ratios in rigid contacts (`ModelLimitTests`): a 5 cm box of 1 kg on a lighter one, 1 s:

| Lower / upper mass | Deepest contact | Warning |
| --- | --- | --- |
| <!--v:limit.mass-ratio-1-->1 : 1 | 0.005 mm | no |
| <!--v:limit.mass-ratio-10-->1 : 10 | 0.001 mm | no |
| <!--v:limit.mass-ratio-100-->1 : 100 | 0.001 mm | no |
| <!--v:limit.mass-ratio-1000-->1 : 1000 | 0.001 mm | no |
| <!--v:limit.mass-ratio-10000-->1 : 10 000 | 0.002 mm | no |

The contacts on both sides of the light body are solved as one system ([Mechanics](../physics/02-mechanics.md)): the load is carried through it to the floor at every ratio. Solved one after the other, it sank 5.6 mm at 1 : 1000 and 43 mm at 1 : 10 000. Joint chains are solved as one system too, so a heavy load hung from light links has no limit either. Of the 44 built-in worlds only the Z axis warns: its carriage presses 1.2 mm onto the lead screw, whose bearing opens 1.5 mm.

The headless camera (`ModelLimitTests`, `ApiVisionTests`) draws by ray casting, in its materials' colours and patterns, on the world's own ground, under a sun and a sky, with reflections and glass and the world's lamps, the parts by the app's own models; with `style: flat` in flat colours with one light. Measured (`RealLookTests`): a matt face turned 30, 45, 60 and 75° from the sun gives 0.865, 0.705, 0.499 and 0.259 of its light (the cosine: 0.866, 0.707, 0.500, 0.259), a shadow's edge 0.5 m from what casts it is 4.6 mm wide (the sun's 0.53°: 4.6 mm), 98 % of the sky comes through a block of glass, and no surface sends back more light than it gets. Its daylight is the world's light level on an open floor (400 lx unless set), dimmed with the room's light, and the lamps light it by the beams its light sensors take: an 800 lm bulb 0.5 m over a dark floor gives the floor 0.3 m off it 0.412 of the daylight's light (its 160 lx: 0.401) and falls off as cos³θ within 7 %; in the dark room of LEDs and bulbs the floor 6 cm from the bulb is 2.631 times as bright as the floor far off (2.633 by its 39 lx over the room's 24). A 320 × 240 point cloud of the floor from 1 m, looking down at 73°, lies within 0.000 mm of it (out to 1.5 m), and a frame takes 24 ms.

Solid operations (`SolidOperationTests`): the union, difference and intersection of random solids, tilted and overlapping (box, cylinder, sphere, ring, wedge, tube, cone), come out closed, their volumes add up (A + B = union + intersection), and random points lie where their places in the two solids say. Of 3000 pairs five give a result that counts as open (most touch themselves along a line); their volumes are right. A bored plate has no corners but its own eight and its bores' circles, and a fillet on the same edge takes the same volume before and after a boss, a pocket and a hole (to a millionth of a mm³). The largest difference in volume is 7 parts in a million: corners within 1 µm are joined.

In free flight the semi-implicit Euler step falls behind the energy by ½·m·g²·h a second (24 mJ/s per kilogram at 0.5 ms), and soft bounces do not make it up, so a lone 1 kg box dropped 25 mm leaves 1.8 % open in the energy books. That share is the integrator's, not the contacts'.

A fast rotor that is dynamically unbalanced, not round about its shaft, or tilted on it does not pass its turning bearing load to a free frame: the frame does not shake with it, and the angular momentum swings with zero mean over a turn (±0.9 % for a 0.3 kg disc tilted 1° at 2000 rad/s, ±0.1 % for a two-blade prop). On a fixed hinge it is exact: the disc tilted 1° keeps its energy to 0.0000 % (`UnbalancedRotorTests`).

The limits of flexible plates and tall stacks are in [Flexible bodies](../physics/08-flexible-bodies.md) and the stack table above.

### From a millimetre to thirty metres

The same four measurements at every size L, at the app's step (1 ms, 0.5 ms substeps): a pendulum of length L let go 10°, a box of side L sliding at √(gL) on wood, the box held on a 20° slope for 3 s, a steel ball of radius L/10 dropped L onto steel (`ScaleTests`).

| L | Pendulum period (2π√(L/g)·(1 + θ²/16)) | Slide (of v²/2μg) | Creep on 20° | Bounce (of e² = 0.846) |
| --- | --- | --- | --- | --- |
| <!--v:scale.1mm-->1 mm | −0.002 % | 98.42 % | 0 | 0.840 |
| <!--v:scale.1mm-fine-->1 mm at 0.1 ms | +0.008 % | 99.57 % | 0 | 0.843 |
| <!--v:scale.1cm-->1 cm | +0.007 % | 99.52 % | 0 | 0.831 |
| <!--v:scale.10cm-->10 cm | +0.008 % | 99.85 % | 0 | 0.846 |
| <!--v:scale.1m-->1 m | +0.008 % | 99.95 % | 0 | 0.845 |
| <!--v:scale.10m-->10 m | +0.008 % | 99.99 % | 0 | 0.846 |
| <!--v:scale.30m-->30 m | +0.008 % | 99.99 % | 0 | 0.846 |

What the step leaves grows as the motion gets quicker for its size: a pendulum's period by (ω·h)², a bounce by what gravity adds in a substep against the impact's speed, g·h / v (a millimetre at 1 ms: −7 %; at 0.1 ms: −1 %). The solver's absolute thresholds are the limits: a contact sticks below 5 mm/s (a millimetre box stops 1.6 % short), and an impact under 0.1 m/s is a landing, so a ball dropped less than half a millimetre does not bounce.

## 2. Stress analysis (FEM, quadratic T10 elements)

| Measurement | Theory | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:fem.cantilever-tip-->Cantilever tip deflection (Timoshenko) | 0.20156 mm | 0.19993 mm | −0.00163 mm | −0.81 % | −3 / +2 % |
| <!--v:fem.tension-stress-->Tensile bar (steel, 100 × 10 × 10 mm, 1 kN): stress across the middle, F/A | 10.000 MPa | 10.000 MPa | 0 MPa | ≈0 % | ±2 % |
| <!--v:fem.plastic-set-->The same bar pulled to 1.5 × its yield (250 MPa, hardening H 755 MPa) and let go: its permanent stretch (σ − σy)/H·L | 16562.50 µm | 16562.50 µm | 0 µm | ≈0 % | ±1 % |
| <!--v:fem.springback-->A 100 × 10 × 10 mm steel bar bent by end moments of 1.4 × its first yield and let go: the curvature it keeps (beam theory, elastic–perfectly plastic: κy·c/ye − M/EI) | 0.214 1/m | 0.213 1/m | −0.002 1/m | −0.7 % | ±4 % |
| <!--v:fem.measured-curve-->A steel bar with a measured stress–strain curve (250 MPa yield, 410 MPa top) pulled to 360 MPa: its strain against the curve's true strain there; it keeps all but σ/E | 1.3651 % | 1.3651 % | 0 % | ≈0 % | ±2 % |
| <!--v:fem.tension-stretch-->Same, the end's stretch F·L/(E·A) | 5.0000 µm | 4.9848 µm | −0.0152 µm | −0.30 % | −3 / +1 % |
| <!--v:fem.cantilever-root-->Cantilever root stress | 60.00 MPa | 60.06 MPa | +0.06 MPa | +0.11 % | ±5 % |
| <!--v:fem.cantilever-quarter-->Cantilever σxx at L/4 | 45.00 MPa | 45.06 MPa | +0.06 MPa | +0.14 % | ±5 % |
| <!--v:fem.beam-element-->Beam element tip deflection and root stress | 0.2000 mm / 60 MPa | same | — | 0 % | ±0.01 % / ±0.1 % |
| <!--v:fem.kt-->Plate with a hole, stress concentration Kt (Peterson, finite width), 0.8 / 0.83 / 1.2 mm cells | 3.133 | 3.139 / 3.113 / 3.085 | +0.006 / −0.020 / −0.048 | +0.2 / −0.6 / −1.5 % | ±3 % |
| <!--v:fem.regular-tet-->Mesh quality, a regular tetrahedron: aspect ratio / scaled Jacobian | 1 / 1 | 1.000 / 1.000 | 0 | ≈0 % | ±10⁻⁹ |
| <!--v:fem.round-meshes-->Meshes of round and holed parts (65 × 26 mm wheel, Ø40 mm sphere, holed plate): badly shaped elements; lowest scaled Jacobian | 0 | 0 / 0 / 0; 0.21 / 0.10 / 0.16 | — | — | 0 elements; > 0 (before the fix 42 / 171 / 0 elements, lowest 0.05) |
| <!--v:fem.relief-->Freely accelerating bar (inertia relief), mid stress | 250.00 kPa | 250.00 kPa | 0 kPa | ≈0 % | ±10 % |
| <!--v:fem.pressed-block-->A 50 mm steel block between two faces, 1 kN through corner contacts: F/A all through it | 0.4000 MPa | 0.4000 MPa | 0 MPa | ≈0 % | ±0.1 % |
| <!--v:fem.three-edges-->A steel bar on two edges (200 × 20 × 10 mm, 180 mm span), 100 N on its middle through a third: 3FL/(2bh²) on the far side | 13.50 MPa | 13.18 MPa | −0.32 MPa | −2.4 % | −5 / +1 % |
| <!--v:fem.blow-0.3-->Half a sine of 1 kN on the middle of a free steel bar (300 × 10 × 10 mm), 0.3 of its first bending period long: the far side's largest stress (Euler–Bernoulli modes; the same load held: 225 MPa) | 179.1 MPa | 171.7 MPa | −7.4 MPa | −4.15 % | ±5 % |
| <!--v:fem.blow-0.8-->Half a sine of 1 kN on the middle of a free steel bar (300 × 10 × 10 mm), 0.8 of its first bending period long: the far side's largest stress (Euler–Bernoulli modes; the same load held: 225 MPa) | 321.8 MPa | 317.1 MPa | −4.7 MPa | −1.46 % | ±5 % |
| <!--v:fem.blow-2.5-->Half a sine of 1 kN on the middle of a free steel bar (300 × 10 × 10 mm), 2.5 of its first bending period long: the far side's largest stress (Euler–Bernoulli modes; the same load held: 225 MPa) | 230.5 MPa | 224.0 MPa | −6.5 MPa | −2.83 % | ±5 % |
| <!--v:fem.blow-soft-->A free steel bar (300 × 20 × 6 mm) landing at 2 m/s with its middle on an edge of 2·10⁵ N/m: the far side's largest stress (a beam's modes on the spring; 149 MPa if it did not give) | 168.8 MPa | 164.7 MPa | −4.1 MPa | −2.40 % | ±7 % |
| <!--v:fem.blow-hard-->A free steel bar (300 × 20 × 6 mm) landing at 2 m/s with its middle on an edge of 2·10⁶ N/m: the far side's largest stress (a beam's modes on the spring; 470 MPa if it did not give) | 216.4 MPa | 213.3 MPa | −3.0 MPa | −1.41 % | ±7 % |
| <!--v:fem.blow-joined-->Two halves of a steel bar welded at the middle (300 × 20 × 6 mm together) landing at 2 m/s on an edge of 10⁶ N/m a quarter of the way along: the stress across from it, against a bar in one piece | 133.5 MPa | 136.0 MPa | +2.5 MPa | +1.88 % | ±7 % |
| <!--v:fracture.strip-ball-->A glass strip on two edges (240 × 40 × 4 mm), a 33 g steel ball on its middle at 1.65 m/s: the largest stress live fracture sees (free modes, the ball and the two edges springs that only push) | 56.3 MPa | 52.5 MPa | −3.8 MPa | −6.69 % | −8 / +5 % |
| <!--v:fracture.landing-block-->A glass bar (200 × 6 × 6 mm) fixed to a steel block that lands: the speed it breaks off at its root from (a cantilever's modes under the block's stop) | 1.68 m/s | 1.73 m/s | +0.05 m/s | +2.74 % | ±6 % |
| <!--v:fracture.board-->A circuit board (80 × 30 × 1.6 mm) held by one edge, a growing force on the other: the load it breaks at, by b·h²·σ/6 of an FR-4 bar | 53.3 N | 53.4 N | 0 N | +0.07 % | ±5 % |
| <!--v:fracture.worn-->A clamped aluminium bar (200 × 10 × 12 mm), its tip pushed to and fro at 25 Hz to ±0.85 of the strength at its root: the cycles it parts after (the S–N line) | 1646 | 1700 | +55 | +3.3 % | ±10 % |
| <!--v:fracture.worn-pulled-->The same bar at ±0.45 of the strength about a steady 0.35 of it: the cycles it parts after (Goodman's line on the S–N line) | 9848 | 10252 | +404 | +4.1 % | ±10 % |
| <!--v:fracture.warm-->A clamped PLA bar (200 × 10 × 12 mm) at 55 °C, its tip pushed harder and harder: the load it breaks at (b·h²·σ/4 at the strength it has left) | 70.9 N | 69.7 N | −1.2 N | −1.7 % | ±3 % |
| <!--v:fracture.burst-->A free steel bar 200 mm long spun faster and faster: the speed it flies apart at (ρ·ω²·R²/2 across its middle) | 28920 rpm | 29065 rpm | +145 rpm | +0.5 % | ±2 % |
| <!--v:fracture.bend-aluminium-->A clamped aluminium bar (200 × 10 × 12 mm) pushed at its tip to 1.6 times the moment it begins to flow at, and let go: the bend it keeps (its layers added up one by one, ∫κ_p dx) | 7.28° | 7.27° | −0.01° | −0.1 % | ±15 % |
| <!--v:fracture.bend-steel-->The same of S235 steel, to 1.65 times | 6.82° | 6.83° | +0.02° | +0.2 % | ±15 % |
| <!--v:fracture.section-askew-->A 10 × 20 mm section flowing under a moment 18° off its weak way: M₁/M₁₀ + ¾·(M₂/M₂₀)² | 1.000 | 0.998 | −0.002 | −0.2 % | ±1.5 % |
| <!--v:fracture.bend-cracked-->A 4 mm steel wire bent to and fro till it cracks: its cycles off the strain-life line, added up (Miner) | 1.00 | 1.00 | 0 | ≈0 % | ±10 % |
| <!--v:fracture.bent-stress-->The stress of a steel bar bent by 1.65 times the moment it flows at, solved on its bent shape, half way along under the push that is still on it (M/S of the arm left) | 192.4 MPa | 194.4 MPa | +2.0 MPa | +1.0 % | ±7 % |
| <!--v:fracture.layers-pulled-->A PLA bar (100 × 10 × 12 mm), its layers square to its length, pulled harder and harder: the load it comes apart between them at (half its strength × the section) | 3300 N | 3302 N | +2 N | +0.07 % | ±1.5 % |
| <!--v:fracture.layers-askew-->The same with its layers 45° askew: opening and sliding together, b·h/(c·√(c²/Z² + s²/S²)) | 4667 N | 4670 N | +4 N | +0.07 % | ±1.5 % |
| <!--v:fracture.layers-infill-->The same with its layers square and filled 20 % (0.48 of it solid with its walls) | 1584 N | 1585 N | +1 N | +0.07 % | ±1.5 % |
| <!--v:fracture.layers-upright-->A clamped PLA bar printed upright (120 × 10 × 12 mm), a growing force on its tip: the load it snaps at, by the moment b·h²·Z/6 | 57.9 N | 57.4 N | −0.4 N | −0.8 % | ±4 % |
| <!--v:fracture.grain-pulled-->A pine bar (100 × 10 × 12 mm) pulled square to its grain: the load it splits at (2.9 MPa × the section) | 348 N | 348 N | 0 N | +0.07 % | ±1.5 % |
| <!--v:fracture.grain-split-->A clamped stubby pine bar (32 × 10 × 20 mm), a growing force on its tip: the load it splits along its grain at (1.5·F/(b·h) = 7.8 MPa) | 1040 N | 1041 N | +1 N | +0.07 % | ±4 % |
| <!--v:fracture.glue-hung-->A weight hung by epoxy from a 1 cm² face, half of it bonded: the weight it lets go of (15 MPa × 0.5 cm²) | 750 N | 748 N | −2 N | −0.3 % | ±3 % |
| <!--v:fracture.glue-on-wood-->The same on a pine beam, across its grain: the weight it tears off the pine at (2.9 MPa × 0.5 cm²) | 145 N | 145 N | 0 N | −0.3 % | ±5 % |
| <!--v:fracture.glue-lever-->A face of tough glue (20 × 30 mm) loaded by a lever: the largest moment it carries (the face turned bit by bit) | 29.22 N·m | 29.23 N·m | +0.01 N·m | +0.04 % | ±2 % |
| <!--v:fracture.glue-blow-->A 100 g part held by tape and struck for 1 ms: the energy of the blow it comes off at (parting energy × area; what the tape holds during the blow comes on top) | 0.780 J | 0.902 J | +0.122 J | +15.7 % | −3 … +20 % |
| <!--v:fracture.concrete-pulled-->A 40 × 40 × 150 mm concrete (C25/30) post pulled by its head harder and harder: the load it parts at (2.6 MPa × the section) | 4.16 kN | 4.16 kN | 0 kN | +0.07 % | ±1.5 % |
| <!--v:fracture.concrete-pressed-->The same post pressed on its head: the load it is crushed at (25 MPa × the section) | 40.00 kN | 40.03 kN | +0.03 kN | +0.07 % | ±1.5 % |
| <!--v:fracture.cracked-section-->A crack 0.3 of the depth into the edge of a 20 × 50 mm section (K_c 1 MPa·√m), bent the way that opens it: the moment it goes on at (Tada, K = K_c) | 34.97 N·m | 34.97 N·m | 0 N·m | ≈0 % | ±0.1 % |
| <!--v:fracture.split-stops-->An MDF bar (40 × 6 × 60 mm, its layers lying), pressed ever harder on its top 15 mm beside the middle: where the split between its layers stands at three times the load that opens it (q·(1.8 − 1.6·s) − 0.8·q = (1 − s)²) | 23.6 mm | 23.5 mm | 0 mm | −0.2 % | ±0.8 mm |
| <!--v:fracture.piece-pulled-->What is left of a broken 20 × 20 × 200 mm glass post, a quarter of it, pulled harder and harder: the load it parts at (45 MPa × 0.25^(−1/7) × the section) | 21.94 kN | 21.96 kN | +0.02 kN | +0.07 % | ±1.5 % |
| <!--v:fem.concrete-pressed-->A pressed concrete bar (1 cm² of section) in the Design page's analysis, the load it bears: the load × its safety factor (25 MPa × the section) | 2.500 kN | 2.500 kN | 0 kN | ≈0 % | ±0.01 % |
| <!--v:fem.sharp-corner-->A sharp inside corner (90°): the largest stress's change each time the elements are halved, 1 − 2^−0.4555 (Williams) | 27.1 % | 27.0 % | 0 % | −0.1 % | ±2 points |
| <!--v:fem.thermal-bar-->Steel bar held at both ends, 50 K warmer (100 × 10 × 10 mm): stress along it −E·∫α dT (α grows with temperature, EN 1993-1-2) | −121.97 MPa | −121.97 MPa | 0 MPa | ≈0 % | ±0.1 % |
| <!--v:fem.thermal-plate-->Free aluminium plate (2 mm), one face 20 K hotter: stress-free curvature α·ΔT/h | 0.2300 1/m | 0.2300 1/m | 0 1/m | ≈0 % | ±1 % |
| <!--v:fem.bimetal-->Invar–brass strip (1 + 1 mm), 100 K warmer: curvature (Timoshenko 1925) | 1.398 1/m | 1.400 1/m | +0.003 1/m | +0.19 % | ±3 % |
| <!--v:fem.fin-->Aluminium fin (100 × 4 × 4 mm, root 100 °C, h 25 W/m²K): tip temperature, cosh profile | 63.32 °C | 63.33 °C | +0.01 °C | +0.010 % | ±0.3 °C |
| <!--v:mat.al-yield-200-->6061-T6 yield strength at 200 °C (ASM, 10 000 h; straight between 149 and 204 °C) | 111.1 MPa | 111.1 MPa | 0 MPa | ≈0 % | ±0.1 % |
| <!--v:mat.pla-warm-beam-->A PLA cantilever's deflection at 50 °C over that at 20 °C: E(20)/E(50) | 1.2003 × | 1.2003 × | 0 × | ≈0 % | ±0.1 % |
| <!--v:mat.steel-kirchhoff-->Middle of a steel bar with its ends at 20 and 600 °C, k(T) from EN 1993-1-2 (Kirchhoff transform) | 278.32 °C | 278.33 °C | +0.01 °C | +0.002 % | ±0.2 °C |
| <!--v:mat.fit-e-->Young's modulus from a measured tension curve: a Ramberg–Osgood curve with 6061-T6's typical values (n = 17), the material editor's fit | 68.9 GPa | 68.6 GPa | −0.3 GPa | −0.4 % | ±1 % |
| <!--v:mat.fit-yield-->The 0.2 % offset yield strength from the same curve | 276.00 MPa | 275.95 MPa | −0.05 MPa | ≈0 % | ±2 % |
| <!--v:fem.adaptive-kt-->Plate with a hole (quarter, 3 mm cells) cut finer by its error estimate, 3 rounds: Kt against Peterson; the estimated error 4.97 → 0.67 → 0.24 % | 3.133 | 1.841 → 3.017 → 3.151 | +0.018 | +0.6 % | ±3 % |
| <!--v:fem.symmetry-->A plate on a support pressed in its middle: its half with a symmetry plane against the whole, the sag under the load | −8.0124 µm | −8.0123 µm | +0.0001 µm | ≈0 % | ±0.5 % |
| <!--v:fem.moved-bar-->The end of a 100 × 10 × 10 mm steel bar taken 0.05 mm along it (no load): the force it takes, E·A·δ/L | 10000.0 N | 10000.0 N | 0 N | ≈0 % | ±0.1 % |
| <!--v:fem.moved-tip-->The same bar a cantilever, its tip taken 0.2 mm down: the force it takes, δ/(L³/3EI + L/κGA) | 99.2 N | 100.0 N | +0.8 N | +0.76 % | ±2 % |
| <!--v:fem.support-->A 20 × 20 × 10 mm steel block on a 10⁹ N/m³ support, 1 MPa on top: its top's settlement p/k + p·H/E | −1000.050 µm | −1000.050 µm | 0 µm | ≈0 % | ±1 % |
| <!--v:fem.bolt-->A 4 × 4 mm steel bolt bonded in a 12 × 12 mm sleeve, tightened to 2 kN, its ends pulled apart by 1 kN: the bolt's share of the pull, P·Ab/(Ab + Am) | 111.1 N | 111.1 N | 0 N | ≈0 % | ±5 % |
| <!--v:fem.part-reference-->The part editor's static analysis: cantilever tip deflection (fixture and force picked on faces, 2.5 mm elements; the analysis's reference solution) | 0.2015 mm | 0.2006 mm | −0.0009 mm | −0.5 % | ±5 % |
| <!--v:fem.modal-1-->Natural frequency: 200 × 10 × 10 mm steel cantilever, 1st bending (Euler–Bernoulli, βL = 1.8751) | 203.8 Hz | 204.1 Hz | +0.3 Hz | +0.14 % | ±2 % |
| <!--v:fem.modal-2-->Same cantilever, 2nd bending (βL = 4.6941; shear and rotary inertia lower it) | 1277.5 Hz | 1264.8 Hz | −12.7 Hz | −1.0 % | −4 / +2 % |
| <!--v:fem.buckling-1-->Buckling: 200 × 10 × 10 mm steel column, held at one end and pushed along its axis at the other (Euler, π²EI/(4L²)) | 10281 N | 10294 N | +13 N | +0.13 % | −2 / +1 % |
| <!--v:fem.fibres-askew-->A pine block pulled at 45° to its fibres: its modulus (1/E = c⁴/E∥ + s⁴/E⊥ + s²c²(1/G − 2ν/E∥)) | 1.3557 GPa | 1.3557 GPa | 0 GPa | ≈0 % | ±10⁻⁶ |
| <!--v:fem.wood-across-->A pine lath clamped at one end, its grain across it: its tip's sag (Timoshenko's beam with E⊥) | 6.025 mm | 6.010 mm | −0.015 mm | −0.26 % | ±3 % |
| <!--v:fem.mdf-through-->An MDF block pulled through its thickness: its modulus (0.027 of that in its plane) | 94.50 MPa | 94.50 MPa | 0 MPa | ≈0 % | ±10⁻⁶ |
| <!--v:fem.plywood-askew-->Plywood pulled in its own plane at 45° to its plies: its modulus (4/(2/E + 1/G − 2ν/E)) | 2.0742 GPa | 2.0742 GPa | 0 GPa | ≈0 % | ±10⁻⁶ |
| <!--v:fem.plywood-slides-->A short thick piece of plywood (90 × 30 × 18 mm) clamped at one end, 100 N on the other: its tip's sag (P·L³/(3·E·I) + 1.2·P·L/(G·A), 35 % of it its plies sliding) | 0.3220 mm | 0.3197 mm | −0.0022 mm | −0.69 % | ±3 % |
| <!--v:fem.large-bend-->Large deflection: 200 × 5 × 5 mm steel cantilever under a dead tip load of 2·EI/L², its tip's drop (the elastica) | 98.69 mm | 98.45 mm | −0.25 mm | −0.2 % | ±2 % |
| <!--v:fem.postbuckling-->Past buckling: the same bar pushed along its axis to 1.2 × Euler's load, its tip's sideways deflection (the post-buckled elastica) | 129.8 mm | 128.2 mm | −1.6 mm | −1.2 % | ±2 % |
| <!--v:fem.hertz-->Contact: a steel sphere (R 10 mm) pressed on a rigid flat for a 1.5 mm contact radius, its peak pressure (Hertz; the mesh bisected to 0.15 mm under it) | 20.99 GPa | 20.94 GPa | −0.05 GPa | −0.2 % | ±5 % |
| <!--v:fem.modal-free-->Same bar free-free, 1st bending (βL = 4.7300; six rigid modes set apart) | 1297.1 Hz | 1285.8 Hz | −11.3 Hz | −0.9 % | −3 / +2 % |
| <!--v:fem.modal-ball-->The first ring of a free steel ball of 20 mm: Lamb's twisting mode, 2.501·√(G/ρ)/a | 125.08 kHz | 124.55 kHz | −0.54 kHz | −0.43 % | −1 % / +2 % |
| <!--v:fem.ring-oval-->The oval ringing of a free glass ring (Ø70, wall 2.5, 10 mm long): its wall's bending, (t/R²)·√(E/12ρ)·6/√5/2π | 1432 Hz | 1437 Hz | +5 Hz | +0.35 % | ±3 % |
| <!--v:fem.oscillator-->Dynamic analysis: a mode's oscillator stepped for a load straight between steps (suddenly applied at ζ = 0 / 5 / 30 %, a ramp), seven steps a period: worst error | 0 | 1·10⁻¹⁴ of p/k | — | — | 10⁻⁹ |
| <!--v:fem.frf-->The 200 × 10 × 10 mm cantilever swung at its tip (ζ = 2 %): at f1/1000; at its peak; the half-power band | the static deflection; 0.9707/(2ζ) = 24.27 × static at f1; 2ζ = 0.040 | 1.0000 ×; 24.27 × at 204.07 Hz (f1 204.12); 0.0403 | — | 0.00 / 0 / +0.7 % | ±0.1 / ±3 / ±5 % |
| <!--v:fem.sudden-load-->The same cantilever, its tip load put on all at once: undamped peak; damped (ζ = 5 %) after 25 periods | 2 × static; static | 1.982 ×; 0.9996 × | — | −0.9 %; −0.04 % | 1.95–2.02; ±0.5 % |
| <!--v:fem.shaft-life-->Fatigue: a Ø10 × 200 mm steel shaft between two bearings, 560 N on its middle, turning 50 times a second (its loads read 200 times a second): how many times a 1 s run can repeat, each turn a cycle of ±32·M/(π·d³) = 285 MPa | 148 | 148 | −1 | −0.50 % | ±30 % |
| <!--v:an.contact-impulse-->A render's record: the contacts' whole impulse on a 1 kg box let go from 0.5 m and still after 1.5 s, m·g·t (Fast and Precise, 100 to 2000 samples a second: the one farthest off) | 14.71 N·s | 14.70 N·s | −0.01 N·s | −0.08 % | ±2 % |
| <!--v:an.shake-->Vibration spectrum: 0.2 kg shaken by 1 N at 430 Hz (200 samples a second): the peak's frequency | 430.0 Hz | 430.0 Hz | 0 Hz | ≈0 % | ±1 Hz |
| <!--v:fem.rainflow-->Fatigue: rainflow counting, the ASTM E1049-85 example history (−2, 1, −3, 5, −1, 3, −4, 4, −2) | range 3/4/6/8/9: 0.5/1.5/0.5/1/0.5 cycles | the same | 0 | 0 | exact match |
| <!--v:fem.pressure-->The same study, cantilever under a uniform pressure (10 kPa, aluminium) | 21.74 µm | 21.74 µm | 0 µm | ≈0 % | −10 / +20 % |
| <!--v:fem.load-transfer-->A 200 × 20 × 5 mm steel cantilever welded to a wall, 0.5 kg welded to its tip, solved from the weld's force and moment the render recorded from the physics: what the weld holds / the root's stress (T10; beam) | 6.445 N / 14.21 MPa | 6.445 N / 13.99; 14.21 MPa | 0 / −0.22; 0 MPa | 0 / −1.5 %; 0 % | ±2 % / ±10 %; ±2 % |

**Test, source, conditions and validity:** `FemValidationTests`, `PartStudyTests`, `GridConvergenceTests`, `DynamicAnalysisTests`. References: beam theory (Euler–Bernoulli and Timoshenko), F/A and F·L/(E·A), Peterson's stress-concentration charts for a plate with a hole of finite width, the inertial balance of an accelerating bar. Conditions: material, size and load in the rows; quadratic T10 elements. Validity: linear elastic material and small displacements; beyond yield and buckling lie outside this table.

**Mesh refinement and boundary conditions** (`AdaptiveFem`, `ElasticModel.ErrorEstimate`, `AddPressure`, `AddSupport`, `Symmetry`). The error is estimated after Zienkiewicz and Zhu: the nodes' averaged stress against each element's own, in the energy norm, element by element and as a share of the whole. The grid is cut finer by regions: a box chosen by hand, or a box round each element whose error is past half the largest, cut to half its size. The cells stay boxes and the tetrahedra conforming, and the cut runs through the part along those lines. The rounds go on until the share is under its target. Faces take a pressure, an elastic support (a spring per square metre, along one direction or every way), and a symmetry plane (held along an axis, a stiff support askew). A force and moment at a point is spread over the surface round it. A bolt's preload (`AddBolt`, `TightenBolts`) is an axial shrink strain in its shank's elements, found so the shank carries the preload against what it clamps; an external load then shares out by the joint's own stiffnesses. The quality of each element (aspect ratio, scaled Jacobian, a curved element's Jacobian ratio) is in the result's notes.

**Plasticity** (`ElasticModel.SolvePlastic`): J2 (von Mises) plasticity with linear isotropic hardening from the material's yield, tensile strength and elongation. The stress at each Gauss point comes by radial return; each load increment's equilibrium by Newton's method on its consistent tangent (Simo and Taylor). It loads in steps and lets go in as many, and reports the permanent displacement, the equivalent plastic strain and the plastic work. With a measured curve (`StructuralMaterial.StressStrain`, the material editor's) it hardens along that curve: its true points past the yield, plastic strain against true stress, the radial return solved by Newton's method on it. Small strains. A bar below its yield keeps nothing; one at 1.5 × keeps exactly (σ − σy)/H of its length, in 44 iterations over its 20 steps. In the world, a flexible body's plastic hinges also count their work: a steel ruler bent past its plastic moment took 1.11 J for Mp × set/L 1.03 J.

## 3. Heat

| Measurement | Theory | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:heat.conduction-->1D transient conduction (Fourier series), largest error | — | 0.0174 K / 80 K | — | 0.02 % | 0.1 K |
| <!--v:heat.plate-->Convective energy balance of a heated plate | 18.797 K | 18.798 K | +0.001 K | +0.004 % | ±2 % |
| <!--v:heat.plate-source-->0.5 W let into a 5 mm place of a plate (1.6 mm, 17 W/m·K, 10 W/m²K on both faces), its rise 15 mm away: Q·K₀(m·r)/(2π·k·t) in an infinite one | 3.218 K | 3.227 K | +0.009 K | +0.28 % | ±2 % |
| <!--v:heat.cube-->A 20 mm steel cube in the world, 10 s from 80 °C in still 20 °C air (lumped heat balance: Churchill and Chu's still-air h over its 20 mm side with a cube's share at rest, at its temperature, and radiation at ε 0.3) | 79.4899 °C | 79.4892 °C | −0.0007 K | −0.1 % | ±1 % of the cooling |
| <!--v:heat.ball-->A 25 mm aluminium ball in the world, 200 s from 80 °C in still 25 °C air (Yovanovich's law for a body of any shape, over √A; with its radiation) | 69.77 °C | 69.78 °C | +0.01 °C | ≈0 % | ±5 % of the cooling |
| <!--v:heat.small-cube-->A 25 mm aluminium cube, the same | 71.31 °C | 70.99 °C | −0.32 °C | ≈0 % | ±5 % of the cooling |
| <!--v:heat.expansion-->Thermal expansion: a 100 mm steel cube at 520 °C against 20 °C, its top (it grows about its middle, α·ΔT·h/2); a steel shaft in a bronze bush (8 mm, 0.25 % clearance) turned by 0.5 N·m for 0.2 s, at 15 K under and 35 K over where its growth closes the clearance (228 °C in a 20 °C housing) | 300.0 µm; turns / seized | 300.0 µm; 9316 rad / 0.0000 rad | 0 µm | ≈0 % | ±3 %; < 0.01 rad seized |
| <!--v:heat.tt-burn-->A stalled TT motor on 4×AA: when its winding passes 130 °C and burns (can ~14 J/K, ~35 K/W to the air, winding ~45 K above the can) | ~220 s | 169 s | — | — | 150–600 s |
| <!--v:heat.block-water-->An 80 °C steel block in a glass of water, 3 s: the heat the water and the glass take over the heat the block gives (199.4 + 5.1 J / 204.9 J; the glass's heat from its cells' mean) | 1.000 | 0.998 | −0.002 | −0.2 % | 0.97–1.0 |
| <!--v:heat.water-column-->A column of water in a glass warmed from 20 to 80 °C, 0.9 s: its height ratio against the density ratio (Kell: 998.2 / 971.8) | ×1.0272 | ×1.0266 | −0.0006 | −2 % (of the rise) | ±30 % of the rise |
| <!--v:heat.boiling-->A 600 °C steel block dropped into 99.5 °C water in a glass, 100 °C room, 3 s: the water's warming + the glass + the latent heat of what boiled (192 + 12.7 + 2087 J) over the heat the block gives (2291 J); the water at 99.997 °C, 0.833 g boiled | 1.0000 | 1.0002 | +0.0002 | +0.02 % | 0.95–1.002 |
| <!--v:heat.resistor-->A 10 Ω 2 W resistor (its own 15 × 5 mm, 2 g body) on 4×AA, still air, 600 s: the part's temperature against 25 °C + P·R_th (datasheet 42.5 K/W); its world body 147.9 °C | 148.2 °C | 148.0 °C | −0.3 K | −0.2 % (of the rise) | −5 / +3 % |
| <!--v:heat.resistor-block-->The same resistor unpowered, screwed to an 80 °C steel block, 60 s: the part's temperature against its world body's (its 15 × 5 mm face takes the block's heat slowly) | 37.43 °C | 37.42 °C | −0.01 K | — | ±0.5 K |
| <!--v:heat.resistor-draught-->The same resistor in a 4 m/s draught, 240 s: its rise over still air's P·R_th (55.9 K / 125.1 K); its body sheds a third of 1/R_th from its surface in still air (Churchill and Chu, 14 W/m²K with radiation over 350 mm²), its leads the rest, and at 4 m/s that surface's h is 94 W/m²K (Churchill and Bernstein) | 0.46 | 0.50 | +0.04 | — | 0.35–0.8 |
| <!--v:heat.resistor-prop-->A 10 Ω 2 W resistor (its own AXIAL-800 body) in the slipstream of an 8520 motor's 55 mm propeller on a 1S LiPo, 60 s: the air over it (disc theory v_i…2·v_i) / its rise against a draught of that speed | v_i 5.83…11.7 m/s; 1 | 9.81 m/s; 38.52 / 38.64 K | — | −0.3 % | v_i…2·v_i; ±3 % (still air 73.40 K) |
| <!--v:heat.cell-resistance-->An 18650 (Li-ion, 50 mΩ at 25 °C) into 2 Ω: its resistance at 0 °C / at −10 °C / at 45 °C over 25 °C's (DC resistance of lithium-ion cells: about ×2, ×3–4 and ×0.6–0.8) | ~2; 3–4; 0.6–0.8 | 2.21; 3.26; 0.62 | — | — | 1.8–2.6; 3.0–4.0; 0.55–0.8 |
| <!--v:heat.cell-warms-->A 3 Ah lithium-ion cell under 7 A in a −10 °C room, 5 min: its own warming / its resistance after over before | warms; falls | +15.2 K; 0.57 | — | — | > 5 K; < 0.8 |
| <!--v:heat.cell-cutoff-->The same cell with 15 % of its charge left into 10 Ω: at 25 °C / at −10 °C (it delivers 82 % of its charge there, the last 18 % held back) / warmed back to 25 °C | delivers; cuts; delivers | 3.587 V; 0.000 V; 3.587 V | — | — | > 3.4 V; < 0.1 V; > 3.4 V |
| <!--v:heat.resistor-standin-->A 470 Ω ¼ W resistor on a 9 V battery, its body a stand-in box (its shape unknown), 180 s: the part's temperature against 25 °C + P·R_th (340 K/W) / its world body's | 90.2 °C; the body's | 89.8 / 89.8 °C | −0.3 K | −0.5 % | −10 / +3 %; the body at most 3 K under it |
| <!--v:heat.resistor-axial-->A 470 Ω ¼ W resistor on a 9 V battery on its own AXIAL-400 body (0.25 g, ceramic under epoxy 850 J/kgK), 180 s: its share of its 25 °C + P·R_th rise (1 − e^(−180/72)) / its world body against it | 92 %; equal | 92 % (59.9 / 65.2 K); 59.9 K | — | +0.1 % | 88–96 %; −1 / +0.5 K |
| <!--v:heat.fin-->A 150 × 3 × 3 mm aluminium rod held at one end in a 100 °C steel block, still 20 °C air, settled: its nine cells' share of the base's rise against the fin's profile cosh(m(Lc − x))/cosh(m(Lc − x₀)), m = √(h·P/(k·A)) = 10.81 1/m, Lc = L + A/P | 1.000 … 0.397 | 1.000 … 0.399 | at most 0.002 | — | ±0.02 |
| <!--v:heat.8520-winding-->An 8520 motor on a thrust stand with a 55 mm prop (1.50 A, 2.96 W copper loss), 90 s: the winding over the can against the copper loss × the winding's share of `rth` (10 K/W); winding settled at 85.8 °C | 29.6 K | 28.1 K | −1.5 K | −5 % | ±20 % |

**The temperature inside a flexible body:** each piece of a flexible beam is a cell (its section from its own mass). A 150 × 10 × 0.3 mm aluminium strip clamped at one end to a steel block kept at 100 °C, in still 20 °C air: its 9 pieces' rises fit the fin solution cosh(m(Lc − x))/cosh(m·Lc) within 0.038 of the root's rise (±0.05). Inside a circuit part or a motor are its own inner nodes: element and body; winding, core and can.

**Convection against measurement, and radiation between parts:**

| Measurement | Reference | Simulation | Relative error | Acceptance |
| --- | --- | --- | --- | --- |
| Still air, horizontal cylinder Ø3 / 10 / 30 / 50 mm, +30…60 K (Morgan 1975, from measurements) | 19.07 / 9.90–11.28 / 6.90 / 7.13 W/m²K | 15.74 / 8.51–9.86 / 6.26 / 6.69 | −17.5 / −14.0…−12.6 / −9.3 / −6.2 % | −20 / +10 % |
| Cylinder in a draught Ø5 / 10 / 30 / 50 mm, 1–10 m/s (Hilpert 1933, from measurements) | 46.76 / 53.89 / 31.47 / 54.49 W/m²K | 47.57 / 58.26 / 34.56 / 54.45 | +1.7 / +8.1 / +9.8 / −0.1 % | −15 / +20 % |
| Vertical 100 mm plate, +30 K: its own correlation (Churchill–Chu over its height), against the model's horizontal cylinder | 5.67 W/m²K | 5.05 | −11 % | the model's limit |
| Aligned parallel squares, side = gap: view factor (Howell C-11) | 0.1998 | 0.1998 | 0 | ±0.001 |
| A 3 mm PLA plate at 100 °C and its twin 10 mm above (F 0.827): the heat across, two-surface grey exchange of their faces | 3.35 W | 3.80 W | +13.4 % | −3 / +16 % (their edges see each other's faces too) |
| The same plate moved 300 mm aside: the heat across | 0 | 0.001 W | — | < 5 mW (a grazing view of its edge) |

In still air long thin parts run a little warmer than Morgan's measurements (Churchill–Chu falls short at low Rayleigh numbers). Each part cools by its own surface; what its shape gives air that stands still comes from its capacitance (ball, cylinder, box), and a ball follows laws of its own (Churchill 1983, Whitaker 1972). A part's orientation does not enter its convection: each part but a ball is a horizontal cylinder over its middle size (−11 % for a vertical plate). Radiation between parts follows view factors cast as rays from each part's faces: any shape and any angle, a part behind another shadowed, the heat landing in the cells that see each other. Thin plates face to face against the exact view factor of parallel squares:

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:heat.radiation-10-->Two 100 × 100 × 0.5 mm PLA plates face to face 10 mm apart, one at 120 °C: the heat across against σ·A·(T₁⁴ − T₂⁴)/(2(1 − ε)/ε + 1/F), F 0.827 | 6462.5 mW | 6745.3 mW | +282.8 mW | +4.4 % | −3 / +8 % |
| <!--v:heat.radiation-30-->The same, 30 mm apart (F 0.580) | 4709.0 mW | 4844.7 mW | +135.7 mW | +2.9 % | −3 / +8 % |
| <!--v:heat.radiation-100-->The same, 100 mm apart (F 0.200) | 1730.2 mW | 1725.1 mW | −5.0 mW | −0.3 % | −3 / +8 % |

A third plate between them takes all of it (`RadiationTests`). The air between parts does not conduct.

**Test, source, conditions and validity:** `ThermalValidationTests`, `SharedPhysicsTests`, `ThermalWorldTests`, `DeviceHeatTests`, `HeatFieldTests`, `FlexHeatFieldTests`, `ConvectionMeasurementTests`, `RadiationExchangeTests`. References: the Fourier-series solution of 1D transient conduction, the energy balance of a heated plate, the fin equation (with tip convection, corrected length). Validity: the range of validity in [Heat](../physics/03-heat.md).

## 4. Aerodynamics and flight

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:aero.glauert-cl-->Straight wing C_L at 4°, Glauert's series solution of the lifting line (60 terms): rectangular AR 4 / 6 / 10, 0.5-tapered AR 8 (4 / 4 / 8 / 6 strips a side) | 0.2818 / 0.3170 / 0.3532 / 0.3474 | 0.2806 / 0.3157 / 0.3527 / 0.3470 | −0.0012 / −0.0013 / −0.0005 / −0.0004 | −0.4 / −0.4 / −0.2 / −0.1 % | ±1 % |
| <!--v:aero.glauert-e-->The same wings' span efficiency e | 0.972 / 0.954 / 0.921 / 0.983 | 0.969 / 0.949 / 0.920 / 0.983 | −0.004 / −0.005 / −0.002 / 0 | −0.4 / −0.5 / −0.2 / 0 % | ±1.5 % |
| <!--v:aero.induced-->Induced drag, rectangular AR 6 at 6°: elliptic loading's C_L²/(π·AR) | 0.0128 | 0.0144 | +0.0016 | +12.3 % | −20 / +40 % |
| <!--v:aero.naca-cl-->NACA 0012 section, Re 3.6·10⁵ (Sheldahl and Klimas 1981, SAND80-2114, Table 2): C_l 2° / 4° / 6° / 8° | 0.220 / 0.440 / 0.660 / 0.854 | 0.220 / 0.440 / 0.660 / 0.868 | 0 / 0 / 0 / +0.014 | 0 / 0 / 0 / +2 % | ±0.03 |
| <!--v:aero.naca-cd-->Same, C_d 0° / 4° / 8° | 0.0079 / 0.0098 / 0.0153 | 0.0080 / 0.0095 / 0.0140 | +0.0001 / −0.0003 / −0.0013 | +1 / −3 / −8 % | ±15 % |
| <!--v:aero.clmax-->Same table, C_l,max at Re 8·10⁴ / 1.6·10⁵ / 3.6·10⁵ / 7·10⁵ / 10⁶ / 2·10⁶ | 0.723 / 0.853 / 0.981 / 1.075 / 1.121 / 1.217 | 0.750 / 0.856 / 0.980 / 1.082 / 1.136 / 1.242 | +0.027 / +0.003 / −0.001 / +0.007 / +0.015 / +0.025 | +3.8 / +0.4 / −0.1 / +0.6 / +1.3 / +2.1 % | ±6 % |
| <!--v:aero.stall-angle-->Same, stall angle | 7 / 9 / 10 / 11 / 12 / 13° | 8.2 / 9.3 / 10.7 / 11.8 / 12.4 / 13.6° | +1.2 / +0.3 / +0.7 / +0.8 / +0.4 / +0.6° | +0.3 … +1.2° | −1 / +1.5° |
| <!--v:aero.deep-cl-->Deep stall 45° / 60° / 90° (Re 3.6·10⁵): C_l | 1.085 / 0.875 / 0.070 | 1.088 / 0.904 / 0.000 | +0.003 / +0.029 / −0.070 | +0.003 / +0.029 / −0.070 | ±0.1 |
| <!--v:aero.deep-cd-->Same, C_d | 1.075 / 1.470 / 1.800 | 0.967 / 1.480 / 2.010 | −0.108 / +0.010 / +0.210 | −10 / +1 / +12 % | ±15 % |
| <!--v:aero.past-stall-->Same table, just past the stall (11–25°, Re 1.6·10⁵ / 3.6·10⁵ / 7·10⁵ / 10⁶ / 2·10⁶; 30 points): the lift falling onto the separated flow's | e.g. Re 3.6·10⁵: 12° 0.483, 14° 0.289, 20° 0.612 | 0.491 / 0.288 / 0.610 | mean deviation 0.022, largest 0.073 | — | mean 0.04, largest 0.12 |
| <!--v:aero.fourbar-->Four-bar linkage, 45° horn → surface | 20.70° | 20.69° | −0.01° | −0.05 % | ±0.5° |
| <!--v:aero.flex-lift-->A flexible but stiff (12 mm steel) wing's lift against the same rigid wing (15 m/s, 5°) | 6.130 N | 6.131 N | +0.001 N | +0.01 % | ±1 % |
| <!--v:aero.flex-sag-->A 10 mm PLA wing's tip sag under its own lift, against the cantilever with those strip loads Σ Fᵢ·aᵢ²·(3L − aᵢ)/(6EI) | 8.85 mm | 8.82 mm | −0.03 mm | −0.4 % | ±5 % |
| <!--v:aero.rocket-cd-->Model rocket Cd (OpenRocket class) | 0.5–0.7 | 0.64 | — | in range | 0.4–0.8 |
| <!--v:aero.plate-model-->The falling plate's quasi-steady model with its own coefficients (2005b: C_T 1.2, C_R π, A 1.4, B 1.0, μ 0.2), an endless strip: I* = 1.1 / 1.4 | flutters / tumbles | ±87° / 16 turns in 4 s | — | — | definition |
| <!--v:aero.plate-flutter-->An aluminium plate falling in water, 19 cm × 0.81 mm, 14 times as wide as thick (Andersen et al. 2005a, table 1): mean speed sideways / down, rotation | 19.8 / 9.0 cm/s, 6.8 rad/s | 21.1 / 8.0 cm/s, 9.2 rad/s | — | +6 % / −11 %, +35 % | speeds ±20 %, rotation −20…+60 % |
| <!--v:aero.plate-tumble-->The same plate 8 times as wide, released at 60°: tumbling, mean speed sideways and rotation | 15.9 cm/s, 14.5 rad/s | tumbles; 12.1 cm/s, 25.6 rad/s | — | −24 %, +77 % | tumbles; sideways ±30 %, rotation ×1–2 |
| <!--v:aero.a4-->An A4 sheet (80 g/m²), 1.5 m: the time to land / at the terminal speed of a sheet falling flat (C_D 1.19) | ≥ 1.43 s | 1.62 s; rocks by up to 19° | — | — | 1.43–3 s |

Past the stall the lift falls onto a line almost independent of Re (the separated flow's, ≈ 0.054 per degree); the fall takes less than a degree at Re 1.6·10⁵ and spreads over a few degrees at 10⁶. The model takes both from the table (`LeadingEdgeStall`), so a model plane stalling at low speed loses most of its lift at once, as a real one does.

The induced drag above elliptic loading is the rectangular wing's real span efficiency (e 0.95) and the section drag rising with α. Every wing used one e = 0.85 before; a rectangular AR 6 wing had 12 % too much induced drag.

**Stall of a finite wing, along its span** (the lifting line, each strip on its section polar, nonlinear): `AeroFiniteWingStallTests`.

| Measurement | Reference | Simulation | Acceptance |
| --- | --- | --- | --- |
| <!--v:aero.finite-clmax-->An unswept rectangular NACA 0012 wing's C_L,max over its section's c_l,max: AR 6 / 8 (Raymer, eq. 12.15, from wind-tunnel data) | ≈ 0.9 | 0.912 / 0.927 | 0.82–0.98 |
| <!--v:aero.finite-stall-angle-->The wing stalls later than its section (by the induced angle): stall angle, section 10.9° | > 10.9° | 12.5 / 12.0° | larger |
| <!--v:aero.first-stall-->Where stall starts, in % of the half-span: rectangular / taper 0.25 (Anderson, Fundamentals of Aerodynamics 5.3, tufts and flow visualisation) | root / near the tips | 5 % / 80 % | < 35 % / > 50 % |
| <!--v:aero.post-stall-->Past the stall (+4°): C_L and the stalled share of the span | falls, grows | 0.823 → 0.434; 12 % → 82 % | — |

**Test, source, conditions and validity:** `AeroWingTests`, `AeroFiniteWingStallTests`, `AirfoilValidationTests`, `FlexWingTests`, `PlateAeroTests` and the flight tests. References: Andersen, Pesavento and Wang 2005 (J. Fluid Mech. 541: falling plates measured and their quasi-steady model), Prandtl's lifting-line theory and Glauert's series solution, the NACA 0012 tables of Sheldahl and Klimas 1981 (SAND80-2114). Conditions: aspect ratio, angle of attack and Reynolds number in the rows. Validity: Re 8·10⁴–2·10⁶ and 0–90° (what the table covers); the Limits and validation part of [Aerodynamics](../physics/04-aerodynamics.md).

## 5. Flow (CFD, lattice Boltzmann)

The flow solver runs at the real Reynolds number with a regularized collision and Smagorinsky LES. On curved walls it uses the true wall position (Bouzidi, a second-order boundary). The inlet is a velocity boundary that delivers the exact flow rate; the sides are open at ambient pressure.

| Measurement | Reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:cfd.poiseuille-->Channel flow (Poiseuille) u_max | 1.0837·10⁻³ | 1.0770·10⁻³ | −0.0067·10⁻³ | −0.6 % | ±1 % |
| <!--v:cfd.st1-cd-->Cylinder, Schäfer–Turek 2D-1 (Re 20) Cd | 5.5795 | 5.629 | +0.0493 | +0.9 % | ±2 % |
| <!--v:cfd.st1-cl-->Same, lift Cl | 0.0106 | 0.0101 | −0.0005 | −5 % | 0.005–0.016 |
| <!--v:cfd.st2-st-->Cylinder, Schäfer–Turek 2D-2 (Re 100) Strouhal | 0.300 | 0.2996 | −0.0004 | −0.12 % | ±5 % |
| <!--v:cfd.st2-cd-->Same, peak Cd | 3.23 | 3.343 | +0.113 | +3.5 % | ±5 % |
| <!--v:cfd.st2-cl-->Same, peak Cl | 1.00 | 0.972 | −0.028 | −2.8 % | 0.8–1.1 |
| <!--v:cfd.fsi1-tip-->A flexible bar behind a cylinder, Turek–Hron FSI1 (the cylinder 20 cells): how far its tip lifts (0.817 mm on a grid twice as fine) | 0.821 mm | 0.708 mm | −0.113 mm | −13.80 % | −20 / +10 % |
| <!--v:cfd.fsi1-lift-->The same, the lift of the cylinder and the bar | 0.764 N/m | 0.790 N/m | +0.027 N/m | +3.49 % | ±5 % |
| <!--v:cfd.sphere100-->Sphere Re 100, Cd (Schiller–Naumann) | 1.092 | 1.182 | +0.091 | +8.3 % | −8 / +10 % |
| <!--v:cfd.sphere20-->Sphere Re 20, Cd (Schiller–Naumann) | 2.610 | 2.906 | +0.296 | +11.3 % | −8 / +15 % |
| <!--v:cfd.cube-->Cube face-on, Re 10⁵ (real Re, LES), Cd | ≈1.05 (Hoerner) | 1.053 | — | +0.3 % | ±15 % |

Most of the sphere's remaining deviation comes from the finite domain: at low Re a sphere disturbs the flow far out. At Re 20 widening the domain from 4 to 8 and 18 diameters brings it from +11.5 % to +6.6 % and +5.1 %, and finer cells change nothing (2.775 on 10 cells a diameter, 2.774 on 20). At Re 100 the cells count too: in a domain of 8 diameters +8.8 % on 10 cells a diameter, +4.3 % on 16, +2.6 % on 24. The standard drag curve (Schiller–Naumann) itself is within ±5 % of measurements.

**As the grid gets finer:** the solver converges at second order; halving the cell size cuts the deviation to about a quarter. Measurements on finer grids than the tests use:

| Measurement | Coarse grid | Fine grid |
| --- | --- | --- |
| DFG 2D-1 Cd (20 → 40 cells per diameter) | +0.80 % | +0.20 % |
| DFG 2D-2 Strouhal / peak Cd / peak Cl (20 → 40) | −0.03 % / +3.3 % / −3.4 % | +0.27 % / +1.8 % / −1.6 % |
| Cube Re 10⁵ Cd (12 → 16 → 20 cells per side) | +0.3 % / −2.7 % | −1.7 % |

**Before and after** (this release's flow improvements):

| Measurement | Before | Now |
| --- | --- | --- |
| Sphere Re 20, Cd deviation | +30 % | +11 % |
| Cylinder Re 100 | Strouhal +21 % in a confined domain | −0.03 % on the DFG benchmark |
| Flow rate delivered by a channel inlet | 93 % | 100 % |
| Flow at Re 10⁵ | lowered to Re 1500 on the grid | real Re (τ0 − ½ ≈ 2·10⁻⁵) |

**The 3D flow analysis in the app** prints how far to trust each result: the real Reynolds number, the cell size, the blockage ratio, whether the boundary layer is resolved (y+), whether the force settled, and the **grid uncertainty (GCI)** from solving the first instant again on a second grid. When the boundary layer is thinner than a cell, skin friction is under-resolved; the pressure drag of sharp-edged bluff bodies (a box, a car body) is still valid.

**The real air in a render (over time, moving walls):**

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:cfd.block-fall-->40 × 30 × 20 mm block falling for 0.2 s, force of the air on it (½ρv²·Cd·A, Cd 1.05) | 2.91 mN | 2.67 mN | −0.24 mN | −8 % | ±40 % |
| <!--v:cfd.floor-->A floor's drag on the air over it, Re_x = 26,400: a long flat plate's coefficient (0.0592·Re_x^(−1/5)) | 0.0077 | 0.0080 | +0.0003 | +4 % | −30 / +40 % |
| <!--v:cfd.in-cells-->A cube in the wind (8 cells a side, Re 100) with its faces right through the cells' middles: its C_d with them between the cells | 1.50 | 1.56 | +0.06 | +4 % | ±5 % |
| <!--v:cfd.crossing-->A cube crossing the cells of still air (16 cells a side, Re 10,000): its C_d standing in the same wind | 1.03 | 1.06 | +0.03 | +3 % | ±8 % |
| <!--v:cfd.render-moving-->A 60 mm cube going through still air at 2.65 m/s, in a render: the force on it standing in a 2.65 m/s wind | 15.18 mN | 14.30 mN | −0.88 mN | −6 % | ±8 % |
| <!--v:cfd.render-cube-->A 50 mm cube fixed in a 5 m/s wind, in a render: ½ρv²·Cd·A, Cd 1.05 (Hoerner) | 39.4 mN | 40.6 mN | +1.2 mN | +3 % | −15 / +25 % |
| <!--v:cfd.still-->Part resting on the floor in a world without wind: air flow | none | none | — | — | no flow frame at all |
| <!--v:cfd.prop-ground-->55 mm propeller, its disc 61 mm (≈1.1 diameters) over the floor: the speed through the disc, actuator-disc theory's v_i (its slipstream strikes the floor and is drawn back toward the disc) | 6.20 m/s | 6.94 m/s | +0.75 m/s | +12 % | −50 / +60 %, stable |

While the block falls, the cell is 3.3 mm and the flow is still developing (the body accelerates). The previous release blew a 2 m/s "test speed" at an assembly standing still; now the air comes only from the wind and from the parts' own motion.

**Other shapes at high Reynolds numbers, a rotating geometry, local refinement** (`CfdHighReynoldsTests`):

| Measurement | Reference (wind tunnel / solution) | Simulation | Relative error | Acceptance |
| --- | --- | --- | --- | --- |
| <!--v:cfd.sphere1e5-->Sphere Re 10⁵, Cd, 20 cells across (+33 % on 14, +3 % on 40) | 0.47 (Achenbach 1972) | 0.520 | +10.6 % | −5 / +25 % |
| <!--v:cfd.cylinder1e4-->Long cylinder Re 10⁴, Cd, 14 cells across (+7 % on 28), periodic in z | 1.15 (Roshko 1961, Norberg 2003) | 1.312 | +14.1 % | −15 / +25 % |
| <!--v:cfd.plate-->Square flat plate face-on, Re 10⁵, Cd, 14 cells along its side | 1.17 (Hoerner) | 1.102 | −5.8 % | ±15 % |
| <!--v:cfd.magnus-->Spinning cylinder (Magnus), Re 100, spin ratio ωR/U = 1: C_L / C_D | 2.488 / 1.108 (Kang, Choi and Lee 1999) | 2.647 / 1.169 | +6.4 / +5.5 % | ±10 / ±12 % |
| <!--v:cfd.nest-->Local refinement: sphere Re 100 on a coarse grid (6 cells across) alone / with a fine box nested around it (12 across) | 1.092 (Schiller–Naumann) | 1.419 / 1.165 | +29.9 / +6.7 % | nested ±8 %; 22 % of a uniformly fine grid's cells |

A body that separates at sharp edges (the plate, the cube) is right within a tenth on 14 cells; a smooth one (the sphere) separates too early on a coarse grid and drags too much: +33 % on 14 cells, +12 % on 20. Local refinement gives it those cells only around the body. The cylinder's shedding frequency (Strouhal 0.20) is not resolved on 14 cells: the lift's spectrum peaks anywhere from 0.10 to 0.29; the test holds only the drag. In the Magnus run the absorbing layer at the sides takes up the circulation's sideways flow (without it the run blew up after 3600 steps).

**A car-like body, a measured limit** (`AhmedBodyTests`): the Ahmed body (1044 × 389 × 288 mm, front edges rounded at 100 mm, square back, 50 mm over the ground) at the tunnel's Re 4.3·10⁶, 10 cells high over a free-slip ground. The solver stays stable at that Reynolds number, but its rounded nose is a few cells across and, with no wall model, its boundary layer is not resolved: it drags about three times the tunnel's (0.97 on 16 cells). A resting no-slip floor or an open bottom ran away at this Reynolds number.

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:cfd.ahmed-->Ahmed body, square back, Cd (Ahmed, Ramm and Faltin 1984) | 0.25 | 0.70 | +0.45 | +181 % | measured limit: ×1 … ×4, stable |

**3D air, both ways** (`WorldAir3DTests`): a part with the "air3d" component flies in the world in its own flow box; the air's force and moment on each of its pieces are given back to it, to each piece of a flexible part on its own.

| Measurement | Reference | Simulation | Relative error | Acceptance |
| --- | --- | --- | --- | --- |
| <!--v:air3d.moving-->A 60 mm cube going through still air at 3 m/s (160 cells): the force on it standing in a 3 m/s wind | 17.9 mN | 17.6 mN | −1 % | ±6 % |
| <!--v:air3d.ball-->100 mm ball in a 5 m/s wind, in the box as it comes (Cd 0.47) | 54.6 mN | 71.7 mN | +31 % | −15 / +40 % |
| <!--v:air3d.wind-->60 mm cube in a 3 m/s wind, the air's push (½ρv²·Cd·A, Cd 1.05) | 0.0201 N | 0.0181 N | −9.9 % | ±30 % |
| <!--v:air3d.fall-->A 2 g 60 mm cube falling face-down in still air: its speed at 1.2 s (the terminal speed for Cd 1.05) | 2.961 m/s | 2.941 m/s | −0.7 % | −10 / +20 % |
| <!--v:air3d.fall-force-->The same, the air's force at terminal speed / its weight | 0.0196 N | 0.0204 N | +4 % | ±20 % |
| <!--v:air3d.strip-->A clamped rubber strip (200 × 40 × 12 mm) in a 10 m/s updraft: its tip's rise / a uniformly loaded cantilever under the measured air force | 20.70 mm | 20.33 mm | −1.8 % | ±40 % |


**Test, source, conditions and validity:** `CfdValidationTests`, `CfdHighReynoldsTests`, `WorldAir3DTests`. References: Poiseuille flow, the DFG benchmark of Schäfer and Turek (2D-1, 2D-2), the Schiller–Naumann drag curve, Hoerner's cube data. Conditions: the Reynolds number in the rows, 20 cells across the cylinder (40 in the grid table), an inlet speed that gives the exact flow rate. Validity: low Mach number (incompressible flow); in thin boundary layers the skin friction is under-resolved (the y+ note).

## 6. Liquids (particle fluid)

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:liq.wall-force-->Force of 6 cm of still water on a side wall (ρgD²L/2) | 1.0576 N | 1.0531 N | −0.0044 N | −0.4 % | ±5 % |
| <!--v:liq.slosh-->A column of water let go in one half of a closed tank, 60 s: particles / mass / interior density / its surface at rest (its volume over the floor 30.0 mm) | conserved | 3000 / 3000; exact; 0.00 % at most; 29.2 mm | — | −2.6 % | 0 / 0 / ±1 % / ±3 % |
| <!--v:liq.slosh-period-->50 mm of water (2 mm particles) in a 100 × 20 mm glass tank, its first sloshing mode: the period (ω² = g·k·tanh(kH), k = π/L) | 374 ms | 375 ms | +1 ms | +0.3 % | ±3 % |
| <!--v:liq.slosh-damping-->The same sloshing's damping, as a share of critical (theory: the boundary layers, √(2νω)/W, and the edge's hold on the glass, 4·f·∮η·dl) | 2.8 % | 2.6 % | — | — | ±30 % |
| <!--v:liq.slosh-shallow-->16 mm of water (2 mm particles) in a 63 × 20 mm glass tank: its sloshing's damping, as a share of critical (theory: the boundary layers and the edge's hold on the glass) | 4.8 % | 5.9 % | — | — | ±30 % |
| <!--v:liq.puddle-->0.7 mL of water lying on PLA in 0.75 mm particles, its edge holding nothing: how deep its middle is (Young and Laplace's drop of its volume, meeting the floor at 75°) | 3.14 mm | 3.22 mm | +0.08 mm | +3 % | ±5 % |
| <!--v:liq.puddle-ptfe-->The same on PTFE (110°) | 4.14 mm | 4.16 mm | +0.02 mm | ≈0 % | ±5 % |
| <!--v:liq.drop-slides-->A drop of water on a PLA plate in 0.5 mm particles, the plate slowly tilted: the tilt it slides at (Furmidge, m·g·sin α = σ·w·(cos θr − cos θa)) | 30.0° | 31.0° | +1.0° | +3 % | sin: 0.8–1.35 |
| <!--v:liq.drop-slides-ptfe-->The same drop on PTFE | 11.3° | 10.7° | −0.5° | −5 % | sin: 0.8–1.35 |
| <!--v:liq.edge-fed-->A puddle of water fed on PLA: what a metre of its spreading edge holds with (σ·(cos θr − cos θa)/2) | 18.6 mN/m | 12.0 mN/m | −6.5 mN/m | −35 % | 0.45–1.15 times |
| <!--v:liq.edge-dries-->The same puddle drying: what its receding edge holds with | 18.6 mN/m | 15.8 mN/m | −2.8 mN/m | −15 % | 0.65–1.15 times |
| <!--v:liq.two-pressure-->15 mm of oil on 20 mm of water in 2.5 mm particles: the pressure on their floor (ρ₁·g·h₁ + ρ₂·g·h₂) | 331.1 Pa | 331.0 Pa | −0.1 Pa | ≈0 % | ±1 % |
| <!--v:liq.two-sway-->Ethanol on water in a closed tank, 3.3 mm particles: how fast the face between them sways (ω² = g·k·(ρ₁ − ρ₂)/(ρ₁·coth kh₁ + ρ₂·coth kh₂), less what the layers at the walls take) | 6.94 rad/s | 6.54 rad/s | −0.40 rad/s | −5.8 % | −9 / +3 % |
| <!--v:liq.two-tap-->A tap gives 12 mL into a glass that holds 57: how deep the two stand (by their volume) | 24.2 mm | 24.4 mm | +0.2 mm | +0.8 % | −4 / +5 % |
| <!--v:liq.two-heat-->12 mm of 70 °C oil on 12 mm of 20 °C water, 1 s: the heat the water takes (a film of each in series, 174 W/m²K, over the tank's 16 cm²) | 13.4 J | 13.0 J | −0.3 J | −3 % | 0.8–1.5 times |
| <!--v:liq.spin-->36 mm of water (3 mm particles) in a 72 × 72 mm tank turning at 12 rad/s: the water's rate over the tank's; its surface's curve over Ω²/2g | 1; 1 | 0.979; 0.96 | — | −2.1 %; −4 % | 0.96 … 1.02; ±10 % |
| <!--v:liq.sinks-honey-->Honey between two plates 3 mm apart, six particles across, let go: the speed it sinks at after 12–24 ms (a duct's flow setting in) | 0.8 mm/s | 0.8 mm/s | 0 mm/s | +5.5 % | ±15 % |
| <!--v:liq.sinks-glycerol-->Glycerol the same way, 2 mm apart | 2.1 mm/s | 2.3 mm/s | +0.1 mm/s | +5.6 % | ±15 % |
| <!--v:liq.sinks-oil-->Sunflower oil the same way, 1.5 mm apart | 22.0 mm/s | 24.6 mm/s | +2.6 mm/s | +11.9 % | ±15 % |
| <!--v:liq.column-->50 mm of still water (2 mm particles): its interior density over its own; its level over that of the water it holds | 1; 1 | 1.000; 1.000 | — | 0 %; 0 % | ±0.2 %; ±1 % |
| <!--v:liq.rock-->A closed tank rocked ±10 mm at 1 Hz for 60 s (8 mm particles): particles / interior density / its surface once still (24.0 mm) | conserved | 300 / 300; 0.01 % at most; 23.7 mm | — | −1.3 % | 0 / ±1 % / ±3 % |
| <!--v:liq.wall-map-->The same wall's pressure map: its cells together / the wall's force; pressure at 8 / 16 / 24 / 32 / 39 mm (ρ·g·d 510 / 431 / 354 / 277 / 204 Pa) | the wall's; ρ·g·d | 1.0561 / 1.0531 N; 522 / 462 / 381 / 303 / 225 Pa | — | 0; +1 / +4 / +3 / +4 / +5 % | exact; ±15 % |
| <!--v:liq.glass-load-->A glass with 3 cm of water: the pressure map's upward push / the water's weight; the floor's mean pressure (ρ·g·H 294 Pa) | 0.944 N; 294 Pa | 0.944 N; 299 Pa | 0 N; +5 Pa | 0 %; +1.8 % | ±1 %; ±10 % |
| <!--v:liq.glass-floor-->The same glass: the floor's pressure in its middle (r < 10 mm) and at its rim against the wall (r > 25 mm) | 294 Pa; 294 Pa | 299 Pa; 307 Pa | +5 Pa; +13 Pa | +1.8 %; +4.4 % | ±8 %; ±8 % |
| <!--v:liq.density-->Interior density of still water | 998.2 kg/m³ | 998.3 kg/m³ | +0.1 kg/m³ | +0.01 % | ±1 % |
| <!--v:liq.compression-->Largest compression | 0 | 0.33 % | — | — | 3 % |
| <!--v:liq.free-tank-->Weight of the water carried by a free container | 1.6922 N | 1.6922 N | 0 N | ≈0 % | ±3 % |
| <!--v:liq.centre-of-pressure-->6 cm of still water in a 6 × 6 cm tank: the height its push on a side wall acts at (a third of its depth) | 20.00 mm | 19.73 mm | −0.27 mm | −1.4 % | ±2 mm |
| <!--v:liq.start-mass-->Mass of the water in the glass when the world starts (ρV, at the room's 25 °C: ρ 997.05 kg/m³) | 192.45 g | 192.45 g | 0 g | ≈0 % | ±0.01 % |
| <!--v:liquid.section-total-->A tap pours 30 mL into a glass through a measuring section: the mass that crossed it against what the tap gave | 29.96 g | 29.96 g | 0 g | ≈0 % | ±2 % |
| <!--v:liquid.glass-holds-->The same: the mass the glass holds | 29.96 g | 29.96 g | 0 g | ≈0 % | −3 % … 0 |
| <!--v:liq.start-rest-->Water in the glass 0.2 s after the start: rms speed / compression | 0 / 0 | 13.5 mm/s / 0.65 % | — | — | < 30 mm/s / < 2 % |
| <!--v:liquid.source-2-->A 6 mL source (60 °C water, a tap's face 20 × 20 mm) at 2 mm particles: volume given | 6.000 mL | 5.999 mL | −0.001 mL | −0.02 % | ±½ particle |
| <!--v:liquid.source-3-->The same at 3 mm particles | 6.000 mL | 5.989 mL | −0.011 mL | −0.19 % | ±½ particle |
| <!--v:liquid.source-4-->The same at 4 mm particles | 6.000 mL | 5.976 mL | −0.024 mL | −0.39 % | ±½ particle |
| <!--v:liquid.narrow-press-->Water of 4 mm particles in a narrow press with legs of 48 and 20 mm, a piston in each: how far the small one stands over the big one by their weights, after 2.5 s | 17.9 mm | 18.0 mm | +0.1 mm | ≈0 % | ±4 mm |
| <!--v:liquid.capillary-glass-->Two glass legs of 3 and 9 mm joined below, 0.5 mm particles: how far apart their levels stand, 2σ·cosθ/(ρg)·(1/d₁ − 1/d₂) (the mean of let go level and from 6 mm up) | 3.00 mm | 3.03 mm | +0.03 mm | +1 % | ±0.4 mm |
| <!--v:liquid.capillary-ptfe-->The same in PTFE legs | −1.13 mm | −1.05 mm | +0.08 mm | +7 % | ±0.4 mm |
| <!--v:liquid.drop-swing-->A weightless water drop 5 mm in radius let go 15 % stretched: its swing's period (Rayleigh) | 92 ms | 90 ms | −2 ms | −2 % | goes round; 0.9–1.1 of it |
| <!--v:liquid.source-flow-->A 1 L/min tap: its flow as measured over its window (ten of its layers) while it pours | 1.0000 L/min | 1.0002 L/min | +0.0002 L/min | +0.02 % | ±10 % |
| <!--v:liq.pour-->Glass of water template: water poured into the bowl (ESP32 + SG90) | — | 94 % | — | — | > 60 % |
| <!--v:liq.dam-break-->Dam break, front x/a (Martin & Moyce 1952), T = 0.84 … 2.98 | 1.22 … 3.67 | 1.25 … 3.82 | — | +2.3 … +8.7 % | ±12 % |
| <!--v:liq.surface-tension-->Surface tension with temperature: water at 0 / 20 / 50 / 80 / 100 °C (IAPWS); ethanol at 50 °C (Vázquez et al. 1995); a pool of water kept at 80 °C in the solver | 75.65 / 72.74 / 67.94 / 62.67 / 58.91 mN/m; 19.89 mN/m; ×0.8616 | within 0.1 %; 19.80 mN/m; ×0.8617 | — | ≤ 0.1 %; −0.4 %; +0.01 % | ±0.2 %; ±1 %; ±1 % |
| A 20 mm steel block let go into a glass of water, eight nudged runs: the water's highest / the fastest particle | in the glass (< 120 mm) | 74–99 mm / 2.7–9.8 m/s | — | — | < 120 mm / < 10 m/s |
| Precise render, glass of water: particles / mass / largest compression | — / 192.45 g / 0 | 41 760 / 192.45 g / 0.01 % | — | — | tolerance 0.2 % |
| <!--v:liq.viscosity-->Viscosity with temperature (CRC): water at 80 °C / glycerol at 40 °C | 0.355 mPa·s / 0.284 Pa·s | 0.355 mPa·s / 0.284 Pa·s | — | +0.02 / +0.1 % | ±2 / ±3 % |
| <!--v:liq.honey-->Honey held at 40 °C, the viscosity its solver runs with (over its 20 °C one) | ~0.1 | 0.0951 | — | — | 0.08–0.12 |
| <!--v:liq.block-cools-->A 20 mm steel cube at 80 °C dropped into 20 °C water: cooling in 2 s, in water / in air (water ~500 W/m²K) | — | 4.193 K / 0.103 K | — | ×41 | > ×15 |
| <!--v:liq.evaporation-->Evaporation off 1 m² of water (Shah 2012, a correlation of measured pools), room at 20 °C and 50 %: water at 25 / 40 / 60 / 80 °C | 0.161 / 0.745 / 2.985 / 11.16 kg/h | 0.169 / 0.795 / 3.198 / 11.09 kg/h | +0.008 / +0.050 / +0.213 / −0.07 kg/h | +5.0 / +6.7 / +7.1 / −0.6 % | ±15 % |
| <!--v:liq.boiling-point-->Boiling point (steam tables): water at sea level / at 2000 m, ethanol | 100.00 / 93.4 / 78.37 °C | 99.997 / 93.36 / 78.32 °C | −0.003 / −0.04 / −0.05 °C | — | ±0.3 °C |
| <!--v:liq.latent-->Water's latent heat (steam tables) at 20 / 60 °C | 2.454 / 2.359 MJ/kg | 2.488 / 2.377 MJ/kg | +0.034 / +0.018 MJ/kg | +1.4 / +0.8 % | ±2 % |
| <!--v:liq.evaporation-share-->A glass of 80 °C water, room at 20 °C and 50 %: share of the heat it gives the air that goes by evaporating | — | 66 % | — | — | 50–90 % |
| <!--v:liq.block-glass-->A 20 mm steel block let go in a glass of water: its bounce on the floor / fastest water / highest water (glass 100 mm) | stays in the glass | 0.0 mm / 1.7 m/s / 98 mm (the median of four runs nudged by 10⁻⁷ m) | — | — | each < 1 mm / each < 5 m/s / all of it in the glass but for a drop or two |
| <!--v:liq.hull-draft-->A hollow 100 × 60 × 40 mm PLA hull carrying 100 g, in a tank (5 mm particles): draft (Archimedes m / ρLB) | 24.09 mm | 24.28 mm | +0.2 mm | +0.8 % | ±1 mm |
| <!--v:liq.on-the-floor-->A stone block (30 × 30 × 20 mm, 2500 kg/m³) on the floor of a tank of water, 4.5 mm particles: what it bears on the floor with, of its weight (Archimedes) | 0.601 | 0.578 | −0.022 | −3.71 % | ±0.1 |
| <!--v:liq.ball-honey-->A 20 mm ball (2500 kg/m³) sinking in honey in an 80 mm glass, 4.5 mm particles: its speed (Stokes, Faxén for the glass's wall) | 11.9 mm/s | 12.4 mm/s | +0.5 mm/s | +4.3 % | ±10 % |
| <!--v:liq.tap-tray-->A tap 150 mm up (1.5 L/min) running into a tray: what it pushes the tray with (ρQv + the weight of the water it holds) | 99.7 mN | 101.2 mN | +1.5 mN | +1.5 % | ±5 % |
| <!--v:liq.ball-light-->A light 20 mm ball (100 kg/m³) let go under water, 4 mm particles: its speed after 10 ms; how far it is up after 40 ms (added mass, Cd 0.5). After the start the water is too thick for a ball this small | 0.140 m/s; 10.3 mm | 0.142 m/s; 7.4 mm | — | +2 %; −28 % | −15 / +10 %; −40 / +5 % |
| <!--v:liq.hull-tip-->The same hull tipped 10°, 1.2 s (7 mm particles): load on its floor / on a 60 mm post | rights itself / capsizes | 0.2° / 116° | — | — | < 4° / > 45° |
| <!--v:water.hull-draft-->The same hull in open water (a lake, no particles): its draft against m/(ρ·L·B) | 24.09 mm | 24.09 mm | 0 mm | ≈0 % | ±2 % |
| <!--v:water.barge-gm-->The same barge upright: its metacentric height about its long axis (KB + B²/(12T) − KG) | 125.00 mm | 125.00 mm | 0 mm | ≈0 % | ±1 % |
| <!--v:pipe.turbulent-->Water through 100 m of 50 mm steel pipe (ε 0.045 mm) under a 10 m head: its discharge (Swamee–Jain's explicit form, within 2 % of Colebrook's) | 4.174 L/s | 4.174 L/s | 0 L/s | ≈0 % | ±2 % |
| <!--v:water.sea-hs-->An irregular sea from a JONSWAP spectrum (Hs 100 mm, Tp 1.2 s, γ 3.3, 128 waves) in water 1 m deep: four times the standard deviation of ten minutes of its surface at a point | 100.0 mm | 99.0 mm | −1.0 mm | −1.0 % | ±3 % |
| <!--v:water.barge-gz-->The same barge heeled 15° about its long axis: its righting arm (a wall-sided hull's sin φ·(GM + ½·BM·tan²φ), its deck edge under past 18.4°) | 33.75 mm | 33.75 mm | 0 mm | ≈0 % | ±0.5 % |
| <!--v:water.barge-roll-->A 400 × 300 × 100 mm box barge at half the water's density, tipped 5° in open water: its roll period against 2π·√(I/(m·g·GM)) | 0.5180 s | 0.5176 s | −0.0004 s | −0.1 % | ±5 % |
| <!--v:water.buoy-heave-->A 100 mm sphere at half the water's density in 40 mm Airy waves 3 m long: its heave at their frequency: with the surface, as the water in its place, by (K − (m + mₐ)·ω²·e^(−3kR/8))/(K − (m + mₐ)·ω²) | 40.17 mm | 39.97 mm | −0.21 mm | −0.5 % | ±1 % |
| <!--v:liq.orifice-->Draining through a 16 mm slot at a tank's floor (Torricelli): discharge coefficient Cd at 4 / 5.3 particles across, and towards finer | 0.61 (sharp-edged) | 0.565 / 0.578 → 0.615 | — | +1 % | 0.58 … 0.66 |
| <!--v:liq.gap-->A gap narrower than a particle, 4 mm particles, 0.5 s: 2 mm / 3 mm (real water runs through 3 mm at 0.61 of Torricelli's) | holds; ≤ 653 | 0; 316 of 4200 out | — | — | ≤ 1 %; ≤ Torricelli |
| <!--v:liq.underwater-prop-->An 8520 motor and a 55 mm propeller under water in a tank (1S LiPo), 0.4 s: the density of the disc's medium (over the air's) and the water's speed along the jet ahead of / at / behind the disc (an actuator disc: it speeds up, of the order of v_i = √(T/(2ρA)); the jet meets the motor right behind and the floor 0.7 diameters below); its speed against in air | ×815; v_i 0.304 m/s | ×814; 0.041 / 0.083 / 0.231 m/s; 1270 / 25785 rpm | — | — | 1 %; rising, 0.3–2·v_i; under a fifth of the air's |
| <!--v:vap.mist-->Steam over a 95 °C glass, room at 20 °C and 50 %: densest mist (the peak of saturated air's mixing line with the room's, latent heat included; a third steam) | 10.1 g/m³ | 8.9 g/m³ | −1.2 g/m³ | −12 % | ±15 % |
| <!--v:vap.plume-->A column of air rising off a heated disc (buoyancy flux 2·10⁻³ m⁴/s³), 0.8 m over it: its half width and speed, Morton, Taylor and Turner's equations followed from 0.34 m up with the entrainment measured in plumes (α 0.11; 0.10–0.12) | 127 mm; 0.301 m/s | 122 mm; 0.310 m/s (α 0.101) | — | −4.4 %; +3.0 % | ±10 % |
| <!--v:vap.thermal-->A ball of warm air 40 mm in radius let go: how it widens as it climbs, dr/dz (Scorer and after); how evenly its height's square grows with time (R²) | 0.2–0.35; 1 | 0.26; 1.000 | — | — | 0.18–0.36; > 0.99 |
| <!--v:vap.conserved-->Vapour conserved: evaporated = in the air + mist + mixed into the room + condensed | 0.023 g | 0.023 g (what is under a 3 mm puff waits) | — | ≈0 % | ±2 % |
| <!--v:vap.lid-latent-->A cold steel lid over water boiled by a 900 °C stone, 3 s: warming from the latent heat / the extra warming of the lid's mean (sensible heat too; where the steam meets it is far warmer) | 14.95 K | 16.12 K | — | — | ≥ 80 % of it |
| Drop mass (Tate, 2π·l_c·σ·0.6/g) / spacing (Rayleigh–Taylor 2π√2·l_c), water | 75 mg / 24 mm | 75 mg / 24 mm | — | — | definition |
| Furmidge's threshold, water on steel (advancing / receding angle 79 / 60°): the drop that slides on a wall / the tilt at which it runs before Tate's mass (75 mg) | 7 mg / 12° | 7 mg / 12° | — | — | definition |
| <!--v:vap.dew-latent-->A 60 mm steel block at 5 °C, 25 °C room at 60 %, 10 s: the dew's latent heat / its extra warming over its twin in a dry room (6.9 mg of dew) | equal | 18.99 / 18.93 J | −0.07 J | −0.3 % | ±10 % |
| <!--v:vap.dew-dries-->The same block warmed to 40 °C: the dew dried in 5 s (a 10 µm film's time constant ~64 s under still air's ~4.6 W/m²K) | 7.5 % | 8.1 % | +0.6 % | — | ≥ 5 % |
| <!--v:vap.dew-point-->The dew point, 25 °C room at 60 % (Magnus–Sonntag: a = 17.62, b = 243.12 °C); a block 0.3 K under it gathers dew, one 0.3 K over it none | 16.693 °C | 16.713 °C | +0.020 K | — | ±0.05 K |
| <!--v:vap.dew-rate-->The same 5 °C block's first dew rate (the heat–mass analogy over its five faces in the air, at the same partial pressure, with Churchill and Chu's still-air h over the 60 mm block and a cube's share at rest) | 0.753 mg/s | 0.753 mg/s | +0.001 mg/s | ≈0 % | ±5 % |
| <!--v:vap.frost-->Frost: the same block at −10 °C, 10 s: its first rate against the analogy over ice (Buck's vapour pressure over ice); all of it ice; the heat it takes against its dry twin, the sublimation's (vapour's and ice's latent heat) | 1.523 mg/s; all; 44.11 J | 1.524 mg/s; 15.21 of 15.21 mg; 43.99 J | +0.001; 0; −0.12 J | 0 %; 0 %; −0.3 % | ±5 %; ±0.1 %; ±10 % |
| <!--v:vap.frost-melts-->A −1 °C steel plate (30 × 30 × 2 mm) in a 30 °C room at 90 %: frosts over, then warms past 0 °C; its frost melts to water, none lost | frost 0 past 0 °C; water = gathered | 1.17 mg of frost before, 0 after; 2.09 mg of water for 2.09 gathered | 0 mg | 0 % | ±0.1 % |
| <!--v:vap.lid-pressure-->A glass of 95 °C water heated by a 900 °C steel cube, under a steel lid resting on its rim: a 0.226 kg lid lifts at its weight over the headspace's area and rattles; a 5 kg lid holds the pressure, and the water boils at it (Antoine); a lid held 5 mm over the rim | 676 Pa; boils at 102.86 °C for 11.3 kPa; no pressure | 1127 Pa, 36 lifts in 2 s; 102.86 °C; 0 Pa | +451 Pa; 0 | +67 % (the vapour gathers each 50 ms thermal step, up to 465 Pa a step); 0 % | −5 % / + one step's rise; ±0.01 °C; 0 |
| <!--v:vap.headspace-->A glass of 40 °C water 85 mm down, room 40 °C at 50 %, 30 s: open, its evaporation (between its column's pure diffusion, ~26 µg/s, and a bare surface, several hundred); covered, what its headspace holds against $`1 - e^{-30/\tau}`$, τ what it can hold over the rate it started at (94.8 µg/s → 76 s) | 26–400 µg/s; 33 % | 94.9 µg/s; 30 % (2.13 / 7.12 mg) | —; −3 % | — | in between; 0.7–1.15 × |
| <!--v:vap.stone-->The steam template's steel stone landing on the floor of its glass under water: its fastest rise off the floor at a 0.5 ms / 0.125 ms substep, against off the dry glass | under a tenth of the dry | 0.000 / 0.000 m/s (dry 0.610) | — | — | < 0.061 m/s |
| A 20 mm steel block let go on the water of a glass: its bounce on the floor; how high the water it squeezes out climbs (glass 100 mm); in eight runs nudged by 10⁻⁷ m | little bounce; in the glass | 0.0 mm; 81 mm; in the eight runs 0–11 mm and 74–90 mm, four with no bounce | — | — | < 15 mm; < 100 mm |
| <!--v:film.disc-->A squeeze film: a 40 mm steel disc settling flat onto a floor through water from 0.3 mm, 1 s at 0.5 / 0.1 ms: its gap against Stefan's law, 1/h² − 1/h₀² = 4Wt / (3πμR⁴); its tilt; the film's heat against the fall's energy | 27.79 µm at 1 s; 0; equal | 27.77 / 27.79 µm, at most 0.46 % / 0.37 % off after 20 ms; 0.00 µrad; 131.712 / 131.712 µJ | −0.02 µm | ≤ 0.46 % | ±1 %; 1 µrad; ±2 % |
| <!--v:film.honey-->The same film round a 10 mm steel ball settling through honey (μ 10 Pa·s) from 0.5 mm: its gap against h₀·e^(−Wt / 6πμR²), 0.3 s | 38.38 µm | 38.17 µm, at most 0.6 % off | −0.22 µm | −0.6 % | ±1 % |
| <!--v:vap.lid-total-->60 °C water under a 10 °C lid, 6 s: the water's total at every step (glass, vapour, mist, film, dripped, mixed into the room, dried, waiting) | constant | 0.0000 µg off | 0 | 0 | 10⁻⁶ mg |
| <!--v:vap.sloped-lid-->A cold steel lid tilted 25° over water boiled by a 900 °C block, 8 s: the heaviest drop that stays away from the low edge (one its contact line does not hold runs there, Furmidge); the share of what condensed on the lid that ran there or dripped off | ≤ 26 mg | 22 mg; 80 % | — | — | +5 %; ≥ 35 % |
| Boiling water under a cold lid, five runs with the 600 °C heating block a billionth of a kelvin apart: condensed in 3 s / 12 s (the particles take other paths, the totals stay) | the same | 0.405–0.406 / 1.667–1.670 g | — | ±0.1 % | ±15 % |
| <!--v:vap.buoyancy-->Ethanol (20 °C) and water (60 °C) vapour, mean vertical speed after 0.5 s | sinks / rises | −0.009 / +0.081 m/s | — | — | < 0 / > 0.02 |

The water's speed just after the start comes from the glass rocking slightly on its unpowered servo in this test and from a few free-surface particles chattering (position-based fluids); at a render's 0.1 ms step the compression drops to 0.01 %.

Numerical methods usually run 5–10 % ahead of the dam-break experiment, whose gate was not removed at once. Details: [Liquids](../physics/07-liquids.md).

A small dish evaporates faster per square metre than a pool (its boundary layer is thinner); the table compares a square metre with Shah's pool data. The boiling point comes from Antoine's equation, the latent heat from Watson's relation.

**Test, source, conditions and validity:** `LiquidTests`, `UnderwaterPropellerTests` (a propeller under water), `SharedPhysicsTests` (the heat a liquid takes from the surface it wets, evaporation, boiling), `VapourTests` (steam, running condensate, dew), `SqueezeFilmTests`, `LiquidCouplingTests` (the squeeze film under a body landing in a liquid), `GoldenTraceTests` (traces recorded on Windows: every platform, and a world nudged by a billionth of a kelvin, stays on them). References: hydrostatic pressure and buoyancy, the dam-break experiment of Martin and Moyce 1952, Shah 2012 (pool evaporation), steam tables. Conditions: water 998.2 kg/m³, sizes in the rows. Validity: the Limits part of [Liquids](../physics/07-liquids.md).

## 7. Gas and rockets

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:gas.piston-swing-->Rüchardt's experiment: a 1 kg piston let go on 49 mm of air shut in under it in a 40 mm square bore, its swing's period (p·V^1.4 constant) | 88.9 ms | 88.5 ms | −0.4 ms | ≈0 % | ±3 % |
| <!--v:gas.piston-leak-->The same bore, a 0.1 kg piston with 0.2 mm of room round it going 40 mm down: the air under it leaves through that room | 381 ms | 379 ms | −3 ms | −1 % | ±5 % |
| <!--v:gas.blowdown-->Air tank blow-down, 0.5 s (adiabatic) | 4.671 bar | 4.709 bar | +0.038 bar | +0.8 % | −2 / +3 % |
| <!--v:gas.blowdown-2s-->Same tank, 2 s (between adiabatic and isothermal with wall heat transfer) | 1.563–2.121 bar | 1.818 bar | — | in range | must lie between |
| <!--v:gas.knsb-pressure-->KNSB motor chamber pressure | 2.26 MPa (steady) | 2.58 MPa | — | +14 % (start-up transient) | −20 / +25 % |
| <!--v:gas.knsb-isp-->KNSB specific impulse | 110–140 s (literature) | 136 s | — | in range | 100–165 s |

**Test, source, conditions and validity:** `GasPhysicsTests`, `RocketIgnitionTests`, `SolidRocketFlightTests`. References: the adiabatic and isothermal discharge of an ideal gas, published amateur-rocket data for KNSB propellant (a literature range). Conditions: tank volume, pressure and nozzle in the rows. Validity: the Validation part of [Gas and rockets](../physics/05-gas-and-rockets.md).

### Hydraulics

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:hyd.out-->Ø40/22 × 200 mm cylinder on a 10.8 L/min pump: out-stroke time (pump-limited, stroke / (Q / A)) | 1.384 s | 1.386 s | +0.002 s | +0.2 % | ±10 % |
| <!--v:hyd.back-->Same cylinder, back stroke (the rod side's area) | 0.965 s | 0.968 s | +0.003 s | +0.3 % | ±10 % |
| <!--v:hyd.force-->Force at the end stop (relief valve at full flow, 110 bar × A) | 13 823 N | 13 823 N | 0 | ≈0 % | −5 / +12 % |
| <!--v:hyd.end-stop-->The same load: overrun at the end stop; the reported position (200 mm stroke) | 0 / 200 mm | 0.000 mm / 200.00 mm | 0.000 mm | — | ≤ 0.5 mm / ≤ stroke |
| <!--v:hyd.pump-curve-->A 12 V liquid pump (240 L/h, 3 m) lifting water 0.5 m from a tank: its flow against the head it gives (H₀s² − (H₀/Q₀²)Q² = Δz + v²/2g); what it gives out in a second | 3.650 L/min at 0.473 m, 0.995 of its speed; 60.8 mL | 3.650 L/min; 61.0 mL | 0 | 0 %; +0.3 % | ±0.1 %; −15 / +5 % (whole layers) |
| <!--v:hyd.pump-loop-->The same pump circulating water between two tanks for 6 s, steady from 2 s (lifted 0.2 m over the second, back through a slot at the foot of the wall between them): the water's mass; what it drew less its heat and what it gave the water | conserved; 0 | 3100 particles, 0.60072 kg before and after; 0.00 mJ of 28.67 J | 0 | 0 %; 0.00000 % | exact; ≤ 0.5 % |

**Test, source, conditions and validity:** `HydraulicsTests`, `PumpTests`, `PumpLoopTests`. References: a fixed-displacement pump's flow (displacement × speed × volumetric efficiency), continuity (v = Q / A), force balance (F = p A). The network is solved quasi-statically: the sub-millisecond pressure waves of the oil's compressibility are not modelled.

## 8. Electrical, electromechanical, sensors

| Measurement | Theory / reference | Simulation | Absolute error | Relative error | Tolerance |
| --- | --- | --- | --- | --- | --- |
| <!--v:el.rc-->RC charge (1 kΩ, 1 µF, 5 V), largest difference from the exponential at the app's step | 0 | 5.21 mV | +5.21 mV | 0.10 % | 10 mV |
| <!--v:el.rl-->RL current (10 Ω, 10 mH, 10 V), the same | 0 | 1.05 mA | +1.05 mA | 0.10 % | 5 mA |
| <!--v:el.lc-amplitude-->Lossless LC tank (1 mH, 1 µF), amplitude after 100 periods | 1.0000 V | 0.9987 V | −0.0013 V | −0.13 % | ±1 % |
| <!--v:el.lc-period-->The same tank's period at 64 steps a period | 198.692 µs | 198.850 µs | +0.158 µs | +0.080 % (the trapezoidal rule's (ωh)²/12) | ±0.1 % |
| <!--v:el.lc-order-->How much the period error shrinks per halved step (T/32 → T/256) | 4 times (second order) | 3.99 / 4.00 / 4.00 | — | — | 3.6–4.4 |
| <!--v:el.no-load-->A TT motor's (1:48) no-load speed and current at 6 V (its part's datasheet) | 200 rpm / 0.15 A | 200 rpm / 0.15 A | — | 0 / 0 % | ±2 / ±10 % |
| <!--v:el.energy-->A gear motor's energy over 3 s: what the supply gave = wiring + winding + friction + gears + work on the load + stored (flywheel, the winding's field) | 8.309 J | 8.309 J (0.434 + 3.482 + 1.040 + 0.937 + 2.187 + 0.229) | — | ≈0 % | ±0.5 % |
| <!--v:el.winding-heat-->Same motor: winding heat = its own temperature rise + heat into its housing | 3.482 J | 2.995 + 0.487 J | — | −2·10⁻⁴ J | 10⁻³ J |
| <!--v:el.slope-current-->Motor current rise on a 10° slope | 0.048 A | 0.045 A | −0.004 A | −8 % | ±25 % |
| <!--v:el.box-current-->Current rise while pushing a box | 0.052 A | 0.053 A | +0.002 A | +3 % | ±35 % |
| <!--v:el.encoder-->Encoder edges: what the motor gave / what an ESP32's PCNT decoded and counted | 1577 | 1577 | 0 | ≈0 % | ±2 edges |
| <!--v:el.inrush-peak-->DC motor's inrush current, peak (6 V, 2 Ω, 1 mH, k 0.01; the winding and rotor equations solved with a fine step) | 2.7906 A | 2.7899 A | −0.0007 A | −0.02 % | ±2 % |
| <!--v:el.inrush-time-->Same, time to the peak | 1.90 ms | 1.90 ms | 0 ms | ≈0 % | ±0.2 ms |
| <!--v:el.mosfet-vth-->MOSFET turn-on, gate-charge circuit (R_g 10 Ω, C_gs 1.3 nF, C_gd 0.2 nF, 10 A clamped): gate to threshold R_g·C_iss·ln(V/(V − V_th)) | 5.350 ns | 5.350 ns | 0 ns | ≈0 % | ±3 % |
| <!--v:el.mosfet-plateau-->Same, Miller plateau C_gd·ΔV_ds·R_g/(V − V_p) | 8.625 ns | 8.714 ns | +0.089 ns | +1.0 % | ±7 % |
| <!--v:el.mosfet-charge-->Same, gate charge to 10 V | 19.965 nC | 19.965 nC | 0 nC | ≈0 % | ±2 % |
| <!--v:el.mosfet-eon-->Same, energy lost at turn-on: from the threshold to the plateau the current moves from the clamp to the channel (V_clamp·∫½K(v_g − V_th)² dt), on the plateau the drain falls (½·(V_clamp + V_ov)·(I + I_g)·t_p) | 1.553 µJ | 1.576 µJ | +0.022 µJ | +1.4 % | ±7 % |
| <!--v:el.mosfet-eoff-->Same, energy lost at turn-off: on the plateau the drain rises (I − I_g in the channel), then the current falls with the gate | 1.755 µJ | 1.751 µJ | −0.004 µJ | −0.2 % | ±7 % |
| <!--v:el.noise-resistor-->Noise analysis, a 1 kΩ resistor at 25 °C: √(4kTR) | 4.0578 nV/√Hz | 4.0578 nV/√Hz | 0 nV/√Hz | ≈0 % | ±0.01 % |
| <!--v:el.noise-ktc-->Same, a 1 kΩ and 1 nF RC's noise over all frequencies: √(kT/C), whatever R | 2.029 µV | 2.029 µV | 0 µV | −0.01 % | −0.2 / +0.05 % |
| <!--v:el.noise-shot-->Same, a diode at 1 mA: shot noise √(2qI)·r_d, r_d = nV_T/I | 0.805 nV/√Hz | 0.805 nV/√Hz | 0 nV/√Hz | ≈0 % | ±1 % |
| <!--v:el.noise-mosfet-->Same, a common-source MOSFET (g_m 2 mS, R_D 1 kΩ): √(⁸⁄₃kT·g_m·R_D² + 4kT·R_D) | 6.198 nV/√Hz | 6.198 nV/√Hz | 0 nV/√Hz | ≈0 % | ±0.5 % |
| <!--v:el.noise-opamp-->Same, an NE5532 non-inverting ×11 (1 kΩ / 10 kΩ) at 1 kHz: the noise-gain formula with the data sheet's 5 nV/√Hz and 0.7 pA/√Hz | 69.89 nV/√Hz | 69.89 nV/√Hz | −0.01 nV/√Hz | −0.01 % | ±1 % |
| <!--v:el.stepper-sudden-->Stepper, pull-out torque of a sudden load (energy method, with the magnets and the dry friction) | 0.1238 N·m | 0.1258 N·m | +0.0019 N·m | +1.6 % | −2 / +5 % |
| <!--v:el.l298n-->L298N, 12 V, full duty, 10 Ω / 5 Ω load: the bridge's drop (datasheet typical: 2.55 V at 1 A, 3.7 V at 2 A) | 2.492 / 3.378 V | 2.492 / 3.378 V | 0 / 0 V | — | ±0.1 V |
| <!--v:el.drv-coast-->DRV8833 and a TT motor (6 V), 1 s at full speed, then 50 ms: both inputs LOW (coast) / both HIGH (brake), the speed left | coasts on / stops | 75 % / 4.5 % | — | — | > 50 % / under half the coast's |
| <!--v:el.drv-decay-->The same at half duty: slow decay / fast decay, share of full speed | ≈ 50 % / faster | 47.1 % / 89.1 % | — | — | 42–55 % / over 1.2 × slow |
| <!--v:el.two-boards-->Two Unos on their real firmware (the Arduino compatibility sketch), each on one input of the same DRV8833 channel, a TT motor: A's analogWrite(9, 128) alone / with B's added, the motor's speed | runs forward / stops | 930.6 / 0.0 rad/s | — | — | > 300 / under 5 % of A's alone |
| <!--v:el.latency-->A Uno loop copying D2 to D9, a DRV8833, a TT motor; latency metrics at two rising edges of a 0.5 Hz square wave: the code / the bridge conducting half the time (2 ms filter: τ·ln 2) / the current at half its stall / the motor at half speed | ≤ one step; 1.386 ms; after the bridge; after the current | 0.050; 1.373; 1.9; 19.2 ms | — | — | ≤ 50 µs; ±1 step; in order, the same at each edge |
| <!--v:el.stepper-slow-->Same, a load raised slowly (K·I ± detent) | 0.144–0.188 N·m | 0.1856 N·m | — | in range | range |
| <!--v:el.reg-load-->LM7805 load regulation, 5 mA → 1.5 A (TI datasheet: typ. 10, max. 25 mV) | 10 mV | 11.96 mV | +1.96 mV | +20 % | max. 25 mV |
| <!--v:el.reg-impedance-->LM7805 output impedance, no output capacitor (datasheet Figure 7, read off the graph): 100 Hz / 1 kHz / 10 kHz / 100 kHz | 8 / 9 / 28 / 270 mΩ | 8.0 / 8.6 / 32.7 / 305.0 mΩ | 0 / −0.4 / +4.7 / +35.0 mΩ | 0 / −4 / +17 / +13 % | ±40 % |
| <!--v:el.reg-step-->LM7805, a 0.1 → 0.6 A step (1 µs) on 0.1 µF: the output's dip, against the model's equations solved with a fine step | 244.5 mV | 243.9 mV | −0.5 mV | −0.2 % | ±5 % |
| <!--v:el.gps-->GPS median horizontal error (datasheet CEP) | 2.50 m | 2.64 m | +0.14 m | +5 % | 1.2–4.5 m |
| <!--v:el.wheel-mesh-->Wheel mesh radius (mean / worst) | — | 0.00 % / 0.00 % | — | — | worst ≤ 3 % |
| <!--v:el.serial2-->A wire looping an ESP32's Serial2 back, 9600 8N1, 8 characters: 79.5 bits to the last byte's stop-bit middle | 8.281 ms | 8.311 ms | +0.030 ms | +0.4 % | ±2 % |
| <!--v:el.lidar-compensation-->RPLIDAR A1 angle compensation at 0.25–8 m (Slamtec's driver formula: 8° − 24 mm/distance) | 2.509–7.832° | 2.496–7.830° | at most −0.053° | — | ±0.08° |
| <!--v:el.lidar-modes-->The A1 in its three modes (standard, Express, Boost), a wall at 0.9 m read with Slamtec's decoding code, ±40° | x = 900 mm | 899.4–899.8 mm (spread 9.1–9.5 mm) | −0.6 mm | −0.07 % | ±5 mm |
| <!--v:el.lidar-conf-->A1 GET_LIDAR_CONF: sample times, range, answer types (firmware 1.29) | 500 / 250 / 125 µs, 12 m, 81/82/84 | 500 / 250 / 125 µs, 12 m, 81/82/84 | 0 | — | exact |
| <!--v:el.pio-ws2812-->Pico PIO ws2812 at 800 kHz: divider (133 MHz / 10 / 800 kHz) | 16.625 (16 + 160/256) | 16.160 | 0 | — | exact; the strip's four colours exact |
| <!--v:el.pio-irq-->Pico PIO IRQ, 133 MHz / 2078.125 / 64 cycles = 1 kHz: interrupts in 500 ms (t = 0 included) | 501 | 501 | 0 | 0 | ±3 |
| <!--v:el.bluepill-tim2-->Blue Pill TIM2 at 100 Hz (STM32duino's prescaler choice: 720 000 cycles / 65 536 + 1) | PSC 11 | 11 | 0 | — | exact |
| <!--v:el.bluepill-servo-->Blue Pill servo pulse: map(767, 0, 1023, 1000, 2000), TIM1 at 50 Hz (72 MHz / 22 / 65 454) | 1749 µs, 50.0004 Hz | 1749 µs, 50.000 Hz | 0 µs | ≈0 % | ±3 µs |
| <!--v:el.bluepill-adc-->Blue Pill ADC, 0.825 V on PA0 (12 bits, read as 10) | 256 | 256 | 0 | ≈0 % | ±2 |
| <!--v:el.ble-services-->Pico W BTstack service discovery, one 128-bit service: the MTU exchange + one response + the last request, 15 ms interval | 45 ms | 48 ms | +3 ms (the 2 ms context step) | +6.7 % | 44–54 ms |
| <!--v:el.ble-characteristic-->The same connection's discovery of one characteristic (one response + the last request) and its CCCD subscription (the handle found, then written) | 30 ms, 30 ms | 34 ms, 34 ms | +4 ms | +13 % | 29–36 ms |
| <!--v:el.ble-read-->A Pico W's read response at MTU 23 (a dynamic value: asked its length first, then a buffer of MTU − 1 bytes) | 22 bytes | 22 bytes | 0 | — | exact |
| <!--v:el.nucleo-tim2-->Nucleo-F401RE TIM2 at 100 Hz from 84 MHz (STM32duino's prescaler choice: 840 000 / 65 536 + 1) | PSC 13 | 13 | 0 | — | exact |
| <!--v:el.nucleo-morpho-->Nucleo-64 ST morpho: CN7's and CN10's outer rows apart (UM1724, Figure 5) | 63.50 mm | 63.50 mm | 0 | — | exact |
| <!--v:el.uno-headers-->Uno R3 headers against its holes: the power header's first pin, SCL and D0 from their nearest holes (UM1724's Uno-compatible dimensions) | 13.97 / 3.56 / 2.54 mm | 13.97 / 3.56 / 2.54 mm | 0 | — | exact |
| <!--v:el.lm35-tmp36-->LM35 / TMP36 output, its object at 60 / −10 °C (datasheets: 10 mV/°C; 500 mV + 10 mV/°C) | 599.7 / 400.3 mV | 600.0 / 400.0 mV | +0.3 / −0.3 mV | ≈0 | ±10 mV |
| <!--v:el.ldr-led-->LDR 4.2 cm under a 5 mm red LED (20 mA, 1.5 lm, 60° diffused lens), dark room: I0/d² | 765 lx | 803 lx (floor bounce included) | +39 lx | +5 % | ×0.4–×2.5 |
| <!--v:el.buzzer-->Sound pressure 10 cm from an active buzzer (datasheet 85 dB) and a microphone module's output with no preamplifier (28 mV/Pa): 2√2·p·S | 85.0 dB, 28.4 mV p-p | 85.1 dB, 28.4 mV p-p | +0.1 dB; 0 mV | ≈0 | 15–40 mV |

**Test, source, conditions and validity:** `CircuitAccuracyTests`, `MotorStartValidationTests`, `MosfetSwitchingValidationTests`, `StepperTests`, `RegulatorLoadValidationTests`, `EnergyBalanceTests`, `EncoderMotorWorldTests`, `AmbientSensingTests` and the sensor tests. References: the analytic solutions of RC, RL and LC circuits, a fine-stepped solution of the model's own equations, datasheets (TI LM7805, SNOSBT0L), the energy method for the stepper. Conditions: circuit values in the rows. Validity: the range of validity in [Circuit](../physics/01-circuit.md).

### Magnetic force

Permanent magnet: the magnetic charge on a uniformly magnetised cylinder's faces against its opposite image in a thick steel plate (each face pair by a disk's closed-form axial field); a 0.02 mm contact gap for the plating and the surfaces' roughness. Solenoid and holding electromagnet: a magnetic circuit of the air gap and a saturating iron path (Fröhlich), the flux solved at each gap from the coil's current × turns, the force the co-energy's derivative.

| Case | Reference | RobotWin | Difference |
|---|---|---|---|
| <!--v:mag.d84-->N42 disc Ø12.7 × 6.35 mm, on a steel plate (K&J D84, Case 1) | 48.4 N | 50.9 N | +5.2 % |
| <!--v:mag.d82-->N42 disc Ø12.7 × 3.18 mm, on the plate (K&J D82) | 28.6 N | 30.9 N | +8.2 % |
| <!--v:mag.d82-paper-->The same disc through 0.76 mm of paper | 13.3 N | 14.2 N | +7.1 % |
| <!--v:mag.ledex-b12-->Ledex B12 solenoid, its four duty-cycle curves (178–561 ampere-turns, 0.64–5.08 mm stroke; the 16 points the chart reads above 1 oz) | datasheet | — | at most −10.4 % |

**Test and limits:** `MagneticsTests` (in the world a magnet lifts steel and leaves aluminium; a 12 V solenoid pulls its plunger in only when powered). Two magnets attract or repel and turn each other by their poles: one's side as its sheet current in the other's exact field (`MagnetPairTests`: close by the force within 0.1 % of the energy's slope, far apart within 0.4 % of two dipoles'; the torque within 0.4 % of m × B; action and reaction equal); the coil's inductance and the plunger's back-EMF are in the circuit (see Magnetic field, induction); so that a very light part does not pass through a face within a step, the pull is held to what closes the gap in that step.

### Magnetic field

Each straight piece of a cable carrying a current by Biot–Savart's finite-segment solution; a coil and a magnet by the finite solenoid's closed-form field (Derby and Olbert, over Bulirsch's general complete elliptic integral), the magnet as a sheet current Br/μ0 round its side; the Earth's field from the environment; all superposed. The push on a wire's piece is I·dl × B at four Gauss points a piece; a piece near another wire is split into parts as short as the gap between them.

| Case | Formula | RobotWin | Difference | Relative | Tolerance |
|---|---|---|---|---|---|
| <!--v:em.wire-->10 mm beside a straight 100 m wire carrying 10 A (μ0·I/(2π·r)) | 200.000 µT | 200.000 µT | 0 µT | ≈0 % | ±0.0001 % |
| <!--v:em.solenoid-->The middle of a 100 mm long, 20 mm wide solenoid of 1000 ampere-turns a metre (μ0·n·I·b/√(a² + b²)) | 1.2322 mT | 1.2322 mT | 0 mT | ≈0 % | ±0.0000001 % |
| <!--v:em.ampere-->Two parallel 1 m wires 10 mm apart, 10 A and 10 A (the same way): their force (Ampère, finite wires) | −1.98010 mN | −1.98010 mN | 0 mN | ≈0 % | ±0.0001 % |
| <!--v:em.ampere-repel-->The same wires, 10 A and −10 A (opposed) | 1.98010 mN | 1.98010 mN | 0 mN | ≈0 % | ±0.0001 % |
| <!--v:em.compass-->A GY-271 compass in the world 28 mm above a Ø10 × 4 mm N42 disc: the magnet's part (axial field formula) | 19125.6 mG | 19125.6 mG | 0 mG | ≈0 % | ±3 % |
| <!--v:em.faraday-->A Ø10 × 5 mm N42 disc falling through a 500-turn, Ø24 × 20 mm winding: the induced voltage's peak (its own path's closed-form −dλ/dt) | 574.73 mV | 572.75 mV | −1.98 mV | −0.34 % | ±3 % |
| <!--v:em.transformer-->A 10:1 transformer (L1 100 mH, L2 1 mH, k 0.999), 50 Hz, open: voltage ratio (ω·M/√(R1² + ω²·L1²)) | 0.09989 | 0.09989 | 0 | ≈0 % | ±0.1 % |
| <!--v:em.eddy-tube-->A Ø10 × 10 mm N42 magnet falling in a Ø26 × 2 mm copper tube: its terminal speed (the thin wall's drag σ·w·2π·a·v·∫B_ρ² dz) | 41.0 mm/s | 41.0 mm/s | 0 mm/s | +0.10 % | ±5 % |
| <!--v:em.eddy-levin-1-->Levin et al.'s copper pipe (inner radius 7.85 mm, wall 1.9 mm), one Ø12.7 × 6.35 mm, 6 g magnet: its fall speed (measured, arXiv physics/0603270 Table I) | 7.40 cm/s | 6.35 cm/s | −1.05 cm/s | −14.2 % | ±15 % |
| <!--v:em.eddy-levin-2-->Two magnets stuck together in the same pipe (the slowest to fall) | 6.40 cm/s | 5.95 cm/s | −0.45 cm/s | −7.0 % | ±15 % |
| <!--v:em.eddy-levin-3-->Three magnets stuck together | 7.20 cm/s | 7.42 cm/s | +0.22 cm/s | +3.1 % | ±15 % |
| <!--v:em.paschen-->The breakdown voltage of a 1 mm air gap at 1 atm (Paschen; Schumann's fit of the measurements, 24.36·pd + 6.72·√pd kV) | 4607 V | 5035 V | +427 V | +9.3 % | ±10 % |
| <!--v:em.hall-->An SS49E Hall sensor 10 mm above the same disc: its output at 5 V (axial field, 2.5 V + 1.4 mV/G) | 2926.7 mV | 2926.7 mV | 0 mV | ≈0 % | ±0.001 % |

**Test and limits:** `MagneticFieldTests`: the solenoid's field off its axis within 0.001 % of its turns summed one by one; the magnet's axial field equal to the formula; in the world a 40 W heater's leads out and back push each other off, each push within the field's floor of its rope's own Biot–Savart sum; a magnet's field lines close through it; a linear Hall sensor (SS49E) gives the field along its own Z axis as a ratiometric voltage, saturating past ±1000 G. A wire's own field on itself (its hoop force) is left out; a coil has no iron core (it is in air). A pair of wires whose largest possible push is under a thousandth of the lighter one's weight is skipped; the wires' field is kept per ampere and made again when they have moved enough to change the push by that floor.

### Parts at their own temperature

Electrical parts run at their own temperature: an LED's light and forward voltage with its junction's (Broadcom Moonstone, AV02-0129EN), a ceramic capacitor by its class (EIA), an electrolytic's value and ESR in the cold, a microcontroller's clock with its resonator's or crystal's, a liquid-crystal display's response with its viscosity.

| Case | Reference | RobotWin | Difference | Relative | Tolerance |
|---|---|---|---|---|---|
| <!--v:isi.led-red-->A red (AlInGaP) LED's light at a 75 °C junction, against 25 °C (read off its datasheet's chart) | 62.0 % | 62.7 % | +0.7 % | +1.1 % | ±3 points |
| <!--v:isi.led-amber-->An amber LED, the same | 45.0 % | 44.6 % | −0.4 % | −0.8 % | ±3 points |
| <!--v:isi.led-vf-alingap-->A 2.0 V LED's forward voltage drift, 20 mA, in a circuit from 25 to 75 °C | −1.80 mV/K | −1.81 mV/K | −0.01 mV/K | −0.4 % | ±15 % |
| <!--v:isi.led-vf-ingan-->A 3.2 V (InGaN) LED, the same | −2.00 mV/K | −2.01 mV/K | −0.01 mV/K | −0.4 % | ±15 % |
| <!--v:isi.electrolytic-cold-->A 100 µF electrolytic at −40 °C: its RC time constant with 1 kΩ (its value there) | 82.00 ms | 82.00 ms | 0 ms | ≈0 % | ±2 % |
| <!--v:isi.tuning-fork-->A 32.768 kHz tuning-fork crystal at −10 °C: its day's drift (−0.034 ppm/K²) | −3.60 s/day | −3.60 s/day | 0 s/day | ≈0 % | ±0.5 % |

**Test and limits:** `PartTemperatureTests`. X7R and X5R within ±15 %, Y5V within +22/−82 %; the electrolytic's Z(−25)/Z(20) ≤ 4, Z(−40)/Z(20) ≤ 8; a ceramic resonator within ±0.2 % (−20…80 °C), an AT-cut crystal within ±10 ppm (−20…70 °C). The capacitor curves are their classes' typical ones, not a given maker's; a resonator's drift is taken as a straight slope to its datasheet's limit.

## 9. Against other programs

The same scenario, with the same sizes, masses, friction and step, run in other programs as well. Each engine is set against the analytic answer for its own contact model: RobotWin's rolling resistance is in its reference, MuJoCo's soft contacts and spring–damper bounce are MuJoCo's. The scripts are in `tools/compare/`, the RobotWin side is `EngineComparisonTests`.

**Rigid bodies: RobotWin, MuJoCo 4.0.1 and PyBullet** (1 ms step; MuJoCo implicitfast with elliptic friction cones, PyBullet 50 solver iterations; 0.25 ms for RobotWin's and MuJoCo's bounce):

| Scenario | Theory | RobotWin | MuJoCo | PyBullet |
| --- | --- | --- | --- | --- |
| <!--v:cmp.incline-->Box sliding down 30°, μk 0.30: acceleration | 2.3563 m/s² | ≈0 % | +0.73 % | −0.28 % |
| <!--v:cmp.stopping-->Box stopping from 1.5 m/s, μk 0.45: distance | 0.25484 m | −0.15 % | −0.23 % | −0.30 % |
| <!--v:cmp.rebound-->Steel ball dropped from 0.5 m, e 0.92: rebound height | 0.4232 m | −0.10 % | +0.06 % (a tuned spring–damper; MuJoCo 4.1.0) | +4.5 % (1 ms; at 0.25 ms it does not bounce) |
| <!--v:cmp.slide-roll-->Ball sliding at 2 m/s ends rolling (5/7·v0) | 1.3927 m/s | −0.44 % | −0.35 % | 0.00 % |
| <!--v:cmp.cylinder-->Cylinder rolling down 10°: acceleration | 1.0970 m/s² | ≈0 % | −0.17 % | +0.12 % |
| <!--v:cmp.pendulum-->Physical pendulum, 5°: period | 0.89769 s | ≈0 % | +0.01 % | +0.01 % |
| <!--v:cmp.dp-mode1-->Double pendulum of two rods, mode 1 (θ2/θ1 = +1.43): period | 1.28412 s | +0.01 % | +0.01 % | +0.01 % |
| <!--v:cmp.dp-mode2-->Double pendulum of two rods, mode 2 (θ2/θ1 = −2.10): period | 0.47890 s | +0.12 % | +0.10 % | +0.10 % |
| <!--v:cmp.free-body-->Torque-free asymmetric body, 5 s: angular momentum / energy drift | 0 | 3.7·10⁻¹⁵ / 7.2·10⁻¹⁵ | 5.3·10⁻⁴ / 2.1·10⁻⁴ | 6.1·10⁻⁴ / 3.7·10⁻⁴ |
| <!--v:cmp.stack-top-->Stack of 6 boxes, 3 s: top height (0.55 m rigid) | 0.55 m | 0.54996 m | 0.54726 m | 0.54993 m |
| <!--v:cmp.stack-speed-->The same stack's largest speed | 0 | 9.1·10⁻¹⁵ m/s | 1.4·10⁻⁵ m/s | 5.9·10⁻⁵ m/s |
| 64 boxes falling into a pile, time for 1 simulated second (same computer) | — | 132 ms | 152 ms | 136 ms |

The double pendulum's modes come from the eigenvalues of M⁻¹K; each mode starts alone along its eigenvector at 1° (at a 1 ms step the periods are timed in whole steps). CoppeliaSim and Gazebo solve their physics with these engines (Bullet, ODE, DART, MuJoCo), so the jointed chain is checked here in their stead. The rolling resistance comes from RobotWin's material pair (rubber on rubber 0.015); the other two engines have none, and their percentages are against their own analytic answers. In the time row RobotWin spreads a large scene over the cores; MuJoCo and PyBullet run on one thread.

**Circuits: RobotWin and ngspice-47** (the same SPICE file, `CoreSim/tests/RobotTwin.CoreSim.Tests/Fixtures/Libs/compare.lib`; 27 °C, the same largest step):

| Circuit | Reference | RobotWin | ngspice |
| --- | --- | --- | --- |
| <!--v:cmp.rc-->RC (1 kΩ, 1 µF, 5 V step): at 1 ms and 2 ms | 3.16060 / 4.32332 V | 3.16060 / 4.32332 V | 3.1606 / 4.32332 V |
| <!--v:cmp.rlc-->Series RLC (10 Ω, 1 mH, 1 µF): first peak and its time | 8.02325 V, 100.611 µs | 8.02321 V (−0.002 %), 100.600 µs (−0.011 %) | 8.0234 V, 100.616 µs |
| <!--v:cmp.rectifier-->Half-wave rectifier (1N4148, 100 µF, 1 kΩ): mean, peak, valley over 80–100 ms | ngspice | 8.5244 / 9.2738 / 7.7645 V (−0.004 % / 0 / 0) | 8.52471 / 9.27379 / 7.7645 V |
| <!--v:cmp.ce-->Common-emitter stage's collector (Gummel–Poon: IS, BF, BR, VAF) | ngspice | 6.3286 V (0 %) | 6.3286 V |
| <!--v:cmp.nmos-->Level-1 NMOS in saturation: drain voltage 10/1.02 | 9.80392 V | 9.80392 V | 9.80392 V |

The comparison found a bug, now fixed: the BJT's saturation current (IS) did not scale with temperature, only Vt did. A warming transistor's Vbe rose about +2.3 mV/K where silicon's falls about −2 mV/K, and the common-emitter stage was 0.28 % off ngspice. IS now follows SPICE's law (TNOM 27 °C, XTI, EG) and the difference is zero.

**Boards: RobotWin's DRC and KiCad 10.0.8's DRC** (the motor-driver board placed and routed, then one defect at a time; RobotWin exports the board as a KiCad project and `kicad-cli pcb drc` checks the same board, `tools/compare/kicad_drc.py`):

| Board | RobotWin | KiCad |
| --- | --- | --- |
| Clean | no errors | no errors |
| A track from a VBAT pad to a GND pad | Short circuit | shorting_items (and solder_mask_bridge) |
| A GND track 0.1 mm beside a VBAT track (rule 0.2 mm) | Track-to-track clearance, Unconnected | clearance, unconnected_items |
| A 0.1 mm track (at least 0.15 mm) | Minimum track width | track_width |
| A track 0.05 mm from the edge (at least 0.5 mm) | Board edge, Unconnected | copper_edge_clearance, unconnected_items |
| The VBAT tracks removed | Unconnected (1 per net) | unconnected_items (3, one per missing link) |
| The clean board's silkscreen | on pads: 2 parts (7 pads), overlap: 3 pairs, at the edge: 2 | silk_over_copper 7, silk_overlap 5 items (the same 3 pairs), silk_edge_clearance 2 |

The comparison found four gaps, all fixed:
- A piece of a net's copper that reaches none of its pads did not count as unconnected.
- Two parts' silkscreen running into each other was not checked.
- Silkscreen cut by the board edge was not checked.
- A reference over a pad was not checked.

The exported board also turned each reference with its part, so a turned-over part's reference fell under it. RobotWin's own Gerber prints the reference upright above the part. KiCad's reference now sits where RobotWin prints it, so both legends are the same.

**Wing: RobotWin and AVL 3.52** (Drela and Youngren's vortex-lattice program; flat, untwisted NACA 0012 wings, the section lift slope RobotWin's 0.11 per degree (CLAF 1.003), Mach 0; RobotWin with 4 strips a side; `tools/compare/avl_cases.py`):

| Wing | AVL C_L 4° / 6° | RobotWin C_L 4° / 6° | Difference | AVL e | RobotWin e |
| --- | --- | --- | --- | --- | --- |
| <!--v:avl.ar4--><!--v:avl.ar4-e-->Rectangular AR 4 | 0.2520 / 0.3770 | 0.2806 / 0.4208 | +11.3 / +11.6 % | 0.994 | 0.969 |
| <!--v:avl.ar6--><!--v:avl.ar6-e-->Rectangular AR 6 | 0.2943 / 0.4403 | 0.3157 / 0.4735 | +7.3 / +7.5 % | 0.984 | 0.949 |
| <!--v:avl.ar10--><!--v:avl.ar10-e-->Rectangular AR 10 | 0.3381 / 0.5061 | 0.3519 / 0.5278 | +4.1 / +4.3 % | 0.960 | 0.914 |
| <!--v:avl.taper--><!--v:avl.taper-e-->0.5-tapered AR 8 | 0.3296 / 0.4934 | 0.3470 / 0.5205 | +5.3 / +5.5 % | 0.996 | 0.983 |

A lifting line reduces the wing to one vortex line; a vortex lattice also resolves the chord and finds less lift at a small aspect ratio. The difference grows as the aspect ratio falls (4 % at AR 10, 11 % at AR 4). RobotWin's e is within 0.5 % of Glauert's solution; AVL's, from its Trefftz plane, is 0.96–1.00. On the AR 6–10 wings of model planes the lift slope is therefore 4–8 % high, the known limit of a lifting-line model.

## Open benchmarks

`benchmarks/` holds worlds with their expected results, run headless through the API and checked against theory on every
CI run (`BenchmarkWorldTests`; by hand `python benchmarks/run.py`; [benchmarks/README.md](https://github.com/Kinin-Code-Offical/robotwin-studio/blob/main/benchmarks/README.md)).
Each is a template and an experiment whose metrics carry the theory's value and the range a run must meet; the run writes
one `junit.xml` and a table of every metric beside its theory.

| Benchmark | Theory | Measured |
| --- | --- | --- |
| <!--v:bench.free-fall-->A 50 mm cube falling 0.5 m | √(2h/g) = 0.31928 s | 0.31929 s (+0.003 %; in a vacuum 0.31903 s, the 1 ms step's integration) |
| <!--v:bench.pendulum-->The pendulum template from 30° | 2π√(I/(m·g·h)) · 2K(sin 15°)/π = 1.1091 s | 1.1088 s (−0.03 %) |
| <!--v:bench.hydraulic-->A PLC-driven Ø40 mm cylinder | Q/A = 0.14308 m/s, the relief valve's 110 bar | 0.14308 m/s, 110 bar |
| <!--v:bench.paper-drop-->An A4 sheet from 1.5 m at three tips | lands after 1.43 s, tips past 12°, lies still | 1.74, 1.79, 2.17 s; 19°, 28°, 59° |
| <!--v:bench.pushed-block-->A 1 kg steel block pushed with 5 N, μ = 0.3 | a = F/m − μ·g: 0.2 m in 0.44097 s | 0.4407 s (−0.05 %) |
| <!--v:bench.incline-->A block on two 30° ramps: frictionless and μ = 0.2 | a = g·(sin θ − μ·cos θ): 0.4 m in 0.40386 and 0.49954 s | 0.4036 s (−0.05 %); 0.4993 s (−0.04 %) |
| <!--v:bench.rolling-sphere-->A 1 kg Ø50 mm steel ball pushed with 5 N | a = F/(1.4·m): 0.3 m in 0.40988 s (rolling resistance up to +0.2 %) | 0.4100 s (+0.04 %) |
| <!--v:bench.atwood-->1 and 1.5 kg on a world rope over a hinged 1 kg pulley | a = (m₂ − m₁)·g/(m₁ + m₂ + m_p/2): 0.2 m in 0.49462 s | 0.4944 s (−0.05 %) |
| <!--v:bench.stack-->A 10 kg block on a 10 g steel shim (1000:1) | the block rests on the shim's top at 5 mm, the shim stays still | its base at 4.998 mm, the shim's path 0.001 mm |
| <!--v:bench.heated-block-->A 100 g aluminium block in the air taking 20 W for 10 s | ΔT = P·t/(m·c) = 2.2297 K | 2.2273 K (−0.11 %) |
| <!--v:bench.magnet-poles-->Coaxial N42 discs 100 mm apart: unlike and alike poles | the exact force from both discs' sheets of magnetic charge (0.83 % under the dipoles'): 1 mm in 0.07725 s pulled, 0.07777 s pushed | pulled 0.0774 s (+0.13 %), pushed 0.0779 s (+0.13 %) |
| <!--v:bench.cooling-ball-->A 25 mm aluminium ball at 80 °C cooling in still 25 °C air | Yovanovich's law (Nu = 3.545 + 1.023·F·Ra^¼ over √A) and radiation: 74.55 °C after 100 s | 74.58 °C |
| <!--v:bench.terminal-speed-->A 40 mm, 2.7 g ball falling from 45 m | √(2·W/(ρ·C_D·A)) = 8.717 m/s, C_D 0.462 at Re 22,500 by Clift and Gauvin's curve | 8.703 m/s (−0.16 %) |
| <!--v:bench.magnet-in-tube-->A 5.89 g N42 magnet falling in an upright copper tube (Ø26 × 2 mm) | σ·w·2π·a·v·∫B_ρ² dz = m·g: 0.2479 m/s | 0.2481 m/s (+0.08 %) |
| <!--v:bench.mutual-inductance-->Two alike coils (500 turns, Ø40 × 20 mm) 30 and 60 mm along the axis of one driven at 100 Hz, and one lying across it | ω·M·Î, M from Maxwell's formula for two loops integrated over both windings: 6.2524 and 1.2416 mV; 0 across | 6.2465 mV (−0.09 %), 1.2405 mV (−0.09 %); 0 across |
| <!--v:bench.heat-conduction-->A copper cube taking 5 W, a steel one and a copper one kept at 25 °C, 20 mm each, soldered in a row | P·(L/kA + the solder + inside the copper), less what the air takes: 30.722 °C | 30.731 °C |
| <!--v:bench.friction-heat-->A 200 g copper disc turning at 100 rad/s with 0.2 N·m of friction and its alike seat, 10 s; beside them a pair without friction | ΔT = τ·ω·t/(2·m·c) = 1.2987 K; 0 without friction | disc 1.2971 K (−0.13 %), seat 1.2971 K; the pair without friction cold |
| <!--v:bench.gear-pair-->A 20-tooth gear turning at 90°/s meshes with one of 40 teeth and stands 3 mm clear of another | a quarter turn in 1 s and, the other way, in 2 s; the gear taken apart stands | 1.0000 s and 2.0000 s; the gear taken apart does not move |

## For your own model

These tables show how accurate the solvers are. How close your model is to reality also depends on your mesh, supports and part data:

- **FEM:** every stress result writes its mesh's quality in its notes: the aspect ratio (1 for a regular tetrahedron), the scaled Jacobian (1 regular, 0 flat) and the curved elements' Jacobian ratio. Where elements have an aspect ratio over 10, or a scaled Jacobian or Jacobian ratio under 0.1, a warning gives how many and where the worst one is; do not trust the stress there, make the elements smaller. With **Accuracy** on **Automatic**, the hardest instant of every part that works over 5 % of its strength is solved again with elements half as long where it works hardest, and the mesh is made finer there until the largest stress changes by less than 5 %. At a sharp inside corner the stress grows with every finer mesh: such a result is marked "does not settle with the mesh"; round the corner. The *mesh convergence check* also solves the other parts' worst instant on two coarser meshes and reports the change. The loads enter a part whatever its mesh: a face that rests on a face is pressed over it, an edge or a point over the surface within half the part's thickness there, and a joint round the place it holds. What is crushed closer to the contact than that is not in this stress. The *.inp export* writes the same case for CalculiX, ANSYS or Abaqus.
- **CFD:** look at the grid uncertainty (GCI) and y+ in the notes of the 3D analysis.
- **Part spread:** datasheet values are typical; clone servos and motors can differ by 30–40 % in current. The render's uncertainty band draws that range.
- **Time step:** the render's *time-step check* runs the first 2 seconds again at half the physics step and reports how much the parts' paths and every recorded quantity change. Semi-implicit Euler is first order, so that difference measures the run's own step error: under 2 % the result counts as independent of the step, up to 10 % as slightly sensitive; above 10 %, render at a higher accuracy. Channels that jitter, barely move or count things (the number of contacts) are not compared: they change from run to run whatever the step. With **Accuracy** on **Automatic** the step is chosen this way to begin with (the whole run compared at two steps, by the objects' paths and the parts' hardest loads), and this tab shows what is left.

The render puts all of these together at the top of its log, under **Numerical uncertainty**: the time step, the stress meshes, the flow grid (GCI) and the part tolerances.

The render window's **Accuracy** tab shows the same measures as a report: the run's verdict at the top (the worst of its checks), then each check on a row: a bar of its change against the 2 % and 10 % bounds, its verdict in colour (green independent, amber slightly sensitive, red sensitive) and, when it is not independent, what to do (raise the accuracy a step, refine the part's mesh, refine the flow grid).

![The Accuracy tab: a quantity slightly sensitive to the time step and its advice](../../images/en/render-accuracy.png)
