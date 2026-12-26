using System;
using System.Collections.Generic;
using System.Linq;

namespace RobotTwin.CoreSim.Analysis.Fem
{
    /// <summary>[katman-dayanimi] How a material is weak one way: not at all, between stacked layers, or along its fibres.</summary>
    public enum MaterialGrain
    {
        None,
        Layers,
        Fibres
    }

    /// <summary>
    /// [analysis] Bulk properties for the offline solvers: elasticity (E, ν), strength (yield or
    /// tensile strength for brittle/printed parts), density and thermal data (k, c_p, ε).
    /// Typical handbook values; printed plastics are for 100 % infill along the layers.
    /// </summary>
    public sealed class StructuralMaterial
    {
        public string Name { get; set; } = "PLA";

        /// <summary>Young's modulus (Pa).</summary>
        public double E { get; set; } = 3.5e9;

        /// <summary>Poisson's ratio.</summary>
        public double Nu { get; set; } = 0.36;

        /// <summary>Yield (or tensile) strength (Pa) used for the safety factor.</summary>
        public double Yield { get; set; } = 50e6;

        /// <summary>[fatigue] Ultimate tensile strength (Pa); 0: 1.1 × the yield strength.</summary>
        public double Ultimate
        {
            get => _ultimate > 0 ? _ultimate : 1.1 * Yield;
            set => _ultimate = value;
        }

        private double _ultimate;

        /// <summary>
        /// [gevrek-olcut] What it bears pressed (Pa), of a material that breaks without flowing: then <see cref="Ultimate"/> and this decide its safety
        /// (<see cref="Mechanics.BrittleStrength"/>), not its yield. 0: it flows, as much pressed as pulled.
        /// </summary>
        public double Crushes { get; set; }

        /// <summary>
        /// [kucuk-parca] How even its flaws are (Weibull's modulus m) in a material that breaks at the worst of them: a piece that has a share s of the part
        /// has the worst of fewer, and bears s^(−1/m) times as much. 0: not known, every piece bears what the whole did.
        /// </summary>
        public double Weibull { get; set; }

        /// <summary>[kucuk-parca] The material of a piece that is this share of the part it came off.</summary>
        internal StructuralMaterial OfPiece(double share)
        {
            if (!(Weibull > 0) || !(share > 0 && share < 1)) return this;
            var m = Clone();
            double times = Math.Pow(share, -1 / Weibull);
            (m.Yield, m.Ultimate, m.FatigueStrength) = (Yield * times, Ultimate * times, FatigueStrength * times);
            m.Crushes = Crushes > 0 ? Math.Max(Crushes, m.Ultimate) : 0;
            return m;
        }

        /// <summary>[fatigue] Fully reversed fatigue strength at 10⁷ cycles (Pa); 0: 0.3 × the ultimate strength.</summary>
        public double FatigueStrength
        {
            get => _fatigue > 0 ? _fatigue : 0.3 * Ultimate;
            set => _fatigue = value;
        }

        private double _fatigue;

        /// <summary>[fatigue] Below its fatigue strength the material lasts for ever (steels); otherwise the S-N line goes on.</summary>
        public bool EnduranceLimit { get; set; }

        /// <summary>
        /// [malzeme-editor] A measured S-N curve's Basquin fit σa = σ'f·(2N)^b: the coefficient σ'f (Pa); 0 (with
        /// <see cref="BasquinExponent"/>): the line from 0.9·UTS at 10³ cycles to the fatigue strength at 10⁷.
        /// </summary>
        public double BasquinCoefficient { get; set; }

        /// <summary>[malzeme-editor] The Basquin fit's exponent b (negative); 0: none.</summary>
        public double BasquinExponent { get; set; }

        /// <summary>[malzeme-editor] A measured engineering stress–strain curve (strain, Pa) from the start to the break; null: none (the bilinear model).</summary>
        public IReadOnlyList<(double Strain, double Stress)>? StressStrain { get; set; }

        /// <summary>
        /// [malzeme-editor] The measured curve as true stress against true strain, up to its top (necking):
        /// σt = σ·(1 + ε), εt = ln(1 + ε). Null without one.
        /// </summary>
        public IReadOnlyList<(double Strain, double Stress)>? TrueStressStrain()
        {
            if (StressStrain is not { Count: > 1 } c) return null;
            int top = 0;
            for (int i = 1; i < c.Count; i++)
                if (c[i].Stress > c[top].Stress) top = i;
            return c.Take(top + 1).Select(p => (Math.Log(1 + p.Strain), p.Stress * (1 + p.Strain))).ToList();
        }

        /// <summary>
        /// [canli-mentese] Elongation at break (engineering strain): stretched past it, the material tears. 0: 5 %, a
        /// plastic's. A brittle one (glass, a composite, wood) breaks at about its elastic strain.
        /// </summary>
        public double Elongation
        {
            get => _elongation > 0 ? _elongation : 0.05;
            set => _elongation = value;
        }

        private double _elongation;

        /// <summary>
        /// [d5-4] Its linear hardening modulus H (Pa): past yield its stress grows by H for each unit of plastic strain, from
        /// its yield strength at the yield strain to its ultimate strength at its elongation at break,
        /// H = (σu − σy) / (εb − σy/E). Steel S235 about 0.5 GPa (H/E 0.0024), aluminium 6061-T6 0.3 GPa, PLA 0.1 GPa.
        /// </summary>
        public double Hardening => Math.Max(0, (Ultimate - Yield) / Math.Max(1e-3, Elongation - Yield / E));

