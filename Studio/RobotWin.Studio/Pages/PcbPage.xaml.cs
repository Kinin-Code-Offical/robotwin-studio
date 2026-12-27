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
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Pcb;
using RobotWin.Studio.Pcb;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using static RobotWin.Studio.Pcb.PcbForms;
using Track = RobotTwin.CoreSim.Pcb.Track;
using Path = System.IO.Path;
using Geometry = System.Windows.Media.Geometry;

namespace RobotWin.Studio.Pages
{
    public partial class PcbPage : UserControl
    {
        /// <summary>[u18] An explanation put away once read (Shell/Tips.cs).</summary>
        private FrameworkElement Tip(string text, double top = 2) => Shell.Tips.Wrap("pcb", text, Caption(text, top));

        private static Workspace W => Workspace.Current;
        private List<DrcViolation> _violations = new List<DrcViolation>();
        private DfmReport? _dfm;   // [dfm] the last manufacturability and test check, when its switch was on
        private readonly DispatcherTimer _fillTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        private bool _autoFill = true;
        private bool _narrow;
        private int _toolbarLevel = -1;
        private bool _syncingLayerBox;

        private sealed class DrcItem
        {
            public DrcItem(DrcViolation v, DrcExclusion? exclusion = null)
            {
                Violation = v;
                Exclusion = exclusion;
                Tag = exclusion != null ? PcbForms.B("B.TextMuted") : v.Severity == DrcSeverity.Error ? PcbForms.B("B.Danger") : PcbForms.B("B.Warning");
            }

            public DrcViolation Violation { get; }

            /// <summary>[drc-policy] The exclusion that accepted this marker, when it is one.</summary>
            public DrcExclusion? Exclusion { get; }

            public string Rule => Exclusion == null ? Violation.Rule : Shell.Lang.T("İstisna") + " · " + Violation.Rule;
            public string Message => Exclusion is { Comment.Length: > 0 } e ? Violation.Message + " — " + e.Comment : Violation.Message;

            /// <summary>[drc-nav] Its group in the list: the rule's category (accepted ones together at the end).</summary>
            public string Category => Exclusion != null ? Shell.Lang.T("İstisnalar") : Shell.Lang.T(DrcRuleCatalog.CategoryOf(Violation.Rule));

            public int CategoryOrder => Exclusion != null ? 99 : Math.Max(0, DrcRuleCatalog.Categories.ToList().IndexOf(DrcRuleCatalog.CategoryOf(Violation.Rule)));
            public Brush Tag { get; }
        }

        public PcbPage()
        {
            InitializeComponent();
            Canvas.ShowGrid = AppSettings.Current.PcbGridShown;   // [grid]
            Canvas.ZoneOutlines = AppSettings.Current.PcbZoneOutlines;   // [zone-look]
            if (Enum.TryParse<MagnetMode>(AppSettings.Current.PcbMagnetPads, out var magnetPads)) Canvas.MagnetPads = magnetPads;   // [magnet]
            if (Enum.TryParse<MagnetMode>(AppSettings.Current.PcbMagnetTracks, out var magnetTracks)) Canvas.MagnetTracks = magnetTracks;
            Canvas.MagnetGraphics = AppSettings.Current.PcbMagnetGraphics;
            if (Enum.TryParse<CopperLayer>(AppSettings.Current.PcbLayerPairA, out var pairA)) Canvas.PairA = pairA;   // [layer-pair]
            if (Enum.TryParse<CopperLayer>(AppSettings.Current.PcbLayerPairB, out var pairB)) Canvas.PairB = pairB;
            Canvas.TrackOpacity = AppSettings.Current.PcbTrackOpacity;   // [opacity]
            Canvas.ViaOpacity = AppSettings.Current.PcbViaOpacity;
            Canvas.PadOpacity = AppSettings.Current.PcbPadOpacity;
            Canvas.ZoneOpacity = AppSettings.Current.PcbZoneOpacity;
            GridToggle.IsChecked = Canvas.ShowGrid;
            Canvas.Constrain45 = AppSettings.Current.PcbConstrain45;   // [angle45]
            Canvas.CurvedRatsnest = AppSettings.Current.PcbCurvedRatsnest;   // [rats-curve]
            Canvas.FullCrosshair = AppSettings.Current.PcbFullCrosshair;   // [crosshair]
            Canvas.OverrideLocks = AppSettings.Current.PcbOverrideLocks;   // [locks]
            Angle45Toggle.IsChecked = Canvas.Constrain45;
            InitDock();   // [dock-min]
            Canvas.SelectionChanged += (_, _) => UpdateSelection();
            HookLive();   // [crossprobe] the selected part's simulation values (Pages/PcbPage.Live.cs)
            // [crossprobe] one part picked here is picked in the circuit too; one picked there is picked here (the view stays)
            Canvas.SelectionChanged += (_, _) =>
            {
                if (!_crossSelecting && Canvas.SelectedComponent is { } c) CrossProbe.SelectPart(this, c.PartUid, c.RefDes);
                View3D.Highlight(Canvas.SelectedComponent?.RefDes);   // [crossprobe] the 3D board frames it too
            };
            CrossProbe.PartSelected += (sender, _) =>
            {
                if (ReferenceEquals(sender, this) || ShownBoard is not { } board) return;
                var comp = board.Components.FirstOrDefault(x => CrossProbe.IsSelected(x.PartUid, x.RefDes));
                if (comp != null) View3D.Highlight(comp.RefDes);   // [crossprobe] picked in the circuit or the Montaj: framed on the 3D board
                if (comp == null || ReferenceEquals(Canvas.SelectedComponent, comp)) return;
                if (!IsVisible) _revealCross = true;   // shown later: brought into view then
                _crossSelecting = true;
                try
                {
                    Canvas.Select(comp);
                }
                finally
                {
                    _crossSelecting = false;
                }
            };
            Canvas.BeforeEdit += (_, _) => W.BeginChange();
            Canvas.EditCancelled += (_, _) => W.CancelChange();
            Canvas.BoardEdited += (_, msg) => AfterEdit(msg);
            Canvas.Deleted += (_, msg) => W.OfferUndo(msg);   // [ui-geri-al]
            Canvas.RouteFinished += OnRouteFinished;
            Canvas.ZoneDrawn += OnZoneDrawn;
            Canvas.OutlineDrawn += OnOutlineDrawn;
            Canvas.TextRequested += OnTextRequested;
            Canvas.EditRequested += (_, item) => EditItem(item);
            Canvas.UndoRequested += (_, _) => W.Undo();
            Canvas.RedoRequested += (_, _) => W.Redo();
            Canvas.ToolChanged += (_, _) => SyncTools();
            InitToolGroups();   // [flyout] Pages/PcbPage.Tools.cs
            InitSelectionBar();   // [secim-cubugu]
            foreach (var box in new[] { GridToggle, Angle45Toggle }) box.Style = (Style)FindResource("Switch");
            GridToggle.Click += OnHeadsGrid;
            Angle45Toggle.Click += OnHeads45;
            Canvas.Hint += (_, text) => HintText.Text = text;
            Canvas.CursorMoved += (_, _) => UpdateCursorText();
            Canvas.ActiveLayerChanged += (_, _) => SyncActiveLayer();
            Canvas.HighlightChanged += (_, _) => UpdateLayersPanel();
            Canvas.RefillRequested += (_, _) => OnFillZones(this, new RoutedEventArgs());
            Canvas.UnfillRequested += (_, _) =>
            {
                var b = Board;
                if (b.Zones.Count == 0) return;
                Edit("Dolgular boşaltıldı", () => b.Zones.ForEach(z => z.ClearFill()));
            };
            Canvas.HelpRequested += (_, _) => ToggleHelp();
            Canvas.GoPlaces = c => W.Schematic.FindPart(c.RefDes) is { } part && W.Library.Find(part.PartId)?.Symbol == RobotTwin.CoreSim.Design.SymbolKind.Board ? new[] { "schematic", "code", "assembly" } : new[] { "schematic", "assembly" };
            Canvas.GoRequested += (c, page) =>
            {
                if (Owner is not MainWindow main) return;
                if (page == "schematic") main.ShowPartInSchematic(c.RefDes);
                else if (page == "code") main.ShowPartCode(c.RefDes);
                else main.ShowPartInAssembly(c.PartUid, c.RefDes);
            };
            Canvas.ChangeFootprintRequested += (_, comp) => PickFootprint(comp);
            Canvas.EditFootprintRequested += (_, comp) => OpenFootprintEditor(comp);
            Canvas.DeleteComponentsRequested += (_, parts) => DeleteParts(parts);
            Canvas.RevertRequested += (_, _) => W.Undo();
            Canvas.GridChanged += (_, _) =>
            {
                UpdatePanel();
                UpdateCursorText();
            };
            Canvas.DuplicateComponents = DuplicateParts;
            Shell.PickList.Attach(AddPartSearch, AddPartList, PickAddPart);
            PreviewKeyDown += (_, e) =>
            {
                if (HelpOverlay.Visibility == Visibility.Visible && e.Key == Key.Escape)
                {
                    HelpOverlay.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                }
                else if (OnDrcKey(e))
                {
                    e.Handled = true;   // [drc-policy] F8 / Shift+F8: next / previous marker
                }
                else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    OnHeadsFind(this, new RoutedEventArgs());   // [headsup] KiCad's Find
                    e.Handled = true;
                }
            };
            _fillTimer.Tick += (_, _) => AutoFill();
            W.DocumentReplaced += (_, _) =>
            {
                ClearDrc();
                if (IsVisible) OnShown();
            };
            W.DocumentChanged += (_, _) =>
            {
                UndoButton.IsEnabled = W.CanUndo;   // [bars]
                RedoButton.IsEnabled = W.CanRedo;
                UndoTips.Set(UndoButton, RedoButton, W);   // [u13] what each would do
                // Undo/redo replace the board object.
                if (!ReferenceEquals(Canvas.Board, ShownBoard) && ShownBoard != null && Canvas.Board != null)
                {
                    ClearDrc();
                    Canvas.Board = ShownBoard;
                    UpdatePanel();
                }
            };
            SizeChanged += (_, _) => ApplyLayout();
            Loaded += (_, _) => ApplyLayout();
            HintText.Text = Canvas.ToolHint();
            SyncTools();
        }

