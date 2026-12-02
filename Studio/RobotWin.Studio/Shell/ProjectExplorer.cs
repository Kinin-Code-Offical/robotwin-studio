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
    /// [l11] The project explorer, the window's left panel: the open document's folder by kind (projects, parts, worlds, studies,
    /// recordings, library parts), each with its state and where it is used, from the project map (Sandbox/ProjectMap.cs):
    /// a project in how many worlds and whether one holds it out of date, a world's robots and boards. A click opens the
    /// document in its editor and the open one is marked. It follows the folder's files as they change (saved here or
    /// anywhere else). A document opened from a subfolder keeps the folder above it.
    /// </summary>
    internal sealed class ProjectExplorer : Border
    {
        public const double PanelWidth = 260;

        private readonly MainWindow _main;
        private readonly StackPanel _list = new StackPanel { Margin = new Thickness(6, 0, 6, 10) };
        private readonly TextBlock _title = new TextBlock { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 14, 8) };
        private readonly DispatcherTimer _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        private FileSystemWatcher? _watcher;
        private string? _folder;
        private string? _active;
        private List<ProjectMapEntry> _entries = new List<ProjectMapEntry>();
        private bool _busy;
        private bool _again;

        /// <summary>Its own close button was pressed.</summary>
        public event Action? CloseRequested;

        public ProjectExplorer(MainWindow main)
        {
            _main = main;
            Width = PanelWidth;
            SetResourceReference(BackgroundProperty, "B.Canvas");
            SetResourceReference(BorderBrushProperty, "B.Border");
            BorderThickness = new Thickness(0, 0, 1, 0);
            _note.SetResourceReference(StyleProperty, "Text.Caption");
            _settle.Tick += async (_, _) =>
            {
                _settle.Stop();
                await Rescan();
            };

            var head = new DockPanel { Margin = new Thickness(14, 8, 6, 4) };
            var close = Small("I.Close", "Gezgini kapat (Ctrl+B)", () => CloseRequested?.Invoke());
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            var map = Small("I.Table", "Proje haritası: her belge ve kullanıldığı yerler, ayrıntılı", () => _main.ShowProjectMap());
            DockPanel.SetDock(map, Dock.Right);
            head.Children.Add(map);
            var again = Small("I.Reset", "Yenile", async () => await Rescan());
            DockPanel.SetDock(again, Dock.Right);
            head.Children.Add(again);
            head.Children.Add(_title);

            var dock = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
            DockPanel.SetDock(_note, Dock.Top);
            dock.Children.Add(_note);
            dock.Children.Add(new ScrollViewer
            {
                Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
            });
            Child = dock;
            IsVisibleChanged += (_, _) => Watch(IsVisible ? _folder : null);
            Show();
        }

        /// <summary>A folder is shown (a saved document has been open).</summary>
        public bool HasFolder => _folder != null;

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
            if (folder != null && (_folder == null || !Inside(folder, _folder)))
            {
                _folder = folder;
                if (IsVisible) Watch(folder);
                _ = Rescan();
                return;
            }

            if (marked) Show();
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
                }
                while (_again);
            }
            finally
            {
                _busy = false;
            }
        }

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

        private static readonly (string Kind, string Heading)[] Groups =
        {
            ("project", "Projeler"), ("model", "Parçalar"), ("world", "Dünyalar"), ("analysis", "Çalışmalar"), ("recording", "Kayıtlar"),
            ("part", "Kütüphane parçaları"), ("library", "Kütüphaneler"),
        };

        private void Show()
        {
            _list.Children.Clear();
            if (_folder == null)
            {
                _title.Text = Lang.T("Proje");
                _note.Text = Lang.T("Kaydedilmiş bir belge açınca klasöründeki projeler, parçalar ve dünyalar burada görünür.");
                // nothing saved yet: what to start with, in the panel's place
                _list.Children.Add(Start("I.Plus", "Yeni proje", () => _main.NewProject()));
                _list.Children.Add(Start("I.Folder", "Aç…", () => _main.OpenWithDialog()));
                return;
            }

            string name = System.IO.Path.GetFileName(_folder.TrimEnd(System.IO.Path.DirectorySeparatorChar));
            _title.Text = name.Length > 0 ? name : _folder;
            _title.ToolTip = _folder;
            int stale = _entries.Sum(e => e.Uses.Count(u => u.State == RobotLinkState.SourceChanged));
            _note.Text = _entries.Count == 0 ? Lang.T("Bu klasörde RobotWin belgesi yok.")
                : Count(_entries.Count, "1 belge", "{0} belge") + (stale > 0 ? " · " + Count(stale, "1 robot ya da kart eskide", "{0} robot ya da kart eskide") : string.Empty);
            foreach (var (kind, heading) in Groups)
            {
                var group = _entries.Where(e => e.Kind == kind).ToList();
                if (group.Count == 0) continue;
                var caption = new TextBlock { Text = Lang.T(heading), Margin = new Thickness(8, _list.Children.Count == 0 ? 2 : 12, 8, 4) };
                caption.SetResourceReference(StyleProperty, "Text.Overline");
                _list.Children.Add(caption);
                foreach (var e in group) _list.Children.Add(Row(e));
            }
        }

        private FrameworkElement Row(ProjectMapEntry e)
        {
            var (severity, info, detail) = StateOf(e);
            bool open = _active != null && string.Equals(e.Path, _active, StringComparison.OrdinalIgnoreCase);
            var row = new ActivatableGrid { Cursor = System.Windows.Input.Cursors.Hand, MinHeight = 30, Activate = () => Open(e) };
            row.Describe(e.Title, info);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(10, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            switch (severity)
            {
                case RailSeverity.Ok:
                    dot.SetResourceReference(Shape.FillProperty, "B.Success");
                    break;
                case RailSeverity.Warning:
                    dot.SetResourceReference(Shape.FillProperty, "B.Warning");
                    break;
                case RailSeverity.Error:
                    dot.SetResourceReference(Shape.FillProperty, "B.Danger");
                    break;
                default:
                    dot.SetResourceReference(Shape.StrokeProperty, "B.TextMuted");
                    dot.StrokeThickness = 1.2;
                    break;
            }

            row.Children.Add(dot);
            var title = new TextBlock { Text = e.Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = open ? FontWeights.SemiBold : FontWeights.Normal };
            title.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            Grid.SetColumn(title, 1);
            row.Children.Add(title);
            var right = new TextBlock { Text = info, FontSize = TypeScale.Caption, Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            right.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
            Grid.SetColumn(right, 2);
            row.Children.Add(right);

            row.ToolTip = e.Path + (detail != null ? "\n" + detail : string.Empty);
            void Paint(bool hover) => row.SetResourceReference(Panel.BackgroundProperty, open ? "B.Selection" : hover ? "B.Hover" : "B.Transparent");
            Paint(false);
            row.MouseEnter += (_, _) => Paint(true);
            row.MouseLeave += (_, _) => Paint(false);
            var menu = new ContextMenu();
            menu.Items.Add(Item("Aç", () => Open(e)));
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
            return row;
        }

        private static FrameworkElement Start(string icon, string text, Action run)
        {
            var row = new ActivatableGrid { MinHeight = 30, Cursor = System.Windows.Input.Cursors.Hand, Activate = run };
            row.Describe(text);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var glyph = new Icon { Size = 14, Margin = new Thickness(8, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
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
                {
                    int worlds = e.UsedIn.Select(u => u.World).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    if (worlds == 0) return (RailSeverity.None, Lang.T("kullanılmıyor"), null);
                    string detail = Lang.T("Kullanıldığı yerler") + ": " + string.Join(", ", e.UsedIn.Select(u => System.IO.Path.GetFileNameWithoutExtension(u.World) + " (" + ProjectMapWindow.Use(u) + ")"));
                    bool stale = e.UsedIn.Any(u => u.State == RobotLinkState.SourceChanged);
                    return stale ? (RailSeverity.Warning, Count(worlds, "1 dünyada, eskide", "{0} dünyada, eskide"), detail) : (RailSeverity.Ok, Count(worlds, "1 dünyada", "{0} dünyada"), detail);
                }

                case "world":
                {
                    if (e.Uses.Count == 0) return (RailSeverity.None, string.Empty, null);
                    string detail = Lang.T("İçindekiler") + ": " + string.Join(", ", e.Uses.Select(u => u.Name + " (" + ProjectMapWindow.Use(u) + ")"));
                    if (e.Uses.Any(u => u.State != RobotLinkState.UpToDate && u.State != RobotLinkState.SourceChanged))
                        return (RailSeverity.Error, Lang.T("kaynağı yok"), detail);
                    if (e.Uses.Any(u => u.State == RobotLinkState.SourceChanged)) return (RailSeverity.Warning, Lang.T("eskide kaldı"), detail);
                    int robots = e.Uses.Count(u => u.As == "robot"), boards = e.Uses.Count - robots;
                    var parts = new List<string>();
                    if (robots > 0) parts.Add(Count(robots, "1 robot", "{0} robot"));
                    if (boards > 0) parts.Add(Count(boards, "1 kart", "{0} kart"));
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
