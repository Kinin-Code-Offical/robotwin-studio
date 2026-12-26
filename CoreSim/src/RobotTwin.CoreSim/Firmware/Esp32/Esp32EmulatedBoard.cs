using System;
using System.Collections.Generic;
using System.Globalization;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Firmware.Xtensa;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [esp32hw] An ESP32 board running its firmware as built for the real chip (the hardware-compatible mode's
    /// <c>.elf</c> and merged flash image) on RobotWin's own Xtensa emulator (<see cref="Esp32Soc"/>), in lockstep with the
    /// circuit. Power behaves as fast mode's board (brown-out detector at 2.43 V, EN), each slice runs the chip for the
    /// slice's time at the clock the firmware set, the pads' inputs are sampled from the board's pins first and their
    /// drive (levels, the LEDC's PWM, pulls, open drain) is applied to the pins after, and UART0's output goes to the
    /// serial monitor. A restart the firmware asks for (esp_restart, a panic's reboot) starts the chip again with the ROM
    /// reporting a software reset, as on the real chip.
    /// </summary>
    public sealed class Esp32EmulatedBoard : IEsp32Board
    {
        private sealed class Pad
        {
            public DigitalPin? Pin;
            public Esp32PadAux? Aux;
            public double AppliedFrequency = double.NaN, AppliedDuty = double.NaN;
            public int SleepPull;   // [uyku-uyandirma] the pull held in deep sleep: 1 up, -1 down
        }

        private readonly byte[] _elf;
        private readonly byte[]? _flashImage;

        /// <summary>
        /// [nvs] The flash as the firmware left it (its NVS, its file system, an OTA image): what the next boot starts from.
        /// The chip's flash is not erased by a reset, a watchdog, deep sleep or a power cut; every boot loaded the build's
        /// image again, so a counter in Preferences never got past 1 and a file written before ESP.restart() was gone.
        /// </summary>
        private byte[]? _flashKept;

        /// <summary>[nvs] The Wi-Fi driver's NVS (the saved networks), which the emulator serves instead of the closed driver.</summary>
        private readonly RobotTwin.CoreSim.Firmware.Xtensa.WifiDriverNvs _wifiNvs = new RobotTwin.CoreSim.Firmware.Xtensa.WifiDriverNvs();

        /// <summary>[nvs] The flash's contents now (the running chip's, else what it left): null before the first boot.</summary>
        public byte[]? FlashContents => _soc?.Flash ?? _flashKept;

        /// <summary>[nvs] The build's whole flash image (bootloader, partition table, program), or null (an ELF alone).</summary>
        public byte[]? BuildImage => _flashImage;

        /// <summary>[nvs] The Wi-Fi driver's saved networks.</summary>
        public RobotTwin.CoreSim.Firmware.Xtensa.WifiDriverNvs WifiNvs => _wifiNvs;

        /// <summary>[nvs] The flash the next boot starts from (an earlier run's, see <see cref="Esp32FlashKeeping"/>).</summary>
        public void KeepFlash(byte[] contents) => _flashKept = contents;
        private readonly Func<double>? _supply;
        private readonly Esp32ChipLoad? _chip;
        private readonly Pad[] _pads = new Pad[Esp32Gpio.Count];
        private readonly double _runCurrent;

        private Esp32Soc? _soc;
        private double _bootTime;
        private readonly int[] _uartSent = new int[3];
        private double _vdd = 3.3;
        private bool _enHigh = true, _resetRequested, _everRan, _disposed;
        private double _minVddWhileOff = double.PositiveInfinity;

        // Deep sleep: RTC memory kept for the wake, when the timer wakes the chip, the EXT0 pad and level.
        private byte[]? _rtcKept;
        private double _rtcZero;   // [rtc-saati] when the RTC's counter started: the last power-on
        private double _wakeAt = double.NaN;
        private Esp32SleepWake _sleepWake = new Esp32SleepWake();   // [uyku-uyandirma]

        /// <param name="elf">The application ELF the hardware build made (its segments and its ROM symbols).</param>
        /// <param name="flashImage">The merged flash image (bootloader, partition table, application), when there is one.</param>
        public Esp32EmulatedBoard(byte[] elf, byte[]? flashImage, CompiledCircuit circuit, string boardRefDes, Func<double>? supplyVoltage = null,
            Esp32Options? options = null)
        {
            _elf = elf ?? throw new ArgumentNullException(nameof(elf));
            EspIdfProject.Check(elf);   // [esp-elf] said now, not in the step the board gets its power in
            _flashImage = flashImage;
            if (circuit == null) throw new ArgumentNullException(nameof(circuit));
            BoardRefDes = boardRefDes ?? throw new ArgumentNullException(nameof(boardRefDes));
            _supply = supplyVoltage;
            Options = options ?? new Esp32Options();
            _chip = circuit.Device<Esp32ChipLoad>(boardRefDes + ".CHIP");
            Spi.Warning += m => Note(m.Under("SPI: ", "SPI: "), true);
            _runCurrent = !double.IsNaN(Options.RunCurrent) ? Options.RunCurrent : _chip?.Current ?? 0.08;
            for (int g = 0; g < _pads.Length; g++)
            {
                var pad = new Pad();
                string? name = Esp32Gpio.PinName(g);
                if (name != null && !Esp32Gpio.IsFlashPin(g))
                {
                    pad.Pin = circuit.Device<DigitalPin>(boardRefDes + "." + name);
                    pad.Aux = circuit.Device<Esp32PadAux>(boardRefDes + "." + name + ".AUX");
                    if (pad.Pin != null) pad.Pin.RecordEdges = true;   // [edges] every crossing between the board's looks
                }

                _pads[g] = pad;
            }
        }

        public string BoardRefDes { get; }

        // ---- [uart-pins] the UARTs on their pads: bytes out on the TX pad bit by bit, frames on the RX pad decoded

        private readonly Industrial.UartLine?[] _uart = new Industrial.UartLine?[3];
        private readonly int[] _uartTx = { -1, -1, -1 }, _uartRx = { -1, -1, -1 };
        private long _uartGeneration = -1;

        /// <summary>Which pads the UARTs use now (the matrix or the IO_MUX, as the firmware set them), their rates and frames.</summary>
        private void RouteUarts()
        {
            if (_soc == null) return;
            bool changed = _soc.PadGeneration != _uartGeneration;
            _uartGeneration = _soc.PadGeneration;
            for (int port = 0; port < 3; port++)
            {
                if (changed)
                {
                    int tx = _soc.UartTxPad(port), rx = _soc.UartRxPad(port);
                    if (tx != _uartTx[port] || rx != _uartRx[port])
                    {
                        if (_uartTx[port] >= 0 && _pads[_uartTx[port]].Pin is { } old) old.ClearSchedule();
                        _uartTx[port] = tx;
                        _uartRx[port] = rx;
                        var txPin = tx >= 0 ? _pads[tx].Pin : null;
                        _uart[port] = txPin != null || (rx >= 0 && _pads[rx].Pin != null)
                            ? new Industrial.UartLine(null, txPin, Math.Max(300, _soc.UartBaud(port)), _soc.UartFormat(port))
                            : null;
                        _appliedGeneration = -1;   // the pads' drive again: a pad the UART left goes back to its GPIO
                    }
                }

                if (_uart[port] is { } line)
                {
                    double baud = _soc.UartBaud(port);
                    if (baud > 0) line.Baud = baud;
                    line.Format = _soc.UartFormat(port);
                }
            }
        }

        private void OnUartTx(int port, byte value, double seconds)
        {
            if (_uartGeneration != _soc?.PadGeneration) RouteUarts();
            if (port < 0 || port > 2 || _uart[port] is not { Tx: not null } line) return;
            line.Send(new[] { value }, _bootTime + seconds);
        }

        /// <summary>The frames the RX pads finished by <paramref name="now"/> (the circuit's time), into the UARTs at their times.</summary>
        private void ReceiveUarts(double now)
        {
            if (_soc == null) return;
            for (int port = 0; port < 3; port++)
            {
                if (_uartRx[port] < 0 || _uart[port] is not { } line) continue;
                foreach (var (value, time, _, _) in line.Receive(now)) _soc.UartReceive(port, value, time - _bootTime);
            }
        }

        private void ReleaseUarts()
        {
            for (int port = 0; port < 3; port++)
            {
                if (_uartTx[port] >= 0 && _pads[_uartTx[port]].Pin is { } pin) pin.ClearSchedule();
                _uart[port] = null;
                _uartTx[port] = _uartRx[port] = -1;
            }

            _uartGeneration = -1;
        }

        private HeardSignals? _heard;

        public void AttachSignal(int gpio, ISignalsBoard chip, Func<bool> reaches) =>
            (_heard ??= new HeardSignals(Spi, I2c, (pad, high) => _soc?.TakePadLevel(pad, high))).Add(gpio, chip, reaches);

        /// <summary>
        /// [edges] The crossings the circuit recorded on the pads since the last look, in the chip's seconds and time order: the
        /// pads something outside drives (a pad the chip drives, or its own PWM, is its own business and is dropped).
        /// </summary>
        private List<(double Seconds, int Pad, bool Level)>? TakePadEdges()
        {
            List<(double, int, bool)>? list = null;
            for (int g = 0; g < _pads.Length; g++)
            {
                if (_pads[g].Pin is not { } pin) continue;
                var edges = pin.TakeEdges();
                for (int port = 0; port < 3; port++)
                {
                    // [uart-pins] a UART's receiver sees every edge of its RX pad
                    if (_uartRx[port] == g && _uart[port] is { } line)
                    {
                        foreach (var (time, level) in edges) line.Feed(time, level);
                    }
                }

                if (edges.Count == 0 || pin.Mode == PinMode.OutputLow || pin.Mode == PinMode.OutputHigh || pin.PwmActive) continue;
                list ??= new List<(double, int, bool)>();
                foreach (var (time, level) in edges) list.Add((time - _bootTime, g, level));
            }

            if (list != null && list.Count > 1) list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            return list;
        }
        public Esp32Options Options { get; }
        public Esp32BoardState State { get; private set; } = Esp32BoardState.Off;
        public int BootCount { get; private set; }
        public bool InBrownOut { get; private set; }
        public double SerialBaud => State == Esp32BoardState.Running && _soc != null ? _soc.Uart0Baud : 0;

        /// <summary>How many times a watchdog reset the chip.</summary>
        public int WatchdogResets { get; private set; }

        /// <summary>The emulated chip of the current run (null while the board is off): its registers, cores and peripherals.</summary>
        public Esp32Soc? Chip => _soc;

        /// <summary>The world's Wi-Fi (the radio medium for this board's node); each boot's chip joins it with its own lwIP.</summary>
        public IEsp32WifiNetwork? Wifi { get; set; }

        /// <summary>The world time the chip's clock started from (its seconds plus this are the world's).</summary>
        public double ChipTimeOrigin => _bootTime;

        /// <summary>Why the chip stopped for good in this run (an instruction or ROM function the emulator lacks …), or null.</summary>
        public string? Halted { get; private set; }

        public I2cBus I2c { get; } = new I2cBus();
        public I2cBus I2c1 { get; } = new I2cBus();
        public SpiBus Spi { get; } = new SpiBus();

        public event Action<string>? SerialOutput;
        public event Action<string>? Log;
        public event Action<Told, bool>? Noted;

        /// <inheritdoc/>
        public event Action<double, int, bool>? PinChanged;

        /// <inheritdoc/>
        public event Action<double, double, string, int>? InterruptHandled;

        /// <summary>Text per UART (0 Serial, 1 Serial1, 2 Serial2) during the last slice.</summary>
        public event Action<int, string>? SerialPortOutput;

        public void Reset() => _resetRequested = true;

        private readonly int[] _touch = NewTouch();

        private static int[] NewTouch()
        {
            var touch = new int[Esp32Gpio.Count];
            for (int i = 0; i < touch.Length; i++) touch[i] = 75;
            return touch;
        }

        /// <summary>What a touch pad's measurement gives (untouched ≈ 70–80, touched &lt; 20), as in the fast mode.</summary>
        /// <summary>[neopixel] The WS2812B strips wired to the board's GPIOs.</summary>
        public System.Collections.Generic.List<(int Gpio, Devices.Ws2812Load Strip)> LedStrips { get; } = new System.Collections.Generic.List<(int, Devices.Ws2812Load)>();

        public void AttachLedStrip(int gpio, Devices.Ws2812Load strip) => LedStrips.Add((gpio, strip ?? throw new ArgumentNullException(nameof(strip))));

        public void SetTouchValue(int gpio, int value)
        {
            if (gpio < 0 || gpio >= _touch.Length) throw new ArgumentOutOfRangeException(nameof(gpio));
            _touch[gpio] = value;
        }

        public void OnSubstep(double time)
        {
            // Inputs are sampled at each slice's start; the chip runs a whole slice at a time.
        }

        public void SendSerial(string text, int port = 0)
        {
            if (string.IsNullOrEmpty(text)) return;
            // The UART's RX line: the bytes arrive at its baud rate while the chip runs (lost while it is off, as on a board)
            if (port >= 0 && port <= 2) _soc?.SendToUart(port, System.Text.Encoding.UTF8.GetBytes(text));
        }

        private bool _brownOutDetector = true;

        public void Advance(double dt, double now)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(Esp32EmulatedBoard));
            double end = now + dt;
            bool burnt = _chip is { IsFailed: true };   // [cip-besleme]
            double vdd = burnt ? 0 : _supply != null ? _supply() : _chip != null ? _chip.SupplyVoltage : 3.3;
            if (double.IsNaN(vdd)) vdd = 0;
            double en = _chip != null && !double.IsNaN(_chip.EnableVoltage) ? _chip.EnableVoltage : vdd;
            _vdd = vdd > 0.5 ? vdd : 3.3;
            // [sde-yazmac] RTC_CNTL_BROWN_OUT_REG's enable bit: a sketch that clears it runs on down to the chip's lowest supply
            if (vdd < Esp32CoSimulation.BrownOutVoltage && State == Esp32BoardState.Running && _soc != null) _brownOutDetector = (_soc.Read32(0x3FF480D4) & (1u << 30)) != 0;
            else if (vdd >= Esp32CoSimulation.BrownOutReleaseVoltage && State == Esp32BoardState.Running) _brownOutDetector = true;
            bool powerOk = InBrownOut ? vdd >= Esp32CoSimulation.BrownOutReleaseVoltage : vdd >= (_brownOutDetector ? Esp32CoSimulation.BrownOutVoltage : Esp32CoSimulation.LeastSupplyVoltage);
            if (State == Esp32BoardState.Off && !InBrownOut && !_everRan) powerOk = vdd >= Esp32CoSimulation.BrownOutReleaseVoltage;
            _enHigh = _enHigh ? en > 0.25 * vdd : en > 0.75 * vdd;
            if (State == Esp32BoardState.Off) _minVddWhileOff = Math.Min(_minVddWhileOff, vdd);

            if (!powerOk || !_enHigh)
            {
                if (State != Esp32BoardState.Off)
                {
                    if (!powerOk && vdd > 1.8 && _brownOutDetector) Emit("\r\nBrownout detector was triggered\r\n\r\n");
                    if (powerOk) Note(("EN pini düşük tutuldu (sıfırlama)", "EN pin held low (reset)"));
                    else if (burnt) Note(("çip yandı, program durdu", "the chip burnt out, its program stopped"), true);
                    else Note((FormattableString.Invariant($"besleme düştü (brown-out): {vdd:F2} V"), FormattableString.Invariant($"supply dropped (brown-out): {vdd:F2} V")), true);
                    Shutdown();
                    _minVddWhileOff = vdd;
                }

                InBrownOut = !powerOk;
            }
            else if (State == Esp32BoardState.Off && Halted == null)
            {
                // A dip the brown-out detector caught is a brown-out reset; a real power cycle is power-on.
                Boot(now, InBrownOut && _minVddWhileOff > 1.0 && _brownOutDetector ? 15 : 1);
                _brownOutDetector = true;
                InBrownOut = false;
            }
            else if (_resetRequested)
            {
                Halted = null;
                _rtcKept = null;
                Boot(now, 1);
            }
            else if (State == Esp32BoardState.DeepSleep)
            {
                // The RTC timer, or the EXT0 pad reaching its level (the pad keeps its own Schmitt-free reading here).
                bool timer = !double.IsNaN(_wakeAt) && now >= _wakeAt;
                int cause = _sleepWake.Cause(timer, g => _pads[g].Pin is { } pin && pin.Voltage > 0.5 * _vdd, g => _touch[g]);
                if (cause != 0) Boot(now, 5, cause);
            }

            _resetRequested = false;

            if (State == Esp32BoardState.Running && _soc != null)
            {
                _soc.PadSupply = _vdd;
                RouteUarts();
                _soc.SamplePads();
                ReceiveUarts(now);
                // The chip runs until its own clock reaches the slice's end (the clock the firmware set: a few passes when it
                // switches frequency within the slice).
                double target = end - _bootTime;
                for (int pass = 0; pass < 8 && _soc.Seconds < target && !Stopped(_soc); pass++)
                    _soc.Run((long)Math.Ceiling((target - _soc.Seconds) * _soc.CpuHz));
                FlushUart();
                if (_soc.RestartRequested)
                {
                    int reason = _soc.RestartReason;
                    if (reason == 12)
                    {
                        Note(("yazılım yeniden başlattı (esp_restart)", "the firmware restarted (esp_restart)"));
                    }
                    else
                    {
                        Note(("bekçi (watchdog) kartı sıfırladı", "a watchdog reset the board"), true);
                        WatchdogResets++;
                    }

                    _rtcKept = _soc.SaveRtcMemory();
                    Boot(end, reason);
                }
                else if (_soc.DeepSleepRequested)
                {
                    // Into deep sleep: the RTC memory is kept, the rest powers down until the timer or EXT0 wakes it.
                    _rtcKept = _soc.SaveRtcMemory();
                    _wakeAt = _soc.WakeAfterSeconds is { } after ? end + after : double.NaN;
                    _sleepWake = _soc.SleepWake;
                    for (int g = 0; g < _pads.Length; g++)
                    {
                        if (_pads[g].Pin == null || !_sleepWake.KeepsPull(g)) { _pads[g].SleepPull = 0; continue; }
                        var held = _soc.PadDrive(g);
                        _pads[g].SleepPull = held.PullUp ? 1 : held.PullDown ? -1 : 0;
                    }

                    Note(_soc.WakeAfterSeconds is { } s
                        ? (FormattableString.Invariant($"derin uyku: {s * 1e6:F0} µs"), FormattableString.Invariant($"deep sleep: {s * 1e6:F0} µs"))
                        : ("derin uyku (zamanlayıcıyla uyanma yok)", "deep sleep (no timer wake-up)"));
                    Shutdown();
                    State = Esp32BoardState.DeepSleep;
                }
                else if (_soc.Stopped != null || _soc.Pro.AtBreak)
                {
                    Halted = _soc.Stopped ?? $"çekirdek durdu @0x{_soc.Pro.Pc:X8}";
                    Note(("Emülatör durdu: " + Halted, "The emulator stopped: " + (_soc.StoppedEnglish ?? $"the core stopped @0x{_soc.Pro.Pc:X8}")), true);
                    Shutdown();
                }
            }

            ApplyPins(now);
            UpdateChipCurrent();
        }

        private static bool Stopped(Esp32Soc soc) => soc.Stopped != null || soc.Pro.AtBreak || soc.RestartRequested;

        private void Boot(double time, int romResetReason, int wakeCause = 0)
        {
            Shutdown();
            var soc = new Esp32Soc { RomResetReason = romResetReason, PadSupply = _vdd, DriverNvs = _wifiNvs };
            soc.Load(_elf);
            if (_flashKept != null) soc.LoadFlash(_flashKept);   // [nvs] what the firmware wrote stays
            else if (_flashImage != null) soc.LoadFlash(_flashImage);
            _wakeAt = double.NaN;
            var woken = _sleepWake;
            _sleepWake = new Esp32SleepWake();
            soc.PadVoltage = gpio => gpio >= 0 && gpio < _pads.Length && _pads[gpio].Pin is { } pin ? pin.Voltage : 0;
            soc.PadEdges = TakePadEdges;
            ReleaseUarts();
            soc.UartTx = OnUartTx;   // [uart-pins]
            soc.RmtFrame += (gpio, bytes) =>
            {
                // [neopixel] the frame reaches the strips whose DIN is on that pad (lit only while powered)
                foreach (var (g, strip) in LedStrips)
                    if (g == gpio)
                    {
                        strip.Receive(bytes, _vdd);   // [neopixel-vih] at the chip's IO level
                        if (strip.TakeWarning() is { } w) Note(w, true);
                    }
            };
            soc.TouchValue = gpio => gpio >= 0 && gpio < _touch.Length ? _touch[gpio] : 75;
            soc.I2cBuses[0] = I2c;    // Wire
            soc.I2cBuses[1] = I2c1;   // Wire1
            soc.Spi = Spi;
            soc.PadLevelChanged += (gpio, level) =>
            {
                Spi.PinChanged(gpio, level);   // CS pins frame SPI devices
                PinChanged?.Invoke(_bootTime + soc.Seconds, gpio, level);   // [unified-timeline]
            };

            // [unified-timeline] each core's interrupts, entry to return, named by what the matrix routes to them
            for (int cpu = 0; cpu < 2; cpu++)
            {
                int core = cpu;
                var open = new System.Collections.Generic.Stack<(double Start, string Name)>();
                (core == 0 ? soc.Pro : soc.App).InterruptTrace = (number, level, enter) =>
                {
                    if (InterruptHandled == null) return;
                    double now = _bootTime + soc.Seconds;
                    if (enter) open.Push((now, soc.InterruptName(core, number)));
                    else if (open.Count > 0)
                    {
                        var (start, what) = open.Pop();
                        InterruptHandled(start, now, what, core);
                    }
                };
            }
            if (Options.BootMessages)
                Emit("ets Jun  8 2016 00:22:57\r\n\r\nrst:" + RomResetText(romResetReason) + ",boot:0x13 (SPI_FAST_FLASH_BOOT)\r\n");
            _soc = soc;
            Array.Clear(_uartSent, 0, _uartSent.Length);
            // The ROM and the 2nd-stage bootloader (not emulated: the application is loaded straight away) take their time
            // before the application starts, so setup() comes when it does in the fast mode and on the chip.
            _bootTime = time + Math.Max(0.0, Options.BootDelay - Options.AppStartTime);
            // [rtc-saati] The RTC domain stays powered through deep sleep and every reset but a power-on's and a brown-out's.
            if (romResetReason == 1 || romResetReason == 15) _rtcZero = _bootTime;
            else
            {
                soc.RtcOrigin = _bootTime - _rtcZero;
                if (_rtcKept != null) soc.KeepRtc(_rtcKept, _elf, romResetReason == 5 ? wakeCause : 0, woken);
            }

            _rtcKept = null;
            if (Wifi != null)
            {
                Wifi.Reset(0);
                soc.WifiNetwork = Wifi;
                soc.WifiLog += m => Note(m);
            }

            // [netsrv] the hardware RNG, seeded from the board's MAC (two boards draw differently, a run repeats)
            var mac = Wifi?.Mac ?? soc.FactoryMac;
            ulong seed = 0x9E3779B97F4A7C15UL;
            foreach (byte b in mac) seed = (seed ^ b) * 0x100000001B3UL;
            soc.SeedRandom(seed ^ (ulong)romResetReason ^ (ulong)BootCount << 8);   // (and each start other numbers)
            State = Esp32BoardState.Running;
            BootCount++;
            _everRan = true;
        }

        private static string RomResetText(int reason)
        {
            switch (reason)
            {
                case 12: return "0xc (SW_CPU_RESET)";
                case 7: return "0x7 (TG0WDT_SYS_RESET)";
                case 8: return "0x8 (TG1WDT_SYS_RESET)";
                case 11: return "0xb (TGWDT_CPU_RESET)";
                case 5: return "0x5 (DEEPSLEEP_RESET)";
                case 15: return "0xf (RTCWDT_BROWN_OUT_RESET)";
                default: return "0x1 (POWERON_RESET)";
            }
        }

        private void Shutdown()
        {
            foreach (var slave in Spi.Slaves)
                if (slave.Selected) Spi.PinChanged(slave.Cs, true);   // the pins let go: chip selects float high
            if (_soc != null) FlushUart();
            if (_soc?.Flash is { } flash) _flashKept = flash;   // [nvs] the flash outlives the chip's power and resets
            ReleaseUarts();   // [uart-pins]
            _soc = null;
            State = Esp32BoardState.Off;
            foreach (var pad in _pads) Release(pad);
        }

        /// <summary>What the UARTs printed since the last slice: UART0 to the serial monitor, every port to <see cref="SerialPortOutput"/>.</summary>
        private void FlushUart()
        {
            if (_soc == null) return;
            for (int port = 0; port < 3; port++)
            {
                var uart = _soc.UartText(port);
                if (uart.Length <= _uartSent[port]) continue;
                string text = uart.ToString(_uartSent[port], uart.Length - _uartSent[port]);
                if (port == 0) Emit(text);
                SerialPortOutput?.Invoke(port, text);
                _uartSent[port] = uart.Length;
                if (_uartSent[port] > 1_000_000)
                {
                    uart.Clear();
                    _uartSent[port] = 0;
                }
            }
        }

        /// <summary>Each pad's drive onto its pin: a level, the LEDC's PWM, or released with its pulls.</summary>
        private long _appliedGeneration = -1;
        private Esp32Soc? _appliedSoc;

        private void ApplyPins(double now)
        {
            // Nothing the pads drive changed since the last slice (no register written, no LEDC update under way): the
            // circuit already has them. Recomputing all forty every slice was most of the emulator's cost.
            bool running = _soc != null && State == Esp32BoardState.Running;
            if (running && ReferenceEquals(_soc, _appliedSoc) && _soc!.PadGeneration == _appliedGeneration) return;
            _appliedSoc = running ? _soc : null;
            _appliedGeneration = running ? _soc!.PadGeneration : -1;
            for (int g = 0; g < _pads.Length; g++)
            {
                var pad = _pads[g];
                if (pad.Pin == null) continue;
                if (_soc == null || State != Esp32BoardState.Running)
                {
                    if (State != Esp32BoardState.DeepSleep || pad.SleepPull == 0)
                    {
                        Release(pad);
                    }
                    else
                    {
                        pad.Pin.Mode = pad.SleepPull > 0 ? PinMode.InputPullup : PinMode.Input;   // [uyku-uyandirma] the wake pad's pull stays
                        if (pad.Aux != null) pad.Aux.Pulldown = pad.SleepPull < 0;
                    }

                    continue;
                }

                if (g == _uartTx[0] || g == _uartTx[1] || g == _uartTx[2])
                {
                    // [uart-pins] the UART owns the pad: its frames are scheduled on it
                    StopPwm(pad);
                    if (pad.Aux != null) pad.Aux.DacEnabled = false;
                    continue;
                }

                var drive = _soc.PadDrive(g);
                var pin = pad.Pin;
                if (drive.IsDac)
                {
                    // The DAC drives the pad as an analog source (through the pad's auxiliary device, as in the fast mode).
                    StopPwm(pad);
                    pin.Mode = PinMode.Input;
                    if (pad.Aux != null)
                    {
                        pad.Aux.Pulldown = false;
                        pad.Aux.DacVoltage = drive.DacVolts;
                        pad.Aux.DacEnabled = true;
                    }

                    continue;
                }

                if (pad.Aux != null) pad.Aux.DacEnabled = false;
                if (drive.Driven && drive.IsPwm)
                {
                    if (pad.Aux != null) pad.Aux.Pulldown = false;
                    if (double.IsNaN(pad.AppliedDuty) || Math.Abs(pad.AppliedDuty - drive.PwmDuty) > 1e-12 || Math.Abs(pad.AppliedFrequency - drive.PwmFrequency) > 1e-9)
                    {
                        pin.Mode = PinMode.OutputLow;
                        pin.SetPwm(drive.PwmFrequency, drive.PwmDuty, now);
                        pad.AppliedDuty = drive.PwmDuty;
                        pad.AppliedFrequency = drive.PwmFrequency;
                    }

                    continue;
                }

                StopPwm(pad);
                if (drive.Driven)
                {
                    pin.Mode = drive.Level ? PinMode.OutputHigh : PinMode.OutputLow;
                    if (pad.Aux != null) pad.Aux.Pulldown = false;
                }
                else
                {
                    pin.Mode = drive.PullUp ? PinMode.InputPullup : PinMode.Input;
                    if (pad.Aux != null) pad.Aux.Pulldown = drive.PullDown && !drive.PullUp;
                }
            }
        }

        private static void StopPwm(Pad pad)
        {
            if (double.IsNaN(pad.AppliedDuty)) return;
            pad.Pin?.StopPwm();
            pad.AppliedDuty = pad.AppliedFrequency = double.NaN;
        }

        private static void Release(Pad pad)
        {
            if (pad.Pin == null) return;
            StopPwm(pad);
            pad.Pin.Mode = PinMode.Input;
            if (pad.Aux != null)
            {
                pad.Aux.Pulldown = false;
                pad.Aux.DacEnabled = false;
            }
        }

        private void UpdateChipCurrent()
        {
            if (_chip == null) return;
            // [radio-current] the radios' draw as the fast mode counts it, from the drivers' own state
            double radios = _soc == null ? 0 : (_soc.WifiRadioOn ? Options.WifiExtraCurrent : 0) + (_soc.BluetoothRadioOn ? Options.BtExtraCurrent : 0);
            _chip.Current = State == Esp32BoardState.Running ? (_soc != null && _soc.LightSleeping ? Options.LightSleepCurrent : _runCurrent + radios)
                : State == Esp32BoardState.DeepSleep ? Options.DeepSleepCurrent : Options.ResetCurrent;
        }

        private void Emit(string text)
        {
            if (!string.IsNullOrEmpty(text)) SerialOutput?.Invoke(text);
        }

        private void Note(Told said, bool warning = false)
        {
            Log?.Invoke(said.Turkish);
            Noted?.Invoke(said, warning);
        }

        public void Dispose()
        {
            if (_disposed) return;
            Shutdown();
            _disposed = true;
        }
    }
}
