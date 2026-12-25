# The two ESP32 run modes

The same ESP32 sketch runs two ways: today's **fast simulation** and a **hardware-compatible build** that can be flashed to a real board. For the second to run in the simulation too, we need our own emulator that executes real Xtensa instructions; changing the toolchain alone does not bring hardware emulation. This page sets out the plan, how it ties into today's code and the stages. Progress is tracked in the [roadmap](en/roadmap/index.html).

## How it works today

| Topic | Today |
| --- | --- |
| Compile | `ArduinoSketchPreprocessor` turns the `.ino` into C++; MSVC (`cl.exe /LD`) builds it into a Windows x64 DLL against `rw_esp32hal.lib` (`CoreSim/.../Firmware/Esp32/Esp32SketchCompiler.cs`); on Linux g++ (`g++-multilib`) links the sketch, the HAL and the host into one 32-bit static program (`Esp32SketchCompiler.Gcc.cs`, [design](gelistirici/tasarim/esp32-linux.md)). The HAL sources live in `CoreSim/native/esp32hal/`; the library is cached by hash. |
| Load | The DLL runs in a process of its own, `rw_sketch_host.exe` (`CoreSim/native/esp32hal/host/`, built and cached with the HAL), in an AppContainer inside a job: no network, none of the user's files, a 1 GB memory limit, no child processes, killed with the app. The host and the app share one section: the sketch's writes are queued with its time, its pin reads come from a snapshot taken before each slice, I2C bytes and radio / SPI requests wait for the app's answer (`Esp32SketchProcess.cs`); everything the host writes is checked before use. A sketch that ends its process only reboots its board. Without a host (an older build) the DLL is opened in-process with `LoadLibraryW` (`Esp32Native.cs`). On Windows the sketch's tasks are fibers of one thread there, and slices in which all of them wait are not run ([design](gelistirici/tasarim/cizim-seridi.md)). Contract: `rw_init`, `rw_run_until`, `rw_pin_changed`, `rw_serial_rx` …, ABI version 2 (`rw_host_api.h`). |
| Coverage | GPIO, interrupts, ADC/DAC/touch, LEDC/analogWrite/tone, timers, Serial 0–2, Wire 0–1, SPI, Wi-Fi (TCP/UDP/server), BLE, Bluepad32, FreeRTOS (tasks, queues, semaphores, notifications, software timers, event groups, stream and message buffers), esp_timer, Ticker, task watchdog, camera, EEPROM, deep and light sleep (timer, EXT0, EXT1, touch), ESP-NOW, PCNT, MCPWM, RMT (NeoPixel). |
| Wiring | Every GPIO is bound to the board's `DigitalPin` (`Esp32CoSimulation.cs`); I2C through `I2cBus`, SPI through `SpiBus`, radio through `Esp32RadioBridge`. |
| Time | Lockstep with simulation time: the world calls `rw_run_until` in 100 µs slices. No instruction counting; each HAL call "spends" a fixed time. `getCycleCount` = uptime × MHz. |
| Limits | No instruction-level timing; on Windows a 64-bit memory model (8-byte pointers; on Linux 4 bytes, as on the chip), no 520 KB SRAM limit; none of ESP-IDF's own behaviour (caches, flash, partitions, interrupt priorities). |

We also have an emulator to follow: the cycle-counted ATmega328P (`Firmware/Atmega328P*.cs`: decoder, timers, PWM, UART, ADC, TWI, interrupts; `FirmwareCoSimulation` turns a slice into cycles; `Debug/` reads ELF/DWARF and debugs).

## Mode 1: fast simulation (today's, stays)

- MSVC (g++ on Linux) + RobotWin's Arduino HAL, in its own sandboxed process. The default.
- Strengths: robotic scenes with many ESP32s (drones, vehicle fleets, radio networks), compiles in seconds, the full API including Wi-Fi/BLE/gamepads.
- In: ESP-NOW, and the memory budget (the sketch's heap and task stacks counted against a real chip's ~289 KB of free heap, with a warning near it and past it). To add: pointer-size warnings (the sketch's static memory, measured with Mode 2's compiler, to catch arrays that would overflow on the real board).

