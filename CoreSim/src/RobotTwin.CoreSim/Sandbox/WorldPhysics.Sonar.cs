using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[yanki-konisi] An ultrasonic module measures to the nearest thing whose echo it hears (<see cref="Sensing.SonarEcho"/>).</summary>
    public sealed partial class WorldPhysics
    {
        private const int SonarScanEvery = 8;                         // of the module's 5 ms: between, the echo found is followed

        private long _sonarTick;

        /// <summary>What a module's sound can meet from where it stands.</summary>
        private sealed class SonarView
        {
            public PhysicsScene Scene = null!;
            public Vec3 From;
            public double Max;
            public List<SceneBody> Near = new List<SceneBody>();
            public PhysicsScene.BodyRays? Tree;   // of the near ones, where they are many
            public LooseSurfaces? Loose;

            /// <summary>How far the nearest surface is in a direction (infinite: none), and its normal.</summary>
            public double Range(Vec3 u, out Vec3 normal)
            {
                double r = double.PositiveInfinity;
                normal = default;
                if (Tree != null ? Tree.Raycast(From, u, Max, out var hit) : Scene.RaycastAmong(From, u, Max, out hit, Near)) (r, normal) = (hit.Distance, hit.Normal);
                if (Loose != null && Loose.Raycast(From, u, Math.Min(r, Max), out double t, out var n)) (r, normal) = (t, n);
                return r;
            }
        }

        /// <summary>
        /// Ultrasonic sensors measure the distance to what sends their sound back (other objects, water, cloth, the floor when
        /// tilted); their own assembly is ignored.
        /// </summary>
        private void Ranging()
        {
            foreach (var it in _items.Values)
            {
                if (it.Sonar == null) continue;
                var pose = PoseOf(it.Object.Id);
                if (pose == null) continue;
                var (pos, q) = pose.Value;
                Vec3 from = pos + q.Rotate(it.SonarOrigin), axis = q.Rotate(it.SonarAxis);
                double max = it.Sonar.MaxRange + 0.5, air = Sdk?.TemperatureC ?? _ambient;   // [air] the world's air
                bool scan = it.SonarTurn++ % SonarScanEvery == 0;
                if (!scan && !double.IsPositiveInfinity(it.SonarRange)) scan = !FollowEcho(it, from, max);
                if (scan)
                {
                    (it.SonarRange, it.SonarWay, it.SonarLoose) = FindEcho(from, axis, max, it.Sonar.MaxRange, air, b => HearsIn(it, b));
                    it.SonarHit = from + it.SonarWay * Math.Min(it.SonarRange, max);
                }

                it.Sonar.Distance = Math.Min(it.SonarRange, max);
                it.Sonar.AirTemperatureC = air;
            }
        }

        private bool HearsIn(Item it, SceneBody b) => b != it.Body && b != it.Rotor && !SameAssembly(it.Body, b);

        /// <summary>Between two scans: the same surface along the way it was found; false when it is not there any more.</summary>
        private bool FollowEcho(Item it, Vec3 from, double max)
        {
            double r = double.PositiveInfinity;
            if (Scene.Raycast(from, it.SonarWay, max, out var hit, b => HearsIn(it, b))) r = hit.Distance;
            if (it.SonarLoose != null && it.SonarLoose.Raycast(from, it.SonarWay, Math.Min(r, max), out double t, out _)) r = t;
            if (!(Math.Abs(r - it.SonarRange) < 0.02 + 0.02 * r)) return false;
            it.SonarRange = r;
            it.SonarHit = from + it.SonarWay * r;
            return true;
        }

        /// <summary>
        /// The echo a module at <paramref name="from"/> looking along <paramref name="axis"/> hears first, when a wide wall is heard
        /// to <paramref name="rated"/> metres: its distance (infinite: none within that), the way to it and what sent it back.
        /// </summary>
        public (double Range, Vec3 Way, SceneBody? Body, string? Cloth) Echo(Vec3 from, Vec3 axis, double rated, Func<SceneBody, bool> hears)
        {
            var (r, way, loose) = FindEcho(from, axis.Normalized(), rated, rated, Sdk?.TemperatureC ?? _ambient, hears);
            if (double.IsPositiveInfinity(r)) return (r, way, null, null);
            if (loose != null && loose.Raycast(from, way, r + 1e-6, out _, out _, out var sheet)) return (r, way, null, sheet?.Id);
            return (r, way, Scene.Raycast(from, way, r + 1e-6, out var hit, hears) ? hit.Body : null, null);
        }

        private (double Range, Vec3 Way, LooseSurfaces? Loose) FindEcho(Vec3 from, Vec3 axis, double max, double rated, double air, Func<SceneBody, bool> hears)
        {
            bool InBeam(Vec3 middle, double radius)
            {
                var v = middle - from;
                double d = v.Length;
                return d <= radius || (d - radius <= max && Math.Acos(Math.Max(-1, Math.Min(1, v.Dot(axis) / d))) - Math.Asin(radius / d) <= Sensing.SonarEcho.Widest);
            }

            var loose = LooseSurfaces.Of(this, InBeam);
            var view = new SonarView { Scene = Scene, From = from, Max = max, Loose = loose };
            foreach (var b in Scene.Bodies)
                if (b.EffectiveShape is { } shape && InBeam(b.Position, shape.BoundingRadius) && hears(b)) view.Near.Add(b);
            if (view.Near.Count > 6)
            {
                var near = new HashSet<SceneBody>(view.Near);
                view.Tree = Scene.RaysAmongBodies(near.Contains);
            }

            var (best, way) = Sensing.SonarEcho.First(view.Range, axis, rated, air);
            return (best, way, loose);
        }

        private bool SameAssembly(SceneBody a, SceneBody b)
        {
            if (a.PieceOf != 0 && a.PieceOf == b.PieceOf) return true;
            foreach (var (x, y) in Scene.NoCollide)
            {
                if ((x == a && y == b) || (x == b && y == a)) return true;
            }

            return false;
        }

        /// <summary>The way of an object's ultrasonic sensor's echo: from the sensor to what sent it back (or its range's end), and the measured distance.</summary>
        public (Vec3 From, Vec3 To, double Range)? SonarBeam(string objectId)
        {
            if (!_items.TryGetValue(objectId, out var it) || it.Sonar == null || double.IsNaN(it.SonarRange)) return null;
            var pose = PoseOf(objectId);
            if (pose == null) return null;
            var (pos, q) = pose.Value;
            return (pos + q.Rotate(it.SonarOrigin), it.SonarHit, it.SonarRange);
        }
    }
}
