using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RobotTwin.CoreSim.Formats;
using RobotWin.Studio.Branding;
using RobotWin.Studio.Examples;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    public partial class HomePage : UserControl
    {
        private readonly MainWindow _shell;

        public HomePage(MainWindow shell)
        {
            _shell = shell;
            InitializeComponent();
            HeroLogo.Data = Logo.Shape;   // [logo] bare, in the text colour


            ExampleList.Children.Add(EmptyCard());   // [proje] an empty project first
            foreach (var ex in ExampleProjects.All) ExampleList.Children.Add(Listed(ExampleCard(ex), "circuit", ex.Level, ex.Title, ex.Description));   // [examples] Pages/HomePage.Examples.cs
            foreach (var t in WorldTemplates.All) ExampleList.Children.Add(Listed(WorldCard(t), "world", string.Empty, t.Title, t.Description));   // [proje] [kapak] one list: a project is a project, whatever it starts with
            BuildTemplateFilters();   // [ui-sablon-kesif]
            BuildTutorials();   // [egitim-projeleri] Pages/HomePage.Tutorials.cs
            ExampleList.SizeChanged += (_, _) => FitCards(ExampleList, 240);   // [home] the cards share the column's width

            foreach (var (keys, what) in new[]
            {
                ("Ctrl N", "Yeni proje"), ("Ctrl ⇧ N", "Projeye dünya ekle"), ("Ctrl O", "Aç"), ("Ctrl S", "Kaydet"), ("Ctrl W", "Sekmeyi kapat"),
                ("Ctrl \\", "Bölünmüş görünüm"), ("F11", "Tam ekran"), ("F5", "Simülasyon")
            })
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                row.Children.Add(new TextBlock { Text = keys, Style = (Style)FindResource("Text.Mono"), Foreground = (Brush)FindResource("B.TextMuted"), Width = 80 });
                row.Children.Add(new TextBlock { Text = what, Style = (Style)FindResource("Text.Body") });
                Shortcuts.Children.Add(row);
            }

            Loaded += (_, _) => OnShown();
        }


        public void OnShown()
        {
            BuildRecent();
            BuildBackups();
            ShowSystemCheck();
        }

        /// <summary>
        /// [ilk-acilis-kontrol] Until it is closed: what this computer has, as chips (Shell/SystemCheck.cs). An automated run
        /// shows it only when asked (--fault system-check), so the documents' pictures of Home stay as they are.
        /// </summary>
        private void ShowSystemCheck(bool asked = false)
        {
            if (AppSettings.Current.SystemCheckDismissed || SystemHost.Content != null || (Unattended.Active && !asked)) return;
            var close = new Button { Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(6), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Kapat" };
            close.Content = new RobotWin.Studio.Theme.Icon { Data = (Geometry)FindResource("I.Close"), Size = 11 };
            close.Click += (_, _) =>
            {
                AppSettings.Current.SystemCheckDismissed = true;
                AppSettings.Current.Save();
                SystemHost.Content = null;
            };
            var row = new DockPanel { Margin = new Thickness(0, 22, 0, 0) };
            DockPanel.SetDock(close, Dock.Right);
            row.Children.Add(close);
            row.Children.Add(SystemCheck.Chips());
            SystemHost.Content = row;
        }

        /// <summary>[ilk-acilis-kontrol] --fault system-check: the row as on a first start (a picture of it).</summary>
        internal void PrepareSystemCheckSnapshot() => ShowSystemCheck(true);

        private void OnNew(object sender, RoutedEventArgs e) => _shell.NewProject();

        private void OnOpenProject(object sender, RoutedEventArgs e) => _shell.OpenProjectFolder();   // [proje]

        private void OnOpen(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter(MainWindow.OpenFilter), Title = RobotWin.Studio.Shell.Lang.T("Aç"), Multiselect = true };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            foreach (var f in dlg.FileNames) _shell.OpenFile(f);
        }

        private FrameworkElement Row(string title, string description, string tag, Action open)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock { Text = title, Foreground = (Brush)FindResource("B.Text"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0) });
            var desc = new TextBlock { Text = description, Style = (Style)FindResource("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            Grid.SetColumn(desc, 1);
            grid.Children.Add(desc);
            var level = new TextBlock { Text = tag, Style = (Style)FindResource("Text.Caption"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(level, 2);
            grid.Children.Add(level);

            var row = new ActivatableBorder
            {
                Activate = open,
                Child = grid,
                Padding = new Thickness(10, 12, 10, 12),
                BorderBrush = (Brush)FindResource("B.Border"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = description
            };
            row.MouseEnter += (_, _) => row.Background = (Brush)FindResource("B.Hover");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            return row;
        }

        private Button FileButton(string path, string title, string caption)
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal };
            stack.Children.Add(new Image { Source = FileIcons.Render(Path.GetExtension(path).ToLowerInvariant(), 32), Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0) });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 250, Foreground = (Brush)FindResource("B.Text"), FontSize = 13 });
            text.Children.Add(new TextBlock { Text = caption, Style = (Style)FindResource("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 250 });
            stack.Children.Add(text);
            var row = new Button
            {
                Style = (Style)FindResource("Btn.Ghost"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(-8, 0, 0, 2),
                Content = stack,
                ToolTip = path
            };
            row.Click += (_, _) => _shell.OpenFile(path);
            return row;
        }

        private void BuildRecent()
        {
            RecentList.Children.Clear();
            var files = RecentEntries();   // [proje-yonetimi] the pinned ones first
            RecentEmpty.Visibility = files.Count == 0 && !_allShown ? Visibility.Visible : Visibility.Collapsed;
            foreach (var path in files.Take(6)) RecentList.Children.Add(RecentCard(path));
        }

        /// <summary>
        /// [home] A recent file as a card: the picture saved in it (the circuit sheet or the world as it was last seen), its
        /// name, folder and when it was saved; the file type's icon while it has no picture.
        /// </summary>
        private FrameworkElement RecentCard(string path)
        {
            const double width = 196, height = 122;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string label = Kind(ext);
            var picture = new Grid { Width = width, Height = height, ClipToBounds = true, Background = (Brush)FindResource("B.Raised") };   // flat, the theme's surface
            var icon = new Image { Source = FileIcons.Render(ext, 64), Width = 44, Height = 44, Opacity = 0.9 };
            picture.Children.Add(icon);
            // a world fills the card (its floor and sky are part of it); a circuit's sheet sits on the colour
            var image = ext == ".rwworld" ? new Image { Stretch = Stretch.UniformToFill } : new Image { Stretch = Stretch.Uniform, Margin = new Thickness(12, 24, 12, 22) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            picture.Children.Add(image);
            var kindChip = Chip(label, HorizontalAlignment.Left, VerticalAlignment.Top);
            picture.Children.Add(kindChip);
            var stats = Chip(string.Empty, HorizontalAlignment.Left, VerticalAlignment.Bottom);
            stats.Visibility = Visibility.Collapsed;
            picture.Children.Add(stats);
            // [proje-yonetimi] a pinned card's pin, and the card's menu behind a … at its corner (shown under the pointer)
            if (IsPinned(path))
            {
                var pin = new Theme.Icon { Data = (Geometry)FindResource("I.Pin"), Size = 13, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 8), ToolTip = Lang.T("Sabitlendi") };
                pin.SetResourceReference(Theme.Icon.ForegroundProperty, "B.TextSecondary");
                picture.Children.Add(pin);
            }

            var more = new Button { Style = (Style)FindResource("Btn.Icon"), Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0), Opacity = 0, ToolTip = Lang.T("Proje menüsü"), Content = new Theme.Icon { Data = (Geometry)FindResource("I.More"), Size = 14 } };
            System.Windows.Automation.AutomationProperties.SetName(more, Lang.T("Proje menüsü"));
            more.SetResourceReference(Control.BackgroundProperty, "B.Raised");
            more.Click += (_, e) =>
            {
                var menu = ProjectMenu(path);
                menu.PlacementTarget = more;
                menu.IsOpen = true;
                e.Handled = true;   // not the card's own click
            };
            picture.Children.Add(more);
            picture.MouseEnter += (_, _) => more.Opacity = 1;
            picture.MouseLeave += (_, _) => more.Opacity = 0;
            var frame = new Border { Child = picture, BorderBrush = (Brush)FindResource("B.Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), ClipToBounds = true };
            var text = new StackPanel { Width = width, Margin = new Thickness(0, 8, 0, 0) };
            // a file in its own project folder is shown by the project's name: every new project's circuit is "Circuit"
            string folder = Path.GetFileName(Path.GetDirectoryName(path) ?? string.Empty);
            bool inProject = IsProjectFolder(Path.GetDirectoryName(path));
            string title = inProject ? folder : Path.GetFileNameWithoutExtension(path);
            string where = inProject ? Path.GetFileNameWithoutExtension(path) : folder;
            var name = new TextBlock { Text = title, Foreground = (Brush)FindResource("B.Text"), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
            Lang.SetKeep(name, true);   // the user's own name: "Servo kol" stood as "Servo arm"
            text.Children.Add(name);
            string when = File.Exists(path) ? File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm") : RobotWin.Studio.Shell.Lang.T("dosya bulunamadı");
            var caption = new TextBlock { Text = when + " · " + where, Style = (Style)FindResource("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis };
            Lang.SetKeep(caption, true);
            text.Children.Add(caption);
            var stack = new StackPanel();
            stack.Children.Add(frame);
            stack.Children.Add(text);
            var card = new Button
            {
                Style = (Style)FindResource("Btn.Ghost"),
                Padding = new Thickness(6),
                Margin = new Thickness(-6, 0, 10, 10),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = stack,
                ToolTip = path
            };
            card.Click += (_, e) =>
            {
                if (e.OriginalSource is Button b && !ReferenceEquals(b, card)) return;   // the … button's click bubbled here
                _shell.OpenFile(path);
            };
            card.ContextMenu = ProjectMenu(path);   // [proje-yonetimi]
            // [montaj-proje] a world file that is a Montaj says so (its chip read "Dünya")
            System.Threading.Tasks.Task.Run(() => (Preview: ReadPreview(path), Montaj: ext == ".rwworld" && RobotTwin.CoreSim.Sandbox.WorldRobots.IsRobotFile(path))).ContinueWith(t =>
            {
                if (t.Status != System.Threading.Tasks.TaskStatus.RanToCompletion) return;
                var (bitmap, summary) = t.Result.Preview;
                if (t.Result.Montaj && kindChip.Child is TextBlock kindText) kindText.Text = Lang.T("Montaj");
                if (bitmap != null)
                {
                    image.Source = bitmap;
                    icon.Visibility = Visibility.Collapsed;
                }

                string facts = Holds(ext, summary);
                if (facts.Length > 0 && stats.Child is TextBlock tb)
                {
                    tb.Text = facts;
                    stats.Visibility = Visibility.Visible;
                }
            }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
            return card;
        }

        /// <summary>[home] Whether a folder is a project of the projects folder (a new project's own folder).</summary>
        private static bool IsProjectFolder(string? dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                string? parent = Path.GetDirectoryName(Path.GetFullPath(dir));
                return parent != null && ProjectActions.Roots.Any(r => string.Equals(parent.TrimEnd('\\', '/'), Path.GetFullPath(r).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>[home] A file kind's label on its card.</summary>
        private static string Kind(string ext) => ext switch
        {
            ".rwproj" or ".rwsch" => Lang.T("Devre"),
            ".rwworld" => Lang.T("Dünya"),
            ".rwmodel" => Lang.T("Parça"),
            _ => ext.TrimStart('.').ToUpperInvariant()
        };

        /// <summary>[home] What the file holds, from its manifest: parts and code of a circuit, objects, boards and cables of a world.</summary>
        private static string Holds(string ext, System.Collections.Generic.IReadOnlyDictionary<string, string>? s)
        {
            if (s == null) return string.Empty;
            var items = new System.Collections.Generic.List<string>();
            string? Get(string key) => s.TryGetValue(key, out var v) && v != "0" ? v : null;
            if (ext == ".rwworld")
            {
                if (Get("objects") is { } o) items.Add(Lang.T($"{o} nesne"));
                if (Get("boards") is { } b) items.Add(Lang.T($"{b} kart"));
                if (Get("cables") is { } c) items.Add(Lang.T($"{c} kablo"));
            }
            else if (ext == ".rwmodel")
            {
                if (Get("objects") is { } o) items.Add(Lang.T($"{o} gövde"));
            }
            else
            {
                if (Get("parts") is { } p) items.Add(Lang.T($"{p} parça"));
                if (Get("pcb") != null) items.Add("PCB");
                if (Get("firmware") != null) items.Add(Lang.T("kod"));
            }

            return string.Join(" · ", items);
        }

        private Border Chip(string text, HorizontalAlignment h, VerticalAlignment v) => new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x0B, 0x0B, 0x0D)),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(6, 1, 6, 2),
            Margin = new Thickness(6),
            HorizontalAlignment = h,
            VerticalAlignment = v,
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 10.5, FontWeight = FontWeights.SemiBold }   // [palette] a chip on a picture: white on its dark plate in every theme, sized to the thumbnail
        };

        /// <summary>
        /// The picture a RobotWin file carries (preview.png in its ZIP), decoded small and frozen, and its manifest's summary;
        /// nulls when it has none.
        /// </summary>
        private static (BitmapSource? Picture, System.Collections.Generic.IReadOnlyDictionary<string, string>? Summary) ReadPreview(string path)
        {
            try
            {
                if (!File.Exists(path)) return (null, null);
                using var zip = PackedEntry.Open(path);
                var summary = ReadSummary(zip);
                var entry = zip.GetEntry("preview.png");
                if (entry == null || entry.Length > 8 * 1024 * 1024) return (null, summary);
                var data = new MemoryStream();
                using (var s = entry.Open()) s.CopyTo(data);
                data.Position = 0;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 400;
                bmp.StreamSource = data;
                bmp.EndInit();
                bmp.Freeze();
                return (bmp, summary);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is NotSupportedException ||
                                       ex is FileFormatException || ex is ArgumentException)
            {
                return (null, null);
            }
        }

        /// <summary>For the journeys: whether a file's card on the start page has a picture.</summary>
        internal static bool HasPreview(string path) => ReadPreview(path).Picture != null;

        private static System.Collections.Generic.IReadOnlyDictionary<string, string>? ReadSummary(System.IO.Compression.ZipArchive zip)
        {
            var entry = zip.GetEntry("manifest.json");
            if (entry == null || entry.Length > 1024 * 1024) return null;
            try
            {
                using var s = entry.Open();
                using var doc = System.Text.Json.JsonDocument.Parse(s);
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    if (!p.Name.Equals("summary", StringComparison.OrdinalIgnoreCase) || p.Value.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                    var d = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kv in p.Value.EnumerateObject()) d[kv.Name] = kv.Value.ToString();
                    return d;
                }
            }
            catch (System.Text.Json.JsonException)
            {
            }

            return null;
        }

        private void BuildBackups()
        {
            BackupList.Children.Clear();
            try
            {
                var files = Unattended.Active ? new System.Collections.Generic.List<FileInfo>() : Backups.Newest(5);
                foreach (var f in files) BackupList.Children.Add(FileButton(f.FullName, Backups.TitleOf(f.FullName), f.LastWriteTime.ToString("dd.MM.yyyy HH:mm")));
                BackupTitle.Visibility = files.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                // [backup] the last run ended in a crash: the copies made during it come first
                var since = files.Where(f => f.LastWriteTime >= Backups.CrashedRunStart).ToList();
                CrashNote.Visibility = Backups.CrashedLastTime && since.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                CrashText.Text = $"Beklenmedik kapanış · {since.Count} otomatik yedek";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                BackupTitle.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>
        /// [home] The cards of a list share its width: as many columns as fit at <paramref name="min"/> px or more, each card
        /// as wide as its share (with its 12 px gap), so a row ends at the column's edge instead of leaving a band empty.
        /// </summary>
        private static void FitCards(WrapPanel list, double min)
        {
            double w = list.ActualWidth;
            if (w <= 0) return;
            int cols = Math.Max(1, (int)(w / (min + 12)));
            double card = Math.Floor(w / cols - 12 - 0.5);
            foreach (var c in list.Children.OfType<FrameworkElement>())
                if (Math.Abs(c.Width - card) >= 1) c.Width = card;   // only a real change: no layout pass for nothing
        }
    }
}
