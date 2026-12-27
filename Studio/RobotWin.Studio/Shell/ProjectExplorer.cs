using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [l11] [proje] The project explorer, the window's left panel and its one way round a project: the project's folder by
    /// kind (circuits and boards, parts, worlds, studies, recordings, library parts), each with its state and where it is
    /// used, from the project map (Sandbox/ProjectMap.cs). A click opens the document in its editor and the open one is
    /// marked; the open circuit shows its views under it (Devre, PCB, Kod, Montaj). New documents come from its Yeni ekle
    /// (and a right click on the list), others from another project with İçe aktar; a document's right click renames,
    /// duplicates, exports or deletes it (Shell/ProjectActions.cs). It follows the folder's files as they change (saved
    /// here or anywhere else). A document opened from outside the project opens its own folder as the project.
    /// </summary>
    internal sealed class ProjectExplorer : Border
    {
        public const double PanelWidth = 260;

        private readonly MainWindow _main;
        private readonly StackPanel _list = new StackPanel { Margin = new Thickness(6, 0, 6, 10) };
        private readonly TextBlock _title = new TextBlock { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 8) };

        /// <summary>[ui-gezgin-arama] The project's search: its documents by name or kind; Enter opens the first, Esc clears.</summary>
        private readonly TextBox _search = new TextBox { Padding = new Thickness(26, 3, 6, 3), Margin = new Thickness(0) };
        private readonly Grid _searchRow = new Grid { Margin = new Thickness(10, 0, 10, 8), Visibility = Visibility.Collapsed };

        /// <summary>[ui-gezgin-arama] The open documents' views (a circuit's schematic, PCB, code; a world's boards) folded away.</summary>
        private bool _folded;
        private readonly DispatcherTimer _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        private FileSystemWatcher? _watcher;
        private string? _folder;
        private string? _active;
        private List<ProjectMapEntry> _entries = new List<ProjectMapEntry>();

        /// <summary>[gezgin-kayitsiz] The open documents with no file yet, the one in hand and what the list was last built from.</summary>
        private IReadOnlyList<OpenDocument> _unsaved = Array.Empty<OpenDocument>();
        private OpenDocument? _inHand;
        private string _unsavedKey = string.Empty;
        private bool _busy;
        private bool _again;

        /// <summary>Its own close button was pressed.</summary>
        public event Action? CloseRequested;

        /// <summary>The project's folder was read: its documents may be others than before.</summary>
        public event Action? Scanned;

        public ProjectExplorer(MainWindow main)
        {
            _main = main;
            // the project's own name, as the user wrote it ("Servo kol" stood as "Servo arm"); kept before any text is
            // set, since the translator follows the text and a later Keep comes after it has changed it
            Lang.SetKeep(_title, true);
            Width = PanelWidth;
            SetResourceReference(BackgroundProperty, "B.Canvas");
            SetResourceReference(BorderBrushProperty, "B.Border");
            BorderThickness = new Thickness(0, 0, 1, 0);
            _note.SetResourceReference(StyleProperty, "Text.Caption");
            _settle.Tick += async (_, _) =>
            {
                _settle.Stop();
                // a row's menu is open: the list waits for it to close (rebuilding the rows took the menu's row away and
                // closed it under the mouse, each time the open world was saved)
                if (MenuOpen())
                {
                    _settle.Start();
                    return;
                }

                await Rescan();
            };

            var head = new DockPanel { Margin = new Thickness(14, 8, 6, 4) };
            var close = Small("I.Close", "Gezgini kapat (Ctrl+B)", () => CloseRequested?.Invoke());
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            Button? add = null;
            add = Small("I.Plus", "Yeni ekle: devre ve kart, parça, dünya; ya da başka bir projeden içe aktar", () =>
            {
                var menu = AddMenu();
                menu.PlacementTarget = add;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            });
            DockPanel.SetDock(add, Dock.Right);
            head.Children.Add(add);
            var map = Small("I.Table", "Proje haritası: her belge ve kullanıldığı yerler, ayrıntılı", () => _main.ShowProjectMap());
            DockPanel.SetDock(map, Dock.Right);
            head.Children.Add(map);
            var again = Small("I.Reset", "Yenile", async () => await Rescan());
            DockPanel.SetDock(again, Dock.Right);
            head.Children.Add(again);
            var fold = Small("I.ChevronUp", "Hepsini daralt", () =>
            {
                _folded = !_folded;
                Show();
            });
            DockPanel.SetDock(fold, Dock.Right);
            head.Children.Add(fold);
            head.Children.Add(_title);

            // [ui-gezgin-arama] the search under the title: an icon, no words in the box
            _search.ToolTip = Lang.T("Projede ara");
            _search.TextChanged += (_, _) => Show();
            _search.KeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape && _search.Text.Length > 0)
                {
                    _search.Text = string.Empty;
                    e.Handled = true;
                }
                else if (e.Key == System.Windows.Input.Key.Enter && Matches().FirstOrDefault() is { } first)
                {
                    _main.OpenFile(first.Path);
                    e.Handled = true;
                }
            };
            _searchRow.Children.Add(_search);
            var lens = new Theme.Icon { Data = (Geometry)FindResource("I.Search"), Size = 13, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), IsHitTestVisible = false };
            lens.SetResourceReference(Theme.Icon.ForegroundProperty, "B.TextMuted");
            _searchRow.Children.Add(lens);

            var dock = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
            DockPanel.SetDock(_note, Dock.Top);
            dock.Children.Add(_note);
            DockPanel.SetDock(_searchRow, Dock.Top);
            dock.Children.Add(_searchRow);
            var scroll = new ScrollViewer
            {
                Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
                Background = Brushes.Transparent,
            };
            // a right click on the list's empty part: what can be added to the project
            scroll.ContextMenuOpening += (_, e) =>
            {
                // a row with a menu of its own opens that; a row without one (a start row) opens nothing: the list's menu,
                // empty until the list's own empty part was right-clicked, opened under it as a blank strip
                if (_folder == null)
                {
                    e.Handled = true;
                    return;
                }

                if (RowAt(e.OriginalSource as DependencyObject) is { } row)
                {
                    if (row.ContextMenu == null) e.Handled = true;
                    return;
                }

                scroll.ContextMenu = AddMenu();
            };
            scroll.ContextMenu = new ContextMenu();
            dock.Children.Add(scroll);
            // [proje] documents dropped from Windows' explorer (another project, a download) join the project
            AllowDrop = true;
            DragOver += (_, e) =>
            {
                e.Effects = _folder != null && Dropped(e) is { Length: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Drop += (_, e) =>
            {
                if (_folder != null && Dropped(e) is { Length: > 0 } files) _main.ImportFiles(files);
                e.Handled = true;
            };
            Child = dock;
            IsVisibleChanged += (_, _) => Watch(IsVisible ? _folder : null);
            Show();
        }

        /// <summary>A folder is shown (a saved document has been open).</summary>
        public bool HasFolder => _folder != null;

        /// <summary>[proje] The project's folder (null: no project yet).</summary>
        public string? ProjectFolder => _folder;

        /// <summary>[proje] Shows a project: its folder, scanned now and watched.</summary>
        public void SetProject(string folder)
        {
            _folder = System.IO.Path.GetFullPath(folder);
            if (IsVisible) Watch(_folder);
            _ = Rescan();
        }

        /// <summary>[proje] The row of a view of the open circuit (the guide points at it), or null.</summary>
        public FrameworkElement? PageRow(string page) => _pageRows.TryGetValue(page, out var row) ? row : null;

        private readonly Dictionary<string, FrameworkElement> _pageRows = new Dictionary<string, FrameworkElement>();

        /// <summary>[proje-gezinme] Every view row (a circuit's or a world board's): its page and, for a board, its object.</summary>
        private readonly List<(Grid Row, string Page, string? Board)> _viewRows = new List<(Grid, string, string?)>();

        /// <summary>
        /// Marks the view shown now: its row is lit, the others not. The list itself is not built again: rebuilt twice a
        /// second with the rail's refresh, it took a row's open menu away under the mouse and cost a rebuild each time.
        /// </summary>
        public void PageShown()
        {
            string page = _main.CurrentPage;
            string? board = _main.OpenWorldBoardId();
            foreach (var (row, p, b) in _viewRows)
            {
                bool on = p == page && b == board;
                SelectedRow.Paint(row, on);
            }
        }

        /// <summary>The RobotWin documents a drag carries.</summary>
        private static string[]? Dropped(DragEventArgs e) =>
            e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files
                ? files.Where(f => ProjectMap.KindOf(f) is "project" or "model" or "world").ToArray()
                : null;

        private ActivatableGrid? RowAt(DependencyObject? d)
        {
            for (var x = d; x != null && x != _list; x = x is Visual || x is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
                if (x is ActivatableGrid row) return row;
            return null;
        }

        /// <summary>[proje-gezinme] A view row's menu (a circuit's or a world board's view): what its click does, and more.</summary>
        private ContextMenu ViewMenu(params (string Name, Action Run)[] items)
        {
            var menu = new ContextMenu();
            foreach (var (name, run) in items)
            {
                if (name.Length == 0) menu.Items.Add(new Separator());
                else menu.Items.Add(Item(name, run));
            }

            return menu;
        }

        /// <summary>[proje] What can be added to the project: a new document of each kind, or documents from another project.</summary>
        private ContextMenu AddMenu()
        {
            var menu = new ContextMenu();
            foreach (var (kind, name, icon, _) in ProjectActions.Makeable)
            {
                var k = kind;
                var item = Item(name, () => _main.AddToProject(k));
                item.Icon = MenuIcon(icon);
                menu.Items.Add(item);
            }

            menu.Items.Add(new Separator());
            var import = Item("İçe aktar…", () => _main.ImportIntoProject());
            import.Icon = MenuIcon("I.Import");
            menu.Items.Add(import);
            menu.Items.Add(Item("Klasörde göster", () =>
            {
                if (_folder != null) MainWindow.RevealInExplorer(_folder, true);
            }));
            return menu;
        }

        private static Icon MenuIcon(string key)
        {
            var i = new Icon { Size = 13 };
            i.SetResourceReference(Icon.DataProperty, key);
            i.SetResourceReference(Icon.ForegroundProperty, "B.TextSecondary");
            return i;
        }

        /// <summary>
        /// Follows the document open now: its folder is shown (unless it lies inside the one shown) and it is marked.
        /// Cheap when nothing changed (called with the rail's twice-a-second refresh).
        /// </summary>
        public void Follow(string? activePath)
        {
            string? full = null;
            try
            {
                if (!string.IsNullOrEmpty(activePath)) full = System.IO.Path.GetFullPath(activePath);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                full = null;
            }

            bool marked = !string.Equals(full, _active, StringComparison.OrdinalIgnoreCase);
            _active = full;
            string? folder = full != null ? System.IO.Path.GetDirectoryName(full) : null;
            // another document come to the front takes the explorer to its folder; the same one still in front does not
            // take it back from a project just made or opened (New project stayed on the old project)
            if (folder != null && (_folder == null || (marked && !Inside(folder, _folder))))
            {
                _folder = folder;
                if (IsVisible) Watch(folder);
                _ = Rescan();
                return;
            }

            if (marked) Show();
        }

        /// <summary>
        /// [gezgin-kayitsiz] Follows the open documents that have no file yet: a template or an example opened, a new
        /// circuit. They stood only on their tabs, and their board and code were a menu away. Cheap when nothing changed.
        /// </summary>
        public void FollowUnsaved(IReadOnlyList<OpenDocument> documents, OpenDocument? inHand)
        {
            string key = string.Join("|", documents.Select(d => d.BackupId + d.BaseTitle)) + "#" + inHand?.BackupId
                         + (inHand is { Kind: DocumentKind.World } ? "#" + string.Join("|", _main.ActiveWorldBoards().Select(b => b.Id + b.Name)) : string.Empty);
            if (key == _unsavedKey || MenuOpen()) return;
            _unsavedKey = key;
            _unsaved = documents;
            _inHand = inHand;
            Show();
        }

        /// <summary>[snapshot] Shows a folder now, scanned on this thread, with a document marked.</summary>
        public void ShowForSnapshot(string folder, string? active)
        {
            _folder = folder;
            _active = active;
            _entries = ProjectMap.Scan(folder, PartLibrary.Default);
            Show();
        }

        private static bool Inside(string folder, string root)
        {
            string a = folder.TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            string b = root.TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Reads the folder again (in the background; one more pass if it changed meanwhile).</summary>
        public async Task Rescan()
        {
            if (_folder == null) return;
            if (_busy)
            {
                _again = true;
                return;
            }

            _busy = true;
            try
            {
                do
                {
                    _again = false;
                    string folder = _folder;
                    List<ProjectMapEntry> entries;
                    try
                    {
                        entries = await Task.Run(() => ProjectMap.Scan(folder, PartLibrary.Default));
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
                    {
                        entries = new List<ProjectMapEntry>();
                    }

                    if (folder != _folder) continue;
                    _entries = entries;
                    Show();
                    Scanned?.Invoke();
                }
                while (_again);
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>Whether a row's menu (or the list's own) is open now.</summary>
        private bool MenuOpen() => _list.Children.OfType<FrameworkElement>().Any(r => r.ContextMenu is { IsOpen: true });

        /// <summary>Watches the folder (and below) for RobotWin documents made, saved, renamed or deleted.</summary>
        private void Watch(string? folder)
        {
            _watcher?.Dispose();
            _watcher = null;
            if (folder == null || Unattended.Active || !Directory.Exists(folder)) return;
            try
            {
                var w = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
                void Changed(string path)
                {
                    if (ProjectMap.KindOf(path) == null) return;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _settle.Stop();
                        _settle.Start();
                    }));
                }

                w.Created += (_, e) => Changed(e.FullPath);
                w.Changed += (_, e) => Changed(e.FullPath);
                w.Deleted += (_, e) => Changed(e.FullPath);
                w.Renamed += (_, e) =>
                {
                    Changed(e.OldFullPath);
                    Changed(e.FullPath);
                };
                w.EnableRaisingEvents = true;
                _watcher = w;
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is PlatformNotSupportedException)
            {
                _watcher = null;
            }
        }

        /// <summary>[ui-gezgin-arama] The project's documents the search keeps: every word in its name or its kind (all of them with no search).</summary>
        private IEnumerable<ProjectMapEntry> Matches()
        {
            var words = Lang.Fold(_search.Text.Trim()).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var (kind, heading) in Groups)
                foreach (var e in _entries.Where(e => e.Kind == kind))
                {
                    if (words.Length == 0) yield return e;
                    else
                    {
                        string hay = Lang.Searchable(e.Title, heading, System.IO.Path.GetFileName(e.Path));
                        if (words.All(w => hay.Contains(w))) yield return e;
                    }
                }
        }

        private static readonly (string Kind, string Heading)[] Groups =
        {
            ("project", "Devreler ve kartlar"), ("robot", "Montajlar"), ("model", "Parçalar"), ("world", "Dünyalar"), ("analysis", "Çalışmalar"), ("recording", "Kayıtlar"),
            ("part", "Kütüphane parçaları"), ("library", "Kütüphaneler"),
        };

        private void Show()
        {
            _list.Children.Clear();
            _pageRows.Clear();
            _viewRows.Clear();
            _searchRow.Visibility = _folder != null && _entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_folder == null)
            {
                _title.Text = Lang.T("Proje");
                _note.Text = string.Empty;   // [no-explanations] the start rows say it
                Unsaved();
                // no project yet: what to start with, in the panel's place
                if (_list.Children.Count > 0) _list.Children.Add(new Border { Height = 12 });
                _list.Children.Add(Start("I.Plus", "Yeni proje", () => _main.NewProject()));
                _list.Children.Add(Start("I.Folder", "Proje aç…", () => _main.OpenProjectFolder()));
                _list.Children.Add(Start("I.Import", "Belge aç…", () => _main.OpenWithDialog()));
                return;
            }

            string name = System.IO.Path.GetFileName(_folder.TrimEnd(System.IO.Path.DirectorySeparatorChar));
            _title.Text = name.Length > 0 ? name : _folder;
            // [lang] the project's and its documents' names are the user's: kept as written wherever they show (a part
            // "Kol 2" stood as "Arm 2" in a Montaj); a new document's own name ("Devre", "Part") is a word, not a name
            Lang.UserName(name);
            foreach (var e in _entries)
                if (!ProjectActions.Makeable.Any(m => e.Title.StartsWith(m.Name, StringComparison.Ordinal) || e.Title.StartsWith(Lang.T(m.Name), StringComparison.Ordinal)
                        || e.Title.StartsWith("Devre", StringComparison.Ordinal) || e.Title.StartsWith(Lang.T("Devre"), StringComparison.Ordinal)))
                    Lang.UserName(e.Title);
            _title.ToolTip = _folder;
            int stale = _entries.Sum(e => e.Uses.Count(u => u.State == RobotLinkState.SourceChanged));
            _note.Text = _entries.Count == 0 ? Lang.T("Proje boş")
                : Count(_entries.Count, "1 belge", "{0} belge") + (stale > 0 ? " · " + Count(stale, "1 montaj ya da kart güncel değil", "{0} montaj ya da kart güncel değil") : string.Empty);
            if (_search.Text.Trim().Length == 0) Unsaved();
            if (_entries.Count == 0)
            {
                // an empty project: its first document, one click away
                foreach (var (kind, kindName, icon, _) in ProjectActions.Makeable)
                {
                    var k = kind;
                    _list.Children.Add(Start(icon, kindName, () => _main.AddToProject(k)));
                }

                _list.Children.Add(Start("I.Import", "İçe aktar…", () => _main.ImportIntoProject()));
                return;
            }
            string query = _search.Text.Trim();
            var shown = Matches().ToList();
            if (query.Length > 0 && shown.Count == 0)
            {
                _list.Children.Add(new TextBlock { Text = Lang.T("Eşleşen belge yok"), Margin = new Thickness(8, 4, 8, 4), Style = (Style)FindResource("Text.Caption") });
                return;
            }

            if (query.Length == 0 && _entries.Count > 6)
            {
                // [ui-gezgin-arama] the last opened of the project, on top (the folder's order put them anywhere)
                var recent = RecentFiles.Load().Select(p => _entries.FirstOrDefault(e => string.Equals(e.Path, p, StringComparison.OrdinalIgnoreCase)))
                    .Where(e => e != null).Take(3).ToList();
                if (recent.Count > 0)
                {
                    var head = new TextBlock { Text = Lang.T("Son açılanlar"), Margin = new Thickness(8, 2, 8, 4) };
                    head.SetResourceReference(StyleProperty, "Text.Overline");
                    _list.Children.Add(head);
                    foreach (var e in recent) _list.Children.Add(Row(e!));
                }
            }

            foreach (var (kind, heading) in Groups)
            {
                var group = shown.Where(e => e.Kind == kind).ToList();
                if (group.Count == 0) continue;
                var caption = new TextBlock { Text = Lang.T(heading), Margin = new Thickness(8, _list.Children.Count == 0 ? 2 : 12, 8, 4) };
                caption.SetResourceReference(StyleProperty, "Text.Overline");
                _list.Children.Add(caption);
                foreach (var e in group)
                {
                    _list.Children.Add(Row(e));
                    if (_folded) continue;   // [ui-gezgin-arama] Hepsini daralt
                    if (kind == "project" && _active != null && string.Equals(e.Path, _active, StringComparison.OrdinalIgnoreCase)) Views(e);
                    if (kind == "world" && _active != null && string.Equals(e.Path, _active, StringComparison.OrdinalIgnoreCase)) WorldBoards();
                }
            }
        }

        /// <summary>[gezgin-kayitsiz] The open documents with no file yet, the one in hand with its views or its boards under it.</summary>
        private void Unsaved()
        {
            if (_unsaved.Count == 0) return;
            var caption = new TextBlock { Text = Lang.T("Kaydedilmemiş"), Margin = new Thickness(8, 2, 8, 4) };
            caption.SetResourceReference(StyleProperty, "Text.Overline");
            _list.Children.Add(caption);
            foreach (var d in _unsaved)
            {
                var doc = d;
                bool open = doc == _inHand;
                var row = Start(doc.Kind switch { DocumentKind.World => "I.World", DocumentKind.Part => "I.Part", _ => "I.Schematic" }, doc.BaseTitle, () => _main.OpenUnsaved(doc));
                if (row.Children[1] is TextBlock name)
                {
                    name.TextTrimming = TextTrimming.CharacterEllipsis;
                    if (open) name.FontWeight = FontWeights.SemiBold;
                }

                row.ContextMenu = ViewMenu(("Aç", () => _main.OpenUnsaved(doc)), ("Kaydet…", () => _main.SaveUnsaved(doc)), (string.Empty, () => { }), ("Kapat", () => _main.CloseTab(doc)));
                _list.Children.Add(row);
                if (!open || _folded) continue;
                if (doc.Kind == DocumentKind.Design) Views(p => _main.OpenUnsaved(doc, p), null);
                else if (doc.Kind == DocumentKind.World) WorldBoards();
            }

            if (_folder != null) _list.Children.Add(new Border { Height = 10 });
        }

        /// <summary>
        /// [proje] The open circuit's views under it: its schematic, its board, its code. [montaj-proje] A Montaj is not a
        /// circuit's: it is the project's own document that puts circuits and parts together.
        /// </summary>
        private void Views(ProjectMapEntry e) => Views(p => _main.OpenCircuitView(e.Path, p), e.Path);

        private void Views(Action<string> show, string? path)
        {
            foreach (var (page, name, icon) in new[] { ("schematic", "Şema", "I.Schematic"), ("pcb", "PCB", "I.Pcb"), ("code", "Kod", "I.Chip") })
            {
                var p = page;
                var row = Start(icon, name, () => show(p), 26);
                row.ContextMenu = path == null ? ViewMenu(("Aç", () => show(p)))
                    : ViewMenu(("Aç", () => show(p)), (string.Empty, () => { }), ("Klasörde göster", () => MainWindow.RevealInExplorer(path, false)));
                _pageRows[p] = row;
                _viewRows.Add((row, p, null));
                _list.Children.Add(row);
            }

            PageShown();
        }

        /// <summary>
        /// [proje] The open world's boards under it (an Arduino, an ESP32, a board designed for it), each with its circuit
        /// and its code: a template's world holds them inside it, and the project showed the world alone.
        /// </summary>
        private void WorldBoards()
        {
            foreach (var (id, name) in _main.ActiveWorldBoards())
            {
                string boardId = id;
                var board = Start("I.Chip", name, () => _main.OpenWorldBoard(boardId, "schematic"), 26);
                board.ContextMenu = ViewMenu(("Şema", () => _main.OpenWorldBoard(boardId, "schematic")), ("PCB", () => _main.OpenWorldBoard(boardId, "pcb")),
                    ("Kod", () => _main.OpenWorldBoard(boardId, "code")));
                _list.Children.Add(board);
                foreach (var (page, label, icon) in new[] { ("schematic", "Şema", "I.Schematic"), ("pcb", "PCB", "I.Pcb"), ("code", "Kod", "I.Chip") })
                {
                    var p = page;
                    var row = Start(icon, label, () => _main.OpenWorldBoard(boardId, p), 44);
                    row.ContextMenu = ViewMenu(("Aç", () => _main.OpenWorldBoard(boardId, p)));
                    _pageRows.TryAdd(p, row);   // a guide points at the first board's
                    _viewRows.Add((row, p, boardId));
                    _list.Children.Add(row);
                }
            }

            PageShown();
        }

        private FrameworkElement Row(ProjectMapEntry e)
        {
            var (severity, info, detail) = StateOf(e);
            bool open = _active != null && string.Equals(e.Path, _active, StringComparison.OrdinalIgnoreCase);
            bool dragged = false;
            var row = new ActivatableGrid
            {
                Cursor = System.Windows.Input.Cursors.Hand,
                MinHeight = 24,
                Activate = () =>
                {
                    if (dragged) dragged = false;   // a drag onto a Montaj or a world does not open it
                    else Open(e);
                }
            };
            if (e.Kind is "project" or "model" or "robot")
            {
                // [montaj-proje] dragged onto a Montaj or a world: put into it there
                Point? down = null;
                row.PreviewMouseLeftButtonDown += (_, m) => down = m.GetPosition(row);
                row.PreviewMouseMove += (_, m) =>
                {
                    if (down is not { } d || m.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
                    var now = m.GetPosition(row);
                    if (Math.Abs(now.X - d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    down = null;
                    dragged = true;
                    DragDrop.DoDragDrop(row, new DataObject(MainWindow.ProjectFileFormat, e.Path), DragDropEffects.Copy);
                    Dispatcher.BeginInvoke(new Action(() => dragged = false), System.Windows.Threading.DispatcherPriority.Background);
                };
                row.PreviewMouseLeftButtonUp += (_, _) => down = null;
            }
            row.Describe(e.Title, info);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // [gezgin-simge] what kind of document it is; its colour speaks only when something is wrong with it (a ring or a
            // green dot stood there, the same for all kinds)
            var glyph = MenuIcon(ProjectActions.Makeable.FirstOrDefault(m => m.Kind == e.Kind).Icon ?? (e.Kind == "analysis" ? "I.Analysis" : "I.Sheet"));
            glyph.Margin = new Thickness(8, 0, 6, 0);
            glyph.VerticalAlignment = VerticalAlignment.Center;
            if (severity is RailSeverity.Warning or RailSeverity.Error) glyph.SetResourceReference(Icon.ForegroundProperty, severity == RailSeverity.Error ? "B.Danger" : "B.Warning");
            row.Children.Add(glyph);
            var title = new TextBlock { Text = e.Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = open ? FontWeights.SemiBold : FontWeights.Normal };
            Lang.SetKeep(title, true);   // a document is called what its file is called
            title.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            Grid.SetColumn(title, 1);
            row.Children.Add(title);
            var right = new TextBlock { Text = info, FontSize = TypeScale.Caption, Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            right.SetResourceReference(TextBlock.ForegroundProperty, open ? "B.TextSecondary" : "B.TextMuted");   // [ui-kontrast-aa] on the selection's tint, a step stronger
            Grid.SetColumn(right, 2);
            row.Children.Add(right);

            // [onizleme] what it is, where it is used and where it lies, a moment's rest away
            Shell.HoverPreview.Attach(row, () => Shell.HoverPreview.Card(e.Title, info, new[]
            {
                (Lang.T("Dosya"), System.IO.Path.GetFileName(e.Path)),
                (Lang.T("Değişti"), e.Modified.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
                (Lang.T("Kullanıldığı yer"), detail ?? string.Empty),
            }));
            void Paint(bool hover) => SelectedRow.Paint(row, open, hover ? "B.Hover" : "B.Transparent");
            Paint(false);
            row.MouseEnter += (_, _) => Paint(true);
            row.MouseLeave += (_, _) => Paint(false);
            var menu = new ContextMenu();
            menu.Items.Add(Item("Aç", () => Open(e)));
            // [montaj-proje] into a Montaj (circuits and parts) or a world (parts as bodies, circuits and Montajs as robots)
            if (e.Kind is "project" or "model") menu.Items.Add(Item("Montaja ekle", () => _main.AddToMontaj(e.Path)));
            if (e.Kind is "project" or "model" or "robot") menu.Items.Add(Item("Dünyaya ekle", () => _main.AddToWorld(e.Path)));
            if (e.Kind == "project")
                menu.Items.Add(Item("Montajını ayrı belgeye çıkar", () => _main.SaveMontajAsRobot(e.Path)));   // [l6] a Montaj kept inside the circuit (before)

            if (e.Kind == "analysis")
            {
                // [calisma] the study again on its world as it now is; every study of the project one after another
                menu.Items.Add(Item("Yeniden koş", () => _ = _main.RunStudiesAgain(new[] { e.Path })));
                var all = _entries.Where(x => x.Kind == "analysis").Select(x => x.Path).ToList();
                if (all.Count > 1) menu.Items.Add(Item(Lang.T($"Bütün çalışmaları sırayla koş ({all.Count})"), () => _ = _main.RunStudiesAgain(all)));
            }

            if (e.Kind == "project")
            {
                // its views, each a click away
                foreach (var (page, name) in new[] { ("schematic", "Devre"), ("pcb", "PCB"), ("code", "Kod") })
                {
                    var p = page;
                    menu.Items.Add(Item(name, () =>
                    {
                        Open(e);
                        _main.NavigateStage(p);
                    }));
                }
            }

            menu.Items.Add(new Separator());
            var rename = Item("Yeniden adlandır…", () => _main.RenameDocument(e.Path));
            rename.InputGestureText = "F2";
            menu.Items.Add(rename);
            menu.Items.Add(Item("Çoğalt", () => _main.DuplicateDocument(e.Path)));
            menu.Items.Add(Item("Dışa aktar…", () => _main.ExportDocument(e.Path)));
            var delete = Item("Sil…", () => _main.DeleteDocument(e.Path));
            delete.InputGestureText = Lang.T("Del");
            menu.Items.Add(delete);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Klasörde göster", () => MainWindow.RevealInExplorer(e.Path, false)));
            menu.Items.Add(Item("Yolu kopyala", () =>
            {
                try
                {
                    Clipboard.SetText(e.Path);
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    // the clipboard is busy: nothing copied
                }
            }));
            row.ContextMenu = menu;
            // the keys a file list answers to: F2 renames, Delete deletes
            row.KeyDown += (_, k) =>
            {
                if (k.Key == System.Windows.Input.Key.F2)
                {
                    _main.RenameDocument(e.Path);
                    k.Handled = true;
                }
                else if (k.Key == System.Windows.Input.Key.Delete)
                {
                    _main.DeleteDocument(e.Path);
                    k.Handled = true;
                }
            };
            return row;
        }

        private static Grid Start(string icon, string text, Action run, double indent = 0)
        {
            var row = new ActivatableGrid { MinHeight = 24, Cursor = System.Windows.Input.Cursors.Hand, Activate = run, Margin = new Thickness(indent, 0, 0, 0) };
            row.Describe(text);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var glyph = new Icon { Size = 14, Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            glyph.SetResourceReference(Icon.DataProperty, icon);
            glyph.SetResourceReference(Icon.ForegroundProperty, "B.TextSecondary");
            row.Children.Add(glyph);
            var label = new TextBlock { Text = Lang.T(text), VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            row.SetResourceReference(Panel.BackgroundProperty, "B.Transparent");
            row.MouseEnter += (_, _) => row.SetResourceReference(Panel.BackgroundProperty, "B.Hover");
            row.MouseLeave += (_, _) => row.SetResourceReference(Panel.BackgroundProperty, "B.Transparent");
            return row;
        }

        private static MenuItem Item(string header, Action run)
        {
            var item = new MenuItem { Header = Lang.T(header) };
            item.Click += (_, _) => run();
            return item;
        }

        private void Open(ProjectMapEntry e)
        {
            if (e.Unreadable)
            {
                Workspace.Current.Status = Lang.T("Bu belge okunamadı: ") + System.IO.Path.GetFileName(e.Path);
                return;
            }

            if (!File.Exists(e.Path))
            {
                _ = Rescan();
                return;
            }

            _main.OpenFile(e.Path);
        }

        /// <summary>A document's state dot, the short text on its right and the longer one in its tooltip.</summary>
        internal static (RailSeverity Severity, string Info, string? Detail) StateOf(ProjectMapEntry e)
        {
            if (e.Unreadable) return (RailSeverity.Error, Lang.T("okunamadı"), null);
            switch (e.Kind)
            {
                case "project":
                case "model" when e.UsedIn.Count > 0:
                {
                    // [montaj-ortami] the assemblies it is in and the worlds, apart
                    int assemblies = e.UsedIn.Where(u => u.As == "assembly").Select(u => u.World).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    int worlds = e.UsedIn.Where(u => u.As != "assembly").Select(u => u.World).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    if (assemblies + worlds == 0) return (RailSeverity.None, Lang.T("kullanılmıyor"), null);
                    string detail = Lang.T("Kullanıldığı yerler") + ": " + string.Join(", ", e.UsedIn.Select(u => System.IO.Path.GetFileNameWithoutExtension(u.World) + " (" + ProjectMapWindow.Use(u) + ")"));
                    bool stale = e.UsedIn.Any(u => u.State == RobotLinkState.SourceChanged);
                    var where = new List<string>();
                    if (assemblies > 0) where.Add(Count(assemblies, "1 montajda", "{0} montajda"));
                    if (worlds > 0) where.Add(Count(worlds, "1 dünyada", "{0} dünyada"));
                    string text = string.Join(" · ", where);
                    return stale ? (RailSeverity.Warning, text + ", " + Lang.T("güncel değil"), detail) : (RailSeverity.Ok, text, detail);
                }

                case "world":
                {
                    if (e.Uses.Count == 0) return (RailSeverity.None, string.Empty, null);
                    string detail = Lang.T("İçindekiler") + ": " + string.Join(", ", e.Uses.Select(u => u.Name + " (" + ProjectMapWindow.Use(u) + ")"));
                    if (e.Uses.Any(u => u.State != RobotLinkState.UpToDate && u.State != RobotLinkState.SourceChanged))
                        return (RailSeverity.Error, Lang.T("kaynağı yok"), detail);
                    if (e.Uses.Any(u => u.State == RobotLinkState.SourceChanged)) return (RailSeverity.Warning, Lang.T("güncel değil"), detail);
                    // [montaj-ortami] a Montaj holds circuits and parts ("assembly"), a world assemblies, boards and parts
                    static bool Circuit(ProjectUse u) => u.Project.EndsWith(".rwproj", StringComparison.OrdinalIgnoreCase);
                    int robots = e.Uses.Count(u => u.As == "robot" && !Circuit(u)), boards = e.Uses.Count(u => u.As == "board");
                    int circuits = e.Uses.Count(u => u.As is "assembly" or "robot" && Circuit(u));
                    int bodies = e.Uses.Count(u => u.As == "part" || (u.As == "assembly" && !Circuit(u)));
                    var parts = new List<string>();
                    if (robots > 0) parts.Add(Count(robots, "1 montaj", "{0} montaj"));
                    if (circuits > 0) parts.Add(Count(circuits, "1 devre", "{0} devre"));
                    if (boards > 0) parts.Add(Count(boards, "1 kart", "{0} kart"));
                    if (bodies > 0) parts.Add(Count(bodies, "1 parça", "{0} parça"));
                    return (RailSeverity.Ok, string.Join(" · ", parts), detail);
                }

                default:
                    return (RailSeverity.None, e.Modified.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture), null);
            }
        }

        /// <summary>A count in words, one and many apart so that each language can say both ("1 world", "3 worlds").</summary>
        private static string Count(int n, string one, string many) =>
            n == 1 ? Lang.T(one) : string.Format(CultureInfo.CurrentCulture, Lang.T(many), n);

        private static Button Small(string icon, string tip, Action run)
        {
            var b = new Button { Width = 26, Height = 26, ToolTip = Lang.T(tip), Content = new Icon { Data = (Geometry)Application.Current.FindResource(icon), Size = 13 } };
            b.SetResourceReference(StyleProperty, "Btn.Icon");
            System.Windows.Automation.AutomationProperties.SetName(b, Lang.T(tip));
            b.Click += (_, _) => run();
            return b;
        }
    }
}
