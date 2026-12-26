using System;

namespace RobotTwin.CoreSim.Firmware.Devices
{
    /// <summary>
    /// [aero] Base of the clocked avionics sensors: conversions take real (simulated) time read from
    /// <see cref="Clock"/>, physical inputs are set by the host every step, noise is deterministic
    /// (seeded Gaussian). Every device speaks I²C (<see cref="II2cDevice"/>) and has an SPI slave
    /// side (<see cref="SpiSelect"/> / <see cref="SpiTransfer"/> / <see cref="SpiDeselect"/>) for a bus
    /// master to drive byte by byte.
    /// </summary>
    public abstract class ClockedSensor
    {
        private Random _rng;

        protected ClockedSensor(int seed)
        {
            Seed = seed;
            _rng = new Random(seed);
        }

        /// <summary>Simulated time source (s). Without it the sensor converts instantly.</summary>
        public Func<double>? Clock { get; set; }

        public int Seed { get; }

        /// <summary>False when the supply is below its minimum: the device does not answer.</summary>
        public bool Powered { get; set; } = true;

        /// <summary>Noise on/off (tests switch it off to check the register maths exactly).</summary>
        public bool Noise { get; set; } = true;

        protected double Now => Clock?.Invoke() ?? 0;

        /// <summary>When a conversion that begins at <paramref name="start"/> ends: at once without a clock.</summary>
        protected double After(double start, double seconds) => Clock == null ? start : start + seconds;

        protected double Gauss()
        {
            if (!Noise) return 0;
            double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        protected void ReseedNoise() => _rng = new Random(Seed);
    }

    /// <summary>What a pressure module's chip measured last: when its conversion ended (s), Pa and °C; NaN: not measured.</summary>
    public readonly struct PressureTold
    {
        public PressureTold(double time, double pascal, double celsius, double around) => (Time, Pascal, Celsius, Around) = (time, pascal, celsius, around);

        public double Time { get; }
        public double Pascal { get; }
        public double Celsius { get; }

        /// <summary>The pressure that was round it then (Pa).</summary>
        public double Around { get; }
    }

    /// <summary>[bmp-olcumu] A pressure module's chip (BMP280, MS5611, MS5837): a conversion finds what is round it when it ends.</summary>
    public interface IPressureChip : ISuppliedDevice
    {
        double Pressure { get; set; }
        double TemperatureC { get; set; }

        /// <summary>When the conversion it is at, or waits for, ends (s on its clock); null: it is at none.</summary>
        double? ConversionEnds { get; }

        /// <summary>Ends a conversion that is due, with the pressure and temperature it has now.</summary>
        void Settle();

        /// <summary>What it measured last; null: nothing since it has its supply.</summary>
        PressureTold? Last { get; }
    }

    /// <summary>
    /// [aero] TE Connectivity MS5611-01BA03 barometer and the MS5837-30BA depth sensor (same command
    /// protocol). Commands: 0x1E reset, 0x40+osr D1 (pressure), 0x50+osr D2 (temperature), 0x00 ADC read
    /// (24 bit; 0 if no conversion has finished), 0xA0 + 2k PROM read (C0…C7, CRC-4 per AN520).
    /// Conversion times (typ.): OSR 256…4096 = 0.54/1.06/2.08/4.13/8.22 ms (+16.44 ms for the MS5837's
    /// OSR 8192). Raw D1/D2 come from inverting the datasheet compensation including the second-order
    /// low-temperature terms. RMS noise per datasheet: MS5611 6.5/4.2/2.7/1.8/1.2 Pa;
    /// MS5837-30BA ≈ 20 Pa at OSR 8192 (×√2 per halving).
    /// </summary>
    public sealed class Ms56xx : ClockedSensor, II2cDevice, ISpiDevice, IPressureChip
    {
        private bool _supplied = true;

        /// <summary>[havacilik-i2c] Without its supply a conversion is lost.</summary>
        public bool Supplied
        {
            get => _supplied;
            set
            {
                if (_supplied && !value) (_convKind, _adcValid, _outLen, _cmd, _expectCommand, _d1, _d2) = (0, false, 0, -1, false, 0, 0);
                _supplied = value;
            }
        }

        public double? ConversionEnds => _convKind == 0 ? (double?)null : _convEnd;

        public void Settle() => Update();

