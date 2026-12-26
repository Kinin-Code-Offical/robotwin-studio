using System;
using RobotTwin.CoreSim.Firmware.Can;

namespace RobotTwin.CoreSim.Firmware.Devices
{
    /// <summary>
    /// [d8-8] Microchip MCP2515 stand-alone CAN controller (the common module, with its TJA1050 transceiver and crystal), as
    /// its datasheet (DS20001801) describes it over SPI: RESET, READ, WRITE, BIT MODIFY, READ STATUS, RX STATUS, LOAD TX
    /// BUFFER, READ RX BUFFER and RTS; the 128 registers (CNF1–3 set the bit time from the crystal, CANCTRL the mode:
    /// configuration, normal, sleep, loopback, listen-only), three transmit buffers sent by priority, two receive buffers
    /// with their masks, six filters and rollover, CANINTF's flags and the transmit error counter. The bus carries the
    /// frames (CanBus); the controller's clock is the simulation's.
    /// </summary>
    public sealed class Mcp2515 : ISpiDevice, ICanNode, ISuppliedDevice, ISignalsBoard
    {
        public const byte CanStat = 0x0E, CanCtrl = 0x0F, Tec = 0x1C, Rec = 0x1D, Cnf3 = 0x28, Cnf2 = 0x29, Cnf1 = 0x2A,
            CanIntE = 0x2B, CanIntF = 0x2C, Eflg = 0x2D, TxB0Ctrl = 0x30, RxB0Ctrl = 0x60, RxB1Ctrl = 0x70;

        private const int ModeNormal = 0, ModeSleep = 1, ModeLoopback = 2, ModeListen = 3, ModeConfig = 4;

        private readonly byte[] _reg = new byte[128];
        private readonly CanBus? _bus;
        private readonly Func<double> _now;
        private readonly CanFrame?[] _queued = new CanFrame?[3];

        // the SPI command being clocked in
        private int _step;
        private byte _command, _address, _mask;
        private int _rxRead = -1;

        public Mcp2515(CanBus? bus, Func<double> now, double crystalHz = 8e6)
        {
            _bus = bus;
            _now = now;
            CrystalHz = crystalHz;
            bus?.Join(this);
            Reset();
        }

        /// <summary>The oscillator the module carries (8 MHz on the common blue boards, 16 MHz on others).</summary>
        public double CrystalHz { get; }

        /// <summary>The INT pin's state: low (true here) while an enabled interrupt flag is set.</summary>
        public bool Interrupt => (_reg[CanIntF] & _reg[CanIntE]) != 0;

        private readonly SignalLine _int = new SignalLine(true);

        public bool SignalHigh => _int.High;

        public void SignalUpto(double time, System.Collections.Generic.List<(double Time, bool High)> changes)
        {
            _bus?.Advance(time);   // a frame comes whether or not anybody asks for it
            _int.Take(changes);
        }

        public int Mode => _reg[CanStat] >> 5;

        public byte Register(int address) => _reg[address & 0x7F];

        /// <summary>The bit time CNF1–CNF3 make of the crystal: 1 / (2·(BRP+1)/Fosc · (1 + PRSEG+1 + PHSEG1+1 + PHSEG2+1)).</summary>
        public double ConfiguredBitRate
        {
            get
            {
                int brp = _reg[Cnf1] & 0x3F;
                int prop = (_reg[Cnf2] & 0x07) + 1, ps1 = ((_reg[Cnf2] >> 3) & 0x07) + 1;
                int ps2 = (_reg[Cnf2] & 0x80) != 0 ? (_reg[Cnf3] & 0x07) + 1 : Math.Max(ps1, 2);   // BTLMODE 0: PS2 = max(PS1, IPT)
                double tq = 2.0 * (brp + 1) / CrystalHz;
                return 1.0 / (tq * (1 + prop + ps1 + ps2));
            }
        }

        public double BitRate => Mode == ModeNormal || Mode == ModeListen ? ConfiguredBitRate : 0;

        public bool Acknowledges => Mode == ModeNormal;

        private bool _supplied = true;

        /// <summary>Without its supply the chip forgets its registers.</summary>
        public bool Supplied
        {
            get => _supplied;
            set
            {
                if (_supplied && !value) Reset();
                _supplied = value;
            }
        }

        private void Reset()
        {
            Array.Clear(_reg, 0, _reg.Length);
            _reg[CanCtrl] = 0x87;   // REQOP configuration, CLKOUT enabled, /8
            _reg[CanStat] = 0x80;
            for (int i = 0; i < 3; i++) Withdraw(i);
            _int.Go(_now(), true);
        }

        private void Withdraw(int buffer)
        {
            if (_queued[buffer] is { } f) _bus?.Cancel(this, f);
            _queued[buffer] = null;
        }

