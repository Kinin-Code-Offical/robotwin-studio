using System;
using System.IO;
using System.Linq;

namespace RobotWin.Studio.Firmware
{
    /// <summary>[uzun-yol] Whether an Arduino toolchain sits too deep to find its own files (the tests link this file).</summary>
    public static class ToolchainDepth
    {
        /// <summary>[uzun-yol] No path longer than this opens for avr-gcc (measured: 258 characters work, 259 do not).</summary>
        public const int LongestPath = 258;

        /// <summary>
        /// [uzun-yol] avr-gcc reaches its own headers and libraries as "bin\..\lib\gcc\avr\&lt;version&gt;\..\..\..\..\avr\…",
        /// longer than the files' own paths; from a data folder too deep for that it finds none of them. The folder's length
        /// and the most it may have, or null when it is not too deep (or has no avr-gcc).
        /// </summary>
        public static (int Length, int Max)? TooDeep(string dataFolder)
        {
            string gccs = Path.Combine(dataFolder, "packages", "arduino", "tools", "avr-gcc");
            if (!Directory.Exists(gccs)) return null;
            int folder = Path.GetFullPath(dataFolder).TrimEnd('\\', '/').Length, tail = 0;
            foreach (string gcc in Directory.EnumerateDirectories(gccs))
            {
                string avr = Path.Combine(gcc, "avr"), versions = Path.Combine(gcc, "lib", "gcc", "avr");
                string? version = Directory.Exists(versions) ? Directory.EnumerateDirectories(versions).Select(Path.GetFileName).FirstOrDefault() : null;
                if (version == null || !Directory.Exists(avr)) continue;
                int extra = (@"\bin\..\lib\gcc\avr\" + version + @"\..\..\..\..").Length;
                foreach (string f in Directory.EnumerateFiles(avr, "*", SearchOption.AllDirectories))
                    tail = Math.Max(tail, Path.GetFullPath(f).Length - folder + extra);
            }

            int max = LongestPath - tail;
            return tail > 0 && folder > max ? (folder, max) : null;
        }
    }
}
