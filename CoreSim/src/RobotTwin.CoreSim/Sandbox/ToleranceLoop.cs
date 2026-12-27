using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[tolerans-zinciri] A gap of an assembly whose spread is followed: its two faces, the limits it has to keep and its dimensions' tolerances.</summary>
    public sealed class ToleranceChain
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public MateFeature From { get; set; } = new MateFeature();
        public MateFeature To { get; set; } = new MateFeature();

        /// <summary>The tolerance of every dimension that has none of its own, as <see cref="ToleranceText"/> reads it.</summary>
        public string Grade { get; set; } = ToleranceText.Usual;

        /// <summary>The dimensions' own tolerances, by <see cref="ToleranceLink.Key"/>.</summary>
        public Dictionary<string, string> Own { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The least and the most the gap may be (m); null: no limit on that side.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Least { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Most { get; set; }

        /// <summary>The temperature it is judged at (°C): each part grows by its material from 20 °C. Null: at 20 °C.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? TemperatureC { get; set; }

        public ToleranceChain Clone()
        {
            var c = (ToleranceChain)MemberwiseClone();
            (c.From, c.To, c.Own) = (From.Clone(), To.Clone(), new Dictionary<string, string>(Own, StringComparer.Ordinal));
            return c;
        }

        /// <summary>Its faces, and the parts and the mates its own tolerances are written for, by their new ids; what a table does not know stays.</summary>
        internal void Rename(IReadOnlyDictionary<string, string> objects, IReadOnlyDictionary<string, string>? mates = null)
        {
            string Now(IReadOnlyDictionary<string, string>? ids, string id) => ids != null && ids.TryGetValue(id, out string? now) ? now : id;
            (From.Object, To.Object) = (Now(objects, From.Object), Now(objects, To.Object));
            Own = Own.ToDictionary(o =>
            {
                var said = o.Key.Split('|');   // a mate's own, or a part between two places, each a mate or an end of the chain
                return said.Length == 1 ? Now(mates, o.Key) : Now(objects, said[0]) + "|" + string.Join("|", said.Skip(1).Select(m => Now(mates, m)));
            }, o => o.Value, StringComparer.Ordinal);
        }

        /// <summary>The first free chain id.</summary>
        public static string NewId(WorldDocument w)
        {
            int n = 1;
            while (w.ToleranceChains?.Any(c => c.Id == "TZ" + n) == true) n++;
            return "TZ" + n;
        }
    }

    /// <summary>One dimension of a chain: a part's own between two of its places, a mate's distance, or a shaft's play in its hole.</summary>
    public sealed class ToleranceLink
    {
        /// <summary>Which dimension it is, whatever the parts' sizes: the part and the mates (or the chain's ends) it runs between, or the mate.</summary>
        public string Key { get; internal set; } = "";

        /// <summary>The part whose dimension it is; null for a mate's.</summary>
        public string? Part { get; internal set; }

        /// <summary>The mate whose distance or play it is; null for a part's.</summary>
        public string? Mate { get; internal set; }

        /// <summary>A shaft's play in its hole: nothing at its nominal, as far as the hole is wider either way.</summary>
        public bool Play { get; internal set; }

        /// <summary>Where it starts and ends, in the world now.</summary>
        public Vec3 From { get; internal set; }

        public Vec3 To { get; internal set; }

        /// <summary>The nominal (m), never below nought, and whether it adds to the gap (+1) or takes from it (−1).</summary>
        public double Length { get; internal set; }

        public int Direction { get; internal set; } = 1;

        /// <summary>The deviations it has by its kind (a limit distance's ends, a shaft's play); null where a tolerance is given to it.</summary>
        public (double Lower, double Upper)? Fixed { get; internal set; }
    }

    /// <summary>
    /// [tolerans-zinciri] The chain of dimensions between two parallel faces of an assembly, found through its mates: the way
    /// from one to the other over the fewest dimensions (one with more tells of the same gap and spreads wider than it can),
    /// and the shorter ones where two ways have as many.
    /// </summary>
    public sealed class ToleranceLoop
    {
        private const double Same = 1e-7;   // m: one place on a part
        private const double Along = 1 - 1e-6;   // a face along the gap (0.08°)

        private sealed class Node
        {
            public string Part = "";
            public MateFeatureKind Kind;
            public double Place;
            public Vec3 At;
        }

        private sealed class Edge
        {
            public int To;
            public WorldMate? Mate;   // null: a part's own dimension
            public int Cost;
            public (double, double)? Fixed;
            public bool Play;
        }

        private ToleranceLoop(IReadOnlyList<ToleranceLink> links, Vec3 way, double gap)
        {
            Links = links;
            Way = way;
            Gap = gap;
        }

        /// <summary>The dimensions in their order from the first face to the second.</summary>
        public IReadOnlyList<ToleranceLink> Links { get; }

        /// <summary>The direction the gap is measured along, from the first face to the second (world).</summary>
        public Vec3 Way { get; }

        /// <summary>The gap now (m): the dimensions' sum, each with its sign.</summary>
        public double Gap { get; }

        /// <summary>
        /// The chain between two faces; null, with the reason, where there is none. <paramref name="radius"/> gives a round
        /// wall's radius (m) at an axis of a part, for a shaft's play in its hole.
        /// </summary>
        public static (ToleranceLoop? Loop, (string Text, string English)? Why) Between(WorldDocument w, MateFeature from, MateFeature to, Func<MateFeature, double?>? radius = null)
        {
            if (w.Find(from.Object) is not { } first || w.Find(to.Object) is not { } last) return (null, ("Parça yok", "there is no such part"));
            if (from.Kind != MateFeatureKind.Plane) return (null, ("Zincir bir yüzden başlar", "a chain starts at a face"));
            var n = first.Pose.Orientation.Rotate(from.Direction).Normalized();
            if (Place(last, to, n) is not { } end) return (null, ("İki yüz paralel değil", "the two faces are not parallel"));
            double start = first.Pose.ToWorld(from.Origin).Dot(n);
            if (Math.Abs(end - start) < Same) return (null, ("İki yüz aynı yerde", "the two faces are level: there is no gap between them"));
            if (end < start) (n, start, end) = (-n, -start, -end);

            var nodes = new List<Node>();
            var edges = new List<List<Edge>>();
            int NodeOf(WorldObject o, MateFeatureKind kind, double place, Vec3 at)
            {
                int i = nodes.FindIndex(x => x.Part == o.Id && x.Kind == kind && Math.Abs(x.Place - place) < Same);
                if (i >= 0) return i;
                nodes.Add(new Node { Part = o.Id, Kind = kind, Place = place, At = at });
                edges.Add(new List<Edge>());
                return nodes.Count - 1;
            }

            int? Put(MateFeature f) => w.Find(f.Object) is { } o && Place(o, f, n) is { } place ? NodeOf(o, f.Kind, place, o.Pose.ToWorld(f.Origin)) : (int?)null;
            void Tie(int a, int b, WorldMate? mate, int cost, (double, double)? limits = null, bool play = false)
            {
                edges[a].Add(new Edge { To = b, Mate = mate, Cost = cost, Fixed = limits, Play = play });
                edges[b].Add(new Edge { To = a, Mate = mate, Cost = cost, Fixed = limits is var (l, u) ? (-u, -l) : ((double, double)?)null, Play = play });
            }

            int source = Put(from)!.Value, target = Put(to)!.Value;
            foreach (var m in w.Mates ?? new List<WorldMate>())
            {
                if (m.Kind == MateKind.Width)
                {
                    // the tab's middle on the groove's: each a place of its part, where both its faces are on one part
                    if (m.C == null || m.D == null || m.A.Object != m.C.Object || m.B.Object != m.D.Object || Math.Abs(m.Value) > Same) continue;
                    if (Middle(m.A, m.C) is { } groove && Middle(m.B, m.D) is { } tab) Tie(groove, tab, m, 0);
                    continue;
                }

                if (m.Kind is not (MateKind.Mate or MateKind.Flush or MateKind.Distance or MateKind.Coincident or MateKind.Concentric or MateKind.LimitDistance)) continue;
                if (m.A.Kind == MateFeatureKind.Point && m.B.Kind == MateFeatureKind.Point && m.Kind != MateKind.Coincident) continue;   // apart some way of their own
                if (Put(m.A) is not { } a || Put(m.B) is not { } b) continue;
                double apart = nodes[b].Place - nodes[a].Place;
                if (m.Kind == MateKind.LimitDistance)
                {
                    // anywhere between its ends, whichever way it lies now
                    double lo = Math.Min(Math.Abs(m.Value), Math.Abs(m.Value2)), hi = Math.Max(Math.Abs(m.Value), Math.Abs(m.Value2));
                    if (Math.Abs(apart) < lo - 1e-6 || Math.Abs(apart) > hi + 1e-6) continue;
                    Tie(a, b, m, 1, apart >= 0 ? (lo - apart, hi - apart) : (-hi - apart, -lo - apart));
                    continue;
                }

                bool distance = m.Kind is MateKind.Mate or MateKind.Flush or MateKind.Distance && Math.Abs(m.Value) > Same;
                if (Math.Abs(Math.Abs(apart) - (distance ? Math.Abs(m.Value) : 0)) > 1e-6) continue;   // not along the gap, or not held now
                if (m.Kind == MateKind.Concentric)
                {
                    double play = radius != null && radius(m.A) is { } ra && radius(m.B) is { } rb ? Math.Abs(ra - rb) : 0;
                    Tie(a, b, m, 1, (-play, play), play: true);
                }
                else
                {
                    Tie(a, b, m, distance ? 1 : 0);
                }
            }

            int? Middle(MateFeature one, MateFeature other)
            {
                if (w.Find(one.Object) is not { } o || Place(o, one, n) is not { } p || Place(o, other, n) is not { } q) return null;
                return NodeOf(o, MateFeatureKind.Point, (p + q) / 2, (o.Pose.ToWorld(one.Origin) + o.Pose.ToWorld(other.Origin)) / 2);
            }

            foreach (var part in Enumerable.Range(0, nodes.Count).GroupBy(i => nodes[i].Part))
            {
                var at = part.ToList();
                for (int i = 0; i < at.Count; i++)
                    for (int j = i + 1; j < at.Count; j++)
                        Tie(at[i], at[j], null, 1);
            }

            // the fewest dimensions, then the shortest, then the fewest mates
            var best = new (int Cost, double Length, int Steps)[nodes.Count];
            for (int i = 0; i < best.Length; i++) best[i] = (int.MaxValue, 0, 0);
            var came = new (int From, Edge? By)[nodes.Count];
            var done = new bool[nodes.Count];
            best[source] = (0, 0, 0);
            while (true)
            {
                int at = -1;
                for (int i = 0; i < nodes.Count; i++)
                    if (!done[i] && best[i].Cost < int.MaxValue && (at < 0 || Less(best[i], best[at]))) at = i;
                if (at < 0 || at == target) break;
                done[at] = true;
                foreach (var e in edges[at])
                {
                    var next = (best[at].Cost + e.Cost, best[at].Length + (e.Cost > 0 ? Math.Abs(nodes[e.To].Place - nodes[at].Place) : 0), best[at].Steps + 1);
                    if (done[e.To] || !Less(next, best[e.To])) continue;
                    best[e.To] = next;
                    came[e.To] = (at, e);
                }
            }

            if (best[target].Cost == int.MaxValue)
                return (null, ("Bu iki yüzün arasını bağlar tutmuyor", "no mates hold the distance between these two faces"));
            var steps = new List<(int From, int To, Edge By)>();
            for (int i = target; i != source; i = came[i].From) steps.Add((came[i].From, i, came[i].By!));
            steps.Reverse();
            var links = new List<ToleranceLink>();
            for (int i = 0; i < steps.Count; i++)
            {
                var (a, b, by) = steps[i];
                if (by.Cost == 0) continue;
                double apart = nodes[b].Place - nodes[a].Place;
                string before = i > 0 && steps[i - 1].By.Mate is { } m0 ? m0.Id : "from", after = i + 1 < steps.Count && steps[i + 1].By.Mate is { } m1 ? m1.Id : "to";
                links.Add(new ToleranceLink
                {
                    Key = by.Mate?.Id ?? nodes[a].Part + "|" + before + "|" + after, Part = by.Mate == null ? nodes[a].Part : null, Mate = by.Mate?.Id, Play = by.Play,
                    From = nodes[a].At, To = nodes[b].At, Length = Math.Abs(apart), Direction = apart < 0 ? -1 : 1,
                    Fixed = by.Fixed is var (lower, upper) ? apart < 0 ? (-upper, -lower) : (lower, upper) : ((double, double)?)null
                });
            }

            return (new ToleranceLoop(links, n, end - start), null);

            static bool Less((int Cost, double Length, int Steps) a, (int Cost, double Length, int Steps) b) =>
                a.Cost != b.Cost ? a.Cost < b.Cost : Math.Abs(a.Length - b.Length) > 1e-9 ? a.Length < b.Length : a.Steps < b.Steps;
        }

        /// <summary>The round wall about an axis of a part of a world, read from its surface: what <see cref="Between"/> asks for a shaft's play.</summary>
        public static Func<MateFeature, double?> RadiusIn(WorldDocument w, Automation.IWorldGeometry geometry, Design.PartLibrary library) =>
            f => f.Kind == MateFeatureKind.Axis && w.Find(f.Object) is { } o ? SurfaceMap.Of(o, geometry, library)?.RadiusAbout(f.Origin, f.Direction) : null;

        /// <summary>Where a feature is along a direction (m, world); null where it has no one place there (a face at an angle, an axis along it).</summary>
        private static double? Place(WorldObject o, MateFeature f, Vec3 n)
        {
            double turned = f.Kind == MateFeatureKind.Point ? 0 : Math.Abs(o.Pose.Orientation.Rotate(f.Direction).Normalized().Dot(n));
            if (f.Kind == MateFeatureKind.Plane && turned < Along) return null;
            if (f.Kind == MateFeatureKind.Axis && turned > 1e-3) return null;
            return o.Pose.ToWorld(f.Origin).Dot(n);
        }

        /// <summary>The chain's dimensions with their tolerances, ready to be reckoned.</summary>
        /// <exception cref="ArgumentException">A tolerance that cannot be read at its size; the message says which.</exception>
        public ToleranceStack Stack(WorldDocument w, ToleranceChain chain)
        {
            var stack = new ToleranceStack();
            foreach (var link in Links)
            {
                var (lower, upper) = Limits(link, chain);
                var o = link.Part != null ? w.Find(link.Part) : null;
                stack.Dimensions.Add(new StackDimension
                {
                    Name = o?.Name ?? link.Key, Nominal = link.Length, Lower = lower, Upper = upper, Direction = link.Direction, Distribution = link.Fixed != null ? "uniform" : "normal",
                    Alpha = o == null || chain.TemperatureC == null ? 0 : StructuralMaterial.For(o.Material).Alpha, TemperatureC = chain.TemperatureC ?? 20
                });
            }

            return stack;
        }

        /// <summary>A dimension's deviations (m): its own tolerance, what its mate gives it, or the chain's.</summary>
        public static (double Lower, double Upper) Limits(ToleranceLink link, ToleranceChain chain) =>
            chain.Own.TryGetValue(link.Key, out var own) ? ToleranceText.Read(own, link.Length) : link.Fixed ?? ToleranceText.Read(chain.Grade, link.Length);

        /// <summary>Drops the chains whose parts are gone.</summary>
        public static void Prune(WorldDocument w)
        {
            if (w.ToleranceChains == null) return;
            w.ToleranceChains.RemoveAll(c => w.Find(c.From.Object) == null || w.Find(c.To.Object) == null);
            if (w.ToleranceChains.Count == 0) w.ToleranceChains = null;
        }
    }

    /// <summary>
    /// [tolerans-zinciri] A tolerance as it is written: one of ISO 2768-1's general classes (f, m, c, v), one of ISO 286's
    /// (H7, g6, js9), or its deviations in mm (±0.1, 0.1, +0.1/-0.05).
    /// </summary>
    public static class ToleranceText
    {
        /// <summary>What a dimension has where nothing is said: ISO 2768-1's medium class.</summary>
        public const string Usual = "m";

        /// <summary>ISO 2768-1's classes, the finest first.</summary>
        public static readonly IReadOnlyList<string> General = new[] { "f", "m", "c", "v" };

        // ISO 2768-1:1989, table 1: the size ranges' upper ends (mm) and each class's ± (mm); 0: the standard gives none
        private static readonly double[] Upto = { 3, 6, 30, 120, 400, 1000, 2000, 4000 };

        private static readonly Dictionary<string, double[]> Classes = new Dictionary<string, double[]>(StringComparer.Ordinal)
        {
            ["f"] = new[] { 0.05, 0.05, 0.1, 0.15, 0.2, 0.3, 0.5, 0 },
            ["m"] = new[] { 0.1, 0.1, 0.2, 0.3, 0.5, 0.8, 1.2, 2 },
            ["c"] = new[] { 0.2, 0.3, 0.5, 0.8, 1.2, 2, 3, 4 },
            ["v"] = new[] { 0, 0.5, 1, 1.5, 2.5, 4, 6, 8 }
        };

        /// <summary>The lower and upper deviations (m) a tolerance gives a dimension of a size (m).</summary>
        /// <exception cref="ArgumentException">It cannot be read, or has no value at the size.</exception>
        public static (double Lower, double Upper) Read(string text, double size)
        {
            string t = (text ?? string.Empty).Trim().Replace('−', '-').Replace(',', '.');
            if (Classes.TryGetValue(t, out var row))
            {
                double mm = size * 1000;
                int k = 0;
                while (k < Upto.Length && mm > Upto[k] + 1e-9) k++;
                if (k == Upto.Length || row[k] == 0) throw new ArgumentException("ISO 2768-1 " + t + " has no value at " + Mm(size) + " mm");
                return (-row[k] / 1000, row[k] / 1000);
            }

            if (t.Length > 1 && char.IsLetter(t[0]))
            {
                if (!(size > 0)) throw new ArgumentException("'" + t + "' needs a size");
                return IsoFits.Deviations(size, t);
            }

            var parts = t.Split('/');
            if (parts.Length == 2 && Number(parts[0]) is { } p && Number(parts[1]) is { } q) return (Math.Min(p, q) / 1000, Math.Max(p, q) / 1000);
            if (parts.Length == 1 && Number(t.TrimStart('±', ' ')) is { } both && both >= 0) return (-both / 1000, both / 1000);
            throw new ArgumentException("'" + text + "': f, m, c, v, an ISO 286 class (H7, g6), ±0.1 or +0.1/-0.05 mm");

            static double? Number(string s) => double.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
                && !double.IsNaN(v) && !double.IsInfinity(v) ? v : (double?)null;
        }

        private static string Mm(double m) => (m * 1000).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    }
}
