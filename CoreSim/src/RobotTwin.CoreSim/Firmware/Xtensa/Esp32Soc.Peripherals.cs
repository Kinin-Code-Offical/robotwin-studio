namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    public sealed partial class Esp32Soc
    {
        // UART0

        // DPORT: the APP_CPU's reset, clock and boot address
        private const uint AppCpuCtrlA = 0x3FF0002C, AppCpuCtrlB = 0x3FF00030, AppCpuCtrlD = 0x3FF00038;

        /// <summary>The interrupt matrix: each core's CPU interrupt for each of the 69 peripheral sources (-1: none).</summary>
        private readonly int[,] _interruptMap = NewInterruptMap();

        private static int[,] NewInterruptMap()
        {
            var map = new int[2, 69];
            for (int cpu = 0; cpu < 2; cpu++)
                for (int s = 0; s < 69; s++)
                    map[cpu, s] = -1;
            return map;
        }

        /// <summary>
        /// CPU interrupts the matrix cannot drive (the core's own: the CCOMPARE timers 6/15/16, the software interrupts 7/29,
        /// profiling 11). IDF parks unused sources on 6 to disconnect them.
        /// </summary>
        private const uint InternalInterrupts = (1u << 6) | (1u << 7) | (1u << 11) | (1u << 15) | (1u << 16) | (1u << 29);

        /// <summary>Edge-triggered CPU interrupts: a rising source latches them until INTCLEAR; every other line is a level.</summary>
        private const uint EdgeInterrupts = (1u << 10) | (1u << 22) | (1u << 28) | (1u << 30);

        // The interrupt matrix's map registers, one word per source for each core.
        private const uint ProIntrMap = 0x3FF00104, AppIntrMap = 0x3FF00218;

        // DPORT_CPU_INTR_FROM_CPU_0..3: the four cross-core (and own-core) interrupt sources 24..27 software sets and clears.
        private const uint FromCpuIntr = 0x3FF000DC;
        private const int FromCpuSource = 24;

        /// <summary>Which of the 69 peripheral sources hold their interrupt line up now.</summary>
        private readonly bool[] _sourceLevel = new bool[69];

        /// <summary>When set, every routing the firmware makes (core, source, CPU interrupt, the PC that made it): for bring-up.</summary>
        public System.Collections.Generic.List<(int Cpu, int Source, int Interrupt, uint Pc)>? RouteLog { get; set; }

        private void RouteInterrupt(int cpu, int source, int cpuInterrupt)
        {
            if (cpu < 0 || cpu > 1 || source < 0 || source >= 69) return;
            RouteLog?.Add((cpu, source, cpuInterrupt, _running?.Pc ?? 0));
            _interruptMap[cpu, source] = cpuInterrupt is >= 0 and < 32 ? cpuInterrupt : -1;
            UpdateInterruptLines();
        }

        /// <summary>
        /// UART0's baud rate as the firmware set it: its clock (APB, or the 1 MHz REF_TICK when CONF0's TICK_REF_ALWAYS_ON is
        /// clear) over CLKDIV's divider (integer part and sixteenths); 0 before the driver sets one.
        /// </summary>
        public double Uart0Baud => UartBaud(0);

        /// <summary>UART <paramref name="port"/>'s baud rate as the firmware set it (see <see cref="Uart0Baud"/>).</summary>
        public double UartBaud(int port)
        {
            uint b = UartBase[Math.Clamp(port, 0, 2)];
            uint clkdiv = Reg(b + 0x14);
            double divider = (clkdiv & 0xFFFFF) + ((clkdiv >> 20) & 0xF) / 16.0;
            if (divider < 1) return 0;
            double clock = (Reg(b + 0x20) & (1u << 27)) != 0 ? ApbHz : 1e6;
            return clock / divider;
        }

        /// <summary>Raises peripheral interrupt <paramref name="source"/> once (an edge) on whichever core and CPU interrupt the matrix routes it to.</summary>
        public void RaisePeripheral(int source)
        {
            if (source < 0 || source >= 69) return;
            for (int cpu = 0; cpu < 2; cpu++)
            {
                int line = _interruptMap[cpu, source];
                if (line >= 0 && (InternalInterrupts & (1u << line)) == 0) Core(cpu).RaiseInterrupt(line);
            }
        }

        /// <summary>
        /// Holds (or lets go of) peripheral source <paramref name="source"/>'s interrupt line, as a peripheral's status does on
        /// the chip: a level CPU interrupt it routes to stays pending while any of its sources hold it.
        /// </summary>
        public void SetPeripheralLevel(int source, bool asserted)
        {
            if (source < 0 || source >= 69 || _sourceLevel[source] == asserted) return;
            _sourceLevel[source] = asserted;
            if (asserted)
            {
                for (int cpu = 0; cpu < 2; cpu++)
                {
                    int line = _interruptMap[cpu, source];
                    if (line >= 0 && (EdgeInterrupts & (1u << line)) != 0) Core(cpu).RaiseInterrupt(line);
                }
            }

            UpdateInterruptLines();
        }

        /// <summary>The CPU interrupt the matrix routes peripheral source <paramref name="source"/> to on core <paramref name="cpu"/> (-1: none).</summary>
        public int InterruptRoute(int cpu, int source) => cpu is 0 or 1 && source >= 0 && source < 69 ? _interruptMap[cpu, source] : -1;

        /// <summary>The 69 peripheral interrupt sources (ESP-IDF's ETS_*_INTR_SOURCE, soc/esp32 periph_defs.h).</summary>
        private static readonly string[] SourceNames =
        {
            "WIFI_MAC", "WIFI_NMI", "WIFI_BB", "BT_MAC", "BT_BB", "BT_BB_NMI", "RWBT", "RWBLE", "RWBT_NMI", "RWBLE_NMI",
            "SLC0", "SLC1", "UHCI0", "UHCI1", "TG0_T0", "TG0_T1", "TG0_WDT", "TG0_LACT", "TG1_T0", "TG1_T1",
            "TG1_WDT", "TG1_LACT", "GPIO", "GPIO_NMI", "FROM_CPU0", "FROM_CPU1", "FROM_CPU2", "FROM_CPU3", "SPI0", "SPI1",
            "SPI2", "SPI3", "I2S0", "I2S1", "UART0", "UART1", "UART2", "SDIO_HOST", "ETH_MAC", "PWM0",
            "PWM1", "PWM2", "PWM3", "LEDC", "EFUSE", "TWAI", "RTC_CORE", "RMT", "PCNT", "I2C_EXT0",
            "I2C_EXT1", "RSA", "SPI1_DMA", "SPI2_DMA", "SPI3_DMA", "WDT", "TIMER1", "TIMER2", "TG0_T0_EDGE", "TG0_T1_EDGE",
            "TG0_WDT_EDGE", "TG0_LACT_EDGE", "TG1_T0_EDGE", "TG1_T1_EDGE", "TG1_WDT_EDGE", "TG1_LACT_EDGE", "MMU_IA", "MPU_IA", "CACHE_IA",
        };

        /// <summary>
        /// [unified-timeline] What CPU interrupt <paramref name="line"/> on core <paramref name="cpu"/> is: the core's own
        /// (CCOMPARE0 the RTOS tick, CCOMPARE1/2, the software interrupts, profiling), else the peripheral sources the
        /// matrix routes to it, those holding their line up first ("TG0_T0", "GPIO", "UART0" …).
        /// </summary>
        public string InterruptName(int cpu, int line)
        {
            switch (line)
            {
                case 6: return "CCOMPARE0";
                case 15: return "CCOMPARE1";
                case 16: return "CCOMPARE2";
                case 7: return "SOFT0";
                case 29: return "SOFT1";
                case 11: return "PROFILING";
            }

            if (cpu is not (0 or 1)) return "INT" + line;
            var held = new System.Collections.Generic.List<string>();
            var routed = new System.Collections.Generic.List<string>();
            for (int s = 0; s < 69; s++)
            {
                if (_interruptMap[cpu, s] != line) continue;
                (_sourceLevel[s] ? held : routed).Add(SourceNames[s]);
            }

            var names = held.Count > 0 ? held : routed;
            return names.Count == 0 ? "INT" + line : names.Count <= 3 ? string.Join("+", names) : string.Join("+", names.GetRange(0, 3)) + "…";
        }

        /// <summary>Whether peripheral source <paramref name="source"/> holds its line up.</summary>
        public bool PeripheralLevel(int source) => source >= 0 && source < 69 && _sourceLevel[source];

        private XtensaCore Core(int cpu) => cpu == 0 ? Pro : App;

        /// <summary>Each core's level lines: the OR of the held sources the matrix routes to them.</summary>
        private void UpdateInterruptLines()
        {
            for (int cpu = 0; cpu < 2; cpu++)
            {
                uint lines = 0;
                for (int s = 0; s < 69; s++)
                    if (_sourceLevel[s] && _interruptMap[cpu, s] >= 0) lines |= 1u << _interruptMap[cpu, s];
                Core(cpu).ExternalLevels = lines & ~InternalInterrupts & ~EdgeInterrupts;
            }
        }

        /// <summary>Peripheral reads the chip models; false leaves the register file's value (and notes the register).</summary>
        /// <summary>
        /// [netsrv] The hardware random number generator (WDEV_RND_REG, 0x3FF75144; 0x60035144 over the AHB): each read a
        /// fresh 32-bit word, as esp_random() expects (lwIP draws its DNS ports and TCP sequence numbers from it, mbedTLS its
        /// entropy). xorshift64*, seeded per chip, so a run repeats exactly; it read 0 before, and lwIP's DNS spun for ever
        /// looking for a random port above 1023.
        /// </summary>
        private const uint RngData = 0x3FF75144;
        private ulong _rng = 0x9E3779B97F4A7C15UL;

        /// <summary>[netsrv] Seeds the random number generator (the board's MAC, so two boards differ).</summary>
        public void SeedRandom(ulong seed) => _rng = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;

        private uint NextRandom()
        {
            _rng ^= _rng >> 12;
            _rng ^= _rng << 25;
            _rng ^= _rng >> 27;
            return (uint)((_rng * 0x2545F4914F6CDD1DUL) >> 32);
        }

        private bool ReadPeripheral(uint register, out uint value)
        {
            if (ReadFlashRegister(register, out value)) return true;
            if (ReadUartRegister(register, out value)) return true;
            if (ReadI2cRegister(register, out value)) return true;
            if (ReadSpiRegister(register, out value)) return true;
            if (ReadRmtRegister(register, out value)) return true;
            if (ReadPcntRegister(register, out value)) return true;
            if (ReadMcpwmRegister(register, out value)) return true;
            if (ReadRsaRegister(register, out value)) return true;   // [crypto]
            if (register == RngData)
            {
                value = NextRandom();   // [netsrv] WDEV_RND_REG: a new random word each read (esp_random)
                return true;
            }

            if (ReadTimerRegister(register, out value)) return true;
            if (ReadAdcRegister(register, out value)) return true;
            if (ReadTouchRegister(register, out value)) return true;
            if (ReadLedcRegister(register, out value)) return true;
            if (ReadEfuseRegister(register, out value)) return true;
            if (ReadGpioRegister(register, out value)) return true;
            if (register >= ProIntrMap && register < AppIntrMap + 69 * 4)
            {
                int cpu = register >= AppIntrMap ? 1 : 0;
                int source = (int)((register - (cpu == 0 ? ProIntrMap : AppIntrMap)) >> 2);
                value = _interruptMap[cpu, source] is int line and >= 0 ? (uint)line : 6;
                return true;
            }

            if (register >= FromCpuIntr && register < FromCpuIntr + 16)
            {
                value = _sourceLevel[FromCpuSource + (int)((register - FromCpuIntr) >> 2)] ? 1u : 0u;
                return true;
            }

            if (register >= 0x3FF000EC && register < 0x3FF00104)
            {
                // DPORT_PRO/APP_INTR_STATUS_0–2: the 69 sources' raw levels, 32 a word (the high-priority handlers read
                // them to tell which source raised a shared interrupt: the interrupt watchdog, a cache error …)
                int word = (int)((register - 0x3FF000EC) >> 2) % 3;
                uint bits = 0;
                for (int i = 0; i < 32 && 32 * word + i < 69; i++)
                    if (_sourceLevel[32 * word + i]) bits |= 1u << i;
                value = bits;
                return true;
            }

            if (register == 0x3FF003F0 || register == 0x3FF00418)
            {
                // DPORT_PRO/APP_DCACHE_DBUG0: the cache state (bits 7..18) is 1, idle, so disabling it completes at once
                value = 1u << 7;
                return true;
            }

            if (register == 0x3FF4800C)
            {
                // RTC_CNTL_TIME_UPDATE: the latched RTC time is always valid (bit 30)
                _registers.TryGetValue(register, out value);
                value |= 1u << 30;
                return true;
            }

            if (register == 0x3FF48010 || register == 0x3FF48014)
            {
                // RTC_CNTL_TIME0/1: the RTC slow clock's 48-bit count (the 150 kHz RC oscillator), from chip time
                ulong rtc = RtcTicks;
                value = register == 0x3FF48010 ? (uint)rtc : (uint)(rtc >> 32) & 0xFFFF;
                return true;
            }

            if (register == 0x3FF5F068 || register == 0x3FF60068)
            {
                // Timer group's RTC slow-clock calibration: always ready (bit 15)
                _registers.TryGetValue(register, out value);
                value |= 1u << 15;
                return true;
            }

            if (register == 0x3FF5F06C || register == 0x3FF6006C)
            {
                // ... and its result: XTAL (40 MHz) cycles during the requested cycles of the slow clock (150 kHz) or, CLK_SEL 1,
                // of the 8 MHz oscillator's 256th, from bit 7
                _registers.TryGetValue(register - 4, out uint config);
                uint slowCycles = (config >> 16) & 0x7FFF;
                value = (uint)(slowCycles * 40e6 / ((config >> 13 & 3) == 1 ? FastOscillatorHz / 256 : 150e3)) << 7;
                return true;
            }

            switch (register)
            {
                case AppCpuCtrlA:
                case AppCpuCtrlB:
                case AppCpuCtrlD:
                    _registers.TryGetValue(register, out value);
                    return true;
            }

            value = 0;
            return false;
        }

        /// <summary>Peripheral writes the chip models; false when nothing does yet (the register is noted).</summary>
        private bool WritePeripheral(uint register, uint value)
        {
            if (WriteFlashRegister(register, value)) return true;
            if (WriteUartRegister(register, value)) return true;
            if (WriteI2cRegister(register, value)) return true;
            if (WriteSpiRegister(register, value)) return true;
            if (WriteRmtRegister(register, value)) return true;
            if (WritePcntRegister(register, value)) return true;
            if (WriteMcpwmRegister(register, value)) return true;
            if (WriteCryptoRegister(register, value)) return true;   // [crypto] SHA and AES (Esp32Soc.Crypto.cs)
            if (WriteRsaRegister(register, value)) return true;   // [crypto] the RSA accelerator (Esp32Soc.Rsa.cs)
            WriteSleepRegister(register, value);
            WriteTouchRegister(register, value);
            if (WriteTimerRegister(register, value)) return true;
            if (WriteAdcRegister(register, value)) return true;
            if (WriteLedcRegister(register, value)) return true;
            if (WriteEfuseRegister(register, value)) return true;
            if (WriteGpioRegister(register, value)) return true;
            if (register == 0x3FF48000 && (value & 1u << 31) != 0)
            {
                // RTC_CNTL_OPTIONS0 SW_SYS_RST: the whole chip resets
                RequestRestart(12);
                return true;
            }

            if (register >= ProIntrMap && register < AppIntrMap + 69 * 4)
            {
                int cpu = register >= AppIntrMap ? 1 : 0;
                RouteInterrupt(cpu, (int)((register - (cpu == 0 ? ProIntrMap : AppIntrMap)) >> 2), (int)(value & 0x1F));
                return true;
            }

            if (register >= FromCpuIntr && register < FromCpuIntr + 16)
            {
                SetPeripheralLevel(FromCpuSource + (int)((register - FromCpuIntr) >> 2), (value & 1) != 0);
                return true;
            }

            switch (register)
            {
                case AppCpuCtrlB:
                case AppCpuCtrlD:
                    return true;
                case AppCpuCtrlA:
                    // Bit 0 holds the APP_CPU in reset; clearing it starts the core at the boot address.
                    if ((value & 1) == 0 && !AppRunning)
                    {
                        _registers.TryGetValue(AppCpuCtrlD, out uint boot);
                        App.Reset(boot != 0 ? boot : 0x40000400);
                        AppRunning = true;
                    }
                    else if ((value & 1) != 0)
                    {
                        AppRunning = false;
                    }

                    return true;
            }

            return false;
        }
    }
}
