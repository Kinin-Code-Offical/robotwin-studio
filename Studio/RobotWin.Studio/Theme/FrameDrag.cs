using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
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
        private bool _hooked;

        public FrameDrag(UIElement owner, Action<Vector> apply)
        {
            _owner = owner;
            _apply = apply;
        }

        /// <summary>The drag starts at this point (the owner's coordinates).</summary>
        public void Begin(Point at)
        {
            _last = at;
            if (_hooked) return;
            CompositionTarget.Rendering += Frame;
            _hooked = true;
        }

        /// <summary>The drag ends where the pointer was let go (its last move applied).</summary>
        public void End(Point? at)
        {
            if (at is { } p) Step(p);
            if (!_hooked) return;
            CompositionTarget.Rendering -= Frame;
            _hooked = false;
        }

        private void Frame(object? sender, EventArgs e)
        {
            if (LivePointer.Held) Step(LivePointer.On(_owner));
        }

        private void Step(Point p)
        {
            var d = p - _last;
            _last = p;
            if (d.X != 0 || d.Y != 0) _apply(d);
        }
    }

    /// <summary>
    /// [kamera-akis] Where the pointer is now. <see cref="Mouse.GetPosition"/> tells where it was at the last mouse message WPF has taken in, and it takes
    /// them in after it has drawn: a view that followed that one, and only in the frames a message had come before, stood still in one frame and went
    /// twice as far in the next.
    /// </summary>
    internal static class LivePointer
    {
        public static Point On(UIElement e) =>
            GetCursorPos(out var p) && PresentationSource.FromVisual(e) != null ? e.PointFromScreen(new Point(p.X, p.Y)) : Mouse.GetPosition(e);

        /// <summary>Whether a button is down (a drag whose release went to another window follows nothing).</summary>
        public static bool Held => Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed || Mouse.MiddleButton == MouseButtonState.Pressed;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X, Y;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out NativePoint p);
    }

    /// <summary>
    /// [kamera-akis] The wheel's zoom, eased over a few frames instead of in one leap a notch: each notch adds to what is left to do, and every frame does
    /// its share of it by the time that has passed (half of it in 35 ms, whatever the frame rate).
    /// </summary>
    internal sealed class FrameZoom
    {
        private const double Half = 0.035;
        private readonly Action<double> _apply;
        private readonly Stopwatch _clock = new Stopwatch();
        private double _left;
        private bool _hooked;

        /// <param name="apply">Takes the factor the distance is to be multiplied by now (under 1: nearer).</param>
        public FrameZoom(Action<double> apply) => _apply = apply;

        public void Add(double factor)
        {
            _left += Math.Log(factor);
            if (_hooked) return;
            _clock.Restart();
            CompositionTarget.Rendering += Frame;
            _hooked = true;
        }

        private void Frame(object? sender, EventArgs e)
        {
            double share = 1 - Math.Pow(0.5, _clock.Elapsed.TotalSeconds / Half);
            _clock.Restart();
            double now = Math.Abs(_left) < 0.002 ? _left : _left * share;
            _left -= now;
            if (now != 0) _apply(Math.Exp(now));
            if (_left != 0) return;
            CompositionTarget.Rendering -= Frame;
            _hooked = false;
        }
    }
}
