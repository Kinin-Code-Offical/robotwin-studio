using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RobotTwin.CoreSim.Host
{
    /// <summary>
    /// [uc-serit] A hybrid processor's fast cores, for a thread whose work the rest of a step waits for. Windows moves such a
    /// thread between the kinds as it sees fit; the bodies' step took a fifth longer on an efficient core. Nothing to do on a
    /// processor of one kind, or on another system.
    /// </summary>
    internal static class FastCores
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemCpuSetInformation(IntPtr information, int length, out int returned, IntPtr process, int flags);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetThreadSelectedCpuSets(IntPtr thread, uint[] ids, uint count);

        private static readonly Lazy<uint[]> Sets = new Lazy<uint[]>(Read);

        private const int Enough = 6;   // fast logical processors: with fewer the window, the circuit and the step's threads would crowd them

        /// <summary>Keeps the calling thread on the fast cores, where there are enough of them for a run's threads.</summary>
        public static void Prefer()
        {
            var sets = Sets.Value;
            if (sets.Length >= Enough) SetThreadSelectedCpuSets(GetCurrentThread(), sets, (uint)sets.Length);
        }

        // SYSTEM_CPU_SET_INFORMATION: Size (4), Type (4), then for a CPU set: Id (4), Group (2), LogicalProcessorIndex (1),
        // CoreIndex (1), LastLevelCacheIndex (1), NumaNodeIndex (1), EfficiencyClass (1; the higher, the faster), ...
        private static uint[] Read()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return Array.Empty<uint>();
            try
            {
                GetSystemCpuSetInformation(IntPtr.Zero, 0, out int needed, IntPtr.Zero, 0);
                if (needed <= 0) return Array.Empty<uint>();
                IntPtr buffer = Marshal.AllocHGlobal(needed);
                try
                {
                    if (!GetSystemCpuSetInformation(buffer, needed, out needed, IntPtr.Zero, 0)) return Array.Empty<uint>();
                    var found = new List<(uint Id, byte Class)>();
                    byte top = 0, least = byte.MaxValue;
                    for (int at = 0; at + 19 <= needed;)
                    {
                        int size = Marshal.ReadInt32(buffer, at);
                        if (size <= 0) break;
                        if (Marshal.ReadInt32(buffer, at + 4) == 0)
                        {
                            byte kind = Marshal.ReadByte(buffer, at + 18);
                            found.Add(((uint)Marshal.ReadInt32(buffer, at + 8), kind));
                            top = Math.Max(top, kind);
                            least = Math.Min(least, kind);
                        }

                        at += size;
                    }

                    if (top == least) return Array.Empty<uint>();
                    var fast = new List<uint>();
                    foreach (var (id, kind) in found)
                        if (kind == top) fast.Add(id);
                    return fast.ToArray();
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
            {
                return Array.Empty<uint>();   // a Windows without CPU sets
            }
        }
    }
}
