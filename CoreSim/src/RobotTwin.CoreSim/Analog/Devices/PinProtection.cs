using System;

namespace RobotTwin.CoreSim.Analog.Devices
{
    /// <summary>
    /// [pin-koruma] What a chip's pin does with a voltage outside its supply, and how much of it the data sheet allows. Under the ground every
    /// pin conducts through a diode. Above the supply it is one of two kinds: a diode to the supply (the current flows into the rail, and feeds
    /// a board that is switched off), or none (a five-volt or fault tolerant pad), which lets nothing through until it gives way.
    /// </summary>
    public sealed class PinProtection
    {
        private PinProtection(bool toSupply, double maxAbove, double maxInput, double rating, double givesWayAt)
        {
            ToSupply = toSupply;
            MaxAbove = maxAbove;
            MaxInput = maxInput;
            Rating = rating;
            GivesWayAt = givesWayAt;
        }

        /// <summary>A diode leads from the pin to its supply.</summary>
        public bool ToSupply { get; }

        /// <summary>How far above its supply the pin may be held (V); not used where <see cref="MaxInput"/> is told.</summary>
        public double MaxAbove { get; }

        /// <summary>The highest voltage it may be held at whatever its supply (V); 0: told by <see cref="MaxAbove"/>.</summary>
        public double MaxInput { get; }

        /// <summary>The current its diodes may carry (A).</summary>
        public double Rating { get; }

        /// <summary>Without a diode to the supply: where it breaks down to the ground (V).</summary>
        public double GivesWayAt { get; }

        /// <summary>A protection diode's forward voltage (V) and resistance (Ω): of the usual size, no data sheet of these chips tells them.</summary>
        public const double Forward = 0.6, Resistance = 20.0;

        /// <summary>The highest voltage it may be held at (V) on <paramref name="supply"/>.</summary>
        public double Highest(double supply) => MaxInput > 0 ? MaxInput : Math.Max(0.0, supply) + MaxAbove;

        /// <summary>ATmega328P/2560: diodes to VCC and to the ground; −0.5 V to VCC + 0.5 V. Newer AVRs' sheets allow 1 mA of injected current at 5 V.</summary>
        public static PinProtection Avr { get; } = new PinProtection(true, 0.5, 0, 1e-3, double.PositiveInfinity);

        /// <summary>RP2040, GP26–29 (the ADC's): a diode to IOVDD; IOVDD + 0.5 V.</summary>
        public static PinProtection Rp2040Analog { get; } = new PinProtection(true, 0.5, 0, 1e-3, double.PositiveInfinity);

        /// <summary>RP2040, the others: fault tolerant pads, no current into a chip that is off; IOVDD + 0.5 V.</summary>
        public static PinProtection Rp2040Digital { get; } = new PinProtection(false, 0.5, 0, 1e-3, 6.0);

        /// <summary>ESP32: VDD + 0.3 V. No diode to VDD is told of; its pads break down at about 6 V.</summary>
        public static PinProtection Esp32 { get; } = new PinProtection(false, 0.3, 0, 1e-3, 6.0);

        /// <summary>[modul-giris] BC417 (an HC-05's Bluetooth chip): VDD + 0.4 V. No diode to VDD is told of; where its pads break down is taken as the ESP32's.</summary>
        public static PinProtection Bc417 { get; } = new PinProtection(false, 0.4, 0, 1e-3, 6.0);

        /// <summary>STM32, an ordinary pin: diodes to both, 5 mA; VDD + 0.3 V.</summary>
        public static PinProtection Stm32 { get; } = new PinProtection(true, 0.3, 0, 5e-3, double.PositiveInfinity);

        /// <summary>STM32, a five-volt tolerant pin (FT): held at up to 5.5 V; its absolute maximum is VDD + 4 V.</summary>
        public static PinProtection Stm32FiveVolt { get; } = new PinProtection(false, 0, 5.5, 5e-3, 7.3);
    }
}