        /// <summary>
        /// [fem-plastik] The kinematic share of its hardening, 0…1: 0 the yield surface only grows (isotropic), 1 it only
        /// moves with the flow (Prager's linear kinematic hardening: pulled past its yield, it yields again pushed 2σy below
        /// the stress it reached, the Bauschinger effect); between, both.
        /// </summary>
        public double KinematicShare { get; set; }

        /// <summary>
        /// [canli-mentese] Strain-life (Coffin–Manson): the fatigue ductility coefficient ε'f, the plastic strain amplitude
        /// that lasts one reversal; 0: the true strain at break, ln(1 + elongation).
        /// </summary>
        public double FatigueDuctility
        {
            get => _ductility > 0 ? _ductility : Math.Log(1 + Elongation);
            set => _ductility = value;
        }

        private double _ductility;

        /// <summary>[canli-mentese] Strain-life: the fatigue ductility exponent c, Manson's universal −0.6 unless the material's own is known.</summary>
        public double FatigueDuctilityExponent { get; set; } = -0.6;

        public double Density { get; set; } = 1240;

        /// <summary>Thermal conductivity (W/m·K).</summary>
        public double Conductivity { get; set; } = 0.13;

        /// <summary>Specific heat (J/kg·K).</summary>
        public double SpecificHeat { get; set; } = 1800;

        /// <summary>Surface emissivity (0–1).</summary>
        public double Emissivity { get; set; } = 0.9;

        /// <summary>Linear thermal expansion coefficient (1/K).</summary>
        public double Alpha { get; set; } = 68e-6;

        /// <summary>Glass transition (°C): polymers lose most of their stiffness and strength above it. NaN for metals.</summary>
        public double GlassTransition { get; set; } = double.NaN;

        /// <summary>
        /// [sunme] A measured Norton–Bailey creep law, only with its source named in the material library's documents; null:
        /// none (no library material has one yet). A creep study fills itself from it (<see cref="Studies.StudyCreep.From"/>).
        /// </summary>
        public NortonBailey? Creep { get; set; }

        /// <summary>
        /// [kirilma-mekanigi] Plane-strain fracture toughness K_IC (Pa·√m), only with its source; NaN: none. Library values:
        /// 6061-T6 aluminium 29 MPa·√m (ASM Handbook Vol. 2, 6061-T651); PMMA 1.0 (Ashby and Jones, Engineering Materials 1,
        /// Table 13.1: 0.9–1.4); soda-lime glass 0.75 (the same table: 0.7–0.8). Structural steel at room temperature is on its
        /// upper shelf, where K_IC is not a property: none.
        /// </summary>
        public double FractureToughness { get; set; } = double.NaN;

        /// <summary>
        /// [kirilma-mekanigi] Paris's law da/dN = C·ΔK^m: C in m/cycle for ΔK in MPa·√m (0: none) and m. Library values:
        /// ferrite–pearlite steel C 6.89·10⁻¹², m 3.0 (Barsom and Rolfe, Fracture and Fatigue Control in Structures, R ≈ 0; as
        /// tabulated in Dowling, Mechanical Behavior of Materials, Table 11.2).
        /// </summary>
        public double ParisC { get; set; }

        public double ParisM { get; set; }

        /// <summary>
        /// [kirilma-mekanigi] The threshold ΔK_th (Pa·√m) below which a crack does not grow; NaN: none. Library value:
        /// ferrite–pearlite steel 6.0 MPa·√m at R ≈ 0 (Barsom and Rolfe: 5.5 ksi·√in).
        /// </summary>
        public double ThresholdDeltaK { get; set; } = double.NaN;

        /// <summary>Melting / decomposition temperature (°C): the part flows or chars and no longer holds.</summary>
        public double MeltingPoint { get; set; } = double.NaN;

        /// <summary>Stiffness left above the glass transition (rubbery plateau / glassy modulus).</summary>
        public double RubberyRatio { get; set; } = 0.03;

        /// <summary>Gradual softening below T_g (fraction per kelvin above 25 °C).</summary>
        public double SofteningPerK { get; set; } = 0.004;

        /// <summary>
        /// E(T)/E(25 °C): slow linear softening, then the glass transition as a smooth step (width ±4 K)
        /// down to the rubbery plateau. Metals only soften slowly in the range a robot sees.
        /// </summary>
        public double ModulusFactor(double tempC)
        {
            if (ECurve != null)   // [malzeme-sicaklik] a published curve where there is one
                return !double.IsNaN(MeltingPoint) && tempC >= MeltingPoint ? 0 : ECurve.At(tempC);
            double f = Math.Max(0.2, 1 - SofteningPerK * Math.Max(0, tempC - 25));
            if (double.IsNaN(GlassTransition)) return f;
            double step = 1.0 / (1.0 + Math.Exp((tempC - GlassTransition) / 4.0));
            double g = RubberyRatio + (1 - RubberyRatio) * step;
            if (!double.IsNaN(MeltingPoint) && tempC >= MeltingPoint) g = 0;
            return f * g;
        }

        /// <summary>Yield(T)/Yield(25 °C): follows the stiffness for polymers (glassy → rubbery → melt).</summary>
        public double YieldFactor(double tempC) =>
            YieldCurve == null ? ModulusFactor(tempC) : !double.IsNaN(MeltingPoint) && tempC >= MeltingPoint ? 0 : YieldCurve.At(tempC);

