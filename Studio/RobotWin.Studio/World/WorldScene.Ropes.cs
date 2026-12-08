using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using M = RobotWin.Studio.Assembly3D.Mesh;

namespace RobotWin.Studio.World
{
    public sealed partial class WorldScene
    {
        // ================================================================ [ip-cizim] the world's ropes, and the Rope tool

        /// <summary>The ropes as tubes: along the run's way while it runs, laid as the run would lay them while stopped.</summary>
        private readonly ModelVisual3D _ropesVisual = new ModelVisual3D();

        /// <summary>The ways the frame took from the run (under the simulation's gate), drawn when the frame builds.</summary>
        private readonly Dictionary<string, Point3D[]> _ropeWays = new Dictionary<string, Point3D[]>(StringComparer.OrdinalIgnoreCase);

        private bool _ropeWaysTaken;
        private string? _highlightedRope;

        /// <summary>The rope picked in the scene tree: drawn brighter.</summary>
        public string? HighlightedRope
        {
            get => _highlightedRope;
            set
            {
                if (string.Equals(_highlightedRope, value, StringComparison.OrdinalIgnoreCase)) return;
                _highlightedRope = value;
                RebuildRopes();
            }
        }

        /// <summary>A rope drawn with the tool: its ends and the parts it goes round; the page adds it (one undo step).</summary>
        public event Action<WorldRope>? RopeRequested;

        private sealed class RopeDraft
        {
            public WorldRopeEnd A = new WorldRopeEnd();
            public readonly List<string> Wraps = new List<string>();
            public Point3D? Hover;
        }

        private RopeDraft? _ropeDraft;

        /// <summary>The ropes' ways now, read under the simulation's gate (FrameScene).</summary>
        private void CaptureRopes()
        {
            _ropeWays.Clear();
            _ropeWaysTaken = false;
            if (World?.Ropes is not { Count: > 0 } ropes || Session?.Physics is not { } physics) return;
            foreach (var r in ropes)
                if (physics.RopeWay(r.Id) is { Count: > 1 } way)
                    _ropeWays[r.Id] = way.Select(v => new Point3D(v.X, v.Y, v.Z)).ToArray();
            _ropeWaysTaken = true;
        }

        private static IReadOnlyList<Point3D>? Laid(WorldDocument world, WorldRope rope) =>
            WorldRopes.Lay(world, rope) is { } laid ? laid.Way.Select(v => new Point3D(v.X, v.Y, v.Z)).ToArray() : null;

        /// <summary>A rope's colour by what it is made of: a cord (nylon, polyester), an aramid line, a steel wire.</summary>
        private static Color RopeColour(WorldRope r, bool bright)
        {
            var c = r.Modulus >= 100e9 ? Color.FromRgb(0x9C, 0xA3, 0xAD) : r.Modulus >= 30e9 ? Color.FromRgb(0xD9, 0xB4, 0x3F) : Color.FromRgb(0xD8, 0xC9, 0xA6);
            return bright ? Color.FromRgb((byte)Math.Min(255, c.R + 40), (byte)Math.Min(255, c.G + 40), (byte)Math.Min(255, c.B + 40)) : c;
        }

        private void RebuildRopes()
        {
            var world = World;
            var g = new Model3DGroup();
            if (world?.Ropes is { Count: > 0 } ropes)
            {
                bool live = _ropeWaysTaken && Session != null && Session.State != Simulation.SimState.Stopped;
                double least = Math.Max(0.0006, _distance * 0.0015);   // a thread is still seen from afar
                foreach (var r in ropes)
                {
                    var pts = live && _ropeWays.TryGetValue(r.Id, out var w) ? w : Laid(world, r);
                    if (pts == null || pts.Count < 2) continue;
                    bool bright = string.Equals(r.Id, _highlightedRope, StringComparison.OrdinalIgnoreCase);
                    g.Children.Add(new GeometryModel3D(Tube(pts, Math.Max(r.Diameter / 2, least) * (bright ? 1.6 : 1), 8), M.Matte(RopeColour(r, bright))));
                }
            }

            AppendRopeDraft(g);
            _ropesVisual.Content = g.Children.Count > 0 ? g : null;
        }

        /// <summary>The rope being drawn: its way as the run would lay it to where the pointer is, or straight while it cannot be laid.</summary>
        private void AppendRopeDraft(Model3DGroup g)
        {
            if (_ropeDraft is not { } d || World is not { } world || d.Hover is not { } hover) return;
            var rope = new WorldRope { A = d.A, B = new WorldRopeEnd { X = hover.X, Y = hover.Y, Z = hover.Z } };
            foreach (var id in d.Wraps) rope.Wraps.Add(new WorldRopeWrap { ObjectId = id });
            var pts = Laid(world, rope)?.ToList();
            if (pts == null)
            {
                pts = new List<Point3D>();
                if (WorldEnd(d.A) is { } a) pts.Add(a);
                foreach (var id in d.Wraps)
                    if (world.Find(id) is { } o) pts.Add(new Point3D(o.Pose.X, o.Pose.Y, o.Pose.Z));
                pts.Add(hover);
            }

            if (pts.Count < 2) return;
            var accent = FindResource("B.Accent") is SolidColorBrush b ? b.Color : Color.FromRgb(0x6E, 0x9B, 0xFF);
            g.Children.Add(new GeometryModel3D(Tube(pts, Math.Max(0.002, _distance * 0.002), 8), new EmissiveMaterial(new SolidColorBrush(accent))));
        }

