using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Fluids;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.World
{
    /// <summary>
    /// [f-acik-su] Open water (a pool, a lake, a stretch of sea; CoreSim Sandbox/WorldPhysics.Water.cs) is drawn as its
    /// waves stand: its surface a grid over the basin at the height WaterBody.SurfaceAt gives at that time, its sides down
    /// to the basin's floor, in its liquid's look. While the world runs, the physics' water at its time; in a replay, the
    /// same water made again from the document (its waves are fixed by its parameters) at the replay's time. Its box is
    /// scaled away meanwhile, as a cloth's is; stopped, the box shows the still basin.
    /// </summary>
    public sealed partial class WorldScene
    {
        private readonly ModelVisual3D _waterVisual = new ModelVisual3D();

        /// <summary>A document's open water as the physics makes it (its box in the world, its waves and current).</summary>
        private WaterBody WaterOf(WorldObject o) =>
            WorldPhysics.WaterOf(o, new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0), new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ), World!.Environment.Gravity);   // [su-donuk]

        // [per-kilit] what the frame took of the waters under the gate: each one's copy and its time, built after the gate
        private List<(WaterBody Body, double Time)>? _watersTaken;

        /// <summary>
        /// [per-kilit] Under the gate: each open water's copy (<see cref="WaterBody.Snapshot"/>, the physics carries on with
        /// its own) and its time; its box steps aside now, as the frame places the boxes before the waves are built. The waves'
        /// mesh is built after the gate (<see cref="BuildWaters"/>), at once outside a frame.
        /// </summary>
        private void UpdateWaters(IEngineView? run)
        {
            if (World == null) return;
            var bodies = new List<(WaterBody Body, double Time)>();
            if (Playback is { } pb)
            {
                foreach (var o in World.Objects)
                    if (WorldPhysics.IsOpenWater(o)) bodies.Add((WaterOf(o), pb.Time));
            }
            else if (run != null)
            {
                foreach (var w in run.Waters()) bodies.Add((w, run.Time));
            }

            if (bodies.Count == 0)
            {
                _watersTaken = null;
                if (_waterVisual.Content != null) _waterVisual.Content = null;
                return;
            }

            foreach (var (w, _) in bodies)
                if (_items.TryGetValue(w.Id, out var it)) it.Current = Hidden;   // its box steps aside while the waves are drawn (placed again when stopped)
            _watersTaken = bodies;
            if (!_inFrame) BuildWaters();
        }

        /// <summary>[per-kilit] The waves' mesh from what the frame took, after the gate.</summary>
        private void BuildWaters()
        {
            var bodies = _watersTaken;
            if (bodies == null) return;
            _watersTaken = null;
            var group = new Model3DGroup();
            foreach (var (w, t) in bodies)
            {
                if (!_items.TryGetValue(w.Id, out var it)) continue;
                // [basliksiz-render-kumas] the core's mesh, the one the headless camera draws
                var built = RobotTwin.CoreSim.Automation.VisualMeshes.Water(w, t);
                if (built.TriangleCount == 0) continue;
                var mesh = new MeshGeometry3D();
                var pts = new Point3DCollection(built.Vertices.Count);
                foreach (var v in built.Vertices) pts.Add(new Point3D(v.X, v.Y, v.Z));
                var idx = new Int32Collection(built.Indices);
                mesh.Positions = pts;
                mesh.TriangleIndices = idx;
                mesh.Freeze();
                var look = LiquidLookOf(LiquidKind.Find(WorldPhysics.IsOpenWater(it.Object) ? it.Object.Parameters[WorldPhysics.WaterKey] : "water"));
                group.Children.Add(new GeometryModel3D(mesh, look) { BackMaterial = look });
            }

            if (group.CanFreeze) group.Freeze();
            _waterVisual.Content = group;
            if (!_view.Children.Contains(_waterVisual)) _view.Children.Add(_waterVisual);
        }
    }
}
