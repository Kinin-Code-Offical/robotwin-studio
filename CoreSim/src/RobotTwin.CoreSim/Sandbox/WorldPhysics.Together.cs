using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [sivi-karismaz] Liquids that can touch push, wet and drag each other (<see cref="LiquidBody.Together"/>). They need one spacing for that: those placed
    /// against one another, and those whose own ones are near enough each other, are given it when the world is built: what is poured from one glass gets to the next.
    /// Those too far apart in size for that keep their own until they meet; what falls into the other then takes the other's (<see cref="LiquidBody.Meet"/>).
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>Two liquids seen from above nearer than this are given one spacing (m): what is poured, spilt or let run from one gets to the other.</summary>
        private const double MeetWithin = 0.05;

        /// <summary>Liquids standing farther apart are given one spacing where the coarsest of their own is no more than this many times the finest.</summary>
        private const double SharesWithin = 1.6;

        /// <summary>The spacing each liquid of a world is made with (m), by its object.</summary>
        internal static Dictionary<string, double> LiquidSpacings(WorldDocument world, int particles)
        {
            var list = world.Objects.Where(o => IsLiquid(o) && LiquidVolume(o) > 0).ToList();
            var spacings = new Dictionary<string, double>();
            var group = new int[list.Count];
            for (int i = 0; i < list.Count; i++) group[i] = i;
            var own = list.Select(o => OwnSpacing(o, particles)).ToArray();
            for (int far = 0; far < 2; far++)   // those that stand together first
                for (int i = 0; i < list.Count; i++)
                    for (int k = i + 1; k < list.Count; k++)
                    {
                        if (group[i] == group[k] || far == 0 && !(Runs(list[i]) || Runs(list[k]) ? MayMeet(list[i], list[k]) : Meet(list[i], list[k]))) continue;
                        int from = group[k], to = group[i];
                        if (far == 1 && !OfOneSize(from, to)) continue;
                        for (int a = 0; a < group.Length; a++)
                            if (group[a] == from) group[a] = to;
                    }

            // no more than 1.6 times apart in all, and none given another than it asked for
            bool OfOneSize(int x, int y)
            {
                double fine = double.MaxValue, coarse = 0, asked = 0;
                for (int a = 0; a < group.Length; a++)
                {
                    if (group[a] != x && group[a] != y) continue;
                    (fine, coarse) = (Math.Min(fine, own[a]), Math.Max(coarse, own[a]));
                    double its = AskedSpacing(list[a]);
                    if (its > 0 && asked > 0 && Math.Abs(its - asked) > 1e-9 * asked) return false;
                    asked = Math.Max(asked, its);
                }

                return coarse <= SharesWithin * fine;
            }

            foreach (var near in Enumerable.Range(0, list.Count).GroupBy(i => group[i]))
            {
                var them = near.Select(i => list[i]).ToList();
                double shared = them.Count > 1 ? SharedSpacing(them, particles) : 0;
                foreach (int i in near) spacings[list[i].Id] = shared > 0 ? shared : own[i];
            }

            return spacings;
        }

        /// <summary>Whether two liquids stand near enough, seen from above, to be given one spacing.</summary>
        internal static bool MayMeet(WorldObject a, WorldObject b) =>
            Math.Abs(a.Pose.X - b.Pose.X) < (Across(a) + Across(b)) / 2 + MeetWithin && Math.Abs(a.Pose.Y - b.Pose.Y) < (Across(a) + Across(b)) / 2 + MeetWithin;

        /// <summary>Whether two liquids are drawn against or over each other.</summary>
        private static bool Meet(WorldObject a, WorldObject b)
        {
            var ((al, ah), (bl, bh)) = (Room(a), Room(b));
            const double by = 5e-4;   // a wall between them is thicker
            return al.X < bh.X + by && bl.X < ah.X + by && al.Y < bh.Y + by && bl.Y < ah.Y + by && al.Z < bh.Z + by && bl.Z < ah.Z + by;
        }

        private static bool Runs(WorldObject o) => Param(o, "liquid.flow", 0) > 0;

        /// <summary>The box in the world's axes round what an object draws.</summary>
        private static (Vec3 Lo, Vec3 Hi) Room(WorldObject o)
        {
            var q = o.Pose.Orientation;
            Vec3 x = q.Rotate(new Vec3(o.SizeX / 2, 0, 0)), y = q.Rotate(new Vec3(0, o.SizeY / 2, 0)), z = q.Rotate(new Vec3(0, 0, o.SizeZ / 2)), at = o.Pose.Position + z;
            var half = new Vec3(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), Math.Abs(x.Y) + Math.Abs(y.Y) + Math.Abs(z.Y), Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
            return (at - half, at + half);
        }

        /// <summary>How wide an object is seen from above at most (m).</summary>
        private static double Across(WorldObject o) =>
            Math.Abs(o.Pose.Orientation.Rotate(Vec3.UnitZ).Z) > 0.999 ? Math.Max(o.SizeX, o.SizeY) : Math.Sqrt(o.SizeX * o.SizeX + o.SizeY * o.SizeY + o.SizeZ * o.SizeZ);

        private static double AskedSpacing(WorldObject o) =>
            o.Parameters.TryGetValue("liquid.spacing", out var sp) && double.TryParse(sp, NumberStyles.Float, CultureInfo.InvariantCulture, out double asked) && asked > 0 ? asked : 0;

        private static double OwnSpacing(WorldObject o, int particles)
        {
            double volume = LiquidVolume(o), asked = AskedSpacing(o);
            double spacing = asked > 0
                ? Math.Max(Math.Max(1e-4, Math.Pow(volume / MostParticles, 1.0 / 3)), Math.Min(0.1, asked))   // [sivi-ince-aralik] as asked
                : Math.Max(0.0012, Math.Min(0.03, Math.Pow(volume / Math.Max(100, particles), 1.0 / 3)));
            return Layered(o, spacing);
        }

        /// <summary>
        /// A whole number of layers fills an upright volume to its top: the lattice holds the whole height, so the liquid has its full mass (a floored count
        /// lost up to half a layer at each end).
        /// </summary>
        private static double Layered(WorldObject o, double spacing) =>
            Math.Abs(o.Pose.Orientation.Rotate(Vec3.UnitZ).Z) > 0.999 ? o.SizeZ / Math.Max(1, Math.Round(o.SizeZ / spacing)) : spacing;

        /// <summary>
        /// One spacing for liquids that can meet: the finest asked for, else what gives them as many particles together as they would have apart, finer (four times
        /// as many at most) where one runs in through a narrower face.
        /// </summary>
        private static double SharedSpacing(List<WorldObject> them, int particles)
        {
            double volume = 0, face = double.MaxValue, asked = double.MaxValue;
            int full = 0;
            WorldObject? largest = null;
            foreach (var o in them)
            {
                bool runs = Runs(o);
                if (AskedSpacing(o) > 0) asked = Math.Min(asked, AskedSpacing(o));
                if (runs) face = Math.Min(face, Math.Min(o.SizeX, Math.Min(o.SizeY, o.SizeZ)));
                if (runs && StartsEmpty(o)) continue;
                volume += LiquidVolume(o);
                full++;
                if (largest == null || LiquidVolume(o) > LiquidVolume(largest)) largest = o;
            }

            if (largest == null) return them.Min(o => OwnSpacing(o, particles));
            if (asked < double.MaxValue) return Layered(largest, Math.Max(Math.Max(1e-4, Math.Pow(volume / MostParticles, 1.0 / 3)), Math.Min(0.1, asked)));
            double each = Math.Max(100, particles) * (double)full, even = Math.Pow(volume / each, 1.0 / 3);
            double spacing = Math.Max(Math.Min(even, face / 2), Math.Pow(volume / (4 * each), 1.0 / 3));
            return Layered(largest, Math.Max(0.0012, Math.Min(0.03, spacing)));
        }

        /// <summary>Whether a place lies in the volume an object draws.</summary>
        private static bool InLiquid(WorldObject o, Vec3 at)
        {
            var l = o.Pose.Orientation.InverseRotate(at - o.Pose.Position) - new Vec3(0, 0, o.SizeZ / 2);
            double x = 2 * l.X / Math.Max(o.SizeX, 1e-9), y = 2 * l.Y / Math.Max(o.SizeY, 1e-9), z = 2 * l.Z / Math.Max(o.SizeZ, 1e-9);
            if (Math.Abs(z) > 1) return false;
            return o.Shape is "cylinder" or "cylinder-z" ? x * x + y * y <= 1 : Math.Abs(x) <= 1 && Math.Abs(y) <= 1;
        }

        private readonly List<(LiquidItem[] Of, LiquidBody All)> _together = new List<(LiquidItem[], LiquidBody)>();
        private readonly List<LiquidItem[]> _meeting = new List<LiquidItem[]>();
        /// <summary>Those that have come near one another and are not solved together.</summary>
        private readonly List<(LiquidItem A, LiquidItem B)> _blind = new List<(LiquidItem, LiquidItem)>();

        /// <summary>[sivi-iki-boy] Two of the spacings the liquids have, and how far their fastest particles can have gone since they were last looked at (m).</summary>
        private sealed class Sizes
        {
            public double A, B, Way = double.MaxValue;
        }

        private readonly List<Sizes> _sizes = new List<Sizes>();
        private readonly List<List<LiquidBody>> _bySize = new List<List<LiquidBody>>();   // (kept, and written anew each time)

        /// <summary>
        /// [sivi-iki-boy] What of the liquids of one spacing has come to those of another becomes of the size there is more of there, with its warmth: part of the one of
        /// its own kind, or of a liquid of its own kind at that spacing.
        /// </summary>
        private void MeetSizes(double dt)
        {
            int sizes = 0;
            foreach (var l in _liquids)
            {
                int at = 0;
                while (at < sizes && Math.Abs(_bySize[at][0].Spacing - l.Body.Spacing) > 1e-9 * l.Body.Spacing) at++;
                if (at == _bySize.Count) _bySize.Add(new List<LiquidBody>());
                if (at == sizes) _bySize[sizes++].Clear();
                _bySize[at].Add(l.Body);
            }

            for (int i = 0; i < sizes; i++)
                for (int k = i + 1; k < sizes; k++)
                {
                    var (a, b) = (_bySize[i], _bySize[k]);
                    if (!Any(a, b)) continue;
                    var pair = _sizes.Find(s => s.A == a[0].Spacing && s.B == b[0].Spacing);
                    if (pair == null) _sizes.Add(pair = new Sizes { A = a[0].Spacing, B = b[0].Spacing });
                    if (pair.Way < double.MaxValue) pair.Way += dt * (Fastest(a) + Fastest(b));
                    if (pair.Way < 0.25 * Math.Min(pair.A, pair.B)) continue;
                    pair.Way = LiquidBody.Meet(a, b, Scene, (from, to) => PartOf(ItemOf(from), to).Body, (from, to, kg) => Warm(ItemOf(from), ItemOf(to), kg)) ? double.MaxValue : 0;
                }

            LiquidItem ItemOf(LiquidBody l) => _liquids.Find(x => x.Body == l)!;

            static bool Any(List<LiquidBody> a, List<LiquidBody> b)
            {
                foreach (var x in a)
                    foreach (var y in b)
                        if (LiquidBody.GoesOver(x, y)) return true;
                return false;
            }

            double Fastest(List<LiquidBody> them)
            {
                double most = 0;
                foreach (var l in them)
                    if (!l.Asleep && l.Count > 0) most = Math.Max(most, l.LastMaxSpeed + Scene.Gravity.Length * l.SuggestedStep);
                return most;
            }

            void Warm(LiquidItem from, LiquidItem into, double kg)
            {
                double cp = into.Body.Kind.SpecificHeat, brings = kg * cp;
                double Of(LiquidItem l) => double.IsNaN(l.T) ? Param(l.Object, "temperature", _ambient) : l.T;
                double held = into.Capacity > 0 ? into.Capacity : Math.Max(0, into.Body.TotalMass - kg) * cp, left = (from.Capacity > 0 ? from.Capacity : from.Body.TotalMass * cp) - brings;   // (it still holds them)
                into.T = (held * Of(into) + brings * Of(from)) / (held + brings);
                into.Capacity = held + brings;
                from.T = Of(from);
                from.Capacity = Math.Max(0, left);
            }
        }

        /// <summary>What takes a liquid's particles that have come into another kind's, at that one's spacing: made when the first does.</summary>
        private LiquidItem PartOf(LiquidItem l, LiquidBody into)
        {
            foreach (var other in _liquids)
                if (other.Of != null && other.Body.Kind == l.Body.Kind && Math.Abs(other.Body.Spacing - into.Spacing) <= 1e-9 * into.Spacing) return other;
            int nr = 2;
            string id;
            do id = l.Object.Id + "-" + nr++.ToString(CultureInfo.InvariantCulture);
            while (_items.ContainsKey(id) || _liquids.Any(x => x.Object.Id == id));
            var o = new WorldObject { Id = id, Name = l.Object.Name, Shape = "box", Color = l.Object.Color };
            o.Parameters["liquid"] = l.Body.Kind.Id;
            var made = new LiquidItem(o, new LiquidBody(id, l.Body.Kind, into.Spacing)
            {
                Iterations = l.Body.Iterations, MaxStep = l.Body.MaxStep, Cores = l.Body.Cores, SleepEnabled = l.Body.SleepEnabled,
                CompressionTolerance = l.Body.CompressionTolerance, DensityFactor = l.Body.DensityFactor
            })
            {
                Of = l.Of ?? l, T = double.IsNaN(l.T) ? Param(l.Object, "temperature", _ambient) : l.T
            };
            _liquids.Add(made);
            return made;
        }

        /// <summary>The solver these liquids are stepped by together, the one they had last time if they had one.</summary>
        private LiquidBody SolverOf(LiquidItem[] them)
        {
            foreach (var (of, all) in _together)
                if (Enumerable.SequenceEqual(of, them)) return all;
            _together.RemoveAll(t => t.Of.Any(them.Contains));   // they were together with others
            var made = LiquidBody.Together(them.Select(l => l.Body).ToList());
            _together.Add((them, made));
            return made;
        }

        /// <summary>The liquids by who can touch whom before the next step, each alone or with the others (kept, and written anew each time).</summary>
        private List<LiquidItem[]> Touching(double dt)
        {
            _meeting.Clear();
            int n = _liquids.Count;
            if (n < 2)
            {
                foreach (var l in _liquids) _meeting.Add(l.Alone);
                return _meeting;
            }

            var boxes = new (Vec3 Lo, Vec3 Hi)[n];
            var group = new int[n];
            for (int i = 0; i < n; i++)
            {
                group[i] = i;
                var b = _liquids[i].Body;
                if (b.Count == 0) continue;
                double pad = 0.5 * LiquidBody.TouchReach * b.Spacing + b.LastMaxSpeed * (_liquids[i].Pending + dt);
                var (lo, hi) = b.Bounds();
                boxes[i] = (lo - new Vec3(pad, pad, pad), hi + new Vec3(pad, pad, pad));
            }

            for (int i = 0; i < n; i++)
                for (int k = i + 1; k < n; k++)
                {
                    if (group[i] == group[k] || _liquids[i].Body.Count == 0 || _liquids[k].Body.Count == 0) continue;
                    var (a, b) = (boxes[i], boxes[k]);
                    if (a.Lo.X > b.Hi.X || b.Lo.X > a.Hi.X || a.Lo.Y > b.Hi.Y || b.Lo.Y > a.Hi.Y || a.Lo.Z > b.Hi.Z || b.Lo.Z > a.Hi.Z) continue;
                    if (!LiquidBody.Alike(_liquids[i].Body, _liquids[k].Body))
                    {
                        if (!LiquidBody.GoesOver(_liquids[i].Body, _liquids[k].Body) && !_blind.Contains((_liquids[i], _liquids[k]))) _blind.Add((_liquids[i], _liquids[k]));
                        continue;
                    }

                    int from = Math.Max(group[i], group[k]), to = Math.Min(group[i], group[k]);   // a group goes by its first
                    for (int m = 0; m < n; m++)
                        if (group[m] == from) group[m] = to;
                }

            for (int i = 0; i < n; i++)
            {
                if (group[i] != i) continue;
                var them = new List<LiquidItem>();
                for (int k = i; k < n; k++)
                    if (group[k] == i) them.Add(_liquids[k]);
                if (them.Count == 1)
                {
                    _meeting.Add(them[0].Alone);
                    continue;
                }

                for (int k = 0; k < them.Count; k += LiquidBody.MostTogether) _meeting.Add(them.GetRange(k, Math.Min(LiquidBody.MostTogether, them.Count - k)).ToArray());
            }

            return _meeting;
        }

        /// <summary>Whether a particle of one lies within a spacing of one of the other's (of the coarser, looked for by its cells).</summary>
        private static bool InEachOther(LiquidBody a, LiquidBody b)
        {
            var (coarse, fine) = a.Spacing >= b.Spacing ? (a, b) : (b, a);
            if (fine.Count == 0 || coarse.Count == 0) return false;
            var ((al, ah), (bl, bh)) = (a.Bounds(), b.Bounds());
            double half = (a.Spacing + b.Spacing) / 2;   // the bounds are of the particles' middles
            if (al.X > bh.X + half || bl.X > ah.X + half || al.Y > bh.Y + half || bl.Y > ah.Y + half || al.Z > bh.Z + half || bl.Z > ah.Z + half) return false;
            double inv = 1 / coarse.Spacing;
            (int, int, int) Cell(Vec3 p) => ((int)Math.Floor(p.X * inv), (int)Math.Floor(p.Y * inv), (int)Math.Floor(p.Z * inv));
            var cells = new HashSet<(int, int, int)>();
            for (int i = 0; i < coarse.Count; i++) cells.Add(Cell(coarse.Position(i)));
            for (int i = 0; i < fine.Count; i++)
                if (cells.Contains(Cell(fine.Position(i)))) return true;
            return false;
        }

        /// <summary>
        /// Before a thermal step: each liquid's surface under the open air (m²), a lower one's only where no other lies on it, and the liquids it lies against, heat going
        /// through a film of either (<see cref="LiquidConvection"/>) as to a part it wets.
        /// </summary>
        private void MeetLiquids()
        {
            foreach (var l in _liquids)
            {
                l.Meets.Clear();
                l.Surface = -1;
            }

            foreach (var them in _meeting)
            {
                if (them.Length < 2) continue;
                LiquidBody? all = null;
                foreach (var (of, solver) in _together)
                    if (Enumerable.SequenceEqual(of, them)) all = solver;
                if (all == null) continue;
                var open = new double[them.Length];
                all.OpenAreas(open);
                for (int a = 0; a < them.Length; a++)
                {
                    them[a].Surface = open[a];
                    for (int b = 0; b < them.Length; b++)
                    {
                        double area = all.MeetingArea(a, b);
                        if (area > 0) them[a].Meets.Add((them[b], area / (1 / LiquidConvection(them[a].Body.Kind, them[a].T) + 1 / LiquidConvection(them[b].Body.Kind, them[b].T))));
                    }
                }
            }

            foreach (var l in _liquids)
                if (l.Surface < 0) l.Surface = l.Body.FootprintArea();
        }

        /// <summary>Liquids that come together begin at the same time: each does what it had put off by itself.</summary>
        private void CatchUp(LiquidItem[] them)
        {
            if (them.All(l => Math.Abs(l.Pending - them[0].Pending) < 1e-12)) return;
            foreach (var l in them)
            {
                if (l.Pending > 0) l.Body.Step(Scene, l.Pending);
                l.Pending = 0;
            }
        }
    }
}
