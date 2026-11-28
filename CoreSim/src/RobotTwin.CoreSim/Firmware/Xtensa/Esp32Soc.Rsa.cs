using System.Numerics;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    /// <summary>
    /// [crypto] The ESP32's RSA (multiple-precision integer) accelerator as IDF's mbedTLS port drives it (TRM ch. 24,
    /// hal/esp32/mpi_ll.h): four 4096-bit memories, M at 0x3FF02000, Z (also r, R² mod M) at +0x200, Y at +0x400, X at
    /// +0x600, each a little-endian array of 32-bit words. MULT_START (+0x810) with MULT_MODE (+0x80C) below 8 is a
    /// Montgomery product of N = (mode + 1) × 512 bits: Z = X × Z × R⁻¹ mod M, R = 2ᴺ, reduced word by word with the
    /// firmware's M' (+0x800) as the chip does; mode 8 and up is a plain product, X × the upper half of Z into all of Z,
    /// the result (mode − 7) × 512 bits long. MODEXP_START (+0x808) with MODEXP_MODE (+0x804) gives Z = X^Y mod M.
    /// Every mbedtls_mpi_mul_mpi runs on it, and RSA, Diffie-Hellman and the primality tests through exp_mod. The
    /// interrupt register (+0x814) reads 1 once an operation is done (writing 1 clears it), CLEAN (+0x818) reads 1:
    /// the memories are ready; they are zeroed when the block is powered up or reset.
    /// </summary>
    public sealed partial class Esp32Soc
    {
        private const uint RsaBase = 0x3FF02000;
        private const uint RsaMemM = RsaBase, RsaMemZ = RsaBase + 0x200, RsaMemY = RsaBase + 0x400, RsaMemX = RsaBase + 0x600;
        private const uint RsaMDash = RsaBase + 0x800, RsaModexpMode = RsaBase + 0x804, RsaModexpStart = RsaBase + 0x808;
        private const uint RsaMultMode = RsaBase + 0x80C, RsaMultStart = RsaBase + 0x810, RsaInterrupt = RsaBase + 0x814, RsaClean = RsaBase + 0x818;
        private const uint DportPeriRstEn = 0x3FF00020, DportRsaPdCtrl = 0x3FF00490;
        private bool _rsaDone;

        /// <summary>Operation counts, for tests: Montgomery products, plain products, exponentiations.</summary>
        public (int ModMult, int Mult, int ModExp) RsaOperations { get; private set; }

        private bool WriteRsaRegister(uint register, uint value)
        {
            if (register == DportRsaPdCtrl)
            {
                if ((Reg(register) & 1) != 0 && (value & 1) == 0) ClearRsaMemory();   // powered up: the memories are cleared
                return false;
            }

            if (register == DportPeriRstEn)
            {
                if ((value & 1u << 2) != 0) ClearRsaMemory();
                return false;
            }

            if (register < RsaMDash || register > RsaClean) return false;
            switch (register)
            {
                case RsaInterrupt:
                    if ((value & 1) != 0) _rsaDone = false;
                    return true;
                case RsaMultStart when (value & 1) != 0:
                    uint mode = Reg(RsaMultMode) & 0xF;
                    if (mode < 8) RsaModMult(16 * ((int)mode + 1));
                    else RsaMult(8 * ((int)mode - 7));
                    _rsaDone = true;
                    return true;
                case RsaModexpStart when (value & 1) != 0:
                    RsaModExp(16 * ((int)(Reg(RsaModexpMode) & 7) + 1));
                    _rsaDone = true;
                    return true;
            }

            return false;
        }

        private bool ReadRsaRegister(uint register, out uint value)
        {
            switch (register)
            {
                case RsaInterrupt:
                    value = _rsaDone ? 1u : 0u;
                    return true;
                case RsaClean:
                    value = 1;
                    return true;
            }

            value = 0;
            return false;
        }

        private void ClearRsaMemory()
        {
            for (uint a = RsaBase; a < RsaBase + 0x800; a += 4) _registers.Remove(a);
            _rsaDone = false;
        }

        private BigInteger RsaRead(uint at, int words)
        {
            var bytes = new byte[4 * words + 1];   // a zero top byte: unsigned
            for (int i = 0; i < words; i++)
            {
                uint w = Reg(at + 4 * (uint)i);
                bytes[4 * i] = (byte)w;
                bytes[4 * i + 1] = (byte)(w >> 8);
                bytes[4 * i + 2] = (byte)(w >> 16);
                bytes[4 * i + 3] = (byte)(w >> 24);
            }

            return new BigInteger(bytes);
        }

        private void RsaWrite(uint at, int words, BigInteger v)
        {
            var bytes = v.ToByteArray();
            for (int i = 0; i < words; i++)
            {
                uint w = 0;
                for (int b = 0; b < 4; b++)
                {
                    int k = 4 * i + b;
                    if (k < bytes.Length) w |= (uint)bytes[k] << (8 * b);
                }

                _registers[at + 4 * (uint)i] = w;
            }
        }

        /// <summary>Z = X × Z × R⁻¹ mod M over <paramref name="words"/> words, by word-serial Montgomery reduction with M'.</summary>
        private void RsaModMult(int words)
        {
            var m = RsaRead(RsaMemM, words);
            var t = RsaRead(RsaMemX, words) * RsaRead(RsaMemZ, words);
            uint mDash = Reg(RsaMDash);
            for (int i = 0; i < words; i++)
            {
                uint low = (uint)((t >> (32 * i)) & uint.MaxValue);
                uint u = unchecked(low * mDash);
                t += (BigInteger)u * m << (32 * i);
            }

            t >>= 32 * words;
            if (!m.IsZero && t >= m) t -= m;
            RsaWrite(RsaMemZ, words, t);
            RsaOperations = (RsaOperations.ModMult + 1, RsaOperations.Mult, RsaOperations.ModExp);
        }

        /// <summary>Z = X × Y, both of <paramref name="words"/> words: X from its memory, Y from the upper half of Z.</summary>
        private void RsaMult(int words)
        {
            var product = RsaRead(RsaMemX, words) * RsaRead(RsaMemZ + 4 * (uint)words, words);
            RsaWrite(RsaMemZ, 2 * words, product);
            RsaOperations = (RsaOperations.ModMult, RsaOperations.Mult + 1, RsaOperations.ModExp);
        }

        private void RsaModExp(int words)
        {
            var m = RsaRead(RsaMemM, words);
            var z = m.IsZero ? BigInteger.Zero : BigInteger.ModPow(RsaRead(RsaMemX, words), RsaRead(RsaMemY, words), m);
            RsaWrite(RsaMemZ, words, z);
            RsaOperations = (RsaOperations.ModMult, RsaOperations.Mult, RsaOperations.ModExp + 1);
        }
    }
}
