using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Assembly3D;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    public enum WorldTool
    {
        Select,
        Cable,
        Joint,

        /// <summary>[mate] Bağ: two faces, edges, axes or points, then a relation between them.</summary>
        Mate,

        /// <summary>[montaj-ortami] Ölç: two faces, axes or spots, then their distance and angle (World/WorldScene.Measure.cs).</summary>
        Measure,

        /// <summary>[ip-cizim] İp çek: a mechanical rope from one end round the parts clicked to the other (World/WorldScene.Ropes.cs).</summary>
        Rope
    }

    /// <summary>3D editor and live view of a <see cref="WorldDocument"/>.</summary>
    public sealed partial class WorldScene : Grid
    {
        private sealed class Item
        {
            public WorldObject Object = null!;
            public ObjectModel Model = null!;
            public ModelVisual3D Visual = null!;
            public Matrix3D Placed;
            public Matrix3D Current;
            public RotateTransform3D? PortRotation;
            public double PortAngle;
            public double FlapAngle;   // [per-kilit] the wing's deflection read, drawn in ApplyKinematics

            // [flex] a flexible body drawn as its pieces while it runs (World/WorldScene.Flex.cs)
            public Model3DGroup? FlexHolder, FlexGroup;
            public List<MatrixTransform3D>? FlexParts;
            public List<GeometryModel3D>? FlexModels;   // [render] each piece's model, to tint by its stress
            public List<(GeometryModel3D Model, int Piece)> FlexMore = new List<(GeometryModel3D, int)>();   // [kanat-model] a piece's other faces: its sides, a bending wing's control surfaces
            public List<AxisAngleRotation3D> FlexHinges = new List<AxisAngleRotation3D>();
            public Dictionary<GeometryModel3D, Material> FlexOwn = new Dictionary<GeometryModel3D, Material>();   // what each of them is made of, for when a tint is taken off
            public Material? FlexFront, FlexBack;

            // [mesh-bolge] a model split by its flexible regions: its bands drawn bent between its pieces (World/WorldScene.Regions.cs)
            public List<RegionBand>? RegionBands;
        }

        private readonly Viewport3D _view = new Viewport3D { ClipToBounds = true };
        private readonly PerspectiveCamera _camera = new PerspectiveCamera { FieldOfView = 45, NearPlaneDistance = 0.005, FarPlaneDistance = 200 };
        private readonly ModelVisual3D _environment = new ModelVisual3D();
        private readonly ModelVisual3D _cables = new ModelVisual3D();
        private readonly ModelVisual3D _overlay = new ModelVisual3D();
        private readonly EffectsLayer _effects = new EffectsLayer();
        private readonly TextBlock _hint = new TextBlock();
        private readonly Dictionary<string, Item> _items = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Visual3D, (string ObjectId, string Pin)> _anchorVisuals = new Dictionary<Visual3D, (string, string)>();
        private readonly Dictionary<string, Point3D> _smoke = new Dictionary<string, Point3D>(StringComparer.OrdinalIgnoreCase);
        private double _yaw = 1.15, _pitch = 0.62, _distance = 0.9;   // from the front (−Y), +X to the right
        private Point3D _target = new Point3D(0, 0, 0.02);
        private Point? _orbit;
        private bool _pan;
        private string? _drag;
        private Point3D _dragOffset;
        private double _dragPlaneZ;
        private Point _dragStartScreen;
        private double _dragStartZ;
        private bool _dragMoved;
        private DateTime _lastFrame = DateTime.Now;

        public WorldScene()
        {
            Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0D));
            ClipToBounds = true;
            _view.Camera = _camera;
            _view.Children.Add(_environment);
            _view.Children.Add(_cables);
            _view.Children.Add(_ropesVisual);   // [ip-cizim] World/WorldScene.Ropes.cs
            _view.Children.Add(_belts);   // [drive] World/WorldScene.Belts.cs
            _view.Children.Add(_overlay);
            _view.Children.Add(_replay);   // [render] replay overlays (World/WorldScene.Playback.cs)
            Children.Add(_view);
            _effects.Project = Project;
            _effects.IsHitTestVisible = false;
            Children.Add(_effects);
            InitTechnical();   // [technical] the selection's label (World/WorldScene.Technical.cs)
            InitMeasure();   // [montaj-ortami] the ruler's marks and card (World/WorldScene.Measure.cs)
            InitSpots();   // [bag-secim] what the mate tool takes hold of (World/WorldScene.MatePick.cs)
            InitLoadMarks();   // [yuk-cizelgesi] World/WorldScene.Loads.cs
            InitJointMarks();   // [ui-montaj-baglanti] the assembly's joints, freedoms and clashes (World/WorldScene.JointMarks.cs)
            InitMiniBar();   // [men-mini] the toolbar under it (World/WorldScene.MiniBar.cs)
            LoadBrushes();   // [fir-ortak] the brushes as they were left (World/WorldScene.Brushes.cs)
            AddGizmoLayer();   // [gizmo] the handles, drawn over the view (World/WorldScene.Gizmo.cs)
            // [terrain] a stroke whose button-up never comes ends (World/WorldScene.Terrain.cs); the scene's own capture only
            LostMouseCapture += (_, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, this)) return;
                EndStrokeOnLostCapture();
                if (_handleDrag != LightHandle.None) EndLightHandle(false);   // [isik] a handle's drag put back
            };
            _hint.Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x97));   // TextMuted: 5.9:1 on the canvas
            _hint.FontSize = 12;
            _hint.Margin = new Thickness(14, 0, 14, 10);
            _hint.TextWrapping = TextWrapping.Wrap;   // a long hint goes onto a second line rather than being cut off
            _hint.VerticalAlignment = VerticalAlignment.Bottom;
            // over a bright ground the hint has a dark backing: with nothing to say there is no backing either
            var whenEmpty = new Trigger { Property = TextBlock.TextProperty, Value = string.Empty };
            whenEmpty.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
            _hint.Style = new Style(typeof(TextBlock)) { Triggers = { whenEmpty } };
            _hint.HorizontalAlignment = HorizontalAlignment.Left;
            _hint.IsHitTestVisible = false;
            Children.Add(_hint);
            Children.Add(OverlayPanels);   // [overlays] the view's overlay panels (Shell/SceneOverlays.cs)
            Panel.SetZIndex(OverlayPanels, 1002);   // over the joints' marks and freedom badges (a "1 SD" stood on the grid strip), and over the selection's label and mini bar (they stand beside a strip, World/WorldScene.Technical.cs)
            InitRadio();   // [radio] World/WorldScene.Radio.cs
            InitSdk();   // [sdk] World/WorldScene.Sdk.cs
            Focusable = true;

            MouseDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseUp += OnMouseUp;
            MouseWheel += (_, e) =>
            {
                if (PullWheel(e.Delta))   // [elle-cekme]
                {
                    e.Handled = true;
                    return;
                }

                // [fir-ortak] Shift+wheel: a brush's strength (the terrain's) or width (the track brush's), not the zoom
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && (_terrainEditing || _tapeBrush || _selectBrush || _heatBrush))
                {
                    double k = e.Delta > 0 ? 1.1 : 1 / 1.1;
                    if (_heatBrush)
                    {
                        HeatBrushRadius = Math.Max(8, Math.Min(300, HeatBrushRadius * k));   // [fir-isi]
                        PlaceHeatCircle(e.GetPosition(this));
                    }
                    else if (_selectBrush)
                    {
                        SelectBrushRadius = Math.Max(8, Math.Min(300, SelectBrushRadius * k));   // [fir-secim]
                        PlaceSelectCircle(e.GetPosition(this));
                    }
                    else if (_tapeBrush) TapeWidth = Math.Max(0.005, Math.Min(0.1, TapeWidth * k));
                    else Brush.Strength = Math.Max(0.02, Math.Min(1, Brush.Strength * k));
                    BrushChanged?.Invoke();
                    UpdateHint();
                    e.Handled = true;
                    return;
                }

                _zoomAt = e.GetPosition(this);
                (_wheelZoom ??= new Theme.FrameZoom(ZoomBy)).Add(Math.Pow(0.9986, e.Delta));   // [yaklasma] World/WorldScene.CameraDrag.cs
            };
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible) CompositionTarget.Rendering += OnFrame;
                else CompositionTarget.Rendering -= OnFrame;
                UpdateBackgroundRun();
            };
            UpdateHint();
            UpdateCamera();
            ApplyQuality();
            Shell.WhileShown.Settings(this, ApplyQuality);   // [b56-arayuz-kucukler] a closed render window goes with its scene
        }

        /// <summary>Ayarlar → 3D kalitesi: low turns edge antialiasing off.</summary>
        private void ApplyQuality() =>
            RenderOptions.SetEdgeMode(_view, Shell.AppSettings.Current.Quality3D == "low" ? EdgeMode.Aliased : EdgeMode.Unspecified);

        // ================================================================ public surface

        public WorldDocument? World { get; private set; }
        public PartLibrary Library { get; set; } = PartLibrary.Default;
        /// <summary>[per-surec] The world that runs or stands still between two steps; null when nothing runs.</summary>
        private IEngine? Live => Session is { State: not Simulation.SimState.Stopped } s ? s.Engine : null;

        public WorldSession? Session
        {
            get => _session;
            set
            {
                if (_session != null) _session.StateChanged -= OnSessionState;
                _session = value;
                if (_session != null) _session.StateChanged += OnSessionState;
                UpdateBackgroundRun();
            }
        }

        private WorldSession? _session;
        private bool _backgroundRun;

        private void OnSessionState(object? sender, EventArgs e) => UpdateBackgroundRun();

        /// <summary>
        /// A running world keeps running while its page is out of view (writing code beside it, stepping a program that
        /// stopped at a breakpoint): only the simulation advances then, the 3D view catches up when it is shown again.
        /// </summary>
        private void UpdateBackgroundRun()
        {
            bool want = !IsVisible && _session is { State: Simulation.SimState.Running };
            if (want == _backgroundRun) return;
            _backgroundRun = want;
            if (want) CompositionTarget.Rendering += OnBackgroundFrame;
            else CompositionTarget.Rendering -= OnBackgroundFrame;
        }

        private void OnBackgroundFrame(object? sender, EventArgs e)
        {
            var s = _session;
            if (s == null || s.State != Simulation.SimState.Running || IsVisible)
            {
                UpdateBackgroundRun();
                return;
            }

            // [perf] drawing runs beside the simulation thread: hold it off while reading; [kare-beklemez] but not for a long step's end
            _background ??= () =>
            {
                if (_backgroundRun && _session is { } run)
                    using (Shell.Perf.Measure("simülasyon")) run.Frame();
            };
            if (Simulation.SimThread.TryHold(false, out var hold))
            {
                Simulation.SimThread.Paid(_background);
                using (hold) _background();
            }
            else
            {
                Simulation.SimThread.Owe(_background, false);
            }

            s.FlushLog();   // [per-kilit] the log's lines once the simulation runs again
        }

        private Action? _background;

        private WorldTool _tool;

        public WorldTool Tool
        {
            get => _tool;
            set
            {
                _tool = value;
                _pendingPin = null;
                if (value != WorldTool.Rope && _ropeDraft != null)
                {
                    _ropeDraft = null;   // [ip-cizim] a half-drawn rope is dropped
                    RebuildRopes();
                }

                _pinTip.IsOpen = false;
                RebuildOverlay();
                UpdateHint();
            }
        }

        public string? Selected { get; private set; }

        /// <summary>Camera follows the selected object (or the first moving one) while simulating.</summary>
        public bool Follow
        {
            get => _follow;
            set
            {
                if (value && !_follow) LetGoOfFollowed();   // [kamera-akis] turned on: on the part (World/WorldScene.Follow.cs)
                _follow = value;
            }
        }

        private bool _follow;

        /// <summary>Snap grid in metres (0 = off).</summary>
        public double Grid { get; set; } = 0.005;

        public event Action<string?>? SelectionChanged;

        /// <summary>Raised once before an interactive move changes the document (for undo).</summary>
        public event Action? BeginEdit;

        /// <summary>Raised when an interactive edit finished.</summary>
        public event Action<string>? EditCommitted;

        /// <summary>Cable tool: both ends picked.</summary>
        public event Action<CableEnd, CableEnd>? CableRequested;

        /// <summary>Joint tool: an object was clicked (the page pairs it with the selection).</summary>
        public event Action<string>? JointTargetPicked;

        private CableEnd? _pendingPin;

        public void Load(WorldDocument? world)
        {
            if (!ReferenceEquals(World, world)) _poses.Clear();   // [bag-secim] shown for the last world's parts: this one's have the same ids
            World = world;
            _modelCache.Clear();
            Rebuild();
            if (world != null) FrameAll();
        }

        /// <summary>
        /// [perf] Where the last full rebuild of the scene spent its time (environment, each object's model, cables, overlay,
        /// lights), slowest objects first: the benchmark prints it beside the frame times.
        /// </summary>
        public string LastLoadProfile { get; private set; } = string.Empty;

        /// <summary>
        /// [k16] Each object's model as last built and what it was built from (<see cref="ModelKey"/>): an edit's rebuild
        /// keeps the ones whose look did not change. Only an editing refresh reuses them; a load, a stop of the simulation or
        /// a playback builds every model afresh (a run changes models in place: lit LEDs, a screen, a charred part).
        /// </summary>
        private Dictionary<WorldObject, (string Key, ObjectModel Model)> _modelCache = new Dictionary<WorldObject, (string, ObjectModel)>(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// [k16] What an object's model is built from, as one string: everything but where it stands. A change of any of these
        /// (its shape, size, colour, material, part, preset, parameters, mesh, regions, its board's design) builds it again.
        /// </summary>
        private string ModelKey(WorldObject o)
        {
            var b = new System.Text.StringBuilder(128);
            b.Append((int)o.Kind).Append('|').Append(o.Shape).Append('|').Append(o.SizeX.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(o.SizeY.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(o.SizeZ.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                .Append('|').Append(o.Color).Append('|').Append(o.Material).Append('|').Append(o.PartId).Append('|').Append(o.PresetId).Append('|').Append(o.IsStatic)
                .Append('|').Append(o.MeshName).Append('|').Append(o.ModelSource).Append('|').Append(o.MirroredLeads).Append('|').Append(o.Infill.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                .Append('|').Append(o.Link).Append('|').Append(o.Name);
            b.Append("|m").Append(o.Mesh == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o.Mesh));
            // regions and sensors by what they hold: one edited in place (a face added, a sensor moved) builds the model again
            b.Append("|r").Append(o.Regions is { Count: > 0 } regions ? System.Text.Json.JsonSerializer.Serialize(regions) : string.Empty);
            b.Append("|s").Append(o.RobotSensors is { Count: > 0 } sensors ? System.Text.Json.JsonSerializer.Serialize(sensors) : string.Empty);
            if (o.ModelOrigin != null) foreach (double v in o.ModelOrigin) b.Append(',').Append(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            foreach (var kv in o.Parameters.OrderBy(kv => kv.Key, StringComparer.Ordinal)) b.Append('|').Append(kv.Key).Append('=').Append(kv.Value);
            if (o.DesignId != null && World?.FindDesign(o.DesignId) is { } design)
                b.Append("|d").Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(design)).Append(':').Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(design.Package));
            b.Append("|L").Append(Library == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Library));
            if (RobotTwin.CoreSim.Sandbox.WorldComponents.Has(o, RobotTwin.CoreSim.Sandbox.Sensing.WorldLights.LightKey))
                b.Append("|ev").Append(World?.Exposure?.ToString("R", System.Globalization.CultureInfo.InvariantCulture));   // [isik] drawn through the exposure
            return b.ToString();
        }

        /// <summary>[k16] The kept models dropped: a run changed them in place, the next rebuild makes every one afresh.</summary>
        public void ForgetModels() => _modelCache.Clear();

        /// <summary>Re-creates every object visual (after an edit of the document); <paramref name="reuseModels"/>: [k16] an editing refresh, the unchanged objects keep their models.</summary>
        public void Rebuild(bool reuseModels = false)
        {
            if (!reuseModels) _modelCache.Clear();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double Lap()
            {
                double ms = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                return ms;
            }

            var slow = new List<(string Name, double Ms)>();
            _items.Clear();
            PreviewAngles = null;   // [kin] an edited world is shown as built
            for (int i = _view.Children.Count - 1; i >= 0; i--)
            {
                var c = _view.Children[i];
                if (c != _environment && c != _cables && c != _ropesVisual && c != _belts && c != _overlay && c != _replay && c != _spotFills) _view.Children.RemoveAt(i);   // [ip-cizim] the ropes stay
            }

            BuildEnvironment();
            double environment = Lap();
            if (World == null)
            {
                _cables.Content = null;
                _belts.Content = null;
                _overlay.Content = null;
                return;
            }

            double models = 0;
            var built = new List<(WorldObject Object, ObjectModel Model, Model3DGroup Group, Matrix3D Placed)>();
            var kept = new Dictionary<WorldObject, (string Key, ObjectModel Model)>(ReferenceEqualityComparer.Instance);
            int reused = 0;
            foreach (var o in World.Objects)
            {
                var one = System.Diagnostics.Stopwatch.StartNew();
                // [k16] an object whose look did not change keeps the model it has: an edit rebuilds only what it touched
                string key = ModelKey(o);
                ObjectModel model;
                if (reuseModels && _modelCache.TryGetValue(o, out var cached) && cached.Key == key)
                {
                    model = cached.Model;
                    reused++;
                }
                else
                {
                    model = ObjectModels.Build(o, World, Library);
                }

                kept[o] = (key, model);
                double took = one.Elapsed.TotalMilliseconds;
                models += took;
                slow.Add((o.Name.Length > 0 ? o.Name : o.Id, took));
                var group = new Model3DGroup();
                group.Children.Add(model.Body);
                RotateTransform3D? rot = null;
                if (model.Moving != null && model.Port is { } port)
                {
                    rot = new RotateTransform3D(new AxisAngleRotation3D(port.Axis, 0), port.Pivot);
                    model.Moving.Transform = rot;
                    group.Children.Add(model.Moving);
                }

                var visual = new ModelVisual3D { Content = group };
                var placed = PoseMatrix(o.Pose);
                visual.Transform = new MatrixTransform3D(placed);
                if (!EditorHidden(o)) _view.Children.Add(visual); // [terrain] hidden in the editor
                var item = new Item { Object = o, Model = model, Visual = visual, Placed = placed, Current = placed, PortRotation = rot };
                AddFlexParts(item, group);   // [flex]
                AddRegionParts(item, group);   // [mesh-bolge] a model split by its flexible regions
                _items[o.Id] = item;
                built.Add((o, model, group, placed));
            }

            // [phys] "Sabit" shown as screwed or clamped, where it really sits: on the floor or on the part under it (World/WorldScene.Clamps.cs)
            var footprints = built.Where(x => !WorldPhysics.IsLiquid(x.Object) && !WorldPhysics.IsOpenWater(x.Object)).Select(x => (x.Object, Box: WorldBox(x.Model, x.Placed))).ToList();
            foreach (var (o, model, group, placed) in built)
                if (!WorldBuilding.IsProp(o) && !WorldPhysics.IsOpenWater(o) && FixingMarks(o, model, placed, footprints) is { } fixings)   // [terrain] props are scenery, not clamped parts
                    group.Children.Insert(Math.Min(1, group.Children.Count), fixings);
            ApplyGhosts();   // [ui-agac-gorunurluk] translucent ones as see-through copies (World/WorldScene.ViewState.cs)

            _modelCache = kept;
            double placing = Lap() - models;
            if (Selected != null && !_items.ContainsKey(Selected)) Select(null);
            _alsoSelected.RemoveAll(x => !_items.ContainsKey(x));   // [multiselect] what was deleted leaves the selection
            UpdateKinematics();
            CablesAfterRebuild();   // [phys] parts changed shape: lay the cables out again ([k16] not for a mass, a material, a name)
            Lap();
            RebuildCables();
            double cables = Lap();
            RelightBoardParts();   // [l8-l9] a part picked elsewhere stays lit on its boards
            RebuildOverlay();
            double overlay = Lap();
            RebuildReady();   // [objs] lights, glows, room light
            double ready = Lap();
            var top = slow.OrderByDescending(x => x.Ms).Take(3).Where(x => x.Ms >= 5).Select(x => $"{x.Name} {x.Ms:F0}");
            LastLoadProfile = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ortam {0:F0} · modeller {1:F0} ({2}{8}/{9} korundu) · yerleştirme {3:F0} · kablolar {4:F0} [{7}] · seçim {5:F0} · ışıklar {6:F0} ms",
                environment, models, top.Any() ? string.Join(", ", top) + "; " : string.Empty, placing, cables, overlay, ready, LastCableProfile, reused, World.Objects.Count);
        }

        /// <summary>Cable picked in the scene (select tool), or null.</summary>
        public string? SelectedCable { get; private set; }

        /// <summary>A cable was picked (or the cable selection cleared).</summary>
        public event Action<string?>? CableSelectionChanged;

        public void SelectCable(string? cableId)
        {
            if (SelectedCable == cableId) return;
            SelectedCable = cableId;
            if (cableId != null && Selected != null)
            {
                Selected = null;
                RebuildOverlay();
                SelectionChanged?.Invoke(null);
            }

            RebuildCables();
            CableSelectionChanged?.Invoke(cableId);
        }

        /// <summary>Selects one object (or none): the others selected with Ctrl+click are let go (World/WorldScene.Selection.cs).</summary>
        public void Select(string? id)
        {
            if (Group(id) is { } group)
            {
                SelectMany(group);   // [montaj-ortami] an assembly in a world: picked whole
                return;
            }

            if (_alsoSelected.Count > 0)
            {
                _alsoSelected.Clear();
                if (string.Equals(Selected, id, StringComparison.OrdinalIgnoreCase))
                {
                    RebuildOverlay();
                    SelectionChanged?.Invoke(id);
                    return;
                }
            }

            SelectCore(id);
        }

        private void SelectCore(string? id)
        {
            if (id != null && SelectedCable != null)
            {
                SelectedCable = null;
                RebuildCables();
                CableSelectionChanged?.Invoke(null);
            }

            if (Selected == id) return;
            Selected = id;
            HighlightedJoint = null;   // [baglantilar] a joint is shown for the part it was picked on
            RebuildOverlay();
            if (_showTechnical && World?.Cables.Count > 0) RebuildCables();   // [technical] its cables lit, the last one's not
            SelectionChanged?.Invoke(id);
        }

        /// <summary>
        /// [kapak] The world as a template's cover, off screen: laid out at <paramref name="width"/> × <paramref name="height"/>,
        /// framed on what the template is about (<see cref="FrameSubject"/>) from a three-quarter view, drawn on the GPU (null: no
        /// GPU picture).
        /// </summary>
        public System.Windows.Media.Imaging.BitmapSource? RenderCover(int width, int height, Color background)
        {
            if (World == null || World.Objects.Count == 0) return null;
            Measure(new Size(width, height));
            Arrange(new Rect(0, 0, width, height));
            UpdateLayout();
            _yaw = 0.95;
            _pitch = 0.5;
            FrameSubject();
            return RobotWin.Studio.Render.GpuSnapshot.Draw(_view, width, height, background);
        }

        /// <summary>[d15-1] The cover drawn by a given renderer (the compatibility run's cards), the cover's camera.</summary>
        internal System.Windows.Media.Imaging.BitmapSource? RenderCoverWith(RobotWin.Studio.Render.GpuRenderer gpu, int width, int height, Color background)
        {
            if (World == null || World.Objects.Count == 0) return null;
            Measure(new Size(width, height));
            Arrange(new Rect(0, 0, width, height));
            UpdateLayout();
            _yaw = 0.95;
            _pitch = 0.5;
            FrameSubject();
            return RobotWin.Studio.Render.GpuSnapshot.DrawWith(gpu, _view, width, height, background);
        }

        /// <summary>
        /// [kapak] The camera on what a scene is about rather than on all of it: a floor, a table top or a sheet (a slab far
        /// wider than it is thick) stays in the picture but does not set the frame, nor does a part lying far from where the
        /// others stand (an LED at the end of a long wire); the rest is fitted to the view, its projection centred and filling
        /// it to a small margin, so the board, the robot, the machine fill the picture instead of floating in it.
        /// </summary>
        public void FrameSubject()
        {
            var boxes = new List<Rect3D>();
            foreach (var it in _items.Values)
                if (PictureBounds(it) is { IsEmpty: false } bb) boxes.Add(it.Visual.Transform.TransformBounds(bb));
            static bool Slab(Rect3D r) => Math.Max(r.SizeX, r.SizeY) > 0.25 && r.SizeZ < 0.06 * Math.Max(r.SizeX, r.SizeY);
            static Point3D Mid(Rect3D r) => new Point3D(r.X + r.SizeX / 2, r.Y + r.SizeY / 2, r.Z + r.SizeZ / 2);
            var standing = boxes.Where(r => !Slab(r)).ToList();
            if (standing.Count == 0) standing = boxes;
            if (standing.Count == 0 || ActualWidth < 20 || ActualHeight < 20)
            {
                FrameAll();
                return;
            }

            // where the parts stand: the median point; a part more than three times the median distance from it is left out
            static double Median(IEnumerable<double> xs)
            {
                var s = xs.OrderBy(x => x).ToList();
                return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
            }

            var centre = new Point3D(Median(standing.Select(r => Mid(r).X)), Median(standing.Select(r => Mid(r).Y)), Median(standing.Select(r => Mid(r).Z)));
            double typical = Median(standing.Select(r => (Mid(r) - centre).Length));
            var kept = standing.Where(r => standing.Count < 3 || (Mid(r) - centre).Length <= 3 * typical + 1e-6).ToList();
            if (kept.Count == 0) kept.Add(standing[0]);
            // a pool or a tank whose open water a part stands in is of the subject (the camera stood in the water, and the picture was its reflections)
            var held = kept.Aggregate(Rect3D.Empty, Rect3D.Union);
            foreach (var it in _items.Values)
                if (WorldPhysics.IsOpenWater(it.Object) && PictureBounds(it) is { IsEmpty: false } wb && it.Visual.Transform.TransformBounds(wb) is var pool
                    && pool.IntersectsWith(held) && Math.Max(pool.SizeX, pool.SizeY) < 8 * Math.Max(held.SizeX, Math.Max(held.SizeY, held.SizeZ))) kept.Add(pool);
            // a ground painted in its own layers (sand, clay, mats) is what a terrain template is about: the "Kum ve toprak"
            // cover showed the car on grass, its strips outside the frame
            if (World?.Terrain is { } ground && PaintedGround(ground) is { } painted) kept.Add(painted);
            var core = Rect3D.Empty;
            foreach (var r in kept) core.Union(r);

            // each part's own corners, not the corners of the box round them all: an empty corner of the table is not fitted
            var corners = new List<Point3D>(8 * kept.Count);
            foreach (var r in kept)
                for (int i = 0; i < 8; i++)
                    corners.Add(new Point3D(r.X + ((i & 1) != 0 ? r.SizeX : 0), r.Y + ((i & 2) != 0 ? r.SizeY : 0), r.Z + ((i & 4) != 0 ? r.SizeZ : 0)));
            double w = ActualWidth, h = ActualHeight, margin = 0.06 * Math.Min(w, h);
            Rect Spread()
            {
                var rect = Rect.Empty;
                foreach (var c in corners)
                {
                    var (s, _, visible) = Project(c);
                    if (!visible) return new Rect(-1e6, -1e6, 2e6, 2e6);
                    rect.Union(s);
                }

                return rect;
            }

            bool Fits() => Spread() is var r && r.Left >= margin && r.Top >= margin && r.Right <= w - margin && r.Bottom <= h - margin;
            _target = Mid(core);
            for (int round = 0; round < 3; round++)
            {
                // the nearest distance at which it all fits, then its projection centred
                double lo = 0.02, hi = Math.Max(0.3, (core.SizeX + core.SizeY + core.SizeZ) * 4);
                _distance = hi;
                UpdateCamera();
                for (int k = 0; k < 40; k++)
                {
                    _distance = (lo + hi) / 2;
                    UpdateCamera();
                    if (Fits()) hi = _distance;
                    else lo = _distance;
                }

                _distance = hi;
                UpdateCamera();
                var spread = Spread();
                double dx = (spread.Left + spread.Right) / 2 - w / 2, dy = (spread.Top + spread.Bottom) / 2 - h / 2;
                if (Math.Abs(dx) < 1 && Math.Abs(dy) < 1) break;
                var look = _camera.LookDirection;
                look.Normalize();
                var right = Vector3D.CrossProduct(look, _camera.UpDirection);
                right.Normalize();
                var up = Vector3D.CrossProduct(right, look);
                double f = w / 2 / Math.Tan(_camera.FieldOfView * Math.PI / 360);
                _target += right * (dx * _distance / f) - up * (dy * _distance / f);
            }

            UpdateCamera();
        }

        /// <summary>
        /// [kapak] Where a ground is painted in another layer than its own (the layer its corner is in), with its highest
        /// height above it; null when it is one layer.
        /// </summary>
        private static Rect3D? PaintedGround(RobotTwin.CoreSim.Mechanics.TerrainMap map)
        {
            int ground = -1, most = -1;
            foreach (int layer in map.ActiveLayers)
                if (map.LayerWeights(layer) is { } w && w[0] > most)
                    (ground, most) = (layer, w[0]);
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (int layer in map.ActiveLayers)
            {
                if (layer == ground || map.LayerWeights(layer) is not { } w) continue;
                for (int r = 0; r < map.Rows; r++)
                    for (int c = 0; c < map.Columns; c++)
                    {
                        if (w[map.Index(c, r)] < 128) continue;
                        double x = map.VertexX(c), y = map.VertexY(r);
                        x0 = Math.Min(x0, x);
                        x1 = Math.Max(x1, x);
                        y0 = Math.Min(y0, y);
                        y1 = Math.Max(y1, y);
                    }
            }

            if (x1 < x0) return null;
            return new Rect3D(x0, y0, 0, x1 - x0, y1 - y0, Math.Max(0.01, map.HeightRange.Max));
        }

        /// <summary>
        /// [home] The world as a picture for its file: every object framed from a three-quarter view (front left, from above),
        /// on a clear background (the start page puts its own sky behind it). The view on screen does not move.
        /// </summary>
        public byte[]? RenderPreview(int width = 640, int height = 400)
        {
            if (World == null || World.Objects.Count == 0 || _view.ActualWidth < 20 || _view.ActualHeight < 20) return null;
            var keep = (_target, _distance, _yaw, _pitch);
            double opacity = _view.Opacity;
            try
            {
                _yaw = 0.95;
                _pitch = 0.48;
                FrameAll();
                _distance *= 0.92;   // a little closer than the editor's framing: the picture is small
                UpdateCamera();
                _view.Opacity = 1;
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush(_view) { Stretch = Stretch.UniformToFill }, null, new Rect(0, 0, width, height));
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(dv);
                return Branding.Logo.EncodePng(bmp);
            }
            finally
            {
                (_target, _distance, _yaw, _pitch) = keep;
                UpdateCamera();
                _view.Opacity = opacity;
            }
        }

        /// <summary>Moves the camera so every object is in view.</summary>
        public void FrameAll()
        {
            if (World == null || World.Objects.Count == 0)
            {
                _target = new Point3D(0, 0, 0.02);
                _distance = 0.9;
                UpdateCamera();
                return;
            }

            var b = Rect3D.Empty;
            foreach (var it in _items.Values) b.Union(PictureBounds(it) is { IsEmpty: false } bb ? it.Visual.Transform.TransformBounds(bb) : Rect3D.Empty);
            if (b.IsEmpty) return;
            // [ui-sablon-kadraj] a tall scene (a rocket, a pendulum's frame) is aimed at its middle, a flat one a third up
            double aimZ = b.SizeZ > 0.6 * Math.Max(b.SizeX, b.SizeY) ? b.SizeZ / 2 : b.SizeZ / 3;
            _target = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + aimZ);
            _distance = Math.Max(0.25, Math.Max(b.SizeX, Math.Max(b.SizeY, b.SizeZ)) * 1.9);
            FitDistance(b);
            _yaw = ClearYaw(_yaw);
            FitDistance(b);
            UpdateCamera();
        }

        /// <summary>
        /// [ui-sablon-kadraj] The nearest camera distance at which every corner of <paramref name="b"/> is inside the view,
        /// clear of the tool strip on the left and a margin round the edges (a bisection between a bounding sphere's distance
        /// and a third of it). A rule of 1.9 × the largest side cut tall and wide scenes (the pendulum's frame, a lake).
        /// </summary>
        private void FitDistance(Rect3D b)
        {
            if (ActualWidth < 100 || ActualHeight < 100) return;
            double r = 0.5 * Math.Sqrt(b.SizeX * b.SizeX + b.SizeY * b.SizeY + b.SizeZ * b.SizeZ);
            double half = Math.Max(0.1, _camera.FieldOfView * Math.PI / 360);
            double vhalf = Math.Atan(Math.Tan(half) * ActualHeight / ActualWidth);
            double hi = Math.Max(0.05, r / Math.Sin(Math.Min(half, vhalf)) * 1.1), lo = hi / 3;
            bool Fits(double d)
            {
                _distance = d;
                UpdateCamera();
                foreach (var x in new[] { b.X, b.X + b.SizeX })
                    foreach (var y in new[] { b.Y, b.Y + b.SizeY })
                        foreach (var z in new[] { b.Z, b.Z + b.SizeZ })
                        {
                            var (s, _, visible) = Project(new Point3D(x, y, z));
                            if (!visible || s.X < 64 || s.Y < 16 || s.X > ActualWidth - 16 || s.Y > ActualHeight - 16) return false;
                        }

                return true;
            }

            if (!Fits(hi))
            {
                _distance = hi;
                return;
            }

            for (int i = 0; i < 14; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (Fits(mid)) hi = mid;
                else lo = mid;
            }

            _distance = Math.Max(0.05, hi);
        }

        /// <summary>
        /// [ui-sablon-kadraj] After <see cref="FrameAll"/>: the objects whose box reaches past the view's edges (less the
        /// view cube's corner and the tool strip), and whether the room's obstacles still block every view of them.
        /// </summary>
        public List<string> FramingProblems()
        {
            var problems = new List<string>();
            if (World == null || ActualWidth < 100 || ActualHeight < 100) return problems;
            if (_frameBlocked) problems.Add("ortamın bir engeli her açıdan görüşü kapatıyor");
            foreach (var it in _items.Values)
            {
                if (it.Visual.Content?.Bounds is not { IsEmpty: false } bb) continue;
                var b = it.Visual.Transform.TransformBounds(bb);
                foreach (var x in new[] { b.X, b.X + b.SizeX })
                    foreach (var y in new[] { b.Y, b.Y + b.SizeY })
                        foreach (var z in new[] { b.Z, b.Z + b.SizeZ })
                        {
                            var (s, _, visible) = Project(new Point3D(x, y, z));
                            if (!visible || s.X < 56 || s.Y < 8 || s.X > ActualWidth - 8 || s.Y > ActualHeight - 8)
                            {
                                problems.Add("kadraj dışında: " + it.Object.Name);
                                goto next;
                            }
                        }

                next: ;
            }

            return problems;
        }

        private bool _frameBlocked;

        /// <summary>
        /// [ui-sablon-kadraj] The yaw nearest to <paramref name="yaw"/> from which the line from the eye to the target passes
        /// no obstacle of the room (an arena's boxes; its walls are low): an obstacle box filled half the assembly's view.
        /// </summary>
        private double ClearYaw(double yaw)
        {
            _frameBlocked = false;
            if (World?.Environment is not { } env || env.Obstacles.Count == 0) return yaw;
            bool Blocked(double y)
            {
                var dir = new Vector3D(Math.Cos(_pitch) * Math.Cos(y), Math.Cos(_pitch) * Math.Sin(y), -Math.Sin(_pitch));
                var eye = _target - dir * _distance;
                foreach (var ob in env.Obstacles)
                {
                    // the segment eye → target against the obstacle's box (slab test), its last 15 % (the robot itself) left out
                    double t0 = 0, t1 = 0.85;
                    bool Slab(double o, double d, double lo, double hi)
                    {
                        if (Math.Abs(d) < 1e-12) return o >= lo && o <= hi;
                        double a = (lo - o) / d, c = (hi - o) / d;
                        if (a > c) (a, c) = (c, a);
                        t0 = Math.Max(t0, a);
                        t1 = Math.Min(t1, c);
                        return t0 <= t1;
                    }

                    var v = _target - eye;
                    if (Slab(eye.X, v.X, ob.X - ob.SizeX / 2, ob.X + ob.SizeX / 2) && Slab(eye.Y, v.Y, ob.Y - ob.SizeY / 2, ob.Y + ob.SizeY / 2)
                        && Slab(eye.Z, v.Z, 0, ob.Height)) return true;
                }

                return false;
            }

            for (int k = 0; k <= 12; k++)
            {
                // the nearest turn first: 0, +15°, −15°, +30° …
                double step = (k + 1) / 2 * (Math.PI / 12) * (k % 2 == 1 ? 1 : -1);
                if (!Blocked(yaw + step)) return yaw + step;
            }

            _frameBlocked = true;
            return yaw;
        }

        /// <summary>Camera distance from its target (m).</summary>
        public double CameraDistance
        {
            get => _distance;
            set
            {
                _distance = Math.Max(0.02, value);
                UpdateCamera();
            }
        }

        /// <summary>
        /// [crossprobe] The selected object brought into view when it is off the screen (or behind the eye): the view turns to
        /// look at it from where it stands, at the same distance; an object in view leaves the camera alone.
        /// </summary>
        public void RevealSelected()
        {
            if (Selected == null || !_items.TryGetValue(Selected, out var it) || ActualWidth < 10) return;
            var b = it.Visual.Transform.TransformBounds(PictureBounds(it));
            if (b.IsEmpty) return;
            var c = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
            var (s, _, visible) = Project(c);
            if (visible && s.X >= 40 && s.Y >= 40 && s.X <= ActualWidth - 40 && s.Y <= ActualHeight - 40) return;
            _target = c;
            UpdateCamera();
        }

        public void FrameSelected()
        {
            if (Selected == null || !_items.TryGetValue(Selected, out var it)) return;
            var b = it.Visual.Transform.TransformBounds(PictureBounds(it));
            if (b.IsEmpty) return;
            _target = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
            _distance = Math.Max(0.12, Math.Max(b.SizeX, Math.Max(b.SizeY, b.SizeZ)) * 3);
            UpdateCamera();
        }

        /// <summary>[hierarchy] Where the view looks (Unity's Move To View puts a part here).</summary>
        public Point3D ViewTarget => _target;

        /// <summary>Frames everything at its current (simulated) place.</summary>
        public void FrameCurrent()
        {
            UpdateKinematics();
            var b = Rect3D.Empty;
            foreach (var it in _items.Values)
            {
                if (PictureBounds(it) is { IsEmpty: false } bb) b.Union(new MatrixTransform3D(it.Current).TransformBounds(bb));
            }

            if (b.IsEmpty) return;
            _target = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 3);
            _distance = Math.Max(0.25, Math.Max(b.SizeX, Math.Max(b.SizeY, b.SizeZ)) * 1.9);
            UpdateCamera();
        }

        /// <summary>[overlays] The view's overlay panels (Unity's Scene view overlays): docked, floating, collapsed.</summary>
        public Shell.OverlayHost OverlayPanels { get; } = new Shell.OverlayHost();

        /// <summary>[montaj-ortami] A dragged part offered to the page first (its mates): true when the page moved it.</summary>
        public Func<string, RobotTwin.CoreSim.Mechanics.Vec3, bool>? MateDrag { get; set; }

        /// <summary>[viewcube] Raised with the camera's yaw and pitch whenever it moves.</summary>
        public event Action<double, double>? CameraTurned;

        public (double Yaw, double Pitch) CameraTurn => (_yaw, _pitch);

        /// <summary>[overlays] The camera turned to look from a direction (yaw about Z, pitch down), its target and distance kept.</summary>
        public void ViewFrom(double yaw, double pitch)
        {
            _yaw = yaw;
            _pitch = pitch;
            UpdateCamera();
        }

        /// <summary>The camera looking at a place from a direction and a distance.</summary>
        public void ViewAt(double yaw, double pitch, double distance, Point3D target)
        {
            (_yaw, _pitch, _distance, _target) = (yaw, pitch, Math.Max(0.02, distance), target);
            UpdateCamera();
        }

        public void TopView()
        {
            _yaw = Math.PI / 2;   // +X right, +Y up on screen
            _pitch = 1.5;
            UpdateCamera();
        }

        /// <summary>Point on the ground in front of the camera where new objects appear.</summary>
        public Point3D DropPoint()
        {
            var (x, y) = SnapXY(_target.X, _target.Y);   // [grid] the grid's own points, turned or not
            return new Point3D(x, y, GroundZAt(x, y)); // [terrain] on the terrain
        }

        public Point3D WorldAnchor(WorldObject o, string pin)
        {
            if (!_items.TryGetValue(o.Id, out var it)) return new Point3D(o.Pose.X, o.Pose.Y, o.Pose.Z);
            var a = it.Model.Pins.FirstOrDefault(p => p.Pin == pin);
            return a.Pin == null ? new Point3D(o.Pose.X, o.Pose.Y, o.Pose.Z) : it.Current.Transform(OnPiece(o.Id, pin, a.Local));
        }

        public IReadOnlyList<PinAnchor> PinsOf(string objectId) =>
            _items.TryGetValue(objectId, out var it) ? it.Model.Pins : (IReadOnlyList<PinAnchor>)Array.Empty<PinAnchor>();

        /// <summary>Mass of an object in kg (set by the page; default 10 g).</summary>
        public Func<WorldObject, double>? MassOf { get; set; }

        /// <summary>Physical body of an object for the world physics, taken from its 3D model.</summary>
        public WorldBodyGeometry GeometryOf(WorldObject o)
        {
            if (ReadyParts.Geometry(o) is { } readyGeometry) return readyGeometry;   // [objs] World/WorldScene.Ready.cs
            if (DriveParts.Geometry(o) is { } driveGeometry) return driveGeometry;   // [drive] Sandbox/DriveParts.cs
            // [govde-uretici] a part's body, shaft and sonar face as the core has them from the model it is drawn with; of a part
            // drawn with a model of the app's own (World/*Models.cs), only what the model does not say: what its package is made of
            // and how large it is without its leads, and whether its body is a stand-in (its heat is its datasheet's then)
            var known = o.Kind == WorldObjectKind.Component && World is { } world ? new RobotTwin.CoreSim.Automation.ApproximateGeometry(world, Library).GeometryOf(o) : null;
            if (known != null && RobotTwin.CoreSim.Models3D.ModelBody.Of(o, Library) != null)
            {
                known.MassKg = MassOf?.Invoke(o) ?? known.MassKg;
                return known;
            }

            var g = new WorldBodyGeometry { MassKg = MassOf?.Invoke(o) ?? 0.01 };
            if (known != null) (g.SpecificHeat, g.HeatSize, g.Assumed, g.Weighed) = (known.SpecificHeat, known.HeatSize, known.Assumed, known.Weighed);
            if (_items.TryGetValue(o.Id, out var it) && !it.Model.Bounds.IsEmpty)
            {
                var b = it.Model.CollisionBounds.IsEmpty ? it.Model.Bounds : it.Model.CollisionBounds;
                g.Min = new RobotTwin.CoreSim.Mechanics.Vec3(b.X, b.Y, b.Z);
                g.Max = new RobotTwin.CoreSim.Mechanics.Vec3(b.X + b.SizeX, b.Y + b.SizeY, b.Z + b.SizeZ);
                if (it.Model.Sensor is { } sr)
                {
                    g.SensorOrigin = new RobotTwin.CoreSim.Mechanics.Vec3(sr.Origin.X, sr.Origin.Y, sr.Origin.Z);
                    g.SensorAxis = new RobotTwin.CoreSim.Mechanics.Vec3(sr.Axis.X, sr.Axis.Y, sr.Axis.Z);
                }

                if (it.Model.Port is { } pf)
                {
                    g.PortName = pf.Name;
                    g.PortPivot = new RobotTwin.CoreSim.Mechanics.Vec3(pf.Pivot.X, pf.Pivot.Y, pf.Pivot.Z);
                    g.PortAxis = new RobotTwin.CoreSim.Mechanics.Vec3(pf.Axis.X, pf.Axis.Y, pf.Axis.Z);
                }
            }
            else
            {
                g.Min = new RobotTwin.CoreSim.Mechanics.Vec3(-0.01, -0.01, 0);
                g.Max = new RobotTwin.CoreSim.Mechanics.Vec3(0.01, 0.01, 0.01);
            }

            if (o.Kind == WorldObjectKind.Body)
            {
                g.Shape = o.Shape switch { "wheel" => "cylinder-y", "cylinder" => "cylinder-z", "sphere" => "sphere", _ => "box" };
                // Exact primitives stay primitives; anything else (a wing's airfoil, taper and sweep) takes its model's shape.
                if (g.Shape == "box" && o.Shape != "box" && o.Shape != "plate" && !WorldPhysics.IsShell(o) && it != null && ModelHulls.Of(it.Model) is { } wingHull)
                {
                    g.Hull = wingHull;
                    g.Shape = "hull";
                }
            }
            else if (known != null && known.Shape.StartsWith("cylinder", StringComparison.Ordinal))
            {
                g.Shape = known.Shape;   // a coin cell, a coil and a round motor roll on their round, not on a hull's facets
            }
            else if (o.Kind == WorldObjectKind.Board && World?.FindDesign(o.DesignId)?.Package.Schematic is { } design
                     && RobotTwin.CoreSim.Sandbox.PinPlaces.BoardOf(design, Library) is { } board && RobotTwin.CoreSim.Sandbox.BoardBody.Hull(board, RobotTwin.CoreSim.Design.Variants.LeftOff(design)) is { } outline)
            {
                g.Hull = outline;   // [govde-zarf] its outline and what stands on it, as a run without a window has it
                g.Shape = "hull";
            }
            else if (o.Kind == WorldObjectKind.Component && it != null && ModelHulls.Of(it.Model) is { } hull)
            {
                // [hull] the part's own 3D model, not its bounding box: round cans roll.
                g.Hull = hull;
                g.Shape = "hull";
            }
            else if (o.Kind == WorldObjectKind.Model && o.Mesh != null)
            {
                try
                {
                    // Same placement as the visual: centred in X/Y, resting on z = 0.
                    var mesh = RobotTwin.CoreSim.Mechanics.MeshModel.FromEmbedded(o.Mesh);
                    var mb = mesh.Bounds;
                    mesh.Translate(new RobotTwin.CoreSim.Mechanics.Vec3(-(mb.Min.X + mb.Max.X) / 2, -(mb.Min.Y + mb.Max.Y) / 2, -mb.Min.Z));
                    g.Mesh = mesh;
                    g.Shape = "mesh";
                }
                catch (FormatException)
                {
                }
            }

            return g;
        }

        public PortFrame? PortOf(string objectId) => _items.TryGetValue(objectId, out var it) ? it.Model.Port : null;

        public Rect3D BoundsOf(string objectId) => _items.TryGetValue(objectId, out var it) ? it.Model.Bounds : Rect3D.Empty;

        /// <summary>Length of a cable as drawn (sagging between its ends) in metres.</summary>
        public double CableLength(WorldCable cable)
        {
            return RopeLength(cable);   // [phys] the same length the rope gets (World/WorldScene.Cables.cs)
        }

        // ================================================================ scene building

        public static Matrix3D PoseMatrix(WorldPose p)
        {
            var m = Matrix3D.Identity;
            m.Rotate(new Quaternion(new Vector3D(1, 0, 0), p.Roll));
            m.Rotate(new Quaternion(new Vector3D(0, 1, 0), p.Pitch));
            m.Rotate(new Quaternion(new Vector3D(0, 0, 1), p.Yaw));
            m.Translate(new Vector3D(p.X, p.Y, p.Z));
            return m;
        }

        private void BuildEnvironment()
        {
            var g = new Model3DGroup();
            // [isik] the sun from where the world sets it (its sensors take it from there too; the view drew a fixed light
            // from 53° · 307° whatever was set), the sky's fill low from the other side, the room's ambient
            var sky = World?.Environment.Sensing ?? new RobotTwin.CoreSim.Sandbox.Sensing.SensingEnvironment();
            var toSun = sky.ToSun();
            double fillAz = (sky.LightAzimuthDeg + 180) * Math.PI / 180, fillEl = 25 * Math.PI / 180;
            _ambientLight = new AmbientLight(AmbientBase);
            _sunLight = new DirectionalLight(KeyBase, new Vector3D(-toSun.X, -toSun.Y, -toSun.Z));
            _fillLight = new DirectionalLight(FillBase, new Vector3D(-Math.Cos(fillEl) * Math.Cos(fillAz), -Math.Cos(fillEl) * Math.Sin(fillAz), -Math.Sin(fillEl)));
            g.Children.Add(_ambientLight);
            g.Children.Add(_sunLight);
            g.Children.Add(_fillLight);
            ApplyRoomLight();
            var env = World?.Environment;
            double w = env?.Width ?? 4, d = env?.Depth ?? 3;
            // [sonsuz-taban] WPF alone (no graphics card) draws this quad, an endless floor's reach as far as its lines hold;
            // the GPU renderer draws the ground to the horizon in its place (WorldScene.Ground.cs)
            double qw = env?.Endless == true ? Math.Max(200, w) : w, qd = env?.Endless == true ? Math.Max(200, d) : d;
            var ground = new MeshGeometry3D
            {
                Positions = new Point3DCollection { new Point3D(-qw / 2, -qd / 2, 0), new Point3D(qw / 2, -qd / 2, 0), new Point3D(qw / 2, qd / 2, 0), new Point3D(-qw / 2, qd / 2, 0) },
                TextureCoordinates = new PointCollection { new Point(0, qw), new Point(qw, qw), new Point(qw, 0), new Point(0, 0) },
                TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 },
                Normals = new Vector3DCollection { new Vector3D(0, 0, 1), new Vector3D(0, 0, 1), new Vector3D(0, 0, 1), new Vector3D(0, 0, 1) }
            };
            SyncTerrain(); // [terrain] sculpted terrain replaces the flat floor
            OutdoorSky(g);   // [dunya-duzenleme] a world on a terrain under a sky, on a plain (World/WorldScene.Terrain.cs)
            // [surface] the floor as its material looks (World/FloorLook.cs), else the editing grid
            var look = FloorLook.Tile(env?.FloorMaterial);
            var tile = look != null
                ? new ImageBrush(look) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) }
                : GridBrush(qw, qd);   // [grid] lines at the snap step, from the grid's position (World/WorldScene.Grid.cs)
            RenderOptions.SetBitmapScalingMode(tile, BitmapScalingMode.HighQuality);
            // the floor has no underside: from below the camera sees the parts' undersides through it, not a black slab
            if (!TerrainReplacesFloor)
            {
                var floor = new GeometryModel3D(ground, new DiffuseMaterial(tile));
                Render.GroundSheet.SetSheet(floor, FloorSheet(env, w, d));
                g.Children.Add(floor);
            }

            if (UprightGrid(w, d) is { } upright) g.Children.Add(upright);   // [grid] Unity's grid plane XZ / YZ
            if (env != null)
            {
                var wall = M.Matte(Color.FromRgb(0x4C, 0x4E, 0x55), 0.05);   // painted grey: a room's wall stands out from the dark backdrop
                if (env.HasWalls)
                {
                    // As high as the walls the robot collides with and the sensors see (WorldSpec.WallHeight).
                    double wh = Math.Max(0.01, env.WallHeight);
                    g.Children.Add(M.Model(M.Box(0, -d / 2 - 0.01, wh / 2, w, 0.02, wh), wall));
                    g.Children.Add(M.Model(M.Box(0, d / 2 + 0.01, wh / 2, w, 0.02, wh), wall));
                    g.Children.Add(M.Model(M.Box(-w / 2 - 0.01, 0, wh / 2, 0.02, d, wh), wall));
                    g.Children.Add(M.Model(M.Box(w / 2 + 0.01, 0, wh / 2, 0.02, d, wh), wall));
                }

                foreach (var ob in env.Obstacles)
                {
                    g.Children.Add(M.Model(M.Box(ob.X, ob.Y, ob.Height / 2, ob.SizeX, ob.SizeY, ob.Height), M.Matte(Color.FromRgb(0x6A, 0x5C, 0x4A), 0.05)));
                }
            }

            AppendSense(g);   // [sense] track mat and tapes (World/WorldScene.Sense.cs)
            _environment.Content = g;
        }

        private void RebuildOverlay()
        {
            foreach (var v in _anchorVisuals.Keys.ToList()) _view.Children.Remove(v);
            _anchorVisuals.Clear();
            var g = new Model3DGroup();
            _selectionBoxes.Clear();
            foreach (var selectedId in World != null ? SelectedAll : Array.Empty<string>())   // [multiselect] every selected object's box
            {
                if (!_items.TryGetValue(selectedId, out var sel)) continue;
                bool active = string.Equals(selectedId, Selected, StringComparison.OrdinalIgnoreCase);
                var b = ShownBounds(sel);   // [flex] [mesh-bolge] a bending or split body: where its pieces are drawn
                if (!b.IsEmpty)
                {
                    // [secim-cizgi] the box's edges where the part is shown ([explode]), drawn one pixel wide on the 2D layer
                    var m = ExplodedMatrix(sel.Object.Id, sel.Current);
                    _selectionBoxes.Add((FrameOf(sel, b).Select(e => (m.Transform(e.Item1), m.Transform(e.Item2))).ToArray(), active ? BoxActive : BoxOther));
                }
            }

            // [iliskili-vurgu] one object picked: what is joined or cabled to it, and its board's other parts, dashed
            if (World != null && Selected != null && SelectedAll.Count == 1 && ShowRelated)
                foreach (var id in RelatedTo(Selected))
                {
                    if (!_items.TryGetValue(id, out var rel) || EditorHidden(rel.Object)) continue;
                    var b = ShownBounds(rel);
                    if (b.IsEmpty) continue;
                    var m = ExplodedMatrix(rel.Object.Id, rel.Current);
                    _selectionBoxes.Add((FrameOf(rel, b).Select(e => (m.Transform(e.Item1), m.Transform(e.Item2))).ToArray(), BoxRelated));
                }

            AppendLightGizmo();   // [isik] World/WorldScene.LightGizmo.cs
            AppendJointHighlight(g);   // [baglantilar] World/WorldScene.JointHighlight.cs
            AppendPartPick(g);   // [kisit-sec] World/WorldScene.PartPick.cs
            AppendGap(g);   // [clearance] World/WorldScene.Explode.cs
            AppendTechnical(g);   // [technical] World/WorldScene.Technical.cs
            AppendGizmo(g); // [terrain] move/rotate/scale gizmo
            _overlay.Content = g;

            if (Tool == WorldTool.Cable && World != null)
            {
                foreach (var it in _items.Values)
                {
                    foreach (var pin in it.Model.Pins)
                    {
                        bool pending = _pendingPin != null && _pendingPin.ObjectId == it.Object.Id && _pendingPin.Pin == pin.Pin;
                        var mat = new MaterialGroup();
                        mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(pending ? Color.FromRgb(0x3C, 0xD0, 0x64) : Color.FromRgb(0xF2, 0xB8, 0x3B))));
                        mat.Children.Add(new EmissiveMaterial(new SolidColorBrush(pending ? Color.FromRgb(0x20, 0x80, 0x30) : Color.FromRgb(0x60, 0x40, 0x10))));
                        var p = it.Current.Transform(pin.Local);
                        var v = new ModelVisual3D { Content = M.Model(M.Sphere(pending ? 0.0026 : 0.0018, p.X, p.Y, p.Z, 10), mat) };
                        _view.Children.Add(v);
                        _anchorVisuals[v] = (it.Object.Id, pin.Pin);
                    }
                }
            }
        }

        private static IEnumerable<(Point3D, Point3D)> BoxEdges(Rect3D b)
        {
            var p = new Point3D[8];
            for (int i = 0; i < 8; i++) p[i] = new Point3D(b.X + ((i & 1) != 0 ? b.SizeX : 0), b.Y + ((i & 2) != 0 ? b.SizeY : 0), b.Z + ((i & 4) != 0 ? b.SizeZ : 0));
            int[,] e = { { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 }, { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };
            for (int i = 0; i < 12; i++) yield return (p[e[i, 0]], p[e[i, 1]]);
        }

        private static MeshGeometry3D Edge(Point3D a, Point3D b, double r) => Tube(new List<Point3D> { a, b }, r, 4);

        /// <summary>Tube mesh along a polyline.</summary>
        public static MeshGeometry3D Tube(IReadOnlyList<Point3D> pts, double radius, int sides = 8)
        {
            var mesh = new MeshGeometry3D();
            FillTube(mesh, pts, radius, sides);
            return mesh;
        }

        /// <summary>
        /// [perf] Fills a mesh with a tube along a polyline: its points and normals built in collections of the right size and
        /// frozen before they go in (one change for the mesh, not one per point); the triangles stay when their count does.
        /// </summary>
        /// <summary>
        /// [tup-yerinde] With <paramref name="keep"/> the mesh's own buffers are written again in place, off the mesh
        /// meanwhile (a write to a buffer a mesh holds tells the mesh each time): a wire that sways in its part is a new
        /// tube at every frame, and two new buffers a frame for each (38 kB for a wire of 100 points) were most of what the
        /// drawing thread allocated in a drive. Without it the buffers are new and frozen, as a mesh made once wants them.
        /// </summary>
        public static void FillTube(MeshGeometry3D mesh, IReadOnlyList<Point3D> pts, double radius, int sides = 8, bool keep = false)
        {
            int n = pts.Count;
            var positions = keep && mesh.Positions is { IsFrozen: false } hadPositions ? hadPositions : new Point3DCollection(n * sides);
            var normals = keep && mesh.Normals is { IsFrozen: false } hadNormals ? hadNormals : new Vector3DCollection(n * sides);
            if (keep)
            {
                mesh.Positions = NoPoints;
                mesh.Normals = NoNormals;
            }

            int at = 0;
            Span<double> cos = stackalloc double[sides], sin = stackalloc double[sides];
            for (int s = 0; s < sides; s++)
            {
                cos[s] = Math.Cos(2 * Math.PI * s / sides);
                sin[s] = Math.Sin(2 * Math.PI * s / sides);
            }

            for (int i = 0; i < n; i++)
            {
                var dir = i + 1 < n ? pts[i + 1] - pts[i] : pts[i] - pts[i - 1];
                if (dir.Length < 1e-9) dir = new Vector3D(1, 0, 0);
                dir.Normalize();
                var up = Math.Abs(dir.Z) < 0.9 ? new Vector3D(0, 0, 1) : new Vector3D(1, 0, 0);
                var u = Vector3D.CrossProduct(dir, up);
                u.Normalize();
                var v = Vector3D.CrossProduct(dir, u);
                for (int s = 0; s < sides; s++)
                {
                    var normal = u * cos[s] + v * sin[s];
                    var position = pts[i] + normal * radius;
                    if (at < positions.Count) positions[at] = position;
                    else positions.Add(position);
                    if (at < normals.Count) normals[at] = normal;
                    else normals.Add(normal);
                    at++;
                }
            }

            // (a wire that got shorter: what the longer one left)
            for (int extra = positions.Count - 1; extra >= at; extra--) positions.RemoveAt(extra);
            for (int extra = normals.Count - 1; extra >= at; extra--) normals.RemoveAt(extra);
            if (!keep)
            {
                positions.Freeze();
                normals.Freeze();
            }

            mesh.Positions = positions;
            mesh.Normals = normals;
            int triangles = Math.Max(0, n - 1) * sides * 6;
            if (mesh.TriangleIndices.Count == triangles && mesh.TriangleIndices.IsFrozen) return;
            var indices = new Int32Collection(triangles);
            for (int i = 0; i + 1 < n; i++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int a = i * sides + s, b = i * sides + (s + 1) % sides, c = a + sides, d = b + sides;
                    indices.Add(a);
                    indices.Add(c);
                    indices.Add(b);
                    indices.Add(b);
                    indices.Add(c);
                    indices.Add(d);
                }
            }

            indices.Freeze();
            mesh.TriangleIndices = indices;
        }

        // [tup-yerinde] what a mesh holds while its own buffers are written
        private static readonly Point3DCollection NoPoints = Frozen(new Point3DCollection());
        private static readonly Vector3DCollection NoNormals = Frozen(new Vector3DCollection());

        /// <summary>A hanging cable: quadratic curve sagging between the ends, never below the floor.</summary>
        private static List<Point3D> CablePath(Point3D a, Point3D b)
        {
            double span = (b - a).Length;
            var mid = new Point3D((a.X + b.X) / 2, (a.Y + b.Y) / 2, Math.Max(0.003, Math.Min(a.Z, b.Z) - 0.18 * span));
            var pts = new List<Point3D>();
            const int n = 18;
            for (int i = 0; i <= n; i++)
            {
                double t = i / (double)n, u = 1 - t;
                var p = new Point3D(u * u * a.X + 2 * u * t * mid.X + t * t * b.X, u * u * a.Y + 2 * u * t * mid.Y + t * t * b.Y, u * u * a.Z + 2 * u * t * mid.Z + t * t * b.Z);
                p.Z = Math.Max(0.0015, p.Z);
                pts.Add(p);
            }

            return pts;
        }

        public void RebuildCables()
        {
            RebuildRopes();   // [ip-cizim] the ropes go where the cables go: a rebuild, a drag, a frame of the run
            if (World == null)
            {
                _cables.Content = null;
                return;
            }

            var children = _cableChildren;
            children.Clear();
            _cableModels.Clear();
            _cableSeen.Clear();
            var lookup = new WorldLookup(World);   // [perf] once a frame, not two list walks per cable end
            var arcs = new List<(Point3D A, Point3D B, double Amps)>();   // [tel-isinma]
            double smokeDt = SmokeStep();   // [tel-isinma] smoke off a smoking cable (World/WorldScene.WireHeat.cs)
            foreach (var c in World.Cables)
            {
                var a = lookup.Find(c.A.ObjectId);
                var b = lookup.Find(c.B.ObjectId);
                if (a == null || b == null) continue;
                if (!lookup.ActiveInHierarchy(a) || !lookup.ActiveInHierarchy(b)) continue;   // [active] not in the run, not drawn
                var pa = WorldAnchor(a, c.A.Pin);
                var pb = WorldAnchor(b, c.B.Pin);
                double r = Math.Max(0.0006, Math.Sqrt(WorldCable.CrossSection(c.Awg) / Math.PI) + 0.0003);
                var color = CableColour(c.Color);
                var state = CableStateNow(c);   // [per-kilit] as the frame took it from the run
                // [tel-isinma] its insulation as it heats, and its glow at its copper's temperature (25 °C steps, shared looks)
                var hot = CableHeatNow(c);
                double? recordedAmps = null;
                if (CableHeatSource?.Invoke(c) is { } rec)   // [render-yeni-fizik] a replay: as the run recorded it
                {
                    hot = (rec.TempC, rec.Insulation, rec.Melted, rec.Arcing, rec.Gap);
                    recordedAmps = rec.Amps;
                }

                if (hot is { } h) color = InsulationColour(color, h.Insulation);
                else if (state is { Burned: true }) color = Color.FromRgb(0x2A, 0x20, 0x1A);
                if (CableColor?.Invoke(c) is Color replay) color = replay;   // [render] current colours in a replay
                int heat = hot is { } hw && !(hw.Melted && !hw.Arcing) && hw.TempC >= 475 ? (int)(hw.TempC / 25) * 25 : 0;
                double gap = hot is { Melted: true } m ? Math.Max(0.002, m.Gap) : 0;

                bool selected = c.Id == SelectedCable;
                if (selected) r *= 1.8;   // selected: thicker and lit in the accent colour
                else if (TiedToSelection(c))
                {
                    selected = true;   // [technical] a cable of the selected object: lit with it
                    r *= 1.4;
                }

                // [phys] along the rope (drapes over parts, pulled-out plugs hang free)
                var look = CableLookOf(c.Id);
                // [tup-yerinde] (the path is written into the look's spare list: no new list a wire a frame)
                var path = ExplodedCable(a, b, ref pa, ref pb, out var apart) ? apart : RopePath(c, pa, pb, out pa, out pb, out _, out _, look.Spare);   // [explode] a moved end: a slack line
                look.Tube.Material = CableMaterial(color, heat, selected);
                // [tel-tasima-cizim] A wire that lies in a part as it lay (carried with it: every wire of a car that drives) is the
                // tube it was, moved with the part: its mesh stays and only where it is drawn changes. Compared where it lies
                // in the room, each of a car's 25 wires was a new tube at every frame, 420 kB of new buffers a frame.
                var frame = _items.TryGetValue(a.Id, out var carrier) ? carrier.Current : Matrix3D.Identity;
                bool framed = frame.HasInverse;
                var inFrame = frame;
                if (framed) inFrame.Invert();
                // (a wire melted through keeps the old rule: the ends of its gap, where the arc is drawn, are places in the room)
                bool lies = r == look.Radius && gap == look.Gap && (framed && look.Framed && gap == 0 ? SamePathIn(look.Local, path, inFrame) : SamePath(look.Path, path));
                if (lies)
                {
                    look.Carry.Matrix = framed && look.Framed && gap == 0 ? look.FromFill * frame : Matrix3D.Identity;
                    CablesCarried++;
                }
                else
                {
                    CablesRebuilt++;
                    if (gap > 0 && path.Count >= 2)
                    {
                        // [tel-isinma] melted through: parted at its middle, as wide as the arc burnt it back
                        var (first, second) = PartAtMiddle(path, gap);
                        FillTube(look.Mesh, first, r, 8, true);
                        FillTube(look.Rest, second, r, 8, true);
                        look.BreakA = first[first.Count - 1];
                        look.BreakB = second[0];
                    }
                    else FillTube(look.Mesh, path, r, 8, true);

                    if (ReferenceEquals(path, look.Spare)) look.Spare = look.Path;   // the two lists change places
                    look.Path = path;
                    look.Radius = r;
                    look.Gap = gap;
                    // the tube stands where the wire lies now: seen from the part, for the frames that follow
                    look.Framed = framed;
                    look.FromFill = inFrame;
                    look.Local.Clear();
                    if (framed)
                        foreach (var point in path) look.Local.Add(inFrame.Transform(point));
                    look.Carry.Matrix = Matrix3D.Identity;
                }

                if (gap > 0)
                {
                    look.RestModel.Material = look.Tube.Material;
                    children.Add(look.RestModel);
                    if (hot is { Arcing: true }) arcs.Add((look.BreakA, look.BreakB, recordedAmps ?? state?.Current ?? 0));
                }
                else if (heat > 0 && path.Count > 0)
                {
                    var glow = RobotTwin.CoreSim.Analog.Devices.Incandescence.Glow(heat);
                    _hotSpots.Add((path[path.Count / 2], GlowColour(heat), glow.Strength));
                }

                if (hot is { } sm) CableSmoke(path, sm.Insulation, sm.TempC, smokeDt);

                // Plugs at the ends: one box moved where each plug is.
                Place(look.PlugA, pa);
                Place(look.PlugB, pb);
                _cableModels[look.Tube] = c.Id;
                children.Add(look.Tube);
                children.Add(look.PlugModelA);
                children.Add(look.PlugModelB);
            }

            WireHeatFrame(arcs);   // [tel-isinma] arcs and the light of hot wires (World/WorldScene.WireHeat.cs)
            if (_cableLooks.Count > _cableSeen.Count)
                foreach (var gone in _cableLooks.Keys.Where(k => !_cableSeen.Contains(k)).ToList()) _cableLooks.Remove(gone);
            var usb = new Model3DGroup();
            AppendUsbCables(usb);   // [radio] PC → board USB cables
            // [perf] the same models as last frame (their meshes and plugs updated in place): the group stays as it is, so
            // the scene is not handed 1 800 new children every frame (600 cables)
            if (usb.Children.Count == 0 && _cables.Content is Model3DGroup kept && SameChildren(kept, children)) return;
            var g = new Model3DGroup();
            foreach (var m in children) g.Children.Add(m);
            foreach (var m in usb.Children.ToList()) g.Children.Add(m);
            _cables.Content = g;
        }

        private readonly List<Model3D> _cableChildren = new List<Model3D>();

        private static bool SameChildren(Model3DGroup group, List<Model3D> children)
        {
            if (group.Children.Count != children.Count) return false;
            for (int i = 0; i < children.Count; i++)
                if (!ReferenceEquals(group.Children[i], children[i])) return false;
            return true;
        }

        private static readonly Dictionary<string, Color> CableColours = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);

        /// <summary>[perf] A cable's colour from its text, parsed once per text (not every frame).</summary>
        private static Color CableColour(string? text)
        {
            text ??= string.Empty;
            if (CableColours.TryGetValue(text, out var known)) return known;
            Color color;
            try
            {
                color = (Color)ColorConverter.ConvertFromString(text);
            }
            catch (Exception ex) when (ex is FormatException || ex is NotSupportedException || ex is ArgumentException)
            {
                color = Colors.OrangeRed;
            }

            if (CableColours.Count < 4096) CableColours[text] = color;
            return color;
        }

        // ================================================================ [perf] what a cable looks like, kept from frame to frame

        /// <summary>A cable's tube and plugs: the same models every frame, the tube's mesh refilled only when the rope moved.</summary>
        private sealed class CableLook
        {
            public readonly MeshGeometry3D Mesh = new MeshGeometry3D();
            public readonly GeometryModel3D Tube;
            public readonly TranslateTransform3D PlugA = new TranslateTransform3D(), PlugB = new TranslateTransform3D();
            public readonly GeometryModel3D PlugModelA, PlugModelB;
            public List<Point3D> Path = new List<Point3D>();
            public List<Point3D> Spare = new List<Point3D>();   // [tup-yerinde] where the next frame's path is written
            public double Radius = double.NaN;

            // [tel-isinma] melted through: the far half, where the ends are, the gap drawn
            public readonly MeshGeometry3D Rest = new MeshGeometry3D();
            public readonly GeometryModel3D RestModel;
            public Point3D BreakA, BreakB;
            public double Gap;

            // [tel-tasima-cizim] where the wire lay when its tube was filled, as the part it is plugged in saw it; the way from
            // the room of then to that part; and the move that takes the tube to where the part is now
            public readonly List<Point3D> Local = new List<Point3D>();
            public Matrix3D FromFill = Matrix3D.Identity;
            public bool Framed;
            public readonly MatrixTransform3D Carry = new MatrixTransform3D();

            public CableLook()
            {
                Tube = new GeometryModel3D { Geometry = Mesh, Transform = Carry };
                RestModel = new GeometryModel3D { Geometry = Rest, Transform = Carry };
                PlugModelA = new GeometryModel3D(PlugMesh, PlugMaterial) { Transform = PlugA };
                PlugModelB = new GeometryModel3D(PlugMesh, PlugMaterial) { Transform = PlugB };
            }
        }

        private static readonly MeshGeometry3D PlugMesh = Frozen(M.Box(0, 0, 0, 0.0026, 0.0026, 0.004));
        private static readonly Material PlugMaterial = Frozen(M.Matte(Color.FromRgb(0x1A, 0x1A, 0x1D)));
        private readonly Dictionary<string, CableLook> _cableLooks = new Dictionary<string, CableLook>(StringComparer.Ordinal);
        private readonly HashSet<string> _cableSeen = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<(Color Color, int Heat, bool Selected), Material> _cableMaterials = new Dictionary<(Color, int, bool), Material>();

        private static T Frozen<T>(T f) where T : Freezable
        {
            f.Freeze();
            return f;
        }

        private CableLook CableLookOf(string id)
        {
            _cableSeen.Add(id);
            if (!_cableLooks.TryGetValue(id, out var look)) _cableLooks[id] = look = new CableLook();
            return look;
        }

        private static void Place(TranslateTransform3D t, Point3D p)
        {
            t.OffsetX = p.X;   // the same value again changes nothing
            t.OffsetY = p.Y;
            t.OffsetZ = p.Z;
        }

        /// <summary>A cable's material, shared by every cable that looks the same (colour, how hot it glows, selected).</summary>
        private Material CableMaterial(Color color, int heat, bool selected)
        {
            var key = (color, heat, selected);
            if (_cableMaterials.TryGetValue(key, out var found)) return found;
            if (_cableMaterials.Count > 512) _cableMaterials.Clear();   // a replay colours cables by their current: keep it bounded
            var mat = new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            mat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), 30));
            if (heat > 0) mat.Children.Add(new EmissiveMaterial(new SolidColorBrush(GlowColour(heat))));   // [tel-isinma] its black body's colour

            if (selected) mat.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6))));
            mat.Freeze();
            return _cableMaterials[key] = mat;
        }

        /// <summary>[tel-tasima-cizim] How many wires the frames drew as the tube they were, moved with their part, and how many were filled anew (for the bench).</summary>
        internal int CablesCarried, CablesRebuilt;

        /// <summary>[tel-tasima-cizim] Whether a rope lies in its part where it lay (<paramref name="toPart"/>: from the room to the part now), every point within 20 µm.</summary>
        private static bool SamePathIn(List<Point3D> before, List<Point3D> now, Matrix3D toPart)
        {
            if (before.Count != now.Count) return false;
            const double tolerance2 = 2e-5 * 2e-5;
            for (int i = 0; i < now.Count; i++)
            {
                var d = toPart.Transform(now[i]) - before[i];
                if (d.LengthSquared > tolerance2) return false;
            }

            return true;
        }

        /// <summary>Whether a rope lies where it lay (every point within 20 µm: closer than anything on screen can show).</summary>
        private static bool SamePath(List<Point3D> before, List<Point3D> now)
        {
            if (before.Count != now.Count) return false;
            const double tolerance2 = 2e-5 * 2e-5;
            for (int i = 0; i < now.Count; i++)
            {
                var d = now[i] - before[i];
                if (d.LengthSquared > tolerance2) return false;
            }

            return true;
        }

        // ================================================================ kinematics (servo horns, motor shafts and what is fixed to them)

        private bool _kinematicsDue;   // [per-kilit] FrameScene read the kinematics: FrameBuild sets the transforms

        private void UpdateKinematics()
        {
            ReadKinematics();
            ApplyKinematics();
        }

        /// <summary>
        /// [per-kilit] Where each object is and how its port and wing stand, from the playback, the published run or the physics
        /// (and the flexible bodies, cloths, open water and the cell, which read the run themselves). True when it came from
        /// the poses the simulation thread published: the transforms can then be set without the simulation's gate.
        /// </summary>
        private bool ReadKinematics()
        {
            if (World == null) return false;
            // [per-kilit] a running world on the simulation thread publishes what the frame draws: read here, not computed
            var published = Playback == null ? Session?.DrawState() : null;   // [suzul] between the published states, by the frame's clock
            var run = Live;
            bool live = Session != null && Session.State != Simulation.SimState.Stopped;
            foreach (var it in _items.Values)
            {
                double angle = Playback != null ? Playback.PortAngle(it.Object.Id)
                    : !live ? PreviewAngle(it.Object.Id)
                    : published?.PortAngle(it.Object.Id) is { } pa ? pa
                    : run != null ? run.PortAngle(it.Object.Id) : Session!.PortAngle(it.Object);
                it.PortAngle = angle;
                // [aero] elevator / rudder / ailerons follow the live deflection
                it.FlapAngle = it.Model.Flaps.Count == 0 ? 0
                    : Playback != null ? (Playback.Value("aero/" + it.Object.Id + "/delta") is var kept && double.IsNaN(kept) ? 0 : kept)
                    : published?.WingDeflection(it.Object.Id) is { } wd ? wd
                    : run != null ? run.WingDeflection(it.Object.Id) : RobotTwin.CoreSim.Sandbox.WorldPhysics.RestDeflection(it.Object);
            }

            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var view = run?.View;
            Func<string, (RobotTwin.CoreSim.Mechanics.Vec3 Position, RobotTwin.CoreSim.Mechanics.Quat Orientation)?>? poseOf =
                Playback != null ? Playback.PoseOf
                : published != null ? id => published.PoseOf(id) ?? view!.DrawnPoseOf(id)
                : view != null ? view.DrawnPoseOf : null;   // [interpolate] drawn between steps
            if (poseOf != null)
            {
                foreach (var it in _items.Values)
                {
                    if (poseOf(it.Object.Id) is { } pose) it.Current = MatrixOf(pose);
                }
            }
            else
            {
                foreach (var it in _items.Values) Resolve(it, done, 0);
            }
            UpdateBroken(view);   // [canli-kirilma] World/WorldScene.Broken.cs
            UpdateFlex(view);   // [flex] flexible bodies bend (World/WorldScene.Flex.cs)
            UpdateCloths(view);   // [kumas-zar] cloths and sheets as their particles stand (World/WorldScene.Cloth.cs)
            UpdateWaters(view);   // [f-acik-su] open water's waves (World/WorldScene.Water.cs)
            UpdateCell();   // [arm] arm links, tools on flanges, belts, feeder cartons (World/WorldScene.Cell.cs)
            return published != null;
        }

        /// <summary>[per-kilit] The objects' transforms, ports and wings as <see cref="ReadKinematics"/> found them (WPF only: no gate needed).</summary>
        private void ApplyKinematics()
        {
            if (World == null) return;
            foreach (var it in _items.Values)
            {
                if (it.PortRotation != null) ((AxisAngleRotation3D)it.PortRotation.Rotation).Angle = it.PortAngle * 180 / Math.PI;
                if (it.Model.PortSpin != null) it.Model.PortSpin.Angle = it.Model.PortSign * it.PortAngle * 180 / Math.PI;
                foreach (var hinge in it.Model.Flaps) hinge.Angle = it.FlapAngle;
                foreach (var hinge in it.FlexHinges) hinge.Angle = it.FlapAngle;
                ((MatrixTransform3D)it.Visual.Transform).Matrix = ExplodedMatrix(it.Object.Id, ShownAt(it));   // [shell] World/WorldScene.Shells.cs; [bag-secim] or where a mate would put it
            }

            UpdateBelts();   // [drive] GT2 belts round their pulleys (World/WorldScene.Belts.cs)
        }

        private Matrix3D Resolve(Item it, HashSet<string> done, int depth)
        {
            if (done.Contains(it.Object.Id) || depth > 12) return it.Current;
            done.Add(it.Object.Id);
            it.Current = it.Placed;
            foreach (var j in World!.Joints)
            {
                if (j.Kind != WorldJointKind.Fixed)
                {
                    // [drive] A previewed hinge or slider (an imported robot's motorised axis, by joint id): the part turns
                    // about, or slides along, the joint's axis as built, carried by its parent.
                    if (j.ObjectA != it.Object.Id || PreviewAngles == null || !PreviewAngles.TryGetValue(j.Id, out double value)) continue;
                    var axis = new Vector3D(j.AxisX, j.AxisY, j.AxisZ);
                    if (axis.Length < 1e-9) axis = new Vector3D(0, 0, 1);
                    axis.Normalize();
                    var anchor = j.AnchorX == 0 && j.AnchorY == 0 && j.AnchorZ == 0 ? it.Placed.Transform(new Point3D()) : new Point3D(j.AnchorX, j.AnchorY, j.AnchorZ);
                    var turn = Matrix3D.Identity;
                    if (j.Kind == WorldJointKind.Hinge) turn.RotateAt(new Quaternion(axis, value * 180 / Math.PI), anchor);
                    else turn.Translate(axis * value);
                    if (j.ObjectB != null && _items.TryGetValue(j.ObjectB, out var holder))
                    {
                        var holderNow = Resolve(holder, done, depth + 1);
                        var back = holder.Placed;
                        back.Invert();
                        it.Current = it.Placed * turn * back * holderNow;
                    }
                    else
                    {
                        it.Current = it.Placed * turn;
                    }

                    break;
                }

                string? parentId = null, port = null;
                if (j.ObjectA == it.Object.Id && j.ObjectB != null)
                {
                    parentId = j.ObjectB;
                    port = j.PortB;
                }
                else if (j.ObjectB == it.Object.Id && !string.IsNullOrEmpty(j.PortA))
                {
                    parentId = j.ObjectA;
                    port = j.PortA;
                }

                if (parentId == null || !_items.TryGetValue(parentId, out var parent)) continue;
                var parentNow = Resolve(parent, done, depth + 1);
                var inv = parent.Placed;
                inv.Invert();
                var motion = Matrix3D.Identity;
                if (!string.IsNullOrEmpty(port) && parent.Model.Port is { } pf && pf.Name == port)
                {
                    motion.RotateAt(new Quaternion(pf.Axis, parent.PortAngle * 180 / Math.PI), pf.Pivot);
                }

                it.Current = it.Placed * inv * motion * parentNow;
                break;
            }

            return it.Current;
        }

        // ================================================================ live frame

        private TimeSpan _lastRendering = TimeSpan.MinValue;

        private void OnFrame(object? sender, EventArgs e)
        {
            // WPF may raise Rendering more than once for one frame (a D3DImage that changed asks for another pass):
            // the scene is built and drawn once per frame shown.
            if (e is RenderingEventArgs re)
            {
                if (re.RenderingTime == _lastRendering) return;
                _lastRendering = re.RenderingTime;
            }

            CameraDragFrame();   // [kamera-akis] a pan or an orbit, where the pointer is now (World/WorldScene.CameraDrag.cs)

            // [perf] Drawing runs beside the simulation thread (Simulation/SimThread.cs): it is held off while the frame reads
            // the run and builds the scene from it; the GPU draws what was built while the simulation goes on. A run that
            // cannot keep up gets three quarters of the time: the scene is rebuilt less often, the GPU redraws it between.
            bool held = false;
            if (_readBetween)
            {
                _readBetween = false;   // [kare-beklemez] read since the last frame, as soon as the simulation's long step was over
                NoteFrame(System.Diagnostics.Stopwatch.GetTimestamp(), 0);
            }
            else if (Simulation.SimThread.FrameDue(_sceneStart, _sceneCost))
            {
                long asked = System.Diagnostics.Stopwatch.GetTimestamp();
                // [halat-yaninda] the frame looks; with a hand on a part or a brush on the ground it also changes the world
                bool looks = !_pulling && !_stroking;
                _readRun ??= ReadRun;
                held = Simulation.SimThread.TryHold(looks, out var hold);
                NoteFrame(System.Diagnostics.Stopwatch.GetTimestamp(), Ms(asked));   // [takilma-nedeni]
                if (held)
                {
                    Simulation.SimThread.Paid(_readRun);
                    using (hold) ReadRun();
                    _readBetween = false;
                    BuildRead();
                }
                else
                {
                    // [kare-beklemez] the simulation is in the middle of a long step: the rest is read when it is over
                    Simulation.SimThread.Owe(_readRun, looks, _buildRead ??= BuildRead);
                }
            }

            if (!held) DrawPublished();   // [kare-beklemez] World/WorldScene.Published.cs
            Session?.TraceShown();

            long drawing = System.Diagnostics.Stopwatch.GetTimestamp();
            EasePoses();   // [bag-secim] parts on their way to where a mate would put them (World/WorldScene.MatePick.cs)
            GpuFrame();   // [render] our GPU renderer draws what the frame built (World/WorldScene.Gpu.cs)
            PlaceTechLabel();   // [technical] the label follows the camera
            PlaceJointMarks();   // [ui-montaj-baglanti] and the joints' marks
            PlaceLoadMarks();   // [yuk-cizelgesi] and what the timeline puts on the parts
            PlaceMeasure();   // [montaj-ortami] and the ruler's
            PlaceSpots();   // [bag-secim] and the mate tool's
            if (_frameCostsOn) _costGpu += Ms(drawing);   // [takilma-nedeni]
            if (e is RenderingEventArgs shown) PanTraceFrame(shown.RenderingTime);   // [kamera-akis] the bench's evenness
        }

        private Action? _readRun, _buildRead;
        private bool _readBetween;    // [kare-beklemez] the run was read between two frames: the next one shows it

        /// <summary>What a frame takes from the run, with the gate held: at the frame, or [kare-beklemez] as soon as a long step is over.</summary>
        private void ReadRun()
        {
            var now = DateTime.Now;
            double dt = Math.Min(0.1, (now - _lastFrame).TotalSeconds);
            _lastFrame = now;
            _sceneStart = System.Diagnostics.Stopwatch.GetTimestamp();
            _inFrame = true;
            try
            {
                PullFrame();   // [elle-cekme]
                FrameScene(dt);
            }
            finally
            {
                _inFrame = false;
            }

            _readBetween = true;
            _sceneCost = (System.Diagnostics.Stopwatch.GetTimestamp() - _sceneStart) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (_frameCostsOn) _costHeld += _sceneCost * 1000;
        }

        /// <summary>What <see cref="ReadRun"/> took is built, the simulation going on.</summary>
        private void BuildRead()
        {
            long building = System.Diagnostics.Stopwatch.GetTimestamp();
            Session?.FlushLog();   // [per-kilit] the log's lines the frame took, now that the simulation runs again
            FrameBuild();   // [per-kilit] what was taken from the run is built while the simulation goes on
            if (_frameCostsOn) _costBuild += Ms(building);
        }

        private long _sceneStart;     // [perf] when the last frame began building the scene (Stopwatch ticks)
        private double _sceneCost;    // and how long it took (s)
        private bool _cablesDue;      // [per-kilit] the frame read the cables: FrameBuild builds them
        private bool _inFrame;        // [per-kilit] FrameScene is taking what it shows (gate held): the building waits for FrameBuild

        /// <summary>
        /// [per-kilit] The part of a frame that needs no gate: the cables' tubes and the sensors' overlay, built from what
        /// <see cref="FrameScene"/> took from the run while it held the gate. The simulation thread goes on meanwhile.
        /// </summary>
        private void FrameBuild()
        {
            if (_kinematicsDue)
            {
                _kinematicsDue = false;
                using (Shell.Perf.Measure("kinematik (çizim)")) ApplyKinematics();   // [per-kilit] the transforms of what FrameScene read
            }

            if (_cablesDue)
            {
                _cablesDue = false;
                // nothing taken (a replay, no run): as before, under the gate when a run is on
                using (Shell.Perf.Measure("kablolar"))
                using (_cablesTaken ? default : Simulation.SimThread.Hold())
                    RebuildCables();
                _cablesTaken = false;
            }

            using (Shell.Perf.Measure("rüzgâr (çizim)")) BuildWind();   // [per-kilit] World/WorldScene.Sdk.cs
            using (Shell.Perf.Measure("sensörler")) SenseBuild();
            using (Shell.Perf.Measure("ışınlar")) BuildBeams();   // [per-kilit] the ultrasonic beams the frame read
            using (Shell.Perf.Measure("kameralar")) DrawDueCameras();
            using (Shell.Perf.Measure("hücre")) BuildCellExtras();
            using (Shell.Perf.Measure("kumaş")) BuildCloths();
            using (Shell.Perf.Measure("su")) BuildWaters();   // [per-kilit] World/WorldScene.Water.cs
            using (Shell.Perf.Measure("jetler")) BuildPlume();   // [per-kilit] World/WorldScene.Plume.cs
            BuildVapour();   // [per-kilit] World/WorldScene.Vapour.cs (measured there as "buhar")
            BuildClumps();   // [e-toprak] the dug soil's clumps (World/WorldScene.Soil.cs)
            BuildHeatPaths();   // [isil-temas] the heat paths under the thermal camera (World/WorldScene.HeatPaths.cs)
            LiquidLanded();   // [per-kilit] the surface the worker finished (World/WorldScene.Liquids.cs)
        }

        private void FrameScene(double dt)
        {
            TerrainFrame(dt); // [terrain] LOD, brush strokes
            var s = Session;
            if (s != null && s.State == Simulation.SimState.Running)
            {
                using (Shell.Perf.Measure("simülasyon")) s.Frame();
            }

            FollowHome(World != null && s != null && s.State != Simulation.SimState.Stopped);
            if (World != null && s != null && s.State != Simulation.SimState.Stopped)
            {
                using (Shell.Perf.Measure("kinematik"))
                {
                    // [per-kilit] with the poses published by the simulation thread, the transforms are set after the gate
                    _kinematicsDue = ReadKinematics();
                    if (!_kinematicsDue) ApplyKinematics();
                    if (Follow) FollowTarget(SinceFollowed());
                }

                using (Shell.Perf.Measure("canlı")) UpdateLive(dt);
                using (Shell.Perf.Measure("kablo okuma")) CaptureCables();   // [per-kilit] the tubes are built in FrameBuild
                CaptureRopes();   // [ip-cizim] the ropes' ways, under the gate
                _cablesDue = true;
                if (Selected != null || HighlightedJoint != null)
                {
                    using (Shell.Perf.Measure("seçim")) RebuildOverlay();
                }
            }

            using (Shell.Perf.Measure("efektler"))
            {
                _effects.Step(dt);
                _effects.InvalidateVisual();
            }

            using (Shell.Perf.Measure("hazır parçalar")) ReadyFrame();   // [objs] listener, propeller blur, LED / lamp lights
            using (Shell.Perf.Measure("radyo")) RadioFrame();   // [radio] waves, RF links, controller lightbars
            using (Shell.Perf.Measure("sensörler")) SenseFrame();   // [sense] sensor overlays, camera sensors (World/WorldScene.Sense.cs)
            using (Shell.Perf.Measure("rüzgâr")) SdkFrame();   // [sdk] wind arrows, wind sock, force-field regions
            using (Shell.Perf.Measure("manyetik alan")) FieldFrame();   // [em-alan] field lines and strength map (World/WorldScene.MagneticField.cs)
            using (Shell.Perf.Measure("paraşüt")) ChuteFrame();   // [launch] canopies (World/WorldScene.Parachutes.cs)
            SoilFrame();   // [e-toprak] the dug soil's clumps, built in FrameBuild (World/WorldScene.Soil.cs)
            HeatPathFrame();   // [isil-temas] the heat paths under the thermal camera, built in FrameBuild (World/WorldScene.HeatPaths.cs)
            using (Shell.Perf.Measure("jet okuma")) PlumeFrame();   // [gas] exhaust flames and smoke in the 3D scene (World/WorldScene.Plume.cs), built in FrameBuild
            if (Playback == null)
            {
                using (Shell.Perf.Measure("sıvı okuma")) LiquidFrame();   // [liquid] water and other liquids (World/WorldScene.Liquids.cs)
            }
            if (Playback == null)
            {
                using (Shell.Perf.Measure("buhar okuma")) VapourFrame();   // [vapour] steam and the vapour density view (World/WorldScene.Vapour.cs), built in FrameBuild
            }
        }

        private readonly ModelVisual3D _beams = new ModelVisual3D();

        private List<(RobotTwin.CoreSim.Mechanics.Vec3 From, RobotTwin.CoreSim.Mechanics.Vec3 To, double Range)>? _beamsTaken;

        /// <summary>Ultrasonic beams: a thin line to what the sensor sees, a dot where it hits, coloured by distance.</summary>
        private void UpdateBeams()
        {
            var run = Live?.View;
            if (run == null)
            {
                _beamsTaken = null;
                if (_beams.Content != null) _beams.Content = null;
                return;
            }

            // [per-kilit] the beams are read under the frame's gate and built after it (FrameBuild → BuildBeams)
            var taken = new List<(RobotTwin.CoreSim.Mechanics.Vec3 From, RobotTwin.CoreSim.Mechanics.Vec3 To, double Range)>();
            foreach (var it in _items.Values)
                if (it.Model.Sensor != null && run.SonarBeam(it.Object.Id) is { } beam) taken.Add((beam.From, beam.To, beam.Range));
            _beamsTaken = taken;
            if (!_inFrame) BuildBeams();
        }

        private void BuildBeams()
        {
            if (_beamsTaken is not { } taken) return;
            _beamsTaken = null;
            if (taken.Count == 0)
            {
                if (_beams.Content != null) _beams.Content = null;
                return;
            }

            if (!_view.Children.Contains(_beams)) _view.Children.Add(_beams);
            var g = new Model3DGroup();
            foreach (var beam in taken)
            {
                var a = new Point3D(beam.From.X, beam.From.Y, beam.From.Z);
                var b = new Point3D(beam.To.X, beam.To.Y, beam.To.Z);
                bool hit = !double.IsInfinity(beam.Range);
                var color = !hit ? Color.FromRgb(0x6C, 0x6C, 0x74) : beam.Range < 0.15 ? Color.FromRgb(0xE5, 0x48, 0x4D) : beam.Range < 0.5 ? Color.FromRgb(0xD4, 0xA8, 0x4B) : Color.FromRgb(0x2F, 0xC2, 0xB0);
                var mat = new EmissiveMaterial(new SolidColorBrush(color));
                g.Children.Add(new GeometryModel3D(Tube(new List<Point3D> { a, b }, 0.0007, 6), mat));
                if (hit) g.Children.Add(new GeometryModel3D(Assembly3D.Mesh.Sphere(0.003, b.X, b.Y, b.Z, 10), mat));
            }

            _beams.Content = g;
        }

        private double _faultPulse;   // [u8] the faulted parts' red pulse, about once a second

        private void UpdateLive(double dt)
        {
            _faultPulse = (_faultPulse + dt * 2 * Math.PI * 0.8) % (2 * Math.PI);
            UpdateBeams();
            var run = Session!.Engine;
            foreach (var it in _items.Values)
            {
                double t = Session.Temperature(it.Object);
                bool failed = Session.IsBurnt(it.Object.Id);   // [u8] burnt: charred
                // [u8] any other failure (a broken joint, a machine's fault): a slow red pulse that stays until the next run
                bool faulted = !failed && Session.FaultOf(it.Object.Id) != null && run?.View.IsParted(it.Object.Id) != true;   // [canli-kirilma] a part in pieces shows it itself
                // Red-hot tint from 70 °C, full at 250 °C; plastics glow from just below their glass
                // transition (where they start to sag) and are fully lit at their melting point.
                double heat = double.IsNaN(t) ? 0 : Math.Max(0, Math.Min(1, (t - 70) / 180));
                var softening = run?.View.SofteningOf(it.Object.Id);
                if (run != null)   // [thermal] part temperature from the world's heat network
                {
                    double tb = run.TemperatureOf(it.Object.Id);
                    if (softening is { } mat && !double.IsNaN(mat.GlassTransition) && !double.IsNaN(mat.MeltingPoint))
                        heat = Math.Max(heat, Math.Max(0, Math.Min(1, (tb - (mat.GlassTransition - 10)) / (mat.MeltingPoint - mat.GlassTransition + 10))));
                    else heat = Math.Max(heat, Math.Max(0, Math.Min(1, (tb - 70) / 180)));
                }
                ((SolidColorBrush)it.Model.Heat.Brush).Color = failed ? Color.FromRgb(0x18, 0x08, 0x02)
                    : faulted ? Color.FromRgb((byte)(110 + 70 * Math.Sin(_faultPulse)), 0, 0)
                    : Color.FromRgb((byte)(200 * heat), (byte)(50 * heat * heat), 0);
                if (it.Model.Instance is { } inst)
                {
                    inst.SetCharred(failed);
                    if (inst.Light != null) inst.SetBrightness(Session.Brightness(it.Object, string.Empty));
                }

                foreach (var (refDes, part) in it.Model.Parts)
                {
                    double pt = Session.PartTemperature(it.Object, refDes);
                    double ph = double.IsNaN(pt) ? 0 : Math.Max(0, Math.Min(1, (pt - 70) / 180));
                    part.SetHeat(Color.FromRgb((byte)(200 * ph), (byte)(50 * ph * ph), 0));
                    part.SetCharred(Session.PartFailed(it.Object, refDes));
                    if (part.Light != null) part.SetBrightness(Session.Brightness(it.Object, refDes));
                }

                foreach (var kv in it.Model.Lights)
                {
                    double b = Session.Brightness(it.Object, kv.Key);
                    ((SolidColorBrush)kv.Value.Brush).Color = Color.FromRgb((byte)(255 * b), (byte)(90 * b), (byte)(70 * b));
                }

                if (it.Model.Instance is { Lamps.Count: > 0 } lit && !CellParts.IsCellPart(it.Object.PartId)) ShowLamps(it.Object, lit, run);   // [bas-isik] a strip's LEDs, a light bar, a module's own LEDs

                if (run != null)
                    foreach (var screen in it.Model.Screens) screen.Show(run, it.Object.Id);

                // [buhar-hacim] a plain body smokes only if it chars (plastic, wood): a red-hot steel block does not, and under water
                // its painted smoke covered the steam and whatever stood before it
                bool chars = failed || it.Object.Kind is WorldObjectKind.Component or WorldObjectKind.Board || softening is not { MeltingPoint: > 400 };
                if (chars && (failed || heat > 0.55) && PictureBounds(it) is { IsEmpty: false } own)
                {
                    var bb = it.Visual.Transform.TransformBounds(own);
                    var top = new Point3D(bb.X + bb.SizeX / 2, bb.Y + bb.SizeY / 2, bb.Z + bb.SizeZ);
                    if (Shell.AppSettings.Current.Effects) _effects.EmitSmoke(top, failed ? 6 : 10 * heat, dt, failed);
                }
            }
        }

        /// <summary>Spark burst where a part failed.</summary>
        public void Burst(string objectId)
        {
            if (!Shell.AppSettings.Current.Effects || !_items.TryGetValue(objectId, out var it) || PictureBounds(it) is not { IsEmpty: false } own) return;
            var bb = it.Visual.Transform.TransformBounds(own);
            _effects.Burst(new Point3D(bb.X + bb.SizeX / 2, bb.Y + bb.SizeY / 2, bb.Z + bb.SizeZ), false);
        }

        public void ClearEffects()
        {
            _effects.Clear();
            ClearParachutes();   // [launch]
            ClearPlume();   // [gas]
            UpdateKinematics();
            foreach (var it in _items.Values)
            {
                ((SolidColorBrush)it.Model.Heat.Brush).Color = Colors.Black;
                foreach (var l in it.Model.Lights.Values) ((SolidColorBrush)l.Brush).Color = Colors.Black;
                if (it.Model.Instance is { Lamps.Count: > 0 } lit && !CellParts.IsCellPart(it.Object.PartId)) ShowLamps(it.Object, lit, null);
                it.Model.Instance?.SetCharred(false);
                it.Model.Instance?.SetBrightness(0);
                foreach (var screen in it.Model.Screens) screen.Dark();
                foreach (var (_, part) in it.Model.Parts)
                {
                    part.SetHeat(Colors.Black);
                    part.SetCharred(false);
                    part.SetBrightness(0);
                }
            }

            RebuildCables();
        }

        private (byte R, byte G, byte B)[] _lampColours = Array.Empty<(byte, byte, byte)>();

        /// <summary>[bas-isik] A part's own lamps in the colours the run gives them (PartLamps); dark without one.</summary>
        private void ShowLamps(WorldObject o, Models3D.ComponentInstance inst, IEngine? run)
        {
            if (_lampColours.Length != inst.Lamps.Count) _lampColours = new (byte, byte, byte)[inst.Lamps.Count];
            if (run == null) Array.Clear(_lampColours);
            else run.Circuit.LampsOf(o.Id, inst.LampNames, _lampColours);
            inst.ShowLamps(_lampColours);
        }

        // ================================================================ camera & projection

        private void UpdateCamera()
        {
            var dir = new Vector3D(Math.Cos(_pitch) * Math.Cos(_yaw), Math.Cos(_pitch) * Math.Sin(_yaw), -Math.Sin(_pitch));
            _camera.Position = _target - dir * _distance;
            _camera.LookDirection = dir * _distance;
            _camera.UpDirection = new Vector3D(0, 0, 1);
            _gizmoLayer?.InvalidateVisual();   // [gizmo] the handles follow the camera
            CameraTurned?.Invoke(_yaw, _pitch);   // [viewcube] the view cube turns with it
        }

        private (Point Screen, double Depth, bool Visible) Project(Point3D p)
        {
            var look = _camera.LookDirection;
            look.Normalize();
            var right = Vector3D.CrossProduct(look, _camera.UpDirection);
            right.Normalize();
            var up = Vector3D.CrossProduct(right, look);
            var d = p - _camera.Position;
            double z = Vector3D.DotProduct(d, look);
            if (z <= 0.001) return (default, z, false);
            double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
            double f = w / 2 / Math.Tan(_camera.FieldOfView * Math.PI / 360);
            _effects.Focal = f;
            return (new Point(w / 2 + Vector3D.DotProduct(d, right) / z * f, h / 2 - Vector3D.DotProduct(d, up) / z * f), z, true);
        }

        /// <summary>Ray from the camera through a screen point.</summary>
        private (Point3D Origin, Vector3D Dir) Ray(Point screen)
        {
            var look = _camera.LookDirection;
            look.Normalize();
            var right = Vector3D.CrossProduct(look, _camera.UpDirection);
            right.Normalize();
            var up = Vector3D.CrossProduct(right, look);
            double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
            double f = w / 2 / Math.Tan(_camera.FieldOfView * Math.PI / 360);
            var dir = look * f + right * (screen.X - w / 2) - up * (screen.Y - h / 2);
            dir.Normalize();
            return (_camera.Position, dir);
        }

        /// <summary>[montaj-proje] Where a screen point falls on the floor (metres), or null above the horizon.</summary>
        public Point3D? FloorAt(Point screen) => OnPlane(screen, 0);

        private Point3D? OnPlane(Point screen, double z)
        {
            var (o, d) = Ray(screen);
            if (Math.Abs(d.Z) < 1e-6) return null;
            double t = (z - o.Z) / d.Z;
            if (t <= 0) return null;
            return o + d * t;
        }

        private double Snap(double v) => Grid > 0 && SnapOn && !Keyboard.IsKeyDown(Key.LeftAlt) ? Math.Round(v / Grid) * Grid : v;

        // ================================================================ interaction

        private readonly Dictionary<Model3D, string> _cableModels = new Dictionary<Model3D, string>();

        /// <summary>Cable under the cursor in the last <see cref="Pick"/> (only when no object was hit first).</summary>
        private string? _pickedCable;

        private (string? ObjectId, string? Pin) Pick(Point p)
        {
            string? obj = null, pin = null;
            _pickedCable = null;
            VisualTreeHelper.HitTest(_view, PickFilter, r => // [terrain] skip floor/terrain
            {
                if (r is RayMeshGeometry3DHitTestResult hit)
                {
                    if (hit.VisualHit == _cables && hit.ModelHit != null && _cableModels.TryGetValue(hit.ModelHit, out var cid))
                    {
                        if (Tool == WorldTool.Cable || !Pickable(null, cable: true)) return HitTestResultBehavior.Continue;   // [selfilter]
                        _pickedCable = cid;
                        return HitTestResultBehavior.Stop;
                    }

                    if (_anchorVisuals.TryGetValue(hit.VisualHit, out var a))
                    {
                        obj = a.ObjectId;
                        pin = a.Pin;
                        return HitTestResultBehavior.Stop;
                    }

                    foreach (var it in _items.Values)
                    {
                        if (it.Visual == hit.VisualHit)
                        {
                            if (Tool != WorldTool.Cable && (!Pickable(it.Object) || EditorLocked(it.Object))) break;   // [selfilter] filtered out, [ui-agac-gorunurluk] or locked: clicked through
                            obj ??= it.Object.Id;
                            if (Tool != WorldTool.Cable) return HitTestResultBehavior.Stop;
                            break;
                        }
                    }
                }

                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(p));
            return (obj, pin);
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            Focus();
            var p = e.GetPosition(this);
            if (PointPickDown(e, p)) return;   // [kin] a target point for an arm (World/WorldScene.Kinematics.cs)
            if (SelectBrushDown(e, p)) return;   // [fir-secim] World/WorldScene.SelectBrush.cs
            if (!ReadOnly && PaintBrushDown(e, p)) return;   // [fir-sivi] [fir-isi] World/WorldScene.PaintBrushes.cs
            if (!ReadOnly && e.ChangedButton == MouseButton.Left && ShowsRotate && SurfaceSnapHeld && TurnSelectedToward(p)) return;   // [look-at] Unity's rotate towards a surface
            if (!ReadOnly && RopeMouseDown(e, p)) return;   // [ip-cizim] World/WorldScene.Ropes.cs
            if (!ReadOnly && EditorMouseDown(e, p)) return; // [terrain] terrain brush, prop placement, gizmo
            if (e.ChangedButton == MouseButton.Left && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && JointClick()) return;   // [ui-montaj-baglanti] a joint's mark
            bool altLeft = e.ChangedButton == MouseButton.Left && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
            if (e.ChangedButton != MouseButton.Left || altLeft)
            {
                // [robot-test] the three 3D editors alike: the middle drag and Alt+left orbit, Shift+middle and the right drag pan
                _orbit = p;
                _pan = e.ChangedButton == MouseButton.Right || (e.ChangedButton == MouseButton.Middle && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                _rightDown = e.ChangedButton == MouseButton.Right ? p : null;   // [men-bos] a right-click that does not pan
                CaptureMouse();
                return;
            }

            if (e.ClickCount == 2)
            {
                if (Pick(p).ObjectId is { } dbl)
                {
                    Select(dbl);
                    FrameSelected();
                }
                else
                {
                    TopView();
                }

                return;
            }

            var (id, pin) = Pick(p);
            switch (ReadOnly ? WorldTool.Select : Tool)
            {
                case WorldTool.Cable:
                    if (id != null && pin != null)
                    {
                        if (_pendingPin == null)
                        {
                            _pendingPin = new CableEnd { ObjectId = id, Pin = pin };
                            RebuildOverlay();
                            UpdateHint();
                        }
                        else if (!(_pendingPin.ObjectId == id && _pendingPin.Pin == pin))
                        {
                            var a = _pendingPin;
                            _pendingPin = null;
                            CableRequested?.Invoke(a, new CableEnd { ObjectId = id, Pin = pin });
                            RebuildOverlay();
                            UpdateHint();
                        }

                        return;
                    }

                    break;
                case WorldTool.Joint:
                    if (id != null)
                    {
                        JointTargetPicked?.Invoke(id);
                        return;
                    }

                    break;
                case WorldTool.Mate:
                    if (SpotClick(p)) return;   // [bag-secim] World/WorldScene.MatePick.cs
                    break;
                case WorldTool.Measure:
                    if (SpotClick(p)) return;
                    if (HasMeasure) MeasureCleared?.Invoke();   // empty room: the measurement goes, the drag orbits
                    break;
                default:
                    if (id != null && World?.Find(id) is { } o)
                    {
                        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                        {
                            ToggleSelect(id);   // [multiselect] Unity's Ctrl+click
                            return;
                        }

                        Select(id);
                        // [montaj-ortami] a part of an assembly put into a world drags the assembly: by its leading part
                        if (Group(id) != null && Selected != null && World.Find(Selected) is { } lead)
                        {
                            id = lead.Id;
                            o = lead;
                        }

                        if (PullPress(Pick(p).ObjectId ?? id, p)) return;   // [elle-cekme] a running world's part comes with the mouse (World/WorldScene.Pull.cs)
                        if (!ReadOnly && (Session == null || Session.State == Simulation.SimState.Stopped) && !EditorLocked(o)) // [terrain] locked objects stay
                        {
                            _drag = id;
                            _dragMoved = false;
                            _dragFrom = (o.Pose.X, o.Pose.Y, o.Pose.Z);
                            _dragPlaneZ = o.Pose.Z;
                            _dragStartScreen = p;
                            _dragStartZ = o.Pose.Z;
                            var hitPlane = OnPlane(p, _dragPlaneZ);
                            _dragOffset = hitPlane.HasValue ? new Point3D(o.Pose.X - hitPlane.Value.X, o.Pose.Y - hitPlane.Value.Y, 0) : new Point3D();
                            CaptureMouse();
                        }

                        return;
                    }

                    if (_pickedCable != null)
                    {
                        SelectCable(_pickedCable);
                        return;
                    }

                    if (MarqueeDown(p)) return;   // [multiselect] Shift+drag: a rectangle (World/WorldScene.Marquee.cs)
                    Select(null);
                    SelectCable(null);
                    break;
            }

            _orbit = p;
            _pan = false;
            CaptureMouse();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (TurnsCamera)
            {
                // [kamera-akis] the next frame moves the camera to where the pointer is then (World/WorldScene.CameraDrag.cs);
                // [kare-beklemez] nothing here may ask the run: these moves come without the simulation's gate
                _lastMouse = e.GetPosition(this);
                if (_thermalHoverBox != null) _thermalHoverBox.Visibility = Visibility.Collapsed;
                return;
            }

            UpdateThermalHover(e.GetPosition(_view));   // [thermal] World/WorldScene.Thermal.cs
            var p = e.GetPosition(this);
            TakePressure(e);   // [fir-ortak] a pen paints as hard as it is pressed
            if (PartPickMove(p)) return;   // [kisit-sec]
            if (PullMove(p)) return;   // [elle-cekme]
            if (SelectBrushMove(p)) return;   // [fir-secim] painting the selection
            if (PaintBrushMove(p)) return;   // [fir-sivi] [fir-isi]
            if (RopeMouseMove(p)) return;   // [ip-cizim]
            if (EditorMouseMove(e, p)) return; // [terrain]
            if (TakesSpots && _drag == null && _orbit == null)
            {
                SpotMove(p);   // [bag-secim] the next frame lights what is there
                return;
            }

            if (_drag == null && _orbit == null && e.LeftButton != MouseButtonState.Pressed && JointHover(p)) return;   // [ui-montaj-baglanti]
            if (_drag != null && World?.Find(_drag) is { } o && _items.TryGetValue(_drag, out var it))
            {
                if (!_dragMoved)
                {
                    if ((p - _dragStartScreen).Length < 3) return;
                    BeginEdit?.Invoke();
                    _dragMoved = true;
                }

                double nx = o.Pose.X, ny = o.Pose.Y, nz = o.Pose.Z;
                bool onCorner = VertexSnap(o, p, ref nx, ref ny, ref nz);   // [vertex-snap] V: corner onto corner (World/WorldScene.VertexSnap.cs)
                if (onCorner)
                {
                    // placed by its corner: no grid, no surface
                }
                else if (SurfaceSnapHeld && SurfaceUnder(p, o) is { } onto)
                {
                    // [surface-snap] Ctrl+Shift: the part's base onto the surface under the cursor (World/WorldScene.SurfaceSnap.cs)
                    nx = onto.X;
                    ny = onto.Y;
                    nz = onto.Z;
                }
                else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    double dz = -(p.Y - _dragStartScreen.Y) * _distance * 0.0016;
                    nz = Math.Max(0, SnapZ(_dragStartZ + dz));
                }
                else if (OnPlane(p, _dragPlaneZ) is { } q)
                {
                    (nx, ny) = SnapXY(q.X + _dragOffset.X, q.Y + _dragOffset.Y);   // [grid] each axis its own step, from the grid's position, in its turn
                }

                if (!onCorner) SnapDrag(o, p, ref nx, ref ny, ref nz); // [terrain] follow the terrain surface
                // [montaj-ortami] a mated part moves only along what its mates leave free, its mated parts following
                if (MateDrag != null && MateDrag(o.Id, new RobotTwin.CoreSim.Mechanics.Vec3(nx, ny, nz)))
                {
                    foreach (var item in _items.Values) item.Placed = PoseMatrix(item.Object.Pose);
                    UpdateKinematics();
                    RebuildCables();
                    RebuildOverlay();
                    return;
                }

                MoveGroupMates(o, nx - o.Pose.X, ny - o.Pose.Y, nz - o.Pose.Z); // [terrain] groups move together
                // [multiselect] the rest of the selection comes along (an assembly in a world is selected whole)
                var others = IsSelected(o.Id) ? OtherSelectedRoots(o) : new List<WorldObject>();
                foreach (var other in others) World.MoveAssembly(other, nx - o.Pose.X, ny - o.Pose.Y, nz - o.Pose.Z);
                // Whatever is mounted on the object (arms on a servo horn, a wheel on a shaft …) comes along.
                World.MoveAssembly(o, nx - o.Pose.X, ny - o.Pose.Y, nz - o.Pose.Z);
                foreach (var moved in new[] { o }.Concat(World.MountedOn(o.Id)).Concat(others.SelectMany(x => new[] { x }.Concat(World.MountedOn(x.Id)))))
                {
                    if (_items.TryGetValue(moved.Id, out var mi)) mi.Placed = PoseMatrix(moved.Pose);
                }

                UpdateKinematics();
                RebuildCables();
                RebuildOverlay();
                return;
            }

            if (MarqueeMove(p)) return;   // [multiselect]
            if (_orbit == null && _gizmoDrag == GizmoPart.None) UpdateVertexPivot(p);   // [vertex-pivot] World/WorldScene.VertexSnap.cs
            if (_orbit == null)
            {
                if (Tool == WorldTool.Cable) ShowPinTip(p);
                return;
            }

            // [kamera-akis] the next frame moves the camera to where the pointer is then (World/WorldScene.CameraDrag.cs)
        }

        /// <summary>[h-pan] Pans the camera by a drag of so many screen pixels (the bench's pan; the mouse's does the same).</summary>
        public void PanBy(double dx, double dy)
        {
            var right = Vector3D.CrossProduct(_camera.LookDirection, new Vector3D(0, 0, 1));
            right.Normalize();
            var fwd = new Vector3D(_camera.LookDirection.X, _camera.LookDirection.Y, 0);
            if (fwd.Length > 1e-6) fwd.Normalize();
            double k = _distance * 0.0016;
            _target += -right * dx * k + fwd * dy * k;
            UpdateCamera();
        }

        /// <summary>[men-bos] Where the right button went down, until it moves away (then it pans).</summary>
        private Point? _rightDown;

        /// <summary>Where the dragged object stood when the drag began.</summary>
        private (double X, double Y, double Z) _dragFrom;

        /// <summary>A drag begun (<see cref="BeginEdit"/>) that changed nothing: the page drops its undo step.</summary>
        public event Action? EditDropped;

        /// <summary>[men-bos] A right-click on empty room (not dragged, nothing under it): the page opens its Add menu there.</summary>
        public event Action? EmptyRightClick;

        /// <summary>[men-yer] Where the Add menu was opened over the ground; null: not by a click there. What is added then stands there.</summary>
        public Point3D? AddAt { get; set; }

        /// <summary>The picked parts' boxes drawn again where the parts are now (a run stopped: back where they were laid).</summary>
        internal void RedrawSelection()
        {
            if (Selected != null || HighlightedJoint != null) RebuildOverlay();
        }

        /// <summary>[montaj-ortami] A right-click on a part (not dragged): the page opens the part's menu there.</summary>
        public event Action<string>? ObjectRightClick;

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (PullUp()) return;   // [elle-cekme]
            if (SelectBrushUp()) return;   // [fir-secim]
            if (PaintBrushUp(e)) return;   // [fir-sivi] [fir-isi]
            if (e.ChangedButton == MouseButton.Right && _rightDown is { } down)
            {
                _rightDown = null;
                var up = e.GetPosition(this);
                if ((up - down).Length < 4 && !ReadOnly)
                {
                    using var gate = Simulation.SimThread.Hold();   // [tekerlek-beklemez] a click after all: the menu asks the run
                    NoteRightClick(TranslatePoint(down, _view));   // [cap-nokta]
                    var under = Pick(up).ObjectId;
                    _orbit = null;
                    ReleaseMouseCapture();
                    if (under == null)
                    {
                        AddAt = (PickGround(up) ?? OnPlane(up, 0)) is { } ground ? new Point3D(ground.X, ground.Y, 0) : (Point3D?)null;
                        EmptyRightClick?.Invoke();
                    }
                    else ObjectRightClick?.Invoke(under);
                    return;
                }
            }

            if (MarqueeUp(e.GetPosition(this))) return;   // [multiselect]
            _vertexOffset = null;   // [vertex-snap] the next drag takes its own corner
            if (EditorMouseUp(e)) return; // [terrain]
            if (_drag != null && _dragMoved && World?.Find(_drag) is { } o)
            {
                // a drag let go where it began (the grid or a snap took it back) moved nothing: no "moved", no undo step
                if (Math.Abs(o.Pose.X - _dragFrom.X) < 1e-9 && Math.Abs(o.Pose.Y - _dragFrom.Y) < 1e-9 && Math.Abs(o.Pose.Z - _dragFrom.Z) < 1e-9)
                {
                    EditDropped?.Invoke();
                    _dragMoved = false;
                }
                else
                {
                    EditCommitted?.Invoke($"{o.Name} taşındı ({o.Pose.X * 1000:F0}, {o.Pose.Y * 1000:F0}, {o.Pose.Z * 1000:F0} mm)");
                }
            }

            if (_drag != null && _dragMoved) TrySnapDropped(_drag);   // [objs] drop a wheel / propeller onto a shaft
            _drag = null;
            CameraDragFrame();   // [kamera-akis] where the pointer was let go
            _orbit = null;
            ReleaseMouseCapture();
        }

        private readonly ToolTip _pinTip = new ToolTip { Placement = System.Windows.Controls.Primitives.PlacementMode.Relative };

        /// <summary>Cable tool: names the pin under the cursor (and its voltage while simulating).</summary>
        private void ShowPinTip(Point p)
        {
            var (id, pin) = Pick(p);
            var o = id != null ? World?.Find(id) : null;
            if (o == null || pin == null || !_items.TryGetValue(o.Id, out var it))
            {
                _pinTip.IsOpen = false;
                return;
            }

            var anchor = it.Model.Pins.FirstOrDefault(a => a.Pin == pin);
            string text = $"{o.Name} · {anchor.Label}";
            if (Session != null && Session.State != Simulation.SimState.Stopped)
            {
                double v = Session.Voltage(new CableEnd { ObjectId = o.Id, Pin = pin });
                if (!double.IsNaN(v)) text += "  ·  " + RobotTwin.CoreSim.Design.SiValue.Shown(v, "V");
            }

            int wired = World!.Cables.Count(c => (c.A.ObjectId == o.Id && c.A.Pin == pin) || (c.B.ObjectId == o.Id && c.B.Pin == pin));
            if (wired > 0) text += $"  ·  {wired} kablo";
            _pinTip.Content = text;
            _pinTip.PlacementTarget = this;
            _pinTip.HorizontalOffset = p.X + 14;
            _pinTip.VerticalOffset = p.Y + 10;
            _pinTip.IsOpen = true;
        }

        public void CancelTool()
        {
            _pendingPin = null;
            if (_tapeBrush) TapeBrushOn = false;   // [fir-serit] Esc puts the track brush away
            if (_selectBrush) SelectBrushOn = false;   // [fir-secim] and the selection brush
            if (_liquidBrush) LiquidBrushOn = false;   // [fir-sivi]
            if (_heatBrush) HeatBrushOn = false;   // [fir-isi]
            RebuildOverlay();
            UpdateHint();
        }

        /// <summary>[overlays] The hint line under the scene shown or not.</summary>
        public bool ShowHint
        {
            get => HintShown;
            set => HintShown = value;
        }

        /// <summary>[overlays] Draws the overlays again after one was switched (the handle, the sensors' beams).</summary>
        public void RefreshOverlays()
        {
            RebuildOverlay();
            InvalidateVisual();
        }

        /// <summary>[r-disari] The mouse hint at the view's foot, hidden while a picture or a film is taken.</summary>
        public bool HintShown
        {
            get => _hint.ReadLocalValue(VisibilityProperty) == DependencyProperty.UnsetValue;
            set
            {
                if (value) _hint.ClearValue(VisibilityProperty);   // its style shows it while there is a text
                else _hint.Visibility = Visibility.Collapsed;
            }
        }

        private void UpdateHint()
        {
            // [ui-aciklama-kalinti] the tool in use and its values only; how to use it is in the guide
            _hint.Text = Tool switch
            {
                WorldTool.Cable => _pendingPin == null ? "Kablo" : $"Kablo · {_pendingPin.Pin} →",
                WorldTool.Joint => "Bağla",
                WorldTool.Mate => "Bağ",
                WorldTool.Measure => "Ölç",
                WorldTool.Rope => RopeHint(),   // [ip-cizim]
                _ when _selectBrush => $"Seçim fırçası · {SelectBrushRadius:0} px",   // [fir-secim]
                _ when _liquidBrush && LiquidBrushText.Length > 0 => $"Sıvı fırçası · {LiquidBrushText}",   // [fir-sivi]
                _ when _liquidBrush => $"Sıvı fırçası · %{FillLevel * 100:0} · {PourDepth * 1000:0} mm",   // [fir-sivi]
                _ when _heatBrush => $"Isı fırçası · {HeatBrushText}",   // [fir-isi]
                _ when _tapeBrush => $"Pist fırçası · {TapeWidth * 1000:0} mm",   // [fir-serit] [fir-ortak]
                _ => string.Empty
            };
        }
    }
}