        private Point3D? WorldEnd(WorldRopeEnd e)
        {
            var local = new Vec3(e.X, e.Y, e.Z);
            if (string.IsNullOrEmpty(e.ObjectId)) return new Point3D(local.X, local.Y, local.Z);
            if (World?.Find(e.ObjectId) is not { } o) return null;
            var w = o.Pose.ToWorld(local);
            return new Point3D(w.X, w.Y, w.Z);
        }

        /// <summary>Where a click on the view ties a rope: a point on a part (in its own frame), or on the ground (the world).</summary>
        private (string? Id, Point3D Point)? RopePoint(Point p)
        {
            if (SurfaceAt(p) is { } s) return (s.Id, s.Point);
            return PickGround(p) is { } ground ? (null, ground) : null;
        }

        private WorldRopeEnd EndAt(string? id, Point3D point)
        {
            if (id != null && World?.Find(id) is { } o)
            {
                var local = o.Pose.Orientation.InverseRotate(new Vec3(point.X, point.Y, point.Z) - o.Pose.Position);
                return new WorldRopeEnd { ObjectId = id, X = local.X, Y = local.Y, Z = local.Z };
            }

            return new WorldRopeEnd { X = point.X, Y = point.Y, Z = point.Z };
        }

        /// <summary>
        /// [ip-cizim] The Rope tool's click: the first ties end A; a part clicked after it is one the rope goes round; a
        /// double click on a part, or a click on the ground, ties end B and makes the rope.
        /// </summary>
        private bool RopeMouseDown(MouseButtonEventArgs e, Point p)
        {
            if (Tool != WorldTool.Rope || e.ChangedButton != MouseButton.Left || World == null) return false;
            if (RopePoint(p) is not { } at) return true;
            if (_ropeDraft == null)
            {
                _ropeDraft = new RopeDraft { A = EndAt(at.Id, at.Point), Hover = at.Point };
                RebuildRopes();
                UpdateHint();
                return true;
            }

            var d = _ropeDraft;
            if (at.Id != null && e.ClickCount < 2)
            {
                bool same = (d.Wraps.Count > 0 ? d.Wraps[d.Wraps.Count - 1] : d.A.ObjectId) == at.Id;
                if (!same) d.Wraps.Add(at.Id);
                RebuildRopes();
                UpdateHint();
                return true;
            }

            // end B: the wrap a double click's first click added is taken back, its point is where the rope is tied
            if (at.Id != null && d.Wraps.Count > 0 && d.Wraps[d.Wraps.Count - 1] == at.Id) d.Wraps.RemoveAt(d.Wraps.Count - 1);
            FinishRope(EndAt(at.Id, at.Point));
            return true;
        }

        private void FinishRope(WorldRopeEnd b)
        {
            if (_ropeDraft is not { } d) return;
            _ropeDraft = null;
            var rope = new WorldRope { A = d.A, B = b };
            foreach (var id in d.Wraps) rope.Wraps.Add(new WorldRopeWrap { ObjectId = id });
            bool tied = !(string.IsNullOrEmpty(rope.A.ObjectId) && string.IsNullOrEmpty(rope.B.ObjectId) && rope.Wraps.Count == 0);
            if (tied) RopeRequested?.Invoke(rope);   // a rope from the ground to the ground round nothing holds nothing
            RebuildRopes();
            UpdateHint();
        }

        private bool RopeMouseMove(Point p)
        {
            if (Tool != WorldTool.Rope || _ropeDraft == null || _orbit != null) return false;
            _ropeDraft.Hover = RopePoint(p)?.Point ?? _ropeDraft.Hover;
            RebuildRopes();
            return true;
        }

        /// <summary>[ip-cizim] Enter ties end B where the pointer is, Backspace takes back the last part, Esc drops the rope.</summary>
        public bool RopeKey(Key key)
        {
            if (Tool != WorldTool.Rope || _ropeDraft is not { } d) return false;
            switch (key)
            {
                case Key.Enter:
                    if (d.Hover is { } h) FinishRope(EndAt(null, h));
                    return true;
                case Key.Back:
                    if (d.Wraps.Count > 0) d.Wraps.RemoveAt(d.Wraps.Count - 1);
                    else _ropeDraft = null;
                    break;
                case Key.Escape:
                    _ropeDraft = null;
                    break;
                default:
                    return false;
            }

            RebuildRopes();
            UpdateHint();
            return true;
        }

        private string RopeHint() => _ropeDraft is { } d ? $"İp · {d.Wraps.Count} makara →" : "İp";
    }
}
