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

        /// <summary>
        /// [kamera-akis] Panning and orbiting move the camera once a frame, to where the pointer is when the frame is drawn.
        /// They moved it on every mouse event: a busy frame left the events to pile up, the next frame took two frames' worth,
        /// and the view stood still and jumped while the frame rate stayed high.
        /// </summary>
        private bool _cameraDragDue;

        /// <summary>[kamera-akis] The bench's pointer (a time-based sweep), read where the mouse's position would be.</summary>
        internal Func<Point>? BenchCursor { get; set; }

        /// <summary>[kamera-akis] The follow camera's offset from its part: a pan while it follows moves the view off the part and it stays so.</summary>
        private Vector3D _followOffset;

        private string? _followId;

        /// <summary>[kamera-akis] Moves the camera by what the pointer moved since the last frame (called at the start of each frame).</summary>
        private void CameraDragFrame()
        {
            if (_orbit is not { } from) return;
            if (BenchCursor == null && !_cameraDragDue) return;
            _cameraDragDue = false;
            var p = BenchCursor?.Invoke() ?? Mouse.GetPosition(this);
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
