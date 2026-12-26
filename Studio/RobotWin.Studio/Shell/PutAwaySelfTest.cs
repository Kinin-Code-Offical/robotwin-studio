using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [gizli-cizim] --selftest: a glass of water whose drops are drawn, its own box put away, and then every part put away for its stress mesh: each is
    /// selected, framed, brought into view and marked as before, and the view goes where it went.
    /// </summary>
    internal static class PutAwaySelfTest
    {
        private sealed class Pour : IScenePlayback
        {
            public WorldDocument World = null!;
            public double Time => 0;
            public (Vec3 Position, Quat Orientation)? PoseOf(string objectId) => World.Find(objectId) is { } o ? (o.Pose.Position, o.Pose.Orientation) : null;
            public double PortAngle(string objectId) => 0;
            public double Value(string channel) => double.NaN;

            public (float[] Positions, double Spacing, string Kind, float[]? Velocities)? LiquidAt(string objectId)
            {
                if (World.Find(objectId) is not { } o || !WorldPhysics.IsLiquid(o)) return null;
                var xyz = new List<float>();
                for (int i = 0; i < 216; i++)
                    xyz.AddRange(new[] { (float)(o.Pose.X + 0.004 * (i % 6)), (float)(o.Pose.Y + 0.004 * (i / 6 % 6)), (float)(o.Pose.Z + 0.004 * (i / 36)) });
                return (xyz.ToArray(), 0.004, "water", null);
            }
        }

        public static string Check()
        {
            var library = PartLibrary.Default;
            var world = WorldExamples.GlassPour(library);
            var scene = new WorldScene { Library = library };
            scene.Load(world);
            var ids = world.Objects.Select(o => o.Id).ToList();
            var whole = Framed();
            scene.Playback = new Pour { World = world };
            scene.ShowPlayback(null);
            var liquids = world.Objects.Where(WorldPhysics.IsLiquid).Select(o => o.Id).ToList();
            if (liquids.Count == 0 || liquids.Any(id => scene.WorldBoundsOf(id) != null)) return "the liquid's own box is still drawn beside its drops";
            string poured = Same("poured", whole, Framed());
            if (poured.Length > 0) return poured;
            scene.SetHidden(ids);
            return Same("all put away", whole, Framed());

            List<(string Id, System.Windows.Media.Media3D.Point3D At)> Framed()
            {
                var at = new List<(string, System.Windows.Media.Media3D.Point3D)>();
                foreach (string id in ids)
                {
                    scene.Select(id);
                    scene.FrameSelected();
                    at.Add((id, scene.ViewTarget));
                    scene.RevealSelected();
                    scene.Burst(id);
                }

                scene.Select(null);
                scene.FrameAll();
                scene.FrameSubject();
                scene.FrameCurrent();
                at.Add(("all", scene.ViewTarget));
                return at;
            }

            string Same(string when, List<(string Id, System.Windows.Media.Media3D.Point3D At)> was, List<(string Id, System.Windows.Media.Media3D.Point3D At)> now)
            {
                foreach (var (a, b) in was.Zip(now))
                    if ((a.At - b.At).Length > 1e-6) return $"{when}: {world.Find(a.Id)?.Name ?? a.Id} is framed {(a.At - b.At).Length * 1e3:0.0} mm from where it was";
                return string.Empty;
            }
        }
    }
}