        // ================================================================ SPI

        public void Select(bool selected)
        {
            _bus?.Advance(_now());
            if (selected)
            {
                _step = 0;
                return;
            }

            // READ RX BUFFER clears the buffer's flag when CS rises
            if (_rxRead >= 0) _reg[CanIntF] &= (byte)~(1 << _rxRead);
            _rxRead = -1;
            _int.Go(_now(), !Interrupt);
        }

        public byte Transfer(byte mosi)
        {
            if (_step == 0)
            {
                _command = mosi;
                _step = 1;
                switch (mosi)
                {
                    case 0xC0:   // RESET
                        Reset();
                        return 0xFF;
                    case 0xA0: case 0xB0:
                        return 0xFF;
                }

                if ((mosi & 0xF8) == 0x80)   // RTS
                {
                    for (int b = 0; b < 3; b++)
                        if ((mosi & (1 << b)) != 0) Write((byte)(TxB0Ctrl + 0x10 * b), (byte)(_reg[TxB0Ctrl + 0x10 * b] | 0x08));
                    return 0xFF;
                }

                if ((mosi & 0xF8) == 0x40)   // LOAD TX BUFFER: TXBnSIDH (abc even) or TXBnD0 (odd)
                {
                    int n = (mosi & 7) / 2;
                    _address = (byte)(TxB0Ctrl + 0x10 * Math.Min(n, 2) + ((mosi & 1) != 0 ? 6 : 1));
                    _step = 3;
                }
                else if ((mosi & 0xF9) == 0x90)   // READ RX BUFFER
                {
                    int n = (mosi >> 2) & 1;
                    _address = (byte)(RxB0Ctrl + 0x10 * n + ((mosi & 2) != 0 ? 6 : 1));
                    _rxRead = n;
                    _step = 4;
                }

                return 0xFF;
            }

            switch (_command)
            {
                case 0x03:   // READ addr, then data out
                    if (_step == 1)
                    {
                        _address = (byte)(mosi & 0x7F);
                        _step = 4;
                        return 0xFF;
                    }

                    break;
                case 0x02:   // WRITE addr, then data in
                    if (_step == 1)
                    {
                        _address = (byte)(mosi & 0x7F);
                        _step = 3;
                        return 0xFF;
                    }

                    break;
                case 0x05:   // BIT MODIFY addr mask data
                    if (_step == 1)
                    {
                        _address = (byte)(mosi & 0x7F);
                        _step = 2;
                        return 0xFF;
                    }

                    if (_step == 2)
                    {
                        _mask = mosi;
                        _step = 5;
                        return 0xFF;
                    }

                    if (_step == 5)
                    {
                        Write(_address, (byte)((_reg[_address] & ~_mask) | (mosi & _mask)));
                        _step = 6;
                    }

                    return 0xFF;
                case 0xA0:   // READ STATUS, repeated while clocked
                    return Status();
                case 0xB0:   // RX STATUS
                    return RxStatus();
            }

            if (_step == 3)   // writing on (WRITE, LOAD TX BUFFER)
            {
                Write(_address, mosi);
                _address = (byte)((_address + 1) & 0x7F);
                return 0xFF;
            }

            if (_step == 4)   // reading on (READ, READ RX BUFFER)
            {
                byte v = _reg[_address];
                _address = (byte)((_address + 1) & 0x7F);
                return v;
            }

            return 0xFF;
        }

        private byte Status()
        {
            byte f = _reg[CanIntF];
            int s = (f & 0x03) | ((_reg[0x30] & 0x08) >> 1) | ((f & 0x04) << 1) | ((_reg[0x40] & 0x08) << 1) | ((f & 0x08) << 2) | ((_reg[0x50] & 0x08) << 3) | ((f & 0x10) << 3);
            return (byte)s;
        }

        private byte RxStatus()
        {
            byte f = _reg[CanIntF];
            int which = f & 0x03;
            int b = (f & 1) != 0 ? 0 : (f & 2) != 0 ? 1 : -1;
            int type = 0, filter = 0;
            if (b >= 0)
            {
                byte sidl = _reg[RxB0Ctrl + 0x10 * b + 2];
                bool ext = (sidl & 0x08) != 0;
                bool rtr = ext ? (_reg[RxB0Ctrl + 0x10 * b + 5] & 0x40) != 0 : (sidl & 0x10) != 0;
                type = (ext ? 2 : 0) | (rtr ? 1 : 0);
                filter = _reg[RxB0Ctrl + 0x10 * b] & 0x07;
            }

            return (byte)((which << 6) | (type << 3) | filter);
        }

        // ================================================================ registers

