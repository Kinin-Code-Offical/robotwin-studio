using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [thermal] Temperature mode as a thermal camera: every part's own 3D model is coloured point by
    /// point — a board by its computed heat map, a lumped part by its recorded temperature — in the
    /// iron palette, on one fixed scale for the whole render. Hovering a part shows the temperature at
    /// that exact point.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly TextBlock _hover = new TextBlock { Foreground = Brushes.White, FontSize = 12.5, Margin = new Thickness(7, 4, 7, 4) };
        private Border? _hoverBox;
        private int _thermalFrame;
        private double _thermalTime;

        private void AttachThermalHover(Grid view)
        {
            _hoverBox = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x10, 0x10, 0x14)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x32, 0x32, 0x37)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = _hover,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Visibility = Visibility.Collapsed
            };
            view.Children.Add(_hoverBox);
            view.MouseMove += (_, e) => ShowHoverTemperature(e.GetPosition(_scene.View3D), e.GetPosition(view));
            view.MouseLeave += (_, _) => _hoverBox.Visibility = Visibility.Collapsed;
        }

        private void ShowHoverTemperature(Point inView, Point inGrid)
        {
            if (_hoverBox == null) return;
            if (_mode.SelectedIndex != 3 || _result == null || !_scene.ThermalCamera || _scene.SurfacePointAt(inView) is not { } hit ||
                SurfaceTemperature(hit.ObjectId, hit.Local) is not double t)
            {
                _hoverBox.Visibility = Visibility.Collapsed;
                return;
            }

            var o = _world.Find(hit.ObjectId);
            bool map = _result.Thermal.Any(th => string.Equals(th.ObjectId, hit.ObjectId, StringComparison.OrdinalIgnoreCase) && th.Frames.Count > 0);
            _hover.Text = $"{o?.Name ?? hit.ObjectId}: {t:0.0} °C" + (map ? $"  ({hit.Local.X * 1000:0}, {hit.Local.Y * 1000:0}) mm" : "  (parçanın sıcaklığı)");
            _hoverBox.Margin = new Thickness(inGrid.X + 16, inGrid.Y + 12, 0, 0);
            _hoverBox.Visibility = Visibility.Visible;
        }

        /// <summary>
        /// Temperature at a point of an object (its frame) at the shown time: bilinear in the object's
        /// thermal grid when it has one (centred on its body), else its recorded lumped temperature.
        /// </summary>
        private double? SurfaceTemperature(string id, Point3D p)
        {
            if (_result == null) return null;
            var th = _result.Thermal.FirstOrDefault(x => string.Equals(x.ObjectId, id, StringComparison.OrdinalIgnoreCase) && x.Frames.Count > 0);
            if (th != null)
            {
                int f = 0;
                for (int k = 0; k < th.Times.Count; k++)
                    if (th.Times[k] <= _thermalTime + 1e-9) f = k;
                var field = th.Frames[Math.Min(f, th.Frames.Count - 1)];
                var b = th.BodyTurn.InverseRotate(new Vec3(p.X, p.Y, p.Z) - th.BodyOffset);   // into the grid's body frame
                double gx = (b.X + th.Nx * th.Dx / 2) / th.Dx - 0.5;
                double gy = (b.Y + th.Ny * th.Dy / 2) / th.Dy - 0.5;
                int kz = th.Nz <= 1 ? 0 : Math.Clamp((int)Math.Floor((b.Z + th.Nz * th.Dz / 2) / th.Dz), 0, th.Nz - 1);
                gx = Math.Clamp(gx, 0, th.Nx - 1);
                gy = Math.Clamp(gy, 0, th.Ny - 1);
                int i0 = (int)Math.Floor(gx), j0 = (int)Math.Floor(gy), i1 = Math.Min(i0 + 1, th.Nx - 1), j1 = Math.Min(j0 + 1, th.Ny - 1);
                double fx = gx - i0, fy = gy - j0;
                double V(int i, int j) => field[(kz * th.Ny + j) * th.Nx + i];
                double v = (V(i0, j0) * (1 - fx) + V(i1, j0) * fx) * (1 - fy) + (V(i0, j1) * (1 - fx) + V(i1, j1) * fx) * fy;
                if (double.IsFinite(v)) return v;
            }

            // [e-render-fizik] the part's own temperature field as the run had it, between its cells
            var heat = _result.HeatFields.FirstOrDefault(x => string.Equals(x.ObjectId, id, StringComparison.OrdinalIgnoreCase) && x.Frames.Count > 0);
            if (heat != null && heat.At(new Vec3(p.X, p.Y, p.Z), _thermalTime) is var at && double.IsFinite(at)) return at;

            if ((_result.Channels.Find("liquid/" + id + "/temp") ?? _result.Channels.Find("pose/" + id + "/temp")) is { } c && _thermalFrame < c.Count && double.IsFinite(c[_thermalFrame])) return c[_thermalFrame];   // [render] a liquid by its own
            return null;
        }

        private readonly List<Pin> _hotPins = new List<Pin>();
        private const int MaxHotSpots = 8;

        /// <summary>
        /// [r-isi-2] In the thermal camera, each warm part's hottest point with its temperature, as a thermal camera marks
        /// its hot spots: a board's or a part's hottest cell at this moment (a lumped part: the middle of its top), for the
        /// eight hottest parts half a degree or more over the room. The labels ride the parts as the view turns.
        /// </summary>
        private void HotSpots(bool on, int i)
        {
            foreach (var p in _hotPins)
            {
                _pinLayer.Children.Remove(p.Dot);
                _pinLayer.Children.Remove(p.Label);
            }

            _hotPins.Clear();
            if (!on || _result == null)
            {
                if (_pins.Count == 0) FollowCamera(false);
                return;
            }

            var store = _result.Channels;
            double ambient = _world.Environment.AmbientC;
            var spots = new List<(RobotTwin.CoreSim.Sandbox.WorldObject O, Vec3 Local, double C)>();
            foreach (var o in _world.Objects)
            {
                (Vec3 Local, double C)? best = null;
                var th = _result.Thermal.FirstOrDefault(x => string.Equals(x.ObjectId, o.Id, StringComparison.OrdinalIgnoreCase) && x.Frames.Count > 0);
                var hf = _result.HeatFields.FirstOrDefault(x => string.Equals(x.ObjectId, o.Id, StringComparison.OrdinalIgnoreCase) && x.Frames.Count > 0);
                if (th != null)
                {
                    int f = 0;
                    for (int k = 0; k < th.Times.Count; k++)
                        if (th.Times[k] <= _thermalTime + 1e-9) f = k;
                    var field = th.Frames[Math.Min(f, th.Frames.Count - 1)];
                    int top = -1;
                    for (int c = 0; c < field.Length; c++)
                        if (double.IsFinite(field[c]) && (top < 0 || field[c] > field[top])) top = c;
                    if (top >= 0)
                    {
                        int ix = top % th.Nx, iy = top / th.Nx % th.Ny, iz = top / (th.Nx * th.Ny);
                        var b = new Vec3((ix + 0.5) * th.Dx - th.Nx * th.Dx / 2, (iy + 0.5) * th.Dy - th.Ny * th.Dy / 2, th.Nz <= 1 ? 0 : (iz + 0.5) * th.Dz - th.Nz * th.Dz / 2);
                        best = (th.BodyOffset + th.BodyTurn.Rotate(b), field[top]);
                    }
                }
                else if (hf != null)
                {
                    int f = 0;
                    for (int k = 0; k < hf.Times.Count; k++)
                        if (hf.Times[k] <= _thermalTime + 1e-9) f = k;
                    var cells = hf.Frames[Math.Min(f, hf.Frames.Count - 1)];
                    int top = -1;
                    for (int c = 0; c < cells.Length; c++)
                        if (float.IsFinite(cells[c]) && (top < 0 || cells[c] > cells[top])) top = c;
                    if (top >= 0) best = (hf.CentreInObject(top), cells[top]);
                }
                else if (store.Find("pose/" + o.Id + "/temp") is { } tc && i < tc.Count && double.IsFinite(tc[i]))
                {
                    best = (new Vec3(0, 0, o.Shape is "sphere" or "wheel" ? o.SizeX : o.SizeZ), tc[i]);
                }

                if (best is { } hot && hot.C >= ambient + 0.5) spots.Add((o, hot.Local, hot.C));
            }

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var (o, local, c) in spots.OrderByDescending(x => x.C).Take(MaxHotSpots))
            {
                var pin = new Pin { ObjectId = o.Id, Local = local };
                pin.Dot.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x1F));
                pin.Text.Text = o.Name + "  max " + c.ToString("0.0", inv) + " °C";
                pin.Label = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x10, 0x10, 0x14)), BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x1F)),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 2, 6, 2), Child = pin.Text, IsHitTestVisible = false,
                };
                if (AnalysisRun.RecordedPose(store, o.Id, i) is { } pose)
                {
                    pin.World = pose.Position + pose.Orientation.Rotate(local);
                    pin.Shown = true;
                }

                _pinLayer.Children.Add(pin.Dot);
                _pinLayer.Children.Add(pin.Label);
                _hotPins.Add(pin);
            }

            if (_hotPins.Count > 0) FollowCamera(true);
            else if (_pins.Count == 0) FollowCamera(false);
            PlacePins(null, EventArgs.Empty);
        }

        private void ThermalCamera(bool on, int i, double t, StringBuilder legend)
        {
            if (!on || _result == null)
            {
                _scene.SetThermalCamera(null, 0, 0);
                HotSpots(false, i);
                return;
            }

            _thermalFrame = i;
            _thermalTime = t;
            // One fixed scale for the whole render, as a camera with a locked range: colours compare across time.
            double low = _world.Environment.AmbientC, high = low + 1;
            foreach (var o in _world.Objects)
                if (_result.Channels.Find("pose/" + o.Id + "/temp") is { } c)
                    high = Math.Max(high, c.ToArray().Where(double.IsFinite).DefaultIfEmpty(low).Max());
            foreach (var th in _result.Thermal)
                if (double.IsFinite(th.PeakTemperature)) high = Math.Max(high, th.PeakTemperature);
            high = Math.Max(high, RenderColourModes.ScaleFor(RenderColourMode.Temperature, _result).High);   // [render] the liquids too

            // [r-alanlar] the run's, this frame's or the fixed range; log; the threshold (under it: the part's own colour)
            double runLow = low, runHigh = high, frameHigh = low;
            foreach (var o in _world.Objects)
                if (_result.Channels.Find("pose/" + o.Id + "/temp") is { } fc && i < fc.Count && double.IsFinite(fc[i])) frameHigh = Math.Max(frameHigh, fc[i]);
            bool fixedRange;
            (low, high, fixedRange) = FieldRange(runLow, runHigh, runLow, frameHigh, 1);
            double thr = Threshold(1);
            _fieldShown = (low, high, 1);
            double sLow = low, sHigh = high;
            _scene.SetThermalCamera((id, p) => SurfaceTemperature(id, p) is double v && Frac(v, sLow, sHigh, thr) is var f && !double.IsNaN(f) ? sLow + f * (sHigh - sLow) : null, low, high);
            string Deg(double v) => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " °C";
            _colorBar.Show("Sıcaklık", low, high, BarPalette(RobotWin.Studio.World.WorldScene.Iron, low, high, thr), Deg, ScaleNote(fixedRange, thr, Deg), f => ValueAt(f, sLow, sHigh));   // [colour-scale]
            string hottest = string.Empty;
            double hot = double.MinValue;
            foreach (var o in _world.Objects)
            {
                if (_result.Channels.Find("pose/" + o.Id + "/temp") is not { } c || i >= c.Count || !(c[i] > hot)) continue;
                hot = c[i];
                var mat = RobotTwin.CoreSim.Analysis.Fem.StructuralMaterial.For(o.Material);
                hottest = $"{o.Name} {c[i]:0.0} °C ({mat.Name}: {mat.StateAt(c[i])})";
            }

            HotSpots(true, i);   // [r-isi-2] each warm part's hottest point, labelled
            legend.AppendLine($"Isı kamerası (demir paleti): siyah {low:0} °C → kırmızı → sarı → beyaz {high:0.0} °C");
            legend.AppendLine("İmleci bir parçanın üstüne getirin: o noktanın sıcaklığı görünür");
            if (hottest.Length > 0) legend.AppendLine("En sıcak: " + hottest);
        }
    }
}
