using System;
using System.Collections.Generic;
using System.Globalization;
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
        /// [hf-baglanti] The learned connection model's advice on this world now, beside the engine's own answer: each pair of
        /// parts (and each part with the floor) with its probabilities, each part's temperature-dependent friction, the
        /// setup's strong coupling; the parts outside the model's scope (a shape or material it was not trained on, a part
        /// held still) are named and left to the classical answer alone. Null when nothing is in its scope.
        /// </summary>
        public (IReadOnlyList<LinkAdvice> Pairs, IReadOnlyDictionary<string, double> TemperatureFriction, double Strong, IReadOnlyList<string> OutOfScope)? AdviseLinks(LinkModel model)
        {
            var parts = new List<(string Id, LinkModel.Part Part)>();
            var outside = new List<string>();
            foreach (var it in _items.Values)
            {
                var b = it.Body;
                var o = it.Object;
                var shape = b?.Shape;
                string? material = LinkModel.TrainingMaterial(o.Material);
                if (b == null || b.IsStatic || shape == null || material == null || shape.Kind is not (ShapeKind.Box or ShapeKind.Sphere or ShapeKind.Cylinder))
                {
                    outside.Add(o.Id);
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
                    PushPerKg = PushOf(o) / Math.Max(1e-6, b.Mass)
                };
                parts.Add((o.Id, p));
            }

            string? floor = LinkModel.TrainingMaterial(Scene.GroundMaterial);
            // its training: 2–5 parts on a floor; a larger world is out of its scope (and its pairs would cost the step)
            if (parts.Count == 0 || parts.Count > MaxLinkParts || floor == null) return null;
            var nodes = new List<double[]>();
            foreach (var (_, p) in parts) nodes.Add(LinkModel.PartFeatures(p));
            nodes.Add(LinkModel.FloorFeatures(floor));
            int floorNode = parts.Count;
            var pairs = new List<(int, int, double[])>();
            var names = new List<(string, string)>();
            for (int j = 0; j < parts.Count; j++)
            {
                pairs.Add((floorNode, j, LinkModel.FloorPairFeatures(parts[j].Part, floor)));
                names.Add((InteractionGraph.World, parts[j].Id));
                for (int i = 0; i < j; i++)
                {
                    pairs.Add((i, j, LinkModel.PairFeatures(parts[i].Part, parts[j].Part)));
                    names.Add((parts[i].Id, parts[j].Id));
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
            return (advice, muT, strong, outside);
        }

        /// <summary>[hf-baglanti] The most parts the connection model is asked about (it was trained on 2–5).</summary>
        public const int MaxLinkParts = 8;

        private int _linkTick;
        private long _linkTp, _linkFp, _linkFn, _linkTn;

        /// <summary>[hf-baglanti] The connection model the step checks against itself (invisible to the user; set through the API).</summary>
        public LinkModel? LinkModel { get; set; }

        /// <summary>[hf-baglanti] How often the model's contact advice (p &gt; 0.5) agreed with the engine's own contacts, over every check so far.</summary>
        public (long Checks, long TruePositive, long FalsePositive, long FalseNegative, long TrueNegative) LinkAgreement =>
            (_linkTp + _linkFp + _linkFn + _linkTn, _linkTp, _linkFp, _linkFn, _linkTn);

        /// <summary>The links operator: the model's advice set against the engine's contacts now.</summary>
        private void CheckLinks()
        {
            if (LinkModel == null || AdviseLinks(LinkModel) is not { } a) return;
            foreach (var x in a.Pairs)
            {
                bool said = x.Probabilities[0] > 0.5;
                if (said && x.ContactNow) _linkTp++;
                else if (said) _linkFp++;
                else if (x.ContactNow) _linkFn++;
                else _linkTn++;
            }
        }

        /// <summary>A part's constant push along the floor (N): its world-axis constant force's horizontal part.</summary>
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