        private Window? Owner => Window.GetWindow(this);

        // ================================================================ [dock-min] movable panels

        private DockManager? _dock;

        /// <summary>[workspaces] The page's panels; null before the page is built.</summary>
        public DockManager? Panels => _dock;

        /// <summary>The properties panel (board, layers, nets, DRC) docks left or right, minimizes to a strip or tears off into its own window.</summary>
        private void InitDock()
        {
            _dock = new DockManager("pcb", this, PageRoot, ContentGrid, 1, 5, DockTabs, DockHost, BottomArea, DockRow, DockLineRow);
            _dock.Add(new DockItem("properties", "Özellikler", SidePanel, DockPlace.Right));
            _dock.Changed += () => PanelToggle.IsChecked = _dock.PlaceOf("properties") != DockPlace.Hidden && !_dock.Collapsed && !_dock.IsMinimized(_dock.PlaceOf("properties"));
            _dock.Start();
        }

        // ================================================================ editing plumbing

        /// <summary>[bos-kart] The board is somebody's work from the first edit on (undone, it is as it was made again).</summary>
        private void Touched()
        {
            if (W.Schematic.Board is { Untouched: true } board) board.Untouched = false;
        }

        private void AfterEdit(string message)
        {
            Touched();
            W.CommitChange(message);
            ClearDrc();
            ScheduleFill();
            UpdatePanel();
        }

        /// <summary>Records an edit made by the page (dialogs, panel fields) as one undo step.</summary>
        private void Edit(string message, Action change)
        {
            W.Edit(message, () =>   // [siniflar] the one edit helper
            {
                change();
                Touched();
                Canvas.Refresh();
            });
            ClearDrc();
            ScheduleFill();
            UpdatePanel();
        }

        private void ScheduleFill()
        {
            if (!_autoFill || Board.Zones.Count == 0) return;
            _fillTimer.Stop();
            _fillTimer.Start();
        }

        private void AutoFill()
        {
            _fillTimer.Stop();
            var board = Board;
            if (board.Zones.Count == 0) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int n = ZoneFiller.RefillOutdated(board);
            if (n == 0) return;
            W.MarkBoardChanged($"{n} dolgu yeniden dolduruldu ({watch.ElapsedMilliseconds} ms)");
            Canvas.Refresh();
            UpdatePanel();
        }

        // ================================================================ add part

        /// <summary>Places a library part straight onto the PCB (it is added to the schematic too).</summary>
        private void OnAddPart(object sender, RoutedEventArgs e)
        {
            AddPartPopup.IsOpen = true;
            AddPartSearch.Text = string.Empty;
            FilterAddPart();
            AddPartSearch.Focus();
        }

        private void OnAddPartSearch(object sender, TextChangedEventArgs e) => FilterAddPart();

