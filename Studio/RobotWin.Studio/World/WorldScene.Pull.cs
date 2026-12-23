using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [elle-cekme] A part of the running world pulled with the mouse: pressed on and dragged, the point under the cursor goes where the
    /// cursor goes, at the distance from the eye it was taken at (the wheel brings it nearer or takes it away), by a force the part's weight
    /// allows (Sandbox/WorldPhysics.Pull.cs). Let go, it flies on as it was going; Esc lets go too.
    /// </summary>
    public sealed partial class WorldScene
    {
        /// <summary>The part pressed on, where on it (world), and where on the screen; the pull itself begins once the mouse moves.</summary>
        private (string Id, Point3D At, Point Screen)? _pullDown;

        private bool _pulling;
        private double _pullDepth;   // along the view, from the eye (m)
        private Point _pullCursor;

        /// <summary>A pull has ended: its force as it was, for the timeline.</summary>
        public event Action<TimedLoad>? Pulled;

        private IEngine? Pullable => !ReadOnly && Playback == null && Session is { } s && (s.State == Simulation.SimState.Running || App.IsSnapshot && s.State != Simulation.SimState.Stopped) ? s.Engine : null;

        private bool PullPress(string id, Point p)
        {
            if (Pullable == null || SurfaceAt(p) is not { } on || on.Id != id) return false;
            _pullDown = (id, on.Point, p);
            _pullCursor = p;
            CaptureMouse();
            return true;
        }

        private bool PullMove(Point p)
        {
            if (_pullDown is not { } down) return false;
            _pullCursor = p;
            if (_pulling || (p - down.Screen).Length < 4) return true;
            if (Pullable is not { } run) return true;
            using (Simulation.SimThread.Hold())
            {
                // where it is by now: the part went on while the button was pressed
                var at = SurfaceAt(down.Screen) is { } now && now.Id == down.Id ? now.Point : down.At;
                var look = _camera.LookDirection;
                look.Normalize();
                _pullDepth = Vector3D.DotProduct(at - _camera.Position, look);
                _pulling = run.BeginPull(down.Id, new Vec3(at.X, at.Y, at.Z));
            }

            Cursor = _pulling ? Cursors.SizeAll : Cursors.No;   // (what is fixed does not come)
            return true;
        }

        private bool PullUp()
        {
            if (_pullDown == null) return false;
            EndPull();
            ReleaseMouseCapture();
            return true;
        }

        /// <summary>The wheel while a part is pulled: nearer to the eye or farther.</summary>
        private bool PullWheel(int delta)
        {
            if (!_pulling) return false;
            _pullDepth = Math.Max(0.02, _pullDepth * Math.Pow(1.001, delta));
            return true;
        }

        internal bool EndPull()
        {
            bool held = _pullDown != null;
            _pullDown = null;
            if (!_pulling) return held;
            _pulling = false;
            Cursor = null;
            TimedLoad? load;
            using (Simulation.SimThread.Hold()) load = Session?.Engine?.EndPull();
            if (load != null) Pulled?.Invoke(load);
            return true;
        }

        /// <summary>Each frame, the simulation held off: where the held point is wanted now.</summary>
        private void PullFrame()
        {
            if (!_pulling) return;
            if (Session?.Engine is not { Pull: not null } run)
            {
                // the run stopped, or started again, under the hand
                _pulling = false;
                _pullDown = null;
                Cursor = null;
                return;
            }

            var look = _camera.LookDirection;
            look.Normalize();
            var (eye, way) = Ray(_pullCursor);
            double along = Vector3D.DotProduct(way, look);
            if (along < 1e-3) return;
            var to = eye + way * (_pullDepth / along);
            run.MovePull(new Vec3(to.X, to.Y, to.Z));
        }

        /// <summary>The line from the held point to the cursor, and the force on it.</summary>
        private void PlacePull()
        {
            _loadMarks.Pull = null;
            if (!_pulling || Session?.Engine?.Pull is not { } pull) return;
            var (from, _, seen) = Project(new Point3D(pull.Point.X, pull.Point.Y, pull.Point.Z));
            if (!seen) return;
            double n = pull.Force.Length;
            _loadMarks.Pull = (from, _pullCursor, n.ToString(n >= 100 ? "0" : n >= 10 ? "0.#" : "0.##", CultureInfo.CurrentCulture) + " N");
        }

        // ------------------------------------------------------------------ the app's own check

        /// <summary>Pulls the part under a point of the view by so many pixels over a time, as the mouse does (the app's own check).</summary>
        internal string CheckPull(Point from, Vector by, Func<double, bool> advance)
        {
            var (id, _) = Pick(from);
            if (id == null) return "nothing under the cursor";
            if (!PullPress(id, from)) return "no hold on " + id;
            for (int i = 1; i <= 20; i++)
            {
                PullMove(from + by * (i / 20.0));
                using (Simulation.SimThread.Hold()) PullFrame();
                if (!advance(0.02)) return "the run stopped";
            }

            string told = _pulling && Session?.Engine?.Pull is { } pull ? $"held {pull.ObjectId}, {(pull.Point - pull.Target).Length * 1000:F1} mm behind the cursor, {pull.Force.Length:F1} N" : "not pulling";
            PlacePull();
            _loadMarks.InvalidateVisual();
            return told;
        }
    }
}
