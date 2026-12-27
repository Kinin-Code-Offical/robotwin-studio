using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Branding;
using RobotWin.Studio.Pages;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Simulation;
using AutoPlacer = RobotTwin.CoreSim.Pcb.AutoPlacer;
using AutoRouter = RobotTwin.CoreSim.Pcb.AutoRouter;
using BoardDocument = RobotTwin.CoreSim.Pcb.BoardDocument;

namespace RobotWin.Studio
{
    public partial class MainWindow
    {
        // ================================================================ navigation

        public string CurrentPage => _current;

        /// <summary>
        /// A page the user asked for (the explorer's rows, the title bar, the Görünüm menu). [assembly] Dünya is where robots are tried
        /// out: asked for while a Montaj is open, it goes to a test world (the last one, or a new one), never the Montaj.
        /// </summary>
        public void NavigateStage(string page)
        {
            if (page == "explorer")
            {
                SetExplorerShown(ExplorerHost.Visibility != Visibility.Visible);   // [l11] Proje on the rail
                return;
            }

            if (page == "world" && W.ActiveDocument.IsMontaj)
            {
                // [proje-gezinme] the open test world, if there is one; none is made unasked
                var test = W.Documents.LastOrDefault(d => d.Kind == DocumentKind.World && !d.IsMontaj);
                if (test == null)
                {
                    W.Status = "Açık dünya yok";
                    return;
                }

                W.Activate(test);
                if (_current != "world") Navigate("world");
                return;
            }

            Navigate(page);
        }

        public void Navigate(string page)
        {
            // [parca-sekme] the Parça page shows a part tab; a circuit page asked for while a part is in front shows the circuit
            if (page == "model" && W.ActiveDocument.Kind != DocumentKind.Part)
            {
                ShowPartPage();
                return;
            }

            if (page is "schematic" or "pcb" or "code" or "assembly" && W.ActiveDocument.Kind == DocumentKind.Part) W.Activate(W.DesignDocument);
            // [gorunum-dugmeleri] from an assembly: the circuit it is made of, not whatever circuit was open last
            if (page is "schematic" or "pcb" or "code" && W.ActiveDocument is { IsMontaj: true, OwnerProject: { } made } && made != W.DesignDocument) W.Activate(made);
            // [proje-gezinme] a circuit page asked for while a world is in hand: that world's board (the selected one, else
            // its first), not whatever circuit was active last; a world's Montaj is not asked for
            if (page is "schematic" or "pcb" or "code" or "assembly" && W.ActiveDocument is { Kind: DocumentKind.World, IsMontaj: false })
            {
                if (page == "assembly")
                {
                    W.Status = "Montaj bir devreden açılır";
                    return;
                }

                var boards = ActiveWorldBoards();
                string? board = OpenWorldBoardId() ?? _world.SelectedBoard(boards.Select(b => b.Id)) ?? (boards.Count > 0 ? boards[0].Id : null);
                if (board != null)
                {
                    OpenWorldBoard(board, page);
                    return;
                }

                if (page != "code")
                {
                    W.Status = "Bu dünyada kart yok";
                    return;
                }
            }

            ShowPage(page);
        }

        /// <summary>Shows a page as it is (the routing by the document in hand is <see cref="Navigate"/>'s).</summary>
        private void ShowPage(string page)
        {
            if (page == "assembly")
            {
                OpenProjectAssembly();   // [assembly] the real assembly, not a vehicle template
                return;
            }

            if (!_pages.ContainsKey(page)) page = "home";
            if (_detached.TryGetValue(page, out var floating))
            {
                floating.Activate();
                UpdateNav(page);
                return;
            }

            if (_second == page)
            {
                // Already visible on the right: swap the two sides.
                SwapSplit();
                return;
            }

            _current = page;
            ShowToolbarLabels();   // [ui-ikon-yazi] the page's toolbars as the setting says
            // [u2-u3] a page's panels are made after the window took its size: fold them for room when it opens too
            if (AppSettings.Current.UiScaleAuto) Dispatcher.BeginInvoke(new Action(() => FitPanels(_uiScale)), System.Windows.Threading.DispatcherPriority.Loaded);
            var target = _pages[page];
            PageHost.Content = target;
            UpdateNav(page);
            Shown(page);
            FollowExplorer();   // [l11]
            UpdateStats();   // [ui-review] the counts and the start's empty tab follow the page
        }

