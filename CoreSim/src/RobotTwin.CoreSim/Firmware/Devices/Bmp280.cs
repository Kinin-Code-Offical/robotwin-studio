using System;

namespace RobotTwin.CoreSim.Firmware.Devices
{
    /// <summary>
    /// Bosch BMP280 barometric pressure / temperature sensor on I²C (0x76/0x77) or SPI (4-wire, bit 7 of the register byte = read), by its
    /// data sheet (BST-BMP280-DS001, rev. 1.14): chip id 0x58 at 0xD0, soft reset 0xE0 (0xB6), status 0xF3, ctrl_meas 0xF4, config 0xF5, data
    /// 0xF7–0xFC, trimming 0x88–0x9F. Raw values are made so that the sheet's own compensation gives what is round the chip.
    /// [bmp-olcumu] A measurement takes its typical time (§3.8.1): forced mode makes one and sleeps, normal mode waits t_sb and makes the next;
    /// what the registers hold until it ends is the one before. The IIR filter (§3.3.3) runs over both values, the noise is Table 8's and 9's
    /// without it, and a burst read sees one measurement (§3.10). Not modelled: the ±1 hPa of offset, the drift, 3-wire SPI.
    /// </summary>
    public sealed class Bmp280 : ClockedSensor, II2cDevice, ISpiDevice, IPressureChip
    {
        // Datasheet example trimming values (section 3.12): a real part has its own; these are valid ones.
        private const ushort T1 = 27504;
        private const short T2 = 26435, T3 = -1000;
        private const ushort P1 = 36477;
        private const short P2 = -10685, P3 = 3024, P4 = 2855, P5 = 140, P6 = -7, P7 = 15500, P8 = -14600, P9 = 6000;

        private const byte CtrlMeas = 0xF4, Config = 0xF5, Press = 0xF7, Temp = 0xFA;
        private const int Skipped = 0x80000;   // what a value that is not measured reads
        private static readonly double[] StandbyMs = { 0.5, 62.5, 125, 250, 500, 1000, 2000, 4000 };
        private static readonly double[] NoisePa = { 3.3, 2.6, 2.1, 1.6, 1.3 };              // Table 8, filter off, ×1 … ×16
        private static readonly double[] NoiseC = { 0.005, 0.004, 0.003, 0.003, 0.002 };     // Table 9

        private readonly byte[] _reg = new byte[256];
        private int _pointer;
        private bool _pointerSet;
        private bool _spiFirst;
        private bool _spiRead;
        private int _spiWritePhase;
        private double _starts, _ends = double.PositiveInfinity;   // the measurement it is at, or waits for in its standby
        private int _next = -1;                                    // ctrl_meas written during a measurement: it holds when that one ends
        private double _filteredPa = double.NaN, _filteredC = double.NaN;
        private bool _burst;                                       // the data is being read
        private (int Pressure, int Temperature)? _shadow;

        public Bmp280(byte address = 0x76, int seed = 280) : base(seed)
        {
            Address = address;
            Reset();
        }

        public byte Address { get; }

        /// <summary>The pressure at its port (Pa) and its die's temperature (°C): what a measurement that ends now finds.</summary>
        public double Pressure { get; set; } = 101325;

        public double TemperatureC { get; set; } = 25;

        /// <summary>Number of completed measurements (forced or normal mode).</summary>
        public int Measurements { get; private set; }

        /// <summary>What it measured last, as a program compensates it (Pa; °C); NaN: that one was skipped.</summary>
        public PressureTold? Last { get; private set; }

        private bool _supplied = true;

        /// <summary>Without its supply the chip forgets its registers.</summary>
        public bool Supplied
        {
            get => _supplied;
            set
            {
                if (_supplied && !value)
                {
                    Reset();
                    Last = null;
                }

                _supplied = value;
            }
        }

        public void Reset()
        {
            Array.Clear(_reg, 0, _reg.Length);
            (_ends, _next, _filteredPa, _filteredC, _burst, _shadow) = (double.PositiveInfinity, -1, double.NaN, double.NaN, false, null);
            _reg[0xD0] = 0x58;
            void U16(int a, int v)
            {
                _reg[a] = (byte)(v & 0xFF);
                _reg[a + 1] = (byte)((v >> 8) & 0xFF);
            }

            U16(0x88, T1);
            U16(0x8A, T2);
            U16(0x8C, T3);
            U16(0x8E, P1);
            U16(0x90, P2);
            U16(0x92, P3);
            U16(0x94, P4);
            U16(0x96, P5);
            U16(0x98, P6);
            U16(0x9A, P7);
            U16(0x9C, P8);
            U16(0x9E, P9);
            Store((Skipped, Skipped));   // until the first measurement
        }

        // ------------------------------------------------------------------ I²C

        public bool Start(bool read)
        {
            if (!Powered) return false;
            Settle();
            if (!read) _pointerSet = false;
            return true;
        }

