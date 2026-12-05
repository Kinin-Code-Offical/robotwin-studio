using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [surtunme-ayrinti] A pair of materials' friction as the world sets it: static and kinetic, and its Stribeck curve
    /// μ(v) = μk + (μs − μk)·e^(−(v/v_s)^δ) + σv·v. Zero or unset values keep the material table's (and the scene's v_s, δ = 2).
    /// </summary>
    public sealed class FrictionPair
    {
        /// <summary>The two materials (world material names, "ÇELİK", "AHŞAP", or the table's).</summary>
        public string A { get; set; } = "";
        public string B { get; set; } = "";

        public double StaticFriction { get; set; }
        public double KineticFriction { get; set; }

        /// <summary>Stribeck speed v_s (m/s); 0: the scene's.</summary>
        public double StribeckSpeed { get; set; }

        /// <summary>The curve's exponent δ; 0: 2.</summary>
        public double StribeckExponent { get; set; }

        /// <summary>Viscous term σv (s/m) of a lubricated pair.</summary>
        public double Viscous { get; set; }

        /// <summary>The pair's contact: the table's with these values over it.</summary>
        public ContactProperties Over(ContactProperties table)
        {
            double us = StaticFriction > 0 ? StaticFriction : table.StaticFriction;
            double uk = KineticFriction > 0 ? KineticFriction : StaticFriction > 0 ? System.Math.Min(table.KineticFriction, us) : table.KineticFriction;
            return new ContactProperties(us, uk, table.Restitution, table.RollingResistance, table.Stiffness)
                .WithWet(table.WetFactor)
                .WithStribeck(StribeckSpeed, StribeckExponent, Viscous);
        }
    }

    public sealed partial class WorldPhysics
    {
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
