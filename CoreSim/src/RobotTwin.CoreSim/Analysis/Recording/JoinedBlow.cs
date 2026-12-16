using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [montaj-kipleri] A step's blows on parts joined together: the parts as they stood, what held them, and where each was struck.
    /// What each part feels of it is worked out from this when its stress is (Analysis/Jobs/StressJob.Joined.cs). Not kept in a file.
    /// </summary>
    internal sealed class JoinedBlow
    {
        internal readonly struct Body
        {
            public Body(SceneBody b)
            {
                Id = b.Id;
                Mass = b.Mass;
                Position = b.Position;
                Orientation = b.Orientation;
                Axes = b.PrincipalAxes;
                Inertia = b.Inertia;
            }

            public readonly string Id;
            public readonly double Mass;
            public readonly Vec3 Position, Inertia;
            public readonly Quat Orientation, Axes;
        }

        /// <summary>What holds body <see cref="B"/> to body <see cref="A"/> (null: the world, or what stands fixed in it), at a place in the world.</summary>
        internal readonly struct Tie
        {
            public Tie(string? a, string b, Vec3 at, JointKind kind, Vec3 axis)
            {
                A = a;
                B = b;
                At = at;
                Kind = kind;
                Axis = axis;
            }

            public readonly string? A;
            public readonly string B;
            public readonly Vec3 At, Axis;
            public readonly JointKind Kind;
        }

        /// <summary>One face's meeting: the body struck, its places with the force on it at a rigid body's peak (world), and how it met.</summary>
        internal sealed class Hit
        {
            public string Body = string.Empty;
            public SceneBody? By;
            public Vec3 Normal;
            public List<(Vec3 At, Vec3 Force)> Places { get; } = new List<(Vec3, Vec3)>();

            /// <summary>A rigid body's push: its peak (N) and how long it takes (s); when it starts against <see cref="JoinedBlow.Start"/> (s).</summary>
            public double Force, Time, From;

            /// <summary>What it stopped (kg), and how fast that came (m/s).</summary>
            public double Mass, Speed;
        }

        /// <summary>When the hardest of them starts (the scene's time).</summary>
        public double Start;

        public List<Body> Bodies { get; } = new List<Body>();
        public List<Tie> Ties { get; } = new List<Tie>();
        public List<Hit> Hits { get; } = new List<Hit>();

        /// <summary>What the joined parts make of it, once worked out (null: not yet).</summary>
        internal object? Solved;
    }
}