        /// <summary>[malzeme-sicaklik] Ultimate(T)/Ultimate(20 °C): its own curve, else the yield's.</summary>
        public double UltimateFactor(double tempC) => UltimateCurve?.At(tempC) ?? YieldFactor(tempC);

        /// <summary>[malzeme-sicaklik] E against temperature (factors of <see cref="E"/>); null: the softening formula above.</summary>
        public PropertyCurve? ECurve { get; set; }

        /// <summary>[malzeme-sicaklik] Yield strength against temperature; null: it follows E.</summary>
        public PropertyCurve? YieldCurve { get; set; }

        /// <summary>[malzeme-sicaklik] Tensile strength against temperature; null: it follows the yield.</summary>
        public PropertyCurve? UltimateCurve { get; set; }

        /// <summary>[malzeme-sicaklik] Thermal conductivity against temperature; null: constant.</summary>
        public PropertyCurve? ConductivityCurve { get; set; }

        /// <summary>[malzeme-sicaklik] Specific heat against temperature; null: constant.</summary>
        public PropertyCurve? SpecificHeatCurve { get; set; }

        /// <summary>[malzeme-sicaklik] Expansion coefficient (the instantaneous one, dε/dT) against temperature; null: constant.</summary>
        public PropertyCurve? AlphaCurve { get; set; }

        public double ConductivityAt(double tempC) => Conductivity * (ConductivityCurve?.At(tempC) ?? 1);

        public double SpecificHeatAt(double tempC) => SpecificHeat * (SpecificHeatCurve?.At(tempC) ?? 1);

        public double AlphaAt(double tempC) => Alpha * (AlphaCurve?.At(tempC) ?? 1);

        /// <summary>[malzeme-sicaklik] The free thermal strain from one temperature to another, ∫α(T) dT.</summary>
        public double FreeStrain(double fromC, double toC) => Alpha * (AlphaCurve?.Integral(fromC, toC) ?? toC - fromC);

        /// <summary>[malzeme-sicaklik] Whether a temperature is hotter than one of its tables reach (the end value is used there; they start at the room's).</summary>
        public bool OutsideTables(double tempC) =>   // (asked of every part a hundred times a second: no list made for it)
            Past(ECurve, tempC) || Past(YieldCurve, tempC) || Past(UltimateCurve, tempC) || Past(ConductivityCurve, tempC) || Past(SpecificHeatCurve, tempC) || Past(AlphaCurve, tempC);

        private static bool Past(PropertyCurve? curve, double tempC) => curve != null && tempC > curve.High + 1e-9;

        /// <summary>Plain-language state of the material at a temperature.</summary>
        public string StateAt(double tempC)
        {
            if (!double.IsNaN(MeltingPoint) && tempC >= MeltingPoint) return "eriyor";
            if (!double.IsNaN(GlassTransition) && tempC >= GlassTransition) return "yumuşadı";
            if (!double.IsNaN(GlassTransition) && tempC >= GlassTransition - 10) return "yumuşamaya yaklaşıyor";
            return "katı";
        }

        /// <summary>A copy with its properties at a temperature (E, strengths, conductivity, specific heat, expansion), flat there.</summary>
        public StructuralMaterial AtTemperature(double tempC)
        {
            var m = Clone();
            m.E = E * ModulusFactor(tempC);
            m.Yield = Yield * YieldFactor(tempC);
            if (_ultimate > 0) m._ultimate = _ultimate * UltimateFactor(tempC);
            m.Crushes = Crushes * UltimateFactor(tempC);
            m.Conductivity = ConductivityAt(tempC);
            m.SpecificHeat = SpecificHeatAt(tempC);
            m.Alpha = AlphaAt(tempC);
            m.ECurve = m.YieldCurve = m.UltimateCurve = m.ConductivityCurve = m.SpecificHeatCurve = m.AlphaCurve = null;
            return m;
        }

        /// <summary>
        /// [katman-dayanimi] The planes it is weak along: between layers (a print, plywood, MDF) or along its fibres (a wood, a pultruded
        /// carbon). What such a plane bears pulled open and slid along are shares of <see cref="Ultimate"/>; parting it takes <see cref="SplitEnergy"/> (J/m²).
        /// <para>
        /// PLA 27 MPa of 55: a maker's own interlayer test 17 ± 3 (51 along), two others' upright bars 0.77 and 0.89 of the flat ones, printed
        /// upright in a study 14–22. PETG 30 of 53: 47, 50 and 30 ± 5 along the three axes; the makers 18 ± 4, 0.68 and 0.84. ABS 0.52: 47.8 % less
        /// across the layers. Pine: ponderosa at 12 % moisture, 2.9 and 7.8 MPa (Wood Handbook, Table 5–3a). Balsa 0.93 (Table 5–11a, hardwoods,
        /// 10.1·G^1.3) and 2.1 MPa (Table 5–5a). Carbon 40 and 68 MPa, a unidirectional carbon–epoxy ply's. Plywood 2 MPa, its plies' rolling shear;
        /// MDF's internal bond 0.55 MPa (EN 622-5). Nylon 23.0 MPa of 65.0, a maker's own bars. A print's layers part at 0.75–2.4 kJ/m² (PLA, double cantilever beams).
        /// </para>
        /// </summary>
        public MaterialGrain Grain { get; set; }

