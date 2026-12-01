using System;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [canli-mentese] The living hinge card: where a box part's thin bands are along its longest side, how thick and long
    /// they are and which face they are flush with; what one band is (its stiffness, the fold it yields at and keeps a set
    /// from, the fold it tears at) and, while it runs, each band's fold, strain, set, folds counted and fatigue. The physics
    /// is CoreSim Sandbox/WorldPhysics.LivingHinge.cs.
    /// </summary>
    public partial class WorldPage
    {
        private System.Windows.Controls.TextBlock? _hingeLive;
        private string? _hingeLiveId;

        private void HingeSection(WorldObject o)
        {
            _hingeLive = null;
            _hingeLiveId = null;
            const string key = WorldPhysics.HingeAtKey;
            if (!WorldComponents.Has(o, key)) return;   // else under "Bileşen ekle"
            void Remove()
            {
                foreach (var k in WorldComponents.KeysOf(key)) o.Parameters.Remove(k);
            }

            if (OffCard(o, key, "Canlı menteşe", "Canlı menteşe kaldırıldı", Remove)) return;
            Inspector.Children.Add(FeatureHeader("Canlı menteşe", "Canlı menteşe kaldırıldı", Remove, toggle: key));
            Inspector.Children.Add(Field(o, WorldPhysics.HingeAtKey, "Bant konumları (ortadan, m; ; ile ayrılır)", "0"));
            Inspector.Children.Add(Field(o, WorldPhysics.HingeThicknessKey, "Bant kalınlığı (m)", "0.0004"));
            Inspector.Children.Add(Field(o, WorldPhysics.HingeLengthKey, "Bant uzunluğu (m)", "0.0015"));
            Inspector.Children.Add(Choice(o, WorldPhysics.HingeFaceKey, "Bandın hizalandığı yüz", new[] { ("1", "Üst yüzde"), ("-1", "Alt yüzde"), ("0", "Ortada") }, "1"));
            Inspector.Children.Add(Field(o, WorldPhysics.HingeDampingKey, "Sönüm oranı", "0.02"));
            var c = CultureInfo.CurrentCulture;
            int bands = WorldPhysics.HingeCuts(o).Length;
            if (bands == 0)
            {
                Inspector.Children.Add(Note(RobotWin.Studio.Shell.Lang.T("Bant yok: konum parçanın uzun kenarı boyunca, ortadan ölçülür ve parçanın içinde, en az bir bant boyu kenardan uzak olmalı.")));
                return;
            }

            var b = WorldPhysics.HingeBand(o);
            var mat = StructuralMaterial.For(WorldPhysics.PhysicsMaterialOf(o));
            const double deg = 180 / Math.PI;
            // a band that would tear only past a full fold (polypropylene's) never tears by folding
            string limits = b.TearFold * deg < 180
                ? string.Format(c, RobotWin.Studio.Shell.Lang.T(" {0:0.0}°'de akar ve kalıcı açı tutar, {1:0}°'de yırtılır."), b.YieldFold * deg, b.TearFold * deg)
                : string.Format(c, RobotWin.Studio.Shell.Lang.T(" {0:0.0}°'de akar ve kalıcı açı tutar; 180° katlansa da yırtılmaz."), b.YieldFold * deg);
            Inspector.Children.Add(Note(string.Format(c, RobotWin.Studio.Shell.Lang.T("{0} bant, {1}: {2:0.00} mm kalın, {3:0.0} mm uzun, {4:0.0} mm geniş; rijitlik {5:G3} N·m/rad."),
                bands, RobotWin.Studio.Shell.Lang.T(mat.Name), b.Thickness * 1000, b.Length * 1000, b.Width * 1000, b.Stiffness) + limits));
            _hingeLive = Note(string.Empty);
            _hingeLiveId = o.Id;
            Inspector.Children.Add(_hingeLive);
            UpdateHingeLive();
        }

        /// <summary>[canli-mentese] While it runs: each band's fold, its outer strain, the set it keeps, the folds counted, its fatigue, or how it broke.</summary>
        private void UpdateHingeLive()
        {
            if (_hingeLive == null || _hingeLiveId == null) return;
            var physics = _session.State == RobotWin.Studio.Simulation.SimState.Stopped ? null : _session.Physics;
            if (physics?.LivingHingesOf(_hingeLiveId) is not { Count: > 0 } hinges)
            {
                _hingeLive.Text = RobotWin.Studio.Shell.Lang.T("Her bandın açısı, şekil değiştirmesi, kalıcı açısı ve yorulması çalışırken burada görünür.");
                return;
            }

            var c = CultureInfo.CurrentCulture;
            const double deg = 180 / Math.PI;
            _hingeLive.Text = string.Join("\n", hinges.Select((h, i) => h.Broken
                ? string.Format(c, RobotWin.Studio.Shell.Lang.T(h.BrokenBy == "fatigue" ? "{0}. bant yorularak çatladı ({1:0} katlanma)" : "{0}. bant yırtıldı (%{1:0.0} uzama)"),
                    i + 1, h.BrokenBy == "fatigue" ? h.Cycles : h.PeakStrain * 100)
                : string.Format(c, RobotWin.Studio.Shell.Lang.T("{0}. bant: {1:0.0}° · uzama %{2:0.00} · kalıcı {3:0.0}° · {4:0} katlanma · hasar %{5:0.0}"),
                    i + 1, Tidy(h.Angle * deg), Math.Abs(h.Strain) * 100, Tidy(h.SetAngle * deg), h.Cycles, h.Damage * 100)));
        }

        /// <summary>An angle as it reads to one decimal: no "−0.0" for what rounds to nothing.</summary>
        private static double Tidy(double degrees) => Math.Abs(degrees) < 0.05 ? 0 : degrees;
    }
}
