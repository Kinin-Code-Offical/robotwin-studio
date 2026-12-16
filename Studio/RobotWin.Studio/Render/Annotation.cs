using System.Windows;

namespace RobotWin.Studio.Render
{
    /// <summary>
    /// [golge] A drawing that explains the scene rather than a thing in it: a path, an arrow, a force bar, a streamline, a
    /// section, a point cloud. The GPU renderer lights and draws it but it casts no shadow and closes off no light from
    /// what is around it (the ambient occlusion), nor is it darkened by them: a body's path in the air throws no shade on
    /// the floor. Set on a Model3DGroup, it holds for everything in it.
    /// </summary>
    public static class Annotation
    {
        public static readonly DependencyProperty IsAnnotationProperty =
            DependencyProperty.RegisterAttached("IsAnnotation", typeof(bool), typeof(Annotation), new PropertyMetadata(false));

        public static bool GetIsAnnotation(DependencyObject o) => (bool)o.GetValue(IsAnnotationProperty);

        public static void SetIsAnnotation(DependencyObject o, bool value) => o.SetValue(IsAnnotationProperty, value);

        /// <summary>
        /// [agir-parca] A mesh made anew whenever the view moves (an outline, the floor's lines): it has no coarser versions. They took longer to make than
        /// the lines to draw, and were thrown away with them a frame later.
        /// </summary>
        internal static readonly DependencyProperty PassingProperty =
            DependencyProperty.RegisterAttached("Passing", typeof(bool), typeof(Annotation), new PropertyMetadata(false));
    }
}