        /// <summary>What its last two conversions come to, once it has made one of each.</summary>
        public PressureTold? Last
        {
            get
            {
                if (_d1 == 0 || _d2 == 0) return null;
                var (celsius, pressure) = Compensate(_d1, _d2);
                return new PressureTold(_lastEnd, pressure * PressureUnit, celsius / 100.0, _around);
            }
        }

        private uint _d1, _d2;     // the last conversions
        private double _lastEnd;   // when the later of them ended
        private double _around;    // the pressure round it at the last D1

        void ISpiDevice.Select(bool selected) => SpiSelect();   // a frame begins with its command

        byte ISpiDevice.Transfer(byte mosi) => SpiTransfer(mosi);

        private static readonly double[] ConvMs = { 0.54, 1.06, 2.08, 4.13, 8.22, 16.44 };
        private readonly ushort[] _prom = new ushort[8];
        private int _cmd = -1;
        private int _readIndex;
        private uint _adc;
        private bool _adcValid;
        private bool _expectCommand;
        private double _convEnd = double.NegativeInfinity;
        private int _convKind;   // 1 = D1, 2 = D2
        private int _convOsr;
        private byte[] _out = new byte[3];
        private int _outLen;

        public Ms56xx(bool depthSensor = false, byte address = 0, int seed = 5611) : base(seed)
        {
            IsMs5837 = depthSensor;
            Address = address != 0 ? address : depthSensor ? (byte)0x76 : (byte)0x77;
            if (depthSensor)
            {
                // Representative factory calibration of an MS5837-30BA (words C1…C6).
                _prom[1] = 34982; _prom[2] = 36352; _prom[3] = 20328; _prom[4] = 22354; _prom[5] = 26646; _prom[6] = 26146;
                _prom[0] = 0x001A;   // sensor version bits
            }
            else
            {
                // MS5611 datasheet example coefficients.
                _prom[1] = 40127; _prom[2] = 36924; _prom[3] = 23317; _prom[4] = 23282; _prom[5] = 33464; _prom[6] = 28312;
                _prom[0] = 0;
            }

            if (depthSensor) _prom[0] = (ushort)((_prom[0] & 0x0FFF) | (Crc4(_prom, true) << 12));
            else _prom[7] = (ushort)((_prom[7] & 0xFFF0) | Crc4(_prom, false));
        }

        public byte Address { get; }
        public bool IsMs5837 { get; }

        public double Pressure { get; set; } = 101325;
        public double TemperatureC { get; set; } = 20;

        public ushort Prom(int i) => _prom[i & 7];
        public int Conversions { get; private set; }

        public static double ConversionTime(int osrIndex) => ConvMs[Math.Max(0, Math.Min(5, osrIndex))] * 1e-3;

        /// <summary>RMS pressure noise (Pa) at an OSR index (0 = 256 … 5 = 8192).</summary>
        public double PressureNoise(int osrIndex) => IsMs5837
            ? 20 * Math.Pow(Math.Sqrt(2), 5 - Math.Min(5, osrIndex))
            : new[] { 6.5, 4.2, 2.7, 1.8, 1.2, 1.2 }[Math.Min(5, osrIndex)];

        // ================================================================ compensation (datasheets) and inverse

        /// <summary>Temperature (0.01 °C) and pressure (MS5611: 0.01 mbar = Pa; MS5837-30BA: 0.1 mbar = 10 Pa) from D1, D2.</summary>
        public (int Temp, int Pressure) Compensate(uint d1, uint d2)
        {
            long c1 = _prom[1], c2 = _prom[2], c3 = _prom[3], c4 = _prom[4], c5 = _prom[5], c6 = _prom[6];
            long dT = d2 - c5 * 256;
            long temp = 2000 + dT * c6 / 8388608;
            long off = c2 * 65536 + c4 * dT / 128;
            long sens = c1 * 32768 + c3 * dT / 256;
            long t2, off2, sens2;
            if (IsMs5837)
            {
                if (temp < 2000)
                {
                    t2 = 3 * dT * dT / 8589934592L;
                    off2 = 3 * (temp - 2000) * (temp - 2000) / 2;
                    sens2 = 5 * (temp - 2000) * (temp - 2000) / 8;
                    if (temp < -1500)
                    {
                        off2 += 7 * (temp + 1500) * (temp + 1500);
                        sens2 += 4 * (temp + 1500) * (temp + 1500);
                    }
                }
                else
                {
                    t2 = 2 * dT * dT / 137438953472L;
                    off2 = (temp - 2000) * (temp - 2000) / 16;
                    sens2 = 0;
                }
            }
            else
            {
                if (temp < 2000)
                {
                    t2 = dT * dT / 2147483648L;
                    off2 = 5 * (temp - 2000) * (temp - 2000) / 2;
                    sens2 = 5 * (temp - 2000) * (temp - 2000) / 4;
                    if (temp < -1500)
                    {
                        off2 += 7 * (temp + 1500) * (temp + 1500);
                        sens2 += 11 * (temp + 1500) * (temp + 1500) / 2;
                    }
                }
                else
                {
                    t2 = off2 = sens2 = 0;
                }
            }

            temp -= t2;
            off -= off2;
            sens -= sens2;
            long p = IsMs5837 ? ((d1 * sens / 2097152) - off) / 8192 : ((d1 * sens / 2097152) - off) / 32768;
            return ((int)temp, (int)p);
        }