        public double OpensShare { get; set; } = 1;
        public double SlidesShare { get; set; } = 1;
        public double SplitEnergy { get; set; } = 300;

        /// <summary>
        /// [lif-esnekligi] A fibrous material across its fibres: its modulus there over <see cref="E"/> (1: as stiff every way), its shear modulus along the
        /// fibres over <see cref="E"/>, and how it narrows one way across them when pulled the other. <see cref="E"/> and <see cref="Nu"/> are along them.
        /// [katman-esnekligi] Layers the other way round: <see cref="E"/> and <see cref="Nu"/> are the board's in its plane, the share is its modulus through its
        /// thickness, the shear modulus the one its layers slide over each other with, and the last how it narrows through its thickness when pulled in its plane.
        /// MDF from measured boards of 667 and 786 kg/m³ at 7 % moisture (Ganev and others: E 2226, 59.9 through, G 135.7 MPa, ν 0.32); plywood from its birch
        /// plies' own ratios (Wood Handbook, Table 5–1), half of them each way: E_R over (E_L + E_T)/2, and in its plane ν = 2·ν_LT·E_T/(E_L + E_T).
        /// [kontrplak-kayma] What plywood slides by is measured, not its plies' put together (its veneers are cracked from being peeled): through its layers 155–207
        /// N/mm² beside 6100–11400 bent, birch boards of 9–30 mm (Metsä Wood, EN 789); in its plane 520 beside 7000 (EN 12369-2, 700 kg/m³).
        /// </summary>
        public double AcrossShare { get; set; } = 1;
        public double SlideStiffness { get; set; } = 0.38;
        public double NuAcross { get; set; } = 0.4;

        /// <summary>[kontrplak-kayma] Plies that run two ways: the board's shear modulus in its plane, along them, over <see cref="E"/>; null for one alike all round there.</summary>
        public double? PlaneSlide { get; set; }

        private double _shear = double.NaN;

        /// <summary>
        /// [lif-esnekligi] The material a slender part is of, its length at this cosine to the fibres (or to the way its layers are stacked):
        /// 1/E = c⁴/E∥ + s⁴/E⊥ + c²s²·(1/G − 2ν/E∥), and the
        /// shear modulus of its cross-section's two ways together.
        /// </summary>
        public StructuralMaterial Lengthwise(double cosine)
        {
            if (Grain == MaterialGrain.None || !(AcrossShare < 1)) return this;
            bool layers = Grain == MaterialGrain.Layers;
            double c = Math.Min(1, cosine * cosine), s = 1 - c, slide = E * SlideStiffness;
            double along = layers ? E * AcrossShare : E, across = layers ? E : E * AcrossShare, narrows = (layers ? NuAcross : Nu) / E, round = layers ? Nu : NuAcross;
            var m = Clone();
            m.E = 1 / (c * c / along + s * s / across + c * s * (1 / slide - 2 * narrows));
            // sliding in the plane of the length and the fibres (or the stack), and in the one square to it
            double inPlane = 4 * c * s * (1 / along + 2 * narrows + 1 / across) + (c - s) * (c - s) / slide, square = c / slide + s * (layers && PlaneSlide is { } plane ? 1 / (E * plane) : 2 * (1 + round) / across);
            m._shear = 2 / (inPlane + square);
            return m;
        }

        /// <summary>[katman-dayanimi] A print that is not solid: its walls and its infill bear and give as their share of a solid part's section.</summary>
        public StructuralMaterial Filled(double share)
        {
            if (!(share > 0 && share < 1)) return this;
            var m = Clone();
            double ultimate = Ultimate, fatigue = FatigueStrength;
            (m.E, m.Yield, m._ultimate, m._fatigue) = (E * share, Yield * share, ultimate * share, fatigue * share);
            if (BasquinCoefficient > 0) m.BasquinCoefficient = BasquinCoefficient * share;
            if (StressStrain != null) m.StressStrain = StressStrain.Select(p => (p.Strain, p.Stress * share)).ToList();
            if (!double.IsNaN(FractureToughness)) m.FractureToughness = FractureToughness * share;   // (G_c = K²/E falls with the share too)
            m.SplitEnergy = SplitEnergy * share;
            m.Crushes = Crushes * share;
            m.Density = Density * share;
            return m;
        }

        public double ShearModulus => double.IsNaN(_shear) ? E / (2 * (1 + Nu)) : _shear;
        public double Lame => E * Nu / ((1 + Nu) * (1 - 2 * Nu));
        public double Diffusivity => Conductivity / (Density * SpecificHeat);

        public StructuralMaterial Clone() => (StructuralMaterial)MemberwiseClone();

