using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yandan-gecme] What only passes by is not met. A contact that is coming is taken for a wall across its normal, all the way out: a wheel's rim that went down half a millimetre beside a
    /// block's edge came at the edge aslant, was held as if to land on it, and thrown back. A wheel at 45 rad/s with nothing touching it turned back at 20. So of the pairs that seem to meet in this
    /// substep or the next, those that go clear of each other all that while are left out of it. That is proved, not guessed: from where they are along what parts them no point of theirs can come
    /// nearer than its body's speed and turning take it that way, and where that is not enough the question is asked again from where they are by then.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private const int MostPassingLooks = 32;

        private readonly List<(int A, int B)> _passers = new List<(int A, int B)>();   // left out of this substep
        private readonly HashSet<long> _mayMeet = new HashSet<long>();   // and those the solve has turned towards each other

        /// <summary>[yandan-gecme] How many times a pair was left out as it went by.</summary>
        internal long PassedBy { get; private set; }

        private void LetPassBy(double h)
        {
            _passers.Clear();
            int kept = 0;
            for (int from = 0, to; from < _contactCount; from = to)
            {
                int a = _contacts[from].A, b = _contacts[from].B;
                bool soon = false, next = false, apart = b >= 0;
                for (to = from; to < _contactCount && _contacts[to].A == a && _contacts[to].B == b; to++)
                {
                    ref var c = ref _contacts[to];
                    apart &= c.Sep > 0 && !c.Far;
                    double comes = -Math.Min(c.Vn0, c.Dv0.Dot(c.N)) * h;
                    soon |= comes > c.Sep;
                    next |= 2 * comes > c.Sep;
                }

                if (apart && next && !_mayMeet.Contains(PairKey(a, b)) && !Wet(from, to))
                {
                    double clear = ClearFor(a, b, 2 * h);
                    if (clear >= 2 * h || soon && clear >= h)
                    {
                        _passers.Add((a, b));
                        PassedBy++;
                        continue;
                    }
                }

                if (kept == from)
                {
                    kept = to;
                    continue;
                }

                for (int i = from, less = from - kept; i < to; i++, kept++)
                {
                    _contacts[kept] = _contacts[i];
                    if (_contacts[kept].TreadCount != 0) _contacts[kept].TreadFirst -= less;
                }
            }

            _contactCount = kept;
        }

        /// <summary>What is squeezed out between two that go by still holds them.</summary>
        private bool Wet(int from, int to)
        {
            if (Wetting == null) return false;
            for (int i = from; i < to; i++)
            {
                ref var c = ref _contacts[i];
                if (Wetting(_state[c.SA].X + c.RA, 0, Bodies[c.A], Bodies[c.B]) is { } at && at.Viscosity > 0) return true;
            }

            return false;
        }

        /// <summary>After the solve: whether what it pushed has turned two that were left out towards each other.</summary>
        private bool MayMeetAfterAll(double h)
        {
            bool any = false;
            foreach (var (a, b) in _passers)
            {
                int sa = SolverIndex(a), sb = SolverIndex(b);
                double changed = Changed(sa, a) + Changed(sb, b);
                if (changed * h > 1e-7 && ClearFor(a, b, h) < h) any |= _mayMeet.Add(PairKey(a, b));
            }

            return any;

            double Changed(int s, int i) => (_state[s].V - _farV[s]).Length + (_state[s].W - _farW[s]).Length * ((Bodies[i].Position - _state[s].X).Length + _shapes[i]!.BoundingRadius);
        }

        /// <summary>How long from now two bodies are certain not to meet as they go now, up to <paramref name="most"/> (s).</summary>
        private double ClearFor(int a, int b, double most)
        {
            var pa = Bodies[a].Pieces;
            var pb = Bodies[b].Pieces;
            Going ga = GoingOf(a), gb = GoingOf(b);
            for (int i = 0; i < (pa?.Length ?? 1); i++)
                for (int j = 0; j < (pb?.Length ?? 1) && most > 0; j++)
                    most = ClearFor(pa != null ? pa[i] : _shapes[a]!, ga, pb != null ? pb[j] : _shapes[b]!, gb, most);
            return most;
        }

        private static double ClearFor(CollisionShape sa, in Going a, CollisionShape sb, in Going b, double most)
        {
            double reachA = a.Reach(sa), reachB = b.Reach(sb), fastest = (a.V - b.V).Length + a.W.Length * reachA + b.W.Length * reachB;
            if ((a.Position + a.Orientation.Rotate(sa.LocalCentre) - b.Position - b.Orientation.Rotate(sb.LocalCentre)).Length - sa.LocalRadius - sb.LocalRadius > fastest * most) return most;
            if (sa.Kind == ShapeKind.Mesh || sb.Kind == ShapeKind.Mesh) return 0;   // (a surface with holes and rooms in it)
            double t = 0;
            for (int look = 0; look < MostPassingLooks; look++)
            {
                var (xa, qa) = a.At(t);
                var (xb, qb) = b.At(t);
                double gap = Gap(sa, xa, qa, sb, xb, qb, out var n);
                if (!(gap > 1e-6)) return t;
                double nearer = n.Dot(b.V - a.V) + n.Cross(a.W).Length * reachA + n.Cross(b.W).Length * reachB;
                if (nearer * (most - t) < gap) return most;
                double on = gap / nearer;
                if (on < most / 256) return t;
                t += on;
            }

            return t;
        }

        /// <summary>A body as it goes: its own place, and what its solver body moves about.</summary>
        private readonly struct Going
        {
            public readonly Vec3 Position, V, W;
            public readonly Quat Orientation;
            private readonly Vec3 _about;

            public Going(Vec3 position, Quat orientation, Vec3 about, Vec3 v, Vec3 w) => (Position, Orientation, _about, V, W) = (position, orientation, about, v, w);

            public (Vec3 X, Quat Q) At(double t)
            {
                if (t == 0) return (Position, Orientation);
                return (_about + V * t + Quat.Identity.Spun(W, t).Rotate(Position - _about), Orientation.Spun(W, t));
            }

            /// <summary>How far a shape's farthest point is from what it turns about, at the most.</summary>
            public double Reach(CollisionShape s) => (Position + Orientation.Rotate(s.LocalCentre) - _about).Length + s.LocalRadius;
        }

        /// <summary>
        /// An arm goes round its hinge, not straight on from where it is: at 27 m/s on 10 cm it is 3.6 mm off that after a millisecond. So a jointed body turns about whichever of its joints goes
        /// slowest, and goes on with that.
        /// </summary>
        private Going GoingOf(int i)
        {
            var body = Bodies[i];
            int at = SolverIndex(i);
            ref var s = ref _state[at];
            if (body.IsStatic && !body.IsKinematic) return new Going(body.Position, body.Orientation, s.X, Vec3.Zero, Vec3.Zero);   // (a belt's speed is its surface's)
            Vec3 about = s.X, v = s.V;
            if (s.InvMass > 0)
                foreach (var j in Joints)
                {
                    if (!j.Enabled || j.Broken || j.Kind == JointKind.Slider) continue;
                    if (SolverIndex(j.ChildSlot) != at && (j.ParentSlot < 0 || SolverIndex(j.ParentSlot) != at)) continue;
                    var held = j.WorldAnchor;
                    var goes = s.V + s.W.Cross(held - s.X);
                    if (goes.LengthSquared < v.LengthSquared) (about, v) = (held, goes);
                }

            return new Going(body.Position, body.Orientation, about, v, s.W);
        }

        /// <summary>
        /// The gap between two solids, never more than it is, and the way it is measured (from B to A): <see cref="Apart(CollisionShape,Vec3,Quat,CollisionShape,Vec3,Quat,double)"/>'s
        /// question, taken to its end. 0: they touch, or it did not settle.
        /// </summary>
        private static double Gap(CollisionShape sa, Vec3 xa, Quat qa, CollisionShape sb, Vec3 xb, Quat qb, out Vec3 way)
        {
            Span<Vec3> s = stackalloc Vec3[4];
            int n = 0;
            double best = 0;
            way = Vec3.Zero;
            var v = xa + qa.Rotate(sa.LocalCentre) - (xb + qb.Rotate(sb.LocalCentre));
            for (int iter = 0; iter < 32; iter++)
            {
                double vv = v.LengthSquared;
                if (vv < 1e-24) return best;
                var w = xa + qa.Rotate(sa.Support(qa.InverseRotate(-v))) - (xb + qb.Rotate(sb.Support(qb.InverseRotate(v))));
                double vw = v.Dot(w), size = Math.Sqrt(vv);
                if (vw > best * size) (best, way) = (vw / size, v / size);
                if (vv - vw <= 1e-4 * vv) return best;
                s[n++] = w;
                v = Nearest(s, ref n);
                if (n == 4) return 0;
            }

            return best;
        }
    }
}
