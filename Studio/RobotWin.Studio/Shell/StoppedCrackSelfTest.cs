using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [yarim-catlak] --selftest: a clamped concrete bar struck again and again too weakly to part. The World draws a line round each crack that stopped, as
    /// deep as the run says, longer after the next blow, and takes it away once the bar is in pieces; [catlak-kayit] a replay of it shows the same at each moment.
    /// </summary>
    internal static class StoppedCrackSelfTest
    {
        private sealed class Moment : IScenePlayback
        {
            public WorldPhysics Physics = null!;
            public BreakTrack Track = null!;
            public double Time { get; set; }
            public (Vec3 Position, Quat Orientation)? PoseOf(string objectId) => Physics.PoseOf(objectId);
            public double PortAngle(string objectId) => 0;
            public double Value(string channel) => double.NaN;
            public List<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? BrokenAt(string objectId) => Track.At(objectId, Time);
            public IReadOnlyList<string> BrokenIds => Track.Stages.Select(s => s.ObjectId).Distinct().ToList();
            public List<(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>? CracksAt(string objectId) =>
                PoseOf(objectId) is { } pose ? Track.CracksAt(objectId, Time, pose) : null;
            public IReadOnlyList<string> CrackedIds => Track.CrackStages.Select(s => s.ObjectId).Distinct().ToList();
        }

        public static string Check()
        {
            var library = PartLibrary.Default;
            var world = new WorldDocument();
            (world.Environment.Gravity, world.Environment.Fracture, world.Sdk.Aero.Drag) = (0, true, false);
            var block = world.AddBody("box", 0.05, 0.05, 0.05, new WorldPose { X = -0.025, Z = 1 }, "ÇELİK");
            block.IsStatic = true;
            const double long_ = 0.1, high = 0.012;
            var bar = world.AddBody("box", long_, 0.01, high, new WorldPose { X = long_ / 2, Z = 1 - high / 2 }, "BETON");
            world.Joints.Add(new WorldJoint { Id = "J1", Kind = WorldJointKind.Fixed, ObjectA = bar.Id, ObjectB = block.Id, AnchorX = 0, AnchorZ = 1 });
            var hammer = world.AddBody("box", 0.01, 0.01, 0.01, new WorldPose { X = long_ - 0.005, Z = 1 + high / 2 + 0.001 }, "ÇELİK");
            hammer.MassKg = 0.2;

            using var run = new WorldRunner(world, new RunnerOptions { Library = library });
            var view = new RunnerEngine(run).View;
            var physics = run.Physics!;
            var falls = physics.Scene.Bodies.Single(b => ReferenceEquals(b.Tag, hammer));
            var scene = new WorldScene { Library = library };
            scene.Load(world);
            double last = 0;
            var track = new BreakTrack();
            var seenAt = new List<(double Time, double Deep)>();
            for (int blow = 0; blow < 12; blow++)
            {
                (falls.Position, falls.Orientation, falls.Velocity, falls.AngularVelocity) = (new Vec3(long_ - 0.005, 0, 1 + high / 2 + 0.0055), Quat.Identity, new Vec3(0, 0, -0.22), Vec3.Zero);
                double until = physics.Scene.Time + 0.03;
                while (physics.Scene.Time < until && physics.Breaks.Count == 0) physics.Advance(physics.Step, null);
                track.Add(physics.Scene.Time, physics);
                scene.ShowBroken(view);
                var drawn = scene.CracksDrawn(bar.Id);
                if (physics.Breaks.Count > 0)
                {
                    if (last == 0) return "it parted before a crack was seen";
                    if (drawn.Count > 0) return "the crack is still drawn on the pieces' whole";
                    var replay = new Moment { Physics = physics, Track = track };
                    scene.Playback = replay;
                    foreach (var (time, was) in seenAt.Prepend((Time: 0, Deep: 0)).Append((Time: physics.Scene.Time, Deep: 0)))
                    {
                        replay.Time = time;
                        scene.ShowPlayback(null);
                        var then = scene.CracksDrawn(bar.Id);
                        if (then.Count != (was > 0 ? 1 : 0) || was > 0 && System.Math.Abs(then[0].SizeZ - was) > 1e-6)
                            return string.Format(CultureInfo.InvariantCulture, "the replay at {0:0.000} s: {1} cracks, {2:0.00} mm, it was {3:0.00} mm", time, then.Count, then.Count > 0 ? then[0].SizeZ * 1e3 : 0, was * 1e3);
                    }

                    return "";
                }

                var crack = physics.StoppedCracks.SingleOrDefault();
                if (crack == null || drawn.Count != 1) return string.Format(CultureInfo.InvariantCulture, "after blow {0}: {1} cracks, {2} drawn", blow + 1, physics.StoppedCracks.Count, drawn.Count);
                double deep = crack.Share * high, seen = drawn[0].SizeZ, wide = drawn[0].SizeY;
                if (System.Math.Abs(seen - deep) > 0.03 * high || wide < 0.0099 || wide > 0.0105)
                    return string.Format(CultureInfo.InvariantCulture, "after blow {0}: {1:0.00} mm deep, drawn {2:0.00} mm deep and {3:0.00} mm wide", blow + 1, deep * 1e3, seen * 1e3, wide * 1e3);
                if (!(crack.Share > last)) return "the next blow took it no further";
                last = crack.Share;
                seenAt.Add((physics.Scene.Time, seen));
            }

            return string.Format(CultureInfo.InvariantCulture, "it never parted: {0:0.00} of its depth", last);
        }
    }
}