## Mode 2: hardware-compatible build

- The sketch is compiled with Espressif's Arduino-ESP32 core (a pinned version, ESP-IDF 5.x underneath) by the real `xtensa-esp32-elf-gcc`. Output: `bootloader.bin`, `partitions.bin`, the application `.bin`, a merged `.bin` and the `.elf` with symbols.
- The toolchain is installed by the `arduino-cli` that ships with RobotWin **into RobotWin's own data folder** (next to `tools/arduino/data`, without touching the user's Arduino IDE). It is downloaded on first use (an approved download), checked by SHA-256, and its version is stored with the project (the same project compiles with the same compiler years later).
- **Upload to board:** pick the board's COM port; the `esptool` that comes with the core writes it. A merged `.bin` is exported for web flashers.
- Compile errors map to `.ino` lines as in Mode 1 (the preprocessor is shared).
- A board set to Mode 2 says plainly when the compiler is not installed or the emulator does not support something yet; it never falls back to Mode 1 silently.

## Mode 2 in the simulation: RobotWin's Xtensa emulator

To run the real firmware in the simulation, we write our own emulator of the ESP32's instructions (not QEMU: the engines are ours; outside tools serve only as compiler and uploader). It follows the AVR emulator's layout.

| Layer | Contents |
| --- | --- |
| Core | Xtensa LX6 with the ESP32's options: a 64-register windowed register file (CALL4/8/12, ENTRY, RETW, window overflow/underflow exceptions), dense (16-bit) instructions, MUL16/MUL32/MULH, DIV32, the single-precision FPU, boolean registers, zero-overhead loops (LOOP), NSA, MIN/MAX/CLAMPS/SEXT, S32C1I (FreeRTOS's atomics), interrupt levels 1–5 + NMI, CCOUNT/CCOMPARE. Cycles counted as the seven-stage pipeline spends them (measured below). |
| Chip (SoC) | Two cores (PRO_CPU, APP_CPU) sharing memory; IRAM/DRAM (520 KB), the flash cache mapping (IROM/DROM, MMU), RTC memory, the interrupt matrix, eFuse (MAC). Boot: the application `.elf`'s sections are loaded directly and `call_start_cpu0` runs; the mask ROM's functions in use come from the ROM ELF shipped with the toolchain, or are emulated at a high level (HLE). |
| Peripherals | At register level: the GPIO matrix and IO_MUX, UART0–2, LEDC, MCPWM, timer groups and watchdogs, I2C0–1, SPI2–3 (the flash SPI as backing store), SAR ADC1–2, DAC, RMT, PCNT, touch. Each connects to today's CoreSim devices (`DigitalPin`, `I2cBus`/`II2cDevice`, `SpiBus`/`ISpiDevice`): the circuit and world sides need no change. |
| Radio | The closed PHY/MAC code of Wi-Fi/BLE cannot be meaningfully emulated. The `esp_wifi_*`, `esp_netif`/lwIP socket and `esp_bt_*` entry points are found through the ELF symbol table, trapped and connected to the `Esp32RadioBridge` Mode 1 uses (the one part not at register level, and documented as such). |
| Time | Locked to 100 µs slices as in Mode 1; slice × 240 MHz cycles per core. FreeRTOS drives its own scheduler from the real tick interrupt. `WAITI` (idle wait) skips to the next interrupt. |
| Debugging | The existing ELF/DWARF reader and debugger: breakpoints, line stepping, register and memory views, each core on its own. |
| Speed | A C# interpreter with a decoded-instruction cache. Firmware with busy loops may run below real time, so Mode 2 is for validation and testing one board in depth; scenes with many boards stay in Mode 1. Boards in one world choose their mode each (ten boards fast, the board under test emulated). |

### Measured: what a real sketch uses from the ROM

