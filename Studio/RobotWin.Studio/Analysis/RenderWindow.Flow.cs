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

namespace RobotWin.Studio.Analysis
{
    /// <summary>
    /// [r-akiskan] A flow drawn as a flow, not as a heap of arrows: streamlines through the liquid's and the air's recorded
    /// field at the shown moment (tubes coloured by speed), a section through the middle of the flow coloured by speed (the
    /// fluid only: a solid or empty space stays clear), and, in the pressure view, the pressure the liquid puts on each part's
    /// surface as patches. The fields come from the physics' recording (LiquidFlow, AirField, the pressure track); each kind
    /// of flow keeps its own drawing, the solids theirs.
    /// </summary>
    public sealed partial class RenderWindow
    {
        private readonly CheckBox _streamlines = new CheckBox { IsChecked = false, ToolTip = "Akım çizgileri: sıvının ve havanın o anki akışından geçen çizgiler, hızla renklenmiş (mavi yavaş, kırmızı hızlı)" };
        private readonly CheckBox _section = new CheckBox { IsChecked = false, ToolTip = "Kesit: akışın içinden geçen bir düzlemde hız haritası (yalnız akışkanın içi renkli); düzlemi ve yerini görünümün altındaki kart seçer" };
        // [r-kesit] which plane through the 3D flow and where: along the flow (vertical), across it, level, or all three
        private readonly ComboBox _sectionPlane = new ComboBox { MinWidth = 150, ToolTip = "Kesitin düzlemi" };
        private readonly ComboBox _sectionWhat = new ComboBox { MinWidth = 110, ToolTip = "Kesitte ne gösterilsin: akışın hızı, basıncı ya da girdabı; parçaların sıcaklığı, gerilmesi ya da buharın yoğunluğu" };   // [d3-9] [r-esdeger]
        private readonly Slider _sectionAt = new Slider { Minimum = 0, Maximum = 100, Value = 50, Width = 150, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Kesitin yeri: akış kutusunun bir yanından öbür yanına (%)" };
        private readonly Border _sectionCard = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 8, 8, 30), Padding = new Thickness(8, 6, 8, 6) };
        private readonly Dictionary<(int Frame, bool Lines, bool Cut, int Plane, int At, int What), (Model3DGroup Model, string Legend)> _flowCache = new Dictionary<(int, bool, bool, int, int, int), (Model3DGroup, string)>();

        private static readonly string[] SectionPlanes = { "Boyuna (akış yönünde, dikey)", "Enine (akışa dik)", "Yatay", "Üçü birden", "Düzlem yok" };

