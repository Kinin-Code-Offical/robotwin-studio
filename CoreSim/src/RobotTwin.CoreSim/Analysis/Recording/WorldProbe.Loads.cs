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

        /// <summary>
        /// The last step's contacts, each with its force averaged over the step as the joints' and the acceleration are (the
        /// last substep's alone were off by the whole of a knock), and, of the bodies asleep, their contacts as last solved.
        /// </summary>
        private void TakeContacts(PhysicsScene scene)
        {
            _loadContacts.Clear();
            scene.CopyStepContacts(_loadContacts);
            if (!(_runner.Physics is { } physics)) return;
            int solved = _loadContacts.Count;
            foreach (var r in physics.RestingContacts())
            {
                // a body that fell asleep in this very step has its contacts among the step's already
                bool there = false;
                for (int i = 0; i < solved && !there; i++) there = ReferenceEquals(_loadContacts[i].A, r.A) && ReferenceEquals(_loadContacts[i].B, r.B);
                if (!there) _loadContacts.Add(r);
            }
        }

        /// <summary>After each step: the loads on each part where they are harder than at any step since the last sample.</summary>
        private void WatchLoads()
        {
            if (_channelsOnly || _loadBodies.Count == 0 || !(_runner.Physics?.Scene is { } scene)) return;
            TakeContacts(scene);
            foreach (string id in _loadBodies)
            {
                if (!(scene.FindBody(id) is { } body)) continue;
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
                if (body == null) continue;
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
            void Couple(Vec3 at, Vec3 torque, byte kind)
            {
                double tm = torque.Length;
                if (!(tm > 1e-9)) return;
                var n = torque / tm;
                var perp = n.AnyPerpendicular().Normalized();
                const double arm = 0.005;
                var force = n.Cross(perp) * (tm / (2 * arm));
                ls.Loads.Add((Local(at + perp * arm), Dir(force), kind));
                ls.Loads.Add((Local(at - perp * arm), Dir(-force), kind));
            }

            foreach (var c in _loadContacts)
            {
                if (c.A != body && c.B != body) continue;
                double side = c.A == body ? 1 : -1;
                ls.Loads.Add((Local(c.Point), Dir(c.ForceOnA * side), LoadSample.KindContact));
                Couple(c.Point, c.CoupleOnA * side, LoadSample.KindContact);   // [yuz-surtunme] a face's friction acts over it, not at its corners
            }

            foreach (var j in scene.Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                double sign;
                if (ReferenceEquals(j.ChildBody, body)) sign = 1;
                else if (ReferenceEquals(j.ParentBody, body)) sign = -1;
                else continue;
                var anchor = j.WorldAnchor;
                var f = j.ReactionForce * sign;
                var torque = j.ReactionTorque * sign;
                if (j.Kind == JointKind.Hinge) torque += j.WorldAxis * (j.MotorTorque * sign);
                if (j.Kind == JointKind.Fixed && (sign > 0 ? j.ParentBody : j.ChildBody) is { } other)
                {
                    var meet = x + q.Rotate(Meeting(body, other, Local(anchor)));
                    torque += (anchor - meet).Cross(f);
                    anchor = meet;
                }

                ls.Loads.Add((Local(anchor), Dir(f), LoadSample.KindJoint));
                Couple(anchor, torque, LoadSample.KindJointTorque);
            }

            // [fem-yukler] a rope or a wire pulls at its end towards where its way goes from there
            foreach (var r in scene.Tethers)
            {
                if (!r.Enabled || !(r.Tension > 0)) continue;
                bool wrapped = r.Wraps.Count > 0 && r.WayPoints.Count > 1;
                if (ReferenceEquals(r.A, body)) Pull(r.WorldA, wrapped ? r.WayPoints[1] : r.GuideA ?? r.WorldB);
                if (ReferenceEquals(r.B, body)) Pull(r.WorldB, wrapped ? r.WayPoints[r.WayPoints.Count - 2] : r.GuideB ?? r.WorldA);
                void Pull(Vec3 from, Vec3 to)
                {
                    var along = to - from;
                    if (along.Length > 1e-9) ls.Loads.Add((Local(from), Dir(along.Normalized() * r.Tension), LoadSample.KindRope));
                }
            }

            return ls;
        }

        /// <summary>
        /// [fem-yukler] Where a welded, glued or screwed joint passes its load to <paramref name="body"/> (its own frame): the
        /// joint's anchor when it lies where the two parts meet, else the middle of that place. A fixed joint holds the same
        /// wherever its anchor is, so one made without an anchor has it anywhere, and its load entered the part there.
        /// </summary>
        private static Vec3 Meeting(SceneBody body, SceneBody other, Vec3 anchor)
        {
            if (!(body.EffectiveShape is { } own) || !(other.EffectiveShape is { } its)) return anchor;
            var a = own.WorldBounds(Vec3.Zero, Quat.Identity);
            var b = its.WorldBounds(body.Orientation.InverseRotate(other.Position - body.Position), (body.Orientation.Conjugate * other.Orientation).Normalized());
            if (a.IsEmpty || b.IsEmpty) return anchor;
            Vec3 lo = Vec3.Max(a.Min, b.Min), hi = Vec3.Min(a.Max, b.Max), min = Vec3.Min(lo, hi), max = Vec3.Max(lo, hi);   // apart along an axis: the gap between them
            double room = 0.02 * a.Size.Length;
            bool there = anchor.X > min.X - room && anchor.Y > min.Y - room && anchor.Z > min.Z - room && anchor.X < max.X + room && anchor.Y < max.Y + room && anchor.Z < max.Z + room;
            return there ? anchor : (min + max) * 0.5;
        }
    }
}
