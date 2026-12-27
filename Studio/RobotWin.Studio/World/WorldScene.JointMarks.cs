using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [ui-montaj-baglanti] [montaj-sd-cakisma] Every joint of an assembly drawn over the view in its kind's mark (a hinge a
    /// ring with its axis, a slider a two-headed arrow along its axis, a fixed joint a square, a ball or configurable joint a
    /// dot), the parts left free badged with their degrees of freedom, and the parts that pass into one another outlined in
    /// red with their shared volume. Pointing at a mark lights both its parts; clicking it picks the joint. Drawn while the
    /// assembly is stopped (and in a world when asked), never while it runs.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly JointMarks _jointMarks = new JointMarks();
        private readonly List<(string Id, Point Anchor)> _jointHits = new List<(string, Point)>();
        private readonly Dictionary<string, double> _clashes = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private string? _hoverJoint;
        private string? _highlightBeforeHover;

        /// <summary>Joint marks in a world too (an assembly always shows them while stopped).</summary>
        public bool ShowJointsInWorld { get; set; }

        /// <summary>A joint's mark was clicked (its id).</summary>
        public event Action<string>? JointPicked;

        private bool JointMarksOn => World != null && (World.IsAssembly || ShowJointsInWorld) && (Session == null || Session.State == Simulation.SimState.Stopped) && Playback == null;

        /// <summary>The parts that pass into one another and the shared volume each has (mm³), from the interference check.</summary>
        public void SetClashes(IEnumerable<(string A, string B, double VolumeMm3)> pairs)
        {
            _clashes.Clear();
            foreach (var (a, b, v) in pairs)
            {
                _clashes[a] = Math.Max(v, _clashes.TryGetValue(a, out var va) ? va : 0);
                _clashes[b] = Math.Max(v, _clashes.TryGetValue(b, out var vb) ? vb : 0);
            }

            _jointMarks.InvalidateVisual();
        }

        private void InitJointMarks()
        {
            Children.Add(_jointMarks);
            Panel.SetZIndex(_jointMarks, 900);
        }

        /// <summary>A joint's degrees of freedom left by its kind (a fixed one none, a hinge or slider one, a ball three).</summary>
        private static int Freedom(WorldJointKind kind) => kind switch
        {
            WorldJointKind.Fixed => 0,
            WorldJointKind.Hinge or WorldJointKind.Slider => 1,
            _ => 3
        };

        /// <summary>
        /// A joint as it moves: one fixed to a servo's horn or a motor's shaft (its port) turns with that shaft, a hinge on
        /// the port's axis driven by the motor; any other as its kind and where its parts are now.
        /// </summary>
        private (WorldJointKind Kind, Point3D Anchor, Vector3D Axis) JointShown(WorldJoint j)
        {
            if (j.Kind == WorldJointKind.Fixed && !string.IsNullOrEmpty(j.PortB) && !string.IsNullOrEmpty(j.ObjectB)
                && _items.TryGetValue(j.ObjectB!, out var b) && b.Model.Port is { } port)
                return (WorldJointKind.Hinge, b.Current.Transform(port.Pivot), b.Current.Transform(port.Axis));
            var (anchor, axis) = JointNow(j);
            return (j.Kind, anchor, axis);
        }

        /// <summary>[bag-secim] The freedom an assembly's mates leave each part they hold (Pages/WorldPage.MontajTree.cs).</summary>
        internal IReadOnlyDictionary<string, int> MateFreedoms { get; set; } = new Dictionary<string, int>();

        /// <summary>The marks on screen for this frame (after the camera moved or anything changed).</summary>
        private void PlaceJointMarks()
        {
            bool had = _jointMarks.Marks.Count > 0 || _jointMarks.Badges.Count > 0 || _jointMarks.Boxes.Count > 0;
            _jointMarks.Marks.Clear();
            _jointMarks.Badges.Clear();
            _jointMarks.Boxes.Clear();
            _jointHits.Clear();
            if (!JointMarksOn || World == null)
            {
                if (had) _jointMarks.InvalidateVisual();
                return;
            }

            Point? On(Point3D p) => Project(p) is var (s, _, visible) && visible ? s : null;
            foreach (var j in World.Joints)
            {
                if (!_items.ContainsKey(j.ObjectA)) continue;
                var (kind, anchor, axis) = JointShown(j);
                if (On(anchor) is not { } a) continue;
                Point? tip = null;
                if (kind != WorldJointKind.Fixed && axis.Length > 1e-9)
                {
                    axis.Normalize();
                    // the axis 26 px long on screen whatever the distance
                    if (On(anchor + axis * 0.01) is { } probe)
                    {
                        var d = probe - a;
                        if (d.Length > 1e-6)
                        {
                            d.Normalize();
                            tip = a + d * 26;
                        }
                    }
                }

                _jointMarks.Marks.Add((a, tip, kind, string.Equals(j.Id, _hoverJoint, StringComparison.Ordinal)));
                _jointHits.Add((j.Id, a));
            }

            // degrees of freedom: a part held by joints keeps its joints' freedom; a part on no joint at all is loose (6)
            var held = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var joined = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var j in World.Joints)
            {
                joined.Add(j.ObjectA);
                if (!string.IsNullOrEmpty(j.ObjectB)) joined.Add(j.ObjectB!);
                held[j.ObjectA] = Math.Max(held.TryGetValue(j.ObjectA, out var f) ? f : 0, Freedom(JointShown(j).Kind));
            }

            foreach (var it in _items.Values)
            {
                var o = it.Object;
                if (o.IsStatic || it.Visual.Content?.Bounds is not { IsEmpty: false } bb) continue;
                var b = it.Visual.Transform.TransformBounds(bb);
                int dof = MateFreedoms.TryGetValue(o.Id, out var left) ? left : held.TryGetValue(o.Id, out var f) ? f : joined.Contains(o.Id) ? 0 : 6;
                if (dof > 0 && On(new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ)) is { } top)
                    _jointMarks.Badges.Add((top, dof.ToString(CultureInfo.InvariantCulture) + " " + RobotWin.Studio.Shell.Lang.T("SD")));
                if (_clashes.TryGetValue(o.Id, out var vol))
                {
                    double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                    bool all = true;
                    foreach (var x in new[] { b.X, b.X + b.SizeX })
                        foreach (var y in new[] { b.Y, b.Y + b.SizeY })
                            foreach (var z in new[] { b.Z, b.Z + b.SizeZ })
                            {
                                if (On(new Point3D(x, y, z)) is not { } s)
                                {
                                    all = false;
                                    continue;
                                }

                                x0 = Math.Min(x0, s.X);
                                y0 = Math.Min(y0, s.Y);
                                x1 = Math.Max(x1, s.X);
                                y1 = Math.Max(y1, s.Y);
                            }

                    if (all) _jointMarks.Boxes.Add((new Rect(x0, y0, x1 - x0, y1 - y0), vol > 0 ? Shell.Lang.T("çakışma") + $" {vol.ToString(vol < 10 ? "0.#" : "0", CultureInfo.CurrentCulture)} mm³" : Shell.Lang.T("değiyor")));   // the interface's language
                }
            }

            _jointMarks.InvalidateVisual();
        }

        /// <summary>The mark under the pointer lights its parts (as the inspector's link does); true while one is under it.</summary>
        private bool JointHover(Point p)
        {
            string? near = null;
            if (JointMarksOn)
            {
                double best = 9 * 9;
                foreach (var (id, a) in _jointHits)
                {
                    double d = (a - p).LengthSquared;
                    if (d < best)
                    {
                        best = d;
                        near = id;
                    }
                }
            }

            if (near == _hoverJoint) return near != null;
            if (_hoverJoint == null) _highlightBeforeHover = HighlightedJoint;
            _hoverJoint = near;
            HighlightJoint(near ?? _highlightBeforeHover);
            Cursor = near != null ? Cursors.Hand : null;
            PlaceJointMarks();
            return near != null;
        }

        /// <summary>A click on a mark picks the joint; true when it took the click.</summary>
        private bool JointClick()
        {
            if (_hoverJoint is not { } id) return false;
            _highlightBeforeHover = id;
            JointPicked?.Invoke(id);
            return true;
        }
    }

    /// <summary>[ui-montaj-baglanti] The joints' marks, the freedom badges and the clash boxes, drawn over the view.</summary>
    internal sealed class JointMarks : FrameworkElement
    {
        public readonly List<(Point Anchor, Point? Tip, WorldJointKind Kind, bool Hover)> Marks = new List<(Point, Point?, WorldJointKind, bool)>();
        public readonly List<(Point Top, string Text)> Badges = new List<(Point, string)>();
        public readonly List<(Rect Box, string Text)> Boxes = new List<(Rect, string)>();

        private static readonly Brush Amber = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xA3, 0x3B)));
        private static readonly Brush Grey = Frozen(new SolidColorBrush(Color.FromRgb(0xAE, 0xB6, 0xBC)));
        private static readonly Brush Blue = Frozen(new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF)));
        private static readonly Brush Red = Frozen(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)));
        private static readonly Brush Ink = Frozen(new SolidColorBrush(Color.FromRgb(0x15, 0x19, 0x1C)));
        private static readonly Brush Badge = Frozen(new SolidColorBrush(Color.FromRgb(0x3A, 0x5F, 0x9C)));
        private static readonly Pen AmberPen = Frozen(new Pen(Amber, 2.5));
        private static readonly Pen AxisPen = Frozen(new Pen(Amber, 1.5) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0) });
        private static readonly Pen GreyPen = Frozen(new Pen(Grey, 2.2));
        private static readonly Pen InkPen = Frozen(new Pen(Ink, 1.5));
        private static readonly Pen RedPen = Frozen(new Pen(Red, 2));
        private static readonly Pen HoverPen = Frozen(new Pen(Brushes.White, 2));

        public JointMarks() => IsHitTestVisible = false;

        private static T Frozen<T>(T f) where T : Freezable
        {
            f.Freeze();
            return f;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var typeface = new Typeface("Segoe UI");
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (var (box, text) in Boxes)
            {
                dc.DrawRectangle(null, RedPen, box);
                var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11, Red, dpi);
                dc.DrawText(ft, new Point(box.Right + 4, box.Top));
            }

            foreach (var (a, tip, kind, hover) in Marks)
            {
                switch (kind)
                {
                    case WorldJointKind.Hinge:
                        if (tip is { } t) dc.DrawLine(AxisPen, a - (t - a), t);
                        dc.DrawEllipse(Ink, AmberPen, a, 6.5, 6.5);
                        break;
                    case WorldJointKind.Slider:
                        if (tip is { } s)
                        {
                            var back = a - (s - a);
                            dc.DrawLine(AmberPen, back, s);
                            Arrow(dc, a, s);
                            Arrow(dc, a, back);
                        }

                        dc.DrawEllipse(Amber, InkPen, a, 3.5, 3.5);
                        break;
                    case WorldJointKind.Fixed:
                        dc.DrawRectangle(Ink, GreyPen, new Rect(a.X - 5, a.Y - 5, 10, 10));
                        break;
                    default:
                        dc.DrawEllipse(Blue, InkPen, a, 5, 5);
                        break;
                }

                if (hover) dc.DrawEllipse(null, HoverPen, a, 11, 11);
            }

            foreach (var (top, text) in Badges)
            {
                var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11, Brushes.White, dpi);
                var r = new Rect(top.X - ft.Width / 2 - 6, top.Y - ft.Height - 10, ft.Width + 12, ft.Height + 4);
                dc.DrawRoundedRectangle(Badge, null, r, r.Height / 2, r.Height / 2);
                dc.DrawText(ft, new Point(r.X + 6, r.Y + 2));
            }
        }

        private static void Arrow(DrawingContext dc, Point from, Point to)
        {
            var d = to - from;
            if (d.Length < 1e-6) return;
            d.Normalize();
            var side = new Vector(-d.Y, d.X);
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(to + d * 3, true, true);
                s.LineTo(to - d * 5 + side * 4.5, true, true);
                s.LineTo(to - d * 5 - side * 4.5, true, true);
            }

            g.Freeze();
            dc.DrawGeometry(Amber, null, g);
        }
    }
}
