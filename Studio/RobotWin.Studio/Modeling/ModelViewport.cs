using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotWin.Studio.Modeling
{
    /// <summary>
    /// Blender-style 3D viewport of a <see cref="ModelEditor"/>: turntable camera, grid floor,
    /// object/edit rendering, picking, box selection, transform gizmo and modal G/R/S, E, I operators.
    /// </summary>
    public sealed partial class ModelViewport : Grid
    {
        // ------------------------------------------------------------------ colours
        internal static readonly Color BackColor = Color.FromRgb(0x15, 0x15, 0x18);
        internal static readonly Color GridMinor = Color.FromRgb(0x1F, 0x1F, 0x24);
        internal static readonly Color GridMajor = Color.FromRgb(0x2B, 0x2B, 0x31);
        internal static readonly Color AxisXColor = Color.FromRgb(0xE5, 0x4B, 0x55);
        internal static readonly Color AxisYColor = Color.FromRgb(0x7C, 0xC0, 0x48);
        internal static readonly Color AxisZColor = Color.FromRgb(0x4C, 0x8D, 0xF6);
        internal static readonly Color GridAxisX = Color.FromRgb(0x7A, 0x2E, 0x36);
        internal static readonly Color GridAxisY = Color.FromRgb(0x46, 0x6A, 0x2C);
        internal static readonly Color ActiveColor = Color.FromRgb(0xC4, 0xD6, 0xFF);
        internal static readonly Color SelectColor = Color.FromRgb(0x6E, 0x9B, 0xFF);
        internal static readonly Color WireColor = Color.FromRgb(0x0C, 0x0C, 0x0E);
        internal static readonly Color WireLight = Color.FromRgb(0x8A, 0x8E, 0x98);
        internal static readonly Color EditMeshColor = Color.FromRgb(0x9A, 0x9E, 0xA8);
        internal static readonly Color EditFaceColor = Color.FromRgb(0x8F, 0xA9, 0xE6);

        /// <summary>[mesh-bolge] A flexible region's faces (a living hinge, a fold line), told apart from the rigid rest.</summary>
        internal static readonly Color RegionColor = Color.FromRgb(0xD9, 0xA4, 0x41);

        /// <summary>[mesh-bolge] The faces of an object's flexible regions (empty when none).</summary>
        private static HashSet<int> FlexFaces(ModelObject o) =>
            o.Regions == null ? new HashSet<int>() : new HashSet<int>(o.Regions.Where(r => r.Flexible).SelectMany(r => r.Faces));

        private sealed class Entry
        {
            public ModelObject Obj = null!;
            public PolyMesh Mesh = null!;
            public MeshModel Tri = null!;
            public int[] TriFace = Array.Empty<int>();
            public MeshBvh? Bvh;
            public Affine World;
            public Affine Inverse;
            public ModelVisual3D Visual = null!;
            public bool IsEdit;

            /// <summary>[section] The faces the section view's plane made (flat and hatched); null when not cut.</summary>
            public HashSet<int>? Caps;

            /// <summary>[section] Their hatching, in the object's own coordinates, and its lines on the GPU.</summary>
            public List<(Vec3 A, Vec3 B)>? Hatch;
            public Render.LineSet? HatchLines;

            /// <summary>[section] How far its cut faces are drawn before the plane (mm): where two parts are in the same place, one is seen and both are hatched.</summary>
            public double CapLift;

            // world-space caches for outlines
            public Vec3[]? WV;
            public Vec3[]? WN;
            public Vec3[]? WC;

            /// <summary>[gpu-cizgi] Its edges on the GPU: all, the sharp ones, and the chosen ones of an edited mesh with what was chosen then.</summary>
            public Render.LineSet? AllLines, ShapeLines, FlatLines, SharpLines, ChosenLines, Points, ChosenPoints;
            public int Chosen, FacesThen, VerticesThen;

            /// <summary>[duz-kenar] Of each edge, whether it lies inside a flat face cut into triangles.</summary>
            public bool[]? Flat;

            /// <summary>[agir-parca] The mesh's edges with the two faces beside each (Two -1: an open edge, or one more than two faces share).</summary>
            public (int A, int B, int One, int Two)[]? Edges;

            public MeshBvh Bvh_() => Bvh ??= new MeshBvh(Tri);

            public void EnsureWorld()
            {
                if (WV != null) return;
                Vec3[] wv = Mesh.Vertices.Select(World.Apply).ToArray(), wn = new Vec3[Mesh.Faces.Count], wc = new Vec3[Mesh.Faces.Count];
                Each(wn.Length, f =>
                {
                    wn[f] = PolyMesh.NewellNormal(Mesh.Faces[f], wv).Normalized();
                    var c = Vec3.Zero;
                    foreach (int v in Mesh.Faces[f]) c += wv[v];
                    wc[f] = c / Math.Max(1, Mesh.Faces[f].Length);
                });
                (WV, WN, WC) = (wv, wn, wc);
                if (Edges != null) return;
                var edges = new List<(int, int, int, int)>(Mesh.Faces.Count * 2);
                foreach (var kv in Mesh.EdgeFaces())
                {
                    var (a, b) = PolyMesh.EdgeOf(kv.Key);
                    edges.Add((a, b, kv.Value[0], kv.Value.Count == 2 ? kv.Value[1] : -1));
                }

                Edges = edges.ToArray();
            }

            public void InvalidateWorld()
            {
                WV = null;
                WN = null;
                WC = null;
            }
        }

        private readonly ModelEditor _ed;
        private readonly Viewport3D _view = new Viewport3D { ClipToBounds = true, IsHitTestVisible = false };
        private readonly PerspectiveCamera _persp = new PerspectiveCamera();
        private readonly OrthographicCamera _ortho = new OrthographicCamera();
        private readonly ModelVisual3D _lights = new ModelVisual3D();
        private readonly DirectionalLight _key = new DirectionalLight(Color.FromRgb(0xC8, 0xC8, 0xCC), new Vector3D(0, 0, -1));
        private readonly DirectionalLight _fill = new DirectionalLight(Color.FromRgb(0x4A, 0x4C, 0x55), new Vector3D(0, 0, 1));
        private readonly DirectionalLight _rim = new DirectionalLight(Color.FromRgb(0x30, 0x32, 0x3A), new Vector3D(0, 0, 1));
        private readonly ModelVisual3D _grid = new ModelVisual3D();
        private readonly ModelVisual3D _objects = new ModelVisual3D();
        private readonly ModelVisual3D _overlay3d = new ModelVisual3D();
        private readonly ModelVisual3D _edges3d = new ModelVisual3D();
        private readonly Render.GpuHost _gpu;
        private readonly ModelOverlay _overlay;
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();

        public ModelViewport(ModelEditor editor)
        {
            _ed = editor;
            Cam = new ViewCamera();
            Background = new SolidColorBrush(BackColor);
            ClipToBounds = true;
            Focusable = true;
            FocusVisualStyle = null;
            _view.Camera = _persp;
            var lightGroup = new Model3DGroup();
            lightGroup.Children.Add(new AmbientLight(Color.FromRgb(0x3C, 0x3D, 0x44)));
            lightGroup.Children.Add(_key);
            lightGroup.Children.Add(_fill);
            lightGroup.Children.Add(_rim);
            _lights.Content = lightGroup;
            foreach (var drawn in new[] { _grid, _edges3d, _overlay3d }) Render.Annotation.SetIsAnnotation(drawn, true);   // [gpu-cizgi] lines shade nothing: the floor's left blurred marks on the part
            _view.Children.Add(_lights);
            _view.Children.Add(_grid);
            _view.Children.Add(_objects);
            _view.Children.Add(_edges3d);
            _view.Children.Add(_overlay3d);
            Children.Add(_view);
            // [render] our GPU renderer draws the view (an orthographic eye stands 20 orbit distances back).
            _gpu = Render.GpuHost.Attach(this, _view, focus: () => Cam.Ortho ? Cam.Distance * 20 : Cam.Distance);
            _gpu.Switched += () => Dispatcher.BeginInvoke(new Action(RefreshOverlays));   // [gpu-cizgi]
            _overlay = new ModelOverlay(this);
            Children.Add(_overlay);
            Loads = new LoadOverlay(this) { Visibility = Visibility.Collapsed };
            Children.Add(Loads);
            RenderOptions.SetEdgeMode(_view, EdgeMode.Unspecified);

            SizeChanged += (_, _) =>
            {
                Cam.Width = Math.Max(1, ActualWidth);
                Cam.Height = Math.Max(1, ActualHeight);
                UpdateCamera();
            };
            MouseDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseUp += OnMouseUp;
            MouseWheel += OnWheel;
            MouseEnter += (_, _) =>
            {
                if (!(Keyboard.FocusedElement is TextBox)) Focus();
            };
            _ed.Changed += OnEditorChanged;
            Rebuild();
            UpdateCamera();
        }

        public ViewCamera Cam { get; }

        /// <summary>[yuk-oklari] The strength study's loads drawn on the part.</summary>
        internal LoadOverlay Loads { get; }

        internal ModelEditor Editor => _ed;

        /// <summary>Right click without dragging (the page opens a context menu).</summary>
        public event Action<Point>? ContextMenuRequested;

        /// <summary>Raised after the camera moved (for the page's view label).</summary>
        public event Action? ViewChanged;

        public Point MousePosition => Mouse.GetPosition(this);

        private void OnEditorChanged(ModelChange change)
        {
            if ((change & (ModelChange.Geometry | ModelChange.Mode)) != 0) Rebuild();
            else if (_ed.Mode == EditorMode.Edit && (change & ModelChange.Selection) != 0) RefreshEditMesh(false);
            else RefreshOverlays();
        }

        // ================================================================ camera

        public string ViewName { get; private set; } = "Perspektif";

        public void UpdateCamera()
        {
            var f = Cam.Forward;
            var up = Cam.Up;
            var pos = Cam.Position;
            if (Cam.Ortho)
            {
                var far = pos - f * Cam.Distance * 20;
                _ortho.Position = new Point3D(far.X, far.Y, far.Z);
                _ortho.LookDirection = new Vector3D(f.X, f.Y, f.Z);
                _ortho.UpDirection = new Vector3D(up.X, up.Y, up.Z);
                _ortho.Width = Cam.OrthoWidth;
                _ortho.NearPlaneDistance = Cam.Distance * 0.5;
                _ortho.FarPlaneDistance = Cam.Distance * 60;
                if (_view.Camera != _ortho) _view.Camera = _ortho;
            }
            else
            {
                _persp.Position = new Point3D(pos.X, pos.Y, pos.Z);
                _persp.LookDirection = new Vector3D(f.X, f.Y, f.Z);
                _persp.UpDirection = new Vector3D(up.X, up.Y, up.Z);
                _persp.FieldOfView = Cam.FieldOfView;
                _persp.NearPlaneDistance = Math.Max(0.01, Cam.Distance * 0.01);
                _persp.FarPlaneDistance = Cam.Distance * 60 + 2000;
                if (_view.Camera != _persp) _view.Camera = _persp;
            }

            // key light from the upper left of the eye, fill from the lower right, rim from behind
            var k = (f + Cam.Right * 0.55 - up * 0.75).Normalized();
            _key.Direction = new Vector3D(k.X, k.Y, k.Z);
            var fl = (f - Cam.Right * 0.6 + up * 0.5).Normalized();
            _fill.Direction = new Vector3D(fl.X, fl.Y, fl.Z);
            var r = (-f * 0.6 - up * 0.8).Normalized();
            _rim.Direction = new Vector3D(r.X, r.Y, r.Z);
            RefreshOverlays();
            if (_cube == null) AddViewCube();
            _cube?.SetCamera(Cam.Yaw, Cam.Pitch);
            ViewChanged?.Invoke();
        }

        private RobotWin.Studio.Shell.ViewCube? _cube;

        /// <summary>
        /// [robot-test] The view cube Montaj and Dünya have, top right where the axis balls were: a face or a corner looks from
        /// there; it turns with the camera.
        /// </summary>
        private void AddViewCube()
        {
            if (_cube != null) return;
            _cube = new RobotWin.Studio.Shell.ViewCube { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 22, 22, 0) };
            _cube.SetCamera(Cam.Yaw, Cam.Pitch);
            _cube.ViewRequested += (yaw, pitch) => SetView(yaw, pitch, FaceName(yaw, pitch), Cam.Ortho);
            Children.Add(_cube);
            _overlay.CubeShown = true;
        }

        /// <summary>The side the view cube turned to, by the name its key gives it; a corner or an edge is the user's own view.</summary>
        private static string FaceName(double yaw, double pitch)
        {
            const double near = 0.02;
            if (Math.Abs(pitch) > Math.PI / 2 - near) return pitch > 0 ? "Üstten" : "Alttan";
            if (Math.Abs(pitch) > near) return "Kullanıcı";
            foreach (var (side, name) in new[] { (Math.PI / 2, "Önden"), (-Math.PI / 2, "Arkadan"), (Math.PI, "Sağdan"), (0.0, "Soldan") })
                if (Math.Abs(Math.IEEERemainder(yaw - side, 2 * Math.PI)) < near) return name;
            return "Kullanıcı";
        }

        public void SetView(double yaw, double pitch, string name, bool ortho = true)
        {
            Cam.Yaw = yaw;
            Cam.Pitch = pitch;
            Cam.Ortho = ortho;
            ViewName = name + (ortho ? " Ortografik" : " Perspektif");
            UpdateCamera();
        }

        public void ViewFront(bool opposite = false) => SetView(opposite ? -Math.PI / 2 : Math.PI / 2, 0, opposite ? "Arkadan" : "Önden");
        public void ViewRight(bool opposite = false) => SetView(opposite ? 0 : Math.PI, 0, opposite ? "Soldan" : "Sağdan");
        public void ViewTop(bool opposite = false) => SetView(Math.PI / 2, opposite ? -Math.PI / 2 + 1e-6 : Math.PI / 2 - 1e-6, opposite ? "Alttan" : "Üstten");

        public void ToggleOrtho()
        {
            Cam.Ortho = !Cam.Ortho;
            ViewName = Cam.Ortho ? ViewName.Replace("Perspektif", "Ortografik") : ViewName.Replace("Ortografik", "Perspektif");
            UpdateCamera();
        }

        /// <summary>Looks along the axis bubble that was clicked (from that side towards the centre).</summary>
        internal void ViewAlong(Vec3 axisFromCenter)
        {
            if (axisFromCenter.Z > 0.5) ViewTop();
            else if (axisFromCenter.Z < -0.5) ViewTop(true);
            else if (axisFromCenter.X > 0.5) ViewRight();
            else if (axisFromCenter.X < -0.5) ViewRight(true);
            else if (axisFromCenter.Y < -0.5) ViewFront();
            else ViewFront(true);
        }

        public void FrameAll() => FrameBounds(VisibleBounds());

        public void FrameSelected()
        {
            var b = Aabb.Empty;
            if (_ed.Mode == EditorMode.Edit && _ed.EditMesh != null && _ed.Active != null)
            {
                var w = _ed.Doc.WorldMatrix(_ed.Active);
                var verts = _ed.SelectedVertexSet();
                if (verts.Count == 0) verts = new HashSet<int>(Enumerable.Range(0, _ed.EditMesh.Vertices.Count));
                foreach (int v in verts) b = b.Include(w.Apply(_ed.EditMesh.Vertices[v]));
            }
            else
            {
                foreach (var o in _ed.SelectedObjects)
                {
                    if (_entries.TryGetValue(o.Id, out var e)) b = b.Union(Aabb.FromPoints(e.Mesh.Vertices.Select(e.World.Apply)));
                }
            }

            FrameBounds(b.IsEmpty ? VisibleBounds() : b);
        }

        private Aabb VisibleBounds()
        {
            var b = Aabb.Empty;
            foreach (var e in _entries.Values)
            {
                if (e.Mesh.Vertices.Count > 0) b = b.Union(Aabb.FromPoints(e.Mesh.Vertices.Select(e.World.Apply)));
            }

            return b;
        }

        private void FrameBounds(Aabb b)
        {
            if (b.IsEmpty)
            {
                Cam.Target = new Vec3(0, 0, 10);
                Cam.Distance = 220;
                UpdateCamera();
                return;
            }

            Cam.Target = b.Center;
            double radius = Math.Max(2, b.Size.Length / 2);
            double fov = Cam.FieldOfView * Math.PI / 180 * Math.Min(1, Cam.Height / Math.Max(1, Cam.Width));
            Cam.Distance = radius / Math.Sin(Math.Max(0.2, fov / 2)) * 1.05;
            UpdateCamera();
        }

        // ================================================================ scene

        /// <summary>[section] The section view's plane (every object cut along it, the front taken away); null: whole objects.</summary>
        public SectionPlane? Section { get; set; }

        /// <summary>
        /// [analysis] Faces coloured by an analysis (Pages/ModelPage.Analysis.cs): each face's class for a body (its mesh,
        /// its placement), coloured by <see cref="AnalysisColors"/>; null: the bodies' own colours.
        /// </summary>
        public Func<ModelObject, PolyMesh, Affine, FaceClasses>? Analysis { get; set; }

        public Color[] AnalysisColors { get; set; } = Array.Empty<Color>();

        /// <summary>
        /// [part-study] An object drawn as a study's result (Pages/ModelPage.Study.cs): the model it returns (the part's frame,
        /// mm) in place of the object's own surface; null for the object: drawn as it is.
        /// </summary>
        public Func<ModelObject, Model3D?>? ResultModel { get; set; }

        /// <summary>Re-creates the object visuals from the document.</summary>
        public void Rebuild()
        {
            _entries.Clear();
            var group = new List<Visual3D>();
            _objects.Children.Clear();
            foreach (var o in _ed.Doc.Objects)
            {
                bool isEdit = _ed.Mode == EditorMode.Edit && o.Id == _ed.ActiveId && _ed.EditMesh != null;
                if (!o.Visible && !isEdit) continue;
                var e = new Entry { Obj = o, IsEdit = isEdit, Visual = new ModelVisual3D() };
                e.Mesh = isEdit ? _ed.EditMesh! : o.LocalMesh();
                if (!isEdit && Section != null)
                {
                    // [section] the object as the plane leaves it: wholly in front, it is not shown (nor picked)
                    var (cut, caps) = SectionView.Cut(e.Mesh, _ed.Doc.WorldMatrix(o), Section);
                    if (cut.IsEmpty) continue;
                    e.Mesh = cut;
                    e.Caps = caps.Count > 0 ? caps : null;
                }

                _entries[o.Id] = e;
            }

            HatchCuts();
            foreach (var e in _entries.Values)
            {
                BuildEntry(e);
                _objects.Children.Add(e.Visual);
            }

            RefreshOverlays();
        }

        /// <summary>[section] The cut faces' hatching: as many lines over the whole cut whatever its size, each part's at an angle or a distance of its own.</summary>
        private void HatchCuts()
        {
            if (Section == null) return;
            var cut = _entries.Values.Where(e => e.Caps != null).ToList();
            foreach (var e in cut) e.World = _ed.Doc.WorldMatrix(e.Obj);
            Vec3 lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), hi = -lo;
            foreach (var v in cut.SelectMany(e => e.Caps!.SelectMany(f => e.Mesh.Faces[f]).Select(i => e.World.Apply(e.Mesh.Vertices[i]))))
                (lo, hi) = (new Vec3(Math.Min(lo.X, v.X), Math.Min(lo.Y, v.Y), Math.Min(lo.Z, v.Z)), new Vec3(Math.Max(hi.X, v.X), Math.Max(hi.Y, v.Y), Math.Max(hi.Z, v.Z)));
            for (int k = 0; k < cut.Count; k++)
            {
                cut[k].Hatch = SectionView.Hatch(cut[k].Mesh, cut[k].Caps!, cut[k].World, Section, (hi - lo).Length / HatchCount * (1 + k / 2 % 3 * 0.35), k % 2 == 0 ? 45 : 135);
                cut[k].CapLift = (hi - lo).Length * 1e-4 * k / cut.Count;
            }
        }

        private const int HatchCount = 70;

        /// <summary>[section] The hatching's colour: darker than the part's, or lighter than a dark one's.</summary>
        private static Color HatchColor(Entry e)
        {
            var c = PartColor(e.Obj);
            bool dark = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 70;
            byte Of(byte v) => (byte)(dark ? v + (255 - v) * 0.45 : v * 0.45);
            return Color.FromRgb(Of(c.R), Of(c.G), Of(c.B));
        }

        private static Color PartColor(ModelObject o) => ModelGeometry.ParseColor(o.Color, Color.FromRgb(0xB9, 0xBF, 0xC9));

        private void BuildEntry(Entry e, bool shape = true)
        {
            if (shape || e.Edges == null)
            {
                e.Tri = e.Mesh.Triangulate(out e.TriFace);
                e.Bvh = null;
                e.Edges = null;
                e.Flat = null;
                e.AllLines = e.ShapeLines = e.FlatLines = e.SharpLines = e.ChosenLines = e.Points = e.ChosenPoints = null;
                e.World = _ed.Doc.WorldMatrix(e.Obj);
                e.Inverse = e.World.Inverse();
                e.InvalidateWorld();
            }

            e.Visual.Content = BuildModel(e);
            e.Visual.Transform = new MatrixTransform3D(ModelGeometry.ToMatrix(e.World));
        }

        private Model3D? BuildModel(Entry e)
        {
            if (_ed.Shading == ShadingMode.Wireframe && !e.IsEdit) return null;
            bool xray = _ed.Shading != ShadingMode.Solid;
            var o = e.Obj;
            if (e.IsEdit)
            {
                var g = new Model3DGroup();
                var faceSel = new HashSet<int>(_ed.SelectedFaceList());
                var flexEdit = FlexFaces(o);
                var plain = ModelGeometry.BuildSolid(e.Mesh, e.Tri, e.TriFace, o.SmoothShading, o.AutoSmoothAngle, f => !faceSel.Contains(f) && !flexEdit.Contains(f));
                var m1 = ModelGeometry.Solid(EditMeshColor, xray);
                g.Children.Add(new GeometryModel3D(plain, m1) { BackMaterial = xray ? m1 : ModelGeometry.Solid(Color.FromRgb(0x50, 0x3A, 0x3A), false) });
                if (flexEdit.Count > 0)
                {
                    var flex = ModelGeometry.BuildSolid(e.Mesh, e.Tri, e.TriFace, o.SmoothShading, o.AutoSmoothAngle, f => flexEdit.Contains(f) && !faceSel.Contains(f));
                    var mr = ModelGeometry.Solid(RegionColor, xray);
                    g.Children.Add(new GeometryModel3D(flex, mr) { BackMaterial = mr });
                }
                if (faceSel.Count > 0)
                {
                    var sel = ModelGeometry.BuildSolid(e.Mesh, e.Tri, e.TriFace, o.SmoothShading, o.AutoSmoothAngle, faceSel.Contains);
                    var m2 = ModelGeometry.Solid(EditFaceColor, xray);
                    g.Children.Add(new GeometryModel3D(sel, m2) { BackMaterial = m2 });
                }

                return g;
            }

            if (ResultModel?.Invoke(o) is { } result) return result;   // [part-study] the result's colours on the (deformed) part
            var color = PartColor(o);
            var caps = e.Caps;
            var mat = ModelGeometry.Solid(color, xray);
            var back = xray ? mat : ModelGeometry.Solid(Color.FromRgb(0x60, 0x30, 0x30), false);
            Model3D body;
            if (Analysis != null && e.Mesh.Faces.Count > 0)
            {
                // [analysis] one surface per class, each in its colour (the cut faces keep theirs)
                var classes = Analysis(o, e.Mesh, e.World).Class;
                var parts = new Model3DGroup();
                for (int k = -1; k < AnalysisColors.Length; k++)
                {
                    int kk = k;
                    bool Pick(int f) => (caps == null || !caps.Contains(f)) && f < classes.Length && classes[f] == kk;
                    if (!Enumerable.Range(0, classes.Length).Any(Pick)) continue;
                    var km = k < 0 ? mat : ModelGeometry.Solid(AnalysisColors[k], xray);
                    parts.Children.Add(new GeometryModel3D(ModelGeometry.BuildSolid(e.Mesh, e.Tri, e.TriFace, o.SmoothShading, o.AutoSmoothAngle, Pick), km) { BackMaterial = back });
                }

                body = parts;
            }
            else if (FlexFaces(o) is { Count: > 0 } flex)
            {
                // [mesh-bolge] the flexible regions in their own colour, the rigid rest in the part's
                bool Rigid(int f) => !flex.Contains(f) && (caps == null || !caps.Contains(f));
                var parts = new Model3DGroup();
                parts.Children.Add(new GeometryModel3D(ModelGeometry.BuildSolid(e.Mesh, e.Tri, e.TriFace, o.SmoothShading, o.AutoSmoothAngle, Rigid), mat) { BackMaterial = back });
                var mr = ModelGeometry.Solid(RegionColor, xray);
                parts.Children.Add(new GeometryModel3D(ModelGeometry.BuildSolid(e.Mesh, e.Tri, e.TriFace, o.SmoothShading, o.AutoSmoothAngle, f => flex.Contains(f) && (caps == null || !caps.Contains(f))), mr) { BackMaterial = back });
                body = parts;
            }
            else
            {
                var geo = ModelGeometry.BuildSolid(e.Mesh, e.Tri, e.TriFace, o.SmoothShading, o.AutoSmoothAngle, caps == null ? null : f => !caps.Contains(f));
                body = new GeometryModel3D(geo, mat) { BackMaterial = back };
            }

            if (caps == null) return body;
            // [section] the cut faces in the part's colour, unlit: flat beside its shaded surfaces
            var capMat = xray ? mat : ModelGeometry.Unlit(color);
            var group = new Model3DGroup();
            group.Children.Add(body);
            var lift = e.Inverse.ApplyVector((Section?.Normal ?? Vec3.Zero) * e.CapLift);
            group.Children.Add(new GeometryModel3D(ModelGeometry.BuildSolid(e.Mesh, e.Tri, e.TriFace, false, 0, caps.Contains), capMat) { BackMaterial = capMat, Transform = new TranslateTransform3D(lift.X, lift.Y, lift.Z) });
            return group;
        }

        /// <summary>Updates object placements after transform edits (no geometry rebuild).</summary>
        public void RefreshTransforms()
        {
            foreach (var e in _entries.Values)
            {
                var w = _ed.Doc.WorldMatrix(e.Obj);
                e.World = w;
                e.Inverse = w.Inverse();
                e.InvalidateWorld();
                e.Visual.Transform = new MatrixTransform3D(ModelGeometry.ToMatrix(w));
            }

            RefreshOverlays();
        }

        /// <summary>Rebuilds the edited object's geometry (vertex moves, extrude preview …).</summary>
        public void RefreshEditMesh() => RefreshEditMesh(true);

        /// <param name="shape">False: only what is chosen changed (the triangles and edges stay).</param>
        private void RefreshEditMesh(bool shape)
        {
            var a = _ed.Active;
            if (a == null || !_entries.TryGetValue(a.Id, out var e) || !e.IsEdit) return;
            shape |= !ReferenceEquals(e.Mesh, _ed.EditMesh) || e.Mesh.Faces.Count != e.FacesThen || e.Mesh.Vertices.Count != e.VerticesThen;
            e.Mesh = _ed.EditMesh!;
            (e.FacesThen, e.VerticesThen) = (e.Mesh.Faces.Count, e.Mesh.Vertices.Count);
            BuildEntry(e, shape);
            RefreshOverlays();
        }

        // ================================================================ camera-dependent overlays

        public void RefreshOverlays()
        {
            using (Shell.Perf.Measure("floor")) BuildGrid();
            using var timing = Shell.Perf.Measure("overlay lines");
            var rb = new Ribbons(Cam);
            bool editing = _ed.Mode == EditorMode.Edit;
            bool onGpu = PutEdges();
            bool showAllWire = _ed.Shading != ShadingMode.Solid || _ed.WireOverlay;
            var sel = new HashSet<string>(_ed.Selected);
            foreach (var e in _entries.Values)
            {
                if (e.IsEdit) continue;
                e.EnsureWorld();
                bool selected = sel.Contains(e.Obj.Id);
                bool active = e.Obj.Id == _ed.ActiveId;
                if (onGpu) continue;
                foreach (var (a, b) in e.Hatch ?? new List<(Vec3 A, Vec3 B)>()) rb.Line(e.World.Apply(a), e.World.Apply(b), HatchColor(e), 1.0);
                if (showAllWire && _ed.Shading == ShadingMode.Solid)
                {
                    // CAD-style edge overlay: sharp (feature) edges and open borders only
                    var wc = Color.FromRgb(0x14, 0x15, 0x19);
                    foreach (var (a, b, one, two) in e.Edges!)
                        if (two < 0 || e.WN![one].Dot(e.WN[two]) < FeatureCos) rb.Line(e.WV![a], e.WV[b], wc, 1.3);
                }
                else if (showAllWire)
                {
                    var wc = selected ? (active ? ActiveColor : SelectColor) : WireLight;
                    foreach (int i in Worth(e, Lines.All)) rb.Line(e.WV![e.Edges![i].A], e.WV[e.Edges[i].B], wc, selected ? 1.4 : 1.0);
                }

                if (selected && !editing && _ed.Shading == ShadingMode.Solid) Silhouette(rb, e, active ? ActiveColor : SelectColor);
            }

            if (editing) EditOverlay(rb, onGpu);
            ModalOverlay(rb);
            MeasureOverlay(rb);
            _overlay3d.Content = rb.IsEmpty ? null : rb.Build();
            _overlay.InvalidateVisual();
        }

        private static readonly double FeatureCos = Math.Cos(25 * Math.PI / 180);

        private void Silhouette(Ribbons rb, Entry e, Color color)
        {
            foreach (int i in Worth(e, Lines.Outline)) rb.Line(e.WV![e.Edges![i].A], e.WV[e.Edges[i].B], color, 3.0);
        }

        // ================================================================ [agir-parca] parts of hundreds of thousands of faces

        /// <summary>A loop on every core where there is much of it.</summary>
        private static void Each(int count, Action<int> body)
        {
            if (count < 20_000)
            {
                for (int i = 0; i < count; i++) body(i);
                return;
            }

            System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, count), range =>
            {
                for (int i = range.Item1; i < range.Item2; i++) body(i);
            });
        }

        /// <summary>Which faces look at the eye.</summary>
        private bool[] Fronts(Entry e)
        {
            Vec3 eye = Cam.Position, ahead = Cam.Forward;
            bool flat = Cam.Ortho;
            Vec3[] wn = e.WN!, wc = e.WC!;
            var front = new bool[wn.Length];
            Each(front.Length, f => front[f] = flat ? wn[f].Dot(ahead) < 0 : wn[f].Dot(wc[f] - eye) < 0);
            return front;
        }

        /// <summary>Past this many lines the shortest are left out of a frame.</summary>
        private const int ManyLines = 12_000;

        private enum Lines
        {
            All,

            /// <summary>Those the part does not hide with its own body.</summary>
            Facing,

            /// <summary>Those between a face that looks at the eye and one that does not, and open ones.</summary>
            Outline
        }

        /// <summary>
        /// The edges worth drawing now. All that are asked for, up to a number; past it those in the picture and long enough on the screen to be told
        /// apart: a bumper of 291 thousand edges seen whole had most of them shorter than a pixel, and a frame of them took half a second.
        /// </summary>
        private IEnumerable<int> Worth(Entry e, Lines which)
        {
            var edges = e.Edges!;
            bool few = edges.Length <= ManyLines;
            if (few && which != Lines.Outline) return Enumerable.Range(0, edges.Length);
            var front = which == Lines.All ? null : Fronts(e);
            bool Asked(int i)
            {
                var (_, _, one, two) = edges[i];
                return which == Lines.All || (which == Lines.Outline ? two < 0 || front![one] != front[two] : front![one] || (two >= 0 && front[two]));
            }

            if (few) return Enumerable.Range(0, edges.Length).Where(Asked);
            var at = new (double X, double Y, bool Seen)[e.WV!.Length];
            Vec3 eye = Cam.Position, ahead = Cam.Forward, right = Cam.Right, up = Cam.Up;
            double w = Cam.Width, h = Cam.Height, near = Cam.Distance * 1e-4, focal = Cam.Focal, flat = Cam.OrthoScale;
            bool ortho = Cam.Ortho;
            Each(at.Length, v =>
            {
                var d = e.WV[v] - eye;
                double z = d.Dot(ahead), k = ortho ? 1 / flat : focal / Math.Max(z, near);
                at[v] = (w / 2 + k * d.Dot(right), h / 2 - k * d.Dot(up), ortho || z > near);
            });
            var length = new float[edges.Length];
            Each(edges.Length, i =>
            {
                var (pa, pb) = (at[edges[i].A], at[edges[i].B]);
                bool away = !pa.Seen && !pb.Seen || Math.Max(pa.X, pb.X) < 0 || Math.Min(pa.X, pb.X) > w || Math.Max(pa.Y, pb.Y) < 0 || Math.Min(pa.Y, pb.Y) > h;
                length[i] = away || !Asked(i) ? 0 : (float)Math.Max(Math.Abs(pa.X - pb.X), Math.Abs(pa.Y - pb.Y));
            });
            var tall = new int[64];   // (how many there are of each length, to find the one that leaves few enough)
            foreach (float l in length) tall[Math.Min(63, (int)(l * 2))]++;
            int least = 63, sum = tall[63];
            while (least > 1 && sum + tall[least - 1] <= ManyLines) sum += tall[--least];
            return Enumerable.Range(0, edges.Length).Where(i => length[i] * 2 >= Math.Max(1, least));
        }

        // ================================================================ [gpu-cizgi] the edges on the GPU

        private int _edgesKey;

        /// <summary>
        /// The parts' outlines and edges, laid out on the GPU: put there again only when a shape, what is chosen or the look changes, not as the view
        /// turns. False where the GPU does not draw the view: they are laid out here then, as many as a frame bears.
        /// </summary>
        private bool PutEdges()
        {
            if (!_gpu.Drawn)
            {
                if (_edges3d.Content != null) _edges3d.Content = null;
                _edgesKey = 0;
                return false;
            }

            bool editing = _ed.Mode == EditorMode.Edit, solid = _ed.Shading == ShadingMode.Solid;
            var chosen = new HashSet<string>(_ed.Selected);
            var key = new HashCode();
            key.Add(_ed.Shading);
            key.Add(_ed.WireOverlay);
            key.Add(_ed.Element);
            foreach (var e in _entries.Values)
            {
                e.EnsureWorld();
                key.Add(RuntimeHelpers.GetHashCode(e.Edges!));
                key.Add(e.World);
                key.Add(chosen.Contains(e.Obj.Id) ? e.Obj.Id == _ed.ActiveId ? 2 : 1 : 0);
                key.Add(e.IsEdit);
                if (e.IsEdit) key.Add(ChosenKey());
            }

            int now = key.ToHashCode();
            if (now == _edgesKey && _edges3d.Content != null) return true;
            _edgesKey = now;
            var all = new Model3DGroup();
            foreach (var e in _entries.Values)
            {
                bool selected = chosen.Contains(e.Obj.Id), active = e.Obj.Id == _ed.ActiveId;
                var own = new Model3DGroup { Transform = new MatrixTransform3D(ModelGeometry.ToMatrix(e.World)) };
                if (e.IsEdit)
                {
                    own.Children.Add((e.FlatLines ??= LinesOf(e, i => WithinFlat(e, i))).Draw(FlatWireColor, 0.8, Render.LineSet.Which.All));
                    own.Children.Add((e.ShapeLines ??= LinesOf(e, i => !WithinFlat(e, i))).Draw(WireColor, 1.1, Render.LineSet.Which.All));
                    int what = ChosenKey();
                    if (e.ChosenLines == null || e.Chosen != what) (e.ChosenLines, e.ChosenPoints, e.Chosen) = (LinesOf(e, ChosenEdges(e)), null, what);
                    if (e.ChosenLines.Indices.Length > 0) own.Children.Add(e.ChosenLines.Draw(SelectColor, 1.8, Render.LineSet.Which.All));
                    if (_ed.Element == ElementMode.Vertex)
                    {
                        own.Children.Add((e.Points ??= PointsOf(e, null)).Draw(WireColor, 4.5, Render.LineSet.Which.All));
                        if (_ed.SelVerts.Count > 0) own.Children.Add((e.ChosenPoints ??= PointsOf(e, _ed.SelVerts)).Draw(ActiveColor, 6, Render.LineSet.Which.All));
                    }
                }
                else
                {
                    if (e.Hatch?.Count > 0) own.Children.Add((e.HatchLines ??= HatchOf(e)).Draw(HatchColor(e), 1.0, Render.LineSet.Which.All));
                    if (!solid) own.Children.Add((e.AllLines ??= LinesOf(e, null)).Draw(selected ? active ? ActiveColor : SelectColor : WireLight, selected ? 1.4 : 1.0, Render.LineSet.Which.All));
                    else if (_ed.WireOverlay) own.Children.Add((e.SharpLines ??= LinesOf(e, i => e.Edges![i] is var (_, _, one, two) && (two < 0 || e.WN![one].Dot(e.WN[two]) < FeatureCos))).Draw(SharpColor, 1.3, Render.LineSet.Which.All));
                    if (selected && !editing && solid) own.Children.Add((e.AllLines ??= LinesOf(e, null)).Draw(active ? ActiveColor : SelectColor, 3.0, Render.LineSet.Which.Outline));
                }

                all.Children.Add(own);
            }

            all.Freeze();
            _edges3d.Content = all;
            return true;
        }

        /// <summary>[duz-kenar] An edge of the triangles a flat face with holes is cut into: it is there to be chosen, and drawn fainter than the shape's own edges and the cuts put in by hand.</summary>
        private static bool WithinFlat(Entry e, int edge) => (e.Flat ??= FlatInside(e))[edge];

        /// <summary>Of each edge, whether it lies inside a flat face that has a triangle in it (one cut by hand has none).</summary>
        private static bool[] FlatInside(Entry e)
        {
            var edges = e.Edges!;
            var wn = e.WN!;
            var of = new int[wn.Length];   // (the flat face each belongs to, as the first of its pieces)
            for (int f = 0; f < of.Length; f++) of[f] = f;
            int Of(int f)
            {
                while (of[f] != f) f = of[f] = of[of[f]];
                return f;
            }

            var flat = new bool[edges.Length];
            for (int i = 0; i < edges.Length; i++)
            {
                var (_, _, one, two) = edges[i];
                if (two < 0 || wn[one].Dot(wn[two]) <= FlatCos) continue;
                flat[i] = true;
                of[Of(one)] = Of(two);
            }

            var cut = new bool[of.Length];
            for (int f = 0; f < of.Length; f++)
                if (e.Mesh.Faces[f].Length == 3) cut[Of(f)] = true;
            for (int i = 0; i < edges.Length; i++) flat[i] &= cut[Of(edges[i].One)];
            return flat;
        }

        /// <summary>The pieces of the flat face a polygon is one of, where that is cut into triangles; else the polygon alone.</summary>
        private static List<int> FlatFace(Entry e, int face)
        {
            var beside = new Dictionary<int, List<int>>();
            for (int i = 0; i < e.Edges!.Length; i++)
            {
                if (!WithinFlat(e, i)) continue;
                var (_, _, one, two) = e.Edges[i];
                foreach (var (f, g) in new[] { (one, two), (two, one) })
                {
                    if (!beside.TryGetValue(f, out var near)) beside[f] = near = new List<int>();
                    near.Add(g);
                }
            }

            var pieces = new List<int> { face };
            var seen = new HashSet<int> { face };
            for (int i = 0; i < pieces.Count; i++)
                if (beside.TryGetValue(pieces[i], out var near))
                    foreach (int g in near)
                        if (seen.Add(g)) pieces.Add(g);
            return pieces;
        }

        /// <summary>How many of a mesh's edges lie inside a flat face cut into triangles.</summary>
        internal static int CountFlatInside(PolyMesh mesh)
        {
            var e = new Entry { Mesh = mesh, World = Affine.Identity };
            e.EnsureWorld();
            return FlatInside(e).Count(x => x);
        }

        private static readonly double FlatCos = Math.Cos(0.1 * Math.PI / 180);
        private static readonly Color FlatWireColor = Color.FromRgb((byte)((WireColor.R + EditMeshColor.R) / 2), (byte)((WireColor.G + EditMeshColor.G) / 2), (byte)((WireColor.B + EditMeshColor.B) / 2));

        private static readonly Color SharpColor = Color.FromRgb(0x14, 0x15, 0x19);

        /// <summary>What is chosen of the edited mesh, as one number.</summary>
        private int ChosenKey()
        {
            int sum = 0;   // (whatever order the sets give them in)
            foreach (int v in _ed.SelVerts) sum += HashCode.Combine(v, 1);
            foreach (int f in _ed.SelFaces) sum += HashCode.Combine(f, 2);
            return HashCode.Combine(sum, _ed.SelVerts.Count, _ed.SelFaces.Count, _ed.Element);
        }

        private Func<int, bool> ChosenEdges(Entry e)
        {
            if (_ed.Element != ElementMode.Face)
            {
                var vs = _ed.SelectedVertexSet();
                return i => vs.Contains(e.Edges![i].A) && vs.Contains(e.Edges[i].B);
            }

            var edges = new HashSet<long>();
            foreach (int f in _ed.SelFaces)
                if (f < e.Mesh.Faces.Count && e.Mesh.Faces[f] is var loop)
                    for (int k = 0; k < loop.Length; k++) edges.Add(PolyMesh.EdgeKey(loop[k], loop[(k + 1) % loop.Length]));
            return i => edges.Contains(PolyMesh.EdgeKey(e.Edges![i].A, e.Edges[i].B));
        }

        /// <summary>A mesh's points, each with how long its shortest edge is; those asked for are shown however near they stand.</summary>
        private static Render.LineSet PointsOf(Entry e, ICollection<int>? which)
        {
            static System.Numerics.Vector3 F(Vec3 v) => new System.Numerics.Vector3((float)v.X, (float)v.Y, (float)v.Z);
            if (which != null) return Render.LineSet.Dots(which.Where(v => v < e.Mesh.Vertices.Count).Select(v => (F(e.Mesh.Vertices[v]), float.MaxValue)).ToList());
            var near = new float[e.Mesh.Vertices.Count];
            Array.Fill(near, 1e9f);
            foreach (var (a, b, _, _) in e.Edges!)
            {
                float length = (float)(e.Mesh.Vertices[a] - e.Mesh.Vertices[b]).Length;
                (near[a], near[b]) = (Math.Min(near[a], length), Math.Min(near[b], length));
            }

            return Render.LineSet.Dots(near.Select((d, v) => (F(e.Mesh.Vertices[v]), d)).ToList());
        }

        /// <summary>[section] The cut's hatching, in the object's own frame.</summary>
        private static Render.LineSet HatchOf(Entry e)
        {
            static System.Numerics.Vector3 F(Vec3 v) => new System.Numerics.Vector3((float)v.X, (float)v.Y, (float)v.Z);
            var none = new System.Numerics.Vector3(float.NaN);
            var normal = F(PolyMesh.NewellNormal(e.Mesh.Faces[e.Caps!.First()], e.Mesh.Vertices).Normalized());
            return Render.LineSet.From(e.Hatch!.Select(l => (F(l.A), F(l.B), normal, none)).ToList());
        }

        /// <summary>A mesh's edges, or those of them asked for, in its own frame.</summary>
        private static Render.LineSet LinesOf(Entry e, Func<int, bool>? which)
        {
            static System.Numerics.Vector3 F(Vec3 v) => new System.Numerics.Vector3((float)v.X, (float)v.Y, (float)v.Z);
            var normal = new System.Numerics.Vector3[e.Mesh.Faces.Count];
            Each(normal.Length, f => normal[f] = F(PolyMesh.NewellNormal(e.Mesh.Faces[f], e.Mesh.Vertices).Normalized()));
            var none = new System.Numerics.Vector3(float.NaN);
            var list = new List<(System.Numerics.Vector3, System.Numerics.Vector3, System.Numerics.Vector3, System.Numerics.Vector3)>(which == null ? e.Edges!.Length : 64);
            for (int i = 0; i < e.Edges!.Length; i++)
            {
                if (which != null && !which(i)) continue;
                var (a, b, one, two) = e.Edges[i];
                list.Add((F(e.Mesh.Vertices[a]), F(e.Mesh.Vertices[b]), normal[one], two < 0 ? none : normal[two]));
            }

            return Render.LineSet.From(list);
        }

        private void EditOverlay(Ribbons rb, bool onGpu)
        {
            var a = _ed.Active;
            if (a == null || !_entries.TryGetValue(a.Id, out var e)) return;
            e.EnsureWorld();
            if (onGpu)
            {
                if (_ed.Element == ElementMode.Face)
                    foreach (int f in _ed.SelFaces)
                        if (f < e.WC!.Length) rb.Dot(e.WC[f], ActiveColor, 5);
                return;
            }

            var vs = _ed.SelectedVertexSet();
            bool face = _ed.Element == ElementMode.Face;
            var selFaces = face ? _ed.SelFaces : new HashSet<int>(_ed.SelectedFaceList());
            var faceEdges = new HashSet<long>();
            foreach (int f in selFaces)
            {
                var loop = e.Mesh.Faces[f];
                for (int k = 0; k < loop.Length; k++) faceEdges.Add(PolyMesh.EdgeKey(loop[k], loop[(k + 1) % loop.Length]));
            }

            bool heavy = e.Edges!.Length > ManyLines;
            var ends = heavy && _ed.Element == ElementMode.Vertex ? new HashSet<int>(vs.Count <= ManyLines ? vs : Enumerable.Empty<int>()) : null;
            foreach (int i in Worth(e, _ed.Shading == ShadingMode.Solid ? Lines.Facing : Lines.All))
            {
                var (va, vb, _, _) = e.Edges[i];
                if (ends != null && (e.WV![va] - e.WV[vb]).Length > 10 * Cam.PixelSize(e.WV[va]))   // (no dots nearer to one another than they are wide)
                {
                    ends.Add(va);
                    ends.Add(vb);
                }

                bool s = face ? faceEdges.Contains(PolyMesh.EdgeKey(va, vb)) : vs.Contains(va) && vs.Contains(vb);
                bool flat = !s && WithinFlat(e, i);
                rb.Line(e.WV![va], e.WV[vb], s ? SelectColor : flat ? FlatWireColor : WireColor, s ? 1.8 : flat ? 0.8 : 1.1);
            }

            if (_ed.Element == ElementMode.Vertex)
            {
                foreach (int v in ends ?? Enumerable.Range(0, e.WV!.Length)) rb.Dot(e.WV[v], vs.Contains(v) ? ActiveColor : WireColor, vs.Contains(v) ? 6 : 4.5);
            }
            else if (face)
            {
                for (int f = 0; f < e.WC!.Length; f++)
                {
                    if (selFaces.Contains(f)) rb.Dot(e.WC[f], ActiveColor, 5);
                }
            }
        }

        private double _gridStep = 10;

        private void BuildGrid()
        {
            var rb = new Ribbons(Cam, 0);
            // adaptive spacing: about 30–60 major cells across the view
            double viewSize = Cam.Ortho ? Cam.OrthoWidth : Cam.Distance * 1.2;
            double major = Math.Pow(10, Math.Ceiling(Math.Log10(Math.Max(1e-3, viewSize / 8))));
            double minor = major / 10;
            _gridStep = minor;
            bool topish = Math.Abs(Cam.Forward.Z) > 0.25 || !Cam.Ortho;
            if (topish)
            {
                // [izgara-ufuk] to the horizon: each ring in lines ten times as far apart, gone where they would
                // stand closer together than a few pixels. It was one square, and ended at its sides
                var middle = Cam.OnPlane(new Point(Cam.Width / 2, Cam.Height / 2), Vec3.Zero, Vec3.UnitZ) is { } seen && (seen - Cam.Target).Length < 4 * Cam.Distance ? seen : Cam.Target;
                double far = major * 160;
                Vec3 eye = Cam.Position, ahead = Cam.Forward;
                double focal = Cam.Focal, flat = Cam.OrthoScale;
                double At(double v, double step) => Math.Round(v / step) * step;
                foreach (var (step, reach, colour, parts) in new[] { (minor, major * 4, GridMinor, 4), (major, major * 18, GridMajor, 8), (major * 10, far, GridMajor, 16) })
                {
                    double cx = At(middle.X, step), cy = At(middle.Y, step);
                    int n = (int)Math.Round(reach / step);
                    for (int way = 0; way < 2; way++)
                        for (int i = -n; i <= n; i++)
                        {
                            double v = (way == 0 ? cx : cy) + i * step;
                            if (Math.Abs(v) < step * 0.01 || step < major * 5 && Math.Abs(Math.IEEERemainder(v, step * 10)) < step * 0.01) continue;   // an axis', or the next ring's
                            Ring(way, v, way == 0 ? cy : cx, step, reach, parts, colour, 1);
                        }
                }

                if (Math.Abs(middle.Y) < far) Ring(1, 0, middle.X, major * 10, far, 24, GridAxisX, 1.6);
                if (Math.Abs(middle.X) < far) Ring(0, 0, middle.Y, major * 10, far, 24, GridAxisY, 1.6);

                // a line of the floor in pieces (along y at x = v, or along x at y = v), each as bright as its neighbour is far off on the screen
                void Ring(int way, double v, double from, double step, double reach, int parts, Color colour, double width)
                {
                    Vec3 Place(double along) => way == 0 ? new Vec3(v, along, 0) : new Vec3(along, v, 0);
                    for (int p = 0; p < parts; p++)
                    {
                        Vec3 a = Place(from - reach + 2 * reach * p / parts), b = Place(from - reach + 2 * reach * (p + 1) / parts);
                        Vec3 mid = (a + b) * 0.5, to = mid - eye;
                        double deep = Math.Max(Cam.Distance * 0.05, to.Dot(ahead)), apart = Cam.Ortho ? step / flat * Math.Abs(ahead.Z) : step * focal / deep * Math.Min(1, Math.Abs(eye.Z) / to.Length);
                        int shade = (int)Math.Round(6 * Math.Min(Math.Min(1, (apart - 2) / 10), 2.2 - 2.2 * (mid - middle).Length / reach));
                        if (shade <= 0) continue;
                        if (!Cam.Ortho)
                        {
                            // (only what is before the eye)
                            double near = Cam.Distance * 0.01, da = (a - eye).Dot(ahead) - near, db = (b - eye).Dot(ahead) - near;
                            if (da <= 0 && db <= 0) continue;
                            if (da < 0) a += (b - a) * (da / (da - db));
                            else if (db < 0) b += (a - b) * (db / (db - da));
                        }

                        rb.Line(a, b, shade >= 6 ? colour : Dim(colour, shade / 6.0), width);
                    }
                }
            }
            else
            {
                // side views: a vertical grid through the target
                var right = Math.Abs(Cam.Forward.X) > 0.5 ? Vec3.UnitY : Vec3.UnitX;
                double extent = major * 12;
                double c0 = Math.Round(Cam.Target.Dot(right) / major) * major, z0 = Math.Round(Cam.Target.Z / major) * major;
                var depth = Cam.Target - right * Cam.Target.Dot(right);
                depth = new Vec3(depth.X, depth.Y, 0);
                int n = (int)Math.Round(extent / minor);
                for (int i = -n; i <= n; i++)
                {
                    double u = c0 + i * minor;
                    bool isMajor = Math.Abs(Math.IEEERemainder(u, major)) < minor * 0.01;
                    if (!isMajor && Math.Abs(i) > n / 3) continue;
                    var col = Math.Abs(u) < minor * 0.01 ? (right.X > 0.5 ? GridAxisY : GridAxisX) : isMajor ? GridMajor : GridMinor;
                    if (Math.Abs(u) < minor * 0.01) col = Color.FromRgb(0x2A, 0x4A, 0x7A);
                    rb.Line(depth + right * u + Vec3.UnitZ * (z0 - extent), depth + right * u + Vec3.UnitZ * (z0 + extent), col, 1);
                    double z = z0 + i * minor;
                    bool zMajor = Math.Abs(Math.IEEERemainder(z, major)) < minor * 0.01;
                    if (!zMajor && Math.Abs(i) > n / 3) continue;
                    var zc = Math.Abs(z) < minor * 0.01 ? (right.X > 0.5 ? GridAxisX : GridAxisY) : zMajor ? GridMajor : GridMinor;
                    rb.Line(depth + right * (c0 - extent) + Vec3.UnitZ * z, depth + right * (c0 + extent) + Vec3.UnitZ * z, zc, Math.Abs(z) < minor * 0.01 ? 1.6 : 1);
                }
            }

            _grid.Content = rb.Build();
        }

        public double GridStep => _gridStep;

        /// <summary>A colour so much of the way from the background's.</summary>
        private static Color Dim(Color c, double share)
        {
            byte Of(byte back, byte full) => (byte)Math.Round(back + (full - back) * share);
            return Color.FromRgb(Of(BackColor.R, c.R), Of(BackColor.G, c.G), Of(BackColor.B, c.B));
        }

        // ================================================================ picking

        private (Entry? Entry, double T, Vec3 Point, int Face) RayPick(Point screen, Func<Entry, bool>? filter = null)
        {
            var (o, d) = Cam.Ray(screen);
            Entry? best = null;
            double bestT = double.PositiveInfinity;
            Vec3 bestP = Vec3.Zero;
            int bestFace = -1;
            foreach (var e in _entries.Values)
            {
                if (filter != null && !filter(e)) continue;
                if (e.Tri.TriangleCount == 0) continue;
                var lo = e.Inverse.Apply(o);
                var ld = e.Inverse.ApplyVector(d);
                if (!e.Bvh_().Raycast(lo, ld, double.PositiveInfinity, out var hit)) continue;
                var wp = e.World.Apply(hit.Point);
                double t = (wp - o).Dot(d);
                if (t < bestT && t > 0)
                {
                    bestT = t;
                    best = e;
                    bestP = wp;
                    bestFace = hit.Triangle >= 0 && hit.Triangle < e.TriFace.Length ? e.TriFace[hit.Triangle] : -1;
                }
            }

            return (best, bestT, bestP, bestFace);
        }

        public string? PickObject(Point screen) => PickReference(screen) ?? RayPick(screen).Entry?.Obj.Id;   // [refgeom] outlines first

        /// <summary>[fillet] The segments the next bevel starts with: 1 a chamfer, more a round (the Yuvarla button sets 8).</summary>
        public int NextBevelSegments { get; set; } = 1;

        /// <summary>[holes] While set, a click on a surface hands its object, world point and outward normal here (the hole wizard).</summary>
        public Action<string, Vec3, Vec3>? SurfacePick { get; set; }

        /// <summary>[delik-onizleme] The circles (diameters, mm) a click would cut, drawn on the surface under the pointer while placing.</summary>
        public double[]? SurfaceRings { get; set; }

        /// <summary>[delik-onizleme] Where a click would drill: the surface point under the pointer and its outward normal.</summary>
        internal (Vec3 Point, Vec3 Normal)? SurfaceSpot { get; private set; }

        private void FollowSurface(Point p)
        {
            (Vec3, Vec3)? at = SurfacePick != null && SurfaceRings != null && PickFace(p) is { } hit ? (hit.Point, hit.Normal) : null;
            if (Equals(at, SurfaceSpot)) return;
            SurfaceSpot = at;
            _overlay.InvalidateVisual();
        }

        /// <summary>[holes] The object surface under the cursor: its object, the world point and the face's outward normal.</summary>
        public (string ObjectId, Vec3 Point, Vec3 Normal)? PickFace(Point screen)
        {
            var (e, _, point, face) = RayPick(screen, x => !x.IsEdit);
            if (e == null || face < 0 || face >= e.Mesh.Faces.Count) return null;
            var n = e.World.ApplyVector(e.Mesh.FaceNormal(face)).Normalized();
            return (e.Obj.Id, point, n);
        }

        /// <summary>Point on a surface under the cursor (or on the floor), snapped to nearby vertices.</summary>
        public Vec3? PickSurfacePoint(Point screen, bool snapVertices = true)
        {
            var (e, _, p, _) = RayPick(screen);
            if (e != null)
            {
                if (!snapVertices) return p;
                e.EnsureWorld();
                double best = 12;
                Vec3? snap = null;
                foreach (var v in e.WV!)
                {
                    var (s, _, ok) = Cam.Project(v);
                    if (!ok) continue;
                    double dist = (s - screen).Length;
                    if (dist < best)
                    {
                        best = dist;
                        snap = v;
                    }
                }

                return snap ?? p;
            }

            return Cam.OnPlane(screen, Vec3.Zero, Vec3.UnitZ);
        }

        /// <summary>True when nothing of the mesh hides the world point from the eye.</summary>
        private bool Visible(Entry e, Vec3 world)
        {
            if (_ed.Shading != ShadingMode.Solid) return true;
            Vec3 o, d;
            double dist;
            if (Cam.Ortho)
            {
                d = Cam.Forward;
                o = world - d * (Cam.Distance * 10);
                dist = Cam.Distance * 10;
            }
            else
            {
                o = Cam.Position;
                var v = world - o;
                dist = v.Length;
                d = v / dist;
            }

            var lo = e.Inverse.Apply(o);
            var ld = e.Inverse.ApplyVector(d);
            if (!e.Bvh_().Raycast(lo, ld, double.PositiveInfinity, out var hit)) return true;
            double t = (e.World.Apply(hit.Point) - o).Dot(d);
            return t >= dist - Math.Max(1e-4, dist * 2e-4);
        }

        private Entry? EditEntry => _ed.Active != null && _entries.TryGetValue(_ed.Active.Id, out var e) && e.IsEdit ? e : null;

        internal void EditClick(Point p, bool extend)
        {
            var e = EditEntry;
            if (e == null) return;
            e.EnsureWorld();
            if (_ed.Element == ElementMode.Face)
            {
                var (hit, _, _, face) = RayPick(p, x => x == e);
                if (hit == null || face < 0)
                {
                    if (!extend) _ed.DeselectAll();
                    return;
                }

                // [ice-al-acik] a flat face with a hole is one face, whatever pieces it is kept in; clicked again, the piece under the pointer
                var whole = FlatFace(e, face);
                bool all = whole.All(_ed.SelFaces.Contains);
                if (extend) _ed.SelectElements(Array.Empty<int>(), whole, !all, all);
                else _ed.SelectElements(Array.Empty<int>(), all && whole.Count > 1 && _ed.SelFaces.Count == whole.Count ? new List<int> { face } : whole, false);
                return;
            }

            if (_ed.Element == ElementMode.Vertex)
            {
                int best = -1;
                double bestD = 14;
                for (int v = 0; v < e.WV!.Length; v++)
                {
                    var (s, _, ok) = Cam.Project(e.WV[v]);
                    if (!ok) continue;
                    double dd = (s - p).Length;
                    if (dd < bestD && Visible(e, e.WV[v]))
                    {
                        bestD = dd;
                        best = v;
                    }
                }

                if (best < 0)
                {
                    if (!extend) _ed.DeselectAll();
                    return;
                }

                if (extend) _ed.ToggleElement(new[] { best });
                else _ed.SelectElements(new[] { best }, Array.Empty<int>(), false);
                return;
            }

            // edges
            (int A, int B) bestE = (-1, -1);
            double bestDist = 10;
            foreach (var (a, b, _, _) in e.Edges!)
            {
                var (sa, _, oka) = Cam.Project(e.WV![a]);
                var (sb, _, okb) = Cam.Project(e.WV[b]);
                if (!oka || !okb) continue;
                double t;
                double dd = SegmentDistance(p, sa, sb, out t);
                if (dd < bestDist && Visible(e, e.WV[a] + (e.WV[b] - e.WV[a]) * t))
                {
                    bestDist = dd;
                    bestE = (a, b);
                }
            }

            if (bestE.A < 0)
            {
                if (!extend) _ed.DeselectAll();
                return;
            }

            if (extend) _ed.ToggleElement(new[] { bestE.A, bestE.B });
            else _ed.SelectElements(new[] { bestE.A, bestE.B }, Array.Empty<int>(), false);
        }

        internal static double SegmentDistance(Point p, Point a, Point b, out double t)
        {
            var ab = b - a;
            double len2 = ab.X * ab.X + ab.Y * ab.Y;
            t = len2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((p - a).X * ab.X + (p - a).Y * ab.Y) / len2));
            var c = a + ab * t;
            return (p - c).Length;
        }

        private void BoxSelect(Rect r, bool extend, bool subtract)
        {
            if (_ed.Mode == EditorMode.Edit)
            {
                var e = EditEntry;
                if (e == null) return;
                e.EnsureWorld();
                if (_ed.Element == ElementMode.Face)
                {
                    var faces = new List<int>();
                    for (int f = 0; f < e.WC!.Length; f++)
                    {
                        var (s, _, ok) = Cam.Project(e.WC[f]);
                        if (ok && r.Contains(s) && Visible(e, e.WC[f] + e.WN![f] * 1e-3)) faces.Add(f);
                    }

                    _ed.SelectElements(Array.Empty<int>(), faces, extend, subtract);
                }
                else
                {
                    var verts = new List<int>();
                    for (int v = 0; v < e.WV!.Length; v++)
                    {
                        var (s, _, ok) = Cam.Project(e.WV[v]);
                        if (ok && r.Contains(s) && Visible(e, e.WV[v])) verts.Add(v);
                    }

                    _ed.SelectElements(verts, Array.Empty<int>(), extend, subtract);
                }

                return;
            }

            var ids = new List<string>();
            foreach (var e in _entries.Values)
            {
                e.EnsureWorld();
                bool inside = e.WV!.Any(v =>
                {
                    var (s, _, ok) = Cam.Project(v);
                    return ok && r.Contains(s);
                });
                if (!inside)
                {
                    // box entirely inside the object's projection
                    var hit = RayPick(new Point(r.X + r.Width / 2, r.Y + r.Height / 2), x => x == e);
                    inside = hit.Entry != null;
                }

                if (inside) ids.Add(e.Obj.Id);
            }

            _ed.SelectMany(ids, extend, subtract);
        }

        // ================================================================ export of state for the overlay

        internal Vec3? Pivot()
        {
            if (_ed.Mode == EditorMode.Edit)
            {
                var e = EditEntry;
                var vs = _ed.SelectedVertexSet();
                if (e == null || vs.Count == 0) return null;
                var c = Vec3.Zero;
                foreach (int v in vs) c += e.World.Apply(e.Mesh.Vertices[v]);
                return c / vs.Count;
            }

            var roots = _ed.SelectedRoots();
            if (roots.Count == 0) return null;
            var sum = Vec3.Zero;
            foreach (var o in roots) sum += _ed.Doc.WorldMatrix(o).Translation;
            return sum / roots.Count;
        }

        internal Rect? BoxRect => _boxStart is { } s && _boxNow is { } n ? new Rect(s, n) : (Rect?)null;

        internal string? ModalHeader => _modal?.Header ?? InHandHeader;
        // [gizmo] as in Montaj and Dünya (and Unity): the handle stays while it is dragged
        internal bool GizmoVisible => !InHand && SurfacePick == null && (_modal == null || _modal.FromGizmo) && (_ed.Tool == ModelTool.Move || _ed.Tool == ModelTool.Rotate || _ed.Tool == ModelTool.Scale) && Pivot() != null;

        /// <summary>[gizmo] While a ring is dragged: its axis, the turn so far (°), where the drag began and the fixed pivot.</summary>
        internal (int Axis, double Degrees, Point Start, Vec3 Pivot)? RingDrag =>
            _modal is { Kind: ModalKind.Rotate, FromGizmo: true } m ? (m.Axis, m.Shown, m.Start, m.Pivot) : null;
        internal int HotAxis { get; private set; } = -1;
        internal (Vec3 A, Vec3 B)? MeasureSegment => _measureA is { } a ? (a, _measureB ?? a) : ((Vec3, Vec3)?)null;
        internal bool Navigating => _nav != Nav.None;
    }
}
