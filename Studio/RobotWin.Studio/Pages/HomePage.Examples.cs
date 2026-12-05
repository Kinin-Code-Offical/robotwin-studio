using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RobotTwin.CoreSim.Design;
using RobotWin.Studio.Examples;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [examples] The start page's examples as cards (D2 "Başlangıç ekranı"): each with a picture drawn from its own
    /// circuit (not a decoration), its level and the areas it uses; a click opens a short info screen first: what it
    /// teaches, its parts, the areas and the tools it needs, then "Aç".
    /// </summary>
    public partial class HomePage
    {
        private static readonly Dictionary<string, BitmapSource?> Pictures = new Dictionary<string, BitmapSource?>(StringComparer.Ordinal);

        /// <summary>What an example uses and needs, from its own circuit.</summary>
        private sealed record ExampleFacts(Schematic Circuit, List<string> Areas, List<(string Name, int Count)> Parts, string Tools);

        private static ExampleFacts FactsOf(ExampleProject ex)
        {
            var sch = ex.Build();
            var lib = Workspace.Current.Library;
            var areas = new List<string> { "Devre" };
            var firmware = sch.Parts.Select(p => p.Parameters.TryGetValue("firmware", out var f) ? f : null).Where(f => !string.IsNullOrEmpty(f)).ToList();
            if (sch.Board != null) areas.Add("PCB");
            if (firmware.Count > 0) areas.Add("Kod");
            if (ex.Page == "assembly") areas.AddRange(new[] { "Montaj", "Dünya" });
            var parts = sch.Parts.Where(p => !string.IsNullOrEmpty(p.PartId))
                .GroupBy(p => Lang.T(lib.Find(p.PartId)?.Name ?? p.PartId))
                .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ThenBy(x => x.Key, StringComparer.CurrentCulture).ToList();
            string tools = firmware.Count == 0 ? "Ek araç gerekmez"
                : firmware.All(f => f!.EndsWith(".hex", StringComparison.OrdinalIgnoreCase)) ? "Yazılımı hazır derlenmiş gelir: derleyici gerekmez (değiştirmek için Arduino derleyicisi, kurulumla gelir)"
                : "Yazılımı açılınca derlenir: Arduino derleyicisi (kurulumla gelir); ESP32 için hızlı kip ek bir şey istemez";
            return new ExampleFacts(sch, areas, parts, tools);
        }

        // ================================================================ [ui-sablon-kesif] search and filters

        private readonly List<(FrameworkElement Card, string Area, string Level, string Text)> _listed = new List<(FrameworkElement, string, string, string)>();
        private string _area = string.Empty, _level = string.Empty;
        private readonly TextBox _templateSearch = new TextBox { Width = 220, Padding = new Thickness(26, 3, 6, 3), Margin = new Thickness(0, 0, 12, 6), VerticalAlignment = VerticalAlignment.Center };

        /// <summary>A template's card kept with what the filters read: its area (circuit, world), its level and its words.</summary>
        private FrameworkElement Listed(FrameworkElement card, string area, string level, string title, string description)
        {
            _listed.Add((card, area, level, Lang.Searchable(title, description)));
            return card;
        }

        /// <summary>The search (an icon, no words in the box) and two rows of chips: the area and the level.</summary>
        private void BuildTemplateFilters()
        {
            var box = new Grid();
            box.Children.Add(_templateSearch);
            var lens = new Theme.Icon { Data = (Geometry)FindResource("I.Search"), Size = 13, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 6), IsHitTestVisible = false };
            lens.SetResourceReference(Theme.Icon.ForegroundProperty, "B.TextMuted");
            box.Children.Add(lens);
            _templateSearch.ToolTip = Lang.T("Şablon ara");
            _templateSearch.TextChanged += (_, _) => FilterTemplates();
            _templateSearch.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    _templateSearch.Text = string.Empty;
                    e.Handled = true;
                }
            };
            TemplateFilters.Children.Add(box);
            void Chips(string group, (string Key, string Label)[] chips, Action<string> set)
            {
                foreach (var (key, label) in chips)
                {
                    var chip = new RadioButton { Content = Lang.T(label), GroupName = group, IsChecked = key.Length == 0, Margin = new Thickness(0, 0, 4, 6), VerticalAlignment = VerticalAlignment.Center };
                    chip.SetResourceReference(StyleProperty, "Chip");
                    string k = key;
                    chip.Checked += (_, _) =>
                    {
                        set(k);
                        FilterTemplates();
                    };
                    TemplateFilters.Children.Add(chip);
                }

                TemplateFilters.Children.Add(new Border { Width = 12 });
            }

            Chips("tpl-area", new[] { ("", "Hepsi"), ("circuit", "Devre"), ("world", "Dünya") }, k => _area = k);
            Chips("tpl-level", new[] { ("", "Her düzey"), ("Başlangıç", "Başlangıç düzeyi"), ("Orta", "Orta düzey"), ("İleri", "İleri düzey") }, k => _level = k);
        }

        private void FilterTemplates()
        {
            var words = Lang.Fold(_templateSearch.Text.Trim()).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int shown = 0;
            foreach (var (card, area, level, text) in _listed)
            {
                bool on = (_area.Length == 0 || area == _area) && (_level.Length == 0 || level == _level) && words.All(w => text.Contains(w));
                card.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                if (on) shown++;
            }

            TemplateNone.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The level as a level ("Başlangıç" alone is also the start page's name).</summary>
        private static string LevelText(string level) => Lang.T(level switch
        {
            "Başlangıç" => "Başlangıç düzeyi",
            "Orta" => "Orta düzey",
            "İleri" => "İleri düzey",
            _ => level
        });

        /// <summary>The level and the areas, under a card's title.</summary>
        private static string MetaText(string level, IEnumerable<string> areas) => LevelText(level) + " · " + string.Join(", ", areas.Select(Lang.T));

        /// <summary>The circuit drawn as its file's picture is (the whole sheet, no grid), to fit a box of the given size.</summary>
        private static BitmapSource? Picture(ExampleProject ex, Schematic sch, double boxWidth = 260, double boxHeight = 150)
        {
            string key = ex.Id + "@" + boxWidth + "x" + boxHeight;
            if (Pictures.TryGetValue(key, out var cached)) return cached;
            BitmapSource? bmp = null;
            try
            {
                var canvas = new Editor.SchematicCanvas { Document = sch };
                canvas.RenderSheet(out var full, 20, clearBackground: true);
                if (full.Width >= 1 && full.Height >= 1)
                {
                    double ppu = 20 * Math.Min(1, Math.Min(boxWidth / full.Width, boxHeight / full.Height));
                    var drawing = canvas.RenderSheet(out var size, ppu, clearBackground: true);
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen()) dc.DrawDrawing(drawing);
                    // twice the pixels: sharp at large display scales, the same size on screen
                    var rtb = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(size.Width * 2)), Math.Max(1, (int)Math.Ceiling(size.Height * 2)), 192, 192, PixelFormats.Pbgra32);
                    rtb.Render(dv);
                    rtb.Freeze();
                    bmp = rtb;
                }
            }
            catch (Exception e) when (e is InvalidOperationException || e is ArgumentException || e is KeyNotFoundException)
            {
                bmp = null;   // the card keeps its icon
            }

            Pictures[key] = bmp;
            return bmp;
        }

        /// <summary>
        /// [kapak] A template card's top: its cover (what the template makes, in 3D) and the icon while the cover is drawn.
        /// No kind chip: a project is a project, whatever it starts with.
        /// </summary>
        private (Grid Area, Image Image, Theme.Icon Icon) CoverArea(string iconKey)
        {
            var image = new Image { Stretch = Stretch.UniformToFill, Height = 136 };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var icon = new Theme.Icon { Data = TryFindResource(iconKey) as Geometry, Size = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 };
            var area = new Grid { Height = 136, ClipToBounds = true };
            area.SetResourceReference(Panel.BackgroundProperty, "B.Canvas");
            area.Children.Add(icon);
            area.Children.Add(image);
            return (area, image, icon);
        }

        /// <summary>[proje] An empty project, the first card: a click opens New project with nothing in it.</summary>
        private FrameworkElement EmptyCard()
        {
            var (area, _, icon) = CoverArea("I.Plus");
            icon.Visibility = Visibility.Visible;
            var title = new TextBlock { Text = Lang.T("Boş proje"), FontSize = TypeScale.Body, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 10, 12, 10) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            var stack = new StackPanel();
            stack.Children.Add(area);
            stack.Children.Add(title);
            var card = new Border { Child = stack, Width = 260, Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ClipToBounds = true };
            card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            card.SetResourceReference(Border.BackgroundProperty, "B.Surface");
            card.MouseEnter += (_, _) => card.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            card.MouseLeave += (_, _) => card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            card.MouseLeftButtonUp += (_, _) => _shell.NewProjectDialog("empty");
            return card;
        }

        /// <summary>[kapak] A world template as a card: its scene as the cover; a click starts a new project from it.</summary>
        private FrameworkElement WorldCard(WorldTemplate t)
        {
            var (area, image, icon) = CoverArea("I.World");
            var title = new TextBlock { Text = t.Title, FontSize = TypeScale.Body, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 10, 12, 2) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            title.Margin = new Thickness(12, 10, 12, 10);
            var stack = new StackPanel();
            stack.Children.Add(area);
            stack.Children.Add(title);
            var card = new Border { Child = stack, Width = 260, Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ClipToBounds = true };
            card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            card.SetResourceReference(Border.BackgroundProperty, "B.Surface");
            card.MouseEnter += (_, _) => card.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            card.MouseLeave += (_, _) => card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            card.MouseLeftButtonUp += (_, _) => _shell.NewProjectDialog("world:" + t.Id);
            Shell.HoverPreview.Attach(card, () => Shell.HoverPreview.Card(t.Title, t.Description, null, image.Source is { } s ? new Image { Source = s, Width = 320, Stretch = Stretch.Uniform } : null));
            image.Source = TemplateCovers.OfWorld(t);
            icon.Visibility = image.Source != null ? Visibility.Collapsed : Visibility.Visible;
            return card;
        }

        /// <summary>A card: the picture (drawn when the page is idle), the title, the level and the areas.</summary>
        private FrameworkElement ExampleCard(ExampleProject ex)
        {
            var (pictureArea, image, icon) = CoverArea(ex.Icon);
            var title = new TextBlock { Text = ex.Title, FontSize = TypeScale.Body, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 10, 12, 2) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            var meta = new TextBlock { Text = LevelText(ex.Level), Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(12, 0, 12, 10), TextTrimming = TextTrimming.CharacterEllipsis };
            var stack = new StackPanel();
            stack.Children.Add(pictureArea);
            stack.Children.Add(title);
            stack.Children.Add(meta);
            var card = new Border { Child = stack, Width = 260, Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ClipToBounds = true };
            Shell.HoverPreview.Attach(card, () => Shell.HoverPreview.Card(ex.Title, ex.Description, null, image.Source is { } s ? new Image { Source = s, Width = 320, Stretch = Stretch.Uniform } : null));
            card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            card.SetResourceReference(Border.BackgroundProperty, "B.Surface");
            card.MouseEnter += (_, _) => card.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            card.MouseLeave += (_, _) => card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            card.MouseLeftButtonUp += (_, _) => ShowExampleInfo(ex);
            // drawn once the page is up, one card at a time: the start page opens at once
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var facts = FactsOf(ex);
                meta.Text = MetaText(ex.Level, facts.Areas);
                // [kapak] the board or the robot in 3D; its circuit's drawing when the GPU cannot draw it
                var cover = TemplateCovers.OfExample(ex);
                image.Stretch = cover != null ? Stretch.UniformToFill : Stretch.Uniform;
                image.Source = cover ?? Picture(ex, facts.Circuit, 240, 120);
                icon.Visibility = image.Source != null ? Visibility.Collapsed : Visibility.Visible;
            }), DispatcherPriority.Background);
            return card;
        }

        /// <summary>The info screen before an example opens: what it teaches, its parts, areas and tools; Aç opens it.</summary>
        private void ShowExampleInfo(ExampleProject ex)
        {
            var facts = FactsOf(ex);
            var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var cancel = new Button { Content = Lang.T("Vazgeç"), Style = (Style)FindResource("Btn.Ghost"), Margin = new Thickness(0, 0, 8, 0) };
            var open = new Button { Content = Lang.T("Aç"), Style = (Style)FindResource("Btn.Primary"), Padding = new Thickness(18, 4, 18, 4) };
            buttons.Children.Add(cancel);
            // [learning] the example that starts a level of the learning path: open it with its guide on the card
            Button? guide = null;
            if (MainWindow.LearningStarts.TryGetValue(ex.Id, out int level))
            {
                guide = new Button
                {
                    Content = Lang.T($"Rehberi başlat · düzey {level}"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 4, 12, 4),
                    ToolTip = Lang.T($"Düzey {level} · {MainWindow.LearningLevelNames[level - 1]}")
                };
                buttons.Children.Add(guide);
            }

            buttons.Children.Add(open);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = ex.Title, Style = (Style)FindResource("Text.Title"), TextWrapping = TextWrapping.Wrap });
            body.Children.Add(new TextBlock { Text = MetaText(ex.Level, facts.Areas), Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 2, 0, 10) });
            if (Picture(ex, facts.Circuit, 496, 156) is { } pic)
            {
                var frame = new Border { Height = 180, Margin = new Thickness(0, 0, 0, 12), CornerRadius = new CornerRadius(6) };
                frame.SetResourceReference(Border.BackgroundProperty, "B.Canvas");
                frame.Child = new Image { Source = pic, Stretch = Stretch.None, Margin = new Thickness(12) };
                body.Children.Add(frame);
            }

            void Section(string head, string text)
            {
                body.Children.Add(new TextBlock { Text = Lang.T(head), Style = (Style)FindResource("Text.Overline"), Margin = new Thickness(0, 6, 0, 4) });
                body.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Text.Body"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            }

            Section("Ne öğretir", ex.Description);
            Section("Parçalar", string.Join(", ", facts.Parts.Take(12).Select(p => p.Count > 1 ? $"{p.Name} ×{p.Count}" : p.Name)) + (facts.Parts.Count > 12 ? " …" : string.Empty));
            Section("Gereken araçlar", Lang.T(facts.Tools));
            root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var window = new Window
            {
                Title = ex.Title, Owner = Window.GetWindow(this), Width = 560, Height = 600, ShowInTaskbar = false, WindowStyle = WindowStyle.ToolWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = root, ShowActivated = !Unattended.Active
            };
            window.SetResourceReference(BackgroundProperty, "B.Surface");
            window.SetResourceReference(ForegroundProperty, "B.Text");
            cancel.Click += (_, _) => window.Close();
            open.Click += (_, _) =>
            {
                window.Close();
                OpenExample(ex);
            };
            if (guide != null)
                guide.Click += (_, _) =>
                {
                    window.Close();
                    if (OpenExample(ex)) _shell.StartLearningGuide(level);   // its first card sees the example open and moves on
                };
            Lang.Translate(root);
            window.Show();
            if (Unattended.Active)
            {
                window.UpdateLayout();
                App.SnapshotTarget = VisualTreeHelper.GetChildrenCount(window) > 0 ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement : root;
            }
        }

        /// <summary>[proje] An example becomes a project of its own (named and placed in the dialog); false when cancelled.</summary>
        private bool OpenExample(ExampleProject example)
        {
            if (Unattended.Active) return OpenExampleUnsaved(example);   // a snapshot shows it without a dialog
            string? before = _shell.ProjectFolder;
            _shell.NewProjectDialog("example:" + example.Id);
            return !string.Equals(before, _shell.ProjectFolder, StringComparison.OrdinalIgnoreCase);
        }

        private bool OpenExampleUnsaved(ExampleProject example)
        {
            Workspace.Current.Load(example.Build(), null);
            Workspace.Current.Status = $"{example.Title} açıldı — F5 ile simüle edin";
            if (example.Page == "assembly") _shell.OpenProjectAssembly(ask: false);   // the example is the robot: nothing to ask
            else _shell.Navigate(example.Page);
            // [assembly] a robot example opens on its Montaj: the robot put together, ▶ runs it on its own code
            if (example.Page == "assembly") Workspace.Current.Status = $"{example.Title}: Montaj'da kuruldu";
            return true;
        }

        /// <summary>--snapshot --page home --fault example-info: the info screen of the first robot example.</summary>
        public void ShowExampleInfoForSnapshot(string? id) =>
            ShowExampleInfo(ExampleProjects.All.FirstOrDefault(e => e.Id == id) ?? ExampleProjects.All.First());
    }
}
