using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [yarim-catlak] A blow strong enough to open a section but without the energy to part it leaves a crack that stops on its way
    /// (Mechanics/EdgeCrack.cs). It stays in the part: a load that opens it parts the section at less, the next blow drives it on from
    /// where it stands, and a piece the part breaks into keeps those that are in it. docs/gelistirici/tasarim/yarim-catlak.md.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>A crack that stopped inside a part: where, how deep, and how much of its strength the section keeps against a bend that opens it.</summary>
        public sealed class StoppedCrack
        {
            public string ObjectId { get; internal set; } = string.Empty;

            /// <summary>When it last went on (s).</summary>
            public double Time { get; internal set; }

            internal SceneBody Body = null!;
            internal SolidSection At = null!;
            internal SectionCrack Crack = null!;

            /// <summary>The body it is in, and in that body's frame the middle of its mouth, its plane's normal, and the way from the part's middle to the mouth.</summary>
            public SceneBody In => Body;

            public Vec3 Mouth => At.Centre + Crack.Side * (Crack.Depth / 2);
            public Vec3 Normal => At.Normal;
            public Vec3 Side => Crack.Side;

            /// <summary>The section's depth along it (m), and the share of it the crack has gone.</summary>
            public double Depth => Crack.Depth;

            public double Share => Crack.Share;

            /// <summary>The share of a sound section's strength this one bears bent open, at most 1.</summary>
            public double Holds { get; internal set; }

            /// <summary>What opening it took (J).</summary>
            public double Energy => Crack.Parts * At.Area * Crack.Share;

            /// <summary>It runs between two layers, or along the fibres.</summary>
            public bool Split => Crack.Split;

            /// <summary>It runs along the part, off the section that gave.</summary>
            internal bool Aslant;

            /// <summary>Closer than this (m) a crack in a plane beside it is the same one.</summary>
            internal double Near => Math.Min(Crack.Depth, At.Area / Crack.Depth) / 2;

            /// <summary>Where it shows on the surface, and the way out of the part there: lines in its body's frame.</summary>
            public IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines { get; internal set; } = Array.Empty<(Vec3, Vec3, Vec3)>();
        }

        /// <summary>A section a blow was too weak to part, with the load it had there at its hardest.</summary>
        private readonly struct Short
        {
            public Short(Breakable part, SolidSection gave, in SolidSection.Load load, double energy) => (Part, Gave, Load, Energy) = (part, gave, load, energy);

            public Breakable Part { get; }
            public SolidSection Gave { get; }
            public SolidSection.Load Load { get; }
            public double Energy { get; }
        }

        private readonly List<StoppedCrack> _stopped = new List<StoppedCrack>();
        private readonly Dictionary<SceneBody, Short> _short = new Dictionary<SceneBody, Short>();

        /// <summary>The cracks that stopped inside parts, the oldest first.</summary>
        public IReadOnlyList<StoppedCrack> StoppedCracks => _stopped;

        /// <summary>
        /// Where a part's cracks show, for drawing them: lines on its surface with the way out of it there, in the frame of the body each is in, and that body's
        /// place in the frame the object is drawn in. The lines of a crack that did not go on are the same list.
        /// </summary>
        public List<(IReadOnlyList<(Vec3 From, Vec3 To, Vec3 Out)> Lines, double Depth, Vec3 Position, Quat Orientation)>? CracksLocal(string objectId)
        {
            if (_stopped.Count == 0 || PoseOf(objectId) is not { } pose) return null;
            var back = pose.Orientation.Conjugate;
            var own = _stopped.Where(c => string.Equals(c.ObjectId, objectId, StringComparison.OrdinalIgnoreCase))
                .Select(c => (c.Lines, c.Depth, back.Rotate(c.Body.Position - pose.Position), (back * c.Body.Orientation).Normalized())).ToList();
            return own.Count > 0 ? own : null;
        }

        /// <summary>The objects with a crack that stopped in them.</summary>
        public IEnumerable<string> CrackedIds => _stopped.Select(c => c.ObjectId).Distinct(StringComparer.OrdinalIgnoreCase);

        /// <summary>Less than this share further is no growth: the same crack.</summary>
        private const double Further = 1e-3;

        private void TooWeak(SceneBody body, Breakable part, int group, SolidSection gave, in SolidSection.Load load, Blow? blow)
        {
            // (it was followed to where the strength was reached; its hardest, had nothing opened, comes after that)
            var most = load;
            foreach (var (on, shortest, _) in blow?.Along ?? new List<(StruckPart, double, bool)>())
                if (on.Run(shortest, toTheEnd: true) is { } o && o.Load.Split == load.Split && o.Load.Used > most.Used) (gave, most) = (o.At, o.Load);
            _short[body] = new Short(part, gave, most, _struckGroups[group].Energy);
        }

        /// <summary>The blows that parted nothing drive their cracks on, those of the bodies whose step is not lived again.</summary>
        private void DriveCracks(HashSet<SceneBody>? again)
        {
            if (_short.Count == 0) return;
            foreach (var (body, s) in _short)
                if (again?.Contains(body) != true && _breakables.TryGetValue(body, out var still) && ReferenceEquals(still, s.Part)) Drive(body, s);
            _short.Clear();
        }

        private void Drive(SceneBody body, Short blow)
        {
            var part = blow.Part;
            var at = part.Across(blow.Gave, blow.Load);
            Vec3 side;
            bool aslant = !ReferenceEquals(at, blow.Gave);
            if (!aslant)
            {
                if (at.Opens(blow.Load.Force, blow.Load.Moment) is not { } edge) return;
                side = edge;
            }
            else
            {
                // it runs along the part from the end the section that gave is nearer to
                side = (blow.Gave.Normal - at.Normal * blow.Gave.Normal.Dot(at.Normal)).Normalized();
                double c = blow.Gave.Centre.Dot(side), d = at.DepthAlong(side), high = at.EdgeAlong(side);
                if (high - c > d / 2) side = -side;
            }

            double depth = at.DepthAlong(side);

            // one that stands beside it already is the one that goes on
            var known = _stopped.Find(c => ReferenceEquals(c.Body, body) && c.Split == (blow.Load.Split && part.Material.Weak != null) && c.Aslant == aslant && Math.Abs(c.Normal.Dot(at.Normal)) > 0.998
                && Math.Abs((c.At.Centre - at.Centre).Dot(c.Normal)) < c.Near && (aslant || c.Side.Dot(side) > 0.7));
            if (known != null) (at, side, depth) = (known.At, known.Side, known.Depth);

            var weak = blow.Load.Split ? part.Material.Weak : null;
            double stiffness = weak is { Layers: false } grain ? part.Solid.Lengthwise(grain.Axis.Dot(at.Normal)).E : part.Material.Stiffness;
            double opens = part.Material.Ultimate * (weak?.Opens ?? 1), slips = part.Material.Ultimate * (weak?.Slides ?? 1), parts = at.Work(part.Material, weak != null) / at.Area;
            double from = known?.Share ?? 0, by = 1;
            var (bends, pulls, slides) = aslant ? (0, 0, slips * blow.Load.Used * (1 - from)) : at.Across(side, depth, blow.Load.Force, blow.Load.Moment);   // (what slides the plane along itself, by how near it is to giving)
            if (known == null && EdgeCrack.Net(0, bends, pulls, slides, opens, slips) is > 0 and var net) by = net / blow.Load.Used;   // (the edge's stress as its strength was judged by)
            double beyond = Beyond(body, at, side), to = Math.Min(EdgeCrack.Through - beyond, EdgeCrack.Stops(from, depth, at.Area, bends, pulls, slides, stiffness, parts, opens * by, slips * by, blow.Energy, beyond));
            if (!(to - from > Further)) return;

            var crack = new SectionCrack(side, depth, to, parts, stiffness, opens, slips, weak != null) { Beyond = beyond };
            if (known == null) _stopped.Add(known = new StoppedCrack { ObjectId = part.Item.Object.Id, Body = body, At = at, Aslant = aslant });
            Set(known, crack);
            known.Time = Scene.Time;
            foreach (var c in _stopped)
                if (!ReferenceEquals(c, known) && ReferenceEquals(c.Body, body) && SamePlane(c.At, at)) c.Crack.Beyond = Beyond(body, at, c.Side);
            Attach(body, part);
            var where = body.Position + body.Orientation.Rotate(known.Mouth);
            Scene.Report(new PhysicsEvent(Scene.Time, known.ObjectId, PhysicsEventKind.Information, EventCodes.PartCracked, $"çatladı: derinliğinin yüzde {to * 100:0} kadarı",
                FormattableString.Invariant($"cracked: {to * 100:0}% of its depth"), to, from == 0)
            {
                Data = new Dictionary<string, double> { ["x_m"] = where.X, ["y_m"] = where.Y, ["z_m"] = where.Z, ["share"] = to, ["holds"] = known.Holds, ["energy_j"] = known.Energy },
            });
        }

        private static bool SamePlane(SolidSection a, SolidSection b) => Math.Abs(a.Normal.Dot(b.Normal)) > 0.999 && Math.Abs((a.Centre - b.Centre).Dot(a.Normal)) < 0.1 * Math.Sqrt(a.Area);

        /// <summary>How much of a section's depth cracks from its other side have gone.</summary>
        private double Beyond(SceneBody body, SolidSection at, Vec3 side) =>
            _stopped.Where(c => ReferenceEquals(c.Body, body) && SamePlane(c.At, at) && c.Side.Dot(side) < -0.7).Select(c => c.Share).DefaultIfEmpty(0).Max();

        private static void Set(StoppedCrack known, SectionCrack crack)
        {
            known.Crack = crack;
            known.Holds = known.Aslant ? 1 - crack.Share : Math.Min(1, 1 / crack.Used(crack.Opens, 0, 0));
            known.Lines = known.At.EdgeWithin(crack.Side, crack.Depth * crack.Share);
        }

        /// <summary>A part's own cracks laid into its sections.</summary>
        private void Attach(SceneBody body, Breakable part)
        {
            if (_stopped.Count == 0) return;
            var own = _stopped.Where(c => ReferenceEquals(c.Body, body)).ToList();
            if (own.Count > 0) part.Crack(own);
        }

        /// <summary>A part came apart: each of its cracks goes on in the piece it is in, but the one it parted along and those cut off.</summary>
        private void CracksInPieces(SceneBody was, SolidSection at, IReadOnlyList<(SceneBody Body, Vec3 Offset, MeshModel Mesh)> pieces)
        {
            for (int i = _stopped.Count - 1; i >= 0; i--)
            {
                var c = _stopped[i];
                if (!ReferenceEquals(c.Body, was)) continue;
                _stopped.RemoveAt(i);
                if (Math.Abs(c.Normal.Dot(at.Normal)) > 0.998 && Math.Abs((c.At.Centre - at.Centre).Dot(at.Normal)) < c.Near) continue;
                double high = c.At.EdgeAlong(c.Side), low = high - c.Depth * c.Share;
                foreach (var (body, offset, mesh) in pieces)
                {
                    // a section goes on whole in one of them, what runs along the part in each as far as it is there
                    if (SolidSections.At(mesh, c.Normal, (c.At.Centre - offset).Dot(c.Normal), 1) is not { } own || !c.Aslant && !(own.Area > 0.9 * c.At.Area)) continue;
                    double top = own.EdgeAlong(c.Side) + offset.Dot(c.Side), depth = own.DepthAlong(c.Side), share = Math.Min(EdgeCrack.Through, (Math.Min(high, top) - Math.Max(low, top - depth)) / depth);
                    if (!(share > Further)) continue;
                    var kept = new StoppedCrack { ObjectId = c.ObjectId, Body = body, At = own, Time = c.Time, Aslant = c.Aslant };
                    Set(kept, new SectionCrack(c.Side, depth, share, c.Crack.Parts, c.Crack.Stiffness, c.Crack.Opens, c.Crack.Slips, c.Split) { Beyond = c.Crack.Beyond });
                    _stopped.Add(kept);
                    if (!c.Aslant) break;
                }
            }
        }
    }
}
