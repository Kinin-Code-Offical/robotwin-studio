using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media.Media3D;
using RobotTwin.CoreSim.Analysis;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;
using RobotWin.Studio.World;

namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [parca-kopma] --selftest: two boards that strike each other at 25 m/s, drawn as the World draws them. Every part is where the physics
    /// has it, on its board or off it, a cable's end is in the header that came off with it, and the boards are whole again when the run ends.
    /// </summary>
    internal static class BrokenBoardSelfTest
    {
        private sealed class Moment : IScenePlayback
        {
            public WorldPhysics Physics = null!;
            public BreakTrack Track = null!;
            public double Time => Physics.Scene.Time;
            public (Vec3 Position, Quat Orientation)? PoseOf(string objectId) => Physics.PoseOf(objectId);
            public double PortAngle(string objectId) => 0;
            public double Value(string channel) => double.NaN;
            public List<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? BrokenAt(string objectId) => Track.At(objectId, Time);
            public IReadOnlyList<string> BrokenIds => Track.Stages.Select(s => s.ObjectId).Distinct().ToList();
        }

        public static string Check()
        {
            var library = PartLibrary.Default;
            var world = WorldExamples.TwoBoards(library);
            world.Environment.Fracture = true;
            var boards = world.Objects.Where(o => o.Kind == WorldObjectKind.Board).ToList();
            world.Loads = new List<TimedLoad> { new TimedLoad { Id = "blow", Target = boards[0].Id, Kind = TimedLoadKind.Velocity, X = 25, Z = 1 } };
            var physics = WorldPhysics.Build(world, new ApproximateGeometry(world, library).GeometryOf, null);
            var track = new BreakTrack();
            var scene = new WorldScene { Library = library };
            scene.Load(world);
            var before = Places();
            var wrong = new List<string>();
            while (physics.Scene.Time < 0.006)
            {
                physics.Advance(physics.Step, null);
                track.Add(physics.Scene.Time, physics);
            }

            int off = physics.Breaks.Count(b => b.Part != null);
            if (off < 2) return $"only {off} parts came off";
            scene.Playback = new Moment { Physics = physics, Track = track };
            scene.ShowPlayback(null);

            // a part's model is not centred on its body: it stands as far from its board's frame, or its own, as it did on the whole board
            var now = Places();
            foreach (var ((id, name), at) in before)
            {
                if (!now.TryGetValue((id, name), out var drawn))
                {
                    wrong.Add($"{id}/{name} is not drawn");
                    continue;
                }

                var o = boards.First(b => b.Id == id);
                var local = o.Pose.Orientation.InverseRotate(new Vec3(at.X, at.Y, at.Z) - o.Pose.Position);
                var (position, turned) = physics.PoseOfPart(id, name)!.Value;
                var due = position + turned.Rotate(local);
                double apart = (new Vec3(drawn.X, drawn.Y, drawn.Z) - due).Length;
                if (apart > 1e-4) wrong.Add(string.Format(CultureInfo.InvariantCulture, "{0}/{1} is drawn {2:0.0} mm away from where it is", id, name, apart * 1e3));
            }

            foreach (var c in world.Cables)
                foreach (var end in new[] { c.A, c.B })
                {
                    var o = boards.First(b => b.Id == end.ObjectId);
                    var pin = scene.PinsOf(o.Id).First(p => p.Pin == end.Pin).Local;
                    var (position, turned) = physics.PoseOfPart(o.Id, end.Pin.Split('.')[0])!.Value;
                    var anchor = scene.WorldAnchor(o, end.Pin);
                    double apart = (new Vec3(anchor.X, anchor.Y, anchor.Z) - position - turned.Rotate(new Vec3(pin.X, pin.Y, pin.Z))).Length;
                    if (apart > 1e-4) wrong.Add(string.Format(CultureInfo.InvariantCulture, "{0}'s end at {1}/{2} is {3:0.0} mm away from its pin", c.Id, o.Id, end.Pin, apart * 1e3));
                }

            foreach (var o in boards)
                if (scene.PrintedAreaOf(o.Id) is var (top, under) && !(top > 0.9 * under && top < 1.1 * under)) wrong.Add($"{o.Id}'s print covers {top * 1e4:0.0} cm² above and {under * 1e4:0.0} cm² below");

            scene.Playback = null;
            scene.ShowPlayback(null);
            foreach (var (part, at) in Places())
                if ((at - before[part]).Length > 1e-6) wrong.Add($"{part.Item1}/{part.Item2} is not back on its board");
            return string.Join("; ", wrong);

            Dictionary<(string, string), Point3D> Places() => boards.SelectMany(o => scene.BoardPartsDrawn(o.Id).Select(p => (Key: (o.Id, p.RefDes), p.At))).ToDictionary(p => p.Key, p => p.At);
        }
    }
}
