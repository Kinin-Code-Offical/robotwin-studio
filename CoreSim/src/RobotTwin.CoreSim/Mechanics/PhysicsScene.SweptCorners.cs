using System;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [kose-derinlik] Two bodies meet where they are, and one that spins turns another corner in while the one that touched turns away: a 4 cm block at 130 rad/s put the next corner of an
    /// edge a millimetre into a ramp before anything told of it. A corner that would be in the other solid by the end of the substep, as the two go and turn, is held on its way there, at the
    /// face it comes through. That takes no speed of theirs (Mechanics/PhysicsScene.FarPairs.cs): it meets in the next substep, at the speed it has. What turns slowly has no such corner, and of what turns by radians a substep none can be told.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        private const double SweptTurn = 1;   // rad: what turns further in a substep goes no way that a line tells
        private const double SweptIn = 1e-4;   // m: a corner that would be in by less is left to the next substep

        private void SweptCorners(int a, int b, CollisionShape sa, CollisionShape sb, int first, double h)
        {
            if (!IsPolyhedral(sa) || !IsPolyhedral(sb) || sa.Planes.Length == 0 || sb.Planes.Length == 0) return;
            ref var ma = ref _state[SolverIndex(a)];
            ref var mb = ref _state[SolverIndex(b)];
            double turn = ma.W.Length * (sa.LocalCentre.Length + sa.LocalRadius) + mb.W.Length * (sb.LocalCentre.Length + sb.LocalRadius);
            if (!(turn * h > SweptIn) || Math.Max(ma.W.Length, mb.W.Length) * h > SweptTurn) return;
            var A = Bodies[a];
            var B = Bodies[b];
            var nw = Narrow;
            int nva = Transform(sa, A, ref nw.Va, ref nw.Na, ref nw.Oa, out int npa), nvb = Transform(sb, B, ref nw.Vb, ref nw.Nb, ref nw.Ob, out int npb);
            var props = PairOf(A.MaterialIndex, B.MaterialIndex);
            for (int i = 0; i < nva; i++)
                if (ComesIn(nw.Va[i], (Goes(in ma, nw.Va[i]) - Goes(in mb, nw.Va[i])) * h, nw.Nb, nw.Ob, npb, sb, out int f, out double gap) && !Told(nw.Va[i]) && !PastCut(sa, A, nw.Va[i], -nw.Nb[f]))
                    Hold(nw.Va[i], nw.Nb[f], gap, i, false);
            for (int i = 0; i < nvb; i++)
                if (ComesIn(nw.Vb[i], (Goes(in mb, nw.Vb[i]) - Goes(in ma, nw.Vb[i])) * h, nw.Na, nw.Oa, npa, sa, out int f, out double gap) && !Told(nw.Vb[i]) && !PastCut(sb, B, nw.Vb[i], -nw.Na[f]))
                    Hold(nw.Vb[i], -nw.Na[f], gap, (1 << 12) + i, true);

            static Vec3 Goes(in BodyState s, Vec3 p) => s.V + s.W.Cross(p - s.X);

            // whether what is found already says of this corner
            bool Told(Vec3 p)
            {
                for (int c = first; c < nw.Count; c++)
                    if ((_state[nw.Contacts[c].SA].X + nw.Contacts[c].RA - p).LengthSquared < 2.5e-7) return true;
                return false;
            }

            void Hold(Vec3 p, Vec3 n, double gap, int feature, bool onB)
            {
                AddContact(a, b, p, n, gap, feature, props, 0, h, onB);
                OnlyHolds(ref nw.Contacts[nw.Count - 1]);
            }
        }

        /// <summary>Whether a corner outside a solid is in it once it has gone <paramref name="way"/>: through which of its faces, and how far that one is.</summary>
        private static bool ComesIn(Vec3 p, Vec3 way, Vec3[] normals, double[] offsets, int count, CollisionShape solid, out int through, out double gap)
        {
            (through, gap) = (-1, 0);
            double enters = -1;
            for (int f = 0; f < count; f++)
            {
                double now = normals[f].Dot(p) - offsets[f], then = now + normals[f].Dot(way);
                if (then > -SweptIn) return false;
                if (now < 0 || now / (now - then) <= enters) continue;
                (enters, through, gap) = (now / (now - then), f, now);
            }

            return through >= 0 && !solid.FloorPlane[through] && !(solid.Shared.Length > 0 && solid.Shared[through]);
        }
    }
}
