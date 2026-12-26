using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>
    /// A device on an I²C bus, seen byte by byte from the master side. The bus
    /// calls <see cref="Start"/> after the address byte; a device that returns
    /// false NACKs its address.
    /// </summary>
    public interface II2cDevice
    {
        /// <summary>7-bit bus address.</summary>
        byte Address { get; }

        /// <summary>Address phase. <paramref name="read"/> is the R/W bit. Return true to ACK.</summary>
        bool Start(bool read);

        /// <summary>Master writes one byte; return true to ACK it.</summary>
        bool Write(byte value);

        /// <summary>Master reads one byte; <paramref name="ack"/> is the master's ACK for it.</summary>
        byte Read(bool ack);

        /// <summary>STOP condition (or a repeated START addressed elsewhere).</summary>
        void Stop();
    }

    /// <summary>
    /// Logical I²C bus shared by a microcontroller and the devices wired to its SDA/SCL. [i2c-adres] The lines are open drain: every device at the
    /// address answers, takes what is written, and a bit read is 1 only where all of them let the line go.
    /// </summary>
    public sealed class I2cBus
    {
        private readonly List<II2cDevice> _active = new List<II2cDevice>();
        private byte _address;

        public List<II2cDevice> Devices { get; } = new List<II2cDevice>();

        /// <summary>Raised for every completed transfer: (address, isRead, byte, acked).</summary>
        public event Action<byte, bool, byte, bool>? Traffic;

        /// <summary>[kesme-ucu] A device was let go: a STOP, or a START for another transfer.</summary>
        internal event Action<object>? Ended;

        private void LetGo()
        {
            if (_active.Count == 0) return;
            foreach (var device in _active) device.Stop();
            if (Ended is { } ended)
                foreach (var device in _active) ended(device is GatedI2cDevice gated ? gated.Inner : device);
            _active.Clear();
        }

        public II2cDevice? Find(byte address)
        {
            foreach (var d in Devices)
            {
                if (d.Address == address) return d;
            }

            return null;
        }

        /// <summary>START + address byte. Returns true when a device ACKs.</summary>
        public bool BeginTransfer(byte address, bool read)
        {
            LetGo();
            _address = address;
            foreach (var d in Devices)
                if (d.Address == address && d.Start(read)) _active.Add(d);
            bool ack = _active.Count > 0;
            Traffic?.Invoke(address, read, (byte)((address << 1) | (read ? 1 : 0)), ack);
            return ack;
        }

        public bool WriteByte(byte value)
        {
            bool ack = false;
            foreach (var d in _active) ack |= d.Write(value);
            Traffic?.Invoke(_active.Count > 0 ? _address : (byte)0, false, value, ack);
            return ack;
        }

        public byte ReadByte(bool ack)
        {
            byte v = 0xFF;
            foreach (var d in _active) v &= d.Read(ack);
            Traffic?.Invoke(_active.Count > 0 ? _address : (byte)0, true, v, ack);
            return v;
        }

        public void EndTransfer()
        {
            LetGo();
        }
    }
}

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>Wraps a bus device so it only answers while its module is powered.</summary>
    public sealed class GatedI2cDevice : II2cDevice
    {
        private readonly Func<bool> _answers;

        /// <param name="answers">Whether the module has its supply and its two lines are on the bus.</param>
        public GatedI2cDevice(II2cDevice inner, Func<bool> answers)
        {
            Inner = inner;
            _answers = answers;
        }

        public II2cDevice Inner { get; }
        public byte Address => Inner.Address;
        public bool Start(bool read) => _answers() && Inner.Start(read);
        public bool Write(byte value) => Inner.Write(value);
        public byte Read(bool ack) => Inner.Read(ack);
        public void Stop() => Inner.Stop();
    }
}
