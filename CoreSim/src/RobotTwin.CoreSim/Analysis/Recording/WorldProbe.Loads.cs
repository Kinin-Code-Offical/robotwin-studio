using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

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

        /// <summary>
        /// The last step's contacts, each with its force averaged over the step as the joints' and the acceleration are (the
        /// last substep's alone were off by the whole of a knock), and, of the bodies asleep, their contacts as last solved.
        /// </summary>
        private void TakeContacts(PhysicsScene scene)
        {
            _loadContacts.Clear();
            if (_runner.Physics is { } physics && ReferenceEquals(physics.Scene, scene)) physics.LastStepContacts(_loadContacts);
            else scene.CopyStepContacts(_loadContacts);
        }

        /// <summary>After each step: the loads on each part where they are harder than at any step since the last sample.</summary>
        private void WatchLoads()
        {
            if (_channelsOnly || _loadBodies.Count == 0 || !(_runner.Physics?.Scene is { } scene)) return;
            TakeContacts(scene);
            foreach (string id in _loadBodies)
            {
                if (!(scene.FindBody(id) is { } body) || _runner.Physics!.PiecesOf(id) != null) continue;   // [canli-kirilma] in pieces: no more the part whose stress is asked
                var now = LoadsOn(scene, body, _runner.Time);
                if (!_hardest.TryGetValue(id, out var most) || now.Magnitude > most.Magnitude) _hardest[id] = now;
            }
        }

        /// <summary>Contacts and joint reactions on each stress part, in its body frame.</summary>
        private void RecordLoads(PhysicsScene scene, double t)
        {
            if (_loadBodies.Count == 0) return;
            TakeContacts(scene);
            foreach (string id in _loadBodies)
            {
                var body = scene.FindBody(id);
                if (body == null || _runner.Physics?.PiecesOf(id) != null) continue;
                var now = LoadsOn(scene, body, t);
                if (!_result.Loads.TryGetValue(id, out var list)) _result.Loads[id] = list = new List<LoadSample>();
                if (_hardest.TryGetValue(id, out var most) && list.Count > 0 && most.Time > list[list.Count - 1].Time + 1e-9 && most.Time < t - 1e-9 &&
                    most.Magnitude > HarderThanSamples * Math.Max(now.Magnitude, list[list.Count - 1].Magnitude)) list.Add(most);
                _hardest.Remove(id);
                list.Add(now);
            }
        }

        private LoadSample LoadsOn(PhysicsScene scene, SceneBody body, double t)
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
            // A couple as two opposite forces ±T×n/(2a) a lever 2a apart (a = 5 mm) about its place.
            void Couple(Vec3 at, Vec3 torque, byte kind, int of)
            {
                double tm = torque.Length;
                if (!(tm > 1e-9)) return;
                var n = torque / tm;
                var perp = n.AnyPerpendicular().Normalized();
                const double arm = 0.005;
                var force = n.Cross(perp) * (tm / (2 * arm));
                Add(Local(at + perp * arm), Dir(force), kind, -of);
                Add(Local(at - perp * arm), Dir(-force), kind, -of);
            }

            void Add(Vec3 at, Vec3 force, byte kind, int of)
            {
                ls.Loads.Add((at, force, kind));
                ls.TouchOf.Add((short)of);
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
            foreach (var l in _loads)
            {
                if (l.Source == LoadSource.Applied && l.Torque.LengthSquared == 0 && (l.Point - body.Position).LengthSquared < 1e-18) continue;   // [yuk-cizelgesi] all through the part, as its weight
                // [yuz-surtunme] a face's friction acts over it, not at its corners: its couple beside its force
                byte kind = l.Source is LoadSource.Contact or LoadSource.Applied ? LoadSample.KindContact : l.Source == LoadSource.Joint ? LoadSample.KindJoint : LoadSample.KindRope;
                int of = kind == LoadSample.KindJoint ? 0 : TouchOf(l);
                Add(Local(l.Point), Dir(l.Force), kind, of);
                Couple(l.Point, l.Torque, kind == LoadSample.KindJoint ? LoadSample.KindJointTorque : kind, of);
            }

            return ls;
        }
    }
}