        private static readonly Dictionary<string, StructuralMaterial> Table = new Dictionary<string, StructuralMaterial>(StringComparer.OrdinalIgnoreCase)
        {
            ["PLA"] = new StructuralMaterial { Grain = MaterialGrain.Layers, OpensShare = 0.5, SlidesShare = 0.5, SplitEnergy = 1000, Name = "PLA", E = 3.5e9, Nu = 0.36, Yield = 50e6, Density = 1240, Conductivity = 0.13, SpecificHeat = 1800, Emissivity = 0.92, Alpha = 68e-6, GlassTransition = 60, MeltingPoint = 160, RubberyRatio = 0.02, Ultimate = 55e6, FatigueStrength = 17e6, Elongation = 0.06 },
            ["ABS"] = new StructuralMaterial { Grain = MaterialGrain.Layers, OpensShare = 0.52, SlidesShare = 0.52, SplitEnergy = 1000, Name = "ABS", E = 2.2e9, Nu = 0.35, Yield = 40e6, Density = 1040, Conductivity = 0.17, SpecificHeat = 1400, Emissivity = 0.92, Alpha = 90e-6, GlassTransition = 105, MeltingPoint = 230, RubberyRatio = 0.01, Ultimate = 42e6, FatigueStrength = 12e6, Elongation = 0.2 },
            ["PETG"] = new StructuralMaterial { Grain = MaterialGrain.Layers, OpensShare = 0.566, SlidesShare = 0.566, SplitEnergy = 1000, Name = "PETG", E = 2.1e9, Nu = 0.38, Yield = 50e6, Density = 1270, Conductivity = 0.2, SpecificHeat = 1200, Emissivity = 0.9, Alpha = 68e-6, GlassTransition = 80, MeltingPoint = 230, RubberyRatio = 0.01, Ultimate = 53e6, FatigueStrength = 15e6, Elongation = 0.25 },
            ["ALÜMİNYUM"] = new StructuralMaterial { FractureToughness = 29e6, Name = "Alüminyum 6061-T6", E = 69e9, Nu = 0.33, Yield = 276e6, Density = 2700, Conductivity = 167, SpecificHeat = 896, Emissivity = 0.1, Alpha = 23e-6, SofteningPerK = 0.0004, MeltingPoint = 582, Ultimate = 310e6, FatigueStrength = 97e6, Elongation = 0.12,
                ECurve = TemperatureCurves.AluminiumE, YieldCurve = TemperatureCurves.AluminiumYield, UltimateCurve = TemperatureCurves.AluminiumUltimate, SpecificHeatCurve = TemperatureCurves.AluminiumSpecificHeat },
            ["ÇELİK"] = new StructuralMaterial { ParisC = 6.89e-12, ParisM = 3.0, ThresholdDeltaK = 6.0e6, Name = "Yapı çeliği S235", E = 200e9, Nu = 0.29, Yield = 235e6, Density = 7850, Conductivity = 50, SpecificHeat = 490, Emissivity = 0.3, Alpha = 12e-6, SofteningPerK = 0.0003, MeltingPoint = 1450, Ultimate = 360e6, FatigueStrength = 180e6, EnduranceLimit = true, Elongation = 0.26,
                ECurve = TemperatureCurves.SteelE, YieldCurve = TemperatureCurves.SteelYield, ConductivityCurve = TemperatureCurves.SteelConductivity, SpecificHeatCurve = TemperatureCurves.SteelSpecificHeat, AlphaCurve = TemperatureCurves.SteelExpansion },
            ["AHŞAP"] = new StructuralMaterial { Grain = MaterialGrain.Fibres, AcrossShare = 0.078, SlideStiffness = 0.075, NuAcross = 0.39, OpensShare = 0.03625, SlidesShare = 0.0975, SplitEnergy = 250, Name = "Ahşap (çam, lif yönü)", E = 9e9, Nu = 0.3, Yield = 40e6, Density = 500, Conductivity = 0.12, SpecificHeat = 1700, Emissivity = 0.9, Alpha = 5e-6, SofteningPerK = 0.002, MeltingPoint = 270, Ultimate = 80e6, FatigueStrength = 24e6, Elongation = 0.01 },
            ["MDF"] = new StructuralMaterial { Grain = MaterialGrain.Layers, AcrossShare = 0.027, SlideStiffness = 0.066, NuAcross = 0.32, OpensShare = 0.0275, SlidesShare = 0.075, SplitEnergy = 50, Name = "MDF", E = 3.5e9, Nu = 0.25, Yield = 18e6, Density = 750, Conductivity = 0.1, SpecificHeat = 1700, Emissivity = 0.9, Alpha = 10e-6, SofteningPerK = 0.002, MeltingPoint = 250, Ultimate = 20e6, FatigueStrength = 6e6, Elongation = 0.01 },
            ["KONTRPLAK"] = new StructuralMaterial { Grain = MaterialGrain.Layers, AcrossShare = 0.149, SlideStiffness = 0.022, PlaneSlide = 0.074, NuAcross = 0.426, OpensShare = 0.05, SlidesShare = 0.05, SplitEnergy = 300, Name = "Kontrplak", E = 8e9, Nu = 0.043, Yield = 35e6, Density = 600, Conductivity = 0.13, SpecificHeat = 1700, Emissivity = 0.9, Alpha = 6e-6, SofteningPerK = 0.002, MeltingPoint = 270, Ultimate = 40e6, FatigueStrength = 12e6, Elongation = 0.01 },
            ["FR4"] = new StructuralMaterial { Name = "FR4", E = 22e9, Nu = 0.14, Yield = 300e6, Density = 1850, Conductivity = 0.3, SpecificHeat = 1100, Emissivity = 0.9, Alpha = 14e-6, GlassTransition = 135, MeltingPoint = 300, RubberyRatio = 0.3, Ultimate = 320e6, FatigueStrength = 96e6, Elongation = 0.02 },
            ["KAUÇUK"] = new StructuralMaterial { Name = "Kauçuk", E = 5e6, Nu = 0.48, Yield = 15e6, Density = 1100, Conductivity = 0.16, SpecificHeat = 2000, Emissivity = 0.92, Alpha = 200e-6, SofteningPerK = 0.003, MeltingPoint = 200, Ultimate = 20e6, FatigueStrength = 6e6, Elongation = 5 },
            ["BALSA"] = new StructuralMaterial { Grain = MaterialGrain.Fibres, AcrossShare = 0.03, SlideStiffness = 0.045, NuAcross = 0.45, OpensShare = 0.066, SlidesShare = 0.15, SplitEnergy = 100, Name = "Balsa (lif yönü)", E = 3.4e9, Nu = 0.3, Yield = 12e6, Density = 160, Conductivity = 0.05, SpecificHeat = 2900, Emissivity = 0.9, Alpha = 4e-6, SofteningPerK = 0.002, MeltingPoint = 270, Ultimate = 14e6, FatigueStrength = 4e6, Elongation = 0.01 },
            ["KARBON"] = new StructuralMaterial { Grain = MaterialGrain.Fibres, AcrossShare = 0.08, SlideStiffness = 0.04, NuAcross = 0.4, OpensShare = 0.0308, SlidesShare = 0.0523, SplitEnergy = 250, Name = "Karbon fiber (pultrüzyon)", E = 110e9, Nu = 0.3, Yield = 1200e6, Density = 1600, Conductivity = 5, SpecificHeat = 800, Emissivity = 0.9, Alpha = 1e-6, GlassTransition = 120, MeltingPoint = 300, RubberyRatio = 0.6, Ultimate = 1300e6, FatigueStrength = 780e6, Elongation = 0.012 },
            ["KURŞUN"] = new StructuralMaterial { Name = "Kurşun", E = 16e9, Nu = 0.44, Yield = 12e6, Density = 11340, Conductivity = 35, SpecificHeat = 130, Emissivity = 0.08, Alpha = 29e-6, SofteningPerK = 0.002, MeltingPoint = 327, Ultimate = 17e6, FatigueStrength = 7e6, Elongation = 0.5 },
            // [gas] bottle PET is biaxially stretched (much stronger than moulded PET); kraft paper tube for airframes.
            ["PET"] = new StructuralMaterial { Name = "PET şişe (çift yönlü gerilmiş)", E = 4e9, Nu = 0.38, Yield = 160e6, Density = 1380, Conductivity = 0.15, SpecificHeat = 1100, Emissivity = 0.9, Alpha = 60e-6, GlassTransition = 75, MeltingPoint = 250, RubberyRatio = 0.02, Ultimate = 180e6, FatigueStrength = 54e6, Elongation = 0.8 },
            ["KARTON"] = new StructuralMaterial { Name = "Karton boru (kraft)", E = 3e9, Nu = 0.3, Yield = 25e6, Density = 700, Conductivity = 0.07, SpecificHeat = 1400, Emissivity = 0.9, Alpha = 10e-6, SofteningPerK = 0.002, MeltingPoint = 230, Ultimate = 30e6, FatigueStrength = 9e6, Elongation = 0.02 },
            ["AKRİLİK"] = new StructuralMaterial { Crushes = 124e6, FractureToughness = 1.0e6, Name = "Akrilik (PMMA)", E = 3.2e9, Nu = 0.37, Yield = 70e6, Density = 1180, Conductivity = 0.19, SpecificHeat = 1470, Emissivity = 0.9, Alpha = 70e-6, GlassTransition = 105, MeltingPoint = 160, RubberyRatio = 0.01, Ultimate = 72e6, FatigueStrength = 18e6, Elongation = 0.04 },
            ["CAM"] = new StructuralMaterial { Weibull = 7, Crushes = 700e6, FractureToughness = 0.75e6, Name = "Cam (soda-kireç)", E = 70e9, Nu = 0.22, Yield = 40e6, Density = 2500, Conductivity = 1.0, SpecificHeat = 840, Emissivity = 0.92, Alpha = 9e-6, GlassTransition = 560, MeltingPoint = 1000, RubberyRatio = 0.01, Ultimate = 45e6, FatigueStrength = 14e6, Elongation = 0.0007 },
            ["BAKIR"] = new StructuralMaterial { Name = "Bakır", E = 117e9, Nu = 0.34, Yield = 70e6, Density = 8960, Conductivity = 400, SpecificHeat = 385, Emissivity = 0.05, Alpha = 17e-6, SofteningPerK = 0.0004, MeltingPoint = 1085, Ultimate = 220e6, FatigueStrength = 76e6, Elongation = 0.45 },
            // [drive] acetal gears, brass nuts and pinions, die-cast (Zamak) bearing housings.
            ["POM"] = new StructuralMaterial { Name = "Asetal (POM)", E = 2.8e9, Nu = 0.35, Yield = 65e6, Density = 1410, Conductivity = 0.31, SpecificHeat = 1470, Emissivity = 0.9, Alpha = 110e-6, SofteningPerK = 0.004, MeltingPoint = 175, Ultimate = 70e6, FatigueStrength = 32e6, Elongation = 0.3 },
            ["İNVAR"] = new StructuralMaterial { Name = "Invar (FeNi36)", E = 141e9, Nu = 0.26, Yield = 276e6, Density = 8050, Conductivity = 10.4, SpecificHeat = 515, Emissivity = 0.3, Alpha = 1.2e-6, SofteningPerK = 0.0003, MeltingPoint = 1427, Ultimate = 448e6, FatigueStrength = 180e6, Elongation = 0.3 },   // [shared] a bimetal strip's low-expansion side
            ["PİRİNÇ"] = new StructuralMaterial { Name = "Pirinç (CuZn39Pb3)", E = 97e9, Nu = 0.34, Yield = 250e6, Density = 8500, Conductivity = 120, SpecificHeat = 380, Emissivity = 0.1, Alpha = 20e-6, SofteningPerK = 0.0004, MeltingPoint = 890, Ultimate = 430e6, FatigueStrength = 150e6, Elongation = 0.15 },
            // [canli-mentese] homopolymer PP, a living hinge's material; its strain-life exponent fitted to the hinge design
            // guides (a moulded hinge 0.2–0.4 mm thick and 1.5 mm long outlasts 10⁶ folds of 180°; none failed in 3·10⁵ in
            // MIT's guide): Manson's universal −0.6 would break it in ten
            ["PP"] = new StructuralMaterial { Name = "Polipropilen (PP)", E = 1.5e9, Nu = 0.42, Yield = 33e6, Density = 905, Conductivity = 0.22, SpecificHeat = 1920, Emissivity = 0.9, Alpha = 100e-6, SofteningPerK = 0.006, MeltingPoint = 165, Ultimate = 35e6, FatigueStrength = 11e6, Elongation = 1.5, FatigueDuctilityExponent = -0.1 },
            ["ÇİNKO"] = new StructuralMaterial { Name = "Çinko döküm (Zamak 3)", E = 85e9, Nu = 0.27, Yield = 210e6, Density = 6600, Conductivity = 113, SpecificHeat = 419, Emissivity = 0.1, Alpha = 27e-6, SofteningPerK = 0.001, MeltingPoint = 385, Ultimate = 280e6, FatigueStrength = 48e6, Elongation = 0.1 },
            // [malzeme-tam] what the contact table knew and this one took for PLA. Nylon: a maker's printed bars, dry (2.33 GPa, 63 and 65 MPa along the
            // layers); it softens little past its glass transition, for a third of it is crystals. PTFE: 0.52 GPa pressed, 25 MPa at its break; it
            // creeps from about 10 MPa on. Foam: EPS of 30 kg/m³ (200 kPa pressed by a tenth, 250 kPa bent).
            ["NAYLON"] = new StructuralMaterial { Grain = MaterialGrain.Layers, OpensShare = 0.45, SlidesShare = 0.45, SplitEnergy = 1000, Name = "Naylon (PA6)", E = 2.33e9, Nu = 0.39, Yield = 63e6, Density = 1140, Conductivity = 0.25, SpecificHeat = 1700, Emissivity = 0.9, Alpha = 90e-6, GlassTransition = 55, MeltingPoint = 188, RubberyRatio = 0.2, Ultimate = 65e6, FatigueStrength = 20e6, Elongation = 1.2 },
            ["PTFE"] = new StructuralMaterial { Name = "PTFE (teflon)", E = 0.52e9, Nu = 0.46, Yield = 10e6, Density = 2200, Conductivity = 0.25, SpecificHeat = 1000, Emissivity = 0.9, Alpha = 120e-6, SofteningPerK = 0.006, MeltingPoint = 327, Ultimate = 25e6, Elongation = 3 },
            ["KÖPÜK"] = new StructuralMaterial { Name = "Köpük (EPS)", E = 10e6, Nu = 0.1, Yield = 200e3, Density = 30, Conductivity = 0.034, SpecificHeat = 1450, Emissivity = 0.9, Alpha = 70e-6, GlassTransition = 95, MeltingPoint = 240, RubberyRatio = 0.01, Ultimate = 250e3, Elongation = 0.03 },
            // [gevrek-olcut] concrete C25/30 (Eurocode 2: 25 MPa pressed, 2.6 pulled, 31 GPa), its toughness from a fracture energy of 138 N/m; porcelain
            // stoneware (35 MPa bent, 67 GPa, ν 0.18), pressed what a porcelain bears at least
            ["BETON"] = new StructuralMaterial { Weibull = 24, Crushes = 25e6, FractureToughness = 2.07e6, Name = "Beton (C25/30)", E = 31e9, Nu = 0.2, Yield = 2.6e6, Density = 2400, Conductivity = 1.4, SpecificHeat = 840, Emissivity = 0.92, Alpha = 10e-6, SofteningPerK = 0.0005, MeltingPoint = 1200, Ultimate = 2.6e6, Elongation = 0.0001 },
            ["SERAMİK"] = new StructuralMaterial { Weibull = 18, Crushes = 200e6, Name = "Seramik (porselen karo)", E = 67e9, Nu = 0.18, Yield = 35e6, Density = 2300, Conductivity = 1.1, SpecificHeat = 764, Emissivity = 0.92, Alpha = 7e-6, SofteningPerK = 0.0002, MeltingPoint = 1200, Ultimate = 35e6, Elongation = 0.0005 }
        };

