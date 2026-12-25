using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [dr-ip-makara] A mechanical rope, string or wire of the world (no current): its two ends tied to points on parts (or
    /// to the world), laid round the parts in <see cref="Wraps"/> in order (pulleys, drums, pegs). As the rigid solver's
    /// tether wrapped round them (Mechanics/PhysicsScene.Ropes.cs): it pulls only, holds its length, loads the parts it
    /// wraps, turns them by its friction on them and slips on them past the capstan's limit.
    /// </summary>
    public sealed class WorldRope
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>[l1-l2] The robot that brought it (<see cref="WorldRobot.Id"/>); null for the world's own.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Robot { get; set; }

        public WorldRopeEnd A { get; set; } = new WorldRopeEnd();

        public WorldRopeEnd B { get; set; } = new WorldRopeEnd();

        /// <summary>The parts it goes round, from end A to end B.</summary>
        public List<WorldRopeWrap> Wraps { get; set; } = new List<WorldRopeWrap>();

        /// <summary>Its length (m); 0 = just taut along its way where the parts are when the run starts.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Length { get; set; }

        /// <summary>Its diameter (m).</summary>
        public double Diameter { get; set; } = 0.004;

        /// <summary>Its material's Young's modulus (Pa): about 2 GPa for a nylon cord, 200 GPa for a steel wire.</summary>
        public double Modulus { get; set; } = 2e9;

        public WorldRope Clone()
        {
            var r = (WorldRope)MemberwiseClone();
            r.A = A.Clone();
            r.B = B.Clone();
            r.Wraps = Wraps.ConvertAll(w => w.Clone());
            return r;
        }
    }

    /// <summary>[dr-ip-makara] A rope's end: a point in a part's own frame (m), or in the world when the part is none.</summary>
    public sealed class WorldRopeEnd
    {
        /// <summary>The part it is tied to; empty = a point fixed in the world.</summary>
        public string ObjectId { get; set; } = string.Empty;

        public double X { get; set; }

        public double Y { get; set; }

        public double Z { get; set; }

        public WorldRopeEnd Clone() => (WorldRopeEnd)MemberwiseClone();
    }

    /// <summary>
    /// [dr-ip-makara] A part a rope goes round: the circle it bears on (its centre and axis in the part's own frame, its
    /// radius), which way round, and the rope's friction on it.
    /// </summary>
    public sealed class WorldRopeWrap
    {
        public string ObjectId { get; set; } = string.Empty;

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double X { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Y { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Z { get; set; }

        /// <summary>The axis it turns about, in the part's frame: a cylinder's own Z by default.</summary>
        public double AxisX { get; set; }

        public double AxisY { get; set; }

        public double AxisZ { get; set; } = 1;

        /// <summary>The radius the rope lies at (m); 0 = the part's own (a cylinder's, a wheel's).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double Radius { get; set; }

        /// <summary>
        /// +1: round it counter-clockwise about its axis, −1: clockwise; 0 = the way that bends the rope round it rather than
        /// through it (the side away from the straight line between its neighbours).
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Side { get; set; }

        /// <summary>The rope's friction on it (μ); null = a rope on a machined pulley's groove (0.25). 0 slides freely.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Friction { get; set; }

        /// <summary>[ip-tur] The whole turns it is laid round it with, besides the arc from where it comes to where it goes: a rope on a winch's drum has several.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Turns { get; set; }

        /// <summary>The most turns a rope is laid round a part with.</summary>
        public const int MaxTurns = 1000;

        /// <summary>A rope's friction on a pulley, a drum or a peg when none is given.</summary>
        public const double DefaultFriction = 0.25;

        public WorldRopeWrap Clone() => (WorldRopeWrap)MemberwiseClone();
    }

    /// <summary>
    /// [ip-cizim] A rope's way where its parts stand, without a run: the straight runs and the arcs round its wraps, as the
    /// run lays it when it starts (the same circles, the same sides, the same solver geometry), and its length laid just
    /// taut. The view draws a rope with it while the world is stopped, and while it is being drawn.
    /// </summary>
    public static class WorldRopes
    {
        private static readonly PhysicsScene Scratch = new PhysicsScene();

        /// <summary>The circle a rope bears on round a part (world): its centre, its axis, its radius.</summary>
        internal static (Vec3 Centre, Vec3 Axis, double Radius) WrapCircle(WorldObject o, Vec3 position, Quat orientation, WorldRopeWrap w)
        {
            var centre = position + orientation.Rotate(new Vec3(w.X, w.Y, w.Z));
            var axis = orientation.Rotate(new Vec3(w.AxisX, w.AxisY, w.AxisZ)).Normalized();
            if (axis.LengthSquared < 0.5) axis = orientation.Rotate(Vec3.UnitZ);
            double radius = w.Radius > 0 ? w.Radius : o.Shape == "cylinder" || o.Shape == "wheel" ? o.SizeX / 2 : 0.5 * Math.Min(o.SizeX, o.SizeY);
            return (centre, axis, Math.Max(1e-4, radius));
        }

        /// <summary>The side that bends a rope round a wrap rather than through it: away from the line between its neighbours.</summary>
        internal static int AutoSide(Vec3 prev, Vec3 centre, Vec3 next, Vec3 axis) => (next - prev).Cross(centre - prev).Dot(axis) > 0 ? -1 : 1;

        /// <summary>
        /// The way and the taut length of <paramref name="rope"/> with its parts where <paramref name="poseOf"/> puts them (the
        /// world's own poses when null); null when it cannot be laid (a part missing, an end inside a wrap).
        /// </summary>
        public static (IReadOnlyList<Vec3> Way, double Length)? Lay(WorldDocument world, WorldRope rope, Func<string, (Vec3 Position, Quat Orientation)?>? poseOf = null)
        {
            poseOf ??= id => world.Find(id) is { } o ? (o.Pose.Position, o.Pose.Orientation) : null;
            Vec3? End(WorldRopeEnd e)
            {
                var local = new Vec3(e.X, e.Y, e.Z);
                if (string.IsNullOrEmpty(e.ObjectId)) return local;
                return poseOf(e.ObjectId) is { } p ? p.Position + p.Orientation.Rotate(local) : null;
            }

            if (End(rope.A) is not { } a || End(rope.B) is not { } b) return null;
            if (rope.Wraps.Count == 0) return (new[] { a, b }, (b - a).Length);
            var tether = new SceneTether(null, a, null, b);
            var centres = new List<Vec3>();
            var axes = new List<Vec3>();
            foreach (var w in rope.Wraps)
            {
                if (world.Find(w.ObjectId) is not { } o || poseOf(w.ObjectId) is not { } pose) return null;
                var (centre, axis, radius) = WrapCircle(o, pose.Position, pose.Orientation, w);
                tether.Wraps.Add(new TetherWrap(null, centre, axis, radius, w.Side >= 0 ? 1 : -1, w.Friction ?? WorldRopeWrap.DefaultFriction) { Turns = w.Turns });
                centres.Add(centre);
                axes.Add(axis);
            }

            for (int i = 0; i < rope.Wraps.Count; i++)
            {
                if (rope.Wraps[i].Side != 0) continue;
                var prev = i == 0 ? a : centres[i - 1];
                var next = i == rope.Wraps.Count - 1 ? b : centres[i + 1];
                tether.Wraps[i].Side = AutoSide(prev, centres[i], next, axes[i]);
            }

            lock (Scratch)
            {
                double length = Scratch.MeasureWrapped(tether);
                if (!(length > 0) || !double.IsFinite(length) || tether.WayPoints.Count < 2) return null;
                return (tether.WayPoints.ToArray(), length);
            }
        }
    }
}
