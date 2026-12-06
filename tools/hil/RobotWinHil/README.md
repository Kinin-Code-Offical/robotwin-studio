# RobotWinHil

An Arduino library that puts a real board in the loop of a RobotWin Studio world over its serial line.

The board stands in for a board of the world. What it writes to its pins drives the simulated motors, LEDs and drivers.
The simulated sensors' voltages come back to it.

```cpp
#include <RobotWinHil.h>

void setup() {
  Serial.begin(115200);
  RobotWinHil.begin(Serial);
}

void loop() {
  int v = RobotWinHil.analogRead(A0);     // the simulated voltage, in this board's ADC counts
  RobotWinHil.analogWrite(5, v / 4);      // drives the simulated motor driver (and the real pin)
  RobotWinHil.delay(2);                   // waits while reading the simulation's lines
}
```

In the simulation: `hil.connect {board: "Arduino Uno", port: "COM5"}`, then `hil.status`.

## Protocol (RWHIL/1)

One text line per message: `<type><pin>=<value>*<crc>` or `<type><text>*<crc>`. The CRC-8 (polynomial 0x07) covers the
characters before `*`, written as two hex digits.

| Type | Direction | Value |
|---|---|---|
| `H` | both | hello: `RWHIL/1 <board>`; `H?` asks for it |
| `D` | board → simulation | digital output, 0 or 1 |
| `P` | board → simulation | PWM, 0–255 |
| `S` | board → simulation | servo pulse, µs |
| `A` | simulation → board | input voltage, mV |
| `I` | simulation → board | input level, 0 or 1 |
| `T` | both | echo: the board sends back what it got, the simulation measures the round trip |

The board sends an output only when it changes, and every output again every 250 ms.
The simulation sends an input when it changes, and every input every 100 ms of simulated time.
