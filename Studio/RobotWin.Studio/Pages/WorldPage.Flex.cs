using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [flex] The flexible body card: a box or plate that bends and twists as a beam along its longest side (a steel ruler,
    /// a PCB, a carbon rod, a thin arm). Its pieces and their damping; what the beam is (E·I, the first bending frequency
    /// when held at one end) from its size, mass and material. The physics is CoreSim Sandbox/WorldPhysics.Flex.cs.
    /// </summary>
    public partial class WorldPage
    {
        private void FlexibleSection(WorldObject o)
        {
            _flexLive = null;
            _flexLiveId = null;
            const string key = WorldPhysics.FlexKey;
            if (!WorldComponents.Has(o, key)) return;   // else under "Bileşen ekle"
            void Remove()
            {
                foreach (var k in WorldComponents.KeysOf(key)) o.Parameters.Remove(k);
            }

            if (OffCard(o, key, "Esnek gövde", "Esnek gövde kaldırıldı", Remove)) return;
            Inspector.Children.Add(FeatureHeader("Esnek gövde", "Esnek gövde kaldırıldı", Remove, toggle: key));
            var size = WorldPhysics.FlexSize(o);
            var plate = WorldPhysics.FlexPlateFor(o, size);   // [flex-plate] thin and wide: it bends both ways
            Inspector.Children.Add(Field(o, WorldPhysics.FlexSegmentsKey, "Parça sayısı", plate != null && !o.Parameters.ContainsKey(WorldPhysics.FlexSegmentsKey) ? WorldPhysics.PlateSegments.ToString(CultureInfo.InvariantCulture) : "10"));
            Inspector.Children.Add(Field(o, WorldPhysics.FlexDampingKey, "Sönüm oranı", "0.02"));
            Inspector.Children.Add(Field(o, WorldPhysics.FlexRadiusKey, "Eğrilik yarıçapı (m)", "0"));   // [shell] an arch, a curved panel
            double mass = o.MassKg ?? StructuralMaterial.For(WorldPhysics.PhysicsMaterialOf(o)).Density * WorldPhysics.BodyVolume(o);   // [flex-rod] a cylinder's and a tube's own volume
            if (plate != null)
            {
                // Leissa's cantilever plate: ω = λ²/a²·√(D/ρh), λ² = 3.49 for a square one held along an edge
                var mat = StructuralMaterial.For(WorldPhysics.PhysicsMaterialOf(o));
                double d = mat.E * Math.Pow(plate.Thickness, 3) / (12 * (1 - mat.Nu * mat.Nu));
                double fp = 3.492 / (2 * Math.PI * plate.Lu * plate.Lu) * Math.Sqrt(d / Math.Max(1e-12, mass / (plate.Lu * plate.Lv)));
                var cp = CultureInfo.CurrentCulture;
                Inspector.Children.Add(Note(string.Format(cp, RobotWin.Studio.Shell.Lang.T("İki yönde eğilen plaka ({0} × {1} parça): D {2:G3} N·m, ν {3:0.00}; kare bir plaka bir kenarından tutulunca ilk frekans yaklaşık {4:0.0} Hz. Statikse −kenarı sabittir."),
                    plate.Nu + 1, plate.Nv + 1, d, mat.Nu, fp)));
                _flexLive = Note(string.Empty);
                _flexLiveId = o.Id;
                Inspector.Children.Add(_flexLive);
                UpdateFlexLive();
                return;
            }

            if (!WorldPhysics.IsFlexRod(o))
            {
                // [shared] a bimetal: a second layer on its thin side (a thermostat's strip curls as it warms)
                var layers = new[] { (Value: "", Text: "Yok") }.Concat(StructuralMaterial.Names.Select(n => (Value: n, Text: n))).ToArray();
                Inspector.Children.Add(Choice(o, WorldPhysics.FlexLayerKey, "Bimetal: ikinci katman", layers, ""));
                if (WorldPhysics.FlexLayer(o) != null) Inspector.Children.Add(Field(o, WorldPhysics.FlexLayerShareKey, "İkinci katmanın kalınlık payı", "0.5"));
            }

            var s = WorldPhysics.FlexSection(o, size, mass);
            double length = Math.Max(o.SizeX, Math.Max(o.SizeY, o.SizeZ));
            double soft = Math.Min(s.EIa, s.EIb);
            double f1 = 1.875 * 1.875 / (2 * Math.PI) * Math.Sqrt(soft / Math.Max(1e-12, s.MassPerMetre * Math.Pow(length, 4)));
            var c = CultureInfo.CurrentCulture;
            Inspector.Children.Add(Note(string.Format(c, RobotWin.Studio.Shell.Lang.T("Uzun kenarı boyunca kiriş: E·I {0:G3} N·m² (zayıf yön), G·J {1:G3} N·m²; bir ucundan tutulunca ilk eğilme frekansı {2:0.0} Hz. Statikse −uç sabittir; bir eklem, bağlandığı yerdeki parçayı tutar."),
                soft, s.GJ, f1)));
            _flexLive = Note(string.Empty);
            _flexLiveId = o.Id;
            Inspector.Children.Add(_flexLive);
            UpdateFlexLive();
        }

        private System.Windows.Controls.TextBlock? _flexLive;
        private string? _flexLiveId;

        /// <summary>[flex] While it runs: the dial gauge at the tip, the strain at the worst section, the margin to yield, the set it keeps.</summary>
        private void UpdateFlexLive()
        {
            if (_flexLive == null || _flexLiveId == null) return;
            var engine = _session.Engine;
            if (engine?.FlexStateOf(_flexLiveId) is not { } f)
            {
                _flexLive.Text = RobotWin.Studio.Shell.Lang.T("Simülasyon durdu");
                return;
            }

            var c = CultureInfo.CurrentCulture;
            string text = string.Format(c, RobotWin.Studio.Shell.Lang.T("Uç sehimi {0:0.00} mm · en büyük moment {1:0.###} N·m · σeş {2:0.0} MPa (akma {3:0} MPa), kökten {4:0} mm · güvenlik {5:0.0}"),
                f.TipDeflection * 1000, f.Moment, f.EquivalentStress / 1e6, f.Yield / 1e6, f.Where * 1000, double.IsInfinity(f.SafetyFactor) ? 0 : f.SafetyFactor);
            if (f.SplitsFirst) text += RobotWin.Studio.Shell.Lang.T(f.Layered ? " · önce katmanları ayrılır" : " · önce lifi boyunca yarılır");   // [katman-esnek]
            if (f.Plastic) text += string.Format(c, RobotWin.Studio.Shell.Lang.T(" · akmış: kalıcı uç şekli {0:0.0} mm"), f.ResidualTip * 1000);
            // [shell] a thin tube's flattening and kink; [shared] the stress its temperature puts in it when its ends are held
            if (f.Ovalization > 0.001)
                text += f.Buckled
                    ? string.Format(c, RobotWin.Studio.Shell.Lang.T(" · kesit büküldü, ovalleşme %{0:0.0}"), f.Ovalization * 100)
                    : string.Format(c, RobotWin.Studio.Shell.Lang.T(" · ovalleşme %{0:0.0}"), f.Ovalization * 100);
            if (f.ThermalBuckled) text += string.Format(c, RobotWin.Studio.Shell.Lang.T(" · ısıl burkulma: gerilme Euler sınırında, {0:0.0} MPa"), f.ThermalStress / 1e6);
            else if (f.ThermalStress != 0) text += string.Format(c, RobotWin.Studio.Shell.Lang.T(" · ısıl gerilme {0:0.0} MPa"), f.ThermalStress / 1e6);
            _flexLive.Text = text;
        }
    }
}
