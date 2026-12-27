# 14. Learning path: five levels, hands-on tasks

This path teaches RobotWin Studio from end to end: the circuit first, then the board's code, then mechanics and the PCB, then mechatronics, and industrial cells last. Each level starts from a ready example inside the app and ends with tasks you do on your own. Every task has an **expected result** you can check what you see against; the values come from the simulation's own solvers and are close to what you would measure on a bench.

The examples are the **Circuit and robot examples** cards on the start page (a click on a card first shows what it teaches and the tools it needs); world templates are in the **Worlds** list. Do not be afraid of breaking an example: the original stays unchanged unless you save over it.

If this is your first time, start with the **Your first project** guide on the start page (5–10 minutes); this path carries on from it.

Each level can be walked step by step inside the app too: **Help → Learning path**, "learning path" in the command palette, or **Start the guide** on the info screen of the level's first example. The card in the corner opens the example and says what to do; it moves on by itself on the steps it can see (the example open, the simulation running, the page shown), and on those it cannot (reading a value, an edit of your own) you go on with **Done, next**. The last card is the level's own task and leads to the next level.

## Level 1: Electronics basics

**Start:** the *LED and Button* example.

1. Start the simulation with **F5** and press the button. The LED lights. Click the LED and look at the live values in **Properties**.
   - Expected: with a 9 V battery, 470 Ω and a red LED the current is about 15 mA; about 2 V across the LED.
2. Set the resistor to 10 Ω, start again and press the button. The LED's current rises to about 480 mA, past its limit, and the LED burns out; the reason shows on the part and under **Run › Events** below. Undo (**Ctrl+Z**).
3. Open the *RC Low-Pass Filter* example and connect the oscilloscope (the **Oscilloscope** tab below) to the output.
   - Expected: with 1 kΩ and 1 µF the time constant RC = 1 ms and the corner frequency 1/(2πRC) ≈ 159 Hz; on the 200 Hz square wave the output rises exponentially, to about 63 % of its final value after 1 ms.
4. Keep this waveform with **REF**, double the capacitor and run again: the two waveforms show one over the other and the status line gives the deviation.
5. Measure the gain and the regulator's dropout in the *Op-Amp Amplifier* and *7805 Power Supply* examples.

**Your task:** build a divider from 5 V to 3.3 V and measure with the multimeter how far the output drops under a 10 kΩ load.

## Level 2: Embedded code

**Start:** the *Arduino: Real Firmware* example (its firmware comes prebuilt).

1. Click **Code** under the circuit in the explorer. Change the `delay` value, build (**F7**) and run (**F5**): the LED blinks at the new rate.
2. Put the caret on a pin number in the code: the line below says what that pin is wired to on the board ("D13 → R1", for example), and the part is selected in the circuit too.
3. Set a breakpoint on a line (click its number), run; watch the values in the **Variables** tab and the chip's registers under **Registers** in the **…** menu, and step through.
4. When the sketch writes to `Serial`, the Arduino drives its TX pin (D1) bit by bit: probe D1 with the oscilloscope, choose UART in the **Decoder** and click a byte in the strip; the cursors go to its start and end.
5. In the *ESP32: PWM Dimming* example turn the potentiometer: the LED's brightness follows the PWM duty cycle; see the PWM on the oscilloscope.
   - Expected: 5 kHz PWM; the duty cycle linear in the potentiometer's position.

**Your task:** write a sketch that counts button presses and shows the count on the LCD; remove the button's bounce in software and see the bounce on the oscilloscope. A press bounces for about 1.5 ms; set the button's **Contact bounce** to 0 and see the difference.

## Level 3: Mechanics and PCB

**Start:** the *Driving a Motor with a MOSFET* example.

1. On the **PCB** page place the board automatically, route it and run the **DRC**. Mark an error as an exception with the wrench button in the **Problems** panel, or fix it.
2. Select a part in the circuit: it is selected on the PCB too (cross-selection).
3. Look at the manufacturing readiness summary and export the Gerber and drill files.
4. On the **Part** page draw a motor holder (sketch, dimensions, extrusion) and look at its centre of mass and mass.
5. In the *Electronics box* world template check that the board fits the box and the cable holes.

**Your task:** design a 50 × 30 mm board, put M3 holes in its corners, pass the DRC clean and model its box on the Part page.

## Level 4: Mechatronics

**Start:** the *Vehicle: Obstacle Avoider (Arduino)* example (it opens assembled in the Montaj).

1. Drive the car with its own code using **▶** at the top. Pick a motor in the Scene list: its cables, joints, centre of mass and, while running, its torque show on it (**Technical highlight**); **Shift+F** takes the camera along with it.
2. In the *Two-axis servo arm with Arduino* template open the inverse kinematics and send the arm to a target; give it one it cannot reach and read why (which axis' limit, or how far away).
3. Measure the period in the *Pendulum* template.
   - Expected: for a compound pendulum T = 2π√(I/mgh), about 1.11 s when released from 30°.
4. Compare the sensor readings on the different tapes in the *Line-following vehicle* template; look at the camera, LiDAR and IMU data in the *Sensor rover*.
5. Have the inverse kinematics work out the wheel speeds of the *Mecanum-wheel car* and drive it sideways.

**Your task:** change the obstacle distance and the turning time in the *Vehicle: Obstacle Avoider*'s code so that it gets round the course with the fewest collisions; sweep the two values with **Experiments** (chapter 13) and choose the best with its 95 % confidence interval. The *Vehicle: Line Follower*, by the way, is an analog circuit with no code: it does the same job with resistors.

## Level 5: Industry

**Start:** the *Production line (sorting, robot, safety)* template.

1. Run the line and pick the **PLC** in the Scene list: after the first boxes sorted out, Properties shows the station's cycle time and its longest step.
2. In the PLC's **Workspace…** window write `MOD 3` for `MOD 2` and load it (chapter 7, PLC): now every third box is sorted out and the cycle grows. Watch the live values on the **Variables** tab.
3. In the *SCARA pick-and-place* template change the first `WAITGRIP 1.0` of the robot's program to `WAIT 0.1`, save it and run: the gripper rises before it has closed and the first block stays where it was. Find the shortest wait that does not miss it.
   - Expected: at 0.2 s the block is pushed but not lifted, at 0.25 s it is carried.
4. On the production line pick the **Sorting photo-eye**, choose **Add component → Fault scenario → Output dead (always off)** and run: after five seconds the PLC no longer sees the boxes, none is sorted out and the station waits in its first step.
5. Turn on the **Modbus TCP** or **OPC UA server** in the PLC's settings and run: a client reads `Counter` at `127.0.0.1:5021` or `opc.tcp://127.0.0.1:4840` (chapter 7).

**Your task:** add a second station to the conveyor, find the order that cuts the cycle time by 20 % and show the result with an experiment report.

## Next

- Add a part of your own to the library and write physics of your own as a plugin (developer guide: SDK).
- Export a project to KiCad, put an FMU model in a circuit, bring a URDF robot into a world.
- Report something missing: **Help → Report a problem…**
