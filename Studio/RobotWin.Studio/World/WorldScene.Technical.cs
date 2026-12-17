using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [technical] The joints and centre of mass of the selection, drawn over the view (always in sight, as SolidWorks
    /// draws its centre-of-mass symbol and mates: never hidden inside the part or behind the handle's arrows): each joint's
    /// anchor as an amber dot with the axis it turns about or slides along and, dashed, how far it may go (a hinge's
    /// angle range as an arc round the axis, a slider's travel along it); the centre of mass as the drawing symbol (a
    /// circle with two dark quarters).
    /// </summary>
    internal sealed class TechMarks : FrameworkElement
    {
        public readonly System.Collections.Generic.List<(Point Anchor, Point? A, Point? B)> Joints = new System.Collections.Generic.List<(Point, Point?, Point?)>();
        public readonly System.Collections.Generic.List<Point[]> Limits = new System.Collections.Generic.List<Point[]>();
        public readonly System.Collections.Generic.List<Point[]> Turns = new System.Collections.Generic.List<Point[]>();
        public Point? Com;

        /// <summary>[kin] An arm's axes and tool point on screen, while its inverse kinematics is in use (dashed: a drawing, not a part).</summary>
        public Point[]? Skeleton;

        private static readonly Brush Amber = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xB8, 0x3B)));
        private static readonly Brush Light = Frozen(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF5)));
        private static readonly Brush Dark = Frozen(new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1B)));
        private static readonly Pen AxisPen = Frozen(new Pen(Amber, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        private static readonly Pen Outline = Frozen(new Pen(Dark, 1.2));
        private static readonly Pen LimitPen = Frozen(new Pen(Amber, 1.5) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0), StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        private static readonly Pen SkeletonPen = Frozen(new Pen(Amber, 1.5) { DashStyle = new DashStyle(new double[] { 5, 3 }, 0) });
        private static readonly Pen RingPen = Frozen(new Pen(Amber, 2));

        private static T Frozen<T>(T f) where T : Freezable
        {
            f.Freeze();
            return f;
        }

        public TechMarks() => IsHitTestVisible = false;

        protected override void OnRender(DrawingContext dc)
        {
            if (Skeleton is { Length: > 1 } sk)
            {
                for (int i = 1; i < sk.Length; i++) dc.DrawLine(SkeletonPen, sk[i - 1], sk[i]);
                for (int i = 0; i < sk.Length - 1; i++) dc.DrawEllipse(Dark, RingPen, sk[i], 4, 4);   // an axis: a ring
                dc.DrawEllipse(Amber, Outline, sk[^1], 3.5, 3.5);   // the tool point
            }

            foreach (var line in Limits)
            {
                if (line.Length < 2) continue;
                var g = new StreamGeometry();
                using (var s = g.Open())
                {
                    s.BeginFigure(line[0], false, false);
                    for (int i = 1; i < line.Length; i++) s.LineTo(line[i], true, true);
                }

                g.Freeze();
                dc.DrawGeometry(null, LimitPen, g);
                // its two ends: where it stops
                dc.DrawEllipse(Amber, null, line[0], 2.5, 2.5);
                dc.DrawEllipse(Amber, null, line[^1], 2.5, 2.5);
            }

            // [technical] which way a shaft's torque turns: an arc round it with its head where it pushes
            foreach (var arc in Turns)
            {
                if (arc.Length < 3) continue;
                var g = new StreamGeometry();
                using (var s = g.Open())
                {
                    s.BeginFigure(arc[0], false, false);
                    for (int i = 1; i < arc.Length; i++) s.LineTo(arc[i], true, true);
                }

                g.Freeze();
                dc.DrawGeometry(null, AxisPen, g);
                var tip = arc[^1];
                var dir = tip - arc[^2];
                if (dir.Length < 1e-6) continue;
                dir.Normalize();
                var side = new Vector(-dir.Y, dir.X);
                var head = new StreamGeometry();
                using (var s = head.Open())
                {
                    s.BeginFigure(tip + dir * 5, true, true);
                    s.LineTo(tip - dir * 3 + side * 4.5, true, true);
                    s.LineTo(tip - dir * 3 - side * 4.5, true, true);
                }

                head.Freeze();
                dc.DrawGeometry(Amber, null, head);
            }

            foreach (var (anchor, a, b) in Joints)
            {
                if (a is { } pa && b is { } pb) dc.DrawLine(AxisPen, pa, pb);
                dc.DrawEllipse(Amber, Outline, anchor, 4.5, 4.5);
            }

            if (Com is { } c)
            {
                const double r = 7;
                dc.DrawEllipse(Light, null, c, r, r);
                dc.DrawGeometry(Dark, null, Quarter(c, r, 180));   // top left
                dc.DrawGeometry(Dark, null, Quarter(c, r, 0));     // bottom right
                dc.DrawEllipse(null, Outline, c, r, r);
            }
        }

        /// <summary>A quarter of a disc from <paramref name="start"/>° (screen: 0 = right, 90 = down) a quarter turn on.</summary>
        private static Geometry Quarter(Point c, double r, double start)
        {
            double a0 = start * Math.PI / 180, a1 = (start + 90) * Math.PI / 180;
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(c, true, true);
                s.LineTo(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false, false);
                s.ArcTo(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
            }

            g.Freeze();
            return g;
        }
    }

    /// <summary>
    /// [technical] What the selected object is tied to, drawn on it (the roadmap's "seçilen nesnenin teknik vurgusu", as
    /// SolidWorks shows a part's mates and centre of mass on selection): its cables lit in the accent colour, its joints as
    /// their anchor with the axis they turn or slide along, its centre of mass where the physics puts it; and a small label
    /// beside it with its mass, cables and joints (and its speed while the world runs). Off from the view's overlay menu.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly Border _techLabel = new Border
        {
            IsHitTestVisible = false, Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 3, 8, 3),
            BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };

        private readonly TextBlock _techText = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold };
        private readonly Grid _techRows = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        private readonly TranslateTransform _techLabelAt = new TranslateTransform();
        private readonly TechMarks _techMarks = new TechMarks();
        private Point3D? _techAt;   // where the label stands (world): the top of the selection

        /// <summary>
        /// [dunya-duzenleme] The tool strips over the view (the overlays, Shell/SceneOverlays.cs) as rectangles in the view's own
        /// coordinates: the selection's label and its mini bar keep out of them. The label stood over the tools rail.
        /// </summary>
        private System.Collections.Generic.List<Rect> OverlayRects()
        {
            var rects = new System.Collections.Generic.List<Rect>();
            foreach (var o in OverlayPanels.Overlays)
            {
                if (o.Visibility != Visibility.Visible || o.ActualWidth <= 0 || !o.IsVisible) continue;
                rects.Add(new Rect(o.TranslatePoint(new Point(0, 0), this), new Size(o.ActualWidth, o.ActualHeight)));
            }

            return rects;
        }

        /// <summary>A box at (x, y) moved beside the tool strips it would stand under: to the right of a strip, else to its left, else below it.</summary>
        private (double X, double Y) BesideOverlays(double x, double y, Size d)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                bool moved = false;
                foreach (var r in OverlayRects())
                {
                    if (!new Rect(x, y, d.Width, d.Height).IntersectsWith(r)) continue;
                    if (r.Right + 6 + d.Width <= ActualWidth - 4) x = r.Right + 6;
                    else if (r.Left - d.Width - 6 >= 4) x = r.Left - d.Width - 6;
                    else y = Math.Min(ActualHeight - d.Height - 4, r.Bottom + 6);
                    moved = true;
                }

                if (!moved) break;
            }

            return (x, y);
        }
        private Point3D? _techCom;
        private readonly System.Collections.Generic.List<(Point3D Anchor, Point3D? A, Point3D? B)> _techJoints = new System.Collections.Generic.List<(Point3D, Point3D?, Point3D?)>();
        private readonly System.Collections.Generic.List<Point3D[]> _techLimits = new System.Collections.Generic.List<Point3D[]>();
        private readonly System.Collections.Generic.List<Point3D[]> _techTurns = new System.Collections.Generic.List<Point3D[]>();

        private bool _showTechnical = true;

        /// <summary>The selected object's technical highlight (cables, joints, centre of mass, its values beside it).</summary>
        public bool ShowTechnical
        {
            get => _showTechnical;
            set
            {
                if (_showTechnical == value) return;
                _showTechnical = value;
                RebuildOverlay();
                RebuildCables();
            }
        }

        /// <summary>[montaj-ortami] A world's assembly picked whole: its name and whole mass (kg) for the label, from the part picked.</summary>
        public Func<string, (string Name, double MassKg)?>? GroupLabel { get; set; }

        /// <summary>The object's estimated mass (g) when the physics has no body for it (the inspector's "Otomatik kütle").</summary>
        public Func<WorldObject, double>? EstimatedMassGrams { get; set; }

        private void InitTechnical()
        {
            var stack = new StackPanel();
            stack.Children.Add(_techText);
            _techRows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _techRows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            stack.Children.Add(_techRows);
            _techLabel.Child = stack;
            _techLabel.SetResourceReference(Border.BackgroundProperty, "B.Overlay");
            _techLabel.SetResourceReference(Border.BorderBrushProperty, "B.BorderStrong");
            _techText.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            _techLabel.RenderTransform = _techLabelAt;
            Children.Add(_techMarks);
            Children.Add(_techLabel);
            Panel.SetZIndex(_techLabel, 1000);   // [viewcube] over the tool strips and the cube: it takes no clicks, it only reads
        }

        // ------------------------------------------------------------------ [selfilter] what a click may pick

        /// <summary>
        /// [selfilter] SolidWorks' selection filter: the kinds a click in the view may pick ("mekanik", "elektronik", "sensör",
        /// "kablo"); what is filtered out is clicked through, to what lies behind it. Empty: everything.
        /// </summary>
        public System.Collections.Generic.HashSet<string> PickOnly { get; } = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);

        /// <summary>The kind of an object for the selection filter.</summary>
        public static string PickKindOf(WorldObject o, RobotTwin.CoreSim.Design.PartLibrary? library)
        {
            if (o.Kind == WorldObjectKind.Board) return "elektronik";
            if (o.Kind == WorldObjectKind.Component)
                return library?.Find(o.PartId ?? string.Empty)?.Category == "Sensör" ? "sensör" : "elektronik";
            return "mekanik";
        }

        /// <summary>Whether a click may pick this object (or a cable, with <paramref name="cable"/>).</summary>
        private bool Pickable(WorldObject? o, bool cable = false) =>
            PickOnly.Count == 0 || (cable ? PickOnly.Contains("kablo") : o != null && PickOnly.Contains(PickKindOf(o, PickLibrary)));

        /// <summary>The part library the filter reads sensors from (the page sets it).</summary>
        public RobotTwin.CoreSim.Design.PartLibrary? PickLibrary { get; set; }

        /// <summary>A cable that ends on the selected object: lit with it.</summary>
        private bool TiedToSelection(WorldCable c) =>
            _showTechnical && Selected != null &&
            (string.Equals(c.A.ObjectId, Selected, StringComparison.OrdinalIgnoreCase) || string.Equals(c.B.ObjectId, Selected, StringComparison.OrdinalIgnoreCase));

        /// <summary>The joints and centre of mass of the selection into the overlay, and the label's text.</summary>
        private void AppendTechnical(Model3DGroup g)
        {
            _techAt = null;
            _techCom = null;
            _techJoints.Clear();
            _techLimits.Clear();
            _techTurns.Clear();
            if (!_showTechnical || World == null || Selected == null || !_items.TryGetValue(Selected, out var it) || it.Model.Bounds.IsEmpty)
            {
                PlaceTechLabel();
                return;
            }

            var bounds = new MatrixTransform3D(ExplodedMatrix(it.Object.Id, it.Current)).TransformBounds(it.Model.Bounds);
            double size = Math.Max(bounds.SizeX, Math.Max(bounds.SizeY, bounds.SizeZ));

            // its joints: the anchor, and the axis a hinge turns about or a slider runs along
            int joints = 0;
            foreach (var j in World.Joints)
            {
                bool a = string.Equals(j.ObjectA, Selected, StringComparison.OrdinalIgnoreCase);
                if (!a && !string.Equals(j.ObjectB, Selected, StringComparison.OrdinalIgnoreCase)) continue;
                joints++;
                var (anchor, axis) = JointNow(j);
                if (j.Kind != WorldJointKind.Fixed && axis.Length > 1e-9)
                {
                    axis.Normalize();
                    double half = Math.Max(0.01, Math.Min(0.25, size * 0.6));
                    _techJoints.Add((anchor, anchor - axis * half, anchor + axis * half));
                    if (LimitOf(j, size) is { } limit) _techLimits.Add(limit);
                }
                else _techJoints.Add((anchor, null, null));
            }

            // [bag-yonu] a gear's, a belt's or a chain's two shafts: which way the driving one turns as positive and which way that
            // turns the other (an arrowed arc round each), so "the other way" is seen on the shafts themselves, crossed ones too
            if (World.Couplings is { Count: > 0 } couplings)
            {
                double arc = Math.Max(0.006, Math.Min(0.04, size * 0.22));
                foreach (var c in couplings)
                {
                    var ja = World.Joints.FirstOrDefault(x => string.Equals(x.Id, c.JointA, StringComparison.OrdinalIgnoreCase));
                    var jb = World.Joints.FirstOrDefault(x => string.Equals(x.Id, c.JointB, StringComparison.OrdinalIgnoreCase));
                    if (ja == null || jb == null || !(OfSelection(ja) || OfSelection(jb))) continue;
                    if (c.Ratio(ja.Kind, jb.Kind) is not double ratio || ratio == 0) continue;
                    TurnOf(ja, 1, arc);
                    TurnOf(jb, Math.Sign(ratio), arc);
                }
            }

            // the centre of mass where the physics has it
            var (com, mass, speed) = BodyOf(it, bounds);
            _techCom = com;

            // [technical] a servo's or motor's output shaft: its axis through the horn / shaft, and while the world runs the
            // way its torque turns (an arrowed arc round it) with the torque in the label
            double? torque = null;
            if (it.Model.Port is { } port)
            {
                var pivot = it.Current.Transform(port.Pivot);
                var shaft = it.Current.Transform(port.Axis);
                if (shaft.Length > 1e-9)
                {
                    shaft.Normalize();
                    double reach = Math.Max(0.008, Math.Min(0.08, size * 0.5));
                    _techJoints.Add((pivot, pivot - shaft * reach * 0.3, pivot + shaft * reach));
                    if (Session is { State: not Simulation.SimState.Stopped } && Session.Physics?.PortJoint(it.Object.Id) is { } rotor)
                    {
                        double t = Math.Abs(rotor.MotorTorque) > 1e-9 ? rotor.MotorTorque : rotor.DriveTorque;
                        if (Math.Abs(t) > 1e-6)
                        {
                            torque = t;
                            _techTurns.Add(TurnArc(pivot + shaft * reach * 0.6, shaft, Math.Max(0.006, Math.Min(0.04, size * 0.22)), Math.Sign(t)));
                        }
                    }
                }
            }


            int cables = World.Cables.Count(TiedToSelection);
            _techText.Text = string.IsNullOrEmpty(it.Object.Name) ? it.Object.Id : it.Object.Name;
            if (Group(it.Object.Id) != null && GroupLabel?.Invoke(it.Object.Id) is { } whole)
            {
                // [montaj-ortami] a world's assembly reads as itself: its name and its whole mass (it read its leading part's)
                _techText.Text = whole.Name;
                mass = whole.MassKg;
            }
            SetTechRows(
                ("Kütle", mass > 0 ? (mass < 1 ? (mass * 1000).ToString("0.#", CultureInfo.CurrentCulture) + " g" : mass.ToString("0.###", CultureInfo.CurrentCulture) + " kg") : null),
                ("Kablo", cables > 0 ? cables.ToString(CultureInfo.CurrentCulture) : null),
                ("Mekanik bağlantı", joints > 0 ? joints.ToString(CultureInfo.CurrentCulture) : null),
                ("Hız", speed is double v && Session is { State: not Simulation.SimState.Stopped } ? v.ToString("0.00", CultureInfo.CurrentCulture) + " m/s" : null),
                ("Tork", torque is double tq ? tq.ToString("0.000", CultureInfo.CurrentCulture) + " N·m" : null));
            _techAt = new Point3D(bounds.X + bounds.SizeX / 2, bounds.Y + bounds.SizeY / 2, bounds.Z + bounds.SizeZ);
            PlaceTechLabel();
        }

        /// <summary>
        /// [technical] The label's values as a small table, a row each (name, value); a row whose value is null (a zero, a
        /// speed while stopped) is left out. The rows' text blocks are kept and refilled: the label changes every frame.
        /// </summary>
        private void SetTechRows(params (string Label, string? Value)[] rows)
        {
            int n = 0;
            foreach (var (label, value) in rows)
            {
                if (value == null) continue;
                if (_techRows.RowDefinitions.Count <= n)
                {
                    _techRows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var name = new TextBlock { FontSize = 10.5, Margin = new Thickness(0, 0, 10, 0) };
                    name.SetResourceReference(TextBlock.ForegroundProperty, "B.TextMuted");
                    var val = new TextBlock { FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
                    val.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                    val.SetResourceReference(TextBlock.FontFamilyProperty, "F.Mono");
                    System.Windows.Controls.Grid.SetRow(name, n);
                    System.Windows.Controls.Grid.SetRow(val, n);
                    System.Windows.Controls.Grid.SetColumn(val, 1);
                    _techRows.Children.Add(name);
                    _techRows.Children.Add(val);
                }

                var nameBlock = (TextBlock)_techRows.Children[2 * n];
                var valueBlock = (TextBlock)_techRows.Children[2 * n + 1];
                nameBlock.Text = Lang.T(label);
                valueBlock.Text = value;
                nameBlock.Visibility = valueBlock.Visibility = Visibility.Visible;
                n++;
            }

            for (int i = 2 * n; i < _techRows.Children.Count; i++) _techRows.Children[i].Visibility = Visibility.Collapsed;
            _techRows.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// [technical] How far a joint may go, as a line in the world: a hinge's range (°) as an arc round its axis, from the
        /// side its other object lies on (its angle as placed is 0); a slider's travel (m) along its axis. Null when free.
        /// </summary>
        private Point3D[]? LimitOf(WorldJoint j, double size)
        {
            if (j.Lower is not { } lo || j.Upper is not { } hi || hi <= lo) return null;
            // worked out where the objects were placed, then carried with the first object (the arc does not turn with the part it limits)
            var anchor = new Point3D(j.AnchorX, j.AnchorY, j.AnchorZ);
            var axis = new Vector3D(j.AxisX, j.AxisY, j.AxisZ);
            if (axis.Length < 1e-9) return null;
            axis.Normalize();
            if (!_items.TryGetValue(j.ObjectA, out var first)) return null;
            if (j.AnchorX == 0 && j.AnchorY == 0 && j.AnchorZ == 0) anchor = new Point3D(first.Placed.OffsetX, first.Placed.OffsetY, first.Placed.OffsetZ);
            var moved = first.Placed;
            if (!moved.HasInverse) return null;
            moved.Invert();
            moved *= first.Current;
            if (j.Kind == WorldJointKind.Slider)
                return new[] { moved.Transform(anchor + axis * lo), moved.Transform(anchor + axis * hi) };
            if (j.Kind != WorldJointKind.Hinge) return null;

            // the arc's zero: towards the selected object's middle, square to the axis (the part it limits, as placed); a
            // part centred on the axis (a bearing, a hub) looks towards the other one; any square direction as a last resort
            Vector3D Towards(string? id)
            {
                if (id == null || !_items.TryGetValue(id, out var o) || o.Model.Bounds.IsEmpty) return new Vector3D();
                var d = Middle(new MatrixTransform3D(o.Placed).TransformBounds(o.Model.Bounds)) - anchor;
                return d - axis * Vector3D.DotProduct(d, axis);
            }

            var zero = Towards(Selected);
            if (zero.Length < 1e-3) zero = Towards(string.Equals(j.ObjectA, Selected, StringComparison.OrdinalIgnoreCase) ? j.ObjectB : j.ObjectA);
            if (zero.Length < 1e-9) zero = Vector3D.CrossProduct(axis, Math.Abs(axis.Z) < 0.9 ? new Vector3D(0, 0, 1) : new Vector3D(1, 0, 0));
            zero.Normalize();
            var side = Vector3D.CrossProduct(axis, zero);
            double radius = Math.Max(0.01, Math.Min(0.15, size * 0.5));
            int n = Math.Max(6, (int)Math.Ceiling((hi - lo) / 6));
            var pts = new Point3D[n + 1];
            for (int i = 0; i <= n; i++)
            {
                double a = (lo + (hi - lo) * i / n) * Math.PI / 180;
                pts[i] = moved.Transform(anchor + (zero * Math.Cos(a) + side * Math.Sin(a)) * radius);
            }

            return pts;
        }

        /// <summary>Three quarters of a circle round an axis, turning the way the right hand's fingers do for a positive sign.</summary>
        private bool OfSelection(WorldJoint j) =>
            string.Equals(j.ObjectA, Selected, StringComparison.OrdinalIgnoreCase) || string.Equals(j.ObjectB, Selected, StringComparison.OrdinalIgnoreCase);

        /// <summary>[bag-yonu] A hinge's turn about its own axis, right-handed for +1, as an arrowed arc round its anchor.</summary>
        private void TurnOf(WorldJoint j, int sign, double radius)
        {
            if (j.Kind != WorldJointKind.Hinge) return;
            var (anchor, axis) = JointNow(j);
            if (axis.Length < 1e-9) return;
            axis.Normalize();
            _techTurns.Add(TurnArc(anchor, axis, radius, sign));
        }

        private static Point3D[] TurnArc(Point3D centre, Vector3D axis, double radius, int sign)
        {
            var u = Vector3D.CrossProduct(axis, Math.Abs(axis.Z) < 0.9 ? new Vector3D(0, 0, 1) : new Vector3D(1, 0, 0));
            u.Normalize();
            var w = Vector3D.CrossProduct(axis, u);
            const int n = 18;
            var pts = new Point3D[n + 1];
            for (int i = 0; i <= n; i++)
            {
                double a = sign * 1.5 * Math.PI * i / n;
                pts[i] = centre + (u * Math.Cos(a) + w * Math.Sin(a)) * radius;
            }

            return pts;
        }

        private static Point3D Middle(Rect3D b) => new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);

        /// <summary>
        /// A joint's anchor and axis now: kept in world coordinates of the placed objects, carried with its first object as
        /// it moves in a run; (0, 0, 0) means the joint has no anchor of its own: the object's origin.
        /// </summary>
        private (Point3D Anchor, Vector3D Axis) JointNow(WorldJoint j)
        {
            var anchor = new Point3D(j.AnchorX, j.AnchorY, j.AnchorZ);
            var axis = new Vector3D(j.AxisX, j.AxisY, j.AxisZ);
            if (!_items.TryGetValue(j.ObjectA, out var a)) return (anchor, axis);
            if (j.AnchorX == 0 && j.AnchorY == 0 && j.AnchorZ == 0) anchor = new Point3D(a.Placed.OffsetX, a.Placed.OffsetY, a.Placed.OffsetZ);
            var placed = a.Placed;
            if (!placed.HasInverse) return (anchor, axis);
            placed.Invert();
            var moved = placed * a.Current;   // placed → now
            return (moved.Transform(anchor), moved.Transform(axis));
        }

        /// <summary>The object's centre of mass (world), its mass (kg) and speed (m/s) from its physics body; its middle without one.</summary>
        private (Point3D Com, double Mass, double? Speed) BodyOf(Item it, Rect3D bounds)
        {
            double mass = it.Object.MassKg ?? (EstimatedMassGrams?.Invoke(it.Object) ?? 0) / 1000;
            var body = Session?.Physics?.Scene.FindBody(it.Object.Id);
            bool asBuilt = false;
            if (body == null && !CablesSettling)
            {
                body = _cableLayout?.Scene.FindBody(it.Object.Id);
                asBuilt = body != null;   // the stopped world's layout: the part where it is built
            }

            if (body != null)
            {
                var p = new Point3D(body.Position.X, body.Position.Y, body.Position.Z);
                // [kin] shown elsewhere (an arm's preview turns it): the mark goes with the part
                if (asBuilt && it.Current != it.Placed && it.Placed.HasInverse)
                {
                    var back = it.Placed;
                    back.Invert();
                    p = (back * it.Current).Transform(p);
                }

                bool moving = !body.IsStatic && body.Mass > 0 && !double.IsInfinity(body.Mass);
                return (p, moving ? body.Mass : mass, moving ? body.Velocity.Length : null);
            }

            return (new Point3D(bounds.X + bounds.SizeX / 2, bounds.Y + bounds.SizeY / 2, bounds.Z + bounds.SizeZ / 2), mass, null);
        }

        /// <summary>The label just above the selection and the marks on screen (each frame: the camera may have moved).</summary>
        private void PlaceTechLabel()
        {
            Point? On(Point3D? p) => p is { } w && Project(w) is var (s, _, visible) && visible ? s : null;
            bool hadMarks = _techMarks.Com != null || _techMarks.Joints.Count > 0 || _techMarks.Limits.Count > 0 || _techMarks.Skeleton != null;
            var skeleton = _armSkeleton?.Select(p => On(p)).ToList();
            _techMarks.Skeleton = skeleton != null && skeleton.Count > 1 && skeleton.All(p => p != null) ? skeleton.Select(p => p!.Value).ToArray() : null;
            _techMarks.Joints.Clear();
            foreach (var (anchor, a, b) in _techJoints)
                if (On(anchor) is { } pa) _techMarks.Joints.Add((pa, On(a), On(b)));
            _techMarks.Limits.Clear();
            foreach (var line in _techLimits)
            {
                var screen = line.Select(p => On(p)).ToList();
                if (screen.All(p => p != null)) _techMarks.Limits.Add(screen.Select(p => p!.Value).ToArray());
            }

            hadMarks |= _techMarks.Turns.Count > 0;
            _techMarks.Turns.Clear();
            foreach (var arc in _techTurns)
            {
                var screen = arc.Select(p => On(p)).ToList();
                if (screen.All(p => p != null)) _techMarks.Turns.Add(screen.Select(p => p!.Value).ToArray());
            }
            _techMarks.Com = On(_techCom);
            if (hadMarks || _techMarks.Com != null || _techMarks.Joints.Count > 0 || _techMarks.Skeleton != null) _techMarks.InvalidateVisual();

            if (_techAt is not { } at || SelectionChromeHidden || _pulling)   // (a part held by the mouse: its place is the force's)
            {
                _techLabel.Visibility = Visibility.Collapsed;
                PlaceMiniBar(0, 0, 0, false);   // [men-mini]
                return;
            }

            var (s, _, visible) = Project(at);
            if (!visible || ActualWidth <= 0)
            {
                _techLabel.Visibility = Visibility.Collapsed;
                PlaceMiniBar(0, 0, 0, false);
                return;
            }

            _techLabel.Visibility = Visibility.Visible;
            _techLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var d = _techLabel.DesiredSize;
            double x = Math.Max(4, Math.Min(ActualWidth - d.Width - 4, s.X - d.Width / 2));
            double y = s.Y - d.Height - 14;
            if (y < 56) y = s.Y + 14;   // under the top's tool strips it would hide: below the point instead
            y = Math.Max(4, Math.Min(ActualHeight - d.Height - 4, y));
            // [viewcube] the view cube in the top right corner is drawn over the scene: a label running under it moves to
            // its left, or below it when there is no room on the left
            foreach (var cube in Children.OfType<RobotWin.Studio.Shell.ViewCube>())
            {
                if (cube.Visibility != Visibility.Visible || cube.ActualWidth <= 0) continue;
                var r = new Rect(cube.TranslatePoint(new Point(0, 0), this), new Size(cube.ActualWidth, cube.ActualHeight));
                if (!new Rect(x, y, d.Width, d.Height).IntersectsWith(r)) continue;
                if (r.Left - d.Width - 6 >= 4) x = r.Left - d.Width - 6;
                else y = Math.Min(ActualHeight - d.Height - 4, r.Bottom + 6);
            }
            // [dunya-duzenleme] nor under a tool strip (the tools rail on the left, a strip on top): the label stands beside it
            (x, y) = BesideOverlays(x, y, d);

            _techLabelAt.X = Math.Round(x);
            _techLabelAt.Y = Math.Round(y);
            PlaceMiniBar(x, y, d.Height, true);   // [men-mini] its toolbar under it
        }
    }
}
