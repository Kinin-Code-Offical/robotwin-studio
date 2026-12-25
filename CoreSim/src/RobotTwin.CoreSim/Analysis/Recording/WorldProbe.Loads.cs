using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [analysis] The full load set of the parts whose stress is solved: every contact, joint, weld and rope on the part, in
    /// its body frame, with its weight and how it is accelerating. [fem-yukler] A part's loads are read at every step, and the
    /// hardest moment between two samples is kept beside them: a knock lasts a millisecond, a sample comes every five.
    /// </summary>
    public sealed partial class WorldProbe
    {
        /// <summary>How much harder than both samples round it a moment between them has to be to be kept.</summary>
        private const double HarderThanSamples = 1.1;

        private readonly Dictionary<string, LoadSample> _hardest = new Dictionary<string, LoadSample>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ContactSample> _loadContacts = new List<ContactSample>();
        private readonly List<BodyLoad> _loads = new List<BodyLoad>();

        /// <summary>[hf-render] How far two contact points may stand off one plane to be one face's (m).</summary>
        private const double SamePlane = 5e-4;

        private readonly List<BodyLoad> _touches = new List<BodyLoad>();
        private double _contactsAt = double.NaN;

        /// <summary>
        /// The last step's contacts, each with its force averaged over the step as the joints' and the acceleration are (the
        /// last substep's alone were off by the whole of a knock), and, of the bodies asleep, their contacts as last solved.
        /// </summary>
        private void TakeContacts(PhysicsScene scene)
        {
            if (scene.Time == _contactsAt) return;   // this step's, taken already
            _contactsAt = scene.Time;
            _loadContacts.Clear();
            if (_runner.Physics is { } physics && ReferenceEquals(physics.Scene, scene)) physics.LastStepContacts(_loadContacts);
            else scene.CopyStepContacts(_loadContacts);
            FindBlows(scene);   // [darbe-yuku] WorldProbe.Blows.cs
        }

        /// <summary>After each step: the loads on each part where they are harder than at any step since the last sample.</summary>
        private void WatchLoads(double t)
        {
            if (_channelsOnly || _loadBodies.Count == 0 || !(_runner.Physics?.Scene is { } scene)) return;
            TakeContacts(scene);
            foreach (string id in _loadBodies)
            {
                if (_runner.Physics!.PiecesOf(id) != null)
                {
                    // [parca-gerilme] (in pieces, no more the part whose stress is asked)
                    foreach (var lot in _runner.Physics.PiecesHeld(id))
                    {
                        if (IsStruck(scene, lot)) continue;
                        var all = LoadsOnHeld(scene, lot, t);
                        if (!_hardestHeld.TryGetValue(KeyOf(id, lot), out var top) || Sum(all) > Sum(top)) _hardestHeld[KeyOf(id, lot)] = all;
                    }

                    continue;
                }

                if (!(scene.FindBody(id) is { } body)) continue;
                Watch(id, LoadsOnPart(scene, id, body, t));
            }

            void Watch(string of, LoadSample now)
            {
                if (!_hardest.TryGetValue(of, out var most) || now.Magnitude > most.Magnitude) _hardest[of] = now;
            }
        }

        /// <summary>Contacts and joint reactions on each stress part, in its body frame.</summary>
        private void RecordLoads(PhysicsScene scene, double t)
        {
            if (_loadBodies.Count == 0) return;
            TakeContacts(scene);
            foreach (string id in _loadBodies)
            {
                if (_runner.Physics?.PiecesOf(id) != null)
                {
                    // [parca-gerilme] each piece's own loads from the moment it is one, and those of what its bends hold together
                    foreach (var lot in _runner.Physics.PiecesHeld(id))
                    {
                        if (IsStruck(scene, lot)) continue;
                        string key = KeyOf(id, lot);
                        if (!_result.PieceLoads.TryGetValue(key, out var kept)) _result.PieceLoads[key] = kept = new PieceRecord { ObjectId = id, Pieces = lot.Select(x => (x.Number, x.Mesh)).ToArray(), Mass = lot.Sum(x => x.Body.Mass), Weak = _runner.Physics.WeakPlanesOf(id) };
                        var all = LoadsOnHeld(scene, lot, t);
                        if (_hardestHeld.TryGetValue(key, out var top) && kept.Loads.Count > 0 && top[0].Time > kept.Loads[kept.Loads.Count - 1][0].Time + 1e-9 && top[0].Time < t - 1e-9 &&
                            Sum(top) > HarderThanSamples * Math.Max(Sum(all), Sum(kept.Loads[kept.Loads.Count - 1]))) kept.Loads.Add(top);
                        _hardestHeld.Remove(key);
                        kept.Loads.Add(all);
                    }

                    continue;
                }

                var body = scene.FindBody(id);
                if (body == null) continue;
                if (!_result.Loads.TryGetValue(id, out var list)) _result.Loads[id] = list = new List<LoadSample>();
                Keep(id, list, LoadsOnPart(scene, id, body, t));
            }

            void Keep(string of, List<LoadSample> list, LoadSample now)
            {
                if (_hardest.TryGetValue(of, out var most) && list.Count > 0 && most.Time > list[list.Count - 1].Time + 1e-9 && most.Time < t - 1e-9 &&
                    most.Magnitude > HarderThanSamples * Math.Max(now.Magnitude, list[list.Count - 1].Magnitude)) list.Add(most);
                _hardest.Remove(of);
                list.Add(now);
            }
        }

        private readonly Dictionary<string, LoadSample[]> _hardestHeld = new Dictionary<string, LoadSample[]>(StringComparer.Ordinal);

        private static string KeyOf(string id, List<WorldPhysics.BrokenPiece> lot) => id + "#" + string.Join("+", lot.Select(x => x.Number));

        /// <summary>[darbe-kuyrugu] Until when the last blow on a piece lasts (the scene's time).</summary>
        private readonly Dictionary<SceneBody, double> _struckTill = new Dictionary<SceneBody, double>();

        /// <summary>
        /// Whether something strikes the pieces in this step, or a blow that began before it still goes on [darbe-kuyrugu]: what a blow does to them is not worked out (a whole
        /// part's is, WorldProbe.Blows.cs), and its push held still would be a thousand times their strength. A 4 kg cylinder that came down on 6 g of glass at 16 mm/s pressed it
        /// for 1.2 ms, twelve of the render's steps, and all but the first of them were read as 170 N the glass carries.
        /// </summary>
        private bool IsStruck(PhysicsScene scene, List<WorldPhysics.BrokenPiece> lot)
        {
            double began = scene.Time - scene.StepTime, till = double.NegativeInfinity;
            foreach (var c in _loadContacts)
                if (lot.Exists(x => ReferenceEquals(x.Body, c.A) || ReferenceEquals(x.Body, c.B)) && MetAt(scene, c) is { Force: > 0 } met)
                    till = Math.Max(till, began + (double.IsNaN(c.When) ? 0 : c.When) + met.Time);
            foreach (var x in lot)
                if (IsPassedOn(scene, x.Body) && BlowOn(x.Body) is { } blow) till = Math.Max(till, began + blow.From + blow.Time);
            bool struck = !double.IsNegativeInfinity(till);
            foreach (var x in lot)
            {
                if (_struckTill.TryGetValue(x.Body, out double last)) struck |= began < last - 1e-12;
                if (till > last) _struckTill[x.Body] = till;
            }

            return struck;
        }

        private static double Sum(LoadSample[] all) => all.Sum(x => x.Magnitude);

        private LoadSample[] LoadsOnHeld(PhysicsScene scene, List<WorldPhysics.BrokenPiece> lot, double t) => lot.Select(x => LoadsOn(scene, x.Body, t, true)).ToArray();

        private readonly HashSet<SceneBody> _oneOf = new HashSet<SceneBody>();   // [kabuk-gerilme] the bodies of the part whose loads are read

        /// <summary>
        /// [kabuk-gerilme] The loads on a part; on a box shell, which is a floor and four walls to the engine, those on all five in the floor's frame, without
        /// what its own corners pass.
        /// </summary>
        private LoadSample LoadsOnPart(PhysicsScene scene, string id, SceneBody body, double t)
        {
            var walls = _runner.Physics?.WallsOf(id);
            if (walls == null || walls.Count == 0) return LoadsOn(scene, body, t);
            _oneOf.Add(body);
            foreach (var w in walls) _oneOf.Add(w);
            var all = LoadsOn(scene, body, t);
            foreach (var w in walls)
                all.Include(LoadsOn(scene, w, t), (body.Orientation.Conjugate * w.Orientation).Normalized(), body.Orientation.InverseRotate(w.Position - body.Position));
            _oneOf.Clear();
            all.Joined.Clear();   // (there its floor and its walls are parts of their own)
            if (body.IsStatic) return all;

            // its motion about the middle of all five: the engine's, and what a blow adds at its peak
            Vec3 Place(SceneBody b) => body.Orientation.InverseRotate(b.Position - body.Position);
            var middle = walls.Aggregate(Vec3.Zero, (sum, w) => sum + Place(w) * w.Mass) / all.Mass;
            if (!all.Struck)
            {
                all.Acceleration += all.AngularAcceleration.Cross(middle) + all.Omega.Cross(all.Omega.Cross(middle));
                return all;
            }

            Vec3 push = Vec3.Zero, turn = Vec3.Zero;
            foreach (var (p, f, _) in all.Loads) (push, turn) = (push + f, turn + (p - middle).Cross(f));
            var inertia = Mat3.Zero;
            foreach (var b in walls.Append(body))
            {
                var r = Mat3.FromQuat((body.Orientation.Conjugate * b.Orientation).Normalized());
                var from = Place(b) - middle;
                inertia += r * Mat3.RotatedDiagonal(b.PrincipalAxes, b.Inertia) * r.Transpose() + (Mat3.Identity * from.LengthSquared - Mat3.Outer(from, from)) * b.Mass;
            }

            all.Acceleration = push / all.Mass + all.Gravity;
            all.AngularAcceleration = inertia.Inverse() * (turn - all.Omega.Cross(inertia * all.Omega));
            return all;
        }

        /// <summary>Two faces this much nearer (m) than another are the ones that meet.</summary>
        private const double SameGap = 2e-4;

        private readonly List<(Vec3 At, double Share)> _meets = new List<(Vec3, double)>();

        /// <summary>
        /// [kabuk-gerilme] Where a part fixed to a box shell holds on to it: a lid by the rims of all four walls, a board by the floor or the wall it is on. To the
        /// engine it is fixed to the shell's floor, and its load went into the floor's middle, and into the lid's. The places (world) and each one's share of them all; none where it
        /// is as <see cref="BodyLoads.Meeting"/> has it.
        /// </summary>
        private void FindMeets(SceneBody body, in BodyLoad l)
        {
            _meets.Clear();
            if (l.Joint?.Kind != JointKind.Fixed || l.By is not { } other || _runner.Physics is not { } physics) return;
            var its = physics.WallsOf(other.Id);
            if (_oneOf.Count == 0 && its.Count == 0) return;
            double least = double.PositiveInfinity;
            void Look(SceneBody a, SceneBody b)
            {
                var (gap, at, area) = BodyLoads.Facing(a, b);
                if (double.IsInfinity(gap) || gap > least + SameGap) return;
                if (gap < least - SameGap) _meets.Clear();
                least = Math.Min(least, gap);
                _meets.Add((a.ToWorld(at), area));
            }

            void Round(SceneBody a)
            {
                Look(a, other);
                foreach (var w in its) Look(a, w);
            }

            if (_oneOf.Count == 0) Round(body);
            foreach (var a in _oneOf) Round(a);
            double all = _meets.Sum(m => m.Share);
            if (!(all > 0)) _meets.Clear();
            for (int k = 0; k < _meets.Count; k++) _meets[k] = (_meets[k].At, _meets[k].Share / all);
        }

        /// <summary>A force and a couple at a place as forces at <see cref="_meets"/> that come to the same, the least of them: a place's share of the force, and the couple by how far each is from their middle.</summary>
        private (Vec3 Force, Vec3 Torque)[] Shared(Vec3 at, Vec3 force, Vec3 torque)
        {
            var middle = _meets.Aggregate(Vec3.Zero, (sum, m) => sum + m.At * m.Share);
            torque += (at - middle).Cross(force);
            var spread = Mat3.Zero;
            foreach (var (p, share) in _meets) spread += (Mat3.Identity * (p - middle).LengthSquared - Mat3.Outer(p - middle, p - middle)) * share;
            double size = (spread.M00 + spread.M11 + spread.M22) / 2;
            var by = size > 1e-10 ? (spread + Mat3.Identity * (1e-9 * size)).Inverse() * torque : Vec3.Zero;   // (two places turn nothing about the line through them)
            var all = _meets.Select(m => (Force: (force + by.Cross(m.At - middle)) * m.Share, Torque: Vec3.Zero)).ToArray();
            var left = torque;
            for (int k = 0; k < all.Length; k++) left -= (_meets[k].At - middle).Cross(all[k].Force);
            if (left.Length > 1e-6 * torque.Length)
                for (int k = 0; k < all.Length; k++) all[k].Torque = left * _meets[k].Share;
            return all;
        }

        private LoadSample LoadsOn(PhysicsScene scene, SceneBody body, double t, bool piece = false)
        {
            var q = body.Orientation;
            var x = body.Position;
            Vec3 Local(Vec3 p) => q.InverseRotate(p - x);
            Vec3 Dir(Vec3 f) => q.InverseRotate(f);
            BodyChannels? motion = null;
            foreach (var b in _bodies)
                if (ReferenceEquals(b.Body, body)) motion = b;
            bool moved = motion != null && motion.SliceDt > 0;
            var ls = new LoadSample
            {
                Time = t,
                Mass = body.IsStatic ? 0 : body.Mass,
                Fixed = body.IsStatic,
                Gravity = Dir(scene.Gravity),
                Omega = Dir(body.AngularVelocity),
                Acceleration = moved ? Dir((motion!.CurV - motion.PrevV) / motion.SliceDt) : Vec3.Zero,
                AngularAcceleration = moved ? Dir((motion!.CurW - motion.PrevW) / motion.SliceDt) : Vec3.Zero
            };
            // [parca-gerilme] a piece has no channel of its own: over its last step, as its loads are
            if (piece && !body.IsStatic) (ls.Acceleration, ls.AngularAcceleration) = (Dir(body.StepAcceleration), Dir(body.StepSpinChange));
            // A couple as two opposite forces ±T×n/(2a) a lever 2a apart (a = 5 mm) about its place; a blow's is told beside it.
            void Couple(Vec3 at, Vec3 torque, byte kind, int of, LoadSample.Blow blow)
            {
                double tm = torque.Length;
                if (!(tm > 1e-9)) return;
                var n = torque / tm;
                var perp = n.AnyPerpendicular().Normalized();
                const double arm = 0.005;
                var force = n.Cross(perp) * (tm / (2 * arm));
                double now = blow.Time > 0 ? LoadSample.Pulse(ls.BlowAt - blow.From, blow.Time) : 1;
                LoadSample.Blow Of(Vec3 f) => blow.Time > 0 ? new LoadSample.Blow(f, blow.Time, blow.From, 0, 0, blow.By, blow.At) : default;
                Add(Local(at + perp * arm), Dir(force) * now, kind, -of, Of(Dir(force)));
                Add(Local(at - perp * arm), Dir(-force) * now, kind, -of, Of(Dir(-force)));
            }

            bool struck = false;
            void Add(Vec3 at, Vec3 force, byte kind, int of, LoadSample.Blow blow)
            {
                ls.Loads.Add((at, force, kind));
                ls.TouchOf.Add((short)of);
                if (struck) ls.Blows.Add(blow);
            }

            // [hf-render] the touch a contact is a place of: the same body's, on the same plane; a push or a rope is one of its own
            _touches.Clear();
            int TouchOf(in BodyLoad l)
            {
                for (int k = 0; k < _touches.Count && l.Source == LoadSource.Contact; k++)
                    if (_touches[k].Source == LoadSource.Contact && ReferenceEquals(_touches[k].By, l.By) && _touches[k].Normal.Dot(l.Normal) > 0.999 &&
                        Math.Abs((l.Point - _touches[k].Point).Dot(l.Normal)) < SamePlane) return k + 1;
                _touches.Add(l);
                ls.Touches.Add(Dir(l.Normal));
                return _touches.Count;
            }

            _loads.Clear();
            BodyLoads.On(scene, body, _loadContacts, _loads);
            if (piece)
            {
                _loads.RemoveAll(l => l.Joint != null && _runner.Physics!.IsBend(l.Joint));   // what a part's own metal passes within it
                KeepCalm(body);
            }

            if (_oneOf.Count > 0) _loads.RemoveAll(l => l.Joint != null && l.By != null && _oneOf.Contains(l.By));   // [kabuk-gerilme]
            int its = _loads.Count;
            struck = !piece && Part(scene, body);
            if (struck)
            {
                ls.Joined.AddRange(_joinedOf);
                // [darbe-yuku] at the moment they are largest, and the part's motion the one these loads give it then
                double most = -1;
                foreach (var s in _struck)
                {
                    if (!(s.Time > 0)) continue;
                    double all = 0, at = s.From + s.Time / 2;
                    foreach (var o in _struck) all += (o.Force + o.BlowForce * LoadSample.Pulse(at - o.From, o.Time)).Length;
                    if (all > most) (most, ls.BlowAt) = (all, at);
                }

                Vec3 more = Vec3.Zero, turn = Vec3.Zero;
                for (int i = 0; i < _loads.Count; i++)
                {
                    double now = LoadSample.Pulse(ls.BlowAt - _struck[i].From, _struck[i].Time);
                    Vec3 f = _struck[i].Force + _struck[i].BlowForce * now, m = _struck[i].Torque + _struck[i].BlowTorque * now;
                    if (i < its) (f, m) = (f - _loads[i].Force, m - _loads[i].Torque);   // one still going from an earlier step is none of this one's motion
                    more += f;
                    turn += (_loads[i].Point - x).Cross(f) + m;
                }

                if (!body.IsStatic) ls.Acceleration += Dir(more) / body.Mass;
                if (!body.IsStatic) ls.AngularAcceleration += Mat3.RotatedDiagonal(body.PrincipalAxes, body.Inertia).Inverse() * Dir(turn);
            }

            for (int i = 0; i < _loads.Count; i++)
            {
                var l = _loads[i];
                if (l.Source == LoadSource.Applied && l.Torque.LengthSquared == 0 && (l.Point - body.Position).LengthSquared < 1e-18) continue;   // [yuk-cizelgesi] all through the part, as its weight
                // [yuz-surtunme] a face's friction acts over it, not at its corners: its couple beside its force
                byte kind = l.Source is LoadSource.Contact or LoadSource.Applied ? LoadSample.KindContact : l.Source is LoadSource.Joint or LoadSource.Coupling ? LoadSample.KindJoint : LoadSample.KindRope;
                int of = kind == LoadSample.KindJoint ? 0 : TouchOf(l);
                byte turns = kind == LoadSample.KindJoint ? LoadSample.KindJointTorque : kind;
                if (kind == LoadSample.KindJoint) FindMeets(body, l);
                if (kind == LoadSample.KindJoint && _meets.Count > 0)
                {
                    var s = struck ? _struck[i] : new Struck { Force = l.Force, Torque = l.Torque };
                    var still = Shared(l.Point, s.Force, s.Torque);
                    var more = Shared(l.Point, s.BlowForce, s.BlowTorque);
                    double now = LoadSample.Pulse(ls.BlowAt - s.From, s.Time);
                    for (int k = 0; k < still.Length; k++)
                    {
                        var at = _meets[k].At;
                        var knock = new LoadSample.Blow(Dir(more[k].Force), s.Time, s.From, s.Speed, s.Mass, s.By, s.At);
                        Add(Local(at), Dir(still[k].Force + more[k].Force * now), kind, of, knock);
                        Couple(at, still[k].Torque, turns, of, default);
                        if (s.Time > 0) Couple(at, more[k].Torque, turns, of, knock);
                    }

                    continue;
                }

                if (!struck)
                {
                    Add(Local(l.Point), Dir(l.Force), kind, of, default);
                    Couple(l.Point, l.Torque, turns, of, default);
                    continue;
                }

                var b = _struck[i];
                var blow = new LoadSample.Blow(Dir(b.BlowForce), b.Time, b.From, b.Speed, b.Mass, b.By, b.At);
                Add(Local(l.Point), Dir(b.Force + b.BlowForce * LoadSample.Pulse(ls.BlowAt - b.From, b.Time)), kind, of, blow);
                Couple(l.Point, b.Torque, turns, of, default);
                if (b.Time > 0) Couple(l.Point, b.BlowTorque, turns, of, blow);
            }

            return ls;
        }
    }
}