        /// <summary>Pressure unit of <see cref="Compensate"/> in Pa.</summary>
        public double PressureUnit => IsMs5837 ? 10 : 1;

        public uint RawTemperature(double tempC)
        {
            int target = (int)Math.Round(tempC * 100);
            uint lo = 0, hi = (1u << 24) - 1;
            while (hi - lo > 1)
            {
                uint mid = (lo + hi) / 2;
                if (Compensate(8000000, mid).Temp < target) lo = mid;
                else hi = mid;
            }

            return hi;
        }

        public uint RawPressure(double pa, uint d2)
        {
            double target = pa / PressureUnit;
            uint lo = 0, hi = (1u << 24) - 1;
            while (hi - lo > 1)
            {
                uint mid = (lo + hi) / 2;
                if (Compensate(mid, d2).Pressure < target) lo = mid;
                else hi = mid;
            }

            return Math.Abs(Compensate(lo, d2).Pressure - target) <= Math.Abs(Compensate(hi, d2).Pressure - target) ? lo : hi;
        }

        /// <summary>CRC-4 of the PROM (AN520; MS5837 keeps it in C0[15:12]).</summary>
        public static int Crc4(ushort[] prom, bool ms5837)
        {
            var p = (ushort[])prom.Clone();
            uint rem = 0;
            if (ms5837)
            {
                p[0] &= 0x0FFF;
                p[7] = 0;
            }
            else
            {
                p[7] &= 0xFF00;
            }

            int words = 8;
            for (int cnt = 0; cnt < words * 2; cnt++)
            {
                if ((cnt & 1) == 1) rem ^= (uint)(p[cnt >> 1] & 0x00FF);
                else rem ^= (uint)(p[cnt >> 1] >> 8);
                for (int bit = 8; bit > 0; bit--)
                {
                    if ((rem & 0x8000) != 0) rem = (rem << 1) ^ 0x3000;
                    else rem <<= 1;
                    rem &= 0xFFFF;
                }
            }

            return (int)((rem >> 12) & 0xF);
        }

        // ================================================================ commands

        private void Update()
        {
            if (_convKind != 0 && Now >= _convEnd)
            {
                Conversions++;
                uint d2 = RawTemperature(TemperatureC + 0.005 * Gauss());
                _adc = _convKind == 2 ? d2 : RawPressure(Pressure + PressureNoise(_convOsr) * Gauss(), RawTemperature(TemperatureC));
                _adcValid = true;
                if (_convKind == 1) (_d1, _around) = (_adc, Pressure);
                else _d2 = _adc;
                _lastEnd = _convEnd;
                _convKind = 0;
            }
        }

        private void Command(byte c)
        {
            Update();
            if (c == 0x1E)
            {
                _convKind = 0;
                _adcValid = false;
                return;
            }

            if ((c & 0xF0) == 0x40 || (c & 0xF0) == 0x50)
            {
                int osr = (c & 0x0F) / 2;
                if (osr > (IsMs5837 ? 5 : 4)) osr = IsMs5837 ? 5 : 4;
                _convKind = (c & 0xF0) == 0x40 ? 1 : 2;
                _convOsr = osr;
                _convEnd = After(Now, ConversionTime(osr));
                _adcValid = false;
                return;
            }

            if (c == 0x00)
            {
                uint v = _adcValid ? _adc : 0;
                _out = new[] { (byte)(v >> 16), (byte)(v >> 8), (byte)v };
                _outLen = 3;
                _readIndex = 0;
                _adcValid = false;
                return;
            }

            if ((c & 0xF0) == 0xA0)
            {
                int k = (c >> 1) & 7;
                _out = new[] { (byte)(_prom[k] >> 8), (byte)_prom[k] };
                _outLen = 2;
                _readIndex = 0;
            }
        }

