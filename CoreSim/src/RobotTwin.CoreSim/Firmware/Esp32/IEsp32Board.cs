using System;
using RobotTwin.CoreSim.Firmware;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [esp32hw] An ESP32 board in a running circuit, whichever engine runs its firmware: the fast simulation (the sketch
    /// built natively against our Arduino HAL, <see cref="Esp32CoSimulation"/>) or the hardware-compatible mode (the
    /// firmware built for the real chip, run instruction by instruction on our own Xtensa emulator,
    /// <see cref="Esp32EmulatedBoard"/>). Both run in lockstep with the circuit: <see cref="Advance"/> the slice, then step
    /// the circuit by the same amount.
    /// </summary>
    public interface IEsp32Board : IDisposable
    {
        string BoardRefDes { get; }
        Esp32BoardState State { get; }

        /// <summary>Number of times the firmware was (re)started.</summary>
        int BootCount { get; }

        /// <summary>UART0's baud rate as the firmware set it (Serial.begin); 0 while the board is off or the UART is not set up.</summary>
        double SerialBaud { get; }

        /// <summary>The I²C buses the firmware's Wire and Wire1 drive (devices attach here).</summary>
        I2cBus I2c { get; }

        I2cBus I2c1 { get; }

        /// <summary>The SPI devices wired to the board's pins (SPI.transfer reaches them, a CS pin selects them).</summary>
        SpiBus Spi { get; }

        /// <summary>Text printed on UART0 during the last slice.</summary>
        event Action<string>? SerialOutput;

        /// <summary>Simulator notes: resets, crashes, what the engine cannot do yet.</summary>
        event Action<string>? Log;

        /// <summary>
        /// [api-dil] The simulator's notes in both languages, and whether one is a warning: a crash, a supply that dropped,
        /// memory the chip does not have, a line wired wrong. What the sketch itself logs (ESP_LOGx) is not among them.
        /// </summary>
        event Action<Told, bool>? Noted;

        /// <summary>
        /// [unified-timeline] A pad the firmware drives changed level: (simulation time in s, GPIO, new level). Each call
        /// is a change, so the level before it was the opposite.
        /// </summary>
        event Action<double, int, bool>? PinChanged;

        /// <summary>
        /// [unified-timeline] An interrupt handler ran: (start, end in simulation seconds, what it served, core 0 PRO / 1 APP).
        /// Only the hardware-compatible mode runs the chip's cores and sees them; the fast mode never raises it.
        /// </summary>
        event Action<double, double, string, int>? InterruptHandled;

        /// <summary>Runs the firmware for <paramref name="dt"/> seconds from <paramref name="now"/>; the caller then steps the circuit.</summary>
        void Advance(double dt, double now);

        /// <summary>Called on each accepted circuit substep (input edges at the solver's resolution).</summary>
        void OnSubstep(double time);

        /// <summary>Queues text for a UART's receive line.</summary>
        void SendSerial(string text, int port = 0);

        /// <summary>[neopixel] A WS2812B strip whose DIN is wired to <paramref name="gpio"/>: the frames the firmware sends there light it.</summary>
        void AttachLedStrip(int gpio, Devices.Ws2812Load strip);

        /// <summary>[kesme-ucu] A module's output wired to <paramref name="gpio"/>: what the firmware does to the module it reads there at once.</summary>
        void AttachSignal(int gpio, ISignalsBoard chip, Func<bool> reaches);

        /// <summary>What touchRead() returns for a touch pad (untouched ≈ 70–80, touched &lt; 20).</summary>
        void SetTouchValue(int gpio, int value);

        /// <summary>Presses EN: the firmware restarts at the next <see cref="Advance"/>.</summary>
        void Reset();

        /// <summary>
        /// [d8-7] A task of the sketch stands at a breakpoint (or the line a step asked for): the chip stays still until
        /// it is resumed, and the circuit should stop at <see cref="BreakTime"/> with it.
        /// </summary>
        bool BreakHalted => false;

        /// <summary>[d8-7] The simulation time the sketch stopped at (NaN while it runs).</summary>
        double BreakTime => double.NaN;
    }
}
