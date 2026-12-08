using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RobotWin.Studio.Theme
{
    /// <summary>
    /// [kamera-akis] A camera drag (pan, orbit, zoom) applied once a frame, by what the pointer moved up to the moment the
    /// frame is drawn. Applied on every mouse event, a busy frame let the events pile up and the next took two frames'
    /// worth: the view stood still and jumped while the frame rate stayed high. The world view does the same in its own
    /// frame (World/WorldScene.CameraDrag.cs).
    /// </summary>
    internal sealed class FrameDrag
    {
        private readonly UIElement _owner;
        private readonly Action<Vector> _apply;
        private Point _last;
        private bool _due, _hooked;

        public FrameDrag(UIElement owner, Action<Vector> apply)
        {
            _owner = owner;
            _apply = apply;
        }

        /// <summary>The drag starts at this point (the owner's coordinates).</summary>
        public void Begin(Point at)
        {
            _last = at;
            _due = false;
            if (_hooked) return;
            CompositionTarget.Rendering += Frame;
            _hooked = true;
        }

        /// <summary>The pointer moved: the next frame takes it.</summary>
        public void Moved() => _due = true;

        /// <summary>The drag ends where the pointer was let go (its last move applied).</summary>
        public void End(Point? at)
        {
            if (at is { } p) Step(p);
            _due = false;
            if (!_hooked) return;
            CompositionTarget.Rendering -= Frame;
            _hooked = false;
        }

        private void Frame(object? sender, EventArgs e)
        {
            if (!_due) return;
            _due = false;
            Step(Mouse.GetPosition(_owner));
        }

        private void Step(Point p)
        {
            var d = p - _last;
            _last = p;
            if (d.X != 0 || d.Y != 0) _apply(d);
        }
    }
}
