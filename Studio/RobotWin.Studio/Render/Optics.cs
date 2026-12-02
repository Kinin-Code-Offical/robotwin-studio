using System.Windows;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [optics] What a WPF material says about light going through it, beyond what WPF itself draws: its refractive index
    /// (water 1.333, glass about 1.52; 0 when light does not go through it bent). The GPU renderer bends what is behind a
    /// see-through surface by Snell's law with it. Set before the material is frozen.
    /// </summary>
    public static class Optics
    {
        public static readonly DependencyProperty IorProperty =
            DependencyProperty.RegisterAttached("Ior", typeof(double), typeof(Optics), new PropertyMetadata(0.0));

        public static double GetIor(DependencyObject o) => (double)o.GetValue(IorProperty);

        public static void SetIor(DependencyObject o, double value) => o.SetValue(IorProperty, value);

        /// <summary>
        /// How far light goes through it, in metres: a glass's or a tank's wall. 0: it is solid, and light crosses its
        /// smallest size (a slab's thickness, a water column's width).
        /// </summary>
        public static readonly DependencyProperty ThicknessProperty =
            DependencyProperty.RegisterAttached("Thickness", typeof(double), typeof(Optics), new PropertyMetadata(0.0));

        public static double GetThickness(DependencyObject o) => (double)o.GetValue(ThicknessProperty);

        public static void SetThickness(DependencyObject o, double value) => o.SetValue(ThicknessProperty, value);
    }
}
