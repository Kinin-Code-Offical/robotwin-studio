using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [miknatis-carpisma] What draws two bodies together by their magnetism, worked out where they are in every substep
    /// (Mechanics/PhysicsScene.PairPushes.cs). Two neodymium discs pull each other at a thousand times their weight as they
    /// meet: at 3–4 m/s they go millimetres in a millisecond, and a force kept for the step gave them back more than it had
    /// taken (eleven of twelve such pairs met and flew off again). The substep is a small part of the pair's own swing, a
    /// spring as stiff as the pull is steep; two that lie together need none, their contact carries the pull.
    /// </summary>
    public sealed partial class WorldPhysics
    {
        /// <summary>The substep in the pair's swings (1/ω): the energy a substep mislays goes with it.</summary>
        private const double MagnetSwing = 0.05;

        /// <summary>The shortest substep (s) a pair may ask for.</summary>
        private const double MagnetSubstep = 5e-6;

        /// <summary>A pair that would swing by less than this part of a swing in the whole step keeps one force for it.</summary>
        private const double MagnetSlow = 0.05;

        /// <summary>Slower than this (m/s) two that touch lie still: their contact holds them, at the scene's own substep.</summary>
        private const double MagnetLies = 0.02;

        /// <summary>Two bodies a magnetism draws together, and what it takes for a substep that follows them.</summary>
        private abstract class MagneticPair : PhysicsScene.PairField
        {
            /// <summary>Whether their contact stops them: two that never meet are held to what closes their gap instead.</summary>
            public bool Meets = true;

            public double Reduced => A.IsStatic ? B.Mass : B.IsStatic ? A.Mass : A.Mass * B.Mass / Math.Max(1e-12, A.Mass + B.Mass);

            /// <summary>The substep for a pull of <paramref name="stiffness"/> N/m and a twist of <paramref name="twist"/> N·m/rad, the pair <paramref name="gap"/> m apart.</summary>
            protected void Ask(double stiffness, double twist, double gap, Vec3 onA, Vec3 onB)
            {
                double w2 = stiffness / Math.Max(1e-12, Reduced);
                if (twist > 0) w2 = Math.Max(w2, twist * Math.Max(Give(A), Give(B)));
                Swing = Math.Sqrt(w2);
                bool lies = Meets && gap < TouchingGap && (B.PointVelocity(onB) - A.PointVelocity(onA)).Length < MagnetLies
                    && (B.Velocity - A.Velocity).Length < MagnetLies;
                Longest = lies || !(Swing > 0) ? double.PositiveInfinity : Math.Max(MagnetSubstep, MagnetSwing / Swing);
            }

            /// <summary>The pair's angular frequency now (rad/s).</summary>
            public double Swing { get; private set; }

            /// <summary>A body's readiest turn (1/(kg·m²)).</summary>
            private static double Give(SceneBody b)
            {
                if (b.IsStatic) return 0;
                var i = b.InverseInertiaWorld();
                return Math.Max((i * Vec3.UnitX).Length, Math.Max((i * Vec3.UnitY).Length, (i * Vec3.UnitZ).Length));
            }

            /// <summary>A pull across the gap held to what closes it in the substep (and a hair more), where nothing else stops the two.</summary>
            protected double Held(double pull, double gap, double closing, double h) =>
                Meets ? pull : Math.Min(pull, Math.Max(0, 2 * Reduced * (Math.Max(0, gap) + 2e-4 - closing * h) / (h * h)));
        }

        /// <summary>Two permanent magnets: each one's magnetisation in the other's exact field.</summary>
        private sealed class MagnetPair : MagneticPair
        {
            private readonly MagnetSource _a, _b;
            private readonly WorldPhysics _world;
            private Vec3 _ca, _cb, _axisA, _axisB, _force, _twist, _fieldAtA, _fieldAtB, _onA, _onB, _across;
            private double _brA = double.NaN, _brB, _stiffness, _twisting;

            public MagnetPair(WorldPhysics world, MagnetSource a, MagnetSource b)
            {
                _world = world;
                _a = a;
                _b = b;
            }

            public double Gap { get; private set; }

            /// <summary>The magnets as they are now: their field's force unless they are just where it was last worked out (or, within a step, a ten thousandth of their size from it).</summary>
            public bool Look(bool within)
            {
                if (_world.Frame(_a) is not { } fa || _world.Frame(_b) is not { } fb) return false;
                var r = fb.Centre - fa.Centre;
                double least = Math.Min(Math.Min(_a.FieldRadius, _a.FieldHalf), Math.Min(_b.FieldRadius, _b.FieldHalf)), near = within ? 1e-4 : 0;
                if (_brA == _a.Br && _brB == _b.Br && (r - (_cb - _ca)).Length <= near * least && (fa.Axis - _axisA).Length <= near && (fb.Axis - _axisB).Length <= near)
                {
                    Ask(_stiffness, _twisting, Gap, _onA, _onB);
                    return true;
                }

                A = _a.Item.Body;
                B = _b.Item.Body;
                (_ca, _axisA, _cb, _axisB, _brA, _brB) = (fa.Centre, fa.Axis, fb.Centre, fb.Axis, _a.Br, _b.Br);
                var pa = WorldPoints(A);
                var pb = WorldPoints(B);
                _across = r.Normalized();
                _onA = _ca;
                _onB = _cb;
                Gap = r.Length;
                double apart = 0;
                if (pa.Count > 0 && pb.Count > 0)
                {
                    var gap = ConvexDistance.Between(pa, pb);
                    Gap = gap.Distance;
                    if (!gap.Overlapping)
                    {
                        var across = gap.OnB - gap.OnA;
                        if (across.Length > 1e-9) _across = across / across.Length;
                        _onA = gap.OnA;
                        _onB = gap.OnB;
                    }
                    else
                    {
                        _onA = _onB = (_ca + _cb) * 0.5;
                        // a contact under load overlaps by micrometres, and a pole's field turns over across its side: the
                        // two push each other as they would just touching
                        apart = ApartBy(pa, pb, _across);
                    }
                }

                // the poles lie under the plating: two that touch are never closer than it (Magnetics.ContactGap), and the
                // magnet keeps its moment
                var (ra, ha, ba) = Plated(_a);
                var (rb, hb, bb) = Plated(_b);
                (_force, _twist) = MagneticField.MagnetOnMagnet(_ca, _axisA, ra, ha, ba, _cb + _across * apart, _axisB, rb, hb, bb, gap: Gap + Magnetics.ContactGap);
                if (!(double.IsFinite(_force.LengthSquared) && double.IsFinite(_twist.LengthSquared))) _force = _twist = Vec3.Zero;
                _fieldAtB = MagneticField.Solenoid(_ca, _axisA, _a.FieldRadius, _a.FieldHalf, _a.Br / MagneticField.Mu0, _cb);
                _fieldAtA = MagneticField.Solenoid(_cb, _axisB, _b.FieldRadius, _b.FieldHalf, _b.Br / MagneticField.Mu0, _ca);
                _twisting = Math.Max(_fieldAtB.Length * Moment(_b), _fieldAtA.Length * Moment(_a));
                _stiffness = _force.Length / least;   // the pull falls off over the smaller one's size
                Ask(_stiffness, _twisting, Gap, _onA, _onB);
                return true;
            }

            /// <summary>How far (m) b goes along <paramref name="way"/> before the two outlines no longer overlap.</summary>
            private static double ApartBy(List<Vec3> a, List<Vec3> b, Vec3 way)
            {
                var moved = new List<Vec3>(b);
                for (double by = 1e-5; by < 0.1; by *= 2)
                {
                    for (int i = 0; i < b.Count; i++) moved[i] = b[i] + way * by;
                    var gap = ConvexDistance.Between(a, moved);
                    if (!gap.Overlapping && gap.Distance > 0) return Math.Max(0, by - gap.Distance);
                }

                return 0;
            }

            private static double Moment(MagnetSource m) => Math.Abs(m.Br) / MagneticField.Mu0 * Math.PI * m.FieldRadius * m.FieldRadius * 2 * m.FieldHalf;

            private static (double Radius, double Half, double Br) Plated(MagnetSource m)
            {
                double under = Math.Min(Magnetics.ContactGap / 2, 0.02 * Math.Min(m.FieldRadius, m.FieldHalf));
                double r = m.FieldRadius - under, h = m.FieldHalf - under;
                return (r, h, m.Br * (m.FieldRadius * m.FieldRadius * m.FieldHalf) / (r * r * h));
            }

            public override PhysicsScene.PairForce At(double h)
            {
                Look(true);
                Vec3 f = _force, t = _twist;
                double pull = -f.Dot(_across);
                if (pull > 0)
                {
                    double held = Held(pull, Gap, -(B.PointVelocity(_onB) - A.PointVelocity(_onA)).Dot(_across), h);
                    if (held < pull) f += _across * (pull - held);
                }

                var ta = -t - (B.Position - A.Position).Cross(f);
                // [miknatis-momentum] a twist is held to what its body turns by; then the force and both twists in the same
                // share, so with the force's moment they still come to nothing (held one by one, the pair turned itself:
                // a free pair's angular momentum went by up to half of what each of them turned)
                double share = Math.Min(Share(B, t, _axisB, _fieldAtB, h), Share(A, ta, _axisA, _fieldAtA, h));
                return new PhysicsScene.PairForce(f * share, ta * share, t * share);
            }

            private static double Share(SceneBody body, Vec3 twist, Vec3 axis, Vec3 field, double h) =>
                body.IsStatic || twist.LengthSquared == 0 ? 1 : HeldTurn(body, twist, axis, field, h).Length / twist.Length;
        }

        /// <summary>A magnet's or a coil's face and a piece of steel in front of it.</summary>
        private sealed class SteelPair : MagneticPair
        {
            private readonly WorldPhysics _world;
            private readonly MagnetSource _m;
            private readonly int _face;
            private Vec3 _normal, _onA, _onB;

            public SteelPair(WorldPhysics world, MagnetSource m, int face, SceneBody steel)
            {
                _world = world;
                _m = m;
                _face = face;
                A = m.Item.Body;
                B = steel;
            }

            public double AmpereTurns;

            /// <summary>The pull (N) of its field now, and the gap (m).</summary>
            public double Pull { get; private set; }

            public double Gap { get; private set; }

            public void Look()
            {
                Pull = 0;
                Longest = double.PositiveInfinity;
                if (_world.PoseOf(_m.Item.Object.Id) is not { } pose) return;
                var n = pose.Orientation.Rotate(new Vec3(0, 0, _face == 0 ? 1 : -1));
                double hz = 0;
                foreach (var q in WorldPoints(A)) hz = Math.Max(hz, Math.Abs((q - A.Position).Dot(n)));
                double reach = 12 * Math.Max(_m.Radius, 0.003) + (_m.Permanent ? _m.Length : 0);
                var centre = A.Position + n * hz;
                if ((B.Position - centre).Length - B.Shape.BoundingRadius > reach) return;
                var pts = WorldPoints(B);
                if (pts.Count == 0) return;
                var disk = new List<Vec3>(17) { centre };
                var u = Perpendicular(n);
                var v = n.Cross(u);
                for (int k = 0; k < 16; k++)
                {
                    double a = 2 * Math.PI * k / 16;
                    disk.Add(centre + (u * Math.Cos(a) + v * Math.Sin(a)) * _m.Radius);
                }

                var gap = ConvexDistance.Between(disk, pts);
                var rel = gap.OnB - centre;
                double ahead = rel.Dot(n);
                if (ahead < -0.5 * hz) return;   // behind this face: the other face's
                double off = (rel - n * ahead).Length;
                double share = off <= _m.Radius ? 1 : Math.Exp(-Math.Pow((off - _m.Radius) / _m.Radius, 2));
                double g = Math.Max(0, gap.Distance);
                double At(double x) => (_m.Permanent ? Magnetics.MagnetPull(_m.Br, _m.Radius, _m.Length, x) : _m.Circuit!.Pull(AmpereTurns, x)) * share;
                double pull = At(g);
                if (!(pull > 1e-9)) return;
                Pull = pull;
                Gap = g;
                _normal = n;
                _onA = gap.OnA;
                _onB = gap.OnB;
                double step = 1e-5 + 0.02 * _m.Radius;
                Ask(Math.Max(0, pull - At(g + step)) / step, 0, g, _onA, _onB);
            }

            public override PhysicsScene.PairForce At(double h)
            {
                Look();
                // the magnet takes it back along the same line, through the steel's point (steel drawn in from the side twists
                // it), so the pair gets no moment of its own
                var f = _normal * -(Pull > 0 ? Held(Pull, Gap, -(B.PointVelocity(_onB) - A.PointVelocity(_onA)).Dot(_normal), h) : 0);
                return new PhysicsScene.PairForce(f, (_onB - A.Position).Cross(-f), (_onB - B.Position).Cross(f));
            }
        }

        private readonly Dictionary<(MagnetSource, MagnetSource), MagnetPair> _magnetPairs = new Dictionary<(MagnetSource, MagnetSource), MagnetPair>();

        /// <summary>Gives the pair its force for this step: worked out again in every substep where it is stiff, kept through the step where it hardly changes.</summary>
        private PhysicsScene.PairForce Push(MagneticPair pair, string site, double gap)
        {
            bool live = pair.Swing * Step > MagnetSlow;
            if (live && !Scene.MayTouch(pair.A, pair.B)) pair.Meets = false;
            var first = pair.At(live ? Math.Min(Step, Scene.MaxSubstep) : Step);
            if (live) Scene.PushBetween(pair, first, site);
            else
            {
                bool touching = gap < TouchingGap && (pair.A.IsStatic || pair.B.IsStatic);
                Scene.PushAtOnce(pair.B, first.Force, first.TwistB, site, touching);   // [cift-itis]
                Scene.PushAtOnce(pair.A, -first.Force, first.TwistA, site, touching);
            }

            return first;
        }
    }
}
