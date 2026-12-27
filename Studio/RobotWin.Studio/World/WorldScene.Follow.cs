using System;
using System.Linq;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    public sealed partial class WorldScene
    {
        // [kamera-takip] The view following a part while the world runs (World/FollowCamera.cs): going with it, turning with
        // the way it goes, or standing and looking at it. What the mouse does to the view (orbit, pan, zoom) is kept.

        private readonly FollowCamera _followed = new FollowCamera();
        private double _followTime = double.NaN, _followYaw;

        /// <summary>[kamera-akis] The follow camera's offset from its part: a pan while it follows moves the view off the part and it stays so.</summary>
        private Vector3D _followOffset;

        private string? _followId;
        private FollowMode _followMode;

        public FollowMode FollowMode
        {
            get => _followMode;
            set
            {
                if (value == _followMode) return;
                _followMode = value;
                LetGoOfFollowed();
            }
        }

        /// <summary>The part the camera follows: the selected one; let go of, [takip-kalir] the one it was on; else the first of a mechanism, else the first that is not fixed in place.</summary>
        public string? FollowedId => Selected ?? (_followId is { } on && World?.Find(on) != null ? on : null)
            ?? World?.Objects.FirstOrDefault(o => !o.IsStatic && World.Joints.Any(j => j.ObjectA == o.Id || j.ObjectB == o.Id))?.Id ?? World?.Objects.FirstOrDefault(o => !o.IsStatic)?.Id;

        private void LetGoOfFollowed()
        {
            (_followOffset, _followId) = (new Vector3D(), null);
            _followed.Clear();
        }

        /// <summary>The view with its part, a frame on; <paramref name="wall"/>: the frame's time on the clock (s).</summary>
        private void FollowTarget(double wall)
        {
            var id = FollowedId;
            if (id == null || !_items.TryGetValue(id, out var it)) return;
            var at = it.Current.Transform(new Point3D(0, 0, 0));
            var place = new Vec3(at.X, at.Y, at.Z + 0.02);
            var turned = TurnOf(it.Current);
            double time = Session?.Drawn is { } drawn && !double.IsNaN(drawn.Time) ? drawn.Time : Session?.Time ?? double.NaN;
            if (!_followed.IsSet || !string.Equals(id, _followId, StringComparison.OrdinalIgnoreCase))
            {
                _followId = id;
                _followOffset = new Vector3D();   // [kamera-akis] another part followed: on it again
                _followed.Begin(place, turned, FollowCamera.HeadingOf(turned), new Vec3(_target.X, _target.Y, _target.Z), _followMode == FollowMode.Behind ? _yaw : null);
                _followYaw = _followed.Yaw;
            }
            else
            {
                _followed.Step(place, turned, time - _followTime, wall, 0.3 * _distance);
            }

            _followTime = time;
            LookAtFollowed();
        }

        private void LookAtFollowed()
        {
            var p = _followed.Place;
            if (_followMode == FollowMode.Look)
            {
                var eye = _target - new Vector3D(Math.Cos(_pitch) * Math.Cos(_yaw), Math.Cos(_pitch) * Math.Sin(_yaw), -Math.Sin(_pitch)) * _distance;
                _target = new Point3D(p.X, p.Y, p.Z);
                var way = _target - eye;
                _distance = Math.Max(0.05, way.Length);
                if (way.X * way.X + way.Y * way.Y > 1e-12) _yaw += FollowCamera.Wrap(Math.Atan2(way.Y, way.X) - _yaw);
                _pitch = Math.Max(-1.55, Math.Min(1.55, -Math.Asin(Math.Max(-1, Math.Min(1, way.Z / _distance)))));
            }
            else
            {
                if (_followMode == FollowMode.Behind) _yaw += _followed.Yaw - _followYaw;
                _target = new Point3D(p.X, p.Y, p.Z) + _followOffset;
            }

            _followYaw = _followed.Yaw;
            UpdateCamera();
        }

        /// <summary>
        /// [gif] The follow camera put on its part at once (a recorded frame): eased frame by frame, it was caught at a
        /// different point of its catch-up in each picture taken a tenth of a second apart, and a flying plane jumped back
        /// and forth between the guide's frames.
        /// </summary>
        public void SnapFollow()
        {
            if (!Follow) return;
            UpdateKinematics();
            if (_followMode == FollowMode.Behind)
            {
                FollowTarget(10);   // tracked by the drawn world's time, whatever the recording waited
                return;
            }

            PutOnFollowed();
        }

        private void PutOnFollowed()
        {
            if (FollowedId is not { } id || !_items.TryGetValue(id, out var it)) return;
            var at = it.Current.Transform(new Point3D(0, 0, 0));
            var turned = TurnOf(it.Current);
            _followId = id;
            _followed.Begin(new Vec3(at.X, at.Y, at.Z + 0.02), turned, FollowCamera.HeadingOf(turned));
            _followTime = Session?.Drawn is { } drawn ? drawn.Time : Session?.Time ?? double.NaN;
            LookAtFollowed();
        }

        private bool _followRan;

        /// <summary>
        /// [takip-geri] A run stopped puts its parts back where they began, and the view that went along goes back with its
        /// part: it stayed where the car had been driven to, on an empty floor.
        /// </summary>
        internal void FollowHome(bool runs)
        {
            bool stopped = _followRan && !runs;
            _followRan = runs && Follow;
            if (stopped && Follow && _followed.IsSet) PutOnFollowed();
            if (runs || !Follow || Selected is not { } picked || string.Equals(picked, _followId, StringComparison.OrdinalIgnoreCase)) return;
            LetGoOfFollowed();   // picked while the world stands: the one to go with, also once it is let go of
            _followId = picked;
        }

        /// <summary>A view saved while the camera follows: the part, the view's place from it and whether it turns with it.</summary>
        internal void KeepFollowed(WorldCameraView view)
        {
            if (!Follow || _followMode == FollowMode.Look || FollowedId is not { } id || !_items.TryGetValue(id, out var it)) return;
            var from = _camera.Position - it.Current.Transform(new Point3D(0, 0, 0));
            view.Follow = id;
            view.Offset = new[] { from.X, from.Y, from.Z };
            if (_followMode != FollowMode.Behind) return;
            view.Turn = true;
            view.TurnYaw = WorldCameraView.YawOf(TurnOf(it.Current));
        }

        /// <summary>Where a following view looks from now, for the view's camera (its target, distance and turn).</summary>
        internal (Point3D Target, double Distance, double Yaw, double Pitch) FollowedView(WorldCameraView view)
        {
            var saved = (new Point3D(view.Target[0], view.Target[1], view.Target[2]), view.Distance, view.Yaw, view.Pitch);
            if (view.Follow is not { } id || !_items.TryGetValue(id, out var it)) return saved;
            var at = it.Current.Transform(new Point3D(0, 0, 0));
            var from = view.OffsetFor(TurnOf(it.Current));
            double far = from.Length;
            if (far < 1e-6) return saved;
            return (at, far, Math.Atan2(-from.Y, -from.X), Math.Asin(Math.Max(-1, Math.Min(1, from.Z / far))));
        }

        /// <summary>A placement's orientation.</summary>
        internal static Quat TurnOf(Matrix3D m)
        {
            // a Matrix3D's rows are the axes of what it places
            double t = m.M11 + m.M22 + m.M33;
            var q = t > 0 ? new Quat(1 + t, m.M23 - m.M32, m.M31 - m.M13, m.M12 - m.M21)
                : m.M11 > m.M22 && m.M11 > m.M33 ? new Quat(m.M23 - m.M32, 1 + m.M11 - m.M22 - m.M33, m.M12 + m.M21, m.M31 + m.M13)
                : m.M22 > m.M33 ? new Quat(m.M31 - m.M13, m.M12 + m.M21, 1 + m.M22 - m.M11 - m.M33, m.M23 + m.M32)
                : new Quat(m.M12 - m.M21, m.M31 + m.M13, m.M23 + m.M32, 1 + m.M33 - m.M11 - m.M22);
            return q.Normalized();
        }
    }
}
