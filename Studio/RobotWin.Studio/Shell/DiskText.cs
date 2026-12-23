using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [b61-kod-dosyasi] A text file on disk as the code page edits it: the text in the editor, the text the file held when
    /// it was read, and a mark of the file as it was then. The page used to write the whole text over the file 0.4 s after
    /// each keystroke without looking at it: what another editor or a git pull had put there in the meantime was lost. Now
    /// the file is written when asked, whole or not at all, in its own encoding and with its own line ends, and never over
    /// a change it has not shown.
    /// </summary>
    internal sealed class DiskText
    {
        private const string Missing = "";

        private Encoding _encoding = new UTF8Encoding(false);
        private string? _newline;   // the one line end the file uses; null when it has none or mixes them
        private string _seen = Missing;
        private (DateTime Time, long Length) _stamp;

        public DiskText(string path)
        {
            Path = System.IO.Path.GetFullPath(path);
            Saved = Text = string.Empty;
            Reload();
        }

        public string Path { get; private set; }

        /// <summary>The text as it is edited.</summary>
        public string Text { get; set; }

        /// <summary>The text the file held when it was last read or written here.</summary>
        public string Saved { get; private set; }

        public bool Unsaved => !Same(Text, Saved);

        /// <summary>The file as last read or written here (its hash; empty when it was not there).</summary>
        public string Seen => _seen;

        /// <summary>
        /// Whether the file holds something else than what was last read or written here. A file that is gone has nothing to
        /// lose. <paramref name="quick"/> trusts an unchanged time and length.
        /// </summary>
        public bool ChangedOutside(bool quick = false)
        {
            var info = new FileInfo(Path);
            if (!info.Exists) return false;
            if (quick && _seen != Missing && (info.LastWriteTimeUtc, info.Length) == _stamp) return false;
            if (Hash(Bytes(Path)) != _seen) return true;
            _stamp = (info.LastWriteTimeUtc, info.Length);
            return false;
        }

        /// <summary>The text the file holds now.</summary>
        public string OnDisk() => File.Exists(Path) ? Decode(Bytes(Path)).Text : string.Empty;

        /// <summary>Takes the file as it is now; what was typed goes.</summary>
        public void Reload()
        {
            if (!File.Exists(Path))
            {
                _seen = Missing;
                Saved = Text = string.Empty;
                return;
            }

            Mark(Bytes(Path));
            Text = Saved;
        }

        /// <summary>Writes the text: whole, through a temporary file, in the file's own encoding and with its own line ends.</summary>
        public void Save()
        {
            string text = _newline == null ? Text : Text.Replace("\r\n", "\n").Replace("\n", _newline);
            byte[] bytes = _encoding.GetPreamble().Concat(_encoding.GetBytes(text)).ToArray();
            SafeFile.WriteAllBytes(Path, bytes);
            string edited = Text;
            Mark(bytes);
            Text = edited;   // the caret's text keeps the line ends it was typed with
            Saved = edited;
        }

        /// <summary>Text typed in an earlier run, on the file as it was then: a change of the file since is still seen.</summary>
        public void Take(string text, string seen)
        {
            Text = text;
            _seen = seen;
            _stamp = default;
        }

        internal void MovedTo(string path) => Path = System.IO.Path.GetFullPath(path);

        /// <summary>Two texts that differ in nothing but their line ends are the same.</summary>
        public static bool Same(string a, string b) =>
            a == b || a.Replace("\r\n", "\n") == b.Replace("\r\n", "\n");

        private void Mark(byte[] bytes)
        {
            (Saved, _encoding) = Decode(bytes);
            int crlf = 0, lf = 0;
            for (int i = 0; i < Saved.Length; i++)
            {
                if (Saved[i] != '\n') continue;
                if (i > 0 && Saved[i - 1] == '\r') crlf++;
                else lf++;
            }

            _newline = crlf > 0 && lf == 0 ? "\r\n" : lf > 0 && crlf == 0 ? "\n" : null;
            _seen = Hash(bytes);
            var info = new FileInfo(Path);
            _stamp = (info.LastWriteTimeUtc, info.Length);
        }

        private static (string Text, Encoding Encoding) Decode(byte[] bytes)
        {
            foreach (var e in new Encoding[] { new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode })
            {
                byte[] mark = e.GetPreamble();
                if (bytes.Length >= mark.Length && bytes.AsSpan(0, mark.Length).SequenceEqual(mark)) return (e.GetString(bytes, mark.Length, bytes.Length - mark.Length), e);
            }

            var plain = new UTF8Encoding(false);
            return (plain.GetString(bytes), plain);
        }

        /// <summary>Read while another editor may have it open.</summary>
        private static byte[] Bytes(string path)
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var m = new MemoryStream();
            f.CopyTo(m);
            return m.ToArray();
        }

        private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>
    /// [b61-kod-dosyasi] The files on disk with text not saved yet, whichever is on the page. What is typed is also kept in
    /// the app's own folder a moment later, so a crash or a power cut does not take it.
    /// </summary>
    internal sealed class DiskTexts
    {
        private readonly Dictionary<string, DiskText> _open = new Dictionary<string, DiskText>(StringComparer.OrdinalIgnoreCase);
        private readonly string? _drafts;
        private readonly Func<int, bool> _running;

        /// <param name="drafts">The folder of the unsaved texts; null keeps none.</param>
        /// <param name="running">Whether a process of the app is still running: its texts are its own.</param>
        public DiskTexts(string? drafts = null, Func<int, bool>? running = null)
        {
            _drafts = drafts;
            _running = running ?? (_ => false);
        }

        /// <summary>A file for editing: its unsaved text when it has one, else the file as it is now.</summary>
        public DiskText Open(string path)
        {
            string full = Path.GetFullPath(path);
            if (_open.TryGetValue(full, out var t))
            {
                if (!t.Unsaved && t.ChangedOutside(quick: true)) t.Reload();
                return t;
            }

            return _open[full] = new DiskText(full);
        }

        /// <summary>A file that was opened, as it was left; null when it was not.</summary>
        public DiskText? Peek(string path) => _open.TryGetValue(Path.GetFullPath(path), out var t) ? t : null;

        /// <summary>A file's text as the user sees it: with what was typed, saved or not.</summary>
        public string TextOf(string path)
        {
            string full = Path.GetFullPath(path);
            return _open.TryGetValue(full, out var t) && t.Unsaved ? t.Text : File.Exists(full) ? new DiskText(full).Text : string.Empty;
        }

        public bool IsUnsaved(string path) => _open.TryGetValue(Path.GetFullPath(path), out var t) && t.Unsaved;

        /// <summary>The files with unsaved text, all of them or those in a folder.</summary>
        public IReadOnlyList<DiskText> Unsaved(string? folder = null) =>
            _open.Values.Where(t => t.Unsaved && (folder == null || Under(t.Path, folder))).OrderBy(t => t.Path, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>A file or a folder is gone: so is what was typed in it.</summary>
        public void Forget(string path)
        {
            foreach (var key in _open.Keys.Where(k => Under(k, path)).ToList()) _open.Remove(key);
        }

        /// <summary>A file or a folder has another name: what was typed goes with it.</summary>
        public void Moved(string from, string to)
        {
            string a = Path.GetFullPath(from), b = Path.GetFullPath(to);
            foreach (var (key, t) in _open.Where(o => Under(o.Key, a)).ToList())
            {
                _open.Remove(key);
                t.MovedTo(b + key.Substring(a.Length));
                _open[t.Path] = t;
            }
        }

        private static bool Under(string path, string folder)
        {
            string f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
            return path.Equals(f, StringComparison.OrdinalIgnoreCase) || path.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------------- kept through a crash

        private sealed record Draft(string Path, string Text, string Seen);

        private static string DraftName(string path, int process) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant()))).Substring(0, 24) + "-" + process.ToString(CultureInfo.InvariantCulture) + ".json";

        private static int? ProcessOf(string draft)
        {
            string name = Path.GetFileNameWithoutExtension(draft);
            return int.TryParse(name.Substring(name.LastIndexOf('-') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? p : null;
        }

        /// <summary>Writes the unsaved texts aside and takes away those of files saved since.</summary>
        public void KeepDrafts()
        {
            if (_drafts == null) return;
            var unsaved = Unsaved();
            if (unsaved.Count == 0 && !Directory.Exists(_drafts)) return;
            Directory.CreateDirectory(_drafts);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in unsaved)
            {
                string name = DraftName(t.Path, Environment.ProcessId);
                names.Add(name);
                SafeFile.WriteAllText(Path.Combine(_drafts, name), JsonSerializer.Serialize(new Draft(t.Path, t.Text, t.Seen)));
            }

            foreach (var f in Directory.GetFiles(_drafts, "*-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".json"))
                if (!names.Contains(Path.GetFileName(f))) File.Delete(f);
        }

        /// <summary>At an orderly end: the user has said what happens to each text.</summary>
        public void DropDrafts()
        {
            if (_drafts == null || !Directory.Exists(_drafts)) return;
            foreach (var f in Directory.GetFiles(_drafts, "*-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".json")) File.Delete(f);
        }

        /// <summary>The texts a run that ended without closing had not saved, back as unsaved; the files they belong to.</summary>
        public IReadOnlyList<DiskText> TakeDrafts()
        {
            var taken = new List<DiskText>();
            if (_drafts == null || !Directory.Exists(_drafts)) return taken;
            // this run has written none yet: a file under its own number is from an earlier process that had it
            var left = Directory.GetFiles(_drafts, "*-*.json").Where(f => !(ProcessOf(f) is { } p && p != Environment.ProcessId && _running(p))).OrderBy(File.GetLastWriteTimeUtc).ToList();
            foreach (var f in left)
            {
                try
                {
                    if (JsonSerializer.Deserialize<Draft>(File.ReadAllText(f)) is not { Path.Length: > 0 } d) continue;
                    var t = Open(d.Path);
                    if (DiskText.Same(t.Saved, d.Text)) continue;
                    t.Take(d.Text, d.Seen);
                    if (!taken.Contains(t)) taken.Add(t);
                }
                catch (JsonException)
                {
                    SafeFile.SetAside(f);
                }
            }

            KeepDrafts();   // under this run's number before the old ones go
            foreach (var f in left.Where(f => ProcessOf(f) != Environment.ProcessId)) File.Delete(f);
            return taken;
        }
    }
}
