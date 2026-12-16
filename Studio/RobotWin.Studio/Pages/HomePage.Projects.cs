using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [proje-yonetimi] A project managed from the start page: a recent card's right-click (or its … button) opens it,
    /// renames it with its folder, shows it in Explorer, duplicates, pins, takes it off the list or sends it to the recycle
    /// bin; "Tüm projeler" lists every project of the projects folder and every one opened, searched and sorted by name,
    /// date or size.
    /// </summary>
    public partial class HomePage
    {
        private bool _allShown;
        private string _sort = "date";
        private readonly TextBox _projectSearch = new TextBox { Width = 220, Padding = new Thickness(26, 3, 6, 3), Margin = new Thickness(0, 0, 12, 8), VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _allList = new StackPanel();
        private readonly WrapPanel _allBar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        private bool _allBuilt;

        /// <summary>The recent entries, the pinned ones first (a pinned one stays even when it left the recent list).</summary>
        private static List<string> RecentEntries()
        {
            var pinned = AppSettings.Current.PinnedProjects.Where(File.Exists).ToList();
            var rest = RecentFiles.Load().Where(p => !pinned.Contains(p, StringComparer.OrdinalIgnoreCase));
            return pinned.Concat(rest).ToList();
        }

        private static bool IsPinned(string path) => AppSettings.Current.PinnedProjects.Contains(path, StringComparer.OrdinalIgnoreCase);

        /// <summary>The project folder a recent file stands for (its own folder in the projects folder), else null.</summary>
        private static string? ProjectOf(string path)
        {
            string? dir = Path.GetDirectoryName(path);
            return IsProjectFolder(dir) ? dir : null;
        }

        /// <summary>Whether something of the folder (or the file) is open in the app now: it is not moved or deleted under it.</summary>
        private bool InUse(string path, string? folder)
        {
            foreach (var d in Workspace.Current.Documents)
            {
                if (d.FilePath is not { } open) continue;
                if (string.Equals(open, path, StringComparison.OrdinalIgnoreCase)) return true;
                if (folder != null && open.StartsWith(folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return folder != null && _shell.ProjectFolder is { } shown && string.Equals(Path.GetFullPath(shown).TrimEnd('\\', '/'), Path.GetFullPath(folder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A recent entry's menu: open, rename, show in folder, duplicate, pin, take off the list, delete.</summary>
        private ContextMenu ProjectMenu(string path)
        {
            string? folder = ProjectOf(path);
            var menu = new ContextMenu();
            MenuItem Item(string header, Action run)
            {
                var item = new MenuItem { Header = Lang.T(header) };
                item.Click += (_, _) => run();
                return item;
            }

            menu.Items.Add(Item("Aç", () => _shell.OpenFile(path)));
            menu.Items.Add(Item("Yeniden adlandır…", () => RenameEntry(path, folder)));
            menu.Items.Add(Item("Klasörde göster", () => ShowInFolder(path)));
            menu.Items.Add(Item("Çoğalt", () => DuplicateEntry(path, folder)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(IsPinned(path) ? "Sabitlemeyi kaldır" : "Sabitle", () => TogglePin(path)));
            menu.Items.Add(Item("Listeden kaldır", () => RemoveEntry(path)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Sil (Geri Dönüşüm Kutusu'na)", () => DeleteEntry(path, folder)));
            return menu;
        }

        private void Refresh()
        {
            BuildRecent();
            if (_allShown) BuildAllProjects();
        }

        private void RenameEntry(string path, string? folder)
        {
            var owner = Window.GetWindow(this);
            string current = folder != null ? Path.GetFileName(folder) : Path.GetFileNameWithoutExtension(path);
            if (InUse(path, folder))
            {
                Workspace.Current.Status = Lang.T("Açık proje yeniden adlandırılamaz") + ": " + current;
                return;
            }

            string? name = Dialog.Prompt(owner!, Lang.T("Yeniden adlandır"), Lang.T("Yeni ad"), current);
            if (string.IsNullOrWhiteSpace(name) || name.Trim() == current) return;
            try
            {
                string moved;
                if (folder != null)
                {
                    string parent = Path.GetDirectoryName(folder)!;
                    string target = Path.Combine(parent, ProjectActions.Clean(name.Trim()));
                    if (Directory.Exists(target) && !string.Equals(target, folder, StringComparison.OrdinalIgnoreCase))
                        throw new IOException(string.Format(CultureInfo.CurrentCulture, Lang.T("Bu adla bir proje zaten var: {0}"), Path.GetFileName(target)));
                    Directory.Move(folder, target);
                    moved = Path.Combine(target, Path.GetFileName(path));
                }
                else
                {
                    moved = ProjectActions.Rename(path, name.Trim(), Path.GetDirectoryName(path)!);
                }

                RecentFiles.Replace(path, moved);
                Repin(path, moved);
                Workspace.Current.Status = Lang.T("Yeniden adlandırıldı") + ": " + Lang.Name(name.Trim());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Dialog.Show(owner!, Lang.T("Yeniden adlandırılamadı"), ex.Message, Lang.T("Tamam"));
            }

            Refresh();
        }

        private static void ShowInFolder(string path)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                Workspace.Current.Status = ex.Message;
            }
        }

        private void DuplicateEntry(string path, string? folder)
        {
            try
            {
                string copy;
                if (folder != null)
                {
                    string target = ProjectActions.UniqueFolder(Path.GetDirectoryName(folder)!, Path.GetFileName(folder));
                    CopyFolder(folder, target);
                    copy = Path.Combine(target, Path.GetFileName(path));
                    foreach (var doc in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Where(f => ProjectMap.KindOf(f) != null)) ProjectActions.Reidentify(doc);
                }
                else
                {
                    copy = ProjectActions.Duplicate(path);
                }

                RecentFiles.Add(copy);
                Workspace.Current.Status = Lang.T("Çoğaltıldı") + ": " + Lang.Name(folder != null ? Path.GetFileName(Path.GetDirectoryName(copy)!) : Path.GetFileNameWithoutExtension(copy));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Dialog.Show(Window.GetWindow(this)!, Lang.T("Çoğaltılamadı"), ex.Message, Lang.T("Tamam"));
            }

            Refresh();
        }

        private static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
        }

        private void TogglePin(string path)
        {
            var pins = AppSettings.Current.PinnedProjects;
            if (pins.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) == 0) pins.Insert(0, path);
            AppSettings.Current.Save();
            Refresh();
        }

        private static void Repin(string from, string to)
        {
            var pins = AppSettings.Current.PinnedProjects;
            int i = pins.FindIndex(p => string.Equals(p, from, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return;
            pins[i] = to;
            AppSettings.Current.Save();
        }

        private void RemoveEntry(string path)
        {
            RecentFiles.Remove(path);
            if (AppSettings.Current.PinnedProjects.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0) AppSettings.Current.Save();
            Refresh();
        }

        private void DeleteEntry(string path, string? folder)
        {
            var owner = Window.GetWindow(this)!;
            string name = folder != null ? Path.GetFileName(folder) : Path.GetFileName(path);
            if (InUse(path, folder))
            {
                Workspace.Current.Status = Lang.T("Açık proje silinemez") + ": " + name;
                return;
            }

            if (Dialog.Show(owner, Lang.T("Silinsin mi?"), Lang.Name(name) + " → " + Lang.T("Geri Dönüşüm Kutusu"), Lang.T("Sil"), Lang.T("Vazgeç")) != 0) return;
            try
            {
                if (folder != null)
                {
                    if (Unattended.Active) Directory.Delete(folder, true);
                    else Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(folder, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                else
                {
                    ProjectActions.Delete(path);
                }

                RemoveEntry(path);
                Workspace.Current.Status = Lang.T("Geri Dönüşüm Kutusu'na gönderildi") + ": " + Lang.Name(name);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is OperationCanceledException)
            {
                Dialog.Show(owner, Lang.T("Silinemedi"), ex.Message, Lang.T("Tamam"));
            }
        }

        // ================================================================ every project

        /// <summary>One project: its folder (or a lone document), the document it opens, when it last changed, its size.</summary>
        private sealed record ProjectRow(string Name, string Open, string? Folder, DateTime Changed, long Bytes);

        /// <summary>The projects folders' projects and every document opened lately that lies elsewhere.</summary>
        private static List<ProjectRow> AllProjects()
        {
            var rows = new List<ProjectRow>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var recent = RecentFiles.Load();
            try
            {
                foreach (var root in ProjectActions.Roots.Where(Directory.Exists))
                    foreach (var dir in Directory.EnumerateDirectories(root))
                    {
                        var docs = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => ProjectMap.KindOf(f) != null).ToList();
                        if (docs.Count == 0) continue;
                        string open = recent.FirstOrDefault(r => docs.Contains(r, StringComparer.OrdinalIgnoreCase))
                            ?? docs.OrderByDescending(File.GetLastWriteTime).First();
                        var files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => new FileInfo(f)).ToList();
                        rows.Add(new ProjectRow(Path.GetFileName(dir), open, dir, files.Max(f => f.LastWriteTime), files.Sum(f => f.Length)));
                        seen.Add(dir);
                    }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
            }

            foreach (var path in recent.Concat(AppSettings.Current.PinnedProjects).Where(File.Exists))
            {
                string? dir = Path.GetDirectoryName(path);
                if (dir == null || seen.Contains(dir) || ProjectOf(path) != null) continue;
                seen.Add(path);
                var info = new FileInfo(path);
                rows.Add(new ProjectRow(Path.GetFileNameWithoutExtension(path), path, null, info.LastWriteTime, info.Length));
            }

            return rows;
        }

        private void OnAllProjects(object sender, RoutedEventArgs e)
        {
            _allShown = !_allShown;
            AllProjectsButton.Content = Lang.T(_allShown ? "Son çalışmalar" : "Tüm projeler");
            RecentTitle.Text = Lang.T(_allShown ? "Tüm projeler" : "Son çalışmalar");
            RecentList.Visibility = _allShown ? Visibility.Collapsed : Visibility.Visible;
            AllProjectsHost.Visibility = _allShown ? Visibility.Visible : Visibility.Collapsed;
            if (_allShown) BuildAllProjects();
            else BuildRecent();
        }

        private void BuildAllProjects()
        {
            if (!_allBuilt)
            {
                _allBuilt = true;
                var box = new Grid();
                box.Children.Add(_projectSearch);
                var lens = new Theme.Icon { Data = (Geometry)FindResource("I.Search"), Size = 13, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 8), IsHitTestVisible = false };
                lens.SetResourceReference(Theme.Icon.ForegroundProperty, "B.TextMuted");
                box.Children.Add(lens);
                _projectSearch.ToolTip = Lang.T("Proje ara");
                _projectSearch.TextChanged += (_, _) => BuildAllProjects();
                _allBar.Children.Add(box);
                foreach (var (key, label) in new[] { ("date", "Tarih"), ("name", "Ad"), ("size", "Boyut") })
                {
                    var chip = new RadioButton { Content = Lang.T(label), GroupName = "proj-sort", IsChecked = key == _sort, Margin = new Thickness(0, 0, 4, 8), VerticalAlignment = VerticalAlignment.Center };
                    chip.SetResourceReference(StyleProperty, "Chip");
                    string k = key;
                    chip.Checked += (_, _) =>
                    {
                        _sort = k;
                        BuildAllProjects();
                    };
                    _allBar.Children.Add(chip);
                }

                AllProjectsHost.Children.Add(_allBar);
                AllProjectsHost.Children.Add(_allList);
            }

            var words = Lang.Fold(_projectSearch.Text.Trim()).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var rows = AllProjects().Where(r => words.All(w => Lang.Searchable(r.Name, r.Folder ?? r.Open).Contains(w)));
            rows = _sort switch
            {
                "name" => rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
                "size" => rows.OrderByDescending(r => r.Bytes),
                _ => rows.OrderByDescending(r => r.Changed)
            };
            _allList.Children.Clear();
            var list = rows.ToList();
            if (list.Count == 0)
            {
                _allList.Children.Add(new TextBlock { Text = Lang.T("Eşleşen proje yok"), Style = (Style)FindResource("Text.Caption") });
                return;
            }

            foreach (var r in list) _allList.Children.Add(ProjectLine(r));
        }

        private FrameworkElement ProjectLine(ProjectRow r)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 1), MinHeight = 28, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = r.Folder ?? r.Open };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            var icon = new Image { Source = FileIcons.Render(Path.GetExtension(r.Open).ToLowerInvariant(), 32), Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
            grid.Children.Add(icon);
            var name = new TextBlock { Text = r.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = IsPinned(r.Open) ? FontWeights.SemiBold : FontWeights.Normal };
            name.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            Lang.SetKeep(name, true);
            Grid.SetColumn(name, 1);
            grid.Children.Add(name);
            var when = new TextBlock { Text = r.Changed.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture), VerticalAlignment = VerticalAlignment.Center, Style = (Style)FindResource("Text.Caption") };
            Grid.SetColumn(when, 2);
            grid.Children.Add(when);
            var size = new TextBlock { Text = SizeText(r.Bytes), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)FindResource("Text.Caption") };
            Grid.SetColumn(size, 3);
            grid.Children.Add(size);
            grid.MouseEnter += (_, _) => grid.SetResourceReference(Panel.BackgroundProperty, "B.Hover");
            grid.MouseLeave += (_, _) => grid.Background = Brushes.Transparent;
            grid.MouseLeftButtonUp += (_, _) =>
            {
                if (r.Folder != null) _shell.OpenProject(r.Folder, r.Open, Path.GetExtension(r.Open).Equals(".rwworld", StringComparison.OrdinalIgnoreCase) ? "world" : "schematic");
                else _shell.OpenFile(r.Open);
            };
            grid.ContextMenu = ProjectMenu(r.Open);
            return grid;
        }

        private static string SizeText(long bytes) =>
            bytes >= 1 << 20 ? string.Format(CultureInfo.CurrentCulture, "{0:0.#} MB", bytes / 1048576.0)
            : string.Format(CultureInfo.CurrentCulture, "{0:0} kB", Math.Max(1, bytes / 1024.0));

        /// <summary>
        /// [proje-yonetimi] --fault project-manage: three projects made in a scratch projects folder; one renamed with its
        /// folder, one duplicated, one pinned, one taken off the list; the recent cards and the list of every project after.
        /// </summary>
        internal string ProjectManageSnapshot(string root)
        {
            var log = new System.Text.StringBuilder();
            AppSettings.Current.ProjectsFolder = root;
            var paths = new List<string>();
            foreach (var n in new[] { "Alfa", "Beta", "Gama" })
            {
                string dir = Path.Combine(root, n);
                Directory.CreateDirectory(dir);
                paths.Add(ProjectActions.Create(dir, "world", n));
            }

            RecentFiles.Override = paths.ToList();
            log.AppendLine("made: " + string.Join(", ", paths.Select(p => Path.GetFileName(Path.GetDirectoryName(p)))));
            // rename Alfa → Delta, with its folder (as the menu does, without the question)
            string alfa = Path.GetDirectoryName(paths[0])!, delta = Path.Combine(root, "Delta");
            Directory.Move(alfa, delta);
            string moved = Path.Combine(delta, Path.GetFileName(paths[0]));
            paths[0] = moved;
            RecentFiles.Override = paths.ToList();
            log.AppendLine("renamed: " + Directory.Exists(delta) + " " + File.Exists(moved));
            DuplicateEntry(paths[1], ProjectOf(paths[1]));
            log.AppendLine("duplicated: " + string.Join(", ", Directory.EnumerateDirectories(root).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal)));
            AppSettings.Current.PinnedProjects.Clear();
            AppSettings.Current.PinnedProjects.Add(paths[2]);
            log.AppendLine("first card: " + Path.GetFileName(Path.GetDirectoryName(RecentEntries()[0])));
            _allShown = false;
            OnAllProjects(this, new RoutedEventArgs());
            log.AppendLine("every project: " + string.Join(", ", AllProjects().OrderBy(r => r.Name, StringComparer.Ordinal).Select(r => r.Name)) + " · rows " + _allList.Children.Count);
            return log.ToString();
        }
    }
}
