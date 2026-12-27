using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotWin.Studio.Modeling;

namespace RobotWin.Studio.Pages
{
    public partial class ModelPage
    {
        /// <summary>
        /// Builds a demo model for screenshots / docs. <paramref name="demo"/>: "parts" (default),
        /// "edit", "boolean", "xray", "wire", "modal", "library", "empty".
        /// </summary>
        /// <summary>
        /// A demonstration document in the interface's language: its title and its objects' names were Turkish in an English
        /// picture (the parts list read "2WD chassis plate", the name box under it "2WD şasi plakası"), as the editor names
        /// what it adds in the interface's language.
        /// </summary>
        private void ShowDemo(ModelDocument d)
        {
            if (Shell.Lang.Current != "tr")
            {
                d.Title = Shell.Lang.T(d.Title);
                foreach (var o in d.Objects) o.Name = ModelEditor.Local(o.Name);
            }

            _ed.Load(d, null);
        }

        public void PrepareSnapshot(string? demo)
        {
            if (demo == "history-panel")   // [ui-cad-gecmis] the history demo, rolled back in its own panel
            {
                PrepareSnapshot("history");
                HistoryPanelSnapshot();
                return;
            }

            // [model-kutuphane] "add-panel[:search]": the Add panel with two groups open (or a search), as the + opens it
            if (demo != null && demo.StartsWith("add-panel", StringComparison.Ordinal))
            {
                _ed.Load(ModelEditor.NewDocument(), null);
                LibraryOpen.Add("chassis");
                LibraryOpen.Add("motion");
                ShowAddPanel(null);
                if (demo.Contains(':') && _addPanel?.Child is System.Windows.Controls.Border { Child: System.Windows.Controls.DockPanel { Children: var kids } } && kids[0] is System.Windows.Controls.TextBox box) box.Text = demo.Substring(demo.IndexOf(':') + 1);
                _addPanel?.Child?.UpdateLayout();
                App.SnapshotTarget = _addPanel?.Child as FrameworkElement;
                return;
            }

            // [occt] "cad:<file>": a STEP / IGES file imported through the Open CASCADE bridge (as File → Import does).
            if (demo != null && demo.StartsWith("cad:", StringComparison.OrdinalIgnoreCase))
            {
                _ed.Load(ModelEditor.NewDocument(), null);
                ImportMesh(demo.Substring(4));
                _vp.FrameAll();
                return;
            }

            demo = (demo ?? "parts").ToLowerInvariant();
            if (demo == "e2e")
            {
                RunEndToEnd();
                return;
            }

            if (demo is "view-part" or "view-part-edit" && Environment.GetEnvironmentVariable("ROBOTWIN_VIEW_PART") is { Length: > 0 } partFile)
            {
                // [agir-parca] a part file brought in, then turned for a second and a half: how long the import and a frame take
                _ed.Load(ModelEditor.NewDocument(), null);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                ImportMesh(partFile);
                string log = FormattableString.Invariant($"import: {clock.ElapsedMilliseconds} ms, {_ed.Doc.Objects.Sum(o => o.LocalMesh().Faces.Count)} faces\n");
                if (demo == "view-part-edit")
                {
                    clock.Restart();
                    _ed.ToggleEditMode();
                    log += FormattableString.Invariant($"edit mode: {clock.ElapsedMilliseconds} ms\n");
                }

                Dispatcher.BeginInvoke(new Action(() => _vp.TurnCheck(report =>
                {
                    if (E2eLogPath != null) System.IO.File.WriteAllText(E2eLogPath, log + report);
                })), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                return;
            }

            if (demo is "pie-view" or "pie-tools" or "pie-corner")
            {
                // [parca-pasta] a pie of the part page held open, one of its items lit (pie-corner: opened in the view's corner, whole all the same)
                _ed.Load(ModelEditor.NewDocument(), null);
                var part = new ModelObject { Name = Shell.Lang.T("Kutu") };
                part.SetMesh(PrimitiveBuilder.Box(60, 40, 30));
                _ed.Doc.Add(part);
                _ed.Select(part.Id);
                _vp.Rebuild();
                _vp.FrameAll();
                if (demo != "pie-view") _ed.ToggleEditMode();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    OpenPie(demo == "pie-view" ? ViewPie() : ToolPie(), System.Windows.Input.Key.Z, demo == "pie-corner" ? new Point(_vp.ActualWidth - 12, _vp.ActualHeight - 12) : new Point(_vp.ActualWidth * 0.5, _vp.ActualHeight * 0.42));
                    _pie!.LightToward(new Vector(60, 0));
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                return;
            }

            if (demo == "view-nav" || demo == "view-floor")
            {
                // [yaklasma] [izgara-ufuk] the wheel's zoom on a box with the orbit's middle behind it, and the floor seen from low over it
                _ed.Load(ModelEditor.NewDocument(), null);
                var box = new ModelObject { Name = Shell.Lang.T("Kutu") };
                box.SetMesh(PrimitiveBuilder.Box(60, 40, 30));
                _ed.Doc.Add(box);
                _vp.Rebuild();
                _vp.FrameAll();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    string log = _vp.NavigationCheck(demo == "view-floor");
                    if (E2eLogPath != null) System.IO.File.WriteAllText(E2eLogPath, log);
                }), System.Windows.Threading.DispatcherPriority.Loaded);
                return;
            }

            if (demo == "empty")
            {
                _vp.FrameAll();
                return;
            }

            if (demo == "laminate")
            {
                // [kompozit] Pages/ModelPage.Laminate.cs: a 200 x 50 x 1 mm plate made as the cross-ply the panel starts with
                _ed.Load(ModelEditor.NewDocument(), null);
                var plate = new ModelObject { Name = Shell.Lang.T("Plaka"), Material = "KARBON" };
                plate.SetMesh(PrimitiveBuilder.Box(200, 50, 1));
                plate.Laminate = new RobotTwin.CoreSim.Analysis.Studies.PartLaminate
                {
                    Plies = { new() { AngleDeg = 0 }, new() { AngleDeg = 90 }, new() { AngleDeg = 90 }, new() { AngleDeg = 0 } },
                    N = new[] { 100.0, 0, 0 },
                };
                _ed.Doc.Add(plate);
                _ed.Select(plate.Id);
                _vp.Rebuild();
                _vp.FrameAll();
                Dispatcher.BeginInvoke(new Action(() => ScrollPropsTo(Environment.GetEnvironmentVariable("ROBOTWIN_SCROLL_TO") ?? "Laminat")), System.Windows.Threading.DispatcherPriority.Loaded);
                return;
            }

            if (demo.StartsWith("study", StringComparison.Ordinal))
            {
                // [part-study] "study[:disp|:sf][:compare]": a steel bar held at one end and pushed at the other, solved
                // (":compare": beside the aluminium one in two views); [d5-6] "study:freq", "study:transient": shaken, knocked
                _ed.Load(ModelEditor.NewDocument(), null);
                // ":end", ":mid": the panel scrolled to its foot or its middle (a long result's rows)
                bool toEnd = demo.EndsWith(":end", StringComparison.Ordinal), toMid = demo.EndsWith(":mid", StringComparison.Ordinal);
                if (toEnd || toMid) demo = demo.Substring(0, demo.Length - 4);
                bool compare = demo.EndsWith(":compare", StringComparison.Ordinal);
                string kind = compare ? demo.Substring(0, demo.Length - ":compare".Length) : demo;
                StudyForSnapshot(kind.EndsWith(":disp", StringComparison.Ordinal) ? "disp" : kind.EndsWith(":sf", StringComparison.Ordinal) ? "sf" : kind.EndsWith(":life", StringComparison.Ordinal) ? "life" : kind.EndsWith(":set", StringComparison.Ordinal) ? "set" : kind.EndsWith(":residual", StringComparison.Ordinal) ? "residual" : kind.EndsWith(":quality", StringComparison.Ordinal) ? "quality" : kind.EndsWith(":temp", StringComparison.Ordinal) ? "temp" : kind.EndsWith(":mode", StringComparison.Ordinal) ? "mode" : kind.Contains(":topology") ? "density" : "mises", compare,
                    kind.Contains(":freq") ? PartStudy.Frequency : kind.Contains(":transient") ? PartStudy.Transient
                    : kind.EndsWith(":buckling", StringComparison.Ordinal) ? PartStudy.Buckling : kind.Contains(":plastic") ? PartStudy.Plastic : kind.Contains(":topology") ? PartStudy.Topology : kind.Contains(":random") ? PartStudy.RandomVibration : kind.Contains(":crack") ? PartStudy.Crack : PartStudy.Static,
                    kind.Contains(":large"), kind.Contains(":loads"), kind.Contains(":cases"), kind.Contains(":table"), kind.Contains(":world"), kind.Contains(":bolt"), kind.Contains(":move"), kind.Contains(":layers"), kind.Contains(":glass"));
                // [topoloji] "study:topology:add": the part the densities leave added beside the bar
                if (demo.EndsWith(":topology:add", StringComparison.Ordinal) && _studyResult?.TopologyPart is { } topologyPart && StudyTarget is { } bar)
                    AddTopologyPart(bar, topologyPart);
                _vp.FrameAll();
                if (demo.Contains(":layers", StringComparison.Ordinal)) ShowPropsTab("material");
                if (toEnd) Dispatcher.BeginInvoke(new Action(() => _studyPane?.ScrollToEnd()), System.Windows.Threading.DispatcherPriority.Loaded);
                if (demo.Contains(":drag", StringComparison.Ordinal)) Dispatcher.BeginInvoke(new Action(DragLoads), System.Windows.Threading.DispatcherPriority.Loaded);
                if (toMid) Dispatcher.BeginInvoke(new Action(() => _studyPane?.ScrollToVerticalOffset(_studyPane.ScrollableHeight / 2)), System.Windows.Threading.DispatcherPriority.Loaded);
                return;
            }

