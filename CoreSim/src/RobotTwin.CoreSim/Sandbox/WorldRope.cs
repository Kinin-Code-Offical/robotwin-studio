using System.Collections.Generic;
using System.Text.Json.Serialization;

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
    }

    /// <summary>[dr-ip-makara] A rope's end: a point in a part's own frame (m), or in the world when the part is none.</summary>
    public sealed class WorldRopeEnd
    {
        /// <summary>The part it is tied to; empty = a point fixed in the world.</summary>
        public string ObjectId { get; set; } = string.Empty;

        public double X { get; set; }

        public double Y { get; set; }

        public double Z { get; set; }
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

        /// <summary>A rope's friction on a pulley, a drum or a peg when none is given.</summary>
        public const double DefaultFriction = 0.25;
    }
}
