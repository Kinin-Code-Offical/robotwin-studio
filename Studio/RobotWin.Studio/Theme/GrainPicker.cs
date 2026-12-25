using System;
using System.Windows.Controls;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Theme
{
    /// <summary>
    /// [katman-calisma] Katman yönü / Lif yönü, on the Design page and in the World alike: which of a part's own axes its layers are stacked along or its
    /// fibres run along; the first entry goes by its shape and names the axis that gives. One that stands askew has its own entry.
    /// </summary>
    internal static class GrainPicker
    {
        internal static string NameOf(MaterialGrain grain) => grain == MaterialGrain.Layers ? "Katman yönü" : "Lif yönü";

        /// <param name="given">The axis it was given: x, y, z or three shares; null or empty for by its shape.</param>
        /// <param name="chosen">Called with the axis picked, null for by its shape.</param>
        /// <returns>null for a material as strong every way.</returns>
        internal static ComboBox? For(MaterialGrain grain, Vec3 sides, string? given, Action<string?> chosen)
        {
            if (grain == MaterialGrain.None) return null;
            string way = WorldPhysics.GrainNamed(given) is { } axis ? WorldPhysics.GrainName(axis) : string.Empty;
            var box = new ComboBox();
            void Entry(string text, string tag) => box.Items.Add(new ComboBoxItem { Content = text, Tag = tag, IsSelected = way == tag });
            Entry(Lang.T("Otomatik") + " (" + WorldPhysics.GrainName(WorldPhysics.GrainFor(grain, sides)).ToUpperInvariant() + ")", string.Empty);
            foreach (string one in new[] { "x", "y", "z" }) Entry(one.ToUpperInvariant(), one);
            if (way.Contains(',')) Entry(string.Join(" ; ", Array.ConvertAll(way.Split(','), v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture).ToString("0.##", System.Globalization.CultureInfo.CurrentCulture))), way);
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is ComboBoxItem { Tag: string picked } && picked != way) chosen(picked.Length == 0 ? null : picked);
            };
            return box;
        }
    }
}
