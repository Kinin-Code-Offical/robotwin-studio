using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>
    /// [cip-onde] The chip's next slice run on another core while the circuit solves this one, with its inputs taken as unchanged
    /// (docs/gelistirici/tasarim/yan-yana-adim.md). When the slice's turn comes the inputs are compared: held, it is ready; not held,
    /// the chip is put back and runs it as ever. The run is the same to the last bit either way: this is a way to be faster, not a mode.
    /// </summary>
    public sealed partial class FirmwareCoSimulation
    {
        private const int Waiting = 0, Held = 1, Changed = 2;

        /// <summary>What a slice run ahead was run with, and how it went.</summary>
        private sealed class ChipAhead
        {
            public Ahead Mode;
            public StepLane? Lane;
            public Action? Job;
            public ExecutionContext? Around;   // what the caller's thread carries (the world's own materials), for a module the slice may reach
            public Func<bool>? Ask;
            public bool Out;                 // a slice is ahead
            public int Verdict;              // Waiting, Held, Changed: the caller's word on the inputs
            public bool Told;                // what the inputs really are has been given to the chip
            public long Target;              // the cycle the slice ends at
            public ulong StartCycle, Known;
            public bool Uart;
            public readonly bool[] Output = new bool[Atmega328P.PinCount];    // driven by its direction bit: the wire reaches nothing in the chip
            public readonly bool[] Driving = new bool[Atmega328P.PinCount];
            public readonly bool[] Level = new bool[Atmega328P.PinCount];     // the level taken for it
            public readonly double[] Volts = new double[Atmega328P.PinCount];
            public double Vcc;
            public long Work, Asked;         // ticks: the slice's run, and what of them went into waiting for the word
            public long Since;               // when the last slice was given
            public long Mean;                // the slice's run, smoothed, ticks
            public long Between;             // from one slice given to the next one asked for, smoothed, ticks
            public long Credit = Stopwatch.Frequency / 5000;   // what it has gained lately less what it has cost, ticks
            public int Rest;                 // slices to go before it is tried again
        }

        private static readonly (ulong, bool)[] NoEdges = new (ulong, bool)[0];

        private ChipAhead? _ahead;

        [ThreadStatic]
        private static FirmwareCoSimulation? _aheadHere;   // whose chip this thread is running ahead

        /// <summary>When a slice is run ahead: as it pays (the measured gain), or for tests never or whenever it can be.</summary>
        internal enum Ahead
        {
            AsItPays,
            Never,
            Always
        }

        internal Ahead RunsAhead
        {
            get => _ahead?.Mode ?? Ahead.AsItPays;
            set => (_ahead ??= new ChipAhead()).Mode = value;
        }

        /// <summary>How many slices of the process were run ahead and kept, and how many were taken back (tests, measurements).</summary>
        internal static long KeptAhead, TakenBack;

        /// <summary>A slice shorter than this (s) is not worth handing over.</summary>
        private const double Worthwhile = 2.5e-6;

        /// <summary>The chip. Whoever looks at it from outside sees it where the circuit is: a slice it is ahead by is taken back first.</summary>
        public Atmega328P Mcu
        {
            get
            {
                if (_ahead is { Out: true }) DropAhead();
                return _mcu;
            }
        }

        /// <summary>
        /// Starts the slice of <paramref name="dt"/> after <paramref name="now"/> on another core, when it is likely to be worth it.
        /// The one before must have been given (<see cref="Advance"/>).
        /// </summary>
        internal void StartAhead(double dt, double now)
        {
            if (_mcu.DebugHook != null || _mcu.Trace != null || _mcu.Halted || _mcu.HoldReset || InBrownOut || double.IsNaN(_epochTime) || _inputTimed == null) return;
            var a = _ahead ??= new ChipAhead();
            if (a.Out || a.Mode == Ahead.Never) return;
            if (a.Mode == Ahead.AsItPays)
            {
                if (a.Rest > 0)
                {
                    if (--a.Rest > 0) return;
                    a.Credit = Stopwatch.Frequency / 20000;   // another try
                }

                if (Math.Min(a.Mean, a.Between) < Worthwhile * Stopwatch.Frequency || !StepLane.Free) return;
            }

            if (BoardTemperature != null && now - _clockCheck >= 0.05) return;   // its clock is looked at then
            bool uart = _pins[0] != null && _mcu.UartRxEnabled;
            if (_pins[0] is { } rx && rx.RecordEdges != uart) return;            // its receiver was just switched
            for (int i = 0; i < _pins.Length; i++)
            {
                var pin = _pins[i];
                if (pin == null) continue;
                if (i != 0 && !_inputTimed[i]) return;
                var state = _mcu.GetPin(i);
                a.Driving[i] = i != 0 && state.Driving;
                a.Output[i] = a.Driving[i] && _mcu.OutputBit(i);
                a.Level[i] = a.Driving[i] ? state.Level : i == 0 ? pin.DigitalValue : _queuedLevel![i];
            }

            a.Uart = uart;
            a.Target = CycleOf(now + dt);
            a.Known = (ulong)Math.Max(0, CycleOf(now));
            a.Verdict = Waiting;
            a.Told = false;
            a.Out = true;
            a.Around = ExecutionContext.Capture();
            a.Job ??= () =>
            {
                if (_ahead!.Around is { } around) ExecutionContext.Run(around, RunAheadOf, this);
                else RunAhead();
            };
            a.Lane = StepLane.Take(a.Job);
        }

        private long CycleOf(double t) => (long)_epochCycles + (long)Math.Round((t - _epochTime) * _mcu.ClockHz);

        private static readonly ContextCallback RunAheadOf = o => ((FirmwareCoSimulation)o!).RunAhead();

        // On the other core
        private void RunAhead()
        {
            var a = _ahead!;
            long from = Stopwatch.GetTimestamp();
            a.Asked = 0;
            _aheadHere = this;
            try
            {
                _mcu.Mark();
                _mcu.GoesAhead(a.Ask ??= WaitForInputs);
                for (int i = 0; i < _pins.Length; i++)
                    if (_pins[i] != null && a.Driving[i] && !a.Output[i]) _mcu.SetPinInput(i, a.Level[i]);
                if (a.Uart) _mcu.FeedUartRxLine(NoEdges, a.Known);
                a.StartCycle = RunTo(a.Target);
            }
            finally
            {
                _mcu.GoesAhead(null);
                _aheadHere = null;
                a.Work = Stopwatch.GetTimestamp() - from - a.Asked;
            }
        }

        // On the other core, inside the chip's run: it wants to touch what is outside it
        private bool WaitForInputs()
        {
            var a = _ahead!;
            long from = Stopwatch.GetTimestamp();
            int word;
            for (int turns = 1; (word = Volatile.Read(ref a.Verdict)) == Waiting; turns++)
            {
                Thread.SpinWait(20);
                if (turns % 64 == 0) Thread.Yield();
            }

            a.Asked += Stopwatch.GetTimestamp() - from;
            if (word != Held) return false;
            TellInputs(a);
            return true;
        }

        /// <summary>The inputs as they are, given to the chip that ran without them mattering.</summary>
        private void TellInputs(ChipAhead a)
        {
            a.Told = true;
            _mcu.Vcc = a.Vcc;
            for (int i = 0; i < _pins.Length; i++)
            {
                if (_pins[i] == null) continue;
                if (i >= 14) _mcu.SetAnalogInput(i - 14, a.Volts[i]);
                if (a.Output[i]) _mcu.SetPinInput(i, a.Level[i]);
            }
        }

        /// <summary>
        /// The slice's turn: true when it was run ahead and what it was run with held (its outputs are to be given), false when it is
        /// to be run now, the chip as the last slice left it.
        /// </summary>
        private bool TakeAhead(double dt, double now)
        {
            var a = _ahead;
            if (a == null) return false;
            long at = Stopwatch.GetTimestamp();
            if (a.Since != 0) a.Between += (at - a.Since - a.Between) / 16;
            if (!a.Out) return false;
            if (a.Lane!.Withdraw())
            {
                a.Out = false;   // nobody had begun it
                a.Lane = null;
                return false;
            }

            bool held = InputsHeld(a, dt, now);
            Volatile.Write(ref a.Verdict, held ? Held : Changed);
            if (!held) _mcu.CutShort();
            EndLane(a);
            if (!held) _mcu.TakeBack();
            else
            {
                if (!a.Told) TellInputs(a);
                for (int i = 0; i < _pins.Length; i++)
                {
                    if (i == 0 || !a.Driving[i] || _pins[i] is not { } pin) continue;
                    pin.TakeEdges();   // as FeedInputs leaves a pin the chip drives
                    _queuedLevel![i] = a.Level[i];
                }

                _startCycle = a.StartCycle;
            }

            if (held) Interlocked.Increment(ref KeptAhead);
            else Interlocked.Increment(ref TakenBack);
            long waited = Stopwatch.GetTimestamp() - at, most = Stopwatch.Frequency / 200;
            a.Mean += (a.Work - a.Mean) / 16;
            a.Credit = Math.Min(most, a.Credit + (held ? a.Work : 0) - waited);
            if (a.Credit < 0) a.Rest = 2000;   // it costs more than it gains now: a tenth of a second without it
            return held;
        }

        private void EndLane(ChipAhead a)
        {
            var lane = a.Lane!;
            a.Lane = null;
            a.Out = false;
            lane.Wait();
        }

        /// <summary>Whether the slice's inputs are what it was run with, by what FeedInputs, FeedUartRx and the supply give now. Notes what they are.</summary>
        private bool InputsHeld(ChipAhead a, double dt, double now)
        {
            double vcc = _supply();
            if (double.IsNaN(vcc) || vcc < BrownOutVoltage) return false;
            if (BoardTemperature != null && now - _clockCheck >= 0.05) return false;
            if (a.Target != CycleOf(now + dt) || a.Known != (ulong)Math.Max(0, CycleOf(now))) return false;
            a.Vcc = vcc;
            for (int i = 0; i < _pins.Length; i++)
            {
                var pin = _pins[i];
                if (pin == null) continue;
                a.Volts[i] = pin.Voltage;
                if (a.Output[i])
                {
                    a.Level[i] = pin.DigitalValue;
                    continue;
                }

                if (pin.DigitalValue != a.Level[i] || (!a.Driving[i] && (i != 0 || a.Uart) && pin.HasEdges)) return false;
            }

            return true;
        }

        /// <summary>Puts the chip back where the circuit is, when it is ahead of it.</summary>
        internal void DropAhead()
        {
            var a = _ahead;
            if (a == null || !a.Out || ReferenceEquals(_aheadHere, this)) return;
            if (a.Lane!.Withdraw())
            {
                a.Out = false;
                a.Lane = null;
                return;
            }

            Volatile.Write(ref a.Verdict, Changed);
            _mcu.CutShort();
            try
            {
                EndLane(a);
            }
            catch (Exception)
            {
                // what went wrong in a slice taken back goes wrong again when it is run
            }

            _mcu.TakeBack();
        }
    }
}
