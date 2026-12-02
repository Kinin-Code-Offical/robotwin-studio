using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [fir-serit] The track brush: with it on, the left button drawn over the floor lays a line-following tape along the
    /// stroke (Sandbox/Sensing FloorTape.FromStroke smooths it); the right button still orbits, Esc puts the brush away.
    /// The stroke shows as it is drawn.
    /// </summary>
    public partial class WorldScene
    {
        private readonly ModelVisual3D _tapeOverlay = new ModelVisual3D();
        private List<double[]>? _tapeStroke;
        private bool _tapeBrush;

        /// <summary>The track brush is in the hand.</summary>
        public bool TapeBrushOn
        {
            get => _tapeBrush;
            set
            {
                if (value) OtherBrushesOff(tape: true);   // one brush at a time
                _tapeBrush = value;
                _tapeStroke = null;
                _tapeOverlay.Content = null;
                Cursor = value ? Cursors.Pen : null;
                UpdateHint();
            }
        }

        /// <summary>[fir-ortak] The track brush's tape width (m): [ and ] or Shift+wheel change it.</summary>
        public double TapeWidth { get; set; } = 0.019;

        /// <summary>[fir-ortak] A brush's setting changed from the keyboard or the wheel (the palette shows it again).</summary>
        public event Action? BrushChanged;

        /// <summary>A stroke drawn with the brush, as floor points [x, y] (m), in the order drawn.</summary>
        public event Action<List<double[]>>? TapeDrawn;

        private bool TapeMouseDown(MouseButtonEventArgs e, Point p)
        {
            if (!_tapeBrush || e.ChangedButton != MouseButton.Left) return false;
            if (PickGround(p) is { } g)
            {
                _tapeStroke = new List<double[]> { new[] { g.X, g.Y } };
                if (!_environment.Children.Contains(_tapeOverlay)) _environment.Children.Add(_tapeOverlay);
                CaptureMouse();
            }

            return true;
        }

        private bool TapeMouseMove(Point p)
        {
            if (_tapeStroke == null) return false;
            if (PickGround(p) is { } g)
            {
                var last = _tapeStroke[_tapeStroke.Count - 1];
                double dx = g.X - last[0], dy = g.Y - last[1];
                if (dx * dx + dy * dy >= 0.003 * 0.003)   // a point every 3 mm at least
                {
                    _tapeStroke.Add(new[] { g.X, g.Y });
                    ShowTapeStroke();
                }
            }

            return true;
        }

        private bool TapeMouseUp(MouseButtonEventArgs e)
        {
            if (_tapeStroke == null || e.ChangedButton != MouseButton.Left) return false;
            var stroke = _tapeStroke;
            _tapeStroke = null;
            _tapeOverlay.Content = null;
            ReleaseMouseCapture();
            if (stroke.Count >= 2) TapeDrawn?.Invoke(stroke);
            return true;
        }

        private void ShowTapeStroke()
        {
            if (_tapeStroke == null || _tapeStroke.Count < 2) return;
            var pts = new List<Point3D>(_tapeStroke.Count);
            foreach (var q in _tapeStroke) pts.Add(new Point3D(q[0], q[1], GroundZAt(q[0], q[1]) + 0.002));
            var ink = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x12)));
            _tapeOverlay.Content = new GeometryModel3D(Tube(pts, TapeWidth / 2, 6), ink);
        }
    }
}
