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
            var (box, cells) = WorldPhysics.Air3DSizes(o.Parameters);
            NumberSlider(o, WorldPhysics.Air3DCellsKey, "Hücre", 16, 512, cells, "0", "");
            NumberSlider(o, WorldPhysics.Air3DBoxKey, "Kutu", 1.5, 16, box, "0.0", " ×");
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

        /// <summary>[kumas-zar] The "Kumaş" card: the sheet's cells along its longer side and whether a joint holds its whole edge.</summary>
        private void ClothSection(WorldObject o)
        {
            const string key = WorldPhysics.ClothKey;
            if (!WorldComponents.Has(o, key)) return;
            void Remove()
            {
                foreach (var k in WorldComponents.KeysOf(key)) o.Parameters.Remove(k);
            }

            if (OffCard(o, key, "Kumaş", "Kumaş kaldırıldı", Remove)) return;
            Inspector.Children.Add(FeatureHeader("Kumaş", "Kumaş kaldırıldı", Remove, toggle: key));
            NumberSlider(o, "cloth.cells", "Hücre", 2, 80, 24, "0", "");
            Inspector.Children.Add(Choice(o, "cloth.pin", Lang.T("Tutturma"), new[] { ("", Lang.T("Bağlantı noktası")), ("edge", Lang.T("Bütün kenar")) }, ""));
        }

        /// <summary>[f-acik-su] The "Açık su" card: its liquid, its waves (height, length, heading) and its current.</summary>
        private void OpenWaterSection(WorldObject o)
        {
            const string key = WorldPhysics.WaterKey;
            if (!WorldComponents.Has(o, key)) return;
            void Remove()
            {
                foreach (var k in WorldComponents.KeysOf(key)) o.Parameters.Remove(k);
            }

            if (OffCard(o, key, "Açık su", "Açık su kaldırıldı", Remove)) return;
            Inspector.Children.Add(FeatureHeader("Açık su", "Açık su kaldırıldı", Remove, toggle: key));
            var liquids = new System.Collections.Generic.List<(string, string)>();
            foreach (var l in RobotTwin.CoreSim.Fluids.Liquids.All) liquids.Add((l.Id, Lang.T(l.Name)));
            Inspector.Children.Add(Choice(o, key, Lang.T("Sıvı"), liquids.ToArray(), "water"));
            NumberSlider(o, "water.wave", "Dalga", 0, 0.5, 0, "0.###", " m");
            NumberSlider(o, "water.wavelength", "Dalga boyu", 0.1, 20, 2, "0.##", " m");
            NumberSlider(o, "water.wavedir", "Dalga yönü", 0, 360, 0, "0", "°");
            NumberSlider(o, "water.current.x", "Akıntı X", -2, 2, 0, "0.##", " m/s");
            NumberSlider(o, "water.current.y", "Akıntı Y", -2, 2, 0, "0.##", " m/s");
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
