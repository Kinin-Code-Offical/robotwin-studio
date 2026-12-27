using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [kirilma-salinim] What a blow does to a part, for whether it breaks (WorldPhysics.Fracture.cs): the part as slices that bend
    /// (Mechanics/StruckPart.cs), all that is joined to it and all that touches it as rigid bodies beside it, the blow on whichever of
    /// them it falls. A part is struck through its joints as well.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>The most one swing of a part goes past the same push held still: half a sine as long as 0.8 of the swing.</summary>
        private const double MostAhead = 1.8;

        /// <summary>The end of a contact that has nothing to do with the part looked at.</summary>
        private const int None = int.MinValue;

        private readonly List<WorldProbe.Meeting> _meetings = new List<WorldProbe.Meeting>();
        private readonly Dictionary<SceneBody, List<SceneJoint>> _held = new Dictionary<SceneBody, List<SceneJoint>>();
        private readonly Dictionary<SceneBody, int> _groups = new Dictionary<SceneBody, int>();
        private readonly List<(double Share, double Energy, double Hardest)> _struckGroups = new List<(double, double, double)>();

        /// <summary>
        /// [kirilmayan-cam] What presses with less than this share of a group's hardest blow says neither how finely nor for how long the blow is followed: a rail that a struck
        /// pane had barely left passed it 10⁻¹⁵ kg·m/s, the shortest of blows, and the pane's swing was followed for that long. One pane in four held a steel ball from 5 m.
        /// </summary>
        private const double Counts = 0.01;

        private bool Matters(int contact, int group) => _meetings[contact].Force > 0 && _meetings[contact].Force >= Counts * _struckGroups[group].Hardest;

        // what each touch pressed with and each joint passed when nothing struck it last
        private readonly Dictionary<(SceneBody, SceneBody?), double> _pressed = new Dictionary<(SceneBody, SceneBody?), double>(), _presses = new Dictionary<(SceneBody, SceneBody?), double>();
        private readonly Dictionary<SceneJoint, (Vec3 Force, Vec3 Torque)> _passed = new Dictionary<SceneJoint, (Vec3, Vec3)>();

        private static (SceneBody, SceneBody?) Between(in ContactSample c) => (c.A, c.B);

        /// <summary>The step's blows, and the parts each reaches through joints: how many times the step's mean it presses at its hardest, and the energy it brings.</summary>
        private bool FindStruck()
        {
            _meetings.Clear();
            _groups.Clear();
            _held.Clear();
            _struckGroups.Clear();
            bool any = false;
            foreach (var c in _breakContacts)
            {
                var m = WorldProbe.MetAt(Scene, c);
                _meetings.Add(m);
                any |= m.Force > 0;
            }

            if (!any) return false;
            foreach (var j in Scene.Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                foreach (var b in new[] { j.ChildBody, j.ParentBody })
                {
                    if (b is not { IsStatic: false }) continue;
                    if (!_held.TryGetValue(b, out var list)) _held[b] = list = new List<SceneJoint>();
                    list.Add(j);
                }
            }

            for (int i = 0; i < _breakContacts.Count; i++)
            {
                if (!(_meetings[i].Force > 0)) continue;
                foreach (var b in new[] { _breakContacts[i].A, _breakContacts[i].B })
                {
                    if (b is not { IsStatic: false }) continue;
                    if (!_groups.TryGetValue(b, out int g))
                    {
                        g = _struckGroups.Count;
                        _struckGroups.Add((0, 0, 0));
                        foreach (var x in JoinedWith(b, null)) _groups[x] = g;
                    }

                    var (_, energy, hardest) = _struckGroups[g];
                    var m = _meetings[i];
                    double brings = _breakContacts[i].PassedOn ? 0 : 0.5 * m.Mass * m.Speed * m.Speed;   // (a struck pane passes the blow on to its rails: counted there again it broke into one more)
                    _struckGroups[g] = (0, energy + brings, Math.Max(hardest, m.Force));
                }
            }

            for (int i = 0; i < _breakContacts.Count; i++)
                foreach (var b in new[] { _breakContacts[i].A, _breakContacts[i].B })
                    if (b is { IsStatic: false } && _groups.TryGetValue(b, out int g) && Matters(i, g)) _struckGroups[g] = _struckGroups[g] with { Share = Math.Max(_struckGroups[g].Share, _meetings[i].Share) };
            return true;
        }

        /// <summary>A body and all that is joined to it, one through another, but not through <paramref name="without"/>.</summary>
        private List<SceneBody> JoinedWith(SceneBody from, SceneBody? without)
        {
            var list = new List<SceneBody> { from };
            var seen = new HashSet<SceneBody> { from };
            for (int i = 0; i < list.Count; i++)
            {
                if (!_held.TryGetValue(list[i], out var joints)) continue;
                foreach (var j in joints)
                {
                    var other = ReferenceEquals(j.ChildBody, list[i]) ? j.ParentBody : j.ChildBody;
                    if (other is { IsStatic: false } && !ReferenceEquals(other, without) && seen.Add(other)) list.Add(other);
                }
            }

            return list;
        }

        /// <summary>After the step was looked at: what presses and what passes where nothing has just struck, for the next one.</summary>
        private void KeepCalm(bool struck, HashSet<SceneBody>? only)
        {
            if (only == null) _pressed.Clear();
            else
                foreach (var c in _breakContacts) _pressed.Remove(Between(c));
            for (int i = 0; i < _breakContacts.Count; i++)
            {
                if (struck && _meetings[i].Force > 0) continue;
                var key = Between(_breakContacts[i]);
                _pressed[key] = (_pressed.TryGetValue(key, out double f) ? f : 0) + _breakContacts[i].NormalForce;
            }

            if (_passed.Count > 2 * Scene.Joints.Count + 16) _passed.Clear();
            foreach (var j in Scene.Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                if (struck && (_groups.ContainsKey(j.ChildBody) || j.ParentBody != null && _groups.ContainsKey(j.ParentBody))) continue;
                var f = j.ReactionForce;
                var t = j.ReactionTorque;
                if (j.Kind == JointKind.Hinge) t += j.MotorPush;
                if (j.Kind == JointKind.Slider) f += j.MotorPush;
                _passed[j] = (f, t);
            }
        }

        /// <summary>How much of a contact's push was there before the blow.</summary>
        private double CalmShare(in ContactSample c)
        {
            var key = Between(c);
            return _presses.TryGetValue(key, out double now) && now > 0 && _pressed.TryGetValue(key, out double was) ? Math.Min(1, was / now) : 0;
        }

        /// <summary>[darbe-hizi] A blow on one part set up along each of its axes, and what each of them found.</summary>
        private sealed class Blow
        {
            public readonly List<(StruckPart On, double Shortest, bool Watch)> Along = new List<(StruckPart, double, bool)>();
            public StruckPart.Outcome?[]? Found;

            /// <summary>Where it parts first, over its axes; null where it holds.</summary>
            public (SolidSection At, SolidSection.Load Load, double When, bool Pressed)? First()
            {
                (SolidSection, SolidSection.Load, double, bool)? found = null;
                foreach (var one in Found!)
                    if (one is { } o && o.Load.Used >= 1 && (found == null || o.When < found.Value.Item3)) found = (o.At, o.Load, o.When, o.Pressed);
                return found;
            }
        }

        private readonly Dictionary<(SceneBody Body, bool Flows, bool Shut), Blow?> _blows = new Dictionary<(SceneBody, bool, bool), Blow?>();

        /// <summary>[darbe-hizi] Blows set up are followed all at once, each on its own core: nothing of one is another's.</summary>
        private static void Follow(IEnumerable<Blow?> blows)
        {
            var all = new List<(Blow Of, int Axis)>();
            foreach (var b in blows)
            {
                if (b == null || b.Found != null) continue;
                b.Found = new StruckPart.Outcome?[b.Along.Count];
                for (int i = 0; i < b.Along.Count; i++) all.Add((b, i));
            }

            void One(int i)
            {
                var (of, axis) = all[i];
                var (on, shortest, watch) = of.Along[axis];
                of.Found![axis] = on.Run(shortest, watch: watch);
            }

            if (all.Count > 1) System.Threading.Tasks.Parallel.For(0, all.Count, One);
            else if (all.Count == 1) One(0);
        }

        /// <summary>
        /// Where a blow on this part, or on what it is joined to, parts it (or first makes it flow), how long after the step began, and whether it still
        /// pressed then. Null where the part holds.
        /// </summary>
        private (SolidSection At, SolidSection.Load Load, double When, bool Pressed)? Struck(SceneBody body, Breakable part, int group, bool flows)
        {
            var first = Asked(body, part, group, flows, false);

            // [katman-dayanimi] a blow that cannot pay for opening a weak plane all the way across opens it part of the way: the part bends or breaks as a whole one does
            if (!(first is { Load: { Split: true } } f)) return first;
            var blow = _blows.TryGetValue((body, flows, false), out var followed) ? followed : null;
            if (Parted(body, part, group, f, blow) is { } parted) return parted;
            TooWeak(body, part, group, f.At, f.Load, blow);   // [yarim-catlak]
            return Asked(body, part, group, flows, true);
        }

        private (SolidSection At, SolidSection.Load Load, double When, bool Pressed)? Asked(SceneBody body, Breakable part, int group, bool flows, bool shut)
        {
            if (!_blows.TryGetValue((body, flows, shut), out var blow)) _blows[(body, flows, shut)] = blow = BlowOn(body, part, group, flows, shut);
            if (blow == null) return null;
            if (blow.Found == null) Follow(new[] { blow });
            return blow.First();
        }

        /// <summary>A blow set up on a part, with the loads found on it (<see cref="LoadsOn"/>); null where it cannot part it.</summary>
        private Blow? BlowOn(SceneBody body, Breakable part, int group, bool flows, bool shut = false)
        {
            double ultimate = flows ? part.Solid.Yield * part.Soft : part.Material.Ultimate;
            var strength = new PartingStrength(ultimate, part.Material.Elongation, part.Material.Stiffness, part.Material.Toughness, shut ? null : part.Material.Weak?.Against(ultimate / part.Material.Ultimate), part.Material.Crushes);   // [canli-hasar] what it parts at, or what it flows at
            var turn = body.Orientation.Conjugate;
            Vec3 In(Vec3 p) => turn.Rotate(p - body.Position);
            var gravity = turn.Rotate(Scene.Gravity);
            double share = _struckGroups[group].Share;
            List<(Vec3 Point, Vec3 Force, Vec3 Torque)> calm = new List<(Vec3, Vec3, Vec3)>(), hard = new List<(Vec3, Vec3, Vec3)>();
            foreach (var l in _breakLoads)
            {
                Vec3 force = l.Force, torque = l.Torque, f0 = force, t0 = torque;
                double times = share;
                if (l.Source == LoadSource.Contact)
                {
                    double kept = CalmShare(_breakContacts[l.Contact]);
                    (f0, t0) = (force * kept, torque * kept);
                    if (_meetings[l.Contact].Force > 0) times = _meetings[l.Contact].Share;
                }
                else if (l.Joint is { } joint)
                {
                    double sign = ReferenceEquals(joint.ChildBody, body) ? 1 : -1;
                    (f0, t0) = _passed.TryGetValue(joint, out var was) ? (was.Force * sign, was.Torque * sign) : (Vec3.Zero, Vec3.Zero);
                    if (joint.Kind == JointKind.Fixed) t0 += (joint.WorldAnchor - l.Point).Cross(f0);
                }

                Vec3 p = In(l.Point), least = turn.Rotate(f0), most = turn.Rotate(f0 + (force - f0) * times), shift = Vec3.Zero;
                if (l.Joint is { Kind: JointKind.Fixed } fixing)
                {
                    // the same force and moment, where the two parts are held together
                    var at = HeldAt(fixing, body);
                    (p, shift) = (at, p - at);
                }

                calm.Add((p, least, turn.Rotate(t0) + shift.Cross(least)));
                hard.Add((p, most, turn.Rotate(t0 + (torque - t0) * times) + shift.Cross(most)));
            }

            // a rigid part's balance under all of it at its hardest: a swing goes past that by so much and no more
            if (Balance(body, part, hard, gravity, strength) is not { } stiff || !(stiff.Item2.Used * MostAhead >= 1)) return null;

            var (others, ends) = Beside(body, turn);
            var places = new List<Vec3>();
            double shortest = double.PositiveInfinity;
            void Into(StruckPart to) => Surround(to, body, ends, group, places, out shortest);

            var blow = new Blow();
            double longest = Math.Max(part.Span(body.PrincipalAxes.Rotate(Vec3.UnitX)), Math.Max(part.Span(body.PrincipalAxes.Rotate(Vec3.UnitY)), part.Span(body.PrincipalAxes.Rotate(Vec3.UnitZ))));
            foreach (var unit in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
            {
                var axis = body.PrincipalAxes.Rotate(unit);
                if (ultimate < part.Material.Ultimate && part.Span(axis) < 0.6 * longest) continue;   // [canli-hasar] it bends along its length, not across it
                if (part.Along(axis, SectionChain.Fewest, null) is not { } rough) continue;
                var material = part.Material.Weak is { } grain ? part.Solid.Lengthwise(grain.Axis.Dot(axis)) : part.Solid;   // [lif-esnekligi]
                var probe = new StruckPart(rough, material.E, material.Nu, strength, others);
                Into(probe);
                if (double.IsInfinity(shortest)) return null;

                if (part.Along(axis, rough.For(shortest, material.E, material.Density), places) is not { } chain) continue;
                var whole = new StruckPart(chain, material.E, material.Nu, strength, others);
                Into(whole);
                int n = chain.Sections.Length;
                Vec3[] pull = new Vec3[n], bend = new Vec3[n];
                // [donen-sakin] (its own turning with it: how fast that changes without a push is part of the balance, and alone bent a free splinter's tip)
                var spin = body.Orientation.InverseRotate(body.AngularVelocity);
                var (moves, spinning) = Moving(body, calm, gravity);
                for (int i = 0; i < n; i++) (pull[i], bend[i]) = SolidSections.Through(chain.Sections[i], calm, moves, spin, spinning, gravity);
                whole.Carries(pull, bend);
                blow.Along.Add((whole, shortest, ultimate < part.Material.Ultimate));
            }

            return blow;
        }

        /// <summary>What holds a part and what touches it, each where it does, on <paramref name="to"/>; where that is, and how long the shortest blow lasts on a rigid part (∞: nothing strikes). <paramref name="still"/>: the part stood still on what does not move, and the step's knocks on that are the blow's own.</summary>
        private void Surround(StruckPart to, SceneBody body, Dictionary<SceneBody, int> ends, int group, List<Vec3> places, out double shortest, bool still = false)
        {
            var turn = body.Orientation.Conjugate;
            Vec3 In(Vec3 p) => turn.Rotate(p - body.Position);
            shortest = double.PositiveInfinity;
            places.Clear();
            foreach (var j in _held.TryGetValue(body, out var own) ? own : new List<SceneJoint>())
            {
                var other = ReferenceEquals(j.ChildBody, body) ? j.ParentBody : j.ChildBody;
                int end = other is { IsStatic: false } ? ends.TryGetValue(other, out int e) ? e : StruckPart.Ground : StruckPart.Ground;
                var at = j.Kind == JointKind.Fixed ? HeldAt(j, body) : In(j.WorldAnchor);
                places.Add(at);
                Vec3 x = turn.Rotate(j.WorldAxis).Normalized(), y = x.AnyPerpendicular().Normalized(), z = x.Cross(y);
                if (j.Kind != JointKind.Slider) to.Tie(StruckPart.Part, end, at, x);
                to.Tie(StruckPart.Part, end, at, y);
                to.Tie(StruckPart.Part, end, at, z);
                if (j.Kind is JointKind.Ball or JointKind.Configurable) continue;
                if (j.Kind != JointKind.Hinge) to.Hold(StruckPart.Part, end, at, x);
                to.Hold(StruckPart.Part, end, at, y);
                to.Hold(StruckPart.Part, end, at, z);
            }

            var flat = HoldFlat(to, body, ends, still);   // [duz-yatan] Sandbox/WorldPhysics.Lying.cs
            for (int i = 0; i < _breakContacts.Count; i++)
            {
                var c = _breakContacts[i];
                if (!(c.NormalForce > 0)) continue;
                if (flat.Contains(i) && Matters(i, group) && !still) shortest = Math.Min(shortest, _meetings[i].Time);
                if (flat.Contains(i)) continue;
                int a = EndOf(c.A), b = EndOf(c.B);
                if (a == b || a == None || b == None) continue;
                if (a >= 0 && b >= 0 && !JoinedTo(c.A) && !JoinedTo(c.B!)) continue;   // two that only touch the part, on each other
                var m = _meetings[i];
                double held = CalmShare(c) * c.NormalForce;
                bool struck = m.Force > 0 && !(still && (a == StruckPart.Ground || b == StruckPart.Ground));
                double spring = struck ? m.Spring : Scene.PairOf(Materials.IndexOf(c.A.Material), Materials.IndexOf(c.B?.Material ?? Scene.GroundMaterialAt(c.Point.X, c.Point.Y))).Stiffness;
                if (!(spring > 0)) continue;
                var at = a == StruckPart.Part && c.OnA is { } onA ? onA : b == StruckPart.Part && c.OnB is { } onB ? onB : In(c.Point);
                if (a == StruckPart.Part || b == StruckPart.Part) places.Add(at);
                Vec3 normal = turn.Rotate(c.Normal), push = turn.Rotate(c.ForceOnA) / c.NormalForce;
                to.Touch(a, b, at, normal, push, spring, held, struck ? still ? Math.Max(m.Speed, Closing(c)) : m.Speed : 0, struck && !double.IsNaN(c.When) ? c.When : 0, struck ? m.Back : 1, Slides(c.A, c.B, c.Point, c.Friction));
                if (struck && Matters(i, group)) shortest = Math.Min(shortest, m.Time);
            }

            int EndOf(SceneBody? b) => ReferenceEquals(b, body) ? StruckPart.Part : b == null || b.IsStatic ? StruckPart.Ground : ends.TryGetValue(b, out int e) ? e : None;
            bool JoinedTo(SceneBody b) => _groups.TryGetValue(b, out int g) && g == group;
        }

        /// <summary>The section nearest to parting of a rigid body under these loads (its frame), moving as they alone move it.</summary>
        private static (SolidSection, SolidSection.Load)? Balance(SceneBody body, Breakable part, List<(Vec3 Point, Vec3 Force, Vec3 Torque)> loads, Vec3 gravity, in PartingStrength strength)
        {
            var (moves, spinning) = Moving(body, loads, gravity);
            return part.Sections.Worst(part.SectionsUnder(loads), loads, moves, body.Orientation.InverseRotate(body.AngularVelocity), spinning, gravity, strength);
        }

        /// <summary>How loads alone move a body: the balance then closes in every section, whatever the air does besides.</summary>
        private static (Vec3 Moves, Vec3 Spinning) Moving(SceneBody body, List<(Vec3 Point, Vec3 Force, Vec3 Torque)> loads, Vec3 gravity)
        {
            Vec3 force = Vec3.Zero, torque = Vec3.Zero;
            foreach (var (p, f, t) in loads)
            {
                force += f;
                torque += p.Cross(f) + t;
            }

            var spin = body.Orientation.InverseRotate(body.AngularVelocity);
            var inertia = Mat3.RotatedDiagonal(body.PrincipalAxes, body.Inertia);
            return (force / body.Mass + gravity, inertia.Inverse() * (torque - spin.Cross(inertia * spin)));
        }

        /// <summary>
        /// Everything beside a part that a blow passes between: each thing joined to it with all that holds on to that, and each that
        /// touches it, as one rigid body (the part's frame). What is fixed to the world does not move and is not among them.
        /// </summary>
        private (List<StruckPart.Other> Others, Dictionary<SceneBody, int> Ends) Beside(SceneBody body, Quat turn)
        {
            var others = new List<StruckPart.Other>();
            var ends = new Dictionary<SceneBody, int>();
            void Add(SceneBody? b)
            {
                if (b is not { IsStatic: false } || ReferenceEquals(b, body) || ends.ContainsKey(b)) return;
                var all = JoinedWith(b, body);
                double mass = 0;
                var centre = Vec3.Zero;
                bool still = false;
                foreach (var x in all)
                {
                    mass += x.Mass;
                    centre += x.Position * x.Mass;
                    if (!_held.TryGetValue(x, out var joints)) continue;
                    foreach (var j in joints) still |= j.Kind == JointKind.Fixed && j.ParentBody is not { IsStatic: false };
                }

                int end = still ? StruckPart.Ground : others.Count;
                foreach (var x in all) ends[x] = end;
                if (still) return;
                centre /= mass;
                var inertia = Mat3.Zero;
                foreach (var x in all)
                {
                    var r = turn.Rotate(x.Position - centre);
                    inertia += Mat3.RotatedDiagonal((turn * x.Orientation * x.PrincipalAxes).Normalized(), x.Inertia) + (Mat3.Identity * r.LengthSquared - Mat3.Outer(r, r)) * x.Mass;
                }

                others.Add(new StruckPart.Other(mass, turn.Rotate(centre - body.Position), inertia));
            }

            if (_held.TryGetValue(body, out var own))
                foreach (var j in own) Add(ReferenceEquals(j.ChildBody, body) ? j.ParentBody : j.ChildBody);
            var beside = new List<SceneBody>(ends.Keys) { body };
            foreach (var c in _breakContacts)
            {
                if (beside.Contains(c.A)) Add(c.B);
                else if (c.B != null && beside.Contains(c.B)) Add(c.A);
            }

            return (others, ends);
        }
    }
}
