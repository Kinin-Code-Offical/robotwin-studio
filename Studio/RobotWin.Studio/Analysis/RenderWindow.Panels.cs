using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RobotTwin.CoreSim;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [render-panel] [analiz-calisma-alani] The render window as one analysis workspace on the shared panel system: the
    /// analysis tree (model, boundary conditions, loads, solver, results), the settings and the results' tabs are panels
    /// that dock left, right or at the bottom, minimize, tear off into windows of their own and keep their layout
    /// (Shell/DockManager.cs); the view and its timeline stay in the middle with their sections, probes and colour scale.
    /// </summary>
    public partial class RenderWindow
    {
        private DockManager? _dock;
        private readonly StackPanel _tree = new StackPanel { Margin = new Thickness(10, 8, 10, 10) };

        /// <summary>[workspaces] The window's panels.</summary>
        public DockManager? Panels => _dock;

        /// <summary>The window's frame: the panels' grid round the middle, the bottom strip under it.</summary>
        private Grid BuildWorkspace(FrameworkElement settings, FrameworkElement center)
        {
            var root = new Grid { Background = Res("B.Surface") };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var lineRow = new RowDefinition { Height = new GridLength(0) };
            var bottomRow = new RowDefinition { Height = new GridLength(250) };   // the results' height at the start (the panels read it)
            root.RowDefinitions.Add(lineRow);
            root.RowDefinitions.Add(bottomRow);
            var main = new Grid();
            foreach (var w in new[] { 300.0, 0, -1, 1, 320 })
                main.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            Grid.SetColumn(center, 2);
            main.Children.Add(center);
            root.Children.Add(main);
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 6, 0, 4) };
            var host = new Grid();
            var bottom = new DockPanel { Visibility = Visibility.Collapsed };
            DockPanel.SetDock(strip, Dock.Top);
            bottom.Children.Add(strip);
            bottom.Children.Add(host);
            Grid.SetRow(bottom, 2);
            root.Children.Add(bottom);
            var line = new Border { IsHitTestVisible = false };
            line.SetResourceReference(Border.BackgroundProperty, "B.Border");
            Grid.SetRow(line, 1);
            root.Children.Add(line);
            // the results' height by its top edge, as the pages' bottom panes have it (the render's had only the line: it could not be resized)
            var split = new GridSplitter
            {
                Height = 5, Margin = new Thickness(0, -2, 0, -2), HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent,
                ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext, Cursor = Cursors.SizeNS
            };
            Panel.SetZIndex(split, 5);
            Grid.SetRow(split, 1);
            root.Children.Add(split);

            var resultsChip = new RadioButton { Content = Lang.T("Sonuçlar"), GroupName = "render-dock", IsChecked = true };
            resultsChip.SetResourceReference(StyleProperty, "Chip");
            strip.Children.Add(resultsChip);
            _dock = new DockManager("render", this, root, main, 0, 4, strip, host, bottom, bottomRow, lineRow, split, line);
            var tree = new ScrollViewer { Content = _tree, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _dock.Add(new DockItem("tree", "Analiz ağacı", tree, DockPlace.Left));
            _dock.Add(new DockItem("settings", "Ayarlar", settings, DockPlace.Right));
            _dock.Add(new DockItem("results", "Sonuçlar", _tabs, DockPlace.Bottom) { CanBottom = true, Chip = resultsChip });
            _dock.Start();
            _dock.BottomHidden = false;   // the results' tabs open, as the window had them
            BuildAnalysisTree();
            return root;
        }

        /// <summary>
        /// [analiz-calisma-alani] The analysis as a tree: what is solved (the model's parts and materials), what holds it
        /// (the fixed parts, the joints), what loads it (gravity, wind, motors, fields), how it is solved (time, accuracy,
        /// the analyses on) and what came out (once rendered). A part's row picks it in the view.
        /// </summary>
        internal void BuildAnalysisTree()
        {
            _tree.Children.Clear();
            var w = _world;
            void Head(string text)
            {
                var t = new TextBlock { Text = Lang.T(text), Margin = new Thickness(0, _tree.Children.Count == 0 ? 0 : 10, 0, 4) };
                t.SetResourceReference(StyleProperty, "Text.Overline");
                _tree.Children.Add(t);
            }

            void Row(string label, string? value, Action? pick = null)
            {
                DockPanel row = pick != null ? new Shell.ActivatableDock { Activate = pick } : new DockPanel();
                row.Margin = new Thickness(6, 1, 0, 1);
                row.Background = Brushes.Transparent;
                if (value != null)
                {
                    var v = new TextBlock { Text = value, Margin = new Thickness(8, 0, 0, 0) };
                    v.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
                    DockPanel.SetDock(v, Dock.Right);
                    row.Children.Add(v);
                }

                var l = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis };
                l.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                row.Children.Add(l);
                if (pick != null)
                {
                    row.Cursor = Cursors.Hand;
                    row.MouseEnter += (_, _) => row.SetResourceReference(Panel.BackgroundProperty, "B.Hover");
                    row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
                }

                _tree.Children.Add(row);
            }

            Head("Model");
            foreach (var o in w.Objects.Where(o => o.Kind is WorldObjectKind.Body or WorldObjectKind.Model or WorldObjectKind.Component && !WorldPhysics.IsLiquid(o)).Take(60))
            {
                string id = o.Id;
                Row(Lang.Name(o.Name), Lang.T(RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material).Name), () =>
                {
                    _scene.Select(id);
                    _scene.FrameCurrent();
                });
            }

            Head("Sınır koşulları");
            var fixedParts = w.Objects.Where(o => o.IsStatic).ToList();
            Row(Lang.T("Sabit parça"), fixedParts.Count.ToString(CultureInfo.CurrentCulture));
            foreach (var g in w.Joints.GroupBy(j => j.Kind))
            {
                string kind = g.Key switch
                {
                    WorldJointKind.Hinge => "Menteşe",
                    WorldJointKind.Slider => "Kızak",
                    WorldJointKind.Character => "Karakter eklemi",
                    WorldJointKind.Configurable => "Yapılandırılabilir eklem",
                    _ => "Sabit bağlantı"
                };
                Row(Lang.T(kind), g.Count().ToString(CultureInfo.CurrentCulture));
            }
            if (w.Environment.Gravity > 0) Row(Lang.T("Zemin"), Lang.T("çarpışır"));

            Head("Yükler");
            Row(Lang.T("Yerçekimi"), w.Environment.Gravity.ToString("0.##", CultureInfo.CurrentCulture) + " m/s²");
            if (w.Sdk.Wind.Speed > 0 || Math.Abs(w.Sdk.Wind.Vertical) > 0) Row(Lang.T("Rüzgâr"), w.Sdk.Wind.Speed.ToString("0.##", CultureInfo.CurrentCulture) + " m/s");
            // [yuk-kayit] the timeline's clips and when they act; a click draws the clip's curve
            foreach (var l in w.Loads?.Where(l => !l.Off).Take(40) ?? Enumerable.Empty<TimedLoad>())
            {
                string T(double t) => t.ToString("0.###", CultureInfo.CurrentCulture);
                string when = l.When != null ? Lang.T("olayla") : l.AtOnce ? T(l.Start) + " s" : T(l.Start) + "–" + T(LastOf(l)) + " s", channel = "load/" + l.Id + "/value";
                Row(Lang.T(RobotTwin.CoreSim.Analysis.Recording.WorldProbe.LoadName(w, l)), when, () => ShowChannel(channel));
            }

            int drives = w.Objects.Count(o => o.Kind == WorldObjectKind.Component && (o.PartId ?? string.Empty).ToLowerInvariant() is var p && (p.Contains("servo") || p.Contains("motor") || p.Contains("stepper")));
            if (drives > 0) Row(Lang.T("Motor ve servo"), drives.ToString(CultureInfo.CurrentCulture));
            if (w.Sdk.Fields.Count > 0) Row(Lang.T("Kuvvet alanı"), w.Sdk.Fields.Count.ToString(CultureInfo.CurrentCulture));
            // [render-yeni-fizik] the magnets and coils, and the cables that carry current
            int magnets = w.Objects.Count(o => o.Parameters.ContainsKey(WorldPhysics.MagnetKey));
            if (magnets > 0) Row(Lang.T("Mıknatıs ve bobin"), magnets.ToString(CultureInfo.CurrentCulture));
            if (w.Cables.Count > 0) Row(Lang.T("Kablo"), w.Cables.Count.ToString(CultureInfo.CurrentCulture));

            Head("Çözüm ayarları");
            Row(Lang.T("Süre"), _duration.Text + " s");
            Row(Lang.T("Doğruluk"), (_accuracy.SelectedItem as ComboBoxItem)?.Content as string);
            foreach (var (box, name) in new[] { (_stressOn, "Gerilme"), (_aero, "Hava akışı"), (_thermal, "Isınma") })
                Row(Lang.T(name), Lang.T(box.IsChecked == true ? "açık" : "kapalı"));

            if (_result is not { } r) return;
            Head("Sonuçlar");
            Row(Lang.T("Simüle edilen"), r.SimulatedSeconds.ToString("0.###", CultureInfo.CurrentCulture) + " s");
            Row(Lang.T("Hesap süresi"), r.WallSeconds.ToString("0.#", CultureInfo.CurrentCulture) + " s");
            Row(Lang.T("Gerilmesi çözülen parça"), r.Stress.Count.ToString(CultureInfo.CurrentCulture));
            Row(Lang.T("Isıl sonuç"), r.Thermal.Count.ToString(CultureInfo.CurrentCulture));
            Row(Lang.T("Olay"), r.Events.Count.ToString(CultureInfo.CurrentCulture), () => ShowTab("Olaylar"));
            // [render-yeni-fizik] the field, the hottest wire and the moments wires, fuses and breakers gave way
            if (r.Field is { Frames.Count: > 0 } field)
                Row(Lang.T("Manyetik alan"), SiValue.Shown(field.Frames.Max(f => f.Peak), "T"), () =>
                {
                    _magneticOn.IsChecked = true;
                    Seek(_t);
                });
            double hottest = r.Channels.Channels.Where(c => c.Name.StartsWith("dev/", StringComparison.Ordinal) && c.Name.EndsWith(":T", StringComparison.Ordinal) && c.Unit == "°C")
                .SelectMany(c => c).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Max();
            if (r.Channels.Channels.Any(c => c.Name.StartsWith("dev/cable:", StringComparison.Ordinal) && c.Name.EndsWith(":T", StringComparison.Ordinal)) && double.IsFinite(hottest))
                Row(Lang.T("En sıcak tel"), hottest.ToString("0", CultureInfo.CurrentCulture) + " °C");
            foreach (var (code, name) in new[]
                     {
                         (EventCodes.WireMelted, "Eriyen tel"), (EventCodes.ArcStruck, "Ark"), (EventCodes.FuseBlown, "Atan sigorta"),
                         (EventCodes.BreakerTripped, "Atan otomatik sigorta"), (EventCodes.ResidualTripped, "Kaçak akım açması"), (EventCodes.LampFilamentBroken, "Kopan flaman"),
                     })
            {
                var hits = r.Events.Where(e => e.Code == code).ToList();
                if (hits.Count == 0) continue;
                double first = hits.Min(e => e.Time);
                Row(Lang.T(name), hits.Count.ToString(CultureInfo.CurrentCulture) + " · " + first.ToString("0.###", CultureInfo.CurrentCulture) + " s", () =>
                {
                    Seek(Math.Max(0, first - r.Channels.Time(0)));
                    ShowTab("Olaylar");
                });
            }
            if (r.Cancelled || r.HaltReason.Length > 0) Row(Lang.T("Durdu"), Lang.T(r.HaltReason.Length > 0 ? r.HaltReason : "iptal"));
        }
    }
}
