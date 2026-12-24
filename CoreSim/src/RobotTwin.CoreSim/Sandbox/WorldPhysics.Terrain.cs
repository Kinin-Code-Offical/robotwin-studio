using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    // [terrain] The world's sculpted terrain and static props in the physics scene.
    public sealed partial class WorldPhysics
    {
        /// <summary>The world's terrain becomes the ground (shared with the editor: sculpting acts at once).</summary>
        private void ConfigureTerrain(WorldDocument world)
        {
            if (world.Terrain is not { } map) return;
            var surface = new TerrainSurface(map);
            Scene.Terrain = surface;
            // [e-toprak] loose ground keeps what the run does to it (ruts, pits, heaps, moisture) beside the map, never in it
            if (!surface.HasLooseGround) return;
            _terrainRun = new TerrainRun(map);
            // [zemin-kosunun] the ground is the running world's: a second physics on the same document (a picture laying its
            // cables, a check, a flow's solids) smoothed the ruts and pits the run stood in
            if (world.Ground.Running is not { } running || !ReferenceEquals(map.Run, running)) map.Run = _terrainRun;
        }

        /// <summary>[zemin-kosunun] This physics is the world's run: the ground is its own until <see cref="EndRun"/>.</summary>
        public void HoldGround()
        {
            if (_terrainRun is not { } run) return;
            _world.Ground.Running = run;
            run.Map.Run = run;
        }

        private TerrainRun? _terrainRun;

        /// <summary>[e-toprak] The run's ground (ruts, pits, heaps, moisture); null on rigid ground.</summary>
        public TerrainRun? TerrainRun => _terrainRun;

        /// <summary>[e-toprak] The run is over: the ground is the editor's again (call when the simulation stops).</summary>
        public void EndRun()
        {
            if (_terrainRun is { } run && ReferenceEquals(run.Map.Run, run)) run.Map.Run = null;
            if (_terrainRun != null && ReferenceEquals(_world.Ground.Running, _terrainRun)) _world.Ground.Running = null;
            _terrainRun = null;
        }

        /// <summary>
        /// Static props (stairs, pipes, trees, walls …) collide as their convex pieces instead of
        /// one convex hull of the whole mesh. Moving props (cones, boxes) take the normal path.
        /// </summary>
        private bool TryAddProp(WorldObject o)
        {
            if (!o.IsStatic || o.Kind != WorldObjectKind.Model || !o.Parameters.TryGetValue(TerrainProps.Key, out var id)) return false;
            var def = TerrainProps.Find(id);
            if (def == null) return false;
            var size = TerrainProps.SizeOf(o.Parameters, def);
            var q = o.Pose.Orientation;
            string material = MaterialOf(o).Surface;
            int k = 0;
            foreach (var c in TerrainProps.Colliders(def.Id, size, WorldBuilding.SeedOf(o)))
            {
                SceneBody body;
                if (c.IsBox)
                {
                    body = SceneBody.StaticBox(o.Id + "#" + k, c.Size, o.Pose.ToWorld(c.Center), q * c.Orientation, material);
                }
                else
                {
                    var pts = new Vec3[c.Points!.Count];
                    for (int i = 0; i < pts.Length; i++) pts[i] = o.Pose.ToWorld(c.Points[i]);
                    body = SceneBody.StaticHull(o.Id + "#" + k, pts, material);
                }

                body.Tag = o;
                Scene.AddBody(body);
                k++;
            }

            return true;
        }
    }
}
