using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [fir-sivi] The liquid brush: a click on a container (a cup: an upright cylinder with a wall and a bottom) fills it to
    /// its level; a drag on the floor or on a part's top pours a layer of liquid over the rectangle dragged (it spreads
    /// as it would). [fir-isi] The heat brush: a circle dragged over objects gives them a starting temperature (with Ctrl,
    /// takes it away: they start at the room's). [ ] and Shift+wheel size the heat circle as they size the other brushes;
    /// Esc or a right-click puts either away. One brush at a time. The page makes the liquid and sets the temperatures.
    /// </summary>
    public sealed partial class WorldScene
    {
        private bool _liquidBrush;
        private bool _heatBrush;
        private bool _heatDown;
        private bool _heatRemove;
        private Point3D? _pourStart;
        private Point3D _pourEnd;
        private readonly ModelVisual3D _pourOverlay = new ModelVisual3D();
        private readonly List<string> _heatStroke = new List<string>();
        private Ellipse? _heatCircle;

        /// <summary>The heat brush's radius on screen (px).</summary>
        public double HeatBrushRadius { get; set; } = 40;

        /// <summary>What the heat brush paints, as the hint says it ("80 °C", "10 W", "50 °C termostat").</summary>
        public string HeatBrushText { get; set; } = "80 °C";

        /// <summary>The liquid brush's mode as the hint says it (empty: filling and pouring).</summary>
        public string LiquidBrushText { get; set; } = string.Empty;

        /// <summary>The temperature the heat brush paints (°C).</summary>
        public double HeatBrushC { get; set; } = 80;

        /// <summary>How deep the liquid brush pours a layer (m).</summary>
        public double PourDepth { get; set; } = 0.01;

        /// <summary>How full the liquid brush fills a container (0–1 of its inside).</summary>
        public double FillLevel { get; set; } = 0.6;

        /// <summary>A container was clicked with the liquid brush (its id).</summary>
        public event Action<string>? LiquidFillRequested;

        /// <summary>A rectangle was dragged with the liquid brush: x0, y0, x1, y1 and the surface's height (m).</summary>
        public event Action<double, double, double, double, double>? LiquidPourRequested;

        /// <summary>A stroke of the heat brush: the objects it passed over, and whether to take their temperature away (Ctrl).</summary>
        public event Action<IReadOnlyList<string>, bool>? HeatPainted;

        public bool LiquidBrushOn
        {
            get => _liquidBrush;
            set
            {
                if (value) OtherBrushesOff(liquid: true);
                _liquidBrush = value;
                _pourStart = null;
                _pourOverlay.Content = null;
                Cursor = value ? Cursors.Cross : _heatBrush ? Cursor : null;
                UpdateHint();
            }
        }

        public bool HeatBrushOn
        {
            get => _heatBrush;
            set
            {
                if (value) OtherBrushesOff(heat: true);
                _heatBrush = value;
                _heatDown = false;
                if (_heatCircle == null)
                {
                    _heatCircle = new Ellipse
                    {
                        StrokeThickness = 1, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                        Stroke = new SolidColorBrush(Color.FromRgb(0xF0, 0x6A, 0x3C)), Fill = new SolidColorBrush(Color.FromArgb(0x1C, 0xF0, 0x6A, 0x3C)),
                    };
                    Children.Add(_heatCircle);
                }

                _heatCircle.Visibility = value && IsMouseOver ? Visibility.Visible : Visibility.Collapsed;
                if (value) PlaceHeatCircle(Mouse.GetPosition(this));
                Cursor = value ? Cursors.Cross : _liquidBrush ? Cursor : null;
                UpdateHint();
            }
        }

        /// <summary>One brush in the hand: taking one puts the others away.</summary>
        private void OtherBrushesOff(bool liquid = false, bool heat = false, bool tape = false, bool select = false)
        {
            if (!liquid && _liquidBrush) LiquidBrushOn = false;
            if (!heat && _heatBrush) HeatBrushOn = false;
            if (!tape && _tapeBrush) TapeBrushOn = false;
            if (!select && _selectBrush) SelectBrushOn = false;
        }

        private void PlaceHeatCircle(Point p)
        {
            if (_heatCircle == null) return;
            double r = HeatBrushRadius;
            _heatCircle.Width = _heatCircle.Height = 2 * r;
            _heatCircle.Margin = new Thickness(p.X - r, p.Y - r, 0, 0);
            if (_heatBrush) _heatCircle.Visibility = Visibility.Visible;
        }

        /// <summary>A cup the liquid brush fills: an upright cylinder with a wall and a closed bottom.</summary>
        public static bool IsContainer(RobotTwin.CoreSim.Sandbox.WorldObject o) =>
            o.Kind == RobotTwin.CoreSim.Sandbox.WorldObjectKind.Body && o.Shape is "cylinder" or "cylinder-z"
            && !RobotTwin.CoreSim.Sandbox.WorldPhysics.IsLiquid(o)
            && RobotTwin.CoreSim.Sandbox.WorldPhysics.TubeWall(o) > 0 && RobotTwin.CoreSim.Sandbox.WorldPhysics.TubeBottom(o) > 0
            && Math.Abs(o.Pose.Roll) < 1 && Math.Abs(o.Pose.Pitch) < 1;

        private bool PaintBrushDown(MouseButtonEventArgs e, Point p)
        {
            if (!_liquidBrush && !_heatBrush) return false;
            if (e.ChangedButton == MouseButton.Right)
            {
                LiquidBrushOn = false;
                HeatBrushOn = false;
                return true;
            }

            if (e.ChangedButton != MouseButton.Left) return false;
            if (_heatBrush)
            {
                _heatDown = true;
                _heatRemove = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
                _heatStroke.Clear();
                CaptureMouse();
                PaintHeat(p);
                return true;
            }

            var (id, _) = Pick(p);
            if (id != null && World?.Find(id) is { } o && IsContainer(o))
            {
                LiquidFillRequested?.Invoke(o.Id);
                return true;
            }

            var hit = RayHitExcept(p, new HashSet<string>(StringComparer.OrdinalIgnoreCase)) ?? PickGround(p);
            if (hit is { } at)
            {
                _pourStart = at;
                _pourEnd = at;
                if (!_environment.Children.Contains(_pourOverlay)) _environment.Children.Add(_pourOverlay);
                CaptureMouse();
                ShowPour();
            }

            return true;
        }

        private bool PaintBrushMove(Point p)
        {
            if (_heatBrush)
            {
                PlaceHeatCircle(p);
                if (_heatDown) PaintHeat(p);
                return _heatDown;
            }

            if (_pourStart is not { } start) return false;
            if (OnPlane(p, start.Z) is { } at)
            {
                _pourEnd = at;
                ShowPour();
            }

            return true;
        }

        private bool PaintBrushUp(MouseButtonEventArgs e)
        {
            if (_heatDown)
            {
                _heatDown = false;
                ReleaseMouseCapture();
                if (_heatStroke.Count > 0) HeatPainted?.Invoke(_heatStroke.ToList(), _heatRemove);
                return true;
            }

            if (_pourStart is not { } a || e.ChangedButton != MouseButton.Left) return false;
            _pourStart = null;
            _pourOverlay.Content = null;
            ReleaseMouseCapture();
            var b = _pourEnd;
            double x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
            if (x1 - x0 < 0.005 && y1 - y0 < 0.005)
            {
                // a click, not a drag: a 10 cm square round it
                x0 = a.X - 0.05;
                x1 = a.X + 0.05;
                y0 = a.Y - 0.05;
                y1 = a.Y + 0.05;
            }

            LiquidPourRequested?.Invoke(x0, y0, Math.Max(x1, x0 + 0.005), Math.Max(y1, y0 + 0.005), a.Z);
            return true;
        }

        /// <summary>The objects under the circle join the stroke, shown as selected while it is painted.</summary>
        private void PaintHeat(Point p)
        {
            bool grew = false;
            foreach (var id in ObjectsWithin(p, HeatBrushRadius))
            {
                if (_heatStroke.Contains(id, StringComparer.OrdinalIgnoreCase)) continue;
                _heatStroke.Add(id);
                grew = true;
            }

            if (grew) SelectMany(_heatStroke.ToList());
        }

        /// <summary>The layer being dragged: a sheet of the liquid's blue at the depth it will have.</summary>
        private void ShowPour()
        {
            if (_pourStart is not { } a) return;
            var b = _pourEnd;
            double x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y), z = a.Z + PourDepth;
            var mesh = new MeshGeometry3D
            {
                Positions = new Point3DCollection { new Point3D(x0, y0, z), new Point3D(x1, y0, z), new Point3D(x1, y1, z), new Point3D(x0, y1, z) },
                TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 },
            };
            var look = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0x90, 0x3C, 0x8C, 0xE6)));
            _pourOverlay.Content = new GeometryModel3D(mesh, look) { BackMaterial = look };
        }
    }
}
