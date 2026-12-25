using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Modeling
{
    /// <summary>
    /// [katman-calisma] Which way a designed part's layers are stacked or its fibres run (docs/gelistirici/tasarim/katman-dayanimi.md): the axis it was given
    /// (<see cref="ModelObject.Grain"/>, its own axes, so that it turns with it), else the way the World goes by for a body of the same sides.
    /// </summary>
    public static class PartGrain
    {
        /// <summary>The part's own sides (mm), as it is scaled.</summary>
        public static Vec3 SidesOf(ModelObject part)
        {
            var b = part.LocalMesh().Bounds;
            var t = part.Transform;
            return b.IsEmpty ? Vec3.Zero : new Vec3((b.Max.X - b.Min.X) * System.Math.Abs(t.SX), (b.Max.Y - b.Min.Y) * System.Math.Abs(t.SY), (b.Max.Z - b.Min.Z) * System.Math.Abs(t.SZ));
        }

        /// <summary>The axis, of the part's own; null for a material as strong every way.</summary>
        public static Vec3? AxisOf(ModelObject part, MaterialGrain grain) =>
            grain == MaterialGrain.None ? (Vec3?)null : WorldPhysics.GrainNamed(part.Grain) ?? WorldPhysics.GrainFor(grain, SidesOf(part));

        /// <summary>
        /// What the World's body made of the part is given (its axes are the model's): the given axis turned with the part, by its name or, askew, its three
        /// shares; null where the part has none of its own.
        /// </summary>
        public static string? InTheModel(ModelDocument doc, ModelObject part) =>
            StructuralMaterial.For(part.Material).Grain != MaterialGrain.None && WorldPhysics.GrainNamed(part.Grain) is { } axis ? WorldPhysics.GrainName(Turned(doc, part, axis)) : null;

        /// <summary>One of the part's axes in the model's.</summary>
        public static Vec3 Turned(ModelDocument doc, ModelObject part, Vec3 axis)
        {
            var m = doc.WorldMatrix(part);
            return m.ApplyVector(axis).Normalized();
        }
    }
}
