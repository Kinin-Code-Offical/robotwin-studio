using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace RobotTwin.CoreSim.Formats
{
    /// <summary>
    /// [kayit-engel] A document's file, written while others look at it. Something reads a file just written nearly always: the project
    /// explorer in the background, a virus scanner, a folder kept in step with a server. One that had it open at that instant made the save
    /// fail with "in use by another process". What the app opens for reading does not stand in a save's way, and a save waits a moment for
    /// whoever does.
    /// </summary>
    public static class DocumentFile
    {
        /// <summary>How long a save waits for another program to let go of the file (seconds).</summary>
        public const double Patience = 1.0;

        /// <summary>And how often a read and a save look at the least: on a busy computer a second may hold two looks, both at a bad moment.</summary>
        private const int LeastReads = 100, LeastPuts = 15;

        /// <summary>
        /// Puts the finished file <paramref name="made"/> in the place of <paramref name="path"/>. Windows does it in two strokes, and
        /// between them there is no such file for a moment (<see cref="Read"/> waits that out).
        /// </summary>
        public static void Put(string made, string path)
        {
            var clock = Stopwatch.StartNew();
            int tries = 0;
            for (int wait = 5; ; wait = Math.Min(2 * wait, 100))
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Replace(made, path, null, true);
                        Sweep(path);
                    }
                    else
                    {
                        File.Move(made, path);
                    }

                    return;
                }
                catch (Exception ex) when (MayPass(ex, made, path) && (++tries < LeastPuts || clock.Elapsed.TotalSeconds < Patience))
                {
                }

                Thread.Sleep(wait);
            }
        }

        /// <summary>Writes <paramref name="path"/> through a temporary file beside it: no crash and no full disk leaves half a document.</summary>
        public static void Write(string path, Action<Stream> write)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full)!;
            Directory.CreateDirectory(dir);
            // (a name of its own: two programs that save the same document at once do not write into each other's)
            string made = Path.Combine(dir, MadeFor(full, Guid.NewGuid().ToString("N").Substring(0, 8)));
            try
            {
                using (var fs = File.Create(made)) write(fs);
                Put(made, full);
            }
            finally
            {
                try
                {
                    if (File.Exists(made)) File.Delete(made);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
        }

        /// <summary>Opens a document to read; one saved meanwhile takes its place, and what was opened is read to its end.</summary>
        public static FileStream Read(string path)
        {
            var clock = Stopwatch.StartNew();
            int tries = 0;
            for (int wait = 1; ; wait = Math.Min(2 * wait, 8))
            {
                try
                {
                    return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                }
                catch (Exception ex) when ((++tries < LeastReads || clock.Elapsed.TotalSeconds < Patience) && (IsTaken(ex) || (ex is FileNotFoundException || ex is UnauthorizedAccessException) && BeingPut(path)))
                {
                }

                Thread.Sleep(wait);
            }
        }

        /// <summary>Windows moves the old file to "name~RF….TMP" and leaves it there when somebody has it open: gone, now that the new one stands.</summary>
        private static void Sweep(string path)
        {
            string full = Path.GetFullPath(path);
            try
            {
                foreach (string left in Directory.EnumerateFiles(Path.GetDirectoryName(full)!, Path.GetFileName(full) + "~RF*.TMP")) File.Delete(left);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }

        private static string MadeFor(string path, string mark) => "." + Path.GetFileName(path) + "." + mark + ".tmp";

        /// <summary>Whether a save of <paramref name="path"/> is under way, or was over just now.</summary>
        private static bool BeingPut(string path)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full)!;
            return Directory.Exists(dir) && (Directory.EnumerateFiles(dir, MadeFor(full, "*")).Any() || File.Exists(full));
        }

        private static int Code(Exception ex) => ex is IOException ? ex.HResult & 0xFFFF : 0;

        /// <summary>A sharing or a lock violation: somebody has the file open.</summary>
        private static bool IsTaken(Exception ex) => Code(ex) is 32 or 33;

        /// <summary>Whether what stopped a save may be over in a moment; a file marked read-only stays so.</summary>
        private static bool MayPass(Exception ex, string made, string path)
        {
            if (!File.Exists(made)) return false;
            if (ex is UnauthorizedAccessException) return !(File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0);
            // taken; gone or there after all, by another save; and the three ways Windows' own replacement stops half way
            return IsTaken(ex) || Code(ex) is 2 or 80 or 183 or 1175 or 1176 or 1177;
        }
    }
}
