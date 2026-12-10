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
        /// [hf-baglanti] Why this world is outside what the connection model was trained on (its card's scope), empty when it is
        /// inside: a fixed body besides the floor, a part resting on another (or on a fixed body, or in the air), a shape,
        /// material or size it has not seen, a joint, rope, cable, magnet or liquid between them, too many or too few parts, a
        /// temperature, speed, spin or push past its range, parts farther apart than its setups. Outside, the world is
        /// answered by the classical twin alone, as a whole: an aluminium block on a steel one was given 3.6 % contact with
        /// the block it stood on and 99.3 % with the floor it did not touch.
        /// </summary>
        public IReadOnlyList<string> OutsideLinkScope(LinkModel model)
        {
            var s = model.Scope;
            var why = new List<string>();
            var centres = new List<(string Id, Vec3 At)>();
            foreach (var it in _items.Values)
            {
                var b = it.Body;
                var o = it.Object;
                if (b == null) continue;
                if (b.IsStatic)
                {
                    if (!s.FixedBodies || model.Format < 2) why.Add("fixed body: " + o.Id);
                    else if (b.Shape is not { Kind: ShapeKind.Box } box) why.Add("fixed shape: " + o.Id);
                    else if (LinkModel.TrainingMaterial(o.Material) == null) why.Add($"material: {o.Id} ({o.Material})");
                    else if (new[] { box.HalfExtents.X, box.HalfExtents.Y, box.HalfExtents.Z }.Any(h => h < s.MinFixedHalf * 0.99 || h > s.MaxFixedHalf * 1.01)) why.Add("fixed size: " + o.Id);
                    continue;
                }

                centres.Add((o.Id, b.Position));
                var shape = b.Shape;
                if (shape == null || shape.Kind is not (ShapeKind.Box or ShapeKind.Sphere or ShapeKind.Cylinder))
                {
                    why.Add("shape: " + o.Id);
                    continue;
                }

                if (LinkModel.TrainingMaterial(o.Material) == null) why.Add($"material: {o.Id} ({o.Material})");
                double[] halves = shape.Kind == ShapeKind.Box ? new[] { shape.HalfExtents.X, shape.HalfExtents.Y, shape.HalfExtents.Z }
                    : shape.Kind == ShapeKind.Sphere ? new[] { shape.Radius } : new[] { shape.Radius, shape.HalfHeight };
                if (halves.Any(h => h < s.MinHalf * 0.99 || h > s.MaxHalf * 1.01)) why.Add("size: " + o.Id);
                // resting on the floor: its lowest point at the floor (a part on another, on a fixed body or in the air is not)
                double bottom = b.Position.Z - Reach(b, shape);
                if (!s.Stacked && (!Scene.GroundEnabled || bottom - Scene.GroundHeight(b.Position.X, b.Position.Y) > OnFloor)) why.Add("not on the floor: " + o.Id);
                double t = ObjectOf(o.Id)?.Temperature ?? _ambient;
                if (t < s.MinTemperature - 0.5 || t > s.MaxTemperature + 0.5) why.Add($"temperature: {o.Id}");
                if (b.Velocity.Length > s.MaxSpeed) why.Add("speed: " + o.Id);
                if (b.AngularVelocity.Length > s.MaxSpin) why.Add("spin: " + o.Id);
                if (PushOf(o) / Math.Max(1e-6, b.Mass) > s.MaxPush) why.Add("push: " + o.Id);
            }

            if (centres.Count < s.MinParts || centres.Count > s.MaxParts) why.Add($"parts: {centres.Count} (trained on {s.MinParts}–{s.MaxParts})");
            for (int j = 0; j < centres.Count; j++)
                for (int i = 0; i < j; i++)
                {
                    var d = centres[j].At - centres[i].At;
                    if (Math.Sqrt(d.X * d.X + d.Y * d.Y) > s.MaxSpread) why.Add($"apart: {centres[i].Id}–{centres[j].Id}");
                }

            if (LinkModel.TrainingMaterial(Scene.GroundMaterial) == null) why.Add($"floor material: {Scene.GroundMaterial}");
            if (Scene.Terrain != null) why.Add("terrain");
            // joined, tied, pulled or wet: its setups had only contact and heat between the parts
            foreach (var kind in Graph().Edges.Select(e => e.Kind).Distinct())
                if (kind is not (InteractionKind.Contact or InteractionKind.Heat or InteractionKind.Light)) why.Add(kind.ToString().ToLowerInvariant());
            return why;
        }

        /// <summary>[hf-baglanti] How far above the floor a part's lowest point may be and still rest on it (its setups: 0.5 mm).</summary>
        private const double OnFloor = 0.003;

        private static double Reach(SceneBody b, CollisionShape shape)
        {
            var q = b.Orientation;
            switch (shape.Kind)
            {
                case ShapeKind.Sphere:
                    return shape.Radius;
                case ShapeKind.Cylinder:
                    double az = Math.Abs(q.Rotate(new Vec3(0, 0, 1)).Z);
                    return az * shape.HalfHeight + shape.Radius * Math.Sqrt(Math.Max(0, 1 - az * az));
                default:
                    return Math.Abs(q.Rotate(new Vec3(1, 0, 0)).Z) * shape.HalfExtents.X + Math.Abs(q.Rotate(new Vec3(0, 1, 0)).Z) * shape.HalfExtents.Y
                        + Math.Abs(q.Rotate(new Vec3(0, 0, 1)).Z) * shape.HalfExtents.Z;
            }
        }

        /// <summary>
        /// [hf-baglanti] The learned connection model's advice on this world now, beside the engine's own answer: each pair of
        /// parts (and each part with the floor) with its probabilities, each part's temperature-dependent friction, the
        /// setup's strong coupling. Null when the world is outside the model's scope (<see cref="OutsideLinkScope"/>): then
        /// the classical answer stands alone.
        /// </summary>
        public (IReadOnlyList<LinkAdvice> Pairs, IReadOnlyDictionary<string, double> TemperatureFriction, double Strong)? AdviseLinks(LinkModel model)
        {
            if (OutsideLinkScope(model).Count > 0) return null;
            var parts = new List<(string Id, LinkModel.Part Part)>();
            var fixedBodies = new List<(string Id, LinkModel.Fixed Body)>();
            foreach (var it in _items.Values)
            {
                var b = it.Body;
                var o = it.Object;
                var shape = b?.Shape;
                string? material = LinkModel.TrainingMaterial(o.Material);
                if (b == null || shape == null || material == null) continue;
                if (b.IsStatic)
                {
                    // [format 2] a fixed box as its own node (in scope only for a model that reads them)
                    if (model.Format >= 2 && shape.Kind == ShapeKind.Box)
                        fixedBodies.Add((o.Id, new LinkModel.Fixed
                        {
                            Half = new[] { shape.HalfExtents.X, shape.HalfExtents.Y, shape.HalfExtents.Z }, Material = material,
                            Position = b.Position, Orientation = b.Orientation
                        }));
                    continue;
                }

                var p = new LinkModel.Part
                {
                    Shape = shape.Kind == ShapeKind.Box ? "box" : shape.Kind == ShapeKind.Sphere ? "sphere" : "cylinder",
                    Half = shape.Kind == ShapeKind.Box ? new[] { shape.HalfExtents.X, shape.HalfExtents.Y, shape.HalfExtents.Z }
                         : shape.Kind == ShapeKind.Sphere ? new[] { shape.Radius } : new[] { shape.Radius, shape.HalfHeight },
                    Material = material,
                    Mass = Math.Max(1e-6, b.Mass),
                    TemperatureC = ObjectOf(o.Id)?.Temperature ?? _ambient,
                    Position = b.Position,
                    Velocity = b.Velocity,
                    Spin = b.AngularVelocity,
                    PushPerKg = PushOf(o) / Math.Max(1e-6, b.Mass),
                    Push = PushVectorOf(o) / Math.Max(1e-6, b.Mass),
                    Orientation = b.Orientation
                };
                parts.Add((o.Id, p));
            }

            string? floor = LinkModel.TrainingMaterial(Scene.GroundMaterial);
            // its training: 2–5 parts on a floor; a larger world is out of its scope (and its pairs would cost the step)
            if (parts.Count == 0 || parts.Count > MaxLinkParts || floor == null) return null;
            int fmt = model.Format;
            var nodes = new List<double[]>();
            foreach (var (_, p) in parts) nodes.Add(LinkModel.InFormat(LinkModel.PartFeatures(p), fmt, 0));
            nodes.Add(LinkModel.InFormat(LinkModel.FloorFeatures(floor), fmt, 0));
            int floorNode = parts.Count;
            foreach (var (_, f) in fixedBodies) nodes.Add(LinkModel.FixedFeatures(f));   // after the floor, as in its training
            var pairs = new List<(int, int, double[])>();
            var names = new List<(string, string)>();
            for (int j = 0; j < parts.Count; j++)
            {
                var pj = parts[j].Part;
                pairs.Add((floorNode, j, fmt == 1 ? LinkModel.FloorPairFeatures(pj, floor) : LinkModel.FloorPairFeatures2(pj, floor)));
                names.Add((InteractionGraph.World, parts[j].Id));
                for (int i = 0; i < j; i++)
                {
                    pairs.Add((i, j, fmt == 1 ? LinkModel.PairFeatures(parts[i].Part, pj) : LinkModel.PairFeatures2(parts[i].Part, pj)));
                    names.Add((parts[i].Id, parts[j].Id));
                }

                for (int f = 0; f < fixedBodies.Count; f++)
                {
                    pairs.Add((j, floorNode + 1 + f, LinkModel.FixedPairFeatures(fixedBodies[f].Body, pj)));
                    names.Add((fixedBodies[f].Id, parts[j].Id));
                }
            }

            var (pair, part, strong) = model.Predict(nodes, pairs);
            var contacts = new HashSet<(string, string)>();
            foreach (var e in Graph().Edges)
                if (e.Kind == InteractionKind.Contact) contacts.Add(string.CompareOrdinal(e.A, e.B) <= 0 ? (e.A, e.B) : (e.B, e.A));
            var advice = new List<LinkAdvice>(pairs.Count);
            for (int k = 0; k < pairs.Count; k++)
            {
                var (a, c) = names[k];
                var key = string.CompareOrdinal(a, c) <= 0 ? (a, c) : (c, a);
                advice.Add(new LinkAdvice(a, c, pair[k], contacts.Contains(key)));
            }

            var muT = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < parts.Count; i++) muT[parts[i].Id] = part[i];
            return (advice, muT, strong);
        }

        /// <summary>[hf-baglanti] The most parts the connection model is asked about (it was trained on 2–5).</summary>
        public const int MaxLinkParts = 8;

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

        /// <summary>The links operator: the model's advice set against the engine's contacts now; set aside when it keeps disagreeing.</summary>
        /// <summary>
        /// [hf-denetim] At the links operator's checks: how often the connection model answered this world, and how often the
        /// classical twin did instead, by why (set aside, or the scope's reason: not on the floor, fixed body, parts, apart, …).
        /// </summary>
        public long LinkAnswered { get; private set; }

        public IReadOnlyDictionary<string, long> LinkFallbacks => _linkFallbacks;

        private readonly Dictionary<string, long> _linkFallbacks = new Dictionary<string, long>(StringComparer.Ordinal);

        private void Fallback(string why) => _linkFallbacks[why] = (_linkFallbacks.TryGetValue(why, out long n) ? n : 0) + 1;

        private void CheckLinks()
        {
            if (LinkModel == null) return;
            if (LinkSetAside != null)
            {
                Fallback("set aside");
                return;
            }

            var outside = OutsideLinkScope(LinkModel);
            if (outside.Count > 0)
            {
                foreach (var why in outside.Select(r => r.Split(':')[0]).Distinct()) Fallback(why);
                return;
            }

            if (AdviseLinks(LinkModel) is not { } a) return;
            LinkAnswered++;
            foreach (var x in a.Pairs)
            {
                bool said = x.Probabilities[0] > 0.5;
                if (said && x.ContactNow) _linkTp++;
                else if (said) _linkFp++;
                else if (x.ContactNow) _linkFn++;
                else _linkTn++;
                _linkRecent.Enqueue((said, x.ContactNow));
                while (_linkRecent.Count > LinkWindow) _linkRecent.Dequeue();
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
