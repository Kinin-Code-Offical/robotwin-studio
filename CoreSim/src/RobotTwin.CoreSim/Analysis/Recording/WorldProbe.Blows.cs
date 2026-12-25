using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Analysis.Recording
{
    /// <summary>
    /// [darbe-yuku] A blow in a part's loads. The solver gives what a blow passes over in a step (N·s), so a step's mean force is
    /// that over the step: a steel ball's 5.4 kN for 95 µs read 285 N, and a box's landing read 350 to 630 N by the step. Each
    /// load is parted into what was there before the blow and what the blow adds, and the blow's part is half a sine of its own
    /// duration, whatever the step is:
    /// <list type="bullet">
    /// <item>where it struck: as the engine times it (<see cref="SceneBody.PeakImpactForce"/>, Hertz's for a round body);</item>
    /// <item>what it passes to its joints: at once, as long as the blow lasts;</item>
    /// <item>what it passes to what it rests on: over the time those contacts take to give under it, π·√(m/k), so a plate struck
    /// on the ground has left the blow behind before the ground answers.</item>
    /// </list>
    /// Each starts when its contact met, in the step or in one before: two corners that land a millisecond apart press together for a
    /// while, however the steps fall on them.
    /// </summary>
    public sealed partial class WorldProbe
    {
        /// <summary>A blow under this share of what a part carries besides is no blow to it.</summary>
        private const double Slight = 0.05;

        /// <summary>A blow as the parts joined together feel it: how long it lasts (s), and its peak over its mean in the step.</summary>
        private readonly struct Blow
        {
            public Blow(double force, double time, double share, double from, string by)
            {
                By = by;
                From = from;
                Force = force;
                Time = time;
                Share = share;
            }

            public readonly double Force, Time, Share, From;
            public readonly string By;   // the body struck
        }

        /// <summary>One load at a blow: what it was before, and what the blow adds at its peak and for how long.</summary>
        private struct Struck
        {
            public Vec3 Force, Torque, BlowForce, BlowTorque;
            public double Time, From, Speed, Mass, At;
            public string By;
        }

        /// <summary>A blow's share in a load that may still go on at the next: in the body's frame, its start in the scene's time.</summary>
        private readonly struct Going
        {
            public Going(SceneBody body, in BodyLoad l, in Struck s, double step)
            {
                var q = body.Orientation;
                Load = new BodyLoad(l.Source, q.InverseRotate(l.Point - body.Position), q.InverseRotate(s.BlowForce), q.InverseRotate(s.BlowTorque), l.By, l.Joint, l.Rope, q.InverseRotate(l.Normal));
                Time = s.Time;
                From = step + s.From;
                Speed = s.Speed;
                Mass = s.Mass;
                By = s.By;
                At = s.At;
                Step = step;
            }

            public readonly BodyLoad Load;
            public readonly double Time, From, Step, Speed, Mass, At;
            public readonly string By;

            public BodyLoad On(SceneBody body)
            {
                var q = body.Orientation;
                return new BodyLoad(Load.Source, body.Position + q.Rotate(Load.Point), q.Rotate(Load.Force), q.Rotate(Load.Torque), Load.By, Load.Joint, Load.Rope, q.Rotate(Load.Normal));
            }
        }

        private readonly Dictionary<SceneBody, SceneBody> _joined = new Dictionary<SceneBody, SceneBody>();
        private readonly Dictionary<SceneBody, double> _joinedMass = new Dictionary<SceneBody, double>();
        private readonly Dictionary<SceneBody, Blow> _blows = new Dictionary<SceneBody, Blow>();
        private readonly Dictionary<SceneBody, List<BodyLoad>> _calm = new Dictionary<SceneBody, List<BodyLoad>>();
        private readonly List<Struck> _struck = new List<Struck>();
        private readonly Dictionary<SceneBody, List<Going>> _going = new Dictionary<SceneBody, List<Going>>();

        private SceneBody Root(SceneBody b)
        {
            while (_joined.TryGetValue(b, out var up)) b = up;
            return b;
        }

        private double MassOf(SceneBody root) => _joinedMass.TryGetValue(root, out double m) ? m : root.Mass;

        /// <summary>The last step's blows, by the parts joined together: the hardest on each, and what it passes on through contacts.</summary>
        private void FindBlows(PhysicsScene scene)
        {
            _blows.Clear();
            _joinedNow.Clear();
            _joined.Clear();
            _joinedMass.Clear();
            if (!(scene.StepTime > 0)) return;
            _met.Clear();
            bool any = false;
            foreach (var c in _loadContacts)
            {
                var m = MetAt(scene, c);
                _met.Add(m);
                any |= m.Force > 0;
            }

            if (!any) return;
            foreach (var j in scene.Joints)
            {
                if (!j.Enabled || j.Broken || j.ParentBody is not { IsStatic: false } parent || j.ChildBody.IsStatic) continue;
                SceneBody a = Root(parent), c = Root(j.ChildBody);
                if (ReferenceEquals(a, c)) continue;
                _joinedMass[a] = MassOf(a) + MassOf(c);
                _joined[c] = a;
            }

            for (int i = 0; i < _loadContacts.Count; i++)
            {
                var (c, m) = (_loadContacts[i], _met[i]);
                if (!(m.Force > 0)) continue;
                foreach (var b in new[] { c.A, c.B })
                {
                    if (b == null || b.IsStatic) continue;
                    var root = Root(b);
                    if (!_blows.TryGetValue(root, out var was) || was.Force < m.Force) _blows[root] = new Blow(m.Force, m.Time, m.Share, double.IsNaN(c.When) ? 0 : c.When, b.Id);
                }
            }

            for (int far = 0, more = 1; more > 0 && far < 8; far++)
            {
                more = 0;
                foreach (var c in _loadContacts)
                {
                    if (c.B is not { IsStatic: false } other || c.A.IsStatic) continue;
                    SceneBody a = Root(c.A), b = Root(other);
                    bool on = _blows.TryGetValue(a, out var blow), there = _blows.TryGetValue(b, out var its);
                    if (on == there) continue;
                    var from = on ? blow : its;
                    double time = Math.Max(from.Time, Giving(scene, c.A, other, 1));
                    _blows[on ? b : a] = new Blow(from.Force, time, Math.PI / 2 * scene.StepTime / time, from.From, from.By);
                    more++;
                }
            }
        }

        /// <summary>The blow a body feels: its own parts', or, where it stands fixed, the hardest of what touches it or is joined to it.</summary>
        private Blow? BlowOn(SceneBody body)
        {
            if (!body.IsStatic) return _blows.TryGetValue(Root(body), out var own) ? own : (Blow?)null;
            Blow? most = null;
            if (_blows.Count == 0) return most;
            foreach (var l in _loads)
                if (l.By is { IsStatic: false } by && _blows.TryGetValue(Root(by), out var its) && !(most is { } m && m.Force >= its.Force)) most = its;
            return most;
        }

        /// <summary>How two met at a contact: the peak of the push (N), how long it takes (s), that over the step's mean, what it stopped (kg) and how fast (m/s).</summary>
        internal readonly struct Meeting
        {
            public Meeting(double force, double time, double share, double mass, double speed, double spring, double back)
            {
                Spring = spring;
                Back = back;
                Force = force;
                Time = time;
                Share = share;
                Mass = mass;
                Speed = speed;
            }

            public readonly double Force, Time, Share, Mass, Speed;

            /// <summary>[kirilma-salinim] The spring that gives a rigid part that peak (N/m), and the share of its speed it gives back.</summary>
            public readonly double Spring, Back;
        }

        private readonly List<Meeting> _met = new List<Meeting>();

        /// <summary>Two that come together slower than this (m/s) only come to rest on each other.</summary>
        private const double Meets = 0.01;

        /// <summary>
        /// A contact's blow: as the engine has it where it is a body's hardest (Hertz's for a round one), else by the same spring. One too
        /// slow to bounce stops what comes as a fast one does: a propeller's tip that touched a wall at 0.1 m/s with its robot behind it
        /// was pressed with the whole of that in one step.
        /// </summary>
        internal static Meeting MetAt(PhysicsScene scene, in ContactSample c)
        {
            if (!(c.NormalForce > 0)) return default;
            var hit = Hit(c.A) && ReferenceEquals(c.A.PeakImpactWith, c.B) ? c.A : c.B != null && Hit(c.B) && ReferenceEquals(c.B.PeakImpactWith, c.A) ? c.B : null;
            if (hit != null)
            {
                double share = hit.PeakImpactForce * scene.StepTime / hit.PeakImpactImpulse, force = c.NormalForce * share;
                double carried = hit.PeakImpactMass * hit.PeakImpactSpeed;
                return new Meeting(force, hit.PeakImpactDuration, share, hit.PeakImpactMass * force / hit.PeakImpactForce, hit.PeakImpactSpeed,
                    hit.PeakImpactForce * hit.PeakImpactForce / (carried * hit.PeakImpactSpeed), hit.PeakImpactImpulse / carried - 1);
            }

            if (!(c.Met > Meets)) return default;
            var pair = scene.PairOf(Materials.IndexOf(c.A.Material), Materials.IndexOf(c.B?.Material ?? scene.GroundMaterialAt(c.Point.X, c.Point.Y)));
            double back = c.Met > scene.RestitutionThreshold ? pair.Restitution : 0, passed = c.NormalForce * scene.StepTime, mass = passed / ((1 + back) * c.Met);
            double peak = c.Met * Math.Sqrt(pair.Stiffness * mass);
            return new Meeting(peak, Math.PI / 2 * passed / peak, peak / c.NormalForce, mass, c.Met, pair.Stiffness, back);
        }

        private readonly Dictionary<SceneBody, JoinedBlow> _joinedNow = new Dictionary<SceneBody, JoinedBlow>();
        private readonly Dictionary<SceneBody, List<JoinedBlow>> _joinedLast = new Dictionary<SceneBody, List<JoinedBlow>>();

        /// <summary>A blow on joined parts may still go on this long (s), and the most of them looked at together.</summary>
        private const double GoesOn = 0.02;

        private const int MostTogether = 3;

        private readonly List<(JoinedBlow, double)> _joinedOf = new List<(JoinedBlow, double)>();

        /// <summary>[montaj-kipleri] The step's blows on the parts joined to <paramref name="root"/>, as they stand: once a step for them all; null where nothing is joined to it.</summary>
        private JoinedBlow? JoinedAt(PhysicsScene scene, SceneBody root, in Blow hardest, double began)
        {
            if (_joinedNow.TryGetValue(root, out var made)) return made.Bodies.Count > 1 ? made : null;
            _joinedNow[root] = made = new JoinedBlow { Start = began + hardest.From };
            foreach (var b in scene.Bodies)
                if (!b.IsStatic && ReferenceEquals(Root(b), root)) made.Bodies.Add(new JoinedBlow.Body(b));
            if (made.Bodies.Count < 2) return null;
            foreach (var j in scene.Joints)
            {
                if (!j.Enabled || j.Broken || j.ChildBody.IsStatic || !ReferenceEquals(Root(j.ChildBody), root)) continue;
                var child = j.ChildBody;
                var at = j.WorldAnchor;
                if (j.Kind == JointKind.Fixed && j.ParentBody is { } other) at = child.ToWorld(BodyLoads.Meeting(child, other, child.Orientation.InverseRotate(at - child.Position)));
                made.Ties.Add(new JoinedBlow.Tie(j.ParentBody is { IsStatic: false } parent ? parent.Id : null, child.Id, at, j.Kind, j.WorldAxis));
            }

            for (int i = 0; i < _loadContacts.Count; i++)
            {
                var (c, m) = (_loadContacts[i], _met[i]);
                if (!(m.Force > 0)) continue;
                for (int side = 0; side < 2; side++)
                {
                    var body = side == 0 ? c.A : c.B;
                    if (body == null || body.IsStatic || !ReferenceEquals(Root(body), root)) continue;
                    var by = side == 0 ? c.B : c.A;
                    if (by is { IsStatic: false } && ReferenceEquals(Root(by), root)) continue;   // two of its own parts knocking
                    var normal = side == 0 ? c.Normal : -c.Normal;
                    double from = (double.IsNaN(c.When) ? hardest.From : c.When) - hardest.From;
                    var hit = made.Hits.Find(h => h.Body == body.Id && ReferenceEquals(h.By, by) && h.Normal.Dot(normal) > 0.99 && Math.Abs(h.From - from) < h.Time / Fine && Math.Abs(h.Time - m.Time) < 0.25 * h.Time);
                    if (hit == null) made.Hits.Add(hit = new JoinedBlow.Hit { Body = body.Id, By = by, Normal = normal, Time = m.Time, From = from, Speed = m.Speed });
                    var at = (side == 0 ? c.OnA : c.OnB) is { } on ? body.ToWorld(on) : c.Point;
                    hit.Places.Add((at, c.ForceOnA * ((side == 0 ? 1 : -1) * m.Share)));
                    hit.Force += m.Force;
                    hit.Mass += m.Mass;
                }
            }

            return made;
        }

        private static bool Hit(SceneBody b) => !b.IsStatic && b.PeakImpactForce > 0 && b.PeakImpactImpulse > 0 && b.PeakImpactDuration > 0;

        /// <summary>How long the contacts between two take to give under a push (s): π·√(m/k), k the pair's at each of the places.</summary>
        private double Giving(PhysicsScene scene, SceneBody body, SceneBody? other, int places)
        {
            double m = body.IsStatic ? double.PositiveInfinity : MassOf(Root(body)), k = Materials.Pair(body.Material, other?.Material ?? scene.GroundMaterialAt(body.Position.X, body.Position.Y)).Stiffness * places;
            if (other is { IsStatic: false })
            {
                double its = MassOf(Root(other));
                m = body.IsStatic ? its : m * its / (m + its);
            }

            return Math.PI * Math.Sqrt(m / k);
        }

        /// <summary>
        /// Parts a body's <see cref="_loads"/> (the step's means) at a blow into <see cref="_struck"/>: what they were at the last step
        /// without one, and what the blow adds. False where none reaches it, or none that counts beside what it carries: those loads are
        /// kept for the next.
        /// </summary>
        private bool Part(PhysicsScene scene, SceneBody body)
        {
            _struck.Clear();
            double began = scene.Time - scene.StepTime;
            if (BlowOn(body) is { } blow)
            {
                _calm.TryGetValue(body, out var calm);
                double added = 0, carried = 0;
                foreach (var l in _loads)
                {
                    var s = new Struck { Force = l.Force, Torque = l.Torque, By = blow.By, At = began + blow.From };
                    double share = blow.Share;
                    if (l.Source is LoadSource.Contact or LoadSource.Joint)
                    {
                        (s.Force, s.Torque) = Before(l, calm);
                        s.Time = blow.Time;
                        s.From = blow.From;
                        if (l.Source == LoadSource.Contact)
                        {
                            if (_met[l.Contact] is { Force: > 0 } met)
                            {
                                (s.Time, share, s.From, s.Speed) = (met.Time, met.Share, When(l, blow), met.Speed);
                                s.Mass = met.Mass * (l.Force - s.Force).Length * share / met.Force;
                                string its = body.IsStatic && l.By != null ? l.By.Id : body.Id;
                                if (its != blow.By) (s.By, s.At) = (its, began + s.From);
                            }
                            else
                            {
                                int places = 0;
                                foreach (var o in _loads)
                                    if (SameTouch(o, l)) places++;
                                s.Time = Math.Max(blow.Time, Giving(scene, body, l.By, places));
                                share = Math.PI / 2 * scene.StepTime / s.Time;
                            }
                        }

                        s.From = blow.From + Math.Round((s.From - blow.From) / s.Time * Fine) * s.Time / Fine;
                        s.BlowForce = (l.Force - s.Force) * share;
                        s.BlowTorque = (l.Torque - s.Torque) * share;
                    }

                    added += s.BlowForce.Length;
                    carried += s.Force.Length;
                    _struck.Add(s);
                }

                if (added > Slight * carried)
                {
                    GoOn(body, blow, began);
                    _joinedOf.Clear();
                    if (!body.IsStatic && JoinedAt(scene, Root(body), blow, began) is { } joined)
                    {
                        if (!_joinedLast.TryGetValue(body, out var last)) _joinedLast[body] = last = new List<JoinedBlow>();
                        last.RemoveAll(b => b.Start < joined.Start - GoesOn);
                        if (!last.Contains(joined)) last.Add(joined);
                        while (last.Count > MostTogether) last.RemoveAt(0);
                        foreach (var b in last) _joinedOf.Add((b, b.Start - joined.Start));
                    }

                    return true;
                }

                _struck.Clear();
            }

            KeepCalm(body);
            return false;
        }

        /// <summary>A body's <see cref="_loads"/> at a step without a blow, for the next one with.</summary>
        private void KeepCalm(SceneBody body)
        {
            if (!_calm.TryGetValue(body, out var kept)) _calm[body] = kept = new List<BodyLoad>();
            kept.Clear();
            kept.AddRange(_loads);
        }

        /// <summary>
        /// [cam-kiymik-yuku] Whether a piece is passed a blow by what it touches, one that counts beside what it carried before. Only what struck the piece itself was asked: half a gram of glass
        /// between the floor and a 4 kg cylinder that something else met was written down as carrying 54 N, and a glass splinter as bearing eight times its strength.
        /// </summary>
        private bool IsPassedOn(PhysicsScene scene, SceneBody body)
        {
            if (_blows.Count == 0) return false;
            _loads.Clear();
            BodyLoads.On(scene, body, _loadContacts, _loads);
            if (BlowOn(body) == null) return false;
            _calm.TryGetValue(body, out var calm);
            double added = 0, carried = 0;
            foreach (var l in _loads)
            {
                if (!(l.Source == LoadSource.Contact || l.Source == LoadSource.Joint && !_runner.Physics!.IsBend(l.Joint!))) continue;
                var before = Before(l, calm).Force;
                added += (l.Force - before).Length;
                carried += before.Length;
            }

            return added > Slight * carried;
        }

        /// <summary>The steps of a blow's length two that start apart are told apart by.</summary>
        private const double Fine = 16;

        private static double When(in BodyLoad l, in Blow blow) => double.IsNaN(l.When) ? blow.From : l.When;

        /// <summary>
        /// This step's blows counted from the hardest one's start, with those of the steps before that still go on then
        /// (<see cref="_loads"/> and <see cref="_struck"/> grow by them), and kept for the next. <paramref name="began"/>: when the step did.
        /// </summary>
        private void GoOn(SceneBody body, in Blow blow, double began)
        {
            if (!_going.TryGetValue(body, out var going)) _going[body] = going = new List<Going>();
            double now = began + blow.From;
            going.RemoveAll(g => g.Step >= began - 1e-12 || g.From + g.Time <= now);   // over, or this very step's, read before
            int own = _loads.Count, before = going.Count;
            for (int i = 0; i < own; i++)
            {
                var s = _struck[i];
                if (!(s.Time > 0)) continue;
                going.Add(new Going(body, _loads[i], s, began));
                s.From -= blow.From;
                _struck[i] = s;
            }

            for (int k = 0; k < before; k++)
            {
                var g = going[k];
                var l = g.On(body);
                _loads.Add(l);
                _struck.Add(new Struck { BlowForce = l.Force, BlowTorque = l.Torque, Time = g.Time, From = Math.Round((g.From - now) / g.Time * Fine) * g.Time / Fine, Speed = g.Speed, Mass = g.Mass, By = g.By, At = g.At });
            }
        }

        private static bool SameTouch(in BodyLoad a, in BodyLoad b) =>
            a.Source == LoadSource.Contact && b.Source == LoadSource.Contact && ReferenceEquals(a.By, b.By) && a.Normal.Dot(b.Normal) > 0.99;

        /// <summary>What a load was before the blow: its joint's, or its share of what went through the same touch.</summary>
        private (Vec3 Force, Vec3 Torque) Before(in BodyLoad l, List<BodyLoad>? calm)
        {
            Vec3 force = Vec3.Zero, torque = Vec3.Zero;
            if (calm == null) return (force, torque);
            foreach (var c in calm)
            {
                if (l.Source == LoadSource.Joint ? c.Source != LoadSource.Joint || !ReferenceEquals(c.Joint, l.Joint) : !SameTouch(c, l)) continue;
                force += c.Force;
                torque += c.Torque;
            }

            if (l.Source == LoadSource.Joint || force.LengthSquared == 0) return (force, torque);
            double all = 0;
            foreach (var o in _loads)
                if (SameTouch(o, l)) all += o.Force.Length;
            double share = all > 0 ? l.Force.Length / all : 0;
            return (force * share, torque * share);
        }
    }
}
