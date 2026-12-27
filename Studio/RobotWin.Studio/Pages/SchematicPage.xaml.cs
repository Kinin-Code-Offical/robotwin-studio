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
    public partial class SchematicPage : UserControl
    {
        private string _category = "Tümü";
        private readonly DispatcherTimer _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        private readonly Dictionary<string, (TextBlock Volts, TextBlock Level)> _pinRows = new Dictionary<string, (TextBlock, TextBlock)>();
        private int _lastLogCount;
        private ScopePanel _scopePanel = null!;
        private readonly DispatcherTimer _diagTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        private string? _toastPart;
        private bool _libraryOpen = true, _inspectorOpen = true;
        private bool? _narrow;
        private System.Threading.CancellationTokenSource? _mcCancel;

        /// <summary>Below this width the side panels collapse into overlays so the canvas keeps the room.</summary>
        public const double NarrowWidth = 1000;

        private static Workspace W => Workspace.Current;

        /// <summary>The drawing used for the project preview picture.</summary>
        public FrameworkElement PreviewElement => Canvas;

        public SchematicPage()
        {
            InitializeComponent();
            BuildCategories();
            FilterLibrary();
            W.Simulation.ProbeOnScope += () => ShowDock(0);   // a probe clipped on: the scope comes into view

            InitEditor();
            _scopePanel = new ScopePanel(Scope);
            _scopePanel.PlotRequested += ToggleScopePlot;
            ScopePanelHost.Child = _scopePanel;
            BuildMeterPanel();
            BuildMonteCarloPanel();
            Canvas.MeterPartClicked += (_, part) =>
            {
                W.Simulation.MeterPart = part.RefDes;
                ShowDock(1);
                BuildMeterPanel();
                Meter.InvalidateVisual();
            };
            Canvas.LeadPlaced += (_, _) => BuildMeterPanel();
            W.Simulation.InstrumentsChanged += (_, _) => UpdateMeterPanel();
            SimThread.OnTick(_diagTimer, () =>
            {
                if (W.Simulation.State == SimState.Running && DiagAuto.IsChecked == true && DockShowing(2)) RunDiagnosis();
            });
            _diagTimer.Start();
            BuildAcDock();   // [ac] Pages/SchematicPage.Ac.cs
            BuildDcDock();   // [d7-8] Pages/SchematicPage.Dc.cs
            BuildNetsDock();   // [net-navigator] Pages/SchematicPage.Nets.cs
            InitLayout();   // [dock] Pages/SchematicPage.Layout.cs
            SizeChanged += (_, _) => ApplyLayout();
            IsVisibleChanged += (_, _) =>
            {
                if (!IsVisible) return;
                ListWorldBoards();
                RevealCrossSelection();   // [crossprobe] the part picked elsewhere, in view
            };

            Canvas.SelectionChanged += (_, _) => BuildInspector();
            // [crossprobe] one part picked here is picked on the PCB too; one picked there is picked here (the view stays)
            Canvas.SelectionChanged += (_, _) =>
            {
                if (!_crossSelecting && Canvas.Selection.Count == 1 && SelectedPart is { } p) CrossProbe.SelectPart(this, p.Uid, p.RefDes);
            };
            // [decode] a wire picked elsewhere (a decoded byte on the scope) is highlighted on the sheet
            CrossProbe.NetHighlighted += (sender, net) =>
            {
                if (!ReferenceEquals(sender, Canvas) && net != null) Canvas.HighlightedNet = net;
            };
            CrossProbe.PartSelected += (sender, _) =>
            {
                if (ReferenceEquals(sender, this)) return;
                var part = W.Schematic.Parts.FirstOrDefault(x => CrossProbe.IsSelected(x.Uid, x.RefDes));
                if (part == null || (Canvas.Selection.Count == 1 && ReferenceEquals(SelectedPart, part))) return;
                if (!IsVisible) _revealCross = true;   // shown later: brought into view then, not now under someone's eyes
                _crossSelecting = true;
                try
                {
                    Canvas.SelectItems(new object[] { part });
                }
                finally
                {
                    _crossSelecting = false;
                }
            };
            Canvas.ToolChanged += (_, _) => { SyncTools(); ShowEmptyHint(); };
            InitSheets();   // [sheets] Pages/SchematicPage.Sheets.cs
            Canvas.PartDoubleClicked += (_, _) => BuildInspector();
            W.DocumentChanged += (_, _) =>
            {
                UpdateChrome();
                BuildInspector();
                RefreshVariantBox();   // [variants]
            };
            W.DocumentReplaced += (_, _) =>
            {
                UpdateChrome();   // a project or an example opened: "Boş sayfa" only over an empty sheet
                RefreshVariantBox();
            };
            Loaded += (_, _) => RefreshVariantBox();
            W.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(Workspace.CanUndo) or nameof(Workspace.CanRedo)) UpdateChrome();
            };
            W.Simulation.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SimulationSession.State)) OnSimStateChanged();
                if (e.PropertyName == nameof(SimulationSession.StatusText)) SimStatus.Text = W.Simulation.State == SimState.Stopped ? string.Empty : W.Simulation.StatusText;
            };
            W.Simulation.Updated += (_, _) => OnSimFrame();
            W.Simulation.SerialReceived += (_, text) =>
            {
                SerialOutput.AppendText(text.Replace("\r\n", "\n").Replace('\r', '\n'));
                if (SerialOutput.Text.Length > 100_000) SerialOutput.Text = SerialOutput.Text.Substring(SerialOutput.Text.Length - 80_000);
                SerialOutput.ScrollToEnd();
            };
            W.Simulation.Failure += (_, entry) =>
            {
                ShowToast($"{entry.Device}: {entry.Message}", W.Simulation.PartOfDevice(entry.Device) ?? (entry.Device == "Multimetre" ? "" : null));
                MarkDiagnosisDirty();
                foreach (string tab in new[] { "diag", "log" }) _dock?.HasNews(tab);   // [sekme-grubu]
            };
            Simulation.EventLogView.Bind(LogList, W.Simulation.Log);   // [u8] coloured, filtered, grouped
            _toastTimer.Tick += (_, _) =>
            {
                _toastTimer.Stop();
                ToastHost.Visibility = Visibility.Collapsed;
            };

            PreviewKeyDown += OnPreviewKey;
            Shell.PickList.Attach(SearchBox, PartList, PlaceInView);
            Loaded += (_, _) =>
            {
                UpdateChrome();
                BuildInspector();
                OnSimStateChanged();
                ApplyLayout();
            };
        }

        /// <summary>Selects and centres a part (after the page is shown).</summary>
        public void RevealPart(string refDes) =>
            Dispatcher.BeginInvoke(new Action(() => Canvas.RevealPart(refDes)), System.Windows.Threading.DispatcherPriority.Loaded);

        public void BeginPlace(string presetId)
        {
            if (W.Simulation.IsActive) W.Simulation.Stop();
            Canvas.BeginPlace(presetId);
        }

        /// <summary>Used by --snapshot: press buttons, drive the board, probe something interesting.</summary>
        public void PrepareSnapshotSimulation(string? fault = null)
        {
            PrepareSnapshotFault(fault);
            AutoProbe();
            foreach (var p in W.Schematic.Parts)
            {
                var def = W.Library.Find(p.PartId);
                if (def?.Symbol == SymbolKind.PushButton) W.Simulation.SetSwitch(p.RefDes, true);
                if (def?.Symbol == SymbolKind.Board && W.Simulation.FirmwareOf(p.RefDes) == null) W.Simulation.SetBoardPwm(p.RefDes, "D13", 0.75);
            }

            BuildPinPanel();
            if (W.Simulation.Firmware.Count > 0) ShowDock(2);
        }

        // ================================================================ library

        /// <summary>[libs] Main categories with their sub-categories indented under them, each with its part count.</summary>
        private void BuildCategories()
        {
            CategoryBox.Items.Clear();
            CategoryBox.Items.Add(new ComboBoxItem { Content = $"Tüm parçalar ({W.Library.Presets.Count})", Tag = "Tümü" });
            foreach (var (main, count, subs) in RobotTwin.CoreSim.Design.PartCategories.Tree(W.Library.Presets))
            {
                CategoryBox.Items.Add(new ComboBoxItem { Content = $"{main} ({count})", Tag = main, FontWeight = FontWeights.SemiBold });
                foreach (var (s, n) in subs)
                    CategoryBox.Items.Add(new ComboBoxItem { Content = $"{s} ({n})", Tag = main + RobotTwin.CoreSim.Design.PartCategories.Separator + s, Padding = new Thickness(22, 3, 6, 3) });
            }

            CategoryBox.SelectedIndex = 0;
        }

        private void OnCategoryChanged(object sender, SelectionChangedEventArgs e)
        {
            _category = CategoryBox.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : "Tümü";
            if (IsLoaded || PartList != null) FilterLibrary();
        }

        private void OnSearchChanged(object sender, TextChangedEventArgs e) => FilterLibrary();

        private void FilterLibrary()
        {
            string q = SearchBox.Text.Trim();
            var tokens = RobotWin.Studio.Shell.Lang.Fold(q).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var items = W.Library.Presets.Where(p =>
            {
                if (!RobotTwin.CoreSim.Design.PartCategories.Matches(p, _category)) return false;
                if (tokens.Length == 0) return true;
                string hay = RobotWin.Studio.Shell.Lang.Searchable(p.Name, p.Description, RobotTwin.CoreSim.Design.PartCategories.PathOf(p), p.Id);
                return tokens.All(t => hay.Contains(t));
            }).OrderBy(p => LibraryPage.IsSeriesResistor(p) && tokens.Length == 0 ? 1 : 0).ToList();
            PartList.ItemsSource = items;
            LibraryCount.Text = items.Count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// [onizleme] A part's row in the list: its symbol large, its category path, its description and its values in the
        /// hover preview, the row itself one line.
        /// </summary>
        private void OnPartRowLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement row || row.Tag is "preview") return;
            row.Tag = "preview";
            RobotWin.Studio.Shell.HoverPreview.Attach(row, () =>
            {
                if (row.DataContext is not RobotTwin.CoreSim.Design.PartPreset p) return null;
                var symbol = new RobotWin.Studio.Editor.SymbolPreview { PresetId = p.Id, Width = 150, Height = 96, Margin = new Thickness(8) };
                var facts = new List<(string, string)> { (RobotWin.Studio.Shell.Lang.T("Kategori"), RobotTwin.CoreSim.Design.PartCategories.PathOf(p)) };
                foreach (var kv in p.Parameters.Take(6)) facts.Add((kv.Key, kv.Value));
                return RobotWin.Studio.Shell.HoverPreview.Card(p.Name, p.Description, facts, symbol);
            });
        }

        private void OnPartPicked(object sender, SelectionChangedEventArgs e)
        {
        }

        private PartPreset? _pressedPreset;   // the row the button went down on: a drag moves the list's selection with the pointer

        private void OnPartListDown(object sender, MouseButtonEventArgs e) =>
            _pressedPreset = (ItemsControl.ContainerFromElement(PartList, e.OriginalSource as DependencyObject) as ListBoxItem)?.DataContext as PartPreset;

        /// <summary>[b63-klavye] Enter on the part list: the part in the middle of what is seen, picked, the arrow keys move it from there.</summary>
        private void PlaceInView()
        {
            if (PartList.SelectedItem is not PartPreset preset) return;
            if (W.Simulation.IsActive)
            {
                ShowToast("Parça eklemek için önce simülasyonu durdurun.");
                return;
            }

            Canvas.DropPlace(preset.Id, new Point(Canvas.ActualWidth / 2, Canvas.ActualHeight / 2));
            Canvas.Focus();
        }

        private void OnPartListClick(object sender, MouseButtonEventArgs e)
        {
            var preset = _pressedPreset ?? PartList.SelectedItem as PartPreset;
            _pressedPreset = null;
            if (preset == null) return;
            if (W.Simulation.IsActive)
            {
                ShowToast("Parça eklemek için önce simülasyonu durdurun.");
                return;
            }

            if (!ReferenceEquals(PartList.SelectedItem, preset)) PartList.SelectedItem = preset;
            // dragged from the list and let go over the sheet: it goes where it was dropped
            var at = e.GetPosition(Canvas);
            if (at.X >= 0 && at.Y >= 0 && at.X <= Canvas.ActualWidth && at.Y <= Canvas.ActualHeight)
            {
                Canvas.DropPlace(preset.Id, at);
                return;
            }

            Canvas.BeginPlace(preset.Id);
            W.Status = $"{preset.Name}: tuvale tıklayarak yerleştirin (R döndür, Esc bitir)";
        }

        // ================================================================ toolbar

        /// <summary>[shapes] The drawing tools (KiCad's graphic tools) open as a strip of their own beside the tools, and close again.</summary>
        private void OnDrawTool(object sender, RoutedEventArgs e)
        {
            if (_drawPanel == null) return;
            bool open = !_drawPanel.IsOpen;
            _drawPanel.Toggle(open);
            if (!open && IsDrawing) Canvas.Tool = EditorTool.Select;
            SyncTools();
            Canvas.Focus();
        }

        private bool IsDrawing => Canvas.Tool is EditorTool.Line or EditorTool.Rectangle or EditorTool.Circle or EditorTool.Arc or EditorTool.Bezier or EditorTool.Table or EditorTool.RuleArea or EditorTool.Text;

        private void OnToolClick(object sender, RoutedEventArgs e)
        {
            var tool = (string)((FrameworkElement)sender).Tag switch
            {
                "Wire" => EditorTool.Wire,
                "Label" => EditorTool.Label,
                "GlobalLabel" => EditorTool.GlobalLabel,   // [flyout] the label group
                "HierLabel" => EditorTool.HierLabel,
                "NoConnect" => EditorTool.NoConnect,
                "Text" => EditorTool.Text,   // [notes]
                "Highlight" => EditorTool.Highlight,   // [highlight]
                "Junction" => EditorTool.Junction,   // [junction]
                "Erase" => EditorTool.Erase,   // [erase]
                _ => EditorTool.Select
            };
            Canvas.Tool = tool;
            Canvas.Focus();
        }

        private void SyncTools()
        {
            ToolSelect.IsChecked = Canvas.Tool is EditorTool.Select or EditorTool.Place or EditorTool.Erase or EditorTool.Highlight;
            Theme.ToolFlyout.Select(ToolSelect, Canvas.Tool.ToString());
            ToolWire.IsChecked = Canvas.Tool is EditorTool.Wire or EditorTool.Junction or EditorTool.NoConnect;
            Theme.ToolFlyout.Select(ToolWire, Canvas.Tool.ToString());
            ToolLabel.IsChecked = Canvas.Tool is EditorTool.Label or EditorTool.GlobalLabel or EditorTool.HierLabel;
            Theme.ToolFlyout.Select(ToolLabel, Canvas.Tool.ToString());   // [flyout] the group's face follows a label tool picked by its key
            ToolSheet.IsChecked = Canvas.Tool is EditorTool.Sheet or EditorTool.SheetPin or EditorTool.HierLabel or EditorTool.Bus or EditorTool.BusEntry;   // [sheets] [bus]
            ToolDraw.IsChecked = IsDrawing || _drawPanel?.IsOpen == true;   // [shapes] the drawing strip open, or a drawing tool in use
            _drawPanel?.Sync();
        }

        private void OnUndo(object sender, RoutedEventArgs e) => W.Undo();
        private void OnRedo(object sender, RoutedEventArgs e) => W.Redo();
        private void OnFit(object sender, RoutedEventArgs e) => Canvas.FitToContent();

        /// <summary>[bos-sayfa] "Empty sheet" over an empty sheet [sheets: the shown one], gone as soon as a tool is in hand: the part being placed stood on the words.</summary>
        private void ShowEmptyHint() => EmptyHint.Visibility = Canvas.Tool == EditorTool.Select && !W.Schematic.Parts.Any(p => Schematic.SameSheet(p.Sheet, Canvas.CurrentSheet)) && !W.Schematic.SheetsOn(Canvas.CurrentSheet).Any() ? Visibility.Visible : Visibility.Collapsed;

        private void UpdateChrome()
        {
            UndoButton.IsEnabled = W.CanUndo;
            RedoButton.IsEnabled = W.CanRedo;
            UndoTips.Set(UndoButton, RedoButton, W);   // [u13] what each would do
            ShowEmptyHint();
            ListWorldBoards();
        }

        /// <summary>
        /// [boards] This page draws the project's circuit. A world (a template, a test bench) is a document of its own; when
        /// one is open and this page is empty, its boards are listed here, each opened for its circuit and code in one click.
        /// </summary>
        private void ListWorldBoards()
        {
            WorldBoards.Children.Clear();
            var world = W.ActiveWorld;
            var boards = world == null || W.Schematic.Parts.Count > 0
                ? new List<RobotTwin.CoreSim.Sandbox.WorldObject>()
                : world.Objects.Where(o => o.Kind == RobotTwin.CoreSim.Sandbox.WorldObjectKind.Board
                                           || (o.PartId != null && W.Library.Find(o.PartId)?.Symbol == SymbolKind.Board)).ToList();
            WorldBoards.Visibility = boards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (boards.Count == 0) return;
            WorldBoards.Children.Add(new TextBlock
            {
                Text = $"Açık dünya \u201C{world!.Title}\u201D · kartlar",
                Style = (Style)FindResource("Text.Caption"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
            });
            foreach (var o in boards.Take(8))
            {
                var b = new Button { Content = o.Name + " \u2014 devresini ve kodunu aç", Margin = new Thickness(0, 2, 0, 2), HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(12, 4, 12, 4) };
                var target = o;
                b.Click += (_, _) => (Window.GetWindow(this) as MainWindow)?.OpenWorldBoard(target);
                WorldBoards.Children.Add(b);
            }
        }

        private void OnPreviewKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5)
            {
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) W.Simulation.Stop();
                else OnRun(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }

        // ================================================================ responsive layout

        private void OnToggleLibrary(object sender, RoutedEventArgs e)
        {
            _libraryOpen = LibraryToggle.IsChecked == true;
            if (_narrow == true && _libraryOpen) _dock?.SetVisible("inspector", false);
            _dock?.SetVisible("library", _libraryOpen);   // [dock-min] wherever it is docked, minimized or not
        }

        private void OnToggleInspector(object sender, RoutedEventArgs e)
        {
            _inspectorOpen = InspectorToggle.IsChecked == true;
            if (_narrow == true && _inspectorOpen) _dock?.SetVisible("library", false);
            _dock?.SetVisible("inspector", _inspectorOpen);
        }

        /// <summary>
        /// Wide pages dock the library and the inspector beside the canvas. Below
        /// <see cref="NarrowWidth"/> both collapse; opening one shows it as an overlay on top of the
        /// canvas so the drawing keeps the full width.
        /// </summary>
        private void ApplyLayout(bool force = false)
        {
            double width = ActualWidth;
            if (width <= 0) return;
            bool narrow = width < NarrowWidth;
            if (_narrow != narrow)
            {
                // Crossing the threshold resets the panels to the default for that width; the first layout keeps what was saved.
                bool first = _narrow == null;
                _libraryOpen = first && _dock != null ? _dock.PlaceOf("library") != DockPlace.Hidden && !narrow : !narrow;
                _inspectorOpen = first && _dock != null ? _dock.PlaceOf("inspector") != DockPlace.Hidden && !narrow : !narrow;
                _narrow = narrow;
            }
            else if (!force)
            {
                return;
            }

            // [dock-min] the library and the inspector are dock panels: shown, hidden, minimized or torn off through the dock manager
            if (_dock != null)
            {
                _dock.SetVisible("library", _libraryOpen);
                _dock.SetVisible("inspector", _inspectorOpen);
            }

            // The toolbar and the instrument dock compress too.
            EditTools.Visibility = width < 820 ? Visibility.Collapsed : Visibility.Visible;
            EditorExtras.Visibility = width < 1150 ? Visibility.Collapsed : Visibility.Visible;
            SimStatus.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            SpeedBox.Width = 76;   // [toolbar] "1×" and the like: no longer a word to make room for
            ScopePanelColumn.Width = new GridLength(narrow ? 262 : 318);
            MeterColumn.Width = new GridLength(width < 900 ? 300 : 470);
        }

        // ================================================================ snapshot hooks

        /// <summary>--fault before the run: break the loaded example the way a beginner would, or switch tolerances on.</summary>
        public void PrepareSnapshotCircuit(string? fault)
        {
            W.BeginChange();
            var sch = W.Schematic;
            switch (fault)
            {
                case "layers":
                case "path:D1":
                    // [layers] the LED's resistor much too small: the LED is driven far past its current and the resistor past its power
                    foreach (var p in sch.Parts.Where(p => p.PartId == "resistor")) p.Parameters["resistance"] = "120";
                    break;
                case "burn":
                case "diag":
                    foreach (var p in sch.Parts)
                    {
                        string preset = p.PresetId ?? string.Empty;
                        // Electrolytic soldered the wrong way round.
                        if (preset.StartsWith("ecap-", StringComparison.Ordinal)) p.Rotation = (p.Rotation + 180) % 360;
                        // LED resistor far too small; load resistor of too low a power rating.
                        if (preset == "res-1000") p.Parameters["resistance"] = "4.7";
                        if (preset == "res-47")
                        {
                            p.Parameters["resistance"] = "22";
                            p.Parameters["power"] = "0.25";
                        }
                    }

                    W.Simulation.SetMeterLead(true, null, null);
                    break;
                case "fuse":
                    // A fuse instead of the LED resistor and a 1 Ω "load" instead of the LED: the fuse blows.
                    foreach (var p in sch.Parts)
                    {
                        if (p.PresetId == "res-470")
                        {
                            p.PartId = "fuse";
                            p.PresetId = "fuse-500mA";
                            p.Parameters.Clear();
                        }
                        else if (p.PartId == "led")
                        {
                            p.PartId = "resistor";
                            p.PresetId = "res-1R-1W";
                            p.Parameters.Clear();
                        }
                    }

                    break;
                case "instruments":
                {
                    void Tie(SchematicPart part, string pin, string net)
                    {
                        var pd = W.Library.Get(part.PartId).FindPin(pin)!;
                        sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pd.X, pd.Y) });
                    }

                    var dmm = sch.AddPart(W.Library, "dmm", new GridPoint(28, -2));
                    Tie(dmm, "VΩ", "ÇIKIŞ");
                    Tie(dmm, "COM", "GND");
                    var psu = sch.AddPart(W.Library, "bench-psu-5v-100ma", new GridPoint(-14, 14));
                    var load = sch.AddPart(W.Library, "res-22", new GridPoint(-4, 14), 270);
                    Tie(psu, "+", "PSU");
                    Tie(psu, "-", "GND");
                    Tie(load, "A", "PSU");
                    Tie(load, "B", "GND");
                    var amm = sch.AddPart(W.Library, "dmm-ampere", new GridPoint(44, -2));
                    Tie(amm, "mA", "5V_PSU");
                    Tie(amm, "COM", "GND");
                    break;
                }

                case "decode":
                case "decode-pick":
                {
                    // [decode] A 4800 Hz square wave reads, at 9600 baud 8N1, as an endless run of 'U' (0x55).
                    var gen = sch.AddPart(W.Library, "siggen-square", new GridPoint(-30, 22));
                    gen.Parameters["frequency"] = "4800";
                    var r = sch.AddPart(W.Library, "res-1000", new GridPoint(-14, 22));
                    void At(SchematicPart part, int index, string net)
                    {
                        var pd = W.Library.Get(part.PartId).Pins[index];
                        sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pd.X, pd.Y) });
                    }

                    At(gen, 0, "TX");
                    At(gen, 1, "GND");
                    At(r, 0, "TX");
                    At(r, 1, "GND");
                    break;
                }

                case "ac":
                case "ac-noise":
                {
                    // [ac] An RC low-pass driven by a sine generator, its frequency response computed in the tab; [gurultu-analizi]
                    // "ac-noise" with its noise too (the resistor's 4kT/R through the RC)
                    void Pin(SchematicPart part, int index, string net)
                    {
                        var pd = W.Library.Get(part.PartId).Pins[index];
                        sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pd.X, pd.Y) });
                    }

                    var gen = sch.AddPart(W.Library, "siggen-sine", new GridPoint(-34, 22));
                    var r = sch.AddPart(W.Library, "res-1000", new GridPoint(-18, 22));
                    var cap = sch.AddPart(W.Library, "cap-100n", new GridPoint(-6, 26), 270);
                    Pin(gen, 0, "GIRIS");
                    Pin(gen, 1, "GND");
                    Pin(r, 0, "GIRIS");
                    Pin(r, 1, "CIKIS");
                    Pin(cap, 0, "CIKIS");
                    Pin(cap, 1, "GND");
                    ShowDock(7);
                    RefreshAcChoices();
                    if (_acSource?.Items.Cast<string>().FirstOrDefault(i => i.StartsWith(gen.RefDes, StringComparison.OrdinalIgnoreCase)) is { } src) _acSource.SelectedItem = src;
                    if (_acOut != null) _acOut.SelectedItem = "CIKIS";
                    if (_acNoise != null) _acNoise.IsChecked = fault == "ac-noise";
                    RunAc();
                    break;
                }

                case "dc-sweep":
                {
                    // [d7-8] a 1N4148 behind 1 kΩ and a 10k/10k divider, the supply swept 0 … 5 V: the diode's knee, the divider's line
                    void Pin(SchematicPart part, int index, string net)
                    {
                        var pd = W.Library.Get(part.PartId).Pins[index];
                        sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pd.X, pd.Y) });
                    }

                    var psu = sch.AddPart(W.Library, "psu-5v", new GridPoint(-34, 22));
                    var r = sch.AddPart(W.Library, "res-1000", new GridPoint(-18, 18));
                    var d = sch.AddPart(W.Library, "1n4148", new GridPoint(-6, 22), 270);
                    var ra = sch.AddPart(W.Library, "res-10000", new GridPoint(-18, 30));
                    var rb = sch.AddPart(W.Library, "res-10000", new GridPoint(-6, 34), 270);
                    Pin(psu, 0, "VIN");
                    Pin(psu, 1, "GND");
                    Pin(r, 0, "VIN");
                    Pin(r, 1, "VD");
                    Pin(d, 0, "VD");
                    Pin(d, 1, "GND");
                    Pin(ra, 0, "VIN");
                    Pin(ra, 1, "MID");
                    Pin(rb, 0, "MID");
                    Pin(rb, 1, "GND");
                    ShowDock(9);
                    RefreshDcChoices();
                    if (_dcSource?.Items.Cast<string>().FirstOrDefault(i => i.StartsWith(psu.RefDes, StringComparison.OrdinalIgnoreCase)) is { } src) _dcSource.SelectedItem = src;
                    if (_dcNets != null)
                    {
                        _dcNets.SelectedItems.Clear();
                        foreach (var n in new[] { "VD", "MID" }) _dcNets.SelectedItems.Add(n);
                    }

                    RunDc();
                    break;
                }

                case "param-sweep":
                {
                    // [d7-8] a 10k/10k divider on 5 V, its lower resistor swept 1 k … 100 k by decades: the midpoint against it
                    var psu = sch.AddPart(W.Library, "psu-5v", new GridPoint(-34, 22));
                    var ra = sch.AddPart(W.Library, "res-10000", new GridPoint(-18, 18));
                    var rb = sch.AddPart(W.Library, "res-10000", new GridPoint(-6, 22), 270);
                    void Pin(SchematicPart part, int index, string net)
                    {
                        var pd = W.Library.Get(part.PartId).Pins[index];
                        sch.Labels.Add(new NetLabel { Name = net, Position = part.Transform(pd.X, pd.Y) });
                    }

                    Pin(psu, 0, "VIN");
                    Pin(psu, 1, "GND");
                    Pin(ra, 0, "VIN");
                    Pin(ra, 1, "MID");
                    Pin(rb, 0, "MID");
                    Pin(rb, 1, "GND");
                    ShowDock(9);
                    if (_dcMode != null) _dcMode.SelectedIndex = 1;
                    if (_dcSource != null) _dcSource.SelectedItem = rb.RefDes;
                    if (_dcNets != null)
                    {
                        _dcNets.SelectedItems.Clear();
                        _dcNets.SelectedItems.Add("MID");
                    }

                    RunDc();
                    break;
                }

                case "montecarlo":
                case "tolerance":
                    sch.Tolerances = new ToleranceSettings { Mode = fault == "montecarlo" ? ToleranceMode.MonteCarlo : ToleranceMode.Realistic, Seed = 7, Runs = 80 };
                    break;
            }

            W.CommitChange();   // like an edit: the empty-sheet hint, the status bar and the inspector see the circuit
            Canvas.Refresh();
            Canvas.FitToContent();
        }

        /// <summary>--fault for the schematic page: set up a broken circuit or an instrument before the run.</summary>
        private void PrepareSnapshotFault(string? fault)
        {
            var sim = W.Simulation;
            switch (fault)
            {
                case "decode":
                case "decode-pick":
                    sim.ClearProbes();
                    sim.AddVoltageProbe("TX", 0);
                    sim.Scope.DecodeProtocol = "UART";
                    sim.Scope.DecodeA = 0;
                    sim.Scope.DecodeBaud = 9600;
                    ShowDock(0);
                    break;
                case "scope-power":
                case "scope-plot":
                case "scope-fft":
                    // [scope] the supply's voltage and the motor's current: their product is the power the motor branch draws
                    sim.ClearProbes();
                    sim.AddVoltageProbe("VBAT", 0);
                    if (W.Schematic.Parts.FirstOrDefault(p => W.Library.Find(p.PartId)?.Symbol == SymbolKind.Motor) is { } motor) sim.AddCurrentProbe(motor.RefDes, 1);
                    ShowDock(0);
                    break;
                case "scope":
                    sim.ClearProbes();
                    foreach (var name in new[] { "GİRİŞ", "ÇIKIŞ", "VOUT" })
                    {
                        if (sim.Compiled?.NodeByNet.ContainsKey(name) == true) sim.AddVoltageProbe(name);
                    }

                    ShowDock(0);
                    break;
                case "dmm":
                {
                    var net = sim.Compiled?.Netlist.Nets.Where(n => !n.IsGround && n.Connections.Count >= 2)
                        .OrderByDescending(n => n.Name == "ÇIKIŞ" || n.Name == "5V" ? 1 : 0).FirstOrDefault();
                    var gnd = sim.Compiled?.Netlist.Nets.FirstOrDefault(n => n.IsGround);
                    if (net != null && gnd != null)
                    {
                        sim.SetMeterLead(true, net.Name, WireAnchor(net.Name));
                        sim.SetMeterLead(false, gnd.Name, WireAnchor(gnd.Name));
                    }

                    ShowDock(1);
                    BuildMeterPanel();
                    break;
                }

                case "diag":
                    ShowDock(2);
                    break;
                case "montecarlo":
                    ShowDock(3);
                    break;
                case "library":
                    LibraryToggle.IsChecked = true;
                    OnToggleLibrary(LibraryToggle, new RoutedEventArgs());
                    break;
            }
        }

        /// <summary>A point on the first wire of a net (where a snapshot clips a lead).</summary>
        private GridPoint? WireAnchor(string net)
        {
            var netlist = W.Schematic.BuildNetlist(W.Library);
            for (int i = 0; i < W.Schematic.Wires.Count && i < netlist.WireNets.Count; i++)
            {
                if (netlist.WireNets[i] != net) continue;
                var pts = W.Schematic.Wires[i].Points;
                if (pts.Count >= 2) return new GridPoint((pts[0].X + pts[1].X) / 2, (pts[0].Y + pts[1].Y) / 2);
            }

            int l = netlist.LabelNets.IndexOf(net);
            return l >= 0 ? W.Schematic.Labels[l].Position : null;
        }

        /// <summary>--snapshot: after the simulated time ran, put instruments and panels in their final state.</summary>
        /// <summary>[path] A supply part: on every current loop it touches.</summary>
        private bool IsSupply(string refDes) => W.Simulation.Compiled?.DevicesOf(refDes).Any(d => d is VoltageSource or Battery or CurrentSource or BenchSupply) == true;

        public void FinishSnapshot(string? fault)
        {
            var sim = W.Simulation;
            if (fault != null && fault.StartsWith("path:", StringComparison.Ordinal))
            {
                // [path] --fault path:D1 (with the layers circuit): that part's current path lit, as a diagnosis click does
                var (parts, nets) = CurrentPath.Trace(W.Schematic.BuildNetlist(W.Library), fault.Substring(5), r => sim.MainDevice(r) is { } dev ? SimulationSession.DeviceCurrent(dev) : double.NaN, IsSupply);
                Canvas.HighlightPath(parts, nets);
                return;
            }

            if (fault != null && fault.StartsWith("live:", StringComparison.Ordinal))
            {
                // [live] --fault live:Q1: that part selected while the circuit runs, its live values in the inspector
                string refDes = fault.Substring(5);
                if (W.Schematic.Parts.FirstOrDefault(p => p.RefDes == refDes) is { } livePart)
                {
                    Canvas.SelectItems(new object[] { livePart });
                    BuildInspector();
                    Inspector.UpdateLayout();
                    RefreshLive();
                }

                return;
            }

            switch (fault)
            {
                case "decode":
                case "decode-pick":
                    sim.Scope.Autoset(sim.Time);
                    sim.Scope.SecondsPerDiv = 5e-4;   // five UART frames across the screen
                    _scopePanel.Refresh();
                    for (int i = 0; i < 30; i++) sim.StepOnce(1e-3);
                    if (fault == "decode-pick")
                    {
                        // [ref] [decode] the screen kept as the reference, a little more run over it, a byte picked
                        sim.Scope.KeepReference();
                        sim.Scope.MaskDivisions = 0.25;   // [mask] the band round it
                        for (int i = 0; i < 5; i++) sim.StepOnce(1e-3);
                        sim.Scope.Acquire(sim.Time);
                        _scopePanel.PickDecodedForSnapshot(2);
                    }

                    break;
                case "scope-power":
                case "scope-plot":
                    sim.Scope.Autoset(sim.Time);
                    sim.Scope.MathFunction = ScopeMathFunction.Multiply;
                    sim.Scope.MathSourceA = 0;
                    sim.Scope.MathSourceB = 1;
                    sim.Scope.MathAutoScale = true;
                    Scope.MeasureChannel = 4;   // the measurements of the math: its mean is the average power
                    _scopePanel.Refresh();
                    for (int i = 0; i < 40; i++) sim.StepOnce(1e-3);
                    Scope.ForceAcquire();
                    if (fault == "scope-plot") ToggleScopePlot();   // [d7-8] the capture on the shared plot: volts left, amps right
                    break;
                case "scope-fft":
                    // [scope-fft] the motor current's spectrum: the PWM's line and its harmonics, read by the cursors in Hz
                    sim.Scope.Autoset(sim.Time);
                    sim.Scope.MathFunction = ScopeMathFunction.Fft;
                    sim.Scope.MathSourceA = sim.Scope.Channels.Count > 1 && sim.Scope.Channels[1].Source != null ? 1 : 0;
                    sim.Scope.MathAutoScale = true;
                    Scope.MeasureChannel = 4;
                    Scope.CursorMode = ScopeCursorMode.Time;
                    Scope.Cursors[0] = 1.0;
                    Scope.Cursors[1] = 3.0;
                    _scopePanel.Refresh();
                    for (int i = 0; i < 40; i++) sim.StepOnce(1e-3);
                    Scope.ForceAcquire();
                    break;
                case "scope":
                    sim.Scope.Autoset(sim.Time);
                    _scopePanel.Refresh();
                    Scope.CursorMode = ScopeCursorMode.Time;
                    Scope.Cursors[0] = 5.0;
                    Scope.Cursors[1] = 7.0;
                    for (int i = 0; i < 40; i++) sim.StepOnce(1e-3);
                    Scope.ForceAcquire();
                    break;
                case "dmm":
                    UpdateMeterPanel();
                    break;
                case "serial":
                    DockSerial.IsChecked = true;   // [esp32hw] what the boards printed
                    ShowDock(5);                   // unfolded: the docks start folded
                    break;
                case "log":
                    DockLog.IsChecked = true;      // the run's events
                    ShowDock(6);
                    break;
                case "burn":
                case "diag":
                case "fuse":
                    Canvas.AdvanceEffects(1.4);
                    if (fault == "diag") RunDiagnosis();
                    break;
                case "tolerance":
                {
                    var r = W.Schematic.Parts.FirstOrDefault(p => p.PartId == "resistor");
                    if (r != null) Canvas.HighlightParts(new[] { r.RefDes });
                    break;
                }

                case "montecarlo":
                    RefreshMonteCarloNets();
                    int i0 = _mcNet.Items.IndexOf("ÇIKIŞ");
                    if (i0 >= 0) _mcNet.SelectedIndex = i0;
                    _mcMetric.SelectedIndex = (int)MonteCarloMetric.PeakToPeak;
                    _mcRuns.Text = "80";
                    RunMonteCarlo(blocking: true);
                    var r1 = W.Schematic.Parts.FirstOrDefault(p => p.PartId == "resistor");
                    if (r1 != null) Canvas.HighlightParts(new[] { r1.RefDes });
                    break;
            }
        }
    }
}
