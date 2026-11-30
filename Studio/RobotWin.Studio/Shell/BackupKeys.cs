using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [backup-id] Whose copies a backup holds. A saved file: its name with a short hash of its full path ("robot~3f9a1c2e"),
    /// the same every run. An unsaved document: its title with its own id for this run. Keyed by the name alone, two
    /// robot.rwproj in different folders shared one history and a restore could put one over the other, and two unsaved
    /// "Yeni Devre" autosaved into one file (K2 of the 0.8.0 review).
    /// </summary>
    internal static class BackupKeys
    {
        public static string SafeName(string title)
        {
            string safe = new string(title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
            return safe.Length == 0 ? "Adsız" : safe;
        }

        public static string KeyOf(string? filePath, string title, string documentId)
        {
            if (string.IsNullOrEmpty(filePath)) return SafeName(title) + "~" + documentId;
            string full;
            try
            {
                full = Path.GetFullPath(filePath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                full = filePath!;
            }

            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(full.ToLowerInvariant()));
            return SafeName(Path.GetFileNameWithoutExtension(filePath)!) + "~" + BitConverter.ToString(hash, 0, 4).Replace("-", string.Empty).ToLowerInvariant();
        }
    }
}
