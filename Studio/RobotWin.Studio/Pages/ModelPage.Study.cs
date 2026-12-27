using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Modeling;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [part-study] A linear static study of the part, laid out as structural tools lay one out (a study tree: material,
    /// fixtures, loads, mesh, the pre-check, solve, results): faces are picked in edit mode (face select) and turned into a
    /// fixture, a force or a pressure; Solve meshes the part in quadratic tetrahedra and solves it (Analysis/Studies/
    /// PartStudy.cs); the part is then drawn in the result's colours (von Mises, displacement or safety factor) on a
    /// banded scale with its unit and an automatic or fixed range, optionally deformed. Beside the result: how far to trust
    /// it (mesh, solver, convergence, assumptions) and, after a change, the previous result side by side.
    /// </summary>
    public partial class ModelPage
    {
        private readonly StackPanel _study = new StackPanel { Margin = new Thickness(14, 10, 14, 16) };
        private ScrollViewer? _studyPane;
        private PartStudyResult? _studyResult, _studyPrevious;
        private string _studyResultFor = string.Empty;
        private CancellationTokenSource? _studyCancel;

        /// <summary>[topoloji] The status line shown: a solve's progress changes its text alone (rebuilt at each percent, the panel's Stop lost clicks).</summary>
        private TextBlock? _studyStatusText;
        private string _plot = "mises";   // mises, disp, sf, life
        private int _mode;   // [fem-mod-gorunumu] the mode shown when the plot is "mode"
        private string _lifeCycle = "pulsating";   // [fem-yorulma] the loads repeated 0 → peak ("pulsating") or ± peak ("reversed")

        /// <summary>[fem-yorulma] The life map's top: lives past 10⁹ cycles are drawn as 10⁹ (a steel under its endurance limit lives for ever).</summary>
        private const double LifeTop = 9;

        /// <summary>[fem-yorulma] A count of cycles from its log₁₀, as "2,3·10⁵" (at the top "≥ 10⁹").</summary>
        private static string Cycles(double log)
        {
            if (log >= LifeTop - 1e-9) return "≥ 10⁹";
            int e = (int)Math.Floor(log);
            double mant = Math.Pow(10, log - e);
            if (mant >= 9.95) { mant = 1; e++; }
            const string sup = "⁰¹²³⁴⁵⁶⁷⁸⁹";
            string ex = new string(e.ToString(CultureInfo.InvariantCulture).Select(c => c == '-' ? '⁻' : sup[c - '0']).ToArray());
            return e <= 0 ? Math.Pow(10, log).ToString("0.#", CultureInfo.CurrentCulture) : mant.ToString("0.#", CultureInfo.CurrentCulture) + "·10" + ex;
        }
        private bool _deformed = true, _fixedScale;
        private double _scaleMin, _scaleMax = 100;
        private string _stressUnit = "MPa", _dispUnit = "mm";
        private string _studyStatus = string.Empty;
        private bool _sideBySide;
        private bool _studyStale;
        private StudyCompareView? _compare;
        private Border? _compareNow;

        private ScrollViewer StudyPane() => _studyPane ??= new ScrollViewer { Content = _study, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        private ModelObject? StudyTarget => _ed.Active ?? _ed.Doc.Objects.FirstOrDefault(o => o.Visible && !o.LocalMesh().IsEmpty);

        /// <summary>
        /// [part-study] The part as a study solves it: its own mesh at its own scale. A box sized in the Size fields is scaled
        /// by its transform, not rebuilt: the study solved the unscaled 20 mm cube while its colours lay on the 100 × 20 × 10 mm
        /// bar. Its place and turn do not matter to the study (the loads and gravity are in the part's own axes).
        /// </summary>
        private static PolyMesh StudyMesh(ModelObject o)
        {
            var mesh = o.LocalMesh();
            var t = o.Transform;
            if (Math.Abs(t.SX - 1) < 1e-12 && Math.Abs(t.SY - 1) < 1e-12 && Math.Abs(t.SZ - 1) < 1e-12) return mesh;
            var scaled = mesh.Clone();
            for (int i = 0; i < scaled.Vertices.Count; i++)
            {
                var v = scaled.Vertices[i];
                scaled.Vertices[i] = new RobotTwin.CoreSim.Mechanics.Vec3(v.X * t.SX, v.Y * t.SY, v.Z * t.SZ);
            }

            if (t.SX * t.SY * t.SZ < 0)
                for (int f = 0; f < scaled.Faces.Count; f++) Array.Reverse(scaled.Faces[f]);   // a mirror turns the faces inside out: back
            return scaled;
        }

        /// <summary>[part-study] The scale the shown result was solved at: its nodes are drawn back in the part's unscaled frame, which the view scales.</summary>
        private (double X, double Y, double Z) _studyResultScale = (1, 1, 1);

        private PartStudy? StudyOf(ModelObject? o) => o == null ? null : _ed.Doc.Studies?.FirstOrDefault(s => s.ObjectId == o.Id);

        /// <summary>The study's panel is open and its loads and results are on the part.</summary>
        private bool _studyOn;

        internal void SetStudy(bool on)
        {
            _studyOn = on;
            SyncBars();
            _dock?.SetVisible("study", on);
            if (on)
            {
                _dock?.Reveal("study");
                if (_analysisOn) CloseAnalysis();
                BuildStudy();
            }
            else
            {
                _vp.ResultModel = null;
                _vp.Rebuild();
                ShowCompare(false);
                DrawLoads();
            }
        }

        /// <summary>A change to the study, as one undo step (the geometry is not touched).</summary>
        private void StudyEdit(string what, Action<PartStudy> change)
        {
            if (StudyTarget is not { } o) return;
            _ed.Do(Lang.T($"Statik analiz: {what}"), () =>
            {
                var list = _ed.Doc.Studies ??= new List<PartStudy>();
                var s = list.FirstOrDefault(x => x.ObjectId == o.Id);
                if (s == null)
                {
                    s = new PartStudy { ObjectId = o.Id, Name = "Statik 1", Material = string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material };
                    list.Add(s);
                }

                change(s);
            }, ModelChange.View);
            StudyOutdated(Lang.T("Çalışma değişti: sonuç artık ona uymuyor, yeniden çözün."));
            BuildStudy();
        }

        private List<int> PickedFaces()
        {
            var o = StudyTarget;
            if (o == null || _ed.Mode != EditorMode.Edit || _ed.ActiveId != o.Id) return new List<int>();
            return _ed.SelectedFaceList();
        }

        private void BuildStudy()
        {
            _study.Children.Clear();
            DrawLoads();   // [yuk-oklari]
            var o = StudyTarget;
            var s = o == null ? null : StudyOf(o) ?? new PartStudy { ObjectId = o.Id, Material = string.IsNullOrWhiteSpace(o.Material) ? "PLA" : o.Material };
            if (o != null) s?.Of(o);   // [katman-calisma] its infill and the way of its layers
            string kindName = s?.Kind switch { PartStudy.Frequency => "Frekans yanıtı", PartStudy.Transient => "Geçici yük", PartStudy.Buckling => "Burkulma", PartStudy.Plastic => "Plastik", PartStudy.Creep => "Sünme", PartStudy.Topology => "Topoloji", PartStudy.RandomVibration => "Rastgele titreşim", PartStudy.Crack => "Çatlak", _ => "Statik analiz" };
            _study.Children.Add(new TextBlock { Text = Lang.T(kindName), Style = (Style)FindResource("Text.Subtitle"), Margin = new Thickness(0, 0, 0, 2) });
            if (o == null || s == null)
            {
                _study.Children.Add(Pcb.PcbForms.Caption(Lang.T("Parça yok"), 0));
                return;
            }

            _study.Children.Add(Pcb.PcbForms.Caption(Lang.T($"Parça: {o.Name}"), 0));

            // [d5-6] what is asked: the loads held still, swinging, or put on in time
            var kinds = new[] { PartStudy.Static, PartStudy.Frequency, PartStudy.Transient, PartStudy.RandomVibration, PartStudy.Buckling, PartStudy.Plastic, PartStudy.Creep, PartStudy.Topology, PartStudy.Crack };
            _study.Children.Add(Overline(Lang.T("Analiz türü")));
            _study.Children.Add(Combo(kinds, s.Kind, k => StudyEdit("analiz türü", st =>
                {
                    st.Kind = k;
                    // [sunme] a new creep study takes the material's measured law when it has one, else waits for one
                    if (k == PartStudy.Creep && st.CreepLaw == null) st.CreepLaw = StudyCreep.From(StructuralMaterial.For(st.Material)) ?? new StudyCreep();
                    if (k == PartStudy.Topology) st.Gravity = false;   // [topoloji] the loads alone shape it
                    if (k == PartStudy.RandomVibration) st.Random ??= StudyRandom.Default();   // [yorulma-omur] a first PSD to start from
                    if (k == PartStudy.Crack)
                    {
                        // [kirilma-mekanigi] a first crack on the part's top; its loads are forces and pressures alone
                        st.CrackSetup ??= DefaultCrack(o!);
                        st.Gravity = false;
                    }
                }),
                k => Lang.T(k switch { PartStudy.Frequency => "Frekans yanıtı", PartStudy.Transient => "Geçici yük", PartStudy.Buckling => "Burkulma", PartStudy.Plastic => "Plastik", PartStudy.Creep => "Sünme", PartStudy.Topology => "Topoloji", PartStudy.RandomVibration => "Rastgele titreşim", PartStudy.Crack => "Çatlak", _ => "Statik" })));
            if (s.Kind == PartStudy.Static)
            {
                // [fem-buyuk] its rotations followed, its stress the deformed part's
                var large = new CheckBox { Style = (Style)FindResource("Switch"), Content = Lang.T("Büyük yer değiştirme"), IsChecked = s.LargeDisplacement, Margin = new Thickness(0, 4, 0, 0) };
                large.Click += (_, _) => StudyEdit("büyük yer değiştirme", st => st.LargeDisplacement = large.IsChecked == true);
                _study.Children.Add(large);
            }

            if (s.Kind is PartStudy.Frequency or PartStudy.Transient or PartStudy.RandomVibration)
            {
                _study.Children.Add(Row(Lang.T("Sönüm oranı ζ"), Number(s.Damping, v => StudyEdit("sönüm", st => st.Damping = v), 0.001, 0.5, true), 110));
            }

            if (s.Kind == PartStudy.Transient)
            {
                _study.Children.Add(Row(Lang.T("Yük"), Combo(new[] { "step", "pulse" }, s.Pulse, p => StudyEdit("yükün biçimi", st => st.Pulse = p),
                    p => Lang.T(p == "pulse" ? "Darbe" : "Ani yük")), 110));
                if (s.Pulse == "pulse") _study.Children.Add(Row(Lang.T("Darbenin süresi (ms)"), Number(s.PulseMs, v => StudyEdit("darbe süresi", st => st.PulseMs = v), 0.01, 1000, true), 110));
            }

            if (s.Kind == PartStudy.Creep) CreepFields(s);   // [sunme] Pages/ModelPage.Creep.cs
            if (s.Kind == PartStudy.Topology) TopologyFields(s);   // [topoloji] Pages/ModelPage.Topology.cs
            if (s.Kind == PartStudy.RandomVibration) RandomFields(s);   // [yorulma-omur] Pages/ModelPage.RandomVibration.cs
            if (s.Kind == PartStudy.Crack) CrackFields(o, s);   // [kirilma-mekanigi] Pages/ModelPage.Crack.cs

            // material
            _study.Children.Add(Overline(Lang.T("Malzeme")));
            var names = StructuralMaterial.Names.ToList();
            string key = names.FirstOrDefault(n => StructuralMaterial.For(n).Name == StructuralMaterial.For(s.Material).Name) ?? "PLA";
            _study.Children.Add(Combo(names, key, n => StudyEdit("malzeme", st => st.Material = n), n => StructuralMaterial.For(n).Name));
            var mat = StructuralMaterial.For(s.Material).Filled(s.Solidity);
            _study.Children.Add(Pcb.PcbForms.Caption(string.Format(CultureInfo.CurrentCulture, "E {0:0.##} GPa · ν {1:0.##} · {2} {3:0.#} MPa", mat.E / 1e9, mat.Nu, Lang.T(mat.Crushes > 0 ? "çekme" : "akma"), (mat.Crushes > 0 ? mat.Ultimate : mat.Yield) / 1e6)
                + (mat.Crushes > 0 ? string.Format(CultureInfo.CurrentCulture, " · {0} {1:0} MPa", Lang.T("basma"), mat.Crushes / 1e6) : string.Empty), 2));

            // fixtures
            _study.Children.Add(Overline(Lang.T("Sabitlemeler")));
            for (int i = 0; i < s.Fixtures.Count; i++)
            {
                int k = i;
                var fx = s.Fixtures[i];
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                row.Children.Add(ItemRow(Lang.T(fx.Displaces ? $"Yer değiştirme · {fx.Faces.Count} yüz" : fx.HoldsAll ? $"Sabit · {fx.Faces.Count} yüz" : $"Kayar · {fx.Faces.Count} yüz"), () => StudyEdit("sabitleme kaldırıldı", st => st.Fixtures.RemoveAt(k)), () => ShowFaces(fx.Faces)));
                // [fem-sinir-kosullari] the axes it holds: all three fixed, fewer a roller
                string axes = (fx.X ? "X" : "") + (fx.Y ? "Y" : "") + (fx.Z ? "Z" : "");
                row.Children.Add(Row(Lang.T("Tutulan eksenler"), Combo(new[] { "XYZ", "X", "Y", "Z", "XY", "YZ", "XZ" }, axes, a => StudyEdit("tutulan eksenler", st =>
                    st.Fixtures[k].Hold(a.Contains('X'), a.Contains('Y'), a.Contains('Z')))), 110));
                // [fem-yer-degistirme] how far it takes the faces, for one that was added to
                if (fx.Displaces)
                {
                    if (fx.X) row.Children.Add(Row("X (mm)", Number(fx.MoveX, v => StudyEdit("yer değiştirme", st => st.Fixtures[k].MoveX = v), -1e4, 1e4), 110));
                    if (fx.Y) row.Children.Add(Row("Y (mm)", Number(fx.MoveY, v => StudyEdit("yer değiştirme", st => st.Fixtures[k].MoveY = v), -1e4, 1e4), 110));
                    if (fx.Z) row.Children.Add(Row("Z (mm)", Number(fx.MoveZ, v => StudyEdit("yer değiştirme", st => st.Fixtures[k].MoveZ = v), -1e4, 1e4), 110));
                }

                _study.Children.Add(row);
            }

            for (int i = 0; i < s.Supports.Count; i++)
            {
                int k = i;
                var u = s.Supports[i];
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                row.Children.Add(ItemRow(Lang.T($"Esnek mesnet · {u.Faces.Count} yüz"), () => StudyEdit("esnek mesnet kaldırıldı", st => st.Supports.RemoveAt(k)), () => ShowFaces(u.Faces)));
                row.Children.Add(Row(Lang.T("Sertlik (N/mm³)"), Number(u.Stiffness, v => StudyEdit("yatak katsayısı", st => st.Supports[k].Stiffness = v), 0, 1e6), 110));
                row.Children.Add(Row(Lang.T("Yön"), Combo(new[] { "", "x", "y", "z" }, u.Axis, a => StudyEdit("mesnedin yönü", st => st.Supports[k].Axis = a),
                    a => a.Length == 0 ? Lang.T("Her yön") : a.ToUpperInvariant()), 110));
                _study.Children.Add(row);
            }

            void AddHold(bool elastic, bool moves = false)
            {
                var faces = PickedFaces();
                if (faces.Count == 0)
                {
                    _ed.Status(Lang.T("Yüz seçilmedi"));
                    return;
                }

                if (elastic) StudyEdit("esnek mesnet", st => st.Supports.Add(new StudySupport { Faces = faces }));
                else StudyEdit(moves ? "yer değiştirme" : "sabitleme", st => st.Fixtures.Add(moves ? new StudyFixture { Faces = faces, X = false, Y = false, MoveZ = -1, Displaces = true } : new StudyFixture { Faces = faces }));
            }

            _study.Children.Add(Buttons(
                Button(Lang.T("+ Seçili yüzleri sabitle"), (_, _) => AddHold(false)),
                Button(Lang.T("+ Esnek mesnet"), (_, _) => AddHold(true)),
                Button(Lang.T("+ Yer değiştirme"), (_, _) => AddHold(false, true))));

            // [yorulma-omur] a random vibration's load is its shaking: no loads, temperatures or gravity
            if (s.Kind != PartStudy.RandomVibration)
            {
                // loads
                _study.Children.Add(Overline(Lang.T("Yükler")));
                LoadRows(s);   // [fem-yukler] Pages/ModelPage.Loads.cs

                // [fem-sinir-kosullari] faces held at temperatures
                for (int i = 0; i < s.Temperatures.Count; i++)
                {
                    int k = i;
                    var t = s.Temperatures[i];
                    var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                    row.Children.Add(ItemRow(Lang.T($"Sıcaklık · {t.Faces.Count} yüz"), () => StudyEdit("sıcaklık kaldırıldı", st => st.Temperatures.RemoveAt(k)), () => ShowFaces(t.Faces)));
                    row.Children.Add(Row(Lang.T("Sıcaklık (°C)"), Number(t.Celsius, v => StudyEdit("sıcaklık", st => st.Temperatures[k].Celsius = v), -273.15, 5000, true), 110));
                    _study.Children.Add(row);
                }

                if (s.Temperatures.Count > 0)
                    _study.Children.Add(Row(Lang.T("Gerilmesiz T (°C)"), Number(s.StressFreeTemperature, v => StudyEdit("gerilmesiz sıcaklık", st => st.StressFreeTemperature = v), -273.15, 5000, true), 110));

                bool cracked = s.Kind == PartStudy.Crack;   // [kirilma-mekanigi] forces and pressures alone
                Button? add = null;
                add = Button(Lang.T("+ Yük"), (_, _) => ShowLoadMenu(add!, o, s));
                _study.Children.Add(Buttons(add));
                if (!cracked || s.Gravity)
                {
                    var gravity = new CheckBox { Style = (Style)FindResource("Switch"), Content = Lang.T("Yerçekimi"), IsChecked = s.Gravity, Margin = new Thickness(0, 4, 0, 0) };
                    gravity.Click += (_, _) => StudyEdit("yerçekimi", st => st.Gravity = gravity.IsChecked == true);
                    _study.Children.Add(gravity);
                }

                CaseRows(s);   // [fem-yukler] Pages/ModelPage.Loads.cs
            }

            // mesh
            _study.Children.Add(Overline(Lang.T("Ağ")));
            _study.Children.Add(Row(Lang.T("Eleman boyu (mm)"), Number(s.ElementSize, v => StudyEdit("eleman boyu", st => st.ElementSize = v), 0, 1000, true), 80));
            if (s.Kind is not (PartStudy.RandomVibration or PartStudy.Crack))
            {
                // the convergence check's two coarser meshes: the solves that answer a stress field from one load (the others do not use it)
                var check = new CheckBox { Style = (Style)FindResource("Switch"), Content = Lang.T("Ağ yakınsaması denetimi"), IsChecked = s.MeshCheck };
                check.Click += (_, _) => StudyEdit("ağ denetimi", st => st.MeshCheck = check.IsChecked == true);
                _study.Children.Add(check);
            }

            // pre-check and solve
            var pre = PartStudyRunner.Check(StudyMesh(o), s);
            _study.Children.Add(Overline(Lang.T("Ön denetim")));
            if (pre.Ready && pre.Warnings.Count == 0) _study.Children.Add(Pcb.PcbForms.Caption(Lang.T("Çözmeye hazır."), 0));
            foreach (string e in pre.Errors) _study.Children.Add(Colored(Lang.T(e), "B.Danger"));
            foreach (string w in pre.Warnings) _study.Children.Add(Colored(Lang.T(w), "B.Warning"));
            var solve = Button(Lang.T("Çöz"), (_, _) => Solve(o, s), primary: true);
            solve.IsEnabled = pre.Ready && _studyCancel == null;
            if (_studyCancel is { } running)
            {
                // [topoloji] a long solve (an optimisation's minute) can be stopped
                var stop = Button(Lang.T("Durdur"), (_, _) => running.Cancel());
                _study.Children.Add(Buttons(solve, stop));
            }
            else _study.Children.Add(Buttons(solve));
            _studyStatusText = _studyStatus.Length > 0 ? Pcb.PcbForms.Caption(_studyStatus, 2) : null;
            if (_studyStatusText != null) _study.Children.Add(_studyStatusText);

            if (_studyResult != null && _studyResultFor == o.Id && !_studyStale) Results(_studyResult);
        }

        private UIElement ItemRow(string text, Action remove, Action? show)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var del = new Button { Content = "×", Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(6, 0, 6, 0), ToolTip = Lang.T("Kaldır") };
            del.Click += (_, _) => remove();
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);
            var name = new Button { Content = text, Style = (Style)FindResource("Btn.Ghost"), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 2, 6, 2), ToolTip = show != null ? Lang.T("Yüzleri seçili göster") : null };
            name.Click += (_, _) => show?.Invoke();
            row.Children.Add(name);
            return row;
        }

        private TextBlock Colored(string text, string brush)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2), FontSize = TypeScale.Caption };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }

        /// <summary>The faces of a fixture or a load, selected in edit mode (to see where it is).</summary>
        private void ShowFaces(List<int> faces)
        {
            if (StudyTarget is not { } o) return;
            if (_ed.Mode != EditorMode.Edit || _ed.ActiveId != o.Id)
            {
                _ed.Status(Lang.T("Düzenleme modu gerekli"));
                return;
            }

            _ed.SelectFaces(faces);
        }

        private void Solve(ModelObject o, PartStudy study)
        {
            // [sonuc-duzenleme] the faces are picked: the result is seen on the part, not on the mesh being edited
            if (_ed.Mode == EditorMode.Edit) _ed.ToggleEditMode();
            var mesh = StudyMesh(o).Clone();
            var solvedScale = (o.Transform.SX, o.Transform.SY, o.Transform.SZ);
            var s = study.Clone();
            s.Of(o);
            _studyCancel = new CancellationTokenSource();
            var token = _studyCancel.Token;
            _studyStatus = Lang.T("Çözülüyor…");
            BuildStudy();
            var started = DateTime.Now;
            var dispatcher = Dispatcher;
            int shown = -1;
            Task.Run(() =>
            {
                // [topoloji] how far it is, in whole percent, on the status line
                var result = PartStudyRunner.Run(mesh, s, token, fraction: f =>
                {
                    int pct = (int)Math.Floor(f * 100);
                    if (pct == shown) return;
                    shown = pct;
                    dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_studyCancel == null) return;
                        _studyStatus = Lang.T("Çözülüyor…") + " " + Lang.Percent(pct, "0");
                        if (_studyStatusText != null) _studyStatusText.Text = _studyStatus;
                        else BuildStudy();
                    }));
                });
                PartStudyRunner.Reference();   // the known case the reliability summary quotes, solved once
                return result;
            }).ContinueWith(t =>
            {
                _studyCancel = null;
                if (t.Exception?.InnerException is OperationCanceledException || t.IsCanceled)
                {
                    _studyStatus = Lang.T("Durduruldu.");   // [topoloji] stopped by the user
                }
                else if (t.Exception != null)
                {
                    _studyStatus = Lang.T("Çözülemedi: ") + Lang.Of(t.Exception.GetBaseException());
                }
                else if (!t.IsCanceled)
                {
                    if (_studyResult != null && _studyResultFor == o.Id) _studyPrevious = _studyResult;
                    _studyResult = t.Result;
                    _studyResultScale = solvedScale;
                    _studySolved = mesh;
                    _studyResultFor = o.Id;
                    _studyStale = false;
                    if (t.Result.Density.Length > 0) _plot = "density";   // [topoloji] the densities first
                    _studyStatus = Lang.T($"Çözüldü: {(DateTime.Now - started).TotalSeconds:0.0} s.");
                    ShowResult();
                }

                BuildStudy();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ---------------------------------------------------------------- results

        private double[] PlotValues(PartStudyResult r) => _plot switch
        {
            "disp" => FrameDisplacementSize(r),   // [sunme] a creep study's at the moment shown
            "sf" when r.Used.Length == r.VonMises.Length && r.Used.Length > 0 && CreepFrame(r) < 0 => r.Used.Select(u => u > 0.1 ? 1 / u : 10).ToArray(),   // [katman-calisma]
            "sf" => FrameVonMises(r).Select(v => v > 1 ? Math.Min(10, r.Yield / (r.Kind == PartStudy.RandomVibration ? 3 * v : v)) : 10).ToArray(),   // [yorulma-omur] against the 3σ peak
            "creep" when CreepFrame(r) >= 0 && CreepFrame(r) < r.CreepStrain.Count => r.CreepStrain[CreepFrame(r)],   // [sunme]
            "life" => LifeValues(r),
            "set" when r.PermanentDisplacement.Length == r.Displacement.Length => Enumerable.Range(0, r.Nodes.Length).Select(r.PermanentAt).ToArray(),   // [fem-plastik]
            "residual" when r.ResidualVonMises.Length == r.VonMises.Length => r.ResidualVonMises,
            "quality" when r.NodeQuality.Length == r.Nodes.Length => r.NodeQuality,   // [fem-ag-iyilestirme]
            "temp" when r.Temperature.Length == r.Nodes.Length => r.Temperature,   // [fem-sinir-kosullari]
            "density" when r.Density.Length == r.Nodes.Length => r.Density,   // [topoloji]
            "mode" when _mode < r.ModeShapes.Count => ModeSize(r.ModeShapes[_mode]),   // [fem-mod-gorunumu]
            _ => FrameVonMises(r),
        };

        /// <summary>The unit's factor from SI (Pa, m) and its name.</summary>
        private (double Factor, string Unit) PlotUnit() => _plot switch
        {
            "disp" or "set" => _dispUnit == "µm" ? (1e6, "µm") : (1e3, "mm"),
            "sf" or "life" or "quality" => (1.0, string.Empty),
            "temp" => (1.0, "°C"),
            "mode" or "density" => (1.0, string.Empty),
            "creep" => (100.0, "%"),   // [sunme] creep strain as a percentage
            _ => _stressUnit == "kPa" ? (1e-3, "kPa") : _stressUnit == "Pa" ? (1.0, "Pa") : (1e-6, "MPa"),
        };

        /// <summary>
        /// The colour range in the plot's unit: fixed, or the result's own (stress and displacement from 0); two results
        /// side by side share one range spanning both, so a colour means the same value in either view.
        /// </summary>
        private (double Lo, double Hi) Range(PartStudyResult r)
        {
            if (_fixedScale && _scaleMax > _scaleMin) return (_scaleMin, _scaleMax);
            var own = OwnRange(r);
            if (!_sideBySide || _studyPrevious is not { } p) return own;
            var other = OwnRange(p);
            return (Math.Min(own.Lo, other.Lo), Math.Max(own.Hi, other.Hi));
        }

        private (double Lo, double Hi) OwnRange(PartStudyResult r)
        {
            if (_plot is "quality" or "mode" or "density") return (0, 1);   // [fem-ag-iyilestirme] one scale for every mesh: 1 regular, 0 flat
            if (_plot == "temp" && PlotValues(r) is { Length: > 0 } tv)
            {
                // [fem-sinir-kosullari] its own span, below zero too; an even field (one held temperature) a kelvin round it,
                // so it is one colour, not its rounding's speckle across bands that all read the same
                double tlo = tv.Min(), thi = tv.Max();
                return thi - tlo < 0.01 ? (tlo - 0.5, tlo + 0.5) : (tlo, thi);
            }
            var (f, _) = PlotUnit();
            var v = PlotValues(r);
            double hi = _plot == "life" ? LifeTop : v.Length > 0 ? v.Max() * f : 1;
            if (CreepPeak(r) is double peak) hi = peak * f;   // [sunme] one scale over every moment: a colour is the same value at each
            double lo = _plot is "sf" or "life" ? (v.Length > 0 ? Math.Min(v.Min() * f, hi - 1) : 0) : 0;
            return (lo, Math.Max(lo + 1e-12, hi));
        }

        private void ShowResult()
        {
            if (_studyStale || _studyResult is not { } r || StudyTarget is not { } o || _studyResultFor != o.Id) return;
            var model = ResultModel(r);
            _vp.ResultModel = obj => obj.Id == _studyResultFor ? model : null;
            _vp.Rebuild();
            ShowCompare(_sideBySide && _studyPrevious != null);
        }

        /// <summary>
        /// [part-study] Splits the view: the current solve on the left in the editor's own view (its tool strip and view
        /// cube stay with it), the previous one on the right in a second view on the same camera and colour scale; or back
        /// to one view.
        /// </summary>
        private void ShowCompare(bool on)
        {
            if (!on || _studyPrevious is not { } p || StudyTarget is not { } o)
            {
                if (_compare == null) return;
                ViewHost.Children.Remove(_compare);
                if (_compareNow != null) ViewHost.Children.Remove(_compareNow);
                ViewHost.ColumnDefinitions.Clear();
                Grid.SetColumn(_vp, 0);
                _vp.ViewChanged -= _compare.Sync;
                _compare = null;
                _compareNow = null;
                return;
            }

            if (_compare == null)
            {
                _compare = new StudyCompareView(_vp.Cam);
                _vp.ViewChanged += _compare.Sync;
                ViewHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                ViewHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(_compare, 1);
                ViewHost.Children.Add(_compare);
                Grid.SetColumn(_vp, 0);
                _compareNow = StudyCompareView.Caption(null, VerticalAlignment.Bottom);
                Grid.SetColumn(_compareNow, 0);
                ViewHost.Children.Add(_compareNow);
            }

            string Line(string which, PartStudyResult x) => Lang.T(which) + " · " + Lang.T(x.Material) + " · " + PlotPeak(x);
            ((TextBlock)_compareNow!.Child).Text = _studyResult is { } now ? Line("Şimdiki çözüm", now) : string.Empty;
            _compare.Show(ResultModel(p), new MatrixTransform3D(ModelGeometry.ToMatrix(_ed.Doc.WorldMatrix(o))), Line("Önceki çözüm", p));
        }

        /// <summary>
        /// [part-study] The part's shape changed: its result no longer fits it, so the colours come off the part (and the
        /// second view closes) until it is solved again; the panel says why.
        /// </summary>
        private void StudyGeometryChanged()
        {
            if (_vp.ResultModel == null) return;
            // [sonuc-duzenleme] edit mode writes its mesh back when it is left, also when nothing was changed in it (a face picked for a load)
            if (_studySolved != null && StudyTarget is { } o && _studyResultFor == o.Id && Same(StudyMesh(o), _studySolved)) return;
            if (StudyOutdated(Lang.T("Parça değişti: sonuç artık ona uymuyor, yeniden çözün.")) && _studyOn) BuildStudy();
        }

        /// <summary>[sonuc-duzenleme] The mesh the shown result was solved on.</summary>
        private PolyMesh? _studySolved;

        private static bool Same(PolyMesh a, PolyMesh b)
        {
            if (a.Vertices.Count != b.Vertices.Count || a.Faces.Count != b.Faces.Count) return false;
            for (int v = 0; v < a.Vertices.Count; v++)
                if ((a.Vertices[v] - b.Vertices[v]).Length > 0) return false;
            for (int f = 0; f < a.Faces.Count; f++)
                if (!a.Faces[f].AsSpan().SequenceEqual(b.Faces[f])) return false;
            return true;
        }

        /// <summary>[katman-calisma] What the part is made of changed without its shape (its infill, the way of its layers): its study is of another part now.</summary>
        private void PartStuffChanged()
        {
            StudyOutdated(Lang.T("Parça değişti: sonuç artık ona uymuyor, yeniden çözün."));
            if (_studyOn) BuildStudy();
        }

        /// <summary>
        /// [part-study] The result no longer answers the part or its study (a fixture, a load, the kind changed): its colours
        /// come off the part and its numbers out of the panel, which says why; false when there was nothing to put out.
        /// </summary>
        private bool StudyOutdated(string why)
        {
            if (_studyResult == null || _studyStale || StudyTarget is not { } o || _studyResultFor != o.Id) return false;
            _studyStale = true;
            _vp.ResultModel = null;
            _vp.Rebuild();
            ShowCompare(false);
            _studyStatus = why;
            return true;
        }

        /// <summary>The peak of the plotted quantity, in its unit (the lowest for the safety factor).</summary>
        private string PlotPeak(PartStudyResult r)
        {
            var (f, unit) = PlotUnit();
            var v = PlotValues(r);
            if (v.Length == 0) return string.Empty;
            double x = _plot is "sf" or "life" or "quality" ? v.Min() : v.Max() * f;
            if (_plot == "life") return Lang.T("en kısa ömür") + " " + LifeText(r, x);
            if (_plot == "density") return Lang.T("hacim oranı") + " " + Lang.Percent(r.TopologyVolume * 100);   // [topoloji]
            if (_plot == "mode" && _mode < r.Modes.Length) return Lang.T($"Mod {_mode + 1}") + " · " + ModeHz(r.Modes[_mode]);   // [fem-mod-gorunumu]
            string name = _plot switch { "creep" => "en büyük sünme gerinimi", "disp" => "en büyük yer değiştirme", "sf" => "en düşük emniyet katsayısı", "quality" => "en kötü ağ kalitesi", "temp" => "en yüksek sıcaklık", "set" => "en büyük kalıcı şekil", "residual" => "en yüksek artık gerilme", _ => r.Kind == PartStudy.RandomVibration ? "en yüksek RMS von Mises" : "en yüksek von Mises" };
            return Lang.T(name) + " " + x.ToString(x >= 100 ? "0" : "0.###", CultureInfo.CurrentCulture) + (unit.Length > 0 ? " " + unit : string.Empty);
        }

        private Model3D ResultModel(PartStudyResult r)
        {
            var (f, _) = PlotUnit();
            var (lo, hi) = Range(r);
            var values = PlotValues(r);
            double size = r.Nodes.Length == 0 ? 1 : Math.Max(1e-9, new[] { r.Nodes.Max(n => n.X) - r.Nodes.Min(n => n.X), r.Nodes.Max(n => n.Y) - r.Nodes.Min(n => n.Y), r.Nodes.Max(n => n.Z) - r.Nodes.Min(n => n.Z) }.Max());
            // [fem-burkulma] a buckling study shows its first buckling shape (its largest node 1) where the others show the loads' displacement
            var frameShape = FrameDisplacement(r);   // [sunme] a creep study's at the moment shown, to the end's scale: it is seen growing
            var shown = r.Kind == PartStudy.Buckling && r.BucklingShape.Length == r.Displacement.Length ? r.BucklingShape : frameShape;
            double top = ReferenceEquals(shown, frameShape) ? r.MaxDisplacement : 1;
            if (_plot == "mode" && _mode < r.ModeShapes.Count && r.ModeShapes[_mode].Length == r.Displacement.Length)
            {
                // [fem-mod-gorunumu] the mode's shape, its largest node to the same exaggeration as a displacement
                shown = r.ModeShapes[_mode].Select(v => (double)v).ToArray();
                top = 0;
                for (int n = 0; 3 * n + 2 < shown.Length; n++) top = Math.Max(top, Math.Sqrt(shown[3 * n] * shown[3 * n] + shown[3 * n + 1] * shown[3 * n + 1] + shown[3 * n + 2] * shown[3 * n + 2]));
            }
            // [fem-plastik] the shape it keeps, drawn as itself is: with the residual stress and the kept shape
            if (_plot is "set" or "residual" && r.PermanentDisplacement.Length == r.Displacement.Length)
            {
                shown = r.PermanentDisplacement;
                top = r.MaxDisplacement;   // to the loaded shape's scale: how much of it stays
            }
            double scale = _deformed && top > 0 ? 0.05 * size / top : 0;
            var geo = new MeshGeometry3D();
            var index = new Dictionary<int, int>();
            int Vertex(int n)
            {
                if (index.TryGetValue(n, out int i)) return i;
                var p = r.Nodes[n];
                var d = new Vec3(shown[3 * n], shown[3 * n + 1], shown[3 * n + 2]) * scale;
                // the view draws the part under its transform, scale and all: the solved (scaled) nodes go back to its own frame
                var (sx, sy, sz) = _studyResultScale;
                geo.Positions.Add(new Point3D((p.X + d.X) * 1000 / sx, (p.Y + d.Y) * 1000 / sy, (p.Z + d.Z) * 1000 / sz));
                double u = (values[n] * f - lo) / (hi - lo);
                if (_plot is "sf" or "life" or "quality") u = 1 - u;   // a low safety factor, a short life, a flat element is the danger: red
                geo.TextureCoordinates.Add(new Point(Math.Max(0.001, Math.Min(0.999, u)), 0.5));
                i = geo.Positions.Count - 1;
                index[n] = i;
                return i;
            }

            // each quadratic boundary triangle as its four corner triangles (a, ab, ca), (ab, b, bc), (ca, bc, c), (ab, bc, ca)
            for (int t = 0; t + 5 < r.Surface.Length; t += 6)
            {
                int a = r.Surface[t], b = r.Surface[t + 1], c = r.Surface[t + 2], ab = r.Surface[t + 3], bc = r.Surface[t + 4], ca = r.Surface[t + 5];
                if (ab < 0 || bc < 0 || ca < 0)
                {
                    geo.TriangleIndices.Add(Vertex(a));
                    geo.TriangleIndices.Add(Vertex(b));
                    geo.TriangleIndices.Add(Vertex(c));
                    continue;
                }

                foreach (var (x, y, z) in new[] { (a, ab, ca), (ab, b, bc), (ca, bc, c), (ab, bc, ca) })
                {
                    geo.TriangleIndices.Add(Vertex(x));
                    geo.TriangleIndices.Add(Vertex(y));
                    geo.TriangleIndices.Add(Vertex(z));
                }
            }

            var brush = new ImageBrush(ResultBands.Texture()) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
            var material = new DiffuseMaterial(brush);
            return new GeometryModel3D(geo, material) { BackMaterial = material };
        }

        private void Results(PartStudyResult r)
        {
            bool shaken = r.Kind == PartStudy.RandomVibration;   // [yorulma-omur] Pages/ModelPage.RandomVibration.cs
            if (r.Kind != PartStudy.Static && r.Modes.Length > 0 && !shaken) DynamicResults(r);
            if (r.Kind == PartStudy.Creep) CreepResults(r);   // [sunme] Pages/ModelPage.Creep.cs
            if (r.Kind == PartStudy.Topology) TopologyResults(r);   // [topoloji] Pages/ModelPage.Topology.cs
            if (r.Kind == PartStudy.Crack) CrackResults(r);   // [kirilma-mekanigi] Pages/ModelPage.Crack.cs
            _study.Children.Add(Overline(Lang.T(r.Kind is PartStudy.Static or PartStudy.Plastic or PartStudy.Creep or PartStudy.Topology or PartStudy.RandomVibration or PartStudy.Crack ? "Sonuçlar" : "Yük dururken")));
            var plots = new WrapPanel();
            bool kept = r.PermanentDisplacement.Length == r.Displacement.Length && r.Displacement.Length > 0;   // [fem-plastik]
            if (!kept && _plot is "set" or "residual") _plot = "mises";
            var chips = new List<(string, string)> { ("mises", "von Mises"), ("disp", "Yer değiştirme"), ("sf", "Emniyet katsayısı"), ("life", "Ömür") };
            if (kept) chips.AddRange(new[] { ("set", "Kalıcı şekil"), ("residual", "Artık gerilme") });
            if (r.NodeQuality.Length == r.Nodes.Length && r.Nodes.Length > 0) chips.Add(("quality", "Ağ kalitesi"));   // [fem-ag-iyilestirme]
            else if (_plot == "quality") _plot = "mises";
            if (r.CreepStrain.Count > 0) chips.Insert(2, ("creep", "Sünme gerinimi"));   // [sunme]
            else if (_plot == "creep") _plot = "mises";
            if (r.Temperature.Length == r.Nodes.Length && r.Nodes.Length > 0) chips.Add(("temp", "Sıcaklık"));   // [fem-sinir-kosullari]
            else if (_plot == "temp") _plot = "mises";
            if (r.Density.Length == r.Nodes.Length && r.Nodes.Length > 0) chips.Insert(0, ("density", "Yoğunluk"));   // [topoloji]
            else if (_plot == "density") _plot = "mises";
            if (_plot == "mode" && _mode >= r.ModeShapes.Count) _plot = "mises";
            if (r.Kind == PartStudy.Crack)
            {
                // [kirilma-mekanigi] the cracked part's field under the loads: no life map (the crack's growth is its life)
                chips.RemoveAll(x => x.Item1 == "life");
                if (_plot == "life") _plot = "mises";
            }

            if (shaken)
            {
                // [yorulma-omur] the RMS stress, the safety against its 3σ peak and the life in hours (no displacement: it shakes)
                chips = new List<(string, string)> { ("mises", "RMS von Mises"), ("sf", "Emniyet katsayısı"), ("life", "Ömür") };
                if (_plot is not ("mises" or "sf" or "life")) _plot = "mises";
            }

            foreach (var (key, name) in chips)
            {
                var chip = new System.Windows.Controls.Primitives.ToggleButton { Content = Lang.T(name), IsChecked = _plot == key, Style = (Style)FindResource("Chip"), Margin = new Thickness(0, 0, 4, 4) };
                chip.Click += (_, _) =>
                {
                    _plot = key;
                    _fixedScale = false;
                    ShowResult();
                    BuildStudy();
                };
                plots.Children.Add(chip);
            }

            _study.Children.Add(plots);
            CaseResults(r);   // [fem-yukler] Pages/ModelPage.Loads.cs
            string Stress(double pa) => (pa / 1e6).ToString(pa < 1e6 ? "0.###" : "0.#", CultureInfo.CurrentCulture) + " MPa";
            string Disp(double m) => m < 1e-3 ? (m * 1e6).ToString("0.##", CultureInfo.CurrentCulture) + " µm" : (m * 1e3).ToString("0.###", CultureInfo.CurrentCulture) + " mm";
            if (shaken) RandomTable(r);
            else
                _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("En yüksek von Mises", Stress(r.MaxVonMises)), ("Von Mises, %98", Stress(r.P98)),
                    ("En büyük yer değiştirme", Disp(r.MaxDisplacement)), ("En düşük emniyet katsayısı", r.MinSafetyFactor.ToString("0.##", CultureInfo.CurrentCulture))));
            if (r.Displaced.Count > 0)   // [fem-yer-degistirme] what each displacement takes
                _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(r.Displaced.Select(x => (Lang.T($"Kuvvet ({x.Ways} mm)"), (string?)(x.Newtons.ToString("0.##", CultureInfo.CurrentCulture) + " N"))).ToArray()));
            LimitResults(r);   // [fem-yukler] Pages/ModelPage.Loads.cs
            // [kirilma-mekanigi] at a crack's tip the stress is singular and past the yield by its nature: the crack's K is its verdict
            if (r.MinSafetyFactor < 1 && r.Kind != PartStudy.Crack) _study.Children.Add(Colored(Lang.T(!r.SplitsFirst ? "Emniyet katsayısı 1'in altında: parça bu yükte akar (kalıcı şekil değiştirir)."
                : r.Brittle ? "Emniyet katsayısı 1'in altında: parça bu yükte kırılır."
                : r.Layered ? "Emniyet katsayısı 1'in altında: parça bu yükte katmanlarından ayrılır." : "Emniyet katsayısı 1'in altında: parça bu yükte lifi boyunca yarılır."), "B.Danger"));
            if (kept)
                _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("En büyük kalıcı şekil", Disp(r.MaxPermanentDisplacement)), ("En yüksek artık gerilme", Stress(r.MaxResidualVonMises)),
                    ("En büyük plastik şekil değiştirme", Lang.Percent(r.MaxPlasticStrain * 100, "0.###"))));
            if (r.BucklingFactors.Length > 0)
            {
                // [fem-burkulma] the lowest load factor the part buckles at (the others in the notes)
                double b1 = r.BucklingFactors[0];
                _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("Burkulma çarpanı", b1.ToString(b1 >= 100 ? "0" : "0.###", CultureInfo.CurrentCulture))));
                if (r.BucklingFactors[0] < 1) _study.Children.Add(Colored(Lang.T("Bu yükte burkulur"), "B.Danger"));
            }

            // the colour scale: unit, range (automatic or fixed), the bands with their values
            var unitRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            if (_plot is "mises" or "residual") unitRow.Children.Add(Combo(new[] { "MPa", "kPa", "Pa" }, _stressUnit, u => { _stressUnit = u; _fixedScale = false; ShowResult(); BuildStudy(); }));
            if (_plot is "disp" or "set") unitRow.Children.Add(Combo(new[] { "mm", "µm" }, _dispUnit, u => { _dispUnit = u; _fixedScale = false; ShowResult(); BuildStudy(); }));
            if (_plot == "life" && !shaken)
            {
                // [fem-yorulma] how the loads repeat: from nothing to their peak, or reversed
                unitRow.Children.Add(Combo(new[] { "pulsating", "reversed" }, _lifeCycle, c => { _lifeCycle = c; _fixedScale = false; ShowResult(); BuildStudy(); },
                    c => c == "reversed" ? "± " + Lang.T("tepe") : "0 → " + Lang.T("tepe")));
                _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("En kısa ömür", LifeText(r, PlotValues(r).DefaultIfEmpty(LifeTop).Min()))));
            }
            var deformed = new CheckBox { Style = (Style)FindResource("Switch"), Content = Lang.T("Şekil değişimi (büyütülmüş)"), IsChecked = _deformed, Margin = new Thickness(8, 4, 0, 0) };
            deformed.Click += (_, _) => { _deformed = deformed.IsChecked == true; ShowResult(); };
            unitRow.Children.Add(deformed);
            _study.Children.Add(unitRow);
            var (lo, hi) = Range(r);
            var fixedBox = new CheckBox { Style = (Style)FindResource("Switch"), Content = Lang.T("Sabit ölçek"), IsChecked = _fixedScale, Margin = new Thickness(0, 6, 0, 2), };
            fixedBox.Click += (_, _) =>
            {
                _fixedScale = fixedBox.IsChecked == true;
                (_scaleMin, _scaleMax) = (lo, hi);
                ShowResult();
                BuildStudy();
            };
            _study.Children.Add(fixedBox);
            if (_fixedScale)
            {
                _study.Children.Add(Row(Lang.T("En küçük"), Number(_scaleMin, v => { _scaleMin = v; ShowResult(); BuildStudy(); }, double.MinValue, double.MaxValue, true), 90));
                _study.Children.Add(Row(Lang.T("En büyük"), Number(_scaleMax, v => { _scaleMax = v; ShowResult(); BuildStudy(); }, double.MinValue, double.MaxValue, true), 90));
            }

            var (_, unit) = PlotUnit();
            var legend = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            for (int i = ResultBands.Colors.Length - 1; i >= 0; i--)
            {
                int band = _plot is "sf" or "life" or "quality" ? ResultBands.Colors.Length - 1 - i : i;
                double from = lo + (hi - lo) * i / ResultBands.Colors.Length, to = lo + (hi - lo) * (i + 1) / ResultBands.Colors.Length;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 1) };
                row.Children.Add(new Border { Width = 14, Height = 12, Background = new SolidColorBrush(ResultBands.Colors[band]), Margin = new Thickness(0, 0, 6, 0) });
                string text = _plot == "life" ? LifeText(r, from) + " … " + LifeText(r, to) : string.Format(CultureInfo.CurrentCulture, "{0:0.###} … {1:0.###} {2}", from, to, unit);
                row.Children.Add(new TextBlock { Text = text, FontSize = TypeScale.Caption, FontFamily = (FontFamily)FindResource("F.Mono") });
                legend.Children.Add(row);
            }

            _study.Children.Add(legend);
            if (shaken) RandomModes(r);   // [yorulma-omur] the modes after the answer: the stress and life first

            // reliability: how far to trust it
            _study.Children.Add(Overline(Lang.T("Güvenilirlik")));
            // [yorulma-omur] a shaken part has no loaded nodes (its held faces are where it is shaken); [kirilma-mekanigi] a cracked
            // part is meshed and solved by the crack's own run, which counts neither
            bool ownSolve = shaken || r.Kind == PartStudy.Crack;
            _study.Children.Add(Pcb.PcbForms.Caption(ownSolve ? Lang.T($"Ağ: {r.Elements} eleman (T10), eleman boyu {r.ElementSize * 1000:0.##} mm")
                : Lang.T($"Ağ: {r.Elements} eleman (T10), eleman boyu {r.ElementSize * 1000:0.##} mm · {r.FixedNodes} düğüm sabit, {r.LoadedNodes} düğüm yüklü"), 0));
            if (!ownSolve) _study.Children.Add(Pcb.PcbForms.Caption(Lang.T($"Çözücü: {r.Iterations} yineleme, bağıl artık {r.Residual:0.#e0} · toplam yük {r.TotalLoad:0.###} N"), 2));
            if (double.IsNaN(r.MeshGci))
            {
                if (!ownSolve) _study.Children.Add(Pcb.PcbForms.Caption(Lang.T("Ağ yakınsaması denetlenmedi."), 2));
            }
            else
            {
                string extra = double.IsNaN(r.MeshExtrapolated) ? string.Empty : Lang.T($"; ağdan bağımsız değer ≈ {Stress(r.MeshExtrapolated)}");
                _study.Children.Add(Colored(Lang.T($"Ağ belirsizliği (GCI, %98'lik gerilme): %{r.MeshGci * 100:0.#}") + extra, r.MeshGci > 0.1 ? "B.Warning" : "B.TextSecondary"));
            }

            if (PartStudyRunner.ReferenceSolved)
            {
                var rf = PartStudyRunner.Reference();
                _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(("Referans konsol", Disp(rf.Fem)), ("Teori", Disp(rf.Theory)), ("Sapma", Lang.Percent(rf.Deviation * 100, "0.0"))));
            }

            foreach (string n in r.Notes.Skip(1)) _study.Children.Add(Pcb.PcbForms.Caption("• " + Lang.T(n), 2));

            // [validation] the solver's other reference cases, in the guide's validation chapter at its stress section
            var report = new Button
            {
                Content = Lang.T("Doğrulama raporu"),   // the accent as text was 3.6:1 on the light themes
                Style = (Style)FindResource("Btn.Ghost"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(0, 2, 0, 2),
                Margin = new Thickness(0, 4, 0, 0),
            };
            report.Click += (_, _) => (Window.GetWindow(this) as MainWindow)?.ShowHelp("12-dogrulama.md#" + (Lang.Current == "tr" ? "2. Gerilme analizi (FEM, ikinci derece T10 elemanlar)" : "2. Stress analysis (FEM, quadratic T10 elements)"));
            _study.Children.Add(report);

            // the previous solve beside this one
            if (_studyPrevious is { } p)
            {
                _study.Children.Add(Overline(Lang.T("Karşılaştırma (önceki çözüm)")));
                var grid = new Grid();
                // what is compared over its figures: beside them the panel had no room left for its name
                foreach (bool rest in new[] { true, true, false }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = rest ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                var rows = new (string Name, string Before, string Now, double Change)[]
                {
                    ("En yüksek von Mises", Stress(p.MaxVonMises), Stress(r.MaxVonMises), r.MaxVonMises / Math.Max(1e-12, p.MaxVonMises) - 1),
                    ("%98 gerilme", Stress(p.P98), Stress(r.P98), r.P98 / Math.Max(1e-12, p.P98) - 1),
                    ("En büyük yer değiştirme", Disp(p.MaxDisplacement), Disp(r.MaxDisplacement), r.MaxDisplacement / Math.Max(1e-15, p.MaxDisplacement) - 1),
                    ("En düşük emniyet katsayısı", p.MinSafetyFactor.ToString("0.##", CultureInfo.CurrentCulture), r.MinSafetyFactor.ToString("0.##", CultureInfo.CurrentCulture), r.MinSafetyFactor / Math.Max(1e-12, p.MinSafetyFactor) - 1),
                    ("Malzeme", p.Material, r.Material, double.NaN),
                };
                void Cell(string text, int row, int col, bool head = false, int across = 1)
                {
                    var t = new TextBlock { Text = text, FontSize = TypeScale.Caption, Margin = new Thickness(0, 1, 6, 1), TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = head ? FontWeights.SemiBold : FontWeights.Normal };
                    if (across > 1) t.SetResourceReference(TextBlock.ForegroundProperty, "B.TextSecondary");
                    Grid.SetRow(t, row);
                    Grid.SetColumn(t, col);
                    Grid.SetColumnSpan(t, across);
                    grid.Children.Add(t);
                }

                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Cell(Lang.T("Önceki"), 0, 0, true);
                Cell(Lang.T("Şimdiki"), 0, 1, true);
                Cell(Lang.T("Fark"), 0, 2, true);
                for (int i = 0; i < rows.Length; i++)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    int at = 2 * i + 1;
                    Cell(Lang.T(rows[i].Name), at, 0, across: 3);
                    Cell(rows[i].Before, at + 1, 0);
                    Cell(rows[i].Now, at + 1, 1);
                    Cell(double.IsNaN(rows[i].Change) ? string.Empty : (rows[i].Change >= 0 ? "+" : "") + (rows[i].Change * 100).ToString("0.#", CultureInfo.CurrentCulture) + " %", at + 1, 2);
                }

                _study.Children.Add(grid);
                var side = new CheckBox { Style = (Style)FindResource("Switch"), Content = Lang.T("İki görünümde yan yana"), IsChecked = _sideBySide, Margin = new Thickness(0, 8, 0, 0) };
                side.Click += (_, _) =>
                {
                    _sideBySide = side.IsChecked == true;
                    ShowResult();
                    if (!_sideBySide) ShowCompare(false);
                    BuildStudy();
                };
                _study.Children.Add(side);
            }
        }

        /// <summary>--snapshot "study": a bar held at one end and pushed down at the other, solved, its stress on view.</summary>
        internal void StudyForSnapshot(string plot, bool sideBySide = false, string kind = PartStudy.Static, bool large = false, bool loads = false, bool cases = false, bool table = false, bool world = false, bool bolt = false, bool move = false, bool layers = false, bool glass = false)
        {
            _sideBySide = sideBySide;
            var bar = bolt ? PrimitiveBuilder.Tube(20, 5.5, 12, 64) : PrimitiveBuilder.Box(100, 10, 10);
            // [katman-calisma] "study:layers": printed standing up, a third filled
            var o = new ModelObject { Name = Lang.T("Çubuk"), Material = layers ? "PLA" : glass ? "CAM" : "ÇELİK",   // [gevrek-olcut] "study:glass"
                Infill = layers ? 0.3 : 1, Grain = layers ? "x" : null };
            o.SetMesh(bar);
            _ed.Doc.Add(o);
            _ed.Select(o.Id);
            int root = Enumerable.Range(0, bar.Faces.Count).First(f => bar.FaceNormal(f).X < -0.9), tip = Enumerable.Range(0, bar.Faces.Count).First(f => bar.FaceNormal(f).X > 0.9);
            var study = new PartStudy { ObjectId = o.Id, Material = o.Material, ElementSize = kind == PartStudy.Static ? 2.5 : 4, MeshCheck = kind == PartStudy.Static, Kind = kind };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            study.Loads.Add(new StudyLoad { Faces = { tip }, Magnitude = layers || glass ? 30 : plot == "life" ? 360 : kind == PartStudy.Plastic ? 500 : large ? 600 : 100 });
            if (kind == PartStudy.Crack)
            {
                // [kirilma-mekanigi] a 2 mm crack on the top 10 mm from the root, K_IC 50 MPa√m, 300 N swung from nothing (it grows)
                var bb = bar.Bounds;
                study.Loads[0].Magnitude = 300;
                study.CrackSetup = new StudyCrack
                {
                    Point = new[] { bb.Min.X + 10, (bb.Min.Y + bb.Max.Y) / 2, bb.Max.Z }, Normal = new[] { 1.0, 0, 0 }, Front = new[] { 0, 1.0, 0 },
                    LengthMm = 2, ToughnessMpa = 50, DeltaForce = 300,
                };
                study.ElementSize = 2;
            }

            if (kind == PartStudy.RandomVibration)
            {
                // [yorulma-omur] the GEVS level along Z, twenty times its density (63 g rms): a life map with lives on it
                study.Random = StudyRandom.Default();
                foreach (var p in study.Random.Psd) p.G2 *= 20;
            }
            if (loads)
            {
                study.LoadLimits = true;
                // [fem-yukler] "study:loads": the tip twisted, pulled from 60 mm past it, pressed on its top, shaken and spun
                int top = Enumerable.Range(0, bar.Faces.Count).First(f => bar.FaceNormal(f).Z > 0.9);
                study.Loads.Add(new StudyLoad { Faces = { tip }, Kind = StudyLoad.Torque, Magnitude = 5, X = 1, Z = 0 });
                study.Loads.Add(new StudyLoad { Faces = { tip }, Kind = StudyLoad.Remote, Magnitude = 40, X = 0.6, Z = -0.8, At = new double[] { 110, 0, 5 } });
                study.Loads.Add(new StudyLoad { Faces = { top }, Kind = StudyLoad.Point, Magnitude = 200, Radius = 4, At = new double[] { 20, 0, 10 } });
                study.Loads.Add(new StudyLoad { Faces = { Enumerable.Range(0, bar.Faces.Count).First(f => Math.Abs(bar.FaceNormal(f).Y) > 0.9) }, Kind = StudyLoad.Pressure, Magnitude = 50_000 });
                study.Loads.Add(new StudyLoad { Kind = StudyLoad.Acceleration, Magnitude = 5 * 9.81 });
                study.Loads.Add(new StudyLoad { Kind = StudyLoad.Spin, Magnitude = 3000, Z = 1, At = new double[] { -50, 0, 5 } });
            }

            if (cases)
            {
                // [fem-yukler] "study:cases": its own weight and a load across it in two cases, three combinations of them
                study.Loads[0].Case = "G";
                study.Loads.Add(new StudyLoad { Faces = { tip }, Magnitude = 60, Y = 1, Z = 0, Case = "Q" });
                study.LoadCases = true;
                foreach (var (name, g, q) in new[] { ("1,35·G", 1.35, 0.0), ("1,35·G + 1,5·Q", 1.35, 1.5), ("G − 1,5·Q", 1.0, -1.5) })
                    study.Combinations.Add(new StudyCombination { Name = name, Factors = { new StudyCaseFactor { Case = "G", Factor = g }, new StudyCaseFactor { Case = "Q", Factor = q } } });
            }

            if (table) study.Loads[0].History = new List<StudyLoadPoint> { new(0, 0), new(0.5, 1), new(2, 1), new(2.5, 0) };   // [fem-yukler] "study:transient:table"

            study.LargeDisplacement = large;   // [fem-buyuk] a far bent bar (snapshot "study:large"), of PLA
            if (large) study.Material = "PLA";   // [fem-yorulma] the life map: reversed, under the yield, at a load that wears it
            if (plot == "temp")
            {
                // [fem-sinir-kosullari] "study:temp": the tip on a roller along X, the underside on a pad, its ends at 20 and 120 °C
                int under = Enumerable.Range(0, bar.Faces.Count).First(f => bar.FaceNormal(f).Z < -0.9);
                study.Fixtures.Add(new StudyFixture { Faces = { tip }, Y = false, Z = false });
                study.Supports.Add(new StudySupport { Faces = { under }, Stiffness = 0.05, Axis = "z" });
                study.Temperatures.Add(new StudyTemperature { Faces = { root }, Celsius = 20 });
                study.Temperatures.Add(new StudyTemperature { Faces = { tip }, Celsius = 120 });
            }

            if (move)
            {
                // [fem-yer-degistirme] "study:move": the tip taken 0.2 mm down instead of pushed, its axis chosen after it was added
                study.Loads.Clear();
                var taken = new StudyFixture { Faces = { tip }, Y = false, Z = false, MoveX = -0.2, Displaces = true };
                taken.Hold(false, false, true);
                study.Fixtures.Add(taken);
            }

            if (bolt)
            {
                // [civata-onyuk] "study:bolt": a disc clamped by an M10 tightened to 8 kN through its middle, nothing holding it
                study.Fixtures.Clear();
                study.Loads.Clear();
                study.Loads.Add(new StudyLoad { Kind = StudyLoad.Bolt, Magnitude = 8000, Faces = Enumerable.Range(0, bar.Faces.Count).Where(f => Math.Abs(bar.FaceNormal(f).Z) < 0.01 && bar.FaceCenter(f).Length < 6).ToList() });
                study.ElementSize = 2;
                study.MeshCheck = false;
            }

            if (world)
            {
                // [fem-yukler] "study:world": the bar welded to a wall in a world, a 2 kg block on its end let go of; what it carried, no fixture
                var w = new RobotTwin.CoreSim.Sandbox.WorldDocument { Title = "Raf" };
                var wall = w.AddBody("box", 0.02, 0.02, 0.1, new RobotTwin.CoreSim.Sandbox.WorldPose { X = -0.06 }, "steel");
                wall.IsStatic = true;
                var arm = w.AddBody("box", 0.1, 0.01, 0.01, new RobotTwin.CoreSim.Sandbox.WorldPose { Z = 0.05 }, "steel");
                arm.Name = o.Name;
                var block = w.AddBody("box", 0.02, 0.02, 0.02, new RobotTwin.CoreSim.Sandbox.WorldPose { X = 0.04, Z = 0.065 }, "steel");
                block.MassKg = 2;
                w.Joints.Add(new RobotTwin.CoreSim.Sandbox.WorldJoint { Id = w.NextId("J"), Kind = RobotTwin.CoreSim.Sandbox.WorldJointKind.Fixed, ObjectA = arm.Id, ObjectB = wall.Id, AnchorX = -0.05, AnchorZ = 0.055 });
                var run = RobotTwin.CoreSim.Analysis.AnalysisRun.Run(w, new RobotTwin.CoreSim.Analysis.AnalysisSettings { Preset = RobotTwin.CoreSim.Analysis.AnalysisPreset.Custom, Duration = 0.2, OutputRate = 200, Firmware = false, Stress = true, StressObjects = { arm.Id }, StressInstants = 1, StressTargetCells = 100 });
                RobotWin.Studio.Analysis.RecordedLoads.Keep(run, w, new RobotTwin.CoreSim.Automation.ApproximateGeometry(w, RobotTwin.CoreSim.Design.PartLibrary.Default));
                var (entry, origin) = RobotWin.Studio.Analysis.RecordedLoads.For(_ed.Doc.WorldMesh(o))[0];
                study.Fixtures.Clear();
                study.Loads.Clear();
                study.Loads.Add(StudyWorldLoad.Of(entry.Run, entry.ObjectId, origin, moments: 6)!);
            }

            _ed.Doc.Studies = new List<PartStudy> { study };
            if (kind == PartStudy.Static && !world && !bolt) _studyPrevious = PartStudyRunner.Run(bar, new PartStudy { Material = "ALÜMİNYUM", ElementSize = 2.5, Fixtures = study.Clone().Fixtures, Loads = study.Clone().Loads });
            study.Of(o);
            _studyResult = PartStudyRunner.Run(bar, study);
            PartStudyRunner.Reference();
            _studyResultScale = (1, 1, 1);
            _studyResultFor = o.Id;
            _plot = plot;
            if (plot == "life") _lifeCycle = "reversed";
            _studyOn = true;
            SyncBars();
            _dock?.SetVisible("library", false);   // the study's column to itself, results in view
            _dock?.SetVisible("study", true);
            _vp.Rebuild();
            ShowResult();
            BuildStudy();
        }
    }
}
