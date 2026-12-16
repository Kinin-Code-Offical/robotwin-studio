using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-deger] The sample tool, as the reference study found it (Blender's Sample, ParaView's probe): with it on, a click
    /// on the replay leaves a pin on that point of the part, and the pin's label gives the point's value in every frame:
    /// the von Mises stress interpolated in the surface triangle under it in the stress view, the temperature at that point
    /// in the thermal camera, and the speed of that material point otherwise. The pin moves with its part; a right click on
    /// its label takes it away; the pins stay through a new render and a change of slot (Analysis/RenderWindow.Slots.cs).
    /// </summary>
    public sealed partial class RenderWindow
    {
        private const int MaxPins = 12;

        private sealed class Pin
        {
            public string ObjectId = string.Empty;
            public Vec3 Local;                    // in the part's recorded frame
            public StressResult? Stress;          // on a stress mesh: its surface triangle's nodes and weights
            public int FlexPiece = -1;            // [r-esnek-igne] on a flexible body's piece: its index (channel flexs/<id>/<k>)
            public GeometryModel3D? PieceModel;    // the piece's model and the point in it, so the pin bends with the piece
            public Point3D PieceLocal;
            public int A, B, C;
            public double Wa, Wb, Wc;
            public Vec3 World;
            public bool Shown;
            public readonly Ellipse Dot = new Ellipse { Width = 7, Height = 7, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1, IsHitTestVisible = false };
            public readonly TextBlock Text = new TextBlock { Foreground = Brushes.White, FontSize = 12 };
            public Border Label = null!;
        }

        private readonly List<Pin> _pins = new List<Pin>();
        private readonly Canvas _pinLayer = new Canvas { ClipToBounds = true };
        private readonly CheckBox _sample = new CheckBox { IsChecked = false, ToolTip = "Örnek" };
        private readonly Dictionary<GeometryModel3D, StressResult> _stressModels = new Dictionary<GeometryModel3D, StressResult>();
        private Point _pressAt;
        private bool _pinsFollowCamera;

        /// <summary>Puts the pins' layer over the view and lets a click (not a drag: that turns the view) place one.</summary>
        private void AttachPins(Grid view)
        {
            view.Children.Add(_pinLayer);
            view.PreviewMouseLeftButtonDown += (_, e) => _pressAt = e.GetPosition(_scene.View3D);
            view.PreviewMouseLeftButtonUp += (_, e) =>
            {
                var at = e.GetPosition(_scene.View3D);
                if (_sample.IsChecked != true || (at - _pressAt).Length > 4 || e.OriginalSource is DependencyObject d && IsPinLabel(d)) return;
                AddPin(at);
            };
            _sample.Unchecked += (_, _) => { };   // the pins stay: the tool only places new ones
        }

        private bool IsPinLabel(DependencyObject d)
        {
            for (var x = d; x != null; x = VisualTreeHelper.GetParent(x))
                if (x == _pinLayer) return true;
            return false;
        }

        private void AddPin(Point at)
        {
            if (_result == null || _result.Channels.Count == 0) return;
            int i = _playback.Index;
            Pin? pin = null;
            if (_scene.PlaybackHitAt(at) is { } h && _stressModels.TryGetValue(h.Model, out var st) && AnalysisRun.RecordedPose(_result.Channels, st.ObjectId, i) is { } sp)
            {
                var world = new Vec3(h.World.X, h.World.Y, h.World.Z);
                pin = new Pin
                {
                    ObjectId = st.ObjectId, Local = sp.Orientation.InverseRotate(world - sp.Position), Stress = st,
                    A = h.A, B = h.B, C = h.C, Wa = h.Wa, Wb = h.Wb, Wc = h.Wc
                };
                if (h.A >= st.NodeCount || h.B >= st.NodeCount || h.C >= st.NodeCount)
                {
                    // a beam's drawn tube is not its nodes: the node nearest the point, in the part's frame
                    int best = 0;
                    double near = double.MaxValue;
                    for (int n = 0; n < st.NodeCount; n++)
                    {
                        double dd = (st.BodyOffset + st.BodyTurn.Rotate(st.Node(n)) - pin.Local).Length;
                        if (dd < near)
                        {
                            near = dd;
                            best = n;
                        }
                    }

                    pin.A = pin.B = pin.C = best;
                    pin.Wa = 1;
                    pin.Wb = pin.Wc = 0;
                }
            }
            else if (_scene.ModelAt(at) is { } m && _scene.FlexPieceOf(m.Model) is { } fp && AnalysisRun.RecordedPose(_result.Channels, fp.ObjectId, i) is { } fpose)
            {
                // [r-esnek-igne] a flexible body's piece: its own stress channel; the point kept in the piece's own frame (the hit
                // is in the body's frame, where the pieces are placed), so the pin rides the piece as the body bends
                var piece = (GeometryModel3D)m.Model;
                var toPiece = piece.Transform?.Value ?? Matrix3D.Identity;
                if (toPiece.HasInverse) toPiece.Invert();
                pin = new Pin { ObjectId = fp.ObjectId, Local = new Vec3(m.World.X, m.World.Y, m.World.Z), FlexPiece = fp.Piece, PieceModel = piece, PieceLocal = toPiece.Transform(m.World) };
            }
            else if (_scene.SurfacePointAt(at) is { } s)
            {
                pin = new Pin { ObjectId = s.ObjectId, Local = new Vec3(s.Local.X, s.Local.Y, s.Local.Z) };
            }

            if (pin == null) return;
            if (_pins.Count >= MaxPins) RemovePin(_pins[0]);
            pin.Label = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x10, 0x10, 0x14)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x62)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 2, 6, 2), Child = pin.Text,
                Cursor = Cursors.Arrow, ToolTip = Shell.Lang.T("Sağ tık: iğneyi kaldır")
            };
            pin.Label.MouseRightButtonUp += (_, e) =>
            {
                RemovePin(pin);
                e.Handled = true;
            };
            _pinLayer.Children.Add(pin.Dot);
            _pinLayer.Children.Add(pin.Label);
            _pins.Add(pin);
            FollowCamera(true);
            UpdatePins(i, _t);
        }

        /// <summary>A pin at a point of the view given as fractions of its width and height (snapshots, scripts).</summary>
        public void PinAt(double fx, double fy) =>
            Dispatcher.BeginInvoke(new Action(() => AddPin(new Point(fx * _scene.View3D.ActualWidth, fy * _scene.View3D.ActualHeight))), System.Windows.Threading.DispatcherPriority.Background);

        private void RemovePin(Pin pin)
        {
            _pins.Remove(pin);
            _pinLayer.Children.Remove(pin.Dot);
            _pinLayer.Children.Remove(pin.Label);
            if (_pins.Count == 0 && _hotPins.Count == 0) FollowCamera(false);
        }

        /// <summary>While pins are up their labels follow the view as it turns, pans or zooms.</summary>
        private void FollowCamera(bool on)
        {
            if (on == _pinsFollowCamera) return;
            _pinsFollowCamera = on;
            if (on) CompositionTarget.Rendering += PlacePins;
            else CompositionTarget.Rendering -= PlacePins;
        }

        private void PlacePins(object? sender, EventArgs e)
        {
            if (!IsVisible) return;
            foreach (var p in _pins.Concat(_hotPins))
            {
                var (screen, visible) = p.Shown ? _scene.ToScreen(new Point3D(p.World.X, p.World.Y, p.World.Z)) : (default, false);
                var show = visible ? Visibility.Visible : Visibility.Collapsed;
                p.Dot.Visibility = show;
                p.Label.Visibility = show;
                if (!visible) continue;
                Canvas.SetLeft(p.Dot, screen.X - 3.5);
                Canvas.SetTop(p.Dot, screen.Y - 3.5);
                Canvas.SetLeft(p.Label, screen.X + 8);
                Canvas.SetTop(p.Label, screen.Y - 22);
            }
        }

        /// <summary>Each pin's point and value at frame <paramref name="i"/> (replay time <paramref name="t"/>).</summary>
        private void UpdatePins(int i, double t)
        {
            if (_result == null || _pins.Count == 0) return;
            var store = _result.Channels;
            double t0 = store.Time(0);
            foreach (var p in _pins)
            {
                var pose = AnalysisRun.RecordedPose(store, p.ObjectId, i);
                p.Shown = pose != null;
                if (pose is not { } here) continue;
                if (p.PieceModel != null)
                {
                    var inBody = (p.PieceModel.Transform?.Value ?? Matrix3D.Identity).Transform(p.PieceLocal);
                    p.Local = new Vec3(inBody.X, inBody.Y, inBody.Z);   // where the bent piece has it now, in the body's frame
                }

                p.World = here.Position + here.Orientation.Rotate(p.Local);
                // [parca-gerilme] on a piece of a broken or bent part: where that piece's surface is drawn now
                if (p.Stress is { } of && _result.PieceStress.Exists(x => ReferenceEquals(x.Stress, of)))
                    foreach (var (model, st) in _stressModels)
                        if (ReferenceEquals(st, of) && model.Geometry is MeshGeometry3D m && Math.Max(p.A, Math.Max(p.B, p.C)) < m.Positions.Count)
                            p.World = V(m.Positions[p.A]) * p.Wa + V(m.Positions[p.B]) * p.Wb + V(m.Positions[p.C]) * p.Wc;
                string name = _world.Find(p.ObjectId)?.Name ?? p.ObjectId;
                p.Text.Text = name + ": " + PinValue(p, i, t + t0, store);
            }

            PlacePins(null, EventArgs.Empty);
        }

        private string PinValue(Pin p, int i, double time, RobotTwin.CoreSim.Analysis.Recording.ChannelStore store)
        {
            var inv = CultureInfo.InvariantCulture;
            if (_mode.SelectedIndex == 0 && p.Stress is { } st && st.Frames.Count > 0)
            {
                if (_vibration.SelectedIndex == 1 && FatigueField(st) is { } field)   // [r-cesit-2] the damage there
                {
                    double d = Interpolate(field.Damage, p, st.NodeCount);
                    if (double.IsFinite(d)) return "D " + d.ToString("0.##E+0", inv) + " (" + Shell.Lang.T("yorulma hasarı") + ")";
                }

                int modeIx = _vibration.SelectedIndex - 2;
                var f = modeIx >= 0 && st.Modal != null && st.Modal.Shapes.Count > modeIx ? ModeFrame(st.Modal.Shapes[modeIx], st.NodeCount, time) : st.Frames.OrderBy(x => Math.Abs(x.Time - time)).First();
                double v = Interpolate(f.VonMises, p, st.NodeCount);
                if (double.IsFinite(v)) return modeIx >= 0 ? (v * 100).ToString("0", inv) + " % (" + Shell.Lang.T("kip genliği") + ")" : "σ " + StressText(v);
            }

            if (_mode.SelectedIndex == 0 && p.FlexPiece >= 0 && store.Find($"flexs/{p.ObjectId}/{p.FlexPiece}") is { } flex && i < flex.Count && double.IsFinite(flex[i]))
                return "σ " + StressText(flex[i] * 1e6) + " (" + Shell.Lang.T("esnek parça") + " " + (p.FlexPiece + 1) + ")";   // the channel is in MPa

            if (_mode.SelectedIndex == 3 && SurfaceTemperature(p.ObjectId, new Point3D(p.Local.X, p.Local.Y, p.Local.Z)) is double temp)
                return temp.ToString("0.0", inv) + " °C";

            // The speed of that material point: where it is now against where it was a frame before (or will be a frame after).
            int j = i > 0 ? i - 1 : Math.Min(i + 1, store.Count - 1);
            if (j != i && AnalysisRun.RecordedPose(store, p.ObjectId, j) is { } other)
            {
                var there = other.Position + other.Orientation.Rotate(p.Local);
                double dt = Math.Abs(store.Time(i) - store.Time(j));
                if (dt > 0) return ((p.World - there).Length / dt).ToString("0.###", inv) + " m/s";
            }

            return "—";
        }

        /// <summary>A surface value at the pin: its triangle's three nodes by their weights (the nearest node off a node mesh).</summary>
        private static double Interpolate(float[] values, Pin p, int nodes)
        {
            if (p.A < nodes && p.B < nodes && p.C < nodes && p.C < values.Length && p.A < values.Length && p.B < values.Length)
                return p.Wa * values[p.A] + p.Wb * values[p.B] + p.Wc * values[p.C];
            int n = p.Wa >= p.Wb && p.Wa >= p.Wc ? p.A : p.Wb >= p.Wc ? p.B : p.C;
            return n < values.Length && n < nodes ? values[n] : double.NaN;
        }
    }
}
