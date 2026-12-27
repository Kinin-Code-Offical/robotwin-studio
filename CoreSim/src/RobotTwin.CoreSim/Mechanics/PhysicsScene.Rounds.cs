using System;
using System.Runtime.CompilerServices;

namespace RobotTwin.CoreSim.Mechanics
{
    /// <summary>
    /// [yuvarlak-zarf] A hollow wheel is cut into convex pieces, and rolls from the one's flat side onto the next one's: a rim of 48 sides let go at 1 m/s had 0.6 a second later, and had gone 50 mm
    /// to one side. Where its outside is all its own, its rim closed all the way round, what comes to its tread meets the round it was drawn for (<see cref="CollisionShape.AsTurned"/> of its
    /// hull), and what comes to its sides, its hub or its inside meets its pieces.
    /// </summary>
    public sealed partial class PhysicsScene
    {
        /// <summary>By body: the turned solid it touches with, or with its tread alone where it is in pieces; null for what is not round.</summary>
        private CollisionShape?[] _rounds = new CollisionShape?[16];

        /// <summary>How far a tread's way out may lean to its axle, of one, and how deep a thing may be pressed into it (m), to be on the tread and not at its side or inside it.</summary>
        private const double TreadLean = 0.3, MostPressed = 2e-4;

        private sealed class Outside
        {
            public CollisionShape? Hull;
            public int Pieces;
            public bool Round;
        }

        private static readonly ConditionalWeakTable<CollisionShape, Outside> Outsides = new ConditionalWeakTable<CollisionShape, Outside>();

        /// <summary>The turned solid a body with this shape touches with.</summary>
        internal static CollisionShape? RoundOf(SceneBody body, CollisionShape shape)
        {
            if (body.Pieces is not { Length: > 0 } pieces) return shape.Rings != null ? shape : null;
            if (shape.HasFloorFace || shape.AsTurned is not { Rings: not null } turned) return null;
            // (what was found of the pieces as they are drawn holds for them grown with their temperature)
            CollisionShape first = pieces[0].Drawn, hull = shape.Drawn;
            if (!Outsides.TryGetValue(first, out var known) || !ReferenceEquals(known.Hull, hull) || known.Pieces != pieces.Length)
            {
                known = new Outside { Hull = hull, Pieces = pieces.Length, Round = IsClosed(turned, shape, pieces) };
                Outsides.AddOrUpdate(first, known);
            }

            return known.Round ? turned : null;
        }

        /// <summary>Whether a tread is there all the way round, or its hull only bridges what lies between: a gear's teeth, a wheel's lugs.</summary>
        private static bool IsClosed(CollisionShape turned, CollisionShape hull, CollisionShape[] pieces)
        {
            const int Around = 251;
            double near = 1e-3 * turned.Radius;
            turned.Stands(Vec3.Zero, Quat.Identity, out var middle, out var lies);
            for (int k = 0; k < 3 * Around; k++)
            {
                double way = 2 * Math.PI * (k % Around) / Around;
                var p = middle + lies.Rotate(new Vec3(turned.Radius * Math.Cos(way), turned.Radius * Math.Sin(way), (k / Around - 1) * 0.9 * turned.HalfHeight));
                if (!hull.SignedDistance(p, turned.Radius, out double off, out _)) return false;
                off = Math.Max(0, off) + near;
                bool there = false;
                for (int i = 0; i < pieces.Length && !there; i++) there = pieces[i].SignedDistance(p, off, out _, out _);
                if (!there) return false;
            }

            return true;
        }

        /// <summary>
        /// Where a body in pieces, <paramref name="round"/> outside, stands to a solid of another: 0 apart, 1 on its tread, 2 anywhere else.
        /// </summary>
        private static int OnTread(CollisionShape round, SceneBody body, CollisionShape other, SceneBody its, double margin)
        {
            var axle = body.Orientation.Rotate(round.Axle);
            var middle = body.Position + body.Orientation.Rotate(round.Middle);
            double reach = round.LocalRadius + other.LocalRadius + margin, gap;
            Vec3 n;
            if ((body.Position + body.Orientation.Rotate(round.LocalCentre) - its.Position - its.Orientation.Rotate(other.LocalCentre)).LengthSquared > reach * reach) return 0;
            if (other.Kind == ShapeKind.Mesh)
            {
                if (!other.SignedDistance(its.Orientation.InverseRotate(middle - its.Position), round.BoundingRadius + margin, out gap, out n)) return 0;
                n = its.Orientation.Rotate(n);
                gap -= round.Radius;
            }
            else if (!Convex(other) || !Gap(round, body, other, its, out gap, out n, out _, out _, out _, out _)) return 2;
            if (gap >= margin) return 0;
            return gap > -MostPressed && Math.Abs(n.Dot(axle)) < TreadLean ? 1 : 2;
        }

        /// <summary>The contacts of two bodies one of which at least is in pieces and round outside, but for the pieces' own; which of the other's pieces are done with is told.</summary>
        private bool CollideTreads(int a, int b, CollisionShape[]? pa, CollisionShape[]? pb, double margin, double h, ref bool[] done, out bool doneB)
        {
            var nw = Narrow;
            SceneBody A = Bodies[a], B = Bodies[b];
            CollisionShape? ra = pa != null ? _rounds[a] : null, rb = pb != null ? _rounds[b] : null;
            int na = pa?.Length ?? 1, nb = pb?.Length ?? 1;
            doneB = ra != null;
            if (ra != null && rb != null)
            {
                int stand = OnTread(ra, A, rb, B, margin);
                if (stand == 0) return true;
                if (stand == 1 && OnTread(rb, B, ra, A, margin) == 1)
                {
                    nw.FeatureBase = unchecked(((na + 1) * (nb + 1)) << 13);
                    CollideShapes(a, b, ra, rb, h);
                    nw.FeatureBase = 0;
                    return true;
                }
            }

            int n = ra != null ? nb : na;
            if (done.Length < n) done = new bool[2 * n];
            bool all = true;
            for (int k = 0; k < n; k++)
            {
                var other = ra != null ? pb != null ? pb[k] : _shapes[b]! : pa != null ? pa[k] : _shapes[a]!;
                int stand = ra != null ? OnTread(ra, A, other, B, margin) : OnTread(rb!, B, other, A, margin);
                done[k] = stand != 2;
                all &= done[k];
                if (stand != 1) continue;
                nw.FeatureBase = unchecked((na * nb + k + 1) << 13);
                if (ra != null) CollideShapes(a, b, ra, other, h);
                else CollideShapes(a, b, other, rb!, h);
            }

            nw.FeatureBase = 0;
            return all;
        }
    }
}