            if (demo is "params" or "params-part")
            {
                // [param] A plate driven by named values: its width, height, hole place and thickness follow them.
                var pd = new ModelDocument
                {
                    Title = "Parametrik plaka",
                    Parameters = new System.Collections.Generic.List<ModelParameter>
                    {
                        new ModelParameter { Name = "genislik", Expression = "80" },
                        new ModelParameter { Name = "yukseklik", Expression = "genislik / 2" },
                        new ModelParameter { Name = "kalinlik", Expression = "4" },
                        new ModelParameter { Name = "delik_x", Expression = "genislik * 3 / 4" },
                        new ModelParameter { Name = "vida", Expression = "3,2" }
                    }
                };
                var pp = ModelOps.AddPrimitive(pd, PrimitiveKind.Extrude);
                pp.Name = "Parametrik plaka";
                pp.Color = "#2E9E6E";
                var shapes = new Sketch2D { Outer = SketchShape.Rect(40, 20) };
                shapes.Holes.Add(SketchShape.Circle(5, 10, 0));
                shapes.Constrained = ConstrainedSketch.From(shapes);
                var dims = shapes.Constrained.Dimensions.ToList();
                dims.First(d => d.Kind == SketchConstraintKind.Length).Expression = "genislik";
                dims.Where(d => d.Kind == SketchConstraintKind.Length).Skip(1).First().Expression = "yukseklik";
                dims.First(d => d.Kind == SketchConstraintKind.HorizontalDistance).Expression = "delik_x";
                dims.First(d => d.Kind == SketchConstraintKind.Diameter).Expression = "vida";
                pp.Primitive!.Sketch = shapes;
                pp.Primitive.Expressions = new System.Collections.Generic.Dictionary<string, string> { ["h"] = "kalinlik" };
                ModelParameters.Apply(pd);
                ShowDemo(pd);
                _openUses.Clear();
                if (demo == "params") _openUses.Add("genislik");
                if (demo == "params-part") _ed.Select(pp.Id);
                else _ed.Select(null);
                _vp.FrameAll();
                if (demo == "params-part")
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        foreach (var g in Props.Children.OfType<System.Windows.Controls.Grid>())
                        {
                            if (g.Children.OfType<System.Windows.Controls.TextBlock>().FirstOrDefault()?.Text != "Profil ölçüleri") continue;
                            g.BringIntoView(new Rect(0, 0, 10, 900));
                            break;
                        }
                    }), DispatcherPriority.Loaded);
                }

                return;
            }

            if (demo is "sketch" or "sketch-editor" or "sketch-menu" or "sketch-draw" or "sketch-fillet" or "sketch-mirror" or "sketch-trim" or "sketch-pattern" or "sketch-curves")
            {
                // [sketch] A motor bracket drawn as a dimensioned sketch: a 50 × 40 plate with a round end tangent to its
                // sides, a bolt hole and a bearing seat round the end's centre, fully constrained; extruded 6 mm.
                var bracket = new ModelDocument { Title = "Ölçülü eskiz" };
                var plate = ModelOps.AddPrimitive(bracket, PrimitiveKind.Extrude);
                plate.Name = "Motor braketi";
                plate.Primitive!.Set("h", 6);
                plate.Color = "#3B82C4";
                plate.Primitive.Sketch = new Sketch2D { Constrained = ConstrainedSketch.Bracket() };
                plate.Primitive.Sketch.Constrained.Solve();
                plate.Primitive.Sketch.ApplyConstrained();
                ShowDemo(bracket);
                _ed.Select(plate.Id);
                _vp.FrameAll();
                if (demo is "sketch-editor" or "sketch-menu" or "sketch-draw" or "sketch-fillet" or "sketch-mirror" or "sketch-trim" or "sketch-pattern" or "sketch-curves")
                {
                    var start = demo is "sketch-draw" or "sketch-fillet" or "sketch-mirror" or "sketch-trim" or "sketch-pattern" or "sketch-curves" ? new ConstrainedSketch() : plate.Primitive.Sketch.Constrained;
                    var editor = new SketchEditorWindow(Window.GetWindow(this), start, _ => { });
                    editor.Show();
                    if (demo == "sketch-menu")
                    {
                        editor.UpdateLayout();
                        editor.Commands.SelectAll!();
                        Shell.MenuPicture.Over(editor, editor.Commands, new Point(620, 260));
                    }

                    if (demo == "sketch-curves")
                    {
                        // [curves] a cam-like outline: a spline over three points closed by a line, an ellipse window in it,
                        // and a closed spline beside it
                        editor.UpdateLayout();
                        editor.Script(new (string, double, double, string?)[]
                        {
                            ("spline", -30, 0, null), ("spline", -15, 18, null), ("spline", 10, 22, null), ("spline", 30, 0, null), ("end", 0, 0, null),
                            ("line", 30, 0, null), ("line", -30, 0, null), ("end", 0, 0, null),
                            ("ellipse", 0, 8, null), ("ellipse", 10, 8, null), ("ellipse", 0, 12, null),
                            ("spline", 40, -5, null), ("spline", 55, -2, null), ("spline", 52, 12, null), ("spline", 40, 10, null), ("spline", 40, -5, null),
                            ("select", 60, 30, null)
                        });
                        editor.UpdateLayout();
                        App.SnapshotTarget = editor.Content as FrameworkElement;
                        return;
                    }

                    if (demo == "sketch-trim")
                    {
                        // [sketch-trim] a hash of lines: the middle of the top one trimmed out, the left stub run on to the right post
                        editor.UpdateLayout();
                        editor.Script(new (string, double, double, string?)[]
                        {
                            ("line", -30, 10, null), ("line", 30, 10, null), ("end", 0, 0, null),
                            ("line", -10, 20, null), ("line", -10, -20, null), ("end", 0, 0, null),
                            ("line", 10, 20, null), ("line", 10, -20, null), ("end", 0, 0, null),
                            ("line", -30, -10, null), ("line", -20, -10, null), ("end", 0, 0, null),
                            ("trim", 0, 10, null), ("extend", -21, -10, null),
                            ("circle", 0, 0, null), ("circle", 15, 0, null), ("trim", 0, -15, null),   // a circle across the hash: its bottom piece trimmed out
                            ("select", 40, 40, null)
                        });
                        editor.UpdateLayout();
                        App.SnapshotTarget = editor.Content as FrameworkElement;
                        return;
                    }

                    if (demo == "sketch-pattern")
                    {
                        // [sketch-pattern] a row of four 6 mm holes at a 12 mm pitch, and six bolt holes round a centre
                        editor.UpdateLayout();
                        SketchEditorWindow.PatternDefaults(4, 12, 0, 360);
                        editor.Script(new (string, double, double, string?)[]
                        {
                            ("circle", -30, -15, null), ("circle", -27, -15, null),
                            ("select", -27, -15, null), ("relate", 0, 0, "Doğrusal çoğalt")
                        });
                        SketchEditorWindow.PatternDefaults(6, 12, 0, 360);
                        editor.Script(new (string, double, double, string?)[]
                        {
                            ("construction", 0, 0, null), ("circle", 20, 12, null), ("circle", 32, 12, null), ("construction", 0, 0, null),
                            ("circle", 32, 12, null), ("circle", 34.5, 12, null),
                            ("select", 34.5, 12, null), ("add", 20, 12, null), ("relate", 0, 0, "Dairesel çoğalt"),
                            ("select", -30, -15, null)
                        });
                        editor.UpdateLayout();
                        App.SnapshotTarget = editor.Content as FrameworkElement;
                        return;
                    }

                    if (demo == "sketch-mirror")
                    {
                        // [sketch-mirror] a construction axis, half a roof and a window beside it, mirrored across
                        editor.UpdateLayout();
                        editor.Script(new (string, double, double, string?)[]
                        {
                            ("construction", 0, 0, null), ("line", 0, -20, null), ("line", 0, 30, null), ("end", 0, 0, null), ("construction", 0, 0, null),
                            ("line", 0, 20, null), ("line", 25, 0, null), ("line", 25, -15, null), ("end", 0, 0, null),
                            ("circle", 10, 0, null), ("circle", 13, 0, null),
                            ("select", 12.5, 10, null), ("add", 25, -7.5, null), ("add", 13, 0, null), ("add", 0, 5, null), ("relate", 0, 0, "Aynala")
                        });
                        editor.UpdateLayout();
                        App.SnapshotTarget = editor.Content as FrameworkElement;
                        return;
                    }

                    if (demo == "sketch-fillet")
                    {
                        // [sketch-fillet] a 60 × 30 rectangle: its top right corner rounded and its bottom right chamfered (3 mm), the last corner left picked
                        editor.UpdateLayout();
                        editor.Script(new (string, double, double, string?)[]
                        {
                            ("rect", -30, -15, null), ("rect", 30, 15, null),
                            ("select", 30, 15, null), ("relate", 0, 0, "Köşe radyüsü"),
                            ("select", 30, -15, null), ("relate", 0, 0, "Pah"),
                            ("select", -30, 15, null)
                        });
                        editor.UpdateLayout();
                        App.SnapshotTarget = editor.Content as FrameworkElement;   // the editor itself is the picture
                        return;
                    }

                    if (demo == "sketch-draw")
                    {
                        // Drawn as a user would: a rough 60 × 30 rectangle, a circle in it, the bottom given 64 mm, the
                        // circle 10 mm, its centre level with the rectangle's left corner (the log says how it came out).
                        editor.UpdateLayout();
                        editor.Script(new (string, double, double, string?)[]
                        {
                            ("rect", -30, -15, null), ("rect", 31, 16, null),
                            ("circle", 0.2, 0.4, null), ("circle", 6, 0.4, null),
                            ("select", 0, -15, null), ("relate", 0, 0, "Uzunluk"), ("value", 0, 0, "64"),
                            ("select", 6.2, 0.4, null), ("relate", 0, 0, "Çap"), ("value", 0, 0, "10"),
                            ("select", 45, 40, null)
                        });
                        var r = editor.Result;
                        string log = Environment.GetEnvironmentVariable("ROBOTWIN_SNAPSHOT_LOG") ?? "";
                        if (log.Length > 0)
                        {
                            var sk = editor.Current;
                            File.AppendAllText(log, $"sketch-draw: {r?.State} serbestlik {r?.Freedom}; " + string.Join(" ", sk.Points.Select(p => $"{p.Id}({p.X:0.###},{p.Y:0.###})")) +
                                "; " + string.Join(" ", sk.Constraints.Select(c => $"{c.Id}:{c.Kind}:{c.A}:{c.B}:{c.Value:0.###}")) + Environment.NewLine);
                        }
                    }

                    string? shot = Environment.GetCommandLineArgs().SkipWhile(a => a != "--snapshot").Skip(1).FirstOrDefault();
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (shot != null && editor.Content is FrameworkElement content && content.ActualWidth > 0)
                        {
                            var bmp = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth + content.Margin.Left + content.Margin.Right),
                                (int)Math.Ceiling(content.ActualHeight + content.Margin.Top + content.Margin.Bottom), 96, 96, PixelFormats.Pbgra32);
                            bmp.Render(content);
                            var png = new PngBitmapEncoder();
                            png.Frames.Add(BitmapFrame.Create(bmp));
                            using var file = File.Create(Path.ChangeExtension(shot, null) + "-sketch.png");
                            png.Save(file);
                        }

                        editor.Close();
                    }), DispatcherPriority.ApplicationIdle);
                }

                return;
            }

            var doc = new ModelDocument { Title = "2WD araç gövdesi" };
            switch (demo)
            {
                case "cut":
                case "cutedit":
                {
                    // a tube sliced at an angle, the top piece lifted and turned; a block with loop cuts and a hollow shell
                    var tube = ModelOps.AddPrimitive(doc, PrimitiveKind.Tube);
                    tube.Name = "Boru";
                    tube.Primitive!.Set("do", 50);
                    tube.Primitive.Set("di", 34);
                    tube.Primitive.Set("h", 70);
                    tube.Color = "#3B82C4";
                    tube.Transform.Position = new Vec3(-45, 0, 35);
                    var top = ModelOps.Slice(doc, tube, new Vec3(-45, 0, 42), new Vec3(0.45, 0, 1))!;
                    top.Name = "Boru (üst parça)";
                    top.Transform.Position = new Vec3(-52, 0, 58);
                    top.Transform.Rotation = new Vec3(0, -24, 0);

                    var block = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    block.Name = "Kutu";
                    block.Primitive!.Set("x", 60);
                    block.Primitive.Set("y", 40);
                    block.Primitive.Set("z", 30);
                    block.Transform.Position = new Vec3(45, 0, 15);
                    ModelOps.ConvertToMesh(block);
                    var mesh = block.LocalMesh().Clone();
                    int t0 = Enumerable.Range(0, mesh.Faces.Count).First(f => mesh.FaceNormal(f).Z > 0.9);
                    var tf = mesh.Faces[t0];
                    MeshCut.LoopCut(mesh, tf[0], tf[1], 3);
                    // open the top (all quads of the cut top face) and give the walls 2.5 mm: a tray
                    MeshEdit.DeleteFaces(mesh, Enumerable.Range(0, mesh.Faces.Count).Where(f => mesh.FaceNormal(f).Z > 0.9).ToList());
                    MeshCut.Solidify(mesh, 2.5);
                    block.SetMesh(mesh);

                    // a block with every edge chamfered (Ctrl+B)
                    var bev = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    bev.Name = "Pahlı blok";
                    bev.Primitive!.Set("x", 36);
                    bev.Primitive.Set("y", 36);
                    bev.Primitive.Set("z", 24);
                    bev.Transform.Position = new Vec3(5, -62, 12);
                    bev.Color = "#D9A441";
                    ModelOps.ConvertToMesh(bev);
                    var bm = bev.LocalMesh().Clone();
                    MeshCut.Bevel(bm, bm.Edges(), 4);
                    bev.SetMesh(bm);
                    ShowDemo(doc);
                    if (demo == "cutedit")
                    {
                        _ed.Select(block.Id);
                        _ed.ToggleEditMode();
                        _ed.SetElementMode(ElementMode.Edge);
                    }
                    else
                    {
                        _ed.Select(tube.Id);
                        _ed.Select(top.Id, true);
                    }

                    break;
                }

                case "edit":
                case "editv":
                {
                    var box = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    box.Primitive!.Set("x", 60);
                    box.Primitive.Set("y", 40);
                    box.Primitive.Set("z", 20);
                    box.Transform.Position = new Vec3(0, 0, 10);
                    ModelOps.ConvertToMesh(box);
                    var mesh = box.LocalMesh().Clone();
                    MeshEdit.Subdivide(mesh);
                    int top = Enumerable.Range(0, mesh.Faces.Count).Where(f => mesh.FaceNormal(f).Z > 0.9).OrderBy(f => mesh.FaceCenter(f).X + mesh.FaceCenter(f).Y).First();
                    var r = MeshEdit.InsetFaces(mesh, new[] { top }, 3);
                    MeshEdit.ExtrudeFaces(mesh, r.Faces, 12);
                    box.SetMesh(mesh);
                    box.Name = "Gövde";
                    ShowDemo(doc);
                    _ed.Select(box.Id);
                    _ed.ToggleEditMode();
                    _ed.SetElementMode(ElementMode.Face);
                    var em = _ed.EditMesh!;
                    var topFaces = Enumerable.Range(0, em.Faces.Count).Where(f => em.FaceNormal(f).Z > 0.9 && em.FaceCenter(f).Z > 15).ToList();
                    _ed.SelectElements(Array.Empty<int>(), topFaces, false);
                    if (demo == "editv") _ed.SetElementMode(ElementMode.Vertex);

                    _ed.Tool = ModelTool.Move;
                    SetTool(ModelTool.Move);
                    break;
                }

                case "ball":
                case "ball-edges":   // [bos-cizgi] a ball (it has no sharp edge) with the edges shown
                {
                    var ball = ModelOps.AddPrimitive(doc, PrimitiveKind.Sphere);
                    ball.Color = "#3B82C4";
                    ShowDemo(doc);
                    SetWireOverlay(true);
                    break;
                }

                case "drawing":   // [kesit-gorunus] Pages/ModelPage.Drawing.cs
                    DrawingSnapshot(doc);
                    break;

                case "edithole":   // [duz-kenar] a plate with holes, its edges in edit mode
                {
                    var plate = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    plate.Primitive!.Set("x", 80);
                    plate.Primitive.Set("y", 50);
                    plate.Primitive.Set("z", 8);
                    var tools = new System.Collections.Generic.List<ModelObject>();
                    foreach (var (x, y, d) in new[] { (-28.0, 0.0, 12.0), (0.0, 0.0, 26.0), (28.0, 12.0, 8.0), (28.0, -12.0, 8.0) })
                    {
                        var drill = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
                        drill.Primitive!.Set("d", d);
                        drill.Primitive.Set("h", 30);
                        drill.Transform.Position = new Vec3(x, y, 0);
                        tools.Add(drill);
                    }

                    ModelOps.Boolean(doc, plate, tools, BooleanOp.Difference);
                    ModelOps.ConvertToMesh(plate);
                    ShowDemo(doc);
                    _ed.Select(plate.Id);
                    _ed.ToggleEditMode();
                    _ed.SetElementMode(ElementMode.Edge);
                    break;
                }

                case "boolean":
                case "section":   // [section] the plate and its bearing boss cut through the middle
                case "section-props":   // [section-props] and the cut's properties
                {
                    var plate = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    plate.Name = "Motor plakası";
                    plate.Primitive!.Set("x", 90);
                    plate.Primitive.Set("y", 60);
                    plate.Primitive.Set("z", 6);
                    plate.Primitive.Set("fillet", 2);
                    plate.Color = "#3B82C4";
                    var cut = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
                    cut.Primitive!.Set("d", 30);   // the bearing seat goes in it
                    cut.Primitive.Set("h", 20);
                    cut.Transform.Position = new Vec3(0, 0, 3);
                    var tools = new[] { cut }.ToList();
                    for (int i = 0; i < 4; i++)
                    {
                        var h = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
                        h.Primitive!.Set("d", 3.2);
                        h.Primitive.Set("h", 20);
                        h.Primitive.Set("seg", 24);
                        h.Transform.Position = new Vec3((i % 2 == 0 ? -1 : 1) * 36, (i < 2 ? -1 : 1) * 22, 3);
                        tools.Add(h);
                    }

                    var slot = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    slot.Primitive!.Set("x", 30);
                    slot.Primitive.Set("y", 8);
                    slot.Primitive.Set("z", 3);
                    slot.Transform.Position = new Vec3(0, 22, 6);
                    tools.Add(slot);
                    ModelOps.Boolean(doc, plate, tools, BooleanOp.Difference);
                    var boss = ModelOps.AddPrimitive(doc, PrimitiveKind.Tube);
                    boss.Name = "Yatak yuvası";
                    boss.Primitive!.Set("do", 30);
                    boss.Primitive.Set("di", 22);
                    boss.Primitive.Set("h", 12);
                    boss.Transform.Position = new Vec3(0, 0, 8.5);
                    boss.Color = "#E0A030";
                    ShowDemo(doc);
                    _ed.Select(plate.Id);
                    _ed.WireOverlay = true;
                    _ed.Notify(ModelChange.All);
                    _ed.Status($"Fark: 'Motor plakası' (6 araç) · {plate.LocalMesh().Faces.Count} yüz · kapalı (su geçirmez)");
                    if (demo is "section" or "section-props") ShowSection(SectionAxis.Y, 0);
                    if (demo == "section-props") OnSectionProps(this, new RoutedEventArgs());
                    break;
                }

                case "rib":   // [rib] an L bracket standing up, a 4 mm rib in its corner from (5, 30) to (30, 5), open in its history
                {
                    var outline = new System.Collections.Generic.List<Vec2> { new Vec2(0, 0), new Vec2(40, 0), new Vec2(40, 5), new Vec2(5, 5), new Vec2(5, 40), new Vec2(0, 40) };
                    var bracket = ModelOps.AddMesh(doc, PrimitiveBuilder.Extrude(outline, new System.Collections.Generic.List<System.Collections.Generic.List<Vec2>>(), 24), "L braket");
                    bracket.Color = "#3B82C4";
                    bracket.Transform.Rotation = new Vec3(90, 0, 0);
                    var bz = bracket.LocalMesh().Bounds;
                    double mz = (bz.Min.Z + bz.Max.Z) / 2;
                    ModelFeatures.AddRib(bracket, new Vec3(5, 30, mz), new Vec3(30, 5, mz), Vec3.UnitZ, 4);
                    ShowDemo(doc);
                    _openFeature = (bracket.Id, 0);
                    _ed.Select(bracket.Id);
                    _vp.FrameAll();
                    ScrollPropsTo("Özellik geçmişi");
                    break;
                }

                case "bevel":   // [d10-6] a box whose four top edges are rounded 4 mm as a feature of its history, open there
                {
                    var box = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    box.Primitive!.Set("x", 60);
                    box.Primitive.Set("y", 40);
                    box.Primitive.Set("z", 20);
                    box.Color = "#3B82C4";
                    var m = box.LocalMesh();
                    double top = m.Bounds.Max.Z;
                    var edges = m.Edges().Where(e => System.Math.Abs(m.Vertices[e.A].Z - top) < 1e-6 && System.Math.Abs(m.Vertices[e.B].Z - top) < 1e-6).ToList();
                    ModelFeatures.AddBevel(box, m, edges, 4, 8);
                    ShowDemo(doc);
                    _openFeature = (box.Id, 0);
                    _ed.Select(box.Id);
                    _vp.FrameAll();
                    ScrollPropsTo("Özellik geçmişi");
                    break;
                }

                case "history":   // [history] a block with a shaft groove cut, a boss joined and a counterbored hole: three editable features
                case "history-check":   // [d10-7] and a fourth, a cut that misses the part: marked, with its reason
                {
                    var block = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    block.Name = "Yatak gövdesi";
                    block.Color = "#3B82C4";
                    block.Primitive!.Set("x", 60);
                    block.Primitive.Set("y", 40);
                    block.Primitive.Set("z", 20);
                    block.Transform.Position = new Vec3(0, 0, 10);
                    var groove = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
                    groove.Name = "Mil yuvası";
                    groove.Primitive!.Set("d", 14);
                    groove.Primitive.Set("h", 50);
                    groove.Transform.Rotation = new Vec3(90, 0, 0);
                    groove.Transform.Position = new Vec3(-12, 0, 20);
                    var boss = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
                    boss.Name = "Göbek";
                    boss.Primitive!.Set("d", 18);
                    boss.Primitive.Set("h", 12);
                    boss.Transform.Position = new Vec3(16, 0, 25);
                    ModelFeatures.AddBoolean(doc, block, new[] { groove }, BooleanOp.Difference);
                    ModelFeatures.AddBoolean(doc, block, new[] { boss }, BooleanOp.Union);
                    ModelFeatures.AddHole(doc, block, new Vec3(16, 0, 31), Vec3.UnitZ, new DrillSpec { Type = HoleType.Counterbore, Size = "M4" });
                    if (demo == "history-check")
                    {
                        var stray = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder);
                        stray.Name = "Kaçan delik";
                        stray.Primitive!.Set("d", 6);
                        stray.Primitive.Set("h", 30);
                        stray.Transform.Position = new Vec3(70, 0, 10);   // beside the block, not in it
                        ModelFeatures.AddBoolean(doc, block, new[] { stray }, BooleanOp.Difference);
                    }

                    ShowDemo(doc);
                    _openFeature = demo == "history-check" ? null : (block.Id, 0);
                    _ed.Select(block.Id);
                    _vp.FrameAll();
                    ScrollPropsTo("Özellik geçmişi");
                    break;
                }

                case "proportional":   // [proportional] a flat sheet's middle point lifted 12 mm, its 20 mm round following: smooth and sharp falloff
                {
                    PolyMesh Sheet(ProportionalFalloff falloff)
                    {
                        var m = new PolyMesh();
                        const int n = 24;
                        for (int j = 0; j <= n; j++)
                            for (int i = 0; i <= n; i++) m.AddVertex(new Vec3(-30 + 60.0 * i / n, -30 + 60.0 * j / n, 0));
                        for (int j = 0; j < n; j++)
                            for (int i = 0; i < n; i++) m.AddFace(j * (n + 1) + i, j * (n + 1) + i + 1, (j + 1) * (n + 1) + i + 1, (j + 1) * (n + 1) + i);
                        int mid = n / 2 * (n + 1) + n / 2;
                        var w = MeshProportional.Weights(m.Vertices, new[] { mid }, 20, falloff);
                        m.Vertices[mid] += new Vec3(0, 0, 12);
                        foreach (var kv in w) m.Vertices[kv.Key] = MeshProportional.Blend(m.Vertices[kv.Key], m.Vertices[kv.Key] + new Vec3(0, 0, 12), kv.Value);
                        return m;
                    }

                    var smooth = ModelOps.AddMesh(doc, Sheet(ProportionalFalloff.Smooth), "Yumuşak");
                    smooth.Transform.Position = new Vec3(-35, 0, 0);
                    smooth.Color = "#3B82C4";
                    var sharp = ModelOps.AddMesh(doc, Sheet(ProportionalFalloff.Sharp), "Keskin");
                    sharp.Transform.Position = new Vec3(35, 0, 0);
                    sharp.Color = "#E0A030";
                    ShowDemo(doc);
                    _ed.Select(smooth.Id);
                    _vp.FrameAll();
                    break;
                }

                case "spin":   // [spin] a V-groove pulley spun a whole turn from its profile, and an L profile spun 270°
                {
                    PolyMesh Profile(params (double R, double Z)[] pts)
                    {
                        var m = new PolyMesh();
                        var ids = pts.Select(q => m.AddVertex(new Vec3(q.R, 0, q.Z))).ToArray();
                        m.AddFace(ids);
                        return m;
                    }

                    var pulley = Profile((4, 0), (12, 0), (12, 2), (9, 5), (12, 8), (12, 10), (4, 10));
                    MeshSpin.Spin(pulley, new[] { 0 }, Array.Empty<(int, int)>(), Vec3.Zero, Vec3.UnitZ, 360, 48);
                    var a1 = ModelOps.AddMesh(doc, pulley, "Kasnak");
                    a1.Transform.Position = new Vec3(-20, 0, 0);
                    a1.Color = "#E0A030";
                    var ell = Profile((8, 0), (14, 0), (14, 3), (11, 3), (11, 12), (8, 12));
                    MeshSpin.Spin(ell, new[] { 0 }, Array.Empty<(int, int)>(), Vec3.Zero, Vec3.UnitZ, 270, 18);
                    var a2 = ModelOps.AddMesh(doc, ell, "Yarım flanş");
                    a2.Transform.Position = new Vec3(20, 0, 0);
                    a2.Color = "#3B82C4";
                    ShowDemo(doc);
                    _ed.Select(a1.Id);
                    _vp.FrameAll();
                    break;
                }

                case "boundary":   // [boundary] the bottle, square to its ends, and the same profiles running on through them
                {
                    var bottle = ModelOps.AddPrimitive(doc, PrimitiveKind.Boundary, -30, 0);
                    bottle.Name = "Şişe (uçlarda dik)";
                    bottle.Color = "#3B82C4";
                    var vase = ModelOps.AddPrimitive(doc, PrimitiveKind.Boundary, 30, 0);
                    vase.Name = "Vazo (uçlar serbest)";
                    vase.Primitive!.Set("normal", 0);
                    vase.Primitive.Sections = new System.Collections.Generic.List<Sketch2D>
                    {
                        new Sketch2D { Outer = SketchShape.Circle(30) }, new Sketch2D { Outer = SketchShape.Circle(40) }, new Sketch2D { Outer = SketchShape.Circle(18) }, new Sketch2D { Outer = SketchShape.Circle(26) }
                    };
                    vase.Primitive.Heights = new System.Collections.Generic.List<double> { 0, 20, 45, 60 };
                    vase.Color = "#E0A030";
                    ShowDemo(doc);
                    _ed.Select(bottle.Id);
                    _vp.FrameAll();
                    break;
                }

                case "wrap":   // [wrap] a nameplate embossed round a shaft, and the same plate debossed into another
                {
                    ModelObject Shaft(double x, double depth, string name, string colour)
                    {
                        var shaft = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder, x, 0);
                        shaft.Primitive!.Set("d", 30);
                        shaft.Primitive.Set("h", 36);
                        shaft.Primitive.Set("seg", 96);
                        shaft.Name = name;
                        shaft.Color = colour;
                        var plate = PrimitiveSchema.Create(PrimitiveKind.Wrap);
                        plate.Set("d", 30);
                        plate.Set("depth", depth);
                        shaft.Features = new System.Collections.Generic.List<ModelFeature> { new ModelFeature { Name = PrimitiveSchema.Name(PrimitiveKind.Wrap), Kind = depth > 0 ? FeatureKind.Join : FeatureKind.Cut, Primitive = plate } };
                        return shaft;
                    }

                    var embossed = Shaft(-25, 1.5, "Kabartma", "#8E98A8");
                    Shaft(25, -1.2, "Oyma", "#3B82C4");
                    ShowDemo(doc);
                    _ed.Select(embossed.Id);
                    _vp.FrameAll();
                    break;
                }

                case "helix":   // [helix] a compression spring with closed ends, an open coil and a tight one
                {
                    var spring = ModelOps.AddPrimitive(doc, PrimitiveKind.Helix);
                    spring.Name = "Basma yayı";
                    spring.Color = "#8E98A8";
                    var coil = ModelOps.AddPrimitive(doc, PrimitiveKind.Helix, 35, 0);
                    coil.Name = "Açık sarım";
                    coil.Primitive!.Set("closed", 0);
                    coil.Primitive.Set("pitch", 8);
                    coil.Primitive.Set("turns", 4);
                    coil.Color = "#E0A030";
                    var tight = ModelOps.AddPrimitive(doc, PrimitiveKind.Helix, -35, 0);
                    tight.Name = "Çekme yayı";
                    tight.Primitive!.Set("d", 14);
                    tight.Primitive.Set("wire", 1.6);
                    tight.Primitive.Set("pitch", 1.7);
                    tight.Primitive.Set("turns", 14);
                    tight.Primitive.Set("closed", 0);
                    tight.Color = "#3B82C4";
                    ShowDemo(doc);
                    _ed.Select(spring.Id);
                    _vp.FrameAll();
                    break;
                }

                case "refgeom":   // [refgeom] a bracket mirrored across a tilted reference plane; four pins round a reference axis
                {
                    var bracket = ModelOps.AddPrimitive(doc, PrimitiveKind.Wedge, 28, 18);
                    bracket.Name = "Braket";
                    bracket.Color = "#3B82C4";
                    var plane = ModelReferences.Add(doc, ReferenceKind.Plane, new Vec3(0, 10, 15), new Vec3(1, 0.35, 0), size: 50);
                    ModelReferences.MirrorCopy(doc, new[] { bracket }, plane).Single().Color = "#3B82C4";
                    var pin = ModelOps.AddPrimitive(doc, PrimitiveKind.Cylinder, 18, -40);
                    pin.Primitive!.Set("d", 6);
                    pin.Primitive.Set("h", 14);
                    pin.Transform.Position = new Vec3(18, -40, 7);
                    pin.Name = "Pim";
                    pin.Color = "#E87A2C";
                    var axis = ModelReferences.Add(doc, ReferenceKind.Axis, new Vec3(0, -40, 10), Vec3.UnitZ, size: 40);
                    ModelReferences.ArrayCircular(doc, new[] { pin }, 4, 360, axis).ForEach(c => c.Color = "#E87A2C");
                    ModelReferences.PointAt(doc, new Vec3(0, -40, 0));
                    ShowDemo(doc);
                    _ed.Select(plane.Id);
                    _vp.FrameAll();
                    break;
                }

                case "loft":   // [loft] a square base into a round top, and a twisted one beside it
                {
                    var funnel = ModelOps.AddPrimitive(doc, PrimitiveKind.Loft);
                    funnel.Name = "Geçiş";
                    funnel.Color = "#3B82C4";
                    var twist = ModelOps.AddPrimitive(doc, PrimitiveKind.Loft, 45, 0);
                    twist.Name = "Burulmuş";
                    twist.Primitive!.Sketch2 = new Sketch2D { Outer = SketchShape.Rect(30, 30) };
                    twist.Primitive.Set("twist", 90);
                    twist.Color = "#E87A2C";
                    var handle = ModelOps.AddPrimitive(doc, PrimitiveKind.Sweep, 0, 50);   // [sweep] a bent bar beside them
                    handle.Name = "Kulp";
                    handle.Color = "#2E9E6B";
                    ShowDemo(doc);
                    _ed.Select(funnel.Id);
                    _vp.FrameAll();
                    break;
                }

                case "fillet":   // [fillet] a block rounded all round and a plate with two rounded edges, next to a chamfered one
                {
                    var round = PrimitiveBuilder.Box(30, 30, 30);
                    MeshCut.Bevel(round, round.Edges(), 5, 8);
                    var a = ModelOps.AddMesh(doc, round, "Yuvarlatılmış blok");
                    a.Transform.Position = new Vec3(-25, 0, 15);
                    a.Color = "#3B82C4";
                    var plate = PrimitiveBuilder.Box(40, 30, 10);
                    var top = plate.Edges().Where(x => plate.Vertices[x.A].Z > 4.9 && plate.Vertices[x.B].Z > 4.9 && Math.Abs(plate.Vertices[x.A].Y - plate.Vertices[x.B].Y) < 1e-9).ToList();
                    MeshCut.Bevel(plate, top, 4, 8);
                    var b = ModelOps.AddMesh(doc, plate, "Radyüslü plaka");
                    b.Transform.Position = new Vec3(20, 0, 5);
                    b.Color = "#E0A030";
                    var chamfer = PrimitiveBuilder.Box(20, 20, 20);
                    MeshCut.Bevel(chamfer, chamfer.Edges(), 3);
                    var c = ModelOps.AddMesh(doc, chamfer, "Pahlı blok");
                    c.Transform.Position = new Vec3(0, 32, 10);
                    ShowDemo(doc);
                    _ed.Select(a.Id);
                    _ed.WireOverlay = true;
                    _ed.Notify(ModelChange.All);
                    _ed.Status("Radyüs: 5 mm, 8 parça (blok) · 4 mm iki kenar (plaka) · pah 3 mm");
                    break;
                }

                case "draft":   // [analysis] a moulded cover: tapered boss, straight walls, an off-centre hole, coloured by each analysis
                case "curvature":
                case "symmetry":
                {
                    var cover = ModelOps.AddMesh(doc, PrimitiveBuilder.Box(60, 40, 8), "Kapak");
                    cover.Transform.Position = new Vec3(0, 0, 4);
                    cover.Color = "#9AA4B2";
                    var boss = ModelOps.AddMesh(doc, PrimitiveBuilder.Cone(9, 7, 12, 48), "Konik çıkıntı");
                    boss.Transform.Position = new Vec3(14, 0, 14);
                    boss.Color = "#9AA4B2";
                    var knob = ModelOps.AddMesh(doc, PrimitiveBuilder.Sphere(5, 32, 16), "Topuz");
                    knob.Transform.Position = new Vec3(-16, -8, 10);
                    knob.Color = "#9AA4B2";
                    HoleWizard.Drill(doc, cover, new Vec3(-18, 10, 8), Vec3.UnitZ, new DrillSpec { Type = HoleType.Clearance, Size = "M4" });
                    ShowDemo(doc);
                    _ed.Notify(ModelChange.All);
                    ShowAnalysis(demo == "draft" ? AnalysisMode.Draft : demo == "curvature" ? AnalysisMode.Curvature : AnalysisMode.Symmetry);
                    if (demo == "symmetry")
                    {
                        AnalysisX.IsChecked = true;
                        UpdateAnalysis();
                    }

                    break;
                }

                case "measure":   // [measure] a plate with a clearance hole: its wall clicked (Ø, centre) and then the top face (angle)
                {
                    var plate = ModelOps.AddMesh(doc, PrimitiveBuilder.Box(40, 30, 8), "Plaka");
                    plate.Transform.Position = new Vec3(0, 0, 4);
                    plate.Color = "#3B82C4";
                    HoleWizard.Drill(doc, plate, new Vec3(0, 0, 8), Vec3.UnitZ, new DrillSpec { Type = HoleType.Clearance, Size = "M6" });
                    ShowDemo(doc);
                    _ed.Notify(ModelChange.All);
                    _ed.Tool = ModelTool.Measure;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _vp.UpdateLayout();
                        if (_vp.FirstHoleForSnapshot(plate.Id) is not { } h) return;
                        // the far wall, the one that faces the camera through the opening
                        var away = _vp.Cam.Forward - h.Axis * _vp.Cam.Forward.Dot(h.Axis);
                        var across = away.Length > 1e-9 ? away.Normalized() : h.Axis.Cross(Vec3.UnitX).Normalized();
                        var wall = h.Center + across * (h.Radius * 0.98);
                        // look at the wall from inside the hole's opening: a point a little below the top, seen from above-ish
                        var up = h.Axis.Dot(_vp.Cam.Forward) < 0 ? h.Axis : h.Axis * -1;   // towards the opening the camera looks into
                        if (_vp.Cam.Project(wall + up * (h.Depth * 0.4)) is var (sa, _, oka) && oka) _vp.MeasureClick(sa);
                        if (_vp.Cam.Project(new Vec3(15, 10, 8)) is var (sb, _, okb) && okb) _vp.MeasureClick(sb);
                    }), System.Windows.Threading.DispatcherPriority.Background);
                    break;
                }

                case "measure-face":   // [e-cad-olcum] the same plate's top clicked once: its area and outline (hole included), in centimetres
                {
                    var plate = ModelOps.AddMesh(doc, PrimitiveBuilder.Box(40, 30, 8), "Plaka");
                    plate.Transform.Position = new Vec3(0, 0, 4);
                    plate.Color = "#3B82C4";
                    HoleWizard.Drill(doc, plate, new Vec3(0, 0, 8), Vec3.UnitZ, new DrillSpec { Type = HoleType.Clearance, Size = "M6" });
                    Shell.AppSettings.Current.Units = "cm";   // this run's settings only: the unit followed
                    ShowDemo(doc);
                    _ed.Notify(ModelChange.All);
                    _ed.Tool = ModelTool.Measure;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _vp.UpdateLayout();
                        if (_vp.Cam.Project(new Vec3(15, 10, 8)) is var (s, _, ok) && ok) _vp.MeasureClick(s);
                    }), System.Windows.Threading.DispatcherPriority.Background);
                    break;
                }

                case "massprops-own":   // [e-cad-olcum] a block turned 30° about Z: its mass properties along its own axes
                {
                    var block = ModelOps.AddMesh(doc, PrimitiveBuilder.Box(60, 20, 10), "Blok");
                    block.Transform.Position = new Vec3(10, 5, 5);
                    block.Transform.Rotation = new Vec3(0, 0, 30);
                    block.Material = "ALÜMİNYUM";
                    ShowDemo(doc);
                    _ed.Select(block.Id);
                    _ed.Notify(ModelChange.All);
                    Dispatcher.BeginInvoke(new Action(() => ShowMassProperties(ModelMeasure.Of(_ed.Doc, block), block.Name, _ed.Doc.WorldMatrix(block), ownFirst: true)),
                        System.Windows.Threading.DispatcherPriority.Loaded);
                    break;
                }

                case "holes":   // [holes] a motor plate with four wizard holes, cut through them by the section view
                case "holes-dialog":
                {
                    var plate = ModelOps.AddMesh(doc, PrimitiveBuilder.Box(70, 40, 8), "Motor plakası");
                    plate.Transform.Position = new Vec3(0, 0, 4);
                    plate.Color = "#3B82C4";
                    var kinds = new[] { HoleType.Counterbore, HoleType.Countersink, HoleType.Insert, HoleType.Tapped, HoleType.Clearance };
                    for (int i = 0; i < kinds.Length; i++)
                        HoleWizard.Drill(doc, plate, new Vec3(-26 + i * 13, 0, 8), Vec3.UnitZ, new DrillSpec { Type = kinds[i], Size = i == 2 ? "M4" : "M3" });
                    ShowDemo(doc);
                    _ed.Select(plate.Id);
                    _ed.WireOverlay = true;
                    _ed.Notify(ModelChange.All);
                    _ed.Status("Delikler: silindir başlı, havşa başlı, gömme somun, kılavuz, geçiş");
                    if (demo == "holes") ShowSection(SectionAxis.Y, 0);
                    else OpenHoleWizard();
                    break;
                }

                case "print":
                case "print-turned":
                {
                    // [print] A cap on a stem, printed cap up: the cap's underside needs support; the cap down, none.
                    var stem = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    stem.Name = "Mantar tutucu";
                    stem.Primitive!.Set("x", 12);
                    stem.Primitive.Set("y", 12);
                    stem.Primitive.Set("z", 24);
                    stem.Transform.Position = new Vec3(0, 0, 12);
                    var cap = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    cap.Primitive!.Set("x", 40);
                    cap.Primitive.Set("y", 40);
                    cap.Primitive.Set("z", 5);
                    cap.Transform.Position = new Vec3(0, 0, 26);
                    ModelOps.Boolean(doc, stem, new[] { cap }.ToList(), BooleanOp.Union);
                    stem.Material = "PLA";
                    stem.Color = "#E87A2C";
                    ShowDemo(doc);
                    _ed.Select(stem.Id);
                    if (demo == "print-turned") _ed.Do("Baskı yönü", () => TurnDown(stem, new Vec3(0, 0, 1)));   // as its button does
                    _propsTab = "analysis";   // [props-tabs] the print check's category
                    _ed.Notify(ModelChange.All);
                    // The inspector scrolled to the print checks.
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        foreach (var g in Props.Children.OfType<System.Windows.Controls.Grid>())
                        {
                            if (g.Children.OfType<System.Windows.Controls.TextBlock>().FirstOrDefault()?.Text != "3B baskı") continue;
                            g.BringIntoView(new Rect(0, 0, 10, 900));
                            break;
                        }
                    }), DispatcherPriority.Loaded);
                    break;
                }

                case "regions":   // [mesh-bolge] a lid on a thin band: the band a flexible region, the lid's faces picked for a second one
                case "regions-object":
                {
                    var lid = ModelOps.AddPrimitive(doc, PrimitiveKind.Box);
                    lid.Name = "Kapaklı kutu kapağı";
                    lid.Primitive!.Set("x", 80);
                    lid.Primitive.Set("y", 40);
                    lid.Primitive.Set("z", 2);
                    lid.Transform.Position = new Vec3(0, 0, 1);
                    lid.Material = "PETG";
                    lid.Color = "#5B8DEF";
                    ModelOps.ConvertToMesh(lid);
                    var m = lid.LocalMesh().Clone();
                    MeshEdit.Subdivide(m);
                    MeshEdit.Subdivide(m);
                    MeshEdit.Subdivide(m);
                    lid.SetMesh(m);
                    var band = Enumerable.Range(0, m.Faces.Count).Where(f => Math.Abs(m.FaceCenter(f).X) < 6).ToList();
                    lid.Regions = new System.Collections.Generic.List<MeshRegion> { new MeshRegion { Name = "Menteşe", Faces = band, Material = "PP", Thickness = 0.0004 } };
                    ShowDemo(doc);
                    _ed.Select(lid.Id);
                    if (demo == "regions")
                    {
                        _ed.ToggleEditMode();
                        _ed.SetElementMode(ElementMode.Face);
                        var em = _ed.EditMesh!;
                        _ed.SelectElements(Array.Empty<int>(), Enumerable.Range(0, em.Faces.Count).Where(f => em.FaceCenter(f).X > 25 && em.FaceNormal(f).Z > 0.9).ToList(), false);
                    }

                    _ed.Notify(ModelChange.All);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        // the regions section at the top of the properties' scroll (found by its fold tag)
                        var head = Props.Children.OfType<FrameworkElement>().FirstOrDefault(x => x.Tag as string == "fold:Esnek bölgeler"
                            || (x.Tag as string == "fold-head" && x.DataContext is string key && key.EndsWith(":Esnek bölgeler", StringComparison.Ordinal)));
                        DependencyObject? up = Props;
                        while (up != null && up is not System.Windows.Controls.ScrollViewer) up = VisualTreeHelper.GetParent(up);
                        if (head != null && up is System.Windows.Controls.ScrollViewer sv)
                            sv.ScrollToVerticalOffset(sv.VerticalOffset + head.TransformToAncestor(sv).Transform(new Point(0, 0)).Y - 8);
                    }), DispatcherPriority.ApplicationIdle);
                    break;
                }

                default:
                {
                    var chassis = RobotParts.Insert(doc, "chassis-2wd", 0, 0)[0];
                    chassis.Transform.Z = 24 + 3 / 2.0 + 0.0;
                    chassis.Transform.Position = new Vec3(0, 0, 30);
                    var servo = RobotParts.Insert(doc, "sg90-bracket", 40, 0)[0];
                    servo.Transform.Position = new Vec3(45, -12, 33);
                    var box = RobotParts.Insert(doc, "enclosure", 0, 0);
                    box[0].Transform.Position = new Vec3(-25, 0, 33 + 17.5);
                    box[0].Primitive!.Set("z", 30);
                    box[0].Transform.Position = new Vec3(-25, 0, 33 + 15);
                    box[1].Transform.Position = new Vec3(-25, 0, 33 + 30 + 18);
                    foreach (int side in new[] { -1, 1 })
                    {
                        var hub = RobotParts.Insert(doc, "wheel-hub", 0, 0)[0];
                        hub.Transform.Position = new Vec3(30, side * 62, 12);
                        hub.Transform.RX = side * -90;
                        var tire = ModelOps.AddPrimitive(doc, PrimitiveKind.Torus);
                        tire.Name = "Lastik";
                        tire.Primitive!.Set("dm", 50);
                        tire.Primitive.Set("dt", 12);
                        tire.Transform.Position = new Vec3(30, side * 64, 12);
                        tire.Transform.RX = 90;
                        tire.Color = "#2A2D34";
                        tire.Material = "KAUÇUK";
                        tire.SmoothShading = true;
                    }

                    var lb = RobotParts.Insert(doc, "l-bracket", 0, 0)[0];
                    lb.Transform.Position = new Vec3(-62, -40, 33);
                    lb.Transform.RZ = 90;
                    var caster = ModelOps.AddPrimitive(doc, PrimitiveKind.Sphere);
                    caster.Name = "Sarhoş teker";
                    caster.Primitive!.Set("d", 14);
                    caster.Transform.Position = new Vec3(-57, 0, 7);
                    caster.Color = "#B8BCC4";
                    caster.Material = "ÇELİK";
                    caster.SmoothShading = true;
                    ShowDemo(doc);
                    _ed.Select(chassis.Id);
                    if (demo == "xray") _ed.Shading = ShadingMode.XRay;
                    if (demo == "wire") _ed.Shading = ShadingMode.Wireframe;
                    SetTool(ModelTool.Move);
                    if (demo == "library") _dock?.Reveal("library");
                    _ed.Notify(ModelChange.All);
                    _ed.Status("2WD şasi seçili · Özellikler panelinden ölçüleri değiştirin, G ile taşıyın");
                    break;
                }
            }

            _vp.Cam.Yaw = Math.PI / 2 - 0.62;
            _vp.Cam.Pitch = 0.52;
            _vp.FrameAll();
            _vp.Cam.Distance *= demo == "edit" ? 0.95 : 0.82;
            _vp.UpdateCamera();
            if (demo == "modal")
            {
                var c = _vp.Cam.ProjectPoint(_vp.Cam.Target);
                _vp.StartModal(ModalKind.Move, new Point(c.X, c.Y), false, 0);
                _vp.SimulateModal(new Point(c.X + 120, c.Y + 10));
            }

            if (demo == "gizmo-turn" && (_ed.SelectedRoots().FirstOrDefault() ?? _ed.Doc.Objects.FirstOrDefault()) is { } turned)
            {
                _ed.Select(turned.Id);
                // [gizmo] the Z ring dragged by 60°: the front halves, the swept sector and the angle, as in Montaj and Dünya
                _ed.Tool = ModelTool.Rotate;
                var pivot = _ed.Doc.WorldMatrix(turned).Translation;
                var c = _vp.Cam.ProjectPoint(pivot);
                var from = new Point(c.X + 78, c.Y);
                _vp.StartModal(ModalKind.Rotate, from, true, 2);
                double a = Math.Atan2(from.Y - c.Y, from.X - c.X) - Math.PI / 3;
                _vp.SimulateModal(new Point(c.X + 78 * Math.Cos(a), c.Y + 78 * Math.Sin(a)));
            }

            if (demo is "assembly" or "assembly-again" && (_main ?? Window.GetWindow(this) as MainWindow) is { } mw)
            {
                // [assembly] Every part of the model goes to the project's Montaj as a body of its own; sent again, they update.
                _ed.Select(null);
                SendToAssembly();
                if (demo == "assembly-again") SendToAssembly();
                mw.ProjectAssembly(create: false, show: true);
            }
        }

        /// <summary>Path of the e2e log (set by <see cref="RunSnapshot"/>).</summary>
        private static string? _e2eLog;

        /// <summary>[yuk-oklari] "study:drag": the bar's 100 N taken by its arrow and pulled to twice, its dot turned onto −Y, each kept, then let go with Escape; what came of it to the log.</summary>
        private void DragLoads()
        {
            var log = new System.Text.StringBuilder();
            var view = _vp.Loads;
            StudyLoad Now() => StudyOf(StudyTarget)!.Loads[0];
            void Say(string what, bool ok) => log.AppendLine((ok ? "OK   " : "FAIL ") + what + $": {Now().Magnitude:0.###} N along {Now().X:0.###}, {Now().Y:0.###}, {Now().Z:0.###}");
            var (dot, from, to) = view.ArrowOf(0);
            Point Middle(Point a, Point b) => new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
            var along = to - from;
            along.Normalize();
            bool held = view.Grab(Middle(from, to));
            view.Pull(Middle(from, to) + along * 60, false);
            view.Drop(true);
            Say("pulled 60 pixels", held && Now().Magnitude == 200 && Now().Z == -1);
            UpdateLayout();
            Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);   // drawn again
            (dot, from, _) = view.ArrowOf(0);
            var at = new RobotTwin.CoreSim.Mechanics.Vec3(50, 0, 0);
            var way = _vp.Cam.ProjectPoint(at - RobotTwin.CoreSim.Mechanics.Vec3.UnitY * (_vp.Cam.PixelSize(at) * 96));
            held = view.Grab(dot);
            view.Pull(way, false);
            view.Drop(true);
            Say("dot turned", held && Now().Magnitude == 200 && Now().Y == -1 && Now().X == 0 && Now().Z == 0);
            UpdateLayout();
            Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);   // drawn again
            (_, from, to) = view.ArrowOf(0);
            held = view.Grab(Middle(from, to));
            view.Pull(Middle(from, to) + new Vector(40, 25), false);
            view.Drop(false);
            Say("put back", held && Now().Magnitude == 200);
            if (_e2eLog != null) File.WriteAllText(_e2eLog, log.ToString());
        }

        /// <summary>Where the e2e log goes when the page is rendered inside MainWindow.</summary>
        public static string? E2eLogPath
        {
            get => _e2eLog;
            set => _e2eLog = value;
        }

        /// <summary>Scripted walk through the main features using the real editor, viewport and page code (--fault e2e).</summary>
        private void RunEndToEnd()
        {
            var log = new System.Text.StringBuilder();
            int failures = 0;
            void Check(string what, bool ok, string detail = "")
            {
                if (!ok) failures++;
                log.AppendLine((ok ? "OK   " : "FAIL ") + what + " " + detail);
            }

            string tmp = Path.Combine(Path.GetTempPath(), "rwmodel_e2e_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                _ed.Load(new ModelDocument { Title = "E2E" }, null);
                var box = _ed.AddPrimitive(PrimitiveKind.Box, new Vec3(0, 0, 0));
                var cyl = _ed.AddPrimitive(PrimitiveKind.Cylinder, new Vec3(0, 0, 0));
                cyl.Primitive!.Set("d", 8);
                cyl.Primitive.Set("h", 40);
                _ed.Select(cyl.Id);
                _ed.Select(box.Id, true);
                _ed.Boolean(BooleanOp.Difference);
                Check("boolean difference", _ed.Doc.Objects.Count == 1 && box.LocalMesh().IsClosed, "faces=" + box.LocalMesh().Faces.Count);
                _ed.Undo();
                Check("undo boolean", _ed.Doc.Objects.Count == 2);
                _ed.Redo();
                var b2 = _ed.Doc.Objects.Single();
                Check("redo boolean", _ed.Doc.Objects.Count == 1 && b2.LocalMesh().Faces.Count > 6);

                // modal move along X by mouse
                _ed.Select(b2.Id);
                var c = _vp.Cam.ProjectPoint(_vp.Cam.Target);
                double x0 = b2.Transform.X;
                _vp.StartModal(ModalKind.Move, c, false, 0);
                _vp.SimulateModal(new Point(c.X + 80, c.Y));
                _vp.ConfirmModal();
                Check("modal move X", Math.Abs(b2.Transform.X - x0) > 1 && Math.Abs(b2.Transform.Y) < 1e-9, "x=" + b2.Transform.X.ToString("0.###", CultureInfo.InvariantCulture));
                _ed.Undo();
                Check("undo move", Math.Abs(_ed.Doc.Objects.Single().Transform.X - x0) < 1e-9);

                // rotate about Z by mouse, then cancel
                b2 = _ed.Doc.Objects.Single();
                _ed.Select(b2.Id);
                _vp.StartModal(ModalKind.Rotate, new Point(c.X + 100, c.Y), false, 2);
                _vp.SimulateModal(new Point(c.X, c.Y - 100));
                double rotating = b2.Transform.RZ;
                _vp.CancelModal();
                Check("rotate preview + cancel", Math.Abs(rotating) > 1 && Math.Abs(_ed.Doc.Objects.Single().Transform.RZ) < 1e-9, "preview rz=" + rotating.ToString("0.#", CultureInfo.InvariantCulture));

                // edit mode: inset + extrude of the top face
                b2 = _ed.Doc.Objects.Single();
                _ed.Select(b2.Id);
                _ed.ToggleEditMode();
                _ed.SetElementMode(ElementMode.Face);
                var em = _ed.EditMesh!;
                int top = Enumerable.Range(0, em.Faces.Count).Where(f => em.FaceNormal(f).Z > 0.9).OrderByDescending(f => em.FaceArea(f)).First();
                double v0 = em.Volume();
                var onTop = _vp.Cam.ProjectPoint(_ed.Doc.WorldMatrix(b2).Apply(em.FaceCenter(top)));
                _vp.EditClick(onTop, false);
                Check("a click takes the whole flat face", _ed.SelFaces.Count > 1 && Math.Abs(_ed.SelFaces.Sum(em.FaceArea) - (20 * 20 - Math.PI * 16)) < 1, _ed.SelFaces.Count + " pieces, " + _ed.SelFaces.Sum(em.FaceArea).ToString("0.#") + " mm²");
                _vp.EditClick(onTop, false);
                Check("another takes its piece", _ed.SelFaces.Count == 1, _ed.SelFaces.Count.ToString());
                _ed.SelectElements(Array.Empty<int>(), new[] { top }, false);
                var ps = _vp.Cam.ProjectPoint(_ed.Doc.WorldMatrix(b2).Apply(em.FaceCenter(top)));
                _vp.StartModal(ModalKind.Inset, ps);
                _vp.SimulateModal(new Point(ps.X + 15, ps.Y));
                _vp.ConfirmModal();
                Check("inset", _ed.EditMesh!.IsClosed && Math.Abs(_ed.EditMesh.Volume() - v0) < 1e-6, "faces=" + _ed.EditMesh.Faces.Count);
                _vp.StartModal(ModalKind.Extrude, ps);
                _vp.SimulateModal(new Point(ps.X, ps.Y - 60));
                _vp.ConfirmModal();
                Check("extrude", _ed.EditMesh!.IsClosed && _ed.EditMesh.Volume() > v0 + 1, "vol " + v0.ToString("0") + " -> " + _ed.EditMesh.Volume().ToString("0"));
                _ed.SetElementMode(ElementMode.Vertex);
                _ed.SelectAll();
                _vp.StartModal(ModalKind.Scale, new Point(ps.X + 50, ps.Y));
                _vp.SimulateModal(new Point(ps.X + 100, ps.Y));
                _vp.ConfirmModal();
                Check("edit scale", _ed.EditMesh!.IsClosed);
                _ed.Subdivide();
                Check("subdivide", _ed.EditMesh!.IsClosed);
                _ed.RecalculateNormals();
                _ed.ToggleEditMode();
                Check("exit edit", _ed.Mode == EditorMode.Object && _ed.Doc.Objects.Single().LocalMesh().IsClosed);
                _ed.Undo();
                Check("undo returns to edit mode", _ed.Mode == EditorMode.Edit);
                _ed.Redo();
                if (_ed.Mode == EditorMode.Edit) _ed.ToggleEditMode();

                // copies, mirror, arrays, join
                _ed.Select(_ed.Doc.Objects[0].Id);
                _ed.DuplicateSelected();
                _ed.CommitChange("dup");
                Check("duplicate", _ed.Doc.Objects.Count == 2);
                _ed.MirrorCopy(RobotTwin.CoreSim.Modeling.Axis.X);
                Check("mirror copy", _ed.Doc.Objects.Count == 3);
                _ed.ArrayCircular(4, 360, RobotTwin.CoreSim.Modeling.Axis.Z, Vec3.Zero);
                Check("circular array", _ed.Doc.Objects.Count == 6);
                _ed.ArrayLinear(3, new Vec3(0, 40, 0));
                Check("linear array", _ed.Doc.Objects.Count >= 8, "n=" + _ed.Doc.Objects.Count);
                _ed.SelectAll();
                _ed.Join();
                Check("join", _ed.Doc.Objects.Count == 1);

                // parts
                foreach (var t in RobotParts.All.Where(t => t.Id != "enclosure-lid")) _ed.AddPart(t.Id, new Vec3(0, 0, 0));
                Check("parts added", _ed.Doc.Objects.Count == 1 + RobotParts.All.Count, "n=" + _ed.Doc.Objects.Count);
                var chassis = _ed.Doc.Objects.First(o => o.Primitive != null && o.Primitive.Template == "chassis-2wd");
                chassis.Primitive!.Set("l", 180);
                Check("part param", Math.Abs(chassis.LocalMesh().Bounds.Size.X - 180) < 1e-6);

                // save / load
                string file = Path.Combine(tmp, "e2e.rwmodel");
                _ed.Doc.Save(file);
                var back = ModelDocument.Load(file);
                Check("save/load", back.Objects.Count == _ed.Doc.Objects.Count && back.ToJson() == _ed.Doc.ToJson());

                // export / import
                string stl = Path.Combine(tmp, "e2e.stl");
                ModelOps.ToMeshModel(_ed.Doc, new[] { chassis }, "chassis").Save(stl);
                ImportMesh(stl);
                var imported = _ed.Doc.Objects.Last();
                double expect = ModelMeasure.Of(_ed.Doc, chassis).VolumeMm3;
                double got = ModelMeasure.Of(_ed.Doc, imported).VolumeMm3;
                Check("STL export/import", Math.Abs(expect - got) < expect * 1e-4 && imported.LocalMesh().IsClosed, expect.ToString("0") + " vs " + got.ToString("0") + " mm3");

                // send to world
                _ed.Select(chassis.Id);
                var wo = SendToWorld();
                Check("send to world", wo != null && wo.Kind == RobotTwin.CoreSim.Sandbox.WorldObjectKind.Model && wo.MassKg > 0 && wo.Mesh != null,
                    wo == null ? "" : wo.Name + " " + (wo.MassKg * 1000)?.ToString("0.#", CultureInfo.InvariantCulture) + " g, " + RobotTwin.CoreSim.Mechanics.MeshModel.FromEmbedded(wo.Mesh!).TriangleCount + " tris");
                Check("world contains it", wo != null && Shell.Workspace.Current.ActiveWorld?.Objects.Contains(wo) == true);

                // cutting tools on a fresh block: knife in edit mode, loop cut, solidify, then slice in object mode
                _ed.Load(new ModelDocument { Title = "Kesme araçları" }, null);
                var blk = _ed.AddPrimitive(PrimitiveKind.Box, new Vec3(0, 0, 0));
                _ed.Select(blk.Id);
                _vp.FrameAll();
                Point Screen(Vec3 local) => _vp.Cam.ProjectPoint(_ed.Doc.WorldMatrix(blk).Apply(local));
                var mid = Screen(blk.LocalMesh().Bounds.Center);
                double blockVolume = blk.LocalMesh().Volume();

                _ed.ToggleEditMode();
                _ed.SetElementMode(ElementMode.Vertex);
                _ed.DeselectAll();
                var cm = _ed.EditMesh!;
                int topFace = Enumerable.Range(0, cm.Faces.Count).Where(f => cm.FaceNormal(f).Z > 0.9).OrderByDescending(f => cm.FaceArea(f)).First();
                var tf = cm.Faces[topFace];
                int faces1 = cm.Faces.Count;
                var edgeMid = Screen((cm.Vertices[tf[0]] + cm.Vertices[tf[1]]) / 2);
                _vp.StartModal(ModalKind.LoopCut, edgeMid);
                _vp.SimulateClick(edgeMid);
                Check("loop cut", _ed.EditMesh!.IsClosed && _ed.EditMesh.Faces.Count > faces1 && Math.Abs(_ed.EditMesh.Volume() - blockVolume) < 1e-6,
                    "faces " + faces1 + " -> " + _ed.EditMesh.Faces.Count);
                var loopVerts = new System.Collections.Generic.HashSet<int>(_ed.SelVerts);
                var lm = _ed.EditMesh!;
                var loopEdge = lm.Edges().First(e => loopVerts.Contains(e.A) && loopVerts.Contains(e.B));
                _ed.DeselectAll();
                _vp.SelectLoopAt(Screen((lm.Vertices[loopEdge.A] + lm.Vertices[loopEdge.B]) / 2), false);
                Check("alt+click loop select", _ed.SelVerts.SetEquals(loopVerts), "selected " + _ed.SelVerts.Count + " of " + loopVerts.Count);
                _ed.SelectElements(new[] { loopEdge.A }, Array.Empty<int>(), false);
                _ed.SelectLinked();
                Check("select linked", _ed.SelVerts.Count == _ed.EditMesh!.Vertices.Count);
                _ed.Undo();

                // [tut-surukle] the same edge pressed, dragged and let go a quarter along it: the loop stands there, its lengths written; typed, where the number says
                Vec3 ea = cm.Vertices[tf[0]], eb = cm.Vertices[tf[1]];
                double edge = (eb - ea).Length;
                double Along(int v) => (_ed.EditMesh!.Vertices[v] - ea).Dot((eb - ea).Normalized());
                _vp.StartModal(ModalKind.LoopCut, edgeMid);
                _vp.SimulateDrag(edgeMid, Screen(ea + (eb - ea) * 0.25));
                Check("loop cut dragged", _ed.SelVerts.Count == 4 && _ed.SelVerts.All(v => Math.Abs(Along(v) - edge * 0.25) < edge * 0.01), string.Join(" ", _ed.SelVerts.Select(v => Along(v).ToString("0.###", CultureInfo.InvariantCulture))) + " of " + edge.ToString("0.###", CultureInfo.InvariantCulture));
                _ed.Undo();
                _vp.StartModal(ModalKind.LoopCut, Screen(ea + (eb - ea) * 0.3));
                _vp.SimulateTyped("3.5");
                _vp.ConfirmModal();
                Check("loop cut typed", _ed.SelVerts.Count == 4 && _ed.SelVerts.All(v => Math.Abs(Along(v) - 3.5) < 1e-9));
                _ed.Undo();

                // [tut-surukle] a tool in hand does nothing until the part is pressed; a click that drags nothing leaves it in hand
                _ed.SetElementMode(ElementMode.Face);
                _ed.SelectElements(Array.Empty<int>(), new[] { topFace }, false);
                var topAt = Screen(cm.FaceCenter(topFace));
                _vp.Arm(ModalKind.Extrude);
                _vp.SimulateDrag(topAt, topAt);
                Check("in hand", !_vp.IsModal && Math.Abs(_ed.EditMesh!.Volume() - blockVolume) < 1e-9 && _vp.ModalHeader != null, _vp.ModalHeader ?? "-");
                _vp.SimulateDrag(topAt, new Point(topAt.X, topAt.Y - 40));
                Check("pressed and dragged", !_vp.IsModal && _vp.ModalHeader == null && _ed.EditMesh!.IsClosed && _ed.EditMesh.Volume() > blockVolume * 1.01, "vol " + blockVolume.ToString("0") + " -> " + _ed.EditMesh!.Volume().ToString("0"));
                _ed.Undo();

                // [tut-surukle] the view turned under a running operator: it keeps what it had, and goes on from there
                foreach (var kind in new[] { ModalKind.Extrude, ModalKind.Inset, ModalKind.Move, ModalKind.Scale, ModalKind.Rotate })
                {
                    _ed.SelectElements(Array.Empty<int>(), new[] { topFace }, false);
                    _vp.StartModal(kind, new Point(topAt.X + 70, topAt.Y));
                    _vp.SimulateModal(new Point(topAt.X + 78, topAt.Y - 9));
                    var was = _ed.EditMesh!.Vertices.ToArray();
                    _vp.SimulateTurn(0.7, 0.15, new Point(topAt.X - 30, topAt.Y + 44));
                    double jumped = _ed.EditMesh!.Vertices.Zip(was, (a, b) => (a - b).Length).Max();
                    _vp.CancelModal();
                    _vp.SimulateTurn(-0.7, -0.15, topAt);
                    Check("view turned during " + kind, was.Length >= 8 && jumped < 1e-6, "moved " + jumped.ToString("0.0e0", CultureInfo.InvariantCulture) + " mm");
                }

                // [ortadan-olcek] the handle in the middle shrinks as far as it grows; an axis's own goes with the pointer
                foreach (var (name, axis, from, to, share) in new[]
                         {
                             ("middle left", -1, new Vector(4, 2), new Vector(-96, 2), 0.5), ("middle down", -1, new Vector(0, 0), new Vector(0, 300), 0.125),
                             ("middle right", -1, new Vector(4, 2), new Vector(104, 2), 2.0), ("axis out", 0, new Vector(80, 0), new Vector(120, 55), 1.5),
                             ("axis in", 0, new Vector(80, 0), new Vector(20, -30), 0.25)
                         })
                {
                    _ed.SelectAll();
                    var pivotAt = _vp.Cam.ProjectPoint(_vp.Pivot()!.Value);
                    double before = _ed.EditMesh!.Bounds.Size.X;
                    _vp.StartModal(ModalKind.Scale, pivotAt + from, true, axis);
                    _vp.SimulateModal(pivotAt + to);
                    double grown = _ed.EditMesh!.Bounds.Size.X / before;
                    _vp.CancelModal();
                    Check("scale by the handle, " + name, Math.Abs(grown - share) < 1e-6, grown.ToString("0.###", CultureInfo.InvariantCulture));
                }

                _ed.SetElementMode(ElementMode.Vertex);
                _ed.DeselectAll();
                Check("undo loop cut", _ed.EditMesh!.Faces.Count == faces1);

                int faces0 = _ed.EditMesh!.Faces.Count;
                _vp.StartModal(ModalKind.Knife, mid);
                _vp.SimulateClick(new Point(mid.X - 400, mid.Y - 20));
                _vp.SimulateModal(new Point(mid.X + 400, mid.Y + 20));
                _vp.SimulateClick(new Point(mid.X + 400, mid.Y + 20));
                Check("knife cut", _ed.EditMesh!.IsClosed && _ed.EditMesh.Faces.Count > faces0 && Math.Abs(_ed.EditMesh.Volume() - blockVolume) < 1e-6 && _ed.SelVerts.Count >= 4,
                    "faces " + faces0 + " -> " + _ed.EditMesh.Faces.Count + ", loop " + _ed.SelVerts.Count);

                _vp.StartModal(ModalKind.Solidify, mid);
                _vp.SimulateModal(new Point(mid.X + 25, mid.Y));
                _vp.ConfirmModal();
                double hollow = _ed.EditMesh!.Volume();
                Check("solidify (hollow)", _ed.EditMesh.IsClosed && hollow > 1 && hollow < blockVolume * 0.95, "vol " + blockVolume.ToString("0") + " -> " + hollow.ToString("0"));
                _ed.Undo();

                _ed.SetElementMode(ElementMode.Edge);
                _ed.SelectAll();
                int facesBeforeBevel = _ed.EditMesh!.Faces.Count;
                _vp.StartModal(ModalKind.Bevel, mid);
                _vp.SimulateModal(new Point(mid.X + 12, mid.Y));
                _vp.ConfirmModal();
                Check("bevel all edges", _ed.EditMesh!.IsClosed && _ed.EditMesh.Faces.Count > facesBeforeBevel && _ed.EditMesh.Volume() < blockVolume, "faces " + facesBeforeBevel + " -> " + _ed.EditMesh.Faces.Count + ", vol " + _ed.EditMesh.Volume().ToString("0"));
                _ed.Undo();
                _ed.SetElementMode(ElementMode.Vertex);
                _ed.ToggleEditMode();

                _ed.Select(blk.Id);
                _vp.StartModal(ModalKind.Knife, mid);
                _vp.SimulateClick(new Point(mid.X - 60, mid.Y - 400));
                _vp.SimulateClick(new Point(mid.X + 60, mid.Y + 400));
                var pieces = _ed.Doc.Objects.ToList();
                double pieceSum = pieces.Sum(o => o.LocalMesh().Volume());
                Check("slice in two", pieces.Count == 2 && pieces.All(o => o.LocalMesh().IsClosed) && Math.Abs(pieceSum - blockVolume) < 1e-3,
                    "pieces " + pieces.Count + ", vol " + blockVolume.ToString("0") + " = " + string.Join(" + ", pieces.Select(o => o.LocalMesh().Volume().ToString("0"))));

                // move and turn the new piece the way a user would (G, R)
                var front = _ed.Active!;
                _ed.Select(front.Id);
                var fc = _vp.Cam.ProjectPoint(ModelOps.WorldBounds(_ed.Doc, new[] { front }).Center);
                _vp.StartModal(ModalKind.Move, fc, false, 0);
                _vp.SimulateModal(new Point(fc.X + 120, fc.Y));
                _vp.ConfirmModal();
                _vp.StartModal(ModalKind.Rotate, new Point(fc.X + 100, fc.Y), false, 2);
                _vp.SimulateModal(new Point(fc.X + 60, fc.Y - 90));
                _vp.ConfirmModal();
                Check("piece moved and turned", Math.Abs(front.Transform.RZ) > 1, "rz=" + front.Transform.RZ.ToString("0.#", CultureInfo.InvariantCulture));
            }
            catch (Exception ex)
            {
                failures++;
                log.AppendLine("EXCEPTION " + ex);
            }
            finally
            {
                try
                {
                    Directory.Delete(tmp, true);
                }
                catch (IOException)
                {
                }
            }

            log.AppendLine(failures == 0 ? "E2E PASS" : "E2E FAIL (" + failures + ")");
            if (_e2eLog != null) File.WriteAllText(_e2eLog, log.ToString());
            _vp.FrameAll();
        }

        /// <summary>
        /// Renders the page alone in an off-screen window to a PNG (used by
        /// <c>RobotWinStudio.exe --snapshot out.png --page model --fault &lt;demo&gt;</c>).
        /// </summary>
        public static void RunSnapshot(string path, string? size, string? demo, Action done)
        {
            int w = 1600, h = 960;
            if (size != null)
            {
                var parts = size.Split('x');
                w = int.Parse(parts[0], CultureInfo.InvariantCulture);
                h = int.Parse(parts[1], CultureInfo.InvariantCulture);
            }

            _e2eLog = Path.ChangeExtension(path, ".txt");
            var page = new ModelPage();
            var window = new Window
            {
                Title = "RobotWin Studio — Parça",
                Content = page,
                Width = w,
                Height = h,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -w - 200,
                Top = 0,
                ShowActivated = false,
                ShowInTaskbar = false,
                Background = (Brush)Application.Current.FindResource("B.Base")
            };
            window.Show();
            int phase = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            timer.Tick += (_, _) =>
            {
                phase++;
                if (phase == 1)
                {
                    page.PrepareSnapshot(demo);
                    return;
                }

                if (phase < 4) return;
                timer.Stop();
                window.UpdateLayout();
                var root = (FrameworkElement)window.Content;
                var dpi = VisualTreeHelper.GetDpi(window);
                var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                bmp.Render(root);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                using (var fs = File.Create(path)) enc.Save(fs);
                window.Close();
                done();
            };
            timer.Start();
        }
    }
}
