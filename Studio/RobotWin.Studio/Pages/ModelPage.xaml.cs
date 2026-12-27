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
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Modeling;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// "Parça" page (modelling): a Blender-style 3D modelling workspace for robot parts (chassis,
    /// brackets, arms, enclosures, wheels) that can be sent to the world as model objects.
    /// </summary>
    public partial class ModelPage : UserControl
    {
        private readonly MainWindow? _main;
        private readonly ModelEditor _ed = new ModelEditor();
        private readonly ModelViewport _vp;

        public ModelPage()
        {
            InitializeComponent();
            _vp = new ModelViewport(_ed);
            ViewHost.Children.Add(_vp);
            InitDock();
            InitToolStrip();
            _vp.ContextMenuRequested += p => ShowContextMenu();
            _vp.ViewChanged += () => { };
            _ed.Changed += OnEditorChanged;
            _ed.StatusChanged += s => Workspace.Current.Status = s;   // [b56-arayuz-kucukler] the window's status line: a second one stood over it
            PreviewKeyDown += OnKeys;
            PreviewKeyUp += OnKeysUp;   // [parca-pasta]
            BuildLibrary();
            HookLibraryDrop();   // [model-kutuphane] a tile dropped on the view is added there
            InitBars();   // [b19-yogunluk] Pages/ModelPage.Bars.cs
            OnEditorChanged(ModelChange.All);
            Loaded += (_, _) =>
            {
                if (_ed.Doc.Objects.Count == 0 && !_loadedOnce)
                {
                    _loadedOnce = true;
                    _vp.FrameAll();
                }
            };
        }

        public ModelPage(MainWindow main) : this()
        {
            _main = main;
        }

        private bool _loadedOnce;

        // [overlays] the tool shelf as the World view's tool strip: on the view's left edge, dragged by its handle (Shell/PageOverlays.cs)
        private Shell.OverlayHost? _overlays;

        /// <summary>[workspaces] The tool strip over the part.</summary>
        public Shell.OverlayHost? ToolOverlays => _overlays;
        private Shell.SceneOverlay? _toolsOverlay;

        private void InitToolStrip()
        {
            var items = Shell.PageOverlays.ItemsOf((Panel)ToolShelf.Child);
            items.AddRange(BuildEditShelf());   // [ui-parca-islem-seridi] the mesh operations, shown in edit mode
            ToolShelf.Visibility = Visibility.Collapsed;
            _toolsOverlay = new Shell.SceneOverlay("tools", "Araçlar", (System.Windows.Media.Geometry)FindResource("I.Pointer"), o => Shell.PageOverlays.Strip(o, items));
            _overlays = Shell.PageOverlays.Attach((Panel)ToolShelf.Parent, "model", "tools:Left:40:40:Vertical:0:1:Left", new[] { _toolsOverlay }, column: 2);
        }

        /// <summary>The editor behind the page (document, selection, undo).</summary>
        public ModelEditor Editor => _ed;

        /// <summary>[egitim-projeleri] A primitive added as the Add panel adds it (the tutorial's button).</summary>
        // the editor's own way: its name in the language in use ("Box", not "Kutu"), edit mode left, selected
        internal void AddPrimitiveForGuide(RobotTwin.CoreSim.Modeling.PrimitiveKind kind) =>
            _ed.AddPrimitive(kind, RobotTwin.CoreSim.Mechanics.Vec3.Zero);

        private Window? Owner => Window.GetWindow(this);

        // ================================================================ editor → UI

        private void OnEditorChanged(ModelChange change)
        {
            ModeObject.IsChecked = _ed.Mode == EditorMode.Object;
            ModeEdit.IsChecked = _ed.Mode == EditorMode.Edit;
            ElementBar.Visibility = _ed.Mode == EditorMode.Edit ? Visibility.Visible : Visibility.Collapsed;
            ShowEditShelf(_ed.Mode == EditorMode.Edit);   // [ui-parca-islem-seridi] Pages/ModelPage.EditShelf.cs
            ElVertex.IsChecked = _ed.Element == ElementMode.Vertex;
            ElEdge.IsChecked = _ed.Element == ElementMode.Edge;
            ElFace.IsChecked = _ed.Element == ElementMode.Face;
            SyncBars();
            SnapToggle.IsChecked = _ed.SnapOn;
            UndoButton.IsEnabled = _ed.CanUndo;
            RedoButton.IsEnabled = _ed.CanRedo;
            if (!_scrubbing)
            {
                BuildOutliner();
                BuildProperties();
                BuildHistoryPanel();   // [ui-cad-gecmis]
            }

            UpdateHint();
            if ((change & ModelChange.Geometry) != 0) StudyGeometryChanged();   // [part-study] Pages/ModelPage.Study.cs
            // an undo or a redo puts the study back too: its panel showed the undone values until rebuilt
            if (change == ModelChange.All && !_scrubbing && _studyOn) BuildStudy();
            else if (_studyOn) DrawLoads();   // [yuk-oklari] the part moved or another one is picked
        }

        /// <summary>[b55-tek-ad] The part's counts for the window's status line: its parts (and the objects under them), what is picked, its triangles.</summary>
        internal string Counts { get; private set; } = string.Empty;

        internal event EventHandler? Counted;

        /// <summary>"10 parts", or "3 parts · 12 objects" when some have others under them: every place counts them alike.</summary>
        private string PartsText()
        {
            int all = _ed.Doc.Objects.Count, parts = _ed.Doc.Objects.Count(o => o.ParentId == null);   // [assembly] every root is a part of its own
            string text = parts == 1 ? Lang.T("1 parça") : Lang.T($"{parts} parça");
            return parts == all ? text : text + " · " + Lang.T($"{all} nesne");
        }

        private void UpdateHint()
        {
            int tris = 0;
            foreach (var o in _ed.Doc.Objects.Where(o => o.Visible))
            {
                foreach (var f in o.LocalMesh().Faces) tris += f.Length - 2;
            }

            string sel = _ed.Mode == EditorMode.Edit && _ed.EditMesh != null
                ? Lang.T($"Nokta {_ed.SelectedVertexSet().Count}/{_ed.EditMesh.Vertices.Count} · Yüz {_ed.SelectedFaceList().Count}/{_ed.EditMesh.Faces.Count}")
                : PartsText() + (_ed.Selected.Count > 0 ? " · " + Lang.T($"{_ed.Selected.Count} seçili") : string.Empty);
            Counts = sel + " · " + Lang.T($"Üçgen {tris:N0}");
            Counted?.Invoke(this, EventArgs.Empty);
            SyncTab();
        }

        // ================================================================ [parca-sekme] the part's tab

        private OpenDocument? _tab;

        /// <summary>The part tab shown here; null before one was, or after it was closed.</summary>
        public OpenDocument? Tab => _tab != null && Workspace.Current.Documents.Contains(_tab) ? _tab : null;

        /// <summary>Nothing in hand: a new part, untouched (an opened file takes its tab's place).</summary>
        public bool IsBlank => _ed.FilePath == null && !_ed.IsDirty && _ed.Doc.Objects.Count == 0;

        /// <summary>
        /// Shows a part tab: the part in hand is kept in its own tab (undo and all), this one's is brought back, or read in
        /// (a file's part the main window loaded into it), or a new part.
        /// </summary>
        public void ShowTab(OpenDocument doc)
        {
            if (ReferenceEquals(Tab, doc)) return;
            if (Tab is { } shown) shown.PartState = _ed.Stash();
            _vp.EndSurfacePick();
            _tab = doc;
            switch (doc.PartState)
            {
                case ModelEditor.State kept:
                    _ed.Restore(kept);
                    break;
                case ModelDocument read:
                    _ed.Load(read, doc.FilePath);
                    if (doc.FilePath != null)
                    {
                        RobotWin.Studio.Shell.RecentFiles.Add(doc.FilePath);   // [home] [l11] a part opened here is a recent document too
                        _ed.Status($"Açıldı: {Path.GetFileName(doc.FilePath)} · {read.Objects.Count} nesne");
                    }

                    break;
                default:
                    _ed.Load(ModelEditor.NewDocument(), null);
                    break;
            }

            doc.PartState = null;
            _vp.FrameAll();
            UpdateHint();
        }

        /// <summary>The part kept by a tab that is not in front (null for the one shown here, whose part is the editor's).</summary>
        public static ModelDocument? KeptIn(OpenDocument doc) => doc.PartState switch
        {
            ModelEditor.State kept => kept.Document,
            ModelDocument read => read,
            _ => null
        };

        /// <summary>The tab says what the editor holds: unsaved or not, the part's name, the file a save wrote.</summary>
        private void SyncTab()
        {
            if (Tab is not { } tab) return;
            tab.IsDirty = IsDirty;
            if (!string.Equals(tab.FilePath, _ed.FilePath, StringComparison.OrdinalIgnoreCase)) tab.FilePath = _ed.FilePath;
            tab.PartTitle = _ed.Doc.Title;
        }

        // ================================================================ keyboard

        private void OnKeys(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox) return;
            if (Shell.Pressing.Owns(e)) return;   // [b63-klavye] a button or a row the keyboard went to keeps Enter, Space, Tab and the arrows
            if (_pie?.IsOpen == true)
            {
                if (!e.IsRepeat) _pie.Press(e.Key == Key.System ? e.SystemKey : e.Key);
                e.Handled = true;
                return;
            }

            if (_vp.HandleModalKey(e))
            {
                e.Handled = true;
                return;
            }

            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            if (Shell.Shortcuts.WindowOwns(Shell.PageShortcuts.Model, key, mods)) return;   // [keys] Ctrl+K, Ctrl+W, Ctrl+1 …
            // [keys] a key the user moved a tool to becomes the tool's own key; the tool's old key does nothing
            if (!Shell.Shortcuts.Translate(Shell.PageShortcuts.Model, ref key, ref mods))
            {
                e.Handled = true;
                return;
            }

            bool ctrl = mods.HasFlag(ModifierKeys.Control), shift = mods.HasFlag(ModifierKeys.Shift), alt = mods.HasFlag(ModifierKeys.Alt);
            bool edit = _ed.Mode == EditorMode.Edit;
            bool handled = true;
            switch (key)
            {
                case Key.Z when ctrl && shift:
                case Key.Y when ctrl:
                    _ed.Redo();
                    break;
                case Key.Z when ctrl:
                    _ed.Undo();
                    break;
                case Key.S when ctrl:
                    Save(shift);
                    break;
                case Key.Z when alt:
                    SetShading(_ed.Shading == ShadingMode.XRay ? ShadingMode.Solid : ShadingMode.XRay);
                    break;
                case Key.Z when shift:
                    SetShading(_ed.Shading == ShadingMode.Wireframe ? ShadingMode.Solid : ShadingMode.Wireframe);
                    break;
                case Key.Z:
                    if (!e.IsRepeat) OpenPie(ViewPie(), e.Key == Key.System ? e.SystemKey : e.Key);   // [parca-pasta] held, or tapped
                    break;
                case Key.Q when mods == ModifierKeys.None:
                    if (!e.IsRepeat) OpenPie(ToolPie(), e.Key == Key.System ? e.SystemKey : e.Key);
                    break;
                case Key.O when edit && !ctrl && !shift && !alt:   // [proportional] Blender's O
                    _vp.ToggleProportional();
                    break;
                case Key.Tab when !ctrl:
                    _ed.ToggleEditMode();
                    break;
                case Key.N when !ctrl && !shift && !alt:   // [nt] Blender's N: the side panel (outliner, properties) in and out
                    ToggleSidePane();
                    break;
                case Key.T when !ctrl && !shift && !alt:   // [nt] Blender's T: the tool shelf
                    if (_toolsOverlay != null && _overlays != null)
                    {
                        _toolsOverlay.Shown = !_toolsOverlay.Shown;
                        _overlays.Changed();
                        _ed.Status(Lang.T(_toolsOverlay.Shown ? "Araç rafı açık (T)" : "Araç rafı gizli (T)"));
                    }
                    break;
                case Key.A when shift:
                    ShowAddMenu();
                    break;
                case Key.A when ctrl:
                    if (!edit) _ed.ApplyTransform();
                    break;
                case Key.A when alt:
                    _ed.DeselectAll();
                    break;
                case Key.A:
                    _ed.SelectAll();
                    break;
                case Key.I when ctrl:
                    _ed.InvertSelection();
                    break;
                case Key.G:
                    _vp.StartModal(ModalKind.Move);
                    break;
                case Key.R when ctrl && edit:
                    _vp.StartModal(ModalKind.LoopCut);
                    break;
                case Key.L when edit:
                    _ed.SelectLinked();
                    _vp.RefreshEditMesh();
                    break;
                case Key.Add when ctrl && edit:
                case Key.Subtract when ctrl && edit:
                    _ed.GrowSelection(key == Key.Add);
                    _vp.RefreshEditMesh();
                    break;
                case Key.B when ctrl && edit:
                    _vp.StartModal(ModalKind.Bevel);
                    break;
                case Key.K:
                    _vp.StartModal(ModalKind.Knife);
                    break;
                case Key.R:
                    _vp.StartModal(ModalKind.Rotate);
                    break;
                case Key.S:
                    _vp.StartModal(ModalKind.Scale);
                    break;
                case Key.E when edit:
                    _vp.StartModal(ModalKind.Extrude);
                    break;
                case Key.I when edit:
                    _vp.StartModal(ModalKind.Inset);
                    break;
                case Key.D when (shift || ctrl) && !edit:   // [ortak-tus] Ctrl+D as on the other pages
                    DuplicateAndMove();
                    break;
                case Key.J when ctrl:
                    _ed.Join();
                    break;
                case Key.P when ctrl:
                    _ed.ParentToActive();
                    break;
                case Key.P when alt:
                    _ed.ClearParent();
                    break;
                case Key.P when edit:
                    _ed.Separate();
                    break;
                case Key.X:
                case Key.Delete:
                    if (edit) _ed.DeleteElements();
                    else _ed.DeleteSelected();
                    break;
                case Key.H when alt:
                    _ed.UnhideAll();
                    break;
                case Key.H when shift:
                    _ed.HideSelected(true);
                    break;
                case Key.H:
                    _ed.HideSelected();
                    break;
                case Key.M when edit:
                    _ed.MergeAtCenter();
                    break;
                case Key.F when ctrl:   // [ortak-tus]
                    _dock?.Reveal("outliner");
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        OutlinerSearch.Focus();
                        OutlinerSearch.SelectAll();
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                    break;
                case Key.F when edit:
                    _ed.Fill();
                    break;
                case Key.N when shift && edit:
                    _ed.RecalculateNormals();
                    break;
                case Key.F2:
                    StartRename(_ed.ActiveId);
                    break;
                case Key.W:
                    SetTool(ModelTool.Select);
                    break;
                case Key.Escape:
                    if (_ed.Tool == ModelTool.Measure)
                    {
                        _vp.ClearMeasure();
                        SetTool(ModelTool.Select);
                    }
                    else handled = false;

                    break;
                case Key.Home:
                    _vp.FrameAll();
                    break;
                case Key.Decimal:
                case Key.OemPeriod when !shift:
                    _vp.FrameSelected();
                    break;
                case Key.NumPad1:
                    _vp.ViewFront(ctrl);
                    break;
                case Key.NumPad3:
                    _vp.ViewRight(ctrl);
                    break;
                case Key.NumPad7:
                    _vp.ViewTop(ctrl);
                    break;
                case Key.NumPad5:
                    _vp.ToggleOrtho();
                    break;
                case Key.D1 when edit && mods == ModifierKeys.None:
                    _ed.SetElementMode(ElementMode.Vertex);
                    break;
                case Key.D2 when edit && mods == ModifierKeys.None:
                    _ed.SetElementMode(ElementMode.Edge);
                    break;
                case Key.D3 when edit && mods == ModifierKeys.None:
                    _ed.SetElementMode(ElementMode.Face);
                    break;
                case Key.D1 when mods == ModifierKeys.None:
                    _vp.ViewFront(ctrl);
                    break;
                case Key.D3 when mods == ModifierKeys.None:
                    _vp.ViewRight(ctrl);
                    break;
                case Key.D7 when mods == ModifierKeys.None:
                    _vp.ViewTop(ctrl);
                    break;
                case Key.D5 when mods == ModifierKeys.None:
                    _vp.ToggleOrtho();
                    break;
                default:
                    handled = false;
                    break;
            }

            if (handled) e.Handled = true;
        }

        // ================================================================ toolbar

        private void OnUndo(object sender, RoutedEventArgs e) => _ed.Undo();
        private void OnRedo(object sender, RoutedEventArgs e) => _ed.Redo();

        private void OnModeObject(object sender, RoutedEventArgs e)
        {
            if (_ed.Mode == EditorMode.Edit) _ed.ToggleEditMode();
        }

        private void OnModeEdit(object sender, RoutedEventArgs e)
        {
            if (_ed.Mode == EditorMode.Object) _ed.ToggleEditMode();
            if (_ed.Mode == EditorMode.Object) ModeObject.IsChecked = true;
        }

        private void OnElement(object sender, RoutedEventArgs e) =>
            _ed.SetElementMode((ElementMode)int.Parse((string)((FrameworkElement)sender).Tag, CultureInfo.InvariantCulture));

        private void SetShading(ShadingMode mode)
        {
            _ed.Shading = mode;
            _ed.Notify(ModelChange.Geometry | ModelChange.View);
        }

        private void SetWireOverlay(bool on)
        {
            _ed.WireOverlay = on;
            _ed.Notify(ModelChange.View);
        }

        private void OnSnapToggle(object sender, RoutedEventArgs e)
        {
            _ed.SnapOn = SnapToggle.IsChecked == true;
            _ed.Status(_ed.SnapOn ? $"Izgaraya yapışma açık ({_ed.Doc.GridMm:0.###} mm, Ctrl geçici kapatır)" : "Izgaraya yapışma kapalı (Ctrl basılıyken adım adım)");
        }

        private void OnGridSize(object sender, SelectionChangedEventArgs e)
        {
            if (GridBox.SelectedItem is ComboBoxItem it && double.TryParse((string)it.Tag, NumberStyles.Float, CultureInfo.InvariantCulture, out double g))
            {
                _ed.Doc.GridMm = g;
            }
        }

        private void OnTool(object sender, RoutedEventArgs e)
        {
            var tool = (string)((FrameworkElement)sender).Tag switch
            {
                "Move" => ModelTool.Move,
                "Rotate" => ModelTool.Rotate,
                "Scale" => ModelTool.Scale,
                "Measure" => ModelTool.Measure,
                _ => ModelTool.Select
            };
            SetTool(tool);
        }

        private void SetTool(ModelTool tool)
        {
            _ed.Tool = tool;
            _vp.Disarm();
            ToolSelect.IsChecked = tool == ModelTool.Select;
            ToolMove.IsChecked = tool == ModelTool.Move;
            ToolRotate.IsChecked = tool == ModelTool.Rotate;
            ToolScale.IsChecked = tool == ModelTool.Scale;
            ToolMeasure.IsChecked = tool == ModelTool.Measure;
            if (tool != ModelTool.Measure) _vp.ClearMeasure();
            else _ed.Status("Ölç");
            _vp.RefreshOverlays();
        }

        private void OnAddMenu(object sender, RoutedEventArgs e) => ShowAddMenu(sender as UIElement);

        // ================================================================ menus

        private static MenuItem Item(string header, string? gesture, Action action, bool enabled = true)
        {
            var m = new MenuItem { Header = header, InputGestureText = gesture ?? string.Empty, IsEnabled = enabled };
            m.Click += (_, _) => action();
            return m;
        }

        private static TextBlock MenuTitle(string text) => new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = (Brush)Application.Current.FindResource("B.TextMuted"),
            Margin = new Thickness(10, 6, 10, 4),
            IsHitTestVisible = false
        };

        private void Open(ContextMenu menu, UIElement? target = null)
        {
            menu.PlacementTarget = target ?? _vp;
            menu.Placement = target != null ? PlacementMode.Bottom : PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        /// <summary>Where new objects appear: on the floor below the view centre, snapped to the grid.</summary>
        private Vec3 DropPoint()
        {
            double g = Math.Max(1, _ed.Doc.GridMm);
            var t = _vp.Cam.Target;
            return new Vec3(Math.Round(t.X / g) * g, Math.Round(t.Y / g) * g, 0);
        }

        /// <summary>[model-kutuphane] The + button and Shift+A: the Add panel (Pages/ModelPage.Library.cs).</summary>
        private void ShowAddMenu(UIElement? target = null) => ShowAddPanel(target);

        private void AddPrimitive(PrimitiveKind kind)
        {
            _ed.AddPrimitive(kind, DropPoint());
        }

        private void AddPart(string id, RobotTwin.CoreSim.Mechanics.Vec3? at = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var added = _ed.AddPart(id, at ?? DropPoint());
            if (added.Count > 0) _ed.Status($"{added[0].Name} eklendi ({sw.ElapsedMilliseconds} ms)");
        }

        private void ShowContextMenu()
        {
            var menu = new ContextMenu();
            if (_ed.Mode == EditorMode.Edit)
            {
                menu.Items.Add(MenuTitle("Ağ düzenleme"));
                menu.Items.Add(Item("Çıkar (extrude)", "E", () => _vp.Arm(ModalKind.Extrude)));
                menu.Items.Add(Item("İçe kaydır (inset)", "I", () => _vp.Arm(ModalKind.Inset)));
                menu.Items.Add(Item("Alt böl", null, _ed.Subdivide));
                foreach (var (axisName, axis) in SpinAxes)   // [spin]
                    menu.Items.Add(Item($"Döndürerek çoğalt · {axisName} ekseni…", null, () => SpinDialog(axisName, axis)));
                menu.Items.Add(Item("Yumuşat (Catmull–Clark)", null, _ed.SmoothSubdivide));
                menu.Items.Add(Item("Yüz oluştur", "F", _ed.Fill));
                menu.Items.Add(new Separator());
                menu.Items.Add(Item("Merkezde birleştir", "M", _ed.MergeAtCenter));
                menu.Items.Add(Item("Mesafeye göre birleştir…", null, () =>
                {
                    var r = ParamDialog.Show(Owner, "Mesafeye göre birleştir", "", ("Mesafe (mm)", 0.01));
                    if (r != null) _ed.MergeByDistance(Math.Max(0, r[0]));
                }));
                menu.Items.Add(Item("Üçgenlere böl", null, _ed.TriangulateFaces));
                menu.Items.Add(Item("Normalleri dışa çevir", "Shift+N", _ed.RecalculateNormals));
                menu.Items.Add(Item("Normalleri ters çevir", null, _ed.FlipNormals));
                menu.Items.Add(Item("Seçimi ayrı nesne yap", "P", _ed.Separate));
                menu.Items.Add(new Separator());
                menu.Items.Add(Item("Sil", "X", _ed.DeleteElements));
                menu.Items.Add(Item("Nesne moduna dön", "Tab", _ed.ToggleEditMode));
                Open(menu);
                return;
            }

            bool any = _ed.Selected.Count > 0;
            bool two = _ed.Selected.Count >= 2;
            menu.Items.Add(MenuTitle(any ? (_ed.Active?.Name ?? "Nesne") : "Nesne"));
            menu.Items.Add(Item("Birleşim (∪)", null, () => _ed.Boolean(BooleanOp.Union), two));
            menu.Items.Add(Item("Fark (−) · etkin nesneden çıkar", null, () => _ed.Boolean(BooleanOp.Difference), two));
            menu.Items.Add(Item("Kesişim (∩)", null, () => _ed.Boolean(BooleanOp.Intersection), two));
            menu.Items.Add(Item("Gövdeleri karşılaştır…", null, CompareBodies, _ed.SelectedObjects.Count(o => !o.IsReference) == 2));   // [compare]
            menu.Items.Add(Item("Tek ağda birleştir", "Ctrl+J", _ed.Join, two));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Çoğalt", "Shift+D", () =>
            {
                if (_ed.DuplicateSelected()) _vp.StartModalAfterDuplicate();
            }, any));
            menu.Items.Add(Item("Ayna kopyası · X (sağ/sol)", null, () => _ed.MirrorCopy(Axis.X), any));
            menu.Items.Add(Item("Ayna kopyası · Y (ön/arka)", null, () => _ed.MirrorCopy(Axis.Y), any));
            menu.Items.Add(Item("Ayna kopyası · Z (alt/üst)", null, () => _ed.MirrorCopy(Axis.Z), any));
            var mirrorPlane = _ed.SelectedReferences(ReferenceKind.Plane);
            if (mirrorPlane.Count == 1)   // [refgeom] across the selected reference plane
                menu.Items.Add(Item($"Ayna kopyası · {mirrorPlane[0].Name} düzlemine göre", null, () => _ed.MirrorAcross(mirrorPlane[0]), _ed.SelectedObjects.Any(o => !o.IsReference)));
            menu.Items.Add(Item("Yerinde aynala · X", null, () => _ed.MirrorInPlace(Axis.X), any));
            menu.Items.Add(Item("Doğrusal dizi…", null, LinearArrayDialog, any));
            menu.Items.Add(Item("Dairesel dizi…", null, CircularArrayDialog, any));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Düzenleme modu", "Tab", _ed.ToggleEditMode, _ed.Active != null));
            menu.Items.Add(Item("Ağa dönüştür", null, _ed.ConvertToMesh, _ed.SelectedObjects.Any(o => o.Primitive != null)));
            menu.Items.Add(Item("Döndürme ve ölçeği uygula", "Ctrl+A", _ed.ApplyTransform, any));
            menu.Items.Add(Item("Orijini geometriye taşı", null, _ed.OriginToGeometry, any));
            menu.Items.Add(Item("Yumuşak gölgelendir", null, () => _ed.SetSmooth(true), any));
            menu.Items.Add(Item("Düz gölgelendir", null, () => _ed.SetSmooth(false), any));
            menu.Items.Add(Item("Etkin nesneye bağla (ebeveyn)", "Ctrl+P", _ed.ParentToActive, two));
            menu.Items.Add(Item("Ebeveyn bağını kaldır", "Alt+P", _ed.ClearParent, _ed.SelectedObjects.Any(o => o.ParentId != null)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Yeniden adlandır", "F2", () => StartRename(_ed.ActiveId), _ed.Active != null));   // [ux] not only by F2 or a double click
            menu.Items.Add(Item("Gizle", "H", () => _ed.HideSelected(), any));
            menu.Items.Add(Item("Hepsini göster", "Alt+H", _ed.UnhideAll, _ed.Doc.Objects.Any(o => !o.Visible)));
            menu.Items.Add(Item("Seçimi çerçevele", "Numpad .", _vp.FrameSelected, any));
            menu.Items.Add(Item("Montaja gönder (her parça ayrı)", null, () => SendToAssembly(), _ed.Doc.Objects.Count > 0));
            menu.Items.Add(Item("Test dünyasına tek gövde olarak koy (engel, rampa …)", null, () => SendToWorld(), _ed.Doc.Objects.Count > 0));
            menu.Items.Add(Item("Sil", "X", _ed.DeleteSelected, any));
            Open(menu);
        }

        private void LinearArrayDialog()
        {
            var b = ModelOps.WorldBounds(_ed.Doc, _ed.SelectedRoots());
            var r = ParamDialog.Show(Owner, "Doğrusal dizi", "",
                ("Adet (toplam)", 4), ("Aralık X", Math.Round(b.Size.X + 5, 2)), ("Aralık Y", 0), ("Aralık Z", 0));
            if (r == null) return;
            _ed.ArrayLinear((int)Math.Round(r[0]), new Vec3(r[1], r[2], r[3]));
        }

        private void CircularArrayDialog()
        {
            var axes = _ed.SelectedReferences(ReferenceKind.Axis);
            if (axes.Count == 1)
            {
                // [refgeom] about the selected reference axis
                var ra = ParamDialog.Show(Owner, "Dairesel dizi", "", ("Adet (toplam)", 6), ("Toplam açı (°)", 360));
                if (ra != null) _ed.ArrayCircularAbout((int)Math.Round(ra[0]), ra[1], axes[0]);
                return;
            }

            var r = ParamDialog.Show(Owner, "Dairesel dizi", "",
                ("Adet (toplam)", 6), ("Toplam açı (°)", 360), ("Merkez X (mm)", 0), ("Merkez Y (mm)", 0));
            if (r == null) return;
            _ed.ArrayCircular((int)Math.Round(r[0]), r[1], Axis.Z, new Vec3(r[2], r[3], 0));
        }

        // ================================================================ files

        /// <summary>[proje] Whether the part open here is the file at <paramref name="path"/>.</summary>
        public bool Holds(string path)
        {
            if (_ed.FilePath == null) return false;
            try
            {
                return string.Equals(Path.GetFullPath(_ed.FilePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>
        /// [proje] The part open here was renamed in the explorer: it goes on under the new name (a save wrote the old
        /// file again, and the project had the part twice).
        /// </summary>
        public void FollowRename(string to)
        {
            _ed.FilePath = to;
            _ed.Doc.Title = Path.GetFileNameWithoutExtension(to);
            UpdateHint();
        }

        /// <summary>[proje] The part open here was deleted in the explorer: the page starts empty (a save brought it back).</summary>
        public void FollowDelete()
        {
            _tab = null;
            _ed.Load(ModelEditor.NewDocument(), null);
            _vp.FrameAll();
            UpdateHint();
        }

        /// <summary>[proje] Unsaved work on the part open here (the explorer asks before renaming or deleting it).</summary>
        public bool IsDirty => _ed.IsDirty && _ed.Doc.Objects.Count > 0;

        /// <summary>Opens a .rwmodel (replacing the model) or imports a mesh file into it.</summary>
        public void OpenFile(string path)
        {
            if (!string.Equals(Path.GetExtension(path), ModelDocument.Extension, StringComparison.OrdinalIgnoreCase))
            {
                _ = ImportMeshes(new[] { path });
                return;
            }

            if (Window.GetWindow(this) is MainWindow main) main.OpenPart(path);   // [parca-sekme] in a tab of its own
        }

        /// <summary>Saves the part shown (the window's Save and Save as while this page is in front).</summary>
        public bool SaveFile(bool saveAs) => Save(saveAs);

        private bool Save(bool saveAs)
        {
            _ed.FlushEditMesh();
            string? path = _ed.FilePath;
            if (saveAs || path == null)
            {
                var dlg = new SaveFileDialog
                {
                    Filter = RobotWin.Studio.Shell.Lang.Filter("RobotWin modeli (*.rwmodel)|*.rwmodel"),
                    FileName = SafeName(_ed.Doc.Title) + ModelDocument.Extension
                };
                if (dlg.ShowDialog(Owner) != true) return false;
                path = dlg.FileName;
                _ed.Doc.Title = Path.GetFileNameWithoutExtension(path);
            }

            try
            {
                // [assembly] Saved under another name, a model is a copy: its parts are new parts, not the original's.
                if (_ed.FilePath != null && !string.Equals(Path.GetFullPath(_ed.FilePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                    _ed.Doc.Uid = Guid.NewGuid().ToString("N");
                _ed.Doc.EnsureUid(path);
                _ed.Doc.Preview = RenderPreview(320, 200);
                _ed.Doc.Save(path);
                _ed.MarkSaved(path);
                FollowSavedModel(path);   // [l4-l5] the open Montajs and worlds take the parts as saved
                RobotWin.Studio.Shell.RecentFiles.Add(path);   // [home] [l11] the start page's recent cards and the explorer's folder
                _ed.Status("Kaydedildi: " + Path.GetFileName(path));
                UpdateHint();
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Dialog.Fail(Owner!, "Kaydedilemedi", ex);
                return false;
            }
        }

        /// <summary>
        /// [l4-l5] The live link: every open Montaj and world holding parts of this model takes them as just saved, each where
        /// it stands (its joints, bolts and cables kept), one undo step each.
        /// </summary>
        private void FollowSavedModel(string path)
        {
            var w = Workspace.Current;
            string prefix = _ed.Doc.Uid + "/";
            int parts = 0, worlds = 0;
            foreach (var tab in w.Documents.Where(d => d.World != null).ToList())
            {
                var world = tab.World!;
                if (!world.Objects.Any(o => o.ModelSource != null && o.ModelSource.StartsWith(prefix, StringComparison.Ordinal))) continue;
                int n = 0;
                w.EditWorld(tab, () => (n = ModelLinks.Refresh(world, _ed.Doc, path)) > 0);
                if (n == 0) continue;
                parts += n;
                worlds++;
            }

            if (parts > 0) _ed.Status(Lang.T($"Kaydedildi: {Path.GetFileName(path)} · {parts} parça {worlds} Montaj ya da dünyada güncellendi"));
        }

        private static string SafeName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return string.IsNullOrWhiteSpace(s) ? "model" : s;
        }

        private byte[]? RenderPreview(int w, int h)
        {
            if (_vp.ActualWidth < 10 || _vp.ActualHeight < 10) return null;
            var dpi = VisualTreeHelper.GetDpi(_vp);
            var bmp = new RenderTargetBitmap((int)(_vp.ActualWidth * dpi.DpiScaleX), (int)(_vp.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            bmp.Render(_vp);
            double scale = Math.Min((double)w / bmp.PixelWidth, (double)h / bmp.PixelHeight);
            var scaled = new TransformedBitmap(bmp, new ScaleTransform(scale, scale));
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(scaled));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }

        internal void Import()
        {
            var dlg = new OpenFileDialog { Filter = RobotWin.Studio.Shell.Lang.Filter("3B modeller ve CAD (*.stl;*.obj;*.ply;*.dae;*.step;*.stp;*.iges;*.igs)|*.stl;*.obj;*.ply;*.dae;*.step;*.stp;*.iges;*.igs|Tüm dosyalar|*.*"), Multiselect = true };
            if (dlg.ShowDialog(Owner) != true) return;
            _ = ImportMeshes(dlg.FileNames);
        }

        /// <summary>
        /// [agir-parca] Files brought in one after another while the window goes on: reading and mending one is off its thread, only the finished part comes
        /// on it. The unit is asked once for the lot. A bumper of 194 thousand triangles held the window for minutes before.
        /// </summary>
        private async System.Threading.Tasks.Task ImportMeshes(string[] files)
        {
            if (_vp.Busy != null) return;
            int document = _ed.Loads;
            MeshUnits? unit = null;
            try
            {
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileName(files[i]);
                    _vp.Busy = files.Length == 1 ? $"İçe aktarılıyor: {name}" : $"İçe aktarılıyor ({i + 1}/{files.Length}): {name}";
                    try
                    {
                        var (mesh, chosen) = await RobotWin.Studio.Shell.MeshImportUnits.LoadAsync(Owner, files[i], unit);
                        if (mesh == null) return;
                        unit = chosen ?? unit;
                        if (mesh.TriangleCount == 0) throw new InvalidDataException("Dosyada üçgen yok.");
                        var (poly, repair) = await System.Threading.Tasks.Task.Run(() => (ModelOps.FromImported(mesh, out var r), r));
                        if (_ed.Loads != document) return;   // another document has been opened meanwhile
                        Place(files[i], mesh, poly, repair);
                    }
                    catch (Exception ex) when (Unreadable(ex))
                    {
                        Dialog.Fail(Owner!, "Model okunamadı", ex, name);
                    }
                }
            }
            finally
            {
                _vp.Busy = null;
            }
        }

        private static bool Unreadable(Exception ex) => ex is IOException || ex is InvalidDataException || ex is FormatException || ex is NotSupportedException || ex is UnauthorizedAccessException;

        private void ImportMesh(string path)
        {
            try
            {
                // [d10-2] STL, OBJ and PLY carry no unit: asked, with the size it gives and a warning when it is unusual
                var mesh = RobotWin.Studio.Shell.MeshImportUnits.Load(Owner, path);
                if (mesh == null) return;
                if (mesh.TriangleCount == 0) throw new InvalidDataException("Dosyada üçgen yok.");
                Place(path, mesh, ModelOps.FromImported(mesh, out var repair), repair);   // [d10-7] mended on the way, and said so
            }
            catch (Exception ex) when (Unreadable(ex))
            {
                Dialog.Fail(Owner!, "Model okunamadı", ex);
            }
        }

        /// <summary>An imported mesh becomes an object of the document, and the status line says what came.</summary>
        private void Place(string path, MeshModel mesh, PolyMesh poly, MeshRepairReport repair)
        {
            // [occt] STEP / IGES through the Open CASCADE bridge (millimetres in the file, metres here).
            bool cad = RobotTwin.CoreSim.Libraries.PartModelFiles.IsCad(path);
            _ed.AddMeshObject(poly, Path.GetFileNameWithoutExtension(path));
            var b = poly.Bounds;
            string mended = repair.Summary(RobotWin.Studio.Shell.Lang.T);
            _ed.Status((cad
                ? $"{Path.GetFileName(path)}: {mesh.TriangleCount:N0} üçgen → {poly.Faces.Count:N0} yüz, {b.Size.X:0.#} × {b.Size.Y:0.#} × {b.Size.Z:0.#} mm (CAD, Open CASCADE ile ağa çevrildi)"
                : $"{Path.GetFileName(path)}: {mesh.TriangleCount:N0} üçgen → {poly.Faces.Count:N0} yüz, {b.Size.X:0.#} × {b.Size.Y:0.#} × {b.Size.Z:0.#} mm")
                + (mended.Length > 0 ? " · " + mended : string.Empty));
            _vp.FrameSelected();
        }

        private List<ModelObject> ExportSet()
        {
            _ed.FlushEditMesh();
            var sel = _ed.SelectedObjects.ToList();
            var set = sel.Count > 0 ? _ed.Doc.WithDescendants(sel) : _ed.Doc.Objects.Where(o => o.Visible).ToList();
            return set.Where(o => o.Visible || sel.Contains(o)).ToList();
        }

        internal void Export()
        {
            var set = ExportSet();
            if (set.Count == 0)
            {
                _ed.Status("Dışa aktarılacak nesne yok");
                return;
            }

            string name = set.Count == 1 ? set[0].Name : _ed.Doc.Title;
            var dlg = new SaveFileDialog
            {
                Filter = RobotWin.Studio.Shell.Lang.Filter("STL, milimetre (*.stl)|*.stl|OBJ, metre (*.obj)|*.obj|PLY, metre (*.ply)|*.ply|STEP katı, milimetre (*.step)|*.step|" + PartDrawings.Pdf + "|" + PartDrawings.Dxf),
                FileName = SafeName(name) + ".stl"
            };
            if (dlg.ShowDialog(Owner) != true) return;
            try
            {
                var mesh = ModelOps.ToMeshModel(_ed.Doc, set, name);
                string ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
                if (ext is ".step" or ".stp")
                {
                    // [api-cad] the engine's own writer: flat faces whole, cylinders, cones and balls as what they are
                    var step = new RobotTwin.CoreSim.Formats.StepWriter(name);
                    foreach (var o in set.Where(o => !o.IsReference)) step.Add(_ed.Doc.WorldMesh(o), o.Name, o.Color);
                    step.Save(dlg.FileName);
                    _ed.Status($"Dışa aktarıldı: {Path.GetFileName(dlg.FileName)} · {step.Solids} katı, {step.Faces:N0} yüz ({step.Curved:N0} eğri)" + (step.Open.Count > 0 ? $" · uyarı: kapalı olmayan ağ ({string.Join(", ", step.Open)})" : string.Empty));
                    return;
                }

                if (PartDrawings.Is(dlg.FileName))
                {
                    // [teknik-resim] the sheet, or one view at full size
                    var solids = set.Where(o => !o.IsReference).ToList();
                    string material = solids.Select(o => o.Material).Distinct().Count() == 1 ? solids[0].Material : "-";
                    File.WriteAllBytes(dlg.FileName, PartDrawings.Bytes(dlg.FileName, dlg.FilterIndex - 6, name, mesh, material, ModelMeasure.Total(_ed.Doc, solids).MassG / 1000,
                        solids.Count == 1 ? solids[0].Drawing : _ed.Doc.Drawing));
                    _ed.Status(string.Format(CultureInfo.CurrentCulture, Lang.T("Teknik resim kaydedildi: {0}"), Path.GetFileName(dlg.FileName)));
                    return;
                }

                mesh.Save(dlg.FileName);
                var open = set.Where(o => !_ed.Doc.WorldMesh(o).IsClosed).Select(o => o.Name).ToList();
                _ed.Status($"Dışa aktarıldı: {Path.GetFileName(dlg.FileName)} · {mesh.TriangleCount:N0} üçgen" + (open.Count > 0 ? $" · uyarı: kapalı olmayan ağ ({string.Join(", ", open)})" : string.Empty));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                Dialog.Fail(Owner!, "Dışa aktarılamadı", ex);
            }
        }

        // ================================================================ world

        private void OnSendToAssembly(object sender, RoutedEventArgs e) => SendToAssembly();

        /// <summary>[assembly] Parts of the model: its visible root objects (each with what is parented under it).</summary>
        public int PartCount() => _ed.Doc.Objects.Count(o => o.ParentId == null && o.Visible);

        /// <summary>
        /// [assembly] The parts to send: every root object (with what is parented under it) of the selection, or of the
        /// whole model when nothing is selected. Hidden parts stay home unless picked.
        /// </summary>
        private List<ModelObject> PartRoots(out bool all)
        {
            _ed.FlushEditMesh();
            var sel = _ed.SelectedRoots();
            all = sel.Count == 0;
            return sel.Count > 0 ? sel : _ed.Doc.Objects.Where(o => o.ParentId == null && o.Visible).ToList();
        }

        /// <summary>
        /// [assembly] Sends each part to the project's Montaj as a body of its own (setting the Montaj up first when the
        /// project has none). New parts keep their arrangement — a chassis and its wheels arrive arranged as modelled —
        /// and stand together beside what is already there, on the floor, touching nothing. A part sent before is
        /// updated (shape, mass, material, colour) where it stands: its own origin, and with it its mounting holes and
        /// its joints, stays put even when it grew on one side. Parts deleted from the model are offered for removal.
        /// The Parça page stays open: nothing switches to the Montaj.
        /// </summary>
        public List<WorldObject> SendToAssembly()
        {
            var roots = PartRoots(out bool all);
            var sent = new List<WorldObject>();
            if (roots.Count == 0)
            {
                _ed.Status("Montaja gönderilecek parça yok");
                return sent;
            }

            var main = _main ?? Window.GetWindow(this) as MainWindow;
            var world = main?.ProjectAssembly(create: true, show: false, includeParts: false, offerParts: false);
            var w = Workspace.Current;
            var tab = world == null ? null : w.Documents.FirstOrDefault(d => d.World == world);
            if (main == null || world == null || tab == null) return sent;
            string uid = _ed.Doc.EnsureUid(_ed.FilePath);
            int added = 0, updated = 0;
            var fresh = new List<WorldObject>();
            var notes = new List<string>();
            w.EditWorld(tab, () =>
            {
                foreach (var root in roots)
                {
                    // [l4-l5] the part as a body (about its box, its own origin remembered), linked to the model's file
                    if (ModelLinks.PartOf(_ed.Doc, root) is not { } part) continue;   // nothing to show
                    string key = ModelLinks.KeyOf(_ed.Doc, root);
                    var wo = world.Objects.FirstOrDefault(o => o.ModelSource == key);
                    if (wo != null)
                    {
                        updated++;   // its origin kept where it is in the Montaj (ModelLinks.Apply)
                    }
                    else
                    {
                        wo = world.AddModel(part.Mesh, root.Name, new WorldPose { X = part.Frame.X, Y = part.Frame.Y, Z = part.Frame.Z }, part.Material);
                        wo.ModelSource = key;
                        fresh.Add(wo);
                        added++;
                    }

                    ModelLinks.Apply(wo, part, root.Name, _ed.FilePath);
                    sent.Add(wo);
                }

                // New parts together beside what is there, on the floor (whole group lifted: it keeps its shape).
                RobotTwin.CoreSim.Sandbox.ProjectAssembly.MoveBeside(world, w.Library, fresh, main.MontajGeometry());
                return sent.Count > 0;
            });

            // Parts deleted from the model, still in the Montaj (only when the whole model was sent).
            if (all)
            {
                var ids = new HashSet<string>(_ed.Doc.Objects.Select(o => uid + "/" + o.Id));
                var gone = world.Objects.Where(o => o.ModelSource != null && o.ModelSource.StartsWith(uid + "/", StringComparison.Ordinal) && !ids.Contains(o.ModelSource)).ToList();
                if (gone.Count > 0 && Dialog.Show(Owner!, "Silinen parçalar",
                        $"{string.Join(", ", gone.Select(o => o.Name))} bu modelde artık yok ama Montaj'da duruyor. Montaj'dan da kaldırılsın mı? (Bağlantıları da kalkar.)",
                        "Kaldır", "Montaj'da kalsın") == 0)
                {
                    w.EditWorld(tab, () =>
                    {
                        world.Remove(gone);   // with what hangs on them: cables, joints, mates, ropes, loads
                        return true;
                    });
                    notes.Add($"{gone.Count} silinen parça kaldırıldı");
                }
            }

            // Parts inside each other that are not one part: a tyre on its hub sent as two bodies falls off.
            var inside = Interpenetrating(roots).ToList();
            if (inside.Count > 0)
                notes.Add($"'{inside[0].A}' ile '{inside[0].B}'" + (inside.Count > 1 ? $" (ve {inside.Count - 1} çift daha)" : string.Empty) + " iç içe");

            string what = (added > 0 ? $"{added} parça eklendi" : string.Empty) + (added > 0 && updated > 0 ? ", " : string.Empty) + (updated > 0 ? $"{updated} parça güncellendi" : string.Empty);
            string msg = $"Montaj: {what}" + (notes.Count > 0 ? " · " + string.Join(" · ", notes) : string.Empty);
            w.Status = msg;
            _ed.Status(msg);
            return sent;
        }

        /// <summary>Root parts whose solids overlap a good deal (more than a third of the smaller one's box).</summary>
        private IEnumerable<(string A, string B)> Interpenetrating(List<ModelObject> roots)
        {
            var boxes = roots.Select(r => (Name: r.Name, Box: ModelOps.WorldBounds(_ed.Doc, _ed.Doc.WithDescendants(new[] { r })))).ToList();
            for (int i = 0; i < boxes.Count; i++)
            {
                for (int k = i + 1; k < boxes.Count; k++)
                {
                    var a = boxes[i].Box;
                    var c = boxes[k].Box;
                    double ox = Math.Min(a.Max.X, c.Max.X) - Math.Max(a.Min.X, c.Min.X);
                    double oy = Math.Min(a.Max.Y, c.Max.Y) - Math.Max(a.Min.Y, c.Min.Y);
                    double oz = Math.Min(a.Max.Z, c.Max.Z) - Math.Max(a.Min.Z, c.Min.Z);
                    if (ox <= 0 || oy <= 0 || oz <= 0) continue;
                    double va = (a.Max.X - a.Min.X) * (a.Max.Y - a.Min.Y) * (a.Max.Z - a.Min.Z);
                    double vc = (c.Max.X - c.Min.X) * (c.Max.Y - c.Min.Y) * (c.Max.Z - c.Min.Z);
                    if (ox * oy * oz > Math.Min(va, vc) / 3) yield return (boxes[i].Name, boxes[k].Name);
                }
            }
        }

        /// <summary>
        /// Adds the selection (or the whole visible model) to the active world as one model
        /// object with its computed mass. Opens or creates a world when none is active.
        /// </summary>
        public WorldObject? SendToWorld()
        {
            var set = ExportSet();
            if (set.Count == 0)
            {
                _ed.Status("Dünyaya gönderilecek nesne yok");
                return null;
            }

            string name = set.Count == 1 ? set[0].Name : _ed.Doc.Title;
            var mesh = ModelOps.ToMeshModel(_ed.Doc, set, name);
            var b = mesh.Bounds;
            double cx = (b.Min.X + b.Max.X) / 2, cy = (b.Min.Y + b.Max.Y) / 2;
            mesh.Translate(new Vec3(-cx, -cy, -b.Min.Z));
            var stats = ModelMeasure.Total(_ed.Doc, set);
            var main = set.OrderByDescending(o => ModelMeasure.Of(_ed.Doc, o).VolumeMm3).First();

            var w = Workspace.Current;
            if (w.ActiveWorld == null || w.ActiveWorld.IsAssembly)
            {
                // [assembly] One merged body is a prop for a test world (an obstacle, a ramp), never a robot's Montaj:
                // there each part is a body of its own (Montaja gönder).
                var existing = w.Documents.FirstOrDefault(d => d.Kind == DocumentKind.World && d.World != null && !d.World.IsAssembly);
                if (existing != null) w.Activate(existing);
                else w.NewWorld();
            }

            var world = w.ActiveWorld;
            if (world == null) return null;
            w.BeginWorldChange();
            var wo = world.AddModel(mesh, name, new WorldPose { X = cx, Y = cy, Z = Math.Max(0, b.Min.Z) }, main.Material);
            wo.MassKg = Math.Round(stats.MassG / 1000, 6);
            wo.Infill = main.Infill;
            if (PartGrain.InTheModel(_ed.Doc, main) is { } way) wo.Parameters[RobotTwin.CoreSim.Sandbox.WorldPhysics.GrainKey] = way;   // [katman-calisma]
            wo.Color = main.Color;
            w.CommitWorldChange($"'{name}' dünyaya eklendi ({stats.MassG:0.#} g)");
            _ed.Status($"'{wo.Name}' dünyaya eklendi · {stats.Size.X:0.#}×{stats.Size.Y:0.#}×{stats.Size.Z:0.#} mm · {stats.MassG:0.#} g ({main.Material})");
            return wo;
        }
    }
}