The ELF of the `esp32-dimmer` sketch built with Arduino-ESP32 3.3.13: 7 loadable segments (DROM `0x3F400020`, RTC fast memory, DRAM `0x3FFBDB60`, IRAM `0x40080000`, IROM `0x400D0020`, RTC slow memory), entry `0x40081B08` (`call_start_cpu0`). Its code refers to only 12 of the mask ROM's 347 symbols: libgcc's double-precision helpers (`__adddf3`, `__subdf3`, `__divdf3`, `__extendsfdf2`, `__fixdfsi`), the RF calibration's `esp_rom_regi2c_read_mask`/`write`, and newlib's `open/read/write/close` stubs. It never uses the FPU's divide helper instructions (DIV0.S …). So no ROM image is needed: these functions are trapped at their addresses, read from the toolchain's `esp32.rom*.ld` files, and served in C#.

### Measured: compute-heavy sketches (d8-2)

`--esp32-compare … --esp32-compare-filter yuk-` runs six sketches of the kinds of work real projects do on the traffic light's ESP32, in both modes (Arduino-ESP32 3.3.13). Each round prints its result's checksum and the microseconds the sketch's own `micros()` saw it take.

Both modes compute the same results, the float workloads too. The fast mode first charged no simulated time for computing (the sketch's own clock saw a round take 0 µs); it now charges an estimate of the chip's cycles (h-esp32-hesap-zamani). Each line of the sketch says what its statement costs, each loop what it costs each time round: its operations at 0.45 cycles each, what arithmetic on a `float` waits for besides, a `double`'s library routine (the chip has no unit for it: a `sin` is 2050 cycles where `sinf` is 185), a call's 12, and the cost of the common library calls measured on the hardware-compatible core (`sinf`, `snprintf`, a `qsort` by its length …), at the CPU's clock (240 MHz, or what `setCpuFrequencyMhz` set; 133 MHz on a Pico, 72 or 84 MHz on an STM32). The estimate is the same from run to run. Measured against the real-chip build (3 simulated seconds each, 2026-12-16):

| Workload | Checksum (both modes) | One round on the chip, hardware-compatible (µs) | The fast mode's estimate (µs) | Estimate ÷ chip |
|---|---|---|---|---|
| crc32 (16 KB, bitwise) | 9bf86749 | 4110 | 8055 | 1.96 |
| fft-256 (float) | 000000c0 | 1532 | 1135 | 0.74 |
| matris-32 (int32) | 4a2d604a | 1944 | 2090 | 1.08 |
| siralama-2000 (qsort) | bae1f837 | 3987 | 3965 | 0.99 |
| metin (snprintf, String) | 1987e3a8 | 4343 | 4319 | 0.99 |
| pid-trig (sinf, cosf) | 0000c3fa | 9906 | 9366 | 0.95 |

Library-heavy code and control loops come within a tenth of the chip; a tight integer loop reads up to twice its time (the compiler does several operations in one instruction), a float loop with much indexing down to three quarters of it. Code in a library the sketch includes is charged by its calls only. Timing that must match the chip to the microsecond runs in the hardware-compatible mode. A task that only computes, calling nothing of the Arduino API for the watchdog's time (simulated), trips the task watchdog and the board reboots, as a busy loop does on the chip; before, such a loop froze the simulation's clock and the host's watchdog caught it.

### Measured: the emulator's cycles against the chip's (d8-2-2)

The core counts the cycles of the LX6's seven-stage pipeline (`XtensaCore.Pipeline.cs`): an instruction that reads a value still on its way waits for it. A loaded word can be used after 3 cycles, a float result after 4, a product after 2; a taken branch, call or return takes 4; a zero-overhead loop costs one cycle at its first turn back. Before, nearly every instruction took one cycle, so compute-heavy firmware read up to twice as fast as on the chip.

The judge is Espressif's own [esp-dsp benchmark table](https://docs.espressif.com/projects/esp-dsp/en/latest/esp32/esp-dsp-benchmarks.html), measured on the chip (second run, interrupts off). Its routines (revision 84c1e1a) were assembled and, where in C, compiled with -O2 by Espressif's GCC 14.4, and run on the core between the same two reads of CCOUNT:

| Routine | Chip (cycles) | Before | Now |
|---|---|---|---|
| dsps_dotprod_f32, 256 | 1,047 | −0.4 % | 1,047 (0.0 %) |
| dsps_fir_f32, 1024 × 256 | 1,078,691 | −24.9 % | 1,075,227 (−0.3 %) |
| dsps_fft2r_fc32, 1024 | 113,205 | −1.4 % | 113,204 (0.0 %) |
| dsps_fft4r_fc32, 1024 | 75,068 | −1.0 % | 75,068 (0.0 %) |
| dsps_fft2r_sc16, 1024 | 226,154 | −14.4 % | 225,851 (−0.1 %) |
| dsps_biquad_f32, 1024 | 17,442 | −47.0 % | 17,438 (0.0 %) |
| dspm_mult_f32, 16 × 16 | 24,659 | −3.1 % | 24,659 (0.0 %) |
| dspm_mult_s16, 16 × 16 | 24,697 | −25.9 % | 23,415 (−5.2 %) |
| dspm_mult_4x4x4_f32 | 395 | −34.9 % | 394 (−0.3 %) |
| dsps_dotprod_s16, 256 | 437 | −31.4 % | 433 (−0.9 %) |
| dspm_mult_f32_ansi (C), 16 × 16 | 56,915 | −22.1 % | 56,913 (0.0 %) |
| dsps_biquad_f32_ansi (C), 1024 | 26,651 | −30.8 % | 26,650 (0.0 %) |
| dspi_dotprod_s8_ansi (C), 64 × 64 | 37,962 | −11.3 % | 37,958 (0.0 %) |
| dspm_mult_s16_ansi (C), 16 × 16 | 71,112 | −7.1 % | 73,751 (+3.7 %) |

Over all 21 hand-written routines the mean error is 0.4 % (15 % before), over 15 compiled from C 0.9 % (10 %). CoreMark took no part in choosing the figures: built with -O3 it scores 523 at 240 MHz (673 before), where the data sheet's editions give 505 and 540.

Not counted: a miss in the flash cache (code and constants run as if already cached) and the slower peripheral bus. Why `dspm_mult_s16` takes 5 % more on the chip is not known. A quotient counts as 12 cycles whatever its operands. The latencies of float comparisons and conversions are taken as the arithmetic's: no published figure covers them.

## Validation

- **Instruction tests:** test firmware compiled with the real compiler that prints its own "PASS/FAIL" over UART, one per instruction group.
- **Mode difference report:** every ESP32 template runs the same time in both modes; serial output and pin traces (`GoldenTraceHarness`) are compared, with the differences and their causes reported.
- **Against a real board (later):** the same firmware running on a real board has its serial output and chosen pins recorded over USB and compared with the emulator's trace.

## Hardware in the loop (HIL, P2)

A real ESP32 becomes part of the simulation: RobotWin connects its UART and chosen pins (through a second "RobotWin probe" board or an I/O expander) to the world; sensor values flow from the simulation to the board and outputs from the board to the simulation. It needs hardware, so it comes after the emulator.

## Interface

- In the board's inspector, **Run mode:** *Fast simulation* / *Hardware-compatible (ESP32 emulator)*. Stored per board in the project and the world file.
- On the code page, in both modes, **Build for the board** (`.bin`) and **Upload to board** (port choice).
- The status bar and event log say which engine runs; in Mode 2 the memory use (IRAM/DRAM/flash) is shown.

## Status (stage 3 done, stage 4 under way)

The `esp32-dimmer` firmware built for the real chip by Arduino-ESP32 3.3.13 (unchanged: its `.elf` and merged `.bin`) boots on our own emulator: FreeRTOS on both cores, the IPC tasks, `setup()` prints "ESP32 dimmer hazir" over Serial, `loop()` reads the pot through the ADC, drives the LEDC at 5 kHz and prints `pot=1058  1000 mV  parlaklik= 25%` every 200 ms (1.0 V on IO34). What getting there turned up: FreeRTOS's dual-core `yield` rests on the cross-core interrupt (DPORT `FROM_CPU_INTR`); the UART FIFO is written through its AHB alias (`0x60000000` = `0x3FF40000`); esp_timer counts on the timer group's LAC counter and sets its divider from the APB clock at start-up (which is why the bootloader's 80 MHz matters); the LEDC driver waits for the hardware to clear `DUTY_START`; `analogReadMilliVolts` rests on the factory Vref in the eFuse.

The ADC converts through Espressif's characterisation inverted (the line and the 11 dB curve IDF calibrates with): it gives the codes a real chip gives, and the calibrated voltage equals the pad's. Fast mode's HAL uses the ideal line (1.0 V → 1241); that difference between the modes goes into stage 6's report.

### Stage 4: peripherals and the sessions

A hardware-compatible board now runs on the emulator on the circuit page and in the world (`IEsp32Board`, `Esp32EmulatedBoard`): the real-chip build is cached by the source's hash and built in the background on the first run. Modelled at register level: the GPIO matrix and IO_MUX, LEDC, the SAR ADCs (Espressif's characterisation), the DAC, the timer groups and their watchdogs, UART0–2, I2C0/1, SPI2/3, the eFuse, deep sleep, the interrupt matrix and cross-core interrupts, one core stalling the other. Checked with real firmware: the dimmer (ADC, LEDC), an echo (UART both ways), I2C (scan, register write and read, NACK), SPI (byte, word, buffer), a hung sketch (the interrupt watchdog's panic and restart), deep sleep (timer wake, RTC memory), the DAC, `attachInterrupt` (every one of ten edges). Six of the seven ESP32 world templates run on the emulator; sketches that use the camera, OTA, AsyncTCP, Bluetooth Classic, NimBLE or Bluepad32 run as the fast mode with the reason logged. The RMT sends WS2812 frames to the strips wired to the board (`rgbLedWrite`, `rmtWrite`: checked byte for byte), and the touch pads read the board's touch values. The pulse counter (PCNT) counts edges and decodes quadrature encoders (checked with IDF's `pulse_cnt` driver on the chip's own PWM). Light sleep halts both cores and the APB clock until the timer, EXT0 or a GPIO level wakes the chip. The MCPWM drives half bridges with dead time (IDF's `mcpwm_prelude` driver, in both modes). MCPWM capture, fault and sync followed. Wi-Fi (station, soft-AP, TCP/UDP, TLS with the firmware's mbedTLS, ESP-NOW, mDNS) and BLE run on the emulator too: BLE is the firmware's own Bluedroid over an HCI controller of the emulator's (`Esp32HciController`, served at VHCI): advertising with the host's own data, scanning, and connections as central and as peripheral, mapped onto the world's radio model.

## Stages

1. The run-mode setting (data model, file format, inspector) + toolchain manager + hardware build + upload to board.
2. The Xtensa LX6 core and instruction tests.
3. The chip: memory map, ELF loading, ROM, two cores, interrupt matrix, FreeRTOS tick → Blink and Serial.
4. Peripherals → every template without radio.
5. Wi-Fi/BLE trapping → the radio templates. The Wi-Fi station and soft-AP are in: the firmware's own lwIP (DHCP, ARP, UDP, TCP) reaches the radio medium; the closed driver's API and frame boundary are served by the emulator. Sketches using BLE, ESP-NOW, TLS or mDNS still run in the fast mode.
6. Mode difference report, speed (idle skip, decoded-block cache), docs.

**What changed for sketches in the fast mode** (it now keeps the chip's timing): `setup()` starts about 0.29 s after power-on and `millis()` counts from the application's start; `delay()` ends on the 1 ms tick; `ledcWrite` (servo and ESC writes too) waits for the previous duty update to take effect at the timer's next period, so a loop writing a 50 Hz servo every 5 ms runs at 50 Hz, as on the chip; `ESP_ERROR_CHECK` on an error restarts the board.

**The first hardware-compatible run** of a sketch is in the fast mode while the toolchain builds it (a few minutes the first time); the event log says when the build is ready (stop and run again) or shows the compiler's first error. The report is in: `--esp32-compare report.md`; the six comparable templates agree in both modes (the differences it found are fixed: the RMT, boot time, `millis()`'s origin, tick-aligned `delay()`, servo ticks, the LEDC update wait). Speed: a fetch window per core and a short path for the data RAM; in the release build the hardware mode runs the templates at 1.2-8× real time (the fast mode at 1.7-15×).
7. (P2) Hardware in the loop.