        /// <summary>
        /// Material for a world object material name (Turkish or ASCII spelling); PLA when unknown. [malzeme-editor] A project
        /// material's name gives the project's material (<see cref="UserMaterials"/>).
        /// </summary>
        public static StructuralMaterial For(string? name) => UserMaterials.Structural(name) ?? Library(name);

        /// <summary>[malzeme-editor] The library's material for a name, never a project's; PLA when unknown.</summary>
        public static StructuralMaterial Library(string? name) =>
            (Table.TryGetValue(Key(name), out var m) || name != null && Shown.TryGetValue(name.Trim(), out m) ? m : Table["PLA"]).Clone();

        /// <summary>[sonuc-malzemesi] The same by the name each is shown with: what a result keeps of its part's material.</summary>
        private static readonly Dictionary<string, StructuralMaterial> Shown = ByShownName();

        private static Dictionary<string, StructuralMaterial> ByShownName()
        {
            var shown = new Dictionary<string, StructuralMaterial>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in Table.Values) shown[m.Name] = m;
            return shown;
        }

        /// <summary>[malzeme-editor] Whether a name is one of the library's materials or spellings (a project material may not take it).</summary>
        public static bool IsLibrary(string? name) => !string.IsNullOrWhiteSpace(name) && (Table.ContainsKey(Key(name)) || Mechanics.Materials.IsLibrary(name));

