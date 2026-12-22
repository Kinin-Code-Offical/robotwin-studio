using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// Contact behaviour of a pair of surfaces: Coulomb friction (static and kinetic),
    /// coefficient of restitution, rolling resistance coefficient (C_rr = F_roll / N) and
    /// the effective contact stiffness used to estimate impact forces and durations.
    /// </summary>
    public readonly struct ContactProperties
    {
        public ContactProperties(double staticFriction, double kineticFriction, double restitution, double rollingResistance, double stiffness)
        {
            StaticFriction = Math.Max(0, staticFriction);
            KineticFriction = Math.Max(0, Math.Min(kineticFriction, StaticFriction));
            Restitution = Math.Max(0, Math.Min(1, restitution));
            RollingResistance = Math.Max(0, rollingResistance);
            Stiffness = Math.Max(1, stiffness);
            _wet = 0;
        }

        private readonly double _wet;
        private readonly double _stribeck, _exponent, _viscous;   // [surtunme-ayrinti]

        private ContactProperties(in ContactProperties dry, double wet) : this(dry.StaticFriction, dry.KineticFriction, dry.Restitution, dry.RollingResistance, dry.Stiffness)
        {
            _wet = Math.Max(0, Math.Min(1, wet));
            _stribeck = dry._stribeck;
            _exponent = dry._exponent;
            _viscous = dry._viscous;
        }

        private ContactProperties(in ContactProperties p, double stribeck, double exponent, double viscous)
            : this(p.StaticFriction, p.KineticFriction, p.Restitution, p.RollingResistance, p.Stiffness)
        {
            _wet = p._wet;
            _stribeck = stribeck > 0 && double.IsFinite(stribeck) ? stribeck : 0;
            _exponent = exponent > 0 && double.IsFinite(exponent) ? exponent : 0;
            _viscous = viscous > 0 && double.IsFinite(viscous) ? viscous : 0;
        }

        /// <summary>
        /// [surtunme-ayrinti] The pair's Stribeck speed v_s (m/s): its friction falls from the static to the kinetic as it
        /// slides past it, μ(v) = μk + (μs − μk)·e^(−(v/v_s)^δ) + σv·v. NaN: the scene's (<see cref="PhysicsScene.StickVelocity"/>).
        /// </summary>
        public double StribeckSpeed => _stribeck > 0 ? _stribeck : double.NaN;

        /// <summary>[surtunme-ayrinti] The curve's exponent δ (1–2 measured; 2 unless the pair says).</summary>
        public double StribeckExponent => _exponent > 0 ? _exponent : 2;

        /// <summary>[surtunme-ayrinti] The viscous term σv (s/m): a lubricated pair's friction growing with its sliding speed.</summary>
        public double ViscousFriction => _viscous;

        /// <summary>[surtunme-ayrinti] The same pair with its own Stribeck curve.</summary>
        public ContactProperties WithStribeck(double speed, double exponent = 2, double viscous = 0) => new ContactProperties(this, speed, exponent, viscous);

        /// <summary>[surtunme-ayrinti] Its friction coefficient sliding at <paramref name="speed"/> (m/s), with the scene's Stribeck speed where it has none.</summary>
        public double FrictionAt(double speed, double sceneStribeck)
        {
            double vs = _stribeck > 0 ? _stribeck : sceneStribeck;
            double x = Math.Abs(speed) / Math.Max(vs, 1e-12);
            double d = StribeckExponent;
            return KineticFriction + (StaticFriction - KineticFriction) * Math.Exp(-(d == 2 ? x * x : Math.Pow(x, d))) + _viscous * Math.Abs(speed);
        }

        /// <summary>
        /// [f-islak-surtunme] Its friction wetted by water (a liquid, condensate or dew between the surfaces), as a share of
        /// the dry: the film lubricates the contact (boundary lubrication). 1 when the pair is not known to change.
        /// </summary>
        public double WetFactor => _wet > 0 ? _wet : 1;

        /// <summary>The same pair with its wet friction a share <paramref name="wet"/> of the dry.</summary>
        public ContactProperties WithWet(double wet) => new ContactProperties(this, wet);

        public double StaticFriction { get; }
        public double KineticFriction { get; }
        public double Restitution { get; }
        public double RollingResistance { get; }

        /// <summary>Effective normal contact stiffness (N/m) of the pair (series combination).</summary>
        public double Stiffness { get; }

        /// <summary>Duration of a short elastic impact of mass <paramref name="mass"/> (half period of m on k), seconds.</summary>
        public double ImpactDuration(double mass) => Math.PI * Math.Sqrt(Math.Max(mass, 1e-9) / Stiffness);

        public ContactProperties WithFriction(double mu) => new ContactProperties(mu, mu, Restitution, RollingResistance, Stiffness).WithWet(WetFactor).WithStribeck(_stribeck, _exponent, _viscous);

        public override string ToString() => $"μs={StaticFriction:G3} μk={KineticFriction:G3} e={Restitution:G2} Crr={RollingResistance:G3}";
    }

    /// <summary>A surface/bulk material: generic contact data, stiffness and strength.</summary>
    public sealed class SurfaceMaterial
    {
        public SurfaceMaterial(string name, double staticFriction, double kineticFriction, double restitution, double rollingResistance,
            double stiffness, double yieldStrength, double density)
        {
            Name = name;
            StaticFriction = staticFriction;
            KineticFriction = kineticFriction;
            Restitution = restitution;
            RollingResistance = rollingResistance;
            Stiffness = stiffness;
            YieldStrength = yieldStrength;
            Density = density;
        }

        public string Name { get; }

        /// <summary>Friction against a generic surface (used when a pair is not in the table: μ = √(μa·μb)).</summary>
        public double StaticFriction { get; }

        public double KineticFriction { get; }
        public double Restitution { get; }
        public double RollingResistance { get; }

        /// <summary>Local contact stiffness of a small robot-sized contact patch (N/m).</summary>
        public double Stiffness { get; }

        /// <summary>Tensile/flexural strength (Pa) used for breakage of parts made of this material.</summary>
        public double YieldStrength { get; }

        public double Density { get; }
    }

    /// <summary>
    /// Material table. Values are typical dry-surface engineering figures (friction tables such
    /// as the Engineering ToolBox / Marks' handbook, rolling resistance of small rubber and hard
    /// wheels); pairs that are measured are listed explicitly, other pairs fall back to
    /// μ = √(μa·μb), C_rr = max, stiffness in series. [restitution] A material's e is its coefficient of restitution on a
    /// rigid flat; a pair gives back the energy each side does, in proportion to the share of the impact it takes up (its
    /// compliance, the two in series): e² = (e_a²/k_a + e_b²/k_b)/(1/k_a + 1/k_b). Rubber bounces as rubber on anything
    /// hard, steel on concrete nearer the concrete's.
    /// </summary>
    public static class Materials
    {
        private static readonly Dictionary<string, SurfaceMaterial> ByName = new Dictionary<string, SurfaceMaterial>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<(string, string), ContactProperties> PairTable = new Dictionary<(string, string), ContactProperties>();

        public const string Default = "plastic";

        static Materials()
        {
            //   name        μs    μk    e     Crr     k(N/m)  yield(Pa) ρ(kg/m³)
            // [restitution] a solid rubber ball comes back at 0.75–0.85 from a hard floor (0.60 bounced it to 28 % of its drop)
            M("rubber", 1.00, 0.80, 0.80, 0.012, 3e4, 15e6, 1100, "kauçuk", "kaucuk", "lastik", "tyre", "tire");
            M("asphalt", 0.70, 0.60, 0.40, 0.010, 1e6, 3e6, 2300, "asfalt");
            M("concrete", 0.70, 0.60, 0.40, 0.010, 1e6, 3e6, 2400, "beton");
            M("wood", 0.45, 0.35, 0.45, 0.010, 3e5, 40e6, 600, "ahşap", "ahsap", "plywood", "kontrplak", "parke");
            M("mdf", 0.40, 0.33, 0.40, 0.010, 3e5, 20e6, 750);
            M("paper", 0.45, 0.40, 0.30, 0.010, 2e5, 10e6, 800, "kağıt", "kagit", "cardboard", "karton");
            M("tile", 0.50, 0.40, 0.50, 0.008, 1e6, 30e6, 2300, "fayans", "ceramic", "seramik");
            M("carpet", 0.60, 0.50, 0.10, 0.040, 2e4, 5e6, 300, "halı", "hali");
            M("fabric", 0.55, 0.45, 0.05, 0.030, 1e4, 5e6, 500, "kumaş", "kumas", "cloth", "cotton", "pamuk");   // [kumas-zar] woven cotton
            M("grass", 0.55, 0.45, 0.15, 0.080, 1e4, 1e6, 500, "çim", "cim");
            M("sand", 0.60, 0.50, 0.05, 0.250, 1e4, 1e5, 1600, "kum");
            M("regolith", 0.60, 0.50, 0.05, 0.150, 2e4, 1e5, 1500, "ay tozu");
            M("ice", 0.10, 0.03, 0.20, 0.010, 5e5, 1e6, 917, "buz");
            M("glass", 0.90, 0.40, 0.60, 0.005, 1e6, 50e6, 2500, "cam");
            M("plastic", 0.40, 0.30, 0.45, 0.010, 2e5, 40e6, 1100, "plastik", "generic");
            M("pla", 0.40, 0.30, 0.45, 0.010, 2e5, 50e6, 1240);
            M("petg", 0.40, 0.30, 0.45, 0.010, 2e5, 50e6, 1270);
            M("abs", 0.40, 0.30, 0.45, 0.010, 2e5, 40e6, 1040);
            M("nylon", 0.30, 0.25, 0.45, 0.010, 2e5, 70e6, 1140, "naylon");
            M("acrylic", 0.50, 0.40, 0.50, 0.008, 3e5, 65e6, 1180, "akrilik", "pmma");
            M("fr4", 0.40, 0.30, 0.50, 0.008, 5e5, 300e6, 1850, "pcb");
            M("carbon", 0.40, 0.30, 0.50, 0.008, 8e5, 600e6, 1600, "karbon", "carbon fibre", "carbon fiber");
            M("aluminium", 0.61, 0.47, 0.60, 0.004, 1e6, 270e6, 2700, "aluminum", "alüminyum", "aluminyum");
            // [restitution] a hardened steel ball on a steel block comes back at 0.9–0.95 (the table-tennis ball's test block)
            M("steel", 0.74, 0.57, 0.92, 0.002, 2e6, 350e6, 7850, "çelik", "celik");
            M("brass", 0.50, 0.40, 0.55, 0.003, 1.5e6, 200e6, 8500, "pirinç", "pirinc");
            M("invar", 0.74, 0.57, 0.60, 0.002, 2e6, 276e6, 8050);
            // [shared] the rest of the material list, so their contacts are theirs and not plastic's
            M("copper", 0.53, 0.36, 0.50, 0.003, 1.5e6, 70e6, 8960, "bakır", "bakir");
            M("lead", 0.60, 0.50, 0.15, 0.010, 5e5, 12e6, 11340, "kurşun", "kursun");
            M("balsa", 0.45, 0.35, 0.40, 0.012, 1e5, 12e6, 160);
            M("pet", 0.40, 0.30, 0.45, 0.010, 2e5, 60e6, 1380);   // [shared] a bimetal strip's low-expansion side (FeNi36), on steel's surface
            M("pom", 0.25, 0.20, 0.45, 0.008, 3e5, 65e6, 1410, "asetal", "acetal", "delrin");   // [drive] gears
            M("zinc", 0.60, 0.50, 0.55, 0.003, 1.5e6, 210e6, 6600, "çinko", "cinko", "zamak");   // [drive] cast housings
            M("ptfe", 0.05, 0.04, 0.40, 0.010, 1e5, 20e6, 2200, "teflon");
            M("pp", 0.30, 0.25, 0.45, 0.010, 1.5e5, 33e6, 905, "polipropilen", "polypropylene");   // [canli-mentese] living hinges
            M("foam", 0.60, 0.50, 0.10, 0.050, 2e3, 0.3e6, 30, "köpük", "kopuk", "sünger");

            // [f-islak-surtunme] Water between the surfaces, as a share of the dry friction: a rough, porous surface drains it
            // (a tyre on a wet road keeps about 0.7 of its grip), a smooth hard one is lubricated by it (wet glass, tile and
            // polished metal: 0.3–0.6), plastics barely change, PTFE not at all. Typical values (Engineering ToolBox's friction
            // tables, dry and wet or lubricated; a wet road's 0.4–0.7 against a dry one's 0.8–1.0).
            Wet(0.80, "rubber"); Wet(0.85, "asphalt", "concrete"); Wet(0.60, "wood", "mdf", "balsa"); Wet(1.0, "paper");
            Wet(0.45, "tile"); Wet(0.90, "carpet", "sand", "regolith", "foam"); Wet(0.60, "grass"); Wet(0.35, "ice");
            Wet(0.40, "glass"); Wet(0.85, "plastic", "pla", "petg", "abs", "nylon", "acrylic", "fr4", "carbon", "pet", "pom", "pp");
            Wet(0.60, "aluminium", "steel", "brass", "invar", "copper", "lead", "zinc"); Wet(1.0, "ptfe");

            // Measured / commonly quoted pairs ([restitution] e from the two sides where it is not listed).
            const double Sides = double.NaN;
            //                                              μs    μk    e      Crr
            P("rubber", "asphalt", 0.90, 0.75, Sides, 0.012);
            P("rubber", "concrete", 1.00, 0.80, Sides, 0.010);
            P("rubber", "wood", 0.75, 0.60, Sides, 0.010);
            P("rubber", "mdf", 0.75, 0.60, Sides, 0.010);
            P("rubber", "paper", 0.75, 0.62, Sides, 0.010);
            P("rubber", "tile", 0.70, 0.55, Sides, 0.008);
            P("rubber", "carpet", 0.90, 0.70, 0.20, 0.040);
            P("rubber", "grass", 0.55, 0.45, 0.20, 0.080);
            P("rubber", "sand", 0.60, 0.50, 0.10, 0.250);
            P("rubber", "regolith", 0.60, 0.50, 0.10, 0.150);
            P("rubber", "ice", 0.15, 0.08, Sides, 0.010);
            P("rubber", "steel", 0.70, 0.55, Sides, 0.006);
            P("rubber", "aluminium", 0.65, 0.50, Sides, 0.006);
            P("rubber", "glass", 0.90, 0.70, Sides, 0.006);
            P("rubber", "rubber", 1.15, 1.00, Sides, 0.015);
            P("pla", "wood", 0.40, 0.30, 0.45, 0.010);
            P("pla", "pla", 0.35, 0.25, 0.45, 0.010);
            P("abs", "wood", 0.40, 0.30, 0.45, 0.010);
            P("aluminium", "steel", 0.61, 0.47, Sides, 0.002);
            P("aluminium", "aluminium", 1.05, 0.95, 0.60, 0.002);
            P("steel", "steel", 0.74, 0.57, Sides, 0.001);
            P("steel", "ice", 0.03, 0.01, Sides, 0.001);
            P("steel", "wood", 0.45, 0.35, Sides, 0.004);
            P("steel", "concrete", 0.55, 0.45, Sides, 0.003);
            P("steel", "ptfe", 0.04, 0.04, Sides, 0.002);
            P("steel", "glass", 0.60, 0.40, Sides, 0.002);
            P("wood", "wood", 0.50, 0.30, 0.50, 0.008);
            P("wood", "concrete", 0.62, 0.50, 0.45, 0.008);
            P("glass", "glass", 0.90, 0.40, 0.70, 0.003);
            P("ice", "ice", 0.10, 0.03, 0.20, 0.005);
            P("ptfe", "ptfe", 0.04, 0.04, 0.40, 0.005);

            int n = List.Count;
            Matrix = new ContactProperties[n * n];
            for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                Matrix[i * n + j] = Compute(List[i].Name, List[j].Name);
        }

        private static readonly List<SurfaceMaterial> List = new List<SurfaceMaterial>();
        private static readonly Dictionary<string, int> IndexByName = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly ContactProperties[] Matrix;

        private static void M(string name, double us, double uk, double e, double crr, double k, double yield, double rho, params string[] aliases)
        {
            var m = new SurfaceMaterial(name, us, uk, e, crr, k, yield, rho);
            ByName[name] = m;
            IndexByName[name] = List.Count;
            List.Add(m);
            Aliases[name] = name;
            foreach (var a in aliases) Aliases[Letters(a)] = name;
        }

        /// <summary>Index of a material (for fast pair lookups); unknown names map to "plastic".</summary>
        public static int IndexOf(string? name) => IndexByName[Canonical(name)];

        /// <summary>Contact properties by material index.</summary>
        public static ContactProperties Pair(int a, int b) => Matrix[a * List.Count + b];

        public static string NameOf(int index) => List[index].Name;

        private static readonly Dictionary<string, double> WaterFactor = new Dictionary<string, double>(StringComparer.Ordinal);

        private static void Wet(double share, params string[] names)
        {
            foreach (var n in names) WaterFactor[n] = share;
        }

        /// <summary>[f-islak-surtunme] A pair's wet share of its dry friction: the two sides' together (√(wa·wb)).</summary>
        private static double WetShare(string a, string b) =>
            Math.Sqrt((WaterFactor.TryGetValue(a, out var wa) ? wa : 1) * (WaterFactor.TryGetValue(b, out var wb) ? wb : 1));

        private static void P(string a, string b, double us, double uk, double e, double crr)
        {
            var ma = ByName[a];
            var mb = ByName[b];
            var props = new ContactProperties(us, uk, double.IsNaN(e) ? Bounce(ma, mb) : e, crr, Series(ma.Stiffness, mb.Stiffness)).WithWet(WetShare(a, b));
            PairTable[(a, b)] = props;
            PairTable[(b, a)] = props;
        }

        private static double Series(double a, double b) => a * b / (a + b);

        /// <summary>
        /// [restitution] A pair's coefficient of restitution: each side gives back e² of the energy it stores, and two springs
        /// in series store it in proportion to their compliance.
        /// </summary>
        private static double Bounce(SurfaceMaterial a, SurfaceMaterial b)
        {
            double ca = 1 / a.Stiffness, cb = 1 / b.Stiffness;
            return Math.Sqrt((a.Restitution * a.Restitution * ca + b.Restitution * b.Restitution * cb) / (ca + cb));
        }

        /// <summary>
        /// [malzeme-adi] A material's name in small letters with one i for Turkish's two, however it is written: "BAKIR", "Bakır" and "bakir"
        /// are one. The invariant culture leaves İ and ı as they are, so "PİRİNÇ" was no brass to one table and "Bakır" no copper to another:
        /// the part became PLA, with its weight, strength, heat and melting at 160 °C.
        /// </summary>
        internal static string Letters(string? name)
        {
            if (name == null) return string.Empty;
            bool plain = true;
            foreach (char c in name) plain &= c >= '!' && c <= '~' && !(c >= 'A' && c <= 'Z');
            return plain ? name : name.Trim().Replace('İ', 'i').Replace('ı', 'i').ToLowerInvariant();
        }

        public static IEnumerable<string> Names => ByName.Keys;

        /// <summary>Canonical material name (aliases, Turkish names and case are accepted); unknown → "plastic".</summary>
        public static string Canonical(string? name)
        {
            name = Analysis.Fem.UserMaterials.BaseOf(name);   // [malzeme-editor] a project material touches as its base does
            if (string.IsNullOrWhiteSpace(name)) return Default;
            return Aliases.TryGetValue(Letters(name), out var c) ? c : Default;
        }

        public static bool IsKnown(string? name) => IsLibrary(Analysis.Fem.UserMaterials.BaseOf(name));

        /// <summary>[malzeme-editor] Whether the surface table knows the name itself (not through a project material).</summary>
        public static bool IsLibrary(string? name) => !string.IsNullOrWhiteSpace(name) && Aliases.ContainsKey(Letters(name));

        public static SurfaceMaterial Get(string? name) => ByName[Canonical(name)];

        /// <summary>Contact properties of two materials.</summary>
        public static ContactProperties Pair(string? a, string? b) => Pair(IndexOf(a), IndexOf(b));

        private static ContactProperties Compute(string ca, string cb)
        {
            if (PairTable.TryGetValue((ca, cb), out var p)) return p;
            var ma = ByName[ca];
            var mb = ByName[cb];
            return new ContactProperties(Math.Sqrt(ma.StaticFriction * mb.StaticFriction), Math.Sqrt(ma.KineticFriction * mb.KineticFriction),
                Bounce(ma, mb), Math.Max(ma.RollingResistance, mb.RollingResistance), Series(ma.Stiffness, mb.Stiffness)).WithWet(WetShare(ca, cb));
        }

        /// <summary>True when the pair comes from the measured table rather than the mixing rule.</summary>
        public static bool IsTabulated(string? a, string? b) => PairTable.ContainsKey((Canonical(a), Canonical(b)));
    }
}
