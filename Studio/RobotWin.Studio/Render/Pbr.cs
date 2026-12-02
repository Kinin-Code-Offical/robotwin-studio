using System.Windows;
using System.Windows.Media.Imaging;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [pbr] What a WPF material says of its surface beyond what WPF draws: its measured roughness and metalness (else
    /// the renderer reads them off the highlight), and its relief: a normal map (rgb: the surface's tilt, a: its
    /// height) at the scale of its picture, how much it tilts the light and how much the roughness follows the height.
    /// Set before the material is frozen; the relief on the diffuse layer that carries the picture.
    /// </summary>
    public static class Pbr
    {
        public static readonly DependencyProperty RoughnessProperty =
            DependencyProperty.RegisterAttached("Roughness", typeof(double), typeof(Pbr), new PropertyMetadata(0.0));

        public static readonly DependencyProperty MetallicProperty =
            DependencyProperty.RegisterAttached("Metallic", typeof(double), typeof(Pbr), new PropertyMetadata(-1.0));

        public static readonly DependencyProperty ReliefProperty =
            DependencyProperty.RegisterAttached("Relief", typeof(BitmapSource), typeof(Pbr), new PropertyMetadata(null));

        /// <summary>How strongly the relief tilts the light (1: as drawn), and (y) how much the roughness follows its height.</summary>
        public static readonly DependencyProperty ReliefAmountProperty =
            DependencyProperty.RegisterAttached("ReliefAmount", typeof(Point), typeof(Pbr), new PropertyMetadata(new Point(1, 0)));

        /// <summary>Its roughness (0–1, as GGX's α = r²); 0: not given.</summary>
        public static double GetRoughness(DependencyObject o) => (double)o.GetValue(RoughnessProperty);

        public static void SetRoughness(DependencyObject o, double value) => o.SetValue(RoughnessProperty, value);

        /// <summary>Its metalness (0–1); negative: not given.</summary>
        public static double GetMetallic(DependencyObject o) => (double)o.GetValue(MetallicProperty);

        public static void SetMetallic(DependencyObject o, double value) => o.SetValue(MetallicProperty, value);

        public static BitmapSource? GetRelief(DependencyObject o) => (BitmapSource?)o.GetValue(ReliefProperty);

        public static void SetRelief(DependencyObject o, BitmapSource? value) => o.SetValue(ReliefProperty, value);

        public static Point GetReliefAmount(DependencyObject o) => (Point)o.GetValue(ReliefAmountProperty);

        public static void SetReliefAmount(DependencyObject o, Point value) => o.SetValue(ReliefAmountProperty, value);
    }
}
