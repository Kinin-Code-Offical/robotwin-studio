# 4. Code

The **Code** page (the **Code** button at the start of the toolbar, Alt+3) is where you write the boards' firmware. It works like a code editor:

- folders and files on the left;
- an editor with completion and signature help in the middle;
- the compiler, the serial monitor and the Arduino libraries below.

The code you write loads and runs on **any board** in the project or in the open world (Arduino Uno, Arduino Nano, ESP32).

![The code page: the boards on the left and a multi-file sketch folder on disk (src/Eklem.cpp open)](../../images/en/code-explorer.png)

## Before you start

- Compiling Arduino code needs `arduino-cli`:

  ```text
  winget install ArduinoSA.CLI
  arduino-cli core install arduino:avr
  ```

- Compiling ESP32 code needs the Visual Studio C++ tools (MSVC); in the headless package on Linux, `g++-multilib`.

Details: [1. Getting started](01-getting-started.md#to-compile-your-own-code-optional).

## Explorer: boards and code folders

The explorer on the left has two sections:

- **BOARDS**: every programmable board of the project and of the open world. Each board's code is kept in its own folder inside the project (or the world).
- **MY CODE FOLDERS**: folders on disk. New folders open in `Documents\RobotWin\Kod`. Every folder you open from disk is listed here too (e.g. an Arduino IDE sketch folder).

The buttons above the explorer:

| Button | What it does |
| --- | --- |
| New file | Adds a `.ino`, `.h`, `.cpp` … to the selected folder |
| New code folder | Opens a new sketch folder on disk |
| Open folder | Adds any code folder on disk to the list |
| ⋯ | Import, save to disk, zip, rename, delete |

Right-clicking a folder or a file gives:

- **New file…**, **New folder…**: adds a file or a subfolder such as `src/`.
- **Import file…**, **Import folder…**: copies files or folders from elsewhere. Dragging files from Explorer onto the explorer works too.
- **Upload to board**: loads the folder onto the board you pick.
- **Save to disk (as an Arduino sketch folder)…**: saves it anywhere.
- **Export as zip…**.
- **Show the folder in Explorer**, **Rename**, **Delete**.
- **Remove from the list (stays on disk)**.

A file on disk is saved with **Ctrl+S** and before a build; until then a dot stands beside its name. Closing the app asks about unsaved files, and they come back after a crash. With **Settings → Saving and backup → Save code files while typing** on, a file is saved when the typing stops.

When another program (an editor, `git pull`) changes the file:

- if you typed nothing in it here, the page shows it as it is now,
- if you did, the title says **changed on disk** and saving puts the two texts side by side: **Keep the disk's** or **Keep mine**. With the second, a copy of the disk's text stays in the backup folder.

A file keeps its encoding and its line ends. A deleted file or folder goes to the Recycle Bin.

### Multi-file sketches

A sketch can have several files: the main `.ino`, `.h` / `.cpp` files next to it and subfolders under `src/`. They are compiled together as one sketch, on the Uno / Nano and on the ESP32 alike. Files added to a board's folder are saved in the project file.

## Step by step: your first code

1. Pick a board or a code folder in the explorer.
2. If the folder is empty, pick a template from the **Example** list, e.g. **Blink (D13 LED)**.
3. Pick the board to load onto from the **Board** list. It lists every Uno, Nano and ESP32 of the project and of the open world.
4. Press **Compile** or **F7**. The build output appears in the **Compiler** tab below. Errors are explained in Turkish; the file with the error opens and the line is marked.
5. Press **Upload to board and run** or **F5**. The folder's code is copied into the board, compiled, and the simulation starts. If the board is in a world, the world starts running. When the board holds other code, nothing is asked: the new code goes on at once, and **Undo** on the notice in the corner puts the board's code back as it was, built, and runs it again (if the board's code has not changed meanwhile).
6. See the `Serial.print` output in the **Serial monitor** tab. Type in the box below and press **Send** to send data to the board.

The explorer and the bottom tabs (Compiler, Serial monitor, Variables, Registers, Timeline, Libraries) are panels as on the other pages: drag one by its header or tab to the other side, the bottom or a window of its own (a second screen too), minimize it to a strip or hide it; the layout is kept and goes into the workspaces. The bottom pane starts closed; clicking a tab or building opens it.

The other toolbar buttons stop the simulation and reset the board.

Every build writes what it was made with into the board's code in the project: the compiler's and the board core's versions, e.g. `arduino-cli 1.6.0 · arduino:avr 1.8.8` (hover over the build status to see it). When the project is built on another computer or with an updated compiler, the **Compiler** tab says so first: the same code can give a different binary with another avr-gcc.

## Find and replace

**Ctrl+F** opens a find bar at the editor's top right (a one-line selection is what it looks for), and **Ctrl+H** adds the replace row. **F3** and **Shift+F3** step through the matches, and **Esc** closes the bar. Match case, whole word and regular expressions can be picked (`$1` groups in the replacement). Every match is filled under the code and marked along the right edge; the counter reads 3 / 12. **Replace all** is one undo step. The keys can be moved in Settings › Shortcuts.

## Code completion and signature help

The editor reads the board's real header files:

- for the Uno / Nano, the Arduino AVR core, the installed libraries and the sketch folder;
- for the ESP32, the simulation layer.

![Code completion: typing Serial.pr offers print and println, with their signatures and a description on the right](../../images/en/code-complete.png)

The completion list opens:

- after `.`, `->` and `::` (e.g. `Serial.` → `print`, `println`, `begin` …);
- after `#include <` (the headers you can use);
- anywhere with **Ctrl+Space**.

The list knows your own functions, variables and `#define`s too. It knows a variable's type, so `kol.` lists the members of the `Servo` class.

Use:

- **↑ ↓** to choose; **Enter** or **Tab** to insert; **Esc** to close.
- The panel on the right shows the chosen item's signature and a short description.
- Opening a parenthesis shows the function's parameters above the line, with the one you are typing in bold. **Ctrl+Shift+Space** brings them back.

**From pin to part:** with the caret on a pin (a number given to a pin call such as `digitalWrite(9, …)`, or a name used in one such as `#define LED 13` or `const int TRIG = 9;`, at its definition as well as where it is used) the line below gives the board pin and what it is wired to: "IO25 → R1". That part is selected in the circuit, on the PCB and in the Montaj too (the views stay; Settings → World and editing → Cross-selection). A variable never given to a pin call (`int speed = 9;`) is not taken for a pin.

## Arduino libraries

The **Libraries** tab below searches the Arduino library index. The index holds about 10 000 libraries and is read from `arduino-cli`'s list on your PC.

- Type a name or a header in the search box, e.g. `servo`, `lcd i2c`, `dht`, `Servo.h`.
- **Install and add** downloads and installs the library with `arduino-cli lib install` and adds its `#include` line to the code.
- An installed library's header buttons (e.g. `Servo.h`) add the `#include` line; **Remove library** removes the library.
- If the index was never downloaded, **Download the library list** runs `arduino-cli lib update-index`.
- A header in the code that no installed library provides (e.g. `#include <Servo.h>`) is flagged, and the tab shows the library that provides it.

ESP32 boards use installed Arduino libraries too:
- When a sketch includes a library's header (`#include <AccelStepper.h>`), that library is found and compiled with the sketch against the simulation layer. Its own dependencies are found too.
- The simulation layer's own headers (`Wire.h`, `Servo.h`, `WiFi.h` …) come first.
- A changed or updated library rebuilds the sketch.
- Addressable LED strips (WS2812B / NeoPixel) work in both modes: `rgbLedWrite`, the RMT functions (`rmtInit`, `rmtWrite`) and the `Adafruit_NeoPixel` class. `Adafruit_NeoPixel.h` is RobotWin's own, written on the RMT; the real-board build uses it too, and prefers an installed Adafruit library when there is one. The LEDs of a strip whose DIN is wired to the board's GPIO take the colours sent and draw current by their colours.
  - The data level is checked. A 5 V strip's datasheet asks for VIH = 0.7·VDD (3.5 V), and an ESP32's 3.3 V is below it. Since it works on most strips, the strip still lights, but the event log warns once (a 74AHCT125 level shifter, or feeding the first LED from ~4.3 V through a diode, is suggested). Data below half the strip's supply is not read at all. The next strips of a chain get their data from the strip before them, at its own supply.
  - It works on the Uno / Nano too: every edge the cycle-counted bit-bang loop of Adafruit_NeoPixel (or your own) makes on the pin happens on its exact cycle in the emulator. The strip reads these edges as a real WS2812B does: a high pulse shorter than 0.5 µs is a 0, a longer one a 1, and a low of more than 50 µs latches the frame. A pulse with broken timing drops the frame.
- Rotary encoders are counted with the ESP32's pulse counter (PCNT) in both modes: ESP-IDF's `driver/pulse_cnt.h` (units, channels, edge and level actions, limits, watch points). Wire an encoder motor's C1/C2 outputs to two GPIOs; with ×4 decoding the count matches the encoder in the circuit edge for edge. `ESP_ERROR_CHECK` on a failed call prints the error and restarts the board, as on the chip.
  - The glitch filter (`pcnt_unit_set_glitch_filter`, up to 12.8 µs) works in the fast mode as on the hardware. A new level counts only once it has held for the filter's width, so a shorter pulse is not counted at all.
  - A PWM the board drives on a pin itself (LEDC or MCPWM) is counted by a pulse counter on the same pin, as the GPIO matrix does on the real chip. When the frequency or duty changes, the count goes on with the new timing.
  - Fast pulses from outside (a signal generator, a flow sensor, an encoder turning fast) are not lost either: the circuit records the moment each pin the board reads crosses its threshold, and the board takes those edges in time order. Pin interrupts, the pulse counter and MCPWM capture see every edge; a capture takes the edge's own time. In both modes a 10 kHz square wave counts 5000 in half a second.
- To drive motors, the ESP32's MCPWM works in both modes: ESP-IDF's `driver/mcpwm_prelude.h` (timer, operator, comparator, generator, dead time). A half bridge's two pins get the complementary PWM with its dead time.
- `ledcWrite` (servo and ESC writes included) waits, as on the chip, until the channel's previous duty update lands at the end of its PWM period. A loop that writes a 50 Hz servo more often than every 20 ms drops to 50 Hz; in a fast control loop, write the servo only every 20 ms.
- The sleep modes work in both modes. `esp_deep_sleep_start()` powers the board down; the timer, EXT0, EXT1 (several pads) or a touch starts it again, with its `RTC_DATA_ATTR` variables and the chip's clock kept. `RTC_NOINIT_ATTR` variables are still there after `ESP.restart()` too. `esp_light_sleep_start()` sleeps until the timer, EXT0, EXT1, a touch or a pin level chosen with `gpio_wakeup_enable` wakes it, then carries on where it was: `esp_sleep_get_wakeup_cause()` names the source and `millis()` goes on by the time slept. Asleep the board draws little current (10 µA in deep sleep, 0.8 mA in light sleep), so battery life comes out as in reality.
- Other libraries that reach into the ESP32's registers directly may not exist in the simulation layer. Then the error names the library that did not compile.

![An ESP32 sketch built with an installed library](../../images/en/code-esp32-libraries.png)

## Arduino templates

| Template | What it does |
| --- | --- |
| Blink (D13 LED) | Blinks the LED on D13 once a second |
| Brightness with PWM (D9) | Slowly raises and lowers the power of the LED or motor on D9 |
| LED with button | The LED on D13 lights while the button on D2 is pressed |
| Analog read + serial | Reads the voltage on A0 and prints it to the serial monitor |
| HC-SR04 distance | Prints the distance in cm from an ultrasonic sensor |
| Obstacle-avoiding vehicle | Avoids obstacles with an HC-SR04 and two motors |
| Line follower (2 sensors) | Follows a line with two TCRT5000 |
| I²C scanner | Finds the addresses of the devices on the I²C bus |
| MPU-6050 acceleration | Reads the accelerometer and gyroscope values |

New code for ESP32 boards starts with an ESP32 Blink that blinks the LED on GPIO2.

## How does the Arduino work?

Your code is compiled with the real `avr-gcc` (through `arduino-cli`). The resulting HEX file runs step by step with the circuit on a cycle-accurate **ATmega328P emulator**. Supported:

- The whole instruction set and interrupts
- Digital pins, external interrupts and pin-change interrupts
- Timer0/1/2 and PWM (`analogWrite`)
- Serial port (USART), ADC (`analogRead` reads the real voltage in the circuit), EEPROM, watchdog
- I²C (TWI); the SSD1306 OLED, PCF8574 + HD44780 LCD and MPU-6050 modules really answer
- The modules' interrupt pins: the GY-521's INT, the GY-271's DRDY and the ADXL375's INT1 drive the board's pin at every measurement, the MCP2515's INT at every message
- SPI (master): `SPI.transfer` clocks the byte out bit by bit on D13 (SCK) and D11 (MOSI) at the rate and mode set, reading D12 (MISO); an MCP3008 or BMP280 with its CS on any pin answers in the circuit

> Tip: if you have a `.hex` file compiled in the Arduino IDE, load it directly with **Load HEX…** in the **Board pins** tab on the **Circuit** page.

The program and the circuit share one clock. The Uno runs to the cycle that belongs to the end of each time slice; an instruction that ran over into the next slice is taken off that slice. So `millis()` never drifts from the circuit's time: after one second the program is at exactly 16 000 000 cycles. On the inputs every edge comes at its own cycle: the circuit runs after the program, so what a wire did is known a slice (50 µs) later, and every level change is handed to the core exactly that much later, at its own cycle. The times between edges (a `SoftwareSerial` frame's bits, a pulse's width, an encoder's two channels) are the wire's to the cycle; pin-change and external interrupts fire at the edge's own cycle.

### Arduino compatibility

The Arduino functions and the libraries that come with the AVR core are tried with a real sketch (`CoreSim/tests/RobotTwin.CoreSim.Tests/Fixtures/arduino-compat.ino`, built with `avr-gcc`). The sketch is sent a letter over the serial port and its inputs are driven at set moments; the result is read from what the sketch prints and from the chip's own pin record (what the timeline shows). The table is what those tests give (`ArduinoCompatTests`).

| Function / library | What was tried | Result |
| --- | --- | --- |
| `tone(8, 1000)` | the frequency on D8, over 60 ms | 1000.1 Hz, 61 periods |
| `SoftwareSerial` (9600) | sends "Merhaba" on D11, reads "Selam" given on D10 | "Merhaba" decoded from D11, "Selam" read |
| `SoftwareSerial` (38400), in a world | sets an HC-05 up in its AT mode (D11 → RXD, TXD → D10, EN on 3V3) | all four answers right (`Hc05Tests`) |
| `pulseIn(7, HIGH)` | a 1234 µs pulse on D7 | 1229 µs (the library works the time out from a loop count) |
| `attachInterrupt(…, FALLING)` | 25 falling edges on D2 | 25 |
| `analogWrite` | D3, D5, D6, D9, D10, D11 | D5 and D6 at 976.6 Hz, the others at 490.2 Hz; duty by the value |
| `micros()`, `delay(10)` | how long the delay is | 10 012 µs |
| `delayMicroseconds(250)` | a square wave on D12 with two delays | 509.7 µs period (with `digitalWrite`'s own time) |
| `EEPROM.put` / `get` | a `float`, `long`, `char[8]` struct | read back as written |
| `Wire` | scanning addresses 1–126 | 0 on an empty bus; 2 with an MPU-6050 and a BMP280 |
| `SPI` | an MCP3008's CH0 (CS on D10, 1 MHz, mode 0) | 256 at 1.25 V; 24 clocks, 01 80 00 on MOSI; 676 from an Uno's 3.3 V in the circuit |
| `Serial.parseInt`, `readStringUntil` | "123 abc" and a line end | 246 and " abc" |
| `INPUT_PULLUP`, `analogRead(A0)` | 2.5 V on A0 | 512 |

## Debugging: breakpoints, steps, variables

You can follow Arduino Uno and Nano code, and ESP32, Raspberry Pi Pico and STM32 sketches running in the fast mode, line by line. When the board reaches a breakpoint, what it runs in stops at the same instant: the simulation on the **Circuit** page, or the **World**. You see the code, the circuit's voltages and currents, the cables and the parts in the world at one moment of simulated time.

1. Open the board's code and click the number of the line you want to stop on. A red dot appears. A dot on a line without code (a comment, a blank line, a declaration) stops at the next line that has code. A dot on a line where the program can never stop is drawn as a hollow ring.
2. Build and load the code with **Upload to board and run** (F5). The line information comes with the build: breakpoints work only in programs built here.
3. When the board reaches the line it stops:
   - a yellow arrow and band mark the line;
   - the bar above names the place, the function and the simulated time;
   - the **Variables** tab shows your code's global and `static` variables with their values at that moment;
     - above them, the **Call stack**: the function it stopped in at the top, its callers below, each with its file and line. Functions the compiler put inside their caller (inlined) get a line of their own too (`loop()` and your helpers often live inside `main()`); a real call is unwound from the return address and the registers its caller left on the stack. Stopped in an interrupt handler, the top line names the interrupt (`TIMER0_OVF interrupt`) and the code it interrupted is below, at the instruction it resumes;
     - a click on a line picks that frame: the editor goes to its line and the list starts with that function's parameters and locals and their values. The address column says where a value is (`r24`, `r16–r17`, `0x08F2` on the stack, or a "value" the compiler computes from others); one the compiler does not keep at that point reads "— (optimized out)";
   - the **Registers** tab shows the ATmega328P itself:
     - on the left, the core: PC, SP, SREG's flags (`I-----Z-`), the X/Y/Z pointers, R0–R31 and the cycle count;
     - on the right, the peripherals' registers by name, grouped (ports, timers, interrupts, ADC, USART, SPI, TWI, EEPROM): value, binary, address and the names of the bits that are set (`RXC0 UDRE0` in `UCSR0A`, say). A 16-bit pair (TCNT1, OCR1A, UBRR0, ADC, SP) is also given as one number;
     - values that changed since the last look are orange, so you see at a glance what a step did to the hardware;
     - looking does not touch the hardware: a real read takes the byte out of UDR0, latches TCNT1's high byte and clears SPIF; this one does none of that;
   - the **Memory** tab shows the chip's three memories, sixteen bytes a line, in hex and as text:
     - **SRAM**: the whole data space; 0x0000–0x00FF the registers and I/O (faint), from 0x0100 up the program's variables and strings, from RAMEND (0x08FF) down the stack (in the accent colour); at the top the stack's size now and SP;
     - **Flash**: the program itself, each instruction word low byte first; at the top how much of the 32 KB the program takes;
     - **EEPROM**: 1 KB, erased bytes 0xFF; at the top how many bytes are written;
     - typing a hex address in the address box and pressing Enter goes there, ▲ ▼ step through 2 KB pages; bytes that changed since the last look are orange. Like the Registers tab, reading does not touch the hardware;
   - on an ESP32 running in the hardware-compatible mode these two tabs show the Xtensa chip: **Registers** both cores' (PRO, APP) PC, PS, SAR, window base and a0–a15 of the window in view; **Memory** the address space from the data RAM (0x3FFAE000) on, `--` where a read would touch the hardware (the peripherals, the flash through the cache). The chip does not stop while it is read;
   - the **Timeline** tab is a logic analyzer clipped onto the chip:
     - from the program's first instruction it records every level change of every pin (outputs when the program writes them, inputs when the circuit drives them) and every interrupt's entry and `RETI`, to the cycle;
     - each pin that moves or drives is a trace, each interrupt serviced (`TIMER0_OVF`, `USART_UDRE`, `INT0`…) a row with a bar for each run of its handler;
     - the right column measures: a pin's last full period and its high time (`56.6 Hz · high 1.03 ms`), an interrupt's count and longest run (`19× · longest 5.9 µs`);
     - the wheel zooms around the pointer, dragging scrolls back, a double click returns to now; the pointer's time is read out at the top;
     - one time axis with the scope: **Match the scope** brings the timeline to the seconds the circuit's oscilloscope shows; the instant you point at in one is marked in the other by a dashed accent line (on the timeline an arrow at the edge shows the way when it is outside the window);
     - PWM pins driven by a timer are not edges here (the hardware toggles them without the program): their row gives the frequency and duty they have now. While the TWI is on, A4/A5 are not traced bit by bit.
4. Go on from there:

| Button | Shortcut | What it does |
| --- | --- | --- |
| **Continue** | F5 | Runs the program, the circuit and the world to the next breakpoint |
| **Step** | F10 | Goes to the next line; functions it calls (such as `delay`) run through |
| **Into** | F11 | Goes into the called function, to its first line in your code |
| **Out** | Shift+F11 | Runs until the current function returns |
| **Stop at line** | — | Stops the running program at its next line of your code |
| **Unified view** | — | Shows the code, variables, registers, timeline and serial monitor at once: variables and registers stacked on the right, timeline and serial monitor below. Press it again for the previous layout |

The values also refresh while the board runs. A value that changed since you last looked is shown in orange. You can also resume a stopped world with **Continue** on the **World** page.

![The servo arm stopped at a breakpoint: line 29, the variables and the status bar](../../images/en/code-debugger.png)

![Unified view: the code in the middle, variables and registers on the right, the timeline below](../../images/en/code-debug-unified.png)

> In code compiled with `-Os`, the compiler merges some lines or inlines them into others, so steps sometimes go in a different order than you expect.

### ESP32, Pico and STM32 (fast mode)

These boards' sketches run natively on the computer's processor. The build puts a small call at the start of each line that tells the runtime the running task has reached it. Breakpoints, Continue and Step work with the same buttons:

- When a task (`loop()`, tasks started with `xTaskCreate`) reaches a breakpoint's line, it stops before that line runs. The circuit, the world and the other boards stop at the same simulated instant.
- While the board waits, its time stands still too: on Continue the sketch goes on from the instant it stopped at.
- **Step** stops at the next line any task reaches. The line information has no calls or returns, so the three step buttons do the same.
- Interrupt handlers (`attachInterrupt`, timers) do not stop.
- Variables, registers, memory and the call stack are not shown as they are for the Uno / Nano.
- A sketch built before the line calls came in does not stop: build it again with **Upload to board and run**.

The ESP32's hardware-compatible mode has no breakpoints.

Through the API, `debug.breakpoints`, `debug.state`, `debug.continue` and `debug.step` do the same. `sim.step` ends at a breakpoint and says where in its `break` field.

## How does the ESP32 work?

ESP32 code (a sketch) is compiled natively on your PC with MSVC (with g++ on Linux) and runs in step with the circuit. The first build takes a while because the ESP32 hardware layer is built too; later builds come quickly from the cache.

Supported:

- `pinMode`, `digitalRead/Write`, `attachInterrupt`
- `analogRead` (with attenuation and resolution settings), `analogWrite`, `ledc*` PWM (`ledcFade…` and `ledcOutputInvert` included), `dacWrite`, `touchRead`, `touchAttachInterrupt`, `sigmaDeltaAttach`, `tone`, `pulseIn`
- IDF drivers: `driver/ledc.h`, `driver/adc.h`, `esp_adc_cal.h`
- `WiFiMulti`, `AsyncUDP`, `ArduinoOTA`; path patterns (`UriBraces`, `UriGlob`, `UriRegex`), passwords and chunked replies in `WebServer`; `MD5Builder`, `SHA1Builder`, `SHA2Builder`, `SHA3Builder`, `HMACBuilder`, `PBKDF2_HMACBuilder`, `base64`
- Hardware timers, `millis`, `micros`, delays
- FreeRTOS tasks, queues, semaphores, software timers (`xTimer…`), event groups, stream and message buffers; `esp_timer` and `Ticker`
- `Serial`, `Wire` (I²C), `EEPROM`, `Servo` / `ESP32Servo`
- `WiFi` (a virtual network inside the world; no Internet), BLE (basic features), Bluetooth serial (`BluetoothSerial`), **Bluepad32** (PS5, PS4, Xbox controllers)
- **ESP-NOW** (`esp_now.h`): short messages between boards without a router (250 bytes at most). As with the real driver, first `WiFi.mode(WIFI_STA)`, then `esp_now_init()`. A unicast send goes only to a peer added with `esp_now_add_peer` (the broadcast address FF:FF:FF:FF:FF:FF is added as a peer too). Frames cross the world's radio medium with its distance, walls and fading. A unicast send waits for its acknowledgement and is retried up to 7 times, and the send callback reports success or failure. A broadcast always reports success. Both the ESP-IDF 4 and 5 callback forms are accepted.
- **Isolation:** in the fast mode each sketch runs in its own sandboxed process. It cannot reach the network or your files. If a sketch crashes or closes its process, the app stays open: only that board restarts and the event log says why. So the ESP32 code of a project you got from someone else cannot touch your PC either. When the sandboxed process cannot be had (the sketch's process host is missing, or Windows refuses the sandbox), the event log says so and where the sketch runs; the sketch of a file from the internet or another computer that you have not trusted then does not run at all, and its board stays off. Select the board while the world runs: its inspector says where each of its sketches runs (in the sandbox, in its own process, on the emulator or inside the app; the last in the warning colour).
- **Memory budget:** the fast mode runs on the PC's memory. The sketch's `malloc`/`new` allocations and task stacks are counted against a real board's heap, and `ESP.getFreeHeap()` drops by them too. The event log warns when the sketch nears a real ESP32's ~289 KB of free heap and when it passes it: the board would have run out of memory there.

- `SPI`: SPI devices (the MCP3008 ADC, a BMP280 on SPI …) connect to the SPI bus in the circuit.

## A real ESP32 board: two run modes

In the ESP32 board's inspector, **Run mode** has two choices. On the Code page the badge beside the board picker always shows the target board's mode (**Fast simulation**, **Hardware-compatible**; **AVR emulation** on Arduino boards); clicking it on an ESP32 in the project or a world switches to the other mode (undoable; while the simulation runs it takes effect at the next start):

- **fast simulation** (the default): the way described above. For scenes with many ESP32s and quick trials.
- **hardware-compatible**: the sketch is compiled with Espressif's real ESP32 toolchain (Arduino-ESP32 3.3.13, `xtensa-esp32-elf-gcc`); the output can be flashed to a real board. In the circuit simulation this firmware, exactly as it would go to the chip, runs on RobotWin's own Xtensa emulator: both cores, FreeRTOS, the ROM, and the GPIO, LEDC (PWM), ADC, DAC, touch pads, timers, watchdogs, Serial, Serial1 and Serial2 (both ways), I2C (Wire) and SPI, with the modules wired to the board, at register level, so `analogRead` gives the codes a real chip gives (its dead zone near 0 V, its bend near 3.1 V) and the serial monitor shows the baud the real UART achieves (115942 for 115200). The first run after a change builds the sketch for the real chip in the background and runs as the fast mode meanwhile; the next run is on the emulator. The event log says which engine runs. The same holds in the world simulation. Not modelled yet: Wi-Fi/BLE and the camera; a sketch that includes them (WiFi.h, esp_now.h, BLEDevice.h, esp_camera.h …) runs as the fast mode and the event log says why.

In either mode, with an ESP32 chosen on the Code page, the **Real board** menu does this:

1. **Install the ESP32 toolchain**: only the first time. About 1.3 GB is downloaded, 4 GB installed. It goes into RobotWin's own folder and does not touch your Arduino IDE.
2. **Build for the real board**: errors show on the sketch's lines; the status line gives the flash and RAM use.
3. **Upload to the real board → COMx**: boards connected by USB are listed; picking one builds the sketch and writes it with `esptool`. The board enters upload mode by itself; if it does not, hold its BOOT button during the upload.
4. **Export the merged image (.bin)**: bootloader, partition table and application in one file, written at address 0x0 by web flashers or `esptool`.

**Gamepad sketches (Bluepad32):** a sketch with `#include <Bluepad32.h>` is built for the real board with Bluepad32's own Arduino-ESP32 core (Bluepad32 4.1.0 by Ricardo Quesada; BTstack inside). **Install the Bluepad32 core** on the menu downloads it once (about 800 MB, 2.7 GB installed; into a separate, short folder, because this core hands the compiler some 180 include paths and a long folder takes it past Windows' command-line limit). **Build for the real board** and **Upload to the real board** then choose this core by themselves. As the core is based on Arduino-ESP32 2.x, RobotWin adds a small compatibility header on top of the sketch's file while building: 3.x calls such as `ledcAttach(pin, …)` and `ledcWrite(pin, …)` go to the 2.x calls through a channel per pin. You do not change your sketch, and error messages still give your own line numbers. This core makes no merged image; the upload writes the four files one by one, and for the emulator RobotWin lays them at their offsets into one image. In the hardware-compatible mode a Bluepad32 board runs on the emulator with the firmware's own Bluepad32 and BTstack: DualShock 4, DualSense and Xbox controllers are found, pair and send their reports as real ones do.

**Sketches the fast mode cannot build:** when the fast mode cannot build a library (FastLED 3.10's GCC-only code, an IDF header the fast mode lacks), the board runs in the hardware-compatible mode by itself: at once when the real-chip build is cached, otherwise it is built in the background and used on the next run. The events say why ("The fast mode cannot build this sketch (…)"). The fast mode's failure is remembered for the same sketch, HAL and libraries; it is not tried again until the sketch changes. This needs the ESP32 toolchain installed and a sketch whose peripherals the emulator has.

The detailed plan of the two modes and the emulator's stages: [The two ESP32 run modes](../../ESP32_MODES.md).

### ESP32 compatibility

**CAN bus:** two ways. The **MCP2515 CAN module** (the controller, an 8 or 16 MHz crystal, a TJA1050 transceiver) is driven over SPI, the same on Uno, Nano, ESP32, Pico and STM32 boards. The ESP32's own CAN controller (TWAI) is used through ESP-IDF's `driver/twai.h` API: `twai_driver_install`, `twai_start`, `twai_transmit`, `twai_receive`, `twai_get_status_info`, `twai_read_alerts`; the board's TX and RX pins go to the CTX and CRX pins of an **SN65HVD230 CAN transceiver module**. Modules whose CANH and CANL are wired together are on one line:

- a frame takes as long as its bits, stuff bits included, take at the sender's rate (a 3-byte frame at 500 kbit/s ≈ 140 µs);
- of the nodes sending at once the lowest identifier wins (arbitration), the other follows;
- the other nodes at the same rate receive the frame; when none acknowledges it (a lone node, a different rate, all of them listen-only) the sender sees an ACK error, its error counter goes up by 8 (stopping at 128) and it tries again (except in the MCP2515's one-shot mode and TWAI's no-ACK mode);
- the MCP2515's modes (configuration, normal, sleep, loopback, listen-only), the bit timing from CNF1–3, the masks, six filters and rollover into RXB1; TWAI's acceptance filter, transmit and receive queues;
- the MCP2515's INT pin is low while an enabled interrupt is waiting (`CANINTE`, `CANINTF`); follow it with `attachInterrupt` or with `digitalRead`.

Validation (`CanBusTests`): a frame's stuffed bit count and time; arbitration; a lone node's ACK error and error counter; a rate and a filter that keep a frame out; two ESP32 boards through two MCP2515 modules, 14 frames in order; the ESP32's TWAI and an MCP2515 on another board answering each other.

**ESP-IDF projects:** a program written with ESP-IDF's own API (`app_main`, `gpio_set_level`, FreeRTOS), no Arduino, built with `idf.py build`, runs too. Give the ESP32 board's `firmware` parameter the project's folder, the project_description.json in its build folder, or the `.elf` itself; RobotWin runs the program's ELF (with its merged flash image when a `flash_image.bin` or `<name>.merged.bin` is beside it) on the Xtensa emulator as the real chip would. Through the API, `firmware.set {board, path}` takes the same paths. CI builds the `tools/espidf/hello` project in Espressif's official image and runs it on the emulator (`RealIdfTests`): `app_main` runs, its `printf` lines come out of UART0 and GPIO2 blinks every 100 ms. Programs built with ESP-IDF's defaults use newlib's stdio from the chip's ROM; the emulator runs those as the chip's own code from the ROM ELF ESP-IDF installs (`esp32_rev300_rom.elf` in `esp-rom-elfs`). It is found by itself under `~/.espressif/tools/esp-rom-elfs` (or `IDF_TOOLS_PATH`); anywhere else, put its path in the `RW_ESP32_ROM_ELF` environment variable.

Like the Arduino table: whether each feature works in the two modes, how it was tried, and its known limit. The fast mode builds the sketch for the PC with MSVC (Visual Studio C++ tools needed); the hardware-compatible mode builds it for the real chip with Espressif's toolchain (Arduino-ESP32 3.3.13) and runs it on our own Xtensa emulator. The classes in the "Test" column are in `CoreSim/tests/RobotTwin.CoreSim.Tests`; most hardware-mode rows run a real firmware (`RW_ESP32_…_ELF`) and report **skipped** without the toolchain (see [Testing](../../TESTING.md)). What the two modes give on the same template is compared with `--esp32-compare report.md`.

| Feature | Fast mode | Hardware-compatible | How it was tried | Known limit |
| --- | --- | --- | --- | --- |
| GPIO, `attachInterrupt` | ✓ | ✓ (GPIO matrix, Schmitt input, IDF's GPIO ISR service; the RTC pads' pulls from their RTC_IO registers) | `Esp32EmulatedBoardTests`: ten rising edges on GPIO4 counted exactly; `Esp32SocPeripheralTests`: GPIO4's pull | |
| GPIO registers (`GPIO.out_w1ts` …), port register pointers | ✓ | ✓ | `Esp32Tests`: OneWire's and BusIO's way | in the fast mode what is written through a pointer reaches the pin at the sketch's next HAL call |
| `analogRead` (ADC) | ✓ (ideal line) | ✓ (Espressif's characterisation) | the dimmer reads a 10k/4.7k divider within 5 mV | the two modes give different raw codes for the same voltage (fast mode 1.0 V → 1241); the calibrated voltage is the same |
| `ledc*`, `analogWrite`, `Servo` | ✓ | ✓ (LEDC registers, hardware fade) | the dimmer's 5 kHz PWM; servo pulses in the library's ticks; `SketchDriverTests`: a fade's time, an inverted output | the hardware runs the fade: the sketch does not wait, an interrupt marks its end |
| `dacWrite`, `touchRead`, `touchAttachInterrupt` | ✓ | ✓ | 75 untouched, 13 with a finger; the interrupt comes at the touch and at the release | values pass IDF's 10 ms software filter; the first `touchRead` waits for the measurement |
| `Serial` (UART0–2) | ✓ (bit by bit on the pins) | ✓ (FIFO, baud rate; bit by bit on the pins: the GPIO matrix or the IO_MUX's UART function) | an echo firmware prints a long line from the FIFO; UART2 at 9600 baud; `UartPinTests`: a wire from IO17 to IO16 brings 8 characters back in 8.3 ms, an ESP32 and a Pico talk over crossed wires, a GPS's NMEA is read off the wire | in the fast mode `begin()`'s pins and frame (`SERIAL_8N1` …) are used; the TX pin belongs to its UART |
| `Wire` (I²C) | ✓ | ✓ | a scan, repeated START, 40 bytes past the 32-byte FIFO, NACK from a missing module | |
| `SPI` | ✓ | ✓ | a byte, a 16-bit word, a 40-byte buffer; 0xFF while not selected | |
| RMT (NeoPixel) | ✓ | ✓ | `rgbLedWrite`, `rmtWrite`, Adafruit_NeoPixel bytes | |
| PCNT (encoder) | ✓ | ✓ | a JGA25 encoder decoded ×4 edge for edge; the watch point at 100 | |
| MCPWM | ✓ | ✓ | a 20 kHz complementary pair with 2 µs dead time (26 % / 66 %); the event callbacks (`on_empty`, `on_full`, `on_stop`, `on_reach`) at their ticks: a 10 kHz timer's 1000 zeros in 100 ms, an up-down timer's comparison passed twice a period | no sync or carrier |
| MCPWM fault and brake (`driver/mcpwm_fault.h`) | ✓ | ✓ (FAULT_DETECT, FH_CFG0/1, FH_STATUS, interrupts) | `Esp32Tests`: an active-low fault on GPIO4 trips two operators one shot, one recovered once it is gone; with a software fault a real-chip build gives the same result | a cycle-by-cycle brake lets go as the fault ends (on the chip at the next zero or peak) |
| The legacy MCPWM driver (`driver/mcpwm.h`: `mcpwm_init`, `mcpwm_set_duty`, dead time, capture) | ✓ | ✓ (IDF's legacy driver) | `Esp32Tests`: five outputs of three timers and a capture; in a real-chip build both modes give the same frequencies and duties (counting up-down a 2 kHz request runs at 1002 Hz: the driver writes `res/f − 1` as the peak) | no carrier, fault or sync; not with the new driver at once (nor on the chip) |
| MCPWM capture (`driver/mcpwm_cap.h`) | ✓ (the circuit's edges at their own times) | ✓ (capture timer, channels, interrupt) | `Esp32Tests`: an external 2 kHz 30 % signal and the chip's own 1 kHz 25 % LEDC; in a real-chip build both modes alike: 80 MHz, period 80000, high 20000 ticks | in the hardware-compatible mode external edges are as exact as the board's circuit samples |
| MCPWM sync and carrier (`driver/mcpwm_sync.h`, `mcpwm_operator_apply_carrier`) | ✓ | ✓ (TIMERn_SYNC, TIMER_SYNCI_CFG, CARRIERn_CFG) | `Esp32PcntTests`, `Esp32SocPeripheralTests`: timer B is loaded with phase 250 on timer A's zero, so B's zero comes 750 µs after A's; software and GPIO sync, the capture timer too; a 1 MHz carrier chops a 50 % PWM to 25.1 %. In a real-chip build both modes give the same numbers; as IDF 5.5 sets the group clock to 80 MHz, a carrier under 625 kHz is refused as the real driver does. The circuit sees an output by its frequency and duty, so a sync sets when events and captures come and the phase between timers of one period; a carried output comes at the carrier's frequency with its duty averaged over the PWM period. |
| FreeRTOS (tasks, queues, semaphores) | ✓ | ✓ (two cores, inter-core interrupts) | the dimmer and every hardware firmware | |
| Software timers (`esp_timer`, `Ticker`, `xTimer`), event groups, stream and message buffers | ✓ (on their own microsecond, beside a `loop()` that never waits too) | ✓ (the firmware's own kernel) | `SketchTimerTests`; the same line in both modes with the real chip build | no `ESP_TIMER_ISR` (Arduino-ESP32's build has none either) |
| Watchdogs, panic | ✓ (task watchdog, `enableLoopWDT`; on simulated time, with IDF's messages; `abort()`, a failed `assert` and `configASSERT` too) | ✓ (interrupt and task watchdogs) | an endless loop with interrupts off: interrupt watchdog, panic report, `SW_CPU_RESET`, the sketch starts again | no interrupt watchdog in the fast mode (interrupts cannot be switched off on the PC) |
| Deep / light sleep | ✓ | ✓ | deep sleep twice for 200 ms with `RTC_DATA_ATTR` kept; light sleep 0.5 s, woken at once by GPIO4; `SketchDriverTests`: the timer, EXT0, EXT1 (any high, all low) and touch, with the pad that woke it | EXT0 and EXT1 on RTC pads only; a pad's pull resistor holds in sleep too |
| RTC memory (`RTC_DATA_ATTR`, `RTC_NOINIT_ATTR`) and the chip's clock (`time`, `gettimeofday`, `settimeofday`, `localtime`, `setenv("TZ")`, SNTP) | ✓ (on simulated time; from 1970 at power-on) | ✓ (the firmware's own newlib) | `SketchClockTests`: a counter and the clock over deep sleeps and `ESP.restart()`; the same lines in both modes with the real chip build | |
| Supply current with the radios | ✓ | ✓ | `Esp32RadioCurrentTests`: 80 mA with no radio, +50 with Wi-Fi on, +50 with the Bluetooth controller (BLE or Classic) on, +100 with both; back down when they go off (in the hardware-compatible mode from the drivers' own state) | an average: not the TX bursts' peaks (≈240 mA) |
| Preferences (NVS), EEPROM, the saved Wi-Fi network | ✓ (in the board's flash: still there after `ESP.restart()`, a watchdog reset and deep sleep; NVS's 15-character name and type rules) | ✓ | `Esp32SpiWdtTests`: a boot counter, a byte committed to EEPROM and the network `WiFi.begin` saved, over three restarts; `Esp32FlashKeepingTests`: the world stopped, saved and opened again, the counter and a file go on where they were, a new upload leaves the data partitions | the flash is kept with the world (as if the board were switched off and on); **Erase flash** in the inspector makes the board as it was on its first day |
| LittleFS, SPIFFS | ✓ (the data partition of the board's flash: a fresh partition does not mount without `begin(true)`, LittleFS has folders and 63-character names, SPIFFS is flat with 31; `WebServer::streamFile` and `serveStatic`) | ✓ | `Esp32SpiWdtTests`: the folder rule, append, listing, a file counter across a restart; `Esp32RadioTests`: `serveStatic` from LittleFS | `readString()` waits the stream timeout (1 s) at the end of a file, as the core's does |
| Wi-Fi station and softAP, UDP, TCP | ✓ (the world's virtual network) | ✓ (the firmware's own lwIP) | DHCP, UDP both ways, TCP client and server; a station joining the softAP | the internet is the world's **Internet Server** (MQTT, HTTP, NTP, DNS) |
| `WebServer`, `DNSServer` | ✓ (on the world's TCP and UDP) | ✓ (the core's libraries) | `Esp32RadioTests`: a station sends a server on a soft AP a GET, a form POST, a 404, Basic authentication (and a 401) and a chunked response; a DNS query gets its address | no Digest authentication in the fast mode |
| ESP-NOW | ✓ | ✓ (the closed libespnow's API, the world's radio medium) | `Esp32RadioTests`; the *esp32-espnow* template gives the same 29 serial lines in both modes | |
| mDNS (`ESPmDNS`) | ✓ (names and services kept by the medium) | ✓ (the firmware's own responder, the medium's multicast) | `Esp32RadioTests`; the *esp32-mdns* template gives the same lines in both modes and with the boards in different modes | |
| BLE (`BLEDevice`) | ✓ | ✓ (the firmware's own Bluedroid on the emulator's HCI controller: scanning, advertising, GATT server and client, notifications) | `Esp32RadioTests`, `Esp32BleEmulatorTests`: the real firmware's scanner finds the beacon; server and client connect, read, write and get notifications in every pairing of the two modes | Bluepad32 not yet in the hardware-compatible mode (it runs in the fast mode) |
| Bluetooth serial (`BluetoothSerial`, SPP) | ✓ (on the world's radio: a slave is discoverable under its name; a master finds it by name in Bluedroid's inquiry (an ESP32 with EIR in the first train, 1.28 s; a module without EIR once the 20.48 s inquiry ends and its name is asked for, about 21 s) or by address; with nobody there `connect()` gives up after 32 s; bytes arrive in order a connection event and their air time later; out of range the link drops after the supervision timeout; `setPin()` is the PIN of a legacy pairing with a module that asks for one (without it there is no pairing); `register_callback` events, `onData`) | ✓ (the firmware's own Bluedroid on the emulator's BR/EDR controller: inquiry (EIR), paging, Secure Simple Pairing (Just Works) or a PIN, encryption; the peer's L2CAP, SDP and RFCOMM (PN, MSC, credits) on the world's serial link: fast-mode boards, HC-05 modules, other emulated boards) | `Esp32RadioTests`: the master finds the slave by name in 1.28 s, a line goes over and its echo comes back within a few connection events; a name nobody has fails after 32 s. `BtClassicControllerTests`: inquiry, paging, SSP, the SDP record and the RFCOMM frames (with their FCS) as TS 07.10 has them; a module with a PIN; LMP's 30 s response timeout on an unanswered PIN. `Esp32BtClassicEmulatorTests` (with real-chip builds): a firmware slave and a firmware master with fast-mode peers and with each other; a firmware master reaches an HC-05 with its PIN and fails with a wrong one | no `discover()` (fast mode); in Secure Simple Pairing the peer always has no input and no output (Just Works) |
| NimBLE-Arduino (`NimBLEDevice`) | ✓ (2.6.0's API and defaults: advertising starts with the flags only, scanning is passive with the duplicate filter, a read asks `onRead()`, a write goes to `onWrite()`, a CCCD write to `onSubscribe()`; the client waits as a real one for the connection, the MTU exchange and discovery; no security or extended advertising) | ✓ (NimBLE's own host stack on the emulator's HCI controller: scanning, advertising, GATT server; the emulator finds the server's table over ATT when a client connects, and the client waits meanwhile as a real client's discovery does) | the library matrix: a NimBLE scan finds the beacon; a fast-mode `BLEClient` beside a NimBLE server connects, reads, writes and gets notifications; `BleAttDiscoveryTests`: the controller's ATT discovery; `Esp32NimbleTests`: two NimBLE boards in the fast mode (finding, reading, writing, subscribing, notifications) and the passive and active scans | |
| Bluepad32 (PS4 / PS5 / Xbox gamepad) | ✓ | ✓ (the firmware's own Bluepad32 and BTstack on the emulator's BR/EDR controller: periodic inquiry with its class filter, the PnP record (Sony / Microsoft, the product ID), HID channels, Secure Simple Pairing, the DualShock 4's 0x01/0x11 and the DualSense's 0x01/0x31 reports, calibration and firmware feature reports, lightbar, rumble and player LEDs from the output report; the Xbox controller's HID descriptor read over SDP (firmware 4.8), its 0x01 report with 16-bit sticks, its 0x03 rumble; a bonded controller switched on pages its host by itself, authenticating and encrypting first) | `GamepadCarTests`; the *ps5-car* and *ps5-plane* templates' sketches built with Bluepad32 4.1.0 (718 / 749 KB); `Esp32Bluepad32EmulatorTests` (with a real-chip build): pairing with all three models, the model and PnP IDs, stick/trigger/button values in Bluepad32's units, lightbar and rumble, leaving when switched off, reconnecting bonded when switched on | not tried on a real board (none at hand); no BLE controllers on the emulator |
| SHA and AES accelerators (mbedTLS) | — (no mbedTLS) | ✓ (SHA-1/256/384/512, AES-128/192/256) | `Esp32SocPeripheralTests`; FIPS test vectors in a real-chip build (multi-block SHA, AES encryption and decryption) | |
| RSA (MPI) accelerator (mbedTLS big numbers) | — (no mbedTLS) | ✓ (Montgomery product, plain product, modular exponentiation; up to 4096 bits) | `Esp32SocPeripheralTests`; 300/1024/2048-bit `exp_mod`, a large product and an inverse in a real-chip build | |
| TLS | — | — | | not yet (no TLS server in the world) |
| Floating point (FPU) | ✓ | ✓ (single-precision FPU; division, square root, 1/x and 1/√x too) | `XtensaCoreTests`; in a real-chip build `a / b`, `sqrtf`, `sinf`, `cosf`, `powf`, `atan2f`, `expf`, `logf`, `double` division, `printf("%f")`, `String(float)` | |
| MAC16 (16-bit multiply-accumulate) | ✓ | ✓ (40-bit accumulator, M0–M3 and their auto-incrementing loads) | `XtensaCoreTests`: GCC's `mula.aa.ll` and esp-dsp's `mula.dd.ll.ldinc` form | |
| Breakpoints, stepping | ✓ (stops at a line's start; the circuit and the world stop at the same instant; step: the next line; no variables or registers) | — | `Esp32BreakpointTests` (in an isolated process and in-process; through the API); in the app `--fault debug-e2e-fast` | not in the hardware-compatible mode |
| Upload to a real board | ✓ | ✓ | **Upload to the real board → COMx** | |

#### Third-party libraries

Each popular Arduino library was built with a small sketch of its own in both modes and run for a few seconds on a lone ESP32 DevKitC (nothing else connected): the table gives the version tried, whether it builds and prints the expected line in each mode, and what it printed. A sensor, display or reader library says what it should with nothing fitted (not found, NaN, 0 devices); the network libraries join the world's virtual network, which has no broker or time server. `--esp32-libs report.md --esp32-libroot folder` makes the table again (see [Tools](../../TOOLS.md)); the libraries are installed in the folder with arduino-cli.

| Library | Version | Fast mode | Hardware-compatible | Printed | Note |
| --- | --- | --- | --- | --- | --- |
| Arduino-ESP32 2.x calls | — | ✓ | ✓ | `duty=512 freq=5000 ticks=10` | a sketch written for the 2.x core (see Core versions) |
| `esp_timer` and `Ticker` (core) | — | ✓ | ✓ | `geciken=10,6 ticker=45,1,4 tik=95` | a 1 ms timer beside a loop that never waits; after a callback of 4.5 ms the missed calls come one after another, or are skipped |
| FreeRTOS timers, event groups, buffers (core) | — | ✓ | ✓ | `sayi=5,0,7,4 bulusma=15:14 akis=8/abcdefgh+2` | `xTimer`, `xEventGroupSync`, stream and message buffers |
| ArduinoJson | 7.4.3 | ✓ | ✓ | `{"a":1,"b":[2,3],"c":4.5}` |  |
| PubSubClient | 2.8 | ✓ | ✓ | `wifi=1 connect=1 state=0 got=rw/test=merhaba` | the MQTT broker of the world's internet server: the name resolved by DNS, the message back from the broker |
| HTTPClient (core) | — | ✓ | ✓ | `get=200 unix=1 post=200 read=200 back=sicak=1` | the world's internet server; http:// in the fast mode (https:// in the hardware-compatible mode) |
| PubSubClient (TLS, 8883) | 2.8 | ✓ | ✓ | `tls=1 connect=1 got=rw/tls=gizli` | `WiFiClientSecure` + `setInsecure()`: mbedTLS's handshake in a real-chip build; the encryption skipped in the fast mode |
| HTTPS (HTTPClient + `WiFiClientSecure`) | — | ✓ | ✓ | `https=200 unix=1` | TLS on 443; mbedTLS in a real-chip build |
| BLE (`BLEDevice`, scanning) | — | ✓ | ✓ | `isaretci=1` | Bluedroid's scanner; in the hardware-compatible mode over the emulator's HCI controller |
| NTP clock (core: `configTime`) | — | ✓ | ✓ | `ntp=1 year=2026` | pool.ntp.org resolves to the world's server; real SNTP in both modes |
| RTC memory, deep sleep (core) | — | ✓ | ✓ | `uyku=43 acilis=41 sifirlama=4 saat=1` | `RTC_DATA_ATTR` lives through sleep, `RTC_NOINIT_ATTR` through a restart too |
| C clock and calendar (core) | — | ✓ | ✓ | `2024-03-31 01:59:59 CET` | the summer-time rule, `strftime`, `mktime`, `rand` |
| SNTP (core: `esp_sntp.h`) | — | ✓ | ✓ | `saat=1 bildirim=1` | a client started before the network sets the clock in the background |
| Waking from sleep: EXT0, EXT1, touch (core) | — | ✓ | ✓ | `0:000000000 4:000000000 3:200000000 3:102000000 5:000000000` | the cause and the pads that woke it |
| Touch interrupt (core) | — | ✓ | ✓ | `okuma=75,75 birakma=1,0 dokunma=2,1` | when the filtered value crosses the threshold |
| LEDC fade (core and IDF driver) | — | ✓ | ✓ | `cekirdek=1,1,256,462` | a 500 ms fade takes 461 ms in whole steps |
| Hashes, HMAC, PBKDF2, base64 (core) | — | ✓ | ✓ | `90015098 a9993e36 f7bc83f430538424` | the values of RFC 1321, 2104, 8018 and FIPS 180 |
| WiFiMulti and a scan in the background (core) | — | ✓ | ✓ | `basla=-1 bulunan=1 durum=3 ag=RoboTwin-Lab` | |
| WebServer: path patterns, password, chunked reply (core) | — | ✓ | ✓ | `200:5=ac 401 200:girdi` | between two boards |
| Adafruit SSD1306 (+ GFX, BusIO) | 2.5.18 | ✓ | ✓ | `begin=1 w=128` | no display fitted: drawing runs, I²C unanswered |
| DHT sensor library | 1.4.7 | ✓ | ✓ | NaN | no sensor fitted |
| DallasTemperature (+ OneWire) | 4.0.6 | ✓ | ✓ | 0 devices | no sensor fitted |
| AccelStepper | 1.64 | ✓ | ✓ | `pos=400` | 400 steps: fast 595 ms, hardware 598 ms |
| mbedTLS (SHA, AES) | — | — | ✓ | `s1=a9993e36 s256=c2a908d9 … aes=69c4e0d8` | FIPS test vectors; no mbedTLS in the fast mode |
| mbedTLS (RSA, big numbers) | — | — | ✓ | `e2048=26347 e1024=35466 inv=45654 … mul=17761` | Python's `pow()` results; no mbedTLS in the fast mode |
| FastLED | 3.10.10 | — | ✓ | `r0=255 g0=1` | 3.9.x builds in the fast mode too (3.9.13 tried): FastLED on its own PC platform, the colours reaching the strip through the simulation's RMT. 3.10 and later, with their own standard library written for GCC, do not build there; the sketch runs in the hardware-compatible mode by itself |
| TinyGPSPlus | 1.0.3 | ✓ | ✓ | `lat=48.1173 lng=11.5167 sats=8` | position from NMEA sentences |
| Bounce2 | 2.71 | ✓ | ✓ | `read=1` | a free input with its pull-up |
| Adafruit MPU6050 | 2.2.9 | ✓ | ✓ | `begin=0` | no sensor fitted: not found |
| Adafruit BME280 | 2.3.0 | ✓ | ✓ | `begin=0` | no sensor fitted: not found |
| MFRC522 | 1.4.12 | ✓ | ✓ | `ver=FF` | no reader fitted |
| LiquidCrystal I2C | 1.1.2 | ✓ | ✓ | `ok=1` | the library declares AVR only; no display fitted |
| NewPing | 1.9.7 | ✓ | ✓ | `cm=0` | no sensor fitted: no echo |
| IRremote | 4.7.1 | ✓ | ✓ | `sent=1` | an NEC send |
| PID | 1.2.0 | ✓ | ✓ | `out=10.03` | one step |
| NTPClient | 3.2.1 | ✓ | ✓ | `wifi=1 update=1` | the NTP of the world's internet server (10.0.0.1) |
| Keypad | 3.1.1 | ✓ | ✓ | `key=0` | no keypad fitted |
| RTClib | 2.1.4 | ✓ | ✓ | `begin=0 unix=1709209800 dow=4` | no clock module fitted; date arithmetic works |
| HX711 | 0.7.5 | ✓ | ✓ | `ready=1 raw=0` | no converter fitted, data pin pulled down |
| U8g2 | 2.36.19 | ✓ | ✓ | `w=128` | no display fitted: drawing runs |
| WiFiManager | 2.0.17 | ✓ | ✓ | `ok=1` | in the fast mode too: `esp_wifi.h` (the saved network, country, bandwidth), Wi-Fi events from their own task (`WiFi.onEvent`), a file sent with a form (the update page) and `Update`; with a saved network `autoConnect` joins it without opening its portal. An update image is checked (size, the 0xE9 magic) but not written: after the restart the sketch in the simulation runs. The saved network is kept across a restart |

- **Variable-length arrays:** declarations such as `unsigned int uS[it];` (NewPing, MFRC522, IRremote and a sketch's own code) are taken by the ESP32's GCC, not by the fast mode's MSVC. The fast mode rewrites a declaration where the compiler reports it into an array that frees itself at the end of its scope, and builds again; a library is built from a copy in the build folder, the library itself is not touched. A file that takes the array's `sizeof` is left as it is.
- **Network:** a sketch that opens a socket before Wi-Fi is started (`WiFiClient.connect`, `WiFiUDP.begin` … without `WiFi.begin` or `WiFi.mode`) restarts the real chip with `assert failed: xQueueSemaphoreTake queue.c:1709` (lwIP's core lock does not exist yet); both modes do so. Start Wi-Fi first.

#### Core versions

The real-chip build uses Arduino-ESP32 3.3.13; a sketch using Bluepad32 uses Bluepad32's core, built on 2.x. The fast mode takes both generations' calls. Sketches written for the 2.x core (most examples and tutorials) make calls the 3.x core no longer has: LEDC by channel (`ledcSetup`, `ledcAttachPin`, `ledcWrite(channel, …)`), the 2.x timers (`timerBegin(0, 80, true)`, `timerAttachInterrupt(t, f, true)`, `timerAlarmWrite`, `timerAlarmEnable` / `Disable`) and IDF 4.4's `esp_task_wdt_init(seconds, panic)`. Built for the real chip, such a sketch gets `rw_esp32_v2.h` in its own file, and the calls are taken on the 3.x core as in the fast mode: `ledcWrite` and its kin take a pin once a 3.x attach has been made for it, otherwise a channel set up with `ledcSetup`. Both modes give the same result, as the table's first row shows (`duty=512 freq=5000`, 10 interrupts in 105 ms from a 10 ms alarm). The other way round too: on Bluepad32's 2.x core the 3.x LEDC calls work through `rw_esp32_v3.h`.

| Call | Fast mode | Hardware-compatible (3.3.13) | Note |
| --- | --- | --- | --- |
| 2.x LEDC (`ledcSetup`, `ledcAttachPin`, `ledcWrite` / `ledcRead` / `ledcWriteTone` by channel) | ✓ | ✓ (`rw_esp32_v2.h`) | |
| 2.x timers (`timerBegin(num, divider, countUp)`, `timerAlarmWrite`, `timerAlarmEnable` / `Disable`) | ✓ | ✓ (`rw_esp32_v2.h`) | counting down (`countUp = false`) is not in 3.x: it counts up |
| `esp_task_wdt_init(seconds, panic)` | ✓ | ✓ (`rw_esp32_v2.h`) | reconfigures the running watchdog, the idle tasks it watches stay |
| `hallRead` | ✓ | — | the 3.x core dropped the hall sensor |
| `SYSTEM_EVENT_*` Wi-Fi event names | — | — | both modes have the 3.x names: `ARDUINO_EVENT_*` |

## Raspberry Pi Pico (RP2040)

The **Raspberry Pi Pico** is under **Boards**. Its sketch is built with the Arduino model of the ESP32's fast mode, but as an RP2040: the sketch and its libraries see Arduino-Pico's names (`ARDUINO_ARCH_RP2040`, `LED_BUILTIN` = 25, `A0`–`A3` = GP26–29, `SDA`/`SCL` = 4/5, SPI 16–19). What is the Pico's own is as on the board:

- `analogRead()` gives 10 bits by default (12 with `analogReadResolution(12)`); the ADC is linear against ADC_VREF (3.3 V), without the ESP32's attenuation curve.
- `delay(ms)` lasts exactly that (the Pico has no FreeRTOS tick), the CPU runs at 133 MHz, and `setup()` starts about 20 ms after power-up.
- Timers are the SDK's: `add_alarm_in_us()`, `add_repeating_timer_ms()` and alarm pools (16 alarms) call as interrupts on their own microsecond; `Ticker` is there too.
- The second core: a sketch's `setup1()` and `loop1()` run on the second Cortex-M0+ of their own.
- `analogWriteRange()` and `analogWriteFreq()`: the range is the PWM counter's top (255 and 1 kHz by default).
- The board itself: VBUS (USB) reaches VSYS through a Schottky, the RT6150 buck-boost makes 3V3 from VSYS; 3V3_EN turns the regulator off, RUN is the reset; the green built-in LED is on GP25 behind 470 Ω.

How true it is, `Rp2040Tests`: the LED draws 2.7 mA, a potentiometer at three quarters of 3V3 reads 767 on A0, `delay(7)` lasts 7 ms, `loop1()` turns every 50 ms beside `loop()`, and `analogWrite(250)` on a 1000 range is 25 % at 20 kHz. The UARTs are on their pins: `Serial1` GP0 (TX) / GP1 (RX), `Serial2` GP8 / GP9, other pins with `setTX()`/`setRX()`; `Serial` is the USB. In the **Pico: Two Cores** example on the start page core 0 sets the brightness of the LED on GP15 from the potentiometer on GP26 and core 1 blinks the built-in LED on its own; in its test the LED draws 4.9 mA while on and 3.0 mA on average at a 60 % duty. `analogWrite()` gives the pin to the PWM itself, no `pinMode()` needed (as on the board). The **Raspberry Pi Pico W** is under Boards too: the same board and pins with a CYW43439 (2.4 GHz Wi-Fi) beside the RP2040. Its sketch sees Arduino-Pico's Pico W names (`ARDUINO_RASPBERRY_PI_PICO_W`, `LED_BUILTIN` = 64: the LED is on the CYW43439's GPIO0), `WiFi.h` joins the world's radio as on an ESP32 (modem, UDP/TCP, internet server) under a Raspberry Pi address (28:CD:C1). With the radio on the board draws about 40 mA more. A plain Pico has no radio: the same sketch finds no network. I²C (`Wire`, GP4/GP5) and SPI (`SPI`, GP18 SCK, GP16 RX, GP19 TX, GP17 CS; other pins with `setSCK()` and the like) reach their modules on their default pins.

### PIO

The RP2040's PIO is there too. It has two blocks, each with four state machines and a 32-instruction memory. The instructions run cycle by cycle, as the datasheet gives them, at clk_sys (133 MHz) divided by the divider: JMP, WAIT, IN, OUT, PUSH, PULL, MOV, IRQ and SET, with delays, side-set, autopush/pull, joined FIFOs, wrap and interrupts. pico-sdk's `hardware/pio.h` API and the registers (such as `pio0->txf[sm]`) are there. A `.pio.h` that pioasm made goes in as one of the sketch's files and builds as it is. The edges on the pins reach the circuit at their own times. A state machine that drives pins runs in step with the sketch: its edges and FIFOs are exact, and it sees its inputs at their last known level (as the sketch's `digitalRead()` does). One that only reads pins (a UART receiver, an encoder) runs a slice behind the circuit and sees every input edge at its own time; what it leaves for the sketch is there from the next slice on. A handshake that both drives and reads pins and expects an answer within less than a slice (an SPI master reading MISO at MHz) sees its inputs a slice late.

How true it is, `PioTests`:

- The pico-examples' ws2812 program on GP2 at 800 kHz loads at address 28 (the SDK fills from the top) with the divider at 16.625 (16.160), and the strip lights its four colours exactly.
- uart_tx sends from GP4 at 115200 baud and the ESP32's UART decodes it bit by bit. uart_rx reads the ESP32's answer on GP5 with no framing error.
- A two-instruction tick on PIO1 at a divider of 2078.125 raises IRQ 0 at 1 kHz, and its handler runs 501 times in 500 ms.
- A sketch that polls the FIFO once a millisecond at 115200 baud overflows the 8-deep FIFO and loses characters, as on the board.

The Pico W's Bluetooth is there too: Arduino-Pico's `SerialBT` (Bluetooth Classic SPP) runs on the same radio model as an ESP32's `BluetoothSerial`. `setName()` names it. Without a name it is BTstack's "PicoW Serial" with the board's address. `while (SerialBT)` holds while a client is connected. In its test an ESP32 master finds the Pico W by its name and connects, and the text it sends comes back upper-cased (`Rp2040Tests`).

The Pico W's BLE is there too: Arduino-Pico's `BTstackLib` (`#include <BTstackLib.h>`; `att_server_notify()` from `ble/att_server.h` for notifications). Its classes, callbacks and their order are the library's own, and what lies under them is BTstack's:

- `setup(name)` advertises the flags and the name every 30 ms, connectable. A connection stops the advertising, and it starts again when the connection ends.
- `bleStartScanning()` scans actively with BTstack's defaults: a 30 ms window every 300 ms. Every advertisement and scan response heard is reported on its own.
- The GATT client does one thing at a time: a request while one is running returns GATT_CLIENT_IN_WRONG_STATE (149). The connection's first request is preceded by the MTU exchange, and the MTU stays 23: a read returns at most 22 bytes and a write takes at most 20.
- Each ATT request and its response take one connection interval (15 ms). In discovery each response carries one 128-bit or three 16-bit entries, and one more request ends it.
- A value is reported while the client is still busy. So a write from the read callback is refused, and the read's completion reaches the written callback; the library's own example works this way too.
- A write without response takes one of the controller's 8 ACL buffers, which come back at each connection event. With none free it returns GATT_CLIENT_BUSY.
- On the server side, a value from `addGATTCharacteristicDynamic()` is asked from the read callback: first with no buffer (for its length), then with a 22-byte one. Writes go to the write callback. So does a client's write to a CCCD: the value's handle + 1, {1, 0} for notifications.

In its test (`Rp2040Tests`) an ESP32 central finds the Pico W by its name, reads its fixed and dynamic values, writes and subscribes to its notifications. A Pico W central also finds an ESP32 server by the service in its advertisement. Its service discovery ends in 48 ms (the MTU exchange, one response and the last request: 3 × 15 ms), its characteristics in 34 ms and its subscription in 34 ms.

Not yet: a real-chip emulator.

## STM32 Blue Pill (STM32F103C8)

The **STM32 Blue Pill** is under **Boards · STM32**. Its sketch is built with the same Arduino model as an STM32: the sketch and its libraries see STM32duino's names (`ARDUINO_ARCH_STM32`, `STM32F1xx`, `PA0`–`PA15`, `PB0`–`PB15`, `PC13`–`PC15`, `LED_BUILTIN` = PC13).

Pin numbers are as in STM32duino's board file (its variant). A pin's number is its digital pin there: on the Blue Pill D0 is PB9, going down the left row to D16 (PB12), and PC13 is D17. A pin with an analog input is named `PIN_Ax` (0xC0 + x): `PA0` is 192 and stands for A0. `analogRead(0)` reads A0. Reading by a pin's digital number (`analogRead(20)`) returns 0, as in STM32duino. `digitalWrite(17, LOW)` lights PC13's LED.

What is the F103's own is as on the board:

- The built-in LED is on PC13 and lights while the pin is **low** (the LED runs from 3V3 through 510 Ω to the pin). PC13–PC15 sink only 3 mA.
- `analogRead()` gives 10 bits by default (12 with `analogReadResolution(12)`). The ADC is linear against VDDA (3.3 V) and sits on PA0–PA7, PB0 and PB1.
- `analogWrite()` is a 1 kHz, 8-bit PWM on the pins with a timer channel (PA0–PA3, PA6–PA11, PA15, PB0, PB1, PB3–PB11, PB13–PB15). On a pin without one (such as PA4, PA5 or PB12) it is a level, high from half the range up.
- `Serial` is USART1 (PA9 TX, PA10 RX). The sketch declares USART2 and USART3 itself: `HardwareSerial Serial2(PA3, PA2);`. All of them run bit by bit on their pins.
- `Wire` is on PB7 (SDA) / PB6 (SCL). `SPI` is on PA5 (SCK), PA6 (MISO), PA7 (MOSI) and PA4 (SS).
- `HardwareTimer`: TIM1–TIM4 count 72 MHz through their prescaler. Given µs or Hz, `setOverflow()` takes the prescaler STM32duino picks. The update interrupt comes at its own time, and a channel in a PWM mode drives its pin (`setPWM()`, or `setMode()` + `setCaptureCompare()`).
- `EEPROM` needs no `begin()` (1 KB, written to the flash). `delay(ms)` ends on its millisecond, and `HAL_Delay()` takes one tick more.
- The board itself: the 5V pin is the USB's VBUS, and a 662K LDO makes 3V3. NRST has a 10 kΩ pull-up, PA12 (USB D+) has the board's 10 kΩ pull-up, and there is a power LED. The board has no Wi-Fi or Bluetooth.

How true it is, `Stm32Tests`:

- 0.825 V on PA0 reads 256 in 10 bits.
- A `Serial2` declared with a PA2 → PA3 wire comes back to itself at 9600 baud.
- TIM2 at 100 Hz (72 MHz / 11 / 65454) interrupts 52 times in about 517 ms.
- `delay(7)` lasts 7 ms.
- PA8 makes a 1 kHz PWM at 64/255, while PA4 gives a level.
- An MPU-6050 on PB7/PB6 answers.

In the **STM32: Timers and a Servo** example on the start page, TIM1 drives the SG90 on PA8 at 50 Hz from the potentiometer on PA0, and TIM2's interrupt blinks the LED on PC13. In its test, with the potentiometer at 0.25 the pulse is 1749 µs and the servo turns to that angle. Its PCB routes 9/9 with a clean DRC.

## STM32 Nucleo-F401RE

ST's **STM32 Nucleo-F401RE** board (MB1136) is under **Boards · STM32** too. Its sketch is built with STM32duino's NUCLEO_F401RE names (`ARDUINO_NUCLEO_F401RE`, `STM32F4xx`, 84 MHz). The board is as ST's user manual (UM1724) and schematic have it:

- The pins are on the ST morpho headers CN7 and CN10 (2 × 19). The Arduino headers (CN5, CN6, CN8, CN9) are on the same nets. D0–D15 are the Arduino headers, D16–D51 the morpho's other pins.
- LD2 is on D13 (PA5) through 510 Ω and lights while the pin is **high**. `LED_BUILTIN` is 207, as in STM32duino: PA5 is named `PIN_A15`, which stands for D13.
- B1 (the blue button) is on PC13: pulled up through 4.7 kΩ, with 100 Ω and 100 nF; low while pressed (`USER_BTN`).
- `analogRead()` has 16 inputs: A0–A5 (PA0, PA1, PA4, PB0, PC1, PC0) and the rest; PC0–PC5 are on the F401's ADC.
- `analogWrite()` is a PWM on the pins with a timer channel (PA0–PA3, PA5–PA11, PA15, PB0, PB1, PB3–PB10, PB13–PB15, PC6–PC9), a level on the others.
- `Serial` is USART2 (PA2/PA3), the ST-LINK's virtual COM port. While the ST-LINK is powered from the USB its TX holds PA3 high (SB13/SB14 closed); using D0/D1 for another device clashes as on the board (the "ST-LINK virtual COM" parameter turns it off).
- `Wire` is on D14/D15 (PB9/PB8), `SPI` on D13/D12/D11/D10.
- `HardwareTimer`: TIM1–TIM5 and TIM9–TIM11 count 84 MHz. `EEPROM` is 8 KB.
- Power: the USB's 5 V (U5V) reaches 5V through the ST-LINK's switch (T2), and the LD39050 makes 3V3. VIN is 7–12 V and reaches E5V through the LD1117 and D4; JP5 must be on E5V for it to reach 5V. LD3 (red, 1 kΩ) shows 5V.
- With the default solder bridges PC14/PC15 and PH0/PH1 are not on the morpho headers. The F401RE has no PB11.

How true it is, `Stm32Tests`:

- 0.825 V on A0 reads 256 both by `A0` and by `analogRead(0)`, while `analogRead(46)` returns 0.
- PC1 (A4) at 3.3 V reads 1023.
- TIM2 at 100 Hz from 84 MHz takes STM32duino's prescaler (13).
- D9 (PC7) makes a PWM, A2 (PA4) a level.
- An MPU-6050 on D14/D15 answers.
- LD2's and LD3's currents follow their resistors.
- The footprint's morpho rows are 63.50 mm apart, as in the manual.

In the **STM32 Nucleo: Pot, LED and IMU** example on the start page, the potentiometer on A0 sets LD2's brightness (D13, TIM2's PWM), and the MPU-6050 on D14/D15 gives the board's tilt on the serial port.

## Code of boards in the world

Every board of the open world stands in the explorer's **BOARDS** section with its own folder. Write its code there and load it with **Upload to board and run**. Selecting the board in the world and pressing **Code** in the inspector opens the same folder. To load a code folder onto a board in the world, right-click the folder and pick the board under **Upload to board**. Details: [7. World](07-world.md).

---

[← Previous: 3. PCB](03-pcb.md) · [Contents](README.md) · [Next: 5. Model →](05-model.md)
