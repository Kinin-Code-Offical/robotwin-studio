using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Fem;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Modeling;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [canli-hasar] A bend that stays. Where a section of a ductile part begins to flow the part is a hinge: its two sides are two bodies
    /// held at one point that turn about the bend's own axis, and the metal between them carries the moment it flows at and no more
    /// (Mechanics/BendLaw.cs). What turns the hinge is spent as heat, so a blow bends a part as far as its energy goes, and a load
    /// that stays bends it until the stiffening metal carries it. Bent past what the material stretches it parts there; bent to and
    /// fro it cracks through by its strain life.
    /// <para>
    /// Limits: the part is cut across one of its principal axes; a cut that goes through it twice (a hoop, a fork) does not become a
    /// hinge; the spring back, and the bends under a tenth of a degree, are not seen; pulling and pressing alone do not flow.
    /// </para>
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>One bend of a part.</summary>
        public sealed class PartBend
        {
            public string ObjectId { get; internal set; } = string.Empty;

            /// <summary>When it began to flow (s).</summary>
            public double Time { get; internal set; }

            /// <summary>Its middle and the axis it turns about now (world).</summary>
            public Vec3 Point => Joint.WorldAnchor;

            public Vec3 Axis => Joint.WorldAxis;

            /// <summary>How far it is bent (rad, about its axis) and the farthest it has been.</summary>
            public double Angle => Joint.Angle;

            public double Most { get; internal set; }

            /// <summary>The moment that bends it further and the one that bends it back (N·m), and the strain at its outside.</summary>
            public double Holds { get; internal set; }

            public double HoldsBack { get; internal set; }

            public double Strain { get; internal set; }

            /// <summary>What bending it took so far (J).</summary>
            public double Energy { get; internal set; }

            /// <summary>It twisted about the part's length, not bent across it.</summary>
            public bool Twisted { get; internal set; }

            /// <summary>It parted there.</summary>
            public bool Parted { get; internal set; }

            internal SceneJoint Joint = null!;
            internal BendLaw Law = null!;
            internal BendState State = null!;
            internal StructuralMaterial Material = null!;
            internal StrainCycles Cycles = null!;
            internal SolidSection Section = null!;
            internal Vec3 Along;          // the part's length there, in the near side's frame
            internal double Share = 1;    // how much of the section is left for the bend beside what else goes through it
            internal double Was;
            internal double Owed;         // of the bend it had when it was found, how much it still has to take (rad)
            internal bool Told;
            internal BendSkin Skin = null!;

            internal bool Flipped;       // its far side is the one that stands still

            internal SceneBody Near => Joint.Through ?? Joint.ParentBody!;
            internal SceneBody Far => Joint.ChildBody;
        }

        /// <summary>
        /// The metal of a bend as it is drawn: the length of the part that flowed, curved as its moment bent it (<see cref="BendLaw.Spread"/>). To the solver it
        /// is one hinge between two straight sides; a bent bar has no such corner.
        /// </summary>
        internal sealed class BendSkin
        {
            public const int Steps = 24;
            private MeshModel? _mesh;
            private double _angle = double.NaN;

            /// <summary>The two halves of that length while straight (each closed, from the hinge's middle, the near side's frame), the bend's axis and the way the part runs; where the length begins and ends along it, and how much of the turn is made by each even step of it.</summary>
            public BendSkin(MeshModel near, MeshModel far, Vec3 axis, Vec3 along, double from, double to, double[] turned)
            {
                (NearHalf, FarHalf, Axis, Along, From, To, Turned) = (near, far, axis, along, from, to, turned);
            }

            public MeshModel NearHalf { get; }
            public MeshModel FarHalf { get; }
            public Vec3 Axis { get; }
            public Vec3 Along { get; }
            public double From { get; }
            public double To { get; }
            public double[] Turned { get; }

            /// <summary>The metal at an angle, the near side's frame from the hinge's middle: kept until the angle has moved a fifth of a degree.</summary>
            public MeshModel At(double angle)
            {
                if (_mesh != null && Math.Abs(angle - _angle) < 0.0035) return _mesh;
                _angle = angle;
                var m = Curved(NearHalf, angle);
                m.Append(Curved(FarHalf, angle));
                m.InWhole = NearHalf.InWhole;
                return _mesh = m;
            }

            /// <summary>One half of it at an angle.</summary>
            public MeshModel Curved(MeshModel half, double angle)
            {
                var bent = new Shape(this, angle);
                var m = new MeshModel { InWhole = half.InWhole };
                foreach (var v in half.Vertices) m.Vertices.Add(bent.Of(v));
                m.Indices.AddRange(half.Indices);
                return m;
            }

            /// <summary>[parca-gerilme] The bend at an angle: where each point of the straight part is then (from the hinge's middle, the near side's frame).</summary>
            public sealed class Shape
            {
                private readonly BendSkin _skin;
                private readonly Vec3[] _at;
                private readonly double _angle, _step;
                private readonly Vec3 _left;

                public Shape(BendSkin skin, double angle)
                {
                    (_skin, _angle) = (skin, angle);
                    int n = skin.Turned.Length - 1;
                    _step = (skin.To - skin.From) / n;
                    _at = new Vec3[n + 1];
                    for (int i = 0; i <= n; i++)
                        _at[i] = i == 0 ? skin.Along * skin.From : _at[i - 1] + Turn((skin.Turned[i - 1] + skin.Turned[i]) / 2).Rotate(skin.Along) * _step;

                    // it ends where the hinge has the far side: what is left over taken in along it
                    _left = Turn(1).Rotate(skin.Along * skin.To) - _at[n];
                }

                private Quat Turn(double share) => Quat.FromAxisAngle(_skin.Axis, _angle * share);

                public Vec3 Of(Vec3 v)
                {
                    int n = _skin.Turned.Length - 1;
                    double along = v.Dot(_skin.Along);
                    if (along <= _skin.From) return v;
                    if (along >= _skin.To) return Turn(1).Rotate(v);
                    double s = Math.Max(0, Math.Min(n, _step > 0 ? (along - _skin.From) / _step : 0));
                    return Middle(s) + TurnAt(s).Rotate(v - _skin.Along * along);
                }

                private Vec3 Middle(double s)
                {
                    int n = _skin.Turned.Length - 1, k = Math.Min(n - 1, (int)s);
                    double w = s / n;
                    return _at[k] + (_at[k + 1] - _at[k]) * (s - k) + _left * (w * w * (3 - 2 * w));
                }

                private Quat TurnAt(double s)
                {
                    int k = Math.Min(_skin.Turned.Length - 2, (int)s);
                    return Turn(_skin.Turned[k] + (_skin.Turned[k + 1] - _skin.Turned[k]) * (s - k));
                }

                /// <summary>How far along the straight part a point of the bent one is (m from the hinge).</summary>
                public double Along(Vec3 v)
                {
                    int n = _skin.Turned.Length - 1;
                    double Ahead(double s) => (v - Middle(s)).Dot(TurnAt(s).Rotate(_skin.Along));
                    if (!(_step > 0) || Ahead(0) <= 0) return v.Dot(_skin.Along);
                    if (Ahead(n) >= 0) return Turn(1).InverseRotate(v).Dot(_skin.Along);
                    double lo = 0, hi = n;
                    for (int i = 0; i < 40; i++)
                        if (Ahead((lo + hi) / 2) > 0) lo = (lo + hi) / 2;
                        else hi = (lo + hi) / 2;
                    return _skin.From + lo * _step;
                }

                /// <summary>Where that point is in the straight part (from the hinge).</summary>
                public Vec3 Back(Vec3 v, double along)
                {
                    if (along <= _skin.From) return v;
                    if (along >= _skin.To) return Turn(1).InverseRotate(v);
                    double s = (along - _skin.From) / _step;
                    return _skin.Along * along + TurnAt(s).InverseRotate(v - Middle(s));
                }
            }

            /// <summary>The part of a closed mesh between two places along a way (from a point on it), in slices fine enough to curve.</summary>
            public static MeshModel Slab(MeshModel mesh, Vec3 point, Vec3 along, double from, double to, double step)
            {
                const double mm = 1000;
                var p = PolyMesh.FromMeshModel(mesh, mm, 1e-4);
                if (!double.IsInfinity(from)) MeshCut.Bisect(p, (point + along * from) * mm, along, null, BisectMode.ClearNegative, true);
                if (!double.IsInfinity(to)) MeshCut.Bisect(p, (point + along * to) * mm, along, null, BisectMode.ClearPositive, true);
                if (step > 0)
                    for (double s = from + step; s < to - step / 2; s += step) MeshCut.Bisect(p, (point + along * s) * mm, along, null, BisectMode.Cut, false);
                return p.ToMeshModel(1 / mm);
            }
        }

        /// <summary>A bend about to begin.</summary>
        private sealed class BendPlan
        {
            public SolidSection At = null!;
            public Vec3 Axis;
            public BendLaw Law = null!;
            public double Share, Turn;   // Turn: how far the load has bent it already (rad)
            public bool Twisted;
        }

        /// <summary>The least bend that is made (rad): under it a part is as straight as it is drawn.</summary>
        private const double LeastBend = 0.002;

        private readonly List<PartBend> _bends = new List<PartBend>();

        /// <summary>[canli-hasar] The bends that stay, the oldest first.</summary>
        public IReadOnlyList<PartBend> Bends => _bends;

        /// <summary>[canli-hasar] The parts that are several bodies now: broken, or bent.</summary>
        public IReadOnlyCollection<string> PartedIds => _broken.Keys;

        /// <summary>[canli-hasar] The metal of a part's bends where it is now (world): what closes the gap between a bend's two sides.</summary>
        internal IEnumerable<(MeshModel Mesh, Vec3 Position, Quat Orientation)> SkinsOf(string objectId)
        {
            foreach (var b in _bends)
                if (!b.Parted && string.Equals(b.ObjectId, objectId, StringComparison.OrdinalIgnoreCase) ) yield return (b.Skin.At(b.Angle), b.Point, b.Near.Orientation);
        }

        /// <summary>A broken or bent object as it is drawn now (world): its pieces and the metal of its bends; null for a whole one.</summary>
        public List<(MeshModel Mesh, Vec3 Position, Quat Orientation)>? PiecesShown(string objectId) =>
            _broken.TryGetValue(objectId, out var list) ? list.Select(p => (p.Shown, p.Body.Position, p.Body.Orientation)).Concat(SkinsOf(objectId)).ToList() : null;

        /// <summary>[parca-gerilme] A part's pieces, those its bends still hold together side by side, each lot by their numbers.</summary>
        internal List<List<BrokenPiece>> PiecesHeld(string objectId)
        {
            var left = _broken.TryGetValue(objectId, out var list) ? list.OrderBy(p => p.Number).ToList() : new List<BrokenPiece>();
            var lots = new List<List<BrokenPiece>>();
            while (left.Count > 0)
            {
                var lot = new List<BrokenPiece> { left[0] };
                left.RemoveAt(0);
                for (int i = 0; i < lot.Count; i++)
                    foreach (var b in _bends)
                    {
                        if (b.Parted) continue;
                        var other = ReferenceEquals(b.Near, lot[i].Body) ? b.Far : ReferenceEquals(b.Far, lot[i].Body) ? b.Near : null;
                        int k = other == null ? -1 : left.FindIndex(p => ReferenceEquals(p.Body, other));
                        if (k < 0) continue;
                        lot.Add(left[k]);
                        left.RemoveAt(k);
                    }

                lots.Add(lot);
            }

            return lots;
        }

        /// <summary>[parca-gerilme] Whether a joint is the metal of a part's own bend.</summary>
        internal bool IsBend(SceneJoint joint) => _bends.Exists(b => ReferenceEquals(b.Joint, joint));

        /// <summary>A part's pieces as they are drawn: without the lengths its bends curve.</summary>
        private void ShowBends(string id)
        {
            foreach (var x in _broken[id])
            {
                var shown = x.Base;
                foreach (var b in _bends)
                {
                    bool near = ReferenceEquals(b.Near, x.Body);
                    if (b.Parted || !near && !ReferenceEquals(b.Far, x.Body)) continue;
                    var point = x.Body.Orientation.InverseRotate(b.Point - x.Body.Position);
                    shown = near ? BendSkin.Slab(shown, point, b.Skin.Along, double.NegativeInfinity, b.Skin.From, 0) : BendSkin.Slab(shown, point, b.Skin.Along, b.Skin.To, double.PositiveInfinity, 0);
                }

                if (!ReferenceEquals(shown, x.Base)) shown.InWhole = x.Mesh.InWhole;
                x.Shown = shown;
            }
        }

        /// <summary>A bend that parted: each side keeps its half of the curve.</summary>
        private void KeepCurve(PartBend b)
        {
            foreach (var x in _broken[b.ObjectId])
            {
                bool near = ReferenceEquals(b.Near, x.Body);
                if (!near && !ReferenceEquals(b.Far, x.Body)) continue;
                var point = x.Body.Orientation.InverseRotate(b.Point - x.Body.Position);
                var kept = near ? BendSkin.Slab(x.Base, point, b.Skin.Along, double.NegativeInfinity, b.Skin.From, 0) : BendSkin.Slab(x.Base, point, b.Skin.Along, b.Skin.To, double.PositiveInfinity, 0);
                var curve = b.Skin.Curved(near ? b.Skin.NearHalf : b.Skin.FarHalf, b.Angle);
                var back = near ? Quat.Identity : Quat.FromAxisAngle(b.Skin.Axis, -b.Angle);
                for (int i = 0; i < curve.Vertices.Count; i++) curve.Vertices[i] = back.Rotate(curve.Vertices[i]) + point;
                kept.Append(curve);
                kept.InWhole = x.Mesh.InWhole;
                x.Base = kept;
            }
        }

        /// <summary>After the bodies' step: each bend as far as it went, what it carries from here, and those that gave way.</summary>
        private void StepBends()
        {
            foreach (var b in _bends)
            {
                if (b.Parted) continue;
                if (b.Joint.Broken)
                {
                    b.Parted = true;
                    continue;
                }

                if (b.Joint.Holder is { Broken: true }) Hang(b.Joint, b.Near);   // what fixed its end let go

                if (b.Joint.Waits) (b.Joint.Waits, b.Joint.Flows) = (false, 0);   // (the blow did not turn it)
                if (b.Owed > 0 && b.Joint.Flows == 0)
                {
                    // what it bent before it was found: taken in a fiftieth of a second, not in one leap
                    double now = Math.Min(b.Owed, 0.1 * Step);
                    b.Owed -= now;
                    b.Joint.SetAngle = (double.IsNaN(b.Joint.SetAngle) ? b.Joint.Angle : b.Joint.SetAngle) + now;
                }

                // (what it holds at: the give of the joint that holds it is no flow)
                b.Energy = b.Joint.FlowWork;
                double angle = double.IsNaN(b.Joint.SetAngle) ? b.Joint.Angle : b.Joint.SetAngle, turned = angle - b.Was;
                if (turned == 0) continue;
                b.Was = angle;
                if (Math.Abs(angle) + b.Owed > b.Most) b.Most = Math.Abs(angle) + b.Owed;
                b.State.Go(angle + b.Owed);
                Hold(b);
                b.Strain = b.Law.StrainAt(Math.Abs(angle) + b.Owed) / (b.Twisted ? Math.Sqrt(3) : 1);
                b.Cycles.Add(b.Strain * Math.Sign(angle));
                var o = _items[b.ObjectId].Object;
                if (!b.Told && b.Most > Math.PI / 180)
                {
                    b.Told = true;
                    double moment = b.Holds;
                    var where = b.Point;
                    Scene.Report(new PhysicsEvent(Scene.Time, b.ObjectId, PhysicsEventKind.Information, EventCodes.PartBent,
                        b.Twisted ? $"{o.Name} burulup kalıyor: {moment:0.###} N·m'de aktı" : $"{o.Name} eğilip kalıyor: {moment:0.###} N·m'de aktı",
                        FormattableString.Invariant(b.Twisted ? (FormattableString)$"{o.Name} is twisted for good: it flowed at {moment:0.###} N·m" : $"{o.Name} is bent for good: it flowed at {moment:0.###} N·m"), moment, true)
                    {
                        Data = new Dictionary<string, double> { ["x_m"] = where.X, ["y_m"] = where.Y, ["z_m"] = where.Z },
                    });
                }

                bool worn = b.Cycles.Damage >= 1 && b.Cycles.Cycles > 1;
                if (b.Most < b.Law.LastTurn && !worn) continue;
                KeepCurve(b);
                b.Parted = b.Joint.Broken = true;
                ShowBends(b.ObjectId);
                foreach (var link in _thermalLinks.Where(l => l.Joint == b.Joint.Id).ToList()) Detach(link);
                Scene.Wake(b.Near);
                Scene.Wake(b.Far);
                _breakables.Remove(b.Near);
                _breakables.Remove(b.Far);
                Broke(b.ObjectId, b.Section, b.Point, b.Near.Orientation.Rotate(b.Along), b.Section.Of(Vec3.Zero, b.Skin.Axis * b.Holds, Strength(b.Material, 1)), b.Energy, false, worn ? b.Cycles.Cycles : 0);
            }
        }

        /// <summary>The bends a blow of this step makes flow that held through it: it was worked out as if they would.</summary>
        private List<SceneBody>? BlownBends()
        {
            List<SceneBody>? list = null;
            foreach (var b in _bends)
            {
                if (b.Parted || b.Joint.Flows != 0 || !_groups.ContainsKey(b.Near) && !_groups.ContainsKey(b.Far)) continue;
                int way = b.Joint.FlowsUnder(-b.Joint.ReactionTorque.Dot(b.Axis));
                if (way == 0) continue;
                b.Joint.AwaitBlow(way);
                (list ??= new List<SceneBody>()).Add(b.Far);
            }

            return list;
        }

        private static PartingStrength Strength(StructuralMaterial m, double warm) => new PartingStrength(m.Ultimate * warm, m.Elongation, m.E, m.FractureToughness);

        /// <summary>What the bend carries now: its law at the farthest it has been, at its warmth, less what else goes through the section.</summary>
        private void Hold(PartBend b)
        {
            double warm = Math.Max(0.01, Math.Min(1, b.Material.YieldFactor(Math.Max(PieceTemperature(b.Near), PieceTemperature(b.Far)))));
            var (forth, back) = b.State.Stands;
            (b.Holds, b.HoldsBack) = (forth * warm * b.Share, back * warm * b.Share);
            (b.Joint.YieldTorque, b.Joint.YieldBack) = (b.Holds, b.HoldsBack);
        }

        /// <summary>How long after a blow has opened a bend the same part takes no other blow for another (s): its pieces still shake between what struck it and what holds it.</summary>
        private const double Settles = 0.02;

        /// <summary>Whether a part has a bend that flows, or has only just got one.</summary>
        private bool JustBent(string objectId) =>
            _bends.Exists(b => !b.Parted && string.Equals(b.ObjectId, objectId, StringComparison.OrdinalIgnoreCase) && (b.Joint.Flows != 0 || Scene.Time - b.Time < Settles));

        /// <summary>Whether a section's flow is a bend's already there.</summary>
        private bool Bending(SceneBody body, SolidSection s)
        {
            foreach (var b in _bends)
            {
                if (b.Parted || !ReferenceEquals(b.Near, body) && !ReferenceEquals(b.Far, body)) continue;
                bool near = ReferenceEquals(b.Near, body);
                var along = body.Orientation.InverseRotate(b.Near.Orientation.Rotate(near ? b.Along : Quat.FromAxisAngle(b.Skin.Axis, b.Angle).Rotate(b.Along)));
                if (Math.Abs(along.Dot(s.Normal)) < 0.9) continue;
                double away = (s.Centre - body.Orientation.InverseRotate(b.Point - body.Position)).Dot(along);
                var (before, after) = b.Law.Reach;
                if (b.Flipped) (before, after) = (after, before);
                double thin = 2 * SolidSections.Thin(b.Section);
                if (near ? -away < before + thin : away < after + thin) return true;
            }

            return false;
        }

        /// <summary>
        /// The bend these loads (the body's frame) make: at the section that flows most, about the axis it flows about. Null when no section flows
        /// enough to be seen, or what goes through it is a pull or a slide more than a moment (<paramref name="bends"/> false then). Under a blow it is the
        /// section the blow makes flow (<paramref name="blown"/>): a rigid part's balance has the moment of the blow's push, not where the part gives way to it.
        /// </summary>
        private BendPlan? BendOf(SceneBody body, Breakable part, List<(Vec3 Point, Vec3 Force, Vec3 Torque)> loads, SolidSection? blown, out bool bends)
        {
            bends = false;
            var gravity = body.Orientation.InverseRotate(Scene.Gravity);
            var (moves, spinning) = Moving(body, loads, gravity);
            var spin = body.Orientation.InverseRotate(body.AngularVelocity);
            (Vec3 Force, Vec3 Moment) Through(SolidSection s) => SolidSections.Through(s, loads, moves, spin, spinning, gravity);
            var flow = new PartingStrength(part.Solid.Yield * part.Soft, part.Solid.Elongation, part.Solid.E, part.Solid.FractureToughness);
            SolidSection? at = null;
            SolidSection.Load worst = default;
            var sections = part.SectionsUnder(loads).ToList();
            if (blown != null) sections.Add(blown);
            foreach (var s in sections)
            {
                var (f, m) = Through(s);
                var load = s.Of(f, m, flow);
                if (blown != null ? !ReferenceEquals(s, blown) || Bending(body, s) : load.Used <= worst.Used) continue;
                (at, worst) = (s, load);
            }

            if (blown != null) System.IO.File.AppendAllText("C:/Users/teknik/AppData/Local/Temp/claude/ad3324c807e712e2/d62318a5-edd7-44a9-8922-f8da8fb2570c/scratchpad/b.txt", $"{Scene.Time} at {blown.Centre} n {blown.Normal} area {blown.Area * 1e6} at? {at != null} used {worst.Used} M {worst.Moment} loads {string.Join(" ", loads.Select(l => $"{l.Point}:{l.Force}:{l.Torque}"))}\n");
            if (at == null || worst.Used < 0.5 || !(worst.Moment.LengthSquared > 0)) return null;
            double twist = worst.Moment.Dot(at.Normal);
            var across = worst.Moment - at.Normal * twist;
            bool twisted = Math.Abs(twist) * Math.Sqrt(3) / 2 > across.Length;
            var about = twisted ? at.Normal * Math.Sign(twist) : across.Normalized();
            double moment = worst.Moment.Dot(about);
            var (here, turns) = at.YieldAbout(about, twisted, part.Solid);
            double share = moment / (here.Full * part.Soft) / worst.Used;   // the moment's part of what the section carries
            double cold = moment / share / part.Soft;                     // what it would be to a cold section of which it is all
            bends = share > 0.7;
            if (blown != null) System.IO.File.AppendAllText("C:/Users/teknik/AppData/Local/Temp/claude/ad3324c807e712e2/d62318a5-edd7-44a9-8922-f8da8fb2570c/scratchpad/b.txt", $"   share {share} cold {cold} first {here.First} full {here.Full}\n");
            if (!bends || cold <= here.First || blown == null && Bending(body, at)) return null;   // (what flows next to a bend is that bend's own)

            // a side shorter than the metal is deep there does not turn on it, but for one that something still holds
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity, place = at.Centre.Dot(at.Normal), deep = 2 * part.Solid.Yield / part.Solid.E * here.Rigidity / here.First;
            foreach (var v in part.Mesh.Vertices) (lo, hi) = (Math.Min(lo, v.Dot(at.Normal)), Math.Max(hi, v.Dot(at.Normal)));
            double fixedAt = FixedEnd(body) is { } holder ? HeldAt(holder, body).Dot(at.Normal) : double.NaN;
            if (place - lo < deep && !(fixedAt <= place) || hi - place < deep && !(fixedAt >= place)) return null;

            // the moment along the part as it falls away from there
            var along = new List<(double, double, SectionYield)>();
            foreach (var s in sections.Where(s => s.Normal.Dot(at.Normal) > 0.999).OrderBy(s => s.Centre.Dot(at.Normal)))
            {
                if (along.Count > 0 && s.Centre.Dot(at.Normal) - along[along.Count - 1].Item1 < 1e-9) continue;
                along.Add((s.Centre.Dot(at.Normal), ReferenceEquals(s, at) ? 1 : Math.Max(0, Through(s).Moment.Dot(about) / moment), s.YieldAbout(about, twisted, part.Solid).Yield));
            }

            if (along.Count < 2) return null;
            int hinge = Enumerable.Range(0, along.Count).OrderBy(i => Math.Abs(along[i].Item1 - at.Centre.Dot(at.Normal))).First();

            // on to the part's ends, as it went there: a clamped bar flows most between its first section and its clamp
            (double, double, SectionYield) On((double At, double Share, SectionYield Yield) end, (double At, double Share, SectionYield Yield) inner, double to) =>
                (to, Math.Max(0, end.Share + (end.Share - inner.Share) * (to - end.At) / (end.At - inner.At)), end.Yield);
            along.Insert(0, On(along[0], along[1], lo));
            along.Add(On(along[along.Count - 1], along[along.Count - 2], hi));
            var law = new BendLaw(along, hinge + 1, part.Solid);
            double turn = law.TurnAt(Math.Min(law.LastMoment, cold));
            return turn < LeastBend ? null : new BendPlan { At = at, Axis = turns, Law = law, Share = Math.Min(1, share), Twisted = twisted, Turn = turn };
        }

        /// <summary>The joint that fixes a body to something that stands still (or to the world); null when none does.</summary>
        private SceneJoint? FixedEnd(SceneBody body) => Scene.Joints.Find(j => j.Kind == JointKind.Fixed && j.Enabled && !j.Broken
            && (ReferenceEquals(j.ChildBody, body) && j.ParentBody is not { IsStatic: false } || ReferenceEquals(j.ParentBody, body) && j.ChildBody.IsStatic));

        /// <summary>A bend's hinge on this piece, or on what stands still behind it.</summary>
        private void Hang(SceneJoint joint, SceneBody piece)
        {
            if (FixedEnd(piece) is not { } holder) joint.HangOn(piece, null, null);
            else joint.HangOn(ReferenceEquals(holder.ChildBody, piece) ? holder.ParentBody : holder.ChildBody, piece, holder);
        }

        /// <summary>The part in two at the section that flows, held together there by the metal that bends.</summary>
        private void Bend(SceneBody body, Breakable part, BendPlan plan, bool blow)
        {

            // the length that curves, no farther than the part goes and not into another bend's
            var (from, to, turned) = plan.Law.Spread(BendSkin.Steps);
            foreach (var other in _bends)
            {
                if (other.Parted || !ReferenceEquals(other.Near, body) && !ReferenceEquals(other.Far, body)) continue;
                double away = (body.Orientation.InverseRotate(other.Point - body.Position) - plan.At.Centre).Dot(plan.At.Normal), its = ReferenceEquals(other.Near, body) ? -other.Skin.From : other.Skin.To;
                if (away > 0) to = Math.Min(to, Math.Max(0, away - its));
                else from = Math.Max(from, Math.Min(0, away + its));
            }

            var where = body.Position + body.Orientation.Rotate(plan.At.Centre);
            var axis = body.Orientation.Rotate(plan.Axis);
            string id = part.Item.Object.Id;
            if (Part(body, part, plan.At, default, 0, false, true) is not var (near, far)) return;
            bool flipped = FixedEnd(near) == null && FixedEnd(far) != null;   // the side that stands still is the one the other turns on
            if (flipped)
            {
                (near, far, axis) = (far, near, -axis);
                (from, to) = (-to, -from);
                turned = Enumerable.Reverse(turned).Select(t => 1 - t).ToArray();
            }

            var joint = Scene.AddJoint(JointKind.Hinge, near, far, where, axis, id + ":bükülme" + (_bends.Count + 1));
            Hang(joint, near);
            var bend = new PartBend
            {
                ObjectId = id, Time = Scene.Time, Joint = joint, Law = plan.Law, Material = part.Solid, Section = plan.At, Along = plan.At.Normal * (flipped ? -1 : 1), Flipped = flipped, Share = plan.Share, Twisted = plan.Twisted,
                Cycles = new StrainCycles(part.Solid), Skin = Curve(near, far),
            };
            if (blow) joint.AwaitBlow(1);   // it comes again, on metal that flows
            else bend.Most = bend.Owed = plan.Turn;
            bend.State = new BendState(plan.Law, bend.Owed);
            Hold(bend);
            _bends.Add(bend);
            ShowBends(id);

            BendSkin Curve(SceneBody on, SceneBody off)
            {
                var along = plan.At.Normal * (flipped ? -1 : 1);
                double step = (to - from) / BendSkin.Steps;
                MeshModel Half(SceneBody side, double a, double b)
                {
                    var piece = _broken[id].First(x => ReferenceEquals(x.Body, side)).Mesh;
                    var point = side.Orientation.InverseRotate(where - side.Position);
                    var half = BendSkin.Slab(piece, point, along, a, b, step);
                    for (int i = 0; i < half.Vertices.Count; i++) half.Vertices[i] -= point;
                    half.InWhole = piece.InWhole is { } w ? w + point : (Vec3?)null;
                    return half;
                }

                return new BendSkin(Half(on, from, 0), Half(off, 0, to), flipped ? -plan.Axis : plan.Axis, along, from, to, turned);
            }

            // a side shorter than it is deep is no beam: what goes through it goes round its sections (Saint-Venant)
            double deep = 2 * Math.Max(plan.At.Outline.Max(x => Math.Abs(x.U)), plan.At.Outline.Max(x => Math.Abs(x.V)));
            foreach (var piece in _broken[id])
            {
                if (!ReferenceEquals(piece.Body, near) && !ReferenceEquals(piece.Body, far)) continue;
                double first = double.PositiveInfinity, last = double.NegativeInfinity;
                foreach (var v in piece.Mesh.Vertices) (first, last) = (Math.Min(first, v.Dot(plan.At.Normal)), Math.Max(last, v.Dot(plan.At.Normal)));
                if (last - first < deep) _breakables[piece.Body] = null;
            }

            if (!_thermalByBody.TryGetValue(near, out var a) || !_thermalByBody.TryGetValue(far, out var b)) return;

            // heat goes through the metal as it did
            double Deep(ThermalNode n, SceneBody x, int cell)
            {
                var from = n.Field is { } f && cell >= 0 ? f.Grid.Centre(cell) : Vec3.Zero;
                return Math.Abs((x.Orientation.InverseRotate(where - x.Position) - from).Dot(plan.At.Normal));
            }

            int ca = CellOf(a, near, where), cb = CellOf(b, far, where);
            double across = Math.Max(1e-4, Deep(a, near, ca) + Deep(b, far, cb));
            var link = new ThermalLink { A = a, B = b, G = part.Solid.Conductivity * plan.At.Area / across, Joint = joint.Id, CellA = ca, CellB = cb };
            _thermalLinks.Add(link);
            Attach(a, link, true);
            Attach(b, link, false);
        }
    }
}