        public bool Write(byte value)
        {
            if (!_pointerSet)
            {
                _pointer = value;
                _pointerSet = true;
            }
            else WriteRegister(_pointer++, value);
            return true;
        }

        public byte Read(bool ack) => ReadRegister(_pointer++);

        public void Stop() => EndBurst();

        // ------------------------------------------------------------------ SPI

        public void Select(bool selected)
        {
            Settle();
            if (!selected) EndBurst();
            _spiFirst = selected;
            _spiWritePhase = 0;
        }

        public byte Transfer(byte mosi)
        {
            if (_spiFirst)
            {
                _spiFirst = false;
                _spiRead = (mosi & 0x80) != 0;
                _pointer = mosi | 0x80;   // SPI drops bit 7 of the register address
                return 0xFF;
            }

            if (_spiRead) return ReadRegister(_pointer++);
            // Writes alternate control byte / data byte.
            if (_spiWritePhase == 0) WriteRegister(_pointer, mosi);
            else _pointer = mosi | 0x80;
            _spiWritePhase ^= 1;
            return 0xFF;
        }

        // ------------------------------------------------------------------ registers

        private byte ReadRegister(int a)
        {
            a &= 0xFF;
            Settle();
            if (a >= Press && a < Temp + 3) _burst = true;
            if (a == 0xF3) return (byte)(Measuring ? 0x08 : 0);
            return _reg[a];
        }

        private void WriteRegister(int a, byte v)
        {
            a &= 0xFF;
            Settle();
            switch (a)
            {
                case 0xE0:
                    if (v == 0xB6) Reset();
                    return;
                case CtrlMeas:
                    if (Measuring)
                    {
                        if (_next < 0) _next = v;   // §3.6.4: it is carried out when the measurement has ended, and those after it are not
                        return;
                    }

                    Control(v, Now);
                    return;
                case Config:
                    if ((v & 0x1C) != (_reg[Config] & 0x1C)) _filteredPa = _filteredC = double.NaN;
                    _reg[Config] = (byte)(v & 0xFD);
                    return;
            }
        }

        // ------------------------------------------------------------------ measuring

        private int Mode => _reg[CtrlMeas] & 3;

        private bool Measuring => Now >= _starts && Now < _ends && !double.IsPositiveInfinity(_ends);

        /// <summary>Oversampling (0: skipped, 1, 2, 4, 8, 16) of three bits of ctrl_meas.</summary>
        private static int Samples(int bits) => bits == 0 ? 0 : 1 << Math.Min(4, bits - 1);

        private int PressureSamples => Samples((_reg[CtrlMeas] >> 2) & 7);
        private int TemperatureSamples => Samples((_reg[CtrlMeas] >> 5) & 7);
        private int Filter => 1 << Math.Min(4, (_reg[Config] >> 2) & 7);

        /// <summary>Typical time of a measurement (s): Table 13's 5.5 ms at ×1/×1 … 37.5 ms at ×16/×2.</summary>
        public double MeasurementTime => (1 + 2 * TemperatureSamples + (PressureSamples > 0 ? 2 * PressureSamples + 0.5 : 0)) * 1e-3;

        public double? ConversionEnds => double.IsPositiveInfinity(_ends) ? (double?)null : _ends;

        private void Control(byte v, double now)
        {
            _reg[CtrlMeas] = v;
            _starts = now;
            _ends = Mode == 0 ? double.PositiveInfinity : After(now, MeasurementTime);
        }

        /// <summary>Ends the measurements that are due, with the pressure and temperature it has now.</summary>
        public void Settle()
        {
            double now = Now;
            if (now < _ends || double.IsPositiveInfinity(_ends)) return;
            double period = StandbyMs[(_reg[Config] >> 5) & 7] * 1e-3 + MeasurementTime;
            if (Mode == 3 && now - _ends > 100 * period) _ends += Math.Floor((now - _ends) / period - 90) * period;   // not looked at for long: the filter's memory is shorter
            while (now >= _ends)
            {
                double ended = _ends;
                Measure(ended);
                if (_next >= 0)
                {
                    byte v = (byte)_next;
                    _next = -1;
                    Control(v, ended);
                }
                else if (Mode == 3)
                {
                    _starts = ended + StandbyMs[(_reg[Config] >> 5) & 7] * 1e-3;
                    _ends = After(_starts, MeasurementTime);
                }
                else Control((byte)(_reg[CtrlMeas] & 0xFC), ended);   // forced: back to sleep when done

                if (Clock != null) continue;
                if (Mode == 3) _ends = now;   // without a clock each look finds a new one
                break;
            }
        }

