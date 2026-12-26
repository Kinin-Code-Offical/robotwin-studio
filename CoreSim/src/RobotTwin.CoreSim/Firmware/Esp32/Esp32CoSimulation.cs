using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    public sealed class Esp32Options
    {
        /// <summary>Time from reset to setup() (ROM + 2nd stage bootloader + app start), seconds.</summary>
        public double BootDelay { get; set; } = 0.3;

        /// <summary>
        /// [esp32hw] The part of <see cref="BootDelay"/> the application itself takes (IDF's start-up and initArduino, from
        /// esp_timer's zero to setup()): millis() reads about this much in setup(), as on the chip, since esp_timer starts
        /// with the application, after the ROM and the bootloader. The Xtensa emulator runs this part itself.
        /// </summary>
        public double AppStartTime { get; set; } = 0.007;

        /// <summary>Wall-clock time a sketch task may run without any API call before it is reported hung.</summary>
        public int WatchdogMilliseconds { get; set; } = 2000;

        /// <summary>Seed of esp_random()/random() (the simulation is deterministic by default).</summary>
        public ulong RandomSeed { get; set; } = 0x5EED5EEDUL;

        /// <summary>Typical ESP32 ADC non-linearity (dead zone near 0 V, compression near full scale) instead of an ideal ADC.</summary>
        public bool RealisticAdc { get; set; }

        /// <summary>Multiplier for the per-call execution time charged to the sketch.</summary>
        public double CostScale { get; set; } = 1.0;

        /// <summary>Print the ROM boot banner ("rst:0x1 (POWERON_RESET)...") on every reset.</summary>
        public bool BootMessages { get; set; } = true;

        /// <summary>[rp2040] The board is a Raspberry Pi Pico: its pins are GP0–GP29 (none on the flash), and the sketch was built as an RP2040's.</summary>
        public bool Rp2040 { get; set; }

        /// <summary>[stm32] The board is an STM32: its pins are its variant's digital pins (see <see cref="Stm32Board"/>).</summary>
        public bool Stm32 { get; set; }

        /// <summary>[stm32] Which STM32 board (null: a Blue Pill): the model's GPIO index is its variant's digital pin number.</summary>
        public Design.Stm32Board? Stm32Board { get; set; }

        /// <summary>Copy core/ESP-IDF error and warning logs into the serial output (as on a real board).</summary>
        public bool EchoLogsToSerial { get; set; } = true;

        /// <summary>Chip current while running; NaN uses the board part's "idle" parameter.</summary>
        public double RunCurrent { get; set; } = double.NaN;

        /// <summary>
        /// [radio-current] What the radio adds to the chip's draw while it is on (A, averaged over its bursts): Wi-Fi's, and the
        /// Bluetooth controller's (BLE or Classic, which does not sleep by default): a DevKitC draws about 50 mA idle and about
        /// 100 mA with either on. Both on, they add up. The same in the hardware-compatible mode.
        /// </summary>
        public double WifiExtraCurrent { get; set; } = 0.05;

        /// <summary>[pico-w] The board has a radio (every ESP32, a Pico W); a plain Pico has none and its Wi-Fi never starts.</summary>
        public bool HasRadio { get; set; } = true;

        public double BtExtraCurrent { get; set; } = 0.05;
        public double ResetCurrent { get; set; } = 0.002;
        public double DeepSleepCurrent { get; set; } = 10e-6;

        /// <summary>Chip current in light sleep (the datasheet's 0.8 mA: CPUs and APB clock halted, RAM kept).</summary>
        public double LightSleepCurrent { get; set; } = 0.8e-3;

        /// <summary>Replay a single output edge or pulse inside a slice at its exact time (one-shot PWM) instead of at the slice boundary.</summary>
        public bool ExactOutputEdges { get; set; } = true;

        /// <summary>
        /// [isolation] Runs the sketch in a process of its own (its host is built with the ESP32 layer), so a sketch that
        /// crashes or ends its process only reboots its board. False: in the app's process, as before.
        /// </summary>
        public bool Isolate { get; set; } = true;

        /// <summary>[isolation] The sketch's process in an AppContainer as well: no network, none of the user's files.</summary>
        public bool Sandbox { get; set; } = true;

        /// <summary>
        /// [isolation] Whether this board's sketch may run with less than its sandbox when the sandbox cannot be had; null:
        /// the app's setting for the run (<see cref="Esp32CoSimulation.WeakerIsolationAllowed"/>).
        /// </summary>
        public bool? WeakerIsolation { get; set; }
    }

    public enum Esp32BoardState
    {
        /// <summary>No supply, brown-out or EN held low.</summary>
        Off,
        Running,
        DeepSleep
    }

    /// <summary>Snapshot of one GPIO as the sketch configured it.</summary>
    public readonly struct Esp32PinState
    {
        public Esp32PinState(int gpio, int mode, bool output, bool input, bool pwm, double frequency, double duty, bool dac, double dacVolts)
        {
            Gpio = gpio;
            Mode = mode;
            OutputLevel = output;
            InputLevel = input;
            PwmAttached = pwm;
            PwmFrequency = frequency;
            PwmDuty = duty;
            DacEnabled = dac;
            DacVoltage = dacVolts;
        }

        public int Gpio { get; }

        /// <summary>Arduino-ESP32 pinMode value (INPUT 0x01, OUTPUT 0x03, INPUT_PULLUP 0x05, ...); 0 = never configured.</summary>
        public int Mode { get; }

        public bool OutputLevel { get; }
        public bool InputLevel { get; }
        public bool PwmAttached { get; }
        public double PwmFrequency { get; }
        public double PwmDuty { get; }
        public bool DacEnabled { get; }
        public double DacVoltage { get; }
    }

    /// <summary>
    /// Runs a natively compiled ESP32 Arduino sketch (see <see cref="Esp32SketchCompiler"/>) in
    /// lockstep with the analog circuit, at HAL (Arduino API) level. Same usage as
    /// <see cref="FirmwareCoSimulation"/>: call <see cref="Advance"/> with the slice, then step
    /// the circuit by the same amount. Inputs are sampled at the slice start with ESP32
    /// thresholds (VIL 0.25·VDD, VIH 0.75·VDD, Schmitt), the sketch runs until its simulated
    /// time reaches the end of the slice, and its outputs (push-pull/open-drain levels,
    /// 45 kΩ pull-ups/downs, LEDC PWM, DAC) are applied to the board's pin devices.
    /// </summary>
    public sealed class Esp32CoSimulation : IEsp32Board
    {
        public const double BrownOutVoltage = 2.43;
        public const double BrownOutReleaseVoltage = 2.55;

        /// <summary>[sde-yazmac] The lowest supply the chip works on (its datasheet's VDD, 2.3 V): where it stops with its brown-out detector switched off.</summary>
        public const double LeastSupplyVoltage = 2.3;
        private bool _brownOutDetector = true;
        private const double OneShotPeriod = 1.0;

        private const int ModeInputBit = 0x01;
        private const int ModeOutputBit = 0x02;
        private const int ModePullup = 0x04;
        private const int ModePulldown = 0x08;
        private const int ModeOpenDrain = 0x10;

        private sealed class Gpio
        {
            public DigitalPin? Pin;
            public Esp32PadAux? Aux;
            public int Mode;
            public bool Out;
            public bool Pwm;
            public double PwmFrequency;
            public double PwmDuty;
            public double PwmStart;
            public bool Dac;
            public double DacVolts;
            public bool InLevel;
            public bool InKnown;
            public int Touch = 75;
            public int SleepPull;   // [uyku-uyandirma] the pull held in deep sleep: 1 up, -1 down
            public double AppliedFrequency = double.NaN;
            public double AppliedDuty = double.NaN;
            public bool OneShot;
            public bool AppliedOutLevel;
            public bool SliceStartOut;

            /// <summary>[uart-pins] The UART (0–2) whose TX or RX this pad is, −1 none.</summary>
            public int UartTx = -1, UartRx = -1;

            /// <summary>[pio] A PIO has the pad: its levels are scheduled on it at their own times.</summary>
            public bool Pio;
            public readonly List<(double Time, bool Level)> Transitions = new List<(double, bool)>();
        }

        private readonly CompiledCircuit _circuit;
        private readonly Func<double>? _supply;
        private readonly Esp32ChipLoad? _chip;
        private readonly Gpio[] _gpio;
        private readonly double _runCurrent;

        private readonly StringBuilder[] _serialText = { new StringBuilder(), new StringBuilder(), new StringBuilder() };

        /// <summary>
        /// [uart-pins] Each UART on its pads: what the sketch writes goes out on its TX pin bit by bit at its baud rate and
        /// frame, and the frames on its RX pin are decoded as a UART does (each bit at its middle) and reach the sketch.
        /// </summary>
        private readonly Industrial.UartLine?[] _uart = new Industrial.UartLine?[3];
        private readonly Decoder[] _decoders = { Encoding.UTF8.GetDecoder(), Encoding.UTF8.GetDecoder(), Encoding.UTF8.GetDecoder() };
        private readonly Queue<byte>[] _rx = { new Queue<byte>(), new Queue<byte>(), new Queue<byte>() };
        private readonly double[] _rxNext = new double[3];
        private readonly uint[] _baud = { 115200, 115200, 115200 };
        private readonly List<(int Gpio, bool Level, double Time)> _edges = new List<(int, bool, double)>();
        private readonly List<(string Text, Told? Note, bool Warning)> _logLines = new List<(string, Told?, bool)>();

        // Delegates handed to native code: kept in fields so the GC cannot collect them.
        private readonly Esp32Abi.LogFn _log;
        private readonly Esp32Abi.PinModeFn _pinMode;
        private readonly Esp32Abi.DigitalWriteFn _digitalWrite;
        private readonly Esp32Abi.DigitalReadFn _digitalRead;
        private readonly Esp32Abi.AnalogReadFn _analogRead;
        private readonly Esp32Abi.PwmWriteFn _pwmWrite;
        private readonly Esp32Abi.DacWriteFn _dacWrite;
        private readonly Esp32Abi.TouchReadFn _touchRead;
        private readonly Esp32Abi.SerialBeginFn _serialBegin;
        private readonly Esp32Abi.SerialWriteFn _serialWrite;
        private readonly Esp32Abi.I2cStartFn _i2cStart;
        private readonly Esp32Abi.I2cWriteFn _i2cWrite;
        private readonly Esp32Abi.I2cReadFn _i2cRead;
        private readonly Esp32Abi.I2cStopFn _i2cStop;
        private readonly Esp32Abi.SystemEventFn _systemEvent;
        private readonly Esp32Abi.RadioRequestFn _radioRequest;
        private readonly byte[] _radioIn = new byte[8192];
        private readonly byte[] _radioOut = new byte[8192];
        private Esp32Abi.HostApi _api;

        private IEsp32SketchModule? _module;
        private readonly Esp32Callbacks _callbacks;
        private bool _isolationNoted;

        /// <summary>[isolation] Where the sketch ran at its last boot: in its own sandboxed process, in its own process, or in the app's.</summary>
        public Esp32Isolation Isolation { get; private set; }

        /// <summary>[bos-dilim] How many slices the sketch now running was not asked for: all its tasks were waiting and nothing had come in.</summary>
        public long SlicesSkipped => (_module as Esp32SketchProcess)?.Skips ?? 0;

        /// <summary>[cizim-sirasi] The priority class of the sketch's own process, as Windows numbers it (0: none).</summary>
        internal uint SketchPriorityClass => (_module as Esp32SketchProcess)?.PriorityClass ?? 0;
        private double _vdd = 3.3;
        private bool _enHigh = true;
        private bool _resetRequested;
        private bool _pendingRestart;
        private int _pendingRestartReason = 3;
        private bool _pendingSleep;
        private long _pendingSleepUs = -1;
        private Esp32SleepWake _sleepWake = new Esp32SleepWake();   // [uyku-uyandirma] what the sketch set for its next sleep
        private ulong _wokenByPads;
        private int _wokenByTouch;
        private double _wakeAt = double.NaN;
        private bool _wifiOn, _btOn;   // [radio-current]
        private bool _everRan;
        private double _minVddWhileOff = double.PositiveInfinity;
        private double _lastEnd;
        private bool _disposed;

        public Esp32CoSimulation(string dllPath, CompiledCircuit circuit, string boardRefDes, Func<double>? supplyVoltage = null,
            Esp32Options? options = null)
        {
            DllPath = dllPath ?? throw new ArgumentNullException(nameof(dllPath));
            _circuit = circuit ?? throw new ArgumentNullException(nameof(circuit));
            BoardRefDes = boardRefDes ?? throw new ArgumentNullException(nameof(boardRefDes));
            _supply = supplyVoltage;
            Options = options ?? new Esp32Options();

            _chip = circuit.Device<Esp32ChipLoad>(boardRefDes + ".CHIP");
            _runCurrent = !double.IsNaN(Options.RunCurrent) ? Options.RunCurrent : _chip?.Current ?? 0.08;
            var stm32 = Options.Stm32 ? Options.Stm32Board ?? Design.Stm32Parts.BluePill : null;
            _gpio = new Gpio[Math.Max(Esp32Gpio.Count, stm32?.Digital.Count ?? 0)];   // [stm32] a Nucleo-64's 52 digital pins
            for (int g = 0; g < _gpio.Length; g++)
            {
                var s = new Gpio();
                // [pico-w] index 30 is a Pico W's CYW43439 GPIO0 (pin 64 in the sketch), where its LED is
                string? name = stm32 != null ? stm32.PinName(g)   // [stm32] the variant's digital pin: PB9, … PC13
                    : Options.Rp2040 ? (g < 30 ? "GP" + g.ToString(System.Globalization.CultureInfo.InvariantCulture) : g == Design.Rp2040Parts.WlGpio0 ? "WL_GPIO0" : null) : Esp32Gpio.PinName(g);
                if (name != null && (Options.Rp2040 || Options.Stm32 || !Esp32Gpio.IsFlashPin(g)))
                {
                    s.Pin = circuit.Device<DigitalPin>(boardRefDes + "." + name);
                    s.Aux = circuit.Device<Esp32PadAux>(boardRefDes + "." + name + ".AUX");
                    if (s.Pin != null) s.Pin.RecordEdges = true;   // [edges] every crossing between the board's looks
                }

                _gpio[g] = s;
            }

            _log = OnLog;
            _pinMode = OnPinMode;
            _digitalWrite = OnDigitalWrite;
            _digitalRead = OnDigitalRead;
            _analogRead = OnAnalogRead;
            _pwmWrite = OnPwmWrite;
            _dacWrite = OnDacWrite;
            _touchRead = OnTouchRead;
            _serialBegin = OnSerialBegin;
            _serialWrite = OnSerialWrite;
            _i2cStart = OnI2cStart;
            _i2cWrite = OnI2cWrite;
            _i2cRead = OnI2cRead;
            _i2cStop = OnI2cStop;
            _systemEvent = OnSystemEvent;
            Spi.Warning += m => Note(m.Under("SPI: ", "SPI: "), true);
            _radioRequest = OnRadioRequest;
            _callbacks = new Esp32Callbacks
            {
                Log = _log, PinMode = _pinMode, DigitalWrite = _digitalWrite, DigitalRead = _digitalRead, AnalogRead = _analogRead,
                PwmWrite = _pwmWrite, DacWrite = _dacWrite, TouchRead = _touchRead, SerialBegin = _serialBegin, SerialWrite = _serialWrite,
                I2cStart = _i2cStart, I2cWrite = _i2cWrite, I2cRead = _i2cRead, I2cStop = _i2cStop, SystemEvent = _systemEvent,
                RadioRequest = _radioRequest
            };
            _api = new Esp32Abi.HostApi
            {
                AbiVersion = Esp32Abi.Version,
                StructSize = (uint)Marshal.SizeOf<Esp32Abi.HostApi>(),
                User = IntPtr.Zero,
                Log = Marshal.GetFunctionPointerForDelegate(_log),
                PinMode = Marshal.GetFunctionPointerForDelegate(_pinMode),
                DigitalWrite = Marshal.GetFunctionPointerForDelegate(_digitalWrite),
                DigitalRead = Marshal.GetFunctionPointerForDelegate(_digitalRead),
                AnalogRead = Marshal.GetFunctionPointerForDelegate(_analogRead),
                PwmWrite = Marshal.GetFunctionPointerForDelegate(_pwmWrite),
                DacWrite = Marshal.GetFunctionPointerForDelegate(_dacWrite),
                TouchRead = Marshal.GetFunctionPointerForDelegate(_touchRead),
                SerialBegin = Marshal.GetFunctionPointerForDelegate(_serialBegin),
                SerialWrite = Marshal.GetFunctionPointerForDelegate(_serialWrite),
                I2cStart = Marshal.GetFunctionPointerForDelegate(_i2cStart),
                I2cWrite = Marshal.GetFunctionPointerForDelegate(_i2cWrite),
                I2cRead = Marshal.GetFunctionPointerForDelegate(_i2cRead),
                I2cStop = Marshal.GetFunctionPointerForDelegate(_i2cStop),
                SystemEvent = Marshal.GetFunctionPointerForDelegate(_systemEvent),
                RadioRequest = Marshal.GetFunctionPointerForDelegate(_radioRequest)
            };
        }

        /// <summary>Version of the host ABI (rw_host_api.h RW_ABI_VERSION) sketch DLLs must be built for.</summary>
        public static int AbiVersion => Esp32Abi.Version;

        /// <summary>
        /// Wi-Fi / BLE / game-controller medium (null: the HAL uses its stand-alone stub: Wi-Fi
        /// "connects" after ~1 s, BLE and Bluepad32 see nothing).
        /// </summary>
        public IEsp32Radio? Radio { get; set; }

        public string DllPath { get; }
        public string BoardRefDes { get; }
        public Esp32Options Options { get; }
        public Esp32BoardState State { get; private set; } = Esp32BoardState.Off;
        public bool InBrownOut { get; private set; }

        /// <summary>Number of times the sketch was (re)started: power-on, EN, brown-out, watchdog, panic, restart, deep-sleep wake.</summary>
        public int BootCount { get; private set; }

        /// <summary>esp_reset_reason() of the current run (1 power-on, 3 software, 4 panic, 6 task watchdog, 8 deep sleep, 9 brown-out).</summary>
        public int ResetReason { get; private set; }

        /// <summary>Watchdog / panic report of the last crash, or null.</summary>
        public string? LastCrashMessage { get; private set; }

        // ------------------------------------------------------------------ [d8-7] breakpoints

        private int[] _breaks = Array.Empty<int>();

        /// <summary>A breakpoint's code: the sketch's file (0 the main .ino, then its other tabs by name) and line (1-based).</summary>
        public static int BreakCode(int file, int line) => file * 100000 + line;

        public bool BreakHalted { get; private set; }

        public double BreakTime { get; private set; } = double.NaN;

        /// <summary>Where the sketch stands while <see cref="BreakHalted"/>: its file index and line.</summary>
        public (int File, int Line) BreakPlace { get; private set; }

        /// <summary>False when the loaded build has no line hooks (built before them); null while no sketch is loaded.</summary>
        public bool? BreaksSupported { get; private set; }

        /// <summary>The breakpoints, as <see cref="BreakCode"/>s; kept over reboots.</summary>
        public void SetBreakpoints(IEnumerable<int> codes)
        {
            _breaks = codes.Distinct().OrderBy(c => c).ToArray();
            if (_module != null) BreaksSupported = _module.Break(Esp32BreakOp.Set, _breaks, out _);
        }

        public IReadOnlyList<int> Breakpoints => _breaks;

        /// <summary>The stopped sketch goes on (from the very instant it stopped at).</summary>
        public void Continue()
        {
            if (!BreakHalted) return;
            BreakHalted = false;
            BreakTime = double.NaN;
            _module?.Break(Esp32BreakOp.Resume, null, out _);
        }

        /// <summary>Goes on and stops at the next line any task of the sketch reaches; false when the build cannot.</summary>
        public bool StepLine()
        {
            if (_module == null || !_module.Break(Esp32BreakOp.Next, null, out _)) return false;
            Continue();
            return true;
        }

        /// <summary>Set when the sketch reported a hung task (watchdog); cleared on the next boot.</summary>
        public int WatchdogResets { get; private set; }

        /// <summary>
        /// [mem-budget] The heap an ESP32 running the Arduino core has free when setup() begins (bytes): the fast mode runs
        /// on the PC's memory, so this is what the sketch is measured against.
        /// </summary>
        public const long HeapBudget = 296_000;

        /// <summary>[mem-budget] The most the sketch has held (heap + its tasks' stacks, bytes) since it started; −1 when unknown.</summary>
        public long PeakMemory { get; private set; } = -1;

        /// <summary>[mem-budget] 0 no warning yet, 1 warned that memory runs low (85 %), 2 that a real board would have run out.</summary>
        public int MemoryWarning { get; private set; }

        private double _memoryChecked = double.NegativeInfinity;

        /// <summary>
        /// [mem-budget] A real ESP32 has ~296 KB of heap for the sketch, the PC gigabytes: what the sketch holds (its
        /// allocations and its tasks' stacks, which the chip takes from the heap) is checked a few times a second, and the
        /// log says once when it nears the chip's heap and once when the chip would have run out of it.
        /// </summary>
        private void CheckMemory(double now)
        {
            if (now - _memoryChecked < 0.2 || _module == null) return;
            _memoryChecked = now;
            if (_module.Memory() is not var (heap, stacks)) return;
            long used = heap + stacks;
            if (used > PeakMemory) PeakMemory = used;
            if (Options.Rp2040 || Options.Stm32) return;   // the budget is an ESP32's
            if (used > HeapBudget && MemoryWarning < 2)
            {
                MemoryWarning = 2;
                Note(($"bellek: çizim {used / 1024} KB tutuyor (yığın {heap / 1024} KB, görev yığınları {stacks / 1024} KB); gerçek bir ESP32'de yaklaşık {HeapBudget / 1024} KB boş yığın var, orada bellek biterdi (malloc NULL döner, new çöker)",
                    $"memory: the sketch holds {used / 1024} KB (heap {heap / 1024} KB, task stacks {stacks / 1024} KB); a real ESP32 has about {HeapBudget / 1024} KB of free heap, so it would run out there (malloc returns NULL, new crashes)"), true);
            }
            else if (used > HeapBudget * 85 / 100 && MemoryWarning < 1)
            {
                MemoryWarning = 1;
                Note(($"bellek: çizim {used / 1024} KB tutuyor; bu, gerçek bir ESP32'deki boş yığının (~{HeapBudget / 1024} KB) yüzde {used * 100 / HeapBudget} kadarı, kart üzerinde az yer kaldı",
                    $"memory: the sketch holds {used / 1024} KB, {used * 100 / HeapBudget} % of a real ESP32's free heap (~{HeapBudget / 1024} KB); little room is left on the board"), true);
            }
        }

        public bool WifiOn => _wifiOn;

        /// <summary>I²C bus driven by Wire (SDA 21 / SCL 22 by default).</summary>
        public I2cBus I2c { get; } = new I2cBus();

        /// <summary>I²C bus driven by Wire1.</summary>
        public I2cBus I2c1 { get; } = new I2cBus();

        /// <summary>Text printed on UART0 (Serial, printf, core logs, boot/crash messages) during the last slice.</summary>
        public event Action<string>? SerialOutput;

        /// <summary>Text per UART (0 = Serial, 1 = Serial1, 2 = Serial2) during the last slice.</summary>
        public event Action<int, string>? SerialPortOutput;

        /// <summary>Simulator notes: core logs, resets, watchdog and crash reports.</summary>
        public event Action<string>? Log;

        public event Action<Told, bool>? Noted;

        public double SimulatedTime => _module != null && State == Esp32BoardState.Running ? _module.Now() * 1e-9 : _lastEnd;

        public Esp32PinState GetPin(int gpio)
        {
            if (gpio < 0 || gpio >= _gpio.Length) throw new ArgumentOutOfRangeException(nameof(gpio));
            var s = _gpio[gpio];
            return new Esp32PinState(gpio, s.Mode, s.Out, s.InLevel, s.Pwm, s.PwmFrequency, s.PwmDuty, s.Dac, s.DacVolts);
        }

        /// <summary>[neopixel] The WS2812B strips wired to the board's GPIOs.</summary>
        public System.Collections.Generic.List<(int Gpio, Devices.Ws2812Load Strip)> LedStrips { get; } = new System.Collections.Generic.List<(int, Devices.Ws2812Load)>();

        public void AttachLedStrip(int gpio, Devices.Ws2812Load strip) => LedStrips.Add((gpio, strip ?? throw new ArgumentNullException(nameof(strip))));

        /// <summary>Value returned by touchRead() for a touch pad (untouched ≈ 70-80, touched &lt; 20).</summary>
        public void SetTouchValue(int gpio, int value)
        {
            if (gpio < 0 || gpio >= _gpio.Length) throw new ArgumentOutOfRangeException(nameof(gpio));
            _gpio[gpio].Touch = value;
        }

        /// <summary>Queues text for a UART's RX line; it arrives at the configured baud rate.</summary>
        public void SendSerial(string text, int port = 0)
        {
            if (string.IsNullOrEmpty(text) || port < 0 || port > 2) return;
            foreach (byte b in Encoding.UTF8.GetBytes(text)) _rx[port].Enqueue(b);
        }

        /// <summary>Presses the EN (reset) button: the sketch restarts at the next <see cref="Advance"/>.</summary>
        public void Reset() => _resetRequested = true;

        /// <summary>
        /// Optional: wire to <see cref="Analog.AnalogSimulator.SubstepAccepted"/> to time-stamp input
        /// edges at the solver's resolution (exact pulseIn() widths, all edges of short pulses).
        /// </summary>
        public void OnSubstep(double time)
        {
            if (State == Esp32BoardState.Running) SampleInputs(time);
        }

        /// <summary>Runs the sketch for <paramref name="dt"/> seconds; the caller then steps the circuit by the same amount.</summary>
        public void Advance(double dt, double now)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(Esp32CoSimulation));
            if (BreakHalted) return;   // [d8-7] the chip stands still at a breakpoint
            double end = now + dt;
            EndOneShots();
            foreach (var d in _pioStrips.Values) d.Poll(now);   // [pio] a frame latched by the low that followed it

            bool burnt = _chip is { IsFailed: true };   // [cip-besleme]
            double vdd = burnt ? 0 : _supply != null ? _supply() : _chip != null ? _chip.SupplyVoltage : 3.3;
            if (double.IsNaN(vdd)) vdd = 0.0;
            double en = _chip != null && !double.IsNaN(_chip.EnableVoltage) ? _chip.EnableVoltage : vdd;
            _vdd = vdd > 0.5 ? vdd : 3.3;
            bool powerOk = InBrownOut ? vdd >= BrownOutReleaseVoltage : vdd >= (_brownOutDetector ? BrownOutVoltage : LeastSupplyVoltage);
            if (State == Esp32BoardState.Off && !InBrownOut && !_everRan) powerOk = vdd >= BrownOutReleaseVoltage;
            _enHigh = _enHigh ? en > 0.25 * vdd : en > 0.75 * vdd;

            if (State == Esp32BoardState.Off) _minVddWhileOff = Math.Min(_minVddWhileOff, vdd);
            if (!powerOk || !_enHigh)
            {
                if (State != Esp32BoardState.Off)
                {
                    if (!powerOk && State == Esp32BoardState.Running && vdd > 1.8 && _brownOutDetector)
                    {
                        Emit(0, "\r\nBrownout detector was triggered\r\n\r\n");
                    }

                    if (powerOk) Note((ResetPin + " pini düşük tutuldu (sıfırlama)", ResetPin + " pin held low (reset)"));
                    else if (burnt) Note(("çip yandı, program durdu", "the chip burnt out, its program stopped"), true);
                    else Note((FormattableString.Invariant($"besleme düştü (brown-out): {vdd:F2} V"), FormattableString.Invariant($"supply dropped (brown-out): {vdd:F2} V")), true);
                    Shutdown();
                    State = Esp32BoardState.Off;
                    _minVddWhileOff = vdd;
                }

                InBrownOut = !powerOk;
            }
            else if (State == Esp32BoardState.Off)
            {
                // A dip that the brown-out detector caught is a brown-out reset; a real power cycle is power-on.
                Boot(now, InBrownOut && _minVddWhileOff > 1.0 && _brownOutDetector ? 9 : 1);
                InBrownOut = false;
            }
            else if (_resetRequested && State != Esp32BoardState.Off)
            {
                Boot(now, 1);
            }
            else if (State == Esp32BoardState.DeepSleep)
            {
                SampleInputs(now);
                _edges.Clear();
                bool timer = !double.IsNaN(_wakeAt) && now >= _wakeAt;
                int cause = _sleepWake.Cause(timer, g => _gpio[g].InLevel, g => _gpio[g].Touch);
                if (cause != 0) Boot(now, 8, cause);
            }

            _resetRequested = false;

            if (State == Esp32BoardState.Running && _module != null)
            {
                SampleInputs(now);
                SortEdges();
                foreach (var e in _edges) _module.PinChanged(e.Gpio, e.Level ? 1 : 0, Ns(e.Time));
                _edges.Clear();
                DeliverSerial(now, end);
                ReceiveUarts(now);

                int status = _module.RunUntil(Ns(end));
                if (status == Esp32Abi.StatusBreak)
                {
                    // [d8-7] a task reached a breakpoint inside the slice: the board's time ends there
                    _module.Break(Esp32BreakOp.Where, null, out int at);
                    BreakHalted = true;
                    BreakPlace = (at / 100000, at % 100000);
                    end = Math.Max(now, Math.Min(end, _module.Now() * 1e-9));
                    BreakTime = end;
                }

                CheckMemory(end);
                if (status == Esp32Abi.StatusWatchdog || status == Esp32Abi.StatusCrashed)
                {
                    var msg = _module.StatusMessage();
                    LastCrashMessage = msg.English;   // as the serial port has it: the chip's lines are English
                    if (status == Esp32Abi.StatusWatchdog) WatchdogResets++;
                    Emit(0, "\r\n" + msg.English + "\r\n\r\nRebooting...\r\n");
                    Note(status == Esp32Abi.StatusWatchdog ? ("görev bekçisi (watchdog): " + msg.Turkish, "watchdog: " + msg.English) : ("çökme (panic): " + msg.Turkish, "crash (panic): " + msg.English), true);
                    Boot(end, status == Esp32Abi.StatusWatchdog ? 6 : 4);
                }
                else if (_pendingRestart)
                {
                    Note(_pendingRestartReason == 6 ? ("görev bekçisi kartı sıfırladı", "the watchdog reset the board")
                        : _pendingRestartReason == 4 ? ("çökme sonrası yeniden başladı", "restarted after a crash")
                        : Options.Rp2040 || Options.Stm32 ? ("yazılım yeniden başlattı", "the firmware restarted")
                        : ("ESP.restart() ile yeniden başladı", "restarted via ESP.restart()"), _pendingRestartReason == 6 || _pendingRestartReason == 4);
                    if (_pendingRestartReason == 6) WatchdogResets++;
                    Boot(end, _pendingRestartReason);
                }
                else if (_pendingSleep)
                {
                    long us = _pendingSleepUs;
                    Note(us >= 0 ? ($"derin uyku: {us} µs", $"deep sleep: {us} µs") : ("derin uyku (zamanlayıcıyla uyanma yok)", "deep sleep (no timer wake-up)"));
                    foreach (var s in _gpio) s.SleepPull = 0;
                    for (int g = 0; g < _gpio.Length && g < 40; g++)
                        if (_sleepWake.KeepsPull(g)) _gpio[g].SleepPull = (_gpio[g].Mode & ModePullup) != 0 ? 1 : (_gpio[g].Mode & ModePulldown) != 0 ? -1 : 0;
                    Shutdown();
                    State = Esp32BoardState.DeepSleep;
                    _wakeAt = us >= 0 ? end + us * 1e-6 : double.NaN;
                }
            }

            ApplyPins(now, end);
            UpdateChipCurrent();
            _lastEnd = end;
            FlushText();
        }

        // ------------------------------------------------------------------ lifecycle

        private void Boot(double time, int resetReason, int wakeupCause = 0)
        {
            Shutdown();
            foreach (var s in _gpio) ResetGpio(s);
            _pendingRestart = false;
            _pendingSleep = false;
            _pendingSleepUs = -1;
            LightSleeping = false;
            _wakeAt = double.NaN;
            _wokenByPads = wakeupCause == Esp32SleepWake.CauseExt1 ? _sleepWake.Ext1Seen : 0;
            _wokenByTouch = wakeupCause == Esp32SleepWake.CauseTouch ? _sleepWake.TouchSeen : 0;
            _sleepWake = new Esp32SleepWake();   // each start's sketch sets its own
            _wifiOn = false;
            _btOn = false;
            _serialBegun = false;
            ResetReason = resetReason;
            _brownOutDetector = true;
            for (int b = 0; b < _spiPins.Length; b++) _spiPins[b] = (-1, -1, -1);
            foreach (var slave in Spi.Slaves)
                if (slave.Selected) Spi.PinChanged(slave.Cs, true);   // pins are released at reset: CS floats high
            I2c.EndTransfer();
            I2c1.EndTransfer();

            if (Options.BootMessages)
            {
                Emit(0, "ets Jun  8 2016 00:22:57\r\n\r\nrst:" + RomResetText(resetReason) +
                        ",boot:0x13 (SPI_FAST_FLASH_BOOT)\r\nconfigsip: 0, SPIWP:0xee\r\nmode:DIO, clock div:1\r\nentry 0x400805e4\r\n");
            }

            _module = LoadSketch();
            if (_module == null)
            {
                State = Esp32BoardState.Off;   // [isolation] refused to run outside its sandbox: the board stays off
                return;
            }

            var cfg = new Esp32Abi.Config
            {
                StructSize = (uint)Marshal.SizeOf<Esp32Abi.Config>(),
                WatchdogMs = (uint)Math.Max(100, Options.WatchdogMilliseconds),
                TimeOriginNs = Ns(time + Math.Max(0.0, Options.BootDelay - Options.AppStartTime)),   // millis() from the app's start
                RandomSeed = Options.RandomSeed + (ulong)BootCount,
                AdcModel = Options.RealisticAdc ? 1 : 0,
                ResetReason = resetReason,
                WakeupCause = wakeupCause,
                CostScale = Options.CostScale > 0 ? Options.CostScale : 1.0
            };
            int rc = _module.Init(ref _api, ref cfg);
            if (rc != 0)
            {
                _module.Dispose();
                _module = null;
                throw new InvalidOperationException("ESP32 yazılımı başlatılamadı (rw_init, kod " + rc.ToString(CultureInfo.InvariantCulture) + ").");
            }

            // Initial input levels (the first report of each pin is not an edge).
            SampleInputs(time);
            _edges.Clear();
            for (int g = 0; g < _gpio.Length; g++)
            {
                if (_gpio[g].Pin != null) _module.PinChanged(g, _gpio[g].InLevel ? 1 : 0, Ns(time));
            }

            BreakHalted = false;
            BreakTime = double.NaN;
            BreaksSupported = _module.Break(Esp32BreakOp.Set, _breaks, out _);   // [d8-7] before setup() runs
            rc = _module.Start(Ns(time + Math.Max(0.0, Options.BootDelay)));
            if (rc != 0) throw new InvalidOperationException("ESP32 yazılımı çalıştırılamadı (rw_start, kod " + rc.ToString(CultureInfo.InvariantCulture) + ").");
            State = Esp32BoardState.Running;
            BootCount++;
            _everRan = true;
            LastBootTime = time;
        }

        /// <summary>
        /// [isolation] Whether a sketch may run with less than its sandbox when the sandbox cannot be had (no host beside the
        /// build, the process would not start, the AppContainer was refused). The app clears it before a run of a file that
        /// came from another computer and was not trusted: such a sketch then does not run at all (K25 of the 0.8.0 review:
        /// it fell back to the app's own process, with the user's files and the network, saying so in one log line or not
        /// at all). A sketch run with the sandbox switched off on purpose (<see cref="Esp32Options.Sandbox"/>) is the user's
        /// choice and runs.
        /// </summary>
        public static volatile bool WeakerIsolationAllowed = true;

        private bool _refused;

        /// <summary>
        /// [isolation] The sketch in its own process when it can be (its host beside the build), otherwise in the app's; the
        /// log says once where it runs and, when the sandbox or the process could not be had, why. Null when it may not run
        /// with less than its sandbox (<see cref="WeakerIsolationAllowed"/>).
        /// </summary>
        private IEsp32SketchModule? LoadSketch()
        {
            if (_refused) return null;
            bool weakerAllowed = Options.WeakerIsolation ?? WeakerIsolationAllowed;
            bool own = System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux);
            // [esp32-linux] there the build is a program: it always runs in its own process
            string? host = own ? DllPath : Options.Isolate ? Esp32SketchHost.Find(DllPath) : null;
            bool sandbox = Options.Sandbox && Options.Isolate;
            Told? weaker = Options.Isolate && host == null ? new Told("çizimin süreç sunucusu (.host) derlemenin yanında yok", "its process host (.host) is not beside the build") : (Told?)null;
            if (host != null)
            {
                try
                {
                    var process = new Esp32SketchProcess(DllPath, host, _callbacks, sandbox, _rtcMemory.ForStart(ResetReason));
                    if (sandbox && process.Isolation != Esp32Isolation.Sandbox && !weakerAllowed)
                    {
                        process.Dispose();
                        return Refuse(process.SandboxNote is { } no ? no.Under("korumalı alan kurulamadı: ", "the sandbox could not be set up: ") : new Told("korumalı alan kurulamadı", "the sandbox could not be set up"));
                    }

                    if (!_isolationNoted)
                    {
                        _isolationNoted = true;
                        if (process.Isolation == Esp32Isolation.Sandbox)
                            Note(("çizim kendi korumalı sürecinde çalışıyor (ağ ve kullanıcı dosyaları kapalı)", "the sketch runs in its own sandboxed process (no network, none of the user's files)"));
                        else if (process.SandboxNote is { } why)
                            Note(("çizim kendi sürecinde çalışıyor (korumalı alan kurulamadı: " + why.Turkish + ")", "the sketch runs in its own process (the sandbox could not be set up: " + why.English + ")"), true);
                        else
                            Note(("çizim kendi sürecinde çalışıyor", "the sketch runs in its own process"));
                    }

                    Isolation = process.Isolation;
                    return process;
                }
                catch (Esp32IsolationException ex)
                {
                    if (own) throw new Esp32IsolationException("çizim süreci başlatılamadı: " + ex.Message, "the sketch process could not start: " + ex.English);
                    weaker = new Told("çizim kendi sürecinde başlatılamadı (" + ex.Message + ")", "it could not start in its own process (" + ex.English + ")");
                }
            }

            if (weaker is { } less && !weakerAllowed) return Refuse(less);
            if (!_isolationNoted)
            {
                _isolationNoted = true;
                if (weaker is { } reason) Note((reason.Turkish + "; uygulamanın içinde, yalıtımsız çalışıyor", "the sketch: " + reason.English + "; it runs inside the app, without isolation"), true);
                else Note(("çizim uygulamanın içinde çalışıyor (yalıtım kapalı)", "the sketch runs inside the app (isolation off)"));
            }

            Isolation = Esp32Isolation.InProcess;
            return new Esp32SketchModule(DllPath, _rtcMemory.ForStart(ResetReason));
        }

        private IEsp32SketchModule? Refuse(Told why)
        {
            _refused = true;
            Note(("çizim çalıştırılmadı: " + why.Turkish + "; dosya başka bir bilgisayardan geldiği ve ona güvenilmediği için yalıtımsız çalışmaz",
                "the sketch did not run: " + why.English + "; the file came from another computer and is not trusted, so it does not run without isolation"), true);
            return null;
        }

        /// <summary>Simulation time of the last (re)boot.</summary>
        public double LastBootTime { get; private set; } = double.NaN;

        private static string RomResetText(int reason)
        {
            switch (reason)
            {
                case 3: case 4: case 6: return "0xc (SW_CPU_RESET)";
                case 8: return "0x5 (DEEPSLEEP_RESET)";
                case 9: return "0xf (RTCWDT_BROWN_OUT_RESET)";
                default: return "0x1 (POWERON_RESET)";
            }
        }

        private void Shutdown()
        {
            Twai?.Leave();   // [d8-8] the controller is reset with the chip
            Twai = null;
            if (_module != null)
            {
                _module.Stop();
                _module.Dispose();
                _module = null;
            }

            for (int port = 0; port < 3; port++) ReleaseUart(port);   // [uart-pins]
            ReleasePio();   // [pio]
            foreach (var s in _gpio)
            {
                ResetGpio(s);
                ReleasePin(s);
            }

            _wifiOn = false;
            _btOn = false;
            State = Esp32BoardState.Off;
        }

        private static void ResetGpio(Gpio s)
        {
            s.Mode = 0;
            s.Out = false;
            s.Pwm = false;
            s.Dac = false;
            s.Transitions.Clear();
            s.SliceStartOut = false;
        }

        private static void ReleasePin(Gpio s)
        {
            if (s.Pin == null) return;
            if (!double.IsNaN(s.AppliedDuty) || s.OneShot) s.Pin.StopPwm();
            s.AppliedDuty = double.NaN;
            s.AppliedFrequency = double.NaN;
            s.OneShot = false;
            s.Pin.Mode = PinMode.Input;
            if (s.Aux != null)
            {
                s.Aux.Pulldown = false;
                s.Aux.DacEnabled = false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            Shutdown();
            _disposed = true;
        }

        // ------------------------------------------------------------------ inputs / outputs

        private static ulong Ns(double seconds) => seconds <= 0.0 ? 0UL : (ulong)Math.Round(seconds * 1e9);

        /// <summary>
        /// [split] The edges in time order: a circuit solved in parts reports each part's steps in turn, so two pins in two
        /// parts may come out of order (each pin's own edges are always in order). Stable: equal times keep theirs.
        /// </summary>
        private void SortEdges()
        {
            for (int i = 1; i < _edges.Count; i++)
            {
                var e = _edges[i];
                int j = i - 1;
                if (_edges[j].Time <= e.Time) continue;
                while (j >= 0 && _edges[j].Time > e.Time)
                {
                    _edges[j + 1] = _edges[j];
                    j--;
                }

                _edges[j + 1] = e;
            }
        }

        private void SampleInputs(double time)
        {
            double vdd = _vdd;
            for (int g = 0; g < _gpio.Length; g++)
            {
                var s = _gpio[g];
                if (s.Pin == null) continue;
                double v = s.Pin.Voltage;
                // [edges] every crossing the circuit recorded since the last look, at its own time: a pulse train faster than
                // the look still reaches the interrupts, the pulse counters and the MCPWM's captures (a pin the sketch drives,
                // or its own PWM, aside)
                var crossed = s.Pin.TakeEdges();
                if (s.UartRx >= 0 && _uart[s.UartRx] is { } uart)
                {
                    foreach (var (edgeAt, edgeLevel) in crossed) uart.Feed(edgeAt, edgeLevel);   // [uart-pins] the UART's receiver sees every edge
                }

                if (!s.InKnown)
                {
                    s.InLevel = v > 0.5 * vdd;
                    s.InKnown = true;
                    continue;
                }

                if (crossed.Count > 0 && !s.Pwm && s.Pin.Mode != PinMode.OutputLow && s.Pin.Mode != PinMode.OutputHigh && !s.Pin.PwmActive)
                {
                    foreach (var (at, crossedTo) in crossed)
                    {
                        if (crossedTo == s.InLevel) continue;
                        s.InLevel = crossedTo;
                        _edges.Add((g, crossedTo, Math.Min(at, time)));
                    }
                }

                bool level = s.InLevel;
                if (level && v < 0.25 * vdd) level = false;
                else if (!level && v > 0.75 * vdd) level = true;
                if (level == s.InLevel) continue;
                s.InLevel = level;
                _edges.Add((g, level, time));
            }
        }

        /// <summary>[uart-pins] The frames each UART's RX pin finished by <paramref name="now"/> (the circuit's time), to the sketch.</summary>
        private void ReceiveUarts(double now)
        {
            for (int port = 0; port < 3; port++)
            {
                if (_uart[port] is not { } line || _module == null) continue;
                var got = line.Receive(now);
                if (got.Count == 0) continue;
                var bytes = got.Select(g => g.Value).ToArray();
                _module.SerialRx(port, bytes, bytes.Length);
            }
        }

        private void DeliverSerial(double now, double end)
        {
            for (int port = 0; port < 3; port++)
            {
                var q = _rx[port];
                if (q.Count == 0)
                {
                    _rxNext[port] = Math.Max(_rxNext[port], now);
                    continue;
                }

                double byteTime = 10.0 / Math.Max(300u, _baud[port]);
                if (_rxNext[port] < now) _rxNext[port] = now;
                var chunk = new List<byte>();
                while (q.Count > 0 && _rxNext[port] <= end)
                {
                    chunk.Add(q.Dequeue());
                    _rxNext[port] += byteTime;
                }

                if (chunk.Count > 0 && _module != null) _module.SerialRx(port, chunk.ToArray(), chunk.Count);
            }
        }

        private void EndOneShots()
        {
            foreach (var s in _gpio)
            {
                if (!s.OneShot || s.Pin == null) continue;
                s.Pin.StopPwm();
                s.OneShot = false;
                s.Pin.Mode = s.AppliedOutLevel ? PinMode.OutputHigh : PinMode.OutputLow;
            }
        }

        private void ApplyPins(double now, double end)
        {
            bool running = State == Esp32BoardState.Running;
            foreach (var s in _gpio)
            {
                if (s.Pin == null)
                {
                    s.Transitions.Clear();
                    continue;
                }

                if (!running)
                {
                    if (State != Esp32BoardState.DeepSleep || s.SleepPull == 0)
                    {
                        ReleasePin(s);
                    }
                    else
                    {
                        s.Pin.Mode = s.SleepPull > 0 ? PinMode.InputPullup : PinMode.Input;   // [uyku-uyandirma] the wake pad's pull stays
                        if (s.Aux != null) s.Aux.Pulldown = s.SleepPull < 0;
                    }

                    s.Transitions.Clear();
                    continue;
                }

                var pin = s.Pin;
                if (s.Pio)
                {
                    // [pio] the PIO owns the pad: its edges are scheduled on it
                    StopPwm(s);
                    if (s.Aux != null) s.Aux.DacEnabled = false;
                    s.Transitions.Clear();
                    continue;
                }

                if (s.UartTx >= 0)
                {
                    // [uart-pins] the UART owns the pad: its frames are scheduled on it, a level written here would cut them
                    StopPwm(s);
                    if (s.Aux != null) s.Aux.DacEnabled = false;
                    s.Transitions.Clear();
                    continue;
                }

                if (s.Dac)
                {
                    StopPwm(s);
                    pin.Mode = PinMode.Input;
                    if (s.Aux != null)
                    {
                        s.Aux.Pulldown = false;
                        s.Aux.DacVoltage = s.DacVolts * _vdd / 3.3;
                        s.Aux.DacEnabled = true;
                    }
                }
                else if (s.Pwm)
                {
                    if (s.Aux != null)
                    {
                        s.Aux.DacEnabled = false;
                        s.Aux.Pulldown = false;
                    }

                    if (s.PwmDuty <= 0.0 || s.PwmFrequency <= 0.0)
                    {
                        StopPwm(s);
                        pin.Mode = PinMode.OutputLow;
                    }
                    else if (s.PwmDuty >= 1.0)
                    {
                        StopPwm(s);
                        pin.Mode = PinMode.OutputHigh;
                    }
                    else if (double.IsNaN(s.AppliedDuty) || Math.Abs(s.AppliedDuty - s.PwmDuty) > 1e-12 || Math.Abs(s.AppliedFrequency - s.PwmFrequency) > 1e-9)
                    {
                        pin.Mode = PinMode.OutputLow;
                        pin.SetPwm(s.PwmFrequency, s.PwmDuty, s.PwmStart);
                        s.AppliedDuty = s.PwmDuty;
                        s.AppliedFrequency = s.PwmFrequency;
                    }
                }
                else
                {
                    StopPwm(s);
                    if (s.Aux != null) s.Aux.DacEnabled = false;
                    ApplyDigital(s, now, end);
                }

                s.Transitions.Clear();
                s.SliceStartOut = s.Out;
            }
        }

        private void ApplyDigital(Gpio s, double now, double end)
        {
            var pin = s.Pin!;
            int mode = s.Mode;
            bool pulldown = false;
            if (mode == 0)
            {
                pin.Mode = PinMode.Input;
            }
            else if ((mode & ModeOutputBit) != 0 && (mode & ModeOpenDrain) != 0)
            {
                if (!s.Out) pin.Mode = PinMode.OutputLow;
                else
                {
                    pin.Mode = (mode & ModePullup) != 0 ? PinMode.InputPullup : PinMode.Input;
                    pulldown = (mode & ModePulldown) != 0;
                }
            }
            else if ((mode & ModeOutputBit) != 0)
            {
                pin.Mode = s.Out ? PinMode.OutputHigh : PinMode.OutputLow;
                if (Options.ExactOutputEdges) ReplayEdges(s, s.SliceStartOut, now, end);
                s.AppliedOutLevel = s.Out;
            }
            else
            {
                pin.Mode = (mode & ModePullup) != 0 ? PinMode.InputPullup : PinMode.Input;
                pulldown = (mode & ModePulldown) != 0;
            }

            if (s.Aux != null) s.Aux.Pulldown = pulldown;
        }

        /// <summary>
        /// A single edge or a single pulse written during the slice is replayed at its exact
        /// time with a one-shot PWM on the pin (stopped at the next slice), so short trigger
        /// pulses and edge timing survive the slice granularity.
        /// </summary>
        private void ReplayEdges(Gpio s, bool level0, double now, double end)
        {
            var pin = s.Pin!;
            var edges = new List<(double Time, bool Level)>();
            bool level = level0;
            foreach (var t in s.Transitions)
            {
                if (t.Level == level) continue;
                level = t.Level;
                edges.Add((Math.Min(Math.Max(t.Time, now), end), t.Level));
            }

            if (edges.Count == 1)
            {
                double te = edges[0].Time;
                if (te <= now + 1e-12) return;
                bool rising = edges[0].Level;
                pin.SetPwm(1.0 / OneShotPeriod, 0.5, rising ? te : te - 0.5 * OneShotPeriod);
                s.OneShot = true;
            }
            else if (edges.Count == 2)
            {
                double t1 = edges[0].Time, t2 = edges[1].Time;
                double width = t2 - t1;
                if (width < 1e-9 || t1 <= now + 1e-12) return;
                if (edges[0].Level) pin.SetPwm(1.0 / OneShotPeriod, width / OneShotPeriod, t1);
                else pin.SetPwm(1.0 / OneShotPeriod, 1.0 - width / OneShotPeriod, t2);
                s.OneShot = true;
            }
        }

        private static void StopPwm(Gpio s)
        {
            if (double.IsNaN(s.AppliedDuty)) return;
            s.Pin?.StopPwm();
            s.AppliedDuty = double.NaN;
            s.AppliedFrequency = double.NaN;
        }

        /// <summary>The sketch is in light sleep (esp_light_sleep_start): the chip draws its sleep current.</summary>
        public bool LightSleeping { get; private set; }

        /// <summary>Light sleeps so far.</summary>
        public int LightSleeps { get; private set; }

        private void UpdateChipCurrent()
        {
            if (_chip == null) return;
            switch (State)
            {
                case Esp32BoardState.Running:
                    _chip.Current = LightSleeping ? Options.LightSleepCurrent : _runCurrent + (_wifiOn ? Options.WifiExtraCurrent : 0.0) + (_btOn ? Options.BtExtraCurrent : 0.0);
                    break;
                case Esp32BoardState.DeepSleep:
                    _chip.Current = Options.DeepSleepCurrent;
                    break;
                default:
                    _chip.Current = Options.ResetCurrent;
                    break;
            }
        }

        // ------------------------------------------------------------------ text

        private void Emit(int port, string text)
        {
            if (port >= 0 && port < 3) _serialText[port].Append(text);
        }

        private void Note(Told said, bool warning = false)
        {
            _logLines.Add((said.Turkish, said, warning));
        }

        /// <summary>A device's model threw while the sketch talked to it.</summary>
        private void Failed(string turkish, string english, Exception ex) => Note(Told.Of(ex).Under(turkish + " hatası: ", english + " error: "), true);

        /// <summary>The name of the chip's reset pin.</summary>
        private string ResetPin => Options.Rp2040 ? "RUN" : Options.Stm32 ? "NRST" : "EN";

        private void FlushText()
        {
            for (int port = 0; port < 3; port++)
            {
                if (_serialText[port].Length == 0) continue;
                string text = _serialText[port].ToString();
                _serialText[port].Clear();
                if (port == 0) SerialOutput?.Invoke(text);
                SerialPortOutput?.Invoke(port, text);
            }

            if (_logLines.Count > 0)
            {
                var lines = _logLines.ToArray();
                _logLines.Clear();
                foreach (var (text, note, warning) in lines)
                {
                    Log?.Invoke(text);
                    if (note is { } said) Noted?.Invoke(said, warning);
                }
            }
        }

        // ------------------------------------------------------------------ callbacks (sketch threads, host blocked in rw_run_until)

        private double NativeNow() => _module != null ? _module.Now() * 1e-9 : _lastEnd;

        private void OnLog(IntPtr user, int level, IntPtr message)
        {
            try
            {
                string text = Marshal.PtrToStringUTF8(message) ?? string.Empty;
                if (level <= Esp32Abi.LogWarn && Options.EchoLogsToSerial) Emit(0, text + "\r\n");
                _logLines.Add((text, null, false));   // the sketch's own log
            }
            catch (Exception)
            {
                // Never let an exception cross into native code.
            }
        }

        private void OnPinMode(IntPtr user, int gpio, int mode)
        {
            if (gpio < 0 || gpio >= _gpio.Length) return;
            var s = _gpio[gpio];
            s.Mode = mode;
            s.Transitions.Clear();
            s.SliceStartOut = s.Out;   // edges are replayed relative to the level at the mode change
        }

        /// <inheritdoc/>
        public event Action<double, int, bool>? PinChanged;

        /// <summary>The fast mode runs no chip core: no interrupts to report.</summary>
        public event Action<double, double, string, int>? InterruptHandled
        {
            add { }
            remove { }
        }

        private void OnDigitalWrite(IntPtr user, int gpio, int level)
        {
            if (gpio < 0 || gpio >= _gpio.Length) return;
            var s = _gpio[gpio];
            bool v = level != 0;
            if (s.Out == v) return;
            s.Out = v;
            if ((s.Mode & ModeOutputBit) != 0)
            {
                Spi.PinChanged(gpio, v);   // CS edges frame SPI transfers
                PinChanged?.Invoke(NativeNow(), gpio, v);   // [unified-timeline]
            }
            if (s.Pin != null && (s.Mode & ModeOutputBit) != 0 && (s.Mode & ModeOpenDrain) == 0 && !s.Pwm && !s.Dac && Options.ExactOutputEdges)
            {
                try
                {
                    s.Transitions.Add((NativeNow(), v));
                }
                catch (Exception)
                {
                }
            }
        }

        private HeardSignals? _heard;

        public void AttachSignal(int gpio, ISignalsBoard chip, Func<bool> reaches)
        {
            (_heard ??= new HeardSignals(Spi, I2c, Hear)).Add(gpio, chip, reaches);
            if (!_callbacks.Heard.Contains(gpio)) _callbacks.Heard.Add(gpio);
        }

        private void Hear(int gpio, bool high)
        {
            if (gpio < 0 || gpio >= _gpio.Length || !_gpio[gpio].InKnown || _gpio[gpio].InLevel == high) return;
            _gpio[gpio].InLevel = high;
            double at;
            try { at = NativeNow(); } catch (Exception) { at = _lastEnd; }
            _edges.Add((gpio, high, at));   // the interrupts get it with the circuit's next ones
        }

        private int OnDigitalRead(IntPtr user, int gpio)
        {
            if (gpio < 0 || gpio >= _gpio.Length) return 0;
            return _gpio[gpio].InLevel ? 1 : 0;
        }

        private double OnAnalogRead(IntPtr user, int gpio)
        {
            if (gpio < 0 || gpio >= _gpio.Length) return 0.0;
            var pin = _gpio[gpio].Pin;
            if (pin == null) return 0.0;
            double v = pin.Voltage;
            return double.IsNaN(v) ? 0.0 : v;
        }

        private void OnPwmWrite(IntPtr user, int gpio, double frequency, double duty)
        {
            if (gpio < 0 || gpio >= _gpio.Length) return;
            var s = _gpio[gpio];
            s.Transitions.Clear();
            if (duty < 0.0)
            {
                s.Pwm = false;
                return;
            }

            bool changed = !s.Pwm || Math.Abs(s.PwmDuty - duty) > 1e-12 || Math.Abs(s.PwmFrequency - frequency) > 1e-9;
            s.Pwm = true;
            s.PwmFrequency = frequency;
            s.PwmDuty = duty;
            if (changed)
            {
                try { s.PwmStart = NativeNow(); } catch (Exception) { s.PwmStart = _lastEnd; }
            }
        }

        private void OnDacWrite(IntPtr user, int gpio, double volts)
        {
            if (gpio < 0 || gpio >= _gpio.Length) return;
            var s = _gpio[gpio];
            s.Dac = volts >= 0.0;
            s.DacVolts = Math.Max(0.0, volts);
        }

        private int OnTouchRead(IntPtr user, int gpio) => gpio >= 0 && gpio < _gpio.Length ? _gpio[gpio].Touch : 0;

        /// <summary>[uart-pins] A UART's begin(): its pads and frame; from now on its frames are on those pins.</summary>
        // ------------------------------------------------------------------ [d8-8] TWAI (CAN)

        /// <summary>The CAN bus of the transceiver wired to a TX GPIO (and RX GPIO), or null: set by the runner or the session that wires the board.</summary>
        public Func<int, int, Can.CanBus?>? CanBusOf { get; set; }

        /// <summary>The TWAI controller the sketch installed, or null.</summary>
        public Can.Esp32Twai? Twai { get; private set; }

        private int OnTwaiRequest(int op, IntPtr input, int length, IntPtr output, int capacity)
        {
            try
            {
                double now = NativeNow();
                switch (op)
                {
                    case Esp32RadioOp.TwaiInstall:
                    {
                        if (input == IntPtr.Zero || length < 36) return -1;
                        var v = new int[9];
                        Marshal.Copy(input, v, 0, 9);
                        var bus = CanBusOf?.Invoke(v[0], v[1]);
                        if (bus == null)
                        {
                            Note(($"TWAI: TX (IO{v[0]}) bir CAN alıcı-vericisine bağlı değil", $"TWAI: TX (IO{v[0]}) is not wired to a CAN transceiver"), true);
                            return -1;
                        }

                        Twai?.Leave();
                        Twai = new Can.Esp32Twai(bus, v[2], unchecked((uint)v[3]), unchecked((uint)v[4]), unchecked((uint)v[5]), v[6] != 0, v[7], v[8]);
                        return 0;
                    }
                    case Esp32RadioOp.TwaiUninstall:
                        Twai?.Leave();
                        Twai = null;
                        return 0;
                    case Esp32RadioOp.TwaiStart:
                        Twai?.Start(now);
                        return 0;
                    case Esp32RadioOp.TwaiStop:
                        Twai?.Stop(now);
                        return 0;
                    case Esp32RadioOp.TwaiClear:
                        Twai?.ClearTransmit();
                        return 0;
                }

                var twai = Twai;
                if (twai == null) return -1;
                if (op == Esp32RadioOp.TwaiTransmit)
                {
                    if (input == IntPtr.Zero || length < 17) return -1;
                    var b = new byte[17];
                    Marshal.Copy(input, b, 0, 17);
                    uint id = BitConverter.ToUInt32(b, 0), flags = BitConverter.ToUInt32(b, 4);
                    int dlc = Math.Min(15, (int)b[8]);
                    bool ext = (flags & 1) != 0, rtr = (flags & 2) != 0;
                    var frame = new Can.CanFrame { Id = id & (ext ? 0x1FFFFFFFu : 0x7FFu), Extended = ext, Remote = rtr, Dlc = dlc, Data = new byte[rtr ? 0 : Math.Min(8, dlc)] };
                    Array.Copy(b, 9, frame.Data, 0, frame.Data.Length);
                    return twai.Transmit(frame, now);
                }

                if (op == Esp32RadioOp.TwaiReceive)
                {
                    var f = twai.Receive(now);
                    if (f == null || output == IntPtr.Zero || capacity < 17) return 0;
                    var b = new byte[17];
                    BitConverter.GetBytes(f.Id).CopyTo(b, 0);
                    BitConverter.GetBytes((f.Extended ? 1u : 0u) | (f.Remote ? 2u : 0u)).CopyTo(b, 4);
                    b[8] = (byte)f.Dlc;
                    Array.Copy(f.Data, 0, b, 9, Math.Min(8, f.Data.Length));
                    Marshal.Copy(b, 0, output, 17);
                    return 1;
                }

                if (op == Esp32RadioOp.TwaiStatus)
                {
                    twai.Poll(now);
                    if (output == IntPtr.Zero || capacity < 36) return 0;
                    var s = new[] { twai.Running ? 1 : 0, twai.ToTransmit, twai.ToReceive, twai.TxErrors, 0, twai.TxFailed, twai.RxMissed, 0, twai.BusErrors };
                    Marshal.Copy(s, 0, output, 9);
                    return 0;
                }

                if (op == Esp32RadioOp.TwaiAlerts)
                {
                    twai.Poll(now);
                    if (output != IntPtr.Zero && capacity >= 4) Marshal.WriteInt32(output, unchecked((int)twai.Alerts));
                    twai.Alerts = 0;
                    return 0;
                }

                return -1;
            }
            catch (Exception ex)
            {
                Failed("TWAI", "TWAI", ex);   // never let an exception cross into native code
                return -1;
            }
        }

        private int OnUartPins(IntPtr input, int length)
        {
            if (input == IntPtr.Zero || length < 16) return -1;
            var v = new int[4];
            Marshal.Copy(input, v, 0, 4);
            int port = v[0], rx = v[1], tx = v[2];
            uint config = unchecked((uint)v[3]);
            if (port < 0 || port > 2) return -1;
            ReleaseUart(port);
            // Arduino-ESP32's SERIAL_xyz: bits 0–1 parity (0 none, 2 even, 3 odd), 2–3 data bits − 5, 4–5 stop (1 one, 3 two)
            var format = new Industrial.SerialFormat((int)((config >> 2) & 3) + 5, (int)(config & 3), ((config >> 4) & 3) == 3 ? 2 : 1);
            var txPin = tx >= 0 && tx < _gpio.Length ? _gpio[tx].Pin : null;
            var rxPin = rx >= 0 && rx < _gpio.Length ? _gpio[rx].Pin : null;
            if (txPin == null && rxPin == null) return 0;
            _uart[port] = new Industrial.UartLine(null, txPin, _baud[port], format);
            if (txPin != null) _gpio[tx].UartTx = port;
            if (rxPin != null)
            {
                _gpio[rx].UartRx = port;
                rxPin.RecordEdges = true;
            }

            return 0;
        }

        /// <summary>
        /// [pio] A PIO's pad edges at their own times: a level or a floating pad (with its pull) scheduled on the pin, and
        /// the pad taken or given back.
        /// </summary>
        private int OnPioPins(IntPtr input, int length)
        {
            if (input == IntPtr.Zero || length < 16) return 0;
            int n = length / 16;
            var buf = new byte[n * 16];
            Marshal.Copy(input, buf, 0, buf.Length);
            for (int i = 0; i < n; i++)
            {
                int gpio = BitConverter.ToInt32(buf, i * 16), state = BitConverter.ToInt32(buf, i * 16 + 4);
                double at = BitConverter.ToInt64(buf, i * 16 + 8) * 1e-9;
                if (gpio < 0 || gpio >= _gpio.Length) continue;
                var s = _gpio[gpio];
                if (state == 8)
                {
                    s.Pio = true;
                    StopPwm(s);
                    s.Pin?.ClearSchedule();
                    continue;
                }

                if (state == 9)
                {
                    s.Pio = false;
                    s.Pin?.ClearSchedule();
                    continue;
                }

                if (!s.Pio || s.Pin == null) continue;
                var mode = state == 0 ? PinMode.OutputLow : state == 1 ? PinMode.OutputHigh : state == 3 ? PinMode.InputPullup : PinMode.Input;
                if (s.Aux != null) s.Aux.Pulldown = state == 4;
                s.Pin.Schedule(at, mode);
                PioStripEdge(gpio, state == 1 || state == 3, at);
            }

            return 0;
        }

        /// <summary>[pio] The WS2812B strips on a PIO's pin read its edges as the strip does (a PIO program's 800 kHz frames).</summary>
        private readonly Dictionary<int, Devices.Ws2812Decoder> _pioStrips = new Dictionary<int, Devices.Ws2812Decoder>();

        private void PioStripEdge(int gpio, bool level, double at)
        {
            if (!_pioStrips.TryGetValue(gpio, out var decoder))
            {
                if (!LedStrips.Any(l => l.Gpio == gpio)) return;
                decoder = new Devices.Ws2812Decoder();
                decoder.Frame += frame =>
                {
                    foreach (var (g, strip) in LedStrips)
                    {
                        if (g != gpio) continue;
                        strip.Receive(frame, _vdd);
                        if (strip.TakeWarning() is { } w) Note(w, true);
                    }
                };
                _pioStrips[gpio] = decoder;
            }

            decoder.Edge(level, at);
        }

        private void ReleasePio()
        {
            foreach (var s in _gpio)
            {
                if (!s.Pio) continue;
                s.Pio = false;
                s.Pin?.ClearSchedule();
            }
        }

        private void ReleaseUart(int port)
        {
            foreach (var s in _gpio)
            {
                if (s.UartTx == port)
                {
                    s.UartTx = -1;
                    s.Pin?.ClearSchedule();
                }

                if (s.UartRx == port) s.UartRx = -1;
            }

            _uart[port] = null;
        }

        private void OnSerialBegin(IntPtr user, int port, uint baud)
        {
            if (port >= 0 && port < 3 && baud > 0) _baud[port] = baud;
            if (port >= 0 && port < 3 && baud > 0 && _uart[port] is { } line) line.Baud = baud;
            if (port == 0) _serialBegun = true;
        }

        private bool _serialBegun;

        public double SerialBaud => State == Esp32BoardState.Running && _serialBegun ? _baud[0] : 0;

        private void OnSerialWrite(IntPtr user, int port, IntPtr data, int length)
        {
            if (port < 0 || port > 2 || data == IntPtr.Zero || length <= 0) return;
            try
            {
                var bytes = new byte[length];
                Marshal.Copy(data, bytes, 0, length);
                // [uart-pins] on the TX pad from the moment the sketch wrote them, after what is still going out
                if (_uart[port] is { Tx: not null } line) line.Send(bytes, NativeNow());
                var chars = new char[_decoders[port].GetCharCount(bytes, 0, length)];
                int n = _decoders[port].GetChars(bytes, 0, length, chars, 0);
                _serialText[port].Append(chars, 0, n);
            }
            catch (Exception)
            {
            }
        }

        private I2cBus Bus(int bus) => bus == 1 ? I2c1 : I2c;

        private int OnI2cStart(IntPtr user, int bus, int address, int read)
        {
            try { return Bus(bus).BeginTransfer((byte)(address & 0x7F), read != 0) ? 1 : 0; }
            catch (Exception ex) { Failed("I²C cihaz", "I²C device", ex); return 0; }
        }

        private int OnI2cWrite(IntPtr user, int bus, int value)
        {
            try { return Bus(bus).WriteByte((byte)value) ? 1 : 0; }
            catch (Exception ex) { Failed("I²C cihaz", "I²C device", ex); return 0; }
        }

        private int OnI2cRead(IntPtr user, int bus, int ack)
        {
            try { return Bus(bus).ReadByte(ack != 0); }
            catch (Exception ex) { Failed("I²C cihaz", "I²C device", ex); return 0xFF; }
        }

        private void OnI2cStop(IntPtr user, int bus)
        {
            try { Bus(bus).EndTransfer(); }
            catch (Exception ex) { Failed("I²C cihaz", "I²C device", ex); }
        }

        /// <summary>SPI devices wired to this board (see <see cref="SpiWiring"/>).</summary>
        public SpiBus Spi { get; } = new SpiBus();

        /// <summary>Pins each SPI host uses (bus 1 FSPI, 2 HSPI, 3 VSPI) after SPI.begin(); −1 before.</summary>
        private readonly (int Sck, int Miso, int Mosi)[] _spiPins = { (-1, -1, -1), (-1, -1, -1), (-1, -1, -1), (-1, -1, -1) };

        private int OnSpiRequest(int op, IntPtr input, int inputLength, IntPtr output, int outputCapacity)
        {
            try
            {
                int n = Math.Max(0, Math.Min(inputLength, _radioIn.Length));
                if (n > 0 && input != IntPtr.Zero) Marshal.Copy(input, _radioIn, 0, n);
                int I32(int at) => at + 4 <= n ? BitConverter.ToInt32(_radioIn, at) : -1;
                int bus = Math.Max(0, Math.Min(3, I32(0)));
                switch (op)
                {
                    case Esp32RadioOp.SpiBegin:
                        _spiPins[bus] = (I32(4), I32(8), I32(12));
                        string pins = $"SPI.begin: SCK IO{_spiPins[bus].Sck}, MISO IO{_spiPins[bus].Miso}, MOSI IO{_spiPins[bus].Mosi}";
                        Note(Spi.Slaves.Count == 0 ? (pins + " — bu veri yoluna bağlı SPI cihazı yok", pins + " — no SPI device on this bus")
                            : (pins + $", {Spi.Slaves.Count} cihaz kablolu", pins + $", {Spi.Slaves.Count} devices wired"));
                        return 0;
                    case Esp32RadioOp.SpiEnd:
                        _spiPins[bus] = (-1, -1, -1);
                        return 0;
                    case Esp32RadioOp.SpiTransfer:
                    {
                        if (n < 12) return -1;
                        uint hz = BitConverter.ToUInt32(_radioIn, 4);
                        int mode = _radioIn[8];
                        bool lsb = _radioIn[9] != 0;
                        int count = Math.Min(BitConverter.ToUInt16(_radioIn, 10), Math.Min(n - 12, outputCapacity));
                        var (sck, miso, mosi) = _spiPins[bus];
                        for (int i = 0; i < count; i++)
                        {
                            byte b = _radioIn[12 + i];
                            if (lsb) b = Reverse(b);
                            byte r = sck < 0 ? (byte)0xFF : Spi.Transfer(sck, miso, mosi, b, mode, hz);
                            _radioOut[i] = lsb ? Reverse(r) : r;
                        }

                        if (count > 0 && output != IntPtr.Zero) Marshal.Copy(_radioOut, 0, output, count);
                        return count;
                    }
                }

                return -1;
            }
            catch (Exception ex)
            {
                Failed("SPI cihaz", "SPI device", ex);
                return -2;
            }
        }

        /// <summary>[neopixel] A frame the RMT sent (rgbLedWrite, rmtWrite, Adafruit_NeoPixel): to the strips on that GPIO.</summary>
        private int OnLedStripWrite(IntPtr input, int inputLength)
        {
            if (input == IntPtr.Zero || inputLength < 4) return -1;
            var data = new byte[inputLength];
            Marshal.Copy(input, data, 0, inputLength);
            int gpio = BitConverter.ToInt32(data, 0);
            var bytes = new byte[inputLength - 4];
            Array.Copy(data, 4, bytes, 0, bytes.Length);
            foreach (var (g, strip) in LedStrips)
                if (g == gpio)
                {
                    strip.Receive(bytes, _vdd);   // lit only while the strip has its supply; the rest goes down the chain; [neopixel-vih] at the chip's IO level
                    if (strip.TakeWarning() is { } w) Note(w, true);
                }
            return bytes.Length;
        }

        private static byte Reverse(byte b)
        {
            int r = 0;
            for (int i = 0; i < 8; i++) r |= ((b >> i) & 1) << (7 - i);
            return (byte)r;
        }

        /// <summary>
        /// [nvs] The chip's flash for what must outlive a restart (NVS's keys: Preferences, the saved Wi-Fi network; EEPROM's
        /// committed bytes), by key. The board keeps it, not the sketch: ESP.restart(), a watchdog reset, a panic and deep
        /// sleep leave it as it was, as the chip's flash does. A new run starts with it empty (a freshly erased chip).
        /// </summary>
        public IReadOnlyDictionary<string, byte[]> Flash => _flash;

        private readonly Dictionary<string, byte[]> _flash = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        /// <summary>[nvs] The flash as an earlier run left it (before the board starts): see <see cref="Esp32FlashKeeping"/>.</summary>
        public void LoadFlash(IEnumerable<KeyValuePair<string, byte[]>> contents)
        {
            _flash.Clear();
            foreach (var kv in contents) _flash[kv.Key] = kv.Value;
        }

        /// <summary>[nvs] Erases the whole flash (as Arduino's "Erase All Flash" before an upload).</summary>
        public void EraseFlash() => _flash.Clear();

        private readonly byte[] _flashKey = new byte[48];
        private readonly Esp32RtcMemory _rtcMemory = new Esp32RtcMemory();

        private int OnFlashRequest(int op, IntPtr input, int inputLength, IntPtr output, int outputCapacity)
        {
            try
            {
                // [fs] a value is as long as the sketch makes it (a file of LittleFS), not limited to the radio's buffer
                if (inputLength < 48 || input == IntPtr.Zero) return -1;
                Marshal.Copy(input, _flashKey, 0, 48);
                string key = RadioPayload.Str(_flashKey, 0, 48);
                switch (op)
                {
                    case Esp32RadioOp.FlashRead:
                    {
                        if (!_flash.TryGetValue(key, out var value)) return -2;
                        int c = Math.Min(value.Length, outputCapacity);
                        if (c > 0 && output != IntPtr.Zero) Marshal.Copy(value, 0, output, c);
                        return value.Length;
                    }
                    case Esp32RadioOp.FlashWrite:
                    {
                        var data = new byte[inputLength - 48];
                        if (data.Length > 0) Marshal.Copy(IntPtr.Add(input, 48), data, 0, data.Length);
                        _flash[key] = data;
                        return 0;
                    }
                    case Esp32RadioOp.FlashErase:
                        if (key.EndsWith("*", StringComparison.Ordinal))
                        {
                            string prefix = key.Substring(0, key.Length - 1);
                            foreach (string k in _flash.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList()) _flash.Remove(k);
                        }
                        else _flash.Remove(key);

                        return 0;
                }

                return -1;
            }
            catch (Exception ex)
            {
                Failed("flash", "flash", ex);
                return -1;
            }
        }

        private int OnRadioRequest(IntPtr user, int op, IntPtr input, int inputLength, IntPtr output, int outputCapacity)
        {
            if (op >= Esp32RadioOp.SpiBegin && op <= Esp32RadioOp.SpiEnd) return OnSpiRequest(op, input, inputLength, output, outputCapacity);
            if (op == Esp32RadioOp.LedStripWrite) return OnLedStripWrite(input, inputLength);
            if (op == Esp32RadioOp.UartPins) return OnUartPins(input, inputLength);
            if (op == Esp32RadioOp.PioPins) return OnPioPins(input, inputLength);
            if (op >= Esp32RadioOp.TwaiInstall && op <= Esp32RadioOp.TwaiClear) return OnTwaiRequest(op, input, inputLength, output, outputCapacity);   // [d8-8]
            if (op == Esp32RadioOp.RtcSave) return _rtcMemory.Save(input, inputLength);   // [uyku-bellegi]
            if (op == Esp32RadioOp.BrownOut)
            {
                if (inputLength < 4) return -1;
                _brownOutDetector = Marshal.ReadInt32(input) != 0;   // [sde-yazmac]
                return 0;
            }

            if (op == Esp32RadioOp.SleepWake)
            {
                if (inputLength < 52) return -1;
                _sleepWake.Ext1Pads = unchecked((ulong)Marshal.ReadInt64(input));
                _sleepWake.Ext1AnyHigh = Marshal.ReadInt32(input, 8) != 0;
                for (int t = 0; t < 10; t++) _sleepWake.TouchBelow[t] = Marshal.ReadInt32(input, 12 + 4 * t);
                return 0;
            }

            if (op == Esp32RadioOp.WokenBy)
            {
                if (output == IntPtr.Zero || outputCapacity < 12) return -1;
                Marshal.WriteInt64(output, unchecked((long)_wokenByPads));
                Marshal.WriteInt32(output, 8, _wokenByTouch);
                return 12;
            }

            if (op >= Esp32RadioOp.FlashRead && op <= Esp32RadioOp.FlashErase) return OnFlashRequest(op, input, inputLength, output, outputCapacity);
            if (!Options.HasRadio) return op == Esp32RadioOp.Reset ? Esp32RadioOp.NoHardware : Esp32RadioOp.NotSupported;   // [pico-w]
            var radio = Radio;
            if (radio == null) return Esp32RadioOp.NotSupported;
            try
            {
                int n = Math.Max(0, Math.Min(inputLength, _radioIn.Length));
                if (n > 0 && input != IntPtr.Zero) Marshal.Copy(input, _radioIn, 0, n);
                int cap = output == IntPtr.Zero ? 0 : Math.Max(0, Math.Min(outputCapacity, _radioOut.Length));
                Array.Clear(_radioOut, 0, cap);
                int rc = radio.Request(op, _radioIn, n, _radioOut, cap, NativeNow());
                if (cap > 0) Marshal.Copy(_radioOut, 0, output, cap);
                return rc;
            }
            catch (Exception ex)
            {
                // Never let an exception cross into native code.
                Failed("radyo", "radio", ex);
                return -2;
            }
        }

        private void OnSystemEvent(IntPtr user, int kind, long arg)
        {
            switch (kind)
            {
                case Esp32Abi.EventRestart:
                    _pendingRestart = true;
                    _pendingRestartReason = arg > 0 && arg < 32 ? (int)arg : 3;   // the HAL passes the reset reason (6 = task watchdog)
                    break;
                case Esp32Abi.EventDeepSleep:
                    _pendingSleep = true;
                    _pendingSleepUs = arg;
                    break;
                case Esp32Abi.EventWifi:
                    _wifiOn = arg != 0;
                    break;
                case Esp32Abi.EventBt:   // [radio-current]
                    _btOn = arg != 0;
                    break;
                case Esp32Abi.EventExt0Wakeup:
                    _sleepWake.Ext0Gpio = (int)(arg & 0xFF);
                    _sleepWake.Ext0Level = ((arg >> 8) & 1) != 0;
                    break;
                case Esp32Abi.EventLightSleep:
                    LightSleeping = arg != 0;
                    if (LightSleeping) LightSleeps++;
                    break;
            }
        }
    }
}
