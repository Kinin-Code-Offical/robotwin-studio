using System.Collections.Generic;

namespace RobotTwin.CoreSim.Firmware.Xtensa
{
    public sealed partial class Esp32Soc
    {
        // ================================================================ the ROM's qsort
        //
        // ESP-IDF 5.5 sorts the memory regions it reserves (heap_init) with the mask ROM's newlib qsort. Its comparisons
        // are the firmware's own function: the emulator sorts by binary insertion and makes each comparison as qsort would,
        // a windowed call from where qsort was called (the return address a ROM address that traps here), letting the
        // compare function run as any code does; at the end the registers are put back and qsort returns to its caller.

        /// <summary>Where a compare function the sort called returns to: a mask ROM address no function uses.</summary>
        public const uint SortCompareReturn = 0x4006FF10;

        private sealed class RomSort
        {
            public uint Base, Count, Size, Compare, Entry, Ps;
            public int CallInc;
            public readonly uint[] Saved = new uint[16];
            public IEnumerator<(uint A, uint B)>? Steps;
            public int Result;
        }

        private readonly RomSort?[] _sorts = new RomSort?[2];

        /// <summary>qsort(base, n, size, compare) at its entry.</summary>
        private bool StartSort(XtensaCore c)
        {
            if (_sorts[c.CoreId] != null || c.CallInc == 0)
            {
                Stop("qsort: iç içe ya da CALL0 ile çağrıldı", "qsort: called inside another or with CALL0");
                c.AtBreak = true;
                return true;
            }

            var s = new RomSort { Base = c.Argument(0), Count = c.Argument(1), Size = c.Argument(2), Compare = c.Argument(3), Entry = c.Pc, Ps = c.Ps, CallInc = c.CallInc };
            if (s.Count < 2 || s.Size == 0 || s.Compare == 0) return Return(c, 0);
            for (int i = s.CallInc * 4; i < 16; i++) s.Saved[i] = c.A(i);
            s.Steps = Insertion(s).GetEnumerator();
            _sorts[c.CoreId] = s;
            return NextCompare(c, s);
        }

        /// <summary>The compare function returned (the core is at <see cref="SortCompareReturn"/>, back in qsort's caller's window).</summary>
        private bool ResumeSort(XtensaCore c)
        {
            var s = _sorts[c.CoreId];
            if (s == null) return false;
            s.Result = (int)c.A(s.CallInc * 4 + 2);
            return NextCompare(c, s);
        }

        private bool NextCompare(XtensaCore c, RomSort s)
        {
            int n = s.CallInc;
            if (!s.Steps!.MoveNext())
            {
                // sorted: qsort's entry as it was, then its return
                for (int i = n * 4; i < 16; i++) c.SetA(i, s.Saved[i]);
                c.Ps = s.Ps;
                c.Pc = s.Entry;
                _sorts[c.CoreId] = null;
                return Return(c, 0);
            }

            var (a, b) = s.Steps.Current;
            // As CALLn would leave it: the return address in a(n*4) with the window increment on top, the arguments after.
            c.SetA(n * 4, ((uint)n << 30) | (SortCompareReturn & 0x3FFFFFFF));
            c.SetA(n * 4 + 2, a);
            c.SetA(n * 4 + 3, b);
            c.Ps = (c.Ps & ~0x30000u) | ((uint)n << 16);
            c.Pc = s.Compare;
            return true;
        }

        /// <summary>Binary insertion: each element finds its place among the sorted ones before it (its comparisons yielded), then moves there.</summary>
        private IEnumerable<(uint A, uint B)> Insertion(RomSort s)
        {
            for (uint i = 1; i < s.Count; i++)
            {
                uint key = s.Base + i * s.Size;
                uint lo = 0, hi = i;
                while (lo < hi)
                {
                    uint mid = (lo + hi) / 2;
                    yield return (key, s.Base + mid * s.Size);
                    if (s.Result < 0) hi = mid;
                    else lo = mid + 1;   // equal ones keep their order
                }

                if (lo == i) continue;
                var moving = ReadBytes(key, (int)s.Size);
                for (uint j = i; j > lo; j--)
                {
                    uint to = s.Base + j * s.Size, from = to - s.Size;
                    for (uint k = 0; k < s.Size; k++) Write8(to + k, Read8(from + k));
                }

                uint at = s.Base + lo * s.Size;
                for (uint k = 0; k < s.Size; k++) Write8(at + k, moving[k]);
            }
        }
    }
}
