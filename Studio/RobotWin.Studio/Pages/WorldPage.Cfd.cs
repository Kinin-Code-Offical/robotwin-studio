using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Analysis;
using Lang = RobotWin.Studio.Shell.Lang;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [cfd-sinir] A world's steady flow in its Ortam palette (the core's WorldCfd, kept in the world's file): a box in the
    /// world (mm), its cell, the fluid, what each of its six faces is (a wall, a pressure, a speed into the box), solid and
    /// porous boxes inside, and whether the world's parts stand in the flow. Solved on demand in the background (Stop ends
    /// it); its answer each open face's flow and mean pressure, the pressure drop, the highest speed and Reynolds number,
    /// and the mean pressure and the flow along x. The box is drawn in the view.
    /// </summary>
    public partial class WorldPage
    {
        private CancellationTokenSource? _cfdCancel;
        private CfdAnswer? _cfdAnswer;
        private WorldDocument? _cfdAnswerFor;
        private string _cfdStatus = string.Empty;

        /// <summary>The six faces: their names in the file, as shown, and the way into the box through each.</summary>
        private static readonly (string Face, string Label, Vec3 Inward)[] CfdFaces =
        {
            ("x_min", "x−", Vec3.UnitX), ("x_max", "x+", -Vec3.UnitX), ("y_min", "y−", Vec3.UnitY),
            ("y_max", "y+", -Vec3.UnitY), ("z_min", "z−", Vec3.UnitZ), ("z_max", "z+", -Vec3.UnitZ),
        };

        private void CfdPalette(WorldDocument world)
        {
            Palette.Children.Add(Caption("Akış kutusu (CFD)"));
            if (world.Cfd is not { } c)
            {
                Palette.Children.Add(Action(Lang.T("+ Akış kutusu"), () => Edit(Lang.T("Akış kutusu eklendi"), () => world.Cfd = DefaultCfd())));
                return;
            }

            if (!ReferenceEquals(_cfdAnswerFor, world)) _cfdAnswer = null;
            void Cfd(string what, Action<WorldCfd> change) => Edit(Lang.T("Akış kutusu") + ": " + Lang.T(what), () =>
            {
                if (world.Cfd == null) return;
                change(world.Cfd);
                _cfdAnswer = null;   // the answer was the set-up's before this change
            });

            Palette.Children.Add(CfdTriple(Lang.T("Köşe 1 (mm)"), c.Min, (i, v) => Cfd("kutu", x => x.Min[i] = v)));
            Palette.Children.Add(CfdTriple(Lang.T("Köşe 2 (mm)"), c.Max, (i, v) => Cfd("kutu", x => x.Max[i] = v)));
            Palette.Children.Add(NumberField(Lang.T("Hücre (mm)"), c.CellMm, v => Cfd("hücre", x => x.CellMm = v), 0, 1000, "0.###"));
            var size = new Vec3(Math.Abs(c.Max[0] - c.Min[0]), Math.Abs(c.Max[1] - c.Min[1]), Math.Abs(c.Max[2] - c.Min[2]));
            double cell = c.Cell();
            if (cell > 0)
            {
                long Count(double side) => Math.Max(1, (long)Math.Round(side / cell));
                Palette.Children.Add(Note(string.Format(CultureInfo.CurrentCulture, "{0:0.###} mm · {1} × {2} × {3}", cell * 1000, Count(size.X), Count(size.Y), Count(size.Z))));
            }

            Palette.Children.Add(SdkCombo(Lang.T("Akışkan"), new[] { (Lang.T("Hava"), "air"), (Lang.T("Su"), "water"), (Lang.T("Özel"), "custom") }, c.Fluid ?? "air",
                v => Cfd("akışkan", x => x.Fluid = v)));
            if (c.Fluid == "custom")
            {
                Palette.Children.Add(NumberField(Lang.T("Yoğunluk (kg/m³)"), c.Density, v => Cfd("yoğunluk", x => x.Density = v), 0, 30000, "0.####"));
                Palette.Children.Add(NumberField(Lang.T("Viskozite (Pa·s)"), c.Viscosity, v => Cfd("viskozite", x => x.Viscosity = v), 0, 1e5, "0.########"));
            }

            // the faces: a wall, a pressure (Pa) or a speed into the box (m/s, along the face's inward normal)
            foreach (var (face, label, inward) in CfdFaces)
            {
                var spec = c.Faces.FirstOrDefault(f => f.Face == face);
                string kind = spec?.Kind ?? FlowFace.Wall;
                bool zFace = face is "z_min" or "z_max";
                var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
                row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("B.TextSecondary") });
                var options = zFace ? new[] { FlowFace.Wall, FlowFace.Pressure, FlowFace.Velocity, FlowFace.Periodic } : new[] { FlowFace.Wall, FlowFace.Pressure, FlowFace.Velocity };
                var kinds = Pcb.PcbForms.Combo(options, kind, k => Cfd("yüz", x =>
                {
                    // periodic goes for both z faces together; leaving it leaves the other z face a wall
                    bool wasPeriodic = x.Faces.Any(f => f.Face == face && f.Kind == FlowFace.Periodic);
                    x.Faces.RemoveAll(f => f.Face == face || (zFace && (k == FlowFace.Periodic || wasPeriodic) && f.Face is "z_min" or "z_max"));
                    if (k == FlowFace.Periodic)
                    {
                        x.Faces.Add(new WorldCfdFace { Face = "z_min", Kind = FlowFace.Periodic });
                        x.Faces.Add(new WorldCfdFace { Face = "z_max", Kind = FlowFace.Periodic });
                        return;
                    }

                    if (k == FlowFace.Wall) return;
                    x.Faces.Add(k == FlowFace.Velocity
                        ? new WorldCfdFace { Face = face, Kind = k, VelocityMs = new[] { inward.X * 0.02, inward.Y * 0.02, inward.Z * 0.02 } }
                        : new WorldCfdFace { Face = face, Kind = k });
                }), k => Lang.T(k == FlowFace.Pressure ? "Basınç" : k == FlowFace.Velocity ? "Hız" : k == FlowFace.Periodic ? "Periyodik" : "Duvar"));
                kinds.Margin = new Thickness(0, 0, 4, 0);
                Grid.SetColumn(kinds, 1);
                row.Children.Add(kinds);
                if (spec != null && kind is FlowFace.Pressure or FlowFace.Velocity)
                {
                    var v = spec.VelocityMs is { Length: 3 } u ? new Vec3(u[0], u[1], u[2]) : Vec3.Zero;
                    double shown = kind == FlowFace.Pressure ? spec.PressurePa : v.Dot(inward);
                    var box = Pcb.PcbForms.Number(shown, x2 => Cfd(kind == FlowFace.Pressure ? "yüzün basıncı" : "yüzün hızı", x =>
                    {
                        var f = x.Faces.FirstOrDefault(ff => ff.Face == face);
                        if (f == null) return;
                        if (kind == FlowFace.Pressure) f.PressurePa = x2;
                        else f.VelocityMs = new[] { inward.X * x2, inward.Y * x2, inward.Z * x2 };
                    }), -1e7, 1e7, true);
                    box.ToolTip = kind == FlowFace.Pressure ? "Pa" : "m/s";
                    Grid.SetColumn(box, 2);
                    row.Children.Add(box);
                }

                Palette.Children.Add(row);
            }

            // boxes inside: solid, or porous with Darcy's resistance μ/K
            for (int i = 0; i < c.Regions.Count; i++)
            {
                int k = i;
                var r = c.Regions[i];
                var head = new DockPanel { Margin = new Thickness(0, 6, 0, 2) };
                var del = new Button { Content = "×", Padding = new Thickness(6, 0, 6, 0), ToolTip = Lang.T("Kaldır") };
                del.SetResourceReference(StyleProperty, "Btn.Ghost");
                del.Click += (_, _) => Cfd("bölge kaldırıldı", x => x.Regions.RemoveAt(k));
                DockPanel.SetDock(del, Dock.Right);
                head.Children.Add(del);
                head.Children.Add(new TextBlock { Text = Lang.T(r.Kind == FlowRegion.Porous ? "Gözenekli bölge" : "Katı bölge"), VerticalAlignment = VerticalAlignment.Center });
                Palette.Children.Add(head);
                Palette.Children.Add(CfdTriple(Lang.T("Köşe 1 (mm)"), r.Min, (a, v) => Cfd("bölge", x => x.Regions[k].Min[a] = v)));
                Palette.Children.Add(CfdTriple(Lang.T("Köşe 2 (mm)"), r.Max, (a, v) => Cfd("bölge", x => x.Regions[k].Max[a] = v)));
                if (r.Kind == FlowRegion.Porous)
                    Palette.Children.Add(NumberField(Lang.T("Direnç μ/K (Pa·s/m²)"), r.Resistance, v => Cfd("bölgenin direnci", x => x.Regions[k].Resistance = v), 0, 1e15, "G4"));
            }

            WorldCfdRegion Inner(string kind)
            {
                // a box a third of the flow box's size at its middle
                var lo = new Vec3(c.Min[0], c.Min[1], c.Min[2]);
                var hi = new Vec3(c.Max[0], c.Max[1], c.Max[2]);
                var mid = (lo + hi) * 0.5;
                var half = (hi - lo) * (1.0 / 6);
                double R(double x) => Math.Round(x, 4);
                return new WorldCfdRegion
                {
                    Kind = kind, Min = new[] { R(mid.X - half.X), R(mid.Y - half.Y), R(mid.Z - half.Z) }, Max = new[] { R(mid.X + half.X), R(mid.Y + half.Y), R(mid.Z + half.Z) },
                    Resistance = kind == FlowRegion.Porous ? 1e5 : 0,
                };
            }

            var adds = new WrapPanel();
            adds.Children.Add(Action(Lang.T("+ Katı bölge"), () => Cfd("katı bölge", x => x.Regions.Add(Inner(FlowRegion.Solid)))));
            var porous = Action(Lang.T("+ Gözenekli bölge"), () => Cfd("gözenekli bölge", x => x.Regions.Add(Inner(FlowRegion.Porous))));
            porous.Margin = new Thickness(6, 0, 0, 6);
            adds.Children.Add(porous);
            Palette.Children.Add(adds);
            Palette.Children.Add(SdkSwitch(Lang.T("Dünyanın parçaları akışta katı"), c.WorldSolids, v => Cfd("dünyanın parçaları", x => x.WorldSolids = v)));
            Palette.Children.Add(NumberField(Lang.T("En çok adım"), c.MaxSteps, v => Cfd("en çok adım", x => x.MaxSteps = (int)Math.Round(v)), 1000, 2_000_000, "0"));
            Palette.Children.Add(NumberField(Lang.T("Zamanda izle (s)"), c.Seconds, v => Cfd("izleme süresi", x => x.Seconds = v), 0, 1e5, "0.###"));

            var faults = WorldCfd.Faults(c);
            foreach (string f in faults)
            {
                var t = Note(Lang.T(f));
                t.SetResourceReference(TextBlock.ForegroundProperty, "B.Danger");
                Palette.Children.Add(t);
            }

            var run = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            var solve = Action(Lang.T("Çöz"), () => RunCfd(world), primary: true);
            solve.IsEnabled = faults.Length == 0 && _cfdCancel == null;
            run.Children.Add(solve);
            if (_cfdCancel is { } running)
            {
                var stop = Action(Lang.T("Durdur"), () => running.Cancel());
                stop.Margin = new Thickness(6, 0, 0, 6);
                run.Children.Add(stop);
            }

            var remove = Action(Lang.T("Kaldır"), () =>
            {
                _cfdCancel?.Cancel();
                _cfdAnswer = null;
                Edit(Lang.T("Akış kutusu kaldırıldı"), () => world.Cfd = null);
            });
            remove.Margin = new Thickness(6, 0, 0, 6);
            remove.SetResourceReference(StyleProperty, "Btn.Ghost");
            run.Children.Add(remove);
            Palette.Children.Add(run);
            if (_cfdStatus.Length > 0) Palette.Children.Add(Note(_cfdStatus));
            if (_cfdAnswer is { } answer) CfdResults(c, answer);
        }

        /// <summary>
        /// A first flow box: 200 × 40 × 40 mm on the ground where the view looks, air in at 0.02 m/s through x− (Re about 53 in
        /// the duct, which its 2.5 mm cells hold), out at x+.
        /// </summary>
        private WorldCfd DefaultCfd()
        {
            var p = Scene.DropPoint();
            double R(double x) => Math.Round(x, 3);
            return new WorldCfd
            {
                Min = new[] { R(p.X - 0.1), R(p.Y - 0.02), 0 }, Max = new[] { R(p.X + 0.1), R(p.Y + 0.02), 0.04 },
                Faces = { new WorldCfdFace { Face = "x_min", Kind = FlowFace.Velocity, VelocityMs = new[] { 0.02, 0, 0 } }, new WorldCfdFace { Face = "x_max", Kind = FlowFace.Pressure } },
            };
        }

        /// <summary>A point's three numbers on one row (shown and typed in mm, kept in metres).</summary>
        private FrameworkElement CfdTriple(string label, double[] metres, Action<int, double> set)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(156) });
            g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = (System.Windows.Media.Brush)FindResource("B.TextSecondary") });
            var boxes = new UniformGrid { Columns = 3 };
            for (int a = 0; a < 3; a++)
            {
                int k = a;
                var box = Pcb.PcbForms.Number(k < metres.Length ? Math.Round(metres[k] * 1000, 3) : 0, v => set(k, v / 1000), -1e7, 1e7, true);
                box.Margin = new Thickness(0, 0, k < 2 ? 3 : 0, 0);
                box.Padding = new Thickness(3, 4, 3, 4);
                boxes.Children.Add(box);
            }

            Grid.SetColumn(boxes, 1);
            g.Children.Add(boxes);
            return g;
        }

        /// <summary>The flow solved in the background, the world's parts as they stand in the document; Stop ends it.</summary>
        private void RunCfd(WorldDocument world)
        {
            if (world.Cfd is not { } c || _cfdCancel != null) return;
            var setup = c.Clone();
            Func<Vec3, bool>? solid = null;
            if (setup.WorldSolids)
            {
                var scene = WorldPhysics.Build(world, Scene.GeometryOf, null).Scene;
                solid = p => scene.IsInsideSolid(p);
            }

            _cfdCancel = new CancellationTokenSource();
            var token = _cfdCancel.Token;
            _cfdStatus = Lang.T("Çözülüyor…");
            BuildPalette();
            var started = DateTime.Now;
            Task.Run(() => setup.Run(solid, token), token).ContinueWith(t =>
            {
                _cfdCancel = null;
                if (t.IsCanceled || t.Exception?.InnerException is OperationCanceledException) _cfdStatus = Lang.T("Durduruldu.");
                else if (t.Exception != null) _cfdStatus = Lang.T("Çözülemedi: ") + Lang.T(t.Exception.InnerException?.Message ?? t.Exception.Message);
                else if (!double.IsFinite(t.Result.MaxSpeedMs))
                {
                    _cfdAnswer = null;
                    _cfdStatus = Lang.T("Akış ıraksadı: hücreleri küçültün ya da hızı düşürün.");
                }
                else
                {
                    _cfdAnswer = t.Result;
                    _cfdAnswerFor = world;
                    double s = (DateTime.Now - started).TotalSeconds;
                    _cfdStatus = t.Result.Converged
                        ? Lang.T($"Yakınsadı: {t.Result.Steps} adım, {s.ToString("0.0", CultureInfo.CurrentCulture)} s.")
                        : Lang.T($"Yakınsamadı: {t.Result.Steps} adım, {s.ToString("0.0", CultureInfo.CurrentCulture)} s.");
                }

                BuildPalette();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>
        /// The answer: each open face's flow into the box and its mean pressure, the pressure drop between them, the highest
        /// speed, the Reynolds number and the cell, and the mean pressure and the flow through each slice along x.
        /// </summary>
        private void CfdResults(WorldCfd c, CfdAnswer a)
        {
            Palette.Children.Add(Caption("Sonuç"));
            var rows = new System.Collections.Generic.List<(string, string?)>();
            foreach (var f in a.Faces.Where(f => f.Kind != FlowFace.Wall))
            {
                string label = CfdFaces.FirstOrDefault(x => x.Face == f.Face).Label ?? f.Face;
                rows.Add((label + " · Q", double.IsNaN(f.FlowM3s) ? "–" : SiValue.Format(f.FlowM3s * 1000, "L/s")));
                rows.Add((label + " · p", double.IsNaN(f.PressurePa) ? "–" : SiValue.Format(f.PressurePa, "Pa")));
            }

            rows.Add(("Basınç düşümü", double.IsNaN(a.PressureDropPa) ? "–" : SiValue.Format(a.PressureDropPa, "Pa")));
            if (!double.IsNaN(a.SheddingHz))
            {
                // a run followed in time: the vortices' frequency, Strouhal's number and the drop's swing
                rows.Add(("Kopma frekansı", SiValue.Format(a.SheddingHz, "Hz")));
                rows.Add(("Strouhal", a.Strouhal.ToString("0.###", CultureInfo.CurrentCulture)));
                if (!double.IsNaN(a.DropMean)) rows.Add(("Basınç düşümü (ort. ± yarım salınım)", SiValue.Format(a.DropMean, "Pa") + " ± " + SiValue.Format(a.DropSwing, "Pa")));
            }

            rows.Add(("En yüksek hız", SiValue.Format(a.MaxSpeedMs, "m/s")));
            rows.Add(("Reynolds", a.Reynolds.ToString(a.Reynolds >= 100 ? "0" : "0.#", CultureInfo.CurrentCulture)));
            rows.Add(("Hücre", a.CellMm.ToString("0.###", CultureInfo.CurrentCulture) + " mm"));
            Palette.Children.Add(Theme.InfoTable.Build(rows.ToArray()));

            int n = a.SlicePressureX.Length;
            if (n > 1)
            {
                double lo = Math.Min(c.Min[0], c.Max[0]), hi = Math.Max(c.Min[0], c.Max[0]);
                var xs = Enumerable.Range(0, n).Select(i => (lo + (hi - lo) * (i + 0.5) / n) * 1000).ToArray();
                var plot = new LinePlot { Height = 170, Margin = new Thickness(0, 6, 0, 4), Title = Lang.T("x boyunca"), XLabel = "x (mm)" };
                plot.Series.Add(new PlotSeries { Name = Lang.T("Basınç"), Unit = "Pa", Color = LinePlot.Palette[0], X = xs, Y = a.SlicePressureX });
                if (a.SliceFlowX.Length == n)
                    plot.Series.Add(new PlotSeries { Name = Lang.T("Debi"), Unit = "L/s", Color = LinePlot.Palette[2], X = xs, Y = a.SliceFlowX.Select(q => q * 1000).ToArray() });
                Palette.Children.Add(plot);
            }

            if (a.ProbeTimes.Length > 1 && a.ProbeCross.Length == a.ProbeTimes.Length)
            {
                var probe = new LinePlot { Height = 150, Margin = new Thickness(0, 6, 0, 4), Title = Lang.T("Ölçüm noktasında dik hız"), XLabel = "t (s)" };
                probe.Series.Add(new PlotSeries { Name = Lang.T("Dik hız"), Unit = "m/s", Color = LinePlot.Palette[0], X = a.ProbeTimes, Y = a.ProbeCross });
                Palette.Children.Add(probe);
            }

            foreach (string note in a.Notes) Palette.Children.Add(Note("• " + Lang.T(note)));
        }
    }
}
