using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [b61-kod-dosyasi] Files on disk in the code page (Shell/DiskText.cs). They are written on Ctrl+S, before a build and
    /// when the app closes and is told to, never while typing (unless Ayarlar → Kaydetme says so). A file changed by another program is shown
    /// again at once when nothing was typed in it here; else its title says so and the save asks which text stays.
    /// </summary>
    public partial class CodePage
    {
        private readonly DiskTexts _disk = new DiskTexts(Unattended.Active ? null : Path.Combine(UserDirs.Roaming, "RobotWinStudio", "code-drafts"), Backups.IsRunning);
        private readonly DispatcherTimer _lookTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        private readonly Dictionary<string, TextBlock> _leaves = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private FileSystemWatcher? _watcher;
        private string _shownFiles = string.Empty;

        /// <summary>The open file's place on disk; null for a board's own code.</summary>
        private string? DiskPath => _folder is DiskCode d && _file != null ? d.FullPath(_file) : null;

        private void InitDisk()
        {
            _saveTimer.Tick += (_, _) =>
            {
                _saveTimer.Stop();
                if (AppSettings.Current.SaveCodeWhileTyping && DiskPath is { } path && _disk.IsUnsaved(path)) SaveFile(_disk.Open(path), ask: false);
                TryDisk(_disk.KeepDrafts);
            };
            _lookTimer.Tick += (_, _) =>
            {
                _lookTimer.Stop();
                LookAtDisk();
            };
            Loaded += (_, _) =>
            {
                if (Window.GetWindow(this) is { } w)
                {
                    w.Activated -= OnWindowActivated;
                    w.Activated += OnWindowActivated;
                }
            };
        }

        private void OnWindowActivated(object? sender, EventArgs e) => LookAtDisk();

        /// <summary>Does something with the disk; a problem goes to the status line.</summary>
        private static bool TryDisk(Action work)
        {
            try
            {
                work();
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is OperationCanceledException)
            {
                W.Status = Lang.Of(ex);
                return false;
            }
        }

        // ---------------------------------------------------------------- saving

        /// <summary>
        /// Writes a file's text. One that changed on disk since it was read is asked about (or left, when
        /// <paramref name="ask"/> is false). False when it is not saved.
        /// </summary>
        private bool SaveFile(DiskText t, bool ask = true)
        {
            try
            {
                if (t.ChangedOutside())
                {
                    if (!ask)
                    {
                        ShowFileTitle();
                        return false;
                    }

                    switch (TextConflictWindow.Ask(OwnerWindow, t.Path, t.OnDisk(), t.Text))
                    {
                        case TextConflict.Disk:
                            t.Reload();
                            ShowAgain(t);
                            break;
                        case TextConflict.Mine:
                            Backups.KeepPrevious(t.Path, always: true);   // the other text stays among the backups
                            t.Save();
                            break;
                        default:
                            return false;
                    }
                }
                else if (t.Unsaved)
                {
                    t.Save();
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                W.Status = "Kaydedilemedi: " + Lang.Of(ex);
                return false;
            }

            TryDisk(_disk.KeepDrafts);
            ShowMark(t.Path);
            ShowFileTitle();
            return true;
        }

        /// <summary>Saves what was typed in a folder on disk, before a build reads it. False when a file was left unsaved.</summary>
        private bool SaveFolder(CodeFolder folder) => folder is not DiskCode d || _disk.Unsaved(d.Folder).All(t => SaveFile(t));

        /// <summary>When the app closes: asks about the files with unsaved text. False to stay.</summary>
        internal bool ConfirmUnsaved()
        {
            var unsaved = _disk.Unsaved();
            if (unsaved.Count == 0) return true;
            int answer = Dialog.Show(OwnerWindow!, "Kaydedilmemiş kod", string.Join("\n", unsaved.Take(12).Select(t => t.Path)) + (unsaved.Count > 12 ? "\n…" : string.Empty), "Kaydet", "Kaydetme", "Vazgeç");
            return answer == 0 ? unsaved.All(t => SaveFile(t)) : answer == 1;
        }

        internal void DropDrafts() => TryDisk(_disk.DropDrafts);

        /// <summary>After a run that ended without closing: what had not been saved comes back, and a notice opens it.</summary>
        internal void TakeDrafts(Action show)
        {
            IReadOnlyList<DiskText> back = Array.Empty<DiskText>();
            if (!TryDisk(() => back = _disk.TakeDrafts()) || back.Count == 0) return;
            var first = back[0];
            Notices.Show(Lang.T($"Kaydedilmemiş kod geri geldi: {string.Join(", ", back.Select(t => Path.GetFileName(t.Path)))}"), NoticeKind.Info, Lang.T("Aç"), () =>
            {
                show();
                Refresh();
                var folder = _folders.OfType<DiskCode>().FirstOrDefault(d => first.Path.StartsWith(d.Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                if (folder == null) return false;
                Open(folder, CodeFolder.Normalize(Path.GetRelativePath(folder.Folder, first.Path)), rebuild: true);
                return true;
            });
        }

        // ---------------------------------------------------------------- changes from outside

        /// <summary>Watches the open folder; the page also looks when its window comes to the front.</summary>
        private void WatchFolder()
        {
            string? folder = (_folder as DiskCode)?.Folder;
            if (string.Equals(_watcher?.Path, folder, StringComparison.OrdinalIgnoreCase)) return;
            _watcher?.Dispose();
            _watcher = null;
            if (folder == null || !Directory.Exists(folder)) return;
            try
            {
                var w = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size };
                void Seen(object? s, FileSystemEventArgs e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    _lookTimer.Stop();
                    _lookTimer.Start();   // once a burst of writes is over
                }));
                w.Changed += Seen;
                w.Created += Seen;
                w.Deleted += Seen;
                w.Renamed += (s, e) => Seen(s, e);
                w.EnableRaisingEvents = true;
                _watcher = w;
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is PlatformNotSupportedException)
            {
                // a place that cannot be watched: looked at when the window comes to the front
            }
        }

        private void LookAtDisk()
        {
            if (_folder is not DiskCode d) return;
            TryDisk(() =>
            {
                if (DiskPath is { } path && _unreadable == null)
                {
                    var t = _disk.Peek(path);
                    if (t != null && !t.Unsaved && t.ChangedOutside(quick: true))
                    {
                        t.Reload();
                        ShowAgain(t);
                        W.Status = Path.GetFileName(path) + " diskte değişti, yeniden okundu";
                    }

                    ShowFileTitle();
                }

                if (FilesOf(d) != _shownFiles) BuildTree();
            });
        }

        private static string FilesOf(DiskCode d) => Directory.Exists(d.Folder) ? string.Join("|", d.Files.Concat(d.EmptyFolders)) : string.Empty;

        /// <summary>The open file's text again, the view and the caret where they were.</summary>
        private void ShowAgain(DiskText t)
        {
            if (!string.Equals(DiskPath, t.Path, StringComparison.OrdinalIgnoreCase)) return;
            int caret = Editor.Box.CaretIndex;
            double top = Editor.Box.VerticalOffset;
            bool was = _loading;
            _loading = true;
            Editor.Text = t.Text;
            _loading = was;
            Editor.Box.CaretIndex = Math.Min(caret, Editor.Box.Text.Length);
            Editor.Box.ScrollToVerticalOffset(top);
            UpdateBuildState();
            UpdateDebug();
        }

        /// <summary>
        /// --selftest: on the page itself. Typing leaves the file as it is, a file changed elsewhere is not written over and is
        /// read again when nothing was typed, and a save keeps the file's line ends. Empty when all hold.
        /// </summary>
        internal string DiskCheck(string folder, Action<int> wait)
        {
            string path = Path.Combine(folder, Path.GetFileName(folder) + ".ino");
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, "int a = 1;\r\n");
            SessionFolders.Add(folder);
            var answers = Dialog.Unanswered;
            int asked = 0;
            Dialog.Unanswered = _ => asked++;
            try
            {
                Refresh();
                Open(_folders.OfType<DiskCode>().First(d => d.Folder == Path.GetFullPath(folder)), Path.GetFileName(path), rebuild: true);
                Editor.Text = "int a = 2;\n";
                wait(700);
                if (File.ReadAllText(path) != "int a = 1;\r\n") return "typing wrote the file";
                File.WriteAllText(path, "int a = 3;\r\n");
                wait(500);
                if (SaveFile(_disk.Open(path)) || asked != 1 || File.ReadAllText(path) != "int a = 3;\r\n" || Editor.Text != "int a = 2;\n") return "a change made elsewhere was not asked about";
                File.WriteAllText(path, "int a = 1;\r\n");
                if (!SaveFile(_disk.Open(path)) || File.ReadAllText(path) != "int a = 2;\r\n") return "the save: " + File.ReadAllText(path);
                File.WriteAllText(path, "int a = 4;\r\n");
                wait(700);
                return Editor.Text == "int a = 4;\r\n" ? string.Empty : "the file changed elsewhere is not shown again";
            }
            finally
            {
                Dialog.Unanswered = answers;
                SessionFolders.Remove(folder);
                _watcher?.Dispose();
                _watcher = null;
            }
        }

        // ---------------------------------------------------------------- marks

        private void ShowFileTitle()
        {
            FileTitle.Inlines.Clear();
            if (_folder == null) return;
            FileTitle.Inlines.Add(new Run(_folder.Title + "  ›  " + (_file ?? string.Empty)));
            void Mark(string text, string brush)
            {
                var run = new Run(text);
                run.SetResourceReference(TextElement.ForegroundProperty, brush);
                FileTitle.Inlines.Add(run);
            }

            if (DiskPath is { } path && _disk.IsUnsaved(path))
            {
                Mark(" ●", "B.Accent");
                bool changed = false;
                TryDisk(() => changed = _disk.Open(path).ChangedOutside(quick: true));
                if (changed) Mark("  ·  " + Lang.T("diskte değişti"), "B.Warning");
            }

            FileTitle.Inlines.Add(new Run((_unreadable != null ? "  ·  " + Lang.T("salt okunur") : string.Empty) + "     " + (_folder is BoardCode ? Lang.T(_folder.Subtitle) : _folder.Subtitle)));
        }

        /// <summary>The dot of a file with unsaved text, in the explorer.</summary>
        private void ShowMark(string path)
        {
            if (_leaves.TryGetValue(path, out var mark)) mark.Text = _disk.IsUnsaved(path) ? " ●" : string.Empty;
        }
    }
}
