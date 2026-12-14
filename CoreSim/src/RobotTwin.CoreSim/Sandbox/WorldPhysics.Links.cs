using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>[hf-baglanti] One pair's advice: the model's probabilities and what the engine itself (its classical twin) has.</summary>
    public readonly struct LinkAdvice
    {
        public LinkAdvice(string a, string b, double[] probabilities, bool contactNow)
        {
            A = a;
            B = b;
            Probabilities = probabilities;
            ContactNow = contactNow;
        }

        public string A { get; }

        public string B { get; }

        /// <summary>In the model's edge label order (temas, surtunme, surtunme_isisi, iletim).</summary>
        public double[] Probabilities { get; }

        /// <summary>The engine's own answer: whether the interaction graph has the pair touching now.</summary>
        public bool ContactNow { get; }
    }

    public sealed partial class WorldPhysics
    {
        /// <summary>
        /// [hf-baglanti] A world for the connection model: its parts and fixed bodies as the model reads them, each with why it
        /// is outside the model's training (empty when inside), and its neighbours.
        /// </summary>
        private sealed class LinkWorld
        {
            public readonly List<(string Id, LinkModel.Part? Part, List<string> Why)> Parts = new List<(string, LinkModel.Part?, List<string>)>();
            public readonly List<(string Id, LinkModel.Fixed? Body, List<string> Why)> Fixed = new List<(string, LinkModel.Fixed?, List<string>)>();
            public List<int>[] Neighbours = Array.Empty<List<int>>();   // a part's neighbouring parts, nearest first
            public List<int>[] NearFixed = Array.Empty<List<int>>();   // the fixed bodies near it
            public List<int[]> Windows = new List<int[]>();   // each window's parts, the centre first (a whole group: −1 in Centre)
            public List<int> Centre = new List<int>();
            public string? FloorMaterial;
            public double FloorGrip = 1;   // the world's grip over the materials' table, for every pair on the floor
            public readonly List<string> World = new List<string>();   // why no part of the world is inside: its floor
        }

        /// <summary>[hf-baglanti] How near two parts count as neighbours: their gap, and what both can travel over the model's horizon.</summary>
        private const double LinkMargin = 0.02, LinkHorizon = 4, LinkReachCap = 0.6;
        private const string Stand = "celik";   // a body of a material the model does not know, for its size alone

        /// <summary>
        /// [hf-baglanti] The world cut into the neighbourhoods the model is asked about. Two parts are neighbours when their
        /// gap along the line between their centres (by their real shapes) is under 20 mm, or they can come together in the
        /// model's 4 s from their speed and from what their push and weight on the surface under them leave after friction (a
        /// rolling part is not stopped by it; at most 0.6 m each): 98 % of the pairs that came to touch in its training, 99 %
        /// of those with the floor or a fixed body. A group of neighbours of the trained size is one window; a larger one, a
        /// window round each of its parts (the part and its nearest neighbours), so a world of any size costs by its parts.
        /// </summary>
        private LinkWorld LinkWorldOf(LinkModel model)
        {
            var s = model.Scope;
            var w = new LinkWorld { FloorMaterial = LinkModel.TrainingMaterial(Scene.GroundMaterial) };
            if (w.FloorMaterial == null) w.World.Add($"floor material: {Scene.GroundMaterial}");
            if (Scene.GroundGrip is double grip)
            {
                double tyre = Materials.Pair("rubber", Scene.GroundMaterial).StaticFriction;   // as the scene scales them (GripScaled)
                if (tyre > 1e-6) w.FloorGrip = Math.Max(0, grip) / tyre;
            }

            if (s.ReadsGrip && (w.FloorGrip < s.MinGrip * 0.99 || w.FloorGrip > s.MaxGrip * 1.01)) w.World.Add(FormattableString.Invariant($"floor grip: {w.FloorGrip:0.##}"));
            if (Scene.Terrain != null) w.World.Add("terrain");
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var it in _items.Values)
            {
                var b = it.Body;
                var o = it.Object;
                if (b == null) continue;
                var shape = b.Shape;
                string? material = LinkModel.TrainingMaterial(o.Material);
                var why = new List<string>();
                if (material == null) why.Add($"material: {o.Id} ({o.Material})");
                if (b.IsStatic)
                {
                    LinkModel.Fixed? f = null;
                    if (!s.FixedBodies || model.Format < 2) why.Add("fixed body: " + o.Id);
                    if (shape is { Kind: ShapeKind.Box })
                    {
                        f = new LinkModel.Fixed
                        {
                            Half = new[] { shape.HalfExtents.X, shape.HalfExtents.Y, shape.HalfExtents.Z }, Material = material ?? Stand,
                            Position = b.Position, Orientation = b.Orientation
                        };
                        if (f.Half.Any(h => h < s.MinFixedHalf * 0.99 || h > s.MaxFixedHalf * 1.01)) why.Add("fixed size: " + o.Id);
                    }
                    else
                    {
                        why.Add("fixed shape: " + o.Id);
                        if (shape != null)   // its box in the world, for who is near it
                        {
                            var box = shape.WorldBounds(b.Position, b.Orientation);
                            var half = (box.Max - box.Min) * 0.5;
                            f = new LinkModel.Fixed { Half = new[] { half.X, half.Y, half.Z }, Material = material ?? Stand, Position = (box.Max + box.Min) * 0.5 };
                        }
                    }

                    w.Fixed.Add((o.Id, f, why));
                    continue;
                }

                // an unknown shape or material stands in as its box in a known one: it is near its neighbours all the same, and
                // its neighbourhood is left to the classical answer
                LinkModel.Part? p = null;
                bool known = shape is { Kind: ShapeKind.Box or ShapeKind.Sphere or ShapeKind.Cylinder };
                if (!known) why.Add("shape: " + o.Id);
                if (shape != null)
                {
                    var box = known ? default : shape.WorldBounds(b.Position, b.Orientation);
                    var half = known ? Vec3.Zero : (box.Max - box.Min) * 0.5;
                    p = new LinkModel.Part
                    {
                        Shape = !known || shape.Kind == ShapeKind.Box ? "box" : shape.Kind == ShapeKind.Sphere ? "sphere" : "cylinder",
                        Half = !known ? new[] { half.X, half.Y, half.Z } : shape.Kind == ShapeKind.Box ? new[] { shape.HalfExtents.X, shape.HalfExtents.Y, shape.HalfExtents.Z }
                             : shape.Kind == ShapeKind.Sphere ? new[] { shape.Radius } : new[] { shape.Radius, shape.HalfHeight },
                        Material = material ?? Stand,
                        Mass = Math.Max(1e-6, b.Mass),
                        TemperatureC = ObjectOf(o.Id)?.Temperature ?? _ambient,
                        Position = b.Position,
                        Velocity = b.Velocity,
                        Spin = b.AngularVelocity,
                        PushPerKg = PushOf(o) / Math.Max(1e-6, b.Mass),
                        Push = PushVectorOf(o) / Math.Max(1e-6, b.Mass),
                        Orientation = known ? b.Orientation : Quat.Identity
                    };
                    if (known && p.Half.Any(h => h < s.MinHalf * 0.99 || h > s.MaxHalf * 1.01)) why.Add("size: " + o.Id);
                    // resting on the floor: its lowest point at the floor (a part on another, on a fixed body or in the air is not)
                    double bottom = b.Position.Z - LinkModel.Extent(p, new Vec3(0, 0, 1));
                    if (!s.Stacked && (!Scene.GroundEnabled || bottom - Scene.GroundHeight(b.Position.X, b.Position.Y) > OnFloor)) why.Add("not on the floor: " + o.Id);
                    if (p.TemperatureC < s.MinTemperature - 0.5 || p.TemperatureC > s.MaxTemperature + 0.5) why.Add($"temperature: {o.Id}");
                    if (p.Velocity.Length > s.MaxSpeed) why.Add("speed: " + o.Id);
                    if (p.Spin.Length > s.MaxSpin) why.Add("spin: " + o.Id);
                    if (p.PushPerKg > s.MaxPush) why.Add("push: " + o.Id);
                }

                index[o.Id] = w.Parts.Count;
                w.Parts.Add((o.Id, p, why));
            }

            // joined, tied, pulled or wet: its setups had only contact and heat between the parts
            foreach (var e in Graph().Edges)
                if (e.Kind is not (InteractionKind.Contact or InteractionKind.Heat or InteractionKind.Light))
                    foreach (var id in new[] { e.A, e.B })
                        if (index.TryGetValue(id, out int k) && !w.Parts[k].Why.Contains(e.Kind.ToString().ToLowerInvariant())) w.Parts[k].Why.Add(e.Kind.ToString().ToLowerInvariant());

            Neighbourhoods(w, Math.Max(1, s.MaxParts));
            return w;
        }

        private static void Neighbourhoods(LinkWorld w, int size)
        {
            int n = w.Parts.Count;
            w.Neighbours = new List<int>[n];
            w.NearFixed = new List<int>[n];
            var reach = new double[n];
            var gaps = new Dictionary<(int, int), double>();
            for (int i = 0; i < n; i++)
            {
                w.Neighbours[i] = new List<int>();
                w.NearFixed[i] = new List<int>();
                if (w.Parts[i].Part is { } p) reach[i] = TravelOf(p, w);
            }

            // [perf] who can be near whom, by a grid on the floor plan: each part in every cell its size and travel reach over
            const double Cell = 0.15;
            var cells = new Dictionary<(int, int), List<int>>();
            IEnumerable<(int, int)> CellsOf(int i)
            {
                if (w.Parts[i].Part is not { } q) yield break;
                double r = q.Reach + reach[i] + LinkMargin;
                for (int cx = (int)Math.Floor((q.Position.X - r) / Cell); cx <= (int)Math.Floor((q.Position.X + r) / Cell); cx++)
                    for (int cy = (int)Math.Floor((q.Position.Y - r) / Cell); cy <= (int)Math.Floor((q.Position.Y + r) / Cell); cy++)
                        yield return (cx, cy);
            }

            List<int> Near(int i)
            {
                var found = new List<int>();
                var seen = new HashSet<int>();
                foreach (var c in CellsOf(i))
                    if (cells.TryGetValue(c, out var l))
                        foreach (int j in l)
                            if (j < i && seen.Add(j)) found.Add(j);
                found.Sort();
                return found;
            }

            for (int i = 0; i < n; i++)
                foreach (var c in CellsOf(i))
                {
                    if (!cells.TryGetValue(c, out var l)) cells[c] = l = new List<int>();
                    l.Add(i);
                }

            for (int i = 0; i < n; i++)
            {
                if (w.Parts[i].Part is not { } pi) continue;
                for (int f = 0; f < w.Fixed.Count; f++)
                {
                    if (w.Fixed[f].Body is not { } fb || LinkModel.GapToFixed(fb, pi) <= Math.Max(LinkMargin, 0.005 + reach[i])) w.NearFixed[i].Add(f);
                }

                foreach (int j in Near(i))
                {
                    if (w.Parts[j].Part is not { } pj) continue;
                    double far = 0.005 + reach[i] + reach[j];
                    var d = pj.Position - pi.Position;
                    if (d.Length > pi.Reach + pj.Reach + Math.Max(LinkMargin, far)) continue;   // the bounding spheres first
                    double gap = LinkModel.GapBetween(pi, pj);
                    if (gap > Math.Max(LinkMargin, far)) continue;
                    w.Neighbours[i].Add(j);
                    w.Neighbours[j].Add(i);
                    gaps[(j, i)] = gaps[(i, j)] = gap;
                }
            }

            for (int i = 0; i < n; i++) w.Neighbours[i].Sort((a, b) => gaps[(i, a)].CompareTo(gaps[(i, b)]));

            var group = new int[n];
            for (int i = 0; i < n; i++) group[i] = -1;
            for (int i = 0; i < n; i++)
            {
                if (group[i] >= 0) continue;
                var members = new List<int> { i };
                group[i] = i;
                for (int k = 0; k < members.Count; k++)
                    foreach (int m in w.Neighbours[members[k]])
                        if (group[m] < 0)
                        {
                            group[m] = i;
                            members.Add(m);
                        }

                if (members.Count <= size)
                {
                    members.Sort();
                    w.Windows.Add(members.ToArray());
                    w.Centre.Add(-1);
                    continue;
                }

                // too big for one window: one round each part, the part and its nearest (then theirs) up to the trained size
                foreach (int c in members)
                {
                    var win = new List<int> { c };
                    for (int k = 0; k < win.Count && win.Count < size; k++)
                        foreach (int m in w.Neighbours[win[k]])
                            if (win.Count < size && !win.Contains(m)) win.Add(m);
                    w.Windows.Add(win.ToArray());
                    w.Centre.Add(c);
                }
            }
        }

        /// <summary>[hf-baglanti] How far a part can go over the horizon: its speed, and what its push and weight leave after the friction of what carries it.</summary>
        private static double TravelOf(LinkModel.Part p, LinkWorld w)
        {
            var n = new Vec3(0, 0, 1);
            string under = w.FloorMaterial ?? p.Material;
            bool onFloor = true;
            double best = p.Position.Z - LinkModel.Extent(p, n);
            foreach (var (_, body, _) in w.Fixed)
            {
                if (body == null) continue;
                double g = LinkModel.GapToFixed(body, p);
                if (g >= best - 1e-6) continue;
                best = g;
                n = LinkModel.NormalFrom(body, p);
                under = body.Material;
                onFloor = false;
            }

            double mu = Math.Sqrt(LinkModel.FrictionOf(under) * LinkModel.FrictionOf(p.Material)) * (onFloor ? w.FloorGrip : 1);
            var pull = new Vec3(p.Push.X, p.Push.Y, -LinkModel.Gravity);
            double press = Math.Max(0, -pull.Dot(n));
            double drive = press > 0 ? (pull + n * press).Length : pull.Length;
            bool rolls = p.Shape == "sphere" || p.Shape == "cylinder" && Math.Abs(p.Orientation.Rotate(new Vec3(0, 0, 1)).Z) < 0.5;
            double a = rolls ? drive * 2 / 3 : Math.Max(0, drive - mu * press);
            return Math.Min(LinkReachCap, p.Velocity.Length * LinkHorizon + 0.5 * a * LinkHorizon * LinkHorizon);
        }

        /// <summary>[hf-baglanti] Why a window is outside the model's training (its parts', its fixed bodies' and its own spread), empty when inside.</summary>
        private static List<string> WindowOutside(LinkWorld w, int window, LinkModel model)
        {
            var s = model.Scope;
            var parts = w.Windows[window];
            var why = new List<string>(w.World);
            foreach (int i in parts)
            {
                why.AddRange(w.Parts[i].Why);
                foreach (int f in w.NearFixed[i]) why.AddRange(w.Fixed[f].Why);
            }

            if (parts.Length < s.MinParts || parts.Length > s.MaxParts) why.Add($"parts: {parts.Length} (trained on {s.MinParts}–{s.MaxParts})");
            for (int a = 0; a < parts.Length; a++)
                for (int b = 0; b < a; b++)
                    if (w.Parts[parts[a]].Part is { } pa && w.Parts[parts[b]].Part is { } pb)
                    {
                        var d = pa.Position - pb.Position;
                        if (Math.Sqrt(d.X * d.X + d.Y * d.Y) > s.MaxSpread) why.Add($"apart: {w.Parts[parts[b]].Id}–{w.Parts[parts[a]].Id}");
                    }

            return why.Distinct().ToList();
        }

        /// <summary>[hf-baglanti] The model's answer for one window: its pairs (a part and the floor, two parts, a part and a fixed body), its parts' μ(T), its strong coupling.</summary>
        private static (List<(string A, string B, double[] P)> Pairs, double[] MuT, double Strong) AskWindow(LinkWorld w, int window, LinkModel model)
        {
            var members = w.Windows[window];
            int fmt = model.Format;
            string floor = w.FloorMaterial!;
            double grip = model.Scope.ReadsGrip ? w.FloorGrip : 1;   // a model trained without the grip reads the materials' table
            var nodes = new List<double[]>();
            foreach (int i in members) nodes.Add(LinkModel.InFormat(LinkModel.PartFeatures(w.Parts[i].Part!), fmt, 0));
            nodes.Add(LinkModel.InFormat(LinkModel.FloorFeatures(floor, 0, grip), fmt, 0));
            int floorNode = members.Length;
            var near = fmt >= 2 ? members.SelectMany(i => w.NearFixed[i]).Distinct().OrderBy(f => f).Where(f => w.Fixed[f].Body != null).ToList() : new List<int>();
            foreach (int f in near) nodes.Add(LinkModel.FixedFeatures(w.Fixed[f].Body!));   // after the floor, as in its training
            var pairs = new List<(int, int, double[])>();
            var names = new List<(string, string)>();
            double[] Three(double[] f) => fmt >= 4 ? LinkModel.WithNearGap(f) : f;
            for (int j = 0; j < members.Length; j++)
            {
                var pj = w.Parts[members[j]].Part!;
                pairs.Add((floorNode, j, fmt == 1 ? LinkModel.FloorPairFeatures(pj, floor, 0, grip) : fmt == 2 ? LinkModel.FloorPairFeatures2(pj, floor, 0, grip) : Three(LinkModel.FloorPairFeatures3(pj, floor, 0, grip))));
                names.Add((InteractionGraph.World, w.Parts[members[j]].Id));
                for (int i = 0; i < j; i++)
                {
                    var pi = w.Parts[members[i]].Part!;
                    pairs.Add((i, j, fmt == 1 ? LinkModel.PairFeatures(pi, pj) : fmt == 2 ? LinkModel.PairFeatures2(pi, pj) : Three(LinkModel.PairFeatures3(pi, pj))));
                    names.Add((w.Parts[members[i]].Id, w.Parts[members[j]].Id));
                }

                for (int f = 0; f < near.Count; f++)
                {
                    pairs.Add((j, floorNode + 1 + f, fmt == 2 ? LinkModel.FixedPairFeatures(w.Fixed[near[f]].Body!, pj) : Three(LinkModel.FixedPairFeatures3(w.Fixed[near[f]].Body!, pj))));
                    names.Add((w.Fixed[near[f]].Id, w.Parts[members[j]].Id));
                }
            }

            var (pair, part, strong) = model.Predict(nodes, pairs);
            var outPairs = new List<(string, string, double[])>(pairs.Count);
            for (int k = 0; k < pairs.Count; k++) outPairs.Add((names[k].Item1, names[k].Item2, pair[k]));
            return (outPairs, part, strong);
        }

        /// <summary>
        /// [hf-baglanti] The learned connection model's advice on this world now, beside the engine's own answer, window by
        /// window: each neighbouring pair with its probabilities (a pair in several windows: the mean of those round either of
        /// its parts), each part's temperature-dependent friction, the strongest coupling of any window; and the windows left
        /// to the classical answer, with why. A pair that is not listed is not a neighbour: too far to touch in the horizon.
        /// </summary>
        public (IReadOnlyList<LinkAdvice> Pairs, IReadOnlyDictionary<string, double> TemperatureFriction, double Strong,
            IReadOnlyList<(IReadOnlyList<string> Parts, IReadOnlyList<string> Why)> Declined, int Windows)? AdviseWorld(LinkModel model)
        {
            var w = LinkWorldOf(model);
            if (w.Windows.Count == 0) return null;
            var answers = new (List<(string A, string B, double[] P)> Pairs, double[] MuT, double Strong)?[w.Windows.Count];
            var why = new List<string>?[w.Windows.Count];
            System.Threading.Tasks.Parallel.For(0, w.Windows.Count, k =>
            {
                var o = WindowOutside(w, k, model);
                if (o.Count > 0) why[k] = o;
                else answers[k] = AskWindow(w, k, model);
            });
            var sum = new Dictionary<(string, string), (double[] P, int N)>();
            var order = new List<(string A, string B)>();
            var muT = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            double strong = 0;
            for (int k = 0; k < w.Windows.Count; k++)
            {
                if (answers[k] is not { } a) continue;
                int c = w.Centre[k];
                string? centre = c < 0 ? null : w.Parts[c].Id;
                foreach (var (x, y, p) in a.Pairs)
                {
                    if (centre != null && x != centre && y != centre) continue;   // only what the window is round
                    if (sum.TryGetValue((x, y), out var v))
                    {
                        for (int q = 0; q < p.Length; q++) v.P[q] += p[q];
                        sum[(x, y)] = (v.P, v.N + 1);
                    }
                    else
                    {
                        sum[(x, y)] = ((double[])p.Clone(), 1);
                        order.Add((x, y));
                    }
                }

                for (int q = 0; q < w.Windows[k].Length; q++)
                    if (centre == null || w.Windows[k][q] == c) muT[w.Parts[w.Windows[k][q]].Id] = a.MuT[q];
                strong = Math.Max(strong, a.Strong);
            }

            var contacts = new HashSet<(string, string)>();
            foreach (var e in Graph().Edges)
                if (e.Kind == InteractionKind.Contact) contacts.Add(string.CompareOrdinal(e.A, e.B) <= 0 ? (e.A, e.B) : (e.B, e.A));
            var advice = new List<LinkAdvice>(order.Count);
            foreach (var key in order)
            {
                var (p, n) = sum[key];
                for (int q = 0; q < p.Length; q++) p[q] /= n;
                var sorted = string.CompareOrdinal(key.A, key.B) <= 0 ? (key.A, key.B) : (key.B, key.A);
                advice.Add(new LinkAdvice(key.A, key.B, p, contacts.Contains(sorted)));
            }

            var declined = new List<(IReadOnlyList<string>, IReadOnlyList<string>)>();
            for (int k = 0; k < w.Windows.Count; k++)
                if (why[k] is { } r) declined.Add((w.Windows[k].Select(i => w.Parts[i].Id).ToArray(), r));
            return (advice, muT, strong, declined, w.Windows.Count);
        }

        /// <summary>[hf-baglanti] Why any of this world's neighbourhoods is outside the model's training, empty when all are inside.</summary>
        public IReadOnlyList<string> OutsideLinkScope(LinkModel model)
        {
            var w = LinkWorldOf(model);
            if (w.Windows.Count == 0) return new[] { "parts: 0" };
            return Enumerable.Range(0, w.Windows.Count).SelectMany(k => WindowOutside(w, k, model)).Distinct().ToList();
        }

        /// <summary>[hf-baglanti] The model's advice when every neighbourhood of the world is inside its training, else null.</summary>
        public (IReadOnlyList<LinkAdvice> Pairs, IReadOnlyDictionary<string, double> TemperatureFriction, double Strong)? AdviseLinks(LinkModel model) =>
            AdviseWorld(model) is { } a && a.Declined.Count == 0 ? (a.Pairs, a.TemperatureFriction, a.Strong) : null;

        /// <summary>[hf-baglanti] How far above the floor a part's lowest point may be and still rest on it (its setups: 0.5 mm).</summary>
        private const double OnFloor = 0.003;

        private long _linkTick, _linkCheckedAt, _linkChangesSeen = -1;

        /// <summary>[hf-denetim] Steps between the links operator's checks while nothing is made or gone (5 s at 1 ms).</summary>
        internal int LinkCheckSteps { get; set; } = 5000;
        private long _linkTp, _linkFp, _linkFn, _linkTn;

        /// <summary>[hf-baglanti] The connection model the step checks against itself (invisible to the user; set through the API).</summary>
        public LinkModel? LinkModel { get; set; }

        /// <summary>[hf-baglanti] How often the model's contact advice (p &gt; 0.5) agreed with the engine's own contacts, over every check so far.</summary>
        public (long Checks, long TruePositive, long FalsePositive, long FalseNegative, long TrueNegative) LinkAgreement =>
            (_linkTp + _linkFp + _linkFn + _linkTn, _linkTp, _linkFp, _linkFn, _linkTn);

        /// <summary>
        /// [hf-denetim] Why the connection model was set aside for this world (null while it is in use): its contact advice over
        /// the last <see cref="LinkWindow"/> pairs fell below <see cref="LinkFloor"/> in precision or recall against the engine's
        /// own contacts (its validation on unseen setups is 0.99 and 0.91). From then on the classical answer stands alone.
        /// </summary>
        public string? LinkSetAside { get; private set; }

        /// <summary>[hf-denetim] The pairs the set-aside rule looks back over, and the agreement below which the model goes.</summary>
        public const int LinkWindow = 40;

        public const double LinkFloor = 0.7;

        private readonly Queue<(bool Said, bool Real)> _linkRecent = new Queue<(bool, bool)>();

        /// <summary>
        /// [hf-denetim] At the links operator's checks: how many windows the connection model answered, and how many the
        /// classical twin did instead, by why (set aside, or the scope's reason: not on the floor, fixed body, joint, …).
        /// </summary>
        public long LinkAnswered { get; private set; }

        public IReadOnlyDictionary<string, long> LinkFallbacks => _linkFallbacks;

        private readonly Dictionary<string, long> _linkFallbacks = new Dictionary<string, long>(StringComparer.Ordinal);

        private void Fallback(string why) => _linkFallbacks[why] = (_linkFallbacks.TryGetValue(why, out long n) ? n : 0) + 1;

        /// <summary>[hf-denetim] The most windows one check asks the model about: its cost stays the same however big the world is.</summary>
        internal int LinkWindowsPerCheck { get; set; } = 2;

        private int _linkNext;   // the round-robin when nothing changed
        private double _linkSeenAt = double.NegativeInfinity;

        private void CheckLinks()
        {
            if (LinkModel == null) return;
            if (LinkSetAside != null)
            {
                Fallback("set aside");
                return;
            }

            var w = LinkWorldOf(LinkModel);
            if (w.Windows.Count == 0) return;
            // the windows with a part whose interactions were made or gone since the last check, then one after another
            var changed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in InteractionChangesSince(_linkSeenAt))
            {
                changed.Add(c.A);
                changed.Add(c.B);
            }

            _linkSeenAt = Scene.Time;
            var pick = new List<int>();
            for (int k = 0; k < w.Windows.Count && pick.Count < LinkWindowsPerCheck; k++)
                if (w.Centre[k] < 0 ? w.Windows[k].Any(i => changed.Contains(w.Parts[i].Id)) : changed.Contains(w.Parts[w.Centre[k]].Id)) pick.Add(k);
            for (int k = 0; k < w.Windows.Count && pick.Count < LinkWindowsPerCheck; k++)
            {
                int next = _linkNext++ % w.Windows.Count;
                if (!pick.Contains(next)) pick.Add(next);
            }

            HashSet<(string, string)>? contacts = null;
            foreach (int k in pick)
            {
                var outside = WindowOutside(w, k, LinkModel);
                if (outside.Count > 0)
                {
                    foreach (var why in outside.Select(r => r.Split(':')[0]).Distinct()) Fallback(why);
                    continue;
                }

                LinkAnswered++;
                var answer = AskWindow(w, k, LinkModel);
                if (contacts == null)
                {
                    contacts = new HashSet<(string, string)>();
                    foreach (var g in Graph().Edges)
                        if (g.Kind == InteractionKind.Contact) contacts.Add(string.CompareOrdinal(g.A, g.B) <= 0 ? (g.A, g.B) : (g.B, g.A));
                }

                string? centre = w.Centre[k] < 0 ? null : w.Parts[w.Centre[k]].Id;
                foreach (var (x, y, p) in answer.Pairs)
                {
                    if (centre != null && x != centre && y != centre) continue;
                    bool said = p[0] > 0.5, real = contacts.Contains(string.CompareOrdinal(x, y) <= 0 ? (x, y) : (y, x));
                    if (said && real) _linkTp++;
                    else if (said) _linkFp++;
                    else if (real) _linkFn++;
                    else _linkTn++;
                    _linkRecent.Enqueue((said, real));
                    while (_linkRecent.Count > LinkWindow) _linkRecent.Dequeue();
                }
            }

            if (_linkRecent.Count < LinkWindow) return;
            int tp = 0, fp = 0, fn = 0;
            foreach (var (s, r) in _linkRecent)
            {
                if (s && r) tp++;
                else if (s) fp++;
                else if (r) fn++;
            }

            double precision = tp + fp > 0 ? tp / (double)(tp + fp) : 1, recall = tp + fn > 0 ? tp / (double)(tp + fn) : 1;
            if (precision >= LinkFloor && recall >= LinkFloor) return;
            LinkSetAside = FormattableString.Invariant($"contact precision {precision:F2}, recall {recall:F2} over the last {LinkWindow} pairs (floor {LinkFloor:F2})");
            Scene.Report(new PhysicsEvent(Scene.Time, InteractionGraph.World, PhysicsEventKind.Information, EventCodes.LearnedModelSetAside,
                "bağlantı modeli bu dünyada bırakıldı: " + LinkSetAside, "the connection model was set aside in this world: " + LinkSetAside, 0, false));
        }

        /// <summary>A part's constant push along the floor (N): its world-axis constant force's horizontal part.</summary>
        /// <summary>[format 2] An object's constant push as a level vector (N).</summary>
        private static Vec3 PushVectorOf(WorldObject o)
        {
            if (!o.Parameters.TryGetValue(ConstantForceKey, out var s) || string.IsNullOrWhiteSpace(s)) return Vec3.Zero;
            var v = s.Split(',');
            if (v.Length < 2) return Vec3.Zero;
            double.TryParse(v[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x);
            double.TryParse(v[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y);
            return new Vec3(x, y, 0);
        }

        private static double PushOf(WorldObject o)
        {
            if (!o.Parameters.TryGetValue(ConstantForceKey, out var s) || string.IsNullOrWhiteSpace(s)) return 0;
            var v = s.Split(',');
            if (v.Length < 2) return 0;
            double.TryParse(v[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x);
            double.TryParse(v[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y);
            return Math.Sqrt(x * x + y * y);
        }
    }
}
