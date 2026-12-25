using System.Windows.Controls;
using RobotWin.Studio.Shell;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [katman-dayanimi] Özellikler → Katman yönü / Lif yönü: which of the object's own axes a print's layers are stacked along or a wood's
    /// fibres run along; the first entry goes by its shape and names the axis that gives.
    /// </summary>
    public partial class WorldPage
    {
        private void GrainField(WorldObject o)
        {
            var grain = StructuralMaterial.For(o.Material).Grain;
            if (grain == MaterialGrain.None) return;
            var g = Scene.GeometryOf(o);
            string given = WorldPhysics.GrainGiven(o) is { } way ? WorldPhysics.GrainName(way) : string.Empty;
            var box = new ComboBox();
            box.Items.Add(new ComboBoxItem { Content = Lang.T("Otomatik") + " (" + WorldPhysics.GrainName(WorldPhysics.GrainFor(grain, g.Max - g.Min)).ToUpperInvariant() + ")", Tag = string.Empty, IsSelected = given.Length == 0 });
            foreach (string axis in new[] { "x", "y", "z" })
                box.Items.Add(new ComboBoxItem { Content = axis.ToUpperInvariant(), Tag = axis, IsSelected = given == axis });
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is not ComboBoxItem { Tag: string axis } || axis == given) return;
                Edit(grain == MaterialGrain.Layers ? "Katman yönü değişti" : "Lif yönü değişti", () =>
                {
                    if (axis.Length == 0) o.Parameters.Remove(WorldPhysics.GrainKey);
                    else o.Parameters[WorldPhysics.GrainKey] = axis;
                });
            };
            Inspector.Children.Add(Labeled(grain == MaterialGrain.Layers ? "Katman yönü" : "Lif yönü", box));
        }
    }
}