        private void Write(byte address, byte value)
        {
            address &= 0x7F;
            int low = address & 0x0F;
            if (low == 0x0E) return;   // CANSTAT is read-only
            if (low == 0x0F)
            {
                _reg[CanCtrl] = value;
                SetMode(value >> 5);
                if ((value & 0x10) != 0)   // ABAT: every pending transmission is aborted
                    for (int b = 0; b < 3; b++) Abort(b);
                return;
            }

            bool config = Mode == ModeConfig;
            // CNF1–3, the filters and masks change only in configuration mode
            if (!config && (address < 0x0E || (address >= 0x10 && address < 0x1C) || (address >= 0x20 && address <= Cnf1))) return;
            if (address == Tec || address == Rec) return;
            if (address == TxB0Ctrl || address == 0x40 || address == 0x50)
            {
                int b = (address - TxB0Ctrl) >> 4;
                byte before = _reg[address];
                _reg[address] = (byte)((before & 0x70) | (value & 0x0B));   // ABTF, MLOA, TXERR read-only
                if ((value & 0x08) != 0 && (before & 0x08) == 0) Transmit(b);
                else if ((value & 0x08) == 0 && (before & 0x08) != 0) Abort(b);
                return;
            }

            _reg[address] = value;
            if (address == CanIntE || address == CanIntF) _int.Go(_now(), !Interrupt);
        }

        private void SetMode(int requested)
        {
            requested &= 7;
            if (requested > 4) requested = ModeConfig;
            _reg[CanStat] = (byte)((_reg[CanStat] & 0x1F) | (requested << 5));
            if (requested == ModeConfig || requested == ModeSleep)
                for (int b = 0; b < 3; b++) Withdraw(b);
            else
                for (int b = 0; b < 3; b++)
                    if ((_reg[TxB0Ctrl + 0x10 * b] & 0x08) != 0 && _queued[b] == null) Transmit(b);
        }

        private void Abort(int b)
        {
            int ctrl = TxB0Ctrl + 0x10 * b;
            if ((_reg[ctrl] & 0x08) == 0) return;
            Withdraw(b);
            _reg[ctrl] = (byte)((_reg[ctrl] & ~0x08) | 0x40);   // ABTF
        }

        /// <summary>TXREQ set: the buffer's frame goes to the bus (or straight back in loopback); in configuration the request waits.</summary>
        private void Transmit(int b)
        {
            int ctrl = TxB0Ctrl + 0x10 * b;
            _reg[ctrl] = (byte)(_reg[ctrl] & ~0x70);   // clears ABTF, MLOA, TXERR
            var frame = FrameAt(ctrl + 1, tx: true);
            double now = _now();
            if (Mode == ModeLoopback)
            {
                Accept(frame);
                Done(b, now);
                return;
            }

            if (Mode != ModeNormal || _bus == null) return;
            Withdraw(b);
            _queued[b] = frame;
            // the three buffers by TXP, then the highest-numbered: the bus sees them one after another
            _bus.Request(this, frame, now + (3 - (_reg[ctrl] & 3)) * 1e-12 + b * 1e-13);
            _bus.Advance(now);
        }

        private void Done(int b, double time)
        {
            int ctrl = TxB0Ctrl + 0x10 * b;
            _reg[ctrl] = (byte)(_reg[ctrl] & ~0x08);
            _reg[CanIntF] |= (byte)(0x04 << b);   // TXnIF
        }

        public void Sent(CanFrame frame, bool acknowledged, double time)
        {
            WasSent(frame, acknowledged, time);
            _int.Go(time, !Interrupt);
        }

        private void WasSent(CanFrame frame, bool acknowledged, double time)
        {
            int b = Array.FindIndex(_queued, q => ReferenceEquals(q, frame));
            if (b < 0) return;
            int ctrl = TxB0Ctrl + 0x10 * b;
            if (acknowledged)
            {
                _queued[b] = null;
                if (_reg[Tec] > 0) _reg[Tec]--;
                Done(b, time);
                return;
            }

            // an ACK error: TXERR, the error counter (an error-passive node no longer counts ACK errors), and a retry unless one-shot
            _reg[ctrl] |= 0x10;
            if (_reg[Tec] < 128) _reg[Tec] = (byte)Math.Min(255, _reg[Tec] + 8);
            _reg[Eflg] = (byte)((_reg[Eflg] & ~0x31) | (_reg[Tec] >= 96 ? 0x05 : 0) | (_reg[Tec] >= 128 ? 0x10 : 0));
            _reg[CanIntF] |= 0x80;   // MERRF
            if ((_reg[CanCtrl] & 0x08) != 0)   // OSM
            {
                _queued[b] = null;
                _reg[ctrl] = (byte)(_reg[ctrl] & ~0x08);
                return;
            }

            // the error frame and the bus idle again: 6 + 8 bits, then the retry
            _bus?.Request(this, frame, time + 14 / Math.Max(1, ConfiguredBitRate));
        }

