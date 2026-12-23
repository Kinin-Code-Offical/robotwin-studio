using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Models3D;
using RobotTwin.CoreSim.Models3D.Shapes;

namespace RobotTwin.CoreSim.Sandbox
{
    /// <summary>
    /// [flex] What a flexible body's pieces look like, each in its own frame (millimetres): a box's lengths, a rod's round ones, a
    /// curved body's bent with its radius, a wing's slices of its own skin with what moves on them. The app and a picture made
    /// without it draw them where the physics or a recording has the pieces.
    /// </summary>
    public static class FlexShape
    {
        private const double Mm = 1000;

        /// <summary>A piece's faces, and a wing's control surfaces on it.</summary>
        public sealed class Piece
        {
            internal Piece(MeshBuilder mesh, IReadOnlyList<WingShape.Flap>? flaps = null) => (Mesh, Flaps) = (mesh, flaps ?? Array.Empty<WingShape.Flap>());

            public MeshBuilder Mesh { get; }

            public IReadOnlyList<WingShape.Flap> Flaps { get; }
        }

        /// <summary>The pieces of sizes <paramref name="sizes"/> (<see cref="WorldPhysics.FlexPieceSizes(WorldObject)"/>), in their order.</summary>
        public static List<Piece> Pieces(WorldObject o, IReadOnlyList<Vec3> sizes)
        {
            bool rod = WorldPhysics.IsFlexRod(o);   // [flex-rod] round pieces along its axis
            bool wing = WorldPhysics.IsFlexWing(o);   // [flex-wing] slices of its own skin
            var curve = wing ? null : WorldPhysics.FlexCurve(o);   // [shell] a curved body's pieces bent with it (a hook's, a ring's too)
            var pieces = new List<Piece>(sizes.Count);
            double y = -o.SizeY / 2;
            foreach (var s in sizes)
            {
                if (wing)
                {
                    var (skin, flaps) = WingShape.Slice(o, y, y + s.Y);
                    pieces.Add(new Piece(skin, flaps));
                    y += s.Y;
                    continue;
                }

                if (curve is { } c)
                {
                    pieces.Add(new Piece(Bent(s, c.Along, c.Toward, c.Radius, rod)));
                    continue;
                }

                var mesh = new MeshBuilder(new Frame());
                if (rod) mesh.Cylinder(s.X / 2 * Mm, -s.Z / 2 * Mm, s.Z / 2 * Mm, 28);
                else mesh.Box(0, 0, 0, s.X * Mm, s.Y * Mm, s.Z * Mm);
                pieces.Add(new Piece(mesh));
            }

            return pieces;
        }

        /// <summary>
        /// [shell] A piece of a curved body bent with the body's own radius, its ends on the arc's normals, so neighbouring
        /// pieces meet on the curve. Drawn as flat boxes tangent to the arc, each seam opened a wedge on the convex face. A
        /// round one (a hook, a ring) is a bent length of rod, shaded round.
        /// </summary>
        private static MeshBuilder Bent(Vec3 size, int along, int toward, double radius, bool round)
        {
            const int n = 8;
            static double Of(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
            int other = 3 - along - toward;
            double l = Of(size, along) * Mm, t = Of(size, toward) * Mm, w = Of(size, other) * Mm;
            double sign = Math.Sign(radius), r = Math.Abs(radius) * Mm;
            Point3D At(double a, double d, double c)
            {
                // a along the arc, d toward its centre's side, c across: on the concentric arc of radius r − d
                double dn = sign * d, angle = a / r;
                var v = new double[3];
                v[along] = (r - dn) * Math.Sin(angle);
                v[toward] = sign * (r - (r - dn) * Math.Cos(angle));
                v[other] = c;
                return new Point3D(v[0], v[1], v[2]);
            }

            var m = new MeshBuilder(new Frame());
            void Facing(int a, int b, int c, Vector3D outward)
            {
                if (Vector3D.DotProduct(Vector3D.CrossProduct(m.Positions[b] - m.Positions[a], m.Positions[c] - m.Positions[a]), outward) < 0) m.Tri(a, c, b);
                else m.Tri(a, b, c);
            }

            if (round)
            {
                // rings of the rod's section along the arc, each corner's normal out from the arc's centreline (smooth round)
                const int around = 20;
                double rr = t / 2;
                int Ring(double a)
                {
                    int first = m.Positions.Count;
                    var centre = At(a, 0, 0);
                    for (int j = 0; j < around; j++)
                    {
                        double phi = 2 * Math.PI * j / around;
                        var p = At(a, rr * Math.Cos(phi), rr * Math.Sin(phi));
                        m.V(p, p - centre, new Point((double)j / around, 0));
                    }

                    return first;
                }

                int previous = Ring(-l / 2);
                for (int k = 1; k <= n; k++)
                {
                    int next = Ring(-l / 2 + l * k / n);
                    for (int j = 0; j < around; j++)
                    {
                        int j1 = (j + 1) % around, a0 = previous + j, a1 = previous + j1, b0 = next + j, b1 = next + j1;
                        Facing(a0, b0, b1, m.Normals[a0]);
                        Facing(a0, b1, a1, m.Normals[a0]);
                    }

                    previous = next;
                }

                foreach (double a in new[] { -l / 2, l / 2 })
                {
                    // the ends: a fan round the section's centre, facing along the arc
                    var centre = At(a, 0, 0);
                    var outward = At(a + Math.Sign(a) * 0.1, 0, 0) - centre;
                    int hub = m.V(centre, outward, new Point(0.5, 0.5));
                    for (int j = 0; j < around; j++)
                    {
                        double phi = 2 * Math.PI * j / around;
                        m.V(At(a, rr * Math.Cos(phi), rr * Math.Sin(phi)), outward, new Point(0.5 + 0.5 * Math.Cos(phi), 0.5 + 0.5 * Math.Sin(phi)));
                    }

                    for (int j = 0; j < around; j++) Facing(hub, hub + 1 + j, hub + 1 + (j + 1) % around, outward);
                }

                return m;
            }

            void Quad(Point3D p0, Point3D p1, Point3D p2, Point3D p3, Vector3D outward)
            {
                var normal = Vector3D.CrossProduct(p1 - p0, p2 - p0);
                m.Face(p0, p1, p2, p3, Vector3D.DotProduct(normal, outward) < 0 ? -normal : normal);
            }

            var corners = new[] { (D: -t / 2, C: -w / 2), (D: t / 2, C: -w / 2), (D: t / 2, C: w / 2), (D: -t / 2, C: w / 2) };
            for (int k = 0; k < n; k++)
            {
                double a0 = -l / 2 + l * k / n, a1 = -l / 2 + l * (k + 1) / n, am = (a0 + a1) / 2;
                var mid = At(am, 0, 0);
                for (int c = 0; c < 4; c++)
                {
                    var (d0, c0) = corners[c];
                    var (d1, c1) = corners[(c + 1) % 4];
                    Quad(At(a0, d0, c0), At(a1, d0, c0), At(a1, d1, c1), At(a0, d1, c1), At(am, (d0 + d1) / 2, (c0 + c1) / 2) - mid);
                }
            }

            foreach (double a in new[] { -l / 2, l / 2 })
            {
                var p = new Point3D[4];
                for (int c = 0; c < 4; c++) p[c] = At(a, corners[c].D, corners[c].C);
                Quad(p[0], p[1], p[2], p[3], At(a + Math.Sign(a) * 0.1, 0, 0) - At(a, 0, 0));
            }

            return m;
        }
    }
}
