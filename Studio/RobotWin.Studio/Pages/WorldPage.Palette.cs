using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Examples;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Pages
{
    public partial class WorldPage
    {
        // ================================================================ palette

        private void OnPaletteTab(object sender, RoutedEventArgs e)
        {
            if (SearchBox.Text.Length > 0) SearchBox.Text = string.Empty;   // each tab starts unfiltered (this rebuilds)
            else BuildLibrary();
        }

        private void OnSearch(object sender, TextChangedEventArgs e) => BuildLibrary();

        /// <summary>The scene tree and the palette shown below it, both.</summary>
        private void BuildPalette()
        {
            BuildTree();
            BuildLibrary();
        }

        /// <summary>[montaj-ortami] The document's own content: its scene tree, always in sight on top of the panel.</summary>
        private void BuildTree()
        {
            _sceneTreeShown = 0;   // [k16] set again as it is built
            TreePanel.Children.Clear();
            TreePanel.ContextMenu = null;
            TreeSearch.ToolTip = Shell.Lang.T("Ad, tür · t:etiket · l:katman");
            BuildScenePalette();
        }

        private void OnTreeSearch(object sender, TextChangedEventArgs e) => BuildTree();

        /// <summary>The ready palettes under the tree: boards or assemblies, parts, mechanics, environment, scripts, terrain.</summary>
        private void BuildLibrary()
        {
            if (Theme.FieldFocus.Waits(Palette, BuildLibrary)) return;   // [ui-tik-kaybi]
            Palette.Children.Clear();
            Palette.ContextMenu = null;
            SearchRow.Visibility = TabParts.IsChecked == true || TabMech.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SearchBox.Tag = Shell.Lang.T("Parça ara");
            if (TabBoards.IsChecked == true && World?.IsAssembly == false) BuildAssembliesPalette();   // [montaj-ortami] a world's Montajlar
            else if (TabBoards.IsChecked == true) BuildBoardsPalette();
            else if (TabParts.IsChecked == true) BuildPartsPalette();
            else if (TabMech.IsChecked == true) BuildMechPalette();
            else if (TabSdk.IsChecked == true) BuildSdkPalette();   // [sdk]
            else BuildEnvironmentPalette();
        }

        private TextBlock Caption(string text, double top = 12) => new TextBlock { Text = text, Style = (Style)FindResource("Text.Overline"), Margin = top == 12 ? (Thickness)FindResource("Gap.Section") : new Thickness(0, top, 0, 6) };   // [d14-1]

        private TextBlock Note(string text) => new TextBlock { Text = text, Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };

        /// <summary>
        /// Facts as a small table, a row each: the name on the left, the value on the right in the mono face. A row whose
        /// value is null is left out. Facts strung on one line with dots read as a sentence.
        /// </summary>
        private static StackPanel InfoTable(params (string Label, string? Value)[] rows) => RobotWin.Studio.Theme.InfoTable.Build(rows);

        /// <summary>
        /// [u18] A paragraph that explains rather than shows: read once, put away with its × for good (Settings → Bring back
        /// the explanations returns them). The palette's standing explanations are these; data and warnings stay notes.
        /// </summary>
        private FrameworkElement Tip(string text) => Shell.Tips.Wrap("world", text, Note(text));

        private Button Action(string text, Action click, string? tip = null, bool primary = false)
        {
            // the button says what it does; what more there is to say goes to screen readers, not a sentence in a tooltip
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6, 10, 6) };
            if (!string.IsNullOrEmpty(tip)) System.Windows.Automation.AutomationProperties.SetHelpText(b, tip);
            if (primary) b.Style = (Style)FindResource("Btn.Primary");
            b.Click += (_, _) => click();
            return b;
        }

        private FrameworkElement Row(string title, string? subtitle, Action click, string? tip = null) => Row(title, subtitle, click, null, null, tip);

        /// <summary>[parca-gorsel] A library part's row: the click adds it, its picture is drawn from the same part.</summary>
        private FrameworkElement PresetRow(string title, string? subtitle, string presetId, Action? click = null) =>
            Row(title, subtitle, click ?? (() => AddComponent(presetId)), "c:" + presetId, PresetMaker(presetId));

        private Func<WorldDocument, WorldObject?> PresetMaker(string presetId) => w => w.AddComponent(Lib, presetId, new WorldPose());

        /// <summary>[parca-gorsel] A body's row (a shape, a wing, a vessel): the click adds it, its picture is drawn from the same body.</summary>
        private FrameworkElement BodyRow(string title, string? subtitle, string shape, double sx, double sy, double sz, Action<WorldObject>? tweak = null) =>
            Row(title, subtitle, () => AddBody(shape, sx, sy, sz, tweak), "b:" + shape + ":" + title, w =>
            {
                var o = w.AddBody(shape, sx, sy, sz, new WorldPose());
                tweak?.Invoke(o);
                return o;
            });

        /// <summary>
        /// A palette row: its name and what it is. [parca-gorsel] With <paramref name="make"/> (what the row puts into a world)
        /// the Part page library's row: a small picture of it and its name on one line, the picture drawn from its own model
        /// when the page is idle and kept for the session (key <paramref name="pictureKey"/>); held under the pointer, the
        /// picture large with what it is (<paramref name="subtitle"/>) on the app's shared hover card.
        /// </summary>
        private FrameworkElement Row(string title, string? subtitle, Action click, string? pictureKey, Func<WorldDocument, WorldObject?>? make, string? tip = null)
        {
            bool pictured = make != null && pictureKey != null;
            var border = new Shell.ActivatableBorder { OwnClick = true, Activate = click, Tag = Shell.Lang.Searchable(title, subtitle), Padding = pictured ? new Thickness(6, 3, 6, 3) : new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = tip };
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis });
            if (!pictured && !string.IsNullOrEmpty(subtitle)) sp.Children.Add(new TextBlock { Text = subtitle, Style = (Style)FindResource("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis });
            if (make != null && pictureKey != null)
            {
                var image = new Image { Width = 22, Height = 22, Stretch = Stretch.Uniform };
                // on a small tile of its own: a dark part (a black tyre) reads on the dark panel
                var tile = new Border { Child = image, Width = 24, Height = 24, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                tile.SetResourceReference(Border.BackgroundProperty, "B.Raised");
                var line = new DockPanel();
                line.Children.Add(tile);
                line.Children.Add(sp);
                border.Child = line;
                border.ToolTip = null;
                Shell.HoverPreview.Attach(border, () => Shell.HoverPreview.Card(title, subtitle ?? tip, null,
                    image.Source is { } pic ? new Image { Source = pic, Width = 200, Height = 150, Stretch = Stretch.Uniform } : null));
                void Show(BitmapSource? picture)
                {
                    image.Source = picture;
                    if (picture == null) tile.Visibility = Visibility.Collapsed;   // none drawn: the row keeps its name, no gap
                }

                if (PalettePictures.TryGet(pictureKey, out var known)) Show(known);
                else if (Shell.Unattended.Active) Show(PalettePictures.Draw(pictureKey, make, Lib));   // a picture at once, not when idle
                else Shell.QuietWindow.When(border, () => Show(PalettePictures.Draw(pictureKey, make, Lib)));   // [pencere-kilit]
            }
            else
            {
                border.Child = sp;
            }

            border.MouseEnter += (_, _) => border.Background = (Brush)FindResource("B.Hover");
            border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
            // a row puts its thing in once per click: the second click of a double-click (opening it, as elsewhere) adds no copy
            int clicks = 1;
            border.MouseLeftButtonDown += (_, e) => clicks = e.ClickCount;
            border.MouseLeftButtonUp += (_, _) =>
            {
                if (clicks == 1) click();
            };
            return border;
        }

        private void BuildBoardsPalette()
        {
            var world = World;
            Palette.Children.Add(Tip("Kendi tasarladığınız kartlar (devre + PCB + kod) bu dünyaya ayrı nesneler olarak girer. Aynı kartı istediğiniz kadar yerleştirebilirsiniz."));
            if (world != null && world.Designs.Count > 0 && !world.IsAssembly)   // [assembly] a Montaj's boards are its projects
            {
                Palette.Children.Add(Caption("Bu dünyadaki kartlar"));
                foreach (var d in world.Designs)
                {
                    int count = world.Objects.Count(o => o.DesignId == d.Id);
                    var sch = d.Package.Schematic;
                    var design = d;
                    Palette.Children.Add(Row(d.Name, $"{sch.Parts.Count} parça · {count} adet yerleşik", () => PlaceDesign(design),
                        "Sağdaki panelden 'Kartı düzenle' ile devresini, PCB'sini ve kodunu açabilirsiniz."));
                }
            }

            Palette.Children.Add(Caption("Kart ekle"));
            bool montaj = world?.IsAssembly == true;
            if (montaj && W.ActiveDocument is { IsMontaj: true } montajTab)
            {
                // [assembly] In a Montaj a project comes in as itself (with or without its PCB) and follows its project.
                Palette.Children.Add(Action("Montaja proje ekle…", () => _main.AddProjectsToMontaj(montajTab),
                    "Açık bir projeyi ya da bir proje dosyasını bu montaja ekler; montaj o projeyi izler"));
            }

            var open = W.Documents.Where(d => d.Kind == DocumentKind.Design && !d.IsEmbedded && !montaj).ToList();
            foreach (var doc in open)
            {
                var d = doc;
                if (d == W.DesignDocument) W.FlushActiveDesign();
                Palette.Children.Add(Row("Açık sekmeden: " + d.BaseTitle, $"{d.Package.Schematic.Parts.Count} parça", () => AddDesignFrom(d.Package, d.FilePath)));
            }

            if (!montaj) Palette.Children.Add(Action("Proje dosyasından kart ekle (.rwproj)…", AddDesignFromFile));
            if (!montaj)
            {
                // [l1-l2] the whole robot (its Montaj: board, parts, chassis, joints, cables), linked to its project
                Palette.Children.Add(Caption("Montaj ekle"));
                foreach (var doc in open.Where(d => d.FilePath != null))
                {
                    var d = doc;
                    Palette.Children.Add(Row("Açık sekmeden montaj: " + d.BaseTitle, "Montaj", () => AddRobotFrom(d.FilePath!)));
                }

                Palette.Children.Add(Action("Proje dosyasından montaj ekle (.rwproj)…", AddRobotFromFile,
                    "Projenin montajını (kart, parçalar, şasi, eklemler, kablolar) tek parça olarak koyar; proje değişince güncellenebilir"));
            }

            Palette.Children.Add(Action("Yeni boş kart tasarla", NewEmptyBoard));
            Palette.Children.Add(Caption("Hazır modül kartları"));
            foreach (var id in new[] { "arduino-uno", "arduino-nano", "esp32-devkit-v1", "esp32-devkitc", "fc-brushed" })
            {
                var preset = Lib.FindPreset(id);
                if (preset == null) continue;
                Palette.Children.Add(PresetRow(preset.Name, null, id));
            }

            RadioPalette();   // [radio]
        }

        private void BuildPartsPalette()
        {
            string q = SearchBox.Text.Trim();
            if (q.Length == 0) ReadyLightsPalette();   // [objs] lights and room light
            var order = new[] { "Geliştirme", "Elektromekanik", "Güç", "Sensör", "Ekran", "Anahtarlama" };
            int Rank(string cat)
            {
                for (int i = 0; i < order.Length; i++)
                {
                    if (cat.StartsWith(order[i], StringComparison.OrdinalIgnoreCase)) return i;
                }

                return order.Length;
            }

            var groups = Lib.Presets
                .Where(p => q.Length == 0 || Shell.Lang.Searchable(p.Name, p.Description, p.Category).Contains(Shell.Lang.Fold(q), StringComparison.Ordinal))   // [lang] both languages
                .GroupBy(p => p.Category)
                .OrderBy(g => Rank(g.Key)).ThenBy(g => g.Key, StringComparer.CurrentCulture);
            int shown = 0;
            foreach (var g in groups)
            {
                Palette.Children.Add(Caption(g.Key, shown == 0 ? 0 : 12));
                foreach (var p in g.Take(q.Length == 0 ? 40 : 200))
                {
                    var id = p.Id;
                    Palette.Children.Add(PresetRow(p.Name, null, id));
                    shown++;
                }
            }

            if (shown == 0) Palette.Children.Add(Tip("Eşleşen parça yok."));
        }

        private void BuildMechPalette()
        {
            Palette.Children.Add(Tip("Gövde, şase, kol, tekerlek ve platform parçaları. Malzeme ve dolulukla kütlesi hesaplanır; servo koluna, motor miline veya birbirine bağlanabilir."));
            Palette.Children.Add(Caption("Temel şekiller"));
            Palette.Children.Add(BodyRow("Kutu", "100 × 60 × 40 mm", "box", 0.1, 0.06, 0.04));
            Palette.Children.Add(BodyRow("Plaka / şase", "200 × 150 × 3 mm", "plate", 0.2, 0.15, 0.003));
            Palette.Children.Add(BodyRow("Kol / çubuk", "120 × 18 × 3 mm", "box", 0.12, 0.018, 0.003));
            Palette.Children.Add(BodyRow("Silindir", "Ø 40 × 60 mm", "cylinder", 0.04, 0.04, 0.06));
            Palette.Children.Add(BodyRow("Tekerlek", "Ø 65 × 26 mm kauçuk lastik", "wheel", 0.065, 0.026, 0.026));
            Palette.Children.Add(BodyRow("Küre / bilye", "Ø 40 mm", "sphere", 0.04, 0.04, 0.04));
            ShellPalette();   // [shell] hollow bodies with lids (Pages/WorldPage.Shells.cs)
            GasPalette();   // [gas] pressure vessels, motors, fins (Pages/WorldPage.Gas.cs)
            LiquidPalette();   // [liquid] water, oil, honey; a glass (Pages/WorldPage.Liquids.cs)
            LiquidBrushPalette();   // [fir-sivi] Pages/WorldPage.PaintBrushes.cs
            Palette.Children.Add(Caption("Uçuş yüzeyleri (gerçek kaldırma, sürükleme, moment)"));
            Palette.Children.Add(BodyRow("Kanat", "1000 mm açıklık, 150 mm veter, Clark Y", "wing", 0.15, 1.0, 0.012, o => { o.Material = "AHŞAP"; o.MassKg = 0.08; o.Name = World!.UniqueName("Kanat"); o.Parameters["airfoil"] = "clarky"; o.Parameters["incidence"] = "2"; o.Parameters["control"] = "aileron"; }));
            Palette.Children.Add(BodyRow("Yatay kuyruk + irtifa dümeni", "300 × 80 mm, NACA 0012", "wing", 0.08, 0.30, 0.006, o => { o.Material = "AHŞAP"; o.MassKg = 0.015; o.Name = World!.UniqueName("Yatay kuyruk"); o.Parameters["airfoil"] = "naca0012"; o.Parameters["incidence"] = "-2"; o.Parameters["control"] = "elevator"; o.Parameters["control.chord"] = "0.35"; }));
            Palette.Children.Add(BodyRow("Dikey kuyruk + yön dümeni", "100 × 80 mm, NACA 0012", "wing", 0.08, 0.10, 0.006, o => { o.Material = "AHŞAP"; o.MassKg = 0.008; o.Name = World!.UniqueName("Dikey kuyruk"); o.Parameters["airfoil"] = "naca0012"; o.Parameters["symmetric"] = "false"; o.Parameters["control"] = "rudder"; }));
            Palette.Children.Add(BodyRow("Masa / sabit zemin", "600 × 400 × 20 mm, sabit", "box", 0.6, 0.4, 0.02, o => { o.IsStatic = true; o.Material = "AHŞAP"; o.Name = World!.UniqueName("Masa"); }));
            ReadyMechPalette();   // [objs] ready wheels, casters, propellers
            DrivePalette();   // [drive] gears, pulleys, bearings, shafts, lead screws (Pages/WorldPage.Drive.cs)
            Palette.Children.Add(Caption("Dışarıdan model"));
            Palette.Children.Add(Action("3D model ya da robot içe aktar (STL, OBJ, PLY, DAE, STEP, IGES, URDF)…", ImportModel,
                "Her şekil kullanılabilir; kütle, ağırlık merkezi ve atalet malzemeden hesaplanır. Bir robot tanımı (URDF ya da xacro) parçaları, eklemleri, sınırları ve motorlarıyla gelir."));
            CellPalette();   // [arm] robot cell parts (Pages/WorldPage.Cell.cs)
            if (SearchBox.Text.Trim() is { Length: > 0 } q) KeepFound(Shell.Lang.Fold(q));
        }

        /// <summary>[mekanik-arama] What is left of the palette when it is searched: the rows and buttons with the text, or all of a section by its heading.</summary>
        private void KeepFound(string q)
        {
            var overline = FindResource("Text.Overline");
            var all = Palette.Children.Cast<UIElement>().ToList();
            Palette.Children.Clear();
            TextBlock? heading = null;
            bool whole = false;
            foreach (var row in all)
            {
                if (row is TextBlock t && t.Style == overline)
                {
                    heading = t;
                    whole = Shell.Lang.Searchable(t.Text).Contains(q, StringComparison.Ordinal);
                    continue;
                }

                string? text = row switch { Shell.ActivatableBorder { Tag: string s } => s, Button { Content: string s } => Shell.Lang.Searchable(s), _ => null };
                if (text == null || !(whole || text.Contains(q, StringComparison.Ordinal))) continue;
                if (heading != null)
                {
                    if (Palette.Children.Count == 0) heading.Margin = new Thickness(0, 0, 0, heading.Margin.Bottom);
                    Palette.Children.Add(heading);
                    heading = null;
                }

                Palette.Children.Add(row);
            }

            if (Palette.Children.Count == 0) Palette.Children.Add(Tip("Eşleşen parça yok."));
        }

        private void BuildEnvironmentPalette()
        {
            var world = World;
            if (world == null) return;
            var env = world.Environment;
            Palette.Children.Add(Caption("Dünya", 0));
            var title = new TextBox { Text = world.Title, Margin = new Thickness(0, 0, 0, 8) };
            title.LostFocus += (_, _) =>
            {
                if (title.Text != world.Title) Edit("Dünya adı değişti", () => world.Title = title.Text);
            };
            Palette.Children.Add(title);

            Palette.Children.Add(Caption("Yerçekimi"));
            var g = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (name, value) in new[] { ("Dünya · 9.81 m/s²", 9.81), ("Ay · 1.62 m/s²", 1.62), ("Mars · 3.71 m/s²", 3.71), ("Jüpiter · 24.8 m/s²", 24.79), ("Sıfır yerçekimi", 0.0) })
            {
                var item = new ComboBoxItem { Content = Lang.Numbers(Lang.T(name)), Tag = value };
                if (Math.Abs(env.Gravity - value) < 1e-3) item.IsSelected = true;
                g.Items.Add(item);
            }

            g.SelectionChanged += (_, _) =>
            {
                if (g.SelectedItem is ComboBoxItem it && Math.Abs((double)it.Tag - env.Gravity) > 1e-6) Edit("Yerçekimi değişti", () => env.Gravity = (double)it.Tag);
            };
            Palette.Children.Add(g);

            Palette.Children.Add(NumberField("Ortam sıcaklığı (°C)", env.AmbientC, v => Edit("Ortam sıcaklığı değişti", () => env.AmbientC = v), -40, 125));
            Palette.Children.Add(Caption("Zemin"));
            FloorFields(world, e => Palette.Children.Add(e));   // [sonsuz-taban] Pages/WorldPage.Floor.cs
            Palette.Children.Add(Caption("Nesneler"));
            var breaks = new CheckBox { Content = "Parçalar kırılabilir", IsChecked = env.Fracture, Style = (Style)FindResource("Switch"), Margin = new Thickness(0, 0, 0, 8) };   // [canli-kirilma]
            breaks.Click += (_, _) =>
            {
                Edit("Kırılma değişti", () => env.Fracture = breaks.IsChecked == true);
                if (_session.Engine is { } engine)
                    using (SimThread.Hold()) engine.SetFracture(env.Fracture);
            };
            Palette.Children.Add(breaks);
            Palette.Children.Add(Action("Engel ekle (200 × 200 × 150 mm)", () => Edit("Engel eklendi", () =>
            {
                var p = Scene.DropPoint();
                env.Obstacles.Add(new WorldObstacle { X = p.X + 0.3, Y = p.Y });
            })));
            if (env.Obstacles.Count > 0) Palette.Children.Add(Action($"Engelleri temizle ({env.Obstacles.Count})", () => Edit("Engeller silindi", () => env.Obstacles.Clear())));
            SceneLightsPalette();   // [isik] point, spot, directional, area (Pages/WorldPage.Light.cs)
            TerrainPropsPalette();   // [dunya-duzenleme] stones, trees, cones … with pictures (Pages/WorldPage.TerrainPanel.cs)
            ScatterPalette(world);   // [fir-sacma] Pages/WorldPage.Scatter.cs
            HeatBrushPalette();   // [fir-isi] Pages/WorldPage.PaintBrushes.cs
            SenseEnvironmentPalette(world);   // [sense] light, floor, tapes, GPS origin
            SdkEnvironmentPalette(world);   // [sdk] atmosphere, wind, aerodynamics, force fields
            CfdPalette(world);   // [cfd-sinir] Pages/WorldPage.Cfd.cs
            RosPalette();   // [ros] Pages/WorldPage.Ros.cs
        }

        private FrameworkElement NumberField(string label, double value, Action<double> set, double min = double.MinValue, double max = double.MaxValue, string format = "0.###")
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("B.TextSecondary"), TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent };
            grid.Children.Add(caption);
            var box = new TextBox { Text = value.ToString(format, CultureInfo.CurrentCulture), HorizontalContentAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(box, 1);
            grid.Children.Add(box);
            // [k10-k14] the label's unit ("Zemin genişliği (m)") may be typed after the value; outside the range is refused with the reason
            var unit = System.Text.RegularExpressions.Regex.Match(label, @"\(([^()]+)\)\s*$");
            bool isUnit = unit.Success && unit.Groups[1].Value.Length <= 8 && !unit.Groups[1].Value.Any(c => char.IsDigit(c) || char.IsWhiteSpace(c) || c == '=');
            var check = Theme.NumberCheck.Attach(box, isUnit ? unit.Groups[1].Value : string.Empty,
                min <= double.MinValue ? double.NegativeInfinity : min, max >= double.MaxValue ? double.PositiveInfinity : max);
            void Apply()
            {
                string shown = value.ToString(format, CultureInfo.CurrentCulture);
                if (box.Text.Trim() == shown) return;
                var r = check.Take();
                if (r.Ok && Math.Abs(r.Value - value) > 1e-12)
                {
                    value = r.Value;
                    check.SetQuietly(value.ToString(format, CultureInfo.CurrentCulture));
                    set(r.Value);
                }
                else
                {
                    check.SetQuietly(shown);
                }
            }

            box.LostFocus += (_, _) => Apply();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Apply();
            };
            // [ui-sayi] the label dragged sideways changes the value (Shift finer, Ctrl coarser), set once when let go
            Theme.NumberScrub.Attach(caption, box, () => value, v =>
            {
                value = v;
                check.SetQuietly(v.ToString(format, CultureInfo.CurrentCulture));
                set(v);
            }, min <= double.MinValue ? double.NegativeInfinity : min, max >= double.MaxValue ? double.PositiveInfinity : max, format);
            caption.ToolTip = null;
            return grid;
        }
    }
}
