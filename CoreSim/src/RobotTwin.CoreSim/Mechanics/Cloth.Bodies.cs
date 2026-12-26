using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kumas-temas] The bodies a cloth touches that can go themselves: where each goes in its next step under the cloth's push is found with the cloth's own way, its six
    /// unknowns taken out of the cloth's system beforehand. Pushed by a guess at how it would give way, a box rocked on a tablecloth for ever, or went through it.
    /// </summary>
    public sealed partial class ClothSheet
    {
        private byte[] _between = Array.Empty<byte>();   // 1: a body that can go is on the particle; 2: something else is
        private double[] _bears = Array.Empty<double>();   // the mass each particle bears: its own, and its share of the bodies on it

        /// <summary>Where a body that can go stands on something that cannot: it may leave it, not go into it.</summary>
        private struct Rest
        {
            public Vec3 Arm, Out;
            public double Slip, K, Kt;   // its friction; how hard it is, and along the surface
            public double Bears;         // what it bore in the last step (N): its spring goes on from there

            /// <summary>What its spring is strained when the body goes so: more than nothing, or it has left.</summary>
            public readonly double Into(Vec3 way) => Bears / K - Out.Dot(way);

            public readonly Vec3 Push(Vec3 way) => Out * (K * Math.Max(0, Into(way))) - Across(way) * Kt;

            public readonly Vec3 Across(Vec3 way) => way - Out * Out.Dot(way);

            public readonly Vec3 Against(Vec3 way) => Across(way) * Kt + Out * (K * Out.Dot(way));
        }

        /// <summary>A body that can go, near the cloth.</summary>
        private sealed class Loose
        {
            public Loose(SceneBody body) => Body = body;

            public readonly SceneBody Body;
            public int Count;                               // the touches on it
            public double Heavy;                            // its mass by the substep squared
            public Mat3 Turns;                              // its inertia, so
            public Vec3 Own, Speed, Spin;                   // its acceleration from all but the cloth and what it stands on; its speeds after the substeps so far
            public Vec3 Goes;                               // its acceleration with that too, no more than its weight's
            public Vec3 Way, Turn, FreeWay, FreeTurn;       // how it goes over the substep, and would without the cloth
            public Vec3 By, ByTurn, First, FirstTurn;       // the solve's change of its way, and the part of it that is there however the cloth goes
            public Vec3 F, T;
            public readonly List<Rest> Rests = new List<Rest>();
            public readonly double[] Inverse = new double[36];

            public Vec3 At(Vec3 arm) => Way + Turn.Cross(arm);
        }

        private readonly List<Loose> _loose = new List<Loose>();
        private readonly Dictionary<SceneBody, (Vec3 Velocity, Vec3 Force)> _pushed = new Dictionary<SceneBody, (Vec3, Vec3)>();   // each body's speed as it was pushed in this step, and by how much
        private readonly Dictionary<SceneBody, double> _hard = new Dictionary<SceneBody, double>();   // each one's acceleration from all but the cloth in the last step
        private readonly List<ContactSample> _meets = new List<ContactSample>();
        private double _pushedOver;
        private bool _restless;   // a body is still out of its balance

        /// <summary>
        /// What moves each body besides the cloth, from how its speed changed since the cloth pushed it last. No more than its weight, or what it was the step before: a blow
        /// is over by the next step. What it stands on is kept apart: a cup on a table can be lifted or pushed along, but taken for one that gives way downwards too it let a
        /// steel sheet come down through it. One that did not go as it was pushed for another reason (a joint holds it) is as heavy as that.
        /// </summary>
        private void Weigh(PhysicsScene scene, double dt)
        {
            _loose.Clear();
            double g = scene.Gravity.Length;
            _meets.Clear();
            foreach (var b in _near)
                if (!b.IsStatic)
                {
                    scene.CopyContacts(_meets);
                    break;
                }

            foreach (var b in _near)
            {
                if (b.IsStatic) continue;
                var l = new Loose(b);
                var stands = Vec3.Zero;
                foreach (var c in _meets)
                {
                    bool first = c.A == b;
                    var other = first ? c.B : c.A;
                    if (!first && c.B != b || other is { IsStatic: false }) continue;
                    Vec3 push = first ? c.ForceOnA : -c.ForceOnA, off = first ? c.Normal : -c.Normal;
                    stands += push;
                    l.Rests.Add(new Rest { Arm = c.Point - b.Position, Out = off, Bears = Math.Max(0, push.Dot(off)), Slip = Materials.Pair(b.Material, other == null ? scene.GroundMaterial : other.Material).KineticFriction });
                }

                double yields = 1, size = 0;
                var own = Vec3.Zero;
                if (_pushed.TryGetValue(b, out var last))
                {
                    var went = (b.Velocity - last.Velocity) / _pushedOver - stands / b.Mass;
                    var push = last.Force / b.Mass;
                    if (push.LengthSquared > 0 && l.Rests.Count == 0) yields = (went - scene.Gravity).Dot(push) / push.LengthSquared;
                    yields = yields > 0.5 ? 1 : Math.Max(0, yields);
                    own = went - push * yields;
                    size = own.Length;
                    double most = Math.Max(g, _hard.TryGetValue(b, out double was) ? was : 0);
                    if (size > most) own *= most / size;
                }

                _hard[b] = size;
                l.Goes = own + stands / b.Mass;
                if (l.Goes.Length > g) l.Goes *= g / l.Goes.Length;
                if (yields < 0.01) continue;   // as good as fixed
                double r = b.WireShape!.BoundingRadius, tiny = 1e-9 / (b.Mass * r * r);   // (one kept from turning has no inverse of its inertia's inverse)
                var turns = b.InverseInertiaWorld() + new Mat3(tiny, 0, 0, 0, tiny, 0, 0, 0, tiny);
                (l.Heavy, l.Turns, l.Own, l.Speed, l.Spin) = (b.Mass / yields, turns.Inverse() * (1 / yields), own, b.Velocity, b.AngularVelocity);
                _loose.Add(l);
            }

            _pushed.Clear();
            foreach (var b in _near)
                if (!b.IsStatic) _pushed[b] = (b.Velocity, Vec3.Zero);
            _pushedOver = dt;
        }

        /// <summary>Which of the bodies that can go a touch is on; −1: none.</summary>
        private int LooseAt(SceneBody? body)
        {
            if (body is { IsStatic: false })
                for (int i = 0; i < _loose.Count; i++)
                    if (_loose[i].Body == body) return i;
            return -1;
        }

        /// <summary>Each body's way over the substep before the cloth has a say in it.</summary>
        private void Free(double h)
        {
            foreach (var l in _loose)
            {
                // [kumas-fren] the solve begins with what it stands on bearing it as it did: from a free fall the first passes had it pressed on the table with a thousand
                // newtons, and their friction, never undone, stopped a box that slid under a cloth of a few grams
                l.FreeWay = (l.Speed + l.Own * h) * h;
                l.Way = l.Rests.Count > 0 ? (l.Speed + l.Goes * h) * h : l.FreeWay;
                l.Turn = l.FreeTurn = l.Spin * h;
                for (int i = 0; i < l.Rests.Count; i++)
                {
                    var c = l.Rests[i];
                    c.K = Stiff * l.Heavy / (h * h);
                    l.Rests[i] = c;
                }
            }
        }

        /// <summary>How far the surface of <paramref name="b"/> goes at a place over the substep.</summary>
        private Vec3 Carried(SceneBody b, Vec3 at, double h)
        {
            var along = b.FaceVelocity(at) * h;
            int i = LooseAt(b);
            if (i < 0) return along;
            var arm = at - b.Position;
            return along - (b.Velocity + b.AngularVelocity.Cross(arm)) * h + _loose[i].At(arm);
        }

        /// <summary>The energy of the bodies' departing from their own ways (J), <paramref name="by"/> of the solve's change on.</summary>
        private double Swerved(double by, double invH2)
        {
            double e = 0;
            foreach (var l in _loose)
            {
                if (l.Count == 0) continue;
                Vec3 way = l.Way + l.By * by - l.FreeWay, turn = l.Turn + l.ByTurn * by - l.FreeTurn;
                e += 0.5 * invH2 * (l.Heavy * way.LengthSquared + turn.Dot(l.Turns * turn));
                foreach (var c in l.Rests)
                {
                    var goes = l.Way + l.By * by + (l.Turn + l.ByTurn * by).Cross(c.Arm);
                    double into = Math.Max(0, c.Into(goes));
                    e += 0.5 * (c.K * into * into + c.Kt * c.Across(goes).LengthSquared);
                }
            }

            return e;
        }

        /// <summary>What a body's inertia and what it stands on push it with on the way it goes; the cloth pushes it as hard the other way, or it would not go so.</summary>
        private static (Vec3 F, Vec3 T) Without(Loose l, double invH2)
        {
            Vec3 f = (l.FreeWay - l.Way) * (l.Heavy * invH2), turn = l.Turns * (l.FreeTurn - l.Turn) * invH2;
            for (int i = 0; i < l.Rests.Count; i++)
            {
                var c = l.Rests[i];
                var goes = l.At(c.Arm);
                double into = c.Into(goes), slides = c.Across(goes).Length;
                c.Kt = into > 0 ? slides > 0 ? Math.Min(c.K, c.Slip * c.Bears / slides) : c.K : 0;
                l.Rests[i] = c;
                if (!(into > 0)) continue;
                var push = c.Push(goes);
                f += push;
                turn += c.Arm.Cross(push);
            }

            return (f, turn);
        }

        /// <summary>
        /// The bodies' equations at the touches as they are, taken out of the cloth's: what is left of each once the cloth stands still (<see cref="Loose.First"/>). The slope
        /// of the energy along it, below nothing.
        /// </summary>
        private double TakeOut(double invH2)
        {
            foreach (var l in _loose)
            {
                l.Count = 0;
                (l.F, l.T) = Without(l, invH2);
                Array.Clear(l.Inverse, 0, 36);
                for (int a = 0; a < 3; a++) l.Inverse[7 * a] = l.Heavy * invH2;
                Spread(l.Inverse, l.Turns * invH2);
                for (int i = 0; i < l.Rests.Count; i++)
                {
                    var c = l.Rests[i];
                    if (!(c.Into(l.At(c.Arm)) > 0)) continue;
                    for (int k = 0; k < 6; k++) Put(l.Inverse, k, c.Arm, c.Against(Along(k, c.Arm)));
                }
            }

            var all = Touches;
            for (int i = 0; i < all.Length; i++)
            {
                ref var t = ref all[i];
                if (t.On < 0) continue;
                var l = _loose[t.On];
                t.Arm = t.At - l.Body.Position;
                if (t.Off) continue;
                l.Count++;
                var push = t.Push;
                l.F += push;
                l.T += t.Arm.Cross(push);
                for (int k = 0; k < 6; k++) Put(l.Inverse, k, t.Arm, t.Against(Along(k, t.Arm)));
            }

            double slope = 0;
            _restless = false;
            foreach (var l in _loose)
            {
                (l.By, l.ByTurn, l.First, l.FirstTurn) = (Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero);
                if (l.Count == 0) continue;
                Invert6(l.Inverse);
                (l.First, l.FirstTurn) = Give(l);
                double left = l.F.Dot(l.First) + l.T.Dot(l.FirstTurn), swerve = (l.Way - l.FreeWay).LengthSquared;
                slope -= left;
                _restless |= left > Unbalanced * l.Heavy * (invH2 * swerve + 1 / invH2);   // (its own balance: beside a steel sheet landing, a cup's goes unseen)
            }

            return slope;

            static Vec3 Along(int k, Vec3 arm)
            {
                var e = k % 3 == 0 ? Vec3.UnitX : k % 3 == 1 ? Vec3.UnitY : Vec3.UnitZ;
                return k < 3 ? e : e.Cross(arm);
            }

            static void Put(double[] m, int k, Vec3 arm, Vec3 f)
            {
                var turn = arm.Cross(f);
                m[k] += f.X;
                m[6 + k] += f.Y;
                m[12 + k] += f.Z;
                m[18 + k] += turn.X;
                m[24 + k] += turn.Y;
                m[30 + k] += turn.Z;
            }

            static void Spread(double[] m, Mat3 t)
            {
                for (int c = 0; c < 3; c++)
                {
                    var v = t * (c == 0 ? Vec3.UnitX : c == 1 ? Vec3.UnitY : Vec3.UnitZ);
                    (m[21 + c], m[27 + c], m[33 + c]) = (v.X, v.Y, v.Z);
                }
            }
        }

        /// <summary>How a body goes under what is summed on it.</summary>
        private static (Vec3 Way, Vec3 Turn) Give(Loose l)
        {
            var m = l.Inverse;
            Vec3 f = l.F, t = l.T;
            return (new Vec3(Row(0), Row(1), Row(2)), new Vec3(Row(3), Row(4), Row(5)));

            double Row(int r) => m[6 * r] * f.X + m[6 * r + 1] * f.Y + m[6 * r + 2] * f.Z + m[6 * r + 3] * t.X + m[6 * r + 4] * t.Y + m[6 * r + 5] * t.Z;
        }

        /// <summary>A symmetric positive 6 × 6 by its inverse, in place (Gauss and Jordan: no pivots are called for).</summary>
        private static void Invert6(double[] m)
        {
            for (int p = 0; p < 6; p++)
            {
                double d = 1 / m[7 * p];
                m[7 * p] = 1;
                for (int c = 0; c < 6; c++) m[6 * p + c] *= d;
                for (int r = 0; r < 6; r++)
                {
                    if (r == p) continue;
                    double by = m[6 * r + p];
                    m[6 * r + p] = 0;
                    for (int c = 0; c < 6; c++) m[6 * r + c] -= by * m[6 * p + c];
                }
            }
        }

        /// <summary>The bodies' share of the solve: how each goes with the cloth's change.</summary>
        private void GoAlong()
        {
            foreach (var l in _loose) (l.F, l.T) = (Vec3.Zero, Vec3.Zero);
            foreach (ref readonly var t in Touches)
            {
                if (t.On < 0 || t.Off) continue;
                var f = t.Against(Went(t));
                _loose[t.On].F += f;
                _loose[t.On].T += t.Arm.Cross(f);
            }

            foreach (var l in _loose)
            {
                if (l.Count == 0) continue;
                var (way, turn) = Give(l);
                (l.By, l.ByTurn) = (l.First + way, l.FirstTurn + turn);
            }
        }

        /// <summary>What each particle bears through the substep, from what pressed on it in the last one.</summary>
        private void Bear(PhysicsScene scene, double h)
        {
            foreach (var l in _loose) l.Count = 0;
            // a particle between a body and something else bears its share of the body: held by a table as a cloth's own gram is, it sank by a hair each substep under a
            // box, which never stood still
            Array.Clear(_between, 0, _between.Length);
            foreach (ref readonly var t in Touches)
            {
                if (!(t.Press > 0)) continue;
                if (t.On >= 0) _loose[t.On].Count++;
                byte side = t.On >= 0 ? (byte)1 : (byte)2;
                _between[t.A] |= side;
                if (t.B >= 0) _between[t.B] |= side;
                if (t.C >= 0) _between[t.C] |= side;
            }

            // and one that carries more than its own mass can be held by (a stiff sheet standing on its corner) no less than sinks by what it is put out again
            double sinks = Math.Max(1e-3 * CollisionRadius, scene.MaxPushout * Math.Min(h, Settles)), bears = h * h / (Stiff * sinks);
            Array.Copy(_m, _bears, _m.Length);
            foreach (ref readonly var t in Touches)
            {
                if (!(t.Press > 0) || t.Self) continue;
                double carries = t.Press * bears;
                _bears[t.A] = Math.Max(_bears[t.A], carries * t.Shares.X);
                if (t.B < 0) continue;
                _bears[t.B] = Math.Max(_bears[t.B], carries * t.Shares.Y);
                _bears[t.C] = Math.Max(_bears[t.C], carries * t.Shares.Z);
            }

            foreach (ref readonly var t in Touches)
                if (t.Press > 0 && t.On >= 0)
                {
                    var l = _loose[t.On];
                    double each = l.Body.Mass / l.Count;
                    Bear(t.A, t.Shares.X);
                    if (t.B < 0) continue;
                    Bear(t.B, t.Shares.Y);
                    Bear(t.C, t.Shares.Z);

                    void Bear(int k, double share)
                    {
                        if (_between[k] == 3) _bears[k] += each * share;
                    }
                }
        }

        /// <summary>The springs' stiffness, by what their particles bear.</summary>
        private void Stiffen(double invH2)
        {
            var all = Touches;
            for (int i = 0; i < all.Length; i++)
            {
                ref var t = ref all[i];
                double was = t.K;
                t.K = Stiff * invH2 * (t.B < 0 ? _bears[t.A] : t.Self ? Math.Max(_bears[t.A], _bears[t.B]) : (_bears[t.A] * t.Shares.X + _bears[t.B] * t.Shares.Y + _bears[t.C] * t.Shares.Z) / t.Shares.LengthSquared);
                if (t.Ks > 0 && t.Sunk > 0)
                {
                    double bore = t.Sunk * t.Ks / t.K;
                    (t.Deep, t.Sunk) = (t.Deep + bore - t.Sunk, bore);
                }

                if (t.Ks > 0 && t.Ks < t.K) t.Held *= t.Ks / t.K;   // stiffer than it was, it holds with the force it had
                t.Ks = t.K;
                t.Kt = t.Grips ? t.K : was > 0 ? Math.Min(t.Kt, t.K) : 0;
            }
        }
    }
}
