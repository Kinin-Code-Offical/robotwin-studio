using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;
using RobotTwin.CoreSim.Sandbox.Sensing;
using V3 = RobotTwin.CoreSim.Mechanics.Vec3;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [isik] Handles the lights are set with in the view (docs/gelistirici/tasarim/dunya-duzenleme.md): the sun's, while its
    /// row is picked, dragged round the sky over where the view looks; a selected light's reach (a point light's circle, a
    /// spot's axis tip at its full reach) and a spot's cone and full-strength core by their rims. Small squares on the
    /// handles' 2D layer; a drag shows its value in the view's line and ends as one undoable edit.
    /// </summary>
    public sealed partial class WorldScene
    {
        private enum LightHandle
        {
            None,
            Sun,
            PointReach,
            SpotReach,
            SpotAngle,
            SpotInner
        }

        private readonly List<(Point3D At, LightHandle Kind)> _lightHandles = new List<(Point3D, LightHandle)>();
        private LightHandle _handleDrag;
        private string? _handleObject, _handleKey, _handleBefore;
        private double _handleValue;
        private bool _handleMoved;
        private V3? _sunHandle, _sunBefore;
        private (double El, double Az) _sunDrag;
        private Point _handleStart;

        private const double HandlePx = 4.5, HandleHitPx = 8;
        private static readonly Brush LightHandleFill = Frozen(new SolidColorBrush(Color.FromRgb(0x6E, 0x9B, 0xFF)));
        private static readonly Brush SunHandleFill = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xB8, 0x3B)));
        private static readonly Pen HandleEdge = Line(Color.FromRgb(0x10, 0x10, 0x12), 1, 0xFF);

        /// <summary>The way to the sun while its row is picked (a handle where it stands); null: no handle.</summary>
        public V3? SunHandle
        {
            get => _sunHandle;
            set
            {
                if (_handleDrag == LightHandle.Sun) return;   // its own drag moves it
                _sunHandle = value;
                RebuildOverlay();
            }
        }

        /// <summary>The sun dragged to (elevation, azimuth) in degrees: while it moves (false), and once on release (true).</summary>
        public event Action<double, double, bool>? SunDragged;

        /// <summary>A light's handle let go: (object id, its parameter, the new value).</summary>
        public event Action<string, string, double>? LightHandleCommitted;

        /// <summary>The sun's handle: on the sphere a fifth of the camera's distance round where it looks.</summary>
        private double SunRadius => Math.Max(0.05, _distance * 0.2);

        /// <summary>Refills the handles (with the overlay): the sun's, then the selected light's (World/WorldScene.LightGizmo.cs).</summary>
        private void CollectSunHandle()
        {
            _lightHandles.Clear();
            if (_sunHandle is not { } s) return;
            var at = _target + new Vector3D(s.X, s.Y, s.Z) * SunRadius;
            _lightHandles.Add((at, LightHandle.Sun));
            _selectionBoxes.Add((new[] { (at, _target) }, BoxRelated));   // from the sun to where the view looks
        }

        private void DrawLightHandles(DrawingContext dc)
        {
            foreach (var (at, kind) in _lightHandles)
            {
                var p = Project(at);
                if (!p.Visible) continue;
                double r = _handleDrag == kind ? HandlePx + 1.5 : HandlePx;
                var c = Snap(p.Screen);
                dc.DrawRectangle(kind == LightHandle.Sun ? SunHandleFill : LightHandleFill, HandleEdge, new Rect(c.X - r, c.Y - r, 2 * r, 2 * r));
            }
        }

        private LightHandle LightHandleAt(Point screen)
        {
            var best = LightHandle.None;
            double bestD = HandleHitPx;
            foreach (var (at, kind) in _lightHandles)
            {
                var p = Project(at);
                if (!p.Visible) continue;
                double d = (p.Screen - screen).Length;
                if (d <= bestD)
                {
                    bestD = d;
                    best = kind;
                }
            }

            return best;
        }

        private bool LightHandleDown(MouseButtonEventArgs e, Point p)
        {
            if (e.ChangedButton != MouseButton.Left || e.ClickCount > 1 || _lightHandles.Count == 0) return false;
            var kind = LightHandleAt(p);
            if (kind == LightHandle.None) return false;
            _handleDrag = kind;
            _handleObject = kind == LightHandle.Sun ? null : Selected;
            _handleKey = kind switch
            {
                LightHandle.PointReach or LightHandle.SpotReach => WorldLights.RangeKey,
                LightHandle.SpotAngle => WorldLights.AngleKey,
                LightHandle.SpotInner => WorldLights.InnerKey,
                _ => null
            };
            _handleBefore = _handleKey != null && World?.Find(_handleObject) is { } o && o.Parameters.TryGetValue(_handleKey, out var was) ? was : null;
            _handleMoved = false;
            _handleStart = p;
            _sunBefore = _sunHandle;
            CaptureMouse();
            RebuildOverlay();
            return true;
        }

        private bool LightHandleMove(Point p)
        {
            if (_handleDrag == LightHandle.None) return false;
            if (!_handleMoved && (p - _handleStart).Length < 2) return true;
            _handleMoved = true;
            if (_handleDrag == LightHandle.Sun)
            {
                var (o, d) = Ray(p);
                var c = _target;
                double r = SunRadius;
                // where the ray meets the sun's sphere (its near side); past it, the sphere's point nearest the ray
                var oc = o - c;
                double b = Vector3D.DotProduct(oc, d), disc = b * b - (oc.LengthSquared - r * r);
                var at = disc >= 0 ? o + d * Math.Max(0, -b - Math.Sqrt(disc)) : o + d * Math.Max(0, -b);
                var v = at - c;
                if (v.LengthSquared < 1e-12) return true;
                v.Normalize();
                double el = Math.Asin(Math.Max(0, Math.Min(1, v.Z))) * 180 / Math.PI;
                double az = (Math.Atan2(v.Y, v.X) * 180 / Math.PI + 360) % 360;
                _sunDrag = (Math.Round(el), Math.Round(az));
                double er = _sunDrag.El * Math.PI / 180, ar = _sunDrag.Az * Math.PI / 180;
                _sunHandle = new V3(Math.Cos(er) * Math.Cos(ar), Math.Cos(er) * Math.Sin(ar), Math.Sin(er));
                if (_sunLight != null) _sunLight.Direction = new Vector3D(-_sunHandle.Value.X, -_sunHandle.Value.Y, -_sunHandle.Value.Z);   // the view lit from there at once
                _hint.Text = string.Format(CultureInfo.CurrentCulture, "{0:0}° · {1:0}°", _sunDrag.El, _sunDrag.Az);
                SunDragged?.Invoke(_sunDrag.El, _sunDrag.Az, false);
                RebuildOverlay();
                return true;
            }

            if (World?.Find(_handleObject) is not { } obj || !_items.TryGetValue(obj.Id, out var it) || _handleKey == null) return true;
            var l = WorldLights.Read(obj);
            var m = ExplodedMatrix(obj.Id, it.Current);
            var light = m.Transform(new Point3D());
            var axis = m.Transform(new Vector3D(0, 0, -1));
            axis.Normalize();
            // the plane through the light that holds its axis and faces the camera most (a point light's: facing the camera)
            var view = ViewDir();
            var n = _handleDrag == LightHandle.PointReach ? view : view - axis * Vector3D.DotProduct(view, axis);
            if (n.LengthSquared < 1e-9) n = view;
            n.Normalize();
            if (PlaneHit(p, light, n) is not { } hit) return true;
            var rel = hit - light;
            double along = Vector3D.DotProduct(rel, axis), across = (rel - axis * along).Length;
            double value;
            string shown;
            switch (_handleDrag)
            {
                case LightHandle.PointReach:
                    value = Math.Round(Math.Max(0.05, rel.Length), 2);
                    shown = value.ToString("0.##", CultureInfo.CurrentCulture) + " m";
                    break;
                case LightHandle.SpotReach:
                    value = Math.Round(Math.Max(0.05, along), 2);
                    shown = value.ToString("0.##", CultureInfo.CurrentCulture) + " m";
                    break;
                case LightHandle.SpotAngle:
                    value = Math.Round(Math.Max(1, Math.Min(179, 2 * Math.Atan2(across, Math.Max(1e-6, along)) * 180 / Math.PI)));
                    shown = value.ToString("0", CultureInfo.CurrentCulture) + "°";
                    break;
                default:
                    double half = Math.Atan2(across, Math.Max(1e-6, along)) * 180 / Math.PI;
                    value = Math.Round(Math.Max(0, Math.Min(100, half / Math.Max(0.5, l.Angle / 2) * 100)));
                    shown = "%" + value.ToString("0", CultureInfo.CurrentCulture);
                    break;
            }

            _handleValue = value;
            obj.Parameters[_handleKey] = WorldLights.Text(value);   // drawn as it goes; the edit itself on release
            _hint.Text = shown;
            RebuildOverlay();
            return true;
        }

        private bool LightHandleUp()
        {
            if (_handleDrag == LightHandle.None) return false;
            EndLightHandle(true);
            return true;
        }

        /// <summary>A handle's drag ends: committed as one edit, or (the mouse taken away) put back as it was.</summary>
        private void EndLightHandle(bool commit)
        {
            var kind = _handleDrag;
            _handleDrag = LightHandle.None;
            if (IsMouseCaptured) ReleaseMouseCapture();
            _hint.Text = string.Empty;
            if (kind == LightHandle.Sun)
            {
                if (commit && _handleMoved) SunDragged?.Invoke(_sunDrag.El, _sunDrag.Az, true);
                else if (_sunBefore is { } back)
                {
                    // let go without a move, or the mouse taken away: the sun and the view's light where they were
                    _sunHandle = back;
                    if (_sunLight != null) _sunLight.Direction = new Vector3D(-back.X, -back.Y, -back.Z);
                }

                RebuildOverlay();
                return;
            }

            if (_handleKey != null && World?.Find(_handleObject) is { } o)
            {
                // the parameter back as it was, so the edit records the change (and its undo puts it back)
                if (_handleBefore != null) o.Parameters[_handleKey] = _handleBefore;
                else o.Parameters.Remove(_handleKey);
                if (commit && _handleMoved) LightHandleCommitted?.Invoke(o.Id, _handleKey, _handleValue);
            }

            RebuildOverlay();
        }
    }
}
