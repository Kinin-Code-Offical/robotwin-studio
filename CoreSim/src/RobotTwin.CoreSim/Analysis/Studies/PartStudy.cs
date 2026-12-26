using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Analysis.Geometry;
using RobotTwin.CoreSim.Analysis.Jobs;
using RobotTwin.CoreSim.Analysis.Numerics;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Analysis.Studies
{
    /// <summary>
    /// [part-study] Faces of the part that are held: every node on them stays where it is along the axes held (all three a
    /// fixed geometry; [fem-sinir-kosullari] one or two a roller, the faces sliding the other ways).
    /// </summary>
    public sealed class StudyFixture
    {
        /// <summary>The part mesh's face indices.</summary>
        public List<int> Faces { get; set; } = new List<int>();

        /// <summary>[analiz-yuzey] Where those faces are on the part, so they are found again when it changes (Modeling/PickedSurface.cs).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public PickedSurface? Surface { get; set; }

        public bool X { get; set; } = true;

        public bool Y { get; set; } = true;

        public bool Z { get; set; } = true;

        /// <summary>Holds every way (a fixed geometry).</summary>
        public bool HoldsAll => X && Y && Z;

        /// <summary>[fem-yer-degistirme] How far it takes the faces along the axes it holds (mm): 0 where they were.</summary>
        public double MoveX { get; set; }

        public double MoveY { get; set; }

        public double MoveZ { get; set; }

        /// <summary>[fem-yer-degistirme] Added to take the faces somewhere: it stays one at 0 mm and along another axis.</summary>
        public bool Displaces { get; set; }

        /// <summary>[fem-yer-degistirme] Another set of axes held; what it took the faces goes to the new ones when none of the old is left.</summary>
        public void Hold(bool x, bool y, bool z)
        {
            double was = X && MoveX != 0 ? MoveX : Y && MoveY != 0 ? MoveY : Z ? MoveZ : 0;
            (X, Y, Z) = (x, y, z);
            (MoveX, MoveY, MoveZ) = (x ? MoveX : 0, y ? MoveY : 0, z ? MoveZ : 0);
            if (Moves) return;
            if (x) MoveX = was;
            else if (y) MoveY = was;
            else if (z) MoveZ = was;
        }

        /// <summary>[fem-yer-degistirme] Whether it takes them anywhere.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool Moves => X && MoveX != 0 || Y && MoveY != 0 || Z && MoveZ != 0;
    }

    /// <summary>
    /// [fem-sinir-kosullari] Faces resting on an elastic support: a spring under each square millimetre (a rubber pad, the
    /// ground, a soft joint), every way or along one axis.
    /// </summary>
    public sealed class StudySupport
    {
        public List<int> Faces { get; set; } = new List<int>();

        /// <summary>[analiz-yuzey] Where those faces are on the part, so they are found again when it changes (Modeling/PickedSurface.cs).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public PickedSurface? Surface { get; set; }

        /// <summary>The support's modulus (N/mm³: newtons per millimetre of give, per square millimetre).</summary>
        public double Stiffness { get; set; } = 1;

        /// <summary>"" every way, or "x", "y", "z": along that axis only.</summary>
        public string Axis { get; set; } = string.Empty;
    }

    /// <summary>[fem-sinir-kosullari] Faces held at a temperature (°C); the part conducts between them, its other faces insulated.</summary>
    public sealed class StudyTemperature
    {
        public List<int> Faces { get; set; } = new List<int>();

        /// <summary>[analiz-yuzey] Where those faces are on the part, so they are found again when it changes (Modeling/PickedSurface.cs).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public PickedSurface? Surface { get; set; }

        public double Celsius { get; set; } = 60;
    }

    /// <summary>
    /// [part-study] A linear static study of one part, set up as structural tools set one up: the material, the fixed faces,
    /// the loads (forces, pressures, gravity), the mesh's element size; saved with the part so it can be run again after a
    /// change. Face indices refer to the part's polygon mesh as it is when the study is defined.
    /// </summary>
    public sealed class PartStudy
    {
        public string Name { get; set; } = "Statik 1";

        /// <summary>The part (its object in the model) the study is on.</summary>
        public string ObjectId { get; set; } = string.Empty;

        /// <summary>A material name <see cref="StructuralMaterial.For"/> knows.</summary>
        public string Material { get; set; } = "PLA";

        /// <summary>[katman-calisma] How much of the part is solid, a print's walls and its infill together (<see cref="Of"/>): the part's, not kept with the study.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public double Solidity { get; set; } = 1;

        /// <summary>[katman-calisma] The planes the part comes apart along, in the axes it is solved in; null: as strong every way.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public WeakPlanes? Weak { get; set; }

        /// <summary>What the part is solved as.</summary>
        internal StructuralMaterial Stuff => StructuralMaterial.For(Material).Filled(Solidity);

        /// <summary>
        /// [katman-calisma] The study takes its part's infill and the way of its layers or its grain (<see cref="ModelObject.Grain"/>, its own axes; else by its
        /// sides). <paramref name="turned"/> takes the part's axes to those the study is solved in.
        /// </summary>
        public void Of(ModelObject part, Func<Vec3, Vec3>? turned = null)
        {
            var m = StructuralMaterial.For(Material);
            Solidity = MechatronicSystem.IsPrinted(Material) && part.Infill < 1 ? MaterialDensity.Printed(1, part.Infill) : 1;
            Weak = PartGrain.AxisOf(part, m.Grain) is { } axis ? WeakPlanes.Of(m, turned == null ? axis : turned(axis)) : null;
        }

        public List<StudyFixture> Fixtures { get; set; } = new List<StudyFixture>();

        public List<StudyLoad> Loads { get; set; } = new List<StudyLoad>();

        /// <summary>[fem-sinir-kosullari] Faces on elastic supports.</summary>
        public List<StudySupport> Supports { get; set; } = new List<StudySupport>();

        /// <summary>[fem-sinir-kosullari] Faces held at temperatures: the part's steady temperature field and its thermal stress.</summary>
        public List<StudyTemperature> Temperatures { get; set; } = new List<StudyTemperature>();

        /// <summary>[fem-sinir-kosullari] The temperature the part is free of stress at (°C).</summary>
        public double StressFreeTemperature { get; set; } = 20;

        /// <summary>The part's own weight (9.81 m/s² along −Z).</summary>
        public bool Gravity { get; set; }

        /// <summary>
        /// [fem-yukler] A static study's loads told into cases (<see cref="StudyLoad.Case"/>), each combination of them solved
        /// (<see cref="Combinations"/>; none: each case on its own) and the worst one shown. Off: every load acts at once.
        /// </summary>
        public bool LoadCases { get; set; }

        /// <summary>[fem-yukler] The case the part's own weight belongs to.</summary>
        public string GravityCase { get; set; } = "1";

        /// <summary>[fem-yukler] The factored combinations of the load cases.</summary>
        public List<StudyCombination> Combinations { get; set; } = new List<StudyCombination>();

        /// <summary>[fem-yukler] A static study also says how far its loads can go before the part yields: all together and each alone (<see cref="PartStudyResult.Limits"/>).</summary>
        public bool LoadLimits { get; set; }

        /// <summary>[fem-yukler] The load cases the loads (and the part's weight) are told into, in their first order.</summary>
        public List<string> Cases()
        {
            var list = Loads.Select(l => l.Case).ToList();
            if (Gravity) list.Add(GravityCase);
            return list.Distinct().ToList();
        }

        /// <summary>[fem-yukler] The moments of the load taken from a simulation (none without one).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlyList<StudyWorldMoment> Moments => (IReadOnlyList<StudyWorldMoment>?)Loads.FirstOrDefault(l => l.FromWorld != null)?.FromWorld!.Used ?? Array.Empty<StudyWorldMoment>();

        /// <summary>
        /// [fem-yukler] Nothing holds the part and nothing has to: its loads come from a simulation, where they balance with its
        /// weight and its inertia, or are bolts alone, which clamp it and push it nowhere. What they leave is taken by an even acceleration of the whole part (inertia relief).
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool Free => (Loads.Any(l => l.FromWorld is { Held: false }) || !Gravity && Loads.Count > 0 && Loads.All(l => l.Kind == StudyLoad.Bolt)) && !Fixtures.Any(f => f.Faces.Count > 0 && (f.X || f.Y || f.Z)) && !Supports.Any(u => u.Faces.Count > 0);

        /// <summary>Element size (mm); 0: chosen from the part's size.</summary>
        public double ElementSize { get; set; }

        /// <summary>Re-solve on two coarser meshes and report the mesh's convergence (GCI).</summary>
        public bool MeshCheck { get; set; }

        /// <summary>[fem-buyuk] A static study's large displacements: its rotations followed (total Lagrangian), its stress the deformed part's (Cauchy).</summary>
        public bool LargeDisplacement { get; set; }

        /// <summary>
        /// [d5-6] What is asked: <see cref="Static"/> (the loads held still), <see cref="Frequency"/> (the loads swinging, at
        /// each frequency up past the part's modes: how far it moves) or <see cref="Transient"/> (the loads put on at once or
        /// as a knock: how it moves over time); [fem-burkulma] <see cref="Buckling"/> (the loads grown until the part
        /// buckles: by what factor, in what shape); [fem-plastik] <see cref="Plastic"/> (the loads put on past the yield and
        /// taken off: the stress under them, the shape and the stress it keeps); [sunme] <see cref="Creep"/> (the loads held for
        /// hours: how the part creeps and its stresses relax, by <see cref="CreepLaw"/>).
        /// </summary>
        public string Kind { get; set; } = Static;

        public const string Static = "static", Frequency = "frequency", Transient = "transient", Buckling = "buckling", Plastic = "plastic", Creep = "creep";

        /// <summary>
        /// [yorulma-omur] The part shaken at its held faces by a random base acceleration (<see cref="Random"/>): the RMS stress
        /// and the fatigue life at every node (<see cref="RandomVibration"/>). The study's loads are not used.
        /// </summary>
        public const string RandomVibration = "random_vibration";

        /// <summary>
        /// [kirilma-mekanigi] A crack in the part under the study's loads (<see cref="CrackSetup"/>): K_I, K_II, K_III and J at
        /// its front, the safety against K_IC, and with cycles its growth to failure (<see cref="PartCrack"/>).
        /// </summary>
        public const string Crack = "crack";

        /// <summary>[topoloji] The part's own mesh optimised for the least compliance under the loads, at <see cref="VolumeFraction"/>.</summary>
        public const string Topology = "topology";

        /// <summary>[topoloji] The share of the part's volume a topology study keeps (0.05–0.95).</summary>
        public double VolumeFraction { get; set; } = 0.4;

        /// <summary>[topoloji] Faces a topology study keeps solid (besides the fixed and loaded ones).</summary>
        public List<int> KeepFaces { get; set; } = new List<int>();

        /// <summary>[analiz-yuzey] Where those faces are on the part, so they are found again when it changes (Modeling/PickedSurface.cs).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public PickedSurface? KeepSurface { get; set; }

        /// <summary>[sunme] A creep study's law, temperature and time; null: none given, and a creep study does not run.</summary>
        public StudyCreep? CreepLaw { get; set; }

        /// <summary>[yorulma-omur] A random vibration study's shaking: its PSD, axis and modes (<see cref="RandomVibration"/>).</summary>
        public StudyRandom? Random { get; set; }

        /// <summary>[kirilma-mekanigi] A crack study's crack, toughness and cycles (<see cref="Crack"/>).</summary>
        public StudyCrack? CrackSetup { get; set; }

        /// <summary>[d5-6] The damping ratio ζ of every mode (a metal part 0.01–0.02, a plastic one 0.03–0.05).</summary>
        public double Damping { get; set; } = 0.02;

        /// <summary>[d5-6] A transient's load: "step" (put on at once and held) or "pulse" (a half sine, a knock).</summary>
        public string Pulse { get; set; } = "step";

        /// <summary>[d5-6] A knock's length (ms).</summary>
        public double PulseMs { get; set; } = 2;

        /// <summary>[analiz-yuzey] Every list of picked faces of the study through <paramref name="follow"/> (the numbers, what is kept beside them → what to keep).</summary>
        internal void Follow(Func<List<int>, PickedSurface?, PickedSurface?> follow)
        {
            foreach (var f in Fixtures) f.Surface = follow(f.Faces, f.Surface);
            foreach (var u in Supports) u.Surface = follow(u.Faces, u.Surface);
            foreach (var t in Temperatures) t.Surface = follow(t.Faces, t.Surface);
            foreach (var l in Loads) l.Surface = follow(l.Faces, l.Surface);
            KeepSurface = follow(KeepFaces, KeepSurface);
        }

        /// <summary>[analiz-yuzey] What of the study was on a surface that is not on the part any more, each to be picked again.</summary>
        public List<Told> LostSurfaces()
        {
            var lost = new List<Told>();
            void Each(IEnumerable<PickedSurface?> kept, string turkish, string english)
            {
                int k = 0;
                foreach (var s in kept)
                {
                    k++;
                    if (s is { Lost: > 0 }) lost.Add(new Told(string.Format(CultureInfo.InvariantCulture, turkish + " yüzeyi parçada bulunamadı: yeniden seçin.", k), string.Format(CultureInfo.InvariantCulture, english + " lost its surface on the part: pick it again.", k)));
                }
            }

            Each(Fixtures.Select(f => f.Surface), "{0}. sabitlemenin", "Fixture {0} has");
            Each(Supports.Select(u => u.Surface), "{0}. esnek mesnedin", "Elastic support {0} has");
            Each(Temperatures.Select(t => t.Surface), "{0}. sıcaklığın", "Temperature {0} has");
            Each(Loads.Select(l => l.Surface), "{0}. yükün", "Load {0} has");
            Each(new[] { KeepSurface }, "Korunan yüzlerin", "What is kept solid has");
            return lost;
        }

        public PartStudy Clone() => new PartStudy
        {
            Name = Name, ObjectId = ObjectId, Material = Material, Solidity = Solidity, Weak = Weak, Gravity = Gravity, ElementSize = ElementSize, MeshCheck = MeshCheck, LargeDisplacement = LargeDisplacement,
            Kind = Kind, Damping = Damping, Pulse = Pulse, PulseMs = PulseMs, StressFreeTemperature = StressFreeTemperature, CreepLaw = CreepLaw?.Clone(), Random = Random?.Clone(), CrackSetup = CrackSetup?.Clone(),
            VolumeFraction = VolumeFraction, KeepFaces = KeepFaces.ToList(), KeepSurface = KeepSurface?.Clone(),
            Fixtures = Fixtures.Select(f => new StudyFixture { Faces = f.Faces.ToList(), Surface = f.Surface?.Clone(), X = f.X, Y = f.Y, Z = f.Z, MoveX = f.MoveX, MoveY = f.MoveY, MoveZ = f.MoveZ, Displaces = f.Displaces }).ToList(),
            Loads = Loads.Select(l => l.Clone()).ToList(),
            LoadLimits = LoadLimits, LoadCases = LoadCases, GravityCase = GravityCase, Combinations = Combinations.Select(c => c.Clone()).ToList(),
            Supports = Supports.Select(u => new StudySupport { Faces = u.Faces.ToList(), Surface = u.Surface?.Clone(), Stiffness = u.Stiffness, Axis = u.Axis }).ToList(),
            Temperatures = Temperatures.Select(t => new StudyTemperature { Faces = t.Faces.ToList(), Surface = t.Surface?.Clone(), Celsius = t.Celsius }).ToList(),
        };
    }

    /// <summary>[part-study] What a study is missing before it can be solved (Fusion's pre-check); empty when it is ready.</summary>
    public sealed class StudyCheck
    {
        public List<string> Errors { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public bool Ready => Errors.Count == 0;
    }

    /// <summary>[part-study] The solver on a case with a known answer: its tip deflection beside beam theory's (m).</summary>
    public sealed class StudyReference
    {
        public double Fem { get; set; }

        public double Theory { get; set; }

        /// <summary>The relative difference, FEM against theory.</summary>
        public double Deviation => Theory > 0 ? Fem / Theory - 1 : double.NaN;
    }

    /// <summary>[part-study] A solved study: the mesh and its fields, the extremes, and how far to trust them.</summary>
    public sealed class PartStudyResult
    {
        /// <summary>[d5-6] The study's kind (<see cref="PartStudy.Kind"/>).</summary>
        public string Kind { get; set; } = PartStudy.Static;

        /// <summary>
        /// [fem-yorulma] The life map: each node's cycles to failure when the loads are repeated from nothing to their peak
        /// (Goodman's mean-stress line) or reversed (± peak); ∞ under a steel's endurance limit.
        /// </summary>
        public double[] LifePulsating { get; set; } = Array.Empty<double>();

        public double[] LifeReversed { get; set; } = Array.Empty<double>();

        /// <summary>[fem-yer-degistirme] The force (N) each of the study's fixtures puts on the part, in their order: what holds it, and what takes a face somewhere (a small-displacement static study without load cases; else empty).</summary>
        public List<Vec3> Holds { get; set; } = new List<Vec3>();

        /// <summary>[fem-yer-degistirme] Each displacement given ("Z -0.2", mm) and the force it takes (N).</summary>
        public List<(string Ways, double Newtons)> Displaced { get; } = new List<(string, double)>();

        /// <summary>
        /// [fem-plastik] A plastic study's answer once the loads are taken off: the displacement it keeps (3 a node, m), the
        /// residual von Mises stress (Pa) and the equivalent plastic strain at each node; empty for the other kinds.
        /// </summary>
        public double[] PermanentDisplacement { get; set; } = Array.Empty<double>();

        public double[] ResidualVonMises { get; set; } = Array.Empty<double>();

        public double[] PlasticStrain { get; set; } = Array.Empty<double>();

        public double MaxPlasticStrain { get; set; }

        public double MaxPermanentDisplacement { get; set; }

        public double MaxResidualVonMises { get; set; }

        public double PermanentAt(int node) => Math.Sqrt(PermanentDisplacement[3 * node] * PermanentDisplacement[3 * node] + PermanentDisplacement[3 * node + 1] * PermanentDisplacement[3 * node + 1] + PermanentDisplacement[3 * node + 2] * PermanentDisplacement[3 * node + 2]);

        /// <summary>[fem-burkulma] A buckling study's load factors, lowest first (the loads times one of them buckle the part).</summary>
        public double[] BucklingFactors { get; set; } = Array.Empty<double>();

        /// <summary>[fem-burkulma] The lowest factor's buckling shape (3 components a node, the largest node's length 1).</summary>
        public double[] BucklingShape { get; set; } = Array.Empty<double>();

        /// <summary>[d5-6] The part's lowest natural frequencies where it is held (Hz); empty for a static study.</summary>
        public double[] Modes { get; set; } = Array.Empty<double>();

        /// <summary>[fem-mod-gorunumu] Each mode's shape (3 components a node, mass-normalised), as <see cref="Modes"/>.</summary>
        public List<float[]> ModeShapes { get; set; } = new List<float[]>();

        /// <summary>
        /// [fem-mod-gorunumu] Each mode's effective mass along X, Y and Z as a share of the part's mass (3 a mode): Γ² with
        /// Γ = φᵀ·M·r, r a unit shift that way. Their sums say how much of the loads' response the modes found carry.
        /// </summary>
        public double[] ModeMass { get; set; } = Array.Empty<double>();

        /// <summary>[fem-mod-gorunumu] A mode's effective-mass share along an axis (0 X, 1 Y, 2 Z).</summary>
        public double ModeMassShare(int mode, int axis) => 3 * mode + axis < ModeMass.Length ? ModeMass[3 * mode + axis] : 0;

        /// <summary>[d5-6] The point a dynamic study follows: the node the loads held still move most, and along which axis (0 x, 1 y, 2 z).</summary>
        public int WatchNode { get; set; } = -1;

        public int WatchAxis { get; set; }

        /// <summary>[d5-6] The followed point's displacement under the loads held still (m, signed).</summary>
        public double WatchStatic { get; set; }

        /// <summary>[d5-6] Frequency response: the frequencies (Hz) and the followed point's amplitude at each (m).</summary>
        public double[] ResponseHz { get; set; } = Array.Empty<double>();

        public double[] ResponseAmplitude { get; set; } = Array.Empty<double>();

        /// <summary>[d5-6] Transient: the times (s) and the followed point's displacement (m, signed).</summary>
        public double[] TransientTime { get; set; } = Array.Empty<double>();

        public double[] TransientDisplacement { get; set; } = Array.Empty<double>();

        /// <summary>[d5-6] The largest response over the loads held still (the dynamic amplification), where (Hz) or when (s).</summary>
        public double Amplification { get; set; } = double.NaN;

        public double PeakAt { get; set; } = double.NaN;

        /// <summary>
        /// [sunme] A creep study's moments (s), t = 0 (the elastic answer) first, then spaced evenly in log time up to the
        /// study's duration (or where it stopped); empty for the other kinds.
        /// </summary>
        public double[] CreepTimes { get; set; } = Array.Empty<double>();

        /// <summary>[sunme] At each of <see cref="CreepTimes"/>: the displacement (3 a node, m).</summary>
        public List<double[]> CreepDisplacement { get; set; } = new List<double[]>();

        /// <summary>[sunme] At each of <see cref="CreepTimes"/>: the von Mises stress as it relaxed (a node, Pa).</summary>
        public List<double[]> CreepVonMises { get; set; } = new List<double[]>();

        /// <summary>[sunme] At each of <see cref="CreepTimes"/>: the equivalent creep strain (a node, the mean of its elements').</summary>
        public List<double[]> CreepStrain { get; set; } = new List<double[]>();

        /// <summary>[sunme] The largest equivalent creep strain at the end.</summary>
        public double MaxCreepStrain { get; set; }

        /// <summary>
        /// [yorulma-omur] A random vibration study's answer at every node: the RMS von Mises stress (Pa, 1σ; Preumont's
        /// equivalent) and the fatigue life by Dirlik on the material's S-N line (h; ∞ where the stress does no damage). The
        /// modes used are <see cref="Modes"/>, each one's share of the mass moving along the axis <see cref="MassShares"/>.
        /// </summary>
        public double[] RmsStress { get; set; } = Array.Empty<double>();

        public double[] LifeHours { get; set; } = Array.Empty<double>();

        public double[] MassShares { get; set; } = Array.Empty<double>();

        /// <summary>[yorulma-omur] The input's RMS acceleration (g).</summary>
        public double Grms { get; set; }

        /// <summary>[yorulma-omur] The node with the shortest life and the one with the highest RMS stress.</summary>
        public int WorstNode { get; set; } = -1;

        public int HighestNode { get; set; } = -1;

        /// <summary>
        /// [kirilma-mekanigi] A crack study's answer at the front (Pa√m; J in J/m²), K_eq = √(K_I² + K_II² + K_III²/(1 − ν)),
        /// the toughness used (NaN: none) and its safety K_IC/K_eq. The mesh, <see cref="VonMises"/> and
        /// <see cref="Displacement"/> are the cracked part's.
        /// </summary>
        public double KI { get; set; } = double.NaN;

        public double KII { get; set; } = double.NaN;
        public double KIII { get; set; } = double.NaN;
        public double KEquivalent { get; set; } = double.NaN;
        public double J { get; set; } = double.NaN;
        public double Toughness { get; set; } = double.NaN;
        public double CrackSafety { get; set; } = double.NaN;
        public double CrackFrontMm { get; set; }

        /// <summary>[kirilma-mekanigi-2] A surface crack's K_I (Pa√m) along its front at each parametric angle (°; 90 the deepest).</summary>
        public double[] CrackFrontPhi { get; set; } = Array.Empty<double>();

        public double[] CrackFrontK { get; set; } = Array.Empty<double>();

        /// <summary>[kirilma-mekanigi] K_eq (Pa√m, at the loads) against the crack's length (mm): its first length, then deeper.</summary>
        public double[] CrackCurveMm { get; set; } = Array.Empty<double>();

        public double[] CrackCurveK { get; set; } = Array.Empty<double>();

        /// <summary>[kirilma-mekanigi] With cycles: the length (mm) after each number of cycles, the cycles to failure (∞ under the threshold) and the critical length (mm).</summary>
        public double[] GrowthCycles { get; set; } = Array.Empty<double>();

        public double[] GrowthMm { get; set; } = Array.Empty<double>();
        public double CyclesToFailure { get; set; } = double.NaN;
        public double CriticalLengthMm { get; set; } = double.NaN;

        /// <summary>[sunme] How far a node has moved at a moment (index into <see cref="CreepTimes"/>, m).</summary>
        public double CreepDisplacementAt(int frame, int node)
        {
            var u = CreepDisplacement[frame];
            return Math.Sqrt(u[3 * node] * u[3 * node] + u[3 * node + 1] * u[3 * node + 1] + u[3 * node + 2] * u[3 * node + 2]);
        }

        /// <summary>[sunme] A node's displacement (m) at each of <see cref="CreepTimes"/>: the node–time curve.</summary>
        public double[] DisplacementHistory(int node) => Enumerable.Range(0, CreepDisplacement.Count).Select(k => CreepDisplacementAt(k, node)).ToArray();

        /// <summary>[sunme] A node's von Mises stress (Pa) at each of <see cref="CreepTimes"/>.</summary>
        public double[] StressHistory(int node) => CreepVonMises.Select(v => v[node]).ToArray();

        /// <summary>[sunme] A node's equivalent creep strain at each of <see cref="CreepTimes"/>.</summary>
        public double[] CreepStrainHistory(int node) => CreepStrain.Select(v => v[node]).ToArray();

        public string Material { get; set; } = string.Empty;
        public double Yield { get; set; }

        /// <summary>The mesh's nodes (metres, the part's frame), its boundary triangles (6 nodes each, as <see cref="TetMesh.Surface"/>).</summary>
        public Vec3[] Nodes { get; set; } = Array.Empty<Vec3>();

        public int[] Surface { get; set; } = Array.Empty<int>();
        public int Elements { get; set; }
        public double ElementSize { get; set; }

        /// <summary>Nodal von Mises stress (Pa) and displacement (3 per node, m).</summary>
        public double[] VonMises { get; set; } = Array.Empty<double>();

        public double[] Displacement { get; set; } = Array.Empty<double>();
        public double MaxVonMises { get; set; }

        /// <summary>The 98th percentile of the nodal stress: the peak away from the singular spots under point loads and sharp corners.</summary>
        public double P98 { get; set; }

        public double MaxDisplacement { get; set; }
        public double MinSafetyFactor { get; set; }
        public double TotalLoad { get; set; }

        /// <summary>
        /// [katman-calisma] Of a part with layers or a grain: the largest share of what they bear (1: they part; 0: none solved for), whether that comes before
        /// its yield, whether they are layers, and each node's share of what it bears, of the two the nearer.
        /// </summary>
        public double Split { get; set; }

        public bool SplitsFirst => Split > 0 && Split * MinSafetyFactor > 1 - 1e-9;

        public bool Layered { get; set; }

        /// <summary>[gevrek-olcut] It breaks without flowing: <see cref="Split"/> is the share of what it bears, pulled and pressed (<see cref="Mechanics.BrittleStrength"/>).</summary>
        public bool Brittle { get; set; }

        public double[] Used { get; set; } = Array.Empty<double>();

        /// <summary>
        /// [fem-yukler] Where the limits were asked for (<see cref="PartStudy.LoadLimits"/>): the factor on every load together that
        /// brings the lowest safety factor to 1 (NaN: not asked), and each load's on its own with the others as they are. With
        /// load cases, of the worst combination, its factors counted in.
        /// </summary>
        public double LimitFactor { get; set; } = double.NaN;

        public List<StudyLimit> Limits { get; set; } = new List<StudyLimit>();

        /// <summary>[fem-yukler] A study with load cases: its answer to each combination; the result's own fields are the one shown's (<see cref="Show"/>).</summary>
        public List<StudyCaseResult> Cases { get; set; } = new List<StudyCaseResult>();

        /// <summary>[fem-yukler] The combination with the highest stress, and the one shown.</summary>
        public int WorstCase { get; set; } = -1;

        public int ShownCase { get; private set; } = -1;

        /// <summary>[fem-yukler] Puts a combination's answer in the result's own fields.</summary>
        public void Show(int index)
        {
            if (index < 0 || index >= Cases.Count) return;
            var c = Cases[index];
            ShownCase = index;
            (VonMises, Displacement, LifePulsating, LifeReversed) = (c.VonMises, c.Displacement, c.LifePulsating, c.LifeReversed);
            (MaxVonMises, P98, MaxDisplacement, MinSafetyFactor, TotalLoad) = (c.MaxVonMises, c.P98, c.MaxDisplacement, c.MinSafetyFactor, c.TotalLoad);
            (Split, Used) = (c.Split, c.Used);
        }

        /// <summary>[fem-yukler] What each of the study's loads put on the part, in their order (the totals of its nodal forces).</summary>
        public List<StudyApplied> Applied { get; set; } = new List<StudyApplied>();

        public int FixedNodes { get; set; }
        public int LoadedNodes { get; set; }
        public int Iterations { get; set; }
        public double Residual { get; set; }

        /// <summary>[fem-ag-iyilestirme] Each node's mesh quality (its worst element's scaled Jacobian or Jacobian ratio; 1 regular, under 0.1 poor).</summary>
        public double[] NodeQuality { get; set; } = Array.Empty<double>();

        /// <summary>[topoloji] A topology study's density at each node (0 empty – 1 solid) and at each element; empty otherwise.</summary>
        public double[] Density { get; set; } = Array.Empty<double>();

        public double[] ElementDensity { get; set; } = Array.Empty<double>();

        /// <summary>[topoloji] The compliance at each iteration (J).</summary>
        public double[] Compliance { get; set; } = Array.Empty<double>();

        /// <summary>[topoloji] The share of the volume the densities fill.</summary>
        public double TopologyVolume { get; set; }

        /// <summary>[topoloji] The part the densities leave (mm): to add as a part of its own; null for other studies.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public PolyMesh? TopologyPart { get; set; }

        /// <summary>[fem-sinir-kosullari] Each node's temperature (°C) when faces are held at temperatures; empty otherwise.</summary>
        public double[] Temperature { get; set; } = Array.Empty<double>();

        /// <summary>The fine mesh's convergence index (fraction); NaN when the mesh was not checked.</summary>
        public double MeshGci { get; set; } = double.NaN;

        /// <summary>The value the representative stress tends to as the mesh is refined; NaN when not checked.</summary>
        public double MeshExtrapolated { get; set; } = double.NaN;

        public List<string> Notes { get; } = new List<string>();

        /// <summary>What the model assumes (said beside the results, as the reliability summary).</summary>
        public List<string> Assumptions { get; } = new List<string>();

        public double DisplacementAt(int node) => Math.Sqrt(Displacement[3 * node] * Displacement[3 * node] + Displacement[3 * node + 1] * Displacement[3 * node + 1] + Displacement[3 * node + 2] * Displacement[3 * node + 2]);
    }

    /// <summary>
    /// [part-study] Runs a <see cref="PartStudy"/> with the app's own FEM: the part's mesh (mm) as a solid, quadratic
    /// tetrahedra (T10) of the chosen size, the fixed faces' nodes held, each force spread over its faces' nodes, each
    /// pressure as the faces' area times the pressure along their inward normals, gravity as a body force; a conjugate
    /// gradient solve; von Mises, displacement and the safety factor against the material's yield.
    /// </summary>
    /// <summary>[d5-6] A study ready for dynamic analysis (<see cref="PartStudyRunner.Dynamics"/>).</summary>
    public sealed class PartDynamics
    {
        internal PartDynamics(ElasticModel model, TetMesh mesh, double[] force, double[] stat, ModalResult modes, int loadedNodes, FemLoadCase loads)
        {
            Model = model;
            Mesh = mesh;
            Force = force;
            Static = stat;
            Modes = modes;
            LoadedNodes = loadedNodes;
            _loads = loads;
        }

        private readonly FemLoadCase _loads;

        /// <summary>
        /// [fem-yukler] The motion from rest with each of the study's loads along its own course (<paramref name="course"/>: the
        /// load's place in the study → seconds → factor; −1 for what is not one of them, the part's weight). The part answers
        /// linearly, so the loads of one course go together and the answers add up.
        /// </summary>
        public TransientResult Transient(Func<int, Func<double, double>> course, double duration, double step, double damping, int[] dofs, CancellationToken cancel = default)
        {
            var groups = new List<(Func<double, double> Course, FemLoadCase Loads)>();
            void Put(Func<double, double> c, FemLoadCase one)
            {
                int g = groups.FindIndex(x => ReferenceEquals(x.Course, c));
                if (g < 0)
                {
                    groups.Add((c, new FemLoadCase { InertiaRelief = false }));
                    g = groups.Count - 1;
                }

                groups[g].Loads.Include(one);
            }

            for (int k = 0; k < _loads.Parts.Count; k++) Put(course(k), _loads.Parts[k]);
            var weight = _loads.Gravity - _loads.Parts.Aggregate(Vec3.Zero, (v, p) => v + p.Gravity);
            if (weight.Length > 1e-12) Put(course(-1), new FemLoadCase { InertiaRelief = false, Gravity = weight });
            TransientResult? sum = null;
            foreach (var (c, loads) in groups)
            {
                var force = Model.LoadVector(loads, out _, out _);
                var one = Model.Transient(Modes, force, c, duration, step, damping, dofs, Model.Solve(loads, cancel).Displacement);
                if (sum == null)
                {
                    sum = one;
                    continue;
                }

                for (int d = 0; d < dofs.Length; d++)
                {
                    sum.Static[d] += one.Static[d];
                    for (int s = 0; s < sum.Steps; s++) sum.Displacement[s, d] += one.Displacement[s, d];
                }
            }

            return sum ?? throw new InvalidOperationException("Yük yok: bir kuvvet, basınç ya da yerçekimi ekleyin.");
        }

        public ElasticModel Model { get; }
        public TetMesh Mesh { get; }

        /// <summary>The study's loads as one pattern (N, 3 per node).</summary>
        public double[] Force { get; }

        /// <summary>The static answer to it (m, 3 per node).</summary>
        public double[] Static { get; }

        public ModalResult Modes { get; }
        public int LoadedNodes { get; }

        /// <summary>The mesh node nearest <paramref name="point"/> (m, the part's frame).</summary>
        public int NearestNode(Vec3 point)
        {
            int best = 0;
            double d = double.MaxValue;
            for (int i = 0; i < Mesh.Nodes.Count; i++)
            {
                double e = (Mesh.Nodes[i] - point).Length;
                if (e < d)
                {
                    d = e;
                    best = i;
                }
            }

            return best;
        }
    }

    public static partial class PartStudyRunner
    {
        private static readonly Lazy<StudyReference> _reference = new Lazy<StudyReference>(SolveReference, LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>
        /// The reference solution the reliability summary quotes: a 100 × 10 × 10 mm steel cantilever held at one end and
        /// pushed down with 100 N at the other, solved as any study is (2.5 mm elements) and set against beam theory with
        /// shear (Timoshenko: δ = F L³ / 3EI + F L / κGA, κ = 5/6). Solved once per process, on first use.
        /// </summary>
        public static StudyReference Reference() => _reference.Value;

        /// <summary>The reference case has been solved (quoting it costs nothing now).</summary>
        public static bool ReferenceSolved => _reference.IsValueCreated;

        private static StudyReference SolveReference()
        {
            var bar = PrimitiveBuilder.Box(100, 10, 10);
            int root = -1, tip = -1;
            for (int f = 0; f < bar.Faces.Count; f++)
            {
                var n = bar.FaceNormal(f);
                if (n.X < -0.9) root = f;
                if (n.X > 0.9) tip = f;
            }

            var study = new PartStudy { Material = "ÇELİK", ElementSize = 2.5 };
            study.Fixtures.Add(new StudyFixture { Faces = { root } });
            study.Loads.Add(new StudyLoad { Faces = { tip }, Kind = StudyLoad.Force, Magnitude = 100, X = 0, Y = 0, Z = -1 });
            var r = Run(bar, study);
            var mat = StructuralMaterial.For("ÇELİK");
            double L = 0.1, b = 0.01, h = 0.01, F = 100, I = b * h * h * h / 12, A = b * h, G = mat.E / (2 * (1 + mat.Nu));
            double theory = F * L * L * L / (3 * mat.E * I) + F * L / (5.0 / 6.0 * G * A);
            return new StudyReference { Fem = r.MaxDisplacement, Theory = theory };
        }

        /// <summary>The pre-check: the faces exist, something holds the part, something loads it.</summary>
        public static StudyCheck Check(PolyMesh part, PartStudy study)
        {
            var c = new StudyCheck();
            if (part.IsEmpty) c.Errors.Add("Parçanın gövdesi yok.");
            else if (!(ClosedPart.Of(part) is { } closed)) c.Warnings.Add("Parçanın yüzeyi kapalı değil: içi yaklaşık doldurulur.");
            else if (closed.Holes > 0) c.Warnings.Add(string.Format(CultureInfo.CurrentCulture, "Parçanın yüzeyindeki {0} açıklık kapatılarak çözülür.", closed.Holes));
            bool Valid(IEnumerable<int> faces) => faces.Any() && faces.All(f => f >= 0 && f < part.Faces.Count);
            // [analiz-yuzey] a surface the part's change took away: said by its place in the list, and nothing is solved without it
            foreach (var gone in study.LostSurfaces()) c.Errors.Add(gone.Turkish);
            bool lostHold = study.Fixtures.Any(f => f.Surface is { Lost: > 0 }) || study.Supports.Any(u => u.Surface is { Lost: > 0 });
            // [fem-sinir-kosullari] what holds it: a fixed face, a support every way, or rollers holding each axis somewhere
            bool Holds(string axis) => study.Fixtures.Any(f => f.Faces.Count > 0 && (axis == "x" ? f.X : axis == "y" ? f.Y : f.Z)) || study.Supports.Any(u => u.Faces.Count > 0 && u.Axis == axis);
            bool anyWay = study.Supports.Any(u => u.Faces.Count > 0 && string.IsNullOrEmpty(u.Axis) && u.Stiffness > 0);
            var holding = study.Fixtures.Where(f => f.Faces.Count > 0 && (f.X || f.Y || f.Z)).ToList();
            if (study.Free || lostHold) { }   // [fem-yukler] its own inertia holds it; or what held it is lost, said above
            else if (holding.Count == 0 && !anyWay)
                c.Errors.Add(study.Loads.Any(l => l.FromWorld is { Held: true }) ? "Parça dünyada sabit duruyordu: tutulduğu yüzeyi seçin." : "Sabit yüzey yok: parça yük altında serbestçe hareket eder (en az bir yüzeyi sabitleyin).");
            else if (!anyWay && !holding.Any(f => f.HoldsAll) && !(Holds("x") && Holds("y") && Holds("z")))
                c.Errors.Add("Parça bir eksende serbest: kayar sabitlemeler her ekseni bir yerde tutmalı.");
            else if (Turns(part, study) is { } turn)   // [fem-yukler] every axis held, yet it turns: two rollers on one line
                c.Errors.Add(turn.Length > 0 ? "Parça " + turn + " ekseni çevresinde serbestçe döner: sabitlemeler dönmeyi de tutmalı." : "Parça bir eksen çevresinde serbestçe döner: sabitlemeler dönmeyi de tutmalı.");
            if (study.Fixtures.Any(f => f.Faces.Count > 0 && !Valid(f.Faces)) || study.Supports.Any(u => !(u.Surface is { Lost: > 0 }) && !Valid(u.Faces)) || study.Temperatures.Any(t => !(t.Surface is { Lost: > 0 }) && !Valid(t.Faces)))
                c.Errors.Add("Bir sabitlemenin yüzeyleri artık parçada yok (parça değişti): yeniden seçin.");
            if (study.Supports.Any(u => u.Stiffness <= 0)) c.Errors.Add("Bir esnek mesnedin yatak katsayısı sıfır.");
            bool linear = study.Kind is PartStudy.Static or PartStudy.Frequency or PartStudy.Transient && !(study.Kind == PartStudy.Static && study.LargeDisplacement);
            if (study.Supports.Count > 0 && !linear) c.Errors.Add("Esnek mesnet yalnız statik (küçük yer değiştirme), frekans ve geçici analizde.");
            if (study.Temperatures.Count > 0 && !(study.Kind == PartStudy.Static && !study.LargeDisplacement) && study.Kind != PartStudy.Creep) c.Errors.Add("Sıcaklık yalnız statik (küçük yer değiştirme) analizde ve sünmede.");
            bool shaken = study.Kind == PartStudy.RandomVibration;   // [yorulma-omur] the shaking is the load
            bool moved = study.Fixtures.Any(f => f.Faces.Count > 0 && f.Moves);   // [fem-yer-degistirme]
            if (study.Fixtures.Any(f => !double.IsFinite(f.MoveX) || !double.IsFinite(f.MoveY) || !double.IsFinite(f.MoveZ))) c.Errors.Add("Bir sabitlemenin yer değiştirmesi sayı değil.");
            if (moved && (study.Kind != PartStudy.Static || study.LargeDisplacement || study.LoadCases || study.LoadLimits || study.Moments.Count > 1))
                c.Errors.Add("Yer değiştirme verilen yüzey yalnız statik (küçük yer değiştirme) analizde, yük durumu ve yük sınırı olmadan.");
            if (!shaken && !moved && study.Loads.Count == 0 && !study.Gravity && study.Temperatures.Count == 0) c.Errors.Add("Yük yok: bir kuvvet, basınç ya da yerçekimi ekleyin.");
            if (shaken) c.Errors.AddRange(StudyRandom.Faults(study.Random));
            if (shaken && !(study.Damping > 0 && study.Damping < 1)) c.Errors.Add("Sönüm oranı 0 ile 1 arasında olmalı.");
            if (study.Kind == PartStudy.Crack)
            {
                // [kirilma-mekanigi] the crack, and its cycles against the loads it swings
                c.Errors.AddRange(StudyCrack.Faults(study.CrackSetup, study.Loads.Sum(l => Math.Abs(l.Magnitude)), StructuralMaterial.For(study.Material)));
                if (study.Gravity || study.Temperatures.Count > 0) c.Errors.Add("Çatlak çalışmasında yalnız yüzeye etkiyen yükler: ivme, merkezkaç, simülasyon ve yerçekimi olamaz.");
                if (study.CrackSetup is { } cs && cs.ToughnessMpa == null && double.IsNaN(StructuralMaterial.For(study.Material).FractureToughness))
                    c.Warnings.Add("Malzemenin kırılma tokluğu yok: güvenlik hesaplanmaz.");
            }
            if (study.Kind == PartStudy.Topology)
            {
                // [topoloji] the loads must not hang on the density (its own weight would), and a share to keep
                if (study.Gravity) c.Errors.Add("Topolojide parçanın kendi ağırlığı yük olamaz.");
                if (study.Loads.Count == 0) c.Errors.Add("Topolojinin bir kuvveti ya da basıncı olmalı.");
                if (!(study.VolumeFraction >= 0.05 && study.VolumeFraction <= 0.95)) c.Errors.Add("Hacim oranı %5 ile %95 arasında olmalı.");
                if (study.KeepFaces.Count > 0 && !Valid(study.KeepFaces)) c.Errors.Add("Korunan yüzeyler artık parçada yok (parça değişti): yeniden seçin.");
            }
            if (study.Kind == PartStudy.Creep)
            {
                // [sunme] the law given in the study; above the glass transition the law is likely outside where it was measured
                c.Errors.AddRange(StudyCreep.Faults(study.CreepLaw));
                double tg = StructuralMaterial.For(study.Material).GlassTransition;
                if (study.CreepLaw is { } cl && double.IsFinite(tg) && cl.Celsius > tg) c.Warnings.Add("Sünme sıcaklığı camsı geçişin üstünde.");
            }
            foreach (var l in study.Loads)
            {
                if (!l.Whole && !(l.Surface is { Lost: > 0 }) && !(l.Kind == StudyLoad.Point && l.Faces.Count == 0 && l.At != null) && !Valid(l.Faces)) c.Errors.Add("Bir yükün yüzeyleri artık parçada yok (parça değişti): yeniden seçin.");
                if (l.Directed && Math.Abs(l.X) + Math.Abs(l.Y) + Math.Abs(l.Z) < 1e-12) c.Errors.Add("Bir kuvvetin yönü yok.");
                if (l.At != null && (l.At.Length != 3 || l.At.Any(v => !double.IsFinite(v)))) c.Errors.Add("Bir yükün noktası üç sayı olmalı.");
                if (l.Kind == StudyLoad.Remote && l.At == null) c.Errors.Add("Uzak yükün noktası yok.");
                if (l.Kind is StudyLoad.Bearing or StudyLoad.Bolt && Valid(l.Faces) && RoundWall.Of(part, l.Faces) == null) c.Errors.Add(StudySurface.NotRound);
                if (l.Kind == StudyLoad.World ? !(l.FromWorld?.Moments.Count > 0) : Array.IndexOf(StudyLoad.Kinds, l.Kind) < 0) c.Errors.Add("Bir yükün türü tanınmadı.");
                if (l.Whole && study.Kind == PartStudy.Topology) c.Errors.Add("Topolojide ivme ve dönme yük olamaz.");
                if (study.Kind == PartStudy.Crack && l.Whole) c.Errors.Add("Çatlak çalışmasında yalnız yüzeye etkiyen yükler: ivme, merkezkaç, simülasyon ve yerçekimi olamaz.");
                if (l.Magnitude == 0) c.Warnings.Add("Büyüklüğü sıfır olan bir yük var.");
            }

            // [fem-yukler] loads from a simulation: one set of them, moment by moment or on a free part in the linear static study
            if (study.Loads.Count(l => l.FromWorld != null) > 1) c.Errors.Add("Çalışmada simülasyondan gelen tek bir yük olabilir.");
            if ((study.Free || study.Moments.Count > 1) && (study.Kind != PartStudy.Static || study.LargeDisplacement))
                c.Errors.Add(study.Free ? "Serbest parça yalnız statik (küçük yer değiştirme) analizde: başka analiz için bir yüzeyi sabitleyin." : "Simülasyonun birden çok anı yalnız statik (küçük yer değiştirme) analizde.");
            if (!part.IsEmpty && study.Moments.Count > 0)
            {
                Vec3 lo = part.Bounds.Min, hi = part.Bounds.Max, room = new Vec3(1, 1, 1) * (0.05 * (hi - lo).Length);
                bool Off(Vec3 p) => p.X < lo.X - room.X || p.Y < lo.Y - room.Y || p.Z < lo.Z - room.Z || p.X > hi.X + room.X || p.Y > hi.Y + room.Y || p.Z > hi.Z + room.Z;
                if (study.Moments.Any(m => m.Forces.Any(f => f.Kind == StudyWorldForce.Contact && Off(StudyWorldLoad.V(f.At))))) c.Warnings.Add("Simülasyondaki temaslar parçanın dışında kalıyor: parça o koşudan sonra değişmiş olabilir.");
            }

            if (study.LoadCases)
            {
                // [fem-yukler] combinations are sums of solutions: of the linear static study alone
                if (study.Kind != PartStudy.Static || study.LargeDisplacement) c.Errors.Add("Yük durumları yalnız statik (küçük yer değiştirme) analizde.");
                var cases = study.Cases();
                if (study.Combinations.Any(k => k.Factors.All(f => f.Factor == 0 || !cases.Contains(f.Case)))) c.Errors.Add("Bir kombinasyonda etkiyen yük yok.");
            }

            if (study.Kind == PartStudy.Transient && study.Loads.Any(l => l.History is { } h && (h.Count == 0 || h.Any(x => !(x.Ms >= 0) || !double.IsFinite(x.Ms) || !double.IsFinite(x.Factor)))))
                c.Errors.Add("Bir yükün zaman tablosu boş ya da bozuk.");

            Contradictions(part, study, c);   // [fem-yukler]
            if (study.Weak != null && study.Kind is PartStudy.RandomVibration or PartStudy.Crack) c.Warnings.Add(study.Weak.Layers ? "Bu analiz katmanların arasını zayıf saymaz." : "Bu analiz lifin yanını zayıf saymaz.");   // [katman-calisma]
            if (study.Kind == PartStudy.Plastic && study.Weak is { } way && StructuralMaterial.For(study.Material).AcrossShare < 1) c.Warnings.Add(way.Layers ? "Akma hesabı kalınlığı katmanların düzlemi kadar sert sayar." : "Akma hesabı lifin yanını boyu kadar sert sayar.");   // [lif-esnekligi]
            if (study.Kind == PartStudy.Plastic && StructuralMaterial.For(study.Material).Crushes > 0) c.Warnings.Add("Bu malzeme akmadan kırılır; akma hesabı onu akar sayar.");   // [gevrek-olcut]
            if (StructuralMaterial.Names.All(n => !string.Equals(StructuralMaterial.For(study.Material).Name, StructuralMaterial.For(n).Name, StringComparison.Ordinal)))
                c.Warnings.Add("Malzeme tanınmadı: PLA kullanılır.");
            return c;
        }

        /// <param name="fraction">[sunme] How far a creep study has gone in its time (0–1).</param>
        public static PartStudyResult Run(PolyMesh part, PartStudy study, CancellationToken cancel = default, Action<string>? progress = null, Action<double>? fraction = null)
        {
            var check = Check(part, study);
            if (!check.Ready) throw new InvalidOperationException(check.Errors[0]);
            var mat = study.Stuff;
            if (study.Kind == PartStudy.Creep) mat = mat.AtTemperature(study.CreepLaw!.Celsius);   // [sunme] stiffness and strength where it creeps
            if (study.Kind == PartStudy.RandomVibration) return Shaken(part, study, mat, check, cancel, progress);
            if (study.Kind == PartStudy.Crack) return Cracked(part, study, mat, check, cancel, progress);
            var result = new PartStudyResult { Material = mat.Name, Yield = mat.Yield, Layered = study.Weak?.Layers == true, Brittle = mat.Crushes > 0 };
            var solid = SolidOf(part);
            double h = study.ElementSize > 0 ? study.ElementSize * 0.001 : AutoSize(solid);
            progress?.Invoke("ağ");
            var sol = Solve(part, study, solid, mat, h, cancel, out var mesh, out int fixedNodes, out int loadedNodes, out var model, out var loadCase, out var cases);
            result.Nodes = mesh.Nodes.ToArray();
            result.Surface = mesh.Surface.SelectMany(f => f).ToArray();
            result.Elements = mesh.Elements.Count;
            result.ElementSize = mesh.ElementSize;
            result.VonMises = sol.VonMises;
            result.Displacement = sol.Displacement;
            result.LifePulsating = Fatigue.LifeMap(mat, sol.Stress, true, study.Weak);   // [fem-yorulma]
            result.LifeReversed = Fatigue.LifeMap(mat, sol.Stress, false, study.Weak);
            (result.Split, result.Used) = (sol.Split, sol.Used);   // [katman-calisma]
            bool large = study.Kind == PartStudy.Static && study.LargeDisplacement;
            if (large) Large(model, loadCase, mat, result, cancel, progress);   // [fem-buyuk]
            result.MaxVonMises = sol.MaxVonMises;
            result.P98 = StressJob.P98(sol.VonMises.Select(v => (float)v).ToArray());
            result.MaxDisplacement = sol.MaxDisplacement;
            result.MinSafetyFactor = large ? result.MinSafetyFactor : sol.MinSafetyFactor;
            result.TotalLoad = sol.TotalLoad;
            if (cases.All.Count > 0)
            {
                // [fem-yukler] every combination's answer, the worst one shown
                result.Cases = cases.All.Select(x => CaseResult(mat, study.Weak, x.Combination.Name, x.Solution)).ToList();
                for (int i = 0; study.Moments.Count > 0 && i < cases.All.Count; i++) result.Cases[i].Time = study.Moments[i % study.Moments.Count].Time;
                result.WorstCase = cases.Worst;
                result.Show(cases.Worst);
                if (study.Temperatures.Count > 0) result.Assumptions.Add("Sıcaklık her kombinasyonda çarpansız etkir.");
            }

            if (study.LoadLimits && study.Kind == PartStudy.Static && !large)
            {
                progress?.Invoke("yük sınırları");
                Limits(study, model, loadCase, cases.All.Count > 0 ? cases.All[cases.Worst].Combination : null, sol, result, cancel);
            }

            result.Applied = Applied(study, model, loadCase);   // [fem-yukler] each load as given, before any combination's factors
            if (study.Moments.Count > 0 && study.Free) result.Assumptions.Add("Parçayı bir sabitleme değil kendi ataleti tutar: simülasyondaki yükler ağırlığı ve ivmesiyle dengelenir.");
            if (study.Loads.Any(l => l.Kind == StudyLoad.Bolt)) result.Assumptions.Add("Cıvatanın sıkma kuvveti yük altında değişmez: bağlantı açılmaz ve cıvata dış yükten pay almaz.");
            if (result.Applied.Any(a => a.Unbalanced > 0.05))
                result.Notes.Add(string.Format(CultureInfo.CurrentCulture, "Simülasyondaki yükler parçanın ivmesiyle %{0:0.#} tutmuyor: kalanı bütün parçaya yayıldı.", 100 * result.Applied.Where(a => a.Unbalanced > 0).Max(a => a.Unbalanced)));
            if (study.Kind == PartStudy.Static && !large && cases.All.Count == 0 && study.Fixtures.Count > 0)   // [fem-yer-degistirme]
            {
                result.Holds = model.Taken(sol.Displacement, model.LoadVector(loadCase, out _, out _), study.Fixtures.Count).ToList();
                for (int k = 0; k < study.Fixtures.Count; k++)
                {
                    var f = study.Fixtures[k];
                    if (!f.Moves) continue;
                    var ways = new[] { (Name: "X", On: f.X, Mm: f.MoveX), (Name: "Y", On: f.Y, Mm: f.MoveY), (Name: "Z", On: f.Z, Mm: f.MoveZ) }.Where(w => w.On && w.Mm != 0);
                    result.Displaced.Add((string.Join(" · ", ways.Select(w => string.Format(CultureInfo.CurrentCulture, "{0} {1:0.###}", w.Name, w.Mm))), result.Holds[k].Length));
                }
            }

            result.FixedNodes = fixedNodes;
            result.LoadedNodes = loadedNodes;
            result.Iterations = sol.Solver.Iterations;
            result.Residual = sol.Solver.Residual;
            // the first of the notes, whatever was written before it: the panel and the API leave it out, as they say it themselves
            result.Notes.Insert(0, string.Format(CultureInfo.CurrentCulture, "{0} ikinci derece dörtyüzlü (T10), {1} düğüm, eleman boyu {2:0.##} mm; {3} düğüm sabit, {4} düğüm yüklü.",
                mesh.Elements.Count, mesh.Nodes.Count, mesh.ElementSize * 1000, fixedNodes, loadedNodes));
            if (mesh.MinElementSize < 0.99 * mesh.ElementSize)   // [d5-1]
                result.Notes.Add(string.Format(CultureInfo.CurrentCulture, "En ince eleman {0:0.##} mm.", mesh.MinElementSize * 1000));
            if (!sol.Solver.Converged) result.Notes.Add("Çözücü istenen artığa inmedi: sonuçlar yaklaşık.");
            if (mesh.UnsnappedNodes > 0) result.Notes.Add($"{mesh.UnsnappedNodes} sınır düğümü eğri yüzeyin dışında kaldı.");
            var quality = mesh.Quality();   // [fem] d5-2
            result.NodeQuality = quality.NodeQuality(mesh);   // [fem-ag-iyilestirme] the quality map
            if (model.NodeTemperature is { } temps) result.Temperature = (double[])temps.Clone();   // [fem-sinir-kosullari]
            result.Notes.AddRange(model.LoadNotes.Select(n => string.Format(CultureInfo.CurrentCulture, n.Text, n.Value)));   // [fem-yukler]
            result.Notes.Add(quality.Summary);
            if (quality.Warning is { } poor) result.Notes.Add(poor);
            foreach (string w in check.Warnings) result.Notes.Add(w);
            result.Assumptions.Add(large
                ? "Doğrusal elastik malzeme, büyük dönme ve küçük şekil değiştirme (Saint Venant–Kirchhoff); yükler yönlerini korur; gerilme Cauchy gerilmesidir (akma sınırının altında geçerli)."
                : "Doğrusal elastik malzeme, küçük yer değiştirme (gerilme akma sınırının altında geçerli).");
            if (study.Fixtures.Any(f => f.Faces.Count > 0 && f.HoldsAll)) result.Assumptions.Add("Sabit yüzeyler tamamen tutulur (gerçek bağlantıdan daha rijit).");
            if (study.Fixtures.Any(f => f.Faces.Count > 0 && !f.HoldsAll && (f.X || f.Y || f.Z))) result.Assumptions.Add("Kayar yüzeyler tutulan eksende hiç kıpırdamaz, öteki yönlerde sürtünmesiz kayar.");
            if (study.Supports.Count > 0) result.Assumptions.Add("Esnek mesnet doğrusal yaydır: çekmede de tutar, ayrılmaz.");
            if (study.Temperatures.Count > 0) result.Assumptions.Add("Sıcaklık kararlı iletimle dağılır; sıcaklığı verilmeyen yüzeyler yalıtılmıştır.");
            result.Assumptions.Add("Kuvvet ve basınç yüzeye düzgün yayılır; keskin köşe ve sabitlemenin kenarı tekil tepe verir, bu yüzden %98'lik değer de yazılır.");

            if (study.MeshCheck && mesh.Nodes.Count <= 20000)
            {
                progress?.Invoke("yakınsama");
                try
                {
                    // two coarser meshes beside the user's: a three-grid study of the representative stress
                    var medium = Solve(part, study, solid, mat, h * 1.4, cancel, out var m2, out _, out _, out _, out _, out _);
                    var coarse = Solve(part, study, solid, mat, h * 1.96, cancel, out var m3, out _, out _, out _, out _, out _);
                    double f2 = StressJob.P98(medium.VonMises.Select(v => (float)v).ToArray()), f3 = StressJob.P98(coarse.VonMises.Select(v => (float)v).ToArray());
                    if (m3.ElementSize > m2.ElementSize * 1.05 && m2.ElementSize > mesh.ElementSize * 1.05)
                    {
                        var g = GridConvergence.ThreeGrids(mesh.ElementSize, result.P98, m2.ElementSize, f2, m3.ElementSize, f3);
                        // [ag-denetimi] where the differences do not shrink in order no order comes out: the meshes' own spread, with the two-grid
                        // safety. (It was left empty, and the panel said the check had not been made.)
                        result.MeshGci = !double.IsNaN(g.GciFine) ? g.GciFine
                            : GridConvergence.TwoGridSafety * Math.Max(Math.Abs(f2 - result.P98), Math.Abs(f3 - f2)) / Math.Max(1e-12, result.P98);
                        if (!double.IsNaN(g.GciFine)) result.MeshExtrapolated = g.Extrapolated;   // without an order there is nothing to carry on to
                    }
                    else
                    {
                        result.MeshGci = Math.Abs(result.P98 - f2) / Math.Max(1e-12, result.P98);
                    }
                }
                catch (InvalidOperationException)
                {
                    result.Notes.Add("Ağ yakınsaması denetlenemedi: kaba ağ parçayı kaplamıyor.");   // [fem-yukler]
                }
            }

            result.Kind = study.Kind;
            if (study.Kind == PartStudy.Frequency || study.Kind == PartStudy.Transient) Dynamic(study, model, loadCase, sol, result, cancel, progress);
            if (study.Kind == PartStudy.Buckling) Buckle(model, loadCase, result, cancel, progress);
            if (study.Kind == PartStudy.Plastic) PastYield(model, loadCase, result, cancel, progress);
            if (study.Kind == PartStudy.Creep) Creeping(study, model, loadCase, result, cancel, progress, fraction);
            if (study.Kind == PartStudy.Topology) Optimise(part, study, mesh, model, loadCase, result, cancel, progress, fraction);
            return result;
        }

        /// <summary>
        /// [kirilma-mekanigi] A crack study (<see cref="PartCrack.Run"/>) answered as a study: K at the front, its safety, the
        /// K curve and the growth, and the cracked part's mesh, stress and displacement.
        /// </summary>
        private static PartStudyResult Cracked(PolyMesh part, PartStudy study, StructuralMaterial mat, StudyCheck check, CancellationToken cancel, Action<string>? progress)
        {
            progress?.Invoke("çatlak");
            var spec = study.CrackSetup!;
            var r = PartCrack.Run(part, study, spec.Spec(), spec.Toughness(mat), spec.Cycles(mat), cancel);
            double force = study.Loads.Sum(l => l.Magnitude);
            if (force <= 0) force = 1;
            int n = r.Nodes.Length;
            var result = new PartStudyResult
            {
                Kind = PartStudy.Crack, Material = mat.Name, Yield = mat.Yield, Nodes = r.Nodes, Surface = r.Surface, Elements = r.Elements,
                ElementSize = r.ElementSizeMm * 0.001, VonMises = r.VonMises, Displacement = r.Displacement,
                KI = r.KI, KII = r.KII, KIII = r.KIII, KEquivalent = r.KEquivalent, J = r.J, Toughness = r.Toughness, CrackSafety = r.Safety,
                CrackFrontMm = r.FrontLengthMm, CrackFrontPhi = r.FrontK.Select(x => x.PhiDeg).ToArray(), CrackFrontK = r.FrontK.Select(x => x.K).ToArray(), CrackCurveMm = r.Curve.Select(x => x.LengthMm).ToArray(), CrackCurveK = r.Curve.Select(x => x.KPerNewton * force).ToArray(),
                GrowthCycles = r.Growth.Select(x => x.Cycles).ToArray(), GrowthMm = r.Growth.Select(x => x.LengthMm).ToArray(),
                CyclesToFailure = r.CyclesToFailure, CriticalLengthMm = r.CriticalLengthMm,
            };
            result.MaxVonMises = n > 0 ? r.VonMises.Max() : 0;
            result.P98 = StressJob.P98(r.VonMises.Select(v => (float)v).ToArray());
            for (int i = 0; i < n; i++) result.MaxDisplacement = Math.Max(result.MaxDisplacement, result.DisplacementAt(i));
            result.MinSafetyFactor = result.MaxVonMises > 0 ? mat.Yield / result.MaxVonMises : double.PositiveInfinity;
            result.TotalLoad = force;
            result.Notes.Add(string.Format(CultureInfo.CurrentCulture, "{0} ikinci derece dörtyüzlü (T10), {1} düğüm; çatlak cephesinde eleman {2:0.##} mm, cephe {3:0.##} mm.",
                r.Elements, n, r.ElementSizeMm, r.FrontLengthMm));
            result.Notes.AddRange(r.Notes);
            foreach (string w in check.Warnings) result.Notes.Add(w);
            result.Assumptions.Add("Doğrusal elastik kırılma mekaniği: çatlağın ucundaki plastik bölge küçük; K etkileşim integraliyle, cephe boyunca ortalama.");
            result.Assumptions.Add(spec.SurfaceLengthMm is > 0
                ? "Yarı eliptik yüzey çatlağı; K_I cephe boyunca J'den, düzlem şekil değiştirmeyle; yüzleri birbirine değmez ve sürtünmez."
                : "Düz cepheli kenar çatlağı; yüzleri birbirine değmez ve sürtünmez.");
            if (spec.DeltaForce != null) result.Assumptions.Add(spec.SurfaceLengthMm is > 0
                ? "Çatlak Paris yasasıyla, düzlemi içinde ve derinliğinin yüzeydeki boyuna oranı aynı kalarak büyür; K cephenin en büyük yerinde; yükler sıfırdan tepeye tekrar eder."
                : "Çatlak Paris yasasıyla, düzlemi içinde ve cephesi düz kalarak büyür; yükler sıfırdan tepeye tekrar eder.");
            return result;
        }

        /// <summary>
        /// [yorulma-omur] A random vibration study (<see cref="RandomVibration.Run"/>) answered as a study: the mesh, the RMS
        /// stress as the stress map (<see cref="PartStudyResult.VonMises"/>, 1σ), the life, the modes and the worst points.
        /// </summary>
        private static PartStudyResult Shaken(PolyMesh part, PartStudy study, StructuralMaterial mat, StudyCheck check, CancellationToken cancel, Action<string>? progress)
        {
            progress?.Invoke("modlar");
            var spec = study.Random!;
            var r = RandomVibration.Run(part, study, spec.Points(), spec.Direction(), spec.Modes, study.Damping, cancel);
            var result = new PartStudyResult
            {
                Kind = PartStudy.RandomVibration, Material = r.Material, Yield = mat.Yield, Nodes = r.Nodes, Surface = r.Surface, Elements = r.Elements,
                ElementSize = r.ElementSize, RmsStress = r.RmsStress, LifeHours = r.LifeHours, VonMises = r.RmsStress,
                Displacement = new double[3 * r.Nodes.Length], Modes = r.Frequencies, MassShares = r.MassShares, Grms = r.Grms,
                WorstNode = r.WorstNode, HighestNode = r.HighestNode,
            };
            result.MaxVonMises = r.RmsStress.Length > 0 ? r.RmsStress.Max() : 0;
            result.P98 = StressJob.P98(r.RmsStress.Select(v => (float)v).ToArray());
            result.MinSafetyFactor = result.MaxVonMises > 0 ? mat.Yield / (3 * result.MaxVonMises) : double.PositiveInfinity;   // against the 3σ peak
            result.Notes.Add(string.Format(CultureInfo.CurrentCulture, "{0} ikinci derece dörtyüzlü (T10), {1} düğüm, eleman boyu {2:0.##} mm; giriş {3:0.##} g rms, {4} mod.",
                r.Elements, r.Nodes.Length, r.ElementSize * 1000, r.Grms, r.Frequencies.Length));
            result.Notes.AddRange(r.Notes);
            foreach (string w in check.Warnings) result.Notes.Add(w);
            result.Assumptions.Add("Doğrusal elastik malzeme, küçük yer değiştirme; parça tutulan yüzeylerinden aynı ivmeyle sarsılır (taban uyarımı), ivme durağan ve Gauss dağılımlıdır.");
            result.Assumptions.Add("Modal süperpozisyon: en düşük modlar, her biri aynı sönüm oranıyla; gerilmenin RMS'i Preumont'un eşdeğer von Mises PSD'sinden, ömür Dirlik'in yöntemiyle malzemenin S-N doğrusundan.");
            return result;
        }

        /// <summary>
        /// [topoloji] The part's own mesh optimised under the study's loads (Analysis/Fem/ElasticModel.Topology.cs): the
        /// elements where it is held and loaded, and on the faces kept, stay solid; the densities, the compliance as it fell
        /// and the part the densities leave (their 0.5 surface, Analysis/Fem/TopologySurface.cs).
        /// </summary>
        private static void Optimise(PolyMesh part, PartStudy study, TetMesh mesh, ElasticModel model, FemLoadCase loads, PartStudyResult result, CancellationToken cancel, Action<string>? progress, Action<double>? fraction)
        {
            progress?.Invoke("topoloji");
            var keep = new HashSet<int>();
            for (int i = 0; i < mesh.Nodes.Count; i++)
                if (model.Fixed[3 * i] || model.Fixed[3 * i + 1] || model.Fixed[3 * i + 2]) keep.Add(i);
            foreach (var (n, _) in loads.NodeLoads) keep.Add(n);
            if (study.KeepFaces.Count > 0) keep.UnionWith(new StudySurface(part, mesh).NodesOn(study.KeepFaces));
            var solid = new bool[mesh.Elements.Count];
            for (int e = 0; e < solid.Length; e++)
                foreach (int n in mesh.Elements[e])
                    if (n >= 0 && keep.Contains(n))
                    {
                        solid[e] = true;
                        break;
                    }

            var options = new TopologyOptions { VolumeFraction = study.VolumeFraction, Solid = solid };
            var top = model.OptimiseTopology(loads, options, cancel, (it, c) => fraction?.Invoke(Math.Min(1, it / (double)options.MaxIterations)));
            result.Density = top.NodeDensity;
            result.ElementDensity = top.Density;
            result.Compliance = top.Compliance.ToArray();
            result.TopologyVolume = top.VolumeFraction;
            result.TopologyPart = TopologySurface.Extract(mesh, TopologySurface.Kept(mesh, top.Density, top.VolumeFraction));
            result.Notes.Add(string.Format(CultureInfo.CurrentCulture, "Topoloji: {0} yinelemede {1}; hacmin %{2:0.#}'i, uyum {3:0.###} J'den {4:0.###} J'ye.",
                top.Iterations, top.Converged ? "yakınsadı" : "yineleme sınırında durdu", top.VolumeFraction * 100, top.Compliance[0], top.Compliance[top.Compliance.Count - 1]));
            result.Assumptions.Add("Topoloji: en az uyum (SIMP, p = 3, yoğunluk süzgeci); yükler yoğunluğa bağlı değildir; sonuç parçası en yoğun elemanlardır, yoğunlukların doldurduğu hacim kadar.");
        }

        /// <summary>
        /// [fem-burkulma] The study's loads grown until the part buckles where it is held (Analysis/Fem/ElasticModel.Buckling.cs):
        /// the four lowest load factors and the first one's shape.
        /// </summary>
        /// <summary>
        /// [fem-buyuk] The study's loads taken through large displacements (Analysis/Fem/ElasticModel.Large.cs) in ten steps:
        /// the displacement, the Cauchy stress and what follows from it in place of the small-displacement answer.
        /// </summary>
        private static void Large(ElasticModel model, FemLoadCase loadCase, StructuralMaterial mat, PartStudyResult result, CancellationToken cancel, Action<string>? progress)
        {
            progress?.Invoke("büyük yer değiştirme");
            var force = model.LoadVector(loadCase, out _, out _);
            var sol = model.SolveLarge(force, model.Fixed, 10, cancel: cancel);
            var stress = model.LargeStress(sol.Displacement);
            int nn = result.Nodes.Length;
            var vm = new double[nn];
            for (int i = 0; i < nn; i++) vm[i] = ElasticModel.VonMises(stress, i);
            result.Displacement = sol.Displacement;
            result.VonMises = vm;
            result.MaxVonMises = vm.Max();
            result.P98 = StressJob.P98(vm.Select(v => (float)v).ToArray());
            result.MaxDisplacement = Enumerable.Range(0, nn).Max(result.DisplacementAt);
            Judge(result, stress, mat, model.Weak);
            result.LifePulsating = Fatigue.LifeMap(mat, stress, true, model.Weak);
            result.LifeReversed = Fatigue.LifeMap(mat, stress, false, model.Weak);
            if (!sol.Converged) result.Notes.Add("Büyük yer değiştirme çözümü yakınsamadı: sonuçlar yaklaşık.");
        }

        /// <summary>
        /// [sunme] The study's loads held for its hours (docs/gelistirici/tasarim/sunme-calismasi.md): the part creeps by the
        /// study's Norton–Bailey law at its temperature (Analysis/Fem/CreepFem.cs), its stresses relaxing; the answer kept at
        /// t = 0 and at <see cref="StudyCreep.Frames"/> moments spaced evenly in log time from a thousandth of the duration
        /// (primary creep is fast at first). The last moment's fields become the result's own.
        /// </summary>
        private static void Creeping(PartStudy study, ElasticModel model, FemLoadCase loadCase, PartStudyResult result, CancellationToken cancel, Action<string>? progress, Action<double>? fraction)
        {
            progress?.Invoke("sünme");
            var c = study.CreepLaw!;
            var force = model.LoadVector(loadCase, out _, out _);   // before the creep strain is set, which it would add
            var mesh = model.Mesh;
            int nn = mesh.Nodes.Count, ne = mesh.Elements.Count;
            var touching = new int[nn];
            foreach (var el in mesh.Elements)
                foreach (int n in el)
                    touching[n]++;

            // [sunme] the load over time (h → s), each point at its own temperature where the study has a temperature field
            var creep = new CreepFem(model, c.Law(study.Solidity), force, model.Fixed, c.Kelvin, c.LoadHistory?.Select(h => (h.Hours * 3600, h.Factor)).ToList());
            try
            {
                var times = new List<double>();
                void Keep()
                {
                    var sol = creep.Solution!;
                    int q = creep.Equivalent.Length / Math.Max(1, ne);
                    var strain = new double[nn];
                    for (int e = 0; e < ne; e++)
                    {
                        double mean = 0;
                        for (int k = 0; k < q; k++) mean += creep.Equivalent[q * e + k];
                        mean /= q;
                        foreach (int n in mesh.Elements[e]) strain[n] += mean / touching[n];
                    }

                    times.Add(creep.Time);
                    result.CreepDisplacement.Add((double[])sol.Displacement.Clone());
                    result.CreepVonMises.Add((double[])sol.VonMises.Clone());
                    result.CreepStrain.Add(strain);
                }

                Keep();
                int frames = Math.Max(1, Math.Min(200, c.Frames));
                double total = c.Seconds, first = total / 1000;
                bool stopped = false;
                for (int k = 1; k <= frames && !stopped; k++)
                {
                    double target = frames == 1 || k == frames ? total : first * Math.Pow(1000, (k - 1) / (double)(frames - 1));
                    double span = target - creep.Time;
                    // in tenths, so that a cancel or the step limit is heard within a moment
                    for (int part = 0; part < 10 && span > 0; part++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        creep.Advance(span / 10);
                        fraction?.Invoke(Math.Min(1, creep.Time / total));
                        if (creep.Steps > MaxCreepSteps)
                        {
                            stopped = true;
                            break;
                        }
                    }

                    Keep();
                }

                result.CreepTimes = times.ToArray();
                var last = creep.Solution!;
                result.Displacement = last.Displacement;
                result.VonMises = last.VonMises;
                result.MaxVonMises = last.MaxVonMises;
                result.P98 = StressJob.P98(last.VonMises.Select(v => (float)v).ToArray());
                result.MaxDisplacement = last.MaxDisplacement;
                Judge(result, last.Stress, model.Material, model.Weak);
                result.MaxCreepStrain = result.CreepStrain[result.CreepStrain.Count - 1].Max();
                result.WatchNode = Enumerable.Range(0, nn).OrderByDescending(n => result.DisplacementAt(n)).First();
                result.Assumptions.Add("Norton–Bailey sünmesi (şekil değiştirme pekleşmesi, von Mises gerilmesiyle, Prandtl–Reuss yönünde); "
                    + (c.LoadHistory is { Count: > 0 } ? "yükler tablodaki çarpanlarla değişir, her çarpan bir sonrakine dek kalır; " : "yükler t = 0'da konur ve sabit kalır; ")
                    + (study.Temperatures.Count > 0 ? "her nokta sıcaklık alanındaki kendi sıcaklığında sünmeye girer (Arrhenius)." : "parça her yerde aynı sıcaklıkta ve o sıcaklıkta gerilmesizdir."));
                if (stopped)
                    result.Notes.Add(string.Format(CultureInfo.CurrentCulture, "Sünme {0} adımda durdu: {1:0.##} saate gelindi.", creep.Steps, creep.Time / 3600));
            }
            finally
            {
                model.InitialStrain = null;
            }
        }

        /// <summary>[sunme] The most steps a creep study takes before it stops and says so.</summary>
        public const int MaxCreepSteps = 200000;

        /// <summary>[katman-calisma] The safety factor of a stress (6 a node) worked out after the first solve: against the yield, and what the part's layers or its grain bear.</summary>
        private static void Judge(PartStudyResult result, double[] stress, StructuralMaterial mat, WeakPlanes? weak)
        {
            result.MinSafetyFactor = result.MaxVonMises > 0 ? result.Yield / result.MaxVonMises : double.PositiveInfinity;
            result.Split = 0;
            var breaks = BrittleStrength.Of(mat);   // [gevrek-olcut]
            if (breaks != null) result.MinSafetyFactor = double.PositiveInfinity;
            if (weak == null && breaks == null) return;
            result.Used = new double[result.VonMises.Length];
            for (int i = 0; i < result.Used.Length; i++)
            {
                double split = Math.Max(weak?.At(stress, 6 * i, mat.Ultimate, out _) ?? 0, breaks?.At(stress, 6 * i) ?? 0);
                result.Split = Math.Max(result.Split, split);
                result.Used[i] = breaks != null ? split : Math.Max(split, result.VonMises[i] / result.Yield);
            }

            if (result.Split > 0) result.MinSafetyFactor = Math.Min(result.MinSafetyFactor, 1 / result.Split);
        }

        private static void PastYield(ElasticModel model, FemLoadCase loadCase, PartStudyResult result, CancellationToken cancel, Action<string>? progress)
        {
            progress?.Invoke("plastik");
            var force = model.LoadVector(loadCase, out _, out _);
            var p = model.SolvePlastic(force, model.Fixed, 8, cancel);
            int nn = result.Nodes.Length;
            var vm = new double[nn];
            var residual = new double[nn];
            for (int i = 0; i < nn; i++)
            {
                vm[i] = ElasticModel.VonMises(p.LoadedStress, i);
                residual[i] = ElasticModel.VonMises(p.ResidualStress, i);
            }

            // under the loads: the plastic answer in place of the elastic one
            result.Displacement = p.Loaded;
            result.VonMises = vm;
            result.MaxVonMises = vm.Max();
            result.P98 = StressJob.P98(vm.Select(v => (float)v).ToArray());
            result.MaxDisplacement = Enumerable.Range(0, nn).Max(result.DisplacementAt);
            Judge(result, p.LoadedStress, model.Material, model.Weak);
            result.PermanentDisplacement = p.Permanent;
            result.ResidualVonMises = residual;
            result.PlasticStrain = p.PlasticStrain;
            result.MaxPlasticStrain = p.MaxPlasticStrain;
            result.MaxPermanentDisplacement = Enumerable.Range(0, nn).Max(result.PermanentAt);
            result.MaxResidualVonMises = residual.Max();
            result.Assumptions.Add("J2 (von Mises) plastikliği; pekleşme malzemenin akma, çekme dayanımı ve kopma uzamasından; yükler adım adım konup tümüyle kaldırılır.");
            if (p.MaxPlasticStrain <= 0) result.Notes.Add("Parça akmadı: kalıcı şekil yok.");
            if (!p.Converged) result.Notes.Add("Plastik çözüm yakınsamadı: sonuçlar yaklaşık.");
        }

        private static void Buckle(ElasticModel model, FemLoadCase loadCase, PartStudyResult result, CancellationToken cancel, Action<string>? progress)
        {
            progress?.Invoke("burkulma");
            var force = model.LoadVector(loadCase, out _, out _);
            var b = model.Buckling(force, model.Fixed, 4, cancel);
            result.BucklingFactors = b.Factors.ToArray();
            result.Assumptions.Add("Doğrusal burkulma: kusursuz geometri ve elastik malzeme; gerçek parça kusurları yüzünden daha düşük yükte burkulur.");
            if (b.Factors.Count == 0)
            {
                result.Notes.Add("Burkulma yükü bulunamadı (yükler parçayı sıkıştırmıyor).");
                return;
            }

            result.BucklingShape = b.Shapes[0].Select(v => (double)v).ToArray();
            result.Notes.Add(string.Format(CultureInfo.CurrentCulture, "Burkulma yük çarpanları: {0}.", string.Join(" · ", b.Factors.Select(f => f.ToString(f >= 100 ? "0" : "0.###", CultureInfo.CurrentCulture)))));
            if (!b.Converged) result.Notes.Add("Burkulma çözümü yakınsamadı: çarpanlar yaklaşık.");
        }

        /// <summary>
        /// [d5-6] The study's loads swinging (frequency response) or put on in time (transient), by modal superposition on the
        /// part's lowest eight modes where it is held (Analysis/Fem/ElasticModel.Dynamic.cs), the modes left out answering as
        /// the load stands. It follows the point the loads held still move most, along the way it moves most there.
        /// </summary>
        /// <summary>
        /// [fem-mod-gorunumu] Each mode's effective mass along X, Y, Z over the part's: (φᵀ·M·r)² / (rᵀ·M·r), the modes
        /// mass-normalised (φᵀ·M·φ = 1).
        /// </summary>
        private static double[] ModeMass(ElasticModel model, ModalResult modes, CancellationToken cancel)
        {
            var mass = model.AssembleMass(cancel);
            int n = model.DofCount, count = Math.Min(modes.Frequencies.Count, modes.Shapes.Count);
            var shares = new double[3 * count];
            var r = new double[n];
            var mr = new double[n];
            for (int axis = 0; axis < 3; axis++)
            {
                Array.Clear(r, 0, n);
                for (int i = axis; i < n; i += 3) r[i] = 1;
                mass.Multiply(r, mr);
                double total = 0;
                for (int i = axis; i < n; i += 3) total += mr[i];
                if (total <= 0) continue;
                for (int m = 0; m < count; m++)
                {
                    var phi = modes.Shapes[m];
                    double g = 0;
                    for (int i = 0; i < n && i < phi.Length; i++) g += phi[i] * mr[i];
                    shares[3 * m + axis] = g * g / total;
                }
            }

            return shares;
        }

        private static void Dynamic(PartStudy study, ElasticModel model, FemLoadCase loadCase, FemSolution sol, PartStudyResult result, CancellationToken cancel, Action<string>? progress)
        {
            progress?.Invoke("doğal frekanslar");
            var modes = model.NaturalFrequencies(8, model.Fixed, false, cancel);
            if (modes.Frequencies.Count == 0)
            {
                result.Notes.Add("Doğal frekanslar bulunamadı: dinamik analiz yapılamadı.");
                return;
            }

            result.Modes = modes.Frequencies.ToArray();
            result.ModeShapes = modes.Shapes.Take(result.Modes.Length).ToList();
            result.ModeMass = ModeMass(model, modes, cancel);
            int node = 0;
            for (int i = 1; i < result.Nodes.Length; i++)
                if (result.DisplacementAt(i) > result.DisplacementAt(node)) node = i;
            int axis = 0;
            for (int a = 1; a < 3; a++)
                if (Math.Abs(sol.Displacement[3 * node + a]) > Math.Abs(sol.Displacement[3 * node + axis])) axis = a;
            int dof = 3 * node + axis;
            result.WatchNode = node;
            result.WatchAxis = axis;
            result.WatchStatic = sol.Displacement[dof];
            var force = model.LoadVector(loadCase, out _, out _);
            double zeta = Math.Max(0.001, Math.Min(0.5, study.Damping));
            double f1 = modes.Frequencies[0], top = modes.Frequencies[modes.Frequencies.Count - 1];
            double still = Math.Max(1e-18, Math.Abs(result.WatchStatic));
            string Hz(double f) => f >= 1000 ? (f / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " kHz" : f.ToString("0.0", CultureInfo.CurrentCulture) + " Hz";
            if (study.Kind == PartStudy.Frequency)
            {
                progress?.Invoke("frekans yanıtı");
                // log-spaced from a tenth of the first mode to half again over the last, each mode's peak and half-power points added
                var hz = new List<double>();
                double lo = f1 * 0.1, hi = top * 1.5;
                const int n = 240;
                for (int i = 0; i < n; i++) hz.Add(lo * Math.Pow(hi / lo, i / (double)(n - 1)));
                foreach (double f in modes.Frequencies)
                    foreach (double k in new[] { 1 - zeta, 1 - zeta / 2, 1, 1 + zeta / 2, 1 + zeta })
                        hz.Add(f * k);
                hz.Sort();
                var fr = model.FrequencyResponse(modes, force, hz, zeta, new[] { dof }, sol.Displacement);
                result.ResponseHz = fr.Frequencies;
                result.ResponseAmplitude = Enumerable.Range(0, fr.Frequencies.Length).Select(i => fr.Amplitude(i, 0)).ToArray();
                int peak = 0;
                for (int i = 1; i < result.ResponseAmplitude.Length; i++)
                    if (result.ResponseAmplitude[i] > result.ResponseAmplitude[peak]) peak = i;
                result.Amplification = result.ResponseAmplitude[peak] / still;
                result.PeakAt = result.ResponseHz[peak];
                result.Notes.Add(string.Format(CultureInfo.CurrentCulture, "Frekans yanıtı: en büyük titreşim {0}'de, yük dururkenkinin {1:0.#} katı (sönüm oranı ζ = {2:0.###}).", Hz(result.PeakAt), result.Amplification, zeta));
            }
            else
            {
                progress?.Invoke("geçici yük");
                bool knock = study.Pulse == "pulse";
                double width = Math.Max(1e-5, study.PulseMs * 1e-3);
                Func<double, double> history = knock ? t => t < width ? Math.Sin(Math.PI * t / width) : 0 : _ => 1;
                var tables = study.Loads.Where(l => l.History is { Count: > 0 }).SelectMany(l => l.History!).ToList();
                double last = tables.Count > 0 ? tables.Max(h => h.Ms) * 1e-3 : 0;
                double duration = Math.Max(Math.Max(6 / f1, knock ? 4 * width : 0), last > 0 ? last + 3 / f1 : 0);
                double step = Math.Max(duration / 20000, Math.Min(1 / (20 * top), duration / 2000));
                TransientResult tr;
                if (tables.Count == 0) tr = model.Transient(modes, force, history, duration, step, zeta, new[] { dof }, sol.Displacement);
                else
                {
                    // [fem-yukler] each load along its own table, the others along the study's: the answers add up
                    var dyn = new PartDynamics(model, model.Mesh, force, sol.Displacement, modes, result.LoadedNodes, loadCase);
                    tr = dyn.Transient(k => k >= 0 && study.Loads[k].History is { Count: > 0 } h ? StudyLoadPoint.Course(h) : history, duration, step, zeta, new[] { dof }, cancel);
                }

                result.TransientTime = Enumerable.Range(0, tr.Steps).Select(s => s * step).ToArray();
                result.TransientDisplacement = Enumerable.Range(0, tr.Steps).Select(s => tr.Displacement[s, 0]).ToArray();
                var (value, at) = tr.Peak(0);
                result.Amplification = value / still;
                result.PeakAt = at;
                if (tables.Count > 0) result.Notes.Add(string.Format(CultureInfo.CurrentCulture, "Zaman tablolu yük: en büyük yer değiştirme {0:0.###} ms'de, yükler tam değerinde dururkenkinin {1:0.##} katı.", at * 1000, result.Amplification));
                else result.Notes.Add(string.Format(CultureInfo.CurrentCulture, knock
                        ? "Darbe ({0:0.##} ms yarım sinüs): en büyük yer değiştirme {1:0.###} ms'de, aynı yük dururkenkinin {2:0.##} katı."
                        : "Ani yük: en büyük yer değiştirme {1:0.###} ms'de, yük dururkenkinin {2:0.##} katı (sönümsüz bir yay iki kat gider).",
                    study.PulseMs, at * 1000, result.Amplification));
            }

            result.Notes.Add("Doğal frekanslar (mesnetli): " + string.Join(", ", modes.Frequencies.Select(Hz)) + (modes.Converged ? string.Empty : " (yakınsamadı)"));
            result.Assumptions.Add("Dinamik: en düşük sekiz titreşim biçimi, her biri aynı sönüm oranıyla; dışarıda kalanlar yükü durur gibi karşılar.");
        }

        /// <summary>Distance from <paramref name="p"/> to the triangle a, b, c (its closest point, as Ericson finds it).</summary>
        public static double TriangleDistance(Vec3 p, Vec3 a, Vec3 b, Vec3 c)
        {
            Vec3 ab = b - a, ac = c - a, ap = p - a;
            double d1 = ab.Dot(ap), d2 = ac.Dot(ap);
            if (d1 <= 0 && d2 <= 0) return (p - a).Length;
            Vec3 bp = p - b;
            double d3 = ab.Dot(bp), d4 = ac.Dot(bp);
            if (d3 >= 0 && d4 <= d3) return (p - b).Length;
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0) return (p - (a + ab * (d1 / (d1 - d3)))).Length;
            Vec3 cp = p - c;
            double d5 = ab.Dot(cp), d6 = ac.Dot(cp);
            if (d6 >= 0 && d5 <= d6) return (p - c).Length;
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0) return (p - (a + ac * (d2 / (d2 - d6)))).Length;
            double va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return (p - (b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6))))).Length;
            double denom = 1 / (va + vb + vc);
            return (p - (a + ab * (vb * denom) + ac * (vc * denom))).Length;
        }

        /// <summary>An element size giving a few thousand elements on the part (m).</summary>
        public static double AutoSize(Vec3 size)
        {
            double vol = Math.Max(1e-12, size.X * size.Y * size.Z);
            double thin = Math.Min(size.X, Math.Min(size.Y, size.Z));
            return Math.Max(thin / 4, Math.Min(thin / 2, Math.Pow(vol / 3000, 1.0 / 3)));
        }

        /// <summary>[ince-gorus] The same for the part itself: along its walls no longer than suits them, where they are thin.</summary>
        public static double AutoSize(Solid solid) => TetMesh.CellFor(solid, AutoSize(solid.Bounds.Size));

        private static FemSolution Solve(PolyMesh part, PartStudy study, Solid solid, StructuralMaterial mat, double h, CancellationToken cancel,
            out TetMesh mesh, out int fixedNodes, out int loadedNodes, out ElasticModel solved, out FemLoadCase loadCase, out (int Worst, List<(StudyCombination Combination, FemLoadCase Loads, FemSolution Solution)> All) cases)
        {
            var (model, lc) = Prepare(part, study, solid, mat, h, cancel, out mesh, out fixedNodes, out loadedNodes);
            solved = model;
            if (study.LoadCases || study.Moments.Count > 1)
            {
                cases = SolveCases(study, model, lc, cancel);
                loadCase = cases.All[cases.Worst].Loads;
                return cases.All[cases.Worst].Solution;
            }

            cases = (0, new List<(StudyCombination, FemLoadCase, FemSolution)>());
            loadCase = lc;
            return model.Solve(lc, cancel);
        }

        /// <summary>
        /// [d5-6] A study made ready for dynamic analysis: its model (assembled, the fixed faces held), its loads as one load
        /// pattern, the static answer to it, and the part's lowest <paramref name="modeCount"/> modes, for
        /// <see cref="ElasticModel.FrequencyResponse"/> and <see cref="ElasticModel.Transient"/> (the Part page and the API's
        /// part.frequency_response and part.transient use it).
        /// </summary>
        public static PartDynamics Dynamics(PolyMesh part, PartStudy study, int modeCount = 8, CancellationToken cancel = default)
        {
            var check = Check(part, study);
            if (!check.Ready) throw new InvalidOperationException(check.Errors[0]);
            var mat = study.Stuff;
            var solid = SolidOf(part);
            double h = study.ElementSize > 0 ? study.ElementSize * 0.001 : AutoSize(solid);
            var (model, lc) = Prepare(part, study, solid, mat, h, cancel, out var mesh, out _, out var loadedNodes);
            var force = model.LoadVector(lc, out _, out _);
            var stat = model.Solve(lc, cancel).Displacement;
            var modes = model.NaturalFrequencies(Math.Max(1, modeCount), model.Fixed, false, cancel);
            return new PartDynamics(model, mesh, force, stat, modes, loadedNodes, lc);
        }

        /// <summary>
        /// [kirilma-mekanigi] A study's model made ready (the faces held, the loads on their faces, assembled) on a mesh of the
        /// caller's (a crack cut into it): its model, its loads and its mesh. <paramref name="elementSize"/> in metres (0: the
        /// study's automatic size).
        /// </summary>
        internal static (ElasticModel Model, FemLoadCase Loads, TetMesh Mesh) PrepareWith(PolyMesh part, PartStudy study, Func<Solid, double, TetMesh>? mesher, double elementSize, CancellationToken cancel = default)
        {
            var check = Check(part, study);
            if (!check.Ready) throw new InvalidOperationException(check.Errors[0]);
            var mat = study.Stuff;
            var solid = SolidOf(part);
            double h = elementSize > 0 ? elementSize : AutoSize(solid);
            var (model, lc) = Prepare(part, study, solid, mat, h, cancel, out var mesh, out _, out _, mesher);
            return (model, lc, mesh);
        }

        /// <summary>[acik-yuzey] The part as a solid (m): its gaps closed where its surface does not close by itself.</summary>
        private static MeshSolid SolidOf(PolyMesh part) => new MeshSolid((ClosedPart.Of(part)?.Mesh ?? part).ToMeshModel(0.001), Vec3.Zero);

        private static (ElasticModel Model, FemLoadCase Loads) Prepare(PolyMesh part, PartStudy study, Solid solid, StructuralMaterial mat, double h, CancellationToken cancel,
            out TetMesh mesh, out int fixedNodes, out int loadedNodes, Func<Solid, double, TetMesh>? mesher = null)
        {
            var tm = mesher != null ? mesher(solid, h) : TetMesh.FromSolid(solid, h, 2);
            // [fem-yukler] a wall thinner than the elements can fall through the mesh: the automatic size goes down until the mesh
            // fills the part; a size typed that leaves most of the part out is refused
            double whole = ClosedPart.Of(part) is { } closed ? Math.Abs(closed.Mesh.Volume()) * 1e-9 : 0;
            for (int t = 0; t < 8 && mesher == null && study.ElementSize <= 0 && whole > 0 && tm.Volume() < 0.9 * whole; t++) tm = TetMesh.FromSolid(solid, h *= 0.8, 2);
            mesh = tm;
            if (tm.Elements.Count == 0) throw new InvalidOperationException("Ağ oluşturulamadı: eleman boyu parçaya göre büyük.");
            double filled = whole > 0 ? tm.Volume() / whole : 1;
            if (filled < 0.5) throw new InvalidOperationException("Ağ parçanın yarısından azını kaplıyor (ince yerler elemandan küçük): eleman boyunu küçültün.");
            var model = new ElasticModel(tm, mat.Clone()) { Tolerance = 1e-8, Weak = study.Weak };
            if (filled < 0.9) model.LoadNotes.Add(("Ağ parçanın hacminin %{0:0}'ini kaplıyor: eleman boyunu küçültün.", filled * 100));
            var surface = new StudySurface(part, tm);

            // [fem-sinir-kosullari] each fixture holds its axes (all three a fixed geometry, fewer a roller)
            model.FixNodes(p => false);
            var held = new HashSet<int>();
            model.HeldBy = Enumerable.Repeat(-1, model.DofCount).ToArray();
            var moves = new double[model.DofCount];
            for (int k = 0; k < study.Fixtures.Count; k++)
            {
                var fx = study.Fixtures[k];
                if (fx.Faces.Count == 0 || !(fx.X || fx.Y || fx.Z)) continue;
                foreach (int i in surface.NodesOn(fx.Faces))
                {
                    held.Add(i);
                    // [fem-yer-degistirme] where two fixtures meet on an edge the one that takes it somewhere has it
                    Hold(3 * i, k, fx.X, fx.MoveX);
                    Hold(3 * i + 1, k, fx.Y, fx.MoveY);
                    Hold(3 * i + 2, k, fx.Z, fx.MoveZ);
                }
            }

            if (study.Fixtures.Any(f => f.Faces.Count > 0 && f.Moves)) model.Moves = moves;
            void Hold(int dof, int by, bool holds, double mm)
            {
                if (!holds) return;
                model.Fixed[dof] = true;
                if (model.HeldBy[dof] < 0 || mm != 0) model.HeldBy[dof] = by;
                if (mm != 0) moves[dof] = mm * 0.001;
            }


            if (held.Count == 0 && study.Supports.Count == 0 && !study.Free) throw new InvalidOperationException("Sabit yüzeylerde ağ düğümü bulunamadı: eleman boyunu küçültün.");
            fixedNodes = held.Count;

            // [fem-sinir-kosullari] faces held at temperatures: the steady conduction through the part, before the
            // stiffness is assembled (each element stiff as at its own temperature, as its thermal load is)
            if (study.Temperatures.Count > 0)
            {
                var at = new Dictionary<Vec3, double>();
                foreach (var t in study.Temperatures)
                    foreach (int n in surface.NodesOn(t.Faces))
                        at[tm.Nodes[n]] = t.Celsius;
                if (at.Count == 0) throw new InvalidOperationException("Sıcaklık verilen yüzeylerde ağ düğümü bulunamadı: eleman boyunu küçültün.");
                model.ReferenceTemperature = study.StressFreeTemperature;
                model.SolveTemperature(new ThermalBoundary { Held = p => at.TryGetValue(p, out double c) ? c : (double?)null });
            }

            model.Assemble(cancel);

            // [fem-sinir-kosullari] elastic supports: k (N/mm³ → N/m³) over the mesh's surface faces lying on the chosen ones
            foreach (var u in study.Supports)
            {
                if (u.Faces.Count == 0 || u.Stiffness <= 0) continue;
                Vec3? axis = u.Axis switch { "x" => Vec3.UnitX, "y" => Vec3.UnitY, "z" => Vec3.UnitZ, _ => (Vec3?)null };
                model.AddSupport(surface.FacesOn(u.Faces), u.Stiffness * 1e9, axis);
            }

            // [fem-yukler] each load a case of its own (a spin about the part's centre of mass needs its mass), then all of them
            var lc = new FemLoadCase { InertiaRelief = study.Free, Gravity = study.Gravity ? new Vec3(0, 0, -9.81) : Vec3.Zero };
            var loaded = new HashSet<int>();
            foreach (var l in study.Loads)
            {
                var one = l.FromWorld != null ? StudyWorldCase.Of(l.FromWorld, model) : surface.Case(l, model.CenterOfMass, model.LoadNotes);
                lc.Parts.Add(one);
                lc.Include(one);
                foreach (var (n, _) in one.NodeLoads) loaded.Add(n);
            }

            loadedNodes = loaded.Count;
            return (model, lc);
        }
    }
}