        private void UpdateNav(string page)
        {
            Rail.Active = RailKey(page);
            Rail.Refresh();
            RefreshViews();   // [gorunum-dugmeleri]
        }

        /// <summary>[assembly] The project's Montaj is a world, but the rail shows it as the Montaj stage.</summary>
        private string RailKey(string page) => page == "world" && W.ActiveWorld?.IsAssembly == true ? "assembly" : page;

        private readonly System.Windows.Threading.DispatcherTimer _railTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private DateTime _ercAt;
        private (int Errors, int Warnings) _erc;

        /// <summary>Wires the design-to-real line: navigation, shortcuts and the live status of every stage.</summary>

        private void SetupRail()
        {
            Rail.Navigate += NavigateStage;   // [l11] the title bar's editors (Shell/ModeBar.cs)
            Rail.StatusProvider = StageStatus;
            // [keys] a project's documents are its tabs, so a number is a tab's place; the open circuit's three views have
            // their own keys, in the explorer's order. (The numbers were the steps of one circuit, part, Montaj, world line.)
            Command("page.home", "Sayfalar", "Başlangıç", "Ctrl+0", () => Navigate("home"));
            Command("page.library", "Sayfalar", "Kütüphane", "Ctrl+Shift+L", () => Navigate("library"));
            Command("page.schematic", "Devrenin görünümleri", "Şema", "Alt+1", () => Navigate("schematic"));
            Command("page.pcb", "Devrenin görünümleri", "PCB", "Alt+2", () => Navigate("pcb"));
            Command("page.code", "Devrenin görünümleri", "Kod", "Alt+3", () => Navigate("code"));
            for (int k = 1; k <= 8; k++)
            {
                int place = k;
                Command("tabs.go" + k, "Sekmeler", k + ". sekme", "Ctrl+" + k, () => GoToTab(place));
            }

            Command("tabs.last", "Sekmeler", "Son sekme", "Ctrl+9", () => GoToTab(0));
            Simulation.SimThread.OnTick(_railTimer, () =>
            {
                string key = RailKey(_current);   // another world tab may have become active
                if (Rail.Active != key && !_detached.ContainsKey(_current)) Rail.Active = key;
                Rail.Refresh();
                RefreshViews();   // [gorunum-dugmeleri] a board put into a world, or taken out
                FollowExplorer();   // [l11]
            });
            AttachViews();
            _railTimer.Start();
        }

        /// <summary>[keys] The tab at a place of the strip, as it is shown (from 1; 0: the last one).</summary>
        private void GoToTab(int place)
        {
            var shown = Tabs.Items.OfType<OpenDocument>().ToList();
            if (shown.Count == 0 || place > shown.Count) return;
            W.Activate(shown[place == 0 ? shown.Count - 1 : place - 1]);
        }

        /// <summary>[keys] Whether a circuit is at hand for its views: one open, or a board of the world in front.</summary>
        private bool HasCircuit => !W.DesignDocument.IsPristine || W.ActiveDocument is { Kind: DocumentKind.World, IsMontaj: false } && ActiveWorldBoards().Count > 0;

