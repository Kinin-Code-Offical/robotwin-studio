using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Media3D;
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
        private static WaterBody WaterOf(WorldObject o)
        {
            double P(string key, double fallback) => o.Parameters.TryGetValue(key, out var s) && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
            var a = o.Pose.ToWorld(new Vec3(-o.SizeX / 2, -o.SizeY / 2, 0));
            var c = o.Pose.ToWorld(new Vec3(o.SizeX / 2, o.SizeY / 2, o.SizeZ));
            var lo = new Vec3(Math.Min(a.X, c.X), Math.Min(a.Y, c.Y), Math.Min(a.Z, c.Z));
            var hi = new Vec3(Math.Max(a.X, c.X), Math.Max(a.Y, c.Y), Math.Max(a.Z, c.Z));
            return new WaterBody
            {
                Id = o.Id, Liquid = Liquids.Find(o.Parameters[WorldPhysics.WaterKey]), Min = lo, Max = hi, SurfaceZ = hi.Z,
                WaveAmplitude = Math.Max(0, P("water.wave", 0)), WaveLength = Math.Max(0.01, P("water.wavelength", 2)),
                WaveDirectionDeg = P("water.wavedir", 0), Current = new Vec3(P("water.current.x", 0), P("water.current.y", 0), 0)
            };
        }

        private void UpdateWaters(WorldPhysics? physics)
        {
            if (World == null) return;
            var bodies = new List<(WaterBody Body, double Time)>();
            if (Playback is { } pb)
            {
                foreach (var o in World.Objects)
                    if (WorldPhysics.IsOpenWater(o)) bodies.Add((WaterOf(o), pb.Time));
            }
            else if (physics != null)
            {
                foreach (var w in physics.Waters) bodies.Add((w, physics.Scene.Time));
            }

            if (bodies.Count == 0)
            {
                if (_waterVisual.Content != null) _waterVisual.Content = null;
                return;
            }

            var group = new Model3DGroup();
            foreach (var (w, t) in bodies)
            {
                if (!_items.TryGetValue(w.Id, out var it)) continue;
                double sx = w.Max.X - w.Min.X, sy = w.Max.Y - w.Min.Y;
                if (!(sx > 0 && sy > 0)) continue;
                // a cell an eighth of a wave (a still pool a few cells), at most 96 along a side
                double cell = w.WaveAmplitude > 0 ? w.WaveLength / 8 : Math.Max(sx, sy) / 4;
                int nx = Math.Max(2, Math.Min(96, (int)Math.Ceiling(sx / cell) + 1)), ny = Math.Max(2, Math.Min(96, (int)Math.Ceiling(sy / cell) + 1));
                var mesh = new MeshGeometry3D();
                var pts = new Point3DCollection(nx * ny + 2 * (nx + ny) * 2);
                var idx = new Int32Collection();
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < ny; j++)
                    {
                        double x = w.Min.X + sx * i / (nx - 1), y = w.Min.Y + sy * j / (ny - 1);
                        pts.Add(new Point3D(x, y, Math.Min(w.Max.Z + w.WaveAmplitude, w.SurfaceAt(x, y, t))));
                    }

                for (int i = 0; i + 1 < nx; i++)
                    for (int j = 0; j + 1 < ny; j++)
                    {
                        int a = i * ny + j, b = (i + 1) * ny + j, c = (i + 1) * ny + j + 1, d = i * ny + j + 1;
                        idx.Add(a);
                        idx.Add(b);
                        idx.Add(c);
                        idx.Add(a);
                        idx.Add(c);
                        idx.Add(d);
                    }

                // its four sides, from the surface's edge down to the floor
                void Side(IList<int> edge)
                {
                    int start = pts.Count;
                    foreach (int k in edge)
                    {
                        var top = pts[k];
                        pts.Add(top);
                        pts.Add(new Point3D(top.X, top.Y, w.Min.Z));
                    }

                    for (int e = 0; e + 1 < edge.Count; e++)
                    {
                        int a = start + 2 * e, b = a + 1, c = a + 3, d = a + 2;
                        idx.Add(a);
                        idx.Add(b);
                        idx.Add(c);
                        idx.Add(a);
                        idx.Add(c);
                        idx.Add(d);
                    }
                }

                var south = new List<int>();
                var north = new List<int>();
                var west = new List<int>();
                var east = new List<int>();
                for (int i = 0; i < nx; i++)
                {
                    south.Add(i * ny);
                    north.Add(i * ny + ny - 1);
                }

                for (int j = 0; j < ny; j++)
                {
                    west.Add(j);
                    east.Add((nx - 1) * ny + j);
                }

                Side(south);
                Side(north);
                Side(west);
                Side(east);
                mesh.Positions = pts;
                mesh.TriangleIndices = idx;
                mesh.Freeze();
                var look = LiquidLookOf(LiquidKind.Find(WorldPhysics.IsOpenWater(it.Object) ? it.Object.Parameters[WorldPhysics.WaterKey] : "water"));
                group.Children.Add(new GeometryModel3D(mesh, look) { BackMaterial = look });
                it.Current = Hidden;   // its box steps aside while the waves are drawn (placed again when stopped)
            }

            if (group.CanFreeze) group.Freeze();
            _waterVisual.Content = group;
            if (!_view.Children.Contains(_waterVisual)) _view.Children.Add(_waterVisual);
        }
    }
}
