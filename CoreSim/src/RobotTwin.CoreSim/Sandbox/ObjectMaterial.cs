using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [hf-ortak-nesne] A world object's one material: the name the world gives it and every table's reading of that name
    /// (its contact surface, its structure and heat, its electrical conductivity, its internal loss), a project material
    /// read as its base in each. The subsystems read these here, from the object's record, rather than each from the name.
    /// </summary>
    public sealed class ObjectMaterial
    {
        public ObjectMaterial(string? name) => Name = name ?? string.Empty;

        /// <summary>The name as the world gives it (a project material by its own name).</summary>
        public string Name { get; }

        /// <summary>Its contact surface in the material table (friction, restitution, reflectance); PLA for a name the table does not know.</summary>
        public string Surface => SurfaceOf(Name);

        /// <summary>Its structural and thermal properties, a copy of its own (a subsystem may hold its temperature on it).</summary>
        public StructuralMaterial Structure() => StructuralMaterial.For(Name);

        /// <summary>[d2-9] Its loss factor η, the share of a vibration's energy it turns to heat each radian.</summary>
        public double LossFactor => StructuralMaterial.LossFactorOf(Name);

        /// <summary>Its electrical conductivity (S/m); 0 for one the eddy-current table does not hold.</summary>
        public double Conductivity => WorldPhysics.ElectricalConductivity(Surface);

        /// <summary>Whether it is a fabric (a cloth of it has no bending strength of its own).</summary>
        public bool IsFabric => Materials.Canonical(Name) == "fabric";

        public override string ToString() => Name;

        /// <summary>A world material name's contact surface: a project material as its base, a known name as itself, PLA otherwise.</summary>
        internal static string SurfaceOf(string? name) => (UserMaterials.BaseOf(name) ?? string.Empty).ToUpperInvariant() switch   // [malzeme-editor] a project material as its base
        {
            "KAUÇUK" or "KAUCUK" => "rubber",
            "AHŞAP" or "AHSAP" or "KONTRPLAK" => "wood",
            // MDF is its own entry in the table (its friction, restitution and contact heat), as a floor of it already was
            "ALÜMİNYUM" or "ALUMINYUM" => "aluminium",
            "ÇELİK" or "CELIK" => "steel",
            "ABS" => "abs",
            "PETG" => "petg",
            "FR4" => "fr4",
            "CAM" or "GLASS" => "glass",
            "AKRİLİK" or "AKRILIK" => "acrylic",
            // Any other name the material table knows ("rubber", "kağıt", "steel" from the API or an import) is that
            // material; it used to become PLA, with PLA's friction, density and reflectance.
            _ => Materials.IsKnown(name) ? Materials.Canonical(name) : "pla"
        };
    }
}