        private void Measure(double at)
        {
            Measurements++;
            int osrT = TemperatureSamples, osrP = PressureSamples, filter = Filter;
            double Filtered(double before, double now) => filter == 1 || double.IsNaN(before) ? now : (before * (filter - 1) + now) / filter;
            // a step of 16 bits and one more for each doubling, the 20 bits whole behind the filter; the sheet's noise has that step's in it
            int Cut(int osr) => filter > 1 ? 0 : 4 - (int)Math.Round(Math.Log(osr, 2));
            static double Sigma(double told, double step) => Math.Sqrt(Math.Max(0, told * told - step * step / 12));

            int adcT = Skipped, adcP = Skipped;
            double celsius = TemperatureC;
            if (osrT > 0)
            {
                int cut = Cut(osrT);
                _filteredC = Filtered(_filteredC, celsius + Sigma(NoiseC[(int)Math.Round(Math.Log(osrT, 2))], filter > 1 ? 0 : 0.005 / osrT) * Gauss());
                adcT = Rounded(InverseTemperature(_filteredC), cut);
            }

            if (osrP > 0)
            {
                int cut = Cut(osrP);
                _filteredPa = Filtered(_filteredPa, Pressure + Sigma(NoisePa[(int)Math.Round(Math.Log(osrP, 2))], filter > 1 ? 0 : 2.62 / osrP) * Gauss());
                adcP = Rounded(InversePressure(_filteredPa, TFine(osrT > 0 ? adcT : InverseTemperature(celsius))), cut);
            }

            if (_burst) _shadow = (adcP, adcT);
            else Store((adcP, adcT));
            Last = new PressureTold(at, osrP > 0 ? CompensatePressure(adcP, TFine(osrT > 0 ? adcT : InverseTemperature(celsius))) / 256.0 : double.NaN,
                osrT > 0 ? CompensateTemperature(adcT) / 100.0 : double.NaN, Pressure);
        }

        private static int Rounded(int raw, int cut) => Math.Min((1 << 20) - 1, (raw + ((1 << cut) >> 1)) >> cut << cut);

        private void EndBurst()
        {
            _burst = false;
            if (_shadow is { } held) Store(held);
            _shadow = null;
        }

        private void Store((int Pressure, int Temperature) adc)
        {
            foreach (var (msb, raw) in new[] { (Press, adc.Pressure), (Temp, adc.Temperature) })
            {
                _reg[msb] = (byte)(raw >> 12);
                _reg[msb + 1] = (byte)(raw >> 4);
                _reg[msb + 2] = (byte)((raw & 0xF) << 4);
            }
        }

        // ---- datasheet compensation (8.2, integer versions) and their inverses

        public static int TFine(int adcT)
        {
            // 64-bit so the inverse search can probe the whole 20-bit range without overflow;
            // identical to the datasheet's 32-bit code for real readings.
            long var1 = ((((long)adcT >> 3) - ((long)T1 << 1)) * T2) >> 11;
            long d = ((long)adcT >> 4) - T1;
            long var2 = (((d * d) >> 12) * T3) >> 14;
            return (int)(var1 + var2);
        }

        /// <summary>Temperature in 0.01 °C.</summary>
        public static int CompensateTemperature(int adcT) => (TFine(adcT) * 5 + 128) >> 8;

        /// <summary>Pressure in Pa as unsigned Q24.8 (divide by 256).</summary>
        public static uint CompensatePressure(int adcP, int tFine)
        {
            long var1 = (long)tFine - 128000;
            long var2 = var1 * var1 * P6;
            var2 += (var1 * P5) << 17;
            var2 += (long)P4 << 35;
            var1 = ((var1 * var1 * P3) >> 8) + ((var1 * P2) << 12);
            var1 = ((((long)1) << 47) + var1) * P1 >> 33;
            if (var1 == 0) return 0;
            long p = 1048576 - adcP;
            p = (((p << 31) - var2) * 3125) / var1;
            var1 = ((long)P9 * (p >> 13) * (p >> 13)) >> 25;
            var2 = ((long)P8 * p) >> 19;
            p = ((p + var1 + var2) >> 8) + ((long)P7 << 4);
            return (uint)p;
        }

        private static int InverseTemperature(double celsius)
        {
            int target = (int)Math.Round(celsius * 100);
            int lo = 0, hi = (1 << 20) - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (CompensateTemperature(mid) < target) lo = mid + 1;
                else hi = mid;
            }

            return lo;
        }

        private static int InversePressure(double pascal, int tFine)
        {
            // Compensated pressure falls as the raw value rises.
            double target = pascal * 256;
            int lo = 0, hi = (1 << 20) - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (CompensatePressure(mid, tFine) > target) lo = mid + 1;
                else hi = mid;
            }

            return lo;
        }

        /// <summary>ISA pressure at an altitude above sea level (m) for a sea-level pressure (Pa).</summary>
        public static double PressureAt(double altitude, double seaLevel = 101325) =>
            seaLevel * Math.Pow(1 - 2.25577e-5 * altitude, 5.25588);
    }
}
