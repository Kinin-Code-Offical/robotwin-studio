using System;
using System.Collections.Generic;
using System.Text;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>
    /// [cip-onde] The chip run ahead of the circuit (docs/gelistirici/tasarim/yan-yana-adim.md): <see cref="Mark"/> keeps what it is
    /// before a slice, <see cref="TakeBack"/> gives it back. While it is ahead it touches nothing outside itself: every place where it
    /// would asks <see cref="Outside"/> first, which waits for the circuit and says whether the inputs it was run with held.
    /// </summary>
    public sealed partial class Atmega328P
    {
        private Func<bool>? _ask;      // set while it is ahead
        private bool _wrong;           // it was run with inputs that did not hold: whatever it does now is taken back
        private long _runTo;           // the cycle the run ends at
        private ChipMark? _mark;

        /// <summary>The chip as it was before a slice run ahead: everything a slice can change that is not behind <see cref="Outside"/> (the EEPROM is).</summary>
        private sealed class ChipMark
        {
            public readonly byte[] D = new byte[DataSize];
            public readonly bool[] Inputs = new bool[24];
            public int Pc, InterruptInhibit, T0Count, T1Count, T2Count, T1Temp, TxBuffer, TxShift, EempeWindow, SpiEdge, SpiHalf;
            public bool Sleeping, C, Z, N, V, S, H, T, I, T0Up, T1Up, T2Up, SpiFromBus, SpiSck, SpiMosi, SpiFlagRead, TwiMaster, RxOverrun, RxLineLevel;
            public byte LastPinB, LastPinC, LastPinD, SpiOut, SpiIn, SpiReply, TwiShift, RxLast;
            public long T0Pre, T1Pre, T2Pre, RunTo, UnknownInstructions;
            public ulong Cycles, SpiStart, RxScan;
            public double TxCycles, RxCycles, AdcCycles, EepromBusy, WdtCounter, TwiCycles;
            public TwiAction TwiAction;
            public (byte Data, byte Flags)? RxShiftFrame;
            public bool RecordPortWrites;
            public readonly List<PortSnapshot> PortLog = new List<PortSnapshot>();
            public readonly List<(ulong Cycle, byte Value)> TxFrames = new List<(ulong, byte)>();
            public readonly List<(ulong Cycle, int Pin, bool High)> TimedInputs = new List<(ulong, int, bool)>();
            public readonly List<(ulong Cycle, bool Level)> RxEdges = new List<(ulong, bool)>();
            public readonly List<byte> RxQueue = new List<byte>();
            public readonly List<(byte Data, byte Flags)> RxFifo = new List<(byte, byte)>();
            public readonly StringBuilder TxOut = new StringBuilder();
        }

        private static void Keep<T>(List<T> into, IReadOnlyCollection<T> from)
        {
            if (into.Count > 0) into.Clear();
            if (from.Count > 0) into.AddRange(from);
        }

        private static void Give<T>(Queue<T> into, List<T> from)
        {
            if (into.Count > 0) into.Clear();
            for (int i = 0; i < from.Count; i++) into.Enqueue(from[i]);
        }

        /// <summary>Keeps the chip as it is, for <see cref="TakeBack"/>.</summary>
        internal void Mark()
        {
            var m = _mark ??= new ChipMark();
            Buffer.BlockCopy(_d, 0, m.D, 0, DataSize);
            Buffer.BlockCopy(_inputs, 0, m.Inputs, 0, _inputs.Length);
            m.Pc = _pc;
            m.Sleeping = _sleeping;
            m.InterruptInhibit = _interruptInhibit;
            m.C = _c;
            m.Z = _z;
            m.N = _n;
            m.V = _v;
            m.S = _s;
            m.H = _h;
            m.T = _t;
            m.I = _i;
            m.Cycles = Cycles;
            m.UnknownInstructions = UnknownInstructions;
            m.RunTo = _runTo;
            m.LastPinB = _lastPinB;
            m.LastPinC = _lastPinC;
            m.LastPinD = _lastPinD;
            m.T0Count = _t0Count;
            m.T1Count = _t1Count;
            m.T2Count = _t2Count;
            m.T0Up = _t0Up;
            m.T1Up = _t1Up;
            m.T2Up = _t2Up;
            m.T0Pre = _t0Pre;
            m.T1Pre = _t1Pre;
            m.T2Pre = _t2Pre;
            m.T1Temp = _t1Temp;
            m.TxBuffer = _txBuffer;
            m.TxShift = _txShift;
            m.TxCycles = _txCycles;
            m.RxCycles = _rxCycles;
            m.AdcCycles = _adcCycles;
            m.EempeWindow = _eempeWindow;
            m.EepromBusy = _eepromBusy;
            m.WdtCounter = _wdtCounter;
            m.SpiEdge = _spiEdge;
            m.SpiStart = _spiStart;
            m.SpiHalf = _spiHalf;
            m.SpiOut = _spiOut;
            m.SpiIn = _spiIn;
            m.SpiReply = _spiReply;
            m.SpiFromBus = _spiFromBus;
            m.SpiSck = _spiSck;
            m.SpiMosi = _spiMosi;
            m.SpiFlagRead = _spiFlagRead;
            m.TwiAction = _twiAction;
            m.TwiCycles = _twiCycles;
            m.TwiShift = _twiShift;
            m.TwiMaster = _twiMaster;
            m.RxShiftFrame = _rxShiftFrame;
            m.RxOverrun = _rxOverrun;
            m.RxLast = _rxLast;
            m.RxLineLevel = _rxLineLevel;
            m.RxScan = _rxScan;
            m.RecordPortWrites = RecordPortWrites;
            Keep(m.PortLog, PortLog);
            Keep(m.TxFrames, TxFrames);
            Keep(m.TimedInputs, _timedInputs);
            Keep(m.RxEdges, _rxEdges);
            Keep(m.RxQueue, _rxQueue);
            Keep(m.RxFifo, _rxFifo);
            m.TxOut.Clear();
            if (_txOut.Length > 0) m.TxOut.Append(_txOut);
        }

        /// <summary>The chip as it was at <see cref="Mark"/>.</summary>
        internal void TakeBack()
        {
            var m = _mark!;
            Buffer.BlockCopy(m.D, 0, _d, 0, DataSize);
            Buffer.BlockCopy(m.Inputs, 0, _inputs, 0, _inputs.Length);
            _pc = m.Pc;
            _sleeping = m.Sleeping;
            _interruptInhibit = m.InterruptInhibit;
            _c = m.C;
            _z = m.Z;
            _n = m.N;
            _v = m.V;
            _s = m.S;
            _h = m.H;
            _t = m.T;
            _i = m.I;
            Cycles = _reached = m.Cycles;
            _stop = 0;
            _enabledAt = 0;
            UnknownInstructions = m.UnknownInstructions;
            _runTo = m.RunTo;
            _lastPinB = m.LastPinB;
            _lastPinC = m.LastPinC;
            _lastPinD = m.LastPinD;
            _t0Count = m.T0Count;
            _t1Count = m.T1Count;
            _t2Count = m.T2Count;
            _t0Up = m.T0Up;
            _t1Up = m.T1Up;
            _t2Up = m.T2Up;
            _t0Pre = m.T0Pre;
            _t1Pre = m.T1Pre;
            _t2Pre = m.T2Pre;
            _t1Temp = m.T1Temp;
            _txBuffer = m.TxBuffer;
            _txShift = m.TxShift;
            _txCycles = m.TxCycles;
            _rxCycles = m.RxCycles;
            _adcCycles = m.AdcCycles;
            _eempeWindow = m.EempeWindow;
            _eepromBusy = m.EepromBusy;
            _wdtCounter = m.WdtCounter;
            _spiEdge = m.SpiEdge;
            _spiStart = m.SpiStart;
            _spiHalf = m.SpiHalf;
            _spiOut = m.SpiOut;
            _spiIn = m.SpiIn;
            _spiReply = m.SpiReply;
            _spiFromBus = m.SpiFromBus;
            _spiSck = m.SpiSck;
            _spiMosi = m.SpiMosi;
            _spiFlagRead = m.SpiFlagRead;
            _twiAction = m.TwiAction;
            _twiCycles = m.TwiCycles;
            _twiShift = m.TwiShift;
            _twiMaster = m.TwiMaster;
            _rxShiftFrame = m.RxShiftFrame;
            _rxOverrun = m.RxOverrun;
            _rxLast = m.RxLast;
            _rxLineLevel = m.RxLineLevel;
            _rxScan = m.RxScan;
            RecordPortWrites = m.RecordPortWrites;
            Keep(PortLog, m.PortLog);
            Keep(TxFrames, m.TxFrames);
            Keep(_timedInputs, m.TimedInputs);
            Keep(_rxEdges, m.RxEdges);
            Give(_rxQueue, m.RxQueue);
            Give(_rxFifo, m.RxFifo);
            _txOut.Clear();
            if (m.TxOut.Length > 0) _txOut.Append(m.TxOut);
        }

        /// <summary>From here on the chip is ahead of what is around it: <paramref name="ask"/> waits for it and says whether the inputs held (null: no longer ahead).</summary>
        internal void GoesAhead(Func<bool>? ask)
        {
            _wrong = false;
            _ask = ask;
        }

        /// <summary>Ends a run that is to be taken back, from another thread: a hint, the run may as well go to its end.</summary>
        internal void CutShort()
        {
            System.Threading.Volatile.Write(ref _runTo, long.MinValue);
            System.Threading.Volatile.Write(ref _stop, 0);
        }

        /// <summary>
        /// Asked before anything the outside would notice or that comes from it. True: the chip is where the circuit is, or has
        /// waited for it and its inputs held. False: they did not; nothing may be touched, the slice is being taken back.
        /// </summary>
        private bool Outside() => _ask == null || AskOutside();

        private bool AskOutside()
        {
            if (_wrong) return false;
            if (_ask!())
            {
                _ask = null;   // it knows its inputs now: the rest of the slice is as any other
                return true;
            }

            _wrong = true;
            _runTo = long.MinValue;
            _stop = 0;
            return false;
        }

        /// <summary>Whether a port's pin is an output by its direction bit: what the wire is at then reaches nothing in the chip.</summary>
        internal bool OutputBit(int pin)
        {
            PinToPort(pin, out int ddr, out _, out int bit, out _);
            return (_d[ddr] & (1 << bit)) != 0;
        }
    }
}
