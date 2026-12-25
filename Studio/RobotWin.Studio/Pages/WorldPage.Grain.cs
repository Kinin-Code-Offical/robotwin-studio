using RobotWin.Studio.Shell;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>[katman-dayanimi] Özellikler → Katman yönü / Lif yönü (Theme/GrainPicker.cs).</summary>
    public partial class WorldPage
    {
        private void GrainField(WorldObject o)
        {
            var grain = StructuralMaterial.For(o.Material).Grain;
            var g = Scene.GeometryOf(o);
            o.Parameters.TryGetValue(WorldPhysics.GrainKey, out var given);
            if (Theme.GrainPicker.For(grain, g.Max - g.Min, given, axis => Edit(Theme.GrainPicker.NameOf(grain) + " değişti", () =>
                {
                    if (axis == null) o.Parameters.Remove(WorldPhysics.GrainKey);
                    else o.Parameters[WorldPhysics.GrainKey] = axis;
                })) is { } box)
                Inspector.Children.Add(Labeled(Theme.GrainPicker.NameOf(grain), box));
        }
    }
}