        /// <summary>[r-kesit] The section's card in the view's corner: its plane and its place, shown while the section is on.</summary>
        private void AttachSectionCard(Grid view)
        {
            foreach (var p in SectionPlanes) _sectionPlane.Items.Add(p);
            _sectionPlane.SelectedIndex = 0;
            _sectionPlane.SelectionChanged += (_, _) => Seek(_t);
            foreach (var w in new[] { "Hız", "Basınç", "Girdap", "Sıcaklık", "Gerilme", "Buhar yoğunluğu" }) _sectionWhat.Items.Add(RobotWin.Studio.Shell.Lang.T(w));
            _sectionWhat.SelectedIndex = 0;
            _sectionWhat.SelectionChanged += (_, _) => Seek(_t);
            _sectionAt.ValueChanged += (_, _) => Seek(_t);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = RobotWin.Studio.Shell.Lang.T("Kesit"), Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(_sectionPlane);
            row.Children.Add(new Border { Width = 6 });
            row.Children.Add(_sectionWhat);
            row.Children.Add(new Border { Width = 10 });
            row.Children.Add(_sectionAt);
            row.Children.Add(RobotWin.Studio.Theme.SliderInput.Create(_sectionAt, "0", "%"));
            AttachIsoControls(row);   // [r-esdeger] Analysis/RenderWindow.Fields.cs
            _sectionCard.Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x10, 0x10, 0x14));
            _sectionCard.Child = row;
            view.Children.Add(_sectionCard);
            _section.Checked += (_, _) => _sectionCard.Visibility = Visibility.Visible;
            _section.Unchecked += (_, _) => _sectionCard.Visibility = Visibility.Collapsed;
        }

        /// <summary>[r-kesit] The section's plane (0 along, 1 across, 2 level, 3 all three) and place (0 … 1), as the card sets them.</summary>
        public void SetSection(int plane, double at, int what = 0)
        {
            _sectionPlane.SelectedIndex = Math.Max(0, Math.Min(SectionPlanes.Length - 1, plane));
            _sectionWhat.SelectedIndex = Math.Max(0, Math.Min(5, what));   // [d3-9] 0 speed, 1 pressure, 2 vorticity; [r-esdeger] 3 temperature, 4 stress, 5 vapour
            _sectionAt.Value = Math.Max(0, Math.Min(100, at * 100));
        }
        private AnalysisResult? _flowCacheOf;

        /// <summary>Streamlines and the section on or off (snapshots, scripts).</summary>
        public void SetFlowView(bool lines, bool cut)
        {
            _streamlines.IsChecked = lines;
            _section.IsChecked = cut;
        }

        private void FlowOverlay(Model3DGroup g, int i, double t, StringBuilder legend)
        {
            if (_result == null) return;
            if (_mode.SelectedIndex == 5) SurfacePressure(g, i, legend);
            bool lines = _streamlines.IsChecked == true, cut = _section.IsChecked == true;
            if (!lines && !cut) return;
            if (!ReferenceEquals(_flowCacheOf, _result))
            {
                _flowCache.Clear();
                _flowCacheOf = _result;
            }

            var key = (i, lines, cut, _sectionPlane.SelectedIndex, (int)Math.Round(_sectionAt.Value), _sectionWhat.SelectedIndex);
            if (!_flowCache.TryGetValue(key, out var hit))
            {
                hit = BuildFlow(i, t, lines, cut);
                if (_flowCache.Count > 120) _flowCache.Clear();   // a replay's worth of frames, not every render's
                _flowCache[key] = hit;
            }

            g.Children.Add(hit.Model);
            if (hit.Legend.Length > 0) legend.AppendLine(hit.Legend);
        }

        /// <summary>The flows at frame i: each liquid's (from its recorded particles) and the air's (from its recorded grid).</summary>
        private List<(string Name, IFlowField Field, Vec3 Origin, Vec3 U, Vec3 V, Vec3 Depth)> FlowsAt(int i, double t)
        {
            var list = new List<(string, IFlowField, Vec3, Vec3, Vec3, Vec3)>();
            double now = _result!.Channels.Time(i);
            foreach (var tr in _result.Liquids)
            {
                if (tr.Frames.Count < 2) continue;
                int f = 1;
                for (int k = 1; k < tr.Times.Count; k++)
                    if (Math.Abs(tr.Times[k] - now) < Math.Abs(tr.Times[f] - now)) f = k;
                if (LiquidFlow.At(tr, f) is not { } lf) continue;
                var (lo, hi, _) = tr.Frames[f];
                var size = hi - lo;
                // the vertical plane along the liquid's longer side, through its middle
                bool alongX = size.X >= size.Y;
                var origin = alongX ? new Vec3(lo.X, (lo.Y + hi.Y) / 2, lo.Z) : new Vec3((lo.X + hi.X) / 2, lo.Y, lo.Z);
                list.Add((tr.Name, lf, origin, alongX ? new Vec3(size.X, 0, 0) : new Vec3(0, size.Y, 0), new Vec3(0, 0, size.Z), alongX ? new Vec3(0, size.Y, 0) : new Vec3(size.X, 0, 0)));
            }

            if (_result.AeroFrames.Count > 0)
            {
                var a = _result.AeroFrames.OrderBy(x => Math.Abs(x.Time - t)).First();
                if (AirField.Of(a) is { } af)
                {
                    var u = a.AxisX * (a.Nx * a.Dx);
                    var depth = a.AxisY * (a.Ny * a.Dx);
                    var v = a.AxisZ * (a.Nz * a.Dx);
                    list.Add(("hava", af, a.Origin + depth * 0.5, u, v, depth));
                }
            }

            return list;
        }

        private (Model3DGroup Model, string Legend) BuildFlow(int i, double t, bool lines, bool cut)
        {
            var group = new Model3DGroup();
            var flows = FlowsAt(i, t);
            if (flows.Count == 0) return (group, string.Empty);
            var traced = new List<(IFlowField Field, List<(Vec3 Position, double Speed)> Line)>();
            var sections = new List<(Vec3 Origin, Vec3 U, Vec3 V, int Nu, int Nv, double[] Speed)>();
            double vmax = 1e-6, cutMax = 1e-9;
            int what = _sectionWhat.SelectedIndex;   // [d3-9] 0 speed, 1 pressure, 2 vorticity
            foreach (var (_, field, origin, u, v, depth) in flows)
            {
                if (lines)
                {
                    var seeds = field is LiquidFlow lf ? lf.Seeds(30) : GridSeeds(field, origin - depth * 0.5, u, v, depth, 30);
                    foreach (var seed in seeds)
                    {
                        var line = FlowLines.Streamline(field, seed, 300);
                        if (line.Count < 3) continue;
                        traced.Add((field, line));
                        foreach (var (_, speed) in line) vmax = Math.Max(vmax, speed);
                    }
                }

                if (cut && what < FieldTemperature)
                {
                    // [r-kesit] the flow's box: its corner and its three sides (along, up, across); the chosen plane at the chosen place
                    var corner = origin - depth * 0.5;
                    double f = _sectionAt.Value / 100;
                    int plane = _sectionPlane.SelectedIndex;
                    var planes = new List<(Vec3 O, Vec3 A, Vec3 B)>();
                    if (plane == 0 || plane == 3) planes.Add((corner + depth * f, u, v));
                    if (plane == 1 || plane == 3) planes.Add((corner + u * f, depth, v));
                    if (plane == 2 || plane == 3) planes.Add((corner + v * f, u, depth));
                    foreach (var (o, a, b) in planes)
                    {
                        double ratio = Math.Max(0.2, Math.Min(5, a.Length / Math.Max(1e-9, b.Length)));
                        int nu = ratio >= 1 ? 120 : Math.Max(12, (int)(120 * ratio)), nv = ratio >= 1 ? Math.Max(12, (int)(120 / ratio)) : 120;
                        var (speeds, pressures) = FlowLines.Section(field, o, a, b, nu, nv);
                        var shown = what == 1 ? pressures : what == 2 ? FlowLines.VorticitySection(field, o, a, b, nu, nv) : speeds;
                        foreach (double s in speeds)
                            if (double.IsFinite(s)) vmax = Math.Max(vmax, s);
                        foreach (double s in shown)
                            if (double.IsFinite(s)) cutMax = Math.Max(cutMax, Math.Abs(s));
                        sections.Add((o, a, b, nu, nv, shown));
                    }
                }
            }

            if (traced.Count > 0)
            {
                var mesh = new MeshGeometry3D();
                foreach (var (field, line) in traced)
                {
                    var pl = new float[line.Count * 4];
                    for (int k = 0; k < line.Count; k++)
                    {
                        pl[4 * k] = (float)line[k].Position.X;
                        pl[4 * k + 1] = (float)line[k].Position.Y;
                        pl[4 * k + 2] = (float)line[k].Position.Z;
                        pl[4 * k + 3] = (float)line[k].Speed;
                    }

                    StreamTube(mesh, pl, Math.Max(0.0004, Math.Min(0.004, field.Scale * 0.18)), vmax);
                }

                var m = new MaterialGroup();
                m.Children.Add(new DiffuseMaterial(HeatBrush));
                m.Children.Add(new EmissiveMaterial(HeatBrush) { Color = Color.FromRgb(150, 150, 150) });
                group.Children.Add(new GeometryModel3D(mesh, m) { BackMaterial = m });
            }

            foreach (var (origin, u, v, nu, nv, values) in sections)
                if (SectionQuad(origin, u, v, nu, nv, values, what == 0 ? vmax : cutMax, what) is { } quad) group.Children.Add(quad);
            group.Freeze();
            var parts = new List<string>();
            if (traced.Count > 0) parts.Add($"{traced.Count} akım çizgisi");
            if (sections.Count > 0) parts.Add(sections.Count > 1 ? $"{sections.Count} kesit" : "kesit");
            string scale = sections.Count == 0 || what == 0 ? $"hız 0 … {SiValue.Format(vmax, "m/s")} (mavi yavaş, kırmızı hızlı)"
                : what == 1 ? $"kesitte basınç ±{SiValue.Format(cutMax, "Pa")} (mavi düşük, kırmızı yüksek)"
                : $"kesitte girdap 0 … {cutMax:0.#} 1/s (dönen hava kırmızı)";
            string legendLine = parts.Count == 0 ? string.Empty
                : $"Akış ({string.Join(", ", flows.Select(f => f.Name).Distinct())}): {string.Join(" ve ", parts)}, {scale}";
            return (group, legendLine);
        }

        /// <summary>Seeds for a grid flow (the air): the fastest-moving points of a coarse lattice through its box.</summary>
        private static List<Vec3> GridSeeds(IFlowField f, Vec3 corner, Vec3 u, Vec3 v, Vec3 depth, int most)
        {
            const int n = 9;
            var found = new List<(Vec3 At, double Speed)>();
            for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                    for (int c = 0; c < n; c++)
                    {
                        var p = corner + u * ((a + 0.5) / n) + depth * ((b + 0.5) / n) + v * ((c + 0.5) / n);
                        if (f.TrySample(p, out var w, out _, out double fraction) && fraction >= 0.5 && w.Length > 1e-4) found.Add((p, w.Length));
                    }

            return found.OrderByDescending(x => x.Speed).Take(most).Select(x => x.At).ToList();
        }

        /// <summary>A section's speeds as a picture on its plane: the fluid coloured by speed, the rest clear.</summary>
        /// <summary>
        /// [r-kesit] A section's speed map as a picture on its plane. Air the parts leave as it was (the plane's typical speed:
        /// still air, or the wind) is clear, and the more a point's speed differs from it the more solid its colour: the wake, the
        /// jet and the flow round the parts show, not a wall of blue. The plane is cut down to where the flow changes.
        /// </summary>
        private static GeometryModel3D? SectionQuad(Vec3 origin, Vec3 u, Vec3 v, int nu, int nv, double[] speeds, double vmax, int what = 0)
        {
            // [d3-9] pressure on a diverging scale (its sign kept), vorticity from 0: what is near zero is clear
            if (what == 1) speeds = speeds.Select(x => double.IsFinite(x) ? 0.5 + 0.5 * x / vmax : x).ToArray();
            else if (what == 2) speeds = speeds.Select(x => double.IsFinite(x) ? x / vmax : x).ToArray();
            if (what != 0) vmax = 1;
            var finite = speeds.Where(double.IsFinite).OrderBy(x => x).ToArray();
            if (finite.Length == 0) return null;
            double typical = finite[finite.Length / 2];
            double spread = Math.Max(1e-6, Math.Max(finite[finite.Length - 1] - typical, typical - finite[0]));
            var alpha = new byte[nu * nv];
            int k0 = nu, k1 = -1, j0 = nv, j1 = -1;
            for (int j = 0; j < nv; j++)
                for (int k = 0; k < nu; k++)
                {
                    double sp = speeds[j * nu + k];
                    if (!double.IsFinite(sp)) continue;
                    double d = what == 1 ? Math.Abs(sp - 0.5) * 2 : what == 2 ? sp : Math.Abs(sp - typical) / spread;
                    if (d < 0.06) continue;   // the air as the parts left it: clear
                    alpha[j * nu + k] = (byte)(40 + 190 * Math.Pow(Math.Min(1, d), 0.6));
                    k0 = Math.Min(k0, k);
                    k1 = Math.Max(k1, k);
                    j0 = Math.Min(j0, j);
                    j1 = Math.Max(j1, j);
                }

            if (k1 < 0) return null;   // nothing changed on this plane
            // a margin round what changed, so its edge fades into clear air rather than stopping at a straight line
            k0 = Math.Max(0, k0 - 4);
            j0 = Math.Max(0, j0 - 4);
            k1 = Math.Min(nu - 1, k1 + 4);
            j1 = Math.Min(nv - 1, j1 + 4);
            int w = k1 - k0 + 1, h = j1 - j0 + 1;
            var bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
            var px = new byte[w * h * 4];
            for (int j = j0; j <= j1; j++)
                for (int k = k0; k <= k1; k++)
                {
                    byte a = alpha[j * nu + k];
                    if (a == 0) continue;
                    double x01 = Math.Max(0, Math.Min(1, speeds[j * nu + k] / vmax));
                    var c = what == 1 ? LinePlot.Diverging(2 * x01 - 1) : LinePlot.Heat(x01);
                    int o = ((j1 - j) * w + (k - k0)) * 4;   // row 0 of the picture is the cut's top
                    px[o] = c.B;   // Bgra32: straight colour, its alpha beside it
                    px[o + 1] = c.G;
                    px[o + 2] = c.R;
                    px[o + 3] = a;
                }

            bmp.WritePixels(new System.Windows.Int32Rect(0, 0, w, h), px, w * 4, 0);
            bmp.Freeze();
            var o0 = origin + u * (k0 / (double)nu) + v * (j0 / (double)nv);
            var uu = u * (w / (double)nu);
            var vv = v * (h / (double)nv);
            var mesh = new MeshGeometry3D();
            foreach (var (p, tex) in new[] { (o0, new System.Windows.Point(0, 1)), (o0 + uu, new System.Windows.Point(1, 1)), (o0 + uu + vv, new System.Windows.Point(1, 0)), (o0 + vv, new System.Windows.Point(0, 0)) })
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
        /// The pressure the liquid puts on the parts' surfaces at this moment: each recorded patch as a small square on the
        /// surface, facing out, coloured from 0 to the run's highest (the pressure view).
        /// </summary>
        private void SurfacePressure(Model3DGroup g, int i, StringBuilder legend)
        {
            if (_result?.Pressure is not { } track || track.Frames.Count == 0) return;
            double now = _result.Channels.Time(i);
            int f = 0;
            for (int k = 0; k < track.Times.Count; k++)
                if (Math.Abs(track.Times[k] - now) < Math.Abs(track.Times[f] - now)) f = k;
            var patches = track.Frames[f];
            if (patches.Length == 0) return;
            double pmax = Math.Max(1, track.Frames.SelectMany(x => x).Select(p => (double)p.Pressure).DefaultIfEmpty(0).Max());
            // the pressure map's cells are two particle spacings wide
            double side = 2 * (_result.Liquids.Select(l => l.Spacing).Where(x => x > 0).DefaultIfEmpty(0.0025).Max());
            var mesh = new MeshGeometry3D();
            foreach (var p in patches)
            {
                var nrm = p.Normal.LengthSquared > 1e-12 ? p.Normal.Normalized() : Vec3.UnitZ;
                var a = Math.Abs(nrm.Z) < 0.9 ? nrm.Cross(Vec3.UnitZ).Normalized() : nrm.Cross(Vec3.UnitX).Normalized();
                var b = nrm.Cross(a);
                double half = side * 0.48;   // a cell's side (its Area is the wetted part of it, small at an edge)
                var c = p.Position + nrm * 0.0004;   // just off the surface, so it is not lost in it
                int b0 = mesh.Positions.Count;
                double tex = Math.Max(0.002, Math.Min(0.998, p.Pressure / pmax));
                foreach (var corner in new[] { c - a * half - b * half, c + a * half - b * half, c + a * half + b * half, c - a * half + b * half })
                {
                    mesh.Positions.Add(new Point3D(corner.X, corner.Y, corner.Z));
                    mesh.TextureCoordinates.Add(new System.Windows.Point(tex, 0.5));
                }

                Tri(mesh, b0, b0 + 1, b0 + 2);
                Tri(mesh, b0, b0 + 2, b0 + 3);
            }

            var m = new MaterialGroup();
            m.Children.Add(new DiffuseMaterial(HeatBrush));
            m.Children.Add(new EmissiveMaterial(HeatBrush) { Color = Color.FromRgb(150, 150, 150) });
            g.Children.Add(new GeometryModel3D(mesh, m) { BackMaterial = m });
            legend.AppendLine($"Sıvının yüzeye bastığı basınç: {patches.Length} yama, 0 … {SiValue.Format(pmax, "Pa")} (koşunun en yükseği)");
        }
    }
}
