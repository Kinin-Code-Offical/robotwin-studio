using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.Models3D;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [aero] The 3D model of a wing, a tail or a fin: the core's own shape of it (<see cref="WingShape"/>: its section along its
    /// span, its control surfaces on their hinges), dressed for the view. The surfaces turn with the live deflection.
    /// </summary>
    public static class WingModels
    {
        public static ObjectModel Build(WorldObject o, Color color)
        {
            var m = new ObjectModel();
            var (skin, flaps) = WingShape.Drawn(o);
            var mat = new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            mat.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), 25));
            m.Body.Children.Add(new GeometryModel3D(skin.ToGeometry(0.001), mat) { BackMaterial = mat });
            foreach (var f in flaps)
            {
                var (hinge, turn) = Hinge(f);
                m.Body.Children.Add(new GeometryModel3D(f.Mesh.ToGeometry(0.001), mat) { BackMaterial = mat, Transform = turn });
                m.Flaps.Add(hinge);
            }

            var box = WingShape.Mesh(o).Bounds;   // [kanat-govde] the core's own solid of it: what the physics meets
            m.Bounds = new Rect3D(box.Min.X, box.Min.Y, box.Min.Z, box.Max.X - box.Min.X, box.Max.Y - box.Min.Y, box.Max.Z - box.Min.Z);
            return m;
        }

        /// <summary>What turns a control surface on its hinge (its angle: the deflection in degrees).</summary>
        public static (AxisAngleRotation3D Hinge, RotateTransform3D Turn) Hinge(WingShape.Flap flap)
        {
            var hinge = new AxisAngleRotation3D(new Vector3D(flap.Axis.X, flap.Axis.Y, flap.Axis.Z), 0);
            return (hinge, new RotateTransform3D(hinge, new Point3D(flap.Hinge.X, flap.Hinge.Y, flap.Hinge.Z)));
        }
    }
}