        public bool Start(bool read)
        {
            if (!Powered) return false;
            _expectCommand = !read;
            if (read) Update();
            return true;
        }

        public bool Write(byte value)
        {
            if (!_expectCommand) return true;
            Command(value);
            _expectCommand = false;
            return true;
        }

        public byte Read(bool ack) => _readIndex < _outLen ? _out[_readIndex++] : (byte)0;

        public void Stop() => _expectCommand = false;

        public void SpiSelect() => _cmd = -1;

        public byte SpiTransfer(byte mosi)
        {
            if (!Powered) return 0xFF;
            if (_cmd < 0)
            {
                _cmd = mosi;
                Command(mosi);
                return 0xFE;
            }

            return Read(true);
        }

        public void SpiDeselect() => _cmd = -1;
    }

    /// <summary>
    /// [aero] Analog Devices ADXL375 ±200 g accelerometer (datasheet Rev. B). DEVID 0x00 = 0xE5,
    /// BW_RATE 0x2C, POWER_CTL 0x2D (measure bit 3), INT_SOURCE 0x30 (DATA_READY bit 7), DATA_FORMAT 0x31,
    /// DATAX0…DATAZ1 0x32–0x37 (13-bit two's complement, 49 mg/LSB), offsets OFSX/Y/Z 0x1E–0x20 (0.196 g/LSB).
    /// Output data rate from BW_RATE (3200 Hz × 2^(rate−15)); samples latch at that rate; noise
    /// 5 mg/√Hz × √(ODR/2) (datasheet typical noise density, approximated equal on all axes). I²C
    /// (0x53 / 0x1D, auto-increment) and SPI (bit 7 = read, bit 6 = multi-byte). [kesme-ucu] INT1 is high while an enabled
    /// source mapped to it is set (INT_ENABLE 0x2E, INT_MAP 0x2F, INT_INVERT turns it round): DATA_READY and OVERRUN, until the
    /// data is read. Shock, activity and inactivity detection and the FIFO are not modelled.
    /// </summary>
    public sealed class Adxl375 : ClockedSensor, II2cDevice, ISuppliedDevice, ISignalsBoard
    {
        private bool _supplied = true;

        /// <summary>[havacilik-i2c] Without its supply it forgets its registers.</summary>
        public bool Supplied
        {
            get => _supplied;
            set
            {
                if (_supplied && !value) Reset();
                _supplied = value;
            }
        }

        public const double ScaleG = 0.049;
        private readonly byte[] _regs = new byte[64];
        private int _pointer;
        private bool _expectPointer;
        private double _nextSample;
        private int _spiState;
        private int _spiAddr;
        private bool _spiRead, _spiMulti;

        public Adxl375(byte address = 0x53, int seed = 375) : base(seed)
        {
            Address = address;
            Reset();
        }

        public byte Address { get; }

        /// <summary>Specific force on each axis (m/s²); a level part at rest reads +1 g on Z.</summary>
        public double AccelX { get; set; }
        public double AccelY { get; set; }
        public double AccelZ { get; set; } = 9.80665;

        public bool Measuring => (_regs[0x2D] & 0x08) != 0;
        public double OutputRate => 3200.0 * Math.Pow(2, (_regs[0x2C] & 0x0F) - 15);
        public int Samples { get; private set; }

        /// <summary>[bmp-olcumu] When it took the sample in its data registers (s on its clock); null: none since it has its supply.</summary>
        internal double? SampledAt { get; private set; }

        /// <summary>The sample in its data registers (m/s²).</summary>
        internal Mechanics.Vec3 Sampled
        {
            get
            {
                double Of(int r) => (short)(_regs[r] | _regs[r + 1] << 8) * ScaleG * 9.80665;
                return new Mechanics.Vec3(Of(0x32), Of(0x34), Of(0x36));
            }
        }

        public byte PeekRegister(int r) => _regs[r & 63];

