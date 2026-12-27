using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Instruments;
using RobotWin.Studio.Editor;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    public partial class SchematicPage
    {
        // ================================================================ inspector

        private void BuildInspector()
        {
            if (FieldFocus.Waits(Inspector, BuildInspector)) return;   // [ui-tik-kaybi]
            Inspector.Children.Clear();
            _liveRefresh.Clear();   // [live] the rows belong to the inspector they were built in
            var selection = Canvas.Selection;
            if (selection.Count == 1 && selection.First() is SchematicPart part)
            {
                BuildPartInspector(part);
            }
            else if (selection.Count == 1 && selection.First() is SchematicShape { Kind: SheetShapeKind.RuleArea } area)
            {
                // [rule-area] the class its nets take
                Section("Kural alanı");
                var box = new TextBox { Text = area.NetClass };
                Commit(box, value =>
                {
                    if (string.IsNullOrWhiteSpace(value) || value == area.NetClass) return;
                    W.BeginChange();
                    area.NetClass = value.Trim();
                    W.CommitChange($"Kural alanı: {value.Trim()}");
                    Canvas.InvalidateVisual();
                });
                Inspector.Children.Add(box);
                Inspector.Children.Add(Tip("İçindeki teller, pinler ve etiketlerin hatları PCB'de bu net sınıfını alır; alandaki bir net sınıfı yönergesi ondan önce gelir."));
            }
            else if (selection.Count == 1 && selection.First() is NetLabel { IsDirective: true } directive)
            {
                // [directive] KiCad's netclass flag: the class its net takes on the board
                Section("Net sınıfı yönergesi");
                var box = new TextBox { Text = directive.NetClass };
                Commit(box, value =>
                {
                    if (string.IsNullOrWhiteSpace(value) || value == directive.NetClass) return;
                    W.BeginChange();
                    directive.NetClass = value.Trim();
                    W.CommitChange($"Net sınıfı yönergesi: {value.Trim()}");
                });
                Inspector.Children.Add(box);
                Inspector.Children.Add(Tip("Değdiği hat PCB'de bu net sınıfını alır (Power, Default ya da yeni bir ad: yoksa Default'un kopyası olarak açılır). Hattın adını değiştirmez."));
            }
            else if (selection.Count == 1 && selection.First() is NetLabel label)
            {
                Section("Hat etiketi");
                var box = new TextBox { Text = label.Name };
                Commit(box, value =>
                {
                    if (string.IsNullOrWhiteSpace(value) || value == label.Name) return;
                    W.BeginChange();
                    label.Name = value.Trim();
                    W.CommitChange("Etiket yeniden adlandırıldı");
                });
                Inspector.Children.Add(box);
                Inspector.Children.Add(Tip("Aynı adı taşıyan tüm etiketler kablo çekmeden birbirine bağlanır. 'GND' adı toprağı belirtir."));
            }
            else if (selection.Count > 1)
            {
                Section("Seçim");
                Inspector.Children.Add(new TextBlock { Text = $"{selection.Count} öğe seçili", Style = (Style)FindResource("Text.Subtitle") });
                BuildMultiSelectionInspector(selection);
            }
            else
            {
                BuildDocumentInspector();
            }
        }

        private void Section(string text) =>
            Inspector.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Text.Overline"), Margin = new Thickness(0, Inspector.Children.Count == 0 ? 0 : 18, 0, 8) });

        private void Commit(TextBox box, Action<string> apply)
        {
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    apply(box.Text);
                    e.Handled = true;
                }
            };
            box.LostKeyboardFocus += (_, _) => apply(box.Text);
        }

        private void BuildPartInspector(SchematicPart part)
        {
            var def = W.Library.Find(part.PartId);
            if (def == null) return;
            var preset = part.PresetId != null ? W.Library.FindPreset(part.PresetId) : null;
            var parameters = W.Schematic.ResolveParameters(W.Library, part);

            var header = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            var preview = new Border { BorderBrush = (Brush)FindResource("B.Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Height = 52, Margin = new Thickness(0, 0, 12, 0) };
            preview.Child = new SymbolPreview { PresetId = preset?.Id ?? def.Id, Margin = new Thickness(6) };
            header.Children.Add(preview);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(titles, 1);
            titles.Children.Add(new TextBlock { Text = preset?.Name ?? def.Name, Style = (Style)FindResource("Text.Subtitle"), TextWrapping = TextWrapping.Wrap });
            titles.Children.Add(new TextBlock { Text = def.Category, Style = (Style)FindResource("Text.Caption") });
            header.Children.Add(titles);
            Inspector.Children.Add(header);
            if (preset != null) Inspector.Children.Add(Hint(preset.Description));
            // [limits] What the model leaves out, folded away until asked for.
            var limits = RobotTwin.CoreSim.Design.ModelLimits.Of(def.Id);
            if (limits.Count > 0)
            {
                var notes = new StackPanel();
                foreach (string note in limits)
                    notes.Children.Add(RobotWin.Studio.Pages.LibraryPage.Bullet(note, 2));
                Inspector.Children.Add(new Expander { Header = $"Modelin sınırları ({limits.Count})", Content = notes, Margin = new Thickness(0, 6, 0, 0) });
            }

            LiveSection(part, def);   // [live] while it runs, its values first (Pages/SchematicPage.Live.cs)
            Section("Tanımlayıcı");
            var refBox = new TextBox { Text = part.RefDes };
            Commit(refBox, value =>
            {
                value = value.Trim();
                if (value.Length == 0 || value == part.RefDes) return;
                if (W.Schematic.FindPart(value) != null)
                {
                    ShowToast($"'{value}' zaten kullanılıyor.");
                    refBox.Text = part.RefDes;
                    return;
                }

                W.BeginChange();
                var change = new RefDesChange(part, part.RefDes, value);
                part.RefDes = value;
                Annotator.ApplyToLinkedData(W.Schematic, new[] { change });   // [integrity] the vehicle's motors and sensors; the code follows on commit
                W.CommitChange("Yeniden adlandırıldı");
            });
            Inspector.Children.Add(refBox);

            var editable = def.Parameters.Where(p => p.Key != "pinmap" && p.Key != "pinout" && p.Key != "footprint" && p.Key != "model" && p.IsShown(def, parameters)).ToList();
            if (editable.Count > 0) Section("Parametreler");
            bool locked = W.Simulation.IsActive;
            foreach (var p in editable)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
                var label = new TextBlock { Text = p.Label + (string.IsNullOrEmpty(p.Unit) ? string.Empty : $" ({p.Unit})"), Style = (Style)FindResource("Text.Body"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
                row.Children.Add(label);
                string current = parameters.TryGetValue(p.Key, out var v) ? v : p.DefaultValue;
                FrameworkElement editor;
                if (p.IsYesNo)
                {
                    // [ui-anahtar] a yes/no setting is a switch, not a list reading "false" and "true"
                    var sw = new CheckBox { IsChecked = current.Trim().Equals("true", StringComparison.OrdinalIgnoreCase), IsEnabled = !locked, Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center };
                    sw.Click += (_, _) => SetParameter(part, p.Key, sw.IsChecked == true ? "true" : "false");
                    editor = sw;
                }
                else if (p.Choices != null && Theme.Segmented.Suits(p.Choices.Select(Lang.ChoiceText).ToList(), ((Inspector.ActualWidth > 0 ? Inspector.ActualWidth : 264) - 8) / 2))
                {
                    // [ui-segment] two or three short choices side by side
                    var seg = new Theme.Segmented(p.Choices.Select(c => (c, Lang.ChoiceText(c))), p.Choices.FirstOrDefault(c => string.Equals(c, current, StringComparison.OrdinalIgnoreCase)) ?? current) { IsEnabled = !locked };
                    seg.Changed += c => SetParameter(part, p.Key, c);
                    editor = seg;
                }
                else if (p.Choices != null)
                {
                    var combo = new ComboBox { IsEnabled = !locked };
                    foreach (var choice in p.Choices)
                        combo.Items.Add(new ComboBoxItem { Content = Lang.ChoiceText(choice), Tag = choice, IsSelected = string.Equals(choice, current, StringComparison.OrdinalIgnoreCase) });   // [lang] "true" reads Evet
                    combo.SelectionChanged += (_, _) => SetParameter(part, p.Key, (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty);
                    editor = combo;
                }
                else if (IsQuantity(p))
                {
                    // [k10-k14] a quantity: read as one ("4k7", "100n", "12 V"), echoed ("= 4.7 kΩ"), refused with the reason
                    var box = new TextBox { Text = NumberText.Shown(current), IsEnabled = !locked };
                    var check = QuantityCheck(box, p);
                    Commit(box, value =>
                    {
                        value = NumberText.Stored(value);
                        if (value == current) return;
                        var r = check.Take();
                        if (!r.Ok)
                        {
                            check.SetQuietly(NumberText.Shown(current));
                            return;
                        }

                        SetParameter(part, p.Key, NumberText.Quantity(value, r.Value));
                    });
                    editor = box;
                }
                else
                {
                    var box = new TextBox { Text = current, IsEnabled = !locked };
                    Commit(box, value => SetParameter(part, p.Key, value.Trim()));
                    editor = box;
                }

                Grid.SetColumn(editor, 1);
                row.Children.Add(editor);
                Inspector.Children.Add(row);
            }

            if (locked && editable.Count > 0) Inspector.Children.Add(Hint("Simülasyon çalışıyor: kilitli"));
            BuildSpiceSection(part, locked);   // [spice] Pages/SchematicPage.Spice.cs
            BuildVariantSection(part, def, parameters, locked);
            BuildToleranceSection(part, def);

            Section("Konum");
            Inspector.Children.Add(new TextBlock
            {
                Text = $"x {part.Position.X:0}  y {part.Position.Y:0}   ·   {part.Rotation}°{(part.Mirror ? "  aynalı" : string.Empty)}",
                Style = (Style)FindResource("Text.Mono")
            });

            string fp = def.ResolveFootprint(parameters);
            if (!string.IsNullOrEmpty(fp))
            {
                Section("PCB kılıfı");
                Inspector.Children.Add(new TextBlock { Text = fp, Style = (Style)FindResource("Text.Mono") });

                // [cok-kart] the board it sits on: one of the project's, or a new one by typing its name
                Section("Kart");
                // [lang] the main board not named by the user is shown in the language in use ("Ana kart" stood in English)
                string main = RobotTwin.CoreSim.Design.MultiBoard.MainName(W.Schematic);
                string mainShown = string.IsNullOrWhiteSpace(W.Schematic.MainBoardName) ? Shell.Lang.T(main) : main;
                string Shown(string n) => n == main ? mainShown : n;
                var boards = RobotTwin.CoreSim.Design.MultiBoard.Names(W.Schematic).Select(Shown).ToList();
                var boardBox = new ComboBox { IsEditable = true, ItemsSource = boards, Text = Shown(RobotTwin.CoreSim.Design.MultiBoard.BoardOf(W.Schematic, part)), IsEnabled = !locked };
                Shell.Lang.SetKeep(boardBox, true);   // board names are the project's
                void SetBoard()
                {
                    string name = (boardBox.Text ?? string.Empty).Trim();
                    string? value = name.Length == 0 || name == mainShown || RobotTwin.CoreSim.Design.MultiBoard.IsMain(W.Schematic, name) ? null : name;
                    if (string.Equals(value, part.BoardName, StringComparison.Ordinal)) return;
                    W.Edit(value == null ? "Ana karta taşındı" : $"Karta taşındı: {Shell.Lang.Name(value)}", () => part.BoardName = value);
                }

                boardBox.LostFocus += (_, _) => SetBoard();
                boardBox.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(new Action(SetBoard));
                Inspector.Children.Add(boardBox);
            }

            if (W.Simulation.IsActive && def.Pins.Count == 2)
            {
                var probe = new Button { Content = "Akımını osiloskopta izle", Margin = new Thickness(0, 16, 0, 0) };
                probe.Click += (_, _) => W.Simulation.AddCurrentProbe(part.RefDes);
                Inspector.Children.Add(probe);
            }

            if (W.Simulation.IsActive && W.Simulation.MainDevice(part.RefDes) is BenchSupply psu)
            {
                Section("Ön panel (canlı)");
                void Knob(string label, Func<double> get, Action<double> set, string unit)
                {
                    var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
                    row.Children.Add(new TextBlock { Text = $"{label} ({unit})", Style = (Style)FindResource("Text.Body"), VerticalAlignment = VerticalAlignment.Center });
                    var box = new TextBox { Text = get().ToString("0.###", CultureInfo.CurrentCulture) };
                    var check = NumberCheck.Attach(box, unit, 0);   // [k10-k14] refused with the reason, not ignored
                    Commit(box, v =>
                    {
                        if (v.Trim() == get().ToString("0.###", CultureInfo.CurrentCulture)) return;
                        var r = check.Take();
                        if (r.Ok)
                        {
                            set(r.Value);
                            W.Simulation.Simulator?.NotifyDiscontinuity();
                        }

                        check.SetQuietly(get().ToString("0.###", CultureInfo.CurrentCulture));
                    });
                    Grid.SetColumn(box, 1);
                    row.Children.Add(box);
                    Inspector.Children.Add(row);
                }

                Knob("Gerilim", () => psu.Voltage, v => psu.Voltage = v, "V");
                Knob("Akım sınırı", () => psu.CurrentLimit, v => psu.CurrentLimit = v, "A");
                Knob("OVP", () => psu.OvpLevel, v => psu.OvpLevel = v, "V");
                var output = new CheckBox { Style = (Style)FindResource("Switch"), Content = psu.OvpTripped ? "Çıkış (OVP attı — açınca sıfırlanır)" : "Çıkış açık", IsChecked = psu.OutputEnabled && !psu.OvpTripped };
                output.Click += (_, _) =>
                {
                    psu.OutputEnabled = false;
                    if (output.IsChecked == true) psu.OutputEnabled = true;
                    W.Simulation.Simulator?.NotifyDiscontinuity();
                };
                Inspector.Children.Add(output);
                Inspector.Children.Add(Tip("Ön paneldeki ayarlar çalışan simülasyona hemen uygulanır (kaydedilmez). CC: yük, akım sınırından fazlasını istiyor."));
            }

            if (def.Symbol == SymbolKind.Multimeter)
            {
                var open = new Button { Content = "Multimetre panelinde aç", Margin = new Thickness(0, 10, 0, 0) };
                open.Click += (_, _) =>
                {
                    W.Simulation.MeterPart = part.RefDes;
                    ShowDock(1);
                    BuildMeterPanel();
                };
                Inspector.Children.Add(open);
            }

            if (W.Simulation.IsActive && W.Simulation.IsPartFailed(part.RefDes) && W.Simulation.Compiled is { } compiled)
            {
                Section("Hasar");
                foreach (var device in compiled.DevicesOf(part.RefDes).Where(d => d.IsFailed))
                {
                    Inspector.Children.Add(new TextBlock
                    {
                        Text = CircuitDiagnostics.ExplainFailure(compiled, device, W.Simulation.Stress),
                        Style = (Style)FindResource("Text.Body"),
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (Brush)FindResource("B.TextSecondary")
                    });
                }

                var repair = new Button { Content = "Onar", Margin = new Thickness(0, 10, 0, 0) };
                repair.Click += (_, _) =>
                {
                    W.Simulation.RepairPart(part.RefDes);
                    BuildInspector();
                };
                Inspector.Children.Add(repair);
            }
        }

        /// <summary>"Gerçek değer": what this particular part measures in the realistic/Monte Carlo board.</summary>
        /// <summary>
        /// [variants] While an alternative is active, what it does with this part: left off, or another value. Shown only
        /// then; the parameters above are the design as drawn, shared by every alternative.
        /// </summary>
        private bool _fillingVariants;

        /// <summary>[variants] The alternative chooser beside Simulate: there once the design has alternatives.</summary>
        private void RefreshVariantBox()
        {
            var s = W.Schematic;
            _fillingVariants = true;
            try
            {
                VariantBox.Items.Clear();
                VariantBox.Visibility = s.Variants.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                VariantBox.Items.Add(new ComboBoxItem { Content = "Çizildiği gibi", Tag = string.Empty });
                foreach (var v in s.Variants) VariantBox.Items.Add(new ComboBoxItem { Content = v.Name, Tag = v.Name, ToolTip = v.Note });
                VariantBox.Items.Add(new ComboBoxItem { Content = "Alternatifler…" });
                var current = Variants.Find(s, s.ActiveVariant);
                VariantBox.SelectedIndex = current == null ? 0 : s.Variants.IndexOf(current) + 1;
            }
            finally
            {
                _fillingVariants = false;
            }
        }

        private void OnVariantPicked(object sender, SelectionChangedEventArgs e)
        {
            if (_fillingVariants || VariantBox.SelectedItem is not ComboBoxItem item) return;
            if (item.Tag is not string name)
            {
                RefreshVariantBox();
                ShowVariants();
                return;
            }

            SelectVariant(name.Length == 0 ? null : name);
        }

        /// <summary>
        /// [variants] Chooses the alternative that is simulated, listed and put together (null: the design as drawn); undoable.
        /// A running simulation starts again with it.
        /// </summary>
        public void SelectVariant(string? name)
        {
            var s = W.Schematic;
            if (string.Equals(s.ActiveVariant ?? string.Empty, name ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            {
                RefreshVariantBox();
                return;
            }

            bool running = W.Simulation.IsActive;
            if (running) W.Simulation.Stop();
            W.BeginChange();
            s.ActiveVariant = name;
            W.CommitChange(name == null ? "Tasarım: çizildiği gibi" : "Tasarım alternatifi: " + name);
            RefreshVariantBox();
            Canvas.InvalidateVisual();
            BuildInspector();
            if (running) W.Simulation.Begin();
        }

        /// <summary>[variants] The window of the alternatives: made, named, copied, removed, chosen, compared.</summary>
        public void ShowVariants()
        {
            if (Window.GetWindow(this) is not Window owner) return;
            var window = new VariantsWindow(owner, SelectVariant);
            if (App.IsSnapshot)
            {
                window.ShowActivated = false;
                window.Show();
                window.UpdateLayout();
                App.SnapshotTarget = System.Windows.Media.VisualTreeHelper.GetChildrenCount(window) > 0 ? System.Windows.Media.VisualTreeHelper.GetChild(window, 0) as FrameworkElement : null;
                return;
            }

            window.ShowDialog();
            RefreshVariantBox();
            Canvas.InvalidateVisual();
            BuildInspector();
        }

        private void BuildVariantSection(SchematicPart part, PartDefinition def, IReadOnlyDictionary<string, string> drawn, bool locked)
        {
            var variant = Variants.Find(W.Schematic, W.Schematic.ActiveVariant);
            if (variant == null || def.Symbol == SymbolKind.Ground || def.Symbol == SymbolKind.PowerRail) return;
            Section("Alternatif: " + variant.Name);
            var over = variant.For(part);
            var off = new CheckBox { Style = (Style)FindResource("Switch"), Content = "Bu alternatifte takılmaz", IsChecked = over?.NotFitted == true, IsEnabled = !locked, Margin = new Thickness(0, 0, 0, 8) };
            off.Click += (_, _) => EditOverride(part, variant, o => o.NotFitted = off.IsChecked == true, off.IsChecked == true ? $"{part.RefDes}: {variant.Name} alternatifinde takılmaz" : $"{part.RefDes}: {variant.Name} alternatifinde takılır");
            Inspector.Children.Add(off);
            if (!string.IsNullOrEmpty(def.ValueKey) && over?.NotFitted != true)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
                row.Children.Add(new TextBlock { Text = "Bu alternatifte değer", Style = (Style)FindResource("Text.Body"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                string drawnValue = drawn.TryGetValue(def.ValueKey, out var dv) ? dv : string.Empty;
                var box = new TextBox { Text = over != null && over.Parameters.TryGetValue(def.ValueKey, out var ov) ? ov : string.Empty, Tag = drawnValue, IsEnabled = !locked };
                Grid.SetColumn(box, 1);
                row.Children.Add(box);
                Commit(box, value =>
                {
                    value = value.Trim();
                    EditOverride(part, variant, o =>
                    {
                        if (value.Length == 0 || value == drawnValue) o.Parameters.Remove(def.ValueKey);
                        else o.Parameters[def.ValueKey] = value;
                    }, $"{part.RefDes}: {variant.Name} alternatifinde değer {(value.Length == 0 ? drawnValue : value)}");
                });
                Inspector.Children.Add(row);
            }

            Inspector.Children.Add(Tip("Boş bırakılan çizildiği gibidir. Yukarıdaki parametreler bütün alternatiflerindir."));
        }

        private void EditOverride(SchematicPart part, DesignVariant variant, Action<PartOverride> change, string status)
        {
            W.BeginChange();
            change(variant.Edit(part));
            variant.Tidy(W.Schematic);
            W.CommitChange(status);
            Canvas.InvalidateVisual();
            BuildInspector();
        }

        private void BuildToleranceSection(SchematicPart part, PartDefinition def)
        {
            var settings = W.Schematic.Tolerances;
            List<ToleranceDraw> draws;
            if (W.Simulation.Compiled != null && W.Simulation.Compiled.ToleranceDraws.TryGetValue(part.RefDes, out var live)) draws = live;
            else draws = ToleranceModel.Preview(W.Schematic, W.Library, part, settings, 0, AppSettings.Current.AmbientTempC);
            var probe = ToleranceModel.Preview(W.Schematic, W.Library, part, new ToleranceSettings { Mode = ToleranceMode.Realistic });
            if (probe.Count == 0) return;
            Section("Gerçek değer");
            if (draws.Count == 0)
            {
                return;
            }

            foreach (var d in draws)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = d.Label, Style = (Style)FindResource("Text.Body"), VerticalAlignment = VerticalAlignment.Center });
                var value = new TextBlock
                {
                    Text = SiValue.Shown(d.Actual, d.Unit, 4) + "  " + d.DeviationPercent.ToString("+0.00;-0.00", CultureInfo.CurrentCulture) + " %",
                    FontFamily = (FontFamily)FindResource("F.Mono"),
                    FontSize = 12,
                    Foreground = (Brush)FindResource(Math.Abs(d.DeviationPercent) > 10 ? "B.Warning" : "B.Text")
                };
                Grid.SetColumn(value, 1);
                row.Children.Add(value);
                Inspector.Children.Add(row);
                Inspector.Children.Add(new TextBlock
                {
                    Text = $"nominal {SiValue.Shown(d.Nominal, d.Unit, 4)} · {d.Note}",
                    Style = (Style)FindResource("Text.Caption"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                });
            }

        }

        private void SetParameter(SchematicPart part, string key, string value)
        {
            var current = W.Schematic.ResolveParameters(W.Library, part);
            if (current.TryGetValue(key, out var old) && old == value) return;
            W.BeginChange();
            part.Parameters[key] = value;
            W.CommitChange($"{part.RefDes}: {key} = {value}");
        }

        private void BuildDocumentInspector()
        {
            Section("Proje");
            var title = new TextBox { Text = W.Schematic.Title };
            Commit(title, value =>
            {
                if (value == W.Schematic.Title) return;
                W.BeginChange();
                W.Schematic.Title = value;
                W.CommitChange("Başlık değişti");
            });
            Inspector.Children.Add(title);

            BuildToleranceSettings();

            var netlist = W.Schematic.BuildNetlist(W.Library);
            Section("Özet");
            Inspector.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("Parça sayısı", W.Schematic.Parts.Count.ToString(CultureInfo.InvariantCulture)),
                ("Kablo sayısı", RobotWin.Studio.Theme.InfoTable.Count(W.Schematic.Wires.Count)), ("Hat sayısı", RobotWin.Studio.Theme.InfoTable.Count(netlist.Nets.Count))));

            if (netlist.Warnings.Count > 0)
            {
                Section("Uyarılar");
                foreach (var w in netlist.Warnings.Take(12))
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                    row.Children.Add(new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, Fill = (Brush)FindResource("B.Warning"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 10, 0) });
                    row.Children.Add(new TextBlock { Text = w, Style = (Style)FindResource("Text.Body"), MaxWidth = 240 });
                    Inspector.Children.Add(row);
                }
            }

            // [ui-sade] the keys are in the shortcut sheet (?), not listed here for every empty selection
            Inspector.Children.Add(ShortcutLink());
        }
            // ================================================================ simulation settings: tolerances

        private void BuildToleranceSettings()
        {
            Section("Simülasyon: parça toleransı");
            var settings = W.Schematic.Tolerances ?? new ToleranceSettings();
            bool locked = W.Simulation.IsActive;
            var mode = new ComboBox { IsEnabled = !locked, Margin = new Thickness(0, 0, 0, 8) };
            mode.Items.Add("Nominal (ideal değerler)");
            mode.Items.Add("Gerçekçi (sabit tohum)");
            mode.Items.Add("Monte Carlo (N koşu)");
            mode.SelectedIndex = (int)settings.Mode;
            mode.SelectionChanged += (_, _) => SetTolerances(s => s.Mode = (ToleranceMode)mode.SelectedIndex);
            Inspector.Children.Add(mode);

            if (settings.Mode == ToleranceMode.Nominal) return;   // [ui-sade] a seed only matters when values are drawn
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = "Tohum", Style = (Style)FindResource("Text.Body"), VerticalAlignment = VerticalAlignment.Center });
            var seed = new TextBox { Text = settings.Seed.ToString(CultureInfo.InvariantCulture), IsEnabled = !locked };
            Grid.SetColumn(seed, 1);
            Commit(seed, v =>
            {
                if (v.Trim() == (W.Schematic.Tolerances?.Seed ?? 1).ToString(CultureInfo.InvariantCulture)) return;
                if (NumberCheck.TryTake(seed, out double d, string.Empty, int.MinValue, int.MaxValue, whole: true) && (int)d != (W.Schematic.Tolerances?.Seed ?? 1)) SetTolerances(s => s.Seed = (int)d);
            });
            row.Children.Add(seed);
            var dice = new Button { Content = "Yeni", Margin = new Thickness(6, 0, 0, 0), IsEnabled = !locked, ToolTip = "Yeni tohum" };
            Grid.SetColumn(dice, 2);
            dice.Click += (_, _) => SetTolerances(s => s.Seed = new Random().Next(1, 100000));
            row.Children.Add(dice);
            Inspector.Children.Add(row);
        }

        /// <summary>[ui-sade] One quiet link to the shortcut sheet, where a list of keys stood.</summary>
        private FrameworkElement ShortcutLink()
        {
            var b = new Button { Content = Shell.Lang.T("Kısayollar"), Style = (Style)FindResource("Btn.Ghost"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
            b.Click += (_, _) => (Window.GetWindow(this) as MainWindow)?.ShowHelp("shortcuts");
            return b;
        }

        private void SetTolerances(Action<ToleranceSettings> change)
        {
            W.BeginChange();
            var s = W.Schematic.Tolerances ?? new ToleranceSettings();
            var copy = new ToleranceSettings { Mode = s.Mode, Seed = s.Seed, Runs = s.Runs };
            change(copy);
            W.Schematic.Tolerances = copy.Mode == ToleranceMode.Nominal && copy.Seed == 1 && copy.Runs == 50 ? null : copy;
            W.CommitChange($"Tolerans: {copy.Mode}, tohum {copy.Seed}");
        }
    }
}
