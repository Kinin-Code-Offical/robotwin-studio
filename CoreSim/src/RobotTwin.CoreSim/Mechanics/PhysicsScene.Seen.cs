using RobotTwin.CoreSim.Models;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [uc-serit] A body as the ropes see it (docs/gelistirici/tasarim/yan-yana-adim.md): where it stands, or, while the bodies are
    /// being stepped on another thread, where it will stand at that step's end by the speed it began it with. What it gains within the
    /// step is left out: an acceleration times the step squared, 10 µm at 10 m/s².
    /// </summary>
    internal struct BodySeen
    {
        public Vec3 Position, Velocity, AngularVelocity;
        public Quat Orientation;

        /// <summary>The welded group it was in (null: none): the solver groups the bodies anew within its step.</summary>
        public object? Group;
    }

    public sealed partial class SceneBody
    {
        internal BodySeen Seen;

        /// <summary>Its view for the ropes, <paramref name="ahead"/> seconds on (0: as it stands).</summary>
        internal void See(double ahead)
        {
            Seen.Velocity = Velocity;
            Seen.AngularVelocity = AngularVelocity;
            bool goes = ahead > 0 && (!IsStatic || IsKinematic);
            Seen.Position = goes ? Position + Velocity * ahead : Position;
            Seen.Orientation = goes ? Orientation.Spun(AngularVelocity, ahead) : Orientation;
        }

        internal Vec3 SeenPoint(Vec3 bodyPoint) => Seen.Position + Seen.Orientation.Rotate(bodyPoint);

        internal Vec3 SeenVelocityAt(Vec3 worldPoint) => Seen.Velocity + Seen.AngularVelocity.Cross(worldPoint - Seen.Position);

        /// <summary><see cref="FaceVelocity"/> by the view.</summary>
        internal Vec3 SeenFaceVelocity(Vec3 at) => Goes ? SeenVelocityAt(at) : SurfaceVelocity;

        internal Mat3 SeenInverseInertia() => InverseInertiaAt(Seen.Orientation);
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>[uc-serit] The scene's clock as the ropes see it.</summary>
        internal double SeenTime { get; private set; }

        /// <summary>
        /// [uc-serit] Shows the ropes the bodies: as they stand, or with <paramref name="ahead"/> as they will stand that much later.
        /// Whoever steps ropes calls it first; until the next call they read nothing the bodies' own step writes.
        /// </summary>
        internal void SeeBodies(double ahead = 0)
        {
            SeenTime = Time + ahead;
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                b.See(ahead > 0 && Asleep(b.Slot) ? 0 : ahead);
                b.Seen.Group = b.Slot >= 0 && b.Slot < _groupOf.Length ? _groupOf[b.Slot] : null;
                if (ahead > 0) _ = b.WireShape;   // built here, not by two threads at once
            }
        }

        /// <summary>
        /// [uc-serit] How far a push of one at <paramref name="at"/> moves what a body belongs to (its welded group, or itself), at
        /// most, by weight and turning together (1/kg); 0 for one nothing moves. Reads the bodies as they stand.
        /// </summary>
        internal double GiveOf(SceneBody b, Vec3 at)
        {
            if (b.IsStatic || b.IsKinematic) return 0;
            var g = b.Slot >= 0 && b.Slot < _groupOf.Length ? _groupOf[b.Slot] : null;
            var turning = g?.InvIWorld ?? b.InverseInertiaWorld();
            double most = Math.Max(turning.M00, Math.Max(turning.M11, turning.M22));
            return 1 / (g?.Mass ?? b.Mass) + (at - (g?.X ?? b.Position)).LengthSquared * most;
        }

        /// <summary>[uc-serit] <see cref="RidesWith"/> by the view the ropes have.</summary>
        internal bool SeenTogether(SceneBody a, SceneBody b) =>
            ReferenceEquals(a, b) || (a.Seen.Group != null && ReferenceEquals(a.Seen.Group, b.Seen.Group));
    }
}
