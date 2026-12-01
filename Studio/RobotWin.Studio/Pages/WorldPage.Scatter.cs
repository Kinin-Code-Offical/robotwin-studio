using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [fir-sacma] The scatter brush in the Environment tab: so many boxes, stones or posts of random size, turned at random,
    /// strewn apart within a circle round the view's middle (Sandbox/WorldScatter.cs), for LiDAR and navigation tests; one
    /// undo takes them all away, another seed strews another field.
    /// </summary>
    public partial class WorldPage
    {
        private static int _scatterCount = 20, _scatterSeed = 1;
        private static double _scatterRadius = 1.0, _scatterMin = 0.05, _scatterMax = 0.15;
        private static string _scatterShape = "box";

        private void ScatterPalette(WorldDocument world)
        {
            Palette.Children.Add(Caption("Engel serp"));
            var kind = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var (shape, name) in new[] { ("box", "Kutular"), ("sphere", "Taşlar (küre)"), ("cylinder", "Direkler (silindir)") })
                kind.Items.Add(new ComboBoxItem { Content = Lang.T(name), Tag = shape, IsSelected = shape == _scatterShape });
            kind.SelectionChanged += (_, _) => _scatterShape = (kind.SelectedItem as ComboBoxItem)?.Tag as string ?? "box";
            Palette.Children.Add(Labeled(Lang.T("Ne"), kind));
            Palette.Children.Add(NumberField("Sayı", _scatterCount, v => _scatterCount = (int)Math.Round(v), 1, 2000, "0"));
            Palette.Children.Add(NumberField("Alanın yarıçapı (m)", _scatterRadius, v => _scatterRadius = v, 0.05, 50));
            Palette.Children.Add(NumberField("En küçük boy (mm)", _scatterMin * 1000, v => _scatterMin = v / 1000, 2, 5000, "0"));
            Palette.Children.Add(NumberField("En büyük boy (mm)", _scatterMax * 1000, v => _scatterMax = v / 1000, 2, 5000, "0"));
            Palette.Children.Add(Action("Serp", () =>
            {
                double least = Math.Min(_scatterMin, _scatterMax), most = Math.Max(_scatterMin, _scatterMax);
                var at = Scene.DropPoint();
                int made = 0;
                Edit("Engeller serpildi", () => made = WorldScatter.Scatter(world, _scatterShape, _scatterCount, at.X, at.Y, _scatterRadius, least, most, _scatterSeed++).Count);
                W.Status = made < _scatterCount
                    ? Lang.T($"{made} engel serpildi; alan {_scatterCount} tanesini ayrı tutamadı, yarıçapı büyütün")
                    : Lang.T($"{made} engel serpildi (Ctrl+Z hepsini geri alır)");
            }, "Görünümün ortasındaki dairenin içine rastgele boy ve yönde, birbirine değmeyen sabit engeller koyar; her basışta başka bir dağılım", primary: true));
        }
    }
}
