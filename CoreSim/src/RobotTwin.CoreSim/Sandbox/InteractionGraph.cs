using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[hf-cizge] What joins two things in the world now.</summary>
    public enum InteractionKind
    {
        /// <summary>Touching: the contact's normal force (N).</summary>
        Contact,

        /// <summary>A joint between two parts or a part and the world: its reaction force (N).</summary>
        Joint,

        /// <summary>A mechanical rope from one end to the other, and between each and the pulleys it runs round: its tension (N).</summary>
        Rope,

        /// <summary>A cable between two parts' pins: its current (A).</summary>
        Cable,

        /// <summary>A heat path, between two parts or a part and the room's air: its conductance (W/K).</summary>
        Heat,

        /// <summary>A magnet's or a coil's pull on steel, or two magnets' push or pull by their poles: the force (N).</summary>
        Magnet,

        /// <summary>A liquid pressing on a part it touches: its push (N).</summary>
        Liquid,

        /// <summary>A closed vessel's gas pressing its lid off it: the force (N).</summary>
        Gas,

        /// <summary>Two windings coupled through their fields: their mutual inductance (H).</summary>
        Induction,

        /// <summary>A light lighting a light sensor's face: its share of the illuminance there (lx).</summary>
        Light,

        /// <summary>[cizge-neden] Two parts that see each other giving each other heat as light: the conductance their temperatures make of it (W/K).</summary>
        Radiation,

        /// <summary>[cizge-neden] Gears, a belt, a screw's nut, a cam or a joint that follows another: what it pushes the first joint's part with (N·m at a hinge, N at a slide).</summary>
        Coupling,

        /// <summary>[cizge-neden] The air one part throws over another, a propeller's slipstream or a nozzle's jet: its speed there (m/s).</summary>
        Air
    }

    /// <summary>[hf-cizge] One edge of the interaction graph: its two ends (object ids, "world" for the floor and the room), its kind, the operator that made it and its measure.</summary>
    public readonly struct Interaction
    {
        public Interaction(string a, string b, InteractionKind kind, PhysicsOperator op, double measure, string? id = null, string? unit = null)
        {
            Unit = unit ?? UnitOf(kind);
            A = a;
            B = b;
            Kind = kind;
            Operator = op;
            Measure = measure;
            Id = id;
        }

        public string A { get; }

        public string B { get; }

        public InteractionKind Kind { get; }

        /// <summary>The operator whose application made it.</summary>
        public PhysicsOperator Operator { get; }

        /// <summary>Its measure in <see cref="Unit"/>.</summary>
        public double Measure { get; }

        /// <summary>The measure's unit: its kind's (<see cref="UnitOf"/>), or for a coupling at a slide N.</summary>
        public string Unit { get; }

        /// <summary>The joint's, coupling's, rope's or cable's own id; null for the others.</summary>
        public string? Id { get; }

        /// <summary>The unit of a kind's measure.</summary>
        public static string UnitOf(InteractionKind kind) => kind switch
        {
            InteractionKind.Cable => "A",
            InteractionKind.Heat or InteractionKind.Radiation => "W/K",
            InteractionKind.Induction => "H",
            InteractionKind.Light => "lx",
            InteractionKind.Coupling => "N·m",
            InteractionKind.Air => "m/s",
            _ => "N"
        };

        public override string ToString() => $"{A} -{Kind}- {B} ({Operator.Id}, {Measure:G4} {Unit})";
    }

    /// <summary>[hf-cizge] An edge made or gone at the end of a step: when, which, and the operator whose application it is.</summary>
    public readonly struct InteractionChange
    {
        public InteractionChange(double time, bool made, string a, string b, InteractionKind kind, PhysicsOperator op)
        {
            Time = time;
            Made = made;
            A = a;
            B = b;
            Kind = kind;
            Operator = op;
        }

        /// <summary>The simulated time at the end of the step it came in (s).</summary>
        public double Time { get; }

        /// <summary>True for an edge made, false for one gone.</summary>
        public bool Made { get; }

        public string A { get; }

        public string B { get; }

        public InteractionKind Kind { get; }

        public PhysicsOperator Operator { get; }

        public override string ToString() => $"{Time:F4} s {(Made ? "made" : "gone")}: {A} -{Kind}- {B} ({Operator.Id})";
    }

    /// <summary>
    /// [hf-cizge] Who acts on whom in the world now: the shared records and the world as nodes, an edge wherever an operator
    /// applies, each with its measure. Exact relations only, read from each operator's own state (docs/gelistirici/tasarim/hibrit-fizik.md, step 5).
    /// </summary>
    public sealed class InteractionGraph
    {
        /// <summary>The id of the world's own node: the floor and the room's air.</summary>
        public const string World = "world";

        internal InteractionGraph(IReadOnlyList<string> nodes, IReadOnlyList<Interaction> edges)
        {
            Nodes = nodes;
            Edges = edges;
        }

        /// <summary>The objects' ids and <see cref="World"/>.</summary>
        public IReadOnlyList<string> Nodes { get; }

        public IReadOnlyList<Interaction> Edges { get; }

        /// <summary>The edges at an object (either end).</summary>
        public IEnumerable<Interaction> EdgesOf(string id)
        {
            foreach (var e in Edges)
                if (string.Equals(e.A, id, StringComparison.OrdinalIgnoreCase) || string.Equals(e.B, id, StringComparison.OrdinalIgnoreCase)) yield return e;
        }
    }
}
