using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>
    /// Couples an emulated ATmega328P to the analog circuit in lockstep. Before each
    /// slice the logic levels and ADC voltages the circuit presents are handed to
    /// the CPU and its supply voltage is updated (brown-out holds it in reset);
    /// the CPU runs for the slice; its pin state (LOW, HIGH, pull-up, timer PWM)
    /// then drives the board's pin devices for the next circuit solve.
    /// One clock: the CPU runs to the cycle that belongs to the slice's end time (an
    /// instruction that overran the last slice is taken off this one, so the program's
    /// time never drifts from the circuit's), and when the <see cref="Debugger"/> stops
    /// it, <see cref="Advance"/> says how far it got so the circuit stops there too.
    /// </summary>
    public sealed class FirmwareCoSimulation
    {
        public const double BrownOutVoltage = 2.7;

        private readonly DigitalPin?[] _pins = new DigitalPin?[Atmega328P.PinCount];
        private readonly double[] _appliedDuty = new double[Atmega328P.PinCount];
        private readonly Func<double> _supply;

        public FirmwareCoSimulation(Atmega328P mcu, CompiledCircuit circuit, string boardRefDes, Func<double> supplyVoltage)
        {
            Mcu = mcu;
            BoardRefDes = boardRefDes;
            _supply = supplyVoltage;
            for (int i = 0; i < _pins.Length; i++)
            {
                _appliedDuty[i] = double.NaN;
                string name = i < 14 ? "D" + i.ToString(CultureInfo.InvariantCulture) : "A" + (i - 14).ToString(CultureInfo.InvariantCulture);
                _pins[i] = circuit.Device<DigitalPin>(boardRefDes + "." + name);
            }
        }

        public Atmega328P Mcu { get; }
        public string BoardRefDes { get; }

        private double _epochTime = double.NaN;
        private double _clockCheck = double.NegativeInfinity;

        /// <summary>[isi-etken] Its board's temperature (°C), when it sits in a world: its clock source's frequency follows it.</summary>
        public Func<double>? BoardTemperature { get; set; }

        /// <summary>[isi-etken] What clocks it: an Uno's ceramic resonator unless set.</summary>
        public ClockSource ClockSource { get; set; } = ClockSource.CeramicResonator;

        /// <summary>[isi-etken] A board's clock source by its part: a Nano's quartz crystal, an Uno's (and the rest's) ceramic resonator.</summary>
        public static ClockSource ClockSourceOf(string? partId) =>
            (partId ?? string.Empty).IndexOf("nano", StringComparison.OrdinalIgnoreCase) >= 0 ? ClockSource.AtCutCrystal : ClockSource.CeramicResonator;
        private ulong _epochCycles;

        /// <summary>[debug] Breakpoints and stepping (<see cref="AttachDebugger"/>); null until a debugger is attached.</summary>
        public Debug.McuDebugger? Debugger { get; private set; }

        /// <summary>[debug] Watches the program with its debug information (null: breakpoints cannot be placed by line).</summary>
        public Debug.McuDebugger AttachDebugger(Debug.FirmwareDebugInfo? info) => Debugger ??= new Debug.McuDebugger(Mcu, info);

        /// <summary>[debug] Stopped by the debugger: <see cref="Advance"/> runs nothing until it is resumed.</summary>
        public bool Halted => Mcu.Halted;

        /// <summary>Simulated time the program has reached (its cycles on the circuit's clock).</summary>
        public double ProgramTime => double.IsNaN(_epochTime) ? 0 : _epochTime + ((long)Mcu.Cycles - (long)_epochCycles) / Mcu.ClockHz;

        /// <summary>The MCU's I²C bus (SDA = A4, SCL = A5); add device models to <see cref="I2cBus.Devices"/>.</summary>
        public I2cBus I2c => Mcu.I2c;

        /// <summary>[spi] The MCU's SPI bus (SCK = D13, MISO = D12, MOSI = D11, chip selects by Arduino pin number).</summary>
        public SpiBus Spi => Mcu.Spi;

        public bool InBrownOut { get; private set; }

        private readonly Dictionary<int, (Devices.Ws2812Decoder Decoder, List<Devices.Ws2812Load> Strips)> _ledPins =
            new Dictionary<int, (Devices.Ws2812Decoder, List<Devices.Ws2812Load>)>();

        /// <summary>[neopixel-avr] The strips on the board's pins, and what the boards' log should say about them.</summary>
        public IEnumerable<(int Pin, Devices.Ws2812Load Strip)> LedStrips => _ledPins.SelectMany(kv => kv.Value.Strips.Select(s => (kv.Key, s)));

        public event Action<string>? Log;

        /// <summary>[api-dil] <see cref="Log"/> in both languages.</summary>
        public event Action<Told>? Noted;

        /// <summary>
        /// [neopixel-avr] A WS2812B strip whose DIN an Arduino pin drives: the pin's edges, cycle for cycle, are read as the
        /// strip reads them (<see cref="Devices.Ws2812Decoder"/>) and each latched frame lights the strip, at the board's
        /// 5 V logic level.
        /// </summary>
        public void AttachLedStrip(int pin, Devices.Ws2812Load strip)
        {
            if (strip == null) throw new ArgumentNullException(nameof(strip));
            if (!_ledPins.TryGetValue(pin, out var entry))
            {
                entry = (new Devices.Ws2812Decoder(), new List<Devices.Ws2812Load>());
                var strips = entry.Strips;
                entry.Decoder.Frame += frame =>
                {
                    double high = Mcu.Vcc > 0.5 ? Mcu.Vcc : 5.0;
                    foreach (var s in strips)
                    {
                        s.Receive(frame, high);
                        if (s.TakeWarning() is not { } w) continue;
                        Log?.Invoke(w.Turkish);
                        Noted?.Invoke(w);
                    }
                };
                var decoder = entry.Decoder;
                Mcu.WatchPin(pin, (level, cycle) => decoder.Edge(level, cycle / Mcu.ClockHz));
                _ledPins[pin] = entry;
            }

            entry.Strips.Add(strip);
        }

        /// <summary>Text the firmware printed on Serial during the last slice.</summary>
        public event Action<string>? SerialOutput;

        /// <summary>
        /// Runs the firmware up to <paramref name="now"/> + <paramref name="dt"/> and returns how far the circuit should
        /// go: <paramref name="dt"/>, or less when the debugger stopped the CPU inside the slice (then exactly where it stopped).
        /// </summary>
        public double Advance(double dt, double now)
        {
            if (double.IsNaN(_epochTime))
            {
                _epochTime = now;
                _epochCycles = Mcu.Cycles;
            }

            if (Mcu.Halted) return 0;
            double vcc = _supply();
            bool brownOut = double.IsNaN(vcc) || vcc < BrownOutVoltage;
            if (brownOut && !InBrownOut)
            {
                Mcu.HoldReset = true;
            }
            else if (!brownOut && InBrownOut)
            {
                Mcu.Reset();
                Mcu.HoldReset = false;
            }

            InBrownOut = brownOut;
            if (!double.IsNaN(vcc)) Mcu.Vcc = vcc;

            FeedInputs(now);
            FeedUartRx(now);

            if (BoardTemperature != null && now - _clockCheck >= 0.05)
            {
                // [isi-etken] its clock at its board's temperature; the epoch moves to now so time runs on without a jump
                _clockCheck = now;
                double error = TemperatureEffects.ClockError(ClockSource, BoardTemperature());
                if (double.IsFinite(error) && error != Mcu.ClockError)
                {
                    if (!double.IsNaN(_epochTime))
                    {
                        _epochTime += ((long)Mcu.Cycles - (long)_epochCycles) / Mcu.ClockHz;
                        _epochCycles = Mcu.Cycles;
                    }

                    Mcu.ClockError = error;
                }
            }

            ulong startCycle = Mcu.Cycles;
            Mcu.PortLog.Clear();
            Mcu.RecordPortWrites = true;
            long target = (long)_epochCycles + (long)Math.Round((now + dt - _epochTime) * Mcu.ClockHz);
            if (target > (long)Mcu.Cycles) Mcu.RunCycles(target - (long)Mcu.Cycles);
            Mcu.RecordPortWrites = false;
            foreach (var (decoder, _) in _ledPins.Values) decoder.Poll(Mcu.Cycles / Mcu.ClockHz);   // [neopixel-avr] a frame latched by the quiet line

            for (int i = 0; i < _pins.Length; i++)
            {
                var pin = _pins[i];
                if (pin == null) continue;
                if (InBrownOut)
                {
                    StopPwm(pin, i);
                    pin.Mode = PinMode.Input;
                    continue;
                }

                var state = Mcu.GetPin(i);
                if (state.IsPwm && state.PwmDuty > 0.0 && state.PwmDuty < 1.0)
                {
                    if (double.IsNaN(_appliedDuty[i]) || Math.Abs(_appliedDuty[i] - state.PwmDuty) > 1e-9)
                    {
                        pin.Mode = PinMode.OutputLow;
                        pin.SetPwm(state.PwmFrequency, state.PwmDuty, now);
                        _appliedDuty[i] = state.PwmDuty;
                    }

                    continue;
                }

                StopPwm(pin, i);
                if (i == 1 && Mcu.UartTxEnabled)
                {
                    ScheduleUartTx(pin, startCycle, now, dt);   // [uart] the frames' bits on D1
                    continue;
                }

                if (!state.IsPwm && ScheduleEdges(pin, i, startCycle, now, state)) continue;
                if (state.IsPwm) pin.Mode = state.PwmDuty >= 1.0 ? PinMode.OutputHigh : PinMode.OutputLow;
                else if (state.Driving) pin.Mode = state.Level ? PinMode.OutputHigh : PinMode.OutputLow;
                else pin.Mode = state.Pullup ? PinMode.InputPullup : PinMode.Input;
            }

            string text = Mcu.ReadSerial();
            if (text.Length > 0) SerialOutput?.Invoke(text);
            return Mcu.Halted ? Math.Max(0, Math.Min(dt, ProgramTime - now)) : dt;
        }

        /// <summary>
        /// [edges] How late the core sees what the wires did: the circuit runs after the core's slice, so a level change is
        /// known a slice later; every change is replayed this much after it happened, at its own cycle, so the times between
        /// edges (a SoftwareSerial frame's bits, a pulse's width, two encoder channels) are the wire's to the cycle. The
        /// slices are at most this long (the firmware slice), so a replay never falls before the core's present.
        /// </summary>
        public const double InputLatency = 50e-6;

        /// <summary>
        /// [h13] This chip's input latency: the runner's firmware slice, which fast mode makes longer (a level change is
        /// still known one slice later, replayed at its own cycle). <see cref="InputLatency"/> unless the runner sets it.
        /// </summary>
        public double Latency { get; set; } = InputLatency;

        private bool[]? _inputTimed;
        private bool[]? _queuedLevel;

        /// <summary>
        /// [edges] The input pins' levels: every crossing the circuit recorded on a pin the chip does not drive, queued at
        /// its cycle plus <see cref="InputLatency"/>; a pin the chip drives reads its own level at once, as before. D0 is the
        /// USART's while its receiver is on (<see cref="FeedUartRx"/>). The ADC channels read the voltage at the slice.
        /// </summary>
        private void FeedInputs(double now)
        {
            _inputTimed ??= new bool[_pins.Length];
            _queuedLevel ??= new bool[_pins.Length];
            ulong Cycle(double t) => (ulong)Math.Max(0, (long)_epochCycles + (long)Math.Round((t - _epochTime) * Mcu.ClockHz));
            ulong latency = (ulong)Math.Round(Latency * Mcu.ClockHz);
            for (int i = 0; i < _pins.Length; i++)
            {
                var pin = _pins[i];
                if (pin == null) continue;
                if (i >= 14) Mcu.SetAnalogInput(i - 14, pin.Voltage);
                bool driven = Mcu.GetPin(i).Driving;
                if (i == 0 || driven || !_inputTimed[i])
                {
                    // D0 (the USART's when on), a pin the chip drives, or the first look: the level as it is now
                    if (i != 0 && !_inputTimed[i])
                    {
                        pin.RecordEdges = true;
                        pin.TakeEdges();
                        _inputTimed[i] = true;
                    }
                    else if (i != 0)
                    {
                        pin.TakeEdges();
                    }

                    Mcu.SetPinInput(i, pin.DigitalValue);
                    _queuedLevel[i] = pin.DigitalValue;
                    continue;
                }

                foreach (var (t, level) in pin.TakeEdges())
                {
                    if (level == _queuedLevel[i]) continue;
                    Mcu.QueuePinInput(i, level, Math.Max(Mcu.Cycles, Cycle(t) + latency));
                    _queuedLevel[i] = level;
                }

                if (pin.DigitalValue != _queuedLevel[i])
                {
                    // a change no edge was recorded for (the operating point): from now, a latency later
                    Mcu.QueuePinInput(i, pin.DigitalValue, Mcu.Cycles + latency);
                    _queuedLevel[i] = pin.DigitalValue;
                }
            }
        }

        /// <summary>
        /// [uart-rx] While the USART receiver is on, D0's level changes in the circuit, timed inside each step, go to it:
        /// whatever drives the wire (another board's TX, a module, a fault) is received as the chip would, frame errors and
        /// all. The line is known up to the circuit's time, one slice behind the core.
        /// </summary>
        private void FeedUartRx(double now)
        {
            if (_pins.Length == 0 || _pins[0] is not { } rx) return;
            bool on = Mcu.UartRxEnabled;
            if (!on)
            {
                if (rx.RecordEdges)
                {
                    rx.RecordEdges = false;
                    rx.TakeEdges();
                }

                return;
            }

            bool first = !rx.RecordEdges;
            rx.RecordEdges = true;
            ulong Cycle(double t) => (ulong)Math.Max(0, (long)_epochCycles + (long)Math.Round((t - _epochTime) * Mcu.ClockHz));
            var edges = rx.TakeEdges();
            var timed = new List<(ulong, bool)>(edges.Count);
            foreach (var (t, level) in edges) timed.Add((Cycle(t), level));
            Mcu.FeedUartRxLine(timed, Cycle(now), first ? rx.DigitalValue : (bool?)null);
        }

        /// <summary>
        /// Replays this slice's GPIO writes for one pin as timed mode changes. Returns
        /// false when the pin did not change inside the slice (nothing scheduled).
        /// </summary>
        private bool ScheduleEdges(DigitalPin pin, int index, ulong startCycle, double now, PinOutput final)
        {
            var log = Mcu.PortLog;
            if (log.Count == 0) return false;
            bool twiPin = Mcu.TwiEnabled && (index == 18 || index == 19);
            if (twiPin) return false;
            bool any = false;
            PinMode last = pin.Mode;
            foreach (var snap in log)
            {
                var (output, high) = snap.Pin(index);
                var mode = output ? (high ? PinMode.OutputHigh : PinMode.OutputLow) : (high ? PinMode.InputPullup : PinMode.Input);
                if (mode == last) continue;
                double t = Math.Max(now, _epochTime + ((long)snap.Cycle - (long)_epochCycles) / Mcu.ClockHz);
                pin.Schedule(t, mode);
                last = mode;
                any = true;
            }

            return any;
        }

        /// <summary>
        /// [uart] The TX pin through this slice: every bit edge of the frames the USART is sending, at its time, so the line
        /// carries the real waveform (a scope decodes it, another device's RX reads it). Frames finished before the slice go.
        /// </summary>
        private void ScheduleUartTx(DigitalPin pin, ulong startCycle, double now, double dt)
        {
            var frames = Mcu.TxFrames;
            double bit = Mcu.UartBitCycles;
            int frameBits = Mcu.UartFrameBits;   // start, data, parity, stop bits as UCSR0B/C set them
            frames.RemoveAll(f => f.Cycle + frameBits * bit < startCycle);
            PinMode last = pin.Mode is PinMode.OutputHigh or PinMode.OutputLow ? pin.Mode : PinMode.OutputHigh;
            if (pin.Mode != PinMode.OutputHigh && pin.Mode != PinMode.OutputLow) pin.Mode = PinMode.OutputHigh;   // the transmitter idles high
            foreach (var (cycle, value) in frames)
            {
                for (int k = 0; k < frameBits; k++)
                {
                    bool high = Mcu.UartTxBit(value, k);
                    var mode = high ? PinMode.OutputHigh : PinMode.OutputLow;
                    if (mode == last) continue;
                    double t = _epochTime + ((double)cycle + k * bit - _epochCycles) / Mcu.ClockHz;
                    if (t >= now + dt) break;   // the next slice's
                    if (t >= now) pin.Schedule(t, mode);
                    else pin.Mode = mode;   // already passed: the level it is at
                    last = mode;
                }
            }
        }

        private void StopPwm(DigitalPin pin, int index)
        {
            if (double.IsNaN(_appliedDuty[index])) return;
            pin.StopPwm();
            _appliedDuty[index] = double.NaN;
        }
    }
}
