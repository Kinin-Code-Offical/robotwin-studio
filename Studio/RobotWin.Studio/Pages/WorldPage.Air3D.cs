using System;
using System.Globalization;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;
using RobotWin.Studio.Theme;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [d3-8] The "3B hava" card: the part flies in its own 3D air, both ways (CoreSim Sandbox/WorldPhysics.Air3D.cs): the
    /// box's cells, its size in the part's size and the fastest air expected. [cf-manyetik] The "Mıknatıs" card: a
    /// permanent magnet's grade (CoreSim Sandbox/WorldPhysics.Magnets.cs).
    /// </summary>
    public partial class WorldPage
    {
        private void Air3DSection(WorldObject o)
        {
            const string key = WorldPhysics.Air3DKey;
            if (!WorldComponents.Has(o, key)) return;   // else under "Bileşen ekle"
            void Remove()
            {
                foreach (var k in WorldComponents.KeysOf(key)) o.Parameters.Remove(k);
            }

            if (OffCard(o, key, "3B hava", "3B hava kaldırıldı", Remove)) return;
            Inspector.Children.Add(FeatureHeader("3B hava", "3B hava kaldırıldı", Remove, toggle: key));
            NumberSlider(o, WorldPhysics.Air3DCellsKey, "Hücre", 16, 160, 40, "0", "");
            NumberSlider(o, WorldPhysics.Air3DBoxKey, "Kutu", 1.5, 8, 4, "0.0", " ×");
            NumberSlider(o, WorldPhysics.Air3DSpeedKey, "En hızlı hava", 0.5, 50, 10, "0.#", " m/s");
        }

        private void MagnetSection(WorldObject o)
        {
            const string key = WorldPhysics.MagnetKey;
            if (!WorldComponents.Has(o, key)) return;
            void Remove() => o.Parameters.Remove(key);
            if (OffCard(o, key, "Mıknatıs", "Mıknatıs kaldırıldı", Remove)) return;
            Inspector.Children.Add(FeatureHeader("Mıknatıs", "Mıknatıs kaldırıldı", Remove, toggle: key));
            Inspector.Children.Add(Choice(o, key, Lang.T("Sınıf"), new[]
            {
                ("N35", "N35"), ("N38", "N38"), ("N42", "N42"), ("N45", "N45"), ("N48", "N48"), ("N52", "N52"), ("ferrite", Lang.T("Ferrit"))
            }, "N42"));
        }

        private void NumberSlider(WorldObject o, string key, string label, double min, double max, double fallback, string format, string unit)
        {
            double value = o.Parameters.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
            Inspector.Children.Add(SliderRow(Lang.T(label), min, max, value, x => Edit(Lang.T(label), () =>
                o.Parameters[key] = x.ToString(format == "0" ? "0" : "0.###", CultureInfo.InvariantCulture)),
                box => SliderInput.Attach(box.Slider, box.Box, format, unit)));
        }
    }
}