        private void FilterAddPart()
        {
            var tokens = RobotWin.Studio.Shell.Lang.Fold(AddPartSearch.Text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            AddPartList.ItemsSource = W.Library.Presets
                .Where(p => W.Library.Find(p.PartId) is { } d && !string.IsNullOrEmpty(d.Footprint) && d.Symbol != SymbolKind.Ground)
                .Where(p => tokens.Length == 0 || RobotWin.Studio.Shell.Lang.Searchable(p.Name, p.Id, p.Category) is var hay && tokens.All(t => hay.Contains(t)))
                .Take(200)
                .Select(p => new ComboBoxItem { Content = p.Name + "  ·  " + p.Category, Tag = p.Id })
                .ToList();
        }

        private void OnAddPartPick(object sender, MouseButtonEventArgs e) => PickAddPart();

        private void PickAddPart()
        {
            if (AddPartList.SelectedItem is not ComboBoxItem item) return;
            AddPartPopup.IsOpen = false;
            string preset = (string)item.Tag;
            var board = Board;
            W.BeginChange();
            double x = W.Schematic.Parts.Count == 0 ? 0 : W.Schematic.Parts.Max(p => p.Position.X) + 14;
            var part = W.Schematic.AddPart(W.Library, preset, new GridPoint(x, 0));
            BoardDocument.Synchronize(W.Schematic, W.Library, board);
            var comp = board.Find(part.RefDes);
            if (comp != null)
            {
                comp.X = Math.Round(board.Width / 2 / 0.635) * 0.635;
                comp.Y = Math.Round(board.Height / 2 / 0.635) * 0.635;
            }

            Canvas.Board = board;
            AfterEdit($"{part.RefDes} karta eklendi (şemaya da eklendi)");
            Canvas.Select(comp);
            Canvas.Focus();
        }

        // ================================================================ footprints

        private void OnFootprintEditor(object sender, RoutedEventArgs e)
        {
            if (Canvas.SelectedComponent is { } comp) OpenFootprintEditor(comp);
            else OpenFootprintEditor(null);
        }

        /// <summary>Opens the footprint editor; with a part, the saved footprint can be assigned to it.</summary>
        private void OpenFootprintEditor(BoardComponent? comp)
        {
            var source = comp != null ? FootprintLibrary.Get(comp.FootprintId) : null;
            var editor = new FootprintEditorWindow(source, comp?.RefDes) { Owner = Owner };
            if (editor.ShowDialog() != true || editor.Saved == null) return;
            UserLibrary.SaveFootprint(editor.Saved);
            W.Status = $"'{editor.Saved.Id}' footprint'i kullanıcı kütüphanesine kaydedildi";
            if (comp != null && editor.AssignToPart) AssignFootprint(comp, editor.Saved.Id);
            else
            {
                Canvas.Refresh();
                UpdatePanel();
            }
        }

        /// <summary>Gives a part another footprint (stored on the schematic part, so it survives re-sync).</summary>
        private void AssignFootprint(BoardComponent comp, string footprintId, IReadOnlyList<BoardComponent>? also = null)
        {
            var fp = FootprintLibrary.Get(footprintId);
            var part = W.Schematic.FindPart(comp.RefDes);
            if (fp == null || part == null) return;
            var def = W.Library.Find(part.PartId);
            if (def != null)
            {
                var parameters = W.Schematic.ResolveParameters(W.Library, part);
                var missing = def.Pins.Select(p => def.ResolvePad(p, parameters)).Where(p => fp.FindPad(p) == null).Distinct().ToList();
                if (missing.Count > 0)
                {
                    int answer = Dialog.Show(Owner!, "Pedler uyuşmuyor",
                        $"{footprintId} footprint'inde şu pinlerin pedi yok: {string.Join(", ", missing)}. Bu pinlerin bağlantıları kartta görünmez. Yine de atansın mı?", "Ata", "Vazgeç");
                    if (answer != 0) return;
                }
            }

            var board = Board;
            var parts = (also ?? Array.Empty<BoardComponent>()).Where(c => c != comp && MissingPads(c, footprintId) is { Count: 0 }).Select(c => W.Schematic.FindPart(c.RefDes)).Append(part).OfType<SchematicPart>().ToList();
            Edit(parts.Count == 1 ? $"{comp.RefDes} footprint'i {footprintId} oldu" : $"{parts.Count} parçanın footprint'i {footprintId} oldu", () =>
            {
                foreach (var p in parts) p.Parameters["footprint"] = footprintId;
                BoardDocument.Synchronize(W.Schematic, W.Library, board);
            });
            if (parts.Count == 1) Canvas.Select(board.Find(comp.RefDes));
        }

        // ================================================================ 3D

        private void OnToggle3D(object sender, RoutedEventArgs e) => Show3D(View3DToggle.IsChecked == true);

        /// <summary>Switches between the 2D editor and the 3D board view (rebuilt from the current layout).</summary>
        public void Show3D(bool on)
        {
            View3DToggle.IsChecked = on;
            if (on) View3D.Build(Board, W.Schematic, W.Library);
            View3D.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Canvas.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            StatusBar.Visibility = Canvas.Visibility;
        }

        private void OnDrcPick(object sender, SelectionChangedEventArgs e)
        {
            if (DrcList.SelectedItem is not DrcItem item) return;
            var v = item.Violation;
            Show3D(false);
            if (v.Layer.HasValue && Board.HasLayer(v.Layer.Value)) Canvas.ActiveLayer = v.Layer.Value;
            Canvas.FocusedViolation = v;
            Canvas.ZoomTo(v.X, v.Y);
            HintText.Text = $"{v.Rule}: {v.Message}";
        }

        // ================================================================ side panel

        private void UpdatePanel()
        {
            var board = Board;
            if (ActiveLayerBox.Items.Count != board.LayerCount) RebuildLayerBox();
            UpdateBoardPanel(board);
            UpdateLayersPanel();
            UpdateClassesPanel(board);
            UpdateDrcPanel(board);
            UpdateSelection();
        }

        private StackPanel? _selectionHost;

        /// <summary>[b60-pencere-duzeni] The board's parts, tracks and vias are counted anew: the status line says them too.</summary>
        public event EventHandler? BoardCounted;

        private void UpdateBoardPanel(BoardDocument board)
        {
            BoardPanel.Children.Clear();
            BoardCounted?.Invoke(this, EventArgs.Empty);
            BoardPanel.Children.Add(Overline("Seçim", 8));
            _selectionHost = new StackPanel();
            BoardPanel.Children.Add(_selectionHost);

            BoardPanel.Children.Add(Overline("Kart"));
            BoardPanel.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("Bakır katman", board.LayerCount.ToString(CultureInfo.CurrentCulture)), ("Kalınlık", $"{board.Stackup.Thickness:0.##} mm"),
                ("Dış bakır", $"{BoardStackup.UmToOz(board.Rules.CopperThicknessUm):0.#} oz"), ("Kör/gömülü via", board.Stackup.AllowBlindBuriedVias ? "izinli" : null)));
            BoardPanel.Children.Add(Buttons(Button("Kart ayarları…", OnBoardSetup), Button("İstatistikler…", OnStatistics, tip: "Parçalar")));
            bool polygon = board.Outline.Count >= 3;
            if (!polygon)
            {
                var size = new Grid { Margin = new Thickness(0, 4, 0, 6) };
                size.ColumnDefinitions.Add(new ColumnDefinition());
                size.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                size.ColumnDefinitions.Add(new ColumnDefinition());
                var wPanel = new StackPanel();
                wPanel.Children.Add(Caption("Genişlik (mm)"));
                wPanel.Children.Add(Number(board.Width, v => Edit($"Kart genişliği {Fmt(v)} mm", () => board.Width = v), 10, 500));
                var hPanel = new StackPanel();
                hPanel.Children.Add(Caption("Yükseklik (mm)"));
                hPanel.Children.Add(Number(board.Height, v => Edit($"Kart yüksekliği {Fmt(v)} mm", () => board.Height = v), 10, 500));
                Grid.SetColumn(hPanel, 2);
                size.Children.Add(wPanel);
                size.Children.Add(hPanel);
                BoardPanel.Children.Add(size);
                BoardPanel.Children.Add(Row("Köşe yarıçapı (mm)", Number(board.CornerRadius, v => Edit("Köşe yarıçapı değişti", () => board.CornerRadius = v), 0, 50, true)));
            }
            else
            {
                BoardPanel.Children.Add(Caption($"Çokgen kenar: {board.Outline.Count} köşe, {board.Width:0.##}×{board.Height:0.##} mm", 2));
                BoardPanel.Children.Add(Row("Tüm köşe yarıçapları (mm)", Number(board.Outline.Max(p => p.Radius), v => Edit("Kenar köşe yarıçapı değişti", () => board.Outline.ForEach(p => p.Radius = v)), 0, 50, true)));
                BoardPanel.Children.Add(Buttons(Button("Dikdörtgene dön", (_, _) => Edit("Dikdörtgen kart kenarı", () => board.Outline.Clear()))));
            }

            // Ready outlines on the current width × height (then drag their corners, or draw your own with the edge tool).
            BoardPanel.Children.Add(Caption("Hazır kart şekli", 8));
            void Shape(string name, Func<double, double, List<OutlinePoint>> make) =>
                Edit("Kart şekli: " + name, () => board.Outline = make(board.Width, board.Height));
            BoardPanel.Children.Add(Buttons(
                Button("Pah kırık köşe", (_, _) => Shape("pah kırık köşe", (w, h) =>
                {
                    double c = Math.Min(w, h) * 0.15;
                    return new List<OutlinePoint> { new(c, 0), new(w - c, 0), new(w, c), new(w, h - c), new(w - c, h), new(c, h), new(0, h - c), new(0, c) };
                })),
                Button("Daire / oval", (_, _) => Shape("daire / oval", (w, h) =>
                {
                    double r = Math.Min(w, h) / 2 - 0.01;
                    return new List<OutlinePoint> { new(0, 0, r), new(w, 0, r), new(w, h, r), new(0, h, r) };
                })),
                Button("Altıgen", (_, _) => Shape("altıgen", (w, h) =>
                    new List<OutlinePoint> { new(w * 0.25, 0), new(w * 0.75, 0), new(w, h / 2), new(w * 0.75, h), new(w * 0.25, h), new(0, h / 2) }))));
            BoardPanel.Children.Add(Buttons(
                Button("Kenarda çentik (konnektör / servo)", (_, _) => Shape("çentikli", (w, h) =>
                {
                    double nw = w / 3, nd = h / 4, x0 = (w - nw) / 2;
                    return new List<OutlinePoint> { new(0, 0), new(w, 0), new(w, h), new(x0 + nw, h, 1), new(x0 + nw, h - nd, 1), new(x0, h - nd, 1), new(x0, h, 1), new(0, h) };
                })),
                Button("L şekli", (_, _) => Shape("L", (w, h) =>
                    new List<OutlinePoint> { new(0, 0), new(w * 0.45, 0), new(w * 0.45, h * 0.55), new(w, h * 0.55), new(w, h), new(0, h) }))));
            BoardPanel.Children.Add(Row("Yeni kenar köşe yarıçapı (mm)", Number(Canvas.OutlineCornerRadius, v => Canvas.OutlineCornerRadius = v, 0, 50, true), tip: null));
            BoardPanel.Children.Add(Row("Montaj deliği Ø (mm)", Number(Canvas.HoleDrill, v => Canvas.HoleDrill = v, 0.3, 20)));
            BoardPanel.Children.Add(Row("Delik pedi Ø (mm)", Number(Canvas.HolePad, v => Canvas.HolePad = v, 0, 30, true)));

