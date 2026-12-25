using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Firmware.Can
{
    /// <summary>
    /// [d8-8] The ESP32's TWAI controller (an SJA1000-style CAN 2.0 controller) as ESP-IDF's driver uses it: the bit rate
    /// from the timing config (80 MHz APB / (BRP · (1 + TSEG1 + TSEG2))), normal, no-ACK or listen-only mode, the
    /// acceptance filter (single filter: code and mask over the identifier, RTR and the first data bytes; a 1 in the mask
    /// is "don't care"), the transmit queue sent one frame at a time and the receive queue that drops what does not fit;
    /// the error counters as the bus gives them (an ACK error counts 8, up to error passive). It is on the bus of the
    /// transceiver its TX pin drives.
    /// </summary>
    public sealed class Esp32Twai : ICanNode
    {
        public const int Normal = 0, NoAck = 1, ListenOnly = 2;
        public const uint AlertTxIdle = 0x01, AlertTxSuccess = 0x02, AlertRxData = 0x04, AlertTxFailed = 0x400, AlertRxQueueFull = 0x800;

        private readonly CanBus _bus;
        private readonly Queue<CanFrame> _tx = new Queue<CanFrame>();
        private readonly Queue<CanFrame> _rx = new Queue<CanFrame>();
        private CanFrame? _onBus;

        public Esp32Twai(CanBus bus, int mode, double bitRate, uint code, uint mask, bool single, int txQueue, int rxQueue)
        {
            _bus = bus;
            Mode = mode;
            ConfiguredBitRate = bitRate;
            Code = code;
            Mask = mask;
            SingleFilter = single;
            TxQueueLength = Math.Max(1, txQueue);
            RxQueueLength = Math.Max(1, rxQueue);
            bus.Join(this);
        }

        public int Mode { get; }
        public double ConfiguredBitRate { get; }
        public uint Code { get; }
        public uint Mask { get; }
        public bool SingleFilter { get; }
        public int TxQueueLength { get; }
        public int RxQueueLength { get; }
        public bool Running { get; private set; }
        public int TxErrors { get; private set; }
        public int RxMissed { get; private set; }
        public int TxFailed { get; private set; }
        public int BusErrors { get; private set; }
        public uint Alerts { get; set; }

        public double BitRate => Running ? ConfiguredBitRate : 0;
        public bool Acknowledges => Running && Mode == Normal;
        public int ToTransmit => _tx.Count + (_onBus != null ? 1 : 0);
        public int ToReceive => _rx.Count;

        public void Start(double now)
        {
            Running = true;
            _bus.Advance(now);
            Next(now);
        }

        public void Stop(double now)
        {
            _bus.Advance(now);
            Running = false;
            if (_onBus != null) _bus.Cancel(this, _onBus);
            _onBus = null;
            _tx.Clear();
        }

        public void Leave()
        {
            Running = false;
            if (_onBus != null) _bus.Cancel(this, _onBus);
            _onBus = null;
        }

        /// <summary>1 queued, 0 the queue is full, −2 listen-only (it never transmits).</summary>
        public int Transmit(CanFrame frame, double now)
        {
            _bus.Advance(now);
            if (Mode == ListenOnly) return -2;
            if (_tx.Count >= TxQueueLength) return 0;
            _tx.Enqueue(frame);
            Next(now);
            _bus.Advance(now);
            return 1;
        }

        public CanFrame? Receive(double now)
        {
            _bus.Advance(now);
            return _rx.Count > 0 ? _rx.Dequeue() : null;
        }

        public void Poll(double now) => _bus.Advance(now);

        public void ClearTransmit()
        {
            _tx.Clear();
        }

        private void Next(double now)
        {
            if (!Running || _onBus != null || _tx.Count == 0) return;
            _onBus = _tx.Dequeue();
            _bus.Request(this, _onBus, now);
        }

        public void Sent(CanFrame frame, bool acknowledged, double time)
        {
            if (!ReferenceEquals(frame, _onBus)) return;
            if (acknowledged || Mode == NoAck)
            {
                if (TxErrors > 0) TxErrors--;
                _onBus = null;
                Alerts |= AlertTxSuccess;
                Next(time);
                if (_onBus == null) Alerts |= AlertTxIdle;
                return;
            }

            // an ACK error: the error frame, then the controller tries again (an error-passive node counts no more ACK errors)
            BusErrors++;
            if (TxErrors < 128) TxErrors = Math.Min(255, TxErrors + 8);
            Alerts |= AlertTxFailed;
            _bus.Request(this, frame, time + 14 / ConfiguredBitRate);
        }

        public void Receive(CanFrame frame, double time)
        {
            if (!Running || !Accepts(frame)) return;
            if (_rx.Count >= RxQueueLength)
            {
                RxMissed++;
                Alerts |= AlertRxQueueFull;
                return;
            }

            _rx.Enqueue(frame);
            Alerts |= AlertRxData;
        }

        /// <summary>The single acceptance filter (ESP-IDF's layout); the dual filter's two halves each over the identifier.</summary>
        private bool Accepts(CanFrame f)
        {
            if (Mask == 0xFFFFFFFF) return true;
            uint rtr = f.Remote ? 1u : 0u;
            byte d0 = f.Data.Length > 0 ? f.Data[0] : (byte)0, d1 = f.Data.Length > 1 ? f.Data[1] : (byte)0;
            if (SingleFilter)
            {
                uint v = f.Extended ? f.Id << 3 | rtr << 2 : f.Id << 21 | rtr << 20 | (uint)d0 << 8 | d1;
                return ((v ^ Code) & ~Mask) == 0;
            }

            // dual: each half compares the identifier's top bits (standard: all 11 and RTR)
            uint id16 = f.Extended ? f.Id >> 13 : f.Id << 5 | rtr << 4;
            bool Half(uint code, uint mask) => ((id16 ^ code) & ~mask & (f.Extended ? 0xFFFFu : 0xFFF0u)) == 0;
            return Half(Code >> 16, Mask >> 16) || Half(Code & 0xFFFF, Mask & 0xFFFF);
        }
    }
}
