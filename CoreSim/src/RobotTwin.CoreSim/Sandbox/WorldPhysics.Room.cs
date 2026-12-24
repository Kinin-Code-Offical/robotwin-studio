using System;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [oda-duvari] What stands on the floor by the environment's own settings, as bodies of the scene: the walls round a bounded floor
    /// and its obstacles. A thing rolls against them, water stands behind them, and every ray meets them where a touch does.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>The id of a room's wall among the scene's bodies, as "obstacle" is an obstacle's.</summary>
        internal const string WallId = "wall";

        /// <summary>A wall's thickness, m, outwards from the floor's edge: as the app draws it.</summary>
        internal const double WallThickness = 0.02;

        /// <summary>The four walls round the floor, as high as <see cref="WorldSpec.WallHeight"/>: those along x close the corners.</summary>
        internal static (Vec3 Min, Vec3 Max)[] RoomWalls(WorldSpec env)
        {
            double w = env.Width / 2, d = env.Depth / 2, h = Math.Max(0.01, env.WallHeight), t = WallThickness;
            return new[]
            {
                (new Vec3(-w - t, -d - t, 0), new Vec3(w + t, -d, h)), (new Vec3(-w - t, d, 0), new Vec3(w + t, d + t, h)),
                (new Vec3(-w - t, -d, 0), new Vec3(-w, d, h)), (new Vec3(w, -d, 0), new Vec3(w + t, d, h))
            };
        }

        private void BuildRoom(WorldSpec env)
        {
            if (env.HasWalls)
                foreach (var (min, max) in RoomWalls(env))
                    Scene.AddBody(SceneBody.StaticBox(WallId, max - min, (min + max) * 0.5, Quat.Identity));
            foreach (var ob in env.Obstacles)
                Scene.AddBody(SceneBody.StaticBox("obstacle", new Vec3(ob.SizeX, ob.SizeY, ob.Height), new Vec3(ob.X, ob.Y, ob.Height / 2), Quat.Identity));
        }
    }
}