            BoardPanel.Children.Add(Overline("Izgara ve birim"));
            var units = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            ToggleButton? mm = null, mil = null;
            mm = Chip("mm", !Canvas.UseMil, (_, _) => { Canvas.UseMil = false; mil!.IsChecked = false; mm!.IsChecked = true; Canvas.InvalidateVisual(); UpdateCursorText(); });
            mil = Chip("mil", Canvas.UseMil, (_, _) => { Canvas.UseMil = true; mm.IsChecked = false; mil!.IsChecked = true; Canvas.InvalidateVisual(); UpdateCursorText(); });
            units.Children.Add(mm);
            units.Children.Add(mil);
            BoardPanel.Children.Add(units);
            var grids = new (double Mm, string Label)[]
            {
                (0.1, "0.1 mm"), (0.127, "5 mil"), (0.25, "0.25 mm"), (0.254, "10 mil"), (0.5, "0.5 mm"), (0.635, "25 mil"),
                (1.0, "1 mm"), (1.27, "50 mil"), (2.54, "100 mil")
            };
            double currentGrid = grids.Select(g => g.Mm).OrderBy(g => Math.Abs(g - Canvas.GridSize)).First();
            BoardPanel.Children.Add(Row("Yakalama ızgarası", Combo(grids.Select(g => g.Mm), currentGrid, v => { Canvas.GridSize = v; Canvas.InvalidateVisual(); UpdateCursorText(); }, v => grids.First(g => g.Mm == v).Label), 130));

            // [magnet] KiCad's Magnetic items: before the grid, the pointer goes to what is near it
            var modes = new[] { MagnetMode.Never, MagnetMode.Creating, MagnetMode.Always };
            string ModeName(MagnetMode m) => Lang.T(m switch { MagnetMode.Never => "Hiç", MagnetMode.Creating => "Çizerken", _ => "Her zaman" });
            void SaveMagnet()
            {
                AppSettings.Current.PcbMagnetPads = Canvas.MagnetPads.ToString();
                AppSettings.Current.PcbMagnetTracks = Canvas.MagnetTracks.ToString();
                AppSettings.Current.PcbMagnetGraphics = Canvas.MagnetGraphics;
                AppSettings.Current.Save();
            }

            // 130 px: "While drawing" did not fit in 110 ("While drawir")
            BoardPanel.Children.Add(Row("Pedlere yakala", Combo(modes, Canvas.MagnetPads, m => { Canvas.MagnetPads = m; SaveMagnet(); }, ModeName), 130));
            BoardPanel.Children.Add(Row("Yollara yakala", Combo(modes, Canvas.MagnetTracks, m => { Canvas.MagnetTracks = m; SaveMagnet(); }, ModeName), 130));
            BoardPanel.Children.Add(Switch("Çizimlere ve kart kenarına yakala", Canvas.MagnetGraphics, v => { Canvas.MagnetGraphics = v; SaveMagnet(); }));

