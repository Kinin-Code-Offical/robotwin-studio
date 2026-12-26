using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [durum-imza] A state file (.rwstate) builds the run's objects again as they were: their types, and the methods they call,
    /// by name. A file made by somebody else could name any method of the program and have it called, so a state is read only
    /// from a file this user wrote on this computer: it carries a signature (HMAC-SHA256) made with a key only this user has.
    /// </summary>
    internal static class StateSeal
    {
        /// <summary>The signature's entry in the file.</summary>
        public const string Entry = "signature";

        private const int KeyBytes = 32;
        private static readonly object Gate = new object();
        private static readonly byte[] Label = Encoding.ASCII.GetBytes("RobotWin state 1");
        private static byte[]? _key;
        private static string? _keyFile;

        /// <summary>Another folder for the key (tests keep theirs out of the user's).</summary>
        public static string? FolderOverride { get; set; }

        /// <summary>The signature over a file's entries, each with its length, a missing one told from an empty one.</summary>
        public static byte[] Of(params byte[]?[] entries)
        {
            using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Key());
            mac.AppendData(Label);
            foreach (var e in entries)
            {
                long n = e?.LongLength ?? -1;
                var size = new byte[8];
                for (int i = 0; i < 8; i++) size[i] = (byte)(n >> (8 * i));
                mac.AppendData(size);
                if (e != null) mac.AppendData(e);
            }

            return mac.GetHashAndReset();
        }

        /// <summary>Did this user write these entries on this computer, and are they as they were written?</summary>
        public static bool Mine(byte[]? signature, params byte[]?[] entries) => signature != null && CryptographicOperations.FixedTimeEquals(signature, Of(entries));

        private static byte[] Key()
        {
            string? folder = FolderOverride;
            if (folder == null)
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (local.Length > 0) folder = Path.Combine(local, "RobotWinStudio");
            }

            string? file = folder == null ? null : Path.Combine(folder, "state.key");
            lock (Gate)
            {
                if (_key != null && _keyFile == file) return _key;
                // without a place to keep it, the key is this process's: its files are read by it alone
                _key = (file == null ? null : Kept(file)) ?? Random();
                _keyFile = file;
                return _key;
            }
        }

        private static byte[] Random()
        {
            var key = new byte[KeyBytes];
            RandomNumberGenerator.Fill(key);
            return key;
        }

        /// <summary>The key in its file, made on first use; null when it can be neither read nor written.</summary>
        internal static byte[]? Kept(string file)
        {
            for (int attempt = 0; attempt < 200; attempt++)
            {
                string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    if (Read(file) is { } there) return there;
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    // One program at a time makes it. A move that is to fail where a file already stands is no guard: on Linux it looks first and moves then,
                    // and of two programs started together the later one's key took the place of the one the first had begun to sign with.
                    using var turn = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    if (Read(file) is { } made) return made;
                    var key = Random();
                    using (var s = OwnFile(temp)) s.Write(key, 0, key.Length);
                    File.Delete(file);   // it is never seen half written: one that is there is damaged
                    File.Move(temp, file);
                    return key;
                }
                catch (IOException) when (Directory.Exists(Path.GetDirectoryName(file)))
                {
                    TryDelete(temp);
                    Thread.Sleep(10);   // another program's turn
                }
                catch (IOException)
                {
                    return null;
                }
                catch (UnauthorizedAccessException)
                {
                    TryDelete(temp);
                    return null;
                }
            }

            return null;
        }

        private static byte[]? Read(string file)
        {
            if (!File.Exists(file)) return null;
            var kept = File.ReadAllBytes(file);
            return kept.Length == KeyBytes ? kept : null;
        }

        /// <summary>A new file only its user can read (on Windows the folder is the user's own already).</summary>
        private static FileStream OwnFile(string path)
        {
#if NET
            if (!OperatingSystem.IsWindows())
                return new FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
#endif
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // left behind: an empty or unused key, read by nothing
            }
        }
    }
}
