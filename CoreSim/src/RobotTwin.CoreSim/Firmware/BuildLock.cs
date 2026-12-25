using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RobotTwin.CoreSim.Firmware
{
    /// <summary>
    /// [ayni-derleme] One builder at a time in a build folder, of all threads and all programs on the computer: two windows
    /// of the app, or a script's runs side by side, keep their builds in the same folder, and each empties it before it
    /// writes the sketch into it. Whoever comes second waits, then finds the first one's build. The lock is a file held open:
    /// the system lets it go when the program ends in any way, and, unlike a mutex, it may be let go on another thread than
    /// the one that took it, as a build that awaits its compiler does.
    /// </summary>
    public sealed class BuildLock : IDisposable
    {
        /// <summary>How long a builder waits before it goes on without the lock (a compiler that hangs holds nobody for good).</summary>
        public static readonly TimeSpan Longest = TimeSpan.FromMinutes(10);

        private const string FileName = "build.lock";
        private const int EveryMs = 40;

        private FileStream? _held;

        private BuildLock(FileStream? held) => _held = held;

        /// <summary>Waits until the folder (made if missing) is this caller's alone.</summary>
        public static BuildLock Take(string folder, CancellationToken cancel = default)
        {
            var until = DateTime.UtcNow + Longest;
            while (true)
            {
                if (Try(folder, out var held) || DateTime.UtcNow > until) return new BuildLock(held);
                if (cancel.WaitHandle.WaitOne(EveryMs)) cancel.ThrowIfCancellationRequested();
            }
        }

        /// <summary>As <see cref="Take"/>, for a build that awaits.</summary>
        public static async Task<BuildLock> TakeAsync(string folder, CancellationToken cancel = default)
        {
            var until = DateTime.UtcNow + Longest;
            while (true)
            {
                if (Try(folder, out var held) || DateTime.UtcNow > until) return new BuildLock(held);
                await Task.Delay(EveryMs, cancel).ConfigureAwait(false);
            }
        }

        /// <summary>False while somebody else holds it; true with no lock where the folder takes none (the build itself then says why).</summary>
        private static bool Try(string folder, out FileStream? held)
        {
            held = null;
            try
            {
                Directory.CreateDirectory(folder);
                held = new FileStream(Path.Combine(folder, FileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
                return true;
            }
            catch (IOException ex) when (IsHeld(ex))
            {
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return true;
            }
        }

        /// <summary>A sharing or lock violation on Windows; EAGAIN on Linux (11) and macOS (35).</summary>
        private static bool IsHeld(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33 || ex.HResult is 11 or 35;

        public void Dispose()
        {
            _held?.Dispose();
            _held = null;
        }

        /// <summary>
        /// Writes a file whole under another name and then gives it its own: a reader without the lock finds the old one,
        /// none, or the whole new one, never half of it.
        /// </summary>
        public static void WriteWhole(string path, string text)
        {
            string half = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            File.WriteAllText(half, text, new UTF8Encoding(false));
            try
            {
                if (File.Exists(path)) File.Delete(path);
                File.Move(half, path);
            }
            catch
            {
                File.Delete(half);
                throw;
            }
        }

        /// <summary>A mark another builder may be replacing just now: its text, or null when it is not there to read.</summary>
        public static string? ReadMark(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