            BoardPanel.Children.Add(Overline("Özet"));
            var conn = BoardConnectivity.Build(board);
            int unrouted = conn.Unrouted().Count;
            void Stat(string label, string value)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var v = new TextBlock { Text = value, Style = S("Text.Mono"), HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 };
                DockPanel.SetDock(v, Dock.Right);
                row.Children.Add(v);
                row.Children.Add(new TextBlock { Text = label, Style = S("Text.Body") });
                BoardPanel.Children.Add(row);
            }

            Stat("Bileşen sayısı", board.Components.Count.ToString(CultureInfo.InvariantCulture));
            Stat("Hat sayısı", $"{board.NetNames().Count()} ({unrouted} bağlanmamış)");
            Stat("Ratsnest", conn.Ratsnest().Count.ToString(CultureInfo.InvariantCulture));
            Stat("Yol uzunluğu", $"{board.Tracks.Sum(t => t.Length):0} mm");
            Stat("Via sayısı", $"{board.Vias.Count}{(board.Vias.Any(v => !v.IsThrough(board.LayerCount)) ? $" ({board.Vias.Count(v => !v.IsThrough(board.LayerCount))} kör/gömülü)" : string.Empty)}");
            Stat("Dolgu sayısı", $"{board.Zones.Count}{(board.Zones.Any(z => ZoneFiller.IsOutdated(board, z)) ? " (güncel değil)" : string.Empty)}");
            Stat("Montaj deliği sayısı", board.MountingHoles.Count.ToString(CultureInfo.InvariantCulture));

            BoardPanel.Children.Add(Overline("Üretim kuralları (en az)"));
            var r = board.Rules;
            BoardPanel.Children.Add(Row("Yol genişliği (mm)", Number(r.MinTrackWidth, v => Edit("Kural: en az yol", () => r.MinTrackWidth = v), 0.05, 5)));
            BoardPanel.Children.Add(Row("Delik (mm)", Number(r.MinDrill, v => Edit("Kural: en az delik", () => r.MinDrill = v), 0.05, 6)));
            BoardPanel.Children.Add(Row("Halka (mm)", Number(r.MinAnnularRing, v => Edit("Kural: halka", () => r.MinAnnularRing = v), 0, 2, true)));
            BoardPanel.Children.Add(Row("Delik-delik (mm)", Number(r.MinHoleToHole, v => Edit("Kural: delik-delik", () => r.MinHoleToHole = v), 0, 5, true)));
            BoardPanel.Children.Add(Row("Kart kenarına (mm)", Number(r.EdgeClearance, v => Edit("Kural: kenar boşluğu", () => r.EdgeClearance = v), 0, 10, true)));
            BoardPanel.Children.Add(Row("Dış bakır (µm)", Number(r.CopperThicknessUm, v => Edit("Bakır kalınlığı", () => r.CopperThicknessUm = v), 5, 210)));
            var power = board.FindClass(NetClass.PowerName) ?? board.DefaultClass;
            BoardPanel.Children.Add(Caption($"{power.TrackWidth} mm ({power.Name}) dış yol ≈ {board.CurrentCapacity(power.TrackWidth):0.0} A, iç katmanda ≈ {board.CurrentCapacity(power.TrackWidth, CopperLayer.In1):0.0} A taşır (IPC-2221, ΔT {r.AllowedTempRiseC} °C).", 4));
        }

        private void UpdateSelection()
        {
            var host = _selectionHost;
            if (host == null) return;
            host.Children.Clear();
            _liveText = null;
            var board = Board;
            if (Canvas.SelectionItems.Count > 1)
            {
                var kinds = Canvas.SelectionItems.GroupBy(o => o switch
                {
                    BoardComponent => "parça",
                    Track => "yol parçası",
                    Via => "via",
                    Zone => "dolgu",
                    BoardText => "yazı",
                    MountingHole => "delik",
                    BoardDimension => "ölçü",
                    _ => "öğe"
                }).Select(g => $"{g.Count()} {g.Key}");
                host.Children.Add(new TextBlock { Text = $"{Canvas.SelectionItems.Count} öğe seçili", Style = S("Text.Subtitle") });
                host.Children.Add(Caption(string.Join(" · ", kinds), 2));
                host.Children.Add(Buttons(
                    Button("Taşı (M)", (_, _) => Canvas.BeginMoveSelection()),
                    Button("Kopyala", (_, _) => Canvas.CopySelection()),
                    Button("Çoğalt", (_, _) => Canvas.Duplicate()),
                    Button("Sil", (_, _) => Canvas.DeleteSelection())));
                host.Children.Add(Tip("M: taşı · G: yollarla sürükle · R: döndür · F: çevir · oklar: kaydır · sağ tık: menü", 2));
                return;
            }

            switch (Canvas.Selected)
            {
                case BoardComponent c:
                {
                    var fp = FootprintLibrary.Get(c.FootprintId);
                    host.Children.Add(new TextBlock { Text = $"{c.RefDes} · {c.Value}", Style = S("Text.Subtitle") });
                    host.Children.Add(Caption(fp?.Description ?? c.FootprintId, 2));
                    host.Children.Add(new TextBlock { Text = $"x {c.X:0.00}  y {c.Y:0.00} mm  {c.Rotation}°  {(c.Side == CopperLayer.Top ? "üst" : "alt")} yüz{(c.Locked ? "  · kilitli" : string.Empty)}", Style = S("Text.Mono"), Margin = new Thickness(0, 4, 0, 6) });
                    LiveRows(host, c);   // [crossprobe] while it runs: current, temperature, closest rating, pad voltages
                    var ids = FootprintLibrary.AllIds.ToList();
                    if (!ids.Contains(c.FootprintId, StringComparer.OrdinalIgnoreCase)) ids.Insert(0, c.FootprintId);
                    host.Children.Add(Row("Footprint", Combo(ids, ids.First(i => string.Equals(i, c.FootprintId, StringComparison.OrdinalIgnoreCase)), id =>
                    {
                        if (!string.Equals(id, c.FootprintId, StringComparison.OrdinalIgnoreCase)) Dispatcher.BeginInvoke(new Action(() => AssignFootprint(c, id)));
                    }), 150));
                    host.Children.Add(Buttons(Button("Footprint'i düzenle…", (_, _) => OpenFootprintEditor(c), tip: null)));
                    foreach (var kv in c.PadNets.OrderBy(k => k.Key, StringComparer.Ordinal).Take(24))
                    {
                        host.Children.Add(Caption($"ped {kv.Key} → {kv.Value}  ({board.ClassNameFor(kv.Value)})", 0));
                    }

                    break;
                }

                case Track t:
                {
                    host.Children.Add(new TextBlock { Text = $"Yol · {t.Net}", Style = S("Text.Subtitle") });
                    host.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("Katman", PcbLayers.DisplayName(t.Layer)), ("Uzunluk", Canvas.Length(t.Length)), ("Sınıf", board.ClassNameFor(t.Net)),
                        ("Akım kapasitesi", $"{board.CurrentCapacity(t.Width, t.Layer):0.0} A"), ("Empedans", $"{Impedance.OfTrack(board, t.Layer, t.Width).Z0:0} Ω")));
                    host.Children.Add(Row("Genişlik (mm)", Number(t.Width, v => Edit($"{t.Net} yol genişliği {Fmt(v)} mm", () => t.Width = v), 0.05, 10)));
                    host.Children.Add(Row("Katman", Combo(board.CopperLayers(), t.Layer, l => Edit($"{t.Net} yolu {PcbLayers.DisplayName(l)} katmanına", () => t.Layer = l), PcbLayers.DisplayName), 130));
                    host.Children.Add(Buttons(
                        Button("Hattı vurgula", (_, _) => Canvas.SetHighlight(t.Net)),
                        Button("Sil", (_, _) => Canvas.DeleteSelection())));
                    host.Children.Add(Tip("Sürükleyerek kaydırın (komşu parçalar uzar), U: tüm yolu seç.", 2));
                    break;
                }

                case Via v:
                {
                    var span = v.Span(board.LayerCount);
                    host.Children.Add(new TextBlock { Text = $"Via · {v.Net}", Style = S("Text.Subtitle") });
                    host.Children.Add(Caption($"{(v.IsThrough(board.LayerCount) ? "Geçişli" : "Kör/gömülü")} · {PcbLayers.KiCadName(span.From)} → {PcbLayers.KiCadName(span.To)}", 2));
                    host.Children.Add(Row("Çap (mm)", Number(v.Diameter, d => Edit("Via çapı", () => v.Diameter = d), 0.1, 10)));
                    host.Children.Add(Row("Delik (mm)", Number(v.Drill, d => Edit("Via deliği", () => v.Drill = d), 0.05, 10)));
                    host.Children.Add(Buttons(Button("Sil", (_, _) => Canvas.DeleteSelection())));
                    break;
                }

                case Zone z:
                {
                    host.Children.Add(new TextBlock { Text = $"Dolgu · {z.Net}", Style = S("Text.Subtitle") });
                    string state = !z.IsFilled ? "doldurulmadı" : ZoneFiller.IsOutdated(board, z) ? "güncel değil" : $"{z.FilledRegions.Count} ada, {z.FilledRegions.Sum(rg => rg.Area):0} mm²";
                    host.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("Katman", PcbLayers.DisplayName(z.Layer)), ("Öncelik", z.Priority.ToString(CultureInfo.InvariantCulture)), ("Durum", state)));
                    host.Children.Add(Buttons(
                        Button("Özellikler…", (_, _) => EditItem(z), true),
                        Button("Doldur", (_, _) => Edit($"{z.Net} dolgusu dolduruldu", () => ZoneFiller.FillAll(board))),
                        Button("Sil", (_, _) => Canvas.DeleteSelection())));
                    break;
                }

                case MountingHole h:
                    host.Children.Add(new TextBlock { Text = h.Plated ? "Kaplamalı montaj deliği" : "Montaj deliği (NPTH)", Style = S("Text.Subtitle") });
                    host.Children.Add(Row("Delik Ø (mm)", Number(h.Drill, d => Edit("Delik çapı", () => h.Drill = d), 0.3, 20)));
                    host.Children.Add(Row("Ped Ø", Number(h.PadDiameter, d => Edit("Delik pedi", () => h.PadDiameter = d), 0, 30, true)));
                    host.Children.Add(Row("Hat", Text(h.Net, n => Edit("Delik hattı", () => h.Net = n.Trim())), 120));
                    host.Children.Add(Buttons(Button("Sil", (_, _) => Canvas.DeleteSelection())));
                    break;
                case BoardText x:
                    host.Children.Add(new TextBlock { Text = $"Yazı · {x.Text}", Style = S("Text.Subtitle") });
                    host.Children.Add(Buttons(Button("Özellikler…", (_, _) => EditItem(x), true), Button("Sil", (_, _) => Canvas.DeleteSelection())));
                    break;
                case BoardDimension d:
                    host.Children.Add(new TextBlock { Text = $"{Shell.Lang.T(DimensionKindName(d.Kind))} · {d.Label(Canvas.UseMil)}", Style = S("Text.Subtitle") });
                    if (d.Kind != DimensionKind.Center)   // [dims] a leader's note, or a value written instead of the measured one (KiCad's override)
                    {
                        var note = new TextBox { Text = d.Text ?? string.Empty, ToolTip = Shell.Lang.T(d.Kind == DimensionKind.Leader ? "Kılavuzun notu" : "Boşsa ölçülen değer yazılır") };
                        note.LostFocus += (_, _) =>
                        {
                            string t = note.Text.Trim();
                            if (t == (d.Text ?? string.Empty)) return;
                            Edit("Ölçü yazısı", () => d.Text = t.Length == 0 ? null : t);
                        };
                        host.Children.Add(Row(d.Kind == DimensionKind.Leader ? "Not" : "Yazı", note));
                    }

                    host.Children.Add(Row("Yazı boyu (mm)", Number(d.TextSize, s => Edit("Ölçü yazısı", () => d.TextSize = s), 0.3, 10)));
                    host.Children.Add(Buttons(Button("Sil", (_, _) => Canvas.DeleteSelection())));
                    break;
                case BoardCanvas.OutlineSelection:
                    host.Children.Add(new TextBlock { Text = "Kart kenarı", Style = S("Text.Subtitle") });
                    break;
                default:
                    break;
            }
        }

        /// <summary>[presets] Shows the layers a preset names: copper by side, the legend and drawings with them.</summary>
        private string _layerPreset = "Tüm katmanlar";

        private void ApplyLayerPreset(string preset, BoardDocument board)
        {
            _layerPreset = preset;
            var stack = board.CopperLayers();
            Canvas.HiddenLayers.Clear();
            foreach (var l in stack)
            {
                bool show = preset switch
                {
                    "Üst taraf" => l == CopperLayer.Top,
                    "Alt taraf" => l == CopperLayer.Bottom,
                    "Yalnız etkin katman" => l == Canvas.ActiveLayer,
                    _ => true
                };
                if (!show) Canvas.HiddenLayers.Add(l);
            }

            bool copperOnly = preset is "Yalnız bakır" or "Yalnız etkin katman";
            Canvas.ShowSilk = !copperOnly;
            Canvas.ShowDrawings = !copperOnly;
            Canvas.ShowZones = true;
            if (preset == "Üst taraf" && stack.Contains(CopperLayer.Top)) Canvas.ActiveLayer = CopperLayer.Top;
            if (preset == "Alt taraf" && stack.Contains(CopperLayer.Bottom)) Canvas.ActiveLayer = CopperLayer.Bottom;
            Canvas.InvalidateVisual();
            W.Status = Shell.Lang.T("Görünüm: " + preset);
            Dispatcher.BeginInvoke(new Action(UpdateLayersPanel), System.Windows.Threading.DispatcherPriority.Background);   // the rows' eyes follow
        }

        private void UpdateLayersPanel()
        {
            var board = Board;
            LayersPanel.Children.Clear();
            // [presets] KiCad's layer presets: which layers are shown, in one choice
            var presets = new[] { "Tüm katmanlar", "Üst taraf", "Alt taraf", "Yalnız bakır", "Yalnız etkin katman" };
            var presetBox = Combo(presets, _layerPreset, p => ApplyLayerPreset(p, board), p => Shell.Lang.T(p));
            presetBox.ToolTip = Shell.Lang.T("Görünüm ön ayarı");
            LayersPanel.Children.Add(Row("Ön ayar", presetBox, 150));
            ViewportsSection(board);   // [viewports] Pages/PcbPage.Viewports.cs
            LayersPanel.Children.Add(Overline("Bakır katmanları", 8));
            foreach (var layer in board.CopperLayers())
            {
                var l = layer;
                bool active = l == Canvas.ActiveLayer;
                var row = new Shell.ActivatableGrid { Chosen = active, Margin = new Thickness(-6, 0, -6, 2), Cursor = Cursors.Hand };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(BoardCanvas.LayerColor(l)), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                var name = new StackPanel { Margin = new Thickness(6, 6, 0, 6) };
                name.Children.Add(new TextBlock { Text = PcbLayers.DisplayName(l) + (active ? "  · etkin" : string.Empty), Style = S("Text.Body"), Foreground = active ? B("B.Text") : B("B.TextSecondary") });
                int tracks = board.Tracks.Count(t => t.Layer == l), zones = board.Zones.Count(z => z.Layer == l);
                name.Children.Add(new TextBlock { Text = $"{PcbLayers.KiCadName(l)} · {tracks} yol{(zones > 0 ? $" · {zones} dolgu" : string.Empty)}", Style = S("Text.Caption") });
                Grid.SetColumn(name, 1);
                row.Children.Add(name);
                var eye = new CheckBox { Style = S("Switch"), IsChecked = !Canvas.HiddenLayers.Contains(l), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = "Görünür" };
                eye.Click += (_, e) =>
                {
                    if (eye.IsChecked == true) Canvas.HiddenLayers.Remove(l);
                    else if (l != Canvas.ActiveLayer) Canvas.HiddenLayers.Add(l);
                    else eye.IsChecked = true;
                    Canvas.InvalidateVisual();
                    e.Handled = true;
                };
                Grid.SetColumn(eye, 2);
                row.Children.Add(eye);
                row.Activate = () => Canvas.ActiveLayer = l;
                Shell.SelectedRow.Paint(row, active);
                LayersPanel.Children.Add(row);
            }

            LayersPanel.Children.Add(Tip("Satıra tıklayınca katman etkin olur; diğerleri soluk çizilir. PgUp/PgDn ile de değişir.", 4));
            LayersPanel.Children.Add(Overline("Görünüm"));
            LayersPanel.Children.Add(Switch("Serigrafi", Canvas.ShowSilk, v => { Canvas.ShowSilk = v; Canvas.InvalidateVisual(); }));
            LayersPanel.Children.Add(Switch("Ratsnest", Canvas.ShowRatsnest, v => { Canvas.ShowRatsnest = v; Canvas.InvalidateVisual(); }));
            LayersPanel.Children.Add(Switch("Kilitleri geçersiz kıl", Canvas.OverrideLocks, v =>   // [locks] KiCad's Override locks
            {
                Canvas.OverrideLocks = v;
                AppSettings.Current.PcbOverrideLocks = v;
                AppSettings.Current.Save();
            }));
            LayersPanel.Children.Add(Switch("Tam ekran artı imleç", Canvas.FullCrosshair, v =>   // [crosshair]
            {
                Canvas.FullCrosshair = v;
                AppSettings.Current.PcbFullCrosshair = v;
                AppSettings.Current.Save();
                Canvas.InvalidateVisual();
            }));
            LayersPanel.Children.Add(Switch("İmleç kutupsal (uzaklık ve açı)", AppSettings.Current.PcbPolarCursor, v =>   // [polar]
            {
                AppSettings.Current.PcbPolarCursor = v;
                AppSettings.Current.Save();
                UpdateCursorText();
            }));
            LayersPanel.Children.Add(Switch("Ratsnest eğri çizilsin", Canvas.CurvedRatsnest, v =>   // [rats-curve] KiCad's curved ratsnest
            {
                Canvas.CurvedRatsnest = v;
                AppSettings.Current.PcbCurvedRatsnest = v;
                AppSettings.Current.Save();
                Canvas.InvalidateVisual();
            }));
            LayersPanel.Children.Add(Switch("Dolgular", Canvas.ShowZones, v => { Canvas.ShowZones = v; Canvas.InvalidateVisual(); }));
            LayersPanel.Children.Add(Switch("Dolguları yalnız kenarıyla göster", Canvas.ZoneOutlines, v =>   // [zone-look] KiCad's zone display
            {
                Canvas.ZoneOutlines = v;
                AppSettings.Current.PcbZoneOutlines = v;
                AppSettings.Current.Save();
                Canvas.InvalidateVisual();
            }));
            LayersPanel.Children.Add(Switch("Çizimler ve ölçüler", Canvas.ShowDrawings, v => { Canvas.ShowDrawings = v; Canvas.InvalidateVisual(); }));
            LayersPanel.Children.Add(Switch("Ped numaraları ve hatları", Canvas.ShowPadNames, v => { Canvas.ShowPadNames = v; Canvas.InvalidateVisual(); }));
            LayersPanel.Children.Add(Switch("Yüksek kontrast (diğer katmanlar soluk)", Canvas.HighContrast, v => { Canvas.HighContrast = v; Canvas.InvalidateVisual(); }));
            HeatLayerRow();   // [d7-7] Pages/PcbPage.Live.cs
            OpacityRows();   // [opacity] KiCad's Objects tab (Pages/PcbPage.Opacity.cs)
            LayerPairRow();   // [layer-pair] KiCad's layer pair for V (Pages/PcbPage.Opacity.cs)
            if (Canvas.HighlightNet != null)
            {
                LayersPanel.Children.Add(Buttons(Button($"'{Canvas.HighlightNet}' vurgusunu kaldır", (_, _) => Canvas.SetHighlight(null))));
            }

            AddSelectionFilter();   // [select-filter]
            LayersPanel.Children.Add(Overline("Dolgu alanları"));
            foreach (var zone in ZoneFiller.FillOrder(board))
            {
                var z = zone;
                var row = new Shell.ActivatableDock { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 6) };
                var edit = new Button { Content = "Düzenle", Style = S("Btn.Ghost"), Padding = new Thickness(8, 2, 8, 2), MinHeight = 24 };
                edit.Click += (_, _) =>
                {
                    Canvas.Select(z);
                    EditItem(z);
                };
                DockPanel.SetDock(edit, Dock.Right);
                row.Children.Add(edit);
                var info = new StackPanel();
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(new Rectangle { Width = 8, Height = 8, Fill = new SolidColorBrush(BoardCanvas.LayerColor(z.Layer)), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                head.Children.Add(new TextBlock { Text = $"{z.Net}{(z.Name.Length > 0 ? " · " + z.Name : string.Empty)}", Style = S("Text.Body"), Foreground = B("B.Text") });
                info.Children.Add(head);
                string state = !z.IsFilled ? "doldurulmadı" : ZoneFiller.IsOutdated(board, z) ? "güncel değil" : $"{z.FilledRegions.Count} ada";
                info.Children.Add(new TextBlock { Text = $"{PcbLayers.DisplayName(z.Layer)} · öncelik {z.Priority} · {(z.IsWholeBoard ? "tüm kart" : "çokgen")} · {state}", Style = S("Text.Caption") });
                row.Children.Add(info);
                row.Activate = () => Canvas.Select(z);
                LayersPanel.Children.Add(row);
            }

            if (board.Zones.Count == 0) LayersPanel.Children.Add(Caption("Dolgu yok", 0));
            var buttons = new List<UIElement>
            {
                Button("+ GND (alt)", (_, _) => QuickZone(CopperLayer.Bottom)),
                Button("+ GND (üst)", (_, _) => QuickZone(CopperLayer.Top))
            };
            if (board.LayerCount >= 4) buttons.Add(Button("+ GND düzlemi (İç 1)", (_, _) => QuickZone(CopperLayer.In1)));
            if (board.Zones.Count > 0) buttons.Add(Button("Tümünü doldur", OnFillZones, true));
            LayersPanel.Children.Add(Buttons(buttons.ToArray()));
            LayersPanel.Children.Add(Switch("Düzenlemeden sonra otomatik doldur", _autoFill, v => _autoFill = v));
            FabricationSection(board);   // [ui-pcb-katman] the stackup and the fabrication outputs (Pages/PcbPage.LayerBar.cs)
            BuildLayerBar();   // [ui-pcb-katman] the canvas's own layer bar follows the panel
        }

        private static bool IsInside(DependencyObject d, DependencyObject container)
        {
            for (var x = d; x != null; x = x is Visual || x is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            {
                if (ReferenceEquals(x, container)) return true;
            }

            return false;
        }

        private void QuickZone(CopperLayer layer)
        {
            var board = Board;
            string net = board.NetNames().FirstOrDefault(n => string.Equals(n, "GND", StringComparison.OrdinalIgnoreCase)) ?? "GND";
            if (board.Zones.Any(z => z.IsWholeBoard && z.Layer == layer && string.Equals(z.Net, net, StringComparison.OrdinalIgnoreCase)))
            {
                W.Status = $"{PcbLayers.DisplayName(layer)} katmanında zaten tüm kart {net} dolgusu var";
                return;
            }

            Edit($"{PcbLayers.DisplayName(layer)} katmanına {net} dolgu eklendi", () =>
            {
                board.Zones.Add(new Zone { Net = net, Layer = layer, Name = PcbLayers.IsOuter(layer) ? string.Empty : net + " düzlemi" });
                ZoneFiller.FillAll(board);
            });
        }

        private void UpdateClassesPanel(BoardDocument board)
        {
            ClassesPanel.Children.Clear();
            ClassesPanel.Children.Add(Overline("Hat sınıfları", 8));
            ClassesPanel.Children.Add(Tip("Router, etkileşimli yol, dolgular ve DRC sınıf değerlerini kullanır. İki hat arasındaki boşluk, sınıflarından büyük olanıdır.", 0));
            foreach (var cls in board.NetClasses.ToList())
            {
                var c = cls;
                var card = new Border { BorderBrush = B("B.Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 6), Margin = new Thickness(0, 8, 0, 0) };
                var body = new StackPanel();
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                bool fixedName = c.Name == NetClass.DefaultName || c.Name == NetClass.PowerName;
                if (!fixedName)
                {
                    var del = new Button { Content = "Sil", Style = S("Btn.Ghost"), Padding = new Thickness(8, 1, 8, 1), MinHeight = 22 };
                    del.Click += (_, _) => Edit($"'{c.Name}' sınıfı silindi", () =>
                    {
                        board.NetClasses.Remove(c);
                        foreach (var k in board.NetClassAssignments.Where(kv => kv.Value == c.Name).Select(kv => kv.Key).ToList()) board.NetClassAssignments.Remove(k);
                    });
                    DockPanel.SetDock(del, Dock.Right);
                    head.Children.Add(del);
                }

                int members = board.NetNames().Count(n => board.ClassFor(n) == c);
                head.Children.Add(fixedName
                    ? (UIElement)new TextBlock { Text = $"{c.Name}  ({members} hat)", Style = S("Text.Subtitle") }
                    : Text(c.Name, v =>
                    {
                        string name = v.Trim();
                        if (name.Length == 0 || board.FindClass(name) != null) return;
                        Edit($"Sınıf adı: {name}", () =>
                        {
                            foreach (var k in board.NetClassAssignments.Where(kv => kv.Value == c.Name).Select(kv => kv.Key).ToList()) board.NetClassAssignments[k] = name;
                            c.Name = name;
                        });
                    }));
                body.Children.Add(head);
                body.Children.Add(Row("Boşluk (mm)", Number(c.Clearance, v => Edit($"{c.Name} boşluğu {Fmt(v)} mm", () => c.Clearance = v), 0.05, 10), 80));
                body.Children.Add(Row("Yol genişliği (mm)", Number(c.TrackWidth, v => Edit($"{c.Name} yol genişliği {Fmt(v)} mm", () => c.TrackWidth = v), 0.05, 10), 80));
                body.Children.Add(Row("Via Ø / delik (mm)", ViaEditor(board, c), 110));
                ClassImpedance(board, c, body);   // [impedance] Pages/PcbPage.Impedance.cs
                card.Child = body;
                ClassesPanel.Children.Add(card);
            }

            ClassesPanel.Children.Add(Buttons(Button("+ Sınıf ekle", (_, _) =>
            {
                string name = "Sınıf" + (board.NetClasses.Count + 1).ToString(CultureInfo.InvariantCulture);
                Edit($"'{name}' sınıfı eklendi", () => board.NetClasses.Add(board.DefaultClass.Clone().Also(x => x.Name = name)));
            })));

            ClassesPanel.Children.Add(Overline("Hat atamaları"));
            var names = board.NetClasses.Select(c => c.Name).ToList();
            foreach (var net in board.NetNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            {
                string n = net;
                var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                row.Children.Add(new TextBlock { Text = n, Style = S("Text.Body"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
                var swatch = NetColorSwatch(board, n);   // [net-colors] KiCad's net colour (Pages/PcbPage.NetColors.cs)
                Grid.SetColumn(swatch, 2);
                row.Children.Add(swatch);
                var hl = new Button { Style = S("Btn.Icon"), Width = 24, Height = 24, MinHeight = 24, Padding = new Thickness(0), ToolTip = "Hattı vurgula", Content = new RobotWin.Studio.Theme.Icon { Data = Res<Geometry>("I.Eye"), Size = 13 } };
                hl.Click += (_, _) => Canvas.SetHighlight(string.Equals(Canvas.HighlightNet, n, StringComparison.OrdinalIgnoreCase) ? null : n);
                Grid.SetColumn(hl, 1);
                row.Children.Add(hl);
                var combo = Combo(names, board.ClassNameFor(n), v => Edit($"{n} → {v} sınıfı", () => board.AssignClass(n, v)));
                Grid.SetColumn(combo, 3);
                row.Children.Add(combo);
                ClassesPanel.Children.Add(row);
            }

            PairsSection(board);   // [pairs]
        }

        /// <summary>
        /// [pairs] Differential pairs and length-matched groups (CoreSim Pcb/NetLengths.cs): each pair's routed lengths, their
        /// difference, how much runs side by side at its gap; each group's spread; the DRC holds the routing to them.
        /// </summary>
        private void PairsSection(BoardDocument board)
        {
            var lengths = NetLengths.Measure(board);
            static string F1(double v) => v.ToString("0.0", CultureInfo.CurrentCulture);   // lengths to a tenth of a millimetre
            string L(string net) => lengths.TryGetValue(net, out var l) ? F1(l) : "—";
            ClassesPanel.Children.Add(Overline("Fark çiftleri"));
            ClassesPanel.Children.Add(Tip("Birlikte, aynı aralıkla ve aynı uzunlukta gitmesi gereken iki hat (USB D+/D−, CAN H/L). DRC uzunluk farkını ve yan yana gidişi denetler.", 0));
            foreach (var p in board.DiffPairs.ToList())
            {
                var pair = p;
                var card = new Border { BorderBrush = B("B.Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 6), Margin = new Thickness(0, 8, 0, 0) };
                var body = new StackPanel();
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var del = new Button { Content = "Sil", Style = S("Btn.Ghost"), Padding = new Thickness(8, 1, 8, 1), MinHeight = 22 };
                del.Click += (_, _) => Edit($"{pair} çifti kaldırıldı", () => board.DiffPairs.Remove(pair));
                DockPanel.SetDock(del, Dock.Right);
                head.Children.Add(del);
                head.Children.Add(new TextBlock { Text = pair.ToString(), Style = S("Text.Subtitle") });
                body.Children.Add(head);
                var r = NetLengths.Analyze(board, pair, lengths);
                string state = r.PositiveLength > 0 && r.NegativeLength > 0
                    ? Shell.Lang.T($"{F1(r.PositiveLength)} / {F1(r.NegativeLength)} mm · fark {F1(r.Skew)} mm ({Math.Abs(LengthTuning.Delay(board, pair.Positive) - LengthTuning.Delay(board, pair.Negative)):0.#} ps) · %{r.Coupled * 100:0} yan yana")
                    : Shell.Lang.T("Henüz yollanmadı.");
                body.Children.Add(new TextBlock
                {
                    Text = state, Style = S("Text.Caption"), Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap,
                    Foreground = r.Skew > pair.MaxSkew || (r.PositiveLength > 0 && r.Coupled < 0.6) ? B("B.Warning") : B("B.TextSecondary")
                });
                body.Children.Add(Row("Aralık (mm)", Number(pair.Gap, v => Edit($"{pair} aralığı {Fmt(v)} mm", () => pair.Gap = v), 0.05, 5), 80));
                body.Children.Add(Row("En çok fark (mm)", Number(pair.MaxSkew, v => Edit($"{pair} en çok farkı {Fmt(v)} mm", () => pair.MaxSkew = v), 0.01, 100), 80));
                PairImpedance(board, pair, body);   // [impedance]
                card.Child = body;
                ClassesPanel.Children.Add(card);
            }

            ClassesPanel.Children.Add(Buttons(Button("Adlarından bul", (_, _) =>
            {
                var found = NetLengths.Detect(board).Where(d => !board.DiffPairs.Any(e => string.Equals(e.Positive, d.Positive, StringComparison.OrdinalIgnoreCase))).ToList();
                if (found.Count == 0)
                {
                    W.Status = "Adından çift olduğu anlaşılan hat yok (D+/D−, _P/_N, H/L).";
                    return;
                }

                Edit($"{found.Count} fark çifti eklendi", () => board.DiffPairs.AddRange(found));
            })));

            ClassesPanel.Children.Add(Overline("Uzunluk grupları"));
            ClassesPanel.Children.Add(Tip("Aynı anda varması gereken hatlar (paralel veri yolu, saat ve verisi): en uzunla en kısa arasındaki fark toleransı aşarsa DRC uyarır.", 0));
            foreach (var g in board.LengthGroups.ToList())
            {
                var group = g;
                var card = new Border { BorderBrush = B("B.Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 6), Margin = new Thickness(0, 8, 0, 0) };
                var body = new StackPanel();
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var del = new Button { Content = "Sil", Style = S("Btn.Ghost"), Padding = new Thickness(8, 1, 8, 1), MinHeight = 22 };
                del.Click += (_, _) => Edit($"'{group.Name}' grubu kaldırıldı", () => board.LengthGroups.Remove(group));
                DockPanel.SetDock(del, Dock.Right);
                head.Children.Add(del);
                head.Children.Add(Text(group.Name, v => Edit($"Grup adı: {v.Trim()}", () => group.Name = v.Trim())));
                body.Children.Add(head);
                var measured = group.Nets.Where(n => lengths.ContainsKey(n)).Select(n => lengths[n]).ToList();
                double spread = measured.Count >= 2 ? measured.Max() - measured.Min() : 0;
                body.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", group.Nets.Select(n => $"{n} {L(n)}")) + (measured.Count >= 2 ? Shell.Lang.T($" · fark {F1(spread)} mm") : string.Empty),
                    Style = S("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
                    Foreground = spread > group.Tolerance ? B("B.Warning") : B("B.TextSecondary")
                });
                body.Children.Add(Row("Hatlar", Text(string.Join(", ", group.Nets), v => Edit($"'{group.Name}' hatları", () =>
                {
                    group.Nets = v.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                })), 220));
                body.Children.Add(Row("Tolerans (mm)", Number(group.Tolerance, v => Edit($"'{group.Name}' toleransı {Fmt(v)} mm", () => group.Tolerance = v), 0.01, 1000), 80));
                card.Child = body;
                ClassesPanel.Children.Add(card);
            }

            ClassesPanel.Children.Add(Buttons(Button("+ Grup ekle", (_, _) =>
            {
                string name = "Grup" + (board.LengthGroups.Count + 1).ToString(CultureInfo.InvariantCulture);
                Edit($"'{name}' grubu eklendi", () => board.LengthGroups.Add(new LengthGroup { Name = name }));
            })));

            if (lengths.Count > 0)
            {
                ClassesPanel.Children.Add(Overline("Yol uzunlukları"));
                foreach (var (net, len) in lengths.OrderByDescending(kv => kv.Value).Select(kv => (kv.Key, kv.Value)))
                    ClassesPanel.Children.Add(new TextBlock { Text = $"{net}  {F1(len)} mm", Style = S("Text.Caption"), Margin = new Thickness(0, 0, 0, 2) });
            }
        }

        private UIElement ViaEditor(BoardDocument board, NetClass c)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var d = Number(c.ViaDiameter, v => Edit($"{c.Name} via çapı", () => c.ViaDiameter = v), 0.1, 10);
            var dr = Number(c.ViaDrill, v => Edit($"{c.Name} via deliği", () => c.ViaDrill = v), 0.05, 10);
            d.Padding = dr.Padding = new Thickness(4, d.Padding.Top, 2, d.Padding.Bottom);
            Grid.SetColumn(dr, 2);
            g.Children.Add(d);
            g.Children.Add(dr);
            return g;
        }

        private void UpdateDrcPanel(BoardDocument board)
        {
            int errors = _drc.Errors, warnings = _drc.Warnings;
            DrcTab.Header = errors + warnings == 0 ? "DRC" : $"DRC · {errors + warnings}";
            UpdateDrcFilters();   // [drc-policy]
            if (errors + warnings == 0)
            {
                bool routed = board.Tracks.Count > 0 && DesignRuleChecker.UnroutedNets(board).Count == 0;
                DrcSummary.Text = routed ? "Sorun bildirilmedi" : "Henüz denetlenmedi";
                DrcSummary.Foreground = B("B.TextSecondary");
            }
            else
            {
                DrcSummary.Text = $"{errors} hata, {warnings} uyarı";
                DrcSummary.Foreground = errors > 0 ? B("B.Danger") : B("B.Warning");
            }

            if (_dfm is { Nets: > 0 } dfm)   // [dfm] how much of the board a test probe reaches
                DrcSummary.Text += Shell.Lang.T($"\nTest kapsamı %{dfm.Coverage * 100:0} ({dfm.TestableNets}/{dfm.Nets} hat)");

            DrcList.ItemsSource = DrcItems();
            DrcList.Items.GroupDescriptions.Clear();   // [drc-nav] under their category's header, the most urgent first
            DrcList.Items.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(DrcItem.Category)));
            if (DrcRulesScroll.Visibility == Visibility.Visible) FillDrcRules();
            UpdateEnclosurePanel(board);   // [enclosure]
        }
    }

    internal static class PcbPageExtensions
    {
        public static T Also<T>(this T value, Action<T> action)
        {
            action(value);
            return value;
        }
    }
}