        /// <summary>
        /// [d2-9] Its loss factor η, the share of a vibration's energy it turns to heat each radian (2π·η a cycle): its own
        /// internal friction, the damping ratio η/2 a flexible body of it rings down with. Typical room-temperature values
        /// (Cremer, Heckl and Petersson, Structure-Borne Sound; Beranek and Vér, Noise and Vibration Control): metals 0.0002–0.002,
        /// glass 0.002, wood 0.01, polymers 0.02–0.05, rubber 0.1.
        /// </summary>
        public static double LossFactorOf(string? name) => Key(UserMaterials.BaseOf(name)) switch
        {
            "ÇELİK" => 0.0006,
            "İNVAR" => 0.0006,
            "ALÜMİNYUM" => 0.0005,
            "PİRİNÇ" => 0.001,
            "BAKIR" => 0.002,
            "ÇİNKO" => 0.003,
            "KURŞUN" => 0.02,
            "CAM" => 0.002,
            "KARBON" => 0.004,
            "FR4" => 0.015,
            "AHŞAP" or "BALSA" or "KONTRPLAK" => 0.01,
            "MDF" or "KARTON" => 0.02,
            "AKRİLİK" => 0.03,
            "POM" => 0.02,
            "PP" => 0.04,
            "PET" => 0.02,
            "KAUÇUK" => 0.1,
            "BETON" => 0.01,
            "SERAMİK" => 0.002,
            _ => 0.03   // PLA, ABS, PETG, nylon and printed plastics
        };

