using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [l11] [l10] The project map: a project folder's circuits and robots, worlds, parts, libraries, analyses and recordings,
    /// and which world uses which project as a robot or a board, whether that use is up to date (Sandbox/ProjectMap.cs).
    /// A document opens with a click. Dosya → Proje haritası.
    /// </summary>
    internal sealed class ProjectMapWindow : Window
    {
        private readonly MainWindow _main;
        private readonly StackPanel _list = new StackPanel();
        private readonly TextBlock _summary = new TextBlock();
        private string _folder;
        private bool _busy;

        public ProjectMapWindow(MainWindow main, string folder)
        {
            _main = main;
            _folder = folder;
            Owner = main;
            Title = Lang.T("Proje haritası");
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = R<FontFamily>("F.Ui");
            SetResourceReference(ForegroundProperty, "B.Text");

            var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 20), Width = 640 };
            panel.Children.Add(new TextBlock { Text = Lang.T("Proje haritası"), Style = R<Style>("Text.Title"), FontSize = TypeScale.Heading });
            _summary.Style = R<Style>("Text.Caption");
            _summary.TextWrapping = TextWrapping.Wrap;
            _summary.Margin = new Thickness(0, 6, 0, 14);
            panel.Children.Add(_summary);
            panel.Children.Add(new ScrollViewer { Content = _list, MaxHeight = 480, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) });

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var pick = new Button { Content = Lang.T("Klasör seç…"), Style = R<Style>("Btn.Ghost"), MinWidth = 110 };
            pick.Click += async (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Lang.T("Proje klasörü"), InitialDirectory = Directory.Exists(_folder) ? _folder : null };
                if (dlg.ShowDialog(this) != true) return;
                _folder = dlg.FolderName;
                await Scan();
            };
            row.Children.Add(pick);
            var again = new Button { Content = Lang.T("Yenile"), Style = R<Style>("Btn.Ghost"), MinWidth = 96, Margin = new Thickness(8, 0, 0, 0) };
            again.Click += async (_, _) => await Scan();
            row.Children.Add(again);
            var close = new Button { Content = Lang.T("Kapat"), MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true, IsDefault = true };
            close.Click += (_, _) => Close();
            row.Children.Add(close);
            panel.Children.Add(row);

            var card = new Border
            {
                Margin = new Thickness(20),
                Background = R<Brush>("B.Overlay"),
                BorderBrush = R<Brush>("B.BorderStrong"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Child = panel
            };
            card.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            Content = card;
            Loaded += async (_, _) => await Scan();
        }

        private static T R<T>(string key) => (T)Application.Current.FindResource(key);

        private async Task Scan()
        {
            if (_busy) return;
            _busy = true;
            _summary.Text = Lang.T("Klasör taranıyor…");
            _list.Children.Clear();
            try
            {
                string folder = _folder;
                var entries = await Task.Run(() => ProjectMap.Scan(folder, PartLibrary.Default));
                Show(entries);
            }
            finally
            {
                _busy = false;
            }
        }

        private static readonly (string Kind, string Heading)[] Groups =
        {
            ("project", "Projeler (devre, PCB, kod, montaj)"), ("world", "Dünyalar"), ("part", "Parçalar"), ("library", "Kütüphaneler"),
            ("analysis", "Analizler"), ("recording", "Simülasyon kayıtları"),
        };

        private void Show(List<ProjectMapEntry> entries)
        {
            _list.Children.Clear();
            int changed = entries.Sum(e => e.Uses.Count(u => u.State == RobotLinkState.SourceChanged));
            string head = entries.Count == 0
                ? Lang.T($"{_folder} klasöründe RobotWin belgesi yok.")
                : Lang.T($"{_folder} · {entries.Count} belge");
            _summary.Text = changed > 0 ? head + "\n" + Lang.T($"Projesi değişmiş {changed} robot ya da kart var: dünyası açılınca güncellenebilir.") : head;
            foreach (var (kind, heading) in Groups)
            {
                var group = entries.Where(e => e.Kind == kind).ToList();
                if (group.Count == 0) continue;
                _list.Children.Add(new TextBlock { Text = Lang.T(heading), Style = R<Style>("Text.Overline"), Margin = new Thickness(0, _list.Children.Count == 0 ? 0 : 10, 0, 6) });
                foreach (var e in group) _list.Children.Add(Row(e));
            }
        }

        private FrameworkElement Row(ProjectMapEntry e)
        {
            var text = new StackPanel { Margin = new Thickness(10, 6, 10, 6) };
            var title = new TextBlock { TextWrapping = TextWrapping.Wrap };
            title.Inlines.Add(new System.Windows.Documents.Run(e.Title) { FontWeight = FontWeights.SemiBold });
            title.Inlines.Add(new System.Windows.Documents.Run("   " + Path.GetFileName(e.Path) + " · " + e.Modified.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture))
            { Foreground = R<Brush>("B.TextMuted") });
            text.Children.Add(title);
            string? uses = e.Kind == "project"
                ? (e.UsedIn.Count == 0 ? Lang.T("Bu klasördeki hiçbir dünyada kullanılmıyor") : Lang.T("Kullanıldığı yerler") + ": " + string.Join(", ", e.UsedIn.Select(u => Path.GetFileNameWithoutExtension(u.World) + " (" + Use(u) + ")")))
                : e.Kind == "world" && e.Uses.Count > 0 ? Lang.T("İçindekiler") + ": " + string.Join(", ", e.Uses.Select(u => u.Name + " (" + Use(u) + ")"))
                : e.Unreadable ? Lang.T("Okunamadı") : null;
            if (uses != null) text.Children.Add(new TextBlock { Text = uses, TextWrapping = TextWrapping.Wrap, Style = R<Style>("Text.Caption"), Margin = new Thickness(0, 2, 0, 0) });

            var row = new Border { CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = text, ToolTip = e.Path };
            row.MouseEnter += (_, _) => row.Background = R<Brush>("B.Hover");
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            if (e.Kind is "project" or "world" or "part" or "analysis" or "recording" && !e.Unreadable)
                row.MouseLeftButtonUp += (_, _) =>
                {
                    Close();
                    _main.OpenFile(e.Path);
                };
            return row;
        }

        internal static string Use(ProjectUse u)
        {
            string what = Lang.T(u.As == "robot" ? "robot" : "kart");
            string state = Lang.T(u.State switch
            {
                RobotLinkState.UpToDate => "güncel",
                RobotLinkState.SourceChanged => "projesi değişti",
                RobotLinkState.SourceMissing => "projesi bulunamadı",
                _ => "projesi okunamadı",
            });
            return what + ", " + state;
        }

        /// <summary>
        /// [l10] After a project is saved: the worlds of its folder and the recent ones that use it, said in a notice, so a
        /// change reaching robots and boards elsewhere is known (they are brought up to date when their world opens).
        /// </summary>
        public static void TellWhereUsed(string projectPath)
        {
            if (Unattended.Active) return;
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null) return;
            Task.Run(() =>
            {
                try
                {
                    string? folder = Path.GetDirectoryName(Path.GetFullPath(projectPath));
                    var worlds = new List<string>();
                    if (folder != null)
                        worlds.AddRange(ProjectMap.Scan(folder, PartLibrary.Default, depth: 2, max: 200).Where(x => x.Kind == "world").Select(x => x.Path));
                    worlds.AddRange(RecentFiles.Load().Where(f => f.EndsWith(RobotTwin.CoreSim.Formats.RobotWinFormats.WorldExtension, StringComparison.OrdinalIgnoreCase)));
                    var uses = ProjectMap.WhereUsed(projectPath, worlds, PartLibrary.Default);
                    if (uses.Count == 0) return;
                    var names = uses.Select(u => Path.GetFileNameWithoutExtension(u.World)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    dispatcher.BeginInvoke(new Action(() =>
                        Notices.Show(Lang.T($"Bu proje {names.Count} dünyada kullanılıyor: {string.Join(", ", names)}. Dünyası açılınca güncellenebilir."), NoticeKind.Info)));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
                {
                    // a folder that cannot be read: nothing said
                }
            });
        }
    }
}
