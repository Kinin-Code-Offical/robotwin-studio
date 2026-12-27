using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>[kesme-ucu] A module's chip with an output that tells its board something: an interrupt, a finished measurement.</summary>
    public interface ISignalsBoard
    {
        /// <summary>The level its output is at.</summary>
        bool SignalHigh { get; }

        /// <summary>It only pulls the line down; high, it lets go of it.</summary>
        bool SignalOpenDrain => false;

        /// <summary>Brings the chip to <paramref name="time"/> (s) and adds what its output did since the last call, in time order.</summary>
        void SignalUpto(double time, List<(double Time, bool High)> changes);
    }

    /// <summary>[kesme-ucu] A chip's output: its level, and the changes the circuit has not had yet (kept once something asks for them).</summary>
    internal sealed class SignalLine
    {
        private readonly List<(double Time, bool High)> _changes = new List<(double, bool)>();

        public SignalLine(bool high) => High = high;

        public bool High { get; private set; }

        /// <summary>Whether anything is wired to it.</summary>
        public bool Kept { get; private set; }

        public void Go(double time, bool high)
        {
            if (high == High) return;
            High = high;
            if (Kept) _changes.Add((time, high));
        }

        public void Take(List<(double Time, bool High)> into)
        {
            Kept = true;
            into.AddRange(_changes);
            _changes.Clear();
        }
    }

    /// <summary>
    /// [kesme-ucu] The interrupt outputs of a run's modules as pins of its circuit (docs/gelistirici/tasarim/kesme-uclari.md): before each slice of
    /// the circuit every chip is brought to the slice's end and its output's changes are laid out at their own times; without its supply a module lets go.
    /// </summary>
    public sealed class SignalLines
    {
        private readonly List<(DigitalPin Pin, ISignalsBoard Chip, Func<bool> Powered)> _lines = new List<(DigitalPin, ISignalsBoard, Func<bool>)>();
        private readonly List<(double Time, bool High)> _changes = new List<(double, bool)>();

        /// <summary>The output pin by which a part of the library tells its board; null: it has none.</summary>
        public static string? PinOf(string? partId) => partId switch
        {
            "mcp2515-module" or "mpu6050" => "INT",
            Design.AvionicsParts.Adxl375Id => "INT1",
            Design.SensingParts.CompassId => "DRDY",
            _ => null
        };

        /// <summary>
        /// A module's output for its part, on its supply or on the 3.3 V its regulator makes of it. Nothing when no wire goes to the pin:
        /// what it drives would reach nothing.
        /// </summary>
        internal static void Lay(Design.PartBuildContext c, string pin, int supply, int ground, bool idlesHigh, double ohms, bool regulated)
        {
            if (!c.Wired(pin)) return;
            c.Add(new DigitalPin(c.Sub(pin), c.Pin(pin), regulated ? Regulated(c, supply, ground) : supply, ground) { Mode = idlesHigh ? PinMode.OutputHigh : PinMode.OutputLow, DriveResistance = ohms });
        }

        /// <summary>[modul-rayi] The 3.3 V a module's own regulator makes of its supply, laid once: what its chip runs on and its bus is pulled up to.</summary>
        internal static int Regulated(Design.PartBuildContext c, int supply, int ground)
        {
            int rail = c.Internal("V33");
            if (c.Devices.Any(d => d.Id == c.Sub("LDO"))) return rail;
            c.Add(new LinearRegulator(c.Sub("LDO"), supply, ground, rail, 3.3)
            {
                Dropout = 0.28, RatedCurrent = 0.15, CurrentLimit = 0.35, ShutdownTempC = 170, MaxInputVoltage = 16, ThermalResistance = 250, QuiescentCurrent = 0, ChipPackage = "SOT23-5", PassesBack = true
            });
            return rail;
        }

        internal void Add(DigitalPin pin, ISignalsBoard chip, Func<bool> powered)
        {
            foreach (var line in _lines) if (ReferenceEquals(line.Pin, pin)) return;   // on the bus of two boards
            _lines.Add((pin, chip, powered));
        }

        internal void Clear() => _lines.Clear();

        /// <summary>The outputs over the circuit's coming <paramref name="dt"/> from <paramref name="now"/>.</summary>
        internal void Drive(double now, double dt)
        {
            foreach (var (pin, chip, powered) in _lines)
            {
                pin.ClearSchedule();
                if (!powered())
                {
                    pin.Mode = PinMode.Input;
                    continue;
                }

                chip.SignalUpto(now + dt, _changes);
                var released = chip.SignalOpenDrain ? PinMode.Input : PinMode.OutputHigh;
                bool high = _changes.Count > 0 ? !_changes[0].High : chip.SignalHigh;
                int next = 0;
                for (; next < _changes.Count && _changes[next].Time <= now; next++) high = _changes[next].High;
                pin.Mode = high ? released : PinMode.OutputLow;
                for (; next < _changes.Count; next++) pin.Schedule(_changes[next].Time, _changes[next].High ? released : PinMode.OutputLow);
                _changes.Clear();
            }
        }
    }

    /// <summary>
    /// [kesme-ucu] The modules' outputs a board reads. What the board does to a module (it reads the message it was interrupted for) changes the
    /// output at once, as on the bench: the circuit runs a slice behind, and a sketch that reads while INT is low would read every message twice.
    /// </summary>
    internal sealed class HeardSignals
    {
        private readonly List<(int Pin, ISignalsBoard Chip, Func<bool> Reaches)> _heard = new List<(int, ISignalsBoard, Func<bool>)>();
        private readonly Action<int, bool> _hear;

        /// <param name="hear">Gives the board the level of one of its pins.</param>
        public HeardSignals(SpiBus spi, I2cBus i2c, Action<int, bool> hear)
        {
            _hear = hear;
            spi.Ended += Look;
            i2c.Ended += Look;
        }

        /// <param name="reaches">Whether the output still gets to the pin.</param>
        public void Add(int pin, ISignalsBoard chip, Func<bool> reaches) => _heard.Add((pin, chip, reaches));

        private void Look(object device)
        {
            foreach (var (pin, chip, reaches) in _heard)
            {
                if (!ReferenceEquals(chip, device) || (chip.SignalOpenDrain && chip.SignalHigh) || !reaches()) continue;   // a line let go is whoever's else holds it
                _hear(pin, chip.SignalHigh);
            }
        }
    }
}
