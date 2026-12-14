using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [fem-yukler] The loads of a strength study in the part panel: each with its own kind's fields (its size, its direction or
    /// axis along an axis or typed as three numbers, the place it acts, its radius), and the menu that adds one to the
    /// selected faces or, for an acceleration and a spin, to the whole part.
    /// </summary>
    public partial class ModelPage
    {
        /// <summary>The loads (by their place in the list) whose direction is typed as three numbers though it lies along an axis.</summary>
        private readonly HashSet<int> _freeDirections = new HashSet<int>();

        private static string LoadName(string kind) => kind switch
        {
            StudyLoad.Pressure => "Basınç", StudyLoad.Torque => "Tork", StudyLoad.Remote => "Uzak yük", StudyLoad.Point => "Nokta yükü", StudyLoad.Bearing => "Yatak yükü",
            StudyLoad.Acceleration => "İvme", StudyLoad.Spin => "Merkezkaç", StudyLoad.World => "Simülasyon", StudyLoad.Bolt => "Cıvata", _ => "Kuvvet"
        };

        /// <summary>The size's label and what one of its unit is in the study's own.</summary>
        private static (string Label, double Factor) LoadUnit(string kind) => kind switch
        {
            StudyLoad.Pressure => ("Basınç (kPa)", 1000), StudyLoad.Torque => ("Tork (N·m)", 1), StudyLoad.Acceleration => ("İvme (g)", 9.81), StudyLoad.Spin => ("Hız (dev/dk)", 1), StudyLoad.Bolt => ("Sıkma kuvveti (N)", 1),
            _ => ("Kuvvet (N)", 1)
        };

        /// <summary>A load's size as it is read: "100 N", "0,5 N·m".</summary>
        private static string LoadText(string kind, double magnitude)
        {
            var (label, factor) = LoadUnit(kind);
            string unit = Lang.T(label), v = (magnitude / factor).ToString(Math.Abs(magnitude / factor) >= 100 ? "0.#" : "0.###", System.Globalization.CultureInfo.CurrentCulture);
            return v + " " + unit[(unit.IndexOf('(') + 1)..].TrimEnd(')');
        }

        /// <summary>[yuk-oklari] The study's loads on the part in the view, while its panel is open.</summary>
        private void DrawLoads()
        {
            var o = StudyToggle.IsChecked == true ? StudyTarget : null;
            var s = StudyOf(o);
            if (!_loadsWired)
            {
                _loadsWired = true;
                _vp.Loads.Written = LoadText;
                _vp.Loads.Resized += (k, v) => StudyEdit("yük", st => st.Loads[k].Magnitude = v);
                _vp.Loads.Steered += (k, v) =>
                {
                    _freeDirections.Remove(k);
                    StudyEdit("yük yönü", st => (st.Loads[k].X, st.Loads[k].Y, st.Loads[k].Z) = (v.X, v.Y, v.Z));
                };
                _vp.Loads.Typed = (k, v) =>
                {
                    double factor = LoadUnit(StudyOf(StudyTarget)!.Loads[k].Kind).Factor;
                    return Number(Math.Round(v / factor, 9), x => StudyEdit("yük", st => st.Loads[k].Magnitude = x * factor), 0, 1e9);
                };
            }

            if (o == null || s == null || s.Kind == PartStudy.RandomVibration || s.Loads.Count == 0)
            {
                _vp.Loads.Show(new List<StudyLoadMark>(), Array.Empty<double>(), Affine.Identity);
                return;
            }

            // the marks are in the study's frame, the part at its own scale; its place and turn are the view's
            var t = o.Transform;
            double Inv(double k) => Math.Abs(k) > 1e-12 ? 1 / k : 1;
            _vp.Loads.Show(StudyLoadMarks.Of(StudyMesh(o), s), s.Loads.Select(l => l.Magnitude).ToList(), _ed.Doc.WorldMatrix(o) * Affine.Scale(new Vec3(Inv(t.SX), Inv(t.SY), Inv(t.SZ))));
        }

        private bool _loadsWired;

        /// <summary>A new load's size, in the study's own unit.</summary>
        private static double FirstSize(string kind) => kind switch { StudyLoad.Pressure => 100_000, StudyLoad.Torque => 1, StudyLoad.Acceleration => 9.81, StudyLoad.Spin or StudyLoad.Bolt => 1000, _ => 10 };

        private void LoadRows(PartStudy s)
        {
            for (int i = 0; i < s.Loads.Count; i++)
            {
                int k = i;
                var l = s.Loads[i];
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                if (l.FromWorld is { } world)
                {
                    WorldRows(s, world, k);
                    continue;
                }

                string title = l.Faces.Count > 0 ? Lang.T($"{Lang.T(LoadName(l.Kind))} · {l.Faces.Count} yüz") : Lang.T(LoadName(l.Kind));
                row.Children.Add(ItemRow(title, () =>
                {
                    _freeDirections.Clear();
                    StudyEdit("yük kaldırıldı", st => st.Loads.RemoveAt(k));
                }, () => ShowFaces(l.Faces)));
                var (label, factor) = LoadUnit(l.Kind);
                row.Children.Add(Row(Lang.T(label), Number(Math.Round(l.Magnitude / factor, 9), v => StudyEdit("yük", st => st.Loads[k].Magnitude = v * factor), 0, 1e9), 110));
                if (l.Directed) DirectionRows(row, l, k);
                if (l.Kind == StudyLoad.Bolt && StudyTarget is { } held) BoltRows(row, StudyMesh(held), l, k);
                if (l.Kind is StudyLoad.Remote or StudyLoad.Point or StudyLoad.Spin) row.Children.Add(Row(Lang.T("Yer (mm)"), Three(l.At ?? new double[3], (a, v) => StudyEdit("yükün yeri", st =>
                {
                    var at = st.Loads[k].At is { Length: 3 } now ? (double[])now.Clone() : new double[3];
                    at[a] = v;
                    st.Loads[k].At = at;
                })), 168));
                if (l.Kind == StudyLoad.Point) row.Children.Add(Row(Lang.T("Yarıçap (mm)"), Number(l.Radius, v => StudyEdit("yükün yarıçapı", st => st.Loads[k].Radius = v), 0, 1e5, true), 110));
                if (s.LoadCases) row.Children.Add(Row(Lang.T("Yük durumu"), Text(l.Case, v => StudyEdit("yük durumu", st => st.Loads[k].Case = CaseName(v))), 110));
                if (s.Kind == PartStudy.Transient) HistoryRows(row, l, k);
                _study.Children.Add(row);
            }
        }

        /// <summary>[civata-onyuk] A bolt's other fields: the torque that gives its clamping force (T = 0.2·F·d, d its hole's less a tenth) and its head's diameter.</summary>
        private void BoltRows(StackPanel row, PolyMesh mesh, StudyLoad l, int k)
        {
            if (RoundWall.Of(mesh, l.Faces) is not { } hole) return;
            double arm = StudyLoad.NutFactor * StudyLoad.BoltDiameter(hole.Radius), own = 2 * StudyLoad.BoltHead * hole.Radius;
            row.Children.Add(Row(Lang.T("Sıkma torku (N·m)"), Number(Math.Round(l.Magnitude * arm, 4), v => StudyEdit("yük", st => st.Loads[k].Magnitude = v / arm), 0, 1e6), 110));
            row.Children.Add(Row(Lang.T("Baş çapı (mm)"), Number(Math.Round(l.Radius > 0 ? 2 * l.Radius : own, 2), v => StudyEdit("cıvatanın başı", st => st.Loads[k].Radius = v / 2), 0, 1e5), 110));
        }

        /// <summary>[fem-yukler] A load taken from a simulation: the part it was recorded on and which of its moments are studied.</summary>
        private void WorldRows(PartStudy s, StudyWorldLoad world, int k)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            row.Children.Add(ItemRow(Lang.T(LoadName(StudyLoad.World)) + " · " + world.Name, () => StudyEdit("yük kaldırıldı", st => st.Loads.RemoveAt(k)), null));
            string Moment(int i) => i < 0 ? Lang.T($"Tümü ({world.Moments.Count})") : $"{world.Moments[i].Time:0.###} s · {world.Moments[i].Total:0.#} N";
            if (world.Moments.Count > 1)
                row.Children.Add(Row(Lang.T("An"), Combo(Enumerable.Range(-1, world.Moments.Count + 1), world.Only ?? -1, i => StudyEdit("yükün anı", st => st.Loads[k].FromWorld!.Only = i < 0 ? null : i), Moment), 150));
            else row.Children.Add(Pcb.PcbForms.Caption(Moment(0), 2));
            if (s.LoadCases) row.Children.Add(Row(Lang.T("Yük durumu"), Text(s.Loads[k].Case, v => StudyEdit("yük durumu", st => st.Loads[k].Case = CaseName(v))), 110));
            _study.Children.Add(row);
        }

        /// <summary>[fem-yukler] The menu's "From simulation": the renders' recorded loads on a part of this one's shape, at their hardest moments.</summary>
        private MenuItem WorldLoadMenu(ModelObject o, PartStudy s)
        {
            var sub = new MenuItem { Header = Lang.T("Simülasyondan") };
            var found = RobotWin.Studio.Analysis.RecordedLoads.For(_ed.Doc.WorldMesh(o));
            foreach (var (entry, origin) in found)
            {
                string name = entry.Name + " · " + (entry.Run.WorldTitle.Length > 0 ? entry.Run.WorldTitle + " · " : string.Empty) + $"{entry.To - entry.From:0.##} s";
                sub.Items.Add(Item(name, null, () => AddWorldLoad(o, entry, origin)));
            }

            if (found.Count == 0) sub.Items.Add(Item(Lang.T("Kayıtlı yük yok"), null, () => { }, false));
            sub.IsEnabled = s.Moments.Count == 0;
            return sub;
        }

        private void AddWorldLoad(ModelObject o, RobotWin.Studio.Analysis.RecordedLoads.Entry entry, Vec3 origin)
        {
            if (StudyWorldLoad.Of(entry.Run, entry.ObjectId, origin) is not { } load) return;
            load.FromWorld = load.FromWorld!.InOwnAxes(_ed.Doc, o);
            StudyEdit("simülasyondan yük", st => st.Loads.Add(load));
        }

        private static string CaseName(string typed) => typed.Trim() is { Length: > 0 } name ? name : "1";

        /// <summary>A load's course in time: none (the study's own), or a table of times (ms) and factors, typed or read from a CSV file.</summary>
        private void HistoryRows(StackPanel row, StudyLoad l, int k)
        {
            void History(string what, Action<List<StudyLoadPoint>> change) => StudyEdit(what, st => change(st.Loads[k].History ??= new List<StudyLoadPoint>()));
            void FromFile()
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Lang.Filter("CSV (*.csv;*.txt)|*.csv;*.txt") };
                if (dlg.ShowDialog() != true) return;
                List<StudyLoadPoint> read;
                try
                {
                    read = StudyLoadPoint.Read(System.IO.File.ReadAllText(dlg.FileName));
                }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                {
                    _ed.Status(ex.Message);
                    return;
                }

                if (read.Count == 0) _ed.Status(Lang.T("Dosyada iki sütunlu sayı yok"));
                else StudyEdit("zaman tablosu", st => st.Loads[k].History = read);
            }

            if (l.History is not { } table)
            {
                row.Children.Add(Buttons(Button(Lang.T("+ Zaman tablosu"), (_, _) => History("zaman tablosu", h => h.AddRange(new[] { new StudyLoadPoint(0, 0), new StudyLoadPoint(1, 1) }))),
                    Button("CSV…", (_, _) => FromFile())));
                return;
            }

            Grid Line(UIElement a, UIElement b, UIElement? c)
            {
                var g = new Grid { Margin = new Thickness(0, 0, 0, 3) };
                foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(28) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
                int col = 0;
                foreach (var e in new[] { a, b, c })
                {
                    if (e is FrameworkElement fe && col < 2) fe.Margin = new Thickness(0, 0, 6, 0);
                    if (e != null)
                    {
                        Grid.SetColumn(e, col);
                        g.Children.Add(e);
                    }

                    col++;
                }

                return g;
            }

            row.Children.Add(Line(new TextBlock { Text = "t (ms)", Style = (Style)FindResource("Text.Caption") }, new TextBlock { Text = Lang.T("Çarpan"), Style = (Style)FindResource("Text.Caption") }, null));
            const int most = 12;   // a file's hundreds of points are not typed over: their number instead
            for (int i = 0; i < table.Count && table.Count <= most; i++)
            {
                int n = i;
                var del = new Button { Content = "×", Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(6, 0, 6, 0), ToolTip = Lang.T("Kaldır"), IsEnabled = table.Count > 1 };
                del.Click += (_, _) => History("zaman tablosu", h => h.RemoveAt(n));
                row.Children.Add(Line(Number(table[n].Ms, v => History("zaman tablosu", h => h[n].Ms = v), 0, 1e6, true), Number(table[n].Factor, v => History("zaman tablosu", h => h[n].Factor = v), -1e6, 1e6, true), del));
            }

            if (table.Count > most) row.Children.Add(Pcb.PcbForms.Caption(Lang.T($"{table.Count} satır") + $" · {table[0].Ms:0.###} … {table[^1].Ms:0.###} ms", 2));
            var buttons = new List<UIElement>();
            if (table.Count < most)
                buttons.Add(Button(Lang.T("+ Satır"), (_, _) => History("zaman tablosu", h =>
                {
                    var last = h.Count > 0 ? h[^1] : new StudyLoadPoint(0, 1);
                    double step = h.Count > 1 ? Math.Max(1e-3, last.Ms - h[^2].Ms) : 1;
                    h.Add(new StudyLoadPoint(Math.Round(last.Ms + step, 6), last.Factor));
                })));
            buttons.Add(Button("CSV…", (_, _) => FromFile()));
            buttons.Add(Button(Lang.T("Tabloyu kaldır"), (_, _) => StudyEdit("zaman tablosu kaldırıldı", st => st.Loads[k].History = null)));
            row.Children.Add(Buttons(buttons.ToArray()));
        }

        /// <summary>The load cases' switch, the weight's case and the factored combinations: a name and a factor for each case.</summary>
        private void CaseRows(PartStudy s)
        {
            if (!s.LoadCases && (s.Kind != PartStudy.Static || s.LargeDisplacement)) return;
            if (s.LoadCases && s.Gravity) _study.Children.Add(Row(Lang.T("Yerçekiminin durumu"), Text(s.GravityCase, v => StudyEdit("yük durumu", st => st.GravityCase = CaseName(v))), 110));
            var on = new CheckBox { Style = (Style)FindResource("Switch"), Content = Lang.T("Yük durumları"), IsChecked = s.LoadCases, Margin = new Thickness(0, 4, 0, 0) };
            on.Click += (_, _) => StudyEdit("yük durumları", st => st.LoadCases = on.IsChecked == true);
            _study.Children.Add(on);
            if (s.Kind == PartStudy.Static && !s.LargeDisplacement)
            {
                var limits = new CheckBox { Style = (Style)FindResource("Switch"), Content = Lang.T("Akma sınırındaki yük"), IsChecked = s.LoadLimits, Margin = new Thickness(0, 4, 0, 0) };
                limits.Click += (_, _) => StudyEdit("akma sınırındaki yük", st => st.LoadLimits = limits.IsChecked == true);
                _study.Children.Add(limits);
            }

            if (!s.LoadCases) return;
            var cases = s.Cases();
            _study.Children.Add(Overline(Lang.T("Kombinasyonlar")));
            for (int i = 0; i < s.Combinations.Count; i++)
            {
                int k = i;
                var c = s.Combinations[i];
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var del = new Button { Content = "×", Style = (Style)FindResource("Btn.Ghost"), Padding = new Thickness(6, 0, 6, 0), ToolTip = Lang.T("Kaldır") };
                del.Click += (_, _) => StudyEdit("kombinasyon kaldırıldı", st => st.Combinations.RemoveAt(k));
                DockPanel.SetDock(del, Dock.Right);
                head.Children.Add(del);
                head.Children.Add(Text(c.Name, v => StudyEdit("kombinasyonun adı", st => st.Combinations[k].Name = v.Trim())));
                row.Children.Add(head);
                foreach (string name in cases)
                    row.Children.Add(Row(name, Number(c.Of(name), v => StudyEdit("kombinasyonun çarpanı", st =>
                    {
                        var factors = st.Combinations[k].Factors;
                        factors.RemoveAll(f => f.Case == name);
                        if (v != 0) factors.Add(new StudyCaseFactor { Case = name, Factor = v });
                    }), -1e4, 1e4, true), 110));
                _study.Children.Add(row);
            }

            _study.Children.Add(Buttons(Button(Lang.T("+ Kombinasyon"), (_, _) => StudyEdit("kombinasyon", st => st.Combinations.Add(new StudyCombination
            {
                Name = "K" + (st.Combinations.Count + 1), Factors = st.Cases().Select(n => new StudyCaseFactor { Case = n }).ToList()
            })))));
        }

        /// <summary>How far the loads can go before the part yields: all together (a factor), and each alone with the others as they are.</summary>
        private void LimitResults(PartStudyResult r)
        {
            if (double.IsNaN(r.LimitFactor) || StudyTarget is not { } o || StudyOf(o) is not { } s) return;
            string Number3(double v) => double.IsInfinity(v) ? "∞" : v.ToString(v >= 1000 ? "0" : v >= 10 ? "0.#" : "0.###", System.Globalization.CultureInfo.CurrentCulture);
            var rows = new List<(string, string)> { ("Tüm yükler", "× " + Number3(r.LimitFactor)) };
            foreach (var l in r.Limits)
            {
                var (label, factor) = LoadUnit(l.Kind);
                string name = Lang.T(LoadName(l.Kind)) + (r.Limits.Count(x => x.Kind == l.Kind) > 1 ? " " + (r.Limits.Where(x => x.Kind == l.Kind).ToList().IndexOf(l) + 1) : string.Empty);
                rows.Add((name, Number3(l.Magnitude / factor) + " " + Lang.T(label)[(Lang.T(label).IndexOf('(') + 1)..].TrimEnd(')')));
            }

            _study.Children.Add(Pcb.PcbForms.Caption(Lang.T("Akma sınırındaki yük") + (r.Cases.Count > 0 ? " · " + r.Cases[r.WorstCase].Name : string.Empty), 6));
            _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(rows.ToArray()));
        }

        /// <summary>A study with load cases: the combination shown (the worst one first) and each one's highest stress and safety factor.</summary>
        private void CaseResults(PartStudyResult r)
        {
            if (r.Cases.Count == 0) return;
            _study.Children.Add(Row(Lang.T(double.IsNaN(r.Cases[0].Time) ? "Kombinasyon" : "An"), Combo(Enumerable.Range(0, r.Cases.Count), r.ShownCase, i =>
            {
                r.Show(i);
                ShowResult();
                BuildStudy();
            }, i => r.Cases[i].Name), 130));
            var table = new Grid { Margin = new Thickness(0, 2, 0, 6) };
            foreach (var w in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(52) }) table.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            void Cell(string text, int row, int col, bool head, bool worst)
            {
                var t = new TextBlock { Text = text, Style = (Style)FindResource("Text.Caption"), TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = col == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right, Margin = new Thickness(0, 1, 0, 1) };
                if (worst) t.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
                if (!head && col > 0) t.FontFamily = (System.Windows.Media.FontFamily)FindResource("F.Mono");
                Grid.SetRow(t, row);
                Grid.SetColumn(t, col);
                table.Children.Add(t);
            }

            table.RowDefinitions.Add(new RowDefinition());
            Cell("von Mises", 0, 1, true, false);
            Cell(Lang.T("Emniyet"), 0, 2, true, false);
            for (int i = 0; i < r.Cases.Count; i++)
            {
                table.RowDefinitions.Add(new RowDefinition());
                var c = r.Cases[i];
                bool worst = i == r.WorstCase;
                Cell(c.Name, i + 1, 0, false, worst);
                Cell((c.MaxVonMises / 1e6).ToString(c.MaxVonMises < 1e6 ? "0.###" : "0.#", System.Globalization.CultureInfo.CurrentCulture) + " MPa", i + 1, 1, false, worst);
                Cell(c.MinSafetyFactor.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture), i + 1, 2, false, worst);
            }

            _study.Children.Add(table);
        }

        /// <summary>A load's direction (a torque's or a spin's axis): along an axis, or three numbers.</summary>
        private void DirectionRows(StackPanel row, StudyLoad l, int k)
        {
            bool axis = l.Kind is StudyLoad.Torque or StudyLoad.Spin;
            var dirs = new[] { "−Z", "+Z", "−X", "+X", "−Y", "+Y", "xyz" };
            double size = Math.Sqrt(l.X * l.X + l.Y * l.Y + l.Z * l.Z);
            string now = size <= 0 || _freeDirections.Contains(k) ? "xyz"
                : l.Z < -0.999999 * size ? "−Z" : l.Z > 0.999999 * size ? "+Z" : l.X < -0.999999 * size ? "−X" : l.X > 0.999999 * size ? "+X" : l.Y < -0.999999 * size ? "−Y" : l.Y > 0.999999 * size ? "+Y" : "xyz";
            row.Children.Add(Row(Lang.T(axis ? "Eksen" : "Yön"), Combo(dirs, now, d =>
            {
                if (d == "xyz")
                {
                    _freeDirections.Add(k);
                    BuildStudy();
                    return;
                }

                _freeDirections.Remove(k);
                StudyEdit("yük yönü", st =>
                {
                    var ld = st.Loads[k];
                    (ld.X, ld.Y, ld.Z) = d switch { "+Z" => (0.0, 0.0, 1.0), "−X" => (-1.0, 0.0, 0.0), "+X" => (1.0, 0.0, 0.0), "−Y" => (0.0, -1.0, 0.0), "+Y" => (0.0, 1.0, 0.0), _ => (0.0, 0.0, -1.0) };
                });
            }, d => d == "xyz" ? "X, Y, Z" : d), 110));
            if (now != "xyz") return;
            row.Children.Add(Row("X, Y, Z", Three(new[] { l.X, l.Y, l.Z }, (a, v) =>
            {
                _freeDirections.Add(k);
                StudyEdit("yük yönü", st =>
                {
                    var ld = st.Loads[k];
                    if (a == 0) ld.X = v;
                    else if (a == 1) ld.Y = v;
                    else ld.Z = v;
                });
            }), 168));
        }

        /// <summary>Three number boxes in a row (a place or a direction).</summary>
        private static UniformGrid Three(double[] values, Action<int, double> commit)
        {
            var grid = new UniformGrid { Columns = 3 };
            for (int a = 0; a < 3; a++)
            {
                int k = a;
                var box = Number(k < values.Length ? Math.Round(values[k], 6) : 0, v => commit(k, v), -1e6, 1e6, true);
                box.Margin = new Thickness(0, 0, k < 2 ? 4 : 0, 0);
                box.Padding = new Thickness(4, 4, 4, 4);   // three to a row: the digits, not the padding
                grid.Children.Add(box);
            }

            return grid;
        }

        /// <summary>The kinds a study of this kind takes: a crack's act on its surface, a topology's do not hang on the part's mass: neither an acceleration nor a spin.</summary>
        private static IEnumerable<string> LoadKinds(PartStudy s) => StudyLoad.Kinds.Where(k =>
            s.Kind is not (PartStudy.Crack or PartStudy.Topology) || k is not (StudyLoad.Acceleration or StudyLoad.Spin));

        private void ShowLoadMenu(UIElement target, ModelObject o, PartStudy s)
        {
            var menu = new ContextMenu();
            foreach (string kind in LoadKinds(s)) menu.Items.Add(Item(LoadName(kind), null, () => AddStudyLoad(o, kind)));
            if (s.Kind != PartStudy.Crack)
            {
                menu.Items.Add(new Separator());
                if (s.Kind != PartStudy.Topology) menu.Items.Add(WorldLoadMenu(o, s));
                menu.Items.Add(Item("Sıcaklık", null, () =>
                {
                    if (FacesForLoad() is { } faces) StudyEdit("sıcaklık", st => st.Temperatures.Add(new StudyTemperature { Faces = faces }));
                }));
            }

            Open(menu, target);
        }

        /// <summary>The selected faces; none: said on the status line.</summary>
        private List<int>? FacesForLoad()
        {
            var faces = PickedFaces();
            if (faces.Count > 0) return faces;
            _ed.Status(Lang.T("Yüz seçilmedi"));
            return null;
        }

        /// <summary>
        /// Adds a load of a kind to the selected faces, its direction read off them: a torque's and a spin's axis the round
        /// wall's they make (its centre too) or a flat face's normal, a pin's push across its hole, a point's into the surface.
        /// </summary>
        private void AddStudyLoad(ModelObject o, string kind)
        {
            var load = new StudyLoad { Kind = kind, Magnitude = FirstSize(kind) };
            var faces = load.Whole ? PickedFaces() : FacesForLoad();
            if (faces == null) return;
            var mesh = StudyMesh(o);
            faces = faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToList();
            if (!load.Whole) load.Faces = faces;
            var wall = RoundWall.Of(mesh, faces);
            var middle = faces.Count > 0 ? faces.Aggregate(Vec3.Zero, (v, f) => v + mesh.FaceCenter(f)) / faces.Count : (mesh.Bounds.Min + mesh.Bounds.Max) / 2;
            void Along(Vec3 v)
            {
                v = v.Normalized();
                (load.X, load.Y, load.Z) = (Math.Round(v.X, 6) + 0.0, Math.Round(v.Y, 6) + 0.0, Math.Round(v.Z, 6) + 0.0);
            }

            if (kind is StudyLoad.Torque or StudyLoad.Spin) Along(wall?.Axis ?? (faces.Count > 0 ? mesh.FaceNormal(faces[0]) : Vec3.UnitZ));
            if (kind == StudyLoad.Point) Along(-mesh.FaceNormal(faces[0]));
            if (kind == StudyLoad.Bearing && wall is { } hole && Math.Abs(hole.Axis.Z) > 0.7) Along(Vec3.UnitX);   // −Z would be along it
            if (kind is StudyLoad.Remote or StudyLoad.Point or StudyLoad.Spin)
            {
                var at = kind == StudyLoad.Point ? mesh.FaceCenter(faces[0]) : wall?.Centre ?? middle;   // a point load on the wall itself, not on its axis
                load.At = new[] { Math.Round(at.X, 3) + 0.0, Math.Round(at.Y, 3) + 0.0, Math.Round(at.Z, 3) + 0.0 };   // + 0: no "-0"
            }

            StudyEdit(kind switch { StudyLoad.Pressure => "basınç", StudyLoad.Force => "kuvvet", _ => "yük" }, st => st.Loads.Add(load));
        }
    }
}
