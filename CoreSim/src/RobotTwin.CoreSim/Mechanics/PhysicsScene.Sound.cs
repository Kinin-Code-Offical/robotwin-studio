using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [ses] The impacts the world's sound hears: every blow faster than the restitution threshold, whatever its force against the
    /// body's weight (the event log reports only the hard ones). Kept only while something listens; nothing in the physics reads it.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>One impact as the sound hears it: when, the two bodies (the second null for the ground), where, the approach speed and the pair's effective mass.</summary>
        public readonly struct HeardImpact
        {
            public HeardImpact(double time, SceneBody body, SceneBody? other, Vec3 point, double speed, double mass)
            {
                Time = time;
                Body = body;
                Other = other;
                Point = point;
                Speed = speed;
                Mass = mass;
            }

            public double Time { get; }

            public SceneBody Body { get; }

            public SceneBody? Other { get; }

            public Vec3 Point { get; }

            /// <summary>Approach speed along the contact normal (m/s).</summary>
            public double Speed { get; }

            /// <summary>The pair's effective mass along the normal (kg).</summary>
            public double Mass { get; }
        }

        /// <summary>The most kept between two reads: a run nobody reads stops keeping (a pile settling makes thousands).</summary>
        public const int HeardImpactsKept = 512;

        private readonly List<HeardImpact> _heard = new List<HeardImpact>();

        /// <summary>Keep the impacts for the sound (off: nothing kept, nothing spent).</summary>
        public bool HearImpacts { get; set; }

        private void Hear(SceneBody body, SceneBody? other, Vec3 point, double speed, double mass)
        {
            if (!HearImpacts || _heard.Count >= HeardImpactsKept) return;
            _heard.Add(new HeardImpact(Time, body, other, point, speed, mass));
        }

        /// <summary>Appends the impacts heard since the last call and forgets them.</summary>
        public void TakeHeardImpacts(List<HeardImpact> into)
        {
            into.AddRange(_heard);
            _heard.Clear();
        }
    }
}
