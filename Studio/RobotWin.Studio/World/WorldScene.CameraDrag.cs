using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.World
{
    public sealed partial class WorldScene
    {
        // ================================================================ [kamera-akis] the camera follows the pointer once a frame

        /// <summary>[kare-beklemez] The mouse drags the camera and nothing else.</summary>
        internal bool TurnsCamera => _orbit != null && _drag == null && !_pulling && !_stroking && _gizmoDrag == GizmoPart.None;

        /// <summary>
        /// [tekerlek-beklemez] The wheel, or the right or middle button, moves the camera now and does nothing else: no tool of the view
        /// takes it, it stands on the view itself and not on a panel over it, and the keyboard is the view's already (a field left by the
        /// press would write what was typed in it into the world).
        /// </summary>
        internal bool OnlyCamera(Simulation.SimThread.CameraAct act)
        {
            if (_pulling || _selectBrush || _liquidBrush || _heatBrush || _tapeBrush || _terrainEditing || _pendingProp != null || _drag != null || _stroking || _marquee != null
                || _handleDrag != LightHandle.None || _gizmoDrag != GizmoPart.None || Shell.PieMenu.AnyOpen) return false;
            if (act == Simulation.SimThread.CameraAct.Release) return _orbit != null && ReferenceEquals(Mouse.Captured, this);
            if (Mouse.Captured != null || !(ReferenceEquals(Mouse.DirectlyOver, this) || ReferenceEquals(Mouse.DirectlyOver, _view))) return false;
            return act == Simulation.SimThread.CameraAct.Wheel || _orbit == null && IsKeyboardFocused;
        }

        private Theme.FrameZoom? _wheelZoom;
        /// <summary>[sonsuz-taban] How far the view goes back from what it looks at (m): the largest ground whole.</summary>
        private const double FarthestView = 5000;

        private Point _zoomAt;
        private (Point At, long Ticks, Point3D Place)? _zoomPlace;

        /// <summary>
        /// [yaklasma] Nears or leaves what is under the pointer, which stays there (a followed part: the view's middle, as the part stays in it). The middle
        /// of the orbit comes to its depth first: it had been the place that was neared, and with it behind a part the eye went through the part.
        /// </summary>
        private void ZoomBy(double k)
        {
            if (Follow && Session != null && Session.State != Simulation.SimState.Stopped)
            {
                _distance = Math.Max(0.05, Math.Min(FarthestView, _distance * k));
                UpdateCamera();
                return;
            }

            long now = Environment.TickCount64;
            if (_zoomPlace is not { } last || (last.At - _zoomAt).Length > 2 || now - last.Ticks > 300) last = (_zoomAt, now, ZoomPlace(_zoomAt));
            _zoomPlace = (last.At, now, last.Place);
            var place = last.Place;
            var look = _camera.LookDirection;
            look.Normalize();
            double deep = Vector3D.DotProduct(place - _camera.Position, look);
            if (deep > 0)
            {
                _target = _camera.Position + look * deep;
                _distance = deep;
            }

            double to = Math.Max(Math.Min(0.05, _distance), Math.Min(Math.Max(FarthestView, _distance), _distance * k));
            _target = place + (_target - place) * (to / _distance);
            _distance = to;
            UpdateCamera();
        }

        /// <summary>The place under a screen point: an object's surface, else the floor within reach, else as deep as the orbit's middle.</summary>
        private Point3D ZoomPlace(Point screen)
        {
            if (RayHit(screen) is { } hit) return hit.Point;
            if (FloorAt(screen) is { } floor && (floor - _camera.Position).Length < 6 * _distance) return floor;
            var (origin, way) = Ray(screen);
            var look = _camera.LookDirection;
            look.Normalize();
            return origin + way * (_distance / Math.Max(1e-6, Vector3D.DotProduct(way, look)));
        }

        /// <summary>[kamera-akis] The bench's pointer (a time-based sweep), read where the mouse's position would be.</summary>
        internal Func<Point>? BenchCursor { get; set; }

        /// <summary>
        /// [kamera-akis] Moves the camera by what the pointer moved since the last frame (called at the start of each frame), to where it is now. They
        /// moved it on every mouse event: a busy frame left the events to pile up, the next frame took two frames' worth, and the view stood still and
        /// jumped while the frame rate stayed high.
        /// </summary>
        private void CameraDragFrame()
        {
            if (_orbit is not { } from) return;
            if (BenchCursor == null && !Theme.LivePointer.Held) return;
            var p = BenchCursor?.Invoke() ?? Theme.LivePointer.On(this);
            var d = p - from;
            if (Math.Abs(d.X) < 1e-9 && Math.Abs(d.Y) < 1e-9) return;
            _orbit = p;
            if (_pan)
            {
                var right = Vector3D.CrossProduct(_camera.LookDirection, new Vector3D(0, 0, 1));
                right.Normalize();
                var fwd = new Vector3D(_camera.LookDirection.X, _camera.LookDirection.Y, 0);
                if (fwd.Length > 1e-6) fwd.Normalize();
                double k = _distance * 0.0016;
                var move = -right * d.X * k + fwd * d.Y * k;
                _target += move;
                if (Follow && Session != null && Session.State != Simulation.SimState.Stopped) _followOffset += move;   // the follow camera keeps the view where it was panned to
            }
            else
            {
                _yaw -= d.X * 0.008;
                _pitch = Math.Max(-0.1, Math.Min(1.55, _pitch + d.Y * 0.006));
            }

            UpdateCamera();
        }

        /// <summary>[kamera-akis] The bench's pan: a drag begun where its pointer is, ended by <see cref="EndBenchPan"/>.</summary>
        internal void BeginBenchPan(Func<Point> cursor)
        {
            BenchCursor = cursor;
            _orbit = cursor();
            _pan = true;
        }

        internal void EndBenchPan()
        {
            BenchCursor = null;
            _orbit = null;
            _pan = false;
        }

        // ---------------------------------------------------------------- how evenly the view moves

        private List<(double Seconds, Point3D Eye)>? _panTrace;

        /// <summary>[kamera-akis] Starts recording where the camera is in each frame shown.</summary>
        internal void BeginPanTrace() => _panTrace = new List<(double, Point3D)>();

        private void PanTraceFrame(TimeSpan renderingTime)
        {
            _panTrace?.Add((renderingTime.TotalSeconds, _camera.Position));
        }

        /// <summary>
        /// [kamera-akis] How evenly the view moved over the frames recorded: the spread of its speed from frame to frame (%,
        /// 0 = every frame moved by its own time's share) and the share of frames that did not move while the pointer did;
        /// the frames where the sweep turns back are left out.
        /// </summary>
        internal string EndPanTrace()
        {
            var t = _panTrace;
            _panTrace = null;
            if (t == null || t.Count < 8) return "kaydırma düzgünlüğü ölçülmedi";
            var steps = new List<(double Speed, double Signed)>();
            for (int i = 1; i < t.Count; i++)
            {
                double dt = t[i].Seconds - t[i - 1].Seconds;
                if (dt <= 1e-6) continue;
                var v = t[i].Eye - t[i - 1].Eye;
                steps.Add((v.Length / dt, v.X + v.Y + v.Z));
            }

            var kept = new List<double>();
            int still = 0;
            for (int i = 1; i + 1 < steps.Count; i++)
            {
                // a turn of the sweep (or a frame beside one) is not a stall
                bool turn = Math.Sign(steps[i - 1].Signed) != Math.Sign(steps[i + 1].Signed) && steps[i - 1].Speed > 0 && steps[i + 1].Speed > 0;
                if (turn) continue;
                if (steps[i].Speed <= 1e-12) still++;
                kept.Add(steps[i].Speed);
            }

            if (kept.Count < 4) return "kaydırma düzgünlüğü ölçülmedi";
            double mean = kept.Average(), sd = Math.Sqrt(kept.Sum(x => (x - mean) * (x - mean)) / kept.Count);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "kaydırma düzgünlüğü: hız sapması %{0:0} · duran kare %{1:0} ({2} kare)",
                mean > 0 ? 100 * sd / mean : 0, 100.0 * still / kept.Count, kept.Count);
        }
    }
}
