using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;

namespace RobotTwin.CoreSim.Hil
{
    /// <summary>
    /// [hil-seri] A real board standing in for a world board over a serial line (or TCP): the board's pin writes (D, P, S
    /// lines) hold the world board's pins as its own firmware would, and the world board's input pins go back to it (A in
    /// millivolts, I as a level) when they change and every 100 ms of simulated time. Echo lines measure the round trip.
    /// The world board's own firmware does not run while the link is up.
    /// </summary>
    public sealed class HilLink : IDisposable
    {
        public const double RefreshSeconds = 0.1;
        public const double LostAfterSeconds = 0.5;
        private const int EchoEveryMs = 100;
        private const int MaxRoundTrips = 256;
        private const int MaxReadsPerSlice = 16;   // [istemci-dayanikli] 64 KB: a board that never stops sending does not hold the step

        private readonly SimRunner _runner;
        private readonly IHilTransport _line;
        private readonly HilLineReader _reader = new HilLineReader();
        private readonly List<HilFrame> _frames = new List<HilFrame>();
        private readonly byte[] _buffer = new byte[4096];
        private readonly StringBuilder _out = new StringBuilder();
        private readonly Stopwatch _wall = Stopwatch.StartNew();
        private readonly HashSet<int> _outputs = new HashSet<int>();
        private readonly Dictionary<int, long> _sent = new Dictionary<int, long>();
        private readonly Dictionary<int, double> _echoes = new Dictionary<int, double>();
        private readonly List<double> _roundTrips = new List<double>();
        private readonly List<(int Number, string Name, DigitalPin Device, bool Analog)> _inputs;
        private double _nextRefresh;
        private double _lastFrameWall = double.NaN;
        private int _nextEcho = 1;
        private double _lastEchoWall = double.NegativeInfinity;
        private bool _lostReported;

        internal HilLink(SimRunner runner, BoardInfo board, IHilTransport line, double slowMs)
        {
            _runner = runner;
            Board = board;
            _line = line;
            SlowMs = slowMs;
            _inputs = runner.Compiled!.DevicesOf(board.RefDes).OfType<DigitalPin>()
                .Select(d => (Number: PinNumber(board, Short(board, d.Id)), Name: Short(board, d.Id), Device: d, Analog: IsAnalog(board, Short(board, d.Id))))
                .Where(p => p.Number >= 0).OrderBy(p => p.Number).ToList();
            Send(HilProtocol.Line('H', "?"));
            Flush();
        }

        public BoardInfo Board { get; }
        public string Transport => _line.Describe;
        public string Firmware { get; private set; } = string.Empty;
        public double SlowMs { get; set; }
        public long FramesIn => _reader.Frames;
        public long FramesOut { get; private set; }
        public long CrcErrors => _reader.CrcErrors;
        public long Garbage => _reader.Garbage;

        /// <summary>Echoes sent that never came back within a second (lost lines).</summary>
        public long Lost { get; private set; }

        /// <summary>[istemci-dayanikli] Why the line to the board is gone (its cable pulled, its connection closed); null while it stands. The run goes on without it.</summary>
        public Told? Failure { get; private set; }

        public bool Alive => Failure == null && !double.IsNaN(_lastFrameWall) && Now - _lastFrameWall < LostAfterSeconds;

        internal bool StoodIn { get; set; }

        private double Now => _wall.Elapsed.TotalSeconds;

        /// <summary>Waits (wall clock) for the board's hello; false when none came in time. Only for a board running apart.</summary>
        public bool WaitHello(double seconds)
        {
            var until = Now + seconds;
            while (Now < until)
            {
                Read(0);
                if (Firmware.Length > 0) return true;
                if (Failure != null) return false;
                System.Threading.Thread.Sleep(5);
            }

            return false;
        }

        /// <summary>One slice of the world: what the board wrote takes hold, inputs that changed (or are due) go out.</summary>
        internal void Pump(double simTime)
        {
            if (Failure != null) return;
            Read(simTime);
            if (Failure != null) return;
            if (simTime >= _nextRefresh - 1e-12)
            {
                SendInputs(true);
                _nextRefresh = simTime + RefreshSeconds;
            }
            else SendInputs(false);

            double now = Now;
            if (now - _lastEchoWall >= EchoEveryMs / 1000.0)
            {
                _lastEchoWall = now;
                int seq = _nextEcho++;
                _echoes[seq] = now;
                Send(HilProtocol.Line('T', seq.ToString(CultureInfo.InvariantCulture)));
                foreach (var old in _echoes.Where(kv => now - kv.Value > 1.0).Select(kv => kv.Key).ToList())
                {
                    _echoes.Remove(old);
                    Lost++;
                }
            }

            try
            {
                Flush();
            }
            catch (Exception ex) when (LineFault(ex))
            {
                Broke(ex, simTime);
                return;
            }

            if (!double.IsNaN(_lastFrameWall))
            {
                bool silent = now - _lastFrameWall >= LostAfterSeconds;
                if (silent && !_lostReported)
                {
                    _lostReported = true;
                    _runner.AddEvent(new RunnerEvent(simTime, Board.RefDes, RunnerEventKind.Warning, Board.RefDes + ": gerçek kart yarım saniyedir bir şey göndermedi")
                        { Code = EventCodes.HilLost, English = Board.RefDes + ": the real board sent nothing for half a second" });
                }
            }
        }

