using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// The processor's cores by kind: a hybrid processor has fast cores and efficient ones, and a thread on an efficient one
    /// runs the same work a third or so slower. What Windows reports for each logical processor (its efficiency class: the
    /// higher, the faster), read once.
    /// </summary>
    internal static class CpuCores
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemCpuSetInformation(IntPtr information, int length, out int returned, IntPtr process, int flags);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessorNumber();

        private static readonly byte[] Class = Read();
        private static readonly byte Fastest = Top(Class);

        /// <summary>True on a processor whose cores are not all of one kind.</summary>
        public static bool Hybrid { get; } = Mixed(Class);

        /// <summary>How many logical processors Windows reported (0: it reported none).</summary>
        public static int Count => Class.Length;

        /// <summary>The logical processor the calling thread runs on now.</summary>
        public static int Current => (int)GetCurrentProcessorNumber();

        /// <summary>True for a logical processor of the fastest kind (every one on a processor of one kind, or an unknown index).</summary>
        public static bool IsFast(int logical) => logical < 0 || logical >= Class.Length || Class[logical] == Fastest;

        /// <summary>The logical processors of the fastest kind.</summary>
        public static IReadOnlyList<int> Fast()
        {
            var list = new List<int>();
            for (int i = 0; i < Class.Length; i++)
                if (Class[i] == Fastest) list.Add(i);
            return list;
        }

        private static byte Top(byte[] classes)
        {
            byte top = 0;
            foreach (byte c in classes) top = Math.Max(top, c);
            return top;
        }

        private static bool Mixed(byte[] classes)
        {
            for (int i = 1; i < classes.Length; i++)
                if (classes[i] != classes[0]) return true;
            return false;
        }

        // SYSTEM_CPU_SET_INFORMATION: Size (4), Type (4), then for a CPU set: Id (4), Group (2), LogicalProcessorIndex (1),
        // CoreIndex (1), LastLevelCacheIndex (1), NumaNodeIndex (1), EfficiencyClass (1), ...
        private static byte[] Read()
        {
            try
            {
                GetSystemCpuSetInformation(IntPtr.Zero, 0, out int needed, IntPtr.Zero, 0);
                if (needed <= 0) return Array.Empty<byte>();
                IntPtr buffer = Marshal.AllocHGlobal(needed);
                try
                {
                    if (!GetSystemCpuSetInformation(buffer, needed, out needed, IntPtr.Zero, 0)) return Array.Empty<byte>();
                    var found = new List<(int Logical, byte Class)>();
                    for (int at = 0; at + 19 <= needed;)
                    {
                        int size = Marshal.ReadInt32(buffer, at);
                        if (size <= 0) break;
                        if (Marshal.ReadInt32(buffer, at + 4) == 0 && Marshal.ReadInt16(buffer, at + 12) == 0)   // a CPU set of the first group
                            found.Add((Marshal.ReadByte(buffer, at + 14), Marshal.ReadByte(buffer, at + 18)));
                        at += size;
                    }

                    int count = 0;
                    foreach (var f in found) count = Math.Max(count, f.Logical + 1);
                    var classes = new byte[count];
                    foreach (var f in found) classes[f.Logical] = f.Class;
                    return classes;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
            {
                return Array.Empty<byte>();
            }
        }
    }
}
