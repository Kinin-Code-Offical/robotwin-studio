using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[liquid] A liquid's physical properties at room temperature (20 °C).</summary>
    public sealed class LiquidKind
    {
        public LiquidKind(string id, string name, double density, double viscosity, double surfaceTension, uint color, double opacity, double specificHeat = 4182, double viscosityActivation = 1790,
            double thermalExpansion = double.NaN, double boilingPoint = double.PositiveInfinity, double latentHeat = 0,
            string? vapour = null, double molarMass = 0, double antoineA = double.NaN, double antoineB = 0, double antoineC = 0,
            double vapourFactor = 1, double vapourDiffusivity = 2.5e-5, double criticalTemperature = double.NaN)
        {
            Vapour = vapour;
            MolarMass = molarMass;
            _antoineA = antoineA;
            _antoineB = antoineB;
            _antoineC = antoineC;
            _vapourFactor = vapourFactor;
            VapourDiffusivity = vapourDiffusivity;
            CriticalTemperature = criticalTemperature;
            SpecificHeat = specificHeat;
            ViscosityActivation = viscosityActivation;
            ThermalExpansion = thermalExpansion;
            BoilingPoint = boilingPoint;
            LatentHeat = latentHeat;
            Id = id;
            Name = name;
            Density = density;
            Viscosity = viscosity;
            SurfaceTension = surfaceTension;
            Color = color;
            Opacity = opacity;
        }

        public string Id { get; }

        /// <summary>Name shown in the app (Turkish).</summary>
        public string Name { get; }

        /// <summary>Density ρ (kg/m³).</summary>
        public double Density { get; }

        /// <summary>Dynamic viscosity μ (Pa·s).</summary>
        public double Viscosity { get; }

        /// <summary>Surface tension against air σ (N/m).</summary>
        public double SurfaceTension { get; }

        /// <summary>
        /// [d4-6] Its surface tension at a temperature (N/m), held from −20 °C up to its boiling point (250 °C at most). Water
        /// and what is mostly water follow the IAPWS equation (2014), 235.8 mN/m·τ^1.256·(1 − 0.625·τ), τ = 1 − T/647.096 K,
        /// scaled to their own value at 20 °C (72.74 mN/m at 20 °C, 58.91 at 100 °C); the others fall by their measured slope:
        /// ethanol 0.083 mN/m per kelvin (Vázquez et al. 1995), glycerol 0.060 (Takamura et al. 2012), an oil and honey about
        /// 0.06.
        /// </summary>
        public double SurfaceTensionAt(double tempC)
        {
            double t = Math.Max(-20, Math.Min(Math.Min(BoilingPoint, 250), tempC));
            if (Vapour == "water") return SurfaceTension * Iapws(t) / Iapws(20);
            double slope = Id switch { "ethanol" => 0.0832e-3, "glycerol" => 0.0598e-3, _ => 0.06e-3 };
            return Math.Max(0.1 * SurfaceTension, SurfaceTension - slope * (t - 20));
        }

        private static double Iapws(double tempC)
        {
            double tau = 1 - (tempC + 273.15) / 647.096;
            return 0.2358 * Math.Pow(tau, 1.256) * (1 - 0.625 * tau);
        }

        /// <summary>[shared] Specific heat c_p (J/kg·K): how much heat the liquid holds.</summary>
        public double SpecificHeat { get; }

        /// <summary>
        /// [shared] How fast the viscosity falls with temperature: B (K) in Andrade's μ(T) = μ(20 °C)·e^(B·(1/T − 1/293.15)),
        /// fitted to the handbook's values (water 1.002 → 0.355 mPa·s from 20 to 80 °C; glycerol 1.41 → 0.284 Pa·s 20 → 40 °C;
        /// honey's ~90 kJ/mol).
        /// </summary>
        public double ViscosityActivation { get; }

        /// <summary>[shared] The dynamic viscosity at a temperature (Pa·s), held from −20 °C (no freezing) up to its boiling point (250 °C at most).</summary>
        public double ViscosityAt(double tempC)
        {
            double t = Math.Max(-20, Math.Min(Math.Min(BoilingPoint, 250), tempC)) + 273.15;
            return Viscosity * Math.Exp(ViscosityActivation * (1 / t - 1 / 293.15));
        }

        /// <summary>
        /// [shared] Its volumetric thermal expansion about 20 °C (1/K): ethanol's 1.09e-3, an oil's ~7e-4. NaN for water's own
        /// curve, whose expansion grows from nothing at 4 °C (water, sea water and milk follow it).
        /// </summary>
        public double ThermalExpansion { get; }

        /// <summary>[shared] Where it boils at sea-level pressure (°C); +∞ for one that smokes or breaks down first (an oil, honey).</summary>
        public double BoilingPoint { get; }

        /// <summary>[shared] Its latent heat of vaporisation (J/kg): what boils a kilogram away at its boiling point.</summary>
        public double LatentHeat { get; }

        /// <summary>[shared] What it gives off as vapour ("water", "ethanol"); null for one that hardly evaporates here (an oil).</summary>
        public string? Vapour { get; }

        /// <summary>[shared] Its vapour's molar mass (kg/mol).</summary>
        public double MolarMass { get; }

        /// <summary>[shared] Its vapour's diffusivity in air at 25 °C and 1 atm (m²/s).</summary>
        public double VapourDiffusivity { get; }

        /// <summary>[shared] Its critical temperature (°C), where its latent heat falls to nothing (Watson).</summary>
        public double CriticalTemperature { get; }

        private readonly double _antoineA, _antoineB, _antoineC, _vapourFactor;

        /// <summary>
        /// [shared] Its vapour pressure (Pa): Antoine's log₁₀(p/mmHg) = A − B/(C + T) (water 1–100 °C, and its own set above;
        /// ethanol), times what its solutes leave (Raoult: sea water 0.981, milk 0.99); 0 for one without a vapour.
        /// </summary>
        public double VapourPressure(double tempC)
        {
            if (Vapour == null || double.IsNaN(_antoineA)) return 0;
            var (a, b, c) = Vapour == "water" && tempC > 100 ? (8.14019, 1810.94, 244.485) : (_antoineA, _antoineB, _antoineC);
            return _vapourFactor * 133.322 * Math.Pow(10, a - b / (c + tempC));
        }

        /// <summary>[shared] Its saturated vapour's density at a temperature (kg/m³): p·M/(R·T).</summary>
        public double VapourDensity(double tempC) => VapourPressure(tempC) * MolarMass / (8.314462 * (tempC + 273.15));

        /// <summary>[shared] Where it boils at a pressure (°C): where its vapour pressure meets it; its own boiling point without a vapour.</summary>
        public double BoilingPointAt(double pressurePa)
        {
            if (Vapour == null || double.IsNaN(_antoineA) || !(pressurePa > 0)) return BoilingPoint;
            double log = Math.Log10(pressurePa / (133.322 * _vapourFactor));
            double t = _antoineB / (_antoineA - log) - _antoineC;
            if (Vapour == "water" && t > 100) t = 1810.94 / (8.14019 - log) - 244.485;
            return t;
        }

        /// <summary>[shared] Its latent heat at a temperature (J/kg), Watson's L·((Tc − T)/(Tc − Tb))^0.38 (water 2.49 MJ/kg at 20 °C, steam tables 2.454).</summary>
        public double LatentHeatAt(double tempC)
        {
            if (double.IsNaN(CriticalTemperature) || double.IsInfinity(BoilingPoint)) return LatentHeat;
            double tc = CriticalTemperature + 273.15, tb = BoilingPoint + 273.15, t = Math.Min(tempC + 273.15, tc - 1);
            return LatentHeat * Math.Pow((tc - t) / (tc - tb), 0.38);
        }

        /// <summary>
        /// [shared] Its density at a temperature (kg/m³): water's by Kell's (1975) equation, 998.2 at 20 °C and 971.8 at 80 °C
        /// (within 0.01 % of the tables from 0 to 100 °C), scaled to the kind's own at 20 °C; the others as 1/(1 + β·(T − 20)).
        /// Held from 0 °C (−20 °C for those without water's curve) up to its boiling point (250 °C at most).
        /// </summary>
        public double DensityAt(double tempC)
        {
            double top = Math.Min(BoilingPoint, 250);
            if (double.IsNaN(ThermalExpansion)) return Density * (WaterDensity(Math.Max(0, Math.Min(Math.Min(top, 150), tempC))) / WaterDensity(20));   // exactly its own at 20 °C
            return Density / (1 + ThermalExpansion * (Math.Max(-20, Math.Min(top, tempC)) - 20));
        }

        /// <summary>Pure water's density (kg/m³), Kell 1975, 0 … 150 °C.</summary>
        public static double WaterDensity(double t) =>
            (999.83952 + 16.945176 * t - 7.9870401e-3 * t * t - 46.170461e-6 * t * t * t + 105.56302e-9 * t * t * t * t - 280.54253e-12 * t * t * t * t * t)
            / (1 + 16.879850e-3 * t);

        /// <summary>Kinematic viscosity ν = μ/ρ (m²/s).</summary>
        public double KinematicViscosity => Viscosity / Density;

        /// <summary>Body colour (0xRRGGBB) of a thick layer, for drawing.</summary>
        public uint Color { get; }

        /// <summary>How much light a 1 cm layer stops (0 = clear, 1 = opaque), for drawing.</summary>
        public double Opacity { get; }

        /// <summary>[optics] Refractive index at 589 nm and 20 °C: how much light bends going into it (water 1.333).</summary>
        public double RefractiveIndex => Id switch
        {
            "seawater" => 1.339,
            "ethanol" => 1.361,
            "milk" => 1.35,
            "oil" => 1.474,
            "glycerol" => 1.473,
            "honey" => 1.49,
            _ => 1.333,
        };

        // Handbook values (CRC Handbook of Chemistry and Physics; Engineering Toolbox) at 20 °C.
        // [shared] β, boiling point and latent heat from the handbook: water 100 °C, 2.257 MJ/kg; ethanol 1.09e-3/K, 78.4 °C,
        // 0.846 MJ/kg; sea water 100.6 °C and milk 100.2 °C (their water boils); sunflower oil ~7e-4/K and honey ~5e-4/K smoke or
        // caramelise before they boil; glycerol 5.0e-4/K, 290 °C, 0.97 MJ/kg.
        // [shared] their vapour: Antoine's A, B, C (mmHg, °C), the vapour's molar mass and diffusivity in air, the critical point
        public static readonly LiquidKind Water = new LiquidKind("water", "Su", 998.2, 1.002e-3, 0.0728, 0x3F8FC9, 0.04, 4182, 1790, double.NaN, 100, 2.257e6,
            "water", 0.018015, 8.07131, 1730.63, 233.426, 1, 2.5e-5, 373.95);
        public static readonly LiquidKind SeaWater = new LiquidKind("seawater", "Deniz suyu", 1024.8, 1.08e-3, 0.0735, 0x2E8A9E, 0.06, 3993, 1790, double.NaN, 100.6, 2.26e6,
            "water", 0.018015, 8.07131, 1730.63, 233.426, 0.981, 2.5e-5, 373.95);
        public static readonly LiquidKind Ethanol = new LiquidKind("ethanol", "Etil alkol", 789.3, 1.20e-3, 0.0223, 0xE8F2F7, 0.02, 2440, 1730, 1.09e-3, 78.4, 0.846e6,
            "ethanol", 0.04607, 8.20417, 1642.89, 230.300, 1, 1.19e-5, 240.9);
        public static readonly LiquidKind Milk = new LiquidKind("milk", "Süt", 1030, 2.0e-3, 0.045, 0xF4F1E8, 0.97, 3930, 2000, double.NaN, 100.2, 2.26e6,
            "water", 0.018015, 8.07131, 1730.63, 233.426, 0.99, 2.5e-5, 373.95);
        public static readonly LiquidKind Oil = new LiquidKind("oil", "Ayçiçek yağı", 919, 0.0558, 0.0335, 0xE3B53A, 0.35, 1970, 3050, 7.0e-4);
        public static readonly LiquidKind Glycerol = new LiquidKind("glycerol", "Gliserin", 1261, 1.41, 0.0634, 0xF2F2E6, 0.05, 2430, 7350, 5.0e-4, 290, 0.97e6);
        public static readonly LiquidKind Honey = new LiquidKind("honey", "Bal", 1420, 10, 0.050, 0xC98A1A, 0.6, 2300, 10800, 5.0e-4);

        /// <summary>
        /// [sivi-karismaz] The tension of the face between two liquids (N/m): none between those that mix, all but the oil here. Sunflower oil on water: 25.7 mN/m
        /// purified (doi 10.3390/pr8091082), 26.6 ± 0.5 at 25 °C by a hanging drop (doi 10.3390/pr9112002).
        /// </summary>
        public static double TensionBetween(LiquidKind a, LiquidKind b) => a == b || (a == Oil) == (b == Oil) ? 0 : 0.026;

        public static IReadOnlyList<LiquidKind> All { get; } = new[] { Water, SeaWater, Ethanol, Milk, Oil, Glycerol, Honey };

        public static LiquidKind Find(string? id)
        {
            foreach (var k in All)
                if (string.Equals(k.Id, id, StringComparison.OrdinalIgnoreCase) || string.Equals(k.Name, id, StringComparison.OrdinalIgnoreCase))
                    return k;
            return Water;
        }
    }
}