        private void Read(double simTime)
        {
            Exception? broke = null;
            try
            {
                int n;
                for (int k = 0; k < MaxReadsPerSlice && (n = _line.Read(_buffer)) > 0; k++)
                {
                    _reader.Feed(_buffer, n, _frames);
                    _lastFrameWall = _frames.Count > 0 ? Now : _lastFrameWall;
                }
            }
            catch (Exception ex) when (LineFault(ex))
            {
                broke = ex;
            }

            Take(simTime);   // what it sent before the line broke holds
            if (broke != null) Broke(broke, simTime);
        }

        private static bool LineFault(Exception ex) =>
            ex is System.IO.IOException || ex is System.Net.Sockets.SocketException || ex is TimeoutException || ex is InvalidOperationException || ex is UnauthorizedAccessException;

        /// <summary>The line is gone: said once, and the world goes on with the pins as the board left them.</summary>
        private void Broke(Exception ex, double simTime)
        {
            var why = Told.Of(ex);
            Failure = why;
            _lostReported = true;
            _runner.AddEvent(new RunnerEvent(simTime, Board.RefDes, RunnerEventKind.Warning, Board.RefDes + ": gerçek kartın bağlantısı koptu: " + why.Turkish)
                { Code = EventCodes.HilLost, English = Board.RefDes + ": the line to the real board broke: " + why.English });
        }

        private void Take(double simTime)
        {
            if (_frames.Count == 0) return;
            if (_lostReported)
            {
                _lostReported = false;
                _runner.AddEvent(new RunnerEvent(simTime, Board.RefDes, RunnerEventKind.Info, Board.RefDes + ": gerçek kart yeniden gönderiyor")
                    { Code = EventCodes.HilBack, English = Board.RefDes + ": the real board is sending again" });
            }

            foreach (var f in _frames) Apply(f, simTime);
            _frames.Clear();
        }

        private void Apply(HilFrame f, double simTime)
        {
            switch (f.Type)
            {
                case 'H':
                    if (f.Text != "?")
                    {
                        bool first = Firmware.Length == 0;
                        Firmware = f.Text.Trim();
                        if (first)
                            _runner.AddEvent(new RunnerEvent(simTime, Board.RefDes, RunnerEventKind.Info, Board.RefDes + ": gerçek kart bağlandı (" + Firmware + ")")
                                { Code = EventCodes.HilConnected, English = Board.RefDes + ": the real board is connected (" + Firmware + ")" });
                    }

                    return;
                case 'T':
                    if (int.TryParse(f.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seq) && _echoes.TryGetValue(seq, out double sent))
                    {
                        _echoes.Remove(seq);
                        double ms = (Now - sent) * 1000;
                        _roundTrips.Add(ms);
                        if (_roundTrips.Count > MaxRoundTrips) _roundTrips.RemoveAt(0);
                        if (ms > SlowMs)
                            _runner.AddEvent(new RunnerEvent(simTime, Board.RefDes, RunnerEventKind.Warning, string.Format(CultureInfo.InvariantCulture, "{0}: gerçek kartın gidiş-dönüş süresi {1:0.#} ms", Board.RefDes, ms), ms)
                                { Code = EventCodes.HilSlow, English = string.Format(CultureInfo.InvariantCulture, "{0}: the real board's round trip took {1:0.#} ms", Board.RefDes, ms) });
                    }

                    return;
            }

            if (f.Type is not ('D' or 'P' or 'S')) return;   // an input's line come back (a board that echoes) does not make the pin an output
            string? name = PinName(f.Pin);
            if (name == null) return;
            _outputs.Add(f.Pin);
            switch (f.Type)
            {
                case 'D':
                    _runner.WritePin(Board.RefDes, name, f.Value != 0 ? "high" : "low");
                    break;
                case 'P':
                    long v = Math.Max(0, Math.Min(255, f.Value));
                    if (v == 0) _runner.WritePin(Board.RefDes, name, "low");
                    else if (v == 255) _runner.WritePin(Board.RefDes, name, "high");
                    else _runner.WritePin(Board.RefDes, name, "pwm", v / 255.0, PwmFrequency(f.Pin));
                    break;
                case 'S':
                    double us = Math.Max(0, Math.Min(20000, f.Value));
                    if (us == 0) _runner.WritePin(Board.RefDes, name, "low");
                    else _runner.WritePin(Board.RefDes, name, "pwm", us * 1e-6 * 50, 50);
                    break;
            }
        }