        private RailStatus StageStatus(string stage)
        {
            var sch = W.Schematic;
            var lib = W.Library;
            switch (stage)
            {
                case "schematic":
                {
                    if ((DateTime.UtcNow - _ercAt).TotalSeconds > 3)
                    {
                        _ercAt = DateTime.UtcNow;
                        try
                        {
                            var v = RobotTwin.CoreSim.Design.ErcPolicy.Apply(sch, RobotTwin.CoreSim.Design.ElectricalRulesChecker.Check(sch, lib));   // [erc-policy] as the check's own window counts
                            _erc = (v.Errors, v.Warnings);
                        }
                        catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is NullReferenceException || ex is KeyNotFoundException)
                        {
                            _erc = (0, 0);
                        }
                    }

                    bool running = W.Simulation.State == SimState.Running;
                    string text = sch.Parts.Count == 0 ? "Boş şema" : $"{sch.Parts.Count} parça · {sch.Wires.Count + sch.Labels.Count} bağlantı";
                    if (_erc.Errors > 0) text += $" · {_erc.Errors} ERC hatası";
                    else if (_erc.Warnings > 0) text += $" · {_erc.Warnings} uyarı";
                    if (running) text = "Simülasyon çalışıyor · " + text;
                    var sev = sch.Parts.Count == 0 ? RailSeverity.None : _erc.Errors > 0 ? RailSeverity.Error : _erc.Warnings > 0 ? RailSeverity.Warning : RailSeverity.Ok;
                    return new RailStatus(text, sev, running);
                }

                case "pcb":
                {
                    var b = sch.Board;
                    if (b == null || b.Components.Count == 0)
                    {
                        return new RailStatus(sch.Parts.Count == 0 ? "Kart yok" : "Yerleşim bekliyor", sch.Parts.Count == 0 ? RailSeverity.None : RailSeverity.Warning);
                    }

                    return new RailStatus($"{b.Width:0}×{b.Height:0} mm · {b.Components.Count} parça · {b.Tracks.Count} yol", b.Tracks.Count > 0 ? RailSeverity.Ok : RailSeverity.Warning);
                }

                case "code":
                {
                    int boards = sch.Parts.Count(p => lib.Find(p.PartId)?.Symbol == RobotTwin.CoreSim.Design.SymbolKind.Board);
                    return new RailStatus(boards == 0 ? "Programlanabilir kart yok" : $"{boards} programlanabilir kart", boards == 0 ? RailSeverity.None : RailSeverity.Ok);
                }

                case "model":
                {
                    var doc = _model.Editor.Doc;
                    int parts = doc.Objects.Count(o => o.ParentId == null);
                    return new RailStatus(parts == 0 ? "Parça yok" : $"{parts} parça · {doc.Title}");
                }

                case "assembly":
                    return MontajStatus();   // [assembly] MainWindow.Montaj.cs

                case "world":
                {
                    var world = W.ActiveWorld ?? W.Documents.FirstOrDefault(d => d.Kind == DocumentKind.World)?.World;
                    if (world == null) return new RailStatus("Açık dünya yok");
                    var (state, time) = _world.SimulationState;
                    bool live = state == SimState.Running;
                    string text = live ? $"Çalışıyor · t = {time:0.0} s" : state == SimState.Paused ? $"Duraklatıldı · t = {time:0.0} s" : $"{world.Objects.Count} nesne · {world.Cables.Count} kablo";
                    return new RailStatus(text, state == SimState.Paused ? RailSeverity.Warning : RailSeverity.None, live);
                }
            }

            return new RailStatus(string.Empty);
        }

        private void Shown(string page)
        {
            switch (page)
            {
                case "pcb": _pcb.OnShown(); break;
                case "code": _code.OnShown(); break;
                case "home": _home.OnShown(); break;
                case "world": _world.OnShown(); break;
            }
        }

        /// <summary>
        /// [proje-gezinme] The code of a board part of the circuit in hand (the schematic's "Git" menu): its own code in a
        /// circuit file, the world's code when the circuit is a world's board.
        /// </summary>
        public void ShowPartCode(string refDes)
        {
            string? board = OpenWorldBoardId();
            _code.WantKey(board != null ? "d:" + board + ":" + refDes : "p:" + refDes);
            Navigate("code");
        }

