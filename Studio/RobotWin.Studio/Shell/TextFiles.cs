using System;
using System.IO;
using System.Text;

namespace RobotWin.Studio.Shell
{
    /// <summary>[k4-k5] Whether a file is text an editor can write back as it was.</summary>
    public static class TextFiles
    {
        /// <summary>
        /// Why a file cannot be edited as text: binary (a NUL byte in its first 8 KB) or not UTF-8 (a sketch saved as
        /// Windows-1254, say); null when it reads as UTF-8 (or UTF-16 with its mark) or does not exist.
        /// </summary>
        public static string? Unreadable(string path)
        {
            if (!File.Exists(path)) return null;
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return Lang.Of(ex);
            }

            if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF))) return null;   // UTF-16, read as such
            for (int i = 0; i < Math.Min(bytes.Length, 8192); i++)
            {
                if (bytes[i] == 0) return "ikili bir dosya, metin değil";
            }

            int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            try
            {
                new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
                return null;
            }
            catch (DecoderFallbackException)
            {
                return "UTF-8 değil (başka bir kodlamayla kaydedilmiş)";
            }
        }
    }
}
