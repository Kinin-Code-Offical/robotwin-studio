using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RobotTwin.CoreSim.Analysis.Reports
{
    /// <summary>[ai-ozet] How much a finding of a run's summary matters.</summary>
    public static class SummarySeverity
    {
        public const string Failure = "failure", Warning = "warning", Note = "note";
    }

    /// <summary>[ai-ozet] One thing a run's summary says: a failure, a warning or a note worth knowing.</summary>
    public sealed class SummaryFinding
    {
        public string Severity { get; set; } = SummarySeverity.Note;

        /// <summary>When it happened (s; its first time when it happened more than once), NaN for the run as a whole.</summary>
        public double Time { get; set; } = double.NaN;

        public string Source { get; set; } = string.Empty;

        /// <summary>The event's permanent code (<see cref="EventCodes"/>), or the summary's own (stress_yield, resonance …).</summary>
        public string Code { get; set; } = string.Empty;

        public string Text { get; set; } = string.Empty;
        public int Count { get; set; } = 1;

        /// <summary>What came just before it, from the same source or an impact: the likeliest cause, empty when nothing did.</summary>
        public string Cause { get; set; } = string.Empty;

        public double Value { get; set; } = double.NaN;
        public string Unit { get; set; } = string.Empty;
    }

    /// <summary>
    /// [ai-ozet] A run told in a few lines by rules: what failed and when, what came just before it, which limit was passed,
    /// the warnings, then the numbers worth knowing (the fastest body, the hardest-loaded joint, the lowest safety factor,
    /// the hottest part, the batteries). Read from the recording alone, nothing solved again: the first thing an agent or
    /// a person reads about a run.
    /// </summary>
    public sealed class RunSummary
    {
        public string Headline { get; set; } = string.Empty;
        public double SimulatedSeconds { get; set; }
        public List<SummaryFinding> Findings { get; } = new List<SummaryFinding>();
        public int Failures => Findings.Count(f => f.Severity == SummarySeverity.Failure);
        public int Warnings => Findings.Count(f => f.Severity == SummarySeverity.Warning);

        /// <summary>A safety factor below this is a warning: a part that holds with less margin than a designer leaves.</summary>
        public const double LowSafetyFactor = 1.5;

        /// <summary>A battery left below this charge (0 … 1) is a warning.</summary>
        public const double LowCharge = 0.2;

        /// <summary>The headline and a line for each finding.</summary>
        public string Text(bool turkish = false)
        {
            var sb = new StringBuilder(Headline);
            var c = Culture(turkish);
            foreach (var f in Findings)
            {
                sb.Append('\n').Append("- [").Append(SeverityName(f.Severity, turkish)).Append("] ");
                if (double.IsFinite(f.Time)) sb.Append(Seconds(f.Time, c)).Append(' ');
                if (f.Source.Length > 0) sb.Append(f.Source).Append(": ");
                sb.Append(f.Text);
                if (f.Count > 1) sb.Append(" (×").Append(f.Count.ToString(CultureInfo.InvariantCulture)).Append(')');
                if (f.Cause.Length > 0) sb.Append(" — ").Append(f.Cause);
            }

            return sb.ToString();
        }

        private static string SeverityName(string s, bool tr) => s switch
        {
            SummarySeverity.Failure => tr ? "arıza" : "failure",
            SummarySeverity.Warning => tr ? "uyarı" : "warning",
            _ => tr ? "not" : "note",
        };

        public static RunSummary Of(AnalysisResult r, bool turkish = false, int maxNotes = 8)
        {
            var w = new Writer(turkish);
            var s = new RunSummary { SimulatedSeconds = r.SimulatedSeconds };
            var events = r.Events.OrderBy(e => e.Time).ToList();

            // ---- what went wrong: the run stopped, parts failed (one finding a part and a code), warnings (one a code)
            if (r.HaltReason.Length > 0)
                s.Findings.Add(new SummaryFinding { Severity = SummarySeverity.Failure, Time = r.SimulatedSeconds, Code = "halted", Text = w.T("The run stopped: ", "Koşu durdu: ") + r.HaltReason });
            foreach (var g in events.Where(e => e.Kind == "failure").GroupBy(e => (Key: Key(e), e.Source)))
            {
                var first = g.First();
                s.Findings.Add(new SummaryFinding
                {
                    Severity = SummarySeverity.Failure, Time = first.Time, Source = first.Source, Code = first.Code, Text = w.Message(first),
                    Count = g.Count(), Cause = w.Cause(events, first), Value = first.Value,
                });
            }

            foreach (var g in events.Where(e => e.Kind == "warning").GroupBy(Key).Take(12))
            {
                var first = g.First();
                var sources = g.Select(e => e.Source).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
                s.Findings.Add(new SummaryFinding
                {
                    Severity = SummarySeverity.Warning, Time = first.Time, Code = first.Code, Text = w.Message(first), Count = g.Count(), Value = first.Value,
                    Source = string.Join(", ", sources.Take(3)) + (sources.Count > 3 ? " …" : string.Empty),
                    Cause = w.Cause(events, first),
                });
            }

            // ---- limits: a solved part's stress against its yield, its fatigue, a vibration near a part's own frequency
            var notes = new List<SummaryFinding>();
            var held = new List<SummaryFinding>();
            foreach (var st in r.Stress.Where(x => x.Frames.Count > 0 && x.Yield > 0))
            {
                var crit = st.Critical!;
                double ratio = crit.MaxVonMises / st.Yield;
                double sf = crit.MinSafetyFactor > 0 && double.IsFinite(crit.MinSafetyFactor) ? crit.MinSafetyFactor : 1 / ratio;
                string peak = w.Num(crit.MaxVonMises / 1e6, "MPa"), limit = w.Num(st.Yield / 1e6, "MPa");
                var f = new SummaryFinding { Time = crit.Time, Source = st.Name, Value = sf, Unit = string.Empty };
                // [katman-dayanimi] what its layers or its grain bear is reached before its yield
                if (crit.SplitsFirst && crit.Split >= 1)
                {
                    f.Severity = SummarySeverity.Failure;
                    f.Code = "stress_split";
                    string times = w.Num(crit.Split);
                    f.Text = st.Brittle
                        ? w.T("breaks: at its hardest moment " + times + " times what it bears (" + st.Material + ")",
                              "kırılır: en yüklü anında taşıdığının " + times + " katı (" + st.Material + ")")
                        : st.Layered
                        ? w.T("comes apart between its layers: at its hardest moment " + times + " times what they bear (" + st.Material + ")",
                              "katmanlarının arasından ayrılır: en yüklü anında onların taşıdığının " + times + " katı (" + st.Material + ")")
                        : w.T("splits along its grain: at its hardest moment " + times + " times what it bears across it (" + st.Material + ")",
                              "lifi boyunca yarılır: en yüklü anında lifin yanına taşıdığının " + times + " katı (" + st.Material + ")");
                    f.Cause = w.Cause(events, new EventLine { Time = crit.Time, Source = st.ObjectId });
                    s.Findings.Add(f);
                }
                else if (ratio >= 1 && !st.Brittle)
                {
                    f.Severity = SummarySeverity.Failure;
                    f.Code = "stress_yield";
                    f.Text = w.T("passes its yield: " + peak + " against " + limit + " (" + st.Material + ")",
                                 "akma sınırını geçiyor: " + peak + ", sınır " + limit + " (" + st.Material + ")");
                    f.Cause = w.Cause(events, new EventLine { Time = crit.Time, Source = st.ObjectId });
                    s.Findings.Add(f);
                }
                else if (sf < LowSafetyFactor)
                {
                    f.Severity = SummarySeverity.Warning;
                    f.Code = "stress_margin";
                    f.Text = !crit.SplitsFirst || st.Brittle
                        ? w.T("holds with a safety factor of only " + w.Num(sf) + " (" + peak + " against " + limit + ")",
                              "yalnız " + w.Num(sf) + " emniyet katsayısıyla dayanıyor (" + peak + ", sınır " + limit + ")")
                        : st.Layered
                            ? w.T("holds with a safety factor of only " + w.Num(sf) + " between its layers", "katmanlarının arasında yalnız " + w.Num(sf) + " emniyet katsayısıyla dayanıyor")
                            : w.T("holds with a safety factor of only " + w.Num(sf) + " across its grain", "lifinin yanına yalnız " + w.Num(sf) + " emniyet katsayısıyla dayanıyor");
                    s.Findings.Add(f);
                }
                else
                {
                    f.Code = "stress_ok";
                    f.Text = w.T("holds: safety factor " + w.Num(sf) + " at its peak (" + peak + ")", "dayanıyor: en yüklü anında emniyet katsayısı " + w.Num(sf) + " (" + peak + ")");
                    held.Add(f);
                }
            }

            if (held.Count > 0) notes.Add(held.OrderBy(x => x.Value).First());   // of the parts that hold, the one with the least margin

            foreach (var row in Safely(() => RenderReports.Fatigue(r)))
            {
                if (row.Damage >= 1)
                {
                    s.Findings.Add(new SummaryFinding
                    {
                        Severity = SummarySeverity.Failure, Source = row.Part, Code = "fatigue", Value = row.Damage,
                        Text = w.T("breaks by fatigue within this run (Miner's sum " + w.Num(row.Damage) + ")", "bu koşu içinde yorularak kırılıyor (Miner toplamı " + w.Num(row.Damage) + ")"),
                    });
                }
                else if (row.Repetitions < 1e4)
                {
                    s.Findings.Add(new SummaryFinding
                    {
                        Severity = SummarySeverity.Warning, Source = row.Part, Code = "fatigue", Value = row.Repetitions,
                        Text = w.T("lasts about " + w.Num(row.Repetitions) + " repeats of this run before it cracks by fatigue",
                                   "yorularak çatlamadan önce bu koşunun yaklaşık " + w.Num(row.Repetitions) + " tekrarına dayanıyor"),
                    });
                }
            }

            foreach (var p in Safely(() => RenderReports.Spectrum(r)).Where(x => double.IsFinite(x.NearModeHz)).Take(3))
            {
                s.Findings.Add(new SummaryFinding
                {
                    Severity = SummarySeverity.Warning, Source = p.Body, Code = "resonance", Value = p.FrequencyHz, Unit = "Hz",
                    Text = w.T("vibrates at " + w.Num(p.FrequencyHz, "Hz") + ", near " + p.NearModePart + "'s natural frequency " + w.Num(p.NearModeHz, "Hz") + " (resonance)",
                               w.Num(p.FrequencyHz, "Hz") + " ile titreşiyor; " + p.NearModePart + " parçasının doğal frekansına (" + w.Num(p.NearModeHz, "Hz") + ") yakın (rezonans)"),
                });
            }

            foreach (var b in Safely(() => RenderReports.Power(r)).Where(x => x.Battery && double.IsFinite(x.SocEnd)))
            {
                string from = w.Num(b.SocStart * 100, "%"), to = w.Num(b.SocEnd * 100, "%");
                var f = new SummaryFinding { Source = b.Name, Code = "battery", Value = b.SocEnd * 100, Unit = "%" };
                if (b.SocEnd < LowCharge)
                {
                    f.Severity = SummarySeverity.Warning;
                    f.Text = w.T("ran down from " + from + " to " + to, from + " doluluktan " + to + " doluluğa indi");
                    s.Findings.Add(f);
                }
                else
                {
                    f.Text = w.T(from + " → " + to + (double.IsFinite(b.RuntimeS) ? ", empty in about " + w.Duration(b.RuntimeS) + " at this drain" : string.Empty),
                                 from + " → " + to + (double.IsFinite(b.RuntimeS) ? ", bu tüketimle yaklaşık " + w.Duration(b.RuntimeS) + " sonra biter" : string.Empty));
                    notes.Add(f);
                }
            }

            // ---- the numbers worth knowing
            var motion = Safely(() => RenderReports.Motion(r));
            if (motion.Count > 0)
            {
                var far = motion[0];
                var fast = motion.OrderByDescending(x => x.MaxSpeed).First();
                notes.Insert(0, new SummaryFinding
                {
                    Source = far.Name, Code = "motion", Value = far.PathM, Unit = "m",
                    Text = w.T("travelled furthest: " + w.Num(far.PathM, "m") + ", at up to " + w.Num(far.MaxSpeed, "m/s"),
                               "en uzun yolu aldı: " + w.Num(far.PathM, "m") + ", en çok " + w.Num(far.MaxSpeed, "m/s") + " hızla"),
                });
                if (fast != far && fast.MaxSpeed > far.MaxSpeed * 1.05)
                    notes.Insert(1, new SummaryFinding
                    {
                        Source = fast.Name, Code = "motion", Value = fast.MaxSpeed, Unit = "m/s",
                        Text = w.T("moved fastest: " + w.Num(fast.MaxSpeed, "m/s"), "en hızlısı: " + w.Num(fast.MaxSpeed, "m/s")),
                    });
            }

            var joint = Safely(() => RenderReports.Joints(r)).Where(j => j.PeakTorque > 0 || j.PeakForce > 0).OrderByDescending(j => j.PeakTorque).ThenByDescending(j => j.PeakForce).FirstOrDefault();
            if (joint != null)
                notes.Add(new SummaryFinding
                {
                    Source = joint.Name, Code = "joint", Value = joint.PeakTorque, Unit = "N·m",
                    Text = w.T("the hardest-loaded joint: up to " + w.Num(joint.PeakTorque, "N·m") + " and " + w.Num(joint.PeakForce, "N"),
                               "en çok yüklenen eklem: en çok " + w.Num(joint.PeakTorque, "N·m") + " ve " + w.Num(joint.PeakForce, "N")),
                });

            var impacts = events.Where(e => e.Code == EventCodes.Impact || e.Kind == "impact").ToList();
            var hardest = impacts.Where(e => double.IsFinite(e.Value)).OrderByDescending(e => e.Value).FirstOrDefault();
            if (hardest != null)
                notes.Add(new SummaryFinding
                {
                    Time = hardest.Time, Source = hardest.Source, Code = EventCodes.Impact, Value = hardest.Value, Unit = "N", Count = impacts.Count,
                    Text = w.T("the hardest impact: " + w.Num(hardest.Value, "N"), "en sert çarpma: " + w.Num(hardest.Value, "N")),
                });
            else if (Safely(() => RenderReports.Contacts(r)).OrderByDescending(c => c.PeakForce).FirstOrDefault() is { } contact && contact.PeakForce > 0)
                notes.Add(new SummaryFinding
                {
                    Time = contact.PeakTime, Source = contact.Name, Code = "contact", Value = contact.PeakForce, Unit = "N",
                    Text = w.T("the largest contact force: " + w.Num(contact.PeakForce, "N"), "en büyük temas kuvveti: " + w.Num(contact.PeakForce, "N")),
                });

            var hot = r.Thermal.Where(t => t.History.Count > 0).OrderByDescending(t => t.PeakTemperature).FirstOrDefault();
            if (hot != null)
            {
                var at = hot.History.OrderByDescending(h => h.Max).First();
                notes.Add(new SummaryFinding
                {
                    Time = at.Time, Source = hot.Name, Code = "thermal", Value = at.Max, Unit = "°C",
                    Text = w.T("the hottest part: " + w.Num(at.Max, "°C"), "en sıcak parça: " + w.Num(at.Max, "°C")),
                });
            }

            if (r.Cancelled)
                notes.Insert(0, new SummaryFinding { Time = r.SimulatedSeconds, Code = "cancelled", Text = w.T("stopped before its end", "sonuna gelmeden durduruldu") });
            s.Findings.AddRange(notes.Take(Math.Max(0, maxNotes)));

            // failures first, then warnings, each in the order they happened; the notes as they were put
            var order = s.Findings.Select((f, i) => (f, i)).OrderBy(x => x.f.Severity == SummarySeverity.Failure ? 0 : x.f.Severity == SummarySeverity.Warning ? 1 : 2)
                .ThenBy(x => x.f.Severity == SummarySeverity.Note ? 0 : double.IsFinite(x.f.Time) ? x.f.Time : double.MaxValue).ThenBy(x => x.i).Select(x => x.f).ToList();
            s.Findings.Clear();
            s.Findings.AddRange(order);
            s.Headline = w.Headline(s);
            return s;
        }

        private static string Key(EventLine e) => e.Code.Length > 0 ? e.Code : e.Message;

        /// <summary>A report that cannot be worked out from this recording (an old one, a channel missing) leaves its part out.</summary>
        private static List<T> Safely<T>(Func<List<T>> make)
        {
            try
            {
                return make();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is KeyNotFoundException)
            {
                return new List<T>();
            }
        }

        private static CultureInfo Culture(bool turkish) => turkish ? Formats.TextCulture.Turkish : CultureInfo.InvariantCulture;

        private static string Seconds(double t, CultureInfo c) => t.ToString("0.###", c) + " s";

        /// <summary>Writes in one language: the numbers with its decimal mark, the events in its words.</summary>
        private sealed class Writer
        {
            private readonly bool _tr;
            private readonly CultureInfo _c;

            public Writer(bool turkish)
            {
                _tr = turkish;
                _c = Culture(turkish);
            }

            public string T(string en, string tr) => _tr ? tr : en;

            public string Num(double v, string unit = "")
            {
                if (!double.IsFinite(v)) return "–";
                double a = Math.Abs(v);
                string text = a >= 100 ? v.ToString("#,0", _c) : a >= 10 ? v.ToString("0.#", _c) : a >= 1 ? v.ToString("0.##", _c) : a == 0 ? "0" : v.ToString("0.###", _c);
                if (a > 0 && a < 0.001) text = v.ToString("G3", _c);
                return unit.Length == 0 ? text : unit == "%" ? (_tr ? "%" + text : text + "%") : text + " " + unit;
            }

            public string Duration(double s) =>
                s >= 7200 ? Num(s / 3600, _tr ? "sa" : "h") : s >= 120 ? Num(s / 60, _tr ? "dk" : "min") : Num(s, "s");

            /// <summary>The event in this language: its own English message, its code's meaning, or its message as recorded.</summary>
            public string Message(EventLine e)
            {
                if (_tr) return e.Message.Length > 0 ? e.Message : e.English;
                if (e.English.Length > 0) return e.English;
                return e.Code.Length > 0 && EventCodes.Descriptions.TryGetValue(e.Code, out var d) ? d : e.Message;
            }

            /// <summary>
            /// The latest failure, warning or impact in the second before it, of the same source first, an impact on anything
            /// next: what most likely led to it.
            /// </summary>
            public string Cause(List<EventLine> events, EventLine e)
            {
                bool Before(EventLine x) => !ReferenceEquals(x, e) && x.Time <= e.Time && e.Time - x.Time <= 1.0 && Key(x) != Key(e)
                                            && (x.Kind == "failure" || x.Kind == "warning" || x.Kind == "impact" || x.Code == EventCodes.Impact);
                var prior = events.Where(x => Before(x) && x.Source.Length > 0 && x.Source == e.Source).LastOrDefault()
                            ?? events.Where(x => Before(x) && (x.Kind == "impact" || x.Code == EventCodes.Impact)).LastOrDefault();
                if (prior == null) return string.Empty;
                string what = (prior.Source.Length > 0 && prior.Source != e.Source ? prior.Source + ": " : string.Empty) + Message(prior);
                return T("just before (" + Seconds(prior.Time, _c) + "): ", "hemen öncesinde (" + Seconds(prior.Time, _c) + "): ") + what;
            }

            public string Headline(RunSummary s)
            {
                string span = Seconds(s.SimulatedSeconds, _c);
                var first = s.Findings.FirstOrDefault();
                string Lead(SummaryFinding f) => (f.Source.Length > 0 ? f.Source + ": " : string.Empty) + f.Text;
                if (s.Failures > 0)
                    return T(s.Failures + (s.Failures == 1 ? " failure" : " failures") + " in " + span + "; the first" + (double.IsFinite(first!.Time) ? " at " + Seconds(first.Time, _c) : string.Empty) + ": " + Lead(first),
                             span + " içinde " + s.Failures + " arıza; ilki" + (double.IsFinite(first!.Time) ? " " + Seconds(first.Time, _c) + "'de" : string.Empty) + ": " + Lead(first));
                if (s.Warnings > 0)
                    return T("No failures in " + span + "; " + s.Warnings + (s.Warnings == 1 ? " warning" : " warnings") + ", the first" + (double.IsFinite(first!.Time) ? " at " + Seconds(first.Time, _c) : string.Empty) + ": " + Lead(first),
                             span + " içinde arıza yok; " + s.Warnings + " uyarı, ilki" + (double.IsFinite(first!.Time) ? " " + Seconds(first.Time, _c) + "'de" : string.Empty) + ": " + Lead(first));
                return T(span + " ran without failures or warnings.", span + " arızasız ve uyarısız geçti.");
            }
        }
    }
}
