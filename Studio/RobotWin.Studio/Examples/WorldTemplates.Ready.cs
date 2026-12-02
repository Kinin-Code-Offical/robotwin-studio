using System;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Examples
{
    /// <summary>
    /// [api-sablon] What the core's template builders (Sandbox/WorldExamples.Templates.cs) take from the app's 3D models: a
    /// motor's shaft and a pack's body as the models give them, so a template the app opens stands on its own models.
    /// </summary>
    public static partial class WorldTemplates
    {
        private static Vec3 V(System.Windows.Media.Media3D.Point3D p) => new Vec3(p.X, p.Y, p.Z);

        private static Vec3 V(System.Windows.Media.Media3D.Vector3D v) => new Vec3(v.X, v.Y, v.Z);

        /// <summary>The detailed TT gear motor's shaft and gearbox height.</summary>
        private static (System.Windows.Media.Media3D.Point3D Pivot, System.Windows.Media.Media3D.Vector3D Axis, double Height) TtMount() =>
            World.ObjectModels.Mount(Lib, "motor-tt");

        /// <summary>The 8520 coreless motor's shaft.</summary>
        private static (System.Windows.Media.Media3D.Point3D Pivot, System.Windows.Media.Media3D.Vector3D Axis, double Height) CorelessMount() =>
            World.ObjectModels.Mount(Lib, "motor-8520");

        /// <summary>Where a pack's body centre lies in its own frame (its collision box's middle).</summary>
        private static Vec3 PackCentre(string presetId)
        {
            var w = new WorldDocument();
            var bat = w.AddComponent(Lib, presetId, new WorldPose());
            var body = World.ObjectModels.Build(bat, w, Lib);
            var cb = body.CollisionBounds.IsEmpty ? body.Bounds : body.CollisionBounds;
            return new Vec3(cb.X + cb.SizeX / 2, cb.Y + cb.SizeY / 2, 0);
        }
    }
}
