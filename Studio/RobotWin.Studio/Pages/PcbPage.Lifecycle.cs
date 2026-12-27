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
    public partial class PcbPage
    {
        // ================================================================ board lifecycle

        private BoardDocument Board
        {
            get
            {
                if (!RobotTwin.CoreSim.Design.MultiBoard.IsMain(W.Schematic, _boardName)) return ExtraBoard();   // [cok-kart] Pages/PcbPage.Boards.cs
                return MainBoard();
            }
        }

        /// <summary>The design's own board, whichever of the project's boards is on the screen; made when it has none yet.</summary>
        private BoardDocument MainBoard()
        {
            if (W.Schematic.Board == null)
            {
                var board = BoardDocument.Synchronize(W.Schematic, W.Library);
                SizeBoardToContent(board);
                AutoPlacer.Place(board);
                board.Untouched = true;
                W.Schematic.Board = board;
            }

            return W.Schematic.Board;
        }

        /// <summary>
        /// Called when the page becomes visible: keep nets in sync with the schematic. [integrity] A change that would take
        /// laid-out work away (footprints removed or swapped, tracks and vias deleted) waits for the user's go-ahead.
        /// </summary>
        public void OnShown()
        {
            if (_boardPicker == null) BuildBoardPicker();   // [cok-kart]
            else RefreshBoardPicker();
            BringUpToDate(false);
            RevealCrossSelection();   // [crossprobe] the part picked elsewhere, in view (after any fit)
        }

        /// <summary>[integrity] The schematic's changes the board is waiting for, until the user updates it.</summary>
        private BoardChanges? _pending;

        private void BringUpToDate(bool confirmed)
        {
            var board = Board;
            int before = board.Components.Count;
            var changes = BoardSync.Preview(W.Schematic, W.Library, board);   // [integrity] what bringing it up to date does
            if (changes.Destructive && !confirmed)
            {
                _pending = changes;
                Canvas.Board = board;
                Canvas.Violations = _violations;
                UpdatePanel();
                Dispatcher.BeginInvoke(new Action(Canvas.Fit), DispatcherPriority.Loaded);
                AskToUpdate(changes);
                return;
            }

            _pending = null;
            MarkSyncButton();
            // [crossprobe] the view the user left stays: the board is fitted only when it is new here or has new parts
            bool fresh = !ReferenceEquals(Canvas.Board, board);
            BoardDocument.Synchronize(W.Schematic, W.Library, board);
            var unplaced = board.Components.Where(c => c.X == 0 && c.Y == 0).ToList();
            if (unplaced.Count > 0 && unplaced.Count < board.Components.Count)
            {
                foreach (var c in board.Components) c.Locked = !unplaced.Contains(c);
                AutoPlacer.Place(board);
                foreach (var c in board.Components) c.Locked = false;
            }

            Canvas.Board = board;
            Canvas.Violations = _violations;
            UpdatePanel();
            if (fresh || before != board.Components.Count) Dispatcher.BeginInvoke(new Action(Canvas.Fit), DispatcherPriority.Loaded);
            if (before != board.Components.Count) W.Status = $"PCB güncellendi: {board.Components.Count} bileşen";
            if (changes.Destructive) ShowChanges(changes);
        }

        /// <summary>
        /// [integrity] Laid-out work the schematic's changes took away (footprints removed or changed, tracks deleted): said
        /// over the page, with every change one click away. A part that comes back is put where it stood.
        /// </summary>
        private void ShowChanges(BoardChanges changes)
        {
            W.Status = "PCB şemaya göre güncellendi.";
            if (Window.GetWindow(this) is not MainWindow main) return;
            main.ShowNotice("PCB şemaya göre güncellendi:\n" + changes.Summary(done: true), "Ayrıntılar",
                () => Dialog.Show(main, "PCB şemaya göre güncellendi", string.Join("\n", changes.Lines(done: true)), "Tamam"));
        }

        /// <summary>
        /// [integrity] The board is left as it was, and the user is asked over the page: what updating it would take away,
        /// one click to do it (the Update button stays marked until then, its tooltip listing every change).
        /// </summary>
        private void AskToUpdate(BoardChanges changes)
        {
            MarkSyncButton();
            W.Status = "Kart güncel değil: güncellemek yerleşimden bir şeyler siler.";
            if (Window.GetWindow(this) is not MainWindow main) return;
            main.ShowNotice("Şema değişti. Kartı güncellemek şunları yapacak:\n" + changes.Summary(done: false), "Kartı güncelle",
                () => OnSync(this, new RoutedEventArgs()));
        }

        /// <summary>The Update button stands out while the board waits for the schematic's changes.</summary>
        private void MarkSyncButton()
        {
            if (_pending == null)
            {
                SyncButton.ClearValue(StyleProperty);
                SyncButton.ToolTip = "Şematikten güncelle";
                return;
            }

            SyncButton.Style = (Style)FindResource("Btn.Primary");
            SyncButton.ToolTip = "Kart güncel değil\n" + string.Join("\n", _pending.Lines(done: false));
        }

        /// <summary>Used by --snapshot: auto-routes the example and puts the editor in a representative state.</summary>
        public void AutoLayoutForSnapshot(string? fault = null)
        {
            var board = Board;
            switch (fault)
            {
                case "zones":
                case "4layer":
                case "zone-outlines":   // [zone-look]
                    board.Stackup.CopperLayers = 4;
                    board.Zones.Add(new Zone { Net = "GND", Layer = CopperLayer.In1, Name = "GND düzlemi" });
                    board.Zones.Add(new Zone { Net = "GND", Layer = CopperLayer.Bottom });
                    break;
            }

            new AutoRouter(board).Route();
            if (board.Zones.Count > 0) ZoneFiller.FillAll(board);
            Canvas.Board = board;
            SetDrc(DesignRuleChecker.Check(board));
            UpdatePanel();
            Canvas.Fit();
            switch (fault)
            {
                case "zones":
                case "4layer":
                    board.Texts.Add(new BoardText { Text = "ROBOTWIN 4L", X = 22, Y = board.Height - 4, Size = 2 });
                    board.MountingHoles.Add(new MountingHole { X = 4, Y = 4, Drill = 3.2 });
                    board.Dimensions.Add(new BoardDimension { X1 = 0, Y1 = 0, X2 = board.Width, Y2 = 0, Offset = -4 });
                    ZoneFiller.FillAll(board);
                    Canvas.ActiveLayer = CopperLayer.Bottom;
                    Canvas.Refresh();
                    UpdatePanel();
                    ShowPanel(1);
                    break;
                case "teardrops":   // [teardrop] the routed board with teardrops, zoomed onto the busiest via
                {
                    board.Teardrops.Enabled = true;
                    if (board.Zones.Count > 0) ZoneFiller.FillAll(board);
                    var drops = Teardrops.Of(board);
                    var at = drops.Count > 0 ? RobotTwin.CoreSim.Pcb.Polygon.Bounds(drops[drops.Count / 2].Outline) : (0, 0, board.Width, board.Height);
                    Canvas.ZoomTo((at.MinX + at.MaxX) / 2, (at.MinY + at.MaxY) / 2);
                    Canvas.ZoomBy(2.5);
                    Canvas.Refresh();
                    W.Status = $"Damla: {drops.Count} bağlantıda";
                    break;
                }

                case "clearance-res":   // [clearance-res] the two closest tracks of different nets, resolved
                {
                    (Track A, Track B, double D)? closest = null;
                    foreach (var ta in board.Tracks)
                    foreach (var tb in board.Tracks)
                    {
                        if (ReferenceEquals(ta, tb) || ta.Layer != tb.Layer || ta.Net == tb.Net) continue;
                        var rep = ClearanceResolution.Between(board, ta, tb);
                        if (rep?.Layers.Count > 0 && (closest == null || rep.Layers[0].Actual < closest.Value.D)) closest = (ta, tb, rep.Layers[0].Actual);
                    }

                    if (closest is { } pair)
                    {
                        Canvas.SetSelection(new object[] { pair.A, pair.B });
                        ShowClearanceResolution();
                    }

                    break;
                }

                case "net-colors":   // [net-colors] the supply red, ground green, one signal blue; the Hatlar tab open
                {
                    foreach (var net in board.NetNames())
                    {
                        if (net.Contains("GND", StringComparison.OrdinalIgnoreCase)) board.NetColors[net] = "#46A758";
                        else if (net.StartsWith("V", StringComparison.OrdinalIgnoreCase) || net.Contains("5V") || net.Contains("12V")) board.NetColors[net] = "#E5484D";
                    }

                    var signal = board.NetNames().FirstOrDefault(n => !board.NetColors.ContainsKey(n));
                    if (signal != null) board.NetColors[signal] = "#3E7BFA";
                    Canvas.Refresh();
                    UpdatePanel();
                    ShowPanel(2);
                    break;
                }

                case "opacity":   // [opacity] tracks at half, the Katmanlar tab scrolled to its sliders
                    Canvas.TrackOpacity = 0.5;
                    Canvas.ZoneOpacity = 0.6;
                    UpdateLayersPanel();
                    ShowPanel(1);
                    if (LayersPanel.Parent is ScrollViewer osv) Dispatcher.BeginInvoke(new Action(osv.ScrollToEnd), System.Windows.Threading.DispatcherPriority.Loaded);
                    break;

                case "zone-outlines":   // [zone-look] the 4-layer board's pours drawn by their edges
                    ZoneFiller.FillAll(board);
                    Canvas.ActiveLayer = CopperLayer.Bottom;
                    Canvas.ZoneOutlines = true;
                    Canvas.Refresh();
                    break;

                case "dims":   // [dims] one of each kind: aligned across the top, orthogonal down the side, a mounting hole's radius and centre, a leader
                {
                    board.MountingHoles.Add(new MountingHole { X = 5, Y = 5, Drill = 3.2, PadDiameter = 6 });
                    board.Dimensions.Add(new BoardDimension { X1 = 0, Y1 = 0, X2 = board.Width, Y2 = 0, Offset = -4 });
                    board.Dimensions.Add(new BoardDimension { Kind = DimensionKind.Orthogonal, Vertical = true, X1 = board.Width, Y1 = 0, X2 = board.Width, Y2 = board.Height, Offset = 5 });
                    board.Dimensions.Add(new BoardDimension { Kind = DimensionKind.Center, X1 = 5, Y1 = 5, X2 = 9, Y2 = 5 });
                    board.Dimensions.Add(new BoardDimension { Kind = DimensionKind.Radial, X1 = 5, Y1 = 5, X2 = 5 + 3 / Math.Sqrt(2), Y2 = 5 + 3 / Math.Sqrt(2), Offset = 4 });
                    board.Dimensions.Add(new BoardDimension { Kind = DimensionKind.Leader, X1 = board.Width - 6, Y1 = board.Height - 4, X2 = board.Width + 3, Y2 = board.Height + 5, Text = "M3 VİDA" });
                    Canvas.ShowDrawings = true;
                    Canvas.Refresh();
                    Canvas.SelectAll();
                    Canvas.FitSelection();
                    Canvas.Select(null);
                    break;
                }

                case "origins":   // [origins] the drill/place origin on the bottom-left mounting hole, a 2.54 mm grid run from a hole at the top
                    board.MountingHoles.Add(new MountingHole { X = 4, Y = board.Height - 4, Drill = 3.2, PadDiameter = 6 });
                    board.MountingHoles.Add(new MountingHole { X = 4, Y = 4, Drill = 3.2, PadDiameter = 6 });
                    board.AuxOrigin = new RobotTwin.CoreSim.Pcb.PcbPoint(4, board.Height - 4);
                    board.GridOrigin = new RobotTwin.CoreSim.Pcb.PcbPoint(4, 4);
                    Canvas.GridSize = 2.54;
                    Canvas.Refresh();
                    break;

                case "textbox":   // [textbox] a framed note wrapped to 22 mm and a two-line label beside the parts
                    board.Texts.Add(new BoardText { Text = "MOTOR SURUCU KARTI - 6..12 V GIRIS, EN COK 2 A", X = 14, Y = 26, Size = 1.0, BoxWidth = 22, Border = true });
                    board.Texts.Add(new BoardText { Text = "REV B\nLOT 2026-11", X = 38, Y = 26.5, Size = 0.9 });
                    Canvas.Refresh();
                    break;

                case "viewports":   // [viewports] two saved views on the Layers tab, the second shown
                    board.Viewports = new System.Collections.Generic.List<BoardViewport>
                    {
                        new BoardViewport { Name = "Güç girişi", X = 8, Y = 12, Width = 22 },
                        new BoardViewport { Name = "MOSFET", X = 24, Y = 16, Width = 18 }
                    };
                    Tabs.SelectedIndex = 1;
                    UpdateLayersPanel();
                    UpdateLayout();
                    Canvas.ShowView(board.Viewports[1]);
                    break;

                case "local-rats":   // [local-rats] the board unrouted, its ratsnest off: only Q1's lines, KiCad's local ratsnest
                    board.Tracks.Clear();
                    board.Vias.Clear();
                    Canvas.ShowRatsnest = false;
                    Canvas.LocalRatsnest.Add(board.Components.FirstOrDefault(c => c.RefDes.StartsWith("Q", StringComparison.OrdinalIgnoreCase))?.RefDes ?? board.Components[0].RefDes);
                    Canvas.Refresh();
                    break;

                case "rats-curve":   // [rats-curve] the board unrouted, its ratsnest drawn as curves
                    board.Tracks.Clear();
                    board.Vias.Clear();
                    Canvas.CurvedRatsnest = true;
                    Canvas.Refresh();
                    break;

                case "angle45":   // [angle45] a line drawn with the H / V / 45° constraint: the pointer at 39°, the line at 45°
                    Canvas.Constrain45 = true;
                    Angle45Toggle.IsChecked = true;
                    Canvas.SimulateDrawForSnapshot(5, 26, 15, 18);
                    break;

                case "magnet":   // [magnet] a line from a pad's centre, the pointer a little off a track's end: caught there
                {
                    var pad = board.Pads().First();
                    var track = board.Tracks.OrderByDescending(t => t.X2).First();
                    Canvas.SimulateDrawForSnapshot(pad.X + 0.2, pad.Y - 0.2, track.X2 + 0.25, track.Y2 + 0.2);
                    ShowPanel(0);
                    break;
                }

                case "part-table":   // [parca-tablosu] the board's parts in one table, three of them picked
                    Canvas.SetSelection(Board.Components.OrderBy(c => c.RefDes, Annotator.NaturalComparer).Take(3));
                    ShowPartTable();
                    break;

                case "plot":   // [plot] the Plot window; --plot-out <folder> also writes what it plots, to look at
                    ShowPlotDialog();
                    int po = Array.IndexOf(Environment.GetCommandLineArgs(), "--plot-out");
                    if (po >= 0 && po + 1 < Environment.GetCommandLineArgs().Length)
                    {
                        string dir = Environment.GetCommandLineArgs()[po + 1];
                        var all = BoardPlot.Layers(Board);
                        var two = all.Where(l => l.Id is "F.Cu" or "B.Cu" or "F.Silkscreen" or "Edge.Cuts").ToList();
                        File.WriteAllText(Path.Combine(dir, "plot-F_Cu.svg"), BoardPlot.Svg(Board, all[0], new PlotOptions { Title = "Motor" }));
                        File.WriteAllText(Path.Combine(dir, "plot-mirror-bw.svg"), BoardPlot.Svg(Board, all[0], new PlotOptions { Title = "Motor", Mirror = true, Color = false }));
                        File.WriteAllText(Path.Combine(dir, "plot-all.svg"), BoardPlot.Svg(Board, two, new PlotOptions { Title = "Motor" }));
                        File.WriteAllBytes(Path.Combine(dir, "plot.pdf"), BoardPlot.Pdf(Board, two, new PlotOptions { Title = "Motor sürücü" }));
                    }

                    break;

                case "teardrops-panel":   // [teardrop] the settings panel, open, as the picture
                    OnTeardrops(AutoButton, new RoutedEventArgs());
                    if (_teardropPanel?.Child is FrameworkElement panel)
                    {
                        panel.UpdateLayout();
                        App.SnapshotTarget = panel;
                    }

                    break;

                case "drc":
                case "problems":   // [problems] a DRC marker for the Problems window
                    board.Tracks.Add(new Track { Net = board.NetNames().First(), Layer = CopperLayer.Top, X1 = 2, Y1 = 2, X2 = board.Width / 2, Y2 = board.Height / 2, Width = 0.3 });
                    RunDrcNow();
                    if (DrcList.Items.Count > 0) DrcList.SelectedIndex = 0;
                    ShowPanel(3);
                    break;
                case "drc-policy":   // [drc-policy] one marker accepted with a note, a warning rule made an error, exclusions listed
                    board.Tracks.Add(new Track { Net = board.NetNames().First(), Layer = CopperLayer.Top, X1 = 2, Y1 = 2, X2 = board.Width / 2, Y2 = board.Height / 2, Width = 0.3 });
                    RunDrcNow();
                    if (_drc.Shown.FirstOrDefault(v => v.Severity == DrcSeverity.Error) is { } accepted) DrcPolicy.Exclude(board, accepted, "bilerek: kart kenarındaki test noktası");
                    DrcPolicy.SetSeverity(board, "Boşta yol ucu", DrcRuleSeverity.Error);
                    ShowExcluded.IsChecked = true;
                    ApplyDrcPolicy();
                    UpdatePanel();
                    ShowPanel(3);
                    break;
                case "drc-rules":   // [drc-policy] the severity of every rule
                    board.Tracks.Add(new Track { Net = board.NetNames().First(), Layer = CopperLayer.Top, X1 = 2, Y1 = 2, X2 = board.Width / 2, Y2 = board.Height / 2, Width = 0.3 });
                    DrcPolicy.SetSeverity(board, "Serigrafi pedde", DrcRuleSeverity.Ignore);
                    RunDrcNow();
                    ShowPanel(3);
                    DrcRulesToggle.IsChecked = true;
                    OnDrcRules(this, new RoutedEventArgs());
                    break;
                case "keepout":   // [keepout] an antenna's keepout in the free corner, a track run through it, DRC
                    board.RuleAreas.Add(new RuleArea { Name = "Anten", Outline = { new PcbPoint(board.Width - 14, board.Height - 11), new PcbPoint(board.Width - 3, board.Height - 11), new PcbPoint(board.Width - 3, board.Height - 3), new PcbPoint(board.Width - 14, board.Height - 3) } });
                    board.Tracks.Add(new Track { Net = board.NetNames().First(), Layer = CopperLayer.Top, X1 = board.Width - 20, Y1 = board.Height - 6, X2 = board.Width - 8, Y2 = board.Height - 6, Width = 0.3 });
                    Canvas.Refresh();
                    Canvas.SetTool(PcbTool.Keepout);
                    RunDrcNow();
                    ShowPanel(3);
                    break;
                case "tune":   // [tuning] two nets made a pair; the shorter one meandered to the other's length by the tuner
                {
                    // a signal pair in the free strip under the parts: D- runs 3 mm further (a jog), D+ is tuned to it
                    double y0 = board.Height - 7;
                    board.Tracks.Add(new Track { Net = "D+", Layer = CopperLayer.Top, X1 = 22, Y1 = y0, X2 = 42, Y2 = y0, Width = 0.2 });
                    board.Tracks.Add(new Track { Net = "D-", Layer = CopperLayer.Top, X1 = 22, Y1 = y0 + 3, X2 = 40, Y2 = y0 + 3, Width = 0.2 });
                    board.Tracks.Add(new Track { Net = "D-", Layer = CopperLayer.Top, X1 = 40, Y1 = y0 + 3, X2 = 42, Y2 = y0 + 5, Width = 0.2 });
                    board.Tracks.Add(new Track { Net = "D-", Layer = CopperLayer.Top, X1 = 42, Y1 = y0 + 5, X2 = 42, Y2 = y0 + 5.5, Width = 0.2 });
                    board.DiffPairs.Add(new DiffPair { Positive = "D+", Negative = "D-", MaxSkew = 0.5 });
                    var dp = board.Tracks.First(t => t.Net == "D+");
                    var tuned = LengthTuning.Tune(board, dp);
                    if (tuned.Ok && tuned.Replacement != null) LengthTuning.Apply(board, dp, tuned);
                    W.Status = tuned.Message;

                    Canvas.Refresh();
                    Canvas.SetTool(PcbTool.Tune);
                    UpdatePanel();
                    ShowPanel(2);
                    break;
                }
                case "diffpair":   // [diffroute] a USB pair between two headers, found from its names (D+/D−), laid by the pair router
                {
                    board.Tracks.Clear();
                    board.Vias.Clear();
                    double y = board.Height - 4;
                    foreach (var (refDes, x) in new[] { ("J8", 5.0), ("J9", board.Width - 5) })
                    {
                        var j = new BoardComponent { RefDes = refDes, FootprintId = "HDR-1x2", Value = "USB", X = x, Y = y };
                        j.PadNets["1"] = "USB_D+";
                        j.PadNets["2"] = "USB_D-";
                        board.Components.Add(j);
                    }

                    Canvas.Refresh();
                    var pair = DiffPairRouting.PairOf(board, "USB_D+");
                    if (pair != null)
                    {
                        pair.Gap = 0.25;
                        board.DiffPairs.Add(pair);
                        double m = DiffPairRouting.PadsNear(board, pair, 5, y) is { } two ? (two.P.Y + two.N.Y) / 2 : y;
                        Canvas.SnapshotDiffPair(pair, new PcbPoint(5, y), new PcbPoint(board.Width - 5, y),
                            new[] { new PcbPoint(14, m), new PcbPoint(17, m - 3), new PcbPoint(27, m - 3), new PcbPoint(30, m) });
                    }

                    UpdateToolOptions();
                    break;
                }
                case "table":   // [table] a revision table on the top silkscreen, picked; "table-edit": its editor is the picture
                case "table-edit":
                {
                    var table = BoardGraphic.Table(board.Width - 25, board.Height - 8.4, 3, 2, 8, 2.6);
                    table.ColumnWidths![1] = 16;
                    table.FitTable();
                    string[] cells = { "KART", "MOTOR SURUCU", "REV", "B", "TARIH", "2026-11" };
                    for (int i = 0; i < cells.Length; i++) table.SetCell(i / 2, i % 2, cells[i]);
                    board.Graphics.Add(table);
                    Canvas.Refresh();
                    Canvas.Select(table);
                    if (fault == "table-edit") EditTable(table);
                    break;
                }

                case "image":   // [image] --image-file <png>: a reference picture on the top silkscreen
                {
                    var args = Environment.GetCommandLineArgs();
                    int at = Array.IndexOf(args, "--image-file");
                    if (at >= 0 && at + 1 < args.Length)
                        board.Graphics.Add(new BoardGraphic { Shape = GraphicShape.Image, ImageData = RobotWin.Studio.Theme.Pictures.FromFile(args[at + 1]), Points = { new PcbPoint(board.Width - 14, 2), new PcbPoint(board.Width - 2, 14) } });
                    Canvas.Refresh();
                    break;
                }

                case "draw":   // [graphics] a logo frame, a filled mark, an arc and a polygon drawn; the rectangle tool with its options
                    board.Graphics.Add(new BoardGraphic { Shape = GraphicShape.Rectangle, Points = { new PcbPoint(3, 3), new PcbPoint(18, 9) }, Width = 0.2 });
                    board.Graphics.Add(new BoardGraphic { Shape = GraphicShape.Circle, Points = { new PcbPoint(10.5, 6), new PcbPoint(12, 6) }, Filled = true });
                    board.Graphics.Add(new BoardGraphic { Shape = GraphicShape.Arc, Layer = GraphicLayer.FabTop, Points = { new PcbPoint(board.Width - 8, board.Height - 8), new PcbPoint(board.Width - 4, board.Height - 8), new PcbPoint(board.Width - 8, board.Height - 4) } });
                    board.Graphics.Add(new BoardGraphic { Shape = GraphicShape.Polygon, Layer = GraphicLayer.Drawings, Points = { new PcbPoint(board.Width - 16, 3), new PcbPoint(board.Width - 6, 3), new PcbPoint(board.Width - 11, 9) } });
                    // [bezier] a swoosh under the logo frame
                    board.Graphics.Add(new BoardGraphic { Shape = GraphicShape.Bezier, Width = 0.3, Points = { new PcbPoint(3, 12), new PcbPoint(8, 7), new PcbPoint(13, 17), new PcbPoint(18, 11) } });
                    Canvas.Refresh();
                    Canvas.SetTool(PcbTool.Rectangle);
                    break;
                case "fab-ready":   // [fab-ready] the readiness screen on the routed board
                    Dispatcher.BeginInvoke(new Action(ShowReadiness), System.Windows.Threading.DispatcherPriority.Loaded);
                    break;
                case "float-tools":   // [overlays] the tool strip floating over the board, laid across, and the drawing strip open beside it
                    if (_toolsOverlay != null && _overlays != null)
                    {
                        _toolsOverlay.Dock = Shell.OverlayDock.Floating;
                        _toolsOverlay.Layout = Shell.OverlayLayout.Horizontal;
                        _toolsOverlay.FloatAt = new Point(120, 60);
                        _drawPanel?.Toggle(true);
                        _overlays.Changed();
                    }

                    break;
                case "dock-min":   // [dock-min] the properties panel minimized to its strip
                    _dock?.Minimize(DockPlace.Right, true);
                    break;
                case "dock-left":   // [dock-min] the properties panel moved to the left
                    if (_dock?.Items.FirstOrDefault(i => i.Key == "properties") is { } props) _dock.Dock(props, DockPlace.Left);
                    break;
                case "route-undone":   // [b51-kopan-baglar] the autorouter at work while the board is taken back
                    OnRoute(this, new RoutedEventArgs());
                    W.Schematic.Board = board.Clone();
                    break;
                case "stats":   // [board-stats] the statistics dialog over the routed board
                    UpdatePanel();
                    OnStatistics(this, new RoutedEventArgs());
                    break;
                case "select-filter":   // [select-filter] vias and dimensions left out, the layers tab showing the filter
                    Canvas.SelectionFilter.Vias = false;
                    Canvas.SelectionFilter.Locked = false;
                    UpdatePanel();
                    ShowPanel(1);
                    if (LayersPanel.Parent is ScrollViewer lsv) Dispatcher.BeginInvoke(new Action(lsv.ScrollToEnd), System.Windows.Threading.DispatcherPriority.Loaded);
                    break;
                case "dfm":   // [dfm] the board as it is, with the manufacturing and test check on
                    DfmCheck.IsChecked = true;
                    RunDrcNow();
                    ShowPanel(3);
                    break;
                case "enclosure":   // [enclosure] a box made around it, its lid 4 mm too low and one opening
                    board.Enclosure = BoardEnclosure.Around(board);
                    board.Enclosure.InnerHeight -= 4;
                    board.Enclosure.Openings.Add(new EnclosureOpening { Name = "USB", Wall = EnclosureWall.Left, Position = board.Height / 2, Width = 12, Bottom = board.Enclosure.Standoff, Height = 7 });
                    RunDrcNow();
                    ShowPanel(3);
                    break;
                case "pairs":   // [pairs] two of its nets as a pair, three as a group; the Nets tab scrolled to them
                {
                    var nets = NetLengths.Measure(board).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
                    if (nets.Count >= 3)
                    {
                        board.DiffPairs.Add(new DiffPair { Positive = nets[0], Negative = nets[1], Gap = 0.3, MaxSkew = 2 });
                        board.LengthGroups.Add(new LengthGroup { Name = "Veri", Nets = nets.Take(3).ToList(), Tolerance = 5 });
                    }

                    UpdatePanel();
                    ShowPanel(2);
                    if (ClassesPanel.Parent is ScrollViewer sv) Dispatcher.BeginInvoke(new Action(sv.ScrollToEnd), System.Windows.Threading.DispatcherPriority.Loaded);
                    break;
                }
                case "impedance":   // [impedance] a 50 Ω class off its target and a 90 Ω pair at a gap that misses it
                {
                    if (board.NetClasses.All(c => c.Name != "RF")) board.NetClasses.Insert(1, new NetClass { Name = "RF", Clearance = 0.2, TrackWidth = 0.3, Impedance = 50 });
                    var nets = NetLengths.Measure(board).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
                    if (nets.Count >= 2) board.DiffPairs.Add(new DiffPair { Positive = nets[0], Negative = nets[1], Gap = 0.3, Impedance = 90 });
                    UpdatePanel();
                    ShowPanel(2);
                    break;
                }
                case "classes":
                    if (board.NetClasses.All(c => c.Name != "Sinyal-HV")) board.NetClasses.Add(new NetClass { Name = "Sinyal-HV", Clearance = 0.5, TrackWidth = 0.5, ViaDiameter = 1.0, ViaDrill = 0.5 });
                    UpdatePanel();
                    ShowPanel(2);
                    break;
                case "route":
                {
                    // Keep half of the routing, then show the walkaround of one open connection.
                    board.Tracks.RemoveRange(board.Tracks.Count / 2, board.Tracks.Count - board.Tracks.Count / 2);
                    board.Vias.Clear();
                    var conn = board.Ratsnest().OrderByDescending(r => Math.Abs(r.A.X - r.B.X) + Math.Abs(r.A.Y - r.B.Y)).First();
                    Canvas.Refresh();
                    Canvas.Fit();
                    Canvas.SetTool(PcbTool.Route);
                    Canvas.SimulateRouteForSnapshot(conn.A.X, conn.A.Y, conn.B.X, conn.B.Y);
                    UpdatePanel();
                    break;
                }

                case "routecommit":
                {
                    // Route every open connection with the interactive router and check the result with DRC.
                    board.Tracks.Clear();
                    board.Vias.Clear();
                    Canvas.Refresh();
                    Canvas.SetTool(PcbTool.Route);
                    for (int guard = 0; guard < 40; guard++)
                    {
                        var open = board.Ratsnest();
                        if (open.Count <= guard / 4) break;
                        var c = open[guard % open.Count];
                        Canvas.SimulateRouteForSnapshot(c.A.X, c.A.Y, c.B.X, c.B.Y);
                        Canvas.RouteClickForSnapshot(c.B.X, c.B.Y);
                        Canvas.SetTool(PcbTool.Select);
                        Canvas.SetTool(PcbTool.Route);
                    }

                    Canvas.SetTool(PcbTool.Select);
                    RunDrcNow();
                    break;
                }

                case "live":
                    // [crossprobe] the circuit run for a moment (MainWindow.PrepareSnapshot), the MOSFET picked: its live values in the panel
                    if (board.Components.FirstOrDefault(x => x.RefDes == "Q1") is { } q1) Canvas.Select(q1);
                    break;

                case "select3d":
                {
                    // [crossprobe] the board in 3D with R1 picked (framed in the accent colour)
                    Show3D(true);
                    if (board.Components.FirstOrDefault(x => x.RefDes == "R1") is { } r1) Canvas.Select(r1);
                    break;
                }

                case "shape3d":
                {
                    // A chamfered board with a connector notch, shown in 3D (outline → 3D and world).
                    double w = board.Width, h = board.Height, c = Math.Min(w, h) * 0.15, nw = w / 4, nd = h / 5, x0 = (w - nw) / 2;
                    board.Outline = new List<OutlinePoint> { new(c, 0), new(w - c, 0), new(w, c), new(w, h - c), new(w - c, h), new(x0 + nw, h, 1), new(x0 + nw, h - nd, 1), new(x0, h - nd, 1), new(x0, h, 1), new(c, h), new(0, h - c), new(0, c) };
                    Canvas.Refresh();
                    Show3D(true);
                    break;
                }

                case "reroute":
                    // [perf] The routing button's own path: the copper cleared, routed again on a worker (use --wait).
                    board.Tracks.Clear();
                    board.Vias.Clear();
                    Canvas.Refresh();
                    OnRoute(this, new RoutedEventArgs());
                    break;
                case "measure":
                    Canvas.SetTool(PcbTool.Measure);
                    Canvas.SimulateMeasureForSnapshot(5, 5, board.Width * 0.6, board.Height * 0.45);
                    break;
                case "select":
                    Canvas.Select(board.Components.FirstOrDefault());
                    ShowPanel(0);
                    break;
                case "help":
                    ToggleHelp();
                    break;
                case "multi":
                    Canvas.SetSelection(board.Components.Skip(1).Take(3).Cast<object>().Concat(board.Tracks.Take(4)));
                    break;
                case "bare":
                {
                    // [b57-ayak-izi-projede] a part whose footprint this computer does not have
                    var bare = W.Schematic.Parts.FirstOrDefault(p => board.Find(p.RefDes) != null && p.RefDes.StartsWith("R", StringComparison.Ordinal));
                    if (bare == null) break;
                    bare.Parameters["footprint"] = "OZEL-DIRENC";
                    BoardDocument.Synchronize(W.Schematic, W.Library, board);
                    Canvas.Refresh();
                    break;
                }
                case "ask":
                {
                    // [integrity] A routed part deleted from the schematic: the board waits, and asks before losing it.
                    var gone = board.Components.Where(c => c.RefDes.StartsWith("R", StringComparison.Ordinal))
                        .OrderByDescending(c => board.Tracks.Count(t => c.PadNets.ContainsValue(t.Net))).FirstOrDefault();
                    var part = gone == null ? null : W.Schematic.Parts.FirstOrDefault(p => p.RefDes == gone.RefDes);
                    if (part == null) break;
                    W.Schematic.Parts.Remove(part);
                    OnShown();
                    break;
                }
            }
        }

        private static void SizeBoardToContent(BoardDocument board)
        {
            double area = 0;
            foreach (var c in board.Components)
            {
                var fp = FootprintLibrary.Get(c.FootprintId);
                if (fp == null) continue;
                area += (fp.CourtyardMaxX - fp.CourtyardMinX + 2) * (fp.CourtyardMaxY - fp.CourtyardMinY + 2);
            }

            double side = Math.Sqrt(Math.Max(400, area * 2.6));
            board.Width = Math.Ceiling(side * 1.3 / 5) * 5;
            board.Height = Math.Ceiling(side / 1.3 / 5) * 5;
            foreach (var c in board.Components)
            {
                var fp = FootprintLibrary.Get(c.FootprintId);
                if (fp == null) continue;
                board.Width = Math.Max(board.Width, Math.Ceiling((fp.CourtyardMaxX - fp.CourtyardMinX + 6) / 5) * 5);
                board.Height = Math.Max(board.Height, Math.Ceiling((fp.CourtyardMaxY - fp.CourtyardMinY + 6) / 5) * 5);
            }
        }

        private void OnSync(object sender, RoutedEventArgs e)
        {
            BringUpToDate(true);   // the user's go-ahead
            W.MarkBoardChanged("Şematik karta aktarıldı");
        }

        private async void OnPlace(object sender, RoutedEventArgs e)
        {
            if (_working) return;
            var board = Board;
            var copy = board.Clone();
            Working(true);
            W.Status = "Otomatik yerleşim yapılıyor…";
            PlacementResult result;
            try
            {
                result = await System.Threading.Tasks.Task.Run(() => AutoPlacer.Place(copy));
            }
            finally
            {
                Working(false);
            }

            if (!Kept(board)) return;
            Edit("Otomatik yerleşim", () =>
            {
                board.Tracks.Clear();
                board.Vias.Clear();
                board.Width = copy.Width;
                board.Height = copy.Height;
                foreach (var placed in copy.Components)
                {
                    if (board.Find(placed.RefDes) is not { } c) continue;
                    c.X = placed.X;
                    c.Y = placed.Y;
                    c.Rotation = placed.Rotation;
                }
            });
            W.Status = result.BoardResized
                ? $"{result.Placed} bileşen yerleştirildi; sığmadığı için kart {board.Width}×{board.Height} mm'ye büyütüldü"
                : $"{result.Placed} bileşen yerleştirildi";
            Canvas.Fit();
        }

        // [perf] Placement, routing and DRC run on a worker, on a copy of the board: the board's editing waits for them (the canvas and
        // these buttons are off meanwhile), the rest of the app does not.
        private bool _working;

        private void Working(bool on)
        {
            _working = on;
            Canvas.IsEnabled = AutoButton.IsEnabled = DrcButton.IsEnabled = !on;
        }

        /// <summary>
        /// [b51-kopan-baglar] Whether the board a worker was given is still the one on the screen. One undone, closed or replaced
        /// meanwhile takes no result, and the status line says so instead of going on "working".
        /// </summary>
        private bool Kept(BoardDocument board)
        {
            if (Board == board) return true;
            W.Status = "Kart bu arada değişti: sonuç uygulanmadı";
            return false;
        }

        /// <summary>The copper a worker laid on a copy of the board: its tracks, vias and zone fills.</summary>
        private static void TakeCopper(BoardDocument board, BoardDocument copy, bool tracks)
        {
            if (tracks)
            {
                board.Tracks = copy.Tracks;
                board.Vias = copy.Vias;
            }

            for (int i = 0; i < board.Zones.Count && i < copy.Zones.Count; i++)
            {
                board.Zones[i].Fill = copy.Zones[i].Fill;
                board.Zones[i].FillHash = copy.Zones[i].FillHash;
            }
        }

        private System.Threading.CancellationTokenSource? _routing;

        /// <summary>[b52-rota-en-iyi] The routing stops within a moment; the best attempt so far is laid on the board.</summary>
        private void OnStopRoute(object sender, RoutedEventArgs e) => _routing?.Cancel();

        private async void OnRoute(object sender, RoutedEventArgs e)
        {
            if (_working) return;
            var board = Board;
            var copy = board.Clone();
            Working(true);
            W.Status = "Otomatik rota çiziliyor…";
            using var stop = _routing = new System.Threading.CancellationTokenSource();
            (AutoButton.Visibility, StopRouteButton.Visibility) = (Visibility.Collapsed, Visibility.Visible);
            var told = System.Diagnostics.Stopwatch.StartNew();
            void Tell(RoutingProgress p)
            {
                if (told.ElapsedMilliseconds < 100) return;
                told.Restart();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_routing != stop) return;
                    if (Board != board) stop.Cancel();   // undone meanwhile: nothing will take the result
                    else W.Status = $"{p.Attempt}. deneme: {p.Routed} / {p.Connections} bağlantı";
                }));
            }

            RoutingResult result;
            List<DrcViolation> violations;
            try
            {
                (result, violations) = await System.Threading.Tasks.Task.Run(() =>
                {
                    var r = new AutoRouter(copy) { Stop = stop.Token, Progress = Tell }.Route();
                    if (copy.Zones.Count > 0) ZoneFiller.FillAll(copy);
                    return (r, DesignRuleChecker.Check(copy));
                });
            }
            finally
            {
                _routing = null;
                (AutoButton.Visibility, StopRouteButton.Visibility) = (Visibility.Visible, Visibility.Collapsed);
                Working(false);
            }

            if (!Kept(board)) return;
            Edit("Otomatik rota", () => TakeCopper(board, copy, tracks: true));
            SetDrc(violations);
            W.Status = result.Complete
                ? $"Rota tamam: {result.Routed} bağlantı ({result.PlaneConnections} düzleme), {result.ViasAdded} via, {result.TotalLength:0} mm yol"
                : $"{result.Failed.Count} bağlantı çizilemedi";
            UpdatePanel();
            Canvas.InvalidateVisual();
        }

        /// <summary>[palette] Runs the design rule check as its button does.</summary>
        public void RunDrc() => OnDrc(this, new RoutedEventArgs());

        private async void OnDrc(object sender, RoutedEventArgs e)
        {
            if (_working) return;
            var board = Board;
            var copy = board.Clone();
            bool refill = RefillBeforeDrc.IsChecked == true && board.Zones.Count > 0;
            var circuit = CircuitForCurrents();
            Working(true);
            W.Status = "DRC çalışıyor…";
            int refilled;
            Dictionary<string, double> currents;
            List<DrcViolation> violations;
            try
            {
                (refilled, currents, violations) = await System.Threading.Tasks.Task.Run(() =>
                {
                    int n = refill ? ZoneFiller.RefillOutdated(copy) : 0;
                    var flowing = EstimateNetCurrents(circuit);
                    return (n, flowing, DesignRuleChecker.Check(copy, flowing));
                });
            }
            finally
            {
                Working(false);
            }

            if (!Kept(board)) return;
            if (refilled > 0)
            {
                TakeCopper(board, copy, tracks: false);
                Canvas.Refresh();
            }

            ShowDrc(violations, currents);
        }

        /// <summary>The DRC at once, on this thread (snapshots: the picture shows its result).</summary>
        private void RunDrcNow()
        {
            var board = Board;
            if (RefillBeforeDrc.IsChecked == true && board.Zones.Count > 0)
            {
                if (ZoneFiller.RefillOutdated(board) > 0) Canvas.Refresh();
            }

            var currents = EstimateNetCurrents(CircuitForCurrents());
            ShowDrc(DesignRuleChecker.Check(board, currents), currents);
        }

        private void ShowDrc(List<DrcViolation> violations, Dictionary<string, double> currents)
        {
            // [dfm] with the switch on, what the fab and the assembly line would flag joins the list (as warnings)
            _dfm = DfmCheck.IsChecked == true ? DfmChecker.Check(Board) : null;
            if (_dfm != null) violations = violations.Concat(_dfm.Issues).ToList();
            SetDrc(violations);   // [drc-policy] the user's severities and exclusions applied
            Canvas.FocusedViolation = null;
            int errors = _drc.Errors, warnings = _drc.Warnings;
            W.Status = (errors == 0
                ? "DRC: hata yok" + (warnings > 0 ? $", {warnings} uyarı" : string.Empty) + (currents.Count > 0 ? " (simülasyon akımları ile kontrol edildi)" : string.Empty)
                : $"DRC: {errors} hata, {warnings} uyarı") + (_drc.Excluded.Count > 0 ? $" · {_drc.Excluded.Count} istisna" : string.Empty);
            UpdatePanel();
            ShowPanel(3);
            Canvas.InvalidateVisual();
        }

        /// <summary>
        /// Runs the circuit briefly and takes, for every net, the largest current any
        /// part connected to it carries — the copper of that net must survive it.
        /// </summary>
        /// <summary>A copy of the circuit as it is fitted now (the active alternative), for a worker to run.</summary>
        private static Schematic CircuitForCurrents() => Schematic.FromJson(Variants.Active(W.Schematic).ToJson());   // [variants]

        private static Dictionary<string, double> EstimateNetCurrents(Schematic circuit)
        {
            var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var compiled = CircuitCompiler.Compile(circuit, W.Library);
                var sim = new AnalogSimulator(compiled.Circuit) { MaxSubstepsPerCall = 50_000 };
                sim.Initialize();
                for (int i = 0; i < 25; i++) sim.Step(4e-3);
                foreach (var net in compiled.Netlist.Nets)
                {
                    double max = 0;
                    foreach (var c in net.Connections)
                    {
                        var device = compiled.DevicesOf(c.RefDes).FirstOrDefault();
                        if (device == null) continue;
                        double i = SimulationSession.DeviceCurrent(device);
                        if (!double.IsNaN(i)) max = Math.Max(max, Math.Abs(i));
                    }

                    if (max > 0) result[net.Name] = max;
                }
            }
            catch (AnalogSimulationException)
            {
            }

            return result;
        }

        private void OnFillZones(object sender, RoutedEventArgs e)
        {
            var board = Board;
            if (board.Zones.Count == 0)
            {
                W.Status = "Dolgu alanı yok";
                ShowPanel(1);
                return;
            }

            double ms = 0;
            Edit("Dolgular dolduruldu", () => ms = ZoneFiller.FillAll(board));
            W.Status = $"{board.Zones.Count} dolgu dolduruldu ({ms:0} ms)";
        }

        private void OnFit(object sender, RoutedEventArgs e) => Canvas.Fit();

        private void OnBoardSetup(object sender, RoutedEventArgs e)
        {
            var board = Board;
            W.BeginChange();
            if (!PcbDialogs.BoardSetup(Owner, board, out string summary))
            {
                W.CancelChange();
                return;
            }

            if (board.Zones.Count > 0) ZoneFiller.FillAll(board);
            Canvas.Refresh();
            AfterEdit(summary);
            RebuildLayerBox();
        }

        private void OnActiveLayerPick(object sender, SelectionChangedEventArgs e)
        {
            if (_syncingLayerBox || ActiveLayerBox.SelectedItem is not ComboBoxItem item || item.Tag is not CopperLayer layer) return;
            Canvas.ActiveLayer = layer;
            Canvas.Focus();
        }

        private void RebuildLayerBox()
        {
            _syncingLayerBox = true;
            ActiveLayerBox.Items.Clear();
            foreach (var l in Board.CopperLayers())
            {
                ActiveLayerBox.Items.Add(new ComboBoxItem { Content = PcbLayers.DisplayName(l), Tag = l });
            }

            if (!Board.HasLayer(Canvas.ActiveLayer)) Canvas.ActiveLayer = CopperLayer.Top;
            _syncingLayerBox = false;
            SyncActiveLayer();
        }

        private void SyncActiveLayer()
        {
            _syncingLayerBox = true;
            foreach (ComboBoxItem item in ActiveLayerBox.Items)
            {
                if (item.Tag is CopperLayer l && l == Canvas.ActiveLayer) ActiveLayerBox.SelectedItem = item;
            }

            _syncingLayerBox = false;
            BuildLayerBar();   // [ui-pcb-katman] the active layer marked at the canvas's edge too
            ActiveLayerDot.Fill = new SolidColorBrush(BoardCanvas.LayerColor(Canvas.ActiveLayer));
            UpdateLayersPanel();
            UpdateCursorText();
        }

        private void UpdateCursorText()
        {
            var (x, y) = Canvas.CursorPosition;
            string unit = Canvas.UseMil ? "mil" : "mm";
            double k = Canvas.UseMil ? 1 / 0.0254 : 1;
            if (AppSettings.Current.PcbPolarCursor)
            {
                // [polar] KiCad's polar coordinates: how far and at what angle from the board's origin (the angle counter-clockwise, Y up)
                double r = Math.Sqrt(x * x + y * y), angle = Math.Atan2(-y, x) * 180 / Math.PI;
                CursorText.Text = string.Format(CultureInfo.CurrentCulture, "r {0:0.00} {1}  θ {2:0.0}° · ızgara {3} · {4}",
                    r * k, unit, angle, Canvas.Length(Canvas.GridSize), PcbLayers.DisplayName(Canvas.ActiveLayer));
                return;
            }

            CursorText.Text = string.Format(CultureInfo.CurrentCulture, "x {0:0.00}  y {1:0.00} {2} · ızgara {3} · {4}",
                x * k, y * k, unit, Canvas.Length(Canvas.GridSize), PcbLayers.DisplayName(Canvas.ActiveLayer));
        }
    }
}
