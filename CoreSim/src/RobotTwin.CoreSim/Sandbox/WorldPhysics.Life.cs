using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using static System.FormattableString;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [rulman-asinma] A rolling bearing's life as the world uses it: ISO 281's basic rating life L10 = (C/P)³ million
    /// revolutions at a constant equivalent load P, and under a load that varies the Palmgren–Miner sum of each
    /// revolution's share (P/C)³/10⁶ (one at L10: one bearing in ten has failed by fatigue). P is the deep groove ball
    /// bearing's equivalent load from the joint's reaction, radial F_r and axial F_a to its axis: F_r while F_a/F_r ≤ e,
    /// 0.56·F_r + Y·F_a past it, e and Y from F_a/C0 (ISO 281's table). The static load P0 = max(F_r, 0.6·F_r + 0.5·F_a)
    /// against the static rating C0 (ISO 76): under one, the raceways dent.
    /// </summary>
    public sealed class BearingLife
    {
        internal BearingLife(string joint, string part, string name, double c, double c0, SceneJoint scene)
        {
            Joint = joint;
            Part = part;
            Name = name;
            DynamicRating = c;
            StaticRating = c0;
            Scene = scene;
        }

        internal SceneJoint Scene { get; }

        /// <summary>The world joint it turns in and the bearing part (its object id) and its name.</summary>
        public string Joint { get; }

        public string Part { get; }

        public string Name { get; }

        /// <summary>The catalogue's basic dynamic and static load ratings C and C0 (N).</summary>
        public double DynamicRating { get; }

        public double StaticRating { get; }

        /// <summary>Revolutions turned and the time it was watched (s).</summary>
        public double Revolutions { get; private set; }

        public double Seconds { get; private set; }

        /// <summary>The Palmgren–Miner sum Σ (P/C)³·Δn/10⁶: the share of L10 used.</summary>
        public double Damage { get; private set; }

        /// <summary>The equivalent load now (N) and the largest static load seen (N).</summary>
        public double Load { get; private set; }

        public double PeakStaticLoad { get; private set; }

        /// <summary>The equivalent load of the whole run (N): the cube-mean ISO 281 takes for a varying load, (Σ P³·Δn / Σ Δn)^⅓.</summary>
        public double MeanLoad => Revolutions > 0 ? DynamicRating * Math.Cbrt(Damage * 1e6 / Revolutions) : 0;

        /// <summary>L10 at the run's mean load (revolutions); ∞ while it carries nothing.</summary>
        public double LifeRevolutions => MeanLoad > 0 ? Math.Pow(DynamicRating / MeanLoad, 3) * 1e6 : double.PositiveInfinity;

        /// <summary>L10 in hours of running as the run ran (its mean speed); ∞ while it stands or carries nothing.</summary>
        public double LifeHours => Revolutions > 0 && Seconds > 0 && Damage > 0 ? Seconds / Damage / 3600 : double.PositiveInfinity;

        /// <summary>C0 over the largest static load: under one the raceways took a dent.</summary>
        public double StaticSafety => PeakStaticLoad > 0 ? StaticRating / PeakStaticLoad : double.PositiveInfinity;

        internal bool Told, ToldStatic;

        // ISO 281 (and its deep groove ball bearing table, as Shigley's Table 11-1 gives it): F_a/C0 → e, Y
        private static readonly double[] RatioA = { 0.014, 0.021, 0.028, 0.042, 0.056, 0.070, 0.084, 0.110, 0.17, 0.28, 0.42, 0.56 };
        private static readonly double[] RatioE = { 0.19, 0.21, 0.22, 0.24, 0.26, 0.27, 0.28, 0.30, 0.34, 0.38, 0.42, 0.44 };
        private static readonly double[] RatioY = { 2.30, 2.15, 1.99, 1.85, 1.71, 1.63, 1.55, 1.45, 1.31, 1.15, 1.04, 1.00 };

        /// <summary>The deep groove ball bearing's equivalent dynamic load (N) of a radial and an axial load against C0 (ISO 281).</summary>
        public static double EquivalentLoad(double radial, double axial, double c0)
        {
            radial = Math.Abs(radial);
            axial = Math.Abs(axial);
            if (axial <= 0 || c0 <= 0) return radial;
            double r = axial / c0;
            int k = 0;
            while (k < RatioA.Length - 2 && r > RatioA[k + 1]) k++;
            double t = Math.Max(0, Math.Min(1, (r - RatioA[k]) / (RatioA[k + 1] - RatioA[k])));
            double e = RatioE[k] + t * (RatioE[k + 1] - RatioE[k]), y = RatioY[k] + t * (RatioY[k + 1] - RatioY[k]);
            if (r < RatioA[0]) (e, y) = (RatioE[0], RatioY[0]);
            return radial > 0 && axial / radial <= e ? radial : 0.56 * radial + y * axial;
        }

        /// <summary>The static equivalent load (ISO 76, deep groove ball bearing).</summary>
        public static double StaticLoad(double radial, double axial) => Math.Max(Math.Abs(radial), 0.6 * Math.Abs(radial) + 0.5 * Math.Abs(axial));

        /// <summary>One step: <paramref name="turned"/> radians at the loads (N) the step carried.</summary>
        internal void Add(double radial, double axial, double turned, double dt)
        {
            Load = EquivalentLoad(radial, axial, StaticRating);
            PeakStaticLoad = Math.Max(PeakStaticLoad, StaticLoad(radial, axial));
            double revolutions = Math.Abs(turned) / (2 * Math.PI);
            Revolutions += revolutions;
            Seconds += dt;
            if (Load > 0 && DynamicRating > 0) Damage += Math.Pow(Load / DynamicRating, 3) * revolutions / 1e6;
        }
    }

    /// <summary>
    /// [yorulma-omur] A gear's teeth's bending fatigue as the world runs it: each tooth bends once a revolution of its gear,
    /// from nothing to Lewis's root stress σ = F_t/(b·m·Y) (Y the 20° full-depth form factor by the tooth count, Shigley's
    /// Table 14-2) and back, a pulsating load whose fully reversed equivalent is Goodman's σa/(1 − σm/σu) with σa = σm =
    /// σ/2; its cycles to failure are the material's S-N line (Analysis/Fem/Fatigue.cs, the same the analyses use) and
    /// Miner sums them: at one a tooth cracks at its root.
    /// </summary>
    /// <summary>
    /// [rulman-asinma] A linear ball bearing's life (ISO 14728-1): L10 = (C/P)³ × 50 km of travel, C its basic dynamic load
    /// rating for 50 km; P the load across its rod (the joint's reaction off the slide axis; the push along it is the drive's).
    /// A varying load adds as Miner's sum Σ (P/C)³·Δs/50 km, its mean the cube mean. Misumi's 8 mm bushing (LM8UU): C 265 N,
    /// C0 380 N. Like the rolling bearing's, a life for one bearing in ten to have failed by fatigue; a stroke under twice
    /// the bushing's length is outside the formula (the manufacturers' note).
    /// </summary>
    public sealed class LinearBearingLife
    {
        public const double RatedTravel = 50_000;

        internal LinearBearingLife(string joint, string part, string name, double c, double c0, SceneJoint scene)
        {
            Joint = joint;
            Part = part;
            Name = name;
            DynamicRating = c;
            StaticRating = c0;
            Scene = scene;
        }

        internal SceneJoint Scene { get; }

        public string Joint { get; }

        public string Part { get; }

        public string Name { get; }

        /// <summary>C (for 50 km) and C0 (N).</summary>
        public double DynamicRating { get; }

        public double StaticRating { get; }

        /// <summary>How far it has run (m) and for how long (s).</summary>
        public double Travel { get; private set; }

        public double Seconds { get; private set; }

        /// <summary>The share of L10 used: Σ (P/C)³·Δs/50 km.</summary>
        public double Damage { get; private set; }

        /// <summary>The load across its rod now and the largest (N).</summary>
        public double Load { get; private set; }

        public double PeakLoad { get; private set; }

        /// <summary>The cube-mean load of the run (N).</summary>
        public double MeanLoad => Travel > 0 ? DynamicRating * Math.Cbrt(Damage * RatedTravel / Travel) : 0;

        /// <summary>L10 at the run's mean load (m of travel); ∞ while it carries nothing.</summary>
        public double LifeTravel => MeanLoad > 0 ? Math.Pow(DynamicRating / MeanLoad, 3) * RatedTravel : double.PositiveInfinity;

        /// <summary>L10 in hours of running as the run ran; ∞ while it stands or carries nothing.</summary>
        public double LifeHours => Travel > 0 && Seconds > 0 && Damage > 0 ? Seconds / Damage / 3600 : double.PositiveInfinity;

        /// <summary>C0 over the largest load: under one its balls dent the rod.</summary>
        public double StaticSafety => PeakLoad > 0 ? StaticRating / PeakLoad : double.PositiveInfinity;

        internal bool Told, ToldStatic;

        /// <summary>One step: <paramref name="moved"/> metres along the rod under a load across it (N).</summary>
        internal void Add(double across, double moved, double dt)
        {
            Load = Math.Abs(across);
            PeakLoad = Math.Max(PeakLoad, Load);
            Travel += Math.Abs(moved);
            Seconds += dt;
            if (Load > 0 && DynamicRating > 0) Damage += Math.Pow(Load / DynamicRating, 3) * Math.Abs(moved) / RatedTravel;
        }
    }

    public sealed class GearToothLife
    {
        internal GearToothLife(string coupling, string part, string name, int teeth, double module, double faceWidth, Analysis.Fem.StructuralMaterial material, bool sideA)
        {
            Coupling = coupling;
            Part = part;
            Name = name;
            Teeth = teeth;
            Module = module;
            FaceWidth = faceWidth;
            Material = material;
            SideA = sideA;
        }

        public string Coupling { get; }

        public string Part { get; }

        public string Name { get; }

        public int Teeth { get; }

        public double Module { get; }

        public double FaceWidth { get; }

        public Analysis.Fem.StructuralMaterial Material { get; }

        internal bool SideA { get; }

        /// <summary>Lewis's form factor of its teeth.</summary>
        public double FormFactor => LewisFactor(Teeth);

        /// <summary>The root stress now and the largest seen (Pa); revolutions turned (each a load cycle of every tooth).</summary>
        public double RootStress { get; private set; }

        public double PeakRootStress { get; private set; }

        public double Revolutions { get; private set; }

        public double Seconds { get; private set; }

        /// <summary>Miner's sum of a tooth's cycles over their cycles to failure: one, a cracked tooth.</summary>
        public double Damage { get; private set; }

        /// <summary>The life in hours at the run's loads and speed (∞ under the endurance limit or standing).</summary>
        public double LifeHours => Damage > 0 && Seconds > 0 ? Seconds / Damage / 3600 : double.PositiveInfinity;

        internal bool Told;

        // Shigley's Table 14-2: Lewis form factor Y, 20° full depth teeth, by the number of teeth
        private static readonly double[] Z = { 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 24, 26, 28, 30, 34, 38, 43, 50, 60, 75, 100, 150, 300, 400 };
        private static readonly double[] Y = { 0.245, 0.261, 0.277, 0.290, 0.296, 0.303, 0.309, 0.314, 0.322, 0.328, 0.331, 0.337, 0.346, 0.353, 0.359, 0.371, 0.384, 0.397, 0.409, 0.422, 0.435, 0.447, 0.460, 0.472, 0.480 };

        /// <summary>Lewis's form factor for <paramref name="teeth"/> (linear between the table's rows; 0.485 a rack, the table's ends outside it).</summary>
        public static double LewisFactor(double teeth)
        {
            if (teeth <= Z[0]) return Y[0];
            if (teeth > Z[^1]) return 0.485;
            int k = 0;
            while (teeth > Z[k + 1]) k++;
            return Y[k] + (teeth - Z[k]) / (Z[k + 1] - Z[k]) * (Y[k + 1] - Y[k]);
        }

        /// <summary>Lewis's root stress (Pa) at a tangential force (N).</summary>
        public double StressAt(double tangentialForce) => Math.Abs(tangentialForce) / (FaceWidth * Module * FormFactor);

        /// <summary>Cycles a tooth lasts at a root stress (Pa): its S-N line at the pulsating load's equivalent amplitude.</summary>
        public double CyclesAt(double rootStress) =>
            Analysis.Fem.Fatigue.CyclesToFailure(Material, Analysis.Fem.Fatigue.EquivalentAmplitude(Material, rootStress, 1, true));

        internal void Add(double tangentialForce, double turned, double dt)
        {
            RootStress = StressAt(tangentialForce);
            PeakRootStress = Math.Max(PeakRootStress, RootStress);
            double revolutions = Math.Abs(turned) / (2 * Math.PI);
            Revolutions += revolutions;
            Seconds += dt;
            double n = CyclesAt(RootStress);
            if (revolutions > 0 && double.IsFinite(n)) Damage += revolutions / n;
        }
    }

    /// <summary>
    /// [rulman-asinma] A plain bearing (a bush) as the world runs it. A dry polymer bush wears by Archard's law in its
    /// specific form, V = k·F·s (k the pair's specific wear rate, F the radial load, s the sliding distance at the bore):
    /// POM on steel k ≈ 1·10⁻⁵ mm³/(N·m) (dry pin-on-disc against stainless steel at 0.88 m/s: Ünal et al., Tribology
    /// International 2004; it changes little with the load, much with the speed, rising past 1.7 m/s). The depth worn is
    /// the volume over the projected area d·L (L = d, the bore as long as wide), the clearance it adds. An oil-impregnated
    /// sintered bronze bush (Oilite: ISO VG 68 mineral oil, RS PRO's data sheet, filled with Shell Tellus S2 MX 68) runs on
    /// its oil: Petroff's film friction f = 2π²·(μ·N/P)·(r/c) from the oil's viscosity at the bush's temperature (ASTM D341,
    /// Walther's log log (ν + 0.7) = A − B·log T through VG 68's 68 cSt at 40 °C and 8.6 cSt at 100 °C) and the Hersey
    /// number μ·N/P that places it on the Stribeck curve. Its wear in boundary lubrication needs a k no source gives.
    /// </summary>
    public sealed class BushLife
    {
        internal BushLife(string joint, string kind, double bore, SceneJoint scene)
        {
            Joint = joint;
            Kind = kind;
            Bore = bore;
            Scene = scene;
        }

        internal SceneJoint Scene { get; }

        public string Joint { get; }

        /// <summary>The bearing: "plastic" (POM, dry) or "bronze" (oil-impregnated).</summary>
        public string Kind { get; }

        /// <summary>Bore (m); its length is taken as the same.</summary>
        public double Bore { get; }

        /// <summary>POM on steel, dry (Ünal et al. 2004): m³/(N·m).</summary>
        public const double PomWearRate = 1e-5 * 1e-9;

        /// <summary>The running clearance's share of the bore, as the fit model takes it (Sandbox/WorldPhysics.Expansion.cs).</summary>
        public const double ClearanceRatio = WorldPhysics.BushClearance;

        public double SlidingDistance { get; private set; }

        public double WornVolume { get; private set; }

        /// <summary>Depth worn (m): the volume over the projected area d·L.</summary>
        public double WornDepth => WornVolume / (Bore * Bore);

        public double Load { get; private set; }

        public double TemperatureC { get; private set; } = 20;

        /// <summary>The oil's kinematic viscosity now (m²/s) and its dynamic viscosity (Pa·s, 870 kg/m³), NaN for a dry bush.</summary>
        public double OilViscosity { get; private set; } = double.NaN;

        public double OilDynamicViscosity => OilViscosity * 870;

        /// <summary>Hersey's number μ·N/P (N in rev/s, P the projected pressure in Pa) and Petroff's friction coefficient; NaN for a dry bush or none turning.</summary>
        public double Hersey { get; private set; } = double.NaN;

        public double PetroffFriction { get; private set; } = double.NaN;

        /// <summary>ASTM D341 (Walther) through two points of an oil: ν (cSt) at a temperature (°C).</summary>
        public static double Walther(double t, double t1 = 40, double nu1 = 68, double t2 = 100, double nu2 = 8.6)
        {
            static double Z(double nu) => Math.Log10(Math.Log10(nu + 0.7));
            double l1 = Math.Log10(t1 + 273.15), l2 = Math.Log10(t2 + 273.15), b = (Z(nu1) - Z(nu2)) / (l2 - l1), a = Z(nu1) + b * l1;
            return Math.Pow(10, Math.Pow(10, a - b * Math.Log10(t + 273.15))) - 0.7;
        }

        internal void Add(double radial, double turned, double temperatureC, double dt)
        {
            Load = Math.Abs(radial);
            TemperatureC = temperatureC;
            double s = Math.Abs(turned) * Bore / 2;
            SlidingDistance += s;
            if (Kind == "plastic") WornVolume += PomWearRate * Load * s;
            else if (Kind == "bronze")
            {
                OilViscosity = Walther(temperatureC) * 1e-6;
                double n = Math.Abs(turned) / dt / (2 * Math.PI), p = Load / (Bore * Bore);
                Hersey = p > 0 && dt > 0 ? OilDynamicViscosity * n / p : double.NaN;
                PetroffFriction = double.IsNaN(Hersey) ? double.NaN : 2 * Math.PI * Math.PI * Hersey / ClearanceRatio;
            }
        }
    }

    /// <summary>[on-yuk] A screwed joint in the world: its screws' preload as tightened and as the joint's temperature moves it.</summary>
    public sealed class BoltLife
    {
        internal BoltLife(string joint, string a, string? b, BoltedJoint bolt, int screws, double torque, double tightenedC, SceneJoint scene, SceneBody? clamped = null, Vec3 screwAxis = default)
        {
            Clamped = clamped;
            ScrewAxis = screwAxis.Length > 0 ? screwAxis.Normalized() : Vec3.UnitZ;
            Joint = joint;
            A = a;
            B = b;
            Bolt = bolt;
            Screws = screws;
            Torque = torque;
            Assembly = bolt.PreloadFor(torque);
            TightenedC = tightenedC;
            Preload = Assembly;
            Scene = scene;
        }

        internal SceneJoint Scene { get; }

        /// <summary>[on-yuk] The clamped part the screws go through and their axis in its frame (its thinnest side): the pull along it opens the joint, the rest shears it.</summary>
        internal SceneBody? Clamped { get; }

        internal Vec3 ScrewAxis { get; }

        public string Joint { get; }

        public string A { get; }

        public string? B { get; }

        public BoltedJoint Bolt { get; }

        public int Screws { get; }

        /// <summary>Tightening torque per screw (N·m), the assembly preload it gave (N, per screw), the temperature then.</summary>
        public double Torque { get; }

        public double Assembly { get; }

        public double TightenedC { get; }

        /// <summary>Each screw's preload now (N) and the joint's temperature (°C).</summary>
        public double Preload { get; private set; }

        public double TemperatureC { get; private set; }

        /// <summary>The force through the joint now (N) and the largest seen.</summary>
        public double Load { get; private set; }

        public double PeakLoad { get; private set; }

        /// <summary>[on-yuk] The force now along the screws (it opens the joint) and across them (it shears it), N.</summary>
        public double Axial { get; private set; }

        public double Shear { get; private set; }

        /// <summary>The shear the faces hold by friction and the pull that opens the joint, all screws (N).</summary>
        public double SlipLoad => Screws * Bolt.SlipLoad(Preload);

        public double SeparatingLoad => Screws * Bolt.SeparatingLoad(Preload);

        /// <summary>
        /// [on-yuk] The shear the faces hold now: the pull along the screws takes (1 − Φ) of itself off their clamp (VDI 2230:
        /// F_K = F_V − (1 − Φ)·F_A), so they hold μ·n·(F_V − (1 − Φ)·F_A/n).
        /// </summary>
        public double HoldingShear => Screws * Bolt.SlipLoad(Preload - (1 - Bolt.JointConstant) * Axial / Math.Max(1, Screws));

        internal bool ToldSlip, ToldLoose, ToldOpen;

        internal void Add(double temperatureC, double load) => Add(temperatureC, new Vec3(0, load, 0), Vec3.UnitZ);

        /// <summary>One step: the joint's temperature, the force through it and the screws' axis in the world.</summary>
        internal void Add(double temperatureC, Vec3 force, Vec3 axis)
        {
            TemperatureC = temperatureC;
            Preload = Math.Max(0, Assembly + Bolt.ThermalChange(temperatureC - TightenedC));
            Load = force.Length;
            PeakLoad = Math.Max(PeakLoad, Load);
            double along = force.Dot(axis);
            Axial = Math.Abs(along);   // a push along the screws helps the clamp, but which side pushes is not known here: taken as a pull (the safe side)
            Shear = (force - axis * along).Length;
        }
    }

    public sealed partial class WorldPhysics
    {
        private readonly List<BearingLife> _bearingLives = new List<BearingLife>();
        private readonly List<BoltLife> _boltLives = new List<BoltLife>();

        /// <summary>[on-yuk] The screwed joints (M3 screw and nut) and their preload.</summary>
        public IReadOnlyList<BoltLife> BoltLives => _boltLives;

        /// <summary>[on-yuk] The clamped parts are the two bodies' thinnest sides; the softer one bears the nut, both grow with the joint's heat.</summary>
        private void KeepBoltLife(WorldJoint j, SceneJoint joint, SceneBody a, SceneBody? b)
        {
            var (bolt, torque) = BoltOf(j, a, b);
            // [on-yuk] the screws go through the clamped part's thinnest side
            var size = SizeOf(a);
            var axis = size.X <= size.Y && size.X <= size.Z ? Vec3.UnitX : size.Y <= size.Z ? Vec3.UnitY : Vec3.UnitZ;
            _boltLives.Add(new BoltLife(j.Id, j.ObjectA, j.ObjectB, bolt, Fastening.For(j.Fastening).Pieces, torque, _ambient, joint, a, axis));
        }

        /// <summary>The M3 screw and nut a joint's two parts take, and the torque it is tightened to.</summary>
        private (BoltedJoint Bolt, double Torque) BoltOf(WorldJoint j, SceneBody a, SceneBody? b)
        {
            static double Thin(SceneBody body)
            {
                var s = SizeOf(body);
                return Math.Min(s.X, Math.Min(s.Y, s.Z));
            }

            Analysis.Fem.StructuralMaterial Of(string? id) =>
                id != null && _items.TryGetValue(id, out var it) ? MaterialOf(it.Object).Structure() : Analysis.Fem.StructuralMaterial.For("ÇELİK");
            var ma = Of(j.ObjectA);
            var mb = b != null ? Of(j.ObjectB) : ma;
            var soft = Math.Max(ma.Yield, ma.Crushes) <= Math.Max(mb.Yield, mb.Crushes) ? ma : mb;   // [gevrek-olcut] (pressed)
            double grip = Math.Max(1e-3, Thin(a) + (b != null && !b.IsStatic ? Thin(b) : Thin(a)));
            var bolt = new BoltedJoint
            {
                Grip = grip, PartModulus = soft.E, PartYield = Math.Max(soft.Yield, soft.Crushes),
                PartAlpha = (ma.Alpha * Thin(a) + mb.Alpha * (b != null && !b.IsStatic ? Thin(b) : Thin(a))) / grip
            };
            return (bolt, j.TighteningTorque > 0 ? j.TighteningTorque : bolt.TorqueFor(Math.Min(bolt.ScrewLimit, bolt.BearingLimit)));   // tightened until the screw or the part would give
        }

        /// <summary>
        /// [vida-isi] The heat two faces pressed together by screws or a tie pass (W/K): each presses its own share of the face by its preload, as a resting
        /// part's weight presses the whole (Sandbox/ContactConductance.cs). A screw in plastic and a tie are drawn to half of what they bear; a joint that names
        /// no fastening is taken as two M3 screws. A TO-220 under one screw: 0.97 °C/W, its maker measures 1.2 dry (Motorola AN1040). They passed 400 W/m²K
        /// over 15 % of the face whatever pressed it, 110 °C/W there, and less than the same part merely lying on the other.
        /// </summary>
        private double ThroughScrews(WorldJoint j, Fastening fastening, ThermalNode a, ThermalNode b, double area)
        {
            int pieces = Math.Max(1, fastening.Pieces);
            double each = fastening.PerPiece / 2;
            if (fastening.Id is "" or "vida-somun")
            {
                pieces = 2;
                if (_boltLives.Find(x => x.Joint == j.Id) is { } life) (pieces, each) = (life.Screws, life.Assembly);
                else
                {
                    var (bolt, torque) = BoltOf(j, a.Item.Body, b.Item.Body);
                    each = bolt.PreloadFor(torque);
                }
            }

            var (ma, mb) = (a.Material, b.Material);
            double share = area / pieces, hardness = 3 * Math.Min(Math.Max(ma.Yield, ma.Crushes), Math.Max(mb.Yield, mb.Crushes));
            var one = Sandbox.ContactConductance.Flat(ma.Conductivity, mb.Conductivity, ma.E, ma.Nu, mb.E, mb.Nu, hardness, each, share,
                Sandbox.ContactConductance.FlatnessK(2 * Math.Sqrt(share / Math.PI)), Sandbox.ContactConductance.MachinedSigma);
            return pieces * (one.Contact + one.Air);
        }

        private readonly List<BushLife> _bushLives = new List<BushLife>();

        /// <summary>[rulman-asinma] The plain bearings (POM and oiled bronze bushes) and their wear and oil film.</summary>
        public IReadOnlyList<BushLife> BushLives => _bushLives;
        private readonly List<GearToothLife> _gearLives = new List<GearToothLife>();

        /// <summary>[yorulma-omur] The gears in mesh and their teeth's fatigue so far.</summary>
        public IReadOnlyList<GearToothLife> GearLives => _gearLives;

        private void KeepGearLife(string coupling, WorldObject gear, DrivePartSpec spec, bool sideA) =>
            _gearLives.Add(new GearToothLife(coupling, gear.Id, gear.Name, spec.Teeth, spec.Module, Math.Max(1e-4, spec.Length),
                MaterialOf(gear).Structure(), sideA));

        /// <summary>[rulman-asinma] The rolling bearings with catalogue ratings that the world's shafts turn in, and how much of their life they used.</summary>
        public IReadOnlyList<BearingLife> BearingLives => _bearingLives;

        private readonly List<LinearBearingLife> _linearLives = new List<LinearBearingLife>();

        /// <summary>[rulman-asinma] The linear ball bearings (an LM8UU on its rod, a joint with a linear ball bearing) and how much of their life they used.</summary>
        public IReadOnlyList<LinearBearingLife> LinearBearingLives => _linearLives;

        /// <summary>[rulman-asinma] A slider that runs in a linear ball bearing part, or on a joint set to one, keeps its life.</summary>
        private void KeepLinearBearingLife(WorldDocument world, WorldJoint j, SceneJoint joint)
        {
            if (j.Kind != WorldJointKind.Slider) return;
            foreach (var id in new[] { j.ObjectA, j.ObjectB })
            {
                var o = id != null ? world.Find(id) : null;
                if (DriveParts.Of(o) is { Kind: DrivePartKind.LinearBearing, DynamicLoadRating: > 0 } spec)
                {
                    _linearLives.Add(new LinearBearingLife(j.Id, o!.Id, o.Name, spec.DynamicLoadRating, spec.StaticLoadRating, joint));
                    return;
                }
            }

            if (Bearings.Find(j.Bearing)?.Id == "linear-ball" && DriveParts.Find("lm8uu") is { } lm)
                _linearLives.Add(new LinearBearingLife(j.Id, j.ObjectA ?? j.Id, lm.Name, lm.DynamicLoadRating, lm.StaticLoadRating, joint));
        }

        /// <summary>[rulman-asinma] A hinge that turns in a catalogue bearing part (a 608, a 6000…) keeps its life.</summary>
        private void KeepBearingLife(WorldDocument world, WorldJoint j, SceneJoint joint)
        {
            if (j.Kind != WorldJointKind.Hinge) return;
            if (Bearings.Find(j.Bearing) is { Linear: false } bush && (bush.Id == "plastic" || bush.Id == "bronze"))
            {
                _bushLives.Add(new BushLife(j.Id, bush.Id, (j.BearingBore > 0 ? j.BearingBore : bush.Bore) / 1000, joint));
                return;
            }

            foreach (var id in new[] { j.ObjectA, j.ObjectB })
            {
                var o = id != null ? world.Find(id) : null;
                if (DriveParts.Of(o) is { DynamicLoadRating: > 0 } spec)
                {
                    _bearingLives.Add(new BearingLife(j.Id, o!.Id, o.Name, spec.DynamicLoadRating, spec.StaticLoadRating, joint));
                    return;
                }
            }
        }

        /// <summary>[rulman-asinma] After the bodies: each bearing's step at its joint's reaction and turn.</summary>
        private readonly Dictionary<Propeller, int> _cavitating = new Dictionary<Propeller, int>();

        private void StepLife(double dt)
        {
            StepFlexLife(dt);   // [yorulma-omur] Sandbox/WorldPhysics.FlexLife.cs
            foreach (var pm in _props)   // [pervane-kavitasyon] a screw's back starts to cavitate, and past Carmichael's range
            {
                var p = pm.Prop;
                int stage = p.CavitationPercent > 25 ? 2 : p.CavitationPercent > 0 ? 1 : 0;
                _cavitating.TryGetValue(p, out int was);
                if (stage <= was) continue;
                _cavitating[p] = stage;
                var o = pm.It.Object;
                Scene.Report(new PhysicsEvent(Scene.Time, o.Id, PhysicsEventKind.Information, EventCodes.PropellerCavitating,
                    stage == 2 ? $"{o.Name}: kanat sırtının %{p.CavitationPercent:0}'i kavitasyonda (σ0.7R {p.CavitationNumber:0.00}): Carmichael'in aralığının ötesi, itki düşmeye başlar"
                               : $"{o.Name}: kavitasyon başladı, kanat sırtının %{p.CavitationPercent:0.#}'i (σ0.7R {p.CavitationNumber:0.00})",
                    stage == 2 ? Invariant($"{o.Name}: {p.CavitationPercent:0} % of the blades' back is cavitating (σ0.7R {p.CavitationNumber:0.00}): past Carmichael's range, thrust starts to break down")
                               : Invariant($"{o.Name}: cavitation began on {p.CavitationPercent:0.#} % of the blades' back (σ0.7R {p.CavitationNumber:0.00})"),
                    p.CavitationPercent, false));
            }

            foreach (var bl in _boltLives)
            {
                var j = bl.Scene;
                if (j.Broken) continue;
                double t = bl.B != null ? (JointSideTemperature(bl.A, j) + JointSideTemperature(bl.B, j)) / 2 : JointSideTemperature(bl.A, j);
                var screwAxis = bl.Clamped != null ? bl.Clamped.Orientation.Rotate(bl.ScrewAxis) : j.WorldAxis.Normalized();
                bl.Add(double.IsFinite(t) ? t : _ambient, j.ReactionForce, screwAxis);
                if (!bl.ToldOpen && bl.Axial > bl.SeparatingLoad && bl.SeparatingLoad > 0)
                {
                    bl.ToldOpen = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, bl.A, PhysicsEventKind.Information, EventCodes.BoltSeparating,
                        $"vidalı bağlantı açılıyor: vidalar boyunca {bl.Axial:0.0} N, ön yükün tuttuğu {bl.SeparatingLoad:0.0} N'un (F_V/(1 − Φ)) üstünde",
                        Invariant($"the screwed joint opens: {bl.Axial:0.0} N along its screws, over the {bl.SeparatingLoad:0.0} N its preload holds (F_V/(1 − Φ))"), bl.Axial, false));
                }

                if (!bl.ToldLoose && bl.Preload <= 0)
                {
                    bl.ToldLoose = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, bl.A, PhysicsEventKind.Information, EventCodes.BoltLoose,
                        $"vidalar gevşedi: {bl.TemperatureC:0} °C'de ön yük kalmadı (sıkılırken {bl.TightenedC:0} °C, vida başına {bl.Assembly:0} N)",
                        Invariant($"the screws went loose: no preload left at {bl.TemperatureC:0} °C (tightened at {bl.TightenedC:0} °C to {bl.Assembly:0} N a screw)"), bl.TemperatureC, false));
                }

                if (!bl.ToldSlip && bl.Shear > bl.HoldingShear)
                {
                    bl.ToldSlip = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, bl.A, PhysicsEventKind.Information, EventCodes.BoltSlipping,
                        $"vidalı bağlantı kayıyor: {bl.Shear:0.0} N kesme, sürtünmenin tuttuğu {bl.HoldingShear:0.0} N'un üstünde (titreşimde vidalar kendiliğinden gevşer)",
                        Invariant($"the screwed joint slips: {bl.Shear:0.0} N of shear, over the {bl.HoldingShear:0.0} N its faces hold by friction (vibration loosens such screws by themselves)"), bl.Shear, false));
                }
            }

            foreach (var b in _bushLives)
            {
                var j = b.Scene;
                if (j.Broken) continue;
                var axis = j.WorldAxis.Normalized();
                var f = j.ReactionForce;
                var hub = j.ParentBody != null ? NodeOf(j.ParentBody) : NodeOf(j.ChildBody);
                b.Add((f - axis * f.Dot(axis)).Length, j.Speed * dt, hub?.T ?? _ambient, dt);
            }

            foreach (var g in _gearLives)
            {
                if (GearContact(g.Coupling) is not { } contact || !_couplings.TryGetValue(g.Coupling, out var c)) continue;
                g.Add(contact.TangentialForce, (g.SideA ? c.A.Speed : c.B.Speed) * dt, dt);
                if (!g.Told && g.Damage >= 1)
                {
                    g.Told = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, g.Part, PhysicsEventKind.Information, EventCodes.GearToothFatigue,
                        $"{g.Name}: diş dibi yorulup çatladı ({g.Revolutions:0} devirde, diş dibi gerilmesi {g.PeakRootStress / 1e6:0.0} MPa'ya dek)",
                        Invariant($"{g.Name}: a tooth cracked at its root by fatigue ({g.Revolutions:0} revolutions, root stress up to {g.PeakRootStress / 1e6:0.0} MPa)"),
                        g.Revolutions, false));
                }
            }

            foreach (var lb in _linearLives)
            {
                var j = lb.Scene;
                if (j.Broken) continue;
                var axis = j.WorldAxis.Normalized();
                var f = j.ReactionForce;
                lb.Add((f - axis * f.Dot(axis)).Length, j.Speed * dt, dt);
                if (!lb.ToldStatic && lb.StaticSafety < 1)
                {
                    lb.ToldStatic = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, lb.Part, PhysicsEventKind.Information, EventCodes.BearingOverloaded,
                        $"{lb.Name}: çubuğa dik yük {lb.PeakLoad:0} N, doğrusal rulmanın statik yük sayısının ({lb.StaticRating:0} N) üstünde: bilyalar çubuğu ezer",
                        Invariant($"{lb.Name}: a load of {lb.PeakLoad:0} N across its rod, over the linear bearing's static rating ({lb.StaticRating:0} N): its balls dent the rod"),
                        lb.PeakLoad, false));
                }

                if (!lb.Told && lb.Damage >= 1)
                {
                    lb.Told = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, lb.Part, PhysicsEventKind.Information, EventCodes.BearingLifeReached,
                        $"{lb.Name}: L10 ömrü doldu ({lb.Travel / 1000:0.##} km yol, ortalama yük {lb.MeanLoad:0} N): on rulmandan biri yorulmuştur",
                        Invariant($"{lb.Name}: its L10 life is used up ({lb.Travel / 1000:0.##} km of travel at a mean load of {lb.MeanLoad:0} N): one bearing in ten has failed by fatigue"),
                        lb.Travel, false));
                }
            }

            foreach (var b in _bearingLives)
            {
                var j = b.Scene;
                if (j.Broken) continue;
                var axis = j.WorldAxis.Normalized();
                var f = j.ReactionForce;
                double axial = f.Dot(axis);
                double radial = (f - axis * axial).Length;
                b.Add(radial, axial, j.Speed * dt, dt);
                if (!b.ToldStatic && b.StaticSafety < 1)
                {
                    b.ToldStatic = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, b.Part, PhysicsEventKind.Information, EventCodes.BearingOverloaded,
                        $"{b.Name}: statik yük {b.PeakStaticLoad:0} N, rulmanın statik yük sayısının ({b.StaticRating:0} N) üstünde: yuvarlanma yolları ezilir",
                        Invariant($"{b.Name}: a static load of {b.PeakStaticLoad:0} N, over the bearing's static rating ({b.StaticRating:0} N): its raceways dent"),
                        b.PeakStaticLoad, false));
                }

                if (!b.Told && b.Damage >= 1)
                {
                    b.Told = true;
                    Scene.Report(new PhysicsEvent(Scene.Time, b.Part, PhysicsEventKind.Information, EventCodes.BearingLifeReached,
                        $"{b.Name}: L10 ömrü doldu ({b.Revolutions / 1e6:0.##} milyon devir, ortalama eşdeğer yük {b.MeanLoad:0} N): on rulmandan biri yorulmuştur",
                        Invariant($"{b.Name}: its L10 life is used up ({b.Revolutions / 1e6:0.##} million revolutions at a mean equivalent load of {b.MeanLoad:0} N): one bearing in ten has failed by fatigue"),
                        b.Revolutions, false));
                }
            }
        }
    }
}
