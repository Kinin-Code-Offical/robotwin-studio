using System;
using System.Globalization;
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
            const string key = WorldPhysics.FlexKey;
            if (!WorldComponents.Has(o, key)) return;   // else under "Bileşen ekle"
            void Remove()
            {
                foreach (var k in WorldComponents.KeysOf(key)) o.Parameters.Remove(k);
            }

            if (OffCard(o, key, "Esnek gövde", "Esnek gövde kaldırıldı", Remove)) return;
            Inspector.Children.Add(FeatureHeader("Esnek gövde", "Esnek gövde kaldırıldı", Remove, toggle: key));
            Inspector.Children.Add(Field(o, WorldPhysics.FlexSegmentsKey, "Parça sayısı", "10"));
            Inspector.Children.Add(Field(o, WorldPhysics.FlexDampingKey, "Sönüm oranı", "0.02"));
            var size = new Vec3(o.SizeX, o.SizeY, o.SizeZ);
            double mass = o.MassKg ?? StructuralMaterial.For(o.Material).Density * o.SizeX * o.SizeY * o.SizeZ;
            var s = WorldPhysics.FlexSection(o, size, mass);
            double length = Math.Max(o.SizeX, Math.Max(o.SizeY, o.SizeZ));
            double soft = Math.Min(s.EIa, s.EIb);
            double f1 = 1.875 * 1.875 / (2 * Math.PI) * Math.Sqrt(soft / Math.Max(1e-12, s.MassPerMetre * Math.Pow(length, 4)));
            var c = CultureInfo.CurrentCulture;
            Inspector.Children.Add(Note(string.Format(c, RobotWin.Studio.Shell.Lang.T("Uzun kenarı boyunca kiriş: E·I {0:G3} N·m² (zayıf yön), G·J {1:G3} N·m²; bir ucundan tutulunca ilk eğilme frekansı {2:0.0} Hz. Statikse −uç sabittir; bir eklem, bağlandığı yerdeki parçayı tutar."),
                soft, s.GJ, f1)));
        }
    }
}
