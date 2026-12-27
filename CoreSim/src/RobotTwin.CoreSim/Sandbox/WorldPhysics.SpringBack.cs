using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analysis.Recording;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [esneme-sekme] What strikes a long thin part is thrown back by the part's own spring. The solver's parts are rigid, and what hits one leaves with
    /// the two materials' share of its speed; a strip bends under it, keeps some of the blow ringing in itself and gives the rest back as it springs
    /// straight. The blow is solved once more with the part in slices (Mechanics/StruckPart.cs) to its end, and what struck it goes on as that says.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>The slowest blow that is looked at (m/s), how many times the blow's length the part's own swing takes at the least, and how many times it is longer than it is wide and than it is thick.</summary>
        private const double Flings = 0.3, Slower = 4, Longer = 3, Thinner = 10;

        private readonly Dictionary<SceneBody, bool> _slender = new Dictionary<SceneBody, bool>();
        private (int Bodies, int Joints) _slenderOf = (-1, -1);
        private bool _anySlender;

        private sealed class Throw
        {
            public SceneBody Body = null!, Part = null!;
            public Vec3 Moves, Turns;
            public bool Held;
        }

        /// <summary>A part that springs: it moves, is of a material known, and is long and thin. A wide plate bends both ways, which the slices do not.</summary>
        private bool Slender(SceneBody b)
        {
            if (_slender.TryGetValue(b, out bool known)) return known;
            bool slender = false;
            if (!b.IsStatic && b.Collides && Analysis.Fem.StructuralMaterial.IsKnown(b.Material) && NoHollow(b))
            {
                var (lo, hi) = AssemblyDrag.LocalBounds(b.EffectiveShape!);
                var size = new[] { hi.X - lo.X, hi.Y - lo.Y, hi.Z - lo.Z }.OrderByDescending(x => x).ToArray();
                slender = size[0] >= Longer * size[1] && size[0] >= Thinner * size[2];
            }

            return _slender[b] = slender;
        }

        /// <summary>
        /// Whether anything in the world may be thrown back so: a slender part that flies, lies, or is held by what stands still, and a body free of
        /// joints to strike it. Asked anew as the bodies or the joints change; the steps' contacts are kept for it.
        /// </summary>
        private bool AnySlender()
        {
            if (_slenderOf == (Scene.Bodies.Count, Scene.Joints.Count)) return _anySlender;
            _slenderOf = (Scene.Bodies.Count, Scene.Joints.Count);
            _slender.Clear();
            var jointed = new HashSet<SceneBody>();
            var carried = new HashSet<SceneBody>();
            foreach (var j in Scene.Joints)
            {
                if (!j.Enabled || j.Broken) continue;
                jointed.Add(j.ChildBody);
                if (j.ParentBody is not { IsStatic: false } parent) continue;
                jointed.Add(parent);
                if (j.ChildBody.IsStatic) continue;
                carried.Add(parent);
                carried.Add(j.ChildBody);
            }

            var free = Scene.Bodies.Where(b => !b.IsStatic && b.Collides && !jointed.Contains(b)).Take(2).ToList();
            _anySlender = free.Count > 0 && Scene.Bodies.Any(b => Slender(b) && !carried.Contains(b) && (free.Count > 1 || !ReferenceEquals(free[0], b)));
            if (_anySlender) Scene.KeepStepContacts = true;
            return _anySlender;
        }

        /// <summary>How what struck a slender part in this step goes on instead; null where nothing did, or nothing that can be told apart.</summary>
        private List<Throw>? ThrownBack(Func<SceneBody, bool> gives)
        {
            List<Throw>? all = null;
            HashSet<SceneBody>? seen = null;
            for (int i = 0; i < _breakContacts.Count; i++)
            {
                if (!(_meetings[i].Force > 0) || !(_meetings[i].Speed >= Flings)) continue;
                var c = _breakContacts[i];
                foreach (var part in new[] { c.A, c.B })
                    if (part != null && Slender(part) && (seen ??= new HashSet<SceneBody>()).Add(part) && !gives(part) && ThrownBy(part) is { } thrown)
                        (all ??= new List<Throw>()).AddRange(thrown);
            }

            return all;
        }

        private List<Throw>? ThrownBy(SceneBody part)
        {
            // what it is held by has to stand still, and what strikes it has to be free of all else
            bool held = false, lies = false;
            if (_held.TryGetValue(part, out var joints))
                foreach (var j in joints)
                {
                    if ((ReferenceEquals(j.ChildBody, part) ? j.ParentBody : j.ChildBody) is { IsStatic: false }) return null;
                    held = true;
                }

            var strikers = new List<SceneBody>();
            Vec3 under = Vec3.Zero, turning = Vec3.Zero;   // [tasiyan-geri] what it lies on may go: on a cart it lies as still as on the ground
            double shortest = double.PositiveInfinity;
            for (int i = 0; i < _breakContacts.Count; i++)
            {
                var c = _breakContacts[i];
                if (!(c.NormalForce > 0) || !ReferenceEquals(c.A, part) && !ReferenceEquals(c.B, part)) continue;
                bool struck = _meetings[i].Force > 0;
                if ((ReferenceEquals(c.A, part) ? c.B : c.A) is not { IsStatic: false } other)
                {
                    held = lies = true;
                    if ((ReferenceEquals(c.A, part) ? c.B : c.A) is { Goes: true } cart) (under, turning) = (cart.PointVelocity(part.Position), cart.AngularVelocity);
                    continue;
                }

                if (!struck || _held.ContainsKey(other)) return null;
                if (Closing(c) < 0.5 * _meetings[i].Speed) return null;   // something set it going in this very step: how it came is not known
                shortest = Math.Min(shortest, _meetings[i].Time);
                if (!strikers.Contains(other)) strikers.Add(other);
            }

            if (strikers.Count == 0 || strikers.Count > 3) return null;
            if (lies && ((part.StepFromVelocity - under).Length > Flings / 2 || (part.StepFrom.Spin - turning).Length * part.EffectiveShape!.BoundingRadius > Flings / 2)) return null;   // it lands itself
            foreach (var c in _breakContacts)
                if (c.NormalForce > 0 && !ReferenceEquals(c.A, part) && !ReferenceEquals(c.B, part) && (strikers.Contains(c.A) || c.B != null && strikers.Contains(c.B))) return null;
            if (!_breakables.TryGetValue(part, out var its))
            {
                _breakables[part] = its = BreakableOf(part);
                if (its != null) its.Since = Scene.Time;
            }

            if (its == null || !_groups.TryGetValue(part, out int group)) return null;

            // all of them where the step began: a thin part struck off its middle turns a radian by its end
            var there = strikers.Append(part).Select(b => (Body: b, b.Position, b.Orientation)).ToList();
            _ended.Clear();
            foreach (var (b, x, q) in there) _ended[b] = (x, q);
            _turned = 2 * Math.Acos(Math.Min(1, Math.Abs((part.Orientation * part.StepFrom.Orientation.Conjugate).Normalized().W)));
            foreach (var (b, _, _) in there) (b.Position, b.Orientation) = (b.StepFrom.Position, b.StepFrom.Orientation);
            try
            {
                return Thrown(part, its, group, strikers, held, lies);
            }
            finally
            {
                foreach (var (b, x, q) in there) (b.Position, b.Orientation) = (x, q);
            }
        }

        /// <summary>
        /// With nothing holding the part, the blow is between them alone: together they keep the momentum the step left them with (the air's share of it too),
        /// and the part takes the spin that keeps their turning where they stand as the step ends, for they have moved on and turned since the blow.
        /// False where the part has turned so far that its slices are not where the blow found them.
        /// </summary>
        private bool Keeps(SceneBody part, List<Throw> list)
        {
            if (_turned > 0.2) return false;
            var drift = list.Aggregate(Vec3.Zero, (sum, t) => sum + t.Moves * t.Body.Mass) / list.Sum(t => t.Body.Mass);
            foreach (var t in list) t.Moves -= drift;
            var off = Vec3.Zero;
            foreach (var t in list)
            {
                var b = t.Body;
                var (x, q) = _ended[b];
                off += (x - _ended[part].Position).Cross(t.Moves * b.Mass) + Turning(b, q, t.Turns);
            }

            var own = list.Find(t => ReferenceEquals(t.Body, part))!;
            own.Turns -= Mat3.RotatedDiagonal((_ended[part].Orientation * part.PrincipalAxes).Normalized(), part.Inertia).Inverse() * off;
            return true;

            static Vec3 Turning(SceneBody b, Quat q, Vec3 w) => Mat3.RotatedDiagonal((q * b.PrincipalAxes).Normalized(), b.Inertia) * w;
        }

        private readonly Dictionary<SceneBody, (Vec3 Position, Quat Orientation)> _ended = new Dictionary<SceneBody, (Vec3, Quat)>();
        private double _turned;

        /// <summary>
        /// How fast two came at each other where they met, as the step began (m/s): the solver may stop a fast one at the surface in one step and bounce
        /// it in the next, and knows only what was left then.
        /// </summary>
        private double Closing(in ContactSample c) => -Meets(c.A, c.B, c.Point).Dot(c.Normal);

        /// <summary>How fast the first went over the second at a point of both as the step began.</summary>
        private Vec3 Meets(SceneBody? a, SceneBody? b, Vec3 at)
        {
            Vec3 Speed(SceneBody? x) => x is not { IsStatic: false } ? Vec3.Zero : x.StepFromVelocity + Scene.Gravity * Scene.StepTime + x.StepFrom.Spin.Cross(at - x.Position);
            return Speed(a) - Speed(b);
        }

        /// <summary>[surtunme-yonu] The same along the friction on the first, a force: under nought where that brakes it.</summary>
        private double Slides(SceneBody? a, SceneBody? b, Vec3 at, Vec3 friction) => friction.LengthSquared > 0 ? Meets(a, b, at).Dot(friction.Normalized()) : 0;

        /// <summary>The blow of these on the part to its end, against how the solver let them go.</summary>
        private List<Throw>? Thrown(SceneBody part, Breakable its, int group, List<SceneBody> strikers, bool held, bool lies)
        {
            // the part in slices along its length, what strikes it as rigid bodies beside it
            var turn = part.Orientation.Conjugate;
            var ends = new Dictionary<SceneBody, int>();
            var others = new List<StruckPart.Other>();
            foreach (var s in strikers)
            {
                ends[s] = others.Count;
                others.Add(new StruckPart.Other(s.Mass, turn.Rotate(s.Position - part.Position), Mat3.RotatedDiagonal((turn * s.Orientation * s.PrincipalAxes).Normalized(), s.Inertia)));
            }

            var axes = new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ }.Select(u => part.PrincipalAxes.Rotate(u)).ToArray();
            var axis = axes.OrderByDescending(its.Span).First();
            if (its.Along(axis, SectionChain.Fewest, null) is not { } rough) return null;
            var solid = its.Solid;
            var strength = new PartingStrength(1e30, 1, solid.E, double.NaN);
            var places = new List<Vec3>();
            var probe = new StruckPart(rough, solid.E, solid.Nu, strength, others);
            Surround(probe, part, ends, group, places, out double shortest, true);
            if (double.IsInfinity(shortest) || !(probe.Swing > Slower * shortest)) return null;

            // (what is lighter than the part rings shorter waves in it and is soon gone; a heavy one rides its long swing, for hundreds of touches)
            bool light = strikers.Sum(s => s.Mass) < part.Mass;
            if (its.Along(axis, light ? rough.For(shortest, solid.E, solid.Density) : Math.Max(12, rough.For(shortest, solid.E, solid.Density) / 2), places) is not { } chain) return null;
            var model = new StruckPart(chain, solid.E, solid.Nu, strength, others);
            Surround(model, part, ends, group, places, out shortest, true);
            if (model.Bounce(shortest, light ? 40 : 20) is not { } after) return null;

            // what each would have gone on at had they not met, and what the blow gives it
            var goes = new List<(SceneBody Body, Vec3 Free, Vec3 Spin, Vec3 Moves, Vec3 Turns)>();
            foreach (var s in held ? strikers : strikers.Append(part))
            {
                Vec3 free = s.StepFromVelocity + (Scene.Gravity + s.ExternalForce / s.Mass) * Scene.StepTime, spin = s.StepFrom.Spin;
                var (moves, turns) = ReferenceEquals(s, part) ? (after.Moves, after.Turns) : after.Others[ends[s]];
                goes.Add((s, free, spin, part.Orientation.Rotate(moves), part.Orientation.Rotate(turns)));
            }

            // (a blow that presses for hundreds of its own lengths adds up to a few hundredths too much: none gives back more than it was given)
            double Energy(double share) => goes.Sum(g => PhysicsScene.Moving(g.Body, g.Free + g.Moves * share, g.Spin + g.Turns * share));
            double before = Energy(0), over = Energy(1) - before, whole = 1;
            if (over > 0)
            {
                double half = Energy(0.5) - before, square = 2 * (over - 2 * half);
                whole = square > 0 ? (square - over) / square : 0;
                if (whole < 0.9) return null;
            }

            var list = goes.Select(g => new Throw { Body = g.Body, Part = part, Moves = g.Free + g.Moves * whole - g.Body.Velocity, Turns = g.Spin + g.Turns * whole - g.Body.AngularVelocity, Held = held }).ToList();
            if (!held && !Keeps(part, list)) return null;

            // (a part that lay still is still again: what the solver tossed it up with from what it lies on rings out in it)
            if (lies) list.Add(new Throw { Body = part, Part = part, Moves = part.StepFromVelocity - part.Velocity, Turns = part.StepFrom.Spin - part.AngularVelocity, Held = true });
            return list;
        }
    }
}
