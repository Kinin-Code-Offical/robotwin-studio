using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yuzen-uyku] A liquid at rest sleeps with what floats in it. A float has nothing under it but the liquid, whose particles nudge it about: a block of wood stood still to 20 µm up
    /// and down and went 0.1 mm to the side in a fifth of a second, now here, now there, which was more than any body may go while its liquid falls asleep. So a pool with a boat lying in
    /// it was stepped for ever. A float stands when it has not left its place by a seventh of a spacing for 0.6 s, and asleep the liquid holds it there: with what it pushed it on
    /// average, made to balance. It wakes as soon as more than a five-thousandth of its weight pushes the float another way.
    /// </summary>
    public sealed partial class LiquidBody
    {
        /// <summary>How long a float stands before its liquid may sleep (s), and how far from its place it may be (spacings).</summary>
        private const double AfloatStands = 0.6, AfloatRoams = 0.15;

        /// <summary>
        /// What else may push it while its liquid sleeps, of what the liquid bears; how long it is given to stop as the liquid falls asleep (s); and until when what the
        /// mean push was wrong by is found out, and how much that may be: of a raft's load the liquid knows nothing.
        /// </summary>
        private const double AfloatGives = 2e-4, AfloatStops = 0.02, AfloatFound = 0.06, AfloatMisses = 1e-3;

        /// <summary>One rigid body, or several welded into one, that nothing but the liquid bears, or that lies on such a one (<see cref="Rides"/>).</summary>
        private sealed class Afloat
        {
            public readonly List<SceneBody> Parts = new List<SceneBody>();
            public Vec3 From, Speed, Turning;   // where it has stood; its speed as the window began
            public Quat Turned;
            public double Since, Held;          // for how long; how long it has been held
            public double Mass, Far, Bears;     // Bears: how hard the liquid pushes it (N)
            public bool Rides;
            public Mat3 Inertia, Inverse;
            public Vec3 Mean, MeanTurn;         // beyond the liquid's mean push, what holds it (N, N·m)
            public Vec3 More, MoreTurn;         // what it has taken since
            public Vec3 Given, GivenTurn;       // of all that, what is among the pushes now
            public Vec3 Load;                   // what pushed it as the scene's own sleep took it (N)
        }

        private readonly Dictionary<SceneBody, Afloat> _afloat = new Dictionary<SceneBody, Afloat>(), _afloatNext = new Dictionary<SceneBody, Afloat>();   // by each of its parts

        /// <summary>Awake: which of the movers float, and how long each has stood.</summary>
        private void FindAfloat(PhysicsScene scene, double dt)
        {
            _afloatNext.Clear();
            FindBorne(scene);
            for (int g = 0; g < _moving; g++)
            {
                var m = _movers[g];
                if (_borne[g] == ByElse) continue;
                if (!_afloat.TryGetValue(m.Parts[0], out var a) || a.Parts.Count != m.Parts.Count)
                {
                    a = new Afloat { Since = -1 };
                    a.Parts.AddRange(m.Parts);
                }

                a.Rides = _borne[g] == ByFloat;
                var first = a.Parts[0];
                a.Since += dt;
                if (a.Since < dt || Moved((a.From, a.Turned), (first.Position, first.Orientation), FarthestOf(a, first.Position)) > AfloatRoams * Spacing)
                    (a.From, a.Turned, a.Since) = (first.Position, first.Orientation, 0);
                foreach (var part in a.Parts) _afloatNext[part] = a;
            }

            _afloat.Clear();
            foreach (var (part, a) in _afloatNext) _afloat[part] = a;
        }

        private const byte ByLiquid = 0, ByFloat = 1, ByElse = 2;
        private byte[] _borne = Array.Empty<byte>();

        /// <summary>By what each mover is borne: by the liquid alone, by one that is, or by something else.</summary>
        private void FindBorne(PhysicsScene scene)
        {
            if (_borne.Length < _moving) _borne = new byte[2 * _moving];
            for (int g = 0; g < _moving; g++) _borne[g] = _movers[g].Gives && !scene.Tied(_movers[g].Parts) ? ByLiquid : ByElse;
            double up = -0.3 * scene.Gravity.Length;
            for (bool more = true; more;)
            {
                more = false;
                for (int s = 0; s < _held1; s++)
                {
                    ref var c = ref _holding[s];
                    double n = c.Normal.Dot(scene.Gravity);
                    int on = n < up ? c.A : n > -up ? c.B : -1, by = n < up ? c.B : c.A;
                    if (on < 0) continue;
                    byte borne = by < 0 || _borne[by] == ByElse ? ByElse : ByFloat;
                    if (borne <= _borne[on]) continue;
                    _borne[on] = borne;
                    more = true;
                }
            }
        }

        private static double FarthestOf(Afloat a, Vec3 from)
        {
            double far = 0;
            foreach (var p in a.Parts) far = Math.Max(far, (p.Position - from).Length + (p.EffectiveShape?.BoundingRadius ?? 0));
            return far;
        }

        /// <summary>The window it must stand still over begins: how fast each float goes then.</summary>
        private void BeginAfloat()
        {
            foreach (var a in _afloat.Values) (a.Speed, a.Turning) = SpeedOf(a);
        }

        private bool AfloatStand()
        {
            foreach (var a in _afloat.Values)
                if (a.Since < AfloatStands) return false;
            return true;
        }

        private static (Vec3 Speed, Vec3 Turning) SpeedOf(Afloat a)
        {
            var speed = Vec3.Zero;
            double mass = 0;
            foreach (var p in a.Parts)
            {
                speed += p.Velocity * p.Mass;
                mass += p.Mass;
            }

            return (speed / mass, a.Parts[0].AngularVelocity);
        }

        /// <summary>The liquid falls asleep: each float is held with the mean push of the window, less what that sped it up by.</summary>
        private void HoldAfloat(double over)
        {
            foreach (var (part, a) in _afloat)
            {
                _restPoses[part] = (part.Position, part.Orientation);
                if (part != a.Parts[0] || a.Rides) continue;
                var m = new Mover();
                m.Parts.AddRange(a.Parts);
                Weigh(m);
                (a.Mass, a.Inertia, a.Inverse, a.Far, a.Held, a.Since) = (m.Mass, m.Inertia, m.Inverse, FarthestOf(a, m.Centre), 0, 0);
                (a.Mean, a.MeanTurn) = ((a.Speed - m.Speed) * (m.Mass / over), m.Inertia * (a.Turning - m.Turning) / over);
                a.More = a.MoreTurn = a.Given = a.GivenTurn = Vec3.Zero;
                var bears = Vec3.Zero;
                foreach (var p in a.Parts)
                    if (HolderOf(p)._forces.TryGetValue(p, out var f)) bears += f;
                a.Bears = bears.Length;
                Give(a, a.Mean, a.MeanTurn);
            }
        }

        /// <summary>
        /// Asleep: holds each float where it is. What it still goes with is taken from it, and what still speeds it up is taken into what holds it; false when that is more than a
        /// quiver leaves: something else pushes it, and the liquid is to wake.
        /// </summary>
        private bool KeepAfloat(PhysicsScene scene, double dt)
        {
            foreach (var (part, a) in _afloat)
            {
                if (part != a.Parts[0] || a.Rides) continue;
                // joined parts sleep in the scene too, until a twentieth of their weight pushes them: on a floor friction would hold them against less, here nothing does
                var load = scene.LoadOn(a.Parts);
                if (!scene.IsSleeping(part)) a.Load = load;
                else if ((load - a.Load).Length > AfloatGives * a.Bears) scene.Wake(part);
                var (speed, turning) = SpeedOf(a);
                Vec3 push = speed * (-a.Mass / dt), twist = a.Inertia * turning * (-1 / dt);
                a.Held += dt;
                if (a.Held > AfloatStops)
                {
                    a.More += push * 0.1;
                    a.MoreTurn += twist * 0.1;
                    double most = (a.Held <= AfloatFound ? AfloatMisses : AfloatGives) * a.Bears;
                    if (a.More.Length > most || a.MoreTurn.Length > most * a.Far) return false;
                    if (a.Held <= AfloatFound && a.Held + dt > AfloatFound)
                    {
                        (a.Mean, a.MeanTurn) = (a.Mean + a.More, a.MeanTurn + a.MoreTurn);
                        a.More = a.MoreTurn = Vec3.Zero;
                    }
                }

                // (half of it at a time: the push reaches the body a step later)
                Give(a, a.Mean + a.More + push * 0.5, a.MeanTurn + a.MoreTurn + twist * 0.5);
            }

            return true;
        }

        /// <summary>Of liquids solved as one, the one whose pushes on a part to change.</summary>
        private LiquidBody HolderOf(SceneBody part)
        {
            if (_members == null) return this;
            foreach (var l in _members)
                if (l._forces.ContainsKey(part)) return l;
            return _members[0];
        }

        /// <summary>Puts what a float is held with among the pushes, in the place of what it was held with.</summary>
        private void Give(Afloat a, Vec3 push, Vec3 twist)
        {
            Vec3 speeding = (push - a.Given) / a.Mass, turning = a.Inverse * (twist - a.GivenTurn), centre = Vec3.Zero;
            foreach (var p in a.Parts) centre += p.Position * (p.Mass / a.Mass);
            foreach (var p in a.Parts)
            {
                var of = HolderOf(p);
                of._forces.TryGetValue(p, out var f);
                of._torques.TryGetValue(p, out var t);
                of._forces[p] = f + (speeding + turning.Cross(p.Position - centre)) * p.Mass;
                of._torques[p] = t + Mat3.RotatedDiagonal(p.Orientation * p.PrincipalAxes, p.Inertia) * turning;
            }

            (a.Given, a.GivenTurn) = (push, twist);
        }
    }

    public sealed partial class PhysicsScene
    {
        /// <summary>[yuzen-uyku] Whether a joint or a tether ties these to something that is not one of them.</summary>
        internal bool Tied(List<SceneBody> parts)
        {
            bool Of(SceneBody? b) => b != null && parts.Contains(b);
            foreach (var j in Joints)
                if (j.Enabled && !j.Broken && Of(j.ChildBody) != Of(j.ParentBody)) return true;
            foreach (var t in Tethers)
                if (Of(t.A) != Of(t.B)) return true;
            return false;
        }

        /// <summary>[yuzen-uyku] What pushed these from outside in the last step (N).</summary>
        internal Vec3 LoadOn(List<SceneBody> parts)
        {
            var load = Vec3.Zero;
            foreach (var p in parts)
                if (p.Slot >= 0 && p.Slot < _extF.Length) load += _extF[p.Slot];
            return load;
        }
    }
}
