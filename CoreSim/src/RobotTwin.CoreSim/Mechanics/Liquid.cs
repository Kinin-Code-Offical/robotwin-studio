using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>[liquid] A liquid's physical properties at room temperature (20 °C).</summary>
    public sealed class LiquidKind
    {
        public LiquidKind(string id, string name, double density, double viscosity, double surfaceTension, uint color, double opacity, double specificHeat = 4182, double viscosityActivation = 1790,
            double thermalExpansion = double.NaN, double boilingPoint = double.PositiveInfinity, double latentHeat = 0)
        {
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

        // Handbook values (CRC Handbook of Chemistry and Physics; Engineering Toolbox) at 20 °C.
        // [shared] β, boiling point and latent heat from the handbook: water 100 °C, 2.257 MJ/kg; ethanol 1.09e-3/K, 78.4 °C,
        // 0.846 MJ/kg; sea water 100.6 °C and milk 100.2 °C (their water boils); sunflower oil ~7e-4/K and honey ~5e-4/K smoke or
        // caramelise before they boil; glycerol 5.0e-4/K, 290 °C, 0.97 MJ/kg.
        public static readonly LiquidKind Water = new LiquidKind("water", "Su", 998.2, 1.002e-3, 0.0728, 0x3F8FC9, 0.04, 4182, 1790, double.NaN, 100, 2.257e6);
        public static readonly LiquidKind SeaWater = new LiquidKind("seawater", "Deniz suyu", 1024.8, 1.08e-3, 0.0735, 0x2E8A9E, 0.06, 3993, 1790, double.NaN, 100.6, 2.26e6);
        public static readonly LiquidKind Ethanol = new LiquidKind("ethanol", "Etil alkol", 789.3, 1.20e-3, 0.0223, 0xE8F2F7, 0.02, 2440, 1730, 1.09e-3, 78.4, 0.846e6);
        public static readonly LiquidKind Milk = new LiquidKind("milk", "Süt", 1030, 2.0e-3, 0.045, 0xF4F1E8, 0.97, 3930, 2000, double.NaN, 100.2, 2.26e6);
        public static readonly LiquidKind Oil = new LiquidKind("oil", "Ayçiçek yağı", 919, 0.0558, 0.0335, 0xE3B53A, 0.35, 1970, 3050, 7.0e-4);
        public static readonly LiquidKind Glycerol = new LiquidKind("glycerol", "Gliserin", 1261, 1.41, 0.0634, 0xF2F2E6, 0.05, 2430, 7350, 5.0e-4, 290, 0.97e6);
        public static readonly LiquidKind Honey = new LiquidKind("honey", "Bal", 1420, 10, 0.050, 0xC98A1A, 0.6, 2300, 10800, 5.0e-4);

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
