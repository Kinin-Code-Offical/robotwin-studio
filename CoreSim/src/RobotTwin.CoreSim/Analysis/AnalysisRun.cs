using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Cfd;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Analysis.Studies;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>
    /// [analysis] Offline "render/analysis mode": runs a world for a chosen duration at a chosen
    /// accuracy (not tied to the screen), records every signal, then computes the requested
    /// post-processing — FEM stress of selected parts under the recorded loads and a lattice-Boltzmann
    /// flow around a part. Real-time play may use shortcuts; this path computes everything.
    /// </summary>
    public static partial class AnalysisRun
    {
        /// <summary>Kinematic viscosity of air at about 20 °C (m²/s).</summary>
        public const double AirViscosity = 1.5e-5;

        /// <summary>[cht] Air's Prandtl number, specific heat (J/kg·K) and conductivity (W/m·K), near 20 °C.</summary>
        public const double AirPrandtl = 0.71, AirSpecificHeat = 1005, AirConductivity = 0.0257;

        /// <summary>
        /// Compiles an ESP32 sketch for the run (source → co-simulation DLL), set by the app. Without it an ESP32 board
        /// sits idle in the render: the render must run the same firmware as the live world.
        /// </summary>
        public static Func<string, string?>? Esp32Builder { get; set; }

        /// <summary>[rp2040] The same for a Raspberry Pi Pico's sketch: the analysis runs the code the live world runs.</summary>
        public static Func<string, string?>? Rp2040Builder { get; set; }

        /// <summary>[avr-basliksiz] The same for an Uno's or a Nano's sketch that came as source only ((sketch, FQBN) → HEX).</summary>
        public static Func<string, string, string?>? AvrBuilder { get; set; }

        /// <summary>
        /// [r-simulasyon] The world and the settings as a digest: a checkpoint carries it and is refused for another world or
        /// other settings (the cores and the checkpoint's own period left out: they change nothing in the result).
        /// </summary>
        public static string Digest(WorldDocument world, AnalysisSettings s)
        {
            var settings = s.ToJson();
            settings.Remove("cores");
            settings.Remove("checkpoint_every");
            string text = System.Text.Json.JsonSerializer.Serialize(world, RobotTwin.CoreSim.Formats.RobotWinFormats.Json) + "\n" + settings.ToJsonString()
                          + "\n" + (s.Inputs?.Count ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
            using var sha = System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text))).Replace("-", string.Empty);
        }

        /// <summary>
        /// [r-simulasyon] A render carried on from its checkpoint: the world run again with the same seed, unrecorded, to the
        /// checkpoint's sample (deterministic: the same steps), then recorded on into the checkpoint's record; written again as
        /// it goes. A checkpoint of another world or other settings is refused. <paramref name="inputs"/>: the live run's inputs
        /// when the render replayed them, for a checkpoint from before it kept them itself; others than its own are refused.
        /// </summary>
        public static AnalysisResult Resume(WorldDocument world, string checkpoint, IWorldGeometry? geometry = null, CancellationToken cancel = default,
            Action<string, double>? progress = null, RobotTwin.CoreSim.Automation.InputJournal? inputs = null)
        {
            var part = AnalysisResult.Load(checkpoint);
            if (part.Checkpoint is not { } ck) throw new InvalidOperationException("Bu dosya bir ara kayıt değil.");
            if (inputs != null && part.Settings.Inputs is { } own && own.ToJson() != inputs.ToJson())
                throw new InvalidOperationException("Ara kaydın girdileri bunlar değil.");
            part.Settings.Inputs ??= inputs;
            if ((string?)ck["digest"] != Digest(world, part.Settings))
                throw new InvalidOperationException("Ara kayıt bu dünyaya ya da bu ayarlara ait değil.");
            return Run(world, part.Settings, geometry, cancel, progress, checkpoint, part);
        }

        /// <summary>
        /// [render-bellek] Gives the solves' room back to the system once a run is over: its large arrays are garbage then, and the collector
        /// keeps the room they had (a drone's stress render left 4.9 GB with 67 MB of it alive).
        /// </summary>
        public static void ReturnMemory()
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
#if NET7_0_OR_GREATER
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);   // it refuses to go on beside the threads
#else
            GC.Collect(2, GCCollectionMode.Forced, true, true);
