using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Editor;
using RobotWin.Studio.Firmware;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// "Kod" page: a code workspace like an editor's explorer. "Kartlar" lists every programmable board of the project and
    /// of the open world (Uno, Nano, ESP32), each with its own sketch of any number of files and folders; "Kod
    /// klasörlerim" holds folders on disk (new ones, or any folder opened from elsewhere). Any folder can be built and
    /// written to any board, saved elsewhere on disk or exported as a zip. Built with the real toolchains and run on the
    /// emulated board.
    /// </summary>
    public partial class CodePage : UserControl
    {
        private readonly List<CodeTarget> _targets = new List<CodeTarget>();
        private readonly List<CodeFolder> _folders = new List<CodeFolder>();
        private CodeFolder? _folder;
        private string? _file;
        private CodeTarget? _target;
        private bool _loading;
        private CancellationTokenSource? _build;
        private long _serialShown;
        private List<CodeDiagnostic> _diagnostics = new List<CodeDiagnostic>();
        private readonly System.Windows.Threading.DispatcherTimer _saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };

        /// <summary>Where new code folders go: Belgeler\RobotWin\Kod.</summary>
        public static string WorkspaceRoot => UserDirs.Named(AppSettings.Current.ProjectFolder, "Kod", "Code");

        public CodePage()
        {
            InitializeComponent();
            TemplateBox.ItemsSource = new[] { "Şablon seç…" }.Concat(SketchTemplates.All.Select(t => t.Name)).ToList();
            TemplateBox.SelectedIndex = 0;
            Editor.TextChanged += OnTextChanged;
            Editor.Box.SelectionChanged += (_, _) => ShowCaret(null);
            InitPinProbe();   // [crossprobe] the pin under the caret and what it is wired to (Pages/CodePage.PinProbe.cs)
            W.DocumentReplaced += (_, _) => Dispatcher.BeginInvoke(new Action(Refresh));
            W.ActiveDocumentChanged += (_, _) =>
            {
                if (IsVisible) Refresh();
            };
            W.DocumentChanged += (_, _) =>
            {
                if (IsVisible) Refresh();
            };
            W.Simulation.SerialReceived += (_, _) => Dispatcher.BeginInvoke(new Action(UpdateSerial));
            W.Simulation.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SimulationSession.State)) UpdateSerial();
            };
            InitDisk();   // [b61-kod-dosyasi] files on disk: saved when asked (Pages/CodePage.Disk.cs)
            PreviewKeyDown += OnKeys;
            WireDebugger();   // [debug] Pages/CodePage.Debug.cs
            InitCompletion();   // [code] Pages/CodePage.Libraries.cs
            InitDock();   // [dock] Pages/CodePage.Layout.cs
            Libraries.LibraryManager.Changed += (_, _) => Dispatcher.BeginInvoke(new Action(LibrariesChanged));
        }

        private static Workspace W => Workspace.Current;

        private string Fqbn => _target?.Fqbn ?? (_folder?.Board?.Fqbn) ?? "arduino:avr:uno";

        public void OnShown()
        {
            Refresh();
            LookAtDisk();
            UpdateSerial();
            Editor.Focus();
        }

        // ================================================================ boards and folders

        /// <summary>[guide] Raised after code was written to a board, built, and its circuit or world started.</summary>
        internal event Action<CodeTarget>? Uploaded;

        internal CodeTarget? CurrentTarget => _target;

        internal string EditorText => Editor.Text;

        internal FrameworkElement UploadButtonElement => UploadButton;

        /// <summary>[guide] "Karta yükle ve çalıştır" for the open folder.</summary>
        internal void Upload() => OnUpload(this, new RoutedEventArgs());

        /// <summary>[guide] Picks a board (by its key) and opens its own code.</summary>
        internal bool ShowBoard(string key)
        {
            Refresh();
            var t = _targets.FirstOrDefault(x => x.Key == key);
            if (t == null) return false;
            _loading = true;
            _target = t;
            TargetBox.SelectedItem = t;
            _loading = false;
            LibrariesChanged();
            var own = _folders.FirstOrDefault(f => f.Board == t);
            if (own != null) Open(own, own.MainFile, rebuild: true);
            UpdateTargetText();
            UpdateBuildState();
            return true;
        }

        /// <summary>[guide] Selects a group of the first match in the editor, scrolled into view, so typing replaces it.</summary>
        internal void SelectInEditor(System.Text.RegularExpressions.Regex pattern, int group)
        {
            var m = pattern.Match(Editor.Text);
            if (!m.Success || m.Groups.Count <= group) return;
            var g = m.Groups[group];
            Editor.Box.Select(g.Index, g.Length);
            int line = Editor.Box.GetLineIndexFromCharacterIndex(g.Index);
            if (line >= 0) Editor.Box.ScrollToLine(line);
            Editor.Focus();
        }

        /// <summary>[guide] Replaces the first match in the editor (as typing would: undoable, the build state follows).</summary>
        internal void ReplaceInEditor(System.Text.RegularExpressions.Regex pattern, string replacement)
        {
            var m = pattern.Match(Editor.Text);
            if (!m.Success) return;
            Editor.Box.Select(m.Index, m.Length);
            Editor.Box.SelectedText = replacement;
            Editor.Box.Select(m.Index + replacement.Length, 0);
            Editor.Focus();
        }

        /// <summary>[proje-gezinme] A world board (its object's id) the next refresh shows, as the explorer or a menu asked.</summary>
        private string? _wantBoard;

        /// <summary>[proje-gezinme] The next time the page is shown, this world board's code is the one open.</summary>
        internal void WantBoard(string objectId) => _wantBoard = objectId;

        /// <summary>[proje-gezinme] A board by its key ("p:U1", "d:O1:U1") the next refresh shows.</summary>
        private string? _wantKey;

        /// <summary>[proje-gezinme] The next time the page is shown, the board with this key is the one open.</summary>
        internal void WantKey(string key) => _wantKey = key;

        /// <summary>[proje-gezinme] The world board whose code is open (its object's id), or null.</summary>
        internal string? OpenWorldBoard()
        {
            string? key = _target?.Key;
            if (key == null) return null;
            if (key.StartsWith("w:", StringComparison.Ordinal)) return key.Substring(2);
            if (key.StartsWith("d:", StringComparison.Ordinal) && key.IndexOf(':', 2) is int end and > 2) return key.Substring(2, end - 2);
            return null;
        }

        /// <summary>Keys of the boards the page offers ("p:U1", "w:O3" …), for checks.</summary>
        internal List<string> TargetKeys() => FindTargets().Select(t => t.Key).ToList();

        /// <summary>
        /// [proje-gezinme] The programmable boards of the document in hand, each once: a circuit's own boards (its Montaj's
        /// are the same ones); a world's boards (a board of that world opened in the circuit editors is listed once, as the
        /// world's). Never another open world's, nor the last circuit's while a world is in hand: listed as a "project"
        /// board as well, a world's board opened for editing stood twice in the list, and another world's boards mixed in.
        /// </summary>
        private List<CodeTarget> FindTargets()
        {
            var list = new List<CodeTarget>();
            var active = W.ActiveDocument;
            bool projectBoards = (active.Kind == DocumentKind.Design && !active.IsEmbedded) || (active.IsMontaj && active.OwnerProject == W.DesignDocument);
            foreach (var p in projectBoards ? W.Schematic.Parts : Enumerable.Empty<RobotTwin.CoreSim.Design.SchematicPart>())
            {
                var def = W.Library.Find(p.PartId);
                string? fqbn = def != null && def.Symbol == SymbolKind.Board ? ArduinoCompiler.FqbnFor(def.Id) : null;
                if (fqbn == null) continue;
                var part = p;
                list.Add(new CodeTarget("p:" + p.RefDes, $"{p.RefDes} · {def!.Name}", "proje", fqbn,
                    () => W.Project.FirmwareFor(part.RefDes),
                    () => W.FirmwareFor(part.RefDes, fqbn),
                    status => W.MarkFirmwareChanged(status),
                    BuiltinSource(part.Parameters)) { Parameters = part.Parameters });
            }

            var worldDoc = active.Kind == DocumentKind.World ? active : active.OwnerWorld;
            var world = worldDoc?.World;
            if (world != null)
            {
                void Dirty(string? status)
                {
                    worldDoc!.IsDirty = true;
                    if (status != null) W.Status = status;
                }

                foreach (var o in world.Objects)
                {
                    // [assembly] A Montaj's boards are its projects' boards: their code is written in the project
                    // (listed above, or in that project's tab), and the Montaj takes it when it is opened.
                    if (world.IsAssembly && (o.ProjectRef != null || (o.Kind == WorldObjectKind.Board && world.FindDesign(o.DesignId)?.Package.Schematic.ProjectId is { Length: > 0 } bp && world.SourceOf(bp) != null))) continue;
                    if (o.PartId != null && W.Library.Find(o.PartId) is { Symbol: SymbolKind.Board } def && ArduinoCompiler.FqbnFor(def.Id) is { } fqbn)
                    {
                        var obj = o;
                        list.Add(new CodeTarget("w:" + o.Id, o.Name, world.Title, fqbn,
                            () => obj.Firmware,
                            () => obj.Firmware = new FirmwareSource { BoardRefDes = obj.Id, Target = fqbn },
                            Dirty, BuiltinSource(obj.Parameters)) { Parameters = obj.Parameters });
                    }
                    else if (o.Kind == WorldObjectKind.Board && world.FindDesign(o.DesignId) is { } design && world.Objects.First(x => x.DesignId == o.DesignId) == o)
                    {
                        // A board design: each programmable board in it (shared by every copy of the design).
                        foreach (var p in design.Package.Schematic.Parts)
                        {
                            var pdef = W.Library.Find(p.PartId);
                            if (pdef?.Symbol != SymbolKind.Board || ArduinoCompiler.FqbnFor(pdef.Id) is not { } dfqbn) continue;
                            var pkg = design.Package;
                            var part = p;
                            list.Add(new CodeTarget("d:" + o.Id + ":" + p.RefDes, $"{o.Name} · {p.RefDes}", world.Title, dfqbn,
                                () => pkg.FirmwareFor(part.RefDes),
                                () =>
                                {
                                    var fw = new FirmwareSource { BoardRefDes = part.RefDes, Target = dfqbn };
                                    pkg.Firmware.Add(fw);
                                    return fw;
                                },
                                Dirty, BuiltinSource(part.Parameters)) { Parameters = part.Parameters });
                        }
                    }
                }
            }

            return list;
        }

        /// <summary>The source of a board's built-in program ("builtin:servo-sweep.hex" → servo-sweep.ino), if there is one.</summary>
        private static string? BuiltinSource(IDictionary<string, string> parameters)
        {
            if (!parameters.TryGetValue("firmware", out var fw) || !fw.StartsWith("builtin:", StringComparison.OrdinalIgnoreCase)) return null;
            string ino = Path.Combine(AppContext.BaseDirectory, "Firmware", Path.ChangeExtension(fw.Substring(8), ".ino"));
            return File.Exists(ino) ? Shell.Lang.Code(File.ReadAllText(ino)) : null;   // [lang] its comments in the language in use
        }

        private void Refresh()
        {
            string? keepTarget = _target?.Key;
            string? keepFolder = (_folder as BoardCode)?.Target.Key ?? (_folder as DiskCode)?.Folder;
            string? keepFile = _file;
            _targets.Clear();
            _targets.AddRange(FindTargets());
            _folders.Clear();
            _folders.AddRange(_targets.Select(t => new BoardCode(t)));
            foreach (var dir in DiskFolders()) _folders.Add(new DiskCode(dir, _disk));

            _loading = true;
            // the box says only that there is none (its 260 px cut the long line short in English); the page's empty state and
            // the tip say what to add
            TargetBox.ItemsSource = _targets.Count > 0 ? _targets : (System.Collections.IEnumerable)new[] { "(programlanabilir kart yok)" };
            TargetBox.ToolTip = _targets.Count > 0 ? null : Lang.T("(programlanabilir kart yok)");
            var wanted = _wantKey != null ? _targets.FirstOrDefault(t => t.Key == _wantKey)
                : _wantBoard == null ? null
                : _targets.FirstOrDefault(t => t.Key == "w:" + _wantBoard || t.Key.StartsWith("d:" + _wantBoard + ":", StringComparison.Ordinal));
            _wantBoard = null;
            _wantKey = null;
            if (wanted != null) keepFolder = null;   // the board's own folder, not the one open before
            _target = wanted ?? _targets.FirstOrDefault(t => t.Key == keepTarget) ?? _targets.FirstOrDefault();
            TargetBox.SelectedItem = (object?)_target ?? TargetBox.Items[0];
            _loading = false;

            var folder = _folders.FirstOrDefault(f => (f as BoardCode)?.Target.Key == keepFolder || (f as DiskCode)?.Folder == keepFolder)
                         ?? _folders.FirstOrDefault(f => f is BoardCode b && b.Target == _target) ?? _folders.FirstOrDefault();
            _folder = folder;
            BuildTree();
            Open(folder, folder != null && keepFile != null && folder.Files.Contains(keepFile) ? keepFile : folder?.MainFile);
        }

        /// <summary>Folders shown for this run only (snapshots), never written to the settings.</summary>
        internal static readonly List<string> SessionFolders = new List<string>();

        /// <summary>The workspace's folders and the ones opened from elsewhere.</summary>
        private static IEnumerable<string> DiskFolders()
        {
            foreach (var d in SessionFolders) yield return d;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(WorkspaceRoot))
                foreach (var d in Directory.GetDirectories(WorkspaceRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    if (seen.Add(Path.GetFullPath(d))) yield return d;
            foreach (var d in AppSettings.Current.CodeFolders)
                if (Directory.Exists(d) && seen.Add(Path.GetFullPath(d))) yield return d;
        }

        // ================================================================ explorer

        private void BuildTree()
        {
            _loading = true;
            _leaves.Clear();
            Explorer.Items.Clear();
            var boards = Group("KARTLAR");
            foreach (var f in _folders.OfType<BoardCode>()) boards.Items.Add(FolderNode(f));
            if (boards.Items.Count == 0) boards.Items.Add(new TreeViewItem { Header = Muted("(kart yok)"), Focusable = false });
            var disk = Group("KOD KLASÖRLERİM");
            foreach (var f in _folders.OfType<DiskCode>()) disk.Items.Add(FolderNode(f));
            if (disk.Items.Count == 0) disk.Items.Add(new TreeViewItem { Header = Muted("Klasör yok"), Focusable = false });
            Explorer.Items.Add(boards);
            Explorer.Items.Add(disk);
            TryDisk(() => _shownFiles = _folder is DiskCode open ? FilesOf(open) : string.Empty);
            _loading = false;
        }

        private TreeViewItem Group(string title) =>
            new TreeViewItem { Header = new TextBlock { Text = title, FontSize = Shell.TypeScale.Caption, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("B.TextMuted") }, IsExpanded = true, Focusable = false };

        private TextBlock Muted(string text) => new TextBlock { Text = text, Foreground = (Brush)FindResource("B.TextMuted"), FontSize = 12 };

        private sealed class Node
        {
            public Node(CodeFolder folder, string? path, bool isDir)
            {
                Folder = folder;
                Path = path;
                IsDir = isDir;
            }

            public CodeFolder Folder { get; }

            /// <summary>Null for the folder itself.</summary>
            public string? Path { get; }

            public bool IsDir { get; }
        }

        private TreeViewItem FolderNode(CodeFolder f)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new TextBlock { Text = f is BoardCode ? "▣ " : "▤ ", Foreground = (Brush)FindResource(f is BoardCode ? "B.AccentText" : "B.TextSecondary") });
            head.Children.Add(new TextBlock { Text = f.Title, Foreground = (Brush)FindResource("B.Text") });
            head.Children.Add(new TextBlock { Text = "  " + (f is BoardCode b ? b.Subtitle : string.Empty), Foreground = (Brush)FindResource("B.TextMuted"), FontSize = Shell.TypeScale.Caption });
            var item = new TreeViewItem { Header = head, Tag = new Node(f, null, true), ToolTip = f.Subtitle, IsExpanded = f == _folder };
            // Files and folders as a tree.
            var dirs = new Dictionary<string, TreeViewItem>(StringComparer.Ordinal) { [string.Empty] = item };
            TreeViewItem Dir(string path)
            {
                if (dirs.TryGetValue(path, out var d)) return d;
                int slash = path.LastIndexOf('/');
                var parent = Dir(slash < 0 ? string.Empty : path.Substring(0, slash));
                d = new TreeViewItem { Header = Label("📁 ", path.Substring(slash + 1)), Tag = new Node(f, path, true), IsExpanded = true };
                parent.Items.Add(d);
                dirs[path] = d;
                return d;
            }

            IReadOnlyList<string> files;
            try
            {
                files = f.Files;
                foreach (var empty in f.EmptyFolders) Dir(empty);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                files = Array.Empty<string>();
            }

            foreach (var path in files)
            {
                int slash = path.LastIndexOf('/');
                var parent = Dir(slash < 0 ? string.Empty : path.Substring(0, slash));
                string name = path.Substring(slash + 1);
                var label = Label(path == f.MainFile ? "★ " : "   ", name);
                if (f is DiskCode onDisk)
                {
                    var mark = new TextBlock { Foreground = (Brush)FindResource("B.AccentText") };
                    label.Children.Add(mark);
                    string full = onDisk.FullPath(path);
                    _leaves[full] = mark;
                    ShowMark(full);
                }

                var leaf = new TreeViewItem { Header = label, Tag = new Node(f, path, false), ToolTip = path == f.MainFile ? "Ana dosya (setup / loop)" : path };
                if (f == _folder && path == _file) leaf.IsSelected = true;
                parent.Items.Add(leaf);
            }

            return item;
        }

        private StackPanel Label(string mark, string text)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal };
            s.Children.Add(new TextBlock { Text = mark, Foreground = (Brush)FindResource("B.TextMuted"), FontSize = Shell.TypeScale.Caption });
            s.Children.Add(new TextBlock { Text = text, Foreground = (Brush)FindResource("B.Text") });
            return s;
        }

        private void OnExplorerPick(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (_loading || Explorer.SelectedItem is not TreeViewItem { Tag: Node n }) return;
            if (n.IsDir)
            {
                if (n.Folder != _folder) Open(n.Folder, n.Folder.MainFile);
                return;
            }

            if (n.Folder != _folder || n.Path != _file) Open(n.Folder, n.Path);
        }

        /// <summary>Shows a file of a folder in the editor (a board's folder also picks that board to upload to).</summary>
        private void Open(CodeFolder? folder, string? file, bool rebuild = false)
        {
            string? before = DiskPath;
            _folder = folder;
            _file = file;
            NoBoard.Visibility = folder == null ? Visibility.Visible : Visibility.Collapsed;
            Editor.Visibility = folder == null ? Visibility.Hidden : Visibility.Visible;   // [layout] nothing to edit: the choice lies on an empty page, not over an editor
            if (folder?.Board is { } board && board != _target)
            {
                _loading = true;
                _target = board;
                TargetBox.SelectedItem = board;
                _loading = false;
                LibrariesChanged();
            }

            _loading = true;
            _unreadable = null;
            try
            {
                // [k4-k5] a binary file or one not in UTF-8 opens read-only and is never written back (it was saved over garbled)
                if (folder != null && file != null && folder.Unreadable(file) is { } why)
                {
                    _unreadable = why;
                    Editor.Text = why.StartsWith("ikili", StringComparison.Ordinal) ? string.Empty : folder.Read(file);
                    Editor.IsReadOnly = true;
                    W.Status = string.Format(System.Globalization.CultureInfo.CurrentCulture, Shell.Lang.T("{0}: {1}; salt okunur açıldı, üzerine yazılmaz."), file, Shell.Lang.T(why));
                }
                else
                {
                    string text = folder is DiskCode && DiskPath is { } path ? _disk.Open(path).Text : folder != null && file != null ? folder.Read(file) : string.Empty;
                    if (before == null || before != DiskPath || Editor.Text != text) Editor.Text = text;   // the file on show keeps its caret and its undo
                    Editor.IsReadOnly = folder == null || file == null;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Editor.Text = "// okunamadı: " + Lang.Of(ex);
                Editor.IsReadOnly = true;   // [k4-k5] the note is not written over the file
                _unreadable = Lang.Of(ex);
            }
            finally
            {
                _loading = false;
            }

            ShowDiagnostics();
            ShowFileTitle();
            WatchFolder();
            UpdateTargetText();
            UpdateBuildState();
            if (rebuild) BuildTree();
            UpdateDebug();   // [debug] this file's breakpoints, the stopped line
        }

        /// <summary>[b56-arayuz-kucukler] The caret's place (and the pin under it) for the window's status line.</summary>
        internal string Counts { get; private set; } = string.Empty;

        internal event EventHandler? Counted;

        private void ShowCaret(string? pin)
        {
            Counts = NoBoard.Visibility == Visibility.Visible ? string.Empty   // no code open: there is no caret
                : Lang.T($"Satır {Editor.CaretLine}, Sütun {Editor.CaretColumn}") + (pin != null ? " · " + pin : string.Empty);
            Counted?.Invoke(this, EventArgs.Empty);
        }

        private void UpdateTargetText()
        {
            string fqbn = Fqbn;
            bool esp = ArduinoCompiler.IsEsp32(fqbn);
            bool hardware = esp && RobotTwin.CoreSim.Design.Esp32Parts.IsHardwareMode((_target ?? _folder?.Board)?.Parameters);
            HardwareButton.Visibility = esp ? Visibility.Visible : Visibility.Collapsed;   // [esp32hw]
            if (ArduinoCompiler.IsStm32(fqbn))
            {
                // [stm32] a Blue Pill or a Nucleo: the HAL model built as that STM32's
                ModeBadge.ToolTip = fqbn == ArduinoCompiler.Stm32NucleoF401Target
                    ? Lang.T("STM32F401RE (Nucleo-64) · hızlı simülasyon: MSVC ile yerel derleme · STM32duino API (GPIO, ADC, PWM, HardwareTimer, I²C, SPI, USART)")
                    : Lang.T("STM32F103C8 (Blue Pill) · hızlı simülasyon: MSVC ile yerel derleme · STM32duino API (GPIO, ADC, PWM, HardwareTimer, I²C, SPI, USART)");
                ModeBadgeText.Text = Lang.T("Hızlı simülasyon");
                return;
            }

            if (ArduinoCompiler.IsRp2040(fqbn))
            {
                // [rp2040] a Pico: the HAL model built as an RP2040's
                ModeBadge.ToolTip = Lang.T(fqbn == ArduinoCompiler.Rp2040WTarget
                    ? "RP2040 (Raspberry Pi Pico W) · hızlı simülasyon: MSVC ile yerel derleme · Arduino-Pico API (GPIO, ADC, PWM, I²C, SPI, iki çekirdek, Wi-Fi)"
                    : "RP2040 (Raspberry Pi Pico) · hızlı simülasyon: MSVC ile yerel derleme · Arduino-Pico API (GPIO, ADC, PWM, I²C, SPI, iki çekirdek)");
                ModeBadgeText.Text = Lang.T("Hızlı simülasyon");
                return;
            }

            string chip = Lang.T(!esp ? $"{fqbn} · avr-gcc (arduino-cli) · ATmega328P @ 16 MHz emülasyonu"
                : hardware ? "ESP32 · donanım uyumlu: Espressif araç zinciriyle gerçek yonga derlemesi, RobotWin'in Xtensa emülatöründe"
                : "ESP32 · hızlı simülasyon: MSVC ile yerel derleme · Arduino-ESP32 API (GPIO, ADC, LEDC, I²C, SPI, FreeRTOS, Wi-Fi ve BLE taklidi)");
            // [mode-badge] how this board runs, always in sight beside it (the roadmap's "çalışma modu rozeti")
            ModeBadgeText.Text = Lang.T(!esp ? "AVR emülasyonu" : hardware ? "Donanım uyumlu" : "Hızlı simülasyon");
            // [d21-3] the fast simulation runs the code natively: its timing is not the chip's instruction by instruction
            if (esp && !hardware) chip += "\n" + Lang.T("Hızlı simülasyon · zamanlama deneysel");
            ModeBadge.ToolTip = chip + "\n" + Lang.T(!esp
                ? "ATmega328P'nin kendisi emüle edilir: derlenen .hex komut komut çalışır"
                : hardware
                    ? "Donanım uyumlu: çizim gerçek yonga için derlenir ve Xtensa emülatöründe çalışır (yavaş, gerçeğe en yakın). Tıklayın: hızlı simülasyona geç"
                    : "Hızlı simülasyon: çizim bilgisayarda yerel derlenir, Arduino-ESP32 API'si modellenir (hızlı, çok kart). Tıklayın: donanım uyumlu moda geç");
            ModeBadge.Visibility = (_target ?? _folder?.Board) is null ? Visibility.Collapsed : Visibility.Visible;   // no board: nothing runs
            ModeBadge.IsEnabled = !esp || (_target ?? _folder?.Board)?.Parameters != null;
            ModeBadge.Cursor = esp ? System.Windows.Input.Cursors.Hand : null;
        }

        /// <summary>[mode-badge] The ESP32's run mode switched from its badge (one undo step for a project's board; the next run takes it).</summary>
        private void OnModeBadge(object sender, RoutedEventArgs e)
        {
            var t = _target ?? _folder?.Board;
            if (t?.Parameters is not { } parameters || !ArduinoCompiler.IsEsp32(Fqbn)) return;
            bool hardware = RobotTwin.CoreSim.Design.Esp32Parts.IsHardwareMode(parameters);
            string to = hardware ? RobotTwin.CoreSim.Design.Esp32Parts.FastMode : RobotTwin.CoreSim.Design.Esp32Parts.HardwareMode;
            bool project = t.Key.StartsWith("p:", StringComparison.Ordinal);
            if (project) W.BeginChange();
            parameters[RobotTwin.CoreSim.Design.Esp32Parts.ModeKey] = to;
            if (project) W.CommitChange(Lang.T($"{t.Title}: {to}"));
            else t.Changed(Lang.T($"{t.Title}: {to}"));   // a world's or a board design's: saved with the world
            UpdateTargetText();
            W.Status = Lang.T(W.Simulation.IsActive ? $"{t.Title} {to} moduna alındı · yeniden başlatınca" : $"{t.Title} {to} moduna alındı");
        }

        private void OnTargetChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || TargetBox.SelectedItem is not CodeTarget t) return;
            _target = t;
            LibrariesChanged();
            UpdateTargetText();
            UpdateBuildState();
            // A board's own folder follows the chosen board; a disk folder stays (it will be uploaded to this board).
            if (_folder is BoardCode)
            {
                var own = _folders.FirstOrDefault(f => f.Board == t);
                Open(own, own?.MainFile, rebuild: true);
            }
        }

        /// <summary>[k4-k5] Why the open file is read-only (binary, not UTF-8, unreadable); null when it is edited.</summary>
        private string? _unreadable;

        private void OnTextChanged(object? sender, EventArgs e)
        {
            if (_loading || _unreadable != null || _folder == null || _file == null) return;
            if (DiskPath is { } path)
            {
                var t = _disk.Open(path);
                bool was = t.Unsaved;
                t.Text = Editor.Text;
                if (was != t.Unsaved)
                {
                    ShowFileTitle();
                    ShowMark(path);
                }

                _saveTimer.Stop();
                _saveTimer.Start();   // kept aside a moment after typing stops (a crash); the file itself waits for Ctrl+S
            }
            else
            {
                _folder.Write(_file, Editor.Text);
            }

            UpdateBuildState();
        }

        private void UpdateBuildState()
        {
            var fw = _folder?.Board?.Firmware;
            if (_folder is DiskCode)
            {
                BuildStatus.Text = _target != null ? $"Klasör · yüklenecek kart: {_target.Title}" : "Klasör · kart seçilmedi";
                BuildStatus.Foreground = (Brush)FindResource("B.TextMuted");
            }
            else if (fw?.Hex == null)
            {
                BuildStatus.Text = "Henüz derlenmedi";
                BuildStatus.Foreground = (Brush)FindResource("B.TextMuted");
            }
            else if (!fw.IsBuildCurrent)
            {
                BuildStatus.Text = "Kod değişti · yeniden derleyin";
                BuildStatus.Foreground = (Brush)FindResource("B.Warning");
            }
            else
            {
                BuildStatus.Text = $"Derlendi · {fw.BuiltAt?.ToLocalTime():HH:mm:ss}";
                BuildStatus.Foreground = (Brush)FindResource("B.Success");
            }
        }

        private void OnTemplate(object sender, SelectionChangedEventArgs e)
        {
            if (TemplateBox.SelectedIndex <= 0) return;
            var (name, source) = SketchTemplates.All[TemplateBox.SelectedIndex - 1];
            source = Shell.Lang.Code(source);
            TemplateBox.SelectedIndex = 0;
            if (_folder == null || _file == null) return;
            // [ui-geri-al] put in at once; the notice puts the file's code back (setting the text empties the editor's own undo)
            string before = Editor.Text;
            var file = _file;
            Editor.Text = source;
            OnTextChanged(this, EventArgs.Empty);
            if (before.Trim().Length > 0 && before != source)
                Notices.Show(Lang.T($"'{name}' şablonu {file} dosyasına yüklendi"), NoticeKind.Info, Lang.T("Geri al"), () =>
                {
                    if (_file != file || Editor.Text != source) return false;   // another file open, or written on since
                    Editor.Text = before;
                    OnTextChanged(this, EventArgs.Empty);
                    return true;
                });
        }

        private void OnAddUno(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.PlacePart("arduino-uno");

        // ================================================================ files and folders

        private Window? OwnerWindow => Window.GetWindow(this);

        /// <summary>The folder the explorer's selection is in (and the sub-folder, for new files).</summary>
        private (CodeFolder? Folder, string Dir) Selection()
        {
            if (Explorer.SelectedItem is TreeViewItem { Tag: Node n })
            {
                string dir = n.IsDir ? n.Path ?? string.Empty : n.Path!.Contains('/') ? n.Path.Substring(0, n.Path.LastIndexOf('/')) : string.Empty;
                return (n.Folder, dir);
            }

            return (_folder, string.Empty);
        }

        private void OnNewFile(object sender, RoutedEventArgs e)
        {
            var (folder, dir) = Selection();
            if (folder == null)
            {
                OnNewFolder(sender, e);
                return;
            }

            string? name = Dialog.Prompt(OwnerWindow!, "Yeni dosya", "Dosya adı (.ino, .h, .cpp, .c, src/motor.cpp)", Lang.T("yeni") + ".h");
            if (name == null) return;
            string path = CodeFolder.Normalize((dir.Length > 0 ? dir + "/" : string.Empty) + name);
            if (Taken(folder, path)) return;

            string ext = Path.GetExtension(path).ToLowerInvariant();
            string content = ext is ".h" or ".hpp" ? "#pragma once\n\n#include <Arduino.h>\n\n" : ext is ".cpp" or ".c" ? "#include <Arduino.h>\n\n" : string.Empty;
            if (TryDisk(() => folder.Write(path, content))) Open(folder, path, rebuild: true);
        }

        /// <summary>Whether a name is already used in a folder (said in the status line): a new file or a new name never goes over another file.</summary>
        private static bool Taken(CodeFolder folder, string path, string? itself = null)
        {
            bool taken = folder is DiskCode d
                ? !string.Equals(path, itself, StringComparison.OrdinalIgnoreCase) && (File.Exists(d.FullPath(path)) || Directory.Exists(d.FullPath(path)))
                : path != itself && folder.Files.Contains(path);
            if (taken) W.Status = path + " zaten var";
            return taken;
        }

        private void OnNewFolder(object sender, RoutedEventArgs e)
        {
            var (folder, dir) = Selection();
            // Inside a folder: a sub-folder. Elsewhere: a new code folder on disk.
            if (folder != null && Explorer.SelectedItem is TreeViewItem { Tag: Node { IsDir: true } })
            {
                string? sub = Dialog.Prompt(OwnerWindow!, "Yeni alt klasör", $"{folder.Title} içinde klasör adı (ör. src, lib, config):", "src");
                if (sub == null) return;
                folder.AddFolder(CodeFolder.Normalize((dir.Length > 0 ? dir + "/" : string.Empty) + sub));
                BuildTree();
                return;
            }

            string? name = Dialog.Prompt(OwnerWindow!, "Yeni kod klasörü", "Klasörün adı (" + WorkspaceRoot + " içinde açılır):", "yeni_cizim");
            if (name == null) return;
            string path = Path.Combine(WorkspaceRoot, string.Concat(name.Split(Path.GetInvalidFileNameChars())));
            if (Directory.Exists(path))
            {
                W.Status = "Bu adla bir klasör zaten var";
                return;
            }

            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, Path.GetFileName(path) + ".ino"), Shell.Lang.Code(SketchTemplates.All[0].Source));
            Refresh();
            var made = _folders.FirstOrDefault(f => f is DiskCode d && string.Equals(d.Folder, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
            if (made != null) Open(made, made.MainFile, rebuild: true);
        }

        private void OnOpenFolder(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFolderDialog { Title = RobotWin.Studio.Shell.Lang.T("Kod klasörü aç (Arduino çizim klasörü ya da herhangi bir kod klasörü)") };
            if (dlg.ShowDialog(OwnerWindow) != true) return;
            string dir = Path.GetFullPath(dlg.FolderName);
            if (!AppSettings.Current.CodeFolders.Contains(dir, StringComparer.OrdinalIgnoreCase) && !dir.StartsWith(Path.GetFullPath(WorkspaceRoot), StringComparison.OrdinalIgnoreCase))
            {
                AppSettings.Current.CodeFolders.Add(dir);
                AppSettings.Current.Save();
            }

            Refresh();
            var f = _folders.FirstOrDefault(x => x is DiskCode d && string.Equals(d.Folder, dir, StringComparison.OrdinalIgnoreCase));
            if (f != null) Open(f, f.MainFile, rebuild: true);
            W.Status = "Açıldı: " + dir;
        }

        private void ImportFiles(CodeFolder folder, string dir, IEnumerable<string> paths)
        {
            var coming = new List<(string Path, string Text)>();
            string under = dir.Length > 0 ? dir + "/" : string.Empty;
            if (!TryDisk(() =>
                {
                    foreach (var src in paths)
                    {
                        if (Directory.Exists(src))
                        {
                            // A whole folder: its code files under a folder of its name.
                            foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories).Where(CodeFolder.IsCode))
                                coming.Add((CodeFolder.Normalize(under + Path.GetFileName(src) + "/" + Path.GetRelativePath(src, f)), File.ReadAllText(f)));
                        }
                        else if (File.Exists(src) && CodeFolder.IsCode(src))
                        {
                            coming.Add((CodeFolder.Normalize(under + Path.GetFileName(src)), File.ReadAllText(src)));
                        }
                    }
                })) return;

            // files of these names with another text: asked before they are written over
            var held = folder.Files.ToHashSet(folder is DiskCode ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            var over = coming.Where(c => held.Contains(c.Path) && !DiskText.Same(folder.Read(c.Path), c.Text)).ToList();
            if (over.Count > 0)
            {
                int answer = AskOver(over.Select(c => c.Path), "Atla");
                if (answer is not (0 or 1)) return;
                if (answer == 1) coming.RemoveAll(over.Contains);
            }

            int n = 0;
            TryDisk(() =>
            {
                foreach (var (path, text) in coming)
                {
                    folder.Write(path, text);
                    n++;
                }
            });
            W.Status = $"{n} dosya içe aktarıldı: {folder.Title}";
            Open(folder, _file != null && folder == _folder ? _file : folder.MainFile, rebuild: true);
        }

        /// <summary>Asks before files are written over: 0 write, the last answer or closing leaves them.</summary>
        private int AskOver(IEnumerable<string> files, params string[] others)
        {
            var names = files.ToList();
            return Dialog.Show(OwnerWindow!, "Üzerine yazılsın mı?", string.Join("\n", names.Take(12)) + (names.Count > 12 ? "\n…" : string.Empty), others.Prepend("Üzerine yaz").Append("Vazgeç").ToArray());
        }

        private void OnExplorerDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
            var (folder, dir) = Selection();
            if (folder == null) return;
            ImportFiles(folder, dir, paths);
        }

        private void OnMore(object sender, RoutedEventArgs e)
        {
            var m = ExplorerMenu(Explorer.SelectedItem as TreeViewItem);
            m.PlacementTarget = MoreButton;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            m.IsOpen = true;
        }

        private void OnExplorerMenu(object sender, MouseButtonEventArgs e)
        {
            var item = e.OriginalSource is DependencyObject d ? FindItem(d) : null;
            if (item != null) item.IsSelected = true;
            ExplorerMenu(item).IsOpen = true;
            e.Handled = true;
        }

        private static TreeViewItem? FindItem(DependencyObject? d)
        {
            while (d != null && d is not TreeViewItem) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as TreeViewItem;
        }

        private ContextMenu ExplorerMenu(TreeViewItem? item)
        {
            var m = new ContextMenu();
            void Add(string text, Action a, bool enabled = true)
            {
                var mi = new MenuItem { Header = text, IsEnabled = enabled };
                mi.Click += (_, _) => a();
                m.Items.Add(mi);
            }

            var node = item?.Tag as Node;
            var folder = node?.Folder ?? _folder;
            Add("Yeni dosya…", () => OnNewFile(this, new RoutedEventArgs()), folder != null);
            Add("Yeni klasör…", () => OnNewFolder(this, new RoutedEventArgs()));
            Add("Dosya içe aktar…", () =>
            {
                var dlg = new OpenFileDialog { Multiselect = true, Filter = RobotWin.Studio.Shell.Lang.Filter("Kod dosyaları|*.ino;*.h;*.hpp;*.c;*.cpp;*.cc;*.txt;*.md;*.json|Tüm dosyalar|*.*") };
                if (dlg.ShowDialog(OwnerWindow) == true) ImportFiles(folder!, Selection().Dir, dlg.FileNames);
            }, folder != null);
            Add("Klasör içe aktar…", () =>
            {
                var dlg = new OpenFolderDialog { Title = RobotWin.Studio.Shell.Lang.T("Bu klasöre eklenecek klasör") };
                if (dlg.ShowDialog(OwnerWindow) == true) ImportFiles(folder!, Selection().Dir, new[] { dlg.FolderName });
            }, folder != null);
            Add("Diskten klasör aç…", () => OnOpenFolder(this, new RoutedEventArgs()));
            m.Items.Add(new Separator());
            if (folder != null)
            {
                var upload = new MenuItem { Header = "Karta yükle" };
                foreach (var t in _targets)
                {
                    var target = t;
                    var mi = new MenuItem { Header = t.ToString() };
                    mi.Click += (_, _) => UploadTo(folder, target);
                    upload.Items.Add(mi);
                }

                if (upload.Items.Count == 0) upload.Items.Add(new MenuItem { Header = "(programlanabilir kart yok)", IsEnabled = false });
                m.Items.Add(upload);
                Add("Diske kaydet (Arduino çizim klasörü olarak)…", () =>
                {
                    var dlg = new OpenFolderDialog { Title = RobotWin.Studio.Shell.Lang.T("Kaydedilecek yer (içinde '" + SafeName(folder.Title) + "' klasörü açılır)") };
                    if (dlg.ShowDialog(OwnerWindow) != true) return;
                    string target = Path.Combine(dlg.FolderName, SafeName(folder.Title));
                    if (!TryDisk(() =>
                        {
                            var over = folder.WouldChange(target);
                            if (over.Count == 0 || AskOver(over) == 0) folder.SaveTo(target);
                            else target = string.Empty;
                        }) || target.Length == 0) return;
                    W.Status = "Kaydedildi: " + target;
                });
                Add("Zip olarak dışa aktar…", () =>
                {
                    var dlg = new SaveFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("Zip arşivi (*.zip)|*.zip"), FileName = SafeName(folder.Title) + ".zip" };
                    if (dlg.ShowDialog(OwnerWindow) != true) return;
                    folder.ZipTo(dlg.FileName, SafeName(folder.Title));
                    W.Status = "Dışa aktarıldı: " + dlg.FileName;
                });
                if (folder is DiskCode dc)
                    Add("Klasörü Explorer'da göster", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dc.Folder + "\"") { UseShellExecute = true }));
            }

            if (node?.Path != null)
            {
                m.Items.Add(new Separator());
                Add("Yeniden adlandır…", () =>
                {
                    string old = node.Path!;
                    string? name = Dialog.Prompt(OwnerWindow!, "Yeniden adlandır", old + " için yeni ad:", Path.GetFileName(old));
                    if (name == null) return;
                    string to = CodeFolder.Normalize((old.Contains('/') ? old.Substring(0, old.LastIndexOf('/') + 1) : string.Empty) + name);
                    if (to == old || Taken(node.Folder, to, old) || !TryDisk(() => node.Folder.Rename(old, to))) return;
                    string? open = _folder == node.Folder && _file != null && (_file == old || _file.StartsWith(old + "/", StringComparison.Ordinal)) ? to + _file.Substring(old.Length) : null;
                    Open(node.Folder, open ?? (_folder == node.Folder ? _file : node.Folder.MainFile), rebuild: true);
                });
                Add("Sil", () =>
                {
                    if (Dialog.Show(OwnerWindow!, Lang.T("Silinsin mi?"), node.Path + (node.Folder is DiskCode ? " → " + Lang.T("Geri Dönüşüm Kutusu") : string.Empty), Lang.T("Sil"), Lang.T("Vazgeç")) != 0) return;
                    if (!TryDisk(() => node.Folder.Delete(node.Path!))) return;
                    bool gone = _file == node.Path || (_file?.StartsWith(node.Path + "/", StringComparison.Ordinal) ?? false);
                    Open(node.Folder, gone ? node.Folder.MainFile : _file, rebuild: true);
                }, node.Path != node.Folder.MainFile);
            }
            else if (folder is DiskCode disk && node != null)
            {
                m.Items.Add(new Separator());
                bool external = AppSettings.Current.CodeFolders.Contains(disk.Folder, StringComparer.OrdinalIgnoreCase);
                Add(external ? "Listeden kaldır (diskte kalır)" : "Klasörü sil…", () =>
                {
                    if (external)
                    {
                        AppSettings.Current.CodeFolders.RemoveAll(x => string.Equals(x, disk.Folder, StringComparison.OrdinalIgnoreCase));
                        AppSettings.Current.Save();
                    }
                    else
                    {
                        if (Dialog.Show(OwnerWindow!, Lang.T("Silinsin mi?"), disk.Folder + " → " + Lang.T("Geri Dönüşüm Kutusu"), Lang.T("Sil"), Lang.T("Vazgeç")) != 0) return;
                        if (_folder == disk)
                        {
                            _watcher?.Dispose();   // a watched folder is held
                            _watcher = null;
                        }

                        if (!TryDisk(() => RecycleBin.Send(disk.Folder))) return;
                        _disk.Forget(disk.Folder);
                    }

                    if (_folder == disk) _folder = null;
                    Refresh();
                });
            }

            return m;
        }

        private static string SafeName(string s) => string.Concat(s.Split(Path.GetInvalidFileNameChars())).Replace(' ', '_').Replace('·', '_');

        // ================================================================ build / upload

        private async System.Threading.Tasks.Task<bool> Build(CodeFolder folder, CodeTarget? target)
        {
            if (!SaveFolder(folder)) return false;
            string fqbn = target?.Fqbn ?? Fqbn;
            _build?.Cancel();
            _build = new CancellationTokenSource();
            var token = _build.Token;
            var fw = folder.ToFirmware(fqbn);
            string bundle = fw.Bundle();
            BuildButton.IsEnabled = UploadButton.IsEnabled = false;
            BuildStatus.Text = "Derleniyor…";
            BuildStatus.Foreground = (Brush)FindResource("B.AccentText");
            _dock?.Reveal("build");
            BuildLog.Text = ArduinoCompiler.IsEsp32(fqbn) ? Shell.Lang.T("ESP32 çizimi MSVC ile derleniyor (ilk derleme HAL'ı da kurar) …\n") : "arduino-cli compile --fqbn " + fqbn + " …\n";
            BuildResult result;
            try
            {
                string key = SafeName(folder.Title) + "-" + (target?.Key ?? "klasor").Replace(':', '_');
                result = await ArduinoCompiler.CompileAsync(bundle, fqbn, key, token);
            }
            finally
            {
                BuildButton.IsEnabled = UploadButton.IsEnabled = true;
            }

            if (token.IsCancellationRequested) return false;
            BuildLog.Text = LogText(result.Log);
            _diagnostics = result.Diagnostics.Select(d => d.File == "sketch.ino" ? new CodeDiagnostic(d.Line, d.Column, d.IsError, d.Message, folder.MainFile) : d).ToList();
            ShowDiagnostics();
            _builtTitle = folder.Title;
            Shell.ProblemsHub.Notify();   // [problems]
            Problems.ItemsSource = _diagnostics.Count > 0 ? _diagnostics : (System.Collections.IEnumerable)new[] { result.Success ? "Hata yok." : "Derleme başarısız (günlüğe bakın)." };
            if (result.Success && result.Hex != null)
            {
                DebugSymbols.Remember(result.Hex, result.Elf);   // [debug] lines and variables of this build
                if (target != null && folder.Board == target)
                {
                    var tf = target.EnsureFirmware();
                    if (tf.Source.Length == 0) tf.Source = folder.Read(folder.MainFile);   // a board still on its built-in program's text
                    tf.Hex = result.Hex;
                    tf.BuiltAt = DateTime.UtcNow;
                    tf.BuiltFromHash = FirmwareSource.HashOf(tf.Bundle());
                    tf.Target = fqbn;
                    // [toolchain] what it was built with, kept in the project; another compiler or core than last time is said
                    if (await ArduinoCompiler.ToolchainOfAsync(fqbn) is { } toolchain)
                    {
                        if (tf.Toolchain is { Length: > 0 } before && !string.Equals(before, toolchain, StringComparison.Ordinal))
                            BuildLog.Text = Shell.Lang.T($"Derleyici değişti: {before} → {toolchain}") + "\n\n" + BuildLog.Text;
                        tf.Toolchain = toolchain;
                        BuildStatus.ToolTip = toolchain;
                    }
                    target.Changed($"Derlendi: {target.Title} · {result.FlashBytes} bayt flash, {result.RamBytes} bayt RAM · {result.Duration.TotalSeconds:F1} s");
                }

                BuildStatus.Text = result.FlashBytes > 0
                    ? $"Derlendi · flash {result.FlashBytes}/{result.FlashMax} B ({100.0 * result.FlashBytes / Math.Max(1, result.FlashMax):F0}%) · RAM {result.RamBytes}/{result.RamMax} B · {result.Duration.TotalSeconds:F1} s"
                    : $"Derlendi · {result.Duration.TotalSeconds:F1} s";
                BuildStatus.Foreground = (Brush)FindResource(result.RamMax > 0 && result.RamBytes > 0.85 * result.RamMax ? "B.Warning" : "B.Success");
                return true;
            }

            int errors = _diagnostics.Count(d => d.IsError);
            BuildStatus.Text = errors > 0 ? $"{errors} hata" : "Derleme başarısız";
            BuildStatus.Foreground = (Brush)FindResource("B.Danger");
            // [code] A library the sketch includes is not installed: open the library tab on it.
            if (_diagnostics.Select(d => MissingHeader(d.Message)).FirstOrDefault(h => h != null) is { } missing && !ArduinoCompiler.IsEsp32(fqbn))
            {
                BuildStatus.Text = $"{missing} kurulu değil · Kütüphaneler sekmesinden kurun";
                FindLibraryFor(missing);
                return false;
            }

            var first = _diagnostics.FirstOrDefault(d => d.IsError);
            if (first != null) GoTo(first);
            return false;
        }

        private void ShowDiagnostics() => Editor.Diagnostics = _diagnostics.Where(d => d.File == _file).ToList();

        /// <summary>[problems] The code whose build the diagnostics belong to; null before any build.</summary>
        private string? _builtTitle;

        /// <summary>[problems] The code's share of the Problems panel: the last build's errors and warnings; null before any build.</summary>
        public Shell.AreaReport? CodeProblems()
        {
            if (_builtTitle == null) return null;
            var r = new Shell.AreaReport();
            foreach (var d in _diagnostics)
            {
                var at = d;
                r.Problems.Add(new Shell.Problem(Shell.ProblemsHub.Code, d.IsError ? Shell.ProblemLevel.Error : Shell.ProblemLevel.Warning,
                    $"{_builtTitle} · {d.File}:{d.Line}", d.Message, () => GoTo(at)));
            }

            return r;
        }

        private void GoTo(CodeDiagnostic d)
        {
            if (_folder == null) return;
            if (d.File != _file && _folder.Files.Contains(d.File)) Open(_folder, d.File, rebuild: true);
            Editor.GoTo(d.Line, Math.Max(1, d.Column));
        }

        private async void OnBuild(object sender, RoutedEventArgs e)
        {
            if (_folder != null) await Build(_folder, _folder.Board ?? _target);
        }

        private void OnUpload(object sender, RoutedEventArgs e)
        {
            if (_folder == null) return;
            if (_target == null)
            {
                W.Status = "Yüklenecek kart yok";
                return;
            }

            UploadTo(_folder, _target);
        }

        /// <summary>
        /// Writes a folder's code to a board (copying it into the board's own folder when it is another folder), builds it
        /// and runs it: the project's circuit for a project board, the world for a board in the world.
        /// </summary>
        private async void UploadTo(CodeFolder folder, CodeTarget target)
        {
            if (!SaveFolder(folder)) return;
            var boardCode = _folders.OfType<BoardCode>().FirstOrDefault(b => b.Target == target) ?? new BoardCode(target);
            if (folder != boardCode)
            {
                // [ui-geri-al] another folder's code goes on the board at once; the notice's Undo puts the board's code back
                // with its build (it asked first, and the old code was lost once replaced)
                var existing = target.Firmware;
                var kept = existing != null && existing.Source.Trim().Length > 0 && existing.Bundle() != folder.ToFirmware(target.Fqbn).Bundle() ? boardCode.Keep() : null;
                boardCode.ReplaceWith(folder);
                if (kept != null)
                {
                    string put = target.Firmware?.Bundle() ?? string.Empty;
                    Notices.Show(Lang.T($"{target.Title} üzerindeki kod '{folder.Title}' klasöründekiyle değiştirildi"), NoticeKind.Info, Lang.T("Geri al"), () =>
                    {
                        if (target.Firmware?.Bundle() != put) return false;   // written on since
                        boardCode.Restore(kept);
                        W.Status = Lang.T($"{target.Title}: önceki kod geri yüklendi");
                        _ = RunUploaded(boardCode, target);
                        return true;
                    });
                }
            }

            if (!await RunUploaded(boardCode, target)) return;
            Uploaded?.Invoke(target);   // [guide]
        }

        /// <summary>Builds the board's code and runs it: the project's circuit for a project board, the world for a board in the world.</summary>
        private async System.Threading.Tasks.Task<bool> RunUploaded(BoardCode boardCode, CodeTarget target)
        {
            if (!await Build(boardCode, target)) return false;
            if (!target.InWorld)
            {
                // The project's board runs the project's code.
                var part = W.Schematic.Parts.FirstOrDefault(p => "p:" + p.RefDes == target.Key);
                if (part != null && (!part.Parameters.TryGetValue("firmware", out var current) || current != "project"))
                {
                    W.BeginChange();
                    part.Parameters["firmware"] = "project";
                    W.CommitChange($"{part.RefDes} artık projedeki kodu çalıştırıyor");
                }

                var sim = W.Simulation;
                sim.Stop();
                if (await sim.StartBuilt())
                {
                    _serialShown = 0;
                    SerialView.Clear();
                    _dock?.Reveal("serial");
                    W.Status = $"{target.Title}: kod yüklendi, simülasyon çalışıyor";
                }
                else
                {
                    W.Status = "Simülasyon başlatılamadı: " + sim.StatusText;
                }
            }
            else
            {
                W.Status = $"{target.Title} ({target.Where}): kod yüklendi; dünya baştan çalışıyor";
                (Window.GetWindow(this) as MainWindow)?.RunWorld();
            }

            Refresh();
            return true;
        }

        private void OnStop(object sender, RoutedEventArgs e) => W.Simulation.Stop();

        private void OnReset(object sender, RoutedEventArgs e)
        {
            if (_target != null && !_target.InWorld) W.Simulation.ResetBoard(_target.Key.Substring(2));
        }

        private void OnProblemPick(object sender, EventArgs e)
        {
            if (Problems.SelectedItem is not CodeDiagnostic d) return;
            GoTo(d);
            if (MissingHeader(d.Message) is { } header && e is MouseButtonEventArgs) FindLibraryFor(header);
        }

        private void OnKeys(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            if (Shell.Shortcuts.WindowOwns(Shell.PageShortcuts.Code, key, mods)) return;   // [keys] Ctrl+K, Ctrl+W, Ctrl+1 …
            // [keys] a key the user moved a command to becomes the command's own key; the old key does nothing
            if (!Shell.Shortcuts.Translate(Shell.PageShortcuts.Code, ref key, ref mods))
            {
                e.Handled = true;
                return;
            }

            if (DebugKeys(key, mods))   // [debug] F5 / F10 / F11 / Shift+F11 while the board is stopped
            {
                e.Handled = true;
                return;
            }

            if (key == Key.F7 && mods == ModifierKeys.None)
            {
                OnBuild(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (key == Key.F5 && mods == ModifierKeys.None)
            {
                OnUpload(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && DiskPath is { } path)
            {
                if (_unreadable == null && SaveFile(_disk.Open(path))) W.Status = "Kaydedildi: " + path;
                e.Handled = true;
            }
        }

        // ================================================================ serial monitor

        private void UpdateSerial()
        {
            long total = W.Simulation.SerialTotal;
            if (total < _serialShown) _serialShown = 0;
            if (total == _serialShown) return;
            string text = W.Simulation.SerialText;
            long fresh = total - _serialShown;
            if (_serialShown == 0 || fresh >= text.Length) SerialView.Text = text;
            else SerialView.AppendText(text.Substring(text.Length - (int)fresh));
            _serialShown = total;
            if (SerialView.Text.Length > 60000) SerialView.Text = SerialView.Text.Substring(SerialView.Text.Length - 40000);
            SerialView.ScrollToEnd();
        }

        private void OnSerialSend(object sender, RoutedEventArgs e)
        {
            if (SerialInput.Text.Length == 0) return;
            W.Simulation.SendSerial(SerialInput.Text + "\n");
            SerialInput.Clear();
        }

        private void OnSerialKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) OnSerialSend(sender, e);
        }
    }
}
