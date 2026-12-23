using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yanki-konisi] An ultrasonic module measures to the nearest thing whose echo it hears. Sound leaves in a wide beam and comes
    /// back only from where a surface faces the sensor: the places where the way to it is shortest among those round them (a
    /// wall's foot of the perpendicular, a pole's near line, an edge). Each such place sends back what its first Fresnel zone
    /// holds: the directions within a quarter wavelength of the shortest way, a solid angle Ω, give a pressure Ω/(π·λ) of the
    /// one at a metre. For a wide wall that is 1/(2d), the wall's mirror image; for a ball of radius a, a/(2d(d + a)); a thin
    /// pole gives less than a wall and a leaning wall gives none once its perpendicular leaves the beam. The beam is the 16 mm,
    /// 40 kHz transducers' (−6 dB at 27.5° each side, for the one that sends and the one that hears), the air takes its share
    /// (ISO 9613-1), and the weakest echo heard is a wide wall's at the module's range, 4 m.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        private const double SonarFrequency = 40e3;
        private const double SonarHalfAngle = 27.5 * Math.PI / 180;   // −6 dB of one transducer
        private const double SonarFan = 45 * Math.PI / 180;           // past it a wall 10 cm away is heard no more
        private const int SonarRays = 260;
        private const int SonarScanEvery = 8;                         // of the module's 5 ms: between, the echo found is followed

        private long _sonarTick;

        /// <summary>The fan's rays about +Z, each standing for the same solid angle, and those round each.</summary>
        private static readonly Lazy<(Vec3[] Ray, int[][] Round, double Step)> SonarFanRays = new Lazy<(Vec3[], int[][], double)>(() =>
        {
            var ray = new Vec3[SonarRays];
            double cap = 1 - Math.Cos(SonarFan), golden = Math.PI * (3 - Math.Sqrt(5));
            for (int i = 0; i < SonarRays; i++)
            {
                double c = 1 - cap * (i + 0.5) / SonarRays, s = Math.Sqrt(1 - c * c);
                ray[i] = new Vec3(s * Math.Cos(i * golden), s * Math.Sin(i * golden), c);
            }

            double step = Math.Sqrt(2 * Math.PI * cap / SonarRays);
            double near = Math.Cos(1.6 * step);
            var round = ray.Select((u, i) => Enumerable.Range(0, SonarRays).Where(j => j != i && ray[j].Dot(u) > near).ToArray()).ToArray();
            return (ray, round, step);
        });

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
            var (fan, round, step) = SonarFanRays.Value;
            bool InBeam(Vec3 middle, double radius)
            {
                var v = middle - from;
                double d = v.Length;
                return d <= radius || (d - radius <= max && Math.Acos(Math.Max(-1, Math.Min(1, v.Dot(axis) / d))) - Math.Asin(radius / d) <= SonarFan + 2 * step);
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

            var e1 = axis.AnyPerpendicular().Normalized();
            var e2 = axis.Cross(e1);
            var range = new double[fan.Length];
            var normal = new Vec3[fan.Length];
            Vec3 Way(int i) => e1 * fan[i].X + e2 * fan[i].Y + axis * fan[i].Z;
            for (int i = 0; i < fan.Length; i++) range[i] = view.Range(Way(i), out normal[i]);

            // a nearer ray beside it rules a place out only on the same surface: a glass's rim is nearer than the water in it
            bool Same(int i, int j)
            {
                if (range[i] - range[j] < 1.2 * step * range[j]) return true;
                var to = Way(j) * range[j] - Way(i) * range[i];
                return Math.Abs(normal[i].Dot(to)) < 0.3 * to.Length;
            }

            var places = new List<int>();
            for (int i = 0; i < fan.Length; i++)
            {
                if (double.IsPositiveInfinity(range[i])) continue;
                bool least = true;
                foreach (int j in round[i]) least &= range[i] < range[j] || (range[i] == range[j] ? i < j : !Same(i, j));
                if (least) places.Add(i);
            }

            places.Sort((a, b) => range[a] != range[b] ? range[a].CompareTo(range[b]) : a.CompareTo(b));
            double wave = RobotTwin.CoreSim.Sdk.Atmosphere.SpeedOfSound(air) / SonarFrequency, loss = AirLoss(SonarFrequency, air);
            double Heard(double r, double angle) => Math.Pow(10, -(2 * loss * r + 12 * (angle / SonarHalfAngle) * (angle / SonarHalfAngle)) / 20);
            double least0 = 0.95 / (2 * rated) * Heard(rated, 0);
            var seen = new List<Vec3>();
            double best = double.PositiveInfinity;
            var way = axis;
            foreach (int i in places)
            {
                if (range[i] > best * 1.05) break;   // a farther place cannot turn out nearer than the one heard
                double off = Math.Max(0, Math.Acos(Math.Min(1, fan[i].Z)) - 2 * step);
                if (Heard(range[i], off) / (2 * range[i]) < 0.7 * least0) continue;   // not even a wide wall there would be heard
                var u = Way(i);
                double r = Shortest(view, ref u, range[i], step);
                double angle = Math.Acos(Math.Max(-1, Math.Min(1, u.Dot(axis))));
                if (angle > SonarFan || r <= 0 || r >= best || seen.Any(s => s.Dot(u) > 0.99995)) continue;
                seen.Add(u);
                if (FirstZone(view, u, r, wave) / (Math.PI * wave) * Heard(r, angle) < least0) continue;
                (best, way) = (r, u);
            }

            return (best, way, loose);
        }

        /// <summary>From a direction to the one round it in which the way to the surface is shortest.</summary>
        private static double Shortest(SonarView view, ref Vec3 u, double r, double step)
        {
            // a smooth surface says where: straight against its own normal
            for (int k = 0; k < 4; k++)
            {
                view.Range(u, out var n);
                var v = -n;
                if (v.LengthSquared < 0.5 || v.Dot(u) < 0.5) break;
                if (v.Dot(u) > 1 - 1e-12) return r;
                double t = view.Range(v, out _);
                if (!(t < r)) break;
                (u, r) = (v, t);
            }

            double s = step / 2;
            for (int moves = 0; s > 5e-4 && moves < 40;)
            {
                var e1 = u.AnyPerpendicular().Normalized();
                var e2 = u.Cross(e1);
                var from = u;
                for (int k = 0; k < 6; k++)
                {
                    var v = (from + e1 * (s * Math.Cos(k * Math.PI / 3)) + e2 * (s * Math.Sin(k * Math.PI / 3))).Normalized();
                    double t = view.Range(v, out _);
                    if (t < r - 1e-9) (u, r) = (v, t);
                }

                if (u.Dot(from) == from.Dot(from)) s /= 2;
                else moves++;
            }

            return r;
        }

        /// <summary>The solid angle round <paramref name="u"/> from which sound comes back within half a period of the first.</summary>
        private static double FirstZone(SonarView view, Vec3 u, double r, double wave)
        {
            var e1 = u.AnyPerpendicular().Normalized();
            var e2 = u.Cross(e1);
            double end = r + wave / 4, widest = Math.Min(0.6, 2 * Math.Sqrt(wave / (2 * r)));   // twice a flat wall's
            double Reach(double a)
            {
                var side = e1 * Math.Cos(a) + e2 * Math.Sin(a);
                bool Within(double x) => view.Range(u * Math.Cos(x) + side * Math.Sin(x), out _) <= end;
                if (Within(widest)) return widest;
                double lo = 0, hi = widest;
                for (int k = 0; k < 7; k++)
                {
                    double mid = (lo + hi) / 2;
                    if (Within(mid)) lo = mid;
                    else hi = mid;
                }

                return (lo + hi) / 2;
            }

            double Across(double a) => (Reach(a) + Reach(a + Math.PI)) / 2;
            // an ellipse: 1/x² goes round as a cosine of twice the angle, so three diameters give its axes, then each is measured
            double q0 = 1 / Math.Pow(Across(0), 2), q1 = 1 / Math.Pow(Across(Math.PI / 3), 2), q2 = 1 / Math.Pow(Across(2 * Math.PI / 3), 2);
            double b = (2 * q0 - q1 - q2) / 3, c = (q1 - q2) / Math.Sqrt(3), wide = 0.5 * Math.Atan2(-c, -b);
            return Math.PI * Across(wide) * Across(wide + Math.PI / 2);
        }

        /// <summary>What still air takes from a sound (dB/m) at half humidity: ISO 9613-1.</summary>
        private static double AirLoss(double frequency, double celsius)
        {
            double t = celsius + 273.15, f2 = frequency * frequency, w = t / 293.15;
            double h = 50 * Math.Pow(10, -6.8346 * Math.Pow(273.16 / t, 1.261) + 4.6151);   // % of water vapour
            double oxygen = 24 + 4.04e4 * h * (0.02 + h) / (0.391 + h);
            double nitrogen = Math.Pow(w, -0.5) * (9 + 280 * h * Math.Exp(-4.170 * (Math.Pow(w, -1 / 3.0) - 1)));
            return 8.686 * f2 * (1.84e-11 * Math.Sqrt(w)
                + Math.Pow(w, -2.5) * (0.01275 * Math.Exp(-2239.1 / t) / (oxygen + f2 / oxygen) + 0.1068 * Math.Exp(-3352.0 / t) / (nitrogen + f2 / nitrogen)));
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
