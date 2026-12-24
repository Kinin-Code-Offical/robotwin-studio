using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>
    /// [api-rapor] A render as one page to keep or send: what was run, the charts (energy, the bodies' speeds, the parts'
    /// stress, the circuit's power) drawn as SVG in the page, the render's reports as tables and the events. Nothing outside
    /// the file: it opens in any browser, offline, and prints. In English, or in Turkish for the app's Turkish.
    /// </summary>
    /// <summary>
    /// [api-deney] What a report carries besides the recording: the replay as a moving picture (an animated GIF, inside the
    /// page) and the experiment it was run for (its verdict, criteria and every run).
    /// </summary>
    public sealed class ReportExtras
    {
        public byte[]? Gif { get; set; }

        public string GifCaption { get; set; } = string.Empty;

        public Automation.ExperimentResult? Experiment { get; set; }

        public string ExperimentWorld { get; set; } = string.Empty;
    }

    public static class AnalysisReport
    {
        private static readonly string[] Palette = { "#2563eb", "#dc2626", "#16a34a", "#d97706", "#7c3aed", "#0891b2" };

        /// <summary>The page. <paramref name="nameOf"/> turns a recording's key (an object id, "O2:shaft") into the world's name.</summary>
        public static string Html(AnalysisResult r, bool english = true, Func<string, string>? nameOf = null, ReportExtras? extras = null)
        {
            var page = new Page(english, nameOf);
            string title = r.WorldTitle.Length > 0 ? r.WorldTitle : "RobotWin";
            var sb = page.Sb;
            sb.Append("<!doctype html><html lang=\"").Append(english ? "en" : "tr").Append("\"><head><meta charset=\"utf-8\">")
              .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>").Append(E(title)).Append(" · ")
              .Append(page.T("render raporu", "render report")).Append("</title><style>").Append(Css).Append("</style></head><body><main>");
            sb.Append("<h1>").Append(E(title)).Append("</h1>");
            FindingsSection(page, r, english);
            Summary(page, r);
            if (extras?.Experiment is { } experiment) ExperimentSection(page, experiment, extras.ExperimentWorld);
            if (extras?.Gif is { Length: > 0 } gif) ReplaySection(page, gif, extras.GifCaption);
            EnergySection(page, r);
            MotionSection(page, r);
            PlateSection(page, r);
            FlexSection(page, r);
            JointsSection(page, r);
            ContactsSection(page, r);
            StressSection(page, r);
            FatigueSection(page, r);
            SpectrumSection(page, r);
            PowerSection(page, r);
            EventsSection(page, r);
            sb.Append("<footer>").Append(E(page.T("RobotWin Studio ile kaydedildi", "Recorded with RobotWin Studio"))).Append(" · ")
              .Append(r.Created.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(" UTC</footer>");
            sb.Append("</main></body></html>");
            return sb.ToString();
        }

        // ================================================================ sections

        private static void Summary(Page p, AnalysisResult r)
        {
            var s = r.Settings;
            var rows = new List<string[]>
            {
                new[] { p.T("Simüle edilen", "Simulated"), p.N(r.SimulatedSeconds, "0.###") + " s" },
                new[] { p.T("Doğruluk", "Accuracy"), s.Accuracy switch
                {
                    AccuracyPreset.Fast => p.T("Hızlı", "Fast"), AccuracyPreset.Standard => p.T("Standart", "Standard"),
                    AccuracyPreset.Fine => p.T("Hassas", "Fine"), AccuracyPreset.Reference => p.T("Referans", "Reference"), _ => s.Accuracy.ToString(),
                } },
                new[] { p.T("Kayıt", "Recording"), p.N(r.Channels.Count, "0") + " " + p.T("örnek", "samples") + " × " + p.N(r.Channels.Channels.Count, "0") + " " + p.T("kanal", "channels") },
                new[] { p.T("Hesap süresi", "Took"), p.N(r.WallSeconds, "0.#") + " s" },
            };
            if (r.Stress.Count > 0) rows.Add(new[] { p.T("Gerilmesi çözülen", "Stress solved for"), string.Join(", ", r.Stress.Select(x => x.Name)) });
            if (r.HaltReason.Length > 0) rows.Add(new[] { p.T("Durdu", "Halted"), r.HaltReason });
            if (r.Cancelled) rows.Add(new[] { p.T("Durum", "State"), p.T("yarıda kesildi", "cancelled") });
            p.Table(null, rows, "summary");
        }

        /// <summary>[ai-ozet] The run in a few lines first: what failed and when, what came just before it, the warnings, the numbers worth knowing.</summary>
        private static void FindingsSection(Page p, AnalysisResult r, bool english)
        {
            var s = RunSummary.Of(r, !english);
            p.Sb.Append("<p class=\"headline ").Append(s.Failures > 0 ? "fail" : s.Warnings > 0 ? "warn" : "pass").Append("\">").Append(E(s.Headline)).Append("</p>");
            if (s.Findings.Count == 0) return;
            p.Sb.Append("<ul class=\"findings\">");
            foreach (var f in s.Findings)
            {
                string cls = f.Severity == SummarySeverity.Failure ? "fail" : f.Severity == SummarySeverity.Warning ? "warn" : "info";
                string tag = f.Severity == SummarySeverity.Failure ? p.T("arıza", "failure") : f.Severity == SummarySeverity.Warning ? p.T("uyarı", "warning") : p.T("not", "note");
                p.Sb.Append("<li><b class=\"").Append(cls).Append("\">").Append(E(tag)).Append("</b>");
                if (double.IsFinite(f.Time)) p.Sb.Append("<span class=\"t\">").Append(E(p.N(f.Time, "0.###"))).Append(" s</span>");
                if (f.Source.Length > 0) p.Sb.Append(E(p.Name(f.Source))).Append(": ");
                p.Sb.Append(E(f.Text));
                if (f.Count > 1) p.Sb.Append(" (×").Append(f.Count.ToString(CultureInfo.InvariantCulture)).Append(')');
                if (f.Cause.Length > 0) p.Sb.Append("<span class=\"cause\">").Append(E(f.Cause)).Append("</span>");
                p.Sb.Append("</li>");
            }

            p.Sb.Append("</ul>");
        }

        private static void EnergySection(Page p, AnalysisResult r)
        {
            var store = r.Channels;
            var series = new[] { ("scene/ke", p.T("Kinetik", "Kinetic")), ("scene/pe", p.T("Potansiyel", "Potential")), ("scene/e", p.T("Mekanik", "Mechanical")) }
                .Select(c => (Name: c.Item2, Ch: store.Find(c.Item1))).Where(c => c.Ch != null && c.Ch.Count > 1).ToList();
            if (series.Count == 0) return;
            p.H2(p.T("Enerji bilançosu", "Energy balance"));
            p.Chart(store.TimeArray(), series.Select(c => (c.Name, c.Ch!.ToArray())).ToList(), "J");
            var e = RenderReports.Energy(r);
            p.Table(new[] { p.T("Büyüklük", "Quantity"), "J" }, new List<string[]>
            {
                new[] { p.T("Sondaki kinetik enerji", "Kinetic energy at the end"), p.N(e.KineticEnd) },
                new[] { p.T("Potansiyel enerjinin değişimi", "Change of potential energy"), p.N(e.PotentialChange) },
                new[] { p.T("Mekanik enerjinin değişimi", "Change of mechanical energy"), p.N(e.MechanicalChange) },
                new[] { p.T("Pillerin verdiği", "Given by the batteries"), p.N(e.BatteryOutJ) },
                new[] { p.T("Sürücülerin işi", "The drives' work"), p.N(e.JointWorkJ) },
                new[] { p.T("Parçalarda ısıya dönen", "Turned to heat in the parts"), p.N(e.DeviceHeatJ) },
            });
        }

        private static void MotionSection(Page p, AnalysisResult r)
        {
            var rows = RenderReports.Motion(r);
            if (rows.Count == 0) return;
            p.H2(p.T("Hareket", "Motion"));
            var store = r.Channels;
            // a flexible body by its middle (RenderReports.Series), not by one of its pieces
            var speeds = rows.Take(4).Select(m => (Name: p.Name(m.Name), Y: RenderReports.Series(r, m.Id, "v"))).Where(c => c.Y != null && c.Y.Length > 1)
                .Select(c => (c.Name, c.Y!)).ToList();
            if (speeds.Count > 0) p.Chart(store.TimeArray(), speeds, "m/s");
            var heights = rows.Take(4).Select(m => (Name: p.Name(m.Name) + " · " + p.T("yükseklik", "height"), Y: RenderReports.Series(r, m.Id, "pz")))
                .Where(c => c.Y != null && c.Y.Length > 1).Select(c => (c.Name, c.Y!)).ToList();
            if (heights.Count > 0) p.Chart(store.TimeArray(), heights, "m");
            p.Table(new[] { p.T("Gövde", "Body"), p.T("Yol (m)", "Path (m)"), p.T("En yüksek hız (m/s)", "Top speed (m/s)"), p.T("En yüksek ivme (m/s²)", "Top acceleration (m/s²)"),
                    p.T("Yükseklik farkı (m)", "Height range (m)"), p.T("Yer değiştirme (m)", "Displacement (m)") },
                rows.Select(m => new[] { p.Name(m.Name), p.N(m.PathM), p.N(m.MaxSpeed), p.N(m.MaxAcceleration, "0.##"), p.N(m.RiseM), p.N(m.DisplacementM) }).ToList());
        }

        /// <summary>
        /// [api-deney] The experiment: its verdict first, what it ran, each metric's criterion with its statistics, then
        /// every run's values and what it missed.
        /// </summary>
        private static void ExperimentSection(Page p, Automation.ExperimentResult x, string world)
        {
            var spec = x.Spec;
            p.H2(p.T("Deney", "Experiment") + ": " + spec.Name);
            int total = x.Runs.Count, failed = x.Runs.Count(r => r.Error.Length > 0);
            if (x.HasCriteria)
            {
                bool ok = x.AcceptedRuns == total && total > 0;
                p.Verdict(ok, ok ? p.T("Geçti", "Passed") : p.T("Geçmedi", "Not passed"),
                    string.Format(CultureInfo.InvariantCulture, p.T("{0} koşunun {1} tanesi her ölçütü sağladı.", "{1} of {0} runs met every criterion."), total, x.AcceptedRuns));
            }

            var rows = new List<string[]>();
            if (world.Length > 0) rows.Add(new[] { p.T("Dünya", "World"), world });
            rows.Add(new[] { p.T("Her koşu", "Each run"), p.N(spec.Duration) + " s, " + p.T("örnekleme", "sampled every") + " " + p.N(spec.SampleInterval * 1000) + " ms" });
            rows.Add(new[] { p.T("Koşular", "Runs"), x.Combinations.Count + " × " + spec.Repeats + " " + p.T("tohum", "seeds") + " (" + spec.Seed + "–" + (spec.Seed + spec.Repeats - 1) + ") = " + total
                + (failed > 0 ? ", " + failed + " " + p.T("başarısız", "failed") : string.Empty) });
            rows.Add(new[] { p.T("Parça toleransları", "Part tolerances"), spec.Tolerances ? p.T("her koşuda çekildi (Monte Carlo)", "drawn per run (Monte Carlo)") : p.T("tasarımdaki gibi", "as the design sets them") });
            foreach (var f in spec.Factors) rows.Add(new[] { p.T("Etken", "Factor") + " " + f.Target, string.Join(", ", f.Levels()) });
            if (spec.MadeWith is { Length: > 0 } made) rows.Add(new[] { p.T("Sürüm", "Made with"), made });
            rows.Add(new[] { p.T("Hesap süresi", "Took"), p.N(x.Elapsed.TotalSeconds, "0.#") + " s" });
            p.Table(null, rows, "summary");

            // each metric: what it measures, its criterion, and over each combination's runs its spread and how many passed
            var criteria = spec.Metrics.Select(m => string.IsNullOrWhiteSpace(m.Accept) ? null : Automation.AcceptCriterion.Parse(m.Accept!)).ToList();
            bool theory = spec.Metrics.Any(m => m.Theory != null);
            var heads = new List<string> { p.T("Ölçüt", "Metric"), p.T("Ölçtüğü", "Measures"), p.T("Kabul", "Accepted at") };
            heads.AddRange(x.Factors);
            heads.AddRange(new[] { "n", p.T("ortalama", "mean"), p.T("en az – en çok", "min – max"), p.T("%95 GA", "95 % CI") });
            if (theory) heads.AddRange(new[] { p.T("teori", "theory"), p.T("fark", "difference") });
            heads.Add(p.T("geçen", "passed"));
            var metricRows = new List<string[]>();
            for (int m = 0; m < x.Metrics.Count; m++)
            {
                for (int c = 0; c < x.Combinations.Count; c++)
                {
                    var s = x.StatOf(c, m);
                    var row = new List<string> { x.Metrics[m], spec.Metrics[m].Reduce + " · " + spec.Metrics[m].Source, criteria[m]?.Text ?? "–" };
                    row.AddRange(x.Combinations[c]);
                    int mi = m, ci = c;
                    var runs = x.Runs.Where(r => r.Combination == ci).ToList();
                    row.AddRange(new[]
                    {
                        s.N.ToString(CultureInfo.InvariantCulture), Num(p, s.Mean), s.N > 0 ? Num(p, s.Min) + " – " + Num(p, s.Max) : "–",
                        s.N > 1 ? Num(p, s.Mean - s.Ci95) + " – " + Num(p, s.Mean + s.Ci95) : "–",
                    });
                    if (theory)
                    {
                        double d = x.TheoryDifference(c, m);
                        row.Add(spec.Metrics[m].Theory is double th ? Num(p, th) : "–");
                        row.Add(double.IsNaN(d) ? "–" : (d >= 0 ? "+" : string.Empty) + p.N(d * 100, "0.##") + " %");
                    }

                    row.Add(criteria[m] is { } k ? runs.Count(r => r.Error.Length == 0 && k.Holds(r.Values[mi])) + "/" + runs.Count : "–");
                    metricRows.Add(row.ToArray());
                }
            }

            p.Table(heads.ToArray(), metricRows);

            // every run, its values and what it missed
            var runHeads = new List<string> { p.T("Koşu", "Run"), p.T("Tohum", "Seed") };
            runHeads.AddRange(x.Factors);
            runHeads.AddRange(x.Metrics);
            runHeads.Add(p.T("Sonuç", "Result"));
            p.Table(runHeads.ToArray(), x.Runs.Take(200).Select(r =>
            {
                var row = new List<string> { (r.Combination + 1).ToString(CultureInfo.InvariantCulture), r.Seed.ToString(CultureInfo.InvariantCulture) };
                row.AddRange(r.Levels);
                row.AddRange(r.Values.Select(v => Num(p, v)));
                row.Add(r.Error.Length > 0 ? p.T("hata: ", "error: ") + r.Error
                    : r.Accepted == true ? "✓" : r.Accepted == false ? "✗ " + r.Missed : string.Empty);
                return row.ToArray();
            }).ToList());
            if (x.Runs.Count > 200) p.Note(string.Format(CultureInfo.InvariantCulture, p.T("İlk 200 koşu; toplam {0}.", "The first 200 runs of {0}."), x.Runs.Count));
        }

        /// <summary>
        /// A measured value as it reads: four decimals, or below a thousandth its significant digits times a power of ten
        /// (a body's speed at rest 8.54·10⁻⁷, a sheet's bending moment 1.68·10⁻⁵), never a "0" for what is not nothing.
        /// </summary>
        private static string Num(Page p, double v)
        {
            if (v == 0 || !(v - v == 0) || Math.Abs(v) >= 1e-3) return p.N(v, "0.####");
            int exp = (int)Math.Floor(Math.Log10(Math.Abs(v)));
            double mantissa = v / Math.Pow(10, exp);
            if (Math.Abs(Math.Round(mantissa, 2)) >= 10)
            {
                mantissa /= 10;
                exp++;
            }

            const string Sup = "⁰¹²³⁴⁵⁶⁷⁸⁹";
            string power = string.Concat(Math.Abs(exp).ToString(CultureInfo.InvariantCulture).Select(c => Sup[c - '0']));
            return p.N(mantissa, "0.##") + "·10" + (exp < 0 ? "⁻" : string.Empty) + power;
        }

        /// <summary>[api-deney] The replay as a moving picture, inside the page (an animated GIF needs no player).</summary>
        private static void ReplaySection(Page p, byte[] gif, string caption)
        {
            p.H2(p.T("Oynatma", "Replay"));
            p.Sb.Append("<figure class=\"video\"><img alt=\"").Append(E(p.T("Kaydın oynatması", "The recording's replay") + (caption.Length > 0 ? ", " + caption : string.Empty)))
              .Append("\" src=\"data:image/gif;base64,").Append(Convert.ToBase64String(gif)).Append("\">");
            if (caption.Length > 0) p.Sb.Append("<figcaption>").Append(E(caption)).Append("</figcaption>");
            p.Sb.Append("</figure>");
        }

        /// <summary>
        /// [api-deney] A sheet or card falling free (Mechanics/PlateAero): the lift and drag its air gave, the cushion of air
        /// squeezed under it as it nears the floor, how far it leaned from lying flat and its angle of attack over the fall.
        /// </summary>
        private static void PlateSection(Page p, AnalysisResult r)
        {
            var store = r.Channels;
            const string Drag = "/plate-drag";
            var ids = store.Channels.Where(c => c.Name.StartsWith("aero/", StringComparison.Ordinal) && c.Name.EndsWith(Drag, StringComparison.Ordinal) && c.Count > 1)
                .Select(c => c.Name.Substring(5, c.Name.Length - 5 - Drag.Length)).Take(4).ToList();
            if (ids.Count == 0) return;
            p.H2(p.T("Düşen plakalar", "Falling plates"));
            var time = store.TimeArray();
            var table = new List<string[]>();
            foreach (var id in ids)
            {
                string name = p.Name(id);
                var lift = store.Find("aero/" + id + "/plate-lift")?.ToArray();
                var drag = store.Find("aero/" + id + "/plate-drag")?.ToArray();
                var alpha = store.Find("aero/" + id + "/plate-alpha")?.ToArray();
                var cushion = store.Find("aero/" + id + "/plate-cushion")?.ToArray();
                var forces = new List<(string, double[])>();
                if (lift != null) forces.Add((name + " · " + p.T("kaldırma", "lift"), lift));
                if (drag != null) forces.Add((name + " · " + p.T("sürükleme", "drag"), drag));
                if (cushion != null && cushion.Any(v => v > 0)) forces.Add((name + " · " + p.T("altındaki hava yastığı", "air cushion under it"), cushion));
                if (forces.Count > 0) p.Chart(time, forces, "N");
                // its tilt from lying flat, from the recorded orientation: its own up's height is 1 − 2(qx² + qy²)
                double[]? tilt = null;
                if (store.Find("body/" + id + "/qx") is { } qx && store.Find("body/" + id + "/qy") is { } qy)
                {
                    int n = Math.Min(qx.Count, qy.Count);
                    tilt = new double[n];
                    for (int i = 0; i < n; i++)
                        tilt[i] = Math.Acos(Math.Max(-1, Math.Min(1, 1 - 2 * (qx[i] * qx[i] + qy[i] * qy[i])))) * 180 / Math.PI;
                }

                var angles = new List<(string, double[])>();
                if (tilt != null) angles.Add((name + " · " + p.T("yataydan eğim", "tilt from flat"), tilt));
                if (alpha != null) angles.Add((name + " · " + p.T("hücum açısı", "angle of attack"), alpha));
                if (angles.Count > 0) p.Chart(time, angles, "°");
                static double Max(double[]? a) => a == null ? double.NaN : a.Where(v => v - v == 0).DefaultIfEmpty(double.NaN).Max();
                table.Add(new[] { name, p.N(Max(lift), "0.####"), p.N(Max(drag), "0.####"), p.N(Max(cushion), "0.####"), p.N(Max(tilt), "0.#"), p.N(Max(alpha?.Select(Math.Abs).ToArray()), "0.#") });
            }

            p.Table(new[] { p.T("Plaka", "Plate"), p.T("En büyük kaldırma (N)", "Top lift (N)"), p.T("En büyük sürükleme (N)", "Top drag (N)"),
                p.T("En büyük hava yastığı (N)", "Top air cushion (N)"), p.T("En büyük eğim (°)", "Largest tilt (°)"), p.T("En büyük hücum açısı (°)", "Largest angle of attack (°)") }, table);
        }

        /// <summary>
        /// [flex] Every flexible body's bending: its tip's deflection over the run, and its largest deflection, bending moment
        /// and von Mises stress with its lowest safety factor against yield (its pieces and the joints between them are its
        /// lattice, not rows of their own).
        /// </summary>
        private static void FlexSection(Page p, AnalysisResult r)
        {
            var store = r.Channels;
            const string Tip = "/tip";
            var ids = store.Channels.Where(c => c.Name.StartsWith("flex/", StringComparison.Ordinal) && c.Name.EndsWith(Tip, StringComparison.Ordinal) && c.Count > 1)
                .Select(c => c.Name.Substring(5, c.Name.Length - 5 - Tip.Length)).ToList();
            if (ids.Count == 0) return;
            p.H2(p.T("Esnek gövdeler", "Flexible bodies"));
            var tips = ids.Take(6).Select(id => (Name: p.Name(id) + " · " + p.T("uç sehimi", "tip deflection"), Y: store.Find("flex/" + id + Tip)!.ToArray())).ToList();
            p.Chart(store.TimeArray(), tips.Select(t => (t.Name, t.Y)).ToList(), "mm");
            static double Max(double[]? a) => a == null ? double.NaN : a.Where(v => v - v == 0).Select(Math.Abs).DefaultIfEmpty(double.NaN).Max();
            static double Min(double[]? a) => a == null ? double.NaN : a.Where(v => v - v == 0 && v > 0).DefaultIfEmpty(double.NaN).Min();
            p.Table(new[] { p.T("Gövde", "Body"), p.T("En büyük uç sehimi (mm)", "Largest tip deflection (mm)"), p.T("En büyük eğilme momenti (N·m)", "Largest bending moment (N·m)"),
                    p.T("En büyük von Mises (MPa)", "Largest von Mises (MPa)"), p.T("En düşük güvenlik katsayısı", "Lowest safety factor") },
                ids.Select(id => new[]
                {
                    p.Name(id), Num(p, Max(store.Find("flex/" + id + Tip)?.ToArray())), Num(p, Max(store.Find("flex/" + id + "/moment")?.ToArray())),
                    Num(p, Max(store.Find("flex/" + id + "/stress")?.ToArray())), p.N(Min(store.Find("flex/" + id + "/safety")?.ToArray()), "0.#"),
                }).ToList());
        }

        private static void JointsSection(Page p, AnalysisResult r)
        {
            var rows = RenderReports.Joints(r);
            if (rows.Count == 0) return;
            p.H2(p.T("Eklemler", "Joints"));
            // [eklem-birim] each joint in its own units: a slider's travel in mm and its drive in N, a hinge's turn in ° and N·m
            p.Table(new[] { p.T("Eklem", "Joint"), p.T("Aralık", "Range"), p.T("En yüksek hız", "Top speed"), p.T("Tepki kuvveti (N)", "Reaction force (N)"),
                    p.T("Tepki momenti (N·m)", "Reaction moment (N·m)"), p.T("Sürücü", "Drive"), p.T("Güç (W)", "Power (W)"), p.T("İş (J)", "Work (J)") },
                rows.Select(j => new[] { p.Name(j.Name),
                    j.Linear ? p.N(j.MinMm, "0.#") + " … " + p.N(j.MaxMm, "0.#") + " mm"
                    : j.MaxAngleDeg - j.MinAngleDeg > 360 ? p.N((j.MaxAngleDeg - j.MinAngleDeg) / 360, "0.#") + " " + p.T("tur", "turns") : p.N(j.MinAngleDeg, "0.#") + " … " + p.N(j.MaxAngleDeg, "0.#") + "°",
                    p.N(j.MaxSpeed, "0.##") + " " + j.SpeedUnit, p.N(j.PeakForce, "0.##"),
                    p.N(j.PeakTorque), p.N(j.PeakDrive) + " " + j.DriveUnit, p.N(j.PeakPower), p.N(j.WorkJ) }).ToList());
        }

        private static void ContactsSection(Page p, AnalysisResult r)
        {
            var rows = RenderReports.Contacts(r);
            var impacts = RenderReports.Impacts(r);
            if (rows.Count == 0 && impacts.Count == 0) return;
            p.H2(p.T("Temas ve darbe", "Contacts and impacts"));
            if (rows.Count > 0)
                p.Table(new[] { p.T("Gövde", "Body"), p.T("En büyük temas kuvveti (N)", "Largest contact force (N)"), p.T("Zamanı (s)", "At (s)"), p.T("İtme (N·s)", "Impulse (N·s)") },
                    rows.Select(c => new[] { p.Name(c.Name), p.N(c.PeakForce, "0.##"), p.N(c.PeakTime), p.N(c.ImpulseNs) }).ToList());
            if (impacts.Count > 0)
                p.Table(new[] { "t (s)", p.T("Kaynak", "Source"), p.T("Darbe", "Impact") }, impacts.Take(100).Select(e => new[] { p.N(e.Time), p.Name(e.Source), e.Message }).ToList());
            p.Note(p.T("Temaslar kayıt hızında okunur: iki örnek arasındaki kısa bir vuruş darbe olayı olarak görünür.",
                "Contacts are read at the recording's rate: a short knock between two samples shows as an impact event."));
        }

        private static void StressSection(Page p, AnalysisResult r)
        {
            var parts = r.Stress.Where(s => s.Frames.Count > 0).ToList();
            if (parts.Count == 0) return;
            p.H2(p.T("Gerilme", "Stress"));
            var times = parts.OrderByDescending(s => s.Frames.Count).First().Frames.Select(f => f.Time).ToArray();
            var series = parts.Where(s => s.Frames.Count == times.Length).Take(6)
                .Select(s => (s.Name, s.Frames.Select(f => f.MaxVonMises / 1e6).ToArray())).ToList();
            if (series.Count > 0 && times.Length > 1) p.Chart(times, series, "MPa");
            p.Table(new[] { p.T("Parça", "Part"), p.T("Malzeme", "Material"), p.T("En büyük von Mises (MPa)", "Largest von Mises (MPa)"), p.T("Akma (MPa)", "Yield (MPa)"), p.T("Akmanın oranı", "Of the yield") },
                parts.Select(s =>
                {
                    double max = s.Frames.Max(f => f.MaxVonMises);
                    return new[] { s.Name, s.Material, p.N(max / 1e6, "0.###"), p.N(s.Yield / 1e6, "0.#"), s.Yield > 0 ? p.N(100 * max / s.Yield, "0.#") + " %" : "–" };
                }).ToList());
        }

        private static void FatigueSection(Page p, AnalysisResult r)
        {
            var rows = RenderReports.Fatigue(r);
            if (rows.Count == 0) return;
            p.H2(p.T("Yorulma ömrü", "Fatigue life"));
            p.Table(new[] { p.T("Parça", "Part"), p.T("Malzeme", "Material"), p.T("Hasar (1 = kırılma)", "Damage (1 = failure)"), p.T("Kırılmaya kadar tekrar", "Repeats to failure"),
                    p.T("Sürekli çalışmada ömür (s)", "Life in continuous running (s)"), p.T("En büyük genlik (MPa)", "Largest amplitude (MPa)") },
                rows.Select(f => new[] { f.Part, f.Material, p.N(f.Damage, "0.##E+0"), p.N(f.Repetitions, "0.##E+0"), p.N(f.LifeSeconds, "0.##E+0"), p.N(f.PeakAmplitudePa / 1e6, "0.###") }).ToList());
            p.Note(p.T("S-N eğrisi, rainflow sayımı ve Miner kuralı; kayıttaki yükler sürekli tekrarlanırsa. Kare hızından hızlı çevrimler görünmez.",
                "S-N curve, rainflow counting and Miner's rule, with the recorded loads repeating. Cycles faster than the frame rate are not seen."));
        }

        private static void SpectrumSection(Page p, AnalysisResult r)
        {
            var rows = RenderReports.Spectrum(r);
            if (rows.Count == 0) return;
            p.H2(p.T("Titreşim spektrumu", "Vibration spectrum"));
            p.Table(new[] { p.T("Gövde", "Body"), p.T("Kanal", "Channel"), p.T("Frekans (Hz)", "Frequency (Hz)"), p.T("Genlik (m/s²)", "Amplitude (m/s²)"), p.T("Yakın doğal frekans", "Nearby natural frequency") },
                rows.OrderByDescending(s => s.Amplitude).Take(12).Select(s => new[] { p.Name(s.Body), s.Channel, p.N(s.FrequencyHz, "0.##"), p.N(s.Amplitude), double.IsNaN(s.NearModeHz) ? "–" : s.NearModePart + " · " + p.N(s.NearModeHz, "0.#") + " Hz" }).ToList());
        }

        private static void PowerSection(Page p, AnalysisResult r)
        {
            var rows = RenderReports.Power(r);
            if (rows.Count == 0) return;
            p.H2(p.T("Güç ve pil", "Power and battery"));
            var store = r.Channels;
            var series = new List<(string, double[])>();
            foreach (var row in rows.OrderByDescending(x => x.PeakW).Take(4))
            {
                var v = store.Find("dev/" + row.Device + ":V");
                var i = store.Find("dev/" + row.Device + ":I");
                if (v == null || i == null) continue;
                int n = Math.Min(v.Count, i.Count);
                series.Add((p.Name(row.Name), Enumerable.Range(0, n).Select(k => Math.Abs(v[k] * i[k])).ToArray()));
            }

            if (series.Count > 0) p.Chart(store.TimeArray(), series, "W");
            p.Table(new[] { p.T("Parça", "Part"), p.T("Ortalama (W)", "Mean (W)"), p.T("Tepe (W)", "Peak (W)"), p.T("Enerji (J)", "Energy (J)"), p.T("Şarj (başta → sonda)", "Charge (start → end)"), p.T("Bu tüketimle dayanır", "Lasts at this draw") },
                rows.Select(w => new[]
                {
                    p.Name(w.Name), p.N(w.MeanW), p.N(w.PeakW), p.N(w.EnergyJ),
                    w.Battery && !double.IsNaN(w.SocStart) ? p.N(100 * w.SocStart, "0.#") + " → " + p.N(100 * w.SocEnd, "0.#") + " %" : "–",
                    w.Battery ? (double.IsPositiveInfinity(w.RuntimeS) ? "∞" : p.N(w.RuntimeS / 60, "0.#") + " " + p.T("dk", "min")) : "–",
                }).ToList());
        }

        private static void EventsSection(Page p, AnalysisResult r)
        {
            if (r.Events.Count == 0) return;
            p.H2(p.T("Olaylar", "Events"));
            p.Table(new[] { "t (s)", p.T("Kaynak", "Source"), p.T("Kod", "Code"), p.T("İleti", "Message") },
                r.Events.Take(300).Select(e => new[] { p.N(e.Time), p.Name(e.Source), e.Code, e.Message }).ToList());
            if (r.Events.Count > 300) p.Note(string.Format(CultureInfo.InvariantCulture, p.T("İlk 300 olay; toplam {0}.", "The first 300 events of {0}."), r.Events.Count));
        }

        // ================================================================ the page

        private sealed class Page
        {
            private readonly bool _english;
            private readonly Func<string, string>? _nameOf;
            private readonly CultureInfo _culture;

            public Page(bool english, Func<string, string>? nameOf)
            {
                _english = english;
                _nameOf = nameOf;
                _culture = english ? CultureInfo.InvariantCulture : Formats.TextCulture.Turkish;
            }

            public StringBuilder Sb { get; } = new StringBuilder();

            public string T(string tr, string en) => _english ? en : tr;

            public string Name(string key) => _nameOf?.Invoke(key) ?? key;

            public string N(double v, string format = "0.###")
            {
                if (double.IsPositiveInfinity(v)) return "∞";
                if (!(v - v == 0)) return "–";
                string s = v.ToString(format, _culture);
                return s.TrimStart('-').Trim('0', '.', ',').Length == 0 && !format.Contains("E") ? 0.0.ToString(format, _culture) : s;   // no "-0"
            }

            public void H2(string text) => Sb.Append("<h2>").Append(E(text)).Append("</h2>");

            public void Note(string text) => Sb.Append("<p class=\"note\">").Append(E(text)).Append("</p>");

            /// <summary>[api-deney] A verdict in a flat badge: green when it passed, red when not, and why.</summary>
            public void Verdict(bool ok, string word, string why) =>
                Sb.Append("<p class=\"verdict\"><b class=\"").Append(ok ? "pass" : "fail").Append("\">").Append(E(word)).Append("</b> ").Append(E(why)).Append("</p>");

            public void Table(string[]? heads, IList<string[]> rows, string css = "")
            {
                Sb.Append("<div class=\"scroll\"><table").Append(css.Length > 0 ? " class=\"" + css + "\"" : string.Empty).Append('>');
                if (heads != null)
                {
                    Sb.Append("<thead><tr>");
                    foreach (var h in heads) Sb.Append("<th>").Append(E(h)).Append("</th>");
                    Sb.Append("</tr></thead>");
                }

                Sb.Append("<tbody>");
                foreach (var row in rows)
                {
                    Sb.Append("<tr>");
                    for (int k = 0; k < row.Length; k++) Sb.Append(k == 0 ? "<th scope=\"row\">" : "<td>").Append(E(row[k])).Append(k == 0 ? "</th>" : "</td>");
                    Sb.Append("</tr>");
                }

                Sb.Append("</tbody></table></div>");
            }

            /// <summary>A line chart as SVG: up to six series over <paramref name="x"/>, thinned to about 600 points, a legend under it.</summary>
            public void Chart(double[] x, IList<(string Name, double[] Y)> series, string unit)
            {
                const double W = 760, H = 240, L = 64, R = 12, Top = 12, B = 30;
                int n = x.Length;
                if (n < 2 || series.Count == 0) return;
                double x0 = x[0], x1 = x[n - 1];
                if (!(x1 > x0)) return;
                double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                foreach (var (_, y) in series)
                    for (int k = 0; k < Math.Min(n, y.Length); k++)
                        if (y[k] - y[k] == 0)
                        {
                            lo = Math.Min(lo, y[k]);
                            hi = Math.Max(hi, y[k]);
                        }

                if (!(hi >= lo)) return;
                if (hi - lo < 1e-12 * Math.Max(1, Math.Abs(hi)))
                {
                    lo -= Math.Max(1e-9, Math.Abs(lo) * 0.1);
                    hi += Math.Max(1e-9, Math.Abs(hi) * 0.1);
                }

                double step = NiceStep((hi - lo) / 4);
                lo = Math.Floor(lo / step) * step;
                hi = Math.Ceiling(hi / step) * step;
                double xs = NiceStep((x1 - x0) / 6);
                string X(double v) => (L + (v - x0) / (x1 - x0) * (W - L - R)).ToString("0.#", CultureInfo.InvariantCulture);
                string Y(double v) => (Top + (hi - v) / (hi - lo) * (H - Top - B)).ToString("0.#", CultureInfo.InvariantCulture);
                var sb = Sb;
                sb.Append("<figure><svg viewBox=\"0 0 760 240\" role=\"img\" aria-label=\"").Append(E(string.Join(", ", series.Select(s => s.Name)) + " (" + unit + ")")).Append("\">");
                for (double v = lo; v <= hi + step * 1e-6; v += step)
                {
                    sb.Append("<line class=\"grid\" x1=\"").Append(L).Append("\" x2=\"").Append(W - R).Append("\" y1=\"").Append(Y(v)).Append("\" y2=\"").Append(Y(v)).Append("\"/>");
                    sb.Append("<text class=\"tick\" x=\"").Append(L - 6).Append("\" y=\"").Append(Y(v)).Append("\" text-anchor=\"end\" dominant-baseline=\"middle\">").Append(E(N(Math.Abs(v) < step * 1e-6 ? 0 : v, "0.###"))).Append("</text>");
                }

                for (double v = Math.Ceiling(x0 / xs) * xs; v <= x1 + xs * 1e-6; v += xs)
                    sb.Append("<text class=\"tick\" x=\"").Append(X(v)).Append("\" y=\"").Append(H - B + 16).Append("\" text-anchor=\"middle\">").Append(E(N(v, "0.###"))).Append("</text>");
                sb.Append("<line class=\"axis\" x1=\"").Append(L).Append("\" x2=\"").Append(L).Append("\" y1=\"").Append(Top).Append("\" y2=\"").Append(H - B).Append("\"/>");
                sb.Append("<line class=\"axis\" x1=\"").Append(L).Append("\" x2=\"").Append(W - R).Append("\" y1=\"").Append(H - B).Append("\" y2=\"").Append(H - B).Append("\"/>");
                sb.Append("<text class=\"tick\" x=\"").Append(W - R).Append("\" y=\"").Append(H - 2).Append("\" text-anchor=\"end\">t (s)</text>");
                sb.Append("<text class=\"tick\" x=\"4\" y=\"").Append(Top).Append("\" dominant-baseline=\"middle\">").Append(E(unit)).Append("</text>");
                int stride = Math.Max(1, n / 600);
                for (int s = 0; s < series.Count && s < Palette.Length; s++)
                {
                    var y = series[s].Y;
                    var pts = new StringBuilder();
                    for (int k = 0; k < Math.Min(n, y.Length); k += stride)
                        if (y[k] - y[k] == 0) pts.Append(X(x[k])).Append(',').Append(Y(y[k])).Append(' ');
                    sb.Append("<polyline fill=\"none\" stroke=\"").Append(Palette[s]).Append("\" stroke-width=\"1.6\" points=\"").Append(pts.ToString().TrimEnd()).Append("\"/>");
                }

                sb.Append("</svg><figcaption>");
                for (int s = 0; s < series.Count && s < Palette.Length; s++)
                    sb.Append("<span><i style=\"background:").Append(Palette[s]).Append("\"></i>").Append(E(series[s].Name)).Append("</span>");
                sb.Append("</figcaption></figure>");
            }
        }

        /// <summary>1, 2 or 5 times a power of ten, at least <paramref name="raw"/>.</summary>
        internal static double NiceStep(double raw)
        {
            if (!(raw > 0)) return 1;
            double mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double f = raw / mag;
            return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * mag;
        }

        /// <summary>Text as HTML: only the five markup characters escaped (the page is UTF-8, so "ç" stays "ç").</summary>
        private static string E(string s) =>
            s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

        private const string Css =
            ":root{--bg:#ffffff;--fg:#1c1f24;--muted:#5b6470;--line:#d9dde3;--head:#f2f4f7;--grid:#e8ebef}" +
            "@media (prefers-color-scheme:dark){:root{--bg:#16181c;--fg:#e6e8eb;--muted:#a0a7b1;--line:#353a42;--head:#1f2228;--grid:#2a2e35}}" +
            "body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.45 system-ui,-apple-system,'Segoe UI',sans-serif}" +
            "main{max-width:980px;margin:0 auto;padding:24px 16px 40px}h1{font-size:24px;margin:0 0 12px}" +
            "h2{font-size:18px;margin:28px 0 10px;padding-top:12px;border-top:1px solid var(--line)}" +
            ".scroll{overflow-x:auto;margin:8px 0}table{border-collapse:collapse;min-width:100%;font-variant-numeric:tabular-nums}" +
            "th,td{text-align:left;padding:5px 10px;border-bottom:1px solid var(--line);white-space:nowrap}thead th{background:var(--head);font-weight:600}" +
            "tbody th{font-weight:500}table.summary{min-width:0}table.summary th{color:var(--muted);font-weight:400;padding-right:24px}" +
            "figure{margin:8px 0 4px}svg{width:100%;height:auto;display:block}svg .grid{stroke:var(--grid);stroke-width:1}" +
            "svg .axis{stroke:var(--muted);stroke-width:1}svg .tick{fill:var(--muted);font-size:11px}" +
            "figcaption{display:flex;flex-wrap:wrap;gap:6px 16px;color:var(--muted);font-size:13px}" +
            "figcaption i{display:inline-block;width:14px;height:3px;margin-right:6px;vertical-align:middle}" +
            ".note{color:var(--muted);font-size:13px;margin:4px 0}footer{margin-top:32px;color:var(--muted);font-size:12px}" +
            ".verdict{margin:6px 0 10px}.verdict b{display:inline-block;padding:3px 10px;border-radius:4px;margin-right:8px}" +
            ".pass{background:#dcfce7;color:#14532d}.fail{background:#fee2e2;color:#7f1d1d}.warn{background:#fef3c7;color:#78350f}.info{background:var(--head)}" +
            "@media (prefers-color-scheme:dark){.pass{background:#14532d;color:#dcfce7}.fail{background:#7f1d1d;color:#fee2e2}.warn{background:#78350f;color:#fef3c7}}" +
            ".headline{padding:8px 12px;border-radius:4px;margin:8px 0 6px;font-weight:500}" +
            ".findings{list-style:none;padding:0;margin:0 0 12px}.findings li{padding:4px 0;border-bottom:1px solid var(--line)}" +
            ".findings b{display:inline-block;min-width:64px;padding:1px 8px;border-radius:4px;margin-right:8px;font-weight:500;font-size:12px;text-align:center}" +
            ".findings .t{color:var(--muted);margin-right:8px;font-variant-numeric:tabular-nums}.findings .cause{display:block;color:var(--muted);font-size:13px;margin-left:80px}" +
            "figure.video img{max-width:100%;height:auto;display:block;border:1px solid var(--line)}" +
            "@media print{body{background:#fff;color:#000}h2{break-after:avoid}figure,table{break-inside:avoid}}";
    }
}
