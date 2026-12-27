using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>[bag-secim] A face, a wall, an edge or a point of a part (its frame), as the pointer took hold of it, and where in the world.</summary>
    internal sealed record PickedSpot(string Id, SurfaceSpot Spot, Point3D Hit);

    /// <summary>[bag-secim] What the mate panel has picked, for the view: the part, what of it, its number and whether it does not hold.</summary>
    internal sealed record SpotMark(string Id, SurfaceSpot? Spot, MateFeature Feature, string Label, bool Wrong);

    /// <summary>[bag-secim] The picked faces, edges and points over the view: its outline, an axis dash-dotted, its number (a face is filled in the scene itself, behind what stands before it).</summary>
    internal sealed class SpotMarks : FrameworkElement
    {
        internal sealed class Shape
        {
            public Geometry? Line, Axis;
            public Point? Dot, Badge;
            public string Label = string.Empty;
            public bool Wrong;
        }

        public List<Shape> Shapes { get; } = new List<Shape>();

        public SpotMarks() => IsHitTestVisible = false;

        private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

        protected override void OnRender(DrawingContext dc)
        {
            var back = Res("B.Overlay", Brushes.Black);
            foreach (var s in Shapes)
            {
                var ink = s.Wrong ? Res("B.Danger", Brushes.Red) : Res("B.Accent", Brushes.DodgerBlue);
                if (s.Line != null)
                {
                    dc.DrawGeometry(null, new Pen(back, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, s.Line);
                    dc.DrawGeometry(null, new Pen(ink, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, s.Line);
                }

                if (s.Axis != null) dc.DrawGeometry(null, new Pen(ink, 1.5) { DashStyle = new DashStyle(new double[] { 7, 3, 1.5, 3 }, 0) }, s.Axis);
                if (s.Dot is { } d) dc.DrawEllipse(ink, new Pen(back, 1.5), d, 5, 5);
                if (s.Badge is not { } at || s.Label.Length == 0) continue;
                var text = new FormattedText(s.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    11, Res("B.OnPrimary", Brushes.White), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawEllipse(s.Wrong ? ink : Res("B.Primary", ink), new Pen(back, 1.5), at, 9, 9);
                dc.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
            }
        }
    }

    /// <summary>
    /// [bag-secim] Taking hold of a part's faces, edges, axes and points with the mate tool: what is under the pointer lights before
    /// it is picked, Tab goes on to the next thing there (the edge's face, the part behind), and the parts can be shown where a
    /// mate would put them while the document stays as it is.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly SpotMarks _spotMarks = new SpotMarks();
        private readonly ConditionalWeakTable<ObjectModel, Task<SurfaceMap?>> _surfaces = new ConditionalWeakTable<ObjectModel, Task<SurfaceMap?>>();

        /// <summary>How near an edge or a corner is to the pointer to be meant (px).</summary>
        private const double SpotReach = 7;

        private Point? _spotAt, _spotClick;
        private Point _spotFrom;   // where the pointer was when Tab was pressed
        private List<PickedSpot> _spots = new List<PickedSpot>();
        private int _spotTurn;
        private (Point? At, Point3D Eye, Vector3D Look, double Wide, double High, int Version) _spotStamp;
        private (Point3D Eye, Vector3D Look, double Wide, double High) _spotDrawn;
        private bool _spotsDirty;
        private int _spotVersion;
        private IReadOnlyList<SpotMark> _spotMarked = Array.Empty<SpotMark>();

        private SpotFilter _spotWanted = SpotFilter.Any;

        /// <summary>The mate tool and the ruler take hold of faces, edges and points.</summary>
        private bool TakesSpots => Tool is WorldTool.Mate or WorldTool.Measure;

        /// <summary>What a pick may take.</summary>
        internal SpotFilter SpotWanted
        {
            get => _spotWanted;
            set
            {
                _spotWanted = value;
                _spotTurn = 0;
                _spotVersion++;
            }
        }

        private string? _spotOnly;

        /// <summary>The one part to pick from (the second half of a reference); null: any.</summary>
        internal string? SpotOnly
        {
            get => _spotOnly;
            set
            {
                if (_spotOnly == value) return;
                _spotOnly = value;
                _spotTurn = 0;
                _spotVersion++;
            }
        }

        /// <summary>What a click would take now.</summary>
        internal PickedSpot? Hovered => _spots.Count > 0 ? _spots[_spotTurn % _spots.Count] : null;

        /// <summary>A click with the mate tool on a part.</summary>
        internal event Action<PickedSpot>? SpotPicked;

        /// <summary>The pointer came onto another face, edge or point, or off the parts.</summary>
        internal event Action? SpotHovered;

        private void InitSpots()
        {
            _view.Children.Add(_spotFills);
            Children.Add(_spotMarks);
            MouseLeave += (_, _) => SpotMove(null);
        }

        /// <summary>The pointer with the mate tool in hand; null when it left the view or is over a panel in it.</summary>
        internal void SpotMove(Point? p)
        {
            if (p is { } now && _spotTurn > 0 && (now - _spotFrom).Length > 3) _spotTurn = 0;
            _spotAt = p;
        }

        /// <summary>The next thing under the pointer: the face behind an edge, a hole's rim, the part behind. False when there is one or none.</summary>
        internal bool NextSpot(int by = 1)
        {
            if (!TakesSpots || _spots.Count < 2) return false;
            _spotTurn = ((_spotTurn + by) % _spots.Count + _spots.Count) % _spots.Count;
            _spotFrom = _spotAt ?? default;
            _spotsDirty = true;
            SpotHovered?.Invoke();
            return true;
        }

        /// <summary>A click with the mate tool: true when a part is there (its pick may come a moment later, once its surface is read).</summary>
        internal bool SpotClick(Point p)
        {
            SpotMove(p);
            var ready = FindSpots(p, out bool any);
            if (!ready)
            {
                _spotClick = p;
                return true;
            }

            if (Hovered is not { } spot) return any;
            SpotPicked?.Invoke(spot);
            return true;
        }

        /// <summary>What a click at a place would take, its surface read first.</summary>
        internal PickedSpot? SpotAt(Point p)
        {
            foreach (var it in _items.Values) SurfaceMapOf(it).Wait();
            _spotTurn = 0;
            FindSpots(p, out _);
            return Hovered;
        }

        /// <summary>The picks shown in the view, each with its number.</summary>
        internal void MarkSpots(IReadOnlyList<SpotMark> marks)
        {
            _spotMarked = marks;
            _spotsDirty = true;
        }

        internal IReadOnlyList<SpotMark> MarkedSpots => _spotMarked;

        // ------------------------------------------------------------------ what is under the pointer

        /// <summary>A part's surface as it is drawn, read beside the window the first time it is asked for.</summary>
        internal Task<SurfaceMap?> SurfaceMapOf(string id) => _items.TryGetValue(id, out var it) ? SurfaceMapOf(it) : Task.FromResult<SurfaceMap?>(null);

        private Task<SurfaceMap?> SurfaceMapOf(Item it) => _surfaces.GetValue(it.Model, m =>
        {
            var mesh = DrawnMesh(m);
            if (mesh.TriangleCount == 0) return Task.FromResult<SurfaceMap?>(null);
            // a small part is there at once; a large one lights when it has been read
            return mesh.TriangleCount < 3000 ? Task.FromResult<SurfaceMap?>(SurfaceMap.Of(mesh)) : Task.Run(() => (SurfaceMap?)SurfaceMap.Of(mesh));
        });

        // the triangles a model is drawn with, its horn or shaft with them (the light round a lamp is no surface)
        private static MeshModel DrawnMesh(ObjectModel m)
        {
            var mesh = new MeshModel();
            void Walk(Model3D model, Matrix3D parent)
            {
                if (ReferenceEquals(model, m.Instance?.HaloModel)) return;
                var x = model.Transform?.Value ?? Matrix3D.Identity;
                x.Append(parent);
                if (model is Model3DGroup g)
                {
                    foreach (var c in g.Children) Walk(c, x);
                    return;
                }

                if (model is not GeometryModel3D { Geometry: MeshGeometry3D drawn } || drawn.Positions.Count == 0) return;
                int first = mesh.Vertices.Count;
                var points = new Point3D[drawn.Positions.Count];
                drawn.Positions.CopyTo(points, 0);
                x.Transform(points);
                foreach (var p in points) mesh.Vertices.Add(new Vec3(p.X, p.Y, p.Z));
                if (drawn.TriangleIndices.Count > 0)
                {
                    var corners = new int[drawn.TriangleIndices.Count];
                    drawn.TriangleIndices.CopyTo(corners, 0);
                    for (int i = 0; i + 2 < corners.Length; i += 3)
                        for (int k = 0; k < 3; k++) mesh.Indices.Add(first + corners[i + k]);
                }
                else
                    for (int i = 0; i + 2 < points.Length; i += 3)
                        for (int k = 0; k < 3; k++) mesh.Indices.Add(first + i + k);
            }

            Walk(m.Body, Matrix3D.Identity);
            return mesh;
        }

        private static Matrix3D Shown(Item it) => ((MatrixTransform3D)it.Visual.Transform).Matrix;

        /// <summary>
        /// What the pointer may mean at a place, the likeliest first: what is right under it, then the other things of the same face,
        /// then the faces behind it. False while a part there is still being read.
        /// </summary>
        private bool FindSpots(Point p, out bool any)
        {
            any = false;
            var (eye, way) = Ray(p);
            double pixel = 2 * Math.Tan(_camera.FieldOfView * Math.PI / 360) / Math.Max(1, ActualWidth);
            var look = _camera.LookDirection;
            look.Normalize();
            double ahead = Math.Max(1e-6, Vector3D.DotProduct(way, look));
            var met = new List<(double Far, Item It, SurfaceMap Map, int Triangle, Vec3 From, Vec3 Way)>();
            bool ready = true;
            foreach (var it in _items.Values)
            {
                if (_spotOnly != null && it.Object.Id != _spotOnly) continue;
                if (it.Object.Kind == WorldObjectKind.Empty || EditorHidden(it.Object)) continue;
                var back = Shown(it);
                if (!back.HasInverse) continue;
                back.Invert();
                Point3D f = back.Transform(eye);
                Vector3D w = back.Transform(way);
                if (!Crosses(it.Model.Bounds, f, w)) continue;
                var reading = SurfaceMapOf(it);
                if (!reading.IsCompleted)
                {
                    ready = false;
                    continue;
                }

                if (reading.IsFaulted || reading.Result is not { } map) continue;
                Vec3 from = new Vec3(f.X, f.Y, f.Z), dir = new Vec3(w.X, w.Y, w.Z).Normalized();
                foreach (var (far, triangle) in map.Hits(from, dir)) met.Add((far, it, map, triangle, from, dir));
            }

            if (!ready) return false;
            met.Sort((x, y) => x.Far.CompareTo(y.Far));
            any = met.Count > 0;
            var found = new List<PickedSpot>();
            for (int i = 0; i < met.Count && i < 24 && found.Count < 12; i++)
            {
                var h = met[i];
                double reach = SpotReach * pixel * h.Far * ahead;
                var hit = Shown(h.It).Transform(new Point3D(h.From.X + h.Way.X * h.Far, h.From.Y + h.Way.Y * h.Far, h.From.Z + h.Way.Z * h.Far));
                // a gear's side, a wheel's tread: its shaft before the tooth or the lug
                if (_spotWanted is SpotFilter.Any or SpotFilter.Axis && OwnAxis(h.It, h.Map) is { } own
                    && h.Map.Pick(SpotFilter.Any, h.From, h.Way, h.Triangle, reach) is { } on && (on.Kind == SurfaceSpotKind.Face || _spotWanted == SpotFilter.Axis && on.Feature != MateFeatureKind.Axis)
                    && h.Map.Pick(SpotFilter.Face, h.From, h.Way, h.Triangle, reach) is { Kind: SurfaceSpotKind.Face } side && Math.Abs(side.Direction.Dot(own.Direction)) < 0.5) Add(own);
                Take(_spotWanted);
                if (i > 0 || _spotWanted != SpotFilter.Any) continue;
                foreach (var other in new[] { SpotFilter.Face, SpotFilter.Edge, SpotFilter.Axis, SpotFilter.Point }) Take(other);

                void Take(SpotFilter filter)
                {
                    if (h.Map.Pick(filter, h.From, h.Way, h.Triangle, reach) is { } spot) Add(spot);
                }

                void Add(SurfaceSpot spot)
                {
                    if (!found.Any(x => x.Id == h.It.Object.Id && Same(x.Spot, spot))) found.Add(new PickedSpot(h.It.Object.Id, spot, hit));
                }
            }

            bool same = found.Count == _spots.Count && found.Zip(_spots, (x, y) => x.Id == y.Id && Same(x.Spot, y.Spot)).All(x => x);
            _spots = found;
            if (same) return true;
            if (_spotTurn >= Math.Max(1, found.Count)) _spotTurn = 0;
            _spotsDirty = true;
            SpotHovered?.Invoke();
            return true;
        }

        private readonly ConditionalWeakTable<SurfaceMap, SurfaceSpot?[]> _ownAxes = new ConditionalWeakTable<SurfaceMap, SurfaceSpot?[]>();

        private SurfaceSpot? OwnAxis(Item it, SurfaceMap map) =>
            _ownAxes.GetValue(map, m => new[] { WorldMates.AxisOf(it.Object) is { } axis ? m.Along(axis.Origin, axis.Direction) : null })[0];

        private static bool Same(SurfaceSpot a, SurfaceSpot b) =>
            ReferenceEquals(a, b) || a.Kind == b.Kind && (a.At - b.At).Length < 1e-9 && (a.Direction - b.Direction).Length < 1e-9 && Math.Abs(a.Radius - b.Radius) < 1e-9;

        // whether a ray goes through a box (a little larger than it is: a flat part has no thickness to meet)
        private static bool Crosses(Rect3D b, Point3D from, Vector3D way)
        {
            if (b.IsEmpty) return false;
            double pad = 1e-6 + 0.01 * (b.SizeX + b.SizeY + b.SizeZ), near = 0, far = double.MaxValue;
            return Slab(b.X, b.SizeX, from.X, way.X) && Slab(b.Y, b.SizeY, from.Y, way.Y) && Slab(b.Z, b.SizeZ, from.Z, way.Z);

            bool Slab(double low, double size, double at, double along)
            {
                double a = low - pad - at, c = low + size + pad - at;
                if (Math.Abs(along) < 1e-12) return a <= 0 && c >= 0;
                (a, c) = (a / along, c / along);
                near = Math.Max(near, Math.Min(a, c));
                far = Math.Min(far, Math.Max(a, c));
                return near <= far;
            }
        }

        // ------------------------------------------------------------------ each frame

        /// <summary>Each frame with the mate tool: what is under the pointer, the picks where they are on screen now.</summary>
        private void PlaceSpots()
        {
            if (!TakesSpots)
            {
                if (_spots.Count > 0 || _spotMarks.Shapes.Count > 0 || _spotFills.Content != null)
                {
                    _spots = new List<PickedSpot>();
                    _spotFills.Content = null;
                    _spotMarks.Shapes.Clear();
                    _spotMarks.InvalidateVisual();
                }

                _spotAt = _spotClick = null;
                return;
            }

            var stamp = (_spotAt, _camera.Position, _camera.LookDirection, ActualWidth, ActualHeight, _spotVersion);
            if (stamp != _spotStamp && !TurnsCamera)
            {
                if (_spotAt is { } at)
                {
                    if (FindSpots(at, out _)) _spotStamp = stamp;
                }
                else
                {
                    _spotStamp = stamp;
                    if (_spots.Count > 0)
                    {
                        _spots = new List<PickedSpot>();
                        _spotsDirty = true;
                        SpotHovered?.Invoke();
                    }
                }
            }

            if (_spotClick is { } waiting && FindSpots(waiting, out _))
            {
                _spotClick = null;
                if (Hovered is { } spot) SpotPicked?.Invoke(spot);
            }

            var drawn = (_camera.Position, _camera.LookDirection, ActualWidth, ActualHeight);
            if (drawn == _spotDrawn && !_spotsDirty) return;
            if (_spotsDirty) FillSpots();
            (_spotDrawn, _spotsDirty) = (drawn, false);
            _spotMarks.Shapes.Clear();
            if (Hovered is { } over && !TurnsCamera && !_spotMarked.Any(m => m.Id == over.Id && m.Spot != null && Same(m.Spot, over.Spot)))
                if (ShapeOf(over.Id, over.Spot, null) is { } lit) _spotMarks.Shapes.Add(lit);

            foreach (var m in _spotMarked)
                if (ShapeOf(m.Id, m.Spot, m.Feature) is { } shape)
                {
                    (shape.Label, shape.Wrong) = (m.Label, m.Wrong);
                    _spotMarks.Shapes.Add(shape);
                }

            _spotMarks.InvalidateVisual();
        }

        /// <summary>A spot, or a reference that is no place of the surface, as it is on screen.</summary>
        private SpotMarks.Shape? ShapeOf(string id, SurfaceSpot? spot, MateFeature? feature)
        {
            if (!_items.TryGetValue(id, out var it)) return null;
            var place = Shown(it);
            var shape = new SpotMarks.Shape();
            double size = it.Model.Bounds.IsEmpty ? 0.02 : new Vector3D(it.Model.Bounds.SizeX, it.Model.Bounds.SizeY, it.Model.Bounds.SizeZ).Length;
            Point? On(Vec3 v) => Project(place.Transform(new Point3D(v.X, v.Y, v.Z))) is var (s, _, visible) && visible ? s : null;
            void AxisLine(Vec3 at, Vec3 along, double half)
            {
                if (On(at - along * half) is { } a && On(at + along * half) is { } b) shape.Axis = Pieces(new[] { a, b });
            }

            var middle = spot?.At ?? feature!.Origin;
            shape.Badge = On(middle);
            if (spot == null)
            {
                var f = feature!;
                var d = f.Direction.Normalized();
                switch (f.Kind)
                {
                    case MateFeatureKind.Plane:
                    {
                        // a reference plane as a sheet through the part
                        var corners = Sheet(f, size).Select(On).ToArray();
                        if (corners.All(c => c != null)) shape.Line = Pieces(Enumerable.Range(0, 4).SelectMany(i => new[] { corners[i]!.Value, corners[(i + 1) % 4]!.Value }).ToArray());
                        break;
                    }

                    case MateFeatureKind.Axis:
                        AxisLine(middle, d, size * 0.65);
                        break;
                    default:
                        shape.Dot = shape.Badge;
                        break;
                }
            }
            else
            {
                switch (spot.Kind)
                {
                    case SurfaceSpotKind.Wall:
                        AxisLine(spot.At, spot.Direction, spot.Length / 2 + size * 0.12);
                        break;
                    case SurfaceSpotKind.Rim:
                        AxisLine(spot.At, spot.Direction, Math.Max(spot.Radius, size * 0.08));
                        break;
                    case SurfaceSpotKind.Corner:
                    case SurfaceSpotKind.Middle:
                    case SurfaceSpotKind.Centre:
                        shape.Dot = shape.Badge;
                        break;
                }

                if (SurfaceMapOf(it) is { IsCompletedSuccessfully: true, Result: { } map })
                {
                    var ends = new List<Point>();
                    var outline = map.Outline(spot);
                    for (int i = 0; i + 1 < outline.Length; i += 2)
                        if (On(outline[i]) is { } a && On(outline[i + 1]) is { } b)
                        {
                            ends.Add(a);
                            ends.Add(b);
                        }

                    if (ends.Count > 0) shape.Line = Pieces(ends);
                }
            }

            // the number beside a point or an axis, not on it
            if (shape.Badge is { } badge && feature?.Kind != MateFeatureKind.Plane) shape.Badge = new Point(badge.X + 14, badge.Y - 14);
            return shape;
        }

        private readonly ModelVisual3D _spotFills = new ModelVisual3D();

        /// <summary>
        /// The picked faces, round walls and reference planes coloured where they are in the scene, a hair over the surface: a part in
        /// front hides them as it hides the face. Made again when what is marked or where it stands changes, not with the camera.
        /// </summary>
        private void FillSpots()
        {
            var all = new Model3DGroup();
            Render.Annotation.SetIsAnnotation(all, true);
            void Add(string id, SurfaceSpot? spot, MateFeature? feature, bool wrong, byte alpha)
            {
                if (!_items.TryGetValue(id, out var it)) return;
                double size = it.Model.Bounds.IsEmpty ? 0.02 : new Vector3D(it.Model.Bounds.SizeX, it.Model.Bounds.SizeY, it.Model.Bounds.SizeZ).Length;
                var mesh = new MeshGeometry3D();
                if (spot != null)
                {
                    if (spot.Kind is not (SurfaceSpotKind.Face or SurfaceSpotKind.Wall) || SurfaceMapOf(it) is not { IsCompletedSuccessfully: true, Result: { } map }) return;
                    var corners = map.Fill(spot);
                    double over = Math.Max(2e-5, size * 1e-3);
                    var points = new Point3DCollection(corners.Length);
                    for (int i = 0; i + 2 < corners.Length; i += 3)
                    {
                        var n = (corners[i + 1] - corners[i]).Cross(corners[i + 2] - corners[i]).Normalized() * over;
                        for (int k = 0; k < 3; k++) points.Add(new Point3D(corners[i + k].X + n.X, corners[i + k].Y + n.Y, corners[i + k].Z + n.Z));
                    }

                    mesh.Positions = points;
                }
                else if (feature is { Kind: MateFeatureKind.Plane })
                    foreach (var c in Sheet(feature, size) is var q ? new[] { q[0], q[1], q[2], q[0], q[2], q[3] } : Array.Empty<Vec3>()) mesh.Positions.Add(new Point3D(c.X, c.Y, c.Z));
                if (mesh.Positions.Count == 0) return;
                mesh.Freeze();
                var ink = ((TryFindResource(wrong ? "B.Danger" : "B.Accent") as SolidColorBrush) ?? Brushes.DodgerBlue).Color;
                var paint = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(alpha, ink.R, ink.G, ink.B)));
                paint.Freeze();
                all.Children.Add(new GeometryModel3D(mesh, paint) { BackMaterial = spot == null ? paint : null, Transform = new MatrixTransform3D(Shown(it)) });
            }

            if (Hovered is { } over && !_spotMarked.Any(m => m.Id == over.Id && m.Spot != null && Same(m.Spot, over.Spot))) Add(over.Id, over.Spot, null, false, 110);
            foreach (var m in _spotMarked) Add(m.Id, m.Spot, m.Feature, m.Wrong, 160);
            _spotFills.Content = all.Children.Count > 0 ? all : null;
            // see-through: last among the scene's things, where an older renderer draws in their order
            if (all.Children.Count == 0 || ReferenceEquals(_view.Children[^1], _spotFills)) return;
            _view.Children.Remove(_spotFills);
            _view.Children.Add(_spotFills);
        }

        /// <summary>A reference plane as a sheet through its part (corners in their order).</summary>
        private static Vec3[] Sheet(MateFeature f, double size)
        {
            var d = f.Direction.Normalized();
            var u = (Math.Abs(d.X) < 0.6 ? Vec3.UnitX : Vec3.UnitY).Cross(d).Normalized();
            var v = d.Cross(u);
            double h = size * 0.4;
            return new[] { f.Origin + (u + v) * h, f.Origin + (v - u) * h, f.Origin - (u + v) * h, f.Origin + (u - v) * h };
        }

        private static Geometry Pieces(IReadOnlyList<Point> ends)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
                for (int i = 0; i + 1 < ends.Count; i += 2)
                {
                    ctx.BeginFigure(ends[i], false, false);
                    ctx.LineTo(ends[i + 1], true, true);
                }

            g.Freeze();
            return g;
        }

        // ------------------------------------------------------------------ the parts where a mate would put them

        private const double PoseEase = 0.18;   // s

        private sealed class ShownPose
        {
            public (Vec3 P, Quat Q) From, Now, To;
            public bool Leaves;
        }

        private readonly Dictionary<string, ShownPose> _poses = new Dictionary<string, ShownPose>(StringComparer.OrdinalIgnoreCase);
        private long _posesAt;

        /// <summary>Whether parts are shown elsewhere than the document has them.</summary>
        internal bool PosesShown => _poses.Values.Any(p => !p.Leaves);

        /// <summary>
        /// Shows parts at other places than the document has them, moving there; null or a part left out goes back to its own. Only
        /// the view changes.
        /// </summary>
        internal void ShowPoses(IReadOnlyDictionary<string, (Vec3 Position, Quat Orientation)>? poses, bool ease = true)
        {
            foreach (var it in _items.Values)
            {
                string id = it.Object.Id;
                bool wanted = poses != null && poses.TryGetValue(id, out _);
                if (!wanted && !_poses.ContainsKey(id)) continue;
                var own = (it.Object.Pose.Position, it.Object.Pose.Orientation);
                var to = wanted ? poses![id] : own;
                if (!_poses.TryGetValue(id, out var shown)) _poses[id] = shown = new ShownPose { Now = own };
                if (!shown.Leaves == wanted && (shown.To.P - to.Position).Length < 1e-9 && Math.Abs((shown.To.Q.Conjugate * to.Orientation).Normalized().W) > 1 - 1e-12) continue;
                (shown.From, shown.To, shown.Leaves) = (shown.Now, to, !wanted);
            }

            _posesAt = ease ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            EasePoses();
        }

        /// <summary>The document has the parts there now: the view shows it again as it is, at once.</summary>
        internal void DropPoses()
        {
            if (_poses.Count == 0) return;
            _poses.Clear();
            ApplyKinematics();
            _spotVersion++;
        }

        private void EasePoses()
        {
            if (_poses.Count == 0) return;
            double t = _posesAt == 0 ? 1 : Math.Min(1, System.Diagnostics.Stopwatch.GetElapsedTime(_posesAt).TotalSeconds / PoseEase);
            double k = 1 - Math.Pow(1 - t, 3);
            foreach (var (id, p) in _poses.ToList())
            {
                p.Now = t >= 1 ? p.To : (p.From.P + (p.To.P - p.From.P) * k, RobotTwin.CoreSim.Robotics.Transform3.Slerp(p.From.Q, p.To.Q, k));
                if (t >= 1 && p.Leaves) _poses.Remove(id);
                if (!_items.TryGetValue(id, out var it)) continue;
                ((MatrixTransform3D)it.Visual.Transform).Matrix = ExplodedMatrix(id, ShownAt(it));
            }

            _spotsDirty = true;
            if (t < 1) _posesMoving = true;
            else if (_posesMoving)
            {
                _posesMoving = false;
                _spotVersion++;   // what is under the pointer now
            }
        }

        private bool _posesMoving;

        /// <summary>Where an object is drawn: where the document or the run has it, or where it is shown meanwhile.</summary>
        private Matrix3D ShownAt(Item it) => _poses.TryGetValue(it.Object.Id, out var p) ? MatrixOf(p.Now) : it.Current;
    }
}
