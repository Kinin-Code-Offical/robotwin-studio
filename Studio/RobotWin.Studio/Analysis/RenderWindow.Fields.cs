using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-esdeger] The fields inside the parts, on a section and as an iso-surface: the temperature (the field inside each
    /// part the physics solved one for, on its own solid cells, and a board's heat map), the von Mises stress (inside the solved part's
    /// tetrahedra, between their corners) and the vapour's density (the puffs as the run had them). The section is the flow
    /// card's plane through the box round the parts that carry the field; the iso-surface is where the field crosses a chosen
    /// value, found cell by cell on a lattice through that box (marching tetrahedra), drawn see-through in the field's
    /// colour at that value. Both colour on the window's one scale: the mode's own when it shows the same field, else theirs.
    /// As a section view does, the parts the field is in step aside while it is shown: the cut and the surface are inside them.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private const int FieldTemperature = 3, FieldStress = 4, FieldVapour = 5;

        private readonly CheckBox _iso = new CheckBox { IsChecked = false, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Eş değer yüzeyi: alanın seçilen değeri kestiği yüzey (sıcaklık, gerilme ya da buhar yoğunluğu)" };
        private readonly Slider _isoAt = new Slider { Minimum = 0, Maximum = 100, Value = 50, Width = 120, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Eş değer yüzeyinin değeri: ölçeğin altından üstüne (%)" };
        private readonly Dictionary<(int Frame, int What, int Plane, int At, bool Iso, int IsoAt, bool Cut), (Model3DGroup Model, string Legend)> _fieldCache =
            new Dictionary<(int, int, int, int, bool, int, bool), (Model3DGroup, string)>();

        private AnalysisResult? _fieldCacheOf;
        private (double Low, double High, Func<double, Color> Palette)? _fieldCacheScale;
        private readonly Dictionary<StressResult, TetIndex> _tetIndex = new Dictionary<StressResult, TetIndex>();

        // [r-isi-2] the meshes the fields are solved on: a solved part's finite elements, a heat field's cells, the air's lattice
        private readonly CheckBox _meshEdges = new CheckBox { IsChecked = false, ToolTip = "Ağ kenarları: gerilmesi çözülen parçaların sonlu eleman ağı, parçanın içindeki ısı alanının hücreleri ve kesitte havanın kafes hücreleri" };

        /// <summary>The mesh edges on or off (snapshots, scripts).</summary>
        public void SetMeshEdges(bool on) => _meshEdges.IsChecked = on;

        /// <summary>
        /// [r-isi-2] The meshes under the fields, as thin dark lines: each solved part's surface elements as drawn now (its
        /// deformed shape), the cells of each part's inner heat field, and on a flow section through the air the lattice's
        /// cells. A coarse mesh shows itself, so a field's detail can be told from its mesh's.
        /// </summary>
        private void MeshOverlay(Model3DGroup g, int i, double t, StringBuilder legend)
        {
            if (_meshEdges.IsChecked != true || _result == null) return;
            var mesh = new MeshGeometry3D();
            int elements = 0, cells = 0, lattice = 0;
            var store = _result.Channels;
            foreach (var (model, st) in _stressModels)
            {
                if (st.Method == "beam" || model.Geometry is not MeshGeometry3D drawn) continue;
                int stride = st.Order == 2 ? 6 : 3;
                double w = Math.Max(0.0001, (st.ElementSize > 0 ? st.ElementSize : 0.005) * 0.035);
                var seen = new HashSet<(int, int)>();
                for (int k = 0; k + stride <= st.Surface.Length; k += stride)
                {
                    int a = st.Surface[k], b = st.Surface[k + 1], c = st.Surface[k + 2];
                    foreach (var (x, y, mid) in new[] { (a, b, stride == 6 ? st.Surface[k + 3] : -1), (b, c, stride == 6 ? st.Surface[k + 4] : -1), (c, a, stride == 6 ? st.Surface[k + 5] : -1) })
                    {
                        if (!seen.Add((Math.Min(x, y), Math.Max(x, y))) || x >= drawn.Positions.Count || y >= drawn.Positions.Count) continue;
                        if (mid >= 0 && mid < drawn.Positions.Count)
                        {
                            Line(mesh, V(drawn.Positions[x]), V(drawn.Positions[mid]), w);   // a quadratic element's edge bends through its middle node
                            Line(mesh, V(drawn.Positions[mid]), V(drawn.Positions[y]), w);
                        }
                        else Line(mesh, V(drawn.Positions[x]), V(drawn.Positions[y]), w);
                    }
                }

                elements += st.Elements.Length / Math.Max(1, st.NodesPerElement);
            }

            foreach (var hf in _result.HeatFields)
            {
                if (hf.Frames.Count == 0 || AnalysisRun.RecordedPose(store, hf.ObjectId, i) is not { } pose) continue;
                var gr = hf.Grid;
                var d = gr.CellSize;
                double w = Math.Max(0.0001, Math.Min(d.X, Math.Min(d.Y, d.Z)) * 0.05);
                Vec3 At(int x, int y, int z) => pose.Position + pose.Orientation.Rotate(hf.Offset + hf.Turn.Rotate(gr.Min + new Vec3(d.X * x, d.Y * y, d.Z * z)));
                var seen = new HashSet<(int, int, int, int)>();
                for (int x = 0; x < gr.Nx; x++)
                    for (int y = 0; y < gr.Ny; y++)
                        for (int z = 0; z < gr.Nz; z++)
                        {
                            if (gr.Grid[gr.Place(x, y, z)] < 0) continue;
                            cells++;
                            // a cell's twelve edges, each once: along x, y and z from each of its corners
                            for (int e = 0; e < 12; e++)
                            {
                                int axis = e / 4, ca = e % 4 & 1, cb = e % 4 >> 1;
                                int x0 = x + (axis == 0 ? 0 : ca), y0 = y + (axis == 1 ? 0 : axis == 0 ? ca : cb), z0 = z + (axis == 2 ? 0 : cb);
                                if (!seen.Add((axis, x0, y0, z0))) continue;
                                Line(mesh, At(x0, y0, z0), At(x0 + (axis == 0 ? 1 : 0), y0 + (axis == 1 ? 1 : 0), z0 + (axis == 2 ? 1 : 0)), w);
                            }
                        }
            }

            if (_section.IsChecked == true && _sectionWhat.SelectedIndex < FieldTemperature && _result.AeroFrames.Count > 0)
            {
                var a = _result.AeroFrames.OrderBy(x => Math.Abs(x.Time - t)).First();
                var u = a.AxisX * a.Dx;
                var depth = a.AxisY * a.Dx;
                var v = a.AxisZ * a.Dx;
                double f = _sectionAt.Value / 100, w = a.Dx * 0.04;
                int plane = _sectionPlane.SelectedIndex;
                void Lattice(Vec3 o, Vec3 du, int nu, Vec3 dv, int nv)
                {
                    for (int k = 0; k <= nu; k++) Line(mesh, o + du * k, o + du * k + dv * nv, w);
                    for (int k = 0; k <= nv; k++) Line(mesh, o + dv * k, o + dv * k + du * nu, w);
                    lattice += nu * nv;
                }

                if (plane == 0 || plane == 3) Lattice(a.Origin + depth * (a.Ny * f), u, a.Nx, v, a.Nz);
                if (plane == 1 || plane == 3) Lattice(a.Origin + u * (a.Nx * f), depth, a.Ny, v, a.Nz);
                if (plane == 2 || plane == 3) Lattice(a.Origin + v * (a.Nz * f), u, a.Nx, depth, a.Ny);
            }

            if (mesh.Positions.Count == 0)
            {
                legend.AppendLine(Shell.Lang.T("Ağ kenarları: bu karede çözülmüş bir ağ yok (gerilme, parça içi ısı alanı ya da havanın kesiti)"));
                return;
            }

            mesh.Freeze();
            var m = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0xB0, 0x10, 0x10, 0x14)));
            g.Children.Add(new GeometryModel3D(mesh, m) { BackMaterial = m });
            var parts = new List<string>();
            if (elements > 0) parts.Add(elements + " " + Shell.Lang.T("sonlu eleman"));
            if (cells > 0) parts.Add(cells + " " + Shell.Lang.T("ısı hücresi"));
            if (lattice > 0) parts.Add(lattice + " " + Shell.Lang.T("hava hücresi (kesitte)"));
            legend.AppendLine(Shell.Lang.T("Ağ kenarları") + ": " + string.Join(", ", parts));
        }

        private static Vec3 V(Point3D p) => new Vec3(p.X, p.Y, p.Z);

        /// <summary>A line as two thin crossed strips (seen from any side), <paramref name="w"/> wide.</summary>
        private static void Line(MeshGeometry3D m, Vec3 a, Vec3 b, double w)
        {
            var d = b - a;
            if (d.Length < 1e-12) return;
            var n = d.Normalized();
            var s1 = (Math.Abs(n.Z) < 0.9 ? n.Cross(Vec3.UnitZ) : n.Cross(Vec3.UnitX)).Normalized() * (w / 2);
            var s2 = n.Cross(s1).Normalized() * (w / 2);
            foreach (var s in new[] { s1, s2 })
            {
                int k = m.Positions.Count;
                foreach (var p in new[] { a - s, a + s, b + s, b - s }) m.Positions.Add(new Point3D(p.X, p.Y, p.Z));
                m.TriangleIndices.Add(k);
                m.TriangleIndices.Add(k + 1);
                m.TriangleIndices.Add(k + 2);
                m.TriangleIndices.Add(k);
                m.TriangleIndices.Add(k + 2);
                m.TriangleIndices.Add(k + 3);
            }
        }

        /// <summary>The iso-surface's switch and value on the section card (shown while a field, not a flow, is chosen).</summary>
        private void AttachIsoControls(StackPanel row)
        {
            var box = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0) };
            _iso.Content = new TextBlock { Text = Shell.Lang.T("Eş değer yüzeyi"), Foreground = Brushes.White };
            box.Children.Add(_iso);
            box.Children.Add(new Border { Width = 6 });
            box.Children.Add(_isoAt);
            box.Children.Add(Theme.SliderInput.Create(_isoAt, "0", "%"));
            row.Children.Add(box);
            void Shown() => box.Visibility = _sectionWhat.SelectedIndex >= FieldTemperature ? Visibility.Visible : Visibility.Collapsed;
            _sectionWhat.SelectionChanged += (_, _) => Shown();
            Shown();
            _iso.Checked += (_, _) => Seek(_t);
            _iso.Unchecked += (_, _) => Seek(_t);
            _isoAt.ValueChanged += (_, _) => Seek(_t);
        }

        /// <summary>[r-isi-2] The heat map's region box, from fractions of the part's width and depth (snapshots, scripts).</summary>
        public void SetHeatBox(double fx0, double fy0, double fx1, double fy1) => _thermalMap.SetRegion(fx0, fy0, fx1, fy1);

        /// <summary>The iso-surface on or off at a value (0 … 1 of the scale), for snapshots and scripts.</summary>
        public void SetIso(bool on, double at)
        {
            _iso.IsChecked = on;
            _isoAt.Value = Math.Max(0, Math.Min(100, at * 100));
        }

        private void FieldOverlay(Model3DGroup g, int i, double t, StringBuilder legend, List<string> hidden)
        {
            int what = _sectionWhat.SelectedIndex;
            bool cut = _section.IsChecked == true;
            if (_result == null || what < FieldTemperature || !cut) return;
            // the parts the field is in step aside: the section and the iso-surface lie inside them
            if (what == FieldTemperature)
            {
                foreach (var h in _result.HeatFields)
                    if (h.Frames.Count > 0) hidden.Add(h.ObjectId);
                foreach (var th in _result.Thermal)
                    if (th.Frames.Count > 0) hidden.Add(th.ObjectId);
            }
            else if (what == FieldStress)
            {
                foreach (var (model, st) in _stressModels.ToList())
                    if (st.Method != "beam")
                    {
                        g.Children.Remove(model);
                        hidden.Add(st.ObjectId);
                    }
            }

            bool iso = _iso.IsChecked == true;
            if (!ReferenceEquals(_fieldCacheOf, _result))
            {
                _fieldCache.Clear();
                _tetIndex.Clear();
                _fieldCacheOf = _result;
            }

            // the mode's own scale when it shows this field (the thermal camera, the stress view): one scale for both
            var (low, high, palette) = ShownScale(what) ?? RunScale(what);
            if (_fieldCacheScale is not { } s || s.Low != low || s.High != high || s.Palette != palette) _fieldCache.Clear();
            _fieldCacheScale = (low, high, palette);
            var key = (i, what, _sectionPlane.SelectedIndex, (int)Math.Round(_sectionAt.Value), iso, (int)Math.Round(_isoAt.Value), cut);
            if (!_fieldCache.TryGetValue(key, out var hit))
            {
                hit = BuildField(i, t, what, low, high, palette, iso);
                if (_fieldCache.Count > 120) _fieldCache.Clear();
                _fieldCache[key] = hit;
            }

            g.Children.Add(hit.Model);
            if (hit.Legend.Length > 0) legend.AppendLine(hit.Legend);
            if (ShownScale(what) == null && hit.Model.Children.Count > 0)
                _colorBar.Show(FieldTitle(what), low, high, palette, v => FieldText(what, v));
        }

        /// <summary>
        /// [r-esdeger] The vapour density view on the window's one colour scale: each puff in the palette by its density over
        /// the run's densest, the scale bar naming kg/m³ (unless the mode's own field holds the bar this frame).
        /// </summary>
        private void VapourScale()
        {
            if (_vapour.IsChecked != true || _result?.Vapour == null)
            {
                _scene.VapourDensityColour = null;
                _vapourScaleOf = null;
                return;
            }

            var (low, high, palette) = RunScale(FieldVapour);
            if (_vapourScaleOf != (low, high))
            {
                _vapourScaleOf = (low, high);
                _scene.VapourDensityColour = v => palette(Math.Max(0, Math.Min(1, (v - low) / Math.Max(high - low, 1e-12))));
            }

            if (!_colorBar.Shown) _colorBar.Show(FieldTitle(FieldVapour), low, high, palette, v => FieldText(FieldVapour, v));
        }

        private (double, double)? _vapourScaleOf;

        private static string FieldTitle(int what) => what == FieldTemperature ? "Sıcaklık" : what == FieldStress ? "Gerilme (von Mises)" : "Buhar yoğunluğu";

        private static string FieldText(int what, double v) =>
            what == FieldTemperature ? v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " °C"
            : what == FieldStress ? SiValue.Format(v, "Pa")
            : SiValue.Format(v, "kg/m³");

        /// <summary>The scale the mode shows now when it shows this field (the thermal camera's, the stress view's), else null.</summary>
        private (double, double, Func<double, Color>)? ShownScale(int what)
        {
            if (what == FieldTemperature && _mode.SelectedIndex == 3 && _colorBar.Shown) return (_colorBar.Low, _colorBar.High, _colorBar.Palette);
            if (what == FieldStress && _mode.SelectedIndex == 0 && _vibration.SelectedIndex == 0 && _colorBar.Shown) return (_colorBar.Low, _colorBar.High, _colorBar.Palette);
            return null;
        }

        /// <summary>The field's range over the whole run, so its colours compare across time.</summary>
        private (double, double, Func<double, Color>) RunScale(int what)
        {
            var r = _result!;
            if (what == FieldTemperature)
            {
                double low = _world.Environment.AmbientC, high = low + 1;
                foreach (var h in r.HeatFields)
                    if (double.IsFinite(h.Hottest)) high = Math.Max(high, h.Hottest);
                foreach (var th in r.Thermal)
                    if (double.IsFinite(th.PeakTemperature)) high = Math.Max(high, th.PeakTemperature);
                foreach (var o in _world.Objects)
                    if (r.Channels.Find("pose/" + o.Id + "/temp") is { } c)
                        high = Math.Max(high, c.ToArray().Where(double.IsFinite).DefaultIfEmpty(low).Max());
                return (low, high, RobotWin.Studio.World.WorldScene.Iron);
            }

            if (what == FieldStress)
            {
                double high = r.Stress.SelectMany(st => st.Frames).Select(f => f.MaxVonMises).Where(double.IsFinite).DefaultIfEmpty(1).Max();
                return (0, Math.Max(high, 1), LinePlot.Heat);
            }

            double dense = r.Vapour?.Frames.SelectMany(f => f).Select(p => (double)p.VapourDensity).Where(double.IsFinite).DefaultIfEmpty(0).Max() ?? 0;
            return (0, Math.Max(dense, 1e-6), LinePlot.Heat);
        }

        private (Model3DGroup Model, string Legend) BuildField(int i, double t, int what, double low, double high, Func<double, Color> palette, bool iso)
        {
            var group = new Model3DGroup();
            var at = FieldAt(what, i, t, out var lo, out var hi);
            if (at == null) return (group, Shell.Lang.T("Kesit: bu koşuda bu alan kaydedilmedi"));
            // a margin round the parts, so the section's edge shows the field's own edge
            var pad = (hi - lo) * 0.04 + new Vec3(1e-3, 1e-3, 1e-3);
            lo -= pad;
            hi += pad;
            var size = hi - lo;
            double f = _sectionAt.Value / 100;
            int plane = _sectionPlane.SelectedIndex;
            var planes = new List<(Vec3 O, Vec3 A, Vec3 B)>();
            var ex = new Vec3(size.X, 0, 0);
            var ey = new Vec3(0, size.Y, 0);
            var ez = new Vec3(0, 0, size.Z);
            if (plane == 0 || plane == 3) planes.Add((lo + ey * f, ex, ez));
            if (plane == 1 || plane == 3) planes.Add((lo + ex * f, ey, ez));
            if (plane == 2 || plane == 3) planes.Add((lo + ez * f, ex, ey));
            int shown = 0;
            foreach (var (o, a, b) in planes)
                if (FieldQuad(o, a, b, at, what, low, high, palette) is { } quad)
                {
                    group.Children.Add(quad);
                    shown++;
                }

            string isoText = string.Empty;
            if (iso)
            {
                double value = low + _isoAt.Value / 100 * (high - low);
                var mesh = IsoSurface(at, lo, hi, value);
                if (mesh.TriangleIndices.Count > 0)
                {
                    var c = palette(Math.Max(0, Math.Min(1, (value - low) / Math.Max(high - low, 1e-12))));
                    var m = new MaterialGroup();
                    m.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0x9C, c.R, c.G, c.B))));
                    m.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)), 40));
                    group.Children.Add(new GeometryModel3D(mesh, m) { BackMaterial = m });
                }

                isoText = Shell.Lang.T("eş değer yüzeyi") + " " + FieldText(what, value) + (mesh.TriangleIndices.Count == 0 ? " (" + Shell.Lang.T("alan bu değeri kesmiyor") + ")" : string.Empty);
            }

            group.Freeze();
            var parts = new List<string>();
            if (shown > 0) parts.Add(shown > 1 ? shown + " " + Shell.Lang.T("kesit") : Shell.Lang.T("kesit"));
            if (isoText.Length > 0) parts.Add(isoText);
            string legendLine = parts.Count == 0 ? string.Empty
                : Shell.Lang.T(FieldTitle(what)) + ": " + string.Join(", ", parts) + " · " + FieldText(what, low) + " … " + FieldText(what, high);
            return (group, legendLine);
        }

        /// <summary>
        /// The field at a point of the world at frame <paramref name="i"/> (NaN outside it), and the box round where it is;
        /// null when the run recorded none of it.
        /// </summary>
        private Func<Vec3, double>? FieldAt(int what, int i, double t, out Vec3 lo, out Vec3 hi)
        {
            var r = _result!;
            var store = r.Channels;
            var min = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var max = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            void Grow(Vec3 p)
            {
                min = new Vec3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new Vec3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }

            Func<Vec3, double>? at = null;
            if (what == FieldTemperature)
            {
                _thermalFrame = i;   // the points' temperatures at this moment (SurfaceTemperature reads them)
                _thermalTime = t;
                // only the parts with a field inside them (a lumped part is one temperature through and through: its
                // colour in the thermal camera says all of it); inside is the field's own solid cells, or a board's grid
                var parts = new List<(WorldObject O, Vec3 P, Quat Q, HeatFieldTrack? Field, ThermalResult? Board)>();
                foreach (var o in _world.Objects)
                {
                    var hf = r.HeatFields.FirstOrDefault(h => Same(h.ObjectId, o.Id) && h.Frames.Count > 0);
                    var th = hf == null ? r.Thermal.FirstOrDefault(x => Same(x.ObjectId, o.Id) && x.Frames.Count > 0) : null;
                    if (hf == null && th == null || AnalysisRun.RecordedPose(store, o.Id, i) is not { } pose) continue;
                    parts.Add((o, pose.Position, pose.Orientation, hf, th));
                    if (hf != null)
                    {
                        var g = hf.Grid;
                        for (int k = 0; k < 8; k++)
                            Grow(pose.Position + pose.Orientation.Rotate(hf.Offset + hf.Turn.Rotate(new Vec3((k & 1) == 0 ? g.Min.X : g.Max.X, (k & 2) == 0 ? g.Min.Y : g.Max.Y, (k & 4) == 0 ? g.Min.Z : g.Max.Z))));
                    }
                    else
                    {
                        foreach (var c in BoardCorners(th!)) Grow(pose.Position + pose.Orientation.Rotate(c));
                    }
                }

                if (parts.Count == 0)
                {
                    lo = hi = Vec3.Zero;
                    return null;
                }

                at = p =>
                {
                    foreach (var (o, pos, q, hf, th) in parts)
                    {
                        var local = q.InverseRotate(p - pos);
                        bool inside;
                        if (hf != null)
                        {
                            var g = hf.Grid;
                            var b = hf.Turn.InverseRotate(local - hf.Offset);
                            inside = b.X >= g.Min.X && b.Y >= g.Min.Y && b.Z >= g.Min.Z && b.X <= g.Max.X && b.Y <= g.Max.Y && b.Z <= g.Max.Z && g.CellAt(b) >= 0;
                        }
                        else
                        {
                            var b = th!.BodyTurn.InverseRotate(local - th.BodyOffset);
                            inside = Math.Abs(b.X) <= th.Nx * th.Dx / 2 && Math.Abs(b.Y) <= th.Ny * th.Dy / 2 && Math.Abs(b.Z) <= Math.Max(th.Nz * th.Dz, 1e-3) / 2;
                        }

                        if (inside && SurfaceTemperature(o.Id, new Point3D(local.X, local.Y, local.Z)) is double v) return v;
                    }

                    return double.NaN;
                };
            }
            else if (what == FieldStress)
            {
                double now = store.Time(i);
                var solids = new List<(TetIndex Index, float[] Values, Vec3 P, Quat Q, StressResult St)>();
                foreach (var st in r.Stress)
                {
                    if (st.Method == "beam" || st.Frames.Count == 0 || st.Elements.Length == 0 || AnalysisRun.RecordedPose(store, st.ObjectId, i) is not { } pose) continue;
                    var frame = st.Frames.OrderBy(x => Math.Abs(x.Time - now)).First();
                    if (!_tetIndex.TryGetValue(st, out var index)) _tetIndex[st] = index = new TetIndex(st);
                    solids.Add((index, frame.VonMises, pose.Position, pose.Orientation, st));
                    for (int n = 0; n < st.NodeCount; n += Math.Max(1, st.NodeCount / 400))
                        Grow(pose.Position + pose.Orientation.Rotate(st.BodyOffset + st.BodyTurn.Rotate(st.Node(n))));
                }

                if (solids.Count == 0)
                {
                    lo = hi = Vec3.Zero;
                    return null;
                }

                foreach (var (index, _, pos, q, st) in solids)
                {
                    Grow(pos + q.Rotate(st.BodyOffset + st.BodyTurn.Rotate(index.Min)));
                    Grow(pos + q.Rotate(st.BodyOffset + st.BodyTurn.Rotate(index.Max)));
                }

                at = p =>
                {
                    foreach (var (index, values, pos, q, st) in solids)
                    {
                        var body = st.BodyTurn.InverseRotate(q.InverseRotate(p - pos) - st.BodyOffset);
                        double v = index.At(body, values);
                        if (double.IsFinite(v)) return v;
                    }

                    return double.NaN;
                };
            }
            else if (r.Vapour is { } vt && vt.Frames.Count > 0)
            {
                double now = store.Time(i);
                int f = 0;
                for (int k = 0; k < vt.Times.Count; k++)
                    if (Math.Abs(vt.Times[k] - now) < Math.Abs(vt.Times[f] - now)) f = k;
                var puffs = vt.Frames[f].Where(p => p.Radius > 0 && p.VapourDensity > 0).ToArray();
                if (puffs.Length == 0)
                {
                    lo = hi = Vec3.Zero;
                    return null;
                }

                foreach (var p in puffs)
                {
                    Grow(p.Position - new Vec3(p.Radius, p.Radius, p.Radius));
                    Grow(p.Position + new Vec3(p.Radius, p.Radius, p.Radius));
                }

                // each puff its density through its middle, falling smoothly to nothing at its edge; where puffs overlap they add
                at = x =>
                {
                    double sum = 0;
                    foreach (var p in puffs)
                    {
                        double d = (x - p.Position).Length / p.Radius;
                        if (d >= 1) continue;
                        double k = 1 - d * d;
                        sum += p.VapourDensity * k * k;
                    }

                    return sum;
                };
            }

            lo = min;
            hi = max;
            return at != null && min.X <= max.X ? at : null;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>The corners of a board's heat grid in its part's frame.</summary>
        private static IEnumerable<Vec3> BoardCorners(ThermalResult th)
        {
            double hx = th.Nx * th.Dx / 2, hy = th.Ny * th.Dy / 2, hz = Math.Max(th.Nz * th.Dz, 1e-3) / 2;
            for (int k = 0; k < 8; k++)
                yield return th.BodyOffset + th.BodyTurn.Rotate(new Vec3((k & 1) == 0 ? -hx : hx, (k & 2) == 0 ? -hy : hy, (k & 4) == 0 ? -hz : hz));
        }

        /// <summary>A section of a field as a picture on its plane: inside the field in its colour, the rest clear.</summary>
        private static GeometryModel3D? FieldQuad(Vec3 origin, Vec3 u, Vec3 v, Func<Vec3, double> at, int what, double low, double high, Func<double, Color> palette)
        {
            double ratio = Math.Max(0.2, Math.Min(5, u.Length / Math.Max(1e-9, v.Length)));
            int nu = ratio >= 1 ? 160 : Math.Max(16, (int)(160 * ratio)), nv = ratio >= 1 ? Math.Max(16, (int)(160 / ratio)) : 160;
            var px = new byte[nu * nv * 4];
            int filled = 0;
            double span = Math.Max(high - low, 1e-12);
            for (int j = 0; j < nv; j++)
                for (int k = 0; k < nu; k++)
                {
                    double val = at(origin + u * ((k + 0.5) / nu) + v * ((j + 0.5) / nv));
                    if (!double.IsFinite(val)) continue;
                    double x = Math.Max(0, Math.Min(1, (val - low) / span));
                    // vapour shows as much as there is of it; a solid's field fills its section
                    byte alpha = what == FieldVapour ? (byte)(x < 0.02 ? 0 : 60 + 180 * Math.Sqrt(x)) : (byte)235;
                    if (alpha == 0) continue;
                    var c = palette(x);
                    int o = ((nv - 1 - j) * nu + k) * 4;   // row 0 of the picture is the plane's top
                    px[o] = c.B;
                    px[o + 1] = c.G;
                    px[o + 2] = c.R;
                    px[o + 3] = alpha;
                    filled++;
                }

            if (filled == 0) return null;
            var bmp = new WriteableBitmap(nu, nv, 96, 96, PixelFormats.Bgra32, null);
            bmp.WritePixels(new Int32Rect(0, 0, nu, nv), px, nu * 4, 0);
            bmp.Freeze();
            var mesh = new MeshGeometry3D();
            foreach (var (p, tex) in new[] { (origin, new Point(0, 1)), (origin + u, new Point(1, 1)), (origin + u + v, new Point(1, 0)), (origin + v, new Point(0, 0)) })
            {
                mesh.Positions.Add(new Point3D(p.X, p.Y, p.Z));
                mesh.TextureCoordinates.Add(tex);
            }

            mesh.TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 };
            var brush = new ImageBrush(bmp) { ViewportUnits = BrushMappingMode.Absolute };
            brush.Freeze();
            var mat = new EmissiveMaterial(brush);
            return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
        }

        /// <summary>
        /// Where a field crosses <paramref name="value"/>: a lattice through the box (up to 48 cells along its longest side),
        /// each cube cut into six tetrahedra and each tetrahedron's crossing drawn as one or two triangles between its edges
        /// (marching tetrahedra: no table of cases, no holes). A cell with a corner outside the field is left out.
        /// </summary>
        internal static MeshGeometry3D IsoSurface(Func<Vec3, double> at, Vec3 lo, Vec3 hi, double value)
        {
            var size = hi - lo;
            double cell = Math.Max(Math.Max(size.X, size.Y), size.Z) / 48;
            int nx = Math.Max(2, (int)Math.Ceiling(size.X / cell)), ny = Math.Max(2, (int)Math.Ceiling(size.Y / cell)), nz = Math.Max(2, (int)Math.Ceiling(size.Z / cell));
            var vals = new double[(nx + 1) * (ny + 1) * (nz + 1)];
            int Ix(int x, int y, int z) => (z * (ny + 1) + y) * (nx + 1) + x;
            Vec3 P(int x, int y, int z) => lo + new Vec3(size.X * x / nx, size.Y * y / ny, size.Z * z / nz);
            System.Threading.Tasks.Parallel.For(0, nz + 1, z =>
            {
                for (int y = 0; y <= ny; y++)
                    for (int x = 0; x <= nx; x++)
                        vals[Ix(x, y, z)] = at(P(x, y, z));
            });

            var mesh = new MeshGeometry3D();
            var corner = new (int X, int Y, int Z)[] { (0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0), (0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1) };
            // six tetrahedra round the cube's diagonal 0–6
            var tets = new[] { new[] { 0, 5, 1, 6 }, new[] { 0, 1, 2, 6 }, new[] { 0, 2, 3, 6 }, new[] { 0, 3, 7, 6 }, new[] { 0, 7, 4, 6 }, new[] { 0, 4, 5, 6 } };
            var cp = new Vec3[8];
            var cv = new double[8];
            for (int z = 0; z < nz; z++)
                for (int y = 0; y < ny; y++)
                    for (int x = 0; x < nx; x++)
                    {
                        bool ok = true, above = false, below = false;
                        for (int c = 0; c < 8; c++)
                        {
                            var (dx, dy, dz) = corner[c];
                            cv[c] = vals[Ix(x + dx, y + dy, z + dz)];
                            if (!double.IsFinite(cv[c])) ok = false;
                            else if (cv[c] >= value) above = true;
                            else below = true;
                        }

                        if (!ok || !above || !below) continue;
                        for (int c = 0; c < 8; c++) cp[c] = P(x + corner[c].X, y + corner[c].Y, z + corner[c].Z);
                        foreach (var t in tets) Tet(mesh, cp[t[0]], cp[t[1]], cp[t[2]], cp[t[3]], cv[t[0]], cv[t[1]], cv[t[2]], cv[t[3]], value);
                    }

            return mesh;
        }

        private static void Tet(MeshGeometry3D mesh, Vec3 a, Vec3 b, Vec3 c, Vec3 d, double va, double vb, double vc, double vd, double value)
        {
            var p = new[] { a, b, c, d };
            var v = new[] { va, vb, vc, vd };
            var inside = new List<int>();
            var outside = new List<int>();
            for (int k = 0; k < 4; k++) (v[k] >= value ? inside : outside).Add(k);
            if (inside.Count == 0 || outside.Count == 0) return;
            Vec3 Cut(int i, int j)
            {
                double f = (value - v[i]) / (v[j] - v[i]);
                return p[i] + (p[j] - p[i]) * Math.Max(0, Math.Min(1, f));
            }

            void Add(Vec3 x)
            {
                mesh.Positions.Add(new Point3D(x.X, x.Y, x.Z));
                mesh.TriangleIndices.Add(mesh.Positions.Count - 1);
            }

            var small = inside.Count == 1 ? inside : outside.Count == 1 ? outside : null;
            if (small != null)
            {
                int i0 = small[0];
                var rest = (small == inside ? outside : inside).ToArray();
                Add(Cut(i0, rest[0]));
                Add(Cut(i0, rest[1]));
                Add(Cut(i0, rest[2]));
                return;
            }

            // two in, two out: a quad of four cut edges
            Vec3 q0 = Cut(inside[0], outside[0]), q1 = Cut(inside[0], outside[1]), q2 = Cut(inside[1], outside[1]), q3 = Cut(inside[1], outside[0]);
            Add(q0);
            Add(q1);
            Add(q2);
            Add(q0);
            Add(q2);
            Add(q3);
        }

        /// <summary>
        /// A solved part's tetrahedra, found by a point: a lattice of buckets over its body frame, each holding the
        /// tetrahedra whose box meets it; a point's value is its tetrahedron's corners' values by its barycentric weights.
        /// </summary>
        internal sealed class TetIndex
        {
            private readonly StressResult _st;
            private readonly int _per, _n;
            private readonly double _cell;
            private readonly List<int>[] _buckets;
            public readonly Vec3 Min, Max;

            public TetIndex(StressResult st)
            {
                _st = st;
                _per = st.NodesPerElement;
                int tets = st.Elements.Length / _per;
                var min = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
                var max = new Vec3(double.MinValue, double.MinValue, double.MinValue);
                for (int n = 0; n < st.NodeCount; n++)
                {
                    var p = st.Node(n);
                    min = new Vec3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                    max = new Vec3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
                }

                Min = min;
                Max = max;
                var size = max - min;
                _n = Math.Max(1, (int)Math.Round(Math.Cbrt(Math.Max(1, tets) / 4.0)));
                _cell = Math.Max(Math.Max(size.X, size.Y), Math.Max(size.Z, 1e-9)) / _n;
                _buckets = new List<int>[_n * _n * _n];
                for (int e = 0; e < tets; e++)
                {
                    var (bmin, bmax) = (new Vec3(double.MaxValue, double.MaxValue, double.MaxValue), new Vec3(double.MinValue, double.MinValue, double.MinValue));
                    for (int k = 0; k < 4; k++)
                    {
                        var p = st.Node(st.Elements[e * _per + k]);
                        bmin = new Vec3(Math.Min(bmin.X, p.X), Math.Min(bmin.Y, p.Y), Math.Min(bmin.Z, p.Z));
                        bmax = new Vec3(Math.Max(bmax.X, p.X), Math.Max(bmax.Y, p.Y), Math.Max(bmax.Z, p.Z));
                    }

                    var (x0, y0, z0) = Bucket(bmin);
                    var (x1, y1, z1) = Bucket(bmax);
                    for (int z = z0; z <= z1; z++)
                        for (int y = y0; y <= y1; y++)
                            for (int x = x0; x <= x1; x++)
                                (_buckets[(z * _n + y) * _n + x] ??= new List<int>()).Add(e);
                }
            }

            private (int, int, int) Bucket(Vec3 p) =>
                (Math.Clamp((int)((p.X - Min.X) / _cell), 0, _n - 1), Math.Clamp((int)((p.Y - Min.Y) / _cell), 0, _n - 1), Math.Clamp((int)((p.Z - Min.Z) / _cell), 0, _n - 1));

            /// <summary>The field at a point of the body frame between the corners of its tetrahedron; NaN outside the part.</summary>
            public double At(Vec3 p, float[] values)
            {
                if (p.X < Min.X || p.Y < Min.Y || p.Z < Min.Z || p.X > Max.X || p.Y > Max.Y || p.Z > Max.Z) return double.NaN;
                var (x, y, z) = Bucket(p);
                var list = _buckets[(z * _n + y) * _n + x];
                if (list == null) return double.NaN;
                foreach (int e in list)
                {
                    int ia = _st.Elements[e * _per], ib = _st.Elements[e * _per + 1], ic = _st.Elements[e * _per + 2], id = _st.Elements[e * _per + 3];
                    var a = _st.Node(ia);
                    Vec3 ab = _st.Node(ib) - a, ac = _st.Node(ic) - a, ad = _st.Node(id) - a, ap = p - a;
                    double det = ab.Dot(ac.Cross(ad));
                    if (Math.Abs(det) < 1e-30) continue;
                    double wb = ap.Dot(ac.Cross(ad)) / det, wc = ab.Dot(ap.Cross(ad)) / det, wd = ab.Dot(ac.Cross(ap)) / det, wa = 1 - wb - wc - wd;
                    const double slack = -1e-9;
                    if (wa < slack || wb < slack || wc < slack || wd < slack) continue;
                    if (ia >= values.Length || ib >= values.Length || ic >= values.Length || id >= values.Length) return double.NaN;
                    return wa * values[ia] + wb * values[ib] + wc * values[ic] + wd * values[id];
                }

                return double.NaN;
            }
        }
    }
}
