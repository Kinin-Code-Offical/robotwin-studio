using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [isil-temas] Under the thermal camera, the paths heat takes between parts (CoreSim WorldPhysics.HeatPaths): a line from
    /// the hotter part's middle to the colder's, thicker the more heat flows, with a dot at the colder end. Read under the
    /// frame's gate, built after it (per-kilit).
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _heatVisual = new ModelVisual3D();
        private List<(Point3D From, Point3D To, double FlowW)>? _heatTaken;

        /// <summary>Paths carrying less are not drawn (W).</summary>
        public const double LeastHeatShown = 0.01;

        private void HeatPathFrame()
        {
            var physics = Session?.Physics;
            if (_thermalAt == null || physics == null || Session!.State == Simulation.SimState.Stopped)
            {
                _heatTaken = new List<(Point3D, Point3D, double)>();
                if (!_inFrame) BuildHeatPaths();
                return;
            }

            var taken = new List<(Point3D, Point3D, double)>();
            foreach (var (from, to, flow) in physics.HeatPaths())
            {
                if (flow < LeastHeatShown) break;   // largest first
                if (physics.PoseOf(from) is not { } a || physics.PoseOf(to) is not { } b) continue;
                taken.Add((new Point3D(a.Position.X, a.Position.Y, a.Position.Z), new Point3D(b.Position.X, b.Position.Y, b.Position.Z), flow));
            }

            _heatTaken = taken;
            if (!_inFrame) BuildHeatPaths();
        }

        private void BuildHeatPaths()
        {
            if (_heatTaken is not { } taken) return;
            _heatTaken = null;
            if (taken.Count == 0)
            {
                if (_heatVisual.Content != null) _heatVisual.Content = null;
                return;
            }

            if (!_view.Children.Contains(_heatVisual)) _view.Children.Add(_heatVisual);
            var group = new Model3DGroup();
            var brush = new SolidColorBrush(Color.FromRgb(0xF2, 0x8C, 0x28));
            brush.Freeze();
            var look = new EmissiveMaterial(brush);
            look.Freeze();
            foreach (var (from, to, flow) in taken)
            {
                // 0.6 mm at 10 mW, a millimetre more for each tenfold
                double radius = 0.0006 + 0.001 * Math.Log10(Math.Max(1, flow / LeastHeatShown));
                group.Children.Add(new GeometryModel3D(Tube(new List<Point3D> { from, to }, radius, 6), look));
                group.Children.Add(new GeometryModel3D(Assembly3D.Mesh.Sphere(2.2 * radius, to.X, to.Y, to.Z, 8), look));
            }

            group.Freeze();
            _heatVisual.Content = group;
        }
    }
}
