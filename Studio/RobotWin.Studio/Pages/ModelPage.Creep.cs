using System;
using System.Globalization;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotWin.Studio.Analysis;
using RobotWin.Studio.Shell;
using static RobotWin.Studio.Pcb.PcbForms;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [sunme] A creep study's law and time (docs/gelistirici/tasarim/sunme-calismasi.md): Norton–Bailey's A typed for MPa and
    /// hours as sources give it (the core converts it, StudyCreep.FromMegapascalHours), n, m, the activation energy and the
    /// temperature A was measured at, the part's temperature, the hours the loads are held and the moments kept.
    /// </summary>
    public partial class ModelPage
    {
        private void CreepFields(PartStudy s)
        {
            var c = s.CreepLaw ?? new StudyCreep();
            _study.Children.Add(Overline(Lang.T("Sünme yasası")));

            // a change of n or m keeps A as typed (for MPa and hours): its SI value follows
            void Law(string what, Action<StudyCreep> change) => StudyEdit(what, st =>
            {
                var law = st.CreepLaw ??= new StudyCreep();
                double typed = law.A > 0 ? StudyCreep.ToMegapascalHours(law.A, law.N, law.M) : 0;
                change(law);
                if (typed > 0) law.A = StudyCreep.FromMegapascalHours(typed, law.N, law.M);
            });

            double? shownA = c.A > 0 ? StudyCreep.ToMegapascalHours(c.A, c.N, c.M) : (double?)null;
            _study.Children.Add(Row("A (MPa, h)", OptionalNumber(shownA, "G4", v => StudyEdit("sünme katsayısı A", st =>
            {
                var law = st.CreepLaw ??= new StudyCreep();
                law.A = StudyCreep.FromMegapascalHours(v, law.N, law.M);
            }), 0, 1e6), 110));
            _study.Children.Add(Row("n", Number(c.N, v => Law("sünme üssü n", l => l.N = v), 1, 20, true), 110));
            _study.Children.Add(Row("m", Number(c.M, v => Law("sünme zaman üssü m", l => l.M = v), -0.99, 0, true), 110));
            _study.Children.Add(Row("Q (kJ/mol)", Number(c.ActivationEnergy / 1000, v => Law("etkinleşme enerjisi", l => l.ActivationEnergy = v * 1000), 0, 1000, true), 110));
            if (c.ActivationEnergy > 0)
                _study.Children.Add(Row(Lang.T("Referans sıcaklığı (°C)"), OptionalNumber(c.ReferenceCelsius, "0.##", v => Law("referans sıcaklığı", l => l.ReferenceCelsius = v), -273, 2000), 110));

            _study.Children.Add(Row(Lang.T("Sıcaklık (°C)"), Number(c.Celsius, v => Law("sünme sıcaklığı", l => l.Celsius = v), -273, 2000, true), 110));
            _study.Children.Add(Row(Lang.T("Süre (saat)"), Number(c.Hours, v => Law("sünme süresi", l => l.Hours = v), 0, 1e7), 110));
            _study.Children.Add(Row(Lang.T("An sayısı"), Number(c.Frames, v => Law("sünme anları", l => l.Frames = (int)Math.Round(v)), 2, 200, true), 110));
        }

        // ---------------------------------------------------------------- results

        /// <summary>The moment shown (−1: the end).</summary>
        private int _creepFrame = -1;

        /// <summary>The moment shown, an index into the result's moments; −1 for a study that is not creep.</summary>
        private int CreepFrame(PartStudyResult r) => r.CreepTimes.Length == 0 ? -1 : _creepFrame < 0 || _creepFrame >= r.CreepTimes.Length ? r.CreepTimes.Length - 1 : _creepFrame;

        /// <summary>The displacement at the moment shown (3 a node, m): a creep study's, else the result's own.</summary>
        private double[] FrameDisplacement(PartStudyResult r) => CreepFrame(r) is int k && k >= 0 && k < r.CreepDisplacement.Count ? r.CreepDisplacement[k] : r.Displacement;

        private double[] FrameDisplacementSize(PartStudyResult r)
        {
            var u = FrameDisplacement(r);
            var size = new double[r.Nodes.Length];
            for (int n = 0; n < size.Length && 3 * n + 2 < u.Length; n++) size[n] = Math.Sqrt(u[3 * n] * u[3 * n] + u[3 * n + 1] * u[3 * n + 1] + u[3 * n + 2] * u[3 * n + 2]);
            return size;
        }

        private double[] FrameVonMises(PartStudyResult r) => CreepFrame(r) is int k && k >= 0 && k < r.CreepVonMises.Count ? r.CreepVonMises[k] : r.VonMises;

        /// <summary>A creep study's plotted quantity at its largest over every moment (SI), so the scale holds still in time; null otherwise.</summary>
        private double? CreepPeak(PartStudyResult r)
        {
            if (r.CreepTimes.Length == 0 || _fixedScale) return null;
            return _plot switch
            {
                "disp" => r.CreepDisplacement.Count == 0 ? (double?)null : Enumerable.Range(0, r.CreepDisplacement.Count).Max(k => Enumerable.Range(0, r.Nodes.Length).Max(n => r.CreepDisplacementAt(k, n))),
                "creep" => r.CreepStrain.Count == 0 ? (double?)null : r.CreepStrain.Max(v => v.Length == 0 ? 0 : v.Max()),
                "mises" => r.CreepVonMises.Count == 0 ? (double?)null : r.CreepVonMises.Max(v => v.Length == 0 ? 0 : v.Max()),
                _ => null,
            };
        }

        private static string Hours(double seconds)
        {
            double h = seconds / 3600;
            return h == 0 ? "0 h" : h < 0.01 ? (seconds).ToString("0.##", CultureInfo.CurrentCulture) + " s" : h.ToString(h < 10 ? "0.###" : "0.#", CultureInfo.CurrentCulture) + " h";
        }

        /// <summary>
        /// A creep study's time: the moment shown on a bar (typed in hours too), the part at t = 0 and at the end, and the most
        /// displaced point's displacement against time.
        /// </summary>
        private void CreepResults(PartStudyResult r)
        {
            var times = r.CreepTimes;
            if (times.Length == 0 || r.CreepDisplacement.Count != times.Length) return;
            int frame = CreepFrame(r);
            _study.Children.Add(Overline(Lang.T("Zaman")));

            // the bar over the moments; the box takes hours and goes to the nearest moment
            double HoursAt(double index)
            {
                int i = (int)Math.Floor(Math.Max(0, Math.Min(times.Length - 1, index)));
                int j = Math.Min(times.Length - 1, i + 1);
                double f = Math.Max(0, Math.Min(1, index - i));
                // to a microhour: the last moment is the study's hours, not 999.9999999 refusing a typed 1000
                return Math.Round((times[i] + (times[j] - times[i]) * f) / 3600, 6);
            }

            double IndexAt(double hours)
            {
                int best = 0;
                for (int k = 1; k < times.Length; k++)
                    if (Math.Abs(times[k] / 3600 - hours) < Math.Abs(times[best] / 3600 - hours)) best = k;
                return best;
            }

            var slider = new Slider { Minimum = 0, Maximum = times.Length - 1, Value = frame, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = System.Windows.VerticalAlignment.Center };
            var box = RobotWin.Studio.Theme.SliderInput.Create(slider, "0.###", " h", HoursAt, IndexAt, null, 86);
            slider.ValueChanged += (_, e) =>
            {
                int k = (int)Math.Round(e.NewValue);
                if (k == CreepFrame(r)) return;
                _creepFrame = k;
                ShowResult();
            };
            var bar = new DockPanel { Margin = new System.Windows.Thickness(0, 2, 0, 6) };
            DockPanel.SetDock(box, Dock.Right);
            bar.Children.Add(box);
            bar.Children.Add(slider);
            _study.Children.Add(bar);

            // t = 0 against the end
            string Stress(double pa) => (pa / 1e6).ToString(pa < 1e6 ? "0.###" : "0.#", CultureInfo.CurrentCulture) + " MPa";
            string Disp(double m) => m < 1e-3 ? (m * 1e6).ToString("0.##", CultureInfo.CurrentCulture) + " µm" : (m * 1e3).ToString("0.###", CultureInfo.CurrentCulture) + " mm";
            double MaxDisp(int k) => Enumerable.Range(0, r.Nodes.Length).Max(n => r.CreepDisplacementAt(k, n));
            int end = times.Length - 1;
            // the largest of each at the start and at the end (short labels: the panel is narrow)
            double pct = r.MaxCreepStrain * 100;
            _study.Children.Add(RobotWin.Studio.Theme.InfoTable.Build(
                ("Yer değiştirme, t = 0", Disp(MaxDisp(0))), ("Yer değiştirme, " + Hours(times[end]), Disp(MaxDisp(end))),
                ("von Mises, t = 0", Stress(r.CreepVonMises[0].DefaultIfEmpty().Max())), ("von Mises, " + Hours(times[end]), Stress(r.CreepVonMises[end].DefaultIfEmpty().Max())),
                ("Sünme gerinimi", "%" + (pct > 0 && pct < 0.001 ? pct.ToString("0.##E0", CultureInfo.CurrentCulture) : pct.ToString("0.####", CultureInfo.CurrentCulture)))));

            // the most displaced point against time, on log hours (the moments are spaced so); t = 0 as the dashed elastic line
            if (r.WatchNode >= 0 && r.WatchNode < r.Nodes.Length && times.Length > 2)
            {
                var history = r.DisplacementHistory(r.WatchNode);
                var plot = new LinePlot { Height = 170, Margin = new System.Windows.Thickness(0, 6, 0, 4), Title = Lang.T("En çok yer değiştiren nokta"), XLabel = "t", LogX = true };
                plot.XTickLabel = x => Hours(Math.Pow(10, x) * 3600);
                var xs = Enumerable.Range(1, times.Length - 1).Select(k => Math.Log10(times[k] / 3600)).ToArray();
                plot.Series.Add(new PlotSeries { Name = Lang.T("Yer değiştirme"), Unit = "m", Color = LinePlot.Palette[0], X = xs, Y = history.Skip(1).ToArray() });
                plot.Series.Add(new PlotSeries { Name = "t = 0", Unit = "m", Color = LinePlot.Palette[2], Dashed = true, X = new[] { xs[0], xs[^1] }, Y = new[] { history[0], history[0] } });
                _study.Children.Add(plot);
            }
        }

        /// <summary>
        /// A number box that may stand empty (a value not given yet) and shows its value in <paramref name="format"/> ("G4" for a
        /// creep coefficient of 1e-10); it commits a valid typed value on Enter or focus loss.
        /// </summary>
        private static TextBox OptionalNumber(double? value, string format, Action<double> commit, double min, double max)
        {
            string Shown(double? v) => v is double x ? x.ToString(format, CultureInfo.InvariantCulture) : string.Empty;
            var box = new TextBox { Text = Shown(value) };
            double? current = value;
            var check = RobotWin.Studio.Theme.NumberCheck.Attach(box, string.Empty, t =>
            {
                var r = RobotTwin.CoreSim.Design.NumberInput.Read(t, string.Empty, min, max);
                return r.Ok && r.Value <= min && min >= 0 ? new RobotTwin.CoreSim.Design.NumberRead(RobotTwin.CoreSim.Design.NumberProblem.NotPositive, min) : r;
            });
            void Commit()
            {
                if (box.Text.Trim() == Shown(current)) return;
                var r = check.Take();
                if (r.Ok && (current == null || Math.Abs(r.Value - current.Value) > 1e-15 * Math.Max(1, Math.Abs(r.Value))))
                {
                    current = r.Value;
                    commit(r.Value);
                }

                check.SetQuietly(Shown(current));
            }

            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
            };
            box.LostKeyboardFocus += (_, _) => Commit();
            return box;
        }
    }
}
