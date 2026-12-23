using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Pcb;

namespace RobotWin.Studio.Models3D
{
    /// <summary>
    /// The part models (<see cref="PartModels"/>) as the app's scene holds them: millimetres, right-handed, +Z up. Geometry is
    /// made once per model and frozen; every call returns a fresh root whose moving parts and live materials belong to that instance.
    /// </summary>
    public static class ComponentModels
    {
        /// <summary>
        /// Standalone model of a part (for free placement in a 3D world): millimetres,
        /// origin at the footprint origin on z = 0, +Z up. Off-board devices (servo, motor,
        /// battery …) are the device itself. Rotating parts are child groups named with
        /// <see cref="PartNameProperty"/> ("horn", "shaft", "knob") — see <see cref="FindMoving"/>.
        /// </summary>
        public static Model3DGroup Build(PartDefinition def, IReadOnlyDictionary<string, string> parameters) =>
            Create(def, parameters).Root;

        /// <summary>Standalone instance with its live hooks (heat glow, LED light, display, moving parts).</summary>
        public static ComponentInstance Create(PartDefinition def, IReadOnlyDictionary<string, string> parameters, bool standalone = true)
        {
            return Instance(PartModels.Of(def, parameters, standalone));
        }

        /// <summary>
        /// Model of a part as mounted on a board footprint (the footprint decides lead
        /// positions; off-board devices show their wires or plug instead of the device).
        /// </summary>
        public static ComponentInstance CreateOnBoard(Footprint footprint, PartDefinition? def, IReadOnlyDictionary<string, string>? parameters, string value, string refDes)
        {
            return Instance(PartModels.OnBoard(footprint, def, parameters, value, refDes));
        }

        /// <summary>
        /// Where a cable attaches to each electrical pin of the standalone model (same frame as
        /// <see cref="Build"/>): header pin tips, servo connector contacts, motor tabs, battery
        /// lead ends, terminal wire entries … Direction points away from the part.
        /// </summary>
        public static IReadOnlyList<(string Pin, Point3D Position, Vector3D Direction)> PinAnchors(PartDefinition def, IReadOnlyDictionary<string, string> parameters)
        {
            return MapPins(def, parameters, ModelTemplate.Of(PartModels.Of(def, parameters)).Anchors);
        }

        /// <summary>Pin anchors of an on-board instance (pin names via the part's pad mapping).</summary>
        public static IReadOnlyList<(string Pin, Point3D Position, Vector3D Direction)> MapPins(PartDefinition? def, IReadOnlyDictionary<string, string>? parameters,
            IReadOnlyList<(string Pad, Point3D Position, Vector3D Direction)> padAnchors)
        {
            var result = new List<(string, Point3D, Vector3D)>();
            if (def == null)
            {
                foreach (var a in padAnchors) result.Add((a.Pad, a.Position, a.Direction));
                return result;
            }

            foreach (var pin in def.Pins)
            {
                string pad = def.ResolvePad(pin, parameters);
                foreach (var a in padAnchors)
                {
                    if (!string.Equals(a.Pad, pad, StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add((pin.Name, a.Position, a.Direction));
                    break;
                }
            }

            return result;
        }

        /// <summary>Name of a rotating sub-model ("horn", "shaft", "knob") inside a component model.</summary>
        public static readonly DependencyProperty PartNameProperty =
            DependencyProperty.RegisterAttached("PartName", typeof(string), typeof(ComponentModels), new PropertyMetadata(null));

        public static void SetPartName(DependencyObject o, string value) => o.SetValue(PartNameProperty, value);
        public static string? GetPartName(DependencyObject o) => (string?)o.GetValue(PartNameProperty);

        /// <summary>Finds a named rotating sub-model; its Transform is a RotateTransform3D about the part's pivot.</summary>
        public static Model3DGroup? FindMoving(Model3D root, string name)
        {
            if (root is not Model3DGroup g) return null;
            if (string.Equals(GetPartName(g), name, StringComparison.OrdinalIgnoreCase)) return g;
            foreach (var c in g.Children)
            {
                var found = FindMoving(c, name);
                if (found != null) return found;
            }

            return null;
        }

        /// <summary>Sets the angle (degrees) of a named rotating sub-model; false if there is none.</summary>
        public static bool SetMovingAngle(Model3D root, string name, double degrees)
        {
            if (FindMoving(root, name)?.Transform is RotateTransform3D rt && rt.Rotation is AxisAngleRotation3D aa && !aa.IsFrozen)
            {
                aa.Angle = degrees;
                return true;
            }

            return false;
        }

        /// <summary>Wheel with tyre about the local Y axis, centred on the origin (mm).</summary>
        public static Model3DGroup Wheel(double diameter = 65, double width = 26, string style = "tt") =>
            Instance(PartModels.Of(new ModelRequest("wheel", $"{diameter:0.##}|{width:0.##}|{style}", b => Gen.Wheel(b, diameter, width, style)))).Root;

        /// <summary>Propeller about the local Z axis, hub centred on the origin (mm); blades in the XY plane.</summary>
        public static Model3DGroup Propeller(double diameter = 55, int blades = 2, uint rgb = 0xE5484D) =>
            Instance(PartModels.Of(new ModelRequest("prop", $"{diameter:0.##}|{blades}|{rgb:X6}", b => Gen.Propeller(b, diameter, blades, rgb)))).Root;

        /// <summary>
        /// Mounts a wheel on a motor's output shaft (inside the "shaft" moving part, so turning the
        /// shaft turns the wheel). The wheel group is named "wheel"; returns null when the model has no shaft.
        /// </summary>
        public static Model3DGroup? AttachWheel(ComponentInstance motor, double diameter = 65, double width = 26)
        {
            var shaft = motor.Find("shaft");
            if (shaft == null) return null;
            var dir = shaft.Tip - shaft.Pivot;
            if (dir.LengthSquared < 1e-9) dir = shaft.Axis;
            dir.Normalize();
            var wheel = Wheel(diameter, width);
            var up = new Vector3D(0, 1, 0);
            var axis = Vector3D.CrossProduct(up, dir);
            double dot = Math.Max(-1, Math.Min(1, Vector3D.DotProduct(up, dir)));
            var rot = axis.LengthSquared < 1e-12 ? (dot > 0 ? Matrix3D.Identity : WpfMx.Rz(180)) : WpfMx.R(axis, Math.Acos(dot) * 180 / Math.PI);
            var centre = shaft.Tip - dir * Math.Min(width / 2, 6);
            wheel.Transform = new MatrixTransform3D(rot * WpfMx.T(centre.X, centre.Y, centre.Z));
            SetPartName(wheel, "wheel");
            shaft.Group.Children.Add(wheel);
            return wheel;
        }

        /// <summary>A part model of the core's as a placed one.</summary>
        internal static ComponentInstance Instance(PartModel model) => ModelTemplate.Of(model).Instantiate();
    }
}
