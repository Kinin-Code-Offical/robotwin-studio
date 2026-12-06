using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [disli-temas] A pair of standard spur gears in mesh (20° pressure angle, addendum m, at their standard centre
    /// distance): its contact ratio, the Hertzian stress where the teeth touch and the power the teeth's sliding takes.
    /// <list type="bullet">
    /// <item>Contact ratio εα = [√(ra1² − rb1²) + √(ra2² − rb2²) − a·sin α] / (π·m·cos α).</item>
    /// <item>Contact stress, ISO 6336-2's nominal σH0 = ZH·ZE·Zε·√(Ft/(d1·b)·(u + 1)/u): ZH = √(2/(cos²α·tan α)) the
    /// zone factor, ZE = √(1/(π·((1 − ν1²)/E1 + (1 − ν2²)/E2))) the elasticity factor, Zε = √((4 − εα)/3) the contact
    /// ratio's. Without Zε it is Hertz's stress between two cylinders of the flanks' radii at the pitch point,
    /// ρ = r·sin α, under the normal load Ft/cos α.</item>
    /// <item>Efficiency η = 1 − μ·HV with Ohlendorf's loss factor HV = π·(u + 1)/(z1·u)·(1 − εα + ε1² + ε2²), ε1 and ε2
    /// the addendum contact ratios of the two gears: the sliding friction μ of the flanks, the load shared between two
    /// pairs where two are in mesh.</item>
    /// </list>
    /// </summary>
    public sealed class GearMesh
    {
        public const double PressureAngle = 20 * Math.PI / 180;

        public GearMesh(double module, int teeth1, int teeth2, double faceWidth)
        {
            Module = module;
            Teeth1 = Math.Max(1, teeth1);
            Teeth2 = Math.Max(1, teeth2);
            FaceWidth = faceWidth;
        }

        public double Module { get; }
        public int Teeth1 { get; }
        public int Teeth2 { get; }
        public double FaceWidth { get; }

        /// <summary>Gear ratio u = z2/z1 (≥ 1 with the pinion first).</summary>
        public double Ratio => (double)Teeth2 / Teeth1;

        public double Pitch1 => Module * Teeth1 / 2;
        public double Pitch2 => Module * Teeth2 / 2;
        public double CentreDistance => Pitch1 + Pitch2;

        /// <summary>The addendum contact ratios ε1, ε2 (each gear's share of the path of contact, in base pitches) and εα = ε1 + ε2.</summary>
        public (double E1, double E2, double Total) ContactRatio
        {
            get
            {
                double a = PressureAngle, pb = Math.PI * Module * Math.Cos(a);
                double rb1 = Pitch1 * Math.Cos(a), rb2 = Pitch2 * Math.Cos(a), ra1 = Pitch1 + Module, ra2 = Pitch2 + Module;
                double e1 = (Math.Sqrt(ra1 * ra1 - rb1 * rb1) - Pitch1 * Math.Sin(a)) / pb;
                double e2 = (Math.Sqrt(ra2 * ra2 - rb2 * rb2) - Pitch2 * Math.Sin(a)) / pb;
                return (e1, e2, e1 + e2);
            }
        }

        /// <summary>The elasticity factor ZE (√Pa) of the two gears' materials.</summary>
        public static double ElasticityFactor(double e1, double nu1, double e2, double nu2) =>
            Math.Sqrt(1 / (Math.PI * ((1 - nu1 * nu1) / e1 + (1 - nu2 * nu2) / e2)));

        /// <summary>The zone factor ZH of a spur gear at its standard pressure angle.</summary>
        public static double ZoneFactor => Math.Sqrt(2 / (Math.Cos(PressureAngle) * Math.Cos(PressureAngle) * Math.Tan(PressureAngle)));

        /// <summary>
        /// The nominal contact stress σH0 (Pa) under the tangential force <paramref name="tangentialForce"/> (N) at the pitch
        /// circle, by ISO 6336-2 (with the contact ratio's factor Zε; without it, Hertz at the pitch point).
        /// </summary>
        public double ContactStress(double tangentialForce, double e1, double nu1, double e2, double nu2, bool contactRatioFactor = true)
        {
            double u = Ratio, d1 = 2 * Pitch1;
            double ze = ElasticityFactor(e1, nu1, e2, nu2), zeps = contactRatioFactor ? Math.Sqrt((4 - ContactRatio.Total) / 3) : 1;
            return ZoneFactor * ze * zeps * Math.Sqrt(Math.Abs(tangentialForce) / (d1 * FaceWidth) * (u + 1) / u);
        }

        /// <summary>Ohlendorf's tooth loss factor HV.</summary>
        public double LossFactor
        {
            get
            {
                var (e1, e2, ea) = ContactRatio;
                double u = Ratio;
                return Math.PI * (u + 1) / (Teeth1 * u) * (1 - ea + e1 * e1 + e2 * e2);
            }
        }

        /// <summary>The share of the power the mesh passes on at a flank friction <paramref name="mu"/>: 1 − μ·HV.</summary>
        public double Efficiency(double mu = FlankFriction) => Math.Max(0, 1 - mu * LossFactor);

        /// <summary>A lubricated steel or brass flank pair's mean sliding friction (oil-lubricated spur gears: 0.04–0.08).</summary>
        public const double FlankFriction = 0.06;
    }
}
