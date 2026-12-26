using System;
using System.Collections.Generic;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Assembly3D
{
    // [montaj-kopan] A wheel that came off is no longer drawn on its axle, and a module that tore off lies where it fell, drawn as the part it is.
    public sealed partial class AssemblyScene
    {
        private Model3DGroup _chassis = new Model3DGroup();
        private readonly List<(Model3DGroup Model, int Index)> _wheels = new List<(Model3DGroup, int)>();
        private readonly Dictionary<string, (Model3DGroup Model, Matrix3D Place)> _carried = new Dictionary<string, (Model3DGroup, Matrix3D)>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<SceneBody> _gone = new HashSet<SceneBody>();

        private void UpdateCameOff(MechatronicSystem mech)
        {
            foreach (var (model, index) in _wheels) Show(_chassis, model, index >= mech.Wheels.Count || !mech.Wheels[index].Detached);
            foreach (var off in mech.DetachedModules)
            {
                if (!_carried.TryGetValue(off.Mount.RefDes, out var part)) continue;
                if (_gone.Add(off.Body))
                {
                    Show(_chassis, part.Model, false);
                    Show(Root, part.Model, true);
                }

                part.Model.Transform = new MatrixTransform3D(part.Place * PoseMatrix(off.Now(Vec3.Zero), off.Body.Orientation));
            }
        }

        private void PutBack()
        {
            foreach (var (model, _) in _wheels) Show(_chassis, model, true);
            if (_gone.Count == 0) return;
            _gone.Clear();
            foreach (var (model, place) in _carried.Values)
            {
                Show(Root, model, false);
                Show(_chassis, model, true);
                model.Transform = new MatrixTransform3D(place);
            }
        }

        private static void Show(Model3DGroup on, Model3D model, bool shown)
        {
            if (on.Children.Contains(model) == shown) return;
            if (shown) on.Children.Add(model);
            else on.Children.Remove(model);
        }

        /// <summary>Where a wheel is drawn on the vehicle, and where a carried part's middle is in the world (for --selftest); null: not drawn there.</summary>
        internal Rect3D? DrawnWheel(int index)
        {
            foreach (var (model, i) in _wheels)
                if (i == index && _chassis.Children.Contains(model)) return model.Bounds;
            return null;
        }

        internal Point3D? DrawnAt(string refDes)
        {
            if (!_carried.TryGetValue(refDes, out var part)) return null;
            var b = part.Model.Bounds;
            var middle = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
            return Root.Children.Contains(part.Model) ? middle : _chassis.Children.Contains(part.Model) ? ToWorld(_comOffset.Transform(middle)) : (Point3D?)null;
        }
    }
}