        /// <summary>
        /// [baglamsal-gecis] A circuit's part in its assembly: the project's assembly opened (made when it has none) and the
        /// part's object picked there by its identity.
        /// </summary>
        public void ShowPartInAssembly(string? uid, string refDes)
        {
            OpenProjectAssembly(ask: false);
            Dispatcher.BeginInvoke(new Action(() => CrossProbe.SelectPart(this, uid, refDes)), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>Switches to the schematic with a part selected and centred (PCB "show in schematic").</summary>
        public void ShowPartInSchematic(string refDes)
        {
            Navigate("schematic");
            _schematic.RevealPart(refDes);
        }

        /// <summary>Switches to the schematic and starts placing a library part.</summary>
        public void PlacePart(string presetId)
        {
            if (W.ActiveDocument.Kind == DocumentKind.World)
            {
                Navigate("world");
                _world.AddComponent(presetId);
                return;
            }

            Navigate("schematic");
            _schematic.BeginPlace(presetId);
        }


        private void OnActiveDocumentChanged()
        {
            UpdateTitle();
            UpdateStats();
            var doc = W.ActiveDocument;
            // [assembly] a Montaj follows its projects ([montaj-proje] the project's own too: its circuits read from their files)
            if (doc.IsMontaj || doc.World is { IsAssembly: true } m && m.AssemblySources.Count > 0) SyncMontaj(doc, quiet: true);
            if (doc.Kind == DocumentKind.Part)
            {
                ShowDocumentPage(doc);   // [parca-sekme] MainWindow.Parts.cs
            }
            else if (doc.Kind == DocumentKind.World)
            {
                if (_current != "world" && _second != "world") Navigate("world");
                else _world.OnShown();
            }
            else if (_current == "world" || _current == "home" || _current == "model")
            {
                Navigate("schematic");
            }
            else
            {
                Shown(_current);
            }

            Tabs.UpdateLayout();
        }

        /// <summary>Cross-probe from the schematic: opens the PCB page centred on a component.</summary>
        public void ShowPartInPcb(string refDes)
        {
            CrossProbe.ProbePart(this, refDes);
            Navigate("pcb");
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var comp = _pcb.ShowBoardOf(refDes);
                if (comp == null)
                {
                    W.Status = $"{refDes} PCB'de yok (önce PCB sayfasında kartı güncelleyin)";
                    return;
                }

                _pcb.Canvas.ZoomTo(comp.X, comp.Y);
                W.Status = $"PCB: {refDes} ({comp.X:0.0}, {comp.Y:0.0}) mm";
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>Used by --snapshot: puts the page in a representative state.</summary>
        public void PrepareSnapshot(string page, string? simulate, string? fault = null)
        {
            if (fault == "error-dialog") Dispatcher.BeginInvoke(new Action(() => Dialog.Fail(this, Lang.T("Kaydedilemedi"), HeldFile())), System.Windows.Threading.DispatcherPriority.Loaded);   // [b64-hata-iletileri]
            if (fault is "notices" or "notice-list") StageNoticesForSnapshot(fault == "notice-list");   // [ui-bildirim] --fault notices | notice-list
            if (page == "home" && fault == "project-manage" && App.SnapshotPath != null)   // [proje-yonetimi] Pages/HomePage.Projects.cs
            {
                string scratch = Path.Combine(Path.GetTempPath(), "robotwin-project-manage");
                if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
                Directory.CreateDirectory(scratch);
                File.WriteAllText(Path.ChangeExtension(App.SnapshotPath, ".txt"), _home.ProjectManageSnapshot(scratch));
            }

            if (page == "home" && fault == "system-check") _home.PrepareSystemCheckSnapshot();   // [ilk-acilis-kontrol] the first start's chips

            if (page == "home" && fault == "examples")   // [examples] the example cards in view
                Dispatcher.BeginInvoke(new Action(() => _home.ExampleList.BringIntoView(new Rect(0, 0, 10, 700))), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

            if (fault != null && fault.StartsWith("crossselect:", StringComparison.Ordinal))   // [crossprobe] a part picked in the circuit, the picture of another page
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (W.Schematic.FindPart(fault.Substring("crossselect:".Length)) is { } part) _schematic.Canvas.SelectItems(new object[] { part });
                }), System.Windows.Threading.DispatcherPriority.Background);

            if (page == "pcb" && fault != null && fault.StartsWith("crossreveal:", StringComparison.Ordinal))
            {
                // [crossprobe] proximity: the board looked at far away, the part picked in the circuit meanwhile, back to the
                // board: it is brought into view (--page pcb --fault crossreveal:Q1)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _pcb.Canvas.ZoomTo(-500, -500);
                    Navigate("schematic");
                    var part = W.Schematic.FindPart(fault.Substring("crossreveal:".Length));
                    if (part != null) _schematic.Canvas.SelectItems(new object[] { part });
                    Navigate("pcb");
                }), System.Windows.Threading.DispatcherPriority.Normal);
            }

            if (fault != null && fault.StartsWith("workspace:", StringComparison.Ordinal))   // [workspaces] --fault "workspace:Ölçüm"
                Dispatcher.BeginInvoke(new Action(() => ApplyWorkspace(fault.Substring("workspace:".Length))), System.Windows.Threading.DispatcherPriority.Background);

            if (page == "home" && fault != null && fault.StartsWith("example-info", StringComparison.Ordinal))
            {
                // [examples] the info screen of an example (--fault example-info:line-follower)
                string? id = fault.Contains(':') ? fault.Substring(fault.IndexOf(':') + 1) : null;
                Dispatcher.BeginInvoke(new Action(() => _home.ShowExampleInfoForSnapshot(id)), System.Windows.Threading.DispatcherPriority.Loaded);
            }

            if (fault is "dim-group" or "label-group")
            {
                // [flyout] a tool group's list opened: the PCB's dimensions or the circuit's labels
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var list = Theme.ToolFlyout.OpenForSnapshot(fault == "dim-group" ? _pcb.ToolMeasure : _schematic.ToolLabel);
                    list?.UpdateLayout();
                    App.SnapshotTarget = list;
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }

            if (fault == "fold-demo")
            {
                // [fold] some inspector sections folded, as a user left them (the snapshot's settings are its own)
                AppSettings.Current.FoldedSections.AddRange(new[] { "schematic:Kısayollar", "schematic:Simülasyon: parça toleransı", "pcb.board:Kart", "model:Dönüşüm", "world:Fizik" });
                Shell.FoldingStack.ApplyAll();
            }

            if (fault == "explorer") SnapshotExplorer();   // [l11] MainWindow.Explorer.cs
            if (fault == "new-project") SnapshotNewProject();   // [proje] the Yeni proje dialog, a world template chosen
            if (page == "model") _model.PrepareSnapshot(fault);
            if (page == "library") Library.PrepareSnapshot(fault);
            if (page == "settings" && fault != null) ((Pages.SettingsPage)_pages["settings"]).PrepareSnapshot(fault);   // [settings] // [libs] part creator / manager / import previews
            if (page == "pcb") _pcb.AutoLayoutForSnapshot(fault);
            if (page == "pcb" && fault == "pcb-layers" && App.SnapshotPath != null)   // [ui-pcb-katman] Pages/PcbPage.LayerBar.cs
                Dispatcher.BeginInvoke(new Action(() => File.WriteAllText(Path.ChangeExtension(App.SnapshotPath!, ".txt"), _pcb.LayerBarSnapshot())), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if (fault is "problems" or "problems-notes") SnapshotProblems(fault == "problems-notes");   // [problems] the status bar's counts and the list (notes open)
            if (page == "pcb" && fault is "fpeditor" or "fpeditor-menu")
            {
                // The footprint editor is a dialog: render it instead of the main window.
                var editor = new RobotWin.Studio.Pcb.FootprintEditorWindow(RobotTwin.CoreSim.Pcb.FootprintLibrary.Get("DIP-8"), "U1")
                {
                    Owner = this, WindowStartupLocation = WindowStartupLocation.Manual, Left = Left, Top = 0, ShowActivated = false, Width = Width, Height = Height
                };
                editor.Show();
                editor.SelectFirstPad();
                if (fault == "fpeditor-menu")
                {
                    editor.UpdateLayout();
                    editor.Drawing.Pick(editor.Drawing.Footprint.Pads.Take(3).Cast<object>());
                    Shell.MenuPicture.Over(editor, editor.Drawing.Commands, new Point(420, 260));
                }

                App.SnapshotTarget = editor.Content as FrameworkElement;
            }

            if (page == "pcb" && fault != null && fault.StartsWith("stackup", StringComparison.Ordinal) && W.Schematic.Board is { } stackBoard)
            {
                // "stackup:12": the board setup window with that many copper layers (not applied); "stackup:4:jlcpcb" with a fab.
                var stackParts = fault.Split(':');
                stackBoard.Stackup.CopperLayers = stackParts.Length > 1 && int.TryParse(stackParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 8;
                if (stackParts.Length > 2) stackBoard.Fab = stackParts[2];
                RobotWin.Studio.Pcb.PcbDialogs.SnapshotPreview = true;
                try { RobotWin.Studio.Pcb.PcbDialogs.BoardSetup(this, stackBoard, out _); }
                finally { RobotWin.Studio.Pcb.PcbDialogs.SnapshotPreview = false; }
            }

            if (page == "pcb" && fault == "module")
            {
                // Package the loaded example (with an auto-placed board) as a module and plug two of them into a carrier board.
                var design = W.Schematic;
                design.Board = BoardDocument.Synchronize(design, W.Library);
                AutoPlacer.Place(design.Board);
                new AutoRouter(design.Board).Route();
                var part = CustomPart.FromDesign(design, W.Library, "snapshot-module", design.Title + " modülü");
                part.Register(W.Library);
                var carrier = new RobotTwin.CoreSim.Design.Schematic { Title = "Taşıyıcı kart" };
                carrier.AddPart(W.Library, "snapshot-module", new RobotTwin.CoreSim.Design.GridPoint(0, 0));
                carrier.AddPart(W.Library, "snapshot-module", new RobotTwin.CoreSim.Design.GridPoint(30, 0));
                carrier.AddPart(W.Library, "term-2", new RobotTwin.CoreSim.Design.GridPoint(-20, 0));
                W.Load(carrier, null);
                var board = BoardDocument.Synchronize(carrier, W.Library);
                board.Width = 110;
                board.Height = 70;
                AutoPlacer.Place(board);
                carrier.Board = board;
                _pcb.OnShown();
                _pcb.Show3D(true);
            }

            if (page == "pcb" && fault is "3d" or "live" or "heat" or "heat-power")
            {
                if (simulate != null && double.TryParse(simulate, NumberStyles.Float, CultureInfo.InvariantCulture, out double s3) && W.Simulation.Start())
                {
                    W.Simulation.Pause();
                    for (int i = 0; i < Math.Max(1, (int)(s3 / 2e-3)); i++) W.Simulation.StepOnce(2e-3);
                }

                if (fault == "3d") _pcb.Show3D(true);
                else if (fault is "heat" or "heat-power") _pcb.ShowHeatForSnapshot(fault == "heat");   // [d7-7]
                else _pcb.RefreshLiveForSnapshot();
            }

            if (Environment.GetCommandLineArgs().SkipWhile(a => a != "--select-part").Skip(1).FirstOrDefault() is { } wanted)   // [secim-cubugu] parts picked, for a picture
            {
                var refs = wanted.Split(',');
                if (page == "schematic") _schematic.Canvas.SelectForSnapshot(refs);
                else if (page == "pcb") _pcb.SelectForSnapshot(refs);
            }

            if (page == "code") _code.SnapshotBuildAndRun(fault);
            if (fault == "montaj-e2e" && App.SnapshotPath != null) RunMontajCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [assembly]
            if (fault == "nav-e2e" && App.SnapshotPath != null) RunNavigationCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [proje-gezinme]
            if (fault == "montaj-ortam" && App.SnapshotPath != null) RunMontajEnvironmentCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [montaj-ortami]
            if (fault == "guide") StartGuide();   // [guide] the card at its first step
            if (fault == "quicksetup") QuickSetup.Show(this);   // [quicksetup] the first start's window (nothing is saved)
            if (fault == "palette")   // [favorites] the palette with two starred commands and one run lately (this run only: nothing is saved)
            {
                var some = PaletteCommands().Where(c => !c.OnlyWhenAsked).ToList();
                foreach (var c in some.Skip(5).Take(2)) AppSettings.Current.FavoriteCommands.Add(PaletteMatch.Key(c));
                if (some.Count > 9) AppSettings.Current.RecentCommands.Add(PaletteMatch.Key(some[9]));
                OpenPalette();
            }
            if (fault == "palette-settings")   // [ayar-arama] the settings the palette finds, asked for by a word
            {
                var found = SettingsCommands().ToList();
                if (App.SnapshotPath != null)
                    File.WriteAllText(Path.ChangeExtension(App.SnapshotPath, ".txt"), $"settings commands: {found.Count}\n" + string.Join("\n", found.Select(c => (c.OnlyWhenAsked ? "  " : "") + c.Title)));
                _palette.Open(PaletteCommands, "tema", _current);
            }
            if (fault != null && fault.StartsWith("learning:", StringComparison.Ordinal) && int.TryParse(fault.Substring(9), out int learnLevel)) StartLearningGuide(learnLevel);   // [learning]
            if (fault is "debug-e2e" or "debug-registers" or "debug-memory" or "debug-timeline" or "debug-timeline-scope" or "debug-unified" && App.SnapshotPath != null) App.SnapshotHold = RunDebugCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"), fault.Substring("debug-".Length));   // [debug]
            if (fault == "tabs" && App.SnapshotPath != null) RunTabsCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [tabs]
            if (fault == "part-tabs" && App.SnapshotPath != null) RunPartTabsCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [parca-sekme]
            if (fault == "template-split" && App.SnapshotPath != null) File.WriteAllText(Path.ChangeExtension(App.SnapshotPath, ".txt"), TemplateProject.Check());   // [montaj-ortami]
            if (fault == "timeline" && App.SnapshotPath != null)   // [yuk-cizelgesi]
            {
                string log = Path.ChangeExtension(App.SnapshotPath, ".txt");
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    NewWorld(WorldPage.TimelineSample());
                    _world.PrepareSavedWorldSnapshot(null, null);
                    UpdateLayout();
                    File.WriteAllText(log, _world.CheckLoads());
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }

            if (fault == "pull" && App.SnapshotPath != null)   // [elle-cekme]
            {
                string log = Path.ChangeExtension(App.SnapshotPath, ".txt");
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    NewWorld(WorldPage.TimelineSample());
                    _world.PrepareSavedWorldSnapshot(null, null);
                    UpdateLayout();
                    File.WriteAllText(log, _world.CheckPull());
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }

            if (fault == "keys" && App.SnapshotPath != null) RunKeysCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [keys]
            if (fault == "upgrade" && App.SnapshotPath != null) RunUpgradeCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [proje-donusturme]
            if (fault == "debug-e2e-circuit" && App.SnapshotPath != null) RunCircuitDebugCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));
            if (fault == "debug-e2e-fast" && App.SnapshotPath != null) RunFastDebugCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [d8-7]
            if (fault == "debug-chip" && App.SnapshotPath != null) RunChipPanelCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [d8-9]
            if (fault == "new-project-results" && App.SnapshotPath != null) RunNewProjectResultsCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [api-yeni-proje]
            if (fault == "learning-e2e" && App.SnapshotPath != null) RunLearningCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [learning]
            if (fault == "tutorials-e2e" && App.SnapshotPath != null) RunTutorialCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"));   // [egitim-projeleri]
            if (fault != null && fault.StartsWith("guide-e2e", StringComparison.Ordinal) && App.SnapshotPath != null)   // guide-e2e[-hand][:N] — N steps only
            {
                bool byHand = fault.StartsWith("guide-e2e-hand", StringComparison.Ordinal);   // [k27] the arm opened by hand, the first step skipped
                string rest = fault.Substring(byHand ? 14 : 9);
                RunGuideCheck(Path.ChangeExtension(App.SnapshotPath, ".txt"), rest.Length > 1 && int.TryParse(rest.Substring(1), out int steps) ? steps : int.MaxValue, byHand);
            }
            if (fault == "check-demo")
            {
                LoadCheckDemo();   // [integrity] the project check's window on a project from another computer
                CheckProject(quiet: false);
            }

            if (fault == "problems-check")
            {
                LoadCheckDemo();   // [problems] the project check's findings in the Problems panel
                SnapshotProblemsAfterCheck();
            }

            if (fault == "check-montaj")
            {
                LoadMontajCheckDemo();   // [integrity] the check's window on a project its Montaj is behind
                CheckProject(quiet: false);
            }

            if (fault == "versions-demo") LoadVersionsDemo();   // [versions]
            if (fault == "versions-compare") LoadVersionsDemo(true);   // [d16-9]
            if (fault == "pcb-boards") _pcb.SnapshotBoardEdits();   // [b48-ikinci-kart]
            if (fault is "pcb-panel" or "pcb-harnesses") _pcb.SnapshotBoards(fault == "pcb-harnesses");   // [cok-kart] the front-panel example
            if (fault == "project-map") ShowProjectMap();   // [l11] the open file's folder as a map
            if (fault == "events-narrow") _world.SnapshotEvents();   // [b56-arayuz-kucukler] the events in a side panel
            if (fault == "inspector-tab") _world.SnapshotInspectorTab();   // [k16] Tab out of an edited field
            if (fault == "add-search") _world.SnapshotAddSearch();   // [men-bos] the World's Add menu, searched
            if (fault == "tape-brush") _world.SnapshotTapeBrush();   // [fir-serit] a tape drawn with the track brush
            if (fault == "liquid-brush") _world.SnapshotLiquidBrush();   // [fir-sivi] a glass filled and a layer poured with the liquid brush
            if (fault == "heat-brush") _world.SnapshotHeatBrush();   // [fir-isi] a stroke of the heat brush
            if (fault == "joint-highlight") _world.SnapshotJointHighlight();   // [baglantilar] a joint row clicked
            if (fault == "select-brush") _world.SnapshotSelectBrush();   // [fir-secim] a stroke of the selection brush
            if (fault == "pie") _world.SnapshotPie();   // [men-pasta] the view pie held open
            if (fault == "board-cross") _world.SnapshotBoardCross();   // [l8-l9] a part picked elsewhere, lit on its board

            if (fault == "check-notice")
            {
                LoadCheckDemo();   // [integrity] the notice after opening it
                CheckProject(quiet: true);
            }

            if (fault == "montaj-dialog")
            {
                // [assembly] The Montaj set-up window with a second project open beside this one.
                var first = W.DesignDocument;
                W.Load(RobotTwin.CoreSim.Mechanics.VehicleTemplates.LineFollower(W.Library), null);
                W.Activate(first);
                Shell.MontajDialog.SnapshotPreview = true;
                try { Shell.MontajDialog.Ask(this, W, first, _model.PartCount() > 0 ? _model.PartCount() : 10, true); }
                finally { Shell.MontajDialog.SnapshotPreview = false; }
            }
            // The debugger check opened its own world above: the page's template preparation would replace it with the
            // first template ("debug-e2e" names none) and the upload would restart that one.
            if (page == "world" && fault != null && (fault.Split('#')[0].EndsWith(".urdf", StringComparison.OrdinalIgnoreCase) || fault.Split('#')[0].EndsWith(".xacro", StringComparison.OrdinalIgnoreCase)))
            {
                // [urdf] --fault <file.urdf|file.xacro>[#link]: the robot in a world of its own, that link selected.
                string file = fault.Split('#')[0];
                NewWorld(WorldDocument.Empty(Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file))));
                _world.ImportRobot(file, quiet: true);
                if (fault.Contains('#') && W.ActiveWorld?.Objects.FirstOrDefault(o => o.Name == fault.Split('#')[1]) is { } link) _world.Scene.Select(link.Id);
                _world.RobotSnapshot();   // --arm gripper --arm-target x,y,z --arm-preview: its kinematics
            }
            else if (page == "world" && fault != null && fault.Split('#')[0].EndsWith(".rwworld", StringComparison.OrdinalIgnoreCase))
            {
                // --fault <file.rwworld>[#object] [--simulate s]: a saved world, that object selected, run for s seconds.
                NewWorld(WorldDocument.Load(fault.Split('#')[0]));
                _world.PrepareSavedWorldSnapshot(fault.Contains('#') ? fault.Split('#')[1] : null, simulate);
            }
            else if (page == "world" && fault is not ("debug-e2e" or "debug-registers" or "debug-timeline" or "debug-timeline-scope")) _world.PrepareSnapshot(fault, simulate);
            if (page == "help") _help?.PrepareSnapshot(fault);

            if (page == "schematic" && simulate != null && double.TryParse(simulate, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds))
            {
                _schematic.PrepareSnapshotCircuit(fault);
                if (W.Simulation.Start())
                {
                    _schematic.PrepareSnapshotSimulation(fault);
                    W.Simulation.Pause();
                    for (int i = 0; i < Math.Max(1, (int)(seconds / 2e-3)); i++) W.Simulation.StepOnce(2e-3);
                    _schematic.FinishSnapshot(fault);
                }
            }

            if (page == "schematic" && simulate == null) _schematic.PrepareEditorSnapshot(fault);

            if (fault == "split")
            {
                ShowSplit(page == "pcb" ? "schematic" : "pcb");
            }
        }
    }
}