        public void Reset()
        {
            Array.Clear(_regs, 0, _regs.Length);
            _regs[0x00] = 0xE5;
            _regs[0x2C] = 0x0A;
            _regs[0x31] = 0x0B;
            _regs[0x30] = 0x02;
            SampledAt = null;
            ShowInterrupt(Now);
        }

        private readonly SignalLine _int1 = new SignalLine(false);

        public bool SignalHigh => _int1.High;

        public void SignalUpto(double time, System.Collections.Generic.List<(double Time, bool High)> changes)
        {
            Upto(time);
            _int1.Take(changes);
        }

        private void ShowInterrupt(double time) => _int1.Go(time, ((_regs[0x30] & _regs[0x2E] & ~_regs[0x2F]) != 0) != ((_regs[0x31] & 0x20) != 0));

        public void Update() => Upto(Now);

        private void Upto(double now)
        {
            if (!Measuring)
            {
                _nextSample = now;
                return;
            }

            if (now < _nextSample) return;
            // the last of the samples due by now, the next one a period after it: a look later than a sample does not put the next ones off
            double odr = OutputRate, first = _nextSample;
            double due = Math.Floor((now - _nextSample) * odr) + 1;
            _nextSample += due / odr;
            SampledAt = _nextSample - 1 / odr;
            Samples += (int)due;
            double sigma = 0.005 * Math.Sqrt(odr / 2) * 9.80665;
            Put(0x32, AccelX + sigma * Gauss(), (sbyte)_regs[0x1E]);
            Put(0x34, AccelY + sigma * Gauss(), (sbyte)_regs[0x1F]);
            Put(0x36, AccelZ + sigma * Gauss(), (sbyte)_regs[0x20]);
            _regs[0x30] |= (byte)((_regs[0x30] & 0x80) != 0 || due > 1 ? 0x81 : 0x80);   // DATA_READY; OVERRUN: one was not read
            ShowInterrupt(first);
        }

        private void Put(int r, double a, sbyte ofs)
        {
            double g = a / 9.80665 + ofs * 0.196;
            int lsb = (int)Math.Round(g / ScaleG);
            lsb = Math.Max(-4096, Math.Min(4095, lsb));
            _regs[r] = (byte)lsb;
            _regs[r + 1] = (byte)(lsb >> 8);
        }

        private byte ReadReg(int r)
        {
            byte v = _regs[r & 63];
            if (r >= 0x32 && r <= 0x37 && (_regs[0x30] & 0x81) != 0)   // reading the data clears DATA_READY and OVERRUN
            {
                _regs[0x30] &= 0x7E;
                ShowInterrupt(Now);
            }

            return v;
        }

        private void WriteReg(int r, byte v)
        {
            r &= 63;
            if (r == 0x00 || (r >= 0x30 && r <= 0x37 && r != 0x31) || r == 0x39) return;
            _regs[r] = v;
            if (r == 0x2D) _nextSample = Now;
            if (r == 0x2E || r == 0x2F || r == 0x31) ShowInterrupt(Now);
        }

        public bool Start(bool read)
        {
            if (!Powered) return false;
            Update();
            _expectPointer = !read;
            return true;
        }

        public bool Write(byte value)
        {
            if (_expectPointer)
            {
                _pointer = value & 63;
                _expectPointer = false;
                return true;
            }

            WriteReg(_pointer, value);
            _pointer = (_pointer + 1) & 63;
            return true;
        }

        public byte Read(bool ack)
        {
            byte v = ReadReg(_pointer);
            _pointer = (_pointer + 1) & 63;
            return v;
        }

        public void Stop() => _expectPointer = false;

        public void SpiSelect()
        {
            Update();
            _spiState = 0;
        }

        public byte SpiTransfer(byte mosi)
        {
            if (!Powered) return 0xFF;
            if (_spiState == 0)
            {
                _spiRead = (mosi & 0x80) != 0;
                _spiMulti = (mosi & 0x40) != 0;
                _spiAddr = mosi & 0x3F;
                _spiState = 1;
                return 0xFF;
            }

            int a = _spiAddr;
            if (_spiMulti) _spiAddr = (_spiAddr + 1) & 63;
            if (_spiRead) return ReadReg(a);
            WriteReg(a, mosi);
            return 0xFF;
        }

        public void SpiDeselect() => _spiState = 0;
    }
}