        public void Receive(CanFrame frame, double time)
        {
            if (Mode != ModeNormal && Mode != ModeListen) return;
            Accept(frame);
            _int.Go(time, !Interrupt);
        }

        /// <summary>A frame off the bus into RXB0 or RXB1 through the masks and filters (rollover into RXB1 when BUKT is set).</summary>
        private void Accept(CanFrame frame)
        {
            int filter0 = Match(frame, 0, 0x00) ? 0 : Match(frame, 0, 0x04) ? 1 : -1;
            int filter1 = Match(frame, 1, 0x08) ? 2 : Match(frame, 1, 0x10) ? 3 : Match(frame, 1, 0x14) ? 4 : Match(frame, 1, 0x18) ? 5 : -1;
            bool anyRx0 = (_reg[RxB0Ctrl] & 0x60) == 0x60, anyRx1 = (_reg[RxB1Ctrl] & 0x60) == 0x60;
            if (anyRx0) filter0 = 0;
            if (anyRx1) filter1 = 2;
            bool rx0Full = (_reg[CanIntF] & 1) != 0, rx1Full = (_reg[CanIntF] & 2) != 0;
            if (filter0 >= 0 && !rx0Full)
            {
                Store(0, frame, filter0);
                return;
            }

            if (filter0 >= 0 && (_reg[RxB0Ctrl] & 0x04) != 0 && !rx1Full)   // BUKT
            {
                Store(1, frame, filter0);
                return;
            }

            if (filter1 >= 0 && !rx1Full)
            {
                Store(1, frame, filter1);
                return;
            }

            if (filter0 >= 0 || filter1 >= 0)
            {
                _reg[Eflg] |= (byte)(rx0Full && filter0 >= 0 ? 0x40 : 0x80);   // RX0OVR / RX1OVR
                _reg[CanIntF] |= 0x20;   // ERRIF
            }
        }

        private bool Match(CanFrame f, int mask, int filterAt)
        {
            uint m = IdAt(0x20 + 4 * mask, out _), fid = IdAt(filterAt, out bool fext);
            if (m == 0) return true;
            if (fext != f.Extended) return false;
            uint id = f.Extended ? f.Id : f.Id << 18;
            uint mm = f.Extended ? m : m & 0x1FFC0000;   // a standard frame's filter: the SID bits (the data bytes are not compared here)
            return ((id ^ (f.Extended ? fid : fid & 0x1FFC0000)) & mm) == 0;
        }

        /// <summary>The 29-bit identifier in SIDH, SIDL, EID8, EID0 at <paramref name="at"/> (SID in bits 28–18).</summary>
        private uint IdAt(int at, out bool extended)
        {
            byte sidh = _reg[at], sidl = _reg[at + 1];
            extended = (sidl & 0x08) != 0;
            uint sid = (uint)(sidh << 3 | sidl >> 5);
            uint eid = (uint)((sidl & 3) << 16 | _reg[at + 2] << 8 | _reg[at + 3]);
            return sid << 18 | eid;
        }

        private CanFrame FrameAt(int at, bool tx)
        {
            uint id = IdAt(at, out bool ext);
            byte dlc = _reg[at + 4];
            var f = new CanFrame { Extended = ext, Id = ext ? id : id >> 18, Remote = (dlc & 0x40) != 0, Dlc = dlc & 0x0F };
            int n = Math.Min(8, f.Dlc);
            f.Data = new byte[f.Remote ? 0 : n];
            for (int i = 0; i < f.Data.Length; i++) f.Data[i] = _reg[at + 5 + i];
            return f;
        }

        private void Store(int b, CanFrame f, int filter)
        {
            int at = RxB0Ctrl + 0x10 * b;
            uint id = f.Extended ? f.Id : f.Id << 18;
            _reg[at + 1] = (byte)(id >> 21);
            _reg[at + 2] = (byte)(((id >> 18) & 7) << 5 | (f.Extended ? 0x08 : 0) | (!f.Extended && f.Remote ? 0x10 : 0) | ((id >> 16) & 3));
            _reg[at + 3] = (byte)(id >> 8);
            _reg[at + 4] = (byte)id;
            _reg[at + 5] = (byte)((f.Extended && f.Remote ? 0x40 : 0) | (f.Dlc & 0x0F));
            for (int i = 0; i < 8; i++) _reg[at + 6 + i] = i < f.Data.Length ? f.Data[i] : (byte)0;
            int rtrBit = f.Remote ? 0x08 : 0;
            _reg[at] = (byte)((_reg[at] & 0x64) | rtrBit | (b == 0 ? (filter & 1) : filter));
            _reg[CanIntF] |= (byte)(1 << b);
        }
    }
}