#endif
        }

        public static AnalysisResult Run(WorldDocument world, AnalysisSettings settings, IWorldGeometry? geometry = null,
            CancellationToken cancel = default, Action<string, double>? progress = null, string? checkpoint = null, AnalysisResult? resume = null)
        {
            using var own = Fem.UserMaterials.Own(world.Materials).Enter();   // [malzeme-oturum]
            var made = RobotTwin.CoreSim.Automation.Provenance.Make("analysis", world, settings.Seed, settings.ToJson());   // [kayit-eksik] before the run: the world as it starts
            var result = settings.Accuracy == AccuracyPreset.Auto && resume == null
                ? RunAuto(world, settings, geometry, cancel, progress, checkpoint)
                : RunAt(world, settings, geometry, cancel, progress, checkpoint, resume, null);
            result.Provenance = made;
            return result;
        }

        /// <param name="goOn">[hf-render] Asked once the world is recorded: false leaves the analyses after it undone (the step was too coarse).</param>
        private static AnalysisResult RunAt(WorldDocument world, AnalysisSettings settings, IWorldGeometry? geometry,
            CancellationToken cancel, Action<string, double>? progress, string? checkpoint, AnalysisResult? resume, Func<AnalysisResult, bool>? goOn)
        {
            var s = settings.Clone();
            s.Clock ??= s.Inputs?.Clock ?? RobotTwin.CoreSim.Automation.RunnerOptions.Now;   // [per-surec] one start for the render's runs
            var whole = world;
            if (s.Refine != 1) world = WorldPhysics.Refined(world, s.Refine);   // [oto-incelik]
            // [r-simulasyon] carried on from a checkpoint: its record is this one's, the counters where it stopped
            var ck = resume?.Checkpoint;
            var resumeDense = resume?.Dense;
            var result = resume ?? new AnalysisResult { Settings = s, WorldTitle = world.Title };
            if (resume != null)
            {
                result.Settings = s;
                result.Checkpoint = null;
                result.Dense = null;
            }

            int resumeAt = ck != null ? (int?)ck["sample"] ?? 0 : 0;
            double CkNum(string key, double fallback) => ck?[key] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue(out double x) ? x : fallback;
            var watch = Stopwatch.StartNew();
            var timing = new RunTiming();
            var acc = s.AccuracyValues;
            var options = new RunnerOptions { Seed = s.Seed, Clock = s.Clock, Firmware = s.Firmware, MaxStep = acc.AnalogMaxStep, RelTol = acc.RelTol, Liquid = s.LiquidQuality, Esp32Builder = Esp32Builder, Rp2040Builder = Rp2040Builder, AvrBuilder = AvrBuilder };
            var stressIds = s.Stress ? s.StressObjects.Where(id => world.Find(id) != null).ToList() : new List<string>();

            using (var runner = new WorldRunner(world, options, geometry))
            {
                var scene = runner.Physics?.Scene;
                if (scene != null)
                {
                    scene.MaxSubstep = acc.MaxSubstep;
                    scene.Iterations = Math.Max(scene.Iterations, acc.Iterations);
                    scene.SleepEnabled = acc.Sleep;
                }

                // [per-gpu] the sensors' many rays (a 3D LiDAR's step) on the GPU when the settings allow and the host has one
                if (runner.Physics != null) runner.Physics.Rays = SceneRaysGpu.Shared(s.Device);

                var probe = new WorldProbe(runner, s, result, stressIds);
                // [r-simulasyon] the windows after impacts and failures, at every sub-step, in a store of their own
                int denseK = Math.Max(1, s.DenseFactor);
                bool denseOn = s.DenseWindow > 0 && denseK > 1;
                var denseResult = denseOn ? new AnalysisResult { Settings = s, Channels = resumeDense ?? new ChannelStore() } : null;
                var denseProbe = denseResult != null ? new WorldProbe(runner, s, denseResult, stressIds, channelsOnly: true) : null;
                var densePoses = denseResult != null ? PoseRecorder(world, denseResult.Channels) : null;   // the replay's poses in the windows too
                double denseUntil = CkNum("dense_until", double.NegativeInfinity);
                int eventsSeen = resume != null ? result.Events.Count : 0;
                bool denseFull = false;
                int denseCounted = 0;   // the dense samples taken (carried on: counted again as the steps are)

                // an impact or a failure: the next window is dense, while the dense record has room (at most twice the main
                // record's samples: a world that knocks all the time, a liquid sloshing, would be stepped finely and recorded
                // k times over from start to end)
                void OpenWindow(bool record)
                {
                    if (denseCounted >= Math.Max(1000, 2 * s.SampleCount))
                    {
                        if (denseFull) return;
                        denseFull = true;
                        if (record)
                            result.Events.Add(new EventLine
                            {
                                Time = runner.Time, Source = "kayıt", Kind = "warning", Code = EventCodes.RecordThinned,
                                Message = "Yoğun kayıt sınırına geldi: bundan sonraki çarpmalar sabit hızda kaydedildi",
                                English = "The dense record reached its limit: the impacts from here on are recorded at the fixed rate"
                            });
                        return;
                    }

                    denseUntil = Math.Max(denseUntil, runner.Time + s.DenseWindow);
                }
                if (s.Thermal) runner.Physics?.KeepHeat();   // [render-isi]
                var poses = PoseRecorder(world, result.Channels, s.Thermal ? runner.Physics : null);
                int n = s.SampleCount;
                double dt = 1.0 / s.OutputRate;
                // [replay] the live run's controller reports and interventions, at the times they were made
                var replay = s.Inputs is { Count: > 0 } journal ? new RobotTwin.CoreSim.Automation.InputReplay(journal) : null;
                replay?.Start(runner);
                if (resume == null && s.StartAt > 0)
                {
                    // [kayit-buradan] the run before the record's start: stepped with its inputs, not recorded; what happened
                    // there (its serial output, its events) is let go, the world arrives where the live one was
                    var source = (IProbeSource)runner;
                    int lead = (int)Math.Round(s.StartAt / dt);
                    for (int k = 0; k < lead && !runner.Halted; k++)
                    {
                        if (cancel.IsCancellationRequested)
                        {
                            result.Cancelled = true;
                            break;
                        }

                        if (replay != null) replay.Step(runner, dt);
                        else runner.Step(dt);
                        source.TakeSerial();
                        source.TakeEvents();
                        if ((k & 15) == 0) progress?.Invoke("Kayda kadar", (double)k / Math.Max(1, lead));
                    }
                }

                if (resume == null)
                {
                    probe.Sample();
                    RecordPoses(runner.Physics, result.Channels, poses, world, s.OutputRate);
                    RecordFieldEffects(runner.Physics, result.Channels, world);   // [render-yeni-fizik]
                    RecordCables(runner, result.Channels, world);   // [analiz-katmanlari-kalan]
                }
                else probe.ContactClock = (0, CkNum("contact_next", double.NegativeInfinity));
                // [liquid] the particles at up to 60 frames per second for the replay
                // [render-olay-kalan] each history at its own rate (record.liquid_hz, heat_hz, cable_hz), thinned to fit memory_mb
                int Stride(double hz) => Math.Max(1, (int)Math.Round(s.OutputRate / Math.Max(0.1, hz)));
                int liquidStride = (int)CkNum("liquid_stride", Stride(s.LiquidHz)), fieldStride = (int)CkNum("field_stride", Stride(s.HeatHz)), cableStride = (int)CkNum("cable_stride", Stride(s.CableHz));
                int thinned = (int)CkNum("thinned", 0);
                var liquids = new List<LiquidTrack>();
                if (runner.Physics != null)
                    foreach (var l in runner.Physics.Liquids)
                        liquids.Add(new LiquidTrack { ObjectId = l.Object.Id, Name = l.Object.Name, Kind = l.Body.Kind.Id, Spacing = l.Body.Spacing });
                // [vapour] and the puffs of vapour they give off, with them, and the condensate on the parts (the room's dew too)
                var vapour = runner.Physics != null ? new VapourTrack() : null;
                // [render] and how they press on the parts, for colouring a wetted surface
                var pressure = liquids.Count > 0 ? new PressureTrack() : null;
                // [e-render-fizik] the temperature inside each part that has a field, with the liquids' frames
                var fields = new List<HeatFieldTrack>();
                if (runner.Physics != null)
                    foreach (var o in world.Objects)
                        if (runner.Physics.HeatFieldFrame(o.Id) is { } frame)
                            fields.Add(new HeatFieldTrack { ObjectId = o.Id, Name = o.Name, Grid = frame.Grid, Offset = frame.Offset, Turn = frame.Turn, Conductivity = runner.Physics.MaterialOf(o.Id)?.Conductivity ?? 0 });
                // [render-yeni-fizik] the magnetic field, a frame every tenth of a second
                var field = runner.Physics is { HasMagnetSources: true } ? new FieldTrack() : null;
                double fieldNext = CkNum("field_next", double.NegativeInfinity);
                // [render] the cables' ropes as simulated, so the replay draws them where they really were
                var cables = new List<CableTrack>();
                if (runner.Physics != null)
                    foreach (var c in world.Cables)
                        if (runner.Physics.CablePoints(c.Id) != null) cables.Add(new CableTrack { CableId = c.Id });
                if (resume != null)
                {
                    // [r-simulasyon] the histories go on from the checkpoint's (the run's end puts them back in the record)
                    liquids = new List<LiquidTrack>(result.Liquids);
                    fields = new List<HeatFieldTrack>(result.HeatFields);
                    cables = new List<CableTrack>(result.Cables);
                    vapour = result.Vapour ?? vapour;
                    pressure = result.Pressure ?? pressure;
                    field = result.Field ?? field;
                    result.Liquids.Clear();
                    result.HeatFields.Clear();
                    result.Cables.Clear();
                    result.Vapour = null;
                    result.Pressure = null;
                    result.Field = null;
                }

                double nextCheckpoint = (resume != null ? CkNum("time", 0) : 0) + s.CheckpointEvery;

                // [r-simulasyon] the record so far written to the checkpoint file, with what carrying it on needs
                void WriteCheckpoint(int sample)
                {
                    result.Liquids.AddRange(liquids);
                    result.HeatFields.AddRange(fields);
                    result.Cables.AddRange(cables);
                    result.Vapour = vapour;
                    result.Pressure = pressure;
                    result.Field = field;
                    result.Dense = denseResult is { Channels.Count: > 0 } ? denseResult.Channels : null;
                    result.SimulatedSeconds = runner.Time;
                    var facts = new System.Text.Json.Nodes.JsonObject
                    {
                        ["digest"] = Digest(whole, s), ["sample"] = sample, ["time"] = runner.Time,
                        ["liquid_stride"] = liquidStride, ["field_stride"] = fieldStride, ["cable_stride"] = cableStride, ["thinned"] = thinned
                    };
                    if (double.IsFinite(denseUntil)) facts["dense_until"] = denseUntil;
                    if (double.IsFinite(fieldNext)) facts["field_next"] = fieldNext;
                    if (double.IsFinite(probe.ContactClock.Next)) facts["contact_next"] = probe.ContactClock.Next;
                    result.Checkpoint = facts;
                    try
                    {
                        result.Save(checkpoint!);
                    }
                    finally
                    {
                        result.Liquids.Clear();
                        result.HeatFields.Clear();
                        result.Cables.Clear();
                        result.Vapour = null;
                        result.Pressure = null;
                        result.Field = null;
                        result.Dense = null;
                        result.Checkpoint = null;
                    }
                }
                void RecordLiquids(bool liquid = true, bool heat = true, bool cable = true)
                {
                    if (runner.Physics == null) return;
                    if (liquid)
                    {
                    // [vapour] a liquid made during the run (the room's dew falling with no water in the world) from its first frame
                    for (int k = liquids.Count; k < runner.Physics.Liquids.Count; k++)
                    {
                        var made = runner.Physics.Liquids[k];
                        liquids.Add(new LiquidTrack { ObjectId = made.Object.Id, Name = made.Object.Name, Kind = made.Body.Kind.Id, Spacing = made.Body.Spacing });
                    }

                    for (int k = 0; k < liquids.Count; k++) liquids[k].Add(runner.Time, runner.Physics.Liquids[k].Body.Snapshot());
                    vapour?.Add(runner.Time, runner.Physics);
                    pressure?.Add(runner.Time, runner.Physics.LiquidPressures());
                    }

                    if (heat)
                        foreach (var f in fields)
                            if (runner.Physics.TemperaturesOver(f.ObjectId, f.Grid) is { } cells) f.Add(runner.Time, cells);   // [kirilma-sonuclari] over the whole part, broken or not
                    if (field != null && runner.Time >= fieldNext - 1e-9)
                    {
                        field.Add(runner.Time, runner.Physics);
                        fieldNext = runner.Time + 0.1;
                    }

                    foreach (var c in cable ? cables : new List<CableTrack>())
                    {
                        if (runner.Physics.CablePoints(c.CableId) is not { } pts) continue;
                        var (a, b) = runner.Physics.PlugState(c.CableId);
                        c.Add(runner.Time, pts, a, b);
                    }
                }

                if (resume == null) RecordLiquids();
                // [perf] where the render's time goes (e-render-hiz): the steps, what is recorded of them, each analysis after
                long stepTicks = 0, recordTicks = 0;
                timing.Setup = watch.Elapsed.TotalSeconds;   // the world built, a liquid settled into its container
                for (int i = 1; i <= n; i++)
                {
                    if (cancel.IsCancellationRequested)
                    {
                        result.Cancelled = true;
                        break;
                    }

                    long t0 = Stopwatch.GetTimestamp();
                    if (denseProbe != null && runner.Time < denseUntil - 1e-12)
                    {
                        // [r-simulasyon] inside an event's window: k sub-steps, each recorded with its own time
                        for (int k = 0; k < denseK; k++)
                        {
                            if (replay != null) replay.Step(runner, dt / denseK);
                            else runner.Step(dt / denseK);
                            denseCounted++;
                            if (i > resumeAt)   // carried on: the window before the checkpoint is in its record already
                            {
                                denseProbe.Sample();
                                RecordPoses(runner.Physics, denseResult!.Channels, densePoses!, world);
                            }
                            if (runner.Halted) break;
                        }
                    }
                    else if (replay != null) replay.Step(runner, dt);
                    else runner.Step(dt);
                    long t1 = Stopwatch.GetTimestamp();
                    if (i <= resumeAt)
                    {
                        // [r-simulasyon] carried on: the steps again, unrecorded, to the checkpoint's sample; only the events are
                        // looked at (an impact opens a dense window there as it did) and the board output let go (it is recorded)
                        var source = (IProbeSource)runner;
                        source.TakeSerial();
                        foreach (var e in source.TakeEvents())
                            if (denseProbe != null && (e.Kind is RobotTwin.CoreSim.Automation.RunnerEventKind.Impact or RobotTwin.CoreSim.Automation.RunnerEventKind.Failure || e.Code == EventCodes.Impact))
                                OpenWindow(false);
                        probe.Forget();
                        if (runner.Halted) break;
                        if ((i & 15) == 0) progress?.Invoke("Sürdürme", (double)i / Math.Max(1, resumeAt));
                        continue;
                    }

                    probe.Sample();
                    if (denseProbe != null)
                    {
                        // an impact or a failure among the events this step: the next window is dense
                        int seen = result.Events.Count;   // the limit's own warning is not an impact
                        for (; eventsSeen < seen; eventsSeen++)
                        {
                            var ev = result.Events[eventsSeen];
                            if (ev.Kind is "impact" or "failure" || ev.Code == EventCodes.Impact) OpenWindow(true);
                        }

                        eventsSeen = result.Events.Count;
                    }
                    RecordPoses(runner.Physics, result.Channels, poses, world, s.OutputRate);
                    RecordFieldEffects(runner.Physics, result.Channels, world);   // [render-yeni-fizik]
                    RecordCables(runner, result.Channels, world);   // [analiz-katmanlari-kalan]
                    if (runner.Physics is { } broken && (result.Breaks != null || broken.PartedIds.Count > 0 || broken.StoppedCracks.Count > 0)) (result.Breaks ??= new BreakTrack()).Add(runner.Time, broken);   // [canli-kirilma]
                    bool lq = i % liquidStride == 0, ht = i % fieldStride == 0, cb = i % cableStride == 0;
                    if (lq || ht || cb) RecordLiquids(lq, ht, cb);
                    // [render-olay-kalan] past the memory limit, every second frame goes and the rates halve
                    if ((i & 7) == 0 && HistoryBytes(liquids, fields, cables, pressure) + (vapour?.Bytes ?? 0) > s.HistoryMemoryMb * 1e6)
                    {
                        foreach (var l in liquids) Thin(l.Times, l.Frames);
                        foreach (var f in fields) Thin(f.Times, f.Frames);
                        foreach (var c in cables) Thin(c.Times, c.Points, c.Plugs);
                        if (pressure != null) Thin(pressure.Times, pressure.Frames);
                        vapour?.Thin();   // [buhar-hacim]
                        liquidStride *= 2;
                        fieldStride *= 2;
                        cableStride *= 2;
                        thinned++;
                        result.Events.Add(new EventLine
                        {
                            Time = runner.Time, Source = "kayıt", Kind = "warning", Code = EventCodes.RecordThinned,
                            Message = $"Kayıt {s.HistoryMemoryMb:0} MB sınırına geldi: sıvı, ısı ve kablo geçmişinin her ikinci karesi atıldı",
                            English = $"The record reached its {s.HistoryMemoryMb:0} MB limit: every second frame of the liquid, heat and cable history was dropped"
                        });
                    }
                    long t2 = Stopwatch.GetTimestamp();
                    stepTicks += t1 - t0;
                    recordTicks += t2 - t1;
                    if (runner.Halted)
                    {
                        result.HaltReason = runner.HaltReason;
                        break;
                    }

                    if ((i & 15) == 0) progress?.Invoke("Kayıt", (double)i / n);
                    if (checkpoint != null && s.CheckpointEvery > 0 && i < n && runner.Time >= nextCheckpoint - 1e-9)
                    {
                        WriteCheckpoint(i);
                        nextCheckpoint += s.CheckpointEvery;
                    }
                }

                probe.Detach();
                denseProbe?.Detach();
                if (denseResult is { Channels.Count: > 0 }) result.Dense = denseResult.Channels;   // [r-simulasyon]
                result.Liquids.AddRange(liquids);
                foreach (var l in liquids)
                    if (l.Frames.Count > 0) result.LiquidPaths[l.ObjectId] = Enumerable.Range(0, l.Frames.Count).Select(k => (l.Times[k], l.Middle(k))).ToList();   // [hf-render]
                if (field is { Frames.Count: > 0 }) result.Field = field;   // [render-yeni-fizik]
                result.HeatFields.AddRange(fields);
                if (vapour != null && (vapour.Frames.Exists(f => f.Length > 0) || vapour.Drops.Exists(d => d.Length > 0))) result.Vapour = vapour;
                if (pressure != null && pressure.Frames.Exists(f => f.Length > 0)) result.Pressure = pressure;
                result.Cables.AddRange(cables);
                foreach (var l in runner.Physics?.Liquids ?? (IReadOnlyList<WorldPhysics.LiquidItem>)Array.Empty<WorldPhysics.LiquidItem>())
                    result.Note($"Sıvı {l.Object.Name}: {l.Body.Kind.Name}, {l.Body.Count} parçacık ({l.Body.Spacing * 1000:0.#} mm aralık), {l.Body.TotalMass * 1000:0.#} g; son adımda en büyük sıkışma %{l.Body.MaxCompression * 100:0.##}.");
                result.SimulatedSeconds = runner.Time;
                if (runner.Physics is { } books)
                {
                    // [cf-enerji-defteri] the ledger at the run's end: its accounts and its couplings, for the Energy tab
                    foreach (var (account, store, inJ, outJ, unaccounted) in books.EnergyBalance())
                        result.EnergyAccounts.Add((account.ToString(), store, inJ, outJ, unaccounted));
                    foreach (var (site, from, to, joules) in books.Energy.Sites)
                        result.EnergySites.Add((site, from.ToString(), to.ToString(), joules));
                }
                if (replay != null)
                {
                    result.Note($"Canlı girişler yeniden oynatıldı: {s.Inputs!.Summary()} ({replay.Applied} olay uygulandı).");
                    if (replay.Skipped.Count > 0) result.Note($"Uygulanamayan giriş: {replay.Skipped.Count} (nesne dünyada yok): " + string.Join("; ", replay.Skipped.Take(3)));
                }

                timing.Steps = Seconds(stepTicks);
                timing.Recording = Seconds(recordTicks);
                timing.Physics = runner.Physics?.Times.Copy();
                if (goOn != null && scene != null)
                    foreach (var o in world.Objects)
                        if (scene.FindBody(o.Id)?.EffectiveShape is { } shape) result.Sizes[o.Id] = 2 * shape.BoundingRadius;
                if (goOn != null && !goOn(result))
                {
                    result.WallSeconds = watch.Elapsed.TotalSeconds;
                    return result;
                }

                long phase = Stopwatch.GetTimestamp();
                var parts = new Dictionary<string, PartGeometry>(StringComparer.Ordinal);
                var joinedAs = new Dictionary<string, PartGeometry>(StringComparer.Ordinal);   // [kabuk-gerilme] as the bodies joined to it have it: a shell's floor
                foreach (var id in stressIds)
                {
                    if (BodyOf(world, scene, id, runner.Physics) is not { } part) continue;
                    if (OwnShape(part, world.Find(id)!, runner.Geometry) is { } open) result.Note(open);
                    joinedAs[id] = part;
                    if (Shell(part, world.Find(id)!, runner.Physics) is { } box) part = box;
                    else Hollow(part, runner.Physics);
                    parts[id] = part;
                }

                var models = new StressModels(parts.Values);   // [hf-render] equal parts share their mesh and their factor
                if (result.Loads.Values.Any(l => l.Any(x => x.Joined.Count > 0)))
                    models.Joined = new StressJob.JoinedParts(joinedAs, result.Loads.Values.SelectMany(l => l).SelectMany(l => l.Joined).Select(j => j.Blow), p => StressJob.ResponseOf(p, s, models, cancel), models.FirstOf, cancel);   // [montaj-kipleri]
                // [darbe-yuku] the parts that were struck first: how they gave way is what those joined to them feel
                bool Hit(string id) => result.Loads.TryGetValue(id, out var its) && its.Any(l => l.Blows.Any(b => b.Mass > 0));
                var solved = new Dictionary<string, StressResult>(StringComparer.Ordinal);
                var order = stressIds.OrderBy(id => Hit(id) ? 0 : 1).ToArray();
                // the parts are one stage, and a part is not done when its loads are solved: its mesh, its wear and its modes are still to come
                var share = new double[order.Length];
                var telling = new object();
                void Tell(int own, double at)
                {
                    lock (telling)
                    {
                        share[own] = at;
                        if (progress == null) return;
                        int first = 0, done = share.Count(x => x >= 1);
                        while (first < order.Length - 1 && !(share[first] < 1 && share[first] >= 0)) first++;   // of those beside one another, the one that has been at it the longest
                        progress($"Gerilme: {world.Find(order[first])?.Name ?? order[first]} ({Math.Min(done + 1, order.Length)}/{order.Length})", share.Sum(x => Math.Max(0, x)) / order.Length);
                    }
                }

                for (int k = 0; k < share.Length; k++) share[k] = -1;   // not begun
                void Stress(int own, StressLanes.Lane? lane, CancellationToken stop)
                {
                    string id = order[own];
                    var part = parts[id];
                    if (result.Channels.Find("pose/" + id + "/temp") is { } tempChannel)
                    {
                        var store = result.Channels;
                        double fallback = part.ReferenceTemperature;
                        part.TemperatureAt = t =>
                        {
                            int i = SampleAt(store, t - store.Time(0));
                            return i >= 0 && i < tempChannel.Count && double.IsFinite(tempChannel[i]) ? tempChannel[i] : fallback;
                        };
                    }

                    result.Loads.TryGetValue(id, out var loads);
                    Tell(own, 0);
                    var its = StressJob.Run(part, s, (IReadOnlyList<LoadSample>?)loads ?? Array.Empty<LoadSample>(), stop, p => Tell(own, 0.7 * p), models, lane);
                    if (result.Breaks?.BrokeAt(id) is { } broke) its.Notes.Insert(0, $"t = {broke:0.000} s'de kırıldı: gerilme o ana kadarki yüklerden, sonrası parçalarında.");   // [kirilma-render]
                    else if (result.Breaks?.ChangedAt(id) is { } bent) its.Notes.Insert(0, $"t = {bent:0.000} s'de eğildi: gerilme o ana kadarki yüklerden, sonrası eğik hâlinde.");   // [canli-hasar]
                    lock (solved)
                    {
                        solved[id] = its;
                        models.Joined?.Done(id);
                    }

                    models.Done(part);
                    Tell(own, 1);
                }

                // [render-serit] Those struck first, one after another: what a part's give makes of its blows is asked by those joined to it. Then the
                // rest beside one another, equal parts in the same lane: they share a mesh and a factor.
                bool Alone(string id) => result.Loads.TryGetValue(id, out var its) && its.Any(l => l.Struck);
                var beside = new List<(PartGeometry Kind, List<int> Of)>();
                for (int k = 0; k < order.Length; k++)
                {
                    if (cancel.IsCancellationRequested) break;
                    if (!parts.TryGetValue(order[k], out var part))
                    {
                        result.Note($"{order[k]}: gerilme için şekil bulunamadı.");
                        Tell(k, 1);
                    }
                    else if (Alone(order[k])) Stress(k, null, cancel);
                    else if (beside.Find(g => ReferenceEquals(g.Kind, models.FirstOf(part))) is { Of: { } equal }) equal.Add(k);
                    else beside.Add((models.FirstOf(part), new List<int> { k }));
                }

                if (!cancel.IsCancellationRequested)
                    new StressLanes().Run(beside.Select(g => (Action<StressLanes.Lane, CancellationToken>)((lane, stop) =>
                    {
                        foreach (int k in g.Of)
                            if (!stop.IsCancellationRequested) Stress(k, lane, stop);
                    })).ToArray(), StressLanes.For(s.Cores), cancel);

                models.Joined?.LetGo();
                foreach (var id in stressIds)
                    if (solved.TryGetValue(id, out var stress)) result.Stress.Add(stress);
                SolvePieces(world, result, s, cancel, progress);   // [parca-gerilme]

                timing.Stress = Seconds(Stopwatch.GetTimestamp() - phase);
                phase = Stopwatch.GetTimestamp();
                if (s.Aero && s.Aero3D && !cancel.IsCancellationRequested)
                    result.AeroFrames.AddRange(s.AeroTunnel
                        ? AeroAssembly(world, scene, result, s, cancel, p => progress?.Invoke("Rüzgâr tüneli (3B)", p), runner.Physics)
                        : AirFlow(world, scene, result, s, cancel, p => progress?.Invoke("Hava akışı (3B, zamanla)", p), runner.Physics));
                else if (s.Aero && !cancel.IsCancellationRequested && s.AeroObject is { } aeroId && PartOf(world, scene, aeroId, runner.Physics) is { } aeroPart)
                    result.Aero = Aero2D(aeroPart, s, scene?.AirDensity ?? 1.2, cancel, p => progress?.Invoke("Akış: " + aeroPart.Name, p));

                timing.Air = Seconds(Stopwatch.GetTimestamp() - phase);
                phase = Stopwatch.GetTimestamp();
                if (s.Thermal && !cancel.IsCancellationRequested) result.Thermal.AddRange(Thermal(world, scene, result, s, cancel, progress, runner.Physics));
                timing.Heat = Seconds(Stopwatch.GetTimestamp() - phase);
            }

            long checks = Stopwatch.GetTimestamp();

            if (s.UncertaintyRuns > 0 && !cancel.IsCancellationRequested) UncertaintyBands(world, s, geometry, result, cancel, progress);
            long afterBands = Stopwatch.GetTimestamp();
            if (s.TimeStepCheck && !cancel.IsCancellationRequested) TimeStepCheck(world, s, geometry, result, cancel, progress);   // [uncertainty]
            long afterStep = Stopwatch.GetTimestamp();
            if (s.OrderCheck && !cancel.IsCancellationRequested) OrderCheck(world, s, geometry, result, cancel, progress);   // [order]
            timing.Checks = Seconds(Stopwatch.GetTimestamp() - checks);
            result.WallSeconds = watch.Elapsed.TotalSeconds;
            timing.Note(result);
            // [r-arayuz] the measured costs, for the window's estimate of the next render
            result.Costs = new RenderCosts
            {
                Accuracy = s.Accuracy,
                SimSeconds = result.Channels.Duration,
                Recording = timing.Setup + timing.Steps + timing.Recording,
                Stress = timing.Stress,
                StressSolves = s.Stress ? s.StressInstants * stressIds.Count : 0,
                Air = timing.Air,
                Heat = timing.Heat,
                Bands = Seconds(afterBands - checks),
                StepCheck = Seconds(afterStep - afterBands),
                OrderCheck = Seconds(Stopwatch.GetTimestamp() - afterStep)
            };
            return result;
        }

        private static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;

        /// <summary>
        /// [perf] Where a render's time went (e-render-hiz): building the world (a liquid settling in its container), the physics steps (the mechanics' own parts from its timers, the
        /// rest the circuit and the firmware), recording each sample, and each analysis solved after the run.
        /// </summary>
        private sealed class RunTiming
        {
            public double Setup, Steps, Recording, Stress, Air, Heat, Checks;
            public RobotTwin.CoreSim.Sandbox.PhysicsTimes? Physics;

            public void Note(AnalysisResult result)
            {
                var p = Physics;
                double wall = result.WallSeconds, bodies = p?.Bodies ?? 0, liquids = p?.Liquids ?? 0, cables = p?.Cables ?? 0, heat = p?.Thermal ?? 0;
                double drives = (p?.Drives ?? 0) + (p?.Air ?? 0) + (p?.Scripts ?? 0) + (p?.Sensors ?? 0);
                double circuit = Math.Max(0, Steps - (p?.Total ?? 0));
                result.Note($"Süre {wall:0.0} s: kurulum {Setup:0.0} s, fizik adımları {Steps:0.0} s (gövdeler {bodies:0.0}, sıvılar {liquids:0.0}, kablolar {cables:0.0}, ısı {heat:0.0}, sürücüler ve hava {drives:0.0}, devre ve yazılım {circuit:0.0}), ölçüm ve kayıt {Recording:0.0} s, gerilme çözümleri {Stress:0.0} s, hava akışı {Air:0.0} s, ısı alanı {Heat:0.0} s, denetimler {Checks:0.0} s.");
            }
        }

        /// <summary>
        /// Repeats the run with part values drawn from their tolerance bands (Monte Carlo) and keeps
        /// the min–max envelope of every recorded channel (the nominal run included).
        /// </summary>
        private static void UncertaintyBands(WorldDocument world, AnalysisSettings s, IWorldGeometry? geometry, AnalysisResult result,
            CancellationToken cancel, Action<string, double>? progress)
        {
            var main = result.Channels;
            int n = main.Count;
            var acc = s.AccuracyValues;
            var lo = new Dictionary<string, double[]>(StringComparer.Ordinal);
            var hi = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var c in main.Channels)
            {
                if (c.Name.StartsWith("pose/", StringComparison.Ordinal)) continue;
                var a = c.ToArray();
                lo[c.Name] = (double[])a.Clone();
                hi[c.Name] = (double[])a.Clone();
            }

            var tol = new ToleranceSettings { Mode = ToleranceMode.MonteCarlo, Seed = s.Seed * 31 + 7, Runs = s.UncertaintyRuns };
            int runs = 0;
            for (int k = 1; k <= s.UncertaintyRuns; k++)
            {
                if (cancel.IsCancellationRequested) break;
                var options = new RunnerOptions { Seed = s.Seed, Clock = s.Clock, Firmware = s.Firmware, MaxStep = acc.AnalogMaxStep, RelTol = acc.RelTol, Tolerances = tol, ToleranceRun = k, Liquid = s.LiquidQuality, Esp32Builder = Esp32Builder, Rp2040Builder = Rp2040Builder, AvrBuilder = AvrBuilder };
                var temp = new AnalysisResult { Settings = s };
                using (var runner = new WorldRunner(world, options, geometry))
                {
                    var scene = runner.Physics?.Scene;
                    if (scene != null)
                    {
                        scene.MaxSubstep = acc.MaxSubstep;
                        scene.Iterations = Math.Max(scene.Iterations, acc.Iterations);
                        scene.SleepEnabled = acc.Sleep;
                    }

                    var probe = new WorldProbe(runner, s, temp, Array.Empty<string>());
                    double dt = 1.0 / s.OutputRate;
                    var replay = s.Inputs is { Count: > 0 } journal ? new RobotTwin.CoreSim.Automation.InputReplay(journal) : null;
                    replay?.Start(runner);
                    probe.Sample();
                    for (int i = 1; i < n && !cancel.IsCancellationRequested; i++)
                    {
                        if (replay != null) replay.Step(runner, dt);
                        else runner.Step(dt);
                        probe.Sample();
                        if (runner.Halted) break;
                        if ((i & 31) == 0) progress?.Invoke($"Belirsizlik: tolerans koşusu {k}/{s.UncertaintyRuns}", (double)i / n);
                    }

                    probe.Detach();
                }

                foreach (var c in temp.Channels.Channels)
                {
                    if (!lo.TryGetValue(c.Name, out var l)) continue;
                    var h = hi[c.Name];
                    int m = Math.Min(c.Count, l.Length);
                    for (int i = 0; i < m; i++)
                    {
                        double v = c[i];
                        if (!double.IsFinite(v)) continue;
                        if (v < l[i] || !double.IsFinite(l[i])) l[i] = v;
                        if (v > h[i] || !double.IsFinite(h[i])) h[i] = v;
                    }
                }

                runs++;
            }

            foreach (var kv in lo) result.Bands[kv.Key] = (kv.Value, hi[kv.Key]);
            result.BandRuns = runs;
            result.Note($"Belirsizlik bandı: {runs} tolerans koşusu (parçalar tolerans bantlarından, klonlar geniş yayılımlarından çekildi).");
        }

        /// <summary>
        /// [ince-cidar] An imported part's stress is solved on its own closed surface. Its body in the physics is the convex
        /// hull of it, in which a box's shell was a solid block and a bracket had no inside corner. [acik-yuzey] One with gaps is
        /// solved with them filled, and one that cannot be closed on the hull; either is returned as a note.
        /// </summary>
        internal static string? OwnShape(PartGeometry part, WorldObject o, IWorldGeometry geometry)
        {
            if (o.Kind != WorldObjectKind.Model || part.Shape != "hull" || !(geometry.MeshOf(o) is { TriangleCount: > 0 } mesh)) return null;
            string? note = null;
            if (!mesh.AnalyzeTopology().Encloses)
            {
                if (!(ClosedPart.Of(PolyMesh.FromMeshModel(mesh, 1000)) is { } closed)) return $"{part.Name}: yüzeyi kapalı değil, gerilme dışbükey zarfında çözüldü.";
                mesh = closed.Mesh.ToMeshModel(0.001);
                if (closed.Holes > 0) note = $"{part.Name}: yüzeyindeki {closed.Holes} açıklık kapatılarak çözüldü.";
            }

            var own = new MeshModel();
            foreach (var v in mesh.Vertices) own.Vertices.Add(part.BodyTurn.InverseRotate(v - part.BodyOffset));
            own.Indices.AddRange(mesh.Indices);
            var solid = new MeshSolid(own, Vec3.Zero);
            // a body made of a piece of the model, or of another shape, is not this surface
            Aabb a = solid.Bounds, b = part.Solid.Bounds;
            if ((a.Min - b.Min).Length + (a.Max - b.Max).Length > 0.02 * b.Size.Length) return null;
            part.Solid = solid;
            part.Shape = "mesh";
            return note;
        }

        /// <summary>
        /// [kabuk-gerilme] A box shell as one piece: its floor, its four walls and the holes in them, in its floor's frame; null for any other part. Its floor
        /// alone was solved, a plate without the walls that hold it stiff and without what leans on them.
        /// </summary>
        internal static PartGeometry? Shell(PartGeometry floor, WorldObject o, WorldPhysics? physics)
        {
            if (physics?.ShellOf(o.Id) is not { } shell || physics.WallsOf(o.Id) is not { Count: > 0 } walls) return null;
            var (size, t) = shell;
            Vec3 half = size * 0.5, up = new Vec3(0, 0, half.Z - t / 2);   // the box's middle from the floor's
            var holes = WorldPhysics.HoledWalls(o).Select(k => (k, WorldPhysics.Hole(o, size, k))).Select(x => (x.k, x.Item2.Size, x.Item2.U, x.Item2.CentreZ - t / 2)).ToList();
            Solid Of(double thick) =>
                thick >= Math.Min(half.X, half.Y) || thick >= size.Z ? Solid.Box(up - half, up + half) : new BoxShellSolid(new Aabb(up - half, up + half), thick, holes);

            return new PartGeometry
            {
                ObjectId = floor.ObjectId, Name = floor.Name, Solid = Of(t), Walled = thick => Of(Math.Max(t, thick)), MaterialName = floor.MaterialName, IsStatic = floor.IsStatic, Position = floor.Position, Orientation = floor.Orientation,
                Mass = floor.Mass + walls.Sum(w => w.Mass), Solidity = floor.Solidity, Weak = floor.Weak, Shape = "shell", Size = half, BodyOffset = floor.BodyOffset, BodyTurn = floor.BodyTurn, ReferenceTemperature = floor.ReferenceTemperature
            };
        }

        /// <summary>
        /// [boru-gerilme] A tube or a cup as it is made, its walls and its floor: solved as the cylinder round it, a glass of 2.5 mm walls was a block of
        /// glass and bore what it was given at a hundredth of its stress.
        /// </summary>
        internal static void Hollow(PartGeometry part, WorldPhysics? physics)
        {
            if (part.Shape != "cylinder" || physics?.TubeOf(part.ObjectId) is not { } tube || !(tube.Inner < part.Size.X)) return;
            var (outer, high) = (part.Size.X, part.Size.Z);
            var full = part.Solid;
            part.Solid = new TubeSolid(outer, tube.Inner, high, tube.Bottom);
            part.Walled = thick => outer - thick > 1e-5 ? new TubeSolid(outer, Math.Min(tube.Inner, outer - thick), high, tube.Bottom > 0 ? Math.Min(Math.Max(tube.Bottom, thick), 2 * high) : 0) : full;
            part.Shape = "tube";
        }

        /// <summary>How many of a part's pieces are solved, the heaviest first, and the least a piece is worth it at (its share of the part).</summary>
        private const int MostPieces = 12;

        private const double LeastPiece = 0.002;

        /// <summary>At how many moments a piece is solved at most.</summary>
        private const int MostInstants = 12;

        /// <summary>
        /// [parca-gerilme] What the parts that broke or bent are from then on: each piece on its own shape under its own loads, and what a part's bends hold
        /// together as the one bent solid it is. Splinters are left out.
        /// </summary>
        private static void SolvePieces(WorldDocument world, AnalysisResult result, AnalysisSettings s, CancellationToken cancel, Action<string, double>? progress)
        {
            // one mesh a piece, as fine as a check asks, at its hardest moments: settling the mesh of a thin bent strip took the automatic render minutes a piece
            s = s.Clone();
            s.AutoMesh = false;
            s.StressMeshCheck = s.StressModal = false;
            s.StressInstants = Math.Min(s.StressInstants, MostInstants);
            if (s.Accuracy == AccuracyPreset.Auto) s.Accuracy = AccuracyPreset.Standard;
            var turns = new List<(WorldObject Of, string Name, PieceRecord Piece)>();
            foreach (var of in result.PieceLoads.Values.GroupBy(p => p.ObjectId, StringComparer.OrdinalIgnoreCase))
            {
                if (world.Find(of.Key) is not { } o) continue;
                double whole = of.Max(p => p.Mass);
                int number = 0;
                foreach (var piece in of.Where(p => p.Loads.Count > 0 && p.Mass >= LeastPiece * whole).OrderByDescending(p => p.Mass).Take(MostPieces).OrderBy(p => p.Pieces[0].Number))
                    turns.Add((o, o.Name + " #" + ++number, piece));
            }

            // [render-serit] beside one another, as the whole parts
            var all = new PieceStress?[turns.Count];
            var share = new double[turns.Count];
            void Solve(int k, StressLanes.Lane lane, CancellationToken stop)
            {
                var (o, name, piece) = turns[k];
                void Tell(double at)
                {
                    lock (share)
                    {
                        share[k] = at;
                        progress?.Invoke("Gerilme: " + name, share.Sum() / share.Length);
                    }
                }

                var held = piece.Pieces.Length > 1 && result.Breaks != null ? PieceStress.Held(result.Breaks, piece) : null;
                if (held == null && piece.Pieces.Length > 1) return;
                var solid = new MeshSolid(held?.Surface ?? piece.Pieces[0].Mesh, Vec3.Zero);
                var part = new PartGeometry
                {
                    ObjectId = o.Id, Name = name, Solid = solid, MaterialName = o.Kind == WorldObjectKind.Board ? "FR4" : o.Material, Mass = piece.Mass, Shape = "mesh", Size = solid.Bounds.Size * 0.5,
                    Solidity = WorldPhysics.SolidShare(o, o.Material), Weak = piece.Weak, ReferenceTemperature = world.Environment.AmbientC
                };

                var stress = StressJob.Run(part, s, held?.Loads ?? piece.Loads.Select(l => l[0]).ToList(), stop, Tell, null, lane);
                Tell(1);
                if (stress.Frames.Count == 0) return;
                var solved = new PieceStress { ObjectId = o.Id, Numbers = piece.Pieces.Select(p => p.Number).ToArray(), Stress = stress };
                if (held is { } bent)
                {
                    // each node back to where it is in the straight piece: the replay bends it as far as it was at each moment
                    solved.NodeOf = new byte[stress.NodeCount];
                    for (int n = 0; n < stress.NodeCount; n++)
                    {
                        var (on, at) = bent.Back(stress.Node(n));
                        solved.NodeOf[n] = (byte)on;
                        (stress.Nodes[3 * n], stress.Nodes[3 * n + 1], stress.Nodes[3 * n + 2]) = ((float)at.X, (float)at.Y, (float)at.Z);
                    }
                }

                all[k] = solved;
            }

            if (cancel.IsCancellationRequested) return;
            new StressLanes().Run(Enumerable.Range(0, turns.Count).Select(k => (Action<StressLanes.Lane, CancellationToken>)((lane, stop) => Solve(k, lane, stop))).ToArray(), StressLanes.For(s.Cores), cancel);
            result.PieceStress.AddRange(all.Where(p => p != null)!);
        }

        /// <summary>Geometry, material and pose of an object's physical body; of one that broke, the whole it was ([kirilma-render]): its loads are the whole part's, up to the break.</summary>
        public static PartGeometry? PartOf(WorldDocument world, PhysicsScene? scene, string objectId, WorldPhysics? physics = null)
        {
            if (BodyOf(world, scene, objectId, physics) is not { } part) return null;
            if (Shell(part, world.Find(objectId)!, physics) is { } box) return box;   // [kabuk-hava] hollow to the air and to the heat too
            Hollow(part, physics);
            return part;
        }

        /// <summary>An object's own body alone: of a box shell its floor, of a tube the cylinder round it.</summary>
        private static PartGeometry? BodyOf(WorldDocument world, PhysicsScene? scene, string objectId, WorldPhysics? physics)
        {
            var o = world.Find(objectId);
            var body = scene?.FindBody(objectId);
            if (o == null || body == null) return null;
            var whole = physics?.WholeOf(objectId);
            var shape = whole?.Shape ?? body.EffectiveShape;
            var solid = Solid.FromShape(shape);
            if (solid == null || shape == null) return null;
            string kind = shape.Kind switch { ShapeKind.Box => "box", ShapeKind.Cylinder => "cylinder", ShapeKind.Sphere => "sphere", _ => "hull" };
            Vec3 size = shape.Kind switch
            {
                ShapeKind.Box => shape.HalfExtents,
                ShapeKind.Cylinder => new Vec3(shape.Radius, shape.Radius, shape.HalfHeight),
                ShapeKind.Sphere => new Vec3(shape.Radius, shape.Radius, shape.Radius),
                _ => solid.Bounds.Size * 0.5
            };
            // A propeller is a spinning disc to the physics; as a structure it is its blades. Solved as the disc it stood in
            // the render as a solid blue disc (and a disc is far stiffer than two blades): a slender bar across the hub, a
            // blade's length either side, its mean chord from the blade area ratio (a small fixed-pitch prop's 0.10 where its
            // spec gives none), a plastic blade's thickness (12 %).
            if (shape.Kind == ShapeKind.Cylinder && ReadyParts.Of(o) is { Kind: ReadyPartKind.Propeller } prop && prop.Diameter > 0)
            {
                double r = prop.Diameter / 2;
                double area = prop.AreaRatio > 0 ? prop.AreaRatio : 0.10;
                double chord = Math.Max(0.004, area * Math.PI * r / Math.Max(2, prop.Blades));
                var half = new Vec3(r, chord / 2, Math.Max(0.0012, 0.12 * chord) / 2);
                solid = Solid.Box(half * -1, half);
                kind = "box";
                size = half;
            }

            var pose = physics?.PoseOf(objectId);
            return new PartGeometry
            {
                ObjectId = o.Id,
                Name = o.Name,
                Solid = solid,
                MaterialName = o.Material,
                Solidity = WorldPhysics.SolidShare(o, o.Material),
                Weak = physics?.WeakPlanesOf(objectId),
                IsStatic = body.IsStatic,
                Position = whole is { } at && pose is { } its ? its.Position + its.Orientation.Rotate(at.Centre) : body.Position,
                Orientation = body.Orientation,
                Mass = whole?.Mass ?? body.Mass,
                Shape = kind,
                Size = size,
                BodyOffset = whole?.Centre ?? (pose is { } op ? op.Orientation.InverseRotate(body.Position - op.Position) : Vec3.Zero),
                BodyTurn = pose is { } ot ? (ot.Orientation.Conjugate * body.Orientation).Normalized() : Quat.Identity,
                ReferenceTemperature = world.Environment.AmbientC
            };
        }

        /// <summary>
        /// 2D lattice-Boltzmann flow in the vertical section through the part along the flow axis:
        /// drag/lift coefficients over time, vortex shedding frequency and the final velocity,
        /// pressure and vorticity fields. Above Re ≈ 15 a cell a Smagorinsky model stands in for
        /// the unresolved turbulence, so the result is a large-eddy estimate there.
        /// </summary>
        /// <summary>
        /// A lattice cell is solid when the part fills any of 3 × 3 points across it, not only its centre: a part thinner
        /// than a cell (a 3 mm plate on a 3.3 mm lattice) would otherwise fall between the cell centres and vanish.
        /// </summary>
        private static bool CellSolid(Solid world, Vec3 centre, Vec3 along, Vec3 across)
        {
            if (world.Contains(centre)) return true;
            for (int i = -1; i <= 1; i++)
            for (int k = -1; k <= 1; k++)
            {
                if ((i | k) == 0) continue;
                if (world.Contains(centre + along * (0.4 * i) + across * (0.4 * k))) return true;
            }

            return false;
        }

        public static CfdResult Aero2D(PartGeometry part, AnalysisSettings s, double airDensity, CancellationToken cancel, Action<double>? progress = null)
        {
            Vec3 flow = AxisVector(s.AeroAxis);
            Vec3 up = Vec3.UnitZ;
            Vec3 side = up.Cross(flow);
            var world = part.Solid.Transformed(part.Position, part.Orientation);
            var b = world.Bounds;
            Vec3 c = (b.Min + b.Max) * 0.5;
            Vec3 size = b.Size;
            double length = Math.Abs(size.Dot(flow));
            double height = size.Z;
            double width = Math.Abs(size.Dot(side));
            double d = Math.Max(Math.Max(height, length * 0.25), 1e-3);
            int res = Math.Max(8, s.AeroResolution);
            double dx = d / res;
            int up0 = 4 * res;
            int nx = up0 + (int)Math.Ceiling(length / dx) + 12 * res;
            int ny = 6 * res;
            double u = 0.06;
            double rePhys = s.AeroSpeed * d / AirViscosity;
            double reLat = Math.Min(rePhys, 1000);
            double tau = 3 * u * res / reLat + 0.5;
            // [kesit-patlama] The eddies the cells do not hold need their model wherever a cell has much of the flow to itself, not only past the lattice's Reynolds number: from 26 to 40 a cell
            // on, by the shape (830 at 32 cells across, 400 at 12), the air blew up or a part was drawn into the wind. Where it is not needed yet it changes the drag by 2 % (on 8 cells across by 6).
            var lbm = new Lbm2D(nx, ny, tau, u) { Smagorinsky = rePhys > reLat || reLat > 15 * res ? s.AeroSmagorinsky ?? 0.17 : 0 };
            double x0 = up0 * dx + length / 2;   // distance from the domain's left edge to the part's centre
            for (int y = 0; y < ny; y++)
            {
                for (int x = 0; x < nx; x++)
                {
                    var p = c + flow * ((x + 0.5) * dx - x0) + up * ((y + 0.5 - ny / 2.0) * dx);
                    lbm.Solid[lbm.Index(x, y)] = CellSolid(world, p, flow * dx, up * dx);
                }
            }

            lbm.Stir(u);
            int frontal = 0;
            for (int y = 0; y < ny; y++)
            {
                for (int x = 0; x < nx; x++)
                {
                    if (lbm.Solid[lbm.Index(x, y)])
                    {
                        frontal++;
                        break;
                    }
                }
            }

            int steps = Math.Max(2000, (int)(s.AeroPasses * res / u));
            int record = steps / 2;
            var r = new CfdResult
            {
                ObjectId = part.ObjectId,
                Name = part.Name,
                Axis = s.AeroAxis,
                Nx = nx,
                Ny = ny,
                Dx = dx,
                Speed = s.AeroSpeed,
                ReferenceLength = d,
                ReferenceArea = Math.Max(frontal * dx, 1e-9) * Math.Max(width, dx),
                ReynoldsPhysical = rePhys,
                ReynoldsLattice = reLat,
                Tau = tau,
                LatticeSpeed = u,
                AirDensity = airDensity,
                TimeStep = dx * u / s.AeroSpeed
            };
            double h = Math.Max(frontal, 1);
            for (int step = 0; step < steps; step++)
            {
                if (cancel.IsCancellationRequested) break;
                lbm.Step();
                if (step >= record && (step & 7) == 0)
                {
                    r.Times.Add(step * r.TimeStep);
                    r.Cd.Add(lbm.BodyFx / (0.5 * u * u * h));
                    r.Cl.Add(lbm.BodyFy / (0.5 * u * u * h));
                }

                if ((step & 255) == 0) progress?.Invoke((double)step / steps);
            }

            r.Ux = (float[])lbm.Ux.Clone();
            r.Uy = (float[])lbm.Uy.Clone();
            r.Pressure = lbm.Rho.Select(x => (float)((x - 1) / 3)).ToArray();
            r.Vorticity = lbm.Vorticity();
            r.Solid = (bool[])lbm.Solid.Clone();
            if (r.Cd.Count > 0)
            {
                r.MeanCd = r.Cd.Average();
                r.MeanCl = r.Cl.Average();
                var sp = Spectral.AmplitudeSpectrum(r.Cl, 1.0 / 8);
                double f = sp.PeakFrequency(1e-5);   // cycles per lattice step
                r.Strouhal = f * h / u;
            }

            if (rePhys > reLat) r.Notes.Add($"Gerçek Re {rePhys:0} — çözünürlük için ağda Re {reLat:0} + Smagorinsky türbülans modeli kullanıldı.");
            r.Notes.Add("2B kesit akışı: sonsuz uzun profil varsayımı; Cd, ön yüz yüksekliğine göre.");
            return r;
        }

        private static Vec3 AxisVector(string axis) => (axis ?? "+X").ToUpperInvariant() switch
        {
            "-X" => new Vec3(-1, 0, 0),
            "+Y" or "Y" => Vec3.UnitY,
            "-Y" => new Vec3(0, -1, 0),
            _ => Vec3.UnitX
        };

        /// <summary>[render-olay-kalan] What the replay's histories hold, in bytes (near enough to keep them under a limit).</summary>
        private static double HistoryBytes(List<LiquidTrack> liquids, List<HeatFieldTrack> fields, List<CableTrack> cables, PressureTrack? pressure)
        {
            double b = 0;
            foreach (var l in liquids)
                foreach (var f in l.Frames) b += f.Q.Length * 2 + 56;
            foreach (var f in fields)
                foreach (var fr in f.Frames) b += fr.Length * 4 + 16;
            foreach (var c in cables)
                foreach (var p in c.Points) b += p.Length * 4 + 17;
            if (pressure != null)
                foreach (var fr in pressure.Frames) b += fr.Length * 64 + 16;
            return b;
        }

        /// <summary>Drops every second frame (the first and the last stay), with its time and what goes with it.</summary>
        private static void Thin<T>(List<double> times, List<T> frames, List<byte>? extra = null)
        {
            int n = Math.Min(times.Count, frames.Count);
            if (n < 3) return;
            var keep = Enumerable.Range(0, n).Where(k => k % 2 == 0 || k == n - 1).ToList();
            var t = keep.Select(k => times[k]).ToList();
            var f = keep.Select(k => frames[k]).ToList();
            var e = extra != null && extra.Count >= n ? keep.Select(k => extra[k]).ToList() : null;
            times.Clear();
            times.AddRange(t);
            frames.Clear();
            frames.AddRange(f);
            if (e != null)
            {
                extra!.Clear();
                extra.AddRange(e);
            }
        }
    }
}
