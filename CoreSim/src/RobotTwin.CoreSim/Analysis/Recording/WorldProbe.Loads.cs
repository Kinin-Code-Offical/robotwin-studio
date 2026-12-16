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
        private void WatchLoads()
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
                        var all = LoadsOnHeld(scene, lot, _runner.Time);
                        if (!_hardestHeld.TryGetValue(KeyOf(id, lot), out var top) || Sum(all) > Sum(top)) _hardestHeld[KeyOf(id, lot)] = all;
                    }

                    continue;
                }

                if (!(scene.FindBody(id) is { } body)) continue;
                Watch(id, LoadsOn(scene, body, _runner.Time));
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
                        if (!_result.PieceLoads.TryGetValue(key, out var kept)) _result.PieceLoads[key] = kept = new PieceRecord { ObjectId = id, Pieces = lot.Select(x => (x.Number, x.Mesh)).ToArray(), Mass = lot.Sum(x => x.Body.Mass) };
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
                Keep(id, list, LoadsOn(scene, body, t));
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

        /// <summary>Whether something strikes the pieces in this step: what a blow does to them is not worked out (a whole part's is, WorldProbe.Blows.cs), and its push held still would be a thousand times their strength.</summary>
        private bool IsStruck(PhysicsScene scene, List<WorldPhysics.BrokenPiece> lot)
        {
            foreach (var c in _loadContacts)
                if (lot.Exists(x => ReferenceEquals(x.Body, c.A) || ReferenceEquals(x.Body, c.B)) && MetAt(scene, c).Force > 0) return true;
            return false;
        }

        private static double Sum(LoadSample[] all) => all.Sum(x => x.Magnitude);

        private LoadSample[] LoadsOnHeld(PhysicsScene scene, List<WorldPhysics.BrokenPiece> lot, double t) => lot.Select(x => LoadsOn(scene, x.Body, t, true)).ToArray();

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
            if (piece) _loads.RemoveAll(l => l.Joint != null && _runner.Physics!.IsBend(l.Joint));   // what a part's own metal passes within it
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
                byte kind = l.Source is LoadSource.Contact or LoadSource.Applied ? LoadSample.KindContact : l.Source == LoadSource.Joint ? LoadSample.KindJoint : LoadSample.KindRope;
                int of = kind == LoadSample.KindJoint ? 0 : TouchOf(l);
                byte turns = kind == LoadSample.KindJoint ? LoadSample.KindJointTorque : kind;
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
