using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Analysis.Reports;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Automation
{
    /// <summary>
    /// [d12-7] The render's analysis through the API: the loaded world run from its start as the app's render runs it (a copy:
    /// the session's own world stays where it is), its every channel (positions, speeds, forces, currents, voltages,
    /// temperatures, the machines, the radio …) read as time series, and the solved parts' stress frame by frame. A client
    /// plots what it reads; the MCP server draws the chart as a picture.
    /// </summary>
    public sealed partial class ApiSession
    {
        private AnalysisResult? _analysis;

        /// <summary>The last analysis.run's result (for tests and an embedding host).</summary>
        public AnalysisResult? LastAnalysis => _analysis;

        private void AddAnalysisMethods()
        {
            Add("analysis.run", "{seconds=2, accuracy: auto|fast|standard|fine|reference = standard (auto: as fine as the world needs, the step, the meshes of the parts that work hard, the flexible bodies' pieces and the steaming air's cells; the answer's step says which, and what it leaves), refine=1 (0.5 to 4: so many times finer flexible bodies and steaming air; auto sets its own), rate=200, stress?: bool | [id], thermal?: bool | [id], firmware?, fem?{method: auto|tet|beam, element_mm, cells, instants, mesh_check, modal}, heat?{cell_mm, convection_h, extend_s, frames}, cfd?: bool | {object, speed_m_s, axis, three_d, tunnel, direction_deg, elevation_deg, resolution, passes, smagorinsky, follow}, record?{bodies, joints, circuit, nodes, liquid_hz=60, heat_hz=60, cable_hz=60, memory_mb=1024, dense_window_s=0.05 (after an impact or a failure, recorded at every sub-step; 0 = none), dense_factor=10}, uncertainty_runs?, time_step_check?, order_check?, cores? (the stress instants' cores, 0 = all; the result is the same on any), device?: auto|cpu|gpu (where the airflow runs), checkpoint?{path, every_s} (the record written there as it goes, for analysis.resume), inputs?: \"session\" | path (replayed at their instants: the session's own gamepad.set, serial.write and switch.set since the world was loaded, or an input journal's .json; the answer's inputs {events, kinds, last_s, after_end})} → {run_id, samples, simulated_s, took_s, step, events, groups[], channels, halted, cancelled?, stress?, thermal?, provenance, …}", RunAnalysis);
            Add("analysis.resume", "{path, inputs?: session|path} → analysis.run's answer — a render cut short carried on from its checkpoint (analysis.run's checkpoint): the world run again unrecorded to it, then recorded on; the same record bit for bit as an uncut one (errors: bad_param when the checkpoint is of another world or other settings; a run that replayed inputs is carried on with its own inputs)", ResumeAnalysis);
            Add("analysis.compare", "{path (.csv, .mcap, .db3, .log), format?: csv|mcap|db3|serial, topics?[], time_column=time, channels: {<column>: channel}, tolerance?: {<column>: rms}, offset_s?, max_lag_s=0.5, out?} → {passed, channels:[{column, channel, samples, bias, rms, max_error, max_error_time, nrms, correlation, lag_s, tolerance, passed}], files, notes[] (what of the recording could not be read)}", CompareRecording);
            Add("analysis.channels", "{prefix?, group?, max?} → [{name, label, label_en, unit, group, group_en, count}] — all of them, or the first max; group is a part of either name", p =>
            {
                var r = AnalysisOrThrow();
                string? prefix = J.Str(p, "prefix"), group = J.Str(p, "group");
                int max = J.Int(p, "max", 1, 1_000_000) ?? int.MaxValue;   // [kesik-liste]
                var english = ChannelEnglish.Of(r, _analysisWorld);   // [kanal-dili]
                return new JsonArray(r.Channels.Channels
                    .Where(c => prefix == null || c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Where(c => group == null || c.Group.IndexOf(group, StringComparison.OrdinalIgnoreCase) >= 0 || english.Group(c.Group).IndexOf(group, StringComparison.OrdinalIgnoreCase) >= 0)
                    .Take(max)
                    .Select(c => (JsonNode)new JsonObject
                    {
                        ["name"] = c.Name, ["label"] = c.Label, ["label_en"] = english.Label(c.Label), ["unit"] = c.UnitEnglish,
                        ["group"] = c.Group, ["group_en"] = english.Group(c.Group), ["count"] = c.Count
                    })
                    .ToArray());
            });
            Add("analysis.channel", "{name | names[], from?, to?, max=2000} → {time[], channels:[{name, label, label_en, unit, values[], min, max, mean, last, band?: {runs, low[], high[]} (with uncertainty_runs: each sample's least and most over the tolerance runs)}]}", p =>
            {
                var r = AnalysisOrThrow();
                var names = J.StrList(p, "names");
                if (names.Count == 0) names.Add(J.ReqStr(p, "name"));
                if (names.Count > 32) throw ApiException.BadParam("names", "at most 32 channels at once");
                var store = r.Channels;
                double from = J.Num(p, "from", 0, 1e9) ?? 0, to = J.Num(p, "to", 0, 1e9) ?? double.MaxValue;
                int max = J.Int(p, "max") ?? 2000;
                if (max < 2 || max > 200000) throw ApiException.BadParam("max", "must be within 2 … 200000");
                var picked = new List<int>();
                for (int i = 0; i < store.Count; i++)
                    if (store.Time(i) >= from - 1e-12 && store.Time(i) <= to + 1e-12) picked.Add(i);
                int every = Math.Max(1, (int)Math.Ceiling(picked.Count / (double)max));
                var at = picked.Where((_, k) => k % every == 0).ToList();
                if (picked.Count > 0 && at[at.Count - 1] != picked[picked.Count - 1]) at.Add(picked[picked.Count - 1]);   // the last sample always
                var channels = new JsonArray();
                var english = ChannelEnglish.Of(r, _analysisWorld);   // [kanal-dili]
                foreach (var name in names)
                {
                    var c = store.Find(name) ?? throw ApiException.Missing("channel", name);
                    var values = at.Select(i => i < c.Count ? c[i] : double.NaN).ToList();
                    var finite = picked.Where(i => i < c.Count).Select(i => c[i]).Where(double.IsFinite).ToList();
                    var one = new JsonObject
                    {
                        ["name"] = c.Name, ["label"] = c.Label, ["label_en"] = english.Label(c.Label), ["unit"] = c.UnitEnglish,
                        ["values"] = J.Arr(values),
                        ["min"] = J.N(finite.Count > 0 ? finite.Min() : double.NaN),
                        ["max"] = J.N(finite.Count > 0 ? finite.Max() : double.NaN),
                        ["mean"] = J.N(finite.Count > 0 ? finite.Average() : double.NaN),
                        ["last"] = J.N(finite.Count > 0 ? finite[finite.Count - 1] : double.NaN),
                    };
                    if (r.Bands.TryGetValue(c.Name, out var band))   // [kayit-eksik] the tolerance runs' bounds were the app's only
                        one["band"] = new JsonObject
                        {
                            ["runs"] = r.BandRuns, ["low"] = J.Arr(at.Select(i => i < band.Lo.Length ? band.Lo[i] : double.NaN)), ["high"] = J.Arr(at.Select(i => i < band.Hi.Length ? band.Hi[i] : double.NaN)),
                        };
                    channels.Add(one);
                }

                return new JsonObject { ["time"] = J.Arr(at.Select(i => store.Time(i))), ["every"] = every, ["channels"] = channels };
            });
            Add("analysis.stress", "→ [{object, name, material, yield_pa, broke_at, changed_at, frames:[{time, max_von_mises_pa, safety, split, along}], pieces?:[{name, numbers (several: held together by its bends), frames}]}] — the whole part's up to where it broke or bent (changed_at), from then on each piece's, what its bends hold together as one", p =>
                new JsonArray(AnalysisOrThrow().Stress.Select(s => (JsonNode)new JsonObject
                {
                    ["object"] = s.ObjectId, ["name"] = s.Name, ["material"] = s.Material, ["yield_pa"] = J.N(s.Yield),
                    ["broke_at"] = AnalysisOrThrow().Breaks?.BrokeAt(s.ObjectId) is { } broke ? J.N(broke) : null, ["changed_at"] = AnalysisOrThrow().Breaks?.ChangedAt(s.ObjectId) is { } changed ? J.N(changed) : null,   // [kirilma-render] the frames are the whole part's, up to then
                    ["frames"] = StressFrames(s),
                    ["pieces"] = AnalysisOrThrow().PieceStress.Where(x => x.ObjectId == s.ObjectId).ToList() is { Count: > 0 } pieces   // [parca-gerilme]
                        ? new JsonArray(pieces.Select(x => (JsonNode)new JsonObject
                        {
                            ["name"] = x.Stress.Name, ["numbers"] = new JsonArray(x.Numbers.Select(n => (JsonNode?)n).ToArray()),
                            ["frames"] = StressFrames(x.Stress),
                        }).ToArray()) : null,
                }).ToArray()));
            Add("analysis.summary", "{language?: en | tr = en, max_notes=8} → {headline, failures, warnings, findings:[{severity, time, source, code, text, count, cause, value, unit}], text, simulated_s} — a summary of the run, written by rules", p =>
            {
                string language = J.Str(p, "language") ?? "en";
                if (language != "en" && language != "tr") throw ApiException.BadParam("language", "en | tr");
                return SummaryJson(AnalysisOrThrow(), language == "tr", J.Int(p, "max_notes") is int n ? Math.Max(0, Math.Min(50, n)) : 8);
            });
            Add("analysis.report", "{kinds?: [motion, joints, contacts, fatigue, spectrum, energy, power] = all} → {motion:[…], joints:[…], …}", p => Report(AnalysisOrThrow(), p));
            AddAnalysisDataMethods();   // [api-analiz] Automation/ApiSession.AnalysisData.cs
            AddAnalysisFileMethods();   // [kayit-eksik] analysis.save, analysis.open (Automation/ApiSession.AnalysisFile.cs)
            AddExperimentMethods();   // [api-deney] Automation/ApiSession.Experiment.cs
            Add("analysis.export", "{path, format?: html | json (from the extension), language?: en | tr = en, video?: bool | {from, to, fps, speed, width, height, object, overlay, … (analysis.video's parameters)}, experiment?: bool = true} → {path, format, bytes}", p => Export(AnalysisOrThrow(), p));
        }

        private static readonly string[] ReportKinds = { "motion", "joints", "contacts", "fatigue", "spectrum", "energy", "power" };

        /// <summary>
        /// [r-cesit-2] The render's reports read from the last analysis, as the render window's tabs show them: the bodies'
        /// paths and speeds, the joints' ranges, loads and work, the contacts and impacts, the solved parts' fatigue life, the
        /// strongest vibration frequencies, the energy balance and every circuit part's power with a battery's time to empty.
        /// </summary>
        private static JsonNode Report(AnalysisResult r, JsonObject? p)
        {
            var kinds = J.Get(p, "kinds") is JsonArray list
                ? list.Select(k => k is JsonValue v && v.TryGetValue(out string? s) && ReportKinds.Contains(s) ? s! : throw ApiException.BadParam("kinds", "any of " + string.Join(", ", ReportKinds))).Distinct().ToList()
                : ReportKinds.ToList();
            var o = new JsonObject();
            foreach (var kind in kinds)
            {
                o[kind] = kind switch
                {
                    "motion" => Rows(RenderReports.Motion(r), m => new JsonObject
                    {
                        ["body"] = m.Id, ["name"] = m.Name, ["path_m"] = J.N(m.PathM), ["max_speed_m_s"] = J.N(m.MaxSpeed),
                        ["max_acceleration_m_s2"] = J.N(m.MaxAcceleration), ["rise_m"] = J.N(m.RiseM), ["displacement_m"] = J.N(m.DisplacementM),
                    }),
                    "joints" => Rows(RenderReports.Joints(r), j => new JsonObject
                    {
                        ["joint"] = j.Id, ["name"] = j.Name, ["kind"] = j.Linear ? "linear" : "rotary", ["min_mm"] = J.N(j.MinMm), ["max_mm"] = J.N(j.MaxMm), ["speed_unit"] = j.SpeedUnit, ["drive_unit"] = j.DriveUnit, ["peak_drive_n"] = J.N(j.Linear ? j.PeakDrive : double.NaN), ["min_angle_deg"] = J.N(j.MinAngleDeg), ["max_angle_deg"] = J.N(j.MaxAngleDeg),
                        ["max_speed"] = J.N(j.MaxSpeed), ["peak_force_n"] = J.N(j.PeakForce), ["peak_torque_nm"] = J.N(j.PeakTorque),
                        ["peak_drive_nm"] = J.N(j.Linear ? double.NaN : j.PeakDrive), ["peak_power_w"] = J.N(j.PeakPower), ["work_j"] = J.N(j.WorkJ),
                    }),
                    "contacts" => new JsonObject
                    {
                        ["bodies"] = Rows(RenderReports.Contacts(r), c => new JsonObject
                        {
                            ["name"] = c.Name, ["peak_force_n"] = J.N(c.PeakForce), ["peak_time_s"] = J.N(c.PeakTime), ["impulse_ns"] = J.N(c.ImpulseNs),
                        }),
                        ["impacts"] = Rows(RenderReports.Impacts(r), e => new JsonObject
                        {
                            ["time"] = J.N(e.Time), ["source"] = RunnerEvent.SourceEnglish(e.Source), ["code"] = e.Code, ["message"] = e.English.Length > 0 ? e.English : e.Message, ["message_tr"] = e.Message,
                            ["peak_force_n"] = J.N(e.Value), ["duration_s"] = J.N(e.Data != null && e.Data.TryGetValue("duration_s", out var d) ? d : double.NaN),
                            ["impulse_ns"] = J.N(e.Data != null && e.Data.TryGetValue("impulse_ns", out var imp) ? imp : double.NaN),
                        }),
                    },
                    "fatigue" => Rows(RenderReports.Fatigue(r), f => new JsonObject
                    {
                        ["part"] = f.Part, ["material"] = f.Material, ["damage"] = J.N(f.Damage), ["repetitions"] = J.N(f.Repetitions),
                        ["life_s"] = J.N(f.LifeSeconds), ["peak_amplitude_pa"] = J.N(f.PeakAmplitudePa), ["cycles"] = J.N(f.Cycles),
                    }),
                    "spectrum" => Rows(RenderReports.Spectrum(r), s => new JsonObject
                    {
                        ["body"] = s.Body, ["channel"] = s.Channel, ["frequency_hz"] = J.N(s.FrequencyHz), ["amplitude_m_s2"] = J.N(s.Amplitude),
                        ["near_mode_hz"] = J.N(s.NearModeHz), ["near_mode_part"] = s.NearModePart.Length > 0 ? s.NearModePart : null,
                    }),
                    "energy" => EnergyJson(RenderReports.Energy(r)),
                    _ => Rows(RenderReports.Power(r), w => new JsonObject
                    {
                        ["device"] = w.Device, ["name"] = w.Name, ["mean_w"] = J.N(w.MeanW), ["peak_w"] = J.N(w.PeakW), ["energy_j"] = J.N(w.EnergyJ),
                        ["battery"] = w.Battery, ["soc_start"] = J.N(w.SocStart), ["soc_end"] = J.N(w.SocEnd), ["runtime_s"] = J.N(w.RuntimeS),
                    }),
                };
            }

            return o;
        }

        /// <summary>
        /// [api-rapor] The last analysis as a file: an HTML page (the charts drawn in it, the reports as tables, the events) to
        /// read, keep or print, or JSON (the summary, every report and the events) for a CI job to check.
        /// </summary>
        private JsonNode Export(AnalysisResult r, JsonObject? p)
        {
            string path = J.Str(p, "path") ?? throw ApiException.BadParam("path", "a file to write, .html or .json");
            string format = (J.Str(p, "format") ?? (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "json" : "html")).ToLowerInvariant();
            string language = J.Str(p, "language") ?? "en";
            if (language != "en" && language != "tr") throw ApiException.BadParam("language", "en or tr");
            var world = (R as WorldRunner)?.World;
            string Name(string key)
            {
                int cut = key.IndexOfAny(new[] { ':', '/' });
                var o = world?.Find(cut > 0 ? key.Substring(0, cut) : key);
                return o == null ? key : cut > 0 ? o.Name + " · " + key.Substring(cut + 1) : o.Name;
            }

            // [api-deney] the replay as a moving picture, and the experiment this session ran last (its verdict and every run)
            string full = SafePath(path, format == "json" ? ".json" : ".html");
            var extras = new ReportExtras();
            var video = J.Get(p, "video");
            if (video is JsonObject || (video != null && J.Bool(p, "video", false)))
            {
                if (video is JsonObject film) CheckAction("analysis.video", "video", film);   // [api-ic-ad]
                var v = ReplayFilm(r, video as JsonObject, language);
                extras.Gif = v.Film;
                extras.GifCaption = v.Caption;
            }

            if (_experiment != null && J.Bool(p, "experiment", true))
            {
                extras.Experiment = _experiment;
                extras.ExperimentWorld = _experimentWorld;
            }

            string? gifPath = null;
            if (format == "json" && extras.Gif != null)
            {
                gifPath = Path.ChangeExtension(full, ".gif");
                if (Path.GetDirectoryName(gifPath) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
                File.WriteAllBytes(gifPath, extras.Gif);
            }

            string text = format switch
            {
                "html" => AnalysisReport.Html(r, language == "en", Name, extras),
                "json" => new JsonObject
                {
                    ["world"] = r.WorldTitle,
                    ["simulated_s"] = J.N(r.SimulatedSeconds),
                    ["took_s"] = J.N(r.WallSeconds),
                    ["compute_device"] = r.ComputeDevice,
                    ["cancelled"] = r.Cancelled,
                    ["halted"] = r.HaltReason.Length > 0 ? r.HaltReason : null,
                    ["samples"] = r.Channels.Count,
                    ["channels"] = r.Channels.Channels.Count,
                    ["summary"] = SummaryJson(r, language == "tr", 8),   // [ai-ozet] what a CI job reads first
                    ["reports"] = Report(r, null),
                    ["events"] = new JsonArray(r.Events.Select(e => (JsonNode)new JsonObject
                    {
                        ["time"] = J.N(e.Time), ["source"] = RunnerEvent.SourceEnglish(e.Source), ["kind"] = e.Kind, ["code"] = e.Code,
                        ["message"] = e.English.Length > 0 ? e.English : e.Message, ["message_tr"] = e.Message, ["value"] = J.N(e.Value),
                    }).ToArray()),
                    ["experiment"] = extras.Experiment != null ? ExperimentJson(extras.Experiment, extras.ExperimentWorld, null) : null,
                    ["provenance"] = _analysisProvenance?.DeepClone(),   // [bilimsel-iz]
                    ["video"] = gifPath,
                }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                _ => throw ApiException.BadParam("format", "html or json"),
            };
            if (Path.GetDirectoryName(full) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.WriteAllText(full, text, new UTF8Encoding(false));
            return new JsonObject
            {
                ["path"] = full, ["format"] = format, ["bytes"] = new FileInfo(full).Length,
                ["video"] = gifPath ?? (extras.Gif != null ? "embedded" : null),
                ["experiment"] = extras.Experiment?.Spec.Name,
            };
        }

        private static JsonArray Rows<T>(IEnumerable<T> rows, Func<T, JsonObject> row) => new JsonArray(rows.Select(x => (JsonNode)row(x)).ToArray());

        private static JsonObject EnergyJson(EnergySummary e) => new JsonObject
        {
            ["kinetic_end_j"] = J.N(e.KineticEnd), ["potential_change_j"] = J.N(e.PotentialChange), ["mechanical_change_j"] = J.N(e.MechanicalChange),
            ["battery_out_j"] = J.N(e.BatteryOutJ), ["joint_work_j"] = J.N(e.JointWorkJ), ["device_heat_j"] = J.N(e.DeviceHeatJ),
        };

        /// <summary>[ai-ozet] The run's summary (Analysis/Reports/RunSummary) as the API gives it.</summary>
        private static JsonObject SummaryJson(AnalysisResult r, bool turkish, int maxNotes)
        {
            var s = RunSummary.Of(r, turkish, maxNotes);
            return new JsonObject
            {
                ["headline"] = s.Headline,
                ["simulated_s"] = J.N(s.SimulatedSeconds),
                ["failures"] = s.Failures,
                ["warnings"] = s.Warnings,
                ["findings"] = new JsonArray(s.Findings.Select(f =>
                {
                    var o = new JsonObject { ["severity"] = f.Severity, ["time"] = J.N(f.Time), ["source"] = RunnerEvent.SourceEnglish(f.Source), ["code"] = f.Code, ["text"] = f.Text, ["count"] = f.Count };
                    if (f.Cause.Length > 0) o["cause"] = f.Cause;
                    if (double.IsFinite(f.Value)) o["value"] = J.N(f.Value);
                    if (f.Unit.Length > 0) o["unit"] = f.Unit;
                    return (JsonNode)o;
                }).ToArray()),
                ["text"] = s.Text(turkish),
            };
        }

        /// <summary>
        /// [ikiz-kayit] A real robot's recording (CSV) beside the last analysis: each column against its channel on the
        /// recording's own times (Analysis/Reports/RecordingComparison), with the offset, errors, correlation and lag, judged
        /// by a tolerance per column; comparison CSVs, report.md and junit.xml when asked.
        /// </summary>
        private JsonNode CompareRecording(JsonObject? p)
        {
            var r = AnalysisOrThrow();
            string path = SafePath(J.ReqStr(p, "path"), RecordingFormats.Extensions);   // [ikiz-kayit] rosbag2 and serial logs too
            if (!File.Exists(path)) throw ApiException.Missing("file", path);
            if (!(J.Get(p, "channels") is JsonObject map) || map.Count == 0)
                throw ApiException.BadParam("channels", "the recording's columns and the channels to set them beside: {\"z\": \"body/O1/pz\"}");
            var channels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in map)
                channels[kv.Key] = kv.Value is JsonValue v && v.TryGetValue(out string? name) && name!.Length > 0 ? name : throw ApiException.BadParam("channels." + kv.Key, "a channel's name");
            var tolerances = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (J.Get(p, "tolerance") is JsonObject tol)
                foreach (var kv in tol)
                    tolerances[kv.Key] = J.TryNumber(kv.Value, out double d) && d >= 0 ? d : throw ApiException.BadParam("tolerance." + kv.Key, "an RMS (≥ 0) in the channel's unit");
            List<ChannelComparison> rows;
            var notes = new List<string>();
            try
            {
                string? format = J.Str(p, "format");
                if (format != null && format != "csv" && format != "mcap" && format != "db3" && format != "serial") throw ApiException.BadParam("format", "one of csv | mcap | db3 | serial");
                var topics = J.StrList(p, "topics");
                var recording = RecordingFormats.Read(path, format, topics.Count > 0 ? topics : null, notes);
                rows = RecordingComparison.Compare(r.Channels, recording, J.Str(p, "time_column") ?? "time", channels, tolerances,
                    J.Num(p, "offset_s", -1e6, 1e6) ?? 0, J.Num(p, "max_lag_s", 0, 600) ?? 0.5);
            }
            catch (ArgumentException ex)
            {
                throw ApiException.BadParam("path", Told.Of(ex).English);
            }
            catch (KeyNotFoundException ex)
            {
                throw ApiException.Missing("channel", Told.Of(ex).English);
            }

            var files = J.Str(p, "out") is { } o ? RecordingComparison.Save(rows, SafePath(o), r.WorldTitle.Length > 0 ? r.WorldTitle : "Recording") : null;
            return new JsonObject
            {
                ["passed"] = rows.Any(x => x.Passed != null) ? rows.All(x => x.Passed != false) : null,
                ["channels"] = new JsonArray(rows.Select(x => (JsonNode)new JsonObject
                {
                    ["column"] = x.Column, ["channel"] = x.Channel, ["unit"] = CatalogueEnglish.Of(x.Unit), ["samples"] = x.Samples,
                    ["bias"] = J.N(x.Bias), ["rms"] = J.N(x.Rms), ["max_error"] = J.N(x.MaxError), ["max_error_time"] = J.N(x.MaxErrorTime),
                    ["nrms"] = J.N(x.NormalisedRms), ["correlation"] = J.N(x.Correlation), ["lag_s"] = J.N(x.Lag),
                    ["tolerance"] = J.N(x.Tolerance), ["passed"] = x.Passed,
                }).ToArray()),
                ["files"] = files != null ? J.Strs(files) : null,
                ["notes"] = J.Strs(notes),   // [bozuk-kayit] what of the recording could not be read
            };
        }

        private AnalysisResult AnalysisOrThrow() =>
            _analysis ?? throw new ApiException(ApiException.NotLoaded, "No analysis yet: run analysis.run first", "no_analysis", null);

        private JsonNode RunAnalysis(JsonObject? p)
        {
            if (!(R is WorldRunner w)) throw new ApiException(ApiException.Unsupported, "analysis.run needs a world", "unsupported", null);
            double seconds = J.Num(p, "seconds", 0.01, 600) ?? 2;
            string accuracy = J.Str(p, "accuracy") ?? "standard";
            var preset = accuracy switch
            {
                "auto" => AccuracyPreset.Auto, "fast" => AccuracyPreset.Fast, "standard" => AccuracyPreset.Standard, "fine" => AccuracyPreset.Fine, "reference" => AccuracyPreset.Reference,
                _ => throw ApiException.BadParam("accuracy", "one of auto | fast | standard | fine | reference")
            };
            _analysisWorld = w.World.Clone();   // [api-analiz] what analysis.frame replays
            var world = _analysisWorld.Clone();   // a copy: the session's own run stays where it is
            var settings = new AnalysisSettings
            {
                Preset = AnalysisPreset.Custom,
                Duration = seconds,
                OutputRate = J.Num(p, "rate", 1, 5000) ?? 200,
                Accuracy = preset,
                Seed = _loadParams != null ? J.Int(_loadParams, "seed") ?? 0 : 0,
                Clock = w.Clock,
                Firmware = J.Bool(p, "firmware", _loadParams == null || J.Bool(_loadParams, "firmware", true)),
            };
            settings.Stress = Pick(p, "stress", world, settings.StressObjects);
            settings.Thermal = Pick(p, "thermal", world, settings.ThermalObjects);
            Solvers(p, settings, world);

            // [r-simulasyon] the record written to a checkpoint as it goes, for analysis.resume
            string? checkpoint = null;
            if (Options(p, "checkpoint", "path", "every_s") is { } ck)
            {
                checkpoint = SafePath(J.ReqStr(ck, "path"));
                settings.CheckpointEvery = J.Num(ck, "every_s", 0.001, 3600) ?? Math.Max(0.1, seconds / 10);
            }

            settings.Inputs = InputsOf(p);   // [api-girdi-oynat]
            var provenance = Provenance.Make("analysis", world, w.Seed, p?.DeepClone());   // [bilimsel-iz] before the run: the world as it starts
            return Analyse(provenance, (token, progress) => AnalysisRun.Run(world, settings, null, token, progress, checkpoint));
        }

        /// <summary>[r-simulasyon] analysis.resume: a render cut short carried on from its checkpoint, in the session's world.</summary>
        private JsonNode ResumeAnalysis(JsonObject? p)
        {
            if (!(R is WorldRunner w)) throw new ApiException(ApiException.Unsupported, "analysis.resume needs a world", "unsupported", null);
            string path = SafePath(J.ReqStr(p, "path"));
            if (!System.IO.File.Exists(path)) throw ApiException.BadParam("path", "an existing checkpoint file");
            var inputs = InputsOf(p);   // [api-girdi-oynat] for a checkpoint from before it kept the run's own
            _analysisWorld = w.World.Clone();
            var world = _analysisWorld.Clone();
            var provenance = Provenance.Make("analysis", world, w.Seed, p?.DeepClone());
            return Analyse(provenance, (token, progress) =>
            {
                try
                {
                    return AnalysisRun.Resume(world, path, null, token, progress, inputs);
                }
                catch (InvalidOperationException e)
                {
                    throw ApiException.BadParam("path", Told.Of(e).English);
                }
            });
        }

        private JsonNode Analyse(JsonObject provenance, Func<CancellationToken, Action<string, double>, AnalysisResult> run)
        {
            using var cancel = new CancellationTokenSource();
            _stepping = true;   // sim.cancel stops it, and sim.status says how far it is
            try
            {
                _analysis = run(cancel.Token, (stage, done) =>
                {
                    if (_cancelStep) cancel.Cancel();
                    _stepStatus = new JsonObject { ["analysis"] = new JsonObject { ["stage"] = stage, ["done"] = J.N(done) } }.ToJsonString();
                });
            }
            finally
            {
                _stepping = false;
                _cancelStep = false;
                _stepStatus = null;
            }

            if (_analysis.Settings.Stress) AnalysisRun.ReturnMemory();
            return AnswerOf(_analysis, provenance);
        }

        /// <summary>analysis.run's answer for a result, and its record kept for analysis.provenance.</summary>
        private JsonObject AnswerOf(AnalysisResult r, JsonObject provenance)
        {
            var english = ChannelEnglish.Of(r, _analysisWorld);   // [kanal-dili]
            provenance["took_s"] = J.N(r.WallSeconds);
            provenance["compute_device"] = r.ComputeDevice;   // [per-gpu]
            provenance["results_sha256"] = ChannelsHash(r.Channels);
            _analysisProvenance = Remember(provenance);
            r.Provenance = (JsonObject)provenance.DeepClone();   // [kayit-eksik] a saved result says what made it
            var answer = new JsonObject
            {
                ["run_id"] = provenance["run_id"]!.DeepClone(),
                ["provenance"] = provenance.DeepClone(),
                // [hf-render] accuracy: auto — the one it settled on, and how far a coarser step's result lies from it
                ["step"] = r.StepCheck is not { Chosen: true } step ? null : new JsonObject
                {
                    ["accuracy"] = r.Settings.Accuracy.ToString().ToLowerInvariant(), ["refine"] = J.N(r.Settings.Refine), ["step_s"] = J.N(step.Step), ["against_s"] = J.N(step.HalfStep), ["settled"] = step.Settled,
                    ["position_m"] = J.N(step.PositionM), ["position_object"] = step.PositionObject, ["load_relative"] = J.N(step.LoadRelative), ["load_object"] = step.LoadObject,
                    ["channel_relative"] = J.N(step.WorstRelative), ["channel"] = step.WorstChannel
                },
                ["simulated_s"] = J.N(r.SimulatedSeconds),
                ["took_s"] = J.N(r.WallSeconds),
                ["cancelled"] = r.Cancelled,
                ["halted"] = r.HaltReason.Length > 0 ? r.HaltReason : null,
                ["samples"] = r.Channels.Count,
                ["channels"] = r.Channels.Channels.Count,
                ["groups"] = J.Strs(r.Channels.Channels.Select(c => english.Group(c.Group)).Distinct().OrderBy(g => g, StringComparer.Ordinal)),
                ["stress"] = J.Strs(r.Stress.Select(s => s.ObjectId)),
                ["thermal"] = J.Strs(r.Thermal.Select(t => t.ObjectId)),
                ["events"] = r.Events.Count,
            };
            if (r.Settings.Inputs is { } inputs) answer["inputs"] = InputsAnswer(inputs, r.Settings.Duration);
            return answer;
        }

        /// <summary>A solved part's instants: its largest stress, how many times it over it bears, and (of a print or a wood) how near its layers or its grain are to parting.</summary>
        private static JsonArray StressFrames(StressResult s) => new JsonArray(s.Frames.Select(f => (JsonNode)new JsonObject
        {
            ["time"] = J.N(f.Time), ["max_von_mises_pa"] = J.N(f.MaxVonMises), ["safety"] = J.N(f.MinSafetyFactor),
            ["split"] = f.Split > 0 ? J.N(f.Split) : null, ["along"] = f.SplitsFirst && !s.Brittle ? s.Layered ? "layers" : "grain" : null,   // [katman-dayanimi]
        }).ToArray());

        /// <summary>
        /// [api-fem-cfd] Every setting of the app's analysis window reaches the API (an outside tester's 0.12 report: the FEM's
        /// method, element size and modes, the heat grid and the whole air flow were the app's only): "fem", "heat" and
        /// "cfd" objects (cfd: true takes its defaults), "record", "uncertainty_runs", "time_step_check", "order_check".
        /// A key a slip away from one of them is refused with it, as a value out of its range.
        /// </summary>
        private static void Solvers(JsonObject? p, AnalysisSettings s, WorldDocument world)
        {
            if (Options(p, "fem", "method", "element_mm", "cells", "instants", "mesh_check", "modal") is { } fem)
            {
                if (J.Str(fem, "method") is { } m)
                    s.StressMethod = m is "auto" or "tet" or "beam" ? m : throw ApiException.BadParam("fem.method", "one of auto | tet | beam");
                if (J.Num(fem, "element_mm", 0, 1000) is { } el) s.StressElementSize = el / 1000;
                if (J.Num(fem, "cells", 50, 500000) is { } cells) s.StressTargetCells = (int)cells;
                if (J.Num(fem, "instants", 1, 1000) is { } inst) s.StressInstants = (int)inst;
                s.StressMeshCheck = J.Bool(fem, "mesh_check", s.StressMeshCheck);
                s.StressModal = J.Bool(fem, "modal", s.StressModal);
            }

            if (Options(p, "heat", "cell_mm", "convection_h", "extend_s", "frames") is { } heat)
            {
                if (J.Num(heat, "cell_mm", 0.05, 1000) is { } cell) s.ThermalCell = cell / 1000;
                if (J.Num(heat, "convection_h", 0, 1e5) is { } h) s.ConvectionH = h;
                if (J.Num(heat, "extend_s", 0, 1e6) is { } ext) s.ThermalExtend = ext;
                if (J.Num(heat, "frames", 2, 5000) is { } fr) s.ThermalFrames = (int)fr;
            }

            if (J.Get(p, "cfd") is JsonValue on && on.TryGetValue(out bool flag)) s.Aero = flag;
            else if (Options(p, "cfd", "object", "speed_m_s", "axis", "three_d", "tunnel", "direction_deg", "elevation_deg", "resolution", "passes", "smagorinsky", "follow") is { } cfd)
            {
                s.Aero = true;
                if (J.Str(cfd, "object") is { } key)
                    s.AeroObject = (world.Find(key) ?? world.Objects.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase))
                                    ?? throw ApiException.Missing("object", key, world.Objects.SelectMany(o => new[] { o.Id, o.Name }))).Id;
                if (J.Num(cfd, "speed_m_s", 0, 400) is { } v) s.AeroSpeed = v;
                if (J.Str(cfd, "axis") is { } axis)
                    s.AeroAxis = axis is "+X" or "-X" or "+Y" or "-Y" or "+Z" or "-Z" ? axis : throw ApiException.BadParam("cfd.axis", "one of +X | -X | +Y | -Y | +Z | -Z");
                s.Aero3D = J.Bool(cfd, "three_d", s.Aero3D);
                s.AeroTunnel = J.Bool(cfd, "tunnel", s.AeroTunnel);
                if (J.Num(cfd, "direction_deg", -360, 360) is { } dir) s.AeroDirectionDeg = dir;
                if (J.Num(cfd, "elevation_deg", -90, 90) is { } el) s.AeroElevationDeg = el;
                if (J.Num(cfd, "resolution", 8, 512) is { } res) s.AeroResolution = (int)res;
                if (J.Num(cfd, "passes", 1, 1000) is { } passes) s.AeroPasses = passes;
                if (J.Num(cfd, "smagorinsky", 0, 1) is { } cs) s.AeroSmagorinsky = cs;
                s.AeroFollow = J.Bool(cfd, "follow", s.AeroFollow);
            }

            // the flat flow needs a body: as the app's air preset, the first that moves (it ran nothing, silently)
            if (s.Aero && !s.Aero3D && s.AeroObject == null)
                s.AeroObject = world.Objects.FirstOrDefault(o => !o.IsStatic && (o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model))?.Id
                               ?? throw ApiException.BadParam("cfd", "no body moves in this world: give cfd.object, or cfd.three_d");

            if (Options(p, "record", "bodies", "joints", "circuit", "nodes", "liquid_hz", "heat_hz", "cable_hz", "memory_mb", "dense_window_s", "dense_factor") is { } rec)
            {
                s.RecordBodies = J.Bool(rec, "bodies", s.RecordBodies);
                s.RecordJoints = J.Bool(rec, "joints", s.RecordJoints);
                s.RecordCircuit = J.Bool(rec, "circuit", s.RecordCircuit);
                s.RecordNodes = J.Bool(rec, "nodes", s.RecordNodes);
                // [render-olay-kalan] the replay's histories: their rates and the memory they may take
                if (J.Num(rec, "liquid_hz", 0.1, 1000) is { } lhz) s.LiquidHz = lhz;
                if (J.Num(rec, "heat_hz", 0.1, 1000) is { } hhz) s.HeatHz = hhz;
                if (J.Num(rec, "cable_hz", 0.1, 1000) is { } chz) s.CableHz = chz;
                if (J.Num(rec, "memory_mb", 0.01, 65536) is { } mb) s.HistoryMemoryMb = mb;
                // [r-simulasyon] an event's window recorded at every sub-step
                if (J.Num(rec, "dense_window_s", 0, 10) is { } dw) s.DenseWindow = dw;
                if (J.Num(rec, "dense_factor", 1, 100) is { } df) s.DenseFactor = (int)df;
            }

            if (J.Num(p, "cores", 0, 1024) is { } cores) s.Cores = (int)cores;   // [r-simulasyon]
            if (J.Str(p, "device") is { } device)   // [per-gpu] where the airflow runs
                s.Device = device switch
                {
                    "auto" => null,
                    "cpu" => Compute.ComputeDevice.Cpu,
                    "gpu" => Compute.ComputeDevice.Gpu,
                    _ => throw ApiException.BadParam("device", "one of auto | cpu | gpu")
                };

            if (J.Num(p, "uncertainty_runs", 0, 1000) is { } runs) s.UncertaintyRuns = (int)runs;
            if (J.Num(p, "refine", 0.5, 4) is { } refine) s.Refine = refine;   // [oto-incelik]
            s.TimeStepCheck = J.Bool(p, "time_step_check", s.TimeStepCheck);
            s.OrderCheck = J.Bool(p, "order_check", s.OrderCheck);
        }

        /// <summary>An options object of analysis.run, its keys checked: one a slip away from a known one is refused with it.</summary>
        private static JsonObject? Options(JsonObject? p, string key, params string[] known)
        {
            if (J.Get(p, key) is not { } node) return null;
            if (node is not JsonObject o) throw ApiException.BadParam(key, "expected {" + string.Join(", ", known) + "}");
            foreach (var kv in o)
                if (!known.Contains(kv.Key))
                {
                    var e = ApiException.BadParam(key + "." + kv.Key, "not a setting of " + key + (ApiException.Closest(kv.Key, known) is { } close ? " — did you mean '" + close + "'?" : string.Empty)
                                                                     + " (its settings: " + string.Join(", ", known) + ")");
                    e.Received = kv.Key;
                    if (ApiException.Closest(kv.Key, known) is { } c) e.Suggestions.Add(c);
                    throw e;
                }

            return o;
        }

        /// <summary>"stress": true takes every body that can be solved; a list names them (ids or names).</summary>
        private static bool Pick(JsonObject? p, string key, WorldDocument world, List<string> into)
        {
            switch (J.Get(p, key))
            {
                case null:
                    return false;
                case JsonArray list:
                    foreach (var item in list)
                    {
                        string k = item is JsonValue v && v.TryGetValue(out string? s) ? s! : throw ApiException.BadParam(key, "expected object ids or names");
                        var o = world.Find(k) ?? world.Objects.FirstOrDefault(x => string.Equals(x.Name, k, StringComparison.OrdinalIgnoreCase)) ?? throw ApiException.Missing("object", k);
                        into.Add(o.Id);
                    }

                    return into.Count > 0;
                default:
                    if (!J.Bool(p, key, false)) return false;
                    into.AddRange(world.Objects.Where(o => o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model).Select(o => o.Id));
                    return into.Count > 0;
            }
        }
    }
}
