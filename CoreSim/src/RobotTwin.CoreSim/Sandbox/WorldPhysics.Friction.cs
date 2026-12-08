using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [surtunme-ayrinti] A pair of materials' friction as the world sets it: static and kinetic, and its Stribeck curve
    /// μ(v) = μk + (μs − μk)·e^(−(v/v_s)^δ) + σv·v. An unset μs or μk keeps the material table's; [dr-sifir-surtunme] an
    /// explicit 0 is frictionless (it used to fall back to the table: a frictionless incline slid at 0.59 m/s², not 3.35).
    /// Unset Stribeck values keep the scene's (v_s, δ = 2).
    /// </summary>
    public sealed class FrictionPair
    {
        /// <summary>The two materials (world material names, "ÇELİK", "AHŞAP", or the table's).</summary>
        public string A { get; set; } = "";
        public string B { get; set; } = "";

        /// <summary>μs; null: the material table's.</summary>
        public double? StaticFriction { get; set; }

        /// <summary>μk; null: the table's (at most μs when μs is set).</summary>
        public double? KineticFriction { get; set; }

        /// <summary>Stribeck speed v_s (m/s); 0: the scene's.</summary>
        public double StribeckSpeed { get; set; }

        /// <summary>The curve's exponent δ; 0: 2.</summary>
        public double StribeckExponent { get; set; }

        /// <summary>Viscous term σv (s/m) of a lubricated pair.</summary>
        public double Viscous { get; set; }

        /// <summary>The pair's contact: the table's with these values over it.</summary>
        public ContactProperties Over(ContactProperties table)
        {
            double us = StaticFriction is double s && s >= 0 ? s : table.StaticFriction;
            double uk = KineticFriction is double k && k >= 0 ? k : StaticFriction is double ? System.Math.Min(table.KineticFriction, us) : table.KineticFriction;
            return new ContactProperties(us, uk, table.Restitution, table.RollingResistance, table.Stiffness)
                .WithWet(table.WetFactor)
                .WithStribeck(StribeckSpeed, StribeckExponent, Viscous);
        }
    }

    public sealed partial class WorldPhysics
    {
        /// <summary>The material table's contact between two world materials (what an unset pair value falls back to).</summary>
        public static ContactProperties TablePair(string a, string b) =>
            Mechanics.Materials.Pair(MaterialOf(new WorldObject { Material = a }), MaterialOf(new WorldObject { Material = b }));

        /// <summary>[surtunme-ayrinti] The world's own contact pairs into the scene.</summary>
        private void ApplyFrictionPairs(WorldDocument world)
        {
            Scene.ClearPairs();
            if (world.FrictionPairs == null) return;
            foreach (var fp in world.FrictionPairs)
            {
                if (string.IsNullOrWhiteSpace(fp.A) || string.IsNullOrWhiteSpace(fp.B)) continue;
                string a = MaterialOf(new WorldObject { Material = fp.A }), b = MaterialOf(new WorldObject { Material = fp.B });   // the world's names as its bodies take them
                Scene.SetPair(a, b, fp.Over(Mechanics.Materials.Pair(a, b)));
            }
        }
    }
}
