using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Mechanics;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-cesit] What a render gives, as a catalogue: each kind of result a tile with its icon, a line on what it shows and
    /// what it costs, its own settings folded inside; ready-made choices on top. The solved analyses (stress, air, heat,
    /// natural frequencies) run with the recording; the reports (motion, joints, energy, power, vibration, contacts, fatigue)
    /// are read from it afterwards in a moment, each in its own tab, the motion's trails in the replay too.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly Dictionary<RenderReportKind, CheckBox> _reportBoxes = new Dictionary<RenderReportKind, CheckBox>();
        private readonly CheckBox _trails = new CheckBox { IsChecked = true, ToolTip = "Hareket izleri: her gövdenin yolu, hızına göre renkli" };
        private readonly List<TabItem> _reportTabs = new List<TabItem>();
        private List<(string Id, Vec3[] Points, float[] Speeds)>? _trailCache;
        private double _trailSpeedMax = 1;

        private static readonly (RenderReportKind Kind, string Title, string Description, string Icon)[] ReportKinds =
        {
            (RenderReportKind.Motion, "Hareket izleri", "Her gövdenin yolu sahnede, hızına göre renkli; yolun uzunluğu, en yüksek hız ve ivme.", "I.Move"),
            (RenderReportKind.Joints, "Eklemler", "Her eklemin açı aralığı, hızı, tepki kuvveti ve momenti, sürücü torku ve gücü.", "I.Joint"),
            (RenderReportKind.Contacts, "Temas ve darbe", "Hangi gövde ne zaman ne kadar sert dokundu; darbeler.", "I.Force"),
            (RenderReportKind.Fatigue, "Yorulma ömrü", "Kayıttaki yüklerle her parçanın en zayıf noktası kaç tekrarda kırılır (gerilmeyle birlikte).", "I.Loop"),
            (RenderReportKind.Spectrum, "Titreşim spektrumu", "Gövdelerin hangi frekanslarda sarsıldığı, parçaların doğal frekanslarının yanında (rezonans).", "I.Scope"),
            (RenderReportKind.Energy, "Enerji bilançosu", "Kinetik, potansiyel ve mekanik enerji; pillerin verdiği, motorların yaptığı iş, ısıya dönen.", "I.Spark"),
            (RenderReportKind.Power, "Güç ve pil", "Devrenin her parçasının çektiği güç; pillerin şarjı ve bu tüketimle ne kadar dayanacağı.", "I.Meter"),
        };

        private CheckBox ReportBox(RenderReportKind kind)
        {
            if (!_reportBoxes.TryGetValue(kind, out var box))
            {
                box = new CheckBox { IsChecked = kind is RenderReportKind.Motion or RenderReportKind.Energy };
                _reportBoxes[kind] = box;
            }

            return box;
        }

        /// <summary>[r-cesit] The reports ticked, by their kind's name, for the settings.</summary>
        private List<string> SelectedReports() => _reportBoxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key.ToString()).ToList();

        private bool ReportShown(RenderReportKind kind) =>
            _result != null && _result.Settings.Reports.Contains(kind.ToString());

        // ================================================================ the catalogue

        /// <summary>The catalogue of what a render gives, with the solved analyses' settings inside their tiles.</summary>
        private FrameworkElement Catalogue(FrameworkElement stressDetails, FrameworkElement airDetails)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            panel.Children.Add(new TextBlock { Text = Lang.T("Ne render edilsin?"), FontWeight = FontWeights.SemiBold, Foreground = Res("B.Text"), Margin = new Thickness(0, 0, 0, 6) });
            panel.Children.Add(Presets());
            CheckBox R(RenderReportKind k) => ReportBox(k);
            (string Title, string Description, string Icon) Meta(RenderReportKind k)
            {
                var m = ReportKinds.First(x => x.Kind == k);
                return (m.Title, m.Description, m.Icon);
            }

            FrameworkElement Report(RenderReportKind k, FrameworkElement? details = null)
            {
                var (title, description, icon) = Meta(k);
                return Tile(R(k), title, description, icon, "anında", details);
            }

            panel.Children.Add(Category("Hareket"));
            panel.Children.Add(Report(RenderReportKind.Motion));
            panel.Children.Add(Report(RenderReportKind.Joints));
            panel.Children.Add(Report(RenderReportKind.Contacts, Note("Temaslar kayıt hızında okunur: iki örnek arasındaki kısa bir vuruş darbe olayı olarak görünür.")));

            panel.Children.Add(Category("Yapı ve titreşim"));
            panel.Children.Add(Tile(_stressOn, "Gerilme", "Seçilen parçaların von Mises gerilmesi, kayıttaki yüklerden; deformasyon büyütülmüş.", "I.Stress", "ağır", stressDetails));
            panel.Children.Add(Tile(_modal, "Doğal frekanslar", "Gerilmesi çözülen her parçanın en düşük altı doğal frekansı ve titreşim biçimi.", "I.Meander", "orta"));
            panel.Children.Add(Report(RenderReportKind.Fatigue, Note("Yorulma gerilmenin karelerinden hesaplanır; işaretlenince gerilme de açılır.")));
            panel.Children.Add(Report(RenderReportKind.Spectrum, Note("Doğal frekanslar da açıksa bir parçanınkine %10 yakın tepe rezonans diye işaretlenir.")));
            R(RenderReportKind.Fatigue).Checked += (_, _) => _stressOn.IsChecked = true;

            panel.Children.Add(Category("Isı ve akış"));
            panel.Children.Add(Tile(_thermal, "Isınma", "Kartların, motorların ve parçaların sıcaklığı; ısı kamerası ve sıcaklık alanları.", "I.Vapour", "hafif"));
            panel.Children.Add(Tile(_aero, "Hava akışı (3B, zamanla)", "Rüzgârın ve hareket eden parçaların havası; akım çizgileri, kesit, duman.", "I.Wind", "en ağır", airDetails));

            panel.Children.Add(Category("Elektrik ve enerji"));
            panel.Children.Add(Report(RenderReportKind.Power));
            panel.Children.Add(Report(RenderReportKind.Energy));
            return panel;
        }

        private TextBlock Category(string text)
        {
            var t = new TextBlock { Text = Lang.T(text), FontSize = 11.5, Margin = new Thickness(0, 12, 0, 2) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            return t;
        }

        private static TextBlock Note(string text)
        {
            var t = new TextBlock { Text = Lang.T(text), TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 2) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            return t;
        }

        /// <summary>
        /// One kind of result: its box with the title and a line on what it shows (the whole label switches it), its icon, what
        /// it costs, and its own settings folded below while it is on. The tile takes the accent while it is on.
        /// </summary>
        private FrameworkElement Tile(CheckBox box, string title, string description, string icon, string cost, FrameworkElement? details = null)
        {
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = Lang.T(title), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var line = new TextBlock { Text = Lang.T(description), TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 1, 0, 0) };
            line.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
            texts.Children.Add(line);
            box.Content = texts;
            box.Foreground = Res("B.Text");
            box.VerticalContentAlignment = VerticalAlignment.Top;

            var head = new DockPanel();
            var glyph = new RobotWin.Studio.Theme.Icon { Data = (Geometry)Application.Current.FindResource(icon), Size = 16, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Top };
            glyph.SetResourceReference(RobotWin.Studio.Theme.Icon.ForegroundProperty, "B.TextSecondary");
            var price = new TextBlock { Text = Lang.T(cost), FontSize = 11, Margin = new Thickness(8, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            price.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
            DockPanel.SetDock(glyph, Dock.Left);
            DockPanel.SetDock(price, Dock.Right);
            head.Children.Add(glyph);
            head.Children.Add(price);
            head.Children.Add(box);

            var body = new StackPanel();
            body.Children.Add(head);
            if (details != null)
            {
                details.Margin = new Thickness(24, 6, 0, 0);
                details.Visibility = box.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                body.Children.Add(details);
            }

            var tile = new Border { Child = body, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(8, 6, 8, 8), Margin = new Thickness(0, 4, 0, 0) };
            void Mark()
            {
                tile.SetResourceReference(Border.BorderBrushProperty, box.IsChecked == true ? "B.Accent" : "B.Border");
                tile.SetResourceReference(Border.BackgroundProperty, box.IsChecked == true ? "B.AccentSoft" : "B.Transparent");
                if (details != null) details.Visibility = box.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            }

            box.Checked += (_, _) => Mark();
            box.Unchecked += (_, _) => Mark();
            Mark();
            return tile;
        }

        /// <summary>[r-cesit] Ticks a ready-made choice by its key (quick, structure, heat, electric, all): snapshots, scripts.</summary>
        public void ApplyPreset(string key)
        {
            if (_presetActions.TryGetValue(key, out var apply)) apply();
        }

        private readonly Dictionary<string, Action> _presetActions = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Ready-made choices: each ticks what it names and clears the rest (the air only where there is air to move).</summary>
        private FrameworkElement Presets()
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
            var all = ReportKinds.Select(k => k.Kind).ToArray();
            void Set(bool stress, bool modal, bool thermal, bool air, params RenderReportKind[] reports)
            {
                _stressOn.IsChecked = stress && _parts.Children.OfType<CheckBox>().Any();
                _modal.IsChecked = modal;
                _thermal.IsChecked = thermal;
                _aero.IsChecked = air && AirMoves(_world).Moves;
                foreach (var k in all) ReportBox(k).IsChecked = reports.Contains(k);
            }

            foreach (var (key, name, tip, apply) in new (string, string, string, Action)[]
            {
                ("quick", "Hızlı bakış", "Hareket, eklemler, temas ve enerji: yalnız kayıt, saniyeler sürer", () => Set(false, false, false, false, RenderReportKind.Motion, RenderReportKind.Joints, RenderReportKind.Contacts, RenderReportKind.Energy)),
                ("structure", "Yapı", "Gerilme, doğal frekanslar, yorulma, titreşim ve temas", () => Set(true, true, false, false, RenderReportKind.Fatigue, RenderReportKind.Spectrum, RenderReportKind.Contacts)),
                ("heat", "Isı", "Isınma ve parçaların gücü", () => Set(false, false, true, false, RenderReportKind.Power)),
                ("electric", "Elektrik ve enerji", "Güç, pil ve enerji bilançosu", () => Set(false, false, false, false, RenderReportKind.Power, RenderReportKind.Energy)),
                ("all", "Hepsi", "Her analiz ve her rapor (hava yalnız havayı iten bir şey varsa)", () => Set(true, true, true, true, all)),
            })
            {
                _presetActions[key] = apply;
                _presetInfo.Add((key, name, tip));   // [r-yukleme] the first render's choice offers the same
                var b = new Button { Content = Lang.T(name), ToolTip = Lang.T(tip), FontSize = 12, Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
                b.Click += (_, _) => apply();
                wrap.Children.Add(b);
            }

            return wrap;
        }

        // ================================================================ the result tabs

        /// <summary>[r-cesit] The tabs of the reports this render asked for, built from its recording (an older render: none).</summary>
        private void ShowReports(AnalysisResult r)
        {
            foreach (var tab in _reportTabs) _tabs.Items.Remove(tab);
            _reportTabs.Clear();
            _trailCache = null;
            var asked = new HashSet<string>(r.Settings.Reports, StringComparer.Ordinal);
            int at = Math.Max(0, _tabs.Items.Count - 1);   // before the log
            void Add(string header, FrameworkElement content)
            {
                var tab = new TabItem { Header = Lang.T(header), Content = content };
                _tabs.Items.Insert(at++, tab);
                _reportTabs.Add(tab);
            }

            if (asked.Contains(nameof(RenderReportKind.Motion))) Add("Hareket", MotionTab(r));
            if (asked.Contains(nameof(RenderReportKind.Joints))) Add("Eklemler", JointsTab(r));
            if (asked.Contains(nameof(RenderReportKind.Contacts))) Add("Temas", ContactsTab(r));
            if (asked.Contains(nameof(RenderReportKind.Fatigue))) Add("Yorulma", FatigueTab(r));
            if (asked.Contains(nameof(RenderReportKind.Spectrum))) Add("Titreşim", SpectrumTab(r));
            if (asked.Contains(nameof(RenderReportKind.Energy))) Add("Enerji", EnergyTab(r));
            if (asked.Contains(nameof(RenderReportKind.Power))) Add("Güç ve pil", PowerTab(r));
            if (r.Aero is { Is3D: false } flow && flow.Ux.Length > 0) Add("Akış (2B)", Flow2DTab(flow));   // [d3-9] the 2D flow round a part
        }

        /// <summary>
        /// [d3-9] The 2D flow solved round a part: its picture by speed or by vorticity (the wake's eddies), its coefficients
        /// and Reynolds numbers, and Cd and Cl over the solve.
        /// </summary>
        private FrameworkElement Flow2DTab(CfdResult c)
        {
            var picture = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 6) };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);
            void Show(bool vortex) => picture.Source = FlowImage.Render(c, vortex);
            Show(false);
            var pick = new Theme.Segmented(new[] { ("speed", Lang.T("Hız")), ("vortex", Lang.T("Girdap")) }, "speed") { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
            pick.Changed += v => Show(v == "vortex");
            var rows = new List<string[]>
            {
                new[] { Lang.T("Ortalama Cd"), N(c.MeanCd, "0.###") },
                new[] { Lang.T("Ortalama Cl"), N(c.MeanCl, "0.###") },
                new[] { Lang.T("Strouhal sayısı"), N(c.Strouhal, "0.###") },
                new[] { Lang.T("Reynolds sayısı"), N(c.ReynoldsPhysical, "0") },
                new[] { Lang.T("Sürükleme kuvveti"), RobotTwin.CoreSim.Design.SiValue.Format(c.DragForce, "N") },
                new[] { Lang.T("Duvardaki y+"), N(c.WallYPlus, "0.#") },
                new[] { Lang.T("Oturdu mu"), Lang.T(c.Converged ? "Evet" : "Hayır") },
            };
            if (double.IsFinite(c.GridUncertainty)) rows.Add(new[] { Lang.T("Ağ belirsizliği (GCI)"), Lang.Percent(c.GridUncertainty * 100, "0.#") });
            var plot = NewPlot("Katsayılar");
            int n = Math.Min(c.Times.Count, Math.Min(c.Cd.Count, c.Cl.Count));
            if (n > 1)
            {
                plot.Series.Add(new PlotSeries { Name = "Cd", Unit = string.Empty, X = c.Times.Take(n).ToArray(), Y = c.Cd.Take(n).ToArray(), Color = LinePlot.Palette[0] });
                plot.Series.Add(new PlotSeries { Name = "Cl", Unit = string.Empty, X = c.Times.Take(n).ToArray(), Y = c.Cl.Take(n).ToArray(), Color = LinePlot.Palette[1] });
                plot.Refresh();
            }

            var top = new DockPanel();
            var left = new StackPanel { Width = 300, Margin = new Thickness(0, 0, 10, 0) };
            left.Children.Add(pick);
            left.Children.Add(Table(new[] { "Büyüklük", "Değer" }, new double[] { 170, 120 }, rows, null));
            DockPanel.SetDock(left, Dock.Left);
            top.Children.Add(left);
            top.Children.Add(picture);
            return Split(top, plot, Lang.T("Parçanın kesitinin çevresindeki 2B akış; resim hızı ya da girdabı gösterir (katı hücreler koyu)."));
        }

        private static string N(double v, string format = "0.###") =>
            double.IsPositiveInfinity(v) ? "∞" : double.IsFinite(v) ? (v == 0 || v.ToString(format, CultureInfo.InvariantCulture).Trim('-', '0', '.', ',') == string.Empty ? 0.0 : v).ToString(format, Lang.Culture) : "–";   // no "-0"

        /// <summary>
        /// A recording's name for what it measured, as the world names it: "O2:shaft" → "TT motor · shaft", "O8/BT1" →
        /// "4×AA pack · BT1", "O6" → its name. Anything else stays as it is.
        /// </summary>
        private string Friendly(string key)
        {
            int cut = key.IndexOfAny(new[] { ':', '/' });
            string id = cut > 0 ? key.Substring(0, cut) : key;
            if (_world.Find(id) is not { } o) return key;
            return cut > 0 ? o.Name + " · " + key.Substring(cut + 1) : o.Name;
        }

        /// <summary>An angle's range in degrees, or in turns when it went round more than once.</summary>
        private static string Range(double lo, double hi) =>
            !double.IsFinite(lo) || !double.IsFinite(hi) ? "–"
            : hi - lo > 360 ? string.Format(Lang.Culture, Lang.T("{0} tur"), N((hi - lo) / 360, "0.#"))
            : N(lo, "0.#") + " … " + N(hi, "0.#");

        /// <summary>A table: its header and one row a line, a row's click calling <paramref name="select"/> with its index.</summary>
        private static FrameworkElement Table(string[] heads, double[] widths, IList<string[]> rows, Action<int>? select)
        {
            Grid Row(string[] cells, bool head)
            {
                var g = new Grid();
                for (int c = 0; c < widths.Length; c++)
                {
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[c]) });
                    var t = new TextBlock { Text = c < cells.Length ? cells[c] : string.Empty, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0), ToolTip = c < cells.Length ? cells[c] : null };
                    if (head) t.FontWeight = FontWeights.SemiBold;
                    t.SetResourceReference(TextBlock.ForegroundProperty, head ? "B.TextSecondary" : "B.Text");
                    Grid.SetColumn(t, c);
                    g.Children.Add(t);
                }

                return g;
            }

            var panel = new DockPanel();
            var header = Row(heads.Select(h => Lang.T(h)).ToArray(), true);
            header.Margin = new Thickness(6, 0, 0, 4);
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            var list = new ListBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            for (int i = 0; i < rows.Count; i++) list.Items.Add(new ListBoxItem { Content = Row(rows[i], false), Tag = i });
            if (rows.Count == 0) list.Items.Add(new ListBoxItem { Content = Note("Bu render'da yok."), IsEnabled = false });
            if (select != null) list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedItem is ListBoxItem { Tag: int k }) select(k);
            };
            panel.Children.Add(list);
            if (rows.Count > 0 && select != null) list.SelectedIndex = 0;
            return panel;
        }

        /// <summary>A tab: the table above, the chart below, a caption under the table.</summary>
        private static FrameworkElement Split(FrameworkElement table, FrameworkElement plot, string? caption = null)
        {
            var grid = new Grid { Margin = new Thickness(6) };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 80 });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.3, GridUnitType.Star), MinHeight = 120 });
            grid.Children.Add(table);
            if (caption != null)
            {
                var note = Note(caption);
                Grid.SetRow(note, 1);
                grid.Children.Add(note);
            }

            Grid.SetRow(plot, 2);
            grid.Children.Add(plot);
            return grid;
        }

        private double[] Times(AnalysisResult r)
        {
            var t = r.Channels.TimeArray();
            double t0 = t.Length > 0 ? t[0] : 0;
            return t.Select(x => x - t0).ToArray();
        }

        private void Plot(LinePlot plot, AnalysisResult r, params (string Channel, string Name)[] channels)
        {
            plot.Series.Clear();
            var x = Times(r);
            int k = 0;
            foreach (var (name, label) in channels)
            {
                if (r.Channels.Find(name) is not { } c) continue;
                plot.Series.Add(new PlotSeries { Name = Lang.T(label), Unit = c.Unit, X = x.Take(c.Count).ToArray(), Y = c.ToArray(), Color = LinePlot.Palette[k++ % LinePlot.Palette.Length] });
            }

            plot.Refresh();
        }

        private LinePlot NewPlot(string title)
        {
            var plot = new LinePlot { Title = Lang.T(title) };
            plot.Seek += Seek;
            return plot;
        }

        private FrameworkElement MotionTab(AnalysisResult r)
        {
            var rows = RenderReports.Motion(r);
            var plot = NewPlot("Hız");
            var table = Table(new[] { "Gövde", "Yol (m)", "En yüksek hız (m/s)", "En yüksek ivme (m/s²)", "Yükseklik farkı (m)", "Yer değiştirme (m)" },
                new double[] { 190, 70, 130, 145, 130, 130 },
                rows.Select(m => new[] { m.Name, N(m.PathM), N(m.MaxSpeed), N(m.MaxAcceleration, "0.##"), N(m.RiseM), N(m.DisplacementM) }).ToList(),
                k => Plot(plot, r, ("body/" + rows[k].Id + "/v", rows[k].Name + " · " + Lang.T("hız")), ("body/" + rows[k].Id + "/a", rows[k].Name + " · " + Lang.T("ivme"))));
            return Split(table, plot, "İzler sahnede: alttaki iz düğmesi açıp kapar. Bir satır o gövdenin hızını ve ivmesini çizer.");
        }

        private FrameworkElement JointsTab(AnalysisResult r)
        {
            var rows = RenderReports.Joints(r);
            var plot = NewPlot("Eklem");
            var table = Table(new[] { "Eklem", "Açı aralığı (°)", "En yüksek hız (rad/s)", "Tepki kuvveti (N)", "Tepki momenti (N·m)", "Sürücü torku (N·m)", "Güç (W)", "İş (J)" },
                new double[] { 150, 110, 120, 110, 120, 120, 70, 70 },
                rows.Select(j => new[] { Friendly(j.Name), Range(j.MinAngleDeg, j.MaxAngleDeg), N(j.MaxSpeed, "0.##"), N(j.PeakForce, "0.##"), N(j.PeakTorque, "0.####"), N(j.PeakDrive, "0.####"), N(j.PeakPower, "0.##"), N(j.WorkJ) }).ToList(),
                k => Plot(plot, r, ("joint/" + rows[k].Id + "/angle", Friendly(rows[k].Name) + " · " + Lang.T("açı")), ("joint/" + rows[k].Id + "/power", Friendly(rows[k].Name) + " · " + Lang.T("güç"))));
            return Split(table, plot, "Tepe değerler; iş, sürücünün verdiği güç zamanla toplanarak. Bir satır o eklemin açısını ve gücünü çizer.");
        }

        private FrameworkElement ContactsTab(AnalysisResult r)
        {
            var rows = RenderReports.Contacts(r);
            var impacts = RenderReports.Impacts(r);
            var plot = NewPlot("Temas");
            Plot(plot, r, ("scene/peak_contact", "En büyük temas kuvveti"), ("scene/contacts", "Temas sayısı"));
            var table = Table(new[] { "Gövde", "En büyük temas kuvveti (N)", "Zamanı (s)", "İtme (N·s)" }, new double[] { 220, 170, 90, 100 },
                rows.Select(c => new[] { c.Name, N(c.PeakForce, "0.##"), N(c.PeakTime), N(c.ImpulseNs, "0.####") }).ToList(),
                k => Plot(plot, r, ("scene/peak_contact", "En büyük temas kuvveti")));
            string caption = impacts.Count == 0
                ? "Darbe olayı yok. Temaslar kayıt hızında okunur."
                : string.Format(Lang.Culture, Lang.T("{0} darbe: ilki {1} s'de, {2}. Temaslar kayıt hızında okunur."), impacts.Count, N(impacts[0].Time - (r.Channels.Count > 0 ? r.Channels.Time(0) : 0)), Friendly(impacts[0].Source));
            return Split(table, plot, caption);
        }

        private FrameworkElement FatigueTab(AnalysisResult r)
        {
            var rows = RenderReports.Fatigue(r);
            var plot = NewPlot("Parçaların en yüksek von Mises gerilmesi");
            plot.Series.Clear();
            int k = 0;
            foreach (var st in r.Stress.Where(x => x.Frames.Count > 1))
                plot.Series.Add(new PlotSeries { Name = st.Name, Unit = "MPa", X = st.Frames.Select(f => f.Time - (r.Channels.Count > 0 ? r.Channels.Time(0) : 0)).ToArray(), Y = st.Frames.Select(f => f.MaxVonMises / 1e6).ToArray(), Color = LinePlot.Palette[k++ % LinePlot.Palette.Length] });
            plot.Refresh();
            string Life(double s) => double.IsPositiveInfinity(s) ? "∞" : s > 3.15e7 ? N(s / 3.15e7, "0.#") + " " + Lang.T("yıl") : s > 3600 ? N(s / 3600, "0.#") + " " + Lang.T("saat") : N(s, "0.#") + " s";
            var table = Table(new[] { "Parça", "Malzeme", "Hasar (1 = kırılma)", "Tekrar", "Sürekli çalışmada ömür", "En büyük genlik (MPa)", "Çevrim" },
                new double[] { 170, 100, 120, 90, 150, 140, 70 },
                rows.Select(f => new[] { f.Part, f.Material, N(f.Damage, "0.###E+0"), N(f.Repetitions, "0.##E+0"), Life(f.LifeSeconds), N(f.PeakAmplitudePa / 1e6, "0.##"), N(f.Cycles, "0.#") }).ToList(), null);
            return Split(table, plot, rows.Count == 0
                ? "Gerilmesi çözülen parça yok: yorulma gerilmenin karelerinden hesaplanır."
                : "S-N eğrisi, rainflow sayımı ve Miner kuralı; kayıttaki yükler sürekli tekrarlanırsa. Kare hızından hızlı çevrimler görünmez.");
        }

        private FrameworkElement SpectrumTab(AnalysisResult r)
        {
            var peaks = RenderReports.Spectrum(r, 3, 0.5);
            var plot = new LinePlot { Title = Lang.T("Genlik spektrumu"), XLabel = "f (Hz)" };
            void Show(int k)
            {
                var p = peaks[k];
                var c = r.Channels.Find(p.Channel);
                plot.Series.Clear();
                if (c != null && r.Channels.Duration > 0)
                {
                    var sp = Spectral.AmplitudeSpectrum(c, (r.Channels.Count - 1) / r.Channels.Duration);
                    plot.Series.Add(new PlotSeries { Name = p.Body + " · " + p.Channel.Substring(p.Channel.LastIndexOf('/') + 1), Unit = c.Unit, X = sp.Frequency, Y = sp.Amplitude, Color = LinePlot.Palette[0] });
                }

                plot.Refresh();
            }

            var table = Table(new[] { "Gövde", "Frekans (Hz)", "Genlik (m/s²)", "Yakın doğal frekans" }, new double[] { 220, 100, 110, 240 },
                peaks.Select(p => new[] { p.Body, N(p.FrequencyHz, "0.##"), N(p.Amplitude, "0.###"), double.IsNaN(p.NearModeHz) ? "–" : p.NearModePart + " " + N(p.NearModeHz, "0.#") + " Hz" }).ToList(), Show);
            return Split(table, plot, "Her gövdenin ivmesinin en güçlü frekansları (Hann pencereli). Doğal frekanslar açıksa bir parçanınkine %10 yakın tepe rezonanstır.");
        }

        private FrameworkElement EnergyTab(AnalysisResult r)
        {
            var e = RenderReports.Energy(r);
            var plot = NewPlot("Enerji");
            Plot(plot, r, ("scene/ke", "Kinetik enerji"), ("scene/pe", "Potansiyel enerji"), ("scene/e", "Mekanik enerji"));
            var x = Times(r);
            if (e.BatteryOut.Length == x.Length && e.BatteryOutJ > 0) plot.Series.Add(new PlotSeries { Name = Lang.T("Pillerin verdiği (toplam)"), Unit = "J", X = x, Y = e.BatteryOut, Color = LinePlot.Palette[3 % LinePlot.Palette.Length], Dashed = true });
            if (e.JointWork.Length == x.Length && e.JointWorkJ > 0) plot.Series.Add(new PlotSeries { Name = Lang.T("Sürücülerin işi (toplam)"), Unit = "J", X = x, Y = e.JointWork, Color = LinePlot.Palette[4 % LinePlot.Palette.Length], Dashed = true });
            plot.Refresh();
            var rows = new List<string[]>
            {
                new[] { Lang.T("Sondaki kinetik enerji"), N(e.KineticEnd, "0.####") + " J" },
                new[] { Lang.T("Potansiyel enerjinin değişimi"), N(e.PotentialChange, "0.####") + " J" },
                new[] { Lang.T("Mekanik enerjinin değişimi"), N(e.MechanicalChange, "0.####") + " J" },
                new[] { Lang.T("Pillerin verdiği"), N(e.BatteryOutJ, "0.####") + " J" },
                new[] { Lang.T("Sürücülerin işi"), N(e.JointWorkJ, "0.####") + " J" },
                new[] { Lang.T("Parçalarda ısıya dönen"), N(e.DeviceHeatJ, "0.####") + " J" },
            };
            if (r.EnergySites.Count > 0 || r.EnergyAccounts.Count > 0)
            {
                // [cf-enerji-defteri] the ledger between the solvers: what each coupling moved, then what each account is
                // short of (a coupling not booked, or booked twice); each piece translated before it is joined
                static string Account(string a) => a switch
                {
                    "Electrical" => "Elektrik", "Mechanical" => "Mekanik", "Thermal" => "Isı", "Chemical" => "Kimyasal", "Vapour" => "Buhar",
                    "Fluid" => "Akışkan", "Elastic" => "Esneklik", _ => "Oda"
                };
                rows.Add(new[] { Lang.T("Çözücüler arası defter"), string.Empty });
                foreach (var (site, from, to, joules) in r.EnergySites.Where(x => x.Joules > 1e-6))
                    rows.Add(new[] { Lang.T(site) + ": " + Lang.T(Account(from)) + " → " + Lang.T(Account(to)), N(joules, "0.####") + " J" });
                foreach (var (account, _, _, _, unaccounted) in r.EnergyAccounts.Where(x => x.Account is "Electrical" or "Mechanical" or "Thermal" or "Chemical"))
                    rows.Add(new[] { Lang.T(Account(account)) + " · " + Lang.T("karşılıksız"), N(unaccounted, "0.####") + " J" });
            }

            FrameworkElement lower = plot;
            var diagram = new EnergyFlowDiagram(r.EnergySites.Select(x => (x.From, x.To, x.Joules)), a => a switch
            {
                "Electrical" => "Elektrik", "Mechanical" => "Mekanik", "Thermal" => "Isı", "Chemical" => "Kimyasal", "Vapour" => "Buhar",
                "Fluid" => "Akışkan", "Elastic" => "Esneklik", _ => "Oda"
            });
            if (diagram.HasFlows)
            {
                // [d6-7] the ledger drawn: which account the run's energy left and which it reached, a band per flow;
                // the energies over time a click away
                var host = new Border { Child = diagram };
                var pick = new Theme.Segmented(new[] { ("flow", Lang.T("Akış şeması")), ("time", Lang.T("Zamanla")) }, "flow") { HorizontalAlignment = HorizontalAlignment.Left, Width = 240, Margin = new Thickness(0, 0, 0, 6) };
                pick.Changed += v => host.Child = v == "flow" ? diagram : plot;
                var both = new DockPanel();
                DockPanel.SetDock(pick, Dock.Top);
                both.Children.Add(pick);
                both.Children.Add(host);
                lower = both;
            }

            return Split(Table(new[] { "Büyüklük", "Değer" }, new double[] { 260, 160 }, rows, null), lower,
                "Pillerin verdiği enerjinin sürücülerin işinden ve ısıdan büyük kalan kısmı devrenin öbür parçalarında ve sürtünmede harcanır.");
        }

        private FrameworkElement PowerTab(AnalysisResult r)
        {
            var rows = RenderReports.Power(r);
            var plot = NewPlot("Güç");
            void Show(int k)
            {
                var row = rows[k];
                Channel? v = r.Channels.Find("dev/" + row.Device + ":V"), i = r.Channels.Find("dev/" + row.Device + ":I");
                plot.Series.Clear();
                if (v != null && i != null)
                {
                    var x = Times(r);
                    int n = Math.Min(x.Length, Math.Min(v.Count, i.Count));
                    plot.Series.Add(new PlotSeries { Name = Friendly(row.Name) + " · " + Lang.T("güç"), Unit = "W", X = x.Take(n).ToArray(), Y = Enumerable.Range(0, n).Select(j => Math.Abs(v[j] * i[j])).ToArray(), Color = LinePlot.Palette[0] });
                    if (row.Battery && r.Channels.Find("dev/" + row.Device + ":SOC") is { } soc)
                        plot.Series.Add(new PlotSeries { Name = Friendly(row.Name) + " · " + Lang.T("şarj"), Unit = "%", X = x.Take(soc.Count).ToArray(), Y = soc.Select(q => q * 100).ToArray(), Color = LinePlot.Palette[2] });
                }

                plot.Refresh();
            }

            string Runtime(PowerRow p) => !p.Battery ? "–" : double.IsPositiveInfinity(p.RuntimeS) ? "∞" : p.RuntimeS > 3600 ? N(p.RuntimeS / 3600, "0.#") + " " + Lang.T("saat") : N(p.RuntimeS / 60, "0.#") + " " + Lang.T("dk");
            // [r-cesit-2] a battery's warming, and the circuit's efficiency over the run
            string Warm(PowerRow p) => !p.Battery || !double.IsFinite(p.TempStart) ? "–" : N(p.TempStart, "0.0") + " → " + N(p.TempEnd, "0.0") + " °C" + (p.TempPeak > p.TempEnd + 0.05 ? " (" + Lang.T("en çok") + " " + N(p.TempPeak, "0.0") + ")" : string.Empty);
            var table = Table(new[] { "Parça", "Ortalama (W)", "Tepe (W)", "Enerji (J)", "Şarj (başta → sonda)", "Bu tüketimle dayanır", "Sıcaklık (başta → sonda)" },
                new double[] { 200, 100, 90, 90, 160, 160, 190 },
                rows.Select(p => new[] { Friendly(p.Name), N(p.MeanW, "0.###"), N(p.PeakW, "0.###"), N(p.EnergyJ, "0.###"), p.Battery ? Lang.Percent(p.SocStart * 100, "0.0") + " → " + Lang.Percent(p.SocEnd * 100, "0.0") : "–", Runtime(p), Warm(p) }).ToList(), Show);
            var energy = RenderReports.Energy(r);
            string note = "Güç gerilim × akımdan; pilin süresi koşudaki ortalama tüketimle, şarjın düşüşünden.";
            if (double.IsFinite(energy.Efficiency))
                note = Lang.T("Devrenin verimi") + ": " + Lang.Percent(energy.Efficiency * 100, "0.#") + " (" + Lang.T("sürücülerin işi") + " " + N(energy.JointWorkJ, "0.###") + " J / " + Lang.T("pillerin verdiği") + " " + N(energy.BatteryOutJ, "0.###") + " J; " + Lang.T("kalanı parçalarda, kablolarda ve pillerin kendisinde ısı") + "). " + Lang.T(note);
            return Split(table, plot, note);
        }

        // ================================================================ the trails in the replay

        private AnalysisResult? _fatigueFor;
        private readonly Dictionary<StressResult, (float[] Damage, float[] Shade)> _fatigueFields = new Dictionary<StressResult, (float[], float[])>();
        private (string Part, double Damage) _fatigueWorst;
        private double _fatigueLogHigh;

        /// <summary>Decades of damage the colour spans below the worst node's (a part a million times safer is blue).</summary>
        private const double FatigueDecades = 6;

        /// <summary>
        /// [r-cesit-2] A solved part's fatigue damage at every node and its shade on the render's log scale (the worst node of
        /// the render red, six decades below it blue), worked out once a render; null for a part with too few frames.
        /// </summary>
        private (float[] Damage, float[] Shade)? FatigueField(StressResult st)
        {
            if (_result == null) return null;
            if (!ReferenceEquals(_fatigueFor, _result))
            {
                _fatigueFor = _result;
                _fatigueFields.Clear();
                _fatigueWorst = (string.Empty, 0);
                var raw = new List<(StressResult St, float[] Damage)>();
                foreach (var part in _result.Stress)
                {
                    var d = RenderReports.FatigueDamage(part);
                    if (d.Length == 0) continue;
                    raw.Add((part, d));
                    double peak = d.Max();
                    if (peak > _fatigueWorst.Damage) _fatigueWorst = (part.Name, peak);
                }

                _fatigueLogHigh = _fatigueWorst.Damage > 0 ? Math.Log10(_fatigueWorst.Damage) : 0;
                double low = _fatigueLogHigh - FatigueDecades;
                foreach (var (part, d) in raw)
                    _fatigueFields[part] = (d, d.Select(v => v > 0 ? (float)Math.Clamp((Math.Log10(v) - low) / FatigueDecades, 0, 1) : 0f).ToArray());
            }

            return _fatigueFields.TryGetValue(st, out var field) ? field : null;
        }

        /// <summary>[r-cesit-2] What the fatigue colours mean, the most damaged part and the scale.</summary>
        private void FatigueLegend(System.Text.StringBuilder legend)
        {
            legend.AppendLine("Renk: yorulma hasarı (Miner kuralı, log ölçek; 1 = kırılma), kayıttaki yükler tekrarlandıkça");
            if (_fatigueWorst.Damage > 0)
                legend.AppendLine($"En hasarlı: {_fatigueWorst.Part}, hasar {_fatigueWorst.Damage.ToString("0.##E+0", CultureInfo.InvariantCulture)} ({N(1 / _fatigueWorst.Damage, "0.##E+0")} tekrarda kırılır)");
            else legend.AppendLine("Hasar yok: yükler yorulma sınırının altında");
            _colorBar.Show("Yorulma hasarı", _fatigueLogHigh - FatigueDecades, _fatigueLogHigh, LinePlot.Heat,
                v => Math.Pow(10, v).ToString("0.#E+0", CultureInfo.InvariantCulture));
        }

        /// <summary>[r-cesit] The moving bodies' paths up to now, thin tubes coloured by speed: one a way gone (at most six).</summary>
        private void TrailsOverlay(Model3DGroup g, int i, System.Text.StringBuilder legend)
        {
            if (_result == null || _trails.IsChecked != true || !ReportShown(RenderReportKind.Motion)) return;
            if (_trailCache == null)
            {
                _trailCache = new List<(string, Vec3[], float[])>();
                _trailSpeedMax = 1e-6;
                // bodies that went the same way (the parts of one rigid assembly) draw one trail between them
                var seen = new HashSet<(long, long)>();
                foreach (var m in RenderReports.Motion(_result))
                {
                    if (_trailCache.Count >= 6 || !seen.Add((Convert.ToInt64(Math.Round(m.PathM * 40)), Convert.ToInt64(Math.Round(m.DisplacementM * 40))))) continue;
                    var pts = RenderReports.Trail(_result, m.Id);
                    var v = RenderReports.Series(_result, m.Id, "v");   // a flexible body's middle
                    var speeds = new float[pts.Length];
                    for (int k = 0; k < pts.Length; k++) speeds[k] = v != null && k < v.Length && double.IsFinite(v[k]) ? (float)v[k] : 0f;
                    _trailSpeedMax = Math.Max(_trailSpeedMax, speeds.DefaultIfEmpty(0f).Max());
                    _trailCache.Add((m.Id, pts, speeds));
                }
            }

            if (_trailCache.Count == 0) return;
            double radius = Math.Max(0.0004, Math.Min(0.0025, AssemblySize(_result.Channels, i) * 0.0025));
            var mesh = new MeshGeometry3D();
            foreach (var (_, pts, speeds) in _trailCache)
            {
                int n = Math.Min(i + 1, pts.Length);
                if (n < 2) continue;
                int step = Math.Max(1, n / 600);   // a long path thinned to about six hundred points
                var pl = new List<float>();
                for (int k = 0; k < n; k += step) pl.AddRange(new[] { (float)pts[k].X, (float)pts[k].Y, (float)pts[k].Z, speeds[k] });
                pl.AddRange(new[] { (float)pts[n - 1].X, (float)pts[n - 1].Y, (float)pts[n - 1].Z, speeds[n - 1] });
                StreamTube(mesh, pl.ToArray(), radius, _trailSpeedMax);
            }

            if (mesh.Positions.Count == 0) return;
            var material = new MaterialGroup();
            material.Children.Add(new DiffuseMaterial(HeatBrush));
            material.Children.Add(new EmissiveMaterial(HeatBrush) { Color = Color.FromRgb(150, 150, 150) });
            g.Children.Add(new GeometryModel3D(mesh, material) { BackMaterial = material });
            legend.AppendLine(string.Format(Lang.Culture, Lang.T("İzler: hızına göre renkli (en yüksek {0} m/s)"), N(_trailSpeedMax, "0.##")));
        }
    }
}
