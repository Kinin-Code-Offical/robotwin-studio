using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Industrial
{
    /// <summary>
    /// [plc-adres] A program's addresses (docs/gelistirici/tasarim/plc-adresler.md). The process image is one place: a variable
    /// bound with AT and an address written in the program are windows on the same bits, seen at once by every name they have.
    /// </summary>
    public sealed partial class StProgram
    {
        /// <summary>The inputs, the outputs and the memory; the memory's bits and bytes count up through its words, the low ones first.</summary>
        private sealed class ProcessImage
        {
            public readonly bool[] Inputs = new bool[64], Outputs = new bool[64];
            public readonly short[] Memory = new short[256];

            public int Size(char area) => area == 'M' ? Memory.Length * 16 : Inputs.Length;

            public long Get(char area, int first, int bits)
            {
                long v = 0;
                if (area != 'M')
                {
                    var from = area == 'I' ? Inputs : Outputs;
                    for (int i = 0; i < bits; i++)
                        if (from[first + i]) v |= 1L << i;
                    return v;
                }

                for (int got = 0; got < bits;)
                {
                    int at = first + got, shift = at % 16, n = Math.Min(16 - shift, bits - got);
                    v |= (long)(((ushort)Memory[at / 16] >> shift) & ((1 << n) - 1)) << got;
                    got += n;
                }

                return v;
            }

            public void Put(char area, int first, int bits, long v)
            {
                if (area != 'M')
                {
                    var to = area == 'I' ? Inputs : Outputs;
                    for (int i = 0; i < bits; i++) to[first + i] = ((v >> i) & 1) != 0;
                    return;
                }

                for (int put = 0; put < bits;)
                {
                    int at = first + put, shift = at % 16, n = Math.Min(16 - shift, bits - put), mask = ((1 << n) - 1) << shift;
                    Memory[at / 16] = unchecked((short)((Memory[at / 16] & ~mask) | ((int)(v >> put) << shift & mask)));
                    put += n;
                }
            }
        }

        /// <summary>
        /// %IX1.3, %Q0.2, %MX4.7 a bit; %MB3 a byte, %MW2 a word, %MD1 two (the bytes 4 to 7), %ML0 four: the area, the first bit
        /// and how many. Null for what is no address, or one past the image's end.
        /// </summary>
        private static (char Area, int First, int Bits)? Address(string a)
        {
            if (a.Length < 3 || a[0] != '%' || !(a[1] is 'I' or 'Q' or 'M')) return null;
            char size = a[2] >= '0' && a[2] <= '9' ? 'X' : a[2];
            string rest = a.Substring(size == a[2] ? 3 : 2);
            int bits = size switch { 'X' => 1, 'B' => 8, 'W' => 16, 'D' => 32, 'L' => 64, _ => 0 };
            int total = a[1] == 'M' ? 4096 : 64;
            bool Number(string s, out int n)
            {
                n = 0;
                return s.Length is > 0 and < 6 && s.All(c => c >= '0' && c <= '9') && int.TryParse(s, out n);
            }

            int first;
            if (size == 'X')
            {
                var parts = rest.Split('.');
                if (parts.Length != 2 || !Number(parts[0], out int by) || !Number(parts[1], out int bit) || bit > 7) return null;
                first = by * 8 + bit;
            }
            else
            {
                if (bits == 0 || !Number(rest, out int n)) return null;
                first = n * bits;
            }

            return first + bits <= total ? (a[1], first, bits) : ((char, int, int)?)null;
        }

        internal static bool IsAddress(string upper) => Address(upper) != null;

        /// <summary>How many bits a variable of a type takes in the image.</summary>
        private static int BitsOf(string type) => type switch
        {
            "BOOL" => 1,
            "TIME" or "REAL" => 32,
            _ => BitsOf(NumOf(type))
        };

        /// <summary>The address's own type when nothing names one.</summary>
        private static (StType Type, string Name) TypeOfAddress(int bits) => bits switch
        {
            1 => (StType.Bool, "BOOL"),
            8 => (StType.Int, "USINT"),
            16 => (StType.Int, "INT"),
            32 => (StType.Int, "DINT"),
            _ => (StType.Int, "LINT")
        };

        /// <summary>A place of the image that no line of the program names, for a panel or a test that asks for it (%MW7).</summary>
        private Var? Placed(string address)
        {
            if (!(Address(address) is { } at)) return null;
            var (type, name) = TypeOfAddress(at.Bits);
            return new Var { Name = address, Type = type, TypeName = name, Image = _image, Area = at.Area, First = at.First, Bits = at.Bits };
        }

        private sealed partial class Var
        {
            /// <summary>Where it lives when it has an address; its value is then what those bits say.</summary>
            public ProcessImage? Image;

            public char Area;   // 'I', 'Q', 'M' or '\0'
            public int First, Bits;
            private double _value;

            public double Value
            {
                get => Image == null ? _value : Said(Image.Get(Area, First, Bits));
                set
                {
                    if (Image == null) _value = value;
                    else Image.Put(Area, First, Bits, Written(value));
                }
            }

            private double Said(long bits) => Type switch
            {
                StType.Bool => bits,
                StType.Real => Bits == 32 ? BitConverter.Int32BitsToSingle(unchecked((int)bits)) : BitConverter.Int64BitsToDouble(bits),
                StType.Time => unchecked((int)bits),
                _ => Fit(NumOf(TypeName), bits)
            };

            private long Written(double v) => Type switch
            {
                StType.Bool => v != 0 ? 1 : 0,
                StType.Real => Bits == 32 ? BitConverter.SingleToInt32Bits((float)v) : BitConverter.DoubleToInt64Bits(v),
                StType.Time => (long)Math.Round(Math.Max(int.MinValue, Math.Min(int.MaxValue, v))),   // whole milliseconds, 24 days of them
                _ => Whole(v)
            };
        }
    }
}
