using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis
{
    /// <summary>How finely the offline run integrates (much finer than the real-time mode).</summary>
    public enum AccuracyPreset
    {
        /// <summary>Real-time settings (1 ms physics, analog 0.2 ms, rel. tol 1e-3) — for previews.</summary>
        Fast,

        /// <summary>0.5 ms physics, analog 0.1 ms, tol 5e-4.</summary>
        Standard,

        /// <summary>0.1 ms physics, 24 solver passes, analog 20 µs, tol 1e-4, no sleeping.</summary>
        Fine,

        /// <summary>50 µs physics, 32 passes, analog 10 µs, tol 1e-5.</summary>
        Reference,

        /// <summary>[hf-render] As fine as this world needs: run coarser first, and finer until it changes the result no more (AnalysisRun.Auto.cs).</summary>
        Auto
    }

    /// <summary>What the analysis computes in addition to the recorded time series.</summary>
    public enum AnalysisPreset
    {
        Stress,
        Thermal,
        Aero,
        Full,
        Custom
    }

    /// <summary>[analysis] Everything that defines an offline analysis run (saved with the results).</summary>
    public sealed class AnalysisSettings
    {
        public AnalysisPreset Preset { get; set; } = AnalysisPreset.Full;

        /// <summary>Simulated duration (s).</summary>
        public double Duration { get; set; } = 2.0;

        /// <summary>
        /// [kayit-buradan] The simulated time the record starts at (s): the run before it is stepped and not recorded, as a
        /// live run recorded from where it was when Record was pressed. The record covers [StartAt, StartAt + Duration].
        /// </summary>
        public double StartAt { get; set; }

        /// <summary>Recorded samples per second.</summary>
        public double OutputRate { get; set; } = 500;

        public AccuracyPreset Accuracy { get; set; } = AccuracyPreset.Fine;
        public int Seed { get; set; }

        /// <summary>[per-surec] The Unix time (s) the run starts at (<see cref="RobotTwin.CoreSim.Automation.RunnerOptions.Clock"/>): set when a render starts, one for all its runs.</summary>
        public double? Clock { get; set; }

        public bool Firmware { get; set; } = true;

        /// <summary>[replay] Inputs of a recorded live run (controller reports, serial, switches …), applied at their recorded times.</summary>
        public RobotTwin.CoreSim.Automation.InputJournal? Inputs { get; set; }

        public bool RecordBodies { get; set; } = true;

        /// <summary>
        /// [r-simulasyon] After an impact or a failure the next window (s) is stepped at the output step / <see cref="DenseFactor"/>
        /// and recorded at every sub-step in <see cref="AnalysisResult.Dense"/>, beside the channels' fixed rate; 0 = none.
        /// </summary>
        public double DenseWindow { get; set; } = 0.05;

        /// <summary>[r-simulasyon] How many sub-steps an output step has inside an event's window (1 = none).</summary>
        public int DenseFactor { get; set; } = 10;

        /// <summary>[r-simulasyon] How many cores the stress instants share (0 = all); the result is the same bit for bit whatever the count.</summary>
        public int Cores { get; set; }

        /// <summary>[r-simulasyon] Every so many simulated seconds the record so far is written to the checkpoint file (0 = never).</summary>
        public double CheckpointEvery { get; set; }

        public bool RecordJoints { get; set; } = true;
        public bool RecordCircuit { get; set; } = true;
        public bool RecordNodes { get; set; } = true;

        // ------------------------------------------------ structural
        public bool Stress { get; set; }

        /// <summary>World object ids to analyse (empty = every movable body).</summary>
        public List<string> StressObjects { get; set; } = new List<string>();

        /// <summary>"auto" (beams for slender links), "tet" or "beam".</summary>
        public string StressMethod { get; set; } = "auto";

        /// <summary>Element size (m); 0 = automatic from the target cell count.</summary>
        public double StressElementSize { get; set; }

        /// <summary>
        /// [oto-incelik] How many times finer than the world's own the run cuts its flexible bodies (those whose "flex.segments" says nothing) and the
        /// air over a liquid that steams. Automatic accuracy raises it with its step.
        /// </summary>
        public double Refine { get; set; } = 1;

        /// <summary>Target number of grid cells per part when the size is automatic (each → 6 tetrahedra).</summary>
        public int StressTargetCells { get; set; } = 1500;

        /// <summary>Number of time instants solved per part (half evenly spaced, half at load peaks).</summary>
        public int StressInstants { get; set; } = 12;

        // ------------------------------------------------ thermal
        public bool Thermal { get; set; }

        /// <summary>The boards and parts whose heat is given (empty = every one whose circuit makes some).</summary>
        public List<string> ThermalObjects { get; set; } = new List<string>();

        /// <summary>Grid cell size (m).</summary>
        public double ThermalCell { get; set; } = 0.002;

        /// <summary>The still air's convection coefficient (W/m²K); 0: each part's own, by its size, its warmth and the air.</summary>
        public double ConvectionH { get; set; }

        /// <summary>Extra time (s) held at the run's mean power after the recording, to approach steady state.</summary>
        public double ThermalExtend { get; set; }

        public int ThermalFrames { get; set; } = 40;

        /// <summary>[render-olay-kalan] The replay's histories: frames per second of the liquids (with their vapour and pressure), the heat fields and the cables, and how much memory they may take before every second frame goes.</summary>
        public double LiquidHz { get; set; } = 60;

        public double HeatHz { get; set; } = 60;
        public double CableHz { get; set; } = 60;
        public double HistoryMemoryMb { get; set; } = 1024;

        // ------------------------------------------------ aerodynamics
        public bool Aero { get; set; }
        public string? AeroObject { get; set; }

        /// <summary>Free-stream air speed relative to the body (m/s).</summary>
        public double AeroSpeed { get; set; } = 2.0;

        /// <summary>"+X", "-X", "+Y", "-Y", "+Z", "-Z": direction the body moves (air flows opposite).</summary>
        public string AeroAxis { get; set; } = "+X";

        public bool Aero3D { get; set; }

        /// <summary>
        /// [air] Wind-tunnel test instead of the real air: the assembly is held at its recorded pose at a few instants and
        /// air of <see cref="AeroSpeed"/> is blown at it from the chosen direction (air the world does not have).
        /// Off: the real air (the world's wind and the parts' own motion) solved over the whole recording.
        /// </summary>
        public bool AeroTunnel { get; set; }

        /// <summary>[air] Tunnel air direction: where it blows to, degrees from +X towards +Y (0 = +X, 90 = +Y).</summary>
        public double AeroDirectionDeg { get; set; }

        /// <summary>[air] Tunnel air elevation, degrees (+ = blowing upwards).</summary>
        public double AeroElevationDeg { get; set; }

        /// <summary>[air] The tunnel's air velocity (m/s, world).</summary>
        public Mechanics.Vec3 TunnelAir
        {
            get
            {
                double a = AeroDirectionDeg * Math.PI / 180, e = AeroElevationDeg * Math.PI / 180;
                return new Mechanics.Vec3(Math.Cos(e) * Math.Cos(a), Math.Cos(e) * Math.Sin(a), Math.Sin(e)) * AeroSpeed;
            }
        }

        /// <summary>
        /// Extra runs with every part's values drawn from its tolerance band (clones from their wider
        /// spread): the result keeps the min–max envelope of every channel, so a reading shows how far
        /// the real hardware may be from the model. 0 = off.
        /// </summary>
        public int UncertaintyRuns { get; set; }

        /// <summary>Re-solve each part's critical instant on a finer mesh and report how much the stress moved.</summary>
        public bool StressMeshCheck { get; set; }

        /// <summary>[modal] Also find each stressed part's lowest natural frequencies (FEM modal analysis) and list them in its notes.</summary>
        public bool StressModal { get; set; }

        /// <summary>
        /// [r-cesit] The reports asked for beyond the replay (Analysis/Reports/RenderReports: motion, joints, energy, power,
        /// spectrum, contacts, fatigue), by their kind's name. They are worked out from the recording, so they cost nothing
        /// during the run; the list says which result tabs the render shows.
        /// </summary>
        public List<string> Reports { get; set; } = new List<string>();

        /// <summary>[uncertainty] Repeat the run's start with half the physics step and say how much the result changes.</summary>
        public bool TimeStepCheck { get; set; }

        /// <summary>
        /// [order] Repeat the run's start with the mechanics stepped before the firmware and the circuit in each slice, and
        /// say how much the result changes (how much it owes to the coupled solvers' order).
        /// </summary>
        public bool OrderCheck { get; set; }

        /// <summary>Lattice cells across the body's frontal size.</summary>
        public int AeroResolution { get; set; } = 32;

        /// <summary>Simulated flow length in body lengths (how far the air travels past the body).</summary>
        public double AeroPasses { get; set; } = 30;

        /// <summary>Smagorinsky constant of the air's eddies finer than a cell; not given, each flow's own: 0.17 in a section (2D), whose fewer and larger eddies need it, and <see cref="Cfd.Lbm3D.Eddies"/> in 3D.</summary>
        public double? AeroSmagorinsky { get; set; }

        /// <summary>[hf-render] How finely the air is solved when the step was chosen for the world (the motion may need little, the air no less); null: as <see cref="Accuracy"/>.</summary>
        internal AccuracyPreset? AirAccuracy { get; set; }

        /// <summary>[hf-render] Each part that works hard is meshed finer where it works hardest, until its largest stress stands (Automatic accuracy).</summary>
        internal bool AutoMesh { get; set; }

        /// <summary>[per-gpu] Where the airflow runs: the GPU, the CPU, or (null) as the app's setting says.</summary>
        public Compute.ComputeDevice? Device { get; set; }

        /// <summary>
        /// [air-follow] The render's real air follows an assembly that travels far for its size and stays together (a box around
        /// it, going with it and solving the air as it meets it) instead of one fixed box over its whole path.
        /// </summary>
        public bool AeroFollow { get; set; } = true;

        public (double PhysicsStep, double MaxSubstep, int Iterations, double AnalogMaxStep, double RelTol, bool Sleep) AccuracyValues => Accuracy switch
        {
            AccuracyPreset.Fast => (1e-3, 5e-4, 16, 2e-4, 1e-3, true),
            AccuracyPreset.Standard => (5e-4, 2.5e-4, 20, 1e-4, 5e-4, false),
            AccuracyPreset.Reference => (5e-5, 5e-5, 32, 1e-5, 1e-5, false),
            _ => (1e-4, 1e-4, 24, 2e-5, 1e-4, false)
        };

        /// <summary>
        /// [liquid] Liquids in the analysis run: computed in full whatever it costs (no coarse step, no sleeping), more
        /// particles and pressure iterations the higher the accuracy. The live view uses 4000 particles and 4 iterations.
        /// </summary>
        public Sandbox.WorldPhysics.LiquidQuality LiquidQuality
        {
            get
            {
                var quality = LiquidOf;
                quality.AirCells = Refine;
                quality.Cores = Cores > 0 ? Cores : Math.Max(1, Environment.ProcessorCount - 2);   // [sivi-hiz] two are left to the window
                return quality;
            }
        }

        private Sandbox.WorldPhysics.LiquidQuality LiquidOf => Accuracy switch
        {
            // Incompressible to a stated accuracy (the pressure is iterated until no particle is compressed more than the
            // tolerance), with many times the live view's particles. (Water itself compresses by 0.005 % per bar.)
            // [hf-render] The liquid's step is its own, a fifth to a ninth of a particle's spacing at a metre a second. On Fast it was the
            // physics' 1 ms, and a glass of still water weighed 30 % more or less from step to step; on Fine the physics'
            // 0.1 ms, for three times the time of 0.2 and the same water within a tenth of a millimetre.
            AccuracyPreset.Fast => new Sandbox.WorldPhysics.LiquidQuality { Particles = 8000, Iterations = 6, MaxStep = 5e-4, Sleep = false, CompressionTolerance = 0.01 },
            AccuracyPreset.Standard => new Sandbox.WorldPhysics.LiquidQuality { Particles = 16000, Iterations = 8, MaxStep = 2.5e-4, Sleep = false, CompressionTolerance = 0.005 },
            AccuracyPreset.Reference => new Sandbox.WorldPhysics.LiquidQuality { Particles = 120000, Iterations = 12, MaxStep = 1e-4, Sleep = false, CompressionTolerance = 0.0005 },
            _ => new Sandbox.WorldPhysics.LiquidQuality { Particles = 40000, Iterations = 10, MaxStep = 2e-4, Sleep = false, CompressionTolerance = 0.002 }
        };

        public int SampleCount => Math.Max(1, (int)Math.Ceiling(Duration * OutputRate - 1e-9));

        /// <summary>Settings of one of the named presets ("Gerilme", "Isı", "Aerodinamik", "Tam analiz") for a world.</summary>
        public static AnalysisSettings ForPreset(AnalysisPreset preset, WorldDocument? world)
        {
            var s = new AnalysisSettings { Preset = preset };
            var movable = world?.Objects.Where(o => !o.IsStatic && o.Kind != WorldObjectKind.Board).ToList() ?? new List<WorldObject>();
            switch (preset)
            {
                case AnalysisPreset.Stress:
                    s.Stress = true;
                    s.Duration = 2;
                    s.OutputRate = 1000;
                    s.StressObjects = movable.Where(o => o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model).Select(o => o.Id).Take(4).ToList();
                    break;
                case AnalysisPreset.Thermal:
                    s.Thermal = true;
                    s.Duration = 10;
                    s.OutputRate = 100;
                    s.Accuracy = AccuracyPreset.Standard;
                    s.ThermalExtend = 120;
                    break;
                case AnalysisPreset.Aero:
                    s.Aero = true;
                    s.Duration = 1;
                    s.OutputRate = 200;
                    s.Accuracy = AccuracyPreset.Standard;
                    s.AeroObject = (movable.FirstOrDefault(o => o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model) ?? movable.FirstOrDefault())?.Id;
                    break;
                case AnalysisPreset.Full:
                    s.Stress = s.Thermal = s.Aero = true;
                    s.Duration = 3;
                    s.OutputRate = 1000;
                    s.ThermalExtend = 60;
                    s.StressObjects = movable.Where(o => o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model).Select(o => o.Id).Take(3).ToList();
                    s.AeroObject = (movable.FirstOrDefault(o => o.Kind == WorldObjectKind.Body || o.Kind == WorldObjectKind.Model) ?? movable.FirstOrDefault())?.Id;
                    break;
            }

            return s;
        }

        public static string PresetName(AnalysisPreset p) => p switch
        {
            AnalysisPreset.Stress => "Gerilme",
            AnalysisPreset.Thermal => "Isı",
            AnalysisPreset.Aero => "Aerodinamik",
            AnalysisPreset.Full => "Tam analiz",
            _ => "Özel"
        };

        public static string AccuracyName(AccuracyPreset a) => a switch
        {
            AccuracyPreset.Fast => "Hızlı (gerçek zaman ayarları)",
            AccuracyPreset.Standard => "Standart (0,5 ms)",
            AccuracyPreset.Fine => "Hassas (0,1 ms)",
            AccuracyPreset.Auto => "Otomatik",
            _ => "Referans (50 µs)"
        };

        public AnalysisSettings Clone()
        {
            var c = FromJson(ToJson());
            c.Inputs = Inputs;   // [replay] shared, read-only during a run
            c.AirAccuracy = AirAccuracy;
            c.AutoMesh = AutoMesh;
            return c;
        }

        public JsonObject ToJson()
        {
            static JsonArray Strs(IEnumerable<string> list) => new JsonArray(list.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
            return new JsonObject
            {
                ["preset"] = Preset.ToString(),
                ["duration"] = Duration,
                ["start_at"] = StartAt,
                ["output_rate"] = OutputRate,
                ["accuracy"] = Accuracy.ToString(),
                ["seed"] = Seed,
                ["clock"] = Clock,
                ["firmware"] = Firmware,
                ["record_bodies"] = RecordBodies,
                ["dense_window"] = DenseWindow,
                ["dense_factor"] = DenseFactor,
                ["cores"] = Cores,
                ["checkpoint_every"] = CheckpointEvery,
                ["record_joints"] = RecordJoints,
                ["record_circuit"] = RecordCircuit,
                ["record_nodes"] = RecordNodes,
                ["stress"] = Stress,
                ["stress_objects"] = Strs(StressObjects),
                ["stress_method"] = StressMethod,
                ["stress_element_size"] = StressElementSize,
                ["refine"] = Refine,
                ["stress_target_cells"] = StressTargetCells,
                ["stress_instants"] = StressInstants,
                ["thermal"] = Thermal,
                ["thermal_objects"] = Strs(ThermalObjects),
                ["thermal_cell"] = ThermalCell,
                ["still_air_h"] = ConvectionH,   // [render-isi] a new name: a file from before says 10, which no one chose
                ["thermal_extend"] = ThermalExtend,
                ["thermal_frames"] = ThermalFrames,
                ["liquid_hz"] = LiquidHz,
                ["heat_hz"] = HeatHz,
                ["cable_hz"] = CableHz,
                ["history_memory_mb"] = HistoryMemoryMb,
                ["aero"] = Aero,
                ["aero_object"] = AeroObject,
                ["aero_speed"] = AeroSpeed,
                ["aero_axis"] = AeroAxis,
                ["aero_3d"] = Aero3D,
                ["aero_tunnel"] = AeroTunnel,
                ["aero_dir"] = AeroDirectionDeg,
                ["aero_elev"] = AeroElevationDeg,
                ["aero_resolution"] = AeroResolution,
                ["aero_passes"] = AeroPasses,
                ["aero_smagorinsky"] = AeroSmagorinsky,
                ["aero_follow"] = AeroFollow,
                ["device"] = Device?.ToString().ToLowerInvariant(),
                ["uncertainty_runs"] = UncertaintyRuns,
                ["stress_mesh_check"] = StressMeshCheck,
                ["stress_modal"] = StressModal,
                ["time_step_check"] = TimeStepCheck,
                ["order_check"] = OrderCheck,
                ["reports"] = Strs(Reports)
            };
        }

        public static AnalysisSettings FromJson(JsonObject j)
        {
            double D(string k, double d) => j[k] is JsonValue v && v.TryGetValue(out double x) ? x : d;
            int I(string k, int d) => j[k] is JsonValue v && v.TryGetValue(out int x) ? x : d;
            bool B(string k, bool d) => j[k] is JsonValue v && v.TryGetValue(out bool x) ? x : d;
            string? S(string k) => j[k] is JsonValue v && v.TryGetValue(out string? x) ? x : null;
            List<string> L(string k) => j[k] is JsonArray a ? a.Select(n => n?.GetValue<string>() ?? string.Empty).Where(x => x.Length > 0).ToList() : new List<string>();
            var s = new AnalysisSettings
            {
                Preset = Enum.TryParse<AnalysisPreset>(S("preset"), out var p) ? p : AnalysisPreset.Custom,
                Duration = D("duration", 2),
                StartAt = Math.Max(0, D("start_at", 0)),
                OutputRate = D("output_rate", 500),
                Accuracy = Enum.TryParse<AccuracyPreset>(S("accuracy"), out var a) ? a : AccuracyPreset.Fine,
                Seed = I("seed", 0),
                Clock = j["clock"] is JsonValue && D("clock", -1) is var start && start >= 0 ? start : (double?)null,
                Firmware = B("firmware", true),
                RecordBodies = B("record_bodies", true),
                DenseWindow = D("dense_window", 0.05),
                DenseFactor = I("dense_factor", 10),
                Cores = I("cores", 0),
                CheckpointEvery = D("checkpoint_every", 0),
                RecordJoints = B("record_joints", true),
                RecordCircuit = B("record_circuit", true),
                RecordNodes = B("record_nodes", true),
                Stress = B("stress", false),
                StressObjects = L("stress_objects"),
                StressMethod = S("stress_method") ?? "auto",
                StressElementSize = D("stress_element_size", 0),
                Refine = D("refine", 1),
                StressTargetCells = I("stress_target_cells", 1500),
                StressInstants = I("stress_instants", 12),
                Thermal = B("thermal", false),
                ThermalObjects = L("thermal_objects"),
                ThermalCell = D("thermal_cell", 0.002),
                ConvectionH = D("still_air_h", 0),
                ThermalExtend = D("thermal_extend", 0),
                ThermalFrames = I("thermal_frames", 40),
                LiquidHz = D("liquid_hz", 60),
                HeatHz = D("heat_hz", 60),
                CableHz = D("cable_hz", 60),
                HistoryMemoryMb = D("history_memory_mb", 1024),
                Aero = B("aero", false),
                AeroObject = S("aero_object"),
                AeroSpeed = D("aero_speed", 2),
                AeroAxis = S("aero_axis") ?? "+X",
                Aero3D = B("aero_3d", false),
                AeroTunnel = B("aero_tunnel", false),
                AeroDirectionDeg = D("aero_dir", 0),
                AeroElevationDeg = D("aero_elev", 0),
                AeroResolution = I("aero_resolution", 32),
                AeroPasses = D("aero_passes", 30),
                AeroSmagorinsky = j["aero_smagorinsky"] is JsonValue ? D("aero_smagorinsky", 0.17) : (double?)null,
                AeroFollow = B("aero_follow", true),
                Device = Enum.TryParse<Compute.ComputeDevice>(S("device"), true, out var device) ? device : null,
                UncertaintyRuns = I("uncertainty_runs", 0),
                StressMeshCheck = B("stress_mesh_check", false),
                StressModal = B("stress_modal", false),
                Reports = L("reports"),
                TimeStepCheck = B("time_step_check", false),
                OrderCheck = B("order_check", false)
            };
            return s;
        }

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.###} s @ {2:0} Hz, {3}", PresetName(Preset), Duration, OutputRate, AccuracyName(Accuracy));
    }
}
