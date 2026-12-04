using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Firmware.Can
{
    /// <summary>[d8-8] A CAN 2.0 frame: an 11-bit (standard) or 29-bit (extended) identifier, data or a remote request, 0–8 bytes.</summary>
    public sealed class CanFrame
    {
        public uint Id { get; set; }
        public bool Extended { get; set; }
        public bool Remote { get; set; }

        /// <summary>The data length code (0–8; a remote frame asks for this many bytes).</summary>
        public int Dlc { get; set; }

        public byte[] Data { get; set; } = Array.Empty<byte>();

        public CanFrame Clone() => new CanFrame { Id = Id, Extended = Extended, Remote = Remote, Dlc = Dlc, Data = (byte[])Data.Clone() };

        /// <summary>
        /// The frame's bits on the wire from SOF to the CRC delimiter's end, with the stuff bits the transmitter inserts
        /// (a bit of the other level after five of the same, from SOF to the CRC's last bit), then the ACK slot and
        /// delimiter, 7 EOF bits and the 3 bits of interframe space.
        /// </summary>
        public int BitsOnWire()
        {
            var bits = new List<bool> { false };   // SOF (dominant)
            void Put(uint value, int count)
            {
                for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
            }

            int dlc = Math.Max(0, Math.Min(15, Dlc));
            if (Extended)
            {
                Put(Id >> 18, 11);
                bits.Add(true);   // SRR
                bits.Add(true);   // IDE
                Put(Id & 0x3FFFF, 18);
                bits.Add(Remote);   // RTR
                bits.Add(false);   // r1
                bits.Add(false);   // r0
            }
            else
            {
                Put(Id & 0x7FF, 11);
                bits.Add(Remote);
                bits.Add(false);   // IDE
                bits.Add(false);   // r0
            }

            Put((uint)dlc, 4);
            if (!Remote)
                for (int i = 0; i < Math.Min(8, dlc) && i < Data.Length; i++) Put(Data[i], 8);
            uint crc = Crc15(bits);
            Put(crc, 15);
            int stuffed = 0, run = 1;
            bool last = bits[0];
            for (int i = 1; i < bits.Count; i++)
            {
                if (bits[i] == last) run++;
                else
                {
                    run = 1;
                    last = bits[i];
                }

                if (run == 5)
                {
                    stuffed++;   // the stuff bit, of the other level, starts the next run
                    last = !bits[i];
                    run = 1;
                }
            }

            return bits.Count + stuffed + 1 + 2 + 7 + 3;   // CRC delimiter, ACK slot + delimiter, EOF, IFS
        }

        private static uint Crc15(List<bool> bits)
        {
            uint crc = 0;
            foreach (bool b in bits)
            {
                bool next = b ^ ((crc >> 14) & 1) != 0;
                crc = (crc << 1) & 0x7FFF;
                if (next) crc ^= 0x4599;
            }

            return crc;
        }

        public override string ToString() =>
            $"{(Extended ? Id.ToString("X8") : Id.ToString("X3"))}{(Remote ? " RTR" : "")} [{Dlc}] {string.Join(" ", Data.Take(Math.Min(8, Dlc)).Select(b => b.ToString("X2")))}";
    }

    /// <summary>[d8-8] A node on a CAN bus: a controller behind its transceiver.</summary>
    public interface ICanNode
    {
        /// <summary>The bit rate it is set to (bit/s); 0 while it is not on the bus (configuration, sleep, off).</summary>
        double BitRate { get; }

        /// <summary>It answers frames with an ACK (not in listen-only mode).</summary>
        bool Acknowledges { get; }

        /// <summary>A frame another node sent, whole, at <paramref name="time"/> (its end).</summary>
        void Receive(CanFrame frame, double time);

        /// <summary>Its own frame left the bus: <paramref name="acknowledged"/> false when no node took it (an ACK error).</summary>
        void Sent(CanFrame frame, bool acknowledged, double time);
    }

    /// <summary>
    /// [d8-8] One CAN bus (the CANH / CANL pair its transceivers share): nodes ask to send, the bus sends one frame at a time
    /// for as long as its bits take at the sender's rate; when several wait as it goes idle the lowest identifier wins the
    /// arbitration (a standard frame before an extended one with the same base identifier). A frame reaches every other node
    /// set to the same rate; it is acknowledged when one of them acknowledges, else the sender sees an ACK error.
    /// </summary>
    public sealed class CanBus
    {
        private readonly List<ICanNode> _nodes = new List<ICanNode>();
        private readonly List<(ICanNode Node, CanFrame Frame, double Time)> _waiting = new List<(ICanNode, CanFrame, double)>();
        private (ICanNode Node, CanFrame Frame, double Start, double End)? _sending;
        private double _idleFrom;

        public IReadOnlyList<ICanNode> Nodes => _nodes;

        /// <summary>Every frame that went over the bus: (start, end, sender, frame, acknowledged).</summary>
        public event Action<double, double, ICanNode, CanFrame, bool>? Traffic;

        public void Join(ICanNode node)
        {
            if (!_nodes.Contains(node)) _nodes.Add(node);
        }

        /// <summary>The node asks to send <paramref name="frame"/> from <paramref name="time"/> on (one request a frame: asking again replaces it).</summary>
        public void Request(ICanNode node, CanFrame frame, double time)
        {
            _waiting.RemoveAll(w => w.Node == node && ReferenceEquals(w.Frame, frame));
            _waiting.Add((node, frame, time));
        }

        /// <summary>The request is taken back (an abort); a frame already on the wire finishes.</summary>
        public void Cancel(ICanNode node, CanFrame frame) => _waiting.RemoveAll(w => w.Node == node && ReferenceEquals(w.Frame, frame));

        /// <summary>The bus up to <paramref name="time"/>: frames end and are delivered, waiting ones win the bus.</summary>
        public void Advance(double time)
        {
            for (int guard = 0; guard < 10000; guard++)
            {
                if (_sending is { } s)
                {
                    if (time < s.End) return;
                    _sending = null;
                    _idleFrom = s.End;
                    bool acked = false;
                    foreach (var n in _nodes)
                    {
                        if (n == s.Node || !SameRate(n.BitRate, s.Node.BitRate)) continue;
                        n.Receive(s.Frame.Clone(), s.End);
                        acked |= n.Acknowledges;
                    }

                    Traffic?.Invoke(s.Start, s.End, s.Node, s.Frame, acked);
                    s.Node.Sent(s.Frame, acked, s.End);
                    continue;
                }

                if (_waiting.Count == 0) return;
                double start = Math.Max(_idleFrom, _waiting.Min(w => w.Time));
                if (start > time) return;
                var contenders = _waiting.Where(w => w.Time <= start && w.Node.BitRate > 0).ToList();
                if (contenders.Count == 0)
                {
                    _waiting.RemoveAll(w => w.Node.BitRate <= 0);   // a node that left the bus takes its requests with it
                    if (_waiting.Count == 0) return;
                    _idleFrom = Math.Max(_idleFrom, _waiting.Min(w => w.Time));
                    continue;
                }

                var win = contenders.OrderBy(w => Arbitration(w.Frame)).First();
                _waiting.Remove(win);
                double end = start + win.Frame.BitsOnWire() / win.Node.BitRate;
                _sending = (win.Node, win.Frame, start, end);
            }
        }

        /// <summary>The arbitration field as the wire compares it (dominant 0 wins): base identifier, SRR/RTR, IDE, extension, RTR.</summary>
        private static ulong Arbitration(CanFrame f)
        {
            if (!f.Extended) return ((ulong)(f.Id & 0x7FF) << 21) | ((f.Remote ? 1UL : 0) << 20);   // RTR, then IDE 0
            return ((ulong)(f.Id >> 18) << 21) | (1UL << 20) | (1UL << 19) | ((ulong)(f.Id & 0x3FFFF) << 1) | (f.Remote ? 1UL : 0);
        }

        private static bool SameRate(double a, double b) => a > 0 && b > 0 && Math.Abs(a - b) <= 0.005 * b;
    }

    /// <summary>[d8-8] The CAN buses of a circuit, one for each CANH net the transceivers share.</summary>
    public sealed class CanNetwork
    {
        private readonly Dictionary<int, CanBus> _buses = new Dictionary<int, CanBus>();

        public CanBus BusFor(int key)
        {
            if (!_buses.TryGetValue(key, out var bus)) _buses[key] = bus = new CanBus();
            return bus;
        }

        public IReadOnlyCollection<CanBus> Buses => _buses.Values;
    }
}