        private void SendInputs(bool all)
        {
            foreach (var p in _inputs)
            {
                if (_outputs.Contains(p.Number)) continue;
                long value = p.Analog ? (long)Math.Round(Math.Max(0, p.Device.Voltage) * 1000) : p.Device.DigitalValue ? 1 : 0;
                bool changed = !_sent.TryGetValue(p.Number, out long last) || (p.Analog ? Math.Abs(value - last) >= 5 : value != last);
                if (!all && !changed) continue;
                _sent[p.Number] = value;
                Send(HilProtocol.Line(p.Analog ? 'A' : 'I', p.Number, value));
            }
        }

        private void Send(string line)
        {
            _out.Append(line);
            FramesOut++;
        }

        private void Flush()
        {
            if (_out.Length == 0) return;
            _line.Write(Encoding.ASCII.GetBytes(_out.ToString()));
            _out.Clear();
        }

        public JsonObject Status()
        {
            var rt = _roundTrips.OrderBy(x => x).ToList();
            return new JsonObject
            {
                ["board"] = Board.RefDes,
                ["transport"] = Transport,
                ["firmware"] = Firmware,
                ["alive"] = Alive,
                ["error"] = Failure?.English,
                ["frames_in"] = FramesIn,
                ["frames_out"] = FramesOut,
                ["crc_errors"] = CrcErrors,
                ["garbage"] = Garbage,
                ["lost"] = Lost,
                ["round_trip_ms"] = rt.Count == 0 ? null : new JsonObject
                {
                    ["mean"] = Math.Round(rt.Average(), 3),
                    ["p95"] = Math.Round(rt[Math.Min(rt.Count - 1, (int)Math.Ceiling(0.95 * rt.Count) - 1)], 3),
                    ["max"] = Math.Round(rt[rt.Count - 1], 3),
                    ["samples"] = rt.Count
                },
                ["last_frame_age_ms"] = double.IsNaN(_lastFrameWall) ? null : (JsonNode)Math.Round((Now - _lastFrameWall) * 1000, 1),
                ["outputs"] = new JsonArray(_outputs.OrderBy(x => x).Select(x => (JsonNode)(PinName(x) ?? x.ToString(CultureInfo.InvariantCulture))).ToArray())
            };
        }

        public void Dispose() => _line.Dispose();

        // ================================================================ pin numbers

        private static bool IsAvr(BoardInfo b) => string.Equals(b.Mcu, "atmega328p", StringComparison.OrdinalIgnoreCase);

        private string? PinName(int number)
        {
            var hit = _inputs.FirstOrDefault(p => p.Number == number);
            return hit.Device != null ? hit.Name : null;
        }

        private double PwmFrequency(int pin) => IsAvr(Board) ? (pin == 5 || pin == 6 ? 980 : 490) : 1000;

        private static string Short(BoardInfo b, string id) => id.StartsWith(b.RefDes + ".", StringComparison.OrdinalIgnoreCase) ? id.Substring(b.RefDes.Length + 1) : id;

        /// <summary>The number a sketch uses for a pin: D5 → 5, A0 → 14 on an Uno, IO21 / GPIO21 / GP21 → 21.</summary>
        public static int PinNumber(BoardInfo b, string name)
        {
            string n = name.ToUpperInvariant();
            foreach (var (prefix, offset) in new[] { ("GPIO", 0), ("IO", 0), ("GP", 0), ("D", 0), ("A", IsAvr(b) ? 14 : -1) })
            {
                if (!n.StartsWith(prefix, StringComparison.Ordinal) || n.Length == prefix.Length) continue;
                if (!int.TryParse(n.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int k)) return -1;
                return offset < 0 ? -1 : k + offset;
            }

            return -1;
        }

        private static bool IsAnalog(BoardInfo b, string name) => IsAvr(b)
            ? name.StartsWith("A", StringComparison.OrdinalIgnoreCase)
            : true;
    }
}