        /// <summary>[mesh-bolge] Whether the table knows the name (or one of its spellings), rather than falling back to PLA.</summary>
        public static bool IsKnown(string? name) => !string.IsNullOrWhiteSpace(name) && (UserMaterials.IsProjectMaterial(name) || Table.ContainsKey(Key(name)));

        /// <summary>
        /// [optics] Refractive index at 589 nm of a material light goes through (soda-lime glass 1.52, acrylic 1.49, a PET
        /// bottle 1.575); 0 for one it does not go through (a printed PETG part scatters it).
        /// </summary>
        public static double RefractiveIndexOf(string? name) => Key(UserMaterials.BaseOf(name)) switch
        {
            "CAM" => 1.52,
            "AKRİLİK" => 1.49,
            "PET" => 1.575,
            _ => 0,
        };

        /// <summary>[kirik-yuzey] The library's name of a material, a project's own by what it is based on.</summary>
        internal static string KeyOf(string? name) => Key(UserMaterials.BaseOf(name));

        // [malzeme-adi] by its letters (Materials.Letters), so every table takes the same spellings
        private static string Key(string? name) => name == null
            ? "PLA"
            : Mechanics.Materials.Letters(name) switch
            {
                "aluminyum" or "alüminyum" or "aluminium" or "aluminum" => "ALÜMİNYUM",
                "çelik" or "celik" or "steel" => "ÇELİK",
                "ahşap" or "ahsap" or "wood" => "AHŞAP",
                "kauçuk" or "kaucuk" or "rubber" => "KAUÇUK",
                "bakir" or "copper" => "BAKIR",
                "acetal" or "asetal" or "delrin" => "POM",
                "pirinç" or "pirinc" or "brass" => "PİRİNÇ",
                "invar" => "İNVAR",
                "çinko" or "cinko" or "zinc" or "zamak" => "ÇİNKO",
                "karbon" or "carbon" or "carbon fibre" or "carbon fiber" => "KARBON",
                "polipropilen" or "polypropylene" => "PP",   // [canli-mentese]
                "kurşun" or "kursun" or "lead" => "KURŞUN",
                "akrilik" or "acrylic" or "pmma" => "AKRİLİK",   // [shared] the contact table's names too
                "cam" or "glass" => "CAM",
                "karton" or "paper" or "cardboard" or "kağit" or "kagit" => "KARTON",
                "kontrplak" or "plywood" => "KONTRPLAK",
                "naylon" or "nylon" => "NAYLON",
                "teflon" => "PTFE",   // [malzeme-tam]
                "köpük" or "kopuk" or "foam" or "sünger" or "sunger" or "eps" => "KÖPÜK",
                "beton" or "concrete" => "BETON",
                "seramik" or "ceramic" or "fayans" or "tile" => "SERAMİK",
                "pcb" => "FR4",
                var k => k.ToUpperInvariant()
            };

        public static IEnumerable<string> Names => Table.Keys;
    }
}
